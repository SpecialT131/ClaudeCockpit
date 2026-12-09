// TranscriptLine.cs – eine Zeile eines Claude-Code-Protokolls (JSONL) in typisierter Form
// Zweck: Liest die Felder, die die PowerShell-Version bereits erfolgreich genutzt hat:
//        type (user/assistant), message.content[] (text, tool_use, tool_result, image),
//        message.usage, message.model, message.id. Unbekanntes wird ignoriert.
// Stand: 2026-10-26
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Transcripts;

public abstract record ContentBlock;
public sealed record TextBlock(string Text) : ContentBlock;
public sealed record ToolUseBlock(string Id, string Name, JsonElement Input) : ContentBlock;
public sealed record ToolResultBlock(string ToolUseId, string Text, bool IsError) : ContentBlock;

public sealed record Usage(long InputTokens, long CacheReadTokens, long CacheCreationTokens, long OutputTokens)
{
    public long ContextTokens => InputTokens + CacheReadTokens + CacheCreationTokens;
}

/// <summary>Ein Abschnitt aus <c>toolUseResult.structuredPatch</c>: Kopfzahlen wie im Unified
/// Diff und die Zeilen mit ihrem Präfix („+“, „-“, „ “), so wie Claude sie schreibt.</summary>
public sealed record PatchHunk(int OldStart, int OldLines, int NewStart, int NewLines, IReadOnlyList<string> Lines)
{
    /// <summary>Zeile zum Öffnen (1-basiert): die erste geänderte Zeile dieses Abschnitts. <c>NewStart</c> ist der Anfang
    /// des Abschnitts samt bis zu drei Kontextzeilen davor (jsdiff-Format, so schreibt Claude 2.1.309 ihn): gezählt werden
    /// die führenden Kontextzeilen (Präfix „ “) vor der ersten „+“- oder „-“-Zeile; Zeilen mit „\“ („\ No newline at end
    /// of file“) zählen nicht und beenden die Zählung nicht. Ohne „+“/„-“-Zeile (nur Kontext) <c>max(1, NewStart)</c>.</summary>
    public int FirstChangedLine
    {
        get
        {
            var context = 0;
            foreach (var l in Lines)
            {
                if (l.StartsWith('+') || l.StartsWith('-')) return Math.Max(1, NewStart + context);
                if (l.StartsWith(' ')) context++;
            }
            return Math.Max(1, NewStart);
        }
    }

    /// <summary>Liest aus einem Werkzeugergebnis (<c>toolUseResult</c> im Protokoll, <c>tool_response</c> im Hook –
    /// dasselbe Schema) nur <c>structuredPatch</c>: null, wenn das Ergebnis kein Objekt ist oder kein Array <c>structuredPatch</c> trägt; ein leeres Array ergibt eine leere Liste.
    /// Abschnitte, die kein Objekt sind, entfallen; Zahlen fehlend oder falsch → 0 (negativ ebenfalls 0); Zeilen nur als
    /// Text (ersetzend). Nie <c>originalFile</c> oder <c>content</c> (mehrere MB).</summary>
    public static IReadOnlyList<PatchHunk>? ListFrom(JsonElement toolResult)
    {
        if (toolResult.ValueKind != JsonValueKind.Object) return null;
        if (!toolResult.TryGet("structuredPatch", out var patch) || patch.ValueKind != JsonValueKind.Array) return null;
        var hunks = new List<PatchHunk>();
        foreach (var h in patch.EnumerateArray())
        {
            if (h.ValueKind != JsonValueKind.Object) continue;
            var lines = new List<string>();
            if (h.TryGet("lines", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var l in arr.EnumerateArray())
                    if (l.GetStringOrReplacement() is { } text) lines.Add(text);
            }
            hunks.Add(new PatchHunk(Count(h, "oldStart"), Count(h, "oldLines"), Count(h, "newStart"), Count(h, "newLines"), lines));
        }
        return hunks;
    }

    private static int Count(JsonElement e, string name) => (int)Math.Clamp(e.Long(name), 0, int.MaxValue);
}

