// ArchiveText.cs – Textteile einer Protokollzeile für Index und Fundstellen
// Zweck: Eine Funktion für beide Wege: Der Index speichert IndexText(Parts(zeile)), die Fundstellen des
//        geöffneten Agenten sucht er in denselben Teilen. Jeder Teil trägt den Block, aus dem er stammt (Stelle in
//        message.content, sonst 0); ArchiveEvents setzt dieselbe Zahl in sein Ereignis, so findet eine Fundstelle ihr
//        Ereignis. Texte sind normalisiert: „\“ → „/“.
// Stand: 2026-11-07
using System.Buffers;
using System.Text.Json;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Ein Textteil einer Zeile.</summary>
/// <param name="Block">Stelle des Blocks in <c>message.content</c> (0-basiert); 0 bei Text-<c>content</c> und bei
/// Zeilen ohne Blöcke.</param>
/// <param name="Text">Text, „\“ schon durch „/“ ersetzt.</param>
public sealed record TextPart(int Block, string Text);

public static class ArchiveText
{
    /// <summary>Mindestlänge einer Zeichenkette in Zeilen anderer Typen.</summary>
    public const int MinOtherChars = 20;

    /// <summary>Ab dieser Länge fällt eine Zeichenkette nur aus Base64-Zeichen weg (Bilddaten, Signaturen).</summary>
    public const int MinBase64Chars = 200;

    private static readonly SearchValues<char> Base64Chars =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=");

    /// <summary>Felder, die jede Zeile trägt (Kennungen, Zeit, Ort, Version) – in Zeilen anderer Typen kein Text.</summary>
    private static readonly HashSet<string> EnvelopeFields = new(StringComparer.Ordinal)
    {
        "uuid", "parentUuid", "logicalParentUuid", "leafUuid", "sessionId", "session_id", "timestamp", "cwd", "version",
        "gitBranch", "userType", "entrypoint", "requestId", "messageId", "promptId", "sourceToolAssistantUUID",
        "sourceToolUseID", "toolUseID", "parentToolUseID", "agentId", "slug", "type",
    };

    private static readonly HashSet<string> StandardAttachments = new(StringComparer.Ordinal)
    {
        "instructions", "skill_listing", "agent_listing_delta", "mcp_instructions_delta", "session_context",
        "deferred_tools_record", "hook_additional_context",
        // Prüfung an echten Daten
        "nested_memory", "deferred_tools_delta", "prompt_snapshot", "environment", "model", "date", "credential_org",
        "auto_mode", "auto_mode_exit", "remote_session_change", "command_permissions", "silent_turn_reminder",
        "batching_reminder_sent", "total_tokens_reminder",
    };

