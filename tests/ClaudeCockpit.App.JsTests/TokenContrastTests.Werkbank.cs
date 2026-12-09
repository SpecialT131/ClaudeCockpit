// TokenContrastTests.Werkbank.cs – Farben der Gestaltungssprache C „Werkbank“ (--wb-*) aus css/tokens.css
// Stand: 2026-12-01
using System.Globalization;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class TokenContrastTests
{
    /// <summary>Flächen, auf denen Text der Werkbank steht.</summary>
    private static readonly string[] WbTextSurfaces =
    [
        "wb-bg", "wb-bg-hover", "wb-panel", "wb-panel-hover", "wb-card", "wb-raised", "wb-selected", "wb-control",
        "wb-control-hover", "wb-control-pressed", "wb-seg-selected", "wb-field", "wb-error-bg", "wb-warn-bg", "wb-info-bg",
        "wb-code-bg",
    ];

    private static readonly string[] WbStates =
        ["wb-state-waiting", "wb-state-running", "wb-state-done", "wb-state-idle", "wb-state-ended"];

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Texte_lesbar(string theme)
    {
        // 4.7: Text 1–3, Akzent als Text und Links auf allen Flächen der Zentrale; Regel: --wb-text-3 nie auf --wb-bg-hover
        // (hell 4,37:1). Schrift auf Akzent und Abzeichen; Stufenfarben auf Panel, Karte, deckendem Ersatz und ihrem Grund.
        foreach (var surface in WbTextSurfaces)
        {
            foreach (var text in new[] { "wb-text", "wb-text-2", "wb-text-3", "wb-accent-text", "wb-link" })
            {
                if (text == "wb-text-3" && surface == "wb-bg-hover")
                    continue;
                AssertContrast(theme, text, surface, 4.5);
            }
        }
        AssertContrast(theme, "wb-on-accent", "wb-accent", 4.5);
        AssertContrast(theme, "wb-on-accent", "wb-accent-hover", 4.5);
        AssertContrast(theme, "wb-on-badge", "wb-badge", 4.5);
        foreach (var (level, ground) in new[] { ("wb-error", "wb-error-bg"), ("wb-warn", "wb-warn-bg"), ("wb-info", "wb-info-bg") })
            foreach (var surface in new[] { "wb-panel", "wb-card", "wb-raised", ground })
                AssertContrast(theme, level, surface, 4.5);
        foreach (var surface in new[] { "wb-control", "wb-control-hover" }) // .button--danger
            AssertContrast(theme, "wb-error", surface, 4.5);
        // Zeilennummern, Diffzeichen, git-Marken und „geändert“ auf den Flächen der
        // Liste und der Vorschau; Schrift auf Treffer- und Diffgründen; Zeichen und Nummern auf ihren Diffgründen.
        foreach (var surface in FilesSurfaces)
            foreach (var text in new[] { "wb-gutter", "wb-diff-add", "wb-diff-del", "wb-warn", "wb-info", "wb-text-3" })
                AssertContrast(theme, text, surface, 4.5);
        foreach (var sign in new[] { "wb-diff-add", "wb-diff-del" })
            AssertContrast(theme, sign, "wb-control-hover", 4.5);
        foreach (var ground in new[] { "wb-match", "wb-diff-add-bg", "wb-diff-del-bg" })
            AssertContrast(theme, "wb-text", ground, 4.5);
        foreach (var ground in new[] { "wb-diff-add-bg", "wb-diff-del-bg" })
            AssertContrast(theme, "wb-gutter", ground, 4.5);
        AssertContrast(theme, "wb-diff-add", "wb-diff-add-bg", 4.5);
        AssertContrast(theme, "wb-diff-del", "wb-diff-del-bg", 4.5);
        AssertContrast(theme, "wb-diff-hunk", "wb-diff-hunk-bg", 4.5);
    }

    /// <summary>Flächen der Liste und der Vorschau im Bereich „Dateien“.</summary>
    private static readonly string[] FilesSurfaces = ["wb-panel", "wb-panel-hover", "wb-card", "wb-raised", "wb-selected", "wb-code-bg"];

    /// <summary>Einfärbung der Text-Vorschau (preview-pane.css, --code-*).</summary>
    private static readonly string[] CodeColors = ["code-key", "code-string", "code-number", "code-literal", "code-punct", "code-tag", "code-attr", "code-comment"];

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Einfaerbung_der_Vorschau_auf_Codegrund_und_Flaeche(string theme)
    {
        // 6.6: --code-* bleiben unverändert und tragen auf --wb-code-bg (Vorschau) und --wb-panel; nicht auf --wb-selected, --wb-match
        // und den Diffgründen – dort gelten nur --wb-text und die Zeichenfarben (6.3).
        foreach (var color in CodeColors)
            foreach (var surface in new[] { "wb-code-bg", "wb-panel" })
                AssertContrast(theme, color, surface, 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Zustaende_lesbar(string theme)
    {
        // 4.8: Zustandswort und Symbol stehen in der Zustandsfarbe auf Grund, Panel, überfahrener Zeile, Karte, Ersatz und Auswahl.
        foreach (var state in WbStates)
            foreach (var surface in new[] { "wb-bg", "wb-panel", "wb-panel-hover", "wb-card", "wb-raised", "wb-selected" })
                AssertContrast(theme, state, surface, 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Band_lesbar(string theme)
    {
        // 4.7, „Band“: Texte, Zustände, Fehler und Warnung auf Band, überfahrener und gewählter Zeile; Text 1 und 2 auch auf
        // der Segmentleiste des Bands und ihrem gewählten Segment.
        foreach (var surface in new[] { "wb-band", "wb-band-hover", "wb-band-selected" })
        {
            foreach (var text in new[] { "wb-band-text", "wb-band-text-2", "wb-band-text-3", "wb-band-error", "wb-band-warn" })
                AssertContrast(theme, text, surface, 4.5);
            foreach (var state in WbStates)
                AssertContrast(theme, state.Replace("wb-state", "wb-band-state", StringComparison.Ordinal), surface, 4.5);
        }
        foreach (var surface in new[] { "wb-band-control", "wb-band-control-hover" })
            foreach (var text in new[] { "wb-band-text", "wb-band-text-2" })
                AssertContrast(theme, text, surface, 4.5);
        AssertContrast(theme, "wb-band-on-accent", "wb-band-accent", 4.5);
        // Markierung im Ausschnitt eines Treffers im Band – Schrift auf --wb-band-match
        // (6,41:1 bzw. 4,95:1 nachgerechnet); gegen --wb-band ist sie nur Zierde (die Markierung trägt zusätzlich 600 und volle Textfarbe).
        AssertContrast(theme, "wb-band-text", "wb-band-match", 4.5);
        AssertContrast(theme, "wb-band-text-2", "wb-band-match", 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Rahmen_Fokus_Balken(string theme)
    {
        // WCAG 1.4.11: Fokusring, Rand von Feld, Schalter und Marke, Akzent als Markierung je mindestens 3:1 gegen die Flächen,
        // an denen sie stehen; im Band die Gegenstücke. Balken: jede Füllung gegen ihre Spur.
        foreach (var surface in new[] { "wb-bg", "wb-panel", "wb-card", "wb-raised", "wb-selected" })
        {
            AssertContrast(theme, "wb-focus", surface, 3.0);
            AssertContrast(theme, "wb-accent", surface, 3.0);
        }
        // 6.6: Strich der markierten Zeile (9,74 / 5,10) und Fokusring auf dem Codegrund der Vorschau.
        AssertContrast(theme, "wb-accent", "wb-code-bg", 3.0);
        AssertContrast(theme, "wb-focus", "wb-code-bg", 3.0);
        // Felder, Schalter und Marken stehen auf Grund, Panel, Karte und Ersatz (nie auf der Auswahl oder im Glas).
        foreach (var surface in new[] { "wb-bg", "wb-panel", "wb-card", "wb-raised" })
            AssertContrast(theme, "wb-field-border", surface, 3.0);
        AssertContrast(theme, "wb-field-border", "wb-field", 3.0);
        AssertContrast(theme, "wb-accent", "wb-seg-selected", 3.0);
        foreach (var surface in new[] { "wb-band", "wb-band-hover", "wb-band-selected" })
            foreach (var mark in new[] { "wb-band-focus", "wb-band-field-border", "wb-band-accent" })
                AssertContrast(theme, mark, surface, 3.0);
        AssertContrast(theme, "wb-band-accent", "wb-band-control-hover", 3.0);
        foreach (var fill in new[] { "wb-state-done", "wb-state-waiting", "wb-error", "wb-accent" })
            AssertContrast(theme, fill, "wb-track", 3.0);
        foreach (var fill in new[] { "wb-band-state-done", "wb-band-warn", "wb-band-error", "wb-band-accent" })
            AssertContrast(theme, fill, "wb-band-track", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Glas_im_schlimmsten_Fall(string theme)
    {
        // 4.10: Glas = --wb-glass zum Anteil --wb-glass-mix über dem, was dahinter liegt.
        // Schlimmster Fall: dahinter Weiß (dunkles Schema) bzw. Schwarz (helles Schema). Jede Textfarbe darf ins Glas (4,5:1),
        // die Zustandsfarben stehen dort nur als Symbol (Dialog „Voraussetzungen“: ok, 3:1).
        var tokens = Tokens(theme);
        var match = Regex.Match(tokens["wb-glass-mix"], @"^(\d+(?:\.\d+)?)%$");
        Assert.True(match.Success, $"{theme}: --wb-glass-mix ist kein Prozentwert: {tokens["wb-glass-mix"]}");
        var share = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0;
        Assert.Equal(theme == "dark" ? 0.86 : 0.90, share, 3);
        var glass = Mix(tokens["wb-glass"], theme == "dark" ? "#ffffff" : "#000000", share);
        foreach (var text in new[] { "wb-text", "wb-text-2", "wb-text-3", "wb-accent-text", "wb-link", "wb-error", "wb-warn", "wb-info" })
        {
            var ratio = Contrast(tokens[text], glass);
            Assert.True(ratio >= 4.5, $"{theme}: --{text} ({tokens[text]}) im Glas ({glass}) hat {ratio:0.00}:1, verlangt 4,5:1");
        }
        foreach (var symbol in WbStates.Append("wb-focus"))
        {
            var ratio = Contrast(tokens[symbol], glass);
            Assert.True(ratio >= 3.0, $"{theme}: --{symbol} ({tokens[symbol]}) im Glas ({glass}) hat {ratio:0.00}:1, verlangt 3:1");
        }
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Syntaxfarben_auf_Codegrund(string theme)
    {
        // 4.7: Die --tok-* bleiben (VS Code „Dark+“/„Light+“) und tragen auch auf --wb-code-bg („Letzte Nachrichten“).
        foreach (var token in SyntaxTokens)
            AssertContrast(theme, token, "wb-code-bg", 4.5);
        AssertContrast(theme, "wb-text", "wb-code-bg", 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Werkbank_Farben_der_Token_Arten_gegen_Karte_und_Flaeche(string theme)
    {
        // die vier Farben der gestapelten Balken und Farbfelder im Überblick sind
        // Grafik (WCAG 1.4.11): je mindestens 3:1 gegen --wb-card (Karte „Token nach Art“) und --wb-panel – acht Paare je Farbsatz.
        foreach (var token in new[] { "wb-tokens-new", "wb-tokens-write", "wb-tokens-read", "wb-tokens-out" })
            foreach (var surface in new[] { "wb-card", "wb-panel" })
                AssertContrast(theme, token, surface, 3.0);
    }

    /// <summary>Werte der Werkbank ohne Hexform: Schatten, Glasanteil, Glaskante, Abdunklung.</summary>
    private static bool WbWithoutHex(string name) =>
        name is "wb-glass-mix" or "wb-glass-edge" or "wb-scrim" or "wb-shadow-color" || name.StartsWith("wb-shadow-", StringComparison.Ordinal);

    [Fact]
    public void Werkbank_Farben_vollstaendig()
    {
        var dark = Tokens("dark").Where(p => p.Key.StartsWith("wb-", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value);
        var light = Tokens("light").Where(p => p.Key.StartsWith("wb-", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value);
        Assert.NotEmpty(dark);
        Assert.Equal(dark.Keys.Order(StringComparer.Ordinal), light.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, values) in new[] { ("dark", dark), ("light", light) })
        {
            foreach (var (key, value) in values)
            {
                if (WbWithoutHex(key))
                    continue;
                Assert.True(Regex.IsMatch(value, "^#[0-9a-f]{6}$"), $"{name}: --{key} ist nicht #rrggbb: {value}");
            }
        }
        var band = dark.Keys.Where(k => k.StartsWith("wb-band", StringComparison.Ordinal)).ToList();
        Assert.Contains("wb-band", band);
        Assert.Contains("wb-band-state-running", band);
        foreach (var key in band)
            Assert.True(dark[key] == light[key], $"--{key} im Band ist dunkel {dark[key]}, hell {light[key]} – das Band ist in beiden gleich.");
        foreach (var key in new[] { "wb-shadow-2", "wb-shadow-3", "wb-glass-edge", "wb-scrim", "wb-shadow-color", "wb-glass-mix" })
            Assert.True(dark.ContainsKey(key), $"--{key} fehlt");
        foreach (var state in WbStates)
            Assert.True(dark.ContainsKey(state), $"--{state} fehlt");
        // die Farben des Bereichs „Dateien“ in beiden Farbsätzen.
        foreach (var key in new[] { "wb-match", "wb-gutter", "wb-diff-add", "wb-diff-del", "wb-diff-add-bg", "wb-diff-del-bg", "wb-diff-hunk", "wb-diff-hunk-bg" })
            Assert.True(dark.ContainsKey(key) && light.ContainsKey(key), $"--{key} fehlt");
    }

    private static readonly Dictionary<string, string> WbCentralAddition = new(StringComparer.Ordinal)
    {
        ["md-link"] = "wb-link", ["md-code-bg"] = "wb-code-bg",
        ["term-background"] = "wb-code-bg", ["term-foreground"] = "wb-text", ["search-match-background"] = "wb-match",
        ["search-active-background"] = "wb-accent", ["search-active-foreground"] = "wb-on-accent",
    };

    [Fact]
    public void Werkbank_Zusatz_der_Zentrale()
    {
        var css = Regex.Replace(File.ReadAllText(TokensPath), @"/\*.*?\*/", "", RegexOptions.Singleline);
        Assert.DoesNotMatch(@":root\[data-surface\]\[data-theme\]", css);
        var additions = Regex.Matches(css, """:root\[data-surface="central"\]\[data-theme\]\s*\{([^}]*)\}""");
        Assert.Single(additions);
        var addition = additions[0];
        foreach (Match block in ThemeBlock().Matches(css))
            Assert.True(block.Index < addition.Index, "Der Zusatz der Zentrale steht nach beiden Themenblöcken.");
        var entries = Variable().Matches(addition.Groups[1].Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim(), StringComparer.Ordinal);
        Assert.Equal(WbCentralAddition.Keys.Order(StringComparer.Ordinal), entries.Keys.Order(StringComparer.Ordinal));
        var basis = Regex.Match(css, @"(?<![\]\w-]):root\s*\{([^}]*)\}");
        Assert.True(basis.Success, "Block :root ohne Thema fehlt");
        var basic = Variable().Matches(basis.Groups[1].Value).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var (dark, light) = (Tokens("dark"), Tokens("light"));
        foreach (var (name, target) in WbCentralAddition)
        {
            Assert.Equal($"var(--{target})", entries[name]);
            Assert.True(basic.Contains(target) || (dark.ContainsKey(target) && light.ContainsKey(target)),
                $"Ziel --{target} von --{name} fehlt in den Themenblöcken bzw. im Block :root");
        }
        foreach (var size in new[] { "wb-font-text", "wb-font-mono", "wb-font-head", "wb-font-icon", "wb-fs-body", "wb-fs-reading",
                                     "wb-radius-control", "wb-radius-card", "wb-control-height", "wb-band-width", "wb-blur" })
            Assert.Contains(size, basic);
        // Im Dokument des Markdown-Rahmens der Zentrale (data-surface am <html>, body.md)
        // liegt der Grund auf der Fläche; genau dieser eine Name, nach dem Zusatz, nur var(--wb-…).
        var frames = Regex.Matches(css, """:root\[data-surface="central"\]\[data-theme\]:has\(> body\.md\)\s*\{([^}]*)\}""");
        Assert.Single(frames);
        Assert.True(frames[0].Index > addition.Index, "Der Block des Rahmens steht nach dem Zusatz der Zentrale.");
        var frameEntries = Variable().Matches(frames[0].Groups[1].Value).Select(m => (m.Groups[1].Value, m.Groups[2].Value.Trim())).ToList();
        Assert.Equal(new[] { ("term-background", "var(--wb-panel)") }, frameEntries);
    }

    /// <summary>Mischung von zwei #rrggbb wie color-mix(in srgb, a share, transparent) über b.</summary>
    private static string Mix(string a, string b, double share)
    {
        static int Channel(string hex, int index) => int.Parse(hex.AsSpan(1 + index * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var parts = Enumerable.Range(0, 3).Select(i => (int)Math.Round(Channel(a, i) * share + Channel(b, i) * (1 - share)));
        return "#" + string.Concat(parts.Select(p => p.ToString("x2", CultureInfo.InvariantCulture)));
    }
}
