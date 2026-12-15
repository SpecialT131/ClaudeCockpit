// AutoTaskRulesTests.cs – Regelvorschläge für --allowedTools aus einer Ablehnung (AutoTaskRules.For)
// Stand: 2026-12-14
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

    [Fact]
    public void Breite_Vorschlaege_je_Werkzeug()
    {
        var bash = AutoTaskRules.For(new AutoTaskDenial("Bash", "npm", "npm run build"));
        Assert.Equal(["Bash(npm *)"], bash.Rules);
        Assert.Equal(["Bash"], bash.Broad);
        var ps = AutoTaskRules.For(new AutoTaskDenial("PowerShell", "Get-ChildItem", "Get-ChildItem x"));
        Assert.Equal(["PowerShell(Get-ChildItem *)"], ps.Rules);
        Assert.Equal(["PowerShell"], ps.Broad);
        Assert.Equal(["Bash"], AutoTaskRules.For(new AutoTaskDenial("Bash", "git")).Broad);
        Assert.Equal(["mcp__S__*"], AutoTaskRules.For(new AutoTaskDenial("mcp__S__T", null)).Broad);
        Assert.Equal(["mcp__reports__v2__*"], AutoTaskRules.For(new AutoTaskDenial("mcp__reports__v2__t", null)).Broad);
        Assert.Empty(AutoTaskRules.For(new AutoTaskDenial("mcp__x", null)).Broad);
        Assert.Equal(["WebFetch"], AutoTaskRules.For(new AutoTaskDenial("WebFetch", "example.com")).Broad);
        var web = AutoTaskRules.For(new AutoTaskDenial("WebFetch", null));
        Assert.Equal(["WebFetch"], web.Rules);
        Assert.Empty(web.Broad);
        var bare = AutoTaskRules.For(new AutoTaskDenial("Bash", null));
        Assert.Equal(["Bash"], bare.Rules);
        Assert.Empty(bare.Broad);
        Assert.Empty(AutoTaskRules.For(new AutoTaskDenial("Read", null)).Broad);
    }

    [Fact]
    public void Ordnerwechsel_bekommt_breiten_Vorschlag()
    {
        var advice = AutoTaskRules.For(new AutoTaskDenial("Bash", "cd", "cd x && npm test"));
        Assert.True(advice.FolderChange);
        Assert.Equal(["Bash"], advice.Broad);
        var bare = AutoTaskRules.For(new AutoTaskDenial("Bash", "cd"));
        Assert.Empty(bare.Rules);
        Assert.Equal(["Bash"], bare.Broad);
    }

    [Fact]
    public void Breit_auch_ueber_20_Regeln()
    {
        var chain = string.Join(" && ", Enumerable.Range(1, 21).Select(k => $"cmd{k:00}"));
        var advice = AutoTaskRules.For(new AutoTaskDenial("Bash", "cmd01", chain));
        Assert.Empty(advice.Rules);
        Assert.Equal(["Bash"], advice.Broad);
    }

    [Fact]
    public void Breite_Vorschlaege_sind_gueltige_Regeln()
    {
        var broad = new[] { "Bash", "PowerShell", "mcp__S__*", "mcp__reports__v2__*", "WebFetch" };
        var errors = (AutoTaskStoreTests.Sample() with { AllowedTools = broad }).Validate();
        Assert.False(errors.ContainsKey("allowedTools"), errors.GetValueOrDefault("allowedTools"));
    }
}
