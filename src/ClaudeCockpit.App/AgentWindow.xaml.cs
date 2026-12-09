// AgentWindow.xaml.cs – Agentenfenster: WebView2 mit agents.html, eigener TrackerPublisher (Umfang Agentenfenster),
//                       eigener kleiner Router
// Stand: 2026-12-06
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Guide;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

public partial class AgentWindow : SideWindow
{
    /// <summary>Vorsatz der Protokollzeilen dieses Fensters (auch für WebViewHost und Senke; Rahmen: LogPrefix).</summary>
    private const string AgentPrefix = "Agentenfenster: ";

    private const int WmWindowPosChanging = 0x0046;
    private const int WmDpiChanged = 0x02E0;

    private readonly TrackerPublisher _publisher;
    private readonly FileActions _files; // gehört dem Hauptfenster (je Prozess eine)
    private readonly GuideHost? _guide;   // Vermittler der Anleitung des Prozesses
    private readonly Action<ShowInMainMessage, IBridgeSink> _showInMain; // MainWindow.ShowInMain (UI-Thread, wirft nie)
    private readonly Func<string, bool>? _showArtifact; // MainWindow.ShowArtifactLinkFromSideWindow
    private readonly Action _onReady; // erster Handschlag → Hauptseite bekommt agent-window { open: true }
    // Geprüfter Arbeitsordner der Sitzung für relative Datei-Links der Agententexte: dieselbe
    // Wurzel wie files.root der Hauptseite (WorkFileTracker: UrlPolicy.CheckLocalPath des Arbeitsordners); null = abgelehnt.
    private readonly string? _sessionRoot;

    private bool _announced; // onReady ist gerufen (einmal je Fenster)
    private (string? RunKey, string? AgentId, bool Focus, string? Frame)? _target; // gemerktes Ziel bis zum nächsten Handschlag
    private string? _gitJson; // zuletzt über SendGit gemeldeter git-Stand

    // Platzierung; die gemeinsamen Merker hält der Rahmen. Nur UI-Thread.
    private readonly PixelRect? _frameRect;  // Rechteck für SetWindowPos (automatisch oder von Hand als sichtbarer Rahmen)
    private bool _dpiChangedWhilePlacing;    // WM_DPICHANGED in dieser Zeit: Rechteck danach einmal prüfen
    private bool _fitFrame;                  // sichtbarer Rahmen soll genau auf _frameRect liegen
    private nint _showBehind;                // beim ersten Zeigen hinter dieses Fenster
    private bool _zOrderKept;                // WM_WINDOWPOSCHANGING hat beim Zeigen die Z-Reihenfolge gehalten

    internal bool Automatic { get; }

    internal event Action<string>? UserMovedOrResized;

    /// <summary>Mauszeiger über dem Fenster (auch über dem WebView2; ein Fenster davor zählt nicht) oder das Fenster ist
    /// aktiv – hält die Frist zum Schließen an. Zu → false.</summary>
    internal bool PointerOrFocusInside => !IsClosed && (IsActive || WindowPosition.IsPointerOver(Hwnd));

