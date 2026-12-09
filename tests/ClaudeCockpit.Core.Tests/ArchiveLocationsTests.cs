// ArchiveLocationsTests.cs – Ablageort je Sitzung (ArchiveLocations)
// Stand: 2026-11-05
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveLocationsTests
{
    [Fact]
    public void Laengster_Projektpfad_gewinnt()
    {
        var l = new ArchiveLocations(@"D:\std", [new(@"F:\P", @"D:\a"), new(@"F:\P\sub", @"D:\b")]);
        Assert.Equal(@"D:\b", l.FolderFor(@"F:\P\sub\x"));
        Assert.Equal(@"D:\a", l.FolderFor(@"F:\P\other"));
    }

    [Fact]
    public void Unterordner_gehoert_zum_Projekt()
    {
        var l = new ArchiveLocations(null, [new(@"F:\P", @"D:\a")]);
        Assert.Equal(@"D:\a", l.FolderFor(@"F:\P\src"));
    }

    [Fact]
    public void Nachbarordner_mit_gleichem_Anfang_gehoert_nicht_dazu()
    {
        var l = new ArchiveLocations(@"D:\std", [new(@"F:\Projekt", @"D:\a")]);
        Assert.Equal(@"D:\std", l.FolderFor(@"F:\Projekt2"));
    }

    [Fact]
    public void Gross_klein_und_Schraegstrich_am_Ende_egal()
    {
        var l = new ArchiveLocations(null, [new(@"f:\projekt\", @"D:\a")]);
        Assert.Equal(@"D:\a", l.FolderFor(@"F:\PROJEKT"));
        Assert.Equal(@"D:\a", l.FolderFor(@"F:\Projekt\"));
    }

    [Fact]
    public void Ohne_Standardort_und_ohne_Projekt_kein_Ort()
    {
        var l = new ArchiveLocations(null, []);
        Assert.Null(l.FolderFor(@"F:\P"));
        Assert.False(l.HasAny);
        Assert.Empty(l.Folders);
    }

    [Fact]
    public void Ungueltiger_Ort_wird_ausgelassen()
    {
        var l = new ArchiveLocations(@"\\server\share", [
            new(@"F:\P", @"\\server\x"), new(@"F:\Q", @"relativ\x"), new(@"F:\R", @"\\.\C:\x"), new(@"rel", @"D:\ok"), new(@"F:\S", @"D:\s")]);
        Assert.Equal([@"D:\s"], l.Folders);
        Assert.True(l.HasAny);
        Assert.Null(l.FolderFor(@"F:\P"));
    }

    [Fact]
    public void Folders_sind_eindeutig()
    {
        var l = new ArchiveLocations(@"D:\a", [new(@"F:\P", @"d:\A\"), new(@"F:\Q", @"D:\b")]);
        Assert.Equal(2, l.Folders.Count);
    }
}
