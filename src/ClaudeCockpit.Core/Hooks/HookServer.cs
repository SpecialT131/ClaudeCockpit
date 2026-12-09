// HookServer.cs – minimaler HTTP-Empfänger für Claude-Code-HTTP-Hooks auf 127.0.0.1
// Zweck: Claude Code POSTet jedes Hook-Ereignis als JSON (type "http"). Der Server liest die Anfrage ganz, fragt die
//        Absenderprobe, antwortet mit 200 und leerem Body (= Erfolg ohne Entscheidung) und reicht das Ereignis danach
//        mit seinem Absender weiter. Kein http.sys (keine URL-ACL, keine Adminrechte), kein Kestrel – nur TcpListener.
// Stand: 2026-11-30
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Hooks;

public sealed class HookServer : IAsyncDisposable
{
    public const string TokenHeader = "X-Cockpit-Token";

    /// <summary>Kopfzeile mit <c>${CLAUDE_JOB_DIR}</c> (HookSettingsBuilder): leer in der Hauptsitzung, in einer
    /// Hintergrund-Sitzung der Pfad ihres Job-Ordners.</summary>
    public const string JobHeader = "X-Cockpit-Job";
    internal const int MaxHeaderBytes = 64 * 1024;
    internal const int MaxBodyBytes = 16 * 1024 * 1024;

    private readonly string _token;
    private readonly Action<HookEvent> _onEvent;
    private readonly Action<string> _log;
    private readonly Action<string> _warn;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<HookConnection, HookProbeResult>? _probe;
    private readonly Action<StatusLineReport>? _onStatusLine;
    private readonly FailureLogGate _probeFailures = new();   // nicht threadsicher: nur unter _probeFailuresLock
    private readonly Lock _probeFailuresLock = new();
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;

    /// <param name="probe">Absenderprobe (Kopf der Datei); null = keine Probe, jeder Hook mit <see cref="HookPeer.Unknown"/>.</param>
    /// <param name="onStatusLine">Empfänger der Eingabe der Statuszeile (<c>POST /statusline</c>); null = angenommen und verworfen.</param>
    /// <param name="warn">Ziel der Warnungen der Probe (<see cref="HookProbeResult.Warning"/>, nach der 200); null =
    /// <paramref name="log"/>.</param>
    public HookServer(string token, Action<HookEvent> onEvent, Action<string>? log = null, Func<DateTimeOffset>? clock = null,
                      Func<HookConnection, HookProbeResult>? probe = null, Action<string>? warn = null,
                      Action<StatusLineReport>? onStatusLine = null)
    {
        _onStatusLine = onStatusLine;
        _token = token;
        _onEvent = onEvent;
        _log = log ?? (_ => { });
        _warn = warn ?? _log;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _probe = probe;
    }

    public int Port { get; private set; }
    public long Received => Interlocked.Read(ref _received);
    private long _received;

    /// <summary>Basis-URL, z. B. http://127.0.0.1:51234</summary>
    public string BaseUrl => $"http://127.0.0.1:{Port}";

