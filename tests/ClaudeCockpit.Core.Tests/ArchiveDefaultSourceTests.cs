// ArchiveDefaultSourceTests.cs – Quelltext-Test: die App rechnet den Standardort des Archivs an genau einer Stelle
// Stand: 2026-12-03
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class ArchiveDefaultSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    /// <summary>Quelltext ohne Zeilenkommentare (Kommentare dürfen die Namen nennen).</summary>
    private static string Code(string text) => LineComment().Replace(text, "");

    /// <summary>Relative Pfade der Quelldateien der App, deren Code <paramref name="needle"/> enthält.</summary>
    private static List<string> FilesContaining(string needle)
    {
        var root = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App");
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;
            if (Code(File.ReadAllText(file)).Contains(needle, StringComparison.Ordinal))
                found.Add(Path.GetRelativePath(root, file));
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    [Fact]
    public void App_rechnet_den_Standardort_nur_in_StartupState()
    {
        Assert.Empty(FilesContaining("SuggestedFolder("));
        Assert.Equal([Path.Combine("Hosting", "StartupState.cs")], FilesContaining("ArchiveDefaultPlace.Folder("));
        Assert.Equal([Path.Combine("Hosting", "StartupState.cs")], FilesContaining("ArchiveDefaultPlace.AutoAllowed("));
    }
}
