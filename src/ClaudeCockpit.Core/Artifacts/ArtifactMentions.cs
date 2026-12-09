// ArtifactMentions.cs – Artefakt-Links in Claudes Antworten
// Zweck: Ein claude.ai-Artefakt-Link in einer Antwort Claudes, die eine Runde beendet, ist ein Bezug „von Claude genannt“
//        – live aus last_assistant_message von Stop/SubagentStop
//        und nachgelesen aus den Protokollen (ArtifactFileScan: Nachlesen und Verzeichnis).
//        - Find: die Links genau wie ArtifactPromptLinks.Find (https://claude.ai[/code]/artifact/‹Kennung›,
//          normalisiert, ohne Doppelte, in Reihenfolge, höchstens MaxLinks); je Link der Titel aus dem ersten Markdown-Link
//          [Text](Link) irgendwo im Text, dessen Ziel normalisiert gleich ist – auch wenn der Link vorher nackt vorkam. Linktext
//          höchstens MaxTitleChars Zeichen, ohne Klammern und Zeilenumbrüche; Ziel auch in <…> und mit Titelattribut. Titel
//          bereinigt: Steuerzeichen weg, Leerraum geglättet (TextUtil.CleanLine), an beiden Enden „*“, „_“, „`“ und Leerzeichen
//          ab; leer, ein Artefakt-Link oder ein Text, der mit „http“ beginnt → kein Titel. Links in Code-Blöcken zählen wie
//          jeder Text (wie „verlinkt“; bewusst kein Markdown-Parser). Regex mit Zeitgrenze 1 s; bei Zeitüberschreitung gilt das
//          bis dahin Gefundene, die übrigen Links bleiben ohne Titel.
//        - AnswerTexts: nur Zeilen type = assistant, deren message.stop_reason
//          nicht die Zeichenkette „tool_use“ ist; die Texte aller Blöcke type = text bzw. message.content, wenn es eine Zeichenkette ist. thinking
//          und tool_use (auch Werkzeugeingaben mit Link) nie.
//        - RefId: feste Kennung „mentioned:“ + 16 Hex-Zeichen von SHA-256 über Sitzung \0 Text \0 Link – derselbe Hash
//          wie ArtifactPromptLinks.RefId (ArtifactPromptLinks.HashId). Aus der Zeile abgeleitet, also bei jedem Neulesen gleich.
//        - Call: der Bezug mit dem Titel aus dem Linktext; der Titel ist „schwach“; Art, Typ und Version nie; Schlüssel wie Stufe A.
//        - ToolChangeWindow, CoveredByToolChange: Eine Nennung zählt nicht als Bezug
//          (ändert weder Änderung noch Zeit des Eintrags), wenn ein Bezug aus einem Werkzeugaufruf (erstellt, geändert, gelöscht)
//          desselben Artefakts höchstens 10 Minuten vor ihr liegt (Grenzen eingeschlossen); sonst ist sie wie bisher der jüngste
//          Bezug. Einzige Stelle der Frist; ArtifactTracker und ArtifactCatalogStore nehmen sie von hier.
//        Find und AnswerTexts werfen nie; nichts hier schreibt ins Protokoll des Cockpits (nie Link, Titel oder Text).
// Stand: 2026-12-03
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Ein von Claude genannter Artefakt-Link (normalisiert) und der Titel aus seinem Markdown-Link (null = keiner).</summary>
public sealed record ArtifactMention(string Link, string? Title);

public static class ArtifactMentions
{
    /// <summary>Präfix der Kennungen aus <see cref="RefId"/>.</summary>
    public const string RefIdPrefix = "mentioned:";

    /// <summary>Eine Nennung, die höchstens so lange nach einem Bezug aus einem Werkzeugaufruf (erstellt, geändert,
    /// gelöscht) desselben Artefakts kommt, überschreibt dessen Änderung und Zeit nicht (Kopf).</summary>
    public static readonly TimeSpan ToolChangeWindow = TimeSpan.FromMinutes(10);

    /// <summary>Deckt ein Bezug aus einem Werkzeugaufruf zur Zeit <paramref name="toolAt"/> eine Nennung zur Zeit
    /// <paramref name="mentionAt"/>? Wahr, wenn er nicht nach ihr und höchstens <see cref="ToolChangeWindow"/> vor ihr liegt.</summary>
    public static bool CoveredByToolChange(DateTimeOffset toolAt, DateTimeOffset mentionAt) =>
        toolAt <= mentionAt && mentionAt - toolAt <= ToolChangeWindow;

    /// <summary>Höchstlänge des Linktexts eines Markdown-Links (länger: kein Titel).</summary>
    public const int MaxTitleChars = 300;

