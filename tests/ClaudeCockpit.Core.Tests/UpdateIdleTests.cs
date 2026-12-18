// UpdateIdleTests.cs – Ruhe-Regel 9.5 der Update-Funktion (UpdateIdleRule, UpdateIdleWatch)
// Zweck: je Bedingung, die das Ruhen verhindert, eine Zeile; Ruhe muss 60 s ohne
//        Unterbrechung halten.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateIdleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static CockpitStatus Session(string state = CockpitStates.Idle, bool? promptEmpty = true, int running = 0,
                                         int waiting = 0, string? waitingFor = null, int background = 0, long? lastInput = null) =>
        new(CockpitStatusKinds.Session, 4711, 1795131913123, 1, null, null, null, null, state, waitingFor, null, null, null,
            null, null, new StatusAgents(running, waiting), background, null, null, Now, LastInput: lastInput, PromptEmpty: promptEmpty);

    private static bool Quiet(params CockpitStatus[] living) => UpdateIdleRule.IsQuiet(living, Now);

    [Fact]
    public void Ruhig_wenn_alles_ruht() => Assert.True(Quiet(Session(), Session(CockpitStates.Done)));

    [Fact]
    public void Ohne_Cockpits_ist_ruhig() => Assert.True(Quiet());

    [Fact] public void Working_verhindert_Ruhe() => Assert.False(Quiet(Session(CockpitStates.Working)));
    [Fact] public void Waiting_verhindert_Ruhe() => Assert.False(Quiet(Session(CockpitStates.Waiting)));
    [Fact] public void Agent_laeuft_verhindert_Ruhe() => Assert.False(Quiet(Session(running: 1)));
    [Fact] public void Agent_wartet_verhindert_Ruhe() => Assert.False(Quiet(Session(waiting: 1)));
    [Fact] public void WaitingFor_verhindert_Ruhe() => Assert.False(Quiet(Session(waitingFor: "permission")));
    [Fact] public void PromptEmpty_false_verhindert_Ruhe() => Assert.False(Quiet(Session(promptEmpty: false)));
    [Fact] public void PromptEmpty_fehlt_verhindert_Ruhe() => Assert.False(Quiet(Session(promptEmpty: null)));

    [Fact]
    public void Eingabe_weit_in_der_Zukunft_wird_ignoriert()
    {
        // Uhr zurückgestellt oder fehlerhafter Wert: hielte sonst „Ruhe“ dauerhaft auf.
        Assert.True(Quiet(Session(lastInput: Now.AddHours(3).ToUnixTimeMilliseconds())));
        Assert.True(Quiet(Session(lastInput: long.MaxValue)));
        Assert.True(Quiet(Session(lastInput: Now.AddMinutes(10).ToUnixTimeMilliseconds())));
        // Innerhalb der Toleranz (Uhrabweichung von wenigen Minuten) zählt es als jüngste Eingabe.
        Assert.False(Quiet(Session(lastInput: Now.AddMinutes(4).ToUnixTimeMilliseconds())));
    }

    [Fact]
    public void Eingabe_vor_1_min_in_der_Zentrale_verhindert_Ruhe()
    {
        var central = CentralHandoff.OwnStatus(8, 1795131900000, 5, Now,
                                               lastInput: Now.AddMinutes(-1).ToUnixTimeMilliseconds());
        Assert.False(Quiet(Session(), central));
    }

    [Fact]
    public void Eingabe_vor_1_min_in_einem_Cockpit_verhindert_Ruhe() =>
        Assert.False(Quiet(Session(lastInput: Now.AddMinutes(-1).ToUnixTimeMilliseconds())));

    [Fact]
    public void Ruhig_mit_alter_Eingabe() =>
        Assert.True(Quiet(Session(lastInput: Now.AddMinutes(-3).ToUnixTimeMilliseconds()),
                          CentralHandoff.OwnStatus(8, 1795131900000, 5, Now, lastInput: Now.AddMinutes(-2).ToUnixTimeMilliseconds())));

    [Fact]
    public void Zentrale_ohne_Eingabe_ist_ruhig() => Assert.True(Quiet(CentralHandoff.OwnStatus(8, 1795131900000, 5, Now)));

    [Fact]
    public void Beendete_Sitzung_ohne_promptEmpty_ist_ruhig() =>
        Assert.True(Quiet(Session(CockpitStates.Ended, promptEmpty: null, running: 1, waitingFor: "x")));

    [Fact]
    public void Beendete_Sitzung_mit_junger_Eingabe_ist_nicht_ruhig() =>
        Assert.False(Quiet(Session(CockpitStates.Ended, promptEmpty: null, lastInput: Now.AddSeconds(-5).ToUnixTimeMilliseconds())));

    [Fact]
    public void Hintergrund_zaehlt_nicht() => Assert.True(Quiet(Session(background: 3)));

    [Fact]
    public void Feuert_nach_60_s_ohne_Unterbrechung()
    {
        var watch = new UpdateIdleWatch();
        Assert.False(watch.Observe(true, Now));
        Assert.False(watch.Observe(true, Now.AddSeconds(59)));
        Assert.True(watch.Observe(true, Now.AddSeconds(60)));
    }

    [Fact]
    public void Unterbrechung_beginnt_neu()
    {
        var watch = new UpdateIdleWatch();
        watch.Observe(true, Now);
        Assert.False(watch.Observe(false, Now.AddSeconds(50)));
        Assert.False(watch.Observe(true, Now.AddSeconds(55)));
        Assert.False(watch.Observe(true, Now.AddSeconds(114)));
        Assert.True(watch.Observe(true, Now.AddSeconds(115)));
    }
}
