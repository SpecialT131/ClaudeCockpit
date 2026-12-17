// McpTools.cs – die Werkzeuge des Servers „cockpit-aufgaben“ hinter dem Dispatcher (IMcpTools)
// Stand: 2026-12-17
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Werkzeuge des Servers (Regeln im Kopf der Datei).</summary>
public sealed class McpTools(McpContext context) : IMcpTools
{
    /// <summary>Wartezeit auf den Mutex der Aufgaben-Datei (Global Constraints „Grenzen“, wie das Fenster).</summary>
    public static readonly TimeSpan MutexWait = TimeSpan.FromSeconds(2);

    private const string TaskIdField = "task_id";
    private const string RunIdField = "run_id";
    private const string NameField = "name", PromptField = "prompt", ScheduleField = "schedule", ModelField = "model",
        EffortField = "effort", MaxMinutesField = "max_minutes", ToastField = "toast_on_done", ActiveField = "active", ProposedField = "proposed_tools";

    /// <summary>Schlüssel der Fehler aus AutoTask.Validate → Feldname im Schema, in der Reihenfolge der Meldung.</summary>
    private static readonly (string Key, string Field)[] ErrorFields =
    [
        ("name", NameField), ("prompt", PromptField), ("schedule", ScheduleField), ("model", ModelField), ("effort", EffortField),
        ("maxMinutes", MaxMinutesField), ("proposedTools", ProposedField), ("folder", "folder"), ("allowedTools", "allowedTools"), ("maxBudgetUsd", "maxBudgetUsd"),
    ];

    private readonly McpContext _context = context ?? throw new ArgumentNullException(nameof(context));
    private readonly McpTaskReader _reader = new(context);
    private readonly McpRunRequests _requests = new(context);

    /// <inheritdoc/>
    public IReadOnlyList<McpToolDefinition> Definitions => McpToolCatalog.All;

    /// <inheritdoc/>
    public Task<McpToolResult> CallAsync(string name, JsonElement arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tool = McpToolCatalog.Find(name) ?? throw new ArgumentException("Unbekanntes Werkzeug.", nameof(name));
        if (McpInput.Read(tool, arguments, out var error, out var fields) is not { } args)
        {
            Log($"{tool.Name}: abgelehnt: Fehler in {string.Join(", ", fields)}.");
            return Done(error ?? McpTexts.InternalError, isError: true);
        }

        // Kennungen vor jedem Dateizugriff.
        var taskId = args.Text(TaskIdField);
        if (args.Has(TaskIdField) && !AutoTask.IsValidId(taskId))
        {
            Log($"{tool.Name} {McpTaskReader.InvalidIdLog}: gibt es nicht.");
            return Done(McpTexts.TaskNotFound, isError: true);
        }
        var runId = args.Text(RunIdField);
        if (args.Has(RunIdField) && !AutoTaskRunFolders.IsRunId(runId))
        {
            Log($"{tool.Name} {taskId} {McpTaskReader.InvalidIdLog}: gibt es nicht.");
            return Done(McpTexts.RunNotFound, isError: true);
        }

        if (tool.Name is McpToolCatalog.CreateTask or McpToolCatalog.UpdateTask && ProposalError(args) is { } proposalError)
        {
            Log($"{tool.Name}{(taskId is null ? "" : " " + taskId)}: abgelehnt: Fehler in {ProposedField}.");
            return Done(proposalError, isError: true);
        }

        // Jetzt starten und Stoppen warten bis 10 s auf das Abholen – asynchron über context.Delay.
        if (tool.Name == McpToolCatalog.RunTaskNow) return _requests.RunNowAsync(taskId!, ct);
        if (tool.Name == McpToolCatalog.StopTaskRun) return _requests.StopAsync(taskId!, runId!, ct);

        var result = tool.Name switch
        {
            McpToolCatalog.ListTasks => _reader.List(),
            McpToolCatalog.GetTask => _reader.Get(taskId!),
            McpToolCatalog.GetRun => _reader.GetRun(taskId!, runId!),
            McpToolCatalog.CreateTask => Create(args),
            McpToolCatalog.UpdateTask => Update(taskId!, args),
            McpToolCatalog.SetTaskActive => SetActive(taskId!, args.Bool(ActiveField) == true),
            _ => throw new ArgumentException("Unbekanntes Werkzeug.", nameof(name)),
        };
        return Task.FromResult(result);
    }

