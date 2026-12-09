// UsageReport.cs – Ergebnis des UsageLedger für den Reiter „Nutzung“
// Zweck: Reine Datensätze: größte Posten, Kosten je Agentenart, zwei Dateilisten (von Claude geladen, mit Read
//        gelesen) und der Kontext-Abschnitt (letzte Markdown-Fassung von /context, Namen aus dem Protokoll).
//        Keine festen Listen von Modellen, Agentenarten, Skills oder Servern: Unbekanntes steht roh darin.
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Usage;

/// <summary>Ein Posten der Liste „Größte Posten“. <paramref name="Kind"/>: <c>instruction</c>, <c>read</c>, <c>skill</c>,
/// <c>agent-definition</c>.
/// <paramref name="Big"/>: mehr als 10 000 Token je Ladung.
/// <paramref name="Approx"/>: geschätzt (nicht aus Claudes Zahlen).</summary>
public sealed record TopItem(string Kind, string Name, string? Path, long TotalTokens, long TokensPerLoad, int Count, bool Big, bool Approx);

/// <summary>Eine Zeile „nach Agentenart“. <paramref name="New"/> = Eingabe + Cache-Schreiben + Ausgabe,
/// <paramref name="Cached"/> = Cache-Lesen, <paramref name="Share"/> = Anteil an der Summe aller <c>New</c> (0 bis 1).</summary>
public sealed record AgentRow(string Group, ActorKind Kind, int Runs, IReadOnlyList<string> Models, long New, long Cached, double Share);

/// <summary>Wer wie oft: <paramref name="Group"/> ist der Name der Gruppe, <paramref name="Kind"/> ihre Art.</summary>
public sealed record CountBy(string Group, int Count, ActorKind Kind = ActorKind.Subagent);

/// <summary>Ein Grund einer Ladung in der Reihenfolge des ersten Auftretens: entweder <paramref name="Text"/> (Wort aus Claudes Daten)
/// oder ein Agent (<paramref name="Agent"/> = Gruppe, <paramref name="AgentKind"/> = Art); die Seite baut „Agent ‹Gruppe›“ selbst.</summary>
public sealed record ReasonItem(string? Text, string? Agent, ActorKind AgentKind = ActorKind.Subagent, string? Code = null);

public sealed record FileRow(string Path, int Count, IReadOnlyList<CountBy> By, IReadOnlyList<string> Reasons, long TokensPerLoad, bool Approx, bool Big,
    IReadOnlyList<string> Kinds, IReadOnlyList<string> Triggers, IReadOnlyList<ReasonItem>? ReasonItems = null);

public sealed record ContextSection(ContextReport? Last, DateTimeOffset? LastAt, IReadOnlyList<string> SkillNames, IReadOnlyList<string> McpServerNames);

public sealed record UsageReport(
    IReadOnlyList<TopItem> Top, IReadOnlyList<AgentRow> Agents, IReadOnlyList<FileRow> Instructions, IReadOnlyList<FileRow> Reads,
    ContextSection Context, double CharsPerToken, bool Calibrated, bool HookFallback);
