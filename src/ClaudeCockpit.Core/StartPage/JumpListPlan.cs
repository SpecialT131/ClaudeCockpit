// JumpListPlan.cs – Plan der Sprungliste (Rechtsklick auf das Symbol in der Taskleiste) aus der Ordnerliste
// Stand: 2026-12-22
using System.Text;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.StartPage;

/// <summary>Ein Eintrag der Sprungliste; <paramref name="Category"/> null = Aufgabenbereich ohne eigene Kategorie.</summary>
public sealed record JumpEntry(string Title, string Description, IReadOnlyList<string> Arguments, string? Category);

public static class JumpListPlan
{
    public const int MaxFolders = 10;
    public const string FolderCategory = "Zuletzt benutzte Ordner";
    private const string CwdOption = "--cockpit-cwd";

    public static IReadOnlyList<JumpEntry> Build(
        IReadOnlyList<RecentFolder> folders, Func<string, bool> directoryExists, IReadOnlyList<HiddenProject> hidden)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(directoryExists);
        ArgumentNullException.ThrowIfNull(hidden);
        var result = new List<JumpEntry>();
        foreach (var folder in folders)
        {
            if (result.Count == MaxFolders) break;
            if (HiddenProjects.IsHidden(hidden, folder) || !directoryExists(folder.Path)) continue;
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder.Path));
            result.Add(new JumpEntry(name.Length > 0 ? name : folder.Path, folder.Path,
                [CwdOption, folder.Path, LaunchOptions.FromStartOption, "--continue"], FolderCategory));
        }
        result.Add(new JumpEntry("Ordner öffnen …", "Claude Cockpit mit Ordnerwahl öffnen", ["--cockpit-pick-folder"], null));
        return result;
    }

    /// <summary>Argumentzeile (ohne Programm) für <c>JumpTask.Arguments</c>; hinter --cockpit-cwd bekommt der Ordner „\.“.</summary>
    public static string ArgumentLine(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var sb = new StringBuilder();
        for (var i = 0; i < arguments.Count; i++)
        {
            if (i > 0) sb.Append(' ');
            var arg = arguments[i];
            if (i > 0 && arguments[i - 1] == CwdOption)
                arg = Path.EndsInDirectorySeparator(arg) ? arg + "." : arg + @"\.";
            sb.Append(WindowsCommandLine.Quote(arg));
        }
        return sb.ToString();
    }
}