    /// <summary>Wartet auf die Nachfolgen von run_task_now und stop_task_run.</summary>
    internal Task WhenIdleAsync() => _requests.WhenIdleAsync();

    // ---------------------------------------------------------------------------------------------------------------
    // create_task, update_task, set_task_active

    private McpToolResult Create(McpArgs args)
    {
        const string tool = McpToolCatalog.CreateTask;
        if (!TryReadSchedule(args, out var schedule, out var scheduleError))
        {
            Log($"{tool}: abgelehnt: Fehler in {ScheduleField}.");
            return Error(McpTexts.NotCreated([Problem(ScheduleField, scheduleError)]));
        }
        if (string.IsNullOrEmpty(_context.Folder) || !_context.DirectoryExists(_context.Folder))
        {
            Log($"{tool}: abgelehnt: Ordner fehlt.");
            return Error(McpTexts.FolderMissing);
        }

        var now = LocalNow();
        var normalized = McpSchedules.Normalize(schedule, Today(now), out var note);
        var input = new McpNewTask(args.Text(NameField)!, args.Text(PromptField)!, normalized, args.Text(ModelField), args.Text(EffortField),
            args.Int(MaxMinutesField), args.Bool(ToastField), args.Texts(ProposedField));
        AutoTask? created = null;
        IReadOnlyDictionary<string, string> errors = ReadOnlyDictionary<string, string>.Empty;
        var file = Change(out var tooLarge, list =>
        {
            var result = McpTaskEdits.Create(list, input, _context.Folder, now, out var c, out var e);
            created = c;
            errors = e;
            return result;
        });
        if (file is null) return FileProblem(tool, tooLarge);
        if (created is null) return Rejected(tool, errors, McpTexts.NotCreated);

        if (created.ProposedTools.Count > 0)
        {
            var count = created.ProposedTools.Count;
            Log($"{tool} {created.Id}: angelegt{(note is null ? "" : ", Takt angepasst")}, Vorschlag ({count} Regeln), zur Prüfung pausiert.");
            return Ok(WithNote(McpTexts.CreatedForReview(created.Id, count), note));
        }
        Log(note is null ? $"{tool} {created.Id}: angelegt." : $"{tool} {created.Id}: angelegt, Takt angepasst.");
        return Ok(WithNote(McpTexts.Created(created.Id, NextRun(created, now)), note));
    }

    private McpToolResult Update(string taskId, McpArgs args)
    {
        var who = $"{McpToolCatalog.UpdateTask} {taskId}";
        AutoTaskSchedule? schedule = null;
        if (args.Has(ScheduleField))
        {
            if (!TryReadSchedule(args, out var read, out var scheduleError))
            {
                Log($"{who}: abgelehnt: Fehler in {ScheduleField}.");
                return Error(McpTexts.NotChanged([Problem(ScheduleField, scheduleError)]));
            }
            schedule = read;
        }

        var now = LocalNow();
        string? note = null;
        if (schedule is not null) schedule = McpSchedules.Normalize(schedule, Today(now), out note);
        var changes = new McpTaskChanges(args.Text(NameField), args.Text(PromptField), schedule, args.Has(ModelField), args.Text(ModelField),
            args.Has(EffortField), args.Text(EffortField), args.Int(MaxMinutesField), args.Bool(ToastField), args.Texts(ProposedField));
        if (changes.IsEmpty)
        {
            Log($"{who}: abgelehnt: nichts zu ändern.");
            return Error(McpTexts.NothingToChange);
        }

        McpUpdateOutcome? outcome = null;
        var file = Change(out var tooLarge, list =>
        {
            var result = McpTaskEdits.Update(list, taskId, changes, now, out var o);
            outcome = o;
            return result;
        });
        if (file is null) return FileProblem(who, tooLarge);
        if (outcome is not { Found: true })
        {
            Log($"{who}: gibt es nicht.");
            return Error(McpTexts.TaskNotFoundIn(file.Warnings));
        }
        if (outcome.Errors.Count > 0) return Rejected(who, outcome.Errors, McpTexts.NotChanged);
        if (outcome.Task is not { } saved)
        {
            Log($"{who}: nichts geändert.");
            return Ok(WithNote(outcome.AllAlreadyAllowed ? McpTexts.NothingChanged + " " + McpTexts.AllAlreadyAllowedNote : McpTexts.NothingChanged, note));
        }

        var named = string.Join(", ", Named(changes));
        if (outcome.Proposed > 0)
        {
            var only = changes.ProposedTools is not null && Named(changes).Count() == 1;
            Log(only
                ? $"{who}: Vorschlag ({outcome.Proposed} Regeln), zur Prüfung pausiert."
                : $"{who}: geändert ({named}), Vorschlag ({outcome.Proposed} Regeln), zur Prüfung pausiert.");
            return Ok(WithNote(McpTexts.ChangedForReview(taskId, outcome.Proposed), note));
        }
        if (outcome.PausedForReview)
        {
            Log($"{who}: geändert ({named}), pausiert mit bitte prüfen.");
            var paused = McpTexts.ChangedForReview(taskId);
            if (outcome.AllAlreadyAllowed) paused += " " + McpTexts.AllAlreadyAllowedNote;   // der Vorschlag verschwindet sonst stumm
            return Ok(WithNote(paused, note));
        }
        Log($"{who}: geändert ({named}).");
        var text = McpTexts.Changed(taskId, saved.Active, NextRun(saved, now));
        if (saved.NeedsReview) text += " " + McpTexts.StillNeedsReviewNote;
        if (outcome.AllAlreadyAllowed) text += " " + McpTexts.AllAlreadyAllowedNote;
        return Ok(WithNote(text, note));
    }

