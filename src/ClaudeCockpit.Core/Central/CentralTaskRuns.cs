// CentralTaskRuns.cs – Regeln der Liste der Aufgabenläufe, die die Zentrale an die Seite schickt
// Stand: 2026-11-28
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Central;

/// <summary>Regeln der Liste der Aufgabenläufe in der Zentrale (Regeln im Kopf der Datei).</summary>
public static class CentralTaskRuns
{
    /// <summary>Höchstzahl der Einträge je Nachricht.</summary>
    public const int MaxSent = 5000;

    /// <summary>Die höchstens <paramref name="max"/> Einträge mit dem jüngsten Start, jüngster zuerst.</summary>
    public static IReadOnlyList<AutoTaskSessionEntry> Newest(IReadOnlyList<AutoTaskSessionEntry> runs, int max = MaxSent)
    {
        ArgumentNullException.ThrowIfNull(runs);
        return runs.Select((r, i) => (r, i)).OrderByDescending(x => x.r.Started).ThenByDescending(x => x.i)
            .Take(Math.Max(0, max)).Select(x => x.r).ToList();
    }

    /// <summary>Kennung der Sitzung → Ordner der Aufgabe zur Zeit des Laufs.</summary>
    public static IReadOnlyDictionary<string, string> Folders(IReadOnlyList<AutoTaskSessionEntry> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in runs.OrderBy(r => r.Started)) result[r.SessionId] = r.Folder;
        return result;
    }

    /// <summary>Ob einer der Läufe in <paramref name="folders"/> (<see cref="Folders"/>) in diesem Ordner lief (beide normalisiert,
    /// Groß-/Kleinschreibung egal). Nur für Ordner aus der Liste der Aufgabensitzungen (Bereich „Dateien“).</summary>
    public static bool HasFolder(IReadOnlyDictionary<string, string> folders, string? folder)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return CentralSessionBook.NormalizeFolder(folder) is { } normalized
               && folders.Values.Any(f => string.Equals(CentralSessionBook.NormalizeFolder(f), normalized, StringComparison.OrdinalIgnoreCase));
    }
}
