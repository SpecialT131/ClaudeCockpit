// UltracodeFieldTests.cs – Feld ultracode auf dem Weg vom Cockpit zur Zentrale
// Zweck: Statusdatei (nur true, sonst fehlt das Feld; alte Dateien bleiben lesbar), Schnappschuss, Zeile der Zentrale und
//        die Nachrichten session-state und central-state.
// Stand: 2026-12-22
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Text;
using static ClaudeCockpit.Core.Tests.SnapshotBuilder;

namespace ClaudeCockpit.Core.Tests;

public sealed class UltracodeFieldTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private const string Id = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e";

    private static CockpitStatus Bare(string state = CockpitStates.Idle) => new(
        CockpitStatusKinds.Session, 4711, 1795131913123, 1, @"C:\proj", null, Id, null, state, null, null, null,
        "Opus 5.6", "xhigh", null, null, 0, null, null, Now);

    private static CockpitStatusFacts Facts(bool? ultracode) => new(
        Pid: 4711, Started: 1795131913123, Hwnd: 1, Cwd: @"C:\proj", SessionId: Id, ProjectDir: null, Title: null,
        Main: MainState.Idle, ClaudeEnded: false, Attention: NoAttention, ProgramWaitKind: null, Since: null, Seen: null,
        Session: new SessionStateDto("Opus 5.6", "claude-opus-5-6", "xhigh", "default", true, null, "ok", 1, ultracode),
        Usage: null, Tracker: Snapshot(), EndHint: null, ClaudePid: 4712, Now: Now);

    [Fact]
    public void Statusdatei_nennt_Ultracode_nur_wenn_an()
    {
        Assert.DoesNotContain("ultracode", JsonSerializer.Serialize(Bare(), Json.Web), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"ultracode\":true", JsonSerializer.Serialize(Bare() with { Ultracode = true }, Json.Web));

        Assert.True(CockpitStatusSnapshot.From(Facts(true)).Ultracode);
        Assert.Null(CockpitStatusSnapshot.From(Facts(false)).Ultracode);
        Assert.Null(CockpitStatusSnapshot.From(Facts(null)).Ultracode);
    }

    [Fact]
    public void Statusdatei_mit_und_ohne_Feld_lesbar()
    {
        var on = Bare() with { Ultracode = true };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(_tmp.Root, on));
        Assert.Equal(on, Assert.Single(CockpitStatusStore.ReadAll(_tmp.Root, (_, _) => true, deleteDead: false)));

        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(_tmp.Root, Bare()));
        Assert.Null(Assert.Single(CockpitStatusStore.ReadAll(_tmp.Root, (_, _) => true, deleteDead: false)).Ultracode);
    }

    [Fact]
    public void Zeile_der_Zentrale_traegt_Ultracode_nur_beim_lebenden_Cockpit()
    {
        Assert.True(Assert.Single(CentralSessions.Merge([Bare() with { Ultracode = true }], [], [])).Ultracode);
        Assert.False(Assert.Single(CentralSessions.Merge([Bare()], [], [])).Ultracode);
        Assert.All(CentralSessions.Merge([Bare(CockpitStates.Ended) with { Ultracode = true }], [], []), r => Assert.False(r.Ultracode));
    }

    [Fact]
    public void Nachrichten_nennen_Ultracode_nach_dem_Effort()
    {
        var state = new SessionStateDto("Opus 5.6", "claude-opus-5-6", "xhigh", "default", true, null, "ok", 3);
        Assert.Contains("\"effort\":\"xhigh\",\"ultracode\":null,", HostMessages.SessionState(state));
        Assert.Contains("\"effort\":\"xhigh\",\"ultracode\":true,", HostMessages.SessionState(state with { Ultracode = true }));
        Assert.Contains("\"effort\":\"xhigh\",\"ultracode\":false,", HostMessages.SessionState(state with { Ultracode = false }));

        var row = Assert.Single(CentralSessions.Merge([Bare() with { Ultracode = true }], [], []));
        var json = HostMessages.CentralState(new CentralStateView("1.10.0", [new CentralRowView(row, OpenKind.InCockpit)], [], [], true, null, null,
            CentralAgentsStates.Pending, null));
        Assert.Contains("\"effort\":\"xhigh\",\"ultracode\":true,", json);
    }
}
