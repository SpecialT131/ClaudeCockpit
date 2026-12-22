// SessionSwitchMessagesTests.cs – Bridge-Nachrichten des Sitzungswechsels (Host ↔ Hauptseite)
// Zweck: session-switch-report und session-switch-action (Seite → Host, streng),
//        session-switch und session-switch-run (Host → Seite, genau die Felder des Vertrags, nie Ordner, Dateiname oder
//        Bericht); beide Seite → Host-Typen nehmen nur die Hauptseite an (alle anderen Fenster verwerfen sie).
// Stand: 2026-12-22
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.SessionSwitch;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionSwitchMessagesTests
{
    private static WebMessage? P(string json) => WebMessageParser.Parse(json);

    [Fact]
    public void Report_gültig()
    {
        Assert.Equal(new SessionSwitchReportMessage(3, "ok"), P("""{"type":"session-switch-report","id":3,"result":"ok"}"""));
        Assert.Equal(new SessionSwitchReportMessage(9_000_000_000, "page-slow"),
            P("""{"type":"session-switch-report","id":9000000000,"result":"page-slow"}"""));
        foreach (var code in SessionSwitchResults.All)
            Assert.Equal(new SessionSwitchReportMessage(1, code), P($$"""{"type":"session-switch-report","id":1,"result":"{{code}}"}"""));
        Assert.Equal(16, SessionSwitchResults.All.Count);
    }

    [Theory]
    [InlineData("""{"type":"session-switch-report","id":0,"result":"ok"}""")]
    [InlineData("""{"type":"session-switch-report","id":-1,"result":"ok"}""")]
    [InlineData("""{"type":"session-switch-report","id":1.5,"result":"ok"}""")]
    [InlineData("""{"type":"session-switch-report","id":"12","result":"ok"}""")]
    [InlineData("""{"type":"session-switch-report","result":"ok"}""")]
    [InlineData("""{"type":"session-switch-report","id":1,"result":"weiter"}""")]
    [InlineData("""{"type":"session-switch-report","id":1,"result":""}""")]
    [InlineData("""{"type":"session-switch-report","id":1,"result":"SENT"}""")]
    [InlineData("""{"type":"session-switch-report","id":1}""")]
    [InlineData("""{"type":"session-switch-report","id":1,"result":5}""")]
    public void Report_ungültig(string json) => Assert.Null(P(json));

    [Fact]
    public void Action_gültig()
    {
        Assert.Equal(new SessionSwitchActionMessage("now", null, null, null), P("""{"type":"session-switch-action","action":"now"}"""));
        Assert.Equal(new SessionSwitchActionMessage("cancel", null, null, null), P("""{"type":"session-switch-action","action":"cancel"}"""));
        Assert.Equal(new SessionSwitchActionMessage("resume", null, null, null), P("""{"type":"session-switch-action","action":"resume"}"""));
        Assert.Equal(new SessionSwitchActionMessage("set", true, false, null),
            P("""{"type":"session-switch-action","action":"set","auto":true,"ownRoutine":false}"""));
        Assert.Equal(new SessionSwitchActionMessage("popup", null, null, true), P("""{"type":"session-switch-action","action":"popup","open":true}"""));
        Assert.Equal(new SessionSwitchActionMessage("popup", null, null, false), P("""{"type":"session-switch-action","action":"popup","open":false}"""));
    }

    [Fact]
    public void Set_mit_routine()
    {
        Assert.Equal(new SessionSwitchActionMessage("set", false, false, null, true),
            P("""{"type":"session-switch-action","action":"set","auto":false,"ownRoutine":false,"routine":true}"""));
        Assert.Equal(new SessionSwitchActionMessage("set", true, false, null, false),
            P("""{"type":"session-switch-action","action":"set","auto":true,"ownRoutine":false,"routine":false}"""));
    }

    [Fact]
    public void Set_ohne_routine_bleibt_gültig()
    {
        var m = Assert.IsType<SessionSwitchActionMessage>(P("""{"type":"session-switch-action","action":"set","auto":true,"ownRoutine":false}"""));
        Assert.Null(m.Routine);
    }

    [Theory]
    [InlineData("""{"type":"session-switch-action","action":"set","auto":true,"ownRoutine":false,"routine":"true"}""")]
    [InlineData("""{"type":"session-switch-action","action":"set","auto":true,"ownRoutine":false,"routine":1}""")]
    [InlineData("""{"type":"session-switch-action","action":"set","auto":true,"ownRoutine":false,"routine":null}""")]
    public void Set_routine_vom_falschen_Typ_ungültig(string json) => Assert.Null(P(json));

    [Theory]
    [InlineData("""{"type":"session-switch-action","action":"set","auto":true}""")]
    [InlineData("""{"type":"session-switch-action","action":"set","ownRoutine":true}""")]
    [InlineData("""{"type":"session-switch-action","action":"set","auto":"true","ownRoutine":true}""")]
    [InlineData("""{"type":"session-switch-action","action":"set","auto":true,"ownRoutine":1}""")]
    [InlineData("""{"type":"session-switch-action","action":"popup"}""")]
    [InlineData("""{"type":"session-switch-action","action":"popup","open":"true"}""")]
    [InlineData("""{"type":"session-switch-action","action":"delete"}""")]
    [InlineData("""{"type":"session-switch-action","action":"Now"}""")]
    [InlineData("""{"type":"session-switch-action"}""")]
    public void Action_ungültig(string json) => Assert.Null(P(json));

    [Fact]
    public void Zustand_als_JSON()
    {
        var view = new SessionSwitchView(7, SessionSwitchState.Waiting,
            [new SessionSwitchReason("background", 2), new SessionSwitchReason("interval", null, DateTimeOffset.FromUnixTimeMilliseconds(1765400000000))],
            null, null, 1, 3, null, [new SessionSwitchReason("no-mark")], "marked", 40.6, null, null);
        var settings = Settings(listed: true, auto: true, ownRoutine: true, projectsValid: true, prompt: "weiter");
        Assert.Equal(
            """{"type":"session-switch","state":"waiting","reasons":[{"code":"background","count":2},{"code":"interval","until":1765400000000}],"step":null,"runId":null,"auto":true,"ownRoutine":true,"listed":true,"projectsValid":true,"report":"marked","percent":41,"count":1,"maxInRow":3,"countdownEndsAt":null,"now":[{"code":"no-mark"}],"pause":null,"prompt":"weiter","loader":null,"routine":false,"routineActive":false,"notes":[]}""",
            HostMessages.SessionSwitch(view, settings, null, []));

        var paused = new SessionSwitchView(8, SessionSwitchState.Paused, [], 5, 12, 3, 3, DateTimeOffset.FromUnixTimeMilliseconds(1765400005000), [],
            "none", null, "failed-no-submit", 5);
        var json = JsonDocument.Parse(HostMessages.SessionSwitch(paused, Settings(false, false, false, false, "x"), "user", [])).RootElement;
        Assert.Equal("paused", json.GetProperty("state").GetString());
        Assert.Equal(5, json.GetProperty("step").GetInt32());
        Assert.Equal(12, json.GetProperty("runId").GetInt64());
        Assert.Equal(1765400005000, json.GetProperty("countdownEndsAt").GetInt64());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("percent").ValueKind);
        Assert.Equal("failed-no-submit", json.GetProperty("pause").GetProperty("code").GetString());
        Assert.Equal(5, json.GetProperty("pause").GetProperty("step").GetInt32());
        Assert.Equal("user", json.GetProperty("loader").GetString());
        Assert.False(json.TryGetProperty("version", out _));
        Assert.False(json.TryGetProperty("folder", out _));

        // Pause ohne Schritt: nur der Code
        var noStep = new SessionSwitchView(9, SessionSwitchState.Paused, [], null, null, 0, 3, null, [], "none", null, "cancelled", null);
        Assert.Contains("\"pause\":{\"code\":\"cancelled\"}", HostMessages.SessionSwitch(noStep, Settings(true, true, false, true, "x"), null, []));

        foreach (var (state, code) in new[]
                 {
                     (SessionSwitchState.Off, "off"), (SessionSwitchState.Unavailable, "unavailable"),
                     (SessionSwitchState.WaitingReport, "waiting-report"), (SessionSwitchState.Waiting, "waiting"),
                     (SessionSwitchState.Countdown, "countdown"), (SessionSwitchState.Switching, "switching"), (SessionSwitchState.Paused, "paused"),
                 })
        {
            var v = view with { State = state };
            Assert.Equal(code, JsonDocument.Parse(HostMessages.SessionSwitch(v, settings, null, [])).RootElement.GetProperty("state").GetString());
        }
    }

    [Fact]
    public void Zustand_mit_routine_und_notes()
    {
        var view = new SessionSwitchView(1, SessionSwitchState.Off, [], null, null, 0, 3, null, [], "none", null, null, null);
        var settings = Settings(true, false, false, true, "x") with { Routine = true, RoutineActive = true };
        var json = JsonDocument.Parse(HostMessages.SessionSwitch(view, settings, null, ["routine-double", "cli-old"])).RootElement;
        Assert.True(json.GetProperty("routine").GetBoolean());
        Assert.True(json.GetProperty("routineActive").GetBoolean());
        Assert.Equal(["routine-double", "cli-old"], json.GetProperty("notes").EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    [Fact]
    public void Lauf_als_JSON()
    {
        Assert.Equal("""{"type":"session-switch-run","run":"prompt","id":3,"text":"weiter","settleMs":1000}""",
            HostMessages.SessionSwitchRun(new SessionSwitchRun(3, "prompt", "weiter", 1000)));
        Assert.Equal("""{"type":"session-switch-run","run":"clear","id":4,"text":null,"settleMs":null}""",
            HostMessages.SessionSwitchRun(new SessionSwitchRun(4, "clear", null, null)));
    }

    [Fact]
    public void Nur_Hauptseite()
    {
        var names = typeof(WebMessage).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract)
            .Select(t => WebMessageParser.TypeName((WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)))
            .ToHashSet();
        Assert.Equal(146, names.Count);
        Assert.Contains("session-switch-report", names);
        Assert.Contains("session-switch-action", names);

        WebMessage[] messages = [new SessionSwitchReportMessage(1, "ok"), new SessionSwitchActionMessage("now", null, null, null)];
        foreach (var message in messages)
        {
            Assert.False(AgentWindowMessages.Accepts(message, out _));
            Assert.False(ArchiveWindowMessages.Accepts(message, out _));
            Assert.False(ArtifactWindowMessages.Accepts(message));
            Assert.False(CentralMessages.Accepts(message, out _));
            Assert.False(PreviewWindowMessages.Accepts(message, "t1", out _));
            Assert.False(TasksWindowMessages.Accepts(message, out _));
            Assert.False(UsageWindowMessages.Accepts(message, out _));
        }
    }

    private static SessionSwitchSettings Settings(bool listed, bool auto, bool ownRoutine, bool projectsValid, string prompt) =>
        new(listed, auto, ownRoutine, false, "ordner-nie-senden", prompt, 3, 30, 10, 5, 30, true, projectsValid);
}
