// ArchiveCopy.cs – eine Datei der Quelle ins Archiv kopieren (Teil der Übernahme, ArchiveSync)
// Zweck: .jsonl nur bis zum letzten \n, außer die Datei ist seit ArchiveSync.SettleTime (10 min) unverändert; dann samt
//        Rest ohne Zeilenende. Ist die Kopie ein Anfang der Quelle (Kopf und Stück vor ihrem Ende je
//        4096 Bytes gleich), wird der Zuwachs angehängt. Sonst entsteht eine frühere Fassung: erst die Quelle ganz nach
//        <ziel>.cockpit-part kopieren und auf die Platte schreiben, dann die bisherige Kopie umbenennen
//        (<name>.fassung-<JJJJMMTT-hhmmss>.jsonl, UTC, bei gleichem Namen -2, -3 …), den Eintrag sofort nachführen und
//        die neue Kopie an ihren Platz stellen. Andere Dateien über .cockpit-part ersetzen.
//        Ein Abbruch nimmt die laufende Datei zurück. Fehler der Quelle (ArchiveSourceException) und gesperrte
//        Zieldateien (ArchiveTargetFileException, Win32-Fehler 5, 32, 33) überspringen nur die Datei;
//        IsDiskFull erkennt einen vollen Datenträger (112, 39, SQLITE_FULL). Die Quelle wird nur mit FileAccess.Read
//        und FileShare.ReadWrite | FileShare.Delete geöffnet.
// Stand: 2026-12-07
using System.Buffers;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Eine Datei der Quelle mit Ziel, Länge und Änderungszeit vom Planen; Estimate = erwartete Bytes.</summary>
internal sealed record ArchiveFileJob(string Source, string Rel, string Dest, bool IsLog, long Length, long Mtime, long Estimate);

/// <summary>Die Quelle ist verschwunden, kürzer geworden oder gerade nicht lesbar: Datei auslassen.</summary>
internal sealed class ArchiveSourceException(Exception? inner = null) : Exception("Quelle nicht lesbar.", inner); // de: Protokoll

/// <summary>Eine einzelne Datei im Archiv ist gesperrt oder verweigert den Zugriff: Datei auslassen.</summary>
internal sealed class ArchiveTargetFileException(Exception inner) : Exception("Datei im Archiv gesperrt.", inner); // de: Protokoll

internal sealed class ArchiveCopy(string sessionsRoot, TimeProvider time, Action<long> advance, Action<string> versionCreated)
{
    private const int ChunkBytes = 1 << 20;
    private const int MinBuffer = 4096;

    /// <summary>Kopiert eine Datei; Ergebnis: geschriebene Bytes, <c>null</c> = nichts zu schreiben.</summary>
    public long? Copy(SqliteTransaction tx, ArchiveFileJob file, CancellationToken ct) =>
        file.IsLog ? CopyLog(tx, file, ct) : CopyOther(tx, file, ct);

    public static bool IsDiskFull(Exception e) =>
        Win32Code(e) is 112 or 39 || e is SqliteException { SqliteErrorCode: 13 };

    public static bool IsFileLock(Exception e) =>
        e is UnauthorizedAccessException || Win32Code(e) is 5 or 32 or 33;

    // Win32-Fehlercode aus einem HRESULT 0x8007xxxx, sonst -1.
    internal static int Win32Code(Exception e) =>
        e is IOException && ((uint)e.HResult >> 16) == 0x8007 ? e.HResult & 0xFFFF : -1;

