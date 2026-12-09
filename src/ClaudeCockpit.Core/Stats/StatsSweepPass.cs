// StatsSweepPass.cs – Durchgang der Statistik über mehrere Läufe: nach einem Abbruch fortsetzen statt neu beginnen
// Stand: 2026-12-02
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Stats;

public sealed class StatsSweepPass
{
    private readonly HashSet<string> _done = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Projekte, die frühere Läufe dieses Durchgangs fertig gezählt haben.</summary>
    public int DoneBefore => _done.Count;

    /// <summary>Zuletzt gezeigter Anteil des Durchgangs (0–99); Map bleibt nie darunter.</summary>
    public int LastPercent { get; private set; }

    /// <summary>Gibt es etwas fortzusetzen (Kopf)?</summary>
    public bool HasRest => _done.Count > 0 || LastPercent > 0;

    /// <summary>Beginn des Durchgangs (Beginn seines ersten Laufs, Kopf); null vor dem ersten Lauf und nach <see cref="Reset"/>.</summary>
    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>Ein Lauf beginnt zur Zeit <paramref name="now"/> (Kopf): ohne Rest beginnt mit ihm der Durchgang, ein fortgesetzter
    /// behält den Beginn seines ersten Laufs. Liefert den Beginn des Durchgangs.</summary>
    public DateTimeOffset StartRun(DateTimeOffset now)
    {
        if (!HasRest || StartedAt is null) StartedAt = now;
        return StartedAt.Value;
    }

    /// <summary>Folge des nächsten Laufs (Kopf): <see cref="StatsSweep.Order"/> ohne die fertigen Projekte.</summary>
    public IReadOnlyList<string> Order(IReadOnlyList<string> first, IReadOnlyList<string> all)
    {
        var order = StatsSweep.Order(first, all);
        return _done.Count == 0 ? order : order.Where(p => !_done.Contains(p)).ToList();
    }

    /// <summary>Ein Lauf endete unterbrochen (Kopf): <paramref name="projectsDone"/> sind fertig, <paramref name="lastPercent"/>
    /// war zuletzt zu sehen.</summary>
    public void Interrupted(IEnumerable<string> projectsDone, int lastPercent)
    {
        ArgumentNullException.ThrowIfNull(projectsDone);
        foreach (var project in projectsDone)
            if (!string.IsNullOrEmpty(project)) _done.Add(project);
        LastPercent = Math.Clamp(Math.Max(LastPercent, lastPercent), 0, 99);
    }

    /// <summary>Fortschritt des Laufs als Fortschritt des ganzen Durchgangs (Kopf).</summary>
    public CatalogSweepProgress Map(CatalogSweepProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (!HasRest) return progress;
        var runTotal = Math.Max(0, progress.Total);
        var total = DoneBefore + runTotal;
        var done = DoneBefore + Math.Clamp(progress.Done, 0, runTotal);
        int percent;
        if (progress.Percent >= 100 || total <= 0)
        {
            percent = 100;
        }
        else
        {
            var part = (long)Math.Clamp(progress.Percent, 0, 100) * runTotal;
            percent = Math.Max(LastPercent, (int)Math.Clamp((100L * DoneBefore + part) / total, 0, 99));
        }
        return progress with { Done = done, Total = total, Percent = percent };
    }

    /// <summary>Alles vergessen (Kopf).</summary>
    public void Reset()
    {
        _done.Clear();
        LastPercent = 0;
        StartedAt = null;
    }
}
