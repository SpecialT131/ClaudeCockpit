// TranscriptEvidence.cs – Belege für aufgenommene Nachrichten aus einer Protokollzeile des Empfängers
// Zweck: Kein Hook zeigt, dass ein Agent eine Nachricht aufgenommen hat; belegbar ist es nur in seinem Protokoll. Der
//        Zerleger erkennt drei Formen:
//        - „queued-command“: Anhang queued_command mit prompt im Protokoll eines laufenden Subagenten (Abschnitt 4, S);
//        - „teammate-message“: je <teammate-message teammate_id=… [color=…] [summary=…]>…</teammate-message> im
//          Nutzertext eines Teammates (Abschnitte 3, 4, 10), auch mehrere in einer Zeile; der erste eines Teammates ist
//          sein Auftrag. Protokollnachrichten (erste Zeile des Inhalts ein JSON-Objekt mit
//          Text-type: task_assignment, shutdown_request, idle_notification …) zählen nicht;
//        - „human“: Nutzereintrag mit origin.kind „human“ – Nachricht des Nutzers über Claudes Agenten-Panel.
//        Nur für Protokolle von Agenten gedacht: Im Hauptprotokoll tragen auch die eigenen Eingaben des Nutzers
//        origin.kind „human“, und Teammate-Nachrichten stehen dort hinter „Another Claude session sent a message:“.
//        Der Aufrufer entscheidet, welche Zeilen er gibt.
// Stand: 2026-10-28
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Messages;

/// <summary>Ein Beleg dafür, dass der Agent, dessen Protokoll die Zeile trägt, eine Nachricht aufgenommen hat.</summary>
/// <param name="Kind">„queued-command“, „teammate-message“ oder „human“.</param>
/// <param name="Text">Der ganze Text der Nachricht: <c>prompt</c> (queued-command), Inhalt des Tags ohne Hülle mit
/// <c>Trim</c> (teammate-message) bzw. der Nutzertext (human); nie leer.</param>
/// <param name="FromTeammate">Nur teammate-message: <c>teammate_id</c> des Absenders (Name, etwa „team-lead“,
/// „beta“).</param>
/// <param name="Summary">Nur teammate-message: <c>summary</c> des Tags oder null.</param>
/// <param name="At"><c>timestamp</c> der Zeile; fehlt oder ungültig → null.</param>
public sealed partial record TranscriptEvidence(string Kind, string Text, string? FromTeammate, string? Summary, DateTimeOffset? At)
{
    /// <summary>Art eines <c>queued_command</c> (laufender Subagent).</summary>
    public const string KindQueuedCommand = "queued-command";
    /// <summary>Art eines <c>&lt;teammate-message&gt;</c>.</summary>
    public const string KindTeammateMessage = "teammate-message";
    /// <summary>Art einer Nachricht des Nutzers über das Agenten-Panel.</summary>
    public const string KindHuman = "human";

    /// <summary>Längster Starttag, der noch gelesen wird (mit „&lt;“ und „&gt;“).</summary>
    public const int MaxStartTagChars = 4096;

    private const string OpenTag = "<teammate-message";
    private const string CloseTag = "</teammate-message>";

    /// <summary>
    /// Alle Belege einer Rohzeile des Protokolls (JSON, eine Zeile), in der Reihenfolge im Text; leer, wenn keiner.
    /// Wirft nie.
    /// </summary>
    public static IReadOnlyList<TranscriptEvidence> ParseAll(string rawJsonLine)
    {
        if (string.IsNullOrWhiteSpace(rawJsonLine)) return [];
        if (!rawJsonLine.Contains("queued_command", StringComparison.Ordinal) &&
            !rawJsonLine.Contains("teammate-message", StringComparison.Ordinal) &&
            !rawJsonLine.Contains("\"human\"", StringComparison.Ordinal))
            return [];
        try
        {
            using var doc = JsonDocument.Parse(rawJsonLine);
            var line = doc.RootElement;
            if (line.ValueKind != JsonValueKind.Object) return [];
            return Exact(line, "type") switch
            {
                "attachment" => FromAttachment(line),
                "user" => FromUser(line),
                _ => [],
            };
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return []; // ArgumentException: rohes einsames Ersatzzeichen; InvalidOperationException: letzte Sicherung
        }
    }

