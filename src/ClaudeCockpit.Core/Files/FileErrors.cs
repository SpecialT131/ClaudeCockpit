// FileErrors.cs – eine Regel für die Dateifehler „gesperrt“ und „kein Zugriff“
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Files;

public static class FileErrors
{
    private const int SharingViolation = unchecked((int)0x80070020);   // ERROR_SHARING_VIOLATION (32)
    private const int LockViolation = unchecked((int)0x80070021);      // ERROR_LOCK_VIOLATION (33)

    /// <summary>Von einem anderen Programm gesperrt (Freigabe- bzw. Sperrverletzung, Kopf); vorübergehend.</summary>
    public static bool IsLocked(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error is IOException { HResult: SharingViolation or LockViolation };
    }

    /// <summary>Kein Zugriff auf Datei oder Ordner (<see cref="UnauthorizedAccessException"/>).</summary>
    public static bool IsNoAccess(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error is UnauthorizedAccessException;
    }
}