    public void Start(int port = 0)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start(64);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
        _log($"HookServer lauscht auf {BaseUrl}");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex)
            {
                _log($"HookServer: Accept-Fehler {ex.SocketErrorCode}");
                continue;
            }
            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private static bool IsHealth(HttpMini.Request r) => r.Method == "GET" && r.Path == "/health";

    private bool TokenMatches(HttpMini.Request r) =>
        string.Equals(r.Header(TokenHeader), _token, StringComparison.Ordinal);

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        client.NoDelay = true;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var stream = client.GetStream();
            var request = await HttpMini.ReadRequestAsync(stream, MaxHeaderBytes, MaxBodyBytes, timeout.Token,
                r => IsHealth(r) || TokenMatches(r)).ConfigureAwait(false);
            if (request is null)
            {
                await HttpMini.WriteResponseAsync(stream, 400, "Bad Request", timeout.Token).ConfigureAwait(false);
                return;
            }

            if (IsHealth(request))
            {
                await HttpMini.WriteResponseAsync(stream, 200, "OK", timeout.Token, "ok").ConfigureAwait(false);
                return;
            }

            if (!TokenMatches(request))
            {
                _log($"HookServer: falscher Token für {request.Path}");
                await HttpMini.WriteResponseAsync(stream, 403, "Forbidden", timeout.Token).ConfigureAwait(false);
                return;
            }

            if (request.Method == "POST" && request.Path == "/statusline")
            {
                await HandleStatusLineAsync(client, stream, request, timeout.Token).ConfigureAwait(false);
                return;
            }

            if (request.Method != "POST" || !request.Path.StartsWith("/hook/", StringComparison.Ordinal))
            {
                await HttpMini.WriteResponseAsync(stream, 404, "Not Found", timeout.Token).ConfigureAwait(false);
                return;
            }

            // Erst antworten, dann verarbeiten: Claude Code wartet nicht auf die Oberfläche (AnswerAsync).
            var route = Uri.UnescapeDataString(request.Path["/hook/".Length..]);
            if (await AnswerAsync(client, stream, request, route, timeout.Token).ConfigureAwait(false) is not { } peer) return;

            var evt = HookEvent.TryParse(route, request.Body, _clock(), HookOrigin.From(request.Header(JobHeader), peer));
            if (evt is null)
            {
                LogInvalidJson(route, request.Body.Length);
                return;
            }
            Interlocked.Increment(ref _received);
            Deliver(route, () => _onEvent(evt));
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (Exception ex)
        {
            _log($"HookServer: Fehler bei einer Verbindung: {Describe(ex)}");
        }
    }

    /// <summary>Gemeinsamer Teil von Hook und Statuszeile: Ein verworfener (zu großer) Body bekommt 200 ohne Probe und
    /// einen Protokolleintrag; sonst fragt es die Probe genau einmal, antwortet 200 mit leerem Body und schreibt die
    /// Zeilen der Probe erst danach. Rückgabe: der Absender;
    /// null = verworfen, der Aufrufer parst nicht. <paramref name="keepUnanswered"/>: scheitert das Senden der 200 (der
    /// Absender ist schon fort), gilt die ganz gelesene Anfrage trotzdem als angekommen (Statuszeile, Kopf der Datei).</summary>
    private async Task<HookPeer?> AnswerAsync(TcpClient client, NetworkStream stream, HttpMini.Request request, string route,
                                              CancellationToken ct, bool keepUnanswered = false)
    {
        if (request.BodyTooLarge)
        {
            await HttpMini.WriteResponseAsync(stream, 200, "OK", ct).ConfigureAwait(false);
            _log(string.Create(CultureInfo.InvariantCulture,
                $"HookServer: Body für {route} zu groß ({request.BodyLength} Bytes, Grenze {MaxBodyBytes}), verworfen"));
            return null;
        }
        var probe = Probe(client, route);
        try
        {
            await HttpMini.WriteResponseAsync(stream, 200, "OK", ct).ConfigureAwait(false);
        }
        catch (IOException) when (keepUnanswered)
        {
            // Absender fort (Verbindung zurückgesetzt): melden wie nach einer gesendeten 200.
        }
        finally
        {
            if (probe.FailureLine is { } failure) _log(failure);
            if (probe.Warning is { } warning) _warn(warning);
        }
        return probe.Peer;
    }

    /// <summary>Eingabe der Statuszeile: nach <see cref="AnswerAsync"/> erst lesen und melden; ohne Empfänger gleich zurück.</summary>
    private async Task HandleStatusLineAsync(TcpClient client, NetworkStream stream, HttpMini.Request request, CancellationToken ct)
    {
        const string route = HookPeerRules.StatusLineRoute;
        var received = _clock();   // Ankunft vor Probe und Antwort: eine verspätet gemeldete Statuszeile bleibt die ältere
        if (await AnswerAsync(client, stream, request, route, ct, keepUnanswered: true).ConfigureAwait(false) is not { } peer) return;
        if (_onStatusLine is not { } onStatusLine) return;

        var report = StatusLineReport.TryParse(request.Body, received, HookOrigin.From(request.Header(JobHeader), peer));
        if (report is null)
        {
            LogInvalidJson(route, request.Body.Length);
            return;
        }
        Deliver(route, () => onStatusLine(report));
    }

    private void LogInvalidJson(string route, int length) =>
        _log(string.Create(CultureInfo.InvariantCulture, $"HookServer: ungültiges JSON für {route} ({length} Bytes), verworfen"));

    private void Deliver(string route, Action action)
    {
        try { action(); }
        catch (Exception ex) { _log($"HookServer: Fehler bei Verarbeitung {route}: {Describe(ex)}"); }
    }

    /// <summary>Ergebnis von <see cref="Probe"/>: Absender, Warnung der Probe und die Zeile zu ihrer Ausnahme – beide
    /// schreibt der Aufrufer erst nach der 200 (Kopf der Datei).</summary>
    private readonly record struct ProbeOutcome(HookPeer Peer, string? Warning, string? FailureLine);

    /// <summary>Ruft die Absenderprobe genau einmal; ohne Probe oder bei einer Ausnahme <see cref="HookPeer.Unknown"/>,
    /// bei einer Ausnahme nur ihr Typ in <see cref="ProbeOutcome.FailureLine"/>, gedrosselt (Kopf der Datei). Schreibt
    /// selbst nichts ins Protokoll.</summary>
    private ProbeOutcome Probe(TcpClient client, string route)
    {
        if (_probe is null) return new ProbeOutcome(HookPeer.Unknown, null, null);
        try
        {
            var clientPort = ((IPEndPoint)client.Client.RemoteEndPoint!).Port;
            var result = _probe(new HookConnection(clientPort, Port, route));
            return new ProbeOutcome(result.Peer ?? HookPeer.Unknown, result.Warning, null);
        }
        catch (Exception ex)
        {
            bool log;
            long count;
            lock (_probeFailuresLock)
            {
                log = _probeFailures.ShouldLog();
                count = _probeFailures.Count;
            }
            var line = !log ? null
                : count == 1
                    ? $"HookServer: Absenderprobe fehlgeschlagen ({ex.GetType().Name})."
                    : string.Create(CultureInfo.InvariantCulture,
                        $"HookServer: Absenderprobe fehlgeschlagen ({ex.GetType().Name}; {count}. Fehler).");
            return new ProbeOutcome(HookPeer.Unknown, null, line);
        }
    }

    /// <summary>Typ der Ausnahme (bei <see cref="SocketException"/> mit <see cref="SocketException.SocketErrorCode"/>)
    /// und Aufrufliste, nie die Meldung: Sie kann Inhalte aus dem Body enthalten.</summary>
    private static string Describe(Exception ex) =>
        (ex is SocketException socket ? $"{ex.GetType().Name} ({socket.SocketErrorCode})" : ex.GetType().Name) +
        "\n" + ex.StackTrace;

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { }
        if (_acceptLoop is not null)
        {
            try { await _acceptLoop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        _cts.Dispose();
    }
}

