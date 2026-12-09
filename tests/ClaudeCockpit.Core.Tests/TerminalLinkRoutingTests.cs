// TerminalLinkRoutingTests.cs – Weiterleitung von Terminal-Links nach Ziel
// Zweck: TerminalLinkRouting.Route, IsMarkdown, CheckKind.
// Stand: 2026-11-25
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class TerminalLinkRoutingTests
{
    private static TerminalLinkTarget R(LinkKind k, bool art = false, bool inApp = false, bool? dir = null, string? ext = null, string act = "editor") =>
        TerminalLinkRouting.Route(new TerminalLinkInput(k, art, inApp, dir, ext, act));

    [Fact] public void Artefakt_in_der_Anzeige() => Assert.Equal(TerminalLinkTarget.ArtifactView, R(LinkKind.Browser, true, true));
    [Fact] public void Artefakt_ohne_Anzeige_Browser() => Assert.Equal(TerminalLinkTarget.Browser, R(LinkKind.Browser, true, false));
    [Fact] public void Browser_Link() => Assert.Equal(TerminalLinkTarget.Browser, R(LinkKind.Browser, false, true));
    [Fact] public void Gesperrt_ist_None() => Assert.Equal(TerminalLinkTarget.None, R(LinkKind.Denied));

    [Theory]
    [InlineData(".md")] [InlineData(".MD")] [InlineData(".markdown")]
    public void Markdown_ist_Vorschau_auch_mit_explorer(string ext)
    {
        Assert.Equal(TerminalLinkTarget.Preview, R(LinkKind.File, ext: ext));
        Assert.Equal(TerminalLinkTarget.Preview, R(LinkKind.File, ext: ext, act: "explorer"));
    }

    [Fact] public void Ordner() => Assert.Equal(TerminalLinkTarget.Folder, R(LinkKind.File, dir: true, ext: ".md"));

    [Fact] public void Datei_nach_FileAction()
    {
        Assert.Equal(TerminalLinkTarget.Editor, R(LinkKind.File, ext: ".cs"));
        Assert.Equal(TerminalLinkTarget.Reveal, R(LinkKind.File, ext: ".cs", act: "explorer"));
        Assert.Equal(TerminalLinkTarget.Editor, R(LinkKind.File, ext: null, act: "unbekannt"));
    }

    [Theory]
    [InlineData(false, false, ".md", null)]
    [InlineData(true, true, ".md", "folder")]
    [InlineData(true, false, ".MD", "markdown")]
    [InlineData(true, false, ".cs", "file")]
    [InlineData(true, false, null, "file")]
    public void CheckKind_Faelle(bool exists, bool dir, string? ext, string? expected) =>
        Assert.Equal(expected, TerminalLinkRouting.CheckKind(exists, dir, ext));
}
