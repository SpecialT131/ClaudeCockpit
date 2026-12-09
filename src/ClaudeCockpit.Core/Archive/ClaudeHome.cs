// ClaudeHome.cs – wo Claudes Projektordner (Protokolle) liegt
// Zweck: Quelle des Agenten-Archivs. Vorrang: Option --cockpit-archive-source, dann CLAUDE_CONFIG_DIR, dann
//        USERPROFILE\.claude; Ergebnis <wurzel>\projects nach UrlPolicy.CheckLocalPath, sonst null.
//        Die Option darf den Ordner „projects“ selbst oder dessen Elternordner nennen. Kein Dateisystemzugriff.
//        RootOf (Claudes Ordner zu projects) und Contains (ein Ablageort darin wird nie angefasst) – eine
//        Regel für ArchiveSync und ArchiveSite.
// Stand: 2026-11-06
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Archive;

public static class ClaudeHome
{
    public static string? ProjectsDir(string? sourceOverride, Func<string, string?> env)
    {
        ArgumentNullException.ThrowIfNull(env);

        var config = env("CLAUDE_CONFIG_DIR");
        var profile = env("USERPROFILE");
        var root = !string.IsNullOrWhiteSpace(sourceOverride) ? sourceOverride
            : !string.IsNullOrWhiteSpace(config) ? config
            : !string.IsNullOrWhiteSpace(profile) ? Path.Combine(profile, ".claude")
            : null;
        if (root is null) return null;

        var checkedRoot = UrlPolicy.CheckLocalPath(root);
        if (checkedRoot is null) return null;

        var trimmed = checkedRoot.TrimEnd('\\', '/');
        if (string.Equals(Path.GetFileName(trimmed), "projects", StringComparison.OrdinalIgnoreCase))
            return UrlPolicy.CheckLocalPath(trimmed);
        return UrlPolicy.CheckLocalPath(Path.Combine(trimmed, "projects"));
    }

    /// <summary>Claudes Ordner zu <paramref name="projectsDir"/>: dessen Elternordner; liegt <c>projects</c> direkt auf
    /// einem Laufwerk, <c>projects</c> selbst (sonst gälte das ganze Laufwerk als Claudes Ordner).</summary>
    public static string RootOf(string projectsDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectsDir);
        var projects = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectsDir));
        var parent = Path.GetDirectoryName(projects);
        return parent is null || string.Equals(Path.GetPathRoot(parent), parent, StringComparison.OrdinalIgnoreCase)
            ? projects
            : parent;
    }

    /// <summary>Liegt <paramref name="folder"/> in <paramref name="claudeRoot"/> (oder ist er es)? Vergleich der
    /// Zeichenketten ohne Groß-/Kleinschreibung; beide Pfade normalisiert der Aufrufer.</summary>
    public static bool Contains(string claudeRoot, string folder)
    {
        ArgumentNullException.ThrowIfNull(claudeRoot);
        ArgumentNullException.ThrowIfNull(folder);
        var withSlash = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        return withSlash.StartsWith(Path.TrimEndingDirectorySeparator(claudeRoot) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }
}
