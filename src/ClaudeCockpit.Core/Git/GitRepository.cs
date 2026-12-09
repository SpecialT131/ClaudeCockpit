// GitRepository.cs – findet das Repository zu einem Ordner (Wurzel, git-Ordner, gemeinsamer git-Ordner) und liest den
//                    Branch aus HEAD, ohne git zu starten
// Stand: 2026-10-25
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Git;

public static class GitRepository
{
    /// <summary>Größte Datei, die <see cref="ReadSmallText"/> liest (<c>.git</c>, <c>commondir</c>, <c>HEAD</c>).</summary>
    private const int MaxSmallTextBytes = 4096;

    private const string HeadsPrefix = "refs/heads/";

    /// <summary>
    /// Repository zum geprüften Ordner <paramref name="checkedCwd"/> (Kopf der Datei). <paramref name="dirExists"/> und
    /// <paramref name="readSmallText"/> bekommen nur geprüfte Pfade; <paramref name="readSmallText"/> liefert null, wenn
    /// die Datei fehlt, und „“, wenn sie da, aber nicht lesbar ist. null: kein Repository oder eine gesperrte Stelle.
    /// </summary>
    public static GitLayout? Locate(string checkedCwd, Func<string, bool> dirExists, Func<string, string?> readSmallText)
    {
        ArgumentNullException.ThrowIfNull(dirExists);
        ArgumentNullException.ThrowIfNull(readSmallText);
        if (UrlPolicy.CheckLocalPath(checkedCwd) is not { } start) return null;

        for (var dir = TrimSeparator(start); dir is not null; dir = Parent(dir))
        {
            var dotGit = Path.Join(dir, ".git");
            if (dirExists(dotGit)) return new GitLayout(dir, dotGit, dotGit);
            if (readSmallText(dotGit) is not { } text) continue;   // keine .git-Datei: weiter aufwärts

            // Eine .git-Datei: gitdir oder Ende.
            if (GitDirOf(text) is not { } rawGitDir || Resolve(rawGitDir, dir) is not { } gitDir) return null;
            var common = readSmallText(Path.Join(gitDir, "commondir"));
            if (common is null) return new GitLayout(dir, gitDir, gitDir);
            var rawCommon = common.Trim();
            if (rawCommon.Length == 0 || Resolve(rawCommon, gitDir) is not { } commonDir) return null;
            return new GitLayout(dir, gitDir, commonDir);
        }
        return null;
    }

    /// <summary>Branch aus dem Inhalt von <c>HEAD</c>: „ref: refs/heads/x“ → „x“ (auch ohne Leerzeichen nach „ref:“,
    /// Leerraum am Rand entfällt); ein Hash (abgetrennt), ein anderer Verweis, ein leerer Name oder Steuerzeichen (git
    /// verbietet sie in Namen) → null.</summary>
    public static string? BranchFromHead(string headText)
    {
        ArgumentNullException.ThrowIfNull(headText);
        var text = headText.Trim();
        if (!text.StartsWith("ref:", StringComparison.Ordinal)) return null;
        var target = text[4..].TrimStart();
        if (!target.StartsWith(HeadsPrefix, StringComparison.Ordinal)) return null;
        var branch = target[HeadsPrefix.Length..];
        return branch.Length == 0 || branch.Any(char.IsControl) ? null : branch;
    }

    /// <summary>
    /// Inhalt einer kleinen Datei (geprüfter Pfad, höchstens 4 KiB) über <see cref="SmallTextFile.Read"/> (UTF-8,
    /// <c>FileShare.ReadWrite | FileShare.Delete</c>: git darf sie gleichzeitig schreiben oder ersetzen). null, wenn die
    /// Datei oder ihr Ordner fehlt; „“, wenn sie da, aber nicht lesbar ist (gesperrt, ein Ordner, zu groß, gerade
    /// gewachsen, Lesefehler) – der Leser für <see cref="Locate"/> und für <c>HEAD</c>.
    /// Wirft nie.
    /// </summary>
    public static string? ReadSmallText(string checkedPath) => SmallTextFile.Read(checkedPath, MaxSmallTextBytes) switch
    {
        (SmallTextResult.Ok, var text) => text,
        (SmallTextResult.Missing, _) => null,
        _ => "",
    };

    /// <summary>Pfad hinter „gitdir:“ (getrimmt); null ohne diesen Anfang oder mit leerem Pfad.</summary>
    private static string? GitDirOf(string text)
    {
        var t = text.Trim();
        if (!t.StartsWith("gitdir:", StringComparison.Ordinal)) return null;
        var p = t["gitdir:".Length..].Trim();
        return p.Length == 0 ? null : p;
    }

    /// <summary>Pfad aus einer git-Datei, relativ zu <paramref name="baseDir"/> aufgelöst und nach der Pfadregel; ein
    /// Pfad mit Wurzel (Laufwerk, „\“, UNC, Gerät) geht unverändert in die Pfadregel. Ohne „\“ am Ende.</summary>
    private static string? Resolve(string raw, string baseDir)
    {
        var candidate = Path.IsPathRooted(raw) ? raw : Path.Join(baseDir, raw);
        return UrlPolicy.CheckLocalPath(candidate) is { } ok ? TrimSeparator(ok) : null;
    }

    /// <summary>„\“ am Ende weg, außer bei einer Laufwerkswurzel (<c>C:\</c>).</summary>
    private static string TrimSeparator(string checkedPath) =>
        checkedPath.Length > 3 && checkedPath.EndsWith('\\') ? checkedPath.TrimEnd('\\') : checkedPath;

    /// <summary>Übergeordneter Ordner; null an der Laufwerkswurzel.</summary>
    private static string? Parent(string dir) => Path.GetDirectoryName(dir) is { Length: > 0 } parent ? parent : null;
}
