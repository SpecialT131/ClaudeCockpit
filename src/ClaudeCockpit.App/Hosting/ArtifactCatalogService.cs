// ArtifactCatalogService.cs – Artefakt-Verzeichnis (catalog.db) im Hintergrund: Live-Bezüge schreiben, „Ganzes Projekt“ aus
//                             der Datei an die Seite, Claudes Protokolle des Projekts nur bei sichtbarer Gruppe nachführen
// Stand: 2026-12-15
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Storage;

namespace ClaudeCockpit.App.Hosting;

internal sealed partial class ArtifactCatalogService : IDisposable
{
    private const string ThreadName = "Artefakt-Verzeichnis";
    private const int MaxHeldRefs = 5_000;   // wie AgentTracker.MaxCatalogRefs
    private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RequeryEvery = TimeSpan.FromSeconds(2);
    private static readonly IReadOnlyDictionary<string, ArtifactLookup> NoLookup = new Dictionary<string, ArtifactLookup>();

    private readonly IArtifactCatalogSource _source;
    private readonly string _databasePath;
    private readonly string? _projectsDir;
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly Action<string>? _send;                                  // null = keine Seite (Zentrale)
    private readonly Action<CatalogReadingReport>? _reading;                // Lesestand (Zentrale), UI-Thread
    private readonly Action<IReadOnlyList<ArtifactCatalogSession>>? _sessions;   // Tabelle sessions (Zentrale), UI-Thread
    private readonly Action<string>? _overview;                             // central-artifacts, UI-Thread
    private readonly Func<TimeSpan>? _threadCpu;                            // CPU-Zeit des Threads
    private readonly double _maxCores;
    private readonly int _sessionsMax;
    private readonly string _prefix;                                        // Vorsatz der Protokollzeilen („Zentrale: “)
    private readonly TranscriptStoreWorker<ArtifactCatalogStore> _worker;   // Thread, Schleife, Protokoll in Reihenfolge; mit der Statistik gemeinsam
    private readonly StoreGuard<ArtifactCatalogStore> _guard;               // Store und Fehlersperre, nur Thread „Artefakt-Verzeichnis“
    private readonly ConcurrentQueue<LiveBatch> _live = new();
    private readonly SerialRelay<Outgoing> _toPage;                          // Nachrichten an die Seite, in Reihenfolge
    private readonly SerialRelay<IReadOnlyList<ArtifactCatalogSession>> _toSessions;   // Sitzungen an die Zentrale
    private readonly SerialRelay<OverviewOut> _toOverview;                  // Übersicht an die Zentrale
    private readonly SerialRelay<CatalogReadingReport> _toReading;          // Lesestand an die Zentrale

    // nur UI-Thread
    private readonly FailureLogGate _tickFailures = new();
    private readonly ArtifactsProjectFeed _feed = new();
    private readonly ArtifactsProjectVisibility _visibilityRule = new();   // Seite und Fensterzustand
    private readonly ArtifactCatalogIntake _intake = new();                // Projekt und gehaltene Bezüge
    private bool _visible;
    private long _visibility;
    private CancellationTokenSource? _visibleCts;
    private bool _disposed;

    // zwischen den Threads (Volatile)
    private State _state = new(null, null, CancellationToken.None, null, ArtifactsStage.Off);
    private IReadOnlyDictionary<string, ArtifactLookup> _lookup = NoLookup;
    private int _sessionsWanted;                    // 1 = die Tabelle sessions neu an die Zentrale (Interlocked)

    // nur Thread „Artefakt-Verzeichnis“
    private readonly ArtifactCatalogSchedule _schedule = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<LiveBatch> _pending = [];
    private string? _current;                       // Projekt des Stands, den der Thread führt
    private IReadOnlyList<CatalogArtifact> _entries = [];
    private bool _needQuery;
    private long _seq;

    /// <summary>Stand des UI-Threads: Projekt, Kennung des Zeitraums der Sichtbarkeit (null = nicht sichtbar) und sein Token; in der
    /// Zentrale dazu Umfang und Stufe der Übersicht.</summary>
    private sealed record State(string? Project, long? Visibility, CancellationToken Visible, CatalogScope? Scope, ArtifactsStage OverviewStage);

