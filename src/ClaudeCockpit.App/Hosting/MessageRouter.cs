// MessageRouter.cs – verteilt die Nachrichten der Oberfläche (JS → Host) an Sitzungssteuerung, Fenster und Plattform
// Stand: 2026-12-17
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Guide;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Terminal;
using ClaudeCockpit.Core.Text;
using Microsoft.Web.WebView2.Core;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Was der Router vom Hauptfenster braucht (UI-Thread).</summary>
internal interface IRouterWindow
{
    /// <summary>Das Fenster schließt gerade (Claude bekommt seine 3 s); dann startet kein neues Claude mehr.</summary>
    bool IsClosing { get; }

    /// <summary>Fenster schließen.</summary>
    void CloseWindow();

    /// <summary>Entwicklerwerkzeuge des WebView2 öffnen.</summary>
    void OpenDevTools();

    /// <summary>Titel des Hauptterminals (OSC 0/2) übernehmen; das Fenster setzt „<Titel> – Claude Cockpit“ (mit
    /// Zähler der Wartenden, HostTexts.WindowTitle).</summary>
    void SetTerminalTitle(string title);

    /// <summary>Glocke: Taskleiste blinken lassen, wenn das Fenster nicht aktiv ist.</summary>
    void FlashIfInactive();

    /// <summary>
    /// Layout (HKL) des Threads mit dem Tastaturfokus im Fenster; 0, wenn nicht bestimmbar oder wenn der Fokus im
    /// eigenen UI-Thread liegt.
    /// </summary>
    nint FocusKeyboardLayout { get; }

    /// <summary>
    /// Agentenfenster öffnen bzw. das offene nach vorn holen, optional mit Ziel: erst nach dem
    /// Loslassen der Eingabetaste; während das Hauptfenster schließt, ohne Tracker oder ohne aktive Cockpit-Hooks nur ein
    /// Protokolleintrag. <paramref name="runKey"/> und <paramref name="agentId"/> sind vom Parser geprüft
    /// (WebMessageParser.IsValidRunKey, IsValidAgentId); null = kein Ziel. <paramref name="frame"/>: null oder
    /// <c>"background"</c> (AgentWindowFrames.Background), der Rahmen „Hintergrund“ als Ziel.
    /// </summary>
    void OpenAgentWindow(string? runKey, string? agentId, string? frame);

    void OpenArchiveWindow();

    /// <summary>
    /// Fenster „Aufgaben“ öffnen bzw. nach vorn holen: erst nach dem
    /// Loslassen der Eingabetaste (HeldKeys), höchstens eines je Cockpit.
    /// </summary>
    void OpenTasksWindow();

    /// <summary>
    /// Aktionsknopf einer Hinweisleiste der Hauptseite: <paramref name="id"/>
    /// und <paramref name="data"/> vom Parser geprüft (bekannte Aktion, Kennung in fester Form); das Fenster löst die
    /// Kennung nur über die eigenen Angebote auf (keep-cron: TrackerPublisher.OfferedCron) und öffnet erst nach dem
    /// Loslassen der Eingabetaste das Fenster „Aufgaben“ mit dem Vorschlag.
    /// </summary>
    void BannerAction(string id, string data);

    /// <summary>
    /// Farbschema aus „⚙“: sofort für alle Fenster anwenden und im
    /// Hintergrund in config.json speichern. <paramref name="theme"/> ist vom Parser geprüft (genau system, dark, light).
    /// </summary>
    void SetTheme(string theme);

    /// <summary>set-term-scheme: Schema sofort für alle Fenster, Fenster neu färben, im Hintergrund speichern. <paramref name="scheme"/> ist vom Parser geprüft.</summary>
    void SetTermScheme(string scheme);

    /// <summary>focus-view (Menü ⚙ „Fokus-Ansicht“): <c>terminal.focusView</c> setzen und speichern.</summary>
    void FocusView(bool on);

    /// <summary>focus-view-hint-off („Nicht mehr fragen“): <c>terminal.focusViewHint</c> aus und speichern.</summary>
    void FocusViewHintOff();

    /// <summary>
    /// Meldung nach OSC 7501 des Hauptterminals: <paramref name="data"/> roh
    /// aus Claudes Ausgabe (nie ins Protokoll); das Fenster liest sie mit ProgramStatus.Parse und führt damit den Zustand
    /// der Hauptsitzung.
    /// </summary>
    void OnProgramStatus(string data);

