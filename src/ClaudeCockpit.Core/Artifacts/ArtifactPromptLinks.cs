// ArtifactPromptLinks.cs
// Stand: 2026-12-03
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Artifacts;

public static class ArtifactPromptLinks
{
    /// <summary>Höchstens so viele Links je Text bzw. je Zeile.</summary>
    public const int MaxLinks = 50;

    /// <summary>Präfix der Kennungen aus <see cref="RefId"/>.</summary>
    public const string RefIdPrefix = "linked:";

    private const string Host = "claude.ai/";

    // Kern des Links; was danach steht (Abfrage, Anker, Satzzeichen), fällt beim Normalisieren weg.
    private static readonly Regex Candidate = new(
        @"https://(?i:claude\.ai)/(?:code/)?artifact/[A-Za-z0-9-]+(?![_%\p{L}\p{N}])",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Alle Artefakt-Links im Text, normalisiert, ohne Doppelte, in Reihenfolge, höchstens <see cref="MaxLinks"/>.</summary>
    public static IReadOnlyList<string> Find(string? text)
    {
        if (!HasLinkCandidate(text)) return [];
        var list = new List<string>();
        try
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var m = Candidate.Match(text!); m.Success && list.Count < MaxLinks; m = m.NextMatch())
                if (ArtifactLinks.TryNormalize(m.Value, out var link) && seen.Add(link)) list.Add(link);
        }
        catch (RegexMatchTimeoutException)
        {
            // bis hierher Gefundenes zählt
        }
        return list;
    }

    public static IReadOnlyList<(string Text, string Link)> FromLine(RawLine line, bool isAgentTranscript)
    {
        if (line is null || !HasLinkCandidate(line.Json)) return [];
        try
        {
            return Pairs(PromptTexts(line, isAgentTranscript));
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Feste Kennung eines Bezugs „verlinkt“: <c>linked:</c> und die ersten 16 Hex-Zeichen (klein) von SHA-256 über die
    /// UTF-8-Bytes von Sitzung (null = leer), <c>\0</c>, Text, <c>\0</c>, Link. Wirft nur bei null für Text oder Link.</summary>
    public static string RefId(string? sessionId, string text, string link) => HashId(RefIdPrefix, sessionId, text, link);

    /// <summary>Gemeinsamer Hash der Kennungen „verlinkt“ und „genannt“ (<see cref="ArtifactMentions.RefId"/>):
    /// <paramref name="prefix"/> und die ersten 16 Hex-Zeichen (klein) von SHA-256 über die UTF-8-Bytes von Sitzung (null = leer),
    /// <c>\0</c>, Text, <c>\0</c>, Link. Wirft nur bei null für Text oder Link.</summary>
    internal static string HashId(string prefix, string? sessionId, string text, string link)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(link);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes((sessionId ?? string.Empty) + "\0" + text + "\0" + link));
        return prefix + Convert.ToHexStringLower(hash, 0, 8);
    }

    /// <summary>Der Bezug „verlinkt“: <see cref="ArtifactChange.Linked"/>, Kennung <paramref name="refId"/>, Schlüssel wie Stufe A
    /// (UUID aus <c>/code/artifact/‹uuid›</c>, sonst der Link), ohne Titel, Art, Typ und Version.</summary>
    public static ArtifactCall Call(string link, string refId)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(refId);
        var url = ArtifactLinks.TryNormalize(link, out var normalized) ? normalized : link;
        var (key, alias) = ArtifactCalls.Keys(url, null);
        return new ArtifactCall(refId, key, url, null, null, null, null, ArtifactChange.Linked, alias);
    }

    /// <summary>Vorfilter: kommt „claude.ai/artifact/“ oder „claude.ai/code/artifact/“ vor (Host ohne Rücksicht auf die
    /// Schreibweise)? Billig, ohne JSON.</summary>
    internal static bool HasLinkCandidate(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var at = 0;
        while ((at = text.IndexOf(Host, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            at += Host.Length;
            var rest = text.AsSpan(at);
            if (rest.StartsWith("artifact/", StringComparison.Ordinal) || rest.StartsWith("code/artifact/", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    internal static IReadOnlyList<string> PromptTexts(RawLine line, bool isAgentTranscript)
    {
        if (isAgentTranscript && !IsHumanLine(line.Json)) return [];
        var texts = new List<string>();
        foreach (var e in ArchiveEvents.FromLine(line, isAgentTranscript: false))
            if (e.Kind == ArchiveEventKind.Prompt) texts.Add(e.Text);
        return texts;
    }

    /// <summary>Paare (Text, Link) aus den Texten einer Zeile: jeder Link einmal, höchstens <see cref="MaxLinks"/>.</summary>
    internal static IReadOnlyList<(string Text, string Link)> Pairs(IReadOnlyList<string> texts)
    {
        if (texts.Count == 0) return [];
        List<(string, string)>? pairs = null;
        HashSet<string>? seen = null;
        foreach (var text in texts)
        {
            foreach (var link in Find(text))
            {
                if (!(seen ??= new HashSet<string>(StringComparer.Ordinal)).Add(link)) continue;
                (pairs ??= []).Add((text, link));
                if (pairs.Count >= MaxLinks) return pairs;
            }
        }
        return pairs is null ? [] : pairs;
    }

    /// <summary>origin.kind = human an der Zeile oder (bei einem Anhang) am Anhang – dieselbe Prüfung wie ArchiveEvents
    /// (<see cref="ArchiveEvents.IsHuman"/>, eine Stelle).</summary>
    private static bool IsHumanLine(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (ArchiveEvents.IsHuman(root)) return true;
            return root.TryGetProperty("attachment", out var a) && ArchiveEvents.IsHuman(a);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
