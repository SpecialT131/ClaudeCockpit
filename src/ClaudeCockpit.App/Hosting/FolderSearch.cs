// FolderSearch.cs – Ordnersuche des Hauptfensters: Dateiliste (git ls-files oder eigener Durchlauf), Namen sofort,
//                   Inhalt Datei für Datei im Hintergrund, Teilergebnisse an die Seite; eine Suche zur Zeit
// Stand: 2026-12-06
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App.Hosting;

internal sealed class FolderSearch : IDisposable
{
    private static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(SearchLimits.BatchIntervalMs);

    /// <summary>Eine Suche: ihre Kennung, ihr Abbruch, ihre Senke; Zähler nur auf ihrem Hintergrund-Thread.</summary>
    private sealed class Run(int id, string query, CancellationTokenSource cancel, IBridgeSink sink)
    {
        public int Id { get; } = id;
        public string Query { get; } = query;
        public CancellationTokenSource Cancel { get; } = cancel;   // nie freigegeben: ohne Zeitgeber hält sie nichts fest
        public IBridgeSink Sink { get; } = sink;
        public TimeSpan LastSent { get; set; }
        public int Hits { get; set; }
        public int Scanned { get; set; }
    }

    private readonly string? _checkedRoot;
    private readonly GitService _git;
    private readonly Func<string, bool> _isWorkfile;
    private readonly FileLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly RetryingLookup _rootFinal;                // Endpfad des Arbeitsordners, nur im Hintergrund
    private readonly SemaphoreSlim _runGate = new(1, 1);       // eine Suche zur Zeit
    private readonly Lock _failureLock = new();
    private readonly FailureLogGate _failures = new();          // unter _failureLock
    private CancellationTokenSource? _current;                 // UI-Thread
    private volatile bool _disposed;

    /// <param name="workingDirectory">Arbeitsordner der Sitzung, roh (StartupState); geht durch die Pfadregel.</param>
    /// <param name="git">Git-Anzeige des Hauptfensters (ls-files; null-Ergebnis → eigener Durchlauf).</param>
    /// <param name="isWorkfile">Workfile der Sitzung für einen geprüften Pfad (thread-sicher); ohne Hooks
    /// <c>_ =&gt; false</c>.</param>
    public FolderSearch(string workingDirectory, GitService git, Func<string, bool> isWorkfile, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(isWorkfile);
        ArgumentNullException.ThrowIfNull(log);
        _checkedRoot = UrlPolicy.CheckLocalPath(workingDirectory);   // nur Zeichenketten, kein Dateizugriff
        _git = git;
        _isWorkfile = isWorkfile;
        _log = log;
        _dispatcher = Dispatcher.CurrentDispatcher;                   // nur auf dem UI-Thread anlegen (MainWindow.OnLoaded)
        _rootFinal = new RetryingLookup(
            () => _checkedRoot is null ? null : FinalPath.OfDirectory(_checkedRoot), Clock,
            failed: n =>
            {
                if (n == 1)
                    _log.Warn("Ordnersuche: Endpfad des Arbeitsordners nicht bestimmbar; im Inhalt durchsucht werden nur " +
                              "Workfiles der Sitzung (neuer Versuch frühestens nach 10 s).");
            },
            recovered: () => _log.Info("Ordnersuche: Endpfad des Arbeitsordners wieder bestimmbar."));
    }

    /// <summary>
    /// Suche <paramref name="id"/> nach <paramref name="query"/> starten (bricht die laufende ab); <c>""</c> bricht nur
    /// ab. Antworten <c>search-results</c> an <paramref name="sink"/> (Senke der Seite, ForPage).
    /// </summary>
    public void Start(int id, string query, IBridgeSink sink)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(sink);
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        CancelCurrent();
        if (query.Length == 0) return;

