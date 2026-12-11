// AgentTrackerTests.cs – Lebenszyklus von Subagenten über Hooks + Protokolldateien
//                        AgentTracker.Usage – Kontext aus UsageSignal und
//                        /context des Hauptprotokolls, SetMainSession beim Wechsel der Hauptsitzung.
// Stand: 2026-12-10
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentTrackerTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly FakeClock _clock = new();
    private readonly AgentTracker _tracker;
    private readonly string _main;
    private const string Session = "sess-1";

    public AgentTrackerTests()
    {
        _tracker = new AgentTracker(new TrackerOptions { WorkflowIdle = TimeSpan.FromSeconds(10) }, () => _clock.Now);
        _main = _tmp.Combine("projects", "demo", Session + ".jsonl");
        T.Append(_main, T.UserText("Hauptsitzung"));
    }

    public void Dispose()
    {
        _tracker.Dispose();
        _tmp.Dispose();
    }

    private string SubagentPath(string id) => _tmp.Combine("projects", "demo", Session, "subagents", $"agent-{id}.jsonl");

    [Fact]
    public void Subagent_vom_Start_bis_zum_Ergebnis()
    {
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore" }));
        var snap = _tracker.Snapshot();
        var agent = Assert.Single(snap.Agents);
        Assert.Equal("running", agent.State);
        Assert.Equal("Explore", agent.Name);

        var path = SubagentPath("a1");
        T.Append(path,
            T.UserText("Untersuche das Modul X.\nWeitere Details."),
            T.AssistantTool("m1", "t1", "Bash", new { command = "ls -la", description = "Dateien auflisten" }, ctx: 1200, output: 30));
        _clock.Advance(1);
        Assert.True(_tracker.Poll());

        agent = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal("running", agent.State);
        Assert.Equal("Untersuche das Modul X.", agent.Task);
        Assert.Equal(1200, agent.ContextTokens);
        Assert.Equal(30, agent.OutputTokens);
        Assert.Equal(1, agent.Tools);
        Assert.Equal(1, agent.PendingTools);
        // Modell roh gelesen; ModelNames.Display kennt die Testkennung nicht und lässt sie stehen.
        Assert.Equal("claude-test-model-20260101", agent.Model);
        Assert.Equal("Bash Dateien auflisten", agent.LastTool);

        T.Append(path, T.ToolResult("t1", "a.txt\nb.txt"), T.AssistantText("m2", "Zwei Dateien gefunden.", ctx: 1500, output: 12));
        _clock.Advance(1);
        _tracker.Poll();
        agent = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal(0, agent.PendingTools);
        Assert.Equal(42, agent.OutputTokens);

        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, agent_id = "a1", last_assistant_message = "Ergebnis: zwei Dateien." }));
        agent = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal("done", agent.State);

        var detail = _tracker.GetDetail("a1");
        Assert.NotNull(detail);
        Assert.Equal("Ergebnis: zwei Dateien.", detail!.Result);
        Assert.Equal("briefing", detail.Entries[0].Kind);
        var tool = detail.Entries.Single(e => e.Kind == "tool");
        Assert.Equal("Bash", tool.Title);
        Assert.Equal("ls -la", tool.Detail);
        Assert.Equal("command", tool.DetailStyle);
        Assert.Equal("a.txt\nb.txt", tool.Output);
        Assert.Equal("ok", tool.Status);
        Assert.Equal("result", detail.Entries[^1].Kind);
    }

    [Fact]
    public void Neue_Felder_haben_Ausgangswerte()
    {
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore" }));
        T.Append(SubagentPath("a1"),
            T.UserText("Untersuche das Modul X.\nWeitere Details."),
            T.AssistantTool("m1", "t1", "Bash", new { command = "ls -la", description = "Dateien auflisten" }, ctx: 1200, output: 30));
        _clock.Advance(1);
        Assert.True(_tracker.Poll());

        var snap = _tracker.Snapshot();
        Assert.Equal(0, snap.WaitingCount);
        var agent = Assert.Single(snap.Agents);
        Assert.Null(agent.Attention);
        Assert.False(agent.Background);
        Assert.Equal(["Bash Dateien auflisten"], agent.Recent);
        Assert.Null(agent.TeamName);
        Assert.Null(agent.Color);
        Assert.Null(agent.WorktreeBranch);
        Assert.Null(agent.Cwd);
        Assert.Equal("claude-test-model-20260101", agent.Model);   // roh, ModelNames.Display lässt die unbekannte Kennung stehen

        var tool = _tracker.GetDetail("a1")!.Entries.Single(e => e.Kind == "tool");
        Assert.Equal("Bash", tool.Tool);
        Assert.Null(tool.Path);
        Assert.Null(tool.Diff);
    }

    [Fact]
    public void Name_und_Beschreibung_kommen_aus_dem_Agent_Aufruf()
    {
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent",
            tool_input = new { name = "reviewer", description = "Code prüfen", prompt = "Prüfe   den Branch\nauf Fehler.", subagent_type = "general-purpose" },
        }));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a2", agent_type = "general-purpose" }));
        T.Append(SubagentPath("a2"), T.UserText("Prüfe den Branch auf Fehler."));
        _tracker.Poll();

        var agent = Assert.Single(_tracker.Snapshot().Agents);
        Assert.Equal("reviewer (general-purpose)", agent.Name);
        Assert.Equal("Code prüfen", agent.Description);
    }

    [Fact]
    public void Protokollpfad_aus_agent_transcript_path_hat_Vorrang()
    {
        var custom = _tmp.Combine("anderswo", "agent-x.jsonl");
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a3", agent_type = "Plan", agent_transcript_path = custom }));
        T.Append(custom, T.UserText("Plane etwas."));
        _tracker.Poll();
        var agent = Assert.Single(_tracker.Snapshot().Agents);
        Assert.True(agent.HasTranscript);
        Assert.Equal("Plane etwas.", agent.Task);
    }

    [Fact]
    public void Sitzungswechsel_nach_clear_markiert_alte_Agenten()
    {
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "old", agent_type = "Explore" }));
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, reason = "clear" }));
        _tracker.Apply(T.Hook("SessionStart", new { session_id = "sess-2", source = "clear", transcript_path = _tmp.Combine("projects", "demo", "sess-2.jsonl") }));

        var snap = _tracker.Snapshot();
        Assert.Equal("sess-2", snap.SessionId);
        Assert.False(Assert.Single(snap.Agents).CurrentSession);
    }

    [Fact]
    public void Ausgelassene_Agententypen_erscheinen_nicht()
    {
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, agent_id = "s1", agent_type = "statusline-setup" }));
        Assert.Empty(_tracker.Snapshot().Agents);
    }

    // ------------------------------------------------------------------ Nutzung

    /// <summary>Statuszeilen-Eingabe der eigenen Hauptsitzung mit Kontext (ohne Ratenfenster).</summary>
    private static StatusLineReport Line(string session, long tokens, DateTimeOffset at) =>
        new(session, null, 1_000_000, tokens, null, null, null, at, HookOrigin.Own);

    [Fact]
    public void UsageSignal_der_Hauptsitzung_setzt_den_Kontext()
    {
        _tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "startup", transcript_path = _main }));
        T.Append(_main, T.AssistantText("m1", "Antwort", ctx: 40_000));
        _clock.Advance(1);
        _tracker.Poll();
        var context = _tracker.Usage.Snapshot().Context;
        Assert.Equal(40_000, context.Tokens);
        Assert.Null(context.WindowSize);
        Assert.Null(context.Percent);   // ohne Fenstergröße aus Claudes Daten keine Prozent

        // /context: die Markdown-Fassung im Hauptprotokoll (isMeta) setzt Belegung und Fenstergröße mit ihrer Zeit.
        var markdown = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "context", "context-usage-2.1.322.md"));
        T.Append(_main, System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "user", isMeta = true, timestamp = "2026-10-19T10:00:05.000Z", message = new { role = "user", content = markdown },
        }));
        _clock.Advance(1);
        _tracker.Poll();
        context = _tracker.Usage.Snapshot().Context;
        Assert.Equal(57_300, context.Tokens);
        Assert.Equal(1_000_000, context.WindowSize);
        Assert.Equal(DateTimeOffset.Parse("2026-10-19T10:00:05Z"), context.At);
    }

    [Fact]
    public void Neue_Hauptsitzung_ruft_SetMainSession()
    {
        var t0 = _clock.Now;
        // Beim Start ruft Claude die Statuszeile gleich auf, womöglich vor dem ersten Hook: Ihr Kontext
        // bleibt, wenn der SessionStart derselben Sitzung danach kommt.
        _tracker.Usage.ApplyStatusLine(Line(Session, 50_000, t0));
        _tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "startup", transcript_path = _main }));
        Assert.Equal(50_000, _tracker.Usage.Snapshot().Context.Tokens);

        // Wechsel über /clear: Der Kontext der alten Sitzung fällt mit dem SessionStart weg, vor der ersten Statuszeile
        // der neuen.
        _tracker.Apply(T.Hook("SessionEnd", new { session_id = Session, reason = "clear" }));
        _tracker.Apply(T.Hook("SessionStart", new { session_id = "sess-2", source = "clear", transcript_path = _tmp.Combine("projects", "demo", "sess-2.jsonl") }));
        var context = _tracker.Usage.Snapshot().Context;
        Assert.Null(context.Tokens);
        Assert.Null(context.WindowSize);

        // Die erste Statuszeile der neuen Sitzung bleibt über weitere Hooks derselben Sitzung; eine späte der alten
        // ändert nichts.
        _tracker.Usage.ApplyStatusLine(Line("sess-2", 1_000, t0.AddSeconds(2)));
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = "sess-2", prompt = "hallo" }));
        _tracker.Apply(T.Hook("Stop", new { session_id = "sess-2" }));
        Assert.Equal(1_000, _tracker.Usage.Snapshot().Context.Tokens);
        _tracker.Usage.ApplyStatusLine(Line(Session, 99_000, t0.AddSeconds(3)));
        Assert.Equal(1_000, _tracker.Usage.Snapshot().Context.Tokens);
    }

    [Fact]
    public void RunningMainAgentCount_zählt_laufende_Agenten_der_Hauptsitzung()
    {
        Assert.Equal(0, _tracker.RunningMainAgentCount);
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore" }));
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a2", agent_type = "Explore" }));
        Assert.Equal(2, _tracker.RunningMainAgentCount);
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, agent_id = "a1", last_assistant_message = "Fertig." }));
        Assert.Equal(1, _tracker.RunningMainAgentCount);
        _tracker.Apply(T.Bg("SubagentStart", new { session_id = "bg-1", agent_id = "b1", agent_type = "Explore" }));
        Assert.Equal(1, _tracker.RunningMainAgentCount);
    }
}
