// CentralStats.cs – reine Regeln der Zentrale für ihren Bereich „Statistik“
// Zweck:
//        Stufe des Zählens nach Bereich und Lage der Zentrale, Grenze, ab der Tage einzeln gezeigt werden, Takt der Übersicht
//        während eines Durchgangs und die Projekte, die der Durchgang zuerst zählt.
// Stand: 2026-11-24
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Central;

/// <summary>Regeln des Bereichs „Statistik“ der Zentrale.</summary>
public static class CentralStats
{
    /// <summary>Tage, die die Übersicht einzeln zeigt.</summary>
    public const int RecentDays = 40;

    /// <summary>Abstand neuer Übersichten während eines Durchgangs.</summary>
    public static readonly TimeSpan OverviewEvery = TimeSpan.FromSeconds(5);

    /// <summary>Stufe aus Bereich und Lage: minimiert Off; Bereich „Statistik“ und aktiv Live; sonst Watch.</summary>
    public static ArtifactsStage StageFor(string area, bool minimized, bool active)
    {
        if (minimized) return ArtifactsStage.Off;
        return active && string.Equals(area, CentralAreas.Stats, StringComparison.Ordinal)
            ? ArtifactsStage.Live
            : ArtifactsStage.Watch;
    }

    /// <summary>Erster Tag, der einzeln gezeigt wird: der Tag von <paramref name="now"/> in <paramref name="tz"/> minus
    /// <see cref="RecentDays"/> Tage.</summary>
    public static DateOnly RecentFrom(DateTimeOffset now, TimeZoneInfo tz)
    {
        ArgumentNullException.ThrowIfNull(tz);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime).AddDays(-RecentDays);
    }

    /// <summary>Projektordner der Auswahl, die der Durchgang zuerst zählt: über
    /// <see cref="CentralArtifacts.ScopeFor"/> im Bereich „Artefakte“; Parameter wie dort.</summary>
    public static IReadOnlyList<string> FirstProjects(string? scope, string? key, IReadOnlyList<string> columns,
        Func<string, string?, string?> projectDirOf, IEnumerable<string> known) =>
        CentralArtifacts.ScopeFor(CentralAreas.Artifacts, scope, key, columns, projectDirOf, known).ProjectDirs;
}
