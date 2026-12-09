// AutoTaskRulesTests.cs – Regelvorschläge für --allowedTools aus einer Ablehnung (AutoTaskRules.For)
// Stand: 2026-12-02
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskRulesTests
{
    private static string Single(AutoTaskDenial denial) => Assert.Single(AutoTaskRules.For(denial).Rules);

    [Fact]
    public void WebFetch_mit_Host()
    {
        Assert.Equal("WebFetch(domain:example.com)", Single(new AutoTaskDenial("WebFetch", "example.com")));
    }

    [Fact]
    public void Bash_erstes_Wort()
    {
        Assert.Equal("Bash(git *)", Single(new AutoTaskDenial("Bash", "git")));
        Assert.Equal("Bash(git *)", Single(new AutoTaskDenial("Bash", "  git push origin main")));
        Assert.Equal("PowerShell(Get-ChildItem *)", Single(new AutoTaskDenial("PowerShell", "Get-ChildItem")));
    }

    [Fact]
    public void Mcp_Werkzeugname()
    {
        Assert.Equal("mcp__pruefserver__suche", Single(new AutoTaskDenial("mcp__pruefserver__suche", "example.com")));
        Assert.Equal("WebSearch", Single(new AutoTaskDenial("WebSearch", null)));
    }

    [Fact]
    public void Ohne_Detail_Werkzeugname()
    {
        Assert.Equal("WebFetch", Single(new AutoTaskDenial("WebFetch", null)));
        Assert.Equal("Bash", Single(new AutoTaskDenial("Bash", null)));
        Assert.Equal("Bash", Single(new AutoTaskDenial("Bash", "   ")));
    }

    [Fact]
    public void Bash_mit_Befehl_zerlegt()
    {
        var advice = AutoTaskRules.For(new AutoTaskDenial("Bash", "cd", "cd sub && mkdir neu"));
        Assert.Equal(["Bash(mkdir *)"], advice.Rules);
        Assert.True(advice.FolderChange);
        Assert.Equal(["sub"], advice.FolderTargets);
    }

    [Fact]
    public void Detail_cd_ohne_Befehl_kein_Vorschlag()
    {
        var advice = AutoTaskRules.For(new AutoTaskDenial("Bash", "cd"));
        Assert.Empty(advice.Rules);
        Assert.True(advice.FolderChange);
        Assert.False(AutoTaskRules.For(new AutoTaskDenial("Bash", "git")).FolderChange);
    }

    [Fact]
    public void Vorschlaege_sind_gueltige_Regeln()
    {
        AutoTaskDenial[] denials =
        [
            new("WebFetch", "example.com"), new("Bash", "git"), new("PowerShell", "Get-ChildItem"),
            new("mcp__pruefserver__suche", null), new("WebFetch", null),
        ];
        var rules = denials.SelectMany(d => AutoTaskRules.For(d).Rules).ToList();
        foreach (var row in AllCases(AutoTaskCommandParserTests.BashCases))
            rules.AddRange(row.Rules.Select(r => $"Bash({r})"));
        foreach (var row in AllCases(AutoTaskCommandParserTests.PowerShellCases))
            rules.AddRange(row.Rules.Select(r => $"PowerShell({r})"));
        Assert.NotEmpty(rules);

        var errors = (AutoTaskStoreTests.Sample() with { AllowedTools = rules.Distinct().ToArray() }).Validate();

        Assert.False(errors.ContainsKey("allowedTools"), errors.GetValueOrDefault("allowedTools"));
    }

    private static IEnumerable<(string Command, string[] Rules, bool Folder, string[] Targets)> AllCases(
        TheoryData<string, string[], bool, string[]> data) =>
        data.Select(row => ((string)row[0], (string[])row[1], (bool)row[2], (string[])row[3]));

    [Fact]
    public void Gekuerzter_Befehl_gilt_als_nicht_zerlegbar()
    {
        var denial = new AutoTaskDenial("Bash", "npm", "npm test && echo hi && cd /c/x", CommandTruncated: true);
        var advice = AutoTaskRules.For(denial);
        Assert.Equal(["Bash(npm *)"], advice.Rules);
        Assert.False(advice.FolderChange);
    }

    [Fact]
    public void Hoechstens_20_Regeln_je_Ablehnung()
    {
        string Chain(int n) => string.Join(" && ", Enumerable.Range(1, n).Select(k => $"cmd{k:00}"));
        Assert.Equal(20, AutoTaskRules.MaxRulesPerDenial);
        Assert.Equal(20, AutoTaskRules.For(new AutoTaskDenial("Bash", "cmd01", Chain(20))).Rules.Count);

        var many = AutoTaskRules.For(new AutoTaskDenial("Bash", "cmd01", Chain(21)));
        Assert.Empty(many.Rules);
        Assert.False(many.FolderChange);
    }
}
