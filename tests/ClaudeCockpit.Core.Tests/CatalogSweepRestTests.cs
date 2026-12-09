// CatalogSweepRestTests.cs – Fortsetzen eines abgebrochenen Durchgangs des Artefakt-Verzeichnisses über mehrere Projekte
// Zweck: CatalogSweepRest merkt sich die noch offenen Projekte eines abgebrochenen Durchgangs und rechnet
//        den Fortschritt des Folgelaufs auf den ganzen Durchgang um (k von m, Anteil monoton ab dem zuletzt gezeigten).
//        ArtifactCatalogSweep.Normalize ist die Liste, die Run wirklich liest (gültige Namen, ohne Doppel, Reihenfolge des Aufrufers).
//        Rein, ohne Datei und Uhr. Rest nach einem Fehler (Interrupted), HasProgress und
//        CatalogSweepRests (Reste je Art des Umfangs: „alle“ überlebt einen Lauf der Spalten).
// Stand: 2026-11-23
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class CatalogSweepRestTests
{
    private static readonly CatalogScope All = new([], true, []);
    private static readonly string[] Four = ["C--A", "C--B", "C--C", "C--D"];

    private static CatalogSweepProgress P(int done, int total, int percent) => new(done, total, percent, 0, 0);

    private static CatalogSweepSummary Cancelled(int projects) => new(projects, 0, 0, 0, TimeSpan.Zero, Cancelled: true);

    [Fact]
    public void Normalize_wie_Run_gueltige_Namen_ohne_Doppel_in_Reihenfolge()
    {
        Assert.Equal(["C--B", "C--A"], ArtifactCatalogSweep.Normalize(["C--B", "..", "C--A", "c--b", "", "a\\b", "C--A"]));
        Assert.Empty(ArtifactCatalogSweep.Normalize([]));
        Assert.Throws<ArgumentNullException>(() => ArtifactCatalogSweep.Normalize(null!));
    }

    [Fact]
    public void Start_ohne_Vorlauf_laesst_den_Fortschritt_unveraendert()
    {
        var rest = CatalogSweepRest.Start(All, ["C--A", "c--a", "C--B"]);
        Assert.Equal(["C--A", "C--B"], rest.Projects);
        Assert.Equal(0, rest.DoneBefore);
        Assert.Equal(2, rest.Total);
        Assert.Equal(P(0, 2, 0), rest.Map(P(0, 2, 0)));
        Assert.Equal(P(1, 2, 63), rest.Map(P(1, 2, 63)));
        Assert.Equal(P(2, 2, 100), rest.Map(P(2, 2, 100)));
    }

    [Fact]
    public void Nach_Abbruch_setzt_der_Folgelauf_bei_k_von_m_fort()
    {
        var first = CatalogSweepRest.Start(All, Four);
        var rest = first.After(Cancelled(2), lastPercent: 60);   // C und D offen, zuletzt 60 % gezeigt
        Assert.NotNull(rest);
        Assert.Equal(["C--C", "C--D"], rest!.Projects);
        Assert.Equal(2, rest.DoneBefore);
        Assert.Equal(4, rest.Total);
        Assert.Same(All, rest.Scope);

        // Der Folgelauf kennt nur die zwei offenen Projekte; gezeigt wird der ganze Durchgang.
        Assert.Equal(P(2, 4, 60), rest.Map(P(0, 2, 0)));     // nie unter den zuletzt gezeigten Anteil (das halbe Projekt C beginnt neu)
        Assert.Equal(P(2, 4, 62), rest.Map(P(0, 2, 25)));
        Assert.Equal(P(3, 4, 75), rest.Map(P(1, 2, 50)));
        Assert.Equal(P(3, 4, 99), rest.Map(P(1, 2, 99)));    // unter 100, solange ein Projekt fehlt
        Assert.Equal(P(4, 4, 100), rest.Map(P(2, 2, 100)));
    }

    [Fact]
    public void Zweimal_fortgesetzt_zaehlt_weiter()
    {
        var rest = CatalogSweepRest.Start(All, Four).After(Cancelled(1), lastPercent: 30)!;
        var again = rest.After(Cancelled(2), lastPercent: 80);
        Assert.NotNull(again);
        Assert.Equal(["C--D"], again!.Projects);
        Assert.Equal(3, again.DoneBefore);
        Assert.Equal(P(3, 4, 80), again.Map(P(0, 1, 0)));
        Assert.Equal(P(4, 4, 100), again.Map(P(1, 1, 100)));
    }

    [Fact]
    public void Kein_Rest_ohne_Abbruch_oder_wenn_nichts_offen_ist()
    {
        var start = CatalogSweepRest.Start(All, Four);
        Assert.Null(start.After(new CatalogSweepSummary(4, 10, 3, 100, TimeSpan.Zero, Cancelled: false), 100));
        Assert.Null(start.After(Cancelled(4), 100));   // abgebrochen nach dem letzten Projekt: nichts offen
        Assert.Null(CatalogSweepRest.Start(All, []).After(Cancelled(0), 0));
    }

    // ---- Rest nach einem Fehler, Fortschritt, Reste je Umfang

    private static readonly CatalogScope Side = new(["C--A", "C--B"], false, []);

    [Fact]
    public void Nach_einem_Fehler_bleibt_der_Rest_mit_den_fertigen_Projekten()   // Fall a: belegte Datenbank im fortgesetzten Lauf
    {
        var rest = CatalogSweepRest.Start(All, Four).After(Cancelled(2), lastPercent: 60)!;   // „pausiert“ bei 2 von 4
        var kept = rest.Interrupted(projectsDone: 0, lastPercent: 60);                       // Fehler, bevor C fertig war
        Assert.NotNull(kept);
        Assert.Equal(["C--C", "C--D"], kept!.Projects);
        Assert.Equal(2, kept.DoneBefore);
        Assert.Equal(60, kept.LastPercent);
        Assert.True(kept.HasProgress);

        var later = rest.Interrupted(projectsDone: 1, lastPercent: 75);                      // Fehler nach C
        Assert.Equal(["C--D"], later!.Projects);
        Assert.Equal(3, later.DoneBefore);
        Assert.Null(rest.Interrupted(projectsDone: 2, lastPercent: 99));                     // alles fertig: nichts offen
        Assert.Null(rest.Interrupted(projectsDone: 7, lastPercent: 99));                     // geklemmt
    }

    [Fact]
    public void Rest_ohne_Fortschritt_ist_gleich_einem_neuen_Plan()
    {
        var fresh = CatalogSweepRest.Start(All, Four);
        Assert.False(fresh.HasProgress);
        Assert.False(fresh.Interrupted(0, 0)!.HasProgress);
        Assert.True(fresh.Interrupted(0, 3)!.HasProgress);    // ein gezeigter Anteil zählt
        Assert.True(fresh.Interrupted(1, 0)!.HasProgress);
    }

    [Fact]
    public void Reste_je_Umfang_Alle_ueberlebt_einen_Lauf_der_Spalten()   // Fall b
    {
        var rests = new CatalogSweepRests();
        var all = CatalogSweepRest.Start(All, Four).After(Cancelled(2), 60)!;
        rests.Set(All, all);
        Assert.Same(all, rests.For(new CatalogScope([], true, ["C--X"])));   // gleich nach Inhalt, die Bekannten zählen nicht

        var side = CatalogSweepRest.Start(Side, Side.ProjectDirs).After(Cancelled(1), 50)!;
        rests.Set(Side, side);
        Assert.Same(all, rests.For(All));
        Assert.Same(side, rests.For(new CatalogScope(["c--b", "C--A"], false, [])));
        Assert.Null(rests.For(new CatalogScope(["C--A", "C--C"], false, [])));   // andere Spalten: kein Rest

        rests.Set(Side, null);   // der Lauf der Spalten wurde fertig
        Assert.Null(rests.For(Side));
        Assert.Same(all, rests.For(All));
    }

    [Fact]
    public void Reste_neue_Spalten_ersetzen_den_alten_Rest_der_Spalten_ein_fertiger_Lauf_raeumt_nur_seinen()
    {
        var rests = new CatalogSweepRests();
        var other = new CatalogScope(["C--C", "C--D"], false, []);
        rests.Set(Side, CatalogSweepRest.Start(Side, Side.ProjectDirs).After(Cancelled(1), 50));
        rests.Set(other, CatalogSweepRest.Start(other, other.ProjectDirs).After(Cancelled(1), 50));
        Assert.Null(rests.For(Side));          // höchstens ein Rest je Art (alle, Auswahl)
        Assert.NotNull(rests.For(other));

        rests.Set(Side, null);                 // fertig über andere Spalten: der Rest von „other“ bleibt
        Assert.NotNull(rests.For(other));
        rests.Set(other, CatalogSweepRest.Start(other, other.ProjectDirs));   // ohne Fortschritt: nicht merken, räumt ab
        Assert.Null(rests.For(other));
        Assert.Throws<ArgumentNullException>(() => rests.For(null!));
        Assert.Throws<ArgumentNullException>(() => rests.Set(null!, null));
        Assert.Throws<ArgumentException>(() => rests.Set(All, CatalogSweepRest.Start(Side, Side.ProjectDirs)));   // Rest eines anderen Umfangs
    }

    [Fact]
    public void Anteil_bleibt_zwischen_0_und_100()
    {
        var rest = CatalogSweepRest.Start(All, Four).After(Cancelled(2), lastPercent: 150)!;   // ungültiger Merker
        Assert.Equal(99, rest.Map(P(0, 2, 0)).Percent);
        var low = CatalogSweepRest.Start(All, Four).After(Cancelled(2), lastPercent: -5)!;
        Assert.Equal(50, low.Map(P(0, 2, 0)).Percent);
        Assert.Throws<ArgumentNullException>(() => CatalogSweepRest.Start(null!, Four));
        Assert.Throws<ArgumentNullException>(() => CatalogSweepRest.Start(All, null!));
        Assert.Throws<ArgumentNullException>(() => rest.Map(null!));
        Assert.Throws<ArgumentNullException>(() => rest.After(null!, 0));
    }
}
