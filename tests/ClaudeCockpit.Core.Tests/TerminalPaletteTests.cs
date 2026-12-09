// TerminalPaletteTests.cs – Hintergrund des Hosts vor dem Handschlag je Farbschema des Terminals (TerminalPalette)
// Zweck: die zwei dunklen Werte des Schemas „werkbank“ stehen in Core und in tokens.css; der Test
//        hält sie gleich (eine Änderung in tokens.css braucht dieselbe in TerminalPalette) und prüft die Auswahl je Schema.
// Stand: 2026-11-25
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class TerminalPaletteTests
{
    [Fact]
    public void Dunkle_Werte_der_Werkbank_gleich_wie_in_tokens_css()
    {
        var css = File.ReadAllText(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App", "wwwroot", "css", "tokens.css"));
        var block = Regex.Match(css, """:root\[data-theme="dark"\]\[data-term-scheme="werkbank"\]\s*\{([^}]*)\}""");
        Assert.True(block.Success, "Block der Werkbank (dunkel) fehlt in tokens.css.");
        string Value(string name) => Regex.Match(block.Groups[1].Value, $@"--{name}:\s*(#[0-9a-fA-F]{{6}})\s*;").Groups[1].Value.ToLowerInvariant();
        Assert.Equal(TerminalPalette.WerkbankDarkBackground, Value("term-background"));
        Assert.Equal(TerminalPalette.WerkbankDarkForeground, Value("term-foreground"));
    }

    [Theory]
    [InlineData("werkbank", true)]
    [InlineData("windows", false)]
    [InlineData("xyz", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Eigener_Ton_nur_für_werkbank(string? scheme, bool own) => Assert.Equal(own, TerminalPalette.HasOwnDarkBackdrop(scheme));
}
