// DoneWithoutAgentsTests.cs
// Stand: 2026-11-20
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Tests;

public sealed class DoneWithoutAgentsTests : TrackerTestBase
{
    private static readonly TrackerNotice Done = new("done", null, null, null);

    private static TrackerNotice Waiting(int count) => new("agents-running", null, null, null) { Count = count };

    private void Prompt(string prompt, string session = Session) =>
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = session, transcript_path = MainTranscript(session), prompt }));

    private void SubagentStart(string id, string type = "Explore", string session = Session) =>
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = session, transcript_path = MainTranscript(session), agent_id = id, agent_type = type }));

    private void SubagentStop(string id, string type = "Explore", string session = Session) =>
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = session, transcript_path = MainTranscript(session), agent_id = id, agent_type = type,
            last_assistant_message = $"{id} fertig",
        }));

    private void TeammateIdle(string id, string name) =>
        _tracker.Apply(T.Hook("TeammateIdle", new { session_id = Session, agent_id = id, agent_type = name, teammate_name = name, team_name = "session-sess-1" }));

    /// <summary><c>Stop</c> der Hauptsitzung (ohne <c>agent_id</c>); <paramref name="tasks"/> null = Feld fehlt.</summary>
    private void Stop(object[]? tasks = null, string session = Session)
    {
        if (tasks is null)
            _tracker.Apply(T.Hook("Stop", new { session_id = session, transcript_path = MainTranscript(session), stop_hook_active = false }));
        else
            _tracker.Apply(T.Hook("Stop", new { session_id = session, transcript_path = MainTranscript(session), stop_hook_active = false, background_tasks = tasks }));
    }

    private void MainPreToolUse() =>
        _tracker.Apply(T.Hook("PreToolUse", new { session_id = Session, transcript_path = _main, tool_name = "SendMessage", tool_use_id = "toolu_s1", tool_input = new { to = "alpha", message = "weiter" } }));

    /// <summary>Hintergrund-Agent der Hauptsitzung, der läuft, bis <see cref="SubagentStop"/> kommt.</summary>
    private void Spawn(string id, string toolUseId = "toolu_01")
    {
        Async(id, "Suche " + id, toolUseId);
        SubagentStart(id);
    }

    // ------------------------------------------------------------------ Stop

    [Fact]
    public void Stop_ohne_laufende_Agenten_meldet_fertig()
    {
        Start(Session);
        Prompt("los");
        Stop();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Stop_mit_laufendem_Subagenten_meldet_Warten_mit_Zahl_statt_fertig()
    {
        Start(Session);
        Prompt("los");
        Spawn("a1");
        Stop();
        Assert.Equal(Waiting(1), Assert.Single(_tracker.TakeNotices()));

        Prompt("noch einer");
        Spawn("a2", "toolu_02");
        Stop();
        Assert.Equal(Waiting(2), Assert.Single(_tracker.TakeNotices()));
        Assert.Contains(_log, l => l == "Stop der Hauptsitzung: 2 Agenten laufen, kein Hinweis „fertig“");
    }

    [Fact]
    public void Stop_mit_arbeitendem_Teammate_wartet_untaetige_zaehlen_nicht()
    {
        Start(Session);
        Prompt("Team");
        Teammate("t1", "alpha", "blue");
        Teammate("t2", "beta", "green");
        SubagentStop("t2", "beta");
        TeammateIdle("t2", "beta");
        Stop();
        Assert.Equal(Waiting(1), Assert.Single(_tracker.TakeNotices()));   // nur alpha arbeitet
    }

    [Fact]
    public void Stop_nur_mit_untaetigen_Teammates_meldet_fertig()
    {
        Start(Session);
        Prompt("Team");
        Teammate("t1", "alpha", "blue");
        Teammate("t2", "beta", "green");
        SubagentStop("t1", "alpha");
        TeammateIdle("t1", "alpha");
        SubagentStop("t2", "beta");    // Runde zu Ende, TeammateIdle noch nicht da
        Assert.Equal(("idle", "running"), (Summary("t1").State, Summary("t2").State));
        Stop();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Stop_nur_mit_Hintergrund_Shell_meldet_fertig()
    {
        Start(Session);
        Prompt("Server starten");
        Stop([new { id = "b1", type = "shell", status = "running", description = "npm run dev", command = "npm run dev" }]);
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Agent_einer_Hintergrund_Sitzung_zaehlt_nicht()
    {
        Start(Session);
        _tracker.Apply(T.Bg("SessionStart", new { session_id = "bg-1", source = "fork", transcript_path = MainTranscript("bg-1") }));
        _tracker.Apply(T.Bg("SubagentStart", new { session_id = "bg-1", transcript_path = MainTranscript("bg-1"), agent_id = "x1", agent_type = "Explore" }));
        Prompt("los");
        Stop();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Agent_einer_fremden_Sitzung_und_einer_frueheren_Hauptsitzung_zaehlt_nicht()
    {
        Start(Session);
        Spawn("a1");                                   // läuft nach /clear weiter, gehört der früheren Hauptsitzung
        Start(Session2, "clear");
        SubagentStart("f1", session: "fremd-1");        // fremde Sitzung im eigenen Prozess
        Assert.Equal(("running", false), (Summary("a1").State, Summary("a1").CurrentSession));
        Assert.Equal(("running", false), (Summary("f1").State, Summary("f1").CurrentSession));
        _tracker.TakeNotices();
        Prompt("los", Session2);
        Stop(session: Session2);
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Laufender_Workflow_ohne_laufenden_Agenten_zaehlt_als_einer()
    {
        Start(Session);
        Prompt("Workflow");
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Workflow", tool_use_id = "tu1",
            tool_input = new { name = "review" },
            tool_response = new { status = "async_launched", runId = "run42", taskId = "task42", workflowName = "review" },
        }));
        Stop();
        Assert.Equal(Waiting(1), Assert.Single(_tracker.TakeNotices()));
    }

    // ------------------------------------------------------------------ Rückfall

    [Fact]
    public void Rueckfall_meldet_fertig_nach_zehn_Sekunden_Ruhe()
    {
        Start(Session);
        Prompt("los");
        Spawn("a1");
        Stop();
        Assert.Equal(Waiting(1), Assert.Single(_tracker.TakeNotices()));

        _clock.Advance(30);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());          // der Agent läuft noch

        SubagentStop("a1");
        _clock.Advance(9.9);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());
        _clock.Advance(0.1);
        _tracker.Poll();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
        Assert.Contains(_log, l => l == "Hinweis „fertig“ nach dem Ende der Agenten (Rückfall nach 10 s Ruhe)");

        _clock.Advance(30);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());          // genau einmal
    }

    [Fact]
    public void Rueckfall_wartet_auf_den_letzten_Agenten()
    {
        Start(Session);
        Spawn("a1");
        Spawn("a2", "toolu_02");
        Stop();
        _tracker.TakeNotices();
        SubagentStop("a1");
        _clock.Advance(15);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());          // a2 läuft noch

        SubagentStop("a2");
        _clock.Advance(5);
        SubagentStart("a1");                           // a1 wird fortgesetzt, die Ruhe beginnt mit seinem Ende neu
        _clock.Advance(10);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());
        SubagentStop("a1");
        _clock.Advance(10);
        _tracker.Poll();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Rueckfall_nach_untaetigem_Teammate()
    {
        Start(Session);
        Teammate("t1", "alpha", "blue");
        Stop();
        Assert.Equal(Waiting(1), Assert.Single(_tracker.TakeNotices()));
        SubagentStop("t1", "alpha");
        TeammateIdle("t1", "alpha");
        _clock.Advance(10);
        _tracker.Poll();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Theory]
    [InlineData(false)]   // Meldung <task-notification> als UserPromptSubmit
    [InlineData(true)]
    public void Rueckfall_entfaellt_wenn_die_Hauptsitzung_binnen_zehn_Sekunden_wieder_arbeitet(bool preToolUse)
    {
        Start(Session);
        Prompt("los");
        Spawn("a1");
        Stop();
        _tracker.TakeNotices();
        SubagentStop("a1");
        _clock.Advance(3);
        if (preToolUse) MainPreToolUse();
        else Prompt(T.TaskNotification("a1", result: "fertig"));
        _clock.Advance(30);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());

        Stop();                                        // der spätere Stop entscheidet neu
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Meldung_des_letzten_Agenten_macht_gleich_wieder_arbeitend_und_der_Stop_meldet_fertig()
    {
        Start(Session);
        Prompt("los");
        Spawn("a1");
        Stop();
        _tracker.TakeNotices();
        Prompt(T.TaskNotification("a1", result: "fertig"));   // endet und arbeitet im selben Ereignis
        _clock.Advance(5);
        Stop();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
        _clock.Advance(30);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Kein_doppeltes_fertig_wenn_nach_dem_Rueckfall_ein_Stop_ohne_neue_Arbeit_kommt()
    {
        Start(Session);
        Teammate("t1", "alpha", "blue");
        Stop();
        _tracker.TakeNotices();
        SubagentStop("t1", "alpha");
        TeammateIdle("t1", "alpha");
        _clock.Advance(10);
        _tracker.Poll();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));

        _clock.Advance(2);
        T.Append(_main, T.AssistantText("msg_syn", "No response requested.", model: "<synthetic>"));
        _tracker.Poll();
        Stop();                                        // weder Hook noch Antwortzeile der Hauptsitzung seit dem Rückfall
        Assert.Empty(_tracker.TakeNotices());

        Prompt("weiter");                              // neue Arbeit: der nächste Stop meldet wieder
        Stop();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    // ------------------------------------------------------------------ Arbeit im Hauptprotokoll

    /// <summary>Untätig-Meldung eines Teammates im Hauptprotokoll in der gemessenen Form: Nutzereintrag
    /// „Another Claude session sent a message: &lt;teammate-message …&gt;{…idle_notification…}&lt;/teammate-message&gt;“,
    /// ohne Hook.</summary>
    private static string IdleNotificationLine(string name) => T.UserText(
        $"Another Claude session sent a message: <teammate-message teammate_id=\"{name}\" color=\"blue\">" +
        $"{{\"type\":\"idle_notification\",\"from\":\"{name}\",\"idleReason\":\"available\"}}</teammate-message>");

    [Fact]
    public void Lange_Antwort_des_Leads_auf_die_Untaetig_Meldung_meldet_fertig_erst_mit_ihrem_Stop()
    {
        Start(Session);
        Teammate("t1", "alpha", "blue");
        Stop();
        Assert.Equal(Waiting(1), Assert.Single(_tracker.TakeNotices()));
        SubagentStop("t1", "alpha");
        TeammateIdle("t1", "alpha");                   // die Ruhe beginnt

        var lines = new Dictionary<int, string>
        {
            [1] = IdleNotificationLine("alpha"),
            [5] = T.AssistantText("msg_lead", "Danke, alpha."),
            [9] = T.AssistantText("msg_lead", "Ich fasse zusammen …"),
            [13] = T.AssistantText("msg_lead", "… und schließe ab."),
        };
        for (var second = 1; second <= 16; second++)
        {
            _clock.Advance(1);
            if (lines.TryGetValue(second, out var line)) T.Append(_main, line);
            _tracker.Poll();
            Assert.Empty(_tracker.TakeNotices());      // kein „fertig“ mitten in der Antwort
        }

        Stop();                                        // das wirkliche Ende
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
        _clock.Advance(30);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());
    }

    [Theory]
    [InlineData("antwort")]     // Antwortzeile ohne Werkzeug (Modell, Nutzung)
    [InlineData("werkzeug")]    // Antwortzeile mit Werkzeugaufruf, das kein PreToolUse des Cockpits trifft
    [InlineData("ergebnis")]    // Ergebnis eines Werkzeugs der Hauptsitzung
    [InlineData("teammate")]
    public void Arbeit_im_Hauptprotokoll_nach_dem_Rueckfall_hebt_ihn_auf_und_der_Stop_meldet_wieder(string kind)
    {
        Start(Session);
        Teammate("t1", "alpha", "blue");
        Stop();
        _tracker.TakeNotices();
        SubagentStop("t1", "alpha");
        TeammateIdle("t1", "alpha");
        _clock.Advance(10);
        _tracker.Poll();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));   // Rückfall, noch vor der Arbeit

        _clock.Advance(2);
        T.Append(_main, kind switch
        {
            "antwort" => T.AssistantText("msg_lead", "Danke, alpha."),
            "werkzeug" => T.AssistantTool("msg_lead", "toolu_l1", "Read", new { file_path = @"C:\w\notizen.md" }),
            "ergebnis" => T.ToolResult("toolu_l1", "1 Notiz"),
            _ => IdleNotificationLine("alpha"),
        });
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());          // kein Hinweis, auch keine Leiste „wartet“
        Assert.False(_tracker.DoneHeld);

        _clock.Advance(1);
        Stop();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));   // zusammen zwei: das wirkliche Ende meldet wieder
    }


    [Theory]
    [InlineData("freigabe")]   // Freigabedialog der Hauptsitzung (PermissionRequest), offen bis zum Ende des Aufrufs
    [InlineData("werkzeug")]   // tool_use im Hauptprotokoll ohne tool_result (Bash, Build …; kein PreToolUse des Cockpits)
    public void Rueckfall_wartet_auf_offene_Freigabe_und_laufendes_Werkzeug_der_Hauptsitzung(string kind)
    {
        Start(Session);
        Teammate("t1", "alpha", "blue");
        Stop();
        _tracker.TakeNotices();
        SubagentStop("t1", "alpha");
        TeammateIdle("t1", "alpha");
        _clock.Advance(3);
        var input = new { command = "dotnet test" };
        if (kind == "freigabe")
            _tracker.Apply(T.Hook("PermissionRequest", new { session_id = Session, transcript_path = _main, tool_name = "Bash", tool_input = input }));
        else
            T.Append(_main, T.AssistantTool("msg_lead", "toolu_b1", "Bash", input));
        for (var second = 0; second < 30; second++)
        {
            _clock.Advance(1);
            _tracker.Poll();
            Assert.Empty(_tracker.TakeNotices());      // kein „fertig“ neben der Freigabe bzw. während das Werkzeug läuft
        }

        if (kind == "freigabe")
            _tracker.Apply(T.Hook("PostToolUse", new { session_id = Session, transcript_path = _main, tool_name = "Bash", tool_input = input, tool_use_id = "toolu_b1" }));
        else
            T.Append(_main, T.ToolResult("toolu_b1", "Bestanden"));
        _tracker.Poll();
        _clock.Advance(9.9);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());          // die Ruhe beginnt erst mit dem Ende
        _clock.Advance(0.1);
        _tracker.Poll();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Meldung_eines_Hintergrund_Agenten_im_Hauptprotokoll_setzt_die_Ruhe_zurueck()
    {
        Start(Session);
        Prompt("los");
        Spawn("a1");
        Stop();
        _tracker.TakeNotices();
        SubagentStop("a1");                            // die Ruhe beginnt
        _clock.Advance(5);
        T.Append(_main, T.UserText(T.TaskNotification("a1", result: "fertig")));   // Meldung im Protokoll, ohne Hook
        _tracker.Poll();
        _clock.Advance(9);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());          // 14 s nach dem Ende, 9 s nach der Meldung
        _clock.Advance(1);
        Stop();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Stop_liest_das_Hauptprotokoll_vor_der_Sperre_gegen_ein_zweites_fertig()
    {
        Start(Session);
        Teammate("t1", "alpha", "blue");
        Stop();
        _tracker.TakeNotices();
        SubagentStop("t1", "alpha");
        TeammateIdle("t1", "alpha");
        _clock.Advance(10);
        _tracker.Poll();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));   // Rückfall

        _clock.Advance(2);
        T.Append(_main, T.AssistantText("msg_lead", "Eine einzige Zeile."));
        Stop();                                        // Millisekunden danach, vor dem nächsten Takt
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void DoneHeld_gilt_vom_Stop_mit_Agenten_bis_fertig_neue_Arbeit_oder_Ende_der_Sitzung()
    {
        Start(Session);
        Assert.False(_tracker.DoneHeld);
        Prompt("los");
        Spawn("a1");
        Stop();
        Assert.True(_tracker.DoneHeld);                // Leiste „wartet“ gilt
        T.Append(_main, T.AssistantText("msg_lead", "spät gelesen"));
        _tracker.Poll();
        Assert.True(_tracker.DoneHeld);                // Arbeit im Protokoll setzt nur die Ruhe zurück
        Prompt("weiter");
        Assert.False(_tracker.DoneHeld);               // neue Arbeit
        Stop();
        Assert.True(_tracker.DoneHeld);
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason = "clear" }));
        Assert.False(_tracker.DoneHeld);               // /clear: es kommt kein „fertig“ mehr
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nach_dem_Rueckfall_und_neuer_Arbeit_meldet_der_naechste_Stop_wieder_fertig(bool preToolUse)
    {
        Start(Session);
        Spawn("a1");
        Stop();
        _tracker.TakeNotices();
        SubagentStop("a1");
        _clock.Advance(10);
        _tracker.Poll();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));

        if (preToolUse) MainPreToolUse();
        else Prompt("weiter");
        Stop();
        Assert.Equal(Done, Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Kein_Rueckfall_nach_dem_Ende_von_Claude_oder_der_Sitzung()
    {
        Start(Session);
        Spawn("a1");
        Stop();
        _tracker.TakeNotices();
        _tracker.ProcessExited();                      // beendet alle Agenten
        _tracker.Poll();
        _clock.Advance(30);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());

        Start(Session2);
        Spawn2("b1");
        Stop(session: Session2);
        Assert.Equal(Waiting(1), Assert.Single(_tracker.TakeNotices()));
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session2, transcript_path = _main2, reason = "prompt_input_exit" }));
        _tracker.TakeNotices();
        _tracker.Poll();
        _clock.Advance(30);
        _tracker.Poll();
        Assert.Empty(_tracker.TakeNotices());
    }

    /// <summary>Hintergrund-Agent der Sitzung <see cref="TrackerTestBase.Session2"/>.</summary>
    private void Spawn2(string id)
    {
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session2, transcript_path = _main2, tool_name = "Agent", tool_use_id = "toolu_b" + id,
            tool_input = new { description = "Suche " + id, prompt = "Erledige.", subagent_type = "Explore" },
            tool_response = new { isAsync = true, status = "async_launched", agentId = id, description = "Suche " + id, prompt = "Erledige." },
        }));
        SubagentStart(id, session: Session2);
    }
}
