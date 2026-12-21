// Zweck: Rundreise, Umgang mit kaputten Dateien, Obergrenze von zehn Sitzungen.
// Stand: 2026-12-21
using System.Text;
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverStateTests
{
    private static HandoverSessionState S(string id, long cycle, bool waitLow = false) => new(id, cycle, ["a", "b"], null, null, waitLow);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HandoverState_Rundreise(bool waitLow)
    {
        var state = HandoverState.Empty
            .With(new HandoverSessionState("s-ä", 5, ["x"], @"C:\P\.cockpit\handover\b.md", 99, waitLow))
            .With(S("s2", 6, waitLow));
        var back = HandoverState.TryParse(state.ToJson());
        Assert.Equal(state.ToJson(), back.ToJson());
        Assert.Equal(waitLow, back.For("s-ä")!.WaitLow);
        Assert.Equal(["x"], back.For("s-ä")!.Asked);
        Assert.Equal(99, back.For("s-ä")!.LastLineMs);
        Assert.Null(back.For("s2")!.ReportPath);
        Assert.Null(back.For("fehlt"));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"sessions\":3}")]
    [InlineData("")]
    public void Kaputter_Zustand_gilt_als_leer(string json) =>
        Assert.Empty(HandoverState.TryParse(Encoding.UTF8.GetBytes(json)).Sessions);

    [Fact]
    public void Höchstens_zehn_Sitzungen()
    {
        var state = HandoverState.Empty;
        for (var i = 1; i <= 11; i++) state = state.With(S("s" + i, i));
        Assert.Equal(HandoverState.MaxSessions, state.Sessions.Count);
        Assert.Null(state.For("s1"));
        Assert.NotNull(state.For("s2"));
    }

    [Fact]
    public void Höchstens_zehn_Sitzungen_behält_die_geschriebene()
    {
        var state = HandoverState.Empty;
        for (var i = 1; i <= 10; i++) state = state.With(S("s" + i, i));
        state = state.With(S("neu", 0));
        Assert.Equal(10, state.Sessions.Count);
        Assert.NotNull(state.For("neu"));
        Assert.Null(state.For("s1"));
    }

    [Fact]
    public void With_ersetzt_dieselbe_Sitzung()
    {
        var state = HandoverState.Empty.With(S("s1", 1)).With(S("s1", 9, true));
        Assert.Single(state.Sessions);
        Assert.Equal(9, state.For("s1")!.CycleStartMs);
    }
}