    private static IReadOnlyList<TranscriptEvidence> FromAttachment(JsonElement line)
    {
        if (!line.TryGet("attachment", out var attachment) || attachment.ValueKind != JsonValueKind.Object) return [];
        if (Exact(attachment, "type") != "queued_command") return [];
        if (!attachment.TryGet("prompt", out var p) || p.GetStringOrReplacement() is not { } prompt ||
            string.IsNullOrWhiteSpace(prompt))
            return [];
        var kind = IsHuman(attachment) || IsHuman(line) ? KindHuman : KindQueuedCommand;
        return [new TranscriptEvidence(kind, prompt, null, null, Timestamp(line))];
    }

    private static IReadOnlyList<TranscriptEvidence> FromUser(JsonElement line)
    {
        if (!line.TryGet("message", out var message) || message.ValueKind != JsonValueKind.Object) return [];
        var text = message.TryGet("content", out var content) ? ContentText(content) : "";
        if (IsHuman(line))
            return string.IsNullOrWhiteSpace(text) ? [] : [new TranscriptEvidence(KindHuman, text, null, null, Timestamp(line))];
        return TeammateMessages(text, line);
    }

    /// <summary>Text eines <c>content</c>: der Text selbst bzw. die Blöcke mit <c>type</c> „text“, verbunden mit
    /// „\n“ (<c>tool_result</c> und andere zählen nicht).</summary>
    private static string ContentText(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String) return content.GetStringOrReplacement() ?? "";
        if (content.ValueKind != JsonValueKind.Array) return "";
        var parts = new List<string>();
        foreach (var block in content.EnumerateArray())
        {
            if (Exact(block, "type") == "text" && block.TryGet("text", out var t) && t.GetStringOrReplacement() is { } s)
                parts.Add(s);
        }
        return string.Join("\n", parts);
    }

    private static IReadOnlyList<TranscriptEvidence> TeammateMessages(string text, JsonElement line)
    {
        List<TranscriptEvidence>? found = null;
        DateTimeOffset? at = null;
        var atRead = false;
        var pos = 0;
        while (pos < text.Length)
        {
            var start = text.IndexOf(OpenTag, pos, StringComparison.Ordinal);
            if (start < 0) break;
            var afterName = start + OpenTag.Length;
            pos = afterName;
            if (!EndsTagName(text, afterName)) continue;
            var end = StartTagEnd(text, afterName, start);
            if (end < 0) continue;                                   // kein „>“ in 4096 Zeichen: übergangen
            var close = MatchingClose(text, end + 1);
            if (close < 0) break;                                    // ohne passendes Ende-Tag: nichts mehr
            pos = close + CloseTag.Length;

            var (from, summary) = Attributes(text.AsSpan(afterName, end - afterName));
            if (string.IsNullOrWhiteSpace(from)) continue;
            var body = text[(end + 1)..close].Trim();
            if (body.Length == 0 || IsProtocolMessage(body)) continue;
            if (!atRead) { at = Timestamp(line); atRead = true; }
            (found ??= []).Add(new TranscriptEvidence(KindTeammateMessage, body, from, summary, at));
        }
        return found is null ? [] : found;
    }

    /// <summary>true, wenn an <paramref name="afterName"/> Leerraum oder „&gt;“ steht (der Tagname ist zu Ende, etwa
    /// nicht „&lt;teammate-messages“).</summary>
    private static bool EndsTagName(string text, int afterName) =>
        afterName < text.Length && (text[afterName] == '>' || char.IsWhiteSpace(text[afterName]));

    /// <summary>Stelle des Ende-Tags, das den Tag schließt, dessen Inhalt bei <paramref name="from"/> beginnt; −1, wenn
    /// es fehlt. Gesucht mit Tiefe: Jeder weitere Starttag im Inhalt (zitiert oder verschachtelt,
    /// <see cref="EndsTagName"/>) erhöht sie, jedes Ende-Tag senkt sie; es schließt das Ende-Tag auf Tiefe 0. Gibt es
    /// keins auf Tiefe 0 (der Text zitiert nur einen Starttag), gilt das erste Ende-Tag.</summary>
    private static int MatchingClose(string text, int from)
    {
        var depth = 0;
        var pos = from;
        var firstClose = -1;
        while (true)
        {
            var close = text.IndexOf(CloseTag, pos, StringComparison.Ordinal);
            if (close < 0) return firstClose;
            if (firstClose < 0) firstClose = close;
            depth += OpenTagsBetween(text, pos, close);
            if (depth == 0) return close;
            depth--;
            pos = close + CloseTag.Length;
        }
    }

    /// <summary>Zahl der Starttags (Name mit Leerraum oder „&gt;“ dahinter) zwischen <paramref name="from"/> und
    /// <paramref name="to"/>.</summary>
    private static int OpenTagsBetween(string text, int from, int to)
    {
        var count = 0;
        var pos = from;
        while (pos < to)
        {
            var open = text.IndexOf(OpenTag, pos, to - pos, StringComparison.Ordinal);
            if (open < 0) break;
            pos = open + OpenTag.Length;
            if (EndsTagName(text, pos)) count++;
        }
        return count;
    }

    /// <summary>Stelle des „&gt;“, das den Starttag schließt (außerhalb von Anführungszeichen, damit ein „&gt;“ in einem
    /// Wert ihn nicht beendet); −1, wenn der Tag länger als <see cref="MaxStartTagChars"/> würde.</summary>
    private static int StartTagEnd(string text, int from, int tagStart)
    {
        var limit = Math.Min(text.Length, tagStart + MaxStartTagChars);
        var quoted = false;
        for (var i = from; i < limit; i++)
        {
            var c = text[i];
            if (c == '"') quoted = !quoted;
            else if (c == '>' && !quoted) return i;
        }
        return -1;
    }

    /// <summary><c>teammate_id</c> und <c>summary</c> aus dem Starttag (bei doppelten Namen gilt der erste), Werte
    /// entschlüsselt; ein leerer <c>summary</c> → null.</summary>
    private static (string? From, string? Summary) Attributes(ReadOnlySpan<char> startTag)
    {
        string? from = null, summary = null;
        bool haveFrom = false, haveSummary = false;
        foreach (var m in Attribute().EnumerateMatches(startTag))
        {
            var pair = startTag.Slice(m.Index, m.Length);
            var eq = pair.IndexOf('=');
            var name = pair[..eq];
            var value = pair[(eq + 2)..^1];
            if (!haveFrom && name.SequenceEqual("teammate_id"))
            {
                from = Decode(value);
                haveFrom = true;
            }
            else if (!haveSummary && name.SequenceEqual("summary"))
            {
                summary = Decode(value);
                haveSummary = true;
            }
        }
        return (from, string.IsNullOrWhiteSpace(summary) ? null : summary);
    }

    /// <summary>Entschlüsselt die maskierten Zeichen eines Attributwerts (Annahme, siehe Kopf); „&amp;amp;“ zuletzt,
    /// damit „&amp;amp;lt;“ zu „&amp;lt;“ wird und nicht zu „&lt;“.</summary>
    private static string Decode(ReadOnlySpan<char> value)
    {
        if (!value.Contains('&')) return value.ToString();
        return new StringBuilder(value.ToString())
            .Replace("&quot;", "\"")
            .Replace("&#39;", "'")
            .Replace("&apos;", "'")
            .Replace("&lt;", "<")
            .Replace("&gt;", ">")
            .Replace("&amp;", "&")
            .ToString();
    }

    /// <summary>Protokollnachricht des Teams statt eines Texts: die erste Zeile des Inhalts ist ein JSON-Objekt mit einem
    /// Text-<c>type</c> (task_assignment, shutdown_request mit angehängtem Hinweis, idle_notification …).</summary>
    private static bool IsProtocolMessage(string body)
    {
        if (body[0] != '{') return false;
        var newline = body.IndexOf('\n');
        var first = (newline < 0 ? body : body[..newline]).TrimEnd();
        try
        {
            using var doc = JsonDocument.Parse(first);
            return doc.RootElement.ValueKind == JsonValueKind.Object && Exact(doc.RootElement, "type") is not null;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return false;
        }
    }

    private static bool IsHuman(JsonElement o) =>
        o.TryGet("origin", out var origin) && Exact(origin, "kind") == "human";

    private static DateTimeOffset? Timestamp(JsonElement line) =>
        Exact(line, "timestamp") is { } s &&
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t
            : null;

    /// <summary>Feld als gültiger JSON-Text (streng); fehlt, kein Objekt, kein Text oder einsames Ersatzzeichen →
    /// null.</summary>
    private static string? Exact(JsonElement o, string name) =>
        o.TryGet(name, out var v) && v.TryGetString(out var s) ? s : null;

    [GeneratedRegex(@"([A-Za-z_][A-Za-z0-9_-]*)=""([^""]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();
}
