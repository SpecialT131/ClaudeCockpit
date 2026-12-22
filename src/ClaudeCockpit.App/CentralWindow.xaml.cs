// CentralWindow.xaml.cs – Fenster der Zentrale: WebView2 mit central.html, eigene Statusdatei (Art central), Befehle eines
//                         Zweitstarts, Neuaufbau nach einem Absturz des Browserprozesses
// Stand: 2026-12-22
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Guide;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Windowing;
using Microsoft.Web.WebView2.Core;

namespace ClaudeCockpit.App;

public partial class CentralWindow : SideWindow
{
    private const string CentralPrefix = "Zentrale: ";   // Vorsatz der Protokollzeilen (Rahmen: LogPrefix)   // de: Protokoll
    private const string UnroutedReason = "ohne Weg in der Zentrale";   // Rückfall: jede Nachricht der Tür hat einen Weg   // de: Protokoll
    private const long AcceptedLogIntervalMs = 60_000;   // höchstens eine Zeile je Minute zu angenommenen Befehlen
    private static readonly TimeSpan StatusRemoveWait = TimeSpan.FromSeconds(1);

    private readonly StartupState _startup;
    private readonly DateTimeOffset _processStarted;
    private readonly BrowserRecovery _browserRecovery = new();   // höchstens 3 Neuaufbauten in 5 min (wie das Hauptfenster)
    private readonly FailureLogGate _rejected = new();           // Zeilen zu verworfenen Befehlen
    private readonly GuideHost? _guide;   // Vermittler der Anleitung des Prozesses

    // Nur UI-Thread.
    private uint _centralMessage;        // registrierte Nachricht ClaudeCockpit.Central.v1; 0 = keine
    private HwndSource? _source;         // für den eigenen Hook der Befehle
    private CockpitStatusWriter? _statusWriter;   // eigene Statusdatei; null ohne Ordner
    private bool _announced;             // erster Handschlag gelaufen
    private bool _closing;               // Closing ist gelaufen: keine Befehle mehr
    private bool _closingSideWindows;    // Closing schließt die Nebenfenster der Zentrale
    private bool _rebuilding;            // ein Neuaufbau läuft (ab dem Knopf schon während des Wartens auf die Eingabetaste)
    private bool _rebuildPending;        // Absturz gemeldet, während ein Neuaufbau lief: danach nachholen
    private bool _failureDownload;       // ihr Knopf öffnet die Seite der WebView2-Runtime statt neu aufzubauen
    private bool _fallbackDark = true;   // Farbschema der Ersatzanzeige
    private bool _inSizeMove;            // modale Schleife des Ziehens oder der Größenänderung läuft
    private bool _minSizePending;        // eine Neuberechnung der Mindestgröße steht auf dem Dispatcher aus
    private long _acceptedLoggedAt = long.MinValue;   // Environment.TickCount64 der letzten Zeile „angenommen“
    private int _acceptedUnlogged;                    // angenommene Befehle seit dieser Zeile ohne eigene Zeile

    /// <param name="startup">Startzustand des Prozesses (Modus Central: Konfiguration, Optionen, Ordner der Statusdateien).</param>
    /// <param name="log">Protokoll des Prozesses.</param>
    internal CentralWindow(StartupState startup, FileLog log)
        : base(Options(startup, log))
    {
        _startup = startup;
        _guide = startup.Guide;
        _processStarted = ProcessStartUtc();
        _configWarnings = startup.ConfigWarnings;
        InitializeComponent();
        Title = HostTexts.CentralWindowTitle;
        RecoveryFailedHeading.Text = WindowTexts.Current.Hub;
        RecoveryFailedLabel.Text = HostTexts.CentralRecoveryFailedText;
        RecoveryRetryButton.Content = HostTexts.RecoveryRetryButton;
        // Mindestgröße zum gewählten Platz, bevor SourceInitialized ihn setzt.
        ApplyMinSize(new PixelRect(Placement.Left, Placement.Top, Placement.Left + Placement.Width, Placement.Top + Placement.Height));
        InitializeWebView(WebViewContainer);
        SourceInitialized += OnCentralSourceInitialized;   // nach dem Rahmen (er setzt Hwnd)
        Closing += OnCentralClosing;                         // nach dem Rahmen (er speichert die Lage)
        WebViewHost.BrowserProcessExited += OnBrowserProcessExited;   // statisch: in ReleaseOwnResources wieder ab

        _discovery = new EditorDiscovery(log);
        _files = new FileActions(() => Config, StartupState.ConfigPath, _discovery, log);
        _folderList = CreateFolderList(startup);
        _themeSaves = new ConfigSaveQueue(SaveTheme, OnThemeSaved);
        _tasksMcpSaves = new ConfigSaveQueue(SaveTasksMcp, OnTasksMcpSaved);
        _statsMcpSaves = new ConfigSaveQueue(SaveStatsMcp, OnStatsMcpSaved);
        _artifactsInAppSaves = new ConfigSaveQueue(SaveArtifactsInApp, OnArtifactsInAppSaved);
        _centralPrefsSaves = new ConfigSaveQueue(SaveCentralPrefs, OnCentralPrefsSaved);   // central-prefs
        _watcher = new ConfigWatcher(StartupState.ConfigPath, Dispatcher, log);
        _watcher.Changed += OnConfigChanged;
        _watcher.Start();
        // Ohne WinRT und ohne Registrierung bis zur ersten Abfrage von Available.
        _toasts = new ToastService(log, Dispatcher, Environment.ProcessId, startup.Config.NotificationsWindows);
        _toasts.Activated += OnToastActivated;
        _taskbar = new TaskbarState(log);
        _taskRunner = CreateTaskRunner(startup);         // Ausführer auch in der Zentrale; ohne Orte keiner
        _tasksService = CreateTasksService(startup);     // Dienst des Bereichs „Aufgaben“
        _tasksHost = CreateTasksHost(startup);           // Bereich „Aufgaben“
        InitUpdate();                                    // Dienst und Präsentierer (CentralWindow.Update.cs); wirft nie
    }

