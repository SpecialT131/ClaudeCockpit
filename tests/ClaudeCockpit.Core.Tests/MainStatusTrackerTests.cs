// MainStatusTrackerTests.cs – Zustand der Hauptsitzung (ruht / arbeitet / wartet, Fortschritt) aus Hooks und OSC 7501
// Zweck: Ohne OSC folgen die Hooks (MainWorking, Freigabe der Hauptsitzung); mit
//        OSC zählt die letzte Meldung der Wurzel, eine Freigabe der Hooks nur, wenn sie jünger ist (Since > Zeit der
//        Meldung). Ein wartender Agent macht „wartet“, ein laufender „arbeitet“. Fortschritt nur bei OSC working mit
//        progress; clear und Reset setzen OSC auf „unbekannt“; Meldungen mit id und ungültige Meldungen ändern nichts.
//        Zeiten relativ zu SnapshotBuilder.T0 (At), dieselbe Uhr wie AttentionItem.Since.
//        TitleWorking (Zeichen „✻ “ im Fenstertitel) nur mit OSC working, nicht ohne OSC und nicht bei nur einem Agenten.
//        Eine wartende Hintergrund-Sitzung (AgentId „bg:…“) macht „wartet“ wie ein Agent.
// Stand: 2026-11-07
using ClaudeCockpit.Core.Session;
using static ClaudeCockpit.Core.Tests.SnapshotBuilder;

namespace ClaudeCockpit.Core.Tests;

public sealed class MainStatusTrackerTests
{
    private readonly MainStatusTracker _tracker = new();

    private void Osc(string data, double seconds) => _tracker.OnProgramStatus(ProgramStatus.Parse(data), At(seconds));

    private static MainStatus S(MainState state, int? progress = null, bool active = false, bool working = false) =>
        new(state, progress, active, working);

    [Fact]
    public void Ohne_OSC_folgt_den_Hooks()
    {
        Assert.Equal(S(MainState.Idle), _tracker.Compute(false, NoAttention, 0));
        Assert.Equal(S(MainState.Working, working: true), _tracker.Compute(true, NoAttention, 0));
        Assert.Equal(S(MainState.Waiting), _tracker.Compute(false, Attention(Waiting(null)), 0));
        Assert.Equal(S(MainState.Waiting, working: true), _tracker.Compute(true, Attention(Waiting(null, kind: "question", since: At(-30))), 0));
    }

    [Fact]
    public void Laufender_Agent_macht_grün()
    {
        Assert.Equal(S(MainState.Working), _tracker.Compute(false, NoAttention, 1));

        Osc("state=done:app=claude-code", 1);
        Assert.Equal(S(MainState.Working, active: true), _tracker.Compute(false, NoAttention, 2));
        Assert.Equal(S(MainState.Idle, active: true), _tracker.Compute(false, NoAttention, 0));

        Osc("state=error:app=claude-code", 2);
        Assert.Equal(S(MainState.Working, active: true), _tracker.Compute(false, NoAttention, 1));
        Assert.Equal(S(MainState.Idle, active: true), _tracker.Compute(true, NoAttention, 0));
    }

    [Fact]
    public void Laufender_Agent_ist_nicht_Claude_selbst()
    {
        // Hauptsitzung ruht, ein Agent läuft: Zustand arbeitet, aber Claude selbst arbeitet nicht.
        var plain = _tracker.Compute(false, NoAttention, 1);
        Assert.Equal(MainState.Working, plain.State);
        Assert.False(plain.MainWorking);
        Assert.True(_tracker.Compute(true, NoAttention, 0).MainWorking);

        Osc("state=done:app=claude-code", 0);
        var osc = _tracker.Compute(false, NoAttention, 1);
        Assert.Equal(MainState.Working, osc.State);
        Assert.False(osc.MainWorking);
    }

    [Fact]
    public void Wartender_Agent_macht_orange()
    {
        var agentWaits = Attention(Waiting("a1", since: At(5)));
        Assert.Equal(S(MainState.Waiting), _tracker.Compute(false, agentWaits, 0));

        // Auch eine jüngere Meldung working der Hauptsitzung hebt das Warten eines Agenten nicht auf.
        Osc("state=working:app=claude-code", 10);
        Assert.Equal(S(MainState.Waiting, active: true, working: true), _tracker.Compute(true, agentWaits, 1));
        Assert.Equal(S(MainState.Waiting, active: true, working: true),
                     _tracker.Compute(false, Attention(Waiting(null, since: At(1)), Waiting("a1", since: At(5))), 0));
        Assert.Equal(S(MainState.Working, active: true, working: true), _tracker.Compute(false, NoAttention, 1));
    }

