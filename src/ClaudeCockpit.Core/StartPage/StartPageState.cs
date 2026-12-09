// StartPageState.cs – Ordneransicht der Startseite: Ordnerliste mit Name, Branch und Vorhandensein
// Stand: 2026-11-09
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.StartPage;

/// <summary>Ein Ordner der Startseite, wie ihn die Seite bekommt.</summary>
public sealed record StartFolderView(string Path, string Name, string? Branch, DateTimeOffset LastUsed, bool Exists);

public static class StartPageState
{
    public static IReadOnlyList<StartFolderView> Folders(IReadOnlyList<RecentFolder> list, Func<string, bool> directoryExists,
        Func<string, string?> branchOf)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(directoryExists);
        ArgumentNullException.ThrowIfNull(branchOf);
        var views = new List<StartFolderView>(list.Count);
        foreach (var folder in list)
        {
            var exists = directoryExists(folder.Path);
            var name = HostTexts.FolderName(folder.Path);
            views.Add(new StartFolderView(folder.Path, name.Length == 0 ? folder.Path : name,
                exists ? branchOf(folder.Path) : null, folder.LastUsed, exists));
        }
        return views;
    }
}
