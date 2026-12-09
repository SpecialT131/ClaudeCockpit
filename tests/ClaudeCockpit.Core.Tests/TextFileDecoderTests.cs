// TextFileDecoderTests.cs – Kodierung, Binär-Erkennung und Ausschnitt großer Dateien der Vorschau
// Zweck: ungültiges UTF-8, UTF-16 mit BOM, Binärdatei mit
//        Endung .md, Log von 200 MB, Zeile von 5 MB. Rein: Ströme im Speicher, keine Dateien.
//        Stand der Zeilenzählung (PreviewCursor) – beim
//        Anhängen wird nur der neue Teil gezählt, nach Neuschreiben, Kürzen oder anderer Kodierung neu.
// Stand: 2026-10-25
using System.Text;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class TextFileDecoderTests
{
    private static PreviewText Read(byte[] bytes) => PreviewFile.Read(new MemoryStream(bytes), CancellationToken.None);

    /// <summary>ASCII-Zeilen zu je <paramref name="width"/> Bytes einschließlich <c>\n</c>; Zeile k (1-basiert) beginnt
    /// mit <c>k.ToString</c>.</summary>
    private static byte[] Lines(int count, int width)
    {
        var bytes = new byte[count * width];
        for (var k = 1; k <= count; k++)
        {
            var start = (k - 1) * width;
            Encoding.ASCII.GetBytes(k.ToString("D8"), bytes.AsSpan(start));
            bytes.AsSpan(start + 8, width - 9).Fill((byte)'-');
            bytes[start + width - 1] = (byte)'\n';
        }
        return bytes;
    }

    /// <summary>BOM und Zeilen zu je <paramref name="units"/> UTF-16-Zeichen einschließlich <c>\n</c>, mit „ä“ im
    /// Füllteil; Zeile k beginnt mit <c>k.ToString</c>.</summary>
    private static byte[] Utf16Lines(int count, int units, bool bigEndian)
    {
        var text = new StringBuilder(count * units);
        for (var k = 1; k <= count; k++) text.Append(k.ToString("D8")).Append('ä', units - 9).Append('\n');
        var encoding = new UnicodeEncoding(bigEndian, byteOrderMark: true);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(text.ToString())];
    }

    private static byte[] Repeat(string s, int count, string suffix = "") =>
        Encoding.UTF8.GetBytes(new StringBuilder(s.Length * count + suffix.Length).Insert(0, s, count).Append(suffix).ToString());

    // ------------------------------------------------------------------ Ausschnitt großer Dateien

    [Fact]
    public void Großer_Log_zeigt_den_letzten_Teil_mit_richtiger_ersten_Zeile()
    {
        var text = Read(Lines(30_000, 100));   // 3 000 000 Bytes; Ausschnitt ab Byte 1 951 424, mitten in Zeile 19 515
        Assert.Equal((true, 3_000_000L, 19516, "utf-8"), (text.Truncated, text.TotalBytes, text.FirstLine, text.Encoding));
        Assert.StartsWith("00019516", text.Text);
        // Zeilen 19 516 bis 30 000 (der Plan nennt 14 485 – nachgerechnet sind es 10 485, siehe Notizen 3B).
        Assert.Equal(10_485, text.Text!.Count(c => c == '\n'));
        Assert.EndsWith("00030000" + new string('-', 91) + "\n", text.Text);
        Assert.False(text.Binary);
    }

    [Fact]
    public void Ausschnitt_an_einer_Zeilengrenze_verliert_keine_Zeile()
    {
        var text = Read(Lines(40_000, 64));   // 2 560 000 Bytes; Ausschnitt beginnt genau mit Zeile 23 617
        Assert.Equal((true, 23617), (text.Truncated, text.FirstLine));
        Assert.StartsWith("00023617", text.Text);
        Assert.Equal(16_384, text.Text!.Count(c => c == '\n'));
    }

    [Fact]
    public void Riesige_Zeile_ohne_Umbruch()
    {
        var text = Read(Repeat("x", 5_242_880));
        Assert.Equal((true, 1, 1_048_576, 5_242_880L), (text.Truncated, text.FirstLine, text.Text!.Length, text.TotalBytes));
        Assert.Equal(-1, text.Text.AsSpan().IndexOfAnyExcept('x'));
    }

    [Fact]
    public void Ausschnitt_beginnt_nie_mitten_in_einem_Zeichen()
    {
        var text = Read(Repeat("ä", 1_500_000, "x"));
        Assert.Equal('ä', text.Text![0]);
        Assert.Equal(524_288, text.Text.Length);
        Assert.DoesNotContain("\uFFFD", text.Text);
        Assert.EndsWith("äx", text.Text);
    }

    [Theory]
    [InlineData(1)]   // der Ausschnitt beginnt auf dem 2. Byte von F0 9F 98 80 (drei Folgebytes)
    [InlineData(2)]
    [InlineData(3)]
    public void Ausschnitt_überspringt_höchstens_drei_Folgebytes(int suffix)
    {
        var text = Read(Repeat("😀", 600_000, new string('x', suffix)));
        Assert.StartsWith("😀", text.Text);
        Assert.DoesNotContain("\uFFFD", text.Text);
        Assert.EndsWith("😀" + new string('x', suffix), text.Text);
        Assert.Equal(string.Concat(text.Text!.EnumerateRunes()), text.Text);
    }

    [Theory]
    [InlineData(false, 40_000, 32, 23617)]   // Ausschnitt ab Byte 1 511 426 (gerade), genau am Anfang von Zeile 23 617
    [InlineData(true, 40_000, 32, 23617)]
    [InlineData(false, 30_000, 50, 19516)]   // mitten in Zeile 19 515
    [InlineData(true, 30_000, 50, 19516)]
    public void UTF16_mit_BOM_auch_im_Ausschnitt(bool bigEndian, int count, int units, int firstLine)
    {
        var text = Read(Utf16Lines(count, units, bigEndian));
        Assert.Equal((true, bigEndian ? "utf-16be" : "utf-16le", firstLine), (text.Truncated, text.Encoding, text.FirstLine));
        Assert.StartsWith(firstLine.ToString("D8"), text.Text);
        Assert.DoesNotContain("\uFFFD", text.Text);
        Assert.EndsWith(count.ToString("D8") + new string('ä', units - 9) + "\n", text.Text);
    }

    [Fact]
    public void UTF16_mit_ungerader_Länge()
    {
        // 2 560 003 Bytes: der Ausschnitt beginnt auf Byte 1 511 427, aufgerundet 1 511 428 (2 Bytes in Zeile 23 617).
        var text = Read([.. Utf16Lines(40_000, 32, bigEndian: false), 0x41]);
        Assert.Equal((true, 23618, 2_560_003L), (text.Truncated, text.FirstLine, text.TotalBytes));
        Assert.StartsWith("00023618", text.Text);
        Assert.DoesNotContain("\uFFFD", text.Text);
        Assert.EndsWith("\n", text.Text);   // das einzelne Byte am Ende fällt weg
    }

    [Fact]
    public void UTF16_Ausschnitt_beginnt_nie_in_einem_Ersatzpaar()
    {
        // BOM + 600 000 × U+1F600 + „x“: der Ausschnitt beginnt auf dem tiefen Ersatzzeichen eines Paars.
        byte[] bytes = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(new StringBuilder().Insert(0, "😀", 600_000).Append('x').ToString())];
        var text = Read(bytes);
        Assert.Equal((true, "utf-16le", 1), (text.Truncated, text.Encoding, text.FirstLine));
        Assert.StartsWith("😀", text.Text);
        Assert.DoesNotContain("\uFFFD", text.Text);
        Assert.Equal(524_287, text.Text!.Length);
        Assert.EndsWith("😀x", text.Text);
    }

    [Fact]
    public void Ausschnitt_eines_UTF8_Logs_ohne_BOM_bleibt_UTF8()
    {
        // Steht am Anfang des Ausschnitts zufällig FF FE (ungültiges UTF-8), ist das kein BOM: die Kodierung kommt nur
        // vom Dateianfang (Abweichung vom Plan, siehe Notizen 3B).
        var bytes = Lines(40_000, 64);
        bytes[23_616 * 64] = 0xFF;
        bytes[23_616 * 64 + 1] = 0xFE;
        var text = Read(bytes);
        Assert.Equal(("utf-8", 23617), (text.Encoding, text.FirstLine));
        Assert.StartsWith("\uFFFD\uFFFD023617", text.Text);
        Assert.Equal(16_384, text.Text!.Count(c => c == '\n'));
    }

    [Fact]
    public void Bis_MaxBytes_ganz()
    {
        var whole = Read(Repeat("a", PreviewFile.MaxBytes));
        Assert.Equal((false, 1, PreviewFile.MaxBytes, "utf-8"), (whole.Truncated, whole.FirstLine, whole.Text!.Length, whole.Encoding));
        var tail = Read(Repeat("a", PreviewFile.MaxBytes + 1));
        Assert.Equal((true, 1, PreviewFile.TailBytes), (tail.Truncated, tail.FirstLine, tail.Text!.Length));
    }

    [Fact]
    public void Log_von_200_MB_mit_richtiger_ersten_Zeile()
    {
        const long Total = 200L * 1024 * 1024;   // 209 715 200 Bytes = 2 097 152 Zeilen zu 100 Bytes
        var stream = new PatternStream(Encoding.ASCII.GetBytes(new string('z', 99) + "\n"), Total);
        var text = PreviewFile.Read(stream, CancellationToken.None);
        // Ausschnitt ab Byte 208 666 624 = 24 Bytes in Zeile 2 086 667; gezeigt ab Zeile 2 086 668.
        Assert.Equal((true, Total, 2_086_668, "utf-8"), (text.Truncated, text.TotalBytes, text.FirstLine, text.Encoding));
        Assert.Equal((10_485, 1_048_500), (text.Text!.Count(c => c == '\n'), text.Text!.Length));
        Assert.True(stream.MaxEnd <= Total);
    }

    [Fact]
    public void Wachsende_Datei_liest_nur_bis_TotalBytes()
    {
        var small = PreviewFile.Read(new ReportedLengthStream([.. "abc\ndef\n"u8, .. "NEU"u8], 8), CancellationToken.None);
        Assert.Equal(("abc\ndef\n", 8L, false), (small.Text, small.TotalBytes, small.Truncated));

        var log = Lines(40_000, 64);
        var large = PreviewFile.Read(new ReportedLengthStream([.. log, .. "NEUE ZEILE\n"u8], log.Length), CancellationToken.None);
        Assert.Equal((23617, (long)log.Length), (large.FirstLine, large.TotalBytes));
        Assert.EndsWith("00040000" + new string('-', 55) + "\n", large.Text);
    }

    [Fact]
    public void Gekürzte_Datei_gilt_das_Gelesene()
    {
        var small = PreviewFile.Read(new ReportedLengthStream("abc"u8.ToArray(), 10), CancellationToken.None);
        Assert.Equal(("abc", 10L, false, false), (small.Text, small.TotalBytes, small.Truncated, small.Binary));

        // Über MaxBytes gemeldet, aber schon im gezählten Teil zu Ende: keine Ausnahme, leerer Ausschnitt.
        var large = PreviewFile.Read(new ReportedLengthStream(Lines(10_000, 64), 3_000_000), CancellationToken.None);
        Assert.Equal((true, 3_000_000L, ""), (large.Truncated, large.TotalBytes, large.Text));
    }

    [Fact]
    public void Strom_ohne_Suchen_wird_abgelehnt()
    {
        Assert.Throws<NotSupportedException>(() => PreviewFile.Read(new NoSeekStream("abc"u8.ToArray()), CancellationToken.None));
    }

    // ------------------------------------------------------------------ Binär, leer, Abbruch

    [Fact]
    public void Binärdatei_mit_Endung_md()
    {
        var pdf = Read([0x25, 0x50, 0x44, 0x46, 0x00, 0x01]);
        Assert.Equal(((string?)null, true, (string?)null, 6L, false, 1), (pdf.Text, pdf.Binary, pdf.Encoding, pdf.TotalBytes, pdf.Truncated, pdf.FirstLine));

        var lateNul = Read([.. Repeat("a", TextFileDecoder.SniffBytes), 0x00]);   // NUL erst nach Byte 8000
        Assert.Equal((false, "utf-8"), (lateNul.Binary, lateNul.Encoding));
        var lastSniffed = Read([.. Repeat("a", TextFileDecoder.SniffBytes - 1), 0x00]);   // NUL als 8000. Byte
        Assert.True(lastSniffed.Binary);

        var big = Read([0x00, .. Lines(40_000, 64)]);   // über MaxBytes: auch dort entscheidet der Kopf
        Assert.Equal(((string?)null, true, false, 2_560_001L), (big.Text, big.Binary, big.Truncated, big.TotalBytes));
    }

    [Fact]
    public void Leere_Datei()
    {
        var text = Read([]);
        Assert.Equal(("", false, false, 0L, 1, "utf-8"), (text.Text, text.Binary, text.Truncated, text.TotalBytes, text.FirstLine, text.Encoding));
    }

    [Fact]
    public void Abbruch()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PreviewFile.Read(new MemoryStream(Lines(40_000, 64)), cts.Token));
    }

    // ------------------------------------------------------------------ Stand der Zeilenzählung

    /// <summary>Liest mit gemerktem Stand und zählt die gelesenen Bytes.</summary>
    private static PreviewText ReadWith(byte[] bytes, PreviewCursor? known, out PreviewCursor? next, out long bytesRead)
    {
        var stream = new CountingStream(bytes);
        var text = PreviewFile.Read(stream, known, out next, CancellationToken.None);
        bytesRead = stream.BytesRead;
        return text;
    }

    private static PreviewCursor CursorOf(byte[] bytes)
    {
        ReadWith(bytes, null, out var cursor, out _);
        return Assert.NotNull(cursor);
    }

    [Fact]
    public void Stand_beim_Anhängen_zählt_nur_den_neuen_Teil()
    {
        var first = Lines(30_000, 100);                         // 3 000 000 Bytes, Ausschnitt mitten in Zeile 19 515
        var text = ReadWith(first, null, out var cursor, out var fullRead);
        Assert.Equal(Read(first), text);
        var c = Assert.NotNull(cursor);
        Assert.Equal((1_951_424L, 19_514L, false, "utf-8", 3_000_000L), (c.Offset, c.Newlines, c.EndsWithNewline, c.Encoding, c.Length));
        Assert.True(fullRead >= 2_900_000, $"ohne Stand ganz gezählt: {fullRead}");

        var grown = Lines(31_000, 100);                         // dieselben 3 000 000 Bytes und 100 000 angehängt
        var again = ReadWith(grown, c, out var next, out var read);
        Assert.Equal(Read(grown), again);
        Assert.Equal(20_516, again.FirstLine);
        Assert.True(read < PreviewFile.TailBytes + 200_000, $"mit Stand nur der neue Teil: {read}");
        var n = Assert.NotNull(next);
        Assert.Equal((2_051_424L, 20_514L, 3_100_000L), (n.Offset, n.Newlines, n.Length));

        var third = ReadWith(Lines(31_001, 100), n, out _, out _);   // Stand des Stands
        Assert.Equal(Read(Lines(31_001, 100)), third);
    }

    [Fact]
    public void Stand_an_einer_Zeilengrenze_und_ohne_Wachstum()
    {
        var bytes = Lines(40_000, 64);                          // Ausschnitt beginnt genau mit Zeile 23 617
        var cursor = CursorOf(bytes);
        Assert.True(cursor.EndsWithNewline);
        Assert.Equal(Read(bytes), ReadWith(bytes, cursor, out var next, out _));   // nichts zu zählen: Umbruch vom Stand
        Assert.Equal(cursor, next);

        var grown = Lines(40_016, 64);                          // 1024 Bytes angehängt: wieder an einer Zeilengrenze
        Assert.Equal(Read(grown), ReadWith(grown, cursor, out _, out _));
        var partial = Lines(40_001, 64)[..^20];                 // angefangene Zeile angehängt
        Assert.Equal(Read(partial), ReadWith(partial, cursor, out _, out _));
    }

    [Fact]
    public void Stand_gilt_nicht_nach_Neuschreiben()
    {
        var cursor = CursorOf(Lines(30_000, 100));

        var rewritten = Lines(40_000, 80);                      // länger, andere Zeilen: mit dem alten Stand wäre FirstLine falsch
        Assert.Equal(Read(rewritten), ReadWith(rewritten, cursor, out var next, out var read));
        Assert.True(read >= 3_000_000, $"neu gezählt: {read}");
        Assert.Equal(Read(rewritten).FirstLine, ReadWith(rewritten, next, out _, out _).FirstLine);

        var changed = Lines(30_000, 100);                       // gleich lang, kurz vor dem Stand ein Umbruch mehr
        changed[cursor.Offset - 10] = (byte)'\n';
        Assert.Equal(Read(changed), ReadWith(changed, cursor, out _, out read));
        Assert.True(read >= 2_900_000, $"neu gezählt: {read}");
    }

    [Fact]
    public void Stand_gilt_nicht_für_eine_kürzere_Datei_oder_andere_Kodierung()
    {
        var cursor = CursorOf(Lines(30_000, 100));

        var shorter = Lines(29_000, 100);
        Assert.Equal(Read(shorter), ReadWith(shorter, cursor, out _, out var read));
        Assert.True(read >= 2_800_000, $"neu gezählt: {read}");

        var utf16 = Utf16Lines(20_000, 60, bigEndian: false);  // 2 400 002 Bytes, anderer Dateianfang
        Assert.Equal(Read(utf16), ReadWith(utf16, cursor, out var next, out _));
        Assert.Equal("utf-16le", Assert.NotNull(next).Encoding);

        var grown16 = Utf16Lines(21_000, 60, bigEndian: false);   // UTF-16 wächst: Stand gilt, Einheitengrenzen bleiben
        Assert.Equal(Read(grown16), ReadWith(grown16, next, out _, out read));
        Assert.True(read < PreviewFile.TailBytes + 200_000, $"mit Stand nur der neue Teil: {read}");
    }

    [Fact]
    public void Kein_Stand_bis_MaxBytes_für_Binärdateien_und_gekürzte_Ströme()
    {
        ReadWith(Lines(100, 10), null, out var small, out _);
        Assert.Null(small);
        ReadWith([0x00, .. Lines(40_000, 64)], null, out var binary, out _);
        Assert.Null(binary);
        PreviewFile.Read(new ReportedLengthStream(Lines(10_000, 64), 3_000_000), null, out var cut, CancellationToken.None);
        Assert.Null(cut);   // gemeldet über MaxBytes, aber vor dem Ende des gezählten Teils zu Ende

        // Ein Stand für eine Datei, die jetzt klein ist, bleibt ohne Wirkung.
        var cursor = CursorOf(Lines(30_000, 100));
        Assert.Equal(Read(Lines(100, 10)), ReadWith(Lines(100, 10), cursor, out var none, out _));
        Assert.Null(none);
    }

    // ------------------------------------------------------------------ TextFileDecoder

    [Theory]
    [InlineData("EFBBBF61", "a", "utf-8-bom")]
    [InlineData("FFFE6100", "a", "utf-16le")]
    [InlineData("FEFF0061", "a", "utf-16be")]
    [InlineData("61FF62", "a\uFFFDb", "utf-8")]                 // ungültiges UTF-8 wird ersetzt
    [InlineData("61C3", "a", "utf-8")]                          // unvollständige Folge am Ende fällt weg (Datei wird noch geschrieben)
    [InlineData("61C3A4", "aä", "utf-8")]
    [InlineData("", "", "utf-8")]
    [InlineData("FFFE610000D8", "a", "utf-16le")]               // einsames hohes Ersatzzeichen am Ende fällt weg
    [InlineData("FFFE610062", "a", "utf-16le")]                 // ungerade Länge: das letzte Byte fällt weg
    [InlineData("FFFE610000DC6200", "a\uFFFDb", "utf-16le")]    // einsames tiefes Ersatzzeichen in der Mitte wird ersetzt
    public void Decode(string hex, string expected, string encoding)
    {
        Assert.Equal((expected, encoding), TextFileDecoder.Decode(Convert.FromHexString(hex)));
    }

    /// <summary>Ausschnitt mitten in der Datei mit der Kodierung des Dateianfangs, so wie <see cref="PreviewFile.Read"/>
    /// ihn dekodiert; nie nach seinen eigenen ersten Bytes.</summary>
    [Theory]
    [InlineData("utf-8", "78797A0A616263", "abc")]
    [InlineData("utf-8", "616263", "abc")]                      // ohne Umbruch bleibt alles
    [InlineData("utf-8", "A461", "a")]                          // Folgebyte übersprungen
    [InlineData("utf-8", "80808061", "a")]                      // höchstens drei Folgebytes …
    [InlineData("utf-8", "8080808061", "\uFFFDa")]              // … ein viertes ist ungültig
    [InlineData("utf-8", "FFFE780A6162", "ab")]                 // beginnt mit FF FE: bleibt UTF-8
    [InlineData("utf-16le", "00DC6100", "a")]                   // einsames tiefes Ersatzzeichen
    [InlineData("utf-16le", "78000A006100", "a")]
    [InlineData("utf-16be", "0078000A0061", "a")]
    [InlineData("utf-16le", "410A00620A006100", "a")]           // „0A 00“ über eine Einheitengrenze ist kein Umbruch
    [InlineData("utf-8-bom", "78797A0A616263", "abc")]
    public void Ausschnitt_mit_der_Kodierung_des_Dateianfangs(string encoding, string hex, string expected)
    {
        var kind = encoding switch { "utf-8-bom" => TextKind.Utf8Bom, "utf-16le" => TextKind.Utf16Le, "utf-16be" => TextKind.Utf16Be, _ => TextKind.Utf8 };
        Assert.Equal(encoding, TextFileDecoder.Name(kind));
        Assert.Equal(expected, TextFileDecoder.DecodeBody(Convert.FromHexString(hex), kind, startsMidFile: true));
    }

    [Theory]
    [InlineData("610062", true)]
    [InlineData("FFFE6100", false)]
    [InlineData("FEFF0061", false)]
    [InlineData("EFBBBF00", true)]
    [InlineData("", false)]
    [InlineData("616263", false)]
    public void LooksBinary(string hex, bool expected)
    {
        Assert.Equal(expected, TextFileDecoder.LooksBinary(Convert.FromHexString(hex)));
    }

    [Fact]
    public void LooksBinary_prüft_nur_die_ersten_SniffBytes()
    {
        Assert.False(TextFileDecoder.LooksBinary([.. Repeat("a", TextFileDecoder.SniffBytes), 0x00]));
        Assert.True(TextFileDecoder.LooksBinary([.. Repeat("a", TextFileDecoder.SniffBytes - 1), 0x00]));
    }

    // ------------------------------------------------------------------ Test-Ströme

    /// <summary>Suchbarer Strom gegebener Länge aus einem wiederholten Muster, ohne ihn im Speicher zu halten; merkt das
    /// höchste gelesene Ende.</summary>
    private sealed class PatternStream(byte[] pattern, long length) : Stream
    {
        public long MaxEnd { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Max(0, Math.Min(count, length - Position));
            for (var done = 0; done < n;)
            {
                var at = (int)((Position + done) % pattern.Length);
                var chunk = Math.Min(n - done, pattern.Length - at);
                pattern.AsSpan(at, chunk).CopyTo(buffer.AsSpan(offset + done));
                done += chunk;
            }
            Position += n;
            MaxEnd = Math.Max(MaxEnd, Position);
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            _ => length + offset,
        };

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Meldet eine feste Länge, liest aber, was da ist: wachsende (mehr Daten) oder gekürzte Datei (weniger).</summary>
    private sealed class ReportedLengthStream(byte[] data, long reportedLength) : MemoryStream(data)
    {
        public override long Length => reportedLength;
    }

    private sealed class NoSeekStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    /// <summary>Suchbarer Strom über Bytes, der die gelesenen Bytes zählt (alle Lesewege von <see cref="Stream"/> gehen
    /// über <see cref="Read(byte[], int, int)"/>).</summary>
    private sealed class CountingStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data, writable: false);
        public long BytesRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = _inner.Read(buffer, offset, count);
            BytesRead += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
