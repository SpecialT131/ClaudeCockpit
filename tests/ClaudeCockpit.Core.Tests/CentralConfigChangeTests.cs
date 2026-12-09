// CentralConfigChangeTests.cs – was eine neue config.json für die Leser der Zentrale ändert (CentralConfigChange)
// Stand: 2026-11-21
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralConfigChangeTests
{
    private static readonly CockpitConfig D = CockpitConfig.Default;

    [Fact]
    public void Andere_Schluessel_aendern_weder_Claude_noch_das_Archiv()
    {
        var after = D with
        {
            Theme = "dark", ArtifactsProjectOpen = !D.ArtifactsProjectOpen, ArtifactsProjectSort = "name", VoiceButtonMode = "toggle",
            ArtifactsInApp = !D.ArtifactsInApp, CentralAgentsPoll = 0, CentralListMode = "time", FontSize = D.FontSize + 2,
        };
        var change = CentralConfigChange.Of(D, after);

        Assert.False(change.ClaudePath);
        Assert.False(change.Archive);
        Assert.Equal(new CentralConfigChange(false, false), CentralConfigChange.Of(D, D));
    }

    [Theory]
    [InlineData(null, @"C:\Tools\claude.exe", true)]
    [InlineData(@"C:\Tools\claude.exe", null, true)]
    [InlineData(@"C:\Tools\claude.exe", @"D:\claude.exe", true)]
    [InlineData(@"C:\Tools\claude.exe", @"c:\tools\CLAUDE.EXE", false)]   // dieselbe Datei unter Windows
    [InlineData(@"C:\Tools\claude.exe", @" C:\Tools\claude.exe ", false)]
    [InlineData(null, "", false)]                                        // leer heißt suchen wie null
    [InlineData(null, null, false)]
    public void ClaudePath_geaendert(string? before, string? after, bool expected)
    {
        Assert.Equal(expected, CentralConfigChange.Of(D with { ClaudePath = before }, D with { ClaudePath = after }).ClaudePath);
    }

    [Fact]
    public void Jeder_Schluessel_archive_zaehlt()
    {
        Assert.True(CentralConfigChange.Of(D, D with { ArchiveEnabled = !D.ArchiveEnabled }).Archive);
        Assert.True(CentralConfigChange.Of(D, D with { ArchiveFolder = @"F:\Archiv" }).Archive);
        Assert.True(CentralConfigChange.Of(D with { ArchiveFolder = @"F:\Archiv" }, D with { ArchiveFolder = @"F:\Anders" }).Archive);
        Assert.True(CentralConfigChange.Of(D, D with { ArchiveProjects = [new ArchiveProject(@"C:\p", @"F:\p")] }).Archive);
        Assert.True(CentralConfigChange.Of(D, D with { ArchiveSyncMinutes = D.ArchiveSyncMinutes + 1 }).Archive);
        Assert.True(CentralConfigChange.Of(D, D with { ArchiveFormerFolders = [@"F:\Alt"] }).Archive);

        // Gleiche Inhalte in neuen Listen (ConfigStore liest jedes Mal neu) zählen nicht.
        var a = D with { ArchiveProjects = [new ArchiveProject(@"C:\p", @"F:\p")], ArchiveFormerFolders = [@"F:\Alt"] };
        var b = D with { ArchiveProjects = [new ArchiveProject(@"C:\p", @"F:\p")], ArchiveFormerFolders = [@"F:\Alt"] };
        Assert.False(CentralConfigChange.Of(a, b).Archive);
    }

    [Fact]
    public void Archiv_nur_neu_lesen_wenn_geaendert_und_nicht_minimiert()
    {
        var changed = new CentralConfigChange(ClaudePath: false, Archive: true);
        var same = new CentralConfigChange(ClaudePath: true, Archive: false);
        var visible = CentralReadStages.For(open: true, minimized: false, active: false);
        var minimized = CentralReadStages.For(open: true, minimized: true, active: false);
        var closed = CentralReadStages.For(open: false, minimized: false, active: false);

        Assert.Equal(CentralArchiveReload.Now, CentralConfigChange.ArchiveReload(changed, visible));
        Assert.Equal(CentralArchiveReload.Now, CentralConfigChange.ArchiveReload(changed, CentralReadStages.For(true, false, true)));
        Assert.Equal(CentralArchiveReload.OnRestore, CentralConfigChange.ArchiveReload(changed, minimized));
        Assert.Equal(CentralArchiveReload.None, CentralConfigChange.ArchiveReload(changed, closed));
        Assert.Equal(CentralArchiveReload.None, CentralConfigChange.ArchiveReload(same, visible));
        Assert.Equal(CentralArchiveReload.None, CentralConfigChange.ArchiveReload(same, minimized));
    }

    [Fact]
    public void Argumente()
    {
        Assert.Throws<ArgumentNullException>(() => CentralConfigChange.Of(null!, D));
        Assert.Throws<ArgumentNullException>(() => CentralConfigChange.Of(D, null!));
        Assert.Throws<ArgumentNullException>(() => CentralConfigChange.ArchiveReload(null!, default));
    }
}
