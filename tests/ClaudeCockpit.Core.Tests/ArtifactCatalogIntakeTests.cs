// ArtifactCatalogIntakeTests.cs – Takt des Artefakt-Verzeichnisses mit austauschbarer Quelle (IArtifactCatalogSource)
// Stand: 2026-11-23
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCatalogIntakeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Attrappe einer Quelle: Projekt und Bezüge von Hand; zählt die Aufrufe.</summary>
    private sealed class FakeSource : IArtifactCatalogSource
    {
        public string? ProjectDir { get; set; }
        public List<LiveCatalogRef> Pending { get; } = [];
        public int Takes { get; private set; }

        public IReadOnlyList<LiveCatalogRef> TakeRefs()
        {
            Takes++;
            var taken = Pending.ToList();
            Pending.Clear();
            return taken;
        }
    }

    private static LiveCatalogRef Live(string id, string? project) =>
        new(new ArtifactRef(new ArtifactCall(id, "k-" + id, "https://claude.ai/artifact/k" + id, "Prüfung", ArtifactKind.Page, null, 1,
                                             ArtifactChange.Created, null), T0, "s1", null, null), project);

    [Fact]
    public void Zentrale_liest_das_angefragte_Projekt_ohne_Bezuege()
    {
        var source = new CentralCatalogSource();
        var intake = new ArtifactCatalogIntake();

        var none = intake.Take(source);
        Assert.False(none.ProjectChanged);
        Assert.Empty(none.Batches);
        Assert.Null(intake.Project);

        source.Request(new CatalogScope(["C--Projekte-Demo"], false, []));
        var first = intake.Take(source);
        Assert.True(first.ProjectChanged);
        Assert.Empty(first.Batches);
        Assert.Equal("C--Projekte-Demo", intake.Project);

        Assert.False(intake.Take(source).ProjectChanged);   // derselbe Auftrag: nichts Neues

        source.Request(new CatalogScope(["C--Projekte-Andere"], false, []));
        Assert.True(intake.Take(source).ProjectChanged);
        Assert.Equal("C--Projekte-Andere", intake.Project);

        // Ohne Auswahl bleibt das zuletzt gelesene Projekt stehen (wie im Cockpit); gelesen wird dann nicht, weil die
        // Zentrale ohne Projekt nie „sichtbar“ meldet (CentralCatalogSource.ReadsBack, CentralReadStagesTests).
        source.Request(CatalogScope.None);
        Assert.False(intake.Take(source).ProjectChanged);
        Assert.Equal("C--Projekte-Andere", intake.Project);
    }

    [Fact]
    public void Attrappe_wie_der_Tracker_Projekt_bleibt_und_Bezuege_je_Projekt()
    {
        var source = new FakeSource { ProjectDir = "C--A" };
        var intake = new ArtifactCatalogIntake();

        source.Pending.AddRange([Live("1", null), Live("2", "C--B"), Live("3", null)]);
        var taken = intake.Take(source);
        Assert.True(taken.ProjectChanged);
        Assert.Equal(["C--A", "C--B"], taken.Batches.Select(b => b.Project));
        Assert.Equal(["1", "3"], taken.Batches[0].Refs.Select(r => r.Call.ToolUseId));
        Assert.Equal(["2"], taken.Batches[1].Refs.Select(r => r.Call.ToolUseId));
        Assert.Equal(0, intake.HeldCount);

        // Kennt die Quelle kurz kein Projekt (etwa zwischen Ende und Start nach /clear), bleibt das bekannte.
        source.ProjectDir = null;
        source.Pending.Add(Live("4", null));
        var kept = intake.Take(source);
        Assert.False(kept.ProjectChanged);
        Assert.Equal("C--A", intake.Project);
        Assert.Equal(["C--A"], kept.Batches.Select(b => b.Project));

        source.ProjectDir = "c--a";   // Groß/Klein egal: kein Wechsel
        Assert.False(intake.Take(source).ProjectChanged);
        Assert.Equal(3, source.Takes);
    }

    [Fact]
    public void Ohne_Projekt_warten_Bezuege_hoechstens_5000_und_gehen_mit_dem_ersten_Projekt()
    {
        var source = new FakeSource();
        var intake = new ArtifactCatalogIntake();

        source.Pending.AddRange(Enumerable.Range(0, ArtifactCatalogIntake.MaxHeldRefs + 3).Select(i => Live(i.ToString(), null)));
        var waiting = intake.Take(source);
        Assert.Empty(waiting.Batches);
        Assert.False(waiting.ProjectChanged);
        Assert.Equal(ArtifactCatalogIntake.MaxHeldRefs, intake.HeldCount);   // die ältesten fallen weg

        source.ProjectDir = "C--A";
        var released = intake.Take(source);
        Assert.True(released.ProjectChanged);
        var batch = Assert.Single(released.Batches);
        Assert.Equal("C--A", batch.Project);
        Assert.Equal(ArtifactCatalogIntake.MaxHeldRefs, batch.Refs.Count);
        Assert.Equal("3", batch.Refs[0].Call.ToolUseId);
        Assert.Equal(0, intake.HeldCount);
    }
}
