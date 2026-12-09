// ArchiveDefaultPlace.cs – Standardort des Archivs, ob ihn dieses Cockpit automatisch einrichten darf, und ob dort Platz ist (Archiv-Standardort)
// Stand: 2026-12-03
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Zu wenig Platz für die erste Übernahme am Standardort: Laufwerk, freier Platz und Schätzung der ersten
/// Übernahme, je in Bytes.</summary>
public sealed record ArchiveRoom(string Drive, long FreeBytes, long EstimateBytes)
{
    /// <summary>Was frei sein muss: Schätzung plus <see cref="ArchiveSpace.LowBytes"/>.</summary>
    public long NeededBytes => EstimateBytes + ArchiveSpace.LowBytes;
}

public static class ArchiveDefaultPlace
{
    /// <summary>Faktor der Schätzung: Kopie plus Index, aus der Recherche aufgerundet.</summary>
    public const double EstimateFactor = 1.7;

    private static readonly EnumerationOptions AllFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    /// <summary>Standardort (Kopf): <paramref name="testDefault"/> (Wert von <c>--cockpit-archive-default</c>), sonst
    /// <c>‹localAppData›\ClaudeCockpit\archiv</c>.</summary>
    public static string Folder(string localAppData, string? testDefault) =>
        testDefault ?? ArchiveSchedule.SuggestedFolder(localAppData);

    /// <summary>Ob dieses Cockpit den Standardort automatisch einrichten darf: nur mit gültigen Optionen und entweder
    /// ohne Prüf-Option oder mit <c>--cockpit-archive-default</c>.</summary>
    public static bool AutoAllowed(LaunchOptions? options) =>
        options is not null && (options.ArchiveDefault is not null || !options.HasTestOptions);

    /// <summary>Geschätzte Größe der ersten Übernahme: <c>ceil(max(0, projectsBytes) × 1,7)</c>.</summary>
    public static long Estimate(long projectsBytes)
    {
        if (projectsBytes <= 0) return 0;
        var estimate = Math.Ceiling(projectsBytes * EstimateFactor);
        return estimate >= long.MaxValue ? long.MaxValue : (long)estimate;
    }

    /// <summary>Platzprüfung vor dem ersten Kopieren: null = reicht (<c>freeBytes − Schätzung ≥ LowBytes</c>), sonst
    /// Laufwerk, freier Platz und Schätzung.</summary>
    public static ArchiveRoom? Room(long projectsBytes, long freeBytes, string drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        var estimate = Estimate(projectsBytes);
        return (Int128)freeBytes - estimate >= ArchiveSpace.LowBytes ? null : new ArchiveRoom(drive, freeBytes, estimate);
    }

    /// <summary>Summe der Dateigrößen unter <paramref name="projectsDir"/>, rekursiv; null oder fehlend → 0.</summary>
    /// <exception cref="OperationCanceledException">wenn <paramref name="ct"/> abgebrochen ist (je Datei geprüft).</exception>
    public static long ProjectsBytes(string? projectsDir, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(projectsDir)) return 0;
        long sum = 0;
        try
        {
            var dir = new DirectoryInfo(projectsDir);
            if (!dir.Exists) return 0;
            foreach (var file in dir.EnumerateFiles("*", AllFiles))
            {
                ct.ThrowIfCancellationRequested();
                sum += file.Length;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Ordner verschwunden oder gesperrt: das bis dahin Gezählte gilt.
        }
        return sum;
    }

    /// <summary>Laufwerk von <paramref name="folder"/> ohne Trenner (<c>C:\a\b</c> → <c>C:</c>); ohne Wurzel der Ordner selbst.</summary>
    public static string DriveOf(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return Path.GetPathRoot(folder) is { Length: > 0 } root ? root.TrimEnd('\\', '/') : folder;
    }
}
