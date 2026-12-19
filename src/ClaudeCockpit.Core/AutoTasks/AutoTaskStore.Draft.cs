// AutoTaskStore.Draft.cs – Entwurf einer Aufgabe aus dem Fenster „Aufgaben“ (task-save), Takt der Vorschau (task-preview)
//                          und die Namen und Formate der Datei für die Ansicht des Fensters
// Stand: 2026-12-18
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.AutoTasks;

public static partial class AutoTaskStore
{
    /// <summary>Höchstzahl der Uhrzeiten eines Entwurfs (mehr lässt der Mindestabstand von 1 Stunde nicht zu).</summary>
    internal const int DraftMaxTimes = 24;

    /// <summary>Höchstzahl der Wochentage eines Entwurfs.</summary>
    internal const int DraftMaxDays = 7;

    /// <summary>Höchstzahl der Regeln für <c>--allowedTools</c> in einem Entwurf und in <c>task-allow</c>.</summary>
    internal const int DraftMaxRules = AutoTask.MaxRules;

    /// <summary>Höchstlänge einer Regel in einem Entwurf und in <c>task-allow</c> (wie AutoTask.Validate).</summary>
    internal const int DraftMaxRuleChars = AutoTask.MaxRuleChars;

    /// <summary>Entwurf aus <c>task-save</c> (Regeln im Kopf der Datei): false = Nachricht verwerfen; sonst true mit
    /// <paramref name="draft"/> oder, bei Formfehlern, mit <paramref name="errors"/> je Feld (dann ist der Entwurf null).</summary>
    internal static bool TryReadDraft(JsonElement item, out string? id, out AutoTask? draft, out IReadOnlyDictionary<string, string> errors)
    {
        id = null;
        draft = null;
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        errors = problems;
        if (item.ValueKind != JsonValueKind.Object) return false;
        try
        {
            if (Optional(item, "id") is { } idValue)
            {
                if (idValue.ValueKind != JsonValueKind.String || idValue.GetString() is not { } text || !AutoTask.IsValidId(text))
                    return false;
                id = text;
            }
        }
        catch (InvalidOperationException)
        {
            return false;   // einzelnes Ersatzzeichen in der Kennung oder in einem Schlüssel
        }

        var name = Field(problems, "name", () => Text(Required(item, "name"), "name"), "");
        var prompt = Field(problems, "prompt", () => Text(Required(item, "prompt"), "prompt"), "");
        var folder = Field(problems, "folder", () => Text(Required(item, "folder"), "folder"), "");
        var schedule = Field<AutoTaskSchedule?>(problems, "schedule", () => DraftSchedule(Required(item, "schedule")), null);
        var model = Field<string?>(problems, "model", () => OptionalText(item, "model"), null);
        var effort = Field<string?>(problems, "effort", () => OptionalText(item, "effort"), null);
        var approval = Field(problems, "approval", () => Approval(Required(item, "approval")), ApprovalMode.Inherit);
        var allowed = Field<IReadOnlyList<string>>(problems, "allowedTools", () => DraftRules(Required(item, "allowedTools")), []);
        var budget = Field<decimal?>(problems, "maxBudgetUsd",
            () => Optional(item, "maxBudgetUsd") is { } value ? Decimal(value, "maxBudgetUsd") : null, null);
        var maxMinutes = Field(problems, "maxMinutes", () => Int(Required(item, "maxMinutes"), "maxMinutes"), 0);
        var toastOnDone = Field(problems, "toastOnDone", () => Bool(Required(item, "toastOnDone"), "toastOnDone"), false);
        var active = Field(problems, "active", () => Bool(Required(item, "active"), "active"), false);
        if (problems.Count > 0 || schedule is null) return true;

        draft = new AutoTask(id ?? "", name, prompt, folder, schedule, model, effort, approval, allowed, budget, maxMinutes,
            toastOnDone, active, CreatedAt: default, ActiveSince: default, LastScheduledRun: null);
        return true;
    }