    /// <summary>Live-Bezüge eines Projekts für einen Commit.</summary>
    private sealed record LiveBatch(string Project, IReadOnlyList<ArtifactRef> Refs);

    /// <summary>Eine Nachricht an die Seite: <paramref name="Entries"/> null = nur der Lesestand.</summary>
    private sealed record Outgoing(long Seq, IReadOnlyList<CatalogArtifact>? Entries, bool Reading, int? Progress);

    /// <param name="source">Projekt und Live-Bezüge.</param>
    /// <param name="databasePath">catalog.db (ArtifactCatalogPaths.Default bzw. ForTesting der Prüf-Option).</param>
    /// <param name="projectsDir">Claudes Ordner <c>projects</c> (ClaudeHome.ProjectsDir); null = nur das Archiv.</param>
    /// <param name="archiveDefault">Standardort des Archivs aus <c>StartupState.ArchiveDefaultFolder</c>.</param>
    /// <param name="send">UI-Thread: artifacts-project an die Hauptseite (nur, wenn sie geladen ist); null = keine Seite
    /// (Zentrale: dann wird nichts serialisiert).</param>
    /// <param name="reading">UI-Thread, Zentrale: der Lesestand des Durchgangs (Kopf, „Zentrale“, Lesestand).</param>
    /// <param name="sessions">UI-Thread, Zentrale: die Tabelle sessions (alle Projekte, höchstens <paramref name="sessionsMax"/>)
    /// nach <see cref="RequestSessions"/> und nach jedem Lauf, der etwas las.</param>
    /// <param name="logPrefix">Vorsatz jeder Protokollzeile („Zentrale: “; im Cockpit leer).</param>
    /// <param name="overview">UI-Thread, Zentrale: die fertige Zeile central-artifacts, nur bei Änderung; gesetzt = Modus der
    /// Zentrale (Kopf). null = Cockpit, alles wie vorher.</param>
    /// <param name="threadCpu">CPU-Zeit des lesenden Threads (ThreadCpuClock.Current); gesetzt = jeder Lauf gedrosselt, null = ungedrosselt (Cockpit).</param>
    /// <param name="maxCores">Kerne im Mittel der Drossel (Standard CatalogThrottle.DefaultMaxCores = 0,5).</param>
    public ArtifactCatalogService(IArtifactCatalogSource source, string databasePath, string? projectsDir, Func<CockpitConfig> config,
        string archiveDefault, Dispatcher dispatcher, FileLog log, Action<string>? send, Action<CatalogReadingReport>? reading = null,
        Action<IReadOnlyList<ArtifactCatalogSession>>? sessions = null, int sessionsMax = 1000, string logPrefix = "",
        Action<string>? overview = null, Func<TimeSpan>? threadCpu = null, double? maxCores = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        if (maxCores is { } cores && (!double.IsFinite(cores) || cores <= 0))
            throw new ArgumentOutOfRangeException(nameof(maxCores), cores, "Kerne im Mittel müssen größer 0 und endlich sein.");
        _databasePath = databasePath;
        _projectsDir = projectsDir;
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _send = send;
        _reading = reading;
        _sessions = sessions;
        _sessionsMax = sessionsMax;
        _prefix = logPrefix ?? "";
        _overview = overview;
        _threadCpu = threadCpu;
        _maxCores = maxCores ?? CatalogThrottle.DefaultMaxCores;
        _worker = new TranscriptStoreWorker<ArtifactCatalogStore>(ThreadName, Step, OpenNewStore, _schedule, () => _clock.Elapsed, config,
                                                                  archiveDefault, log, type => $"Artefakt-Verzeichnis: Fehler ({type}).",   // de: Protokoll
                                                                  _prefix);
        _guard = _worker.Guard;
        _toPage = new SerialRelay<Outgoing>(Serialize);
        _toSessions = new SerialRelay<IReadOnlyList<ArtifactCatalogSession>>(PostSessions);
        _toOverview = new SerialRelay<OverviewOut>(SerializeOverview);
        _toReading = new SerialRelay<CatalogReadingReport>(PostReading);
    }

