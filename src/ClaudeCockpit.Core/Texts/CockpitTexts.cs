// CockpitTexts.cs – Hinweise und Meldungen des Sitzungs-Cockpits (Hinweisleiste, Ersatzanzeigen, Startfehler), je Sprache eine Klasse
// Stand: 2026-12-05
namespace ClaudeCockpit.Core.Texts;

/// <summary>Hinweise und Meldungen des Sitzungs-Cockpits in der aktuellen Sprache.</summary>
public abstract class CockpitTexts
{
    private static readonly CockpitTexts De = new CockpitTextsDe();
    private static readonly CockpitTexts En = new CockpitTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static CockpitTexts Current => UiText.Pick(De, En);

    /// <summary>Hinweisleiste zu einem neuen Artefakt; <paramref name="title"/> gesäubert und gekürzt, leer oder <c>null</c> ohne Titel.</summary>
    public abstract string NewArtifactBanner(string? title);

    /// <summary>Hinweisleiste zu einer Planung von Claude; beide Werte kommen fertig (Anfang des Prompts, Takt in Worten).</summary>
    public abstract string KeepCronBanner(string promptStart, string schedule);

    /// <summary>Knopf zu <see cref="KeepCronBanner"/>.</summary>
    public abstract string KeepCronAction { get; }

    /// <summary>Hinweisleiste nach dem Abmelden von claude.ai, Datenordner gelöscht.</summary>
    public abstract string ArtifactViewSignedOut { get; }

    /// <summary>Hinweisleiste nach dem Abmelden, Daten geleert, Ordner noch in Benutzung.</summary>
    public abstract string ArtifactViewSignedOutFolderInUse { get; }

    /// <summary>Hinweisleiste nach dem Abmelden, die Daten ließen sich weder löschen noch leeren.</summary>
    public abstract string ArtifactViewSignOutIncomplete { get; }

    /// <summary>Hinweis, wenn das Andocken nicht geht.</summary>
    public abstract string PreviewDockUnavailable { get; }

    /// <summary>Hinweis, wenn die Verarbeitung einer Nachricht der Oberfläche eine Ausnahme warf.</summary>
    public abstract string RouterError { get; }

    /// <summary>Hinweis „Claude ist fertig“.</summary>
    public abstract string DoneText { get; }

    /// <summary>Hinweis „Claude wartet auf ‹n› Agenten“ (<paramref name="count"/> ≥ 1).</summary>
    public abstract string WaitingForAgents(int count);

    /// <summary>Warnung, wenn der HookServer nicht startet.</summary>
    public abstract string HookServerFailed { get; }

    /// <summary>Warnung, wenn die Sitzungsdatei nicht geschrieben werden kann.</summary>
    public abstract string SessionFileFailed { get; }

    /// <summary>Hinweis „Agent ‹Name› mit Fehler beendet“; <paramref name="name"/> gesäubert und gekürzt, leer oder <c>null</c> ohne Namen.</summary>
    public abstract string AgentError(string? name);

    /// <summary>Hinweis „Sitzung beendet (‹Grund›)“; <paramref name="reason"/> gesäubert und gekürzt, leer oder <c>null</c> ohne Grund.</summary>
    public abstract string SessionEnded(string? reason);

    /// <summary>Hinweis, wenn Windows-Benachrichtigungen ausgeschaltet sind.</summary>
    public abstract string NotificationsOffBanner { get; }

    /// <summary>Hinweis „Agentenfenster bereit – ‹n› Agenten laufen.“ (negativ wie 0).</summary>
    public abstract string AgentWindowReadyBanner(int active);

    /// <summary>„‹n› Agenten laufen“ bzw. „1 Agent läuft“ (negativ wie 0); auch der Text des Toasts „Agentenfenster bereit“.</summary>
    public abstract string AgentsRunning(int active);

    /// <summary>Hinweis nach dem Neuaufbau der Anzeige.</summary>
    public abstract string RebuiltBanner { get; }

    /// <summary>Ersatzanzeige, wenn kein Neuaufbau mehr erlaubt ist.</summary>
    public abstract string RecoveryFailedText { get; }

    /// <summary>Knopf der Ersatzanzeige.</summary>
    public abstract string RecoveryRetryButton { get; }

    /// <summary>Hinweis, wenn „◈ Zentrale“ keine Zentrale starten konnte.</summary>
    public abstract string CentralOpenFailed { get; }

    /// <summary>Hinweis, wenn „◈ Zentrale“ wegen ungültiger Startoptionen verworfen wird.</summary>
    public abstract string CentralOpenInvalidOptions { get; }

    /// <summary>Hinweis, wenn die Zentrale das Artefakt nicht als Reiter geöffnet hat.</summary>
    public abstract string ArtifactTabToCentralFailed { get; }

    /// <summary>Hinweis, solange der Sprung in die Zentrale auf das Loslassen von Strg wartet.</summary>
    public abstract string ArtifactCentralWait { get; }

    /// <summary>Ersatzanzeige, wenn die WebView2-Laufzeit fehlt.</summary>
    public abstract string WebView2MissingText { get; }

    /// <summary>Knopf der Ersatzanzeige ohne WebView2-Laufzeit.</summary>
    public abstract string WebView2DownloadButton { get; }

    /// <summary>Meldung, wenn config.json beim Ändern der Ablageorte nicht geschrieben werden konnte.</summary>
    public abstract string ArchiveLocationsNotSaved(string reason);

    /// <summary>Knopf „Ordner wählen …“ der Hinweisleiste „zu wenig Platz“.</summary>
    public abstract string ArchiveChooseFolderAction { get; }

    /// <summary>Name einer Hintergrund-Sitzung; <paramref name="jobId"/> nur, wenn gültig, sonst <c>null</c> (ohne Kennung).</summary>
    public abstract string BackgroundName(string? jobId);

    /// <summary>Meldung, wenn kein Claude gefunden wurde.</summary>
    public abstract string ClaudeNotFound { get; }

    /// <summary>Meldung, wenn die Pseudokonsole nicht geladen werden konnte; <paramref name="message"/> ist die Meldung des Systems.</summary>
    public abstract string ConPtyFailed(string message);

    /// <summary>Hinweis, dass die Einstellung „devTools“ erst nach einem Neustart wirkt.</summary>
    public abstract string DevToolsRestart { get; }

    /// <summary>Hinweis im Terminal, wenn Claude nicht startete; <paramref name="reason"/> endet schon mit Satzzeichen.</summary>
    public abstract string ClaudeStartFailed(string reason, string program, string folder);

    /// <summary>Grund im Hinweis, wenn die Programmdatei von Claude gerade ein Platzhalter ist.</summary>
    public abstract string ClaudeUpdating { get; }

    /// <summary>Titel der Ordnerwahl für den Ablageort des Archivs.</summary>
    public abstract string ArchiveFolderDialogTitle { get; }
}
