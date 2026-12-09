// StatsService.Refresh.cs – Nachzählen auf Bitte des Statistik-Servers im Dienst „Statistik“ der Zentrale: Beobachter der Bitten,
//                          gemerkte Bitte, Bitte-Durchgang neben den Stufen und Stand der Zählung (stats-stand.json)
// Stand: 2026-12-02
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Storage;

namespace ClaudeCockpit.App.Hosting;

internal sealed partial class StatsService
{
    private readonly string _standPath;                // stats-stand.json neben stats.db
    private readonly string _requestsFolder;           // ‹stats›\requests\

    // nur UI-Thread
    private FileSystemWatcher? _requestWatcher;

    // zwischen den Threads (Interlocked)
    private int _refreshWanted;                        // 1 = der Beobachter sah eine Bitte (oder lief über)
    private CancellationTokenSource? _refreshCts;      // Token des laufenden Bitte-Durchgangs (wer es mit Exchange nimmt, gibt es frei)

    // nur Thread „Statistik“
    private readonly StatsRefreshPending _refreshPending = new();   // gemerkte Bitte und Abstand
    private bool _refreshCounted;                      // ein Bitte-Durchgang zählte neue Antworten, die Seite sah sie noch nicht
    private readonly HashSet<string> _refreshSkipsLogged = new(StringComparer.Ordinal);   // Gründe „ohne Wirkung“ mit Zeile
    private readonly HashSet<string> _standFailuresLogged = new(StringComparer.Ordinal);  // Typen „Stand nicht geschrieben“ mit Zeile

