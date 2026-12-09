// LogFileAppender.cs – hängt eine fertige Protokollzeile atomar an eine Datei, auch bei mehreren Prozessen
// Zweck: Alle Cockpits und die Zentrale schreiben in dieselbe Tagesdatei. Mit FileMode.Append und FileAccess.Write
//        setzt .NET die Schreibposition selbst (Ende beim Öffnen); schreiben zwei Prozesse gleichzeitig, überschreibt
//        eine Zeile die andere. Hier wird die Datei nur mit FILE_APPEND_DATA (ohne FILE_WRITE_DATA) geöffnet: Windows
//        ignoriert dann die Schreibposition und hängt jeden Schreibaufruf am aktuellen Ende an (WriteFile,
//        Dokumentation „Handle nur mit FILE_APPEND_DATA“). Jede Zeile geht in einem Schreibaufruf hinaus.
// Stand: 2026-11-22
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;

namespace ClaudeCockpit.Core.Logging;

[SupportedOSPlatform("windows")]
public static class LogFileAppender
{
    /// <summary>Hängt <paramref name="bytes"/> in einem Schreibaufruf ans Ende von <paramref name="path"/> (legt die Datei an). Wirft nie.</summary>
    public static bool TryAppend(string path, ReadOnlySpan<byte> bytes)
    {
        try
        {
            using var stream = new FileInfo(path).Create(
                FileMode.Append, FileSystemRights.AppendData, FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1, FileOptions.None, fileSecurity: null);   // 1 = ohne Puffer: genau ein WriteFile je Zeile
            stream.Write(bytes);
            return true;
        }
        catch (Exception)
        {
            return false; // Bewusst alles: Das Protokoll darf nie beenden, was es protokolliert.
        }
    }
}
