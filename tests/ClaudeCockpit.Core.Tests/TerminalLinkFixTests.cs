// TerminalLinkFixTests.cs
// Zweck: ExplorerArgument, Laufwerksregel von TerminalLinkProbe mit austauschbaren Zugriffen, file:-Datenströme,
//        TerminalLinkDecision (Ziel je Nachricht, Art und Konfiguration).
// Stand: 2026-11-25
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class TerminalLinkFixTests
{
    [Theory]
    [InlineData(@"C:\w\a,b", @"""C:\w\a,b""")]
    [InlineData(@"F:\a b\docs\", @"""F:\a b\docs""")]
    [InlineData(@"C:\", @"""C:\""")]
    public void Explorer_Argument_quotet_und_kuerzt(string folder, string expected) => Assert.Equal(expected, ExplorerArgument.For(folder));

    [Theory]
    [InlineData(@"C:\w\a""b")]
    [InlineData("")]
    [InlineData(null)]
    public void Explorer_Argument_lehnt_ab(string? folder) => Assert.Null(ExplorerArgument.For(folder));

    private static string? Probe(string path, DriveType type, bool ready, out List<string> calls)
    {
        var log = new List<string>();
        var result = TerminalLinkProbe.Kind(path, c => { log.Add("type"); return type; }, c => { log.Add("ready"); return ready; },
            p => { log.Add("dir"); return false; }, p => { log.Add("file"); return true; });
        calls = log;
        return result;
    }

    [Fact]
    public void Probe_Netz_wird_nicht_angefasst()
    {
        Assert.Null(Probe(@"Z:\a.md", DriveType.Network, true, out var calls));
        Assert.DoesNotContain("dir", calls); Assert.DoesNotContain("file", calls); Assert.DoesNotContain("ready", calls);
    }

    [Fact]
    public void Probe_lokal_nicht_bereit_wird_nicht_angefasst()
    {
        Assert.Null(Probe(@"D:\a.md", DriveType.Removable, false, out var calls));
        Assert.DoesNotContain("dir", calls); Assert.DoesNotContain("file", calls);
    }

    [Fact]
    public void Probe_CDRom_ohne_IsReady()
    {
        Assert.Null(Probe(@"E:\a.md", DriveType.CDRom, true, out var calls));
        Assert.Equal(new[] { "type" }, calls);
    }

    [Fact]
    public void Probe_UNC_ohne_jeden_Aufruf()
    {
        // echte UNC-Pfade (zwei Rückstriche, auch die Langform \?\) und der Pfad mit nur einem Rückstrich ohne Laufwerk.
        foreach (var path in new[] { @"\server\share\a.md", @"\?\C:\a.md", @"\server\share\a.md" })
        {
            Assert.Null(Probe(path, DriveType.Fixed, true, out var calls));
            Assert.Empty(calls);
        }
    }

    [Fact]
    public void Probe_bereites_lokales_Laufwerk_fragt_Datei()
    {
        Assert.Equal("markdown", Probe(@"C:\a.md", DriveType.Fixed, true, out var calls));
        Assert.Equal(new[] { "type", "ready", "dir", "file" }, calls);
    }

    [Theory]
    [InlineData("file:///C:/w/a:x.md")]
    [InlineData("file:///C:/w/d::$INDEX_ALLOCATION")]
    public void Resolver_file_mit_Datenstrom_ist_null(string uri) => Assert.Null(TerminalLinkResolver.Resolve(uri, @"C:\w"));

    [Fact]
    public void Entscheidung_Markdown_zulaessig_Vorschau_sonst_Datei_nach_Aktion()
    {
        var r = TerminalLinkResolver.Resolve("file:///C:/w/a.md", @"C:\w");
        Assert.Equal(TerminalLinkTarget.Preview, TerminalLinkDecision.ForFile("markdown", r!.Path, true, "editor"));
        Assert.Equal(TerminalLinkTarget.Editor, TerminalLinkDecision.ForFile("markdown", r.Path, false, "editor"));
        Assert.Equal(TerminalLinkTarget.Reveal, TerminalLinkDecision.ForFile("markdown", r.Path, false, "explorer"));
        Assert.Equal("file", TerminalLinkDecision.CheckedKind("markdown", false));
        Assert.Equal("markdown", TerminalLinkDecision.CheckedKind("markdown", true));
    }

    [Fact]
    public void Entscheidung_Ordner_Datei_und_nicht_vorhanden()
    {
        Assert.Equal(TerminalLinkTarget.Folder, TerminalLinkDecision.ForFile("folder", @"C:\w\d", true, "explorer"));
        Assert.Equal(TerminalLinkTarget.Editor, TerminalLinkDecision.ForFile("file", @"C:\w\b.cs", true, "editor"));
        Assert.Equal(TerminalLinkTarget.None, TerminalLinkDecision.ForFile(null, @"C:\w\b.cs", true, "editor"));
    }

    [Fact]
    public void Entscheidung_Web_Artefakt_und_gesperrt()
    {
        Assert.Equal(TerminalLinkTarget.Browser, TerminalLinkDecision.ForWeb("https://example.com/x", true));
        Assert.Equal(TerminalLinkTarget.ArtifactView, TerminalLinkDecision.ForWeb("https://claude.ai/artifact/abc", true));
        Assert.Equal(TerminalLinkTarget.Browser, TerminalLinkDecision.ForWeb("https://claude.ai/artifact/abc", false));
        Assert.Equal(TerminalLinkTarget.None, TerminalLinkDecision.ForWeb("javascript:alert(1)", true));
        Assert.True(TerminalLinkDecision.IsFileUri(" FILE:///C:/a"));
        Assert.False(TerminalLinkDecision.IsFileUri("https://a"));
    }
}
