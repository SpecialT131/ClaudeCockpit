// MainWindow.TasksWindow.cs – Fenster „Aufgaben“ im Hauptfenster: öffnen bzw. nach vorn holen (Knopf, Toast), Zustand
//                             „offen“ und Punkt am Knopf an die Hauptseite, Changed des Ausführers, Beenden
// Stand: 2026-12-05
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private static readonly TimeSpan TasksDotThrottle = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan TasksDotPollInterval = TimeSpan.FromMinutes(1);

    private TasksWindow? _tasksWindow;                 // höchstens eines je Cockpit
    private bool _tasksWindowShown;                    // seine Seite hat sich gemeldet: tasks-window { open: true }
    private WindowPlacement? _sessionTasksPlacement;
    private int _tasksDot;                             // ungesehene Läufe (tasks-dot count), zuletzt gezählt
    private int _tasksReview;                          // Aufgaben mit „bitte prüfen“
    private readonly UpdateThrottle _tasksDotGate = new(TasksDotThrottle);
    private DispatcherTimer? _tasksDotTimer;           // holt ein gedrosseltes Zählen nach
    private DispatcherTimer? _tasksDotPoll;            // einmal je Minute

    /// <summary>Dienst des Fensters „Aufgaben“ (Konstruktor): null ohne Orte der Aufgaben. Abonniert UnseenChanged und
    /// startet die Minuten-Abfrage des Punkts.</summary>
    private TasksWindowService? CreateTasksService(StartupState startup)
    {
        if (startup.TaskPaths is not { } paths) return null;
        // Arbeitsordner dieses Cockpits; Gesehenes aus dem Tracker (sperrt selbst).
        var folder = UrlPolicy.CheckLocalPath(startup.WorkingDirectory) ?? "";
        Func<(IReadOnlyList<string> Models, string? Effort)>? seen = startup.Hooks is { } hooks
            ? () => (hooks.Tracker.SeenModels(), hooks.Tracker.SessionState().Effort)
            : null;
        var service = new TasksWindowService(paths, _taskRunner, () => _config, _log, folder, seen);
        service.UnseenChanged += OnTasksUnseenChanged;
        _tasksDotTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        _tasksDotTimer.Tick += (_, _) =>
        {
            _tasksDotTimer.Stop();
            RefreshTasksDotNow();
        };
        _tasksDotPoll = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TasksDotPollInterval };
        // auch als Ausführer – „gesehen“ kann ein anderes Cockpit schreiben, ohne dass hier ein
        // Changed kommt.
        _tasksDotPoll.Tick += (_, _) => RequestTasksDot();
        _tasksDotPoll.Start();
        return service;   // das erste Zählen stößt der Konstruktor an (RefreshTasksDotNow), sobald _tasksService gesetzt ist
    }

    // ── Punkt am Knopf ──────────────────────────────────────────────────────────────────────────────────────────

    private void OnTaskRunnerChanged()
    {
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closed) return;
                _tasksWindow?.OfferRunnerChanged();
                RequestTasksDot();
            }));
        }
        catch (Exception ex)
        {
            _log.Warn($"Aufgaben: Änderung des Ausführers nicht weitergereicht ({ex.GetType().Name}).");
        }
    }

    /// <summary>RunEnded des Ausführers (Thread-Pool): Punkt neu zählen. Wirft nie.</summary>
    private void OnTaskRunEndedForDot()
    {
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_closed) RequestTasksDot();
            }));
        }
        catch (Exception ex)
        {
            _log.Warn($"Aufgaben: Ende eines Laufs nicht weitergereicht ({ex.GetType().Name}).");
        }
    }

    /// <summary>Punkt neu zählen, höchstens alle 500 ms (UI-Thread); was dazwischen kommt, holt der Zeitgeber nach.</summary>
    private void RequestTasksDot()
    {
        if (_tasksService is null || _tasksDotTimer is not { } timer || _closed) return;
        var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (_tasksDotGate.IsDue(now))
        {
            timer.Stop();
            RefreshTasksDotNow();
            return;
        }
        if (timer.IsEnabled) return;
        timer.Interval = TasksDotThrottle;
        timer.Start();
    }

    private void RefreshTasksDotNow()
    {
        if (_tasksService is not { } service || _closed) return;
        _tasksDotGate.MarkSent(TimeSpan.FromMilliseconds(Environment.TickCount64));
        _ = service.RefreshUnseenAsync().ContinueWith(
            t => _log.Warn($"Aufgaben: Punkt am Knopf nicht gezählt ({t.Exception?.InnerException?.GetType().Name})."),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>UnseenChanged des Dienstes (Thread-Pool): tasks-dot { count, review } an eine geladene Hauptseite. Wirft nie.</summary>
    private void OnTasksUnseenChanged(int count, int review)
    {
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closed) return;
                _tasksDot = count;
                _tasksReview = review;
                if (_host.IsPageLoaded && _sink is { } sink)
                    sink.Send(HostMessages.TasksDot(count, review));
            }));
        }
        catch (Exception ex)
        {
            _log.Warn($"Aufgaben: Punkt am Knopf nicht weitergereicht ({ex.GetType().Name}).");
        }
    }

    // ── Öffnen ──────────────────────────────────────────────────────────────────────────────────────────────────

    void IRouterWindow.OpenTasksWindow() =>
        // Wie beim Archiv: nie im Ereignis des WebView2, erst nach dem Loslassen der Eingabetaste.
        _ = WaitThenOpenTasksWindowAsync();

    /// <param name="afterOpen">Nach dem Öffnen bzw. Nach-vorn-Holen auf dem UI-Thread; darf nicht
    /// werfen.</param>
    private async Task WaitThenOpenTasksWindowAsync(Action? afterOpen = null)
    {
        try
        {
            await Task.Run(() => HeldKeys.WaitForEnterRelease("Aufgaben", _log)).ConfigureAwait(false); // de: Protokoll
        }
        catch (Exception ex)
        {
            _log.Warn($"Fenster Aufgaben: Warten auf das Loslassen der Eingabetaste gescheitert ({ex.GetType().Name}).");
        }
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                OpenOrFocusTasksWindow(null);
                afterOpen?.Invoke();
            }));
        }
        catch (Exception ex)
        {
            _log.Warn($"Fenster Aufgaben: Öffnen nicht mehr möglich ({ex.GetType().Name}).");
        }
    }

    // ── „Als Aufgabe behalten“ ────────────────────────────────────────────────────────────────────────

    /// <summary>banner-action der Hauptseite (UI-Thread, aus dem Router; Kopf, „Als Aufgabe behalten“): archive-folder geht an
    /// OnArchiveFolderAction; sonst nur keep-cron mit
    /// einer Kennung, die der Publisher selbst vergeben hat (TrackerPublisher.OfferedCron), sonst eine Protokollzeile. Der
    /// Vorschlag entsteht jetzt (AutoTaskDrafts.FromCron mit dem Arbeitsordner des Cockpits und der Modellkennung der
    /// Hauptsitzung), das Fenster öffnet erst nach dem Loslassen der Eingabetaste (der Knopf löst beim Drücken aus) und
    /// bekommt ihn als task-prefill. Ins Protokoll nur die Art des Takts – nie Prompt, Name oder Cron-Ausdruck.</summary>
    void IRouterWindow.BannerAction(string id, string data)
    {
        if (string.Equals(id, BannerActions.ArchiveFolder, StringComparison.Ordinal))
        {
            OnArchiveFolderAction(data);   // „Ordner wählen …“
            return;
        }
        if (!string.Equals(id, BannerActions.KeepCron, StringComparison.Ordinal))
        {
            _log.Info("Hinweisleiste: Aktion ohne Ziel verworfen.");   // der Parser lässt nur bekannte Aktionen durch
            return;
        }
        if (_publisher?.OfferedCron(data) is not { } cron)
        {
            _log.Info("Hinweisleiste: „Als Aufgabe behalten“ zu einer unbekannten oder vergessenen Planung verworfen.");
            return;
        }
        if (_closeState != CloseState.Open || _closed) return;
        var folder = UrlPolicy.CheckLocalPath(_startup.WorkingDirectory) ?? "";
        var modelId = _startup.Hooks?.Tracker.SessionState().ModelId;
        var model = !string.IsNullOrEmpty(modelId) && AutoTask.IsSafeValue(modelId) ? modelId : null;
        var draft = AutoTaskDrafts.FromCron(cron, folder, model, TimeProvider.System.GetLocalNow(), out var warning);
        _log.Info($"Hinweisleiste: „Als Aufgabe behalten“ – Vorschlag mit Takt {draft.Schedule.Kind}{(warning is null ? "" : " (unter einer Stunde: jede Stunde)")}.");
        _ = WaitThenOpenTasksWindowAsync(() => _tasksWindow?.Prefill(draft, warning));
    }

    /// <summary>Fenster „Aufgaben“ beim Lauf <paramref name="runId"/> der Aufgabe <paramref name="taskId"/> öffnen bzw.
    /// nach vorn holen.</summary>
    private void OpenTasksWindowAt(string taskId, string runId) => OpenOrFocusTasksWindow((taskId, runId));

    /// <summary>Fenster öffnen bzw. nach vorn holen (Kopf). Wirft nie.</summary>
    private void OpenOrFocusTasksWindow((string TaskId, string RunId)? target)
    {
        if (_closeState != CloseState.Open || _closed) return;
        if (_tasksWindow is { } open)
        {
            if (target is { } t) open.Select(t.TaskId, t.RunId);
            open.BringToFront();
            return;
        }
        TasksWindow? created = null;
        try
        {
            var mainRect = WindowPosition.FrameBounds(_hwnd) ?? ScreenList.WindowRect(_hwnd) ?? MainWindowRectFallback();
            var (placement, rule) = TasksWindowPlacement.Choose(
                _sessionTasksPlacement ?? WindowPlacementStore.Load(WindowPlacementStore.DefaultTasksWindowPath, _log),
                ScreenList.Query(), mainRect);
            var context = new TasksWindowContext(_tasksService, _files, _log, _folderName, _startup.Options,
                                                 ShowArtifactLinkFromSideWindow);
            created = new TasksWindow(_config, placement, context, () => OnTasksWindowReady(created));
            var window = created;
            created.Closed += (_, _) => OnTasksWindowClosed(window);
            _tasksWindow = created;
            if (target is { } t) created.Select(t.TaskId, t.RunId);
            created.ShowByHand();
            _log.Info($"Fenster Aufgaben geöffnet: {rule}, {placement.Left},{placement.Top} {placement.Width}×{placement.Height}{(placement.Maximized ? ", maximiert" : "")}{(target is null ? "" : ", mit Ziel")}.");
        }
        catch (Exception ex)
        {
            _log.Error($"Fenster Aufgaben nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            if (created is not null)
            {
                if (ReferenceEquals(_tasksWindow, created)) _tasksWindow = null;
                try
                {
                    created.Close();
                }
                catch (Exception closeEx)
                {
                    _log.Warn($"Fenster Aufgaben nach einem Fehler nicht geschlossen ({closeEx.GetType().Name}).");
                }
            }
        }
    }

    /// <summary>Erster Handschlag des Fensters: Hauptseite bekommt tasks-window { open: true }. Wirft nie.</summary>
    private void OnTasksWindowReady(TasksWindow? window)
    {
        try
        {
            if (window is null || !ReferenceEquals(_tasksWindow, window) || _closed) return;
            _tasksWindowShown = true;
            if (_host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.TasksWindowState(true));
        }
        catch (Exception ex)
        {
            _log.Error($"Fenster Aufgaben: Meldung „offen“ an die Hauptseite gescheitert: {ex.GetType().Name}");
        }
    }

    /// <summary>Closed des Fensters: eigene Lage dieser Sitzung, abmelden, Hauptseite bekommt tasks-window { open: false }. Wirft nie.</summary>
    private void OnTasksWindowClosed(TasksWindow window)
    {
        try
        {
            if (window.ClosedPlacement is { } placement && !window.ClosedAfterError && _closeState == CloseState.Open && !_closed)
                _sessionTasksPlacement = placement;
            if (ReferenceEquals(_tasksWindow, window))
            {
                _tasksWindow = null;
                _tasksWindowShown = false;
            }
            if (!_closed && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.TasksWindowState(false));
        }
        catch (Exception ex)
        {
            _log.Error($"Fenster Aufgaben: Abmelden nach dem Schließen gescheitert: {ex.GetType().Name}");
        }
    }

    /// <summary>Beim Beenden (OnClosing): Fenster zu, Zeitgeber aus, Dienst ohne Ereignisse. Wirft nie.</summary>
    private void CloseTasksWindow()
    {
        try
        {
            _tasksDotPoll?.Stop();
            _tasksDotTimer?.Stop();
            _tasksService?.Stop();
            _tasksWindow?.Close();
        }
        catch (Exception ex)
        {
            _log.Error($"Fenster Aufgaben nicht geschlossen: {ex.GetType().Name}");
        }
    }

    // ── Einstellung tasks.mcp ──────────────

    void IRouterWindow.TasksMcp(bool on) => SetTasksMcp(on);

    /// <summary>tasks-mcp aus dem Menü ⚙: sofort in <c>_config</c>, config an die Seite, im Hintergrund speichern.</summary>
    private void SetTasksMcp(bool on)
    {
        if (ArtifactViewClosing)
        {
            _log.Info("Einstellung „tasks.mcp“ ignoriert: Das Fenster schließt gerade.");
            return;
        }
        _log.Info($"Einstellung „tasks.mcp“ gewählt ({OnOff(on)}).");
        // Kein Zustand neben _config (wie set-theme): Das Neuladen nach dem Speichern findet dieselbe Konfiguration.
        _config = _config with { TasksMcp = on };
        if (_sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Config(_config));   // ohne die Warnungen: an der Datei hat sich noch nichts geändert
        // Auch bei gleichem Wert: Eine gescheiterte Wahl lässt sich so wiederholen.
        _tasksMcpSaves.Request(on ? "true" : "false");
    }

    /// <summary>Speichert tasks.mcp (Thread-Pool, aus <see cref="ConfigSaveQueue"/>); ein Programmfehler kommt mit Typ und
    /// Aufrufliste ins Protokoll und geht weiter an die Schlange.</summary>
    private string? SaveTasksMcp(string value)
    {
        try
        {
            return ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("tasks.mcp", JsonValue.Create(value == "true"))]);
        }
        catch (Exception ex)
        {
            _log.Error($"Einstellung „tasks.mcp“ speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            throw;
        }
    }

    private void OnTasksMcpSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() => ReportTasksMcpSaved(value, reason, superseded)));

    /// <summary>Protokoll; banner „warn“ nur, wenn die gescheiterte Wahl die neueste war und die Seite steht.</summary>
    private void ReportTasksMcpSaved(string value, string? reason, bool superseded)
    {
        try
        {
            var shown = OnOff(value == "true");
            if (reason is null)
            {
                _log.Info($"Einstellung „tasks.mcp“ gespeichert ({shown}).");
                return;
            }
            _log.Warn($"Einstellung „tasks.mcp“ nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
            if (!superseded && !ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.Banner("warn", HostTexts.TasksMcpNotSaved(reason)));
        }
        catch (Exception ex)
        {
            _log.Error($"Ergebnis des Speicherns von „tasks.mcp“ nicht gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Einstellung stats.mcp ───────────────────────────────

    void IRouterWindow.StatsMcp(bool on) => SetStatsMcp(on);

    /// <summary>stats-mcp aus dem Menü ⚙: sofort in <c>_config</c>, config an die Seite, im Hintergrund speichern. Wirkt erst
    /// für neu gestartete Sitzungen (<c>HookSession.Start</c> liest den Schalter einmal).</summary>
    private void SetStatsMcp(bool on)
    {
        if (ArtifactViewClosing)
        {
            _log.Info("Einstellung „stats.mcp“ ignoriert: Das Fenster schließt gerade.");
            return;
        }
        _log.Info($"Einstellung „stats.mcp“ gewählt ({OnOff(on)}).");
        _config = _config with { StatsMcp = on };
        if (_sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Config(_config));
        _statsMcpSaves.Request(on ? "true" : "false");
    }

    /// <summary>Speichert stats.mcp (Thread-Pool, aus <see cref="ConfigSaveQueue"/>).</summary>
    private string? SaveStatsMcp(string value)
    {
        try
        {
            return ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("stats.mcp", JsonValue.Create(value == "true"))]);
        }
        catch (Exception ex)
        {
            _log.Error($"Einstellung „stats.mcp“ speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            throw;
        }
    }

    private void OnStatsMcpSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() => ReportStatsMcpSaved(value, reason, superseded)));

    private void ReportStatsMcpSaved(string value, string? reason, bool superseded)
    {
        try
        {
            var shown = OnOff(value == "true");
            if (reason is null)
            {
                _log.Info($"Einstellung „stats.mcp“ gespeichert ({shown}).");
                return;
            }
            _log.Warn($"Einstellung „stats.mcp“ nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
            if (!superseded && !ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.Banner("warn", HostTexts.StatsMcpNotSaved(reason)));
        }
        catch (Exception ex)
        {
            _log.Error($"Ergebnis des Speicherns von „stats.mcp“ nicht gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }
}
