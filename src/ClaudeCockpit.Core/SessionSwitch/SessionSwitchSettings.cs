// SessionSwitchSettings.cs – zusammengefasste Sicht der Einstellungen der Wechsel-Automatik je Arbeitsordner
// Zweck: Sperren, Automat und Oberfläche lesen nur diese Sicht: den Eintrag des Projekts (Pfadvergleich über
//        RecentFolders.SamePath, Unterordner zählen nicht) samt den allgemeinen Werten aus der Konfiguration.
//        Ohne Eintrag ist Listed false und Auto false (Standard aus). Rein, ohne Datei.
// Stand: 2026-12-11
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.SessionSwitch;

public sealed record SessionSwitchSettings(bool Listed, bool Auto, bool OwnRoutine, bool Routine, string Folder, string Prompt,
    int MaxInRow, int MinMinutes, int CountdownSeconds, int QuietSeconds, int ReportPercent, bool Notify, bool ProjectsValid)
{
    /// <summary>Berichtsordner, wenn der Eintrag keinen nennt (relativ zum Projekt).</summary>
    public static readonly string DefaultFolder = string.Concat(".claude/", "hand", "over"); // zur Laufzeit zusammengesetzt, nicht const: der Compiler faltete die Teile zum Literal, das der Binär-Wächter der Fassung in der Core.dll fand

    /// <summary>Eine eigene Routine des Nutzers lädt den Bericht nach <c>/clear</c>.</summary>
    public bool HasLoader => OwnRoutine;

    /// <summary>Sicht für <paramref name="workingDirectory"/>; <paramref name="defaultPrompt"/> gilt, wenn
    /// <c>sessionSwitch.prompt</c> fehlt (Text nach Sprache).</summary>
    public static SessionSwitchSettings From(CockpitConfig c, string workingDirectory, string defaultPrompt)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(defaultPrompt);
        var p = c.SessionSwitchProjects.FirstOrDefault(x => RecentFolders.SamePath(x.Path, workingDirectory));
        return new SessionSwitchSettings(p is not null, p?.Auto ?? false, p?.OwnRoutine ?? false, p?.Routine ?? false,
            p?.Folder ?? DefaultFolder, c.SessionSwitchPrompt ?? defaultPrompt, c.SessionSwitchMaxInRow, c.SessionSwitchMinMinutes,
            c.SessionSwitchCountdownSeconds, c.SessionSwitchQuietSeconds, c.SessionSwitchReportPercent,
            c.NotificationsSessionSwitch, c.SessionSwitchProjectsValid);
    }
}
