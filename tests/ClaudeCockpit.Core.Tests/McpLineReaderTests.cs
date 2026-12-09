// McpLineReaderTests.cs – Zeilen von stdin des Servers „cockpit-aufgaben“ lesen
// Zweck: Eine Zeile = eine JSON-RPC-Nachricht. Getrennt an \n, ein \r davor fällt weg, leere Zeilen werden übergangen;
//        eine Zeile über der Grenze meldet TooLong und wird bis zum \n verworfen, ohne sie zu halten; ungültiges UTF-8
//        meldet NotUtf8. Zeichen, die über eine Puffergrenze geteilt ankommen, bleiben unverändert.
//        McpChunkedStream liefert je Read höchstens n Bytes – so liegt jede Grenze dort, wo der Test sie will.
// Stand: 2026-11-18
using System.Text;
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpLineReaderTests
{
    private static McpLineReader Reader(string text, int chunk = 4096, int maxBytes = McpLineReader.MaxLineBytes) =>
        new(new McpChunkedStream(Encoding.UTF8.GetBytes(text), chunk), maxBytes);

    private static McpLineReader Reader(byte[] data, int chunk = 4096, int maxBytes = McpLineReader.MaxLineBytes) =>
        new(new McpChunkedStream(data, chunk), maxBytes);

    /// <summary>Liest bis zum Ende; höchstens 100 Zeilen, damit ein Fehler nicht endlos liest.</summary>
    private static async Task<List<McpLine>> ReadAll(McpLineReader reader)
    {
        var lines = new List<McpLine>();
        for (var i = 0; i < 100; i++)
        {
            var line = await reader.ReadAsync(CancellationToken.None);
            if (line is null)
                return lines;
            lines.Add(line);
        }
        throw new InvalidOperationException("Mehr als 100 Zeilen – der Leser endet nicht.");
    }

    private static McpLine Ok(string text) => new(text, McpLineProblem.None);

    [Fact]
    public async Task Zeilen_mit_LF_und_CRLF()
    {
        var lines = await ReadAll(Reader("{\"a\":1}\n{\"b\":2}\r\n{\"c\":3}\n"));
        Assert.Equal([Ok("{\"a\":1}"), Ok("{\"b\":2}"), Ok("{\"c\":3}")], lines);
    }

    [Fact]
    public async Task Letzte_Zeile_ohne_Umbruch()
    {
        Assert.Equal([Ok("eins"), Ok("zwei")], await ReadAll(Reader("eins\nzwei")));
        Assert.Equal([Ok("eins"), Ok("zwei")], await ReadAll(Reader("eins\r\nzwei\r")));
    }

    [Fact]
    public async Task Leere_Zeilen_werden_uebergangen()
    {
        Assert.Equal([Ok("a"), Ok("b")], await ReadAll(Reader("\n\r\na\n\n\r\nb\n\n")));
        Assert.Empty(await ReadAll(Reader("")));
        Assert.Empty(await ReadAll(Reader("\r\n\n\r")));
    }

    [Fact]
    public async Task Zeile_ueber_der_Grenze_meldet_TooLong_und_liest_weiter()
    {
        // Grenze 1 KiB: 1025 Bytes sind zu viel; danach geht es mit der nächsten Zeile weiter.
        var text = new string('x', 1025) + "\n{\"ok\":true}\n";
        var lines = await ReadAll(Reader(text, chunk: 100, maxBytes: 1024));
        Assert.Equal([new McpLine(null, McpLineProblem.TooLong), Ok("{\"ok\":true}")], lines);
    }

    [Fact]
    public async Task Zeile_genau_an_der_Grenze_wird_gelesen()
    {
        var exact = new string('y', 1024);
        var lines = await ReadAll(Reader(exact + "\n" + exact + "\r\n", chunk: 333, maxBytes: 1024));
        Assert.Equal([Ok(exact), Ok(exact)], lines);
        // Die Grenze zählt Bytes, nicht Zeichen: 512 × „ä“ = 1024 Bytes, ein Zeichen mehr ist zu viel.
        var umlauts = new string('ä', 512);
        Assert.Equal([Ok(umlauts), new McpLine(null, McpLineProblem.TooLong)],
            await ReadAll(Reader(umlauts + "\n" + umlauts + "ä\n", chunk: 7, maxBytes: 1024)));
    }

    [Fact]
    public async Task Zu_lange_letzte_Zeile_ohne_Umbruch_meldet_TooLong()
    {
        var lines = await ReadAll(Reader("a\n" + new string('z', 5000), chunk: 512, maxBytes: 1024));
        Assert.Equal([Ok("a"), new McpLine(null, McpLineProblem.TooLong)], lines);
    }

    [Fact]
    public async Task Zu_lange_Zeile_wird_nicht_gehalten()
    {
        // 1 MiB in einer Zeile bei 1 KiB Grenze: Der Leser verwirft sie, statt sie zu sammeln.
        // Gemessen wird die Spitze mitten in der Zeile (vor jedem Lesen des Stroms), nicht erst danach.
        McpLineReader? reader = null;
        var peak = 0;
        var inner = new McpChunkedStream(Encoding.UTF8.GetBytes(new string('q', 1024 * 1024) + "\nkurz\n"), 4096);
        reader = new McpLineReader(new McpObservingStream(inner, () => peak = Math.Max(peak, reader!.LineCapacity)), 1024);
        Assert.Equal(new McpLine(null, McpLineProblem.TooLong), await reader.ReadAsync(CancellationToken.None));
        Assert.Equal(Ok("kurz"), await reader.ReadAsync(CancellationToken.None));
        Assert.True(peak > 0 && peak <= 1025, $"Spitze des Puffers der Zeile {peak} Bytes");
    }

    /// <summary>Ruft vor jedem Lesen <c>onRead</c> auf (Zustand des Lesers mitten in der Zeile).</summary>
    private sealed class McpObservingStream(Stream inner, Action onRead) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            onRead();
            return inner.ReadAsync(buffer, cancellationToken);
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("C3 28")]          // Folgebyte fehlt
    [InlineData("FF")]             // nie gültig in UTF-8
    [InlineData("ED A0 80")]       // kodiertes Ersatzzeichen (Surrogat)
    [InlineData("F0 9F 98")]       // Emoji ohne letztes Byte am Zeilenende
    [InlineData("C0 AF")]          // überlange Kodierung von „/“
    public async Task Ungueltiges_UTF8_meldet_NotUtf8(string hex)
    {
        var bad = Convert.FromHexString(hex.Replace(" ", ""));
        var data = Encoding.UTF8.GetBytes("{\"a\":\"").Concat(bad).Concat(Encoding.UTF8.GetBytes("\"}\nweiter\n")).ToArray();
        var lines = await ReadAll(Reader(data, chunk: 3));
        Assert.Equal([new McpLine(null, McpLineProblem.NotUtf8), Ok("weiter")], lines);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task Umlaute_und_Emoji_unveraendert(int chunk)
    {
        // „x“ = 1 Byte, „ä“ = 2 Bytes (Positionen 1–2), „😀“ = 4 Bytes (3–6): bei 1 und 2 Bytes je Read sind beide geteilt,
        // bei 3 und 5 jeweils eines davon.
        const string text = "xä😀y – „Grüße“ ß \u2028 Ende";
        var lines = await ReadAll(Reader(text + "\n" + text + "\r\n", chunk));
        Assert.Equal([Ok(text), Ok(text)], lines);
    }

    [Fact]
    public async Task Nach_dem_Ende_bleibt_es_beim_Ende()
    {
        var reader = Reader("a");
        Assert.Equal(Ok("a"), await reader.ReadAsync(CancellationToken.None));
        Assert.Null(await reader.ReadAsync(CancellationToken.None));
        Assert.Null(await reader.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public void Grenze_ist_4_MiB()
    {
        Assert.Equal(4 * 1024 * 1024, McpLineReader.MaxLineBytes);
        Assert.Throws<ArgumentNullException>(() => new McpLineReader(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new McpLineReader(new MemoryStream(), 0));
    }
}

/// <summary>Nur lesbarer Datenstrom, der je Read höchstens <c>chunk</c> Bytes liefert (Puffergrenzen im Test).</summary>
internal sealed class McpChunkedStream(byte[] data, int chunk) : Stream
{
    private int _position;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var n = Math.Min(Math.Min(chunk, buffer.Length), data.Length - _position);
        data.AsSpan(_position, n).CopyTo(buffer);
        _position += n;
        return n;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Read(buffer.Span));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.FromResult(Read(buffer.AsSpan(offset, count)));
}
