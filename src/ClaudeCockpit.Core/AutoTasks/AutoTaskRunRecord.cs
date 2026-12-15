// AutoTaskRunRecord.cs – Datensatz eines Laufs (run.json im Laufordner): Termin, Start, Ende, Zustand, Prozess
// Stand: 2026-12-13
using System.Buffers;
using System.Text.Json;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Zustand eines Laufs.</summary>
public enum AutoTaskRunState { Waiting, Running, Done, ToolDenied, QuotaExhausted, Error, BudgetLimit, TimeLimit, Stopped, Aborted }

/// <summary>Datensatz eines Laufs in <c>run.json</c>. Regeln im Kopf der Datei.</summary>
public sealed record AutoTaskRunRecord(
    string TaskId,
    string RunId,
    DateTimeOffset? Scheduled,
    bool CatchUp,
    bool Manual,
    DateTimeOffset? Started,
    DateTimeOffset? Ended,
    AutoTaskRunState State,
    int? ExitCode,
    int? Pid,
    long? ProcessCreatedUtcTicks,
    string? Detail,
    IReadOnlyList<AutoTaskRunNote>? Notes = null,
    IReadOnlyList<string>? AllowedTools = null)
{
    /// <summary>Die Regeln (<c>--allowedTools</c>), mit denen der Lauf gestartet wurde; null = keine oder unbekannt (ältere Läufe).
    /// Gespeichert als <see cref="ValueList"/> (Gleichheit nach Inhalt, wie <c>AutoTask.AllowedTools</c>); eine leere Liste gilt als null.</summary>
    public IReadOnlyList<string>? AllowedTools { get; init => field = value is { Count: > 0 } ? new ValueList(value) : null; } = AllowedTools is { Count: > 0 } ? new ValueList(AllowedTools) : null;

    private static readonly (AutoTaskRunState State, string Name)[] StateNames =
    [
        (AutoTaskRunState.Waiting, "waiting"), (AutoTaskRunState.Running, "running"), (AutoTaskRunState.Done, "done"),
        (AutoTaskRunState.ToolDenied, "toolDenied"), (AutoTaskRunState.QuotaExhausted, "quotaExhausted"),
        (AutoTaskRunState.Error, "error"), (AutoTaskRunState.BudgetLimit, "budgetLimit"),
        (AutoTaskRunState.TimeLimit, "timeLimit"), (AutoTaskRunState.Stopped, "stopped"), (AutoTaskRunState.Aborted, "aborted"),
    ];

    /// <summary>Umkehrung von <see cref="StateName"/>: der Zustand zu einem Namen aus <c>run.json</c> bzw. <c>task-sessions.json</c>; unbekannt → false.</summary>
    internal static bool TryStateFromName(string? name, out AutoTaskRunState state)
    {
        var entry = StateNames.FirstOrDefault(s => s.Name == name);
        state = entry.State;
        return entry.Name is not null;
    }

    /// <summary>Name des Zustands wie in <c>run.json</c> („toolDenied“); ein unbekannter Wert als Zahl. Auch für die
    /// Ansicht des Fensters „Aufgaben“, damit Datei und Seite gleich heißen.</summary>
    internal static string StateName(AutoTaskRunState state) =>
        StateNames.FirstOrDefault(s => s.State == state).Name ?? ((int)state).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary><c>run.json</c> aus <paramref name="runFolder"/>; fehlt oder unlesbar → null (wirft nie).</summary>
    public static AutoTaskRunRecord? Read(string runFolder)
    {
        ArgumentNullException.ThrowIfNull(runFolder);
        if (AutoTaskStore.ReadSmallFile(Path.Combine(runFolder, AutoTaskRunFolders.RunFile)) is not { } raw) return null;
        using var doc = AutoTaskStore.ParseDocument(raw);   // fängt auch InvalidOperationException (Schlüssel mit \ud800)
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var root = doc.RootElement;
        try
        {
            var taskId = Text(root, "taskId") ?? throw new FormatException();
            var runId = Text(root, "runId") ?? throw new FormatException();
            var stateText = Text(root, "state") ?? throw new FormatException();
            var entry = StateNames.FirstOrDefault(s => s.Name == stateText);
            if (entry.Name is null) return null;
            return new AutoTaskRunRecord(
                taskId, runId, Time(root, "scheduled"), Bool(root, "catchUp"), Bool(root, "manual"),
                Time(root, "started"), Time(root, "ended"), entry.State, Int(root, "exitCode"), Int(root, "pid"),
                Long(root, "processCreatedUtcTicks"), Text(root, "detail"), AutoTaskRunNotes.ReadFrom(root), ReadAllowedTools(root));
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException)
        {
            return null;   // InvalidOperationException: ein Text mit einzelnem Ersatzzeichen (\ud800)
        }
    }

    /// <summary>Schreibt <c>run.json</c> in <paramref name="runFolder"/> atomar; wirft bei einem Datei-Fehler.</summary>
    public void Write(string runFolder)
    {
        ArgumentNullException.ThrowIfNull(runFolder);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, AutoTaskStore.WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("taskId", TaskId);
            writer.WriteString("runId", RunId);
            WriteTime(writer, "scheduled", Scheduled);
            writer.WriteBoolean("catchUp", CatchUp);
            writer.WriteBoolean("manual", Manual);
            WriteTime(writer, "started", Started);
            WriteTime(writer, "ended", Ended);
            writer.WriteString("state", StateNames.Single(s => s.State == State).Name);
            if (ExitCode is { } exitCode) writer.WriteNumber("exitCode", exitCode); else writer.WriteNull("exitCode");
            if (Pid is { } pid) writer.WriteNumber("pid", pid); else writer.WriteNull("pid");
            if (ProcessCreatedUtcTicks is { } ticks) writer.WriteNumber("processCreatedUtcTicks", ticks);
            else writer.WriteNull("processCreatedUtcTicks");
            writer.WriteString("detail", Detail);
            AutoTaskRunNotes.WriteTo(writer, Notes);
            if (AllowedTools is { Count: > 0 } allowed)
            {
                writer.WriteStartArray("allowedTools");
                foreach (var rule in allowed) writer.WriteStringValue(rule);
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
        AutoTaskStore.WriteAtomic(Path.Combine(runFolder, AutoTaskRunFolders.RunFile), buffer.WrittenSpan);
    }

    /// <summary>Liest <c>allowedTools</c> nachsichtig: fehlt, null, leer oder kaputt (keine
    /// Liste, ein Eintrag kein Text, mehr als <see cref="AutoTask.MaxRules"/> Einträge, Text mit einzelnem Ersatzzeichen) → null; der Lauf bleibt gültig.</summary>
    private static List<string>? ReadAllowedTools(JsonElement root)
    {
        try
        {
            if (!root.TryGetProperty("allowedTools", out var array) || array.ValueKind != JsonValueKind.Array) return null;
            var list = new List<string>();
            foreach (var item in array.EnumerateArray())
            {
                if (list.Count >= AutoTask.MaxRules || item.ValueKind != JsonValueKind.String || item.GetString() is not { } rule) return null;
                list.Add(rule);
            }
            return list.Count == 0 ? null : list;
        }
        catch (InvalidOperationException) { return null; }   // Text mit einzelnem Ersatzzeichen (\ud800)
    }

    private static void WriteTime(Utf8JsonWriter writer, string key, DateTimeOffset? time)
    {
        if (time is { } t) writer.WriteString(key, AutoTaskStore.FormatTime(t));
        else writer.WriteNull(key);
    }

    /// <summary>Wert des Schlüssels oder null (fehlt oder null).</summary>
    private static JsonElement? Value(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    private static string? Text(JsonElement obj, string key) => Value(obj, key) switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } v => v.GetString(),
        _ => throw new FormatException(),
    };

    private static bool Bool(JsonElement obj, string key) => Value(obj, key) switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        _ => throw new FormatException(),
    };

    private static int? Int(JsonElement obj, string key) => Value(obj, key) switch
    {
        null => null,
        { } v when v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) => n,
        _ => throw new FormatException(),
    };

    private static long? Long(JsonElement obj, string key) => Value(obj, key) switch
    {
        null => null,
        { } v when v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) => n,
        _ => throw new FormatException(),
    };

    private static DateTimeOffset? Time(JsonElement obj, string key) => Text(obj, key) switch
    {
        null => null,
        { } text when AutoTaskStore.TryParseTime(text, out var time) => time,
        _ => throw new FormatException(),
    };
}