    // ── UI-Thread ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>UI-Thread, einmal gleich nach dem Anlegen des Dienstes: Ordner der Bitten anlegen,
    /// vorhandene Bitten löschen, Beobachter starten. Ein zweiter Aufruf tut nichts. Wirft nie.</summary>
    public void StartRequests()
    {
        FileSystemWatcher? watcher = null;
        try
        {
            _dispatcher.VerifyAccess();
            if (_stopped || _requestWatcher is not null) return;
            Directory.CreateDirectory(_requestsFolder);
            StatsRefreshRequest.Clear(_requestsFolder);   // Bitten aus einer früheren Sitzung: ihr Server wartet längst nicht mehr
            watcher = new FileSystemWatcher(_requestsFolder, "*.json") { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false };
            watcher.Created += OnRequest;
            watcher.Renamed += OnRequest;
            watcher.Error += OnRequestsLost;
            watcher.EnableRaisingEvents = true;
            _requestWatcher = watcher;
            watcher = null;
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
        finally
        {
            watcher?.Dispose();   // nur, wenn er nicht mehr angenommen wurde
        }
    }

    /// <summary>UI-Thread (Stop): den Beobachter freigeben; danach kommen keine Bitten mehr an. Wirft nie.</summary>
    private void StopRequests()
    {
        var watcher = _requestWatcher;
        _requestWatcher = null;
        try
        {
            watcher?.Dispose();
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread (SetStage nach Live, Stop): einen laufenden Bitte-Durchgang abbrechen (Kopf, „Token“); das Token gibt der
    /// Thread vor seinem nächsten Schritt frei, beim Beenden Stop nach dem Ende des Threads.</summary>
    private void RetireRefresh()
    {
        if (Interlocked.Exchange(ref _refreshCts, null) is not { } refresh) return;
        refresh.Cancel();   // ohne eigene Rückrufe: der Durchgang fragt das Token nur ab
        _retired.Enqueue(refresh);
    }

    // ── Thread-Pool (Rückrufe des Beobachters) ─────────────────────────────────────────────────────────────

    /// <summary>Thread-Pool (Created, Renamed): nur der Merker und Wecken (Kopf, „Beobachten“); läuft der Thread noch nicht, startet
    /// ihn der UI-Thread. Weder Stufe noch Übersicht. Wirft nie.</summary>
    private void OnRequest(object? sender, FileSystemEventArgs e)
    {
        try
        {
            Interlocked.Exchange(ref _refreshWanted, 1);
            _worker.Wake();   // vor dem Start bleibt das Signal stehen
            // Started gehört dem UI-Thread; hier gelesen, kann es nur veraltet false sein – dann startet BeginInvoke nichts Neues
            // (Start tut beim zweiten Mal nichts) und weckt nur noch einmal.
            if (_worker.Started) return;
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                try
                {
                    if (_stopped) return;
                    _worker.Start();
                    _worker.Wake();
                }
                catch (Exception ex)
                {
                    if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
                }
            }));
        }
        catch (Exception ex)
        {
            PostLog(true, StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>Thread-Pool (Error, etwa ein Überlauf): nur der Merker – der nächste Schritt holt alle Bitten des Ordners.</summary>
    private void OnRequestsLost(object? sender, ErrorEventArgs e) => Interlocked.Exchange(ref _refreshWanted, 1);

    // ── Thread „Statistik“ ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Merken (Kopf): bei gesetztem Merker alle Bitten holen; StatsRefreshPending behält die älteste. Nur am Anfang von
    /// Step.</summary>
    private void TakeRequests()
    {
        if (Interlocked.Exchange(ref _refreshWanted, 0) == 0) return;
        _refreshPending.Take(StatsRefreshRequest.TakeAll(_requestsFolder, DateTimeOffset.UtcNow));
    }

    /// <summary>Folge der gemerkten Bitte (Kopf, „Folge“): was zu tun ist, entscheidet StatsRefreshPending.Next (Core; Stand und Datei
    /// liest es nur, wenn es darauf ankommt); liefert, wie lange der Thread höchstens schläft, bis die Bitte drankommt (null = nichts
    /// zu warten).</summary>
    private TimeSpan? StepRefresh(ArtifactsStage stage, CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return null;
        var next = _refreshPending.Next(stage, DateTimeOffset.UtcNow, _schedule.StoreWait(_clock.Elapsed), () => StatsStandFile.Read(_standPath),
                                        () => _firstPass || (_guard.Current is null && !File.Exists(_databasePath)));
        if (next.Skipped is { } reason) SkipRefresh(reason);
        if (next.Run is not { } startedAt) return next.Wait;   // nichts, ohne Wirkung, Sperre oder Abstand (die Bitte bleibt)
        _guard.StartStep();
        if (!RefreshSweep(startedAt, stop)) return _guard.Failed(_clock.Elapsed);
        _guard.StepSucceeded();
        return null;
    }

    /// <summary>Die gemerkte Bitte bleibt ohne Wirkung: Merker weg (Next nahm ihn schon, nach dem Öffnen im Bitte-Durchgang erst
    /// hier), die Zeile beim ersten Mal je Grund.</summary>
    private void SkipRefresh(string reason)
    {
        _refreshPending.Drop();
        if (_refreshSkipsLogged.Add(reason)) PostLog(false, StatsLog.RefreshSkipped(reason));
    }

    /// <summary>Der Bitte-Durchgang (Kopf) mit dem Beginn <paramref name="startedAt"/> aus der Entscheidung: alle Kandidaten,
    /// gedrosselt, mit eigenem Token, ohne Seite und ohne Plan der Stufen. false nach einem Fehler (der Schritt setzt die Sperre);
    /// abgebrochen oder übersprungen → true, die Bitte bleibt gemerkt bzw. ist verworfen.</summary>
    private bool RefreshSweep(DateTimeOffset startedAt, CancellationToken stop)
    {
        if (Volatile.Read(ref _stopped) || stop.IsCancellationRequested) return true;   // vor dem Anlegen des Tokens
        var refresh = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Interlocked.Exchange(ref _refreshCts, refresh);   // veröffentlichen (Kopf, „Token“)
        try
        {
            // nach dem Veröffentlichen noch einmal: kam Live oder Stop dazwischen, sah der UI-Thread das Token vielleicht noch nicht
            if (Volatile.Read(ref _state).Stage == ArtifactsStage.Live || Volatile.Read(ref _stopped)) return true;
            StatsStore store;
            try
            {
                store = OpenStore();
            }
            catch (Exception ex) when (StoreGuard.IsFailure(ex))
            {
                _guard.StoreFailed(ex, log: true);
                return false;
            }
            if (_firstPass)   // eben angelegt oder neu aufgebaut: nie das erste Zählen; der Stand sagt schon „nicht vollständig“
            {
                SkipRefresh(StatsLog.RefreshNotComplete);
                return true;
            }
            LoadCatalog();   // die Modelle des Stands (wie zu Beginn jedes regulären Durchgangs)
            var watch = Stopwatch.StartNew();
            CatalogSweepSummary? summary = null;
            Exception? error = null;
            _guard.Scanning = true;
            try
            {
                var folders = _worker.ArchiveFolders();
                var all = Candidates(folders);
                Throttle();   // die eine Drossel dieses Threads, einmal hier angelegt
                summary = StatsSweep.Run(store, _projectsDir, () => StatsSweep.Order(Volatile.Read(ref _first), all), folders, _ => { },
                                         _throttle, _worker.Pause, refresh.Token);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                _guard.Scanning = false;
                _hintDirty.Ran(summary?.Bytes);   // auch abgebrochen und nach einem Fehler: die nächste Gegenprobe liest neu
            }
            if (error is not null)
            {
                if (_guard.ShouldLog()) PostLog(true, StatsLog.Error(error.GetType().Name));
                if (StoreGuard.IsFailure(error)) _guard.StoreFailed(error, log: false);
                _guard.CloseAfterScan();
                return false;
            }
            _guard.CloseAfterScan();
            if (summary is { NewRefs: > 0 }) _refreshCounted = true;   // auch abgebrochen – festgeschriebene Antworten zeigt Live
            if (summary is not { Cancelled: false } done) return true;   // abgebrochen (Live, Schließen): die Bitte bleibt gemerkt
            CompletePass();   // wie nach einem fertigen Durchgang: Rest und Zählstand vergessen
            StandAfterPass(startedAt, onRequest: true);
            PostLog(false, StatsLog.Refresh(watch.ElapsedMilliseconds, done.NewRefs));
            return true;
        }
        finally
        {
            Interlocked.Exchange(ref _refreshCts, null)?.Dispose();   // hat es der UI-Thread genommen, gibt es ReleaseRetired frei
        }
    }

    /// <summary>Ein Durchgang ist fertig (regulär nach CompletePass, auf Bitte an seinem Ende; Kopf, „Stand“): <paramref name="startedAt"/>
    /// = sein Beginn. Die gemerkte Bitte ist erledigt, wenn er
    /// nicht vor ihr begann (ein Bitte-Durchgang immer; StatsRefreshPending.PassFinished), der Stand trägt diesen Beginn.</summary>
    private void StandAfterPass(DateTimeOffset startedAt, bool onRequest)
    {
        _refreshPending.PassFinished(startedAt, onRequest);
        WriteStand(startedAt, DateTimeOffset.UtcNow, complete: !_firstPass);
    }

    /// <summary>stats-stand.json schreiben (Kopf, „Stand“); ein Fehler schreibt beim ersten Mal je Typ eine Zeile. Wirft nie.</summary>
    private void WriteStand(DateTimeOffset? startedAt, DateTimeOffset? finishedAt, bool complete)
    {
        string? failure;
        try
        {
            if (StatsStandFile.Write(_standPath, StatsStandFile.Build(startedAt, finishedAt, complete, _catalog), out failure)) return;
        }
        catch (Exception ex)
        {
            failure = ex.GetType().Name;
        }
        if (_standFailuresLogged.Add(failure ?? "")) PostLog(true, StatsLog.StandFailed(failure));
    }
}