    private McpToolResult SetActive(string taskId, bool active)
    {
        var who = $"{McpToolCatalog.SetTaskActive} {taskId}";
        var now = LocalNow();
        var state = McpSetActiveResult.NotFound;
        var file = Change(out var tooLarge, list =>
        {
            var result = McpTaskEdits.SetActive(list, taskId, active, now, out var s);
            state = s;
            return result;
        });
        if (file is null) return FileProblem(who, tooLarge);
        switch (state)
        {
            case McpSetActiveResult.NotFound:
                Log($"{who}: gibt es nicht.");
                return Error(McpTexts.TaskNotFoundIn(file.Warnings));
            case McpSetActiveResult.NeedsReview:
                Log($"{who}: abgelehnt: bitte prüfen.");
                return Error(McpTexts.ResumeNeedsReview);
            case McpSetActiveResult.Unchanged:
                Log($"{who}: schon {(active ? "aktiv" : "pausiert")}, nichts geändert.");
                return Ok(active ? McpTexts.AlreadyActive : McpTexts.AlreadyPaused);
            default:
                Log($"{who}: {(active ? "fortgesetzt" : "pausiert")}.");
                if (!active) return Ok(McpTexts.Paused(taskId));
                var saved = file.Tasks.FirstOrDefault(t => t is not null && string.Equals(t.Id, taskId, StringComparison.Ordinal));
                return Ok(McpTexts.Resumed(taskId, saved is null ? null : NextRun(saved, now)));
        }
    }

    // ---- Bausteine

    /// <summary>Ändert tasks.json unter dem Mutex (context.TasksMutexName, <see cref="MutexWait"/>); null = nichts geschrieben,
    /// weil die Datei belegt, ganz unlesbar oder nicht schreibbar ist.</summary>
    private AutoTaskFile? Change(out bool tooLarge, Func<IReadOnlyList<AutoTask>, IReadOnlyList<AutoTask>> change) =>
        AutoTaskStore.Update(_context.Paths.TasksFile, change, MutexWait, _context.TasksMutexName, out tooLarge);

    /// <summary>Update lieferte null: zu groß, unlesbar (mit dem Grund) oder belegt –
    /// alles „nichts geändert“.</summary>
    private McpToolResult FileProblem(string who, bool tooLarge)
    {
        if (tooLarge)
        {
            Log($"{who}: abgelehnt: Aufgaben-Datei wäre zu groß.");
            return Error(McpTexts.TasksTooLarge);
        }
        var file = AutoTaskStore.Read(_context.Paths.TasksFile);
        if (file.Unreadable)
        {
            Log($"{who}: abgelehnt: Aufgaben-Datei unlesbar.");
            return Error(McpTexts.TasksUnreadableUnchanged(string.Join(" ", file.Warnings)));
        }
        Log($"{who}: abgelehnt: Aufgaben-Datei belegt oder nicht schreibbar.");
        return Error(McpTexts.TasksBusy);
    }

