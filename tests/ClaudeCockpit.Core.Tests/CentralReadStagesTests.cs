// CentralReadStagesTests.cs – Stufen des Lesens der Zentrale und die Quelle ihres Nachlesens (CentralCatalogSource)
// Stand: 2026-11-23
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralReadStagesTests
{
    private static CatalogScope Project(string dir) => new([dir], false, []);

    [Theory]
    // offen, minimiert, aktiv → Statusdateien, Takt, Nachlesen
    [InlineData(false, false, false, false, false, false)]
    [InlineData(false, false, true, false, false, false)]
    [InlineData(false, true, false, false, false, false)]
    [InlineData(false, true, true, false, false, false)]
    [InlineData(true, true, false, true, false, false)]
    [InlineData(true, true, true, true, false, false)]   // minimiert und doch aktiv: kein Takt, kein Nachlesen
    [InlineData(true, false, false, true, true, false)]  // nicht aktiv (etwa ein Cockpit vorn): nie nachlesen
    [InlineData(true, false, true, true, true, true)]
    public void Stufen_je_Fensterzustand(bool open, bool minimized, bool active, bool watch, bool poll, bool readBack)
    {
        var stages = CentralReadStages.For(open, minimized, active);

        Assert.Equal(new CentralReadStages(watch, poll, readBack), stages);
        // Die Stufen sind geschachtelt: Nachlesen nur mit Takt, Takt nur mit Statusdateien.
        Assert.True(!stages.ReadBack || stages.Poll);
        Assert.True(!stages.Poll || stages.Watch);
    }

    [Fact]
    public void Quelle_der_Zentrale_liefert_nur_das_angefragte_Projekt_und_keine_Bezuege()
    {
        var source = new CentralCatalogSource();
        Assert.Null(source.ProjectDir);
        Assert.Empty(source.TakeRefs());

        Assert.True(source.Request(Project("C--Projekte-Demo")));
        Assert.Equal("C--Projekte-Demo", source.ProjectDir);
        Assert.Empty(source.TakeRefs());
        Assert.False(source.Request(Project("C--Projekte-Demo")));    // gleich: keine Änderung
        Assert.False(source.Request(Project("c--projekte-demo")));    // Groß/Klein egal (COLLATE NOCASE im Verzeichnis)
        Assert.Equal("C--Projekte-Demo", source.ProjectDir);

        // leer zählt wie keins: ein Projektordner aus Leerraum ergibt keinen Umfang
        Assert.True(source.Request(CentralArtifacts.ScopeFor(CentralAreas.Sessions, CentralScopes.Session, "s", [], (_, _) => "   ", [])));
        Assert.Null(source.ProjectDir);
        Assert.False(source.Request(CatalogScope.None));
    }

    [Theory]
    [InlineData(true, false, true, true)]     // aktiv, Projekt gewählt → liest nach
    [InlineData(true, false, false, false)]   // nicht aktiv → ruht
    [InlineData(true, true, true, false)]     // minimiert → ruht
    [InlineData(false, false, true, false)]   // geschlossen → ruht
    public void Nachlesen_nur_aktiv_und_mit_Projekt(bool open, bool minimized, bool active, bool expected)
    {
        var source = new CentralCatalogSource();
        var stages = CentralReadStages.For(open, minimized, active);

        Assert.False(source.ReadsBack(stages));   // ohne Projekt nie
        source.Request(Project("C--Projekte-Demo"));
        Assert.Equal(expected, source.ReadsBack(stages));
        source.Request(CatalogScope.None);
        Assert.False(source.ReadsBack(stages));
    }
}
