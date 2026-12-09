// StatsQueryRecords.cs – Ergebnisse der Abfragen der Statistik für Claude (MCP)
// Zweck: Die Records, die StatsQuery liefert und die Werkzeuge des Servers cockpit-statistik als Text ausgeben:
//        Überblick (StatsSummary), Rangliste (StatsRanking aus StatsRankRow), Verlauf (StatsSeries), Vergleich (StatsComparison),
//        dazu StatsModelInfo und StatsTokens.
// Stand: 2026-12-02
namespace ClaudeCockpit.Core.Stats;

/// <summary>Modell aus dem Katalog der Zentrale: Kennung, Name, Fenster (null = unbekannt) und – wenn der Stand sie
/// trägt – die Effort-Stufen in Claudes Folge.</summary>
public sealed record StatsModelInfo(string Id, string Name, long? Window, IReadOnlyList<string>? Efforts = null);

/// <summary>Token je Art: neue Eingabe, Cache schreiben (5 min + 1 h), Cache lesen, Ausgabe.</summary>
public sealed record StatsTokens(long Input, long Write, long Read, long Out)
{
    public static StatsTokens Zero { get; } = new(0, 0, 0, 0);

    public long Total => Input + Write + Read + Out;

    public StatsTokens Plus(StatsTokens other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Input + other.Input, Write + other.Write, Read + other.Read, Out + other.Out);
    }
}

public sealed record StatsSummary(long Answers, long AgentAnswers, StatsTokens Tokens, decimal? MainShare, decimal? AgentShare,
    decimal? Cache, decimal? BaselineShare, long? BaselineAvg, long? BaselineMax, long? ContextMax, decimal? ContextPercent,
    IReadOnlyList<(string Id, long Answers)> Unknown, IReadOnlyList<string> Notes);

/// <summary>Eine Zeile einer Rangliste. Genaue Listen (projects, sessions, models, efforts, model_effort, agents): Share am
/// gewichteten Verbrauch der Auswahl (null = Gewicht unbekannt), Answers, Tokens, Cache; Runs nur bei agents. Geschätzte Listen (tools, mcp, skills, files): Share an der Summe der Liste, Calls, Est (null nur für
/// reine Bilder), Images; Answers 0, Tokens null.</summary>
public sealed record StatsRankRow(string Key, string Name, decimal? Share, long Answers, StatsTokens? Tokens, decimal? Cache,
    long? Calls, long? Est, long? Images, long? Runs, string? Extra);

/// <summary>Rangliste: die ersten Zeilen, die Zahl der weggelassenen (<paramref name="More"/>) und ihre Summe als eine Zeile.</summary>
public sealed record StatsRanking(IReadOnlyList<StatsRankRow> Rows, int More, StatsRankRow? Rest, IReadOnlyList<string> Notes);

/// <summary>Eine Zeile des Verlaufs: Beginn des Schritts, Gruppe, Antworten, Token gesamt, Anteil am Gewicht
/// des ganzen Zeitraums (null für die Gruppe „unbekannt“).</summary>
public sealed record StatsSeriesRow(DateOnly Start, string Group, long Answers, long Tokens, decimal? Share);

/// <summary>Verlauf; Schritte ohne Antworten fehlen.</summary>
public sealed record StatsSeries(IReadOnlyList<StatsSeriesRow> Rows, IReadOnlyList<string> Notes);

/// <summary>Vergleich zweier Zeiträume: je Schlüssel die Zeile aus A und aus B (fehlt eine Seite, steht dort eine Zeile
/// mit 0). Ist <paramref name="More"/> größer 0, ist die letzte Zeile der Rest (Schlüssel "", A und B je als Summe).</summary>
public sealed record StatsComparison(IReadOnlyList<(string Key, string Name, StatsRankRow? A, StatsRankRow? B)> Rows, int More,
    IReadOnlyList<string> Notes);
