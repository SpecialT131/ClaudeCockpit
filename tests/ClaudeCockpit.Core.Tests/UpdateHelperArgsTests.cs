// UpdateHelperArgsTests.cs – Tests für UpdateHelperArgs (Befehlszeile des Hilfsprogramms cockpit-update.exe)
// Zweck: Parse und ToArguments laufen rundum; Fehler als Tabelle.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateHelperArgsTests
{
    private const string App = @"C:\Users\x\AppData\Local\Programs\Claude Cockpit\ClaudeCockpit.exe";
    private const string Setup = @"C:\Users\x\AppData\Local\ClaudeCockpit\updates\ClaudeCockpit-Setup-1.6.1.exe";

    [Fact]
    public void Gueltig_rundum()
    {
        var key = new byte[] { 1, 2, 3, 250 };
        var args = new UpdateHelperArgs(Setup, new UpdateVersion(1, 6, 1), App, @"C:\t\data", key, @"C:\t\cockpits");
        var parsed = UpdateHelperArgs.Parse(args.ToArguments(), out var error);
        Assert.Null(error);
        Assert.NotNull(parsed);
        Assert.Equal(args.Setup, parsed.Setup);
        Assert.Equal(args.Version, parsed.Version);
        Assert.Equal(args.App, parsed.App);
        Assert.Equal(args.Data, parsed.Data);
        Assert.Equal(key, parsed.Key);
        Assert.Equal(args.CockpitsDir, parsed.CockpitsDir);

        var plain = new UpdateHelperArgs(Setup, new UpdateVersion(1, 6, 1), App, null, null, null);
        Assert.Equal(["--setup", Setup, "--version", "1.6.1", "--app", App], plain.ToArguments());
        var back = UpdateHelperArgs.Parse(plain.ToArguments(), out _);
        Assert.NotNull(back);
        Assert.Null(back.Data);
        Assert.Null(back.Key);
        Assert.Null(back.CockpitsDir);
    }

    [Fact]
    public void Schluessel_nur_mit_data()
    {
        var withKey = new[] { "--setup", Setup, "--version", "1.6.1", "--app", App, "--key", Convert.ToBase64String([1, 2, 3]) };
        Assert.Null(UpdateHelperArgs.Parse(withKey, out var error));
        Assert.False(string.IsNullOrEmpty(error));
        var both = new[] { "--setup", Setup, "--version", "1.6.1", "--app", App, "--data", @"C:\t", "--key", Convert.ToBase64String([1, 2, 3]) };
        Assert.NotNull(UpdateHelperArgs.Parse(both, out _));
        // ToArguments schreibt --key nur mit --data
        var odd = new UpdateHelperArgs(Setup, new UpdateVersion(1, 6, 1), App, null, [1, 2], null);
        Assert.DoesNotContain("--key", odd.ToArguments());
    }

    [Theory]
    [InlineData("setup relativ", "--setup", @"updates\x.exe", "--version", "1.6.1", "--app", App)]
    [InlineData("falsche exe", "--setup", Setup, "--version", "1.6.1", "--app", @"C:\x\Other.exe")]
    [InlineData("app relativ", "--setup", Setup, "--version", "1.6.1", "--app", @"ClaudeCockpit.exe")]
    [InlineData("Version 1.6", "--setup", Setup, "--version", "1.6", "--app", App)]
    [InlineData("unbekannte Option", "--setup", Setup, "--version", "1.6.1", "--app", App, "--foo", "x")]
    [InlineData("fehlende Option", "--setup", Setup, "--version", "1.6.1")]
    [InlineData("Wert fehlt", "--setup", Setup, "--version", "1.6.1", "--app")]
    [InlineData("doppelt", "--setup", Setup, "--setup", Setup, "--version", "1.6.1", "--app", App)]
    [InlineData("data relativ", "--setup", Setup, "--version", "1.6.1", "--app", App, "--data", "rel")]
    [InlineData("kein Base64", "--setup", Setup, "--version", "1.6.1", "--app", App, "--data", @"C:\t", "--key", "***")]
    public void Fehler_Tabelle(string _, params string[] args)
    {
        Assert.Null(UpdateHelperArgs.Parse(args, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}
