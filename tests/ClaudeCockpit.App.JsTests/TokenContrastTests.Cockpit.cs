// TokenContrastTests.Cockpit.cs – Maße und Kontrastpaare des Cockpits für die Werkbank aus css/tokens.css
// Stand: 2026-12-01
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class TokenContrastTests
{
    /// <summary>Flächen der Werkbank, auf denen Teammate-Farben und Links im Cockpit stehen können.</summary>
    private static readonly string[] CockpitSurfaces = ["wb-card", "wb-panel", "wb-raised", "wb-panel-hover", "wb-selected"];

    [Fact]
    public void Cockpit_Masse_neu_und_unveraendert()
    {
        var css = Regex.Replace(File.ReadAllText(TokensPath), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var basis = Regex.Match(css, @"(?<![\]\w-]):root\s*\{([^}]*)\}");
        Assert.True(basis.Success, "Block :root ohne Thema fehlt");
        var values = Variable().Matches(basis.Groups[1].Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim(), StringComparer.Ordinal);
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // neu
            ["wb-control-height-bar"] = "24px", ["wb-winhead-height"] = "48px", ["wb-radius-tile"] = "8px", ["wb-card-gap"] = "8px",
            // unverändert (Global Constraints des Plans)
            ["status-bar-height"] = "28px", ["view-tabs-height"] = "32px", ["sidebar-head-height"] = "40px",
            ["artifact-window-head-height"] = "40px", ["sidebar-handle-width"] = "8px", ["tile-line-height"] = "18px",
            ["tile-chrome"] = "16px", ["tile-gap"] = "4px", ["search-bar-height"] = "34px", ["preview-head-height"] = "32px",
        };
        foreach (var (name, value) in expected)
        {
            Assert.True(values.TryGetValue(name, out var actual), $"--{name} fehlt im Block :root");
            Assert.Equal(value, actual);
        }
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Cockpit_Teammates_auf_Flaechen_der_Werkbank(string theme)
    {
        var teammates = Tokens(theme).Keys.Where(k => k.StartsWith("teammate-", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(teammates);
        foreach (var teammate in teammates)
            foreach (var surface in CockpitSurfaces)
                AssertContrast(theme, teammate, surface, 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Cockpit_Markdown_Link_beider_Schemata(string theme)
    {
        foreach (var scheme in new[] { "werkbank", "windows" })
            foreach (var surface in new[] { "wb-card", "wb-panel", "wb-raised", "wb-panel-hover" })
                AssertSchemeContrast(theme, scheme, "md-link", surface, 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Cockpit_Text_auf_Codegrund_der_Vorschau(string theme)
    {
        foreach (var scheme in new[] { "werkbank", "windows" })
            AssertSchemeContrast(theme, scheme, "wb-text", "md-code-bg", 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Cockpit_auf_dem_Terminalgrund(string theme)
    {
        AssertSchemeContrast(theme, "werkbank", "wb-accent", "term-background", 3.0);
        AssertSchemeContrast(theme, "werkbank", "wb-field-border", "term-background", 3.0);
        AssertSchemeContrast(theme, "werkbank", "wb-text-3", "term-background", 4.5);
        if (theme == "dark")
            AssertSchemeContrast(theme, "windows", "wb-text-3", "term-background", 4.5);
    }

    [Fact]
    public void Cockpit_Zustandsfarben_auf_dem_Terminalgrund_dunkel()
    {
        foreach (var color in new[] { "wb-state-running", "wb-state-waiting", "wb-state-idle", "wb-state-done", "wb-state-ended", "wb-error" })
            AssertSchemeContrast("dark", "werkbank", color, "term-background", 4.5);
    }
}
