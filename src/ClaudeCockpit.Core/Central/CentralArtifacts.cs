// CentralArtifacts.cs – reine Regeln der Zentrale für ihren Bereich „Artefakte“
// Zweck:
//        Stufe des Lesens nach Bereich und Lage der Zentrale, Takt der Prüfung der Datenversion je Stufe und der Umfang des
//        Durchgangs über Claudes Protokolle (welche Projekte die Zentrale nachliest).
// Stand: 2026-11-23
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Central;

/// <summary>Stufe, in der die Zentrale die Übersicht der Artefakte führt.</summary>
public enum ArtifactsStage
{
    /// <summary>Minimiert: keine Abfrage.</summary>
    Off,

    /// <summary>Nicht minimiert, Bereich nicht gezeigt oder Zentrale nicht aktiv: Datenversion alle 10 s.</summary>
    Watch,

    /// <summary>Bereich gezeigt, aktiv, nicht minimiert: Datenversion jede Sekunde, Nachlesen erlaubt.</summary>
    Live,
}

/// <summary>Regeln des Bereichs „Artefakte“ der Zentrale.</summary>
public static class CentralArtifacts
{
    /// <summary>Höchstzahl der Artefakte in der Übersicht.</summary>
    public const int MaxEntries = 1000;

    /// <summary>Höchstzahl der Bezüge je Artefakt in der Übersicht.</summary>
    public const int MaxRefs = 20;

    public const int TitleChars = 200;

    private static readonly TimeSpan WatchEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LiveEvery = TimeSpan.FromSeconds(1);

    /// <summary>Stufe aus Bereich und Lage (Kopf): minimiert Off; Bereich „Artefakte“ und aktiv Live; sonst Watch.</summary>
    public static ArtifactsStage StageFor(string area, bool minimized, bool active)
    {
        if (minimized) return ArtifactsStage.Off;
        return active && string.Equals(area, CentralAreas.Artifacts, StringComparison.Ordinal)
            ? ArtifactsStage.Live
            : ArtifactsStage.Watch;
    }

    /// <summary>Abstand der Prüfung der Datenversion: Live 1 s, Watch 10 s, Off keiner (null).</summary>
    public static TimeSpan? PollFor(ArtifactsStage stage) => stage switch
    {
        ArtifactsStage.Live => LiveEvery,
        ArtifactsStage.Watch => WatchEvery,
        _ => null,
    };

    /// <summary>Umfang des Durchgangs aus Bereich und Auswahl. <paramref name="scope"/> ist
    /// <see cref="CentralScopes"/> (null = keine Auswahl), <paramref name="key"/> Ordner bzw. Kennung der Auswahl,
    /// <paramref name="columns"/> die Kennungen der Zeilen im Nebeneinander in Spaltenfolge, <paramref name="known"/> die
    /// Projektordner, die die Liste der Zentrale kennt (nur für „alle“).</summary>
    public static CatalogScope ScopeFor(string area, string? scope, string? key, IReadOnlyList<string> columns,
        Func<string, string?, string?> projectDirOf, IEnumerable<string> known)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(projectDirOf);
        ArgumentNullException.ThrowIfNull(known);
        var inArtifacts = string.Equals(area, CentralAreas.Artifacts, StringComparison.Ordinal);
        switch (scope)
        {
            case CentralScopes.All when inArtifacts:
                return new CatalogScope([], true, [.. known.Where(k => !string.IsNullOrWhiteSpace(k))]);
            case CentralScopes.Project or CentralScopes.Session when key is not null:
                return One(projectDirOf(scope, key));
            case CentralScopes.Side when inArtifacts:
                var dirs = new List<string>();
                foreach (var column in columns)
                {
                    if (column is null || projectDirOf(CentralScopes.Session, column) is not { } dir || string.IsNullOrWhiteSpace(dir)) continue;
                    if (!dirs.Contains(dir, StringComparer.OrdinalIgnoreCase)) dirs.Add(dir);
                }
                return new CatalogScope(dirs, false, []);
            default:
                return CatalogScope.None;
        }
    }

    private static CatalogScope One(string? dir) =>
        string.IsNullOrWhiteSpace(dir) ? CatalogScope.None : new CatalogScope([dir], false, []);
}