    /// <summary>Was eine neu geladene Hauptseite im Handschlag bekommt (UI-Thread; ArtifactsProjectFeed.Handshake): die letzte
    /// Nachricht mit Einträgen, danach ein neuerer Lesestand; leer, solange keine Liste kam.</summary>
    public IReadOnlyList<string> CurrentMessages => _feed.Handshake();

    /// <summary>Takt (UI-Thread): Live-Bezüge und Projekt aus der Quelle (ArtifactCatalogIntake, Core; Regeln dort), in der
    /// Zentrale dazu der Umfang (Kopf, „Zentrale“), Thread wecken. Wirft nie.</summary>
    public void Tick()
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (_disposed || _worker.IsStopping) return;
            var taken = _intake.Take(_source);
            foreach (var (batchProject, batchRefs) in taken.Batches) _live.Enqueue(new LiveBatch(batchProject, batchRefs));
            var scopeChanged = Central && TakeScope();
            if (taken.ProjectChanged) PublishState();
            if (taken.Batches.Count > 0 || taken.ProjectChanged || scopeChanged) Wake();
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Meldung der Seite: „Ganzes Projekt“ aufgeklappt und zu sehen bzw. nicht mehr (UI-Thread; Kopf). Wirft nie.</summary>
    public void SetVisible(bool visible) => ApplyVisibility(() => _visibilityRule.SetPage(visible));

    /// <summary>Hauptfenster minimiert bzw. wiederhergestellt: minimiert gilt die Gruppe als nicht
    /// sichtbar, danach wieder der letzte Wert der Seite. Wirft nie.</summary>
    public void SetMinimized(bool minimized) => ApplyVisibility(() => _visibilityRule.SetMinimized(minimized));

    /// <summary>Neue Sichtbarkeit nach <see cref="ArtifactsProjectVisibility"/>; bei einem Wechsel Kennung und Token (Kopf).</summary>
    private void ApplyVisibility(Func<bool> change)
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (_disposed || _worker.IsStopping) return;
            var visible = change();
            if (visible == _visible) return;
            _visible = visible;
            if (visible)
            {
                _visibility++;
                _visibleCts = new CancellationTokenSource();
            }
            else
            {
                _visibleCts?.Cancel();   // ohne Rückrufe: der Scanner fragt das Token nur ab
                _visibleCts = null;
            }
            PublishState();
            Wake();
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Eintrag des Verzeichnisses über Schlüssel oder Alias aus dem letzten Stand von „Ganzes Projekt“, in der Zentrale aus
    /// der letzten Übersicht; null, wenn unbekannt.</summary>
    public ArtifactLookup? Lookup(string key) =>
        !string.IsNullOrEmpty(key) && Volatile.Read(ref _lookup).TryGetValue(key, out var found) ? found : null;

