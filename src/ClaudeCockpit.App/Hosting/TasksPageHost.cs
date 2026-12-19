// TasksPageHost.cs – Bedienung einer Seite „Aufgaben“ ohne Fenster: Stand lesen und senden, Takt, Drossel, Ziel eines
//                    Toasts, Vorschlag, Router der task-*-Nachrichten, Antworten samt Hinweisen, „Im Gespräch fortsetzen“
// Stand: 2026-12-18
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Was ein <see cref="TasksPageHost"/> von seinem Aufrufer braucht. <c>Service</c> null = keine Orte der Aufgaben;
/// <c>LogPrefix</c> = Vorsatz der Protokollzeilen („Fenster Aufgaben: “ bzw. „Zentrale: Aufgaben: “); <c>IsClosed</c>,
/// <c>IsPageReady</c>, <c>Sink</c> = Zustand der Seite von jetzt (UI-Thread); <c>SlowRefresh</c> = 60-s-Takt in Events bei
/// fremdem Ausführer (nur Zentrale); <c>Surface</c> = Fläche der Seite (Fenster oder Zentrale), nach der ein <see cref="TaskNotice"/> seinen Satz bildet; <c>Options</c> = Optionen des
/// laufenden Cockpits für „Im Gespräch fortsetzen“ (null: nicht möglich); <c>StateRead</c> = Rückruf nach jedem
/// abgeschlossenen Lesen des Standes (UI-Thread), auch ohne Senden (Zentrale: Liste der Aufgabenläufe neu prüfen).</summary>
internal sealed record TasksPageHostContext(TasksWindowService? Service, FileActions Files, FileLog Log, string LogPrefix,
    Dispatcher Dispatcher, Func<bool> IsClosed, Func<bool> IsPageReady, Func<IBridgeSink?> Sink, bool SlowRefresh,
    NoteSurface Surface, LaunchOptions? Options, Action? StateRead = null);

/// <summary>Bedienung einer Seite „Aufgaben“ (Fenster oder Bereich der Zentrale) ohne Fenster; nur UI-Thread.</summary>
internal sealed class TasksPageHost
{
    private readonly TasksPageHostContext _context;
    private readonly Action<string, Exception> _failure;
    private readonly FailureLogGate _failures = new();   // nur ohne Fehlerweg des Aufrufers
    private readonly TasksStatePump _pump;
    private readonly DispatcherTimer _pollTimer;         // Takt nach TasksStatePump (Poll)
    private readonly DispatcherTimer _changedTimer;      // Changed des Ausführers, gedrosselt
    private readonly AutoTaskContinueGuard _continueGuard = new();

    private TimeSpan? _lastChanged;                      // letztes Lesen auf Changed (Drossel)
    private bool _stopped;
    private (string TaskId, string RunId)? _select;      // Ziel eines Toasts, geht nach dem nächsten Stand an die Seite
    private string? _prefill;                            // task-prefill („Als Aufgabe behalten“), ebenso

