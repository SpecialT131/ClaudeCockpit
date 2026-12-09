// StatsService.cs – Dienst „Statistik“ der Zentrale: zählt Claudes Protokolle und die Kopien des Agenten-Archivs in stats.db
//                   (Thread „Statistik“, gedrosselt) und liefert Übersicht und Zählstand an das Fenster
// Stand: 2026-12-05
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Storage;

namespace ClaudeCockpit.App.Hosting;

internal sealed partial class StatsService : IDisposable
{
    private const string ThreadName = "Statistik"; // de: Protokoll
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReadingEvery = TimeSpan.FromSeconds(1);

    private readonly string _databasePath;
    private readonly string? _projectsDir;
    private readonly string? _claudeRoot;
    private readonly FileLog _log;
    private readonly Action<string> _overview;
    private readonly Action<string> _reading;
    private readonly Func<TimeSpan> _threadCpu;
    private readonly double _maxCores;
    private readonly Dispatcher _dispatcher;
    private readonly TranscriptStoreWorker<StatsStore> _worker;        // Thread, Schleife, Protokoll; mit dem Verzeichnis gemeinsam
    private readonly StoreGuard<StatsStore> _guard;                    // Store und Fehlersperre (nur Thread „Statistik“)
    private readonly SerialRelay<OverviewOut> _toOverview;             // central-stats, in Reihenfolge
    private readonly SerialRelay<ReadingOut> _toReading;               // central-stats-reading, in Reihenfolge
    private readonly ConcurrentQueue<CancellationTokenSource> _retired = new();   // UI → Thread: abgebrochene Zeiträume

    // nur UI-Thread
    private readonly FailureLogGate _uiFailures = new();
    private ArtifactsStage _stage = ArtifactsStage.Off;
    private long _visibility;                       // Kennung des Zeitraums in Live
    private CancellationTokenSource? _visibleCts;   // Token dieses Zeitraums (ein Wechsel aus Live bricht es ab)

    // zwischen den Threads (Volatile, Interlocked)
    // _stopped: geschrieben nur von Stop (UI-Thread), vor dem Interlocked.Exchange in RetireRefresh; der UI-Thread liest es direkt,
    // der Thread „Statistik“ nur im Bitte-Durchgang mit Volatile.Read nach seinem eigenen Interlocked.Exchange.
    private bool _stopped;
    private State _state = new(ArtifactsStage.Off, null, CancellationToken.None);
    private IReadOnlyList<string> _first = [];      // Projekte der Auswahl links
    private IReadOnlyList<string> _known = [];      // Projektordner der Liste (Kandidaten für „alle“)
    private int _overviewWanted;                    // 1 = eine neue Übersicht (Interlocked)

    // nur Thread „Statistik“
    private readonly ArtifactCatalogSchedule _schedule = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly StatsSweepPass _pass = new();
    private readonly UpdateThrottle _readingThrottle = new UpdateThrottle(ReadingEvery);                     // höchstens je Sekunde
    private readonly UpdateThrottle _overviewThrottle = new UpdateThrottle(CentralStats.OverviewEvery);     // im Lauf höchstens alle 5 s
    private CatalogThrottle? _throttle;             // die eine Drossel dieses Threads, über alle Läufe
    private IReadOnlyList<CatalogModel> _catalog = [];
    private bool _catalogLoaded;                    // in diesem Prozess einmal geladen (die Gegenprobe der Hinweise lädt ihn nicht je Lauf)
    private string? _catalogFailure;                // Typ des letzten Lesefehlers des Modellkatalogs (Zeile nur bei neuem)
    private StatsOverview? _lastOverview;           // zuletzt gelesene Übersicht (für failed = true)
    private (bool FirstPass, bool Rebuilt)? _shownFlags;   // firstPass und rebuilt der zuletzt gelungenen Übersicht
    private CentralReading? _lastShown;             // zuletzt gezeigter Zählstand des Durchgangs (für „pausiert“)
    private ReadingOut _readingReported = new(null, false);
    private bool _firstPass;
    private bool _rebuilt;

    // nur Verbraucher des SerialRelay der Übersicht (einer zur Zeit, nacheinander)
    private string? _overviewJson;                  // zuletzt an den UI-Thread gegebene Zeile central-stats
    private int _overviewLogged = -1;               // Zahl der Zeilen der letzten Zeile „Übersicht …“

