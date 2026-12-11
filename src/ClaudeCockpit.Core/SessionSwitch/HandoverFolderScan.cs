// Zweck: Liest nur *.md direkt im Berichtsordner (keine Unterordner), die 50 jüngsten nach Änderungszeit, von jeder die
//        letzten 4 KiB (UTF-8 mit Ersatzzeichen, ein angeschnittenes erstes Zeichen wird verworfen) und die Fertig-Marke
//        daraus. Der Ordner ist relativ zum Projekt oder absolut, nur nach UrlPolicy.CheckLocalPath, nie UNC, nie ein
//        Netzlaufwerk (Prüfung ohne Zugriff auf den Ordner). Geöffnet wird mit FileShare.ReadWrite | Delete (Claude
//        schreibt weiter); eine nicht lesbare Datei wird übersprungen; nichts wirft, nichts wird geschrieben.
//        Dateinamen bleiben im Host, nie an die Seite oder ins Protokoll. Läuft nie auf dem UI-Thread (liest die Platte).
// Stand: 2026-12-10
using System.Text;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.SessionSwitch;

public enum HandoverFolderState { Ok, Missing, Invalid }

/// <param name="FileName">Nur im Host; nie an Seite oder Protokoll.</param>
public sealed record HandoverFile(string FileName, DateTimeOffset Modified, string? MarkSessionId);

/// <param name="Files">Jüngste zuerst.</param>
public sealed record HandoverScanResult(HandoverFolderState State, IReadOnlyList<HandoverFile> Files, DateTimeOffset ScannedAt);

public static class HandoverFolderScan
{
    public const int MaxFiles = 50;

    /// <summary>Der geprüfte absolute Ordner oder <c>null</c> (leer, abgelehnt, UNC, Netzlaufwerk). Kein Zugriff auf den Ordner.</summary>
    public static string? Resolve(string projectPath, string folder, Func<string, bool> isNetworkDrive)
    {
        ArgumentNullException.ThrowIfNull(isNetworkDrive);
        if (string.IsNullOrWhiteSpace(folder)) return null;
        string combined;
        try
        {
            // Ein absoluter Ordner gewinnt; UNC und Laufwerk ohne Pfad lehnt CheckLocalPath ab.
            combined = Path.IsPathRooted(folder) ? folder : Path.Combine(projectPath ?? "", folder);
        }
        catch (ArgumentException) { return null; }
        if (UrlPolicy.CheckLocalPath(combined) is not { } path) return null;
        try { return isNetworkDrive(path) ? null : path; }
        catch (Exception e) when (e is ArgumentException or IOException) { return null; }
    }

    /// <summary>Prüft den Berichtsordner; wirft nie.</summary>
    public static HandoverScanResult Run(string projectPath, string folder, Func<string, bool> isNetworkDrive, DateTimeOffset now)
    {
        if (Resolve(projectPath, folder, isNetworkDrive) is not { } path)
            return new HandoverScanResult(HandoverFolderState.Invalid, [], now);
        try
        {
            if (!Directory.Exists(path)) return new HandoverScanResult(HandoverFolderState.Missing, [], now);
            var candidates = new DirectoryInfo(path).EnumerateFiles("*.md", SearchOption.TopDirectoryOnly)
                .Where(f => f.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
                .Select(f => (File: f, Modified: SafeModified(f)))
                .OrderByDescending(x => x.Modified)
                .Take(MaxFiles)
                .ToList();
            var files = new List<HandoverFile>(candidates.Count);
            foreach (var (file, modified) in candidates)
            {
                if (ReadTail(file.FullName) is not { } tail) continue; // nicht lesbar: überspringen
                files.Add(new HandoverFile(file.Name, new DateTimeOffset(modified, TimeSpan.Zero), HandoverMark.Read(tail)));
            }
            return new HandoverScanResult(HandoverFolderState.Ok, files, now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new HandoverScanResult(HandoverFolderState.Missing, [], now);
        }
    }

    private static DateTime SafeModified(FileInfo f)
    {
        try { return f.LastWriteTimeUtc; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    private static string? ReadTail(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            var cut = length > HandoverMark.TailBytes;
            var count = (int)Math.Min(length, HandoverMark.TailBytes);
            if (cut) stream.Seek(length - count, SeekOrigin.Begin);
            var buffer = new byte[count];
            var read = 0;
            while (read < count)
            {
                var n = stream.Read(buffer, read, count - read);
                if (n == 0) break;
                read += n;
            }
            var text = new UTF8Encoding(false, false).GetString(buffer, 0, read);
            return cut && text.Length > 0 ? text[1..] : text; // angeschnittenes erstes Zeichen verwerfen
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
