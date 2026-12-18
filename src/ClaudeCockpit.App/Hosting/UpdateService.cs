// UpdateService.cs – Dienst der Update-Funktion: Hintergrund-Thread, der UpdateChecker.Run taktet
// Zweck: Setup, Installed, State, Self, View mit Fakten, OpenablePage, Changed nur bei echter Änderung. Je Prozess (Cockpit bzw. Zentrale) ein Dienst. Der Thread „Update“ (LowPriorityThread)
//        läuft in einer Schleife mit _wake.Wait(60 s); je Runde: Stand lesen und normalisieren (nur für die Ansicht, der Dienst
//        schreibt state.json nie selbst; nur UpdateChecker.Run schreibt), bei Änderung Changed; dann Run(Manual), wenn
//        „Jetzt prüfen“ angefordert ist, sonst Run(Auto), wenn UpdateSchedule.IsDue oder das erste Aufräumen dieses Prozesses
//        fällig ist (≥ 2 min nach dem Start; Run räumt beim ersten Gang selbst auf). Während Run ist Checking gesetzt; es wird
//        im finally zurückgesetzt, danach Changed. Notice (Ready/Untrusted) geht weiter. UpdateHttp gehört dem Thread.
//        Ein Dateiwächter auf den Ordner (Filter state.json) weckt nur die Schleife.
// Stand: 2026-12-17
using System.Collections.Concurrent;
using System.IO;
using System.Text.RegularExpressions;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.App.Hosting;

internal sealed partial class UpdateService : IDisposable
{
    private const string ThreadName = "Update";
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DisposeWait = TimeSpan.FromMilliseconds(300);

    private readonly UpdateSetup _setup;
    private readonly UpdateVersion _installed;
    private readonly Func<bool> _autoCheck;
    private readonly FileLog _log;
    private readonly TimeProvider _time;
    private readonly DateTimeOffset _processStart;
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly CancellationTokenSource _cancel = new();
    private readonly Lock _gate = new();
    private readonly ConcurrentQueue<(bool Warn, string Text)> _outbox = new();

    private UpdateState _state = UpdateState.Empty;   // unter _gate
    private bool _checking;                           // unter _gate
    private bool _manualPending;                      // unter _gate
    private DateTimeOffset? _lastManual;              // unter _gate
    private volatile bool _started;
    private volatile bool _failed;
    private volatile bool _stopping;
    private int _disposed;
    private int _draining;
    private Thread? _thread;
    private UpdateHttp? _http;
    private UpdateChecker? _checker;
    private FileSystemWatcher? _watcher;
    private bool _firstRunDone;                       // nur Thread
    private DateTimeOffset _autoPausedUntil = DateTimeOffset.MinValue;   // nur Thread

