// McpRunRequests.cs – run_task_now und stop_task_run des Servers „cockpit-aufgaben“: Anfrage an den Ausführer, Warten auf
//                     das Abholen
// Stand: 2026-11-18
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Jetzt starten und Stoppen über den Ausführer (Regeln im Kopf der Datei).</summary>
public sealed class McpRunRequests(McpContext context)
{
    /// <summary>Abstand der Prüfungen bis <see cref="AutoTaskPickUp.FirstWait"/>.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private readonly McpContext _context = context ?? throw new ArgumentNullException(nameof(context));
    private readonly object _gate = new();
    private readonly List<Task> _followUps = [];

    /// <summary><c>run_task_now</c> (Regeln im Kopf der Datei).</summary>
    public async Task<McpToolResult> RunNowAsync(string taskId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ct.ThrowIfCancellationRequested();
        const string tool = McpToolCatalog.RunTaskNow;
        if (!AutoTask.IsValidId(taskId))
        {
            Log($"{tool} {McpTaskReader.InvalidIdLog}: gibt es nicht.");
            return Error(McpTexts.TaskNotFound);
        }

        var who = $"{tool} {taskId}";
        var file = AutoTaskStore.Read(_context.Paths.TasksFile);
        if (file.Unreadable)
        {
            Log($"{who}: abgelehnt: Aufgaben-Datei unlesbar.");
            return Error(McpTexts.TasksUnreadableUnchanged(string.Join(" ", file.Warnings)));
        }
        var task = file.Tasks.FirstOrDefault(t => t is not null && string.Equals(t.Id, taskId, StringComparison.Ordinal));
        if (task is null)
        {
            Log($"{who}: gibt es nicht.");
            return Error(McpTexts.TaskNotFoundIn(file.Warnings));
        }
        // dieselbe Vorprüfung wie „▶ Jetzt starten“ im Fenster – heute nur „bitte prüfen“.
        if (AutoTaskRunPolicy.RunNowCheck(file.Tasks, taskId) is not null)
        {
            Log($"{who}: abgelehnt: bitte prüfen.");
            return Error(McpTexts.RunNeedsReview);
        }

        var request = new AutoTaskRequest(AutoTaskRequest.RunNow, taskId, null, null);
        return await RequestAsync(request, who, McpTexts.RunPickedUp(taskId), McpTexts.RunPending(taskId), ct).ConfigureAwait(false);
    }

    /// <summary><c>stop_task_run</c> (Regeln im Kopf der Datei).</summary>
    public async Task<McpToolResult> StopAsync(string taskId, string runId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(runId);
        ct.ThrowIfCancellationRequested();
        const string tool = McpToolCatalog.StopTaskRun;
        if (!AutoTask.IsValidId(taskId))
        {
            Log($"{tool} {McpTaskReader.InvalidIdLog}: gibt es nicht.");
            return Error(McpTexts.TaskNotFound);
        }
        if (!AutoTaskRunFolders.IsRunId(runId))
        {
            Log($"{tool} {taskId} {McpTaskReader.InvalidIdLog}: gibt es nicht.");
            return Error(McpTexts.RunNotFound);
        }

        var who = $"{tool} {taskId} {runId}";
        if (AutoTaskStateReader.FindRun(_context.Paths, taskId, runId) is not { } found)
        {
            Log($"{who}: gibt es nicht.");
            return Error(McpTexts.RunNotFound);
        }
        if (found.Run.Ended is not null)
        {
            Log($"{who}: abgelehnt: Lauf schon beendet.");
            return Error(McpTexts.RunAlreadyEnded);
        }

        var request = new AutoTaskRequest(AutoTaskRequest.Stop, taskId, runId, null);
        return await RequestAsync(request, who, McpTexts.StopPickedUp(taskId, runId), McpTexts.StopPending(taskId, runId), ct)
            .ConfigureAwait(false);
    }

