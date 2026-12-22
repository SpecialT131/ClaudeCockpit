// HiddenProjectStore.cs – Datei der ausgeblendeten Projekte unter einem benannten Mutex
// Stand: 2026-12-22
namespace ClaudeCockpit.Core.StartPage;

/// <summary>Datei der ausgeblendeten Projekte unter dem Mutex <see cref="MutexName"/> (Regeln im Kopf der Datei).</summary>
public static class HiddenProjectStore
{
    /// <summary>Benannter Mutex, unter dem die Zentrale die Datei liest, ändert und schreibt.</summary>
    public const string MutexName = @"Local\ClaudeCockpit.HiddenProjects";

    private const string FileName = "hidden-projects.json";

    /// <summary>Der Pfad neben der Ordnerliste <paramref name="recentFoldersPath"/>.</summary>
    public static string PathBeside(string recentFoldersPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(recentFoldersPath);
        return Path.Combine(Path.GetDirectoryName(recentFoldersPath) ?? "", FileName);
    }

    /// <summary>Die Liste aus <paramref name="path"/>, ohne Mutex; fehlt, nicht lesbar, kaputt oder zu groß → leer.</summary>
    public static IReadOnlyList<HiddenProject> Read(string path) =>
        HiddenProjects.FromJson(MutexFile.Read(path, HiddenProjects.MaxJsonLength));

    /// <summary>Wendet <paramref name="change"/> unter dem Mutex an und liefert das Ergebnis; null, wenn der Mutex nicht
    /// binnen <paramref name="mutexWait"/> frei wird oder die Datei nicht lesbar bzw. nicht schreibbar ist. Synchron.</summary>
    public static IReadOnlyList<HiddenProject>? Update(
        string path, Func<IReadOnlyList<HiddenProject>, IReadOnlyList<HiddenProject>> change, TimeSpan mutexWait) =>
        Update(path, change, mutexWait, MutexName);

    /// <summary>Wie die öffentliche Überladung, aber unter dem Mutex <paramref name="mutexName"/> (nur Tests).</summary>
    internal static IReadOnlyList<HiddenProject>? Update(
        string path, Func<IReadOnlyList<HiddenProject>, IReadOnlyList<HiddenProject>> change, TimeSpan mutexWait,
        string mutexName)
    {
        ArgumentNullException.ThrowIfNull(change);
        IReadOnlyList<HiddenProject>? updated = null;
        var written = MutexFile.Update(path, mutexName, mutexWait, HiddenProjects.MaxJsonLength, text =>
        {
            updated = change(HiddenProjects.FromJson(text));
            ArgumentNullException.ThrowIfNull(updated, nameof(change));
            return HiddenProjects.ToJson(updated);
        });
        return written ? updated : null;
    }
}
