// RecentFolderStore.cs – Datei der gemeinsamen Ordnerliste unter einem benannten Mutex
// Zweck: Alle Cockpits des Benutzers teilen
//        %LOCALAPPDATA%\ClaudeCockpit\recent-folders.json (Rauchtests eine eigene Datei über --cockpit-recent-folders);
//        jedes trägt bei jedem Start von Claude seinen Ordner ein, Startseite und Sprungliste lesen sie. Nie config.json.
//        Format und Logik der Liste: RecentFolders; Mutex, Lesen und atomares Schreiben: MutexFile (seit 2026-12-22 dort,
//        auch für HiddenProjectStore).
// Stand: 2026-12-22
namespace ClaudeCockpit.Core.StartPage;

/// <summary>Datei der Ordnerliste unter dem Mutex <see cref="MutexName"/>. Regeln im Kopf der
/// Datei.</summary>
public static class RecentFolderStore
{
    /// <summary>Benannter Mutex, unter dem jedes Cockpit die Ordnerliste liest, ändert und schreibt.</summary>
    public const string MutexName = @"Local\ClaudeCockpit.RecentFolders";

    private const string FileName = "recent-folders.json";

    /// <summary><c>‹localAppData›\ClaudeCockpit\recent-folders.json</c>.</summary>
    public static string DefaultPath(string localAppData)
    {
        ArgumentNullException.ThrowIfNull(localAppData);
        return Path.Combine(localAppData, "ClaudeCockpit", FileName);
    }

    /// <summary>Die Liste aus <paramref name="path"/>, ohne Mutex; fehlt, nicht lesbar, kaputt oder zu groß → leer.</summary>
    public static IReadOnlyList<RecentFolder> Read(string path) =>
        RecentFolders.FromJson(MutexFile.Read(path, RecentFolders.MaxJsonLength));

    /// <summary>
    /// Liest die Liste unter dem Mutex <see cref="MutexName"/>, wendet <paramref name="change"/> an, schreibt sie und
    /// liefert das Ergebnis; null, wenn der Mutex nicht binnen <paramref name="mutexWait"/> frei wird oder die Datei
    /// nicht lesbar bzw. nicht schreibbar ist. Synchron (Mutex an den Thread gebunden).
    /// </summary>
    public static IReadOnlyList<RecentFolder>? Update(
        string path, Func<IReadOnlyList<RecentFolder>, IReadOnlyList<RecentFolder>> change, TimeSpan mutexWait) =>
        Update(path, change, mutexWait, MutexName);

    /// <summary>Wie die öffentliche Überladung, aber unter dem Mutex <paramref name="mutexName"/> (nur Tests).</summary>
    internal static IReadOnlyList<RecentFolder>? Update(
        string path, Func<IReadOnlyList<RecentFolder>, IReadOnlyList<RecentFolder>> change, TimeSpan mutexWait,
        string mutexName)
    {
        ArgumentNullException.ThrowIfNull(change);
        IReadOnlyList<RecentFolder>? updated = null;
        var written = MutexFile.Update(path, mutexName, mutexWait, RecentFolders.MaxJsonLength, text =>
        {
            updated = change(RecentFolders.FromJson(text));
            ArgumentNullException.ThrowIfNull(updated, nameof(change));
            return RecentFolders.ToJson(updated);
        });
        return written ? updated : null;
    }
}
