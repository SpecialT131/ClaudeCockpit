// UpdateWaitRulesTests.cs – Schritt des Wartenden (UpdateWaitRules.Next)
// Zweck: alle Zweige der Tabelle.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateWaitRulesTests
{
    [Theory]
    [InlineData(UpdatePhase.None, false, false, 0, UpdateWaitStep.None)]
    [InlineData(UpdatePhase.Ready, false, true, 0, UpdateWaitStep.None)]
    [InlineData(UpdatePhase.Installing, false, false, 2, UpdateWaitStep.None)]
    [InlineData(UpdatePhase.Ready, true, false, 0, UpdateWaitStep.Release)]
    [InlineData(UpdatePhase.Installing, true, true, 0, UpdateWaitStep.Release)]
    [InlineData(UpdatePhase.WaitingIdle, false, false, 0, UpdateWaitStep.Acquire)]
    [InlineData(UpdatePhase.WaitingIdle, false, true, 0, UpdateWaitStep.Acquire)]
    [InlineData(UpdatePhase.WaitingIdle, true, true, 0, UpdateWaitStep.ResetToReady)]
    [InlineData(UpdatePhase.WaitingIdle, true, true, 1, UpdateWaitStep.Evaluate)]
    [InlineData(UpdatePhase.WaitingIdle, true, false, 0, UpdateWaitStep.Evaluate)]
    [InlineData(UpdatePhase.WaitingIdle, true, false, 3, UpdateWaitStep.Evaluate)]
    public void Tabelle(UpdatePhase phase, bool holding, bool starting, int otherLiving, UpdateWaitStep expected) =>
        Assert.Equal(expected, UpdateWaitRules.Next(phase, holding, starting, otherLiving));

    [Fact]
    public void Werte()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), UpdateWaitRules.Tick);
        Assert.Equal(TimeSpan.FromSeconds(30), UpdateWaitRules.StartWindow);
    }

    [Fact]
    public void Vorgefundenes_WaitingIdle_gilt_als_Rest_eigener_Klick_nicht()
    {
        // Start mit „bereit“, eigener Klick nach 5 s: bleibt eigen, auch im Startfenster.
        var inherited = UpdateWaitRules.NextInherited(false, true, UpdatePhase.Ready);
        Assert.False(inherited);
        inherited = UpdateWaitRules.NextInherited(inherited, false, UpdatePhase.WaitingIdle);
        Assert.False(inherited);
        // Start mit vorgefundenem waitingIdle: Rest, bis die Phase wechselt.
        inherited = UpdateWaitRules.NextInherited(false, true, UpdatePhase.WaitingIdle);
        Assert.True(inherited);
        Assert.True(UpdateWaitRules.NextInherited(inherited, false, UpdatePhase.WaitingIdle));
        // Wechsel weg und später neuer Klick: nicht mehr Rest.
        inherited = UpdateWaitRules.NextInherited(inherited, false, UpdatePhase.Ready);
        Assert.False(inherited);
        Assert.False(UpdateWaitRules.NextInherited(inherited, false, UpdatePhase.WaitingIdle));
    }
}