    private long? CopyLog(SqliteTransaction tx, ArchiveFileJob file, CancellationToken ct)
    {
        using var source = OpenSource(file.Source);
        var length = Math.Min(file.Length, SourceLength(source));
        var settled = file.Mtime <= time.GetUtcNow().UtcTicks - ArchiveSync.SettleTime.Ticks;
        var end = settled ? length : LastLineEnd(source, length);
        var record = ReadRecord(tx, file.Rel);
        var versions = record?.Versions ?? 0;
        var have = LengthOf(file.Dest);

        if (have >= 0)
        {
            var (head, tail) = CopyEdges(file.Dest, have, record);
            if (length >= have && Same(source, head, 0) && Same(source, tail, have - tail.Length))
            {
                // Die Kopie ist ein Anfang der Quelle: anhängen, oder warten, solange nur eine halbe Zeile dazukam.
                var edges = new Edges(head, tail);
                long? written = null;
                if (end > have)
                {
                    Append(file.Dest, source, have, end, edges, ct);
                    written = end - have;
                }
                Save(tx, file.Rel, Math.Max(end, have), file.Mtime, edges.Head, edges.Tail, versions, file.Length);
                return written;
            }
            if (end == 0) return null;   // neu geschrieben, aber noch ohne ganze Zeile: abwarten

            var fresh = new Edges([], []);
            var part = WritePart(file.Dest, source, end, end, fresh, flush: true, ct).Part;
            try
            {
                var version = VersionPath(file.Dest);
                TargetFile(() => File.Move(file.Dest, version));
                versions++;
                versionCreated(Path.GetRelativePath(sessionsRoot, version));
                Save(tx, file.Rel, 0, 0, [], [], versions, 0);   // Zwischenstand: die alte Kopie ist jetzt Fassung
                TargetFile(() => File.Move(part, file.Dest, overwrite: false));
            }
            catch
            {
                TryRun(() => File.Delete(part));
                throw;
            }
            Save(tx, file.Rel, end, file.Mtime, fresh.Head, fresh.Tail, versions, file.Length);
            return end;
        }

        if (end == 0) return null;   // noch keine ganze Zeile
        var edgesNew = new Edges([], []);
        var newPart = WritePart(file.Dest, source, end, end, edgesNew, flush: true, ct).Part;
        try
        {
            TargetFile(() => File.Move(newPart, file.Dest, overwrite: false));
        }
        catch
        {
            TryRun(() => File.Delete(newPart));
            throw;
        }
        Save(tx, file.Rel, end, file.Mtime, edgesNew.Head, edgesNew.Tail, versions, file.Length);
        return end;
    }

    private long? CopyOther(SqliteTransaction tx, ArchiveFileJob file, CancellationToken ct)
    {
        using var source = OpenSource(file.Source);
        var (part, copied) = WritePart(file.Dest, source, -1, file.Length, null, flush: false, ct);
        try
        {
            TargetFile(() => File.Move(part, file.Dest, overwrite: true));
        }
        catch
        {
            TryRun(() => File.Delete(part));
            throw;
        }
        Save(tx, file.Rel, copied, file.Mtime, null, null, 0, file.Length);
        return copied;
    }

