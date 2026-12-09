// AgentCallerTests.cs – Aufrufer, Nachrichtenzahl und gestarteter Agent im Vertrag des AgentTracker: AgentSummary.CallerId (normalisierte, kanonische Kennung des Aufrufers;
//                       null = Hauptsitzung), AgentSummary.MessageCount (Einträge der Runden, dieselbe Zahl wie „Nachrichten
//                       (n)“, auch bei mehr als 500 Runden), AgentEntryDto.SpawnedId (Agent zur tool_use_id eines Agent-
//                       bzw. Task-Schritts), MessageLog.CountFor gegen RoundsFor, neue Version des Aufrufers, sobald ein
//                       Kind seinem Aufruf zugeordnet ist, Aufrufer über eine zweite Kennung
//                       und die Berichtigung eines geratenen Aufrufers über die .meta.json.
// Stand: 2026-11-26
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Messages;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentCallerTests : TrackerTestBase
{
    // Kennungen wie gemessen
    private const string A = "a55a9daf21f07db6b";
    private const string B = "a4edc9b605a7d98fe";
    private const string C = "a6e16b065831c4550";
    private const string D = "a0c8ad2a7bc13cfd0";
    private const string Delta = "adelta-8967e2a3598fab50";
    private const string DeltaChild = "aed4c3355f21c6a83";

    /// <summary>Gemeinsamer Kopf eines Hooks der Sitzung <see cref="TrackerTestBase.Session"/>; mit
    /// <paramref name="callerId"/> (roh, wie übergeben) auch <c>agent_id</c> und <c>agent_type</c>.</summary>
    private Dictionary<string, object?> Head(string? callerId, string? callerType)
    {
        var d = new Dictionary<string, object?> { ["session_id"] = Session, ["transcript_path"] = _main };
        if (callerId is not null)
        {
            d["agent_id"] = callerId;
            d["agent_type"] = callerType ?? "general-purpose";
        }
        return d;
    }

    /// <summary><c>PreToolUse</c> Agent des Aufrufers (<paramref name="callerId"/> null = Hauptsitzung).</summary>
    private void Pre(string? callerId, string toolUseId, string prompt, string description = "Kind", bool background = false,
                     string? callerType = null)
    {
        var input = new Dictionary<string, object?> { ["description"] = description, ["prompt"] = prompt, ["subagent_type"] = "general-purpose" };
        if (background) input["run_in_background"] = true;
        var payload = Head(callerId, callerType);
        payload["tool_name"] = "Agent";
        payload["tool_use_id"] = toolUseId;
        payload["tool_input"] = input;
        _tracker.Apply(T.Hook("PreToolUse", payload));
    }

    /// <summary><c>PostToolUse</c> Agent des Aufrufers mit <c>tool_response.agentId</c> = <paramref name="childId"/> und
    /// <paramref name="status"/> (<c>async_launched</c> üblich, auch ohne <c>run_in_background</c>; <c>completed</c> am Ende
    /// eines Vordergrund-Agenten).</summary>
    private void Post(string? callerId, string toolUseId, string childId, string prompt, string status = "async_launched",
                      string description = "Kind", string? callerType = null)
    {
        var payload = Head(callerId, callerType);
        payload["tool_name"] = "Agent";
        payload["tool_use_id"] = toolUseId;
        payload["tool_input"] = new { description, prompt, subagent_type = "general-purpose" };
        payload["tool_response"] = status == "async_launched"
            ? new { isAsync = true, status, agentId = childId, description, prompt }
            : (object)new { status, agentId = childId, agentType = "general-purpose" };
        _tracker.Apply(T.Hook("PostToolUse", payload));
    }

    private void SubagentStart(string id, string type = "general-purpose") =>
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = id, agent_type = type }));

    private void SubagentStop(string id, string message, string type = "general-purpose") =>
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = Session, transcript_path = _main, agent_id = id, agent_type = type, last_assistant_message = message,
        }));

    /// <summary>Kind in der gemessenen Reihenfolge: <c>PreToolUse</c> des Aufrufers, <c>SubagentStart</c> des Kindes,
    /// <c>PostToolUse</c> <c>async_launched</c>.</summary>
    private void Launch(string? callerId, string childId, string toolUseId)
    {
        var prompt = $"Auftrag für {childId}.";
        Pre(callerId, toolUseId, prompt);
        SubagentStart(childId);
        Post(callerId, toolUseId, childId, prompt);
    }

    private void PollLater()
    {
        _clock.Advance(1);
        _tracker.Poll();
    }

    /// <summary>Schreibt die <c>.meta.json</c> neben das Protokoll des Agenten (wie <c>AgentDataTests.WriteMeta</c>).</summary>
    private void WriteMeta(string id, string json)
    {
        var path = AgentMeta.MetaPathFor(SubagentPath(id));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    /// <summary>Agent-Aufruf im Protokoll des Aufrufers (<c>tool_use</c> mit Namen „Agent“).</summary>
    private static string AgentToolLine(string messageId, string toolUseId, string prompt, string name = "Agent") =>
        T.AssistantTool(messageId, toolUseId, name, new { description = "Kind", prompt, subagent_type = "general-purpose" });

    private List<AgentEntryDto> AgentSteps(string id) => _tracker.GetDetail(id)!.Entries.Where(e => e.Tool == "Agent").ToList();

    private int RoundItems(string id) => _tracker.GetDetail(id)!.Rounds.Sum(r => r.Items.Count);

    // ------------------------------------------------------------------ Aufrufer (CallerId)

    [Fact]
    public void Aufrufer_der_Hauptsitzung_ist_null()
    {
        Start(Session);
        Async(A);                               // PostToolUse ohne agent_id
        Launch(null, B, "toolu_b");             // Pre → SubagentStart → Post, alle ohne agent_id
        Assert.Null(Summary(A).CallerId);
        Assert.Null(Summary(B).CallerId);
    }

    [Fact]
    public void Subagent_eines_Subagenten_nennt_seinen_Aufrufer()
    {
        Start(Session);
        Async("a1");
        Launch("agent-a1", "b1", "toolu_b1");   // agent_id mit Präfix → normalisiert
        Assert.Equal("a1", Summary("b1").CallerId);
        Assert.Null(Summary("a1").CallerId);
    }

    [Fact]
    public void Kette_über_vier_Ebenen()
    {
        Start(Session);
        Async(A, toolUseId: "toolu_a");
        Launch(A, B, "toolu_b");                // agent_id roh wie gemessen
        Launch(B, C, "toolu_c");
        Launch(C, D, "toolu_d");
        Assert.Equal(new string?[] { null, A, B, C }, new[] { A, B, C, D }.Select(id => Summary(id).CallerId));
    }

    [Fact]
    public void Subagent_eines_Teammates_nennt_den_Teammate()
    {
        Start(Session);
        Teammate(Delta, "delta", "blue");
        const string prompt = "Antworte nur mit kind.";
        Pre(Delta, "toolu_k", prompt, "kind-von-delta", callerType: "delta");
        SubagentStart(DeltaChild);
        Assert.Null(Summary(DeltaChild).CallerId);   // noch ohne Zuordnung zum Aufruf
        // Meta-Weg: toolUseId der .meta.json = tool_use_id des Aufrufs (Vordergrund-Agent)
        WriteMeta(DeltaChild, """{"agentType":"general-purpose","description":"kind-von-delta","spawnDepth":1,"toolUseId":"toolu_k"}""");
        PollLater();
        Assert.Equal(Summary(Delta).Id, Summary(DeltaChild).CallerId);   // Kennung des Teammates im Snapshot
        // Ende des Vordergrund-Agenten: PostToolUse completed ändert nichts mehr
        Post(Delta, "toolu_k", DeltaChild, prompt, status: "completed", callerType: "delta");
        Assert.Equal(Delta, Summary(DeltaChild).CallerId);
        Assert.Null(Summary(Delta).CallerId);         // der Teammate selbst kommt aus der Hauptsitzung
    }

    [Fact]
    public void Hintergrund_Agent_nennt_seinen_Aufrufer()
    {
        Start(Session);
        Async(A, toolUseId: "toolu_a");
        Pre(A, "toolu_h", "Kind im Hintergrund.", background: true);
        SubagentStart(B);
        Post(A, "toolu_h", B, "Kind im Hintergrund.");
        Assert.Equal((A, true), (Summary(B).CallerId, Summary(B).Background));
        // andere Reihenfolge: das PostToolUse legt das Kind an, das SubagentStart kommt danach
        Post(A, "toolu_h2", C, "Zweites Kind.");
        SubagentStart(C);
        Assert.Equal((A, true), (Summary(C).CallerId, Summary(C).Background));
    }

    [Fact]
    public void Aufrufer_nie_der_Agent_selbst()
    {
        Start(Session);
        Post("agent-" + B, "toolu_s1", B, "Selbst.");   // eigene agent_id im Aufruf (Hook-Weg)
        Assert.Null(Summary(B).CallerId);
        // Meta-Weg: der gemerkte Aufruf mit genau dieser tool_use_id nennt den Agenten selbst als Aufrufer
        Pre(C, "toolu_s2", "Auch selbst.");
        SubagentStart(C);
        WriteMeta(C, """{"agentType":"general-purpose","toolUseId":"toolu_s2"}""");
        PollLater();
        Assert.Null(Summary(C).CallerId);
    }

    [Fact]
    public void Aufrufer_über_eine_zweite_Kennung_ist_die_Kennung_im_Snapshot()
    {
        Start(Session);
        Async("a1");
        // Zweite Kennung „x9“ für denselben Agenten: dasselbe Protokoll, schon bekannt (Alias in _byId)
        _tracker.Apply(T.Hook("SubagentStart", new
        {
            session_id = Session, transcript_path = _main, agent_id = "x9", agent_type = "Explore",
            agent_transcript_path = SubagentPath("a1"),
        }));
        Assert.DoesNotContain(_tracker.Snapshot().Agents, a => a.Id == "x9");
        Launch("x9", "c1", "toolu_c1");
        Assert.Equal("a1", Summary("c1").CallerId);
    }

    [Fact]
    public void Meta_berichtigt_einen_geratenen_Aufrufer()
    {
        Start(Session);
        Async(A, toolUseId: "toolu_a");
        Async(B, "Suche B", toolUseId: "toolu_bb");
        const string prompt = "Gleicher Auftrag.\nGenau.";
        Pre(A, "toolu_1", prompt);              // zwei Aufrufe mit gleichem Anfang, verschiedene Aufrufer
        Pre(B, "toolu_2", prompt);
        SubagentStart(C);
        T.Append(SubagentPath(C), T.UserText(prompt));
        PollLater();
        Assert.Equal(A, Summary(C).CallerId);   // geraten über den Auftrag: der erste offene Aufruf
        var (versionA, versionB) = (Summary(A).Version, Summary(B).Version);
        WriteMeta(C, """{"agentType":"general-purpose","toolUseId":"toolu_2"}""");
        PollLater();
        Assert.Equal(B, Summary(C).CallerId);   // die tool_use_id ist eindeutig: der Aufruf von B
        Assert.True(Summary(A).Version > versionA);
        Assert.True(Summary(B).Version > versionB);
    }

    [Fact]
    public void PostToolUse_berichtigt_einen_geratenen_Aufrufer()   // agentId der Antwort ist genau
    {
        Start(Session);
        Async(A, toolUseId: "toolu_a");
        Async(B, "Suche B", toolUseId: "toolu_bb");
        const string prompt = "Gleicher Auftrag.\nGenau.";
        Pre(A, "toolu_1", prompt);
        Pre(B, "toolu_2", prompt);
        SubagentStart(C);
        T.Append(SubagentPath(C), T.UserText(prompt));
        PollLater();
        Assert.Equal(A, Summary(C).CallerId);   // geraten über den Auftrag
        Post(B, "toolu_2", C, prompt, status: "completed");
        Assert.Equal(B, Summary(C).CallerId);
    }

    // ------------------------------------------------------------------ Gestarteter Agent (SpawnedId)

    [Fact]
    public void Agent_Schritt_nennt_den_gestarteten_Agenten()
    {
        Start(Session);
        Async(A, toolUseId: "toolu_a");
        T.Append(SubagentPath(A),
            T.UserText("Erledige Suche A.\nDetails."),
            AgentToolLine("msg_1", "toolu_b", "Auftrag für b."),
            T.AssistantTool("msg_2", "toolu_r", "Bash", new { command = "git status" }),
            AgentToolLine("msg_3", "toolu_t", "Auftrag für c.", name: "Task"));   // alter Name des Werkzeugs
        PollLater();
        Assert.Null(AgentSteps(A).Single().SpawnedId);   // vor dem SubagentStart von b
        Pre(A, "toolu_b", "Auftrag für b.");
        SubagentStart(B);
        Assert.Null(AgentSteps(A).Single().SpawnedId);   // ohne tool_use_id keine Zuordnung
        Post(A, "toolu_b", B, "Auftrag für b.");
        Assert.Equal(B, AgentSteps(A).Single().SpawnedId);

        Post(A, "toolu_t", C, "Auftrag für c.");
        var entries = _tracker.GetDetail(A)!.Entries;
        Assert.Equal(C, entries.Single(e => e.Tool == "Task").SpawnedId);
        // Nur Agent-Aufrufe: ein anderes Werkzeug bekommt nie eine Kennung, auch bei gleicher tool_use_id
        Post(A, "toolu_r", D, "Künstlich.");
        Assert.Null(_tracker.GetDetail(A)!.Entries.Single(e => e.Tool == "Bash").SpawnedId);
        Assert.All(_tracker.GetDetail(B)!.Entries, e => Assert.Null(e.SpawnedId));
    }

    [Fact]
    public void Bekannt_werdendes_Kind_erhöht_die_Version_des_Aufrufers()   // sonst schickt DetailFollower nichts
    {
        Start(Session);
        Async(A, toolUseId: "toolu_a");
        // Hook-Weg: Vordergrund-Agent b, sein ▶ (geraten über den Auftrag) und sein ◀ sind schon da; die tool_use_id
        // kommt erst mit dem PostToolUse completed am Ende
        T.Append(SubagentPath(A), AgentToolLine("msg_1", "toolu_b", "Prüfe B.\nGenau."));
        Pre(A, "toolu_b", "Prüfe B.\nGenau.");
        SubagentStart(B);
        T.Append(SubagentPath(B), T.UserText("Prüfe B.\nGenau."));
        PollLater();
        Assert.Equal(A, Summary(B).CallerId);
        SubagentStop(B, "Ergebnis B");
        Assert.Null(AgentSteps(A)[0].SpawnedId);
        var version = Summary(A).Version;
        Post(A, "toolu_b", B, "Prüfe B.\nGenau.", status: "completed");
        Assert.Equal(B, AgentSteps(A)[0].SpawnedId);
        Assert.True(Summary(A).Version > version);

        // Meta-Weg: Kind c, Aufrufer schon geraten; die tool_use_id kommt allein aus der .meta.json (Poll)
        T.Append(SubagentPath(A), AgentToolLine("msg_2", "toolu_c", "Prüfe C.\nGenau."));
        Pre(A, "toolu_c", "Prüfe C.\nGenau.");
        SubagentStart(C);
        T.Append(SubagentPath(C), T.UserText("Prüfe C.\nGenau."));
        PollLater();
        Assert.Equal(A, Summary(C).CallerId);
        Assert.Null(AgentSteps(A)[1].SpawnedId);
        version = Summary(A).Version;
        var trackerVersion = _tracker.Version;
        WriteMeta(C, """{"agentType":"general-purpose","spawnDepth":2,"toolUseId":"toolu_c"}""");
        PollLater();
        Assert.Equal(C, AgentSteps(A)[1].SpawnedId);
        Assert.True(Summary(A).Version > version);
        Assert.True(_tracker.Version > trackerVersion);   // sonst ginge kein neuer Snapshot hinaus
    }

    // ------------------------------------------------------------------ Zahl der Nachrichten (MessageCount)

    [Fact]
    public void Zahl_der_Nachrichten_gleich_den_Einträgen_der_Runden()   // dieselbe Zahl wie „Nachrichten (n)“
    {
        Start(Session);
        Async("a1");                                                    // Auftrag
        SubagentStop("a1", "Ergebnis 1", "Explore");                    // Ergebnis
        Teammate("aalpha-1", "alpha", "blue");                          // Auftrag
        Teammate("abeta-1", "beta", "green");                           // Auftrag
        _tracker.Apply(T.Send("PreToolUse", "alpha", "Bitte X", toolUseId: "toolu_m1"));   // Zustellung an alpha
        _tracker.Apply(T.Send("PreToolUse", "beta", "Hallo beta", summary: "Gruß", agentId: "aalpha-1", agentType: "alpha",
            toolUseId: "toolu_u1"));                                    // Nachricht von alpha an beta
        SubagentStart("f1");                                            // ohne Aufruf und Protokoll: keine Nachricht

        Assert.Equal((2, 3, 2, 0), (Summary("a1").MessageCount, Summary("aalpha-1").MessageCount,
            Summary("abeta-1").MessageCount, Summary("f1").MessageCount));
        Assert.All(new[] { "a1", "aalpha-1", "abeta-1", "f1" }, id => Assert.Equal(RoundItems(id), Summary(id).MessageCount));
        Assert.Equal(RoundItems("a1"), _tracker.GetDetail("a1")!.Summary.MessageCount);
    }

    [Fact]
    public void Zahl_der_Nachrichten_bei_mehr_als_500_Runden()   // wie die gekürzten Runden der Detailansicht
    {
        Start(Session);
        Async("a1");
        for (var i = 1; i <= 501; i++)
        {
            _clock.Advance(1);
            SubagentStop("a1", $"Ergebnis {i}", "Explore");
            _clock.Advance(1);
            SubagentStart("a1", "Explore");
        }
        var rounds = _tracker.GetDetail("a1")!.Rounds;
        Assert.Equal(3, rounds[0].Number);                              // Runden 1 und 2 sind weggefallen
        Assert.Equal(rounds.Sum(r => r.Items.Count), Summary("a1").MessageCount);
        Assert.Equal(499, Summary("a1").MessageCount);                  // Ergebnis 3 … 501; Auftrag, Ergebnis 1 und Ergebnis 2 nur in der Zeitleiste
    }

    [Fact]
    public void CountFor_gleich_RoundsFor()   // Zähler je Kennung, auch nach dem Wegfall alter Einträge
    {
        var t0 = new DateTimeOffset(2026, 10, 29, 10, 0, 0, TimeSpan.Zero);
        MessagePartyDto main = new("main", "Haupt", null), a1 = new("a1", "eins", null), a2 = new("a2", "zwei", null);
        var log = new MessageLog(maxEntries: 6);
        var inputs = new List<MessageInput>
        {
            new("briefing", main, a1, null, "Auftrag", t0, null, false, true, "a1", 1, null, "s0", null),          // frühere Sitzung
            new("result", a1, main, null, "Ergebnis", t0.AddSeconds(10), null, false, true, "a1", 1, null, "s0", null),
            new("follow-up", main, a1, null, "Noch was", t0.AddSeconds(20), null, true, true, "a1", 2, null, "s1", null),
            new("team", a1, a2, "Gruß", "Hallo", t0.AddSeconds(25), null, false, true, null, null, null, "s1", null),   // nur To/From
            new("briefing", a1, a2, null, "Tu B", t0.AddSeconds(30), null, false, true, "a2", 1, null, "s1", null),     // a1 ruft a2
            new("result", a2, a1, null, "B fertig", t0.AddSeconds(40), null, false, false, "a2", 1, null, "s1", null),  // nicht in der Zeitleiste
            new("control", a2, main, null, "Ja", t0.AddSeconds(45), "shutdown-approved", false, true, null, null, null, "s1", null),
            new("team", a1, a1, null, "Selbst", t0.AddSeconds(50), null, false, true, "a1", 0, null, "s1", null),     // dreimal a1: einmal
            new("follow-up", main, a1, null, "Doppelt", t0.AddSeconds(55), null, true, true, "a1", 3, null, "s1", "d1"),
            new("follow-up", main, a1, null, "Doppelt", t0.AddSeconds(56), null, true, true, "a1", 3, null, "s1", "d1"), // Doppelter
            new("result", a1, main, null, "Ende", t0.AddSeconds(60), null, false, true, "a1", 3, null, "s1", null),
        };
        IReadOnlyList<RoundSpan>[] spanSets =
        [
            [],
            [new RoundSpan(1, t0, t0.AddSeconds(15)), new RoundSpan(2, t0.AddSeconds(18), t0.AddSeconds(35))],
            [new RoundSpan(3, t0.AddSeconds(52), null)],   // gekürzte Spannen (nur die letzte, wie nach MaxRounds)
        ];
        foreach (var input in inputs)
        {
            log.Add(input);
            foreach (var id in new[] { "a1", "a2", "main", "x" })
                foreach (var spans in spanSets)
                    foreach (var session in new[] { "s1", "s0", null })
                        Assert.Equal(log.RoundsFor(id, spans, session).Sum(r => r.Items.Count), log.CountFor(id));
        }
        // Es leben die letzten sechs (der Doppelte zählt nicht): Tu B, B fertig, Ja, Selbst, Doppelt, Ende
        Assert.Equal((5, 3, 3, 0), (log.CountFor("a1"), log.CountFor("a2"), log.CountFor("main"), log.CountFor("x")));
        Assert.Equal(0, log.CountFor(null!));
    }
}
