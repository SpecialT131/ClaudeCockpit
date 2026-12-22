// Snapshots.cs – unveränderliche Daten für die Oberfläche (werden als JSON an WebView2 gesendet)
// Stand: 2026-12-22
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Messages;

namespace ClaudeCockpit.Core.Agents;

public sealed record AttentionInfo(
    string Kind,              // "permission" | "question" (AskUserQuestion)
    string Tool,              // tool_name
    string Summary,           // Kurzform der Eingabe bzw. die Frage; eine Zeile, ≤ 120 Zeichen
    DateTimeOffset Since);

public sealed record AgentSummary(
    string Id,                // Hook-agent_id ohne Präfix "agent-"
    string Kind,              // "subagent" | "teammate" | "workflow-agent"
    string Name,
    string AgentType,
    string? Description,
    string? Task,             // erste Zeile des Auftrags, gekürzt
    string? Model,            // Anzeigename (ModelNames.Display), unbekannte Kennung roh
    string State,             // "running" | "waiting" | "idle" | "done" | "error" | "stopped" | "ended"
    AttentionInfo? Attention, // nur bei State "waiting"
    bool Background,          // Hintergrund-Agent (async_launched) oder Teammate
    long ContextTokens,
    long OutputTokens,
    int Tools,
    int PendingTools,
    DateTimeOffset Started,
    DateTimeOffset? Finished,
    string? LastTool,
    string? LastText,
    IReadOnlyList<string> Recent, // letzte bis zu 4 Arbeitszeilen, anzeigefertig (eine Zeile, ohne Präfix), älteste zuerst
    string? WorkflowKey,
    string? Phase,
    string? TeamName,
    string? Color,
    string? WorktreeBranch,
    string? Cwd,              // cwd der letzten Hook-Ereignisse des Agenten
    string? SessionId,
    bool CurrentSession,      // false = „Frühere Sitzung“
    bool HasTranscript,
    int ChangedFiles,         // Workfiles, die dieser Agent geändert hat
    int ReadFiles,            // Workfiles, die er nur gelesen hat; 0 bei workfiles.trackReads = false
    int Round,
    string? TeamKey,          // Schlüssel des Team-Rahmens „session-‹8›#‹n›“ (TeamDto.Key) oder null
    string? CallerId,         // Aufrufer: Kennung des aufrufenden Agenten, wie sie als Id in diesem Snapshot steht (über die
    int MessageCount,         // Zahl der Einträge aller Runden = Summe der Items in AgentDetail.Rounds („Nachrichten (n)“,
    int Version);

public sealed record GateSummary(
    int Index,                // 0-basiert; zuerst die Phasen aus meta.phases, danach eigene Gates für Phasen ohne Eintrag
                              // (ab Phases.Count, in der Reihenfolge des ersten Auftretens); -1 = „Ohne Gate“
    string Title,
    string? Detail,
    string State,             // "pending" (noch nicht begonnen) | "running" | "done"
    int Total,
    int Done,
    IReadOnlyList<string> AgentIds);

public sealed record WorkflowSummary(
    string Key,               // runKey (siehe WebMessageParser.IsValidRunKey)
    string Name,
    string? RunId,
    string? TaskId,
    string State,             // "running" | "done" | "error" | "stopped"
    int AgentCount,
    int DoneCount,
    DateTimeOffset Started,
    DateTimeOffset? Finished,
    string? DoneReason,
    IReadOnlyList<GateSummary> Gates,   // nach Index; „Ohne Gate“ zuletzt und nur, wenn es Agenten ohne Phase gibt
    long? TotalTokens,        // live aus den Agenten, am Ende aus wf_<lauf>.json
    int? TotalToolCalls,
    long? DurationMs,
    string? SessionId,
    bool CurrentSession,
    int Version);             // steigt bei jeder Änderung des Laufs oder eines seiner Agenten

public sealed record TrackerSnapshot(
    string? SessionId,
    string? Cwd,
    IReadOnlyList<AgentSummary> Agents,       // alle, auch Workflow-Agenten (die Oberfläche zeigt sie nur unter ihrem Lauf)
    IReadOnlyList<WorkflowSummary> Workflows,
    int ActiveCount,          // running + waiting + idle, Workflows mit State "running" ohne Agenten mitgezählt
    int WaitingCount,         // = AttentionSnapshot.Waiting
    int Version,
    DateTimeOffset At,
    BackgroundSnapshotDto? Background = null);   // Hintergrund-Sitzungen; der Tracker setzt es immer, null nur
                                                 // aus anderen Quellen (Tests)

/// <summary>Eine Hintergrund-Sitzung aus Claudes Agentenansicht oder <c>/bg</c>:
/// nur sichtbare Sitzungen (keine Reserve, nicht beendet).</summary>
public sealed record BackgroundSessionDto(
    string Key,               // Kurzkennung bzw. „s:‹session_id›“ ohne gültige Kopfzeile
    string? JobId,            // Kurzkennung für claude stop; null ohne gültige Kopfzeile
    string State,             // "running" | "waiting" | "ready"
    int Agents,               // laufende Subagenten der Sitzung (SubagentStart − SubagentStop)
    DateTimeOffset Since,     // erstes Ereignis der Sitzung (Uhr des Trackers)
    DateTimeOffset LastActivity,   // letztes Ereignis der Sitzung
    AttentionInfo? Attention) // nur bei State "waiting"
{
    /// <summary>Präfix der <see cref="AttentionItem.AgentId"/> einer wartenden Hintergrund-Sitzung: „bg:‹Key›“.</summary>
    public const string AttentionPrefix = "bg:";
}