    /// <summary>Zentrale: die Tabelle sessions (alle Projekte) neu lesen und an den Rückruf
    /// <c>sessions</c> geben – auf dem Thread „Artefakt-Verzeichnis“, ohne die Datei anzulegen. Ohne Rückruf nichts. Wirft nie.</summary>
    public void RequestSessions()
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (_sessions is null || _disposed || _worker.IsStopping) return;
            Interlocked.Exchange(ref _sessionsWanted, 1);
            Wake();
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Beginn des Schließens: abbrechen, ohne zu warten. Mehrfach aufrufbar.</summary>
    public void Stop()
    {
        _dispatcher.VerifyAccess();
        try
        {
            _worker.Cancel();
            _visibleCts?.Cancel();
            _worker.Wake();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Wartet höchstens 2 s auf den Thread. Wirft nie.</summary>
    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        Stop();
        _disposed = true;
        if (!_worker.Join(DisposeWait))
            Warn("Artefakt-Verzeichnis: nach 2 s noch nicht beendet; es endet mit dem Prozess.");   // de: Protokoll
    }

    private void PublishState() =>
        Volatile.Write(ref _state, new State(_intake.Project, _visible ? _visibility : null, _visibleCts?.Token ?? CancellationToken.None,
                                             _publishedScope, _overviewStage));

    /// <summary>Thread beim ersten Auftrag starten, dann wecken (UI-Thread).</summary>
    private void Wake()
    {
        _worker.Start();
        _worker.Wake();
    }

    // ── Thread „Artefakt-Verzeichnis“ ───────────────────────────────────────────────────────────────────────

    /// <summary>Ein Durchgang (Kopf; die Schleife um ihn, die Sperre nach Programmfehlern und das Schließen am Ende stehen in
    /// TranscriptStoreWorker); liefert, wie lange der Thread höchstens schläft (null = bis zum nächsten Auftrag).</summary>
    private TimeSpan? Step(CancellationToken stop)
    {
        if (Central) return StepCentral(stop);   // Kopf, „Zentrale“; der Weg des Cockpits folgt unverändert
        var state = Volatile.Read(ref _state);
        if (!string.Equals(state.Project, _current, StringComparison.OrdinalIgnoreCase))
        {
            _current = state.Project;
            _schedule.Reset();   // der erste Lauf des neuen Projekts meldet sich wieder
            _entries = [];
            Volatile.Write(ref _lookup, NoLookup);
            _needQuery = state.Project is not null;
        }

        CollectLive();
        // Nach Fehlern rührt der Thread Store und Datei bis zum Ende der Sperre nicht an (kein quick_check alle 10 s).
        if (_schedule.StoreWait(_clock.Elapsed) is { } blocked) return blocked;
        _guard.StartStep();
        var ok = CommitLive();
        if (stop.IsCancellationRequested) return null;
        if (ok && _needQuery && _current is { } project)
            ok = TryQuery(project, readingShown: false);
        if (ok && _current is { } scanProject && state.Visibility is { } visibility && _schedule.IsDue(visibility, _clock.Elapsed))
            ok = Scan(scanProject, visibility, state.Visible, stop);
        // Zentrale: die Tabelle sessions nach RequestSessions und nach einem Lauf, der etwas las.
        if (ok && _sessions is not null && Interlocked.Exchange(ref _sessionsWanted, 0) == 1)
            ok = TrySessions();
        // Blieben Bezüge oder eine Abfrage liegen (ein Commit im Lauf scheiterte), zählt der Durchgang als gescheitert.
        if (ok && (_pending.Count > 0 || _needQuery)) ok = false;
        if (stop.IsCancellationRequested) return null;
        if (!ok) return _guard.Failed(_clock.Elapsed);
        _guard.StepSucceeded();

        var next = Volatile.Read(ref _state);
        return _current is null ? null : _schedule.Wait(next.Visibility, _clock.Elapsed);
    }


    /// <summary>Live-Bezüge aus der Warteschlange übernehmen (je Projekt zusammengelegt, höchstens 5000); ohne Store.</summary>
    private void CollectLive()
    {
        while (_live.TryDequeue(out var batch))
        {
            if (_pending.Count > 0 && string.Equals(_pending[^1].Project, batch.Project, StringComparison.OrdinalIgnoreCase))
                _pending[^1] = _pending[^1] with { Refs = [.. _pending[^1].Refs, .. batch.Refs] };
            else
                _pending.Add(batch);
        }
        Trim();
    }

    /// <summary>Live-Bezüge je Projekt in einem Commit (Auftrag a); true, wenn nichts mehr wartet. Wirft nicht für Fehler des
    /// Verzeichnisses (sie bleiben für den nächsten Versuch).</summary>
    private bool CommitLive()
    {
        CollectLive();
        while (_pending.Count > 0)
        {
            var batch = _pending[0];
            int added;
            try
            {
                added = OpenStore().Commit(new CatalogBatch(batch.Project, batch.Refs, [], [], []));
            }
            catch (Exception ex) when (StoreGuard.IsFailure(ex))
            {
                _guard.StoreFailed(ex, log: true);
                return false;
            }
            _pending.RemoveAt(0);
            if (added > 0 && string.Equals(batch.Project, _current, StringComparison.OrdinalIgnoreCase)) _needQuery = true;
        }
        return true;
    }

    /// <summary>Höchstens <see cref="MaxHeldRefs"/> wartende Bezüge (die ältesten fallen weg).</summary>
    private void Trim()
    {
        var total = _pending.Sum(b => b.Refs.Count);
        while (total > MaxHeldRefs && _pending.Count > 0)
        {
            var first = _pending[0];
            var drop = Math.Min(first.Refs.Count, total - MaxHeldRefs);
            if (drop == first.Refs.Count) _pending.RemoveAt(0);
            else _pending[0] = first with { Refs = [.. first.Refs.Skip(drop)] };
            total -= drop;
        }
    }

    /// <summary>Einträge des Projekts aus der Datei (Auftrag b) mit reading = false an die Seite – nur, wenn sich die Liste
    /// geändert hat, sonst nach einem gezeigten Lesestand (<paramref name="readingShown"/>) nur dessen Ende; fehlt die Datei
    /// noch, eine leere Liste, ohne sie anzulegen. false nach einem Fehler des Verzeichnisses.</summary>
    private bool TryQuery(string project, bool readingShown)
    {
        try
        {
            if (_guard.Current is null && !File.Exists(_databasePath))
                _entries = [];
            else
                _entries = OpenStore().Project(project);
        }
        catch (Exception ex) when (StoreGuard.IsFailure(ex))
        {
            _guard.StoreFailed(ex, log: true);
            return false;
        }
        _needQuery = false;
        Volatile.Write(ref _lookup, LookupOf(_entries));
        if (_schedule.ListDue(_entries))
        {
            Deliver(_entries, reading: false, progress: null);
            _schedule.ListSent(_entries);
        }
        else if (readingShown)
        {
            Deliver(null, reading: false, progress: null);
        }
        return true;
    }

    /// <summary>Zentrale: Tabelle sessions aller Projekte an den Rückruf; fehlt die Datei noch, eine leere
    /// Liste, ohne sie anzulegen. false nach einem Fehler des Verzeichnisses (der Wunsch bleibt für den nächsten Versuch).</summary>
    private bool TrySessions()
    {
        IReadOnlyList<ArtifactCatalogSession> list;
        try
        {
            list = _guard.Current is null && !File.Exists(_databasePath) ? [] : OpenStore().Sessions(null, _sessionsMax);
        }
        catch (Exception ex) when (StoreGuard.IsFailure(ex))
        {
            Interlocked.Exchange(ref _sessionsWanted, 1);
            _guard.StoreFailed(ex, log: true);
            return false;
        }
        _toSessions.Post(list);
        return true;
    }

    /// <summary>Claudes Protokolle des Projekts lesen (Auftrag c; Kopf); false nach einem Fehler.</summary>
    private bool Scan(string project, long visibility, CancellationToken visible, CancellationToken stop)
    {
        _schedule.Started(visibility, _clock.Elapsed);
        var started = false;
        var sentReading = false;
        var liveFailed = false;
        var lastNewRefs = 0;
        var queriedAt = _clock.Elapsed;
        long queriedBytes = 0;
        var watch = Stopwatch.StartNew();
        void Begin()
        {
            if (started) return;
            started = true;
            PostLog(false, "Artefakt-Verzeichnis: Lesen gestartet.");
        }

        if (_schedule.FirstRun) Begin();   // der erste Lauf je Projekt sofort; ein Folgelauf erst, wenn es etwas zu melden gibt
        CatalogScanSummary? summary = null;
        Exception? error = null;
        _guard.Scanning = true;
        try
        {
            var store = OpenStore();
            var folders = _worker.ArchiveFolders();
            summary = ArtifactCatalogScanner.ScanProject(store, _projectsDir ?? "", project, folders, p =>
            {
                if (p.NewRefs > 0) Begin();
                // Live-Bezüge auch während eines langen Laufs; nach einem Fehlschlag erst wieder nach dem Lauf (sonst wartete
                // jede Datei bis 2 s auf ein belegtes Verzeichnis).
                if (!liveFailed && !CommitLive()) liveFailed = true;
                var now = _clock.Elapsed;
                // Ein 60-s-Lauf schickt in seinen ersten 500 ms nichts; was er bis dahin findet, bringt die nächste Meldung
                // oder die Abfrage am Ende (lastNewRefs und _needQuery bleiben dafür stehen).
                if (!_schedule.ShowsReading(now)) return;
                var percent = ArtifactCatalogSchedule.Percent(p);
                IReadOnlyList<CatalogArtifact>? entries = null;
                if (p.NewRefs > lastNewRefs || _needQuery || (now - queriedAt >= RequeryEvery && p.BytesDone > queriedBytes))
                {
                    lastNewRefs = p.NewRefs;
                    queriedAt = now;
                    queriedBytes = p.BytesDone;
                    _entries = store.Project(project);
                    _needQuery = false;
                    Volatile.Write(ref _lookup, LookupOf(_entries));
                    if (_schedule.ListDue(_entries)) entries = _entries;   // unverändert: nur der Anteil
                }
                if (entries is null && !_schedule.ProgressDue(percent, now)) return;
                Deliver(entries, reading: true, percent);   // ohne geänderte Liste nur der Anteil
                if (entries is not null) _schedule.ListSent(entries);
                _schedule.ProgressSent(percent, now);
                sentReading = true;
            }, visible);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            _guard.Scanning = false;
            _schedule.Finished(_clock.Elapsed);
        }

        if (error is not null)
        {
            // Ein Fehler meldet sich – „gestartet“, dann die Fehlerzeile, beides nach dem FailureLogGate (ein schon
            // gemeldeter Lauf bekommt seine Fehlerzeile immer).
            if (_guard.ShouldLog() || started)
            {
                Begin();
                PostLog(true, $"Artefakt-Verzeichnis: Fehler ({error.GetType().Name}).");
            }
            if (StoreGuard.IsFailure(error)) _guard.StoreFailed(error, log: false);
        }
        else if (summary is { } done && _schedule.LogsRun(done, failed: false))
        {
            Begin();
            PostLog(false, done.Cancelled
                ? "Artefakt-Verzeichnis: abgebrochen."
                : string.Create(CultureInfo.InvariantCulture,
                    $"Artefakt-Verzeichnis: fertig: {done.NewRefs} Bezüge aus {done.Files} Dateien in {watch.ElapsedMilliseconds} ms."));   // de: Protokoll
        }
        _guard.CloseAfterScan();

        var ok = error is null;
        // Zentrale: Gelesenes kann neue Zeilen in sessions bringen – danach die Tabelle neu (Step).
        if (_sessions is not null && summary is { Files: > 0 } or { NewRefs: > 0 }) Interlocked.Exchange(ref _sessionsWanted, 1);
        if (stop.IsCancellationRequested) return ok;
        // Am Ende einmal der Stand ohne „liest nach …“: nach einem Fortschritt, nach Gelesenem oder nach neuen Live-Bezügen –
        // mit den Einträgen, wenn die Abfrage gelingt, sonst nur der Lesestand.
        if (sentReading || _needQuery || summary is { Files: > 0 } or { NewRefs: > 0 })
        {
            if (!ok || !TryQuery(project, sentReading))
            {
                ok = false;
                if (sentReading) Deliver(null, reading: false, progress: null);
            }
        }
        return ok;
    }

    /// <summary>Store öffnen, wenn er noch fehlt (StoreGuard; legt die Datei an, eine kaputte neu, mit Protokollzeile).</summary>
    private ArtifactCatalogStore OpenStore() => _guard.Open();

    /// <summary>Fabrik des Stores für StoreGuard: öffnen bzw. anlegen, eine kaputte Datei neu, mit Zeile.</summary>
    private ArtifactCatalogStore OpenNewStore()
    {
        var store = ArtifactCatalogStore.Open(_databasePath, out var reason, out var upgraded);
        if (reason is not null) PostLog(true, $"Artefakt-Verzeichnis: neu angelegt ({reason}).");
        // Feste Zeile ohne Daten, genau einmal je Hochstufen (Open meldet es nur beim Heben einer älteren Fassung, seit „Fix
        // Artefakt-Namen“ 1 bis 3 auf 4; die Zahl folgt ArtifactCatalogStore.SchemaVersion); INFO, nicht WARNUNG: ein einmaliges,
        // erwartetes Ereignis.
        if (upgraded) PostLog(false, "Artefakte: Verzeichnis auf Fassung 4 gehoben – Protokolle werden einmal neu gelesen.");
        return store;
    }

    /// <summary>Schlüssel und Aliase → Eintrag (der erste Eintrag gewinnt, wenn ein Alias zweimal vorkäme).</summary>
    private static IReadOnlyDictionary<string, ArtifactLookup> LookupOf(IReadOnlyList<CatalogArtifact> entries)
    {
        if (entries.Count == 0) return NoLookup;
        var map = new Dictionary<string, ArtifactLookup>(entries.Count * 2, StringComparer.Ordinal);
        foreach (var e in entries)
        {
            var lookup = new ArtifactLookup(e.Key, e.Url, e.Title, e.Deleted);
            map.TryAdd(e.Key, lookup);
            foreach (var alias in e.Aliases) map.TryAdd(alias, lookup);
        }
        return map;
    }

    // ── Ausgang auf normaler Priorität (ein Verbraucher auf dem Thread-Pool, dann UI-Thread) ─────────────────

    /// <summary>Nachricht mit laufender Nummer an den einen Verbraucher (SerialRelay; Thread).</summary>
    private void Deliver(IReadOnlyList<CatalogArtifact>? entries, bool reading, int? progress) =>
        _toPage.Post(new Outgoing(++_seq, entries, reading, progress));

    private void Serialize(Outgoing item)
    {
        try
        {
            if (_send is null) return;
            var json = HostMessages.ArtifactsProject(item.Entries, item.Reading, item.Progress);
            var hasEntries = item.Entries is not null;
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Show(item.Seq, hasEntries, json)));
        }
        catch (Exception ex)
        {
            PostLog(true, $"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");
        }
    }

    /// <summary>UI-Thread: an die Seite, was ArtifactsProjectFeed durchlässt (Kopf). Wirft nie.</summary>
    private void Show(long seq, bool hasEntries, string json)
    {
        try
        {
            if (_disposed || _worker.IsStopping) return;
            if (_send is { } send)
                foreach (var message in _feed.Offer(seq, hasEntries, json))
                    send(message);
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Thread-Pool (SerialRelay, Zentrale): die Tabelle sessions beim Dispatcher einreihen. Wirft nie.</summary>
    private void PostSessions(IReadOnlyList<ArtifactCatalogSession> list)
    {
        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ShowSessions(list)));
        }
        catch (Exception ex)
        {
            PostLog(true, $"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");
        }
    }

    /// <summary>UI-Thread: die Tabelle sessions an den Rückruf der Zentrale. Wirft nie.</summary>
    private void ShowSessions(IReadOnlyList<ArtifactCatalogSession> list)
    {
        try
        {
            if (_disposed || _worker.IsStopping) return;
            _sessions?.Invoke(list);
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Warnung mit dem Vorsatz (UI-Thread; Zentrale „Zentrale: “).</summary>
    private void Warn(string text) => _log.Warn(_prefix + text);

    /// <summary>Ins Protokoll über den einen Verbraucher auf dem Thread-Pool (TranscriptStoreWorker; normale Priorität, nie vom
    /// Hintergrundthread aus, Vorsatz davor); die Zeilen kommen in der Reihenfolge an, in der sie entstanden.</summary>
    private void PostLog(bool warn, string text) => _worker.PostLog(warn, text);
}
