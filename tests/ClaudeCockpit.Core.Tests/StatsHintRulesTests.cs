// StatsHintRulesTests.cs – Tests der Regeltabelle der Statistik-Hinweise
// Stand: 2026-12-01
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class StatsHintRulesTests
{
    [Fact]
    public void Tabelle_gleich_der_festen_Kopie()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Daten", "hinweis-regeln-2026-11-30.txt");
        var lines = File.ReadAllLines(path).Where(l => l.Length > 0 && l[0] != '#').ToArray();
        Assert.Equal(lines.Length, StatsHintRules.All.Count);
        for (var i = 0; i < lines.Length; i++)
        {
            var f = lines[i].Split(';');
            Assert.Equal(7, f.Length);
            var r = StatsHintRules.All[i];
            Assert.Equal(f[0], r.Id);
            Assert.Equal(f[1], r.Level);
            Assert.Equal(f[2], r.Topic);
            Assert.Equal(f[3], r.Scope);
            Assert.Equal(f[4], r.Source);
            Assert.Equal("2026-11-30", r.CheckedOn);
            Assert.Equal("2.1.332", r.CheckedVersion);
            Assert.Equal(f[6] == "-" ? null : f[6], r.MinVersion);
            var limits = f[5].Split(',').Select(p => p.Split('=')).ToDictionary(p => p[0], p => long.Parse(p[1]));
            Assert.Equal(limits.OrderBy(p => p.Key), r.Limits.OrderBy(p => p.Key));
        }
    }

    [Fact]
    public void Jede_Quelle_ist_ein_https_Link_nach_UrlPolicy()
    {
        foreach (var r in StatsHintRules.All)
        {
            Assert.StartsWith("https://", r.Source);
            Assert.Equal(LinkKind.Browser, UrlPolicy.Classify(r.Source).Kind);
        }
    }

    [Fact]
    public void Of_findet_und_wirft_bei_unbekannt()
    {
        Assert.Equal("H15", StatsHintRules.Of("H15").Id);
        Assert.Throws<KeyNotFoundException>(() => StatsHintRules.Of("H99"));
    }

    [Fact]
    public void H15_gleich_ModelWeights() =>
        Assert.Equal(ModelWeights.LongPromptTokens, StatsHintRules.Of("H15").Limits["tokens"]);

    [Theory]
    [InlineData("2.1.332", "2.1.169", true)]
    [InlineData("2.1.92", "2.1.169", false)]
    [InlineData("2.1.169", "2.1.169", true)]
    [InlineData("2.2", "2.1.169", true)]
    [InlineData("2.1", "2.1.0", true)]
    [InlineData("10.0.0", "9.9.9", true)]
    [InlineData(null, "2.1.169", false)]
    [InlineData("abc", "2.1.169", false)]
    [InlineData("", "2.1.169", false)]
    [InlineData("2.1.332", null, true)]
    [InlineData(null, null, true)]
    public void VersionAtLeast(string? version, string? min, bool expected) =>
        Assert.Equal(expected, StatsHintRules.VersionAtLeast(version, min));
}
