// TrackerPublisherTests.cs – Veröffentlichung des AgentTrackers an die Oberfläche (TrackerPublisher mit UpdateThrottle
//                            und DetailFollower) und Tracker-Optionen aus der Konfiguration (TrackerOptions.FromConfig)
// Stand: 2026-11-26
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class TrackerPublisherTests : IDisposable
{
    private readonly FakeClock _fake = new();
    private TimeSpan _mono = TimeSpan.Zero;
    private readonly TempDir _tmp = new();
    private readonly FakeTeamFiles _files = new();
    private readonly AgentTracker _tracker;
    private readonly TrackerPublisher _p;
    private int _cwd;

    public TrackerPublisherTests()
    {
        // Ohne Hauptprotokoll (Start) liest der Tracker keine Team-Datei; der Schein stört die übrigen Tests also nicht.
        _tracker = new AgentTracker(clock: () => _fake.Now, teamFiles: _files);
        _p = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, wallClock: () => _fake.Now);
    }

    public void Dispose()
    {
        _tracker.Dispose();
        _tmp.Dispose();
    }

    /// <summary><c>SessionStart</c> der Hauptsitzung s1 (neuer Prozess): Alle folgenden Ereignisse gehören zu ihr.</summary>
    private void Start() => _tracker.Apply(T.Hook("SessionStart", new { session_id = "s1", source = "startup" }));

    // ------------------------------------------------------------------ zweiter Aufbau

    /// <summary>Hauptprotokoll der Sitzung s1 unter <c>&lt;tmp&gt;\projects\demo</c>: Wurzel für Teams und Aufgaben ist
    /// damit <c>&lt;tmp&gt;</c>.</summary>
    private string MainPath => _tmp.Combine("projects", "demo", "s1.jsonl");

    /// <summary>Aufgabenliste der Sitzung s1 ohne Team.</summary>
    private string TasksDir => _tmp.Combine("tasks", "session-s1");

    /// <summary>Protokoll eines Agenten der Sitzung s1 (abgeleitet aus dem Hauptprotokoll).</summary>
    private string AgentPath(string id) => _tmp.Combine("projects", "demo", "s1", "subagents", $"agent-{id}.jsonl");

    /// <summary><c>SessionStart</c> der Hauptsitzung s1 mit Hauptprotokoll (<see cref="MainPath"/>).</summary>
    private void StartWithFiles()
    {
        T.Append(MainPath, T.UserText("Hauptsitzung"));
        _tracker.Apply(T.Hook("SessionStart", new { session_id = "s1", source = "startup", transcript_path = MainPath }));
    }

    /// <summary><c>SubagentStart</c> mit dem Hauptprotokoll als <c>transcript_path</c>: Das Protokoll des Agenten liegt
    /// unter <see cref="AgentPath"/>.</summary>
    private void SpawnWithFiles(string id) =>
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = "s1", transcript_path = MainPath, agent_id = id, agent_type = "general-purpose" }));

    /// <summary>Aufgabe 1 der Sitzung mit <paramref name="status"/> schreiben, <c>TaskCreated</c> (sofort lesen) und
    /// <c>Poll</c>: eine neue <see cref="AgentTracker.TeamVersion"/>, sobald sich die Liste ändert.</summary>
    private void ChangeTask(string status, string id = "1")
    {
        _files.Put(Path.Combine(TasksDir, id + ".json"), T.TaskJson(id, "Aufgabe " + id, status));
        _tracker.Apply(T.Hook("TaskCreated", new { session_id = "s1", transcript_path = MainPath, task_id = id }));
        _tracker.Poll();
    }

    /// <summary><c>SendMessage</c> der Hauptsitzung an <paramref name="to"/> (Pre): ein neuer Eintrag der Zeitleiste.</summary>
    private void Send(string to, string text, string toolUseId) =>
        _tracker.Apply(T.Send("PreToolUse", to, text, session: "s1", toolUseId: toolUseId));

    private void Spawn(string id) =>
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = "s1", agent_id = id, agent_type = "general-purpose" }));

    /// <summary>Ereignis des Agenten <paramref name="id"/> mit jedes Mal anderem <c>cwd</c>: erhöht dessen
    /// <c>AgentSummary.Version</c> sicher.</summary>
    private void Touch(string id) =>
        _tracker.Apply(T.Hook("PostToolUse", new { session_id = "s1", agent_id = id, tool_name = "Bash", cwd = $@"C:\w{++_cwd}" }));

    private void Advance(int milliseconds)
    {
        _mono += TimeSpan.FromMilliseconds(milliseconds);
        _fake.Advance(milliseconds / 1000.0);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static string TypeOf(string json) => Parse(json).GetProperty("type").GetString()!;
    private static string[] Types(IReadOnlyList<string> messages) => [.. messages.Select(TypeOf)];
    private static IEnumerable<string> OfType(IReadOnlyList<string> messages, string type) => messages.Where(m => TypeOf(m) == type);

    [Fact]
    public void Agents_höchstens_viermal_je_Sekunde()
    {
        var fake = new FakeClock(); var mono = TimeSpan.Zero;
        using var tracker = new AgentTracker(clock: () => fake.Now);
        var p = new TrackerPublisher(tracker, hooksActive: true, () => mono);
        tracker.Apply(T.Hook("SessionStart", new { session_id = "s1", source = "startup" }));
        p.PageLoaded();
        var agents = 0;
        for (var i = 0; i < 10; i++)                       // 1 s in Schritten von 100 ms, jede Runde ein neuer Agent
        {
            tracker.Apply(T.Hook("SubagentStart", new { session_id = "s1", agent_id = $"a{i}", agent_type = "general-purpose" }));
            agents += p.Tick(windowActive: true, notifyDone: true).Count(j => j.Contains("\"type\":\"agents\""));
            mono += TimeSpan.FromMilliseconds(100); fake.Advance(0.1);
        }
        Assert.InRange(agents, 1, 4);
        // ein weiterer Agent bei 1000 ms, 100 ms nach dem letzten Senden – zurückgehalten …
        tracker.Apply(T.Hook("SubagentStart", new { session_id = "s1", agent_id = "a10", agent_type = "general-purpose" }));
        Assert.DoesNotContain(p.Tick(true, true), j => j.Contains("\"type\":\"agents\""));
        mono += TimeSpan.FromMilliseconds(300);            // … nichts geht verloren: der nächste fällige Takt bringt ihn
        var last = Assert.Single(p.Tick(true, true), j => j.Contains("\"type\":\"agents\""));
        Assert.Contains("\"a10\"", last);
    }

    [Fact]
    public void Handschlag_zählt_zur_Grenze_von_vier_je_Sekunde()
    {
        Start();
        _p.PageLoaded();                                      // agents bei 0 ms
        Spawn("a");

        Advance(100);
        Assert.Empty(OfType(_p.Tick(true, true), "agents"));  // 100 ms nach dem Handschlag: zurückgehalten
        Advance(150);
        Assert.Single(OfType(_p.Tick(true, true), "agents")); // 250 ms: fällig
    }

    [Fact]
    public void Drossel_lässt_erst_nach_der_Mindestzeit_wieder_durch()
    {
        var t = new UpdateThrottle(TimeSpan.FromMilliseconds(250));
        Assert.Equal(TimeSpan.FromMilliseconds(250), UpdateThrottle.Default);
        Assert.True(t.IsDue(TimeSpan.FromSeconds(5)));        // noch nie gesendet
        t.MarkSent(TimeSpan.FromSeconds(5));
        Assert.False(t.IsDue(TimeSpan.FromMilliseconds(5249)));
        Assert.True(t.IsDue(TimeSpan.FromMilliseconds(5250)));
        t.Reset();
        Assert.True(t.IsDue(TimeSpan.FromMilliseconds(5001)));
    }

    [Fact]
    public void Handschlag_schickt_agents_files_attention_und_session_state_sofort()
    {
        var messages = _p.PageLoaded();                       // leerer Tracker: noch kein Hook-Ereignis

        Assert.Equal(["agents", "files", "team", "attention", "session-state", "usage", "artifacts"], Types(messages));
        Assert.Equal("pending", Parse(messages[4]).GetProperty("hooks").GetString());
        Assert.Equal(0, Parse(messages[3]).GetProperty("waiting").GetInt32());
        Assert.Equal(0, Parse(messages[1]).GetProperty("snapshot").GetProperty("files").GetArrayLength());
        var team = Parse(messages[2]);                        // flach: ohne Teams, ohne Aufgaben
        Assert.Equal((0, JsonValueKind.Null, 0L),
                     (team.GetProperty("teams").GetArrayLength(), team.GetProperty("sessionTasks").ValueKind, team.GetProperty("version").GetInt64()));
    }

    // ------------------------------------------------------------------ files

    /// <summary><c>PostToolUse</c> Edit der Hauptsitzung s1 mit <c>structuredPatch</c> ab <paramref name="newStart"/>:
    /// eine neue Fassung der Workfiles (<see cref="AgentTracker.FilesVersion"/>).</summary>
    private void Edit(string id, string path, int newStart = 3) =>
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = "s1", tool_name = "Edit", tool_use_id = id,
            tool_input = new { file_path = path, old_string = "a", new_string = "b" },
            tool_response = new
            {
                filePath = path,
                structuredPatch = new[] { new { oldStart = newStart, oldLines = 1, newStart, newLines = 1, lines = new[] { "-a", "+b" } } },
            },
        }));

    [Fact]
    public void Handschlag_schickt_files_nach_agents()
    {
        Start();
        Edit("t1", @"C:\w\a.md");
        Assert.Equal(["agents", "files", "team", "attention", "session-state", "usage", "artifacts"], Types(_p.PageLoaded()));
        Assert.Equal(@"C:\w\a.md", Parse(OfType(_p.PageLoaded(), "files").Single()).GetProperty("snapshot").GetProperty("files")[0].GetProperty("path").GetString());
    }

    [Fact]
    public void Files_nur_bei_neuer_Version_und_höchstens_viermal_je_Sekunde()
    {
        Start(); _p.PageLoaded();
        Assert.Empty(OfType(_p.Tick(true, true), "files"));          // ohne Änderung nichts
        var sent = 0;
        for (var i = 0; i < 10; i++) { Edit($"t{i}", $@"C:\w\f{i}.md"); sent += OfType(_p.Tick(true, true), "files").Count(); Advance(100); }
        Assert.InRange(sent, 1, 4);
        // Abweichung vom Plantext: f9 kommt schon bei 900 ms (300 ms nach dem Senden bei 600 ms). Zurückgehalten wird
        // deshalb ein weiteres Edit 100 ms nach dem letzten Senden – wie a10 in Agents_höchstens_viermal_je_Sekunde.
        Edit("t10", @"C:\w\f10.md");
        Assert.Empty(OfType(_p.Tick(true, true), "files"));
        Advance(300);
        Assert.Contains(@"f10.md", Assert.Single(OfType(_p.Tick(true, true), "files")));   // nichts geht verloren
    }

    [Fact]
    public void Reihenfolge_im_Takt()
    {
        Start();
        Spawn("a");
        _p.PageLoaded();
        _p.OpenDetail("a");
        Advance(600);
        Touch("a");                                           // agents und agent-detail
        Edit("t1", @"C:\w\a.md");                             // files
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));                                   // session-state, banner
        _tracker.Apply(T.Hook("PermissionRequest", new { session_id = "s1", tool_name = "Bash", tool_input = new { command = "echo" } }));   // attention

        Assert.Equal(["agents", "files", "agent-detail", "attention", "session-state", "banner"], Types(_p.Tick(true, true)));
    }

    [Fact]
    public void TrackReads_umschalten_sendet_files_neu()
    {
        Start();
        Edit("t1", @"C:\w\a.md");
        _p.PageLoaded();
        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "files"));

        _tracker.TrackReads = false;                          // neue Fassung der Workfiles
        Assert.Single(OfType(_p.Tick(true, true), "files"));
        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "files"));
    }

    [Fact]
    public void Files_zeigt_gelesene_Dateien_nur_mit_TrackReads()
    {
        using var tmp = new TempDir();
        var main = tmp.Combine("projects", "demo", "s1.jsonl");
        T.Append(main, T.UserText("Hauptsitzung"));
        using var tracker = new AgentTracker(clock: () => _fake.Now);   // nach tmp angelegt, also vor ihm freigegeben
        var mono = TimeSpan.Zero;
        var p = new TrackerPublisher(tracker, hooksActive: true, () => mono);
        tracker.Apply(T.Hook("SessionStart", new { session_id = "s1", source = "startup", transcript_path = main }));
        T.Append(main, T.AssistantTool("m1", "toolu_r1", "Read", new { file_path = @"C:\w\r.md" }), T.ToolResult("toolu_r1", "Inhalt"));
        tracker.Poll();

        JsonElement FilesOf(IReadOnlyList<string> messages) =>
            Parse(Assert.Single(OfType(messages, "files"))).GetProperty("snapshot").GetProperty("files");
        Assert.Equal(@"C:\w\r.md", Assert.Single(FilesOf(p.PageLoaded()).EnumerateArray()).GetProperty("path").GetString());

        tracker.TrackReads = false;
        mono += TimeSpan.FromMilliseconds(300);
        Assert.Equal(0, FilesOf(p.Tick(true, true)).GetArrayLength());
    }

    [Fact]
    public void Files_und_agents_drosseln_getrennt()
    {
        Start();
        _p.PageLoaded();                                      // beide bei 0 ms gesendet
        Advance(300);
        Spawn("a");
        var tick = Types(_p.Tick(true, true));                // agents bei 300 ms, files unverändert
        Assert.Equal((1, 0), (tick.Count(t => t == "agents"), tick.Count(t => t == "files")));
        Advance(100);
        Edit("t1", @"C:\w\a.md");                             // erhöht auch die Version des Trackers
        tick = Types(_p.Tick(true, true));                    // files fällig (400 ms nach 0), agents nicht (100 ms nach 300)
        Assert.Equal((0, 1), (tick.Count(t => t == "agents"), tick.Count(t => t == "files")));
        Advance(150);
        tick = Types(_p.Tick(true, true));                    // die zurückgehaltene Fassung kommt nach
        Assert.Equal((1, 0), (tick.Count(t => t == "agents"), tick.Count(t => t == "files")));

        int agents = 0, files = 0;
        string? lastAgents = null, lastFiles = null;
        void Count(IReadOnlyList<string> tick)
        {
            foreach (var m in OfType(tick, "agents")) { agents++; lastAgents = m; }
            foreach (var m in OfType(tick, "files")) { files++; lastFiles = m; }
        }
        for (var i = 0; i < 10; i++)                          // 1 s: je 100 ms ein Edit und ein neuer Agent
        {
            Edit($"e{i}", $@"C:\w\g{i}.md");
            Spawn($"b{i}");
            Count(_p.Tick(true, true));
            Advance(100);
        }
        Assert.InRange(agents, 1, 4);
        Assert.InRange(files, 1, 4);
        Advance(300);
        Count(_p.Tick(true, true));
        Assert.Contains(@"g9.md", lastFiles);                 // keine Art verdrängt die andere, nichts geht verloren
        Assert.Contains("\"b9\"", lastAgents);
    }

    // ------------------------------------------------------------------ team und messages

    [Fact]
    public void Handschlag_schickt_team_nach_files()
    {
        StartWithFiles();
        ChangeTask("pending");                                // Aufgabe der Sitzung ohne Team

        var messages = _p.PageLoaded();
        Assert.Equal(["agents", "files", "team", "attention", "session-state", "usage", "artifacts"], Types(messages));
        var team = Parse(messages[2]);
        Assert.Equal(1, team.GetProperty("sessionTasks").GetProperty("total").GetInt32());
        Assert.Equal(_tracker.TeamVersion, team.GetProperty("version").GetInt64());
        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "team"));    // als gesendet gemerkt
    }

    [Fact]
    public void Messages_erst_nach_der_Anfrage_dann_geschoben()
    {
        Start(); _p.PageLoaded();
        Send("a1", "Hallo", "toolu_x1");
        Assert.Empty(OfType(_p.Tick(true, true), "messages"));
        var first = Assert.Single(_p.MessagesRequested());
        Assert.Equal("messages", TypeOf(first));
        Assert.Equal(1, Parse(first).GetProperty("items").GetArrayLength());
        Assert.Equal(_tracker.MessagesVersion, Parse(first).GetProperty("version").GetInt64());
        Advance(300);
        Send("a1", "Noch etwas", "toolu_x2");
        Assert.Equal(2, Parse(Assert.Single(OfType(_p.Tick(true, true), "messages"))).GetProperty("items").GetArrayLength());
        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "messages"));   // ohne neue Version nichts

        Assert.DoesNotContain("messages", Types(_p.PageLoaded()));   // neue Seite: Interesse weg, auch kein Handschlag
        Advance(300);
        Send("a1", "Dritte", "toolu_x3");
        Assert.Empty(OfType(_p.Tick(true, true), "messages"));
        Assert.Equal(3, Parse(Assert.Single(_p.MessagesRequested())).GetProperty("items").GetArrayLength());   // fragt sie wieder: sofort
    }

    [Fact]
    public void Jede_Anfrage_antwortet_sofort_und_zählt_zur_Drossel()
    {
        Start(); _p.PageLoaded();
        Assert.Single(_p.MessagesRequested());                // 0 ms
        Advance(100);
        Assert.Single(_p.MessagesRequested());                // 100 ms: wieder sofort, auch ohne neue Version
        Advance(50);
        Send("a1", "Hallo", "toolu_y1");
        Assert.Empty(OfType(_p.Tick(true, true), "messages"));   // 150 ms: 50 ms nach der letzten Antwort zurückgehalten
        Advance(200);
        Assert.Single(OfType(_p.Tick(true, true), "messages"));  // 350 ms: fällig (250 ms nach der Antwort bei 100 ms)
    }

    [Fact]
    public void Team_nur_bei_neuer_TeamVersion_und_höchstens_viermal_je_Sekunde()
    {
        StartWithFiles();
        _p.PageLoaded();                                      // team bei 0 ms
        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "team"));    // ohne Änderung nichts

        var sent = 0;
        for (var i = 0; i < 10; i++)                          // 1 s: je 100 ms eine geänderte Aufgabendatei
        {
            ChangeTask(i % 2 == 0 ? "in_progress" : "pending");
            sent += OfType(_p.Tick(true, true), "team").Count();
            Advance(100);
        }
        Assert.InRange(sent, 1, 4);

        ChangeTask("pending", id: "2");                       // 100 ms nach dem letzten Senden: zurückgehalten …
        Assert.Empty(OfType(_p.Tick(true, true), "team"));
        Advance(300);                                         // … und mit dem nächsten fälligen Takt nachgeliefert
        var last = Parse(Assert.Single(OfType(_p.Tick(true, true), "team")));
        Assert.Equal(_tracker.TeamVersion, last.GetProperty("version").GetInt64());
        Assert.Equal(2, last.GetProperty("sessionTasks").GetProperty("total").GetInt32());
        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "team"));
    }

    [Fact]
    public void Team_messages_und_agents_drosseln_getrennt()
    {
        StartWithFiles();
        SpawnWithFiles("a1");
        _p.PageLoaded();                                      // agents, files, team bei 0 ms
        _p.MessagesRequested();                               // messages bei 0 ms
        static string[] Three(IReadOnlyList<string> tick) => [.. Types(tick).Where(t => t is "agents" or "team" or "messages")];

        Advance(300);
        Send("a1", "Hallo", "toolu_g0");                      // ändert Agent (Empfänger) und Nachricht
        ChangeTask("pending");                                // neue Aufgabe
        Assert.Equal(["agents", "team", "messages"], Three(_p.Tick(true, true)));   // ein Takt, diese Reihenfolge

        Advance(300);
        SpawnWithFiles("b");                                  // 600 ms: nur agents
        Assert.Equal(["agents"], Three(_p.Tick(true, true)));
        Advance(100);
        ChangeTask("in_progress");                            // 700 ms: team und messages fällig (400 ms nach 300) …
        Send("a1", "Noch etwas", "toolu_g1");
        Assert.Equal(["team", "messages"], Three(_p.Tick(true, true)));   // … agents nicht (100 ms nach 600)
        Advance(150);
        Assert.Equal(["agents"], Three(_p.Tick(true, true)));   // die zurückgehaltene Fassung kommt nach

        int agents = 0, team = 0, messages = 0;
        string? lastAgents = null, lastTeam = null, lastMessages = null;
        void Count(IReadOnlyList<string> tick)
        {
            foreach (var m in OfType(tick, "agents")) { agents++; lastAgents = m; }
            foreach (var m in OfType(tick, "team")) { team++; lastTeam = m; }
            foreach (var m in OfType(tick, "messages")) { messages++; lastMessages = m; }
        }
        for (var i = 0; i < 10; i++)                          // 1 s: je 100 ms ein Agent, eine Aufgabe, eine Nachricht
        {
            SpawnWithFiles($"c{i}");
            ChangeTask(i % 2 == 0 ? "pending" : "in_progress");
            Send("a1", $"Nachricht {i}", $"toolu_h{i}");
            Count(_p.Tick(true, true));
            Advance(100);
        }
        Assert.InRange(agents, 1, 4);
        Assert.InRange(team, 1, 4);
        Assert.InRange(messages, 1, 4);
        Advance(300);
        Count(_p.Tick(true, true));                           // keine Art verdrängt die andere, nichts geht verloren
        Assert.Equal(_tracker.Version, Parse(lastAgents!).GetProperty("snapshot").GetProperty("version").GetInt32());
        Assert.Equal(_tracker.TeamVersion, Parse(lastTeam!).GetProperty("version").GetInt64());
        Assert.Equal(_tracker.MessagesVersion, Parse(lastMessages!).GetProperty("version").GetInt64());
        Assert.Equal(12, Parse(lastMessages!).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public void Reihenfolge_im_Takt_mit_team_und_messages()
    {
        StartWithFiles();
        SpawnWithFiles("a");
        _p.PageLoaded();
        _p.MessagesRequested();
        _p.OpenDetail("a");
        Advance(600);
        Touch("a");                                           // agents und agent-detail
        Edit("t1", @"C:\w\a.md");                             // files
        ChangeTask("pending");                                // team
        Send("a", "Hallo", "toolu_o1");                       // messages
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));                                   // session-state, banner
        _tracker.Apply(T.Hook("PermissionRequest", new { session_id = "s1", tool_name = "Bash", tool_input = new { command = "echo" } }));   // attention

        Assert.Equal(["agents", "files", "team", "messages", "agent-detail", "attention", "session-state", "banner"],
                     Types(_p.Tick(true, true)));
    }

    [Fact]
    public void Detail_folgt_der_Zustellung()
    {
        StartWithFiles();
        SpawnWithFiles("a1");
        Assert.Single(_p.OpenDetail("a1"));                   // 0 ms
        _tracker.Apply(T.Send("PreToolUse", "a1", "Hallo", session: "s1", toolUseId: "toolu_d1"));
        _tracker.Apply(T.Send("PostToolUse", "a1", "Hallo", session: "s1", toolUseId: "toolu_d1", response: T.QueuedResponse("a1")));
        // Phase 1: nur der Auftrag im Protokoll; die Runde trägt die Nachricht als „sent“
        T.Append(AgentPath("a1"), T.UserText("Auftrag"));
        Advance(600);
        _tracker.Poll();
        var first = Parse(Assert.Single(OfType(_p.Tick(true, true), "agent-detail"))).GetProperty("detail");
        var sent = Assert.Single(first.GetProperty("rounds")[0].GetProperty("items").EnumerateArray(),
                                 i => i.GetProperty("delivery").GetString() == "sent");
        Assert.Equal("follow-up", sent.GetProperty("kind").GetString());

        // Ohne Beleg und ohne Hook kommt nichts Neues
        Advance(600);
        _tracker.Poll();
        Assert.Empty(OfType(_p.Tick(true, true), "agent-detail"));

        // Phase 2: allein der Beleg aus dem Protokoll (kein weiterer SendMessage-Hook) löst ein neues agent-detail aus
        T.Append(AgentPath("a1"), T.Queued("Hallo"));
        Advance(600);
        _tracker.Poll();
        var detail = Parse(Assert.Single(OfType(_p.Tick(true, true), "agent-detail"))).GetProperty("detail");
        var items = detail.GetProperty("rounds")[0].GetProperty("items").EnumerateArray().ToList();
        var delivered = Assert.Single(items, i => i.GetProperty("delivery").GetString() == "delivered");
        Assert.Equal("follow-up", delivered.GetProperty("kind").GetString());
    }

    [Fact]
    public void Ohne_Cockpit_Hooks_meldet_session_state_off()
    {
        Start();                                              // der Tracker selbst meldete jetzt „ok“
        var p = new TrackerPublisher(_tracker, hooksActive: false, () => _mono);

        var state = Assert.Single(OfType(p.PageLoaded(), "session-state"));
        Assert.Equal("off", Parse(state).GetProperty("hooks").GetString());
        Assert.Empty(OfType(p.Tick(true, true), "session-state"));   // gleiche Fassung, nichts Neues
    }

    [Fact]
    public void Ohne_Änderung_schickt_der_Takt_nichts()
    {
        Start();
        _p.PageLoaded();
        Advance(300);

        Assert.Empty(_p.Tick(true, true));
    }

    [Fact]
    public void Detail_nur_für_den_geöffneten_Agenten_bei_neuer_Version()
    {
        Start();
        Spawn("a");
        Spawn("b");
        _p.PageLoaded();

        var opened = Assert.Single(_p.OpenDetail("a"));
        Assert.Equal(("agent-detail", "a"), (TypeOf(opened), Parse(opened).GetProperty("id").GetString()));
        Assert.Equal("a", Parse(opened).GetProperty("detail").GetProperty("summary").GetProperty("id").GetString());

        Advance(300);
        Touch("b");
        var tick = _p.Tick(true, true);
        Assert.Contains("agents", Types(tick));
        Assert.DoesNotContain("agent-detail", Types(tick));

        Advance(600);
        Touch("a");
        var detail = Assert.Single(OfType(_p.Tick(true, true), "agent-detail"));
        Assert.Equal("a", Parse(detail).GetProperty("id").GetString());

        Assert.Empty(_p.OpenDetail(""));                      // Detailansicht geschlossen
        Advance(600);
        Touch("a");
        tick = _p.Tick(true, true);
        Assert.Contains("agents", Types(tick));
        Assert.DoesNotContain("agent-detail", Types(tick));
    }

    [Fact]
    public void Unbekannte_Kennung_liefert_detail_null()
    {
        Start();

        Assert.Equal(["{\"type\":\"agent-detail\",\"id\":\"x\",\"detail\":null}"], _p.OpenDetail("x"));
    }

    [Fact]
    public void Detail_höchstens_alle_500_ms()
    {
        Start();
        Spawn("a");
        _p.PageLoaded();
        Assert.Single(_p.OpenDetail("a"));                    // bei 0 ms

        var details = 0;
        for (var i = 0; i < 10; i++)                          // Ereignis, Takt, +100 ms (letztes Ereignis bei 900 ms)
        {
            Touch("a");
            details += OfType(_p.Tick(true, true), "agent-detail").Count();
            Advance(100);
        }
        Assert.InRange(details, 1, 2);

        Advance(500);                                         // 600 ms nach dem letzten Ereignis, kein neues
        var last = Assert.Single(OfType(_p.Tick(true, true), "agent-detail"));
        Assert.Equal(_tracker.GetDetail("a")!.Summary.Version,
                     Parse(last).GetProperty("detail").GetProperty("summary").GetProperty("version").GetInt32());

        Advance(600);
        Assert.Empty(OfType(_p.Tick(true, true), "agent-detail"));
    }

    [Fact]
    public void Neu_geladene_Seite_schließt_die_Detailansicht()
    {
        Start();
        Spawn("a");
        _p.OpenDetail("a");
        _p.PageLoaded();

        Advance(600);
        Touch("a");

        Assert.Empty(OfType(_p.Tick(true, true), "agent-detail"));
    }

    [Fact]
    public void Attention_nur_bei_geänderter_Fassung()
    {
        Start();
        _p.PageLoaded();
        Advance(300);
        _tracker.Apply(T.Hook("PermissionRequest", new
        {
            session_id = "s1", tool_name = "Bash", tool_input = new { command = "echo hallo" },
        }));

        var attention = Assert.Single(OfType(_p.Tick(true, true), "attention"));
        Assert.Equal(1, Parse(attention).GetProperty("waiting").GetInt32());
        Assert.Equal(1, _p.Waiting);

        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "attention"));
        Assert.Equal(1, _p.Waiting);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]   // notifications.done aus
    public void Stop_der_Hauptsitzung_wird_Hinweis_nur_bei_aktivem_Fenster(bool windowActive, bool notifyDone, bool expected)
    {
        Start();
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));

        var banners = OfType(_p.Tick(windowActive, notifyDone), "banner").ToList();
        if (expected)
        {
            var banner = Parse(Assert.Single(banners));
            Assert.Equal(("info", "Claude ist fertig"), (banner.GetProperty("level").GetString(), banner.GetProperty("text").GetString()));
        }
        else
        {
            Assert.Empty(banners);
        }

        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "banner"));   // ein Hinweis kommt nie zweimal
    }

    [Fact]
    public void Hinweise_der_Sitzung_tragen_scope_session()
    {
        Start();
        Spawn("a1");
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = "s1", prompt = T.TaskNotification("a1", "failed") }));
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = "s1", reason = "prompt_input_exit" }));

        var banners = OfType(_p.Tick(true, true), "banner").Select(Parse).ToList();
        string? Scope(JsonElement b) => b.TryGetProperty("scope", out var s) ? s.GetString() : null;
        Assert.Equal(
            [("error", "Agent „general-purpose“ mit Fehler beendet", null),
             ("info", "Claude ist fertig", "done"),
             ("info", "Sitzung beendet (prompt_input_exit)", "session")],
            banners.Select(b => (b.GetProperty("level").GetString(), b.GetProperty("text").GetString(), Scope(b))).ToList());
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]   // Fenster im Hintergrund: keine Hinweisleiste, und Toast gibt es dafür keinen
    [InlineData(true, false, false)]   // notifications.done aus
    public void Stop_mit_laufendem_Agenten_wird_Hinweis_Warten_statt_fertig(bool windowActive, bool notifyDone, bool expected)
    {
        Start();
        Spawn("a1");
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));

        var banners = OfType(_p.Tick(windowActive, notifyDone), "banner").Select(Parse).ToList();
        string? Scope(JsonElement b) => b.TryGetProperty("scope", out var s) ? s.GetString() : null;
        if (expected)
            Assert.Equal(("info", "Claude wartet auf 1 Agenten", "agents-wait"),
                         (banners.Single().GetProperty("level").GetString(), banners.Single().GetProperty("text").GetString(), Scope(banners.Single())));
        else
            Assert.Empty(banners);
        Assert.Equal("agents-running", Assert.Single(_p.LastNotices).Kind);
    }

    /// <summary>Hinweisleisten und ihr Entfernen eines Takts in Kurzform: „banner ‹Text› [‹scope›]“ bzw. „clear ‹scope›“.</summary>
    private static List<string> BannerFlow(IReadOnlyList<string> messages) =>
        [.. messages.Select(Parse).Where(m => m.GetProperty("type").GetString() is "banner" or "banner-clear").Select(m =>
            m.GetProperty("type").GetString() == "banner-clear"
                ? "clear " + m.GetProperty("scope").GetString()
                : "banner " + m.GetProperty("text").GetString() + (m.TryGetProperty("scope", out var s) ? $" [{s.GetString()}]" : ""))];

    private void MainStop() => _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));

    private void MainPrompt(string prompt) => _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = "s1", prompt }));

    private void AgentEnds(string id) =>
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = "s1", agent_id = id, agent_type = "general-purpose", last_assistant_message = "fertig" }));

    [Fact]
    public void Leiste_wartet_hoechstens_einmal_ersetzt_und_entfernt()
    {
        Start();
        Spawn("a1");
        Spawn("a2");
        MainStop();
        Assert.Equal(["banner Claude wartet auf 2 Agenten [agents-wait]"], BannerFlow(_p.Tick(true, true)));

        // Andere Zahl ohne neue Arbeit: die neue Leiste ersetzt die alte
        AgentEnds("a2");
        Advance(300);
        MainStop();
        Assert.Equal(["clear agents-wait", "banner Claude wartet auf 1 Agenten [agents-wait]"], BannerFlow(_p.Tick(true, true)));

        // Die Hauptsitzung arbeitet wieder: die Leiste geht, genau einmal
        Advance(300);
        MainPrompt("weiter");
        Assert.Equal(["clear agents-wait"], BannerFlow(_p.Tick(true, true)));
        Advance(300);
        Assert.Empty(BannerFlow(_p.Tick(true, true)));

        // Wieder „wartet“, dann „fertig“ aus dem Rückfall: erst weg, dann „fertig“
        MainStop();
        Assert.Equal(["banner Claude wartet auf 1 Agenten [agents-wait]"], BannerFlow(_p.Tick(true, true)));
        AgentEnds("a1");
        Advance(10_000);
        _tracker.Poll();
        Assert.Equal(["clear agents-wait", "banner Claude ist fertig [done]"], BannerFlow(_p.Tick(true, true)));
        Advance(300);
        Assert.Empty(BannerFlow(_p.Tick(true, true)));
    }

    [Fact]
    public void Leiste_wartet_geht_mit_fertig_auch_ohne_eigene_Leiste()   // „fertig“ inaktiv bzw. notifications.done aus
    {
        Start();
        Spawn("a1");
        MainStop();
        Assert.Equal(["banner Claude wartet auf 1 Agenten [agents-wait]"], BannerFlow(_p.Tick(true, true)));
        Advance(300);
        MainPrompt(T.TaskNotification("a1", result: "fertig"));   // Meldung des Agenten: arbeitet und endet im selben Ereignis
        MainStop();                                               // im selben Takt schon wieder fertig
        Assert.Equal(["clear agents-wait"], BannerFlow(_p.Tick(false, true)));   // Fenster inaktiv: kein „fertig“, Leiste weg
    }

    [Fact]
    public void Leiste_wartet_nicht_gezeigt_ohne_Entfernen_und_nicht_bei_neuer_Arbeit_im_selben_Takt()
    {
        Start();
        Spawn("a1");
        MainStop();
        Assert.Empty(BannerFlow(_p.Tick(false, true)));      // inaktiv: weder Leiste noch Entfernen
        Advance(300);
        MainPrompt("weiter");
        Assert.Empty(BannerFlow(_p.Tick(true, true)));       // nichts gezeigt, also nichts zu entfernen

        Advance(300);
        MainStop();
        MainPrompt("noch etwas");                            // die Runde danach beginnt vor dem Takt
        Assert.Empty(BannerFlow(_p.Tick(true, true)));       // „wartet“ gilt schon nicht mehr
        Assert.Equal("agents-running", Assert.Single(_p.LastNotices).Kind);
    }

    [Fact]
    public void Leiste_wartet_nach_dem_Neuladen_der_Seite_vergessen()
    {
        Start();
        Spawn("a1");
        MainStop();
        Assert.Single(BannerFlow(_p.Tick(true, true)));
        _p.PageLoaded();                                     // die neue Seite hat keine Leisten mehr
        Advance(300);
        MainPrompt("weiter");
        Assert.Empty(BannerFlow(_p.Tick(true, true)));

        MainStop();                                          // „fertig“ ebenso
        Assert.Single(BannerFlow(_p.Tick(true, true)));
        _p.PageLoaded();
        Advance(300);
        MainPrompt("noch etwas");
        Assert.Empty(BannerFlow(_p.Tick(true, true)));
    }

    // /clear, /resume, SessionEnd und das Ende von Claude heben das Zurückhalten auf
    // (AgentTracker.DoneHeld); es kommt kein „fertig“ mehr, also geht die Leiste „wartet“ mit dem nächsten Takt.
    [Theory]
    [InlineData("clear", null)]
    [InlineData("resume", null)]
    [InlineData("prompt_input_exit", "banner Sitzung beendet (prompt_input_exit) [session]")]
    [InlineData("exit", null)]   // Ende von Claude ohne SessionEnd (ProcessExited)
    public void Leiste_wartet_geht_mit_clear_resume_und_dem_Ende_der_Sitzung(string reason, string? sessionEnd)
    {
        Start();
        Spawn("a1");
        Spawn("a2");
        MainStop();
        Assert.Equal(["banner Claude wartet auf 2 Agenten [agents-wait]"], BannerFlow(_p.Tick(true, true)));

        Advance(300);
        if (reason == "exit") _tracker.ProcessExited();
        else _tracker.Apply(T.Hook("SessionEnd", new { session_id = "s1", reason }));
        if (reason is "clear" or "resume") _tracker.Apply(T.Hook("SessionStart", new { session_id = "s2", source = reason }));
        List<string> expected = sessionEnd is null ? ["clear agents-wait"] : ["clear agents-wait", sessionEnd];
        Assert.Equal(expected, BannerFlow(_p.Tick(true, true)));
        Advance(300);
        Assert.Empty(BannerFlow(_p.Tick(true, true)));       // genau einmal
    }

    // „Claude ist fertig“ (scope done) geht, sobald die Hauptsitzung wieder arbeitet
    // oder „wartet“ erscheint; arbeitet sie im selben Takt schon wieder, zeigt „fertig“ keine Leiste (der Hinweis bleibt
    // für Verlauf und Toast in LastNotices).
    [Fact]
    public void Leiste_fertig_geht_mit_neuer_Arbeit_und_mit_wartet()
    {
        Start();
        MainPrompt("los");
        MainStop();
        Assert.Equal(["banner Claude ist fertig [done]"], BannerFlow(_p.Tick(true, true)));
        Advance(300);
        MainPrompt("weiter");
        Assert.Equal(["clear done"], BannerFlow(_p.Tick(true, true)));   // die Hauptsitzung arbeitet wieder
        Advance(300);
        Assert.Empty(BannerFlow(_p.Tick(true, true)));                   // genau einmal

        MainStop();
        Assert.Equal(["banner Claude ist fertig [done]"], BannerFlow(_p.Tick(true, true)));
        Advance(300);
        MainPrompt("Agent starten");                         // die ganze Runde zwischen zwei Takten
        Spawn("a1");
        MainStop();
        Assert.Equal(["clear done", "banner Claude wartet auf 1 Agenten [agents-wait]"], BannerFlow(_p.Tick(true, true)));

        Advance(300);
        MainPrompt(T.TaskNotification("a1", result: "fertig"));
        MainStop();
        MainPrompt("gleich weiter");                         // „fertig“ und neue Arbeit im selben Takt
        Assert.Equal(["clear agents-wait"], BannerFlow(_p.Tick(true, true)));
        Assert.Equal("done", Assert.Single(_p.LastNotices).Kind);
    }

    [Fact]
    public void LastNotices_hält_die_Hinweise_des_letzten_Ticks()   // für den SessionEventDetector
    {
        Start();
        Spawn("a1");
        var window = AgentWindow();
        Assert.Empty(_p.LastNotices);

        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = "s1", prompt = T.TaskNotification("a1", "failed") }));
        _tracker.Apply(T.Hook("StopFailure", new { session_id = "s1", error = "overloaded" }));
        Advance(300);
        window.Tick(true, true);
        Assert.Empty(window.LastNotices);                     // Agentenfenster: nimmt keine Hinweise, immer leer

        _p.Tick(false, false);                                // auch ohne Hinweisleiste („fertig“ inaktiv, main-error nie)
        Assert.Equal(
            [new TrackerNotice("agent-error", "a1", "general-purpose", "failed"), new TrackerNotice("main-error", null, null, "overloaded")],
            _p.LastNotices);
        _p.PageLoaded();                                      // der Handschlag nimmt keine Hinweise und lässt sie stehen
        Assert.Equal(2, _p.LastNotices.Count);

        Advance(300);
        _p.Tick(true, true);
        Assert.Empty(_p.LastNotices);                         // nur der letzte Tick zählt
        Assert.Empty(window.LastNotices);
    }

    [Fact]
    public void Letzter_Schnappschuss_Attention_und_Teams_für_den_Host()   // kein zweiter Snapshot()
    {
        Assert.Null(_p.LastSnapshot);                         // vor Handschlag und Takt nichts
        Assert.Null(_p.LastTeams);
        Assert.Equal((0, 0), (_p.LastAttention.Waiting, _p.LastAttention.Items.Count));

        StartWithFiles();
        ChangeTask("pending");
        _p.PageLoaded();                                      // agents und team bei 0 ms
        var loaded = _p.LastSnapshot;
        var loadedTeams = _p.LastTeams;
        Assert.Equal(_tracker.Version, loaded?.Version);
        Assert.Equal(_tracker.TeamVersion, loadedTeams?.Version);

        SpawnWithFiles("a1");                                 // neue Versionen, 100 ms nach dem Handschlag gedrosselt …
        ChangeTask("in_progress");
        AskPermission();
        Advance(100);
        _p.Tick(true, true);
        Assert.Same(loaded, _p.LastSnapshot);                 // … ohne neuen Schnappschuss bleibt der alte
        Assert.Same(loadedTeams, _p.LastTeams);
        Assert.Equal(1, _p.LastAttention.Waiting);            // Attention in jedem Takt, wie Waiting
        Assert.Equal(_p.Waiting, _p.LastAttention.Waiting);

        Advance(150);
        _p.Tick(true, true);                                  // 250 ms: agents und team fällig
        Assert.Equal(_tracker.Version, _p.LastSnapshot?.Version);
        Assert.Contains(_p.LastSnapshot!.Agents, a => a.Id == "a1");
        Assert.Equal(_tracker.TeamVersion, _p.LastTeams?.Version);
        Assert.Equal(1, _p.LastAttention.Waiting);

        var window = AgentWindow();                           // Agentenfenster: Schnappschuss und Teams ja, Attention nie
        window.PageLoaded();
        Assert.Equal(_tracker.Version, window.LastSnapshot?.Version);
        Assert.Equal(_tracker.TeamVersion, window.LastTeams?.Version);
        Advance(300);
        window.Tick(true, true);
        Assert.Equal((0, 0), (window.LastAttention.Waiting, window.LastAttention.Items.Count));
    }

    // ------------------------------------------------------------------ Vorschaufenster

    /// <summary>Publisher eines Vorschaufensters auf demselben Tracker und derselben Uhr wie <see cref="_p"/>.</summary>
    private TrackerPublisher PreviewWindow() => new(_tracker, hooksActive: true, () => _mono, PublisherScope.PreviewWindow);

    [Fact]
    public void Vorschaufenster_bildet_nur_files()
    {
        Start();
        AskPermission();                                      // attention gäbe es
        var window = PreviewWindow();
        Assert.Equal(["files"], Types(window.PageLoaded()));
        Assert.Equal(0, window.Waiting);

        Edit("t1", @"C:\w\a.md");                             // neue FilesVersion (und neue Version des Trackers)
        Advance(300);
        Assert.Equal(["files"], Types(window.Tick(true, true)));
        Advance(300);
        Assert.Empty(window.Tick(true, true));

        // Ein Hinweis bleibt für den Publisher des Hauptfensters: Das Vorschaufenster ruft TakeNotices nie.
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));
        Advance(300);
        Assert.Empty(window.Tick(true, true));
        Assert.Empty(window.LastNotices);
        Assert.Contains("banner", Types(_p.Tick(true, true)));
    }

    [Fact]
    public void Vorschaufenster_ohne_neue_FilesVersion_sendet_nichts()
    {
        Start();
        var window = PreviewWindow();
        window.PageLoaded();
        Spawn("a1");                                          // neue Version des Trackers (agents), aber keine files
        Advance(300);
        Assert.Empty(window.Tick(true, true));
        Advance(1000);
        Assert.Empty(window.Tick(true, true));
    }

    [Fact]
    public void Vorschaufenster_files_hat_eigene_Drossel()
    {
        Start();
        var window = PreviewWindow();
        window.PageLoaded();
        Edit("t1", @"C:\w\a.md");
        Assert.Empty(window.Tick(true, true));                // Drossel seit dem Handschlag noch nicht fällig
        Advance(300);
        Assert.Equal(["files"], Types(window.Tick(true, true)));
    }

    // ------------------------------------------------------------------ Agentenfenster

    /// <summary>Publisher des Agentenfensters auf demselben Tracker und derselben Uhr wie <see cref="_p"/>.</summary>
    private TrackerPublisher AgentWindow() => new(_tracker, hooksActive: true, () => _mono, PublisherScope.AgentWindow);

    /// <summary>Offene Freigabe der Hauptsitzung s1: <c>attention</c> mit <c>waiting</c> 1.</summary>
    private void AskPermission() =>
        _tracker.Apply(T.Hook("PermissionRequest", new { session_id = "s1", tool_name = "Bash", tool_input = new { command = "echo" } }));

    [Fact]
    public void Agentenfenster_Handschlag_schickt_agents_und_team()
    {
        StartWithFiles();
        ChangeTask("pending");                                // team mit einer Aufgabe
        Edit("t1", @"C:\w\a.md");                             // files gäbe es
        AskPermission();                                      // attention gäbe es
        var window = AgentWindow();

        var messages = window.PageLoaded();
        Assert.Equal(["agents", "team"], Types(messages));
        Assert.Equal(_tracker.Version, Parse(messages[0]).GetProperty("snapshot").GetProperty("version").GetInt32());
        Assert.Equal(1, Parse(messages[1]).GetProperty("sessionTasks").GetProperty("total").GetInt32());
        Assert.Equal(0, window.Waiting);
        Advance(300);
        Assert.Empty(window.Tick(true, true));                // als gesendet gemerkt; nie files, attention, session-state
    }

    [Fact]
    public void Agentenfenster_neu_geladene_Seite_schließt_die_Detailansicht()   // wie im Hauptfenster
    {
        Start();
        Spawn("a");
        var window = AgentWindow();
        window.OpenDetail("a");
        window.PageLoaded();

        Advance(600);
        Touch("a");

        Assert.Empty(OfType(window.Tick(true, true), "agent-detail"));
    }

    [Fact]
    public void Agentenfenster_nimmt_der_Hauptseite_keine_Hinweise()   // TakeNotices hat genau einen Verbraucher
    {
        Start();
        Spawn("a1");
        var window = AgentWindow();
        window.PageLoaded();
        _p.PageLoaded();
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = "s1", prompt = T.TaskNotification("a1", "failed") }));
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));
        Advance(300);

        var types = Types(window.Tick(true, true));
        Assert.Contains("agents", types);                     // die Änderung selbst kommt an
        Assert.DoesNotContain("banner", types);
        var banners = OfType(_p.Tick(true, true), "banner").Select(b => Parse(b).GetProperty("text").GetString()).ToList();
        Assert.Equal(["Agent „general-purpose“ mit Fehler beendet", "Claude ist fertig"], banners);
    }

    [Fact]
    public void Agentenfenster_ohne_attention_und_session_state()
    {
        Start();
        Spawn("a");
        var window = AgentWindow();
        window.PageLoaded();
        _p.PageLoaded();
        Assert.Single(window.OpenDetail("a"));
        Advance(600);
        Touch("a");
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));   // neues session-state (turns)
        AskPermission();

        Assert.Equal(["agents", "agent-detail"], Types(window.Tick(true, true)));
        Assert.Equal(0, window.Waiting);
        // Gegenprobe: Die Hauptseite bekommt beides.
        var main = Types(_p.Tick(true, true));
        Assert.Contains("attention", main);
        Assert.Contains("session-state", main);
        Assert.Equal(1, _p.Waiting);
    }

    [Fact]
    public void Agentenfenster_messages_nur_auf_Anfrage()   // wie das Hauptfenster
    {
        Start();
        var window = AgentWindow();
        window.PageLoaded();
        Send("a1", "Hallo", "toolu_w1");
        Advance(300);
        Assert.DoesNotContain("messages", Types(window.Tick(true, true)));
        var first = Assert.Single(window.MessagesRequested());
        Assert.Equal(("messages", 1), (TypeOf(first), Parse(first).GetProperty("items").GetArrayLength()));
        Advance(300);
        Send("a1", "Noch etwas", "toolu_w2");
        Assert.Equal(2, Parse(Assert.Single(OfType(window.Tick(true, true), "messages"))).GetProperty("items").GetArrayLength());

        Assert.DoesNotContain("messages", Types(window.PageLoaded()));   // neue Seite: Interesse weg
        Advance(300);
        Send("a1", "Dritte", "toolu_w3");
        Assert.Empty(OfType(window.Tick(true, true), "messages"));
    }

    [Fact]
    public void Agentenfenster_Reihenfolge_im_Takt()   // agents, team, messages, history, agent-detail; nie files
    {
        StartWithFiles();
        SpawnWithFiles("a");
        var window = AgentWindowWithHistory();
        window.PageLoaded();
        window.MessagesRequested();
        window.HistoryRequested();
        window.OpenDetail("a");
        Advance(600);
        Touch("a");                                           // agents und agent-detail
        Edit("t1", @"C:\w\a.md");                             // files (nur Hauptfenster)
        ChangeTask("pending");                                // team
        Send("a", "Hallo", "toolu_r1");                       // messages
        AddHistory();                                         // history
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));   // session-state, banner (nur Hauptfenster)
        AskPermission();                                      // attention (nur Hauptfenster)

        Assert.Equal(["agents", "team", "messages", "history", "agent-detail"], Types(window.Tick(true, true)));
    }

    // ------------------------------------------------------------------ Verlauf

    private readonly SessionEventLog _history = new();

    /// <summary>Publisher des Agentenfensters mit dem Verlauf <see cref="_history"/> (wie im Host: derselbe Verlauf, den
    /// das Hauptfenster füllt).</summary>
    private TrackerPublisher AgentWindowWithHistory() =>
        new(_tracker, hooksActive: true, () => _mono, PublisherScope.AgentWindow, _history);

    /// <summary>Ein neuer Eintrag im Verlauf (<c>main-done</c>): eine neue <see cref="SessionEventLog.Version"/>.</summary>
    private void AddHistory() => _history.Add([new SessionEvent(SessionEventKind.MainDone, _fake.Now)]);

    [Fact]
    public void History_nur_nach_Anfrage_und_bei_neuer_Version()   // Umfang MainWindow schickt nie history
    {
        Start();
        var window = AgentWindowWithHistory();
        Assert.DoesNotContain("history", Types(window.PageLoaded()));   // nicht im Handschlag
        AddHistory();
        Advance(300);
        Assert.DoesNotContain("history", Types(window.Tick(true, true)));   // ohne Anfrage nichts

        var first = Assert.Single(window.HistoryRequested());
        Assert.Equal(("history", 1, 1, 0), (TypeOf(first), Parse(first).GetProperty("items").GetArrayLength(),
            Parse(first).GetProperty("version").GetInt32(), Parse(first).GetProperty("dropped").GetInt32()));
        Advance(300);
        Assert.Empty(OfType(window.Tick(true, true), "history"));   // ohne neue Version nichts
        AddHistory();
        var pushed = Parse(Assert.Single(OfType(window.Tick(true, true), "history")));
        Assert.Equal((2, _history.Version), (pushed.GetProperty("items").GetArrayLength(), pushed.GetProperty("version").GetInt32()));
        Advance(300);
        Assert.Empty(OfType(window.Tick(true, true), "history"));

        // Umfang Hauptfenster: nie history, auch mit Verlauf und Anfrage.
        var main = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.MainWindow, _history);
        main.PageLoaded();
        Assert.Empty(main.HistoryRequested());
        Assert.Empty(_p.HistoryRequested());                  // Hauptfenster ohne Verlauf ebenso
        // Agentenfenster ohne Verlauf: nichts Sichtbares.
        var without = AgentWindow();
        without.PageLoaded();
        Assert.Empty(without.HistoryRequested());
        Advance(300);
        AddHistory();
        Assert.DoesNotContain("history", Types(main.Tick(true, true)));
        Assert.DoesNotContain("history", Types(_p.Tick(true, true)));
        Assert.DoesNotContain("history", Types(without.Tick(true, true)));
        Assert.Single(OfType(window.Tick(true, true), "history"));   // Gegenprobe: das Agentenfenster mit Verlauf schon
    }

    [Fact]
    public void History_nach_PageLoaded_erst_wieder_nach_Anfrage()   // neue Seite (Neuladen, Neuaufbau): Interesse weg
    {
        Start();
        var window = AgentWindowWithHistory();
        window.PageLoaded();
        AddHistory();
        Assert.Single(window.HistoryRequested());
        Advance(300);
        AddHistory();
        Assert.Single(OfType(window.Tick(true, true), "history"));

        Assert.DoesNotContain("history", Types(window.PageLoaded()));
        Advance(300);
        AddHistory();
        Assert.Empty(OfType(window.Tick(true, true), "history"));   // Interesse zurückgesetzt
        var again = Parse(Assert.Single(window.HistoryRequested()));   // die neue Seite fragt: sofort, alles
        Assert.Equal((3, _history.Version), (again.GetProperty("items").GetArrayLength(), again.GetProperty("version").GetInt32()));
        Advance(300);
        AddHistory();
        Assert.Single(OfType(window.Tick(true, true), "history"));   // danach wieder geschoben
    }

    [Fact]
    public void History_hat_eine_eigene_Drossel()   // jede Anfrage antwortet sofort und zählt zur Drossel; hält messages nicht auf
    {
        Start();
        var window = AgentWindowWithHistory();
        window.PageLoaded();
        window.MessagesRequested();                           // messages bei 0 ms
        Advance(300);
        Assert.Single(window.HistoryRequested());             // 300 ms
        Advance(100);
        Assert.Single(window.HistoryRequested());             // 400 ms: wieder sofort, auch ohne neue Version
        Advance(50);
        AddHistory();
        Send("a1", "Hallo", "toolu_h1");
        var held = Types(window.Tick(true, true));            // 450 ms: history 50 ms nach der letzten Antwort zurückgehalten
        Assert.DoesNotContain("history", held);
        Assert.Contains("messages", held);                    // eigene Drossel von messages fällig (450 ms nach 0 ms)
        Advance(200);
        Assert.Single(OfType(window.Tick(true, true), "history"));   // 650 ms: fällig (250 ms nach der Antwort bei 400 ms)
    }

    // ------------------------------------------------------------------ usage

    /// <summary>Statuszeilen-Eingabe der Hauptsitzung s1 mit der Woche bei <paramref name="percent"/> %.</summary>
    private void StatusLine(double percent, DateTimeOffset? resets = null) =>
        _tracker.Usage.ApplyStatusLine(new StatusLineReport("s1", [new RateWindow("seven_day", percent, resets ?? _fake.Now.AddDays(3))],
            1_000_000, 50_000, null, null, null, _fake.Now, HookOrigin.Own));

    private static double WeekPercent(string json) =>
        Parse(json).GetProperty("bars").GetProperty("windows")[0].GetProperty("percent").GetDouble();

    [Fact]
    public void usage_geht_bei_neuer_Version_hinaus()
    {
        Start();
        var hello = Parse(Assert.Single(OfType(_p.PageLoaded(), "usage")));   // im Handschlag, auch ohne Werte
        Assert.Equal(0, hello.GetProperty("bars").GetProperty("windows").GetArrayLength());
        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "usage"));                  // ohne neue Version nichts

        StatusLine(58);
        Assert.Equal(58, WeekPercent(Assert.Single(OfType(_p.Tick(true, true), "usage"))));
        Assert.Empty(OfType(_p.Tick(true, true), "usage"));                  // als gesendet gemerkt

        // Gedrosselt wie agents (UpdateThrottle.Default), eigene Drossel: 100 ms später zurückgehalten, dann nachgeholt.
        Advance(100);
        StatusLine(59);
        Assert.Empty(OfType(_p.Tick(true, true), "usage"));
        Advance(200);
        Assert.Equal(59, WeekPercent(Assert.Single(OfType(_p.Tick(true, true), "usage"))));

        // Nur das Hauptfenster trägt die Balken.
        var agentWindow = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.AgentWindow);
        var preview = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.PreviewWindow);
        Assert.Empty(OfType(agentWindow.PageLoaded(), "usage"));
        Assert.Empty(OfType(preview.PageLoaded(), "usage"));
        Advance(300);
        StatusLine(60);
        Assert.Empty(OfType(agentWindow.Tick(true, true), "usage"));
        Assert.Empty(OfType(preview.Tick(true, true), "usage"));
    }

    [Fact]
    public void usage_beim_Ablauf_eines_Fensters_ohne_neue_Version()
    {
        Start();
        var resets = _fake.Now.AddMinutes(10);
        StatusLine(90, resets);
        Assert.Equal(90, WeekPercent(Assert.Single(OfType(_p.PageLoaded(), "usage"))));
        Advance(300);
        Assert.Empty(OfType(_p.Tick(true, true), "usage"));

        _fake.Now = resets;                     // genau am Rücksetzpunkt gilt das Fenster noch (UsageState.Snapshot)
        _mono += TimeSpan.FromMilliseconds(300);
        Assert.Empty(OfType(_p.Tick(true, true), "usage"));

        _fake.Now = resets.AddSeconds(1);       // danach fällt es weg, ohne dass Usage.Version steigt
        _mono += TimeSpan.FromMilliseconds(300);
        var version = _tracker.Usage.Version;
        var after = Parse(Assert.Single(OfType(_p.Tick(true, true), "usage")));
        Assert.Equal(version, _tracker.Usage.Version);
        Assert.Equal(0, after.GetProperty("bars").GetProperty("windows").GetArrayLength());

        _mono += TimeSpan.FromMilliseconds(300);
        Assert.Empty(OfType(_p.Tick(true, true), "usage"));   // einmal zum Zeitpunkt, kein Takt
    }

    [Fact]   // der Kopf des abgedockten Reiters braucht die Balken auch
    public void Nutzungsfenster_bildet_nur_usage()
    {
        Start();
        AskPermission();                                      // attention gäbe es
        Edit("t1", @"C:\w\a.md");                             // files gäbe es
        StatusLine(42);
        var window = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.UsageWindow, wallClock: () => _fake.Now);
        var hello = window.PageLoaded();
        Assert.Equal(["usage"], Types(hello));
        Assert.Equal(42, WeekPercent(hello[0]));
        Assert.Equal(0, window.Waiting);
        Assert.Null(window.LastSnapshot);                     // kein Schnappschuss der Agenten

        Advance(300);
        Assert.Empty(window.Tick(true, true));                // ohne neue Version nichts
        StatusLine(43);
        Spawn("a1");                                          // neue Version des Trackers: agents nur im Hauptfenster
        Assert.Equal(["usage"], Types(window.Tick(true, true)));
        Advance(100);
        StatusLine(44);
        Assert.Empty(window.Tick(true, true));                // eigene Drossel (UpdateThrottle.Default)
        Advance(200);
        Assert.Equal(44, WeekPercent(Assert.Single(window.Tick(true, true))));

        // Hinweise bleiben für das Hauptfenster: Das Nutzungsfenster ruft TakeNotices nie.
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1" }));
        Advance(300);
        Assert.Empty(window.Tick(true, true));
        Assert.Empty(window.LastNotices);
        Assert.Contains("banner", Types(_p.Tick(true, true)));
    }

    [Fact]
    public void Nutzungsfenster_usage_beim_Ablauf_eines_Fensters()
    {
        Start();
        var resets = _fake.Now.AddMinutes(10);
        StatusLine(90, resets);
        var window = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.UsageWindow, wallClock: () => _fake.Now);
        Assert.Equal(90, WeekPercent(Assert.Single(window.PageLoaded())));
        _fake.Now = resets.AddSeconds(1);
        _mono += TimeSpan.FromMilliseconds(300);
        var after = Parse(Assert.Single(window.Tick(true, true)));
        Assert.Equal(0, after.GetProperty("bars").GetProperty("windows").GetArrayLength());
    }

    // ---- artifacts nur im Hauptfenster

    /// <summary><c>PostToolUse Artifact</c> der Hauptsitzung: ein neuer Eintrag mit eigener Kennung <paramref name="n"/>.</summary>
    private void Artifact(int n) =>
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = "s1", tool_name = "Artifact", tool_use_id = $"tu{n}",
            tool_input = new { file_path = @"C:\x\seite.html" },
            tool_response = new
            {
                url = $"https://claude.ai/artifact/AbCdEfGhIjKlMnOpQr{n:D4}", path = @"C:\x\seite.html",
                artifact_id = $"26ab2924-1111-4222-8333-{n:D12}", title = $"Seite {n}", updated = false, owned = true, version = "v1",
            },
        }));

    [Fact]
    public void Handschlag_enthaelt_artifacts()
    {
        Start();
        Artifact(1);
        var messages = _p.PageLoaded();
        Assert.Equal(["agents", "files", "team", "attention", "session-state", "usage", "artifacts"], Types(messages));
        var snapshot = Parse(Assert.Single(OfType(messages, "artifacts"))).GetProperty("snapshot");
        Assert.Equal("Seite 1", Assert.Single(snapshot.GetProperty("artifacts").EnumerateArray()).GetProperty("title").GetString());
        Assert.Equal(_tracker.ArtifactsVersion, snapshot.GetProperty("version").GetInt32());
    }

    [Fact]
    public void Publisher_sendet_artifacts_nur_ans_Hauptfenster()
    {
        Start();
        Artifact(1);
        var agentWindow = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.AgentWindow);
        var preview = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.PreviewWindow);
        var usage = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.UsageWindow, wallClock: () => _fake.Now);
        foreach (var window in new[] { agentWindow, preview, usage }) Assert.Empty(OfType(window.PageLoaded(), "artifacts"));
        Advance(300);
        Artifact(2);
        foreach (var window in new[] { agentWindow, preview, usage }) Assert.Empty(OfType(window.Tick(true, true), "artifacts"));
        Assert.Single(OfType(_p.Tick(true, true), "artifacts"));   // das Hauptfenster bekommt es
    }

    [Fact]
    public void Publisher_drosselt_artifacts()
    {
        Start(); _p.PageLoaded();
        Assert.Empty(OfType(_p.Tick(true, true), "artifacts"));            // ohne Änderung nichts
        var sent = 0;
        for (var i = 1; i <= 10; i++) { Artifact(i); sent += OfType(_p.Tick(true, true), "artifacts").Count(); Advance(100); }
        Assert.InRange(sent, 1, 4);                                        // höchstens 4 je Sekunde
        Artifact(11);                                                      // 100 ms nach dem letzten Senden: zurückgehalten
        Assert.Empty(OfType(_p.Tick(true, true), "artifacts"));
        Advance(300);
        Assert.Contains("Seite 11", Assert.Single(OfType(_p.Tick(true, true), "artifacts")));   // nichts geht verloren
        // MarkArtifactSeen ändert die Version ebenfalls (Punkt verschwindet), eigene Drossel unabhängig von agents.
        Advance(300);
        Assert.True(_tracker.MarkArtifactSeen("26ab2924-1111-4222-8333-000000000001"));
        Assert.Single(OfType(_p.Tick(true, true), "artifacts"));
    }

    // ---- Hinweisleiste „Neues Artefakt“ mit „Anzeigen“

    private static IEnumerable<JsonElement> ArtifactBanners(IReadOnlyList<string> messages) =>
        OfType(messages, "banner").Select(Parse).Where(b => b.TryGetProperty("showArtifact", out _));

    [Fact]
    public void Neues_Artefakt_meldet_ein_banner_mit_showArtifact()
    {
        Start(); _p.PageLoaded();
        _p.ArtifactsInApp = true;
        Advance(300);                                                                        // Drossel von artifacts fällig
        Artifact(1);
        var messages = _p.Tick(true, true);
        var banner = Assert.Single(ArtifactBanners(messages));
        Assert.Equal("info", banner.GetProperty("level").GetString());
        Assert.Equal("Neues Artefakt: Seite 1", banner.GetProperty("text").GetString());
        Assert.Equal(HostMessages.SessionScope, banner.GetProperty("scope").GetString());
        Assert.Equal("26ab2924-1111-4222-8333-000000000001", banner.GetProperty("showArtifact").GetString());
        Assert.Contains("artifacts", Types(messages));
        Assert.True(Array.IndexOf(Types(messages), "artifacts") < Array.IndexOf(Types(messages), "banner"));   // erst der Eintrag
        Assert.Empty(ArtifactBanners(_p.Tick(true, true)));                                 // nur einmal
        Assert.Empty(ArtifactBanners(_p.Tick(windowActive: false, notifyDone: false)));
        // Eine Änderung desselben Artefakts ist kein neues.
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = "s1", tool_name = "Artifact", tool_use_id = "tu1b", tool_input = new { file_path = @"C:\x\seite.html" },
            tool_response = new { url = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQr0001", artifact_id = "26ab2924-1111-4222-8333-000000000001", title = "Seite 1", updated = true },
        }));
        Advance(300);
        Assert.Empty(ArtifactBanners(_p.Tick(true, true)));
    }

    [Fact]
    public void Ohne_ArtifactsInApp_kein_banner_und_kein_Nachholen()
    {
        Start(); _p.PageLoaded();
        Assert.False(_p.ArtifactsInApp);                                                     // Standard aus
        Artifact(1);
        Assert.Empty(ArtifactBanners(_p.Tick(true, true)));
        _p.ArtifactsInApp = true;                                                            // später eingeschaltet
        Assert.Empty(ArtifactBanners(_p.Tick(true, true)));                                 // der alte kommt nicht nach
        Advance(300);
        Artifact(2);
        Assert.Equal("26ab2924-1111-4222-8333-000000000002",
            Assert.Single(ArtifactBanners(_p.Tick(true, true))).GetProperty("showArtifact").GetString());
        _p.ArtifactsInApp = false;
        Advance(300);
        Artifact(3);
        Assert.Empty(ArtifactBanners(_p.Tick(true, true)));
    }

    [Fact]
    public void Nur_das_Hauptfenster_holt_neue_Artefakte_ab()
    {
        Start(); _p.PageLoaded(); _p.ArtifactsInApp = true;
        var agentWindow = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.AgentWindow) { ArtifactsInApp = true };
        var preview = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.PreviewWindow) { ArtifactsInApp = true };
        var usage = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.UsageWindow, wallClock: () => _fake.Now) { ArtifactsInApp = true };
        foreach (var window in new[] { agentWindow, preview, usage }) window.PageLoaded();
        Artifact(1);
        foreach (var window in new[] { agentWindow, preview, usage }) Assert.Empty(ArtifactBanners(window.Tick(true, true)));
        Assert.Single(ArtifactBanners(_p.Tick(true, true)));                                // nichts gestohlen
    }

    [Fact]
    public void Neues_Artefakt_ohne_Titel_und_Titel_bereinigt()
    {
        Start(); _p.PageLoaded(); _p.ArtifactsInApp = true;
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = "s1", tool_name = "Artifact", tool_use_id = "tn", tool_input = new { file_path = @"C:\x\seite.html" },
            tool_response = new { url = "https://claude.ai/artifact/OhneTitelOhneTitel01", updated = false },
        }));
        var banner = Assert.Single(ArtifactBanners(_p.Tick(true, true)));
        Assert.Equal("Neues Artefakt", banner.GetProperty("text").GetString());
        Assert.Equal("https://claude.ai/artifact/OhneTitelOhneTitel01", banner.GetProperty("showArtifact").GetString());   // Schlüssel ohne artifact_id

        Assert.Equal("Neues Artefakt", HostTexts.NewArtifactBanner(null));
        Assert.Equal("Neues Artefakt", HostTexts.NewArtifactBanner(" \t\n"));
        Assert.Equal("Neues Artefakt: Zwei Zeilen", HostTexts.NewArtifactBanner("Zwei\nZeilen\u0007"));
        var longTitle = HostTexts.NewArtifactBanner(new string('a', 500));
        Assert.Equal("Neues Artefakt: ".Length + HostTexts.MaxArtifactTitle, longTitle.Length);
        Assert.EndsWith("…", longTitle, StringComparison.Ordinal);
    }

    // ---- Hinweisleiste „Als Aufgabe behalten“ zu Claudes eigenen Planungen

    private static IEnumerable<JsonElement> CronBanners(IReadOnlyList<string> messages) =>
        OfType(messages, "banner").Select(Parse).Where(b => b.TryGetProperty("actions", out _));

    private static object PlannedCron(string id, string schedule = "0 */4 * * *",
                                      string prompt = "Prüfe die Mails und fasse sie zusammen, bitte ausführlich.") =>
        new { id, prompt, recurring = true, schedule };

    private void StopWithCrons(params object[] crons) =>
        _tracker.Apply(T.Hook("Stop", new { session_id = "s1", session_crons = crons }));

    [Fact]
    public void Takt_im_banner_ist_gekuerzt_und_ohne_Steuerzeichen()
    {
        Start(); _p.PageLoaded();
        StopWithCrons(PlannedCron("c1", "0," + string.Concat(Enumerable.Repeat("0,", 5000)) + "0\t*/4\n\u0085* * *", "Zähle bis drei."));
        var text = Assert.Single(CronBanners(_p.Tick(true, true))).GetProperty("text").GetString()!;
        Assert.StartsWith("Claude plant „Zähle bis drei.“ Cron 0,0,0", text);
        Assert.Contains("…", text);
        Assert.True(text.Length < 150, text.Length.ToString());
        Assert.DoesNotContain(text, c => char.IsControl(c));
    }

    [Fact]
    public void Claudes_Planung_meldet_ein_banner_mit_Aktion()
    {
        Start(); _p.PageLoaded();
        StopWithCrons(PlannedCron("c1"));
        var messages = _p.Tick(true, true);
        var banner = Assert.Single(CronBanners(messages));
        Assert.Equal("info", banner.GetProperty("level").GetString());
        Assert.Equal("Claude plant „Prüfe die Mails und fasse sie zusammen,…“ alle 4 Stunden ab 00:00 (nur in dieser Sitzung)",
                     banner.GetProperty("text").GetString());                        // Takt aus Describe()
        Assert.Equal(HostMessages.SessionScope, banner.GetProperty("scope").GetString());
        Assert.False(banner.TryGetProperty("showArtifact", out _));
        var action = Assert.Single(banner.GetProperty("actions").EnumerateArray().ToList());
        Assert.Equal(BannerActions.KeepCron, action.GetProperty("id").GetString());
        Assert.Equal("keep-cron", BannerActions.KeepCron);
        Assert.Equal("Als Aufgabe behalten", action.GetProperty("label").GetString());
        var data = action.GetProperty("data").GetString()!;
        Assert.Matches(@"^[A-Za-z0-9_-]{1,40}\z", data);                             // Kennung des Hosts, nie Claudes Daten
        Assert.Equal(new SessionCron("c1", "0 */4 * * *", true, "Prüfe die Mails und fasse sie zusammen, bitte ausführlich."),
                     _p.OfferedCron(data));
        Assert.True(Array.IndexOf(Types(messages), "session-state") < Array.IndexOf(Types(messages), "banner"));
        Assert.Empty(CronBanners(_p.Tick(true, true)));                               // nur einmal
        // Auch im Hintergrund und ohne notifications.done; dieselbe Kennung nicht noch einmal, eine neue schon.
        StopWithCrons(PlannedCron("c1"), PlannedCron("c2", "*/5 * * * *", "Zähle bis drei."));
        var second = Assert.Single(CronBanners(_p.Tick(windowActive: false, notifyDone: false)));
        Assert.Equal("Claude plant „Zähle bis drei.“ Cron */5 * * * * (nur in dieser Sitzung)", second.GetProperty("text").GetString());
        var data2 = Assert.Single(second.GetProperty("actions").EnumerateArray().ToList()).GetProperty("data").GetString()!;
        Assert.NotEqual(data, data2);
        Assert.Equal("c2", _p.OfferedCron(data2)!.Id);
        Assert.Equal("c1", _p.OfferedCron(data)!.Id);                                // die frühere bleibt auflösbar
        Assert.Null(_p.OfferedCron("cron-999"));
        Assert.Null(_p.OfferedCron(""));
    }

    [Fact]
    public void Ohne_OfferKeepCron_kein_banner_und_kein_Nachholen()
    {
        Start(); _p.PageLoaded();
        Assert.True(_p.OfferKeepCron);                                                 // Standard: anbieten
        _p.OfferKeepCron = false;                                                      // ohne Orte der Aufgaben (Host)
        StopWithCrons(PlannedCron("c1"));
        Assert.Empty(CronBanners(_p.Tick(true, true)));
        _p.OfferKeepCron = true;
        Assert.Empty(CronBanners(_p.Tick(true, true)));                               // abgeholt, kommt nicht nach
        StopWithCrons(PlannedCron("c1"), PlannedCron("c2"));
        var banner = Assert.Single(CronBanners(_p.Tick(true, true)));
        var data = Assert.Single(banner.GetProperty("actions").EnumerateArray().ToList()).GetProperty("data").GetString()!;
        Assert.Equal("c2", _p.OfferedCron(data)!.Id);
    }

    [Fact]
    public void Nur_das_Hauptfenster_holt_Planungen_ab()
    {
        Start(); _p.PageLoaded();
        var agentWindow = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.AgentWindow);
        var preview = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.PreviewWindow);
        var usage = new TrackerPublisher(_tracker, hooksActive: true, () => _mono, PublisherScope.UsageWindow, wallClock: () => _fake.Now);
        foreach (var window in new[] { agentWindow, preview, usage }) window.PageLoaded();
        StopWithCrons(PlannedCron("c1"));
        foreach (var window in new[] { agentWindow, preview, usage }) Assert.Empty(CronBanners(window.Tick(true, true)));
        Assert.Single(CronBanners(_p.Tick(true, true)));                              // nichts gestohlen
        Assert.Empty(CronBanners(_p.PageLoaded()));                                   // der Handschlag holt nichts ab
    }

    [Fact]
    public void Gemerkt_werden_hoechstens_die_neuesten_Planungen()
    {
        Start(); _p.PageLoaded();
        var keys = new List<string>();
        for (var i = 0; i < TrackerPublisher.MaxOfferedCrons + 5; i++)
        {
            StopWithCrons(PlannedCron($"c{i}"));
            var banner = Assert.Single(CronBanners(_p.Tick(true, true)));
            keys.Add(Assert.Single(banner.GetProperty("actions").EnumerateArray().ToList()).GetProperty("data").GetString()!);
        }
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        for (var i = 0; i < 5; i++) Assert.Null(_p.OfferedCron(keys[i]));             // die ältesten sind vergessen
        for (var i = 5; i < keys.Count; i++) Assert.Equal($"c{i}", _p.OfferedCron(keys[i])!.Id);
    }

    [Fact]
    public void Tracker_Optionen_aus_der_Konfiguration()
    {
        var options = TrackerOptions.FromConfig(CockpitConfig.Default with { WorkflowIdleSeconds = 90, SkipAgentTypes = ["a", "B"] });
        Assert.Equal(TimeSpan.FromSeconds(90), options.WorkflowIdle);
        Assert.True(options.SkipAgentTypes.Contains("b"));
        Assert.True(options.SkipAgentTypes.Contains("A"));
        Assert.False(options.SkipAgentTypes.Contains("statusline-setup"));

        var standard = TrackerOptions.FromConfig(CockpitConfig.Default);
        Assert.Equal(TimeSpan.FromSeconds(60), standard.WorkflowIdle);
        Assert.Contains("statusline-setup", standard.SkipAgentTypes);
        Assert.Equal(new TrackerOptions().WorkflowScanInterval, standard.WorkflowScanInterval);
        Assert.Equal(new TrackerOptions().TranscriptSearch, standard.TranscriptSearch);
    }
}

