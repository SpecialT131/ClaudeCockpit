// UpdateHttp.cs – Abruf des neuesten Releases und Download des Setups (die einzige Datei des Produkts mit HttpClient)
// Zweck: Nur GET, nur Adressen, die UpdateUrlPolicy erlaubt. Weiterleitungen folgt der Download von Hand (höchstens
//        MaxRedirects, jede Adresse neu geprüft), der Abruf folgt nie. Gesendet werden nur User-Agent, Accept und beim
//        Abruf X-GitHub-Api-Version; keine Cookies, keine Anmeldedaten, keine Dekomprimierung (kein Accept-Encoding),
//        kein traceparent. Zeitgrenzen nur über eigene verknüpfte Tokens: 30 s bis zu den Kopfzeilen bzw. für die ganze
//        API-Antwort, 60 s Leerlauf je Lesen beim Download. Ein Abbruch durch den Aufrufer wirft
//        OperationCanceledException, die eigene Zeitgrenze ergibt NoResponse bzw. Failed. Die Datei .part wird bei jedem
//        Ergebnis außer Ok und bei Abbruch gelöscht. Adressen im Detail nur über UpdateUrlPolicy.Redact.
// Stand: 2026-12-17
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace ClaudeCockpit.Core.Update;

public enum UpdateFetchStatus { Ok, HttpError, TooLarge, NoResponse }

public sealed record UpdateFetchResult(UpdateFetchStatus Status, int? HttpStatus = null, string? Json = null);

public enum UpdateDownloadStatus { Ok, Corrupt, Failed, Rejected }

/// <summary>Detail fürs Protokoll, ohne Abfrageteil.</summary>
public sealed record UpdateDownloadResult(UpdateDownloadStatus Status, string Detail);

public interface IUpdateTransport
{
    Task<UpdateFetchResult> FetchLatestAsync(CancellationToken cancellationToken);

    Task<UpdateDownloadResult> DownloadAsync(Uri uri, UpdateManifest manifest, string partPath, CancellationToken cancellationToken);
}

