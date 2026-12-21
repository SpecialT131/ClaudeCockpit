// MainWindow.xaml.cs – Hauptfenster: verbindet WebView2 (WebViewHost), Bridge (WebViewBridgeSink, MessageRouter),
//                      Sitzungssteuerung (TerminalSessionController über PtyLauncher) und die Plattformteile
// Stand: 2026-12-21
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.StartPage;
using ClaudeCockpit.Core.Terminal;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Windowing;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App;

public partial class MainWindow : Window, IRouterWindow
{
    private const string MainTerm = "main";
    private const string WebView2DownloadUrl = HostTexts.WebView2DownloadUrl;

    /// <summary>So lange hat Claude beim Schließen Zeit.</summary>
    private static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(3);

    private enum CloseState
    {
        Open,
        Closing, // Claude bekommt seine 3 s, das Fenster ist ausgeblendet
        Done,    // das nächste Closing läuft durch
    }

    private readonly StartupState _startup;
    private readonly FileLog _log;
    // Steuerelement und Host sind austauschbar: Code
    // erreicht das WebView2 nur über diese Felder, nie über einen Namen aus dem XAML. Nur UI-Thread.
    private WebView2 _webView;
    private WebViewHost _host;
    private readonly ConfigWatcher _watcher;
    private readonly EditorDiscovery _discovery; // Editoren auf dem Rechner, einmal je Prozess
    private readonly FileActions _files;         // Datei öffnen, Explorer, „Öffnen mit …“; teilen alle Fenster
    private readonly ArchiveService _archive;
    private readonly HashSet<string> _archiveBannersShown = new(StringComparer.Ordinal);   // je Sitzung einmal (Kopf)
    private readonly Lock _archiveBannerGate = new();
    private string? _archiveLiveSession;          // Sitzung des Trackers, gesetzt im Agenten-Takt (UI-Thread)
    private readonly ConfigSaveQueue _voiceButtonModeSaves;   // Modus des Diktat-Knopfs speichern
    private readonly ConfigSaveQueue _termSchemeSaves;       // Menü ⚙ „Farben des Terminals“ speichern
    private readonly ConfigSaveQueue _focusViewSaves;        // Menü ⚙ „Fokus-Ansicht“ speichern
    private readonly ConfigSaveQueue _focusViewHintSaves;    // „Nicht mehr fragen“ am Hinweis der Fokus-Ansicht speichern
    private readonly ConfigSaveQueue _statsMcpSaves;  // Menü ⚙ „Statistik für Claude freigeben (MCP)“ speichern
    private readonly ConfigSaveQueue _tasksMcpSaves;  // Menü ⚙ „Aufgaben für Claude freigeben (MCP)“ speichern
    private readonly ConfigSaveQueue _themeSaves; // Farbwahl aus „⚙“ speichern: im Hintergrund, die neueste gewinnt
    private readonly DispatcherTimer _layoutTimer; // Layout des Fokus-Threads abfragen, solange das Fenster aktiv ist
    private readonly DispatcherTimer _trackerTimer; // Agenten-Takt: Poll und Senden, nur mit aktiven Cockpit-Hooks

    // Stand der Konfiguration für Handschlag und Thema (ersetzt bei Änderung von config.json).
    private CockpitConfig _config;
    private IReadOnlyList<string> _configWarnings;

    private nint _hwnd;
    private HwndSource? _hwndSource; // für RemoveHook in OnClosed
    private WebViewBridgeSink? _sink;
    private TerminalSessionController? _controller;
    private MessageRouter? _router;
    private TrackerPublisher? _publisher; // nur mit StartupState.Hooks
    private GitService? _git;             // Git-Anzeige; ab OnLoaded, auch ohne Hooks
    private PreviewService? _preview;     // Vorschau-Reiter; ab OnLoaded, auch ohne Hooks (dann nur der Arbeitsordner)
    private UsageReportService? _usageReports;   // Reiter „Nutzung“; ab OnLoaded, nur mit HookSession
    private ArtifactBackfillService? _artifactBackfill;   // Artefakte nach Fortsetzen nachlesen; nur mit HookSession
    private ArtifactCatalogService? _artifactCatalog;     // Artefakt-Verzeichnis, „Ganzes Projekt“; nur mit HookSession
    private readonly ConfigSaveQueue _artifactsProjectSaves;   // Sortierung und Auf-/Zugeklappt von „Ganzes Projekt“ speichern
    private readonly AutoTaskRunner? _taskRunner;   // Ausführer der automatischen Aufgaben; null ohne Orte
    private readonly SemaphoreSlim _taskNoticeGate = new(1, 1);   // Hinweise der Läufe nacheinander
    private readonly TasksWindowService? _tasksService;   // Fenster „Aufgaben“ und Punkt am Knopf; null ohne Orte
    private FolderSearch? _search;        // Ordnersuche; ab OnLoaded, auch ohne Hooks
    private WindowState _restoreState = WindowState.Normal; // Zustand vor dem Minimieren (ShowInMain)
    private AgentWindow? _agentWindow;    // höchstens eines je Cockpit
    private bool _agentWindowShown;       // seine Seite hat sich gemeldet (onReady): agent-window { open: true }
    private ArchiveWindow? _archiveWindow;            // höchstens eines je Cockpit
    private bool _archiveWindowShown;                 // seine Seite hat sich gemeldet: archive-window { open: true }
    private WindowPlacement? _sessionArchivePlacement;
    private bool _agentWindowPending;     // ein Öffnen wartet auf das Loslassen der Eingabetaste
    private (string? RunKey, string? AgentId, string? Frame) _agentWindowTarget; // Ziel der wartenden Öffnung (das neueste gewinnt)
    // Öffnen von Hand nach der Regelkette: nur UI-Thread.
    private WindowPlacement? _sessionAgentPlacement; // eigene Lage dieser Sitzung: nur im Prozess, null = keine
    private bool _manualOpening;          // Öffnen von Hand wartet auf die Registry
    private (string? RunKey, string? AgentId, bool ByToast, string? Frame) _manualTarget; // Ziel des wartenden Öffnens von Hand (das neueste gewinnt)
    private string? _terminalTitle;       // letzter OSC-Titel des Hauptterminals
    private readonly MainStatusTracker _mainStatus = new(); // Zustand der Hauptsitzung nach OSC 7501; UI-Thread
    private int _claudeStarts;            // erfolgreiche Starts von Claude (UI-Thread schreibt, Pty-Thread liest beim Ende)
    private bool _programStatusLogged;    // erste gültige Meldung nach OSC 7501 dieses Starts protokolliert
    private int _programStatusDiscarded;  // verworfene Meldungen nach OSC 7501 dieses Starts (nur die Zahl ins Protokoll)

    // Ereignisse der Sitzung, Verlauf und Benachrichtigungen:
    // nur UI-Thread, nur im Agenten-Takt direkt nach TrackerPublisher.Tick.
    private readonly SessionEventDetector _events = new();     // genau ein Next je publisher.Tick (sonst doppelte MainDone)
    private readonly SessionEventLog _history = new();         // Verlauf der Sitzung; an jedes Agentenfenster (Ansicht „Verlauf“)
    private readonly NotificationPolicy _notifications = new(); // Toasts, Blinken, Hinweise aus den Ereignissen
    private readonly ToastService _toasts;                      // Windows-Benachrichtigungen, eine je Hauptfenster
    private readonly string _folderName;                        // HostTexts.FolderName(Arbeitsordner): Toasts und Fenstertitel
    /// <summary>Zählung des letzten Takts: <c>Active</c> für Zustand und Abzeichen, alles für die Automatik. Null bis zum ersten
    /// Takt mit geladener Seite.</summary>
    private AutomationCounts? _counts;

    // Zustand der Hauptsitzung, Taskleiste und Titel: nur UI-Thread, nur in RefreshMainStatus geschrieben.
    private static readonly AttentionSnapshot NoAttention = new(0, []);   // ohne Publisher (keine Hooks)
    private readonly TaskbarState _taskbar;   // eine für beide Fenster; Protokoll nur für das Hauptfenster
    private MainStatus? _lastStatus;          // zuletzt berechnet: „✻ “ im Titel auch bei SetTerminalTitle und Handschlag
    private MainState? _loggedState;          // zuletzt protokollierter Zustand

    // Automatik des Agentenfensters: Felder nur
    // auf dem UI-Thread; die Registry (agent-windows.json, Mutex bis 2 s) nur auf dem Thread-Pool.
    private static readonly TimeSpan RegistryMutexWait = TimeSpan.FromSeconds(2);
    private readonly AgentWindowPolicy _windowPolicy;   // zu / auto offen / von Hand offen / gesperrt
    private readonly DateTimeOffset _processStarted;    // Startzeit des Prozesses (UTC) für den eigenen Registry-Eintrag
    private Task _registryQueue = Task.CompletedTask;   // Registry-Aufrufe nacheinander (nur der UI-Thread hängt an)
    private bool _registryStopped;                      // Remove ist angestoßen (Beenden): kein Update mehr
    private PixelRect? _mainScreen;                     // zuletzt bekannter Bildschirm des Hauptfensters (Bounds)
    private PixelRect? _autoScreen;                     // freier Bildschirm des eigenen Auto-Fensters (Spalten, 4.7)
    private bool _autoOpening;                          // automatisches Öffnen wartet auf die Registry
    private string? _autoOpenTarget;                    // Ziel (Lauf) des wartenden Öffnens; ein weiteres open ersetzt es
    private string? _autoOpenReason;                    // Grund des wartenden Öffnens (workflow, threshold)
    private int _autoOpenVersion;                       // AgentWindowPolicy.Version beim jüngsten open
    private AgentWindow? _agentWindowClosingSelf;       // vor eigenem Close() (Automatik, Beenden): nicht „von Hand“

    // „Neben dem Cockpit“ und Spalten: nur UI-Thread.
    private const long ColumnIntervalMs = 2000;         // Spalten auf dem freien Bildschirm nachrücken
    private BesideArrangement? _beside;                 // Hauptfenster schmaler gesetzt, solange _besideWindow offen ist
    private AgentWindow? _besideWindow;                 // das Agentenfenster, das „neben“ kam
    private BesideArrangement? _maximizeLater;          // zurückgesetzt, „maximiert“ wartet auf das nächste Activated
    private bool _mainSizeMove;                         // Hauptfenster in der modalen Schleife
    private long _lastColumnCheck;                      // Environment.TickCount64 der letzten Spaltenprüfung
    private bool _columnsQueued;                        // Registry-Abfrage für die Spalten unterwegs
    private (int Index, int Count)? _autoColumn;        // zuletzt gesetzte Spalte (Protokoll nur bei Änderung)

    // Neuaufbau nach einem Absturz des Browserprozesses: nur UI-Thread.
    private readonly BrowserRecovery _browserRecovery = new(); // höchstens 3 Neuaufbauten in 5 min
    private bool _devToolsAtSetup;      // devTools beim ersten Einrichten: Router und jedes neue WebView2 nutzen denselben Wert
    private bool _rebuilding;           // ein Neuaufbau läuft (ab dem Knopf schon während des Wartens auf die Eingabetaste)
    private bool _rebuildPending;       // Absturz gemeldet, während Einrichten oder Neuaufbau liefen: danach nachholen
    private bool _rebuiltBannerPending; // HostTexts.RebuiltBanner im nächsten Handschlag der Hauptseite
    private bool _recoveryFailed;       // die Ersatzanzeige steht (kein lebendes WebView2)

    /// <summary>
    /// Claude läuft: vom erfolgreichen Start (PtyLauncher, onStarted) bis zum Ende des zuletzt gestarteten Prozesses bzw.
    /// bis „Neu starten“; nur UI-Thread. Für den Zustand der Hauptsitzung; Meldungen nach OSC 7501 zählen nur, solange es
    /// gilt.
    /// </summary>
    internal bool ClaudeRunning { get; private set; }

    private readonly FailureLogGate _trackerFailures = new(); // Agenten-Takt und Handschlag: die ersten drei, dann jeder hundertste
    private readonly AgentTickMeter _tickMeter = new(UiActivity.Set);   // Phasen des Agenten-Takts (Hänger-Diagnose, 2026-12-01)
    private readonly SlowTickGate _slowTicks = new();                   // Zeile „Agenten-Takt dauerte …“: über 100 ms, höchstens eine je Minute, ab 1000 ms jede
    private CloseState _closeState;
    private bool _closed; // Fenster geschlossen