    /// <summary>Textteile einer Zeile nach den Regeln im Kopf, in der Reihenfolge der Zeile. Wirft nie.</summary>
    public static IReadOnlyList<TextPart> Parts(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Raw(json);
            var parts = new List<TextPart>();
            switch (root.StrictStr("type"))
            {
                case "api-request" or "api-request-blob" or "api-request-shape":
                    break;
                case "user" or "assistant":
                    MessageParts(root, parts);
                    break;
                case "attachment":
                    if (root.TryGet("attachment", out var attachment)) AttachmentParts(attachment, parts);
                    break;
                default:
                    OtherParts(root, parts);
                    break;
            }
            return parts;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return Raw(json);
        }
    }

    /// <summary>Teil einer ausgelagerten Werkzeugausgabe (<c>tool-results/*.txt</c>): der ganze Text, normalisiert;
    /// leer → keiner.</summary>
    public static IReadOnlyList<TextPart> FileParts(string text) =>
        string.IsNullOrWhiteSpace(text) ? [] : [new TextPart(0, Normalize(text))];

    /// <summary>Text für den Index: die Teile mit „\n“ verbunden.</summary>
    public static string IndexText(IReadOnlyList<TextPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return string.Join("\n", parts.Select(p => p.Text));
    }

    /// <summary>true für eine Anhangsart, die Claude in jede Sitzung legt.</summary>
    public static bool IsStandardAttachment(string? attachmentType) =>
        attachmentType is not null && StandardAttachments.Contains(attachmentType);

    internal static string Normalize(string s) => s.Replace('\\', '/');

    /// <summary>true, wenn die Zeichenkette als Text zählt: nicht leer, kein Leerraum allein, keine Base64-Daten ab
    /// <see cref="MinBase64Chars"/> Zeichen.</summary>
    internal static bool IsText(string s) =>
        !string.IsNullOrWhiteSpace(s) && !(s.Length >= MinBase64Chars && !s.AsSpan().ContainsAnyExcept(Base64Chars));

    /// <summary>Teile eines Anhangs (<c>attachment</c>-Objekt): alle Zeichenketten außer seinem <c>type</c>.</summary>
    internal static void AttachmentParts(JsonElement attachment, List<TextPart> parts)
    {
        if (attachment.ValueKind != JsonValueKind.Object) return;
        foreach (var p in attachment.EnumerateObject())
            if (p.NameOrReplacement() != "type") AddStrings(p.Value, 0, parts, 0);
    }

    /// <summary>Teile einer Zeile anderen Typs: Zeichenketten ab <see cref="MinOtherChars"/> Zeichen ohne Hüllfelder,
    /// UUIDs und Zeitstempel.</summary>
    internal static void OtherParts(JsonElement root, List<TextPart> parts)
    {
        foreach (var p in root.EnumerateObject())
            if (!EnvelopeFields.Contains(p.NameOrReplacement())) AddOtherStrings(p.Value, parts);
    }

    private static IReadOnlyList<TextPart> Raw(string json) => [new TextPart(0, Normalize(json))];

    private static void MessageParts(JsonElement root, List<TextPart> parts)
    {
        if (!root.TryGet("message", out var message) || message.ValueKind != JsonValueKind.Object) return;
        if (!message.TryGet("content", out var content)) return;
        if (content.ValueKind == JsonValueKind.String)
        {
            Add(content.GetStringOrReplacement(), 0, parts);
            return;
        }
        if (content.ValueKind != JsonValueKind.Array) return;

        var index = 0;
        var results = 0;
        var resultBlock = -1;
        foreach (var block in content.EnumerateArray())
        {
            BlockParts(block, index, parts);
            if (block.ValueKind == JsonValueKind.Object && block.StrictStr("type") == "tool_result")
            {
                results++;
                resultBlock = index;
            }
            index++;
        }
        // Zeilen des structuredPatch (Felder der Zeile gelten nur bei genau einem tool_result).
        if (results == 1 && root.TryGet("toolUseResult", out var toolUseResult) && PatchHunk.ListFrom(toolUseResult) is { } hunks)
        {
            foreach (var hunk in hunks)
                foreach (var line in hunk.Lines)
                    Add(line, resultBlock, parts);
        }
    }

    /// <summary>Teile eines Blocks von <c>message.content</c> (auch für <see cref="ArchiveEvents"/>: Text eines Blocks
    /// unbekannter Art).</summary>
    internal static void BlockParts(JsonElement block, int index, List<TextPart> parts)
    {
        switch (block.ValueKind)
        {
            case JsonValueKind.String:
                Add(block.GetStringOrReplacement(), index, parts);
                return;
            case JsonValueKind.Object:
                break;
            default:
                return;
        }
        switch (block.StrictStr("type"))
        {
            case "image":
                return;
            case "tool_use":
                Add(block.TryGet("name", out var name) ? name.GetStringOrReplacement() : null, index, parts);
                if (block.TryGet("input", out var input)) AddStrings(input, index, parts, 0);
                return;
            case "tool_result":
                if (!block.TryGet("content", out var content)) return;
                if (content.ValueKind == JsonValueKind.String) Add(content.GetStringOrReplacement(), index, parts);
                else if (content.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in content.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object && item.StrictStr("type") == "image") continue;
                        AddBlockStrings(item, index, parts);
                    }
                }
                return;
            default:
                AddBlockStrings(block, index, parts);
                return;
        }
    }

    /// <summary>Alle Zeichenketten eines Blocks außer <c>type</c>, <c>signature</c> und Kennungen
    /// (<c>id</c>, <c>tool_use_id</c>) auf seiner obersten Ebene.</summary>
    private static void AddBlockStrings(JsonElement block, int index, List<TextPart> parts)
    {
        if (block.ValueKind != JsonValueKind.Object)
        {
            AddStrings(block, index, parts, 0);
            return;
        }
        foreach (var p in block.EnumerateObject())
        {
            var n = p.NameOrReplacement();
            if (n is "type" or "signature" or "id" or "tool_use_id") continue;
            AddStrings(p.Value, index, parts, 0);
        }
    }

    /// <summary>Alle Zeichenketten eines Werts (Werte, keine Namen; ohne <c>signature</c>) ab
    /// <paramref name="minChars"/> Zeichen.</summary>
    private static void AddStrings(JsonElement value, int index, List<TextPart> parts, int minChars)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                var s = value.GetStringOrReplacement();
                if (s is not null && s.Length >= minChars) Add(s, index, parts);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) AddStrings(item, index, parts, minChars);
                break;
            case JsonValueKind.Object:
                foreach (var p in value.EnumerateObject())
                    if (p.NameOrReplacement() != "signature") AddStrings(p.Value, index, parts, minChars);
                break;
        }
    }

    /// <summary>Zeichenketten anderer Typen: ab <see cref="MinOtherChars"/> Zeichen, ohne Hüllfelder (auf jeder Ebene)
    /// und ohne UUIDs und Zeitstempel.</summary>
    private static void AddOtherStrings(JsonElement value, List<TextPart> parts)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                var s = value.GetStringOrReplacement();
                if (s is not null && s.Length >= MinOtherChars && !IsIdOrTime(s)) Add(s, 0, parts);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) AddOtherStrings(item, parts);
                break;
            case JsonValueKind.Object:
                foreach (var p in value.EnumerateObject())
                    if (!EnvelopeFields.Contains(p.NameOrReplacement()) && p.NameOrReplacement() != "signature")
                        AddOtherStrings(p.Value, parts);
                break;
        }
    }

    private static void Add(string? s, int index, List<TextPart> parts)
    {
        if (s is not null && IsText(s)) parts.Add(new TextPart(index, Normalize(s)));
    }

    /// <summary>UUID (8-4-4-4-12 Hex) oder Zeitstempel nach ISO 8601 mit Datum und Uhrzeit.</summary>
    private static bool IsIdOrTime(string s)
    {
        if (s.Length == 36 && Guid.TryParseExact(s, "D", out _)) return true;
        return s.Length is >= 19 and <= 40 && s[4] == '-' && s[7] == '-' && s[10] == 'T' &&
               DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                   System.Globalization.DateTimeStyles.None, out _);
    }
}