/// <summary>Sehr kleiner HTTP/1.1-Leser (Content-Length und chunked).</summary>
internal static class HttpMini
{
    /// <param name="Body">Inhalt; leer, wenn <see cref="BodyTooLarge"/>.</param>
    internal sealed record Request(string Method, string Path, Dictionary<string, string> Headers, byte[] Body)
    {
        public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;

        /// <summary>Größe des Bodies in Byte; bei <see cref="BodyTooLarge"/> die angekündigte (Content-Length bzw. Summe
        /// der Chunk-Größen).</summary>
        public long BodyLength { get; init; }

        /// <summary>Der Body war größer als die Grenze: ganz gelesen und verworfen, <see cref="Body"/> ist leer.</summary>
        public bool BodyTooLarge { get; init; }
    }

    /// <summary>
    /// Liest eine Anfrage. null = kaputte Anfrage (der Server antwortet 400): Ende vor dem Kopfende, Kopf einschließlich
    /// Leerzeile über <paramref name="maxHeader"/> Byte, keine Anfragezeile, ungültige Content-Length, ungültige oder
    /// unvollständige Chunk-Kodierung. Ein Body über <paramref name="maxBody"/> Byte wird ganz gelesen und verworfen,
    /// ohne ihn zu puffern (<see cref="Request.BodyTooLarge"/>; chunked höchstens bis zur Grenze). Ein Body mit
    /// Content-Length, der vorzeitig endet, wird gekürzt angenommen. Nach dem Kopf fragt sie
    /// <paramref name="wantsBody"/>: false → Anfrage mit leerem, ungelesenem Body.
    /// </summary>
    public static async Task<Request?> ReadRequestAsync(
        Stream stream, int maxHeader, int maxBody, CancellationToken ct, Func<Request, bool>? wantsBody = null)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            var n = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (n == 0) return null;
            buffer.Write(chunk, 0, n);
            headerEnd = IndexOfHeaderEnd(buffer.GetBuffer(), (int)buffer.Length);
            if (headerEnd < 0 && buffer.Length > maxHeader) return null;
        }
        // Auch ein Kopf, dessen Ende erst im Lesen über die Grenze ankam, ist zu groß.
        var bodyStart = headerEnd + 4;
        if (bodyStart > maxHeader) return null;

        var all = buffer.GetBuffer();
        var headerText = Encoding.ASCII.GetString(all, 0, headerEnd);
        var lines = headerText.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 2) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        // Nach dem Kopf entscheidet der Aufrufer, ob der Body gelesen wird (der Server weist ein falsches Token ab,
        // ohne auf den Body zu warten); sonst bleibt er leer und ungelesen.
        var path = first[1];
        var q = path.IndexOf('?');
        if (q >= 0) path = path[..q];
        if (wantsBody is not null && !wantsBody(new Request(first[0].ToUpperInvariant(), path, headers, [])))
            return new Request(first[0].ToUpperInvariant(), path, headers, []);

        var reader = new BodyReader(stream, all.AsSpan(bodyStart, (int)buffer.Length - bodyStart));
        byte[] body;
        long bodyLength;
        bool tooLarge;
        if (headers.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            if (await ReadChunkedAsync(reader, maxHeader, maxBody, ct).ConfigureAwait(false) is not { } decoded) return null;
            (body, bodyLength, tooLarge) = decoded;
        }
        else
        {
            long length = 0;
            if (headers.TryGetValue("Content-Length", out var cl) &&
                !long.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out length))
            {
                return null; // RFC 9112, 6.3: ungültige Länge ohne Transfer-Encoding → 400
            }

            if (length > maxBody)
            {
                await reader.CopyAsync(length, null, ct).ConfigureAwait(false);
                (body, bodyLength, tooLarge) = ([], length, true);
            }
            else
            {
                var output = new MemoryStream();
                await reader.CopyAsync(length, output, ct).ConfigureAwait(false);
                body = output.ToArray();
                (bodyLength, tooLarge) = (body.Length, false);
            }
        }

        return new Request(first[0].ToUpperInvariant(), path, headers, body) { BodyLength = bodyLength, BodyTooLarge = tooLarge };
    }

    /// <summary>
    /// Dekodiert einen chunked Body beim Lesen. Übersteigt die Summe der Chunk-Größen <paramref name="maxBody"/>, liest
    /// es den Rest nur noch und verwirft ihn. Zeilen (Größe, Trailer) höchstens
    /// <paramref name="maxLine"/> Byte, alle Trailer zusammen ebenso. null = ungültig oder unvollständig.
    /// </summary>
    private static async Task<(byte[] Body, long Length, bool TooLarge)?> ReadChunkedAsync(
        BodyReader reader, int maxLine, int maxBody, CancellationToken ct)
    {
        MemoryStream? output = new();
        long total = 0;
        while (true)
        {
            var line = await reader.ReadLineAsync(maxLine, ct).ConfigureAwait(false);
            if (line is null) return null;
            var sizeText = line.Split(';')[0].Trim();
            // Höchstens 15 Hex-Ziffern: Die Größe bleibt positiv.
            if (sizeText.Length is 0 or > 15 ||
                !long.TryParse(sizeText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size))
            {
                return null;
            }
            if (size == 0) break;

            total = total > long.MaxValue - size ? long.MaxValue : total + size;
            if (output is not null && total > maxBody) output = null; // ab hier nur noch lesen und verwerfen
            if (await reader.CopyAsync(size, output, ct).ConfigureAwait(false) < size) return null;
            if (await reader.ReadLineAsync(maxLine, ct).ConfigureAwait(false) is not "") return null; // CRLF hinter den Daten
        }

        var trailers = 0;
        while (await reader.ReadLineAsync(maxLine, ct).ConfigureAwait(false) is { } trailer)
        {
            if (trailer.Length == 0) return (output?.ToArray() ?? [], total, output is null);
            trailers += trailer.Length + 2;
            if (trailers > maxLine) return null;
        }
        return null; // Ende vor der Leerzeile nach dem letzten Chunk
    }

    /// <summary>Liest den Body nach dem Kopf: zuerst die mit dem Kopf schon gelesenen Bytes, dann aus dem Strom.</summary>
    private sealed class BodyReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buffer;
        private int _pos;
        private int _end;

        public BodyReader(Stream stream, ReadOnlySpan<byte> alreadyRead)
        {
            _stream = stream;
            _buffer = new byte[Math.Max(8192, alreadyRead.Length)];
            alreadyRead.CopyTo(_buffer);
            _end = alreadyRead.Length;
        }

        /// <summary>Füllt den Puffer, wenn er leer ist; false = Ende des Stroms.</summary>
        private async ValueTask<bool> FillAsync(CancellationToken ct)
        {
            if (_pos < _end) return true;
            _pos = 0;
            _end = await _stream.ReadAsync(_buffer, ct).ConfigureAwait(false);
            return _end > 0;
        }

        /// <summary>Eine Zeile bis LF (ein CR davor fällt weg) als ASCII; null = Ende des Stroms vor dem LF oder Zeile
        /// länger als <paramref name="maxLength"/>.</summary>
        public async ValueTask<string?> ReadLineAsync(int maxLength, CancellationToken ct)
        {
            var line = new StringBuilder();
            while (await FillAsync(ct).ConfigureAwait(false))
            {
                var available = _buffer.AsSpan(_pos, _end - _pos);
                var lf = available.IndexOf((byte)'\n');
                var take = lf < 0 ? available.Length : lf;
                if (line.Length + take > maxLength + 1) return null; // + 1 für das CR
                line.Append(Encoding.ASCII.GetString(available[..take]));
                if (lf < 0)
                {
                    _pos += take;
                    continue;
                }
                _pos += take + 1;
                if (line.Length > 0 && line[^1] == '\r') line.Length--;
                return line.ToString();
            }
            return null;
        }

        /// <summary>Liest bis zu <paramref name="count"/> Byte nach <paramref name="destination"/> (null = verwerfen);
        /// Rückgabe = gelesene Byte, weniger nur am Ende des Stroms.</summary>
        public async ValueTask<long> CopyAsync(long count, Stream? destination, CancellationToken ct)
        {
            long done = 0;
            while (done < count && await FillAsync(ct).ConfigureAwait(false))
            {
                var n = (int)Math.Min(_end - _pos, count - done);
                destination?.Write(_buffer, _pos, n);
                _pos += n;
                done += n;
            }
            return done;
        }
    }

    private static int IndexOfHeaderEnd(byte[] data, int length) =>
        data.AsSpan(0, length).IndexOf("\r\n\r\n"u8);

    public static async Task WriteResponseAsync(Stream stream, int status, string reason, CancellationToken ct, string? body = null)
    {
        var payload = body is null ? [] : Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Length: {payload.Length}\r\n" +
                   (payload.Length > 0 ? "Content-Type: text/plain; charset=utf-8\r\n" : string.Empty) +
                   "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        if (payload.Length > 0) await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}