    internal MainWindow(StartupState startup, FileLog log)
    {
        _startup = startup;
        _log = log;
        _config = startup.Config;
        _configWarnings = startup.ConfigWarnings;
        InitializeComponent();
        RecoveryFailedLabel.Text = HostTexts.RecoveryFailedText;
        RecoveryRetryButton.Content = HostTexts.RecoveryRetryButton;
        InstallWebView();   // WebView2 mit Thema (Hintergrund vor der Seite) und Host

        _watcher = new ConfigWatcher(StartupState.ConfigPath, Dispatcher, log);
        _watcher.Changed += OnConfigChanged;
        _watcher.Start();
        _discovery = new EditorDiscovery(log);
        _files = new FileActions(() => _config, StartupState.ConfigPath, _discovery, log);
        _archive = CreateArchiveService(startup, log);
        _themeSaves = new ConfigSaveQueue(SaveTheme, OnThemeSaved);
        _artifactsInAppSaves = new ConfigSaveQueue(SaveArtifactsInApp, OnArtifactsInAppSaved);   // Menü ⚙
        _voiceButtonModeSaves = new ConfigSaveQueue(SaveVoiceButtonMode, OnVoiceButtonModeSaved);   // Diktat-Knopf
        InitSessionSwitch();   // Wechsel-Automatik: Automat, Worker, Speicherschlange
        _termSchemeSaves = new ConfigSaveQueue(SaveTermScheme, OnTermSchemeSaved);               // Menü ⚙
        _focusViewSaves = new ConfigSaveQueue(SaveFocusView, OnFocusViewSaved);
        _focusViewHintSaves = new ConfigSaveQueue(SaveFocusViewHint, OnFocusViewHintSaved);
        _statsMcpSaves = new ConfigSaveQueue(SaveStatsMcp, OnStatsMcpSaved);
        _tasksMcpSaves = new ConfigSaveQueue(SaveTasksMcp, OnTasksMcpSaved);                     // Menü ⚙
        _artifactsProjectSaves = new ConfigSaveQueue(SaveArtifactsProjectPrefs, OnArtifactsProjectPrefsSaved);   // „Ganzes Projekt“
        // Ohne WinRT und ohne Registrierung bis zur ersten Abfrage von Available im Takt.
        _toasts = new ToastService(log, Dispatcher, Environment.ProcessId, _config.NotificationsWindows);
        _toasts.Activated += OnToastActivated;
        _folderName = HostTexts.FolderName(startup.WorkingDirectory);
        UpdateTitle();   // Projektname gleich ab dem Start, nicht erst mit dem ersten Titel von Claude (2026-11-14)
        _taskbar = new TaskbarState(log);
        _windowPolicy = new AgentWindowPolicy(AutomationSettings.From(_config));
        _processStarted = ProcessStartUtc();

        _layoutTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = KeymapTracker.PollInterval };
        _layoutTimer.Tick += (_, _) => _router?.CheckKeyboardLayout();
        _trackerTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TrackerPublisher.PollInterval };
        _trackerTimer.Tick += OnTrackerTick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Activated += OnActivated;
        Deactivated += OnDeactivated;
        StateChanged += OnStateChanged;
        Closing += OnClosing;
        Closed += OnClosed;
        // Statisches Ereignis: in OnClosed wieder abmelden (hielte sonst das Fenster).
        WebViewHost.BrowserProcessExited += OnBrowserProcessExited;
        // Abmelden oder Herunterfahren: kein Dialog beim Schließen; ab in StopClaudeCli.
        if (Application.Current is { } app)
            app.SessionEnding += OnSessionEnding;
        // Automatische Aufgaben: Ausführer in jedem Hauptfenster (und in der Zentrale); ohne Orte keiner.
        _taskRunner = CreateTaskRunner(startup, log);
        _tasksService = CreateTasksService(startup);   // Fenster „Aufgaben“ und Punkt am Knopf
        RefreshTasksDotNow();                          // Punkt einmal zählen (Thread-Pool); der Handschlag schickt ihn
        InitUpdate();                                  // Dienst und Präsentierer (MainWindow.Update.cs); wirft nie
        // Claude hat ein Werkzeug von cockpit-aufgaben benutzt (Thread-Pool) → sofort neu lesen wie
        // nach Changed des Ausführers (OnTaskRunnerChanged geht selbst über den Dispatcher).
        if (startup.Hooks is { } hooks)
            hooks.TasksToolUsed += OnTaskRunnerChanged;
    }

    /// <summary>Ausführer der automatischen Aufgaben (Kopf, „Automatische Aufgaben“); null, wenn die Orte fehlen
    /// (ungültige Cockpit-Optionen, StartupState.TaskPaths). Startet sofort; der Thread versucht gleich, Ausführer zu
    /// werden.</summary>
    private AutoTaskRunner? CreateTaskRunner(StartupState startup, FileLog log)
    {
        if (startup.TaskPaths is not { } paths) return null;
        var runner = new AutoTaskRunner(paths, () => _config, () => startup.Claude, startup.Options?.TaskClaude, log, TimeProvider.System);
        // Vor Start und mit runner aus der Schließung: Waisen kommen beim Übernehmen, bevor _taskRunner gesetzt ist.
        runner.RunEnded += run => _ = NotifyTaskRunEndedAsync(paths, run);
        // Fenster „Aufgaben“ (Stand, gedrosselt) und Punkt am Knopf; beides über den Dispatcher.
        runner.Changed += OnTaskRunnerChanged;
        runner.RunEnded += _ => OnTaskRunEndedForDot();
        runner.Start();
        return runner;
    }

    /// <summary>
    /// Toast zum Ende eines Laufs: kommt aus
    /// <see cref="AutoTaskRunner.RunEnded"/> auf dem Thread-Pool – das kommt nur, solange dieses Cockpit Ausführer war;
    /// <c>IsRunner</c> wird nicht nachgeprüft. Hintereinander (<see cref="_taskNoticeGate"/>): nur mit
    /// <c>notifications.tasks</c> und <c>notifications.windows</c>; liest tasks.json und bei „Kontingent
    /// erschöpft“ notices.json hier, entscheidet mit <see cref="AutoTaskNotices.ShouldToast"/>, zeigt über
    /// <see cref="ShowTaskToast"/> auf dem UI-Thread und schreibt nach einem gezeigten Kontingent-Toast den Tag. Wirft nie;
    /// Protokoll nur mit Kennungen und Typnamen (nie Name, Auftrag oder Ergebnis).
    /// </summary>
    private async Task NotifyTaskRunEndedAsync(AutoTaskPaths paths, AutoTaskRunRecord run)
    {
        try
        {
            await _taskNoticeGate.WaitAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"Aufgaben: Hinweis zum Lauf {run.TaskId}/{run.RunId} nicht gezeigt ({ex.GetType().Name}).");
            return;
        }
        try
        {
            var config = _config;
            if (!config.NotificationsTasks || !config.NotificationsWindows) return;
            var task = AutoTaskStore.Read(paths.TasksFile).Tasks.FirstOrDefault(t => t.Id == run.TaskId);
            var today = DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime);
            var quota = run.State == AutoTaskRunState.QuotaExhausted;
            var lastQuota = quota ? AutoTaskNotices.ReadLastQuotaToast(paths.NoticesFile) : null;
            if (!AutoTaskNotices.ShouldToast(run, task, today, lastQuota)) return;

            var target = ToastTarget.TaskRun(run.TaskId, run.RunId);
            if (!target.IsValid)
            {
                _log.Warn("Aufgaben: Hinweis zu einem Lauf mit ungültiger Kennung verworfen.");
                return;
            }
            var (title, body) = AutoTaskNotices.Texts(run, task);
            var content = new ToastContent(ToastTags.For(ToastTags.TaskPrefix, target.Key), title, body.Length == 0 ? null : body,
                                           ToastLaunch.Build(Environment.ProcessId, target));
            var shown = await Dispatcher.InvokeAsync(() => ShowTaskToast(content)).Task.ConfigureAwait(false);
            if (!shown || !quota) return;
            try
            {
                AutoTaskNotices.WriteLastQuotaToast(paths.NoticesFile, today);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or NotSupportedException
                                           or ArgumentException or System.Security.SecurityException)
            {
                _log.Warn($"Aufgaben: Tag des Kontingent-Hinweises nicht gespeichert ({ex.GetType().Name}).");
            }
        }
        catch (OperationCanceledException)
        {
            // Dispatcher beendet (das Cockpit schließt): kein Toast mehr
        }
        catch (Exception ex)
        {
            _log.Warn($"Aufgaben: Hinweis zum Lauf {run.TaskId}/{run.RunId} nicht gezeigt ({ex.GetType().Name}).");
        }
        finally
        {
            _taskNoticeGate.Release();
        }
    }

    /// <summary>Zeigt den Toast eines Laufs (UI-Thread): nicht beim Schließen, nur mit <c>notifications.tasks</c> und
    /// <c>notifications.windows</c> (aktueller Stand), nicht im Vordergrund bei <c>notifications.onlyWhenUnfocused</c>
    /// und
    /// nur, wenn Windows Toasts zeigt; ohne Toasts kein Hinweis im Cockpit.
    /// true = gezeigt. Wirft nie (<see cref="ToastService.Show"/> wirft nie).</summary>
    private bool ShowTaskToast(ToastContent content)
    {
        if (_closeState != CloseState.Open || _closed) return false;
        var config = _config;
        if (!config.NotificationsTasks || !config.NotificationsWindows) return false;
        var foreground = IsActive || (_agentWindow?.IsActive ?? false) || (_tasksWindow?.IsActive ?? false);
        if (foreground && config.NotificationsOnlyWhenUnfocused) return false;
        if (!_toasts.Available) return false;
        _toasts.Show(content);
        return true;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        StartCockpitStatus();   // Zentrale: Nachricht registrieren, Statusdatei; vor dem Hook
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
        ApplyTheme(); // Titelleiste vor dem ersten Anzeigen
        // Mit --cockpit-frame ersetzt das Rechteck des Rahmens die Lage aus window.json
        // (MainWindow.Frame.cs); ein ungültiges Rechteck gilt wie ohne Option.
        // --cockpit-window (Lage vor dem Update, nur auf einem Bildschirm) ersetzt window.json (MainWindow.Update.cs).
        if (!BeginFrameAtStart() && !ApplyWindowOptionAtStart() && WindowPlacementStore.Restore(_hwnd, WindowPlacementStore.DefaultPath, _log))
            WindowState = WindowState.Maximized; // WPF auf denselben Stand bringen
        // Eigenen Eintrag in agent-windows.json melden (Bildschirm des Hauptfensters; Thread-Pool, ohne Warten), damit
        // andere Cockpits ihr Agentenfenster nicht über dieses legen.
        QueueRegistryUpdate(null);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Einmal festhalten: WebView2 und Router bekommen dieselbe Konfiguration, auch wenn sich config.json während
        // des Einrichtens ändert.
        var setupConfig = _config;
        _devToolsAtSetup = setupConfig.DevTools;
        try
        {
            await _host.InitializeAsync(setupConfig);
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            _log.Error("WebView2-Runtime nicht gefunden.", ex);
            _webView.Visibility = Visibility.Collapsed;
            RuntimeMissingLabel.Text = HostTexts.WebView2MissingText;
            RuntimeDownloadButton.Content = HostTexts.WebView2DownloadButton;
            RuntimeMissingPanel.Visibility = Visibility.Visible;
            return;
        }
        catch (Exception ex) when (_closed)
        {
            _log.Warn($"Einrichten des WebView2 nach dem Schließen abgebrochen ({ex.GetType().Name}).");
            return;
        }
        if (_closed) return;
        _discovery.Start(); // im Hintergrund; „Öffnen mit …“ wartet sonst beim ersten Klick

        var sink = new WebViewBridgeSink(Dispatcher, _log);   // eine Senke für immer, das WebView2 austauschbar
        sink.Attach(_host.Core);
        _sink = sink;
        if (_startup.Hooks is { } hooks)
        {
            _publisher = new TrackerPublisher(hooks.Tracker, hooks.HooksActive, () => TimeSpan.FromMilliseconds(Environment.TickCount64));
            _publisher.ArtifactsInApp = _config.ArtifactsInApp;   // Hinweisleiste „Neues Artefakt“
            _publisher.OfferKeepCron = _tasksService is not null;   // „Als Aufgabe behalten“ nur mit Orten der Aufgaben
        }
        if (_startup is { Plan: { } plan, ConPty: { } conPty })
        {
            Action<int>? processStarted = _startup is { Claude.ViaCmd: false, Hooks: { } started } ? started.ProcessStarted : null;   // über cmd.exe wäre es dessen Nummer: dann die Kette
            var hooksOfStart = _startup.Hooks;   // Wurzel der Absenderprobe bei jedem Start, auch über cmd.exe
            var claudeIsChild = _startup.Claude is { ViaCmd: false };   // über cmd.exe wäre es dessen Nummer
            var launcher = new PtyLauncher(conPty, _log, OnClaudeExited, processId =>
            {
                OnClaudeStarted(claudeIsChild ? processId : null);
                hooksOfStart?.ClaudeStarted(processId);
                processStarted?.Invoke(processId);
            });
            var controller = new TerminalSessionController(MainTerm, plan, launcher, sink);
            // „Fortsetzen“ mit --cockpit-from-start (heute „Letzte fortsetzen“ der Zentrale) ohne Gespräch → exit mit
            // hint „no-conversation“.
            if (_startup.Options is { FromStart: true } fromStart)
                controller.ExitHint = (runtime, code) =>
                    ContinueHint.IsNoConversation(true, fromStart.ClaudeArgs, runtime, code) ? ContinueHint.NoConversation : null;
            // Vor dem ersten ready abonnieren: Feuert FlushRequested ohne Abonnenten, bleibt der Schalter gesetzt, und
            // die Ausgabe stünde für immer.
            controller.FlushRequested += () => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(controller.Flush));
            controller.EndSent += OnClaudeEndSentForCentral;   // Statusdatei: ended mit endHint
            controller.Launched += OnClaudeLaunched;   // Ordner in die Ordnerliste, Sprungliste
            _controller = controller;
        }
        _ = RefreshJumpListAsync();   // Sprungliste beim Laden
        // Git-Anzeige, Vorschau und Ordnersuche immer.
        Func<string, IReadOnlyList<string>> agentNamesOf = _startup.Hooks is { } tracked ? tracked.Tracker.AgentNamesOfFile : static _ => [];
        _git = new GitService(() => _config, _startup.WorkingDirectory, agentNamesOf, _log);
        _git.Changed += OnGitChanged;
        UpdateGitActive(); // Activated kam schon, bevor es _git gab
        Func<string, bool> isWorkfile = _startup.Hooks is { } withHooks ? withHooks.Tracker.IsWorkfile : static _ => false;
        _preview = new PreviewService(_startup.WorkingDirectory, isWorkfile, _log);
        _search = new FolderSearch(_startup.WorkingDirectory, _git, isWorkfile, _log);
        if (_startup.Hooks is { } usageHooks)
            _usageReports = new UsageReportService(usageHooks.Tracker, usageHooks.UsageFeed, Dispatcher, _log);
        if (_startup.Hooks is { } artifactHooks)
        {
            _artifactBackfill = new ArtifactBackfillService(artifactHooks.Tracker, Dispatcher, _log);
            _artifactCatalog = CreateArtifactCatalogService(artifactHooks);   // startet seinen Thread erst mit dem ersten Auftrag
            ReportArtifactsProjectMinimized();   // ein minimiert gestartetes Fenster liest nicht
        }
        // devTools vom Einrichten: Nur dann sind die Entwicklerwerkzeuge im WebView2 überhaupt eingeschaltet.
        // Wache der Hauptseite: preview-open, -close, -image für abgedockte Reiter verworfen.
        _router = new MessageRouter(_controller, _publisher, _files, _git, _preview, _search, _startup.Hooks?.Tracker, this,
                                    sink, setupConfig.DevTools, _log, _detachedPreviews.Contains, _usageReports,
                                    () => UsageDetached,   // usage-open bei abgedocktem Reiter holt das Fenster
                                    new TerminalLinks(() => _config, _startup.WorkingDirectory, _files, TryShowArtifactLink, _log, isWorkfile));
        SubscribeHost(_host, sink, _router);
        _host.NavigateToStartPage();
        // Stürzte der Browserprozess schon während des Einrichtens ab, jetzt neu aufbauen (Kopf, „Absturz des
        // Browserprozesses“; nie ResetSharedEnvironment während eines laufenden InitializeAsync).
        if (_rebuildPending)
        {
            _rebuildPending = false;
            OnBrowserProcessExited();
        }
    }

    /// <summary>Ereignisse eines (neuen) Hosts: Nachrichten an den Router, neue Seite der Senke beim Beginn jeder
    /// Navigation, Handschlag nach dem Laden. Beim Start und nach jedem Neuaufbau (WebViewHost.Close leert sie).</summary>
    private void SubscribeHost(WebViewHost host, WebViewBridgeSink sink, MessageRouter router)
    {
        host.MessageReceived += router.Route;
        host.PageUnloading += sink.NewPage;
        host.PageUnloading += OnPageUnloadingDuringQuestion;   // offene Frage beim Schließen gilt als „Abbrechen“
        host.PageUnloading += CloseUsageOfMainPage;            // der Reiter „Nutzung“ der alten Seite ist weg
        host.PageUnloading += HideArtifactViewForNewPage;      // Anzeige claude.ai eingeklappt bis zur neuen Fläche (Stufe B)
        host.PageUnloading += HideArtifactsProjectForNewPage;  // „Ganzes Projekt“ der alten Seite nicht mehr zu sehen (Stufe C)
        host.PageLoaded += SendHandshake;
    }

    /// <summary>
    /// Neues WebView2 samt Host: Thema auf das neue
    /// Steuerelement, in den Behälter einhängen, Feld umsetzen, dann das alte (von <see cref="WebViewHost.Close"/> schon
    /// freigegeben) aus dem Behälter nehmen, zuletzt der neue Host. Beim Start aus dem Konstruktor, sonst nur im Neuaufbau.
    /// Nur UI-Thread.
    /// </summary>
    [MemberNotNull(nameof(_webView), nameof(_host))]
    private void InstallWebView()
    {
        var old = _webView;   // null beim ersten Aufruf
        var view = new WebView2();
        WindowTheme.Apply(this, view, _hwnd, _config.Theme, _log, WindowBackdrop.For(_config.TerminalColorScheme));
        WebViewContainer.Children.Insert(0, view);
        _webView = view;
        if (old is not null)
        {
            try
            {
                WebViewContainer.Children.Remove(old);
            }
            catch (Exception ex)
            {
                _log.Warn($"Altes WebView2 nicht aus dem Fenster genommen ({ex.GetType().Name}).");
            }
        }
        _host = new WebViewHost(view, Dispatcher, _log, CockpitOrigin.StartPage);
    }

    /// <summary>
    /// Der Browserprozess der gemeinsamen Umgebung ist abgestürzt (<see cref="WebViewHost.BrowserProcessExited"/>: UI-Thread,
    /// höchstens einmal je Umgebung; Kopf, „Absturz des Browserprozesses“). Schließt das Fenster gerade, nichts; laufen
    /// Einrichten oder Neuaufbau noch, danach. Sonst <see cref="BrowserRecovery.TryBegin"/>: frei → Neuaufbau, abgelehnt →
    /// Abbau und Ersatzanzeige. Wirft nie.
    /// </summary>
    private void OnBrowserProcessExited()
    {
        try
        {
            if (_closed || _closeState != CloseState.Open) return;
            if (_rebuilding || _router is null)
            {
                _rebuildPending = true;
                _log.Info("Absturz des Browserprozesses während des Einrichtens oder Neuaufbaus der Anzeige; Neuaufbau folgt danach.");
                return;
            }
            if (!_browserRecovery.TryBegin(TimeSpan.FromMilliseconds(Environment.TickCount64)))
            {
                _log.Error("Anzeige nicht neu aufgebaut: zu viele Abstürze.");
                ReleaseDisplay();
                ShowRecoveryFailed();
                return;
            }
            _ = RebuildDisplayAsync($"Versuch {_browserRecovery.LastAttempt}/{_browserRecovery.MaxAttempts}", waitForEnter: false);
        }
        catch (Exception ex)
        {
            _log.Error($"Absturz des Browserprozesses nicht behandelt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Abbau der Anzeige (Kopf; Notizen 11A, Punkt 1): Senke lösen, Host des
    /// Hauptfensters schließen (Handler ab, WebView2 frei, IsPageLoaded false), das WebView2 des Agentenfensters
    /// abbauen, dann die Umgebung vergessen. Mehrfach aufrufbar; nur UI-Thread.
    /// </summary>
    private void ReleaseDisplay()
    {
        AbandonBackgroundQuestion("Anzeige abgebaut");   // die Seite mit dem Dialog ist weg: wie „Abbrechen“ // de: Protokoll
        CloseUsageOfMainPage();                          // ebenso ihr Reiter „Nutzung“
        HideArtifactsProjectForNewPage();                // und ihre Gruppe „Ganzes Projekt“
        _sink?.Detach();
        _host.Close();
        CloseArtifactViewForRebuild();   // angedockte Anzeige claude.ai zu
        _agentWindow?.ReleaseWebView();
        _archiveWindow?.ReleaseWebView();   // Archivfenster ebenso
        _tasksWindow?.ReleaseWebView();     // Fenster „Aufgaben“ ebenso
        ForEachPreviewWindow("Abbau der Anzeige", window => window.ReleaseWebView());   // und jedes Vorschaufenster // de: Protokoll
        _usageWindow?.ReleaseWebView();     // und das Nutzungsfenster
        _artifactWindow?.ReleaseWebView();  // und die Kopfseite des Fensters der Anzeige claude.ai
        WebViewHost.ResetSharedEnvironment();
    }

    /// <summary>
    /// Neuaufbau der Anzeige (Kopf, „Absturz des Browserprozesses“): <see cref="ReleaseDisplay"/>, neues WebView2 und neuer
    /// Host (<see cref="InstallWebView"/>), Einrichten mit devTools vom Start, Senke anhängen, Ereignisse abonnieren,
    /// Startseite (der Handschlag bringt session, config, Stand und <see cref="HostTexts.RebuiltBanner"/>; neu zeichnet
    /// Claude über das ready der neuen Seite, siehe Kopf), dann das Agentenfenster im selben Fenster und der Fokus nur bei aktivem
    /// Fenster. Nie zweimal zugleich.
    /// Mit <paramref name="waitForEnter"/> (Knopf „Erneut versuchen“) erst nach dem Loslassen der Eingabetaste. Jede
    /// Ausnahme → Abbau und Ersatzanzeige. Ein Absturz, der währenddessen kam, folgt danach. Wirft nie.
    /// </summary>
    /// <param name="label">Für das Protokoll: „Versuch ‹n›/‹max›“ oder der Knopf.</param>
    private async Task RebuildDisplayAsync(string label, bool waitForEnter)
    {
        if (_rebuilding) return;
        _rebuilding = true;
        try
        {
            if (waitForEnter)
            {
                // Die Eingabetaste löst den Knopf beim Drücken aus; ihre Wiederholungen gingen sonst an das neue WebView2 und
                // über das Terminal an Claude.
                await Task.Run(() => HeldKeys.WaitForEnterRelease("Neuaufbau der Anzeige", _log)); // de: Protokoll
                if (_closed || _closeState != CloseState.Open) return;
            }
            if (_sink is not { } sink || _router is not { } router) return;   // erst nach dem Einrichten (OnLoaded)
            // Ein Absturz, der vor diesem Punkt gemeldet wurde (z. B. während des Wartens auf die Eingabetaste), betrifft die
            // Umgebung, die ReleaseDisplay gleich verwirft – nicht nachholen.
            _rebuildPending = false;
            ReleaseDisplay();
            HideRecoveryFailed();
            InstallWebView();
            var host = _host;
            await host.InitializeAsync(_config with { DevTools = _devToolsAtSetup });
            if (_closed || !ReferenceEquals(host, _host)) return;
            sink.Attach(host.Core);
            SubscribeHost(host, sink, router);
            _rebuiltBannerPending = true;
            host.NavigateToStartPage();
            _log.Info($"Anzeige neu aufgebaut ({label}).");
            if (_agentWindow is { } agentWindow)
                _ = agentWindow.RebuildWebViewAsync();
            if (_archiveWindow is { } archiveWindow)
                _ = archiveWindow.RebuildWebViewAsync();
            if (_tasksWindow is { } tasksWindow)
                _ = tasksWindow.RebuildWebViewAsync();   // wirft nie; sein Handschlag bringt den Stand
            ForEachPreviewWindow("Neuaufbau der Anzeige", window => _ = window.RebuildWebViewAsync());   // wirft nie // de: Protokoll
            if (_usageWindow is { } usageWindow)
                _ = usageWindow.RebuildWebViewAsync();   // wirft nie; der Handschlag gibt dem Dienst die neue Senke
            if (_artifactWindow is { } artifactWindow)
                _ = artifactWindow.RebuildWebViewAsync();   // wirft nie; der Handschlag bringt den Stand der Anzeige (Stufe B)
            // Der Fokus lag im alten WebView2; neu nur bei aktivem Fenster, nie Activate (Global Constraints).
            if (IsActive)
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(FocusAfterActivation));
        }
        catch (Exception ex) when (_closed)
        {
            _log.Warn($"Neuaufbau der Anzeige nach dem Schließen abgebrochen ({ex.GetType().Name}).");
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige nicht neu aufgebaut ({label}): {ex.GetType().Name}\n{ex.StackTrace}");
            try
            {
                ReleaseDisplay();
                ShowRecoveryFailed();
            }
            catch (Exception inner)
            {
                _log.Error($"Ersatzanzeige nicht gezeigt: {inner.GetType().Name}\n{inner.StackTrace}");
            }
        }
        finally
        {
            _rebuilding = false;
            if (_rebuildPending && !_closed)
            {
                _rebuildPending = false;
                _ = Dispatcher.BeginInvoke(new Action(OnBrowserProcessExited));
            }
        }
    }

    /// <summary>Ersatzanzeige (Muster RuntimeMissingPanel): das tote WebView2 ausblenden (es läge als Fenster über jedem
    /// WPF-Inhalt), Text und Knopf zeigen. Das Nutzungsfenster bleibt dann ohne Seite offen: Es liest nicht mehr; „Erneut versuchen“ baut es neu auf, sein Handschlag öffnet das Lesen wieder.</summary>
    private void ShowRecoveryFailed()
    {
        _usageReports?.Close(UsageReportService.WindowPage);
        _recoveryFailed = true;
        _webView.Visibility = Visibility.Collapsed;
        RecoveryFailedPanel.Visibility = Visibility.Visible;
    }

    private void HideRecoveryFailed()
    {
        _recoveryFailed = false;
        RecoveryFailedPanel.Visibility = Visibility.Collapsed;
    }

    /// <summary>Knopf „Erneut versuchen“ der Ersatzanzeige: derselbe Neuaufbau ohne <see cref="BrowserRecovery.TryBegin"/>; läuft schon einer, nichts. Wirft nie.</summary>
    private void OnRecoveryRetryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_rebuilding || _closed || _closeState != CloseState.Open) return;
            _log.Info("Anzeige: neuer Versuch über den Knopf „Erneut versuchen“.");
            _ = RebuildDisplayAsync("Knopf „Erneut versuchen“", waitForEnter: true); // de: Protokoll
        }
        catch (Exception ex)
        {
            _log.Error($"Knopf „Erneut versuchen“ nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Start-Handschlag: neue Seite der Senke (NewPage), alle Vorschau-Reiter zu außer den abgedockten
    /// (PreviewService.CloseAll mit PreviewWindowRegistry.Contains), laufende Ordnersuche abgebrochen (FolderSearch.Start(0,
    /// "")), preview-windows, session, config, Warnungen der Konfiguration, Fehler beim Start, Hinweise der Cockpit-Hooks
    /// (banner „warn“), Stand der Agenten (TrackerPublisher.PageLoaded) und Titel, dann der Agenten-Takt, dann git, dann agent-window mit dem Stand des Agentenfensters; nach einem
    /// Neuladen der Seite (Renderer-Absturz) zuletzt ein schon gesendetes Ende von Claude noch einmal (ReplayEnd), sonst
    /// fehlte die Ende-Anzeige mit „Neu starten“. Läuft in WebViewHost.Guard und darf nicht werfen.
    /// </summary>
    private void SendHandshake()
    {
        if (_sink is not { } sink) return;
        sink.NewPage();
        // Die neue Seite hat keine Reiter; nichts mehr an die alten (Aufgabentabelle 6B). Abgedockte bleiben: Ihr Eintrag
        // gehört dem Vorschaufenster, das offen bleibt.
        _preview?.CloseAll(_detachedPreviews.Contains);
        _search?.Start(0, "", sink); // und keine Suche: die laufende abbrechen, nichts mehr an die alte Seite
        // Vor session: Die Seite übernimmt die abgedockten Kennungen und zählt darüber weiter.
        sink.Send(HostMessages.PreviewWindows(_detachedPreviews.Entries));
        sink.Send(HostMessages.Session(_startup.SessionInfo()));
        SendConfig(sink);
        _update?.SendView();   // Stand der Update-Funktion (nachdem config angekommen ist)
        foreach (var error in _startup.Errors)
            sink.Send(HostMessages.Banner("error", error));
        if (_startup.Hooks is { } hooks)
        {
            foreach (var warning in hooks.Warnings) // nennen Werte des Nutzers: nur anzeigen, nie ins Protokoll
                sink.Send(HostMessages.Banner("warn", warning));
        }
        // Einmal nach einem Neuaufbau.
        if (_rebuiltBannerPending)
        {
            _rebuiltBannerPending = false;
            sink.Send(HostMessages.Banner("info", HostTexts.RebuiltBanner));
        }
        if (_publisher is { } publisher)
        {
            try
            {
                foreach (var json in publisher.PageLoaded())
                    sink.Send(json);
                UpdateTitle();
            }
            catch (Exception ex)
            {
                LogTrackerFailure("Handschlag", ex);
            }
            if (_startup.Hooks is { HooksActive: true } && _closeState == CloseState.Open)
                _trackerTimer.Start();
        }
        // „Ganzes Projekt“ (nach artifacts aus PageLoaded) – die letzte Liste, danach ein neuerer Lesestand.
        if (_artifactCatalog is { } catalog)
            foreach (var artifactsProject in catalog.CurrentMessages)
                sink.Send(artifactsProject);
        if (_git is { } git)
            sink.Send(HostMessages.Git(git.Current));
        sink.Send(HostMessages.AgentWindowState(_agentWindowShown));
        sink.Send(HostMessages.ArchiveWindowState(_archiveWindowShown));
        sink.Send(HostMessages.TasksWindowState(_tasksWindowShown));   // Fenster „Aufgaben“ und Punkt
        sink.Send(HostMessages.TasksDot(_tasksDot, _tasksReview));   // dazu „bitte prüfen“
        sink.Send(HostMessages.FrameState(_frameState, _central.Running));   // Rahmen der Zentrale
        if (UsageWindowRules.MainHandshake(UsageDetached) is { } usageDockedOut)
            sink.Send(usageDockedOut);   // die neu geladene Seite kennt „abgedockt“ sonst nicht
        sink.Send(HostMessages.ArtifactView(_artifactSession.Status));   // ebenso den Stand der Anzeige claude.ai (Stufe B)
        ShowArchiveBanners(_archive.Status);   // was vor dem Laden der Seite anstand (einmal je Sitzung)
        SendArchiveAlert();                    // letzter Grund des Warnsymbols
        OnSessionSwitchPageLoaded();   // Wechsel-Automatik: Popup zu, Zustand an die Seite
        _controller?.ReplayEnd();
    }

    /// <summary>
    /// Agenten-Takt: Poll des Trackers immer; Tick, Ereignisse der Sitzung, Zustand mit Taskleiste und Titel des
    /// Hauptfensters nur bei geladener Seite, danach das
    /// Agentenfenster (auch während die Hauptseite neu lädt). Wirft nie.
    /// </summary>
    private void OnTrackerTick(object? sender, EventArgs e)
    {
        if (_closeState != CloseState.Open || _closed || _publisher is not { } publisher || _startup.Hooks is not { } hooks)
            return;
        using var section = UiActivity.Enter(UiSections.AgentTick);
        var meter = _tickMeter;   // misst nur: je Teil ein Enter (Hänger-Diagnose, 2026-12-01)
        meter.Begin();
        try
        {
            hooks.Tracker.Poll(meter);
            meter.Enter(AgentTickPart.Artifacts);
            MarkShownArtifactSeen(hooks.Tracker);   // kein Punkt am angezeigten Artefakt, vor dem Senden (Stufe B)
            _artifactBackfill?.Tick();   // Nachlesen nach Fortsetzen anstoßen (wirft nie)
            _artifactCatalog?.Tick();    // Live-Bezüge und Projekt an das Artefakt-Verzeichnis
            Volatile.Write(ref _archiveLiveSession, hooks.Tracker.SessionId);   // für das Packen, ohne Sperre im Archiv
            meter.Enter(AgentTickPart.Git);
            _git?.NotifyFilesChanged(hooks.Tracker.FilesVersion); // neue Workfiles → git neu lesen
            if (_host.IsPageLoaded && _sink is { } sink)
            {
                meter.Enter(AgentTickPart.Send);
                foreach (var json in publisher.Tick(IsActive, _config.NotificationsDone))
                    sink.Send(json);
                // Nur hier, direkt nach publisher.Tick: ein Next je Tick, nie im Handschlag. Eigener try.
                meter.Enter(AgentTickPart.Events);
                RunSessionEvents(publisher, hooks, sink);
                meter.Enter(AgentTickPart.State);
                RefreshMainStatus();   // (f): Zustand, Abzeichen, Fortschritt, Titel, Statusdatei
                meter.Enter(AgentTickPart.Automation);
                RunAutomation();       // (g): Automatik des Agentenfensters mit denselben _counts; eigener try
                meter.Enter(AgentTickPart.SessionSwitch);   // eigener Teil im Meter
                RunSessionSwitch();    // (h): Wechsel-Automatik nach RefreshMainStatus
            }
            else
            {
                meter.Enter(AgentTickPart.State);
                UpdateCockpitStatus();   // Statusdatei auch ohne geladene Seite: SessionStart, Statuszeile
                RunSessionSwitch();      // ohne Seite nur: Popup offen endet
            }
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Takt", ex);
        }
        // Übergabe-Routine: nach dem if/else, auch ohne geladene Seite; eigener try in der Methode.
        meter.Enter(AgentTickPart.SessionSwitch);
        RunHandoverRoutine();
        // editor.openOnEdit: eigener try, damit ein Fehler dort weder den Takt noch das Agentenfenster aufhält.
        meter.Enter(AgentTickPart.Editor);
        try
        {
            _files.AutoOpen(hooks.Tracker.TakeAutoOpen());
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Takt (editor.openOnEdit)", ex);
        }
        // Das Agentenfenster nach dem Hauptfenster; es fängt seine Fehler selbst (ein Fehler schließt es höchstens über
        // den Dispatcher, nie im Takt).
        meter.Enter(AgentTickPart.Windows);
        _agentWindow?.OnTrackerTick();
        // Dann die Vorschaufenster.
        ForEachPreviewWindow("Takt", window => window.Tick());
        // Dann das Nutzungsfenster.
        _usageWindow?.Tick();
        var elapsed = meter.End();
        if (_slowTicks.ShouldLog(elapsed, Environment.TickCount64))
            _log.Info(meter.Describe());   // „Agenten-Takt dauerte ‹n› ms (…).“, nur feste Wörter und Zahlen
    }

    /// <summary>
    /// Ereignisse der Sitzung nach einem <see cref="TrackerPublisher.Tick"/>: Stand aus dem Publisher, Zählung, genau ein
    /// <see cref="SessionEventDetector.Next"/> mit <see cref="TrackerPublisher.LastNotices"/>, Verlauf,
    /// <see cref="NotificationPolicy.Plan"/> in jedem Takt (auch ohne Ereignisse) und dessen Ausführung. Eigener try: Ein
    /// Fehler hier hält weder Titel noch editor.openOnEdit noch das Agentenfenster auf. Wirft nie.
    /// </summary>
    private void RunSessionEvents(TrackerPublisher publisher, HookSession hooks, WebViewBridgeSink sink)
    {
        try
        {
            if (publisher.LastSnapshot is not { } snapshot) return;   // erst nach Handschlag oder Tick (kommt hier nicht vor)
            var attention = publisher.LastAttention;
            _counts = AgentWindowAutomation.Count(snapshot, publisher.LastTeams?.Teams ?? []);
            var events = _events.Next(snapshot, attention, publisher.LastNotices);
            _history.Add(events);
            ExecuteNotifications(_notifications.Plan(events, attention, NotificationContextNow(hooks)), sink);
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Takt (Benachrichtigungen)", ex);
        }
    }

    /// <summary>Stand des Cockpits für die <see cref="NotificationPolicy"/> (Takt und <c>WindowReady</c>).</summary>
    private NotificationContext NotificationContextNow(HookSession hooks) => new(
        // Ein aktives Vorschaufenster zählt hier bewusst nicht: Wer dort liest, sieht das Terminal nicht.
        Foreground: IsActive || (_agentWindow?.IsActive ?? false),
        ToastsAvailable: _toasts.Available,                     // höchstens alle 10 s neu gelesen
        Folder: _folderName,
        Pid: Environment.ProcessId,
        Config: _config,                                        // notifications.* wirken sofort
        MainWorking: hooks.Tracker.MainWorking && ClaudeRunning); // nach dem Ende bleibt MainWorking stehen

    /// <summary>Plan der <see cref="NotificationPolicy"/> ausführen, in dieser Reihenfolge: Toasts entfernen, Toasts zeigen,
    /// Blinken, Hinweise an die Hauptseite. Nichts davon aktiviert ein Fenster (Global Constraints).</summary>
    private void ExecuteNotifications(NotificationPlan plan, WebViewBridgeSink sink)
    {
        if (plan.IsEmpty) return;
        foreach (var tag in plan.RemoveTags)
            _toasts.Remove(tag);
        foreach (var toast in plan.Show)
            _toasts.Show(toast);
        if (plan.Flash is { } flash && _hwnd != 0)
        {
            if (flash)
                TaskbarFlash.Flash(_hwnd);
            else
                TaskbarFlash.Stop(_hwnd);
            _log.Info(flash ? "Taskleiste: Blinken (Benachrichtigung)." : "Taskleiste: Blinken beendet.");
        }
        foreach (var (level, text) in plan.Banners)
            sink.Send(HostMessages.Banner(level, text));
    }

    /// <summary>Fehler im Agenten-Takt bzw. Handschlag: nur Typ und Aufrufliste (Inhalte aus Claudes Daten bleiben
    /// draußen), die ersten drei und dann jeder hundertste.</summary>
    private void LogTrackerFailure(string where, Exception ex)
    {
        if (_trackerFailures.ShouldLog())
            _log.Error($"Agenten-{where} fehlgeschlagen ({_trackerFailures.Count}. Fehler): {ex.GetType().Name}\n{ex.StackTrace}");
    }

    private void OnClaudeStarted(int? claudePid)
    {
        Interlocked.Increment(ref _claudeStarts);   // der Pty-Thread liest es beim Ende (OnClaudeExited)
        _claudePid = claudePid;
        _claudeEndShown = false;
        ClaudeRunning = true;
        _mainStatus.Reset();
        _programStatusLogged = false;
        _programStatusDiscarded = 0;
        RefreshMainStatus();
    }

    /// <summary>
    /// Ende von Claude (Pty-Thread; PtyLauncher meldet nur den zuletzt gestarteten Prozess): erst an das Fenster über den
    /// Dispatcher, dann wie bisher an den Tracker (nur mit Hooks).
    /// Ausnahmen fängt PtyProcess (Typ und Aufrufliste ins Protokoll).
    /// </summary>
    private void OnClaudeExited()
    {
        var start = Volatile.Read(ref _claudeStarts);
        Dispatcher.BeginInvoke(new Action(() => OnClaudeEnded(start)));
        _startup.Hooks?.ProcessExited();
    }

    /// <summary>Ende des Starts <paramref name="start"/> auf dem UI-Thread; ist inzwischen ein neuer gestartet, nichts.</summary>
    private void OnClaudeEnded(int start)
    {
        if (start != _claudeStarts) return;
        ClaudeRunning = false;
        ResetMainStatus();
    }

    /// <summary>Zustand nach OSC 7501 „unbekannt“ (Ende, „Neu starten“); die Zahl verworfener Meldungen dieses Starts
    /// einmal ins Protokoll, nie ihr Text. Danach Zustand, Taskleiste und Titel neu.</summary>
    private void ResetMainStatus()
    {
        _mainStatus.Reset();
        _programWaitKind = null;   // Statusdatei: OSC 7501 wieder „unbekannt“
        if (_programStatusDiscarded > 0)
        {
            _log.Info($"OSC 7501: {_programStatusDiscarded} Meldung(en) verworfen.");
            _programStatusDiscarded = 0;
        }
        RefreshMainStatus();
    }

    /// <summary>
    /// Zustand der Hauptsitzung neu berechnen und zeigen:
    /// <see cref="MainStatusTracker.Compute"/> mit <c>AgentTracker.MainWorking &amp;&amp; ClaudeRunning</c>, der
    /// zuletzt gemerkten Attention (<see cref="TrackerPublisher.LastAttention"/>; ohne Publisher leer) und
    /// <c>_counts.Active</c> (vor dem ersten Takt 0); dann Abzeichen (<see cref="TaskbarBadge.From"/>, nur mit
    /// <c>taskbar.badge</c>) und Fortschritt (nur mit <c>taskbar.progress</c>) auf Haupt- und – falls offen – Agentenfenster
    /// (eine <see cref="TaskbarState"/>, Protokoll nur für das Hauptfenster), die Zeile „Zustand der Hauptsitzung: ‹idle|
    /// working|waiting›.“ nur bei Wechsel, zuletzt der Titel. Aufrufer: Agenten-Takt (nach den Ereignissen der Sitzung),
    /// OSC 7501, Start, Ende und „Neu starten“ von Claude (auch ohne Hooks und ohne Takt), geänderte Konfiguration.
    /// Aktiviert kein Fenster. Wirft nie (ein Fehler hier hielte sonst den Start von Claude oder den Router auf).
    /// </summary>
    private void RefreshMainStatus()
    {
        if (_closed) return;
        try
        {
            var mainWorking = _startup.Hooks is { } hooks && hooks.Tracker.MainWorking && ClaudeRunning;
            var attention = _publisher?.LastAttention ?? NoAttention;
            var active = _counts?.Active ?? 0;
            var status = _mainStatus.Compute(mainWorking, attention, active);
            _lastStatus = status;
            _switchBusy.Note(status.State, DateTimeOffset.Now);   // LastBusyAt der Wechsel-Automatik

            var badge = _config.TaskbarBadge ? TaskbarBadge.From(status, active) : null;
            int? progress = _config.TaskbarProgress ? status.Progress : null;
            _taskbar.Apply(this, badge, progress, logChanges: true);
            if (_agentWindow is { } agentWindow)
                _taskbar.Apply(agentWindow, badge, progress);

            if (status.State != _loggedState)
            {
                _loggedState = status.State;
                _log.Info($"Zustand der Hauptsitzung: {status.State.ToString().ToLowerInvariant()}.");
            }
        }
        catch (Exception ex)
        {
            if (_trackerFailures.ShouldLog())
                _log.Error($"Zustand der Hauptsitzung nicht aktualisiert ({_trackerFailures.Count}. Fehler): {ex.GetType().Name}\n{ex.StackTrace}");
        }
        UpdateTitle();
        UpdateCockpitStatus();   // Statusdatei der Zentrale; wirft nie
    }

    /// <summary>Fenstertitel aus Ordnername (seit 2026-11-14), OSC-Titel, Zahl der Wartenden und
    /// „✻ “; nur bei
    /// geändertem Text setzen.</summary>
    private void UpdateTitle()
    {
        if (_closed) return;
        var title = HostTexts.WindowTitle(_terminalTitle, _publisher?.Waiting ?? 0, _lastStatus?.TitleWorking ?? false,
                                          _folderName);
        if (!string.Equals(Title, title, StringComparison.Ordinal))
            Title = title;
    }

    /// <summary>Neuer Stand der Git-Anzeige (UI-Thread): an die Seite, nur wenn sie geladen ist (sonst holt der Handschlag
    /// ihn nach), an das Agentenfenster und an jedes Vorschaufenster.</summary>
    private void OnGitChanged(GitSnapshot snapshot)
    {
        if (_closed) return;
        var json = HostMessages.Git(snapshot);
        if (_host.IsPageLoaded)
            _sink?.Send(json);
        _agentWindow?.SendGit(json);
        ForEachPreviewWindow("git", window => window.SendGit(json));
    }

    /// <summary>Ob ein Cockpit-Fenster aktiv ist → GitService.SetWindowActive. Meist über PostUpdateGitActive mit Priorität Background, damit
    /// beim Wechsel zwischen zwei Cockpit-Fenstern der Stand nach Deactivated und Activated zählt.</summary>
    private void UpdateGitActive()
    {
        if (_git is not { } git || _closed) return;
        var active = _closeState == CloseState.Open && (IsActive || _agentWindow is { IsActive: true } || AnyPreviewWindowActive);
        git.SetWindowActive(active);
    }

    private void PostUpdateGitActive() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(UpdateGitActive));

    /// <summary>Git-Anzeige freigeben (OnClosed, vor den Hooks): der synchrone Teil bricht ab und beendet laufende
    /// git-Prozessbäume sofort; danach höchstens 2 s Warten. Wirft nie.</summary>
    private async Task DisposeGitAsync()
    {
        if (_git is not { } git) return;
        try
        {
            await git.DisposeAsync();
        }
        catch (Exception ex)
        {
            _log.Error($"Git-Anzeige nicht freigegeben: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Vorschau freigeben (OnClosed, vor den Hooks): alle Reiter zu, Beobachtung aus, ohne Warten. Wirft nie.</summary>
    private void DisposePreview()
    {
        try
        {
            _preview?.Dispose();
        }
        catch (Exception ex)
        {
            _log.Error($"Vorschau nicht freigegeben: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Ordnersuche freigeben (OnClosed, vor Git-Anzeige und Hooks): bricht die laufende Suche und ihren git-Lauf
    /// ab, ohne zu warten. Wirft nie.</summary>
    private void DisposeSearch()
    {
        try
        {
            _search?.Dispose();
        }
        catch (Exception ex)
        {
            _log.Error($"Ordnersuche nicht freigegeben: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>HookServer, Tracker und Sitzungsdatei freigeben (nach dem Ende von Claude). Wirft nie.</summary>
    private async Task DisposeHooksAsync()
    {
        if (_startup.Hooks is not { } hooks) return;
        try
        {
            await hooks.DisposeAsync();
        }
        catch (Exception ex)
        {
            _log.Error($"Cockpit-Hooks nicht freigegeben: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private void SendConfig(WebViewBridgeSink sink)
    {
        sink.Send(HostMessages.Config(_config));
        foreach (var warning in _configWarnings)
            sink.Send(HostMessages.Banner("info", warning));
    }

    private void OnConfigChanged(ConfigLoadResult result)
    {
        if (_closeState != CloseState.Open) return;
        if (result.Config == _config && result.Warnings.SequenceEqual(_configWarnings))
            return; // z. B. nur gespeichert, ohne Änderung

        var previous = _config;
        _config = result.Config;
        _configWarnings = result.Warnings;
        // workfiles.trackReads wirkt sofort: Der Tracker zählt immer, die Einstellung blendet aus.
        if (_startup.Hooks is { } hooks)
            hooks.Tracker.TrackReads = _config.WorkfilesTrackReads;
        // notifications.windows wirkt sofort: aus nimmt alle eigenen Toasts aus der Zentrale,
        // an zeigt nichts nachträglich; die übrigen notifications.* liest der Takt aus _config.
        _toasts.Enabled = _config.NotificationsWindows;
        // monitor.* wirkt sofort: Schwelle, Lauf-Schalter und Frist an die Policy (eine laufende
        // Frist rechnet mit dem neuen Wert weiter); singleScreen und screen liest das nächste automatische Öffnen.
        _windowPolicy.Apply(AutomationSettings.From(_config));
        _log.Info($"Konfiguration neu geladen ({result.Warnings.Count} Warnung(en)).");
        foreach (var warning in result.Warnings)
            _log.Warn(warning);

        if (previous.Theme != _config.Theme || previous.TerminalColorScheme != _config.TerminalColorScheme)   // Schema: Fenster und WebView2 vor dem Handschlag
            ApplyTheme();
        if (previous.DevTools != _config.DevTools)
            _log.Info($"devTools geändert ({_config.DevTools}); wirkt erst nach einem Neustart des Cockpits.");
        _agentWindow?.ApplyConfig(_config);   // Titelleiste und config an seine Seite; wirft nie
        _archiveWindow?.ApplyConfig(_config); // Thema, config und Ablageorte an seine Seite; wirft nie
        _tasksWindow?.ApplyConfig(_config);   // Thema, config und Stand; wirft nie
        ForEachPreviewWindow("Konfiguration", window => window.ApplyConfig(_config));   // Thema und config
        _usageWindow?.ApplyConfig(_config);   // Thema und config; wirft nie
        _artifactWindow?.ApplyConfig(_config);   // Thema und config (Fenster der Anzeige claude.ai, Stufe B); wirft nie
        _archive.ApplyConfig(_config);        // archive.* wirkt sofort (neue Orte, an/aus); wirft nie, wartet nicht
        // taskbar.* wirkt sofort: Abzeichen und Fortschritt beider Fenster gleich neu, auch ohne Takt.
        if (previous.TaskbarBadge != _config.TaskbarBadge || previous.TaskbarProgress != _config.TaskbarProgress)
            RefreshMainStatus();
        // git.* wirkt sofort: gleich ein Abgleich mit der neuen Konfiguration, auch bei inaktivem Fenster (wirft nie).
        if (previous.GitEnabled != _config.GitEnabled || !string.Equals(previous.GitPath, _config.GitPath, StringComparison.Ordinal))
            _git?.ConfigChanged();
        // artifacts.inApp wirkt sofort: Publisher, aus → Anzeige claude.ai zu (MainWindow.ArtifactView.cs).
        if (previous.ArtifactsInApp != _config.ArtifactsInApp)
            ApplyArtifactsInApp();

        if (_sink is { } sink && _host.IsPageLoaded)
        {
            SendConfig(sink);
            if (previous.DevTools != _config.DevTools)
                sink.Send(HostMessages.Banner("info", CockpitTexts.Current.DevToolsRestart));
        }
        _update?.OnConfigChanged();   // Ansicht neu (autoCheck), Dienst liest neu
        OnSessionSwitchConfigChanged();   // Wechsel-Automatik: Configure, Ordnerprüfung nach Wechsel
    }

    /// <summary>Titelleiste (sobald das Fenster ein Handle hat) und Hintergrund nach theme (WindowTheme) auf das aktuelle
    /// WebView2. Nach einem Abbau ist es freigegeben, bis der Neuaufbau ein neues einhängt: deshalb gefangen
    /// (Fenster und Titelleiste setzt WindowTheme vorher). Wirft nie.</summary>
    private void ApplyTheme()   // (Stand 2026-11-13: auch der Hintergrund der Anzeige claude.ai)
    {
        try
        {
            WindowTheme.Apply(this, _webView, _hwnd, _config.Theme, _log, WindowBackdrop.For(_config.TerminalColorScheme));
        }
        catch (Exception ex)
        {
            _log.Warn($"Farbschema nicht ganz angewendet ({ex.GetType().Name}).");
        }
        try
        {
            // Anzeige claude.ai (Schublade oder Fenster): derselbe Hintergrund, auch nach einem Wechsel zur Laufzeit.
            if (_artifactControl is { } artifact)
                WindowTheme.ApplyBackground(artifact, _config.Theme);
        }
        catch (Exception ex)
        {
            _log.Warn($"Farbschema der Anzeige nicht angewendet ({ex.GetType().Name}).");
        }
    }

    /// <summary>Speichert <c>theme</c> (Threadpool, aus <see cref="ConfigSaveQueue"/>); ein Programmfehler kommt mit Typ und
    /// Aufrufliste ins Protokoll und geht weiter an die Schlange (Grund „Fehler &lt;Typname&gt;“).</summary>
    private string? SaveTheme(string theme)
    {
        try
        {
            return ConfigStore.SaveValues(StartupState.ConfigPath, [new("theme", theme)]);
        }
        catch (Exception ex)
        {
            _log.Error($"Farbschema speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            throw;
        }
    }

    /// <summary>
    /// Ergebnis eines Speicherns der Farbwahl (Hintergrund-Thread der ConfigSaveQueue) → UI-Thread (Kopf, „Farbschema aus
    /// der Oberfläche“). Wirft nie (eine Ausnahme verwürfe die Schlange ohnehin).
    /// </summary>
    private void OnThemeSaved(string theme, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() => ReportThemeSaved(theme, reason, superseded)));

    /// <summary>Protokoll; Hinweis „warn“ nur, wenn die gescheiterte Wahl die neueste war und die Seite steht.</summary>
    private void ReportThemeSaved(string theme, string? reason, bool superseded)
    {
        try
        {
            if (reason is null)
            {
                _log.Info($"Farbschema gespeichert ({theme}).");
                return;
            }
            _log.Warn($"Farbschema nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
            if (!superseded && _closeState == CloseState.Open && !_closed && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.Banner("warn", HostTexts.ThemeNotSaved(reason)));
        }
        catch (Exception ex)
        {
            _log.Error($"Ergebnis des Speicherns des Farbschemas nicht gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private const int WmWindowPosChanged = 0x0047;
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const int WmDpiChanged = 0x02E0;

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // Befehl der Zentrale: registrierte Nachricht ClaudeCockpit.Central.v1, Code im wParam;
        // geprüft und ausgeführt in OnCentralCommand (MainWindow.Central.cs).
        if (_centralMessage != 0 && msg == (int)_centralMessage)
        {
            handled = true;
            OnCentralCommand(wParam, lParam);
            return 0;
        }
        // Kein Fall für WM_INPUTLANGCHANGE: Bei Fokus im WebView2 kam die Meldung nicht an, sie betrifft nur den Thread mit dem Fokus, und ein Fokusfenster des eigenen
        // UI-Threads zählt für die keymap nicht. Layoutwechsel erkennt die Abfrage
        // beim Aktivieren und im Zeitgeber (CheckKeyboardLayout).
        if (_config.Theme == "system" && WindowTheme.IsImmersiveColorSetChange(msg, lParam))
            ApplyTheme();
        switch (msg)
        {
            case WmWindowPosChanged:
                CheckFrame();
                break;
            case WmEnterSizeMove:
                _mainSizeMove = true;
                FrameEnterSizeMove();
                break;
            case WmExitSizeMove:
                _mainSizeMove = false;
                FrameExitSizeMove();
                Dispatcher.BeginInvoke(new Action(() => AfterMainMovedOrScaled(exitSizeMove: true)));
                break;
            case WmDpiChanged:
                OnFrameDpiChanged();
                Dispatcher.BeginInvoke(new Action(() => AfterMainMovedOrScaled(exitSizeMove: false)));
                break;
        }
        return 0;
    }

    /// <summary>Nach WM_EXITSIZEMOVE bzw. WM_DPICHANGED des Hauptfensters (Dispatcher): Registry neu (Thread-Pool); nach
    /// dem Ziehen ein wartendes „maximiert“ prüfen. Wirft nie.</summary>
    private void AfterMainMovedOrScaled(bool exitSizeMove)
    {
        try
        {
            if (_closed || _closeState != CloseState.Open) return;
            QueueRegistryUpdate(null);
            if (exitSizeMove && (_maximizeLater is not null || _frameMaximizeLater is not null))
                MaximizeAfterActivation();
        }
        catch (Exception ex)
        {
            _log.Error($"Hauptfenster: Nachlauf nach Bewegung oder Skalierung gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        _update?.OnActivated();   // Stand neu lesen
        PostUpdateGitActive();
        if (_closeState != CloseState.Open) return;
        // Activated kommt noch während WM_ACTIVATE, bevor DefWindowProc den Fokus setzt (WebViewFocus): erst danach fragen.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(FocusAfterActivation));
        if (_maximizeLater is not null || _frameMaximizeLater is not null)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(MaximizeAfterActivation));
        // focus an die Seite; mit Anzeige claude.ai erst nach WM_ACTIVATE und nicht, wenn der Fokus in ihr liegt (Stufe B).
        SendPageFocusOnActivation();
        _layoutTimer.Start();
        CheckCentralOnActivation();   // läuft eine Zentrale? (Thread-Pool, höchstens alle 5 s)
    }

    private void MaximizeAfterActivation()
    {
        try
        {
            if (_maximizeLater is null && _frameMaximizeLater is null) return;
            if (_closeState != CloseState.Open || _closed || _mainSizeMove) return;
            if (WindowPosition.Foreground() != _hwnd) return;   // nicht (mehr) vorn: beim nächsten Activated
            if (_maximizeLater is { } pending)
            {
                _maximizeLater = null;
                OwnMainPlacement(() => pending.MaximizeIfUnchanged(_hwnd, _log));   // im Rahmen eigene Lage
            }
            else if (_frameMaximizeLater is { } afterFrame)
            {
                _frameMaximizeLater = null;   // nach dem Lösen aus dem Rahmen
                afterFrame.MaximizeIfUnchanged(_hwnd, _log);
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Cockpit nicht wieder maximiert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Nach dem Aktivieren (Dispatcher, WM_ACTIVATE ist verarbeitet): Fokus ins WebView2 nur, wenn er nicht schon darin
    /// liegt (WebViewFocus). Sonst ginge WebView.Focus() über dieses Fenster, und Claude bekäme ESC [ O und ESC [ I
    /// zusätzlich. Danach das Layout sofort prüfen.
    /// </summary>
    private void FocusAfterActivation()
    {
        if (_closeState != CloseState.Open || _closed || !IsActive) return;
        using var section = UiActivity.Enter(UiSections.Activate);
        // Nicht während des Neuaufbaus (das neue WebView2 ist noch nicht eingerichtet; sein Ende ruft dies erneut) und
        // nicht über der Ersatzanzeige (dort kann der Knopf den Fokus haben). Seit Stufe B der Artefakte auch
        // nicht, wenn der Fokus in der Anzeige claude.ai liegt: Aktivieren nimmt ihn ihr nicht (F6 führt zurück).
        if (!_rebuilding && !_recoveryFailed && !WebViewFocus.IsWithin(_webView.Handle) && !WebViewFocus.IsWithin(ArtifactViewHandle))
            _webView.Focus();
        // Layoutwechsel in einem anderen Fenster (Eingabemethode folgt dem Fokus): sofort prüfen, dann regelmäßig. Die
        // Sofortprüfung trifft, wenn der Fokus schon im Browser liegt; liegt er noch auf diesem Fenster (beim Start:
        // WebView.Focus eben, WebView2 reicht ihn erst danach weiter), zählt er nicht, und der
        // Zeitgeber trifft ihn.
        _router?.CheckKeyboardLayout();
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        _layoutTimer.Stop();
        PostUpdateGitActive();
    }

    /// <summary>Zustand vor dem Minimieren merken (wie AgentWindow), damit ShowInMain dorthin zurückkehrt; minimiert liest das
    /// Artefakt-Verzeichnis nicht.</summary>
    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
            _restoreState = WindowState;
        ReportArtifactsProjectMinimized();
        if (WindowState == WindowState.Maximized)
            CheckFrame();
        // minimiert in den Rahmen gelegt und jetzt wiederhergestellt → Abschluss.
        if (WindowState != WindowState.Minimized)
            OnFrameShown();
    }

    /// <summary>
    /// show-in-main aus dem Agentenfenster oder einem Vorschaufenster (Kopf; UI-Thread, über dessen Dispatcher):
    /// Hauptfenster nach vorn holen und die Datei in seiner Vorschau zeigen. Liegt die Datei in einem Vorschaufenster, kommt nur dieses nach vorn. Gesperrter Pfad
    /// → banner an <paramref name="replyTo"/> (Senke der fragenden Seite, ForPage). Pfad und Zeile nie ins Protokoll.
    /// Wirft nie.
    /// </summary>
    internal void ShowInMain(ShowInMainMessage message, IBridgeSink replyTo)
    {
        try
        {
            if (_closeState != CloseState.Open || _closed)
            {
                _log.Info("show-in-main: Das Hauptfenster schließt; nichts gezeigt.");
                return;
            }
            if (SessionPaths.CheckFilePath(message.Path) is not { } path)
            {
                _log.Info("show-in-main: Pfad gesperrt; nichts gezeigt.");
                replyTo.Send(HostMessages.Banner("info", HostTexts.PathDenied));
                return;
            }
            if (TryRevealDetached(path, message.Line, message.Query, message.Anchor))
                return;   // nur das Vorschaufenster nach vorn, das Hauptfenster bleibt, wo es ist
            if (WindowState == WindowState.Minimized)
                WindowState = _restoreState;
            Activate();
            if (_host.IsPageLoaded && _sink is { } sink)
            {
                sink.Send(HostMessages.PreviewShow(path, message.Line, message.Query, message.Anchor));
                _log.Info("show-in-main: Hauptfenster nach vorn geholt, preview-show gesendet.");
            }
            else
            {
                _log.Info("show-in-main: Hauptfenster nach vorn geholt; Seite nicht geladen, kein preview-show.");
            }
        }
        catch (Exception ex)
        {
            _log.Error($"show-in-main fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    internal void BringMainToFront() => BringMainToFront(log: true);

    /// <summary>Wie <see cref="BringMainToFront()"/>: true = aktiviert; mit
    /// <paramref name="log"/> false ohne die Zeile zum Ergebnis.</summary>
    internal bool BringMainToFront(bool log)
    {
        try
        {
            if (_closeState != CloseState.Open || _closed)
            {
                _log.Info("Hauptfenster nicht nach vorn geholt: Es schließt.");
                return false;
            }
            if (WindowState == WindowState.Minimized)
                WindowState = _restoreState;
            var activated = Activate();
            if (log)
                _log.Info(activated ? "Hauptfenster nach vorn geholt." : "Hauptfenster nach vorn holen: Aktivieren abgelehnt.");
            return activated;
        }
        catch (Exception ex)
        {
            _log.Error($"Hauptfenster nicht nach vorn geholt: {ex.GetType().Name}\n{ex.StackTrace}");
            return false;
        }
    }

    /// <summary>
    /// Klick auf einen eigenen Toast (<see cref="ToastService.Activated"/>, schon auf dem UI-Thread; die Zeile „Toast
    /// angeklickt: ‹Art›“ schreibt der Dienst): erst außerhalb des UI-Threads warten, bis Eingabe- und Leertaste los sind,
    /// dann über den Dispatcher <see cref="ExecuteToastTarget"/>. Bei einem Mausklick ist keine Taste gedrückt: sofort.
    /// Wirft nie.
    /// </summary>
    private void OnToastActivated(ToastTarget target) => _ = WaitThenExecuteToastTargetAsync(target);

    /// <summary>Wartet auf dem Thread-Pool auf das Loslassen (höchstens KeyRelease.Limit, Muster
    /// <see cref="WaitThenOpenAgentWindowAsync"/>) und stellt das Ziel dann auf den Dispatcher – auch nach einem Fehler
    /// beim Warten. Wirft nie.</summary>
    private async Task WaitThenExecuteToastTargetAsync(ToastTarget target)
    {
        try
        {
            await Task.Run(() => HeldKeys.WaitForEnterAndSpaceRelease("Toast-Klick", _log)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"Toast-Klick: Warten auf das Loslassen der Tasten gescheitert ({ex.GetType().Name}).");
        }
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() => ExecuteToastTarget(target)));
        }
        catch (Exception ex)
        {
            _log.Warn($"Toast-Klick: nicht mehr ausgeführt ({ex.GetType().Name}).");
        }
    }

    /// <summary>
    /// Ziel eines Toast-Klicks nach dem Loslassen (UI-Thread): schließt das Cockpit inzwischen, nichts. <c>main</c> →
    /// <see cref="BringMainToFront"/>, <c>window</c> → Agentenfenster ohne Ziel, <c>run</c>/<c>agent</c>
    /// → Agentenfenster mit dem Lauf bzw. Agenten – beides über <see cref="OpenOrFocusAgentWindow"/>, den Weg von Hand. Ein automatisch offenes Fenster kommt nur nach vorn (mit Ziel)
    /// und bleibt automatisch; zu oder gesperrt öffnet es von Hand (Opened(false)). Steht die Ersatzanzeige, öffnet kein Ziel ein Agentenfenster: nur das Hauptfenster nach
    /// vorn (ein neues Fenster legte eine eigene Umgebung an, die „Erneut versuchen“ gleich wieder abbaute). Seit Plan
    /// <c>task</c> → <see cref="OpenTasksWindowAt"/> mit den geprüften Kennungen.
    /// Wirft nie.
    /// </summary>
    private void ExecuteToastTarget(ToastTarget target)
    {
        try
        {
            if (_closeState != CloseState.Open || _closed)
            {
                _log.Info("Toast-Klick nicht ausgeführt: Das Hauptfenster schließt.");
                return;
            }
            if (_recoveryFailed && target.Kind != ToastTarget.MainKind)
            {
                _log.Info("Toast-Klick: kein Agentenfenster (Anzeige nicht neu aufgebaut); nur das Hauptfenster nach vorn.");
                BringMainToFront();
                return;
            }
            switch (target.Kind)
            {
                case ToastTarget.MainKind:
                    BringMainToFront();
                    break;
                case ToastTarget.WindowKind:
                    OpenOrFocusAgentWindow(null, null, byToast: true);
                    break;
                case ToastTarget.RunKind:
                    OpenOrFocusAgentWindow(target.Key, null, byToast: true);
                    break;
                case ToastTarget.AgentKind:
                    if (ToastTarget.IsBackground(target))   // wartende Hintergrund-Sitzung: Rahmen „Hintergrund“
                        OpenOrFocusAgentWindow(null, null, byToast: true, AgentWindowFrames.Background);
                    else
                        OpenOrFocusAgentWindow(null, target.Key, byToast: true);
                    break;
                case ToastTarget.UpdateKind:   // Fenster nach vorn, bei „bereit“ der Dialog
                    if (_update is { } update) update.OnToastActivated(); else BringMainToFront();
                    break;
                case ToastTarget.TaskKind:   // Lauf einer automatischen Aufgabe: Kennungen nach
                                             // AutoTask.IsValidId und AutoTaskRunFolders.IsRunId, nie als Pfad
                    if (target.TryGetTaskRun(out var taskId, out var runId))
                        OpenTasksWindowAt(taskId, runId);
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Toast-Klick nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        // Zuerst die Frage nach Hintergrund-Sitzungen: vor Takt, Lage, Agentenfenster,
        // Archiv und Registry – nach „Abbrechen“ ist das Cockpit ganz.
        if (HoldCloseForBackground(e)) return;
        _layoutTimer.Stop();
        _trackerTimer.Stop();
        switch (_closeState)
        {
            case CloseState.Closing:
                e.Cancel = true; // Claude bekommt noch seine Zeit; dann schließt das Fenster selbst
                return;
            case CloseState.Done:
                _sink?.Close();
                return;
        }
        // Zentrale: Ab hier schließt das Fenster sicher – die Statusdatei geht jetzt,
        // nicht erst in OnClosed (Claude bekommt noch bis 3 s, Hintergrund-Sitzungen bis 5 s je Kennung). Ohne Warten.
        BeginRemoveCockpitStatus();

        if (_hwnd != 0)
        {
            if (EndFrameForClosing(out var beforeFrame))
            {
                if (beforeFrame is not null)
                    WindowPlacementStore.Write(beforeFrame, WindowPlacementStore.DefaultPath, _log);
            }
            else if (EndBesideForClosing() is { } before)
                WindowPlacementStore.Write(before, WindowPlacementStore.DefaultPath, _log);
            else
                WindowPlacementStore.Save(_hwnd, WindowPlacementStore.DefaultPath, _log);
        }
        // Vor der Verzweigung „Claude läuft?“: sonst schlösse es nur im zweiten Weg.
        CloseAgentWindow();
        CloseArchiveWindow();   // vor dem Dienst: das Fenster hält Indizes und ein gepacktes Archiv
        CloseTasksWindow();     // vor dem Abgeben des Ausführers; Dienst ohne Ereignisse
        ClosePreviewWindows();  // Merker vor dem ersten Close: kein preview-windows, keine eigene Lage
        CloseUsageWindow();     // ebenso mit Merker, vor dem Dienst
        CloseArtifactViewForExit();   // Fenster der Anzeige ohne Neuaufbau, dann Anzeige claude.ai zu
        _archive.Stop();   // Archiv abbrechen, ohne zu warten (Dispose in OnClosed wartet ≤ 2 s)
        _usageReports?.Stop();   // Nachlesen der Nutzung ebenso
        _artifactBackfill?.Stop();   // Nachlesen der Artefakte ebenso
        _artifactCatalog?.Stop();    // und das Artefakt-Verzeichnis
        _update?.Dispose();   // Dienst endet (≤ 300 ms), keine Sendungen mehr
        _taskRunner?.Dispose();   // Ausführer abgeben (Mutex frei; wartet ≤ 300 ms, den Rest erledigt sein Thread); ein laufender Lauf läuft weiter
        // Eigenen Eintrag aus agent-windows.json nehmen: Thread-Pool, ohne Warten; bleibt er beim
        // Prozessende liegen, fällt er beim nächsten Update eines anderen Cockpits über IsAlive weg.
        QueueRegistryRemove();
        var stopBackground = BackgroundStopPending;   // „Stoppen“ im Dialog: claude stop bei ausgeblendetem Fenster
        if (_controller is not { IsRunning: true } controller)
        {
            if (!stopBackground)
            {
                _closeState = CloseState.Done;
                _sink?.Close();
                return;
            }
            e.Cancel = true;
            _closeState = CloseState.Closing;
            HideAfterClosing();
            _log.Info("Fenster wird geschlossen: ausgeblendet, Hintergrund-Sitzungen stoppen.");
            await StopBackgroundAsync();   // wirft nie
            _closeState = CloseState.Done;
            CloseLater();
            return;
        }

        e.Cancel = true;
        _closeState = CloseState.Closing;
        HideAfterClosing();
        _log.Info("Fenster wird geschlossen: ausgeblendet, Pseudokonsole schließen, bis zu 3 s auf Claude warten.");
        try
        {
            await controller.CloseAsync(CloseWait);
        }
        catch (Exception ex)
        {
            _log.Error("Fehler beim Schließen von Claude.", ex);
        }
        // Ein TerminateProcess nach den 3 s protokolliert PtyProcess.CloseAsync (auch beim Neustart).
        if (stopBackground)
            await StopBackgroundAsync();   // nach dem Ende von Claude, je Kennung höchstens 5 s; wirft nie

        _closeState = CloseState.Done;
        // Nicht im Closing-Ereignis selbst schließen (CloseAsync kann schon fertig sein, dann liefe dies noch darin).
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_closed) Close();
        }));
    }

    /// <summary>Ausblenden erst nach dem Closing-Ereignis über den Dispatcher: Darin wirft WPF bei Hide()
    /// (InvalidOperationException).</summary>
    private void HideAfterClosing() =>
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_closed) Hide();
        }));

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        UiStallWatch.Stop();   // vor den gewollten Wartezeiten unten (Archiv, Statusdatei …): kein Hänger (Hänger-Diagnose)
        WebViewHost.BrowserProcessExited -= OnBrowserProcessExited;   // statisch: sonst hielte es das Fenster
        ReleaseGuide();   // die Folge dieses Fensters freigeben
        StopClaudeCli();   // SessionEnding ab, laufende claude agents/stop abbrechen
        _layoutTimer.Stop();
        _trackerTimer.Stop();
        StopCockpitStatus();   // Statusdatei der Zentrale: Löschen aus OnClosing abwarten
        // Nach dem Takt (kein Show mehr): eigene Toasts aus der Zentrale, dann freigeben.
        _toasts.Activated -= OnToastActivated;
        if (_updateClosing) _toasts.RemoveAll(ToastTags.Update);   // fürs Update: der Hinweis „wird aktualisiert“ bleibt stehen
        else _toasts.RemoveAll();
        _toasts.Dispose();
        _sink?.Close();
        _host.Close();
        ReleaseArtifactViewAtExit();   // ein übriges Steuerelement der Anzeige claude.ai (Stufe B; meist schon in OnClosing)
        StopLifetime();        // Ordnerliste, Sprungliste und „◈ Zentrale“ nicht mehr abwarten (MainWindow.RecentFolders.cs)
        DisposeSearch();       // zuerst: ihr git-Lauf endet über ihren eigenen Abbruch
        _ = DisposeGitAsync(); // vor den Hooks; beendet laufende git-Läufe synchron
        DisposePreview();      // vor den Hooks; bricht Lesen und Beobachtung ab, ohne zu warten
        if (_hwndSource is { IsDisposed: false } source)
            source.RemoveHook(WndProc); // Gegenstück zu AddHook in OnSourceInitialized
        _hwndSource = null;
        _archive.StatusChanged -= OnArchiveStatus;
        // Sitzungsdatei vor dem Archiv-Ende entschärfen (Dispose kann bis ≈ 3 s dauern; beim Abmelden von Windows kann
        // der Prozess währenddessen enden). Mehrfach aufrufbar, wirft nie; DisposeAsync ruft es weiter als erstes auf.
        _startup.Hooks?.DefuseSettings();
        _archive.Dispose();    // nach Stop in OnClosing meist schon beendet; sonst ≤ 2 s
        _usageReports?.Dispose();   // ebenso ≤ 2 s; wirft nie
        _artifactBackfill?.Dispose();   // ebenso ≤ 2 s; wirft nie
        _artifactCatalog?.Dispose();    // ebenso ≤ 2 s; den Store schließt sein Thread selbst; wirft nie
        _update?.Dispose();   // meist schon in OnClosing (mehrfach aufrufbar)
        _taskRunner?.Dispose();   // meist schon in OnClosing; sonst hier (mehrfach aufrufbar, wirft nie)
        OnSessionSwitchClosed();  // Wechsel-Automatik: Worker der Ordnerprüfung freigeben
        _watcher.Dispose();
        _log.Info("Hauptfenster geschlossen.");
        // Claude ist beendet (bzw. nach 3 s abgeschossen); sein SessionEnd hat den Tracker erreicht. Ohne Warten.
        _ = DisposeHooksAsync();
    }

    /// <summary>Der Reiter „Nutzung“ der Hauptseite gilt als geschlossen.</summary>
    private void CloseUsageOfMainPage() => _usageReports?.Close(UsageReportService.MainPage);

    /// <summary>Beenden während „neben“ oder eines wartenden „maximiert“: beides beenden und die Lage von vorher
    /// liefern, wenn das Hauptfenster noch so steht, wie das Cockpit es gesetzt hat (sonst null: Save wie immer). Ändert
    /// das Fenster nicht mehr (es wird ausgeblendet bzw. schließt). Wirft nie.</summary>
    private WindowPlacement? EndBesideForClosing()
    {
        var arrangement = _beside ?? _maximizeLater;
        _beside = null;
        _besideWindow = null;
        _maximizeLater = null;
        if (arrangement is null) return null;
        try
        {
            return arrangement.OriginalIfUnchanged(_hwnd, _log);
        }
        catch (Exception ex)
        {
            _log.Error($"Cockpit-Größe beim Beenden nicht zurückgesetzt: {ex.GetType().Name}\n{ex.StackTrace}");
            return null;
        }
    }

    /// <summary>Das Agentenfenster schließen, falls offen. Wirft nie.</summary>
    private void CloseAgentWindow()
    {
        if (_agentWindow is not { } window) return;
        _agentWindowClosingSelf = window;
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster nicht geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// agent-window-open (Kopf, „Agentenfenster“): Ziel merken (das neueste gewinnt); wartet schon ein Öffnen, nur das. Sonst
    /// außerhalb des UI-Threads auf das Loslassen der Eingabetaste warten, dann über den Dispatcher
    /// <see cref="OpenPendingAgentWindow"/>. Nur UI-Thread (Router); wirft nie.
    /// </summary>
    private void RequestAgentWindow(string? runKey, string? agentId, string? frame)
    {
        _agentWindowTarget = (runKey, agentId, frame);
        if (_agentWindowPending)
        {
            _log.Info("Agentenfenster: Öffnen wartet schon auf das Loslassen der Eingabetaste; nur das Ziel übernommen.");
            return;
        }
        _agentWindowPending = true;
        _ = WaitThenOpenAgentWindowAsync();
    }

    /// <summary>Wartet außerhalb des UI-Threads auf das Loslassen der Eingabetaste (höchstens KeyRelease.Limit, Muster
    /// FileActions.StartAsync) und stellt das Öffnen dann auf den Dispatcher – auch nach einem Fehler beim Warten, damit
    /// die wartende Öffnung nicht hängen bleibt. Wirft nie.</summary>
    private async Task WaitThenOpenAgentWindowAsync()
    {
        try
        {
            await Task.Run(() => HeldKeys.WaitForEnterRelease("Agentenfenster", _log)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"Agentenfenster: Warten auf das Loslassen der Eingabetaste gescheitert ({ex.GetType().Name}).");
        }
        // Nie im Ereignis des WebView2: Das neue Fenster bringt ein eigenes WebView2 mit.
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(OpenPendingAgentWindow));
        }
        catch (Exception ex)
        {
            _log.Warn($"Agentenfenster: Öffnen nicht mehr möglich ({ex.GetType().Name}).");
        }
    }

    /// <summary>Die wartende Öffnung ausführen: Ziel nehmen, Merker zurück, <see cref="OpenOrFocusAgentWindow"/>.</summary>
    private void OpenPendingAgentWindow()
    {
        var (runKey, agentId, frame) = _agentWindowTarget;
        _agentWindowTarget = default;
        _agentWindowPending = false;
        OpenOrFocusAgentWindow(runKey, agentId, byToast: false, frame);
    }

    private void OpenOrFocusAgentWindow(string? runKey, string? agentId, bool byToast, string? frame = null)
    {
        if (!CanOpenAgentWindow(out _))
            return;
        if (_agentWindow is { } open)
        {
            BringOpenAgentWindowToFront(open, runKey, agentId, byToast, frame);
            return;
        }
        _manualTarget = (runKey, agentId, byToast, frame);
        if (_manualOpening)
        {
            _log.Info("Agentenfenster: Öffnen wartet schon auf die Registry; nur das Ziel übernommen.");
            return;
        }
        _manualOpening = true;
        if (!QueueRegistryUpdate(OpenByHand))
        {
            _manualOpening = false;
            _manualTarget = default;
            _log.Info("Agentenfenster nicht geöffnet: Das Hauptfenster schließt.");
        }
    }

    /// <summary>Prüfungen vor dem Öffnen von Hand (Kopf, „Agentenfenster“): schließt das Hauptfenster gerade, gibt es keinen
    /// Tracker oder sind die Cockpit-Hooks nicht aktiv → Protokoll und false. Wirft nie.</summary>
    private bool CanOpenAgentWindow([NotNullWhen(true)] out HookSession? hooks)
    {
        hooks = null;
        if (_closeState != CloseState.Open || _closed)
        {
            _log.Info("Agentenfenster nicht geöffnet: Das Hauptfenster schließt.");
            return false;
        }
        if (_startup.Hooks is not { } session)
        {
            _log.Info("Agentenfenster nicht geöffnet: kein Agenten-Tracker (Cockpit-Hooks nicht eingerichtet).");
            return false;
        }
        if (!session.HooksActive)
        {
            _log.Info("Agentenfenster nicht geöffnet: Cockpit-Hooks nicht aktiv (kein Agenten-Takt).");
            return false;
        }
        hooks = session;
        return true;
    }

    /// <summary>Offenes Agentenfenster nach vorn holen, dann das Ziel: ein automatisch
    /// offenes macht nur der Knopf „von Hand“, der Toast holt es nur nach vorn; Tag <c>window</c> geht aus der
    /// Mitteilungszentrale. Nur UI-Thread; wirft nie.</summary>
    private void BringOpenAgentWindowToFront(AgentWindow open, string? runKey, string? agentId, bool byToast, string? frame)
    {
        var withTarget = runKey is null && agentId is null && frame is null ? "ohne Ziel" : "mit Ziel"; // de: Protokoll
        open.BringToFront();             // wirft nie; ein Fehler schließt schlimmstenfalls nur das Agentenfenster
        open.ShowTarget(runKey, agentId, frame: frame); // nach dem Aktivieren; wirft nie
        _log.Info($"Agentenfenster nach vorn geholt ({withTarget}).");
        _toasts.Remove(ToastTags.Window);   // „Agentenfenster bereit“ ist erledigt (wirft nie)
        if (!byToast && _windowPolicy.Mode == AgentWindowMode.AutoOpen)
            MakeAgentWindowManual("Knopf");   // erneut über den Knopf geöffnet
    }

    /// <summary>
    /// Rückruf des Öffnens von Hand (UI-Thread) mit den Einträgen der Registry:
    /// Ziel nehmen, Merker zurück; die Prüfungen erneut (schließt, Hooks; inzwischen offen, etwa automatisch →
    /// <see cref="BringOpenAgentWindowToFront"/>). Platz über <see cref="AgentWindowManualPlacement.Choose"/> mit der eigenen
    /// Lage dieser Sitzung, agent-window.json und demselben Eingang wie die Automatik (Bildschirme, sichtbarer Rahmen und
    /// Zustand des Hauptfensters, Einträge, monitor.*). „Neben dem Cockpit“ → zuerst das Cockpit schmaler setzen
    /// (<see cref="BesideArrangement.Begin"/>, ein wartendes „maximiert“ gibt seinen ursprünglichen Zustand weiter wie in
    /// <see cref="OpenBeside"/>); gelingt das nicht, Regel 3 mit dem Grund „Cockpit nicht schmaler gesetzt“. Dann
    /// <see cref="OpenAgentWindowByHand"/>; kommt das Fenster nicht, sofort zurückstellen. Kein <c>_autoScreen</c> und keine
    /// Meldung an die Registry: Ein Fenster von Hand nimmt nicht an den Spalten teil. Wirft nie.
    /// </summary>
    private void OpenByHand(IReadOnlyList<CockpitEntry>? entries)
    {
        var (runKey, agentId, byToast, frame) = _manualTarget;
        _manualTarget = default;
        _manualOpening = false;
        try
        {
            if (!CanOpenAgentWindow(out var hooks))
                return;
            if (_agentWindow is { } open)
            {
                BringOpenAgentWindowToFront(open, runKey, agentId, byToast, frame);
                return;
            }
            // Sichtbarer Rahmen des Hauptfensters wie beim automatischen Öffnen; im Rahmen der Zentrale dessen
            // Rechteck.
            var mainRect = FramedRect() ?? WindowPosition.FrameBounds(_hwnd) ?? ScreenList.WindowRect(_hwnd) ?? MainWindowRectFallback();
            var input = new ManualPlacementInput(
                _sessionAgentPlacement,
                WindowPlacementStore.Load(WindowPlacementStore.DefaultAgentWindowPath, _log),
                new AutoLayoutInput(ScreenList.Query(), mainRect, WindowState == WindowState.Maximized,
                                    WindowState == WindowState.Minimized, entries ?? [], Environment.ProcessId,
                                    _config.MonitorSingleScreen, _config.MonitorScreen));
            var choice = AgentWindowManualPlacement.Choose(input);
            BesideArrangement? beside = null;
            if (choice.MainRect is { } mainTarget)
            {
                var previous = _maximizeLater;
                _maximizeLater = null;
                // Im Rahmen der Zentrale eine eigene Lage: unter Own, löst nicht.
                beside = OwnMainPlacement(() => BesideArrangement.Begin(_hwnd, mainTarget, _log, previous));
                if (beside is null)
                {
                    _maximizeLater = previous;   // nichts geändert: ein wartendes „maximiert“ gilt weiter
                    choice = AgentWindowManualPlacement.Fallback(input, "Cockpit nicht schmaler gesetzt");   // de: Protokoll
                }
                else
                {
                    _beside = beside;
                    _frameMaximizeLater = null;   // ein nach dem Lösen wartendes „maximiert“ verfällt
                }
            }
            if (!OpenAgentWindowByHand(hooks, choice, runKey, agentId, frame) && beside is not null && ReferenceEquals(_beside, beside))
                RestoreBeside();   // Fenster kam nicht bis zu seinem Closed (etwa Fehler im Konstruktor)
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Neues Agentenfenster von Hand: Platz aus
    /// <paramref name="choice"/> (mit sichtbarem Rahmen über SetWindowPos und Randausgleich), Ziel und git gemerkt bis zum
    /// Handschlag, Ereignisse, bei „neben dem Cockpit“ das Fenster, dessen Schließen das Hauptfenster zurückstellt, dann <see cref="AgentWindow.ShowByHand"/> (aktiviert), <c>Opened(false)</c>, Protokoll
    /// „Agentenfenster geöffnet: ‹Regel›, ‹L›,‹T› ‹B›×‹H›[, maximiert] (mit|ohne Ziel).“. Ein Fehler schließt das neue
    /// Fenster; false. Wirft nie.</summary>
    private bool OpenAgentWindowByHand(HookSession hooks, ManualPlacement choice, string? runKey, string? agentId, string? frame)
    {
        var withTarget = runKey is null && agentId is null && frame is null ? "ohne Ziel" : "mit Ziel"; // de: Protokoll
        AgentWindow? window = null;
        try
        {
            var placement = choice.Placement;
            AgentWindow? created = null;
            created = new AgentWindow(hooks.Tracker, _history, _config, _startup.WorkingDirectory, placement, _log, _files, _startup.Guide,
                                      ShowInMain, () => OnAgentWindowReady(created), automatic: false,
                                      visibleFrame: choice.VisibleFrame, showArtifact: ShowArtifactLinkFromSideWindow);
            window = created;
            created.ShowTarget(runKey, agentId, frame: frame);   // gemerkt bis zum Handschlag
            if (_git is { } git)
                created.SendGit(HostMessages.Git(git.Current));   // gemerkt bis zum Handschlag
            created.Closed += (_, _) => OnAgentWindowClosed(created);
            // Git-Takt: ein aktives Agentenfenster zählt wie das Hauptfenster.
            created.Activated += (_, _) => PostUpdateGitActive();
            created.Deactivated += (_, _) => PostUpdateGitActive();
            _agentWindow = created;
            if (choice.Rule == ManualPlacementRule.Beside)
                _besideWindow = created;   // sein Schließen stellt das Hauptfenster zurück
            created.ShowByHand(); // öffnet aktiviert
            _windowPolicy.Opened(automatic: false);   // von Hand offen: schließt nie selbst
            _log.Info($"Agentenfenster geöffnet: {choice.Text}, {placement.Left},{placement.Top} {placement.Width}×{placement.Height}{(placement.Maximized ? ", maximiert" : "")} ({withTarget}).");
            _toasts.Remove(ToastTags.Window);
            return true;
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            CloseFailedAgentWindow(window);
            return false;
        }
    }

    /// <summary>Ein neues Agentenfenster, dessen Öffnen scheiterte, abmelden und schließen. Wirft nie.</summary>
    private void CloseFailedAgentWindow(AgentWindow? window)
    {
        if (window is null) return;
        if (ReferenceEquals(_agentWindow, window))
            _agentWindow = null;
        _agentWindowClosingSelf = window;
        try
        {
            window.Close();
        }
        catch (Exception closeEx)
        {
            _log.Warn($"Agentenfenster nach einem Fehler nicht geschlossen ({closeEx.GetType().Name}).");
        }
    }

    /// <summary>Erster Handschlag des Agentenfensters (AgentWindow, onReady; UI-Thread im Ereignis seines WebView2): ab jetzt
    /// gilt es als offen, die Hauptseite bekommt agent-window { open: true } (nur bei geladener Seite; sonst bringt ihr
    /// Handschlag den Stand). Wirft nie.</summary>
    private void OnAgentWindowReady(AgentWindow? window)
    {
        try
        {
            if (window is null || !ReferenceEquals(_agentWindow, window) || _closed) return;
            _agentWindowShown = true;
            if (_host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.AgentWindowState(true));
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster: Meldung „offen“ an die Hauptseite gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private void OnAgentWindowClosed(AgentWindow window)
    {
        try
        {
            var bySelf = ReferenceEquals(_agentWindowClosingSelf, window);
            if (window.ClosedPlacement is { } placement && !bySelf && !window.ClosedAfterError
                && _closeState == CloseState.Open && !_closed)
            {
                _sessionAgentPlacement = placement;
                _log.Info("Agentenfenster: eigene Lage dieser Sitzung gemerkt.");
            }
            if (_beside is not null && ReferenceEquals(_besideWindow, window))
                RestoreBeside();
            if (bySelf)
                _agentWindowClosingSelf = null;
            if (ReferenceEquals(_agentWindow, window))
            {
                _agentWindow = null;
                _agentWindowShown = false;
                if (bySelf || window.ClosedAfterError || _closeState != CloseState.Open || _closed)
                {
                    _windowPolicy.Closed();
                }
                else
                {
                    var wasAuto = _windowPolicy.Mode == AgentWindowMode.AutoOpen;
                    _windowPolicy.ClosedByHand();   // auto offen und von Hand offen → gesperrt
                    _log.Info(wasAuto || window.Automatic
                                  ? "Agentenfenster von Hand geschlossen; automatisches Öffnen gesperrt bis zu einem neuen Lauf oder bis die Zahl unter die Schwelle fällt." // de: Protokoll
                                  : "Agentenfenster von Hand geschlossen."); // de: Protokoll
                }
                if (_autoScreen is not null)
                {
                    _autoScreen = null;
                    // Der freie Bildschirm ist wieder frei (Spalten anderer Cockpits); beim eigenen Schließen meldet es
                    // AutoClose bzw. das Beenden (Remove).
                    if (!bySelf)
                        QueueRegistryUpdate(null);
                }
                if (!_closed)
                    _toasts.Remove(ToastTags.Window);
            }
            if (!_closed && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.AgentWindowState(false));
            PostUpdateGitActive();
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster: Abmelden nach dem Schließen gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Rechteck des Hauptfensters aus WPF (geräteunabhängige Einheiten), falls GetWindowRect scheitert.</summary>
    private PixelRect MainWindowRectFallback()
    {
        static int Px(double v) => double.IsFinite(v) ? (int)Math.Round(v) : 0;
        var left = Px(Left);
        var top = Px(Top);
        return new PixelRect(left, top, left + Px(ActualWidth), top + Px(ActualHeight));
    }

    // ---- Automatik des Agentenfensters ----

    /// <summary>
    /// Ein Takt der Automatik (Agenten-Takt nach <see cref="RefreshMainStatus"/>, nur bei geladener Seite, mit denselben
    /// <c>_counts</c>): <see cref="AgentWindowPolicy.Tick"/> mit „Maus oder Fokus im Agentenfenster“ und monotoner Zeit;
    /// open → <see cref="AutoOpen"/>, close → <see cref="AutoClose"/>. Eigener try: Ein Fehler hier hält weder
    /// editor.openOnEdit noch das Agentenfenster auf. Wirft nie.
    /// </summary>
    private void RunAutomation()
    {
        try
        {
            if (_counts is not { } counts) return;
            var inside = _agentWindow?.PointerOrFocusInside ?? false;
            var decision = _windowPolicy.Tick(counts, inside, TimeSpan.FromMilliseconds(Environment.TickCount64));
            switch (decision.Action)
            {
                case AutomationDecision.OpenAction:
                    AutoOpen(decision, inside);
                    break;
                case AutomationDecision.CloseAction:
                    AutoClose();
                    break;
            }
            RunColumns();
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Takt (Automatik)", ex);
        }
    }

    /// <summary>
    /// Spalten auf dem freien Bildschirm: alle
    /// <see cref="ColumnIntervalMs"/>, nur mit eigenem automatischem Fenster auf einem freien Bildschirm, nicht solange Maus oder Fokus darin sind: Registry auf
    /// dem Thread-Pool lesen, dann <see cref="ArrangeColumn"/>. Höchstens eine Abfrage zugleich.
    /// </summary>
    private void RunColumns()
    {
        if (_autoScreen is null || _agentWindow is not { } window || _columnsQueued) return;
        var now = Environment.TickCount64;
        if (now - _lastColumnCheck < ColumnIntervalMs) return;
        _lastColumnCheck = now;
        if (window.PointerOrFocusInside) return;
        _columnsQueued = QueueRegistryUpdate(entries => ArrangeColumn(window, entries));
    }

    /// <summary>Rückruf der Spaltenprüfung (UI-Thread): neue Spalte aus <see cref="AgentWindowLayout.ColumnOn"/> auf dem
    /// Bildschirm des Fensters, ohne Aktivieren gesetzt (<see cref="AgentWindow.PlaceVisible"/>); „Agentenfenster: Spalte
    /// ‹i›/‹n›.“ nur bei Änderung. Nichts, wenn die Registry nicht erreichbar ist, das Fenster nicht mehr dasselbe oder
    /// nicht mehr automatisch auf dem freien Bildschirm ist, Maus oder Fokus darin sind oder der Bildschirm fehlt. Wirft
    /// nie.</summary>
    private void ArrangeColumn(AgentWindow window, IReadOnlyList<CockpitEntry>? entries)
    {
        _columnsQueued = false;
        try
        {
            if (entries is null || _closeState != CloseState.Open || _closed || !ReferenceEquals(_agentWindow, window)
                || _autoScreen is not { } bounds || window.PointerOrFocusInside)
                return;
            if (ScreenList.Query().FirstOrDefault(s => s.Bounds == bounds) is not { } screen) return;
            var column = AgentWindowLayout.ColumnOn(screen, entries, Environment.ProcessId);
            window.PlaceVisible(column.Rect);
            if (_autoColumn != (column.Index, column.Count))
            {
                _autoColumn = (column.Index, column.Count);
                _log.Info($"Agentenfenster: Spalte {column.Index + 1}/{column.Count}.");
            }
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Spalten des Agentenfensters", ex);
        }
    }

    /// <summary>open der Policy: Fenster offen → nur das Ziel des neuen Laufs, nie nach vorn, mit
    /// <c>focus: false</c>, und kein Ziel, solange Maus oder Fokus im Fenster sind; wartet schon ein Öffnen → nur Ziel und Grund eines Laufs übernehmen; sonst die Registry auf dem Thread-Pool
    /// aktualisieren und im Rückruf über den Dispatcher öffnen.
    /// Beide Wege merken <see cref="AgentWindowPolicy.Version"/> des jüngsten open.</summary>
    private void AutoOpen(AutomationDecision decision, bool inside)
    {
        if (_agentWindow is { } open)
        {
            if (decision.RunKey is null) return;
            if (inside)
                _log.Info("Agentenfenster: Ziel des neuen Laufs nicht gesetzt (Maus oder Fokus im Fenster).");
            else
                open.ShowTarget(decision.RunKey, null, focus: false);   // wirft nie; kein BringToFront; nur rollen
            return;
        }
        _autoOpenVersion = _windowPolicy.Version;   // das jüngste open gilt (nach einem Wechsel zählt es neu)
        if (_autoOpening)
        {
            if (decision.RunKey is not null)
            {
                _autoOpenTarget = decision.RunKey;
                _autoOpenReason = decision.Reason;
            }
            return;
        }
        _autoOpening = true;
        _autoOpenTarget = decision.RunKey;
        _autoOpenReason = decision.Reason;
        if (!QueueRegistryUpdate(OpenAutomatically))
            _autoOpening = false;   // das Cockpit schließt: nichts mehr öffnen
    }

    /// <summary>
    /// Rückruf des automatischen Öffnens (UI-Thread) mit den Einträgen der Registry (null = nicht erreichbar, dann allein):
    /// schließt das Cockpit oder ist inzwischen ein Fenster von Hand offen → nichts; hat sich der Zustand der Automatik
    /// seit dem open geändert (etwa von Hand geöffnet und wieder geschlossen → gesperrt) oder ist der Schalter des Grunds
    /// aus → verworfen; ist die Hauptseite nicht geladen
    /// → <c>Closed()</c>, nicht öffnen; sonst Platz über
    /// <see cref="AgentWindowLayout.Choose"/> (Rechteck des Hauptfensters = sichtbarer Rahmen): <c>None</c> →
    /// <c>Closed()</c>, <c>Beside</c> → <see cref="OpenBeside"/>, <c>FreeScreen</c>/<c>Background</c> →
    /// <see cref="ShowAutomatic"/>. Wirft nie.
    /// </summary>
    private void OpenAutomatically(IReadOnlyList<CockpitEntry>? entries)
    {
        var target = _autoOpenTarget;
        var reason = _autoOpenReason;
        _autoOpening = false;
        _autoOpenTarget = null;
        _autoOpenReason = null;
        try
        {
            if (_closeState != CloseState.Open || _closed) return;   // schließt während des Wartens: nichts mehr öffnen
            if (_agentWindow is not null) return;                     // inzwischen von Hand geöffnet (Opened(false) gilt)
            if (!_windowPolicy.StillWants(reason, _autoOpenVersion))
            {
                _log.Info("Agentenfenster: automatisches Öffnen verworfen (Zustand oder Einstellungen der Automatik inzwischen geändert).");
                return;
            }
            if (!_host.IsPageLoaded)
            {
                // Neuaufbau oder Ersatzanzeige: Die Meldung „bereit“ ginge verloren, das
                // Fenster läge unbemerkt hinter dem Hauptfenster. Wie geschlossen; die nächste Flanke fragt neu.
                _windowPolicy.Closed();
                _log.Info("Agentenfenster nicht automatisch geöffnet: Hauptseite nicht geladen.");
                return;
            }
            if (_startup.Hooks is not { HooksActive: true } hooks)
            {
                _windowPolicy.Closed();
                return;
            }
            var screens = ScreenList.Query();
            // Sichtbarer Rahmen: „neben“ teilt genau die sichtbare Fläche des
            // Hauptfensters, die neuen Rechtecke bekommen den Rand danach wieder dazu (WindowPosition.OuterRect). Im Rahmen
            // der Zentrale dessen Rechteck.
            var mainRect = FramedRect() ?? WindowPosition.FrameBounds(_hwnd) ?? ScreenList.WindowRect(_hwnd) ?? MainWindowRectFallback();
            var layout = AgentWindowLayout.Choose(new AutoLayoutInput(
                screens, mainRect, WindowState == WindowState.Maximized, WindowState == WindowState.Minimized,
                entries ?? [], Environment.ProcessId, _config.MonitorSingleScreen, _config.MonitorScreen));
            switch (layout.Kind)
            {
                case AutoLayoutKind.None:
                    _windowPolicy.Closed();   // wie geschlossen; die nächste Flanke fragt neu (eine Zeile je Flanke)
                    _log.Info($"Agentenfenster nicht automatisch geöffnet: {layout.Rule}.");
                    return;
                case AutoLayoutKind.Beside:
                    OpenBeside(hooks, layout, screens, entries, target, reason);
                    return;
                default:
                    ShowAutomatic(hooks, layout, screens, entries, target, reason);
                    return;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster nicht automatisch geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            _windowPolicy.Closed();
        }
    }

    /// <summary>
    /// „Neben dem Cockpit“: Hauptfenster ohne Aktivieren auf
    /// <see cref="AutoLayout.MainRect"/> setzen (<see cref="BesideArrangement.Begin"/>; ein wartendes „maximiert“ eines
    /// früheren „neben“ gibt seinen ursprünglichen Zustand weiter), dann das Agentenfenster rechts daneben
    /// (<see cref="ShowAutomatic"/>). Gelingt das Schmalersetzen nicht: nicht öffnen (<c>Closed()</c>, die nächste Flanke
    /// fragt neu). Kommt das Fenster nicht, sofort zurückstellen. Wirft nie (Aufrufer fängt).
    /// </summary>
    private void OpenBeside(HookSession hooks, AutoLayout layout, IReadOnlyList<ScreenInfo> screens,
                            IReadOnlyList<CockpitEntry>? entries, string? runKey, string? reason)
    {
        var previous = _maximizeLater;
        _maximizeLater = null;
        // Im Rahmen der Zentrale eine eigene Lage: unter Own, löst nicht.
        if (layout.MainRect is not { } mainRect
            || OwnMainPlacement(() => BesideArrangement.Begin(_hwnd, mainRect, _log, previous)) is not { } beside)
        {
            _maximizeLater = previous;   // nichts geändert: ein wartendes „maximiert“ gilt weiter
            _windowPolicy.Closed();
            _log.Info("Agentenfenster nicht automatisch geöffnet: Cockpit nicht schmaler gesetzt.");
            return;
        }
        _beside = beside;
        _frameMaximizeLater = null;   // ein nach dem Lösen wartendes „maximiert“ verfällt
        if (!ShowAutomatic(hooks, layout, screens, entries, runKey, reason) && ReferenceEquals(_beside, beside))
            RestoreBeside();   // Fenster kam nicht bis zu seinem Closed (etwa Fehler im Konstruktor)
    }

    private void RestoreBeside()
    {
        var beside = _beside;
        _beside = null;
        _besideWindow = null;
        if (beside is null || _closeState != CloseState.Open || _closed || _hwnd == 0) return;
        OwnMainPlacement(() => beside.RestoreIfUnchanged(_hwnd, _log));   // im Rahmen eigene Lage
        if (beside.MaximizePending)
            _maximizeLater = beside;
    }

    /// <summary>
    /// Agentenfenster ohne Aktivieren öffnen: <c>AgentWindow(…, automatic: true)</c>
    /// mit dem Rechteck aus <paramref name="layout"/> (nie maximiert), Ziel = Lauf, git, Ereignisse, dann
    /// <see cref="AgentWindow.ShowWithoutActivation"/>, <c>Opened(true)</c>, Protokoll, auf einem freien
    /// Bildschirm dessen Bounds in die Registry und die Spalte für das Nachrücken; bei Hintergrund danach
    /// <see cref="NotificationPolicy.WindowReady"/>. Bei „neben“ gilt das Fenster als das, das „neben“ kam
    /// (<c>_besideWindow</c>). Ein Fehler schließt das neue Fenster, dann <c>Closed()</c>; false.
    /// </summary>
    private bool ShowAutomatic(HookSession hooks, AutoLayout layout, IReadOnlyList<ScreenInfo> screens,
                               IReadOnlyList<CockpitEntry>? entries, string? runKey, string? reason)
    {
        var rect = layout.AgentRect;
        var placement = new WindowPlacement(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, false);
        var background = layout.Kind == AutoLayoutKind.Background;
        AgentWindow? window = null;
        try
        {
            var foreground = WindowPosition.Foreground();
            AgentWindow? created = null;
            created = new AgentWindow(hooks.Tracker, _history, _config, _startup.WorkingDirectory, placement, _log, _files, _startup.Guide,
                                      ShowInMain, () => OnAgentWindowReady(created), automatic: true,
                                      showArtifact: ShowArtifactLinkFromSideWindow);
            window = created;
            created.ShowTarget(runKey, null);   // gemerkt bis zum Handschlag; ohne Lauf kein Ziel
            if (_git is { } git)
                created.SendGit(HostMessages.Git(git.Current));
            created.Closed += (_, _) => OnAgentWindowClosed(created);
            created.Activated += (_, _) =>
            {
                PostUpdateGitActive();
                PostRemoveWindowToast();   // aktiv geworden, gleich wie (Taskleiste, Alt+Tab, Klick, Toast, Knopf)
            };
            created.Deactivated += (_, _) => PostUpdateGitActive();
            created.UserMovedOrResized += reason => OnAgentWindowMoved(created, reason);
            _agentWindow = created;
            if (layout.Kind == AutoLayoutKind.Beside)
                _besideWindow = created;   // sein Schließen stellt das Hauptfenster zurück
            created.ShowWithoutActivation(background ? _hwnd : 0, fitFrame: !background);
            _windowPolicy.Opened(automatic: true);
            _log.Info($"Agentenfenster automatisch geöffnet: {layout.Rule}, {ReasonText(reason)}.");
            if (WindowPosition.Foreground() != foreground)
                _log.Warn("Agentenfenster: Das Vordergrundfenster wechselte beim automatischen Öffnen.");
            if (layout.Kind == AutoLayoutKind.FreeScreen && AgentWindowLayout.ScreenOf(screens, rect) is { } screen)
            {
                _autoScreen = screen.Bounds;   // nimmt an den Spalten teil, bis es „von Hand“ wird oder schließt
                var column = AgentWindowLayout.ColumnOn(screen, entries ?? [], Environment.ProcessId);
                _autoColumn = (column.Index, column.Count);
                _lastColumnCheck = Environment.TickCount64;
                QueueRegistryUpdate(null);
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster nicht automatisch geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            CloseFailedAgentWindow(window);
            _windowPolicy.Closed();
            return false;
        }
        if (background)
            ReportWindowReady(hooks, runKey);
        return true;
    }

    /// <summary>„Agentenfenster bereit“ nach dem Öffnen im Hintergrund: im Vordergrund ein Hinweis, sonst
    /// der Toast <c>window</c> (<see cref="NotificationPolicy.WindowReady"/>, ausgeführt wie im Takt). Nur bei geladener
    /// Seite (Hinweise gehen an sie). Aktiviert nichts; wirft nie.</summary>
    private void ReportWindowReady(HookSession hooks, string? runKey)
    {
        try
        {
            if (!_host.IsPageLoaded || _sink is not { } sink) return;
            ExecuteNotifications(_notifications.WindowReady(_counts?.Active ?? 0, runKey, NotificationContextNow(hooks)), sink);
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster: Meldung „bereit“ gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>close der Policy: das automatisch geöffnete Fenster schließen, Protokoll, Registry aktualisieren. Wirft nie (Fehler im Takt-try).</summary>
    private void AutoClose()
    {
        if (_agentWindow is not { } window)
        {
            _windowPolicy.Closed();
            return;
        }
        _agentWindowClosingSelf = window;
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            _log.Error($"Agentenfenster nicht automatisch geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        if (ReferenceEquals(_agentWindow, window))
        {
            _agentWindowClosingSelf = null;
            return;
        }
        _log.Info("Agentenfenster automatisch geschlossen.");
        QueueRegistryUpdate(null);
    }

    private void OnAgentWindowMoved(AgentWindow window, string reason)
    {
        if (!ReferenceEquals(_agentWindow, window) || _closed || _windowPolicy.Mode != AgentWindowMode.AutoOpen) return;
        MakeAgentWindowManual(reason);
    }

    /// <summary>Das automatisch geöffnete Agentenfenster wurde aktiv (Activated, während WM_ACTIVATE): Toast
    /// „Agentenfenster bereit“ (Tag <c>window</c>) danach über den Dispatcher aus der Mitteilungszentrale. Ohne gezeigten Toast ruft ToastService kein WinRT. Wirft nie.</summary>
    private void PostRemoveWindowToast()
    {
        try
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_closed)
                    _toasts.Remove(ToastTags.Window);
            }));
        }
        catch (Exception ex)
        {
            _log.Warn($"Agentenfenster: Toast „bereit“ nicht entfernt ({ex.GetType().Name}).");
        }
    }

    /// <summary>Automatisch offen → von Hand offen: schließt nie mehr selbst, nimmt an den Spalten nicht mehr teil.</summary>
    private void MakeAgentWindowManual(string reason)
    {
        _windowPolicy.MadeManual();
        _log.Info($"Agentenfenster gilt jetzt als von Hand geöffnet ({reason}).");
        if (_autoScreen is not null)
        {
            _autoScreen = null;
            QueueRegistryUpdate(null);
        }
    }

    /// <summary>Grund des automatischen Öffnens fürs Protokoll (nur feste Texte und Zahlen).</summary>
    private string ReasonText(string? reason) => reason switch
    {
        AutomationDecision.WorkflowReason => "neuer Workflow-Lauf",
        AutomationDecision.ThresholdReason => $"{_counts?.Active ?? 0} Agenten aktiv (Schwelle {_config.MonitorThresholdAgents})", // de: Protokoll
        _ => "ohne Grund",
    };

    /// <summary>
    /// Eigenen Eintrag in agent-windows.json aktualisieren (Bildschirm des Hauptfensters, freier Bildschirm des
    /// Auto-Fensters): Eintrag hier auf dem UI-Thread, <see cref="AgentWindowRegistry.Update"/> auf dem Thread-Pool, nacheinander in der Reihenfolge der Aufrufe;
    /// <paramref name="then"/> bekommt die Einträge (null = nicht erreichbar) über den Dispatcher. false nach dem
    /// Beenden (dann kein Aufruf und kein Rückruf). Wirft nie.
    /// </summary>
    private bool QueueRegistryUpdate(Action<IReadOnlyList<CockpitEntry>?>? then)
    {
        if (_registryStopped) return false;
        var own = CurrentEntry(ScreenList.Query());
        var path = AgentWindowRegistry.DefaultPath;
        var log = _log;
        var dispatcher = Dispatcher;
        _registryQueue = _registryQueue.ContinueWith(_ =>
        {
            IReadOnlyList<CockpitEntry>? entries = null;
            try
            {
                entries = AgentWindowRegistry.Update(path, own, AgentWindowRegistry.IsAlive, RegistryMutexWait);
                if (entries is null)
                    log.Warn("Registry der Agentenfenster (agent-windows.json) nicht erreichbar; das Cockpit gilt als allein.");
            }
            catch (Exception ex)
            {
                log.Error($"Registry der Agentenfenster nicht aktualisiert: {ex.GetType().Name}\n{ex.StackTrace}");
            }
            if (then is null) return;
            try
            {
                dispatcher.BeginInvoke(new Action(() => then(entries)));
            }
            catch (Exception ex)
            {
                log.Warn($"Registry der Agentenfenster: Ergebnis nicht zugestellt ({ex.GetType().Name}).");
            }
        }, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
        return true;
    }

    /// <summary>Eigenen Eintrag beim Beenden entfernen: Thread-Pool, ohne Warten, nach allen offenen Aufrufen; danach kein
    /// Update mehr. Wirft nie.</summary>
    private void QueueRegistryRemove()
    {
        if (_registryStopped) return;
        _registryStopped = true;
        var path = AgentWindowRegistry.DefaultPath;
        var pid = Environment.ProcessId;
        var log = _log;
        _registryQueue = _registryQueue.ContinueWith(_ =>
        {
            try
            {
                AgentWindowRegistry.Remove(path, pid, RegistryMutexWait);
            }
            catch (Exception ex)
            {
                log.Error($"Registry der Agentenfenster: Eintrag nicht entfernt: {ex.GetType().Name}\n{ex.StackTrace}");
            }
        }, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
    }

    /// <summary>Eigener Eintrag (UI-Thread): Bildschirm des Hauptfensters über <see cref="AgentWindowLayout.ScreenOf"/>
    /// (minimiert ohne Schnitt: der zuletzt bekannte, sonst der Hauptbildschirm), freier Bildschirm des Auto-Fensters.</summary>
    private CockpitEntry CurrentEntry(IReadOnlyList<ScreenInfo> screens)
    {
        if (ScreenList.WindowRect(_hwnd) is { } rect && AgentWindowLayout.ScreenOf(screens, rect) is { } screen)
            _mainScreen = screen.Bounds;
        var main = _mainScreen
                   ?? screens.FirstOrDefault(s => s.Primary)?.Bounds
                   ?? (screens.Count > 0 ? screens[0].Bounds : default);
        return new CockpitEntry(Environment.ProcessId, _processStarted, main, _autoScreen);
    }

    /// <summary>Startzeit dieses Prozesses in UTC (wie <see cref="AgentWindowRegistry.IsAlive"/> sie prüft); nicht lesbar →
    /// jetzt.</summary>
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

    private void OnRuntimeDownloadClick(object sender, RoutedEventArgs e) =>
        ShellActions.OpenInBrowser(UrlPolicy.Classify(WebView2DownloadUrl), _log);

    bool IRouterWindow.IsClosing => _closeState != CloseState.Open;

    void IRouterWindow.CloseWindow() =>
        // Über den Dispatcher: Die Nachricht kommt aus einem WebView2-Ereignis, und Schließen baut das WebView2 ab.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_closed) Close();
        }));

    void IRouterWindow.OpenDevTools() => _host.OpenDevTools();

    void IRouterWindow.SetTerminalTitle(string title)
    {
        if (_closed) return;
        _terminalTitle = title;
        UpdateTitle();
    }

    void IRouterWindow.FlashIfInactive()
    {
        if (_closeState == CloseState.Open && !IsActive && _hwnd != 0)
            TaskbarFlash.Flash(_hwnd);
    }

    nint IRouterWindow.FocusKeyboardLayout => FocusKeyboardLayout.Query(_hwnd);

    void IRouterWindow.SetTheme(string theme)
    {
        if (_closeState != CloseState.Open || _closed)
        {
            _log.Info($"Farbschema-Wahl ignoriert ({theme}): Das Fenster schließt gerade.");
            return;
        }
        _log.Info($"Farbschema gewählt ({theme}).");
        // Kein Zustand neben _config: Der Neuladen nach dem Speichern findet dieselbe Konfiguration und tut nichts.
        _config = _config with { Theme = theme };
        ApplyTheme();
        _agentWindow?.ApplyConfig(_config);   // Titelleiste und config an seine Seite; wirft nie
        _archiveWindow?.ApplyConfig(_config); // Thema, config und Ablageorte an seine Seite; wirft nie
        _tasksWindow?.ApplyConfig(_config);   // Titelleiste und config; wirft nie
        ForEachPreviewWindow("Farbschema", window => window.ApplyConfig(_config));   // Titelleiste und config
        _usageWindow?.ApplyConfig(_config);   // Titelleiste und config; wirft nie
        _artifactWindow?.ApplyConfig(_config);   // Titelleiste und config (Fenster der Anzeige claude.ai, Stufe B); wirft nie
        _archive.ApplyConfig(_config);        // archive.* wirkt sofort (neue Orte, an/aus); wirft nie, wartet nicht
        if (_sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Config(_config));   // ohne die Warnungen: an der Datei hat sich noch nichts geändert
        // Auch bei gleichem Wert: Eine gescheiterte Wahl lässt sich so wiederholen.
        _themeSaves.Request(theme);
    }

    void IRouterWindow.OpenAgentWindow(string? runKey, string? agentId, string? frame) =>
        // Hier nur Ziel und Merker (UI-Thread, im Ereignis des WebView2); das Fenster entsteht erst nach dem Loslassen der
        // Eingabetaste über den Dispatcher. Die Bedingungen prüft OpenOrFocusAgentWindow erst dann.
        RequestAgentWindow(runKey, agentId, frame);

    void IRouterWindow.OpenArchiveWindow() =>
        // Wie beim Agentenfenster: nie im Ereignis des WebView2, erst nach dem Loslassen der Eingabetaste.
        _ = WaitThenOpenArchiveWindowAsync();

    private async Task WaitThenOpenArchiveWindowAsync()
    {
        try
        {
            await Task.Run(() => HeldKeys.WaitForEnterRelease("Archiv", _log)).ConfigureAwait(false); // de: Protokoll
        }
        catch (Exception ex)
        {
            _log.Warn($"Archivfenster: Warten auf das Loslassen der Eingabetaste gescheitert ({ex.GetType().Name}).");
        }
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(OpenOrFocusArchiveWindow));
        }
        catch (Exception ex)
        {
            _log.Warn($"Archivfenster: Öffnen nicht mehr möglich ({ex.GetType().Name}).");
        }
    }

    /// <summary>Archivfenster öffnen bzw. nach vorn holen: offen → BringToFront; sonst Platz aus
    /// AgentWindowPlacement.Choose mit der eigenen Lage dieser Sitzung bzw. archive-window.json (Bildschirm ohne
    /// Hauptfenster, sonst neben ihm), neues Fenster, aktiviert gezeigt, Übernahme angestoßen. Wirft nie.</summary>
    private void OpenOrFocusArchiveWindow()
    {
        if (_closeState != CloseState.Open || _closed) return;
        if (_archiveWindow is { } open)
        {
            open.BringToFront();
            return;
        }
        var archive = _archive;
        ArchiveWindow? created = null;
        try
        {
            var mainRect = WindowPosition.FrameBounds(_hwnd) ?? ScreenList.WindowRect(_hwnd) ?? MainWindowRectFallback();
            var (placement, rule) = AgentWindowPlacement.Choose(
                _sessionArchivePlacement ?? WindowPlacementStore.Load(WindowPlacementStore.DefaultArchiveWindowPath, _log),
                ScreenList.Query(), mainRect);
            // der Dienst ist Quelle und Werkzeuge, Lage archive-window.json (Verhalten gleich).
            created = new ArchiveWindow(archive, archive, _config, placement, _log, _files, _folderName, WindowPlacementStore.DefaultArchiveWindowPath,
                                        () => OnArchiveWindowReady(created));
            var window = created;
            created.Closed += (_, _) => OnArchiveWindowClosed(window);
            _archiveWindow = created;
            created.ShowByHand();
            archive.RequestSync();    // beim Öffnen des Archivfensters übernehmen
            _log.Info($"Archivfenster geöffnet: {rule}, {placement.Left},{placement.Top} {placement.Width}×{placement.Height}{(placement.Maximized ? ", maximiert" : "")}.");
        }
        catch (Exception ex)
        {
            _log.Error($"Archivfenster nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            if (created is not null)
            {
                if (ReferenceEquals(_archiveWindow, created)) _archiveWindow = null;
                try
                {
                    created.Close();
                }
                catch (Exception closeEx)
                {
                    _log.Warn($"Archivfenster nach einem Fehler nicht geschlossen ({closeEx.GetType().Name}).");
                }
            }
        }
    }

    /// <summary>Erster Handschlag des Archivfensters: Hauptseite bekommt archive-window { open: true }. Wirft nie.</summary>
    private void OnArchiveWindowReady(ArchiveWindow? window)
    {
        try
        {
            if (window is null || !ReferenceEquals(_archiveWindow, window) || _closed) return;
            _archiveWindowShown = true;
            if (_host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.ArchiveWindowState(true));
        }
        catch (Exception ex)
        {
            _log.Error($"Archivfenster: Meldung „offen“ an die Hauptseite gescheitert: {ex.GetType().Name}");
        }
    }

    /// <summary>Closed des Archivfensters: eigene Lage dieser Sitzung, abmelden, Hauptseite bekommt archive-window { open: false }. Wirft nie.</summary>
    private void OnArchiveWindowClosed(ArchiveWindow window)
    {
        try
        {
            if (window.ClosedPlacement is { } placement && !window.ClosedAfterError && _closeState == CloseState.Open && !_closed)
                _sessionArchivePlacement = placement;
            if (ReferenceEquals(_archiveWindow, window))
            {
                _archiveWindow = null;
                _archiveWindowShown = false;
            }
            if (!_closed && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.ArchiveWindowState(false));
        }
        catch (Exception ex)
        {
            _log.Error($"Archivfenster: Abmelden nach dem Schließen gescheitert: {ex.GetType().Name}");
        }
    }

    /// <summary>Das Archivfenster vor dem eigenen Schließen schließen. Wirft nie.</summary>
    private void CloseArchiveWindow()
    {
        if (_archiveWindow is not { } window) return;
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            _log.Error($"Archivfenster nicht geschlossen: {ex.GetType().Name}");
        }
    }

    /// <summary>Archivdienst nach der Konfiguration (Kopf, „Agenten-Archiv“): Quelle, ungültige Quelle, Standardort aus StartupState, ob er ihn selbst einrichten darf und der Platz aus der Prüf-Option, lebende Sitzung
    /// des Trackers; Start sofort.</summary>
    private ArchiveService CreateArchiveService(StartupState startup, FileLog log)
    {
        var projects = ClaudeHome.ProjectsDir(startup.ArchiveSource, Environment.GetEnvironmentVariable);
        // Ungültig oder nicht vorhanden prüft der Dienst. Die lebende Sitzung ohne Sperre: der Wert, den der
        // UI-Thread im Agenten-Takt aus dem Tracker liest.
        var service = new ArchiveService(() => _config, projects, log, TimeProvider.System, startup.ArchiveDefaultFolder,
            startup.ArchiveAutoDefault, startup.ArchiveDefaultFreeBytes, startup.ArchiveSource)
        {
            LiveSessions = () => Volatile.Read(ref _archiveLiveSession) is { } id ? [id] : [],
        };
        service.StatusChanged += OnArchiveStatus;
        service.Start();
        return service;
    }

    // Thread-Pool (Ausgang des Archivdienstes): zuerst das Warnsymbol und der Raum für die Statusdatei (je nur bei einer Änderung,
    // MainWindow.ArchiveFolder.cs bzw. MainWindow.Central.cs), dann nur weiterreichen, wenn ein noch nicht gezeigter Hinweis ansteht
    // (sonst kein Dispatcher).
    private void OnArchiveStatus(ArchiveStatus status)
    {
        OfferArchiveAlert(status);   // archive-alert; wirft nie
        OfferArchiveRoomForCentral(status);   // archiveRoom der Statusdatei; wirft nie
        var banners = ArchiveSchedule.Banners(status);
        if (banners.Count == 0) return;
        lock (_archiveBannerGate)
        {
            if (banners.All(b => _archiveBannersShown.Contains(b.Key))) return;
        }
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() => ShowArchiveBanners(status)));
        }
        catch (Exception ex)
        {
            _log.Warn($"Archiv: Hinweis nicht weitergereicht ({ex.GetType().Name}).");
        }
    }

    /// <summary>UI-Thread: Hinweise des Archivs an die Hinweisleiste, je Schlüssel einmal je Sitzung; ohne geladene Seite
    /// später (SendHandshake). Der Hinweis „room“ trägt den Knopf „Ordner wählen …“ (banner-action archive-folder,
    /// data default; MainWindow.ArchiveFolder.cs).</summary>
    private void ShowArchiveBanners(ArchiveStatus status)
    {
        if (_closed || _closeState != CloseState.Open || _sink is not { } sink || !_host.IsPageLoaded) return;
        foreach (var banner in ArchiveSchedule.Banners(status))
        {
            lock (_archiveBannerGate)
            {
                if (!_archiveBannersShown.Add(banner.Key)) continue;
            }
            sink.Send(banner.ChooseFolder
                ? HostMessages.Banner(banner.Level, banner.Text,
                    actions: [new BannerAction(BannerActions.ArchiveFolder, HostTexts.ArchiveChooseFolderAction, "default")])
                : HostMessages.Banner(banner.Level, banner.Text));
            _log.Info($"Archiv: Hinweis „{banner.Key}“ gezeigt.");
        }
    }

    void IRouterWindow.OnProgramStatus(string data)
    {
        // Nur solange Claude läuft: Die letzte Ausgabe erreicht die Seite erst nach dem Zurücksetzen beim Ende (Ausgabe mit
        // Priorität Background, das Ende mit Normal); ein „working“ darin bliebe sonst nach einem Absturz stehen.
        if (_closed || !ClaudeRunning) return;
        if (ProgramStatus.Parse(data) is not { } status)
        {
            _programStatusDiscarded++;
            return;
        }
        if (!_programStatusLogged)
        {
            _programStatusLogged = true;
            _log.Info($"OSC 7501: erste Meldung (Zustand {status.State.ToString().ToLowerInvariant()}).");
        }
        _mainStatus.OnProgramStatus(status, DateTimeOffset.Now);   // dieselbe Uhr wie AttentionItem.Since (Tracker)
        // Statusdatei: worauf die Wurzel wartet, solange sie blocked meldet; clear und andere Zustände
        // heben es auf, Meldungen mit id (Hintergrundaufgaben) ändern nichts (wie MainStatusTracker).
        if (!status.HasId)
            _programWaitKind = status.State == ProgramState.Blocked ? status.Kind : null;
        RefreshMainStatus();   // sofort, nicht erst im Takt
    }

    void IRouterWindow.ClaudeRestarting()
    {
        ClaudeRunning = false;   // bis der neue Prozess gestartet ist (OnClaudeStarted); scheitert der Start, bleibt es so
        _claudeEndShown = false; // Statusdatei: die Ende-Anzeige geht weg; scheitert der Start, EndSent
        ResetMainStatus();       // ruft RefreshMainStatus
        _startup.Hooks?.RewriteSettingsForRestart(_config.TerminalFocusView);   // Fokus-Ansicht wie im Menü gewählt; wirft nie
        _startup.Hooks?.WriteMcpConfig();   // nur mit angehängtem Server; wirft nie
    }
}
