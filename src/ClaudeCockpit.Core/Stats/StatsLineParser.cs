// StatsLineParser.cs – reiner, zustandsloser Zeilenleser der Statistik
// Stand: 2026-12-01
using System.Text.Json;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Token einer Antwort: neu, Cache schreiben (5 min, 1 h), Cache lesen, Ausgabe.</summary>
public sealed record StatsUsage(long Input, long Write5m, long Write1h, long Read, long Output)
{
    public long Context => Input + Write5m + Write1h + Read;
    public long Total => Context + Output;
}

/// <summary>Eine Antwort von Claude; <c>Key</c> = message.id (sonst aus der uuid).</summary>
public sealed record StatsAnswer(string Key, string Model, string? Effort, StatsUsage Usage, DateTimeOffset At);

/// <summary>Ein Werkzeugaufruf. Kind: tool | mcp | skill | agentcall; File nur bei Read; AgentType nur bei agentcall.</summary>
public sealed record StatsToolUse(string Id, string Kind, string Key, string? File, string? AgentType, string? FullPath = null);

/// <summary>Ergebnis eines Aufrufs: Zeichen (nur Text) und Zahl der Bilder.</summary>
public sealed record StatsToolResult(string ToolUseId, long Chars, int Images);

/// <summary>Das Wesentliche einer Zeile.</summary>
public sealed record StatsLine(string? Cwd, bool Sidechain, DateTimeOffset? At, StatsAnswer? Answer,
    IReadOnlyList<StatsToolUse> Uses, IReadOnlyList<StatsToolResult> Results, string? UserSkill, string? LineUuid,
    long? SkillContentChars, string? ParentUuid = null, StatsHints? Hints = null,
    IReadOnlyList<HintSighting>? ResultHints = null);

public static class StatsLineParser
{
    private const string McpPrefix = "mcp__";
    private const string CommandOpen = "<command-name>";
    private const string CommandClose = "</command-name>";

    /// <summary>Liest eine Zeile; kaputt oder ohne Belang (andere Arten) → null.</summary>
    public static StatsLine? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var type = Str(root, "type");
            if (type == "attachment")
            {
                var hints = StatsHintParser.ReadAttachment(root);
                return hints is null ? null : new StatsLine(null, root.TryGetProperty("isSidechain", out var asc) && asc.ValueKind == JsonValueKind.True,
                    Time(Str(root, "timestamp")), null, [], [], null, Str(root, "uuid"), null, Str(root, "parentUuid"), hints);
            }
            if (type is not ("assistant" or "user")) return null;

            var cwd = Str(root, "cwd");
            var at = Time(Str(root, "timestamp"));
            var uuid = Str(root, "uuid");
            var sidechain = root.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True;
            var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.Object ? m : (JsonElement?)null;
            if (message is null) return type == "assistant" ? null : new StatsLine(cwd, sidechain, at, null, [], [], null, uuid, null, Str(root, "parentUuid"));

            var uses = new List<StatsToolUse>();
            var results = new List<StatsToolResult>();
            StatsAnswer? answer = null;
            string? userSkill = null;
            long? skillChars = null;
            List<HintSighting>? resultHints = null;

            if (type == "assistant")
            {
                answer = ReadAnswer(root, message.Value, uuid, at);
                CollectUses(message.Value, cwd, uses);
            }
            else
            {
                var isMeta = root.TryGetProperty("isMeta", out var im) && im.ValueKind == JsonValueKind.True;
                if (isMeta)
                {
                    var text = TextOfContent(message.Value, out _);
                    if (Str(root, "sourceToolUseID") is { Length: > 0 } source)
                        results.Add(new StatsToolResult(source, text.Length, 0));
                    else if (!text.StartsWith("<local-command-", StringComparison.Ordinal))
                        skillChars = text.Length;
                }
                else
                {
                    CollectResults(message.Value, results, ref resultHints);
                    userSkill = CommandName(message.Value);
                }
            }

            return new StatsLine(cwd, sidechain, at, answer, uses, results, userSkill, uuid, skillChars, Str(root, "parentUuid"), null, resultHints);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Pfad relativ zum Arbeitsordner mit „/“ (Groß/Klein und Schrägstrich egal); außerhalb: der volle Pfad.</summary>
    public static string RelativeFile(string path, string? cwd)
    {
        if (string.IsNullOrEmpty(cwd)) return path;
        var p = path.Replace('\\', '/');
        var c = cwd.Replace('\\', '/').TrimEnd('/');
        if (c.Length == 0 || p.Length <= c.Length + 1) return path;
        if (p[c.Length] != '/' || !p.StartsWith(c, StringComparison.OrdinalIgnoreCase)) return path;
        return p[(c.Length + 1)..];
    }