    /// <summary>
    /// „Neu starten“ (command restart) direkt vor Controller.Restart: Zustand nach OSC 7501 zurücksetzen, der laufende
    /// Prozess meldet sein Ende danach nicht mehr, und mcp.json neu schreiben
    /// – jeder Neustart von Claude muss über diese Methode gehen.
    /// </summary>
    void ClaudeRestarting();

    /// <summary>
    /// Antwort der Hauptseite auf <c>close-background</c>: <paramref name="choice"/>
    /// ist vom Parser geprüft (genau keep, stop oder cancel); ob <paramref name="request"/> die offene Frage ist, prüft
    /// das Fenster (sonst „Antwort auf close-background verworfen.“).
    /// </summary>
    void CloseBackgroundChosen(int request, string choice);

    /// <summary>
    /// „⧉ Abdocken“ der Hauptseite: Kennung und Pfad sind vom Parser geprüft, den
    /// Pfad prüft das Fenster noch mit SessionPaths.CheckFilePath; es weist ab oder wartet auf das Loslassen der Eingabetaste
    /// und öffnet dann das Vorschaufenster (MainWindow.Previews.cs).
    /// </summary>
    void UndockPreview(PreviewUndockMessage message);

    /// <summary>
    /// Die Hauptseite öffnet eine abgedockte Datei erneut: unbekannte Kennung → nichts, sonst
    /// nach dem Loslassen der Eingabetaste das Vorschaufenster nach vorn, mit Ansicht, Zeile, Suche und Sprungmarke.
    /// </summary>
    void RevealDetachedPreview(PreviewRevealRequest request);

    /// <summary>
    /// „◈ Zentrale“ der Hauptseite: nach dem Loslassen der
    /// Eingabetaste die laufende Zentrale nach vorn holen (Statusdatei der Art central, CentralChannel mit central-show) bzw.
    /// eine starten (HandoffArguments.BuildCentral mit den Prüf-Optionen). Das Fenster entscheidet, ob es geht (schließt es,
    /// fehlen die Startoptionen oder läuft schon ein Öffnen, nur eine Protokollzeile). Wirft nie.
    /// </summary>
    void OpenCentral();

    /// <summary>„⇱ Lösen“ der Hauptseite: liegt das Cockpit im Rahmen der
    /// Zentrale, zurück an seine Lage davor bzw. um 32 px versetzt; sonst nur eine Protokollzeile. Wirft nie.</summary>
    void FrameRelease();

    /// <summary>„⇤ In den Rahmen“ der Hauptseite: nach dem Loslassen
    /// der Eingabetaste die laufende Zentrale mit central-frame-me (lParam = eigene Prozessnummer) um den Rahmen bitten; die
    /// Zentrale antwortet mit frame. Im Rahmen, beim Schließen oder während einer Bitte nur eine Protokollzeile. Wirft
    /// nie.</summary>
    void FrameRequest();

    /// <summary>„⧉ Abdocken“ im Reiter „Nutzung“, auch ein
    /// <c>usage-open</c> der Hauptseite bei abgedocktem Reiter: nach dem Loslassen der Eingabetaste höchstens ein
    /// Nutzungsfenster öffnen bzw. das offene nach vorn holen. <paramref name="section"/> ist vom Parser geprüft (genau
    /// „top“ oder „context“, sonst null).</summary>
    void UndockUsage(string? section);

    /// <summary>Anzeige claude.ai: ein Artefakt-Link aus <c>open-link</c> der Hauptseite in
    /// normalisierter Form (ArtifactLinks.TryNormalize); true, wenn die Anzeige ihn übernimmt (dann öffnet nichts weiter),
    /// false = wie Stufe A (UrlPolicy, Browser). Wirft nie.</summary>
    bool TryShowArtifactLink(string link);

    // Nachrichten der Hauptseite zur Anzeige claude.ai, vom
    // Parser geprüft. Eine Methode je Nachricht. Ausnahmen fängt der Router (Protokoll, banner „error“).

    /// <summary>artifact-view-open: Eintrag des Trackers (<paramref name="key"/>) anzeigen.</summary>
    void ArtifactViewOpen(string key);

    /// <summary>artifact-open-browser: den Eintrag des
    /// Trackers im Browser öffnen, nie in der Anzeige; <paramref name="reply"/> ist die Senke der fragenden Seite (wie open-link).</summary>
    void ArtifactOpenBrowser(string key, IBridgeSink reply);

