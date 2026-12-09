// CockpitExitTargets.cs – auf welche Prozesse die Zentrale nach dem Lesen der Statusdateien wartet
// Stand: 2026-11-20
namespace ClaudeCockpit.Core.Central;

/// <summary>Prozesse, auf deren Ende die Zentrale wartet (Kopf).</summary>
public static class CockpitExitTargets
{
    /// <summary>Ziele aus den gelesenen Statusdateien, in der Reihenfolge der Liste.</summary>
    public static IReadOnlyList<(int Pid, long Started)> Of(IEnumerable<CockpitStatus> statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        var seen = new HashSet<(int, long)>();
        var targets = new List<(int Pid, long Started)>();
        foreach (var status in statuses)
        {
            if (status is not { Kind: CockpitStatusKinds.Session } || status.Pid < 1) continue;
            if (seen.Add((status.Pid, status.Started))) targets.Add((status.Pid, status.Started));
        }
        return targets;
    }

    /// <summary>Was dazukommt und was wegfällt (Kopf).</summary>
    public static (IReadOnlyList<(int Pid, long Started)> Add, IReadOnlyList<(int Pid, long Started)> Remove) Diff(
        IEnumerable<(int Pid, long Started)> watched, IReadOnlyList<(int Pid, long Started)> wanted)
    {
        ArgumentNullException.ThrowIfNull(watched);
        ArgumentNullException.ThrowIfNull(wanted);
        var have = watched.ToList();
        var want = wanted.ToHashSet();
        var haveSet = have.ToHashSet();
        return (wanted.Where(t => !haveSet.Contains(t)).Distinct().ToList(), have.Where(t => !want.Contains(t)).ToList());
    }
}
