// StatsMathTests.cs – Rechenregeln der Statistik für Claude (MCP) gleich der Seite
// Zweck: Gewicht je Modell und Stufe (Sätze als Konstanten aus ModelWeights 2026-11-24), „Aus dem Cache“, Anteil, Grundlast,
//        ≈ Token, Eintrag des Katalogs (catalogOf), nameKey und die Reihenfolge byUse/byEst samt Gleichstand nach Name und Schlüssel.
// Stand: 2026-12-02
using ClaudeCockpit.Core.Stats;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsMathTests
{
    [Fact]
    public void Gewicht_nach_Saetzen_je_Mio_Token()
    {
        // Sonnet 4.5: 3 / 3,75 / 6 / 0,30 / 15 je Mio.
        Assert.Equal(21_000m / 1_000_000m, StatsMath.Weight(1000, 2000, 0, 10_000, 500, "claude-sonnet-4-5", 0));
        Assert.Equal(8_400m / 1_000_000m, StatsMath.Weight(100, 0, 1000, 2000, 100, "claude-sonnet-4-5-20250929", 0));
        Assert.Equal(60_000m / 1_000_000m, StatsMath.Weight(0, 0, 0, 150_000, 1000, "claude-sonnet-4-5", 1));
        Assert.Equal(2_700m / 1_000_000m, StatsMath.Weight(10_000, 4000, 0, 20_000, 2000, "claude-haiku-5-5", 0));
        Assert.Equal(9_500m / 1_000_000m, StatsMath.Weight(2000, 0, 0, 120_000, 1000, "claude-haiku-5-5", 1));
        // 10 000 × 0,50 + 4000 × 0,625 + 1000 × 1 + 20 000 × 0,05 + 100 × 2,50 = 5000 + 2500 + 1000 + 1000 + 250
        Assert.Equal(9_750m / 1_000_000m, StatsMath.Weight(10_000, 4000, 1000, 20_000, 100, "claude-haiku-5-5[1m]", 1));
    }

    [Theory]
    [InlineData("claude-zukunft-9")]
    [InlineData("claude-opus-4-9")]   // spätere Fassung bekommt nicht die Sätze von „Opus 4“
    [InlineData("")]
    public void Unbekanntes_Modell_hat_kein_Gewicht(string model) =>
        Assert.Null(StatsMath.Weight(1000, 0, 0, 0, 100, model, 0));

    [Fact]
    public void Cache_Anteil_und_Grundlast()
    {
        Assert.Equal(25m, StatsMath.Cache(new StatsTokens(100, 200, 100, 999)));
        Assert.Null(StatsMath.Cache(new StatsTokens(0, 0, 0, 500)));
        Assert.Equal(25m, StatsMath.Share(1, 4));
        Assert.Equal(0m, StatsMath.Share(5, 0));          // Ganzes 0 → 0 wie shareOf
        Assert.Equal(3000m * 2 * 100 / 6100, StatsMath.BaselineShare(3000, 2, 6100));
        Assert.Equal(100m, StatsMath.BaselineShare(122_000, 2, 135_000));   // höchstens 100
        Assert.Null(StatsMath.BaselineShare(null, 2, 100));
        Assert.Null(StatsMath.BaselineShare(100, 0, 100));
        Assert.Null(StatsMath.BaselineShare(100, 2, 0));
        Assert.Null(StatsMath.BaselineShare(-1, 2, 100));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 1)]          // 0,5 → 1 (vom Nullpunkt weg)
    [InlineData(4, 1)]
    [InlineData(4002, 1001)]    // 1000,5 → 1001
    [InlineData(4001, 1000)]
    public void Schaetzung_Zeichen_durch_vier(long chars, long est) => Assert.Equal(est, StatsMath.Estimate(chars));

    [Fact]
    public void Katalog_wie_catalogOf()
    {
        IReadOnlyList<StatsModelInfo> catalog =
        [
            new("claude-opus-4-5", "Opus 4.5", 200_000),
            new("claude-opus-4-5-long", "Opus lang", 1_000_000),
            new("claude-haiku-5-5-20260101", "Haiku 5.5", 300_000),
            new("claude-x", "X", 0),
        ];
        Assert.Equal("Opus 4.5", StatsMath.CatalogOf("claude-opus-4-5", catalog)?.Name);
        Assert.Equal("Opus 4.5", StatsMath.CatalogOf("claude-opus-4-5[1m]", catalog)?.Name);
        Assert.Equal("Opus 4.5", StatsMath.CatalogOf("claude-opus-4-5-20251101", catalog)?.Name);
        Assert.Null(StatsMath.CatalogOf("claude-opus-4-5-202511011", catalog));      // neun Ziffern: keine Grenze
        Assert.Null(StatsMath.CatalogOf("claude-opus-4-50", catalog));
        Assert.Equal("Haiku 5.5", StatsMath.CatalogOf("claude-haiku-5-5", catalog)?.Name);   // Datum hinter der Kennung im Katalog
        Assert.Null(StatsMath.CatalogOf(null, catalog));
        Assert.Null(StatsMath.WindowOf(StatsMath.CatalogOf("claude-x", catalog)));      // Fenster 0 = unbekannt
        Assert.Equal(300_000, StatsMath.WindowOf(StatsMath.CatalogOf("claude-haiku-5-5", catalog)));
    }

    [Fact]
    public void NameKey_wie_artifact_format() =>
        Assert.Equal("arger ubel ossig strasse", StatsMath.NameKey("Ärger Übel Össig Straße"));

    private static StatsRankRow Exact(string key, string name, decimal? share, long tokens = 0) =>
        new(key, name, share, 1, new StatsTokens(tokens, 0, 0, 0), null, null, null, null, null, null);

    private static StatsRankRow Est(string key, string name, long? est) =>
        new(key, name, 0, 0, null, null, 1, est, 0, null, null);

    [Fact]
    public void ByUse_Anteil_dann_ohne_Gewicht_nach_Token_dann_Name_und_Schluessel()
    {
        var rows = new List<StatsRankRow>
        {
            Exact("u1", "unbekannt klein", null, 10),
            Exact("k3", "Zeta", 10m),
            Exact("u2", "unbekannt groß", null, 500),
            Exact("k1", "arm", 10m),
            Exact("k2", "Ärger", 10m),
            Exact("k4", "oben", 50m),
            Exact("k6", "b", 10m),
            Exact("k5", "B", 10m),
        };
        rows.Sort(StatsMath.ByUse);
        Assert.Equal(["k4", "k2", "k1", "k5", "k6", "k3", "u2", "u1"], rows.Select(r => r.Key));
    }

    [Fact]
    public void ByEst_nach_Schaetzung_Bilder_als_Null_dann_Name()
    {
        var rows = new List<StatsRankRow> { Est("b", "Write", 100), Est("g", "Glob", null), Est("e", "Edit", 100), Est("x", "Bash", 1002) };
        rows.Sort(StatsMath.ByEst);
        Assert.Equal(["x", "e", "b", "g"], rows.Select(r => r.Key));
    }
}
