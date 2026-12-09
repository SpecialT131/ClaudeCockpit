// GitService.cs – Git-Anzeige des Hauptfensters: liest den Stand des Repositorys mit den festen git-Aufrufen im
//                 Hintergrund, beobachtet das Repository und liefert den Diff gegen HEAD und die Dateiliste (ls-files)
// Stand: 2026-12-06
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.App.Hosting;

internal sealed class GitService : IAsyncDisposable
{
    /// <summary>Takt, solange ein Cockpit-Fenster aktiv ist.</summary>
    public static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(10);

    /// <summary>Entprellung der Beobachtung: Abgleich so lange nach dem letzten Ereignis …</summary>
    public static readonly TimeSpan EventDebounce = TimeSpan.FromMilliseconds(300);

    /// <summary>… spätestens so lange nach dem ersten unbearbeiteten (Abnahme 5.2.2: binnen 2 s).</summary>
    public static readonly TimeSpan EventMaxDelay = TimeSpan.FromSeconds(1);

    /// <summary>Neue FilesVersion: höchstens ein Abgleich in diesem Abstand.</summary>
    public static readonly TimeSpan FilesMinInterval = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(2);
    private const int ReadBlockBytes = 81920;   // Blockgröße beim Lesen von stdout (ToolProcessRunner, LimitedOutput)
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private enum RunOutcome { Exited, StartFailed, TimedOut, TooLarge }

    /// <summary>Ergebnis eines git-Laufs; <see cref="Stdout"/> nur bei <see cref="RunOutcome.Exited"/>.</summary>
    private sealed record GitRun(RunOutcome Outcome, int ExitCode, string Stdout, string? StartError)
    {
        public bool Ok => Outcome == RunOutcome.Exited && ExitCode == 0;
    }

    /// <summary>Programm und Repository des letzten Abgleichs im Zustand „ok“ (für Diff und ls-files).</summary>
    private sealed record OkContext(string Exe, GitLayout Layout, string CheckedCwd);

    /// <summary>Ergebnis eines Abgleichs: Stand (Version 0, Zeit default), bei „ok“ der Kontext; <see cref="Json"/> zum
    /// Vergleich, im Hintergrund gebildet (bis zu 2000 Einträge).</summary>
    private sealed record Refresh(GitSnapshot Snapshot, OkContext? Ok)
    {
        public string Json { get; } = HostMessages.Git(Snapshot);
    }

    private readonly Func<CockpitConfig> _config;
    private readonly string _workingDirectory;
    private readonly Func<string, IReadOnlyList<string>> _agentNamesOf;
    private readonly FileLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _runGate = new(1, 1);   // alle git-Läufe nacheinander
    private readonly DispatcherTimer _activeTimer;          // 10-s-Takt
    private readonly DispatcherTimer _eventTimer;           // Entprellung der Beobachtung
    private readonly DispatcherTimer _filesTimer;           // Entprellung von NotifyFilesChanged
    private readonly Lock _taskLock = new();
    private readonly HashSet<Task> _tasks = [];             // laufende Hintergrundarbeit (DisposeAsync wartet ≤ 2 s)
    private readonly Lock _watchLock = new();
    private List<FileSystemWatcher> _watchers = [];         // unter _watchLock
    private GitLayout? _watchedLayout;                      // unter _watchLock

    // Nur im Hintergrund, unter _runGate (die Läufe sind nacheinander).
    private readonly Dictionary<string, (string? Exe, string Reason)> _programs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Version?> _versions = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastSummary;
    private string? _lastDiffProblem;
    private string? _lastListProblem;

    // Nur UI-Thread.
    private GitSnapshot _current;
    private string _currentJson;   // HostMessages.Git des Stands mit Version 0 und Zeit default
    private int _version;
    private OkContext? _ok;
    private bool _refreshRunning;
    private bool _refreshQueued;
    private readonly GitRefreshGate _gate;          // Aktivierung; mit onlyWhileActive auch die Sperre der Abgleiche
    private long _firstEventAt = -1;              // Environment.TickCount64 des ersten unbearbeiteten Ereignisses
    private long _lastFilesRefresh = long.MinValue;
    private int? _filesVersion;

