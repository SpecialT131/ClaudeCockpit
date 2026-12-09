// TerminalLinkCheckTests.cs – Auflösen, Prüfen und Zwischenspeichern von Terminal-Links
// Zweck: TerminalLinkResolver (file:-Adresse oder Pfadtext), TerminalLinkProbe (Art auf der Platte, nie Netz- oder
//        nicht bereite Laufwerke), TerminalLinkCache (3 s für Treffer und Fehlschläge, begrenzt).
// Stand: 2026-11-25
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class TerminalLinkCheckTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "tl-" + Guid.NewGuid().ToString("N")[..8]);

    public TerminalLinkCheckTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        File.WriteAllText(Path.Combine(_dir, "a.md"), "x");
        File.WriteAllText(Path.Combine(_dir, "b.CS"), "x");
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Resolver_Pfadtext_relativ_und_mit_Zeile()
    {
        var r = TerminalLinkResolver.Resolve(@"sub\x.cs:12:5", _dir);
        Assert.NotNull(r);
        Assert.Equal(Path.Combine(_dir, "sub", "x.cs"), r!.Path);
        Assert.Equal(12, r.Line);
        Assert.Equal(5, r.Column);
    }

    [Fact]
    public void Resolver_file_Adresse()
    {
        var r = TerminalLinkResolver.Resolve("file:///C:/Temp/a%20b.md", _dir);
        Assert.NotNull(r);
        Assert.Equal(@"C:\Temp\a b.md", r!.Path);
        Assert.Null(r.Line);
    }

    [Theory]
    [InlineData("https://claude.ai/artifact/x")]
    [InlineData("file://server/share/a.md")]
    [InlineData(@"\\server\share\a.md")]
    [InlineData("")]
    [InlineData("C:")]
    public void Resolver_lehnt_ab(string text) => Assert.Null(TerminalLinkResolver.Resolve(text, _dir));

    [Fact]
    public void Resolver_relativ_ohne_Arbeitsordner_ist_null() => Assert.Null(TerminalLinkResolver.Resolve("a.md", null));

    [Fact]
    public void Probe_Arten()
    {
        Assert.Equal("markdown", TerminalLinkProbe.Kind(Path.Combine(_dir, "a.md")));
        Assert.Equal("file", TerminalLinkProbe.Kind(Path.Combine(_dir, "b.CS")));
        Assert.Equal("folder", TerminalLinkProbe.Kind(Path.Combine(_dir, "sub")));
        Assert.Null(TerminalLinkProbe.Kind(Path.Combine(_dir, "fehlt.md")));
    }

    [Fact]
    public void Probe_Laufwerk_das_es_nicht_gibt_ist_null()
    {
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        var free = "ZYXWVUTSRQPONMLKJIHGFEDCBA".First(c => !used.Contains(c));
        Assert.Null(TerminalLinkProbe.Kind(free + @":\a.md"));
    }

    [Fact]
    public void Probe_Netzlaufwerk_und_nicht_bereit_werden_nicht_angefasst()
    {
        Assert.False(TerminalLinkProbe.DriveAllowed(DriveType.Network, true));
        Assert.False(TerminalLinkProbe.DriveAllowed(DriveType.Fixed, false));
        Assert.False(TerminalLinkProbe.DriveAllowed(DriveType.NoRootDirectory, true));
        Assert.True(TerminalLinkProbe.DriveAllowed(DriveType.Fixed, true));
        Assert.True(TerminalLinkProbe.DriveAllowed(DriveType.Removable, true));
    }

    [Fact]
    public void Cache_haelt_Treffer_und_Fehlschlaege_3_Sekunden()
    {
        long now = 1000;
        var cache = new TerminalLinkCache(() => now);
        Assert.False(cache.TryGet(@"C:\a", out _));
        cache.Set(@"C:\a", "file");
        cache.Set(@"C:\b", null);
        now += 2999;
        Assert.True(cache.TryGet(@"C:\a", out var a)); Assert.Equal("file", a);
        Assert.True(cache.TryGet(@"c:\B", out var b)); Assert.Null(b);   // ohne Groß-/Kleinschreibung
        now += 2;
        Assert.False(cache.TryGet(@"C:\a", out _));
        Assert.False(cache.TryGet(@"C:\b", out _));
    }

    [Fact]
    public void Cache_ist_begrenzt()
    {
        long now = 0;
        var cache = new TerminalLinkCache(() => now, maxEntries: 10);
        for (var i = 0; i < 100; i++) cache.Set(@"C:\f" + i, "file");
        Assert.True(cache.Count <= 10);
        Assert.True(cache.TryGet(@"C:\f99", out _));
    }
}
