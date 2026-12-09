// McpContext.cs – Umgebung der Werkzeuge von „cockpit-aufgaben“: Orte, Ordner neuer Aufgaben, Uhr, Zone, Prüfungen, Protokoll
// Stand: 2026-11-18
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Umgebung der Werkzeuge (Regeln im Kopf der Datei).</summary>
public sealed record McpContext(
    AutoTaskPaths Paths,
    string Folder,
    TimeProvider Time,
    TimeZoneInfo Zone,
    Func<string, bool> DirectoryExists,
    Func<bool> RunnerMutexFree,
    Func<TimeSpan, CancellationToken, Task> Delay,
    Action<string> Log)
{
    /// <summary>Mutex der Aufgaben-Datei beim Ändern; Tests setzen einen eigenen Namen.</summary>
    public string TasksMutexName { get; init; } = AutoTaskStore.MutexName;

    /// <summary>Wer führt aus, aus Sicht des Servers: Mutex des Ausführers frei →
    /// <see cref="AutoTaskRunnerState.None"/>, belegt → <see cref="AutoTaskRunnerState.Other"/> – „self“ und „off“ gibt es für
    /// den Server nicht (er ist kein Cockpit). Wirft <see cref="RunnerMutexFree"/>, gilt der Mutex als belegt, wie ein Fehler
    /// beim Öffnen in AutoTaskRunnerProbe.IsFree.</summary>
    internal AutoTaskRunnerState Runner()
    {
        try
        {
            return RunnerMutexFree() ? AutoTaskRunnerState.None : AutoTaskRunnerState.Other;
        }
        catch (Exception)
        {
            return AutoTaskRunnerState.Other;
        }
    }
}
