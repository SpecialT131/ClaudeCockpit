// FramePlanTests.cs – Tests des Rahmenplans (FramePlan): Vordergrund, Nebeneinander, Verkleinern, Aufräumen
// Zweck: die rein funktionalen Übergänge der Zentrale und die Reihenfolge der Platzierung.
//        SideWith in genannter Folge, nur ohne bestehendes Nebeneinander.
// Stand: 2026-11-22
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public class FramePlanTests
{
    private static readonly CockpitKey A = new(1, 100), B = new(2, 200), C = new(3, 300), D = new(4, 400);

    private static FramePlan Plan(params CockpitKey[] framed) =>
        framed.Aggregate(FramePlan.Empty, (p, k) => p.Bring(k));

    [Fact]
    public void Bring_einer_Spalte_behaelt_das_Nebeneinander_F1a()
    {
        var p = Plan(A, B).ToggleColumn(A, 3).Plan; // Front = B, Spalten [B, A]? -> unten geprüft
        Assert.Equal(2, p.Columns.Count);
        var q = p.Bring(p.Columns[0]);
        Assert.Equal(p.Columns, q.Columns);
        Assert.Equal(p.Columns[0], q.Front);
    }

    [Fact]
    public void Bring_eines_anderen_beendet_das_Nebeneinander()
    {
        var p = Plan(A, B, C).ToggleColumn(A, 3).Plan;
        var q = p.Bring(B);
        Assert.Empty(q.Columns);
        Assert.Equal(B, q.Front);
        Assert.Contains(A, q.Framed);
    }

    [Fact]
    public void ToggleColumn_ohne_Front_legt_allein_vorn()
    {
        var plan = new FramePlan(new[] { A }, null, Array.Empty<CockpitKey>());
        var ch = plan.ToggleColumn(A, 3);
        Assert.Equal(FrameChangeKind.AloneFront, ch.Kind);
        Assert.Equal(A, ch.Plan.Front);
        Assert.Empty(ch.Plan.Columns);
    }

    [Fact]
    public void ToggleColumn_mit_Front_bildet_zwei_Spalten_Front_zuerst()
    {
        var ch = Plan(A, B).ToggleColumn(A, 3); // Front ist B
        Assert.Equal(FrameChangeKind.Added, ch.Kind);
        Assert.Equal(new[] { B, A }, ch.Plan.Columns);
        Assert.Equal(2, ch.Column);
    }

    [Fact]
    public void ToggleColumn_ueber_der_Grenze_ist_Refused_und_aendert_nichts()
    {
        var p = Plan(A, B, C).ToggleColumn(A, 2).Plan;
        Assert.Equal(2, p.Columns.Count);
        var ch = p.ToggleColumn(B, 2);
        Assert.Equal(FrameChangeKind.Refused, ch.Kind);
        Assert.Equal(2, ch.Column);
        Assert.Same(p, ch.Plan);
    }

    [Fact]
    public void Herausnehmen_bis_eine_Spalte_beendet_das_Nebeneinander()
    {
        var p = Plan(A, B).ToggleColumn(A, 3).Plan; // [B, A]
        var ch = p.ToggleColumn(B, 3);
        Assert.Equal(FrameChangeKind.Ended, ch.Kind);
        Assert.Empty(ch.Plan.Columns);
        Assert.Equal(A, ch.Plan.Front);
        Assert.Equal(2, ch.Plan.Framed.Count);
    }

    [Fact]
    public void Herausnehmen_bei_drei_Spalten_bleibt_Nebeneinander()
    {
        var p = Plan(A, B, C).ToggleColumn(A, 3).Plan.ToggleColumn(B, 3).Plan; // [C, A, B]
        Assert.Equal(3, p.Columns.Count);
        var ch = p.ToggleColumn(A, 3);
        Assert.Equal(FrameChangeKind.Removed, ch.Kind);
        Assert.Equal(new[] { C, B }, ch.Plan.Columns);
    }

    [Fact]
    public void Shrink_von_3_auf_2_meldet_Spalte_3()
    {
        var p = Plan(A, B, C).ToggleColumn(A, 3).Plan.ToggleColumn(B, 3).Plan;
        var ch = p.Shrink(2);
        Assert.Equal(FrameChangeKind.Shrunk, ch.Kind);
        Assert.Equal(3, ch.Column);
        Assert.Equal(3, ch.LastColumn);   // nur Spalte 3 liegt dahinter
        Assert.Equal(2, ch.Plan.Columns.Count);
        Assert.Equal(3, ch.Plan.Framed.Count);
        Assert.Contains(ch.Plan.Front!.Value, ch.Plan.Columns);
        Assert.Equal(FrameChangeKind.None, ch.Plan.Shrink(2).Kind);
    }

    [Fact]
    public void Shrink_von_3_auf_1_meldet_Spalten_2_und_3()
    {
        // Fallen zwei Spalten dahinter, nennt der Hinweis beide (erste und letzte).
        var p = Plan(A, B, C).ToggleColumn(A, 3).Plan.ToggleColumn(B, 3).Plan;
        var ch = p.Shrink(1);
        Assert.Equal(FrameChangeKind.Shrunk, ch.Kind);
        Assert.Equal((2, 3), (ch.Column, ch.LastColumn));
        Assert.Empty(ch.Plan.Columns);
        Assert.Equal("Der Rahmen ist schmaler geworden – Spalten 2 und 3 liegen jetzt dahinter im Rahmen.",
                     HostTexts.CentralFrameShrunk(2, 3));
        Assert.Equal("Der Rahmen ist schmaler geworden – Spalte 3 liegt jetzt dahinter im Rahmen.", HostTexts.CentralFrameShrunk(3, 3));
        Assert.Equal(HostTexts.CentralFrameShrunk(3, 3), HostTexts.CentralFrameShrunk(3));
        Assert.Equal("Der Rahmen ist schmaler geworden – Spalten 2, 3 und 4 liegen jetzt dahinter im Rahmen.",
                     HostTexts.CentralFrameShrunk(2, 4));
    }

    [Fact]
    public void Prune_entfernt_Tote_aus_Spalten_und_Front()
    {
        var p = Plan(A, B, C).ToggleColumn(A, 3).Plan.ToggleColumn(B, 3).Plan; // Front B, [C, A, B]
        var q = p.Prune(new HashSet<CockpitKey> { A, C });
        Assert.DoesNotContain(B, q.Framed);
        Assert.DoesNotContain(B, q.Columns);
        Assert.NotEqual(B, q.Front);
        Assert.Equal(new[] { C, A }, q.Columns);
        var r = q.Prune(new HashSet<CockpitKey> { A });
        Assert.Empty(r.Columns);
        Assert.Equal(A, r.Front);
    }

    [Fact]
    public void Release_nimmt_aus_dem_Rahmen()
    {
        var p = Plan(A, B).Release(B);
        Assert.Equal(new[] { A }, p.Framed);
        Assert.Empty(p.Columns);
        Assert.DoesNotContain(B, p.Framed);
    }

    [Fact]
    public void Reframe_ist_Bring_ohne_Spalten()
    {
        var p = Plan(A, B).ToggleColumn(A, 3).Plan.Reframe(A);
        Assert.Empty(p.Columns);
        Assert.Equal(A, p.Front);
    }

    [Fact]
    public void EndSide_beendet_das_Nebeneinander_und_stellt_den_zuletzt_Fokussierten_vor()
    {
        var p = Plan(A, B).ToggleColumn(A, 3).Plan;
        var q = p.EndSide(A);
        Assert.Empty(q.Columns);
        Assert.Equal(A, q.Front);
        Assert.Equal(B, p.EndSide(B).Front);
        Assert.Equal(p.Front, p.EndSide(null).Front); // ohne Angabe bleibt die Front
    }

    [Fact]
    public void Placements_Fokusspalte_zuletzt()
    {
        var frame = new PixelRect(0, 0, 2100, 900);
        var p = Plan(A, B, C, D).ToggleColumn(B, 3).Plan; // Front D, Spalten [D, B]
        p = p.Bring(B); // Fokusspalte B
        var pl = p.Placements(frame);
        Assert.Equal(4, pl.Count);
        Assert.Equal(new[] { A, C, D, B }, pl.Select(x => x.Key).ToArray());
        Assert.False(pl[0].IsColumn);
        Assert.Equal(frame, pl[0].Rect);
        var cols = FrameLayout.Columns(frame, 2);
        Assert.Equal(cols[0], pl[2].Rect); // D
        Assert.Equal(cols[1], pl[3].Rect); // B
        Assert.True(pl[2].IsColumn && pl[3].IsColumn);
    }

    [Fact]
    public void Placements_ohne_Spalten_hat_Front_zuletzt()
    {
        var pl = Plan(A, B, C).Bring(A).Placements(new PixelRect(0, 0, 1000, 800));
        Assert.Equal(new[] { B, C, A }, pl.Select(x => x.Key).ToArray());
    }

    [Fact]
    public void SideWith_bildet_zwei_Spalten_in_der_genannten_Folge_R6_1()
    {
        // „Nebeneinander mit“: Spalte 1 = diese, Spalte 2 = die gewählte, Fokus die gewählte (wie ToggleColumn);
        // die übrigen gerahmten liegen dahinter.
        var ch = Plan(A, B, C).SideWith(A, B, 3);   // C liegt vorn
        Assert.Equal(FrameChangeKind.Added, ch.Kind);
        Assert.Equal(2, ch.Column);
        Assert.Equal(new[] { A, B }, ch.Plan.Columns);
        Assert.Equal(B, ch.Plan.Front);
        Assert.Equal(new[] { A, B, C }, ch.Plan.Framed);
        Assert.Equal(new[] { C, A, B }, ch.Plan.Placements(new PixelRect(0, 0, 1400, 800)).Select(p => p.Key).ToArray());

        // Liegt die gewählte vorn, bleibt die Folge (ToggleColumn von dieser legte sie als Spalte 2 neben die vordere).
        var front = Plan(B).SideWith(A, B, 2);
        Assert.Equal(new[] { A, B }, front.Plan.Columns);
        Assert.Equal(new[] { B, A }, front.Plan.Framed);

        // Beide noch nicht gerahmt.
        var none = FramePlan.Empty.SideWith(A, B, 2);
        Assert.Equal(new[] { A, B }, none.Plan.Columns);
        Assert.Equal(new[] { A, B }, none.Plan.Framed);
        Assert.Equal(B, none.Plan.Front);
    }

    [Fact]
    public void SideWith_zu_schmal_bestehend_oder_dieselbe_aendert_nichts_R6_1()
    {
        var plan = Plan(A, B);
        var narrow = plan.SideWith(A, B, 1);
        Assert.Equal(FrameChangeKind.Refused, narrow.Kind);
        Assert.Equal(1, narrow.Column);
        Assert.Same(plan, narrow.Plan);

        var side = plan.ToggleColumn(A, 3).Plan;   // es besteht schon ein Nebeneinander
        var exists = side.SideWith(C, D, 3);
        Assert.Equal(FrameChangeKind.None, exists.Kind);
        Assert.Same(side, exists.Plan);

        var same = plan.SideWith(A, A, 3);
        Assert.Equal(FrameChangeKind.None, same.Kind);
        Assert.Same(plan, same.Plan);
    }
}
