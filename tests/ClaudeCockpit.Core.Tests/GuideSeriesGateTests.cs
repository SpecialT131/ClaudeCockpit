// GuideSeriesGateTests.cs – Freigabe einer Folge je Prozess
// Stand: 2026-12-04
using ClaudeCockpit.Core.Guide;

namespace ClaudeCockpit.Core.Tests;

public sealed class GuideSeriesGateTests
{
    [Fact]
    public void Freigabe_erster_gewinnt_Besitzer_darf_erneut()
    {
        var gate = new GuideSeriesGate();
        Assert.Null(gate.Holder);
        Assert.True(gate.TryEnter(GuideOwners.Central));
        Assert.True(gate.TryEnter(GuideOwners.Central));
        Assert.False(gate.TryEnter(GuideOwners.Agents));
        Assert.Equal(GuideOwners.Central, gate.Holder);
        gate.Leave(GuideOwners.Agents);   // ein Fremder gibt nichts frei
        Assert.Equal(GuideOwners.Central, gate.Holder);
        gate.Leave(GuideOwners.Central);
        Assert.Null(gate.Holder);
        gate.Leave(GuideOwners.Central);   // doppeltes Leave schadet nicht
        Assert.Null(gate.Holder);
    }

    [Fact]
    public void Take_nimmt_auch_gegen_einen_Besitzer()
    {
        var gate = new GuideSeriesGate();
        Assert.True(gate.TryEnter(GuideOwners.Main));
        gate.Take(GuideOwners.Agents);
        Assert.Equal(GuideOwners.Agents, gate.Holder);
        Assert.False(gate.TryEnter(GuideOwners.Main));
        gate.Leave(GuideOwners.Main);
        Assert.Equal(GuideOwners.Agents, gate.Holder);
    }

    [Fact]
    public void Besitzer_Namen_sind_fest()
    {
        Assert.Equal("main", GuideOwners.Main);
        Assert.Equal("agents", GuideOwners.Agents);
        Assert.Equal("central", GuideOwners.Central);
    }
}