    [Fact]
    public void Wartende_Hintergrund_Sitzung_macht_orange()
    {
        var background = Attention(Waiting("bg:e111df78", name: "Hintergrund-Sitzung e111df78", since: At(5)));
        Assert.Equal(S(MainState.Waiting), _tracker.Compute(false, background, 0));

        // Auch nach Claudes Meldung „fertig“ der Hauptsitzung bleibt sie orange; Claude selbst arbeitet nicht.
        Osc("state=done:app=claude-code", 10);
        Assert.Equal(S(MainState.Waiting, active: true), _tracker.Compute(false, background, 0));
    }

    [Fact]
    public void Nach_Ja_im_Dialog_sofort_grün()
    {
        var permission = Attention(Waiting(null, tool: "Write", summary: "x", since: At(0)));

        Osc("state=working:app=claude-code", -2);
        Assert.Equal(S(MainState.Waiting, active: true, working: true), _tracker.Compute(true, permission, 0));
        Osc("state=blocked:app=claude-code:kind=permission:msg=YXBwcm92ZSBXcml0ZTogeA==", 0.1);
        Assert.Equal(S(MainState.Waiting, active: true), _tracker.Compute(true, permission, 0));

        // „Ja“: Claude meldet sofort working; die Hooks halten die Freigabe bis zum Ende des Werkzeugs.
        Osc("state=working:app=claude-code", 3);
        Assert.Equal(S(MainState.Working, active: true, working: true), _tracker.Compute(true, permission, 0));
    }

    [Fact]
    public void Esc_im_Dialog_sofort_grau()
    {
        var permission = Attention(Waiting(null, since: At(0)));
        Osc("state=blocked:app=claude-code:kind=permission", 0.1);
        Assert.Equal(S(MainState.Waiting, active: true), _tracker.Compute(true, permission, 0));

        // Esc: Claude meldet idle; die Hooks sagen weiter „arbeitet“ und „wartet“ (kein Hook für Esc).
        Osc("state=idle:app=claude-code", 2.2);
        Assert.Equal(S(MainState.Idle, active: true), _tracker.Compute(true, permission, 0));
    }

    [Fact]
    public void Neue_Freigabe_nach_letzter_Meldung_gilt()
    {
        Osc("state=working:app=claude-code", 0);

        // Gleich alt: Die Meldung gilt (nur eine jüngere Freigabe zählt).
        Assert.Equal(S(MainState.Working, active: true, working: true), _tracker.Compute(true, Attention(Waiting(null, since: At(0))), 0));
        Assert.Equal(S(MainState.Waiting, active: true, working: true), _tracker.Compute(true, Attention(Waiting(null, since: At(1))), 0));
        Assert.Equal(S(MainState.Waiting, active: true, working: true), _tracker.Compute(false, Attention(Waiting(null, since: At(1))), 0));

        // Mehrere Freigaben der Hauptsitzung: Die jüngste zählt, gleich in welcher Reihenfolge.
        Assert.Equal(S(MainState.Waiting, active: true, working: true),
                     _tracker.Compute(true, Attention(Waiting(null, since: At(1)),
                                                      Waiting(null, kind: "question", since: At(-5))), 0));

        // Nach einer Meldung idle gilt dasselbe: Eine jüngere Freigabe macht „wartet“.
        Osc("state=idle:app=claude-code", 2);
        Assert.Equal(S(MainState.Idle, active: true), _tracker.Compute(false, Attention(Waiting(null, since: At(1))), 0));
        Assert.Equal(S(MainState.Waiting, active: true), _tracker.Compute(false, Attention(Waiting(null, since: At(3))), 0));
    }

    [Fact]
    public void Fortschritt_nur_bei_working_mit_progress()
    {
        Assert.Null(_tracker.Compute(true, NoAttention, 0).Progress);

        Osc("state=working:app=claude-code:progress=40", 0);
        Assert.Equal(S(MainState.Working, 40, true, true), _tracker.Compute(true, NoAttention, 0));
        Assert.Equal(S(MainState.Working, 40, true, true), _tracker.Compute(false, NoAttention, 2));

        // Ein wartender Agent macht orange; der Fortschritt der Hauptsitzung bleibt.
        Assert.Equal(S(MainState.Waiting, 40, true, true), _tracker.Compute(true, Attention(Waiting("a1", since: At(1))), 1));
        // Eine jüngere Freigabe der Hauptsitzung überholt die Meldung: kein Fortschritt.
        Assert.Equal(S(MainState.Waiting, null, true, true), _tracker.Compute(true, Attention(Waiting(null, since: At(1))), 0));

        Osc("state=working:app=claude-code", 2);
        Assert.Equal(S(MainState.Working, null, true, true), _tracker.Compute(true, NoAttention, 0));
        Osc("state=blocked:app=claude-code:kind=question:progress=40", 3);
        Assert.Equal(S(MainState.Waiting, null, true), _tracker.Compute(true, NoAttention, 0));
        Osc("state=done:app=claude-code:progress=100", 4);
        Assert.Equal(S(MainState.Idle, null, true), _tracker.Compute(false, NoAttention, 0));
        Assert.Equal(S(MainState.Working, null, true), _tracker.Compute(false, NoAttention, 3));
    }

