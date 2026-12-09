// WebViewHost.cs – richtet ein WebView2 des Cockpits ein (Hauptfenster und Agentenfenster) und nimmt die Nachrichten der
//                 Oberfläche an
// Stand: 2026-12-05
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Texts;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App.Hosting;

internal sealed class WebViewHost
{
    // Eine Umgebung je Prozess (Kopf); nur auf dem UI-Thread gelesen und gesetzt.
    private static Task<CoreWebView2Environment>? s_environment;

    // Abo auf BrowserProcessExited der gemerkten Umgebung (Kopf, „Absturz des Browserprozesses“); nur auf dem UI-Thread.
    private static EnvironmentWatch? s_watch;

    private readonly WebView2 _control;
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly string _startPage;
    private readonly string _logPrefix;
    private readonly Action<Exception>? _handlerFailed;
    private readonly RendererRecovery _recovery = new();
    private CoreWebView2? _core;
    private DispatcherTimer? _reloadRetry;
    private bool _closed;
    /// <summary><see cref="InitializeAsync"/> wartet auf <c>EnsureCoreWebView2Async</c>: <see cref="Close"/> schiebt die
    /// Freigabe bis zu dessen Ende auf.</summary>
    private bool _initializing;

    /// <param name="startPage">Startseite unter https://cockpit.example/ (sonst <see cref="ArgumentException"/>).</param>
    /// <param name="logPrefix">Vorsatz der eigenen Protokollzeilen (leer für das Hauptfenster).</param>
    /// <param name="handlerFailed">Fehlerbehandlung der Ereignis-Handler dieses Fensters (Kopf, „Regeln“); null = neu
    /// auf den Dispatcher werfen (Hauptfenster). Läuft auf dem UI-Thread im Ereignis; darf nicht werfen.</param>
    public WebViewHost(WebView2 control, Dispatcher dispatcher, FileLog log, string startPage, string logPrefix = "",
                       Action<Exception>? handlerFailed = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(log);
        if (!CockpitOrigin.IsInternal(startPage))
            throw new ArgumentException("Die Startseite muss unter https://cockpit.example/ liegen.", nameof(startPage));
        _control = control;
        _dispatcher = dispatcher;
        _log = log;
        _startPage = startPage;
        _logPrefix = logPrefix ?? "";
        _handlerFailed = handlerFailed;
    }