/// <summary>DetailFollower allein (Vertrag im Kopf von DetailFollower.cs): erneutes Öffnen derselben Kennung sendet
/// sofort, ein im Snapshot fehlender Agent erst, wenn er erscheint.</summary>
public sealed class DetailFollowerTests : IDisposable
{
    private readonly FakeClock _fake = new();
    private TimeSpan _mono = TimeSpan.Zero;
    private readonly AgentTracker _tracker;
    private readonly DetailFollower _follower;
    private int _cwd;

    public DetailFollowerTests()
    {
        _tracker = new AgentTracker(clock: () => _fake.Now);
        _follower = new DetailFollower(_tracker, () => _mono);
        _tracker.Apply(T.Hook("SessionStart", new { session_id = "s1", source = "startup" }));
    }

    public void Dispose() => _tracker.Dispose();

    private void Spawn(string id) =>
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = "s1", agent_id = id, agent_type = "general-purpose" }));

    private void Touch(string id) =>
        _tracker.Apply(T.Hook("PostToolUse", new { session_id = "s1", agent_id = id, tool_name = "Bash", cwd = $@"C:\w{++_cwd}" }));

    private void Advance(int milliseconds)
    {
        _mono += TimeSpan.FromMilliseconds(milliseconds);
        _fake.Advance(milliseconds / 1000.0);
    }

    private IReadOnlyList<AgentSummary> Agents() => _tracker.Snapshot().Agents;

    /// <summary>(Kennung, Kennung im Detail oder null, Version im Detail oder null) eines agent-detail.</summary>
    private static (string? Id, string? DetailId, int? Version) Read(string? json)
    {
        Assert.NotNull(json);
        var root = JsonDocument.Parse(json).RootElement;
        Assert.Equal("agent-detail", root.GetProperty("type").GetString());
        var detail = root.GetProperty("detail");
        if (detail.ValueKind == JsonValueKind.Null) return (root.GetProperty("id").GetString(), null, null);
        var summary = detail.GetProperty("summary");
        return (root.GetProperty("id").GetString(), summary.GetProperty("id").GetString(), summary.GetProperty("version").GetInt32());
    }

    [Fact]
    public void Erneutes_Öffnen_derselben_Kennung_sendet_sofort()
    {
        Spawn("a");
        var version = _tracker.GetDetail("a")!.Summary.Version;
        Assert.Equal(("a", "a", version), Read(_follower.Open("a")));

        Advance(400);                                          // gleiche Version, keine 500 ms seit dem ersten Senden
        Assert.Equal(("a", "a", version), Read(_follower.Open("a")));
        Assert.Equal("a", _follower.OpenId);

        // Der Mindestabstand zählt ab dem erneuten Öffnen: 600 ms nach dem ersten, 200 ms nach dem zweiten noch nichts …
        Touch("a");
        Advance(200);
        Assert.Null(_follower.Update(Agents()));
        // … nach 500 ms die neue Fassung (zurückgehalten, ohne neuen Snapshot).
        Advance(300);
        var (_, _, newer) = Read(_follower.Update(null));
        Assert.True(newer > version);
        Assert.Null(_follower.Update(Agents()));               // gleiche Version: nichts mehr
    }

    [Fact]
    public void Fehlender_Agent_kommt_erst_mit_seinem_Erscheinen_im_Snapshot()
    {
        Assert.Equal(("x", null, null), Read(_follower.Open("x")));   // noch unbekannt: detail null

        Spawn("y");                                            // Snapshot ohne x: nichts, auch nach 500 ms
        Advance(600);
        Assert.Null(_follower.Update(Agents()));
        Assert.Null(_follower.Update(null));

        Spawn("x");                                            // erscheint: erste gesehene Version gilt als neu
        var (id, detailId, version) = Read(_follower.Update(Agents()));
        Assert.Equal(("x", "x"), (id, detailId));
        Assert.Equal(_tracker.GetDetail("x")!.Summary.Version, version);
        Advance(600);
        Assert.Null(_follower.Update(Agents()));               // danach nur bei neuer Version
    }

    [Fact]
    public void Früh_erscheinender_Agent_kommt_nach_dem_Mindestabstand()
    {
        Assert.Equal(("x", null, null), Read(_follower.Open("x")));
        Advance(100);
        Spawn("x");
        Assert.Null(_follower.Update(Agents()));               // 100 ms nach dem Öffnen: zurückgehalten
        Advance(400);
        Assert.Equal("x", Read(_follower.Update(null)).DetailId);   // ohne neuen Snapshot nachgeliefert
    }
}
