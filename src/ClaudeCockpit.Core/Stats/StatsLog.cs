// StatsLog.cs – feste Protokollzeilen des Dienstes „Statistik“ der Zentrale
// Stand: 2026-12-07
using System.Globalization;
using System.Text;

namespace ClaudeCockpit.Core.Stats;

public static class StatsLog
{
    private const string Prefix = "Zentrale: Statistik: ";   // de: Protokoll
    private const string Unknown = "unbekannt";

    /// <summary>„… Zählen gestartet (‹m› Projekte).“</summary>
    public static string Started(int total) => Prefix + $"Zählen gestartet ({Count(total)}).";   // de: Protokoll

    /// <summary>„… Zählen fortgesetzt (‹k› von ‹m› Projekten fertig).“</summary>
    public static string Resumed(int done, int total) =>
        Prefix + string.Create(CultureInfo.InvariantCulture, $"Zählen fortgesetzt ({done} von {Dative(total)} fertig).");   // de: Protokoll

    /// <summary>„… fertig: ‹a› Antworten aus ‹f› Dateien in ‹m› Projekten in ‹ms› ms, davon ‹p› ms Pause.“</summary>
    public static string Finished(int answers, int files, int projects, long milliseconds, long pauseMilliseconds) =>
        Prefix + string.Create(CultureInfo.InvariantCulture,
            $"fertig: {answers} Antworten aus {files} Dateien in {Dative(projects)} in {milliseconds} ms, davon {pauseMilliseconds} ms Pause.");   // de: Protokoll

    /// <summary>„… abgebrochen.“</summary>
    public static string Cancelled => Prefix + "abgebrochen.";

    /// <summary>„… neu angelegt (‹Grund›).“ – die Datei war beschädigt.</summary>
    public static string SetAside(string? reason) => Prefix + $"neu angelegt ({Token(reason)}).";

    /// <summary>„… neu gezählt (Schema ‹alt› → ‹neu›).“ – andere Fassung des Schemas.</summary>
    public static string Rebuilt(string? oldVersion, int newVersion) =>
        Prefix + string.Create(CultureInfo.InvariantCulture, $"neu gezählt (Schema {Token(oldVersion)} → {newVersion}).");   // de: Protokoll

    /// <summary>„… Fehler (‹Typ›).“</summary>
    public static string Error(string? type) => Prefix + $"Fehler ({Token(type)}).";   // de: Protokoll

    /// <summary>„… Übersicht ‹n› Zeilen, ‹k› kB.“</summary>
    public static string Overview(int rows, long kilobytes) =>
        Prefix + string.Create(CultureInfo.InvariantCulture, $"Übersicht {rows} Zeilen, {kilobytes} kB.");   // de: Protokoll

    /// <summary>„… Modellkatalog nicht lesbar (‹Typ›).“</summary>
    public static string CatalogUnreadable(string? type) => Prefix + $"Modellkatalog nicht lesbar ({Token(type)}).";   // de: Protokoll

    /// <summary>„… nach 2 s noch nicht beendet; es endet mit dem Prozess.“ (Stop, wie das Artefakt-Verzeichnis)</summary>
    public static string NotEnded => Prefix + "nach 2 s noch nicht beendet; es endet mit dem Prozess.";   // de: Protokoll

    /// <summary>„… Hinweise: ‹w› Warnungen, ‹i› Hinweise, ‹f› Dateien geprüft (‹ms› ms).“</summary>
    public static string Hints(int warnings, int infos, int files, long milliseconds) =>
        Prefix + string.Create(CultureInfo.InvariantCulture,
            $"Hinweise: {warnings} Warnungen, {infos} Hinweise, {files} Dateien geprüft ({milliseconds} ms).");   // de: Protokoll

    /// <summary>„… Hinweise: Liste der gesehenen gespeichert, Einträge: ‹n›.“ (nach „gesehen“ und „wieder zeigen“)</summary>
    public static string HintsSeenSet(int entries) =>
        Prefix + string.Create(CultureInfo.InvariantCulture, $"Hinweise: Liste der gesehenen gespeichert, Einträge: {entries}.");   // de: Protokoll

