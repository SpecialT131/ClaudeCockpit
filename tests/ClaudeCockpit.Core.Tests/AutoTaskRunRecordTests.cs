// AutoTaskRunRecordTests.cs – run.json: Schlüssel allowedTools (Regeln des Laufs)
// Stand: 2026-12-13
using System.Text;
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskRunRecordTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 13, 9, 0, 0, TimeSpan.FromHours(1));

    private static AutoTaskRunRecord Record(IReadOnlyList<string>? allowed = null) => new(
        "0000000a", "20261213-080000", Scheduled: T0, CatchUp: false, Manual: true, Started: T0.AddSeconds(2), Ended: null,
        State: AutoTaskRunState.Running, ExitCode: null, Pid: 4242, ProcessCreatedUtcTicks: 639_000_000_000_000_000,
        Detail: null, AllowedTools: allowed);

    private static string Json(string allowedTools) => $$"""
        {"taskId":"0000000a","runId":"20261213-080000","scheduled":null,"catchUp":false,"manual":true,"started":null,"ended":null,
         "state":"running","exitCode":null,"pid":null,"processCreatedUtcTicks":null,"detail":null,"notes":null,"allowedTools":{{allowedTools}}}
        """;

    private static AutoTaskRunRecord? ReadText(string json)
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.Combine(AutoTaskRunFolders.RunFile), json, new UTF8Encoding(false));
        return AutoTaskRunRecord.Read(dir.Root);
    }

    [Fact]
    public void allowedTools_rund()
    {
        using var dir = new TempDir();
        var record = Record(["Bash(npm *)", "mcp__a__*"]);

        record.Write(dir.Root);

        var read = AutoTaskRunRecord.Read(dir.Root);
        Assert.Equal(record, read);
        Assert.Equal(["Bash(npm *)", "mcp__a__*"], read!.AllowedTools);
        Assert.Contains("\"allowedTools\": [", File.ReadAllText(dir.Combine(AutoTaskRunFolders.RunFile)), StringComparison.Ordinal);
    }

    [Fact]
    public void Gleichheit_nach_Inhalt()
    {
        Assert.Equal(Record(["A", "B"]), Record(["A", "B"]));
        Assert.NotEqual(Record(["A", "B"]), Record(["A"]));
        Assert.NotEqual(Record(["A"]), Record());
    }

    [Fact]
    public void Ohne_allowedTools_wie_1_4_0()
    {
        // Schutztest, vorher grün: Bytes erzeugt mit dem Schreiber von 1.4.0.
        const string expected = """
            {
              "taskId": "0000000a",
              "runId": "20261213-080000",
              "scheduled": "2026-12-13T09:00:00+01:00",
              "catchUp": false,
              "manual": true,
              "started": "2026-12-13T09:00:02+01:00",
              "ended": null,
              "state": "running",
              "exitCode": null,
              "pid": 4242,
              "processCreatedUtcTicks": 639000000000000000,
              "detail": null,
              "notes": null
            }
            """;
        using var dir = new TempDir();

        Record().Write(dir.Root);

        var bytes = File.ReadAllBytes(dir.Combine(AutoTaskRunFolders.RunFile));
        Assert.Equal(new UTF8Encoding(false).GetBytes(expected.ReplaceLineEndings("\r\n")), bytes);
        Assert.DoesNotContain("allowedTools", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void Leere_Liste_wird_nicht_geschrieben()
    {
        using var dir = new TempDir();

        Record([]).Write(dir.Root);

        Assert.DoesNotContain("allowedTools", File.ReadAllText(dir.Combine(AutoTaskRunFolders.RunFile)), StringComparison.Ordinal);
        Assert.Null(AutoTaskRunRecord.Read(dir.Root)!.AllowedTools);
    }

    [Fact]
    public void Alte_run_json_ohne_allowedTools()
    {
        var read = ReadText(Json("null").Replace(",\"allowedTools\":null", "", StringComparison.Ordinal));

        Assert.NotNull(read);
        Assert.Null(read!.AllowedTools);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("\"x\"")]
    [InlineData("[1]")]
    [InlineData("[null]")]
    [InlineData("{}")]
    [InlineData("[\"\\ud800\"]")]
    [InlineData("[\"Read\",\"\\ud800\"]")]
    public void Kaputtes_allowedTools_laesst_den_Lauf_gueltig(string value)
    {
        var read = ReadText(Json(value));

        Assert.NotNull(read);
        Assert.Equal("0000000a", read!.TaskId);
        Assert.Null(read.AllowedTools);
    }

    [Fact]
    public void Zu_viele_Regeln_lassen_den_Lauf_gueltig()
    {
        var many = "[" + string.Join(",", Enumerable.Range(0, AutoTask.MaxRules + 1).Select(i => $"\"Read(/a{i})\"")) + "]";

        var read = ReadText(Json(many));

        Assert.NotNull(read);
        Assert.Null(read!.AllowedTools);
        Assert.Equal(["Read"], ReadText(Json("[\"Read\"]"))!.AllowedTools);
    }

    [Fact]
    public void Started_traegt_die_Regeln()
    {
        var planned = new PlannedRun("0000000a", T0, CatchUp: false, Manual: true);

        Assert.Equal(["Read"], AutoTaskRunPolicy.Started(planned, "20261213-080000", T0, 4242, 1, null, null, ["Read"]).AllowedTools);
        Assert.Null(AutoTaskRunPolicy.Started(planned, "20261213-080000", T0, 4242, 1, null, null, []).AllowedTools);
        Assert.Null(AutoTaskRunPolicy.Started(planned, "20261213-080000", T0, 4242, 1, null).AllowedTools);
    }
}
