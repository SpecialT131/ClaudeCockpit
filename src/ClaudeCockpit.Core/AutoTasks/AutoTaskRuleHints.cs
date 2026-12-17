// AutoTaskRuleHints.cs – Einstufung von Regeln für --allowedTools als Codes (nie Texte, nie eine Sperre)
// Stand: 2026-12-17
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Einstufung einer Regel: Codes (auch leer) und ob sie breit ist.</summary>
public sealed record AutoTaskRuleHint(string Rule, IReadOnlyList<string> Codes, bool Broad);

public static class AutoTaskRuleHints
{
    public const string Unanchored = "unanchored", McpSpecifier = "mcpSpecifier", WorkdirOnly = "workdirOnly",
        PathIgnored = "pathIgnored", BroadShell = "broadShell", BroadMcp = "broadMcp", BroadFiles = "broadFiles",
        BroadWeb = "broadWeb", Connector = "connector", HandbackReview = "handbackReview";

    private const string McpPrefix = "mcp__";
    private const string ConnectorPrefix = "mcp__claude_ai_";

    public static bool IsConnectorTool(string tool) => tool.StartsWith(ConnectorPrefix, StringComparison.Ordinal);

    public static IReadOnlyList<AutoTaskRuleHint> Of(IEnumerable<string> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Select(Of).ToList();
    }

    public static AutoTaskRuleHint Of(string rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var (name, spec) = Split(rule);
        var isMcp = name.StartsWith(McpPrefix, StringComparison.Ordinal);
        var starSpec = spec is not null && IsStarsOnly(spec);

        if (IsUnanchored(name)) return new(rule, new ValueList([Unanchored]), false);
        if (isMcp && spec is not null) return new(rule, new ValueList([McpSpecifier]), false);

        var codes = new List<string>();
        var broad = false;
        if (name is "Read" or "Edit" or "Write" or "NotebookEdit" && starSpec) codes.Add(WorkdirOnly);
        if (name is "Write" or "NotebookEdit" or "MultiEdit" or "Glob" or "Grep" && spec is not null && !starSpec) codes.Add(PathIgnored);
        if (name is "Bash" or "PowerShell" && (spec is null || starSpec)) { codes.Add(BroadShell); broad = true; }
        if (spec is null && isMcp && IsBroadMcpName(name)) { codes.Add(BroadMcp); broad = true; }
        if (name is "Edit" or "Write" or "NotebookEdit" && (spec is null || IsRootWide(spec))) { codes.Add(BroadFiles); broad = true; }
        if (name == "WebFetch" && (spec is null || IsStarDomain(spec))) { codes.Add(BroadWeb); broad = true; }
        if (spec is null && IsConnectorTool(name)) codes.Add(Connector);
        if (name == "SubagentHandback" && spec is null) { codes.Add(HandbackReview); broad = true; }
        return new(rule, new ValueList(codes), broad);
    }

    /// <summary>Erste Regel aus <paramref name="rules"/> (in ihrer Reihenfolge), die <paramref name="tool"/> schon abdeckt, sonst null.</summary>
    public static string? Covering(string tool, IReadOnlyList<string>? rules)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (rules is null) return null;
        foreach (var rule in rules)
        {
            if (rule == tool) return rule;
            var (name, spec) = Split(rule);
            if (spec is not null && name == tool && tool is "Bash" or "PowerShell" && spec == "*") return rule;
            if (spec is not null && name == "WebFetch" && tool == "WebFetch" && spec == "domain:*") return rule;
            if (spec is null && tool.StartsWith(McpPrefix, StringComparison.Ordinal) && name.StartsWith(McpPrefix, StringComparison.Ordinal))
            {
                var hint = Of(rule);
                if (!hint.Codes.Contains(BroadMcp)) continue;
                var prefix = name.EndsWith("__*", StringComparison.Ordinal) ? name[..^1] : name + "__";
                if (tool.StartsWith(prefix, StringComparison.Ordinal)) return rule;
            }
        }
        return null;
    }

    // Nur „*“ und Leerraum (nicht leer): `*`, `**`, `* *` – für Bash/PowerShell wie „(*)“, für Dateiwerkzeuge wie „(*)“ (Arbeitsordner).
    private static bool IsStarsOnly(string spec)
    {
        var t = spec.Trim();
        return t.Length > 0 && t.All(c => c == '*' || char.IsWhiteSpace(c));
    }

    // An der Wurzel („//“) oder im Home („~“) verankert und danach nur „*“, „/“, „\“: `//**`, `//*`, `~/**`, `//` – überall bzw. im ganzen Home.
    private static bool IsRootWide(string spec)
    {
        var t = spec.Trim();
        var rest = t.StartsWith("//", StringComparison.Ordinal) ? t[2..] : t.StartsWith('~') ? t[1..] : null;
        return rest is not null && rest.All(c => c is '*' or '/' or '\\');
    }

    // „domain:“ mit einer Domain nur aus „*“ (`domain:*`, `domain:**`).
    private static bool IsStarDomain(string spec)
    {
        const string prefix = "domain:";
        return spec.StartsWith(prefix, StringComparison.Ordinal) && IsStarsOnly(spec[prefix.Length..]);
    }

    private static (string Name, string? Spec) Split(string rule)
    {
        var open = rule.IndexOf('(', StringComparison.Ordinal);
        if (open < 0) return (rule, null);
        var spec = rule[(open + 1)..];
        if (spec.EndsWith(')')) spec = spec[..^1];
        return (rule[..open], spec);
    }

    // „*“ im Namen ohne Grenze „__“ (nach mcp__, ab Index 5) davor: Claude liest die Regel nicht als Werkzeugregel.
    private static bool IsUnanchored(string name)
    {
        var star = name.IndexOf('*', StringComparison.Ordinal);
        if (star < 0) return false;
        if (!name.StartsWith(McpPrefix, StringComparison.Ordinal)) return true;
        var boundary = name.IndexOf("__", McpPrefix.Length, StringComparison.Ordinal);
        return boundary < 0 || boundary + 2 > star;
    }

    // mcp__S (S nicht leer, ohne „__“ und „*“) oder mcp__S__* (kein weiteres „*“).
    private static bool IsBroadMcpName(string name)
    {
        var rest = name[McpPrefix.Length..];
        if (rest.EndsWith("__*", StringComparison.Ordinal))
        {
            var server = rest[..^3];
            return server.Length > 0 && !server.Contains('*', StringComparison.Ordinal);
        }
        return rest.Length > 0 && !rest.Contains("__", StringComparison.Ordinal) && !rest.Contains('*', StringComparison.Ordinal);
    }
}
