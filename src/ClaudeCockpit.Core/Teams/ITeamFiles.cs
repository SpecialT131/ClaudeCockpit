// ITeamFiles.cs – Zugriff auf Claudes Team- und Aufgabendateien, nur lesend
// Zweck: Der Tracker liest im Poll (UI-Thread, höchstens alle 1 s) teams\session-‹8›\config.json, die
//        Aufgabendateien und tasks\session-‹8›\.session-list; Tests ersetzen den Zugriff durch einen Schein (FakeTeamFiles). ListEntries liefert Länge und
//        Schreibzeit mit, damit der Tracker nur geänderte Dateien öffnet.
// Stand: 2026-10-28
using System.Security;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Teams;

/// <summary>Eine Datei im Ordner einer Aufgabenliste oder eines Teams.</summary>
/// <param name="Name">Dateiname ohne Pfad.</param>
/// <param name="Length">Länge in Bytes.</param>
/// <param name="LastWriteUtc">Letzte Schreibzeit (UTC).</param>
public sealed record TeamFileInfo(string Name, long Length, DateTime LastWriteUtc);

/// <summary>Lesender Zugriff auf Claudes Team- und Aufgabendateien. Alle Pfade sind vom Aufrufer geprüft.</summary>
public interface ITeamFiles
{
    /// <summary>Text der Datei; null, wenn sie fehlt, zu groß, gesperrt, ein Ordner oder gerade gewachsen ist.</summary>
    string? ReadSmall(string checkedPath);

    /// <summary>Namen der Dateien direkt im Ordner (ohne Pfad, ohne Unterordner), Reihenfolge ohne Gewähr. Drei Fälle:
    /// die Namen; leer, wenn der Ordner fehlt oder leer ist; null bei einem Fehler beim Auflisten (etwa kein Zugriff
    /// oder eine Datei statt eines Ordners) – der Aufrufer behält dann seinen letzten Stand.</summary>
    IReadOnlyList<string>? ListFiles(string checkedDirectory);

    /// <summary>Wie <see cref="ListFiles"/> (auch leer bzw. null), dazu Länge und letzte Schreibzeit je Datei.</summary>
    IReadOnlyList<TeamFileInfo>? ListEntries(string checkedDirectory);
}

/// <summary>Zugriff auf die echten Dateien; nur lesend.</summary>
public sealed class TeamFiles : ITeamFiles
{
    /// <summary>Größte Datei, die gelesen wird (256 KiB).</summary>
    public const int MaxBytes = 262_144;

    /// <summary>Höchstzahl der Dateien je Auflistung.</summary>
    public const int MaxListed = 1000;

    /// <summary>Nur die Dateien direkt im Ordner, auch versteckte. <c>IgnoreInaccessible</c> aus: Sonst liefert ein Ordner
    /// ohne Leserecht still eine leere Aufzählung statt <see cref="UnauthorizedAccessException"/> und wäre von einem leeren Ordner nicht zu unterscheiden.</summary>
    private static readonly EnumerationOptions DirectChildren = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
    };

    public string? ReadSmall(string checkedPath)
    {
        var (result, text) = SmallTextFile.Read(checkedPath, MaxBytes);
        return result == SmallTextResult.Ok ? text : null;
    }

    public IReadOnlyList<string>? ListFiles(string checkedDirectory)
    {
        ArgumentNullException.ThrowIfNull(checkedDirectory);
        try
        {
            return Directory.EnumerateFiles(checkedDirectory, "*", DirectChildren)
                            .Take(MaxListed)
                            .Select(path => Path.GetFileName(path))
                            .ToList();
        }
        catch (DirectoryNotFoundException)
        {
            return [];                                                  // Ordner fehlt (auch unter einer Datei)
        }
        catch (Exception e) when (IsListingError(e))
        {
            return null;
        }
    }

    public IReadOnlyList<TeamFileInfo>? ListEntries(string checkedDirectory)
    {
        ArgumentNullException.ThrowIfNull(checkedDirectory);
        try
        {
            return new DirectoryInfo(checkedDirectory).EnumerateFiles("*", DirectChildren)
                                                      .Take(MaxListed)
                                                      .Select(f => new TeamFileInfo(f.Name, f.Length, f.LastWriteTimeUtc))
                                                      .ToList();
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception e) when (IsListingError(e))
        {
            return null;
        }
    }

    private static bool IsListingError(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;
}
