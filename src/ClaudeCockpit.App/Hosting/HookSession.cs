// HookSession.cs – Cockpit-Hooks einer Sitzung: HookServer mit Token, Sitzungsdatei, AgentTracker
// Stand: 2026-12-21
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Mcp;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.App.Hosting;

internal sealed class HookSession : IAsyncDisposable
{
    private readonly FileLog _log;
    private readonly object _applyGate = new();
    private readonly HookPeerProbe _probe;
    private readonly Lock _conflictGate = new();
    private readonly FailureLogGate _conflicts = new();   // unter _conflictGate (nicht threadsicher)
    private HookServer? _server;
    private FileStream? _settingsHandle;
    private string? _writtenJson;   // Inhalt der geschriebenen Sitzungsdatei (für DefuseSettings; trägt das Token)
    private string? _mcpConfigPath; // geschriebene mcp.json; nur bei McpAttached gesetzt
    private string? _mcpConfigText; // ihr Text, für WriteMcpConfig; nie ins Protokoll
    private bool _mcpTasksAttached; // der Aufgaben-Server hängt an
    private int _port;
    private int _disposed; // 1 ab dem Anfang von DisposeAsync
    private int _defused;  // 1 ab dem ersten Aufruf von DefuseSettings
    private Func<bool, string?>? _planSettings; // Sitzungsdatei neu planen mit FocusView; nur mit geschriebener Datei

    private HookSession(AgentTracker tracker, FileLog log)
    {
        Tracker = tracker;
        _log = log;
        _probe = new HookPeerProbe(log);
    }

    /// <summary>Tracker der Sitzung (auch ohne aktive Hooks: Ende von Claude, Zustand „off“).</summary>
    public AgentTracker Tracker { get; }

    /// <summary>Feeder des Reiters „Nutzung“: lebt wie der Tracker; OnHook reicht
    /// InstructionsLoaded hinein (OfferHook, threadsicher), alles andere tut der UsageReportService.</summary>
    public UsageFeeder UsageFeed { get; } = new(new UsageLedger());

    /// <summary>Fakten aus den Hooks für die Wechsel-Automatik: OnHook füttert sie unter
    /// _applyGate nach dem Tracker; Leser rufen nur Snapshot() (threadsicher).</summary>
    public SessionSwitchHookFacts SwitchFacts { get; } = new();

    /// <summary>Port des HookServers; null ohne aktive Cockpit-Hooks (der Server ist dann freigegeben).</summary>
    public int? Port => HooksActive ? _port : null;

    /// <summary>Die Cockpit-Hooks wirken (Claude bekommt die Sitzungsdatei, der Server läuft).</summary>
    public bool HooksActive { get; private set; }

    /// <summary>Argumente für Claude: die Nutzer-Argumente mit der Sitzungsdatei bzw. unverändert.</summary>
    public IReadOnlyList<string> ClaudeArgs { get; private set; } = [];

    /// <summary>Pfad der geschriebenen Sitzungsdatei; null, wenn keine geschrieben wurde.</summary>
    public string? SettingsPath { get; private set; }

    /// <summary>Hinweise für das Fenster (banner „warn“). Nennen Werte des Nutzers: nie ins Protokoll.</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    /// <summary>Mindestens ein MCP-Server des Cockpits hängt an: <see cref="ClaudeArgs"/> enthält
    /// <c>--mcp-config ‹mcp.json›</c> unmittelbar vor dem <c>--settings</c> des Cockpits, und die Datei ist geschrieben.
    /// Gilt für alle Starts dieses Terminals.</summary>
    public bool McpAttached { get; private set; }

    public bool RoutineHooksActive { get; private set; }

    /// <summary>Pfad der <c>routine.json</c> im Sitzungsordner; nur bei <see cref="RoutineHooksActive"/>.</summary>
    public string? RoutineFilePath => RoutineIdentity?.Path;

    /// <summary>Schreiber der <c>routine.json</c>; nur bei <see cref="RoutineHooksActive"/>.</summary>
    public RoutineFileWriter? RoutineWriter { get; private set; }

    /// <summary>Wer schreibt wohin: einmal beim Start gebildet, Grundlage jeder späteren Schreibung; nur bei
    /// <see cref="RoutineHooksActive"/>.</summary>
    public RoutineIdentity? RoutineIdentity { get; private set; }

    /// <summary>Die Routine war beim Start gewollt und wirksam: Die
    /// Statuszeile <c>auto</c> wirkt dann wie <c>on</c>. Gleichbedeutend mit <see cref="RoutineHooksActive"/>.</summary>
    internal bool RoutineWantedAtStart => RoutineHooksActive;

    /// <summary>Ein Werkzeug von <c>cockpit-aufgaben</c> wurde benutzt.
    /// Kommt auf einem Threadpool-Thread des HookServers, nie nach dem Freigeben; Empfänger gehen selbst auf ihren
    /// Dispatcher.</summary>
    public event Action? TasksToolUsed;