    public UpdateService(UpdateSetup setup, UpdateVersion installed, Func<bool> autoCheck, FileLog log,
        TimeProvider time, DateTimeOffset processStart)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(autoCheck);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(time);
        _setup = setup;
        _installed = installed;
        _autoCheck = autoCheck;
        _log = log;
        _time = time;
        _processStart = processStart;
    }

    /// <summary>Stand hat sich geändert, eine Prüfung begann oder endete. Beliebiger Thread.</summary>
    public event Action? Changed;

    /// <summary>Ein Hinweis ist neu (bereit oder nicht vertrauenswürdig). Beliebiger Thread.</summary>
    public event Action<UpdateNotice>? Notice;

    /// <summary>Entscheidet über die Prüfung dieses Prozesses (Optionen, Ort der Installation, Version) und legt den Dienst an.
    /// Nicht gestartet; wirft nie (ein Fehler gilt als „nicht installiert“, mit Warnung im Protokoll).</summary>
    public static UpdateService Create(LaunchOptions? options, Func<bool> autoCheck, FileLog log, DateTimeOffset processStart)
    {
        var installed = UpdateVersion.FromAssembly(typeof(UpdateService).Assembly.GetName().Version);
        UpdateSetup setup;
        try
        {
            setup = options is null
                ? new UpdateSetup(UpdateDisabledReason.TestOptions, null, [], null)   // ungültige Cockpit-Optionen: nie prüfen
                : UpdateSetup.Decide(options, Environment.ProcessPath, UpdateRegistry.InstallLocation,
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        }
        catch (Exception e)
        {
            log.Warn($"Update: Entscheidung über die Prüfung fehlgeschlagen ({e.GetType().Name}); keine Prüfung.");   // de: Protokoll
            setup = new UpdateSetup(UpdateDisabledReason.NotInstalled, null, [], null);
        }
        if (installed is null)
        {
            log.Warn("Update: installierte Version nicht lesbar; keine Prüfung.");   // de: Protokoll
            setup = new UpdateSetup(UpdateDisabledReason.NotInstalled, null, [], null);
        }
        log.Info(setup.Enabled
            ? $"Update: Prüfung eingerichtet ({(setup.Policy!.IsTestFeed ? "Prüfserver" : "GitHub")})."   // de: Protokoll
            : $"Update: keine Prüfung ({setup.Disabled}).");   // de: Protokoll
        return new UpdateService(setup, installed ?? default, autoCheck, log, TimeProvider.System, processStart);
    }

    /// <summary>Einrichtung (Pfade, Richtlinie); nach einem Fehler beim Start als „nicht installiert“.</summary>
    public UpdateSetup Setup => _failed ? _setup with { Disabled = UpdateDisabledReason.NotInstalled } : _setup;

    /// <summary>Installierte Version dieses Prozesses.</summary>
    public UpdateVersion Installed => _installed;

    /// <summary>Zuletzt gelesener und normalisierter Stand (threadsicher; vor dem ersten Lesen leer).</summary>
    public UpdateState State
    {
        get
        {
            lock (_gate)
                return _state;
        }
    }

    /// <summary>Dieser Prozess (Pid und Startzeit in Unix-ms), wie in state.json und in den Statusdateien.</summary>
    public UpdateProcessRef Self => new(Environment.ProcessId, _processStart.ToUnixTimeMilliseconds());

    /// <summary>Ansicht für die Seite (threadsicher); <paramref name="facts"/> nur bei offenem Dialog.</summary>
    public UpdateView View(bool autoCheck, UpdateDialogFacts? facts = null)
    {
        UpdateState state;
        bool checking;
        bool canNow;
        var setup = _failed ? _setup with { Disabled = UpdateDisabledReason.NotInstalled } : _setup;
        lock (_gate)
        {
            state = _state;
            checking = _checking || _manualPending;
            canNow = _started && !checking && UpdateSchedule.CanCheckNow(_time.GetUtcNow(), _lastManual);
        }
        return UpdateView.Build(setup, _installed, state, checking, autoCheck, canNow, facts);
    }

    /// <summary>Das bereite Angebot; nur bei Phase Ready (threadsicher).</summary>
    public UpdateOfferInfo? ReadyOffer
    {
        get
        {
            lock (_gate)
                return _state.Phase == UpdatePhase.Ready ? _state.Offer : null;
        }
    }

    /// <summary>Die Seite <paramref name="page"/> (Neuerungen eines Ergebnisses), wenn die Richtlinie sie erlaubt; sonst null.</summary>
    public Uri? OpenablePage(Uri? page) =>
        page is not null && !_failed && _setup.Policy is { } policy && policy.AllowsReleasePage(page) ? page : null;

    /// <summary>Die Seite der Release-Notizen zum bereiten Angebot, wenn die Richtlinie sie erlaubt; sonst null. Nie eine
    /// Adresse von der Seite.</summary>
    public Uri? OpenableReleasePage
    {
        get
        {
            var page = ReadyOffer?.ReleasePage;
            return page is not null && !_failed && _setup.Policy is { } policy && policy.AllowsReleasePage(page) ? page : null;
        }
    }

    /// <summary>Startet den Thread und den Dateiwächter; nur bei <c>setup.Enabled</c>. Wirft nie.</summary>
    public void Start()
    {
        if (!_setup.Enabled || _thread is not null || Volatile.Read(ref _disposed) != 0) return;
        try
        {
            var paths = _setup.Paths!;
            Directory.CreateDirectory(paths.Folder);
            _http = new UpdateHttp(_setup.Policy!, _installed);
            var self = new UpdateDownloader(Environment.ProcessId, _processStart.ToUnixTimeMilliseconds());
            _checker = new UpdateChecker(_setup, _installed, _http, _time, self, CockpitStatusStore.IsAlive,
                text => Post(false, text), text => Post(true, text));
            StartWatcher(paths);
            _started = true;
            _thread = LowPriorityThread.Start(ThreadName, Loop, text => Post(true, text));
        }
        catch (Exception e)
        {
            _started = false;
            _failed = true;
            try { _watcher?.Dispose(); } catch (Exception) { }
            _watcher = null;
            try { _http?.Dispose(); } catch (Exception) { }
            _http = null;
            _log.Warn($"Update: Dienst nicht gestartet ({e.GetType().Name}: {Clean(e.Message)}); keine Prüfung.");   // de: Protokoll
            RaiseChanged();
        }
    }

    /// <summary>„Jetzt prüfen“. false: höchstens einmal je Minute (UpdateSchedule.CanCheckNow) oder eine Prüfung läuft.</summary>
    public bool CheckNow()
    {
        if (!_started || _stopping) return false;
        lock (_gate)
        {
            if (_checking || _manualPending) return false;
            var now = _time.GetUtcNow();
            if (!UpdateSchedule.CanCheckNow(now, _lastManual)) return false;
            _lastManual = now;
            _manualPending = true;
        }
        Wake();
        return true;
    }

    /// <summary>Stand neu lesen (Aktivieren, Konfiguration). Weckt nur die Schleife.</summary>
    public void Refresh()
    {
        if (_started && !_stopping) Wake();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopping = true;
        try { _cancel.Cancel(); } catch (Exception) { }
        try { _watcher?.Dispose(); } catch (Exception) { }
        try { _wake.Set(); } catch (Exception) { }
        var thread = _thread;
        var ended = thread is null || thread.Join(DisposeWait);
        if (!ended)
        {
            Post(true, "Update: Thread endet nicht rechtzeitig; er beendet sich allein.");   // de: Protokoll
            return;   // der Thread benutzt _wake und _cancel noch
        }
        try { _wake.Dispose(); } catch (Exception) { }
        try { _cancel.Dispose(); } catch (Exception) { }
    }

    // ── Thread ────────────────────────────────────────────────────────────────────────────────────────────

    private void StartWatcher(UpdatePaths paths)
    {
        try
        {
            var watcher = new FileSystemWatcher(paths.Folder, Path.GetFileName(paths.StateFile))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
            };
            watcher.Changed += (_, _) => Wake();
            watcher.Created += (_, _) => Wake();
            watcher.Deleted += (_, _) => Wake();
            watcher.Renamed += (_, _) => Wake();
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception e)
        {
            // Ohne Wächter genügt der Takt von 60 s; kein Grund, die Prüfung abzuschalten.
            _log.Warn($"Update: Dateiwächter nicht eingerichtet ({e.GetType().Name}).");   // de: Protokoll
        }
    }

    private void Wake()
    {
        if (_stopping) return;
        try { _wake.Set(); } catch (ObjectDisposedException) { }
    }

    private void Loop()
    {
        try
        {
            while (!_stopping)
            {
                _wake.Reset();
                try
                {
                    Round();
                }
                catch (OperationCanceledException) when (_stopping)
                {
                    break;
                }
                catch (Exception e)
                {
                    _autoPausedUntil = _time.GetUtcNow() + UpdateSchedule.RetryInterval;
                    Post(true, $"Update: Runde fehlgeschlagen ({e.GetType().Name}: {Clean(e.Message)}); die Schleife läuft weiter.");   // de: Protokoll
                }
                if (_stopping) break;
                try
                {
                    _wake.Wait(TickInterval);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }
        finally
        {
            try { _http?.Dispose(); } catch (Exception) { }
        }
    }

    private void Round()
    {
        var (state, readOnly) = ReadState();
        var now = _time.GetUtcNow();
        bool manual;
        lock (_gate) manual = _manualPending;

        if (manual)
        {
            RunChecked(UpdateRunKind.Manual);
            return;
        }
        if (readOnly || now < _autoPausedUntil) return;   // höhere Fassung oder nicht lesbar: der Kern prüft dort nie
        var autoCheck = _autoCheck();
        var firstCleanUp = !_firstRunDone && now >= _processStart + UpdateSchedule.FirstDelay;
        if (UpdateSchedule.IsDue(now, _processStart, state.LastCheck, autoCheck) || firstCleanUp)
            RunChecked(UpdateRunKind.Auto);
    }

    /// <summary>Liest den Stand und normalisiert ihn (nur für die Ansicht; nichts wird geschrieben).</summary>
    private (UpdateState State, bool ReadOnly) ReadState()
    {
        var paths = _setup.Paths!;
        var read = UpdateStateStore.Read(paths);
        var state = UpdateStateStore.Normalize(read.State, _installed, CockpitStatusStore.IsAlive, File.Exists, paths, _time.GetUtcNow());
        bool changed;
        lock (_gate)
        {
            changed = UpdateStateChange.Differs(_state, state);   // eine neue Uhrzeit von lastInstall allein ist keine Änderung
            if (changed) _state = state;
        }
        if (changed) RaiseChanged();
        return (state, read.ReadOnly);
    }

    private void RunChecked(UpdateRunKind kind)
    {
        lock (_gate)
        {
            _checking = true;
            _manualPending = false;
        }
        RaiseChanged();
        UpdateRunResult? result = null;
        try
        {
            result = _checker!.Run(kind, _processStart, _autoCheck(), _cancel.Token);
        }
        finally
        {
            _firstRunDone = true;
            lock (_gate) _checking = false;
            try
            {
                if (!_stopping) ReadState();   // der Gang hat state.json womöglich geändert
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Post(true, $"Update: Stand nach der Prüfung nicht gelesen ({e.GetType().Name}).");   // de: Protokoll
            }
            RaiseChanged();
        }
        if (result?.Notice is { } notice)
        {
            try
            {
                Notice?.Invoke(notice);
            }
            catch (Exception e)
            {
                Post(true, $"Update: Hinweis nicht verarbeitet ({e.GetType().Name}).");   // de: Protokoll
            }
        }
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            Post(true, $"Update: Änderung nicht verarbeitet ({e.GetType().Name}).");   // de: Protokoll
        }
    }

    // ── Protokoll ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Reiht eine Protokollzeile ein; geschrieben wird auf dem Thread-Pool (Kopf: im Hintergrundmodus nur einreihen).</summary>
    private void Post(bool warn, string text)
    {
        _outbox.Enqueue((warn, text));
        if (Interlocked.Exchange(ref _draining, 1) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(static service => service.Drain(), this, preferLocal: false);
    }

    private void Drain()
    {
        while (true)
        {
            while (_outbox.TryDequeue(out var line))
            {
                if (line.Warn) _log.Warn(line.Text); else _log.Info(line.Text);
            }
            Volatile.Write(ref _draining, 0);
            if (_outbox.IsEmpty || Interlocked.Exchange(ref _draining, 1) != 0) return;
        }
    }

    [GeneratedRegex(@"\?\S*")]
    private static partial Regex QueryPart();

    /// <summary>Meldung einzeilig, ohne Abfrageteil einer Adresse, höchstens 200 Zeichen.</summary>
    private static string Clean(string? message)
    {
        var text = QueryPart().Replace(message ?? "", "").ReplaceLineEndings(" ").Trim();
        return text.Length <= 200 ? text : text[..200] + "…";
    }
}