    /// <param name="tracker">Tracker der Sitzung (gehört der HookSession).</param>
    /// <param name="history">Verlauf der Sitzung. Nur gelesen, nur auf dem UI-Thread.</param>
    /// <param name="config">Konfiguration für Thema und config-Nachricht; DevTools gilt hier nie.</param>
    /// <param name="cwd">Arbeitsordner der Sitzung für den Titel; null → „Agenten – Claude Cockpit“.</param>
    /// <param name="placement">Von Hand: Platz aus AgentWindowManualPlacement.Choose (Core) – ohne
    /// <paramref name="visibleFrame"/> Pixel wie WindowPlacement (WindowPlacementStore.Apply, samt „maximiert“), mit ihm
    /// der sichtbare Rahmen in Bildschirm-Pixeln (SetWindowPos und Randausgleich). Automatisch: Rechteck aus
    /// AgentWindowLayout.Choose in Bildschirm-Pixeln (SetWindowPos); Maximized gilt dann nicht.</param>
    /// <param name="files">Datei-Aktionen des Hauptfensters (open-file, reveal-file, editor-chosen).</param>
    /// <param name="showInMain">show-in-main ans Hauptfenster, mit der
    /// Senke dieser Seite für den Hinweis bei gesperrtem Pfad.</param>
    /// <param name="guide">GuideHost des Prozesses: guide-request, -seen, -reset, -enabled; null = Nachrichten ohne Wirkung.</param>
    /// <param name="onReady">Erster Handschlag dieses Fensters (UI-Thread, einmal); darf nicht werfen.</param>
    /// <param name="automatic">true: von der Automatik geöffnet – ShowActivated = false, Zeigen nur über
    /// <see cref="ShowWithoutActivation"/> (Global Constraints, „Nie die Tastatur wegnehmen“). false: von Hand, aktiviert
    /// über <see cref="ShowByHand"/>.</param>
    /// <param name="visibleFrame">Nur von Hand von Bedeutung: <paramref name="placement"/>
    /// ist der sichtbare Rahmen („neben dem Cockpit“, Spalte auf einem freien Bildschirm; ManualPlacement.VisibleFrame) und
    /// geht über SetWindowPos wie bei der Automatik. Zusammen mit Maximized → ArgumentException (ein Rahmen ist nie
    /// maximiert).</param>
    /// <param name="showArtifact">Anzeige claude.ai im Hauptfenster für Artefakt-Links; null =
    /// wie Stufe A.</param>
    internal AgentWindow(AgentTracker tracker, SessionEventLog history, CockpitConfig config, string? cwd,
                         WindowPlacement placement, FileLog log, FileActions files, GuideHost? guide,
                         Action<ShowInMainMessage, IBridgeSink> showInMain, Action onReady, bool automatic,
                         bool visibleFrame = false, Func<string, bool>? showArtifact = null)
        : base(Options(tracker, history, config, placement, log, files, showInMain, onReady, automatic, visibleFrame))
    {
        _files = files;
        _guide = guide;
        _showInMain = showInMain;
        _showArtifact = showArtifact;
        _onReady = onReady;
        _sessionRoot = UrlPolicy.CheckLocalPath(cwd);
        Automatic = automatic;
        if (automatic || visibleFrame)
            _frameRect = new PixelRect(placement.Left, placement.Top, placement.Left + placement.Width, placement.Top + placement.Height);
        // hooksActive true: Das Fenster öffnet nur mit aktiven Cockpit-Hooks; im Umfang AgentWindow bildet der
        // Publisher ohnehin kein session-state, das den Wert läse.
        _publisher = new TrackerPublisher(tracker, hooksActive: true, () => TimeSpan.FromMilliseconds(Environment.TickCount64),
                                          PublisherScope.AgentWindow, history);
        Closed += (_, _) => _guide?.Release(GuideOwners.Agents);   // die Folge dieses Fensters freigeben
        InitializeComponent();
        // Vor dem ersten Show: WPF zeigt dann mit SW_SHOWNA (nicht aktivierend); WindowState bleibt Normal.
        ShowActivated = !automatic;
        Title = HostTexts.AgentWindowTitle(cwd);
        InitializeWebView(WebViewContainer);   // WebView2 mit Thema (Hintergrund vor der Seite) und Host
    }

    /// <summary>Prüfungen in der bisherigen Reihenfolge, dann die Werte für den Rahmen. „Selbst maximiert“ nur ohne
    /// Rahmen: Automatik und sichtbarer Rahmen sind nie
    /// maximiert.</summary>
    private static SideWindowOptions Options(AgentTracker tracker, SessionEventLog history, CockpitConfig config,
                                             WindowPlacement placement, FileLog log, FileActions files,
                                             Action<ShowInMainMessage, IBridgeSink> showInMain, Action onReady,
                                             bool automatic, bool visibleFrame)
    {
        ArgumentNullException.ThrowIfNull(tracker);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(showInMain);
        ArgumentNullException.ThrowIfNull(onReady);
        if (visibleFrame && placement.Maximized)
            throw new ArgumentException("Ein sichtbarer Rahmen ist nie maximiert.", nameof(placement));
        return new SideWindowOptions(log, AgentPrefix, CockpitOrigin.AgentsPage, config, placement,
                                     WindowPlacementStore.DefaultAgentWindowPath,
                                     MaximizeRequested: !(automatic || visibleFrame) && placement.Maximized,
                                     ClosedLine: "Agentenfenster geschlossen.");
    }

