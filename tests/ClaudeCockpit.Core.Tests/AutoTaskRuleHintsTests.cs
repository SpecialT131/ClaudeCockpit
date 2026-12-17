// AutoTaskRuleHintsTests.cs – Einstufung von Regeln für --allowedTools als Codes (AutoTaskRuleHints)
// Stand: 2026-12-17
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskRuleHintsTests
{
    public static TheoryData<string, string, bool> Cases => new()
    {
        { "Read(*)", "workdirOnly", false }, { "Edit(*)", "workdirOnly", false }, { "Write(*)", "workdirOnly", false },
        { "NotebookEdit(*)", "workdirOnly", false },
        { "Read", "", false }, { "Read(//c/Projekte/**)", "", false }, { "Edit(docs/**)", "", false }, { "Grep", "", false },
        { "Glob", "", false }, { "Grep(*)", "", false }, { "Glob(*)", "", false }, { "MultiEdit", "", false },
        { "MultiEdit(*)", "", false },
        { "Grep(docs/**)", "pathIgnored", false }, { "Glob(src/*.cs)", "pathIgnored", false },
        { "Write(docs/**)", "pathIgnored", false }, { "NotebookEdit(a.ipynb)", "pathIgnored", false },
        { "MultiEdit(docs/**)", "pathIgnored", false },
        { "mcp__github__get_issue(x)", "mcpSpecifier", false }, { "mcp__claude_ai_Outlook__create_draft(x)", "mcpSpecifier", false },
        { "*", "unanchored", false }, { "B*", "unanchored", false }, { "mcp__*", "unanchored", false },
        { "mcp__gi*__x", "unanchored", false }, { "*__x", "unanchored", false },
        { "Bash", "broadShell", true }, { "Bash(*)", "broadShell", true }, { "PowerShell", "broadShell", true },
        { "PowerShell(*)", "broadShell", true },
        { "Bash(npm *)", "", false }, { "PowerShell(Get-ChildItem *)", "", false }, { "bash", "", false },
        { "mcp__github", "broadMcp", true }, { "mcp__github__*", "broadMcp", true }, { "mcp__reports__v2__*", "broadMcp", true },
        { "mcp__github__get_*", "", false }, { "mcp__github__get_issue", "", false }, { "mcp__", "", false },
        { "Edit", "broadFiles", true }, { "Write", "broadFiles", true }, { "NotebookEdit", "broadFiles", true },
        { "WebFetch", "broadWeb", true }, { "WebFetch(domain:*)", "broadWeb", true },
        { "WebFetch(domain:example.com)", "", false }, { "WebFetch(domain:*.example.com)", "", false },
        { "mcp__claude_ai_Microsoft_Outlook__create_draft", "connector", false },
        { "mcp__claude_ai_Microsoft_Outlook__*", "broadMcp,connector", true },
        { "mcp__claude_ai_Microsoft_Outlook", "broadMcp,connector", true },
        // nur der genaue Name ohne Klammer (die Doku kennt keine Klammer-Form, Namen ordinal).
        { "SubagentHandback", "handbackReview", true }, { "SubagentHandback(x)", "", false }, { "subagenthandback", "", false },
        // Claude schreibt den Regeltext selbst; andere Schreibweisen derselben breiten Regel gelten als breit.
        { "Bash(**)", "broadShell", true }, { "Bash(* *)", "broadShell", true }, { "Bash( * )", "broadShell", true },
        { "PowerShell(**)", "broadShell", true }, { "Bash(npm *)", "", false }, { "Bash(*x)", "", false },
        { "Edit(//**)", "broadFiles", true }, { "Edit(//*)", "broadFiles", true }, { "Edit(//)", "broadFiles", true },
        { "Edit(~/**)", "broadFiles", true }, { "Edit(~)", "broadFiles", true }, { "Edit(//\\**)", "broadFiles", true },
        { "Write(//**)", "pathIgnored,broadFiles", true }, { "NotebookEdit(~/**)", "pathIgnored,broadFiles", true },
        { "Edit(**)", "workdirOnly", false }, { "Edit(src/**)", "", false }, { "Edit(//c/Windows/**)", "", false },
        { "Edit(~/docs/**)", "", false }, { "Read(//**)", "", false },
        { "WebFetch(domain:**)", "broadWeb", true }, { "WebFetch(domain:*.example.com)", "", false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Einstufung(string rule, string codes, bool broad)
    {
        var hint = AutoTaskRuleHints.Of(rule);
        Assert.Equal(rule, hint.Rule);
        Assert.Equal(codes.Length == 0 ? [] : codes.Split(','), hint.Codes);
        Assert.Equal(broad, hint.Broad);
    }

    [Fact]
    public void Liste_stuft_jede_Regel_in_Reihenfolge_ein()
    {
        var hints = AutoTaskRuleHints.Of(["Bash(npm *)", "WebFetch", "Read(*)"]);
        Assert.Equal(["Bash(npm *)", "WebFetch", "Read(*)"], hints.Select(h => h.Rule));
        Assert.Equal([false, true, false], hints.Select(h => h.Broad));
    }

    [Theory]
    [InlineData("Bash", new[] { "Bash(npm *)", "Bash" }, "Bash")]
    [InlineData("Bash", new[] { "Bash(*)" }, "Bash(*)")]
    [InlineData("Bash", new[] { "Bash(npm *)" }, null)]
    [InlineData("mcp__claude_ai_Outlook__create_draft", new[] { "mcp__claude_ai_Outlook__*" }, "mcp__claude_ai_Outlook__*")]
    [InlineData("mcp__claude_ai_Outlook__create_draft", new[] { "mcp__claude_ai_Outlook" }, "mcp__claude_ai_Outlook")]
    [InlineData("mcp__claude_ai_Outlook__create_draft", new[] { "mcp__claude_ai_Outlook__create_draft" }, "mcp__claude_ai_Outlook__create_draft")]
    [InlineData("mcp__claude_ai_Outlook__create_draft", new[] { "mcp__claude_ai_Other__*" }, null)]
    [InlineData("mcp__reports__v2__t", new[] { "mcp__reports__v2__*" }, "mcp__reports__v2__*")]
    [InlineData("WebFetch", new[] { "WebFetch(domain:*)" }, "WebFetch(domain:*)")]
    [InlineData("WebFetch", new[] { "WebFetch(domain:example.com)" }, null)]
    [InlineData("Read", new[] { "Read(*)" }, null)]
    [InlineData("Bash", null, null)]
    [InlineData("SubagentHandback", new[] { "SubagentHandback" }, "SubagentHandback")]
    public void Abdeckung(string tool, string[]? rules, string? expected)
    {
        Assert.Equal(expected, AutoTaskRuleHints.Covering(tool, rules));
    }

    [Fact]
    public void Konnektor_erkennt_nur_den_Namensanfang()
    {
        Assert.True(AutoTaskRuleHints.IsConnectorTool("mcp__claude_ai_Outlook__x"));
        Assert.False(AutoTaskRuleHints.IsConnectorTool("mcp__github__x"));
        Assert.False(AutoTaskRuleHints.IsConnectorTool("MCP__CLAUDE_AI_x"));
    }
}
