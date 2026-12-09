// ArchiveLineReader.cs – Zeilen einer Rohkopie mit Zeilennummer, Versatz und Länge in Bytes
// Zweck: Der Index merkt sich je Zeile Datei, Versatz und Länge; der Strang und die Fundstellen lesen eine
//        Zeile später gezielt mit ReadAt nach. Read liefert dafür jede nicht leere Zeile einer JSONL-Datei: Nummer
//        (1-basiert, leere Zeilen zählen mit), Versatz ihres ersten Bytes, Länge in Bytes ohne Zeilenende und den
//        UTF-8-Text (ungültige Bytes → U+FFFD). Zeilenende ist „\n“; ein „\r“ davor gehört nicht zur Zeile. Ein BOM am
//        Dateianfang gehört nicht zur ersten Zeile.
// Stand: 2026-11-05
using System.Buffers;
using System.Text;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Eine nicht leere Zeile einer Rohkopie.</summary>
/// <param name="LineNo">Zeilennummer, 1-basiert; leere Zeilen zählen mit.</param>
/// <param name="Offset">Versatz des ersten Bytes der Zeile in der Datei.</param>
/// <param name="Length">Länge der Zeile in Bytes ohne „\r\n“ bzw. „\n“.</param>
/// <param name="Json">Text der Zeile (UTF-8, ungültige Bytes ersetzt); <c>ReadAt(s, Offset, Length)</c> liefert ihn
/// wieder.</param>
public sealed record RawLine(int LineNo, long Offset, int Length, string Json);

public static class ArchiveLineReader
{
    private const int ChunkBytes = 64 * 1024;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>Alle nicht leeren Zeilen ab der jetzigen Stellung des Streams (erwartet: Anfang der Datei), in
    /// Reihenfolge; die letzte auch ohne „\n“. Faul: liest beim Aufzählen und rechnet die Versätze selbst mit –
    /// solange aufgezählt wird, darf niemand den Stream bewegen (für <see cref="ReadAt"/> einen zweiten Stream öffnen).
    /// Der Aufrufer besitzt den Stream.</summary>
    public static IEnumerable<RawLine> Read(Stream s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var chunk = ArrayPool<byte>.Shared.Rent(ChunkBytes);
        var pending = new PendingBytes();
        try
        {
            long position = 0;          // Versatz des ersten Bytes in chunk
            long lineStart = 0;
            var lineNo = 1;
            var first = true;
            int read;
            while ((read = s.Read(chunk, 0, ChunkBytes)) > 0)
            {
                var start = 0;
                if (first)
                {
                    first = false;
                    if (read >= 3 && chunk[0] == 0xEF && chunk[1] == 0xBB && chunk[2] == 0xBF)
                    {
                        start = 3;
                        lineStart = 3;
                    }
                }
                while (start < read)
                {
                    var nl = chunk.AsSpan(start, read - start).IndexOf((byte)'\n');
                    if (nl < 0)
                    {
                        pending.Append(chunk.AsSpan(start, read - start));
                        break;
                    }
                    pending.Append(chunk.AsSpan(start, nl));
                    if (Line(pending, lineNo, lineStart) is { } line) yield return line;
                    pending.Clear();
                    lineNo++;
                    start += nl + 1;
                    lineStart = position + start;
                }
                position += read;
            }
            if (Line(pending, lineNo, lineStart) is { } last) yield return last;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    /// <summary>Text der Zeile an <paramref name="offset"/> mit <paramref name="length"/> Bytes (Werte aus
    /// <see cref="RawLine"/>); der Stream muss suchbar sein. Endet die Datei früher, kommt der vorhandene Teil.</summary>
    public static string ReadAt(Stream s, long offset, int length)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        s.Seek(offset, SeekOrigin.Begin);
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(length, 1));
        try
        {
            var total = 0;
            while (total < length)
            {
                var n = s.Read(buffer, total, length - total);
                if (n == 0) break;
                total += n;
            }
            return Utf8.GetString(buffer, 0, total);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Zeile aus den gesammelten Bytes ohne ein „\r“ am Ende; leer → null.</summary>
    private static RawLine? Line(PendingBytes bytes, int lineNo, long offset)
    {
        var span = bytes.Span;
        if (span.Length > 0 && span[^1] == (byte)'\r') span = span[..^1];
        if (span.IsEmpty) return null;
        return new RawLine(lineNo, offset, span.Length, Utf8.GetString(span));
    }

    /// <summary>Wachsender Puffer für die laufende Zeile (eine Zeile kann viele MB lang sein).</summary>
    private sealed class PendingBytes
    {
        private byte[] _data = new byte[4096];
        private int _count;

        public ReadOnlySpan<byte> Span => _data.AsSpan(0, _count);

        public void Append(ReadOnlySpan<byte> bytes)
        {
            if (bytes.IsEmpty) return;
            if (_count + bytes.Length > _data.Length)
            {
                var size = Math.Max(_data.Length * 2L, (long)_count + bytes.Length);
                Array.Resize(ref _data, (int)Math.Min(size, Array.MaxLength));
            }
            bytes.CopyTo(_data.AsSpan(_count));
            _count += bytes.Length;
        }

        public void Clear() => _count = 0;
    }
}
