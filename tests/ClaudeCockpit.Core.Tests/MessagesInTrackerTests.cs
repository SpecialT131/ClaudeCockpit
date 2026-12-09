// MessagesInTrackerTests.cs
// Stand: 2026-12-05
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Messages;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Tests;

public sealed class MessagesInTrackerTests : TrackerTestBase
{
    private const string RunId = "wf_run42";
    private const string RunTask = "w42";

    private IReadOnlyList<MessageItemDto> Items => _tracker.GetMessages().Items;

    /// <summary><c>SubagentStart</c> der Hauptsitzung mit <c>agent_type</c> „Explore“ (Protokoll unter
    /// <see cref="TrackerTestBase.SubagentPath"/>).</summary>
    private void Spawned(string id) =>
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = id, agent_type = "Explore" }));

    private void Prompt(string text) =>
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, prompt = text }));

    private void Stop() =>
        _tracker.Apply(T.Hook("Stop", new { session_id = Session, transcript_path = _main, stop_hook_active = false }));

    private void SubagentStop(string id, string type, string? message, string session = Session) =>
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = session, transcript_path = MainTranscript(session), agent_id = id, agent_type = type,
            last_assistant_message = message,
        }));

    private string WfDir(string runId) => _tmp.Combine("projects", "demo", Session, "subagents", "workflows", runId);

    /// <summary><c>PostToolUse</c> Workflow der Hauptsitzung (Form wie <c>WorkflowTests.Launch</c>).</summary>
    private void LaunchWorkflow(string runId = RunId, string taskId = RunTask, string toolUseId = "toolu_wf1") =>
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Workflow", tool_use_id = toolUseId,
            tool_input = new { name = "probe", args = new { } },
            tool_response = new
            {
                status = "async_launched", taskId, taskType = "local_workflow", workflowName = "probe", runId,
                transcriptDir = WfDir(runId),
            },
        }));

    private static string Journal(string type, string agentId, string? label = null, string? result = null)
    {
        var d = new Dictionary<string, object?> { ["type"] = type, ["key"] = "v2:" + agentId, ["agentId"] = agentId };
        if (label is not null) d["label"] = label;
        if (result is not null) d["result"] = result;
        return JsonSerializer.Serialize(d);
    }

    private void PollLater()
    {
        _clock.Advance(1);
        _tracker.Poll();
    }

    /// <summary><c>SubagentStart</c> einer bekannten Kennung mit eigenem <c>agent_type</c> (Teammates: ihr Name).</summary>
    private void Restarted(string id, string type) =>
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = id, agent_type = type }));

    /// <summary><c>TeammateIdle</c> eines Teammates der Sitzung <see cref="TrackerTestBase.Session"/>.</summary>
    private void Idle(string id, string name) =>
        _tracker.Apply(T.Hook("TeammateIdle", new { session_id = Session, transcript_path = _main, agent_id = id, teammate_name = name }));

    /// <summary>Ende einer Runde eines Teammates wie gemessen: <c>SubagentStop</c> mit Text, dann <c>TeammateIdle</c>.</summary>
    private void RoundDone(string id, string name, string result)
    {
        SubagentStop(id, name, result);
        Idle(id, name);
    }

    /// <summary>Teammate mit seinem Auftrag als erstem <c>&lt;teammate-message&gt;</c> im Protokoll, gelesen.</summary>
    private string TeammateWithBriefing(string id, string name, string color, string briefing = "Du bist dabei.\nWarte.")
    {
        Teammate(id, name, color);
        var path = SubagentPath(id);
        T.Append(path, T.TeammateMsg("team-lead", "Teammate " + name, briefing));
        PollLater();
        return path;
    }

    private MessageItemDto FollowUp(string text) => Items.Single(i => i.Kind == "follow-up" && i.Text == text);

    private static string WorkLine(DateTimeOffset at) =>
        AgentTracker.ArrivedPrefix + "Nachricht angekommen " + at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ ▶ Auftrag

    [Fact]
    public void Auftrag_ist_ein_Eintrag_mit_Aufrufer()
    {
        Start(Session);
        Async("a1", "Suche A");
        var brief = Assert.Single(Items);
        Assert.Equal(("briefing", "main", "Haupt", "a1", "Suche A"), (brief.Kind, brief.From.Key, brief.From.Name, brief.To.Key, brief.To.Name));
        Assert.Equal(("Suche A", "Erledige Suche A.\nDetails.", 1, Session, true), (brief.Summary, brief.Text, brief.Round, brief.SessionId, brief.CurrentSession));
        Assert.Null(brief.Delivery);

        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A.\nDetails."));   // derselbe Auftrag im Protokoll
        PollLater();
        Assert.Single(Items, i => i.Kind == "briefing" && i.To.Key == "a1");

        // Aufrufer ist ein Teammate: PostToolUse Agent async_launched mit dessen agent_id
        Teammate("t1", "alpha", "blue");
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "t1", agent_type = "alpha", tool_name = "Agent", tool_use_id = "toolu_a2",
            tool_input = new { description = "Suche B", prompt = "Erledige Suche B.", subagent_type = "Explore" },
            tool_response = new { isAsync = true, status = "async_launched", agentId = "a2", description = "Suche B" },
        }));
        var fromTeammate = Items.Single(i => i.Kind == "briefing" && i.To.Key == "a2");
        Assert.Equal(("t1", "alpha", "blue"), (fromTeammate.From.Key, fromTeammate.From.Name, fromTeammate.From.Color));

        // Vordergrund-Agent: der Aufrufer kommt aus dem PreToolUse (PendingSpawn.CallerId)
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "t1", agent_type = "alpha", tool_name = "Agent", tool_use_id = "toolu_f1",
            tool_input = new { description = "Code prüfen", prompt = "Prüfe den Code.\nGenau.", subagent_type = "general-purpose" },
        }));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "f1", agent_type = "general-purpose" }));
        Assert.DoesNotContain(Items, i => i.To.Key == "f1");            // Auftrag erst aus dem Protokoll
        var callerVersion = Summary("t1").Version;
        T.Append(SubagentPath("f1"), T.UserText("Prüfe den Code.\nGenau."));
        PollLater();
        var foreground = Items.Single(i => i.Kind == "briefing" && i.To.Key == "f1");
        Assert.Equal(("t1", "Prüfe den Code.\nGenau.", 1), (foreground.From.Key, foreground.Text, foreground.Round));
        Assert.True(Summary("t1").Version > callerVersion);            // der Aufrufer ist beteiligt
        Assert.Equal("briefing", Assert.Single(Assert.Single(_tracker.GetDetail("f1")!.Rounds).Items).Kind);
    }

    // ------------------------------------------------------------------ ◀ Rundenende

    [Fact]
    public void Rundenenden_der_Teammates_nur_in_ihren_Runden()   // in der Zeitleiste nur bei Subagenten
    {
        Start(Session);
        Teammate("aalpha-1", "alpha", "blue");
        _clock.Advance(3);
        var before = Summary("aalpha-1").Version;
        SubagentStop("aalpha-1", "alpha", "Teil erledigt");
        Assert.DoesNotContain(Items, i => i.Kind == "result");
        Assert.Contains(Items, i => i.Kind == "briefing" && i.To.Key == "aalpha-1");   // Auftrag an einen Teammate steht in der Zeitleiste
        var round = Assert.Single(_tracker.GetDetail("aalpha-1")!.Rounds);
        Assert.Equal(["briefing", "result"], round.Items.Select(i => i.Kind));
        var result = round.Items[1];
        Assert.Equal(("aalpha-1", "alpha", "blue", "main", "Teil erledigt", 1), (result.From.Key, result.From.Name, result.From.Color, result.To.Key, result.Text, result.Round));
        Assert.Equal(round.Ended, result.At);                          // Ergebnis zum Ende der Spanne
        Assert.True(Summary("aalpha-1").Version > before);

        Async("a1", "Suche A");                                        // Subagent: Ergebnis in der Zeitleiste
        _clock.Advance(2);
        SubagentStop("a1", "Explore", "Ergebnis A");
        var subagentResult = Assert.Single(Items, i => i.Kind == "result");
        Assert.Equal(("a1", "main", "Ergebnis A", 1), (subagentResult.From.Key, subagentResult.To.Key, subagentResult.Text, subagentResult.Round));
        Assert.Equal(["briefing", "result"], Assert.Single(_tracker.GetDetail("a1")!.Rounds).Items.Select(i => i.Kind));

        SubagentStop("a1", "Explore", "Ergebnis A noch einmal");        // spätes Rundenende: kein zweites Ergebnis
        Assert.Single(Items, i => i.Kind == "result");
    }

    [Fact]
    public void Nur_Rundenenden_mit_Ergebnis_werden_ein_Eintrag()
    {
        Start(Session);
        Async("a1");
        _clock.Advance(1);
        _tracker.ProcessExited();                                     // gestoppt ohne Ergebnis
        _tracker.Poll();
        Assert.DoesNotContain(Items, i => i.Kind == "result");
        Assert.NotNull(Assert.Single(_tracker.GetDetail("a1")!.Rounds).Ended);
    }

    // ------------------------------------------------------------------ Workflow

    [Fact]
    public void Workflow_ist_eine_Zeile()
    {
        Start(Session);
        LaunchWorkflow();
        var line = Assert.Single(Items);
        Assert.Equal(("workflow", RunId, "main", "wf:" + RunId, "probe"), (line.Kind, line.RunKey, line.From.Key, line.To.Key, line.To.Name));
        Assert.Equal(("probe", "", Session), (line.Summary, line.Text, line.SessionId));
        LaunchWorkflow();                                             // dasselbe Ereignis noch einmal: keine zweite Zeile
        Assert.Single(Items);

        T.Append(Path.Combine(WfDir(RunId), "journal.jsonl"), Journal("started", "w1", label: "Teil 1"));
        T.Append(Path.Combine(WfDir(RunId), "agent-w1.jsonl"), T.UserText("Prüfe Teil 1."));
        PollLater();
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = Session, transcript_path = _main, agent_id = "w1", agent_type = "workflow-subagent",
            agent_transcript_path = Path.Combine(WfDir(RunId), "agent-w1.jsonl"), last_assistant_message = "Teil 1 geprüft",
        }));
        Assert.Single(Items);                                         // Workflow-Agenten nur in ihren Runden
        var round = Assert.Single(_tracker.GetDetail("w1")!.Rounds);
        Assert.Equal(["briefing", "result"], round.Items.Select(i => i.Kind));
        Assert.Equal(("wf:" + RunId, "probe", "w1"), (round.Items[0].From.Key, round.Items[0].From.Name, round.Items[0].To.Key));
        Assert.Equal(("w1", "wf:" + RunId), (round.Items[1].From.Key, round.Items[1].To.Key));

        Prompt(T.TaskNotification(RunTask, "completed", toolUseId: "toolu_wf1", result: "Lauf fertig"));
        Assert.Equal("Lauf fertig", Assert.Single(Items).Text);       // Ergebnis des Laufs
    }

    [Fact]
    public void Lauf_ohne_Namen_heißt_wie_sein_Schlüssel()   // die Seite setzt „Workflow “ davor
    {
        Start(Session);
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Workflow", tool_use_id = "toolu_wf2",
            tool_input = new { args = new { } },
            tool_response = new { status = "async_launched", taskId = "w43", runId = "wf_run43", transcriptDir = WfDir("wf_run43") },
        }));
        var line = Assert.Single(Items);
        Assert.Equal(("wf:wf_run43", "wf_run43"), (line.To.Key, line.To.Name));
    }

    [Fact]
    public void Ergebnis_mit_Vorrang_ersetzt_den_Text_des_Rundenendes()   // Journal-result nach SubagentStop
    {
        Start(Session);
        LaunchWorkflow();
        T.Append(Path.Combine(WfDir(RunId), "journal.jsonl"), Journal("started", "w1", label: "Teil 1"));
        T.Append(Path.Combine(WfDir(RunId), "agent-w1.jsonl"), T.UserText("Prüfe Teil 1."));
        PollLater();
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = Session, transcript_path = _main, agent_id = "w1", agent_type = "workflow-subagent",
            agent_transcript_path = Path.Combine(WfDir(RunId), "agent-w1.jsonl"), last_assistant_message = "vorläufig",
        }));
        Assert.Equal("vorläufig", _tracker.GetDetail("w1")!.Rounds[0].Items.Single(i => i.Kind == "result").Text);
        var before = Summary("w1").Version;

        T.Append(Path.Combine(WfDir(RunId), "journal.jsonl"), Journal("result", "w1", result: "endgültig\nmit Begründung"));
        PollLater();
        var result = Assert.Single(_tracker.GetDetail("w1")!.Rounds[0].Items, i => i.Kind == "result");
        Assert.Equal(("endgültig\nmit Begründung", "endgültig mit Begründung"), (result.Text, result.Summary));   // 4A2: Zusammenfassung folgt
        Assert.True(Summary("w1").Version > before);
    }

    [Fact]
    public void Auftrag_eines_Workflow_Agenten_folgt_der_berechneten_Aufgabe()
    {
        // Lesefolge wie WorkflowTests.Ohne_berechnete_Aufgabe_gilt_der_Auftrag_ohne_Rahmen_Kopfzeile_bis_sie_kommt: erst der
        // Rahmen des Harness mit der Bitte des Nutzers, mit dem nächsten Lesen die berechnete Aufgabe.
        Start(Session);
        LaunchWorkflow();
        var file = Path.Combine(WfDir(RunId), "agent-w1.jsonl");
        T.Append(Path.Combine(WfDir(RunId), "journal.jsonl"), Journal("started", "w1"));
        T.Append(file, T.UserText("[Workflow harness — user request] The harness relays the user request:\n  /probe"));
        PollLater();
        Assert.StartsWith("[Workflow harness — user request]", _tracker.GetDetail("w1")!.Rounds[0].Items.Single(i => i.Kind == "briefing").Text);
        var before = Summary("w1").Version;

        T.Append(file, T.UserText("[Workflow harness — computed task] The computed task text follows:\n  Prüfe die Datei.\n  Danach melden."));
        PollLater();
        var detail = _tracker.GetDetail("w1")!;
        var brief = Assert.Single(detail.Rounds[0].Items, i => i.Kind == "briefing");
        Assert.Equal(("Prüfe die Datei.\nDanach melden.", detail.Briefing), (brief.Text, detail.Briefing));
        Assert.Equal("Prüfe die Datei. Danach melden.", brief.Summary);
        Assert.True(Summary("w1").Version > before);
        Assert.Single(Items);                                         // weiter nur die Zeile des Laufs in der Zeitleiste
    }

    [Fact]
    public void Erster_Auftrag_aus_dem_Protokoll_ersetzt_den_Auftrag_des_Aufrufs_nicht()
    {
        Start(Session);
        Async("a1", "Suche A");
        T.Append(SubagentPath("a1"), T.UserText("Anders gefasster Auftrag."));
        PollLater();
        Assert.Equal("Erledige Suche A.\nDetails.", Assert.Single(Items).Text);
    }

    // ------------------------------------------------------------------ Sitzungen

    [Fact]
    public void Nach_clear_steht_der_Auftrag_unter_Frühere_Sitzung()
    {
        Start(Session);
        Async("a1");
        Assert.True(Assert.Single(Items).CurrentSession);
        var version = _tracker.MessagesVersion;
        var agentVersion = Summary("a1").Version;

        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason = "clear" }));
        Start(Session2, "clear");
        Assert.False(Assert.Single(Items).CurrentSession);
        Assert.True(_tracker.MessagesVersion > version);
        Assert.Equal(_tracker.MessagesVersion, _tracker.GetMessages().Version);
        Assert.True(Summary("a1").Version > agentVersion);

        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session2, transcript_path = _main2, tool_name = "Agent", tool_use_id = "toolu_02",
            tool_input = new { description = "Suche B", prompt = "Erledige Suche B.", subagent_type = "Explore" },
            tool_response = new { isAsync = true, status = "async_launched", agentId = "a2", description = "Suche B" },
        }));
        var current = Items.Single(i => i.To.Key == "a2");
        Assert.Equal((Session2, true), (current.SessionId, current.CurrentSession));
        Assert.False(Items.Single(i => i.To.Key == "a1").CurrentSession);
    }

    [Fact]
    public void Fremde_Sitzung_erzeugt_keinen_Auftrag()   // auch nicht aus dem Zustand der Agenten
    {
        Start(Session);
        var version = _tracker.MessagesVersion;
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = "fremd", transcript_path = MainTranscript("fremd"), tool_name = "Agent", tool_use_id = "toolu_x1",
            tool_input = new { description = "Fremd", prompt = "Fremder Auftrag.", subagent_type = "Explore" },
            tool_response = new { isAsync = true, status = "async_launched", agentId = "x1", description = "Fremd" },
        }));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = "fremd", transcript_path = MainTranscript("fremd"), agent_id = "x2", agent_type = "Explore" }));
        T.Append(SubagentPathIn("fremd", "x2"), T.UserText("Fremder Auftrag 2."));
        PollLater();
        SubagentStop("x2", "Explore", "Fremdes Ergebnis", session: "fremd");
        PollLater();

        Assert.Equal("Fremder Auftrag 2.", _tracker.GetDetail("x2")!.Briefing);   // verarbeitet, aber ohne Eintrag
        Assert.Empty(Items);
        Assert.All(_tracker.GetDetail("x1")!.Rounds, r => Assert.Empty(r.Items));
        Assert.All(_tracker.GetDetail("x2")!.Rounds, r => Assert.Empty(r.Items));
        Assert.Equal(version, _tracker.MessagesVersion);
    }

    // ------------------------------------------------------------------ ↪ nachgereicht und Belege

    [Fact]
    public void Nachgereicht_an_fertigen_Subagenten_ist_Runde_2_und_angekommen()
    {
        Start(Session);
        Async("a1", "Suche A");
        Spawned("a1");                                                   // SubagentStart
        _clock.Advance(2);
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, agent_id = "a1", agent_type = "Explore", last_assistant_message = "Ergebnis 1" }));
        _clock.Advance(2);
        var before = Summary("a1").Version;
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte auch hell prüfen", summary: "Hell prüfen", toolUseId: "toolu_m1"));
        var sent = Items.Single(i => i.Kind == "follow-up");
        Assert.Equal(("main", "a1", "sent", 2), (sent.From.Key, sent.To.Key, sent.Delivery, sent.Round));
        Assert.Equal(("Hell prüfen", "Bitte auch hell prüfen", Session), (sent.Summary, sent.Text, sent.SessionId));
        Assert.Null(sent.RoundState);                                   // Runde 2 hat noch nicht begonnen
        Assert.True(Summary("a1").Version > before);
        _clock.Advance(0.01);
        _tracker.Apply(T.Send("PostToolUse", "a1", "Bitte auch hell prüfen", summary: "Hell prüfen", toolUseId: "toolu_m1",
            response: new { success = true, message = "Resuming agent a1", resumedAgentId = "a1" }));
        Assert.Equal("sent", Assert.Single(Items, i => i.Kind == "follow-up").Delivery);   // Pre und Post: ein Eintrag; läuft noch nicht
        _clock.Advance(0.01);
        Spawned("a1");
        var got = Items.Single(i => i.Kind == "follow-up");
        Assert.Equal(("delivered", "running", IsoTime.Format(_clock.Now)), (got.Delivery, got.RoundState, got.DeliveredAt));
        Assert.Equal(2, Summary("a1").Round);
        Assert.Equal(WorkLine(_clock.Now), Summary("a1").Recent[^1]);
        // zweite Meldung trägt die tool-use-id des SendMessage; task-id hier absichtlich unbekannt
        _clock.Advance(3);
        Prompt(T.TaskNotification("x-unbekannt", "completed", toolUseId: "toolu_m1", result: "Ergebnis 2"));
        Assert.Equal("done", Items.Single(i => i.Kind == "follow-up").RoundState);
        Assert.Equal("done", Summary("a1").State);
        Assert.Equal(2, Items.Count(i => i.Kind == "result" && i.From.Key == "a1"));
        var rounds = _tracker.GetDetail("a1")!.Rounds;
        Assert.Equal(["briefing", "result"], rounds[0].Items.Select(i => i.Kind));
        Assert.Equal(["follow-up", "result"], rounds[1].Items.Select(i => i.Kind));
        Assert.Equal("Ergebnis 2", rounds[1].Items[1].Text);
        Assert.Equal(sent.At, rounds[1].Started);                       // der Kopf trägt die Zeit der Zustellung
    }

    [Fact]
    public void Fortsetzung_aus_dem_PostToolUse_belegt_eine_weitere_Nachricht()
    {
        Start(Session);
        Async("a1");
        Spawned("a1");
        _clock.Advance(1);
        SubagentStop("a1", "Explore", "Ergebnis 1");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Erstens", toolUseId: "toolu_r1"));
        _tracker.Apply(T.Send("PreToolUse", "a1", "Zweitens", toolUseId: "toolu_r2"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Erstens", toolUseId: "toolu_r1", response: T.ResumedResponse("a1")));
        _clock.Advance(1);
        Spawned("a1");                                                   // belegt die älteste offene Zustellung
        Assert.Equal(("delivered", "sent"), (FollowUp("Erstens").Delivery, FollowUp("Zweitens").Delivery));
        _clock.Advance(0.5);
        _tracker.Apply(T.Send("PostToolUse", "a1", "Zweitens", toolUseId: "toolu_r2", response: T.ResumedResponse("a1")));
        Assert.Equal(("delivered", IsoTime.Format(_clock.Now)), (FollowUp("Zweitens").Delivery, FollowUp("Zweitens").DeliveredAt));
        Assert.All(Items.Where(i => i.Kind == "follow-up"), i => Assert.Equal((2, "running"), (i.Round, i.RoundState)));

        _clock.Advance(1);                                               // ein Post belegt nur seine eigene Nachricht
        _tracker.Apply(T.Send("PreToolUse", "a1", "Drittens", toolUseId: "toolu_r3"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Viertens", toolUseId: "toolu_r4", response: T.ResumedResponse("a1")));
        Assert.Equal(("sent", "delivered"), (FollowUp("Drittens").Delivery, FollowUp("Viertens").Delivery));
    }

    [Fact]
    public void Fortsetzung_vor_Pre_und_Post_wird_mit_dem_PostToolUse_angekommen()
    {
        Start(Session);
        Async("a1");
        Spawned("a1");
        _clock.Advance(1);
        SubagentStop("a1", "Explore", "Ergebnis 1");
        _clock.Advance(1);
        Spawned("a1");                                                   // SubagentStart hat Pre und Post überholt
        Assert.Equal(2, Summary("a1").Round);
        _clock.Advance(0.05);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte X", toolUseId: "toolu_w1"));
        Assert.Equal(("sent", 2), (FollowUp("Bitte X").Delivery, FollowUp("Bitte X").Round));
        _clock.Advance(0.01);
        _tracker.Apply(T.Send("PostToolUse", "a1", "Bitte X", toolUseId: "toolu_w1", response: T.ResumedResponse("a1")));
        var got = FollowUp("Bitte X");
        Assert.Equal(("delivered", IsoTime.Format(_clock.Now), "running"), (got.Delivery, got.DeliveredAt, got.RoundState));
        Assert.Equal(WorkLine(_clock.Now), Summary("a1").Recent[^1]);
    }

    [Fact]
    public void Post_der_ersten_Nachricht_belegt_nicht_die_zweite()
    {
        Start(Session);
        Async("a1");
        Spawned("a1");
        _clock.Advance(1);
        SubagentStop("a1", "Explore", "Ergebnis 1");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Erstens", toolUseId: "toolu_r1"));
        _tracker.Apply(T.Send("PreToolUse", "a1", "Zweitens", toolUseId: "toolu_r2"));
        _clock.Advance(0.01);
        Spawned("a1");                                                   // belegt r1, den ältesten
        _clock.Advance(0.01);
        _tracker.Apply(T.Send("PostToolUse", "a1", "Erstens", toolUseId: "toolu_r1", response: T.ResumedResponse("a1")));
        Assert.Equal(("delivered", "sent"), (FollowUp("Erstens").Delivery, FollowUp("Zweitens").Delivery));
    }

    [Fact]
    public void Fehlgeschlagener_Versand_bekommt_kein_Häkchen()
    {
        Start(Session);
        Async("a1");
        Spawned("a1");
        _clock.Advance(1);
        SubagentStop("a1", "Explore", "Ergebnis 1");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte X", toolUseId: "toolu_f1"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Bitte X", toolUseId: "toolu_f1",
            response: new { success = false, message = "Agent a1 kann nicht fortgesetzt werden" }));
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte Y", toolUseId: "toolu_f2"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Bitte Y", toolUseId: "toolu_f2", response: T.ResumedResponse("a1")));
        _clock.Advance(0.01);
        Spawned("a1");                                                   // fortgesetzt mit „Bitte Y“
        var failed = FollowUp("Bitte X");
        Assert.Equal(("sent", null), (failed.Delivery, failed.RoundState));   // bleibt stehen, ohne Beleg und Rundenzustand
        Assert.Equal(("delivered", "running"), (FollowUp("Bitte Y").Delivery, FollowUp("Bitte Y").RoundState));
    }

    [Fact]
    public void Frist_berührt_nur_die_Empfänger_der_eben_gekippten_Nachrichten()
    {
        Start(Session);
        Async("a1", "Suche A");
        Async("a2", "Suche B", toolUseId: "toolu_02");
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte X", toolUseId: "toolu_k1"));
        _clock.Advance(100);
        _tracker.Apply(T.Send("PreToolUse", "a2", "Bitte Y", toolUseId: "toolu_k2"));   // 100 s später
        _tracker.Poll();                                                 // „Bitte X“ kippt
        Assert.Equal(("pending", "sent"), (FollowUp("Bitte X").Delivery, FollowUp("Bitte Y").Delivery));

        _clock.Advance(59);
        _tracker.Poll();                                                 // nichts kippt
        var (a1, a2) = (Summary("a1").Version, Summary("a2").Version);
        _clock.Advance(2);
        Assert.True(_tracker.Poll());                                    // „Bitte Y“ kippt
        Assert.Equal(("pending", "pending"), (FollowUp("Bitte X").Delivery, FollowUp("Bitte Y").Delivery));
        Assert.True(Summary("a2").Version > a2);
        Assert.Equal(a1, Summary("a1").Version);                         // für a1 hat sich nichts geändert
    }

    [Fact]
    public void Fehlgeschlagener_Versand_gibt_dem_Empfänger_beim_Kippen_eine_neue_Version()
    {
        Start(Session);
        Async("a1");
        Spawned("a1");
        _clock.Advance(1);
        SubagentStop("a1", "Explore", "Ergebnis 1");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte X", toolUseId: "toolu_f1"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Bitte X", toolUseId: "toolu_f1",
            response: new { success = false, message = "Agent a1 kann nicht fortgesetzt werden" }));   // nicht mehr in der Belegliste
        _clock.Advance(59);
        _tracker.Poll();
        var version = Summary("a1").Version;
        _clock.Advance(2);
        Assert.True(_tracker.Poll());
        Assert.Equal("pending", FollowUp("Bitte X").Delivery);
        Assert.True(Summary("a1").Version > version);                   // Kachel und Detailansicht folgen
    }

    [Fact]
    public void Teammate_Beleg_mit_gleichem_Text_vor_gleicher_summary()
    {
        Start(Session);
        var path = TeammateWithBriefing("aalpha-1", "alpha", "blue");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Bitte A", summary: "Zusatz", toolUseId: "toolu_s1"));   // der ältere
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Bitte B", summary: "Zusatz", toolUseId: "toolu_s2"));
        _clock.Advance(1);
        RoundDone("aalpha-1", "alpha", "Teil 1 erledigt");
        Restarted("aalpha-1", "alpha");
        T.Append(path, T.TeammateMsg("team-lead", "Zusatz", "Bitte B"));
        PollLater();
        Assert.Equal(("sent", "delivered"), (FollowUp("Bitte A").Delivery, FollowUp("Bitte B").Delivery));
    }

    [Fact]
    public void Sendezeit_ist_der_Empfang_des_Hooks()
    {
        Start(Session);
        var path = TeammateWithBriefing("aalpha-1", "alpha", "blue");
        RoundDone("aalpha-1", "alpha", "Teil 1 erledigt");               // untätig
        _clock.Now = DateTimeOffset.Parse("2026-10-27T09:47:41.000Z", CultureInfo.InvariantCulture);
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Bitte X", summary: "Zusatz", toolUseId: "toolu_k1",
            received: DateTimeOffset.Parse("2026-10-27T09:47:40.500Z", CultureInfo.InvariantCulture)));   // Apply 0,5 s nach dem Empfang
        Assert.Equal("2026-10-27T09:47:40.500Z", FollowUp("Bitte X").At);
        Restarted("aalpha-1", "alpha");
        T.Append(path, T.TeammateMsg("team-lead", "Zusatz", "Bitte X"));   // 09:47:40.909Z: nach dem Empfang, vor dem Apply
        PollLater();
        Assert.Equal(("delivered", "2026-10-27T09:47:40.909Z"), (FollowUp("Bitte X").Delivery, FollowUp("Bitte X").DeliveredAt));
    }

    [Fact]
    public void Langer_Text_wird_exakt_verglichen()   // Länge und SHA-256 statt des Texts
    {
        Start(Session);
        Async("a1", "Suche A");
        var text = string.Concat(Enumerable.Repeat("Bitte prüfen. ", 7143)) + "Ende";   // ≈ 100 000 Zeichen
        Assert.True(text.Length >= 100_000);
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", text, toolUseId: "toolu_l1"));
        var path = SubagentPath("a1");
        T.Append(path, T.UserText("Erledige Suche A."), T.Queued(text[..^1] + "x"));   // ein Zeichen anders
        PollLater();
        Assert.Equal("sent", Items.Single(i => i.Kind == "follow-up").Delivery);
        T.Append(path, T.Queued(text[1..]));                             // ein Zeichen kürzer
        PollLater();
        Assert.Equal("sent", Items.Single(i => i.Kind == "follow-up").Delivery);
        T.Append(path, T.Queued(text + "\n"));                           // gleicher Text (getrimmt)
        PollLater();
        Assert.Equal("delivered", Items.Single(i => i.Kind == "follow-up").Delivery);
    }

    [Fact]
    public void Späte_erste_Meldung_beendet_die_fortgesetzte_Runde_nicht()
    {
        Start(Session);
        Async("a1", "Suche A");                                          // Agent-Aufruf toolu_01
        Spawned("a1");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte X", toolUseId: "toolu_k5"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Bitte X", toolUseId: "toolu_k5", response: T.QueuedResponse("a1")));
        _clock.Advance(1);
        SubagentStop("a1", "Explore", "Ergebnis 1");                     // endet vor der Aufnahme …
        _clock.Advance(0.01);
        Spawned("a1");                                                   // … und läuft mit der Nachricht weiter (Runde 2)
        Assert.Equal(("delivered", 2), (FollowUp("Bitte X").Delivery, Summary("a1").Round));
        _clock.Advance(0.08);
        Prompt(T.TaskNotification("a1", "completed", toolUseId: "toolu_01", result: "Ergebnis 1"));   // erste Meldung, verspätet
        Assert.Equal(("running", 2), (Summary("a1").State, Summary("a1").Round));
        Assert.Null(_tracker.GetDetail("a1")!.Rounds[^1].Ended);

        _clock.Advance(3);
        SubagentStop("a1", "Explore", "Ergebnis 2");
        Prompt(T.TaskNotification("a1", "completed", toolUseId: "toolu_k5", result: "Ergebnis 2"));   // zweite Meldung
        Assert.Equal("done", Summary("a1").State);
        Assert.Equal("Ergebnis 2", _tracker.GetDetail("a1")!.Rounds[1].Items.Single(i => i.Kind == "result").Text);

        _clock.Advance(1);                                               // dieselbe Meldung in Runde 3: gehört zu Runde 2
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte Y", toolUseId: "toolu_k6"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Bitte Y", toolUseId: "toolu_k6", response: T.ResumedResponse("a1")));
        _clock.Advance(0.01);
        Spawned("a1");
        Assert.Equal(("running", 3, "delivered"), (Summary("a1").State, Summary("a1").Round, FollowUp("Bitte Y").Delivery));
        Prompt(T.TaskNotification("a1", "completed", toolUseId: "toolu_k5", result: "Ergebnis 2"));
        Assert.Equal(("running", 3), (Summary("a1").State, Summary("a1").Round));
        Assert.Null(_tracker.GetDetail("a1")!.Rounds[^1].Ended);
    }

    [Fact]
    public void Meldung_mit_dem_Agent_Aufruf_beendet_eine_Runde_ohne_SendMessage()
    {
        Start(Session);
        Async("a1", "Suche A");                                          // Agent-Aufruf toolu_01
        Spawned("a1");
        _clock.Advance(1);
        Prompt(T.TaskNotification("a1", "completed", toolUseId: "toolu_01", result: "Ergebnis 1"));
        _clock.Advance(1);
        Spawned("a1");                                                   // fortgesetzt ohne SendMessage (etwa über das Panel)
        Assert.Equal(("running", 2), (Summary("a1").State, Summary("a1").Round));
        _clock.Advance(1);
        Prompt(T.TaskNotification("a1", "failed", toolUseId: "toolu_01", result: "Fehler in Runde 2"));   // nicht gemessen
        Assert.Equal("error", Summary("a1").State);
        Assert.NotNull(_tracker.GetDetail("a1")!.Rounds[^1].Ended);
    }

    [Fact]
    public void Nachricht_an_laufenden_Subagenten_erst_mit_queued_command()
    {
        Start(Session);
        Async("a1", "Suche A");                                          // Protokoll fehlt noch
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte auch hell prüfen", summary: "Hell prüfen", toolUseId: "toolu_q1"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Bitte auch hell prüfen", summary: "Hell prüfen", toolUseId: "toolu_q1",
            response: T.QueuedResponse("a1")));
        var sent = Assert.Single(Items, i => i.Kind == "follow-up");
        Assert.Equal(("sent", 1, "running"), (sent.Delivery, sent.Round, sent.RoundState));
        Spawned("a1");                                                   // erstes SubagentStart: keine Fortsetzung, kein Beleg
        Assert.Equal(("sent", 1), (FollowUp("Bitte auch hell prüfen").Delivery, Summary("a1").Round));

        var version = _tracker.MessagesVersion;
        var agentVersion = Summary("a1").Version;
        _clock.Advance(59);
        _tracker.Poll();
        Assert.Equal("sent", FollowUp("Bitte auch hell prüfen").Delivery);   // Frist 60 s noch nicht um
        _clock.Advance(2);
        Assert.True(_tracker.Poll());
        Assert.Equal("pending", FollowUp("Bitte auch hell prüfen").Delivery);
        Assert.True(_tracker.MessagesVersion > version);
        Assert.True(Summary("a1").Version > agentVersion);              // Kachel und Detailansicht folgen

        var path = SubagentPath("a1");
        T.Append(path, T.UserText("Erledige Suche A."), T.Queued("Etwas anderes"));
        PollLater();
        T.Append(path, T.Queued("Bitte auch hell prüfen", timestamp: "2026-10-18T09:00:00.000Z"));   // vor dem Senden
        PollLater();
        T.Append(path, T.Queued("Bitte auch hell prüfen", timestamp: ""));                             // ohne Zeit
        PollLater();
        Assert.Equal(("pending", null), (FollowUp("Bitte auch hell prüfen").Delivery, FollowUp("Bitte auch hell prüfen").DeliveredAt));
        Assert.DoesNotContain(Summary("a1").Recent, r => r.StartsWith(AgentTracker.ArrivedPrefix.TrimEnd(), StringComparison.Ordinal));

        T.Append(path, T.Queued("  Bitte auch hell prüfen\n"));          // gleicher Text (getrimmt)
        PollLater();
        var got = FollowUp("Bitte auch hell prüfen");
        Assert.Equal(("delivered", "2026-10-27T09:45:04.516Z"), (got.Delivery, got.DeliveredAt));
        Assert.Equal(WorkLine(DateTimeOffset.Parse("2026-10-27T09:45:04.516Z", CultureInfo.InvariantCulture)), Summary("a1").Recent[^1]);
        Assert.Equal(("delivered", "running", 1), (got.Delivery, got.RoundState, got.Round));
    }

    [Fact]
    public void Teammate_angekommen_nur_mit_Beleg_im_Protokoll()
    {
        Start(Session);
        var path = TeammateWithBriefing("aalpha-1", "alpha", "blue");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Bitte Y", summary: "Nachtrag", toolUseId: "toolu_t2"));   // der ältere
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Bitte X", summary: "Zusatz", toolUseId: "toolu_t1"));
        _tracker.Apply(T.Send("PostToolUse", "alpha", "Bitte X", summary: "Zusatz", toolUseId: "toolu_t1",
            response: T.InboxResponse("alpha", "msg-1")));
        var sent = FollowUp("Bitte X");
        Assert.Equal(("aalpha-1", "alpha", "blue", 2, "sent"), (sent.To.Key, sent.To.Name, sent.To.Color, sent.Round, sent.Delivery));
        Assert.Equal(2, FollowUp("Bitte Y").Round);                    // Teammate: immer die nächste Runde

        _clock.Advance(1);
        RoundDone("aalpha-1", "alpha", "Teil 1 erledigt");
        _clock.Advance(1);
        Restarted("aalpha-1", "alpha");                                  // ohne Protokollzeile
        PollLater();
        Assert.Equal(("sent", "running"), (FollowUp("Bitte X").Delivery, FollowUp("Bitte X").RoundState));
        Assert.Equal(2, Summary("aalpha-1").Round);

        T.Append(path, T.TeammateMsg("beta", "Zusatz", "Bitte X"));
        PollLater();
        Assert.Equal("sent", FollowUp("Bitte X").Delivery);

        T.Append(path, T.UserLine(T.TeammateTag("team-lead", "Zusatz", "Bitte X") + "\n\n" +
                                  T.TeammateTag("team-lead", null, "{\"type\":\"task_assignment\",\"taskId\":\"1\"}")));
        PollLater();
        Assert.Equal(("delivered", "2026-10-27T09:47:40.909Z"), (FollowUp("Bitte X").Delivery, FollowUp("Bitte X").DeliveredAt));
        Assert.Equal("sent", FollowUp("Bitte Y").Delivery);              // nicht der älteste offene, sondern der passende
        Assert.StartsWith(AgentTracker.ArrivedPrefix + "Nachricht angekommen ", Summary("aalpha-1").Recent[^1]);

        T.Append(path, T.TeammateMsg("team-lead", "Nachtrag", "Bitte Y, anders formuliert", timestamp: "2026-10-27T09:48:00.000Z"));
        PollLater();
        Assert.Equal(("delivered", "2026-10-27T09:48:00.000Z"), (FollowUp("Bitte Y").Delivery, FollowUp("Bitte Y").DeliveredAt));   // gleiche summary
    }

    [Fact]
    public void Teammate_Beleg_nur_aus_dem_Protokoll_eines_Teammates()   // Subagenten zitieren nur
    {
        Start(Session);
        Async("a1");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte X", summary: "Zusatz", toolUseId: "toolu_h4"));
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A."), T.TeammateMsg("team-lead", "Zusatz", "Bitte X"));
        PollLater();
        Assert.Equal("sent", FollowUp("Bitte X").Delivery);
        Assert.Equal("Erledige Suche A.", _tracker.GetDetail("a1")!.Briefing);   // kein Auftrag aus dem Tag
    }

    [Fact]
    public void Erste_Nutzerzeile_eines_Subagenten_ist_sein_Auftrag_und_kein_Beleg()
    {
        Start(Session);
        Async("a1", "Suche A");
        Async("a2", "Suche B", toolUseId: "toolu_02");
        T.Append(SubagentPath("a1"), T.TeammateMsg("team-lead", "Zitat", "Zitierter Auftrag"));
        T.Append(SubagentPath("a2"), T.Human("Erledige Suche B."));                              // erste Zeile: Auftrag
        PollLater();
        Assert.StartsWith("<teammate-message teammate_id=\"team-lead\"", _tracker.GetDetail("a1")!.Briefing);
        Assert.Equal("Erledige Suche B.", _tracker.GetDetail("a2")!.Briefing);
        Assert.DoesNotContain(Items, i => i.Kind == "follow-up");
    }

    [Fact]
    public void Heruntergefahrener_Teammate_bekommt_kein_Häkchen()
    {
        Start(Session);
        var path = TeammateWithBriefing("aalpha-1", "alpha", "blue");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Bitte X", summary: "Zusatz", toolUseId: "toolu_p1"));
        _tracker.Apply(T.Send("PreToolUse", "alpha", T.ShutdownRequest("fertig"), toolUseId: "toolu_p2"));
        _tracker.Apply(T.Send("PostToolUse", "alpha", T.ShutdownRequest("fertig"), toolUseId: "toolu_p2",
            response: new { success = true, message = "Shutdown request sent to alpha. Request ID: r1" }));
        var request = Assert.Single(Items, i => i.Kind == "control");
        Assert.Equal(("shutdown-request", "main", "aalpha-1", 2, "fertig"), (request.Control, request.From.Key, request.To.Key, request.Round, request.Text));
        Assert.Equal((null, null), (request.Delivery, request.RoundState));

        _clock.Advance(1);
        RoundDone("aalpha-1", "alpha", "Teil 1 erledigt");
        _clock.Advance(1);
        Restarted("aalpha-1", "alpha");
        T.Append(path, T.UserLine(T.TeammateTag("team-lead", null, "{\"type\":\"shutdown_request\",\"requestId\":\"r1\",\"reason\":\"fertig\"}")));
        PollLater();
        Assert.Equal(("sent", "running"), (FollowUp("Bitte X").Delivery, FollowUp("Bitte X").RoundState));

        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "team-lead", T.ShutdownResponse("r1", true), agentId: "aalpha-1", agentType: "alpha", toolUseId: "toolu_p3"));
        _tracker.Apply(T.Send("PostToolUse", "team-lead", T.ShutdownResponse("r1", true), agentId: "aalpha-1", agentType: "alpha", toolUseId: "toolu_p3",
            response: new { success = true, message = "Shutdown approved." }));
        var approved = Assert.Single(Items, i => i.Control == "shutdown-approved");
        Assert.Equal(("control", "aalpha-1", "main", 2), (approved.Kind, approved.From.Key, approved.To.Key, approved.Round));
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "aalpha-1", agent_type = "alpha" }));

        Assert.Equal("ended", Summary("aalpha-1").State);
        var last = _tracker.GetDetail("aalpha-1")!.Rounds[^1];
        Assert.Equal(2, last.Number);
        Assert.NotNull(last.Ended);
        Assert.DoesNotContain(last.Items, i => i.Kind == "result");
        Assert.Equal("done", FollowUp("Bitte X").RoundState);
        _clock.Advance(61);
        _tracker.Poll();
        Assert.Equal("pending", FollowUp("Bitte X").Delivery);
        Assert.DoesNotContain(Summary("aalpha-1").Recent, r => r.StartsWith(AgentTracker.ArrivedPrefix + "Nachricht angekommen", StringComparison.Ordinal));
        Assert.Contains(_log, l => l == "Teammate beendet: aalpha-1");

        _clock.Advance(1);
        Restarted("aalpha-1", "alpha");                                  // Zurückholen
        Assert.Equal(("running", 3), (Summary("aalpha-1").State, Summary("aalpha-1").Round));
    }

    [Fact]
    public void Absage_beendet_den_Teammate_nicht()
    {
        Start(Session);
        TeammateWithBriefing("aalpha-1", "alpha", "blue");
        _tracker.Apply(T.Send("PreToolUse", "team-lead", T.ShutdownResponse("r1", false, "noch nicht"), agentId: "aalpha-1", agentType: "alpha", toolUseId: "toolu_n1"));
        Assert.Equal(("shutdown-rejected", "noch nicht"), (Items.Single(i => i.Kind == "control").Control, Items.Single(i => i.Kind == "control").Text));
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "aalpha-1", agent_type = "alpha" }));
        Assert.NotEqual("ended", Summary("aalpha-1").State);
    }

    [Fact]
    public void Nachricht_unter_Teammates_ohne_Zustellstand()
    {
        Start(Session);
        TeammateWithBriefing("aalpha-1", "alpha", "blue");
        TeammateWithBriefing("abeta-1", "beta", "green");
        var betaVersion = Summary("abeta-1").Version;
        _tracker.Apply(T.Send("PreToolUse", "beta", "Hallo beta", summary: "Gruß", agentId: "aalpha-1", agentType: "alpha", toolUseId: "toolu_u1"));
        _tracker.Apply(T.Send("PostToolUse", "beta", "Hallo beta", summary: "Gruß", agentId: "aalpha-1", agentType: "alpha", toolUseId: "toolu_u1",
            response: T.InboxResponse("beta", "msg-2", sender: "alpha")));
        var team = Assert.Single(Items, i => i.Kind == "team");
        Assert.Equal(("aalpha-1", "alpha", "blue"), (team.From.Key, team.From.Name, team.From.Color));
        Assert.Equal(("abeta-1", "beta", "green"), (team.To.Key, team.To.Name, team.To.Color));
        Assert.Equal(("Gruß", "Hallo beta", 1, null, null), (team.Summary, team.Text, team.Round, team.Delivery, team.RoundState));
        Assert.True(Summary("abeta-1").Version > betaVersion);           // Empfänger berührt
        Assert.Contains(_tracker.GetDetail("abeta-1")!.Rounds[^1].Items, i => i.Id == team.Id);
        Assert.Contains(_tracker.GetDetail("aalpha-1")!.Rounds[^1].Items, i => i.Id == team.Id);

        _tracker.Apply(T.Send("PreToolUse", "team-lead", "Fertig", agentId: "abeta-1", agentType: "beta", toolUseId: "toolu_u2"));
        var toLead = Items.Single(i => i.Kind == "team" && i.From.Key == "abeta-1");
        Assert.Equal(("main", "Haupt", null), (toLead.To.Key, toLead.To.Name, toLead.Delivery));
    }

    [Fact]
    public void Nachricht_des_Nutzers_über_das_Agenten_Panel()
    {
        Start(Session);
        var path = TeammateWithBriefing("agamma-1", "gamma", "green");
        RoundDone("agamma-1", "gamma", "Bereit.");
        Assert.Equal("idle", Summary("agamma-1").State);
        T.Append(path, T.Human("Antworte nur mit: angekommen"));
        _clock.Advance(1);
        Restarted("agamma-1", "gamma");
        PollLater();
        var du = Assert.Single(Items, i => i.Kind == "follow-up");
        Assert.Equal(("user", "Du", null, "agamma-1"), (du.From.Key, du.From.Name, du.From.Color, du.To.Key));
        Assert.Equal(("delivered", "2026-10-27T09:53:50.915Z", 2, "running"), (du.Delivery, du.DeliveredAt, du.Round, du.RoundState));
        Assert.Equal(("Antworte nur mit: angekommen", Session, "2026-10-27T09:53:50.915Z"), (du.Text, du.SessionId, du.At));
        Assert.Equal(WorkLine(DateTimeOffset.Parse("2026-10-27T09:53:50.915Z", CultureInfo.InvariantCulture)), Summary("agamma-1").Recent[^1]);

        T.Append(path, T.Human("Ohne Zeit", timestamp: ""));             // kein Eintrag
        PollLater();
        Assert.Single(Items, i => i.Kind == "follow-up");
    }

    [Fact]
    public void Nachricht_des_Nutzers_an_einen_untätigen_Teammate_gehört_zur_nächsten_Runde()
    {
        Start(Session);
        var path = TeammateWithBriefing("agamma-1", "gamma", "green");
        RoundDone("agamma-1", "gamma", "Bereit.");
        T.Append(path, T.Human("Antworte nur mit: angekommen"));
        PollLater();                                                    // gelesen, solange gamma untätig ist
        var du = Assert.Single(Items, i => i.Kind == "follow-up");
        Assert.Equal((2, "delivered", null), (du.Round, du.Delivery, du.RoundState));
        Restarted("agamma-1", "gamma");
        Assert.Equal("running", Assert.Single(Items, i => i.Kind == "follow-up").RoundState);
    }

    [Fact]
    public void Erste_teammate_message_ist_Auftrag_ohne_Hülle()
    {
        Start(Session);
        Teammate("aalpha-1", "alpha", "blue");
        T.Append(SubagentPath("aalpha-1"), T.TeammateMsg("team-lead", "Teammate alpha", "Du bist alpha.\nTu X."));
        PollLater();
        var detail = _tracker.GetDetail("aalpha-1")!;
        Assert.Equal("Du bist alpha.\nTu X.", detail.Briefing);
        Assert.Equal("Du bist alpha.", Summary("aalpha-1").Task);
        Assert.DoesNotContain(detail.Entries, e => e.Text.Contains("<teammate-message", StringComparison.Ordinal));
        Assert.Equal("briefing", Assert.Single(detail.Entries).Kind);
    }

    [Fact]
    public void Hauptsitzung_nach_Runde_ohne_UserPromptSubmit_bereit()
    {
        Start(Session);
        Assert.True(_tracker.SessionState().Ready);
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Antwort", toolUseId: "toolu_b1"));
        Assert.Equal("working", _tracker.SessionState().NotReady);
        _tracker.Apply(T.Send("PostToolUse", "alpha", "Antwort", toolUseId: "toolu_b1", response: T.InboxResponse("alpha", "msg-3")));
        Stop();
        Assert.True(_tracker.SessionState().Ready);

        _tracker.Apply(T.Send("PreToolUse", "team-lead", "Hallo", agentId: "aalpha-1", agentType: "alpha", toolUseId: "toolu_b2"));
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Fremd", toolUseId: "toolu_b3", session: "fremd"));
        Assert.True(_tracker.SessionState().Ready);                     // nur PreToolUse der Hauptsitzung selbst
    }

    [Fact]
    public void Nach_clear_stehen_Nachrichten_unter_Frühere_Sitzung()
    {
        Start(Session);
        Async("a1");
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte auch hell prüfen", toolUseId: "toolu_c1"));
        Assert.True(FollowUp("Bitte auch hell prüfen").CurrentSession);
        var version = _tracker.MessagesVersion;

        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason = "clear" }));
        Start(Session2, "clear");
        Assert.False(FollowUp("Bitte auch hell prüfen").CurrentSession);
        Assert.True(_tracker.MessagesVersion > version);

        Teammate("abeta-1", "beta", "green", session: Session2);
        _tracker.Apply(T.Send("PreToolUse", "team-lead", "Hallo", agentId: "abeta-1", agentType: "beta", toolUseId: "toolu_c2", session: Session2));
        var team = Assert.Single(Items, i => i.Kind == "team");
        Assert.Equal((Session2, true), (team.SessionId, team.CurrentSession));
    }

    [Fact]
    public void Prozessende_setzt_den_Rundenzustand_sofort()   // ohne auf Poll zu warten
    {
        Start(Session);
        Async("a1");
        Spawned("a1");
        _tracker.Apply(T.Send("PreToolUse", "a1", "Bitte auch hell prüfen", toolUseId: "toolu_e1"));
        Assert.Equal("running", FollowUp("Bitte auch hell prüfen").RoundState);
        var version = Summary("a1").Version;

        _tracker.ProcessExited();
        Assert.Equal("done", FollowUp("Bitte auch hell prüfen").RoundState);   // Spanne endete mit dem Prozess
        Assert.Equal("stopped", Summary("a1").State);
        Assert.True(Summary("a1").Version > version);
        var tracker = _tracker.Version;
        _tracker.ProcessExited();                                        // ein zweiter Aufruf ändert nichts
        Assert.Equal(tracker, _tracker.Version);
    }

    [Fact]
    public void Fremde_Sitzung_erzeugt_keine_Nachricht()   // weder aus Hooks noch aus Belegen
    {
        Start(Session);
        Async("a1");
        var version = _tracker.MessagesVersion;
        var count = Items.Count;
        _tracker.Apply(T.Send("PreToolUse", "a1", "Fremd", toolUseId: "toolu_x1", session: "fremd"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Fremd", toolUseId: "toolu_x1", session: "fremd", response: T.QueuedResponse("a1")));
        _tracker.Apply(T.Send("PreToolUse", "team-lead", "Fremd", agentId: "afremd-1", agentType: "x", toolUseId: "toolu_x2", session: "fremd"));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = "fremd", transcript_path = MainTranscript("fremd"), agent_id = "x2", agent_type = "Explore" }));
        T.Append(SubagentPathIn("fremd", "x2"), T.UserText("Fremder Auftrag."), T.Human("Fremde Nachricht"));
        PollLater();
        Assert.Equal(count, Items.Count);
        Assert.Equal(version, _tracker.MessagesVersion);
    }

    [Fact]
    public void Kein_Text_im_Protokoll()
    {
        Start(Session);
        Async("a1", "GEHEIM-Auftrag");
        var alpha = TeammateWithBriefing("aalpha-1", "alpha", "blue", "GEHEIM-Auftrag alpha");
        _clock.Advance(1);
        _tracker.Apply(T.Send("PreToolUse", "a1", "GEHEIM-Nachricht", summary: "GEHEIM-Betreff", toolUseId: "toolu_g1"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "GEHEIM-Nachricht", summary: "GEHEIM-Betreff", toolUseId: "toolu_g1", response: T.QueuedResponse("a1")));
        T.Append(SubagentPath("a1"), T.UserText("Erledige GEHEIM-Auftrag."), T.Queued("GEHEIM-Nachricht"));
        _tracker.Apply(T.Send("PreToolUse", "alpha", "GEHEIM-Nachricht 2", summary: "GEHEIM-Betreff 2", toolUseId: "toolu_g2"));
        RoundDone("aalpha-1", "alpha", "GEHEIM-Ergebnis");
        Restarted("aalpha-1", "alpha");
        T.Append(alpha, T.TeammateMsg("team-lead", "GEHEIM-Betreff 2", "GEHEIM-Nachricht 2"), T.Human("GEHEIM-Nachricht 3"));
        PollLater();
        _tracker.Apply(T.Send("PreToolUse", "team-lead", "GEHEIM-Nachricht 4", summary: "GEHEIM-Betreff 4", agentId: "aalpha-1", agentType: "alpha", toolUseId: "toolu_g3"));
        _tracker.Apply(T.Send("PreToolUse", "alpha", T.ShutdownRequest("GEHEIM-Grund"), toolUseId: "toolu_g4"));
        _tracker.Apply(T.Send("PreToolUse", "team-lead", T.ShutdownResponse("r1", true, "GEHEIM-Grund 2"), agentId: "aalpha-1", agentType: "alpha", toolUseId: "toolu_g5"));
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "aalpha-1", agent_type = "alpha" }));
        _tracker.Apply(T.Send("PreToolUse", "a1", "GEHEIM-Nachricht 5", toolUseId: "toolu_g6"));
        _clock.Advance(61);
        _tracker.Poll();
        SubagentStop("a1", "Explore", "GEHEIM-Ergebnis A");
        Prompt(T.TaskNotification("x-unbekannt", "completed", toolUseId: "toolu_g6", result: "GEHEIM-Ergebnis A2"));
        LaunchWorkflow();
        Prompt(T.TaskNotification(RunTask, "completed", toolUseId: "toolu_wf1", result: "GEHEIM-Ergebnis Lauf"));
        PollLater();

        Assert.Contains(Items, i => i.Delivery == "delivered");
        Assert.Contains(Items, i => i.Delivery == "pending");
        Assert.Contains(Items, i => i.From.Key == "user");
        Assert.True(Items.Count >= 10);
        Assert.DoesNotContain(_log, l => l.Contains("GEHEIM", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ Grenzen

    [Fact]
    public void Mehr_als_500_Runden_zeigen_die_letzten_500()
    {
        Start(Session);
        Async("a1");
        for (var i = 1; i <= 501; i++)
        {
            _clock.Advance(1);
            SubagentStop("a1", "Explore", $"Ergebnis {i}");
            _clock.Advance(1);
            Spawned("a1");
        }
        Assert.Equal(502, Summary("a1").Round);
        var rounds = _tracker.GetDetail("a1")!.Rounds;
        Assert.Equal(Enumerable.Range(3, 500), rounds.Select(r => r.Number));
        Assert.All(rounds.Take(499), r => Assert.NotNull(r.Ended));
        Assert.Null(rounds[^1].Ended);
        Assert.Equal(["result"], rounds[0].Items.Select(i => i.Kind));
        Assert.Equal(502, _tracker.GetMessages().Items.Count);          // die Zeitleiste behält alle (Auftrag und 501 Ergebnis)
    }
}
