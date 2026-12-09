// PageMarkupTests.Central.Fix3.cs
// Zweck: hält am Text der Datei fest: der Kopfkommentar nennt die heutigen Schwellen und trägt kein Kommentarende vor einer Abfrage; der Block
//        schaltet die Rohzeile nie ein und lässt die Token-Zellen Blöcke; die Mittelstufe hat Zeilenhöhe und Innenabstand des Entscheids
//        (36 px, 6 px, mittig); kein Block für die Breiten der Mittelstufe.
// Stand: 2026-11-24
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class PageMarkupTests
{
    [Fact]
    public void Statistik_Kopf_der_Datei_nennt_die_heutigen_Schwellen()
    {
        var css = Read("css", "central-stats.css");
        var head = css[..css.IndexOf("*/", StringComparison.Ordinal)];
        foreach (var n in new[] { "1190", "970", "870", "860", "640", "540", "820", "650" })
            Assert.Contains(n + " px", head, StringComparison.Ordinal);
        Assert.DoesNotContain("unter 540 px", head, StringComparison.Ordinal);
        Assert.DoesNotContain("unter 1190 px (Nachtrag", head, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\*/[ \t]*@container", css);   // Kommentarende und Abfrage nie in einer Zeile
    }

    [Fact]
    public void Statistik_Block_schaltet_die_Rohzeile_nie_ein_und_die_Mitte_hat_ihre_Masse()
    {
        var css = CentralSheet("central-stats.css");
        foreach (var width in new[] { "859", "639", "539", "819", "649" })
        {
            var open = Regex.Match(css, @"@container\s+wb-statsec\s*\(\s*max-width:\s*" + width + @"px\s*\)\s*\{");
            Assert.True(open.Success, $"Block unter {width} + 1 px fehlt");
            var block = Block(css, open.Index + open.Length - 1);
            Assert.DoesNotContain("__raw", block, StringComparison.Ordinal);       // die Rohzeile bleibt aus (Basisregel display: none)
            Assert.DoesNotContain("__c-tok", block, StringComparison.Ordinal);     // die Token-Zellen bleiben Blöcke der allgemeinen Regel
        }
        Assert.Matches(@"\.wb-stattab__raw\s*\{\s*display:\s*none;", css);
        foreach (var (min, max, cls) in new[] { ("860", "1189", "r1"), ("640", "969", "r2"), ("540", "869", "r3") })
        {
            var mid = Regex.Match(css, @"@container\s+wb-statsec\s*\(\s*min-width:\s*" + min + @"px\s*\)\s*and\s*\(\s*max-width:\s*" + max + @"px\s*\)\s*\{");
            var block = Block(css, mid.Index + mid.Length - 1);
            Assert.Matches(@"\.wb-stattab--" + cls + @" td, \.wb-stattab--" + cls + @" th\.wb-stattab__rowhead\s*\{[^}]*padding-top:\s*6px;[^}]*padding-bottom:\s*6px;"
                + @"[^}]*height:\s*auto;[^}]*min-height:\s*36px;[^}]*vertical-align:\s*middle;", block);
            Assert.Matches(@"\.wb-stattab--" + cls + @" \.wb-stattab__c-name\s*\{[^}]*vertical-align:\s*middle;", block);
        }
        // Es gibt keinen Block, der erst bei den Breiten der Mittelstufe beginnt (die Obergrenzen 1189, 969, 869 stehen nur hinter einem min-width).
        Assert.Empty(Regex.Matches(css, @"@container\s+wb-statsec\s*\(\s*max-width:\s*(1189|969|869)px\s*\)"));
    }
}
