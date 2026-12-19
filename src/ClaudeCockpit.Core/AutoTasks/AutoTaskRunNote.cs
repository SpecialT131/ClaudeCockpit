// AutoTaskRunNote.cs – Hinweise eines Laufs als Code (run.json „notes“) und ihre Texte
// Stand: 2026-12-19
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Ein Hinweis eines Laufs: <c>Code</c> und Werte (Texte; null ohne Werte).</summary>
public sealed record AutoTaskRunNote(string Code, IReadOnlyDictionary<string, string>? Values)
{
    /// <summary>Verpasste Termine; <paramref name="count"/> ≤ 0 → null.</summary>
    public static AutoTaskRunNote? Missed(int count) =>
        count <= 0 ? null : With(AutoTaskRunNoteCodes.Missed, ("count", count.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Aufgabe „bitte prüfen“.</summary>
    public static AutoTaskRunNote NeedsReview() => new(AutoTaskRunNoteCodes.NeedsReview, null);

    /// <summary>„Erlauben“ abgelehnt: Claude hat den Auftrag nach dem Lauf geändert.</summary>
    public static AutoTaskRunNote AllowStale() => new(AutoTaskRunNoteCodes.AllowStale, null);

    /// <summary>Regeln abgelehnt (<paramref name="error"/> = Fehlertext des Prüfers).</summary>
    public static AutoTaskRunNote RulesRejected(string error) => With(AutoTaskRunNoteCodes.RulesRejected, ("error", error));

    /// <summary>Regeln nicht gespeichert (tasks.json belegt oder unlesbar).</summary>
    public static AutoTaskRunNote RulesNotSaved() => new(AutoTaskRunNoteCodes.RulesNotSaved, null);

    /// <summary>Claude ließ sich nicht starten (Code der Win32Exception, Programmdatei).</summary>
    public static AutoTaskRunNote StartFailed(int? win32Error, string? executable)
    {
        var values = new Dictionary<string, string>();
        if (win32Error is { } code) values["win32Error"] = code.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(executable)) values["executable"] = executable;
        return new(AutoTaskRunNoteCodes.StartFailed, values.Count == 0 ? null : values);
    }

    /// <summary>Start abgelehnt (<paramref name="error"/> = Text von <c>AutoTaskLaunch.Create</c>).</summary>
    public static AutoTaskRunNote LaunchRejected(string error) => With(AutoTaskRunNoteCodes.LaunchRejected, ("error", error));

    /// <summary>Start abgelehnt mit Grund (<paramref name="reason"/> aus <see cref="AutoTaskLaunchReasons"/>) und seinen Werten: <c>error</c>
    /// ist der Satz in der Sprache des Schreibers (für ältere Leser), dazu <c>reason</c> und die Werte; jeder Wert auf
    /// <see cref="AutoTaskRunNotes.MaxValueChars"/> gekürzt. Eigener Name, damit ein Aufruf nur mit einem Grund-Code nie an <see cref="LaunchRejected(string)"/>
    /// (fertiger Satz) bindet und den Code als Satz schreibt.</summary>
    public static AutoTaskRunNote LaunchRejectedWithReason(string reason, params (string Key, string Value)[] values)
    {
        var map = new Dictionary<string, string>();
        foreach (var (key, value) in values) map[key] = value;
        var sentence = TaskRunTexts.Current.LaunchRejected(reason, map) ?? reason;
        var all = new Dictionary<string, string> { ["error"] = Clip(sentence), ["reason"] = reason };
        foreach (var (key, value) in map) all[key] = Clip(value);
        return new(AutoTaskRunNoteCodes.LaunchRejected, all);
    }

    /// <summary>Regeln abgelehnt, weil die Aufgabe ungültig ist: <c>error</c> wie bisher „Aufgabe ungültig: ‹Feld›: ‹Prüfung›“ (Sprache
    /// des Schreibers), dazu <c>field</c> und <c>check</c>.</summary>
    public static AutoTaskRunNote RulesRejectedTask(string field, string check) =>
        new(AutoTaskRunNoteCodes.RulesRejected, new Dictionary<string, string>
        {
            ["error"] = Clip(TaskRunTexts.Current.TaskInvalid(field, check)),
            ["field"] = Clip(field),
            ["check"] = Clip(check),
        });

    /// <summary>Kürzt auf <see cref="AutoTaskRunNotes.MaxValueChars"/> Zeichen mit „…“ am Ende (nie in einem Ersatzpaar).</summary>
    private static string Clip(string value)
    {
        if (value.Length <= AutoTaskRunNotes.MaxValueChars) return value;
        var keep = AutoTaskRunNotes.MaxValueChars - 1;
        if (char.IsHighSurrogate(value[keep - 1])) keep--;
        return value[..keep] + "…";
    }

    /// <summary>Nach dem Ergebnis gestoppt.</summary>
    public static AutoTaskRunNote ForcedStopped() => new(AutoTaskRunNoteCodes.ForcedStopped, null);

    /// <summary>Nach dem Ergebnis wegen des Zeitlimits beendet.</summary>
    public static AutoTaskRunNote ForcedTimeLimit() => new(AutoTaskRunNoteCodes.ForcedTimeLimit, null);

    private static AutoTaskRunNote With(string code, (string Key, string Value) value) =>
        new(code, new Dictionary<string, string> { [value.Key] = value.Value });
}

/// <summary>Die Gründe eines abgelehnten Starts (Wert <c>reason</c> von <c>launchRejected</c> in <c>run.json</c>; nie umbenannt).</summary>
public static class AutoTaskLaunchReasons
{
    public const string TaskInvalid = "taskInvalid";
    public const string ForbiddenValue = "forbiddenValue";
    public const string ClaudeNotFound = "claudeNotFound";
    public const string TestNotExe = "testNotExe";
    public const string CmdOnly = "cmdOnly";
    public const string FolderNotAllowed = "folderNotAllowed";
    public const string FolderMissing = "folderMissing";
    public const string CommandTooLong = "commandTooLong";
}

/// <summary>Die Codes der Hinweise (stehen in <c>run.json</c>; nie umbenannt).</summary>
public static class AutoTaskRunNoteCodes
{
    public const string Missed = "missed";
    public const string ForcedStopped = "forcedStopped";
    public const string ForcedTimeLimit = "forcedTimeLimit";
    public const string NeedsReview = "needsReview";
    public const string AllowStale = "allowStale";
    public const string RulesRejected = "rulesRejected";
    public const string RulesNotSaved = "rulesNotSaved";
    public const string StartFailed = "startFailed";
    public const string LaunchRejected = "launchRejected";
}

/// <summary>Wo der Text erscheint (Wortlaut von „bitte prüfen“ unterscheidet sich).</summary>
public enum NoteSurface { Window, Central }

/// <summary>Texte, Anzeige und Verkettung der Hinweise eines Laufs (Regeln im Kopf der Datei).</summary>
public static class AutoTaskRunNotes
{
    /// <summary>Höchstzahl der Hinweise, die <c>Read</c> annimmt (mehr gilt als kaputt).</summary>
    public const int MaxNotes = 16;