    /// <summary>„… Hinweise: Liste der gesehenen nicht gespeichert (‹Typ›).“ – Zustand der Liste oder Typ der Ausnahme.</summary>
    public static string HintsSeenFailed(string? type) => Prefix + $"Hinweise: Liste der gesehenen nicht gespeichert ({Token(type)}).";   // de: Protokoll

    /// <summary>„… Hinweise: Liste der gesehenen unlesbar, sie beginnt leer.“ – defekt (sie liegt als .defekt daneben), nie
    /// wenn sie nur gesperrt ist.</summary>
    public static string HintsListAside => Prefix + "Hinweise: Liste der gesehenen unlesbar, sie beginnt leer.";   // de: Protokoll

    /// <summary>„… Hinweise: Liste der gesehenen beim Beenden nach 1 s noch nicht gespeichert.“</summary>
    public static string HintsNotEnded => Prefix + "Hinweise: Liste der gesehenen beim Beenden nach 1 s noch nicht gespeichert.";   // de: Protokoll

    /// <summary>Grund „noch nicht vollständig gezählt“.</summary>
    public const string RefreshNotComplete = "noch nicht vollständig gezählt";   // de: Protokoll

    /// <summary>Grund „Stand unlesbar“ (stats-stand.json fehlt, ist kaputt oder gesperrt).</summary>
    public const string RefreshUnreadable = "Stand unlesbar";

    /// <summary>Grund „andere Fassung“ (Schema des Stands ≠ StatsStore.SchemaVersion).</summary>
    public const string RefreshOtherSchema = "andere Fassung";

    /// <summary>„… Nachzählen auf Bitte: ‹n› neue Antworten (‹ms› ms).“</summary>
    public static string Refresh(long milliseconds, int newAnswers) =>
        Prefix + string.Create(CultureInfo.InvariantCulture, $"Nachzählen auf Bitte: {newAnswers} neue Antworten ({milliseconds} ms).");   // de: Protokoll

    /// <summary>„… Bitte um Nachzählen ohne Wirkung (‹Grund›).“ – nur die drei festen Gründe, alles andere „unbekannt“.</summary>
    public static string RefreshSkipped(string? reason) =>
        Prefix + $"Bitte um Nachzählen ohne Wirkung ({(reason is RefreshNotComplete or RefreshUnreadable or RefreshOtherSchema ? reason : Unknown)}).";   // de: Protokoll

    /// <summary>„… Stand nicht geschrieben (‹Typ›).“ – stats-stand.json ließ sich nicht schreiben (Typ des Fehlers).</summary>
    public static string StandFailed(string? type) => Prefix + $"Stand nicht geschrieben ({Token(type)}).";   // de: Protokoll

    /// <summary>„… Bericht der Hinweise nicht geschrieben (‹Typ›).“ – hints-report.json ließ sich nicht schreiben (Typ des Fehlers).</summary>
    public static string HintReportFailed(string? type) => Prefix + $"Bericht der Hinweise nicht geschrieben ({Token(type)}).";   // de: Protokoll

    /// <summary>Warnung von LowPriorityThread („Statistik: …“, feste Zeile mit Fehlernummer) mit dem Vorsatz „Zentrale: “.</summary>
    public static string Thread(string line) => "Zentrale: " + line;   // de: Protokoll

    /// <summary>Größe einer Zeichenkette in UTF-8, in kB aufgerundet.</summary>
    public static long Kilobytes(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return (Encoding.UTF8.GetByteCount(text) + 1023L) / 1024;
    }

    private static string Count(int n) => string.Create(CultureInfo.InvariantCulture, $"{n} {(n == 1 ? "Projekt" : "Projekte")}");   // de: Protokoll

    private static string Dative(int n) => string.Create(CultureInfo.InvariantCulture, $"{n} {(n == 1 ? "Projekt" : "Projekten")}");   // de: Protokoll

    /// <summary>Ein Bezeichner (Buchstaben, Ziffern, „_ . + `“), sonst „unbekannt“ (Kopf).</summary>
    private static string Token(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 128) return Unknown;
        foreach (var c in value)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '+' or '`')) return Unknown;
        return value;
    }
}
