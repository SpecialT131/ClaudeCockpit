// CatalogSweepLog.cs – feste Protokollzeilen des Durchgangs des Artefakt-Verzeichnisses über mehrere Projekte (Zentrale)
// Stand: 2026-12-07
using System.Globalization;

namespace ClaudeCockpit.Core.Artifacts;

public static class CatalogSweepLog
{
    private const string Prefix = "Artefakt-Verzeichnis: ";

    /// <summary>„Artefakt-Verzeichnis: ‹Art›Lesen gestartet (‹m› Projekte).“</summary>
    public static string Started(bool allProjects, int total) =>
        Line(allProjects, $"Lesen gestartet ({Count(total)}).");

    /// <summary>„Artefakt-Verzeichnis: ‹Art›Lesen fortgesetzt (‹k› von ‹m› Projekten fertig).“</summary>
    public static string Resumed(bool allProjects, int done, int total) =>
        Line(allProjects, string.Create(CultureInfo.InvariantCulture, $"Lesen fortgesetzt ({done} von {Dative(total)} fertig)."));   // de: Protokoll

    /// <summary>„Artefakt-Verzeichnis: ‹Art›fertig: ‹n› Bezüge aus ‹k› Dateien in ‹m› Projekten in ‹ms› ms, davon ‹p› ms Pause.“</summary>
    public static string Finished(bool allProjects, int refs, int files, int projects, long milliseconds, long pauseMilliseconds) =>
        Line(allProjects, string.Create(CultureInfo.InvariantCulture,
            $"fertig: {refs} Bezüge aus {files} Dateien in {Dative(projects)} in {milliseconds} ms, davon {pauseMilliseconds} ms Pause."));   // de: Protokoll

    /// <summary>„Artefakt-Verzeichnis: ‹Art›abgebrochen.“</summary>
    public static string Cancelled(bool allProjects) => Line(allProjects, "abgebrochen.");

    private static string Line(bool allProjects, string text) =>
        Prefix + (allProjects ? "alle Projekte: " : "Projekte der Auswahl: ") + text;   // de: Protokoll

    private static string Count(int n) => string.Create(CultureInfo.InvariantCulture, $"{n} {(n == 1 ? "Projekt" : "Projekte")}");   // de: Protokoll

    private static string Dative(int n) => string.Create(CultureInfo.InvariantCulture, $"{n} {(n == 1 ? "Projekt" : "Projekten")}");   // de: Protokoll
}
