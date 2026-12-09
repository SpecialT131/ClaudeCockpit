// CentralArtifactRequestTests.cs – Wunschdatei „Artefakt als Reiter der Zentrale zeigen“ (CentralArtifactRequest)
// Zweck: TryTake liest und löscht immer, Frist 30 s, Zukunft über 5 s,
//        fremder Link, der letzte Wunsch gilt.
// Stand: 2026-11-25
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralArtifactRequestTests
{
    private const string A = "https://claude.ai/artifact/aaa-111";
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private static string FileIn(TempDir dir) => dir.Combine(CentralArtifactRequest.FileName);

    [Fact]
    public void TryTake_liest_und_loescht()
    {
        using var dir = new TempDir();
        Assert.True(CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", A + "?x=1", "Titel", Now)));
        var got = CentralArtifactRequest.TryTake(dir.Root, Now.AddSeconds(2));
        Assert.Equal(new CentralArtifactRequestData("k1", A, "Titel", Now), got);
        Assert.False(File.Exists(FileIn(dir)));
        Assert.Empty(Directory.GetFiles(dir.Root));
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now.AddSeconds(2)));   // nur einmal
    }

    [Fact]
    public void Discard_nimmt_den_Wunsch_zurueck_und_ist_ohne_Datei_oder_Ordner_harmlos()
    {
        using var dir = new TempDir();
        Assert.True(CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", A, "Titel", Now)));
        CentralArtifactRequest.Discard(dir.Root);
        Assert.False(File.Exists(FileIn(dir)));
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now));   // eine später gestartete Zentrale öffnet nichts
        CentralArtifactRequest.Discard(dir.Root);
        CentralArtifactRequest.Discard(Path.Combine(dir.Root, "gibt-es-nicht"));
    }
    [Fact]
    public void TryTake_ohne_Datei_null()
    {
        using var dir = new TempDir();
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now));
        Assert.Null(CentralArtifactRequest.TryTake(Path.Combine(dir.Root, "gibt-es-nicht"), Now));
    }

    [Fact]
    public void TryTake_aelter_als_30_s_null_und_geloescht()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), CentralArtifactRequest.MaxAge);
        using var dir = new TempDir();
        CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", A, null, Now));
        Assert.NotNull(CentralArtifactRequest.TryTake(dir.Root, Now.AddSeconds(30)));   // genau 30 s gilt noch
        CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", A, null, Now));
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now.AddSeconds(31)));
        Assert.False(File.Exists(FileIn(dir)));
    }

    [Fact]
    public void TryTake_aus_der_Zukunft_ueber_5_s_null()
    {
        using var dir = new TempDir();
        CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", A, null, Now.AddSeconds(5)));
        Assert.NotNull(CentralArtifactRequest.TryTake(dir.Root, Now));   // 5 s Uhrabweichung sind erlaubt
        CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", A, null, Now.AddSeconds(6)));
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now));
        Assert.False(File.Exists(FileIn(dir)));
    }

    [Fact]
    public void TryTake_fremder_Link_null()
    {
        using var dir = new TempDir();
        Assert.False(CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", "https://example.com/artifact/x", null, Now)));
        // Eine fremde Datei von Hand: wird gelesen, verworfen und gelöscht.
        File.WriteAllText(FileIn(dir), $$"""{"key":"k1","url":"https://example.com/artifact/x","title":null,"at":"{{Now:O}}"}""");
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now));
        Assert.False(File.Exists(FileIn(dir)));
    }

    [Fact]
    public void TryTake_kaputt_oder_zu_gross_null_und_geloescht()
    {
        using var dir = new TempDir();
        File.WriteAllText(FileIn(dir), "{ kaputt");
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now));
        Assert.False(File.Exists(FileIn(dir)));
        File.WriteAllText(FileIn(dir), $$"""{"key":"k1","url":"{{A}}","at":"{{Now:O}}","pad":"{{new string('x', CockpitStatusStore.MaxBytes)}}"}""");
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now));
        Assert.False(File.Exists(FileIn(dir)));
        File.WriteAllText(FileIn(dir), $$"""{"key":"","url":"{{A}}","at":"{{Now:O}}"}""");   // leerer Schlüssel
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now));
        Assert.Empty(Directory.GetFiles(dir.Root));
    }

    [Fact]
    public void Der_letzte_Wunsch_gilt()
    {
        using var dir = new TempDir();
        CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k1", A, "Eins", Now));
        CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("k2", "https://claude.ai/artifact/bbb", "Zwei", Now.AddSeconds(1)));
        var got = CentralArtifactRequest.TryTake(dir.Root, Now.AddSeconds(2));
        Assert.Equal("k2", got!.Key);
        Assert.Null(CentralArtifactRequest.TryTake(dir.Root, Now.AddSeconds(2)));
    }

    [Fact]
    public void Save_lehnt_ungueltigen_Schluessel_ab()
    {
        using var dir = new TempDir();
        Assert.False(CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData("", A, null, Now)));
        Assert.False(CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData(new string('k', 1025), A, null, Now)));
        Assert.True(CentralArtifactRequest.Save(dir.Root, new CentralArtifactRequestData(new string('k', 1024), A, null, Now)));
    }
}
