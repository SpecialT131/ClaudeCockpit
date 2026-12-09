// McpServerLoopTests.cs – Schleife des Servers „cockpit-aufgaben“ über stdio
// Zweck: Anfragen laufen nebenläufig (ein langsames Werkzeug hält ping nicht auf), Antworten als je eine
//        Zeile UTF-8 ohne BOM mit \n; am Ende der Eingabe höchstens drainWait warten, dann Exit 0; beim Stoppsignal sofort
//        Exit 0, ohne auf offene Antworten oder das Lesen zu warten; eine zu lange oder ungültige Zeile ergibt einen Parse
//        Error mit id null, und der Server liest weiter. Rohre aus System.IO.Pipelines (im Speicher, ohne Fenster).
//        Das langsame Werkzeug blockiert synchron wie AutoTaskStore.Update unter dem Mutex.
//        Ein Schreiben, das beim Ende schon läuft, bekommt höchstens CloseWait
//        (200 ms) – sonst schnitte das Prozessende eine halbe Zeile ab; danach endet der Server trotzdem.
// Stand: 2026-11-18
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpServerLoopTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);

    private static string Request(string id, string method, string? parameters = null) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"" + method + "\"" +
        (parameters is null ? "" : ",\"params\":" + parameters) + "}";

    private static string Call(string id, string tool, string arguments = "{}") =>
        Request(id, "tools/call", "{\"name\":\"" + tool + "\",\"arguments\":" + arguments + "}");

    /// <summary>Server mit Rohren im Speicher; der Test schreibt in <see cref="Input"/> und liest aus <see cref="Output"/>.</summary>
    private sealed class Rig
    {
        private volatile bool _stop;

        public Rig(TimeSpan drainWait, int? maxLineBytes = null, CancellationToken ct = default, Stream? output = null,
            TimeSpan? closeWait = null)
        {
            var dispatcher = new McpDispatcher(Tools, new McpServerInfo("1.1.0", "Anleitung."), Log.Enqueue);
            var input = Input.Reader.AsStream();
            output ??= Output.Writer.AsStream();
            Run = maxLineBytes is not null || closeWait is not null
                ? McpServerLoop.RunAsync(input, output, dispatcher, () => _stop, Poll, drainWait, ct,
                    maxLineBytes ?? McpLineReader.MaxLineBytes, closeWait)
                : McpServerLoop.RunAsync(input, output, dispatcher, () => _stop, Poll, drainWait, ct);
            Answers = new McpLineReader(Output.Reader.AsStream());
        }

        public Pipe Input { get; } = new(new PipeOptions(useSynchronizationContext: false));
        public Pipe Output { get; } = new(new PipeOptions(useSynchronizationContext: false));
        public McpFakeTools Tools { get; } = new();
        public ConcurrentQueue<string> Log { get; } = new();
        public Task<int> Run { get; }
        public McpLineReader Answers { get; }

        public void Stop() => _stop = true;

        public async Task SendAsync(string line) => await SendAsync(Encoding.UTF8.GetBytes(line + "\n"));

        public async Task SendAsync(byte[] bytes) => await Input.Writer.WriteAsync(bytes);

        public void EndInput() => Input.Writer.Complete();

        public async Task<JsonElement> NextAsync()
        {
            var line = await Answers.ReadAsync(CancellationToken.None).WaitAsync(Wait);
            Assert.NotNull(line);
            Assert.Equal(McpLineProblem.None, line.Problem);
            return McpDispatcherTests.Parse(line.Text!);
        }

        /// <summary>Nach dem Ende des Servers: alle übrigen Bytes der Ausgabe.</summary>
        public async Task<byte[]> RestAsync()
        {
            await Output.Writer.CompleteAsync();
            using var buffer = new MemoryStream();
            await Output.Reader.AsStream().CopyToAsync(buffer).WaitAsync(Wait);
            return buffer.ToArray();
        }
    }

    /// <summary>Werkzeug, das synchron blockiert, bis der Test es freigibt (höchstens <see cref="Wait"/> mal drei).</summary>
    private sealed class Blocking : IDisposable
    {
        public ManualResetEventSlim Started { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);

        public Task<McpToolResult> Handle(string name)
        {
            Started.Set();
            Release.Wait(Wait * 3);
            return Task.FromResult(new McpToolResult("fertig " + name, false));
        }

        public void Dispose()
        {
            Release.Set();
            Started.Dispose();
            // Release bleibt offen: ein Werkzeug-Thread kann nach dem Test noch darauf warten.
        }
    }

    [Fact]
    public async Task Langsames_Werkzeug_haelt_ping_nicht_auf()
    {
        using var slow = new Blocking();
        var rig = new Rig(TimeSpan.FromMinutes(1));
        rig.Tools.Call = (name, _, _) => slow.Handle(name);

        await rig.SendAsync(Call("1", "aendern", "{\"name\":\"x\"}"));
        Assert.True(slow.Started.Wait(Wait), "Werkzeug nicht gestartet");
        await rig.SendAsync(Request("2", "ping"));

        var first = await rig.NextAsync();
        Assert.Equal(2, first.GetProperty("id").GetInt32());
        Assert.Equal("{}", first.GetProperty("result").GetRawText());
        Assert.False(slow.Release.IsSet);

        slow.Release.Set();
        var second = await rig.NextAsync();
        Assert.Equal(1, second.GetProperty("id").GetInt32());
        Assert.Equal("fertig aendern", second.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());

        rig.EndInput();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
    }

    [Fact]
    public async Task Ende_der_Eingabe_beendet_mit_0()
    {
        var rig = new Rig(TimeSpan.FromMinutes(1));
        await rig.SendAsync(Request("1", "ping"));
        rig.EndInput();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
        Assert.Equal(1, (await rig.NextAsync()).GetProperty("id").GetInt32());
        Assert.Empty(await rig.RestAsync());

        // Ganz ohne Eingabe ebenso.
        var empty = new Rig(TimeSpan.FromMinutes(1));
        empty.EndInput();
        Assert.Equal(0, await empty.Run.WaitAsync(Wait));
        Assert.Empty(await empty.RestAsync());
    }

    [Fact]
    public async Task Ende_der_Eingabe_wartet_auf_offene_Antworten()
    {
        using var slow = new Blocking();
        var rig = new Rig(TimeSpan.FromSeconds(30));
        rig.Tools.Call = (name, _, _) => slow.Handle(name);

        await rig.SendAsync(Call("1", "aendern", "{\"name\":\"x\"}"));
        Assert.True(slow.Started.Wait(Wait));
        rig.EndInput();
        await Task.Delay(150);
        Assert.False(rig.Run.IsCompleted, "Server endete vor der offenen Antwort");

        slow.Release.Set();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
        Assert.Equal(1, (await rig.NextAsync()).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Ende_der_Eingabe_wartet_hoechstens_drainWait()
    {
        using var slow = new Blocking();
        var rig = new Rig(TimeSpan.FromMilliseconds(200));
        rig.Tools.Call = (name, _, _) => slow.Handle(name);

        await rig.SendAsync(Call("1", "aendern", "{\"name\":\"x\"}"));
        Assert.True(slow.Started.Wait(Wait));
        var clock = Stopwatch.StartNew();
        rig.EndInput();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Ende nach {clock.Elapsed}");

        // Die Antwort, die nach dem Ende fertig wird, schreibt der Server nicht mehr.
        slow.Release.Set();
        await Task.Delay(200);
        Assert.Empty(await rig.RestAsync());
    }

    [Fact]
    public async Task Stoppsignal_beendet_den_Server()
    {
        // Eingabe bleibt offen, ein Werkzeug hängt, drainWait wäre eine Minute – trotzdem sofort Exit 0.
        using var slow = new Blocking();
        var rig = new Rig(TimeSpan.FromMinutes(1));
        rig.Tools.Call = (name, _, _) => slow.Handle(name);

        await rig.SendAsync(Call("1", "aendern", "{\"name\":\"x\"}"));
        Assert.True(slow.Started.Wait(Wait));
        await rig.SendAsync(Request("2", "ping"));
        Assert.Equal(2, (await rig.NextAsync()).GetProperty("id").GetInt32());

        var clock = Stopwatch.StartNew();
        rig.Stop();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Ende nach {clock.Elapsed}");

        // Nach dem Ende schreibt der Server nichts mehr, auch nicht die Antwort des Werkzeugs.
        slow.Release.Set();
        await Task.Delay(200);
        Assert.Empty(await rig.RestAsync());
    }

    [Fact]
    public async Task Stoppsignal_wartet_auf_ein_laufendes_Schreiben()
    {
        // Claude liest gerade nicht, das Schreiben einer Antwort hängt; dann kommt das Signal. Der
        // Server endet erst, wenn die Zeile ganz draußen ist (hier mit langer Frist, damit die Messung nicht wackelt).
        var gated = new McpGatedStream();
        var rig = new Rig(TimeSpan.FromMinutes(1), output: gated, closeWait: Wait);
        await rig.SendAsync(Request("1", "ping"));
        Assert.True(gated.WriteStarted.Wait(Wait), "Schreiben nicht begonnen");

        rig.Stop();
        await Task.Delay(300);   // das Signal wird alle 20 ms geprüft
        Assert.False(rig.Run.IsCompleted, "Server endete mitten im Schreiben");

        gated.Release();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
        var text = Encoding.UTF8.GetString(gated.Written);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        Assert.Equal(1, McpDispatcherTests.Parse(text[..^1]).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Stoppsignal_wartet_hoechstens_CloseWait_auf_das_Schreiben()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(200), McpServerLoop.CloseWait);
        var gated = new McpGatedStream();
        var rig = new Rig(TimeSpan.FromMinutes(1), output: gated);
        await rig.SendAsync(Request("1", "ping"));
        Assert.True(gated.WriteStarted.Wait(Wait), "Schreiben nicht begonnen");

        var clock = Stopwatch.StartNew();
        rig.Stop();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
        Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(150), $"Ende schon nach {clock.Elapsed}");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Ende erst nach {clock.Elapsed}");
        gated.Release();
    }

    [Fact]
    public async Task Stoppsignal_vor_dem_ersten_Lesen()
    {
        var rig = new Rig(TimeSpan.FromMinutes(1));
        rig.Stop();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
        Assert.Empty(await rig.RestAsync());
    }

    [Fact]
    public async Task Abbruch_beendet_wie_das_Stoppsignal()
    {
        using var cts = new CancellationTokenSource();
        var rig = new Rig(TimeSpan.FromMinutes(1), ct: cts.Token);
        await rig.SendAsync(Request("1", "ping"));
        Assert.Equal(1, (await rig.NextAsync()).GetProperty("id").GetInt32());
        await cts.CancelAsync();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
    }

    [Fact]
    public async Task Ausgabe_ist_UTF8_ohne_BOM_je_Zeile_ein_LF()
    {
        const string text = "Grüße 😀 – „Aufgabe“\nZeile 2\r\nZeile 3\u2028";
        var rig = new Rig(TimeSpan.FromMinutes(1));
        rig.Tools.Call = (_, _, _) => Task.FromResult(new McpToolResult(text, false));

        await rig.SendAsync(Request("1", "initialize", "{\"protocolVersion\":\"2025-11-25\"}"));
        await rig.SendAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        await rig.SendAsync(Request("2", "tools/list"));
        await rig.SendAsync(Call("3", "lesen", "{\"taskId\":\"ä😀\"}"));
        await rig.SendAsync(Request("4", "ping"));
        rig.EndInput();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));

        var bytes = await rig.RestAsync();
        Assert.Equal((byte)'{', bytes[0]);   // kein BOM (EF BB BF) vorn
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.DoesNotContain((byte)'\r', bytes);
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var lines = strict.GetString(bytes, 0, bytes.Length - 1).Split('\n');
        Assert.Equal(4, lines.Length);   // die Benachrichtigung bekommt keine Antwort
        var answers = lines.Select(McpDispatcherTests.Parse).ToList();
        Assert.Equal([1, 2, 3, 4], answers.Select(a => a.GetProperty("id").GetInt32()).Order());
        var call = answers.Single(a => a.GetProperty("id").GetInt32() == 3);
        Assert.Equal(text, call.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.DoesNotContain(answers, a => a.ValueKind != JsonValueKind.Object);
    }

    [Fact]
    public async Task Zu_lange_Zeile_gibt_Parse_Error_mit_id_null()
    {
        var rig = new Rig(TimeSpan.FromSeconds(2), maxLineBytes: 1024);
        await rig.SendAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"x\":\"" + new string('x', 2000) + "\"}");
        await rig.SendAsync(Request("5", "ping"));

        var error = await rig.NextAsync();
        Assert.Equal(-32700, McpDispatcherTests.ErrorCode(error));
        Assert.Equal(JsonValueKind.Null, error.GetProperty("id").ValueKind);
        var ping = await rig.NextAsync();
        Assert.Equal(5, ping.GetProperty("id").GetInt32());
        Assert.Contains(rig.Log, l => l.Contains("zu lang", StringComparison.Ordinal));

        rig.EndInput();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
    }

    [Fact]
    public async Task Ungueltiges_UTF8_gibt_Parse_Error_und_liest_weiter()
    {
        var rig = new Rig(TimeSpan.FromSeconds(2));
        await rig.SendAsync([0x7B, 0xFF, 0x7D, 0x0A]);
        await rig.SendAsync(Request("6", "ping"));

        var error = await rig.NextAsync();
        Assert.Equal(-32700, McpDispatcherTests.ErrorCode(error));
        Assert.Equal(JsonValueKind.Null, error.GetProperty("id").ValueKind);
        Assert.Equal(6, (await rig.NextAsync()).GetProperty("id").GetInt32());

        rig.EndInput();
        Assert.Equal(0, await rig.Run.WaitAsync(Wait));
    }

    [Fact]
    public async Task Kaputte_Ausgabe_beendet_den_Server_mit_1()
    {
        // Claude liest nicht mehr (Rohr geschlossen): Der Server endet, statt weiter Antworten zu verlieren.
        var rig = new Rig(TimeSpan.FromMinutes(1), output: new McpBrokenStream());
        await rig.SendAsync(Request("1", "ping"));
        Assert.Equal(1, await rig.Run.WaitAsync(Wait));
    }

    [Fact]
    public void Ungueltige_Argumente_werden_abgelehnt()
    {
        var dispatcher = new McpDispatcher(new McpFakeTools(), new McpServerInfo("1", "x"), _ => { });
        var s = new MemoryStream();
        Assert.Throws<ArgumentNullException>(() => { _ = McpServerLoop.RunAsync(null!, s, dispatcher, () => false, Poll, Poll, default); });
        Assert.Throws<ArgumentNullException>(() => { _ = McpServerLoop.RunAsync(s, null!, dispatcher, () => false, Poll, Poll, default); });
        Assert.Throws<ArgumentNullException>(() => { _ = McpServerLoop.RunAsync(s, s, null!, () => false, Poll, Poll, default); });
        Assert.Throws<ArgumentNullException>(() => { _ = McpServerLoop.RunAsync(s, s, dispatcher, null!, Poll, Poll, default); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = McpServerLoop.RunAsync(s, s, dispatcher, () => false, TimeSpan.Zero, Poll, default); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = McpServerLoop.RunAsync(s, s, dispatcher, () => false, Poll, TimeSpan.FromSeconds(-1), default); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = McpServerLoop.RunAsync(s, s, dispatcher, () => false, Poll, Poll, default, 0); });
        var tooLong = TimeSpan.FromDays(60);   // über der Grenze von Task.Delay (≈ 49,7 Tage)
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = McpServerLoop.RunAsync(s, s, dispatcher, () => false, tooLong, Poll, default); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = McpServerLoop.RunAsync(s, s, dispatcher, () => false, Poll, tooLong, default); });
    }
}

/// <summary>Ausgabe, deren Schreiben hängt, bis der Test es freigibt – wie ein volles Rohr, wenn Claude nicht liest.</summary>
internal sealed class McpGatedStream : Stream
{
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly MemoryStream _written = new();
    private readonly object _lock = new();

    /// <summary>Gesetzt, sobald ein Schreiben begonnen hat.</summary>
    public ManualResetEventSlim WriteStarted { get; } = new(false);

    /// <summary>Alles, was bisher ganz geschrieben wurde.</summary>
    public byte[] Written { get { lock (_lock) return _written.ToArray(); } }

    public void Release() => _release.TrySetResult();

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        WriteStarted.Set();
        await _release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        lock (_lock) _written.Write(buffer.Span);
    }
}

/// <summary>Ausgabe, deren Schreiben scheitert wie ein geschlossenes Rohr.</summary>
internal sealed class McpBrokenStream : Stream
{
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => throw new IOException("Die Pipe wurde beendet.");
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Die Pipe wurde beendet.");
}