public sealed record TranscriptLine(
    string Type,
    string? MessageId,
    string? Model,
    Usage? Usage,
    IReadOnlyList<ContentBlock> Blocks,
    DateTimeOffset? Timestamp)
{
    public const int MaxResultChars = 20_000;

    public bool IsUser => Type == "user";
    public bool IsAssistant => Type == "assistant";

    /// <summary>Abschnitte aus <c>toolUseResult.structuredPatch</c>; nur gesetzt, wenn <c>toolUseResult</c> ein Objekt mit
    /// einem Array <c>structuredPatch</c> ist (ein leeres Array ergibt eine leere Liste), sonst null – auch bei
    /// <c>toolUseResult</c> als Text. Steht je Zeile einmal, gilt also für die Zeile, nicht je Block.</summary>
    public IReadOnlyList<PatchHunk>? Patch { get; init; }

    /// <summary>Parst eine JSONL-Zeile; null bei Zeilen ohne message (Metadaten, Zusammenfassungen …).</summary>
    public static TranscriptLine? Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return FromElement(doc.RootElement);
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null; // ArgumentException: rohes einsames Ersatzzeichen im Text (kein Escape)
        }
    }

    public static TranscriptLine? FromElement(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var type = root.Str("type") ?? string.Empty;
        if (!root.TryGet("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return null;

        DateTimeOffset? ts = DateTimeOffset.TryParse(root.Str("timestamp"), out var t) ? t : null;
        var blocks = new List<ContentBlock>();

        if (msg.TryGet("content", out var content))
        {
            if (content.ValueKind == JsonValueKind.String)
            {
                blocks.Add(new TextBlock(content.GetStringOrReplacement() ?? string.Empty));
            }
            else if (content.ValueKind == JsonValueKind.Array)
            {
                foreach (var b in content.EnumerateArray())
                {
                    switch (b.Str("type"))
                    {
                        case "text":
                            blocks.Add(new TextBlock(b.Str("text") ?? string.Empty));
                            break;
                        case "tool_use":
                            blocks.Add(new ToolUseBlock(
                                b.Str("id") ?? string.Empty,
                                b.Str("name") ?? string.Empty,
                                b.TryGet("input", out var input) ? input.Clone() : default));
                            break;
                        case "tool_result":
                            blocks.Add(new ToolResultBlock(
                                b.Str("tool_use_id") ?? string.Empty,
                                ResultText(b),
                                b.Bool("is_error")));
                            break;
                    }
                }
            }
        }

        Usage? usage = null;
        if (msg.TryGet("usage", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            usage = new Usage(u.Long("input_tokens"), u.Long("cache_read_input_tokens"),
                u.Long("cache_creation_input_tokens"), u.Long("output_tokens"));
        }

        return new TranscriptLine(type, msg.Str("id"), msg.Str("model"), usage, blocks, ts) { Patch = ReadPatch(root) };
    }

    /// <summary>Liest aus <c>toolUseResult</c> nur <c>structuredPatch</c> (<see cref="PatchHunk.ListFrom"/>).</summary>
    private static IReadOnlyList<PatchHunk>? ReadPatch(JsonElement root) =>
        root.TryGet("toolUseResult", out var result) ? PatchHunk.ListFrom(result) : null;

    private static string ResultText(JsonElement b)
    {
        if (!b.TryGet("content", out var c)) return string.Empty;
        string text;
        if (c.ValueKind == JsonValueKind.String) text = c.GetStringOrReplacement() ?? string.Empty;
        else if (c.ValueKind == JsonValueKind.Array)
        {
            var parts = new List<string>();
            foreach (var p in c.EnumerateArray())
            {
                var pt = p.Str("type");
                if (pt == "text") parts.Add(p.Str("text") ?? string.Empty);
                else if (pt == "image") parts.Add("[Bild]");
            }
            text = string.Join("\n", parts);
        }
        else text = string.Empty;
        return TextUtil.Truncate(text, MaxResultChars).TrimEnd();
    }
}
