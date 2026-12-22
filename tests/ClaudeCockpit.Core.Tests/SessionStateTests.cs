// SessionStateTests.cs
// Stand: 2026-12-22
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionStateTests : TrackerTestBase
{
    private SessionStateDto State() => _tracker.SessionState();

    private void Prompt(string prompt, string session = Session) =>
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = session, transcript_path = MainTranscript(session), prompt }));

    private void Stop(string session = Session) =>
        _tracker.Apply(T.Hook("Stop", new { session_id = session, transcript_path = MainTranscript(session), stop_hook_active = false }));

    private bool PollLater()
    {
        _clock.Advance(0.3);
        return _tracker.Poll();
    }

    private void AssertReady(bool ready, string? reason = null)
    {
        var state = State();
        Assert.Equal((ready, ready ? null : reason), (state.Ready, state.NotReady));
    }

    [Fact]
    public void Hooks_pending_bis_zum_ersten_Ereignis()
    {
        Assert.Equal(new SessionStateDto(null, null, null, null, false, "starting", "pending", 0), State());

        _tracker.Apply(T.Hook("SessionStart", new
        {
            session_id = Session, source = "startup", transcript_path = _main, model = "claude-opus-5-5",
            permission_mode = "default", effort = new { level = "high" },
        }));

        Assert.Equal(new SessionStateDto("Opus 5.5", "claude-opus-5-5", "high", "default", true, null, "ok", 0), State());
    }

    [Fact]
    public void Turns_zählt_jedes_Stop_der_Hauptsitzung()   // Haken am Reiter „Terminal“
    {
        Start(Session);
        Assert.Equal(0, State().Turns);

        Stop();
        Assert.Equal(1, State().Turns);

        // Stop eines Agenten, einer fremden Sitzung und StopFailure zählen nicht.
        _tracker.Apply(T.Hook("Stop", new { session_id = Session, transcript_path = _main, agent_id = "a1", stop_hook_active = false }));
        Assert.Equal(1, State().Turns);
        Stop("fremd");
        Assert.Equal(1, State().Turns);
        _tracker.Apply(T.Hook("StopFailure", new
        {
            session_id = Session, transcript_path = _main, error = "rate_limit", last_assistant_message = "API Error",
        }));
        Assert.Equal(1, State().Turns);

        // Nach /clear zählt es weiter (nie zurückgesetzt).
        Start(Session2, "clear");
        Assert.Equal(1, State().Turns);
        Stop(Session2);
        Assert.Equal(2, State().Turns);
    }

    [Fact]
    public void Erstes_Ereignis_ohne_SessionStart_setzt_Hooks_ok()   // ohne curl.exe kommt kein SessionStart
    {
        Prompt("Hallo");
        Assert.Equal("ok", State().Hooks);
        AssertReady(false, "working");
        Stop();
        AssertReady(true);
    }

    [Fact]
    public void Bereit_nur_ohne_Arbeit()
    {
        Start(Session);
        AssertReady(true);

        Prompt("Bitte prüfen");
        AssertReady(false, "working");
        Stop();
        AssertReady(true);

        // Ereignisse mit agent_id, SubagentStop und laufende Hintergrund-Agenten ändern nichts.
        Async("a1", "Suche A");
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore" }));
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore", tool_name = "Agent",
            tool_input = new { description = "x", prompt = "x" }, tool_use_id = "toolu_s1",
        }));
        AssertReady(true);
        Prompt("Noch etwas");
        _tracker.Apply(T.Hook("Stop", new { session_id = Session, transcript_path = _main, agent_id = "a1", stop_hook_active = false }));
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore", last_assistant_message = "fertig",
        }));
        AssertReady(false, "working");
        Stop();
        AssertReady(true);

        // Eine Meldung eines Hintergrund-Agenten ist ein UserPromptSubmit: Claude arbeitet bis zum Stop.
        Prompt(T.TaskNotification("a1", "completed"));
        AssertReady(false, "working");
        Stop();
        AssertReady(true);
    }

    [Fact]
    public void Ereignisse_fremder_oder_früherer_Sitzungen_ändern_die_Bereitschaft_nicht()
    {
        Start(Session);
        Prompt("Fremd", "sess-fremd");
        AssertReady(true);
        Prompt("Bitte prüfen");
        Stop("sess-fremd");
        AssertReady(false, "working");
    }

    [Fact]
    public void Abbruch_mit_Esc_macht_bereit()
    {
        Start(Session);
        Prompt("Bitte prüfen");
        AssertReady(false, "working");
        T.Append(_main, T.Interrupt(forToolUse: false));
        Assert.True(PollLater());
        AssertReady(true);
    }

    [Fact]
    public void Lokaler_Befehl_macht_nur_nach_Schrägstrich_bereit()   // Anhang B, Planteil B, 3
    {
        Start(Session);
        Prompt("/effort");
        AssertReady(false, "working");
        T.Append(_main, T.LocalCommand("Set effort level to high (this session only): Comprehensive implementation"));
        Assert.True(PollLater());
        AssertReady(true);

        Prompt("Bitte prüfen");
        AssertReady(false, "working");
        T.Append(_main, T.LocalCommand("Session renamed to: test"));
        PollLater();
        AssertReady(false, "working");
    }

    [Fact]
    public void Leerlauf_Meldung_macht_bereit()
    {
        Start(Session);
        Prompt("Bitte prüfen");
        _tracker.Apply(T.Hook("Notification", new
        {
            session_id = Session, transcript_path = _main, message = "Claude is waiting for your input", notification_type = "idle_prompt",
        }));
        AssertReady(true);
    }

    [Theory]
    [InlineData("startup", true)]
    [InlineData("resume", true)]
    [InlineData("clear", true)]
    [InlineData("compact", false)]
    public void SessionStart_macht_frei_außer_compact(string source, bool ready)
    {
        Start(Session);
        Prompt("Bitte prüfen");
        Start(Session, source);   // compact: auch automatisch mitten in der Runde (Doku hooks)
        AssertReady(ready, "working");
    }

    [Fact]
    public void StopFailure_macht_frei_ohne_Hinweis_fertig()
    {
        Start(Session);
        Prompt("Bitte prüfen");
        _tracker.TakeNotices();

        // Ein StopFailure eines Agenten (falls es eins gibt) macht die Hauptsitzung nicht frei und meldet nichts.
        _tracker.Apply(T.Hook("StopFailure", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", error = "rate_limit",
            last_assistant_message = "API Error: Rate limit reached",
        }));
        AssertReady(false, "working");
        Assert.Empty(_tracker.TakeNotices());

        _tracker.Apply(T.Hook("StopFailure", new
        {
            session_id = Session, transcript_path = _main, cwd = @"C:\Projekt", error = "rate_limit",
            error_details = "429 Too Many Requests", last_assistant_message = "API Error: Rate limit reached",
        }));
        AssertReady(true);
        // kein „Claude ist fertig“, dafür genau der Fehler der Hauptsitzung
        Assert.Equal([new TrackerNotice("main-error", null, null, "API Error: Rate limit reached")], _tracker.TakeNotices());
    }

    [Fact]
    public void StopFailure_erzeugt_Hinweis_main_error_mit_Text()
    {
        Start(Session);
        Assert.False(_tracker.MainWorking);

        void Fail(object payload)
        {
            Prompt("Los");
            Assert.True(_tracker.MainWorking);
            _tracker.TakeNotices();
            _tracker.Apply(T.Hook("StopFailure", payload));
            Assert.False(_tracker.MainWorking);
        }

        // Grund = last_assistant_message, ohne Steuerzeichen, geglättet, höchstens 200 Zeichen
        Fail(new { session_id = Session, transcript_path = _main, error = "rate_limit", last_assistant_message = "API Error:\a Rate\r\nlimit" });
        Assert.Equal([new TrackerNotice("main-error", null, null, "API Error: Rate limit")], _tracker.TakeNotices());
        Fail(new { session_id = Session, transcript_path = _main, error = "unknown", last_assistant_message = new string('x', 300) });
        Assert.Equal(new string('x', 199) + "…", Assert.Single(_tracker.TakeNotices()).Reason);

        // sonst error (auch, wenn last_assistant_message nach dem Säubern leer ist); ohne beides kein Grund
        Fail(new { session_id = Session, transcript_path = _main, error = "overloaded" });
        Assert.Equal("overloaded", Assert.Single(_tracker.TakeNotices()).Reason);
        Fail(new { session_id = Session, transcript_path = _main, error = "rate_limit", last_assistant_message = " \a " });
        Assert.Equal("rate_limit", Assert.Single(_tracker.TakeNotices()).Reason);
        Fail(new { session_id = Session, transcript_path = _main });
        Assert.Equal([new TrackerNotice("main-error", null, null, null)], _tracker.TakeNotices());

        // fremde Sitzung: kein Hinweis
        _tracker.Apply(T.Hook("StopFailure", new { session_id = Session2, error = "rate_limit", last_assistant_message = "fremd" }));
        Assert.Empty(_tracker.TakeNotices());
    }

    [Fact]
    public void Team_Ereignisse_ohne_agent_id_ändern_den_Sitzungszustand_nicht()
    {
        Start(Session);
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, prompt = "Los", permission_mode = "default" }));
        _tracker.Apply(T.Hook("TeammateIdle", new
        {
            session_id = Session, transcript_path = _main, teammate_name = "alpha", permission_mode = "acceptEdits",
            effort = new { level = "low" },
        }));
        Assert.Equal(("default", (string?)null), (State().PermissionMode, State().Effort));
    }

    [Fact]
    public void Sitzungsende_beendet_die_Bereitschaft_bis_zum_nächsten_Start()
    {
        Start(Session);
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason = "clear" }));
        AssertReady(true);   // /clear: es geht gleich weiter

        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason = "prompt_input_exit" }));
        AssertReady(false, "ended");
        Stop();
        AssertReady(false, "ended");
        Start(Session, "resume");
        AssertReady(true);
    }

    [Fact]
    public void Modell_folgt_der_letzten_Antwort_und_dem_Schalter()
    {
        Start(Session);
        T.Append(_main, T.AssistantText("m1", "Hallo", model: "claude-fable-5-1"));
        Assert.True(PollLater());
        Assert.Equal(("Fable 5.1", "claude-fable-5-1"), (State().Model, State().ModelId));

        T.Append(_main, T.LocalCommand("Set model to `Sonnet 5.5` for this session only"));
        Assert.True(PollLater());
        Assert.Equal(("Sonnet 5.5", (string?)null), (State().Model, State().ModelId));

        T.Append(_main, T.AssistantText("m2", "Weiter", model: "claude-sonnet-5-5"));
        Assert.True(PollLater());
        Assert.Equal(("Sonnet 5.5", "claude-sonnet-5-5"), (State().Model, State().ModelId));
    }

    [Fact]
    public void Künstliche_Antwort_ändert_das_Modell_nicht()
    {
        _tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "startup", transcript_path = _main, model = "claude-opus-5-5" }));
        T.Append(_main, T.AssistantText("m1", "Failed to authenticate", model: "<synthetic>"));
        PollLater();
        Assert.Equal("Opus 5.5", State().Model);
    }

    [Fact]
    public void Effort_aus_Hook_Protokoll_und_Schalter()
    {
        Start(Session);
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, prompt = "Los", effort = new { level = "medium" } }));
        Assert.Equal("medium", State().Effort);

        T.Append(_main, T.AssistantText("m1", "Antwort", model: "claude-opus-5-5", effort: "xhigh"));
        Assert.True(PollLater());
        Assert.Equal("xhigh", State().Effort);

        T.Append(_main, T.LocalCommand("Set effort level to high (this session only): Comprehensive implementation"));
        Assert.True(PollLater());
        Assert.Equal("high", State().Effort);

        // Das Agent-Werkzeug hat ein eigenes effort: Ereignisse mit agent_id zählen nicht.
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore", tool_name = "Agent",
            tool_input = new { description = "x", prompt = "x" }, tool_use_id = "toolu_s1", effort = new { level = "low" },
        }));
        Assert.Equal("high", State().Effort);

        // Unbekannte Stufen zählen nicht; effort als Text wird vertragen.
        _tracker.Apply(T.Hook("Stop", new { session_id = Session, transcript_path = _main, effort = new { level = "turbo" } }));
        Assert.Equal("high", State().Effort);
        _tracker.Apply(T.Hook("Stop", new { session_id = Session, transcript_path = _main, effort = "max" }));
        Assert.Equal("max", State().Effort);
    }

    [Fact]
    public void Ultracode_folgt_dem_zuletzt_gelesenen_Signal()
    {
        Start(Session);
        Assert.Null(State().Ultracode);   // unbekannt, bis Claude etwas dazu schreibt

        T.Append(_main, T.LocalCommand("Ultracode on (this session only): dynamic workflows on every task. Effort stays xhigh."));
        Assert.True(PollLater());
        Assert.True(State().Ultracode);

        T.Append(_main, T.LocalCommand("Set effort level to high (this session only): Comprehensive implementation"));
        Assert.True(PollLater());
        Assert.Equal(("high", true), (State().Effort, State().Ultracode));   // Stufe und Ultracode sind unabhängig

        T.Append(_main, T.Attachment("ultra_effort_exit"));
        Assert.True(PollLater());
        Assert.False(State().Ultracode);

        T.Append(_main, T.Attachment("workflow_keyword_request"));
        PollLater();
        Assert.False(State().Ultracode);
    }

    [Fact]   // /clear behält den Zustand (gleicher Prozess), ein neuer Prozess beginnt unbekannt
    public void Ultracode_bleibt_ueber_clear_und_endet_mit_dem_Prozess()
    {
        Start(Session);
        T.Append(_main, T.Attachment("ultra_effort_enter", "full"));
        Assert.True(PollLater());

        var second = Path.Combine(Path.GetDirectoryName(_main)!, "nach-clear.jsonl");
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason = "clear" }));
        _tracker.Apply(T.Hook("SessionStart", new { session_id = "nach-clear", source = "clear", transcript_path = second }));
        Assert.True(State().Ultracode);

        var version = _tracker.Version;
        _tracker.ClaudeStarted();
        Assert.Null(State().Ultracode);
        Assert.True(_tracker.Version > version);   // damit die Oberfläche den neuen Zustand bekommt
        version = _tracker.Version;
        _tracker.ClaudeStarted();
        Assert.Equal(version, _tracker.Version);
    }

    [Fact]
    public void PermissionMode_nur_aus_der_Hauptsitzung()
    {
        Start(Session);
        Assert.Null(State().PermissionMode);
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, prompt = "Plan", permission_mode = "plan" }));
        Assert.Equal("plan", State().PermissionMode);
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore", tool_name = "Agent",
            tool_input = new { description = "x", prompt = "x" }, tool_use_id = "toolu_s1", permission_mode = "acceptEdits",
        }));
        Assert.Equal("plan", State().PermissionMode);
    }

    [Fact]
    public void Bestehendes_Hauptprotokoll_wird_ab_dem_Ende_gelesen()
    {
        T.Append(_main, T.AssistantText("m0", "Alte Antwort", model: "claude-opus-4-8"), T.Interrupt(forToolUse: false));
        _tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "resume", transcript_path = _main, model = "claude-opus-5-5" }));
        Prompt("Weiter");
        PollLater();
        Assert.Equal("Opus 5.5", State().Model);           // die alte Antwort wurde nicht gelesen
        AssertReady(false, "working");              // die alte Abbruchzeile auch nicht

        T.Append(_main, T.AssistantText("m1", "Neue Antwort", model: "claude-fable-5-1"));
        Assert.True(PollLater());
        Assert.Equal("Fable 5.1", State().Model);
    }

    [Fact]
    public void Neues_Hauptprotokoll_wird_ab_Anfang_gelesen()
    {
        const string session = "sess-3";
        var path = MainTranscript(session);
        Assert.False(File.Exists(path));
        _tracker.Apply(T.Hook("SessionStart", new { session_id = session, source = "startup", transcript_path = path, model = "claude-opus-5-5" }));
        Prompt("Hallo", session);

        T.Append(path, T.AssistantText("m1", "Antwort", model: "claude-fable-5-1"), T.Interrupt(forToolUse: false));
        Assert.True(PollLater());
        Assert.Equal("Fable 5.1", State().Model);   // erste Zeile
        AssertReady(true);                           // zweite Zeile
    }

    [Fact]
    public void Neue_Hauptsitzung_wechselt_den_Monitor()
    {
        Start(Session);
        Start(Session2, "clear");
        Prompt("Weiter", Session2);

        T.Append(_main, T.AssistantText("m1", "Alt", model: "claude-fable-5-1"), T.Interrupt(forToolUse: false));
        PollLater();
        Assert.Null(State().Model);                  // die Zeilen der alten Datei wirken nicht mehr
        AssertReady(false, "working");

        T.Append(_main2, T.Interrupt(forToolUse: false));
        Assert.True(PollLater());
        AssertReady(true);
    }

    [Fact]
    public void Hauptprotokoll_nach_außen_nur_als_geprüfter_Pfad()
    {
        var roundabout = _tmp.Combine("projects", "demo", "umweg", "..", Session + ".jsonl");
        _tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "startup", transcript_path = roundabout }));
        Assert.Equal(_main, _tracker.MainTranscript);   // normalisiert, derselbe Pfad, den der Monitor liest

        Prompt("Bitte prüfen");                          // der Pfad aus der Sitzung wird ebenso gelesen
        T.Append(_main, T.Interrupt(forToolUse: false));
        Assert.True(PollLater());
        AssertReady(true);

        // Ein gesperrter Pfad (relativ) wird nicht herausgegeben.
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = "sess-1.jsonl", prompt = "Weiter" }));
        Assert.Null(_tracker.MainTranscript);
    }

    [Fact]
    public void Gesperrter_Hauptprotokollpfad()
    {
        const string blocked = @"\\127.0.0.1\cockpit-test\sess-1.jsonl";   // UNC; bei einem Rückschritt nur localhost, kein Netz
        var ex = Record.Exception(() =>
        {
            _tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "startup", transcript_path = blocked }));
            _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = blocked, prompt = "Hallo" }));
            _tracker.Poll();
        });
        Assert.Null(ex);
        Assert.Equal("ok", State().Hooks);
        Assert.Single(_log, l => l == "Pfad gesperrt: Hauptprotokoll");   // einmal, ohne den Pfad
    }

    private static string TitleLine(bool custom, string title) => custom
        ? $"{{\"type\":\"custom-title\",\"customTitle\":\"{title}\",\"sessionId\":\"{Session}\"}}"
        : $"{{\"type\":\"ai-title\",\"aiTitle\":\"{title}\",\"sessionId\":\"{Session}\"}}";

    [Fact]
    public void Titel_der_Hauptsitzung_aus_dem_Protokoll()   // Titel live für die Statusdatei
    {
        // Titel aus der Zeit vor dem Start (fortgesetzte Sitzung) zählen nicht: das Protokoll wird ab dem Ende gelesen.
        T.Append(_main, TitleLine(custom: true, "Alt"), TitleLine(custom: false, "Alt KI"));
        Start(Session, "resume");
        PollLater();
        Assert.Null(_tracker.MainTitle);

        T.Append(_main, TitleLine(custom: false, "KI 1"));
        PollLater();
        Assert.Equal("KI 1", _tracker.MainTitle);
        T.Append(_main, TitleLine(custom: false, "KI 2"));
        PollLater();
        Assert.Equal("KI 2", _tracker.MainTitle);
        T.Append(_main, TitleLine(custom: true, "Mein Titel"), TitleLine(custom: false, "KI 3"));
        PollLater();
        Assert.Equal("Mein Titel", _tracker.MainTitle);
        T.Append(_main, TitleLine(custom: true, "Mein Titel 2"));
        PollLater();
        Assert.Equal("Mein Titel 2", _tracker.MainTitle);

        // Neue Hauptsitzung (/clear): neues Protokoll, der alte Titel gilt nicht mehr.
        Start(Session2, "clear");
        PollLater();
        Assert.Null(_tracker.MainTitle);
        T.Append(_main2, TitleLine(custom: false, "Nach clear"));
        PollLater();
        Assert.Equal("Nach clear", _tracker.MainTitle);
    }
}