    private static StatsAnswer? ReadAnswer(JsonElement root, JsonElement message, string? uuid, DateTimeOffset? at)
    {
        var model = Str(message, "model");
        if (string.IsNullOrEmpty(model) || model.StartsWith('<')) return null;
        if (!message.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return null;

        var key = Str(message, "id") is { Length: > 0 } id ? id : uuid is { Length: > 0 } ? "u:" + uuid : null;
        if (key is null || at is null) return null;

        long write5 = 0, write1 = 0;
        if (usage.TryGetProperty("cache_creation", out var split) && split.ValueKind == JsonValueKind.Object
            && (split.TryGetProperty("ephemeral_5m_input_tokens", out _) || split.TryGetProperty("ephemeral_1h_input_tokens", out _)))
        {
            write5 = Num(split, "ephemeral_5m_input_tokens");
            write1 = Num(split, "ephemeral_1h_input_tokens");
        }
        else
        {
            write5 = Num(usage, "cache_creation_input_tokens");
        }

        var effort = Str(root, "effort");
        return new StatsAnswer(key, model, string.IsNullOrEmpty(effort) ? null : effort,
            new StatsUsage(Num(usage, "input_tokens"), write5, write1, Num(usage, "cache_read_input_tokens"), Num(usage, "output_tokens")), at.Value);
    }

    private static void CollectUses(JsonElement message, string? cwd, List<StatsToolUse> uses)
    {
        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return;
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object || Str(block, "type") != "tool_use") continue;
            var id = Str(block, "id");
            var name = Str(block, "name");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;
            var input = block.TryGetProperty("input", out var i) && i.ValueKind == JsonValueKind.Object ? i : (JsonElement?)null;

            if (name.StartsWith(McpPrefix, StringComparison.Ordinal))
            {
                var rest = name[McpPrefix.Length..];
                var cut = rest.LastIndexOf("__", StringComparison.Ordinal);
                uses.Add(new StatsToolUse(id, "mcp", cut > 0 ? rest[..cut] + "/" + rest[(cut + 2)..] : rest, null, null));
            }
            else if (name == "Skill" && input is { } skillInput && Str(skillInput, "skill") is { Length: > 0 } skillName)
            {
                uses.Add(new StatsToolUse(id, "skill", skillName, null, null));
            }
            else if (name is "Agent" or "Task")
            {
                uses.Add(new StatsToolUse(id, "agentcall", "Agent", null, input is { } ai ? Str(ai, "subagent_type") : null));
            }
            else
            {
                var file = name == "Read" && input is { } ri && Str(ri, "file_path") is { Length: > 0 } fp ? RelativeFile(fp, cwd) : null;
                var fullPath = name == "Read" && input is { } fi && Str(fi, "file_path") is { Length: > 0 } full ? full : null;
                uses.Add(new StatsToolUse(id, "tool", name, file, null, fullPath));
            }
        }
    }

    private static void CollectResults(JsonElement message, List<StatsToolResult> results, ref List<HintSighting>? hints)
    {
        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return;
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object || Str(block, "type") != "tool_result") continue;
            var id = Str(block, "tool_use_id");
            if (string.IsNullOrEmpty(id)) continue;
            long chars = 0;
            var images = 0;
            var first = "";   // Zeichenkette oder erster text-Block: nur einmal dekodiert, ReadResult sieht höchstens den Anfang an
            if (block.TryGetProperty("content", out var c))
            {
                if (c.ValueKind == JsonValueKind.String) chars = (first = c.GetString()!).Length;
                else if (c.ValueKind == JsonValueKind.Array) chars = SumBlocks(c, out images, out first);
            }
            results.Add(new StatsToolResult(id, chars, images));
            var isError = block.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
            if (StatsHintParser.ReadResult(id, first, isError) is { } hint) (hints ??= []).Add(hint);
        }
    }

    private static long SumBlocks(JsonElement blocks, out int images, out string first)
    {
        long chars = 0;
        images = 0;
        string? head = null;
        foreach (var b in blocks.EnumerateArray())
        {
            if (b.ValueKind != JsonValueKind.Object) continue;
            switch (Str(b, "type"))
            {
                case "text":
                    var text = Str(b, "text") ?? "";
                    chars += text.Length;
                    head ??= text;
                    break;
                case "image": images++; break;
            }
        }
        first = head ?? "";
        return chars;
    }

    /// <summary>Text von message.content: Zeichenkette oder Summe/Verkettung der text-Blöcke (nie Bilddaten).</summary>
    private static string TextOfContent(JsonElement message, out int images)
    {
        images = 0;
        if (!message.TryGetProperty("content", out var c)) return "";
        if (c.ValueKind == JsonValueKind.String) return c.GetString() ?? "";
        if (c.ValueKind != JsonValueKind.Array) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var b in c.EnumerateArray())
        {
            if (b.ValueKind != JsonValueKind.Object) continue;
            if (Str(b, "type") == "text") sb.Append(Str(b, "text"));
            else if (Str(b, "type") == "image") images++;
        }
        return sb.ToString();
    }

    /// <summary>Name aus &lt;command-name&gt;/‹name›&lt;/command-name&gt; einer Nutzerzeile, ohne das führende „/“.</summary>
    private static string? CommandName(JsonElement message)
    {
        if (!message.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.String) return null;
        var s = c.GetString()!;
        var a = s.IndexOf(CommandOpen, StringComparison.Ordinal);
        if (a < 0) return null;
        a += CommandOpen.Length;
        var b = s.IndexOf(CommandClose, a, StringComparison.Ordinal);
        if (b < 0) return null;
        var name = s[a..b].Trim().TrimStart('/');
        return name.Length == 0 ? null : name;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static DateTimeOffset? Time(string? s) =>
        s is not null && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;
}
