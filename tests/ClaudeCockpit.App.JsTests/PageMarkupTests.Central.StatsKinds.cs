// PageMarkupTests.Central.StatsKinds.cs – feste Regel für die Tabelle „Token nach Art“ in schmalen Abschnitten (central-stats.css)
// Zweck: Die Tabelle hat drei Zahlenspalten zu je 140 px (table-layout: fixed). Unter ≈ 580 px Abschnittsbreite – Zoom 200 % ergibt dort
//        ≈ 318 px – lief sie um 143 px aus der Karte. Ab 579 px teilen sich die Zahlenspalten die Breite in Prozent, der Name darf umbrechen.
//        Die Trenner der zweiten Reihe der Kennzahlen einer Sitzung (central.css, drei Spalten) gelten
//        nur für ihr Raster .wb-figures--rows, nicht für die vier Felder des Überblicks der Statistik oder andere .wb-figures.
// Stand: 2026-11-25
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class PageMarkupTests
{
    [Fact]
    public void Statistik_Token_nach_Art_teilt_die_Spalten_in_schmalen_Abschnitten_in_Prozent()
    {
        var css = CentralSheet("central-stats.css");
        var open = Regex.Match(css, @"@container\s+wb-statsec\s*\(\s*max-width:\s*579px\s*\)\s*\{");
        Assert.True(open.Success, "Block unter 580 px fehlt");
        var block = Block(css, open.Index + open.Length - 1);
        Assert.Matches(@"\.wb-statkinds__table th:not\(:first-child\),\s*\.wb-statkinds__table td:not\(:first-child\)\s*\{[^}]*width:\s*25%;", block);
        Assert.Matches(@"\.wb-statkinds__table td:first-child\s*\{[^}]*white-space:\s*normal;", block);
        // die breite Fassung bleibt: drei Spalten zu 140 px
        Assert.Matches(@"\.wb-statkinds__table th:not\(:first-child\),\s*\.wb-statkinds__table td:not\(:first-child\)\s*\{[^}]*width:\s*140px;", css);
    }

    [Fact]
    public void Trenner_der_Kennzahlen_einer_Sitzung_treffen_den_Ueberblick_der_Statistik_nicht()
    {
        var css = CentralSheet("central.css");
        var rules = Regex.Matches(css, @"([^{}]*\.wb-fig:nth-child\((?:n \+ 4|3n \+ 1)\)[^{}]*)\{");
        Assert.Equal(2, rules.Count);
        foreach (Match rule in rules)
        {
            // nur das Raster der Sitzungskarte mit zweiter Reihe (central-detail.js), nie jedes .wb-figures
            var selector = rule.Groups[1].Value.Split('\n').Last().Trim();
            Assert.StartsWith(".wb-figures--rows > .wb-fig:nth-child(", selector);
        }
    }
}
