// CentralWindow.Sessions.cs – Leser der Zentrale: Statusdateien, claude agents --json, frühere Sitzungen aus Archiv und
//                             catalog.db, Nachlesen des gewählten Projekts, Auswahl, „nach vorn“, „Fortsetzen“, „Anhängen“
// Stand: 2026-12-07
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.StartPage;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Windowing;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private const int MaxPastPerSource = 1000;                          // je Archiv-Ort und aus catalog.db
    private static readonly TimeSpan PollTickInterval = TimeSpan.FromSeconds(1);
    private const long ArchiveReloadMs = 60_000;                        // Wiederherstellen liest das Archiv höchstens je Minute

    private readonly CentralSessionBook _book = new();
    private readonly CentralAgentsQuery _agentsQuery = new(Now);      // eine Abfrage zur Zeit, nie öfter als alle 10 s
    private readonly CentralQuotaSaver _quotaSaver = new();           // wann central-quota.json
    private readonly CentralPollSchedule _statusPoll = new();
    private readonly CentralCatalogSource _catalogSource = new();
    private readonly FailureLogGate _agentsFailures = new();
    private readonly CancellationTokenSource _sessionsLifetime = new();   // Schließen bricht Leser und Abläufe ab

    // Nur UI-Thread.
    private CockpitStatusWatcher? _statusWatcher;
    private ClaudeCliRunner? _agentsRunner;
    private ArtifactCatalogService? _catalog;
    private DispatcherTimer? _pollTimer;
    private string? _projectsDir;                // Claudes Ordner projects (ClaudeHome.ProjectsDir mit --cockpit-archive-source)
    private CentralReadStages _stages;
    private bool _stagesKnown;                   // UpdateStages lief schon einmal (das erste Mal ist kein Wiederherstellen)
    private CentralSelection? _selection;        // letzte central-select (Echo mit Branch)
    private int _selectionVersion;
    private CentralReading? _reading;            // Nachlesen läuft
    private bool _archiveLoading;
    private bool _archiveAgain;
    private bool _archiveReloadPending;          // archive.* minimiert geändert: beim Wiederherstellen neu lesen
    private readonly CentralArchiveDefaultProbe _defaultProbe = new();   // Archiv am Standardort entstanden? (Wichtig 1, Kopf)
    private long _archiveLoadedAt = long.MinValue;
    private (int Sessions, int Readable, int Places) _archiveLogged = (-1, -1, -1);
    private int _cockpitsLogged = -1;
    private Task _quotaWrite = Task.CompletedTask;   // letztes Schreiben von central-quota.json

    // Thread-Pool: volatile, damit der nächste Lauf auf einem anderen Thread
    // den Stand des vorigen sieht.
    private volatile bool _agentsFailed;         // letzte Abfrage gescheitert (Zeile „wieder verfügbar“)

    private static TimeSpan Now() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>claude agents --json darf laufen: Takt gesetzt und Claude (bzw. das Prüfprogramm) startbar.</summary>
    private bool AgentsEnabled => Config.CentralAgentsPoll > 0 && _agentsRunner is { Available: true };

    /// <summary>Eine frische Abfrage ist in dieser Stufe erlaubt: nicht minimiert, Fenster offen.</summary>
    private bool AgentsFreshAllowed => _stages.Poll && !IsClosed && !_closing;

    // ── Einrichten und Schließen ────────────────────────────────────────────────────────────────────────────

    /// <summary>Einrichten (SourceInitialized; Kopf). Ohne gültige Startoptionen keine Leser (die Prüf-Optionen wären
    /// unbekannt, ein Rauchtest läse sonst echte Daten).</summary>
    private void StartSessionParts()
    {
        // Immer (auch ohne Optionen): minimiert veraltet der Stand und geht beim Wiederherstellen einmal.
        Activated += OnSessionsWindowChanged;
        Deactivated += OnSessionsWindowChanged;
        StateChanged += OnSessionsWindowChanged;
        if (_startup.Options is not { } options)
        {
            Log.Warn($"{LogPrefix}ohne gültige Startoptionen keine Sitzungen.");
            return;
        }
        _projectsDir = ClaudeHome.ProjectsDir(_startup.ArchiveSource, Environment.GetEnvironmentVariable);

        _agentsRunner = ClaudeCliRunner.ForCentral(_startup.Claude, options.AgentsProbe, Log);
        if (_agentsRunner.UsesProbe)
            Log.Info($"{LogPrefix}claude agents --json über das Prüfprogramm „{options.AgentsProbe}“ (Prüf-Option).");
        if (!AgentsEnabled) ApplyAgents(CentralAgentsResult.Off);

        if (_startup.CockpitsFolder is { } folder)
        {
            var watcher = new CockpitStatusWatcher(folder, Dispatcher, Log, LogPrefix);
            watcher.Changed += OnCockpitsRead;
            _statusWatcher = watcher;
            watcher.Start();                   // liest einmal; der Rückfall-Takt beginnt erst danach
            _statusPoll.End(Now());
            _ = LoadSavedQuotaAsync(folder);
        }

        var catalogPath = options.ArtifactCatalog is { } catalogFolder
            ? ArtifactCatalogPaths.ForTesting(catalogFolder)
            : ArtifactCatalogPaths.Default(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        _catalog = new ArtifactCatalogService(_catalogSource, catalogPath, _projectsDir, () => Config, _startup.ArchiveDefaultFolder, Dispatcher,
                                              Log, send: null,
                                              reading: OnCatalogReading, sessions: OnCatalogSessions,
                                              sessionsMax: MaxPastPerSource, logPrefix: LogPrefix,
                                              overview: OnCatalogOverview, threadCpu: ThreadCpuClock.Current,
                                              maxCores: CatalogThrottle.DefaultMaxCores);
        _catalog.RequestSessions();
        var statsPath = options.StatsData is { } statsFolder
            ? StatsPaths.ForTesting(statsFolder)
            : StatsPaths.Default(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        var claudeRoot = _projectsDir is { } projects ? ClaudeHome.RootOf(projects) : null;
        _stats = new StatsService(statsPath, _projectsDir, claudeRoot, () => Config, _startup.ArchiveDefaultFolder, Log, overview: OnStatsOverview,
                                  reading: OnStatsReading, hints: OnStatsHints, threadCpu: ThreadCpuClock.Current,
                                  maxCores: CatalogThrottle.DefaultMaxCores);
        // Bitten des Statistik-Servers gleich nach dem Anlegen beobachten (nie in SetStage), damit auch
        // eine dauerhaft minimierte Zentrale sie annimmt; einen Thread startet erst eine Bitte.
        _stats.StartRequests();
        _ = LoadArchivePastAsync(force: true);

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = PollTickInterval };
        _pollTimer.Tick += (_, _) => Guarded("Takt der Zentrale", PollTick);   // de: Protokoll
        UpdateStages();
    }

    /// <summary>Closing: Leser und Abläufe abbrechen, Zeitgeber und Watcher aus, das Verzeichnis anhalten (ohne zu warten).</summary>
    private void StopSessionParts()
    {
        Guarded("Anhalten der Leser", () =>   // de: Protokoll
        {
            _sessionsLifetime.Cancel();
            _pollTimer?.Stop();
            StopStateTimers();
            _statusWatcher?.Dispose();   // gibt auch die Handles der Prozesse frei
            _stats?.SetStage(ArtifactsStage.Off);   // ein laufender Durchgang bricht ab, ohne zu warten (Stop in Closed)
            _catalog?.Stop();
            if (_quotaSaver.Unsaved is { } pending) WriteQuota(pending);   // beim Schließen
            UpdateStages();
        });
    }

    /// <summary>Closed: das Verzeichnis beenden (wartet höchstens 2 s auf seinen Thread, wie im Cockpit) und je höchstens 1 s auf das
    /// letzte Schreiben von central-quota.json und auf schon angenommene Handlungen der Hinweise.</summary>
    private void ReleaseSessionParts()
    {
        Guarded("Beenden des Artefakt-Verzeichnisses", () => _catalog?.Dispose());   // de: Protokoll
        Guarded("Schreiben des Kontingents", () =>
        {
            if (!_quotaWrite.Wait(StatusRemoveWait)) Log.Warn($"{LogPrefix}Kontingent beim Beenden nicht rechtzeitig gemerkt.");
        });
        Guarded("Schreiben der gesehenen Hinweise", () => _stats?.FinishHints(StatusRemoveWait));   // de: Protokoll
    }

    // ── Stufen und Takt ─────────────────────────────────────────────────────────────────────────────

    private void OnSessionsWindowChanged(object? sender, EventArgs e) => Guarded("Stufen der Zentrale", UpdateStages);   // de: Protokoll

    /// <summary>Stufen neu (Kopf); beim Wiederherstellen sofort Statusdateien, claude agents und Archiv.</summary>
    private void UpdateStages()
    {
        var minimized = WindowState == WindowState.Minimized;
        var stages = CentralReadStages.For(!IsClosed && !_closing, minimized, IsActive);
        var restored = _stagesKnown && stages.Poll && !_stages.Poll;
        _stages = stages;
        _stagesKnown = true;
        if (stages.Poll)
        {
            _pollTimer?.Start();
            if (restored)
            {
                _statusPoll.Request();
                _agentsQuery.Request();   // innerhalb von 10 s nach der letzten Abfrage gilt deren Liste
                _ = LoadArchivePastAsync(force: _archiveReloadPending);   // minimiert geänderte archive.* jetzt
            }
            PollTick();   // beim ersten Mal die erste Abfrage claude agents sofort
        }
        else
        {
            _pollTimer?.Stop();
        }
        _catalog?.SetVisible(_catalogSource.ReadsBack(stages));
        SetFilesStages(stages);   // Dienste nur in Poll, Suche nur in ReadBack (CentralWindow.Files.cs)
        UpdateTasksStage();       // Off/Events/Full des Bereichs „Aufgaben“ (CentralWindow.Tasks.cs)
        UpdateArtifactsStage();   // Off/Watch/Live der Übersicht, Lesestand nach Minimieren (CentralWindow.Artifacts.cs)
        UpdateTalksStage();       // minimiert oder schließend endet die Suche in Gesprächen (CentralWindow.Talks.cs)
        UpdateStatsStage();       // Off/Watch/Live des Zählens (CentralWindow.Stats.cs)
        // Minimiert gilt der Stand nur als veraltet; beim Wiederherstellen geht er einmal.
        if (!minimized && stages.Watch && _stateThrottle.Stale) QueueCentralState();
    }

    /// <summary>Zeitgeber (1 s, nur Stufe Poll): Rückfall der Statusdateien und claude agents nach CentralPollSchedule.</summary>
    private void PollTick()
    {
        if (IsClosed || _closing || !_stages.Poll) return;
        var now = Now();
        if (_statusPoll.TryBegin(now, allowed: true, CentralPollSchedule.StatusFallback))
        {
            _statusWatcher?.Refresh();
            _statusPoll.End(now);
        }
        if (_agentsQuery.Poll(AgentsEnabled, CentralPollSchedule.AgentsInterval(Config.CentralAgentsPoll), RunAgentsOnce) is { } query)
            _ = ApplyAgentsWhenDoneAsync(query);
    }

    /// <summary>Ein Lauf claude agents --json im Thread-Pool samt Auswertung und Zeilen (Kopf); nur über CentralAgentsQuery. Aufgerufen auf dem UI-Thread (Poll, FreshAsync); den Läufer liest es hier einmal; die Zeilen sind thread-sicher.</summary>
    private Task<CentralAgentsResult> RunAgentsOnce()
    {
        if (_agentsRunner is not { } runner) return Task.FromResult(CentralAgentsResult.Off);
        var token = _sessionsLifetime.Token;
        var log = Log;
        var prefix = LogPrefix;
        var projectsDir = _projectsDir;
        return Task.Run(async () =>
        {
            var timeout = ClaudeCliArgs.CentralAgentsTimeout;
            var run = await runner.RunAsync(ClaudeCliArgs.AgentsJson, timeout, token).ConfigureAwait(false);
            // Verwaiste Hintergrund-Sitzungen (blocked ohne Prozess und Protokoll) gelten nicht als wartend (CentralGoneSessions).
            var result = CentralGoneSessions.Mark(
                CentralAgentsResult.FromRun(run.Outcome == ClaudeCliOutcome.Exited, run.ExitCode, run.StdOut), projectsDir);
            if (result.State == CentralAgentsStates.Failed)
            {
                if (_agentsFailures.ShouldLog())
                {
                    var why = run.Ok ? "Ausgabe kein JSON-Array" : ClaudeCliRunner.Describe(run, timeout);   // de: Protokoll
                    log.Info($"{prefix}claude agents --json gescheitert ({why}); Sitzungen außerhalb fehlen.");
                }
                _agentsFailed = true;
            }
            else if (_agentsFailed)
            {
                _agentsFailed = false;
                log.Info($"{prefix}claude agents --json wieder verfügbar.");
            }
            return result;
        }, token);
    }

    /// <summary>Takt: das Ergebnis der Abfrage in den Stand (UI-Thread). Wirft nie.</summary>
    private async Task ApplyAgentsWhenDoneAsync(Task<CentralAgentsResult> query)
    {
        try
        {
            ApplyAgentsResult(await query);
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested)
        {
            // Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}claude agents --json nicht ausgewertet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>UI-Thread: Ergebnis in den Stand; während des Laufs abgeschaltet (config.json) → „off“.</summary>
    private void ApplyAgentsResult(CentralAgentsResult result)
    {
        if (IsClosed || _closing) return;
        ApplyAgents(AgentsEnabled ? result : CentralAgentsResult.Off);
    }

    private async Task<CentralAgentsResult> FreshAgentsAsync(CancellationToken ct)
    {
        if (!AgentsEnabled)
        {
            ApplyAgents(CentralAgentsResult.Off);
            return CentralAgentsResult.Off;
        }
        var result = await _agentsQuery.FreshAsync(AgentsFreshAllowed, RunAgentsOnce).WaitAsync(ct);
        if (ReferenceEquals(result, CentralAgentsResult.Skipped))
        {
            Log.Info($"{LogPrefix}claude agents --json nicht frisch gefragt (minimiert oder Mindestabstand); Abgleich mit der letzten gelungenen Liste.");
            return result;
        }
        ApplyAgentsResult(result);
        return AgentsEnabled ? result : CentralAgentsResult.Off;
    }

    private void ApplyAgents(CentralAgentsResult result)
    {
        if (_book.SetAgents(result)) ApplyBookChange();
    }

    /// <summary>config.json neu (CentralWindow.Settings.cs; <paramref name="previous"/> = die Konfiguration davor): Takt von
    /// claude agents; bei geändertem claudePath Claude neu suchen; die Orte des Archivs nur bei geänderten archive.* und
    /// nur nicht minimiert, sonst beim Wiederherstellen.</summary>
    private void OnSessionsConfigChanged(CockpitConfig previous)
    {
        if (_startup.Options is null || IsClosed || _closing) return;
        var change = CentralConfigChange.Of(previous, Config);
        if (change.ClaudePath) _ = RefreshAgentsRunnerAsync("claudePath geändert");   // de: Protokoll
        SyncAgentsState();
        ReloadArchivePlaces(change);
    }

    private void ReloadArchivePlaces(CentralConfigChange change)
    {
        switch (CentralConfigChange.ArchiveReload(change, _stages))
        {
            case CentralArchiveReload.Now:
                _ = LoadArchivePastAsync(force: true);
                break;
            case CentralArchiveReload.OnRestore:
                _archiveReloadPending = true;
                break;
        }
    }

    /// <summary>Stand von claude agents nach Takt und Läufer (UI-Thread): aus → „off“; wieder an → die Liste, wenn sie jünger
    /// als 10 s ist, sonst „pending“ und eine Abfrage, sobald Stufe und
    /// Mindestabstand sie erlauben.</summary>
    private void SyncAgentsState()
    {
        if (!AgentsEnabled)
        {
            ApplyAgents(CentralAgentsResult.Off);
            return;
        }
        if (_book.AgentsState != CentralAgentsStates.Off) return;
        if (_agentsQuery.Recent() is { } recent)
        {
            ApplyAgents(recent);
            return;
        }
        ApplyAgents(CentralAgentsResult.Pending);
        _agentsQuery.Request();
        PollTick();
    }

    /// <summary>Claude für den Läufer von claude agents neu suchen (Suche im Thread-Pool wie PrerequisiteProbe und
    /// StartupState: claudePath, PATH, USERPROFILE, ComSpec) – bei „Erneut prüfen“ und bei geändertem claudePath. Mit
    /// --cockpit-agents-probe bleibt das Prüfprogramm (der Pfad von Claude spielt dann keine Rolle). Wirft nie.</summary>
    private async Task RefreshAgentsRunnerAsync(string why)
    {
        if (_startup.Options is not { } options || options.AgentsProbe is not null || IsClosed || _closing) return;
        try
        {
            var probe = _probe ??= new PrerequisiteProbe(Log, _discovery);
            var config = Config;
            var claude = await Task.Run(() => probe.FindClaude(config), _sessionsLifetime.Token);
            if (IsClosed || _closing) return;
            var before = _agentsRunner?.Available ?? false;
            _agentsRunner = ClaudeCliRunner.ForCentral(claude, options.AgentsProbe, Log);
            var now = _agentsRunner.Available;
            Log.Info($"{LogPrefix}Claude für claude agents --json neu gesucht ({why}): {(now ? "startbar" : "nicht startbar")}{(before == now ? "" : now ? ", Abfrage wieder an" : ", Abfrage aus")}.");
            SyncAgentsState();
            QueueCentralState();
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested)
        {
            // Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Claude für claude agents --json nicht neu gesucht: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Statusdateien und Kontingent ───────────────────────────────────────────────────────────────────────

    private void OnCockpitsRead(IReadOnlyList<CockpitStatus> cockpits) => Guarded("Statusdateien", () =>
    {
        if (IsClosed || _closing) return;
        var changed = _book.SetCockpits(cockpits);
        var running = cockpits.Count(c => c.Kind == CockpitStatusKinds.Session && c.State != CockpitStates.Ended);
        if (running != _cockpitsLogged)
        {
            _cockpitsLogged = running;
            Log.Info($"{LogPrefix}{running} Cockpits laufen.");
        }
        SaveQuotaIfNew();
        SetTasksSuggestions(cockpits);   // Vorschläge für Modell und Effort im Formular
        ReconcileFrames(cockpits);   // Abgleich des Rahmens bei jedem Lesen (CentralWindow.Frame.cs)
        // den Grund „zu wenig Platz“ melden laufende Cockpits in ihrer
        // Statusdatei; die Zentrale zählt nie selbst. Fällt er weg (Ordner gewählt oder Platz frei, ein Cockpit hat eingerichtet,
        // oder das Cockpit ging), liest sie die Orte nach der Regel der geänderten Konfiguration neu.
        var room = CentralArchive.RoomOf(cockpits);
        if (room != _archiveRoom)
        {
            var cleared = _archiveRoom is not null && room is null;
            if ((_archiveRoom is null) != (room is null))
                Log.Info(room is null ? $"{LogPrefix}kein Cockpit meldet mehr zu wenig Platz für das Archiv."
                                      : $"{LogPrefix}ein Cockpit meldet zu wenig Platz für das Archiv am Standardort.");   // de: Protokoll
            _archiveRoom = room;
            SendArchiveState(force: false);
            if (cleared) ReloadArchivePlaces(new CentralConfigChange(ClaudePath: false, Archive: true));
        }
        ProbeArchiveDefault();   // eingerichtet bei genug Platz meldet keinen Raum
        if (changed) ApplyBookChange();
        else ApplyFrameChange();
    });

    /// <summary>Hat ein Cockpit den Standardort eingerichtet? UI-Thread, aus jedem Lesen
    /// der Statusdateien; ob geprüft wird, sagt CentralArchiveDefaultProbe (nur Archiv an, ohne archive.folder, ohne gelesenen
    /// Standardort, nicht minimiert, eine zur Zeit, höchstens alle 10 s). Den Standardort (auch --cockpit-archive-default) liest es
    /// hier, die Datei prüft der Thread-Pool.</summary>
    private void ProbeArchiveDefault()
    {
        if (_startup.Options is null || !_defaultProbe.TryBegin(Config, _stages, Now())) return;
        _ = ProbeArchiveDefaultAsync(_startup.ArchiveDefaultFolder);
    }

    /// <summary>archive.db am Standardort im Thread-Pool prüfen; beim Wechsel auf „vorhanden“ die Orte einmal neu lesen, nach der
    /// Regel einer geänderten Konfiguration (ReloadArchivePlaces). Wirft nie.</summary>
    private async Task ProbeArchiveDefaultAsync(string folder)
    {
        var token = _sessionsLifetime.Token;
        var has = false;
        try
        {
            has = await Task.Run(() => ArchiveRequests.HasArchive(folder), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;   // Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Standardort des Archivs nicht geprüft ({ex.GetType().Name}).");
        }
        if (!_defaultProbe.End(has) || IsClosed || _closing) return;
        Log.Info($"{LogPrefix}ein Cockpit hat das Archiv am Standardort eingerichtet; Orte werden neu gelesen.");
        ReloadArchivePlaces(new CentralConfigChange(ClaudePath: false, Archive: true));
    }

    /// <summary>Gemerktes Kontingent beim Einrichten (Thread-Pool).</summary>
    private async Task LoadSavedQuotaAsync(string folder)
    {
        try
        {
            var saved = await Task.Run(() => CentralQuota.Load(folder), _sessionsLifetime.Token);
            if (!IsClosed && !_closing && _book.SetSavedQuota(saved)) QueueCentralState();
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}gemerktes Kontingent nicht gelesen ({ex.GetType().Name}).");
        }
    }

    /// <summary>Ein neuer live gesehener Stand des Kontingents → central-quota.json nach CentralQuotaSaver: sofort
    /// bei geänderten Fenstern, Prozenten oder Rücksetzzeiten, sonst höchstens je Minute; der Rest beim Schließen.</summary>
    private void SaveQuotaIfNew()
    {
        if (_book.LiveQuota is not { } live || _startup.CockpitsFolder is null) return;
        var now = Now();
        if (!_quotaSaver.Offer(live, now)) return;
        _quotaSaver.Saved(live, now);   // Dateifehler bleiben still (CentralQuota.Save), wie vorher
        WriteQuota(live);
    }

    /// <summary>central-quota.json im Thread-Pool, hinter dem vorigen Schreiben (CentralQuota.Save vergleicht den Inhalt).</summary>
    private void WriteQuota(StatusQuota quota)
    {
        if (_startup.CockpitsFolder is not { } folder) return;
        var log = Log;
        var prefix = LogPrefix;
        _quotaWrite = _quotaWrite.ContinueWith(_ =>
        {
            try
            {
                CentralQuota.Save(folder, quota);
            }
            catch (Exception ex)
            {
                log.Warn($"{prefix}Kontingent nicht gemerkt ({ex.GetType().Name}).");
            }
        }, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
    }

    // ── Frühere Sitzungen ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Archiv lesen (Kopf); ohne <paramref name="force"/> höchstens einmal je Minute. Ein Lesen zur Zeit, ein Wunsch
    /// währenddessen folgt danach. Wirft nie.</summary>
    private async Task LoadArchivePastAsync(bool force)
    {
        if (IsClosed || _closing || _startup.Options is null) return;
        if (_archiveLoading)
        {
            _archiveAgain = true;
            return;
        }
        if (!force && _archiveLoadedAt != long.MinValue && Environment.TickCount64 - _archiveLoadedAt < ArchiveReloadMs) return;
        _archiveReloadPending = false;   // dieses Lesen nimmt die neuen Orte mit
        _archiveLoading = true;
        try
        {
            do
            {
                _archiveAgain = false;
                var config = Config;
                var projectsDir = _projectsDir;
                var archiveDefault = _startup.ArchiveDefaultFolder;
                var token = _sessionsLifetime.Token;
                var (past, readable, places, defaultArchive) = await Task.Run(() => ReadArchivePast(config, projectsDir, archiveDefault, token), token);
                if (IsClosed || _closing) return;
                _archiveLoadedAt = Environment.TickCount64;
                _defaultProbe.Seen(defaultArchive);   // Wichtig 1: mit gelesenem Standardort prüft der Takt nicht mehr nach
                if ((past.Count, readable, places) != _archiveLogged)
                {
                    _archiveLogged = (past.Count, readable, places);
                    Log.Info($"{LogPrefix}frühere Sitzungen aus dem Archiv: {past.Count} aus {readable} von {places} Orten.");
                }
                SetArchiveState(readable, places);   // central-archive nur bei Änderung (CentralWindow.Artifacts.cs)
                if (_book.SetArchivePast(past)) ApplyBookChange();
            }
            while (_archiveAgain && !IsClosed && !_closing);
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested)
        {
            // Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}frühere Sitzungen nicht gelesen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        finally
        {
            _archiveLoading = false;
        }
    }

    /// <summary>Thread-Pool: Sitzungen aller Archiv-Orte, je Ort nur lesend (ArchiveSite.OpenReadOnly) und höchstens 1000; dazu, ob
    /// am Standardort ein archive.db liegt (DefaultArchive, für CentralArchiveDefaultProbe).</summary>
    private static (IReadOnlyList<PastSession> Past, int Readable, int Places, bool DefaultArchive) ReadArchivePast(CockpitConfig config,
                                                                                              string? projectsDir, string archiveDefault, CancellationToken ct)
    {
        var defaultArchive = ArchiveRequests.HasArchive(archiveDefault);
        var (folders, roots) = ArchivePlaces(config, projectsDir, archiveDefault, defaultArchive);
        var past = new List<PastSession>();
        var readable = 0;
        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var site = ArchiveSite.OpenReadOnly(folder, roots);
                if (site.Index is not { } index) continue;
                var page = index.Sessions(new ArchiveFilter(null, null, null), null, MaxPastPerSource, ct);
                past.AddRange(CentralPastSessions.FromArchive(page.Rows));
                readable++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException
                                          or ArgumentException)
            {
                // Ort nicht lesbar: er fehlt in der Zählung „lesbar“
            }
        }
        return (past, readable, folders.Count, defaultArchive);
    }

    private static (IReadOnlyList<string> Folders, IReadOnlyList<string> ClaudeRoots) ArchivePlaces(CockpitConfig config,
                                                                                                    string? projectsDir, string archiveDefault) =>
        ArchivePlaces(config, projectsDir, archiveDefault, ArchiveRequests.HasArchive(archiveDefault));

    /// <summary>Wie oben, mit schon geprüftem archive.db am Standardort (<paramref name="defaultArchive"/>; ReadArchivePast).</summary>
    private static (IReadOnlyList<string> Folders, IReadOnlyList<string> ClaudeRoots) ArchivePlaces(CockpitConfig config,
                                                                                                    string? projectsDir, string archiveDefault,
                                                                                                    bool defaultArchive)
    {
        var folders = ArchiveSchedule.Locations(config, archiveDefault, defaultArchive).Folders;
        var roots = new[] { projectsDir, ClaudeHome.ProjectsDir(null, Environment.GetEnvironmentVariable) }
            .OfType<string>()
            .Select(ClaudeHome.RootOf)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return (folders, roots);
    }

    /// <summary>Rückruf des Verzeichnisses (UI-Thread): Tabelle sessions.</summary>
    private void OnCatalogSessions(IReadOnlyList<ArtifactCatalogSession> sessions)
    {
        if (IsClosed || _closing) return;
        if (_book.SetCatalogPast(CentralPastSessions.FromCatalog(sessions))) ApplyBookChange();
    }

    /// <summary>Neuer Stand der Zeilen (Kopf): Abzeichen, Projekt des Nachlesens, central-state.</summary>
    private void ApplyBookChange()
    {
        _frameVersionShown = _frames.Version;
        _sessionViews = _frames.Decorate(_book.Views);   // Marken front und column aus dem Plan
        _sessionKey = CentralStateThrottle.StateKey(_sessionViews);   // Zustandswechsel an der Sekunde vorbei
        ApplyBadge(_book.Rows);
        RefreshCatalogScope();   // Umfang des Nachlesens (CentralWindow.Artifacts.cs)
        RefreshStatsOrder();     // Projekte der Auswahl und Bekannte des Zählens (CentralWindow.Stats.cs)
        UpdateFilesFolder(sameSelection: true);   // der Ordner einer Sitzung kann erst jetzt bekannt sein
        QueueCentralState();
    }

    // ── Auswahl und Nachlesen ───────────────────────────────────────────────────────────────────────

    /// <summary>central-select (Kopf).</summary>
    private void Select(CentralSelectMessage select)
    {
        if (IsClosed || _closing) return;
        _selection = new CentralSelection(select.Scope, select.Key, null);
        var version = ++_selectionVersion;
        RefreshCatalogScope();
        RefreshStatsOrder();   // die Auswahl zählt zuerst, ab dem nächsten Projekt
        UpdateFilesFolder(sameSelection: false);   // Ordner des Bereichs „Dateien“ nur aus dieser Auswahl
        QueueCentralState();
        var folder = select.Scope switch
        {
            CentralScopes.Project => UrlPolicy.CheckLocalPath(select.Key),
            CentralScopes.Session => UrlPolicy.CheckLocalPath(_book.Find(select.Key)?.Cwd ?? FolderOfTaskRun(select.Key)),
            _ => null,
        };
        if (folder is not null) _ = ReadSelectionBranchAsync(version, folder);
    }

    /// <summary>Branch des Ordners der Auswahl (Thread-Pool, nur Dateilesen), dann ins Echo, wenn die Auswahl noch gilt.</summary>
    private async Task ReadSelectionBranchAsync(int version, string folder)
    {
        try
        {
            var branch = await Task.Run(() => GitHeadReader.TryReadBranch(folder), _sessionsLifetime.Token);
            if (version != _selectionVersion || _selection is not { } selection || IsClosed || _closing) return;
            _selection = selection with { Branch = branch };
            QueueCentralState();
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Branch der Auswahl nicht gelesen ({ex.GetType().Name}).");
        }
    }

    private void ClearSelection()
    {
        ResetFiles();
        ResetTasksArea();   // auch der Bereich „Aufgaben“ zurück auf „Sitzungen“ (Stufe Events)
        if (_selection is not null)
        {
            _selection = null;
            _selectionVersion++;
        }
        // Umfang und Stufe der Übersicht folgen Auswahl und Bereich (auch, wenn nur der Bereich zurückging).
        RefreshCatalogScope();
        UpdateArtifactsStage();
        UpdateStatsStage();    // zurück auf „Sitzungen“ verlässt Live (CentralWindow.Stats.cs)
        RefreshStatsOrder();
    }

    /// <summary>central-refresh (Kopf).</summary>
    private void RefreshSessions()
    {
        if (IsClosed || _closing || _startup.Options is null) return;
        _statusWatcher?.Refresh();
        _agentsQuery.Request();
        PollTick();
        _ = LoadArchivePastAsync(force: true);
        _catalog?.RequestSessions();
        _catalog?.RequestOverview();   // auch die Übersicht des Bereichs „Artefakte“ neu
    }

    // ── Nach vorn, Fortsetzen, Anhängen ────────────────────────────────────────────────────────────────────

    /// <summary>Schritte der Abläufe aus CentralSessionActions (Kopf): Tasten, Dateien und Fenster im Thread-Pool, claude agents
    /// und der Start über den Dispatcher. <paramref name="inFrameFlow"/>: ein Ablauf des Rahmens (RunFrameFlowAsync,
    /// _frameFlows) – nur dann tragen die Hinweise seines Starts im Rahmen scope „frame“.</summary>
    private CentralActionSteps ActionSteps(string type, string? sessionId = null, string? cwdHint = null, bool inFrameFlow = false)
    {
        var log = Log;
        var prefix = LogPrefix;
        var folder = _startup.CockpitsFolder;
        var central = (long)Hwnd;   // nur das Hauptfenster der Zentrale zählt beim Nach-vorn-Holen als „Zentrale vorn“
        return new CentralActionSteps(
            WaitForEnterRelease: ct => Task.Run(() => HeldKeys.WaitForEnterRelease("Cockpit der Zentrale", log), ct),   // de: Protokoll
            WaitForCtrlRelease: ct => Task.Run(() => HeldKeys.WaitForRelease(KeyRelease.Ctrl, "Cockpit der Zentrale", log), ct),   // de: Protokoll
            Frame: (send, _) => Task.FromResult(SendFrame(send)),
            Release: (hwnd, pid, _) => Task.FromResult(CentralChannel.Send(hwnd, pid, CentralCommand.Release)),
            StartFramed: (rect, _) => sessionId is null
                ? Task.FromResult<int?>(null)
                : Dispatcher.InvokeAsync(() => StartResumedAsync(type, sessionId, cwdHint, rect, inFrameFlow)).Task.Unwrap(),
            BeginStart: () => Dispatcher.Invoke(() => BeginFrameStart(type)),
            EndStart: () => Dispatcher.BeginInvoke(new Action(() => _startBusy = false)),
            IsMinimized: hwnd => WindowPosition.IsMinimized((nint)hwnd),
            Notice: (level, text, scope) => Dispatcher.BeginInvoke(new Action(() => Banner(level, text, scope))),   // scope „frame“ aus Core
            // Leertaste und „lebt das Cockpit noch?“.
            WaitForSpaceRelease: ct => Task.Run(() => HeldKeys.WaitForRelease(KeyRelease.Space, "Cockpit der Zentrale", log), ct),   // de: Protokoll
            IsAlive: CockpitStatusStore.IsAlive,
            ReadCockpits: async ct =>
            {
                IReadOnlyList<CockpitStatus> read = folder is null
                    ? []
                    : await Task.Run(() => CockpitStatusStore.ReadAll(folder, CockpitStatusStore.IsAlive, deleteDead: false), ct)
                        .ConfigureAwait(false);
                _ = Dispatcher.BeginInvoke(new Action(() => OnCockpitsRead(read)));
                return read;
            },
            FreshAgents: ct => Dispatcher.InvokeAsync(() => FreshAgentsAsync(ct)).Task.Unwrap(),
            BringToFront: async (hwnd, pid, ct) =>
            {
                // Fix 7.1: Zeile nur bei Fehlschlag, fester Text mit Zahlen; die Zeile des Ablaufs folgt beim Aufrufer.
                var result = await CentralChannel.BringToFront(hwnd, pid, central, ct).ConfigureAwait(false);
                if (result.FailureText is { } failure) log.Info($"{prefix}{failure}");
                return result.Front;
            },
            Start: ct => sessionId is null
                ? Task.FromResult(false)
                : IsStarted(Dispatcher.InvokeAsync(() => StartResumedAsync(type, sessionId, cwdHint, null, inFrameFlow: false)).Task.Unwrap()),
            CloseEnded: (hwnd, pid, _) =>
            {
                var sent = CentralChannel.Send(hwnd, pid, CentralCommand.Close);
                log.Info($"{prefix}beendetes Cockpit derselben Sitzung {(sent ? "geschlossen" : "nicht erreicht")}.");
                return Task.CompletedTask;
            },
            LastGoodAgents: _agentsQuery.LastGood);   // nach einer gescheiterten frischen Abfrage (≤ 5 min)
    }

    /// <summary>central-front. Wirft nie.</summary>
    private Task FrontAsync(string? sessionId, int? pid) =>
        RunFrameFlowAsync("„nach vorn“", ct => CentralSessionActions.FrontAsync(sessionId, pid, _book.Agents,   // de: Protokoll
                                                                               ActionSteps("central-front", inFrameFlow: true), ct, _frames));

    /// <summary>Start-Schritt ohne Prozessnummer (alte Form der Schritte).</summary>
    private static async Task<bool> IsStarted(Task<int?> start) => await start is not null;

    private void ResumeSession(string type, string sessionId)
    {
        if (!AcceptStart(type)) return;
        var talkHint = _book.Find(sessionId)?.Cwd is null ? _talkSessions.CwdOf(sessionId) : null;
        var cwdHint = talkHint ?? (_book.Find(sessionId)?.Cwd is null ? FolderOfTaskRun(sessionId) : null);
        if (talkHint is not null) Log.Info($"{LogPrefix}„{type}“: Ordner der Sitzung aus einem Treffer der Suche in Gesprächen (die Liste kennt keinen).");
        else if (cwdHint is not null) Log.Info($"{LogPrefix}„{type}“: Ordner der Sitzung aus der Liste der Aufgabenläufe (die Liste kennt keinen).");
        _ = ResumeWithBusyAsync(type, sessionId, cwdHint);
    }

    private async Task<CentralActionOutcome?> ResumeWithBusyAsync(string type, string sessionId, string? cwdHint,
                                           Func<CentralActionOutcome, (string Level, string Text)?>? hintFor = null)
    {
        _startBusy = true;
        try
        {
            return await RunResumeAsync(type, sessionId, cwdHint, hintFor);
        }
        finally
        {
            _startBusy = false;
        }
    }

    /// <summary>Hinweise von „Fortsetzen“ einer Sitzung: woanders offen, im Hintergrund bzw. verwaist; sonst keiner.</summary>
    private static (string Level, string Text)? SessionResumeHint(CentralActionOutcome outcome) => outcome switch
    {
        CentralActionOutcome.Elsewhere => ("info", HostTexts.CentralSessionElsewhere),
        CentralActionOutcome.InBackground => ("info", HostTexts.CentralSessionInBackground),
        CentralActionOutcome.Gone => ("info", HostTexts.CentralSessionGone),
        _ => null,
    };

    /// <summary>„Fortsetzen“ nach CentralSessionActions.ResumeAsync (Kopf); Hinweise (<paramref name="hintFor"/>, sonst die
    /// Sätze der Sitzungen) und Zeilen je Ausgang. Gibt den Ausgang zurück (null nach einer Ausnahme oder beim Schließen).
    /// Wirft nie; die Sperre setzt der Aufrufer.</summary>
    private async Task<CentralActionOutcome?> RunResumeAsync(string type, string sessionId, string? cwdHint,
                                      Func<CentralActionOutcome, (string Level, string Text)?>? hintFor = null)
    {
        try
        {
            var outcome = await CentralSessionActions.ResumeAsync(sessionId, ActionSteps(type, sessionId, cwdHint),
                                                                  _sessionsLifetime.Token, _frames);
            ApplyFrameChange();
            var hint = (hintFor ?? SessionResumeHint)(outcome);
            switch (outcome)
            {
                case CentralActionOutcome.FrameRefused:
                    Log.Info($"{LogPrefix}„{type}“: Sitzung im Cockpit offen, Rahmen ungültig (Hinweis gezeigt); nichts bewegt.");
                    break;
                case CentralActionOutcome.BroughtToFront:
                    Log.Info($"{LogPrefix}„{type}“: Sitzung im Cockpit offen, nach vorn geholt statt gestartet.");
                    break;
                case CentralActionOutcome.FrontFailed:
                case CentralActionOutcome.NotFound:
                    Log.Info($"{LogPrefix}„{type}“: Sitzung im Cockpit offen, Cockpit kam nicht nach vorn; kein Start.");
                    _statusWatcher?.Refresh();
                    break;
                case CentralActionOutcome.Elsewhere:
                    Log.Info($"{LogPrefix}„{type}“: Sitzung läuft in einem anderen Programm; kein Start.");
                    break;
                case CentralActionOutcome.InBackground:
                    Log.Info($"{LogPrefix}„{type}“: Sitzung läuft im Hintergrund; kein Start.");
                    break;
                case CentralActionOutcome.Gone:
                    Log.Info($"{LogPrefix}„{type}“: Hintergrund-Sitzung ohne Protokoll, nicht mehr zu öffnen; kein Start.");
                    break;
                // Started, NotStarted: Zeilen und Hinweise schreibt der Start (CentralWindow.Start.cs).
            }
            if (hint is { } shown) Banner(shown.Level, shown.Text);   // nach der Zeile wie bisher
            return outcome;
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested || _startLifetime.IsCancellationRequested)
        {
            // Fenster schließt
            return null;
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}„{type}“ nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
            return null;
        }
    }

    /// <summary>central-continue-last (Kopf): jüngste bekannte Sitzung des Ordners wie „Fortsetzen“; kennt die Zentrale keine,
    /// einmal claude agents frisch, sonst --continue --cockpit-from-start. Nie ein Lauf einer automatischen Aufgabe.</summary>
    private void ContinueLast(string cwd)
    {
        const string type = "central-continue-last";
        if (!AcceptStart(type)) return;
        _ = ContinueLastAsync(type, cwd);
    }

    private async Task ContinueLastAsync(string type, string cwd)
    {
        _startBusy = true;
        try
        {
            // Läufe automatischer Aufgaben sind nie „die letzte Sitzung“ (sie bleiben in der Gruppe „Aufgaben“ fortsetzbar).
            var isRun = await TaskRunFilterAsync();
            if (!StillOpenFor(type)) return;
            var skipped = false;   // bei einer der Wahlen wäre ohne Ausschluss ein Lauf gewählt worden
            string? Pick(Func<Func<string, bool>?, string?> choose)
            {
                var chosen = choose(isRun);
                skipped |= !string.Equals(chosen, choose(null), StringComparison.OrdinalIgnoreCase);
                return chosen;
            }
            var sessionId = Pick(skip => _book.LatestSessionIn(cwd, skip));
            if (sessionId is null && AgentsEnabled)
            {
                var fresh = await FreshAgentsAsync(_sessionsLifetime.Token);
                if (!StillOpenFor(type)) return;
                sessionId = Pick(skip => _book.LatestSessionIn(cwd, skip));
                // gescheitert → die jüngste Sitzung des Ordners aus der letzten gelungenen Liste (höchstens 5 min alt).
                if (sessionId is null && fresh.State == CentralAgentsStates.Failed
                    && CentralSessionActions.AgentsForCheck(fresh, _agentsQuery.LastGood()) is { } last)
                    sessionId = Pick(skip => CentralSessionActions.LatestInAgents(last, cwd, skip));
            }
            if (skipped) Log.Info($"{LogPrefix}„{type}“: Lauf einer automatischen Aufgabe übergangen.");
            if (sessionId is not null)
            {
                Log.Info($"{LogPrefix}„{type}“ mit der jüngsten bekannten Sitzung des Ordners.");
                await RunResumeAsync(type, sessionId, cwd);   // die Liste dieses Klicks ist jünger als 10 s und gilt dort weiter
                return;
            }
            Log.Info($"{LogPrefix}„{type}“ ohne bekannte Sitzung des Ordners: --continue.");
            await CheckAndStartAsync(type, StartPlan.ContinueLast, () => FolderFor(cwd), () =>
            {
                Banner("warn", HostTexts.StartFolderNotFound(cwd));
                RefreshStartData();
            });
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested)
        {
            // Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}„{type}“ nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        finally
        {
            _startBusy = false;
        }
    }

    /// <summary>Start-Schritt von „Fortsetzen“ (UI-Thread): Claude, Ordner der Sitzung, dann --resume ‹id›, mit
    /// <paramref name="frame"/> dazu --cockpit-frame; Prozessnummer des neuen Cockpits oder null. Hinweise mit
    /// scope „frame“ nur aus einem Ablauf des Rahmens, nicht aus „Fortsetzen“.</summary>
    private async Task<int?> StartResumedAsync(string type, string sessionId, string? cwdHint, PixelRect? frame, bool inFrameFlow)
    {
        var cwd = cwdHint ?? _book.Find(sessionId)?.Cwd;
        var probe = _probe ??= new PrerequisiteProbe(Log, _discovery);
        var config = Config;
        var (canStart, folder) = await Task.Run(() =>
        {
            var found = probe.CanFindClaude(config);
            return (found, found ? FolderFor(cwd) : null);
        }, _startLifetime.Token);
        if (!StillOpenFor(type)) return null;
        var scope = inFrameFlow ? HostMessages.FrameScope : null;   // nur Abläufe des Rahmens
        if (!canStart)
        {
            ClaudeMissingForStart(type, scope);
            return null;
        }
        if (folder is null)
        {
            Log.Info($"{LogPrefix}„{type}“ ohne vorhandenen Ordner der Sitzung; kein Start.");
            Banner("warn", cwd is null ? HostTexts.CentralSessionNoFolder : HostTexts.StartFolderNotFound(cwd), scope);
            if (cwd is not null) RefreshStartData();
            return null;
        }
        return await LaunchAsync(type, folder, StartPlan.Resume(sessionId), frame, scope);
    }

    /// <summary>central-attach (Kopf): ein Start zur Zeit (CentralStartGate), dann CentralSessionActions.AttachAsync – hängt
    /// schon ein lebendes Cockpit an dieser Hintergrund-Sitzung, kommt es nach vorn, sonst wie
    /// central-new mit attach ‹Kurzkennung›.</summary>
    private void Attach(string backgroundId, string cwd)
    {
        const string type = "central-attach";
        if (!AcceptStart(type)) return;
        _ = AttachAsync(type, backgroundId, cwd);
    }

    private async Task AttachAsync(string type, string backgroundId, string cwd)
    {
        _startBusy = true;
        try
        {
            var steps = ActionSteps(type) with
            {
                Start = _ => IsStarted(Dispatcher.InvokeAsync(() => StartAttachedAsync(type, backgroundId, cwd, null)).Task.Unwrap()),
                StartFramed = (rect, _) => Dispatcher.InvokeAsync(() => StartAttachedAsync(type, backgroundId, cwd, rect)).Task.Unwrap(),
            };
            var outcome = await CentralSessionActions.AttachAsync(backgroundId, steps, _sessionsLifetime.Token, _frames);
            ApplyFrameChange();
            switch (outcome)
            {
                case CentralActionOutcome.FrameRefused:
                    Log.Info($"{LogPrefix}„{type}“: Cockpit schon angehängt, Rahmen ungültig (Hinweis gezeigt); nichts bewegt.");
                    break;
                case CentralActionOutcome.BroughtToFront:
                    Log.Info($"{LogPrefix}„{type}“: Hintergrund-Sitzung schon in einem Cockpit angehängt, nach vorn geholt statt gestartet.");
                    break;
                case CentralActionOutcome.FrontFailed:
                case CentralActionOutcome.NotFound:
                    Log.Info($"{LogPrefix}„{type}“: Hintergrund-Sitzung schon in einem Cockpit angehängt, Cockpit kam nicht nach vorn; kein Start.");
                    _statusWatcher?.Refresh();
                    break;
                // Started, NotStarted: Zeilen und Hinweise schreibt der Start (StartAttachedAsync, LaunchAsync).
            }
        }
        catch (OperationCanceledException) when (_sessionsLifetime.IsCancellationRequested || _startLifetime.IsCancellationRequested)
        {
            // Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}„{type}“ nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        finally
        {
            _startBusy = false;
        }
    }

    /// <summary>Start-Schritt von „Anhängen“ (UI-Thread; wie central-new): Claude, Ordner nach UrlPolicy und TargetFolder, dann
    /// attach ‹Kurzkennung›, mit <paramref name="frame"/> dazu --cockpit-frame; Prozessnummer oder null.
    /// „Anhängen“ ist kein Ablauf des Rahmens: Hinweise ohne scope.</summary>
    private async Task<int?> StartAttachedAsync(string type, string backgroundId, string cwd, PixelRect? frame)
    {
        var probe = _probe ??= new PrerequisiteProbe(Log, _discovery);
        var config = Config;
        var (canStart, folder) = await Task.Run(() =>
        {
            var found = probe.CanFindClaude(config);
            return (found, found ? FolderFor(cwd) : null);
        }, _startLifetime.Token);
        if (!StillOpenFor(type)) return null;
        if (!canStart)
        {
            ClaudeMissingForStart(type);
            return null;
        }
        if (folder is null)
        {
            Log.Info($"{LogPrefix}„{type}“ ohne vorhandenen Ordner; kein Start.");
            Banner("warn", HostTexts.StartFolderNotFound(cwd));
            RefreshStartData();   // die Liste zeigt den Ordner dann als „nicht gefunden“
            return null;
        }
        return await LaunchAsync(type, folder, StartPlan.Attach(backgroundId), frame);
    }

    /// <summary>Ordner nach UrlPolicy und TargetFolder; keiner → null.</summary>
    private static string? FolderFor(string? cwd) =>
        UrlPolicy.CheckLocalPath(cwd) is { } checkedPath ? HandoffArguments.TargetFolder(checkedPath, Directory.Exists) : null;
}
