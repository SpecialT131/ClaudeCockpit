// ArtifactCatalogService.Central.cs – Artefakt-Verzeichnis im Modus der Zentrale: Umfang, Durchgang über mehrere Projekte
//                                     samt Drossel und Rest, Übersicht für den Bereich „Artefakte“, Lesestand
// Stand: 2026-12-07
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Storage;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Lesestand des Durchgangs für die Zentrale: <paramref name="Last"/> der letzte gezeigte Stand
/// (null = noch keiner), <paramref name="Running"/> der Durchgang läuft, <paramref name="Finished"/> er ist fertig oder es gibt
/// keinen, <paramref name="MultiProject"/> er geht über mehrere Projekte. Die Zeile wählt das Fenster mit
/// CentralOverviewSchedule.ReadingFor.</summary>
internal sealed record CatalogReadingReport(CentralReading? Last, bool Running, bool Finished, bool MultiProject)
{
    /// <summary>Nichts zu zeigen (kein Durchgang, fertig oder ein anderer Umfang).</summary>
    public static CatalogReadingReport None { get; } = new(null, false, true, false);
}

internal sealed partial class ArtifactCatalogService
{
    private const long NoFileVersion = -1;            // Zentrale: Datenversion, solange catalog.db fehlt
    private static readonly CatalogOverview EmptyOverview = new([], [], false);

    // nur UI-Thread
    private CatalogScope? _publishedScope;                                 // Zentrale: zuletzt abgelegter Umfang (Kopf, „Zentrale“)
    private ArtifactsStage _overviewStage = ArtifactsStage.Off;            // Zentrale: Stufe der Übersicht

    // zwischen den Threads (Interlocked)
    private int _overviewWanted;                    // 1 = eine neue Übersicht (Zentrale, RequestOverview; Interlocked)

    // nur Thread „Artefakt-Verzeichnis“
    private readonly CentralOverviewSchedule _overviewPlan = new();
    private readonly UpdateThrottle _readingThrottle = new(UpdateThrottle.Default);   // Lesestand höchstens 4/s
    private CatalogScope _scope = CatalogScope.None;   // Umfang, den der Thread führt
    private CatalogThrottle? _throttle;             // die eine Drossel dieses Threads, über alle Läufe
    private readonly CatalogSweepRests _rests = new();   // ruhende Reste je Art des Umfangs
    private CatalogOverview? _lastOverview;         // zuletzt gelesene Übersicht (für failed = true)
    private int _overviewLogged = -1;               // Zahl der Einträge der letzten Zeile „Übersicht …“
    private CatalogReadingReport _readingReported = CatalogReadingReport.None;

    // nur Verbraucher des SerialRelay der Übersicht (einer zur Zeit, nacheinander)
    private string? _overviewJson;                  // zuletzt an den UI-Thread gegebene Zeile central-artifacts

    /// <summary>Eine Übersicht an die Zentrale (null mit <paramref name="Failed"/> = noch keine gelesen).</summary>
    private sealed record OverviewOut(CatalogOverview? Overview, bool Failed);

    /// <summary>Modus der Zentrale (Kopf, „Zentrale“): mit Rückruf overview.</summary>
    private bool Central => _overview is not null;

    /// <summary>Zentrale (UI-Thread, aus Tick): den Umfang der Quelle ablegen. Ein anderer Umfang nach Inhalt beginnt bei
    /// Sichtbarkeit einen neuen Zeitraum – das Token des alten fällt und bricht einen laufenden Durchgang ab, der neue Umfang ist
    /// sofort fällig. Eine neue Liste der Bekannten allein wird nur abgelegt. true = der Umfang hat sich geändert.</summary>
    private bool TakeScope()
    {
        var scope = _source.Sweep ?? CatalogScope.None;
        if (ReferenceEquals(scope, _publishedScope)) return false;
        var changed = !scope.Equals(_publishedScope);
        _publishedScope = scope;
        if (changed && _visible)
        {
            _visibleCts?.Cancel();   // ohne Rückrufe: der Durchgang fragt das Token nur ab
            _visibility++;
            _visibleCts = new CancellationTokenSource();
        }
        PublishState();
        return changed;
    }

