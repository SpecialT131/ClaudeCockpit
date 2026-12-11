// ClearLoaderSearchTests.cs – Suche nach einem SessionStart-Hook, der nach /clear lädt (ClearLoaderSearch)
// Zweck: Matcher nach der Hook-Doku, Rangfolge local vor
//        project vor user, nur Gruppen unter hooks.SessionStart, kaputtes JSON und fehlende Dateien ohne Wurf.
// Stand: 2026-12-10
using ClaudeCockpit.Core.SessionSwitch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class ClearLoaderSearchTests
{
    private const string Home = @"C:\h\.claude";
    private const string Cwd = @"C:\p";
    private static readonly string Local = Path.Combine(Cwd, ".claude", "settings.local.json");
    private static readonly string Project = Path.Combine(Cwd, ".claude", "settings.json");
    private static readonly string User = Path.Combine(Home, "settings.json");

    private static string Loader(string matcher = "clear", string eventName = "SessionStart") =>
        $$$"""{"hooks":{"{{{eventName}}}":[{"matcher":"{{{matcher}}}","hooks":[{"type":"command","command":"x"}]}]}}""";

    private static string? Find(Dictionary<string, string> files) =>
        ClearLoaderSearch.Find(new ClearLoaderInputs(Home, Cwd), p => files.GetValueOrDefault(p));

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("*", true)]
    [InlineData("clear", true)]
    [InlineData("startup|clear", true)]
    [InlineData("startup, clear", true)]
    [InlineData("startup,clear", true)]
    [InlineData("^clear$", true)]
    [InlineData("clea.", true)]
    [InlineData("startup|resume", false)]
    [InlineData("startup", false)]
    [InlineData("clea", false)]
    [InlineData("Clear", false)]
    [InlineData("^start", false)]
    [InlineData("(", false)]
    public void Matcher_clear(string? matcher, bool expected) =>
        Assert.Equal(expected, ClearLoaderSearch.MatchesClear(matcher));

    [Fact]
    public void Ohne_Matcher_trifft_die_Gruppe()
    {
        var json = """{"hooks":{"SessionStart":[{"hooks":[{"type":"command","command":"x"}]}]}}""";
        Assert.Equal("user", Find(new() { [User] = json }));
    }

    [Fact]
    public void Rangfolge_local_vor_project_vor_user()
    {
        Assert.Equal("local", Find(new() { [Local] = Loader(), [Project] = Loader(), [User] = Loader() }));
        Assert.Equal("project", Find(new() { [Local] = Loader("startup"), [Project] = Loader(), [User] = Loader() }));
        Assert.Equal("user", Find(new() { [Project] = "{}", [User] = Loader() }));
        Assert.Null(Find(new() { [Local] = Loader("startup") }));
    }

    [Fact]
    public void Nur_SessionStart_zählt() =>
        Assert.Null(Find(new() { [User] = Loader("clear", "UserPromptSubmit") }));

    [Fact]
    public void Gruppe_ohne_Hooks_zählt_nicht() =>
        Assert.Null(Find(new() { [User] = """{"hooks":{"SessionStart":[{"matcher":"clear","hooks":[]}]}}""" }));

    [Theory]
    [InlineData("{ kaputt")]
    [InlineData("[]")]
    [InlineData("""{"hooks":{"SessionStart":"x"}}""")]
    [InlineData("""{"hooks":{"SessionStart":[1,null,{"matcher":5,"hooks":[{}]}]}}""")]
    public void Kaputtes_JSON_und_fehlende_Datei(string json)
    {
        Assert.Null(Find(new() { [Local] = json, [User] = json }));
        Assert.Null(Find(new()));
    }

    [Fact]
    public void Wirft_die_Lesefunktion_gibt_es_keinen_Treffer() =>
        Assert.Null(ClearLoaderSearch.Find(new ClearLoaderInputs(Home, Cwd), _ => throw new IOException()));
}
