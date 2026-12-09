// TeamsInTrackerTests.cs
// Stand: 2026-11-26
using System.Text.Json;
using ClaudeCockpit.Core.Teams;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Tests;

public sealed class TeamsInTrackerTests : TrackerTestBase
{
    private const string S1 = "11111111-aaaa-4bbb-8ccc-000000000001";
    private const string S2 = "22222222-aaaa-4bbb-8ccc-000000000002";
    private const string S3 = "33333333-aaaa-4bbb-8ccc-000000000003";
    private const string Team1 = "session-11111111";
    private const int Pid = 4711;
    private const long AlphaJoined = 1793094445838;
    private const long BetaJoined = 1793094448438;
    private const long GammaJoined = 1793094460000;

    private static readonly (string, string?, long) Alpha = ("alpha", "blue", AlphaJoined);
    private static readonly (string, string?, long) Beta = ("beta", "green", BetaJoined);
    private static readonly (string, string?, long) Gamma = ("gamma", "yellow", GammaJoined);

    private string TeamDir => _tmp.Combine("teams", Team1);
    private string ConfigPath => Path.Combine(TeamDir, "config.json");
    /// <summary><c>&lt;tmp&gt;\tasks\session-11111111</c>.</summary>
    private string Tasks1 => _tmp.Combine("tasks", Team1);

    private IReadOnlyList<TeamDto> Teams => _tracker.GetTeams().Teams;
    private TaskListDto? SessionTasks => _tracker.GetTeams().SessionTasks;

    /// <summary>Aufgabendatei <c>‹n›.json</c> in <see cref="Tasks1"/> (legt sie an oder ersetzt sie).</summary>
    private void PutTask(string id, string subject, string status, string? owner = null, string[]? blockedBy = null) =>
        _files.Put(Path.Combine(Tasks1, id + ".json"), T.TaskJson(id, subject, status, owner, blockedBy: blockedBy));

