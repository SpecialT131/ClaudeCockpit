// AutoTaskRunner.cs – Ausführer der automatischen Aufgaben: genau ein Cockpit je Benutzer startet die Läufe
// Stand: 2026-12-18
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Pty;

namespace ClaudeCockpit.App.Hosting;

internal sealed class AutoTaskRunner : IDisposable
{
    private const string ThreadName = "Aufgaben"; // de: Protokoll
    private const long AttemptIntervalMs = 30_000;                         // alle 30 s neu versuchen
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(2);   // Anfragen alle 2 s
    private static readonly TimeSpan DisposeWait = TimeSpan.FromMilliseconds(300);   // UI-Thread
    private static readonly TimeSpan StoreWait = TimeSpan.FromSeconds(2);      // Mutex der Aufgaben-Datei
    private static readonly TimeSpan StoreRetryWait = TimeSpan.FromMilliseconds(250);
    // Abstand der Versuche des Nachtrags nach einem Fehlschlag: jeder Versuch liest die ganze Liste (bis 32 MiB), bei einer
    // dauerhaft unlesbaren tasks.json oder Schreibsperre sonst in jedem Takt.
    private static readonly TimeSpan BackfillRetryGap = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CatchUpSpan = TimeSpan.FromDays(AutoTaskPlanner.CatchUpDays);
    private const int MaxSessionTries = 30;                                     // Kopf der Ausgabe höchstens 30-mal
    private static readonly TimeSpan SessionsLogGap = TimeSpan.FromMinutes(1); // „nicht geschrieben“ höchstens je Minute
    private const string SessionsUnwritten = "Zeitlimit oder Dateifehler";      // Update meldet nur false, nie den Grund // de: Protokoll

    private readonly AutoTaskPaths _paths;
    private readonly Func<CockpitConfig> _config;
    private readonly Func<ClaudeLaunch?> _claude;
    private readonly string? _testClaude;
    private readonly FileLog _log;
    private readonly TimeProvider _time;
    private readonly IReadOnlyDictionary<string, string?> _parentEnvironment;   // einmal gelesen (wie StartupState)
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly ConcurrentQueue<Action> _outbox = new();
    private readonly CancellationTokenSource _cancel = new();   // bricht den Nachtrag der Liste beim Schließen ab
    private readonly Lock _startGate = new();
    private Thread? _thread;
    private volatile bool _stopping;
    private volatile bool _isRunner;
    private int _draining;
    private int _changedPending;
    private int _disposed;

    // ── nur der Thread „Aufgaben“ ──
    private Mutex? _mutex;
    private bool _mutexFailureLogged;
    private long _nextAttempt;   // Environment.TickCount64; 0 = sofort
    private bool _takeoverDone;  // erst nach der ganzen Übernahme
    private readonly AutoTaskQueue _queue = new();
    private bool _queueFileDirty;
    private bool _queueFileFailureLogged;
    private bool _unreadableLogged;
    private readonly ClaudeWaitTracker _claudeWait;   // Fix „Läufe warten beim Claude-Update“: Wartephase und Grenze (Core, monoton)
    private readonly List<ActiveRun> _active = [];
    private readonly Dictionary<string, AutoTaskRunRecord> _pendingWrites = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PlannedRun> _pendingAfterStart = [];
    private readonly FailureLogGate _failures = new();
    private readonly FailureLogGate _backgroundFailures = new();
    private DateTimeOffset _lastTick;
    private long _lastDueMinute;
    // Liste der Aufgabensitzungen (Kopf, „Liste der Aufgabensitzungen“): ausstehende Änderungen je (Aufgabe, Lauf), in der
    // Reihenfolge ihrer Entstehung zusammengesetzt; Nachtrag einmal je Lebenszeit.
    private readonly Dictionary<(string TaskId, string RunId), Func<AutoTaskSessionDocument, AutoTaskSessionDocument>> _pendingSessions = new();
    private long? _sessionsFailureLoggedAt;   // _time.GetTimestamp() der letzten Zeile „nicht geschrieben“
    private bool _backfillDone;
    private IReadOnlyList<AutoTaskSessionEntry>? _backfillEntries;   // gelesen, aber noch nicht geschrieben
    private AutoTaskFile? _backfillTasksFile;   // tasks.json aus der Übernahme, für den ersten Versuch des Nachtrags
    private bool _backfillTried;                // erster Versuch mit StoreWait, weitere mit StoreRetryWait
    private long? _backfillFailedAt;            // _time.GetTimestamp() des letzten gescheiterten Versuchs (BackfillRetryGap)
    private bool _reconcileDone;                // Abgleich offener Einträge einmal je Übernahme, nach dem Nachtrag
    private long? _reconcileFailedAt;           // wie _backfillFailedAt

