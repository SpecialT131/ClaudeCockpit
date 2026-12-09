// CentralCatalogSourceTests.cs – Quelle des Artefakt-Verzeichnisses in der Zentrale: Umfang statt nur ein Projekt
// Stand: 2026-11-23
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralCatalogSourceTests
{
    private static CatalogScope Projects(params string[] dirs) => new(dirs, false, []);

    private static CatalogScope All(params string[] known) => new([], true, known);

    [Fact]
    public void Request_gleicher_Umfang_neue_Listen_kein_Wechsel()
    {
        var source = new CentralCatalogSource();
        Assert.True(source.Request(All("C--A")));
        Assert.False(source.Request(All("C--A", "C--B")));                 // mehr Bekannte: kein Neustart
        Assert.Equal(["C--A", "C--B"], source.Sweep!.Known);                // der Zuwachs gilt trotzdem
        Assert.False(source.Request(All()));
        Assert.Empty(source.Sweep!.Known);

        Assert.True(source.Request(Projects("C--A", "C--B")));
        Assert.False(source.Request(Projects("c--b", "C--A", "C--A")));     // Reihenfolge, Groß/Klein und Doppel egal
        Assert.True(source.Request(Projects("C--A")));
    }

    [Fact]
    public void Request_Projekt_zu_Alle_ist_ein_Wechsel()
    {
        var source = new CentralCatalogSource();
        Assert.True(source.Request(Projects("C--A")));
        Assert.True(source.Request(All("C--A")));
        Assert.True(source.Request(Projects("C--A")));
        Assert.True(source.Request(CatalogScope.None));
        Assert.False(source.Request(CatalogScope.None));
    }

    [Fact]
    public void Request_ein_Projekt_erster_Wortlaut_und_ProjectDir()
    {
        var source = new CentralCatalogSource();
        Assert.True(source.Request(Projects("C--A")));
        Assert.Equal(Projects("C--A"), source.Sweep);
        Assert.False(source.Request(Projects("c--a")));
        Assert.Equal("C--A", source.ProjectDir);                      // der erste Wortlaut bleibt

        Assert.True(source.Request(All("C--A", "C--B")));
        Assert.Null(source.ProjectDir);                               // „alle“ ist kein einzelnes Projekt (Intake behält das letzte)
        Assert.True(source.Request(Projects("C--B", "C--A")));
        Assert.Equal("C--B", source.ProjectDir);                      // mehrere: das erste (Spalte 1)
        Assert.True(source.Request(CatalogScope.None));
        Assert.True(source.Sweep!.IsEmpty);
        Assert.Null(source.ProjectDir);
    }

    [Fact]
    public void Sweep_ist_in_der_Zentrale_nie_null_auch_fuer_ein_Projekt()   // gedrosselt auch für ein einzelnes Projekt
    {
        var source = new CentralCatalogSource();
        Assert.NotNull(((IArtifactCatalogSource)source).Sweep);
        Assert.True(source.Sweep!.IsEmpty);
        source.Request(Projects("C--A"));
        Assert.Equal(Projects("C--A"), ((IArtifactCatalogSource)source).Sweep);
    }

    [Fact]
    public void Request_Umfang_wirft_bei_null()
    {
        Assert.Throws<ArgumentNullException>(() => new CentralCatalogSource().Request((CatalogScope)null!));
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(true, false, false, false)]   // nicht aktiv → ruht
    [InlineData(true, true, true, false)]     // minimiert → ruht
    [InlineData(false, false, true, false)]   // geschlossen → ruht
    public void ReadsBack_nur_ReadBack_und_Umfang(bool open, bool minimized, bool active, bool expected)
    {
        var stages = CentralReadStages.For(open, minimized, active);
        var source = new CentralCatalogSource();
        Assert.False(source.ReadsBack(stages));                       // ohne Umfang nie

        source.Request(All());
        Assert.Equal(expected, source.ReadsBack(stages));             // „alle“ ist ein Umfang
        source.Request(Projects("C--A", "C--B"));
        Assert.Equal(expected, source.ReadsBack(stages));
        source.Request(CatalogScope.None);
        Assert.False(source.ReadsBack(stages));
    }
}