    /// <summary>
    /// Ein Takt des Agenten-Takts (nach AgentTracker.Poll im Hauptfenster): fällige Nachrichten senden. Wirft nie.
    /// </summary>
    internal void OnTrackerTick()
    {
        try
        {
            if (IsClosed || !Ready || Sink is not { } sink)
                return;
            // windowActive und notifyDone wirken im Umfang AgentWindow nicht.
            foreach (var json in _publisher.Tick(IsActive, notifyDone: false))
                sink.Send(json);
        }
        catch (Exception ex)
        {
            LogFailure("Takt", ex);
        }
    }

    /// <summary>Neue Konfiguration (config.json geändert oder Farbschema aus „⚙“): Thema anwenden, mit <c>Ready</c> config
    /// senden (sonst bringt sie der nächste Handschlag). Wirft nie.</summary>
    internal void ApplyConfig(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (IsClosed) return;
        try
        {
            ReplaceConfig(config);
            if (Ready && Sink is { } sink)
                sink.Send(HostMessages.Config(config));
        }
        catch (Exception ex)
        {
            LogFailure("Übernehmen der Konfiguration", ex); // de: Protokoll
        }
    }


    /// <summary>
    /// Erstes Anzeigen eines automatisch geöffneten Fensters (Kopf, „Automatisch geöffnet“): Show mit ShowActivated = false
    /// (SW_SHOWNA; das Rechteck steht seit SourceInitialized), nie Activate, Focus oder SetForegroundWindow. Bei
    /// <paramref name="behind"/> ≠ 0 liegt es schon vor dem Zeigen direkt dahinter
    /// (OnSourceInitialized), WM_WINDOWPOSCHANGING hält es beim Zeigen dort, danach noch einmal
    /// PlaceBehind; lag es trotzdem davor, eine Warnung. Danach (Dispatcher, Priorität Background) einmal das Rechteck
    /// prüfen (<see cref="FinishPlacement"/>). Nur für <see cref="Automatic"/>; Ausnahmen gehen an den Aufrufer (das
    /// Hauptfenster schließt das Fenster dann).
    /// </summary>
    internal void ShowWithoutActivation(nint behind, bool fitFrame)
    {
        if (!Automatic) throw new InvalidOperationException("Nur ein automatisch geöffnetes Agentenfenster wird ohne Aktivieren gezeigt.");
        _fitFrame = fitFrame;
        _showBehind = behind;
        try
        {
            Own(() =>
            {
                Show();
                return true;
            });
        }
        finally
        {
            _showBehind = 0;
        }
        if (behind != 0)
        {
            var above = WindowPosition.IsAbove(Hwnd, behind);
            if (!Own(() => WindowPosition.PlaceBehind(Hwnd, behind)))
                Log.Warn($"{LogPrefix}nicht hinter das Hauptfenster gelegt.");
            else if (above)
                Log.Warn($"{LogPrefix}lag nach dem Zeigen vor dem Hauptfenster{(_zOrderKept ? "" : " (Z-Reihenfolge beim Zeigen nicht gehalten)")}; dahinter gelegt.");
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Guarded("Prüfen des Platzes", FinishPlacement))); // de: Protokoll
    }

    internal override void ShowByHand()
    {
        if (Automatic) throw new InvalidOperationException("Ein automatisch geöffnetes Agentenfenster wird nur ohne Aktivieren gezeigt.");
        _fitFrame = _frameRect is not null;
        Own(() =>
        {
            Show();
            return true;
        });
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Guarded("Prüfen des Platzes", FinishPlacement))); // de: Protokoll
    }

    private void FinishPlacement()
    {
        try
        {
            FitPlacement();
        }
        finally
        {
            EndPlacing();
        }
    }

    private void FitPlacement()
    {
        if (IsClosed || OwnerChanged || SizeMoving || _frameRect is not { } rect) return;
        if (_fitFrame)
        {
            var outer = WindowPosition.OuterRect(Hwnd, rect);
            if (ScreenList.WindowRect(Hwnd) is { } current && current == outer) return;
            var after = _dpiChangedWhilePlacing ? ", nach Wechsel der Skalierung" : ""; // de: Protokoll
            Log.Info(Own(() => WindowPosition.MoveNoActivate(Hwnd, outer))
                          ? $"{LogPrefix}unsichtbaren Rand ausgeglichen ({rect.Left - outer.Left}/{rect.Top - outer.Top}/{outer.Right - rect.Right}/{outer.Bottom - rect.Bottom}{after})."
                          : $"{LogPrefix}unsichtbaren Rand nicht ausgeglichen{after}."); // de: Protokoll
            return;
        }
        if (!_dpiChangedWhilePlacing) return;
        if (ScreenList.WindowRect(Hwnd) is { } now && now == rect) return;
        Log.Info(Own(() => WindowPosition.MoveNoActivate(Hwnd, rect))
                      ? $"{LogPrefix}Platz nach Wechsel der Skalierung neu gesetzt." // de: Protokoll
                      : $"{LogPrefix}Platz nach Wechsel der Skalierung nicht neu gesetzt."); // de: Protokoll
    }

    internal bool PlaceVisible(PixelRect visible)
    {
        if (!CanPlaceVisible()) return false;
        var outer = WindowPosition.OuterRect(Hwnd, visible);
        if (ScreenList.WindowRect(Hwnd) is { } current && current == outer) return false;
        var moved = Own(() => WindowPosition.MoveNoActivate(Hwnd, outer));
        RememberSetRect();
        return moved;
    }

    internal bool CanPlaceVisible()
    {
        if (IsClosed || Hwnd == 0 || Placing || SizeMoving) return false;
        CheckOwnerPlacement(null);
        return !OwnerChanged && !WindowPosition.IsMaximized(Hwnd) && !WindowPosition.IsMinimized(Hwnd);
    }

    private protected override void OnOwnerPlacementChanged(OwnerPlacementChange change)
    {
        var reason = change switch
        {
            OwnerPlacementChange.Maximized => "maximiert",
            OwnerPlacementChange.Snapped => "angedockt",
            _ => "verschoben",
        };
        Dispatcher.BeginInvoke(new Action(() => Guarded("Meldung „vom Owner geändert“", () => UserMovedOrResized?.Invoke(reason)))); // de: Protokoll
    }

    /// <summary>
    /// Ziel des Öffnens (agent-window-open; Lauf, Agent und/oder Rahmen "background", alle null = kein Ziel): mit <c>Ready</c> sofort als
    /// agent-window-target, sonst bis zum nächsten Handschlag gemerkt – ein neueres ersetzt es, „kein Ziel“ verwirft es. <paramref name="focus"/> geht mit hinaus, auch im gemerkten Ziel: false nur
    /// vom Ziel der Automatik bei offenem Fenster. Wirft nie.
    /// </summary>
    internal void ShowTarget(string? runKey, string? agentId, bool focus = true, string? frame = null)
    {
        if (IsClosed) return;
        try
        {
            if (Ready && Sink is { } sink)
            {
                _target = null;
                sink.Send(HostMessages.AgentWindowTarget(runKey, agentId, focus, frame));
                return;
            }
            _target = runKey is null && agentId is null && frame is null ? null : (runKey, agentId, focus, frame);
        }
        catch (Exception ex)
        {
            LogFailure("Senden des Ziels", ex);
        }
    }

    /// <summary>git-Stand des Hauptfensters: merken für den Handschlag, mit <c>Ready</c> sofort
    /// senden. Wirft nie.</summary>
    internal void SendGit(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (IsClosed) return;
        _gitJson = json;
        try
        {
            if (Ready && Sink is { } sink)
                sink.Send(json);
        }
        catch (Exception ex)
        {
            LogFailure("Senden von git", ex); // de: Protokoll
        }
    }

    // Die Seite malt ihren Grund mit --wb-bg (nicht --term-background): Grund wie bisher, sonst spränge er nach dem Handschlag
    // vom Petrol der Werkbank auf #0C0C0C.
    private protected override WindowBackdrop Backdrop => WindowBackdrop.Cockpit;

    private protected override void PlaceAtStart()
    {
        if (_frameRect is { } rect)
        {
            if (!Own(() => WindowPosition.MoveNoActivate(Hwnd, rect)))
                Log.Warn(Automatic
                             ? $"{LogPrefix}Platz des automatischen Öffnens nicht gesetzt (Standardplatz)." // de: Protokoll
                             : $"{LogPrefix}Platz des Öffnens von Hand nicht gesetzt (Standardplatz)."); // de: Protokoll
            // Hintergrund: schon vor dem Zeigen hinter das Hauptfenster; SetWindowPos ohne
            // SWP_SHOWWINDOW lässt das versteckte Fenster versteckt, SWP_NOACTIVATE aktiviert nichts.
            if (Automatic && _showBehind != 0 && !Own(() => WindowPosition.PlaceBehind(Hwnd, _showBehind)))
                Log.Warn($"{LogPrefix}vor dem Zeigen nicht hinter das Hauptfenster gelegt.");
            return;
        }
        ApplyStoredPlacement();
    }

    /// <summary>Kommt das Schließen während des Einrichtens, „… nach dem Schließen abgebrochen“; kam ein Absturz des
    /// Browserprozesses dazwischen (das Hauptfenster hat dieses WebView2 abgebaut und baut im selben Fenster neu auf),
    /// „… abgebrochen: Neuaufbau nach einem Absturz“.</summary>
    private protected override string InitializeAbortedText(bool closed, Exception ex) => closed
        ? $"{LogPrefix}Einrichten des WebView2 nach dem Schließen abgebrochen ({ex.GetType().Name})." // de: Protokoll
        : $"{LogPrefix}Einrichten des WebView2 abgebrochen: Neuaufbau nach einem Absturz ({ex.GetType().Name})."; // de: Protokoll

    /// <summary>Fensternachrichten nur dieses Fensters (nach denen des Rahmens).</summary>
    private protected override void OnWindowMessage(int msg, nint lParam)
    {
        switch (msg)
        {
            // Erstes Zeigen im Hintergrund: ShowWindow(SW_SHOWNA) holte das schon dahinter gelegte Fenster sonst
            // nach ganz oben; SWP_NOZORDER hält es an seiner Stelle (WindowPosition.KeepZOrderOnShow).
            case WmWindowPosChanging when _showBehind != 0:
                if (WindowPosition.KeepZOrderOnShow(lParam))
                    _zOrderKept = true;
                break;
            case WmDpiChanged when Placing:
                _dpiChangedWhilePlacing = true;
                break;
        }
    }

    private protected override void RouteCore(WebMessage message)
    {
        // Die feste Liste steht in Core (AgentWindowMessages, mit Tests); alles andere, auch jeder andere command
        // (restart, devtools …: ein Typ, eine Zeile) und agent-window-open, wird verworfen.
        if (!AgentWindowMessages.Accepts(message, out var reason))
        {
            Ignore(WebMessageParser.TypeName(message), reason);   // je Typ einmal ins Protokoll (Rahmen)
            return;
        }
        switch (message)
        {
            case AgentsReadyMessage:
                _guide?.Release(GuideOwners.Agents);   // neuer Handschlag: eine Folge der alten Seite ist vorbei
                SendHandshake();
                break;
            // die vier Nachrichten, die das Agentenfenster annimmt (kein guide-offer), an den Host des Prozesses.
            case GuideRequestMessage guideRequest:
                if (Sink is { } guideSink)
                    _guide?.Request(GuideOwners.Agents, guideRequest, guideSink);
                break;
            case GuideSeenMessage guideSeen:
                _guide?.Seen(GuideOwners.Agents, guideSeen);
                break;
            case GuideResetMessage guideReset:
                if (Sink is { } resetSink)
                    _guide?.Reset(guideReset, resetSink);
                break;
            case GuideEnabledMessage guideEnabled:
                if (Sink is { } enabledSink)
                    _guide?.SetEnabled(guideEnabled.On, enabledSink);
                break;
            case AgentDetailRequest detail:
                if (Sink is { } detailSink)
                {
                    foreach (var json in _publisher.OpenDetail(detail.Id))
                        detailSink.Send(json);
                }
                break;
            case MessagesRequest:
                if (Sink is { } messagesSink)
                {
                    foreach (var json in _publisher.MessagesRequested())
                        messagesSink.Send(json);
                }
                break;
            case HistoryRequest:
                if (Sink is { } historySink)
                {
                    foreach (var json in _publisher.HistoryRequested())
                        historySink.Send(json);
                }
                break;
            case ClipboardWriteMessage write:
                ClipboardAccess.SetText(write.Text, Log);
                break;
            case LogMessage js:
                JsLog.Write(Log, "js (Agentenfenster): ", js);
                break;
            case OpenLinkMessage link:
                // Wie im Hauptfenster (LinkOpener: UrlPolicy, Start nach dem Loslassen der Eingabetaste im Hintergrund).
                WithReply(reply => LinkOpener.Open(link.Uri, _files, reply, Log, _showArtifact));   // Stufe B: Artefakt-Links an die Anzeige
                break;
            case OpenFileMessage open:
                WithReply(reply => _files.OpenInEditor(open.Path, open.Line, open.Column, reply));
                break;
            case RevealFileMessage reveal:
                WithReply(reply => _files.Reveal(reveal.Path, reply));
                break;
            case EditorChosenMessage chosen:
                WithReply(reply => _files.EditorChosen(chosen.Request, chosen.Choice, reply));
                break;
            case ShowInMainMessage show:
                // Über den Dispatcher: Das Hauptfenster holt sich nach vorn, nicht im Ereignis dieses WebView2. Die Senke der
                // Seite von jetzt ist vorher gebunden (ein Hinweis an eine neu geladene Seite verfällt).
                WithReply(reply => Dispatcher.BeginInvoke(new Action(() => Guarded("show-in-main", () => _showInMain(show, reply)))));
                break;
            case CommandMessage { Name: "close" }:
                // Über den Dispatcher: Die Nachricht kommt aus einem WebView2-Ereignis, und Schließen baut das WebView2 ab.
                Dispatcher.BeginInvoke(new Action(CloseQuietly));
                break;
        }
    }

    /// <summary>Handschlag auf agents-ready (Kopf): neue Seite der Senke, session, config, agents und team (PageLoaded),
    /// git, ein gemerktes Ziel, dann Ready; beim ersten Mal onReady.</summary>
    private void SendHandshake()
    {
        if (IsClosed || Sink is not { } sink) return;
        sink.NewPage();
        sink.Send(HostMessages.Session(new { cwd = _sessionRoot }));
        sink.Send(HostMessages.Config(Config));
        foreach (var json in _publisher.PageLoaded())
            sink.Send(json);
        if (_gitJson is { } git)
            sink.Send(git);
        var target = _target;
        _target = null;   // ein Ziel nur einmal: ein späterer Handschlag schickt es nicht noch einmal
        var dropped = _announced && target is { Focus: false };
        if (dropped)
            target = null;
        if (target is { } t)
            sink.Send(HostMessages.AgentWindowTarget(t.RunKey, t.AgentId, t.Focus, t.Frame));
        Ready = true;
        Log.Info($"{LogPrefix}Seite bereit ({(_announced ? "neu geladen" : "erster Handschlag")}, {(dropped ? "Ziel ohne Fokus verworfen" : target is null ? "ohne Ziel" : "mit Ziel")}).");
        if (_announced) return;
        _announced = true;
        _onReady();
    }
}
