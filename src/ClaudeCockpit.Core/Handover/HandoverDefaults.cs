// Zweck: Eine Quelle für Standardordner, Programmname und Dateinamen der Routine; Cockpit, Programm und Tests nutzen nur diese Namen.
//        IsCliOld – Claude Code vor 2.1.336 rechnet used_percentage der Statuszeile gegen das ganze
//        Kontextfenster statt gegen das Fenster der automatischen Verdichtung (Doku-Prüfung 4, https://code.claude.com/docs/en/statusline.md);
//        „alt“ nur bei streng lesbarer Version (UpdateVersion.TryParse), Unbekanntes ergibt keinen Hinweis.
// Stand: 2026-12-21
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Handover;

public static class HandoverDefaults
{
    /// <summary>Berichtsordner der Cockpit-Routine, relativ zum Projekt (Schrägstriche).</summary>
    public const string CockpitFolder = ".cockpit/handover";

    /// <summary>Programm der <c>command</c>-Hooks, neben <c>ClaudeCockpit.exe</c>.</summary>
    public const string ExeName = "cockpit-handover.exe";

    /// <summary>Datei des Cockpits für eine Sitzung (Aufträge an das Programm).</summary>
    public const string RoutineFileName = "routine.json";

    /// <summary>Zustandsdatei des Programms.</summary>
    public const string StateFileName = "handover-state.json";

    /// <summary>Vorlage des Berichts im Berichtsordner.</summary>
    public const string TemplateName = "TEMPLATE.md";

    /// <summary>Erste Version von Claude Code, deren <c>used_percentage</c> sich auf das Fenster der automatischen Verdichtung bezieht.</summary>
    public static readonly UpdateVersion PercentOfCompactWindowSince = new(2, 1, 336);

    /// <summary>true nur, wenn <paramref name="version"/> streng lesbar ist (drei Zahlen ohne Zusatz) und unter
    /// <see cref="PercentOfCompactWindowSince"/> liegt; null, leer oder mit Zusatz („-beta“) ergibt false (kein Hinweis).</summary>
    public static bool IsCliOld(string? version) =>
        UpdateVersion.TryParse(version, out var parsed) && parsed < PercentOfCompactWindowSince;
}
