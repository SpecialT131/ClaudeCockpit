// BackgroundSessionsTests.cs – Hintergrund-Sitzungen im AgentTracker (Claudes Agentenansicht, /bg)
// Zweck: Fremde Ereignisse (HookOrigin Foreign, T.Bg) gehen in
//        die Liste „Hintergrund“ (Snapshot().Background, BackgroundCandidates) und ändern weder Hauptsitzung, cwd,
//        Hinweise, Workfiles, Agenten-Kacheln noch den Schalter (SessionState); ihr Warten zählt in Attention() und
//        WaitingCount. /bg = eigenes SessionEnd prompt_input_exit, binnen 10 s ein fremdes SessionStart fork mit
//        Kurzkennung (MovedTo); ClaudeStarted löscht die Verlagerung. Meldungen agent_* der Agentenansicht ändern den
//        Zustand der Hauptsitzung nicht; Reserve-Sitzungen erscheinen erst mit dem ersten Auftrag; höchstens
//        50 Einträge. MovedTo endet mit der verlagerten Sitzung (SessionEnd, Verdrängen);
//        verdrängt werden zuerst beendete, dann unbenutzte Reserven, dann sichtbare Einträge.
// Stand: 2026-12-05
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Tests;

public sealed class BackgroundSessionsTests : TrackerTestBase
{
    /// <summary>Kurzkennung der gemessenen Hintergrund-Sitzung aus /bg; Standard von <c>T.Bg</c>.</summary>
    private const string Job = "e111df78";
    private const string BgSession = "bg-1";

    private BackgroundSnapshotDto Background => _tracker.Snapshot().Background!;

    private BackgroundSessionDto Single() => Assert.Single(Background.Sessions);

    private void Bg(string eventName, object payload, string? jobId = Job, int pid = 44396) =>
        _tracker.Apply(T.Bg(eventName, payload, jobId, pid));

    private void Fork(string session = BgSession, string? jobId = Job) =>
        Bg("SessionStart", new { session_id = session, source = "fork", cwd = @"C:\anders", transcript_path = MainTranscript(session) }, jobId);