    /// <summary>Fehler je Feld aus AutoTaskEdits.Save → isError mit „‹feld›: ‹Satz›“; ins Protokoll nur die Feldnamen.</summary>
    private McpToolResult Rejected(string who, IReadOnlyDictionary<string, string> errors, Func<IEnumerable<string>, string> text)
    {
        var ordered = ErrorFields.Where(f => errors.ContainsKey(f.Key)).Select(f => (f.Field, Sentence: errors[f.Key]))
            .Concat(errors.Where(e => !ErrorFields.Any(f => f.Key == e.Key)).Select(e => (Field: e.Key, Sentence: e.Value)))
            .ToArray();
        Log($"{who}: abgelehnt: Fehler in {string.Join(", ", ordered.Select(o => o.Field))}.");
        return Error(text(ordered.Select(o => Problem(o.Field, o.Sentence))));
    }

    /// <summary>Takt aus der Eingabe in der Form von tasks.json (ohne Validate); false mit dem Grund bei einem Formfehler.</summary>
    private static bool TryReadSchedule(McpArgs args, [NotNullWhen(true)] out AutoTaskSchedule? schedule, out string error)
    {
        if (args.Raw(ScheduleField) is not { } value)
        {
            schedule = null;
            error = McpTexts.MissingField(ScheduleField);   // create_task verlangt es schon im Schema
            return false;
        }
        schedule = AutoTaskStore.ReadDraftSchedule(value, out var problem);
        error = problem ?? "Der Takt ist ungültig.";
        return schedule is not null;
    }

    /// <summary>Prüft proposed_tools (McpInput prüft nur den Typ): 1 bis AutoTask.MaxRules Elemente, jedes ein Text mit höchstens
    /// AutoTask.MaxRuleChars Zeichen; Element-Pfad „proposed_tools[i]“ (ab 0). null = in Ordnung oder nicht genannt.</summary>
    private static string? ProposalError(McpArgs args)
    {
        if (args.Raw(ProposedField) is not { ValueKind: JsonValueKind.Array } list) return null;
        var count = list.GetArrayLength();
        if (count < 1 || count > AutoTask.MaxRules) return McpTexts.ListSize(ProposedField, 1, AutoTask.MaxRules);
        var index = 0;
        foreach (var item in list.EnumerateArray())
        {
            var path = $"{ProposedField}[{index}]";
            string? text = null;
            if (item.ValueKind == JsonValueKind.String)
            {
                try
                {
                    text = item.GetString();
                }
                catch (InvalidOperationException)
                {
                    text = null;   // einzelnes Ersatzzeichen: kein gültiger Text
                }
            }
            if (text is null) return McpTexts.WrongType(path, "ein Text");
            if (text.Length > AutoTask.MaxRuleChars) return McpTexts.TooLong(path, AutoTask.MaxRuleChars);
            index++;
        }
        return null;
    }

    /// <summary>Die genannten Felder von update_task (für das Protokoll).</summary>
    private static IEnumerable<string> Named(McpTaskChanges changes)
    {
        if (changes.Name is not null) yield return NameField;
        if (changes.Prompt is not null) yield return PromptField;
        if (changes.Schedule is not null) yield return ScheduleField;
        if (changes.SetModel) yield return ModelField;
        if (changes.SetEffort) yield return EffortField;
        if (changes.MaxMinutes is not null) yield return MaxMinutesField;
        if (changes.ToastOnDone is not null) yield return ToastField;
        if (changes.ProposedTools is not null) yield return ProposedField;
    }

    /// <summary>Nächster Termin einer aktiven Aufgabe wie list_tasks (AutoTaskView, ISO in Ortszeit), sonst null.</summary>
    private string? NextRun(AutoTask task, DateTimeOffset now) =>
        task.Active ? AutoTaskView.Preview(task.Schedule, null, now, _context.Zone).Next.FirstOrDefault() : null;

    private DateTimeOffset LocalNow() => TimeZoneInfo.ConvertTime(_context.Time.GetUtcNow(), _context.Zone);

    private static DateOnly Today(DateTimeOffset localNow) => DateOnly.FromDateTime(localNow.DateTime);

    private static string Problem(string field, string sentence) => $"{field}: {sentence}";

    private static string WithNote(string text, string? note) => note is null ? text : text + " " + note;

    private static McpToolResult Ok(string text) => new(text, false);

    private static McpToolResult Error(string text) => new(text, true);

    private static Task<McpToolResult> Done(string text, bool isError) => Task.FromResult(new McpToolResult(text, isError));

    private void Log(string line)
    {
        try
        {
            _context.Log(line);
        }
        catch (Exception)
        {
            // Ein Fehler beim Protokollieren darf keine Antwort an Claude verhindern.
        }
    }
}
