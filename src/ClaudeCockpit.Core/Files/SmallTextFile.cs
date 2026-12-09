// SmallTextFile.cs – der eine Leser kleiner Textdateien in Core (Dateien von git und Claude, die ein anderes Programm
//                    gleichzeitig schreiben oder ersetzen darf)
// Zweck: vorher zwei Leser mit demselben Kern – GitRepository.ReadSmallText
//        und AgentTracker.ReadSmallText. Beide bilden ihre bisherigen Antworten aus dem Ergebnis hier.
// Stand: 2026-10-25
using System.Security;
using System.Text;

namespace ClaudeCockpit.Core.Files;

/// <summary>Ergebnis von <see cref="SmallTextFile.Read"/>.</summary>
public enum SmallTextResult
{
    /// <summary>Gelesen; der Text liegt bei.</summary>
    Ok,
    /// <summary>Datei oder ihr Ordner fehlt.</summary>
    Missing,
    /// <summary>Beim Öffnen größer als die Grenze; nicht gelesen.</summary>
    TooLarge,
    /// <summary>Vorhanden, aber nicht lesbar: gesperrt, ein Ordner, kein Zugriff, Lesefehler oder gerade gewachsen.</summary>
    Unreadable,
}

public static class SmallTextFile
{
    /// <summary>Liest die Datei unter <paramref name="checkedPath"/> (geprüfter Pfad) mit höchstens
    /// <paramref name="maxBytes"/> Bytes (Kopf); <c>Text</c> nur bei <see cref="SmallTextResult.Ok"/>.</summary>
    public static (SmallTextResult Result, string? Text) Read(string checkedPath, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(checkedPath);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        try
        {
            using var stream = new FileStream(checkedPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            if (length > maxBytes) return (SmallTextResult.TooLarge, null);
            var buffer = new byte[length + 1];   // ein Byte mehr: erkennt, dass die Datei seit dem Öffnen gewachsen ist
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0) total += read;
            return total > length ? (SmallTextResult.Unreadable, null) : (SmallTextResult.Ok, Encoding.UTF8.GetString(buffer, 0, total));
        }
        catch (FileNotFoundException) { return (SmallTextResult.Missing, null); }
        catch (DirectoryNotFoundException) { return (SmallTextResult.Missing, null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or SecurityException)
        {
            return (SmallTextResult.Unreadable, null);
        }
    }
}
