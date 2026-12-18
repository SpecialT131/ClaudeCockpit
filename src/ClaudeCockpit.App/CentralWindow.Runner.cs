// CentralWindow.Runner.cs – Ausführer der automatischen Aufgaben in der Zentrale, sein Dienst für den Bereich „Aufgaben“,
//                           Toasts der Läufe und das Abzeichen der Zentrale in der Taskleiste
// Stand: 2026-12-17
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Notifications;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private readonly ToastService _toasts;          // Toasts der Läufe (eine je Prozess)
    private readonly TaskbarState _taskbar;         // Abzeichen der Zentrale
    private readonly AutoTaskRunner? _taskRunner;   // null ohne Orte der Aufgaben
    private readonly TasksWindowService? _tasksService;
    private readonly SemaphoreSlim _taskNoticeGate = new(1, 1);   // Hinweise der Läufe nacheinander (Kontingent je Tag)

    // Nur UI-Thread.
    private IReadOnlyList<CentralSessionRow> _badgeRows = [];   // zuletzt gezählte Zeilen

    /// <summary>Ausführer (Kopf): null ohne Orte. Startet sofort; der Thread versucht gleich, Ausführer zu werden.</summary>
    private AutoTaskRunner? CreateTaskRunner(StartupState startup)
    {
        if (startup.TaskPaths is not { } paths) return null;
        var runner = new AutoTaskRunner(paths, () => Config, () => startup.Claude, startup.Options?.TaskClaude, Log, TimeProvider.System);
        runner.RunEnded += run => _ = NotifyTaskRunEndedAsync(paths, run);   // vor Start: Waisen kommen beim Übernehmen
        runner.Changed += OnTaskRunnerChanged;                               // Bereich „Aufgaben“ (CentralWindow.Tasks.cs)
        runner.RunEnded += _ => OnTaskRunnerChanged();                       // Ende eines Laufs
        runner.Start();
        return runner;
    }

    /// <summary>Dienst des Bereichs „Aufgaben“ (Kopf): null ohne Orte; ohne Ordner wie die Startseite, mit den Vorschlägen aus
    /// den Statusdateien.</summary>
    private TasksWindowService? CreateTasksService(StartupState startup)
    {
        if (startup.TaskPaths is not { } paths) return null;
        return new TasksWindowService(paths, _taskRunner, () => Config, Log, "", SeenSuggestions, centralWording: true);
    }

    // ── Toasts der Läufe ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Toast zum Ende eines Laufs (Kopf; Muster MainWindow.NotifyTaskRunEndedAsync). Wirft nie; Protokoll nur mit
    /// Kennungen und Typnamen.</summary>
    private async Task NotifyTaskRunEndedAsync(AutoTaskPaths paths, AutoTaskRunRecord run)
    {
        try
        {
            await _taskNoticeGate.WaitAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Hinweis zum Lauf {run.TaskId}/{run.RunId} nicht gezeigt ({ex.GetType().Name}).");
            return;
        }
        try
        {
            var config = Config;
            if (!config.NotificationsTasks || !config.NotificationsWindows) return;
            var task = AutoTaskStore.Read(paths.TasksFile).Tasks.FirstOrDefault(t => t.Id == run.TaskId);
            var today = DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime);
            var quota = run.State == AutoTaskRunState.QuotaExhausted;
            var lastQuota = quota ? AutoTaskNotices.ReadLastQuotaToast(paths.NoticesFile) : null;
            if (!AutoTaskNotices.ShouldToast(run, task, today, lastQuota)) return;

            var target = ToastTarget.TaskRun(run.TaskId, run.RunId);
            if (!target.IsValid)
            {
                Log.Warn($"{LogPrefix}Hinweis zu einem Lauf mit ungültiger Kennung verworfen.");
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
                Log.Warn($"{LogPrefix}Tag des Kontingent-Hinweises nicht gespeichert ({ex.GetType().Name}).");
            }
        }
        catch (OperationCanceledException)
        {
            // Dispatcher beendet (die Zentrale schließt): kein Toast mehr
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Hinweis zum Lauf {run.TaskId}/{run.RunId} nicht gezeigt ({ex.GetType().Name}).");
        }
        finally
        {
            _taskNoticeGate.Release();
        }
    }

    /// <summary>Zeigt den Toast eines Laufs (UI-Thread; Kopf). true = gezeigt. Wirft nie.</summary>
    private bool ShowTaskToast(ToastContent content)
    {
        if (IsClosed || _closing) return false;
        var config = Config;
        if (!config.NotificationsTasks || !config.NotificationsWindows) return false;
        // Vordergrund ist nur noch die Zentrale selbst – ihr Fenster „Aufgaben“ gibt es nicht mehr.
        if (IsActive && config.NotificationsOnlyWhenUnfocused) return false;
        if (!_toasts.Available) return false;
        _toasts.Show(content);
        return true;
    }

    /// <summary>Klick auf einen Toast der Zentrale: nach dem Loslassen von Eingabe- und Leertaste (Thread-Pool) das Ziel über
    /// den Dispatcher. Wirft nie.</summary>
    private void OnToastActivated(ToastTarget target) => _ = WaitThenExecuteToastTargetAsync(target);

    private async Task WaitThenExecuteToastTargetAsync(ToastTarget target)
    {
        try
        {
            var log = Log;
            await Task.Run(() => HeldKeys.WaitForEnterAndSpaceRelease("Toast-Klick", log)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Toast-Klick: Warten auf das Loslassen der Tasten gescheitert ({ex.GetType().Name}).");
        }
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() => ExecuteToastTarget(target)));
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Toast-Klick: nicht mehr ausgeführt ({ex.GetType().Name}).");
        }
    }

    /// <summary>Ziel eines Toast-Klicks (UI-Thread): task → der Lauf im Bereich „Aufgaben“ und die Zentrale nach vorn; sonst die Zentrale nach vorn. Wirft nie.</summary>
    private void ExecuteToastTarget(ToastTarget target)
    {
        try
        {
            if (IsClosed || _closing)
            {
                Log.Info($"{LogPrefix}Toast-Klick nicht ausgeführt: Das Fenster schließt.");
                return;
            }
            if (target.Kind == ToastTarget.TaskKind && target.TryGetTaskRun(out var taskId, out var runId))
            {
                SelectTaskRun(taskId, runId);   // CentralWindow.Tasks.cs
                return;
            }
            if (target.Kind == ToastTarget.UpdateKind && _update is { } update)
            {
                update.OnToastActivated();   // nach vorn, bei „bereit“ der Dialog
                return;
            }
            BringToFront();
        }
        catch (Exception ex)
        {
            LogFailure("Toast-Klick", ex);
        }
    }

    // ── Abzeichen ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Abzeichen aus den Zeilen der Zentrale (Kopf); der Leser ruft es mit jedem neuen Stand. Nur
    /// UI-Thread; wirft nie.</summary>
    private void ApplyBadge(IReadOnlyList<CentralSessionRow> rows)
    {
        _badgeRows = rows;
        if (IsClosed) return;
        try
        {
            _taskbar.Apply(this, Config.TaskbarBadge ? CentralBadge.From(rows) : null, null, logChanges: true);
        }
        catch (Exception ex)
        {
            LogFailure("Abzeichen", ex);
        }
    }

    // ── Schließen ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Closing: erst der Bereich „Aufgaben“ (Zeitgeber aus, danach sendet er nichts), dann der Dienst ohne
    /// Ereignisse, dann den Ausführer abgeben (≤ 300 ms; ein laufender Lauf läuft weiter). Wirft nie.</summary>
    private void StopRunnerParts()
    {
        Guarded("Schließen des Bereichs Aufgaben", () =>   // de: Protokoll
        {
            _tasksHost.Stop();       // vor dem Dienst; wirft nie
            _tasksService?.Stop();
        });
        Guarded("Beenden der Update-Prüfung", () => _update?.Dispose());   // de: Protokoll
        Guarded("Abgeben des Ausführers", () => _taskRunner?.Dispose());   // de: Protokoll
    }

    /// <summary>Closed: Toasts aus der Mitteilungszentrale nehmen; Ausführer noch einmal (ohne Wirkung, falls schon geschehen).
    /// Wirft nie.</summary>
    private void ReleaseRunnerParts()
    {
        Guarded("Beenden der Update-Prüfung", () => _update?.Dispose());   // de: Protokoll
        Guarded("Abgeben des Ausführers", () => _taskRunner?.Dispose());   // de: Protokoll
        Guarded("Toasts", () =>
        {
            _toasts.Activated -= OnToastActivated;
            if (_updateClosing) _toasts.RemoveAll(ToastTags.Update);   // fürs Update: der Hinweis „wird aktualisiert“ bleibt stehen
            else _toasts.RemoveAll();
            _toasts.Dispose();
        });
    }
}
