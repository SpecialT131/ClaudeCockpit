// FramePlan.cs – Plan des Rahmens der Zentrale: wer gerahmt ist, wer vorn liegt, wer nebeneinander steht
// Zweck: unveränderliche, rein funktionale Übergänge; die Zentrale führt den Plan und verteilt mit
//        Placements die Rechtecke. Kein Fenster, keine Zeit.
// Stand: 2026-11-22
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Central;

/// <summary>Kennung eines Cockpits: Prozessnummer und Startzeit.</summary>
public readonly record struct CockpitKey(int Pid, long Started);

/// <summary>Art einer Änderung des Plans.</summary>
public enum FrameChangeKind { Added, Removed, AloneFront, Refused, Ended, Shrunk, None }

/// <summary>Neuer Plan mit der Art der Änderung und ggf. der betroffenen Spaltennummer (ab 1).</summary>
public sealed record FrameChange(FramePlan Plan, FrameChangeKind Kind, int? Column = null, int? LastColumn = null);

/// <summary>Ziel eines Cockpits im Rahmen.</summary>
public readonly record struct FramePlacement(CockpitKey Key, PixelRect Rect, bool IsColumn);

/// <summary>Plan des Rahmens.</summary>
public sealed record FramePlan(IReadOnlyList<CockpitKey> Framed, CockpitKey? Front, IReadOnlyList<CockpitKey> Columns)
{
    /// <summary>Nichts gerahmt.</summary>
    public static FramePlan Empty { get; } = new(Array.Empty<CockpitKey>(), null, Array.Empty<CockpitKey>());

    /// <summary>Holt <paramref name="k"/> nach vorn (nimmt es in den Rahmen auf). Ist es Spalte, bleibt das Nebeneinander.</summary>
    public FramePlan Bring(CockpitKey k)
    {
        var framed = WithFramed(k);
        return Columns.Contains(k) ? new FramePlan(framed, k, Columns) : new FramePlan(framed, k, Array.Empty<CockpitKey>());
    }

    /// <summary>Nimmt <paramref name="k"/> als Spalte auf oder heraus.</summary>
    public FrameChange ToggleColumn(CockpitKey k, int maxColumns)
    {
        if (Columns.Contains(k))
        {
            var rest = Columns.Where(c => c != k).ToArray();
            if (rest.Length <= 1)
                return new FrameChange(new FramePlan(Framed, rest.Length == 1 ? rest[0] : Front, Array.Empty<CockpitKey>()), FrameChangeKind.Ended);
            var front = Front == k ? rest[^1] : Front;
            return new FrameChange(new FramePlan(Framed, front, rest), FrameChangeKind.Removed);
        }
        if (Columns.Count == 0)
        {
            if (Front is null || Front == k)
                return new FrameChange(new FramePlan(WithFramed(k), k, Columns), FrameChangeKind.AloneFront);
            if (maxColumns < 2) return new FrameChange(this, FrameChangeKind.Refused, maxColumns);
            return new FrameChange(new FramePlan(WithFramed(k), k, new[] { Front.Value, k }), FrameChangeKind.Added, 2);
        }
        if (Columns.Count >= maxColumns) return new FrameChange(this, FrameChangeKind.Refused, maxColumns);
        var cols = Columns.Append(k).ToArray();
        return new FrameChange(new FramePlan(WithFramed(k), k, cols), FrameChangeKind.Added, cols.Length);
    }

    /// <summary>„Nebeneinander mit“: ein neues Nebeneinander mit
    /// <paramref name="first"/> als Spalte 1 und <paramref name="second"/> als Spalte 2, in dieser Folge, auch wenn eins davon
    /// vorn liegt; Fokus (Front) ist <paramref name="second"/> wie bei <see cref="ToggleColumn"/>, die übrigen gerahmten liegen
    /// dahinter. Besteht schon ein Nebeneinander oder sind beide dasselbe: None, unverändert; passt keine zweite Spalte
    /// (<paramref name="maxColumns"/> &lt; 2): Refused mit der Höchstzahl.</summary>
    public FrameChange SideWith(CockpitKey first, CockpitKey second, int maxColumns)
    {
        if (first == second || Columns.Count > 0) return new FrameChange(this, FrameChangeKind.None);
        if (maxColumns < 2) return new FrameChange(this, FrameChangeKind.Refused, maxColumns);
        var framed = Framed.Contains(first) ? Framed : Framed.Append(first).ToArray();
        if (!framed.Contains(second)) framed = framed.Append(second).ToArray();
        return new FrameChange(new FramePlan(framed, second, new[] { first, second }), FrameChangeKind.Added, 2);
    }