    // [Text](Link), [Text](<Link>), [Text](Link "Titel") bzw. 'Titel'; Text ohne Klammern und Zeilenumbrüche.
    private static readonly Regex MarkdownLink = new(
        """\[(?<t>[^\[\]\r\n]{1,300})\]\(\s*<?(?<u>https://[^\s<>()]+)>?(?:\s+(?:"[^"\r\n]*"|'[^'\r\n]*'))?\s*\)""",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Alle Artefakt-Links im Text wie <see cref="ArtifactPromptLinks.Find"/> (normalisiert, ohne Doppelte, in
    /// Reihenfolge, höchstens <see cref="ArtifactPromptLinks.MaxLinks"/>), je mit dem Titel aus dem ersten Markdown-Link mit
    /// demselben Ziel (Regeln im Kopf). Wirft nie.</summary>
    public static IReadOnlyList<ArtifactMention> Find(string? text)
    {
        try
        {
            var links = ArtifactPromptLinks.Find(text);
            if (links.Count == 0) return [];
            var titles = Titles(text!, links);
            var list = new ArtifactMention[links.Count];
            for (var i = 0; i < links.Count; i++)
                list[i] = new ArtifactMention(links[i], titles is not null && titles.TryGetValue(links[i], out var t) ? t : null);
            return list;
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Feste Kennung eines Bezugs „genannt“: <c>mentioned:</c> und die ersten 16 Hex-Zeichen (klein) von SHA-256 über
    /// die UTF-8-Bytes von Sitzung (null = leer), <c>\0</c>, Text, <c>\0</c>, Link. Wirft nur bei null für Text oder Link.</summary>
    public static string RefId(string? sessionId, string text, string link) =>
        ArtifactPromptLinks.HashId(RefIdPrefix, sessionId, text, link);

    /// <summary>Der Bezug „genannt“: <see cref="ArtifactChange.Mentioned"/>, Kennung <paramref name="refId"/>, Titel
    /// <paramref name="title"/> (schwach), Schlüssel wie Stufe A (UUID aus <c>/code/artifact/‹uuid›</c>, sonst der Link),
    /// ohne Art, Typ und Version.</summary>
    public static ArtifactCall Call(string link, string? title, string refId)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(refId);
        var url = ArtifactLinks.TryNormalize(link, out var normalized) ? normalized : link;
        var (key, alias) = ArtifactCalls.Keys(url, null);
        return new ArtifactCall(refId, key, url, title, null, null, null, ArtifactChange.Mentioned, alias);
    }

    internal static IReadOnlyList<string> AnswerTexts(JsonElement root)
    {
        try
        {
            if (root.ValueKind != JsonValueKind.Object || !IsString(root, "type", "assistant")) return [];
            if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return [];
            if (IsString(message, "stop_reason", "tool_use")) return [];   // Zwischentext vor Werkzeugaufrufen
            if (!message.TryGetProperty("content", out var content)) return [];
            if (content.ValueKind == JsonValueKind.String)
                return content.GetString() is { Length: > 0 } s ? [s] : [];
            if (content.ValueKind != JsonValueKind.Array) return [];
            List<string>? texts = null;
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object || !IsString(block, "type", "text")) continue;
                if (block.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } text)
                    (texts ??= []).Add(text);
            }
            return texts is null ? [] : texts;
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Titel je gesuchtem Link aus dem jeweils ersten Markdown-Link mit diesem Ziel; null, wenn der Text keinen hat.</summary>
    private static Dictionary<string, string?>? Titles(string text, IReadOnlyList<string> links)
    {
        if (!text.Contains("](", StringComparison.Ordinal)) return null;
        var wanted = new HashSet<string>(links, StringComparer.Ordinal);
        var titles = new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            for (var m = MarkdownLink.Match(text); m.Success && titles.Count < wanted.Count; m = m.NextMatch())
            {
                if (!ArtifactLinks.TryNormalize(m.Groups["u"].Value, out var link) || !wanted.Contains(link) || titles.ContainsKey(link))
                    continue;
                titles[link] = CleanTitle(m.Groups["t"].Value);
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // bis hierher Gefundenes zählt, die übrigen Links bleiben ohne Titel
        }
        return titles;
    }

    /// <summary>Bereinigter Linktext (Regeln im Kopf); null, wenn nichts Brauchbares übrig bleibt.</summary>
    private static string? CleanTitle(string raw)
    {
        var title = TextUtil.CleanLine(raw, int.MaxValue).Trim('*', '_', '`', ' ');
        if (title.Length == 0 || ArtifactPromptLinks.HasLinkCandidate(title) || title.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return null;
        return title;
    }

    private static bool IsString(JsonElement e, string name, string value) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.ValueEquals(value);
}
