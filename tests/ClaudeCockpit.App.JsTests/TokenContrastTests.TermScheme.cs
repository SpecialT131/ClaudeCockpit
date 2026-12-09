// TokenContrastTests.TermScheme.cs – Terminal-Farbschemata „Werkbank“ und „Windows Terminal“ aus css/tokens.css
// Stand: 2026-12-01
using System.Globalization;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class TokenContrastTests
{
    /// <summary>Die 16 Grundfarben des Terminals (ohne „--“), in der Reihenfolge von ITheme.</summary>
    private static readonly string[] TermPalette =
    [
        "term-black", "term-red", "term-green", "term-yellow", "term-blue", "term-magenta", "term-cyan", "term-white",
        "term-bright-black", "term-bright-red", "term-bright-green", "term-bright-yellow", "term-bright-blue",
        "term-bright-magenta", "term-bright-cyan", "term-bright-white",
    ];

    /// <summary>
    /// Paare auf dem Grund des Terminals aus den übrigen Tests dieser Klasse (Vordergrund, Hintergrund, Mindestwert): Was dort
    /// gegen den Grund von „Windows Terminal“ geprüft ist, muss auf dem Grund der Werkbank ebenso halten.
    /// </summary>
    private static readonly (string Foreground, string Background, double Minimum)[] OnTermGround =
    [
        ("search-active-background", "term-background", 3.0),   // Aktiver_Suchtreffer_lesbar_und_erkennbar
        ("term-foreground", "search-match-background", 4.5),    // Übrige_Suchtreffer_lesbar_und_erkennbar
        ("search-match-border", "term-background", 3.0),
        ("wb-accent", "term-background", 3.0),               // Ziehlinie_sichtbar, Reiterleiste_lesbar
        ("term-foreground", "term-background", 4.5),            // Diff_und_Terminaldarstellung_lesbar
        ("wb-text-3", "term-background", 4.5),
        ("wb-error", "term-background", 4.5),
        ("wb-state-running", "term-background", 4.5),
        ("code-key", "term-background", 4.5),                   // Vorschau_lesbar
        ("code-string", "term-background", 4.5),
        ("code-number", "term-background", 4.5),
        ("code-literal", "term-background", 4.5),
        ("code-punct", "term-background", 4.5),
        ("code-tag", "term-background", 4.5),
        ("code-attr", "term-background", 4.5),
        ("code-comment", "term-background", 4.5),
        ("wb-gutter", "term-background", 4.5),
        ("wb-text", "term-background", 4.5),
        ("wb-text-3", "term-background", 4.5),
        ("md-link", "term-background", 4.5),                    // Markdown_lesbar, Agententexte_als_Markdown_lesbar
        ("wb-field-border", "term-background", 3.0),
        ("wb-text-2", "term-background", 4.5),
        ("wb-focus", "term-background", 3.0),                // Reiterleiste_lesbar
    ];

    /// <summary>Block :root[data-theme="…"][data-term-scheme="…"] aus tokens.css (genau einer, sonst scheitert der Test).</summary>
    private static Dictionary<string, string> SchemeBlock(string theme, string scheme)
    {
        var css = Regex.Replace(File.ReadAllText(TokensPath), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var blocks = SchemeBlocks().Matches(css).Where(m => m.Groups[1].Value == theme && m.Groups[2].Value == scheme).ToList();
        Assert.True(blocks.Count == 1, $"{theme}/{scheme}: {blocks.Count} Blöcke :root[data-theme=\"{theme}\"][data-term-scheme=\"{scheme}\"], verlangt genau einer");
        return Variable().Matches(blocks[0].Groups[3].Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim(), StringComparer.Ordinal);
    }

    /// <summary>Wirksame Tokens eines Farbsatzes mit Terminal-Schema: „windows“ = der Themenblock, „werkbank“ = darüber sein Block.</summary>
    private static Dictionary<string, string> SchemeTokens(string theme, string scheme)
    {
        var tokens = Tokens(theme);
        if (scheme == "windows")
            return tokens;
        foreach (var (name, value) in SchemeBlock(theme, scheme))
            tokens[name] = value;
        return tokens;
    }

    private static void AssertSchemeContrast(string theme, string scheme, string foreground, string background, double minimum)
    {
        var tokens = SchemeTokens(theme, scheme);
        var ratio = Contrast(tokens[foreground], tokens[background]);
        Assert.True(ratio >= minimum,
            $"{theme}/{scheme}: {foreground} ({tokens[foreground]}) auf {background} ({tokens[background]}) hat {ratio:0.00}:1, verlangt {minimum}:1");
    }

    /// <summary>#rrggbbaa über einem deckenden Grund #rrggbb (wie der Renderer die Auswahl über die Zelle legt) → #rrggbb.</summary>
    private static string Over(string translucent, string ground)
    {
        Assert.Matches("^#[0-9a-fA-F]{8}$", translucent);
        var alpha = int.Parse(translucent.AsSpan(7, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        return Mix(translucent[..7], ground, alpha);
    }

    [Fact]
    public void Werkbank_Schema_vollstaendig_und_vor_dem_Zusatz()
    {
        // Das Schema ersetzt alle --term-*-Farben eines Farbsatzes und nur sie.
        // Werte als #rrggbb bzw. #rrggbbaa (Auswahl, Bildlaufleiste), keine Verweise. Beide Blöcke stehen nach den Themenblöcken
        // (sonst überschrieben diese sie bei gleicher Spezifität) und vor dem Zusatz der Zentrale.
        var css = Regex.Replace(File.ReadAllText(TokensPath), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var addition = Regex.Match(css, """:root\[data-surface="central"\]\[data-theme\]\s*\{""");
        Assert.True(addition.Success, "Zusatz der Zentrale fehlt");
        var lastTheme = ThemeBlock().Matches(css).Max(m => m.Index);
        var schemes = SchemeBlocks().Matches(css).ToList();
        Assert.Equal(new[] { "dark/werkbank", "light/werkbank" }, schemes.Select(m => $"{m.Groups[1].Value}/{m.Groups[2].Value}").Order(StringComparer.Ordinal).ToArray());
        foreach (var block in schemes)
        {
            Assert.True(block.Index > lastTheme, "Die Blöcke der Werkbank stehen nach beiden Themenblöcken.");
            Assert.True(block.Index < addition.Index, "Die Blöcke der Werkbank stehen vor dem Zusatz der Zentrale.");
        }
        foreach (var theme in new[] { "dark", "light" })
        {
            var expected = Tokens(theme).Keys.Where(k => k.StartsWith("term-", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
            var block = SchemeBlock(theme, "werkbank");
            // Neben den 25 --term-* nur die Markdown-Tokens des Reiters: dunkel Link und Codegrund, hell nur der Link.
            var md = theme == "dark" ? new[] { "md-code-bg", "md-link" } : new[] { "md-link" };
            Assert.Equal(expected.Concat(md).Order(StringComparer.Ordinal).ToArray(), block.Keys.Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(25 + md.Length, block.Count); // TERMINAL_TOKENS in theme.js: Grund, Schrift, Cursor (2), Auswahl (2), Bildlaufleiste (3), 16 Farben
            foreach (var (name, value) in block)
                Assert.Matches(name.StartsWith("term-selection", StringComparison.Ordinal) || name.StartsWith("term-scrollbar", StringComparison.Ordinal)
                    ? "^#[0-9a-f]{8}$" : "^#[0-9a-f]{6}$", value);
        }
    }

    [Fact]
    public void Werkbank_Anker()
    {
        // Grund, Schrift, gedämpft (brightBlack, Claudes gedimmter Text), Grün und Link. Links zeichnet Claude in
        // der Palettenfarbe 12: Sie trägt den Akzent als Text der Werkbank.
        var dark = SchemeBlock("dark", "werkbank");
        Assert.Equal("#0f1a20", dark["term-background"]);
        Assert.Equal("#e3eef0", dark["term-foreground"]);
        Assert.Equal("#86a0a7", dark["term-bright-black"]);
        Assert.Equal("#7fd08a", dark["term-green"]);
        Assert.Equal("#5fdcd2", dark["term-bright-blue"]);
        var light = SchemeBlock("light", "werkbank");
        Assert.Equal("#ffffff", light["term-background"]);
        Assert.Equal("#0f262c", light["term-foreground"]);
        Assert.Equal("#00686d", light["term-bright-blue"]);
        // hell sind white und brightWhite hell (wie One Half Light), black dunkel.
        Assert.Equal(("#c5d3d6", "#e3eef0"), (light["term-white"], light["term-bright-white"]));
        // Markdown-Reiter im Rahmen der Werkbank (Link wie der Terminal-Link, Codegrund etwas heller als der Grund; tok-comment hält dort 4,5:1).
        Assert.Equal(("#5fdcd2", "#172630"), (dark["md-link"], dark["md-code-bg"]));
        Assert.Equal("#00686d", light["md-link"]);
        Assert.False(light.ContainsKey("md-code-bg"), "hell bleibt --md-code-bg unverändert");
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_lesbar(string theme)
    {
        // Schrift und jede Grundfarbe außer black mindestens 4,5:1 auf dem Grund (brightBlack, Claudes gedämpfter Text,
        // eingeschlossen); die Schrift unter dem Blockcursor (cursorAccent) auf dem Cursor ebenso.
        AssertSchemeContrast(theme, "werkbank", "term-foreground", "term-background", 4.5);
        // Dunkel ist black (ein Grund) ausgenommen; hell sind white und brightWhite ausgenommen, dafür muss black auf dem Grund und auf white lesbar sein (weiß auf black bzw. black auf white).
        var exempt = theme == "dark" ? new[] { "term-black" } : new[] { "term-white", "term-bright-white" };
        foreach (var color in TermPalette.Where(c => !exempt.Contains(c)))
            AssertSchemeContrast(theme, "werkbank", color, "term-background", 4.5);
        if (theme == "light")
        {
            AssertSchemeContrast(theme, "werkbank", "term-black", "term-background", 4.5);
            AssertSchemeContrast(theme, "werkbank", "term-black", "term-white", 4.5);
            AssertSchemeContrast(theme, "werkbank", "term-white", "term-black", 4.5);
            AssertSchemeContrast(theme, "werkbank", "term-bright-white", "term-black", 4.5);
        }
        AssertSchemeContrast(theme, "werkbank", "term-cursor-accent", "term-cursor", 4.5);
        AssertSchemeContrast(theme, "werkbank", "term-cursor", "term-background", 3.0);
        // Auswahl (halbdurchsichtig über dem Grund): erkennbar (aktiv deutlicher als ohne Fokus) und die Schrift darauf lesbar.
        var tokens = SchemeTokens(theme, "werkbank");
        var ground = tokens["term-background"];
        var active = Over(tokens["term-selection-background"], ground);
        var inactive = Over(tokens["term-selection-inactive-background"], ground);
        Assert.True(Contrast(active, ground) >= 1.4, $"{theme}: Auswahl {active} gegen den Grund {Contrast(active, ground):0.00}:1, verlangt 1,4:1");
        Assert.True(Contrast(inactive, ground) >= 1.15, $"{theme}: Auswahl ohne Fokus {inactive} gegen den Grund {Contrast(inactive, ground):0.00}:1, verlangt 1,15:1");
        Assert.True(Contrast(active, ground) > Contrast(inactive, ground), $"{theme}: Auswahl mit Fokus deutlicher als ohne");
        foreach (var selection in new[] { active, inactive })
            Assert.True(Contrast(tokens["term-foreground"], selection) >= 4.5, $"{theme}: Schrift auf der Auswahl {selection} unter 4,5:1");
    }

    [Theory]
    [InlineData("dark", "werkbank")]
    [InlineData("light", "werkbank")]
    [InlineData("dark", "windows")]
    [InlineData("light", "windows")]
    public void Bausteine_auf_dem_Grund_beider_Schemata_lesbar(string theme, string scheme)
    {
        // Vorschau-Reiter, Markdown, Detailansicht und Suche liegen auf --term-background; ihre Farben (nicht --term-*)
        // bleiben in beiden Schemata dieselben und müssen auf beiden Gründen halten.
        foreach (var (foreground, background, minimum) in OnTermGround)
            AssertSchemeContrast(theme, scheme, foreground, background, minimum);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Markdown_Tokens_lesbar(string theme)
    {
        // Link und Codegrund des Markdown-Reiters (und der Agententexte) in der Werkbank; der Rahmen sieht sie über
        // data-term-scheme am <html> (frameDocument, tokens.css im Rahmen).
        foreach (var token in SyntaxTokens)
            AssertSchemeContrast(theme, "werkbank", token, "md-code-bg", 4.5);
        AssertSchemeContrast(theme, "werkbank", "wb-text", "md-code-bg", 4.5);
        AssertSchemeContrast(theme, "werkbank", "wb-text-3", "md-code-bg", 4.5);
        AssertSchemeContrast(theme, "werkbank", "md-link", "md-code-bg", 4.5);
        foreach (var background in new[] { "term-background", "wb-raised", "wb-card" })
            AssertSchemeContrast(theme, "werkbank", "md-link", background, 4.5);
    }

    [Fact]
    public void Windows_Terminal_bleibt_Campbell_und_One_Half_Light()
    {
        // Gegenprobe: Das Schema „windows“ sind die heutigen Werte der Themenblöcke.
        var dark = SchemeTokens("dark", "windows");
        Assert.Equal(("#0c0c0c", "#cccccc", "#3b78ff"), (dark["term-background"], dark["term-foreground"], dark["term-bright-blue"]));
        var light = SchemeTokens("light", "windows");
        Assert.Equal(("#ffffff", "#383a42", "#61afef"), (light["term-background"], light["term-foreground"], light["term-bright-blue"]));
    }

    [GeneratedRegex("""\:root\[data-theme="(dark|light)"\]\[data-term-scheme="([a-z]+)"\]\s*\{([^}]*)\}""")]
    private static partial Regex SchemeBlocks();
}
