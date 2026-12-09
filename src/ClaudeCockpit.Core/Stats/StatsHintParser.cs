// StatsHintParser.cs – reiner, zustandsloser Leser der Hinweisformen
// Stand: 2026-12-01
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Stats;

public static class StatsHintParser
{
    private const int HeadLength = 300;
    private const string Persisted = "<persisted-output>";
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);
    private static readonly string[] Kinds =
        ["instructions", "skill_listing", "agent_listing_delta", "hook_additional_context", "nested_memory", "read_truncation_notice"];

    private const RegexOptions Opt = RegexOptions.CultureInvariant | RegexOptions.ECMAScript;
    private static readonly Regex BannerNumbers = new(@"\(([0-9]+) tokens, cap ([0-9]+)\)", Opt, Timeout);
    private static readonly Regex TokenError = new(@"^File content \(([0-9]+) tokens\) exceeds maximum allowed tokens \(([0-9]+)\)", Opt, Timeout);
    private static readonly Regex KbError = new(@"^File content \(([0-9]+)KB\) exceeds maximum allowed size \(([0-9]+)KB\)", Opt, Timeout);
    private static readonly Regex MemLines = new(@"is ([0-9]+) lines", Opt, Timeout);
    private static readonly Regex MemChars = new(@"is ([0-9]+) chars", Opt, Timeout);

    /// <summary>Liest eine Anhangszeile (Wurzel der Zeile); null = nichts davon. Wirft nie.</summary>
    public static StatsHints? ReadAttachment(JsonElement root)
    {
        try
        {
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("attachment", out var att) || att.ValueKind != JsonValueKind.Object) return null;
            var kind = Str(att, "type");
            if (kind is null || Array.IndexOf(Kinds, kind) < 0) return null;

            var sightings = new List<HintSighting>();
            HintStand? stand = null;
            switch (kind)
            {
                case "hook_additional_context": ReadHook(att, sightings); break;
                case "nested_memory": ReadNested(att, sightings); break;
                case "read_truncation_notice": ReadBanner(att, sightings); break;
                case "instructions": stand = ReadInstructions(att); break;
                case "skill_listing": stand = ReadSkills(att); break;
                case "agent_listing_delta": stand = ReadAgents(att); break;
            }
            if (sightings.Count == 0 && stand is null) return null;
            return new StatsHints(Str(root, "version"), Str(root, "cwd"), sightings, stand);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    public static HintSighting? ReadResult(string toolUseId, string text, bool isError)
    {
        if (string.IsNullOrEmpty(toolUseId) || string.IsNullOrEmpty(text)) return null;
        try
        {
            var head = text.Length > HeadLength ? text[..HeadLength] : text;
            if (isError && head.StartsWith("File content (", StringComparison.Ordinal)
                && head.Contains("exceeds maximum allowed ", StringComparison.Ordinal))
            {
                HintNumbers? n = null;
                if (TokenError.Match(head) is { Success: true } t) n = Numbers(t.Groups[1].Value, t.Groups[2].Value, "token");
                else if (KbError.Match(head) is { Success: true } k) n = Numbers(k.Groups[1].Value, k.Groups[2].Value, "kb");
                return new HintSighting("H9", null, toolUseId, 0, n);
            }
            if (head.StartsWith(Persisted, StringComparison.Ordinal)
                || head.Contains("exceeds maximum allowed tokens. Output has been saved to ", StringComparison.Ordinal))
                return new HintSighting("H10", null, toolUseId, 0, null);
            return null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>Vorfilter: true, wenn die Zeile genau mit
    /// <c>{"parentUuid":(null|"…"),"isSidechain":(true|false),"attachment":{"type":"‹art›"</c> beginnt und die Art keine der sechs ist.
    /// Jede andere Form (maskierte Zeichen, andere Feldfolge, andere Zeilenart) → false, die Zeile liest dann der Parser.</summary>
    internal static bool SkipsAttachment(string json)
    {
        if (json is null) return false;
        var s = json.AsSpan();
        var i = 0;
        if (!Eat(s, ref i, "{\"parentUuid\":")) return false;
        if (Eat(s, ref i, "null")) { }
        else if (i < s.Length && s[i] == '"')
        {
            i++;
            var end = s[i..].IndexOfAny('"', '\\');
            if (end < 0 || s[i + end] == '\\') return false;
            i += end + 1;
        }
        else return false;
        if (!Eat(s, ref i, ",\"isSidechain\":")) return false;
        if (!Eat(s, ref i, "true") && !Eat(s, ref i, "false")) return false;
        if (!Eat(s, ref i, ",\"attachment\":{\"type\":\"")) return false;
        var e = s[i..].IndexOfAny('"', '\\');
        if (e <= 0 || s[i + e] == '\\') return false;
        var kind = s.Slice(i, e);
        foreach (var k in Kinds)
            if (kind.SequenceEqual(k)) return false;
        return true;
    }

    private static bool Eat(ReadOnlySpan<char> s, ref int i, string lit)
    {
        if (!s[i..].StartsWith(lit, StringComparison.Ordinal)) return false;
        i += lit.Length;
        return true;
    }


    private static void ReadHook(JsonElement att, List<HintSighting> into)
    {
        var subject = (Str(att, "hookEvent") ?? "") + "\u001f" + (Str(att, "hookName") ?? "");
        if (!att.TryGetProperty("content", out var c)) return;
        if (c.ValueKind == JsonValueKind.String)
        {
            if (c.GetString()!.StartsWith(Persisted, StringComparison.Ordinal))
                into.Add(new HintSighting("H2", subject, null, 0, null));
        }
        else if (c.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var e in c.EnumerateArray())
            {
                if (e.ValueKind == JsonValueKind.String && e.GetString()!.StartsWith(Persisted, StringComparison.Ordinal))
                    into.Add(new HintSighting("H2", subject, null, index, null));
                index++;
            }
        }
    }


    private static void ReadNested(JsonElement att, List<HintSighting> into)
    {
        var path = Str(att, "path");
        if (string.IsNullOrEmpty(path)) return;
        if (!att.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.Object) return;
        var text = Str(c, "content");
        if (text is not null && text.TrimEnd().EndsWith("> Only the start of this file is shown.", StringComparison.Ordinal))
            into.Add(new HintSighting("H3", path, null, 0, null));
    }


    private static void ReadBanner(JsonElement att, List<HintSighting> into)
    {
        var banner = Str(att, "banner");
        if (banner is null || !banner.StartsWith("[Truncated: PARTIAL view", StringComparison.Ordinal)) return;
        HintNumbers? n = null;
        var m = BannerNumbers.Match(banner.Length > 2000 ? banner[..2000] : banner);
        if (m.Success) n = Numbers(m.Groups[1].Value, m.Groups[2].Value, "token");
        into.Add(new HintSighting("H9", null, Str(att, "toolUseID"), 0, n));
    }

    // --- Stand: instructions --------------------------------------------------------------------------------------------------

    private static HintStand? ReadInstructions(JsonElement att)
    {
        if (att.TryGetProperty("changed", out _)) return null;
        if (!att.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) return null;
        var list = new List<HintFile>();
        foreach (var f in files.EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.Object) continue;
            var path = Str(f, "path");
            var content = Str(f, "content");
            if (string.IsNullOrEmpty(path) || content is null) continue;
            var type = Str(f, "type") ?? "";
            var trimmed = content.TrimEnd();
            var lines = trimmed.Length == 0 ? 0 : Count(trimmed, '\n') + 1;
            var cut = false;
            HintNumbers? numbers = null;
            if (type == "AutoMem" && LastLine(trimmed) is { } last && last.StartsWith("WARNING: MEMORY.md is ", StringComparison.Ordinal))
            {
                cut = true;
                var ml = MemLines.Match(last);
                var mc = MemChars.Match(last);
                if (ml.Success) numbers = Numbers(ml.Groups[1].Value, null, "lines");
                else if (mc.Success) numbers = Numbers(mc.Groups[1].Value, null, "chars");
            }
            list.Add(new HintFile(path, type, content.Length, lines, cut, numbers));
        }
        return new HintStand("instructions", list, 0, 0, [], 0);
    }

    /// <summary>Letzte nicht leere Zeile ohne führendes „&gt; “ (Zitatzeichen).</summary>
    private static string? LastLine(string trimmed)
    {
        var line = trimmed[(trimmed.LastIndexOf('\n') + 1)..].TrimEnd('\r');
        if (line.StartsWith("> ", StringComparison.Ordinal)) line = line[2..];
        return line.Length == 0 ? null : line;
    }

    // --- Stand: skill_listing -------------------------------------------------------------------------------------------------

    private static HintStand? ReadSkills(JsonElement att)
    {
        if (!att.TryGetProperty("isInitial", out var init) || init.ValueKind != JsonValueKind.True) return null;
        var names = StringList(att, "names");
        var lines = new HashSet<string>(StringComparer.Ordinal);
        if (Str(att, "content") is { } content)
            foreach (var l in content.Split('\n')) lines.Add(l.TrimEnd('\r'));
        var bare = names.Where(n => lines.Contains("- " + n)).ToList();
        return new HintStand("skills", [], names.Count, bare.Count, bare.Take(10).ToList(), 0);
    }

    // --- Stand: agent_listing_delta -------------------------------------------------------------------------------------------

    private static HintStand? ReadAgents(JsonElement att)
    {
        if (!att.TryGetProperty("isInitial", out var init) || init.ValueKind != JsonValueKind.True) return null;
        var builtIn = new HashSet<string>(StringList(att, "builtInTypes").Concat(StringList(att, "builtInPluginTypes")), StringComparer.Ordinal);
        var lines = StringList(att, "addedLines");
        int total = 0, count = 0;
        long tokens = 0;
        foreach (var type in StringList(att, "addedTypes"))
        {
            if (builtIn.Contains(type)) continue;
            total++;
            var prefix = "- " + type + ": ";
            var line = lines.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
            if (line is null) continue;
            var desc = line[prefix.Length..];
            var cut = desc.LastIndexOf(" (Tools: ", StringComparison.Ordinal);
            if (cut >= 0) desc = desc[..cut];
            tokens += (type.Length + desc.Length) / 4;
            count++;
        }
        return new HintStand("agents", [], total, count, [], tokens);
    }

    // --- Helfer ---------------------------------------------------------------------------------------------------------------

    private static HintNumbers? Numbers(string value, string? limit, string unit)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return null;
        if (limit is null) return new HintNumbers(v, null, unit);
        return long.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out var l) ? new HintNumbers(v, l, unit) : null;
    }

    private static int Count(string s, char c)
    {
        var n = 0;
        foreach (var ch in s) if (ch == c) n++;
        return n;
    }

    private static List<string> StringList(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array)
            foreach (var x in v.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String && x.GetString() is { Length: > 0 } s) list.Add(s);
        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