    /// <summary>Nimmt <paramref name="k"/> aus dem Rahmen.</summary>
    public FramePlan Release(CockpitKey k) => Prune(new HashSet<CockpitKey>(Framed.Where(f => f != k)));

    /// <summary>Wie <see cref="Bring"/>, aber das Nebeneinander endet.</summary>
    public FramePlan Reframe(CockpitKey k) => Bring(k) with { Columns = Array.Empty<CockpitKey>() };

    /// <summary>Beendet das Nebeneinander; <paramref name="lastFocused"/> kommt vor, wenn es gerahmt ist, sonst bleibt die Front.</summary>
    public FramePlan EndSide(CockpitKey? lastFocused) =>
        new(Framed, lastFocused is { } l && Framed.Contains(l) ? l : Front, Array.Empty<CockpitKey>());

    /// <summary>Kürzt die Spalten auf höchstens <paramref name="maxColumns"/>; die Überzähligen bleiben gerahmt dahinter.</summary>
    public FrameChange Shrink(int maxColumns)
    {
        maxColumns = Math.Max(1, maxColumns);
        if (Columns.Count <= maxColumns) return new FrameChange(this, FrameChangeKind.None);
        var kept = Columns.Take(maxColumns).ToArray();
        var front = Front is { } f && kept.Contains(f) ? f : kept[^1];
        var plan = kept.Length >= 2 ? new FramePlan(Framed, front, kept) : new FramePlan(Framed, kept[0], Array.Empty<CockpitKey>());
        return new FrameChange(plan, FrameChangeKind.Shrunk, maxColumns + 1, Columns.Count);   // Spalten Column bis LastColumn dahinter
    }

    /// <summary>Entfernt alle, die nicht mehr leben.</summary>
    public FramePlan Prune(IReadOnlySet<CockpitKey> alive)
    {
        var framed = Framed.Where(alive.Contains).ToArray();
        var cols = Columns.Where(alive.Contains).ToArray();
        CockpitKey? front = Front is { } f && alive.Contains(f) ? f : null;
        if (cols.Length <= 1)
        {
            if (cols.Length == 1 && front is null) front = cols[0];
            return new FramePlan(framed, front, Array.Empty<CockpitKey>());
        }
        return new FramePlan(framed, front ?? cols[^1], cols);
    }

    /// <summary>Ziele aller gerahmten Cockpits in der Reihenfolge, in der die Zentrale sie schickt.</summary>
    public IReadOnlyList<FramePlacement> Placements(PixelRect frame)
    {
        var result = new List<FramePlacement>();
        CockpitKey? focus = Columns.Count > 0
            ? (Front is { } f && Columns.Contains(f) ? f : Columns[^1])
            : Front;
        foreach (var k in Framed)
            if (!Columns.Contains(k) && k != focus) result.Add(new FramePlacement(k, frame, false));
        if (Columns.Count > 0)
        {
            var rects = FrameLayout.Columns(frame, Columns.Count);
            for (var i = 0; i < Columns.Count; i++)
                if (Columns[i] != focus) result.Add(new FramePlacement(Columns[i], rects[i], true));
            var fi = Columns.ToList().IndexOf(focus!.Value);
            result.Add(new FramePlacement(focus.Value, rects[fi], true));
        }
        else if (focus is { } only && Framed.Contains(only))
            result.Add(new FramePlacement(only, frame, false));
        return result;
    }

    private IReadOnlyList<CockpitKey> WithFramed(CockpitKey k) => Framed.Contains(k) ? Framed : Framed.Append(k).ToArray();
}
