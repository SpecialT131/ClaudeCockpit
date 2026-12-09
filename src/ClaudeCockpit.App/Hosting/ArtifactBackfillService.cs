// ArtifactBackfillService.cs – liest nach --continue/--resume die Artefakt-Aufrufe aus Claudes Protokollen nach
// Stand: 2026-12-05
using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.App.Hosting;

internal sealed class ArtifactBackfillService : IDisposable
{
    private const string ThreadName = "Artefakte"; // de: Protokoll
    private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(2);

    private readonly AgentTracker _tracker;
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly CancellationTokenSource _stop = new();
    private string? _started;          // zuletzt gestarteter Pfad (UI-Thread)
    private Thread? _thread;            // UI-Thread
    private volatile bool _running;
    private bool _disposed;

    public ArtifactBackfillService(AgentTracker tracker, Dispatcher dispatcher, FileLog log)
    {
        _tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Takt (UI-Thread): startet das Nachlesen, wenn ein fortgesetztes Hauptprotokoll noch nicht gelesen wurde. Wirft nie.</summary>
    public void Tick()
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (_disposed || _running || _stop.IsCancellationRequested) return;
            if (_tracker.ResumedTranscript is not { } path || string.Equals(path, _started, StringComparison.OrdinalIgnoreCase)) return;
            _started = path;
            _running = true;
            PostLog(false, "Artefakte: Nachlesen gestartet.");
            _thread = LowPriorityThread.Start(ThreadName, () => Run(path), text => PostLog(true, text));
        }
        catch (Exception ex)
        {
            _running = false;
            _log.Error($"Artefakte: Nachlesen nicht gestartet ({ex.GetType().Name})");
        }
    }

    /// <summary>Beginn des Schließens: abbrechen, ohne zu warten. Mehrfach aufrufbar.</summary>
    public void Stop()
    {
        _dispatcher.VerifyAccess();
        try { _stop.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Wartet höchstens 2 s auf den Thread. Wirft nie.</summary>
    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        Stop();
        _disposed = true;
        if (_thread is { } thread && !thread.Join(DisposeWait))
            _log.Warn("Artefakte: Nachlesen nach 2 s noch nicht beendet; es endet mit dem Prozess.");
    }

    // ── Thread „Artefakte“ ──────────────────────────────────────────────────────────────────────────────

    private void Run(string path)
    {
        try
        {
            var watch = Stopwatch.StartNew();
            var result = ArtifactTranscriptReader.Read(path, _stop.Token);
            if (_stop.IsCancellationRequested)
            {
                PostLog(false, "Artefakte: Nachlesen abgebrochen.");
                return;
            }
            _tracker.ApplyArtifactBackfill(result.Calls, result.Types);
            PostLog(false, string.Create(CultureInfo.InvariantCulture,
                $"Artefakte: Nachlesen fertig: {result.Calls.Count} Aufrufe aus {result.Files} Dateien in {watch.ElapsedMilliseconds} ms."));
        }
        catch (Exception ex)
        {
            PostLog(false, $"Artefakte: Nachlesen fehlgeschlagen ({ex.GetType().Name}).");
        }
        finally
        {
            _running = false;
        }
    }

    /// <summary>Ins Protokoll über den Thread-Pool (normale Priorität), nie vom Hintergrundthread aus.</summary>
    private void PostLog(bool warn, string text) =>
        ThreadPool.UnsafeQueueUserWorkItem(static item =>
        {
            try
            {
                if (item.Warn) item.Log.Warn(item.Text); else item.Log.Info(item.Text);
            }
            catch
            {
                // das Protokoll darf das Nachlesen nie stören
            }
        }, (Log: _log, Warn: warn, Text: text), preferLocal: false);
}