    [Fact]
    public void Meldungen_mit_id_zählen_nicht_und_clear_setzt_zurück()
    {
        Osc("state=working:app=claude-code:id=bg/a1:progress=50", 0);
        Assert.Equal(S(MainState.Idle), _tracker.Compute(false, NoAttention, 0));

        Osc("state=done:app=claude-code", 1);
        Osc("state=blocked:app=claude-code:id=bg/a1:kind=permission", 2);
        Osc("state=clear:id=bg/a1", 3);
        Assert.Equal(S(MainState.Idle, active: true), _tracker.Compute(true, NoAttention, 0));

        // clear der Wurzel: OSC unbekannt, die Hooks gelten wieder (auch eine ältere Freigabe).
        Osc("state=clear", 4);
        Assert.Equal(S(MainState.Working, working: true), _tracker.Compute(true, NoAttention, 0));
        Assert.Equal(S(MainState.Waiting), _tracker.Compute(false, Attention(Waiting(null, since: At(-10))), 0));

        // Reset (Prozessende, Neustart) wirkt wie clear.
        Osc("state=working:app=claude-code:progress=10", 5);
        Assert.Equal(S(MainState.Working, 10, true, true), _tracker.Compute(false, NoAttention, 0));
        _tracker.Reset();
        Assert.Equal(S(MainState.Idle), _tracker.Compute(false, NoAttention, 0));
        Assert.Equal(S(MainState.Waiting), _tracker.Compute(false, Attention(Waiting(null, since: At(-10))), 0));
    }

    [Fact]
    public void Titelzeichen_nur_wenn_Claude_selbst_nach_OSC_arbeitet()
    {
        // Ohne OSC trägt Claudes eigener Terminaltitel das Zeichen: kein „✻ “ vom Cockpit.
        Assert.False(_tracker.Compute(true, NoAttention, 0).TitleWorking);
        Assert.False(_tracker.Compute(false, NoAttention, 2).TitleWorking);

        Osc("state=working:app=claude-code", 0);
        Assert.True(_tracker.Compute(false, NoAttention, 0).TitleWorking);
        Assert.True(_tracker.Compute(true, NoAttention, 3).TitleWorking);

        // Nur ein Agent läuft: Zustand arbeitet, aber kein Zeichen.
        Osc("state=done:app=claude-code", 1);
        var agentOnly = _tracker.Compute(true, NoAttention, 2);
        Assert.Equal(MainState.Working, agentOnly.State);
        Assert.False(agentOnly.TitleWorking);

        Osc("state=blocked:app=claude-code:kind=permission", 2);
        Assert.False(_tracker.Compute(true, NoAttention, 0).TitleWorking);
        Osc("state=idle:app=claude-code", 3);
        Assert.False(_tracker.Compute(true, NoAttention, 0).TitleWorking);

        // Reset (Ende, „Neu starten“): wieder die Hooks allein, kein Zeichen.
        Osc("state=working:app=claude-code", 4);
        _tracker.Reset();
        Assert.False(_tracker.Compute(true, NoAttention, 0).TitleWorking);
    }

    [Fact]
    public void Ungültige_Meldung_ändert_nichts()
    {
        Osc("state=working:app=claude-code:progress=30", 0);
        _tracker.OnProgramStatus(null, At(5));
        Osc("state=sleeping:app=claude-code", 6);
        Osc("state=idle:title=" + new string('A', 5000), 7);

        // Zustand, Fortschritt und Zeit der letzten gültigen Meldung bleiben: Die Freigabe bei 3 s ist jünger.
        Assert.Equal(S(MainState.Working, 30, true, true), _tracker.Compute(false, NoAttention, 0));
        Assert.Equal(S(MainState.Waiting, null, true, true), _tracker.Compute(false, Attention(Waiting(null, since: At(3))), 0));

        // Ohne OSC ebenso: null ändert nichts.
        _tracker.Reset();
        _tracker.OnProgramStatus(null, At(8));
        Assert.Equal(S(MainState.Working, working: true), _tracker.Compute(true, NoAttention, 0));
    }
}