    // Kopf und Endstück der Kopie: aus dem Eintrag, wenn die Länge der Kopie dazu passt; sonst (Absturz zwischen
    // Schreiben und Eintrag, Datenbank neu, Kopie von außen geändert) aus der Kopie selbst.
    private static (byte[] Head, byte[] Tail) CopyEdges(string dest, long have, Record? record)
    {
        var edge = (int)Math.Min(ArchiveSync.CompareBytes, have);
        if (record is { Head: { } h, Tail: { } t } && record.Size == have && h.Length == edge && t.Length == edge)
            return (h, t);
        using var copy = TargetFile(() =>
            File.OpenHandle(dest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var head = new byte[edge];
        var tail = new byte[edge];
        if (ReadFull(copy, head, 0) != edge || ReadFull(copy, tail, have - edge) != edge)
            throw new ArchiveTargetFileException(new IOException("Kopie im Archiv kürzer als erwartet.")); // de: Protokoll
        return (head, tail);
    }

    private string VersionPath(string dest)
    {
        var dir = Path.GetDirectoryName(dest)!;
        var name = Path.GetFileNameWithoutExtension(dest);
        var ext = Path.GetExtension(dest);
        var stamp = time.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(dir, $"{name}{ArchiveSync.VersionMarker}{stamp}{ext}");
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(dir, $"{name}{ArchiveSync.VersionMarker}{stamp}-{i}{ext}");
        return path;
    }

    private void Append(string dest, SafeFileHandle source, long from, long to, Edges edges, CancellationToken ct)
    {
        using var copy = TargetFile(() => new FileStream(dest, FileMode.Open, FileAccess.Write, FileShare.Read, bufferSize: 1));
        copy.Position = from;
        try
        {
            CopyRange(source, from, to, to - from, copy, edges, ct);
        }
        catch
        {
            TryRun(() => copy.SetLength(from));   // halbes Anhängen zurücknehmen
            throw;
        }
    }

    // Kopiert nach <ziel>.cockpit-part (to = -1: bis zum Ende der Quelle); der Aufrufer benennt um. Ein Fehler beim
    // Anlegen des Ordners gilt dem Ort, nicht der Datei.
    private (string Part, long Copied) WritePart(string dest, SafeFileHandle source, long to, long sizeHint, Edges? edges,
        bool flush, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var part = dest + ArchiveSync.PartSuffix;
        try
        {
            using var stream = TargetFile(() => new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1));
            var copied = CopyRange(source, 0, to, sizeHint, stream, edges, ct);
            if (flush) stream.Flush(flushToDisk: true);
            return (part, copied);
        }
        catch
        {
            TryRun(() => File.Delete(part));
            throw;
        }
    }

    private long CopyRange(SafeFileHandle source, long from, long to, long sizeHint, FileStream dest, Edges? edges,
        CancellationToken ct)
    {
        var size = (int)Math.Clamp(to >= 0 ? to - from : sizeHint, MinBuffer, ChunkBytes);
        var buffer = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            var pos = from;
            while (to < 0 || pos < to)
            {
                ct.ThrowIfCancellationRequested();
                var want = to < 0 ? size : (int)Math.Min(size, to - pos);
                var n = ReadSource(source, buffer.AsSpan(0, want), pos);
                if (n == 0)
                {
                    if (to < 0) break;
                    throw new ArchiveSourceException();   // Quelle kürzer geworden
                }
                dest.Write(buffer, 0, n);
                edges?.Add(buffer.AsSpan(0, n));
                pos += n;
                advance(n);
            }
            return pos - from;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // ── Quelle (nur lesend) ─────────────────────────────────────────────────────────────────────────────────

    private static SafeFileHandle OpenSource(string path)
    {
        try
        {
            return File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ArchiveSourceException(e);
        }
    }

    private static long SourceLength(SafeFileHandle source)
    {
        try
        {
            return RandomAccess.GetLength(source);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArchiveSourceException(e);
        }
    }

    private static int ReadSource(SafeFileHandle source, Span<byte> buffer, long offset)
    {
        try
        {
            return RandomAccess.Read(source, buffer, offset);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArchiveSourceException(e);
        }
    }

    private static int ReadSourceFull(SafeFileHandle source, Span<byte> buffer, long offset)
    {
        try
        {
            return ReadFull(source, buffer, offset);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArchiveSourceException(e);
        }
    }

    private static int ReadFull(SafeFileHandle handle, Span<byte> buffer, long offset)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = RandomAccess.Read(handle, buffer[total..], offset + total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    // Position nach dem letzten \n vor length; 0 = keine ganze Zeile.
    private static long LastLineEnd(SafeFileHandle source, long length)
    {
        var buffer = new byte[64 * 1024];
        var pos = length;
        while (pos > 0)
        {
            var n = (int)Math.Min(buffer.Length, pos);
            var start = pos - n;
            if (ReadSourceFull(source, buffer.AsSpan(0, n), start) != n) throw new ArchiveSourceException();
            var i = buffer.AsSpan(0, n).LastIndexOf((byte)'\n');
            if (i >= 0) return start + i + 1;
            pos = start;
        }
        return 0;
    }

    private static bool Same(SafeFileHandle source, byte[] expected, long offset)
    {
        if (expected.Length == 0) return true;
        if (offset < 0) return false;
        var actual = new byte[expected.Length];
        return ReadSourceFull(source, actual, offset) == expected.Length && actual.AsSpan().SequenceEqual(expected);
    }

    // ── Ziel ────────────────────────────────────────────────────────────────────────────────────────────────

    internal static long LengthOf(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? info.Length : -1;
    }

    private static T TargetFile<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception e) when (IsFileLock(e))
        {
            throw new ArchiveTargetFileException(e);
        }
    }

    private static void TargetFile(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (IsFileLock(e))
        {
            throw new ArchiveTargetFileException(e);
        }
    }

    private static void TryRun(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // ── archive.db ──────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Record(long Size, byte[]? Head, byte[]? Tail, long Versions);

    private static Record? ReadRecord(SqliteTransaction tx, string rel)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT size, head, tail, versions FROM files WHERE rel = $rel;";
        cmd.Parameters.AddWithValue("$rel", rel);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        return new Record(
            reader.IsDBNull(0) ? -1 : reader.GetInt64(0),
            reader.IsDBNull(1) ? null : (byte[])reader.GetValue(1),
            reader.IsDBNull(2) ? null : (byte[])reader.GetValue(2),
            reader.IsDBNull(3) ? 0 : reader.GetInt64(3));
    }

    private static void Save(SqliteTransaction tx, string rel, long size, long mtime, byte[]? head, byte[]? tail,
        long versions, long sourceLength)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO files(rel, size, mtime, head, tail, versions, srclen) " +
            "VALUES ($rel, $size, $mtime, $head, $tail, $versions, $srclen) " +
            "ON CONFLICT(rel) DO UPDATE SET size = excluded.size, mtime = excluded.mtime, head = excluded.head, " +
            "tail = excluded.tail, versions = excluded.versions, srclen = excluded.srclen;";
        cmd.Parameters.AddWithValue("$rel", rel);
        cmd.Parameters.AddWithValue("$size", size);
        cmd.Parameters.AddWithValue("$mtime", mtime);
        cmd.Parameters.AddWithValue("$head", (object?)head ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tail", (object?)tail ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$versions", versions);
        cmd.Parameters.AddWithValue("$srclen", sourceLength);
        cmd.ExecuteNonQuery();
    }

