// ConfigWatcher.cs – beobachtet %APPDATA%\ClaudeCockpit\config.json und lädt sie bei Änderung neu
// Stand: 2026-10-26
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.App.Hosting;

internal sealed class ConfigWatcher : IDisposable
{
    /// <summary>Entprellung: so lange nach dem letzten Ereignis wird neu geladen.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly string _path;
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly DispatcherTimer _timer;
    private FileSystemWatcher? _watcher;
    private bool _disposed;
    private int _loadNumber; // nur UI-Thread: Nummer der zuletzt angestoßenen Ladung

    public ConfigWatcher(string path, Dispatcher dispatcher, FileLog log)
    {
        _path = path;
        _dispatcher = dispatcher;
        _log = log;
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = Debounce };
        _timer.Tick += OnTick;
    }

    /// <summary>Neu geladene Konfiguration (UI-Thread).</summary>
    public event Action<ConfigLoadResult>? Changed;

    /// <summary>Legt den Ordner an und beginnt zu beobachten. Nur auf dem UI-Thread.</summary>
    public void Start()
    {
        _dispatcher.VerifyAccess();
        var folder = Path.GetDirectoryName(_path)!;
        try
        {
            Directory.CreateDirectory(folder);
            var watcher = new FileSystemWatcher(folder, Path.GetFileName(_path))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
            };
            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Renamed += OnFileEvent;
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
            _log.Info($"Konfiguration wird beobachtet: „{_path}“.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or System.Security.SecurityException or PlatformNotSupportedException)
        {
            _log.Warn($"Konfiguration kann nicht beobachtet werden ({ex.GetType().Name}: {ex.Message}); Änderungen wirken erst nach einem Neustart.");
        }
    }

    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _watcher?.Dispose();
        _watcher = null;
    }

    // Threadpool: nur den Zeitgeber auf dem UI-Thread (neu) starten.
    private void OnFileEvent(object sender, FileSystemEventArgs e) => _dispatcher.BeginInvoke(new Action(Restart));

    private void OnError(object sender, ErrorEventArgs e)
    {
        _log.Warn($"Beobachtung der Konfiguration meldet einen Fehler ({e.GetException().GetType().Name}); lade neu.");
        _dispatcher.BeginInvoke(new Action(Restart));
    }

    private void Restart()
    {
        if (_disposed) return;
        _timer.Stop();
        _timer.Start();
    }

    // async void als Ereignis-Handler: ConfigStore.Load wirft nie; die Fortsetzung läuft auf dem UI-Thread
    // (DispatcherSynchronizationContext des Zeitgebers).
    private async void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        if (_disposed) return;
        var number = ++_loadNumber;
        var path = _path;
        var result = await Task.Run(() => ConfigStore.Load(path));
        if (_disposed || number != _loadNumber) return; // beendet oder eine neuere Ladung ist unterwegs
        Changed?.Invoke(result);
    }
}