    /// <summary>Prüfungen (vor jedem Fenster), dann Platz und Werte für den Rahmen.</summary>
    private static SideWindowOptions Options(StartupState startup, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(log);
        var path = WindowPlacementStore.DefaultCentralWindowPath;
        var (placement, rule) = CentralWindowPlacement.Choose(WindowPlacementStore.Load(path, log), ScreenList.Query());
        log.Info($"{CentralPrefix}Fenster „{rule}“.");
        return new SideWindowOptions(log, CentralPrefix, CockpitOrigin.CentralPage, startup.Config, placement, path,
                                     MaximizeRequested: placement.Maximized, ClosedLine: CentralPrefix + "Fenster geschlossen.");   // de: Protokoll
    }

    // ── Fenster ──────────────────────────────────────────────────────────────────────────────────────────

    private void OnCentralSourceInitialized(object? sender, EventArgs e) => Guarded("Einrichten der Zentrale", () =>   // de: Protokoll
    {
        _centralMessage = CentralChannel.Register();
        if (_centralMessage == 0)
            Log.Warn($"{LogPrefix}Fensternachricht nicht registriert; ein zweiter Start erreicht diese Zentrale nicht.");
        _source = HwndSource.FromHwnd(Hwnd);
        _source?.AddHook(CentralWndProc);
        StartStatusFile();
        StartStartParts();   // Editor-Suche, erste Messung der Voraussetzungen, Sprungliste (CentralWindow.Start.cs)
        StartSessionParts(); // Leser: Statusdateien, claude agents, Archiv, catalog.db
        StartFrameParts();   // Rahmen: Folgen beim Wiederherstellen, Eintrag in agent-windows.json
        _ = RestoreArtifactTabsAsync();   // Reiterdatei einmal lesen, danach ein Wunsch eines Cockpits
    });

    /// <summary>Eigene Statusdatei (Kopf, „SourceInitialized“): einmal mit dem Fenster; geschrieben im Hintergrund.</summary>
    private void StartStatusFile()
    {
        if (_startup.CockpitsFolder is not { } folder)
        {
            Log.Warn($"{LogPrefix}kein Ordner für die Statusdatei (LOCALAPPDATA fehlt); ein zweiter Start findet diese Zentrale nicht.");
            return;
        }
        var started = _processStarted.ToUnixTimeMilliseconds();
        var writer = new CockpitStatusWriter(folder, TimeProvider.System, Log.Warn);
        _statusWriter = writer;
        var file = Path.Combine(folder, CockpitStatusPaths.FileName(Environment.ProcessId, started));
        Log.Info($"{LogPrefix}Statusdatei „{file}“{(_startup.Options?.CockpitsDir is null ? "" : " (Prüf-Option)")}.");
        writer.Update(OwnStatusNow());   // CentralWindow.Update.cs: mit lastInput aus update-idle-facts
    }

    // Verhindert das Schließen nie. Ab jetzt keine Befehle mehr; die Datei verschwindet gleich (im
    // Hintergrund). Fand ein Zweitstart sie noch, geht sein Befehl verloren; er sieht danach das Fenster zerstört oder
    // ausgeblendet (CentralChannel.IsShown), fragt weiter und übernimmt, sobald der Mutex frei ist.
    // danach Messungen ab, den Bereich „Aufgaben“ anhalten, den Ausführer abgeben (ein laufender Lauf läuft weiter, ein anderes Cockpit übernimmt), keine
    // Konfiguration mehr.
    private void OnCentralClosing(object? sender, CancelEventArgs e) => Guarded("Schließen der Zentrale", () =>   // de: Protokoll
    {
        _closing = true;
        _guide?.Release(GuideOwners.Central);   // die Folge dieses Fensters freigeben
        UiStallWatch.Stop();   // vor den gewollten Wartezeiten beim Schließen: kein Hänger (Hänger-Diagnose, 2026-12-01)
        _statusWriter?.Remove();
        StopStartParts();
        StopSessionParts();
        Guarded("Freigeben des Bereichs „Dateien“", ResetFiles);   // de: Protokoll
        // detach an jedes gerahmte Cockpit, Eintrag aus agent-windows.json (CentralWindow.Frame.cs) – erst nach dem Abbruch
        // der Abläufe, sonst käme ein frame eines laufenden Ablaufs nach dem detach an.
        StopFrameParts();
        StopRunnerParts();
        _closingSideWindows = true;
        Guarded("Schließen der Anzeige claude.ai", CloseArtifactViewForExit);   // de: Protokoll
        Guarded("Schließen des Archivfensters", CloseArchiveWindowForExit);   // sein Closed gibt die Orte frei (Thread-Pool)   // de: Protokoll
        Guarded("Beenden der Beobachtung von config.json", _watcher.Dispose);   // de: Protokoll
    });

