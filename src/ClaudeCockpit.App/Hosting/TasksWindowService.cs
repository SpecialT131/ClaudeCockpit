// TasksWindowService.cs – Datei- und Mutex-Arbeit des Fensters „Aufgaben“ und der Punkt am Knopf, nie auf dem UI-Thread
// Stand: 2026-12-18
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Zustand für die Seite: JSON von tasks-state, wer ausführt, ob ein Lauf ohne Ende dabei ist.</summary>
internal sealed record TasksStateResult(string Json, AutoTaskRunnerState Runner, bool AnyRunning);

/// <summary>Ergebnis von „Speichern“: die Kennung oder die Fehler je Feld.</summary>
internal sealed record TaskSaveOutcome(string? TaskId, IReadOnlyDictionary<string, string> Errors);

/// <summary>Ergebnis einer Prüf-Aktion: <c>Result</c> ist ein Code aus
/// <see cref="AutoTaskReviewCodes"/>, <c>Fields</c> nur bei <c>beforeInvalid</c> nicht leer (Feldnamen, nie Werte).</summary>
internal sealed record TaskReviewOutcome(string Result, IReadOnlyList<string> Fields);

internal sealed class TasksWindowService
{
    /// <summary>Wartezeit auf den Mutex der Aufgaben-Datei.</summary>
    public static readonly TimeSpan MutexWait = TimeSpan.FromSeconds(2);

    private static readonly IReadOnlyDictionary<string, string> NoErrors = new Dictionary<string, string>();

    private readonly AutoTaskPaths _paths;
    private readonly AutoTaskRunner? _runner;
    private readonly Func<CockpitConfig> _config;
    private readonly FileLog _log;
    private readonly string _cockpitFolder;
    private readonly Func<(IReadOnlyList<string> Models, string? Effort)>? _seen;
    private readonly NoteSurface _surface;
    private readonly Lock _laneGate = new();
    private Task _lane = Task.CompletedTask;
    private volatile bool _stopped;

    // Nur in der Warteschlange (nacheinander, nie zugleich).
    private AutoTaskStateReader? _reader;
    private readonly HashSet<string> _pendingDeletes = new(StringComparer.Ordinal);
    private string? _lastJson;
    private int _unseen = -1;
    private int _review = -1;

