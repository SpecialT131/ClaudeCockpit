// SessionSwitchScanWorker.cs – Ordnerprüfung, Suche nach dem Lader und routine.json der Wechsel-Automatik im Hintergrund
// Stand: 2026-12-21
using System.IO;
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.SessionSwitch;

namespace ClaudeCockpit.App.Hosting;

internal sealed class SessionSwitchScanWorker : IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly Action<string>? _warn;
    private readonly FailureLogGate _routineFailures = new();   // nur der Thread (Run)
    private (string Project, string Folder)? _pendingScan;
    private ClearLoaderInputs? _pendingLoader;
    private (RoutineFileWriter Writer, RoutineRequest Request)? _pendingRoutine;
    private bool _disposed;
    private Thread? _thread;
    private HandoverScanResult? _latestScan;
    private string? _loaderSource;

    /// <param name="warn">Warnungen des Threads (nur einreihen, nie Pfade); darf null sein.</param>
    public SessionSwitchScanWorker(Action<string>? warn = null) => _warn = warn;

    /// <summary>Jüngstes fertiges Ergebnis der Ordnerprüfung; null, solange noch keines vorliegt.</summary>
    public HandoverScanResult? LatestScan => Volatile.Read(ref _latestScan);

    /// <summary>„local“, „project“, „user“ oder „none“ nach der Suche; null, solange nicht gesucht wurde.</summary>
    public string? LoaderSource => Volatile.Read(ref _loaderSource);

    /// <summary>Beauftragt die Prüfung des Berichtsordners; ein wartender Auftrag wird ersetzt.</summary>
    public void RequestScan(string projectPath, string folder)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _pendingScan = (projectPath ?? "", folder ?? "");
            EnsureThread();
        }
        _wake.Release();
    }

    /// <summary>Beauftragt die Suche nach einem SessionStart-Hook für <c>/clear</c>; ein wartender Auftrag wird ersetzt.</summary>
    public void RequestLoaderSearch(ClearLoaderInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        lock (_gate)
        {
            if (_disposed) return;
            _pendingLoader = inputs;
            EnsureThread();
        }
        _wake.Release();
    }

    /// <summary>Beauftragt das Schreiben der <c>routine.json</c>: Der Thread ruft
    /// <see cref="RoutineFileWriter.WriteIfNeeded"/>; ein wartender Auftrag wird ersetzt (der neueste gewinnt).</summary>
    public void RequestRoutineWrite(RoutineFileWriter writer, RoutineRequest request)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_disposed) return;
            _pendingRoutine = (writer, request);
            EnsureThread();
        }
        _wake.Release();
    }

    private void EnsureThread() =>
        _thread ??= LowPriorityThread.Start("Sitzungswechsel-Prüfung", Run, text => _warn?.Invoke(text)); // de: Protokoll

    private void Run()
    {
        while (true)
        {
            try { _wake.Wait(); }
            catch (ObjectDisposedException) { return; }
            (string Project, string Folder)? scan;
            ClearLoaderInputs? loader;
            (RoutineFileWriter Writer, RoutineRequest Request)? routine;
            lock (_gate)
            {
                if (_disposed) return;
                scan = _pendingScan;
                loader = _pendingLoader;
                routine = _pendingRoutine;
                _pendingScan = null;
                _pendingLoader = null;
                _pendingRoutine = null;
            }
            if (routine is { } job)
            {
                try
                {
                    job.Writer.WriteIfNeeded(job.Request);
                }
                catch (Exception ex)
                {
                    if (_routineFailures.ShouldLog())
                        _warn?.Invoke($"Übergabe-Routine: routine.json nicht geschrieben ({ex.GetType().Name}, {_routineFailures.Count}. Fehler)."); // de: Protokoll
                }
            }
            try
            {
                if (scan is { } s)
                    Volatile.Write(ref _latestScan,
                        HandoverFolderScan.Run(s.Project, s.Folder, ArchiveFolderChoice.IsNetworkDrive, DateTimeOffset.Now));
                if (loader is not null)
                    Volatile.Write(ref _loaderSource, ClearLoaderSearch.Find(loader, ReadFile) ?? "none");
            }
            catch (Exception ex)
            {
                _warn?.Invoke($"Sitzungswechsel: Prüfung im Hintergrund gescheitert ({ex.GetType().Name})."); // de: Protokoll
            }
        }
    }

    private static string? ReadFile(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _wake.Release();   // der Thread sieht _disposed und endet; das Semaphor bleibt für ihn gültig (kein Dispose)
    }
}