    /// <summary>Richtet die Cockpit-Hooks ein (Ablauf im Kopf der Datei). Wirft nie.</summary>
    /// <param name="taskPaths">Orte der automatischen Aufgaben (<c>StartupState.TaskPaths</c>); null = keine, dann hängt
    /// der Server nicht an.</param>
    /// <param name="tasksData">Wert von <c>--cockpit-tasks-data</c> (geht als <c>--tasks-data</c> an den Server); null
    /// ohne Prüf-Option.</param>
    /// <param name="statsData">Wert von <c>--cockpit-stats-data</c>; null ohne Prüf-Option (dann <c>StatsPaths.Default</c>).</param>
    /// <param name="cockpitsDir">Wert von <c>--cockpit-cockpits-dir</c>: Der Statistik-Server bekommt dann zusammen mit
    /// <paramref name="statsData"/> den Mutex der Prüf-Zentrale (<c>--central-mutex</c>); null ohne Prüf-Option.</param>
    public static HookSession Start(CockpitConfig config, string workingDirectory, IReadOnlyList<string> claudeArgs, FileLog log,
                                    AutoTaskPaths? taskPaths = null, string? tasksData = null, string? statsData = null,
                                    string? cockpitsDir = null)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // Ohne vollständigen Pfad keine Sitzungsordner: Ein relativer Pfad landete im Arbeitsordner des Nutzers.
        var foldersUsable = Path.IsPathFullyQualified(localAppData);
        if (foldersUsable)
            StartCleanup(SessionFolders.Root(localAppData), log);
        else
            log.Warn("Ordner LocalAppData unbekannt; keine Sitzungsordner.");

        // Arbeitsordner = Wurzel der Workfiles
        var options = TrackerOptions.FromConfig(config) with { WorkingDirectory = workingDirectory };
        var session = new HookSession(new AgentTracker(options, log: text => log.Info("Tracker: " + text)), log);

        var token = HookToken.Create();
        var server = new HookServer(token, session.OnHook, log.Info, probe: session._probe.Probe, warn: log.Warn,
                                    onStatusLine: session.OnStatusLine);
        session._server = server;
        var serverStarted = false;
        try
        {
            server.Start(0);
            session._port = server.Port;
            serverStarted = true;
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException)
        {
            var code = ex is SocketException socket ? $", {socket.SocketErrorCode}" : "";
            log.Error($"HookServer startet nicht ({ex.GetType().Name}{code}).");
        }

        // %SystemRoot%\System32 über die Shell-API (nicht über die Variable); nur ein vollständiger Pfad, sonst suchte
        // File.Exists bzw. Claude „curl.exe“ im Arbeitsordner.
        string? curl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe");
        if (!Path.IsPathFullyQualified(curl) || !File.Exists(curl))
        {
            curl = null;
            log.Warn("curl.exe fehlt; SessionStart erreicht das Cockpit nicht.");
        }
        var curlVariables = false;
        if (curl is not null)
        {
            var version = CurlVersion(curl);
            curlVariables = HookSettingsBuilder.CurlSupportsVariables(version);
            log.Info(version is null
                ? $"curl.exe ohne Versionsangabe: Kopfzeile {HookServer.JobHeader} leer (wie curl vor 8.3)."
                : curlVariables
                    ? $"curl.exe {version.ToString(3)}: Kopfzeile {HookServer.JobHeader} über --variable."   // de: Protokoll
                    : $"curl.exe {version.ToString(3)}: Kopfzeile {HookServer.JobHeader} leer (curl vor 8.3).");
        }

        // Nutzung: Weiterleitung der Statuszeile vorbereiten. Derselbe
        // Sitzungsordner für statusline.json und hooks.json.
        var sessionFolder = Guid.NewGuid();
        var routineEntry = SessionSwitchSettings.From(config, workingDirectory, "");
        var routineExe = Path.Combine(AppContext.BaseDirectory, HandoverDefaults.ExeName);
        var routineExeExists = routineEntry.Routine && File.Exists(routineExe);
        var routineAtStart = routineExeExists;   // routineExeExists ist nur bei routine true wahr
        var routinePath = foldersUsable
            ? Path.Combine(Path.GetDirectoryName(SessionFolders.SettingsPath(localAppData, sessionFolder))!, HandoverDefaults.RoutineFileName)
            : null;
        var statusLine = serverStarted && foldersUsable
            ? PrepareStatusLine(config, workingDirectory, claudeArgs, server.BaseUrl, token,
                                SessionFolders.StatusLinePath(localAppData, sessionFolder), routineAtStart, log)
            : new StatusLinePrepared(null, null, StatusLineSetup.HooksOff);

        // Aufgaben für Claude: Schalter einmal beim Start, dann Strict,
        // Orte, Exe. null = anhängen; die vierte Hook-Gruppe kommt dann in die Sitzungsdatei.
        var mcpExe = Path.Combine(AppContext.BaseDirectory, McpConfigFile.ServerExeName);
        var mcpExeExists = File.Exists(mcpExe);
        var tasksReason = McpAttach.Check(config.TasksMcp, taskPaths is not null, mcpExeExists, claudeArgs);
        // Statistik für Claude: eigener Schalter, einmal beim Start wie tasks.mcp, eigener Grund in
        // derselben Reihenfolge; dieselbe exe. Ihr Grund entscheidet nie über die vierte Hook-Gruppe (nur Werkzeuge der Aufgaben).
        var statsReason = McpAttach.CheckStats(config.StatsMcp, McpAttach.HasStatsPath(statsData, localAppData), mcpExeExists, claudeArgs);

