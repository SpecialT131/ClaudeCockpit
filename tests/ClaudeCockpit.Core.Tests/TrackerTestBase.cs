// TrackerTestBase.cs
// Stand: 2026-10-27
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Tests;

public abstract class TrackerTestBase : IDisposable
{
    /// <summary>Hauptsitzung der Tests; ihr Protokoll ist <see cref="_main"/>.</summary>
    protected const string Session = "sess-1";
    /// <summary>Zweite Sitzung (etwa nach <c>/clear</c>); ihr Protokoll ist <see cref="_main2"/>.</summary>
    protected const string Session2 = "sess-2";

    // Namen wie in AgentTrackerTests, damit die Testtexte des Plans unverändert passen. TempDir und FakeClock sind
    // internal, deshalb private protected (xUnit verlangt öffentliche Testklassen und damit eine öffentliche Basis).
    private protected readonly TempDir _tmp = new();
    private protected readonly FakeClock _clock = new();
    /// <summary>Schein für Claudes Team- und Aufgabendateien; als Feldinitialisierer schon da, wenn der Konstruktor
    /// den Tracker baut.</summary>
    private protected readonly FakeTeamFiles _files = new();
    /// <summary>Alle Protokollzeilen des Trackers in ihrer Reihenfolge.</summary>
    protected readonly List<string> _log = [];
    protected readonly AgentTracker _tracker;
    /// <summary><c>&lt;tmp&gt;\projects\demo\sess-1.jsonl</c> mit einer Zeile.</summary>
    protected readonly string _main;
    /// <summary><c>&lt;tmp&gt;\projects\demo\sess-2.jsonl</c> mit einer Zeile.</summary>
    protected readonly string _main2;

    /// <param name="options">Optionen des Trackers; Standard: <c>WorkflowIdle</c> = 10 s, sonst die Standardwerte.</param>
    protected TrackerTestBase(TrackerOptions? options = null)
    {
        _tracker = new AgentTracker(options ?? new TrackerOptions { WorkflowIdle = TimeSpan.FromSeconds(10) },
                                    () => _clock.Now, _log.Add, teamFiles: _files);
        _main = MainTranscript(Session);
        _main2 = MainTranscript(Session2);
        T.Append(_main, T.UserText("Hauptsitzung"));
        T.Append(_main2, T.UserText("Hauptsitzung nach /clear"));
    }

    public virtual void Dispose()
    {
        _tracker.Dispose();
        _tmp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Hauptprotokoll einer Sitzung: <c>&lt;tmp&gt;\projects\demo\&lt;session&gt;.jsonl</c>.</summary>
    protected string MainTranscript(string session) => _tmp.Combine("projects", "demo", session + ".jsonl");

    /// <summary>Protokoll eines Subagenten der Sitzung <see cref="Session"/>:
    /// <c>&lt;tmp&gt;\projects\demo\sess-1\subagents\agent-&lt;id&gt;.jsonl</c>.</summary>
    protected string SubagentPath(string id) => _tmp.Combine("projects", "demo", Session, "subagents", $"agent-{id}.jsonl");

    /// <summary>Kann die Datei ohne Freigabe geöffnet werden? Nur dann hält der Tracker keinen Strom mehr darauf
    /// (Tailer zu).</summary>
    protected static bool IsClosed(string path)
    {
        try
        {
            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary><c>SessionStart</c> mit <c>source</c> (Standard <c>startup</c>, neuer Prozess) und dem Hauptprotokoll
    /// der Sitzung als <c>transcript_path</c>.</summary>
    protected void Start(string session, string source = "startup") =>
        _tracker.Apply(T.Hook("SessionStart", new { session_id = session, source, transcript_path = MainTranscript(session) }));

    /// <summary><c>PostToolUse</c> des Agent-Aufrufs der Hauptsitzung <see cref="Session"/> für einen
    /// Hintergrund-Agenten: <c>status</c> <c>async_launched</c>,
    /// <c>subagent_type</c> „Explore“, <c>resolvedModel</c> „claude-haiku-5-5“, Auftrag
    /// „Erledige &lt;description&gt;.“ mit einer zweiten Zeile.</summary>
    protected void Async(string id, string description = "Suche A", string toolUseId = "toolu_01")
    {
        var prompt = $"Erledige {description}.\nDetails.";
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session,
            transcript_path = _main,
            tool_name = "Agent",
            tool_use_id = toolUseId,
            tool_input = new { description, prompt, subagent_type = "Explore" },
            tool_response = new
            {
                isAsync = true,
                status = "async_launched",
                agentId = id,
                description,
                resolvedModel = "claude-haiku-5-5",
                prompt,
                outputFile = $@"C:\Users\nutzer\AppData\Local\Temp\claude\tasks\{id}.output",
                canReadOutputFile = true,
                canContinueAgent = true,
            },
        }));
    }

    /// <summary>Agent aus dem Schnappschuss (wie <c>AgentLifecycleTests.Agent</c>).</summary>
    protected AgentSummary Summary(string id) => _tracker.Snapshot().Agents.Single(a => a.Id == id);

    /// <summary>
    /// Teammate in der gemessenen Form: <c>PostToolUse</c>
    /// Agent mit <c>status</c> <c>teammate_spawned</c>, <c>agentId</c> = <c>agent_id</c> = <paramref name="id"/>,
    /// <c>name</c>, <c>color</c>, <c>team_name</c> „session-‹die ersten 8 Zeichen der Sitzung›“ und
    /// <c>tool_input.prompt</c>, dann <c>SubagentStart</c> mit <c>agent_type</c> = Name – beide mit
    /// <c>transcript_path</c> = Hauptprotokoll der Sitzung, ohne <c>agent_transcript_path</c>. Das Protokoll liegt damit
    /// unter <c>&lt;tmp&gt;\projects\demo\&lt;session&gt;\subagents\agent-&lt;id&gt;.jsonl</c>.
    /// </summary>
    protected void Teammate(string id, string name, string color, string session = Session, string? prompt = null)
    {
        var team = "session-" + session[..Math.Min(8, session.Length)];
        var text = prompt ?? $"Du bist {name}.\nTu X.";
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = session, transcript_path = MainTranscript(session), tool_name = "Agent", tool_use_id = "toolu_" + id,
            tool_input = new { name, description = "Teammate " + name, prompt = text },
            tool_response = new
            {
                status = "teammate_spawned", agentId = id, agent_id = id, teammate_id = $"{name}@{team}",
                agent_type = "general-purpose", model = "haiku", resolvedModel = "claude-haiku-5-5", name, color,
                team_name = team, tmux_pane_id = "in-process", prompt = text,
            },
        }));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = session, transcript_path = MainTranscript(session), agent_id = id, agent_type = name }));
    }

    /// <summary>Protokoll eines Agenten einer beliebigen Sitzung:
    /// <c>&lt;tmp&gt;\projects\demo\&lt;session&gt;\subagents\agent-&lt;id&gt;.jsonl</c>.</summary>
    protected string SubagentPathIn(string session, string id) =>
        _tmp.Combine("projects", "demo", session, "subagents", $"agent-{id}.jsonl");
}
