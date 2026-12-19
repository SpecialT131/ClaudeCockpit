// CentralWindow.Tasks.cs – Bereich „Aufgaben“ der Zentrale im Host: TasksPageHost mit dem Dienst der Zentrale, Stufen des
//                          Lesens, Wege der task-*-Nachrichten, „Im Gespräch fortsetzen“ im Rahmen, Ziel eines Toasts
// Stand: 2026-12-18
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private const string TasksPrefix = CentralPrefix + "Aufgaben: ";   // Vorsatz der Zeilen des Bereichs   // de: Protokoll
    private const string NoTasksReason = "keine Orte der Aufgaben";     // wie im Fenster „Aufgaben“   // de: Protokoll

    private readonly TasksPageHost _tasksHost;

    // Thread-Pool liest (Rückruf seen des Dienstes), UI-Thread ersetzt: nie verändert.
    private volatile TasksSeen _tasksSeen = TasksSeen.None;

    // Nur UI-Thread.
    private string _centralArea = CentralAreas.Sessions;   // Bereich der Seite
    private bool _tasksActive;                              // IsActive beim letzten Stufenwechsel (erkennt „aktiviert“)
    private bool _tasksStagePending;                        // ein Stufenwechsel steht auf dem Dispatcher aus

    /// <summary>Unveränderlicher Schnappschuss der Vorschläge.</summary>
    private sealed record TasksSeen(IReadOnlyList<string> Models, string? Effort)
    {
        public static readonly TasksSeen None = new([], null);
    }

    /// <summary>Baustein des Bereichs (Kopf, „Anlegen“); gleich nach dem Dienst im Konstruktor.</summary>
    private TasksPageHost CreateTasksHost(StartupState startup) =>
        new(new TasksPageHostContext(_tasksService, _files, Log, TasksPrefix, Dispatcher, () => IsClosed || _closing, () => Ready,
                                     () => Sink, SlowRefresh: true, NoteSurface.Central, startup.Options, StateRead: () => OfferTaskRunsRead(false)),
            (what, ex) => LogFailure("Aufgaben: " + what, ex));   // gleicher Vorsatz wie die übrigen Zeilen   // de: Protokoll

    /// <summary>Rückruf seen des Dienstes (Thread-Pool): der letzte Schnappschuss.</summary>
    private (IReadOnlyList<string> Models, string? Effort) SeenSuggestions()
    {
        var seen = _tasksSeen;
        return (seen.Models, seen.Effort);
    }

    /// <summary>Neue Lesung der Statusdateien (UI-Thread, OnCockpitsRead): Schnappschuss der Vorschläge neu.</summary>
    private void SetTasksSuggestions(IReadOnlyList<CockpitStatus> cockpits)
    {
        var (models, effort) = CentralTasks.Suggestions(cockpits);
        _tasksSeen = new TasksSeen(models, effort);
    }

    // ── Stufen ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Stufe des Bereichs neu (Kopf, „Stufen“), über den Dispatcher und höchstens einmal ausstehend: Die Ereignisse
    /// einer Runde (Wiederherstellen und Aktivieren, Deaktivieren und Minimieren) ergeben einen Wechsel – sonst läse
    /// Off → Events → Full beim Wiederherstellen zweimal. UI-Thread; wirft nie.</summary>
    private void UpdateTasksStage()
    {
        if (_tasksStagePending || IsClosed || _closing) return;
        _tasksStagePending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ApplyTasksStage));
    }

    /// <summary>Stufe von jetzt an den Baustein; aktiviert (vorher nicht aktiv) dazu der Stand, wenn die Stufe nicht schon
    /// liest. Wirft nie.</summary>
    private void ApplyTasksStage() => Guarded("Aufgaben: Stufe", () =>   // de: Protokoll
    {
        _tasksStagePending = false;
        if (IsClosed || _closing) return;
        var minimized = WindowState == WindowState.Minimized;
        var active = IsActive && !minimized;
        var activated = active && !_tasksActive;
        _tasksActive = active;
        var reading = _tasksHost.SetStage(CentralTasks.StageFor(_centralArea, minimized, active));
        if (activated && !reading) _tasksHost.Activated();   // was ein anderes Cockpit inzwischen geändert hat
    });

    /// <summary>central-area (aus CentralWindow.Frame.cs): Bereich merken; true = er hat gewechselt.</summary>
    private bool SetTasksArea(string area)
    {
        if (string.Equals(area, _centralArea, StringComparison.Ordinal)) return false;
        _centralArea = area;
        UpdateTasksStage();
        return true;
    }

    /// <summary>Neue Seite, Abbau der Anzeige, Ersatzanzeige (ClearSelection): Bereich „Sitzungen“ wie die Regeln der Dateien.</summary>
    private void ResetTasksArea() => SetTasksArea(CentralAreas.Sessions);

    // ── Nachrichten ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Eine der zwölf task-* der Tür (Kopf, „Nachrichten“).</summary>
    private void RouteTasks(WebMessage message, string type)
    {
        var handled = false;
        WithReply(reply => handled = _tasksHost.Route(message, reply));
        if (!handled) Ignore(type, NoTasksReason);
    }

    private void ContinueTaskRun(CentralTaskContinueMessage message, string type)
    {
        if (_tasksService is null)
        {
            Ignore(type, NoTasksReason);
            return;
        }
        if (!AcceptStart(type)) return;
        WithReply(reply => _ = ContinueTaskRunAsync(message.TaskId, message.RunId, reply));
    }

    /// <summary>Ziel aus dem Dienst, dann der Weg „Fortsetzen“ im Rahmen mit den Hinweisen von ContinueRunHint (Kopf). Wirft nie.</summary>
    private async Task ContinueTaskRunAsync(string taskId, string runId, IBridgeSink reply)
    {
        const string type = "central-task-continue";
        try
        {
            if (await _tasksHost.ContinueTargetAsync(taskId, runId, reply, releaseWithoutTarget: true) is not { Folder: { } folder, SessionId: { } session })
                return;
            if (!StillOpenFor(type)) return;
            if (!AcceptStart(type))
            {
                // Während des Lesens begann ein anderer Start; nichts gestartet – den Lauf für den nächsten Druck freigeben.
                _tasksHost.ForgetContinue(taskId, runId);
                return;
            }
            Log.Info($"{TasksPrefix}Lauf {taskId}/{runId}: „Im Gespräch fortsetzen“ angenommen, Weg „Fortsetzen“ im Rahmen.");
            var outcome = await ResumeWithBusyAsync(type, session, cwdHint: folder, CentralSessionActions.ContinueRunHint);
            // Jeder Ausgang ohne Start gibt die Sperre frei, ein zweiter Druck startet bzw. meldet wieder.
            if (CentralTasks.ReleasesContinueGuard(outcome)) _tasksHost.ForgetContinue(taskId, runId);
        }
        catch (Exception ex)
        {
            _tasksHost.ForgetContinue(taskId, runId);
            LogFailure("Aufgaben: Im Gespräch fortsetzen", ex);   // de: Protokoll
        }
    }

    // ── Ausführer und Toast ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Changed und RunEnded des Ausführers (Thread-Pool): über den Dispatcher an den Baustein (Drossel dort). Wirft nie.</summary>
    private void OnTaskRunnerChanged()
    {
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsClosed && !_closing) _tasksHost.OfferRunnerChanged();
            }));
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Änderung des Ausführers nicht weitergereicht ({ex.GetType().Name}).");
        }
    }

    /// <summary>Toast-Klick auf einen Lauf (UI-Thread, Kennungen geprüft): erst das Ziel, dann die Zentrale nach vorn.</summary>
    private void SelectTaskRun(string taskId, string runId)
    {
        Log.Info($"{TasksPrefix}Toast-Klick: Lauf {taskId}/{runId} im Bereich wählen, die Zentrale nach vorn.");
        _tasksHost.Select(taskId, runId);
        BringToFront();
    }
}
