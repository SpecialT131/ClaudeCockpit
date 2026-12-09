// StatsTexts.cs – Meldungen zu Zeitraum, Filter und Matrix Bereich × Filter
// Stand: 2026-12-02
using System.Globalization;

namespace ClaudeCockpit.Core.Stats;

public static class StatsTexts
{
    public const string PeriodValues = "today, yesterday, 7d, 30d, month, all";
    public const string WhoValues = "all, main, agents";

    private const int NameLimit = 80;
    private const int ListLimit = 10;

    // ----- Zeitraum -----

    public static string UnknownPeriod(string value) =>
        $"Unbekannter Zeitraum „{Clip(value)}“. Erlaubt: {PeriodValues}, oder from und to (JJJJ-MM-TT).";

    public static string PeriodAndFromTo =>
        "Zeitraum: entweder period oder from/to angeben, nicht beides.";

    public static string ToWithoutFrom =>
        "Zeitraum: to braucht auch from (JJJJ-MM-TT).";

    public static string BadDate(string name, string value) =>
        $"Ungültiges Datum für {name}: „{Clip(value)}“. Erwartet JJJJ-MM-TT.";

    public static string MonthNeedsPeriodMonth =>
        "month gilt nur mit period = month (oder ohne period).";

    public static string TooEarly(DateOnly day) =>
        $"Der Tag {day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} liegt vor 2000-01-01; frühere Tage gibt es nicht.";

    public static string BadMonth(string value) =>
        $"Ungültiger Monat „{Clip(value)}“. Erwartet JJJJ-MM, z. B. 2026-10.";

    public static string FutureMonth(string value) =>
        $"Der Monat {Clip(value)} liegt in der Zukunft.";

    public static string FromAfterToday(DateOnly from, DateOnly today) =>
        $"from {Date(from)} liegt nach heute ({Date(today)}).";

    public static string FromAfterTo(DateOnly from, DateOnly to) =>
        $"from {Date(from)} liegt nach to {Date(to)}.";

    // ----- Filter -----

    public static string DotWithoutSession =>
        "project „.“ braucht eine Sitzung des Cockpits mit bekanntem Ordner; Projekt mit Namen oder Ordner angeben.";

    public static string AmbiguousProject(string value, IReadOnlyList<string> folders) =>
        $"Der Projektname „{Clip(value)}“ ist mehrdeutig: {string.Join("; ", folders.Take(ListLimit).Select(Clip))}. Den Ordner angeben.";

    public static string UnknownProject(string value, IReadOnlyList<string> names)
    {
        var shown = names.Take(ListLimit).Select(Clip).ToList();
        var more = names.Count > ListLimit ? $" (und {names.Count - ListLimit} weitere)" : "";
        return shown.Count == 0
            ? $"Projekt „{Clip(value)}“ unbekannt; die Statistik kennt noch kein Projekt."
            : $"Projekt „{Clip(value)}“ unbekannt. Bekannt: {string.Join(", ", shown)}{more}.";
    }

    public static string SessionTooShort(string value) =>
        $"Die Sitzungskennung „{Clip(value)}“ ist zu kurz: mindestens 8 Zeichen.";

    public static string UnknownSession(string value) =>
        $"Sitzung „{Clip(value)}“ unbekannt.";

    public static string AmbiguousSession(string value, IReadOnlyList<string> ids) =>
        $"Die Sitzungskennung „{Clip(value)}“ ist mehrdeutig: {string.Join(", ", ids.Take(5).Select(Clip))}{(ids.Count > 5 ? ", …" : "")}. Mehr Zeichen angeben.";

    public static string UnknownModel(string value, IReadOnlyList<string> names)
    {
        var shown = names.Take(ListLimit).Select(Clip).ToList();
        return shown.Count == 0
            ? $"Modell „{Clip(value)}“ unbekannt; die Statistik kennt noch kein Modell."
            : $"Modell „{Clip(value)}“ unbekannt. Bekannt: {string.Join(", ", shown)}{(names.Count > ListLimit ? ", …" : "")}.";
    }

    public static string AmbiguousModel(string value, IReadOnlyList<string> ids) =>
        $"Der Modellname „{Clip(value)}“ ist mehrdeutig: {string.Join(", ", ids.Take(ListLimit).Select(Clip))}. Die Kennung angeben.";

    public static string UnknownWho(string value) =>
        $"Unbekannter Wert für who: „{Clip(value)}“. Erlaubt: {WhoValues}.";

