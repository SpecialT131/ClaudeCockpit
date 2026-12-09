// HookPeerProbe.cs – Absenderprobe des HookServers unter Windows: Prozess der Hook-Verbindung (GetExtendedTcpTable) und
//                    Zugehörigkeit zum Baum des Claude-Prozesses in der eigenen ConPTY (Elternkette)
// Stand: 2026-12-06
using System.Diagnostics;
using System.Globalization;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Pty.Native;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.App.Hosting;

internal sealed class HookPeerProbe(FileLog log) : IDisposable
{
    private const double SlowMs = 50;
    private const long SlowLogIntervalMs = 60_000;

    private readonly Lock _rootGate = new();
    private SafeProcessHandle? _rootHandle;   // unter _rootGate
    private int _root;                        // 0 = keine Wurzel; Volatile
    private int _disposed;                    // 1 nach Dispose; Volatile

    private readonly Lock _statsGate = new();
    private int _count;                       // unter _statsGate
    private double _maxMs;                    // unter _statsGate
    private long _lastSlowLog = long.MinValue;  // unter _statsGate (Environment.TickCount64)
    private readonly FailureLogGate _failures = new();   // unter _statsGate (nicht threadsicher)

    /// <summary>Zahl der Proben und ihr Höchstwert in Millisekunden.</summary>
    public (int Count, double MaxMs) Stats
    {
        get { lock (_statsGate) return (_count, _maxMs); }
    }

    /// <summary>Neue Wurzel <paramref name="pid"/> (Kindprozess der ConPTY): alten Griff schließen, neuen öffnen. Wirft
    /// nie; nach Dispose wirkungslos.</summary>
    public void SetRoot(int pid)
    {
        if (pid <= 0 || Volatile.Read(ref _disposed) != 0) return;
        var handle = ProcessNetwork.OpenForQuery(pid);
        SafeProcessHandle? old;
        lock (_rootGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                old = handle;   // zu spät: den neuen Griff gleich wieder schließen
            }
            else
            {
                old = _rootHandle;
                _rootHandle = handle;
                Volatile.Write(ref _root, pid);
            }
        }
        old?.Dispose();
        if (handle is null && Volatile.Read(ref _disposed) == 0)
            log.Warn($"Absenderprobe: Prozess {pid} nicht geöffnet; seine Nummer kann neu vergeben werden.");
    }

    /// <summary>Absender der Verbindung <paramref name="connection"/> (HookPeerRules.Resolve) und ggf. die Warnung, die der
    /// HookServer nach der 200 schreibt (Kopf, „Protokoll“); thread-sicher, wirft nie, schreibt nichts.</summary>
    public HookProbeResult Probe(HookConnection connection)
    {
        if (Volatile.Read(ref _disposed) != 0) return new HookProbeResult(HookPeer.Unknown);
        var start = Stopwatch.GetTimestamp();
        HookPeer peer;
        Exception? failure = null;
        try
        {
            peer = HookPeerRules.Resolve(ProcessNetwork.ReadTcpTable(), connection, Volatile.Read(ref _root),
                                         ProcessNetwork.ReadParents, ProcessNetwork.CreatedUtcTicks);
        }
        catch (Exception ex)
        {
            peer = HookPeer.Unknown;
            failure = ex;
        }
        string? warning = null;
        try
        {
            warning = Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds, failure);
        }
        catch (Exception)
        {
            // Zähler und Warnung dürfen den Hook nie aufhalten.
        }
        return new HookProbeResult(peer, warning);
    }

    /// <summary>Gehört <paramref name="pid"/> jetzt zum Baum der Wurzel? Neu berechnet (Prozessliste), nur für die
    /// seltene Warnung bei einem Widerspruch (HookSession); null = keine Wurzel oder Prozessliste gescheitert (dieselben
    /// Regeln wie Resolve: HookPeerRules.IsInTree über die Liste). <paramref name="maxDepth"/> wie bei der Route der
    /// Verbindung. Wirft nie.</summary>
    public bool? InOwnTree(int pid, int maxDepth = HookPeerRules.MaxDepth)
    {
        try
        {
            var root = Volatile.Read(ref _root);
            if (root <= 0) return null;
            if (pid == root) return true;
            return HookPeerRules.IsInTree(pid, root, ProcessNetwork.ReadParents(), ProcessNetwork.CreatedUtcTicks, maxDepth);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        SafeProcessHandle? handle;
        lock (_rootGate)
        {
            handle = _rootHandle;
            _rootHandle = null;
        }
        handle?.Dispose();
    }

    /// <summary>Zählt die Probe und gibt die Warnung zurück, die nach der Drosselung ins Protokoll soll; null = keine.</summary>
    private string? Record(double ms, Exception? failure)
    {
        string? line = null;
        lock (_statsGate)
        {
            _count++;
            if (ms > _maxMs) _maxMs = ms;
            if (failure is not null && _failures.ShouldLog())
            {
                line = _failures.Count == 1
                    ? $"Absenderprobe fehlgeschlagen ({failure.GetType().Name})."
                    : string.Create(CultureInfo.InvariantCulture,
                        $"Absenderprobe fehlgeschlagen ({failure.GetType().Name}; {_failures.Count}. Fehler).");   // de: Protokoll
            }
            else if (ms > SlowMs)
            {
                var now = Environment.TickCount64;
                if (_lastSlowLog == long.MinValue || now - _lastSlowLog >= SlowLogIntervalMs)
                {
                    _lastSlowLog = now;
                    line = string.Create(CultureInfo.InvariantCulture, $"Absenderprobe dauerte {ms:0} ms.");
                }
            }
        }
        return line;   // schreibt der HookServer nach der 200 (Kopf, „Protokoll“)
    }
}