    private void OwnPrompt(string prompt = "los") =>
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, prompt, permission_mode = "default" }));

    private void OwnStop() =>
        _tracker.Apply(T.Hook("Stop", new { session_id = Session, transcript_path = _main, stop_hook_active = false }));

    private void OwnSessionEnd(string reason) =>
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, transcript_path = _main, reason }));

    private static object BashLs() => new { command = "ls", description = "Dateien zeigen" };

    private int Seen(string key) => _log.Count(l => l.StartsWith($"Hintergrund-Sitzung gesehen: {key} (", StringComparison.Ordinal));

    [Fact]
    public void InstructionsLoaded_einer_Hintergrund_Sitzung_legt_keinen_Eintrag_an()
    {
        Start(Session);
        var version = _tracker.Version;

        Bg("InstructionsLoaded", new { session_id = BgSession, file_path = @"C:\anders\CLAUDE.md", load_reason = "session_start" });

        Assert.Same(BackgroundSnapshotDto.Empty, _tracker.Snapshot().Background);
        Assert.Equal(version, _tracker.Version);
        Assert.Equal(0, Seen(Job));
        Assert.Equal(Session, _tracker.SessionId);
    }

    [Fact]
    public void Fremdes_SessionStart_wechselt_die_Hauptsitzung_nicht()
    {
        Start(Session);
        Assert.Same(BackgroundSnapshotDto.Empty, _tracker.Snapshot().Background);   // ohne Hintergrund-Sitzung leer
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, cwd = @"C:\proj", prompt = "los" }));
        var transcript = _tracker.MainTranscript;

        Fork();

        Assert.Equal(Session, _tracker.SessionId);
        Assert.Equal(Session, _tracker.Snapshot().SessionId);
        Assert.Equal(@"C:\proj", _tracker.Cwd);
        Assert.Equal(transcript, _tracker.MainTranscript);
        var bg = Single();
        Assert.Equal((Job, Job, "ready", 0, (AttentionInfo?)null), (bg.Key, bg.JobId, bg.State, bg.Agents, bg.Attention));
        Assert.Equal((_clock.Now, _clock.Now), (bg.Since, bg.LastActivity));
        Assert.Null(Background.MovedTo);
        Assert.DoesNotContain(_log, l => l.StartsWith("Sitzung gewechselt", StringComparison.Ordinal));
        Assert.Contains("Hintergrund-Sitzung gesehen: e111df78 (SessionStart fork, Prozess 44396).", _log);
    }

    [Fact]
    public void Nach_ProcessExited_uebernimmt_ein_fremdes_Ereignis_nicht()
    {
        Start(Session);
        _tracker.ProcessExited();

        Bg("UserPromptSubmit", new { session_id = BgSession, transcript_path = MainTranscript(BgSession), cwd = @"C:\anders", prompt = "Hallo" });

        Assert.Equal(Session, _tracker.SessionId);
        Assert.Equal("ended", _tracker.SessionState().NotReady);
        Assert.False(_tracker.MainWorking);
        Assert.Equal("running", Single().State);

        // Gegenprobe: Ein eigenes Ereignis einer anderen Sitzung (neuer Prozess nach „Neu starten“) übernimmt wie bisher.
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session2, transcript_path = _main2, prompt = "weiter" }));
        Assert.Equal(Session2, _tracker.SessionId);
    }

    [Fact]
    public void Subagenten_einer_Hintergrund_Sitzung_ergeben_nur_einen_Zaehler()
    {
        Start(Session);
        Fork();
        var transcript = MainTranscript(BgSession);
        Bg("SubagentStart", new { session_id = BgSession, transcript_path = transcript, agent_id = "agent-a1", agent_type = "Explore" });
        Bg("SubagentStart", new { session_id = BgSession, transcript_path = transcript, agent_id = "a2", agent_type = "Explore" });
        Bg("SubagentStart", new { session_id = BgSession, transcript_path = transcript, agent_id = "a1", agent_type = "Explore" });   // dieselbe, normalisiert

        Assert.Empty(_tracker.Snapshot().Agents);
        Assert.Equal(2, Single().Agents);

        Bg("SubagentStop", new { session_id = BgSession, transcript_path = transcript, agent_id = "agent-a1", agent_type = "Explore", last_assistant_message = "fertig" });
        Assert.Equal(1, Single().Agents);
        Assert.Empty(_tracker.Snapshot().Agents);
        Assert.DoesNotContain(_log, l => l.StartsWith("Agent angelegt", StringComparison.Ordinal));

        // Das Ende der Sitzung nimmt ihre Agenten mit; nach dem Neustart zählt sie von vorn.
        Bg("SessionEnd", new { session_id = BgSession, reason = "other" });
        Fork("bg-1b");
        Assert.Equal(0, Single().Agents);
    }

    [Fact]
    public void Reserve_erscheint_erst_mit_dem_ersten_Auftrag()
    {
        Start(Session);
        Async("a1");   // eigener Hintergrund-Agent
        Bg("SessionStart", new { session_id = "res-1", source = "startup" }, jobId: "4e1fc278");

        Assert.Empty(Background.Sessions);
        Assert.Empty(_tracker.BackgroundCandidates());
        Assert.Equal("running", Summary("a1").State);   // startup einer fremden Sitzung beendet keine eigenen Agenten

        Bg("UserPromptSubmit", new { session_id = "res-1", prompt = "Antworte nur mit OK." }, jobId: "4e1fc278");
        var s = Single();
        Assert.Equal(("4e1fc278", "running"), (s.Key, s.State));
        Assert.Single(_tracker.BackgroundCandidates());
    }

    [Fact]
    public void Zustaende_laeuft_wartet_bereit_beendet()
    {
        Start(Session);
        var since = _clock.Now;
        Bg("UserPromptSubmit", new { session_id = BgSession, prompt = "x" });
        Assert.Equal(("running", (AttentionInfo?)null), (Single().State, Single().Attention));

        _clock.Advance(1);
        Bg("PermissionRequest", new { session_id = BgSession, tool_name = "Bash", tool_input = BashLs() });
        var waiting = Single();
        Assert.Equal("waiting", waiting.State);
        Assert.Equal(new AttentionInfo("permission", "Bash", "ls", _clock.Now), waiting.Attention);

        Bg("PreToolUse", new { session_id = BgSession, tool_name = "Agent", tool_input = new { prompt = "p" } });   // Warten bleibt
        Assert.Equal("waiting", Single().State);

        Bg("PostToolUse", new { session_id = BgSession, tool_name = "Bash", tool_input = BashLs() });
        Assert.Equal(("running", (AttentionInfo?)null), (Single().State, Single().Attention));

        _clock.Advance(5);
        Bg("Stop", new { session_id = BgSession });
        Assert.Equal("ready", Single().State);
        Assert.Equal((since, _clock.Now), (Single().Since, Single().LastActivity));

        Bg("Notification", new { session_id = BgSession, notification_type = "idle_prompt", message = "wartet" });
        Assert.Equal("ready", Single().State);

        Bg("SessionEnd", new { session_id = BgSession, reason = "other" });
        Assert.Empty(Background.Sessions);
        Assert.Empty(_tracker.BackgroundCandidates());
        Assert.Contains("Hintergrund-Sitzung beendet: e111df78 (other).", _log);

        Fork("bg-1b");   // Neustart (claude respawn): derselbe Eintrag wieder offen
        Assert.Equal(("ready", since), (Single().State, Single().Since));
    }

    [Fact]
    public void Frage_und_Rueckfall_aus_Notification()
    {
        Start(Session);
        Bg("UserPromptSubmit", new { session_id = BgSession, prompt = "x" });
        Bg("Notification", new { session_id = BgSession, notification_type = "permission_prompt", message = "Claude needs your permission" });
        Assert.Equal(("waiting", "permission", ""), (Single().State, Single().Attention!.Kind, Single().Attention!.Tool));

        // Eine Freigabe ersetzt den Rückfall; eine weitere Notification permission_prompt ändert sie nicht.
        Bg("PermissionRequest", new { session_id = BgSession, tool_name = "AskUserQuestion", tool_input = new { questions = new[] { new { question = "Welche Variante?" } } } });
        Bg("Notification", new { session_id = BgSession, notification_type = "permission_prompt" });
        Assert.Equal(new AttentionInfo("question", "AskUserQuestion", "Welche Variante?", _clock.Now), Single().Attention);

        Bg("Notification", new { session_id = BgSession, notification_type = "idle_prompt" });
        Assert.Equal(("ready", (AttentionInfo?)null), (Single().State, Single().Attention));
    }

    [Fact]
    public void Wartende_Hintergrund_Sitzung_zaehlt_in_Attention_aber_sperrt_den_Schalter_nicht()
    {
        Start(Session);
        OwnPrompt();
        OwnStop();
        Assert.Equal("done", Assert.Single(_tracker.TakeNotices()).Kind);

        Bg("PermissionRequest", new { session_id = BgSession, tool_name = "Bash", tool_input = BashLs() });

        var attention = _tracker.Attention();
        Assert.Equal(1, attention.Waiting);
        var item = Assert.Single(attention.Items);
        Assert.Equal(("bg:e111df78", "Hintergrund-Sitzung e111df78", "permission", "Bash", "ls", _clock.Now),
                     (item.AgentId, item.Name, item.Kind, item.Tool, item.Summary, item.Since));
        var state = _tracker.SessionState();
        Assert.True(state.Ready);
        Assert.Null(state.NotReady);
        Assert.False(_tracker.MainWorking);
        Assert.Equal(1, _tracker.Snapshot().WaitingCount);
        Assert.Empty(_tracker.TakeNotices());

        // Mit einer jüngeren eigenen Freigabe: beide, nach Since; den Grund des Schalters bestimmt nur die eigene.
        _clock.Advance(1);
        _tracker.Apply(T.Hook("PermissionRequest", new { session_id = Session, transcript_path = _main, tool_name = "Bash", tool_input = BashLs() }));
        attention = _tracker.Attention();
        Assert.Equal(2, attention.Waiting);
        Assert.Equal(new string?[] { "bg:e111df78", null }, attention.Items.Select(i => i.AgentId).ToArray());
        Assert.Equal(2, _tracker.Snapshot().WaitingCount);
        Assert.Equal("permission", _tracker.SessionState().NotReady);
    }

    [Fact]
    public void Hintergrund_Ereignisse_erzeugen_keine_Hinweise_und_keine_Workfiles()
    {
        Start(Session);
        Bg("UserPromptSubmit", new { session_id = BgSession, prompt = "x" });
        Bg("Stop", new { session_id = BgSession });
        Bg("StopFailure", new { session_id = BgSession, error = "rate_limit" });
        Bg("SessionEnd", new { session_id = BgSession, reason = "other" });
        Assert.Empty(_tracker.TakeNotices());
        Assert.Equal(0, _tracker.SessionState().Turns);

        Fork();
        var input = new { file_path = @"C:\proj\a.cs", old_string = "alt", new_string = "neu" };
        var response = new { filePath = @"C:\proj\a.cs", structuredPatch = new[] { new { oldStart = 3, oldLines = 1, newStart = 3, newLines = 1, lines = new[] { "-alt", "+neu" } } } };
        Bg("PostToolUse", new { session_id = BgSession, tool_name = "Edit", tool_use_id = "toolu_bg", tool_input = input, tool_response = response });
        Assert.Empty(_tracker.Files(true).Files);
        Assert.Empty(_tracker.TakeAutoOpen());

        // Gegenprobe: dasselbe Edit aus der Hauptsitzung wird Workfile und Anfrage für editor.openOnEdit.
        _tracker.Apply(T.Hook("PostToolUse", new { session_id = Session, transcript_path = _main, tool_name = "Edit", tool_use_id = "toolu_main", tool_input = input, tool_response = response }));
        Assert.Single(_tracker.Files(true).Files);
        Assert.Single(_tracker.TakeAutoOpen());
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(10.0)]   // höchstens MoveWindow
    public void Verlagerung_mit_bg_wird_erkannt(double seconds)
    {
        Start(Session);
        OwnSessionEnd("prompt_input_exit");
        _tracker.ProcessExited();
        _clock.Advance(seconds);

        Fork();

        Assert.Equal(Job, Background.MovedTo);
        Assert.Contains("Sitzung in den Hintergrund verlagert: e111df78.", _log);
        Assert.Equal(Session, _tracker.SessionId);
        Assert.Equal(Job, Single().Key);

        // Der Merker ist verbraucht: ein zweites fork ändert MovedTo nicht.
        Fork("bg-2", "f0000002");
        Assert.Equal(Job, Background.MovedTo);
        Assert.Equal(2, Background.Sessions.Count);
    }

    [Fact]
    public void Verlagerung_nach_mehr_als_10_s_nicht()
    {
        Start(Session);
        OwnSessionEnd("prompt_input_exit");
        _tracker.ProcessExited();
        _clock.Advance(10.5);

        Fork();

        Assert.Null(Background.MovedTo);
        Assert.Equal(Job, Single().Key);
        Assert.DoesNotContain(_log, l => l.StartsWith("Sitzung in den Hintergrund verlagert", StringComparison.Ordinal));
    }

    [Fact]
    public void Verlagerung_ohne_prompt_input_exit_nicht()
    {
        Start(Session);
        OwnSessionEnd("other");
        _tracker.ProcessExited();
        _clock.Advance(3);

        Fork();

        Assert.Null(Background.MovedTo);
        Assert.Equal(Job, Single().Key);
    }

    [Theory]
    [InlineData("fork", null)]          // ohne Kurzkennung kein claude stop, kein Satz
    [InlineData("startup", Job)]        // ← bei leerer Eingabe: neue Sitzung, kein /bg
    [InlineData("resume", Job)]
    public void Verlagerung_nur_mit_fork_und_Kurzkennung(string source, string? jobId)
    {
        Start(Session);
        OwnSessionEnd("prompt_input_exit");
        _tracker.ProcessExited();
        _clock.Advance(3);

        Bg("SessionStart", new { session_id = BgSession, source }, jobId);

        Assert.Null(Background.MovedTo);
    }

    [Fact]
    public void Fremdes_prompt_input_exit_merkt_nichts()
    {
        Start(Session);
        Fork("bg-0", "a0000000");
        Bg("SessionEnd", new { session_id = "bg-0", reason = "prompt_input_exit" }, "a0000000");
        _clock.Advance(3);

        Fork();

        Assert.Null(Background.MovedTo);
    }

    [Fact]
    public void Neustart_loescht_die_Verlagerung()
    {
        Start(Session);
        OwnSessionEnd("prompt_input_exit");
        _tracker.ProcessExited();
        _clock.Advance(3);
        Fork();
        Assert.Equal(Job, Background.MovedTo);
        var version = _tracker.Version;

        _tracker.ClaudeStarted();

        Assert.Null(Background.MovedTo);
        Assert.Equal(Job, Single().Key);
        Assert.True(_tracker.Version > version);
        version = _tracker.Version;
        _tracker.ClaudeStarted();   // ohne Änderung keine neue Version
        Assert.Equal(version, _tracker.Version);
    }

    [Fact]
    public void Neustart_loescht_den_Merker_prompt_input_exit()
    {
        Start(Session);
        OwnSessionEnd("prompt_input_exit");
        _tracker.ProcessExited();
        _tracker.ClaudeStarted();   // „Neu starten“ vor dem fork
        _clock.Advance(3);

        Fork();

        Assert.Null(Background.MovedTo);
    }

    /// <summary>Hauptsitzung mit /bg verlagert: eigenes prompt_input_exit, ProcessExited, 3 s später fork von
    /// <see cref="Job"/>.</summary>
    private void MoveMainToBackground()
    {
        Start(Session);
        OwnSessionEnd("prompt_input_exit");
        _tracker.ProcessExited();
        _clock.Advance(3);
        Fork();
        Assert.Equal(Job, Background.MovedTo);
    }

    [Fact]
    public void Ende_der_verlagerten_Sitzung_loescht_MovedTo()
    {
        MoveMainToBackground();

        // Das Ende einer anderen Sitzung ändert nichts.
        Fork("bg-2", "f0000002");
        Bg("SessionEnd", new { session_id = "bg-2", reason = "other" }, "f0000002");
        Assert.Equal(Job, Background.MovedTo);

        var version = _tracker.Version;
        Bg("SessionEnd", new { session_id = BgSession, reason = "other" });   // etwa claude stop e111df78 in einem anderen Terminal
        Assert.Null(Background.MovedTo);
        Assert.Empty(Background.Sessions);
        Assert.True(_tracker.Version > version);
    }

    [Fact]
    public void Verdraengen_der_verlagerten_Sitzung_loescht_MovedTo()
    {
        MoveMainToBackground();   // e111df78 ist der älteste Eintrag

        for (var i = 0; i < AgentTracker.MaxBackgroundSessions - 1; i++)
        {
            _clock.Advance(1);
            Fork($"f{i}", $"f{i:00}");
        }
        Assert.Equal(Job, Background.MovedTo);   // 50 Einträge, noch keiner verdrängt

        _clock.Advance(1);
        Fork("f49", "f49");
        Assert.Null(Background.MovedTo);
        Assert.DoesNotContain(Background.Sessions, s => s.Key == Job);
    }

    [Fact]
    public void Verdraengen_trifft_Reserven_vor_sichtbaren_und_beendete_vor_Reserven()
    {
        Start(Session);
        static string R(int i) => $"r{i:00}";
        void Reserve(int i) { _clock.Advance(1); Bg("SessionStart", new { session_id = "s-" + R(i), source = "startup" }, R(i)); }
        void Prompt(string job) => Bg("UserPromptSubmit", new { session_id = "s-" + job, prompt = "x" }, job);

        _clock.Advance(1);
        Fork("s-v", "v0000000");                    // die älteste, sichtbar
        for (var i = 1; i <= 49; i++) Reserve(i);   // 50 Einträge

        // Ohne beendeten fällt die älteste unbenutzte Reserve weg, nicht die ältere sichtbare Sitzung.
        Reserve(50);
        Assert.Equal(["v0000000"], Background.Sessions.Select(s => s.Key));

        // Mit einem beendeten Eintrag fällt der weg, auch wenn er jünger ist als jede Reserve.
        _clock.Advance(1);
        Fork("s-w", "w0000000");                    // verdrängt r02
        Bg("SessionEnd", new { session_id = "s-w", reason = "other" }, "w0000000");
        Reserve(51);                                // verdrängt w0000000
        Prompt(R(3));
        Assert.Equal(1, Seen(R(3)));                // r03 war noch da (kein neuer Eintrag)
        Assert.Equal(["v0000000", R(3)], Background.Sessions.Select(s => s.Key));

        // r01 war weggefallen: ein neuer Eintrag.
        Prompt(R(1));
        Assert.Equal(2, Seen(R(1)));
    }

    [Fact]
    public void Meldung_agent_completed_aendert_die_Hauptsitzung_nicht()
    {
        Start(Session);
        OwnPrompt();
        Assert.True(_tracker.MainWorking);

        _tracker.Apply(T.Hook("Notification", new
        {
            session_id = Session, transcript_path = _main, notification_type = "agent_completed", message = "Agent fertig",
            permission_mode = "plan",
        }));

        Assert.True(_tracker.MainWorking);
        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.Empty(_tracker.TakeNotices());
        Assert.Equal("default", _tracker.SessionState().PermissionMode);

        OwnStop();
        Assert.Equal("done", Assert.Single(_tracker.TakeNotices()).Kind);
        Assert.False(_tracker.MainWorking);

        _tracker.Apply(T.Hook("Notification", new { session_id = Session, transcript_path = _main, notification_type = "agent_needs_input", message = "?" }));
        Assert.Equal(0, _tracker.Attention().Waiting);
        Assert.True(_tracker.SessionState().Ready);
    }

    [Fact]
    public void Kandidaten_fuer_das_Schliessen()
    {
        Start(Session);
        Fork();
        Bg("SessionStart", new { session_id = "res-1", source = "startup" }, jobId: "4e1fc278");   // Reserve
        Fork("bg-3", "2fb91d99");
        Bg("SessionEnd", new { session_id = "bg-3", reason = "other" }, "2fb91d99");                 // beendet

        Assert.Equal([new BackgroundCandidate(Job, Job, BgSession, 44396, "ready")], _tracker.BackgroundCandidates());

        _clock.Advance(1);
        Bg("UserPromptSubmit", new { session_id = "bg-4", prompt = "x" }, "c0000004", 50000);
        Assert.Equal([new BackgroundCandidate(Job, Job, BgSession, 44396, "ready"),
                      new BackgroundCandidate("c0000004", "c0000004", "bg-4", 50000, "running")],
                     _tracker.BackgroundCandidates());
    }

    [Fact]
    public void Ohne_Kurzkennung_nach_Sitzung()
    {
        Start(Session);
        Fork("bg-2", jobId: null);

        var s = Single();
        Assert.Equal(("s:bg-2", (string?)null), (s.Key, s.JobId));
        Assert.Equal(new BackgroundCandidate("s:bg-2", null, "bg-2", 44396, "ready"), Assert.Single(_tracker.BackgroundCandidates()));

        Bg("PermissionRequest", new { session_id = "bg-2", tool_name = "Bash", tool_input = BashLs() }, jobId: null);
        var item = Assert.Single(_tracker.Attention().Items);
        Assert.Equal(("bg:s:bg-2", "Hintergrund-Sitzung"), (item.AgentId, item.Name));

        // Ohne Kurzkennung und ohne session_id: verworfen.
        Bg("UserPromptSubmit", new { prompt = "x" }, jobId: null);
        Assert.Contains("Hintergrund-Ereignis ohne Kennung verworfen (UserPromptSubmit).", _log);
        Assert.Equal("s:bg-2", Single().Key);
    }

    [Fact]
    public void Kurzkennung_ueberlebt_neue_Sitzungskennung()
    {
        Start(Session);
        Fork();
        Bg("UserPromptSubmit", new { session_id = "bg-1-neu", prompt = "x" });

        Assert.Equal((Job, "running"), (Single().Key, Single().State));
        Assert.Equal("bg-1-neu", Assert.Single(_tracker.BackgroundCandidates()).SessionId);
        Assert.Equal(1, Seen(Job));
    }

    [Fact]
    public void Hoechstens_50_Eintraege()
    {
        Assert.Equal(50, AgentTracker.MaxBackgroundSessions);
        Start(Session);
        static string Id(int i) => $"job{i:00}";
        void Open(int i) { _clock.Advance(1); Fork($"s{i}", Id(i)); }
        void End(int i) => Bg("SessionEnd", new { session_id = $"s{i}", reason = "other" }, Id(i));

        Open(0);
        End(0);
        for (var i = 1; i <= 50; i++) Open(i);
        // 51 Sitzungen, die erste beendet → sie fällt weg, die übrigen 50 bleiben.
        Assert.Equal(Enumerable.Range(1, 50).Select(Id), Background.Sessions.Select(s => s.Key));

        // Mit einem beendeten Eintrag fällt der weg, nicht der älteste.
        End(10);
        Open(51);
        Assert.Equal(Enumerable.Range(1, 51).Where(i => i != 10).Select(Id), Background.Sessions.Select(s => s.Key));

        // Ohne beendeten fällt der älteste weg.
        Open(52);
        Assert.Equal(Enumerable.Range(2, 51).Where(i => i != 10).Select(Id), Background.Sessions.Select(s => s.Key));

        // job00 war weggefallen: Ein neues SessionStart legt den Eintrag neu an.
        Open(0);
        Assert.Equal(2, Seen(Id(0)));
    }

    [Fact]
    public void Version_steigt_mit_jedem_Hintergrund_Ereignis()
    {
        Start(Session);
        var version = _tracker.Version;

        Fork();
        Assert.Equal(version + 1, _tracker.Version);
        Bg("UserPromptSubmit", new { session_id = BgSession, prompt = "x" });
        Assert.Equal(version + 2, _tracker.Version);
        Bg("Notification", new { session_id = BgSession, notification_type = "auth_success" });   // ändert nichts Sichtbares
        Assert.Equal(version + 3, _tracker.Version);
    }
}