public sealed class UpdateHttp : IUpdateTransport, IDisposable
{
    public const int MaxJsonBytes = 1_048_576;
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);

    private const int BufferSize = 81920;

    private readonly UpdateUrlPolicy _policy;
    private readonly string _userAgent;
    private readonly TimeSpan _requestTimeout;
    private readonly TimeSpan _idleTimeout;
    private readonly HttpClient _client;

    public UpdateHttp(UpdateUrlPolicy policy, UpdateVersion installed)
        : this(policy, installed, RequestTimeout, IdleTimeout) { }

    internal UpdateHttp(UpdateUrlPolicy policy, UpdateVersion installed, TimeSpan requestTimeout, TimeSpan idleTimeout)
    {
        _policy = policy;
        _userAgent = "ClaudeCockpit/" + installed;
        _requestTimeout = requestTimeout;
        _idleTimeout = idleTimeout;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PreAuthenticate = false,
            AutomaticDecompression = DecompressionMethods.None,
            ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
            UseProxy = !policy.IsTestFeed,   // Prüf-Feed auf 127.0.0.1 nie über einen Proxy; sonst Systemproxy
        };
        _client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _client.Dispose();

    private HttpRequestMessage NewRequest(Uri uri, bool api)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
        if (api)
        {
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("Accept", "application/octet-stream");
        }
        return request;
    }

    // ---- Abruf ----

    public async Task<UpdateFetchResult> FetchLatestAsync(CancellationToken cancellationToken)
    {
        var uri = _policy.LatestReleaseUri;
        if (!_policy.AllowsApi(uri))
            throw new InvalidOperationException("Abruf-Adresse nicht erlaubt.");   // de: Programmierfehler
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_requestTimeout);   // gilt für Kopfzeilen und Körper zusammen
        try
        {
            using var request = NewRequest(uri, api: true);
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                return new UpdateFetchResult(UpdateFetchStatus.HttpError, (int)response.StatusCode);
            if (response.Content.Headers.ContentLength is > MaxJsonBytes)
                return new UpdateFetchResult(UpdateFetchStatus.TooLarge);
            await using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[BufferSize];
            while (true)
            {
                var n = await body.ReadAsync(chunk, limit.Token).ConfigureAwait(false);
                if (n == 0) break;
                if (buffer.Length + n > MaxJsonBytes) return new UpdateFetchResult(UpdateFetchStatus.TooLarge);
                buffer.Write(chunk, 0, n);
            }
            return new UpdateFetchResult(UpdateFetchStatus.Ok, 200, new UTF8Encoding(false).GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new UpdateFetchResult(UpdateFetchStatus.NoResponse); }
        catch (HttpRequestException) { return new UpdateFetchResult(UpdateFetchStatus.NoResponse); }
        catch (IOException) { return new UpdateFetchResult(UpdateFetchStatus.NoResponse); }
    }

    // ---- Laden ----

    public async Task<UpdateDownloadResult> DownloadAsync(Uri uri, UpdateManifest manifest, string partPath, CancellationToken cancellationToken)
    {
        var keep = false;
        try
        {
            var result = await DownloadCoreAsync(uri, manifest, partPath, cancellationToken).ConfigureAwait(false);
            keep = result.Status == UpdateDownloadStatus.Ok;
            return result;
        }
        finally
        {
            if (!keep) TryDelete(partPath);   // auch bei Abbruch durch den Aufrufer
        }
    }

    private async Task<UpdateDownloadResult> DownloadCoreAsync(Uri uri, UpdateManifest manifest, string partPath, CancellationToken ct)
    {
        var current = uri;
        for (var redirects = 0; ; redirects++)
        {
            var shown = UpdateUrlPolicy.Redact(current);
            if (!_policy.AllowsDownload(current))
                return new UpdateDownloadResult(UpdateDownloadStatus.Rejected, "Adresse nicht erlaubt: " + shown);   // de: Protokoll
            try
            {
                using var headerLimit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                headerLimit.CancelAfter(_requestTimeout);
                using var request = NewRequest(current, api: false);
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headerLimit.Token).ConfigureAwait(false);
                headerLimit.CancelAfter(Timeout.InfiniteTimeSpan);   // ab hier gilt nur der Leerlauf je Lesen

                var code = (int)response.StatusCode;
                if (code is 301 or 302 or 303 or 307 or 308)
                {
                    if (redirects >= UpdateUrlPolicy.MaxRedirects)
                        return new UpdateDownloadResult(UpdateDownloadStatus.Rejected, "Zu viele Weiterleitungen: " + shown);   // de: Protokoll
                    var location = response.Headers.Location;
                    if (location is null)
                        return new UpdateDownloadResult(UpdateDownloadStatus.Rejected, "Weiterleitung ohne Ziel: " + shown);   // de: Protokoll
                    current = location.IsAbsoluteUri ? location : new Uri(current, location);
                    continue;
                }
                if (code is < 200 or > 299)
                    return new UpdateDownloadResult(UpdateDownloadStatus.Failed, $"HTTP {code}: " + shown);   // de: Protokoll
                if (response.Content.Headers.ContentLength is { } announced && announced > manifest.Size)
                    return new UpdateDownloadResult(UpdateDownloadStatus.Corrupt, "Mehr Bytes angekündigt als erwartet: " + shown);   // de: Protokoll
                return await ReceiveAsync(response, manifest, partPath, shown, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { return new UpdateDownloadResult(UpdateDownloadStatus.Failed, "Zeitgrenze überschritten: " + shown); }   // de: Protokoll
            catch (HttpRequestException) { return new UpdateDownloadResult(UpdateDownloadStatus.Failed, "Netzfehler: " + shown); }   // de: Protokoll
            catch (IOException) { return new UpdateDownloadResult(UpdateDownloadStatus.Failed, "Lese- oder Schreibfehler: " + shown); }   // de: Protokoll
            catch (UnauthorizedAccessException) { return new UpdateDownloadResult(UpdateDownloadStatus.Failed, "Datei nicht beschreibbar: " + shown); }   // de: Protokoll
        }
    }

    private async Task<UpdateDownloadResult> ReceiveAsync(HttpResponseMessage response, UpdateManifest manifest, string partPath, string shown, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(partPath);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        await using (var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var file = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
        {
            var chunk = new byte[BufferSize];
            while (true)
            {
                int n;
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    idle.CancelAfter(_idleTimeout);
                    n = await body.ReadAsync(chunk, idle.Token).ConfigureAwait(false);
                }
                if (n == 0) break;
                total += n;
                if (total > manifest.Size)
                    return new UpdateDownloadResult(UpdateDownloadStatus.Corrupt, "Mehr Bytes als erwartet: " + shown);   // de: Protokoll
                hash.AppendData(chunk, 0, n);
                await file.WriteAsync(chunk.AsMemory(0, n), ct).ConfigureAwait(false);
            }
        }
        if (total != manifest.Size)
            return new UpdateDownloadResult(UpdateDownloadStatus.Corrupt, $"Größe {total} statt {manifest.Size}: " + shown);   // de: Protokoll
        var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (!string.Equals(actual, manifest.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            return new UpdateDownloadResult(UpdateDownloadStatus.Corrupt, "Prüfsumme stimmt nicht: " + shown);   // de: Protokoll
        return new UpdateDownloadResult(UpdateDownloadStatus.Ok, shown);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
