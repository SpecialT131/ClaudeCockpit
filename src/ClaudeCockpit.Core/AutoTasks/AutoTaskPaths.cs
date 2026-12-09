// AutoTaskPaths.cs – Orte der automatischen Aufgaben: Aufgaben-Datei, Ordner der Läufe, Wünsche, Hinweise, Mutex des
//                    Ausführers
// Stand: 2026-11-28
using System.Security.Cryptography;
using System.Text;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Orte der automatischen Aufgaben. <see cref="Testing"/> = über die Prüf-Option.</summary>
public sealed record AutoTaskPaths(
    string TasksFile,
    string RunsRoot,
    string RequestsFolder,
    string NoticesFile,
    string RunnerMutexName,
    bool Testing)
{
    /// <summary>Mutex, den das ausführende Cockpit hält.</summary>
    public const string DefaultRunnerMutexName = @"Local\ClaudeCockpit.AutoTaskRunner";

    private const string RunsFolderName = "task-runs";
    private const string RequestsFolderName = "requests";
    private const string NoticesFileName = "notices.json";
    private const string QueueFileName = "queue.json";

    /// <summary>Dauerhafte Liste der Aufgabensitzungen (<c>‹RunsRoot›\task-sessions.json</c>, <see cref="AutoTaskSessionList"/>).</summary>
    public string SessionsFile => Path.Combine(RunsRoot, AutoTaskSessionList.FileName);

    /// <summary>Warteschlange des Ausführers.
    /// Aus <see cref="RunsRoot"/> abgeleitet, kein eigener Wert des Datensatzes.</summary>
    public string QueueFile => Path.Combine(RunsRoot, QueueFileName);

    /// <summary>Die Orte des Benutzers unter <paramref name="appData"/> (Roaming) und <paramref name="localAppData"/>.</summary>
    public static AutoTaskPaths Default(string appData, string localAppData)
    {
        ArgumentNullException.ThrowIfNull(appData);
        ArgumentNullException.ThrowIfNull(localAppData);
        var runs = Path.Combine(localAppData, "ClaudeCockpit", RunsFolderName);
        return new AutoTaskPaths(
            AutoTaskStore.DefaultPath(appData), runs, Path.Combine(runs, RequestsFolderName),
            Path.Combine(runs, NoticesFileName), DefaultRunnerMutexName, Testing: false);
    }

    /// <summary>Alles unter <paramref name="folder"/>, Mutex <c>Local\ClaudeCockpit.AutoTaskRunner.‹8 Hex›</c>.</summary>
    public static AutoTaskPaths ForTesting(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!Path.IsPathFullyQualified(folder))
            throw new ArgumentException("Der Ordner der Prüf-Option muss ein voller Pfad sein.", nameof(folder));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant()));
        var runs = Path.Combine(root, RunsFolderName);
        return new AutoTaskPaths(
            Path.Combine(root, "tasks.json"), runs, Path.Combine(runs, RequestsFolderName),
            Path.Combine(runs, NoticesFileName), DefaultRunnerMutexName + "." + Convert.ToHexStringLower(hash, 0, 4),
            Testing: true);
    }
}