    /// <summary>Höchstzahl der Werte je Hinweis.</summary>
    public const int MaxValues = 8;

    /// <summary>Höchstlänge eines Werts beim Lesen.</summary>
    public const int MaxValueChars = 4096;

    /// <summary>Text des Hinweises in der aktuellen Sprache; unbekannt oder unvollständig → der Code selbst.</summary>
    public static string Text(AutoTaskRunNote note, NoteSurface surface) =>
        TryText(note, surface, out var text) ? text : note?.Code ?? "";

    /// <summary>Text des Hinweises; false, wenn der Code unbekannt ist oder ein nötiger Wert fehlt oder nicht lesbar ist.</summary>
    public static bool TryText(AutoTaskRunNote? note, NoteSurface surface, out string text)
    {
        text = "";
        if (note?.Code is not { } code) return false;
        var texts = TaskRunTexts.Current;
        switch (code)
        {
            case AutoTaskRunNoteCodes.NeedsReview: text = surface == NoteSurface.Central ? texts.CentralNeedsReview : texts.NeedsReview; return true;
            case AutoTaskRunNoteCodes.AllowStale: text = texts.AllowStale; return true;
            case AutoTaskRunNoteCodes.RulesNotSaved: text = texts.RulesNotSaved; return true;
            case AutoTaskRunNoteCodes.ForcedStopped: text = texts.ForcedStopped; return true;
            case AutoTaskRunNoteCodes.ForcedTimeLimit: text = texts.ForcedTimeLimit; return true;
            case AutoTaskRunNoteCodes.Missed:
                if (Value(note, "count") is not { } count || !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1) return false;
                text = texts.Missed(n);
                return true;
            case AutoTaskRunNoteCodes.RulesRejected:
                if (Value(note, "field") is { } field && Value(note, "check") is { } check)
                {
                    text = texts.RulesRejected(texts.TaskInvalid(field, check));
                    return true;
                }
                if (Value(note, "error") is not { } error) return false;
                text = texts.RulesRejected(error);
                return true;
            case AutoTaskRunNoteCodes.LaunchRejected:
                if (Value(note, "reason") is { } reason && texts.LaunchRejected(reason, note.Values) is { } reasoned)
                {
                    text = reasoned;
                    return true;
                }
                if (Value(note, "error") is not { } launch) return false;
                text = launch;
                return true;
            case AutoTaskRunNoteCodes.StartFailed:
                int? win32 = null;
                if (Value(note, "win32Error") is { } code32)
                {
                    if (!int.TryParse(code32, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)) return false;
                    win32 = parsed;
                }
                text = texts.StartFailed(win32, Value(note, "executable"));
                return true;
            default:
                return false;
        }
    }

