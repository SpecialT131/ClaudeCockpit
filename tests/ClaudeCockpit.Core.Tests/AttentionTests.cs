// AttentionTests.cs – „wartet“ im AgentTracker: offene Freigaben und Fragen je Quelle (Hauptsitzung oder agent_id) aus
//                     PermissionRequest, ihr Ende (PostToolUse/PostToolUseFailure desselben Aufrufs, nie PreToolUse
//                     oder Tool-Hooks paralleler Aufrufe; andere Hooks derselben Quelle, SubagentStop, passendes
//                     tool_result im Protokoll derselben Quelle, Abbruch, Sitzungs- und Prozessende), der
//                     Rückfall Notification permission_prompt (endet mit jedem Hook der Hauptsitzung) und der Fehler
//                     von Vordergrund-Agenten aus dem Hauptprotokoll; „bereit“ bei Freigaben von Agenten,
//                     keine Freigabe finaler Agenten, der beendeten Hauptsitzung und unbekannter agent_id nach dem
//                     Sitzungsende
// Stand: 2026-12-05
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Tests;

public sealed class AttentionTests : TrackerTestBase
{
    private const string SubCommand = "echo probe > perm-sub.txt";
    private const string MainCommand = "echo probe > perm-main.txt";

    private AgentSummary Agent(string id) => _tracker.Snapshot().Agents.Single(a => a.Id == id);

    private static object Bash(string command) => new { command, description = "Datei schreiben" };

    private static object Question() => new
    {
        questions = new object[]
        {
            new
            {
                question = "Welche Variante?",
                header = "Wahl",
                options = new object[] { new { label = "A", description = "Erste" }, new { label = "B", description = "Zweite" } },
                multiSelect = false,
            },
        },
    };

    /// <summary><c>PermissionRequest</c> in der gemessenen Form (Vorklärungen 4); ohne <paramref name="agentId"/> die
    /// Hauptsitzung (dort fehlen <c>agent_id</c> und <c>agent_type</c>).</summary>
    private void Permission(string? agentId, string tool, object input, string agentType = "general-purpose")
    {
        if (agentId is null)
            _tracker.Apply(T.Hook("PermissionRequest", new
            {
                session_id = Session, transcript_path = _main, hook_event_name = "PermissionRequest", tool_name = tool, tool_input = input,
            }));
        else
            _tracker.Apply(T.Hook("PermissionRequest", new
            {
                session_id = Session, transcript_path = _main, agent_id = agentId, agent_type = agentType,
                hook_event_name = "PermissionRequest", tool_name = tool, tool_input = input,
            }));
    }

