// ContextReportTests.cs – Leser der Markdown-Fassung von /context
// Stand: 2026-12-09
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class ContextReportTests
{
    private static string Fixture() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "context", "context-usage-2.1.322.md"));

    private static ContextReport Report() => ContextReport.Parse(Fixture())!;

    [Theory]
    [InlineData("5.1k", 5100, false)]
    [InlineData("910.3k", 910300, false)]
    [InlineData("1m", 1_000_000, false)]
    [InlineData("~480", 480, true)]
    [InlineData("~6.8k", 6800, true)]
    [InlineData("859", 859, false)]
    public void ParseTokens_liest_Zahlen(string text, long tokens, bool approx) =>
        Assert.Equal((tokens, approx), ContextReport.ParseTokens(text));

    [Theory]
    [InlineData("x")]
    [InlineData("")]
    [InlineData("k")]
    public void ParseTokens_ungueltig_ist_null(string text) => Assert.Null(ContextReport.ParseTokens(text));

    [Fact]
    public void IsReportText_nur_am_Anfang()
    {
        Assert.True(ContextReport.IsReportText("  \n## Context Usage\n"));
        Assert.False(ContextReport.IsReportText("Siehe ## Context Usage"));
        Assert.False(ContextReport.IsReportText(null));
    }

    [Fact]
    public void Kopf_Modell_und_Tokens()
    {
        var r = Report();
        Assert.Equal("claude-haiku-5-5", r.Model);
        Assert.Equal(57_300, r.UsedTokens);
        Assert.Equal(1_000_000, r.WindowTokens);
    }

    [Fact]
    public void Bereiche()
    {
        var c = Report().Categories;
        Assert.Equal(11, c.Count);
        Assert.Equal(5100, c.Single(x => x.Name == "System prompt").Tokens);
        Assert.Equal(909_700, c.Single(x => x.Name == "Free space").Tokens);
        Assert.Equal(10_000, c.Single(x => x.Name == "Skills").Tokens);
    }

    [Fact]
    public void Memory_Files_mit_Pfad_und_Token()
    {
        var m = Report().MemoryFiles;
        Assert.Equal(2, m.Count);
        Assert.Equal(new NamedTokens(@"C:\Projekt\CLAUDE.md", "Project", 554, false), m[0]);
        Assert.Equal(new NamedTokens(@"C:\Projekt\CLAUDE.local.md", "Local", 178, false), m[1]);
    }

    [Fact]
    public void Skills_mit_Tilde_sind_ungefaehr()
    {
        var s = Report().Skills;
        Assert.Equal(11, s.Count);
        Assert.Equal(new NamedTokens("dataviz", "Built-in", 480, true), s[0]);
        Assert.Equal(new NamedTokens("", null, 6800, true, 88), s[^1]);
        Assert.True(s[^1].IsCollapsed);
        Assert.False(s[0].IsCollapsed);
        Assert.True(new NamedTokens("12 weitere", null, 1, true).IsCollapsed); // Zeilen im alten Namensformat bleiben Sammelzeilen
    }

    [Fact]
    public void Server_und_Agenten()
    {
        var r = Report();
        Assert.Equal(11, r.McpServers.Count);
        Assert.Equal(new NamedTokens("claude_ai_Beispiel_A", "41", 25_500, false), r.McpServers[0]);
        Assert.Equal(new NamedTokens("", null, 6700, true, 16), r.McpServers[^1]);
        Assert.Equal(new NamedTokens("code-simplifier:code-simplifier", "Plugin", 73, false), Assert.Single(r.CustomAgents));
    }

    [Fact]
    public void Unbekannte_Abschnitte_stoeren_nicht()
    {
        var md = "## Context Usage\n\n**Model:** m\n**Tokens:** 10 / 100 (10%)\n\n### Neu\n\n| A | B |\n|--|--|\n| x | 5 |\n\n### Skills\n\n| Skill | Source | Tokens |\n|---|---|---|\n| s | Built-in | ~5 |\n";
        var r = ContextReport.Parse(md)!;
        Assert.Equal(new NamedTokens("s", "Built-in", 5, true), Assert.Single(r.Skills));
        Assert.Empty(r.Categories);
    }

    [Fact]
    public void Ohne_Context_Usage_null()
    {
        Assert.Null(ContextReport.Parse("# Etwas anderes\n"));
        Assert.Null(ContextReport.Parse(""));
        Assert.Null(ContextReport.Parse(null!));
    }
}