    /// <summary>Zentrale (UI-Thread): Stufe der Übersicht. Im Cockpit nichts. Wirft nie.</summary>
    public void SetOverviewStage(ArtifactsStage stage)
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (!Central || _disposed || _worker.IsStopping || stage == _overviewStage) return;
            _overviewStage = stage;
            PublishState();
            Wake();
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Zentrale (UI-Thread): eine neue Übersicht wünschen. Minimiert
    /// (Off) bleibt der Wunsch bis zum Wiederherstellen stehen. Im Cockpit nichts. Wirft nie.</summary>
    public void RequestOverview()
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (!Central || _disposed || _worker.IsStopping) return;
            Interlocked.Exchange(ref _overviewWanted, 1);
            Wake();
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    // ── Thread „Artefakt-Verzeichnis“, Modus der Zentrale (Kopf, „Zentrale“) ──────────────────────────────────

    /// <summary>Ein Durchgang der Zentrale: Umfang, Übersicht (e), Nachlesen (c), Sitzungen (d), danach die Übersicht noch einmal
    /// (eigener Commit); liefert die Zeit bis zum nächsten Fälligen.</summary>
    private TimeSpan? StepCentral(CancellationToken stop)
    {
        var state = Volatile.Read(ref _state);
        var scope = state.Scope ?? CatalogScope.None;
        if (!scope.Equals(_scope))
        {
            _schedule.Reset();                            // ein anderer Umfang wie ein neues Projekt
            ReportReading(CatalogReadingReport.None);     // der Lesestand des alten Umfangs gilt nicht mehr (ein Rest ruht für ihn)
        }
        _scope = scope;                                   // auch bei gleichem Umfang: die neue Liste der Bekannten
        SyncOverview(state);

        CollectLive();
        if (_schedule.StoreWait(_clock.Elapsed) is { } blocked) return blocked;   // Store und Datei ruhen
        _guard.StartStep();
        var ok = CommitLive();                            // die Zentrale hat keine Live-Bezüge; bleibt für jede Quelle richtig
        if (stop.IsCancellationRequested) return null;
        if (ok) ok = ServiceOverview();
        if (ok && !scope.IsEmpty && state.Visibility is { } visibility && _schedule.IsDue(visibility, _clock.Elapsed))
            ok = Sweep(scope, visibility, state.Visible, stop);
        if (stop.IsCancellationRequested) return null;   // beim Schließen keine Sitzungen und keine Übersicht mehr
        // Minimiert (Off) keine Abfrage: der Wunsch bleibt stehen, bis SetOverviewStage beim Wiederherstellen den Thread weckt (Klein 1).
        if (ok && _sessions is not null && Volatile.Read(ref _state).OverviewStage != ArtifactsStage.Off && Interlocked.Exchange(ref _sessionsWanted, 0) == 1)
            ok = TrySessions();
        if (ok)
        {
            SyncOverview(Volatile.Read(ref _state));
            ok = ServiceOverview();                       // nach dem eigenen Commit eines Laufs gleich
        }
        if (ok && _pending.Count > 0) ok = false;
        if (stop.IsCancellationRequested) return null;
        if (!ok) return _guard.Failed(_clock.Elapsed);
        _guard.StepSucceeded();

        var next = Volatile.Read(ref _state);
        var sweepWait = scope.IsEmpty ? null : _schedule.Wait(next.Visibility, _clock.Elapsed);
        return Earliest(sweepWait, _overviewPlan.Wait(OverviewNow()));
    }

    private static TimeSpan? Earliest(TimeSpan? a, TimeSpan? b) => a is { } x && b is { } y ? (x < y ? x : y) : a ?? b;

    /// <summary>Monotone Uhr des Plans der Übersicht (CentralOverviewSchedule rechnet in DateTimeOffset).</summary>
    private DateTimeOffset OverviewNow() => DateTimeOffset.UnixEpoch + _clock.Elapsed;

    /// <summary>Stufe und Wünsche des UI-Threads an den Plan der Übersicht.</summary>
    private void SyncOverview(State state)
    {
        if (state.OverviewStage != _overviewPlan.Stage) _overviewPlan.SetStage(state.OverviewStage);
        if (Interlocked.Exchange(ref _overviewWanted, 0) == 1) _overviewPlan.Request();
    }

