// TextFileDecoder.cs – Kodierung und Binär-Erkennung von Textdateien und das Lesen der Vorschau: ganz bis MaxBytes,
//                      sonst die letzten TailBytes mit der Nummer der ersten gezeigten Zeile
// Stand: 2026-10-25
using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ClaudeCockpit.Core.Files;

/// <summary>Kodierung einer Textdatei, erkannt am BOM des Dateianfangs.</summary>
internal enum TextKind { Utf8, Utf8Bom, Utf16Le, Utf16Be }

public static class TextFileDecoder
{
    /// <summary>So viele Bytes vom Dateianfang entscheiden über „binär“ (wie git, FIRST_FEW_BYTES).</summary>
    public const int SniffBytes = 8000;

    private const byte Newline = (byte)'\n';

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly Encoding Utf16Le = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false);
    private static readonly Encoding Utf16Be = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: false);

    /// <summary>Binär, wenn unter den ersten <see cref="SniffBytes"/> Bytes ein NUL-Byte steht und die Datei nicht mit
    /// einem UTF-16-BOM beginnt (ein UTF-8-BOM schützt nicht). Leer → false.</summary>
    public static bool LooksBinary(ReadOnlySpan<byte> head)
    {
        if (head.Length > SniffBytes) head = head[..SniffBytes];
        return !IsUtf16(Detect(head).Kind) && head.Contains((byte)0);
    }

    /// <summary>
    /// Dekodiert Bytes ab Dateianfang nach ihrem BOM (Regeln im Kopf), ersetzend; eine unvollständige Folge am Ende
    /// fällt weg. Liefert den Text und den Namen der Kodierung („utf-8“, „utf-8-bom“, „utf-16le“, „utf-16be“).
    /// Bytes ab Dateianfang erkennen das BOM; für Ausschnitte <see cref="PreviewFile.Read"/> oder die Kodierung des
    /// Dateianfangs (<see cref="DecodeBody"/>) – sonst hielte ein UTF-8-Ausschnitt, der mit FF FE beginnt, den Rest für
    /// UTF-16.
    /// </summary>
    public static (string Text, string Encoding) Decode(ReadOnlySpan<byte> bytes)
    {
        var (kind, bomLength) = Detect(bytes);
        return (DecodeBody(bytes[bomLength..], kind, startsMidFile: false), Name(kind));
    }

    /// <summary>Kodierung und Länge des BOM am Anfang der Bytes.</summary>
    internal static (TextKind Kind, int BomLength) Detect(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0xEF, 0xBB, 0xBF, ..] => (TextKind.Utf8Bom, 3),
        [0xFF, 0xFE, ..] => (TextKind.Utf16Le, 2),
        [0xFE, 0xFF, ..] => (TextKind.Utf16Be, 2),
        _ => (TextKind.Utf8, 0),
    };

    internal static string Name(TextKind kind) => kind switch
    {
        TextKind.Utf8Bom => "utf-8-bom",
        TextKind.Utf16Le => "utf-16le",
        TextKind.Utf16Be => "utf-16be",
        _ => "utf-8",
    };

    internal static bool IsUtf16(TextKind kind) => kind is TextKind.Utf16Le or TextKind.Utf16Be;

    /// <summary>Die Einheit „\n“ einer UTF-16-Datei, so wie <see cref="MemoryMarshal.Cast{TFrom,TTo}(Span{TFrom})"/> sie
    /// auf diesem Rechner liest.</summary>
    internal static ushort NewlineUnit(TextKind kind) =>
        (kind == TextKind.Utf16Le) == BitConverter.IsLittleEndian ? (ushort)0x000A : (ushort)0x0A00;

    /// <summary>Byte-Index des ersten Umbruchs (bei UTF-16 nur an Einheitengrenzen, also geraden Stellen) oder −1. Die
    /// Bytes beginnen hinter dem BOM bzw. an einer Einheitengrenze.</summary>
    internal static int IndexOfNewline(ReadOnlySpan<byte> body, TextKind kind)
    {
        if (!IsUtf16(kind)) return body.IndexOf(Newline);
        var index = MemoryMarshal.Cast<byte, ushort>(body[..(body.Length & ~1)]).IndexOf(NewlineUnit(kind));
        return index < 0 ? -1 : index * 2;
    }

    /// <summary>Dekodiert Bytes ohne BOM in der gegebenen Kodierung (Regeln wie <see cref="Decode"/>), nie nach ihren
    /// eigenen ersten Bytes. <paramref name="startsMidFile"/>: Die Bytes beginnen mitten in der Datei – alles bis
    /// einschließlich zum ersten Umbruch fällt weg (UTF-16 nur an Einheitengrenzen), ohne Umbruch nur führende
    /// UTF-8-Folgebytes (höchstens drei) bzw. ein führendes tiefes Ersatzzeichen.</summary>
    internal static string DecodeBody(ReadOnlySpan<byte> body, TextKind kind, bool startsMidFile)
    {
        if (startsMidFile) body = SkipPartialLine(body, kind);
        var encoding = kind switch { TextKind.Utf16Le => Utf16Le, TextKind.Utf16Be => Utf16Be, _ => Utf8 };

        // flush: false – eine unvollständige Folge am Ende bleibt im Decoder und erscheint nicht (auch nicht als U+FFFD).
        var count = encoding.GetDecoder().GetCharCount(body, flush: false);
        if (count == 0) return "";
        var buffer = ArrayPool<char>.Shared.Rent(count);
        try
        {
            var written = encoding.GetDecoder().GetChars(body, buffer, flush: false);
            return new string(buffer, 0, written);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    private static ReadOnlySpan<byte> SkipPartialLine(ReadOnlySpan<byte> body, TextKind kind)
    {
        var newline = IndexOfNewline(body, kind);
        if (newline >= 0) return body[(newline + (IsUtf16(kind) ? 2 : 1))..];

        if (IsUtf16(kind))
        {
            if (body.Length < 2) return body;
            var first = kind == TextKind.Utf16Le ? body[0] | (body[1] << 8) : (body[0] << 8) | body[1];
            return char.IsLowSurrogate((char)first) ? body[2..] : body;
        }

        var skip = 0;
        while (skip < 3 && skip < body.Length && (body[skip] & 0xC0) == 0x80) skip++;   // Folgebytes 10xxxxxx
        return body[skip..];
    }
}

/// <summary>
/// Stand der Zeilenzählung einer Datei über <see cref="PreviewFile.MaxBytes"/> nach einem Lesen: bis <see cref="Offset"/> (Beginn des damaligen Ausschnitts) stehen <see cref="Newlines"/>
/// Umbrüche, <see cref="EndsWithNewline"/> = die Einheit vor <see cref="Offset"/> ist ein Umbruch; <see cref="Encoding"/>
/// und <see cref="Length"/> der Datei damals; <see cref="AnchorHash"/> = SHA-256 (hex) der höchstens
/// <see cref="PreviewFile.AnchorBytes"/> Bytes vor <see cref="Offset"/>. Lebt nur im Speicher des Aufrufers (je Reiter).
/// </summary>
public readonly record struct PreviewCursor(long Offset, long Newlines, bool EndsWithNewline, string Encoding, long Length, string AnchorHash);

public static class PreviewFile
{
    /// <summary>Bis hierher ganz; darüber die letzten <see cref="TailBytes"/>.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>Länge des Ausschnitts großer Dateien.</summary>
    public const int TailBytes = 1024 * 1024;

    /// <summary>So viele Bytes vor dem gemerkten Stand müssen gleich geblieben sein, damit er gilt.</summary>
    public const int AnchorBytes = 4096;

    /// <summary>Blockgröße beim Lesen und Zählen; je Block wird der Abbruch geprüft.</summary>
    private const int BlockBytes = 64 * 1024;

    /// <summary>
    /// Liest den Inhalt der Vorschau aus einem suchbaren Strom (Regeln im Kopf): Binär → <c>Text</c> null; bis
    /// <see cref="MaxBytes"/> ganz mit <c>FirstLine</c> 1; darüber die letzten <see cref="TailBytes"/> mit
    /// <c>Truncated</c> und der Nummer der ersten gezeigten Zeile. Wirft <see cref="NotSupportedException"/> ohne
    /// <see cref="Stream.CanSeek"/>, <see cref="OperationCanceledException"/> bei Abbruch; Lesefehler gehen an den
    /// Aufrufer.
    /// </summary>
    public static PreviewText Read(Stream stream, CancellationToken ct) => Read(stream, known: null, out _, wantCursor: false, ct);

    /// <summary>
    /// Wie <see cref="Read(Stream, CancellationToken)"/>, mit gemerktem Stand der Zeilenzählung für wachsende Dateien
    /// (Logs; Regeln im Kopf): <paramref name="known"/> gilt nur, wenn die Datei nicht kürzer ist, dieselbe Kodierung hat
    /// und die <see cref="AnchorBytes"/> Bytes vor seinem <c>Offset</c> gleich geblieben sind – dann zählt sie nur den
    /// neuen Teil, sonst neu ab Dateianfang; das Ergebnis ist in beiden Fällen dasselbe wie ohne Stand.
    /// <paramref name="next"/> = Stand für das nächste Lesen; null bis <see cref="MaxBytes"/>, bei Binärdateien und wenn
    /// der Strom vor dem Ende des gezählten Teils endete.
    /// </summary>
    public static PreviewText Read(Stream stream, PreviewCursor? known, out PreviewCursor? next, CancellationToken ct) =>
        Read(stream, known, out next, wantCursor: true, ct);

    private static PreviewText Read(Stream stream, PreviewCursor? known, out PreviewCursor? next, bool wantCursor, CancellationToken ct)
    {
        next = null;
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek) throw new NotSupportedException("Die Vorschau liest nur aus einem suchbaren Strom.");
        ct.ThrowIfCancellationRequested();
        var total = stream.Length;

        if (total <= MaxBytes)
        {
            var all = new byte[total];
            var bytes = all.AsSpan(0, ReadAt(stream, 0, all, ct));
            if (TextFileDecoder.LooksBinary(bytes)) return Binary(total);
            var (text, name) = TextFileDecoder.Decode(bytes);
            return new PreviewText(text, Binary: false, Truncated: false, total, FirstLine: 1, name);
        }

        var headBuffer = new byte[TextFileDecoder.SniffBytes];
        var head = headBuffer.AsSpan(0, ReadAt(stream, 0, headBuffer, ct));
        if (TextFileDecoder.LooksBinary(head)) return Binary(total);
        var (kind, bomLength) = TextFileDecoder.Detect(head);
        var encoding = TextFileDecoder.Name(kind);

        var tailStart = total - TailBytes;
        if (TextFileDecoder.IsUtf16(kind) && (tailStart & 1) != 0) tailStart++;   // nach dem 2-Byte-BOM eine Einheitengrenze

        long newlines;
        bool skippedEndsWithNewline, counted;
        if (known is { } k && Holds(stream, k, total, kind, bomLength, tailStart, ct))
        {
            // Gemerkter Stand gilt: nur [k.Offset, tailStart) zählen; ein leerer Teil übernimmt den Umbruch des Stands.
            var (more, last, complete) = CountNewlines(stream, k.Offset, tailStart, kind, ct);
            (newlines, skippedEndsWithNewline, counted) = (k.Newlines + more, tailStart > k.Offset ? last : k.EndsWithNewline, complete);
        }
        else
        {
            (newlines, skippedEndsWithNewline, counted) = CountNewlines(stream, bomLength, tailStart, kind, ct);
        }
        if (wantCursor && counted && Anchor(stream, tailStart, ct) is { } anchor)
            next = new PreviewCursor(tailStart, newlines, skippedEndsWithNewline, encoding, total, anchor);

        var tailBuffer = new byte[total - tailStart];
        var tail = tailBuffer.AsSpan(0, ReadAt(stream, tailStart, tailBuffer, ct));

        // Mitten in einer Zeile fällt deren Rest weg; die erste gezeigte Zeile ist dann die nach dem ersten Umbruch.
        var midLine = !skippedEndsWithNewline;
        var firstLine = newlines + (midLine && TextFileDecoder.IndexOfNewline(tail, kind) >= 0 ? 2 : 1);
        var tailText = TextFileDecoder.DecodeBody(tail, kind, startsMidFile: midLine);
        return new PreviewText(tailText, Binary: false, Truncated: true, total, (int)Math.Min(firstLine, int.MaxValue), encoding);
    }

    /// <summary>Gilt der gemerkte Stand für diesen Strom? Nicht kürzer, gleiche Kodierung, <c>Offset</c> zwischen BOM und
    /// neuem Ausschnitt (bei UTF-16 gerade) und dieselben <see cref="AnchorBytes"/> Bytes davor.</summary>
    private static bool Holds(Stream stream, PreviewCursor known, long total, TextKind kind, int bomLength, long tailStart, CancellationToken ct) =>
        known.Length <= total
        && known.Encoding == TextFileDecoder.Name(kind)
        && known.Offset >= bomLength && known.Offset <= tailStart
        && (!TextFileDecoder.IsUtf16(kind) || (known.Offset & 1) == 0)
        && Anchor(stream, known.Offset, ct) is { } anchor && anchor == known.AnchorHash;

    /// <summary>SHA-256 (hex) der höchstens <see cref="AnchorBytes"/> Bytes vor <paramref name="offset"/>; null, wenn der
    /// Strom vorher endet.</summary>
    private static string? Anchor(Stream stream, long offset, CancellationToken ct)
    {
        var start = Math.Max(0, offset - AnchorBytes);
        var buffer = new byte[offset - start];
        return ReadAt(stream, start, buffer, ct) == buffer.Length ? Convert.ToHexString(SHA256.HashData(buffer)) : null;
    }

    private static PreviewText Binary(long total) => new(null, Binary: true, Truncated: false, total, FirstLine: 1, Encoding: null);

    /// <summary>Liest ab <paramref name="offset"/> höchstens <c>buffer.Length</c> Bytes in Blöcken; liefert die Zahl der
    /// gelesenen (weniger, wenn der Strom vorher endet).</summary>
    private static int ReadAt(Stream stream, long offset, byte[] buffer, CancellationToken ct)
    {
        stream.Position = offset;
        var read = 0;
        while (read < buffer.Length)
        {
            ct.ThrowIfCancellationRequested();
            var n = stream.Read(buffer, read, Math.Min(BlockBytes, buffer.Length - read));
            if (n <= 0) break;
            read += n;
        }
        return read;
    }

    /// <summary>Zahl der Umbrüche in <c>[start, end)</c> (bei UTF-16 Einheiten „\n“ an geraden Stellen ab
    /// <paramref name="start"/>), ob die letzte gelesene Einheit ein Umbruch ist und ob bis <paramref name="end"/>
    /// gelesen wurde (false: der Strom endete vorher).</summary>
    private static (long Count, bool EndsWithNewline, bool Complete) CountNewlines(Stream stream, long start, long end, TextKind kind, CancellationToken ct)
    {
        var utf16 = TextFileDecoder.IsUtf16(kind);
        var unit = TextFileDecoder.NewlineUnit(kind);
        var buffer = ArrayPool<byte>.Shared.Rent(BlockBytes);
        try
        {
            stream.Position = start;
            long count = 0, position = start;
            var last = false;
            while (position < end)
            {
                ct.ThrowIfCancellationRequested();
                var want = (int)Math.Min(BlockBytes, end - position);
                var n = stream.ReadAtLeast(buffer.AsSpan(0, want), want, throwOnEndOfStream: false);
                var usable = utf16 ? n & ~1 : n;
                if (usable > 0)
                {
                    var block = buffer.AsSpan(0, usable);
                    if (utf16)
                    {
                        var units = MemoryMarshal.Cast<byte, ushort>(block);
                        count += units.Count(unit);
                        last = units[^1] == unit;
                    }
                    else
                    {
                        count += block.Count((byte)'\n');
                        last = block[^1] == (byte)'\n';
                    }
                }
                if (n < want) return (count, last, false);   // Datei kürzer als gemeldet: es gilt das Gelesene
                position += n;
            }
            return (count, last, true);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
