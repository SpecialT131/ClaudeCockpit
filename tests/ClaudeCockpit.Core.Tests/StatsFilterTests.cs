// StatsFilterTests.cs – Tests der Filter und der Matrix Bereich × Filter
// Zweck: FolderKey/FolderName wie central-format.js, Auflösung von Projekt, Sitzung, Modell, who; je Zelle der Matrix ein Test.
// Stand: 2026-12-02
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsFilterTests
{
    private static readonly StatsKnown Known = new(
        new (string, string)[] { (@"c:\proj\alpha", "alpha"), (@"d:\work\beta", "beta"), (@"e:\x\beta", "beta"), (@"c:\proj\gamma", "gamma") },
        new[] { "11111111-aaaa", "22222222-bbbb", "22222222-cccc" },
        new (string, string)[] { ("claude-opus-4-7", "Opus 4.7"), ("claude-sonnet-5", "Sonnet 5") });

    private static StatsFilterInput In(string? project = null, string? session = null, string? model = null, string? effort = null,
        string? agentType = null, string? who = null) => new(project, session, model, effort, agentType, who);

    private static StatsFilter Ok(StatsFilterInput input, string? sessionFolder = null)
    {
        var f = StatsFilter.Resolve(input, Known, sessionFolder, out var error);
        Assert.Null(error);
        Assert.NotNull(f);
        return f!;
    }

    private static string Fail(StatsFilterInput input, string? sessionFolder = null)
    {
        var f = StatsFilter.Resolve(input, Known, sessionFolder, out var error);
        Assert.Null(f);
        Assert.False(string.IsNullOrEmpty(error));
        return error!;
    }

    [Fact]
    public void FolderKey_matches_central_format_js()
    {
        Assert.Equal(@"c:\", StatsFilter.FolderKey(@"C:\"));
        Assert.Equal(@"c:\proj", StatsFilter.FolderKey(@"C:\Proj\"));
        Assert.Equal(@"c:\proj", StatsFilter.FolderKey("c:/proj"));
        Assert.Equal(@"c:\a", StatsFilter.FolderKey("C:/A/"));
        Assert.Equal(@"\\srv\x", StatsFilter.FolderKey(@"\\srv\x\"));
        Assert.Equal(@"\\", StatsFilter.FolderKey(@"\\"));
        Assert.Null(StatsFilter.FolderKey("  "));
        Assert.Null(StatsFilter.FolderKey(""));
        Assert.Null(StatsFilter.FolderKey(null));
    }

    [Fact]
    public void FolderName_matches_central_format_js()
    {
        Assert.Equal(@"C:\", StatsFilter.FolderName(@"C:\"));
        Assert.Equal("Fotos", StatsFilter.FolderName("D:/Daten/Fotos"));
        Assert.Equal("Projekt", StatsFilter.FolderName(@"\\server\share\Projekt"));
        Assert.Equal("", StatsFilter.FolderName(null));
        Assert.Equal("", StatsFilter.FolderName(""));
        Assert.Equal(@"C:\", StatsFilter.FolderName("C:"));
        Assert.Equal("proj", StatsFilter.FolderName(@"C:\Dev\proj\"));
    }

    [Fact]
    public void Project_by_folder_and_by_name()
    {
        Assert.Equal(@"c:\proj\alpha", Ok(In(project: @"C:\Proj\Alpha\")).Folder);
        Assert.Equal(@"c:\proj\alpha", Ok(In(project: "C:/proj/alpha")).Folder);
        Assert.Equal(@"c:\proj\alpha", Ok(In(project: "Alpha")).Folder);
        Assert.Equal(@"c:\proj\gamma", Ok(In(project: " GAMMA ")).Folder);
        Assert.Null(Ok(In()).Folder);
        Assert.Null(Ok(In(project: "")).Folder);
    }

    [Fact]
    public void Project_dot_uses_the_session_folder()
    {
        Assert.Equal(@"c:\proj\alpha", Ok(In(project: "."), @"C:\Proj\Alpha\").Folder);
        var e = Fail(In(project: "."));
        Assert.Contains("Sitzung", e);
        Fail(In(project: "."), "  ");
    }

    [Fact]
    public void Project_ambiguous_name_names_both_folders()
    {
        var e = Fail(In(project: "beta"));
        Assert.Contains(@"d:\work\beta", e);
        Assert.Contains(@"e:\x\beta", e);
    }

    [Fact]
    public void Project_unknown_lists_up_to_ten_names()
    {
        var many = new StatsKnown(Enumerable.Range(1, 15).Select(i => ($@"c:\p{i:00}", $"proj{i:00}")).ToArray(), Array.Empty<string>(), Array.Empty<(string, string)>());
        var f = StatsFilter.Resolve(In(project: "nix"), many, null, out var e);
        Assert.Null(f);
        Assert.Contains("nix", e);
        Assert.Contains("proj01", e);
        Assert.Contains("proj10", e);
        Assert.DoesNotContain("proj11", e);
        var none = new StatsKnown(Array.Empty<(string, string)>(), Array.Empty<string>(), Array.Empty<(string, string)>());
        Assert.Null(StatsFilter.Resolve(In(project: "x"), none, null, out var e2));
        Assert.False(string.IsNullOrEmpty(e2));
    }

    [Fact]
    public void Session_needs_eight_characters()
    {
        Assert.Contains("8", Fail(In(session: "1111111")));
        Assert.Equal("11111111-aaaa", Ok(In(session: "11111111")).SessionId);
        Assert.Equal("11111111-aaaa", Ok(In(session: "11111111-AAAA")).SessionId);
        Assert.Equal("22222222-bbbb", Ok(In(session: "22222222-b")).SessionId);
        var amb = Fail(In(session: "22222222"));
        Assert.Contains("22222222-bbbb", amb);
        Assert.Contains("22222222-cccc", amb);
        Fail(In(session: "99999999"));
    }

    [Fact]
    public void Model_name_shared_by_two_models_is_ambiguous_but_ids_still_work()
    {
        var dup = new StatsKnown(Array.Empty<(string, string)>(), Array.Empty<string>(),
            new (string, string)[] { ("model-a", "Gleich"), ("model-b", "gleich"), ("model-c", "Eigen") });
        Assert.Null(StatsFilter.Resolve(In(model: "Gleich"), dup, null, out var e));
        Assert.Contains("model-a", e);
        Assert.Contains("model-b", e);
        Assert.Equal("model-b", StatsFilter.Resolve(In(model: "model-b"), dup, null, out var e2)!.Model);
        Assert.Null(e2);
        Assert.Equal("model-c", StatsFilter.Resolve(In(model: "eigen"), dup, null, out _)!.Model);
    }

    [Fact]
    public void Model_by_id_and_by_name()
    {
        Assert.Equal("claude-opus-4-7", Ok(In(model: "claude-opus-4-7")).Model);
        Assert.Equal("claude-opus-4-7", Ok(In(model: "opus 4.7")).Model);
        Assert.Equal("claude-sonnet-5", Ok(In(model: "Sonnet 5")).Model);
        var e = Fail(In(model: "haiku"));
        Assert.Contains("Opus 4.7", e);
    }

    [Fact]
    public void Who_values()
    {
        Assert.Equal(StatsWho.All, Ok(In()).Who);
        Assert.Equal(StatsWho.All, Ok(In(who: "all")).Who);
        Assert.Equal(StatsWho.Main, Ok(In(who: "MAIN")).Who);
        Assert.Equal(StatsWho.Agents, Ok(In(who: "agents")).Who);
        var e = Fail(In(who: "teammates"));
        Assert.Contains("all", e);
        Assert.Contains("main", e);
        Assert.Contains("agents", e);
    }

    [Fact]
    public void Effort_and_agent_type_pass_through_trimmed()
    {
        var f = Ok(In(effort: " high ", agentType: " Explore "));
        Assert.Equal("high", f.Effort);
        Assert.Equal("Explore", f.AgentType);
        Assert.Null(Ok(In(effort: " ")).Effort);
    }

    // ----- Matrix: je Zelle ein Test -----

    private static StatsFilter F(string? folder = null, string? session = null, string? model = null, string? effort = null,
        string? agentType = null, StatsWho who = StatsWho.All) => new(folder, session, model, effort, agentType, who);

    public static IEnumerable<object[]> ConsumptionAreas() => new[]
    {
        StatsArea.Summary, StatsArea.Projects, StatsArea.Sessions, StatsArea.Models, StatsArea.Efforts, StatsArea.ModelEffort, StatsArea.Agents,
    }.Select(a => new object[] { a });

    [Theory]
    [MemberData(nameof(ConsumptionAreas))]
    public void Consumption_areas_accept_every_filter(StatsArea area)
    {
        Assert.Null(StatsMatrix.Check(area, F()));
        Assert.Null(StatsMatrix.Check(area, F(folder: "c:", session: "s", model: "m", effort: "e", agentType: "a", who: StatsWho.Agents)));
        Assert.Null(StatsMatrix.Check(area, F(who: StatsWho.Main)));
    }

    [Fact]
    public void Agents_runs_column_is_partial_with_model_or_effort()
    {
        Assert.False(StatsMatrix.Partial(StatsArea.Agents, F()));
        Assert.False(StatsMatrix.Partial(StatsArea.Agents, F(folder: "c:", session: "s", agentType: "a", who: StatsWho.Agents)));
        Assert.True(StatsMatrix.Partial(StatsArea.Agents, F(model: "m")));
        Assert.True(StatsMatrix.Partial(StatsArea.Agents, F(effort: "e")));
        Assert.False(StatsMatrix.Partial(StatsArea.Models, F(model: "m")));
        Assert.False(string.IsNullOrEmpty(StatsMatrix.PartialNote(StatsArea.Agents, F(model: "m"))));
        Assert.Null(StatsMatrix.PartialNote(StatsArea.Agents, F()));
    }

    public static IEnumerable<object[]> ToolAreas() => new[] { StatsArea.Tools, StatsArea.Mcp, StatsArea.Skills, StatsArea.Files }.Select(a => new object[] { a });

    [Theory]
    [MemberData(nameof(ToolAreas))]
    public void Tool_areas_accept_project_session_who(StatsArea area)
    {
        Assert.Null(StatsMatrix.Check(area, F()));
        Assert.Null(StatsMatrix.Check(area, F(folder: "c:", session: "s", who: StatsWho.Agents)));
        Assert.Null(StatsMatrix.Check(area, F(who: StatsWho.Main)));
        Assert.False(StatsMatrix.Partial(area, F(folder: "c:")));
    }

    [Theory]
    [MemberData(nameof(ToolAreas))]
    public void Tool_areas_refuse_model_effort_agent_type(StatsArea area)
    {
        Assert.Equal("Für Werkzeuge gibt es keine Angabe zu Modell.", StatsMatrix.Check(area, F(model: "m")));
        Assert.Equal("Für Werkzeuge gibt es keine Angabe zu Effort.", StatsMatrix.Check(area, F(effort: "e")));
        Assert.Equal("Für Werkzeuge gibt es keine Angabe zu Agententyp.", StatsMatrix.Check(area, F(agentType: "a")));
        Assert.Equal("Für Werkzeuge gibt es keine Angabe zu Modell und Effort.", StatsMatrix.Check(area, F(model: "m", effort: "e")));
        Assert.Equal("Für Werkzeuge gibt es keine Angabe zu Modell, Effort und Agententyp.", StatsMatrix.Check(area, F(model: "m", effort: "e", agentType: "a")));
    }

    [Fact]
    public void Context_accepts_project_and_session_and_is_partial_otherwise()
    {
        Assert.Null(StatsMatrix.Check(StatsArea.Context, F(folder: "c:", session: "s")));
        Assert.False(StatsMatrix.Partial(StatsArea.Context, F(folder: "c:", session: "s")));
        Assert.False(StatsMatrix.Partial(StatsArea.Context, F(who: StatsWho.Main)));
        Assert.Null(StatsMatrix.Check(StatsArea.Context, F(model: "m", effort: "e", agentType: "a", who: StatsWho.Agents)));
        Assert.True(StatsMatrix.Partial(StatsArea.Context, F(model: "m")));
        Assert.True(StatsMatrix.Partial(StatsArea.Context, F(effort: "e")));
        Assert.True(StatsMatrix.Partial(StatsArea.Context, F(agentType: "a")));
        Assert.True(StatsMatrix.Partial(StatsArea.Context, F(who: StatsWho.Agents)));
        Assert.False(string.IsNullOrEmpty(StatsMatrix.PartialNote(StatsArea.Context, F(who: StatsWho.Agents))));
        Assert.Null(StatsMatrix.PartialNote(StatsArea.Context, F()));
    }

    [Fact]
    public void Summary_has_no_partial_part()
    {
        Assert.False(StatsMatrix.Partial(StatsArea.Summary, F(model: "m", who: StatsWho.Agents)));
    }
}
