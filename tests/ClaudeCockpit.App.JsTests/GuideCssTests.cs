// GuideCssTests.cs – Wächter für css/guide.css und seine Einbindung
// Zweck: guide.css steht in allen drei Seiten, trägt den Kopf, liest nur Variablen (keine eigenen Farben), schaltet Übergänge bei
//        prefers-reduced-motion ab, hat einen Kontrastmodus, kein Pulsieren; die Module setzen nur Klassen, die es gibt; die Blase
//        nutzt weder innerHTML noch scrollIntoView noch aria-modal und nur Symbole über icon().
// Stand: 2026-12-04
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class GuideCssTests
{
    private static string Wwwroot(params string[] path) =>
        File.ReadAllText(Path.Combine([AppContext.BaseDirectory, "wwwroot", .. path]));

    [Theory]
    [InlineData("central.html")]
    [InlineData("index.html")]
    [InlineData("agents.html")]
    public void Seite_laedt_guide_css_als_letztes_Stylesheet(string page)
    {
        var links = Regex.Matches(Wwwroot(page), """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal("css/guide.css", links[^1]);
    }

    [Fact]
    public void Stylesheet_mit_Kopf_nur_Variablen_Bewegung_und_Kontrastmodus()
    {
        var raw = Wwwroot("css", "guide.css");
        Assert.StartsWith("/*\n  guide.css – ", raw.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Matches(@"Stand: \d{4}-\d{2}-\d{2}", raw[..raw.IndexOf("*/", StringComparison.Ordinal)]);
        var css = Regex.Replace(raw, @"/\*.*?\*/", "", RegexOptions.Singleline);
        Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(", css);
        Assert.DoesNotMatch(@"@keyframes|\banimation\s*:", css);
        Assert.Matches(@"@media\s*\(\s*prefers-reduced-motion\s*:\s*reduce\s*\)", css);
        Assert.Matches(@"@media\s*\(\s*forced-colors\s*:\s*active\s*\)", css);
        Assert.Contains("@starting-style", css, StringComparison.Ordinal);
        Assert.DoesNotContain("display: flex;\n  position: fixed", css, StringComparison.Ordinal);
        // Die Blase setzt kein display (der Browser verbirgt sie ohne Popover): keine Regel .wb-guide { … display … }.
        var bubble = Regex.Match(css, @"\n\.wb-guide\s*\{([^}]*)\}").Groups[1].Value;
        Assert.NotEmpty(bubble);
        Assert.DoesNotContain("display", bubble, StringComparison.Ordinal);
        Assert.Contains("overflow: visible", bubble, StringComparison.Ordinal);
    }

    // Der Dialog lag mit 17 Hinweisen bis y = 1730 in einem 761 px hohen Fenster, „Alle erneut zeigen“ und
    // „Schließen“ waren nicht erreichbar. Grund: Im Raster des Scrims (place-items: center, Zeile auto) bezieht sich „100 %“ auf die
    // Zeile, die mit dem Inhalt wächst. Die Höhe muss am Fenster hängen (vh), die Liste rollt (G 10).
    [Fact]
    public void Dialog_ist_hoechstens_Fensterhoehe_minus_48_und_die_Liste_rollt()
    {
        var css = Regex.Replace(Wwwroot("css", "guide.css"), @"/\*.*?\*/", "", RegexOptions.Singleline).Replace("\r\n", "\n", StringComparison.Ordinal);
        var dialog = Regex.Match(css, @"\n\.wb-guide-dialog\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Contains("max-height: calc(100vh - 48px)", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("max-height: calc(100%", dialog, StringComparison.Ordinal);
        var body = Regex.Match(css, @"\n\.wb-guide-dialog__body\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Contains("overflow: auto", body, StringComparison.Ordinal);
        Assert.Contains("min-height: 0", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Leerer_Platz_in_der_Statusleiste_hat_keinen_Innenrand()
    {
        var css = Regex.Replace(Wwwroot("css", "guide.css"), @"/\*.*?\*/", "", RegexOptions.Singleline).Replace("\r\n", "\n", StringComparison.Ordinal);
        foreach (Match m in Regex.Matches(css, @"([^{}]*\.status-spacer\.wb-guide-slot--offer[^{}]*)\{([^}]*)\}"))
        {
            if (m.Groups[2].Value.Contains("padding", StringComparison.Ordinal))
                Assert.Contains(":not(:empty)", m.Groups[1].Value, StringComparison.Ordinal);
        }
        Assert.Matches(@"\.status-spacer\.wb-guide-slot--offer:not\(:empty\)\s*\{[^}]*padding-inline", css);
    }

    [Fact]
    public void Module_setzen_nur_vorhandene_Klassen_und_keine_verbotenen_Aufrufe()
    {
        var css = Regex.Replace(Wwwroot("css", "guide.css"), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var own = Regex.Matches(css, @"\.(wb-guide[\w-]*)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        foreach (var file in new[] { "guide-bubble.js", "guide-dialog.js" })
        {
            var code = Regex.Replace(Wwwroot("js", file), @"/\*.*?\*/|//[^\n]*", "", RegexOptions.Singleline);
            foreach (Match m in Regex.Matches(code, @"['` ](wb-guide[\w-]*)"))
            {
                var name = m.Groups[1].Value;
                if (name.EndsWith("-title", StringComparison.Ordinal) || name.EndsWith("-text", StringComparison.Ordinal) || name.EndsWith("-step", StringComparison.Ordinal))
                    continue; // Ids, keine Klassen
                Assert.Contains(name, own);
            }
            Assert.DoesNotContain("innerHTML", code, StringComparison.Ordinal);
            Assert.DoesNotContain("insertAdjacentHTML", code, StringComparison.Ordinal);
            Assert.DoesNotContain("scrollIntoView", code, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"\\u(E[0-9A-Fa-f]{3}|F[0-8][0-9A-Fa-f]{2})", code);
        }
        var bubbleCode = Wwwroot("js", "guide-bubble.js");
        Assert.DoesNotContain("aria-modal", Regex.Replace(bubbleCode, @"/\*.*?\*/|//[^\n]*", "", RegexOptions.Singleline), StringComparison.Ordinal);
        Assert.Contains("popover: 'manual'", bubbleCode, StringComparison.Ordinal);
    }
}
