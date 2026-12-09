// CockpitStatusWatcher.cs – beobachtet in der Zentrale den Ordner der Statusdateien und liest sie bei Änderung neu; wartet
//                           auf das Ende der Prozesse der gelesenen Cockpits
// Stand: 2026-11-20
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Logging;

namespace ClaudeCockpit.App.Hosting;

internal sealed class CockpitStatusWatcher : IDisposable
{
    /// <summary>Entprellung: so lange nach dem letzten Ereignis wird gelesen.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private const long StartToleranceMs = 1000;   // wie CockpitStatusStore.IsAlive

    private readonly string _folder;
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly string _prefix;
    private readonly DispatcherTimer _timer;
    private readonly FailureLogGate _failures = new();
    private readonly Lock _exitGate = new();
    private readonly Dictionary<(int Pid, long Started), Process> _exits = [];   // unter _exitGate
    private bool _exitsClosed;                                                  // unter _exitGate
    private FileSystemWatcher? _watcher;
    private bool _disposed;
    private bool _reading;   // nur UI-Thread: ein Lesen läuft
    private bool _again;     // nur UI-Thread: danach noch einmal

    public CockpitStatusWatcher(string folder, Dispatcher dispatcher, FileLog log, string logPrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = folder;
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _prefix = logPrefix ?? "";
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = Debounce };
        _timer.Tick += OnTick;
    }

    /// <summary>Gelesene lebende Statusdateien (UI-Thread).</summary>
    public event Action<IReadOnlyList<CockpitStatus>>? Changed;

    /// <summary>Ordner und Watcher im Hintergrund einrichten, dann einmal lesen (Kopf). Nur UI-Thread; kehrt sofort zurück.</summary>
    public void Start()
    {
        _dispatcher.VerifyAccess();
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var folder = _folder;
            var watcher = await Task.Run(() => CreateWatcher(folder));
            if (_disposed)
            {
                watcher.Dispose();
                return;
            }
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or System.Security.SecurityException or PlatformNotSupportedException)
        {
            _log.Warn($"{_prefix}Statusdateien werden nicht beobachtet ({ex.GetType().Name}); nur der Takt liest sie.");
        }
        if (!_disposed) Refresh();
    }

    /// <summary>Thread-Pool: Ordner anlegen und den Watcher einrichten (Ereignisse gehen nur über den Dispatcher).</summary>
    private FileSystemWatcher CreateWatcher(string folder)
    {
        Directory.CreateDirectory(folder);
        var watcher = new FileSystemWatcher(folder, "*.json")
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            IncludeSubdirectories = false,
        };
        try
        {
            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Renamed += OnRenamed;
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
    }

    /// <summary>Jetzt lesen (Rückfall-Takt, Wiederherstellen, „Aktualisieren“). Nur UI-Thread.</summary>
    public void Refresh()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _timer.Stop();
        _ = ReadAsync();
    }

    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _watcher?.Dispose();
        _watcher = null;
        List<Process> waiting;
        lock (_exitGate)
        {
            _exitsClosed = true;
            waiting = [.. _exits.Values];
            _exits.Clear();
        }
        foreach (var process in waiting) Release(process);
    }

    // Threadpool: nur den Zeitgeber auf dem UI-Thread (neu) starten.
    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        if (CockpitStatusPaths.TryParseFileName(e.Name, out _, out _)) Poke();
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (CockpitStatusPaths.TryParseFileName(e.Name, out _, out _) || CockpitStatusPaths.TryParseFileName(e.OldName, out _, out _))
            Poke();
    }

    private void OnError(object sender, ErrorEventArgs e) => Poke();

    private void Poke()
    {
        try
        {
            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed) return;
                _timer.Stop();
                _timer.Start();
            }));
        }
        catch (Exception)
        {
            // Dispatcher beendet: nichts mehr zu tun
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        if (!_disposed) _ = ReadAsync();
    }

    /// <summary>Ein Lesen im Thread-Pool (danach das Warten auf die Prozesse); läuft schon eins, genau ein weiteres danach.
    /// UI-Thread; wirft nie.</summary>
    private async Task ReadAsync()
    {
        if (_reading)
        {
            _again = true;
            return;
        }
        _reading = true;
        try
        {
            do
            {
                _again = false;
                var folder = _folder;
                IReadOnlyList<CockpitStatus>? read = null;
                try
                {
                    read = await Task.Run(() =>
                    {
                        var all = CockpitStatusStore.ReadAll(folder, CockpitStatusStore.IsAlive, deleteDead: true);
                        WatchExits(all);
                        return all;
                    });
                }
                catch (Exception ex)
                {
                    if (_failures.ShouldLog()) _log.Warn($"{_prefix}Statusdateien nicht lesbar ({ex.GetType().Name}).");
                }
                if (_disposed) return;
                if (read is not null) Changed?.Invoke(read);
            }
            while (_again && !_disposed);
        }
        finally
        {
            _reading = false;
        }
    }

    // ── Prozessende ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Thread-Pool: Warten auf die gelesenen Cockpits nachführen (CockpitExitTargets).</summary>
    private void WatchExits(IReadOnlyList<CockpitStatus> read)
    {
        var wanted = CockpitExitTargets.Of(read);
        IReadOnlyList<(int Pid, long Started)> add;
        var drop = new List<Process>();
        lock (_exitGate)
        {
            if (_exitsClosed) return;
            var (toAdd, toRemove) = CockpitExitTargets.Diff(_exits.Keys, wanted);
            foreach (var key in toRemove)
            {
                drop.Add(_exits[key]);
                _exits.Remove(key);
            }
            add = toAdd;
        }
        foreach (var process in drop) Release(process);
        foreach (var key in add)
        {
            if (Open(key) is not { } process) continue;
            var keep = false;
            lock (_exitGate)
            {
                if (!_exitsClosed && !_exits.ContainsKey(key))
                {
                    _exits[key] = process;
                    keep = true;
                }
            }
            if (!keep)
            {
                Release(process);
                continue;
            }
            if (HasExited(process)) OnExited(key);   // vor dem Einrichten schon beendet
        }
    }

    /// <summary>Prozess öffnen und auf sein Ende warten, nur mit passender Startzeit (± 1 s); sonst null.</summary>
    private Process? Open((int Pid, long Started) key)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(key.Pid);
            var started = new DateTimeOffset(process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
            if (Math.Abs(started - key.Started) > StartToleranceMs)
            {
                process.Dispose();
                return null;   // die Nummer gehört einem anderen Prozess (die Datei ist tot, ReadAll entfernt sie)
            }
            process.Exited += (_, _) => OnExited(key);
            process.EnableRaisingEvents = true;
            return process;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            process?.Dispose();
            return null;   // schon beendet oder nicht zugänglich: das nächste Lesen sieht es
        }
    }

    /// <summary>Thread-Pool: Ein Cockpit ist beendet – nicht mehr warten, entprellt neu lesen.</summary>
    private void OnExited((int Pid, long Started) key)
    {
        Process? process;
        lock (_exitGate)
        {
            if (!_exits.Remove(key, out process)) process = null;
        }
        if (process is not null) Release(process);
        Poke();
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return true;
        }
    }

    private static void Release(Process process)
    {
        try
        {
            process.EnableRaisingEvents = false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // schon beendet oder freigegeben
        }
        process.Dispose();
    }
}
