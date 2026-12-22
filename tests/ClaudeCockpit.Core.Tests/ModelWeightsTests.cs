// ModelWeightsTests.cs – Tests der Gewichtstabelle nach Anthropics Preisliste
// Zweck: Prüfwerte der Recherche (Opus 5.5, Sonnet 5.5, Fable 5.2, Haiku 5.5), Faktoren für Cache schreiben, Treffer über das
//        längste Präfix und die Gegenprobe der Tabelle gegen die feste Kopie der Preisliste.
// Stand: 2026-12-22
using System.Globalization;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class ModelWeightsTests
{
    [Fact]
    public void Opus_5_5_4_und_20_Cache_lesen_0_05()
    {
        var r = ModelWeights.Find("claude-opus-5-5")!.Rates;
        Assert.Equal(4m, r.In);
        Assert.Equal(20m, r.Out);
        Assert.Equal(0.05m, r.Read / r.In);
    }

    [Fact]
    public void Sonnet_5_5_2_und_10_Cache_lesen_0_05()
    {
        var r = ModelWeights.Find("claude-sonnet-5-5")!.Rates;
        Assert.Equal(2m, r.In);
        Assert.Equal(10m, r.Out);
        Assert.Equal(0.05m, r.Read / r.In);
    }

    [Fact]
    public void Fable_5_2_8_und_40_Cache_lesen_0_025()
    {
        var r = ModelWeights.Find("claude-fable-5-2")!.Rates;
        Assert.Equal(8m, r.In);
        Assert.Equal(40m, r.Out);
        Assert.Equal(0.025m, r.Read / r.In);
    }

    [Fact]
    public void Haiku_5_5_bis_100k_0_10_und_0_50_darueber_0_50_und_2_50()
    {
        var w = ModelWeights.Find("claude-haiku-5-5")!;
        Assert.Equal(0.10m, w.Rates.In);
        Assert.Equal(0.50m, w.Rates.Out);
        Assert.NotNull(w.Long);
        Assert.Equal(0.50m, w.Long!.In);
        Assert.Equal(2.50m, w.Long.Out);
        Assert.Equal(100_000, ModelWeights.LongPromptTokens);
    }

    [Fact]
    public void Cache_schreiben_1_25_und_2_fach()
    {
        foreach (var w in ModelWeights.All)
        {
            foreach (var r in new[] { w.Rates, w.Long }.Where(x => x is not null))
            {
                Assert.Equal(1.25m, r!.W5 / r.In);
                Assert.Equal(2m, r.W1h / r.In);
            }
        }
    }

    [Theory]
    [InlineData("claude-haiku-4-5-20251001", "Haiku 4.5")]
    [InlineData("claude-opus-5-5[1m]", "Opus 5.5")]
    [InlineData("claude-opus-5-6", "Opus 5.6")]
    [InlineData("claude-opus-5-6[1m]", "Opus 5.6")]
    [InlineData("claude-sonnet-5-6", "Sonnet 5.6")]
    [InlineData("claude-sonnet-5-6-20261221", "Sonnet 5.6")]
    [InlineData("claude-opus-4-20250514", "Opus 4")]
    [InlineData("claude-opus-4-1-20250805", "Opus 4.1")]
    [InlineData("claude-sonnet-5", "Sonnet 5")]
    [InlineData("claude-sonnet-5-5-20261101", "Sonnet 5.5")]
    [InlineData("claude-sonnet-5-5-20261101[1m]", "Sonnet 5.5")]
    [InlineData("claude-haiku-4-5@20251001", "Haiku 4.5")]
    [InlineData("claude-opus-5-5:0", "Opus 5.5")]
    public void Find_laengstes_Praefix_mit_Datum_und_Zusatz(string id, string name)
        => Assert.Equal(name, ModelWeights.Find(id)?.Name);

    [Fact]
    public void Find_null_Kennung_null() => Assert.Null(ModelWeights.Find(null!));

    [Theory]
    [InlineData("")]
    [InlineData("gpt-5")]
    [InlineData("claude-opus-4-9")]   // unbekannte spätere Fassung: nicht auf „Opus 4“ raten
    [InlineData("claude-fable-5-3")]
    [InlineData("<synthetic>")]
    public void Find_unbekannt_null(string id) => Assert.Null(ModelWeights.Find(id));

    [Fact]
    public void Tabelle_gleich_der_festen_Kopie()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Daten", "modell-gewichte-2026-12-22.txt");
        var lines = File.ReadAllLines(path).Where(l => l.Length > 0 && l[0] != '#').ToArray();
        Assert.Equal(lines.Length, ModelWeights.All.Count);
        for (var i = 0; i < lines.Length; i++)
        {
            var f = lines[i].Split(';');
            Assert.Equal(12, f.Length);
            var w = ModelWeights.All[i];
            Assert.Equal(f[0], w.Prefix);
            Assert.Equal(f[1], w.Name);
            Assert.Equal(Rates(f, 2), w.Rates);
            Assert.Equal(f[7] == "-" ? null : Rates(f, 7), w.Long);
        }
    }

    private static WeightRates Rates(string[] f, int at)
    {
        decimal P(int k) => decimal.Parse(f[at + k], CultureInfo.InvariantCulture);
        return new WeightRates(P(0), P(1), P(2), P(3), P(4));
    }
}
