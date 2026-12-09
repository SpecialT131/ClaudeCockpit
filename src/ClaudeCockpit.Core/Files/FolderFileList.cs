// FolderFileList.cs – Dateiliste der Ordnersuche: Ausgabe von „git ls-files -z“ zerlegen und prüfen; Ordner, die der
//                     eigene Durchlauf ohne git auslässt
// Stand: 2026-10-25
using System.Collections.Frozen;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Files;

public static class FolderFileList
{
    /// <summary>Ordner, die der eigene Durchlauf ohne git auslässt (ohne Groß-/Kleinschreibung, unveränderlich).</summary>
    public static IReadOnlySet<string> SkippedFolders { get; } =
        new[] { ".git", "bin", "obj", "node_modules" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Zerlegt die Ausgabe von <c>git ls-files … -z</c> (Pfade relativ zum Arbeitsordner, <c>/</c> als Trenner, je
    /// Eintrag ein <c>\0</c>) in geprüfte, absolute Pfade: <c>/</c> → <c>\</c>, <see cref="SessionPaths.CheckFilePath"/>
    /// auf <c>Path.Join(cwd, eintrag)</c>, danach muss der Pfad unter dem Arbeitsordner liegen und darf nicht auf
    /// <c>\</c> enden (Ordner-Eintrag wie <c>nested/</c>). Doppelte (auch in anderer
    /// Schreibweise von A–Z, etwa Konflikt-Stufen; <see cref="SessionPaths.PathComparer"/>) fallen weg, die erste Reihenfolge bleibt. Der Arbeitsordner geht
    /// zur Sicherheit noch einmal durch die Pfadregel; gesperrt → leere Liste.
    /// </summary>
    public static IReadOnlyList<string> ParseLsFiles(string stdoutZ, string checkedCwd)
    {
        ArgumentNullException.ThrowIfNull(stdoutZ);
        var root = UrlPolicy.CheckLocalPath(checkedCwd);
        if (root is null || stdoutZ.Length == 0) return [];
        var prefixLength = root.EndsWith('\\') ? root.Length : root.Length + 1;

        var files = new List<string>();
        var seen = new HashSet<string>(SessionPaths.PathComparer);   // faltet nur A–Z, wie die Ordnergrenze
        foreach (var entry in stdoutZ.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // „:“ = Laufwerk („C:/abs.cs“) oder Datenstrom; „/“ bzw. „\“ am Anfang = gewurzelt (auch UNC).
            if (entry.Contains(':') || entry[0] is '/' or '\\') continue;

            var path = SessionPaths.CheckFilePath(Path.Join(root, entry.Replace('/', '\\')));
            if (path is null || !SessionPaths.IsUnder(path, root) || InGitFolder(path.AsSpan(prefixLength))) continue;
            // „\“ am Ende = Ordner: git meldet ein eingebettetes Repository als „nested/“; geprüft nach der Normalisierung, so fällt auch „a/...“ (→ C:\proj\a\) weg.
            if (path.EndsWith('\\')) continue;
            if (seen.Add(path)) files.Add(path);
        }
        return files;
    }

    /// <summary>Hat der relative, normalisierte Pfad ein Segment <c>.git</c> (ohne Groß-/Kleinschreibung)?</summary>
    private static bool InGitFolder(ReadOnlySpan<char> relative)
    {
        foreach (var range in relative.Split('\\'))
            if (relative[range].Equals(".git", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
