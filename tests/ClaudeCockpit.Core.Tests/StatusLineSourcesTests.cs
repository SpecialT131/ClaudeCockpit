// StatusLineSourcesTests.cs – wirksame Statuszeile des Nutzers finden und Weiterleitung entscheiden
// Stand: 2026-11-10
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatusLineSourcesTests
{
    private const string Home = @"C:\Users\x\.claude";
    private const string Cwd = @"D:\proj";
    private const string Managed = @"C:\Program Files\ClaudeCode\managed-settings.json";

    private static readonly string HomeFile = Path.Combine(Home, "settings.json");
    private static readonly string ProjectFile = Path.Combine(Cwd, ".claude", "settings.json");
    private static readonly string LocalFile = Path.Combine(Cwd, ".claude", "settings.local.json");

    private static string Line(string command) =>
        "{\"statusLine\":{\"type\":\"command\",\"command\":\"" + command + "\"}}";

    private static StatusLineInputs Inputs(JsonObject? flag = null) => new(Home, Cwd, flag, Managed);

    private static Func<string, string?> Files(Dictionary<string, string> files) =>
        p => files.TryGetValue(p, out var t) ? t : null;

    [Fact]
    public void Reihenfolge_managed_flag_lokal_projekt_nutzer()
    {
        var files = new Dictionary<string, string>
        {
            [Managed] = Line("m"), [LocalFile] = Line("l"), [ProjectFile] = Line("p"), [HomeFile] = Line("u"),
        };
        var flag = JsonNode.Parse(Line("f"))!.AsObject();

        Assert.Equal(new UserStatusLine("m", StatusLineSource.Managed), StatusLineSources.FindEffective(Inputs(flag), Files(files)));
        files.Remove(Managed);
        Assert.Equal(new UserStatusLine("f", StatusLineSource.Flag), StatusLineSources.FindEffective(Inputs(flag), Files(files)));
        Assert.Equal(new UserStatusLine("l", StatusLineSource.Local), StatusLineSources.FindEffective(Inputs(), Files(files)));
        files.Remove(LocalFile);
        Assert.Equal(new UserStatusLine("p", StatusLineSource.Project), StatusLineSources.FindEffective(Inputs(), Files(files)));
        files.Remove(ProjectFile);
        Assert.Equal(new UserStatusLine("u", StatusLineSource.User), StatusLineSources.FindEffective(Inputs(), Files(files)));
    }

    [Fact]
    public void Ebene_ohne_command_zaehlt_nicht()
    {
        var files = new Dictionary<string, string>
        {
            [LocalFile] = """{"statusLine":{"padding":2}}""", [HomeFile] = Line("u"),
        };
        Assert.Equal(new UserStatusLine("u", StatusLineSource.User), StatusLineSources.FindEffective(Inputs(), Files(files)));
        files[HomeFile] = """{"statusLine":{"type":"command","command":"  "}}""";
        Assert.Null(StatusLineSources.FindEffective(Inputs(), Files(files)));
    }

    public static TheoryData<string> DuplicateOrBroken => new()
    {
        "{\"a\":1,\"a\":2}",
        "{\"statusLine\":{\"type\":\"command\",\"command\":\"x\",\"command\":\"y\"}}",
        "{\"statusLine\":{\"type\":\"command\",\"command\":\"x\"},\"statusLine\":{}}",
        "{\"x\":{\"y\":[{\"k\":1,\"k\":2}]},\"statusLine\":{\"type\":\"command\",\"command\":\"x\"}}",
    };

    [Theory]
    [MemberData(nameof(DuplicateOrBroken))]
    public void Doppelter_Schluessel_zaehlt_als_fehlend(string text)
    {
        // Datei: JsonNode füllt Objekte erst beim Zugriff; die Ebene zählt als fehlend, die nächste gilt.
        var files = new Dictionary<string, string> { [LocalFile] = text, [HomeFile] = Line("u") };
        Assert.Equal(new UserStatusLine("u", StatusLineSource.User), StatusLineSources.FindEffective(Inputs(), Files(files)));

        // FlagSettings von außen, ungelesen: dasselbe, kein Wurf.
        var flag = JsonNode.Parse(text, documentOptions: new System.Text.Json.JsonDocumentOptions())!.AsObject();
        Assert.Equal(new UserStatusLine("u", StatusLineSource.User),
                     StatusLineSources.FindEffective(Inputs(flag), Files(new() { [HomeFile] = Line("u") })));
    }

    [Fact]
    public void Kaputtes_JSON_zaehlt_als_fehlend()
    {
        var files = new Dictionary<string, string> { [LocalFile] = "{ kaputt", [ProjectFile] = "[1,2]", [HomeFile] = Line("u") };
        Assert.Equal(new UserStatusLine("u", StatusLineSource.User), StatusLineSources.FindEffective(Inputs(), Files(files)));
    }

    [Fact]
    public void Nur_type_command()
    {
        var files = new Dictionary<string, string>
        {
            [LocalFile] = """{"statusLine":{"type":"other","command":"x"}}""", [HomeFile] = Line("u"),
        };
        Assert.Equal(new UserStatusLine("u", StatusLineSource.User), StatusLineSources.FindEffective(Inputs(), Files(files)));
    }

    [Fact]
    public void Ohne_Statuszeile_null() =>
        Assert.Null(StatusLineSources.FindEffective(Inputs(), Files(new())));

    [Fact]
    public void Forward_auto_nur_mit_Nutzerzeile()
    {
        var user = new UserStatusLine("c", StatusLineSource.User);
        Assert.True(StatusLineMode.Forward(StatusLineMode.Auto, user));
        Assert.False(StatusLineMode.Forward(StatusLineMode.Auto, null));
    }

    [Fact]
    public void Forward_on_ohne_Nutzerzeile() => Assert.True(StatusLineMode.Forward(StatusLineMode.On, null));

    [Fact]
    public void Forward_off_nie() =>
        Assert.False(StatusLineMode.Forward(StatusLineMode.Off, new UserStatusLine("c", StatusLineSource.User)));

    [Fact]
    public void Forward_nie_bei_managed()
    {
        var managed = new UserStatusLine("c", StatusLineSource.Managed);
        Assert.False(StatusLineMode.Forward(StatusLineMode.Auto, managed));
        Assert.False(StatusLineMode.Forward(StatusLineMode.On, managed));
    }
}
