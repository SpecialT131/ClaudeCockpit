// StatsRecords.cs – Zeilen und Ergebnisse des Speichers der Statistik
// Zweck: Die Records, die StatsStore.Commit aufnimmt (StatsBatch mit Antworten, Aufrufen, Ergebnissen, Agentendateien) und
//        StatsStore.Overview liefert (Felder der Nachricht central-stats in deren Folge); herausgezogen aus StatsStore.cs. Fassung 2:
//        Hints und Stands am Ende von StatsBatch (Records der Hinweise in StatsHintRecords.cs).
// Stand: 2026-12-01
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Wie <see cref="StatsStore.Open"/> die Datei vorfand.</summary>
public enum StatsOpened { Existing, Created, Rebuilt, SetAside }

/// <summary>Eine gezählte Antwort für <see cref="StatsStore.Commit"/>: Schlüssel (message.id, sonst „u:“+uuid), Sitzung und Tag in
/// Ortszeit, Haupt oder Agent mit Art, Modell, Stufe nach <see cref="TierOf"/>, Effort (null = ohne Angabe),
/// Token und die Zeit der Zeile.</summary>
public sealed record StatsAnswerRow(string Key, string SessionId, DateOnly Day, bool Main, bool InAgent, string AgentType,
    string Model, int Tier, string? Effort, StatsUsage Usage, DateTimeOffset? At = null)
{
    /// <summary>Stufe der Preisliste: 1, wenn der Prompt (Eingabe + Cache schreiben + Cache lesen) über
    /// <see cref="ModelWeights.LongPromptTokens"/> liegt, sonst 0.</summary>
    public static int TierOf(StatsUsage u)
    {
        ArgumentNullException.ThrowIfNull(u);
        return u.Context > ModelWeights.LongPromptTokens ? 1 : 0;
    }
}

/// <summary>Ein Werkzeugaufruf: Kind tool | mcp | skill; File nur bei Read.</summary>
public sealed record StatsToolUseRow(string Id, string SessionId, DateOnly Day, string Kind, string Key, string? File, bool InAgent, bool ByUser);

/// <summary>Eine Agentendatei mit dem Tag ihrer ersten Antwort und ihrer Art ('' = ohne Art).</summary>
public sealed record StatsAgentFile(string FileKey, string SessionId, DateOnly Day, string AgentType);

/// <summary>Ein Stück eines Projekts samt Lesestand der Dateien, aus denen es stammt. <paramref name="Project"/> ist der Name des
/// Projektordners wie bei Claude (<c>projectDir</c> aus <c>TranscriptSources</c>), für Original, Rohkopie und Zip genau gleich –
/// sonst zählt jede Kopie alles ein zweites Mal (das Entdoppeln hängt je Projekt an diesem Wert).</summary>
public sealed record StatsBatch(string Project, IReadOnlyList<(string Source, CatalogFileState State)> Files,
    IReadOnlyList<(string SessionId, string? Cwd)> Sessions, IReadOnlyList<StatsAnswerRow> Answers,
    IReadOnlyList<StatsToolUseRow> Uses, IReadOnlyList<StatsToolResult> Results, IReadOnlyList<StatsAgentFile> AgentFiles,
    IReadOnlyList<(string ToolUseId, string AgentType)> AgentCalls, IReadOnlyList<HintRow>? Hints = null,
    IReadOnlyList<HintStandRow>? Stands = null);

/// <summary>Neu gezählte und berichtigte Antworten eines Stücks.</summary>
public sealed record StatsCommitResult(int NewAnswers, int Corrected);

/// <summary>Eine Sitzung der Übersicht (Nachricht <c>sessions</c>): Grundlast mit Tag, <paramref name="Last"/> = Zeit der
/// spätesten gezählten Antwort (UTC).</summary>
public sealed record StatsOverviewSession(string Id, string? Cwd, long? Baseline, DateOnly? BaselineDay, DateTimeOffset? Last);

/// <summary>Verbrauch (Nachricht <c>usage</c>): Kind all (Key main | agent), effort (Key = Rohwert oder ''), agent (Key = Art
/// oder ''); <paramref name="S"/> = Stelle der Sitzung, <paramref name="Day"/> null = vor recentFrom.</summary>
public sealed record StatsOverviewUsage(int S, DateOnly? Day, string Kind, string Key, string Model, int Tier, long Answers,
    long Input, long W5, long W1h, long Read, long Out);

/// <summary>Kontext der Hauptsitzung (Nachricht <c>context</c>): Anfragen, Summe und Höchstwert.</summary>
public sealed record StatsOverviewContext(int S, DateOnly? Day, long Requests, long Sum, long Max);

/// <summary>Werkzeuge (Nachricht <c>tools</c>): Kind tool | mcp | skill | file, <paramref name="Est"/> = Zeichen ÷ 4 gerundet.</summary>
public sealed record StatsOverviewTool(int S, DateOnly? Day, string Kind, string Key, bool Agent, long Calls, long Est, long Images, bool ByUser);

/// <summary>Läufe (Nachricht <c>runs</c>): Zahl der Agentendateien je Art.</summary>
public sealed record StatsOverviewRun(int S, DateOnly? Day, string AgentType, long Runs);

/// <summary>Zustand und Beigaben von <c>central-stats</c> neben der Übersicht: gescheitert, Neuaufbau der
/// Datei, erster Durchgang noch nicht fertig, mindestens ein Ablageort des Archivs lesbar, Grenze der einzeln gezeigten Tage
/// und der Modellkatalog (Folge wie bei Claude).</summary>
public sealed record StatsView(bool Failed, bool Rebuilt, bool FirstPass, bool Archive, DateOnly RecentFrom,
    IReadOnlyList<CatalogModel> Catalog);

/// <summary>Ergebnis von <see cref="StatsStore.Overview"/>: die Felder der Nachricht <c>central-stats</c> ohne Zustand,
/// Gewichte und Katalog; <paramref name="RecentFrom"/> = die Grenze, vor der die Tage zusammengefasst sind.</summary>
public sealed record StatsOverview(DateOnly RecentFrom, IReadOnlyList<StatsOverviewSession> Sessions, IReadOnlyList<StatsOverviewUsage> Usage,
    IReadOnlyList<StatsOverviewContext> Context, IReadOnlyList<StatsOverviewTool> Tools, IReadOnlyList<StatsOverviewRun> Runs);