    private protected override void ReleaseOwnResources()
    {
        Guarded("Beenden der Statistik", StopStats);   // vor den übrigen Diensten, höchstens 2 s (CentralWindow.Stats.cs)   // de: Protokoll
        Guarded("Freigeben der Anzeige claude.ai", ReleaseArtifactViewAtExit);   // ein übriges Steuerelement   // de: Protokoll
        Guarded("Freigeben der Orte des Archivfensters", ReleaseArchiveAtExit);   // eine übrige Lesequelle (Thread-Pool)   // de: Protokoll
        ReleaseRunnerParts();
        ReleaseSessionParts();
        ReleaseFrameParts();
        Guarded("Abmelden vom Absturz des Browserprozesses", () => WebViewHost.BrowserProcessExited -= OnBrowserProcessExited);
        Guarded("Abmelden der Befehle", () =>   // de: Protokoll
        {
            var source = _source;
            _source = null;
            if (source is { IsDisposed: false })
                source.RemoveHook(CentralWndProc);
        });
        Guarded("Löschen der Statusdatei", () =>   // de: Protokoll
        {
            var writer = _statusWriter;
            _statusWriter = null;
            if (writer is not null && !writer.WaitRemoved(StatusRemoveWait))
                Log.Warn($"{LogPrefix}Statusdatei beim Beenden nicht rechtzeitig gelöscht.");
        });
    }

    // ── Befehle eines Zweitstarts ───────────────────────────────────────────────────────────────────────────

