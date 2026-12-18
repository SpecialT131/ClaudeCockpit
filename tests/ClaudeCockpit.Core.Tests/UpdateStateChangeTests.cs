// UpdateStateChangeTests.cs – UpdateStateChange.Differs: gleicher Stand mit neuer Uhrzeit von lastInstall ist keine Änderung
// Zweck: bei totem Installer entsteht je Lesen ein neues HelperGone mit
//        neuer Uhrzeit; der Dienst darf deshalb nicht jede Minute Changed melden.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateStateChangeTests
{
    private static readonly UpdateVersion V = new(1, 6, 0);
    private static readonly DateTimeOffset T0 = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static UpdateState State(UpdateInstallReason reason = UpdateInstallReason.HelperGone, DateTimeOffset? at = null,
        UpdatePhase phase = UpdatePhase.Ready) =>
        new(phase, LastInstall: new UpdateInstallResult(V, UpdateInstallOutcome.Failed, reason, null, at ?? T0));

    [Fact]
    public void Gleicher_Stand_ist_keine_Aenderung() => Assert.False(UpdateStateChange.Differs(State(), State()));

    [Fact]
    public void Neue_Uhrzeit_bei_gleichem_Ergebnis_ist_keine_Aenderung() =>
        Assert.False(UpdateStateChange.Differs(State(at: T0), State(at: T0.AddMinutes(1))));

    [Fact]
    public void Anderer_Grund_ist_eine_Aenderung() =>
        Assert.True(UpdateStateChange.Differs(State(), State(UpdateInstallReason.SetupFailed, T0.AddMinutes(1))));

    [Fact]
    public void Andere_Phase_ist_eine_Aenderung() =>
        Assert.True(UpdateStateChange.Differs(State(), State(at: T0.AddMinutes(1), phase: UpdatePhase.None)));

    [Fact]
    public void Neues_lastInstall_aus_dem_Nichts_ist_eine_Aenderung() =>
        Assert.True(UpdateStateChange.Differs(UpdateState.Empty, State()));

    [Fact]
    public void Gezeigt_ist_eine_Aenderung()
    {
        var shown = State() with { LastInstall = State().LastInstall! with { Shown = true, At = T0.AddMinutes(1) } };
        Assert.True(UpdateStateChange.Differs(State(), shown));
    }

    [Theory]
    [InlineData(4711, 1000, true)]
    [InlineData(4711, 1900, true)]
    [InlineData(4711, 2001, false)]
    [InlineData(4712, 1000, false)]
    public void Prozess_ist_gleich_bei_gleicher_Pid_und_Startzeit_auf_1_s(int pid, long started, bool same) =>
        Assert.Equal(same, new UpdateProcessRef(4711, 1000).IsSame(pid, started));
}