    private void Prompt(string prompt) =>
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, prompt }));

    private void Stop() =>
        _tracker.Apply(T.Hook("Stop", new { session_id = Session, transcript_path = _main, stop_hook_active = false }));

    private void PermissionPrompt() =>
        _tracker.Apply(T.Hook("Notification", new
        {
            session_id = Session, transcript_path = _main, message = "Claude needs your permission", notification_type = "permission_prompt",
        }));

    private void SubagentStop(string id) =>
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = Session, transcript_path = _main, agent_id = id, agent_type = "Explore", last_assistant_message = $"{id} fertig",
        }));

    private void SessionEnd(string reason) =>
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason }));

    /// <summary>Zwei Wartende: die Hauptsitzung (Bash) und der Hintergrund-Agent a1 (Bash).</summary>
    private void TwoWaiting()
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission(null, "Bash", Bash(MainCommand));
        Permission("a1", "Bash", Bash(SubCommand));
        Assert.Equal(2, _tracker.Attention().Waiting);
    }

    /// <summary>Hauptprotokoll lesen: etwas Zeit und ein <c>Poll</c>.</summary>
    private bool PollLater()
    {
        _clock.Advance(0.3);
        return _tracker.Poll();
    }

    // ------------------------------------------------------------------ Subagenten

    [Fact]
    public void Freigabe_eines_Subagenten_wartet_an_seiner_Kachel()
    {
        Start(Session);
        Async("a1", "Suche A");
        var tileVersion = Agent("a1").Version;
        var version = _tracker.Version;
        _clock.Advance(2);

        Permission("a1", "Bash", new { command = SubCommand, description = "Run the echo command writing to perm-sub.txt" });

        var a = Agent("a1");
        Assert.Equal("waiting", a.State);
        Assert.Equal(new AttentionInfo("permission", "Bash", SubCommand, _clock.Now), a.Attention);
        var attention = _tracker.Attention();
        Assert.Equal(1, attention.Waiting);
        var item = Assert.Single(attention.Items);
        Assert.Equal(new AttentionItem("a1", "Suche A", "permission", "Bash", SubCommand, _clock.Now), item);
        var snapshot = _tracker.Snapshot();
        Assert.Equal(1, snapshot.WaitingCount);
        Assert.Equal(1, snapshot.ActiveCount);   // „wartet“ zählt als aktiv
        Assert.True(a.Version > tileVersion);
        Assert.True(_tracker.Version > version);
    }

    [Fact]
    public void Freigabe_endet_mit_dem_tool_result_im_Agentenprotokoll()
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission("a1", "Bash", Bash(SubCommand));
        var tileVersion = Agent("a1").Version;

        // Ein tool_result eines anderen Befehls beendet nichts.
        T.Append(SubagentPath("a1"),
            T.UserText("Erledige Suche A.\nDetails."),
            T.AssistantTool("s1", "toolu_s1", "Bash", Bash("echo andere > x.txt")),
            T.ToolResult("toolu_s1", "ok"));
        PollLater();
        Assert.Equal("waiting", Agent("a1").State);

        T.Append(SubagentPath("a1"),
            T.AssistantTool("s2", "toolu_s2", "Bash", Bash(SubCommand)),
            T.ToolResult("toolu_s2", ""));
        Assert.True(PollLater());

        var a = Agent("a1");
        Assert.Equal("running", a.State);
        Assert.Null(a.Attention);
        Assert.True(a.Version > tileVersion);
        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.Equal(0, _tracker.Snapshot().WaitingCount);
    }

    [Fact]
    public void Freigabe_eines_Agenten_endet_mit_dem_Ergebnis_ihres_Aufrufs()
    {
        Start(Session);
        Async("a1", "Suche A");
        Async("a2", "Suche B", "toolu_02");
        Permission("a1", "Bash", Bash(SubCommand));

        PermissionPrompt();                                   // ohne agent_id, 6 s später: gehört nicht zu a1
        Permission("a2", "Bash", Bash("echo zwei > b.txt"));  // ein anderer Agent
        // Das PreToolUse derselben Anfrage kommt ≈ 0,1 s davor und kann wegen paralleler Verbindungen danach ankommen.
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore",
            tool_name = "Bash", tool_input = Bash(SubCommand), tool_use_id = "toolu_s1",
        }));
        Assert.Equal("waiting", Agent("a1").State);
        Assert.Equal(2, _tracker.Attention().Waiting);         // keine zweite Freigabe aus der Notification

        // Das Ergebnis eines parallelen Aufrufs (anderes Werkzeug) beendet sie nicht.
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore",
            tool_name = "Edit", tool_input = new { file_path = @"C:\repo\a.txt", old_string = "a", new_string = "b" },
            tool_response = new { filePath = @"C:\repo\a.txt" }, tool_use_id = "toolu_s2",
        }));
        Assert.Equal("waiting", Agent("a1").State);

        ToolHook("PostToolUse", "a1", "Bash", Bash(SubCommand));

        Assert.Equal("running", Agent("a1").State);
        Assert.Equal("waiting", Agent("a2").State);
        Assert.Equal("a2", Assert.Single(_tracker.Attention().Items).AgentId);
    }

    /// <summary>Ein Tool-Hook mit Werkzeug und Eingabe; ohne <paramref name="agentId"/> der Hauptsitzung.
    /// <c>PostToolUseFailure</c> trägt <c>error</c>, <c>PostToolUse</c> eine leere <c>tool_response</c>.</summary>
    private void ToolHook(string eventName, string? agentId, string tool, object input, string toolUseId = "toolu_p1")
    {
        var payload = new Dictionary<string, object?>
        {
            ["session_id"] = Session, ["transcript_path"] = _main, ["hook_event_name"] = eventName,
            ["tool_name"] = tool, ["tool_input"] = input, ["tool_use_id"] = toolUseId,
        };
        if (agentId is not null)
        {
            payload["agent_id"] = agentId;
            payload["agent_type"] = "general-purpose";
        }
        if (eventName == "PostToolUseFailure") payload["error"] = "File does not exist.";
        if (eventName == "PostToolUse") payload["tool_response"] = new { };
        _tracker.Apply(T.Hook(eventName, payload));
    }

    private static object WebFetch(string url) => new { url, prompt = "Fasse die Seite zusammen." };

    private static object ReadFile(string path) => new { file_path = path };

    [Fact]
    public void InstructionsLoaded_beendet_die_Freigabe_der_Hauptsitzung_nicht()   // Read läuft parallel zum Dialog
    {
        Start(Session);
        Prompt("Prüfe.");
        Permission(null, "Bash", Bash(MainCommand));
        Assert.Equal(1, _tracker.Attention().Waiting);
        var version = _tracker.Version;

        _tracker.Apply(T.Hook("InstructionsLoaded", new
        {
            session_id = Session, transcript_path = _main, file_path = @"C:\repo\sub\CLAUDE.md", memory_type = "Project", load_reason = "nested_traversal",
        }));

        Assert.Equal(1, _tracker.Attention().Waiting);
        Assert.Equal((false, "permission"), (_tracker.SessionState().Ready, _tracker.SessionState().NotReady));
        Assert.Equal(version, _tracker.Version);
    }

    [Fact]
    public void InstructionsLoaded_eines_Subagenten_beendet_seine_Freigabe_nicht()
    {
        Start(Session);
        Async("a1", "Suche A");
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore" }));
        Permission("a1", "WebFetch", WebFetch("https://example.org/a"));
        Assert.Equal("waiting", Agent("a1").State);

        _tracker.Apply(T.Hook("InstructionsLoaded", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore",
            file_path = @"C:\repo\sub\CLAUDE.md", memory_type = "Project", load_reason = "nested_traversal",
        }));

        Assert.Equal("waiting", Agent("a1").State);
        Assert.Equal(1, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Paralleles_Werkzeug_eines_Agenten_beendet_seine_Freigabe_nicht()   // parallele Werkzeuge
    {
        // Claude führt nebenläufig sichere Werkzeuge (Read, Grep, WebFetch …) parallel aus, während der Freigabedialog
        // offen ist; ihr PostToolUseFailure (ohne Matcher registriert) kommt dann mitten in die Freigabe.
        Start(Session);
        Async("a1", "Suche A");
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore" }));
        Stop();
        Permission("a1", "WebFetch", WebFetch("https://example.org/a"));
        Assert.Equal((false, "permission"), (_tracker.SessionState().Ready, _tracker.SessionState().NotReady));
        Assert.Equal("waiting", Agent("a1").State);

        ToolHook("PostToolUseFailure", "a1", "Read", ReadFile(@"C:\repo\fehlt.txt"));

        Assert.Equal("waiting", Agent("a1").State);
        Assert.Equal(1, _tracker.Attention().Waiting);
        Assert.Equal((false, "permission"), (_tracker.SessionState().Ready, _tracker.SessionState().NotReady));
    }

    [Fact]
    public void Paralleler_Agent_beendet_die_Freigabe_der_Hauptsitzung_nicht()   // parallele Werkzeuge
    {
        Start(Session);
        Prompt("Prüfe beides.");
        Permission(null, "WebFetch", WebFetch("https://example.org/b"));

        // Ein paralleler Vordergrund-Agent der Hauptsitzung: sein Aufruf und sein Ergebnis kommen während des Dialogs.
        var agentInput = new { description = "Prüfung", prompt = "Prüfe den Code.", subagent_type = "general-purpose" };
        ToolHook("PreToolUse", null, "Agent", agentInput, "toolu_7");
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_7", tool_input = agentInput,
            tool_response = new { status = "completed", content = new[] { new { type = "text", text = "Alles gut." } } },
        }));

        var item = Assert.Single(_tracker.Attention().Items);
        Assert.Equal(((string?)null, "WebFetch", "https://example.org/b"), (item.AgentId, item.Tool, item.Summary));
        Assert.Equal("permission", _tracker.SessionState().NotReady);

        Stop();   // das Ende der Runde beendet sie weiter
        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Theory]
    [InlineData("PostToolUse", "a1")]
    [InlineData("PostToolUseFailure", "a1")]
    [InlineData("PostToolUse", null)]
    [InlineData("PostToolUseFailure", null)]
    public void Passendes_Ergebnis_beendet_die_Freigabe(string eventName, string? agentId)
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission(agentId, "Write", new { file_path = @"C:\repo\neu.txt", content = "x" });
        Assert.Equal(1, _tracker.Attention().Waiting);

        ToolHook(eventName, agentId, "Write", new { file_path = @"C:\repo\neu.txt", content = "x" });

        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Theory]
    [InlineData("PostToolUse", "a1", "Edit", @"C:\repo\neu.txt")]          // anderes Werkzeug, gleiche Datei
    [InlineData("PostToolUse", "a1", "Write", @"C:\repo\andere.txt")]      // gleiches Werkzeug, andere Kurzform
    [InlineData("PostToolUseFailure", "a1", "Read", @"C:\repo\neu.txt")]
    [InlineData("PostToolUseFailure", "a1", "Write", @"C:\repo\andere.txt")]
    [InlineData("PostToolUse", null, "Edit", @"C:\repo\neu.txt")]
    [InlineData("PostToolUseFailure", null, "Write", @"C:\repo\andere.txt")]
    [InlineData("PreToolUse", "a1", "Agent", @"C:\repo\neu.txt")]           // paralleler Aufruf
    [InlineData("PreToolUse", "a1", "Write", @"C:\repo\andere.txt")]
    [InlineData("PreToolUse", null, "Agent", @"C:\repo\neu.txt")]
    public void Anderer_Aufruf_derselben_Quelle_beendet_die_Freigabe_nicht(string eventName, string? agentId, string tool, string path)
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission(agentId, "Write", new { file_path = @"C:\repo\neu.txt", content = "x" });

        ToolHook(eventName, agentId, tool, new { file_path = path, content = "y" });

        var item = Assert.Single(_tracker.Attention().Items);
        Assert.Equal((agentId, "Write", @"C:\repo\neu.txt"), (item.AgentId, item.Tool, item.Summary));
    }

    [Theory]
    [InlineData("PreToolUse")]
    [InlineData("PostToolUse")]
    [InlineData("PostToolUseFailure")]
    public void Rückfall_aus_Notification_endet_mit_jedem_Tool_Hook_der_Hauptsitzung(string eventName)
    {
        Start(Session);
        Prompt("Schreibe die Datei.");
        PermissionPrompt();                                   // ohne Werkzeug: nichts zum Vergleichen
        Assert.Equal(1, _tracker.Attention().Waiting);

        ToolHook(eventName, null, "Agent", new { description = "Suche C", prompt = "Erledige Suche C.", subagent_type = "Explore" });

        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Passendes_PostToolUseFailure_beendet_das_Warten()   // Doku hooks: kommt statt PostToolUse, wenn das Werkzeug nach der Freigabe scheitert
    {
        TwoWaiting();
        _tracker.Apply(T.Hook("PostToolUseFailure", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore",
            tool_name = "Bash", tool_input = Bash(SubCommand), tool_use_id = "toolu_s1", error = "Exit code 1",
        }));
        Assert.Equal("running", Agent("a1").State);
        Assert.Null(Assert.Single(_tracker.Attention().Items).AgentId);   // die Hauptsitzung wartet weiter

        _tracker.Apply(T.Hook("PostToolUseFailure", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Bash", tool_input = Bash(MainCommand),
            tool_use_id = "toolu_m1", error = "Exit code 1",
        }));
        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Fact]
    public void SubagentStop_beendet_das_Warten()
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission("a1", "Bash", Bash(SubCommand));
        SubagentStop("a1");
        Assert.Equal("done", Agent("a1").State);
        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Fact]
    public void SubagentStart_beendet_das_Warten_nicht()   // in echter Reihenfolge kommt es vor der Anfrage
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission("a1", "Bash", Bash(SubCommand));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore" }));
        Assert.Equal("waiting", Agent("a1").State);
        Assert.Equal(1, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Neue_Anfrage_derselben_Quelle_ersetzt_die_alte()
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission("a1", "Bash", Bash(SubCommand));
        _clock.Advance(1);
        Permission("a1", "Write", new { file_path = @"C:\repo\neu.txt", content = "x" });
        var item = Assert.Single(_tracker.Attention().Items);
        Assert.Equal(("Write", @"C:\repo\neu.txt", _clock.Now), (item.Tool, item.Summary, item.Since));
    }

    [Fact]
    public void Ende_des_Agenten_beendet_sein_Warten()   // ein finaler Agent wartet nicht mehr
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission("a1", "Bash", Bash(SubCommand));
        Prompt(T.TaskNotification("a1", "completed"));   // Meldung der Hauptsitzung, kein Hook von a1
        Assert.Equal("done", Agent("a1").State);
        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Anfrage_eines_finalen_Agenten_öffnet_keine_Freigabe()
    {
        Start(Session);
        Async("a1", "Suche A");
        Async("a2", "Suche B", "toolu_02");
        SubagentStop("a1");                                                  // fertig
        Prompt("Background agent \"Suche B\" was stopped by the user.");     // gestoppt
        var version = Agent("a1").Version;

        Permission("a1", "Bash", Bash(SubCommand));
        Permission("a2", "Bash", Bash("echo zwei > b.txt"));

        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.Equal(0, _tracker.Snapshot().WaitingCount);
        Assert.Equal(("done", "stopped"), (Agent("a1").State, Agent("a2").State));
        Assert.Equal(version, Agent("a1").Version);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nach_Sitzungsende_öffnet_die_Hauptsitzung_keine_Freigabe(bool processExited)
    {
        Start(Session);
        if (processExited) _tracker.ProcessExited();
        else SessionEnd("prompt_input_exit");

        Permission(null, "Bash", Bash(MainCommand));   // kommt nach dem Ende an (parallele Verbindungen)
        PermissionPrompt();
        // Ebenso eine nie gesehene agent_id: sonst „◆ 1 wartet“ ohne Kachel bis zum nächsten Sitzungsende.
        Permission("x9", "Bash", Bash(SubCommand), agentType: "beta");
        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.Equal(0, _tracker.Snapshot().WaitingCount);
        Assert.Equal("ended", _tracker.SessionState().NotReady);

        Start(Session, "startup");
        Permission(null, "Bash", Bash(MainCommand));
        Permission("x9", "Bash", Bash(SubCommand), agentType: "beta");
        Assert.Equal(2, _tracker.Attention().Waiting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nach_Sitzungsende_öffnet_ein_bekannter_laufender_Agent_weiter_eine_Freigabe(bool processExited)
    {
        // Das Sitzungsende beendet alle Agenten; ein danach gestarteter (SubagentStart kommt vor seiner Anfrage) ist
        // bekannt und nicht final und darf warten – wie Agenten, die nach /clear weiterlaufen.
        Start(Session);
        if (processExited) _tracker.ProcessExited();
        else SessionEnd("prompt_input_exit");
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a5", agent_type = "Explore" }));
        Assert.Equal("running", Agent("a5").State);

        Permission("a5", "Bash", Bash(SubCommand));

        Assert.Equal("a5", Assert.Single(_tracker.Attention().Items).AgentId);
        Assert.Equal("waiting", Agent("a5").State);
    }

    [Fact]
    public void Unbekannte_agent_id_wartet_ohne_Kachel()
    {
        Start(Session);
        Permission("x7", "Bash", Bash(SubCommand), agentType: "beta");
        Assert.Empty(_tracker.Snapshot().Agents);
        var item = Assert.Single(_tracker.Attention().Items);
        Assert.Equal(("x7", "beta"), (item.AgentId, item.Name));
        Assert.Equal(1, _tracker.Snapshot().WaitingCount);

        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "x7", agent_type = "beta" }));
        var tile = Agent("x7");
        Assert.Equal("waiting", tile.State);
        Assert.Equal(SubCommand, tile.Attention?.Summary);
    }

    [Fact]
    public void Unbekannte_agent_id_ohne_Typ_heißt_Agent()
    {
        Start(Session);
        _tracker.Apply(T.Hook("PermissionRequest", new
        {
            session_id = Session, transcript_path = _main, agent_id = "x8", hook_event_name = "PermissionRequest",
            tool_name = "Bash", tool_input = Bash(SubCommand),
        }));
        var item = Assert.Single(_tracker.Attention().Items);
        Assert.Equal(("x8", "Agent"), (item.AgentId, item.Name));
    }

    // ------------------------------------------------------------------ Hauptsitzung

    [Fact]
    public void Abgelehnte_Freigabe_der_Hauptsitzung_endet_über_das_Hauptprotokoll()
    {
        _tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "startup", transcript_path = _main, model = "claude-opus-5-5" }));
        _tracker.Apply(T.Hook("PermissionRequest", new
        {
            session_id = Session, transcript_path = _main, hook_event_name = "PermissionRequest", tool_name = "Bash",
            tool_input = new { command = "echo probe > perm-main.txt", description = "Datei schreiben" },
        }));
        Assert.Equal(1, _tracker.Attention().Waiting);
        Assert.False(_tracker.SessionState().Ready);
        T.Append(_main,
            T.AssistantTool("m1", "toolu_01", "Bash", new { command = "echo probe > perm-main.txt", description = "Datei schreiben" }),
            T.Rejected("toolu_01"),                       // is_error, toolUseResult "User rejected tool use", toolDenialKind "user-rejected"
            T.Interrupt(forToolUse: true));               // "[Request interrupted by user for tool use]"
        _clock.Advance(0.3);
        Assert.True(_tracker.Poll());
        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.True(_tracker.SessionState().Ready);
    }

    [Fact]
    public void Abgelehntes_tool_result_allein_beendet_die_Freigabe_der_Hauptsitzung()   // ohne Abbruchzeile
    {
        Start(Session);
        Permission(null, "Bash", Bash(MainCommand));
        T.Append(_main, T.AssistantTool("m1", "toolu_01", "Bash", Bash(MainCommand)), T.Rejected("toolu_01"));
        Assert.True(PollLater());
        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Frage_der_Hauptsitzung()
    {
        Start(Session);
        Permission(null, "AskUserQuestion", Question());
        var item = Assert.Single(_tracker.Attention().Items);
        Assert.Equal(new AttentionItem(null, "Hauptsitzung", "question", "AskUserQuestion", "Welche Variante?", _clock.Now), item);
        var state = _tracker.SessionState();
        Assert.False(state.Ready);
        Assert.Equal("question", state.NotReady);
        Assert.Equal(1, _tracker.Snapshot().WaitingCount);
    }

    [Fact]
    public void Abgebrochene_Frage_der_Hauptsitzung()
    {
        Start(Session);
        Permission(null, "AskUserQuestion", Question());
        T.Append(_main,
            T.AssistantTool("m1", "toolu_q1", "AskUserQuestion", Question()),
            T.Rejected("toolu_q1"),
            T.Interrupt(forToolUse: true));
        Assert.True(PollLater());
        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.True(_tracker.SessionState().Ready);
    }

    [Fact]
    public void Bestätigte_Freigabe_der_Hauptsitzung()   // beginnt mit UserPromptSubmit
    {
        Start(Session);
        Prompt("Schreibe die Datei.");
        Permission(null, "Bash", Bash(MainCommand));
        Assert.Equal("permission", _tracker.SessionState().NotReady);

        // Ein Ergebnis eines anderen Aufrufs beendet nichts.
        T.Append(_main, T.AssistantTool("m0", "toolu_00", "Bash", Bash("git status")), T.ToolResult("toolu_00", "sauber"));
        PollLater();
        Assert.Equal(1, _tracker.Attention().Waiting);

        T.Append(_main, T.AssistantTool("m1", "toolu_01", "Bash", Bash(MainCommand)), T.ToolResult("toolu_01", ""));
        Assert.True(PollLater());
        Assert.Equal(0, _tracker.Attention().Waiting);
        var state = _tracker.SessionState();
        Assert.False(state.Ready);
        Assert.Equal("working", state.NotReady);

        Stop();
        Assert.True(_tracker.SessionState().Ready);
    }

    [Fact]
    public void Freigabe_eines_Agenten_sperrt_bereit()
    {
        Start(Session);
        Async("a1", "Suche A");
        Prompt("Bitte prüfen");
        Stop();
        Assert.True(_tracker.SessionState().Ready);

        // Der Dialog des Hintergrund-Agenten steht im Hauptterminal: nicht bereit.
        Permission("a1", "Bash", Bash(SubCommand));
        var state = _tracker.SessionState();
        Assert.Equal((false, "permission"), (state.Ready, state.NotReady));

        // Mit dem Ende der Freigabe wieder bereit.
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore", tool_name = "Bash",
            tool_input = Bash(SubCommand), tool_use_id = "toolu_s1", tool_response = new { stdout = "" },
        }));
        Assert.True(_tracker.SessionState().Ready);

        // Eine Frage eines unbekannten Agenten sperrt ebenso; die Hauptsitzung geht im Grund vor.
        Permission("x9", "AskUserQuestion", Question(), agentType: "beta");
        Assert.Equal("question", _tracker.SessionState().NotReady);
        Permission(null, "Bash", Bash(MainCommand));
        Assert.Equal("permission", _tracker.SessionState().NotReady);
        Stop();
        Assert.Equal("question", _tracker.SessionState().NotReady);
    }

    [Theory]
    [InlineData(499, true)]    // mit dem passenden Aufruf 500 Einträge: alle gemerkt
    [InlineData(500, false)]   // 501 Einträge: der älteste (der passende) ist weggefallen
    public void Zuordnung_im_Hauptprotokoll_merkt_sich_500_Aufrufe(int laterCalls, bool ends)
    {
        Start(Session);
        Prompt("Schreibe die Datei.");
        Permission(null, "Bash", Bash(MainCommand));
        var lines = new List<string> { T.AssistantTool("m0", "toolu_main", "Bash", Bash(MainCommand)) };
        for (var i = 1; i <= laterCalls; i++) lines.Add(T.AssistantTool($"m{i}", $"toolu_{i:000}", "Bash", Bash($"echo {i} > n.txt")));
        lines.Add(T.ToolResult("toolu_main", ""));
        T.Append(_main, lines.ToArray());
        PollLater();
        Assert.Equal(ends ? 0 : 1, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Freigabe_der_Hauptsitzung_endet_mit_dem_Ergebnis_ihres_Aufrufs()
    {
        Start(Session);
        Async("a1", "Suche A");
        Permission(null, "Agent", new { description = "Suche B", prompt = "Erledige Suche B.", subagent_type = "Explore" });
        // Ereignisse eines Agenten gehören nicht zur Hauptsitzung.
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore", tool_name = "Agent",
            tool_input = new { description = "Unterauftrag", prompt = "x" }, tool_use_id = "toolu_s1",
        }));
        // Das PreToolUse derselben Anfrage der Hauptsitzung beendet nichts.
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent",
            tool_input = new { description = "Suche B", prompt = "Erledige Suche B.", subagent_type = "Explore" }, tool_use_id = "toolu_02",
        }));
        Assert.Equal(1, _tracker.Attention().Waiting);

        Async("a2", "Suche B", "toolu_02");   // PostToolUse desselben Aufrufs (gleiches Werkzeug, gleiche Kurzform)
        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Team_Ereignisse_ohne_agent_id_beenden_die_Freigabe_der_Hauptsitzung_nicht()
    {
        Start(Session);
        Permission(null, "Bash", Bash(MainCommand));

        // Vor 2.1.290 fehlt agent_id (Doku hooks): Ereignisse eines Teammates, nicht der Hauptsitzung.
        _tracker.Apply(T.Hook("TeammateIdle", new { session_id = Session, transcript_path = _main, teammate_name = "alpha" }));
        _tracker.Apply(T.Hook("TaskCreated", new
        {
            session_id = Session, transcript_path = _main, task_id = "1", task_subject = "Datei anlegen", teammate_name = "alpha",
        }));
        _tracker.Apply(T.Hook("TaskCompleted", new
        {
            session_id = Session, transcript_path = _main, task_id = "1", task_subject = "Datei anlegen", teammate_name = "alpha",
        }));
        Assert.Null(Assert.Single(_tracker.Attention().Items).AgentId);

        Stop();   // ein anderes Ereignis der Hauptsitzung beendet sie
        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Fremde_Sitzung_ohne_agent_id_wartet_nicht_als_Hauptsitzung()
    {
        Start(Session);
        _tracker.Apply(T.Hook("PermissionRequest", new
        {
            session_id = "sess-fremd", transcript_path = MainTranscript("sess-fremd"), hook_event_name = "PermissionRequest",
            tool_name = "Bash", tool_input = Bash(MainCommand),
        }));
        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.True(_tracker.SessionState().Ready);
    }

    [Fact]
    public void Notification_permission_prompt_nur_als_Rückfall()
    {
        Start(Session);
        Prompt("Schreibe die Datei.");

        // Ohne offene Freigabe: die Hauptsitzung wartet, ohne Werkzeug und Kurzform.
        PermissionPrompt();
        var item = Assert.Single(_tracker.Attention().Items);
        Assert.Equal(new AttentionItem(null, "Hauptsitzung", "permission", "", "", _clock.Now), item);
        Assert.Equal("permission", _tracker.SessionState().NotReady);

        // … endet mit dem nächsten tool_result im Hauptprotokoll (welchem auch immer).
        T.Append(_main, T.AssistantTool("m1", "toolu_01", "Bash", Bash(MainCommand)), T.ToolResult("toolu_01", ""));
        Assert.True(PollLater());
        Assert.Equal(0, _tracker.Attention().Waiting);

        // … bzw. mit einem Abbruch im Hauptprotokoll.
        PermissionPrompt();
        T.Append(_main, T.Interrupt(forToolUse: false));
        Assert.True(PollLater());
        Assert.Equal(0, _tracker.Attention().Waiting);

        // … bzw. mit dem nächsten Hook der Hauptsitzung.
        PermissionPrompt();
        Stop();
        Assert.Equal(0, _tracker.Attention().Waiting);

        // Bei offener Freigabe eines Agenten: keine zweite.
        Async("a1", "Suche A");
        Permission("a1", "Bash", Bash(SubCommand));
        PermissionPrompt();
        Assert.Equal("a1", Assert.Single(_tracker.Attention().Items).AgentId);
    }

    [Fact]
    public void Wartende_stehen_nach_der_Zeit_ihrer_Anfrage()
    {
        Start(Session);
        Async("a1", "Suche A");
        Async("a2", "Suche B", "toolu_02");
        Permission("a2", "Bash", Bash("echo zwei > b.txt"));
        Permission(null, "Bash", Bash(MainCommand));   // gleiche Zeit: Reihenfolge der Ankunft
        _clock.Advance(1);
        Permission("a1", "Bash", Bash(SubCommand));
        Assert.Equal(new string?[] { "a2", null, "a1" }, _tracker.Attention().Items.Select(i => i.AgentId).ToArray());

        _clock.Advance(1);
        Permission("a2", "Bash", Bash("echo neu > b.txt"));   // ersetzt die alte Anfrage von a2, neue Zeit
        Assert.Equal(new string?[] { null, "a1", "a2" }, _tracker.Attention().Items.Select(i => i.AgentId).ToArray());

        _clock.Advance(-10);                                  // Uhr springt zurück (Vertrag: nach Since, nicht nach Ankunft)
        Permission("a1", "Bash", Bash(SubCommand));
        Assert.Equal(new string?[] { "a1", null, "a2" }, _tracker.Attention().Items.Select(i => i.AgentId).ToArray());
    }

    [Theory]
    [InlineData("prompt_input_exit", false)]
    [InlineData("other", false)]
    [InlineData("clear", true)]
    [InlineData("resume", true)]
    public void Sitzungsende_beendet_alles_Warten(string reason, bool agentKeepsWaiting)
    {
        TwoWaiting();
        SessionEnd(reason);
        var attention = _tracker.Attention();
        if (agentKeepsWaiting)
        {
            Assert.Equal("a1", Assert.Single(attention.Items).AgentId);
            Assert.Equal("waiting", Agent("a1").State);
        }
        else
        {
            Assert.Equal(0, attention.Waiting);
        }
    }

    [Fact]
    public void Neuer_Prozess_beendet_alles_Warten()
    {
        TwoWaiting();
        Start("sess-9", "startup");
        Assert.Equal(0, _tracker.Attention().Waiting);
    }

    [Fact]
    public void Prozessende_beendet_Warten_und_Bereitschaft()
    {
        TwoWaiting();
        var version = _tracker.Version;
        _tracker.ProcessExited();
        Assert.True(_tracker.Version > version);
        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.Equal(0, _tracker.Snapshot().WaitingCount);
        var state = _tracker.SessionState();
        Assert.False(state.Ready);
        Assert.Equal("ended", state.NotReady);

        version = _tracker.Version;
        _tracker.ProcessExited();                  // ein zweiter Aufruf ändert nichts
        Assert.Equal(version, _tracker.Version);

        Start(Session, "startup");
        Assert.True(_tracker.SessionState().Ready);
    }

    // ------------------------------------------------------------------ Vordergrund-Agenten

    /// <summary>Vordergrund-Agent a7: <c>PreToolUse</c> Agent (<c>toolu_7</c>), <c>SubagentStart</c>, <c>.meta.json</c>
    /// mit <c>toolUseId</c>; nach dem <c>Poll</c> kennt der Tracker die <c>tool_use_id</c> des Aufrufs.</summary>
    private void ForegroundAgent()
    {
        Start(Session);
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_7",
            tool_input = new { description = "Prüfung", prompt = "Prüfe den Code.", subagent_type = "general-purpose" },
        }));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a7", agent_type = "general-purpose" }));
        var meta = AgentMeta.MetaPathFor(SubagentPath("a7"));
        Directory.CreateDirectory(Path.GetDirectoryName(meta)!);
        File.WriteAllText(meta, """{"agentType":"general-purpose","toolUseId":"toolu_7"}""");
        PollLater();
        _tracker.TakeNotices();
        Assert.Equal("running", Agent("a7").State);
    }

    [Fact]
    public void Vordergrund_Agent_Fehler_aus_dem_Hauptprotokoll()
    {
        ForegroundAgent();
        T.Append(_main,
            T.AssistantTool("m1", "toolu_7", "Agent", new { description = "Prüfung", prompt = "Prüfe den Code.", subagent_type = "general-purpose" }),
            T.ToolResult("toolu_7", "Agent failed: API Error", isError: true));
        Assert.True(PollLater());
        Assert.Equal("error", Agent("a7").State);
        var notice = Assert.Single(_tracker.TakeNotices());
        Assert.Equal(new TrackerNotice("agent-error", "a7", "Prüfung", null), notice);
    }

    [Fact]
    public void Vordergrund_Fehler_im_selben_Takt_wie_die_Meta()   // Poll liest das Hauptprotokoll nach den Agenten
    {
        Start(Session);
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_7",
            tool_input = new { description = "Prüfung", prompt = "Prüfe den Code.", subagent_type = "general-purpose" },
        }));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a7", agent_type = "general-purpose" }));
        var meta = AgentMeta.MetaPathFor(SubagentPath("a7"));
        Directory.CreateDirectory(Path.GetDirectoryName(meta)!);
        File.WriteAllText(meta, """{"agentType":"general-purpose","toolUseId":"toolu_7"}""");
        T.Append(_main, T.ToolResult("toolu_7", "Agent failed", isError: true));

        Assert.True(PollLater());
        Assert.Equal("error", Agent("a7").State);
    }

    [Fact]
    public void Abgebrochener_Vordergrund_Agent_ist_gestoppt()   // Annahme (c) 9: Esc während des Agenten
    {
        ForegroundAgent();
        T.Append(_main, T.ToolResult("toolu_7", "[Request interrupted by user for tool use]", isError: true));
        Assert.True(PollLater());
        Assert.Equal("stopped", Agent("a7").State);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Abgelehnter_Vordergrund_Agent_ist_gestoppt()
    {
        ForegroundAgent();
        T.Append(_main, T.Rejected("toolu_7"));
        Assert.True(PollLater());
        Assert.Equal("stopped", Agent("a7").State);
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Erfolgreiches_tool_result_eines_Vordergrund_Agenten_ändert_nichts()
    {
        ForegroundAgent();
        T.Append(_main, T.ToolResult("toolu_7", "Ergebnis"));
        PollLater();
        Assert.Equal("running", Agent("a7").State);   // fertig macht ihn das SubagentStop
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Tool_result_eines_Hintergrund_Agenten_ist_nie_ein_Fehler()
    {
        Start(Session);
        Async("a8", "Suche H", "toolu_8");
        T.Append(_main, T.ToolResult("toolu_8", "Async agent launched", isError: true));
        PollLater();
        Assert.Equal("running", Agent("a8").State);
        Assert.Empty(_tracker.TakeNotices());
    }
}
