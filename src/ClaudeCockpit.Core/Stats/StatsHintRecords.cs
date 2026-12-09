// StatsHintRecords.cs – Datensätze der Hinweise und Warnungen in der Statistik
// Zweck: Formen, die der reine Zeilenleser `StatsHintParser` aus Claudes Protokollen liest: Zahlen, Vorkommen, Dateien und Stand
//        je Zeile. Nur Längen, Zahlen, Pfade und Namen, nie Inhalte.
//        HintStandData schreibt und liest das JSON eines Stands (eine Stelle für den Zähler und für den Bau der Meldungen).
//        HintItem und HintReport sind das Ergebnis von StatsHintBuilder.
// Stand: 2026-12-01
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Gelesene Zahlen eines Vorkommens. Unit: token | kb | lines | chars; <paramref name="Limit"/> null = nicht genannt.</summary>
public sealed record HintNumbers(long Value, long? Limit, string Unit);

/// <summary>Ein Vorkommen einer Regel in einer Zeile; <paramref name="Index"/> = Stelle in der Liste.</summary>
public sealed record HintSighting(string Rule, string? Subject, string? ToolUseId, int Index, HintNumbers? Numbers);

/// <summary>Eine geladene Anweisungsdatei (nur Länge): Zeichen des Inhalts, Zeilen nach TrimEnd, Kürzung von MEMORY.md.</summary>
public sealed record HintFile(string Path, string Type, int Chars, int Lines, bool MemoryCut, HintNumbers? MemoryNumbers);

/// <summary>Stand einer Zeile. Kind: instructions | skills | agents; je Art gilt nur ein Teil der Felder (Files: instructions;
/// Total, Count, Names: skills und agents; Tokens: agents).</summary>
public sealed record HintStand(string Kind, IReadOnlyList<HintFile> Files, int Total, int Count, IReadOnlyList<string> Names, long Tokens);

/// <summary>Alles, was eine Anhangszeile für die Hinweise hergibt; <paramref name="Cwd"/> = cwd der Zeile (nicht in <c>StatsLine.Cwd</c>).</summary>
public sealed record StatsHints(string? Version, string? Cwd, IReadOnlyList<HintSighting> Sightings, HintStand? Stand);

// ---- Speicher Fassung 2: Vorkommen und Stände in stats.db ----

/// <summary>Ein Vorkommen für <see cref="StatsStore.Commit"/>: <paramref name="LineKey"/> entdoppelt je Projekt (zweimal dasselbe
/// Stück zählt einmal), <paramref name="Subject"/> in der Schreibweise der Beobachtung, <paramref name="Numbers"/> null = ohne Zahlen.</summary>
public sealed record HintRow(string LineKey, DateOnly Day, string Rule, string Subject, DateTimeOffset At, HintNumbers? Numbers);

/// <summary>Stand einer Art (instructions | skills | agents) für <see cref="StatsStore.Commit"/>; <paramref name="Data"/> = <see cref="HintStandData"/>
/// als JSON (Json.Web). Eine spätere <paramref name="At"/> ersetzt den Stand des Projekts, eine frühere oder gleiche nicht.</summary>
public sealed record HintStandRow(string Kind, string SessionId, DateTimeOffset At, string Data);

/// <summary>Inhalt von <see cref="HintStandRow.Data"/>: Version von Claude Code der Zeile und der Stand.</summary>
public sealed record HintStandData(string? Version, HintStand Stand)
{
    /// <summary>Der Text für <see cref="HintStandRow.Data"/> (Json.Web).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json.Web);

    /// <summary>Liest <see cref="HintStandRow.Data"/> bzw. <see cref="HintStandFact.Data"/>; kaputt oder unvollständig (ohne Stand, Art,
    /// Listen oder Pfad einer Datei) → null. Wirft nie.</summary>
    public static HintStandData? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<HintStandData>(json, Json.Web) is { Stand: { } s } data && IsComplete(s) ? data : null;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    // der Deserialisierer füllt fehlende Felder mit null, auch wo der Record keines zulässt
    private static bool IsComplete(HintStand s) =>
        s.Kind is not null && s.Files is not null && s.Names is not null
        && s.Files.All(f => f is { Path: not null, Type: not null }) && s.Names.All(n => n is not null);
}

/// <summary>Ein Projekt der Datei; <paramref name="Cwd"/> = cwd der Sitzung mit der spätesten Antwort (null, wenn unbekannt).</summary>
public sealed record HintProject(string Dir, string? Cwd);

/// <summary>Anzahl an einem Tag; <paramref name="Day"/> null = alle Tage vor <c>recentFrom</c> zusammen.</summary>
public sealed record HintDay(DateOnly? Day, long Count);

public sealed record HintCount(string Dir, string Rule, string Subject, IReadOnlyList<HintDay> Days, DateOnly LastDay, DateTimeOffset? LastAt,
    HintNumbers? Numbers);

/// <summary>Jüngster Stand einer Art im Projekt samt Modell der Grundlast-Antwort der Sitzung und deren höchstem Kontext (0 = unbekannt).</summary>
public sealed record HintStandFact(string Dir, string Kind, string SessionId, DateTimeOffset At, string Data, string? FirstModel, long ContextMax);

/// <summary>Alles, was die Hinweise aus <c>stats.db</c> brauchen, aus einer Lese-Transaktion.</summary>
public sealed record HintFacts(DateOnly RecentFrom, IReadOnlyList<HintProject> Projects, IReadOnlyList<HintCount> Counts,
    IReadOnlyList<HintStandFact> Stands);

// ---- Meldungen: Ergebnis von StatsHintBuilder ----

/// <summary>Die niedrigere Regel derselben Meldung: ihr Wert <paramref name="N"/>, bei
/// <paramref name="Disk"/> als untere Grenze von der Platte.</summary>
public sealed record HintAlso(string Rule, long N, bool Disk);

public sealed record HintItem(string Key, string Dir, string Rule, string Level, string Topic, string Subject, string? Name, string? Folder,
    DateOnly At, IReadOnlyList<HintDay>? Days, long? N, long? M, long? G, string? Unit, string? Window, string? Model, bool Disk,
    IReadOnlyList<string>? Names, int More, HintAlso? Also);

/// <summary>Alle Meldungen einer Gegenprobe in fester Reihenfolge; <paramref name="Projects"/> wie in <see cref="HintFacts"/>.</summary>
public sealed record HintReport(DateOnly RecentFrom, IReadOnlyList<HintProject> Projects, IReadOnlyList<HintItem> Items);
