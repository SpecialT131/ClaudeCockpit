// SessionEventDetectorTests.cs – Ereignisse der Sitzung aus dem Vergleich aufeinanderfolgender Schnappschüsse
// Zweck: SessionEventDetector: Grundlinie, Ende von Agenten (auch fertig → Fehler und neu
//        und schon fertig), Start und Ende von Läufen (auch Neustart und fertig → Fehler), Gates über den Titel (auch
//        wenn sich die Indizes verschieben oder ein Titel doppelt vorkommt), kein Gate „Ohne Gate“, Warten der
//        Hauptsitzung und der Agenten, Hinweise des Trackers und die Reihenfolge im Schub; Grund eines Agentenfehlers aus dem Hinweis agent-error. Reine Schnappschüsse aus SnapshotBuilder; der Ablauf mit echtem Tracker steht in
//        WorkflowTests.Gate_abgeschlossen_aus_echtem_Ablauf.
// Stand: 2026-11-20
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Session;
using static ClaudeCockpit.Core.Session.SessionEventKind;
using static ClaudeCockpit.Core.Tests.SnapshotBuilder;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionEventDetectorTests
{
    private readonly SessionEventDetector _d = new();

    private IReadOnlyList<SessionEvent> Next(TrackerSnapshot snapshot, AttentionSnapshot? attention = null,
                                             IReadOnlyList<TrackerNotice>? notices = null) =>
        _d.Next(snapshot, attention ?? NoAttention, notices ?? NoNotices);

    /// <summary>Kurzform eines Ereignisses für Reihenfolge-Vergleiche: Art und das kennzeichnende Feld.</summary>
    private static string Brief(SessionEvent e) => e.Kind + " " + e.Kind switch
    {
        GateDone => e.GateTitle,
        AgentEnded or WaitStarted or WaitEnded => e.Name,
        RunStarted or RunEnded => e.RunKey,
        _ => e.Reason,
    };

    // ------------------------------------------------------------------ Grundlinie

    [Fact]
    public void Erster_Schnappschuss_erzeugt_keine_Ereignisse()
    {
        var snap = Snapshot(
            agents: [Agent("a1", "done", finished: At(5)), Agent("a2", "error", finished: At(6)), Agent("a3", "waiting"),
                     Agent("w1", "done", workflowKey: "r1", finished: At(7))],
            runs: [Run("r1", "done", agentCount: 1, doneCount: 1, finished: At(7),
                       gates: [Gate(0, "Eins", "done", done: 1, agentIds: ["w1"])])],
            at: At(10));
        var attention = Attention(Waiting(null, since: At(8)), Waiting("a3", since: At(9)));

        Assert.Empty(Next(snap, attention));
        Assert.Empty(Next(snap with { At = At(11) }, attention));          // unverändert: nichts
    }

    // ------------------------------------------------------------------ Agenten

    [Fact]
    public void Agent_der_endet_meldet_seinen_Zustand()
    {
        Next(Snapshot(
            agents: [Agent("a1"), Agent("a2", "waiting"), Agent("a3"), Agent("t1", "idle", kind: "teammate", name: "Forscher"),
                     Agent("w1", workflowKey: "r1", name: "Prüfer")],
            runs: [Run("r1", name: "review")]));

        var events = Next(Snapshot(
            agents: [Agent("a1", "done", finished: At(8)), Agent("a2", "error", finished: At(4)), Agent("a3", "stopped", finished: At(6)),
                     Agent("t1", "ended", kind: "teammate", name: "Forscher", finished: At(7)),
                     Agent("w1", "done", workflowKey: "r1", name: "Prüfer")],      // ohne Finished: Zeit des Schnappschusses
            runs: [Run("r1", name: "review")],
            at: At(10)));

        Assert.Equal(
            [
                new SessionEvent(AgentEnded, At(4), AgentId: "a2", Name: "a2", AgentKind: "subagent", State: "error", DurationMs: 4000),
                new SessionEvent(AgentEnded, At(6), AgentId: "a3", Name: "a3", AgentKind: "subagent", State: "stopped", DurationMs: 6000),
                new SessionEvent(AgentEnded, At(7), AgentId: "t1", Name: "Forscher", AgentKind: "teammate", State: "ended", DurationMs: 7000),
                new SessionEvent(AgentEnded, At(8), AgentId: "a1", Name: "a1", AgentKind: "subagent", State: "done", DurationMs: 8000),
                new SessionEvent(AgentEnded, At(10), AgentId: "w1", Name: "Prüfer", AgentKind: "workflow-agent", State: "done",
                                 RunKey: "r1", RunName: "review"),
            ],
            events);
    }

    [Fact]
    public void Schneller_Agent_neu_und_schon_fertig()
    {
        Next(Snapshot(agents: [Agent("a1")]));

        var snap = Snapshot(agents: [Agent("a1"), Agent("a2", "done", started: At(1), finished: At(2))], at: At(3));
        Assert.Equal([new SessionEvent(AgentEnded, At(2), AgentId: "a2", Name: "a2", AgentKind: "subagent", State: "done", DurationMs: 1000)],
                     Next(snap));
        Assert.Empty(Next(snap with { At = At(4) }));
    }

    [Fact]
    public void Wechsel_in_frühere_Sitzung_ist_kein_Ende()
    {
        Next(Snapshot(agents: [Agent("a1"), Agent("a2", "done", finished: At(1))]));

        Assert.Empty(Next(Snapshot(agents: [Agent("a1", currentSession: false), Agent("a2", "done", finished: At(1), currentSession: false)],
                                   at: At(5))));
    }

    [Fact]
    public void Fertig_wird_Fehler_meldet_AgentEnded_erneut()   // Hintergrund-Agent mit failed nach seinem SubagentStop
    {
        Next(Snapshot(agents: [Agent("a1", background: true)]));
        Assert.Equal("done", Assert.Single(Next(Snapshot(agents: [Agent("a1", "done", finished: At(2), background: true)], at: At(2)))).State);

        var snap = Snapshot(agents: [Agent("a1", "error", finished: At(2), background: true)], at: At(4));
        var e = Assert.Single(Next(snap));
        Assert.Equal((AgentEnded, "a1", "error", At(2)), (e.Kind, e.AgentId, e.State, e.At));
        Assert.Empty(Next(snap with { At = At(5) }));
    }

    [Fact]
    public void Neu_gestarteter_Agent_meldet_sein_Ende_erneut()   // AgentModel.Restart: aus jedem Zustand wieder „läuft“
    {
        Next(Snapshot(agents: [Agent("a1", "done", finished: At(1))]));

        Assert.Empty(Next(Snapshot(agents: [Agent("a1", started: At(2))], at: At(3))));
        var e = Assert.Single(Next(Snapshot(agents: [Agent("a1", "done", started: At(2), finished: At(5))], at: At(6))));
        Assert.Equal((AgentEnded, "done", At(5), (long?)3000), (e.Kind, e.State, e.At, e.DurationMs));
    }

    [Fact]
    public void Fehler_eines_Agenten_übernimmt_den_Grund_des_Hinweises()   // Grund für den Toast
    {
        Next(Snapshot(agents: [Agent("a1"), Agent("a2"), Agent("a3"), Agent("a4"), Agent("a5")]));

        var events = Next(
            Snapshot(agents: [Agent("a1", "error", finished: At(1)), Agent("a2", "error", finished: At(2)), Agent("a3", "error", finished: At(3)),
                              Agent("a4", "stopped", finished: At(4)), Agent("a5", "error", finished: At(5))],
                     at: At(6)),
            notices: [new("agent-error", "a1", "a1", "fail\aed\r\n" + new string('x', 300)),   // gesäubert, höchstens 200
                      new("agent-error", "a2", "a2", null),
                      new("agent-error", null, "review", "failed"),                         // Fehler eines Laufs: kein Agent
                      new("agent-error", "a4", "a4", "killed"),                             // a4 ist gestoppt, kein Fehler
                      new("agent-error", "a5", "a5", " \a ")]);                             // nach dem Säubern leer

        Assert.Equal(
            ["failed " + new string('x', 192) + "…", null, null, null, null],
            events.Select(e => e.Reason));
        Assert.Equal(200, events[0].Reason!.Length);
    }

    // ------------------------------------------------------------------ Läufe

    [Fact]
    public void Neuer_Lauf_meldet_RunStarted()
    {
        Next(Snapshot(runs: [Run("r1", "done", finished: At(1))]));

        var r2 = Run("r2", name: "zweiter", started: At(2));
        Assert.Equal([new SessionEvent(RunStarted, At(3), RunKey: "r2", RunName: "zweiter")],
                     Next(Snapshot(runs: [Run("r1", "done", finished: At(1)), r2], at: At(3))));

        // Neustart des beendeten Laufs (RestartRun): wieder running
        Assert.Equal([new SessionEvent(RunStarted, At(5), RunKey: "r1", RunName: "probe")],
                     Next(Snapshot(runs: [Run("r1", started: At(4)), r2], at: At(5))));
        Assert.Empty(Next(Snapshot(runs: [Run("r1", started: At(4)), r2], at: At(6))));

        // neu und schon beendet (zwischen zwei Schnappschüssen): Start und Ende
        var r3 = Run("r3", "done", name: "dritter", agentCount: 1, doneCount: 1, started: At(6.5), finished: At(7));
        Assert.Equal(
            [
                new SessionEvent(RunStarted, At(8), RunKey: "r3", RunName: "dritter"),
                new SessionEvent(RunEnded, At(8), State: "done", RunKey: "r3", RunName: "dritter", Done: 1, Total: 1, DurationMs: 500),
            ],
            Next(Snapshot(runs: [Run("r1", started: At(4)), r2, r3], at: At(8))));
    }

    [Fact]
    public void Lauf_endet_meldet_RunEnded_mit_Dauer_und_Zahl()
    {
        Next(Snapshot(runs: [Run("r1", agentCount: 3), Run("r2", name: "zwei"), Run("r3", name: "drei"), Run("r4", "done", finished: At(1))]));

        var events = Next(Snapshot(
            runs: [Run("r1", "done", agentCount: 3, doneCount: 2, finished: At(90)), Run("r2", "error", name: "zwei", agentCount: 1, finished: At(30)),
                   Run("r3", "stopped", name: "drei", finished: At(40), durationMs: 1234), Run("r4", "done", finished: At(1))],
            at: At(100)));

        Assert.Equal(
            [
                new SessionEvent(RunEnded, At(100), State: "done", RunKey: "r1", RunName: "probe", Done: 2, Total: 3, DurationMs: 90_000),
                new SessionEvent(RunEnded, At(100), State: "error", RunKey: "r2", RunName: "zwei", Done: 0, Total: 1, DurationMs: 30_000),
                new SessionEvent(RunEnded, At(100), State: "stopped", RunKey: "r3", RunName: "drei", Done: 0, Total: 0, DurationMs: 1234),
            ],
            events);
    }

    [Fact]
    public void Lauf_fertig_wird_Fehler_meldet_RunEnded_erneut()   // EndRun macht aus done noch error
    {
        Next(Snapshot(runs: [Run("r1", agentCount: 1)]));
        Assert.Equal("done", Assert.Single(Next(Snapshot(runs: [Run("r1", "done", agentCount: 1, finished: At(2))], at: At(2)))).State);

        var snap = Snapshot(runs: [Run("r1", "error", agentCount: 1, finished: At(2))], at: At(4));
        var e = Assert.Single(Next(snap));
        Assert.Equal((RunEnded, "r1", "error", At(4)), (e.Kind, e.RunKey, e.State, e.At));
        Assert.Empty(Next(snap with { At = At(5) }));
    }

    // ------------------------------------------------------------------ Gates

    [Fact]
    public void Gate_wechselt_auf_done_meldet_GateDone_mit_nächstem()
    {
        WorkflowSummary R(params GateSummary[] gates) => Run("r1", name: "review", agentCount: 4, gates: gates);
        Next(Snapshot(runs: [R(Gate(0, "Umfang", "running", agentIds: ["a1", "a2"]), Gate(1, "Review"), Gate(2, "Leer"), Gate(3, "Prüfen"))]));

        // Gate 0 fertig (ein Agent mit Fehler zählt nicht in Done), Gate 1 hat Agenten
        Assert.Equal([new SessionEvent(GateDone, At(5), RunKey: "r1", RunName: "review", GateIndex: 0, GateTitle: "Umfang", Done: 1, Total: 2,
                                       NextGate: "Review")],
                     Next(Snapshot(runs: [R(Gate(0, "Umfang", "done", done: 1, agentIds: ["a1", "a2"]), Gate(1, "Review", "running", agentIds: ["a3"]),
                                            Gate(2, "Leer"), Gate(3, "Prüfen"))], at: At(5))));

        // Gate 1 fertig: das nächste Gate mit Agenten ist 3, nicht das leere Gate 2
        var e = Assert.Single(Next(Snapshot(runs: [R(Gate(0, "Umfang", "done", done: 1, agentIds: ["a1", "a2"]), Gate(1, "Review", "done", done: 1, agentIds: ["a3"]),
                                                    Gate(2, "Leer"), Gate(3, "Prüfen", "running", agentIds: ["a4"]))], at: At(9))));
        Assert.Equal((GateDone, (int?)1, "Review", (int?)1, (int?)1, "Prüfen"), (e.Kind, e.GateIndex, e.GateTitle, e.Done, e.Total, e.NextGate));
    }

    [Fact]
    public void Ohne_Gate_meldet_kein_GateDone_das_letzte_Gate_schon()
    {
        Next(Snapshot(runs: [
            Run("r1", agentCount: 2, gates: [Gate(0, "Eins", "running", agentIds: ["a1"]), Gate(-1, "Ohne Gate", "running", agentIds: ["a2"])]),
            Run("r2", name: "zwei", agentCount: 1, gates: [Gate(-1, "Ohne Gate", "running", agentIds: ["b1"])]),
        ]));

        var events = Next(Snapshot(runs: [
            Run("r1", "done", agentCount: 2, doneCount: 2, finished: At(10),
                gates: [Gate(0, "Eins", "done", done: 1, agentIds: ["a1"]), Gate(-1, "Ohne Gate", "done", done: 1, agentIds: ["a2"])]),
            Run("r2", "done", name: "zwei", agentCount: 1, doneCount: 1, finished: At(10), gates: [Gate(-1, "Ohne Gate", "done", done: 1, agentIds: ["b1"])]),
        ], at: At(10)));

        Assert.Equal(["GateDone Eins", "RunEnded r1", "RunEnded r2"], events.Select(Brief));
        Assert.Null(events[0].NextGate);                                  // „Ohne Gate“ ist kein nächstes Gate
    }

    [Fact]
    public void Gates_über_den_Titel_auch_wenn_Phasen_später_kommen()
    {
        // ohne meta.phases: eigene Gates in der Reihenfolge des Auftretens
        Next(Snapshot(runs: [Run("r1", agentCount: 2, gates: [Gate(0, "Suchen", "done", done: 1, agentIds: ["a1"]), Gate(1, "Prüfen", "running", agentIds: ["a2"])])]));

        // meta.phases kommen nach (Skript über scriptPath): die Indizes verschieben sich – kein Ereignis
        Assert.Empty(Next(Snapshot(runs: [Run("r1", agentCount: 2, gates: [Gate(0, "Vorbereitung"), Gate(1, "Suchen", "done", done: 1, agentIds: ["a1"]),
                                                                           Gate(2, "Prüfen", "running", agentIds: ["a2"]), Gate(3, "Bericht")])],
                                   at: At(2))));

        var e = Assert.Single(Next(Snapshot(runs: [Run("r1", agentCount: 3, gates: [Gate(0, "Vorbereitung"), Gate(1, "Suchen", "done", done: 1, agentIds: ["a1"]),
                                                                                     Gate(2, "Prüfen", "done", done: 1, agentIds: ["a2"]),
                                                                                     Gate(3, "Bericht", "running", agentIds: ["a3"])])],
                                            at: At(4))));
        Assert.Equal((GateDone, (int?)2, "Prüfen", "Bericht"), (e.Kind, e.GateIndex, e.GateTitle, e.NextGate));   // Index wie jetzt
    }

    [Fact]
    public void Gleicher_Titel_zweimal_meldet_jedes_Gate_einmal()
    {
        Next(Snapshot(runs: [Run("r1", gates: [Gate(0, "Prüfen", "running", agentIds: ["a1"]), Gate(1, "Prüfen")])]));

        var snap = Snapshot(runs: [Run("r1", gates: [Gate(0, "Prüfen", "done", done: 1, agentIds: ["a1"]), Gate(1, "Prüfen", "running", agentIds: ["a2"])])],
                            at: At(2));
        var e = Assert.Single(Next(snap));
        Assert.Equal((GateDone, (int?)0, "Prüfen"), (e.Kind, e.GateIndex, e.NextGate));
        Assert.Empty(Next(snap with { At = At(3) }));                     // keine Wiederholung je Takt

        var end = Next(Snapshot(runs: [Run("r1", "done", finished: At(4), gates: [Gate(0, "Prüfen", "done", done: 1, agentIds: ["a1"]),
                                                                                  Gate(1, "Prüfen", "done", done: 1, agentIds: ["a2"])])],
                                at: At(4)));
        Assert.Equal([(GateDone, (int?)1), (RunEnded, null)], end.Select(x => (x.Kind, x.GateIndex)));
    }

    // ------------------------------------------------------------------ Warten

    [Fact]
    public void Warten_beginnt_und_endet()
    {
        var agents = Snapshot(agents: [Agent("a1", "waiting", name: "Recherche")]);
        Next(agents);

        var main = Waiting(null, tool: "Bash", summary: "git status", since: At(1));
        var question = Waiting("a1", kind: "question", tool: "AskUserQuestion", summary: "Welche Datei?", since: At(2), name: "Recherche");
        Assert.Equal(
            [
                new SessionEvent(WaitStarted, At(3), Name: "Hauptsitzung", WaitKind: "permission", Tool: "Bash", Summary: "git status"),
                new SessionEvent(WaitStarted, At(3), AgentId: "a1", Name: "Recherche", WaitKind: "question", Tool: "AskUserQuestion",
                                 Summary: "Welche Datei?"),
            ],
            Next(agents with { At = At(3) }, Attention(main, question)));
        Assert.Empty(Next(agents with { At = At(4) }, Attention(main, question)));

        // Freigabe der Hauptsitzung erledigt
        Assert.Equal([new SessionEvent(WaitEnded, At(6), Name: "Hauptsitzung", WaitKind: "permission", Tool: "Bash", Summary: "git status",
                                       DurationMs: 5000)],
                     Next(agents with { At = At(6) }, Attention(question)));

        // derselbe Agent fragt erneut (neues Since): Ende des alten, Beginn des neuen Wartens
        var write = Waiting("a1", tool: "Write", summary: "a.txt", since: At(7), name: "Recherche");
        Assert.Equal(["WaitEnded Recherche", "WaitStarted Recherche"], Next(agents with { At = At(8) }, Attention(write)).Select(Brief));
        Assert.Equal(["WaitEnded Recherche"], Next(agents with { At = At(9) }).Select(Brief));
    }

    // ------------------------------------------------------------------ Hinweise

    [Fact]
    public void Hinweise_werden_zu_MainDone_und_MainFailed()
    {
        TrackerNotice[] notices =
        [
            new("done", null, null, null),
            new("agent-error", "a1", "Bauen", "failed"),
            new("main-error", null, null, "API Error: Rate limit reached"),
            new("session-end", null, null, "logout"),
        ];
        Assert.Equal([new SessionEvent(MainDone, At(1)), new SessionEvent(MainFailed, At(1), Reason: "API Error: Rate limit reached")],
                     Next(Snapshot(at: At(1)), notices: notices));   // auch beim ersten Aufruf

        Assert.Equal([new SessionEvent(MainFailed, At(2))], Next(Snapshot(at: At(2)), notices: [new("main-error", null, null, null)]));
        Assert.Empty(Next(Snapshot(at: At(3))));
    }

    [Fact]
    public void Warten_auf_Agenten_wird_kein_MainDone()
    {
        Next(Snapshot(agents: [Agent("a1")], at: At(1)));
        Assert.Empty(Next(Snapshot(agents: [Agent("a1")], at: At(2)),
                          notices: [new TrackerNotice("agents-running", null, null, null) { Count = 1 }]));
    }

    // ------------------------------------------------------------------ Reihenfolge

    [Fact]
    public void Reihenfolge_im_Schub()
    {
        WorkflowSummary R1(string state, string gateState, DateTimeOffset? finished = null) =>
            Run("r1", state, agentCount: 2, doneCount: state == "done" ? 2 : 0, finished: finished,
                gates: [Gate(0, "Eins", gateState, done: gateState == "done" ? 1 : 0, agentIds: ["a1"]),
                        Gate(1, "Zwei", gateState, done: gateState == "done" ? 1 : 0, agentIds: ["a3"])]);
        Next(Snapshot(agents: [Agent("a1", workflowKey: "r1"), Agent("a2"), Agent("a3", workflowKey: "r1")], runs: [R1("running", "running")]),
             Attention(Waiting(null, since: At(1))));

        var events = Next(
            Snapshot(agents: [Agent("a1", "done", workflowKey: "r1", finished: At(9)), Agent("a2", "error", finished: At(8)),
                              Agent("a3", "done", workflowKey: "r1", finished: At(9.5))],
                     runs: [R1("done", "done", At(9.5)), Run("r2", name: "zweiter", started: At(9.6))],
                     at: At(10)),
            Attention(Waiting("a4", since: At(9.8), name: "Vierter")),
            [new("main-error", null, null, "Fehler"), new("done", null, null, null)]);

        Assert.Equal(
            ["RunStarted r2", "AgentEnded a2", "AgentEnded a1", "AgentEnded a3", "GateDone Eins", "GateDone Zwei", "RunEnded r1",
             "WaitEnded Hauptsitzung", "WaitStarted Vierter", "MainFailed Fehler", "MainDone "],
            events.Select(Brief));
        Assert.Equal("Zwei", events[4].NextGate);
    }
}