    /// <summary>Stand des UI-Threads: Stufe, Kennung des Zeitraums in Live (null außerhalb) und sein Token.</summary>
    private sealed record State(ArtifactsStage Stage, long? Visibility, CancellationToken Visible);

    /// <summary>Eine Übersicht an das Fenster; <paramref name="Logged"/> = außerhalb eines Laufs (Zeile „Übersicht …“).</summary>
    private sealed record OverviewOut(StatsOverview? Overview, StatsView View, bool Logged);

    /// <summary>Ein Zählstand an das Fenster (null = zählt nicht).</summary>
    private sealed record ReadingOut(CentralReading? Reading, bool FirstPass);

    /// <param name="databasePath">stats.db (StatsPaths.Default bzw. ForTesting der Prüf-Option --cockpit-stats-data).</param>
    /// <param name="projectsDir">Claudes Ordner <c>projects</c> (ClaudeHome.ProjectsDir); null = nur das Archiv.</param>
    /// <param name="claudeRoot">Claudes Wurzel für den Modellkatalog; null = ohne Katalog.</param>
    /// <param name="archiveDefault">Standardort des Archivs aus <c>StartupState.ArchiveDefaultFolder</c>.</param>
    /// <param name="overview">UI-Thread: die fertige Zeile central-stats, nur bei Änderung.</param>
    /// <param name="reading">UI-Thread: die fertige Zeile central-stats-reading, nur bei Änderung.</param>
    /// <param name="hints">UI-Thread: die fertige Zeile central-stats-hints, nur bei Änderung, nach einem Eintritt und nach einer
    /// Handlung (StatsService.Hints.cs).</param>
    /// <param name="threadCpu">CPU-Zeit des aufrufenden Threads (die Drossel fragt sie auf dem Thread „Statistik“).</param>
    /// <param name="maxCores">Kerne im Mittel der Drossel (CatalogThrottle.DefaultMaxCores = 0,5).</param>
    public StatsService(string databasePath, string? projectsDir, string? claudeRoot, Func<CockpitConfig> config, string archiveDefault,
        FileLog log, Action<string> overview, Action<string> reading, Action<string> hints, Func<TimeSpan> threadCpu, double maxCores)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        if (!double.IsFinite(maxCores) || maxCores <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCores), maxCores, "Kerne im Mittel müssen größer 0 und endlich sein.");
        _databasePath = databasePath;
        _projectsDir = projectsDir;
        _claudeRoot = claudeRoot;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _overview = overview ?? throw new ArgumentNullException(nameof(overview));
        _reading = reading ?? throw new ArgumentNullException(nameof(reading));
        _hints = hints ?? throw new ArgumentNullException(nameof(hints));
        _hintsSeenPath = StatsPaths.SeenPath(databasePath);
        _standPath = StatsPaths.StandPath(databasePath);
        _requestsFolder = StatsPaths.RequestsFolder(databasePath);
        _threadCpu = threadCpu ?? throw new ArgumentNullException(nameof(threadCpu));
        _maxCores = maxCores;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _worker = new TranscriptStoreWorker<StatsStore>(ThreadName, Step, OpenNewStore, _schedule, () => _clock.Elapsed, config, archiveDefault,
                                                        log, StatsLog.Error, threadWarning: StatsLog.Thread);
        _guard = _worker.Guard;
        _toOverview = new SerialRelay<OverviewOut>(SerializeOverview);
        _toReading = new SerialRelay<ReadingOut>(SerializeReading);
        _toHints = new SerialRelay<HintsWork>(HandleHints);
        _hintDisk = new StatsHintDisk(PauseHints);
    }

    // ── UI-Thread ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>UI-Thread: Stufe aus CentralStats.StageFor (Kopf). Live vergibt einen neuen Zeitraum und startet beim ersten Mal
    /// den Thread, Watch nur mit offenem Wunsch; ein Wechsel aus Live bricht einen laufenden Durchgang ab. Wirft nie.</summary>
    public void SetStage(ArtifactsStage stage)
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (_stopped || stage == _stage) return;
            var wasLive = _stage == ArtifactsStage.Live;
            _stage = stage;
            CancellationTokenSource? retired = null;
            if (stage == ArtifactsStage.Live)
            {
                _visibility++;
                _visibleCts = new CancellationTokenSource();
            }
            else if (wasLive)
            {
                retired = _visibleCts;
                _visibleCts = null;
                retired?.Cancel();   // ohne Rückrufe: der Durchgang fragt das Token nur ab
            }
            Volatile.Write(ref _state, new State(stage, stage == ArtifactsStage.Live ? _visibility : null,
                                                 _visibleCts?.Token ?? CancellationToken.None));
            if (retired is not null) _retired.Enqueue(retired);   // erst nach dem neuen Stand; der Thread gibt es vor dem nächsten Schritt frei
            if (stage == ArtifactsStage.Live) RetireRefresh();    // in Live zählt der reguläre Durchgang; ein Bitte-Durchgang endet
            // Live startet den Thread (Zählen), Watch nur mit offenem Wunsch nach einer Übersicht (etwa minimiert
            // gestartet, dann wiederhergestellt), Off nie.
            if (stage == ArtifactsStage.Live || (stage == ArtifactsStage.Watch && Volatile.Read(ref _overviewWanted) == 1)) _worker.Start();
            if (_worker.Started) _worker.Wake();
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread: Projekte der Auswahl links; nur abgelegt, der Durchgang fragt die
    /// Folge vor jedem Projekt neu. Wirft nie.</summary>
    public void SetFirst(IReadOnlyList<string> projectDirs)
    {
        try
        {
            _dispatcher.VerifyAccess();
            ArgumentNullException.ThrowIfNull(projectDirs);
            Volatile.Write(ref _first, projectDirs.ToArray());
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread: Projektordner, die die Liste der Zentrale kennt (Kandidaten für „alle“, auch Projekte nur in gepackten
    /// Zeiträumen; wie im Bereich „Artefakte“); nur abgelegt, der nächste Durchgang nimmt sie. Wirft nie.</summary>
    public void SetKnown(IReadOnlyList<string> projectDirs)
    {
        try
        {
            _dispatcher.VerifyAccess();
            ArgumentNullException.ThrowIfNull(projectDirs);
            Volatile.Write(ref _known, projectDirs.ToArray());
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread: eine neue Übersicht wünschen. In Watch und Live startet bzw.
    /// weckt sie den Thread; minimiert (Off) bleibt
    /// der Wunsch stehen, bis SetStage die Stufe wechselt. Wirft nie.</summary>
    public void RequestOverview()
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (_stopped) return;
            Interlocked.Exchange(ref _overviewWanted, 1);
            if (_stage == ArtifactsStage.Off) return;
            _worker.Start();
            _worker.Wake();
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread: abbrechen, höchstens 2 s auf den Thread warten und danach die Token freigeben (Closed, vor den übrigen
    /// Diensten). Mehrfach aufrufbar.</summary>
    public void Stop()
    {
        _dispatcher.VerifyAccess();
        if (_stopped) return;
        _stopped = true;
        _toHints.Post(HintsFlush.Instance);   // hinter die schon angenommenen Handlungen; FinishHints wartet darauf
        StopRequests();                       // keine Bitten mehr annehmen
        try
        {
            _worker.Cancel();
            _visibleCts?.Cancel();
            RetireRefresh();                  // ein laufender Bitte-Durchgang endet; sein Token gibt ReleaseRetired unten frei
            _worker.Wake();
        }
        catch (ObjectDisposedException)
        {
        }
        if (!_worker.Join(StopWait))
        {
            WarnNow(StatsLog.NotEnded);
            return;   // der Thread kann ein Token noch halten: es endet mit dem Prozess
        }
        ReleaseRetired();
        _visibleCts?.Dispose();
        _visibleCts = null;
    }

    /// <summary>UI-Thread: wie <see cref="Stop"/>.</summary>
    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        Stop();
    }

    // ── Thread „Statistik“ ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Ein Schritt (Kopf, „Thread“; die Schleife um ihn, die Sperre nach Programmfehlern und das Schließen am Ende stehen
    /// in TranscriptStoreWorker); liefert, wie lange der Thread höchstens schläft (null = bis zum nächsten Auftrag).</summary>
    private TimeSpan? Step(CancellationToken stop)
    {
        ReleaseRetired();   // der vorige Schritt ist fertig; diese Token kamen nach ihrem neuen Stand, kein Schritt liest sie mehr
        var state = Volatile.Read(ref _state);
        TakeRequests();
        var refreshWait = StepRefresh(state.Stage, stop);   // gemerkte Bitte in Off und Watch, vor der Off-Rückkehr
        state = Volatile.Read(ref _state);   // ein Bitte-Durchgang dauert – danach gilt die Stufe von jetzt (minimiert nie an die Seite)
        if (stop.IsCancellationRequested) return null;
        if (state.Stage == ArtifactsStage.Off && refreshWait is { } due) return due;   // minimiert: nur die Wartezeit der Bitte
        if (state.Stage == ArtifactsStage.Off) return null;
        if (_schedule.StoreWait(_clock.Elapsed) is { } blocked)   // nach Fehlern ruhen Store und Datei
        {
            if (state.Stage == ArtifactsStage.Live && HintsWanted) FailHints();   // Eintritt während der Sperre: nicht „wird geprüft …“
            return blocked;
        }
        _guard.StartStep();
        var ok = true;
        if (state.Stage == ArtifactsStage.Live && _refreshCounted)   // neue Antworten eines Bitte-Durchgangs, sobald die Seite den Bereich zeigt
        {
            _refreshCounted = false;
            Interlocked.Exchange(ref _overviewWanted, 1);
        }
        if (Interlocked.Exchange(ref _overviewWanted, 0) == 1) ok = TryOverview(logged: true);
        // Statistik-Hinweise: seit dem Eintritt noch keine Gegenprobe → vor dem Durchgang, nur in Live
        if (state.Stage == ArtifactsStage.Live && HintsWanted)
        {
            if (ok) ok = CheckHints(state.Visible);
            else FailHints();
        }
        var finished = false;
        if (ok && !state.Visible.IsCancellationRequested
            && state.Stage == ArtifactsStage.Live && state.Visibility is { } visibility && _schedule.IsDue(visibility, _clock.Elapsed))
            ok = Sweep(visibility, state.Visible, stop, out finished);
        if (stop.IsCancellationRequested) return null;
        // nach dem eigenen Commit eines Laufs gleich die Übersicht; minimiert bleibt der Wunsch stehen
        if (ok && Volatile.Read(ref _state).Stage != ArtifactsStage.Off && Interlocked.Exchange(ref _overviewWanted, 0) == 1)
            ok = TryOverview(logged: true);
        if (stop.IsCancellationRequested) return null;
        if (ok && finished) ok = CheckHints(state.Visible);   // nach jedem fertigen Durchgang
        if (stop.IsCancellationRequested) return null;
        if (!ok) return _guard.Failed(_clock.Elapsed);
        _guard.StepSucceeded();
        var next = Volatile.Read(ref _state);
        return next.Stage == ArtifactsStage.Live ? _schedule.Wait(next.Visibility, _clock.Elapsed) : refreshWait;   // Watch: null ohne Bitte
    }

    /// <summary>Abgebrochene Token der Zeiträume in Live freigeben: auf dem Thread vor jedem Schritt, beim Beenden nach seinem
    /// Ende.</summary>
    private void ReleaseRetired()
    {
        while (_retired.TryDequeue(out var cts)) cts.Dispose();
    }

    /// <summary>Übersicht lesen (Kopf, „Übersicht“): eine Grenze für Store und Nachricht; fehlt die Datei, eine leere Übersicht, ohne
    /// sie anzulegen und ohne den Modellkatalog. false nach jedem Fehler.</summary>
    private bool TryOverview(bool logged)
    {
        var recentFrom = CentralStats.RecentFrom(DateTimeOffset.Now, TimeZoneInfo.Local);
        try
        {
            StatsOverview overview;
            if (_guard.Current is null && !File.Exists(_databasePath))
            {
                _firstPass = true;   // noch nichts gezählt; die Datei legt erst der Durchgang an
                overview = new StatsOverview(recentFrom, [], [], [], [], []);
                logged = false;      // leer ohne Datei: keine Zeile „Übersicht …“ (sonst bei jedem Start der Zentrale)
            }
            else
            {
                if (!_guard.Scanning) LoadCatalog();
                overview = OpenStore().Overview(recentFrom);
            }
            var view = View(failed: false, recentFrom);
            _lastOverview = overview;
            _shownFlags = (view.FirstPass, view.Rebuilt);
            _refreshCounted = false;   // die Zahlen eines Bitte-Durchgangs stehen darin
            _toOverview.Post(new OverviewOut(overview, view, logged));
            return true;
        }
        catch (Exception ex)   // jede Ausnahme – die Seite zeigt „ließ sich gerade nicht lesen“
        {
            Interlocked.Exchange(ref _overviewWanted, 1);   // nach der Sperre noch einmal
            _toOverview.Post(new OverviewOut(_lastOverview, FailedView(_lastOverview?.RecentFrom ?? recentFrom), Logged: false));
            if (StoreGuard.IsFailure(ex)) _guard.StoreFailed(ex, log: true);
            else _guard.Fail(ex);
            return false;
        }
    }

    /// <summary>Zustand und Beigaben der Nachricht (StatsView): Lage der Ablageorte und Modellkatalog auf diesem Thread.</summary>
    private StatsView View(bool failed, DateOnly recentFrom) =>
        new(failed, _rebuilt, _firstPass, StatsArchive.Readable(_worker.ArchiveFolders()), recentFrom, _catalog);

    /// <summary>Die Sicht des Fehlerwegs: wirft auch die Lage der Ablageorte, geht <c>failed</c> trotzdem an die Seite,
    /// dann mit <c>archive</c> = false.</summary>
    private StatsView FailedView(DateOnly recentFrom)
    {
        try
        {
            return View(failed: true, recentFrom);
        }
        catch (Exception)
        {
            return new(true, _rebuilt, _firstPass, false, recentFrom, _catalog);
        }
    }

    /// <summary>Claudes Modellkatalog neu; ein neuer Fehlertyp schreibt eine Zeile.</summary>
    private void LoadCatalog()
    {
        _catalogLoaded = true;
        if (_claudeRoot is null)
        {
            _catalog = [];
            return;
        }
        _catalog = ClaudeModelCatalog.Load(_claudeRoot, out var failure);
        if (string.Equals(failure, _catalogFailure, StringComparison.Ordinal)) return;
        _catalogFailure = failure;
        if (failure is not null) PostLog(true, StatsLog.CatalogUnreadable(failure));
    }

    /// <summary>Die eine Drossel dieses Threads: Durchgang und Gegenprobe der Hinweise
    /// teilen sie.</summary>
    private CatalogThrottle Throttle() => _throttle ??= new CatalogThrottle(_maxCores, _threadCpu, () => _clock.Elapsed);

    /// <summary>Ein Lauf über alle Projekte (Kopf, „Durchgang“): gedrosselt, abbrechbar, mit Zählstand, Übersicht im Lauf, Rest und
    /// Protokoll. false nach einem Fehler; <paramref name="finished"/> = ohne Abbruch und ohne Fehler zu Ende.</summary>
    private bool Sweep(long visibility, CancellationToken visible, CancellationToken stop, out bool finished)
    {
        finished = false;
        StatsStore store;
        try
        {
            store = OpenStore();   // vor dem Plan: eine neu angelegte Datei vergisst den Rest des Durchgangs
        }
        catch (Exception ex) when (StoreGuard.IsFailure(ex))
        {
            _guard.StoreFailed(ex, log: true);
            return false;
        }

        var startedAt = _pass.StartRun(DateTimeOffset.UtcNow);   // Beginn des Durchgangs für den Stand; fortgesetzt der seines ersten Laufs
        _schedule.Started(visibility, _clock.Elapsed);
        _readingThrottle.Reset();
        _overviewThrottle.MarkSent(_clock.Elapsed);   // im Lauf die erste Übersicht frühestens nach 5 s (die letzte kam eben)
        LoadCatalog();
        var watch = Stopwatch.StartNew();
        var runDone = new List<string>();
        var resumed = _pass.HasRest;
        var doneBefore = _pass.DoneBefore;
        var total = 0;
        var started = false;
        var overviewDue = false;
        var overviewFailed = false;
        var lastNewRefs = 0;
        (int Done, int Percent)? sentKey = null;
        CatalogSweepSummary? summary = null;
        Exception? error = null;
        void Begin()
        {
            if (started) return;
            started = true;
            if (resumed) PostLog(false, StatsLog.Resumed(doneBefore, total));
            else PostLog(false, StatsLog.Started(total));
        }

        _guard.Scanning = true;
        try
        {
            var folders = _worker.ArchiveFolders();
            var all = Candidates(folders);
            IReadOnlyList<string> Order() => _pass.Order(Volatile.Read(ref _first), all);
            total = doneBefore + Order().Count;
            if (_schedule.FirstRun || resumed) Begin();   // der erste Lauf sofort, ein fortgesetzter auch
            Throttle();   // einmal auf diesem Thread
            summary = StatsSweep.Run(store, _projectsDir, Order, folders, raw =>
            {
                var p = _pass.Map(raw);
                if (p.NewRefs > 0) Begin();
                if (p.NewRefs > lastNewRefs)
                {
                    lastNewRefs = p.NewRefs;
                    overviewDue = true;   // eigener Commit mit neuen Antworten
                }
                if (Interlocked.Exchange(ref _overviewWanted, 0) == 1) overviewDue = true;   // Handschlag, Eintritt in den Bereich
                var now = _clock.Elapsed;
                if (overviewDue && !overviewFailed && !visible.IsCancellationRequested && _overviewThrottle.IsDue(now))
                {
                    overviewDue = false;
                    _overviewThrottle.MarkSent(now);
                    if (!TryOverview(logged: false)) overviewFailed = true;
                }
                if (!_schedule.ShowsReading(now)) return;   // ein weiterer Lauf im selben Zeitraum erst nach 500 ms
                var key = (p.Done, p.Percent);
                if (key == sentKey || !_readingThrottle.IsDue(now)) return;
                _lastShown = new CentralReading(p.Done, p.Total, p.Percent);
                ReportReading(_lastShown);
                sentKey = key;
                _readingThrottle.MarkSent(now);
            }, _throttle, _worker.Pause, visible, runDone.Add);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            _guard.Scanning = false;
            _schedule.Finished(_clock.Elapsed);
            _hintDirty.Ran(summary?.Bytes);   // auch abgebrochen (committete Stücke) und nach einem Fehler (null)
        }

        finished = error is null && summary is { Cancelled: false };
        var lastPercent = _lastShown?.Percent ?? _pass.LastPercent;
        if (error is not null)
        {
            if (_guard.ShouldLog() || started)
            {
                Begin();
                PostLog(true, StatsLog.Error(error.GetType().Name));
            }
            if (StoreGuard.IsFailure(error)) _guard.StoreFailed(error, log: false);
            _pass.Interrupted(runDone, lastPercent);
        }
        else if (summary is { } done)
        {
            if (resumed || _schedule.LogsRun(new CatalogScanSummary(done.Files, done.NewRefs, done.Bytes, done.Cancelled), failed: false))
            {
                Begin();
                if (done.Cancelled) PostLog(false, StatsLog.Cancelled);
                else PostLog(false, StatsLog.Finished(done.NewRefs, done.Files, doneBefore + done.Projects, watch.ElapsedMilliseconds,
                                                      (long)done.Paused.TotalMilliseconds));
            }
            if (done.Cancelled) _pass.Interrupted(runDone, lastPercent);
            else
            {
                CompletePass();
                StandAfterPass(startedAt, onRequest: false);   // Stand schreiben; gemerkte Bitte erledigt, wenn er nicht vor ihr begann
            }
        }
        _guard.CloseAfterScan();
        // danach sofort eine Übersicht – aber nur mit neuen Antworten, einem offenen Wunsch oder anderem firstPass bzw.
        // rebuilt als die zuletzt gezeigte; ein 60-s-Lauf ohne Neues liest und serialisiert keine. Step liest sie gleich.
        if (overviewDue || summary is { NewRefs: > 0 } || (_firstPass, _rebuilt) != _shownFlags)
            Interlocked.Exchange(ref _overviewWanted, 1);
        if (stop.IsCancellationRequested) return error is null && !overviewFailed;
        // Zählstand am Ende: abgebrochen → der letzte Stand des Durchgangs ruht „pausiert“; fertig oder gescheitert → keiner.
        ReportReading(error is null && summary is { Cancelled: true } && _lastShown is { } last ? last with { Paused = true } : null);
        return error is null && !overviewFailed;
    }

    /// <summary>Kandidaten eines Durchgangs: Claudes Projekte, die Ablageorte und die Bekannten der
    /// Liste, die jüngsten zuerst (ArtifactCatalogSweep).</summary>
    private IReadOnlyList<string> Candidates(IReadOnlyList<string> folders) =>
        ArtifactCatalogSweep.Order(ArtifactCatalogSweep.Candidates(_projectsDir, folders, Volatile.Read(ref _known)));

    /// <summary>Der Durchgang ist fertig: Rest und Zählstand vergessen, der erste Durchgang ist durch (firstPass, rebuilt).</summary>
    private void CompletePass()
    {
        _pass.Reset();
        _lastShown = null;
        _firstPass = false;
        _rebuilt = false;
        _passFinished = true;   // ab jetzt auch die Hinweise mit Ständen
    }

    /// <summary>Zählstand an das Fenster (nur bei Änderung; über den eigenen SerialRelay, in Reihenfolge).</summary>
    private void ReportReading(CentralReading? reading)
    {
        var item = new ReadingOut(reading, _firstPass);
        if (item == _readingReported) return;
        _readingReported = item;
        _toReading.Post(item);
    }

    /// <summary>Store öffnen, wenn er noch fehlt (StoreGuard; Kopf, „Öffnen“).</summary>
    private StatsStore OpenStore() => _guard.Open();

    /// <summary>Fabrik des Stores für StoreGuard: legt die Datei an, eine andere Fassung oder eine
    /// beschädigte neu, mit Zeile.</summary>
    private StatsStore OpenNewStore()
    {
        var store = StatsStore.Open(_databasePath, out var opened, out var reason);
        switch (opened)
        {
            case StatsOpened.Created:
                _firstPass = true;
                break;
            case StatsOpened.Rebuilt:
                _firstPass = true;
                _rebuilt = true;
                PostLog(false, StatsLog.Rebuilt(reason, StatsStore.SchemaVersion));
                break;
            case StatsOpened.SetAside:
                _firstPass = true;
                PostLog(true, StatsLog.SetAside(reason));
                break;
        }
        if (opened != StatsOpened.Existing)
        {
            _pass.Reset();   // eine neue Datei: was frühere Läufe zählten, steht nicht mehr darin
            _lastShown = null;
            WriteStand(null, null, complete: false);   // Created, Rebuilt, SetAside – sofort nicht vollständig, ohne Zeiten
        }
        return store;
    }

    // ── Ausgang auf normaler Priorität (Verbraucher der SerialRelay, dann UI-Thread) ─────────────────────────

    /// <summary>Thread-Pool (SerialRelay der Übersicht): serialisieren und mit der zuletzt gesendeten Zeile vergleichen – nur eine
    /// geänderte geht an den Dispatcher (die große Zeichenkette entsteht nie auf dem UI-Thread). Wirft nie.</summary>
    private void SerializeOverview(OverviewOut item)
    {
        try
        {
            var json = HostMessages.CentralStats(item.Overview, item.View);
            if (string.Equals(json, _overviewJson, StringComparison.Ordinal)) return;
            _overviewJson = json;
            if (item.Logged && item.Overview is { } o && !item.View.Failed)
            {
                var rows = o.Usage.Count + o.Context.Count + o.Tools.Count + o.Runs.Count;
                if (rows != _overviewLogged)
                {
                    _overviewLogged = rows;
                    PostLog(false, StatsLog.Overview(rows, StatsLog.Kilobytes(json)));
                }
            }
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ShowOverview(json)));
        }
        catch (Exception ex)
        {
            PostLog(true, StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread: die fertige Zeile an den Rückruf overview. Wirft nie.</summary>
    private void ShowOverview(string json)
    {
        try
        {
            if (_stopped) return;
            _overview(json);
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>Thread-Pool (SerialRelay des Zählstands): serialisieren und beim Dispatcher einreihen. Wirft nie.</summary>
    private void SerializeReading(ReadingOut item)
    {
        try
        {
            var json = HostMessages.CentralStatsReading(item.Reading, item.FirstPass);
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ShowReading(json)));
        }
        catch (Exception ex)
        {
            PostLog(true, StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread: die fertige Zeile an den Rückruf reading. Wirft nie.</summary>
    private void ShowReading(string json)
    {
        try
        {
            if (_stopped) return;
            _reading(json);
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread: Warnung sofort (feste Zeile aus StatsLog).</summary>
    private void WarnNow(string line) => _log.Warn(line);

    /// <summary>Ins Protokoll über den einen Verbraucher auf dem Thread-Pool (TranscriptStoreWorker; normale Priorität, in der
    /// Reihenfolge des Entstehens).</summary>
    private void PostLog(bool warn, string text) => _worker.PostLog(warn, text);
}
