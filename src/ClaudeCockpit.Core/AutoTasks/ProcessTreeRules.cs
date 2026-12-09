// ProcessTreeRules.cs – Welche Prozesse zum Baum eines Laufs gehören: Nachkommen über Elternnummern und Startzeiten
// Stand: 2026-11-17
namespace ClaudeCockpit.Core.AutoTasks;

public static class ProcessTreeRules
{
    /// <summary>
    /// Nachkommen von <paramref name="rootPid"/> nach <paramref name="parents"/> (Nummer → Elternnummer), tiefste zuerst,
    /// ohne die Wurzel. <paramref name="createdUtcTicks"/> liefert die Startzeit eines Prozesses (null = unbekannt).
    /// Regeln im Kopf der Datei.
    /// </summary>
    public static IReadOnlyList<int> Descendants(int rootPid, IReadOnlyDictionary<int, int> parents,
        Func<int, long?> createdUtcTicks)
    {
        ArgumentNullException.ThrowIfNull(parents);
        ArgumentNullException.ThrowIfNull(createdUtcTicks);
        if (rootPid <= 0 || parents.Count == 0) return [];

        var known = new Dictionary<int, long?>();
        long? Started(int pid)
        {
            if (!known.TryGetValue(pid, out var ticks))
            {
                ticks = createdUtcTicks(pid);
                known[pid] = ticks;
            }
            return ticks;
        }

        if (Started(rootPid) is null) return [];

        var children = new Dictionary<int, List<int>>();
        foreach (var (pid, parent) in parents)
        {
            if (pid <= 0 || parent <= 0 || pid == parent || pid == rootPid) continue;
            if (!children.TryGetValue(parent, out var list)) children[parent] = list = [];
            list.Add(pid);
        }

        var order = new List<int>();
        var inTree = new HashSet<int> { rootPid };
        var queue = new Queue<int>();
        queue.Enqueue(rootPid);
        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            if (!children.TryGetValue(parent, out var list)) continue;
            // In der Schlange stehen nur die Wurzel und Aufgenommene; ihre Startzeit ist bekannt.
            var parentStarted = Started(parent)!.Value;
            list.Sort();
            foreach (var child in list)
            {
                if (inTree.Contains(child)) continue;
                if (Started(child) is not { } childStarted || childStarted < parentStarted) continue;
                inTree.Add(child);
                order.Add(child);
                queue.Enqueue(child);
            }
        }

        order.Reverse();
        return order;
    }
}
