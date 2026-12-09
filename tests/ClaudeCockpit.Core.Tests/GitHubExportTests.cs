// GitHubExportTests.cs – Tests der Kennung der GitHub-Fassung (tests/Shared/InternalTestAttributes.cs): Marker-Datei
//                        build/github-export.txt, Aufsteigen bis zur Projektmappe, Skip-Text der Attribute
//                        [InternalFact]/[InternalTheory]; Wächter
//                        „Marker-Datei nie neben interner Doku“ als [Fact] für beide Fassungen
// Stand: 2026-12-09
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public class GitHubExportTests
{
    [Fact]
    public void IsExport_erkennt_die_Marker_Datei()
    {
        using var dir = new TempDir();
        Assert.False(GitHubExport.IsExport(dir.Root));

        Directory.CreateDirectory(dir.Combine("build"));
        File.WriteAllText(dir.Combine("build", "github-export.txt"), "Marker");

        Assert.True(GitHubExport.IsExport(dir.Root));
    }

    [Fact]
    public void FindRoot_steigt_bis_zur_Projektmappe_auf()
    {
        using var dir = new TempDir();
        var deep = dir.Combine("a", "b");
        Directory.CreateDirectory(deep);
        Assert.Null(GitHubExport.FindRoot(deep));

        File.WriteAllText(dir.Combine("ClaudeCockpit.slnx"), "<Solution />");

        Assert.Equal(Path.GetFullPath(dir.Root), Path.GetFullPath(GitHubExport.FindRoot(deep)!));
    }

    [Fact]
    public void SkipFor_setzt_den_Text_nur_in_der_GitHub_Fassung()
    {
        Assert.Equal("prüft interne Doku, nicht in der GitHub-Fassung", GitHubExport.SkipFor(true));
        Assert.Null(GitHubExport.SkipFor(false));
    }

    /// <summary>Wächter für beide Fassungen, deshalb <c>[Fact]</c>: Als <c>[InternalFact]</c> übersprang er sich genau
    /// dann, wenn die Marker-Datei im Baum lag, also wenn er scheitern müsste. Die Marker-Datei und die interne Doku liegen nie zusammen im Baum; die Attribute überspringen genau
    /// in der GitHub-Fassung.</summary>
    [Fact]
    public void Marker_Datei_und_interne_Doku_liegen_nie_zusammen_im_Baum()
    {
        var root = Repository.Root();
        var isExport = GitHubExport.IsExport(root);
        var internalDocs = Directory.Exists(Path.Combine(root, "docs")) || File.Exists(Path.Combine(root, "CLAUDE.md"));

        Assert.False(isExport && internalDocs,
            "build/github-export.txt kennzeichnet die GitHub-Fassung und entsteht nur im Schnappschuss des Release-Skripts; " +
            "neben docs/ oder CLAUDE.md überspränge sie alle Tests mit [InternalFact]/[InternalTheory].");
        Assert.Equal(GitHubExport.SkipFor(isExport), new InternalFactAttribute().Skip);
        Assert.Equal(GitHubExport.SkipFor(isExport), new InternalTheoryAttribute().Skip);
    }
}