    public AutoTaskRunner(AutoTaskPaths paths, Func<CockpitConfig> config, Func<ClaudeLaunch?> claude, string? testClaude,
                          FileLog log, TimeProvider time)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _claude = claude ?? throw new ArgumentNullException(nameof(claude));
        _testClaude = testClaude;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _claudeWait = new ClaudeWaitTracker(_time);
        _parentEnvironment = ChildEnvironment.FromCurrentProcess();
    }

    /// <summary>Hält dieses Cockpit den Mutex des Ausführers?</summary>
    public bool IsRunner => _isRunner;

    /// <summary>Etwas hat sich geändert (Ausführer ja/nein, Lauf gestartet oder beendet, Warteschlange); auf dem
    /// Thread-Pool, zusammengefasst.</summary>
    public event Action? Changed;

    /// <summary>Ein Lauf ist beendet (auch ohne Prozess oder als Waise abgeschlossen); auf dem Thread-Pool.</summary>
    public event Action<AutoTaskRunRecord>? RunEnded;

    /// <summary>Startet den Thread „Aufgaben“ (einmal; nach <see cref="Dispose"/> nicht mehr).</summary>
    public void Start()
    {
        lock (_startGate)
        {
            if (_thread is not null || Volatile.Read(ref _disposed) != 0) return;
            _thread = LowPriorityThread.Start(ThreadName, Run, text => PostLog(true, text));
        }
    }

    /// <summary>Beendet keinen Lauf; weckt den Thread, wartet höchstens 300 ms (er gibt den Mutex frei; den Rest erledigt er
    /// allein bis zum Prozessende). Mehrfach aufrufbar, wirft nie.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopping = true;
        _cancel.Cancel();   // ein laufender Nachtrag endet zwischen zwei Laufordnern
        _wake.Set();
        Thread? thread;
        lock (_startGate) thread = _thread;
        var ended = thread is null || thread.Join(DisposeWait);
        if (!ended)
        {
            _log.Info("Aufgaben: Ausführer nach 300 ms noch nicht beendet; er gibt allein ab oder endet mit dem Prozess.");
            return;   // der Thread benutzt _wake noch
        }
        // Die letzten Zeilen (etwa „Ausführung abgegeben“) noch vor dem Prozessende schreiben.
        if (Interlocked.CompareExchange(ref _draining, 1, 0) == 0) Drain();
        _wake.Dispose();
        _cancel.Dispose();
    }

    // ── Thread „Aufgaben“ ───────────────────────────────────────────────────────────────────────────────────────────

    private TimeZoneInfo Zone => _time.LocalTimeZone;

    private DateTimeOffset Now() => _time.GetLocalNow();

    private void Run()
    {
        try
        {
            while (!_stopping)
            {
                try
                {
                    Tick();
                }
                catch (Exception e)
                {
                    if (_failures.ShouldLog())
                        PostLog(true, $"Aufgaben: Takt fehlgeschlagen ({e.GetType().Name}, {_failures.Count}. Fehler).");
                }
                if (_stopping) break;
                _wake.Wait(TickInterval);
            }
        }
        finally
        {
            try
            {
                Shutdown();
            }
            catch (Exception e)
            {
                PostLog(true, $"Aufgaben: Abgeben beim Schließen fehlgeschlagen ({e.GetType().Name}).");
            }
        }
    }

    private void Tick()
    {
        if (!_isRunner && !TryAcquire()) return;
        if (!_takeoverDone)
        {
            TakeOver();   // bis sie ganz durchgelaufen ist kein Start; wirft sie, im nächsten Takt erneut
            if (!_takeoverDone) return;
        }

        var enabled = _config().TasksEnabled;
        RetryPendingWrites();
        if (!_stopping) RetryPendingSessions();
        TakeRequests(enabled);
        WatchRuns();
        if (enabled && !_stopping)
        {
            CheckDue();
            StartNext();
        }
        RetryAfterStart();
        FlushQueueFile();
        // Nachtrag der Liste erst nach den Starts dieses Takts – er liest alle aufgehobenen Läufe und hielte sonst
        // einen fälligen Start auf; scheitert er, folgt der nächste Versuch nach BackfillRetryGap.
        if (enabled && !_backfillDone && !_stopping) BackfillSessions();
        if (enabled && _backfillDone && !_reconcileDone && !_stopping) ReconcileSessions();
        // abgeben erst, wenn kein Lauf mehr läuft und nichts mehr zu schreiben ist.
        if (AutoTaskRunPolicy.ShouldRelease(enabled, _active.Count > 0, _pendingWrites.Count > 0 || _pendingAfterStart.Count > 0))
            Release("in diesem Cockpit ausgeschaltet");
    }

    // ── Mutex ──

    private bool TryAcquire()
    {
        var tick = Environment.TickCount64;
        if (tick < _nextAttempt || _stopping) return false;
        _nextAttempt = tick + AttemptIntervalMs;
        if (!_config().TasksEnabled) return false;   // nie Ausführer, solange hier ausgeschaltet

        bool acquired;
        var abandoned = false;
        try
        {
            _mutex ??= new Mutex(initiallyOwned: false, _paths.RunnerMutexName);
            try
            {
                acquired = _mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;   // der vorige Ausführer endete ohne Freigabe: jetzt gehört er diesem Thread
                abandoned = true;
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            if (!_mutexFailureLogged)
                PostLog(true, $"Aufgaben: Mutex des Ausführers nicht verfügbar ({e.GetType().Name}); neuer Versuch in 30 s.");
            _mutexFailureLogged = true;
            return false;
        }
        if (!acquired) return false;

        _isRunner = true;
        _takeoverDone = false;
        PostLog(false, abandoned
            ? "Aufgaben: dieses Cockpit führt die Aufgaben aus (der vorige Ausführer endete ohne Freigabe)." // de: Protokoll
            : "Aufgaben: dieses Cockpit führt die Aufgaben aus."); // de: Protokoll
        RaiseChanged();
        return true;
    }

    /// <summary>Übernahme der Ausführung (Kopf: „Übernahme“). Setzt <c>_takeoverDone</c> erst ganz am Ende.</summary>
    private void TakeOver()
    {
        var file = AutoTaskStore.Read(_paths.TasksFile);
        if (!file.Unreadable)
        {
            foreach (var warning in file.Warnings)
                PostLog(true, "Aufgaben: " + warning);   // ohne Inhalte der Aufgaben (AutoTaskStore)
        }
        NoteTasksFile(file);
        var now = Now();
        if (!TakeOverOrphans(file.Tasks, now)) return;   // beim Schließen unterbrochen

        if (file.Unreadable)
        {
            // kein CatchUp auf einer leeren Liste; Due holt dasselbe Fenster (7 Tage) nach, sobald die Datei lesbar ist.
            _lastTick = now - CatchUpSpan;
            _lastDueMinute = 0;
        }
        else
        {
            var catchUp = AutoTaskPlanner.CatchUp(file.Tasks, now, Zone);
            foreach (var run in catchUp)
                _queue.Enqueue(run);
            if (catchUp.Count > 0)
                PostLog(false, catchUp.Count == 1
                    ? "Aufgaben: 1 Nachlauf eingereiht." // de: Protokoll
                    : string.Create(CultureInfo.InvariantCulture, $"Aufgaben: {catchUp.Count} Nachläufe eingereiht.")); // de: Protokoll
            _lastTick = now;
            _lastDueMinute = MinuteOf(now);
        }
        _queueFileDirty = true;   // auch leer – ersetzt die Datei eines Ausführers, der ohne Abgabe endete
        FlushQueueFile();
        _takeoverDone = true;
        RaiseChanged();
        // Nachtrag der Liste: erst am Ende des Takts (Tick, nach StartNext), damit er weder Waisen noch Starts
        // aufhält; die gerade gelesene tasks.json nimmt er mit.
        _backfillTasksFile = file;
        _reconcileDone = false;   // je Übernahme einmal die offenen Einträge abgleichen
        _reconcileFailedAt = null;
    }

    /// <summary>Gibt die Ausführung ab: Warteschlange verworfen, queue.json gelöscht, Mutex frei.</summary>
    private void Release(string reason)
    {
        // Liste der Aufgabensitzungen: ein letzter Versuch mit kurzer Wartezeit (wie die Vermerke beim Schließen); sie hält
        // das Abgeben nicht auf (ShouldRelease kennt sie nicht), der Rest fällt weg. Läuft ein Lauf nach dem Schließen weiter,
        // trägt ihn der nächste Ausführer nach der Übernahme früh und am Ende ein.
        if (_pendingSessions.Count > 0 && !FlushPendingSessions(out var why))
        {
            var lost = _pendingSessions.Count == 1
                ? "1 Eintrag" // de: Protokoll
                : string.Create(CultureInfo.InvariantCulture, $"{_pendingSessions.Count} Einträge"); // de: Protokoll
            PostLog(true, $"Aufgaben: Liste der Aufgabensitzungen beim Abgeben nicht geschrieben ({why}); {lost} verworfen.");
            _pendingSessions.Clear();
        }
        _claudeWait.Reset();   // Wartephase und Zählung von „fehlt“ gelten nur für diesen Ausführer
        _backfillEntries = null;
        _backfillTasksFile = null;
        var dropped = 0;
        while (_queue.Dequeue() is not null) dropped++;
        AutoTaskQueueFile.Delete(_paths.QueueFile);   // vor der Freigabe, sonst träfe es die Datei des nächsten Ausführers
        _queueFileDirty = false;
        try
        {
            _mutex?.ReleaseMutex();
        }
        catch (Exception e) when (e is ApplicationException or ObjectDisposedException)
        {
            // nicht (mehr) im Besitz dieses Threads
        }
        _isRunner = false;
        _takeoverDone = false;
        _nextAttempt = Environment.TickCount64 + AttemptIntervalMs;
        PostLog(false, dropped == 0
            ? $"Aufgaben: Ausführung abgegeben ({reason})." // de: Protokoll
            : string.Create(CultureInfo.InvariantCulture, $"Aufgaben: Ausführung abgegeben ({reason}; {dropped} wartende Läufe verworfen).")); // de: Protokoll
        RaiseChanged();
    }

    private void Shutdown()
    {
        if (_isRunner)
        {
            RetryPendingWrites();
            foreach (var run in _active)
            {
                PostLog(false, $"Aufgaben: Lauf {run.TaskId}/{run.RunId} läuft nach dem Schließen weiter.");
                run.Process?.Dispose();   // nur der Griff; der Prozess läuft weiter
            }
            _active.Clear();
            // je offenem Vermerk „Termin gelaufen“ ein letzter Versuch (RetryAfterStart bricht bei
            // _stopping ab) – sonst reihte der nächste Ausführer denselben Termin als Nachlauf ein („einmalig“ liefe zweimal).
            for (var i = _pendingAfterStart.Count - 1; i >= 0; i--)
            {
                if (TryAfterStart(_pendingAfterStart[i], StoreRetryWait))
                    _pendingAfterStart.RemoveAt(i);
            }
            if (_pendingAfterStart.Count > 0)
                PostLog(true, string.Create(CultureInfo.InvariantCulture,
                    $"Aufgaben: {_pendingAfterStart.Count} Termin(e) nicht als gelaufen vermerkt (Aufgaben-Datei belegt)."));
            Release("Cockpit schließt"); // de: Protokoll
        }
        _mutex?.Dispose();
        _mutex = null;
    }

    // ── Waisen ──

    /// <summary>erst alle lebenden Waisen übernehmen, dann die toten abschließen, je Aufgabe einmal aufräumen.
    /// false, wenn das Schließen die Übernahme unterbrach.</summary>
    private bool TakeOverOrphans(IReadOnlyList<AutoTask> tasks, DateTimeOffset now)
    {
        var dead = new List<(string Folder, string TaskId, string RunId, AutoTaskRunRecord Record)>();
        foreach (var taskId in TaskFolderIds())
        {
            IReadOnlyList<string> folders;
            try
            {
                folders = AutoTaskRunFolders.ListRuns(_paths.RunsRoot, taskId);
            }
            catch (Exception e) when (IsFileError(e))
            {
                PostLog(true, $"Aufgaben: Läufe von {taskId} nicht lesbar ({e.GetType().Name}).");
                continue;
            }
            foreach (var folder in folders)
            {
                if (_stopping) return false;
                var runId = Path.GetFileName(folder);
                if (IsActive(folder) || AutoTaskRunRecord.Read(folder) is not { Ended: null } record) continue;
                if (!string.Equals(record.TaskId, taskId, StringComparison.Ordinal) || !string.Equals(record.RunId, runId, StringComparison.Ordinal))
                {
                    PostLog(true, $"Aufgaben: run.json in {taskId}/{runId} passt nicht zum Ordner; übergangen.");
                    continue;
                }
                var alive = record is { Pid: { } pid, ProcessCreatedUtcTicks: { } ticks } && DetachedProcess.IsAlive(pid, ticks);
                if (AutoTaskRunPolicy.Orphan(record, alive) == OrphanAction.Adopt)
                {
                    var task = tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
                    _active.Add(new ActiveRun(folder, taskId, runId, record, null, AutoTaskRunPolicy.MaxMinutesOf(task),
                                              AutoTaskRunPolicy.RunTimeAtAdoption(record, now), now));
                    PostLog(false, string.Create(CultureInfo.InvariantCulture, $"Aufgaben: Lauf {taskId}/{runId} übernommen (Prozess {record.Pid})."));
                }
                else
                {
                    dead.Add((folder, taskId, runId, record));
                }
            }
        }

        foreach (var (folder, taskId, runId, record) in dead)
        {
            if (_stopping) return false;
            var outcome = AutoTaskOutputReader.Read(Path.Combine(folder, AutoTaskRunFolders.OutputFile), exitCode: null);
            Complete(folder, taskId, runId, AutoTaskRunPolicy.Finished(record, outcome.State, exitCode: null, Now()), prune: false,
                     outcome: outcome);
        }
        foreach (var taskId in dead.Select(d => d.TaskId).Distinct(StringComparer.Ordinal))
            Prune(taskId);
        return true;
    }

    /// <summary>Kennungen der Ordner unter <c>task-runs</c> (auch gelöschter Aufgaben; nur gültige Kennungen, also nie
    /// <c>requests</c>).</summary>
    private IReadOnlyList<string> TaskFolderIds()
    {
        try
        {
            if (!Directory.Exists(_paths.RunsRoot)) return [];
            return Directory.EnumerateDirectories(_paths.RunsRoot)
                .Select(Path.GetFileName)
                .Where(AutoTask.IsValidId)
                .Select(name => name!)
                .Order(StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception e) when (IsFileError(e))
        {
            PostLog(true, $"Aufgaben: Ordner der Läufe nicht lesbar ({e.GetType().Name}).");
            return [];
        }
    }

    // ── Anfragen ──

    private void TakeRequests(bool enabled)
    {
        IReadOnlyList<AutoTaskRequest> requests;
        try
        {
            requests = AutoTaskRequest.TakeAll(_paths.RequestsFolder, warning => PostLog(true, "Aufgaben: " + warning),
                kind => AutoTaskRunPolicy.TakesRequest(kind, enabled));   // ausgeschaltet nur „stop“
        }
        catch (Exception e) when (IsFileError(e))
        {
            if (_failures.ShouldLog())
                PostLog(true, $"Aufgaben: Anfragen nicht lesbar ({e.GetType().Name}).");
            return;
        }
        foreach (var request in requests)
        {
            switch (request.Kind)
            {
                case AutoTaskRequest.Stop:
                    RequestStop(request);
                    break;
                case AutoTaskRequest.RunNow when !enabled:
                case AutoTaskRequest.AllowAndRun when !enabled:
                case AutoTaskRequest.AllowAutoAndRun when !enabled:   // F1 angenommen
                    PostLog(false, $"Aufgaben: Anfrage „{request.Kind}“ für {request.TaskId} verworfen (in diesem Cockpit ausgeschaltet).");
                    break;
                case AutoTaskRequest.RunNow:
                    EnqueueManual(request.TaskId);
                    break;
                case AutoTaskRequest.AllowAndRun:
                case AutoTaskRequest.AllowAutoAndRun:   // dazu der Freigabemodus „Automatisch“
                    AllowAndRun(request);
                    break;
            }
        }
    }

    private void EnqueueManual(string taskId)
    {
        _queue.Enqueue(new PlannedRun(taskId, null, CatchUp: false, Manual: true));
        _queueFileDirty = true;
        PostLog(false, $"Aufgaben: „Jetzt starten“ für {taskId} eingereiht.");
        RaiseChanged();
    }

    private void RequestStop(AutoTaskRequest request)
    {
        // Nur der laufende Lauf mit genau dieser Kennung (Vergleich; die Kennung wird nie zu einem Pfad).
        var run = request.RunId is null ? null : _active.FirstOrDefault(r =>
            string.Equals(r.TaskId, request.TaskId, StringComparison.Ordinal) && string.Equals(r.RunId, request.RunId, StringComparison.Ordinal));
        if (run is null)
        {
            PostLog(false, $"Aufgaben: „Stoppen“ für {request.TaskId}/{request.RunId ?? "–"}: kein solcher laufender Lauf.");
            return;
        }
        run.StopRequested = true;
        PostLog(false, $"Aufgaben: „Stoppen“ für {run.TaskId}/{run.RunId} angefordert.");
    }

    private void AllowAndRun(AutoTaskRequest request)
    {
        AutoTaskRunNote? rejection = null;
        var found = false;
        var changed = false;
        // Start des Laufs, in dessen Detail erlaubt wurde (aus der runId der Anfrage; ohne runId
        // unbekannt → bei „von Claude“ abgelehnt). Claudes Änderungen ab diesem Start sperren das Erlauben.
        var runStarted = AutoTaskRunFolders.StartOfExisting(_paths.RunsRoot, request.TaskId, request.RunId, Now());
        var result = UpdateTasks(tasks => tasks.Select(task =>
        {
            if (!string.Equals(task.Id, request.TaskId, StringComparison.Ordinal)) return task;
            found = true;
            // der Modus nur aus der Art der Anfrage (request.Approval: „Automatisch“ bei
            // allow-auto-and-run, sonst null = der Modus der Aufgabe bleibt); dieselben Prüfungen, Regeln und Modus gemeinsam.
            var allowed = AutoTaskRunPolicy.AllowRulesWithReason(task, request.Rules!, request.Approval, runStarted, out rejection);   // frisch gelesene Aufgabe
            // „übernommen“ nur bei neuen Regeln oder neuem Modus – fällt nur der Vermerk „von Claude“,
            // waren sie schon vorhanden.
            changed = !allowed.AllowedTools.SequenceEqual(task.AllowedTools, StringComparer.Ordinal) || allowed.Approval != task.Approval;
            return allowed;
        }).ToList(), StoreWait);

        var manual = new PlannedRun(request.TaskId, null, CatchUp: false, Manual: true);
        if (result is null)
        {
            // Mutex belegt oder Datei unlesbar: sichtbar statt still verworfen – nur, wenn es die Aufgabe gibt.
            if (!AutoTaskStore.Read(_paths.TasksFile).Tasks.Any(t => string.Equals(t.Id, request.TaskId, StringComparison.Ordinal)))
            {
                PostLog(false, $"Aufgaben: „Erlauben und erneut starten“ für {request.TaskId}: Aufgabe fehlt.");
                return;
            }
            PostLog(true, $"Aufgaben: Regeln für {request.TaskId} nicht gespeichert (Aufgaben-Datei belegt oder unlesbar).");
            RecordWithoutProcess(manual, null, null, AutoTaskRunNote.RulesNotSaved());
            return;
        }
        if (!found)
        {
            PostLog(false, $"Aufgaben: „Erlauben und erneut starten“ für {request.TaskId}: Aufgabe fehlt.");
            return;
        }
        if (rejection is not null)
        {
            // sichtbarer Lauf ohne Prozess; der Fehlertext kann eine Regel aus Claudes Ablehnung enthalten → nur run.json.
            // bei „bitte prüfen“ bzw. einer Änderung durch Claude ab dem Start des Laufs der
            // Satz allein (die Regeln sind nicht ungültig), im Protokoll nur der Grund.
            PostLog(false, $"Aufgaben: Regeln für {request.TaskId} {AllowRejectedLog(rejection)}.");
            RecordWithoutProcess(manual, null, null, rejection);   // der Hinweis ist das Detail
            return;
        }
        // allow-and-run wörtlich wie 1.4.0, nur allow-auto-and-run mit „Regeln/Freigabemodus“.
        var what = request.Kind == AutoTaskRequest.AllowAutoAndRun ? "Regeln/Freigabemodus" : "Regeln";   // de: Protokoll
        PostLog(false, changed ? $"Aufgaben: {what} für {request.TaskId} übernommen." : $"Aufgaben: {what} für {request.TaskId} schon vorhanden.");   // de: Protokoll
        EnqueueManual(request.TaskId);
    }

    /// <summary>Grund einer Ablehnung für das Protokoll – feste Wörter, nie der Fehlertext (er kann eine Regel nennen).</summary>
    private static string AllowRejectedLog(AutoTaskRunNote rejection) => rejection.Code switch
    {
        AutoTaskRunNoteCodes.NeedsReview => "nicht übernommen (bitte prüfen)", // de: Protokoll
        AutoTaskRunNoteCodes.AllowStale => "nicht übernommen (von Claude ab dem Start des Laufs geändert oder Lauf unbekannt)", // de: Protokoll
        _ => "abgelehnt",
    };

    // ── Laufende Läufe ──

    private void WatchRuns()
    {
        foreach (var run in _active.ToArray())
        {
            // Laufzeit je Takt; Ruhezustand und Uhrsprünge zählen nicht.
            var now = Now();
            run.RunTime = AutoTaskRunPolicy.AddRunTime(run.RunTime, run.LastSeen, now);
            run.LastSeen = now;
            if (HasEnded(run))
            {
                End(run, run.Process?.ExitCode, forced: null);
                continue;
            }
            // offene Prüfung (tasks.json war unlesbar, run.json stand noch aus) und übernommene Waisen.
            if (!run.TaskChecked && StopIfTaskGone(run)) continue;
            ListStarted(run);   // früh in die Liste, sobald system/init die Kennung nennt
            if (run.StopRequested)
                Kill(run, AutoTaskRunState.Stopped);
            else if (AutoTaskRunPolicy.IsOverTime(run.RunTime, run.MaxMinutes, _paths.Testing))
                Kill(run, AutoTaskRunState.TimeLimit);
        }
    }

    private static bool HasEnded(ActiveRun run) => run.Process is { } process
        ? process.HasExited
        : !DetachedProcess.IsAlive(run.Record.Pid!.Value, run.Record.ProcessCreatedUtcTicks!.Value);

    private void Kill(ActiveRun run, AutoTaskRunState requested)
    {
        var wasRunning = !HasEnded(run);
        var killed = DetachedProcess.KillTree(run.Record.Pid!.Value, run.Record.ProcessCreatedUtcTicks!.Value);   // ≤ ≈ 1 s
        var forced = AutoTaskRunPolicy.StateAfterKill(requested, wasRunning, killed);
        if (!HasEnded(run))
        {
            if (!run.KillFailedLogged)
                PostLog(true, $"Aufgaben: Lauf {run.TaskId}/{run.RunId} ließ sich nicht beenden; neuer Versuch im nächsten Takt.");
            run.KillFailedLogged = true;
            return;
        }
        End(run, run.Process?.ExitCode, forced);
    }

    private void End(ActiveRun run, int? exitCode, AutoTaskRunState? forced)
    {
        var outcome = AutoTaskOutputReader.Read(Path.Combine(run.Folder, AutoTaskRunFolders.OutputFile), exitCode);
        var state = AutoTaskRunPolicy.FinalState(forced, outcome);   // ein Ergebnis in der Ausgabe geht vor
        var record = AutoTaskRunPolicy.Finished(run.Record, state, exitCode, Now());
        if (AutoTaskRunPolicy.ForcedNoteCode(forced, outcome) is { } note)
            record = AutoTaskRunPolicy.WithNote(record, note);
        run.Process?.Dispose();
        _active.Remove(run);
        Complete(run.Folder, run.TaskId, run.RunId, record, outcome: outcome);
    }

    /// <summary>Beendeter Lauf: run.json, Eintrag in der Liste der Aufgabensitzungen (nur mit <paramref name="outcome"/>, also
    /// nie für Läufe ohne Prozess), Aufräumen, Protokoll, RunEnded.</summary>
    private void Complete(string folder, string taskId, string runId, AutoTaskRunRecord record, bool prune = true,
                          AutoTaskOutcome? outcome = null)
    {
        WriteRecord(folder, taskId, runId, record);
        if (outcome is not null) ListEnded(folder, taskId, runId, record, outcome);
        if (prune) Prune(taskId);
        var exit = record.ExitCode is { } code ? string.Create(CultureInfo.InvariantCulture, $" (Exit {code})") : "";
        PostLog(false, $"Aufgaben: Lauf {taskId}/{runId} {AutoTaskRunPolicy.StateWord(record.State)}{exit}.");
        RaiseRunEnded(record);
        RaiseChanged();
    }

    // ── Fällige Läufe und Start ──

    private void CheckDue()
    {
        var now = Now();
        var minute = MinuteOf(now);
        if (minute == _lastDueMinute) return;
        var file = AutoTaskStore.Read(_paths.TasksFile);
        NoteTasksFile(file);
        if (file.Unreadable) return;   // weder lastTick noch die Minute rücken vor; Due holt nach, sobald lesbar
        _lastDueMinute = minute;
        var due = AutoTaskPlanner.Due(file.Tasks, _lastTick, now, Zone);
        _lastTick = now;
        foreach (var run in due)
            _queue.Enqueue(run);
        if (due.Count == 0) return;
        _queueFileDirty = true;
        PostLog(false, due.Count == 1
            ? "Aufgaben: 1 fälliger Lauf eingereiht." // de: Protokoll
            : string.Create(CultureInfo.InvariantCulture, $"Aufgaben: {due.Count} fällige Läufe eingereiht.")); // de: Protokoll
        RaiseChanged();
    }

    private void StartNext()
    {
        while (_active.Count == 0 && !_stopping && _queue.Count > 0)
        {
            if (!ClaudeReady()) return;   // Platzhalter des npm-Pakets: der Lauf bleibt in der Schlange (Kopf)
            var file = AutoTaskStore.Read(_paths.TasksFile);   // frisch gelesen
            NoteTasksFile(file);
            if (file.Unreadable) return;   // der Lauf bleibt in der Schlange, bis die Datei lesbar ist
            if (_queue.Dequeue() is not { } next) return;
            _queueFileDirty = true;
            FlushQueueFile();   // nicht mehr „wartet“, bevor er „läuft“
            if (!AutoTaskRunPolicy.CanStart(_active.Count > 0, next)) break;
            var task = AutoTaskRunPolicy.Resolve(next, file.Tasks);
            if (task is null)
            {
                PostLog(false, $"Aufgaben: geplanter Lauf für {next.TaskId} übergangen (gelöscht, pausiert, schon gelaufen oder bitte prüfen).");
                RaiseChanged();
                continue;
            }
            StartRun(next, task);
        }
    }

    private void StartRun(PlannedRun next, AutoTask task)
    {
        // die Zahl „verpasst“ vor dem Start des Nachlaufs (danach setzt AfterStart LastScheduledRun).
        var missed = next.CatchUp ? AutoTaskRunNote.Missed(AutoTaskPlanner.Missed(task, Now(), Zone)) : null;
        var detail = missed is null ? null : AutoTaskRunNotes.Text(missed, NoteSurface.Window);
        IReadOnlyList<AutoTaskRunNote>? notes = missed is null ? null : [missed];
        var plan = AutoTaskLaunch.CreateWithReason(task, _claude(), _testClaude, _parentEnvironment, Guid.NewGuid, Directory.Exists, out var rejection);
        if (plan is null)
        {
            RecordWithoutProcess(next, detail, notes, rejection ?? AutoTaskRunNote.StartFailed(null, null));
            AfterStart(next);   // der Termin gilt als versucht
            return;
        }

        var now = Now();
        string folder;
        try
        {
            folder = AutoTaskRunFolders.NewRunFolder(_paths.RunsRoot, task.Id, now);
        }
        catch (Exception e) when (IsFileError(e))
        {
            PostLog(true, $"Aufgaben: Laufordner für {task.Id} nicht angelegt ({e.GetType().Name}); der Lauf entfällt.");
            AfterStart(next);
            return;
        }
        var runId = Path.GetFileName(folder);
        DetachedRun process;
        try
        {
            process = DetachedProcess.Start(plan.Executable, plan.CommandLine, plan.WorkingDirectory, plan.Environment,
                                            Path.Combine(folder, AutoTaskRunFolders.OutputFile), Path.Combine(folder, AutoTaskRunFolders.ErrorFile));
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException)
        {
            var code = e is Win32Exception win32 ? win32.NativeErrorCode : (int?)null;
            if (AutoTaskRunPolicy.IsProgramNotFound(code) && ShouldRequeueAfterNotFound())
            {
                // Datei fehlt gerade (Claude-Update): zurückstellen – kein Complete, kein AfterStart, der Termin gilt nicht als versucht.
                try { Directory.Delete(folder, recursive: true); }
                catch (Exception d) when (IsFileError(d)) { PostLog(false, $"Aufgaben: Laufordner {runId} nicht entfernt ({d.GetType().Name})."); }
                _queue.Requeue(next);
                _queueFileDirty = true;
                RaiseChanged();
                return;
            }
            PostLog(false, code is { } n
                ? string.Create(CultureInfo.InvariantCulture, $"Aufgaben: Lauf {task.Id}/{runId} nicht gestartet (Windows-Fehler {n}).") // de: Protokoll
                : $"Aufgaben: Lauf {task.Id}/{runId} nicht gestartet.");   // ohne Pfad // de: Protokoll
            Complete(folder, task.Id, runId, AutoTaskRunPolicy.NotStarted(next, runId, now, detail, notes,
                                                                          AutoTaskRunNote.StartFailed(code, plan.Executable)));
            AfterStart(next);
            return;
        }

        // die Regeln, mit denen dieser Lauf startete, in run.json (nur mit ≥ 1 Regel).
        var record = AutoTaskRunPolicy.Started(next, runId, now, process.Pid, process.CreatedUtcTicks, detail, notes, task.AllowedTools);
        var run = new ActiveRun(folder, task.Id, runId, record, process, AutoTaskRunPolicy.MaxMinutesOf(task), TimeSpan.Zero, now);
        _active.Add(run);
        WriteRecord(folder, task.Id, runId, record);
        var kind = next.Manual ? "von Hand" : next.CatchUp ? "Nachlauf" : "zeitlich"; // de: Protokoll
        var job = process.BreakawayDenied ? ", ohne Austritt aus dem Job" : ""; // de: Protokoll
        PostLog(false, string.Create(CultureInfo.InvariantCulture, $"Aufgaben: Lauf {task.Id}/{runId} gestartet (Prozess {process.Pid}, {kind}{job})."));
        StopIfTaskGone(run);   // nach dem Schreiben von run.json tasks.json noch einmal lesen
        AfterStart(next);
        RaiseChanged();
    }

    /// <summary>Nach Windows-Fehler 2/3 beim Start: zurückstellen, wenn Claude geprüft wird (kein Prüf-Programm, kein cmd.exe) und
    /// die Wartegrenze noch nicht erreicht ist (<see cref="ClaudeWaitTracker.ShouldRequeue"/>); ein vorhandenes Programm nie
    /// (anderer Grund, z. B. die Datei ist zwischen Fehler und Prüfung wieder da). Der Zustand wird einmal gelesen.</summary>
    private bool ShouldRequeueAfterNotFound()
    {
        var decision = _claudeWait.ShouldRequeue(ClaudeProgramFile.TaskState(_claude(), _testClaude));   // einmal gelesen
        if (decision.LogLine is { } line) PostLog(false, line);
        return decision.Wait;
    }

    /// <summary>tasks.json frisch lesen und
    /// <see cref="AutoTaskRunPolicy.CheckRunTask"/> fragen. Stop → beenden wie bei einer Anfrage „stop“ (StopRequested, Kill;
    /// lässt er sich nicht beenden, versucht WatchRuns es im nächsten Takt wieder); Keep → nie mehr prüfen; Recheck → im
    /// nächsten Takt erneut. true = der Lauf wird beendet.</summary>
    private bool StopIfTaskGone(ActiveRun run)
    {
        var file = AutoTaskStore.Read(_paths.TasksFile);   // ohne Mutex: Update ersetzt die Datei nur als Ganzes
        NoteTasksFile(file);
        var folderExists = Directory.Exists(run.Folder);
        var check = AutoTaskRunPolicy.CheckRunTask(run.TaskId, file, folderExists, recordWritten: !_pendingWrites.ContainsKey(run.Folder));
        if (check == RunTaskCheck.Recheck) return false;
        run.TaskChecked = true;
        if (check == RunTaskCheck.Keep) return false;
        PostLog(false, folderExists
            ? $"Aufgaben: Aufgabe {run.TaskId} wurde gelöscht; Lauf {run.TaskId}/{run.RunId} wird beendet." // de: Protokoll
            : $"Aufgaben: Ordner von {run.TaskId}/{run.RunId} fehlt (Aufgabe gelöscht); der Lauf wird beendet."); // de: Protokoll
        run.StopRequested = true;
        Kill(run, AutoTaskRunState.Stopped);
        return true;
    }

    /// <summary>Lauf ohne Prozess (Startfehler, Regeln): eigener Laufordner, Zustand „Fehler“ mit Text in Detail.</summary>
    private void RecordWithoutProcess(PlannedRun planned, string? detail, IReadOnlyList<AutoTaskRunNote>? notes, AutoTaskRunNote error)
    {
        var now = Now();
        string folder;
        try
        {
            folder = AutoTaskRunFolders.NewRunFolder(_paths.RunsRoot, planned.TaskId, now);
        }
        catch (Exception e) when (IsFileError(e))
        {
            PostLog(true, $"Aufgaben: Laufordner für {planned.TaskId} nicht angelegt ({e.GetType().Name}).");
            return;
        }
        var runId = Path.GetFileName(folder);
        Complete(folder, planned.TaskId, runId, AutoTaskRunPolicy.NotStarted(planned, runId, now, detail, notes, error));
    }

    /// <summary>AfterStart über AutoTaskStore.Update mit der frisch gelesenen Aufgabe (nicht bei „Jetzt starten“);
    /// gelingt es nicht, im nächsten Takt erneut.</summary>
    private void AfterStart(PlannedRun next)
    {
        if (next.Manual) return;
        if (!TryAfterStart(next, StoreWait)) _pendingAfterStart.Add(next);
    }

    private bool TryAfterStart(PlannedRun next, TimeSpan wait) =>
        UpdateTasks(tasks => tasks.Select(task =>
            string.Equals(task.Id, next.TaskId, StringComparison.Ordinal) ? AutoTaskRunPolicy.AfterStart(task, next) : task).ToList(), wait) is not null;

    private void RetryAfterStart()
    {
        for (var i = _pendingAfterStart.Count - 1; i >= 0 && !_stopping; i--)
        {
            if (TryAfterStart(_pendingAfterStart[i], StoreRetryWait))
                _pendingAfterStart.RemoveAt(i);
        }
    }

    /// <summary>AutoTaskStore.Update außerhalb des Hintergrundmodus: der Mutex der Aufgaben-Datei ist zwischen allen
    /// Cockpits geteilt.</summary>
    private AutoTaskFile? UpdateTasks(Func<IReadOnlyList<AutoTask>, IReadOnlyList<AutoTask>> change, TimeSpan wait)
    {
        using (LowPriorityThread.LeaveBackground(WarnBackground))
            return AutoTaskStore.Update(_paths.TasksFile, change, wait);
    }

    private void WarnBackground(string text)
    {
        if (_backgroundFailures.ShouldLog()) PostLog(true, "Aufgaben: " + text);
    }

    // ── Dateien ──

    /// <summary>Fix-Branch „Claude-Platzhalter“ (Kopf): false, solange fällige Läufe auf claude.exe warten (Platzhalter des
    /// npm-Pakets, fehlende Datei unter der Grenze); die Entscheidung trifft <see cref="ClaudeWaitTracker"/>, je Phase eine
    /// Protokollzeile.</summary>
    private bool ClaudeReady()
    {
        var decision = _claudeWait.Observe(ClaudeProgramFile.TaskState(_claude(), _testClaude));   // Zustand einmal gelesen
        if (decision.LogLine is { } line) PostLog(false, line);
        return !decision.Wait;
    }

    /// <summary>Unlesbare tasks.json einmal melden, und wieder, sobald sie lesbar ist.</summary>
    private void NoteTasksFile(AutoTaskFile file)
    {
        if (file.Unreadable)
        {
            if (_unreadableLogged) return;
            _unreadableLogged = true;
            var reason = file.Warnings.FirstOrDefault() ?? "Die Aufgaben-Datei ist unlesbar.";   // fester Text ohne Inhalte // de: Protokoll
            PostLog(true, $"Aufgaben: {reason} Fällige Läufe warten, bis sie wieder lesbar ist.");
        }
        else if (_unreadableLogged)
        {
            _unreadableLogged = false;
            PostLog(false, "Aufgaben: Aufgaben-Datei wieder lesbar.");
        }
    }

    /// <summary>queue.json nach einer Änderung der Schlange; scheitert es, im nächsten Takt erneut.</summary>
    private void FlushQueueFile()
    {
        if (!_queueFileDirty || !_isRunner) return;
        try
        {
            AutoTaskQueueFile.Write(_paths.QueueFile, _queue.Snapshot());
            _queueFileDirty = false;
            _queueFileFailureLogged = false;
        }
        catch (Exception e) when (IsFileError(e) || e is NotSupportedException or ArgumentException)
        {
            if (!_queueFileFailureLogged)
                PostLog(true, $"Aufgaben: Warteschlange nicht geschrieben ({e.GetType().Name}); neuer Versuch im nächsten Takt.");
            _queueFileFailureLogged = true;
        }
    }

    /// <summary>Schreibt run.json; bei einem Datei-Fehler im nächsten Takt erneut. Fehlt der Laufordner (die
    /// Aufgabe wurde samt Läufen gelöscht), entfällt das Schreiben – Write legte ihn sonst neu an.</summary>
    private void WriteRecord(string folder, string taskId, string runId, AutoTaskRunRecord record)
    {
        if (!Directory.Exists(folder))
        {
            _pendingWrites.Remove(folder);
            PostLog(true, $"Aufgaben: Ordner von {taskId}/{runId} fehlt; run.json nicht geschrieben.");
            return;
        }
        try
        {
            record.Write(folder);
            _pendingWrites.Remove(folder);
        }
        catch (Exception e) when (IsFileError(e))
        {
            if (!_pendingWrites.ContainsKey(folder))
                PostLog(true, $"Aufgaben: run.json von {taskId}/{runId} nicht geschrieben ({e.GetType().Name}); neuer Versuch im nächsten Takt.");
            _pendingWrites[folder] = record;
        }
    }

    private void RetryPendingWrites()
    {
        foreach (var (folder, record) in _pendingWrites.ToArray())
            WriteRecord(folder, record.TaskId, record.RunId, record);
    }

    private void Prune(string taskId)
    {
        try
        {
            var keep = Math.Clamp(_config().TasksKeepRuns, CockpitConfig.MinTasksKeepRuns, CockpitConfig.MaxTasksKeepRuns);
            AutoTaskRunFolders.Prune(_paths.RunsRoot, taskId, keep, IsActive);
        }
        catch (Exception e) when (IsFileError(e))
        {
            PostLog(true, $"Aufgaben: alte Läufe von {taskId} nicht aufgeräumt ({e.GetType().Name}).");
        }
    }

    /// <summary>Laufend oder mit ausstehendem run.json (Prune und Waisen lassen ihn stehen); Vergleich der vollen Pfade.</summary>
    private bool IsActive(string folder)
    {
        var full = FullPath(folder);
        return _active.Any(r => string.Equals(FullPath(r.Folder), full, StringComparison.OrdinalIgnoreCase))
            || _pendingWrites.Keys.Any(k => string.Equals(FullPath(k), full, StringComparison.OrdinalIgnoreCase));
    }

    private static string FullPath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // ── Liste der Aufgabensitzungen ──

    /// <summary>Kennung aus dem Kopf der Ausgabe (höchstens <see cref="MaxSessionTries"/> Takte), dann ein Eintrag
    /// „läuft“ mit Name und Ordner der Aufgabe aus tasks.json. Ohne Aufgabe (gelöscht, Datei unlesbar) entfällt er; das Ende
    /// trägt den Lauf dann ein, soweit Ausgabe und Liste es erlauben.</summary>
    private void ListStarted(ActiveRun run)
    {
        if (run.SessionId is not null || run.SessionTries >= MaxSessionTries) return;
        run.SessionTries++;
        if (AutoTaskOutputReader.InitSessionId(Path.Combine(run.Folder, AutoTaskRunFolders.OutputFile)) is not { } id) return;
        run.SessionId = id;
        var file = AutoTaskStore.Read(_paths.TasksFile);   // ohne Mutex: Update ersetzt die Datei nur als Ganzes
        NoteTasksFile(file);
        var task = file.Tasks.FirstOrDefault(t => string.Equals(t.Id, run.TaskId, StringComparison.Ordinal));
        if (task is null || AutoTaskSessionEntries.Started(task, run.RunId, run.Record.Started ?? run.LastSeen, id) is not { } entry)
            return;
        WriteSession(run.TaskId, run.RunId, doc => AutoTaskSessionList.Upsert(doc, entry));
    }

    /// <summary>Ende eines Laufs in der Liste: Aufgabe frisch aus tasks.json, der bekannte Eintrag aus der unter
    /// dem Mutex gelesenen Liste (<see cref="AutoTaskSessionEntries.ApplyEnded"/>), „gesehen“ aus dem Laufordner. Nennt die
    /// Ausgabe keine Kennung und steht der Lauf weder in der Liste noch aus, bleibt die Datei unberührt.</summary>
    private void ListEnded(string folder, string taskId, string runId, AutoTaskRunRecord record, AutoTaskOutcome outcome)
    {
        var file = AutoTaskStore.Read(_paths.TasksFile);
        NoteTasksFile(file);
        var task = file.Tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
        var seen = AutoTaskRunFolders.IsSeen(folder);
        if (outcome.SessionId is null && !_pendingSessions.ContainsKey((taskId, runId)))
        {
            var current = AutoTaskSessionList.Read(_paths.SessionsFile);
            if (!current.Unreadable && ReferenceEquals(AutoTaskSessionEntries.ApplyEnded(current, task, record, outcome, seen), current))
                return;
        }
        WriteSession(taskId, runId, doc => AutoTaskSessionEntries.ApplyEnded(doc, task, record, outcome, seen));
    }

    /// <summary>Eine Änderung für den Lauf schreiben, eine noch ausstehende desselben Laufs davor (früh, dann Ende); gelungen →
    /// Changed, sonst ausstehend bis zum nächsten Takt.</summary>
    private void WriteSession(string taskId, string runId, Func<AutoTaskSessionDocument, AutoTaskSessionDocument> change)
    {
        var key = (taskId, runId);
        if (_pendingSessions.Remove(key, out var earlier))
        {
            var later = change;
            change = doc => later(earlier(doc));
        }
        if (TryUpdateSessions(change, StoreWait, out var reason))
        {
            RaiseChanged();
            return;
        }
        _pendingSessions[key] = change;
        NoteSessionsFailure(reason);
    }

    /// <summary>Jeder Takt: alle ausstehenden Änderungen in einem Update (wie <c>_pendingWrites</c>).</summary>
    private void RetryPendingSessions()
    {
        if (_pendingSessions.Count == 0) return;
        if (FlushPendingSessions(out var reason)) RaiseChanged();
        else NoteSessionsFailure(reason);
    }

    /// <summary>Alle ausstehenden Änderungen in einem Update mit 250 ms Wartezeit; true = geschrieben (oder nichts offen).</summary>
    private bool FlushPendingSessions(out string reason)
    {
        reason = "";
        if (_pendingSessions.Count == 0) return true;
        var changes = _pendingSessions.Values.ToArray();   // je Lauf unabhängig, die Reihenfolge zwischen Läufen zählt nicht
        if (!TryUpdateSessions(doc => changes.Aggregate(doc, (current, change) => change(current)), StoreRetryWait, out reason))
            return false;
        _pendingSessions.Clear();
        return true;
    }

    /// <summary>Nachtrag: höchstens einmal je Lebenszeit dieses Ausführers. Trägt die Liste schon
    /// <c>backfilled</c>, ist er erledigt; sonst liest er die beendeten Läufe aller Aufgaben einmal (abbrechbar beim Schließen)
    /// und schreibt sie in einem Update samt <c>backfilled</c> = true. Scheitert das Schreiben, bleiben die gelesenen Einträge
    /// für den nächsten Versuch; ist tasks.json unlesbar, wartet er (sonst stünde <c>backfilled</c> ohne Läufe in der Datei).
    /// Nach einem Fehlschlag frühestens nach <see cref="BackfillRetryGap"/> erneut; legt ein späteres Update eine defekte
    /// Liste beiseite, setzt <see cref="TryUpdateSessions"/> ihn zurück.</summary>
    private void BackfillSessions()
    {
        if (_backfillDone || _stopping) return;
        if (_backfillFailedAt is { } failed && _time.GetElapsedTime(failed) < BackfillRetryGap) return;
        var wait = _backfillTried ? StoreRetryWait : StoreWait;
        var tasksFile = _backfillTasksFile;
        _backfillTried = true;
        _backfillTasksFile = null;
        var before = AutoTaskSessionList.Read(_paths.SessionsFile);
        if (!before.Unreadable && before.Backfilled)
        {
            _backfillDone = true;
            _backfillEntries = null;
            return;
        }
        if (_backfillEntries is null)
        {
            var file = tasksFile ?? AutoTaskStore.Read(_paths.TasksFile);
            if (file.Unreadable)
            {
                _backfillFailedAt = _time.GetTimestamp();
                return;
            }
            try
            {
                _backfillEntries = AutoTaskSessionEntries.Backfill(_paths, file.Tasks, _cancel.Token);
            }
            catch (OperationCanceledException)
            {
                return;   // das Cockpit schließt
            }
            catch (Exception e)
            {
                // Das Lesen darf Übernahme und Takt nie dauerhaft aufhalten: aufgeben bis zum nächsten Start des Cockpits.
                _backfillDone = true;
                PostLog(true, $"Aufgaben: Liste der Aufgabensitzungen nicht nachgetragen ({e.GetType().Name}).");
                return;
            }
        }
        if (_stopping) return;
        var entries = _backfillEntries;
        if (!TryUpdateSessions(doc => AutoTaskSessionList.MergeBackfill(doc, entries), wait, out var reason))
        {
            _backfillFailedAt = _time.GetTimestamp();
            NoteSessionsFailure(reason);
            return;
        }
        // Lag dabei eine defekte Liste beiseite, hat TryUpdateSessions den Nachtrag zurückgesetzt; das Update ging aber auf
        // die leere Liste mit diesen Einträgen samt backfilled – der Nachtrag ist also erledigt.
        _backfillDone = true;
        _backfillEntries = null;
        _backfillFailedAt = null;
        PostLog(false, entries.Count == 1
            ? "Aufgaben: Liste der Aufgabensitzungen nachgetragen: 1 Lauf." // de: Protokoll
            : string.Create(CultureInfo.InvariantCulture, $"Aufgaben: Liste der Aufgabensitzungen nachgetragen: {entries.Count} Läufe.")); // de: Protokoll
        RaiseChanged();
    }

    /// <summary>Abgleich: ein Eintrag „läuft“ ohne aktiven Lauf – sein
    /// Ende ging verloren (Zeitlimit des Mutex, Absturz zwischen run.json und Liste, beim Abgeben verworfen) – wird mit dem
    /// run.json seines Laufordners abgeschlossen, fehlt der Ordner als „aborted“ (<see cref="AutoTaskSessionEntries.CloseOpen"/>).
    /// Nur lesen, solange nichts zu tun ist; scheitert das Schreiben, nach <see cref="BackfillRetryGap"/> erneut. Protokoll nur
    /// die feste Zeile mit der Zahl.</summary>
    private void ReconcileSessions()
    {
        if (_reconcileDone || _stopping) return;
        if (_reconcileFailedAt is { } failed && _time.GetElapsedTime(failed) < BackfillRetryGap) return;
        var now = _time.GetUtcNow();
        bool Busy(AutoTaskSessionEntry e) =>
            _active.Any(r => string.Equals(r.TaskId, e.TaskId, StringComparison.Ordinal) && string.Equals(r.RunId, e.RunId, StringComparison.Ordinal))
            || _pendingSessions.ContainsKey((e.TaskId, e.RunId));
        try
        {
            var snapshot = AutoTaskSessionList.Read(_paths.SessionsFile);
            if (snapshot.Unreadable) { _reconcileFailedAt = _time.GetTimestamp(); return; }
            if (ReferenceEquals(AutoTaskSessionEntries.CloseOpen(snapshot, _paths, Busy, now, _cancel.Token), snapshot))
            {
                _reconcileDone = true;
                return;
            }
            var closed = 0;
            if (!TryUpdateSessions(doc =>
                {
                    var result = AutoTaskSessionEntries.CloseOpen(doc, _paths, Busy, now, _cancel.Token);
                    closed = ReferenceEquals(result, doc) ? 0 : result.Runs.Count(r => r.Ended is not null) - doc.Runs.Count(r => r.Ended is not null);
                    return result;
                }, StoreWait, out var reason))
            {
                _reconcileFailedAt = _time.GetTimestamp();
                NoteSessionsFailure(reason);
                return;
            }
            _reconcileDone = true;
            _reconcileFailedAt = null;
            if (closed > 0)
            {
                PostLog(false, closed == 1
                    ? "Aufgaben: Liste der Aufgabensitzungen abgeglichen: 1 Eintrag abgeschlossen." // de: Protokoll
                    : string.Create(CultureInfo.InvariantCulture, $"Aufgaben: Liste der Aufgabensitzungen abgeglichen: {closed} Einträge abgeschlossen.")); // de: Protokoll
                RaiseChanged();
            }
        }
        catch (OperationCanceledException)
        {
            // das Cockpit schließt
        }
        catch (Exception e)
        {
            _reconcileDone = true;   // wie beim Nachtrag: aufgeben bis zur nächsten Übernahme, der Takt bleibt unberührt
            PostLog(true, $"Aufgaben: Liste der Aufgabensitzungen nicht abgeglichen ({e.GetType().Name}).");
        }
    }

    /// <summary>AutoTaskSessionList.Update außerhalb des Hintergrundmodus.
    /// Wirft nie; <paramref name="reason"/> = Typ einer Ausnahme aus einer Änderung bzw. <see cref="SessionsUnwritten"/>. Hat
    /// sich danach die Datei <c>task-sessions.json.defekt</c> geändert, lag eine defekte Liste beiseite (dieser Aufruf oder
    /// gleichzeitig ein anderes Cockpit hat sie verschoben).</summary>
    private bool TryUpdateSessions(Func<AutoTaskSessionDocument, AutoTaskSessionDocument> change, TimeSpan wait, out string reason)
    {
        var path = _paths.SessionsFile;
        var defectBefore = DefectStamp(path);
        bool done;
        try
        {
            using (LowPriorityThread.LeaveBackground(WarnBackground))
                done = AutoTaskSessionList.Update(path, change, wait);
        }
        catch (Exception e)
        {
            reason = e.GetType().Name;   // Update selbst wirft nie; die Liste darf Complete und RunEnded nie verhindern
            return false;
        }
        if (!done)
        {
            reason = SessionsUnwritten;
            return false;
        }
        reason = "";
        if (DefectStamp(path) != defectBefore)
        {
            PostLog(true, "Aufgaben: Liste der Aufgabensitzungen war defekt und liegt beiseite.");
            // Die neue Liste beginnt leer und ohne backfilled: den Nachtrag im nächsten Takt neu lesen; sonst fehlten die aufgehobenen Läufe bis zum nächsten Start des Ausführers.
            _backfillDone = false;
            _backfillEntries = null;
            _backfillFailedAt = null;
        }
        return true;
    }

    /// <summary>Kennzeichen der beiseitegelegten Liste (fehlt → default); File.Move behält Größe und Zeiten der verschobenen
    /// Datei, ein neues Beiseitelegen ändert also mindestens eins davon.</summary>
    private static (bool Exists, long Length, DateTime Written, DateTime Created) DefectStamp(string path)
    {
        try
        {
            var info = new FileInfo(path + AutoTaskSessionList.DefectSuffix);
            return info.Exists ? (true, info.Length, info.LastWriteTimeUtc, info.CreationTimeUtc) : default;
        }
        catch (Exception e) when (IsFileError(e) || e is ArgumentException or NotSupportedException)
        {
            return default;
        }
    }

    /// <summary>„nicht geschrieben“ höchstens einmal je Minute (Uhr des TimeProvider, monoton).</summary>
    private void NoteSessionsFailure(string reason)
    {
        var now = _time.GetTimestamp();
        if (_sessionsFailureLoggedAt is { } last && _time.GetElapsedTime(last, now) < SessionsLogGap) return;
        _sessionsFailureLoggedAt = now;
        PostLog(true, $"Aufgaben: Liste der Aufgabensitzungen nicht geschrieben ({reason}), neuer Versuch im nächsten Takt.");
    }

    private static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private static long MinuteOf(DateTimeOffset time) => time.UtcTicks / TimeSpan.TicksPerMinute;

    // ── Ausgang auf normaler Priorität (Kopf von LowPriorityThread.cs) ──

    private void PostLog(bool warn, string text) => Post(() =>
    {
        if (warn) _log.Warn(text); else _log.Info(text);
    });

    private void RaiseChanged()
    {
        if (Interlocked.Exchange(ref _changedPending, 1) != 0) return;
        Post(() =>
        {
            Volatile.Write(ref _changedPending, 0);
            if (Volatile.Read(ref _disposed) == 0) Changed?.Invoke();
        });
    }

    private void RaiseRunEnded(AutoTaskRunRecord record) => Post(() =>
    {
        if (Volatile.Read(ref _disposed) == 0) RunEnded?.Invoke(record);
    });

    private void Post(Action action)
    {
        _outbox.Enqueue(action);
        if (Interlocked.CompareExchange(ref _draining, 1, 0) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(static self => self.Drain(), this, preferLocal: false);
    }

    private void Drain()
    {
        while (true)
        {
            while (_outbox.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    try
                    {
                        _log.Error($"Aufgaben: Empfänger eines Ereignisses fehlgeschlagen ({e.GetType().Name}).");
                    }
                    catch
                    {
                        // das Protokoll wirft nie; sicher ist sicher
                    }
                }
            }
            Volatile.Write(ref _draining, 0);
            if (_outbox.IsEmpty || Interlocked.CompareExchange(ref _draining, 1, 0) != 0) return;
        }
    }

    /// <summary>Ein laufender Lauf: selbst gestartet (Process) oder übernommen (Process null, Pid und Ticks aus run.json).
    /// RunTime/LastSeen: Laufzeit je Takt. TaskChecked: die Prüfung „Aufgabe beim Start gelöscht?“ ist entschieden.</summary>
    private sealed class ActiveRun(string folder, string taskId, string runId, AutoTaskRunRecord record, DetachedRun? process,
                                   int maxMinutes, TimeSpan runTime, DateTimeOffset lastSeen)
    {
        public string Folder { get; } = folder;
        public string TaskId { get; } = taskId;
        public string RunId { get; } = runId;
        public AutoTaskRunRecord Record { get; } = record;
        public DetachedRun? Process { get; } = process;
        public int MaxMinutes { get; } = maxMinutes;
        public TimeSpan RunTime { get; set; } = runTime;
        public DateTimeOffset LastSeen { get; set; } = lastSeen;
        public bool StopRequested { get; set; }
        public bool KillFailedLogged { get; set; }
        public bool TaskChecked { get; set; }
        /// <summary>Kennung aus system/init; null, solange sie nicht gelesen ist.</summary>
        public string? SessionId { get; set; }
        /// <summary>So oft wurde der Kopf der Ausgabe schon gelesen (höchstens <see cref="MaxSessionTries"/>).</summary>
        public int SessionTries { get; set; }
    }
}