    /// <summary>Auftrag e (Kopf): was CentralOverviewSchedule jetzt verlangt – Datenversion prüfen, bei Abweichung gleich die
    /// Übersicht. false nach einem Fehler des Verzeichnisses.</summary>
    private bool ServiceOverview()
    {
        _overviewPlan.SetRunning(_guard.Scanning);
        for (var round = 0; round < 2; round++)   // höchstens Prüfung und Lesen je Aufruf
        {
            var now = OverviewNow();
            switch (_overviewPlan.Next(now))
            {
                case OverviewAction.CheckVersion:
                    if (!TryDataVersion(out var version)) return false;
                    if (!_overviewPlan.VersionChecked(version, now)) return true;
                    continue;   // geändert: lesen, außer ein laufender Durchgang wartet den Abstand ab
                case OverviewAction.ReadOverview:
                    return TryOverview();
                default:
                    return true;
            }
        }
        return true;
    }

    /// <summary>PRAGMA data_version; fehlt die Datei, <see cref="NoFileVersion"/>, ohne sie anzulegen.</summary>
    private bool TryDataVersion(out long version)
    {
        try
        {
            version = _guard.Current is null && !File.Exists(_databasePath) ? NoFileVersion : OpenStore().DataVersion();
            return true;
        }
        catch (Exception ex) when (StoreGuard.IsFailure(ex))
        {
            version = NoFileVersion;
            _guard.StoreFailed(ex, log: true);
            return false;
        }
    }

    /// <summary>Übersicht lesen (Kopf, Auftrag e): Datenversion vor dem Lesen, dann Overview; Tabelle des Nachschlagens daraus, Zeile
    /// bei geänderter Zahl, an den Verbraucher des Relays. Fehlt die Datei, eine leere Übersicht ohne sie anzulegen.</summary>
    private bool TryOverview()
    {
        long version;
        CatalogOverview overview;
        try
        {
            if (_guard.Current is null && !File.Exists(_databasePath))
            {
                version = NoFileVersion;
                overview = EmptyOverview;
            }
            else
            {
                var store = OpenStore();
                version = store.DataVersion();   // vor dem Lesen: ein Commit dazwischen löst die nächste Prüfung aus
                overview = store.Overview(CentralArtifacts.MaxEntries, CentralArtifacts.MaxRefs);
            }
        }
        catch (Exception ex) when (StoreGuard.IsFailure(ex))
        {
            _overviewPlan.OverviewFailed(OverviewNow());
            _toOverview.Post(new OverviewOut(_lastOverview, Failed: true));   // die Seite behält ihre Liste
            _guard.StoreFailed(ex, log: true);
            return false;
        }
        _overviewPlan.OverviewRead(version, OverviewNow());
        _lastOverview = overview;
        Volatile.Write(ref _lookup, LookupOf(overview));
        if (overview.Entries.Count != _overviewLogged)
        {
            _overviewLogged = overview.Entries.Count;
            PostLog(false, string.Create(CultureInfo.InvariantCulture, $"Artefakt-Verzeichnis: Übersicht {overview.Entries.Count} Einträge."));
        }
        _toOverview.Post(new OverviewOut(overview, Failed: false));
        return true;
    }

