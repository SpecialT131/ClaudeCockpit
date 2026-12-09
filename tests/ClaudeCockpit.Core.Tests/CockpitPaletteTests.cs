// CockpitPaletteTests.cs – Host-Farben des Sitzungs-Cockpits (CockpitPalette) und Hosttexte ohne Zeichen
// Stand: 2026-12-03
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CockpitPaletteTests
{
    private static string TokensPath => Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App", "wwwroot", "css", "tokens.css");

    [Fact]
    public void Werte_wie_tokens_css()
    {
        Assert.Equal(new Dictionary<string, string>
        {
            ["--wb-bg"] = "#0a1013", ["--wb-text"] = "#eaf3f4", ["--wb-badge"] = "#f4c34f", ["--wb-on-badge"] = "#241a00", ["--wb-badge-line"] = "#f4c34f",
        }, CockpitPalette.Dark.Tokens());
        Assert.Equal(new Dictionary<string, string>
        {
            ["--wb-bg"] = "#d3dfe2", ["--wb-text"] = "#0f262c", ["--wb-badge"] = "#f4c34f", ["--wb-on-badge"] = "#2a1d00", ["--wb-badge-line"] = "#b08300",
        }, CockpitPalette.Light.Tokens());
        Assert.Same(CockpitPalette.Dark, CockpitPalette.For(dark: true));
        Assert.Same(CockpitPalette.Light, CockpitPalette.For(dark: false));
    }

    [Fact]
    public void Gleich_wie_tokens_css()
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            var css = Tokens(theme);
            foreach (var (token, value) in CockpitPalette.For(theme == "dark").Tokens())
            {
                Assert.True(css.TryGetValue(token[2..], out var inCss), $"{theme}: {token} fehlt in tokens.css.");
                Assert.True(string.Equals(value, inCss, StringComparison.OrdinalIgnoreCase),
                    $"{theme}: {token} ist in tokens.css {inCss}, in CockpitPalette {value}.");
            }
        }
    }

    [Fact]
    public void Fensterfarbe_der_Nebenfenster_ist_Werkbank()
    {
        Assert.Equal("#0a1013", CockpitPalette.For(dark: true).Bg);
        Assert.Equal("#d3dfe2", CockpitPalette.For(dark: false).Bg);
        Assert.Equal("#eaf3f4", CockpitPalette.For(dark: true).Text);
        Assert.Equal("#0f262c", CockpitPalette.For(dark: false).Text);
    }

    [Fact]
    public void Zahl_auf_dem_Abzeichen_lesbar()
    {
        foreach (var p in new[] { CockpitPalette.Dark, CockpitPalette.Light })
        {
            Assert.True(Contrast(p.OnBadge, p.Badge) >= 4.5, $"Zahl auf Abzeichen {Contrast(p.OnBadge, p.Badge):0.00}");
            foreach (var value in p.Tokens().Values)
                Assert.Matches("^#[0-9a-f]{6}$", value);
        }
    }

    [Fact]
    public void Hosttexte_ohne_Zeichen()
    {
        Assert.Equal("Claude plant „Prüfe“ alle 5 min (nur in dieser Sitzung)", HostTexts.KeepCronBanner("Prüfe", "alle 5 min"));
        Assert.Equal(@"Archiv eingerichtet: Gespräche werden in C:\a gesichert und sind in der Zentrale durchsuchbar – ändern über „Archiv“ › „Ablageorte …“.",
            ArchiveSchedule.SetUpText(@"C:\a"));
        Assert.Equal("Zu wenig Platz für das Archiv auf C: 0 GB frei, etwa 10 GB nötig – anderen Ordner wählen",
            ArchiveSchedule.RoomText(new ArchiveRoom("C:", 0, 0)));
    }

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
