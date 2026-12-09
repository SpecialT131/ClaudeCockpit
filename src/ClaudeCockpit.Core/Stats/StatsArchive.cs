// StatsArchive.cs – Lage der Ablageorte des Agenten-Archivs für die Statistik
// Stand: 2026-11-24
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Stats;

public static class StatsArchive
{
    /// <summary>Hat mindestens einer der <paramref name="folders"/> einen Ordner <c>sessions</c> oder <c>gepackt</c> (Kopf)?</summary>
    public static bool Readable(IReadOnlyList<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        foreach (var f in folders)
        {
            if (ArchiveLocations.CleanFolder(f) is not { } folder) continue;
            try
            {
                if (Directory.Exists(Path.Combine(folder, ArchiveStore.SessionsFolderName))
                    || Directory.Exists(Path.Combine(folder, ArchivePacker.PackedFolderName)))
                    return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Ort nicht lesbar: er zählt nicht
            }
        }
        return false;
    }
}
