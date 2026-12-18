// UpdateHttpTests.cs – Tests für UpdateHttp (Abruf und Download) gegen einen Server auf 127.0.0.1
// Zweck: Kopfzeilen, Status, Größen, Hash, Weiterleitungen, Zeitgrenzen, Abbruch.
//        Nie ins Netz, nur Loopback; Dateien nur unter dem Temp-Ordner.
// Stand: 2026-12-17
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateHttpTests : IDisposable
{
    private static readonly UpdateVersion Installed = new(1, 6, 0);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-updhttp-" + Guid.NewGuid().ToString("N"));

    public UpdateHttpTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Part => Path.Combine(_dir, "setup.part");

    private static UpdateHttp Make(int port, TimeSpan? request = null, TimeSpan? idle = null)
    {
        Assert.True(UpdateUrlPolicy.TryCreateTestFeed($"http://127.0.0.1:{port}/", out var policy));
        return new UpdateHttp(policy, Installed, request ?? TimeSpan.FromSeconds(10), idle ?? TimeSpan.FromSeconds(10));
    }

    private static (byte[] Data, UpdateManifest Manifest) Payload(int size = 1_048_576)
    {
        var data = RandomNumberGenerator.GetBytes(size);
        return (data, new UpdateManifest(new UpdateVersion(1, 6, 1), "ClaudeCockpit-Setup-1.6.1.exe", size,
            Convert.ToHexStringLower(SHA256.HashData(data))));
    }

    private static Uri Url(LoopbackHttpServer s, string path = "a") => new($"http://127.0.0.1:{s.Port}/{path}");

    private static void OnlyHeaders(LoopbackRequest r, params string[] allowed) =>
        Assert.All(r.Headers, h => Assert.Contains(h.Key, allowed, StringComparer.OrdinalIgnoreCase));

    // ---- Abruf ----

    [Fact]
    public async Task Abruf_sendet_nur_erlaubte_Kopfzeilen()
    {
        await using var s = new LoopbackHttpServer(_ => new(200, Body: "{}"u8.ToArray()));
        using var http = Make(s.Port);
        using var activity = new Activity("test").Start();
        Assert.NotNull(Activity.Current);
        var r = await http.FetchLatestAsync(CancellationToken.None);
        Assert.Equal(UpdateFetchStatus.Ok, r.Status);
        var req = Assert.Single(s.Requests);
        Assert.Equal("GET /releases/latest HTTP/1.1", req.RequestLine);
        OnlyHeaders(req, "Host", "User-Agent", "Accept", "X-GitHub-Api-Version");
        Assert.Equal("ClaudeCockpit/1.6.0", req.Header("User-Agent"));
        Assert.Equal("application/vnd.github+json", req.Header("Accept"));
        Assert.Equal("2022-11-28", req.Header("X-GitHub-Api-Version"));
    }

    [Fact]
    public async Task Antwort_200_liefert_Json()
    {
        await using var s = new LoopbackHttpServer(_ => new(200, Body: Encoding.UTF8.GetBytes("{\"tag_name\":\"v1.7.0 ä\"}")));
        using var http = Make(s.Port);
        var r = await http.FetchLatestAsync(CancellationToken.None);
        Assert.Equal(UpdateFetchStatus.Ok, r.Status);
        Assert.Equal("{\"tag_name\":\"v1.7.0 ä\"}", r.Json);
    }

    [Fact]
    public async Task Status_403_ist_HttpError()
    {
        await using var s = new LoopbackHttpServer(_ => new(403));
        using var http = Make(s.Port);
        var r = await http.FetchLatestAsync(CancellationToken.None);
        Assert.Equal(UpdateFetchStatus.HttpError, r.Status);
        Assert.Equal(403, r.HttpStatus);
    }

    [Fact]
    public async Task Status_301_wird_nicht_verfolgt()
    {
        await using var s = new LoopbackHttpServer(_ => LoopbackReply.Redirect(301, "/other"));
        using var http = Make(s.Port);
        var r = await http.FetchLatestAsync(CancellationToken.None);
        Assert.Equal(UpdateFetchStatus.HttpError, r.Status);
        Assert.Equal(301, r.HttpStatus);
        Assert.Single(s.Requests);
    }

    [Fact]
    public async Task Antwort_ueber_1_MiB_TooLarge()
    {
        await using var s = new LoopbackHttpServer(_ => new(200, Body: new byte[UpdateHttp.MaxJsonBytes + 1]));
        using var http = Make(s.Port);
        Assert.Equal(UpdateFetchStatus.TooLarge, (await http.FetchLatestAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Antwort_genau_1_MiB_ist_Ok()
    {
        await using var s = new LoopbackHttpServer(_ => new(200, Body: [.. "\""u8.ToArray(), .. new byte[UpdateHttp.MaxJsonBytes - 2], .. "\""u8.ToArray()]));
        using var http = Make(s.Port);
        Assert.Equal(UpdateFetchStatus.Ok, (await http.FetchLatestAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Port_zu_NoResponse()
    {
        int port;
        await using (var s = new LoopbackHttpServer(_ => new(200))) port = s.Port;
        using var http = Make(port);
        Assert.Equal(UpdateFetchStatus.NoResponse, (await http.FetchLatestAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Server_schweigt_NoResponse()
    {
        await using var s = new LoopbackHttpServer(_ => new(Silent: true));
        using var http = Make(s.Port, request: TimeSpan.FromSeconds(1));
        var sw = Stopwatch.StartNew();
        Assert.Equal(UpdateFetchStatus.NoResponse, (await http.FetchLatestAsync(CancellationToken.None)).Status);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8));
    }

    [Fact]
    public async Task Abruf_Abbruch_durch_Aufrufer_wirft()
    {
        await using var s = new LoopbackHttpServer(_ => new(Silent: true));
        using var http = Make(s.Port);
        using var cts = new CancellationTokenSource(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => http.FetchLatestAsync(cts.Token));
    }

    // ---- Laden ----

    [Fact]
    public async Task Laden_ok()
    {
        var (data, m) = Payload();
        await using var s = new LoopbackHttpServer(_ => new(200, Body: data));
        using var http = Make(s.Port);
        var r = await http.DownloadAsync(Url(s), m, Part, CancellationToken.None);
        Assert.Equal(UpdateDownloadStatus.Ok, r.Status);
        Assert.Equal(data, await File.ReadAllBytesAsync(Part));
        var req = Assert.Single(s.Requests);
        OnlyHeaders(req, "Host", "User-Agent", "Accept");
        Assert.Equal("application/octet-stream", req.Header("Accept"));
        Assert.Equal("ClaudeCockpit/1.6.0", req.Header("User-Agent"));
        Assert.DoesNotContain("?", r.Detail);
    }

    [Fact]
    public async Task Falscher_Hash_Corrupt_Datei_weg()
    {
        var (data, m) = Payload();
        var bad = (byte[])data.Clone(); bad[10] ^= 1;
        await using var s = new LoopbackHttpServer(_ => new(200, Body: bad));
        using var http = Make(s.Port);
        Assert.Equal(UpdateDownloadStatus.Corrupt, (await http.DownloadAsync(Url(s), m, Part, CancellationToken.None)).Status);
        Assert.False(File.Exists(Part));
    }

    [Fact]
    public async Task Ein_Byte_zu_viel_Corrupt()
    {
        var (data, m) = Payload(100_000);
        await using var s = new LoopbackHttpServer(_ => new(200, Body: [.. data, 0]));
        using var http = Make(s.Port);
        Assert.Equal(UpdateDownloadStatus.Corrupt, (await http.DownloadAsync(Url(s), m, Part, CancellationToken.None)).Status);
        Assert.False(File.Exists(Part));
    }

    [Fact]
    public async Task Ein_Byte_zu_wenig_Corrupt()
    {
        var (data, m) = Payload(100_000);
        await using var s = new LoopbackHttpServer(_ => new(200, Body: data[..^1]));
        using var http = Make(s.Port);
        Assert.Equal(UpdateDownloadStatus.Corrupt, (await http.DownloadAsync(Url(s), m, Part, CancellationToken.None)).Status);
        Assert.False(File.Exists(Part));
    }

    [Fact]
    public async Task Leerlauf_Failed()
    {
        var (data, m) = Payload(200_000);
        await using var s = new LoopbackHttpServer(_ => new(200, Body: data, HangAfterBodyBytes: 100_000));
        using var http = Make(s.Port, idle: TimeSpan.FromSeconds(1));
        var sw = Stopwatch.StartNew();
        Assert.Equal(UpdateDownloadStatus.Failed, (await http.DownloadAsync(Url(s), m, Part, CancellationToken.None)).Status);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8));
        Assert.False(File.Exists(Part));
    }

    [Fact]
    public async Task Status_404_Failed()
    {
        var (_, m) = Payload(1000);
        await using var s = new LoopbackHttpServer(_ => new(404));
        using var http = Make(s.Port);
        Assert.Equal(UpdateDownloadStatus.Failed, (await http.DownloadAsync(Url(s), m, Part, CancellationToken.None)).Status);
        Assert.False(File.Exists(Part));
    }

    [Fact]
    public async Task Weiterleitung_gleiche_Herkunft_wird_verfolgt()
    {
        var (data, m) = Payload(50_000);
        await using var s = new LoopbackHttpServer(r => r.RequestLine.StartsWith("GET /b ", StringComparison.Ordinal)
            ? new(200, Body: data)
            : LoopbackReply.Redirect(302, "/b", new KeyValuePair<string, string>("Set-Cookie", "k=v")));
        using var http = Make(s.Port);
        var res = await http.DownloadAsync(Url(s), m, Part, CancellationToken.None);
        Assert.Equal(UpdateDownloadStatus.Ok, res.Status);
        Assert.Equal(2, s.Requests.Count);
        Assert.Null(s.Requests[1].Header("Cookie"));
        OnlyHeaders(s.Requests[1], "Host", "User-Agent", "Accept");
    }

    [Fact]
    public async Task Weiterleitung_fremder_Port_Rejected()
    {
        var (_, m) = Payload(1000);
        await using var s = new LoopbackHttpServer(_ => LoopbackReply.Redirect(302, "http://127.0.0.1:1/x?token=geheim"));
        using var http = Make(s.Port);
        var r = await http.DownloadAsync(Url(s), m, Part, CancellationToken.None);
        Assert.Equal(UpdateDownloadStatus.Rejected, r.Status);
        Assert.DoesNotContain("geheim", r.Detail);
        Assert.Single(s.Requests);
        Assert.False(File.Exists(Part));
    }

    [Fact]
    public async Task Fuenf_Weiterleitungen_ok_sechs_Rejected()
    {
        var (data, m) = Payload(5000);
        await using var s = new LoopbackHttpServer(r =>
        {
            var n = int.Parse(r.RequestLine.Split(' ')[1].TrimStart('/'));
            return n < 5 ? LoopbackReply.Redirect(302, "/" + (n + 1)) : new(200, Body: data);
        });
        using var http = Make(s.Port);
        Assert.Equal(UpdateDownloadStatus.Ok, (await http.DownloadAsync(Url(s, "0"), m, Part, CancellationToken.None)).Status);
        Assert.Equal(6, s.Requests.Count);

        await using var s2 = new LoopbackHttpServer(r =>
        {
            var n = int.Parse(r.RequestLine.Split(' ')[1].TrimStart('/'));
            return n < 6 ? LoopbackReply.Redirect(302, "/" + (n + 1)) : new(200, Body: data);
        });
        using var http2 = Make(s2.Port);
        Assert.Equal(UpdateDownloadStatus.Rejected, (await http2.DownloadAsync(Url(s2, "0"), m, Part, CancellationToken.None)).Status);
        Assert.False(File.Exists(Part));
    }

    [Fact]
    public async Task Weiterleitung_ohne_Location_Rejected()
    {
        var (_, m) = Payload(1000);
        await using var s = new LoopbackHttpServer(_ => new(302));
        using var http = Make(s.Port);
        Assert.Equal(UpdateDownloadStatus.Rejected, (await http.DownloadAsync(Url(s), m, Part, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Start_adresse_nicht_erlaubt_Rejected_ohne_Anfrage()
    {
        var (_, m) = Payload(1000);
        await using var s = new LoopbackHttpServer(_ => new(200));
        using var http = Make(s.Port);
        var r = await http.DownloadAsync(new Uri("https://example.com/x.exe"), m, Part, CancellationToken.None);
        Assert.Equal(UpdateDownloadStatus.Rejected, r.Status);
        Assert.Empty(s.Requests);
    }

    [Fact]
    public async Task Abbruch_durch_Aufrufer_wirft_und_loescht_part()
    {
        var (data, m) = Payload(200_000);
        await using var s = new LoopbackHttpServer(_ => new(200, Body: data, HangAfterBodyBytes: 100_000));
        using var http = Make(s.Port);
        using var cts = new CancellationTokenSource(1000);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => http.DownloadAsync(Url(s), m, Part, cts.Token));
        Assert.False(File.Exists(Part));
    }
}