/// <summary>Hintergrund-Sitzungen im Schnappschuss (<c>snapshot.background</c>): sichtbare Sitzungen nach
/// <see cref="BackgroundSessionDto.Since"/> und <see cref="MovedTo"/> = Kurzkennung, unter der die Hauptsitzung nach
/// <c>/bg</c> weiterläuft, bis zum nächsten Start von Claude im Cockpit oder bis diese Sitzung endet
/// bzw. aus der Liste fällt; sonst null.</summary>
public sealed record BackgroundSnapshotDto(IReadOnlyList<BackgroundSessionDto> Sessions, string? MovedTo)
{
    public static BackgroundSnapshotDto Empty { get; } = new([], null);
}

/// <summary>Hintergrund-Sitzung für den Dialog beim Schließen: sichtbar, nicht
/// beendet. <c>State</c> wie <see cref="BackgroundSessionDto.State"/>; <c>ProcessId</c> aus der Absenderprobe (null =
/// unbekannt).</summary>
public sealed record BackgroundCandidate(string Key, string? JobId, string? SessionId, int? ProcessId, string State);

public sealed record DiffLine(string Op, string Text);   // Op: " " | "-" | "+" | "@"; bei "@" ist Text die ganze Kopfzeile "@@ -a,b +c,d @@" oder der Kürzungshinweis „… N weitere Zeilen“, sonst der Zeilentext ohne Präfix
/// <summary>Antwort der Diff-Abfrage gegen HEAD: gekürzte Zeilen plus die Zahl der hinzugefügten und entfernten Zeilen über den ganzen Diff.</summary>
public sealed record GitDiffResult(IReadOnlyList<DiffLine> Lines, int Added, int Removed);

public sealed record AgentEntryDto(
    int Seq,
    string Kind,              // "briefing" | "text" | "tool" | "result"
    string Title,
    string Text,
    string Detail,
    string DetailStyle,       // "none" | "command" | "content"
    string? Output,           // höchstens 20 000 Zeichen, sonst gekürzt mit „… (gekürzt)“
    string Status,            // "pending" | "ok" | "error"
    string? Tool,             // Name des Werkzeugs bei Kind "tool"
    string? Path,             // Dateipfad bei Edit, Write, NotebookEdit, Read
    int? Line,                // Zeile zum Öffnen, 1-basiert: Edit/Write erste geänderte Zeile von structuredPatch[0] bzw. 1 bei
                              // create, Read aus offset, sonst null
    IReadOnlyList<DiffLine>? Diff,  // Edit/Write: aus structuredPatch, sonst aus old_string/new_string bzw. content
    string? SpawnedId);       // Agent-Schritt (Tool „Agent“ oder „Task“): Kennung des Agenten, dessen tool_use_id des Aufrufs
                              // gleich der dieses Schritts ist (bei mehreren der jüngste), sonst null

public sealed record AgentDetail(
    AgentSummary Summary,
    string? Briefing,
    string? Result,
    IReadOnlyList<AgentEntryDto> Entries,
    IReadOnlyList<WorkFileEntry> Files,    // Workfiles, Touches auf diesen Agenten gefiltert
    IReadOnlyList<RoundDto> Rounds);       // Runden mit ihren Einträgen, älteste zuerst (Reiter „Nachrichten“ der

public sealed record AttentionItem(
    string? AgentId,          // null = Hauptsitzung; „bg:‹Key›“ = Hintergrund-Sitzung
    string Name,              // Anzeigename; Hauptsitzung: "Hauptsitzung"
    string Kind, string Tool, string Summary, DateTimeOffset Since);

public sealed record AttentionSnapshot(int Waiting, IReadOnlyList<AttentionItem> Items);  // Items nach Since

public sealed record SessionStateDto(
    string? Model,            // Anzeigename, z. B. "Opus 5.5"; null = unbekannt (Oberfläche zeigt „–“)
    string? ModelId,          // z. B. "claude-opus-5-5"
    string? Effort,           // "low" | "medium" | "high" | "xhigh" | "max" | null
    string? PermissionMode,
    bool Ready,               // Hauptsitzung ohne Arbeit und ohne offene Freigabe (6.4)
    string? NotReady,         // Code (NotReadyCodes) für den gesperrten Schalter; null, wenn Ready
    string Hooks,             // "pending" (noch kein Ereignis) | "ok" | "off" (ohne Cockpit-Hooks; setzt die App)
    int Turns,                // Zahl der Stop der Hauptsitzung je Tracker (auch über /clear und „Neu starten“), nie
                              // zurückgesetzt
    bool? Ultracode = null);  // Ultracode dieser Sitzung; null = unbekannt (Claude schrieb seit dem Start nichts dazu)

public sealed record WorkflowView(WorkflowSummary Run, IReadOnlyList<AgentSummary> Agents);

public sealed record TrackerNotice(
    string Kind,              // "done" (Stop der Hauptsitzung ohne laufende Agenten bzw. Rückfall) | "agents-running" (Stop der
    string? AgentId,
    string? Name,
    string? Reason)           // session-end: reason; agent-error: Status der Meldung (sonst null); main-error:
                              // last_assistant_message, sonst error, ohne Steuerzeichen, ≤ 200 Zeichen (sonst null)
{
    /// <summary>agents-running: Zahl der laufenden Agenten der Hauptsitzung beim <c>Stop</c> (mindestens 1); sonst 0.</summary>
    public int Count { get; init; }
}
