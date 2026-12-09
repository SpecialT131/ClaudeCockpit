// StatsMcpRecords.cs – gemeinsame Records des Statistik-Servers: Stand, Frische und Bericht der Hinweise
// Stand: 2026-12-02
namespace ClaudeCockpit.Core.Stats;

/// <summary>Inhalt von <c>stats-stand.json</c>: Zeiten UTC; <c>Models</c> der Katalog der Zentrale.</summary>
public sealed record StatsStand(
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, bool Complete, int Schema, IReadOnlyList<StatsModelInfo> Models);

/// <summary>Ergebnis von „Stand sichern“: der gelesene Stand (null = fehlt), ob er frisch genug ist, und wenn nicht, der Grund.</summary>
public sealed record StatsFreshness(StatsStand? Stand, bool Fresh, string? Reason);

/// <summary>Inhalt von <c>hints-report.json</c>. <c>Preliminary</c> = erstes Zählen dieses Prozesses (<c>FirstPass</c>): die Regeln zum Stand fehlen noch.</summary>
public sealed record StatsHintReport(DateTimeOffset CheckedAt, IReadOnlyList<StatsHintReportItem> Items, bool Preliminary = false);

public sealed record StatsHintReportItem(
    string Rule, string Level, string? Project, string Subject, string? Name, long? Value, long? Limit, string? Unit, bool Seen,
    long? Total = null, bool AtLeast = false, string? Window = null, string? Model = null);
