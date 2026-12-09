// Program.cs – Einstieg von cockpit-mcp.exe: MCP-Server „cockpit-aufgaben“ und, mit
//        --server statistik, „cockpit-statistik“
// Stand: 2026-12-05
using System.Globalization;
using System.Text;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Mcp;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Mcp;

var started = DateTime.UtcNow;
var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

McpServerOptions options;
try
{
    options = McpServerOptions.Parse(args, Path.GetTempPath(), appData, localAppData);
}
catch (McpOptionsException e)
{
    if (McpServerOptions.ErrorLogFolder(args, localAppData) is { } errorLogFolder)
        new McpLog(errorLogFolder).Error($"Ungültige Argumente: {e.Message} Ende (Exit 2).");
    WriteError("cockpit-mcp: " + e.Message);
    return 2;
}

UiText.SetProcess(options.Language, UiLanguageRules.FormatCulture(options.Language, CultureInfo.CurrentCulture));

var log = new McpLog(options.LogFolder(localAppData));
var statistics = options.Server == McpServerOptions.StatsServerName;

var programFolder = (Environment.ProcessPath is { } exe ? Path.GetDirectoryName(exe) : null) ?? AppContext.BaseDirectory;
var signalFile = Path.Combine(programFolder, McpStopSignal.FileName);

var version = VersionText.Format(typeof(McpLog).Assembly.GetName().Version);
McpDispatcher dispatcher;
if (statistics)
{
    log.Info($"Start Statistik (Prüf-Datenordner {(options.StatsData is null ? "nein" : "ja")}).");
    var database = options.StatsDatabase(localAppData);
    var standPath = StatsPaths.StandPath(database);
    var requestsFolder = StatsPaths.RequestsFolder(database);
    var reportPath = StatsPaths.ReportPath(database);
    var mutexName = options.CentralMutex ?? CockpitStatusPaths.CentralMutexName(null);
    var statsContext = new StatsMcpContext(database, options.Folder, TimeProvider.System, TimeZoneInfo.Local,
        ct => StatsRefreshClient.EnsureAsync(standPath, requestsFolder, () => CentralRunning(mutexName), TimeProvider.System,
            (delay, token) => Task.Delay(delay, token), ct),
        () => StatsStandFile.Read(standPath), () => StatsHintReportFile.Read(reportPath), log.Info);
    dispatcher = new McpDispatcher(new StatsTools(statsContext),
        new McpServerInfo(version, StatsMcpTexts.Instructions) { Name = McpProtocol.StatsServerName }, log.Info);
}
else
{
    var paths = options.Paths(appData, localAppData);
    log.Info($"Start (Prüf-Datenordner {(options.TasksData is null ? "nein" : "ja")}).");
    var context = new McpContext(paths, options.Folder, TimeProvider.System, TimeZoneInfo.Local, Directory.Exists,
        () => AutoTaskRunnerProbe.IsFree(paths.RunnerMutexName), (delay, ct) => Task.Delay(delay, ct), log.Info);
    dispatcher = new McpDispatcher(new McpTools(context), new McpServerInfo(version, McpTexts.Instructions), log.Info);
}

var exitCode = await McpServerLoop.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), dispatcher,
    StopRequested, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), CancellationToken.None);
log.Info(exitCode != 0 ? "Ende (Lesen oder Schreiben gescheitert)."
         : StopRequested() ? "Ende (Signal)."
         : "Ende (Eingabe zu Ende).");
return exitCode;

// Signaldatei neben der exe: Zeitpunkt frisch lesen, Regel in McpStopSignal.
bool StopRequested()
{
    var file = new FileInfo(signalFile);
    return McpStopSignal.IsRequested(file.Exists ? file.LastWriteTimeUtc : null, DateTime.UtcNow, started);
}

// Läuft die Zentrale? Nur öffnen und sofort freigeben, nie anlegen. Kein Zugriff auf den Mutex, der aber da ist,
// heißt: die Zentrale läuft.
static bool CentralRunning(string name)
{
    try
    {
        if (!Mutex.TryOpenExisting(name, out var mutex)) return false;
        mutex.Dispose();
        return true;
    }
    catch (UnauthorizedAccessException)
    {
        return true;
    }
}

// Der eine Fehlerweg nach stderr: UTF-8 roh, eine Zeile mit \n, nie die Codepage der Konsole.
static void WriteError(string text)
{
    try
    {
        var stderr = Console.OpenStandardError();
        stderr.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text.ReplaceLineEndings(" ") + "\n"));
        stderr.Flush();
    }
    catch (IOException)
    {
        // stderr geschlossen: nichts zu tun.
    }
}