    /// <summary>artifact-view-bounds: Fläche des Platzhalters in CSS-Pixeln.</summary>
    void ArtifactViewBounds(ArtifactViewBoundsMessage bounds);

    /// <summary>artifact-view-close („← Liste“).</summary>
    void ArtifactViewClose();

    /// <summary>artifact-view-consent („Weiter“ im Hinweis vor der ersten Anmeldung).</summary>
    void ArtifactViewConsent();

    /// <summary>artifact-view-browser („Im Browser öffnen ↗“); <paramref name="reply"/> ist die Senke der fragenden Seite
    /// (wie open-link).</summary>
    void ArtifactViewBrowser(IBridgeSink reply);

    /// <summary>artifact-view-reload („Neu laden“).</summary>
    void ArtifactViewReload();

    /// <summary>artifact-view-undock.</summary>
    void ArtifactViewUndock();

    /// <summary>artifact-view-dock.</summary>
    void ArtifactViewDock();

    /// <summary>artifact-tab mit der Aktion to-central:
    /// der Schlüssel; der Host holt Link und Titel selbst.</summary>
    void ArtifactTabToCentral(string key);

    /// <summary>artifact-view-signout.</summary>
    void ArtifactViewSignOut();

    /// <summary>artifacts-in-app.</summary>
    void ArtifactsInApp(bool on);

    /// <summary>tasks-mcp: neuer Wert von <c>tasks.mcp</c>.</summary>
    void TasksMcp(bool on);

    /// <summary>stats-mcp: neuer Wert von <c>stats.mcp</c>.</summary>
    void StatsMcp(bool on);

    void UpdateMessage(WebMessage message);

    /// <summary>voice-button-mode: neuer Wert von <c>voice.buttonMode</c>, <c>hold</c> oder <c>toggle</c>.</summary>
    void VoiceButtonMode(string mode);

    /// <summary>session-switch-report: Ergebnis eines Laufs der Seite; nur Hauptseite (MainWindow.SessionSwitch.cs).</summary>
    void SessionSwitchReport(SessionSwitchReportMessage m);

    /// <summary>session-switch-action: Handlung des Nutzers (now, cancel, resume, set, popup); nur Hauptseite.</summary>
    void SessionSwitchAction(SessionSwitchActionMessage m);

    /// <summary>artifacts-project-visible: „Ganzes Projekt“ ist aufgeklappt und zu sehen bzw. nicht
    /// mehr; nur dann liest das Cockpit Claudes Protokolle des Projekts.</summary>
    void ArtifactsProjectVisible(bool visible);

    /// <summary>artifacts-project-prefs: neue Werte von <c>artifacts.projectSort</c> und
    /// <c>artifacts.projectOpen</c>.</summary>
    void ArtifactsProjectPrefs(string sort, bool open);

    /// <summary>Vermittler der Anleitung dieses Prozesses; null nur, wenn er fehlt (Tests ohne App).</summary>
    GuideHost? Guide { get; }
}