    /// <summary>Wie oft der Tracker den Pfad gelesen hat (<see cref="FakeTeamFiles.ReadPaths"/>).</summary>
    private int ReadsOf(string path) =>
        _files.ReadPaths.Count(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Ids(TaskListDto? list) => list?.Items.Select(i => i.Id) ?? [];

    /// <summary>Nächste Lesung: über 1 s später (Takt der Teamdateien), dann <c>Poll</c>.</summary>
    private void Read()
    {
        _clock.Advance(1.1);
        _tracker.Poll();
    }

    private void PutConfig(params (string Name, string? Color, long JoinedMs)[] members) =>
        _files.Put(ConfigPath, T.TeamConfigFor(Team1, S1, Pid, members));

    private void SessionEnd(string session, string reason) =>
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = session, transcript_path = MainTranscript(session), reason }));

    private static string Joined(long ms) => IsoTime.Format(DateTimeOffset.FromUnixTimeMilliseconds(ms));

    private TeamDto TeamWithAlpha()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        Teammate("aalpha-1", "alpha", "blue", S1);
        PutConfig(Alpha);
        Read();
        return Assert.Single(Teams);
    }

    // ------------------------------------------------------------------ Team erkennen

    [Fact]
    public void Team_erst_ab_einem_Mitglied_außer_dem_Lead()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutConfig();
        Read();
        Assert.Empty(Teams);

        Teammate("aalpha-1", "alpha", "blue", S1);
        PutConfig(Alpha);
        var agentVersion = Summary("aalpha-1").Version;
        _clock.Advance(1.1);
        Assert.True(_tracker.Poll());                                    // TeamKey gesetzt → Agenten neu
        var team = Assert.Single(Teams);
        Assert.Equal(("session-11111111#1", Team1, false, true), (team.Key, team.Name, team.Ended, team.CurrentSession));
        var member = Assert.Single(team.Members);
        Assert.Equal(("aalpha-1", "alpha", "blue", Joined(AlphaJoined)), (member.AgentId, member.Name, member.Color, member.Joined));
        Assert.Null(team.Tasks);                                         // ohne Aufgabendateien kein Block
        Assert.Null(_tracker.GetTeams().SessionTasks);
        Assert.Equal(team.Key, Summary("aalpha-1").TeamKey);
        Assert.True(Summary("aalpha-1").Version > agentVersion);
        Assert.Single(_log, l => l == "Team erkannt: session-11111111#1");
    }

    [Fact]
    public void Mitglied_ohne_Agenten_trägt_die_Kennung_der_Config_bis_der_Agent_kommt()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        Teammate("afremd-1", "alpha", "red", "fremde-sitzung");         // fremder Teammate gleichen Namens: nie zugeordnet
        _files.Put(ConfigPath, T.TeamConfigFor(Team1, S1, Pid, ("alpha", null, AlphaJoined)));   // ohne color
        Read();
        var member = Assert.Single(Assert.Single(Teams).Members);
        Assert.Equal(("alpha@session-11111111", null), (member.AgentId, member.Color));
        Assert.Null(Summary("afremd-1").TeamKey);

        Teammate("aalpha-1", "alpha", "blue", S1);                       // der Hook kommt nach der Config
        Read();
        member = Assert.Single(Assert.Single(Teams).Members);
        Assert.Equal(("aalpha-1", "blue"), (member.AgentId, member.Color));   // Farbe ersatzweise vom Agenten
        Assert.Equal("session-11111111#1", Summary("aalpha-1").TeamKey);
        Assert.Null(Summary("afremd-1").TeamKey);
    }

    [Fact]
    public void Mitglied_ohne_Eintritt_und_mit_langem_Namen()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        var longName = new string('x', 150);
        _files.Put(ConfigPath, $$"""
            {"name":"","leadSessionId":"{{S1}}","leadProcess":{"pid":{{Pid}}},
             "members":[{"name":"team-lead","agentType":"team-lead"},{"name":"{{longName}}"}]}
            """);
        _clock.Advance(1.1);
        var seen = _clock.Now;
        _tracker.Poll();
        var team = Assert.Single(Teams);
        Assert.Equal(Team1, team.Name);                                  // name leer → Ordnername
        var member = Assert.Single(team.Members);
        Assert.Equal(100, member.Name.Length);
        Assert.EndsWith("…", member.Name, StringComparison.Ordinal);
        Assert.Equal(IsoTime.Format(seen), member.Joined);               // ohne joinedAt: erste Sicht
        _clock.Advance(5);
        Read();
        Assert.Equal(IsoTime.Format(seen), Assert.Single(Assert.Single(Teams).Members).Joined);
    }

    // ------------------------------------------------------------------ fremd und eigen

    [Fact]
    public void Fremde_Config_erscheint_nie()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        Teammate("aalpha-1", "alpha", "blue", S1);
        _files.Put(ConfigPath, T.TeamConfigFor(Team1, S1, 9999, Alpha));                 // eigener Ordner, fremde PID
        var foreignDir = _tmp.Combine("teams", "session-99999999");
        _files.Put(Path.Combine(foreignDir, "config.json"), T.TeamConfigFor("session-99999999", S1, Pid, Alpha));
        Read();
        Read();
        _tracker.Apply(T.Hook("TaskCreated", new { session_id = S1, task_id = "1" }));   // sofort lesen
        _tracker.Poll();
        Assert.Empty(Teams);
        Assert.Null(Summary("aalpha-1").TeamKey);
        Assert.Single(_log, l => l == "Team einer anderen Sitzung ignoriert: session-11111111");
        Assert.DoesNotContain(_files.ReadPaths, p => p.Contains("session-99999999", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(_files.ReadPaths, p => p.Contains("inboxes", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(_files.ReadPaths, p => string.Equals(p, ConfigPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Ohne_Prozessnummer_gilt_die_Kette_der_Sitzungen()
    {
        Start(S1);                                                       // kein SetLeadProcess
        Teammate("aalpha-1", "alpha", "blue", S1);
        _files.Put(ConfigPath, T.TeamConfigFor(Team1, "fremd-aaaa", Pid, Alpha));
        Read();
        Assert.Empty(Teams);
        Assert.Single(_log, l => l == "Team einer anderen Sitzung ignoriert: session-11111111");

        _files.Put(ConfigPath, T.TeamConfigFor(Team1, S1, 9999, Alpha));   // PID unbekannt → die Kette entscheidet
        Read();
        Assert.Equal("session-11111111#1", Assert.Single(Teams).Key);
    }

    [Fact]
    public void Halbe_oder_fehlende_Config_hält_den_letzten_Stand()
    {
        var team = TeamWithAlpha();
        var version = _tracker.TeamVersion;

        _files.Put(ConfigPath, "{\"name\":\"session-11111111\",\"members\":[{");   // halb geschrieben
        Read();
        Assert.Equal(team, Assert.Single(Teams), TeamComparer.Instance);
        Assert.Equal(version, _tracker.TeamVersion);

        _files.Remove(ConfigPath);
        Read();
        _files.Put(ConfigPath, null);                                    // gesperrt
        Read();
        Assert.Equal(team, Assert.Single(Teams), TeamComparer.Instance);
        Assert.Equal(version, _tracker.TeamVersion);
        Assert.Equal("running", Summary("aalpha-1").State);
    }

    // ------------------------------------------------------------------ Mitglieder und Generationen

    [Fact]
    public void Teammate_fehlt_in_members_ist_beendet()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        Teammate("aalpha-1", "alpha", "blue", S1);
        Teammate("abeta-2", "beta", "green", S1);
        PutConfig(Alpha, Beta);
        Read();

        PutConfig(Beta);
        _clock.Advance(1.1);
        Assert.True(_tracker.Poll());
        Assert.Equal(("ended", "running"), (Summary("aalpha-1").State, Summary("abeta-2").State));
        Assert.False(Assert.Single(Teams).Ended);

        PutConfig();
        Read();
        var team = Assert.Single(Teams);
        Assert.True(team.Ended);
        Assert.True(team.CurrentSession);                                // beendet in der aktuellen Sitzung
        Assert.Equal("ended", Summary("abeta-2").State);
        Assert.Equal(["alpha", "beta"], team.Members.Select(m => m.Name));
        Assert.Equal(["aalpha-1", "abeta-2"], team.Members.Select(m => m.AgentId));
        Assert.Equal(team.Key, Summary("aalpha-1").TeamKey);             // TeamKey bleibt
        Assert.Single(_log, l => l == "Team beendet: session-11111111#1");
    }

    [Fact]
    public void Gegenprobe_nur_beim_Übergang()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        Teammate("aalpha-1", "alpha", "blue", S1);
        Teammate("abeta-2", "beta", "green", S1);
        PutConfig(Beta, Alpha);                                          // Reihenfolge der Datei zählt nicht
        Read();
        Assert.Equal(["alpha", "beta"], Assert.Single(Teams).Members.Select(m => m.Name));   // nach joinedAt

        PutConfig(Beta);
        Read();
        Assert.Equal("ended", Summary("aalpha-1").State);
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = S1, transcript_path = MainTranscript(S1), agent_id = "aalpha-1", agent_type = "alpha" }));
        Read();
        Read();
        Assert.Equal("running", Summary("aalpha-1").State);              // fehlt weiter, bleibt aber laufend
        PutConfig(Alpha, Beta);
        Read();
        Assert.Equal("running", Summary("aalpha-1").State);
        Assert.Equal(2, Assert.Single(Teams).Members.Count);             // wieder da: kein neues Mitglied
    }

    [Fact]
    public void Zweites_Team_bekommt_eigenen_Schlüssel()
    {
        TeamWithAlpha();
        PutConfig();
        Read();                                                          // #1 endet
        Teammate("agamma-3", "gamma", "yellow", S1);
        PutConfig(Gamma);
        Read();
        Assert.Equal(["session-11111111#1", "session-11111111#2"], Teams.Select(t => t.Key));
        Assert.Equal([true, false], Teams.Select(t => t.Ended));
        Assert.Equal("agamma-3", Assert.Single(Teams[1].Members).AgentId);
        Assert.Equal("session-11111111#2", Summary("agamma-3").TeamKey);
        Assert.Equal("session-11111111#1", Summary("aalpha-1").TeamKey);   // bleibt im alten Rahmen

        var version = _tracker.TeamVersion;
        SessionEnd(S1, "clear");
        Start(S2, "clear");
        Read();
        Assert.True(_tracker.TeamVersion > version);                     // CurrentSession kippt: team ändert sich
        Assert.Equal([false, true], Teams.Select(t => t.CurrentSession));
        Assert.Equal([true, false], Teams.Select(t => t.Ended));
    }

    [Fact]
    public void Agent_eines_früheren_Teams_wandert_nicht()   // nur eine neue Generation setzt TeamKey neu
    {
        TeamWithAlpha();
        PutConfig();
        Read();                                                          // #1 endet, alpha beendet (Gegenprobe)
        Assert.Equal("ended", Summary("aalpha-1").State);

        PutConfig(("alpha", "blue", GammaJoined));                       // neuer Teammate gleichen Namens, Config vor dem Hook
        Read();
        Assert.Equal("alpha@session-11111111", Assert.Single(Teams[1].Members).AgentId);
        Assert.Equal("session-11111111#1", Summary("aalpha-1").TeamKey);

        Teammate("aalpha-9", "alpha", "blue", S1);
        Read();
        Assert.Equal("aalpha-9", Assert.Single(Teams[1].Members).AgentId);
        Assert.Equal(("session-11111111#1", "session-11111111#2"), (Summary("aalpha-1").TeamKey, Summary("aalpha-9").TeamKey));
    }

    [Fact]
    public void Höchstens_20_Generationen()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        for (var i = 1; i <= 21; i++)
        {
            PutConfig(($"m{i}", "blue", AlphaJoined + i));
            Read();
            PutConfig();
            Read();
        }
        Assert.Equal(20, Teams.Count);
        Assert.Equal(("session-11111111#2", "session-11111111#21"), (Teams[0].Key, Teams[^1].Key));
    }

    // ------------------------------------------------------------------ /clear und Ende

    [Theory]
    [InlineData(true)]
    [InlineData(false)]                                                  // ohne PID: Kette SessionEnd clear → SessionStart clear
    public void Clear_mitten_im_Team(bool withPid)
    {
        if (withPid) _tracker.SetLeadProcess(Pid);
        Start(S1);
        Teammate("aalpha-1", "alpha", "blue", S1);
        PutConfig(Alpha);
        PutTask("1", "Erste", "completed", owner: "alpha");
        PutTask("2", "Zweite", "pending");
        Read();
        var key = Assert.Single(Teams).Key;
        Assert.Equal(["1", "2"], Ids(Teams[0].Tasks));
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Bitte X", summary: "Zusatz", toolUseId: "toolu_c1", session: S1));
        var taskVersion = _tracker.TeamVersion;

        SessionEnd(S1, "clear");
        Start(S2, "clear");                                              // Config bleibt
        Read();                                                          // .session-list fehlt noch
        var team = Assert.Single(Teams);
        Assert.Equal((key, false, true), (team.Key, team.Ended, team.CurrentSession));
        Assert.Equal(["1", "2"], Ids(team.Tasks));                       // Rückfall: Ordner des laufenden Teams
        Assert.Equal(taskVersion, _tracker.TeamVersion);                 // nichts flackert
        Assert.Null(SessionTasks);
        Assert.Equal("running", Summary("aalpha-1").State);
        Assert.Equal(key, Summary("aalpha-1").TeamKey);
        Assert.False(Assert.Single(_tracker.GetMessages().Items, i => i.Kind == "follow-up").CurrentSession);
        Assert.Contains(_files.ReadPaths, p => p.Contains("session-22222222", StringComparison.OrdinalIgnoreCase));

        _files.Put(_tmp.Combine("tasks", "session-22222222", ".session-list"), Team1);   // zeigt auf die Liste des Teams
        PutTask("3", "Dritte", "in_progress", owner: "alpha");
        Read();
        team = Assert.Single(Teams);
        Assert.Equal(["1", "2", "3"], Ids(team.Tasks));
        Assert.Equal("blue", team.Tasks!.Items[2].OwnerColor);
        Assert.True(ReadsOf(_tmp.Combine("tasks", "session-22222222", ".session-list")) > 0);
        Assert.DoesNotContain(_files.ReadPaths, p => p.StartsWith(_tmp.Combine("tasks", "session-22222222") + "\\", StringComparison.OrdinalIgnoreCase)
                                                    && p.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Gehaltene_Liste_übersteht_clear()   // „alle ‹n› erledigt“ geht nach /clear nicht verloren
    {
        TeamWithAlpha();
        PutTask("1", "Erste", "completed", owner: "alpha");
        PutTask("2", "Zweite", "completed", owner: "alpha");
        Read();
        _files.Remove(Path.Combine(Tasks1, "1.json"));                   // Claude löscht die Liste 5 s nach der letzten Erledigung
        Read();
        _files.Remove(Path.Combine(Tasks1, "2.json"));
        Read();
        var held = Assert.Single(Teams).Tasks;
        Assert.Equal((true, 2, 2), (held!.AllDone, held.Total, held.Items.Count));

        SessionEnd(S1, "clear");
        Start(S2, "clear");
        Read();                                                          // vor der .session-list
        Assert.Equal((true, 2), (Teams[0].Tasks!.AllDone, Teams[0].Tasks!.Total));
        _files.Put(_tmp.Combine("tasks", "session-22222222", ".session-list"), Team1);
        Read();
        Assert.Equal((true, 2), (Teams[0].Tasks!.AllDone, Teams[0].Tasks!.Total));

        PutTask("3", "Neu", "pending");                                  // neue Aufgaben beenden das Halten
        Read();
        Assert.False(Teams[0].Tasks!.AllDone);
        Assert.Equal(["3"], Ids(Teams[0].Tasks));
    }

    [Fact]
    public void Liste_aus_session_list_nach_clear_ohne_Team()   // die neue Sitzung zeigt auf ihre Liste
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending");
        Read();
        Assert.Equal(["1"], Ids(SessionTasks));

        var version = _tracker.TeamVersion;
        SessionEnd(S1, "clear");
        Start(S2, "clear");
        Read();                                                          // ohne Zeiger und ohne Team: die bisherige Liste bleibt
        Assert.Equal(["1"], Ids(SessionTasks));
        _files.Put(_tmp.Combine("tasks", "session-22222222", ".session-list"), ((char)0xFEFF).ToString() + Team1 + "\r\n");
        Read();
        Assert.Equal(["1"], Ids(SessionTasks));
        Assert.Equal(version, _tracker.TeamVersion);                     // nichts flackert
        _files.Put(_tmp.Combine("tasks", "session-22222222", ".session-list"), null);   // gesperrt: Zeiger bleibt
        Read();
        Assert.Equal(["1"], Ids(SessionTasks));
        _files.Put(_tmp.Combine("tasks", "session-22222222", ".session-list"), "..");   // kein sicherer Name: kein Zeiger
        Read();
        Assert.Null(SessionTasks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]                                                  // ohne SessionStart (ohne curl.exe): Wechsel nach SessionEnd clear
    public void Gehaltene_Liste_ohne_Team_übersteht_clear(bool withSessionStart)
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "completed");
        PutTask("2", "Zweite", "completed");
        Read();
        _files.Remove(Path.Combine(Tasks1, "1.json"));                   // Claude löscht die Liste 5 s nach der letzten Erledigung
        _files.Remove(Path.Combine(Tasks1, "2.json"));
        Read();
        Assert.Equal((true, 2), (SessionTasks!.AllDone, SessionTasks!.Total));
        var version = _tracker.TeamVersion;

        SessionEnd(S1, "clear");
        if (withSessionStart) Start(S2, "clear");
        else _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = S2, transcript_path = MainTranscript(S2), prompt = "weiter" }));
        Read();                                                          // vor dem Zeiger
        Assert.Equal((true, 2), (SessionTasks!.AllDone, SessionTasks!.Total));
        _files.Put(_tmp.Combine("tasks", "session-22222222", ".session-list"), Team1);
        Read();
        Read();                                                          // über 2 s: der Zeiger nannte eine Liste
        Assert.Equal((true, 2), (SessionTasks!.AllDone, SessionTasks!.Total));   // „alle 2 erledigt“ bleibt
        Assert.Equal(version, _tracker.TeamVersion);
    }

    [Fact]
    public void Ohne_Zeiger_wechselt_die_Liste_nach_2_s()   // dann ein echter Wechsel
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending");
        Read();
        var version = _tracker.TeamVersion;

        SessionEnd(S1, "clear");
        Start(S2, "clear");
        _files.Put(_tmp.Combine("tasks", "session-22222222", ".session-list"), "");   // lesbar, nennt keine Liste (halb geschrieben?)
        _clock.Advance(1.9);
        _tracker.Poll();                                                 // nach dem SessionStart sofort gelesen
        Assert.Equal(["1"], Ids(SessionTasks));
        _clock.Advance(0.1);
        _tracker.Apply(T.Hook("TaskCreated", new { session_id = S2, transcript_path = MainTranscript(S2), task_id = "1" }));
        _tracker.Poll();                                                 // 2 s nach dem Wechsel: Liste der neuen Sitzung
        Assert.Null(SessionTasks);
        Assert.Equal(version + 1, _tracker.TeamVersion);                 // genau ein Wechsel
    }

    [Fact]
    public void Ein_Zeiger_mit_Liste_beendet_den_Rückfall()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending");
        Read();

        SessionEnd(S1, "clear");
        Start(S2, "clear");
        var pointer = _tmp.Combine("tasks", "session-22222222", ".session-list");
        _files.Put(pointer, Team1);
        _clock.Advance(0.5);
        _tracker.Poll();
        Assert.Equal(["1"], Ids(SessionTasks));                          // Liste aus dem Zeiger
        _files.Put(pointer, "..");                                       // danach ungültig: kein Rückfall mehr auf die alte Liste
        _clock.Advance(0.5);
        _tracker.Apply(T.Hook("TaskCreated", new { session_id = S2, transcript_path = MainTranscript(S2), task_id = "1" }));
        _tracker.Poll();
        Assert.Null(SessionTasks);
    }

    [Theory]
    [InlineData("startup")]
    [InlineData("ohne-SessionStart")]                                    // neuer Prozess ohne curl.exe nach SessionEnd clear
    [InlineData("resume")]
    public void Nur_der_Wechsel_über_clear_hält_die_Liste(string how)
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending");
        Read();
        Assert.Equal(["1"], Ids(SessionTasks));

        if (how == "resume")
        {
            SessionEnd(S1, "resume");
            Start(S2, "resume");
        }
        else
        {
            SessionEnd(S1, "clear");                                     // /clear, Claude endet vor dem Wechsel
            _tracker.ProcessExited();
            _tracker.SetLeadProcess(4812);
            if (how == "startup") Start(S3);
            else _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = S3, transcript_path = MainTranscript(S3), prompt = "neu" }));
        }
        Read();
        Assert.Null(SessionTasks);
    }

    [Fact]
    public void Prozessende_beendet_den_Rückfall()   // Ende von Sitzung oder Prozess beendet auch ihn
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending");
        Read();

        SessionEnd(S1, "clear");
        Start(S2, "clear");
        _tracker.ProcessExited();
        _clock.Advance(0.5);
        Start(S2, "resume");                                             // dieselbe Sitzung binnen 2 s: kein Wechsel
        _tracker.Poll();
        Assert.Null(SessionTasks);
    }

    [Theory]
    [InlineData("session-end")]
    [InlineData("process-exited")]
    public void Sitzungsende_beendet_das_Team(string how)
    {
        TeamWithAlpha();
        var version = _tracker.TeamVersion;
        if (how == "session-end") SessionEnd(S1, "prompt_input_exit");
        else _tracker.ProcessExited();

        var team = Assert.Single(Teams);
        Assert.Equal((true, true), (team.Ended, team.CurrentSession));
        Assert.True(_tracker.TeamVersion > version);
        Assert.Equal(_tracker.TeamVersion, _tracker.GetTeams().Version);
        Assert.Equal("ended", Summary("aalpha-1").State);
        Assert.Single(_log, l => l == "Team beendet: session-11111111#1");

        Read();                                                          // Config steht noch
        Read();
        Assert.Single(Teams);
        Assert.Single(_log, l => l.StartsWith("Team erkannt:", StringComparison.Ordinal));
    }

    [Fact]
    public void Neuer_Prozess_beendet_das_Team_und_die_alte_Config_ist_fremd()
    {
        TeamWithAlpha();
        _tracker.SetLeadProcess(4812);                                   // neuer claude.exe
        var configReads = ReadsOf(ConfigPath);
        _tracker.Poll();                                                 // ohne Vorlauf: SetLeadProcess macht die Lesung sofort fällig
        Assert.Equal(configReads + 1, ReadsOf(ConfigPath));
        Read();                                                         // alte Config (4711) jetzt fremd: nichts ändert sich
        Assert.False(Assert.Single(Teams).Ended);
        Assert.Single(_log, l => l == "Team einer anderen Sitzung ignoriert: session-11111111");

        Start(S3);                                                       // startup
        var old = Assert.Single(Teams);
        Assert.Equal((true, false), (old.Ended, old.CurrentSession));    // gehört zur früheren Sitzung
        Teammate("adelta-4", "delta", "blue", S3);
        _files.Put(_tmp.Combine("teams", "session-33333333", "config.json"),
                   T.TeamConfigFor("session-33333333", S3, 4812, ("delta", "blue", GammaJoined)));
        Read();
        Assert.Equal(["session-11111111#1", "session-33333333#1"], Teams.Select(t => t.Key));
        Assert.Equal("session-33333333#1", Summary("adelta-4").TeamKey);
    }

    // ------------------------------------------------------------------ Wurzel, Versionen

    [Fact]
    public void Ohne_Wurzel_keine_Teamdateien()
    {
        _tracker.SetLeadProcess(Pid);
        _tracker.Apply(T.Hook("SessionStart", new { session_id = S1, source = "startup", transcript_path = _tmp.Combine("x", "s.jsonl") }));
        _tracker.Apply(T.Hook("TaskCreated", new { session_id = S1, task_id = "1" }));
        Read();
        Read();
        Assert.Empty(_files.ReadPaths);
        Assert.Equal(0, _files.Lists);
        Assert.Empty(Teams);
    }

    [Fact]
    public void TeamVersion_steigt_nur_bei_Änderung()   // Abnahme 1/2 (Teil Config)
    {
        TeamWithAlpha();
        var version = _tracker.TeamVersion;
        Assert.Equal(version, _tracker.GetTeams().Version);
        Read();
        PutConfig(Alpha);                                                // derselbe Inhalt, neu geschrieben
        Read();
        Assert.Equal(version, _tracker.TeamVersion);

        Teammate("abeta-2", "beta", "green", S1);
        Assert.Equal(version, _tracker.TeamVersion);                     // der Hook allein ändert das Team nicht
        PutConfig(Alpha, Beta);
        Read();                                                          // binnen eines Read (≤ 2 s)
        Assert.Equal(version + 1, _tracker.TeamVersion);
        Assert.Equal(version + 1, _tracker.GetTeams().Version);
        Assert.Equal(2, Assert.Single(Teams).Members.Count);

        PutTask("1", "Erste", "pending");                                // Abnahme 1/2 (Teil Aufgaben)
        Read();
        Assert.Equal(version + 2, _tracker.TeamVersion);
        PutTask("1", "Erste", "pending");                                // neu geschrieben, gleicher Inhalt
        Read();
        Read();
        Assert.Equal(version + 2, _tracker.TeamVersion);
        PutTask("1", "Erste", "in_progress", owner: "beta");
        Read();                                                          // binnen eines Read (≤ 2 s)
        Assert.Equal(version + 3, _tracker.TeamVersion);
        var task = Assert.Single(Assert.Single(Teams).Tasks!.Items);
        Assert.Equal(("in_progress", "beta", "green"), (task.Status, task.Owner, task.OwnerColor));
    }

    // ------------------------------------------------------------------ Aufgaben

    [Fact]
    public void Aufgaben_ohne_Team()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending");
        PutTask("2", "Zweite", "in_progress", owner: "alpha");
        PutTask("3", "Dritte", "pending", blockedBy: ["2"]);
        _files.Put(Path.Combine(Tasks1, ".lock"), "");
        _files.Put(Path.Combine(Tasks1, ".highwatermark"), "3");
        _files.Put(Path.Combine(Tasks1, ".session-list"), "");
        _files.Put(Path.Combine(Tasks1, "4.json.tmp.1a2b"), T.TaskJson("4", "Zwischendatei", "pending"));
        Read();
        var list = SessionTasks;
        Assert.NotNull(list);
        Assert.Equal(["1", "2", "3"], Ids(list));
        Assert.Equal((false, 3), (list.AllDone, list.Total));
        Assert.Equal(["2"], list.Items[2].BlockedBy);
        Assert.Equal(("in_progress", "alpha", null), (list.Items[1].Status, list.Items[1].Owner, list.Items[1].OwnerColor));
        Assert.Empty(Teams);
        Assert.DoesNotContain(_files.ReadPaths, p => p.EndsWith(".tmp.1a2b", StringComparison.OrdinalIgnoreCase)
                                                    || p.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
                                                    || p.EndsWith(".highwatermark", StringComparison.OrdinalIgnoreCase));

        PutTask("2", "Zweite", "completed", owner: "alpha");
        Read();
        Assert.Empty(SessionTasks!.Items[2].BlockedBy);                  // Blocker erledigt

        _files.Put(Path.Combine(Tasks1, "2.json"), "{\"id\":\"2\",\"subject\":\"Zwei");   // halb geschrieben
        Read();
        Assert.Equal(("completed", 3), (SessionTasks!.Items[1].Status, SessionTasks!.Items.Count));   // letzte gute Fassung
        _files.Put(Path.Combine(Tasks1, "2.json"), null);                // gesperrt
        Read();
        Assert.Equal("completed", SessionTasks!.Items[1].Status);

        PutTask("1", "Erste", "completed");
        PutTask("2", "Zweite", "completed", owner: "alpha");
        PutTask("3", "Dritte", "completed", blockedBy: ["2"]);
        Read();
        Assert.Equal((false, 3), (SessionTasks!.AllDone, SessionTasks!.Items.Count(i => i.Status == "completed")));
        foreach (var id in new[] { "1", "2", "3" }) _files.Remove(Path.Combine(Tasks1, id + ".json"));
        Read();
        Assert.Equal((true, 3, 3), (SessionTasks!.AllDone, SessionTasks!.Total, SessionTasks!.Items.Count));   // „alle 3 erledigt“

        _tracker.Apply(T.Hook("TaskCreated", new { session_id = S1, transcript_path = MainTranscript(S1), task_id = "5", task_subject = "Fünfte", task_description = "…" }));
        PutTask("5", "Fünfte", "pending");
        _tracker.Poll();                                                 // sofort nach dem Hook
        Assert.False(SessionTasks!.AllDone);
        Assert.Equal(["5"], Ids(SessionTasks));
    }

    [Fact]
    public void Fehler_beim_Auflisten_hält_den_letzten_Stand()   // null ist kein Löschen
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending");
        Read();
        var version = _tracker.TeamVersion;
        _files.FailList.Add(Tasks1);
        _tracker.Apply(T.Hook("TaskCompleted", new { session_id = S1, task_id = "1", task_subject = "Erste" }));
        _tracker.Poll();
        Read();
        Assert.Equal(["1"], Ids(SessionTasks));
        Assert.Equal(version, _tracker.TeamVersion);

        _files.FailList.Clear();
        _files.Remove(Path.Combine(Tasks1, "1.json"));                   // Ordner leer: Liste gelöscht, nicht erledigt → kein Block
        Read();
        Assert.Null(SessionTasks);
    }

    [Fact]
    public void Fehler_beim_Auflisten_verbraucht_das_volle_Neulesen_nicht()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending", owner: "alpha");
        Read();
        Assert.Equal("alpha", SessionTasks!.Items[0].Owner);

        _files.FailList.Add(Tasks1);
        _tracker.Apply(T.Hook("TaskCompleted", new { session_id = S1, transcript_path = MainTranscript(S1), task_id = "1" }));
        _tracker.Poll();                                                 // Auflisten scheitert: das volle Neulesen bleibt fällig
        _files.FailList.Clear();
        _files.Replace(Path.Combine(Tasks1, "1.json"),                   // gleiche Länge, gleiche Zeit (Besitzerwechsel)
                       T.TaskJson("1", "Erste", "pending", "gamma"));
        Read();
        Assert.Equal("gamma", SessionTasks!.Items[0].Owner);
    }

    [Fact]
    public void Aufgabe_des_Leads_trägt_dessen_Farbe()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        Teammate("aalpha-1", "alpha", "blue", S1);
        var config = System.Text.Json.Nodes.JsonNode.Parse(T.TeamConfigFor(Team1, S1, Pid, Alpha))!;
        config["members"]![0]!["color"] = "red";
        _files.Put(ConfigPath, config.ToJsonString());
        PutTask("1", "Erste", "in_progress", owner: "team-lead");
        PutTask("2", "Zweite", "pending", owner: "alpha");
        Read();
        var tasks = Assert.Single(Teams).Tasks!;
        Assert.Equal(("red", "blue"), (tasks.Items[0].OwnerColor, tasks.Items[1].OwnerColor));
    }

    [Fact]
    public void Liste_steht_im_Rahmen_sobald_ein_Teammate_da_ist()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutConfig();
        PutTask("1", "Erste", "completed", owner: "alpha");
        PutTask("2", "Zweite", "in_progress", owner: "alpha");
        PutTask("3", "Dritte", "pending");
        Read();
        Assert.Equal(["1", "2", "3"], Ids(SessionTasks));
        Assert.Null(SessionTasks!.Items[1].OwnerColor);                  // alpha ist noch unbekannt

        Teammate("aalpha-1", "alpha", "blue", S1);
        PutConfig(Alpha);
        Read();
        Assert.Null(SessionTasks);
        var tasks = Assert.Single(Teams).Tasks;
        Assert.Equal(["1", "2", "3"], Ids(tasks));
        Assert.Equal(("alpha", "blue"), (tasks!.Items[1].Owner, tasks.Items[1].OwnerColor));
        Assert.Null(tasks.Items[2].OwnerColor);                          // ohne Besitzer

        PutConfig();                                                     // Team endet: Liste wieder ohne Rahmen
        Read();
        var team = Assert.Single(Teams);
        Assert.True(team.Ended);
        Assert.Null(team.Tasks);                                         // beendete Teams ohne Aufgaben
        Assert.Equal(["1", "2", "3"], Ids(SessionTasks));
    }

    [Theory]
    [InlineData("members")]
    [InlineData("session-end")]
    public void Ende_des_Teams_vergisst_die_gehaltene_Liste(string how)   // „bis neue Aufgaben entstehen oder das Team endet“
    {
        TeamWithAlpha();
        PutTask("1", "Erste", "completed", owner: "alpha");
        Read();
        _files.Remove(Path.Combine(Tasks1, "1.json"));
        Read();
        Assert.True(Teams[0].Tasks!.AllDone);

        if (how == "members")
        {
            PutConfig();
            Read();
            Assert.True(Teams[0].Ended);
            Assert.Null(Teams[0].Tasks);
            Assert.Null(SessionTasks);                                   // nicht als „alle 1 erledigt“ ohne Team
            return;
        }
        SessionEnd(S1, "prompt_input_exit");
        Assert.Null(Teams[0].Tasks);
        Assert.Null(SessionTasks);
        Start(S2);                                                       // neuer Prozess, neue Liste
        Read();
        Assert.Null(SessionTasks);
        Assert.Null(Teams[0].Tasks);
    }

    [Fact]
    public void Team_und_Aufgaben_höchstens_einmal_je_Sekunde_und_sofort_beim_Hook()
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        Teammate("aalpha-1", "alpha", "blue", S1);
        PutConfig(Alpha);
        PutTask("1", "Erste", "pending");
        PutTask("2", "Zweite", "pending");
        Read();
        var task1 = Path.Combine(Tasks1, "1.json");
        var task2 = Path.Combine(Tasks1, "2.json");
        var (config, lists, reads1) = (ReadsOf(ConfigPath), _files.Lists, ReadsOf(task1));
        Assert.Equal((1, 1), (config, reads1));

        for (var i = 0; i < 3; i++)                                      // drei Poll in 0,9 s
        {
            _clock.Advance(0.3);
            _tracker.Poll();
        }
        Assert.Equal((config, lists, reads1), (ReadsOf(ConfigPath), _files.Lists, ReadsOf(task1)));

        _clock.Advance(0.2);                                             // 1,1 s nach der letzten Lesung
        _tracker.Poll();
        Assert.Equal((config + 1, lists + 1, reads1), (ReadsOf(ConfigPath), _files.Lists, ReadsOf(task1)));   // nur geänderte öffnen

        PutTask("2", "Zweite", "in_progress", owner: "alpha");
        Read();
        Assert.Equal((reads1, 2), (ReadsOf(task1), ReadsOf(task2)));

        _tracker.Apply(T.Hook("TaskCreated", new { session_id = S1, transcript_path = MainTranscript(S1), task_id = "3", task_subject = "Dritte" }));
        _tracker.Poll();                                                 // sofort, die ganze Liste ohne Vergleich
        Assert.Equal((config + 3, reads1 + 1, 3), (ReadsOf(ConfigPath), ReadsOf(task1), ReadsOf(task2)));
        _tracker.Poll();
        Assert.Equal((config + 3, reads1 + 1), (ReadsOf(ConfigPath), ReadsOf(task1)));
    }

    [Fact]
    public void Fremder_Hook_macht_die_Aufgaben_nicht_fällig()   // Apply liest nie; nur eigene Ereignisse machen fällig
    {
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        PutTask("1", "Erste", "pending");
        Read();
        var lists = _files.Lists;
        _tracker.Apply(T.Hook("TaskCreated", new { session_id = "fremd-1", task_id = "9", task_subject = "Fremd" }));
        Assert.Equal(lists, _files.Lists);                               // Apply liest keine Datei
        _tracker.Poll();
        Assert.Equal(lists, _files.Lists);                               // fremdes Ereignis: nicht fällig
    }

    [Fact]
    public void Kein_Text_im_Protokoll_Teams()
    {
        const string MitgliedId = "aMitglied-X-cff203da8f363c22";   // Kennung in gemessener Form: enthält den Namen
        _tracker.SetLeadProcess(Pid);
        Start(S1);
        _tracker.Apply(T.Hook("TaskCreated", new { session_id = S1, transcript_path = MainTranscript(S1), task_id = "1", task_subject = "GEHEIM-Aufgabe", task_description = "GEHEIM-Beschreibung" }));
        PutTask("1", "GEHEIM-Aufgabe", "pending", owner: "Mitglied-X");
        PutTask("2", "GEHEIM-Aufgabe 2", "in_progress", owner: "Mitglied-X", blockedBy: ["1"]);
        _files.Put(Path.Combine(Tasks1, "3.json"), "{\"id\":\"3\",\"subject\":\"GEHEIM-halb");
        Teammate(MitgliedId, "Mitglied-X", "blue", S1, prompt: "GEHEIM-Auftrag");
        _files.Put(ConfigPath, T.TeamConfigFor(Team1, S1, Pid, ("Mitglied-X", "blue", AlphaJoined))
                                .Replace("\"Auftrag\"", "\"GEHEIM-Prompt\"", StringComparison.Ordinal));
        Read();
        Assert.Equal("blue", Assert.Single(Teams).Tasks!.Items[0].OwnerColor);
        _tracker.Apply(T.Hook("TaskCompleted", new { session_id = S1, transcript_path = MainTranscript(S1), agent_id = MitgliedId, agent_type = "Mitglied-X", teammate_name = "Mitglied-X", team_name = Team1, task_id = "1", task_subject = "GEHEIM-Aufgabe" }));
        PutTask("1", "GEHEIM-Aufgabe", "completed", owner: "Mitglied-X");
        _tracker.Poll();
        _files.Put(ConfigPath, T.TeamConfigFor(Team1, S1, Pid).Replace("\"Auftrag\"", "\"GEHEIM-Prompt\"", StringComparison.Ordinal));
        Read();                                                          // Team endet
        _files.Put(ConfigPath, T.TeamConfigFor(Team1, S1, 9999, ("GEHEIM-Fremd", "red", GammaJoined))
                                .Replace("\"Auftrag\"", "\"GEHEIM-Prompt\"", StringComparison.Ordinal));   // fremde Config
        Read();
        SessionEnd(S1, "prompt_input_exit");

        Assert.Contains(_log, l => l == "Team erkannt: session-11111111#1");
        Assert.Contains(_log, l => l == "Team beendet: session-11111111#1");
        Assert.Contains(_log, l => l == "Team einer anderen Sitzung ignoriert: session-11111111");
        Assert.Contains(_log, l => l == $"Teammate beendet: {MitgliedId} (nicht mehr im Team)");   // Kennungen sind erlaubt
        Assert.DoesNotContain(_log, l => l.Contains("GEHEIM", StringComparison.Ordinal));   // Betreff, Beschreibung, Prompt und fremde Namen nie
    }

    /// <summary>Vergleich zweier Teams über ihren JSON-Text (Records mit Listen vergleichen sonst nur Verweise).</summary>
    private sealed class TeamComparer : IEqualityComparer<TeamDto>
    {
        public static readonly TeamComparer Instance = new();
        public bool Equals(TeamDto? x, TeamDto? y) =>
            string.Equals(JsonSerializer.Serialize(x, Json.Web), JsonSerializer.Serialize(y, Json.Web), StringComparison.Ordinal);
        public int GetHashCode(TeamDto obj) => obj.Key.GetHashCode(StringComparison.Ordinal);
    }
}
