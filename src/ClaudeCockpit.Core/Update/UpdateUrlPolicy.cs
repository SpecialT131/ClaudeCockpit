// UpdateUrlPolicy.cs – Welche Adressen die Update-Funktion anfassen darf
// Zweck: GitHub: Abruf nur https://api.github.com/repos/SpecialT131/ClaudeCockpit/releases/latest; Download und jede
//        Weiterleitung nur https zu github.com oder *.githubusercontent.com (mindestens ein Zeichen vor dem Punkt),
//        Standardport, ohne Benutzerinfo, höchstens MaxRedirects Weiterleitungen; die Seite einer Fassung nur unter
//        https://github.com/SpecialT131/ClaudeCockpit/releases/. Prüf-Feed (nur für Tests und Rauchtests): genau
//        http://127.0.0.1:‹port›/ mit ausdrücklichem Port 1–65535; Abruf ‹feed›releases/latest, Download nur gleiche
//        Herkunft, Seite der Fassung nie. Hosts ordinal ohne Groß-/Kleinschreibung. Redact kürzt eine Adresse für das
//        Protokoll auf Schema, Host, Port und Pfad. Rein: kein Netz, keine Datei, keine Uhr.
// Stand: 2026-12-15
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Update;

public sealed partial class UpdateUrlPolicy
{
    public const int MaxRedirects = 5;

    private const string ApiHost = "api.github.com";
    private const string GitHubHost = "github.com";
    private const string AssetHostSuffix = ".githubusercontent.com";
    private const string ReleasePagePrefix = "/SpecialT131/ClaudeCockpit/releases/";
    private const string FeedHost = "127.0.0.1";

    [GeneratedRegex(@"^http://127\.0\.0\.1:([1-9][0-9]{0,4})/\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FeedPattern();

    private readonly int _feedPort;   // 0 = GitHub

    private UpdateUrlPolicy(Uri latest, int feedPort)
    {
        LatestReleaseUri = latest;
        _feedPort = feedPort;
    }

    public static UpdateUrlPolicy GitHub { get; } =
        new(new Uri("https://api.github.com/repos/SpecialT131/ClaudeCockpit/releases/latest"), 0);

    public static bool TryCreateTestFeed(string? feed, [NotNullWhen(true)] out UpdateUrlPolicy? policy)
    {
        policy = null;
        if (feed is null) return false;
        var m = FeedPattern().Match(feed);
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out var port) || port is < 1 or > 65535) return false;
        policy = new UpdateUrlPolicy(new Uri(feed + "releases/latest"), port);
        return true;
    }

    public bool IsTestFeed => _feedPort != 0;

    public Uri LatestReleaseUri { get; }

    public bool AllowsApi(Uri uri)
    {
        if (!uri.IsAbsoluteUri) return false;
        return uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0
            && uri.Scheme == LatestReleaseUri.Scheme
            && string.Equals(uri.Host, LatestReleaseUri.Host, StringComparison.OrdinalIgnoreCase)
            && uri.Port == LatestReleaseUri.Port
            && string.Equals(uri.AbsolutePath, LatestReleaseUri.AbsolutePath, StringComparison.Ordinal);
    }

    public bool AllowsDownload(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.UserInfo.Length != 0) return false;
        if (IsTestFeed) return SameFeedOrigin(uri);
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort) return false;
        var host = uri.Host;
        return string.Equals(host, GitHubHost, StringComparison.OrdinalIgnoreCase)
            || (host.Length > AssetHostSuffix.Length
                && host.EndsWith(AssetHostSuffix, StringComparison.OrdinalIgnoreCase));
    }

    public bool AllowsReleasePage(Uri uri)
    {
        if (IsTestFeed || !uri.IsAbsoluteUri) return false;
        return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
            && string.Equals(uri.Host, GitHubHost, StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith(ReleasePagePrefix, StringComparison.Ordinal);
    }

    /// <summary>Schema://Host[:Port]/Pfad ohne Abfrage, Fragment und Benutzerinfo; "" bei einer relativen Adresse.</summary>
    public static string Redact(Uri uri)
    {
        if (!uri.IsAbsoluteUri) return "";
        var port = uri.IsDefaultPort ? "" : ":" + uri.Port;
        return uri.Scheme + "://" + uri.Host + port + uri.AbsolutePath;
    }

    private bool SameFeedOrigin(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttp && uri.Host == FeedHost && uri.Port == _feedPort;
}
