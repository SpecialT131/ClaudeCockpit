// SideWindow.cs
// Stand: 2026-12-06
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Windowing;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App;

internal sealed record SideWindowOptions(FileLog Log, string LogPrefix, string StartPage, CockpitConfig Config,
                                         WindowPlacement Placement, string PlacementPath, bool MaximizeRequested,
                                         string? ClosedLine);

public abstract class SideWindow : Window
{
    private const int WmWindowPosChanged = 0x0047;
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;

    private readonly string _startPage;
    private readonly string _placementPath;
    private readonly string? _closedLine;
    private readonly HashSet<string> _ignoredTypes = new(StringComparer.Ordinal);   // je Typ einmal ins Protokoll
    private readonly FailureLogGate _failures = new();   // die ersten drei, dann jeder hundertste; Schließen einmal sicher
    private readonly OwnerPlacementWatch _watch;

    // Steuerelement und Host sind austauschbar (Absturz des Browserprozesses): nur über diese Felder, nie über einen Namen
    // aus dem XAML. Gesetzt in InitializeWebView (Konstruktor der Ableitung). Nur UI-Thread.
    private Panel _container = null!;
    private WebView2 _webView = null!;
    private WebViewHost _host = null!;
    private bool _released;               // WebView2 nach einem Absturz abgebaut, der Neuaufbau steht aus
    private int _webViewGeneration;       // zählt jeden Abbau: ein Einrichten, das ein Abbau überholt hat, tut nichts mehr
    private int _rebuiltGeneration = -1;  // Abbau, zu dem der Neuaufbau schon begonnen hat (nie zweimal je Abbau)
    private HwndSource? _source;
    private WindowState _restoreState = WindowState.Normal;   // Zustand vor dem Minimieren (BringToFront)

    private protected SideWindow(SideWindowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Log = options.Log ?? throw new ArgumentNullException(nameof(options), "Ohne Protokoll.");
        Config = options.Config ?? throw new ArgumentNullException(nameof(options), "Ohne Konfiguration.");
        Placement = options.Placement ?? throw new ArgumentNullException(nameof(options), "Ohne Platz.");
        LogPrefix = options.LogPrefix;
        _startPage = options.StartPage;
        _placementPath = options.PlacementPath;
        _closedLine = options.ClosedLine;
        _watch = new OwnerPlacementWatch(new Probe(this), options.MaximizeRequested);
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/cockpit.ico", UriKind.Absolute));
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Activated += OnActivated;
        StateChanged += OnStateChanged;
        Closing += OnClosing;
        Closed += OnClosed;
    }

    // ── Für das Hauptfenster ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Das Fenster schließt bzw. schloss nach einem eigenen Fehler.</summary>
    internal bool ClosedAfterError { get; private set; }

    internal WindowPlacement? ClosedPlacement { get; private set; }

