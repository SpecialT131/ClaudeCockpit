// ArchiveService.cs – Archivdienst im Hintergrund: Thread, Priorität und Protokoll um ArchiveWorker
// Stand: 2026-12-04
using System.Collections.Concurrent;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.App.Hosting;

internal sealed class ArchiveService : IDisposable, IArchiveWindowSource, IArchiveWindowActions
{
    private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(2);

    private readonly ArchiveWorker _worker;
    private readonly FileLog _log;
    private readonly ConcurrentQueue<Action> _outbox = new();
    private readonly Lock _startGate = new();
    private Thread? _thread;
    private int _draining;
    private int _statusPending;
    private int _disposed;

    /// <param name="projectsDir">Claudes Ordner <c>projects</c> (<see cref="ClaudeHome.ProjectsDir"/>); null = keine Übernahme.</param>
    /// <param name="defaultFolder">Standardort aus <c>StartupState.ArchiveDefaultFolder</c>.</param>
    /// <param name="autoDefault">Standardort nach der Platzprüfung selbst einrichten.</param>
    /// <param name="defaultFreeBytes">Freier Platz am Standardort aus <c>--cockpit-archive-default-free</c>
    /// (<c>StartupState.ArchiveDefaultFreeBytes</c>); null = gemessen.</param>
    /// <param name="sourceOption">Wert von <c>--cockpit-archive-source</c>, null ohne Option.</param>
    public ArchiveService(Func<CockpitConfig> config, string? projectsDir, FileLog log, TimeProvider time, string defaultFolder,
        bool autoDefault, long? defaultFreeBytes, string? sourceOption = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultFolder);
        _log = log ?? throw new ArgumentNullException(nameof(log));
        // Auch mit eigener Quelle bleibt Claudes eigentlicher Ordner tabu (dort legt das Cockpit nie etwas an).
        var roots = new[] { projectsDir, ClaudeHome.ProjectsDir(null, Environment.GetEnvironmentVariable) }
            .OfType<string>()
            .Select(ClaudeHome.RootOf)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        ClaudeRoots = roots;
        DefaultFolder = defaultFolder;
        Func<string, long?>? defaultFree = defaultFreeBytes is { } b ? _ => b : null;
        _worker = new ArchiveWorker(config(), projectsDir, sourceOption, roots, defaultFolder, PostLog, time,
            autoDefault: autoDefault, defaultFree: defaultFree);
        _worker.StatusChanged += OnWorkerStatus;
    }

    /// <summary>Claudes Ordner.</summary>
    public IReadOnlyList<string> ClaudeRoots { get; }

    /// <summary>Standardort <c>%LOCALAPPDATA%\ClaudeCockpit\archiv</c> bzw. der Ordner von <c>--cockpit-archive-default</c>.</summary>
    public string DefaultFolder { get; }

    /// <summary>Richtet der Dienst den Standardort ein, sobald der Platz reicht?</summary>
    public bool SetsUpDefault => _worker.SetsUpDefault;

    /// <summary>Sitzungen, die dieses Cockpit gerade als lebend kennt, für das Packen; ohne Sperre.</summary>
    public Func<IReadOnlyCollection<string>>? LiveSessions
    {
        get => _worker.LiveSessions;
        init => _worker.LiveSessions = value;
    }

    public ArchiveStatus Status => _worker.Status;

    /// <summary>Neuer Stand; auf einem Thread des Thread-Pools (normale Priorität), der jeweils neueste.</summary>
    public event Action<ArchiveStatus>? StatusChanged;

    public IReadOnlyList<ArchiveIndex> LiveIndexes => _worker.LiveIndexes;

    public void Start()
    {
        lock (_startGate)
        {
            if (_thread is not null || Volatile.Read(ref _disposed) != 0) return;
            _thread = LowPriorityThread.Start("Archiv", _worker.Run, text => PostLog(ArchiveLogLevel.Warn, text));
        }
    }

    public void RequestSync() => _worker.RequestSync();

    public void ApplyConfig(CockpitConfig c) => _worker.ApplyConfig(c);

    /// <summary>Wartet auf den Arbeits-Thread – nie auf dem UI-Thread aufrufen.</summary>
    public PackPreview Preview(DateOnly from, DateOnly to) => _worker.Preview(from, to);

    public Task<IReadOnlyList<PackResult>> PackAsync(DateOnly from, DateOnly to) => _worker.PackAsync(from, to);

    public void CancelPack() => _worker.CancelPack();

    public Task<ArchiveMoveResult> MoveAsync(string from, string to, CancellationToken ct = default) => _worker.MoveAsync(from, to, ct);

    public Task<PackedArchive> OpenPackedAsync(string zipPath, CancellationToken ct = default) => _worker.OpenPackedAsync(zipPath, ct);

    public void RequestRebuild() => _worker.RequestRebuild();

    /// <summary>Bricht ab, ohne zu warten (Beginn des Schließens).</summary>
    public void Stop() => _worker.Stop();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _worker.Stop();
        Thread? thread;
        lock (_startGate) thread = _thread;
        var ended = thread is null || thread.Join(DisposeWait);
        _worker.CancelWaiting();
        if (!ended)
        {
            _log.Warn("Archiv: Dienst nach 2 s noch nicht beendet; er endet mit dem Prozess.");
            return;   // der Thread benutzt die Wartegriffe des Workers noch
        }
        // die letzten Zeilen (etwa „Übernahme unterbrochen“) noch vor dem Prozessende schreiben.
        if (Interlocked.CompareExchange(ref _draining, 1, 0) == 0) Drain();
        _worker.Dispose();
    }

    // ── Ausgang auf normaler Priorität ─────────────────────────────────────────────────────────────────

    private void PostLog(ArchiveLogLevel level, string text) => Post(() =>
    {
        switch (level)
        {
            case ArchiveLogLevel.Error:
                _log.Error(text);
                break;
            case ArchiveLogLevel.Warn:
                _log.Warn(text);
                break;
            default:
                _log.Info(text);
                break;
        }
    });

    // Nur der neueste Stand zählt: ein ausstehender Versand genügt.
    private void OnWorkerStatus(ArchiveStatus _)
    {
        if (Interlocked.Exchange(ref _statusPending, 1) != 0) return;
        Post(() =>
        {
            Volatile.Write(ref _statusPending, 0);
            StatusChanged?.Invoke(_worker.Status);
        });
    }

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
                        _log.Warn($"Archiv: Ausgang gescheitert ({e.GetType().Name}).");
                    }
                    catch (Exception)
                    {
                        // Protokoll selbst gescheitert: nichts mehr zu tun.
                    }
                }
            }
            Volatile.Write(ref _draining, 0);
            // Kam zwischen dem letzten TryDequeue und dem Zurücksetzen noch etwas, übernimmt dieser Durchlauf es.
            if (_outbox.IsEmpty || Interlocked.CompareExchange(ref _draining, 1, 0) != 0) return;
        }
    }
}