    /// <summary>Wartet auf alle laufenden Nachfolgen. Scheitert nie (die Nachfolge fängt alles).</summary>
    internal Task WhenIdleAsync()
    {
        lock (_gate)
            return Task.WhenAll(_followUps.ToArray());
    }

    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Anfrage schreiben und bis <see cref="AutoTaskPickUp.FirstWait"/> auf das Abholen warten (Kopf, „Warten“).</summary>
    private async Task<McpToolResult> RequestAsync(AutoTaskRequest request, string who, string pickedUp, string pending,
                                                   CancellationToken ct)
    {
        string path;
        try
        {
            path = AutoTaskRequest.Write(_context.Paths.RequestsFolder, request);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            Log($"{who}: Anfrage nicht geschrieben ({e.GetType().Name}).");
            return Error(McpTexts.RequestNotWritten);
        }
        Log($"{who}: Anfrage geschrieben.");

        var elapsed = TimeSpan.Zero;
        while (true)
        {
            await _context.Delay(PollInterval, ct).ConfigureAwait(false);
            elapsed += PollInterval;
            switch (Decide(path, request.Kind, elapsed))
            {
                case PickUpStep.Done:
                    Log($"{who}: abgeholt.");
                    return Ok(pickedUp);
                case PickUpStep.Wait when elapsed >= AutoTaskPickUp.FirstWait:
                    Log($"{who}: liegt beim Ausführer, noch nicht abgeholt.");
                    StartFollowUp(path, request.Kind, who, elapsed);
                    return Ok(pending);
                case PickUpStep.Wait:
                    continue;
                default:   // WithdrawNoRunner (WithdrawTimeout erst nach 2 min, also nur in der Nachfolge)
                    if (!AutoTaskRequest.Withdraw(path))
                    {
                        Log($"{who}: abgeholt.");   // eben doch abgeholt
                        return Ok(pickedUp);
                    }
                    Log($"{who}: kein Ausführer, zurückgenommen.");
                    return Error(McpTexts.NoRunner);
            }
        }
    }

    /// <summary>Nach der Antwort weiter warten, bis abgeholt, Ausführer weg oder 2 min um (Kopf, „Warten“); nur Protokoll.</summary>
    private void StartFollowUp(string path, string kind, string who, TimeSpan elapsed)
    {
        var followUp = Task.Run(() => FollowUpAsync(path, kind, who, elapsed));
        lock (_gate)
        {
            _followUps.RemoveAll(t => t.IsCompleted);
            _followUps.Add(followUp);
        }
    }

    private async Task FollowUpAsync(string path, string kind, string who, TimeSpan elapsed)
    {
        try
        {
            while (true)
            {
                await _context.Delay(AutoTaskPickUp.PollInterval, CancellationToken.None).ConfigureAwait(false);
                elapsed += AutoTaskPickUp.PollInterval;
                var step = Decide(path, kind, elapsed);
                if (step == PickUpStep.Wait) continue;
                if (step == PickUpStep.Done || !AutoTaskRequest.Withdraw(path))
                {
                    Log($"{who}: abgeholt.");
                    return;
                }
                Log(step == PickUpStep.WithdrawTimeout
                    ? $"{who}: in 2 min nicht abgeholt, zurückgenommen."
                    : $"{who}: kein Ausführer mehr, zurückgenommen.");
                return;
            }
        }
        catch (Exception e)
        {
            Log($"{who}: Warten auf das Abholen abgebrochen ({e.GetType().Name}).");
        }
    }

    /// <summary>Regel des Fensters (AutoTaskPickUp.Decide) mit enabledHere false; die Probe des Ausführers erst ab
    /// <see cref="AutoTaskPickUp.FirstWait"/> und nur, solange die Anfrage noch liegt (vorher zählt sie nicht).</summary>
    private PickUpStep Decide(string path, string kind, TimeSpan elapsed)
    {
        var stillThere = File.Exists(path);
        var runner = stillThere && elapsed >= AutoTaskPickUp.FirstWait ? _context.Runner() : AutoTaskRunnerState.None;
        return AutoTaskPickUp.Decide(elapsed, stillThere, runner, kind, enabledHere: false);
    }

    private static McpToolResult Ok(string text) => new(text, false);

    private static McpToolResult Error(string text) => new(text, true);

    private void Log(string line)
    {
        try
        {
            _context.Log(line);
        }
        catch (Exception)
        {
            // Ein Fehler beim Protokollieren darf keine Antwort an Claude verhindern.
        }
    }
}
