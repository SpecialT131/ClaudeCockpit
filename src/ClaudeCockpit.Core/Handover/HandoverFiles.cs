// Zweck: WriteAtomic (‹pfad›.tmp, Flush, File.Replace/File.Move mit drei Wiederholungen à 50 ms, Muster AutoTaskStore.WriteAtomic), ReadShared
//        (kleine Dateien mit FileShare.ReadWrite | Delete), ReadCapped (Standardeingabe mit Obergrenze), ListTop (jüngste *.md
//        direkt im Ordner, wirft nie) und MutexName je Sitzungsordner. Nur Framework-Aufrufe ohne Reflexion (Native AOT).
// Stand: 2026-12-21
using System.Security.Cryptography;
using System.Text;
using ClaudeCockpit.Core.SessionSwitch;

namespace ClaudeCockpit.Core.Handover;

public sealed record HandoverFileInfo(string Name, DateTimeOffset Modified);

public static class HandoverFiles
{
    public const int MaxStdinBytes = 16 * 1024 * 1024;
    public const int MaxSmallFileBytes = 1024 * 1024;
    private const int MoveRetries = 3;
    private const int MoveRetryDelayMs = 50;

    public static void WriteAtomic(string path, ReadOnlySpan<byte> bytes)
    {
        var tmp = path + ".tmp";
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        try
        {
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    // Ein vorhandenes Ziel ersetzt File.Replace (ReplaceFile): anders als File.Move(overwrite) gelingt das auch,
                    // während ein Leser die Datei mit FileShare.Delete offen hält (gemessen im Test, Move wirft „Zugriff verweigert“).
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                    return;
                }
                catch (FileNotFoundException) when (attempt < MoveRetries && File.Exists(tmp)) { }   // Ziel zwischen Prüfung und Ersetzen verschwunden
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < MoveRetries)
                {
                    Thread.Sleep(MoveRetryDelayMs);   // Virenscanner, Indexdienst oder ein Leser halten das Ziel kurz
                }
            }
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary><c>null</c> bei fehlender Datei, fehlendem Ordner oder Größe über <paramref name="maxBytes"/>; andere Fehler werfen.</summary>
    public static byte[]? ReadShared(string path, int maxBytes = MaxSmallFileBytes)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > maxBytes) return null;
            var buffer = new byte[(int)stream.Length];
            var read = 0;
            while (read < buffer.Length)
            {
                var n = stream.Read(buffer, read, buffer.Length - read);
                if (n == 0) break;
                read += n;
            }
            return read == buffer.Length ? buffer : buffer.AsSpan(0, read).ToArray();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    /// <summary>Liest bis zum Ende; über <paramref name="maxBytes"/> wird der Rest gelesen und verworfen, Ergebnis <c>null</c>.</summary>
    public static byte[]? ReadCapped(Stream input, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        var total = 0L;
        var over = false;
        int n;
        while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
        {
            total += n;
            if (over) continue;
            if (total > maxBytes) { over = true; continue; }
            buffer.Write(chunk, 0, n);
        }
        return over ? null : buffer.ToArray();
    }

    public static IReadOnlyList<HandoverFileInfo> ListTop(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*.md", SearchOption.TopDirectoryOnly)
                .Where(f => f.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
                .Select(f => new HandoverFileInfo(f.Name, new DateTimeOffset(SafeModified(f), TimeSpan.Zero)))
                .OrderByDescending(f => f.Modified)
                .Take(HandoverFolderScan.MaxFiles)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }

    private static DateTime SafeModified(FileInfo f)
    {
        try { return f.LastWriteTimeUtc; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    public static string MutexName(string sessionFolder)
    {
        ArgumentNullException.ThrowIfNull(sessionFolder);
        var full = Path.GetFullPath(sessionFolder).TrimEnd('\\', '/').ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(full));
        return "Local\\ClaudeCockpit.Handover." + Convert.ToHexString(hash, 0, 8);
    }
}
