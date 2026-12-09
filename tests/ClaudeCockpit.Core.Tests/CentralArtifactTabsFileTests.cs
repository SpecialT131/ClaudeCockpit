// CentralArtifactTabsFileTests.cs – Reiterdatei der Anzeige claude.ai in der Zentrale (CentralArtifactTabsFile)
// Zweck: Rundweg, Verwerfen fremder Links und Doppelter, front,
//        kaputte und zu große Datei, Save über 64 KB, die Datei ist nie eine Statusdatei.
// Stand: 2026-11-25
using System.Text;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralArtifactTabsFileTests
{
    private const string A = "https://claude.ai/artifact/aaa-111";
    private const string B = "https://claude.ai/code/artifact/bbb-222";
    private const string C = "https://claude.ai/artifact/ccc-333";

    private static string PathIn(TempDir dir) => dir.Combine(CentralArtifactTabsFile.FileName);

    [Fact]
    public void Save_Load_Rundweg()
    {
        using var dir = new TempDir();
        var data = new CentralArtifactTabsData([new("k1", A, "Eins"), new("k2", B, null), new("k3", C, "Drei")], "k2");
        Assert.True(CentralArtifactTabsFile.Save(dir.Root, data));
        var back = CentralArtifactTabsFile.Load(dir.Root);
        Assert.NotNull(back);
        Assert.Equal("k2", back!.Front);
        Assert.Equal(data.Tabs, back.Tabs);
        Assert.True(CentralArtifactTabsFile.Save(dir.Root, data));   // byte-gleich: nichts geschrieben, trotzdem true
        Assert.Empty(Directory.GetFiles(dir.Root, "*.tmp"));
    }

    [Fact]
    public void IsTooLarge_trennt_Uebergroesse_von_Dateifehler()
    {
        var small = new CentralArtifactTabsData([new("k1", A, "Eins")], "k1");
        Assert.False(CentralArtifactTabsFile.IsTooLarge(small));
        var huge = new CentralArtifactTabsData(
            Enumerable.Range(0, 400).Select(i => new ArtifactTabEntry("k" + i, $"https://claude.ai/artifact/id{i:D5}", new string('x', 300))).ToList(),
            "k0");
        Assert.True(CentralArtifactTabsFile.IsTooLarge(huge));
        using var dir = new TempDir();
        Assert.False(CentralArtifactTabsFile.Save(dir.Root, huge));
        Assert.False(File.Exists(PathIn(dir)));
    }
    [Fact]
    public void Save_ohne_Reiter_schreibt_leere_Liste_mit_front_null()
    {
        using var dir = new TempDir();
        Assert.True(CentralArtifactTabsFile.Save(dir.Root, new CentralArtifactTabsData([], "x")));
        var back = CentralArtifactTabsFile.Load(dir.Root);
        Assert.Equal(new CentralArtifactTabsData([], null).Front, back!.Front);
        Assert.Empty(back.Tabs);
    }

    [Fact]
    public void Load_verwirft_fremde_Links_und_Doppelte()
    {
        using var dir = new TempDir();
        File.WriteAllText(PathIn(dir), $$"""
            {"front":"k3","tabs":[
              {"key":"k1","url":"{{A}}?x=1#y","title":"Eins"},
              {"key":"","url":"{{B}}","title":"leer"},
              {"key":"k2","url":"https://example.com/artifact/zzz","title":"fremd"},
              {"key":"k1","url":"{{B}}","title":"doppelter Schlüssel"},
              {"key":"k4","url":"{{A}}/","title":"doppelter Link"},
              null,
              {"key":"k3","url":"{{C}}","title":"  "}
            ]}
            """, new UTF8Encoding(false));
        var data = CentralArtifactTabsFile.Load(dir.Root);
        Assert.NotNull(data);
        Assert.Equal([new ArtifactTabEntry("k1", A, "Eins"), new ArtifactTabEntry("k3", C, null)], data!.Tabs);
        Assert.Equal("k3", data.Front);
    }

    [Theory]
    [InlineData("\"nope\"")]
    [InlineData("null")]
    [InlineData("\"\"")]
    public void Load_front_unbekannt_wird_erster_Reiter(string front)
    {
        using var dir = new TempDir();
        File.WriteAllText(PathIn(dir), $$"""{"front":{{front}},"tabs":[{"key":"k1","url":"{{A}}"},{"key":"k2","url":"{{B}}"}]}""");
        Assert.Equal("k1", CentralArtifactTabsFile.Load(dir.Root)!.Front);
    }

    [Fact]
    public void Load_ohne_gueltigen_Reiter_front_null()
    {
        using var dir = new TempDir();
        File.WriteAllText(PathIn(dir), """{"front":"k1","tabs":[{"key":"k1","url":"https://example.com/x"}]}""");
        var data = CentralArtifactTabsFile.Load(dir.Root);
        Assert.Empty(data!.Tabs);
        Assert.Null(data.Front);
    }

    [Fact]
    public void Load_beschaedigt_oder_zu_gross_null()
    {
        using var dir = new TempDir();
        Assert.Null(CentralArtifactTabsFile.Load(dir.Root));   // fehlt
        File.WriteAllText(PathIn(dir), "{ kaputt");
        Assert.Null(CentralArtifactTabsFile.Load(dir.Root));
        File.WriteAllText(PathIn(dir), "[1,2]");
        Assert.Null(CentralArtifactTabsFile.Load(dir.Root));
        File.WriteAllText(PathIn(dir), """{"front":null}""");   // keine Liste
        Assert.Null(CentralArtifactTabsFile.Load(dir.Root));
        File.WriteAllText(PathIn(dir), """{"front":null,"tabs":[{"key":"k1","url":"https://claude.ai/artifact/a"}],"pad":"""
                                       + new string('x', CockpitStatusStore.MaxBytes) + "\"}");
        Assert.Null(CentralArtifactTabsFile.Load(dir.Root));   // über 64 KB
        Assert.Null(CentralArtifactTabsFile.Load(Path.Combine(dir.Root, "gibt-es-nicht")));
    }

    [Fact]
    public void Save_ueber_64_KB_schreibt_nicht()
    {
        using var dir = new TempDir();
        var small = new CentralArtifactTabsData([new("k1", A, "alt")], "k1");
        Assert.True(CentralArtifactTabsFile.Save(dir.Root, small));
        var before = File.ReadAllBytes(PathIn(dir));

        var big = Enumerable.Range(0, 600)
            .Select(i => new ArtifactTabEntry("key-" + i, "https://claude.ai/artifact/id-" + i, new string('t', 200))).ToList();
        Assert.False(CentralArtifactTabsFile.Save(dir.Root, new CentralArtifactTabsData(big, "key-0")));
        Assert.Equal(before, File.ReadAllBytes(PathIn(dir)));   // die alte Fassung bleibt
        Assert.Empty(Directory.GetFiles(dir.Root, "*.tmp"));
    }

    [Fact]
    public void Save_normalisiert_und_laesst_Ungueltiges_weg()
    {
        using var dir = new TempDir();
        Assert.True(CentralArtifactTabsFile.Save(dir.Root, new CentralArtifactTabsData(
            [new("k1", A + "?a=b", "Eins"), new("k2", "https://evil.example/artifact/x", "fremd"), new("k1", B, "doppelt")], "k2")));
        var text = File.ReadAllText(PathIn(dir));
        Assert.DoesNotContain("evil", text, StringComparison.Ordinal);
        Assert.DoesNotContain("?a=b", text, StringComparison.Ordinal);
        var back = CentralArtifactTabsFile.Load(dir.Root);
        Assert.Equal([new ArtifactTabEntry("k1", A, "Eins")], back!.Tabs);
        Assert.Equal("k1", back.Front);
    }

    [Fact]
    public void Contains_findet_Schluessel_oder_Link()
    {
        var data = new CentralArtifactTabsData([new("k1", A, null)], "k1");
        Assert.True(CentralArtifactTabsFile.Contains(data, "k1", "https://x"));
        Assert.True(CentralArtifactTabsFile.Contains(data, "andere", A));
        Assert.False(CentralArtifactTabsFile.Contains(data, "andere", B));
        Assert.False(CentralArtifactTabsFile.Contains(data, "K1", A.ToUpperInvariant()));
    }

    [Fact]
    public void Datei_wird_nie_als_Statusdatei_gelesen()
    {
        using var dir = new TempDir();
        Assert.True(CentralArtifactTabsFile.Save(dir.Root, new CentralArtifactTabsData([new("k1", A, null)], "k1")));
        Assert.True(CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", A, null, DateTimeOffset.UtcNow)));
        Assert.True(File.Exists(PathIn(dir)));
        Assert.True(File.Exists(dir.Combine(CentralArtifactRequest.FileName)));
        Assert.Empty(CockpitStatusStore.ReadAll(dir.Root, (_, _) => true, deleteDead: false));
        Assert.Empty(CockpitStatusStore.ReadAll(dir.Root, (_, _) => false, deleteDead: true));
        Assert.True(File.Exists(PathIn(dir)));   // auch mit deleteDead nicht gelöscht
        Assert.True(File.Exists(dir.Combine(CentralArtifactRequest.FileName)));
    }
}