    private nint CentralWndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_centralMessage != 0 && unchecked((uint)msg) == _centralMessage)
            OnCentralCommand(wParam, lParam);
        return 0;
    }

    /// <summary>Registrierte Nachricht der Zentrale (Kopf, „Befehle“). UI-Thread; wirft nie.</summary>
    private void OnCentralCommand(nint wParam, nint lParam)
    {
        using var section = UiActivity.Enter(UiSections.CentralCommand);
        try
        {
            // lParam je Befehl – CentralFrameMe nur mit einer Prozessnummer, die übrigen nur 0.
            if (!CentralCommands.TryDecode(wParam, out var command) || !CentralCommands.AcceptsLParam(command, lParam))
            {
                LogRejected($"{LogPrefix}unbekannter Befehl verworfen.");   // de: Protokoll
                return;
            }
            using var named = UiActivity.Enter(UiSections.Command(command));
            if (IsClosed || _closing)
            {
                LogRejected($"{LogPrefix}Befehl verworfen (das Fenster schließt).");   // de: Protokoll
                return;
            }
            if (!CentralCommands.Accept(command, isCentral: true, CockpitStates.Idle))
            {
                LogRejected($"{LogPrefix}Befehl verworfen (nur für Cockpits).");   // de: Protokoll
                return;
            }
            if (command == CentralCommand.CentralFrameMe)
            {
                // Nie wie CentralShow: die Zentrale kommt nicht nach vorn; das Cockpit der Prozessnummer wird gelegt.
                FrameMe((int)lParam);   // CentralWindow.Frame.cs
                return;
            }
            // eigene Reihenfolge vor dem allgemeinen BringToFront – Befehl 13 holt das
            // Fenster der Anzeige nach vorn, nicht das Hauptfenster; Befehl 14 holt nichts nach vorn. Über den Dispatcher, nie im
            // Hook (CentralWindow.ArtifactTabs.cs).
            if (command == CentralCommand.CentralShowArtifact)
            {
                Dispatcher.BeginInvoke(new Action(() => Guarded("Sprung aus dem Cockpit", OnShowArtifactCommand)));   // de: Protokoll
                return;
            }
            if (command == CentralCommand.CentralArtifactSignOut)
            {
                Dispatcher.BeginInvoke(new Action(() => Guarded("Abmelden aus einem Cockpit", OnArtifactSignOutCommand)));   // de: Protokoll
                return;
            }
            // für das Update schließen. Vor dem allgemeinen BringToFront (die Zentrale kommt nicht nach vorn,
            // sie schließt nur); die Arbeit über den Dispatcher, nie im Hook (CentralWindow.Update.cs).
            if (command == CentralCommand.CentralUpdateClose)
            {
                Dispatcher.BeginInvoke(new Action(() => Guarded("Schließen fürs Update", CloseForUpdate)));   // de: Protokoll
                return;
            }
            BringToFront();
            LogAccepted(command == CentralCommand.CentralPickFolder ? "„Ordner wählen“" : "„zeige dich“");   // de: Protokoll
            if (command == CentralCommand.CentralPickFolder)
                Dispatcher.BeginInvoke(new Action(() => PickFolder("CentralPickFolder")));
        }
        catch (Exception ex)
        {
            LogFailure("Befehl der Zentrale", ex);   // de: Protokoll
        }
    }

    private void LogRejected(string line)
    {
        if (_rejected.ShouldLog()) Log.Info(line);
    }

    /// <summary>Zeile zu einem angenommenen Befehl: höchstens eine je Minute, mit der Zahl der Befehle seit der letzten Zeile.</summary>
    private void LogAccepted(string what)
    {
        var now = Environment.TickCount64;
        if (_acceptedLoggedAt != long.MinValue && now - _acceptedLoggedAt < AcceptedLogIntervalMs)
        {
            _acceptedUnlogged++;
            return;
        }
        var more = _acceptedUnlogged > 0 ? $" ({_acceptedUnlogged} weitere seit der letzten Zeile)" : "";   // de: Protokoll
        _acceptedLoggedAt = now;
        _acceptedUnlogged = 0;
        Log.Info($"{LogPrefix}Befehl {what} angenommen, nach vorn geholt{more}.");
    }

    // ── Seite ────────────────────────────────────────────────────────────────────────────────────────────

    private protected override void RouteCore(WebMessage message) => RouteCentral(message, null);

    // Mit den Daten des Ereignisses: central-drop-folder liest die Pfade aus den
    // AdditionalObjects, die nur während des Ereignisses gelten.
    private protected override void RouteCore(WebMessage message, CoreWebView2WebMessageReceivedEventArgs args) =>
        RouteCentral(message, args);

    private void RouteCentral(WebMessage message, CoreWebView2WebMessageReceivedEventArgs? args)
    {
        var type = WebMessageParser.TypeName(message);
        if (!CentralMessages.Accepts(message, out var reason))
        {
            Ignore(type, reason);   // je Typ einmal ins Protokoll (Rahmen)
            return;
        }
        switch (message)
        {
            case CentralReadyMessage:
                _guide?.Release(GuideOwners.Central);   // neuer Handschlag: eine Folge der alten Seite ist vorbei
                SendHandshake();
                return;
            case LogMessage js:
                JsLog.Write(Log, "js (Zentrale): ", js);   // de: Protokoll
                return;
            case CommandMessage { Name: "close" }:
                Dispatcher.BeginInvoke(new Action(CloseQuietly));
                return;
            case CentralRecheckMessage:
                Recheck();
                return;
            case CentralHideMessage hide:
                _ = ChangeHiddenAsync(hide.Cwd, hide: true);
                return;
            case CentralUnhideMessage unhide:
                _ = ChangeHiddenAsync(unhide.Cwd, hide: false);
                return;
            case CentralNewMessage start:
                StartNew(start.Cwd);
                return;
            case CentralContinueLastMessage last:
                ContinueLast(last.Cwd);
                return;
            case CentralOpenFolderMessage:
                PickFolder("central-open-folder");
                return;
            case CentralResumeMessage resume:
                ResumeSession("central-resume", resume.SessionId);
                return;
            case CentralAttachMessage attach:
                Attach(attach.BackgroundId, attach.Cwd);
                return;
            case CentralDropFolderMessage:
                // Die Pfade jetzt lesen: Die AdditionalObjects gelten nur während des Ereignisses.
                DropFolder(args is null ? [] : DroppedPaths.From(args));
                return;
            case CentralSelectMessage select:
                Select(select);
                return;
            case CentralFrontMessage front:
                _ = FrontAsync(front.SessionId, front.Pid);
                return;
            case CentralRefreshMessage:
                RefreshSessions();
                OfferTaskRunsRead(force: true);
                return;
            case CentralFrameBoundsMessage bounds:
                OnFrameBounds(bounds);
                return;
            case CentralSideToggleMessage toggle:
                SideToggle(toggle);
                return;
            case CentralSideWithMessage with:
                SideWith(with);
                return;
            case CentralSideFrontMessage sideFront:
                SideFront(sideFront);
                return;
            case CentralSideEndMessage:
                SideEnd();
                return;
            case CentralReleaseMessage release:
                ReleaseRow(release.SessionId, release.Pid);
                return;
            case CentralReframeMessage reframe:
                ReframeRow("central-reframe", reframe.SessionId, reframe.Pid);
                return;
            case CentralAreaMessage area:
                SetCentralArea(area.Area);
                return;
            case SearchRequest request:
                FilesSearch(request);
                return;
            case PreviewOpenMessage previewOpen:
                FilesPreviewOpen(previewOpen);
                return;
            case PreviewCloseMessage previewClose:
                FilesPreviewClose(previewClose);
                return;
            case PreviewImageRequest image:
                FilesPreviewImage(image);
                return;
            case GitDiffRequest diff:
                FilesGitDiff(diff);
                return;
            case OpenFileMessage openFile:
                FilesOpen(openFile);
                return;
            case RevealFileMessage revealFile:
                FilesReveal(revealFile);
                return;
            case EditorChosenMessage chosen:
                FilesEditorChosen(chosen);
                return;
            case ClipboardWriteMessage write:
                FilesCopy(write);
                return;
            case SetThemeMessage theme:
                SetTheme(theme.Theme);
                return;
            case TasksMcpMessage mcp:
                SetTasksMcp(mcp.On);
                return;
            case StatsMcpMessage stats:
                SetStatsMcp(stats.On);
                return;
            case UpdateCheckNowMessage:
            case UpdateAutoCheckMessage:
            case UpdateOpenNotesMessage:
            case UpdateInstallMessage:   // Verarbeitung im Präsentierer
            case UpdateWaitMessage:
            case UpdateWaitCancelMessage:
            case UpdateDialogMessage:
                _update?.Handle(message);
                return;
            case UpdateIdleFactsMessage idleFacts:   // gehört der eigenen Statusdatei
                ApplyIdleFacts(idleFacts);
                return;
            // die vier Nachrichten, die die Zentrale annimmt (kein guide-offer), an den Host des Prozesses.
            case GuideRequestMessage guideRequest:
                if (Sink is { } guideSink)
                    _guide?.Request(GuideOwners.Central, guideRequest, guideSink);
                return;
            case GuideSeenMessage guideSeen:
                _guide?.Seen(GuideOwners.Central, guideSeen);
                return;
            case GuideResetMessage guideReset:
                if (Sink is { } resetSink)
                    _guide?.Reset(guideReset, resetSink);
                return;
            case GuideEnabledMessage guideEnabled:
                if (Sink is { } enabledSink)
                    _guide?.SetEnabled(guideEnabled.On, enabledSink);
                return;
            case ArtifactsInAppMessage inApp:
                SetArtifactsInApp(inApp.On);
                return;
            case ArtifactViewSignOutMessage:
                _ = SignOutArtifactViewAsync();
                return;
            case OpenConfigMessage:
                WithReply(reply => _files.OpenConfig(reply));
                return;
            case OpenLinkMessage link:
                WithReply(reply => OpenCentralLink(link.Uri, reply));   // Artefakt-Links mit Anzeige in ihr Fenster
                return;
            case CentralRevealMessage reveal:
                RevealFolder(reveal.Cwd);
                return;
            case CentralCopyIdMessage copy:
                CopySessionId(copy.SessionId);
                return;
            case CentralMessagesRequest messages:
                RequestRecentMessages(messages.SessionId);
                return;
            case CentralPrefsMessage prefs:
                SetCentralPrefs(prefs);
                return;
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
            case TaskReviewMessage:   // Antwort aus TasksPageHost.Route, auch ohne Orte
            case TaskRuleCheckMessage:
                RouteTasks(message, type);
                return;
            case CentralTaskContinueMessage taskContinue:
                ContinueTaskRun(taskContinue, type);
                return;
            case ArtifactOpenBrowserMessage openBrowser:
                WithReply(reply => OpenArtifactInBrowser(openBrowser.Key, reply));
                return;
            case ArchiveSearchRequest talks:
                SearchTalks(talks);
                return;
            case ArtifactViewOpenMessage view:
                OpenArtifactInView(view.Key);
                return;
            // die Seite der Zentrale nimmt nur „window“ (Knopf
            // „claude.ai-Reiter“: Fenster ohne bestimmtes Artefakt); jede andere Aktion je Aktion einmal mit fester Zeile, ohne Schlüssel.
            case ArtifactTabMessage tab:
                if (!ArtifactTabDoors.CentralPageAccepts(tab.Action))
                {
                    Ignore($"{type} {tab.Action}", "nicht aus der Seite der Zentrale");   // de: Protokoll
                    return;
                }
                OpenTabsWindow();
                return;
            case ArchiveAgentRequest agent:
                OpenArchiveAt(agent.Key, agent.Query);
                return;
            // „gesehen“ und „wieder zeigen“; der Dienst reiht nur ein (StatsService.Hints.cs).
            case CentralStatsHintMessage hint:
                _stats?.HintAction(hint);
                return;
            default:
                Ignore(type, UnroutedReason);   // nicht erreichbar, solange jede Nachricht der Tür einen Weg hat
                return;
        }
    }

    private void SendHandshake()
    {
        if (IsClosed || Sink is not { } sink) return;
        sink.NewPage();
        ClearSelection();    // die neue Seite wählt neu; bis dahin liest nichts nach; Bereich „Sitzungen“
        _stateThrottle.Reset();   // die neue Seite bekommt den Stand sofort
        SendConfig(sink);
        Ready = true;
        SendUpdateView();   // Stand der Update-Funktion
        Log.Info($"{LogPrefix}Seite bereit ({(_announced ? "neu geladen" : "erster Handschlag")}).");
        _announced = true;
        RefreshStartData();   // Ordner und Voraussetzungen (laufende oder letzte Messung), dann central-state
        _tasksHost.PageReady();   // Pumpe zurück, Stand lesen (ohne Orte der Stand „aus“); CentralWindow.Tasks.cs
        SendArtifactsHandshake(sink);   // letzte central-artifacts, central-archive, neue Übersicht (CentralWindow.Artifacts.cs)
        SendStatsHandshake(sink);       // letzte central-stats, -reading und -hints, neue Übersicht (CentralWindow.Stats.cs)
        SendTaskRunsHandshake(sink);    // letzte central-task-runs, neues Lesen (CentralWindow.TaskRuns.cs)
        SendArtifactTabsHandshake();    // central-artifact-tabs { count } (CentralWindow.ArtifactTabs.cs)
        if (_pickOnFirstReady)
        {
            _pickOnFirstReady = false;
            PickFolder("--cockpit-pick-folder");
        }
    }

    // ── Absturz des Browserprozesses ───────────────────────────────────────────────────────────────────

    /// <summary>Der Browserprozess der gemeinsamen Umgebung ist abgestürzt (UI-Thread, höchstens einmal je Umgebung; Kopf,
    /// „Absturz des Browserprozesses“). Wirft nie (das Ereignis läuft direkt im Dispatcher).</summary>
    private void OnBrowserProcessExited()
    {
        try
        {
            if (IsClosed || _closing) return;
            if (_rebuilding)
            {
                _rebuildPending = true;
                Log.Info($"{LogPrefix}Absturz des Browserprozesses während des Neuaufbaus der Anzeige; Neuaufbau folgt danach.");
                return;
            }
            if (!_browserRecovery.TryBegin(TimeSpan.FromMilliseconds(Environment.TickCount64)))
            {
                Log.Error($"{LogPrefix}Anzeige nicht neu aufgebaut: zu viele Abstürze.");
                ReleaseDisplay();
                ShowRecoveryFailed();
                return;
            }
            _ = RebuildDisplayAsync($"Versuch {_browserRecovery.LastAttempt}/{_browserRecovery.MaxAttempts}", waitForEnter: false);
        }
        catch (Exception ex)
        {
            LogFailure("Absturz des Browserprozesses", ex);
        }
    }

    /// <summary>Abbau der Anzeige: das WebView2 dieses Fensters (das Fenster bleibt offen, bis zum Handschlag der neuen Seite
    /// sendet es nichts), dann die Umgebung vergessen. Mehrfach aufrufbar; nur UI-Thread.</summary>
    private void ReleaseDisplay()
    {
        ReleaseWebView();
        ClearSelection();                 // ohne Seite liest nichts nach
        // die Kopfseite des Fensters der Anzeige claude.ai teilt die Umgebung;
        // die Anzeige darunter hat ihre eigene und bleibt.
        _artifactWindow?.ReleaseWebView();
        _archiveWindow?.ReleaseWebView();   // die Seite des Archivfensters der Zentrale ebenso
        WebViewHost.ResetSharedEnvironment();
    }

    /// <summary>Neuaufbau (Kopf): Abbau, Ersatzanzeige weg, neues WebView2 im selben Fenster (Rahmen). Mit
    /// <paramref name="waitForEnter"/> (Knopf „Erneut versuchen“) erst nach dem Loslassen der Eingabetaste. Nie zweimal
    /// zugleich; ein Absturz währenddessen folgt danach. Wirft nie.</summary>
    private async Task RebuildDisplayAsync(string label, bool waitForEnter)
    {
        if (_rebuilding) return;
        _rebuilding = true;
        try
        {
            if (waitForEnter)
            {
                // Die Eingabetaste löst den Knopf beim Drücken aus; ihre Wiederholungen gingen sonst an die neue Seite.
                var log = Log;
                await Task.Run(() => HeldKeys.WaitForEnterRelease("Neuaufbau der Anzeige der Zentrale", log));   // de: Protokoll
                if (IsClosed || _closing) return;
            }
            // Ein Absturz, der vor diesem Punkt gemeldet wurde, betrifft die Umgebung, die ReleaseDisplay gleich verwirft.
            _rebuildPending = false;
            ReleaseDisplay();
            HideRecoveryFailed();
            Log.Info($"{LogPrefix}Anzeige wird neu aufgebaut ({label}).");
            // Wirft nie; scheitert er, zeigt KeepOpenAfterFailure die Ersatzanzeige. Den Stand des Bereichs „Aufgaben“ bringt der
            // Handschlag der neuen Seite.
            await RebuildWebViewAsync();
            // die Kopfseite des Fensters der Anzeige claude.ai im selben Fenster neu (wirft nie; ihr
            // Handschlag bringt den Stand der Anzeige), wie im Cockpit.
            if (!IsClosed && !_closing && _artifactWindow is { IsOpen: true } artifactWindow)
                _ = artifactWindow.RebuildWebViewAsync();
            // die Seite des Archivfensters ebenso (wirft nie, ein geschlossenes tut nichts; ihr Handschlag bringt den Stand).
            if (!IsClosed && !_closing && _archiveWindow is { } archiveWindow)
                _ = archiveWindow.RebuildWebViewAsync();
        }
        catch (Exception ex)
        {
            LogFailure("Neuaufbau der Anzeige", ex);   // de: Protokoll
            Guarded("Ersatzanzeige", () =>
            {
                ReleaseDisplay();
                ShowRecoveryFailed();
            });
        }
        finally
        {
            _rebuilding = false;
            if (_rebuildPending && !IsClosed && !_closing)
            {
                _rebuildPending = false;
                _ = Dispatcher.BeginInvoke(new Action(OnBrowserProcessExited));
            }
        }
    }

    /// <summary>Ersatzanzeige nach zu vielen Abstürzen: den ganzen Behälter ausblenden (das tote WebView2 läge als Fenster über
    /// jedem WPF-Inhalt), Text und Knopf „Erneut versuchen“ zeigen.</summary>
    private void ShowRecoveryFailed() =>
        ShowFailurePanel(HostTexts.CentralRecoveryFailedText, HostTexts.RecoveryRetryButton, download: false);

    /// <summary>Ersatzanzeige mit <paramref name="text"/> und dem Knopf <paramref name="button"/>: „Erneut versuchen“ baut neu
    /// auf, mit <paramref name="download"/> öffnet er die Seite der WebView2-Runtime im Browser.</summary>
    private void ShowFailurePanel(string text, string button, bool download)
    {
        ApplyFallbackColors();   // Kontrastmodus von jetzt
        _failureDownload = download;
        RecoveryFailedLabel.Text = text;
        RecoveryRetryButton.Content = button;
        WebViewContainer.Visibility = Visibility.Collapsed;
        RecoveryFailedPanel.Visibility = Visibility.Visible;
    }

    private void HideRecoveryFailed()
    {
        RecoveryFailedPanel.Visibility = Visibility.Collapsed;
        WebViewContainer.Visibility = Visibility.Visible;
    }

    // ── Farben ────────────────────────────────────────────────────────

    /// <summary>Fenster und WebView2 vor dem Handschlag in --wb-bg (CentralPalette), nicht #0C0C0C bzw. Weiß wie das
    /// Hauptfenster.</summary>
    private protected override WindowBackdrop Backdrop => WindowBackdrop.Central;

    /// <summary>Nach jedem Setzen des Themas (Rahmen): Farben der Ersatzanzeige zum Farbschema.</summary>
    private protected override void AfterThemeApplied(bool dark)
    {
        _fallbackDark = dark;
        ApplyFallbackColors();
    }

    /// <summary>Pinsel der Ersatzanzeige (Schlüssel im XAML): aus CentralPalette je Farbschema; im hohen Kontrast von Windows
    /// die Systemfarben. Aufgerufen
    /// nach jedem Thema und vor jedem Zeigen der Ersatzanzeige (ein Wechsel des Kontrastmodus zählt dann beim nächsten Mal).
    /// Nur UI-Thread; wirft nicht (die Werte der Palette sind geprüft, CentralPaletteTests).</summary>
    private void ApplyFallbackColors()
    {
        if (SystemParameters.HighContrast)
        {
            SetBrushes(SystemColors.WindowBrush, SystemColors.WindowBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush,
                       SystemColors.WindowTextBrush, SystemColors.ControlBrush, SystemColors.ControlBrush, SystemColors.ControlTextBrush,
                       SystemColors.ControlTextBrush, SystemColors.WindowTextBrush);
            return;
        }
        var p = CentralPalette.For(_fallbackDark);
        SetBrushes(Frozen(p.Bg), Frozen(p.Panel), Frozen(p.PanelLine), Frozen(p.Text), Frozen(p.Text2), Frozen(p.Accent),
                   Frozen(p.AccentHover), Frozen(p.Accent), Frozen(p.OnAccent), Frozen(p.Focus));
    }

    private void SetBrushes(Brush bg, Brush panel, Brush panelLine, Brush text, Brush text2, Brush accent, Brush accentHover,
                            Brush accentLine, Brush onAccent, Brush focus)
    {
        Resources["CentralBg"] = bg;
        Resources["CentralPanel"] = panel;
        Resources["CentralPanelLine"] = panelLine;
        Resources["CentralText"] = text;
        Resources["CentralText2"] = text2;
        Resources["CentralAccent"] = accent;
        Resources["CentralAccentHover"] = accentHover;
        Resources["CentralAccentLine"] = accentLine;
        Resources["CentralOnAccent"] = onAccent;
        Resources["CentralFocus"] = focus;
    }

    private static SolidColorBrush Frozen(string hex)
    {
        var brush = new SolidColorBrush(WindowBackdrop.ColorOf(hex));
        brush.Freeze();
        return brush;
    }

    // ── Mindestgröße im Arbeitsbereich ──────────────────────────────────────

    private const int WmSettingChange = 0x001A;
    private const int WmWindowPosChanged = 0x0047;
    private const int WmDisplayChange = 0x007E;
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const int WmDpiChanged = 0x02E0;

    private protected override void OnWindowMessage(int msg, nint lParam)
    {
        switch (msg)
        {
            case WmEnterSizeMove:
                _inSizeMove = true;
                break;
            case WmExitSizeMove:
                _inSizeMove = false;
                ScheduleMinSize();
                ScheduleFollow(WindowFollowDelay);   // Cockpits folgen nach dem Loslassen (CentralWindow.Frame.cs)
                break;
            case WmWindowPosChanged when !_inSizeMove:
                ScheduleMinSize();
                // folgen nur, wenn Lage oder Größe sich änderten – ein Aktivieren ändert nur
                // die Z-Reihenfolge (SWP_NOMOVE | SWP_NOSIZE) und legte sonst jedes Mal nach.
                if (WindowPosition.WindowPosFlags(lParam) is not { } flags || CentralFrameBook.MovesOrSizes(flags))
                    ScheduleFollow(WindowFollowDelay);   // Maximieren, Wiederherstellen, Andocken, Win+Umschalt+Pfeil
                break;
            case WmDpiChanged:
            case WmDisplayChange:
            case WmSettingChange:
                ScheduleMinSize();
                ScheduleFollow(WindowFollowDelay);   // DPI, Auflösung, Arbeitsbereich
                break;
        }
    }

    private void ScheduleMinSize()
    {
        if (_minSizePending || IsClosed) return;
        _minSizePending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Guarded("Mindestgröße", () =>   // de: Protokoll
        {
            _minSizePending = false;
            if (IsClosed || Hwnd == 0) return;
            if ((WindowPosition.FrameBounds(Hwnd) ?? ScreenList.WindowRect(Hwnd)) is { } rect)
                ApplyMinSize(rect);
        })));
    }

    /// <summary>MinWidth und MinHeight nach CentralWindowPlacement.MinSizeFor für das Rechteck <paramref name="rect"/> (Pixel):
    /// 1024 × 640, höchstens der Arbeitsbereich in DIP des Bildschirms, auf dem das Fenster liegt. Nur bei Änderung gesetzt
    /// (eine größere Mindestgröße kann WPF das Fenster vergrößern lassen; sie passt dann in denselben Arbeitsbereich).</summary>
    private void ApplyMinSize(PixelRect rect)
    {
        var (width, height) = CentralWindowPlacement.MinSizeFor(rect, ScreenList.Query());
        if (MinWidth != width) MinWidth = width;
        if (MinHeight != height) MinHeight = height;
    }

    /// <summary>
    /// Fehler, nach dem der Rahmen das Fenster schlösse: Die Zentrale endete sonst still,
    /// weil ihr Fenster der Prozess ist. Stattdessen Abbau nur des eigenen WebView2 und
    /// eine Ersatzanzeige mit Abhilfe: ohne WebView2-Runtime der Satz und Knopf des Hauptfensters
    /// (<see cref="HostTexts.WebView2MissingText"/>, Herunterladen im Browser), sonst
    /// <see cref="HostTexts.CentralDisplayFailedText"/> mit „Erneut versuchen“ (Neuaufbau ohne Zählung). Gilt für jeden Weg
    /// über FailAndClose (Einrichten beim Laden, Neuaufbau, Laden der Seite, Ereignis des WebView2, Nach-vorn-Holen). Schließt
    /// die Zentrale gerade, schließt der Rahmen wie bisher. Wirft nie.
    /// </summary>
    private protected override bool KeepOpenAfterFailure(string what, Exception ex)
    {
        if (IsClosed || _closing) return false;
        var missing = ex is WebView2RuntimeNotFoundException;
        Log.Warn($"{LogPrefix}Ersatzanzeige nach einem Fehler ({what}; {(missing ? "WebView2-Runtime fehlt" : ex.GetType().Name)}).");
        // Abbau und Ersatzanzeige über den Dispatcher: Der Fehler kann aus einem Ereignis des WebView2 kommen, das hier nicht
        // abgebaut werden darf (wie FailAndClose, „nie im Ereignis selbst“). Nur das eigene WebView2: Die
        // gemeinsame Umgebung ist gesund und bleibt; sie baut erst „Erneut versuchen“ (RebuildDisplayAsync über ReleaseDisplay)
        // bzw. ein echter Absturz des Browserprozesses ab.
        Dispatcher.BeginInvoke(new Action(() => Guarded("Ersatzanzeige nach einem Fehler", () =>   // de: Protokoll
        {
            if (IsClosed || _closing) return;
            ReleaseWebView();
            ClearSelection();   // ohne Seite liest nichts nach
            if (missing)
                ShowFailurePanel(HostTexts.WebView2MissingText, HostTexts.WebView2DownloadButton, download: true);
            else
                ShowFailurePanel(HostTexts.CentralDisplayFailedText, HostTexts.RecoveryRetryButton, download: false);
        })));
        return true;
    }

    /// <summary>Knopf der Ersatzanzeige: „Erneut versuchen“ = derselbe Neuaufbau ohne <see cref="BrowserRecovery.TryBegin"/>
    /// (läuft schon einer, nichts); „WebView2-Runtime herunterladen“ = die Seite im Browser nach dem Loslassen der
    /// Eingabetaste (UrlPolicy). Wirft nie.</summary>
    private void OnRecoveryRetryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_rebuilding || IsClosed || _closing) return;
            if (_failureDownload)
            {
                Log.Info($"{LogPrefix}Seite der WebView2-Runtime im Browser öffnen.");
                // Startet im Hintergrund erst nach dem Loslassen der Eingabetaste (ShellActions, HeldKeys).
                ShellActions.OpenInBrowser(UrlPolicy.Classify(HostTexts.WebView2DownloadUrl), Log);
                return;
            }
            Log.Info($"{LogPrefix}Anzeige: neuer Versuch über den Knopf „Erneut versuchen“.");
            _ = RebuildDisplayAsync("Knopf „Erneut versuchen“", waitForEnter: true);   // de: Protokoll
        }
        catch (Exception ex)
        {
            LogFailure("Knopf „Erneut versuchen“", ex);   // de: Protokoll
        }
    }

    /// <summary>Startzeit dieses Prozesses in UTC (Name der Statusdatei, Lebendigkeit ± 1 s); Rückfall: jetzt.</summary>
    private static DateTimeOffset ProcessStartUtc()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return DateTimeOffset.UtcNow;
        }
    }
}
