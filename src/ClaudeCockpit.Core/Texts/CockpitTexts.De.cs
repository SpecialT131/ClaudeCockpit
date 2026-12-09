// CockpitTexts.De.cs – deutsche Hinweise und Meldungen des Sitzungs-Cockpits (wörtlich aus HostTexts, StartupState, ClaudeProgramFile, MainWindow)
// Stand: 2026-12-05
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class CockpitTextsDe : CockpitTexts
{
    public override string NewArtifactBanner(string? title) =>
        string.IsNullOrEmpty(title) ? "Neues Artefakt" : $"Neues Artefakt: {title}";

    public override string KeepCronBanner(string promptStart, string schedule) =>
        $"Claude plant „{promptStart}“ {schedule} (nur in dieser Sitzung)";

    public override string KeepCronAction => "Als Aufgabe behalten";

    public override string ArtifactViewSignedOut => "claude.ai im Cockpit: abgemeldet, Daten gelöscht.";

    public override string ArtifactViewSignedOutFolderInUse =>
        "claude.ai im Cockpit: abgemeldet, Daten geleert; der Ordner ist noch in Benutzung (anderes Cockpit?).";

    public override string ArtifactViewSignOutIncomplete =>
        "claude.ai im Cockpit: Abmelden nicht abgeschlossen; die Daten ließen sich weder löschen noch leeren.";

    public override string PreviewDockUnavailable => "Andocken geht gerade nicht: Das Hauptfenster baut seine Anzeige neu auf.";

    public override string RouterError =>
        "Eine Nachricht der Oberfläche konnte nicht verarbeitet werden. Die Sitzung läuft weiter; Einzelheiten stehen im Protokoll.";

    public override string DoneText => "Claude ist fertig";

    public override string WaitingForAgents(int count) =>
        string.Create(CultureInfo.InvariantCulture, $"Claude wartet auf {Math.Max(1, count)} Agenten");

    public override string HookServerFailed =>
        "Claudes Hooks können nicht empfangen werden (HookServer startet nicht). Claude läuft ohne Agenten-Anzeige; Einzelheiten im Protokoll.";

    public override string SessionFileFailed =>
        "Die Sitzungsdatei für Claudes Hooks konnte nicht geschrieben werden. Claude läuft ohne Agenten-Anzeige; Einzelheiten im Protokoll.";

    public override string AgentError(string? name) =>
        string.IsNullOrEmpty(name) ? "Ein Agent ist mit Fehler beendet" : $"Agent „{name}“ mit Fehler beendet";

    public override string SessionEnded(string? reason) =>
        string.IsNullOrEmpty(reason) ? "Sitzung beendet" : $"Sitzung beendet ({reason})";

    public override string NotificationsOffBanner =>
        "Windows-Benachrichtigungen sind ausgeschaltet – Hinweise kommen nur im Cockpit. (Einstellungen → System → Benachrichtigungen)";

    public override string AgentWindowReadyBanner(int active) => $"Agentenfenster bereit – {AgentsRunning(active)}.";

    public override string AgentsRunning(int active)
    {
        var n = Math.Max(0, active);
        return n == 1 ? "1 Agent läuft" : string.Create(CultureInfo.InvariantCulture, $"{n} Agenten laufen");
    }

    public override string RebuiltBanner => "Die Anzeige wurde nach einem Absturz neu aufgebaut. Ältere Ausgaben sind nicht mehr da.";

    public override string RecoveryFailedText => "Die Anzeige konnte nicht wiederhergestellt werden. Claude läuft weiter.";

    public override string RecoveryRetryButton => "Erneut versuchen";

    public override string CentralOpenFailed => "Die Zentrale ließ sich nicht starten; Einzelheiten stehen im Protokoll.";

    public override string CentralOpenInvalidOptions =>
        "Die Zentrale lässt sich aus diesem Fenster nicht öffnen, weil seine Startoptionen ungültig sind; "
        + "über das Startmenü „Claude Cockpit“ öffnet sie sich.";

    public override string ArtifactTabToCentralFailed =>
        "Die Zentrale hat das Artefakt nicht als Reiter geöffnet; Einzelheiten stehen im Protokoll.";

    public override string ArtifactCentralWait => "Das Artefakt öffnet sich in der Zentrale, sobald du Strg loslässt.";

    public override string WebView2MissingText =>
        "Für die Oberfläche des Cockpits fehlt die Microsoft Edge WebView2-Runtime. Nach der Installation das Cockpit neu starten.";

    public override string WebView2DownloadButton => "WebView2-Runtime herunterladen";

    public override string ArchiveLocationsNotSaved(string reason) => $"Die Ablageorte wurden nicht gespeichert ({reason}).";

    public override string ArchiveChooseFolderAction => "Ordner wählen …";

    public override string BackgroundName(string? jobId) =>
        string.IsNullOrEmpty(jobId) ? "Hintergrund-Sitzung" : $"Hintergrund-Sitzung {jobId}";

    public override string ClaudeNotFound => "Claude Code wurde nicht gefunden. Installation: https://code.claude.com/docs/en/setup";

    public override string ConPtyFailed(string message) => "Die Pseudokonsole (ConPTY) konnte nicht geladen werden: " + message;

    public override string DevToolsRestart => "Die Einstellung „devTools“ wirkt erst nach einem Neustart des Cockpits.";

    public override string ClaudeStartFailed(string reason, string program, string folder) =>
        $"Claude konnte nicht gestartet werden: {reason} Programm: „{program}“, Arbeitsordner: „{folder}“.";

    public override string ClaudeUpdating =>
        "Claude Code wird gerade aktualisiert – claude.exe ist noch kein Windows-Programm (während eines Updates über npm " +
        "steht dort ein Platzhalter). In einigen Sekunden „Neu starten“ wählen; bleibt die Meldung, Claude Code neu installieren.";

    public override string ArchiveFolderDialogTitle => "Ablageort des Archivs wählen";
}