    // Kopf (erste 4096 Bytes) und Endstück (letzte 4096 Bytes) der Kopie, fortgeschrieben mit jedem geschriebenen
    // Stück. Ausgang: Kopf und Endstück der bisherigen Kopie (bei weniger als 4096 Bytes ist beides die ganze Kopie).
    private sealed class Edges(byte[] head, byte[] tail)
    {
        public byte[] Head { get; private set; } = head;
        public byte[] Tail { get; private set; } = tail;

        public void Add(ReadOnlySpan<byte> chunk)
        {
            if (Head.Length < ArchiveSync.CompareBytes)
                Head = Concat(Head, chunk[..Math.Min(ArchiveSync.CompareBytes - Head.Length, chunk.Length)]);
            if (chunk.Length >= ArchiveSync.CompareBytes) Tail = chunk[^ArchiveSync.CompareBytes..].ToArray();
            else
            {
                var keep = Math.Min(Tail.Length, ArchiveSync.CompareBytes - chunk.Length);
                Tail = Concat(Tail.AsSpan(Tail.Length - keep), chunk);
            }
        }

        private static byte[] Concat(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
        {
            var all = new byte[a.Length + b.Length];
            a.CopyTo(all);
            b.CopyTo(all.AsSpan(a.Length));
            return all;
        }
    }
}