    private volatile bool _disposed;

    /// <param name="config">liefert die aktuelle Konfiguration (UI-Thread).</param>
    /// <param name="workingDirectory">Arbeitsordner der Sitzung, roh (StartupState); die Pfadregel prüft der Abgleich.</param>
    /// <param name="agentNamesOf">Anzeigenamen aus den Workfiles für einen geprüften Pfad (AgentTracker.AgentNamesOfFile,
    /// thread-sicher); ohne Hooks <c>_ =&gt; []</c>.</param>
    /// <param name="onlyWhileActive">true: kein Abgleich, solange
    /// das Fenster nicht aktiv ist, auch nicht der erste; bei der Aktivierung genau einer. Standard false: wie bisher.</param>
    public GitService(Func<CockpitConfig> config, string workingDirectory, Func<string, IReadOnlyList<string>> agentNamesOf, FileLog log,
                      bool onlyWhileActive = false)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(agentNamesOf);
        ArgumentNullException.ThrowIfNull(log);
        _config = config;
        _workingDirectory = workingDirectory;
        _agentNamesOf = agentNamesOf;
        _log = log;
        _gate = new GitRefreshGate(onlyWhileActive);
        _dispatcher = Dispatcher.CurrentDispatcher;   // nur auf dem UI-Thread anlegen (MainWindow.OnLoaded)
        _current = StateSnapshot("no-repo", null);
        _currentJson = HostMessages.Git(_current);
        _activeTimer = NewTimer(ActiveInterval, OnActiveTick);
        _eventTimer = NewTimer(EventDebounce, OnEventTick);
        _filesTimer = NewTimer(FilesMinInterval, OnFilesTick);
        RequestRefresh();   // erster Abgleich im Hintergrund (mit onlyWhileActive erst bei der Aktivierung); bis dahin „no-repo“, Version 0
    }

    /// <summary>Neuer Stand (UI-Thread), nur bei geändertem Inhalt; nie nach <see cref="DisposeAsync"/>.</summary>
    public event Action<GitSnapshot>? Changed;

    /// <summary>Ein Abgleich ist fertig (UI-Thread, nach <see cref="Changed"/>), mit oder ohne neuen Stand – auch ohne git, ohne
    /// Repository und nach einem Fehler; nie nach
    /// <see cref="DisposeAsync"/>.</summary>
    public event Action? RefreshCompleted;

    /// <summary>Letzter Stand (UI-Thread); vor dem ersten Abgleich „no-repo“ mit Version 0.</summary>
    public GitSnapshot Current
    {
        get
        {
            _dispatcher.VerifyAccess();
            return _current;
        }
    }

    /// <summary>Ob ein Cockpit-Fenster aktiv ist (UI-Thread): aktiv nach inaktiv → entprellter Abgleich und 10-s-Takt;
    /// inaktiv → Takt aus. Mit onlyWhileActive: wurde inaktiv ein Abgleich zurückgehalten, läuft genau einer sofort.</summary>
    public void SetWindowActive(bool active)
    {
        _dispatcher.VerifyAccess();
        if (_disposed || active == _gate.Active) return;
        var activation = _gate.SetActive(active);
        if (!active)
        {
            _activeTimer.Stop();
            return;
        }
        if (activation == GitActivation.Now)
            RequestRefresh();
        else
            Kick();
        _activeTimer.Start();
    }

    /// <summary>FilesVersion des Trackers nach jedem Poll: bei geänderter Zahl ein entprellter Abgleich,
    /// höchstens einer je 2 s, auch bei inaktivem Fenster. Wirft nie.</summary>
    public void NotifyFilesChanged(int filesVersion)
    {
        if (_disposed || _filesVersion == filesVersion || !_dispatcher.CheckAccess()) return;
        _filesVersion = filesVersion;
        if (_filesTimer.IsEnabled) return;   // schon geplant; holt dann den neuesten Stand
        var now = Environment.TickCount64;
        var due = now + (long)EventDebounce.TotalMilliseconds;
        if (_lastFilesRefresh != long.MinValue)
            due = Math.Max(due, _lastFilesRefresh + (long)FilesMinInterval.TotalMilliseconds);
        _filesTimer.Interval = TimeSpan.FromMilliseconds(due - now);
        _filesTimer.Start();
    }

    /// <summary>Neue Einstellung <c>git.enabled</c> oder <c>git.path</c>: gleich ein Abgleich, der die neue Konfiguration liest, auch bei inaktivem Fenster;
    /// läuft schon einer, genau ein Folgelauf. Wirft nie (falscher Thread oder freigegeben → nichts).</summary>
    public void ConfigChanged()
    {
        if (_disposed || !_dispatcher.CheckAccess()) return;
        Guarded(RequestRefresh);
    }

    /// <summary>Diff gegen HEAD für eine Datei unter der Wurzel des Worktrees (UI-Thread; Kopf, „DiffAsync“): leere Zeilen = kein
    /// Unterschied; null = nicht verfügbar (Zustand nicht
    /// „ok“, Pfad außerhalb, Exit-Code ≠ 0 – etwa ohne ersten Commit –, Zeitlimit, Freigabe, Fehler).</summary>
    public Task<GitDiffResult?> DiffAsync(string checkedPath, CancellationToken ct)
    {
        _dispatcher.VerifyAccess();
        if (_disposed || _ok is not { } ok || !_config().GitEnabled) return Task.FromResult<GitDiffResult?>(null);
        if (SessionPaths.CheckFilePath(checkedPath) is not { } path
            || !SessionPaths.IsUnder(path, ok.Layout.WorkTree)
            || SessionPaths.Relative(path, ok.Layout.WorkTree) is not { } relative)
            return Task.FromResult<GitDiffResult?>(null);
        // Umbenannt: der Ursprung als zweiter Pfad, sonst zeigt git die Datei als ganz neu.
        var origin = GitStatusReader.RenameOrigin(_current.Changed, path, ok.CheckedCwd) is { } o
            && SessionPaths.IsUnder(o, ok.Layout.WorkTree) ? SessionPaths.Relative(o, ok.Layout.WorkTree) : null;
        return RunOnceAsync<GitDiffResult>("git diff", ok.Exe, GitStatusReader.DiffArgs(relative, origin), ok.Layout.WorkTree,
            GitStatusReader.ParseDiffCounted, isDiff: true, ct);
    }

    /// <summary>Dateien im Arbeitsordner der Sitzung (<c>ls-files … -z</c>, geprüfte absolute Pfade; UI-Thread); null =
    /// kein Repository, kein git, aus, Fehler oder Freigabe.</summary>
    public Task<IReadOnlyList<string>?> ListFilesAsync(CancellationToken ct)
    {
        _dispatcher.VerifyAccess();
        if (_disposed || _ok is not { } ok || !_config().GitEnabled) return Task.FromResult<IReadOnlyList<string>?>(null);
        var cwd = ok.CheckedCwd;
        return RunOnceAsync<IReadOnlyList<string>>("git ls-files", ok.Exe, GitStatusReader.LsFilesArgs, cwd,
            stdout => FolderFileList.ParseLsFiles(stdout, cwd), isDiff: false, ct);
    }

    /// <summary>Freigeben (UI-Thread; Kopf, „DisposeAsync“): zuerst synchron abbrechen, laufende Prozessbäume beenden,
    /// Zeitgeber und Watcher frei; dann höchstens 2 s auf die laufende Arbeit warten. Wirft nie.</summary>
    public async ValueTask DisposeAsync()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        Changed = null;
        RefreshCompleted = null;
        _activeTimer.Stop();
        _eventTimer.Stop();
        _filesTimer.Stop();
        try
        {
            _lifetime.Cancel();   // Registrierungen in RunAsync beenden die Prozessbäume hier, synchron
        }
        catch (AggregateException ex)
        {
            _log.Warn($"Git-Anzeige: Abbruch beim Schließen meldet einen Fehler ({ex.InnerException?.GetType().Name}).");
        }
        DisposeWatchers();

        Task[] pending;
        lock (_taskLock) pending = [.. _tasks];
        if (pending.Length == 0) return;
        var all = Task.WhenAll(pending);
        if (await Task.WhenAny(all, Task.Delay(DisposeWait)) != all)
            _log.Warn("Git-Anzeige: Hintergrundarbeit nach 2 s noch nicht beendet (hängendes Laufwerk?).");
    }

    // ------------------------------------------------------------------ Auslöser (UI-Thread)

    private DispatcherTimer NewTimer(TimeSpan interval, Action tick)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = interval };
        timer.Tick += (_, _) => Guarded(tick);
        return timer;
    }

    private void OnActiveTick() => RequestRefresh();

    private void OnEventTick()
    {
        _eventTimer.Stop();
        _firstEventAt = -1;
        RequestRefresh();
    }

    private void OnFilesTick()
    {
        _filesTimer.Stop();
        _lastFilesRefresh = Environment.TickCount64;
        RequestRefresh();
    }

    /// <summary>Entprellter Abgleich: 300 ms nach dem letzten Aufruf, spätestens 1 s nach dem ersten unbearbeiteten.</summary>
    private void Kick()
    {
        if (_disposed || !_gate.Allow()) return;   // onlyWhileActive und inaktiv: gemerkt bis zur Aktivierung
        var now = Environment.TickCount64;
        if (_firstEventAt < 0) _firstEventAt = now;
        var due = Math.Min(now + (long)EventDebounce.TotalMilliseconds, _firstEventAt + (long)EventMaxDelay.TotalMilliseconds);
        _eventTimer.Stop();
        _eventTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(0, due - now));
        _eventTimer.Start();
    }

    /// <summary>Abgleich anstoßen; läuft schon einer, genau einen Folgelauf merken.</summary>
    private void RequestRefresh()
    {
        if (_disposed || !_gate.Allow()) return;   // onlyWhileActive und inaktiv: gemerkt bis zur Aktivierung
        if (_refreshRunning)
        {
            _refreshQueued = true;
            return;
        }
        _refreshRunning = true;
        _refreshQueued = false;
        var config = _config();   // hier, auf dem UI-Thread; der Hintergrund bekommt den Wert
        var token = _lifetime.Token;
        Track(Task.Run(async () =>
        {
            Refresh? result = null;
            try
            {
                result = await RefreshCoreAsync(config, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // freigegeben: kein Ergebnis mehr
            }
            catch (Exception ex)
            {
                _log.Error($"Git-Anzeige: Abgleich fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            }
            Post(() => RefreshDone(result));
        }));
    }

    /// <summary>Gepostete Aktion nach einem Abgleich (UI-Thread): veröffentlichen, dann den gemerkten Folgelauf.</summary>
    private void RefreshDone(Refresh? result)
    {
        _refreshRunning = false;
        if (_disposed) return;
        if (result is not null) Publish(result);
        if (!_disposed) RefreshCompleted?.Invoke();   // auch ohne Ergebnis (ein Abonnent kann freigeben)
        if (_refreshQueued) RequestRefresh();
    }

    /// <summary>Changed nur bei neuem Inhalt; der erste Abgleich immer.</summary>
    private void Publish(Refresh result)
    {
        _ok = result.Ok;
        if (_version > 0 && string.Equals(result.Json, _currentJson, StringComparison.Ordinal)) return;
        _currentJson = result.Json;
        _current = result.Snapshot with { Version = ++_version, At = DateTimeOffset.Now };
        Changed?.Invoke(_current);
    }

    /// <summary>Auf den UI-Thread posten (Priorität Background); wirft nie (auch nicht nach dem Ende des Dispatchers).</summary>
    private void Post(Action action)
    {
        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Guarded(action)));
        }
        catch (Exception)
        {
            // Dispatcher beendet: nichts mehr zu tun
        }
    }

    /// <summary>Aktionen auf dem UI-Thread werfen nie.</summary>
    private void Guarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Error($"Git-Anzeige: Fehler auf dem UI-Thread: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private void Track(Task task)
    {
        lock (_taskLock) _tasks.Add(task);
        task.ContinueWith(t => { lock (_taskLock) _tasks.Remove(t); }, CancellationToken.None,
                          TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // ------------------------------------------------------------------ Abgleich (Hintergrund)

    private async Task<Refresh> RefreshCoreAsync(CockpitConfig config, CancellationToken token)
    {
        await _runGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var (result, summary, located) = await ReadStateAsync(config, token).ConfigureAwait(false);
            if (!located) SetWatchers(null);   // nach Locate bleibt die Beobachtung auch bei „error“
            if (!string.Equals(summary, _lastSummary, StringComparison.Ordinal))
            {
                _lastSummary = summary;
                _log.Info($"Git-Anzeige: {result.Snapshot.State} ({summary}).");
            }
            return result;
        }
        finally
        {
            _runGate.Release();
        }
    }

    /// <summary>Schritte 1–5 des Kopfs; Ergebnis, Grund fürs Protokoll (ohne Pfade) und ob ein Repository gefunden wurde
    /// (dann gilt seine Beobachtung, auch bei „error“).</summary>
    private async Task<(Refresh Result, string Summary, bool Located)> ReadStateAsync(CockpitConfig config, CancellationToken token)
    {
        if (!config.GitEnabled) return (Plain("off", null), "git.enabled ist false", false);   // de: Protokoll

        var source = string.IsNullOrWhiteSpace(config.GitPath) ? "PATH" : "git.path";
        var (exe, reason) = ResolveProgram(config.GitPath);
        if (exe is null) return (Plain("no-git", HostTexts.GitNotFound), $"{source}: {reason}", false);

        var (version, versionProblem) = await VersionOfAsync(exe, token).ConfigureAwait(false);
        if (version is null) return (Plain("no-git", HostTexts.GitNotFound), $"{source}: {versionProblem}", false);
        if (version < GitStatusReader.MinVersion)
            return (Plain("too-old", HostTexts.GitTooOld), $"git {version} aus {source}, mindestens {GitStatusReader.MinVersion}", false);   // de: Protokoll

        if (UrlPolicy.CheckLocalPath(_workingDirectory) is not { } cwd) return (Plain("no-repo", null), "Arbeitsordner gesperrt", false);
        if (!Directory.Exists(cwd)) return (Plain("no-repo", null), "Arbeitsordner fehlt", false);
        if (GitRepository.Locate(cwd, Directory.Exists, GitRepository.ReadSmallText) is not { } layout)
            return (Plain("no-repo", null), "kein Repository im Arbeitsordner", false);   // de: Protokoll

        SetWatchers(layout);
        var status = await RunAsync(exe, GitStatusReader.StatusArgs, cwd, token).ConfigureAwait(false);
        switch (status.Outcome)
        {
            case RunOutcome.StartFailed:   // Programm inzwischen weg oder kein Programm
                return (Plain("no-git", HostTexts.GitNotFound), Describe("git status", status), true);
            case RunOutcome.TimedOut:
                return (Plain("error", HostTexts.GitFailed(null)), Describe("git status", status), true);
            case RunOutcome.TooLarge:   // eigener Hinweis: kein Zeitlimit
                return (Plain("error", HostTexts.GitFailedTooLarge), Describe("git status", status), true);
            case RunOutcome.Exited when status.ExitCode != 0:
                return (Plain("error", HostTexts.GitFailed(status.ExitCode)), Describe("git status", status), true);
        }

        var parsed = GitStatusReader.ParseStatus(status.Stdout);
        IReadOnlyList<GitCommit> commits = [];
        var logNote = "";
        if (parsed.Oid is not null)
        {
            var log = await RunAsync(exe, GitStatusReader.LogArgs, cwd, token).ConfigureAwait(false);
            if (log.Ok) commits = GitStatusReader.ParseLog(log.Stdout);
            else logNote = "; " + Describe("git log", log);
        }
        var snapshot = GitStatusReader.Combine(parsed, commits, layout.WorkTree, cwd, _agentNamesOf, version: 0, at: default);
        var linked = !SessionPaths.PathComparer.Equals(layout.GitDir, layout.CommonDir) ? ", verknüpfter Worktree" : "";   // de: Protokoll
        return (new Refresh(snapshot, new OkContext(exe, layout, cwd)), $"git {version} aus {source}{linked}{logNote}", true);   // de: Protokoll
    }

    private static Refresh Plain(string state, string? hint) => new(StateSnapshot(state, hint), null);

    private static GitSnapshot StateSnapshot(string state, string? hint) =>
        new(state, hint, Branch: null, Head: null, Upstream: null, Ahead: 0, Behind: 0, Changed: [], ChangedTotal: 0,
            Commits: [], Version: 0, At: default);

    /// <summary>Programm nach Schritt 2 des Kopfs, gemerkt je Wert von git.path; Grund ohne Pfad.</summary>
    private (string? Exe, string Reason) ResolveProgram(string? gitPath)
    {
        var key = string.IsNullOrWhiteSpace(gitPath) ? "" : gitPath;
        if (_programs.TryGetValue(key, out var known)) return known;
        var found = FindProgram(key);
        _programs[key] = found;
        return found;
    }

    /// <summary>Statischer Kern von Schritt 2 des Kopfs ohne Merker: git.path, wenn gesetzt, sonst der erste git.exe aus PATH; Grund ohne Pfad. Liest
    /// das Dateisystem (nicht auf dem UI-Thread aufrufen, wenn PATH Netzpfade haben kann).</summary>
    internal static (string? Exe, string Reason) FindProgram(string? gitPath) =>
        string.IsNullOrWhiteSpace(gitPath) ? FromPath(Environment.GetEnvironmentVariable("PATH")) : FromSetting(gitPath);

    private static (string? Exe, string Reason) FromSetting(string gitPath)
    {
        if (UrlPolicy.CheckLocalPath(gitPath.Trim()) is not { } exe) return (null, "kein absoluter Pfad auf einem lokalen Laufwerk");   // de: Protokoll
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return (null, "keine .exe");   // de: Protokoll
        return File.Exists(exe) ? (exe, "") : (null, "nicht gefunden");   // de: Protokoll
    }

    private static (string? Exe, string Reason) FromPath(string? path)
    {
        foreach (var raw in (path ?? "").Split(';'))
        {
            var entry = raw.Trim();
            if (entry.Length >= 2 && entry[0] == '"' && entry[^1] == '"') entry = entry[1..^1].Trim();
            if (entry.Length == 0 || UrlPolicy.CheckLocalPath(entry) is not { } dir) continue;   // relativ, UNC, Gerät: nie
            if (UrlPolicy.CheckLocalPath(Path.Join(dir, "git.exe")) is { } exe && File.Exists(exe)) return (exe, "");
        }
        return (null, "kein git.exe im PATH");   // de: Protokoll
    }

    /// <summary>Version des Programms (gemerkt nach einem Lauf mit Exit-Code 0); null mit Grund, wenn es kein git ist oder
    /// der Lauf scheitert.</summary>
    private async Task<(Version? Version, string Problem)> VersionOfAsync(string exe, CancellationToken token)
    {
        if (_versions.TryGetValue(exe, out var known))
            return (known, known is null ? NoGitVersion : "");
        var (version, problem, ran) = await QueryVersionAsync(exe, _log, token).ConfigureAwait(false);
        if (ran) _versions[exe] = version;   // gemerkt nur nach einem Lauf mit Exit-Code 0 (Kopf, Schritt 3)
        return (version, problem);
    }

    private const string NoGitVersion = "git --version: keine git-Version";   // de: Protokoll

    /// <summary>Statischer Kern von Schritt 3 ohne Merker: ein Lauf <c>git --version</c> im Ordner des Programms; Version nach
    /// <see cref="GitStatusReader.ParseVersion"/> (null mit Grund, wenn es keine git-Version nennt oder der Lauf scheitert);
    /// <c>Ran</c> = der Lauf endete mit Exit-Code 0. Abbruch → <see cref="OperationCanceledException"/>.</summary>
    internal static async Task<(Version? Version, string Problem, bool Ran)> QueryVersionAsync(string exe, FileLog log,
                                                                                               CancellationToken token, TimeSpan? timeout = null)
    {
        var workDir = Path.GetDirectoryName(exe) ?? "";
        var run = await RunCoreAsync(exe, GitStatusReader.VersionArgs, workDir, log, token, timeout).ConfigureAwait(false);
        if (!run.Ok) return (null, Describe("git --version", run, timeout), false);
        var version = GitStatusReader.ParseVersion(run.Stdout);
        return (version, version is null ? NoGitVersion : "", true);
    }

    // ------------------------------------------------------------------ Diff und ls-files

    /// <summary>Ein einzelner Lauf (Diff, ls-files) im Hintergrund, nach den Abgleichen eingereiht; Zerlegen ebenfalls
    /// im Hintergrund. Abbruch des Aufrufers → OperationCanceledException; Freigabe, Fehler → null.</summary>
    private async Task<T?> RunOnceAsync<T>(string command, string exe, IReadOnlyList<string> args, string workDir, Func<string, T> parse,
                                           bool isDiff, CancellationToken ct) where T : class
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        var token = linked.Token;
        var task = Task.Run(async () =>
        {
            await _runGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var run = await RunAsync(exe, args, workDir, token).ConfigureAwait(false);
                var problem = run.Ok ? null : Describe(command, run);
                var last = isDiff ? _lastDiffProblem : _lastListProblem;
                if (problem is not null && !string.Equals(problem, last, StringComparison.Ordinal))
                    _log.Info($"{problem}.");   // je Wechsel einmal; ein Erfolg setzt zurück
                if (isDiff) _lastDiffProblem = problem;
                else _lastListProblem = problem;
                return run.Ok ? parse(run.Stdout) : null;
            }
            finally
            {
                _runGate.Release();
            }
        });
        Track(task);
        try
        {
            return await task;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;   // Dienst freigegeben
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error($"{command} fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            return null;
        }
    }

    // ------------------------------------------------------------------ Prozess (Hintergrund)

    /// <summary>
    /// Ein git-Lauf nach dem Kopf („Prozess“) über <see cref="ToolProcessRunner"/>. Wirft
    /// <see cref="OperationCanceledException"/>, wenn <paramref name="token"/> abbricht (Freigabe, Aufrufer); der
    /// Prozessbaum ist dann schon beendet. Ein Lesefehler geht nach dem Aufräumen an den Aufrufer.
    /// </summary>
    private Task<GitRun> RunAsync(string exe, IReadOnlyList<string> args, string workingDirectory, CancellationToken token) =>
        RunCoreAsync(exe, args, workingDirectory, _log, token);

    /// <summary>Statischer Kern von <see cref="RunAsync"/>: derselbe Lauf, Warnungen an <paramref name="log"/>.</summary>
    private static async Task<GitRun> RunCoreAsync(string exe, IReadOnlyList<string> args, string workingDirectory, FileLog log,
                                                   CancellationToken token, TimeSpan? timeout = null)
    {
        token.ThrowIfCancellationRequested();
        var psi = new ProcessStartInfo(exe)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = workingDirectory,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        ToolProcess.Prepare(psi, ToolKind.Git);   // ohne Shell, Umgebung nur aus ChildEnvironment.ForTool (Kopf)

        var run = await ToolProcessRunner.RunAsync(psi, timeout ?? GitStatusReader.RunTimeout, GitStatusReader.MaxOutputBytes, ReadBlockBytes,
                                                   "git", log.Warn, token).ConfigureAwait(false);
        switch (run.Outcome)
        {
            case ToolRunOutcome.Exited:
                return new GitRun(RunOutcome.Exited, run.ExitCode, run.StdOut, null);
            case ToolRunOutcome.StartFailed:
                // Nie ex.Message: Sie nennt das Programm (ToolProcess.DescribeStartError, wie FileActions).
                return new GitRun(RunOutcome.StartFailed, -1, "", ToolProcess.DescribeStartError(run.Error!.SourceException));
            case ToolRunOutcome.TimedOut:
                return new GitRun(RunOutcome.TimedOut, -1, "", null);
            case ToolRunOutcome.TooLarge:
                return new GitRun(RunOutcome.TooLarge, -1, "", null);
            default:
                // ReadFailed: Der Lesefehler geht wie vorher an den Aufrufer (Baum beendet, Rohre frei, sofern gelesen).
                run.Error?.Throw();
                throw new UnreachableException();
        }
    }

    /// <summary>Grund fürs Protokoll (nie Pfade, nie stderr).</summary>
    private static string Describe(string command, GitRun run, TimeSpan? timeout = null) => run.Outcome switch
    {
        RunOutcome.Exited => $"{command}: Exit-Code {run.ExitCode}",
        RunOutcome.TimedOut => $"{command}: Zeitlimit {(timeout ?? GitStatusReader.RunTimeout).TotalSeconds:0} s, Prozessbaum beendet",
        RunOutcome.TooLarge => $"{command}: Ausgabe über {GitStatusReader.MaxOutputBytes / (1024 * 1024)} MiB, Prozessbaum beendet",   // de: Protokoll
        _ => $"{command}: nicht gestartet ({run.StartError})",   // de: Protokoll
    };

    // ------------------------------------------------------------------ Beobachtung

    /// <summary>Watcher für <paramref name="layout"/> (null = keine); nur aus dem Abgleich (unter _runGate). Neue Watcher
    /// entstehen außerhalb der Sperre (ein Netzlaufwerk kann hängen); nach der Freigabe gleich wieder frei.</summary>
    private void SetWatchers(GitLayout? layout)
    {
        lock (_watchLock)
        {
            if (_disposed || Equals(_watchedLayout, layout)) return;
        }
        var created = layout is null ? [] : CreateWatchers(layout);
        List<FileSystemWatcher> old;
        lock (_watchLock)
        {
            if (_disposed)
            {
                old = created;
            }
            else
            {
                old = _watchers;
                _watchers = created;
                _watchedLayout = layout;
            }
        }
        DisposeAll(old);
    }

    private List<FileSystemWatcher> CreateWatchers(GitLayout layout)
    {
        var shared = SessionPaths.PathComparer.Equals(layout.GitDir, layout.CommonDir);
        var plans = new List<(string Folder, bool Recursive, string[] Names)>
        {
            (layout.GitDir, false, shared ? ["HEAD", "index", "packed-refs"] : ["HEAD", "index"]),
            (Path.Join(layout.CommonDir, "refs"), true, []),
        };
        if (!shared) plans.Add((layout.CommonDir, false, ["packed-refs"]));

        var watchers = new List<FileSystemWatcher>();
        string? failure = null;
        foreach (var (folder, recursive, names) in plans)
        {
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = recursive,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                foreach (var name in names)
                    watcher.Filters.Add(name);
                watcher.Changed += OnRepositoryEvent;
                watcher.Created += OnRepositoryEvent;
                watcher.Deleted += OnRepositoryEvent;
                watcher.Renamed += OnRepositoryEvent;
                watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException
                                           or PlatformNotSupportedException or System.Security.SecurityException)
            {
                watcher?.Dispose();
                failure ??= ex.GetType().Name;
            }
        }
        if (failure is null)
            _log.Info($"Git-Anzeige: Repository wird beobachtet ({watchers.Count} Stellen).");
        else
            _log.Warn($"Git-Anzeige: {plans.Count - watchers.Count} von {plans.Count} Stellen nicht beobachtbar ({failure}); dort nur der Takt.");
        return watchers;
    }

    // Threadpool: nur posten, nie werfen.
    private void OnRepositoryEvent(object sender, FileSystemEventArgs e) => Post(Kick);

    private void OnWatcherError(object sender, ErrorEventArgs e) => Post(Kick);   // Puffer übergelaufen: neu lesen

    private void DisposeWatchers()
    {
        List<FileSystemWatcher> old;
        lock (_watchLock)
        {
            old = _watchers;
            _watchers = [];
            _watchedLayout = null;
        }
        DisposeAll(old);
    }

    private void DisposeAll(List<FileSystemWatcher> watchers)
    {
        foreach (var watcher in watchers)
        {
            try
            {
                watcher.Dispose();
            }
            catch (Exception ex)
            {
                _log.Warn($"Git-Anzeige: Beobachtung nicht freigegeben ({ex.GetType().Name}).");
            }
        }
    }
}
