// StarterCommandLineTests.cs – Rest der Befehlszeile des Starters cockpit.exe: das Programm-
//                              Argument (argv[0]) wird nach den Windows-Regeln übersprungen, der Rest bleibt Zeichen für
//                              Zeichen. Die Quelldatei StarterCommandLine.cs ist in dieses Projekt verlinkt.
// Stand: 2026-11-09
using ClaudeCockpit.Starter;

namespace ClaudeCockpit.Core.Tests;

public sealed class StarterCommandLineTests
{
    [Fact]
    public void Rest_ohne_Anfuehrungszeichen() =>
        Assert.Equal("-p \"a & 100%\"", StarterCommandLine.Rest("cockpit -p \"a & 100%\""));

    [Fact]
    public void Rest_mit_Anfuehrungszeichen_und_Leerzeichen() =>
        Assert.Equal("--continue", StarterCommandLine.Rest("\"C:\\a b\\cockpit.exe\" --continue"));

    [Theory]
    [InlineData("cockpit")]
    [InlineData("\"C:\\x\\cockpit.exe\"")]
    [InlineData("cockpit   ")]
    [InlineData("")]
    public void Rest_leer(string commandLine) =>
        Assert.Equal("", StarterCommandLine.Rest(commandLine));

    [Fact]
    public void Rest_behaelt_Tabs_und_Sonderzeichen_im_Rest() =>
        Assert.Equal("-p \"^ %PATH% \\\"x\\\"\"", StarterCommandLine.Rest("cockpit\t-p \"^ %PATH% \\\"x\\\"\""));

    [Fact]
    public void Rest_ueberspringt_mehrere_Leerzeichen() =>
        Assert.Equal("a  b ", StarterCommandLine.Rest("cockpit  \t a  b "));
}