    /// <summary>Auftrag c der Zentrale (Kopf): ArtifactCatalogSweep.Run über den Umfang bzw. den Rest eines abgebrochenen
    /// Durchgangs, gedrosselt; Lesestand, Übersicht im Lauf, Protokoll, Rest. false nach einem Fehler.</summary>
    private bool Sweep(CatalogScope scope, long visibility, CancellationToken visible, CancellationToken stop)
    {
        _schedule.Started(visibility, _clock.Elapsed);
        _readingThrottle.Reset();
        var all = scope.AllProjects;
        var watch = Stopwatch.StartNew();
        var started = false;
        var resumed = false;
        var liveFailed = false;
        var overviewFailed = false;
        var lastNewRefs = 0;
        var doneSeen = 0;                       // fertige Projekte dieses Laufs (aus dem Fortschritt; für den Rest nach einem Fehler)
        (int Done, int Percent)? sentKey = null;
        CentralReading? shown = null;
        CatalogSweepSummary? summary = null;
        Exception? error = null;

        // Planung vor dem Store (nur Verzeichniseinträge): fortsetzen, wenn ein Rest desselben Umfangs ruht.
        var folders = _worker.ArchiveFolders();
        CatalogSweepRest leg;
        if (_rests.For(scope) is { } rest)
        {
            leg = rest;
            resumed = true;
        }
        else
        {
            leg = CatalogSweepRest.Start(scope, scope.AllProjects
                ? ArtifactCatalogSweep.Order(ArtifactCatalogSweep.Candidates(_projectsDir, folders, scope.Known))
                : scope.ProjectDirs);
        }
        var multi = all || leg.Total > 1;
        void Begin()
        {
            if (started) return;
            started = true;
            PostLog(false, !multi ? "Artefakt-Verzeichnis: Lesen gestartet."
                : resumed ? CatalogSweepLog.Resumed(all, leg.DoneBefore, leg.Total)
                : CatalogSweepLog.Started(all, leg.Total));
        }

        if (_schedule.FirstRun || resumed) Begin();   // der erste Lauf je Umfang sofort; ein fortgesetzter auch
        _guard.Scanning = true;
        _overviewPlan.SetRunning(true);
        try
        {
            var store = OpenStore();
            if (_threadCpu is { } cpu) _throttle ??= new CatalogThrottle(_maxCores, cpu, () => _clock.Elapsed);   // auf diesem Thread
            summary = ArtifactCatalogSweep.Run(store, _projectsDir, leg.Projects, folders, raw =>
            {
                doneSeen = raw.Done;
                var p = leg.Map(raw);
                if (p.NewRefs > 0) Begin();
                if (!liveFailed && !CommitLive()) liveFailed = true;
                if (p.NewRefs > lastNewRefs)
                {
                    lastNewRefs = p.NewRefs;
                    _overviewPlan.Request();   // eigener Commit mit neuen Bezügen; im Lauf höchstens alle 2 s gelesen
                }
                SyncOverview(Volatile.Read(ref _state));
                if (!overviewFailed && !ServiceOverview()) overviewFailed = true;
                var now = _clock.Elapsed;
                if (!_schedule.ShowsReading(now)) return;   // ein weiterer Lauf im selben Zeitraum erst nach 500 ms
                var key = (p.Done, p.Percent);
                if (key == sentKey || !_readingThrottle.IsDue(now)) return;
                shown = multi ? new CentralReading(p.Done, p.Total, p.Percent) : new CentralReading(0, 1, p.Percent);
                ReportReading(new CatalogReadingReport(shown, Running: true, Finished: false, multi));
                sentKey = key;
                _readingThrottle.MarkSent(now);
            }, _threadCpu is null ? null : _throttle, _worker.Pause, visible);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            _guard.Scanning = false;
            _overviewPlan.SetRunning(false);
            _schedule.Finished(_clock.Elapsed);
        }

        if (error is not null)
        {
            if (_guard.ShouldLog() || started)
            {
                Begin();
                PostLog(true, $"Artefakt-Verzeichnis: Fehler ({error.GetType().Name}).");
            }
            if (StoreGuard.IsFailure(error)) _guard.StoreFailed(error, log: false);
        }
        else if (summary is { } done && (resumed || _schedule.LogsRun(new CatalogScanSummary(done.Files, done.NewRefs, done.Bytes, done.Cancelled), failed: false)))
        {
            Begin();
            var ms = watch.ElapsedMilliseconds;
            PostLog(false, (multi, done.Cancelled) switch
            {
                (false, true) => "Artefakt-Verzeichnis: abgebrochen.",
                (false, false) => string.Create(CultureInfo.InvariantCulture,
                    $"Artefakt-Verzeichnis: fertig: {done.NewRefs} Bezüge aus {done.Files} Dateien in {ms} ms."),   // de: Protokoll
                (true, true) => CatalogSweepLog.Cancelled(all),
                (true, false) => CatalogSweepLog.Finished(all, done.NewRefs, done.Files, leg.Total, ms, (long)done.Paused.TotalMilliseconds),
            });
        }
        _guard.CloseAfterScan();

        // Rest: je Art des Umfangs ein Platz (CatalogSweepRests). Ein fertiger Lauf räumt den Rest
        // seines Umfangs ab; ein abgebrochener behält die offenen Projekte; ein gescheiterter (etwa belegte Datenbank) ebenso, ohne
        // die in diesem Lauf fertigen. Ein Lauf über ein einzelnes Projekt oder einen anderen Umfang lässt die Reste stehen.
        if (multi)
        {
            var percent = shown?.Percent ?? leg.LastPercent;
            _rests.Set(scope, error is not null ? leg.Interrupted(doneSeen, percent)
                            : summary is { } result ? leg.After(result, percent)
                            : null);
        }
        if (summary is { Files: > 0 } or { NewRefs: > 0 })
        {
            if (_sessions is not null) Interlocked.Exchange(ref _sessionsWanted, 1);
            _overviewPlan.Request();   // eigener Commit: StepCentral liest gleich danach
        }
        if (stop.IsCancellationRequested) return error is null && !overviewFailed;
        // Lesestand am Ende: abgebrochen über mehrere Projekte → der letzte Stand ruht (das Fenster zeigt ihn „pausiert“, solange
        // der Bereich gezeigt und die Zentrale nicht minimiert ist); sonst nichts mehr – auch nicht, wenn der Abbruch von einem
        // anderen Umfang kam (sonst blitzte „pausiert“ auf, bevor StepCentral den neuen Umfang übernimmt).
        var sameScope = (Volatile.Read(ref _state).Scope ?? CatalogScope.None).Equals(scope);
        ReportReading(multi && sameScope && error is null && summary is { Cancelled: true } && shown is not null
            ? new CatalogReadingReport(shown, Running: false, Finished: false, MultiProject: true)
            : CatalogReadingReport.None);
        return error is null && !overviewFailed;
    }