internal sealed class MessageRouter(
    TerminalSessionController? controller,
    TrackerPublisher? publisher,
    FileActions files,
    GitService? git,
    PreviewService? preview,
    FolderSearch? search,
    AgentTracker? tracker,
    IRouterWindow window,
    IBridgeSink sink,
    bool devToolsAllowed,
    FileLog log,
    Func<string, bool>? isDetachedPreview = null,
    UsageReportService? usage = null,
    Func<bool>? isUsageDetached = null,
    TerminalLinks? terminalLinks = null)
{
    private const string MainTerm = "main";

    private readonly KeymapTracker _keymap = new();
    private readonly HashSet<string> _ignoredTypes = new(StringComparer.Ordinal);   // je Typ einmal ins Protokoll
    private readonly HashSet<string> _detachedDrops = new(StringComparer.Ordinal);  // je Typ einmal (abgedockter Reiter)

    public void Route(WebMessage message, CoreWebView2WebMessageReceivedEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(args);
        try
        {
            RouteCore(message, args);
        }
        catch (Exception ex)
        {
            ReportFailure(message.GetType().Name, ex);
        }
    }

    /// <summary>
    /// Ein Fehler bei einer einzelnen Nachricht darf die Claude-Sitzung nicht beenden. Ins Protokoll nur
    /// Typen und Aufrufliste, nie ex.Message (kann Pfade oder Inhalte aus Claudes Ausgabe enthalten); dazu banner „error“.
    /// </summary>
    private void ReportFailure(string what, Exception ex)
    {
        log.Error($"Fehler beim Verarbeiten einer Nachricht ({what}): {ex.GetType().Name}\n{ex.StackTrace}");
        try
        {
            sink.Send(HostMessages.Banner("error", HostTexts.RouterError));
        }
        catch (Exception sinkEx)
        {
            log.Error($"Hinweis zum Fehler konnte nicht gesendet werden: {sinkEx.GetType().Name}");
        }
    }

    private void RouteCore(WebMessage message, CoreWebView2WebMessageReceivedEventArgs args)
    {
        // Wache: preview-open, -close, -image für einen abgedockten Reiter gehören dem
        // Vorschaufenster; die Hauptseite ersetzte oder schlösse sonst seinen Eintrag im PreviewService.
        if (PreviewWindowMessages.RefusedOnMainPage(message, isDetachedPreview, out var detachedTab))
        {
            var dropped = WebMessageParser.TypeName(message);
            if (_detachedDrops.Add(dropped))
                log.Info($"Hauptfenster: „{dropped}“ für den abgedockten Reiter {detachedTab} verworfen.");
            return;
        }
        switch (message)
        {
            case ReadyMessage ready:
                if (ready.Term == MainTerm)
                {
                    window.Guide?.Release(GuideOwners.Main);   // neuer Handschlag: eine Folge der alten Seite ist vorbei
                    var layout = (nint)KeymapTracker.LayoutForReady(
                        window.FocusKeyboardLayout, KeyboardLayoutTable.ThreadLayout());
                    SendKeymap(layout);
                    _keymap.ReadySent(layout);
                }
                controller?.Handle(message);
                break;
            case InputMessage:
            case BinaryMessage:
            case ResizeMessage:
                controller?.Handle(message);
                break;
            case TitleMessage title:
                if (title.Term == MainTerm)
                    window.SetTerminalTitle(title.Title);
                break;
            case BellMessage:
                window.FlashIfInactive();
                break;
            case OpenLinkMessage link:
                OpenLink(link.Uri);
                break;
            case OpenFileMessage open:
                files.OpenInEditor(open.Path, open.Line, open.Column, Reply());
                break;
            case RevealFileMessage reveal:
                files.Reveal(reveal.Path, Reply());
                break;
            case EditorChosenMessage chosen:
                files.EditorChosen(chosen.Request, chosen.Choice, Reply());
                break;
            case GitDiffRequest diff:
                PreviewReplies.GitDiff(git, diff.Path, Reply(), log);
                break;
            case FileChangesRequest changes:
                // Sofort: im Speicher unter der Sperre des Trackers; path der Antwort = der der Anfrage (Zuordnung).
                sink.Send(PreviewReplies.FileChanges(tracker, changes.Path));
                break;
            case PreviewOpenMessage previewOpen:
                preview?.Open(previewOpen.Tab, previewOpen.Path, Reply());
                break;
            case PreviewCloseMessage previewClose:
                preview?.Close(previewClose.Tab);
                break;
            case PreviewImageRequest image:
                preview?.RequestImage(image.Tab, image.Id, image.Path, Reply());
                break;
            case SearchRequest request:
                search?.Start(request.Id, request.Query, Reply());
                break;
            case ClipboardWriteMessage write:
                ClipboardAccess.SetText(write.Text, log);
                break;
            case PasteRequestMessage paste:
                AnswerPaste(paste.Term);
                break;
            case DropFilesMessage drop:
                PasteDroppedFiles(drop.Term, args);
                break;
            case NotifyMessage notify:
                if (HostTexts.NotifyBanner(notify.Title, notify.Body) is { } text)
                    sink.Send(HostMessages.Banner("info", text));
                break;
            case ProgressMessage:
                break;
            case ProgramStatusMessage programStatus:
                if (programStatus.Term == MainTerm)
                    window.OnProgramStatus(programStatus.Data);
                break;
            case AgentDetailRequest detail:
                if (publisher is not null)
                {
                    foreach (var json in publisher.OpenDetail(detail.Id))
                        sink.Send(json);
                }
                break;
            case MessagesRequest:
                if (publisher is not null)
                {
                    foreach (var json in publisher.MessagesRequested())
                        sink.Send(json);
                }
                break;
            case AgentWindowOpenMessage agentWindow:
                window.OpenAgentWindow(agentWindow.RunKey, agentWindow.AgentId, agentWindow.Frame);
                break;
            case ArchiveOpenMessage:
                window.OpenArchiveWindow();
                break;
            case TasksOpenMessage:
                window.OpenTasksWindow();
                break;
            case BannerActionMessage action:
                window.BannerAction(action.Id, action.Data);
                break;
            case var task when WebMessageParser.TypeName(task).StartsWith("task", StringComparison.Ordinal):
                // tasks-ready und task-* gehören der Seite des Fensters „Aufgaben“.
                var taskType = WebMessageParser.TypeName(task);
                if (_ignoredTypes.Add(taskType))
                    log.Info($"Hauptfenster: Nachricht „{taskType}“ ignoriert (gehört zum Fenster „Aufgaben“).");
                break;
            case SetThemeMessage setTheme:
                window.SetTheme(setTheme.Theme);
                break;
            case SetTermSchemeMessage setTermScheme:
                window.SetTermScheme(setTermScheme.Scheme);
                break;
            case FocusViewMessage focusView:
                window.FocusView(focusView.On);
                break;
            case LinkCheckMessage check:   // nur diese Hauptseite
                terminalLinks?.Check(check, Reply());
                break;
            case TerminalLinkOpenMessage openLink:
                terminalLinks?.Open(openLink, Reply());
                break;
            case FocusViewHintOffMessage:
                window.FocusViewHintOff();
                break;
            case OpenConfigMessage:
                files.OpenConfig(Reply());
                break;
            case CloseBackgroundChosenMessage closeChosen:
                window.CloseBackgroundChosen(closeChosen.Request, closeChosen.Choice);
                break;
            case PreviewUndockMessage undock:
                window.UndockPreview(undock);
                break;
            case PreviewRevealRequest reveal:
                window.RevealDetachedPreview(reveal);
                break;
            case PreviewReadyMessage or PreviewDockMessage:
                var previewType = WebMessageParser.TypeName(message);
                if (_ignoredTypes.Add(previewType))
                    log.Info($"Hauptfenster: Nachricht „{previewType}“ ignoriert (gehört zum Vorschaufenster).");
                break;
            case AgentsReadyMessage or ShowInMainMessage or HistoryRequest:
                var ignored = WebMessageParser.TypeName(message);
                if (_ignoredTypes.Add(ignored))
                    log.Info($"Hauptfenster: Nachricht „{ignored}“ ignoriert (gehört zum Agentenfenster).");
                break;
            case var archive when WebMessageParser.TypeName(archive).StartsWith("archive-", StringComparison.Ordinal):
                var archiveType = WebMessageParser.TypeName(archive);
                if (_ignoredTypes.Add(archiveType))
                    log.Info($"Hauptfenster: Nachricht „{archiveType}“ ignoriert (gehört zum Archivfenster).");
                break;
            // Knopf „⇱ Lösen“ / „⇤ In den Rahmen“ der Statusleiste (MainWindow.Frame.cs); wie
            // central-open vor dem Fall der übrigen central-*.
            case FrameReleaseMessage:
                window.FrameRelease();
                break;
            case FrameRequestMessage:
                window.FrameRequest();
                break;
            // „◈ Zentrale“; vor dem Fall der übrigen central-*, die der Seite der Zentrale gehören.
            case CentralOpenMessage:
                window.OpenCentral();
                break;
            case var central when WebMessageParser.TypeName(central).StartsWith("central-", StringComparison.Ordinal):
                // feste Zeile ohne Daten, je Typ einmal (der Typ stammt aus der Liste des Parsers).
                var centralType = WebMessageParser.TypeName(central);
                if (_ignoredTypes.Add(centralType))
                    log.Info($"Hauptfenster: Nachricht „{centralType}“ ignoriert (gehört zur Zentrale).");
                break;
            // abgedockt gehört der Reiter dem Fenster – nicht zweimal lesen, das Fenster nach vorn.
            case UsageOpenMessage reopen when UsageWindowMessages.RefusedOnMainPage(reopen, isUsageDetached?.Invoke() == true):
                if (_detachedDrops.Add("usage-open"))
                    log.Info("Hauptfenster: „usage-open“ bei abgedocktem Reiter „Nutzung“: Fenster nach vorn.");
                window.UndockUsage(reopen.Section);
                break;
            case UsageOpenMessage:
                if (UsageWindowRules.OpenWithoutService(usage is not null) is { } empty)
                    Reply().Send(empty);   // ohne Dienst: leerer Bericht statt dauerhaft „wird nachgelesen …“
                else
                    usage!.Open(UsageReportService.MainPage, Reply());
                break;
            case UsageCloseMessage:
                usage?.Close(UsageReportService.MainPage);
                break;
            case UsageUndockMessage undockUsage:
                window.UndockUsage(undockUsage.Section);
                break;
            case ArtifactSeenMessage seen:
                tracker?.MarkArtifactSeen(seen.Key);
                break;
            // Anzeige claude.ai.
            case ArtifactViewOpenMessage viewOpen:
                window.ArtifactViewOpen(viewOpen.Key);
                break;
            case ArtifactOpenBrowserMessage openBrowser:
                window.ArtifactOpenBrowser(openBrowser.Key, Reply());
                break;
            case ArtifactViewBoundsMessage bounds:
                window.ArtifactViewBounds(bounds);
                break;
            case ArtifactViewCloseMessage:
                window.ArtifactViewClose();
                break;
            case ArtifactViewConsentMessage:
                window.ArtifactViewConsent();
                break;
            case ArtifactViewBrowserMessage:
                window.ArtifactViewBrowser(Reply());
                break;
            case ArtifactViewReloadMessage:
                window.ArtifactViewReload();
                break;
            case ArtifactViewUndockMessage:
                window.ArtifactViewUndock();
                break;
            case ArtifactViewDockMessage:
                window.ArtifactViewDock();
                break;
            case ArtifactViewSignOutMessage:
                window.ArtifactViewSignOut();
                break;
            // die Hauptseite nimmt nur to-central, und dort ist der Schlüssel Pflicht.
            case ArtifactTabMessage tab:
                if (ArtifactTabDoors.MainPageAccepts(tab.Action) && tab.Key is { } tabKey)
                {
                    window.ArtifactTabToCentral(tabKey);
                }
                else
                {
                    var tabType = $"artifact-tab {tab.Action}";   // Aktion aus der festen Liste (ArtifactTabActions.All)
                    var tabWhy = ArtifactTabDoors.MainPageAccepts(tab.Action) ? "ohne Schlüssel" : "nicht für die Hauptseite";   // de: Protokoll
                    if (_ignoredTypes.Add($"{tabType} {tabWhy}"))
                        log.Info($"Hauptfenster: Nachricht „{tabType}“ verworfen ({tabWhy}).");
                }
                break;
            case ArtifactsInAppMessage inApp:
                window.ArtifactsInApp(inApp.On);
                break;
            case TasksMcpMessage tasksMcp:
                window.TasksMcp(tasksMcp.On);
                break;
            case StatsMcpMessage statsMcp:
                window.StatsMcp(statsMcp.On);
                break;
            case UpdateCheckNowMessage or UpdateAutoCheckMessage or UpdateOpenNotesMessage
                or UpdateInstallMessage or UpdateWaitMessage or UpdateWaitCancelMessage or UpdateDialogMessage or UpdateIdleFactsMessage:
                window.UpdateMessage(message);
                break;
            case VoiceButtonModeMessage voiceButtonMode:
                window.VoiceButtonMode(voiceButtonMode.Mode);
                break;
            case SessionSwitchReportMessage switchReport:
                window.SessionSwitchReport(switchReport);
                break;
            case SessionSwitchActionMessage switchAction:
                window.SessionSwitchAction(switchAction);
                break;
            case ArtifactsProjectVisibleMessage projectVisible:
                window.ArtifactsProjectVisible(projectVisible.Visible);
                break;
            case ArtifactsProjectPrefsMessage projectPrefs:
                window.ArtifactsProjectPrefs(projectPrefs.Sort, projectPrefs.Open);
                break;
            case ArtifactWindowReadyMessage:
                var artifactWindowType = WebMessageParser.TypeName(message);
                if (_ignoredTypes.Add(artifactWindowType))
                    log.Info($"Hauptfenster: Nachricht „{artifactWindowType}“ ignoriert (gehört zum Fenster der Anzeige claude.ai).");
                break;
            case UsageReadyMessage or UsageDockMessage:
                var usageType = WebMessageParser.TypeName(message);
                if (_ignoredTypes.Add(usageType))
                    log.Info($"Hauptfenster: Nachricht „{usageType}“ ignoriert (gehört zum Nutzungsfenster).");
                break;
            // die fünf guide-Nachrichten an den Host des Prozesses (Dateien nie auf dem UI-Thread, im Host).
            case GuideRequestMessage guideRequest:
                window.Guide?.Request(GuideOwners.Main, guideRequest, sink);
                break;
            case GuideSeenMessage guideSeen:
                window.Guide?.Seen(GuideOwners.Main, guideSeen);
                break;
            case GuideOfferMessage guideOffer:
                window.Guide?.Offer(guideOffer);
                break;
            case GuideResetMessage guideReset:
                window.Guide?.Reset(guideReset, sink);
                break;
            case GuideEnabledMessage guideEnabled:
                window.Guide?.SetEnabled(guideEnabled.On, sink);
                break;
            case LogMessage js:
                JsLog.Write(log, "js: ", js);
                break;
            case CommandMessage command:
                RouteCommand(command.Name);
                break;
        }
    }

    /// <summary>
    /// Layoutwechsel im Betrieb: Layout des Fokus-Threads abfragen und bei einem Wechsel keymap senden. Wirft nie
    /// (läuft auch aus einem Zeitgeber; eine Ausnahme dort beendete das Cockpit über die globalen Handler).
    /// </summary>
    public void CheckKeyboardLayout()
    {
        try
        {
            var layout = window.FocusKeyboardLayout;
            if (_keymap.Observe(layout, windowOpen: !window.IsClosing))
                SendKeymap(layout);
        }
        catch (Exception ex)
        {
            log.Error($"keymap nach einem Layoutwechsel nicht gesendet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Strg-Tabelle des Layouts <paramref name="hkl"/> an die Seite senden.</summary>
    private void SendKeymap(nint hkl)
    {
        var layout = KeyboardLayoutTable.ForLayout(hkl, log);
        sink.Send(HostMessages.Keymap(layout.Name, layout.Tables.Ctrl, layout.Tables.CtrlShift));
        log.Info($"keymap gesendet: Layout {layout.Name}.");
    }

    // Artefakt-Links von claude.ai zuerst an die Anzeige (LinkOpener entscheidet, das Fenster prüft
    // artifacts.inApp); sonst wie Stufe A.
    private void OpenLink(string uri) => LinkOpener.Open(uri, files, Reply(), log, window.TryShowArtifactLink);

    /// <summary>Senke für Antworten an die Seite, die gerade gefragt hat (Kopf); vor jedem await binden.</summary>
    private IBridgeSink Reply() => sink is WebViewBridgeSink page ? page.ForPage() : sink;

    private void AnswerPaste(string term)
    {
        // Immer eine Antwort: Text, sonst nur Bild, sonst leer (die Seite entscheidet über das leere Einfügen).
        var content = ClipboardAccess.Read(log);
        sink.Send(HostMessages.Paste(term, content.Text, content.Text is null && content.HasImage));
    }

    private void PasteDroppedFiles(string term, CoreWebView2WebMessageReceivedEventArgs args)
    {
        var paths = DroppedPaths.From(args);
        if (paths.Count == 0)
        {
            log.Warn("drop-files ohne Dateien verworfen.");
            return;
        }
        sink.Send(HostMessages.Paste(term, DropText.Format(paths), false));
    }

    private void RouteCommand(string name)
    {
        switch (name)
        {
            case "restart":
                if (controller is null)
                {
                    log.Warn("Neustart ignoriert: Claude kann wegen eines Fehlers beim Start nicht laufen.");
                    return;
                }
                if (window.IsClosing)
                {
                    log.Warn("Neustart ignoriert: Das Fenster schließt gerade.");
                    return;
                }
                log.Info("Neustart von Claude angefordert.");
                window.ClaudeRestarting();
                controller.Restart();
                break;
            case "close":
                window.CloseWindow();
                break;
            case "devtools":
                if (devToolsAllowed)
                    window.OpenDevTools();
                else
                    log.Warn("Befehl „devtools“ ignoriert: Einstellung „devTools“ war beim Start aus.");
                break;
            default:
                log.Warn($"Unbekannter Befehl der Oberfläche ignoriert: „{TextUtil.Clip(name, 40)}“.");
                break;
        }
    }
}
