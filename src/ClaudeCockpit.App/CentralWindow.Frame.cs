// CentralWindow.Frame.cs – Rahmen der Zentrale: Rechteck der Seite in physische Pixel, Plan (CentralFrameBook), Befehle an die
//                          Cockpits (austauschen, nebeneinander, lösen, zurücklegen), Folgen, Abgleich, Eintrag in
//                          agent-windows.json, detach beim Schließen
// Stand: 2026-12-07
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private const long FollowGapMs = 250;                                        // Folgen höchstens alle 250 ms
    private static readonly TimeSpan WindowFollowDelay = TimeSpan.FromMilliseconds(150);   // nach Fensternachrichten
    private static readonly TimeSpan RegistryMutexWait = TimeSpan.FromSeconds(2);          // wie im Hauptfenster

    private static readonly TimeSpan RecheckMargin = TimeSpan.FromMilliseconds(100);       // nach dem Ende der Frist

    private readonly CentralFrameBook _frames = new(Now);
    private readonly SemaphoreSlim _frameFlows = new(1, 1);   // ein Ablauf des Rahmens zur Zeit
    private readonly FailureLogGate _frameMeLog = new();      // Zeilen zu „In den Rahmen“ eines Cockpits
    private readonly CentralRegistryState _registry = new();  // Eintrag in agent-windows.json
    private readonly object _frameSendGate = new();           // Senden von frame/frame-stay gegen detach beim Schließen
    private bool _frameSendsClosed;                           // unter _frameSendGate: kein frame mehr
    private int _frameSends;                                  // gesendete frame (Interlocked; für die Zeilen)

    // Nur UI-Thread.
    private CentralFrameBoundsMessage? _frameCss;             // letzte Meldung der Seite
    private DispatcherTimer? _followTimer;
    private DispatcherTimer? _recheckTimer;                   // Neulesen nach der Frist eines eigenen Frame
    private long _followedAt = long.MinValue;                 // Environment.TickCount64 des letzten Folgens
    private bool _centralWasMinimized;                        // letzter WindowState war „minimiert“
    private bool _followRestored;                             // das nächste Folgen kommt aus dem Wiederherstellen
    private int _frameVersionShown = -1;                      // CentralFrameBook.Version der Zeilen in _sessionViews
    private (int Framed, int Columns) _frameLogged;
    private (int Width, int Height, int MaxColumns, FrameRectCheck Check)? _areaLogged;
    private Task _registryQueue = Task.CompletedTask;

    // ── Einrichten und Schließen ──────────────────────────────────────────────────────────────────────────────

    /// <summary>SourceInitialized (nach den Lesern): Folgen beim Wiederherstellen, Eintrag in agent-windows.json.</summary>
    private void StartFrameParts()
    {
        StateChanged += (_, _) => Guarded("Rahmen beim Wiederherstellen", () =>   // de: Protokoll
        {
            var minimized = WindowState == WindowState.Minimized;
            // nur das Wiederherstellen aus „minimiert“ legt bei gleicher Fläche nach.
            if (_centralWasMinimized && !minimized) _followRestored = true;
            _centralWasMinimized = minimized;
            if (!minimized) ScheduleFollow(WindowFollowDelay);
        });
        QueueCentralRegistryUpdate();
    }

    /// <summary>Closing: kein frame mehr, detach an jedes gerahmte Cockpit, Eintrag
    /// entfernen, Zeitgeber aus. Wirft nie.</summary>
    private void StopFrameParts()
    {
        // Ein Ablauf im Thread-Pool, der gerade sendet, ist danach fertig; jeder spätere frame wird abgelehnt – so kommt kein
        // frame nach dem detach an (sonst wäre das Cockpit wieder „framed“ ohne Zentrale).
        lock (_frameSendGate) _frameSendsClosed = true;
        Guarded("detach an die Cockpits im Rahmen", DetachFramed);   // de: Protokoll
        Guarded("Eintrag in agent-windows.json entfernen", QueueCentralRegistryRemove);   // de: Protokoll
        _followTimer?.Stop();
        _recheckTimer?.Stop();
    }

    /// <summary>Closed: höchstens 1 s auf das Entfernen des Eintrags warten (der Prozess endet gleich danach).</summary>
    private void ReleaseFrameParts() => Guarded("Eintrag in agent-windows.json", () =>   // de: Protokoll
    {
        if (!_registryQueue.Wait(StatusRemoveWait))
            Log.Warn($"{LogPrefix}Eintrag in agent-windows.json beim Beenden nicht rechtzeitig entfernt.");
    });

    /// <summary>detach an alle gerahmten Cockpits (Plan und Statusdateien), ohne zu warten.</summary>
    private void DetachFramed()
    {
        var targets = new Dictionary<int, long>();
        foreach (var window in _frames.FramedWindows()) targets[window.Key.Pid] = window.Hwnd;
        foreach (var c in _book.Cockpits)
            if (c is { Kind: CockpitStatusKinds.Session, Frame: CockpitFrameStates.Framed } && c.Hwnd != 0)
                targets.TryAdd(c.Pid, c.Hwnd);
        if (targets.Count == 0) return;
        var sent = targets.Count(t => CentralChannel.Send(t.Value, t.Key, CentralCommand.Detach));
        Log.Info($"{LogPrefix}Rahmen: detach an {sent} von {targets.Count} Cockpits (die Zentrale schließt).");
    }

    // ── Wege der Seite ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>central-frame-bounds: merken und (gedrosselt) folgen.</summary>
    private void OnFrameBounds(CentralFrameBoundsMessage bounds)
    {
        if (IsClosed || _closing) return;
        _frameCss = bounds;
        ScheduleFollow(TimeSpan.Zero);
    }

    /// <summary>central-side-toggle (Strg+Klick bzw. Strg+Leertaste).</summary>
    private void SideToggle(CentralSideToggleMessage toggle)
    {
        const string type = "central-side-toggle";
        var folderKnown = toggle.SessionId is not { } id || UrlPolicy.CheckLocalPath(_book.Find(id)?.Cwd) is not null;
        var agents = _book.Agents;
        _ = RunFrameFlowAsync($"„{type}“", ct => CentralSessionActions.SideToggleAsync(toggle.SessionId, toggle.Pid, toggle.Raise,   // de: Protokoll
            folderKnown, agents, _frames, ActionSteps(type, toggle.SessionId, inFrameFlow: true), ct));
    }

    /// <summary>central-side-with: diese Zeile Spalte 1, die gewählte Spalte 2;
    /// eine ruhende wird in Spalte 1 fortgesetzt (Ordner bekannt wie bei central-side-toggle); nichts kommt nach vorn.</summary>
    private void SideWith(CentralSideWithMessage with)
    {
        const string type = "central-side-with";
        var folderKnown = with.SessionId is not { } id || UrlPolicy.CheckLocalPath(_book.Find(id)?.Cwd) is not null;
        var agents = _book.Agents;
        _ = RunFrameFlowAsync($"„{type}“", ct => CentralSessionActions.SideWithAsync(with.SessionId, with.Pid, with.WithSessionId,   // de: Protokoll
            with.WithPid, folderKnown, agents, _frames, ActionSteps(type, with.SessionId, inFrameFlow: true), ct));
    }

    /// <summary>central-side-front (alle Spalten nach vorn, Fokusspalte zuletzt).</summary>
    private void SideFront(CentralSideFrontMessage sideFront)
    {
        const string type = "central-side-front";
        var agents = _book.Agents;
        _ = RunFrameFlowAsync($"„{type}“", ct => CentralSessionActions.SideFrontAsync(sideFront.SessionId, sideFront.Pid, agents,   // de: Protokoll
            _frames, ActionSteps(type, inFrameFlow: true), ct));
    }

    /// <summary>central-side-end.</summary>
    private void SideEnd()
    {
        const string type = "central-side-end";
        _ = RunFrameFlowAsync($"„{type}“", ct => CentralSessionActions.SideEndAsync(_frames, ActionSteps(type, inFrameFlow: true), ct));   // de: Protokoll
    }

    /// <summary>central-release.</summary>
    private void ReleaseRow(string? sessionId, int? pid)
    {
        const string type = "central-release";
        var agents = _book.Agents;
        _ = RunFrameFlowAsync($"„{type}“", ct => CentralSessionActions.ReleaseAsync(sessionId, pid, agents, _frames,   // de: Protokoll
            ActionSteps(type, inFrameFlow: true), ct));
    }

    /// <summary>central-reframe bzw. CentralFrameMe (<paramref name="type"/>).</summary>
    private void ReframeRow(string type, string? sessionId, int? pid)
    {
        var agents = _book.Agents;
        _ = RunFrameFlowAsync($"„{type}“", ct => CentralSessionActions.ReframeAsync(sessionId, pid, agents, _frames,   // de: Protokoll
            ActionSteps(type, inFrameFlow: true), ct));
    }

    /// <summary>Befehl CentralFrameMe eines Cockpits (Prozessnummer aus dem lParam, CentralCommands.AcceptsLParam): wie
    /// „In den Rahmen“; die Zentrale kommt nicht nach vorn.</summary>
    private void FrameMe(int pid)
    {
        if (_frameMeLog.ShouldLog()) Log.Info($"{LogPrefix}Bitte „In den Rahmen“ eines Cockpits angenommen.");
        ReframeRow("central-frame-me", null, pid);
    }

    private void SetCentralArea(string area)
    {
        if (IsClosed || _closing) return;
        SetFilesArea(area);
        if (!SetTasksArea(area)) return;
        Log.Info($"{LogPrefix}Bereich „{area}“.");   // feste Werte (CentralAreas)
        RefreshCatalogScope();
        UpdateArtifactsStage();
        if (area == CentralAreas.Stats)
        {
            _stats?.EnterHints();
            _stats?.RequestOverview();
        }
        UpdateStatsStage();
    }

    /// <summary>Startsperre für Strg+Klick auf eine ruhende Sitzung (UI-Thread, aus dem Schritt BeginStart): CentralStartGate wie
    /// jeder Start; die Sperre hebt EndStart auf.</summary>
    private bool BeginFrameStart(string type)
    {
        if (!AcceptStart(type, HostMessages.FrameScope)) return false;   // „Ein Cockpit startet noch“ mit scope „frame“
        _startBusy = true;
        return true;
    }

    /// <summary>Ein Ablauf des Rahmens (Kopf): einer zur Zeit, dann feste Zeile und der neue Stand. Wirft nie.</summary>
    private async Task RunFrameFlowAsync(string label, Func<CancellationToken, Task<CentralActionOutcome>> flow)
    {
        if (IsClosed || _closing || _startup.Options is null) return;
        var token = _sessionsLifetime.Token;
        try
        {
            CentralActionOutcome outcome;
            await _frameFlows.WaitAsync(token);
            try
            {
                outcome = await flow(token);
            }
            finally
            {
                _frameFlows.Release();
            }
            Log.Info($"{LogPrefix}{label}: {OutcomeText(outcome)}");
            if (outcome is CentralActionOutcome.FrontFailed or CentralActionOutcome.NotFound) _statusWatcher?.Refresh();
            ApplyFrameChange();
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested || _startLifetime.IsCancellationRequested)
        {
            // Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{label} nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private static string OutcomeText(CentralActionOutcome outcome) => outcome switch
    {
        CentralActionOutcome.BroughtToFront => "Cockpit nach vorn geholt.",   // de: Protokoll
        CentralActionOutcome.FrontFailed => "Cockpit kam nicht nach vorn; Statusdateien neu.",   // de: Protokoll
        CentralActionOutcome.NotFound => "kein lebendes Cockpit; Statusdateien neu.",   // de: Protokoll
        CentralActionOutcome.FrameRefused => "abgelehnt (Hinweis gezeigt); nichts bewegt.",   // de: Protokoll
        CentralActionOutcome.Arranged => "Cockpits gelegt; nichts nach vorn geholt.",   // de: Protokoll
        CentralActionOutcome.NothingToDo => "nichts zu tun; nichts bewegt.",
        CentralActionOutcome.SideExists => "Nebeneinander besteht schon; nichts bewegt.",   // de: Protokoll
        CentralActionOutcome.Elsewhere => "Sitzung läuft in einem anderen Programm (Hinweis gezeigt).",   // de: Protokoll
        CentralActionOutcome.InBackground => "Sitzung läuft im Hintergrund (Hinweis gezeigt).",   // de: Protokoll
        CentralActionOutcome.Gone => "Hintergrund-Sitzung nicht mehr zu öffnen (Hinweis gezeigt).",   // de: Protokoll
        CentralActionOutcome.Started => "Sitzung im Rahmen gestartet.",   // de: Protokoll
        _ => "kein Start.",   // de: Protokoll
    };

    // ── Befehle, Starts, Stand ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Schritt Frame (jeder Thread): Rechteck in den lParam (FrameLayout.EncodeRect), CentralChannel.Send mit
    /// AllowSetForegroundWindow – Code Frame (legen und heben) bzw. FrameStay (legen ohne Heben) nach FrameSend.Raise. false, wenn das Fenster weg ist, das Rechteck nicht kodierbar ist oder die Zentrale schließt.</summary>
    private bool SendFrame(FrameSend send)
    {
        nint lParam;
        try
        {
            lParam = FrameLayout.EncodeRect(send.Rect);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
        var command = send.Raise ? CentralCommand.Frame : CentralCommand.FrameStay;
        lock (_frameSendGate)
        {
            if (_frameSendsClosed || !CentralChannel.Send(send.Hwnd, send.Key.Pid, command, lParam)) return false;
        }
        Interlocked.Increment(ref _frameSends);
        return true;
    }

    /// <summary>Start aus der Zentrale im Rahmen (Kopf, „Starts im Rahmen“): mit gültigem Rahmen dessen Rechteck, danach Expect
    /// (vorn); sonst wie bisher an der Lage aus window.json, bei einer gemeldeten, aber ungültigen Fläche nach dem Start mit dem
    /// Hinweis CentralFrameStartOutside. Kein Ablauf des Rahmens: Hinweise ohne scope. UI-Thread.</summary>
    private async Task<int?> LaunchFramedAsync(string type, string folder, StartPlan plan)
    {
        var rect = _frames.StartRect(FrameStartRole.Front);
        var outside = rect is null && _frames.Area is { Ok: false };
        var pid = await LaunchAsync(type, folder, plan, rect);
        if (pid is { } started && rect is { } r)
        {
            await CentralSessionActions.SendDecisionAsync(_frames.Expect(started, FrameStartRole.Front, r, raise: false), _frames,
                                                          ActionSteps(type), _sessionsLifetime.Token);
            ApplyFrameChange();
        }
        else if (pid is not null && outside)
        {
            Banner("info", HostTexts.CentralFrameStartOutside);   // kein Ablauf des Rahmens: ohne scope
        }
        return pid;
    }

    /// <summary>Abgleich bei jedem Lesen der Statusdateien (UI-Thread, aus OnCockpitsRead): minimiert nur der Plan, keine Befehle; fiel ein „nicht gerahmt“ in die Frist eines eigenen Frame, nach ihrem
    /// Ende neu lesen. Ein Cockpit, das in der Lesung fehlt, fragt der Schritt IsAlive.</summary>
    private void ReconcileFrames(IReadOnlyList<CockpitStatus> cockpits)
    {
        if (IsClosed || _closing || _startup.Options is null) return;
        var minimized = WindowState == WindowState.Minimized || WindowPosition.IsMinimized(Hwnd);
        _ = SendFramesLoggedAsync("Spalten neu verteilt", async () =>
        {
            var decision = await CentralSessionActions.ReconcileAsync(cockpits, _frames, ActionSteps("Abgleich"),
                                                                      _sessionsLifetime.Token, centralMinimized: minimized);
            if (decision.Recheck is { } after) ScheduleFrameRecheck(after);
        });
    }

    /// <summary>Neulesen der Statusdateien nach dem Ende der Frist eines eigenen Frame. UI-Thread.</summary>
    private void ScheduleFrameRecheck(TimeSpan after)
    {
        if (IsClosed || _closing) return;
        StartOneShot(ref _recheckTimer, after + RecheckMargin, () =>
        {
            if (!IsClosed && !_closing) _statusWatcher?.Refresh();
        });
    }

    /// <summary>Ablauf ohne Taste (Folgen, Abgleich) mit einer Zeile, wenn Befehle hinausgingen. Wirft nie.</summary>
    private async Task SendFramesLoggedAsync(string what, Func<Task> run)
    {
        var before = Volatile.Read(ref _frameSends);
        try
        {
            await run();
            var sent = Volatile.Read(ref _frameSends) - before;
            if (sent > 0) Log.Info($"{LogPrefix}Rahmen: {what} ({sent.ToString(CultureInfo.InvariantCulture)} Befehle frame).");
            ApplyFrameChange();
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested)
        {
            // Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Rahmen: {what} nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Neuer Plan (Kopf, „Stand an die Seite“): Marken, Schlüssel der Drossel, central-state. UI-Thread.</summary>
    private void ApplyFrameChange()
    {
        if (IsClosed || _closing) return;
        var version = _frames.Version;
        if (version == _frameVersionShown) return;
        _frameVersionShown = version;
        var plan = _frames.Plan;
        if (plan.Framed.Count != _frameLogged.Framed)
            Log.Info($"{LogPrefix}Rahmen an {plan.Framed.Count.ToString(CultureInfo.InvariantCulture)} Cockpits.");
        if (plan.Columns.Count != _frameLogged.Columns)
            Log.Info(plan.Columns.Count >= 2
                ? $"{LogPrefix}Nebeneinander mit {plan.Columns.Count.ToString(CultureInfo.InvariantCulture)} Spalten."   // de: Protokoll
                : $"{LogPrefix}Nebeneinander beendet.");   // de: Protokoll
        _frameLogged = (plan.Framed.Count, plan.Columns.Count);
        _sessionViews = _frames.Decorate(_book.Views);
        _sessionKey = CentralStateThrottle.StateKey(_sessionViews);   // Lagewechsel an der Sekunde vorbei
        RefreshCatalogScope();   // die Spalten des Nebeneinanders sind der Umfang von „side“
        RefreshStatsOrder();     // neue Spalten zählen zuerst, ab dem nächsten Projekt
        QueueCentralState();
    }

    // ── Messen und Folgen ────────────────────────────────────────────────────────────────────────

    /// <summary>Folgen planen (Kopf, „Rechteck“): höchstens alle 250 ms, frühestens <paramref name="minDelay"/>; eine
    /// ausstehend (sie misst den Stand von dann). UI-Thread.</summary>
    private void ScheduleFollow(TimeSpan minDelay)
    {
        if (IsClosed || _closing || _startup.Options is null) return;
        var sinceLast = _followedAt == long.MinValue ? FollowGapMs : Environment.TickCount64 - _followedAt;
        var waitMs = Math.Max(minDelay.TotalMilliseconds, FollowGapMs - sinceLast);
        StartOneShot(ref _followTimer, TimeSpan.FromMilliseconds(Math.Max(1, waitMs)), FollowNow);
    }

    /// <summary>Messen und folgen (Kopf, „Folgen“); nie während des Ziehens, nie minimiert.</summary>
    private void FollowNow()
    {
        if (IsClosed || _closing || _startup.Options is null || _inSizeMove) return;
        if (WindowState == WindowState.Minimized || WindowPosition.IsMinimized(Hwnd)) return;
        _followedAt = Environment.TickCount64;
        QueueCentralRegistryUpdate();
        var restored = _followRestored;   // das erste Folgen nach dem Wiederherstellen verbraucht die Marke, auch ohne Fläche
        _followRestored = false;
        if (MeasureFrameArea() is not { } area) return;
        LogFrameArea(area);
        _ = SendFramesLoggedAsync("Cockpits folgen",
            () => CentralSessionActions.FollowAsync(area, _frames, ActionSteps("Folgen"), _sessionsLifetime.Token, restored));
    }

    /// <summary>Rahmenfläche in Gerätepixeln (Kopf, „Rechteck“); ohne Meldung der Seite oder ohne Anzeige null.</summary>
    private CentralFrameArea? MeasureFrameArea()
    {
        if (_frameCss is not { } css || WebViewContainer.Visibility != Visibility.Visible) return null;
        if (PresentationSource.FromVisual(WebViewContainer) is null) return null;
        try
        {
            var topLeft = WebViewContainer.PointToScreen(new Point(css.X, css.Y));
            var bottomRight = WebViewContainer.PointToScreen(new Point(css.X + css.Width, css.Y + css.Height));
            int left = Round(topLeft.X), top = Round(topLeft.Y);
            var rect = new PixelRect(left, top, Math.Max(left, Round(bottomRight.X)), Math.Max(top, Round(bottomRight.Y)));
            return CentralFrameArea.For(rect, ScreenList.Query());
        }
        catch (InvalidOperationException)
        {
            return null;   // nicht mehr mit einer Quelle verbunden (Fenster schließt)
        }

        static int Round(double v) => (int)Math.Clamp(Math.Round(v), int.MinValue / 2, int.MaxValue / 2);
    }

    /// <summary>Zeile zur Fläche nur bei geänderter Größe, Spaltenzahl oder Prüfung (Zahlen, keine Lage).</summary>
    private void LogFrameArea(CentralFrameArea area)
    {
        var width = area.Rect.Right - area.Rect.Left;
        var height = area.Rect.Bottom - area.Rect.Top;
        var key = (width, height, area.MaxColumns, area.Check);
        if (_areaLogged == key) return;
        _areaLogged = key;
        var check = area.Check switch
        {
            FrameRectCheck.OffScreen => " (auf keinem Bildschirm)",   // de: Protokoll
            FrameRectCheck.TooSmall => " (zu klein)",
            _ => "",
        };
        Log.Info($"{LogPrefix}Rahmen {width.ToString(CultureInfo.InvariantCulture)} × {height.ToString(CultureInfo.InvariantCulture)} px, "
                 + $"höchstens {area.MaxColumns.ToString(CultureInfo.InvariantCulture)} Spalten{check}.");   // de: Protokoll
    }

    // ── agent-windows.json ────────────────────────────────────────────────────────────────────────────

    /// <summary>Eintrag mit dem Bildschirm der Zentrale, wenn er sich geändert hat oder das letzte Schreiben scheiterte.</summary>
    private void QueueCentralRegistryUpdate()
    {
        if (IsClosed || _closing || Hwnd == 0) return;
        var screens = ScreenList.Query();
        if ((WindowPosition.FrameBounds(Hwnd) ?? ScreenList.WindowRect(Hwnd)) is not { } rect
            || AgentWindowLayout.ScreenOf(screens, rect) is not { } screen) return;
        var bounds = screen.Bounds;
        if (!_registry.Begin(bounds)) return;
        var registry = _registry;
        var own = new CockpitEntry(Environment.ProcessId, _processStarted, bounds, null);
        var path = AgentWindowRegistry.DefaultPath;
        var log = Log;
        var prefix = LogPrefix;
        var size = $"{(bounds.Right - bounds.Left).ToString(CultureInfo.InvariantCulture)} × "
                   + (bounds.Bottom - bounds.Top).ToString(CultureInfo.InvariantCulture);
        _registryQueue = _registryQueue.ContinueWith(_ =>
        {
            var ok = false;
            try
            {
                ok = AgentWindowRegistry.Update(path, own, AgentWindowRegistry.IsAlive, RegistryMutexWait) is not null;
                log.Info(ok
                    ? $"{prefix}in agent-windows.json eingetragen (Bildschirm {size})."
                    : $"{prefix}agent-windows.json nicht erreichbar; Agentenfenster sehen den Bildschirm der Zentrale nicht (nächstes Folgen versucht es wieder).");   // de: Protokoll
            }
            catch (Exception ex)
            {
                log.Error($"{prefix}agent-windows.json nicht aktualisiert: {ex.GetType().Name}\n{ex.StackTrace}");
            }
            finally
            {
                registry.Done(bounds, ok);   // erst nach Erfolg gilt der Bildschirm als eingetragen
            }
        }, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
    }

    /// <summary>Eintrag beim Schließen entfernen (Thread-Pool, nach allen offenen Aufrufen); danach keiner mehr.</summary>
    private void QueueCentralRegistryRemove()
    {
        if (!_registry.Stop()) return;   // nie versucht einzutragen (oder schon entfernt)
        var path = AgentWindowRegistry.DefaultPath;
        var pid = Environment.ProcessId;
        var log = Log;
        var prefix = LogPrefix;
        _registryQueue = _registryQueue.ContinueWith(_ =>
        {
            try
            {
                AgentWindowRegistry.Remove(path, pid, RegistryMutexWait);
            }
            catch (Exception ex)
            {
                log.Warn($"{prefix}Eintrag in agent-windows.json nicht entfernt ({ex.GetType().Name}).");
            }
        }, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
    }
}