    /// <summary>Erstes Anzeigen von Hand (aktiviert): Show unter Own, danach über den Dispatcher (Background) das Ende der
    /// ersten Platzierung. Den Fokus legt FocusAfterActivation nach dem Aktivieren.</summary>
    internal virtual void ShowByHand()
    {
        Own(() =>
        {
            Show();
            return true;
        });
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Guarded("Prüfen des Platzes", EndPlacing))); // de: Protokoll
    }

    /// <summary>Erneutes Öffnen: aus „minimiert“ zurück und aktivieren (Fokus legt FocusAfterActivation; kein
    /// WebView.Focus() hier). Wirft nie: Ein Fehler schließt nur dieses Fenster.</summary>
    internal void BringToFront()
    {
        if (IsClosed) return;
        try
        {
            if (WindowState == WindowState.Minimized)
                WindowState = _restoreState;
            Activate();
        }
        catch (Exception ex)
        {
            FailAndClose("Nach-vorn-Holen", ex);
        }
    }

    /// <summary>Abbau nach einem Absturz des Browserprozesses (vor ResetSharedEnvironment): Das Fenster bleibt offen, bis
    /// zum Handschlag der neuen Seite sendet es nichts. Mehrfach aufrufbar; wirft nie.</summary>
    internal void ReleaseWebView()
    {
        if (IsClosed) return;
        _webViewGeneration++;
        _released = true;
        Ready = false;
        Guarded("Lösen der Senke", () => Sink?.Detach()); // de: Protokoll
        Guarded("Schließen des WebView2", _host.Close); // de: Protokoll
    }

    /// <summary>Neuaufbau im selben Fenster nach <see cref="ReleaseWebView"/>: neues WebView2 und neuer Host, Einrichten,
    /// dieselbe Senke, Startseite; die Seite meldet sich mit ihrem Handschlag („neu geladen“). Fokus nur bei aktivem
    /// Fenster, nie Activate. Ohne vorherigen Abbau oder schon begonnen: nichts. Scheitert er, schließt nur dieses Fenster.
    /// Wirft nie.</summary>
    internal async Task RebuildWebViewAsync()
    {
        if (IsClosed || !_released || _rebuiltGeneration == _webViewGeneration) return;
        var generation = _webViewGeneration;
        _rebuiltGeneration = generation;
        try
        {
            InstallWebView();
            var host = _host;
            await host.InitializeAsync(Config with { DevTools = false });
            if (IsClosed || generation != _webViewGeneration) return;
            AttachPage(host);
            _released = false;
            Log.Info($"{LogPrefix}Anzeige neu aufgebaut.");
            if (IsActive)
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Guarded("Fokus nach dem Neuaufbau", FocusAfterActivation))); // de: Protokoll
        }
        catch (Exception ex) when (IsClosed || generation != _webViewGeneration)
        {
            Log.Warn($"{LogPrefix}Neuaufbau der Anzeige abgebrochen ({ex.GetType().Name}).");
        }
        catch (Exception ex)
        {
            FailAndClose("Neuaufbau der Anzeige", ex); // de: Protokoll
        }
    }

    // ── Für die Ableitungen ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Protokoll des Hauptfensters.</summary>
    private protected FileLog Log { get; }

    /// <summary>Vorsatz der Protokollzeilen dieses Fensters.</summary>
    private protected string LogPrefix { get; }

    /// <summary>Aktuelle Konfiguration (<see cref="ReplaceConfig"/>).</summary>
    private protected CockpitConfig Config { get; private set; }

    /// <summary>Platz beim Öffnen.</summary>
    private protected WindowPlacement Placement { get; }

    /// <summary>Handle (ab SourceInitialized, sonst 0).</summary>
    private protected nint Hwnd { get; private set; }

    /// <summary>Senke der Seite (eine je Fenster, angelegt beim ersten AttachPage).</summary>
    private protected WebViewBridgeSink? Sink { get; private set; }

    /// <summary>Die Seite von jetzt hat ihren Handschlag geschickt (setzt die Ableitung; zurück beim Beginn jeder
    /// Navigation, beim Abbau und in Closed).</summary>
    private protected bool Ready { get; set; }

    /// <summary>Closed ist gelaufen.</summary>
    private protected bool IsClosed { get; private set; }

    /// <summary>Vom Einrichten bis zum Ende der ersten Platzierung.</summary>
    private protected bool Placing => _watch.Placing;

    /// <summary>Die modale Schleife läuft.</summary>
    private protected bool SizeMoving => _watch.SizeMove;

    private protected bool OwnerChanged => _watch.Changed;

    /// <summary>Erstes WebView2 in <paramref name="container"/> (WebViewContainer des XAML); einmal im Konstruktor der
    /// Ableitung nach InitializeComponent.</summary>
    private protected void InitializeWebView(Panel container)
    {
        ArgumentNullException.ThrowIfNull(container);
        _container = container;
        InstallWebView();
    }

    /// <summary>Neue Konfiguration übernehmen, bei anderem Thema Titelleiste und Hintergrund neu. Gibt die vorige zurück.</summary>
    private protected CockpitConfig ReplaceConfig(CockpitConfig config)
    {
        var previous = Config;
        Config = config;
        if (previous.Theme != config.Theme || previous.TerminalColorScheme != config.TerminalColorScheme)
            ApplyTheme(_webView);
        return previous;
    }

    /// <summary>Farben von Fenster und WebView2 vor der Seite. Wird bei
    /// jedem Setzen des Themas gelesen; darf nicht werfen.</summary>
    private protected virtual WindowBackdrop Backdrop => WindowBackdrop.For(Config.TerminalColorScheme);

    /// <summary>Nach jedem Setzen des Themas. Standard: nichts. Läuft auch im Konstruktor der Ableitung (InitializeWebView, nach
    /// InitializeComponent) und in Fensternachrichten; darf nicht werfen.</summary>
    private protected virtual void AfterThemeApplied(bool dark) { }

    /// <summary>Titelleiste und Hintergründe nach dem Thema der Konfiguration, mit <see cref="Backdrop"/>, dann
    /// <see cref="AfterThemeApplied"/>.</summary>
    private void ApplyTheme(WebView2 view) => AfterThemeApplied(WindowTheme.Apply(this, view, Hwnd, Config.Theme, Log, Backdrop));

    private protected bool Own(Func<bool> place) => _watch.Own(place);

    /// <summary>Fensterrechteck von jetzt als zuletzt selbst gesetzt merken.</summary>
    private protected void RememberSetRect() => _watch.RememberSetRect();

    /// <summary>Ende der ersten Platzierung, Rechteck merken.</summary>
    private protected void EndPlacing() => _watch.EndPlacing();

    private protected void CheckOwnerPlacement(PixelRect? fallback) => Report(_watch.Check(fallback));

    /// <summary>Standard von <see cref="PlaceAtStart"/>: WindowPlacementStore.Apply unter Own, maximiert → WindowState =
    /// Maximized (WPF auf denselben Stand bringen).</summary>
    private protected void ApplyStoredPlacement()
    {
        if (Own(() => WindowPlacementStore.Apply(Hwnd, Placement, Log)) && Placement.Maximized)
            WindowState = WindowState.Maximized;
    }

    /// <summary>Platz in SourceInitialized (das Fenster ist noch versteckt; die erste Platzierung läuft).</summary>
    private protected virtual void PlaceAtStart() => ApplyStoredPlacement();

    /// <summary>Warnung, wenn das Einrichten beim Laden vom Schließen (<paramref name="closed"/>) oder von einem Abbau
    /// überholt wurde.</summary>
    private protected virtual string InitializeAbortedText(bool closed, Exception ex) =>
        $"{LogPrefix}Einrichten des WebView2 abgebrochen ({ex.GetType().Name}).";

    /// <summary>Weitere Fensternachrichten der Ableitung (nach den gemeinsamen; Ausnahmen fängt der Rahmen).</summary>
    private protected virtual void OnWindowMessage(int msg, nint lParam) { }

    private protected virtual void OnOwnerPlacementChanged(OwnerPlacementChange change) { }

    /// <summary>Nach dem Aktivieren (nachdem der Fokus über den Dispatcher angefordert ist; Ausnahmen fängt der Rahmen).</summary>
    private protected virtual void AfterActivated() { }

    /// <summary>Liegt der Fokus in einem eigenen Kindfenster außerhalb des WebView2 dieses Rahmens (Fenster der Anzeige
    /// claude.ai: die Anzeige in der zweiten Zeile), nimmt das Aktivieren ihn nicht weg. Standard: nie. Nach WM_ACTIVATE gefragt; darf nicht werfen.</summary>
    private protected virtual bool FocusStaysOutsideWebView() => false;

    /// <summary>Eigene Ressourcen in Closed freigeben, vor Hook, Senke und Host; darf nicht werfen (je Schritt Guarded).</summary>
    private protected virtual void ReleaseOwnResources() { }

    /// <summary>Eine Nachricht der Seite (Route fängt jede Ausnahme).</summary>
    private protected abstract void RouteCore(WebMessage message);

    /// <summary>Eine Nachricht der Seite samt den Daten des Ereignisses. Standard: ohne
    /// sie weiter an <see cref="RouteCore(WebMessage)"/>.</summary>
    private protected virtual void RouteCore(WebMessage message, CoreWebView2WebMessageReceivedEventArgs args) => RouteCore(message);

    /// <summary>Ein Fehler, nach dem der Rahmen dieses Fenster schließen würde (<see cref="FailAndClose"/>, auch ein
    /// gescheiterter Neuaufbau, und das Einrichten des WebView2 beim Laden, auch ohne Runtime). true = die Ableitung hält das
    /// Fenster offen und zeigt selbst einen Hinweis mit Abhilfe; Standard false = schließen wie bisher. Aufgerufen auf dem
    /// UI-Thread, höchstens im Ereignis selbst; darf nicht werfen.</summary>
    private protected virtual bool KeepOpenAfterFailure(string what, Exception ex) => false;

    /// <summary>Je Typ einmal „‹Vorsatz›Nachricht „‹Typ›“ ignoriert (‹Grund›).“.</summary>
    private protected void Ignore(string type, string reason)
    {
        if (_ignoredTypes.Add(type))
            Log.Warn($"{LogPrefix}Nachricht „{type}“ ignoriert ({reason}).");
    }

    /// <summary>Antwort an diese Seite (Senke der Seite von jetzt, beim Eintreffen gebunden); ohne Senke nichts.</summary>
    private protected void WithReply(Action<IBridgeSink> action)
    {
        if (Sink is { } sink)
            action(sink.ForPage());
    }

    /// <summary>Fehler dieses Fensters ins Protokoll: nur Typ und Aufrufliste (nie <c>ex.Message</c>, kann Inhalte
    /// enthalten), die ersten drei, dann jeder hundertste; ein Fehler, der das Fenster schließt, einmal sicher.</summary>
    private protected void LogFailure(string what, Exception ex, bool closing = false)
    {
        if (_failures.ShouldLog(closing))
            Log.Error($"{LogPrefix}{what} fehlgeschlagen ({_failures.Count}. Fehler{(closing ? "; Fenster wird geschlossen" : "")}): {ex.GetType().Name}\n{ex.StackTrace}");
    }

    /// <summary>Fehler, nach dem dieses Fenster nicht mehr verlässlich ist: Protokoll, dann nur dieses Fenster schließen –
    /// über den Dispatcher, nie im Ereignis selbst. Wirft nie.</summary>
    private protected void FailAndClose(string what, Exception ex)
    {
        if (!IsClosed && AskKeepOpen(what, ex))
        {
            LogFailure($"{what} (Fenster bleibt mit Hinweis offen)", ex); // de: Protokoll
            return;
        }
        var closing = !IsClosed;
        LogFailure(what, ex, closing);
        if (closing)
        {
            ClosedAfterError = true;
            Dispatcher.BeginInvoke(new Action(CloseQuietly));
        }
    }

    /// <summary><see cref="KeepOpenAfterFailure"/> der Ableitung; wirft sie, gilt „schließen“. Wirft nie.</summary>
    private bool AskKeepOpen(string what, Exception ex)
    {
        try
        {
            return KeepOpenAfterFailure(what, ex);
        }
        catch (Exception inner)
        {
            LogFailure("Hinweis nach einem Fehler", inner); // de: Protokoll
            return false;
        }
    }

    /// <summary>Schließt dieses Fenster, falls es noch offen ist; ein Fehler dabei kommt nur ins Protokoll.</summary>
    private protected void CloseQuietly()
    {
        if (IsClosed) return;
        try
        {
            Close();
        }
        catch (Exception ex)
        {
            LogFailure("Schließen", ex); // de: Protokoll
        }
    }

    /// <summary>Führt einen Fensterhandler aus; jede Ausnahme nur ins Protokoll, nie auf den Dispatcher (dort folgte
    /// Shutdown des ganzen Cockpits). Wirft nie.</summary>
    private protected void Guarded(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            LogFailure(what, ex);
        }
    }

    // ── WebView2 und Seite ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Neues WebView2 samt Host: Thema auf das neue Steuerelement, in den Behälter einhängen, Feld umsetzen, dann
    /// das alte (von WebViewHost.Close schon freigegeben) aus dem Behälter nehmen, zuletzt der neue Host. Ausnahmen der
    /// WebView2-Handler: nur Protokoll und dieses Fenster schließen, nie neu auf den Dispatcher.</summary>
    private void InstallWebView()
    {
        var old = _webView;   // null beim ersten Aufruf
        var view = new WebView2();
        ApplyTheme(view);
        _container.Children.Insert(0, view);
        _webView = view;
        if (old is not null)
            Guarded("Entfernen des alten WebView2", () => _container.Children.Remove(old));
        _host = new WebViewHost(view, Dispatcher, Log, _startPage, LogPrefix, ex => FailAndClose("Ereignis des WebView2", ex));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Kam vor dem ersten Laden schon ein Abbau (Absturz des Browserprozesses), richtet der Neuaufbau das WebView2 ein.
        if (_webViewGeneration != 0) return;
        var generation = _webViewGeneration;
        var host = _host;
        try
        {
            await host.InitializeAsync(Config with { DevTools = false });
        }
        catch (Exception ex) when (IsClosed || generation != _webViewGeneration)
        {
            Log.Warn(InitializeAbortedText(IsClosed, ex));
            return;
        }
        catch (Exception ex)
        {
            if (AskKeepOpen("Einrichten des WebView2", ex))
            {
                Log.Error($"{LogPrefix}WebView2 nicht eingerichtet ({ex.GetType().Name}); Fenster bleibt mit Hinweis offen.");
                return;
            }
            Log.Error($"{LogPrefix}WebView2 nicht eingerichtet ({ex.GetType().Name}); Fenster wird geschlossen.");
            ClosedAfterError = true;
            CloseQuietly();
            return;
        }
        if (IsClosed || generation != _webViewGeneration) return;
        try
        {
            AttachPage(host);
        }
        catch (Exception ex)
        {
            FailAndClose("Laden der Seite", ex); // de: Protokoll
        }
    }

    /// <summary>Senke (eine je Fenster; nach einem Neuaufbau dieselbe) an das eingerichtete WebView2 hängen, Ereignisse
    /// abonnieren, Startseite laden. Gesendet wird erst nach dem Handschlag der Seite.</summary>
    private void AttachPage(WebViewHost host)
    {
        var sink = Sink ??= new WebViewBridgeSink(Dispatcher, Log, LogPrefix);
        sink.Attach(host.Core);
        host.PageUnloading += sink.NewPage;
        host.PageUnloading += OnPageUnloading;
        host.MessageReceived += Route;
        host.NavigateToStartPage();
    }

    /// <summary>Eine neue Navigation beginnt (auch nach einem Absturz des Renderers): bis zum Handschlag nichts senden.</summary>
    private void OnPageUnloading() => Ready = false;

    /// <summary>Nachrichten der Seite: RouteCore der Ableitung; fängt jede Ausnahme einer Nachricht.</summary>
    private void Route(WebMessage message, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            RouteCore(message, args);
        }
        catch (Exception ex)
        {
            // Nie ex.Message: kann Inhalte enthalten (wie MessageRouter.ReportFailure).
            LogFailure($"Verarbeiten einer Nachricht „{WebMessageParser.TypeName(message)}“", ex); // de: Protokoll
        }
    }

    // ── Fenster ───────────────────────────────────────────────────────────────────────────────────────────

    private void OnSourceInitialized(object? sender, EventArgs e) => Guarded("Einrichten des Fensters", () =>
    {
        Hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(Hwnd);
        _source?.AddHook(WndProc);
        ApplyTheme(_webView);   // Titelleiste vor dem ersten Anzeigen
        _watch.BeginPlacing();
        PlaceAtStart();
    });

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        try
        {
            if (Config.Theme == "system" && WindowTheme.IsImmersiveColorSetChange(msg, lParam))
                ApplyTheme(_webView);
            switch (msg)
            {
                // Maximieren (Doppelklick, Win+↑), Andocken (Win+←/→) und Win+Umschalt+Pfeil laufen nicht durch die modale
                // Schleife: jede Änderung außerhalb eigener Platzierungen prüfen (OwnerPlacement).
                case WmWindowPosChanged:
                    CheckOwnerPlacement(null);
                    break;
                case WmEnterSizeMove:
                    _watch.EnterSizeMove();
                    break;
                case WmExitSizeMove:
                    Report(_watch.ExitSizeMove());
                    break;
            }
            OnWindowMessage(msg, lParam);
        }
        catch (Exception ex)
        {
            LogFailure("Fensternachricht", ex);
        }
        return 0;
    }

    private void Report(OwnerPlacementChange change)
    {
        if (change != OwnerPlacementChange.None)
            OnOwnerPlacementChanged(change);
    }

    // Activated kommt noch während WM_ACTIVATE, bevor DefWindowProc den Fokus setzt (WebViewFocus): erst danach fragen.
    private void OnActivated(object? sender, EventArgs e) => Guarded("Aktivieren", () =>
    {
        if (IsClosed) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Guarded("Fokus nach dem Aktivieren", FocusAfterActivation))); // de: Protokoll
        AfterActivated();
    });

    /// <summary>Fokus ins WebView2 nur, wenn Windows und WPF ihn nicht schon dorthin zurückgegeben haben (WebViewFocus) –
    /// nicht nach einem Abbau, bevor der Neuaufbau fertig ist (sein Ende ruft dies bei aktivem Fenster erneut).</summary>
    private void FocusAfterActivation()
    {
        using var section = UiActivity.Enter(UiSections.Activate);
        if (!IsClosed && !_released && IsActive && !WebViewFocus.IsWithin(_webView.Handle) && !FocusStaysOutsideWebView())
            _webView.Focus();
    }

    /// <summary>Fokus ins WebView2 dieses Fensters – nur, wenn er nicht schon
    /// darin liegt und nicht nach einem Abbau. Nie in Activated rufen.</summary>
    private protected void FocusWebView()
    {
        if (!IsClosed && !_released && !WebViewFocus.IsWithin(_webView.Handle))
            _webView.Focus();
    }

    private void OnStateChanged(object? sender, EventArgs e) => Guarded("Zustandswechsel", () =>
    {
        if (WindowState != WindowState.Minimized)
            _restoreState = WindowState;
        if (WindowState == WindowState.Maximized)
            CheckOwnerPlacement(null);
    });

    private void OnClosing(object? sender, CancelEventArgs e) => Guarded("Speichern der Position", () => // de: Protokoll
    {
        if (Hwnd == 0 || !_watch.Changed || WindowPlacementStore.Read(Hwnd, Log) is not { } placement) return;
        WindowPlacementStore.Write(placement, _placementPath, Log);
        ClosedPlacement = OwnerPlacement.AtClose(placement, ScreenList.WindowRect(Hwnd), WindowPosition.IsArranged(Hwnd),
                                                 ScreenList.Query());
    });

    // Eigene Ressourcen zuerst, dann Hook, Senke und Host, je für sich: Ein Fehler in einem Schritt lässt die anderen nicht aus.
    private void OnClosed(object? sender, EventArgs e)
    {
        IsClosed = true;
        Ready = false;
        ReleaseOwnResources();
        Guarded("Abmelden der Fensternachrichten", () => // de: Protokoll
        {
            var source = _source;
            _source = null;
            if (source is { IsDisposed: false })
                source.RemoveHook(WndProc);
        });
        Guarded("Schließen der Senke", () => Sink?.Close()); // de: Protokoll
        Guarded("Schließen des WebView2", _host.Close); // de: Protokoll
        if (_closedLine is { } line)
            Log.Info(line);
    }

    /// <summary>Werte des Fensters für die Erkennung (Win32 am Handle; „verfügbar“ = offen und mit Handle).</summary>
    private sealed class Probe(SideWindow window) : IWindowPlacementProbe
    {
        public bool Available => !window.IsClosed && window.Hwnd != 0;
        public PixelRect? WindowRect => ScreenList.WindowRect(window.Hwnd);
        public bool IsMaximized => WindowPosition.IsMaximized(window.Hwnd);
        public bool IsMinimized => WindowPosition.IsMinimized(window.Hwnd);
        public bool IsArranged => WindowPosition.IsArranged(window.Hwnd);
    }
}
