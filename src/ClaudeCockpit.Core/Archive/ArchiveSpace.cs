// ArchiveSpace.cs – Urteil über freien Platz am Ablageort
// Zweck: Ab 10 GiB frei „Ok“, darunter „Low“ (Warnung), unter 2 GiB „Paused“ (Kopieren pausiert).
//        EnoughForPack: Verdichten braucht Platz für eine zweite Kopie der Datenbank plus die Pause-Reserve.
//        FreeBytesOf: freier Platz am Laufwerk eines Ordners (DriveInfo; Netzpfad oder Fehler → unbekannt), für die
//        temporären Kopien gepackter Archive, VACUUM und das Verschieben eines Ortes.
// Stand: 2026-11-06
namespace ClaudeCockpit.Core.Archive;

public enum ArchiveSpaceState { Ok, Low, Paused }

public static class ArchiveSpace
{
    public const long LowBytes = 10L << 30;
    public const long PauseBytes = 2L << 30;

    public static ArchiveSpaceState Judge(long freeBytes) =>
        freeBytes < PauseBytes ? ArchiveSpaceState.Paused
        : freeBytes < LowBytes ? ArchiveSpaceState.Low
        : ArchiveSpaceState.Ok;

    public static bool EnoughForPack(long databaseBytes, long freeBytes) =>
        databaseBytes >= 0 && freeBytes - databaseBytes >= PauseBytes;

    /// <summary>Freier Platz für den Nutzer am Laufwerk von <paramref name="folder"/>; null = unbekannt (Netzpfad, Fehler).</summary>
    public static long? FreeBytesOf(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            return string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
