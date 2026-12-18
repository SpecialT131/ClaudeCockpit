// LoopbackHttpServer.cs – Minimaler HTTP-Server auf 127.0.0.1 für die Tests der Update-Funktion
// Zweck: Je Verbindung eine Anfrage lesen (Anfragezeile und Kopfzeilen werden mitgeschrieben) und eine Antwort aus einem
//        Skript schicken: Status, Kopfzeilen, Körper, abweichende Content-Length, „nach n Bytes hängen“ oder gar nicht
//        antworten. Nur Loopback, nie ein anderes Netz.
// Stand: 2026-12-17
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ClaudeCockpit.Core.Tests;

internal sealed record LoopbackRequest(string RequestLine, IReadOnlyList<KeyValuePair<string, string>> Headers)
{
    public string? Header(string name) =>
        Headers.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}

internal sealed record LoopbackReply(
    int Status = 200,
    IReadOnlyList<KeyValuePair<string, string>>? Headers = null,
    byte[]? Body = null,
    long? ContentLength = null,   // abweichend vom Körper
    int? HangAfterBodyBytes = null,   // nach n Körperbytes nichts mehr senden, Verbindung offen lassen
    bool Silent = false)   // gar nichts senden
{
    public static LoopbackReply Redirect(int status, string location, params KeyValuePair<string, string>[] more) =>
        new(status, [new("Location", location), .. more]);
}

internal sealed class LoopbackHttpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<LoopbackRequest, LoopbackReply> _script;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<LoopbackRequest> _requests = [];
    private readonly Task _loop;

    public LoopbackHttpServer(Func<LoopbackRequest, LoopbackReply> script)
    {
        _script = script;
        _listener.Start();
        _loop = Task.Run(AcceptLoop);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public string FeedUrl => $"http://127.0.0.1:{Port}/";

    public IReadOnlyList<LoopbackRequest> Requests { get { lock (_requests) return [.. _requests]; } }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch { return; }
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            var head = new List<byte>();
            var one = new byte[1];
            while (!EndsWithBlankLine(head))
            {
                if (await stream.ReadAsync(one, _stop.Token) == 0) return;
                head.Add(one[0]);
            }
            var lines = Encoding.ASCII.GetString([.. head]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            var headers = lines.Skip(1).Select(l => { var i = l.IndexOf(':'); return new KeyValuePair<string, string>(l[..i], l[(i + 1)..].Trim()); }).ToList();
            var request = new LoopbackRequest(lines[0], headers);
            lock (_requests) _requests.Add(request);

            var reply = _script(request);
            if (reply.Silent) { await Task.Delay(Timeout.Infinite, _stop.Token); return; }

            var body = reply.Body ?? [];
            var sb = new StringBuilder($"HTTP/1.1 {reply.Status} X\r\n");
            foreach (var h in reply.Headers ?? []) sb.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
            sb.Append("Content-Length: ").Append(reply.ContentLength ?? body.Length).Append("\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), _stop.Token);
            if (reply.HangAfterBodyBytes is { } n)
            {
                await stream.WriteAsync(body.AsMemory(0, Math.Min(n, body.Length)), _stop.Token);
                await stream.FlushAsync(_stop.Token);
                await Task.Delay(Timeout.Infinite, _stop.Token);
                return;
            }
            await stream.WriteAsync(body, _stop.Token);
            await stream.FlushAsync(_stop.Token);
        }
        catch { /* Verbindung weg oder Server beendet */ }
    }

    private static bool EndsWithBlankLine(List<byte> b) =>
        b.Count >= 4 && b[^4] == '\r' && b[^3] == '\n' && b[^2] == '\r' && b[^1] == '\n';

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try { await _loop; } catch { }
        _stop.Dispose();
    }
}
