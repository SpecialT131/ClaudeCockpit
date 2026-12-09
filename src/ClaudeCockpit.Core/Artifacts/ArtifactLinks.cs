// ArtifactLinks.cs – Artefakt-Link in genau der Form, die die Anzeige claude.ai öffnen darf
// Stand: 2026-11-25
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Artifacts;

public static class ArtifactLinks
{
    /// <summary>Präfix der Schlüssel aus <see cref="ExternalKey"/>.</summary>
    public const string ExternalKeyPrefix = "link:";

    // Rohtext, nicht der von Uri umgebaute: Punkt-Segmente, „%“, Benutzerteil und Port fallen so von selbst durch.
    private static readonly Regex Form = new(
        @"^https://(?i:claude\.ai)/(?<code>code/)?artifact/(?<id>[A-Za-z0-9-]+)/?(?:[?#].*)?\z",
        RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1));

    /// <summary>Normalisiert einen Artefakt-Link (ohne Abfrage, Fragment und abschließenden Schrägstrich); sonst false.</summary>
    public static bool TryNormalize(string? uri, [NotNullWhen(true)] out string? link)
    {
        link = null;
        try
        {
            if (string.IsNullOrEmpty(uri) || HasForbiddenChar(uri)) return false;
            var m = Form.Match(uri);
            if (!m.Success) return false;
            var candidate = "https://claude.ai/" + (m.Groups["code"].Success ? "code/" : "") + "artifact/" + m.Groups["id"].Value;
            // Gegenprobe mit Uri: Host, Port und Benutzerteil müssen stimmen.
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || !IsClaudeOrigin(u)) return false;
            link = candidate;
            return true;
        }
        catch
        {
            link = null;
            return false;
        }
    }

    /// <summary>
    /// Schlüssel für einen Artefakt-Link ohne Eintrag im Tracker: <c>link:</c> und die ersten 16 Hex-Zeichen
    /// (klein) von SHA-256 über die UTF-8-Bytes des normalisierten Links (<see cref="TryNormalize"/>). Schreibweisen
    /// desselben Artefakts ergeben denselben Schlüssel; ein Text, der sich nicht normalisieren lässt, wird so genommen, wie er
    /// ist (der Host ruft das nur mit normalisierten Links). Wirft nur bei null.
    /// </summary>
    public static string ExternalKey(string link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var basis = TryNormalize(link, out var normalized) ? normalized : link;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(basis));
        return ExternalKeyPrefix + Convert.ToHexStringLower(hash, 0, 8);
    }

    /// <summary>Die letzten 6 Zeichen der Kennung eines normalisierten Artefakt-Links (<c>/artifact/‹id›</c>, <c>/code/artifact/‹uuid›</c>);
    /// ist die Kennung kürzer, die ganze Kennung. Ohne erkennbare Kennung der Text nach dem letzten Schrägstrich.</summary>
    public static string ShortId(string normalizedLink)
    {
        ArgumentNullException.ThrowIfNull(normalizedLink);
        var s = normalizedLink;
        var cut = s.IndexOfAny(['?', '#']);
        if (cut >= 0) s = s[..cut];
        s = s.TrimEnd('/');
        s = s[(s.LastIndexOf('/') + 1)..];
        return s.Length <= 6 ? s : s[^6..];
    }

    /// <summary>https, Host claude.ai, Standardport, kein Benutzerteil.</summary>
    internal static bool IsClaudeOrigin(Uri u)
        => u.Scheme == Uri.UriSchemeHttps && u.Host == "claude.ai" && u.IsDefaultPort && u.UserInfo.Length == 0;

    internal static bool HasForbiddenChar(string s)
    {
        foreach (var c in s)
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\') return true;
        return false;
    }
}
