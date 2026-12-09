// GitHeadReader.cs – Branch eines Ordners aus .git\HEAD, ohne git zu starten
// Stand: 2026-11-09

using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.StartPage;

public static class GitHeadReader
{
    /// <summary>Branch von <paramref name="folder"/> oder null (kein git, losgelöster HEAD, unlesbar, gesperrter Pfad).</summary>
    public static string? TryReadBranch(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            if (UrlPolicy.CheckLocalPath(folder) is not { } checkedFolder) return null;
            var layout = GitRepository.Locate(checkedFolder, Directory.Exists, GitRepository.ReadSmallText);
            if (layout is null) return null;
            if (!SamePlace(layout.WorkTree, checkedFolder)) return null;   // nur der Ordner selbst, kein Elternordner
            var head = GitRepository.ReadSmallText(Path.Join(layout.GitDir, "HEAD"));
            return string.IsNullOrEmpty(head) ? null : GitRepository.BranchFromHead(head);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                      or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static bool SamePlace(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
