// ArchiveConfigEdit.cs – Werte für config.json beim Ändern der Ablageorte im Archivfenster
// Zweck: Dialog „Ablageorte …“: Standardort setzen, Ort eines Projekts setzen oder entfernen,
//        nach einem Verschieben nachtragen. Liefert die Schlüssel für ConfigStore.SaveJsonValues (rein, ohne Datei; das
//        Fenster schreibt sie auf dem Thread-Pool).
// Stand: 2026-12-04
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Archive;

public static class ArchiveConfigEdit
{
    public const string FolderKey = "archive.folder";
    public const string ProjectsKey = "archive.projects";
    public const string FormerKey = "archive.formerFolders";

    /// <summary>Standardort auf <paramref name="folder"/> setzen. <paramref name="effectiveDefault"/> = bisher geltender
    /// Standardort (auch der vorgeschlagene mit vorhandenem Archiv, ArchiveSchedule.Locations), sonst null.</summary>
    public static IReadOnlyList<KeyValuePair<string, JsonNode?>> SetDefault(CockpitConfig c, string? effectiveDefault, string folder,
        bool moved, Func<string, bool> hasArchive)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(hasArchive);
        var target = Required(folder);
        var old = Clean(effectiveDefault);
        var projects = c.ArchiveProjects.ToList();
        var bent = moved && Bend(projects, old, target, skip: -1);   // Projekte am selben Ort ziehen mit
        var remaining = projects.Select(p => Clean(p.Folder)).OfType<string>().Append(target).ToList();
        var former = Former(c, old, target, moved, remaining, hasArchive);
        var values = new List<KeyValuePair<string, JsonNode?>> { Pair(FolderKey, JsonValue.Create(target)) };
        if (bent) values.Add(Pair(ProjectsKey, Projects(projects)));
        values.Add(Pair(FormerKey, Strings(former)));
        return values;
    }

    /// <summary>Standardort (<paramref name="isDefault"/>) bzw. Ort des Projekts <paramref name="project"/> ohne Verschieben auf
    /// <paramref name="folder"/> setzen – mit dem geltenden Standardort aus <paramref name="c"/> (<see cref="EffectiveDefault"/>),
    /// also aus der Konfiguration beim Schreiben, nicht vom Zeitpunkt einer Frage (Kopf). <paramref name="defaultFolder"/> =
    /// Standardort (StartupState.ArchiveDefaultFolder). <paramref name="hasArchive"/> greift auf die Platte zu: nicht auf dem
    /// UI-Thread aufrufen.</summary>
    public static IReadOnlyList<KeyValuePair<string, JsonNode?>> SetWithoutMove(CockpitConfig c, string defaultFolder, bool isDefault,
        string? project, string folder, Func<string, bool> hasArchive)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(defaultFolder);
        ArgumentNullException.ThrowIfNull(hasArchive);
        if (!isDefault && project is null) throw new ArgumentException("Projekt fehlt.", nameof(project));
        var effectiveDefault = EffectiveDefault(c, defaultFolder, hasArchive);
        return isDefault
            ? SetDefault(c, effectiveDefault, folder, moved: false, hasArchive)
            : SetProject(c, effectiveDefault, project!, folder, moved: false, hasArchive);
    }

    /// <summary>Ort des Projekts <paramref name="projectPath"/> setzen (neu oder geändert).</summary>
    public static IReadOnlyList<KeyValuePair<string, JsonNode?>> SetProject(CockpitConfig c, string? effectiveDefault, string projectPath,
        string folder, bool moved, Func<string, bool> hasArchive)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(hasArchive);
        var path = UrlPolicy.CheckLocalPath(projectPath) ?? throw new ArgumentException("Ungültiger Projektpfad.", nameof(projectPath));
        var target = Required(folder);
        var projects = c.ArchiveProjects.ToList();
        var at = projects.FindIndex(p => SamePath(p.Path, path));
        var old = at >= 0 ? Clean(projects[at].Folder) : null;
        if (at >= 0) projects[at] = new ArchiveProject(projects[at].Path, target);
        else projects.Add(new ArchiveProject(path, target));
        // Mit Verschieben liegt das ganze Archiv am Ziel; andere Projekte und der Standardort am selben Ort zeigen danach auch dorthin, sonst würden sie stumm nicht mehr archiviert.
        string? currentDefault = Clean(c.ArchiveFolder) ?? Clean(effectiveDefault);
        var defaultMoves = moved && old is not null && !Same(old, target) && Same(currentDefault, old);
        if (moved) Bend(projects, old, target, skip: at);
        if (defaultMoves) currentDefault = target;
        var remaining = projects.Select(p => Clean(p.Folder)).Append(currentDefault).OfType<string>().ToList();
        var former = Former(c, old, target, moved, remaining, hasArchive);
        var values = new List<KeyValuePair<string, JsonNode?>> { Pair(ProjectsKey, Projects(projects)) };
        if (defaultMoves) values.Add(Pair(FolderKey, JsonValue.Create(target)));
        values.Add(Pair(FormerKey, Strings(former)));
        return values;
    }

    /// <summary>Ort des Projekts <paramref name="projectPath"/> entfernen (zurück zum Standardort); unbekannt → leer.</summary>
    public static IReadOnlyList<KeyValuePair<string, JsonNode?>> RemoveProject(CockpitConfig c, string? effectiveDefault,
        string projectPath, Func<string, bool> hasArchive)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(hasArchive);
        var projects = c.ArchiveProjects.ToList();
        var at = projects.FindIndex(p => SamePath(p.Path, projectPath));
        if (at < 0) return [];
        var old = Clean(projects[at].Folder);
        projects.RemoveAt(at);
        var remaining = projects.Select(p => Clean(p.Folder)).Append(Clean(effectiveDefault)).OfType<string>().ToList();
        var former = Former(c, old, null, moved: false, remaining, hasArchive);
        return [Pair(ProjectsKey, Projects(projects)), Pair(FormerKey, Strings(former))];
    }

    /// <summary>Nach erfolgreichem Verschieben von <paramref name="from"/> nach <paramref name="to"/>: jetzige Orte, die
    /// <paramref name="from"/> waren, auf <paramref name="to"/>. Ist das Ziel danach ein jetziger Ort, fallen
    /// <paramref name="from"/> und <paramref name="to"/> aus archive.formerFolders; sonst war <paramref name="from"/> ein
    /// früherer Ort, und <paramref name="to"/> tritt an seine Stelle.
    /// <paramref name="effectiveDefault"/> = geltender Standardort wie bei <see cref="SetDefault"/> (auch der vorgeschlagene
    /// mit Archiv bei leerem archive.folder): war er <paramref name="from"/>, wird archive.folder = <paramref name="to"/>. Leer, wenn nichts zu ändern ist.</summary>
    public static IReadOnlyList<KeyValuePair<string, JsonNode?>> AfterMove(CockpitConfig c, string? effectiveDefault, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(c);
        var source = Required(from);
        var target = Required(to);
        var values = new List<KeyValuePair<string, JsonNode?>>();
        var currentDefault = Clean(c.ArchiveFolder) ?? Clean(effectiveDefault);
        var wasCurrent = Same(currentDefault, source) || c.ArchiveProjects.Any(p => Same(Clean(p.Folder), source));
        var targetCurrent = wasCurrent || Same(currentDefault, target) || c.ArchiveProjects.Any(p => Same(Clean(p.Folder), target));
        if (Same(currentDefault, source)) values.Add(Pair(FolderKey, JsonValue.Create(target)));
        if (c.ArchiveProjects.Any(p => Same(Clean(p.Folder), source)))
            values.Add(Pair(ProjectsKey, Projects(c.ArchiveProjects.Select(p => Same(Clean(p.Folder), source) ? p with { Folder = target } : p))));
        var former = new List<string>();
        var placed = false;
        foreach (var f in c.ArchiveFormerFolders)
        {
            var clean = Clean(f);
            if (Same(clean, source) || Same(clean, target))
            {
                if (!targetCurrent && !placed)
                {
                    former.Add(target);   // an der Stelle des alten Orts
                    placed = true;
                }
                continue;
            }
            former.Add(f);
        }
        if (!targetCurrent && !placed) former.Add(target);   // früherer Ort nur dieser Sitzung (nicht in der Liste)
        if (!former.SequenceEqual(c.ArchiveFormerFolders, StringComparer.Ordinal)) values.Add(Pair(FormerKey, Strings(former)));
        return values;
    }

    /// <summary>Geltender Standardort wie <see cref="ArchiveSchedule.Locations"/>: archive.folder, sonst bei eingeschaltetem
    /// Archiv der vorgeschlagene Ordner, wenn dort schon ein Archiv liegt; sonst null.</summary>
    public static string? EffectiveDefault(CockpitConfig c, string suggestedFolder, Func<string, bool> hasArchive)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(hasArchive);
        return Clean(c.ArchiveFolder) ?? (c.ArchiveEnabled && hasArchive(suggestedFolder) ? Clean(suggestedFolder) : null);
    }

    /// <summary>archive-move: den geltenden Standardort **vor** dem Verschieben bestimmen, dann <paramref name="move"/>
    /// verschieben lassen (ArchiveService.MoveAsync). Danach liegt am vorgeschlagenen Ort kein Archiv mehr, und ein
    /// stillschweigender Standardort fiele weg. Die gelieferten Werte rechnet
    /// <see cref="AfterMove"/> aus der Konfiguration beim Schreiben. <paramref name="hasArchive"/> greift auf die Platte zu:
    /// nicht auf dem UI-Thread aufrufen.</summary>
    public static async Task<ArchiveMoveOutcome> MoveAsync(CockpitConfig c, string suggestedFolder, Func<string, bool> hasArchive,
        string from, string to, Func<string, string, Task<ArchiveMoveResult>> move)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(move);
        var source = Required(from);
        var target = Required(to);
        var effectiveDefault = EffectiveDefault(c, suggestedFolder, hasArchive);
        var result = await move(source, target).ConfigureAwait(false);
        return new ArchiveMoveOutcome(result, latest => AfterMove(latest, effectiveDefault, source, target));
    }

    // Projekte (außer Index skip), deren Ort old ist, auf target; true, wenn sich etwas geändert hat.
    private static bool Bend(List<ArchiveProject> projects, string? old, string target, int skip)
    {
        if (old is null || Same(old, target)) return false;
        var bent = false;
        for (var i = 0; i < projects.Count; i++)
        {
            if (i == skip || !Same(Clean(projects[i].Folder), old)) continue;
            projects[i] = projects[i] with { Folder = target };
            bent = true;
        }
        return bent;
    }

    /// <summary>Schreiben mit einem zweiten Versuch. null = gespeichert, sonst der Grund des zweiten Versuchs.</summary>
    public static string? SaveWithRetry(Func<string?> save)
    {
        ArgumentNullException.ThrowIfNull(save);
        return save() is null ? null : save();
    }

    private static List<string> Former(CockpitConfig c, string? old, string? target, bool moved, IReadOnlyList<string> remaining,
        Func<string, bool> hasArchive)
    {
        var former = c.ArchiveFormerFolders.Where(f => !Same(Clean(f), target)).ToList();
        if (old is null || Same(old, target)) return former;
        if (moved)
            return former.Where(f => !Same(Clean(f), old)).ToList();
        if (!remaining.Any(r => Same(r, old)) && !former.Any(f => Same(Clean(f), old)) && hasArchive(old))
            former.Add(old);
        return former;
    }

    private static string Required(string folder) =>
        ArchiveLocations.CleanFolder(folder) ?? throw new ArgumentException("Ungültiger Ablageort.", nameof(folder));

    private static string? Clean(string? folder) => folder is null ? null : ArchiveLocations.CleanFolder(folder);

    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool SamePath(string? a, string? b)
    {
        var x = UrlPolicy.CheckLocalPath(a);
        var y = UrlPolicy.CheckLocalPath(b);
        return x is not null && y is not null
               && string.Equals(Path.TrimEndingDirectorySeparator(x), Path.TrimEndingDirectorySeparator(y), StringComparison.OrdinalIgnoreCase);
    }

    private static KeyValuePair<string, JsonNode?> Pair(string key, JsonNode? value) => new(key, value);

    private static JsonArray Strings(IEnumerable<string> items) => new(items.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray());

    private static JsonArray Projects(IEnumerable<ArchiveProject> projects) =>
        new(projects.Select(p => (JsonNode?)new JsonObject { ["path"] = p.Path, ["folder"] = p.Folder }).ToArray());
}

/// <summary>Ergebnis von <see cref="ArchiveConfigEdit.MoveAsync"/>: das Verschieben und die Werte für config.json, gerechnet
/// aus der Konfiguration beim Schreiben (nur nach Erfolg schreiben).</summary>
public sealed record ArchiveMoveOutcome(ArchiveMoveResult Result,
    Func<CockpitConfig, IReadOnlyList<KeyValuePair<string, JsonNode?>>> Values);