        SettingsPlan? plan = null;
        if (serverStarted)
        {
            try
            {
                var hookOptions = new HookSettingsOptions
                {
                    BaseUrl = server.BaseUrl, Token = token, CurlPath = curl, CurlSupportsVariables = curlVariables,
                    StatusLineCommand = statusLine.Command, TasksTools = tasksReason is null,
                    FocusView = config.TerminalFocusView,   // gilt ab dem nächsten Start von Claude
                    Handover = routineAtStart && routinePath is not null ? new HandoverHook(routineExe, routinePath) : null,
                };
                plan = SettingsMerge.Plan(claudeArgs, HookSettingsBuilder.Build(hookOptions), workingDirectory, SettingsMerge.ReadFile);
                // „Neu starten“ plant mit dem dann gültigen Schalter neu (RewriteSettingsForRestart); dieselben Optionen.
                session._planSettings = focus => SettingsMerge.Plan(claudeArgs, HookSettingsBuilder.Build(hookOptions with { FocusView = focus }),
                                                                    workingDirectory, SettingsMerge.ReadFile).SettingsJson;
            }
            catch (Exception ex)
            {
                // Laut Vertrag wirft Plan nur bei Programmierfehlern; Start soll trotzdem nie werfen. Ohne Plan
                // entscheidet HookSetup wie bei einem gescheiterten Server.
                log.Error($"Sitzungsdatei nicht geplant: {ex.GetType().Name}\n{ex.StackTrace}");
            }
        }

        string? writtenPath = null;
        if (plan?.SettingsJson is { } json)
        {
            if (foldersUsable)
                writtenPath = session.WriteSettings(SessionFolders.SettingsPath(localAppData, sessionFolder), json);
            else
                log.Error("Sitzungsdatei nicht geschrieben (kein Ordner LocalAppData).");
        }

        // mcp.json nur mit geschriebener Sitzungsdatei, sobald mindestens ein Server anhängt.
        string? mcpPath = null, mcpText = null, mcpFailure = null;
        if ((tasksReason is null || statsReason is null) && writtenPath is not null)
        {
            try
            {
                var path = SessionFolders.McpConfigPath(localAppData, sessionFolder);
                var centralMutex = statsData is not null && cockpitsDir is not null ? CockpitStatusPaths.CentralMutexName(cockpitsDir) : null;
                var servers = new List<McpServerEntry>(2);
                if (tasksReason is null) servers.Add(McpConfigFile.TasksEntry(workingDirectory, tasksData, UiText.Language));
                if (statsReason is null) servers.Add(McpConfigFile.StatsEntry(workingDirectory, statsData, centralMutex, UiText.Language));
                var text = McpConfigFile.BuildServers(mcpExe, servers);
                if (WriteMcpFile(path, text) is { } errorType)
                {
                    mcpFailure = McpAttach.NotWritten(errorType);
                }
                else
                {
                    mcpPath = path;
                    mcpText = text;
                }
            }
            catch (Exception ex)
            {
                // Laut Vertrag werfen BuildServers, die Einträge und CentralMutexName nur bei Programmierfehlern (leere
                // Werte, Ordner nicht voll qualifiziert – LaunchOptions lässt beides nicht zu); Start soll trotzdem nie werfen.
                log.Error($"mcp.json nicht erstellt: {ex.GetType().Name}\n{ex.StackTrace}");
                mcpFailure = McpAttach.NotWritten(ex.GetType().Name);
            }
        }

