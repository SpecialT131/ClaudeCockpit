// CentralBadgeTests.cs
// Zweck: ohne Wartende
//        kein Abzeichen, sonst orange mit der Zahl (ab 10 „9+“) und einem Text für Bildschirmleser mit der genauen Zahl;
//        gezählt wird jede Zeile mit Zustand waiting, gleich aus welcher Quelle (Cockpit, Terminal, Hintergrund).
// Stand: 2026-11-26
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Notifications;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralBadgeTests
{
    private static int s_next;

    private static CentralSessionRow Row(string state, CentralSource source = CentralSource.Cockpit) => new(
        SessionId: Guid.NewGuid().ToString("D"), Source: source, Cwd: $@"C:\proj{Interlocked.Increment(ref s_next)}",
        ProjectDir: null, Title: null, State: state, WaitingFor: state == CockpitStates.Waiting ? "permission" : null,
        LastActivity: null, Pid: null, Hwnd: null, Context: null, Model: null, Effort: null, BackgroundId: null, EndHint: null);

    private static IReadOnlyList<CentralSessionRow> Waiting(int count, params CentralSessionRow[] others) =>
        [.. Enumerable.Range(0, count).Select(_ => Row(CockpitStates.Waiting)), .. others];

    [Fact]
    public void Ohne_Wartende_kein_Abzeichen()
    {
        Assert.Null(CentralBadge.From([]));
        Assert.Null(CentralBadge.From(
        [
            Row(CockpitStates.Working), Row(CockpitStates.Done), Row(CockpitStates.Idle), Row(CockpitStates.Ended),
            Row("blocked"), Row("Waiting"), Row(" waiting"), Row(""),   // nur der genaue Wert zählt
        ]));
    }

    [Fact]
    public void Zahl_der_wartenden_Zeilen_in_orange()
    {
        Assert.Equal(new BadgeModel(BadgeColor.Yellow, "1", "1 Sitzung wartet auf dich"),
                     CentralBadge.From(Waiting(1, Row(CockpitStates.Working), Row(CockpitStates.Done))));
        Assert.Equal(new BadgeModel(BadgeColor.Yellow, "3", "3 Sitzungen warten auf dich"),
                     CentralBadge.From(Waiting(3, Row(CockpitStates.Idle))));
        Assert.Equal("3", CentralBadge.From(
        [
            Row(CockpitStates.Waiting), Row(CockpitStates.Waiting, CentralSource.Terminal),
            Row(CockpitStates.Waiting, CentralSource.Background), Row(CockpitStates.Ended, CentralSource.Past),
        ])?.Text);
    }

    [Theory]
    [InlineData(9, "9", "9 Sitzungen warten auf dich")]
    [InlineData(10, "9+", "10 Sitzungen warten auf dich")]
    [InlineData(25, "9+", "25 Sitzungen warten auf dich")]
    public void Ab_zehn_steht_9plus_der_Text_nennt_die_genaue_Zahl(int count, string text, string description)
    {
        Assert.Equal(new BadgeModel(BadgeColor.Yellow, text, description), CentralBadge.From(Waiting(count)));
    }

    [Fact]
    public void Ohne_Liste_wirft()
    {
        Assert.Throws<ArgumentNullException>(() => CentralBadge.From(null!));
    }
}