    /// <summary>Was der Leser zeigt: die Texte aller Hinweise (mit „ · “ verbunden), sonst <paramref name="detail"/> wie gespeichert, nur
    /// mit den fünf gepinnten Sätzen in der Sprache des Lesers.</summary>
    public static string? Display(IReadOnlyList<AutoTaskRunNote>? notes, string? detail, NoteSurface surface)
    {
        if (notes is null || notes.Count == 0) return TaskRunLegacy.Reword(detail, surface);
        string? joined = null;
        foreach (var note in notes)
        {
            if (!TryText(note, surface, out var text)) return TaskRunLegacy.Reword(detail, surface);
            joined = AutoTaskRunPolicy.JoinDetail(joined, text);
        }
        return joined ?? TaskRunLegacy.Reword(detail, surface);
    }

    /// <summary>Die Hinweise mit <paramref name="added"/> am Ende (null → unverändert; ohne beides null).</summary>
    public static IReadOnlyList<AutoTaskRunNote>? Join(IReadOnlyList<AutoTaskRunNote>? existing, AutoTaskRunNote? added)
    {
        if (added is null) return existing;
        return existing is null ? [added] : [.. existing, added];
    }

    private static string? Value(AutoTaskRunNote note, string key) =>
        note.Values is { } values && values.TryGetValue(key, out var value) ? value : null;

    // ── Datei (run.json) ──

    /// <summary>Liest den Schlüssel <c>notes</c>; fehlt, null oder kaputt (kein Array, Eintrag ohne Code, Werte keine Texte,
    /// zu viele) → null. Wirft nie.</summary>
    internal static IReadOnlyList<AutoTaskRunNote>? ReadFrom(JsonElement root)
    {
        try { return ReadChecked(root); }
        catch (InvalidOperationException) { return null; }   // Text mit einzelnem Ersatzzeichen
    }

    private static IReadOnlyList<AutoTaskRunNote>? ReadChecked(JsonElement root)
    {
        if (!root.TryGetProperty("notes", out var array) || array.ValueKind != JsonValueKind.Array) return null;
        var list = new List<AutoTaskRunNote>();
        foreach (var item in array.EnumerateArray())
        {
            if (list.Count >= MaxNotes || item.ValueKind != JsonValueKind.Object) return null;
            if (!item.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.String) return null;
            var codeText = code.GetString();
            if (string.IsNullOrEmpty(codeText)) return null;
            Dictionary<string, string>? values = null;
            if (item.TryGetProperty("values", out var raw) && raw.ValueKind != JsonValueKind.Null)
            {
                if (raw.ValueKind != JsonValueKind.Object) return null;
                values = [];
                foreach (var property in raw.EnumerateObject())
                {
                    if (values.Count >= MaxValues || property.Value.ValueKind != JsonValueKind.String) return null;
                    var text = property.Value.GetString();
                    if (text is null || text.Length > MaxValueChars) return null;
                    values[property.Name] = text;
                }
                if (values.Count == 0) values = null;
            }
            list.Add(new AutoTaskRunNote(codeText, values));
        }
        return list.Count == 0 ? null : list;
    }

    /// <summary>Schreibt den Schlüssel <c>notes</c> (null ohne Hinweise).</summary>
    internal static void WriteTo(Utf8JsonWriter writer, IReadOnlyList<AutoTaskRunNote>? notes)
    {
        if (notes is null || notes.Count == 0) { writer.WriteNull("notes"); return; }
        writer.WriteStartArray("notes");
        foreach (var note in notes)
        {
            writer.WriteStartObject();
            writer.WriteString("code", note.Code);
            if (note.Values is { Count: > 0 } values)
            {
                writer.WriteStartObject("values");
                foreach (var (key, value) in values) writer.WriteString(key, value);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
