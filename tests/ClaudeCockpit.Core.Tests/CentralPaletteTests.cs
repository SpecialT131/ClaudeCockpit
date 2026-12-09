// CentralPaletteTests.cs – Farben der Zentrale, die der Host selbst setzt (CentralPalette): Fensterhintergrund vor dem
//                          Handschlag und Ersatzanzeige ohne WebView2
// Stand: 2026-11-20
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralPaletteTests
{
    private static readonly bool TokensCarryWorkbench = true;

    private static string TokensPath => Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App", "wwwroot", "css", "tokens.css");

    [Fact]
    public void Werte_nach_Gestaltung_4_7()
    {
        // Abgeschrieben aus der Tabelle 4.7 des Gestaltungsentwurfs.
        Assert.Equal(new Dictionary<string, string>
        {
            ["--wb-bg"] = "#0a1013", ["--wb-panel"] = "#15212a", ["--wb-panel-line"] = "#22343d", ["--wb-text"] = "#eaf3f4",
            ["--wb-text-2"] = "#c0d3d7", ["--wb-accent"] = "#3fd2c7", ["--wb-accent-hover"] = "#6addd5",
            ["--wb-on-accent"] = "#04201e", ["--wb-focus"] = "#ffffff",
        }, CentralPalette.Dark.Tokens());
        Assert.Equal(new Dictionary<string, string>
        {
            ["--wb-bg"] = "#d3dfe2", ["--wb-panel"] = "#ffffff", ["--wb-panel-line"] = "#bfd0d5", ["--wb-text"] = "#0f262c",
            ["--wb-text-2"] = "#2f4c55", ["--wb-accent"] = "#00747a", ["--wb-accent-hover"] = "#005f64",
            ["--wb-on-accent"] = "#ffffff", ["--wb-focus"] = "#0f262c",
        }, CentralPalette.Light.Tokens());
        Assert.Same(CentralPalette.Dark, CentralPalette.For(dark: true));
        Assert.Same(CentralPalette.Light, CentralPalette.For(dark: false));
        // Fensterhintergrund vor dem Handschlag = --wb-bg (6.15), nicht #0c0c0c bzw. Weiß wie das Hauptfenster.
        Assert.Equal("#0a1013", CentralPalette.Dark.Bg);
        Assert.Equal("#d3dfe2", CentralPalette.Light.Bg);
    }

    [Fact]
    public void Gleich_wie_tokens_css()
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            var css = Tokens(theme);
            var palette = CentralPalette.For(theme == "dark").Tokens();
            if (!TokensCarryWorkbench)
            {
                // Stolperdraht für Tasks 11/12: Trägt tokens.css die Werkbank, gehört der Vergleich eingeschaltet.
                Assert.False(css.ContainsKey("wb-bg"),
                    "tokens.css trägt jetzt --wb-bg: TokensCarryWorkbench in CentralPaletteTests auf true setzen (Tasks 11/12).");
                continue;
            }
            foreach (var (token, value) in palette)
            {
                Assert.True(css.TryGetValue(token[2..], out var inCss), $"{theme}: {token} fehlt in tokens.css.");
                Assert.True(string.Equals(value, inCss, StringComparison.OrdinalIgnoreCase),
                    $"{theme}: {token} ist in tokens.css {inCss}, in CentralPalette {value}.");
            }
        }
    }

    [Fact]
    public void Ersatzanzeige_lesbar()
    {
        foreach (var p in new[] { CentralPalette.Dark, CentralPalette.Light })
        {
            // Text auf Karte und Grund ≥ 4,5:1; Schrift des Knopfs auf Akzent und überfahren ≥ 4,5:1; Knopf, Fokusring und
            // Rand des Panels gegen die Karte ≥ 3:1 (Rand nur Zierde wie 4.7: Karte gegen Grund ist die Fläche).
            Assert.True(Contrast(p.Text, p.Panel) >= 4.5, $"Text auf Panel {Contrast(p.Text, p.Panel):0.00}");
            Assert.True(Contrast(p.Text2, p.Panel) >= 4.5, $"Text 2 auf Panel {Contrast(p.Text2, p.Panel):0.00}");
            Assert.True(Contrast(p.Text, p.Bg) >= 4.5, $"Text auf Grund {Contrast(p.Text, p.Bg):0.00}");
            Assert.True(Contrast(p.OnAccent, p.Accent) >= 4.5, $"Schrift auf Akzent {Contrast(p.OnAccent, p.Accent):0.00}");
            Assert.True(Contrast(p.OnAccent, p.AccentHover) >= 4.5, $"Schrift auf Akzent überfahren {Contrast(p.OnAccent, p.AccentHover):0.00}");
            Assert.True(Contrast(p.Accent, p.Panel) >= 3, $"Knopf auf Panel {Contrast(p.Accent, p.Panel):0.00}");
            Assert.True(Contrast(p.Focus, p.Panel) >= 3, $"Fokusring auf Panel {Contrast(p.Focus, p.Panel):0.00}");
            foreach (var value in p.Tokens().Values)
                Assert.Matches("^#[0-9a-f]{6}$", value);   // klein geschrieben, ohne Alpha (der Host liest sie mit Rgb)
        }
    }

    [Fact]
    public void Rgb_liest_nur_die_Form_der_Palette()
    {
        Assert.Equal(((byte)0x0a, (byte)0x10, (byte)0x13), CentralPalette.Rgb("#0a1013"));
        Assert.Equal(((byte)0xff, (byte)0xff, (byte)0xff), CentralPalette.Rgb("#FFFFFF"));
        foreach (var bad in new[] { "", "0a1013", "#0a101", "#0a10133", "#0g1013", "#0a1013 " })
            Assert.Throws<FormatException>(() => CentralPalette.Rgb(bad));
        Assert.Throws<ArgumentNullException>(() => CentralPalette.Rgb(null!));
    }

    /// <summary>Variablen eines Farbschemas (Block :root[data-theme="…"]) aus tokens.css, ohne „--“ (wie TokenContrastTests).</summary>
    private static Dictionary<string, string> Tokens(string theme)
    {
        var css = File.ReadAllText(TokensPath);
        var block = ThemeBlock().Matches(css).Single(m => m.Groups[1].Value == theme).Groups[2].Value;
        return Variable().Matches(block).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim(), StringComparer.Ordinal);
    }

    private static double Luminance(string hex)
    {
        var (r, g, b) = CentralPalette.Rgb(hex);
        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    private static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [GeneratedRegex("""\:root\[data-theme="(dark|light)"\]\s*\{([^}]*)\}""")]
    private static partial Regex ThemeBlock();

    [GeneratedRegex("""--([\w-]+)\s*:\s*([^;]+);""")]
    private static partial Regex Variable();
}
