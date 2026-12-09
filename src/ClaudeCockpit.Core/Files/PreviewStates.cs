// PreviewStates.cs – Zustände der Vorschau und ihrer Bilder, Zuordnung von Lesefehlern zu Zustand und Grund, Stand
//                    einer Datei für die Beobachtung offener Reiter
// Stand: 2026-12-06
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Files;

/// <summary>Stand einer Datei für die Beobachtung (aus <c>FileInfo.Refresh</c>); fehlt sie oder ist sie ein Ordner:
/// <c>default</c>.</summary>
public readonly record struct FileStamp(bool Exists, long Length, DateTime LastWriteUtc);

public static class PreviewStates
{
    /// <summary>Gelesen (Vorschau) bzw. gesendet (Bild).</summary>
    public const string Ok = "ok";

    /// <summary>Datei fehlt; Bild: jeder Lesefehler.</summary>
    public const string Missing = "missing";

    /// <summary>Gesperrt durch Pfadregel, Regel 13.6 oder die Endpfad-Regel; Vorschau auch Ordner und kein Zugriff.</summary>
    public const string Denied = "denied";

    /// <summary>Vorschau: gesperrt durch ein anderes Programm oder nicht lesbar; die Beobachtung liest neu.</summary>
    public const string Error = "error";

    /// <summary>Bild: kein PNG, JPEG, GIF oder WebP an den ersten Bytes.</summary>
    public const string Unsupported = "unsupported";

    /// <summary>Bild über 5 MiB oder über dem Budget des Reiters.</summary>
    public const string TooLarge = "too-large";

    /// <summary>
    /// Zustand und Grund einer Vorschau nach einem Fehler beim Öffnen oder Lesen (Kopf). <paramref name="isDirectory"/>
    /// wird nur gefragt, wenn es keine Sperre ist (Dateizugriff der App, im Hintergrund).
    /// </summary>
    public static (string State, string? Reason) OfReadError(Exception error, Func<bool> isDirectory)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(isDirectory);
        return error switch
        {
            _ when FileErrors.IsLocked(error) => (Error, HostTexts.PreviewLocked),
            _ when isDirectory() => (Denied, HostTexts.PreviewFolder),
            FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException => (Missing, null),
            _ when FileErrors.IsNoAccess(error) => (Denied, HostTexts.PreviewNoAccess),
            _ => (Error, HostTexts.PreviewUnreadable),
        };
    }

    /// <summary>Beobachtung: neu lesen bei anderem Stand oder nach „error“ (Kopf).</summary>
    public static bool NeedsReread(FileStamp? last, FileStamp now, string? lastState) =>
        last != now || lastState == Error;
}
