// CentralMessages.cs – die feste Liste der Nachrichten, die das Fenster der Zentrale (central.html) vom Host annimmt
// Zweck: Nichts aus der
//        Zentrale erreicht Claude. Der Router des Fensters fragt Accepts vor seinem switch; alles
//        andere wird verworfen (je Typ einmal ins Protokoll, mit dem Grund). Angenommen: die 17 Nachrichten der Seite
//        (central-ready, central-select, central-front, central-resume, central-new, central-continue-last, central-attach,
//        central-open-folder, central-drop-folder, central-hide, central-unhide, central-reveal, central-copy-id, central-messages,
//        central-refresh, central-prefs, central-recheck), die gemeinsamen log, set-theme, open-config
//        und open-link, die Einträge des Menüs ⚙ wie im Cockpit:
//        tasks-mcp, stats-mcp, artifacts-in-app, artifact-view-signout, und command nur mit dem Namen close (Alt+F4 wie in den übrigen
//        Nebenfenstern). Grund der übrigen: „kein Terminal“ (Nachricht mit term, WebMessageParser.IsTerminalMessage), sonst
//        „nur im Hauptfenster“. Rein, ohne Fenster;
//        CentralMessagesTests und BridgeTests ordnen jeden Typ bewusst ein. Die übrigen Fenster nehmen keine Nachricht der
//        Zentrale an (ihre Listen bleiben unverändert: „nur im Hauptfenster“).
//        dazu die sieben Nachrichten des Rahmens (central-frame-bounds,
//        central-side-toggle, central-side-front, central-side-end, central-release, central-reframe, central-area) und für
//        den Bereich „Dateien“ die Dateinachrichten nach dem Muster des Vorschaufensters: search, preview-open,
//        preview-close, preview-image, git-diff, open-file, reveal-file, editor-chosen und clipboard-write („Pfad kopieren“;
//        trägt term, ist hier aber keine Eingabe an ein Terminal – die Zentrale hat keins). Weiter „nur im Hauptfenster“:
//        file-changes und show-in-main (Änderungen einer Sitzung, Sprung ins Hauptfenster), die Abdock-Nachrichten der
//        Vorschau und frame-release, frame-request (Knöpfe der Hauptseite).
//        central-tasks-open entfällt (die Zentrale öffnet kein Fenster „Aufgaben“ mehr); dazu
//        central-task-continue und die Nachrichten des Bereichs „Aufgaben“; nicht tasks-ready (der Handschlag
//        central-ready bringt den Stand) und nicht task-continue.
//        dazu central-side-with („Nebeneinander mit“ der Detailseite).
//        dazu archive-search (Suche in Gesprächen) und artifact-open-browser („Im Browser
//        öffnen“ im Bereich „Artefakte“); weiter „nur im Hauptfenster“: artifact-view-open, archive-agent, archive-counts und die
//        übrigen Archivnachrichten. Die festen Zahlen (119 Typen, 26 central-…) bleiben: kein neuer
//        Typ der Seite; central-select trägt dazu den Wert side, central-area den Wert artifacts, central-prefs das Feld artifactsSort.
//        dazu artifact-view-open und archive-agent (vorhandene Typen; 119 und 26 bleiben).
//        dazu artifact-tab (Reiter der Anzeige; kein central-…, 26 bleiben).
//        dazu central-stats-hint (126 Typen, 27 central-…).
//        dazu guide-request, guide-seen, guide-reset und guide-enabled (kein central-…-Typ); nicht guide-offer (nur Hauptseite).
//        Seit „Projekte ausblenden“: central-hide und central-unhide statt des Entfernens aus der Ordnerliste (146 Typen, 28 central-…).
// Stand: 2026-12-22
namespace ClaudeCockpit.Core.Bridge;

public static class CentralMessages
{
    /// <summary>Ob die Zentrale die Nachricht annimmt; sonst der Grund fürs Protokoll (angenommen: leer).</summary>
    public static bool Accepts(WebMessage message, out string reason)
    {
        ArgumentNullException.ThrowIfNull(message);
        reason = "";
        switch (message)
        {
            case CentralReadyMessage:
            case CentralSelectMessage:
            case CentralFrontMessage:
            case CentralResumeMessage:
            case CentralNewMessage:
            case CentralContinueLastMessage:
            case CentralAttachMessage:
            case CentralOpenFolderMessage:
            case CentralDropFolderMessage:
            case CentralHideMessage:
            case CentralUnhideMessage:
            case CentralRevealMessage:
            case CentralCopyIdMessage:
            case CentralMessagesRequest:
            case CentralRefreshMessage:
            case CentralPrefsMessage:
            case CentralRecheckMessage:
            case CentralTaskContinueMessage:
            // Rahmen, Nebeneinander, Bereiche.
            case CentralFrameBoundsMessage:
            case CentralSideToggleMessage:
            case CentralSideFrontMessage:
            case CentralSideWithMessage:
            case CentralSideEndMessage:
            case CentralReleaseMessage:
            case CentralReframeMessage:
            case CentralAreaMessage:
            case CentralStatsHintMessage:
            // Bereich „Dateien“ (Muster PreviewWindowMessages).
            case SearchRequest:
            case PreviewOpenMessage:
            case PreviewCloseMessage:
            case PreviewImageRequest:
            case GitDiffRequest:
            case OpenFileMessage:
            case RevealFileMessage:
            case EditorChosenMessage:
            case ClipboardWriteMessage:
            // Bereich „Aufgaben“ (gleiche Prüfungen wie im Fenster „Aufgaben“); nicht tasks-ready, nicht task-continue.
            case TaskRunNowMessage:
            case TaskStopMessage:
            case TaskSetActiveMessage:
            case TaskDeleteMessage:
            case TaskSaveMessage:
            case TaskPreviewRequest:
            case TaskAllowMessage:
            case TaskSeenMessage:
            case TaskDetailRequest:
            case TaskOpenFolderMessage:
            case TaskReviewMessage:
            case TaskRuleCheckMessage:
            case ArchiveSearchRequest:
            case ArtifactOpenBrowserMessage:
            // Anzeige im Fenster der Zentrale und Sitzung des Archivs (keine neuen Typen).
            case ArtifactTabMessage:   // die Aktionen prüft der Router
            case ArtifactViewOpenMessage:
            case ArchiveAgentRequest:
            case LogMessage:
            case SetThemeMessage:
            case OpenConfigMessage:
            case OpenLinkMessage:
            case TasksMcpMessage:
            case StatsMcpMessage:   // Menü ⚙ wie tasks-mcp (kein central-…-Typ)
            case UpdateCheckNowMessage:   // Menü ⚙ der Zentrale
            case UpdateAutoCheckMessage:
            case UpdateOpenNotesMessage:
            case UpdateInstallMessage:
            case UpdateWaitMessage:
            case UpdateWaitCancelMessage:
            case UpdateDialogMessage:
            case UpdateIdleFactsMessage:
            case GuideRequestMessage:   // Hinweise der Zentrale (nicht guide-offer: nur Hauptseite)
            case GuideSeenMessage:
            case GuideResetMessage:
            case GuideEnabledMessage:
            case ArtifactsInAppMessage:
            case ArtifactViewSignOutMessage:
            case CommandMessage { Name: "close" }:
                return true;
            default:
                reason = WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster"; // de: Protokoll
                return false;
        }
    }
}
