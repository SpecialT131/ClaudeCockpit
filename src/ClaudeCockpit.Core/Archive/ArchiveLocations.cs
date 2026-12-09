// ArchiveLocations.cs – welcher Ablageort gilt für eine Sitzung
// Zweck: Standardort plus Ort je Projekt (archive.folder, archive.projects). FolderFor wählt den längsten
//        passenden Projektpfad (ganze Ordnernamen, Groß/klein egal), sonst den Standardort. Ungültige Pfade
//        (UNC, relativ, Gerätepfade; UrlPolicy.CheckLocalPath) werden ausgelassen. Kein Dateisystemzugriff. CleanFolder gibt die Form der Orte nach außen.
// Stand: 2026-11-06
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Archive;

public sealed class ArchiveLocations
{
    private readonly string? _default;
    private readonly List<(string Prefix, string Folder)> _projects = [];

    public ArchiveLocations(string? defaultFolder, IReadOnlyList<ArchiveProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        _default = Clean(defaultFolder);
        foreach (var p in projects)
        {
            var path = UrlPolicy.CheckLocalPath(p?.Path);
            var folder = Clean(p?.Folder);
            if (path is null || folder is null) continue;
            _projects.Add((WithSlash(path), folder));
        }

        var all = new List<string>();
        if (_default is not null) all.Add(_default);
        all.AddRange(_projects.Select(p => p.Folder));
        Folders = all.Distinct(StringComparer.OrdinalIgnoreCase).ToList().AsReadOnly();
    }

    public IReadOnlyList<string> Folders { get; }

    public bool HasAny => Folders.Count > 0;

    public string? FolderFor(string? cwd)
    {
        var full = UrlPolicy.CheckLocalPath(cwd);
        if (full is not null)
        {
            var withSlash = WithSlash(full);
            string? best = null;
            var bestLen = -1;
            foreach (var (prefix, folder) in _projects)
            {
                if (prefix.Length > bestLen && withSlash.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    best = folder;
                    bestLen = prefix.Length;
                }
            }
            if (best is not null) return best;
        }
        return _default;
    }

    /// <summary>Ein Ordner in der Form, in der <see cref="Folders"/> ihn nennt (Pfadregel, ohne Trenner am Ende außer
    /// an der Laufwerkswurzel); ungültig → null.</summary>
    public static string? CleanFolder(string? folder) => Clean(folder);

    private static string WithSlash(string p) => p.EndsWith('\\') ? p : p + "\\";

    // Ohne abschließenden Backslash (außer Laufwerkswurzel), damit gleiche Orte gleich aussehen.
    private static string? Clean(string? p) =>
        UrlPolicy.CheckLocalPath(p) is { } full && full.Length > 3 ? full.TrimEnd((char)92) : UrlPolicy.CheckLocalPath(p);
}
