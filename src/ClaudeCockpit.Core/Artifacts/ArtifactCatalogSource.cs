// ArtifactCatalogSource.cs – Quelle des Artefakt-Verzeichnisses (Projekt und Live-Bezüge) und der Takt, der sie abholt
// Stand: 2026-11-23
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Quelle des Verzeichnisses (Kopf): Projekt, für das der Dienst „Ganzes Projekt“ führt und nachliest, und die
/// Live-Bezüge seit dem letzten Abholen (älteste zuerst).</summary>
public interface IArtifactCatalogSource
{
    /// <summary>Claudes Projektordner, den der Dienst führen soll; null = gerade keiner bekannt.</summary>
    string? ProjectDir { get; }

    /// <summary>Live-Bezüge seit dem letzten Aufruf (älteste zuerst); danach sind sie abgeholt.</summary>
    IReadOnlyList<LiveCatalogRef> TakeRefs();

    /// <summary>Umfang eines Durchgangs über mehrere Projekte; null = nur
    /// <see cref="ProjectDir"/> wie bisher (Cockpit).</summary>
    CatalogScope? Sweep => null;
}

/// <summary>Umfang eines Durchgangs des Verzeichnisses über mehrere Projekte: die genannten
/// Projektordner (Claudes Ordnernamen, Reihenfolge des Aufrufers) oder alle (<paramref name="AllProjects"/>), dazu die
/// Projektordner, die die Liste der Zentrale kennt (<paramref name="Known"/>, Kandidaten für „alle“). Gleich nach Inhalt: <paramref name="ProjectDirs"/> ohne Groß/Klein, Doppel und Reihenfolge und <paramref name="AllProjects"/>;
/// <paramref name="Known"/> zählt nicht.</summary>
public sealed record CatalogScope(IReadOnlyList<string> ProjectDirs, bool AllProjects, IReadOnlyList<string> Known)
{
    private readonly IReadOnlyList<string> _projectDirs = Copy(ProjectDirs, nameof(ProjectDirs));
    private readonly IReadOnlyList<string> _known = Copy(Known, nameof(Known));

    /// <summary>Genannte Projektordner in der Reihenfolge des Aufrufers (eigene Kopie, Kopf).</summary>
    public IReadOnlyList<string> ProjectDirs
    {
        get => _projectDirs;
        init => _projectDirs = Copy(value, nameof(ProjectDirs));
    }

    /// <summary>Projektordner, die die Liste der Zentrale kennt (eigene Kopie; zählen nicht zur Gleichheit).</summary>
    public IReadOnlyList<string> Known
    {
        get => _known;
        init => _known = Copy(value, nameof(Known));
    }

    /// <summary>Kein Projekt.</summary>
    public static CatalogScope None { get; } = new([], false, []);

    /// <summary>Weder „alle“ noch ein genanntes Projekt.</summary>
    public bool IsEmpty => !AllProjects && ProjectDirs.Count == 0;

    public bool Equals(CatalogScope? other) =>
        other is not null && AllProjects == other.AllProjects
        && Normalized(ProjectDirs).SequenceEqual(Normalized(other.ProjectDirs), StringComparer.OrdinalIgnoreCase);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(AllProjects);
        foreach (var dir in Normalized(ProjectDirs)) hash.Add(dir, StringComparer.OrdinalIgnoreCase);
        return hash.ToHashCode();
    }

    /// <summary>Nur Zahlen, nie ein Projektordner (Kopf).</summary>
    public override string ToString() =>
        $"CatalogScope {{ ProjectDirs = {ProjectDirs.Count}, AllProjects = {AllProjects}, Known = {Known.Count} }}";

    // Vergleichsform: ohne null, ohne Doppel (Groß/Klein egal), sortiert. Jedes Mal neu – ein Zwischenspeicher ginge mit
    // „with“ in die Kopie über und passte dann nicht mehr zu deren ProjectDirs.
    private static IEnumerable<string> Normalized(IReadOnlyList<string> dirs) =>
        dirs.Where(d => d is not null).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);

    // Eigene, unveränderliche Kopie: Der Aufrufer (UI-Thread) darf seine Liste danach ändern,
    // während der Thread „Artefakt-Verzeichnis“ den Umfang liest; Gleichheit und Hash bleiben fest.
    private static IReadOnlyList<string> Copy(IReadOnlyList<string>? list, string name) =>
        list is null ? throw new ArgumentNullException(name) : Array.AsReadOnly(list.ToArray());
}

/// <summary>Quelle im Cockpit: der Tracker der Hauptsitzung (Kopf).</summary>
public sealed class TrackerCatalogSource(AgentTracker tracker) : IArtifactCatalogSource
{
    private readonly AgentTracker _tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));

    public string? ProjectDir => _tracker.MainProjectDir;

    public IReadOnlyList<LiveCatalogRef> TakeRefs() => _tracker.TakeCatalogRefs();
}

/// <summary>Ergebnis eines Takts: Bezüge je Projekt für je einen Commit, und ob das Projekt wechselte.</summary>
public sealed record CatalogIntake(IReadOnlyList<(string Project, IReadOnlyList<ArtifactRef> Refs)> Batches, bool ProjectChanged);

/// <summary>Takt des Verzeichnisses ohne Fenster (Kopf); nicht thread-sicher.</summary>
public sealed class ArtifactCatalogIntake
{
    /// <summary>Höchstens so viele Bezüge warten auf ein Projekt (wie AgentTracker.MaxCatalogRefs).</summary>
    public const int MaxHeldRefs = 5_000;

    private static readonly CatalogIntake Nothing = new([], false);
    private List<LiveCatalogRef>? _held;

    /// <summary>Projekt, das der Dienst führt (das zuletzt bekannte der Quelle).</summary>
    public string? Project { get; private set; }

    /// <summary>Bezüge, die noch auf ein Projekt warten.</summary>
    public int HeldCount => _held?.Count ?? 0;

    /// <summary>Holt Bezüge und Projekt aus <paramref name="source"/> (Kopf, Regeln wie bisher ArtifactCatalogService.Tick).</summary>
    public CatalogIntake Take(IArtifactCatalogSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var refs = source.TakeRefs();
        // Ein bekanntes Projekt bleibt, solange die Quelle kurz keins kennt (etwa zwischen Ende und Start nach /clear).
        var project = source.ProjectDir ?? Project;
        if (refs.Count > 0)
        {
            _held ??= [];
            _held.AddRange(refs);
            if (_held.Count > MaxHeldRefs) _held.RemoveRange(0, _held.Count - MaxHeldRefs);
        }
        IReadOnlyList<(string Project, IReadOnlyList<ArtifactRef> Refs)> batches = [];
        // Je Projekt: der Projektordner des Hooks, sonst der der Quelle; ohne beides warten sie. Gehaltene Bezüge
        // haben keinen eigenen Ordner, ohne neue Bezüge und ohne Projekt gibt es also nichts neu zu ordnen.
        if (_held is { Count: > 0 } held && (refs.Count > 0 || project is not null))
        {
            var (byProject, waiting) = LiveCatalogRef.ByProject(held, project);
            batches = byProject;
            _held = waiting.Count > 0 ? [.. waiting] : null;
        }
        var changed = project is not null && !string.Equals(project, Project, StringComparison.OrdinalIgnoreCase);
        if (changed) Project = project;
        return batches.Count == 0 && !changed ? Nothing : new CatalogIntake(batches, changed);
    }
}