    /// <summary>Datenordner des WebView2 (<c>%LOCALAPPDATA%\ClaudeCockpit\WebView2</c>).</summary>
    public static string UserDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "WebView2");

    /// <summary>Ordner der Oberfläche neben der Programmdatei.</summary>
    public static string ContentFolder => Path.Combine(AppContext.BaseDirectory, "wwwroot");

    /// <summary>Das eingerichtete WebView2; erst nach <see cref="InitializeAsync"/>, nicht nach <see cref="Close"/>.</summary>
    public CoreWebView2 Core => _core ?? throw new InvalidOperationException("Das WebView2 ist nicht eingerichtet.");

    /// <summary>Die Seite ist geladen (erfolgreiches NavigationCompleted) und noch nicht durch eine neue ersetzt.</summary>
    public bool IsPageLoaded { get; private set; }

    /// <summary>Gültige Nachricht der Oberfläche; die Ereignisargumente tragen z. B. die Dateien von drop-files.</summary>
    public event Action<WebMessage, CoreWebView2WebMessageReceivedEventArgs>? MessageReceived;

    /// <summary>Seite geladen (bei jedem erfolgreichen Laden, auch nach einem Neuladen).</summary>
    public event Action? PageLoaded;

    /// <summary>Eine zugelassene Navigation der Seite beginnt; die bisherige Seite ist ab jetzt weg.</summary>
    public event Action? PageUnloading;

    /// <summary>
    /// Der Browserprozess der gemeinsamen Umgebung ist abgestürzt (<c>BrowserProcessExitKind.Failed</c>; Kopf, „Absturz
    /// des Browserprozesses“): höchstens einmal je Umgebung, auf dem Dispatcher des UI-Threads, nie im Ereignis des
    /// WebView2 selbst; nicht mehr nach <see cref="ResetSharedEnvironment"/>. Das normale Ende (<c>Normal</c>) meldet es
    /// nicht. Abonnenten dürfen nicht werfen (sonst <c>DispatcherUnhandledException</c>, Ende des Cockpits).
    /// </summary>
    public static event Action? BrowserProcessExited;

    /// <summary>
    /// Verwirft die gemeinsame Umgebung für einen Neuaufbau nach einem Absturz: meldet das Abo auf ihr
    /// <c>BrowserProcessExited</c> ab und vergisst sie; das nächste <see cref="InitializeAsync"/> legt eine neue an (mit
    /// demselben Datenordner). Die WebView2 der alten Umgebung schließen die Fenster selbst (<see cref="Close"/>). Nur auf
    /// dem UI-Thread; wirft nie.
    /// </summary>
    public static void ResetSharedEnvironment()
    {
        var watch = s_watch;
        s_watch = null;
        s_environment = null;
        watch?.Stop();
    }

    /// <summary>
    /// Holt die gemeinsame Umgebung (legt sie beim ersten Mal an) und richtet das WebView2 ein; navigiert noch nicht.
    /// </summary>
    /// <exception cref="WebView2RuntimeNotFoundException">wenn die WebView2-Runtime fehlt.</exception>
    /// <exception cref="ObjectDisposedException">wenn <see cref="Close"/> vor oder während des Einrichtens kam.</exception>
    public async Task InitializeAsync(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        ObjectDisposedException.ThrowIf(_closed, this);
        var environment = await SharedEnvironmentAsync();
        ObjectDisposedException.ThrowIf(_closed, this);
        // Während des Einrichtens gibt Close das WebView2 nicht frei (Kopf, „Close“): Ein Dispose jetzt fände noch keinen
        // Controller, und das Paket setzte den danach fertigen trotzdem und schlösse ihn nie.
        _initializing = true;
        try
        {
            await _control.EnsureCoreWebView2Async(environment);
        }
        finally
        {
            _initializing = false;
            if (_closed) DisposeControl();   // Close kam während des Einrichtens: jetzt freigeben, schließt den Controller
        }
        ObjectDisposedException.ThrowIf(_closed, this);
        var core = _control.CoreWebView2;

        var settings = core.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false; // sonst schluckt der Browser Strg+F, Strg+P, F5 …
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.AreDevToolsEnabled = config.DevTools;
        // SmartScreen aus: Das Cockpit lädt nur https://cockpit.example/, externe Links gehen an den
        // Browser des Systems; die Prüfung fragte sonst einen Dienst im Netz ab.
        settings.IsReputationCheckingRequired = false;
        // Wischgesten aus: Zusammenziehen der Finger vergrößerte die Seite und schnitte das Terminal ab
        // (SDK-Doku: „content outside of the viewport isn't visible … can't reach this content using mouse“), Wischen
        // navigierte zurück. Beides ist standardmäßig an.
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;

        if (!Directory.Exists(ContentFolder))
            _log.Error($"{_logPrefix}Ordner der Oberfläche fehlt: „{ContentFolder}“.");
        core.SetVirtualHostNameToFolderMapping(CockpitOrigin.HostName, ContentFolder, CoreWebView2HostResourceAccessKind.DenyCors);

        // Methoden statt Lambdas: Close meldet genau diese Handler wieder ab.
        core.NavigationStarting += HandleNavigationStarting;
        core.FrameNavigationStarting += HandleFrameNavigationStarting;
        core.NavigationCompleted += HandleNavigationCompleted;
        core.NewWindowRequested += HandleNewWindowRequested;
        core.WebMessageReceived += HandleWebMessageReceived;
        core.ProcessFailed += HandleProcessFailed;
        _core = core;
    }

    /// <summary>Lädt die Startseite dieses Fensters mit der Query für Sprache und Formatprofil; nach <see cref="Close"/> wirkungslos.</summary>
    public void NavigateToStartPage()
    {
        if (_closed) return;
        Core.Navigate(CockpitOrigin.WithLocale(_startPage, LocaleQuery.Build(UiText.Language, FormatProfile.From(UiText.FormatCulture))));
    }

    /// <summary>Öffnet die Entwicklerwerkzeuge; nur mit Einstellung <c>devTools</c> (sonst wirkungslos), nicht nach
    /// <see cref="Close"/>.</summary>
    public void OpenDevTools()
    {
        if (_closed) return;
        if (Core.Settings.AreDevToolsEnabled)
            Core.OpenDevToolsWindow();
    }

    /// <summary>
    /// Abbau beim Schließen des Fensters (Kopf): Handler ab, Nachversuch aus, Ereignisse leer, WebView2 frei – während
    /// <c>EnsureCoreWebView2Async</c> erst nach dessen Ende (in <see cref="InitializeAsync"/>). Mehrfach aufrufbar, auch
    /// vor fertigem <see cref="InitializeAsync"/>; wirft nie.
    /// </summary>
    public void Close()
    {
        IsPageLoaded = false;
        if (_closed) return;
        _closed = true;
        MessageReceived = null;
        PageLoaded = null;
        PageUnloading = null;
        _reloadRetry?.Stop();
        _reloadRetry = null;

        if (_core is { } core)
        {
            _core = null;
            try
            {
                core.NavigationStarting -= HandleNavigationStarting;
                core.FrameNavigationStarting -= HandleFrameNavigationStarting;
                core.NavigationCompleted -= HandleNavigationCompleted;
                core.NewWindowRequested -= HandleNewWindowRequested;
                core.WebMessageReceived -= HandleWebMessageReceived;
                core.ProcessFailed -= HandleProcessFailed;
            }
            catch (Exception ex)
            {
                _log.Warn($"{_logPrefix}Handler des WebView2 nicht abgemeldet ({ex.GetType().Name}).");
            }
        }

        // Läuft EnsureCoreWebView2Async noch, gibt InitializeAsync das WebView2 nach dessen Ende frei (Kopf, „Close“).
        if (!_initializing) DisposeControl();
    }

    /// <summary>Gibt das WebView2 frei; schließt dabei einen schon gesetzten Controller. Wirft nie.</summary>
    private void DisposeControl()
    {
        try
        {
            _control.Dispose();
        }
        catch (Exception ex)
        {
            _log.Warn($"{_logPrefix}WebView2 nicht freigegeben ({ex.GetType().Name}).");
        }
    }

    /// <summary>Die gemeinsame Umgebung (Kopf); scheitert das Anlegen, wird der gemerkte Task verworfen.</summary>
    private async Task<CoreWebView2Environment> SharedEnvironmentAsync()
    {
        var task = s_environment;
        var created = task is null;
        if (task is null)
        {
            task = CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: UserDataFolder);
            s_environment = task;
        }
        try
        {
            var environment = await task;
            if (created)
            {
                _log.Info($"WebView2-Runtime {environment.BrowserVersionString}, Datenordner „{UserDataFolder}“.");
                // Nur die noch gemerkte Umgebung beobachten: Kam ResetSharedEnvironment während des Anlegens, gilt sie
                // nicht mehr als die gemeinsame, und ihr Ende darf keinen Neuaufbau auslösen.
                if (ReferenceEquals(s_environment, task))
                {
                    s_watch?.Stop();
                    s_watch = new EnvironmentWatch(environment, _dispatcher, _log);
                    s_watch.Start();
                }
            }
            return environment;
        }
        catch
        {
            if (ReferenceEquals(s_environment, task))
                s_environment = null; // das nächste Fenster versucht es neu
            throw;
        }
    }

    private void HandleNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e) =>
        Guard(() => OnNavigationStarting(e));

    private void HandleFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e) =>
        Guard(() => OnFrameNavigationStarting(e));

    private void HandleNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e) =>
        Guard(() => OnNavigationCompleted(e));

    private void HandleNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e) =>
        Guard(() => OnNewWindowRequested(e));

    private void HandleWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e) =>
        Guard(() => OnWebMessageReceived(e));

    private void HandleProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e) =>
        Guard(() => OnProcessFailed(e));

    private void OnNavigationStarting(CoreWebView2NavigationStartingEventArgs e)
    {
        if (!CockpitOrigin.IsInternal(e.Uri))
        {
            e.Cancel = true;
            _log.Warn($"{_logPrefix}Navigation zu einer fremden Adresse abgebrochen (nur https://cockpit.example/ ist erlaubt).");
            return;
        }
        IsPageLoaded = false;
        PageUnloading?.Invoke();
    }

    private void OnFrameNavigationStarting(CoreWebView2NavigationStartingEventArgs e)
    {
        if (CockpitOrigin.IsAllowedFrame(e.Uri)) return;
        e.Cancel = true;
        _log.Warn($"{_logPrefix}Navigation eines Frames zu einer fremden Adresse abgebrochen.");
    }

    private void OnNavigationCompleted(CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            _log.Warn($"{_logPrefix}Laden der Oberfläche nicht abgeschlossen ({e.WebErrorStatus}).");
            return;
        }
        if (_core is not { } core || !CockpitOrigin.IsInternal(core.Source))
            return;
        IsPageLoaded = true;
        PageLoaded?.Invoke();
    }

    private void OnNewWindowRequested(CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true; // kein neues Fenster; Links gehen über open-link und UrlPolicy
        _log.Warn($"{_logPrefix}Neues Fenster der Oberfläche verworfen.");
    }

    private void OnWebMessageReceived(CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var section = UiActivity.Enter(UiSections.PageMessage);
        if (!CockpitOrigin.IsInternal(e.Source))
        {
            _log.Warn($"{_logPrefix}Nachricht einer fremden Seite verworfen.");
            return;
        }

        string? json;
        try
        {
            json = e.TryGetWebMessageAsString();
        }
        catch (ArgumentException)
        {
            json = null; // kein Text (postMessage mit Objekt statt JSON-Text)
        }

        var message = WebMessageParser.Parse(json);
        if (message is null)
        {
            _log.Warn($"{_logPrefix}Unbekannte oder ungültige Nachricht der Oberfläche verworfen ({json?.Length ?? 0} Zeichen).");
            return;
        }
        using (UiActivity.Enter(UiSections.Message(WebMessageParser.TypeName(message))))
            MessageReceived?.Invoke(message, e);
    }

    private void OnProcessFailed(CoreWebView2ProcessFailedEventArgs e)
    {
        _log.Error($"{_logPrefix}WebView2-Prozess gescheitert: {e.ProcessFailedKind}, Grund {e.Reason}, Exit-Code {e.ExitCode}.");
        // Nur der Absturz des Renderers der Seite: Danach läuft kein Renderer mehr (das Fenster ist schwarz), Claude
        // liefe unsichtbar weiter. Ein hängender Renderer (RenderProcessUnresponsive) kann sich erholen; neu laden
        // verlöre dann grundlos den Bildschirminhalt, deshalb nur das Protokoll.
        if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited)
            return;
        var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (!_recovery.TryBeginReload(now))
        {
            ScheduleReloadRetry(_recovery.RemainingBlock(now));
            return;
        }
        _log.Info($"{_logPrefix}Renderer abgestürzt: Startseite wird neu geladen (Handschlag, keymap, ready wie nach einem Neuladen).");
        // Über den Dispatcher, nicht im Ereignis selbst; die Startseite statt Reload, damit das Ziel nicht davon abhängt,
        // was das WebView2 nach dem Absturz anzeigt. Nach Close wirkungslos (NavigateToStartPage prüft).
        _dispatcher.BeginInvoke(new Action(() => Guard(NavigateToStartPage)));
    }

    /// <summary>Genau ein Nachversuch nach Ablauf der Sperre; ein weiterer Absturz plant keinen zweiten.</summary>
    private void ScheduleReloadRetry(TimeSpan wait)
    {
        var seconds = (int)Math.Ceiling(wait.TotalSeconds);
        if (_reloadRetry is not null)
        {
            _log.Warn($"{_logPrefix}Oberfläche nicht sofort neu geladen: Ein Nachversuch ist schon geplant.");
            return;
        }
        _log.Warn($"{_logPrefix}Oberfläche nicht sofort neu geladen: Das letzte Neuladen nach einem Absturz liegt keine 30 s zurück; Nachversuch in {seconds} s.");
        // Der Konstruktor mit Rückruf startet den Zeitgeber (System.Windows.Threading.DispatcherTimer).
        _reloadRetry = new DispatcherTimer(wait, DispatcherPriority.Normal, (_, _) => Guard(RetryReload), _dispatcher);
    }

    private void RetryReload()
    {
        _reloadRetry?.Stop();
        _reloadRetry = null;
        if (_closed) return;
        if (!_recovery.TryBeginReload(TimeSpan.FromMilliseconds(Environment.TickCount64)))
            return; // kann nur bei einer zu früh feuernden Uhr passieren; der nächste Absturz plant neu
        _log.Info($"{_logPrefix}Nachversuch: Startseite wird neu geladen (Handschlag, keymap, ready wie nach einem Neuladen).");
        try
        {
            NavigateToStartPage();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            _log.Warn($"{_logPrefix}Nachversuch entfällt: Das WebView2 ist nicht mehr da ({ex.GetType().Name}).");
        }
    }

    private void Guard(Action handler)
    {
        try
        {
            handler();
        }
        catch (Exception ex)
        {
            if (_handlerFailed is { } report)
            {
                report(ex);   // Agentenfenster: Protokoll, nur dieses Fenster schließen
                return;
            }
            var captured = ExceptionDispatchInfo.Capture(ex);
            _dispatcher.BeginInvoke(new Action(captured.Throw));
        }
    }

    /// <summary>
    /// Abo auf <c>CoreWebView2Environment.BrowserProcessExited</c> einer Umgebung (Kopf, „Absturz des Browserprozesses“):
    /// protokolliert jedes Ende und meldet <c>Failed</c> höchstens einmal über <paramref name="dispatcher"/> (UI-Thread des
    /// Fensters, das die Umgebung angelegt hat) an <see cref="WebViewHost.BrowserProcessExited"/>, solange diese Umgebung
    /// noch die gemerkte ist. Wirft nie.
    /// </summary>
    private sealed class EnvironmentWatch(CoreWebView2Environment environment, Dispatcher dispatcher, FileLog log)
    {
        private bool _reported;
        private bool _stopped;

        public void Start()
        {
            try
            {
                environment.BrowserProcessExited += OnBrowserProcessExited;
            }
            catch (Exception ex)
            {
                log.Warn($"Ende des WebView2-Browserprozesses wird nicht beobachtet ({ex.GetType().Name}).");
            }
        }

        public void Stop()
        {
            if (_stopped) return;
            _stopped = true;
            try
            {
                environment.BrowserProcessExited -= OnBrowserProcessExited;
            }
            catch (Exception ex)
            {
                log.Warn($"Abo auf das Ende des WebView2-Browserprozesses nicht abgemeldet ({ex.GetType().Name}).");
            }
        }

        private void OnBrowserProcessExited(object? sender, CoreWebView2BrowserProcessExitedEventArgs e)
        {
            try
            {
                var kind = e.BrowserProcessExitKind;
                var message = $"WebView2-Browserprozess beendet: {kind}, Prozess {e.BrowserProcessId}.";
                if (kind != CoreWebView2BrowserProcessExitKind.Failed)
                {
                    log.Info(message);
                    return;
                }
                log.Error(message);
                if (_stopped || _reported) return;
                _reported = true;
                // Nie im Ereignis selbst abbauen: über den Dispatcher, und nur, wenn diese Umgebung bis dahin nicht
                // verworfen wurde (ResetSharedEnvironment).
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (ReferenceEquals(s_watch, this) && !_stopped)
                        WebViewHost.BrowserProcessExited?.Invoke();
                }));
            }
            catch (Exception ex)
            {
                log.Warn($"Ende des WebView2-Browserprozesses nicht ausgewertet ({ex.GetType().Name}).");
            }
        }
    }
}