    /// <summary>Takt aus <c>task-preview</c> (Form wie im Entwurf, ohne Validate): der Takt oder null mit dem Grund, warum
    /// seine Form nicht stimmt. Ob <c>schedule</c> ein Objekt ist, prüft der Parser vorher.</summary>
    internal static AutoTaskSchedule? ReadDraftSchedule(JsonElement value, out string? error)
    {
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        var schedule = Field<AutoTaskSchedule?>(problems, "schedule", () => DraftSchedule(value), null);
        error = problems.GetValueOrDefault("schedule");
        return schedule;
    }

    /// <summary>Regel eines Entwurfs bzw. von <c>task-allow</c> zu lang?</summary>
    internal static bool IsDraftRuleTooLong(string rule) => rule.Length > DraftMaxRuleChars;

    // ---- Namen und Formate der Datei (für AutoTaskView)

    /// <summary>Name der Takt-Art wie in der Datei („everyHours“); unbekannter Wert als Name des Enums.</summary>
    internal static string KindName(ScheduleKind kind) => KindNames.FirstOrDefault(k => k.Kind == kind).Name ?? kind.ToString();

    /// <summary>Name des Freigabemodus wie in der Datei („acceptEdits“); unbekannter Wert als Name des Enums.</summary>
    internal static string ApprovalName(ApprovalMode mode) => ApprovalNames.FirstOrDefault(a => a.Mode == mode).Name ?? mode.ToString();

    /// <summary>Uhrzeit wie in der Datei („15:00“).</summary>
    internal static string ClockText(TimeOnly time) => FormatClock(time);

    /// <summary>Datum wie in der Datei („2026-11-17“).</summary>
    internal static string DateText(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Einmaliger Termin wie in der Datei („2026-11-20T15:00“, Ortszeit ohne Zone).</summary>
    internal static string OnceAtText(DateTime onceAt) => FormatOnceAt(onceAt);

    // ---- Leser des Entwurfs

    /// <summary>Liest ein Feld; ein Formfehler kommt unter <paramref name="key"/> in <paramref name="problems"/>, dann gilt
    /// <paramref name="fallback"/>.</summary>
    private static T Field<T>(Dictionary<string, string> problems, string key, Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (EntryException e)
        {
            problems.TryAdd(key, e.Message);
        }
        catch (InvalidOperationException)
        {
            problems.TryAdd(key, TaskCheckTexts.Current.TextInvalid);   // z. B. ein einzelnes Ersatzzeichen (\ud800)
        }
        return fallback;
    }

    /// <summary>Optionaler Text: fehlt, null oder "" → null; sonst muss es ein Text sein.</summary>
    private static string? OptionalText(JsonElement obj, string key) =>
        Optional(obj, key) is { } value && Text(value, key) is { Length: > 0 } text ? text : null;

    private static AutoTaskSchedule DraftSchedule(JsonElement value)
    {
        var schedule = ReadSchedule(value);
        if (schedule.Times is { Count: > DraftMaxTimes })
            throw new EntryException(TaskCheckTexts.Current.DraftTimesTooMany(DraftMaxTimes));
        if (schedule.Days is { Count: > DraftMaxDays })
            throw new EntryException(TaskCheckTexts.Current.DraftDaysTooMany(DraftMaxDays));
        return schedule;
    }

    private static string[] DraftRules(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array) throw Wrong("allowedTools", TaskCheckTexts.Current.IsNotList);
        if (value.GetArrayLength() > DraftMaxRules) throw new EntryException(TaskCheckTexts.Current.RulesTooMany(DraftMaxRules));
        var rules = new string[value.GetArrayLength()];
        var i = 0;
        foreach (var item in value.EnumerateArray())
        {
            var rule = Text(item, "allowedTools");
            if (IsDraftRuleTooLong(rule)) throw new EntryException(TaskCheckTexts.Current.RuleTooLong(DraftMaxRuleChars));
            rules[i++] = rule;
        }
        return rules;
    }
}