    /// <param name="cockpitFolder">Arbeitsordner dieses Cockpits nach der Pfadregel; leer auf der Startseite.</param>
    /// <param name="seen">Was das Cockpit gesehen hat: Modelle der Hauptsitzung und ihrer Agenten, Effort der
    /// Hauptsitzung; wird auf dem Thread-Pool gerufen und muss threadsicher sein (der Tracker sperrt selbst). null = nichts.</param>
    public TasksWindowService(AutoTaskPaths paths, AutoTaskRunner? runner, Func<CockpitConfig> config, FileLog log,
                              string cockpitFolder = "", Func<(IReadOnlyList<string> Models, string? Effort)>? seen = null,
                              NoteSurface surface = NoteSurface.Window)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _runner = runner;
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _cockpitFolder = cockpitFolder ?? "";
        _seen = seen;
        _surface = surface;
    }

    /// <summary>Die Zahl der ungesehenen Läufe (erster Wert) oder der Aufgaben mit „bitte prüfen“ hat sich geändert (Thread-Pool; nie nach <see cref="Stop"/>).</summary>
    public event Action<int, int>? UnseenChanged;

    /// <summary>Beim Schließen des Cockpits: keine Ereignisse mehr. Laufende Arbeit endet von selbst.</summary>
    public void Stop() => _stopped = true;

    // ── Zustand und Punkt ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Zustand für tasks-state (Kopf, „Zustand“).</summary>
    public Task<TasksStateResult> ReadStateAsync() => Enqueue(() =>
    {
        var runner = RunnerState();
        var snapshot = Reader().Read(runner, TimeProvider.System.GetLocalNow(), TimeZoneInfo.Local);
        var view = snapshot.View with { CockpitFolder = _cockpitFolder, Suggestions = Suggestions(snapshot.Tasks) };
        // Zwei Stufen: der Zustand kommt aus AutoTaskView in der Fläche Fenster (alte Sätze in der Sprache des Lesers);
        // die Zentrale bildet danach den Text der Zentrale.
        if (_surface == NoteSurface.Central) view = CentralTasks.Wording(view);
        var json = HostMessages.TasksState(view);
        FinishDeletes(snapshot.Tasks);
        if (!string.Equals(json, _lastJson, StringComparison.Ordinal))
        {
            _lastJson = json;
            CountUnseen(snapshot.Tasks);
        }
        return new TasksStateResult(json, runner, snapshot.AnyRunning);
    });

    /// <summary>Vorschau eines Takts im Formular samt geerbtem Freigabemodus des Ordners. Über dieselbe Warteschlange wie alles andere, damit die Antworten in der
    /// Reihenfolge der Anfragen kommen; <paramref name="folder"/> hat die Pfadregel schon bestanden (null = kein Modus).</summary>
    public Task<AutoTaskPreviewView> PreviewAsync(AutoTaskSchedule? schedule, string? error, string? folder) => Enqueue(() =>
    {
        var now = TimeProvider.System.GetLocalNow();
        var preview = AutoTaskView.Preview(schedule, error, now, TimeZoneInfo.Local);
        return folder is null ? preview : preview with { InheritedMode = Reader().InheritedModeFor(folder, now) };
    });

    /// <summary>Punkt am Knopf neu zählen (und ausstehende Löschungen erledigen).</summary>
    public Task RefreshUnseenAsync() => Enqueue(() =>
    {
        var tasks = AutoTaskStore.Read(_paths.TasksFile).Tasks;
        FinishDeletes(tasks);
        CountUnseen(tasks);
        return true;
    });

    // ── Änderungen an tasks.json ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>„Speichern“ des Formulars (Kopf).</summary>
    public Task<TaskSaveOutcome> SaveAsync(string? taskId, AutoTask draft) => Enqueue(() =>
    {
        AutoTask? saved = null;
        var errors = NoErrors;
        var now = TimeProvider.System.GetLocalNow();
        var file = AutoTaskStore.Update(_paths.TasksFile, list =>
        {
            var result = AutoTaskEdits.Save(list, taskId, draft, now, out var s, out var e);
            saved = s;
            errors = e;
            return result;
        }, MutexWait);
        if (file is null)
        {
            _log.Warn($"Aufgaben: Aufgabe {taskId ?? "(neu)"} nicht gespeichert (Aufgaben-Datei belegt oder unlesbar).");
            return new TaskSaveOutcome(null, new Dictionary<string, string> { [AutoTaskEdits.NoField] = FileProblem(HostTexts.TasksFileBusy) });
        }
        if (saved is null)
        {
            _log.Info($"Aufgaben: Aufgabe {taskId ?? "(neu)"} nicht gespeichert ({errors.Count} Fehler im Formular).");
            return new TaskSaveOutcome(null, errors);
        }
        _log.Info($"Aufgaben: Aufgabe {saved.Id} gespeichert ({(taskId is null ? "neu" : "geändert")}).");
        return new TaskSaveOutcome(saved.Id, NoErrors);
    });

    /// <summary>„⏸ Pausieren“ bzw. „▶ Fortsetzen“; null = erledigt, sonst ein Hinweis für die Seite.
    /// <paramref name="reviewedClaudeChange"/> = Stand „von Claude“, den die Seite gezeigt hat (task-set-active.changedAt;
    /// null = keiner): Fortsetzen bei „bitte prüfen“ nur mit genau diesem Stand; „von Claude“ entfernen
    /// Pausieren und Fortsetzen nur damit.</summary>
    public Task<TaskNotice?> SetActiveAsync(string taskId, bool active, DateTimeOffset? reviewedClaudeChange) => Enqueue<TaskNotice?>(() =>
    {
        var found = false;
        var stale = false;
        var now = TimeProvider.System.GetLocalNow();
        var file = AutoTaskStore.Update(_paths.TasksFile, list =>
        {
            // Mit der frisch gelesenen Liste unter dem Mutex: ein veraltetes Fenster aktiviert nie einen ungesehenen Auftrag.
            var result = AutoTaskEdits.SetActive(list, taskId, active, now, reviewedClaudeChange, out var f, out var s);
            found = f;
            stale = s;
            return result;
        }, MutexWait);
        if (file is null)
        {
            _log.Warn($"Aufgaben: Aufgabe {taskId} nicht {(active ? "fortgesetzt" : "pausiert")} (Aufgaben-Datei belegt oder unlesbar).");
            return TaskNotice.Of(FileProblem(HostTexts.TasksFileBusyAction));
        }
        if (!found) return TaskNotice.Of(HostTexts.TaskGone);
        if (stale)
        {
            _log.Info($"Aufgaben: Aufgabe {taskId} nicht fortgesetzt (bitte prüfen, gezeigter Stand fehlt oder veraltet).");
            return TaskNotice.ReviewStaleNotice;   // der Satz entsteht je Fläche (Fenster oder Zentrale)
        }
        _log.Info($"Aufgaben: Aufgabe {taskId} {(active ? "fortgesetzt" : "pausiert")}.");
        return (TaskNotice?)null;
    });

    /// <summary>Prüf-Aktion aus dem Dialog „Auftrag prüfen“ (Kopf, „Prüfen“): <paramref name="changedAt"/> = Stand „von
    /// Claude“, den der Dialog gezeigt hat (null = keiner → stale). Ergebnis als Code; geschrieben wird nur bei done.</summary>
    public Task<TaskReviewOutcome> ReviewAsync(string taskId, AutoTaskReviewAction action, DateTimeOffset? changedAt,
        IReadOnlyList<string>? tools) => Enqueue(() =>
    {
        var result = AutoTaskReviewResult.NotFound;
        var taken = 0;
        IReadOnlyList<string> fields = [];
        var now = TimeProvider.System.GetLocalNow();
        var file = AutoTaskStore.Update(_paths.TasksFile, list =>
        {
            // Mit der frisch gelesenen Liste unter dem Mutex: nie eine Aktion auf einen Auftrag, den der Dialog nicht zeigte.
            var next = AutoTaskEdits.Review(list, taskId, action, changedAt, tools, now, out var r, out var f);
            result = r;
            if (r == AutoTaskReviewResult.Done)   // Zahl der neu erlaubten Regeln (nur die Zahl kommt ins Protokoll)
                taken = (next.FirstOrDefault(t => t.Id == taskId)?.AllowedTools.Count ?? 0) - (list.FirstOrDefault(t => t.Id == taskId)?.AllowedTools.Count ?? 0);
            fields = f;
            return next;
        }, MutexWait);
        var name = AutoTaskReviewCodes.ActionName(action);
        if (file is null)
        {
            _log.Warn($"Aufgaben: Prüfung „{name}“ für {taskId} nicht gespeichert (Aufgaben-Datei belegt oder unlesbar).");   // de: Protokoll
            return new TaskReviewOutcome(AutoTaskReviewCodes.Busy, []);
        }
        var code = AutoTaskReviewCodes.Of(result);
        _log.Info(tools is { Count: > 0 } && result == AutoTaskReviewResult.Done
            ? $"Aufgaben: Aufgabe {taskId}: Prüfung „{name}“ → {code} ({taken} Regeln übernommen)." // de: Protokoll
            : $"Aufgaben: Aufgabe {taskId}: Prüfung „{name}“ → {code}.");   // de: Protokoll; nie Felder, Auftrag, Regeln oder Namen
        return new TaskReviewOutcome(code, result == AutoTaskReviewResult.BeforeInvalid ? fields : []);
    });

    /// <summary>Aufgabe samt Läufen löschen (Kopf, „Löschen“); null = erledigt, sonst ein Hinweis für die Seite.</summary>
    public Task<TaskNotice?> DeleteAsync(string taskId) => Enqueue<TaskNotice?>(() =>
    {
        var found = false;
        var file = AutoTaskStore.Update(_paths.TasksFile, list =>
        {
            var result = AutoTaskEdits.Remove(list, taskId, out var f);
            found = f;
            return result;
        }, MutexWait);
        if (file is null)
        {
            _log.Warn($"Aufgaben: Aufgabe {taskId} nicht gelöscht (Aufgaben-Datei belegt oder unlesbar).");
            return TaskNotice.Of(FileProblem(HostTexts.TasksFileBusyAction));
        }
        var unfinished = AutoTaskRunFolders.Unfinished(_paths.RunsRoot, taskId);
        foreach (var run in unfinished)
            TryWriteRequest(new AutoTaskRequest(AutoTaskRequest.Stop, taskId, run.RunId, null));
        _pendingDeletes.Add(taskId);
        FinishDeletes(file.Tasks);
        _log.Info(unfinished.Count == 0
            ? $"Aufgaben: Aufgabe {taskId} {(found ? "gelöscht" : "war schon gelöscht")}." // de: Protokoll
            : $"Aufgaben: Aufgabe {taskId} gelöscht; ihre Laufordner folgen, sobald kein Lauf mehr ohne Ende ist ({unfinished.Count} ohne Ende, „stop“ angefragt)."); // de: Protokoll
        return found ? null : TaskNotice.Of(HostTexts.TaskGone);
    });

    // ── Läufe ────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Datei „seen“ im Lauf (nur über ListRuns + Namen), dann „gesehen“ in der Liste der Aufgabensitzungen; danach den
    /// Punkt neu zählen. false = Laufordner nicht gefunden; dann nur „gesehen“ in der Liste – ein Lauf einer gelöschten Aufgabe
    /// (Laufordner weg) steht weiter in der Gruppe „Aufgaben“ der Zentrale, und seine Marke „Fehler“ verschwindet beim Ansehen
    /// seiner Seite; den Punkt zählt nur der Laufordner, also nichts neu zu zählen.</summary>
    public Task<bool> MarkSeenAsync(string taskId, string runId) => Enqueue(() =>
    {
        if (AutoTaskRunFolders.Find(_paths.RunsRoot, taskId, runId) is not { } folder)
        {
            MarkSeenInList(taskId, runId);
            return false;
        }
        AutoTaskRunFolders.MarkSeen(folder);
        MarkSeenInList(taskId, runId);
        CountUnseen(AutoTaskStore.Read(_paths.TasksFile).Tasks);
        return true;
    });

    /// <summary>Detail eines Laufs (null = gibt es nicht mehr).</summary>
    public Task<AutoTaskRunDetailView?> DetailAsync(string taskId, string runId) =>
        Enqueue(() =>
        {
            var detail = AutoTaskStateReader.Detail(_paths, taskId, runId, TimeZoneInfo.Local);
            return detail is not null && _surface == NoteSurface.Central ? CentralTasks.Wording(detail) : detail;   // Fenster zeigt die Fläche Fenster schon aus AutoTaskView
        });

    /// <summary>Ziel von „Im Gespräch fortsetzen“ (Ordner existiert, Sitzung in GUID-Form) oder der Grund.</summary>
    public Task<AutoTaskResume> ResumeAsync(string taskId, string runId) =>
        Enqueue(() => AutoTaskStateReader.Resume(_paths, taskId, runId, Directory.Exists));

    /// <summary>Ordner der Aufgabe aus tasks.json; null = es gibt sie nicht (mehr).</summary>
    public Task<string?> TaskFolderAsync(string taskId) => Enqueue(() =>
        AutoTaskStore.Read(_paths.TasksFile).Tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal))?.Folder);

    /// <summary>Vorprüfung für „Erlauben und erneut starten“: null = in Ordnung, sonst ein Hinweis für die Seite (kann eine
    /// Regel nennen – nie ins Protokoll). <paramref name="runId"/> = der Lauf, in dessen Detail der Knopf steht. <paramref name="approval"/> =
    /// gewünschter Freigabemodus
    /// – dieselben Prüfungen wie der Ausführer.</summary>
    public Task<TaskNotice?> AllowCheckAsync(string taskId, IReadOnlyList<string> rules, string? runId, ApprovalMode? approval) => Enqueue<TaskNotice?>(() =>
    {
        var task = AutoTaskStore.Read(_paths.TasksFile).Tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
        if (task is null) return TaskNotice.Of(HostTexts.TaskGone);
        // Der Grund kommt als Code: „bitte prüfen“ und „veraltet“ je Fläche, ungültige Regeln als roher Fehlertext.
        AutoTaskRunPolicy.AllowRulesWithReason(task, rules, approval,
            AutoTaskRunFolders.StartOfExisting(_paths.RunsRoot, taskId, runId, TimeProvider.System.GetLocalNow()), out var rejection);
        return rejection is null ? null : TaskNotice.Of(rejection);
    });

    /// <summary>Vorprüfung für „▶ Jetzt starten“ gegen die frisch gelesene Liste: null = Anfrage schreiben,
    /// sonst der Hinweis für die Seite (bei „bitte prüfen“ der Code <c>needsReview</c>; der Satz je Fläche).</summary>
    public Task<TaskNotice?> RunNowCheckAsync(string taskId) =>
        Enqueue<TaskNotice?>(() => AutoTaskRunPolicy.RunNowCheck(AutoTaskStore.Read(_paths.TasksFile).Tasks, taskId) is { } note ? TaskNotice.Of(note) : null);

    // ── Anfragen an den Ausführer ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Anfrage schreiben; voller Pfad oder null (Datei-Fehler, ins Protokoll).</summary>
    public Task<string?> RequestAsync(AutoTaskRequest request) => Enqueue(() => TryWriteRequest(request));

    /// <summary>Wer führt aus? Über die Warteschlange (Probe des Mutex auf dem Thread-Pool).</summary>
    public Task<AutoTaskRunnerState> RunnerStateAsync() => Enqueue(RunnerState);

    /// <summary>Nach dem Schreiben der Anfrage <paramref name="path"/> auf ihr Abholen warten: <see cref="PickUpStep.Done"/> = abgeholt; sonst zurückgenommen
    /// (<see cref="PickUpStep.WithdrawNoRunner"/> kein Ausführer, der sie nimmt; <see cref="PickUpStep.WithdrawTimeout"/>
    /// Ausführer da, aber 2 min nicht abgeholt). Läuft auf dem Thread-Pool; das Warten belegt die Warteschlange nicht, nur
    /// die Abfrage des Ausführers läuft darin. Läuft auch weiter, wenn das Fenster inzwischen zu ist.</summary>
    public async Task<PickUpStep> AwaitPickUpAsync(string path, string kind)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(kind);
        var written = Environment.TickCount64;   // monoton: Uhrsprünge zählen nicht
        var wait = AutoTaskPickUp.FirstWait;
        while (true)
        {
            await Task.Delay(wait).ConfigureAwait(false);
            wait = AutoTaskPickUp.PollInterval;
            var stillThere = File.Exists(path);
            var runner = stillThere ? await RunnerStateAsync().ConfigureAwait(false) : AutoTaskRunnerState.None;
            var elapsed = TimeSpan.FromMilliseconds(Environment.TickCount64 - written);
            var step = AutoTaskPickUp.Decide(elapsed, stillThere, runner, kind, _config().TasksEnabled);
            if (step == PickUpStep.Wait) continue;
            if (step == PickUpStep.Done) return step;
            return Withdraw(path) ? step : PickUpStep.Done;   // false: eben doch abgeholt
        }
    }

    /// <summary>true = die Anfrage lag noch und ist zurückgenommen (nicht abgeholt); false = abgeholt bzw. wird gerade
    /// abgeholt (Kopf, „Anfragen“; AutoTaskRequest.Withdraw, blockiert bis ≈ 150 ms, nur auf dem Thread-Pool). Wirft nie.</summary>
    private static bool Withdraw(string path) => AutoTaskRequest.Withdraw(path);

    // ── Intern ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Arbeit hinter der vorigen auf dem Thread-Pool (Kopf, „Warteschlange“).</summary>
    private Task<T> Enqueue<T>(Func<T> work)
    {
        lock (_laneGate)
        {
            var next = _lane.ContinueWith(_ => work(), CancellationToken.None, TaskContinuationOptions.DenyChildAttach,
                                          TaskScheduler.Default);
            _lane = next;
            return next;
        }
    }

    private AutoTaskRunnerState RunnerState()
    {
        if (_runner?.IsRunner == true) return AutoTaskRunnerState.Self;
        return AutoTaskRunnerProbe.Decide(false, _config().TasksEnabled, AutoTaskRunnerProbe.IsFree(_paths.RunnerMutexName));
    }

    /// <summary>Leser mit Zwischenspeicher; beim ersten Lesen angelegt (Claudes Ordner und die managed settings wie
    /// HookSession.PrepareStatusLine; dass Claude den Ordner über %ProgramFiles% bildet, ist Annahme).</summary>
    private AutoTaskStateReader Reader()
    {
        if (_reader is { } reader) return reader;
        var projects = ClaudeHome.ProjectsDir(null, Environment.GetEnvironmentVariable);
        var claudeHome = projects is null ? "" : ClaudeHome.RootOf(projects);
        var managed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClaudeCode", "managed-settings.json");
        return _reader = new AutoTaskStateReader(_paths, folder =>
            PermissionDefaults.FindDefaultMode(new PermissionInputs(managed, folder, claudeHome), path => SettingsMerge.ReadFile(path).Text));
    }

    /// <summary>Vorschläge für Modell und Effort: Gesehenes des Cockpits und die Werte der Aufgaben. Wirft nie.</summary>
    private AutoTaskSuggestions Suggestions(IReadOnlyList<AutoTask> tasks)
    {
        try
        {
            var (models, effort) = _seen?.Invoke() ?? ([], null);
            return AutoTaskSuggestions.Build(models, effort, tasks);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NullReferenceException)
        {
            _log.Warn($"Aufgaben: Vorschläge für Modell und Effort nicht gelesen ({e.GetType().Name}).");
            return AutoTaskSuggestions.Build([], null, tasks);
        }
    }

    /// <summary>Punkt am Knopf: ungesehene Läufe und Aufgaben mit „bitte prüfen“; UnseenChanged nur, wenn sich
    /// eine der beiden Zahlen ändert.</summary>
    private void CountUnseen(IReadOnlyList<AutoTask> tasks)
    {
        var count = AutoTaskNotices.UnseenCount(_paths.RunsRoot, tasks);
        var review = AutoTaskNotices.ReviewCount(tasks);
        if (count == _unseen && review == _review) return;
        _unseen = count;
        _review = review;
        if (!_stopped) UnseenChanged?.Invoke(count, review);
    }

    /// <summary>„gesehen“ in task-sessions.json (Kopf, „Gesehen“): nur, wenn der Lauf dort ungesehen steht; ein Fehler nur ins
    /// Protokoll – die Datei „seen“ im Laufordner bleibt maßgeblich, und der Ausführer übernimmt sie mit dem Ende des Laufs. Ist
    /// die Liste nicht lesbar, schreibt dieser Weg nichts: Eine defekte Liste legt nur der Ausführer beiseite, mit Protokollzeile
    /// und neuem Nachtrag; ein vorübergehender Lesefehler kostet höchstens dieses „gesehen“ in der
    /// Liste, solange der Lauf aufgehoben ist, gilt ohnehin der Stand aus dem Laufordner.</summary>
    private void MarkSeenInList(string taskId, string runId)
    {
        var path = _paths.SessionsFile;
        var current = AutoTaskSessionList.Read(path);
        if (current.Unreadable || ReferenceEquals(AutoTaskSessionList.MarkSeen(current, taskId, runId), current)) return;
        if (!AutoTaskSessionList.Update(path, doc => AutoTaskSessionList.MarkSeen(doc, taskId, runId), MutexWait))
            _log.Warn("Aufgaben: Liste der Aufgabensitzungen: „gesehen“ nicht geschrieben (Zeitlimit oder Dateifehler).");
    }

    /// <summary>Laufordner gelöschter Aufgaben, sobald kein Lauf mehr ohne Ende ist (Kopf, „Löschen“).</summary>
    private void FinishDeletes(IReadOnlyList<AutoTask> tasks)
    {
        if (_pendingDeletes.Count == 0) return;
        foreach (var id in _pendingDeletes.ToArray())
        {
            if (tasks.Any(t => string.Equals(t.Id, id, StringComparison.Ordinal)))
            {
                _pendingDeletes.Remove(id);   // von Hand wieder eingetragen: nichts löschen
                continue;
            }
            if (AutoTaskRunFolders.Unfinished(_paths.RunsRoot, id).Count > 0) continue;
            if (!AutoTaskRunFolders.DeleteTask(_paths.RunsRoot, id)) continue;   // etwas ist offen: beim nächsten Mal
            _pendingDeletes.Remove(id);
            _log.Info($"Aufgaben: Läufe der Aufgabe {id} gelöscht.");
        }
    }

    /// <summary>Hinweis, wenn Update null lieferte: unlesbare Datei oder (sonst) belegt.</summary>
    private string FileProblem(string busy) =>
        AutoTaskStore.Read(_paths.TasksFile).Unreadable ? HostTexts.TasksFileUnreadable : busy;

    private string? TryWriteRequest(AutoTaskRequest request)
    {
        var what = request.RunId is null ? request.TaskId : $"{request.TaskId}/{request.RunId}";
        try
        {
            var path = AutoTaskRequest.Write(_paths.RequestsFolder, request);
            _log.Info($"Aufgaben: Anfrage „{request.Kind}“ für {what} geschrieben.");
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            _log.Warn($"Aufgaben: Anfrage „{request.Kind}“ für {what} nicht geschrieben ({e.GetType().Name}).");
            return null;
        }
    }
}
