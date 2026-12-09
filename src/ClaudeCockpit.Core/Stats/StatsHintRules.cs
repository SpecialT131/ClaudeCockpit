// StatsHintRules.cs – Regeltabelle der Hinweise und Warnungen in der Statistik
// Stand: 2026-12-01
using System.Globalization;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Eine Regel: <c>Level</c> warn|info, <c>Scope</c> period|state|disk; <c>MinVersion</c> null = in jeder Version.</summary>
public sealed record HintRule(string Id, string Level, string Topic, string Scope, string Source, string CheckedOn, string CheckedVersion,
    string? MinVersion, IReadOnlyDictionary<string, long> Limits);

public static class StatsHintRules
{
    private const string Checked = "2026-11-30";
    private const string Version = "2.1.332";

    public static IReadOnlyList<HintRule> All { get; } = Build();

    public static HintRule Of(string id)
    {
        foreach (var r in All)
            if (string.Equals(r.Id, id, StringComparison.Ordinal)) return r;
        throw new KeyNotFoundException("Unbekannte Hinweisregel: " + id);
    }

    /// <summary>Ist <paramref name="version"/> mindestens <paramref name="min"/>? Zahlen je Punkt, fehlende Stellen zählen 0.
    /// <c>min</c> null → true (die Regel hat keine Untergrenze); fehlende oder unlesbare Version bei gesetztem <c>min</c> → false.</summary>
    public static bool VersionAtLeast(string? version, string? min)
    {
        if (min is null) return true;
        if (!TryParse(version, out var v) || !TryParse(min, out var m)) return false;
        for (var i = 0; i < Math.Max(v.Length, m.Length); i++)
        {
            var a = i < v.Length ? v[i] : 0;
            var b = i < m.Length ? m[i] : 0;
            if (a != b) return a > b;
        }
        return true;
    }

    private static bool TryParse(string? s, out long[] parts)
    {
        parts = [];
        if (string.IsNullOrWhiteSpace(s)) return false;
        var list = new List<long>();
        foreach (var p in s.Trim().Split('.'))
        {
            var n = 0;
            while (n < p.Length && p[n] is >= '0' and <= '9') n++;
            if (n == 0 || n > 9) return false;
            list.Add(long.Parse(p.AsSpan(0, n), NumberStyles.None, CultureInfo.InvariantCulture));
        }
        parts = [.. list];
        return true;
    }

    private static HintRule R(string id, string level, string topic, string scope, string source, string? min, params (string, long)[] limits) =>
        new(id, level, topic, scope, "https://" + source, Checked, Version, min,
            limits.ToDictionary(l => l.Item1, l => l.Item2, StringComparer.Ordinal));

    private static IReadOnlyList<HintRule> Build() =>
    [
        R("H1", "warn", "memory", "state", "code.claude.com/docs/en/memory", null, ("lines", 200), ("chars", 25000)),
        R("H2", "warn", "hook", "period", "code.claude.com/docs/en/hooks", null, ("chars", 10000), ("preview", 2000)),
        R("H3", "warn", "nested", "period", "code.claude.com/docs/en/memory", null, ("min", 40000), ("mid", 150000), ("max", 200000)),
        R("H4", "warn", "instr", "state", "code.claude.com/docs/en/memory", "2.1.169", ("min", 40000), ("mid", 150000), ("max", 200000)),
        R("H5", "warn", "agents", "state", "code.claude.com/docs/en/sub-agents", null, ("tokens", 15000)),
        R("H6", "info", "skill-list", "state", "code.claude.com/docs/en/skills", null, ("percent", 1)),
        R("H7", "info", "instr", "state", "code.claude.com/docs/en/memory", null, ("lines", 200)),
        R("H8", "info", "skill-file", "disk", "code.claude.com/docs/en/skills", null, ("lines", 500)),
        R("H9", "info", "read", "period", "code.claude.com/docs/en/tools-reference", null, ("tokens", 25000), ("kb", 256)),
        R("H10", "info", "mcp-result", "period", "code.claude.com/docs/en/mcp", null, ("tokens", 25000), ("chars", 50000)),
        R("H15", "info", "long-prompt", "period", "platform.claude.com/docs/en/about-claude/pricing", null, ("tokens", ModelWeights.LongPromptTokens)),
    ];
}
