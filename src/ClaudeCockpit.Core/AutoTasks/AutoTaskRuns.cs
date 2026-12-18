// AutoTaskRuns.cs – Zählung der laufenden Läufe automatischer Aufgaben (für den Update-Dialog)
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Zählung der lebenden offenen Läufe (Regeln im Kopf der Datei).</summary>
public static class AutoTaskRuns
{
    /// <summary>Zahl der Läufe aus <paramref name="openRecords"/>, die <see cref="AutoTaskRunPolicy.Orphan"/> als lebend erkennt.</summary>
    public static int CountRunning(IEnumerable<AutoTaskRunRecord> openRecords, Func<int, long, bool> isAlive)
    {
        ArgumentNullException.ThrowIfNull(openRecords);
        ArgumentNullException.ThrowIfNull(isAlive);
        var count = 0;
        foreach (var record in openRecords)
        {
            if (record.Ended is not null) continue;   // ein beendeter Lauf ist keine Waise (Orphan würfe)
            var alive = record is { Pid: { } pid, ProcessCreatedUtcTicks: { } ticks } && isAlive(pid, ticks);
            if (AutoTaskRunPolicy.Orphan(record, alive) == OrphanAction.Adopt) count++;
        }
        return count;
    }
}