    /// <summary>Lesestand an die Zentrale (nur bei Änderung; über den eigenen SerialRelay, in Reihenfolge).</summary>
    private void ReportReading(CatalogReadingReport report)
    {
        if (_reading is null || report == _readingReported) return;
        _readingReported = report;
        _toReading.Post(report);
    }

    /// <summary>Zentrale: Schlüssel und Aliase der Übersicht → Eintrag (alle Projekte; der erste gewinnt, wie unten).</summary>
    private static IReadOnlyDictionary<string, ArtifactLookup> LookupOf(CatalogOverview overview)
    {
        if (overview.Entries.Count == 0) return NoLookup;
        var map = new Dictionary<string, ArtifactLookup>(overview.Entries.Count * 2, StringComparer.Ordinal);
        foreach (var e in overview.Entries)
        {
            var lookup = new ArtifactLookup(e.Key, e.Url, e.Title, e.Deleted);
            map.TryAdd(e.Key, lookup);
            foreach (var alias in e.Aliases) map.TryAdd(alias, lookup);
        }
        return map;
    }

    // ── Ausgang auf normaler Priorität (Verbraucher der SerialRelay, dann UI-Thread) ─────────────────────────

    /// <summary>Thread-Pool (SerialRelay der Übersicht, Zentrale; Kopf): serialisieren und mit der zuletzt gesendeten Zeile
    /// vergleichen – nur eine geänderte geht an den Dispatcher.
    /// Wirft nie.</summary>
    private void SerializeOverview(OverviewOut item)
    {
        try
        {
            var json = HostMessages.CentralArtifacts(item.Overview, item.Failed);
            if (string.Equals(json, _overviewJson, StringComparison.Ordinal)) return;
            _overviewJson = json;
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ShowOverview(json)));
        }
        catch (Exception ex)
        {
            PostLog(true, $"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");
        }
    }

    /// <summary>UI-Thread: die fertige Zeile an den Rückruf overview der Zentrale. Wirft nie.</summary>
    private void ShowOverview(string json)
    {
        try
        {
            if (_disposed || _worker.IsStopping) return;
            _overview?.Invoke(json);
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Thread-Pool (SerialRelay des Lesestands, Zentrale): beim Dispatcher einreihen. Wirft nie.</summary>
    private void PostReading(CatalogReadingReport report)
    {
        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ShowReading(report)));
        }
        catch (Exception ex)
        {
            PostLog(true, $"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");
        }
    }

    /// <summary>UI-Thread: der Lesestand an den Rückruf reading der Zentrale. Wirft nie.</summary>
    private void ShowReading(CatalogReadingReport report)
    {
        try
        {
            if (_disposed || _worker.IsStopping) return;
            _reading?.Invoke(report);
        }
        catch (Exception ex)
        {
            if (_tickFailures.ShouldLog()) Warn($"Artefakt-Verzeichnis: Fehler ({ex.GetType().Name}).");   // de: Protokoll
        }
    }
}
