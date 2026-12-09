// FinalPath.cs – Endpfad einer geöffneten Datei bzw. eines Ordners (GetFinalPathNameByHandleW) für die Endpfad-Regel
//                der Vorschau, ihrer Bilder und der Ordnersuche
// Stand: 2026-10-25
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.App.Platform;

internal static unsafe partial class FinalPath
{
    private const uint FileNameNormalizedVolumeNameDos = 0x0;   // FILE_NAME_NORMALIZED | VOLUME_NAME_DOS
    private const uint FileShareAll = 0x7;                      // FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE
    private const uint OpenExisting = 3;                        // OPEN_EXISTING
    private const uint FileFlagBackupSemantics = 0x02000000;    // FILE_FLAG_BACKUP_SEMANTICS (Ordner)
    private const int InitialChars = 260;
    private const int MaxChars = 32_768;                        // längster Pfad unter Windows samt NUL
    private const int MaxAttempts = 3;                          // der Pfad kann zwischen zwei Aufrufen länger werden
    private const int MaxShortDirectoryPath = 248;              // MAX_PATH − 12 (Ordner), ab hier \\?\

    /// <summary>Endpfad der Datei bzw. des Ordners hinter <paramref name="handle"/> (Rohform); null bei einem Fehler.</summary>
    public static string? Of(SafeFileHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (handle.IsInvalid || handle.IsClosed) return null;
        try
        {
            var size = InitialChars;
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var buffer = new char[size];
                uint length;
                fixed (char* chars = buffer)
                    length = GetFinalPathNameByHandleW(handle, chars, (uint)buffer.Length, FileNameNormalizedVolumeNameDos);
                if (length == 0) return null;                                   // Fehler
                if (length < (uint)buffer.Length) return new string(buffer, 0, (int)length);
                if (length > MaxChars) return null;
                size = (int)length;                                             // nötige Größe samt NUL: neuer Puffer
            }
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;   // Handle inzwischen geschlossen
        }
    }

    /// <summary>
    /// Endpfad des Ordners <paramref name="checkedDir"/> (nach der Pfadregel geprüft); null, wenn er sich nicht öffnen
    /// lässt. Öffnet ohne Zugriffsrechte, mit allen Freigaben und FILE_FLAG_BACKUP_SEMANTICS (Aufgabentabelle 6B).
    /// </summary>
    public static string? OfDirectory(string checkedDir)
    {
        ArgumentNullException.ThrowIfNull(checkedDir);
        // Die App ist nicht longPathAware (app.manifest): Ab 248 Zeichen braucht CreateFileW die Form \\?\ – wie .NET sie
        // selbst ergänzt (MaxShortDirectoryPath). Der geprüfte Pfad ist schon normalisiert (Path.GetFullPath).
        var native = checkedDir.Length >= MaxShortDirectoryPath && !checkedDir.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\" + checkedDir
            : checkedDir;
        using var handle = CreateFileW(native, 0, FileShareAll, 0, OpenExisting, FileFlagBackupSemantics, 0);
        return handle.IsInvalid ? null : Of(handle);
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetFinalPathNameByHandleW(SafeFileHandle hFile, char* lpszFilePath, uint cchFilePath, uint dwFlags);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, nint hTemplateFile);
}
