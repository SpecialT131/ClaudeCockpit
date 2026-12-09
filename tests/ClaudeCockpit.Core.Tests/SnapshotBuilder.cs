// SnapshotBuilder.cs – knappe Fabriken für die Schnappschüsse des Trackers (AgentSummary, GateSummary, WorkflowSummary,
//                      TrackerSnapshot, AttentionItem, AttentionSnapshot) und der Teams (TeamDto, TeamMemberDto) mit
//                      benannten Parametern und Ausgangswerten
// Zweck: Tests von Logik, die nur Schnappschüsse vergleicht (SessionEventDetector, Benachrichtigungen und Automatik),
//        ohne Hook-Kulissen. Die Records haben positionale Parameter ohne
//        Standardwerte (AgentSummary 35, WorkflowSummary 17); hier stehen nur die Felder, die Tests verändern, der Rest
//        hat neutrale Werte. Zeiten relativ zu T0 über At(sekunden).
// Stand: 2026-11-02
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Teams;

namespace ClaudeCockpit.Core.Tests;

internal static class SnapshotBuilder
{
    /// <summary>Bezugszeit der Schnappschüsse: 2026-11-02 10:00 UTC.</summary>
    public static readonly DateTimeOffset T0 = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);

    /// <summary><see cref="T0"/> plus <paramref name="seconds"/>.</summary>
    public static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

    /// <summary>Agent im Zustand <paramref name="state"/>; <c>Name</c> ohne Angabe = Kennung, <c>Started</c> = T0,
    /// <c>Kind</c> ohne Angabe „workflow-agent“, wenn <paramref name="workflowKey"/> gesetzt ist, sonst „subagent“.</summary>
    public static AgentSummary Agent(string id, string state = "running", string? kind = null, string? name = null,
                                     string? workflowKey = null, string? phase = null, DateTimeOffset? started = null,
                                     DateTimeOffset? finished = null, bool currentSession = true, string? sessionId = "sess-1",
                                     AttentionInfo? attention = null, bool background = false, int version = 1) =>
        new(Id: id,
            Kind: kind ?? (workflowKey is null ? "subagent" : "workflow-agent"),
            Name: name ?? id,
            AgentType: "general-purpose",
            Description: null,
            Task: null,
            Model: null,
            State: state,
            Attention: attention,
            Background: background,
            ContextTokens: 0,
            OutputTokens: 0,
            Tools: 0,
            PendingTools: 0,
            Started: started ?? T0,
            Finished: finished,
            LastTool: null,
            LastText: null,
            Recent: [],
            WorkflowKey: workflowKey,
            Phase: phase,
            TeamName: null,
            Color: null,
            WorktreeBranch: null,
            Cwd: null,
            SessionId: sessionId,
            CurrentSession: currentSession,
            HasTranscript: true,
            ChangedFiles: 0,
            ReadFiles: 0,
            Round: 1,
            TeamKey: null,
            CallerId: null,
            MessageCount: 0,
            Version: version);

    /// <summary>Gate eines Laufs; <c>Total</c> ohne Angabe = Zahl der <paramref name="agentIds"/>.</summary>
    public static GateSummary Gate(int index, string title, string state = "pending", int? total = null, int done = 0,
                                   IReadOnlyList<string>? agentIds = null, string? detail = null) =>
        new(index, title, detail, state, total ?? agentIds?.Count ?? 0, done, agentIds ?? []);

    /// <summary>Lauf <paramref name="key"/>; <c>Name</c> ohne Angabe „probe“, <c>Started</c> = T0, <c>DurationMs</c>
    /// ohne Angabe aus <paramref name="finished"/> − Start (sonst null).</summary>
    public static WorkflowSummary Run(string key, string state = "running", string name = "probe",
                                      IReadOnlyList<GateSummary>? gates = null, int agentCount = 0, int doneCount = 0,
                                      DateTimeOffset? started = null, DateTimeOffset? finished = null, long? durationMs = null,
                                      bool currentSession = true, string? sessionId = "sess-1", int version = 1)
    {
        var start = started ?? T0;
        return new WorkflowSummary(
            Key: key,
            Name: name,
            RunId: key,
            TaskId: null,
            State: state,
            AgentCount: agentCount,
            DoneCount: doneCount,
            Started: start,
            Finished: finished,
            DoneReason: null,
            Gates: gates ?? [],
            TotalTokens: null,
            TotalToolCalls: null,
            DurationMs: durationMs ?? (finished is { } f ? (long)(f - start).TotalMilliseconds : null),
            SessionId: sessionId,
            CurrentSession: currentSession,
            Version: version);
    }

    /// <summary>Schnappschuss zur Zeit <paramref name="at"/> (Standard T0); <c>ActiveCount</c> und <c>WaitingCount</c>
    /// ohne Angabe aus den Zuständen der Agenten (running, waiting, idle bzw. waiting).</summary>
    public static TrackerSnapshot Snapshot(IReadOnlyList<AgentSummary>? agents = null, IReadOnlyList<WorkflowSummary>? runs = null,
                                           DateTimeOffset? at = null, int? activeCount = null, int? waitingCount = null,
                                           string? sessionId = "sess-1", string? cwd = null, int version = 1)
    {
        agents ??= [];
        var active = 0;
        var waiting = 0;
        foreach (var a in agents)
        {
            if (a.State is "running" or "waiting" or "idle") active++;
            if (a.State == "waiting") waiting++;
        }
        return new TrackerSnapshot(sessionId, cwd, agents, runs ?? [], activeCount ?? active, waitingCount ?? waiting,
                                   version, at ?? T0);
    }

    /// <summary>Wartender: Hauptsitzung bei <paramref name="agentId"/> null (Name „Hauptsitzung“), sonst ein Agent
    /// (Name ohne Angabe = Kennung); <c>Since</c> ohne Angabe T0.</summary>
    public static AttentionItem Waiting(string? agentId, string kind = "permission", string tool = "Bash",
                                        string summary = "git status", DateTimeOffset? since = null, string? name = null) =>
        new(agentId, name ?? agentId ?? "Hauptsitzung", kind, tool, summary, since ?? T0);

    /// <summary>Warteliste aus <paramref name="items"/> in dieser Reihenfolge (der Tracker ordnet nach <c>Since</c>).</summary>
    public static AttentionSnapshot Attention(params AttentionItem[] items) => new(items.Length, items);

    /// <summary>Niemand wartet.</summary>
    public static AttentionSnapshot NoAttention { get; } = new(0, []);

    /// <summary>Keine Hinweise des Trackers.</summary>
    public static IReadOnlyList<TrackerNotice> NoNotices { get; } = [];

    /// <summary>Mitglied eines Teams; <c>Name</c> ohne Angabe = <paramref name="agentId"/>, <c>Joined</c> = T0 als Text.</summary>
    public static TeamMemberDto Member(string agentId, string? name = null, string? color = null) =>
        new(agentId, name ?? agentId, color, "2026-11-02T10:00:00.000Z");

    /// <summary>Team „session-12345678#1“ (ohne Angabe) mit <paramref name="members"/>, ohne Aufgaben.</summary>
    public static TeamDto Team(IReadOnlyList<TeamMemberDto>? members = null, bool ended = false, bool currentSession = true,
                               string key = "session-12345678#1") =>
        new(key, "session-12345678", members ?? [], null, ended, currentSession);
}