    // ----- Matrix -----

    public static string NoToolFilter(IReadOnlyList<string> names) =>
        $"Für Werkzeuge gibt es keine Angabe zu {JoinNames(names)}.";

    public static string RunsColumnMissing(IReadOnlyList<string> names) =>
        $"Die Spalte Läufe fehlt: Für Läufe gibt es keine Angabe zu {JoinNames(names)}.";

    public static string ContextMissing(IReadOnlyList<string> reasons) =>
        $"Kontext und Grundlast fehlen: Sie gelten nur für Hauptantworten; ausgeschlossen durch {JoinNames(reasons)}.";

    // ----- Abfragen: erlaubte Werte, Namen ohne Daten, Hinweise -----

    public const string SortValues = "share, answers, tokens, calls, est, name";
    public const string StepValues = "day, week, month";
    public const string SplitValues = "none, model, project, who, effort, agent";

    /// <summary>Projekt ohne Ordner (wie die Seite: „Ordner unbekannt“).</summary>
    public const string NoFolder = "Ordner unbekannt";

    /// <summary>Effort ohne Angabe im Protokoll (Seite: noEffort).</summary>
    public const string NoEffort = "ohne Angabe";

    /// <summary>Agent ohne Art (Seite: noType).</summary>
    public const string NoAgentType = "Agent ohne Art";

    /// <summary>Gruppen des Verlaufs: ohne Aufteilung, Modelle ohne Gewicht, Haupt und Agenten.</summary>
    public const string SeriesAll = "alle";
    public const string SeriesUnknown = "unbekannt";
    public const string SeriesMain = "Hauptsitzung";
    public const string SeriesAgents = "Agenten";

    /// <summary>Name einer Sitzung ohne Titel wie die Seite (unknownSession): „Sitzung ‹8 Zeichen›“.</summary>
    public static string SessionName(string id) =>
        $"Sitzung {(id.Length > MinSessionShort ? id[..MinSessionShort] : id)}";

    /// <summary>Restzeile einer gekürzten Liste.</summary>
    public static string Rest(int count) => $"weitere {count.ToString(CultureInfo.InvariantCulture)}";

    public static string SortNotApplicable(string sort) =>
        $"Sortierung „{Clip(sort)}“ gilt für diesen Bereich nicht; sortiert nach Anteil.";

    public static string SeriesTooLong(string step) =>
        $"Zeitraum zu lang für {Clip(step)}: höchstens 400 Zeilen. Einen größeren Schritt, einen kürzeren Zeitraum oder split = none wählen.";

    // ----- Werkzeuge: erlaubte Werte, Zeitraum B des Vergleichs -----

    public const string AreaValues = "projects, sessions, models, efforts, model_effort, agents, tools, mcp, skills, files";
    public const string AgainstValues = "previous, last_week, last_month";
    public const string LevelValues = "warn, info";

    /// <summary>Ein Wert, den das Feld <paramref name="field"/> (Name aus dem Schema) nicht kennt, mit den erlaubten Werten.</summary>
    public static string UnknownValue(string field, string value, string allowed) =>
        $"Unbekannter Wert für {field}: „{Clip(value)}“. Erlaubt: {allowed}.";

    public static string AgainstAndFromB =>
        "Zeitraum B: entweder against oder from_b/to_b angeben, nicht beides.";

    public static string ToBWithoutFromB =>
        "Zeitraum B: to_b braucht auch from_b (JJJJ-MM-TT).";

    /// <summary>Meldung aus StatsRange.Parse für from_b/to_b, mit dem Hinweis, dass sie Zeitraum B betrifft.</summary>
    public static string RangeB(string error) => "Zeitraum B (from_b, to_b): " + error;

    // ----- Hilfen -----

    private const int MinSessionShort = 8;

    /// <summary>„A“, „A und B“, „A, B und C“.</summary>
    internal static string JoinNames(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " und " + names[^1],
    };

    private static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Fremder Text in einer Meldung: Steuerzeichen werden Leerzeichen, höchstens 80 Zeichen.</summary>
    internal static string Clip(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var chars = text.Select(c => char.IsControl(c) ? ' ' : c).ToArray();
        var s = new string(chars);
        if (s.Length <= NameLimit) return s;
        var cut = NameLimit;
        if (char.IsHighSurrogate(s[cut - 1])) cut--;
        return s[..cut] + "…";
    }
}
