// AutoTaskQueue.cs – Warteschlange der Läufe des Ausführers: „Jetzt starten“ zuerst, dann nach Fälligkeit, ohne Doppel
// Stand: 2026-12-04
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Warteschlange der Läufe. Regeln im Kopf der Datei.</summary>
public sealed class AutoTaskQueue
{
    private readonly List<PlannedRun> _runs = [];

    /// <summary>Zahl der wartenden Läufe.</summary>
    public int Count => _runs.Count;

    /// <summary>Reiht <paramref name="run"/> ein. Wartet von derselben Aufgabe schon ein „Jetzt starten“ bzw. ein zeitlicher
    /// Lauf, gilt die Regel im Kopf (übergehen bzw. durch den jüngeren Termin ersetzen).</summary>
    public void Enqueue(PlannedRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(run.TaskId, nameof(run));
        if (!run.Manual && run.Scheduled is null)
            throw new ArgumentException("Ein zeitlicher Lauf braucht einen Termin.", nameof(run));

        var waiting = _runs.FindIndex(r => r.Manual == run.Manual && string.Equals(r.TaskId, run.TaskId, StringComparison.Ordinal));
        if (waiting >= 0)
        {
            if (run.Manual) return;   // „Jetzt starten“ wartet schon
            var current = _runs[waiting];
            var newer = run.Scheduled > current.Scheduled;
            var merged = (newer ? run : current) with { CatchUp = run.CatchUp || current.CatchUp };
            if (merged == current) return;
            _runs.RemoveAt(waiting);
            run = merged;
        }

        // die Liste ist geordnet: erst die von Hand gestarteten, dann die zeitlichen nach Termin
        var index = run.Manual
            ? _runs.FindLastIndex(r => r.Manual) + 1
            : _runs.FindLastIndex(r => r.Manual || r.Scheduled <= run.Scheduled) + 1;
        _runs.Insert(index, run);
    }

    /// <summary>Stellt einen schon abgeholten, aber nicht gestarteten Lauf an den Anfang zurück (Fix „Läufe warten beim
    /// Claude-Update“). Ohne die Regel von <see cref="Enqueue"/>: Die Aufgabe wartet nach <see cref="Dequeue"/> nicht mehr;
    /// ein später eingereihter Lauf derselben Aufgabe folgt danach der Regel von <see cref="Enqueue"/>.</summary>
    public void Requeue(PlannedRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        _runs.Insert(0, run);
    }

    /// <summary>Die wartenden Läufe als Kopie, in der Reihenfolge, in der <see cref="Dequeue"/> sie liefert.</summary>
    public IReadOnlyList<PlannedRun> Snapshot() => _runs.ToArray();

    /// <summary>Holt den nächsten Lauf; leer → <c>null</c>.</summary>
    public PlannedRun? Dequeue()
    {
        if (_runs.Count == 0) return null;
        var run = _runs[0];
        _runs.RemoveAt(0);
        return run;
    }
}