        var cancel = new CancellationTokenSource();
        _current = cancel;
        var run = new Run(id, query, cancel, sink);
        Task<IReadOnlyList<string>?>? gitList = null;
        if (_checkedRoot is not null)
        {
            try
            {
                gitList = _git.ListFilesAsync(cancel.Token);   // UI-Thread (GitService prüft es); läuft im Hintergrund
            }
            catch (Exception ex)
            {
                LogFailure($"Ordnersuche {id}: git ls-files nicht gestartet", ex);   // de: Protokoll
            }
        }
        _ = Task.Run(() => RunAsync(run, gitList));
    }

    /// <summary>Laufende Suche abbrechen, ohne zu warten; danach tut Start nichts mehr (MainWindow.OnClosed).</summary>
    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        CancelCurrent();
    }

    // ------------------------------------------------------------------ Hintergrund

    private async Task RunAsync(Run run, Task<IReadOnlyList<string>?>? gitList)
    {
        var token = run.Cancel.Token;
        var watch = Stopwatch.StartNew();
        var search = new FolderSearchRun(run.Id, run.Query, _checkedRoot, _isWorkfile, Clock);
        var entered = false;
        try
        {
            await _runGate.WaitAsync(token).ConfigureAwait(false);
            entered = true;
            if (_checkedRoot is not { } root)
            {
                Send(run, search.Finish(HostTexts.SearchRootDenied, listTruncated: false));
                _log.Info($"Ordnersuche {run.Id}: Arbeitsordner gesperrt (Pfadregel).");
                return;
            }

            var fromGit = gitList is null ? null : await gitList.ConfigureAwait(false);
            // Durchlauf und Inhalt ausdrücklich im Thread-Pool: Die git-Liste endet über eine Fortsetzung auf dem
            // UI-Thread (GitService), dort darf nichts davon laufen.
            var files = await Task.Run(() => Scan(run, search, root, fromGit, token), token).ConfigureAwait(false);
            if (files is null) return;

            var wait = BatchInterval - (Clock() - run.LastSent);
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, token).ConfigureAwait(false);   // auch der letzte Batch hält ≤ 4/s
            Send(run, search.Finish(null, files.Truncated));
            _log.Info($"Ordnersuche {run.Id}: {files.Files.Count} Dateien ({(fromGit is not null ? "git" : "Durchlauf")}" +
                      $"{(files.Truncated ? ", gekürzt" : "")}), {run.Scanned} durchsucht, {run.Hits} Treffer, " +
                      $"{watch.ElapsedMilliseconds} ms.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _log.Info($"Ordnersuche {run.Id}: abgebrochen nach {watch.ElapsedMilliseconds} ms.");
        }
        catch (Exception ex)
        {
            LogFailure($"Ordnersuche {run.Id}: Fehler im Durchlauf", ex);   // de: Protokoll
            try
            {
                Send(run, search.Finish(HostTexts.SearchFailed, listTruncated: false));
            }
            catch (Exception sendEx)
            {
                LogFailure($"Ordnersuche {run.Id}: Fehler nicht gemeldet", sendEx);   // de: Protokoll
            }
        }
        finally
        {
            if (entered) _runGate.Release();
        }
    }

    /// <summary>Liste, Namen und Inhalt (Ablauf 4–5 des Kopfs; Thread-Pool). null = Arbeitsordner nicht lesbar (schon
    /// gemeldet).</summary>
    private FolderFiles? Scan(Run run, FolderSearchRun search, string root, IReadOnlyList<string>? fromGit, CancellationToken token)
    {
        var attributes = new FileAttributeCache();
        var files = fromGit is not null ? FolderWalk.FromGit(fromGit, root, attributes, token) : FolderWalk.List(root, attributes, token);
        if (files is null)
        {
            Send(run, search.Finish(HostTexts.SearchRootUnreadable, listTruncated: false));
            _log.Info($"Ordnersuche {run.Id}: Arbeitsordner nicht lesbar.");
            return null;
        }

        Send(run, search.MatchNames(files.Files));
        var rootFinal = files.Files.Count > 0 ? _rootFinal.Value : null;
        foreach (var file in files.Files)
        {
            if (search.Full) break;
            token.ThrowIfCancellationRequested();
            SearchBatch? batch;
            using (var content = FolderWalk.OpenContent(file, attributes.Of(file, token), FinalPath.Of, rootFinal, _isWorkfile))
                batch = search.ScanContent(file, content, token);
            if (batch is not null) Send(run, batch);
        }
        return files;
    }

    private static TimeSpan Clock() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    // ------------------------------------------------------------------ Senden (UI-Thread)

    /// <summary>Batch an die Seite: JSON hier (Hintergrund), gesendet nur, solange diese Suche aktuell ist (Kopf).</summary>
    private void Send(Run run, SearchBatch batch)
    {
        run.Hits += batch.Names.Count + batch.Content.Sum(hit => hit.Hits.Count);
        run.Scanned = batch.Scanned;
        run.LastSent = Clock();
        var json = HostMessages.SearchResults(batch);
        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                try
                {
                    if (_disposed || run.Cancel.IsCancellationRequested) return;   // noch aktuell? (Aufgabentabelle 6C)
                    run.Sink.Send(json);
                }
                catch (Exception ex)
                {
                    LogFailure($"Ordnersuche {run.Id}: Fehler auf dem UI-Thread", ex);   // de: Protokoll
                }
            }));
        }
        catch (Exception)
        {
            // Dispatcher beendet: nichts mehr zu tun
        }
    }

    // ------------------------------------------------------------------ Hilfen

    /// <summary>Laufende Suche abbrechen (UI-Thread); wirft nie. Der Abbruch beendet auch ihren git-Lauf.</summary>
    private void CancelCurrent()
    {
        var current = _current;
        _current = null;
        if (current is null) return;
        try
        {
            current.Cancel();
        }
        catch (AggregateException ex)
        {
            _log.Error($"Ordnersuche: Abbruch mit Fehler: {ex.GetType().Name}");
        }
    }

    /// <summary>Unerwarteter Fehler: Typ und Aufrufliste, die ersten drei und dann jeder hundertste.</summary>
    private void LogFailure(string what, Exception ex)
    {
        bool log;
        long count;
        lock (_failureLock)
        {
            log = _failures.ShouldLog();
            count = _failures.Count;
        }
        if (log)
            _log.Error($"{what} ({count}. Fehler): {ex.GetType().Name}\n{ex.StackTrace}");
    }
}
