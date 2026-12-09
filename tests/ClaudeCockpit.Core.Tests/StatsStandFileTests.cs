// StatsStandFileTests.cs – Tests von stats-stand.json
// Zweck: Hin und zurück (alle Felder, window null, efforts mit und ohne), kaputt/unbekannte version → null, unbekannte Felder
//        ignoriert, Lesen während File.Replace (nie null bei vorhandener Datei), Pfade, Build aus dem Katalog. Nur Temp-Ordner.
// Stand: 2026-12-02
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsStandFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cockpit-stand-" + Guid.NewGuid().ToString("N"));
    private string StandFile => StatsPaths.StandPath(StatsPaths.ForTesting(_dir));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static StatsStand Sample() => new(
        new DateTimeOffset(2026, 12, 2, 10, 0, 0, 123, TimeSpan.Zero).AddTicks(4567),
        new DateTimeOffset(2026, 12, 2, 10, 0, 5, TimeSpan.Zero), true, StatsStore.SchemaVersion,
        [new StatsModelInfo("claude-opus-5", "Opus 5", 200000, ["low", "high"]), new StatsModelInfo("claude-x", "X", null)]);

    [Fact]
    public void Pfade_LiegenNebenDerDatenbank()
    {
        var db = StatsPaths.ForTesting(_dir);
        Assert.Equal(Path.Combine(_dir, "stats-stand.json"), StatsPaths.StandPath(db));
        Assert.Equal(Path.Combine(_dir, "hints-report.json"), StatsPaths.ReportPath(db));
        Assert.Equal(Path.Combine(_dir, "requests"), StatsPaths.RequestsFolder(db));
    }

    [Fact]
    public void HinUndZurueck_AlleFelder_WindowNullUndEfforts()
    {
        Assert.True(StatsStandFile.Write(StandFile, Sample(), out var failure));
        Assert.Null(failure);
        var read = StatsStandFile.Read(StandFile)!;
        var s = Sample();
        Assert.Equal(s.StartedAt, read.StartedAt);
        Assert.Equal(s.FinishedAt, read.FinishedAt);
        Assert.True(read.Complete);
        Assert.Equal(StatsStore.SchemaVersion, read.Schema);
        Assert.Equal(2, read.Models.Count);
        Assert.Equal(("claude-opus-5", "Opus 5", (long?)200000), (read.Models[0].Id, read.Models[0].Name, read.Models[0].Window));
        Assert.Equal(["low", "high"], read.Models[0].Efforts);
        Assert.Null(read.Models[1].Window);
        Assert.True(read.Models[1].Efforts is null or { Count: 0 });
        Assert.Equal((byte)'{', File.ReadAllBytes(StandFile)[0]);   // kein BOM
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void OhneZeiten_CompleteFalse_HinUndZurueck()
    {
        Assert.True(StatsStandFile.Write(StandFile, new StatsStand(null, null, false, 2, []), out _));
        var read = StatsStandFile.Read(StandFile)!;
        Assert.Null(read.StartedAt);
        Assert.Null(read.FinishedAt);
        Assert.False(read.Complete);
        Assert.Empty(read.Models);
    }

    [Fact]
    public void FehlendesEffortsFeldInDerDatei_ErgibtNullOderLeer()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StandFile, """{"version":1,"complete":true,"schema":2,"models":[{"id":"a","name":"A","window":1000}]}""");
        var m = Assert.Single(StatsStandFile.Read(StandFile)!.Models);
        Assert.True(m.Efforts is null or { Count: 0 });
        Assert.Equal(1000, m.Window);
    }

    [Fact]
    public void UnbekannteFelder_WerdenIgnoriert()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StandFile, """{"version":1,"zukunft":{"a":1},"complete":true,"schema":2,"models":[{"id":"a","name":"A","extra":[1]},{"name":"ohne id"}]}""");
        var read = StatsStandFile.Read(StandFile)!;
        Assert.True(read.Complete);
        Assert.Equal("a", Assert.Single(read.Models).Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("kein json")]
    [InlineData("[]")]
    [InlineData("{\"complete\":true}")]
    [InlineData("{\"version\":2,\"complete\":true,\"schema\":2}")]
    [InlineData("{\"version\":\"1\"}")]
    public void KaputtOderUnbekannteVersion_ErgibtNull(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StandFile, content);
        Assert.Null(StatsStandFile.Read(StandFile));
    }

    [Fact]
    public void FehlendeDatei_ErgibtNull_OhneAnzulegen()
    {
        Assert.Null(StatsStandFile.Read(StandFile));
        Assert.False(Directory.Exists(_dir));
    }

    [Fact]
    public void Write_Misslingt_LiefertFalseMitGrund()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "datei"), "x");
        Assert.False(StatsStandFile.Write(Path.Combine(_dir, "datei", "stand.json"), Sample(), out var failure));
        Assert.False(string.IsNullOrEmpty(failure));
    }

    [Fact]
    public async Task LesenWaehrendFileReplace_NieNull_BeiVorhandenerDatei()
    {
        Assert.True(StatsStandFile.Write(StandFile, Sample(), out _));
        using var stop = new CancellationTokenSource();
        var writeFailures = 0;
        var writes = 0;
        var writer = Task.Run(() =>
        {
            var n = 0;
            while (!stop.IsCancellationRequested)
            {
                if (!StatsStandFile.Write(StandFile, Sample() with { Schema = 2 + (n++ % 2) }, out _)) writeFailures++;
                Interlocked.Increment(ref writes);
            }
        });
        // so lange lesen, bis der Schreiber wirklich mitläuft (mindestens 50 Ersetzungen während des Lesens).
        var bad = 0;
        var reads = 0;
        while ((reads < 200 || Volatile.Read(ref writes) < 50) && reads < 100_000)
        {
            if (StatsStandFile.Read(StandFile) is null) bad++;
            reads++;
        }
        await stop.CancelAsync();
        await writer;
        Assert.True(Volatile.Read(ref writes) >= 50, $"nur {writes} Ersetzungen während {reads} Lesungen");
        Assert.Equal(0, bad);
        Assert.Equal(0, writeFailures);
    }

    // die beiden Wartezweige gezielt (Wartezeit eingeschleust, gezählt).

    [Fact]
    public void GesperrteDatei_WartetViermal_DannNull()
    {
        Assert.True(StatsStandFile.Write(StandFile, Sample(), out _));
        using var hold = new FileStream(StandFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var waits = 0;
        Assert.Null(StatsJsonFile.ReadBytes(StandFile, _ => waits++));
        Assert.Equal(4, waits);
    }

    [Fact]
    public void FehlendeDatei_OhneTmp_WartetViermal_DannNull()
    {
        Directory.CreateDirectory(_dir);
        var waits = 0;
        Assert.Null(StatsJsonFile.ReadBytes(StandFile, _ => waits++));
        Assert.Equal(4, waits);
    }

    [Fact]
    public void FehlendeDatei_MitTmpDaneben_WartetLaenger_UndLiestDieNeue()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StandFile + ".0123.tmp", "x");
        var waits = 0;
        var bytes = StatsJsonFile.ReadBytes(StandFile, _ =>
        {
            if (++waits == 8) File.WriteAllText(StandFile, "{}");   // der Schreiber wird erst nach 8 × 25 ms fertig
        });
        Assert.NotNull(bytes);
        Assert.Equal(8, waits);
    }

    [Fact]
    public void FehlendeDatei_MitTmpDaneben_HoechstensZwanzigWartezeiten()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StandFile + ".0123.tmp", "x");
        var waits = 0;
        Assert.Null(StatsJsonFile.ReadBytes(StandFile, _ => waits++));
        Assert.Equal(20, waits);
    }

    [Fact]
    public void Build_AusDemKatalog_SchemaNamenFensterEfforts()   // Stand der Zentrale
    {
        var start = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        var stand = StatsStandFile.Build(start, start.AddSeconds(5), true,
        [
            new CatalogModel("claude-opus-5", "Opus 5 aus dem Katalog", 200000, ["low", "high"]),
            new CatalogModel("claude-opus-5-5", "", 1000000, []),        // ohne Namen im Katalog: aus ModelWeights
            new CatalogModel("claude-unbekannt-1", "  ", null, []),      // weder noch: leer (die Leser nehmen dann die Kennung)
            new CatalogModel("", "ohne Kennung", 1, []),                 // fällt weg
        ]);
        Assert.Equal(start, stand.StartedAt);
        Assert.Equal(start.AddSeconds(5), stand.FinishedAt);
        Assert.True(stand.Complete);
        Assert.Equal(StatsStore.SchemaVersion, stand.Schema);
        Assert.Equal(["claude-opus-5", "claude-opus-5-5", "claude-unbekannt-1"], stand.Models.Select(m => m.Id));
        Assert.Equal(["Opus 5 aus dem Katalog", "Opus 5.5", ""], stand.Models.Select(m => m.Name));
        Assert.Equal([200000L, 1000000L, null], stand.Models.Select(m => m.Window));
        Assert.Equal(["low", "high"], stand.Models[0].Efforts);
        Assert.Null(stand.Models[1].Efforts);
        // hin und zurück wie jeder Stand
        Assert.True(StatsStandFile.Write(StandFile, stand, out _));
        var read = StatsStandFile.Read(StandFile)!;
        Assert.Equal(stand.Models.Select(m => (m.Id, m.Name, m.Window)), read.Models.Select(m => (m.Id, m.Name, m.Window)));
        Assert.Equal(["low", "high"], read.Models[0].Efforts);

        var fresh = StatsStandFile.Build(null, null, false, []);   // Created, Rebuilt, SetAside: ohne Zeiten, nicht vollständig
        Assert.Null(fresh.StartedAt);
        Assert.Null(fresh.FinishedAt);
        Assert.False(fresh.Complete);
        Assert.Equal(StatsStore.SchemaVersion, fresh.Schema);
        Assert.Empty(fresh.Models);
    }
}
