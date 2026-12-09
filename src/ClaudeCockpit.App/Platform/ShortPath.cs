// ShortPath.cs – 8.3-Kurzpfad einer vorhandenen Datei (GetShortPathNameW) für den Befehl der Statuszeile
// Zweck: Ein Pfad mit Leerzeichen oder Umlauten (etwa der
//        Programmordner {autopf}\Claude Cockpit) braucht im Befehl statusLine.command Anführungszeichen, die ohne Git Bash
//        keine Shell von Claude gleich versteht; der Kurzpfad (bei der Installation nur für den Benutzer
//        …\AppData\Local\Programs\CLAUDE~1\…) kommt ohne sie aus. Entschieden wird
//        in Core (StatusLineSetup.ChooseCommand), hier nur abgefragt.
// Stand: 2026-11-11
using System.Runtime.InteropServices;

namespace ClaudeCockpit.App.Platform;

internal static unsafe partial class ShortPath
{
    private const int InitialChars = 260;
    private const int MaxChars = 32_768;   // längster Pfad unter Windows samt NUL
    private const int MaxAttempts = 3;     // der Pfad kann zwischen zwei Aufrufen länger werden

    /// <summary>Kurzpfad von <paramref name="path"/> (ohne Kurznamen derselbe Pfad); null bei einem Fehler.</summary>
    public static string? Of(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            var size = InitialChars;
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var buffer = new char[size];
                uint length;
                fixed (char* chars = buffer)
                    length = GetShortPathNameW(path, chars, (uint)buffer.Length);
                if (length == 0) return null;                                   // Fehler (fehlt, kein Zugriff, zu lang)
                if (length < (uint)buffer.Length) return new string(buffer, 0, (int)length);
                if (length > MaxChars) return null;
                size = (int)length;                                             // nötige Größe samt NUL: neuer Puffer
            }
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetShortPathNameW(string lpszLongPath, char* lpszShortPath, uint cchBuffer);
}