    /// <param name="context">Dienst, Seite und Texte des Aufrufers.</param>
    /// <param name="logFailure">Fehlerweg des Aufrufers (Was, Ausnahme); null = eigener mit derselben Protokollzeile.</param>
    internal TasksPageHost(TasksPageHostContext context, Action<string, Exception>? logFailure = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Files);
        ArgumentNullException.ThrowIfNull(context.Log);
        ArgumentNullException.ThrowIfNull(context.LogPrefix);
        ArgumentNullException.ThrowIfNull(context.Dispatcher);
        ArgumentNullException.ThrowIfNull(context.IsClosed);
        ArgumentNullException.ThrowIfNull(context.IsPageReady);
        ArgumentNullException.ThrowIfNull(context.Sink);
        _context = context;
        _failure = logFailure ?? OwnFailure;
        _pump = new TasksStatePump(context.SlowRefresh);
        _pollTimer = new DispatcherTimer(DispatcherPriority.Background, context.Dispatcher) { Interval = TasksStatePump.PollInterval };
        _pollTimer.Tick += (_, _) => Guarded("Takt", () =>
        {
            if (_context.IsPageReady()) RequestState();
        });
        _changedTimer = new DispatcherTimer(DispatcherPriority.Background, context.Dispatcher);
        _changedTimer.Tick += (_, _) => Guarded("Stand nach Changed", () => // de: Protokoll
        {
            _changedTimer.Stop();
            _lastChanged = Now();
            RequestState();
        });
    }

    private bool Closed => _stopped || _context.IsClosed();

    private FileLog Log => _context.Log;

    private string Prefix => _context.LogPrefix;

    // ── Vom Aufrufer ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Nach jedem Handschlag der Seite (erster und nach Neuladen): Pumpe zurück, dann Stand lesen – ohne Dienst
    /// gleich der Stand „aus“. Der Aufrufer hat NewPage, config und „bereit“ schon gesetzt.</summary>
    internal void PageReady()
    {
        if (Closed) return;
        _pump.Reset();
        if (_context.Service is not null)
        {
            RequestState();
            return;
        }
        if (_context.Sink() is not { } sink) return;
        var off = HostMessages.TasksState(AutoTaskView.State([], [], AutoTaskRunnerState.Off, [], TimeProvider.System.GetLocalNow(), TimeZoneInfo.Local));
        _pump.MarkSent(off);
        sink.Send(off);
    }

    /// <summary>Stand im Dienst lesen; höchstens ein Lesen zugleich, ein weiteres folgt einmal; in der Stufe Off nichts.</summary>
    internal void RequestState()
    {
        if (Closed || _context.Service is not { } service) return;
        if (_pump.Request()) _ = ReadStateAsync(service);
    }

    /// <summary>Das Fenster bzw. die Zentrale wurde aktiv: Stand neu, was ein anderes Cockpit inzwischen geändert hat.</summary>
    internal void Activated()
    {
        if (_context.IsPageReady()) RequestState();
    }

    /// <summary>Neue Konfiguration (tasks.enabled): Stand neu, nur mit bereiter Seite (config sendet der Aufrufer).</summary>
    internal void ConfigChanged()
    {
        if (_context.IsPageReady()) RequestState();
    }

    /// <summary>Changed des eigenen Ausführers (UI-Thread, über den Dispatcher): Stand höchstens alle 500 ms neu; was
    /// dazwischen kommt, holt ein Zeitgeber nach (ChangedDelay der Pumpe). Wirft nie.</summary>
    internal void OfferRunnerChanged() => Guarded("Changed des Ausführers", () => // de: Protokoll
    {
        if (Closed || !_context.IsPageReady()) return;
        var now = Now();
        var delay = _lastChanged is { } last ? _pump.ChangedDelay(now - last) : TimeSpan.Zero;
        if (delay == TimeSpan.Zero)
        {
            _changedTimer.Stop();
            _lastChanged = now;
            RequestState();
            return;
        }
        if (_changedTimer.IsEnabled) return;
        _changedTimer.Interval = delay;
        _changedTimer.Start();
    });

    /// <summary>Stufe des Lesens. Liest, wenn die Pumpe es verlangt, sonst
    /// setzt es den Takt nach der neuen Stufe. true = ein Lesen ist angestoßen. Wirft nie
    /// (ein Fehler gilt als „nicht angestoßen“).</summary>
    internal bool SetStage(TasksPageStage stage)
    {
        try
        {
            if (Closed) return false;
            var before = _pump.Stage;
            var read = _pump.SetStage(stage);
            if (_context.Service is not { } service)
            {
                if (read) _pump.Failed();   // ohne Dienst kein Lesen: die Pumpe gleich wieder frei
                return false;
            }
            if (read)
            {
                _ = ReadStateAsync(service);
                return true;
            }
            ApplyPoll(_pump.Poll);
            // Lief schon ein Lesen, hat die Pumpe hinter ihm ein Nachholen vorgemerkt: auch das ist ein angestoßenes Lesen.
            return TasksStatePump.Wakes(before, stage);
        }
        catch (Exception ex)
        {
            _failure("Stufe des Lesens", ex);
            return false;
        }
    }

    /// <summary>Ziel eines Toasts: den Lauf an der Seite wählen – bei bereiter Seite mit Stand gleich, sonst nach dem
    /// nächsten Stand. Wirft nie.</summary>
    internal void Select(string taskId, string runId) => Guarded("Lauf wählen", () => // de: Protokoll
    {
        if (Closed) return;
        _select = (taskId, runId);
        if (CanSendNow) SendSelect();
        RequestState();
    });

    /// <summary>„Als Aufgabe behalten“: der Vorschlag als task-prefill an das Formular – bei bereiter
    /// Seite mit Stand gleich, sonst nach dem nächsten Stand; ein neuer ersetzt einen noch nicht gesendeten. Wirft nie.</summary>
    internal void Prefill(AutoTask draft, string? note) => Guarded("Vorschlag", () =>
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (Closed) return;
        _prefill = HostMessages.TaskPrefill(draft, note);
        if (CanSendNow) SendPrefill();
        RequestState();
    });

    /// <summary>„Im Gespräch fortsetzen“ für diesen Lauf wieder frei: Der Aufrufer hat den nach
    /// <see cref="ContinueTargetAsync"/> angenommenen Druck abgelehnt, ohne zu starten. Wirft nie.</summary>
    internal void ForgetContinue(string taskId, string runId) =>
        Guarded("Fortsetzen freigeben", () => _continueGuard.Forget($"{taskId}/{runId}"));

    /// <summary>Zeitgeber anhalten; danach gilt der Baustein als zu. Wirft nie.</summary>
    internal void Stop() => Guarded("Zeitgeber anhalten", () =>
    {
        _stopped = true;
        _pollTimer.Stop();
        _changedTimer.Stop();
    });

    // ── Stand ────────────────────────────────────────────────────────────────────────────────────────────

    private async Task ReadStateAsync(TasksWindowService service)
    {
        TasksStateResult? result = null;
        try
        {
            result = await service.ReadStateAsync();
        }
        catch (Exception ex)
        {
            _failure("Lesen der Aufgaben", ex); // de: Protokoll
        }
        var outcome = result is null
            ? _pump.Failed()
            : _pump.Completed(result.Json, result.AnyRunning, result.Runner == AutoTaskRunnerState.Self);
        if (Closed) return;
        try
        {
            Deliver(result, outcome);
        }
        catch (Exception ex)
        {
            _failure("Senden des Stands", ex);
        }
        try
        {
            _context.StateRead?.Invoke();
        }
        catch (Exception ex)
        {
            _failure("Rückruf nach dem Lesen des Stands", ex); // de: Protokoll
        }
        if (outcome.ReadAgain) _ = ReadStateAsync(service);   // die Pumpe gilt schon als lesend
    }

    /// <summary>Takt nach dem Lesen; Stand an die Seite von jetzt (nur geändert), danach ein wartendes Ziel und ein wartender
    /// Vorschlag. Nach einem Fehler nur der Takt.</summary>
    private void Deliver(TasksStateResult? result, TasksPumpResult outcome)
    {
        ApplyPoll(outcome.Poll);
        if (result is null || !_context.IsPageReady() || _context.Sink() is not { } sink) return;
        if (outcome.Send) sink.Send(result.Json);
        if (_pump.Stage == TasksPageStage.Off) return;
        if (_select is not null) SendSelect();
        if (_prefill is not null) SendPrefill();
    }

    /// <summary>Ziel und Vorschlag gehen gleich, wenn die Seite bereit ist, seit dem Handschlag einen Stand hat und nicht in
    /// der Stufe Off steht (Fenster: immer Full).</summary>
    private bool CanSendNow => _context.IsPageReady() && _pump.HasSent && _pump.Stage != TasksPageStage.Off;

    private void SendSelect()
    {
        if (_select is not { } target || _context.Sink() is not { } sink) return;
        _select = null;
        sink.Send(HostMessages.TaskSelect(target.TaskId, target.RunId));
    }

    private void SendPrefill()
    {
        if (_prefill is not { } json || _context.Sink() is not { } sink) return;
        _prefill = null;
        sink.Send(json);
        Log.Info($"{Prefix}Vorschlag aus Claudes Planung an das Formular.");
    }

    /// <summary>Takt an (mit Abstand) oder aus; ein laufender Zeitgeber behält seinen Gang, solange der Abstand gleich bleibt.</summary>
    private void ApplyPoll(TimeSpan? poll)
    {
        if (poll is { } interval && !Closed && _context.IsPageReady() && _context.Service is not null)
        {
            if (_pollTimer.Interval != interval) _pollTimer.Interval = interval;
            if (!_pollTimer.IsEnabled) _pollTimer.Start();
        }
        else
        {
            _pollTimer.Stop();
        }
    }

    private static TimeSpan Now() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    // ── Router ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Eine task-*-Nachricht der Seite (außer task-continue; die Tür prüft der Aufrufer vorher). true = behandelt;
    /// false = nicht von hier (anderer Typ) oder ohne Dienst nicht möglich – der Aufrufer verwirft sie mit seinem Grund.</summary>
    internal bool Route(WebMessage message, IBridgeSink reply)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(reply);
        if (message is TaskPreviewRequest preview)
        {
            // Mit Dienst über dessen Warteschlange; ohne Dienst rein und synchron, ohne Modus.
            if (_context.Service is { } previewService)
                _ = PreviewAsync(previewService, preview, reply);
            else
                reply.Send(HostMessages.TaskPreviewResult(
                    AutoTaskView.Preview(preview.Schedule, preview.Error, TimeProvider.System.GetLocalNow(), TimeZoneInfo.Local)));
            return true;
        }
        if (message is TaskRuleCheckMessage check)
        {
            // Regelhinweise rein und synchron, auch ohne Dienst – nur Codes, nie ein Satz.
            reply.Send(HostMessages.TaskRuleHints(AutoTaskRuleHints.Of(check.Rules)));
            return true;
        }
        if (message is TaskReviewMessage review)
        {
            // auch ohne Dienst beantwortet – sonst verwürfe der Aufrufer die
            // Nachricht, und der Dialog zeigte erst nach 10 s „keine Antwort“. Ohne Dienst (keine Orte der Aufgaben) failed.
            if (_context.Service is { } reviewService)
            {
                _ = ReviewAsync(reviewService, review, reply);
            }
            else
            {
                Log.Warn($"{Prefix}Prüfung „{AutoTaskReviewCodes.ActionName(review.Action)}“ für {review.TaskId} nicht möglich (keine Orte der Aufgaben).");   // de: Protokoll
                reply.Send(HostMessages.TaskReviewResult(review.TaskId, review.Action, AutoTaskReviewCodes.Failed));
                RequestState();   // ohne Dienst wirkungslos; wie nach jeder Prüfung
            }
            return true;
        }
        if (_context.Service is not { } service) return false;
        switch (message)
        {
            case TaskRunNowMessage runNow:
                _ = RunNowAsync(service, runNow.TaskId, reply);
                return true;
            case TaskStopMessage stop:
                _ = RequestAsync(service, new AutoTaskRequest(AutoTaskRequest.Stop, stop.TaskId, stop.RunId, null), reply);
                return true;
            case TaskAllowMessage allow:
                _ = AllowAsync(service, allow, reply);
                return true;
            case TaskSaveMessage save:
                _ = SaveAsync(service, save, reply);
                return true;
            case TaskSetActiveMessage active:
                // der gezeigte Stand „von Claude“ geht mit; ohne ihn lehnt „Fortsetzen“ bei „bitte
                // prüfen“ ab, und „von Claude“ bleibt stehen.
                _ = ChangeAsync(service.SetActiveAsync(active.TaskId, active.Active, active.ChangedAt), "Pausieren/Fortsetzen", reply);
                return true;
            case TaskDeleteMessage delete:
                _ = ChangeAsync(service.DeleteAsync(delete.TaskId), "Löschen", reply); // de: Protokoll
                return true;
            case TaskSeenMessage seen:
                _ = SeenAsync(service, seen);
                return true;
            case TaskDetailRequest detail:
                _ = DetailAsync(service, detail, reply);
                return true;
            case TaskOpenFolderMessage folder:
                _ = OpenFolderAsync(service, folder.TaskId, reply);
                return true;
            default:
                return false;
        }
    }

    // ── Antworten (UI-Thread nach jedem await; Fehler nur ins Protokoll bzw. als Hinweis an die Seite) ────────────────

    private void Banner(IBridgeSink reply, string level, string text)
    {
        if (!Closed) reply.Send(HostMessages.Banner(level, text));
    }

    /// <summary>Hinweis des Dienstes: der Satz entsteht hier, in der Fläche und der Sprache dieser Seite.</summary>
    private void Banner(IBridgeSink reply, string level, TaskNotice notice)
    {
        if (!Closed) reply.Send(HostMessages.Banner(level, notice.For(_context.Surface)));
    }

    /// <summary>Anfrage an den Ausführer: schreiben, Stand neu (Warteschlange), dann im Dienst auf das Abholen warten; zurückgenommen → Hinweis. Das
    /// Warten und Zurücknehmen geschieht auch, wenn die Seite inzwischen zu ist (der Hinweis dann nicht).</summary>
    private async Task RequestAsync(TasksWindowService service, AutoTaskRequest request, IBridgeSink reply)
    {
        try
        {
            var path = await service.RequestAsync(request);
            if (path is null)
            {
                Banner(reply, "error", HostTexts.TasksRequestFailed);
                return;
            }
            RequestState();
            var step = await service.AwaitPickUpAsync(path, request.Kind);
            if (step == PickUpStep.Done) return;
            if (step == PickUpStep.WithdrawTimeout)
            {
                Log.Warn($"{Prefix}Anfrage „{request.Kind}“ für {request.TaskId}: vom Ausführer in 2 min nicht abgeholt; zurückgenommen.");
                Banner(reply, "warn", HostTexts.TasksNotPickedUpByRunner);
            }
            else
            {
                Log.Warn($"{Prefix}Anfrage „{request.Kind}“ für {request.TaskId} nicht abgeholt (kein Ausführer, der sie nimmt); zurückgenommen.");
                Banner(reply, "warn", HostTexts.TasksNotPickedUp);
            }
            RequestState();
        }
        catch (Exception ex)
        {
            _failure($"Anfrage „{request.Kind}“", ex); // de: Protokoll
        }
    }

    /// <summary>„Jetzt starten“: Vorprüfung gegen die frisch gelesene Aufgabe – bei „bitte prüfen“ Hinweis,
    /// keine Anfrage, Stand neu –, sonst die Anfrage wie bisher.</summary>
    private async Task RunNowAsync(TasksWindowService service, string taskId, IBridgeSink reply)
    {
        try
        {
            if (await service.RunNowCheckAsync(taskId) is { } problem)
            {
                Log.Info($"{Prefix}„Jetzt starten“ für {taskId} nicht angefragt (bitte prüfen).");
                Banner(reply, "warn", problem);
                RequestState();
                return;
            }
            await RequestAsync(service, new AutoTaskRequest(AutoTaskRequest.RunNow, taskId, null, null), reply);
        }
        catch (Exception ex)
        {
            _failure("Jetzt starten", ex);
        }
    }

    /// <summary>„Erlauben und erneut starten“: Vorprüfung gegen die frisch gelesene Aufgabe, dann die
    /// Anfrage mit derselben <c>runId</c> (der Ausführer prüft erneut). Art der Anfrage aus <see cref="AutoTaskRequest.Allow"/>:
    /// ohne Modus allow-and-run wie 1.4.0, mit „Automatisch“ allow-auto-and-run.</summary>
    private async Task AllowAsync(TasksWindowService service, TaskAllowMessage allow, IBridgeSink reply)
    {
        try
        {
            if (await service.AllowCheckAsync(allow.TaskId, allow.Rules, allow.RunId, allow.Approval) is { } problem)
            {
                Log.Info($"{Prefix}Regeln für {allow.TaskId} nicht übernommen (Vorprüfung).");   // nie die Regeln
                Banner(reply, "warn", problem);
                RequestState();   // bei „von Claude geändert“ zeigt die Seite gleich den neuen Auftrag
                return;
            }
            await RequestAsync(service, AutoTaskRequest.Allow(allow.TaskId, allow.RunId, allow.Rules, allow.Approval), reply);
        }
        catch (Exception ex)
        {
            _failure("Erlauben und erneut starten", ex); // de: Protokoll
        }
    }

    /// <summary>Vorschau im Formular: Takt und geerbter Modus des Ordners aus dem Dienst; bei einem Fehler bleibt die
    /// Seite ohne Antwort (nur Protokoll), sie wartet nicht auf eine Zahl.</summary>
    private async Task PreviewAsync(TasksWindowService service, TaskPreviewRequest request, IBridgeSink reply)
    {
        try
        {
            var result = await service.PreviewAsync(request.Schedule, request.Error, request.Folder);
            if (!Closed) reply.Send(HostMessages.TaskPreviewResult(result));
        }
        catch (Exception ex)
        {
            _failure("Vorschau des Takts", ex); // de: Protokoll
        }
    }

    private async Task SaveAsync(TasksWindowService service, TaskSaveMessage save, IBridgeSink reply)
    {
        try
        {
            if (save.Errors.Count > 0 || save.Draft is null)
            {
                // Formfehler aus der Nachricht (AutoTaskStore.TryReadDraft): sofort, ohne die Datei anzufassen.
                reply.Send(HostMessages.TaskSaveErrors(save.Errors.Count > 0
                    ? save.Errors
                    : new Dictionary<string, string> { [AutoTaskEdits.NoField] = HostTexts.TasksChangeFailed }));
                return;
            }
            var outcome = await service.SaveAsync(save.TaskId, save.Draft);
            if (Closed) return;
            if (outcome.TaskId is { } id)
            {
                reply.Send(HostMessages.TaskSaved(id));
                RequestState();
            }
            else
            {
                reply.Send(HostMessages.TaskSaveErrors(outcome.Errors));
            }
        }
        catch (Exception ex)
        {
            _failure("Speichern einer Aufgabe", ex); // de: Protokoll
            if (!Closed)
                reply.Send(HostMessages.TaskSaveErrors(new Dictionary<string, string> { [AutoTaskEdits.NoField] = HostTexts.TasksChangeFailed }));
        }
    }

    /// <summary>Prüf-Aktion „Auftrag prüfen“: Ergebnis als Code an die fragende Seite (nicht
    /// nach Stop), bei einer Ausnahme failed; danach immer Stand neu (wie task-set-active).</summary>
    private async Task ReviewAsync(TasksWindowService service, TaskReviewMessage review, IBridgeSink reply)
    {
        try
        {
            var outcome = await service.ReviewAsync(review.TaskId, review.Action, review.ChangedAt, review.Tools);
            if (!Closed) reply.Send(HostMessages.TaskReviewResult(review.TaskId, review.Action, outcome.Result, outcome.Fields));
        }
        catch (Exception ex)
        {
            _failure("Prüfung einer Aufgabe", ex); // de: Protokoll
            if (!Closed) reply.Send(HostMessages.TaskReviewResult(review.TaskId, review.Action, AutoTaskReviewCodes.Failed));
        }
        RequestState();
    }

    /// <summary>Pausieren/Fortsetzen oder Löschen: Hinweis bei einem Problem, dann Stand neu.</summary>
    private async Task ChangeAsync(Task<TaskNotice?> change, string what, IBridgeSink reply)
    {
        try
        {
            if (await change is { } problem) Banner(reply, "warn", problem);
        }
        catch (Exception ex)
        {
            _failure(what, ex);
            Banner(reply, "error", HostTexts.TasksChangeFailed);
        }
        RequestState();
    }

    private async Task SeenAsync(TasksWindowService service, TaskSeenMessage seen)
    {
        try
        {
            await service.MarkSeenAsync(seen.TaskId, seen.RunId);
        }
        catch (Exception ex)
        {
            _failure("Gesehen", ex);
        }
        RequestState();
    }

    private async Task DetailAsync(TasksWindowService service, TaskDetailRequest request, IBridgeSink reply)
    {
        try
        {
            var detail = await service.DetailAsync(request.TaskId, request.RunId);
            if (Closed) return;
            if (detail is null) Banner(reply, "info", HostTexts.TaskRunGone);
            else reply.Send(HostMessages.TaskRunDetail(detail));
        }
        catch (Exception ex)
        {
            _failure("Detail eines Laufs", ex);
            Banner(reply, "error", HostTexts.TasksChangeFailed);
        }
    }

    /// <summary>Knopf „Ordner“: Ordner der Aufgabe aus tasks.json, dann der Weg von reveal-file (Pfadregel,
    /// vorhanden?, Explorer nach dem Loslassen der Eingabetaste – alles außerhalb des UI-Threads in FileActions).</summary>
    private async Task OpenFolderAsync(TasksWindowService service, string taskId, IBridgeSink reply)
    {
        try
        {
            var folder = await service.TaskFolderAsync(taskId);
            if (Closed) return;
            if (folder is null)
            {
                Banner(reply, "info", HostTexts.TaskGone);
                return;
            }
            _context.Files.Reveal(folder, reply);
        }
        catch (Exception ex)
        {
            _failure("Ordner der Aufgabe zeigen", ex); // de: Protokoll
        }
    }

    // ── „Im Gespräch fortsetzen“ ─────────────────────────────────────────────────────────────────────────────

    internal async Task<AutoTaskResume?> ContinueTargetAsync(string taskId, string runId, IBridgeSink reply,
                                                             bool releaseWithoutTarget = false)
    {
        ArgumentNullException.ThrowIfNull(reply);
        if (_context.Service is not { } service) return null;
        var what = $"{taskId}/{runId}";
        if (!_continueGuard.TryEnter(what, DateTimeOffset.UtcNow))   // Doppelklick
        {
            Log.Info($"{Prefix}Lauf {what}: „Im Gespräch fortsetzen“ ignoriert (eben erst angenommen).");
            return null;
        }
        try
        {
            var target = await service.ResumeAsync(taskId, runId);
            if (Closed) return null;
            if (target is not { Problem: null, Folder: not null, SessionId: not null })
            {
                Log.Info($"{Prefix}Lauf {what} nicht fortgesetzt (kein Ziel).");
                if (releaseWithoutTarget) _continueGuard.Forget(what);
                Banner(reply, "info", target.Problem ?? HostTexts.TaskNotResumable);
                return null;
            }
            return target;
        }
        catch (Exception ex)
        {
            if (releaseWithoutTarget) _continueGuard.Forget(what);
            _failure("Im Gespräch fortsetzen", ex); // de: Protokoll
            Banner(reply, "error", HostTexts.TaskContinueFailed);
            return null;
        }
    }

    internal async Task ContinueInNewCockpitAsync(string taskId, string runId, IBridgeSink reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        var what = $"{taskId}/{runId}";
        try
        {
            if (await ContinueTargetAsync(taskId, runId, reply) is not { Folder: { } folder, SessionId: { } session }) return;
            if (_context.Options is not { } options)
            {
                Log.Warn($"{Prefix}Lauf {what} nicht fortgesetzt (ohne Startoptionen).");
                Banner(reply, "error", HostTexts.TaskContinueFailed);
                return;
            }
            var args = HandoffArguments.Build(folder, continueSession: false, options, session);
            var log = Log;
            var started = await Task.Run(() =>
            {
                HeldKeys.WaitForEnterRelease("Im Gespräch fortsetzen", log); // de: Protokoll
                var ok = new HandoffLauncher(log).Start(args, out var process);
                process?.Dispose();
                return ok;
            });
            if (started)
                Log.Info($"{Prefix}Lauf {what} in einem neuen Cockpit fortgesetzt (--resume).");
            else
                Banner(reply, "error", HostTexts.TaskContinueFailed);
        }
        catch (Exception ex)
        {
            _failure("Im Gespräch fortsetzen", ex); // de: Protokoll
            Banner(reply, "error", HostTexts.TaskContinueFailed);
        }
    }

    // ── Fehlerweg ────────────────────────────────────────────────────────────────────────────────────────

    private void Guarded(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _failure(what, ex);
        }
    }

    /// <summary>Wie SideWindow.LogFailure: nur Typ und Aufrufliste (nie <c>ex.Message</c>), die ersten drei, dann jeder
    /// hundertste.</summary>
    private void OwnFailure(string what, Exception ex)
    {
        if (_failures.ShouldLog(closing: false))
            Log.Error($"{Prefix}{what} fehlgeschlagen ({_failures.Count}. Fehler): {ex.GetType().Name}\n{ex.StackTrace}");
    }
}
