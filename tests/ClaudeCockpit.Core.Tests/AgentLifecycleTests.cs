// AgentLifecycleTests.cs – Lebenslauf der Agenten im AgentTracker: Art (Subagent, Teammate), Anlage über den
//                          Agent-Aufruf, Zustände und Runden, Meldungen <task-notification>, Abgleich mit
//                          background_tasks, Sitzungen und Hinweise; Abgleich
//                          nach dem Wechsel der Hauptsitzung, Hauptsitzung ohne SessionStart; Versionen
//                          beim Wechsel der Hauptsitzung; späte Protokollzeilen nach dem Ende werden noch
//                          FinalReadGrace lang nachgelesen, auch nach ProcessExited, beim Ablauf der Frist noch ein
//                          letztes Mal; das Protokoll folgt einem Agenten nach /clear in den Ordner der neuen Sitzung, nur nach der Pfadregel, nicht für
//                          Workflow-Agenten, ohne doppelte Kennzahlen
//                          Runden je Agent – eine neue Runde nur nach dem
//                          Ende der laufenden (SubagentStop, Meldung, TeammateIdle, Endzustand), in beiden Reihenfolgen
//                          von Aufruf und SubagentStart; Spannen in der Detailansicht; Auftrag von außen und
//                          Arbeitszeile am Modell
// Stand: 2026-12-05
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentLifecycleTests : TrackerTestBase
{
    private const string Alpha = "aalpha-5432171543994897";
    private const string Team = "session-7e3cff90";

    private AgentSummary Agent(string id) => _tracker.Snapshot().Agents.Single(a => a.Id == id);

    private void Prompt(string prompt, string session = Session) =>
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = session, transcript_path = MainTranscript(session), prompt }));

    private void SubagentStart(string id, string type = "Explore", string session = Session) =>
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = session, transcript_path = MainTranscript(session), agent_id = id, agent_type = type }));

    private void SubagentStop(string id, string type = "Explore", string? message = null, string session = Session) =>
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = session, transcript_path = MainTranscript(session), agent_id = id, agent_type = type,
            last_assistant_message = message ?? $"{id} fertig",
        }));

    /// <summary><c>Stop</c> der Hauptsitzung (ohne <c>agent_id</c>); <paramref name="tasks"/> null = Feld fehlt.</summary>
    private void Stop(object[]? tasks, string session = Session)
    {
        if (tasks is null)
            _tracker.Apply(T.Hook("Stop", new { session_id = session, transcript_path = MainTranscript(session), stop_hook_active = false }));
        else
            _tracker.Apply(T.Hook("Stop", new { session_id = session, transcript_path = MainTranscript(session), stop_hook_active = false, background_tasks = tasks }));
    }

    private static object Listed(string id, string description = "Suche A") =>
        new { id, type = "subagent", status = "running", description, agent_type = "Explore" };

    /// <summary><c>SessionEnd</c> einer Sitzung (ohne <c>agent_id</c>) mit <c>reason</c>.</summary>
    private void SessionEnd(string reason, string session = Session) =>
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = session, transcript_path = MainTranscript(session), reason }));

    /// <summary>Teammate „alpha“ in der gemessenen Form: Aufruf, dann
    /// <c>SubagentStart</c> mit dem Namen als <c>agent_type</c>.</summary>
    private void SpawnAlpha()
    {
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_t1",
            tool_input = new { name = "alpha", description = "Schreibe alpha.txt", prompt = "Schreibe alpha.txt." },
            tool_response = new
            {
                status = "teammate_spawned", agentId = Alpha, teammate_id = "alpha@" + Team, agent_type = "general-purpose",
                name = "alpha", color = "blue", team_name = Team, tmux_pane_id = "in-process",
                resolvedModel = "claude-haiku-5-5", prompt = "Schreibe alpha.txt.",
            },
        }));
        SubagentStart(Alpha, "alpha");
    }

    private void AlphaIdle()
    {
        SubagentStop(Alpha, "alpha", "alpha.txt angelegt");
        _tracker.Apply(T.Hook("TeammateIdle", new { session_id = Session, agent_id = Alpha, agent_type = "alpha", teammate_name = "alpha", team_name = Team }));
    }

    // ------------------------------------------------------------------ Runden

    [Fact]
    public void Runden_zählen_nur_nach_Rundenende()
    {
        Start(Session);
        Async("a1");
        SubagentStart("a1");
        Assert.Equal(1, Agent("a1").Round);                             // erster Start ist keine neue Runde
        Assert.Null(Agent("a1").TeamKey);
        _clock.Advance(5);
        SubagentStop("a1", message: "r1");
        _clock.Advance(5);
        SubagentStart("a1");
        Assert.Equal(2, Agent("a1").Round);
        var rounds = _tracker.GetDetail("a1")!.Rounds;                 // Spannen kommen über RoundsFor
        Assert.Equal([1, 2], rounds.Select(r => r.Number));
        Assert.NotNull(rounds[0].Ended);
        Assert.Null(rounds[1].Ended);
    }

    [Fact]
    public void Runden_zählen_auch_mit_SubagentStart_vor_dem_Aufruf()   // Reihenfolge wechselt
    {
        Start(Session);
        SubagentStart("a1");
        Async("a1");
        Assert.Equal(1, Agent("a1").Round);
        _clock.Advance(5);
        SubagentStop("a1", message: "r1");
        _clock.Advance(5);
        SubagentStart("a1");
        Assert.Equal(2, Agent("a1").Round);
        var rounds = _tracker.GetDetail("a1")!.Rounds;
        Assert.Equal([1, 2], rounds.Select(r => r.Number));
        Assert.NotNull(rounds[0].Ended);
        Assert.Null(rounds[1].Ended);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Runden_eines_Teammates(bool startFirst)   // Start → Stop → TeammateIdle je Runde
    {
        Start(Session);
        if (startFirst) SubagentStart(Alpha, "alpha");
        SpawnAlpha();
        Assert.Equal(1, Agent(Alpha).Round);
        for (var round = 2; round <= 3; round++)
        {
            _clock.Advance(5);
            AlphaIdle();
            _clock.Advance(5);
            SubagentStart(Alpha, "alpha");
            Assert.Equal(round, Agent(Alpha).Round);
        }
        var rounds = _tracker.GetDetail(Alpha)!.Rounds;
        Assert.Equal([1, 2, 3], rounds.Select(r => r.Number));
        Assert.All(rounds.Take(2), r => Assert.NotNull(r.Ended));
        Assert.Null(rounds[2].Ended);

        _clock.Advance(5);
        AlphaIdle();
        Assert.Equal(3, Agent(Alpha).Round);
        Assert.All(_tracker.GetDetail(Alpha)!.Rounds, r => Assert.NotNull(r.Ended));
    }

    [Fact]
    public void Untätig_ohne_SubagentStop_beendet_die_Runde()   // TeammateIdle ist ein Rundenende (RoundSpan)
    {
        Start(Session);
        SpawnAlpha();
        _clock.Advance(5);
        _tracker.Apply(T.Hook("TeammateIdle", new { session_id = Session, agent_id = Alpha, teammate_name = "alpha" }));
        var idle = _tracker.GetDetail(Alpha)!.Rounds;
        Assert.Equal(_clock.Now, DateTimeOffset.Parse(Assert.Single(idle).Ended!, System.Globalization.CultureInfo.InvariantCulture));
        _clock.Advance(5);
        SubagentStart(Alpha, "alpha");
        Assert.Equal(2, Agent(Alpha).Round);
        var rounds = _tracker.GetDetail(Alpha)!.Rounds;
        Assert.Equal([1, 2], rounds.Select(r => r.Number));
        Assert.NotNull(rounds[0].Ended);
        Assert.Null(rounds[1].Ended);
    }

    [Fact]
    public void Auftrag_von_außen_nur_ohne_Auftrag_und_Arbeitszeile_mit_neuer_Version()
    {
        var model = new AgentModel("t1", AgentKind.Teammate, "alpha", _clock.Now);
        var v0 = model.Version;
        model.ApplyBriefing("Du bist alpha.\nTu X.");
        Assert.Equal(("Du bist alpha.\nTu X.", "Du bist alpha."), (model.Briefing, model.Task));
        Assert.True(model.Version > v0);
        model.ApplyBriefing("Anderer Auftrag.");
        Assert.Equal("Du bist alpha.\nTu X.", model.Briefing);

        var v1 = model.Version;
        model.AddWorkLine(AgentTracker.ArrivedPrefix + "Nachricht angekommen 10:00");
        Assert.Equal(AgentTracker.ArrivedPrefix + "Nachricht angekommen 10:00", model.Recent[^1]);
        Assert.True(model.Version > v1);
    }

    // ------------------------------------------------------------------ Anlage über den Aufruf

    [Fact]
    public void Start_vor_dem_Aufruf_ergibt_keine_zweite_Kachel()
    {
        Start(Session);
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1b2c3d4e5f60718", agent_type = "Explore" }));
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_01",
            tool_input = new { description = "Suche A", prompt = "Finde A.\nDetails.", subagent_type = "Explore" },
            tool_response = new { isAsync = true, status = "async_launched", agentId = "a1b2c3d4e5f60718", description = "Suche A", resolvedModel = "claude-haiku-5-5" },
        }));
        var a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("a1b2c3d4e5f60718", "subagent", "running", true), (a.Id, a.Kind, a.State, a.Background));
        Assert.Equal(("Suche A", "Suche A", "Finde A."), (a.Name, a.Description, a.Task));
    }

    [Fact]
    public void Hintergrund_Agent_wird_beim_PostToolUse_angelegt()
    {
        _clock.Advance(3);
        Async("a1", "Suche A");
        var a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("a1", "subagent", "running", true), (a.Id, a.Kind, a.State, a.Background));
        Assert.Equal(("Suche A", "Explore", "Suche A", "Erledige Suche A."), (a.Name, a.AgentType, a.Description, a.Task));
        Assert.Equal(_clock.Now, a.Started);   // Uhr des Trackers beim Apply
        Assert.Null(a.Finished);
        Assert.Equal(Session, a.SessionId);
    }

    [Fact]
    public void Vordergrund_Aufruf_legt_nichts_an_und_reichert_nur_an()
    {
        // Vordergrund: tool_response ohne isAsync, status completed, kommt erst am Ende des Agenten.
        var foreground = new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_05",
            tool_input = new { name = "prüfer", description = "Code prüfen", prompt = "Prüfe den Code.", subagent_type = "general-purpose" },
            tool_response = new { status = "completed", agentId = "f1", agentType = "general-purpose", content = Array.Empty<object>(), totalTokens = 10 },
        };
        _tracker.Apply(T.Hook("PostToolUse", foreground));
        Assert.Empty(_tracker.Snapshot().Agents);

        SubagentStart("f2", "general-purpose");
        _tracker.Apply(T.Hook("PostToolUse", foreground with { tool_response = foreground.tool_response with { agentId = "f2" } }));
        var a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("f2", "subagent", false), (a.Id, a.Kind, a.Background));
        Assert.Equal(("prüfer (general-purpose)", "Code prüfen", "Prüfe den Code."), (a.Name, a.Description, a.Task));
    }

    [Fact]
    public void Agent_Id_mit_Präfix_wird_erkannt()
    {
        SubagentStart("agent-a1");
        SubagentStop("a1");
        var a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("a1", "done"), (a.Id, a.State));
        Assert.NotNull(_tracker.GetDetail("a1"));
    }

    [Fact]
    public void Ausgelassene_Agententypen_bleiben_ausgelassen()
    {
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_s1",
            tool_input = new { description = "Statuszeile", prompt = "Richte die Statuszeile ein.", subagent_type = "statusline-setup" },
            tool_response = new { isAsync = true, status = "async_launched", agentId = "s1", description = "Statuszeile" },
        }));
        SubagentStart("s1", "statusline-setup");
        SubagentStop("s1", "statusline-setup");
        Assert.Empty(_tracker.Snapshot().Agents);
    }

    // ------------------------------------------------------------------ Teammates

    [Fact]
    public void Teammate_läuft_ruht_und_läuft_wieder()
    {
        SpawnAlpha();
        var a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("teammate", true, "alpha", "blue", Team), (a.Kind, a.Background, a.Name, a.Color, a.TeamName));
        Assert.Equal(("general-purpose", "running"), (a.AgentType, a.State));

        SubagentStop(Alpha, "alpha", "alpha.txt angelegt");
        Assert.Equal("running", Assert.Single(_tracker.Snapshot().Agents).State);   // SubagentStop beendet nur die Runde

        _tracker.Apply(T.Hook("TeammateIdle", new { session_id = Session, agent_id = Alpha, agent_type = "alpha", teammate_name = "alpha", team_name = Team }));
        Assert.Equal("idle", Assert.Single(_tracker.Snapshot().Agents).State);

        SubagentStart(Alpha, "alpha");
        a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("running", (DateTimeOffset?)null), (a.State, a.Finished));
        Assert.Equal("alpha.txt angelegt", _tracker.GetDetail(Alpha)!.Result);
    }

    [Fact]
    public void TeammateIdle_ohne_agent_id_findet_den_Teammate_über_den_Namen()
    {
        SpawnAlpha();
        SubagentStop(Alpha, "alpha");
        _tracker.Apply(T.Hook("TeammateIdle", new { session_id = Session, teammate_name = "alpha", team_name = Team }));
        Assert.Equal("idle", Assert.Single(_tracker.Snapshot().Agents).State);
    }

    [Fact]
    public void Alte_Teammate_Form_ohne_agentId()
    {
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_t2",
            tool_input = new { name = "alpha", description = "Schreibe alpha.txt", prompt = "Schreibe alpha.txt." },
            tool_response = new { status = "teammate_spawned", agent_id = "alpha@" + Team, name = "alpha", color = "blue", team_name = Team },
        }));
        Assert.DoesNotContain(_tracker.Snapshot().Agents, a => a.Id.Contains('@'));

        SubagentStart("aalpha-0123456789abcdef", "alpha");
        var t = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("aalpha-0123456789abcdef", "teammate", "alpha", true), (t.Id, t.Kind, t.Name, t.Background));
        Assert.Equal(("blue", Team), (t.Color, t.TeamName));
    }

    // ------------------------------------------------------------------ SubagentStart/SubagentStop

    [Fact]
    public void SubagentStop_ohne_Start_und_ohne_Typ_wird_ignoriert()
    {
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "x9", last_assistant_message = "intern" }));
        Assert.Empty(_tracker.Snapshot().Agents);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void SubagentStop_ohne_Start_mit_Typ_legt_fertig_an()
    {
        SubagentStop("x8", "Explore", "Ergebnis");
        var a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("x8", "done"), (a.Id, a.State));
        Assert.Equal("Ergebnis", _tracker.GetDetail("x8")!.Result);
    }

    [Fact]
    public void Fortgesetzter_Agent_läuft_wieder()
    {
        SubagentStart("a1");
        SubagentStop("a1");
        var a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal("done", a.State);
        Assert.NotNull(a.Finished);

        _clock.Advance(2);
        SubagentStart("a1");
        a = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(("running", (DateTimeOffset?)null), (a.State, a.Finished));
    }

    // ------------------------------------------------------------------ Meldungen <task-notification>

    [Fact]
    public void Meldung_completed_setzt_fertig_und_Ergebnis()
    {
        Async("a1");
        Prompt(T.TaskNotification("a1", "completed", result: "Ergebnis X"));
        Assert.Equal("done", Agent("a1").State);
        Assert.Equal(_clock.Now, Agent("a1").Finished);
        Assert.Equal("Ergebnis X", _tracker.GetDetail("a1")!.Result);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Eingefügte_Meldung_im_Nutzertext_ändert_den_Agenten_nicht()
    {
        // Der Nutzer zitiert einen Block mit der task-id eines laufenden Agenten (etwa aus einem Protokoll): Nur ein
        // Prompt, der mit dem Block (bzw. dem Vorspann) beginnt, ist eine Meldung von Claude.
        Async("a1", "Suche A");
        Prompt("Was bedeutet diese Meldung?\n" + T.TaskNotification("a1", "failed", result: "kaputt"));
        Assert.Equal("running", Agent("a1").State);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Hintergrund_Agent_endet_mit_Fehler_aus_der_Meldung()
    {
        Async("a1", "Suche A");
        Prompt(T.TaskNotification("a1", "failed", result: "Abgebrochen wegen Fehler"));
        Assert.Equal("error", Agent("a1").State);
        var n = Assert.Single(_tracker.TakeNotices());
        Assert.Equal(new TrackerNotice("agent-error", "a1", "Suche A", "failed"), n);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("killed")]
    public void Meldung_stopped_oder_killed_stoppt_ohne_Hinweis(string status)
    {
        Async("a1");
        Prompt(T.TaskNotification("a1", status));
        Assert.Equal("stopped", Agent("a1").State);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Unbekannter_Status_gilt_als_Fehler()
    {
        Async("a1");
        Prompt(T.TaskNotification("a1", "exploded"));
        Assert.Equal("error", Agent("a1").State);
        Assert.Equal(new TrackerNotice("agent-error", "a1", "Suche A", "exploded"), Assert.Single(_tracker.TakeNotices()));
    }

    [Fact]
    public void Fehler_wird_nur_beim_Übergang_gemeldet()
    {
        Async("a1");
        Prompt(T.TaskNotification("a1", "failed"));
        Prompt(T.TaskNotification("a1", "failed"));
        Assert.Single(_tracker.TakeNotices());
    }

    [Fact]
    public void SubagentStop_nach_Fehler_bleibt_Fehler()
    {
        Async("a1");
        Prompt(T.TaskNotification("a1", "failed"));
        SubagentStop("a1");
        Assert.Equal("error", Agent("a1").State);
    }

    [Fact]
    public void Fehler_aus_der_Meldung_nach_SubagentStop()
    {
        Async("a1");
        SubagentStop("a1");
        Assert.Equal("done", Agent("a1").State);
        Prompt(T.TaskNotification("a1", "failed"));
        Assert.Equal("error", Agent("a1").State);
        Assert.Equal("agent-error", Assert.Single(_tracker.TakeNotices()).Kind);
    }

    [Fact]
    public void Meldung_nach_SubagentStop_ändert_das_Ergebnis_der_Runde_nicht()
    {
        Async("a1");
        SubagentStop("a1", message: "Ergebnis aus dem Stopp");
        Prompt(T.TaskNotification("a1", "completed", result: "Ergebnis aus der Meldung"));
        var d = _tracker.GetDetail("a1")!;
        Assert.Equal("Ergebnis aus dem Stopp", d.Result);
        Assert.Single(d.Entries, e => e.Kind == "result");
    }

    [Fact]
    public void Zweite_Meldung_derselben_task_id_ist_eine_neue_Runde()
    {
        Async("a1");
        Prompt(T.TaskNotification("a1", "completed", result: "Runde 1"));
        Assert.Equal("done", Agent("a1").State);
        SubagentStart("a1");
        Assert.Equal("running", Agent("a1").State);
        Prompt(T.TaskNotification("a1", "completed", toolUseId: "toolu_send", result: "Runde 2"));
        Assert.Equal("done", Assert.Single(_tracker.Snapshot().Agents).State);
        var d = _tracker.GetDetail("a1")!;
        Assert.Equal(new[] { "Runde 1", "Runde 2" }, d.Entries.Where(e => e.Kind == "result").Select(e => e.Text));
        Assert.Equal("Runde 2", d.Result);
    }

    [Fact]
    public void Meldung_über_tool_use_id_wenn_task_id_unbekannt()
    {
        Async("a1", toolUseId: "toolu_01");
        Async("a2", "Suche B", toolUseId: "toolu_02");
        Prompt(T.TaskNotification("zz", "completed", toolUseId: "toolu_01"));
        Assert.Equal("done", Agent("a1").State);
        Assert.Equal("running", Agent("a2").State);
    }

    [Fact]
    public void Meldung_ohne_bekannten_Agenten_wird_ignoriert()
    {
        Prompt(T.TaskNotification("b526vcwsw", "failed", toolUseId: "toolu_bash", summary: "Background command \"npm test\" failed"));
        Assert.Empty(_tracker.Snapshot().Agents);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Meldung_ohne_Bezug_wird_ignoriert()
    {
        Async("a1");
        Prompt("<task-notification>\n<task-type>artifact-auto-react</task-type>\n<summary>Artefakt aktualisiert</summary>\n</task-notification>");
        Assert.Equal("running", Assert.Single(_tracker.Snapshot().Agents).State);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Bestätigung_des_Abbruchs_stoppt_sofort()
    {
        Async("a1", "Suche A");
        Async("a2", "Suche B", "toolu_02");
        Prompt("Background agent \"Suche A\" was stopped by the user.\n");
        Assert.Equal("stopped", Agent("a1").State);
        Assert.Equal(_clock.Now, Agent("a1").Finished);
        Assert.Equal("running", Agent("a2").State);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Bestätigung_des_Abbruchs_trifft_den_jüngsten_Agenten_gleicher_Beschreibung()
    {
        Async("a1", "Suche A");
        _clock.Advance(1);
        Async("a2", "Suche A", "toolu_02");   // gleiche Beschreibung, später gestartet
        Prompt("Background agent \"Suche A\" was stopped by the user.");
        Assert.Equal(("running", "stopped"), (Agent("a1").State, Agent("a2").State));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Spätes_Rundenende_ändert_einen_gestoppten_Agenten_nicht(bool processExited)
    {
        Start(Session);
        Async("a1", "Suche A");
        _clock.Advance(1);
        if (processExited) _tracker.ProcessExited();
        else Prompt("Background agent \"Suche A\" was stopped by the user.");
        var stopped = _tracker.GetDetail("a1")!;
        Assert.Equal("stopped", stopped.Summary.State);

        _clock.Advance(5);
        SubagentStop("a1", message: "Spätes Ergebnis");                                   // kommt erst nach dem Stopp an
        Prompt(T.TaskNotification("a1", "stopped", result: "Ergebnis aus der Meldung"));

        var after = _tracker.GetDetail("a1")!;
        Assert.Equal(("stopped", stopped.Summary.Finished), (after.Summary.State, after.Summary.Finished));   // Zeitpunkt bleibt
        Assert.Null(after.Result);
        Assert.DoesNotContain(after.Entries, e => e.Kind == "result");
        Assert.Equal(stopped.Summary.Version, after.Summary.Version);
    }

    [Fact]
    public void Neuer_Prozess_beendet_Teammates()   // SessionStart startup → ended
    {
        Start(Session);
        SpawnAlpha();                    // Teammate läuft (Runde offen, Finished leer)
        Async("a1", "Suche A");
        _clock.Advance(1);
        Start("sess-9", "startup");
        Assert.Equal(("ended", "stopped"), (Agent(Alpha).State, Agent("a1").State));
        Assert.Equal(_clock.Now, Agent(Alpha).Finished);
    }

    // ------------------------------------------------------------------ Abgleich mit background_tasks

    [Fact]
    public void Abgebrochener_Hintergrund_Agent_wird_gestoppt()
    {
        Async("a1");
        Stop([Listed("a1")]);
        Stop([]);
        _clock.Advance(4);
        _tracker.Poll();
        Assert.Equal("running", Agent("a1").State);
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Equal("stopped", Agent("a1").State);
        Assert.Equal(_clock.Now, Agent("a1").Finished);
    }

    [Fact]
    public void Fertiger_Agent_wird_beim_Abgleich_nicht_gestoppt()
    {
        Async("a1");
        Stop([Listed("a1")]);
        SubagentStop("a1");
        Stop([]);
        _clock.Advance(6);
        _tracker.Poll();
        Assert.Equal("done", Agent("a1").State);
    }

    [Fact]
    public void Wieder_gelisteter_Agent_bleibt_laufend()
    {
        Async("a1");
        Stop([Listed("a1")]);
        Stop([]);
        _clock.Advance(2);
        Stop([Listed("a1")]);
        _clock.Advance(5);
        _tracker.Poll();
        Assert.Equal("running", Agent("a1").State);
    }

    [Fact]
    public void Stop_ohne_background_tasks_ändert_nichts()
    {
        Async("a1");
        Stop([Listed("a1")]);
        Stop(null);
        _clock.Advance(6);
        _tracker.Poll();
        Assert.Equal("running", Agent("a1").State);
    }

    [Fact]
    public void Listen_aus_SubagentStop_werden_nicht_abgeglichen()     // die Liste bezieht sich auf die Elternsitzung
    {
        Async("a1");
        Stop([Listed("a1")]);
        SubagentStart("b1");
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = Session, transcript_path = _main, agent_id = "b1", agent_type = "Explore",
            last_assistant_message = "fertig", background_tasks = Array.Empty<object>(),
        }));
        _clock.Advance(6);
        _tracker.Poll();
        Assert.Equal(("running", "done"), (Agent("a1").State, Agent("b1").State));
    }

    [Fact]
    public void Teammates_und_unbekannte_Typen_im_Abgleich()            // type teammate zählt nie als Subagent
    {
        Async("a1");
        Async("a2", "Suche B", "toolu_02");
        SpawnAlpha();
        var monitor = new { id = "m1", type = "monitor", status = "running" };
        Stop([Listed("a1"), new { id = "a2", type = "teammate", status = "running" }, new { id = Alpha, type = "teammate", status = "running" }, monitor]);
        Stop([monitor]);
        _clock.Advance(6);
        _tracker.Poll();
        Assert.Equal(("stopped", "running", "running"), (Agent("a1").State, Agent("a2").State, Agent(Alpha).State));
    }

    [Fact]
    public void Fortgesetzter_Agent_beginnt_den_Abgleich_von_vorn()
    {
        Async("a1");
        Stop([Listed("a1")]);
        Prompt(T.TaskNotification("a1", "completed"));
        SubagentStart("a1");                  // neue Runde, etwa im Vordergrund – steht dann nicht in background_tasks
        Stop([]);
        _clock.Advance(6);
        _tracker.Poll();
        Assert.Equal("running", Agent("a1").State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]                         // ohne SessionStart übernimmt das Stop der neuen Sitzung
    public void Abgleich_beginnt_nach_dem_Wechsel_der_Hauptsitzung_von_vorn(bool sessionStart)
    {
        Start(Session);
        Async("a1");
        Stop([Listed("a1")]);
        SessionEnd("clear");
        if (sessionStart) Start(Session2, "clear");
        Stop([], Session2);                     // fehlt nur in der Liste der neuen Hauptsitzung (nach /clear nicht gemessen)
        _clock.Advance(6);
        _tracker.Poll();
        Assert.Equal((Session2, "running"), (_tracker.SessionId, Agent("a1").State));

        Stop([Listed("a1")], Session2);         // erst in der neuen Hauptsitzung gelistet, dann fehlend → gestoppt
        Stop([], Session2);
        _clock.Advance(5);
        _tracker.Poll();
        Assert.Equal("stopped", Agent("a1").State);
    }

    [Fact]
    public void Fehlender_Agent_zählt_nach_dem_Wechsel_der_Hauptsitzung_nicht_mehr_als_fehlend()
    {
        Start(Session);
        Async("a1");
        Stop([Listed("a1")]);
        Stop([]);                               // fehlt ab jetzt
        _clock.Advance(2);
        SessionEnd("clear");
        Start(Session2, "clear");
        _clock.Advance(6);
        _tracker.Poll();
        Assert.Equal("running", Agent("a1").State);
    }

    [Fact]
    public void Fremde_Sitzung_beendet_nichts_und_gleicht_nichts_ab()
    {
        Start(Session);
        Async("a1");
        Stop([Listed("a1")]);
        _tracker.TakeNotices();
        _tracker.Apply(T.Hook("Stop", new { session_id = "fremd", stop_hook_active = false, background_tasks = Array.Empty<object>() }));
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = "fremd", reason = "prompt_input_exit" }));
        _clock.Advance(6);
        _tracker.Poll();
        Assert.Equal("running", Agent("a1").State);
        Assert.Empty(_tracker.TakeNotices());
    }

    // ------------------------------------------------------------------ Sitzungen

    [Fact]
    public void Clear_hält_laufende_Agenten_in_ihrer_Gruppe()
    {
        Start(Session); Async("a1", "Suche A");
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, reason = "clear" }));
        _tracker.Apply(T.Hook("SessionStart", new { session_id = "sess-2", source = "clear", transcript_path = _main2 }));
        Assert.Equal("running", Assert.Single(_tracker.Snapshot().Agents).State);   // läuft nach /clear weiter
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = "sess-2", agent_id = "a1", agent_type = "general-purpose" }));
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = "sess-2", agent_id = "a1", last_assistant_message = "fertig" }));
        var snap = _tracker.Snapshot();
        var a = Assert.Single(snap.Agents);
        Assert.Equal(("done", "sess-1", false), (a.State, a.SessionId, a.CurrentSession));
        Assert.Equal("sess-2", snap.SessionId);
    }

    [Fact]
    public void Sitzungsende_stoppt_laufende_und_beendet_Teammates()
    {
        Start(Session);
        Async("a1", "Suche A");
        SpawnAlpha(); AlphaIdle();
        Async("a3", "Suche C", "toolu_03"); SubagentStop("a3");
        _tracker.TakeNotices();

        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason = "prompt_input_exit" }));
        Assert.Equal(("stopped", "ended", "done"), (Agent("a1").State, Agent(Alpha).State, Agent("a3").State));
        Assert.Contains(new TrackerNotice("session-end", null, null, "prompt_input_exit"), _tracker.TakeNotices());
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("resume")]
    public void SessionEnd_clear_oder_resume_ändert_keinen_Zustand(string reason)
    {
        Start(Session);
        Async("a1");
        SpawnAlpha(); AlphaIdle();
        _tracker.TakeNotices();
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason }));
        Assert.Equal(("running", "idle"), (Agent("a1").State, Agent(Alpha).State));
        Assert.Equal(new TrackerNotice("session-end", null, null, reason), Assert.Single(_tracker.TakeNotices()));
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("resume")]
    public void Ohne_SessionStart_wird_nach_clear_die_nächste_Sitzung_Hauptsitzung(string reason)   // ohne curl.exe fehlt SessionStart
    {
        Start(Session);
        Async("a1");
        SessionEnd(reason);
        _tracker.TakeNotices();
        Stop(null, Session2);
        Assert.Equal(Session2, _tracker.Snapshot().SessionId);
        Assert.Equal(new TrackerNotice("done", null, null, null), Assert.Single(_tracker.TakeNotices()));
        Assert.Equal(("running", false), (Agent("a1").State, Agent("a1").CurrentSession));   // wie SessionStart clear
        Assert.Equal(_main2, _tracker.MainTranscript);
    }

    [Fact]
    public void Ohne_SessionStart_wird_nach_dem_Prozessende_die_nächste_Sitzung_Hauptsitzung()
    {
        Start(Session);
        Async("a1");
        _tracker.ProcessExited();                   // „Neu starten“ ohne curl.exe: kein SessionStart des neuen Prozesses
        _tracker.TakeNotices();
        Assert.Equal("ended", _tracker.SessionState().NotReady);

        Stop(null, Session2);
        Assert.Equal(Session2, _tracker.Snapshot().SessionId);
        Assert.Equal(new TrackerNotice("done", null, null, null), Assert.Single(_tracker.TakeNotices()));
        Assert.True(_tracker.SessionState().Ready);  // „Sitzung beendet“ gilt nicht mehr
        Assert.Equal(("stopped", false), (Agent("a1").State, Agent("a1").CurrentSession));
        Assert.Equal(_main2, _tracker.MainTranscript);

        Stop(null, "sess-3");                       // das Fenster ist wieder zu
        Assert.Equal(Session2, _tracker.Snapshot().SessionId);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Theory]
    [InlineData(null, null)]                    // kein SessionEnd
    [InlineData(Session, "prompt_input_exit")]  // anderer Grund
    [InlineData("fremd", "clear")]              // SessionEnd einer fremden Sitzung
    public void Ohne_SessionEnd_clear_der_Hauptsitzung_bleibt_eine_andere_Sitzung_fremd(string? endSession, string? reason)
    {
        Start(Session);
        if (endSession is not null) SessionEnd(reason!, endSession);
        _tracker.TakeNotices();
        Stop(null, Session2);
        Assert.Equal(Session, _tracker.Snapshot().SessionId);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nach_dem_Wechsel_ist_eine_weitere_Sitzung_wieder_fremd(bool sessionStart)   // nur das nächste Ereignis
    {
        Start(Session);
        SessionEnd("clear");
        if (sessionStart) Start(Session2, "clear");
        else Stop(null, Session2);
        _tracker.TakeNotices();
        Stop(null, "sess-3");
        Assert.Equal(Session2, _tracker.Snapshot().SessionId);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Wechsel_der_Hauptsitzung_erhöht_die_Versionen_von_Agent_und_Lauf(bool sessionStart)
    {
        Start(Session);
        Async("a1", "Suche A");
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Workflow", tool_use_id = "toolu_wf",
            tool_input = new { name = "probe" },
            tool_response = new { status = "async_launched", runId = "wf_run1", taskId = "wtask1", workflowName = "probe" },
        }));
        var agent = _tracker.GetDetail("a1")!.Summary;
        var run = _tracker.GetWorkflow("wf_run1")!.Run;
        Assert.Equal((true, true), (agent.CurrentSession, run.CurrentSession));

        SessionEnd("clear");
        agent = _tracker.GetDetail("a1")!.Summary;
        run = _tracker.GetWorkflow("wf_run1")!.Run;
        if (sessionStart) Start(Session2, "clear");
        else Stop(null, Session2);

        var agentAfter = _tracker.GetDetail("a1")!.Summary;
        var runAfter = _tracker.GetWorkflow("wf_run1")!.Run;
        Assert.Equal((false, false), (agentAfter.CurrentSession, runAfter.CurrentSession));
        Assert.True(agentAfter.Version > agent.Version, $"Agent: {agent.Version} → {agentAfter.Version}");
        Assert.True(runAfter.Version > run.Version, $"Lauf: {run.Version} → {runAfter.Version}");
    }

    [Fact]
    public void Erstes_Setzen_der_Hauptsitzung_erhöht_die_Version_eines_Agenten_anderer_Sitzung()
    {
        SubagentStart("b1", session: "sess-0");   // mit agent_id: setzt die Hauptsitzung nicht
        var before = Agent("b1");
        Assert.True(before.CurrentSession);        // solange keine Hauptsitzung bekannt ist

        Prompt("Los");                             // erstes Ereignis ohne agent_id: Hauptsitzung sess-1 (kein startup)
        var after = Agent("b1");
        Assert.Equal(("running", false), (after.State, after.CurrentSession));
        Assert.True(after.Version > before.Version);

        var version = after.Version;
        Prompt("Weiter");                          // gleiche Hauptsitzung: kein Wechsel, keine neue Version
        Assert.Equal(version, Agent("b1").Version);
    }

    [Fact]
    public void Ereignis_eines_Agenten_setzt_die_Hauptsitzung_nach_clear_nicht()
    {
        Start(Session);
        SessionEnd("clear");
        SubagentStart("b1", session: Session2);
        Assert.Equal(Session, _tracker.Snapshot().SessionId);
        Stop(null, Session2);                   // erst das nächste Ereignis ohne agent_id übernimmt
        Assert.Equal(Session2, _tracker.Snapshot().SessionId);
    }

    [Fact]
    public void Cwd_und_Hauptprotokoll_nur_aus_der_Hauptsitzung()
    {
        Start(Session);
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, cwd = @"C:\Projekt", prompt = "Los." }));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, cwd = @"C:\Projekt\worktree", agent_id = "a1", agent_type = "Explore" }));
        _tracker.Apply(T.Hook("Stop", new { session_id = "fremd", transcript_path = _tmp.Combine("fremd.jsonl"), cwd = @"C:\Fremd" }));
        Assert.Equal(@"C:\Projekt", _tracker.Snapshot().Cwd);
        Assert.Equal(_main, _tracker.MainTranscript);
    }

    [Fact]
    public void Neuer_Prozess_stoppt_Agenten_früherer_Sitzungen()
    {
        Start(Session);
        Async("a1");
        Start("sess-9", "startup");
        Assert.Equal("stopped", Agent("a1").State);
    }

    [Fact]
    public void Prozessende_ohne_SessionEnd_stoppt_die_Agenten()
    {
        Start(Session);
        Async("a1", "Suche A");
        SpawnAlpha(); AlphaIdle();
        Async("a3", "Suche C", "toolu_03"); SubagentStop("a3");
        _tracker.TakeNotices();

        _clock.Advance(1);
        _tracker.ProcessExited();
        Assert.Equal(("stopped", "ended", "done"), (Agent("a1").State, Agent(Alpha).State, Agent("a3").State));
        Assert.Equal(_clock.Now, Agent("a1").Finished);
        Assert.NotNull(Agent(Alpha).Finished);
        Assert.Empty(_tracker.TakeNotices());

        var version = _tracker.Version;
        _tracker.ProcessExited();
        Assert.Equal(version, _tracker.Version);

        Start("sess-9", "startup");
        Assert.All(_tracker.Snapshot().Agents, a => Assert.False(a.CurrentSession));
    }

    [Fact]
    public void Fremde_Sitzung_wird_verarbeitet_aber_meldet_nichts()
    {
        Start("sess-1");
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = "fremd", agent_id = "f1", agent_type = "Explore" }));
        var f = Agent("f1");
        Assert.Equal(("fremd", false), (f.SessionId, f.CurrentSession));

        _tracker.Apply(T.Hook("Stop", new { session_id = "fremd", stop_hook_active = false }));
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = "fremd", prompt = T.TaskNotification("f1", "failed") }));
        Assert.Equal("error", Agent("f1").State);
        Assert.Empty(_tracker.TakeNotices());
        Assert.Equal("sess-1", _tracker.Snapshot().SessionId);
    }

    // ------------------------------------------------------------------ Protokoll nach /clear

    /// <summary>Protokoll eines Agenten im Ordner der Sitzung <see cref="Session2"/>:
    /// <c>&lt;tmp&gt;\projects\demo\sess-2\subagents\agent-&lt;id&gt;.jsonl</c>.</summary>
    private string MovedPath(string id) => _tmp.Combine("projects", "demo", Session2, "subagents", $"agent-{id}.jsonl");

    /// <summary><c>/clear</c>: <c>SessionEnd</c> clear der Sitzung <see cref="Session"/>, dann <c>SessionStart</c> clear
    /// der Sitzung <see cref="Session2"/>.</summary>
    private void Clear()
    {
        SessionEnd("clear");
        Start(Session2, "clear");
    }

    /// <summary><c>SubagentStop</c> in der Sitzung <see cref="Session2"/> mit <c>agent_transcript_path</c>.</summary>
    private void StopAt(string id, string agentTranscriptPath, string type = "general-purpose", string message = "fertig") =>
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = Session2, transcript_path = _main2, agent_id = id, agent_type = type,
            agent_transcript_path = agentTranscriptPath, last_assistant_message = message,
        }));

    /// <summary>Werkzeug-Hook eines Agenten (<c>PostToolUse</c> Bash) in der gemessenen Form:
    /// <c>session_id</c> und <c>transcript_path</c> der Hauptsitzung, dazu <c>agent_id</c>.</summary>
    private void AgentTool(string id, string session, string? transcriptPath = null) =>
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = session, transcript_path = transcriptPath ?? MainTranscript(session), agent_id = id,
            agent_type = "Explore", tool_name = "Bash", tool_use_id = "toolu_bash", tool_input = new { command = "dir" },
            tool_response = new { stdout = "" },
        }));

    private bool Followed() => _log.Any(line => line.StartsWith("Protokoll folgt der Sitzung", StringComparison.Ordinal));

    [Fact]
    public void Protokoll_folgt_dem_Agenten_nach_clear_in_den_Ordner_der_neuen_Sitzung()
    {
        // Rauchtest mit Claude Code 2.1.310 (2026-10-24): Auftrag und Anhänge in sess-1\subagents\, die einzige Antwort
        // mit Modell und usage nach /clear in sess-2\subagents\ (gleicher Dateiname); SubagentStop nennt den neuen Ort.
        Start(Session);
        SubagentStart("a1", "general-purpose");                  // ohne agent_transcript_path: Pfad aus sess-1
        Async("a1", "200 Zeilen");
        T.Append(SubagentPath("a1"), T.UserText("Schreibe 200 Zeilen."));
        _tracker.Poll();

        Clear();
        T.Append(MovedPath("a1"), T.AssistantText("m1", "1. Apfel", ctx: 39132, output: 4384, model: "claude-haiku-5-5"));
        _clock.Advance(16);
        StopAt("a1", MovedPath("a1"), message: "1. Apfel");
        _tracker.Poll();

        var a = Agent("a1");
        Assert.Equal(("done", Session, false), (a.State, a.SessionId, a.CurrentSession));   // bleibt „Frühere Sitzung“
        Assert.Equal((39132L, 4384L), (a.ContextTokens, a.OutputTokens));
        Assert.Contains("Protokoll folgt der Sitzung: Agent a1", _log);
        Assert.All(_log, line => Assert.DoesNotContain(_tmp.Root, line));                   // nie ein Pfad

        _clock.Advance(11);
        _tracker.Poll();
        Assert.True(IsClosed(SubagentPath("a1")));
        Assert.True(IsClosed(MovedPath("a1")));                                             // nach der Frist beide zu
    }

    [Fact]
    public void Neue_Runde_nach_clear_liest_im_Ordner_der_neuen_Sitzung()
    {
        // Die zweite Runde nach /clear beginnt mit SubagentStart ohne Pfad, aber mit der neuen
        // session_id; ihr Protokoll liegt unter sess-2\subagents\.
        Start(Session);
        Async("a1");
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."), T.AssistantText("m1", "Runde eins", ctx: 1000, output: 10));
        _tracker.Poll();
        SubagentStop("a1", message: "Runde eins");
        _clock.Advance(11);
        _tracker.Poll();                                          // Frist vorbei, Tailer zu

        Clear();
        T.Append(MovedPath("a1"), T.UserText("[SYSTEM NOTIFICATION] Befehl fertig."),
                 T.AssistantTool("m2", "toolu_r2", "Read", new { file_path = @"C:\x.txt" }, ctx: 43583, output: 88));
        SubagentStart("a1", "general-purpose", Session2);         // transcript_path = _main2, session_id = sess-2
        _tracker.Poll();

        var a = Agent("a1");
        Assert.Equal(("running", 43583L, 98L, 1), (a.State, a.ContextTokens, a.OutputTokens, a.Tools));
        Assert.Equal(Session, a.SessionId);
    }

    [Fact]
    public void Ohne_Datei_im_Ordner_der_neuen_Sitzung_bleibt_das_alte_Protokoll()
    {
        Start(Session);
        Async("a1");
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."));
        _tracker.Poll();

        Clear();
        AgentTool("a1", Session2);                                // abgeleitet wird nur, was schon da ist
        T.Append(SubagentPath("a1"), T.AssistantText("m1", "noch alt", ctx: 1000, output: 10));
        _tracker.Poll();
        Assert.Equal((1000L, "noch alt"), (Agent("a1").ContextTokens, Agent("a1").LastText));
        Assert.False(Followed());

        T.Append(SubagentPath("a1"), T.AssistantTool("m2", "toolu_alt", "Read", new { file_path = @"C:\alt.txt" }, ctx: 1500, output: 5));
        T.Append(MovedPath("a1"), T.AssistantText("m3", "jetzt neu", ctx: 2000, output: 20));
        AgentTool("a1", Session2);                                // jetzt ist sie da: Umzug noch während des Laufs,
        _tracker.Poll();                                          // vorher die alte Datei zu Ende (m2 noch ungelesen)
        var a = Agent("a1");
        Assert.Equal(("running", 2000L, 35L, 1, "jetzt neu"), (a.State, a.ContextTokens, a.OutputTokens, a.Tools, a.LastText));
    }

    [Fact]
    public void SubagentStop_nennt_den_neuen_Ort_bevor_die_Datei_da_ist()   // letzte Zeilen erst nach dem Hook (2.1.309)
    {
        Start(Session);
        Async("a1");
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."));
        _tracker.Poll();

        Clear();
        StopAt("a1", MovedPath("a1"), message: "1. Apfel");       // Claudes Angabe gilt auch ohne Datei
        _clock.Advance(0.3);
        T.Append(MovedPath("a1"), T.AssistantText("m1", "1. Apfel", ctx: 39132, output: 4384));
        _tracker.Poll();

        var a = Agent("a1");
        Assert.Equal(("done", 39132L, 4384L), (a.State, a.ContextTokens, a.OutputTokens));
    }

    [Fact]
    public void Workflow_Agent_folgt_der_Sitzung_nicht()            // eigener Ordner je Lauf
    {
        Start(Session);
        var own = _tmp.Combine("projects", "demo", Session, "subagents", "workflows", "wf_run1", "agent-w1.jsonl");
        T.Append(own, T.UserText("Prüfe A."), T.AssistantText("m1", "eins", ctx: 1000, output: 10));
        _tracker.Apply(T.Hook("SubagentStart", new
        {
            session_id = Session, transcript_path = _main, agent_id = "w1", agent_type = "workflow-subagent", agent_transcript_path = own,
        }));
        _tracker.Poll();

        Clear();
        T.Append(MovedPath("w1"), T.AssistantText("m2", "fremd", ctx: 9999, output: 99));
        AgentTool("w1", Session2);                                 // abgeleitet: die Datei wäre da
        StopAt("w1", MovedPath("w1"), "workflow-subagent");        // ausdrücklich genannt
        _tracker.Poll();

        var a = Agent("w1");
        Assert.Equal(("workflow-agent", 1000L, 10L), (a.Kind, a.ContextTokens, a.OutputTokens));
        Assert.False(Followed());

        // Auch ein Subagent zieht nicht in einen Workflow-Ordner (dort liest nur der Workflow-Teil).
        Async("a1");
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."), T.AssistantText("m1", "eins", ctx: 1000, output: 10));
        _tracker.Poll();
        var wf = _tmp.Combine("projects", "demo", Session2, "subagents", "workflows", "wf_run2", "agent-a1.jsonl");
        T.Append(wf, T.AssistantText("m2", "fremd", ctx: 9999, output: 99));
        StopAt("a1", wf);
        _tracker.Poll();
        Assert.Equal(("subagent", 1000L), (Agent("a1").Kind, Agent("a1").ContextTokens));
        Assert.False(Followed());
    }

    [Fact]
    public void Pfad_der_neuen_Sitzung_nur_nach_der_Pfadregel()     // Gerätepfade gesperrt
    {
        Start(Session);
        Async("a1");
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."));
        _tracker.Poll();

        Clear();
        T.Append(MovedPath("a1"), T.AssistantText("m2", "über Gerätepfad", ctx: 9999, output: 99));   // die Datei gibt es
        AgentTool("a1", Session2, @"\\?\" + _main2);               // abgeleitet aus einem gesperrten transcript_path
        StopAt("a1", @"\\?\" + MovedPath("a1"));                   // gesperrtes agent_transcript_path
        T.Append(SubagentPath("a1"), T.AssistantText("m1", "alt", ctx: 1000, output: 10));
        _tracker.Poll();

        var a = Agent("a1");
        Assert.Equal(("done", 1000L, 10L), (a.State, a.ContextTokens, a.OutputTokens));   // weiter die alte Datei
        Assert.Contains("Pfad gesperrt: Agent a1", _log);
        Assert.False(Followed());
    }

    [Fact]
    public void Keine_doppelten_Kennzahlen_nach_dem_Umzug()
    {
        Start(Session);
        Async("a1");
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."),
                 T.AssistantTool("m1", "toolu_r1", "Read", new { file_path = @"C:\a.txt" }, ctx: 1000, output: 10),
                 T.ToolResult("toolu_r1", "a"));
        _tracker.Poll();

        Clear();
        T.Append(MovedPath("a1"), T.AssistantText("m2", "zwei", ctx: 2000, output: 20));
        AgentTool("a1", Session2);
        _tracker.Poll();
        var moved = Agent("a1");
        Assert.Equal((2000L, 30L, 1, 0), (moved.ContextTokens, moved.OutputTokens, moved.Tools, moved.PendingTools));

        // Ein verspätetes Ereignis der alten Sitzung holt den Agenten nicht zurück: Die alte Datei würde von vorn gelesen.
        AgentTool("a1", Session);
        T.Append(MovedPath("a1"), T.AssistantText("m3", "drei", ctx: 3000, output: 30));
        _tracker.Poll();
        StopAt("a1", MovedPath("a1"), message: "drei");
        _tracker.Poll();

        var a = Agent("a1");
        Assert.Equal((3000L, 60L, 1, 0), (a.ContextTokens, a.OutputTokens, a.Tools, a.PendingTools));
        Assert.Single(_log, line => line.StartsWith("Protokoll folgt der Sitzung", StringComparison.Ordinal));
        Assert.Equal(["briefing", "tool", "text", "text", "result"], _tracker.GetDetail("a1")!.Entries.Select(e => e.Kind));   // nichts doppelt
    }

    [Fact]
    public void Kopierte_Zeilen_im_neuen_Protokoll_zählen_nicht_doppelt()   // nicht beobachtet; Werkzeuge je tool_use_id
    {
        Start(Session);
        Async("a1");
        var tool = T.AssistantTool("m1", "toolu_r1", "Read", new { file_path = @"C:\a.txt" }, ctx: 1000, output: 10);
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."), tool, T.ToolResult("toolu_r1", "a"));
        _tracker.Poll();

        Clear();
        T.Append(MovedPath("a1"), tool, T.ToolResult("toolu_r1", "a"), T.AssistantText("m2", "zwei", ctx: 2000, output: 20));
        StopAt("a1", MovedPath("a1"), message: "zwei");

        var a = Agent("a1");
        Assert.Equal((2000L, 30L, 1, 0), (a.ContextTokens, a.OutputTokens, a.Tools, a.PendingTools));
        Assert.Single(_tracker.GetDetail("a1")!.Entries, e => e.Kind == "tool");
    }

    [Fact]
    public void Spätes_SubagentStop_nach_der_Frist_liest_das_neue_Protokoll_noch_eine_Frist_lang()
    {
        Start(Session);
        Async("a1");
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."));
        _tracker.Poll();

        Clear();
        Prompt(T.TaskNotification("a1", result: "1. Apfel"), Session2);   // fertig aus der Meldung, vor dem SubagentStop
        _clock.Advance(11);
        _tracker.Poll();
        Assert.True(IsClosed(SubagentPath("a1")));                         // Frist der alten Datei vorbei

        T.Append(MovedPath("a1"), T.AssistantText("m1", "1. Apfel", ctx: 39132, output: 4384));
        StopAt("a1", MovedPath("a1"), message: "1. Apfel");
        _tracker.Poll();
        var a = Agent("a1");
        Assert.Equal(("done", 39132L, 4384L), (a.State, a.ContextTokens, a.OutputTokens));
        Assert.Equal("1. Apfel", _tracker.GetDetail("a1")!.Result);

        _clock.Advance(11);
        _tracker.Poll();
        Assert.True(IsClosed(MovedPath("a1")));
    }

    [Fact]
    public void Teammate_folgt_der_Sitzung_wie_ein_Subagent()          // Teammates über /clear hinaus nicht gemessen
    {
        Start(Session);
        SpawnAlpha();
        T.Append(SubagentPath(Alpha), T.UserText("Schreibe alpha.txt."));
        _tracker.Poll();

        Clear();
        T.Append(MovedPath(Alpha), T.AssistantText("m1", "alpha.txt angelegt", ctx: 5000, output: 50));
        StopAt(Alpha, MovedPath(Alpha), "alpha", "alpha.txt angelegt");

        var a = Agent(Alpha);
        Assert.Equal(("teammate", "running", 5000L, 50L), (a.Kind, a.State, a.ContextTokens, a.OutputTokens));
    }

    // ------------------------------------------------------------------ Hinweise, Zähler, Version

    [Fact]
    public void Stop_der_Hauptsitzung_meldet_fertig_genau_einmal()
    {
        Start(Session);
        Stop(null);
        Assert.Equal(new TrackerNotice("done", null, null, null), Assert.Single(_tracker.TakeNotices()));
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Protokoll_nennt_nur_Art_und_Kennung()                    // Global Constraints: nie Pfade, Aufträge, Namen
    {
        var wfDir = _tmp.Combine("projects", "demo", Session, "subagents", "workflows", "wf_run42");
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Workflow", tool_use_id = "tu1",
            tool_input = new { name = "geheim-workflow" },
            tool_response = new { status = "async_launched", runId = "run42", workflowName = "geheim-workflow", transcriptDir = wfDir },
        }));
        Async("a1", "Suche A");
        Assert.Contains("Agent angelegt: subagent a1", _log);
        Assert.Contains("Workflow gestartet: run42", _log);
        Assert.All(_log, line => Assert.DoesNotContain(_tmp.Root, line));
        Assert.All(_log, line => Assert.DoesNotContain("Erledige", line));
        Assert.All(_log, line => Assert.DoesNotContain("geheim", line));
    }

    [Fact]
    public void Aktive_zählen_läuft_und_untätig()
    {
        Async("a1");
        SpawnAlpha(); AlphaIdle();
        Async("a3", "Suche C", "toolu_03"); SubagentStop("a3");
        var snap = _tracker.Snapshot();
        Assert.Equal(("running", "idle", "done"), (Agent("a1").State, Agent(Alpha).State, Agent("a3").State));
        Assert.Equal(2, snap.ActiveCount);
    }

    [Fact]
    public void Version_des_Agenten_steigt_bei_Zustandswechsel_ohne_Protokollzeile()
    {
        SpawnAlpha();
        var versions = new List<int> { Agent(Alpha).Version };
        SubagentStop(Alpha, "alpha", "Runde 1");                                 // Ende der Runde
        versions.Add(Agent(Alpha).Version);
        _tracker.Apply(T.Hook("TeammateIdle", new { session_id = Session, agent_id = Alpha, teammate_name = "alpha" }));   // untätig
        versions.Add(Agent(Alpha).Version);
        SubagentStart(Alpha, "alpha");                                           // läuft wieder
        versions.Add(Agent(Alpha).Version);

        Async("a1");
        versions.Add(Agent("a1").Version);
        Prompt(T.TaskNotification("a1", "failed"));                               // Fehler aus der Meldung
        var afterError = Agent("a1").Version;

        for (var i = 1; i < 4; i++) Assert.True(versions[i] > versions[i - 1], $"Schritt {i}: {versions[i - 1]} → {versions[i]}");
        Assert.True(afterError > versions[4]);
        Assert.False(File.Exists(SubagentPath(Alpha)));   // keine Protokollzeile im Spiel
    }

    // ------------------------------------------------------------------ Nachlesen nach dem Ende

    /// <summary>Letzte Antwort eines Agenten wie in Claude Code 2.1.309 (Lauf mit echtem Claude Code, 2026-10-23;
    /// gekürzt auf die gelesenen Felder): Modell, Text „eins“, Kontext 2 + 40 345 Tokens, Ausgabe 70.</summary>
    private const string LateAnswer =
        """{"type":"assistant","isSidechain":true,"agentId":"aa73b4c6748bf30e7","timestamp":"2026-10-23T19:45:18.385Z","message":{"id":"msg_011CgKk4ejd7YZRdiyQAGhWW","type":"message","role":"assistant","model":"claude-haiku-5-5","content":[{"type":"text","text":"eins"}],"stop_reason":"end_turn","usage":{"input_tokens":2,"cache_creation_input_tokens":40345,"cache_read_input_tokens":0,"output_tokens":70}}}""";

    [Fact]
    public void Späte_Protokollzeilen_nach_dem_SubagentStop_werden_noch_nachgelesen()
    {
        // Gemessen (2.1.309): SubagentStop kommt 0,05–0,25 s vor den letzten Zeilen des Agentenprotokolls.
        Start(Session);
        SubagentStart("a1");
        T.Append(SubagentPath("a1"), T.UserText("Finde A."));
        _tracker.Poll();
        _clock.Advance(1);
        SubagentStop("a1", message: "Ergebnis laut Hook");
        var stopped = Agent("a1");
        Assert.Equal(("done", null, 0L, 0L), (stopped.State, stopped.Model, stopped.ContextTokens, stopped.OutputTokens));
        Assert.True(IsClosed(SubagentPath("a1")) is false, "Der Tailer bleibt nach dem Ende offen.");

        _clock.Advance(0.3);
        T.Append(SubagentPath("a1"), LateAnswer);
        Assert.True(_tracker.Poll());
        var late = Agent("a1");
        Assert.Equal(("Haiku 5.5", 40347L, 70L, "eins"), (late.Model, late.ContextTokens, late.OutputTokens, late.LastText));
        Assert.True(late.Version > stopped.Version);
        Assert.Equal(("done", stopped.Finished), (late.State, late.Finished));   // Zustand und Endzeit bleiben
        Assert.Equal("Ergebnis laut Hook", _tracker.GetDetail("a1")!.Result);    // Ergebnis bleibt

        // Nach FinalReadGrace (10 s ab dem Ende) wird nicht mehr gelesen, der Tailer ist zu.
        _clock.Advance(9.8);
        _tracker.Poll();
        Assert.True(IsClosed(SubagentPath("a1")));
        T.Append(SubagentPath("a1"), T.AssistantText("m9", "noch später", ctx: 50000, output: 5));
        _clock.Advance(1);
        Assert.False(_tracker.Poll());
        Assert.Equal((40347L, 70L, "eins"), (Agent("a1").ContextTokens, Agent("a1").OutputTokens, Agent("a1").LastText));
    }

    [Fact]
    public void Beim_Ablauf_der_Frist_wird_noch_einmal_gelesen()   // Zeilen zwischen dem letzten Takt und der Frist
    {
        Start(Session);
        SubagentStart("a1");
        T.Append(SubagentPath("a1"), T.UserText("Finde A."));
        _tracker.Poll();
        SubagentStop("a1", message: "Ergebnis laut Hook");
        _clock.Advance(9.9);
        Assert.False(_tracker.Poll());                     // letzter Takt vor der Frist, nichts Neues
        T.Append(SubagentPath("a1"), LateAnswer);          // kommt danach auf die Platte
        _clock.Advance(0.3);                               // 10,2 s nach dem Ende: Frist abgelaufen
        Assert.True(_tracker.Poll());
        Assert.Equal(("done", "Haiku 5.5", 40347L), (Agent("a1").State, Agent("a1").Model, Agent("a1").ContextTokens));
        Assert.True(IsClosed(SubagentPath("a1")));          // danach zu
    }

    [Fact]
    public void ProcessExited_beendet_das_Nachlesen_nicht()   // Claudes letzte Zeilen stehen schon auf der Platte
    {
        Start(Session);
        SubagentStart("a1");
        SubagentStart("a2");
        SubagentStop("a1", message: "a1 fertig");
        _tracker.ProcessExited();   // a2 wird gestoppt; a1 ist schon fertig
        Assert.Equal(("done", "stopped"), (Agent("a1").State, Agent("a2").State));

        _clock.Advance(1);
        T.Append(SubagentPath("a1"), LateAnswer);
        T.Append(SubagentPath("a2"), T.AssistantText("m2", "halb fertig", ctx: 1234, output: 7, model: "claude-opus-5-5"));
        Assert.True(_tracker.Poll());
        Assert.Equal(("done", "Haiku 5.5", 40347L), (Agent("a1").State, Agent("a1").Model, Agent("a1").ContextTokens));
        Assert.Equal(("stopped", "Opus 5.5", 1234L), (Agent("a2").State, Agent("a2").Model, Agent("a2").ContextTokens));

        _clock.Advance(10);
        _tracker.Poll();
        Assert.True(IsClosed(SubagentPath("a1")));
        Assert.True(IsClosed(SubagentPath("a2")));
    }
}
