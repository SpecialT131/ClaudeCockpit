// MainWindow.Frame.cs
// Stand: 2026-12-06
using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    /// <summary>Höchstens so oft fragt das Cockpit beim Aktivieren, ob eine Zentrale läuft.</summary>
    private const long CentralCheckIntervalMs = 5000;

    // Rahmen der Zentrale (Kopf dieser Datei): nur UI-Thread.
    private string _frameState = CockpitFrameStates.None;   // none | framed | detached
    private FrameArrangement? _frame;                        // im Rahmen: Rechteck und Lage davor
    private OwnerPlacementWatch? _frameWatch;
    private FrameArrangement? _frameMaximizeLater;           // gelöst, „maximiert“ wartet auf das nächste Activated
    private FrameArrangement? _frameAfter;                   // verlassener Rahmen ohne Zurücklegen: detach, von Hand gelöst (auch
    private AgentWindow? _pendingFrameRelay;                 // Agentenfenster „neben“, das das nächste Abschließen neu legt
    private bool _frameRelayRaise = true;                    // dieses Abschließen hebt das Agentenfenster mit
    private bool _frameDpiPending;                           // WM_DPICHANGED im Rahmen: Erkennung ruht bis zum Dispatcher
    private OwnerPlacementWatch? _frameShowPending;          // minimiert gelegt: Abschluss beim Wiederherstellen
    private readonly CentralRunningState _central = new();   // zuletzt bekannt: eine Zentrale läuft
    private long _centralCheckedAt = long.MinValue;          // Environment.TickCount64 der letzten Prüfung
    private bool _centralChecking;                           // eine Prüfung läuft
    private bool _frameRequesting;                           // eine Bitte „In den Rahmen“ läuft
    private readonly FailureLogGate _frameFailures = new();  // Fehler der Prüfung „läuft eine Zentrale?“

    // ── Start mit --cockpit-frame ─────────────────────────────────────────────────────────────────────────

    /// <summary>Aus <see cref="OnSourceInitialized"/> (Handle da, Hook angemeldet, noch nicht gezeigt): legt das Fenster in
    /// das Rechteck von <c>--cockpit-frame</c>. true = es startet im Rahmen (dann kein WindowPlacementStore.Restore). Wirft
    /// nie.</summary>
    private bool BeginFrameAtStart()
    {
        if (_startup.Options?.Frame is not { } rect) return false;
        try
        {
            var screens = ScreenList.Query();
            var check = FrameLayout.Check(rect, screens);
            if (check != FrameRectCheck.Ok)
            {
                _log.Info(FrameRejectedLine(check));
                return false;
            }
            var watch = NewFrameWatch();
            var normal = BesideRestore.ToWorkspace(rect, AgentWindowLayout.ScreenOf(screens, rect));
            var placement = new WindowPlacement(normal.Left, normal.Top, normal.Right - normal.Left, normal.Bottom - normal.Top, false);
            if (!watch.Own(() => WindowPlacementStore.Apply(_hwnd, placement, _log)))
            {
                _frameWatch = null;   // Apply hat gewarnt; Lage wie ohne Option
                return false;
            }
            _frame = FrameArrangement.AtStart(rect);
            _frameState = CockpitFrameStates.Framed;
            _central.Set(true);   // gestartet von der Zentrale
            _log.Info(FramePlacedLine(rect));
            ContentRendered += OnFirstRenderedInFrame;
            UpdateCockpitStatus();
            return true;
        }
        catch (Exception ex)
        {
            _log.Error($"Rahmen: Start im Rahmen gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
            _frameWatch = null;
            _frame = null;
            _frameState = CockpitFrameStates.None;
            return false;
        }
    }

    /// <summary>Erstes Zeichnen nach dem Start im Rahmen: Randausgleich erst am sichtbaren, normalen Fenster (Falle 7).</summary>
    private void OnFirstRenderedInFrame(object? sender, EventArgs e)
    {
        ContentRendered -= OnFirstRenderedInFrame;
        if (_frameWatch is { } watch)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => FinishFramePlacement(watch)));
    }

    private void FinishFramePlacement(OwnerPlacementWatch watch)
    {
        using var section = UiActivity.Enter(UiSections.FrameFinish);
        try
        {
            if (_closed || _closeState != CloseState.Open) return;
            if (!ReferenceEquals(_frameWatch, watch))
            {
                if (_frameWatch is null) QueueRegistryUpdate(null);   // ein neueres Legen meldet selbst
                return;
            }
            if (!watch.Placing) return;   // schon abgeschlossen
            if (ReferenceEquals(_frameShowPending, watch))
            {
                // minimiert gelegt – der Abschluss (Rand, Erkennung, Registry) wartet auf das Wiederherstellen.
                if (WindowPosition.IsMinimized(_hwnd)) return;
                _frameShowPending = null;
            }
            try
            {
                if (_frame is { } frame && !watch.SizeMove && _beside is null)
                    watch.Own(() => frame.Fit(_hwnd));
            }
            finally
            {
                watch.EndPlacing();
                _frame?.RememberSet(_hwnd, placed: _beside is null);   // ohne „neben“ auch die Normallage des Rahmens
            }
            if (watch.SetArranged)
                _log.Info("Rahmen: nach dem Legen noch angedockt; gelöst erst mit einer Bewegung.");
            var relay = _pendingFrameRelay;
            var raiseRelay = _frameRelayRaise;
            _pendingFrameRelay = null;
            _frameRelayRaise = true;
            QueueRegistryUpdate(relay is null ? null : entries => RelayBesideInFrame(relay, entries, afterRelease: false, raiseRelay));
        }
        catch (Exception ex)
        {
            _log.Error($"Rahmen: Abschluss des Legens gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Befehle der Zentrale (OnCentralCommand, MainWindow.Central.cs) ──────────────────────────────────────────

    /// <summary>Befehl frame bzw. frame-stay (Kopf, „Befehl frame“): prüfen, dann legen; mit <paramref name="raise"/> (Frame) auch
    /// heben, ohne bleibt die Z-Reihenfolge und ein gleiches Rechteck ändert nichts. Wirft nie
    /// (Aufrufer fängt).</summary>
    private void ApplyFrame(PixelRect rect, bool raise)
    {
        var check = FrameLayout.Check(rect, ScreenList.Query());
        if (check != FrameRectCheck.Ok)
        {
            LogCentralRejected(FrameRejectedLine(check));
            return;
        }
        if (_mainSizeMove)
        {
            LogCentralRejected("Rahmen: Rechteck verworfen (das Fenster wird gezogen)."); // de: Protokoll
            return;
        }
        var centralWas = _central.Running;
        _central.Set(true);
        // FrameRestore.CommandStep: liegt schon so → Frame hebt nur,
        // ohne Aktivieren, FrameStay tut nichts – auch an ein minimiertes Cockpit; sonst legen (PlaceIntoFrame).
        var sameRect = _frameState == CockpitFrameStates.Framed && _frame is { } frame && frame.Rect == rect;
        var settled = _frameWatch is { } current && (!current.Placing || ReferenceEquals(_frameShowPending, current));
        switch (FrameRestore.CommandStep(sameRect, settled, WindowPosition.IsMinimized(_hwnd), raise))
        {
            case FrameCommandStep.Raise:
                _frameWatch!.Own(() => FrameArrangement.Raise(_hwnd));
                RaiseAgentWindowInFrame();
                break;
            case FrameCommandStep.Nothing:
                break;
            default:
                PlaceIntoFrame(rect, raise);
                return;
        }
        if (!centralWas) SendFrameState();
    }

    /// <summary>In den Rahmen legen bzw. im Rahmen neu legen (Kopf, „PlaceIntoFrame“). Wirft nie (Aufrufer fangen).</summary>
    private void PlaceIntoFrame(PixelRect rect, bool raise)
    {
        using var section = UiActivity.Enter(UiSections.FramePlace);
        var framed = _frameState == CockpitFrameStates.Framed && _frame is not null;
        // ein noch offener Relay eines kurz davor gekommenen frame geht mit.
        var relay = _besideWindow is { } open && ReferenceEquals(_agentWindow, open) ? open : _pendingFrameRelay;
        WindowPlacement? before;
        if (framed)
        {
            before = FrameRestore.BeforeFrame(true, _frame!.Before, null, null);
        }
        else
        {
            // Nur lesen: „neben“, wartendes „maximiert“ und die Lage nach dem Rahmen bleiben, bis das Legen gelang.
            var besideOriginal = PeekBesideOriginalForFrame();
            before = _frameAfter is { } after
                ? ResolveAfterFrame(after, besideOriginal)   // gelöst und seitdem unbewegt: das alte before
                : FrameRestore.BeforeFrame(false, null, besideOriginal,
                                           besideOriginal is null ? WindowPlacementStore.Read(_hwnd, _log) : null);
        }
        var previousWatch = _frameWatch;
        var previousShow = _frameShowPending;
        var watch = NewFrameWatch();
        // frame-stay an ein minimiertes Cockpit stellt es nicht wieder her – nur die Normallage.
        var keepMinimized = FrameRestore.KeepsMinimized(raise, WindowPosition.IsMinimized(_hwnd));
        FrameArrangement? placed = null;
        watch.Own(() =>
        {
            placed = framed
                ? (_frame!.Place(_hwnd, rect, raise, _log, keepMinimized) ? _frame : null)
                : FrameArrangement.Begin(_hwnd, rect, before, raise, _log, keepMinimized);
            return placed is not null;
        });
        if (placed is null)
        {
            // Im Rahmen bleibt es an der alten Stelle, „neben“ im Rahmen bleibt (Abschluss wie sonst: Rand, Erkennung); außerhalb
            // ist nichts gelegt, nichts beendet, und es gibt keine Erkennung.
            if (framed)
            {
                _frameShowPending = null;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => FinishFramePlacement(watch)));
            }
            else
            {
                _frameWatch = previousWatch;
                _frameShowPending = previousShow;
            }
            return;
        }
        // minimiert gelegt – der Abschluss wartet auf das Wiederherstellen (OnFrameShown); es kommt normal zurück,
        // nicht in ein „maximiert“ von vorher (WPF_RESTORETOMAXIMIZED ist weg, ShowInMain und BringMainToFront nehmen
        // _restoreState).
        _frameShowPending = keepMinimized ? watch : null;
        if (keepMinimized) _restoreState = WindowState.Normal;
        // Gelegt: „neben“ endet ohne Zurückstellen (der Rahmen umschließt es; im Rahmen war seine Lage davor der alte Rahmen),
        // ein wartendes „maximiert“ und die Lage nach einem früheren Rahmen sind erledigt.
        _beside = null;
        _besideWindow = null;
        _maximizeLater = null;
        _frameMaximizeLater = null;
        _frameAfter = null;
        // das Agentenfenster „neben“ hebt beim Abschluss nur mit, wenn ein Legen bis dahin gehoben hat.
        _frameRelayRaise = raise || (_pendingFrameRelay is not null && _frameRelayRaise);
        _pendingFrameRelay = relay;
        _frame = placed;
        _frameState = CockpitFrameStates.Framed;
        _log.Info(keepMinimized ? FramePlacedLine(rect, minimized: true) : FramePlacedLine(rect));
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => FinishFramePlacement(watch)));
        OnFrameStateChanged();
    }

    /// <summary>Aus OnStateChanged, wenn das Hauptfenster nicht minimiert ist: War es minimiert gelegt, holt der
    /// Dispatcher den Abschluss nach (Randausgleich unter Own, Ende der Platzierung, Registry) und fragt danach die Erkennung. Wirft nie.</summary>
    private void OnFrameShown()
    {
        if (_frameShowPending is not { } watch || WindowPosition.IsMinimized(_hwnd)) return;
        _frameShowPending = null;
        if (!ReferenceEquals(_frameWatch, watch)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            FinishFramePlacement(watch);
            if (ReferenceEquals(_frameWatch, watch)) CheckFrame();
        }));
    }

    /// <summary>Befehl release bzw. Knopf frame-release (Kopf, „Lösen“). Wirft nie (Aufrufer fangen).</summary>
    private void ReleaseFrame()
    {
        using var section = UiActivity.Enter(UiSections.FrameRelease);
        if (_frameState != CockpitFrameStates.Framed || _frame is not { } frame)
        {
            LogCentralRejected("Rahmen: „lösen“ verworfen (nicht im Rahmen)."); // de: Protokoll
            SendFrameState();   // die Seite zeigt vielleicht einen alten Stand
            return;
        }
        // Ein Agentenfenster „neben“ im Rahmen oder ein noch offener Relay folgt nach dem Lösen seinen Regeln.
        var relay = _beside is not null && _besideWindow is { } open && ReferenceEquals(_agentWindow, open) ? open : _pendingFrameRelay;
        _pendingFrameRelay = null;
        _beside = null;          // „neben“ im Rahmen endet ohne Zurückstellen: die Lage vor dem Rahmen gilt
        _besideWindow = null;
        _frameWatch = null;      // ab jetzt keine Erkennung mehr: das Zurücklegen ist kein „von Hand“
        _frameShowPending = null;
        _frame = null;
        _frameState = CockpitFrameStates.Detached;
        var step = frame.Release(_hwnd, _log);
        var keepAfter = FrameRestore.KeepAfterRelease(frame.Before, step);
        if (keepAfter && step is not null)
            frame.RememberReleased(_hwnd);
        _frameAfter = keepAfter ? frame : null;
        if (step is null)
            relay = null;
        if (frame.MaximizePending)
            _frameMaximizeLater = frame;
        _log.Info(step switch
        {
            null => "Rahmen: gelöst (Lage nicht zurückgegeben).", // de: Protokoll
            FrameReleaseStep.Offset => "Rahmen: gelöst, um 32 px versetzt (keine Lage davor).", // de: Protokoll
            FrameReleaseStep.Minimized when frame.Before is null => "Rahmen: gelöst, um 32 px versetzt (keine Lage davor; bleibt minimiert).", // de: Protokoll
            FrameReleaseStep.Minimized => "Rahmen: zurück an die Lage davor (bleibt minimiert).", // de: Protokoll
            FrameReleaseStep.NormalThenMaximize => "Rahmen: zurück an die Lage davor; „maximiert“ folgt beim nächsten Aktivieren.", // de: Protokoll
            _ => "Rahmen: zurück an die Lage davor.", // de: Protokoll
        });
        if (relay is not null && _frameMaximizeLater is not null)
        {
            _log.Info("Rahmen: Agentenfenster bleibt, wo es ist („maximiert“ wartet).");
            relay = null;
        }
        QueueRegistryUpdate(relay is null ? null : entries => RelayBesideInFrame(relay, entries, afterRelease: true));
        OnFrameStateChanged();
    }

    /// <summary>Befehl detach: gilt als gelöst, bewegt nichts – auch kein offener Relay.
    /// „neben“ im Rahmen endet ohne Zurückstellen, die Lage vor dem Rahmen bleibt als Lage nach dem Rahmen. Wirft nie (Aufrufer fängt).</summary>
    private void DetachFrame()
    {
        _central.Set(false);
        if (_frameState != CockpitFrameStates.Framed || _frame is not { } frame)
        {
            SendFrameState();   // „In den Rahmen“ verschwindet
            return;
        }
        _pendingFrameRelay = null;
        if (frame.SetShape is null)
            frame.RememberSet(_hwnd, placed: _beside is null);   // noch vor dem ersten Abschluss (Start im Rahmen)
        _beside = null;
        _besideWindow = null;
        _frameAfter = frame;
        _frameState = CockpitFrameStates.Detached;
        _frame = null;
        _frameWatch = null;
        _frameShowPending = null;
        _log.Info("Rahmen: Zentrale geht – gelöst.");
        OnFrameStateChanged();
    }

    // ── Knöpfe der Hauptseite (MessageRouter) ───────────────────────────────────────────────────────────────────

    void IRouterWindow.FrameRelease()
    {
        try
        {
            if (_closed || _closeState != CloseState.Open)
            {
                LogCentralRejected("Rahmen: „frame-release“ verworfen (das Fenster schließt)."); // de: Protokoll
                return;
            }
            ReleaseFrame();
        }
        catch (Exception ex)
        {
            _log.Error($"Rahmen: „frame-release“ nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    void IRouterWindow.FrameRequest()
    {
        var why = _closed || _closeState != CloseState.Open ? "das Fenster schließt" // de: Protokoll
            : _frameState == CockpitFrameStates.Framed ? "im Rahmen" // de: Protokoll
            : _startup.CockpitsFolder is null ? "kein Ordner der Statusdateien" // de: Protokoll
            : _frameRequesting ? "eine Bitte läuft schon" // de: Protokoll
            : null;
        if (why is not null)
        {
            LogCentralRejected($"Rahmen: „frame-request“ verworfen ({why})."); // de: Protokoll
            return;
        }
        _frameRequesting = true;
        _ = RequestFrameAsync(_startup.CockpitsFolder!);
    }

    /// <summary>Bitte „In den Rahmen“ (Kopf). Beginnt und endet auf dem UI-Thread, die Arbeit im Thread-Pool; wirft nie.</summary>
    private async Task RequestFrameAsync(string folder)
    {
        var log = _log;
        var token = _lifetime.Token;
        try
        {
            var sent = await Task.Run(() =>
            {
                HeldKeys.WaitForEnterRelease("Rahmen", log); // de: Protokoll
                var entries = CockpitStatusStore.ReadAll(folder, CockpitStatusStore.IsAlive, deleteDead: false);
                if (CentralHandoff.FindCentral(entries) is not { } central) return (bool?)null;
                return CentralChannel.Send(central.Hwnd, central.Pid, CentralCommand.CentralFrameMe, Environment.ProcessId);
            }, token);
            if (_closed) return;
            switch (sent)
            {
                case null:
                    log.Info("Rahmen: keine Zentrale läuft; Bitte verworfen.");
                    _central.Set(false);
                    SendFrameState();
                    break;
                case true:
                    log.Info("Rahmen: Bitte an die Zentrale geschickt.");
                    _central.Set(true);
                    break;
                default:
                    log.Warn("Rahmen: Bitte an die Zentrale nicht angekommen.");
                    break;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Fenster geschlossen: nichts mehr zu melden.
        }
        catch (Exception ex)
        {
            log.Error($"Rahmen: Bitte an die Zentrale nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        finally
        {
            _frameRequesting = false;   // zurück auf dem UI-Thread (await ohne ConfigureAwait(false))
        }
    }

    // ── Meldungen ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Lage geändert: Statusdatei (der Schreiber drosselt selbst) und frame-state an die Hauptseite. Wirft nie.</summary>
    private void OnFrameStateChanged()
    {
        UpdateCockpitStatus();
        SendFrameState();
    }

    /// <summary>frame-state { frame, central } an die geladene Hauptseite. Wirft nie.</summary>
    private void SendFrameState()
    {
        try
        {
            if (!_closed && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.FrameState(_frameState, _central.Running));
        }
        catch (Exception ex)
        {
            _log.Error($"Rahmen: Lage nicht an die Hauptseite gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Bei Activated des Hauptfensters: höchstens alle 5 s im Thread-Pool prüfen, ob eine Zentrale läuft,
    /// dann frame-state. Wirft nie.</summary>
    private void CheckCentralOnActivation()
    {
        try
        {
            if (_centralChecking || _closed || _closeState != CloseState.Open || _startup.CockpitsFolder is not { } folder) return;
            var now = Environment.TickCount64;
            if (_centralCheckedAt != long.MinValue && now - _centralCheckedAt < CentralCheckIntervalMs) return;
            _centralCheckedAt = now;
            _centralChecking = true;
            _ = CheckCentralAsync(folder);
        }
        catch (Exception ex)
        {
            _centralChecking = false;
            _log.Error($"Rahmen: Prüfung „läuft eine Zentrale?“ nicht angestoßen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Die Prüfung selbst (Thread-Pool); ihr Ergebnis gilt nur, wenn seit ihrem Beginn kein Befehl der Zentrale und
    /// keine Antwort auf eine Bitte kam.</summary>
    private async Task CheckCentralAsync(string folder)
    {
        var token = _lifetime.Token;
        var generation = _central.BeginCheck();
        try
        {
            var running = await Task.Run(
                () => CentralHandoff.FindCentral(CockpitStatusStore.ReadAll(folder, CockpitStatusStore.IsAlive, deleteDead: false)) is not null,
                token);
            if (_closed) return;
            if (_central.ApplyCheck(generation, running))
                SendFrameState();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Fenster geschlossen.
        }
        catch (Exception ex)
        {
            if (_frameFailures.ShouldLog())
                _log.Error($"Rahmen: Prüfung „läuft eine Zentrale?“ gescheitert ({_frameFailures.Count}. Fehler): {ex.GetType().Name}\n{ex.StackTrace}");
        }
        finally
        {
            _centralChecking = false;
        }
    }

    // ── Fensternachrichten (WndProc, OnStateChanged) ────────────────────────────────────────────────────────────

    /// <summary>Neue Erkennung für ein Einlegen, gleich im Zustand „Platzierung“.</summary>
    private OwnerPlacementWatch NewFrameWatch()
    {
        // Grundlinie „angedockt“ nach der eigenen Lage (ein vorher angedocktes Cockpit löst sich nicht selbst).
        var watch = new OwnerPlacementWatch(new MainPlacementProbe(this), maximizeRequested: false, arrangedBaseline: true);
        watch.BeginPlacing();
        _frameWatch = watch;
        return watch;
    }

    private void CheckFrame()
    {
        if (_frameWatch is { } watch && !_frameDpiPending)
            OnFrameOwnerChanged(watch.Check());
    }

    /// <summary>WM_ENTERSIZEMOVE: Beginn der modalen Schleife.</summary>
    private void FrameEnterSizeMove() => _frameWatch?.EnterSizeMove();

    /// <summary>WM_EXITSIZEMOVE: am Ende der Schleife entscheiden.</summary>
    private void FrameExitSizeMove()
    {
        if (_frameWatch is { } watch)
            OnFrameOwnerChanged(watch.ExitSizeMove());
    }

    /// <summary>WM_DPICHANGED: im Rahmen außerhalb eigener Platzierung und des Ziehens ruht die
    /// Erkennung bis zum Dispatcher. Wirft nie.</summary>
    private void OnFrameDpiChanged()
    {
        if (_frameState != CockpitFrameStates.Framed || _frameDpiPending
            || _frameWatch is not { Placing: false, SizeMove: false })
            return;
        _frameDpiPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(AfterFrameDpiChanged));
    }

    private void AfterFrameDpiChanged()
    {
        try
        {
            _frameDpiPending = false;
            if (_closed || _closeState != CloseState.Open || _frameState != CockpitFrameStates.Framed
                || _frame is not { } frame || _frameWatch is null)
                return;
            if (FrameRestore.SameScreen(ScreenList.Query(), frame.Rect, ScreenList.WindowRect(_hwnd)))
            {
                _log.Info("Rahmen: nach Wechsel der Skalierung neu gelegt.");
                PlaceIntoFrame(frame.Rect, raise: false);
            }
            else
            {
                OnFrameOwnerChanged(OwnerPlacementChange.Moved);
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Rahmen: Nachsetzen nach Wechsel der Skalierung gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private void OnFrameOwnerChanged(OwnerPlacementChange change)
    {
        if (change == OwnerPlacementChange.None || _frameState != CockpitFrameStates.Framed) return;
        _frameState = CockpitFrameStates.Detached;
        _frameAfter = _frame;    // aus dem Rahmen maximiert oder angedockt → Normallage ist der Rahmen (AfterFrame)
        _frame = null;
        _frameWatch = null;
        _frameShowPending = null;
        _pendingFrameRelay = null;
        _beside = null;
        _besideWindow = null;
        _log.Info("Rahmen: gelöst (von Hand).");
        Dispatcher.BeginInvoke(new Action(OnFrameStateChanged));
    }

    // ── Agentenfenster im Rahmen ─────────────────────────────────────────────────────────────────────────

    /// <summary>Im Rahmen das Rahmenrechteck als Fläche des Cockpits, sonst null.</summary>
    private PixelRect? FramedRect() => _frameState == CockpitFrameStates.Framed && _frame is { } frame ? frame.Rect : null;

    /// <summary>Eigene Lage des Hauptfensters: im Rahmen unter Own der Erkennung, danach das Rechteck merken;
    /// außerhalb einfach ausführen. Gibt das Ergebnis von <paramref name="place"/> zurück.</summary>
    private T OwnMainPlacement<T>(Func<T> place)
    {
        if (_frameWatch is not { } watch) return place();
        var result = default(T)!;
        watch.Own(() =>
        {
            result = place();
            return true;
        });
        if (ReferenceEquals(_frameWatch, watch))
        {
            watch.RememberSetRect();
            _frame?.RememberSet(_hwnd);   // letzte eigene Lage im Rahmen
        }
        return result;
    }

    private WindowPlacement? PeekBesideOriginalForFrame()
    {
        var original = (_beside ?? _maximizeLater)?.OriginalIfUnchanged(_hwnd, _log, forFrame: true);
        if (original is null && _frameMaximizeLater is { } pending)
            original = pending.OriginalIfUnchanged(_hwnd);
        return original;
    }

    /// <summary>Lage nach dem Rahmen: <paramref name="after"/> = der verlassene Rahmen (Lage
    /// davor, letzte eigene Lage), <paramref name="besideOriginal"/> = Lage vor einem danach begonnenen „neben“ (dann gilt
    /// sie als „jetzt“; unbewegt, wenn sie die letzte eigene Lage ist). null = keine (window.json bleibt; keine Lage
    /// davor).</summary>
    private WindowPlacement? ResolveAfterFrame(FrameArrangement after, WindowPlacement? besideOriginal)
    {
        // Nie gemessen (Start im Rahmen, vor dem ersten Abschluss minimiert gelöst): die Lage könnte der Rahmen sein, also die
        // Lage davor (ohne sie nichts) – nie ein Rahmenrechteck.
        if (after.SetShape is not { } set)
            return after.Before;
        var frameNormal = after.FrameNormal;
        bool unmoved;
        WindowPlacement? current;
        if (besideOriginal is not null)
        {
            // Lage vor einem „neben“ = die letzte eigene Lage oder der volle Rahmen: das Cockpit stand noch im Rahmen.
            current = besideOriginal;
            unmoved = !besideOriginal.Maximized
                      && (FrameRestore.SameNormal(besideOriginal, set.NormalRect)
                          || (frameNormal is { } frame && FrameRestore.SameNormal(besideOriginal, frame)));
        }
        else
        {
            current = WindowPlacementStore.Read(_hwnd, _log);
            // minimiert aus „maximiert“ (WPF_RESTORETOMAXIMIZED, in Read als maximiert) gilt als bewegt.
            unmoved = FrameArrangement.ReadShape(_hwnd) is { } now
                      && FrameRestore.Unmoved(set, now, restoresMaximized: current?.Maximized == true);
        }
        return FrameRestore.AfterFrame(after.Before, set.NormalRect, unmoved, current, frameNormal);
    }

    /// <summary>Nach dem Legen bzw. Lösen: das Agentenfenster, das „neben“ kam, wieder neben das Cockpit,
    /// wenn die Regeln es so wollen und es folgen kann (Rückruf der Registry, UI-Thread). Nach dem Legen nur, solange das
    /// Cockpit im Rahmen liegt; nach dem Lösen
    /// (<paramref name="afterRelease"/>) nach den Regeln ohne Rahmen. Wirft nie.</summary>
    private void RelayBesideInFrame(AgentWindow window, IReadOnlyList<CockpitEntry>? entries, bool afterRelease, bool raise = true)
    {
        try
        {
            if (_closed || _closeState != CloseState.Open || !ReferenceEquals(_agentWindow, window) || _beside is not null
                || _frameMaximizeLater is not null)
                return;
            if (!afterRelease && _frameState != CockpitFrameStates.Framed) return;
            var framedRect = FramedRect();
            var mainRect = framedRect ?? WindowPosition.FrameBounds(_hwnd) ?? ScreenList.WindowRect(_hwnd) ?? MainWindowRectFallback();
            var layout = AgentWindowLayout.Choose(new AutoLayoutInput(
                ScreenList.Query(), mainRect, framedRect is null && WindowState == WindowState.Maximized,
                WindowState == WindowState.Minimized, entries ?? [], Environment.ProcessId,
                _config.MonitorSingleScreen, _config.MonitorScreen));
            if (layout.Kind != AutoLayoutKind.Beside)
            {
                _log.Info($"Rahmen: Agentenfenster bleibt, wo es ist ({layout.Rule}).");
                return;
            }
            // das Cockpit nur schmal, wenn das Agentenfenster tatsächlich daneben geht.
            if (FrameRestore.BesideTarget(layout, window.CanPlaceVisible()) is not { } target)
            {
                _log.Info("Rahmen: Agentenfenster bleibt, wo es ist (vom Owner gelegt, maximiert oder minimiert).");
                return;
            }
            var previous = _maximizeLater;
            _maximizeLater = null;
            var beside = OwnMainPlacement(() => BesideArrangement.Begin(_hwnd, target, _log, previous));
            if (beside is null)
            {
                _maximizeLater = previous;   // nichts geändert
                return;
            }
            _beside = beside;
            _besideWindow = window;
            window.PlaceVisible(layout.AgentRect);   // ohne Aktivieren (CanPlaceVisible war eben wahr)
            if (framedRect is not null && raise)     // nach FrameStay bleibt auch das Agentenfenster in der Z-Reihenfolge
                RaiseAgentWindowInFrame();
            _log.Info(framedRect is not null
                          ? "Rahmen: Agentenfenster neben dem Cockpit im Rahmen." // de: Protokoll
                          : "Rahmen: Agentenfenster wieder neben dem Cockpit."); // de: Protokoll
        }
        catch (Exception ex)
        {
            _log.Error($"Rahmen: Agentenfenster nicht neu gelegt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Ein Agentenfenster „neben“ dem Cockpit im Rahmen über die Zentrale heben (ohne Aktivieren).</summary>
    private void RaiseAgentWindowInFrame()
    {
        if (_frameState != CockpitFrameStates.Framed || _beside is null || _besideWindow is not { } window
            || !ReferenceEquals(_agentWindow, window))
            return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != 0)
            WindowPosition.RaiseNoActivate(handle);
    }

    // ── Beenden (OnClosing) ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Beenden (Kopf, „Beenden“): true = der Rahmen entscheidet über window.json; <paramref name="placement"/> =
    /// was zu schreiben ist (null = nichts). false = wie bisher („neben“ bzw. Save). Ändert das Fenster nicht. Wirft
    /// nie.</summary>
    private bool EndFrameForClosing(out WindowPlacement? placement)
    {
        placement = null;
        try
        {
            if (_frameState == CockpitFrameStates.Framed && _frame is { } frame)
            {
                // Der Rahmen umschließt „neben“: dessen Lage davor ist eine Rahmenlage und kommt nie nach window.json.
                _beside = null;
                _besideWindow = null;
                _maximizeLater = null;
                _frameMaximizeLater = null;
                _frameAfter = null;
                _pendingFrameRelay = null;
                _frameWatch = null;
                _frameShowPending = null;
                _frame = null;
                placement = frame.Before;
                _log.Info(placement is null
                              ? "Rahmen: window.json bleibt unverändert (keine Lage vor dem Rahmen)." // de: Protokoll
                              : "Rahmen: window.json bekommt die Lage vor dem Rahmen."); // de: Protokoll
                return true;
            }
            if (_frameMaximizeLater is { } pending)
            {
                _frameMaximizeLater = null;
                if (pending.OriginalIfUnchanged(_hwnd) is { } original)
                {
                    placement = original;
                    _log.Info("Rahmen: window.json bekommt die Lage vor dem Rahmen („maximiert“ wartete).");
                    return true;
                }
            }
            if (_frameAfter is { } after)
            {
                // nach detach oder Lösen von Hand nie ein Rahmen- oder Spaltenrechteck. Ein danach begonnenes „neben“
                // endet hier (wie EndBesideForClosing); seine Lage davor gilt als „jetzt“.
                _frameAfter = null;
                var besideOriginal = _beside is not null || _maximizeLater is not null ? EndBesideForClosing() : null;
                placement = ResolveAfterFrame(after, besideOriginal);
                _log.Info(placement is null
                              ? "Rahmen: window.json bleibt unverändert (keine Lage vor dem Rahmen)." // de: Protokoll
                              : "Rahmen: window.json bekommt die Lage nach den Regeln des Rahmens."); // de: Protokoll
                return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            _log.Error($"Rahmen: Lage beim Beenden nicht ermittelt: {ex.GetType().Name}\n{ex.StackTrace}");
            return false;
        }
    }

    private static string FramePlacedLine(PixelRect rect, bool minimized = false) =>
        string.Create(CultureInfo.InvariantCulture,
                      $"Rahmen: gelegt ({rect.Right - rect.Left} × {rect.Bottom - rect.Top}{(minimized ? "; bleibt minimiert" : "")})."); // de: Protokoll

    private static string FrameRejectedLine(FrameRectCheck check) => check == FrameRectCheck.TooSmall
        ? "Rahmen: Rechteck verworfen (zu klein)." // de: Protokoll
        : "Rahmen: Rechteck verworfen (außerhalb)."; // de: Protokoll

    /// <summary>Werte des Hauptfensters für die Erkennung (Win32 am Handle; „verfügbar“ = offen, nicht schließend, mit
    /// Handle).</summary>
    private sealed class MainPlacementProbe(MainWindow window) : IWindowPlacementProbe
    {
        public bool Available => !window._closed && window._closeState == CloseState.Open && window._hwnd != 0;
        public PixelRect? WindowRect => ScreenList.WindowRect(window._hwnd);
        public bool IsMaximized => WindowPosition.IsMaximized(window._hwnd);
        public bool IsMinimized => WindowPosition.IsMinimized(window._hwnd);
        public bool IsArranged => WindowPosition.IsArranged(window._hwnd);
    }
}