        var result = HookSetup.Decide(claudeArgs, serverStarted, plan, writtenPath, mcpPath);
        session.ClaudeArgs = result.ClaudeArgs;
        session.HooksActive = result.HooksActive;
        session.Warnings = result.Warnings;
        session.SettingsPath = writtenPath;
        session.McpAttached = result.McpAttached;
        if (result.McpAttached)
        {
            session._mcpConfigPath = mcpPath;
            session._mcpConfigText = mcpText;
        }
        if (result.HooksActive)
        {
            log.Info($"Sitzungsdatei: „{writtenPath}“ (Cockpit-Hooks aktiv).");
        }
        else
        {
            log.Info("Cockpit-Hooks aus.");
            session._server = null;
            _ = DisposeServerAsync(server, log); // ohne Warten: es kommen keine Ereignisse
        }
        session.StartRoutine(config, routineEntry, routineExeExists, routinePath, result.HooksActive, workingDirectory);
        // Je Server eine Zeile aus seinem eigenen Grund: angehängt nur, wenn die mcp.json an Claude
        // geht und der eigene Grund null ist; sonst der von Check bzw. CheckStats, dann der Schreibfehler,
        // sonst fehlte die Sitzungsdatei. Nur Aufgaben an: dieselbe Zeile wie bisher.
        var tasksOutcome = McpAttach.Outcome(tasksReason, result.McpAttached, mcpFailure);
        var statsOutcome = McpAttach.Outcome(statsReason, result.McpAttached, mcpFailure);
        LogMcpLine(log, McpAttach.LogLine(tasksOutcome.Attached, tasksOutcome.Reason), tasksOutcome.Warning);
        LogMcpLine(log, McpAttach.LogLineStats(statsOutcome.Attached, statsOutcome.Reason), statsOutcome.Warning);
        session._mcpTasksAttached = tasksOutcome.Attached;
        session.FinishStatusLine(statusLine, result.HooksActive);
        return session;
    }

    /// <summary>
    /// Sitzungsdatei vor „Neu starten“ mit dem aktuellen Schalter der Fokus-Ansicht neu planen: Nur wenn der neue Text vom geschriebenen abweicht (praktisch: der Schalter hat sich geändert), den Griff
    /// schließen, die Datei atomar ersetzen (<see cref="SessionSettingsFile.Replace"/>) und den Griff wieder öffnen. Nichts
    /// nach <see cref="DefuseSettings"/>, ohne geschriebene Sitzungsdatei oder wenn die Planung scheitert (dann gilt der
    /// bisherige Text). Ins Protokoll nur feste Zeilen, nie Inhalt oder Token. UI-Thread (vor <c>Controller.Restart</c>);
    /// wirft nie.
    /// </summary>
    public void RewriteSettingsForRestart(bool focusView)
    {
        if (Volatile.Read(ref _defused) != 0 || Volatile.Read(ref _disposed) != 0) return;
        if (SettingsPath is not { } path || _writtenJson is not { } written || _planSettings is not { } plan) return;
        try
        {
            if (plan(focusView) is not { } json || json == written) return;
            try
            {
                _settingsHandle?.Dispose();   // sonst scheiterte das Ersetzen an FileShare.Read (wie DefuseSettings)
            }
            catch (Exception ex)
            {
                _log.Error($"Sitzungsdatei nicht geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
            }
            _settingsHandle = null;
            if (SessionSettingsFile.Replace(path, json, SessionSettingsFile.SettingsLabel, _log, out var failure))
            {
                _writtenJson = json;
                _log.Info("Sitzungsdatei vor dem Neustart ersetzt (Fokus-Ansicht).");
            }
            else
            {
                _log.Warn($"Sitzungsdatei vor dem Neustart nicht ersetzt ({failure}); es gilt die bisherige.");
            }
            try
            {
                _settingsHandle = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Sitzungsdatei nicht offen gehalten ({ex.GetType().Name}).");
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Sitzungsdatei vor dem Neustart nicht ersetzt ({ex.GetType().Name}).\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// <c>mcp.json</c> vor „Neu starten“ neu schreiben: nur bei
    /// <see cref="McpAttached"/>, derselbe Text an denselben Pfad wie in <see cref="Start"/>, der Ordner wird vorher
    /// angelegt; sonst still nichts. Ein Fehler nur mit Typ ins Protokoll. UI-Thread (vor <c>Controller.Restart</c>);
    /// wirft nie.
    /// </summary>
    public void WriteMcpConfig()
    {
        if (!McpAttached || _mcpConfigPath is not { } path || _mcpConfigText is not { } text) return;
        try
        {
            // Atomar über eine Datei daneben: Eine Hintergrund-Sitzung, die gerade neu startet, liest nie
            // eine leere oder halbe Datei, und ein Schreibfehler lässt die heile Datei stehen.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!SessionSettingsFile.Replace(path, text, SessionSettingsFile.McpConfigLabel, _log, out var failure))
                _log.Warn(McpAttach.NotWrittenBeforeRestart(_mcpTasksAttached, failure!));
        }
        catch (Exception ex)
        {
            _log.Error($"{McpAttach.NotWrittenBeforeRestart(_mcpTasksAttached, ex.GetType().Name)}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Übergabe-Routine nach <see cref="HookSetup.Decide"/>: Ohne Eintrag
    /// <c>routine</c> tut es nichts (Standard aus, keine Datei, keine Zeile). Mit Eintrag: Protokollzeile; sind Programm da und
    /// Hooks aktiv, die Identität bilden und die erste <c>routine.json</c> neben der Sitzungsdatei schreiben – das
    /// einzige Schreiben außerhalb des Worker-Threads; <see cref="RoutineFileWriter"/> prüft Netzlaufwerk und UNC vor jedem
    /// Zugriff auf den Berichtsordner. Ein Fehler beim Schreiben (nur Typname ins Protokoll) lässt die Hooks stehen: Das
    /// Programm bleibt stumm, bis der Host-Takt die Datei schreibt. Wirft nie.
    /// </summary>
    private void StartRoutine(CockpitConfig config, SessionSwitchSettings entry, bool exeExists, string? routinePath, bool hooksActive,
                              string workingDirectory)
    {
        try
        {
            if (!entry.Routine) return;
            if (!exeExists)
            {
                _log.Info("Übergabe-Routine aus (Programm fehlt).");   // de: Protokoll
                return;
            }
            if (!hooksActive || routinePath is null)
            {
                _log.Info("Übergabe-Routine aus (Hooks aus).");   // de: Protokoll
                return;
            }
            _log.Info("Übergabe-Routine an.");   // de: Protokoll
            RoutineIdentity = new RoutineIdentity(routinePath, Environment.ProcessId, CockpitStartedMs(), workingDirectory, FileLog.DefaultFolder);
            RoutineWriter = new RoutineFileWriter(ArchiveFolderChoice.IsNetworkDrive);
            RoutineHooksActive = true;
            try
            {
                var request = RoutineRequestBuilder.Build(config, entry, RoutineIdentity, UiText.Language, null);
                RoutineWriter.WriteIfNeeded(request);
            }
            catch (Exception ex)
            {
                _log.Warn($"routine.json nicht geschrieben ({ex.GetType().Name}).");   // de: Protokoll
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Übergabe-Routine nicht eingerichtet ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Startzeit dieses Prozesses in Unix-Millisekunden (wie <c>CockpitStatusStore.ProcessStartUtc</c>); fällt sie
    /// nicht lesbar aus, wirft die Methode, und <see cref="StartRoutine"/> richtet die Routine nicht ein.</summary>
    private static long CockpitStartedMs()
    {
        using var process = Process.GetCurrentProcess();
        return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();
    }

    /// <summary>Zeile eines MCP-Servers nach dem Start: Warnung nur, wenn die <c>mcp.json</c> sich nicht schreiben ließ
    /// (<see cref="McpServerOutcome.Warning"/>), sonst Info.</summary>
    private static void LogMcpLine(FileLog log, string line, bool warning)
    {
        if (warning)
            log.Warn(line);
        else
            log.Info(line);
    }

    /// <summary><c>mcp.json</c> als UTF-8 ohne BOM schreiben, den Ordner vorher anlegen (wie <see cref="WriteSettings"/>,
    /// aber ohne offenen Griff). null = geschrieben, sonst der Typname des Fehlers (nur er gehört ins Protokoll).</summary>
    private static string? WriteMcpFile(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ex.GetType().Name;
        }
    }

    /// <summary>Vorbereitete Weiterleitung: <see cref="Command"/> für <c>statusLine.command</c> und die geschriebene
    /// <c>statusline.json</c>, beide null ohne Weiterleitung; <see cref="Decision"/> mit Grund und Hinweis.</summary>
    private sealed record StatusLinePrepared(string? Command, string? ConfigPath, StatusLineDecision Decision);

    private static StatusLinePrepared PrepareStatusLine(CockpitConfig config, string workingDirectory, IReadOnlyList<string> claudeArgs,
                                                        string baseUrl, string token, string configPath, bool routineAtStart, FileLog log)
    {
        try
        {
            // Claudes Ordner wie im Archiv (CLAUDE_CONFIG_DIR, sonst %USERPROFILE%\.claude; nie --cockpit-archive-source,
            // das nur die Quelle des Archivs lenkt). managed settings unter Windows: %ProgramFiles%\ClaudeCode (Doku
            // managed-settings, StatusLineSources); dass Claude den Ordner über %ProgramFiles% bildet, ist Annahme.
            var projects = ClaudeHome.ProjectsDir(null, Environment.GetEnvironmentVariable);
            var claudeHome = projects is null ? null : ClaudeHome.RootOf(projects);
            var managed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClaudeCode", "managed-settings.json");
            var user = StatusLineSetup.FindUser(claudeArgs, workingDirectory, claudeHome, managed, SettingsMerge.ReadFile);
            var forwarder = Path.Combine(AppContext.BaseDirectory, StatusLineForwarding.ExeName);
            var decision = StatusLineSetup.Decide(StatusLineSetup.EffectiveMode(config.UsageStatusLine, routineAtStart), user, File.Exists(forwarder));
            if (!decision.Forward) return new StatusLinePrepared(null, null, decision);

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
                var json = StatusLineForwarding.ToJson(new ForwarderConfig(baseUrl, token, user?.Command));
                File.WriteAllBytes(configPath, new UTF8Encoding(false).GetBytes(json));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return new StatusLinePrepared(null, null, StatusLineSetup.NotWritten(ex.GetType().Name));
            }
            var command = StatusLineSetup.ChooseCommand(forwarder, configPath,
                () => ShortPath.Of(forwarder) is { } exe && ShortPath.Of(configPath) is { } file ? (exe, file) : null,
                () => StatusLineForwarding.FindGitBash() is not null);
            if (command is null)
            {
                DeleteQuietly(configPath);   // keine Sitzungsdatei nennt sie
                return new StatusLinePrepared(null, null, StatusLineSetup.NeedsQuotes);
            }
            return new StatusLinePrepared(command, configPath, decision);
        }
        catch (Exception ex)
        {
            log.Error($"Statuszeile nicht vorbereitet: {ex.GetType().Name}\n{ex.StackTrace}");
            DeleteQuietly(configPath);
            return new StatusLinePrepared(null, null, StatusLineSetup.Failed(ex.GetType().Name));
        }
    }

    /// <summary>Nach <see cref="HookSetup.Decide"/>: ohne aktive Hooks keine Weiterleitung (eine ungenutzte
    /// <c>statusline.json</c> wird gelöscht); Protokollzeile (nur Kennung bzw. Grund) und Zustand für die Balken.</summary>
    private void FinishStatusLine(StatusLinePrepared prepared, bool hooksActive)
    {
        var decision = prepared.Decision.Forward && !hooksActive ? StatusLineSetup.HooksOff : prepared.Decision;
        if (!decision.Forward && prepared.ConfigPath is { } unused) DeleteQuietly(unused);
        _log.Info(decision.LogLine);
        Tracker.Usage.SetForwarding(decision.Forward, decision.Note);
    }

    /// <summary>Eine eigene Datei löschen, ohne Fehler zu melden (sie enthielte das Token, ist aber nur über 127.0.0.1
    /// nutzbar).</summary>
    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // bleibt liegen; wertlos nach dem Ende dieses HookServers
        }
    }

    /// <summary>
    /// Das Ende von Claude an den Tracker melden (auch ohne SessionEnd). Lesethread der Pseudokonsole;
    /// nach dem Freigeben wirkungslos.
    /// </summary>
    public void ProcessExited()
    {
        lock (_applyGate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            Tracker.ProcessExited();
        }
    }

    /// <summary>
    /// Den Start von <c>claude.exe</c> mit seiner Prozessnummer an den Tracker melden. Thread des Starts (UI-Thread); nach dem Freigeben wirkungslos.
    /// </summary>
    public void ProcessStarted(int pid)
    {
        lock (_applyGate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            Tracker.SetLeadProcess(pid);
        }
    }

    /// <summary>
    /// Jeder Start von Claude in der ConPTY mit der Nummer des Kindprozesses (UI-Thread; beim Rückfall über cmd.exe dessen
    /// Nummer): neue Wurzel der Absenderprobe; dann <see cref="AgentTracker.ClaudeStarted"/>. Nach dem Freigeben wirkungslos; wirft nie.
    /// </summary>
    public void ClaudeStarted(int pid)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        _probe.SetRoot(pid);
        lock (_applyGate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            Tracker.ClaudeStarted();
        }
    }

    /// <summary>
    /// Sitzungsdatei entschärfen: den offenen Griff schließen, die Cockpit-Hooks
    /// aus dem geschriebenen Text entfernen (<see cref="SettingsDefuse.Strip"/>) und die Datei damit ersetzen
    /// (<see cref="SessionSettingsFile.Replace"/>); gelöscht wird sie nie. Synchron, nur beim ersten Aufruf wirksam,
    /// wirft nie. Ohne geschriebene Sitzungsdatei schließt es nur den Griff (es gibt keinen).
    /// </summary>
    public void DefuseSettings()
    {
        if (Interlocked.Exchange(ref _defused, 1) != 0) return;
        try
        {
            _settingsHandle?.Dispose();   // sonst scheiterte das eigene Ersetzen an FileShare.Read
        }
        catch (Exception ex)
        {
            _log.Error($"Sitzungsdatei nicht geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        _settingsHandle = null;

        try
        {
            if (SettingsPath is not { } path || _writtenJson is not { } json) return;
            var result = SettingsDefuse.Strip(json);
            if (result is null)
            {
                // Nicht erreichbar: Der Text stammt aus SettingsMerge.Plan (JSON-Objekt, höchstens 2 MiB).
                _log.Warn("Sitzungsdatei nicht entschärft (kein JSON-Objekt); das Aufräumen versucht es nach 2 Tagen.");
                return;
            }
            if (result.Removed == 0) return;
            if (SessionSettingsFile.Replace(path, result.Json, SessionSettingsFile.SettingsLabel, _log, out var failure))
                _log.Info("Sitzungsdatei entschärft (keine Cockpit-Hooks mehr).");
            else
                _log.Warn($"Sitzungsdatei nicht entschärft ({failure}); das Aufräumen versucht es nach 2 Tagen.");
        }
        catch (Exception ex)
        {
            _log.Error($"Sitzungsdatei nicht entschärft ({ex.GetType().Name}); das Aufräumen versucht es nach 2 Tagen.\n{ex.StackTrace}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        // Synchron vor dem ersten await (Kopf der Datei, „DisposeAsync“): zuerst die Sitzungsdatei.
        DefuseSettings();
        try
        {
            if (HooksActive)
            {
                var (count, maxMs) = _probe.Stats;
                _log.Info(string.Create(CultureInfo.InvariantCulture, $"Absenderprobe: {count} Hooks, Höchstwert {maxMs:0.0} ms."));
            }
            _probe.Dispose();
        }
        catch (Exception ex)
        {
            _log.Error($"Absenderprobe nicht freigegeben: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        if (_server is { } server)
        {
            _server = null;
            await DisposeServerAsync(server, _log).ConfigureAwait(false);
        }
        try
        {
            lock (_applyGate)
                Tracker.Dispose();
        }
        catch (Exception ex)
        {
            _log.Error($"Tracker nicht freigegeben: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        // Den Griff der Sitzungsdatei hat DefuseSettings am Anfang geschlossen.
    }

    /// <summary>Ein Hook-Ereignis (Threadpool-Thread des HookServers). Wirft nie: Fehler des Trackers nur mit Typ und
    /// Aufrufliste ins Protokoll.</summary>
    private void OnHook(HookEvent e)
    {
        lock (_applyGate)
        {
            if (Volatile.Read(ref _disposed) != 0) return; // späte Verbindung nach dem Freigeben
            try
            {
                Tracker.Apply(e);
            }
            catch (Exception ex)
            {
                _log.Error($"Tracker: Ereignis {e.EventName} nicht verarbeitet ({ex.GetType().Name})\n{ex.StackTrace}");
            }
            try
            {
                SwitchFacts.Apply(e, Tracker.SessionId);   // Fakten für die Wechsel-Automatik
            }
            catch (Exception ex)
            {
                _log.Error($"Sitzungswechsel: Ereignis {e.EventName} nicht verarbeitet ({ex.GetType().Name})");   // de: Protokoll
            }
            try
            {
                UsageFeed.OfferHook(e);   // nur InstructionsLoaded der eigenen Sitzung
            }
            catch (Exception ex)
            {
                _log.Error($"Nutzung: Ereignis {e.EventName} nicht verarbeitet ({ex.GetType().Name})\n{ex.StackTrace}");
            }
        }
        if (e.EventName == "PostToolUse" && McpProtocol.IsTasksTool(e.ToolName))
            RaiseTasksToolUsed();
        if (e.Origin.Conflict)
            LogConflict(e.Origin, HookPeerRules.MaxDepth);
        if (HostTexts.HookLogLine(e) is { } line)
            _log.Info(line);
    }

    /// <summary><see cref="TasksToolUsed"/> auslösen (Kopf, „Threads“): außerhalb von _applyGate, nicht nach dem Freigeben;
    /// ein Fehler des Empfängers nur mit Typ ins Protokoll. Wirft nie.</summary>
    private void RaiseTasksToolUsed()
    {
        if (Volatile.Read(ref _disposed) != 0 || TasksToolUsed is not { } handler) return;
        try
        {
            handler();
        }
        catch (Exception ex)
        {
            _log.Error($"Aufgaben für Claude: Neulesen nicht angestoßen ({ex.GetType().Name})\n{ex.StackTrace}");
        }
    }

    /// <summary>Eine Statuszeilen-Eingabe vom Weiterleiter an <see cref="UsageState.ApplyStatusLine"/>, unter _applyGate wie
    /// <see cref="OnHook"/>; nach dem Freigeben wirkungslos. <c>Origin.ProcessId</c> ist hier die Nummer des Weiterleiters;
    /// ein Widerspruch wie bei den Hooks, mit der Tiefe der Route. Wirft nie; ohne eigene Protokollzeile je
    /// Aufruf (Claude ruft sie je Antwort).</summary>
    private void OnStatusLine(StatusLineReport report)
    {
        lock (_applyGate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            try
            {
                Tracker.Usage.ApplyStatusLine(report);
            }
            catch (Exception ex)
            {
                _log.Error($"Nutzung: Statuszeile nicht verarbeitet ({ex.GetType().Name})\n{ex.StackTrace}");
            }
        }
        if (report.Origin.Conflict)
            LogConflict(report.Origin, HookPeerRules.StatusLineMaxDepth);
    }

    /// <summary>Warnung bei einem Widerspruch zwischen Kopfzeile und Prozess, gedrosselt (Kopf der Datei, „Protokoll“).
    /// Außerhalb von _applyGate: Die Rückfrage an die Probe liest die Prozessliste. <paramref name="maxDepth"/> = Tiefe
    /// der Route (Hooks <see cref="HookPeerRules.MaxDepth"/>, Statuszeile <see cref="HookPeerRules.StatusLineMaxDepth"/>).</summary>
    private void LogConflict(HookOrigin origin, int maxDepth)
    {
        long count;
        lock (_conflictGate)
        {
            if (!_conflicts.ShouldLog()) return;
            count = _conflicts.Count;
        }
        var own = origin.JobId is not null || (origin.ProcessId is { } pid && _probe.InOwnTree(pid, maxDepth) == true);
        var text = $"Absender widersprüchlich (Kopfzeile {(own ? "gesetzt" : "leer")}, Prozess {(own ? "eigen" : "fremd")}) – gilt als Hintergrund-Sitzung";   // de: Protokoll
        _log.Warn(count == 1 ? text + "." : string.Create(CultureInfo.InvariantCulture, $"{text} ({count}. Widerspruch)."));
    }

    /// <summary>Version von curl.exe aus der Versionsressource (Haupt-, Neben-, Buildnummer); null ohne Angabe. Wirft nie.</summary>
    private static Version? CurlVersion(string curl)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(curl);
            return info.FileMajorPart == 0 && info.FileMinorPart == 0 && info.FileBuildPart == 0
                ? null
                : new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        }
        catch (Exception)
        {
            return null;   // z. B. FileNotFoundException, wenn curl.exe inzwischen fehlt
        }
    }

    /// <summary>Sitzungsdatei schreiben (UTF-8 ohne BOM) und offen halten. Liefert den Pfad oder null, wenn das
    /// Schreiben scheiterte. Lässt sich die geschriebene Datei nur nicht offen halten, gilt sie trotzdem (Claude kann
    /// sie lesen; nur der Schutz vor dem Aufräumen durch ein anderes Cockpit nach 2 Tagen fehlt dann).</summary>
    private string? WriteSettings(string path, string json)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _log.Error($"Sitzungsdatei nicht geschrieben ({ex.GetType().Name}).");
            return null;
        }
        _writtenJson = json;
        try
        {
            _settingsHandle = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Sitzungsdatei nicht offen gehalten ({ex.GetType().Name}).");
        }
        return path;
    }

    private static async Task DisposeServerAsync(HookServer server, FileLog log)
    {
        try
        {
            await server.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Error($"HookServer nicht freigegeben: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Abgelaufene Sitzungsordner aufräumen, ohne den Start aufzuhalten: Sitzungsdateien entschärfen, nie löschen. Wirft nie.</summary>
    private static void StartCleanup(string root, FileLog log) => _ = Task.Run(() =>
    {
        try
        {
            if (!Directory.Exists(root)) return;
            var now = DateTime.UtcNow;
            int defused = 0, entries = 0, folders = 0;
            foreach (var folder in Directory.GetDirectories(root))
            {
                var name = Path.GetFileName(folder);
                try
                {
                    var info = new DirectoryInfo(folder);
                    var lastWrite = info.LastWriteTimeUtc;
                    // Vorab: junge und fremde Ordner nicht auflisten (PlanCleanup prüft dasselbe noch einmal).
                    if (!SessionFolders.IsExpired(name, lastWrite, now)) continue;
                    // Nie in einen Verweis (Junction, symbolischer Link) hinein löschen: PlanCleanup tut dann nichts.
                    var linkFolder = (info.Attributes & FileAttributes.ReparsePoint) != 0;
                    var names = Directory.GetFileSystemEntries(folder).Select(e => Path.GetFileName(e)).ToArray();
                    var plan = SessionFolders.PlanCleanup(name, lastWrite, now, names, linkFolder);
                    if (!plan.Expired) continue;
                    if (plan.CheckSettings && DefuseForCleanup(Path.Combine(folder, SessionFolders.SettingsFileName), name, log))
                        defused++;
                    foreach (var entry in plan.DeleteEntries)
                    {
                        DeleteEntry(Path.Combine(folder, entry));
                        entries++;
                    }
                    if (plan.DeleteFolder)
                    {
                        // Nicht rekursiv: Kam inzwischen etwas hinzu, scheitert es (IOException), und der Ordner bleibt.
                        Directory.Delete(folder, recursive: false);
                        folders++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // DirectoryNotFoundException ist eine IOException (anderes Cockpit war schneller).
                    log.Warn($"Sitzungsordner „{name}“ nicht aufgeräumt ({ex.GetType().Name}).");
                }
            }
            if (defused + entries + folders > 0)
                log.Info($"Sitzungsordner aufgeräumt: {defused} entschärft, {entries} Einträge gelöscht, {folders} leere Ordner entfernt.");
        }
        catch (Exception ex)
        {
            log.Error($"Aufräumen der Sitzungsordner abgebrochen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    });

    /// <summary>Die Sitzungsdatei eines abgelaufenen Ordners entschärfen, wenn sie Cockpit-Hooks trägt. true = ersetzt.
    /// Unlesbar, kein JSON-Objekt, zu groß oder ohne Cockpit-Hooks: unberührt, ohne Protokoll. Ein gescheitertes Ersetzen
    /// (z. B. der offene Griff eines laufenden Cockpits) nur mit Name und Typ.</summary>
    private static bool DefuseForCleanup(string path, string name, FileLog log)
    {
        if (SessionSettingsFile.ReadForCleanup(path) is not { } text || !SettingsDefuse.MentionsCockpit(text)) return false;
        if (SettingsDefuse.Strip(text) is not { Removed: > 0 } result) return false;
        if (SessionSettingsFile.Replace(path, result.Json, SessionSettingsFile.SettingsLabel, log, out var failure)) return true;
        log.Warn($"Sitzungsordner „{name}“ nicht entschärft ({failure}).");
        return false;
    }

    /// <summary>Einen Eintrag eines abgelaufenen Ordners löschen: Unterordner rekursiv, sonst die Datei. Directory.Delete
    /// folgt keinem Verweis (Junction, symbolischer Link), es entfernt nur den Verweis (Doku Directory.Delete(String,
    /// Boolean), Remarks: „This method does not recurse through the reparse point.“, abgerufen 2026-11-07).</summary>
    private static void DeleteEntry(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else File.Delete(path);
    }
}
