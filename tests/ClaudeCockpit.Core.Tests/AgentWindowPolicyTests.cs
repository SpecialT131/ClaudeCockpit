// AgentWindowPolicyTests.cs – Regeln der Automatik des Agentenfensters: Zählung aktiver Agenten (AgentWindowAutomation)
//                             und Zustände zu / auto offen / von Hand offen / gesperrt (AgentWindowPolicy)
// Zweck: aktiv = läuft
//        oder wartet (untätige Teammates nicht), Teams halten offen, ein neuer Lauf öffnet sofort, die Schwelle als
//        Flanke nach 1 s, Grundlinie beim ersten Takt, Schließen nach der Frist (Maus oder Fokus verschieben sie, ein
//        neuer Agent hebt sie auf), Sperre nach Schließen von Hand bis zu neuem Lauf oder ruhiger Zahl, von Hand offen
//        schließt nie selbst, neue Einstellungen gelten sofort. Zeit als monotone TimeSpan in Sekunden ab 0. Seit dem
//        Version und StillWants für ein Öffnen, das auf die Registry wartet.
// Stand: 2026-11-03
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Teams;
using ClaudeCockpit.Core.Windowing;
using static ClaudeCockpit.Core.Tests.SnapshotBuilder;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentWindowPolicyTests
{
    private static readonly AutomationSettings Standard = new(5, true, TimeSpan.FromSeconds(60));
    private static readonly AutomationDecision Nothing = AutomationDecision.None;
    private static readonly AutomationDecision CloseIt = new("close", null, null);
    private static readonly AutomationDecision ByThreshold = new("open", "threshold", null);

    private AgentWindowPolicy _policy = new(Standard);

    private static AutomationDecision ByRun(string key) => new("open", "workflow", key);

    /// <summary>Zählung mit <paramref name="active"/> Aktiven und den laufenden Läufen <paramref name="runs"/>;
    /// <c>HoldsOpen</c> wie bei <see cref="AgentWindowAutomation.Count"/> ohne Teams.</summary>
    private static AutomationCounts Counts(int active, params string[] runs) => new(active, active > 0 || runs.Length > 0, runs);

    /// <summary>Ein Takt zur Zeit <paramref name="seconds"/>, Zeiger und Fokus außerhalb.</summary>
    private AutomationDecision Tick(double seconds, int active, params string[] runs) =>
        _policy.Tick(Counts(active, runs), false, TimeSpan.FromSeconds(seconds));

    /// <summary>Ein Takt ohne Aktive und ohne Läufe; <paramref name="inside"/> = Zeiger oder Fokus im Fenster.</summary>
    private AutomationDecision Idle(double seconds, bool inside = false) =>
        _policy.Tick(Counts(0), inside, TimeSpan.FromSeconds(seconds));

    /// <summary>Grundlinie bei 0 s ohne Aktive, dann Lauf „A“ öffnet bei 1 s; der Host meldet „automatisch geöffnet“.</summary>
    private void OpenByRunA()
    {
        Assert.Equal(Nothing, Tick(0, 0));
        Assert.Equal(ByRun("A"), Tick(1, 1, "A"));
        _policy.Opened(automatic: true);
        Assert.Equal(AgentWindowMode.AutoOpen, _policy.Mode);
    }

    [Fact]
    public void Zählt_laufende_und_wartende_ohne_untätige_Teammates()
    {
        var snapshot = Snapshot(
            [
                Agent("sub", "running"),
                Agent("frage", "waiting"),
                Agent("alpha", "idle", kind: "teammate"),
                Agent("beta", "running", kind: "teammate"),
                Agent("wf-1", "running", workflowKey: "A"),
                Agent("alt", "running", currentSession: false, background: true),   // Hintergrund-Agent nach /clear
                Agent("fertig", "done"),
                Agent("fehler", "error"),
                Agent("gestoppt", "stopped"),
                Agent("gamma", "ended", kind: "teammate"),
            ],
            [Run("A"), Run("B", "done"), Run("C", "stopped"), Run("D", "error"), Run("E")]);

        var counts = AgentWindowAutomation.Count(snapshot, []);

        Assert.Equal(5, counts.Active);   // sub, frage, beta, wf-1, alt
        Assert.True(counts.HoldsOpen);
        Assert.Equal(new[] { "A", "E" }, counts.RunningRuns);

        // Nur ein untätiger Teammate und Fertige, kein Team: nichts aktiv, nichts hält offen.
        var still = AgentWindowAutomation.Count(Snapshot([Agent("alpha", "idle", kind: "teammate"), Agent("fertig", "done")]), []);
        Assert.Equal(0, still.Active);
        Assert.False(still.HoldsOpen);
        Assert.Empty(still.RunningRuns);

        // Ein Lauf ohne aktive Agenten hält offen.
        var run = AgentWindowAutomation.Count(Snapshot(runs: [Run("A")]), []);
        Assert.Equal(0, run.Active);
        Assert.True(run.HoldsOpen);
    }

    [Fact]
    public void Team_mit_Mitgliedern_hält_offen()
    {
        var snapshot = Snapshot(
        [
            Agent("alpha", "idle", kind: "teammate"),
            Agent("beta", "ended", kind: "teammate"),
            Agent("gamma", "done", kind: "teammate"),
        ]);
        AutomationCounts Count(params TeamDto[] teams) => AgentWindowAutomation.Count(snapshot, teams);

        // Teammate zwischen zwei Runden: zählt nicht als aktiv, hält aber offen.
        var idle = Count(Team([Member("alpha"), Member("beta")]));
        Assert.Equal(0, idle.Active);
        Assert.True(idle.HoldsOpen);

        Assert.False(Count(Team([Member("beta"), Member("gamma")])).HoldsOpen);         // alle Mitglieder final
        Assert.False(Count(Team([Member("alpha")], ended: true)).HoldsOpen);             // Team beendet
        Assert.False(Count(Team([Member("lead", name: "team-lead")])).HoldsOpen);
        Assert.False(Count(Team()).HoldsOpen);                                           // ohne Mitglieder
        Assert.True(Count(Team([Member("delta@session-12345678", name: "delta")])).HoldsOpen);   // ohne Agenten
        Assert.True(Count(Team([Member("beta")]), Team([Member("alpha")], key: "session-12345678#2")).HoldsOpen);
        Assert.False(Count().HoldsOpen);
    }

    [Fact]
    public void Neuer_Lauf_öffnet_sofort()
    {
        Assert.Equal(Nothing, Tick(0, 0));                   // Grundlinie
        Assert.Equal(ByRun("A"), Tick(0.3, 1, "A"));          // ohne Entprellen
        Assert.Equal(AgentWindowMode.Closed, _policy.Mode);   // bis der Host „geöffnet“ meldet

        // Der Host konnte nicht öffnen: zu; derselbe Lauf öffnet nicht noch einmal, ein weiterer schon.
        _policy.Closed();
        Assert.Equal(Nothing, Tick(0.6, 1, "A"));
        Assert.Equal(ByRun("B"), Tick(0.9, 2, "A", "B"));

        // Zwei neue Läufe in einem Takt: Ziel ist der jüngste (der letzte im Schnappschuss).
        Assert.Equal(ByRun("D"), Tick(1.2, 2, "A", "B", "C", "D"));

        // Ohne monitor.openOnWorkflow öffnet ein Lauf nicht.
        _policy = new AgentWindowPolicy(Standard with { OpenOnWorkflow = false });
        Assert.Equal(Nothing, Tick(0, 0));
        Assert.Equal(Nothing, Tick(1, 1, "A"));
    }

    [Fact]
    public void Schwelle_als_Flanke_nach_einer_Sekunde()
    {
        Assert.Equal(Nothing, Tick(0, 4));
        Assert.Equal(Nothing, Tick(10, 5));
        Assert.Equal(Nothing, Tick(10.9, 5));
        Assert.Equal(ByThreshold, Tick(11, 5));

        // Bleibt die Zahl oben, kommt kein zweites open – auch nicht, solange der Host nichts gemeldet hat.
        Assert.Equal(Nothing, Tick(12, 5));
        Assert.Equal(Nothing, Tick(20, 7));
        _policy.Closed();
        Assert.Equal(Nothing, Tick(30, 6));
    }

    [Fact]
    public void Kurze_Spitze_öffnet_nicht()
    {
        Assert.Equal(Nothing, Tick(0, 4));
        Assert.Equal(Nothing, Tick(10, 5));
        Assert.Equal(Nothing, Tick(10.3, 5));
        Assert.Equal(Nothing, Tick(10.6, 5));
        Assert.Equal(Nothing, Tick(10.9, 4));
        Assert.Equal(Nothing, Tick(11.2, 4));
        Assert.Equal(Nothing, Tick(20, 4));

        // Eine spätere, gehaltene Flanke öffnet.
        Assert.Equal(Nothing, Tick(30, 5));
        Assert.Equal(ByThreshold, Tick(31, 5));
    }

    [Fact]
    public void Grundlinie_über_der_Schwelle_öffnet_nicht()
    {
        Assert.Equal(Nothing, Tick(0, 6, "A"));   // Lauf A und 6 Aktive schon beim ersten Takt
        Assert.Equal(Nothing, Tick(1, 6, "A"));
        Assert.Equal(Nothing, Tick(5, 8, "A"));
        Assert.Equal(AgentWindowMode.Closed, _policy.Mode);

        // Erst unter die Schwelle und wieder hinauf ist eine Flanke.
        Assert.Equal(Nothing, Tick(6, 4, "A"));
        Assert.Equal(Nothing, Tick(7, 5, "A"));
        Assert.Equal(ByThreshold, Tick(8, 5, "A"));
    }

    [Fact]
    public void Schwelle_null_öffnet_nie_aber_Lauf_schon()
    {
        _policy = new AgentWindowPolicy(Standard with { Threshold = 0 });

        Assert.Equal(Nothing, Tick(0, 0));
        Assert.Equal(Nothing, Tick(1, 10));
        Assert.Equal(Nothing, Tick(5, 40));
        Assert.Equal(ByRun("A"), Tick(6, 40, "A"));
    }

    [Fact]
    public void Schließt_nach_Frist_ohne_Aktive()
    {
        OpenByRunA();
        Assert.Equal(Nothing, Tick(2, 3, "A"));
        Assert.Equal(Nothing, Idle(10));        // Lauf zu Ende: die Frist beginnt
        Assert.Equal(Nothing, Idle(69));        // 59 s
        Assert.Equal(CloseIt, Idle(70));        // 60 s
        Assert.Equal(AgentWindowMode.AutoOpen, _policy.Mode);   // bis der Host „geschlossen“ meldet
        Assert.Equal(Nothing, Idle(71));        // kein zweites close

        _policy.Closed();
        Assert.Equal(AgentWindowMode.Closed, _policy.Mode);
        Assert.Equal(Nothing, Idle(200));
    }

    [Fact]
    public void Maus_oder_Fokus_verschiebt_das_Schließen()
    {
        Assert.Equal(Nothing, Idle(0));
        _policy.Opened(automatic: true);
        Assert.Equal(Nothing, Idle(0));                  // Frist ab 0 s
        Assert.Equal(Nothing, Idle(60, inside: true));   // fällig, aber Zeiger oder Fokus im Fenster
        Assert.Equal(Nothing, Idle(65, inside: true));
        Assert.Equal(Nothing, Idle(70));                 // verlässt das Fenster: Frist neu ab 70 s
        Assert.Equal(Nothing, Idle(129));
        Assert.Equal(CloseIt, Idle(130));
    }

    [Fact]
    public void Neuer_Agent_in_der_Frist_hebt_sie_auf()
    {
        Assert.Equal(Nothing, Idle(0));
        _policy.Opened(automatic: true);
        Assert.Equal(Nothing, Idle(0));          // Frist ab 0 s
        Assert.Equal(Nothing, Tick(30, 1));      // ein Agent wird aktiv: Frist entfällt
        Assert.Equal(Nothing, Idle(40));         // wieder ruhig: Frist neu ab 40 s
        Assert.Equal(Nothing, Idle(60));         // die alte Frist wäre jetzt fällig
        Assert.Equal(Nothing, Idle(99));
        Assert.Equal(CloseIt, Idle(100));
    }

    [Fact]
    public void Von_Hand_geschlossen_bleibt_im_selben_Lauf_zu()
    {
        OpenByRunA();
        _policy.ClosedByHand();
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);

        // Gate mit 6 Aktiven im selben Lauf, auch nach einer Pause zwischen zwei Gates.
        Assert.Equal(Nothing, Tick(2, 6, "A"));
        Assert.Equal(Nothing, Tick(3.5, 6, "A"));
        Assert.Equal(Nothing, Tick(10, 6, "A"));
        Assert.Equal(Nothing, Tick(20, 2, "A"));
        Assert.Equal(Nothing, Tick(30, 6, "A"));
        Assert.Equal(Nothing, Tick(32, 6, "A"));
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);
    }

    [Fact]
    public void Sperre_endet_mit_neuem_Lauf_oder_ruhiger_Zahl()
    {
        // (a) Neuer Lauf B.
        OpenByRunA();
        _policy.ClosedByHand();
        Assert.Equal(Nothing, Tick(2, 6, "A"));
        Assert.Equal(ByRun("B"), Tick(3, 7, "A", "B"));
        _policy.Opened(automatic: true);
        Assert.Equal(AgentWindowMode.AutoOpen, _policy.Mode);

        // (b) Zahl unter der Schwelle ohne Lauf, danach wieder die Schwelle.
        _policy = new AgentWindowPolicy(Standard);
        Assert.Equal(Nothing, Tick(0, 4));
        Assert.Equal(Nothing, Tick(1, 5));
        Assert.Equal(ByThreshold, Tick(2, 5));
        _policy.Opened(automatic: true);
        _policy.ClosedByHand();
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);
        Assert.Equal(Nothing, Tick(3, 5));
        Assert.Equal(Nothing, Tick(4, 3));
        Assert.Equal(AgentWindowMode.Closed, _policy.Mode);
        Assert.Equal(Nothing, Tick(5, 5));
        Assert.Equal(ByThreshold, Tick(6, 5));
    }

    [Fact]
    public void Von_Hand_offen_schließt_nie_selbst()
    {
        Assert.Equal(Nothing, Idle(0));
        _policy.Opened(automatic: false);
        Assert.Equal(AgentWindowMode.ManualOpen, _policy.Mode);

        Assert.Equal(Nothing, Idle(1));
        Assert.Equal(Nothing, Idle(61));
        Assert.Equal(Nothing, Idle(1000));
        Assert.Equal(Nothing, Tick(1001, 1, "A"));   // neuer Lauf: Ziel bleibt
        Assert.Equal(Nothing, Tick(1002, 6, "A"));   // Flanke der Schwelle
        Assert.Equal(Nothing, Tick(1003, 6, "A"));
        Assert.Equal(Nothing, Idle(5000));
        Assert.Equal(AgentWindowMode.ManualOpen, _policy.Mode);

        // Von Hand geschlossen: gesperrt bis zu neuem Lauf oder ruhiger Zahl, ohne Lauf also sofort wieder frei.
        _policy.ClosedByHand();
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);
        Assert.Equal(Nothing, Idle(5001));
        Assert.Equal(AgentWindowMode.Closed, _policy.Mode);
    }

    [Fact]
    public void Von_Hand_geöffnet_und_geschlossen_bleibt_im_selben_Lauf_zu()
    {
        OpenByRunA();
        Assert.Equal(Nothing, Tick(2, 6, "A"));   // die Flanke wird im offenen Fenster verbraucht
        _policy.Opened(automatic: false);
        Assert.Equal(AgentWindowMode.ManualOpen, _policy.Mode);
        _policy.ClosedByHand();
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);

        Assert.Equal(Nothing, Tick(10, 0, "A"));
        Assert.Equal(Nothing, Tick(20, 6, "A"));
        Assert.Equal(Nothing, Tick(22, 6, "A"));
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);
        Assert.Equal(ByRun("B"), Tick(30, 7, "A", "B"));   // neuer Lauf B: wie bisher offen
    }

    [Fact]
    public void Von_Hand_geschlossen_ohne_Lauf_ist_sofort_wieder_frei()
    {
        Assert.Equal(Nothing, Idle(0));
        _policy.Opened(automatic: false);
        _policy.ClosedByHand();
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);
        Assert.Equal(Nothing, Idle(1));
        Assert.Equal(AgentWindowMode.Closed, _policy.Mode);
    }

    [Fact]
    public void MadeManual_macht_aus_automatisch_von_Hand()
    {
        OpenByRunA();
        _policy.MadeManual();
        Assert.Equal(AgentWindowMode.ManualOpen, _policy.Mode);

        Assert.Equal(Nothing, Idle(10));
        Assert.Equal(Nothing, Idle(70));
        Assert.Equal(Nothing, Idle(500));

        // Danach von Hand geschlossen: gesperrt, ein neuer Lauf öffnet wieder.
        _policy.ClosedByHand();
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);
        Assert.Equal(ByRun("B"), Tick(501, 1, "B"));
    }

    [Fact]
    public void Neuer_Lauf_bei_offenem_Fenster_setzt_nur_das_Ziel()
    {
        OpenByRunA();
        Assert.Equal(ByRun("B"), Tick(5, 2, "A", "B"));
        Assert.Equal(AgentWindowMode.AutoOpen, _policy.Mode);
        Assert.Equal(Nothing, Tick(6, 2, "A", "B"));

        // Auch eine Flanke der Schwelle bei offenem Fenster liefert nichts.
        Assert.Equal(Nothing, Tick(7, 6, "A", "B"));
        Assert.Equal(Nothing, Tick(8, 6, "A", "B"));
        Assert.Equal(AgentWindowMode.AutoOpen, _policy.Mode);
    }

    [Fact]
    public void Neue_Einstellungen_gelten_sofort()
    {
        Assert.Equal(new AutomationSettings(5, true, TimeSpan.FromSeconds(60)), AutomationSettings.From(CockpitConfig.Default));
        Assert.Equal(new AutomationSettings(0, false, TimeSpan.FromSeconds(5)),
                     AutomationSettings.From(CockpitConfig.Default with
                     {
                         MonitorThresholdAgents = 0,
                         MonitorOpenOnWorkflow = false,
                         MonitorIdleCloseSeconds = 5,
                     }));

        // Eine laufende Frist rechnet mit dem neuen Wert weiter.
        Assert.Equal(Nothing, Idle(0));
        _policy.Opened(automatic: true);
        Assert.Equal(Nothing, Idle(0));
        _policy.Apply(Standard with { IdleClose = TimeSpan.FromSeconds(30) });
        Assert.Equal(Nothing, Idle(29));
        Assert.Equal(CloseIt, Idle(30));
        _policy.Closed();

        // Neue Schwelle ohne künstliche Flanke: 4 Aktive, Schwelle 5 → 3.
        Assert.Equal(Nothing, Tick(40, 4));
        _policy.Apply(Standard with { Threshold = 3 });
        Assert.Equal(Nothing, Tick(41, 4));
        Assert.Equal(Nothing, Tick(43, 4));
        Assert.Equal(Nothing, Tick(44, 2));
        Assert.Equal(Nothing, Tick(45, 3));
        Assert.Equal(ByThreshold, Tick(46, 3));
        _policy.Closed();

        // Lauf-Schalter aus: ein neuer Lauf öffnet nicht.
        _policy.Apply(Standard with { Threshold = 3, OpenOnWorkflow = false });
        Assert.Equal(Nothing, Tick(50, 1, "A"));
    }

    [Fact]
    public void Wartendes_Öffnen_gilt_nur_ohne_Wechsel_des_Zustands()
    {
        Assert.Equal(Nothing, Tick(0, 0));
        Assert.Equal(ByRun("A"), Tick(1, 1, "A"));
        var version = _policy.Version;
        Assert.True(_policy.StillWants(AutomationDecision.WorkflowReason, version));
        Assert.Equal(Nothing, Tick(1.3, 1, "A"));   // Takte ohne Wechsel ändern nichts
        Assert.Equal(version, _policy.Version);
        _policy.Opened(automatic: false);
        Assert.False(_policy.StillWants(AutomationDecision.WorkflowReason, version));
        _policy.ClosedByHand();
        Assert.Equal(AgentWindowMode.Locked, _policy.Mode);
        Assert.False(_policy.StillWants(AutomationDecision.WorkflowReason, version));
        // Ein neues open danach gilt mit der neuen Version.
        Assert.Equal(ByRun("B"), Tick(2, 2, "A", "B"));
        Assert.True(_policy.StillWants(AutomationDecision.WorkflowReason, _policy.Version));

        // Jede Meldung des Hosts zählt (Opened, MadeManual, ClosedByHand, Closed).
        var before = _policy.Version;
        _policy.Opened(automatic: true);
        _policy.MadeManual();
        _policy.ClosedByHand();
        _policy.Closed();
        Assert.Equal(before + 4, _policy.Version);

        // Ein Wechsel im Takt zählt auch: gesperrt → zu, sobald kein Lauf läuft und die Zahl unter der Schwelle liegt.
        _policy.Opened(automatic: true);
        _policy.ClosedByHand();
        var locked = _policy.Version;
        Assert.Equal(Nothing, Tick(3, 0));
        Assert.Equal(AgentWindowMode.Closed, _policy.Mode);
        Assert.NotEqual(locked, _policy.Version);
        Assert.False(_policy.StillWants(AutomationDecision.WorkflowReason, locked));
        var closed = _policy.Version;
        Assert.Equal(Nothing, Tick(4, 0));   // zu bleibt zu: kein Wechsel
        Assert.Equal(closed, _policy.Version);
    }

    [Fact]
    public void Wartendes_Öffnen_braucht_noch_den_Schalter_seines_Grunds()
    {
        Assert.Equal(Nothing, Tick(0, 0));
        var version = _policy.Version;
        Assert.True(_policy.StillWants(AutomationDecision.WorkflowReason, version));
        Assert.True(_policy.StillWants(AutomationDecision.ThresholdReason, version));
        Assert.False(_policy.StillWants(null, version));
        Assert.False(_policy.StillWants("anders", version));

        // Lauf-Schalter aus: ein wartendes open für einen Lauf gilt nicht mehr, eines für die Schwelle schon.
        _policy.Apply(Standard with { OpenOnWorkflow = false });
        Assert.False(_policy.StillWants(AutomationDecision.WorkflowReason, version));
        Assert.True(_policy.StillWants(AutomationDecision.ThresholdReason, version));

        // Schwelle 0 (nie): umgekehrt.
        _policy.Apply(Standard with { Threshold = 0 });
        Assert.True(_policy.StillWants(AutomationDecision.WorkflowReason, version));
        Assert.False(_policy.StillWants(AutomationDecision.ThresholdReason, version));
        Assert.Equal(version, _policy.Version);   // Einstellungen ändern den Zustand nicht
    }
}
