// McpTaskReader.cs – die lesenden Werkzeuge list_tasks, get_task und get_run des Servers „cockpit-aufgaben“
// Stand: 2026-12-16
using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Lesende Werkzeuge (Regeln im Kopf der Datei).</summary>
public sealed class McpTaskReader(McpContext context)
{
    /// <summary>Läufe in <c>get_task</c> (die neuesten).</summary>
    public const int RunsInGetTask = 10;

    /// <summary>Höchstlänge von Ergebnis- und Fehlertext in <c>get_run</c> (vor dem Hinweis „gekürzt“).</summary>
    public const int RunTextMax = 20_000;

    /// <summary>Höchstzahl der Ablehnungen in <c>get_run</c> (die ersten wie in der Detailansicht; <c>denialsTotal</c> nennt alle).</summary>
    public const int MaxDenialsShown = 20;

    /// <summary>Ersatz für eine ungültige Kennung im Protokoll.</summary>
    internal const string InvalidIdLog = "(ungültige Kennung)";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    private readonly McpContext _context = context ?? throw new ArgumentNullException(nameof(context));

    /// <summary><c>list_tasks</c>: alle Aufgaben mit letztem Lauf und nächstem Termin, dazu die Warnungen der Datei.</summary>
    public McpToolResult List()
    {
        var file = AutoTaskStore.Read(_context.Paths.TasksFile);
        if (file.Unreadable)
        {
            Log("list_tasks: Aufgaben-Datei unlesbar.");
            return Unreadable(file);
        }
        var inputs = file.Tasks.Select(t => new AutoTaskInput(t, NewestRuns(t.Id, 1, withOutcome: false))).ToArray();
        var (runner, queued) = Queue();
        var view = AutoTaskView.State(inputs, queued, runner, file.Warnings, _context.Time.GetUtcNow(), _context.Zone);
        var text = Json(w =>
        {
            w.WriteStartObject();
            w.WriteStartArray("tasks");
            foreach (var task in view.Tasks)
            {
                w.WriteStartObject();
                w.WriteString("id", task.Id);
                w.WriteString("name", task.Name);
                w.WriteString("folder", task.Folder);
                w.WriteString("describe", task.Describe);
                w.WriteBoolean("active", task.Active);
                w.WriteBoolean("needsReview", task.NeedsReview);
                w.WriteString("claudeChangedAt", task.ClaudeChangedAt);
                w.WriteString("nextRun", task.NextRuns.Count > 0 ? task.NextRuns[0] : null);
                if (task.Runs.Count > 0)
                {
                    var run = task.Runs[0];
                    w.WriteStartObject("lastRun");
                    w.WriteString("runId", run.RunId);
                    w.WriteString("state", run.State);
                    w.WriteString("started", run.Started);
                    w.WriteString("ended", run.Ended);
                    w.WriteEndObject();
                }
                else
                {
                    w.WriteNull("lastRun");
                }
                w.WriteNumber("proposedToolCount", task.Proposal?.Count ?? 0);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("warnings");
            foreach (var warning in view.Warnings) w.WriteStringValue(warning);
            w.WriteEndArray();
            w.WriteEndObject();
        });
        Log(view.Warnings.Count == 0
            ? $"list_tasks: {view.Tasks.Count} Aufgaben gelesen."
            : $"list_tasks: {view.Tasks.Count} Aufgaben gelesen, {view.Warnings.Count} Warnungen.");
        return new McpToolResult(text, false);
    }

    /// <summary><c>get_task</c>: alle Felder wie tasks.json, describe, die nächsten Termine und die neuesten Läufe.</summary>
    public McpToolResult Get(string taskId)
    {
        if (!AutoTask.IsValidId(taskId))
        {
            Log($"get_task {InvalidIdLog}: gibt es nicht.");
            return new McpToolResult(McpTexts.TaskNotFound, true);
        }
        var file = AutoTaskStore.Read(_context.Paths.TasksFile);
        if (file.Unreadable)
        {
            Log($"get_task {taskId}: Aufgaben-Datei unlesbar.");
            return Unreadable(file);
        }
        var task = file.Tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
        if (task is null)
        {
            Log($"get_task {taskId}: gibt es nicht.");
            return new McpToolResult(McpTexts.TaskNotFoundIn(file.Warnings), true);
        }
        var input = new AutoTaskInput(task, NewestRuns(task.Id, RunsInGetTask, withOutcome: true));
        var (runner, queued) = Queue();
        var view = AutoTaskView.State([input], queued, runner, [], _context.Time.GetUtcNow(), _context.Zone).Tasks[0];
        var text = Json(w => AutoTaskStore.WriteTask(w, task, more =>
        {
            more.WriteString("describe", view.Describe);
            more.WriteStartArray("nextRuns");
            foreach (var next in view.NextRuns) more.WriteStringValue(next);
            more.WriteEndArray();
            more.WriteStartArray("runs");
            foreach (var run in view.Runs)
            {
                more.WriteStartObject();
                more.WriteString("runId", run.RunId);
                more.WriteString("state", run.State);
                more.WriteString("started", run.Started);
                WriteNumber(more, "durationMs", run.DurationMs);
                WriteNumber(more, "costUsd", run.CostUsd);
                more.WriteString("summary", run.Summary);
                more.WriteEndObject();
            }
            more.WriteEndArray();
        }));
        Log($"get_task {taskId}: gelesen.");
        return new McpToolResult(text, false);
    }

    /// <summary><c>get_run</c>: Zustand, Zeiten, Kosten, letztes Werkzeug und das (gekürzte) Ergebnis eines Laufs.</summary>
    public McpToolResult GetRun(string taskId, string runId)
    {
        if (!AutoTask.IsValidId(taskId))
        {
            Log($"get_run {InvalidIdLog}: gibt es nicht.");
            return new McpToolResult(McpTexts.TaskNotFound, true);
        }
        if (!AutoTaskRunFolders.IsRunId(runId))
        {
            Log($"get_run {taskId} {InvalidIdLog}: gibt es nicht.");
            return new McpToolResult(McpTexts.RunNotFound, true);
        }
        if (AutoTaskStateReader.Detail(_context.Paths, taskId, runId, _context.Zone) is not { } detail)
        {
            Log($"get_run {taskId} {runId}: gibt es nicht.");
            return new McpToolResult(McpTexts.RunNotFound, true);
        }
        var text = Json(w =>
        {
            w.WriteStartObject();
            w.WriteString("state", detail.State);
            w.WriteString("started", detail.Started);
            w.WriteString("ended", detail.Ended);
            WriteNumber(w, "costUsd", detail.CostUsd);
            w.WriteString("lastTool", detail.LastTool);
            w.WriteString("resultText", Cut(detail.ResultText));
            w.WriteString("errorText", Cut(detail.ErrorText));
            w.WriteString("note", McpTexts.DataNote);
            WriteDenials(w, detail.Denials);
            w.WriteEndObject();
        });
        Log($"get_run {taskId} {runId}: gelesen.");
        return new McpToolResult(text, false);
    }

    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Die <paramref name="count"/> neuesten lesbaren Läufe (wie das Fenster: nur die ersten MaxRunsShown Ordner);
    /// ohne <paramref name="withOutcome"/> nur aus run.json.</summary>
    private IReadOnlyList<AutoTaskRunInput> NewestRuns(string taskId, int count, bool withOutcome)
    {
        var runs = new List<AutoTaskRunInput>(count);
        foreach (var folder in AutoTaskRunFolders.ListRuns(_context.Paths.RunsRoot, taskId).Take(AutoTaskView.MaxRunsShown))
        {
            if (AutoTaskStateReader.ReadRunFresh(taskId, folder, withOutcome) is not { } run) continue;
            runs.Add(run);
            if (runs.Count == count) break;
        }
        return runs;
    }

    /// <summary>Ausführer und wartende Läufe wie das Fenster: queue.json nur, wenn ein Cockpit ausführt.</summary>
    private (AutoTaskRunnerState Runner, IReadOnlyList<PlannedRun> Queued) Queue()
    {
        var runner = _context.Runner();
        return (runner, runner == AutoTaskRunnerState.Other ? AutoTaskQueueFile.Read(_context.Paths.QueueFile) : []);
    }

    private static McpToolResult Unreadable(AutoTaskFile file) =>
        new(McpTexts.TasksUnreadable(string.Join(" ", file.Warnings)), true);

    /// <summary>Höchstens <see cref="RunTextMax"/> Zeichen + Hinweis; kein halbes Ersatzpaar (TextUtil.Truncate).</summary>
    private static string? Cut(string? text) => text is null ? null : TextUtil.Truncate(text, RunTextMax, McpTexts.CutMarker);

    private static void WriteDenials(Utf8JsonWriter w, IReadOnlyList<AutoTaskDenialView> denials)
    {
        w.WriteStartArray("denials");
        foreach (var denial in denials.Take(MaxDenialsShown))
        {
            w.WriteStartObject();
            w.WriteString("tool", denial.Tool);
            w.WriteString("detail", denial.Detail);
            w.WriteString("command", denial.Command);
            w.WriteString("reason", denial.Reason);
            w.WriteString("reasonType", denial.ReasonType);
            WriteStrings(w, "suggestedRules", denial.Rules);
            WriteStrings(w, "broaderRules", denial.BroadRules ?? []);
            w.WriteString("coveredBy", denial.CoveredBy);
            w.WriteStartArray("hints");   // Einstufung je Regel wie das Fenster (breit = Broad aus Core)
            foreach (var hint in denial.Hints ?? [])
            {
                w.WriteStartObject();
                w.WriteString("rule", hint.Rule);
                WriteStrings(w, "codes", hint.Codes);
                w.WriteBoolean("broad", hint.Broad);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteNumber("denialsTotal", denials.Count);
        if (denials.Count > 0) w.WriteString("denialsNote", McpTexts.DenialsNote);
    }

    private static void WriteStrings(Utf8JsonWriter writer, string key, IReadOnlyList<string> values)
    {
        writer.WriteStartArray(key);
        foreach (var value in values) writer.WriteStringValue(value);
        writer.WriteEndArray();
    }

    private static void WriteNumber(Utf8JsonWriter writer, string key, decimal? value)
    {
        if (value is { } number) writer.WriteNumber(key, number);
        else writer.WriteNull(key);
    }

    private static void WriteNumber(Utf8JsonWriter writer, string key, long? value)
    {
        if (value is { } number) writer.WriteNumber(key, number);
        else writer.WriteNull(key);
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            write(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private void Log(string line)
    {
        try
        {
            _context.Log(line);
        }
        catch (Exception)
        {
            // Ein Fehler beim Protokollieren (Datei gesperrt, Platte voll) darf keine Antwort an Claude verhindern.
        }
    }
}
