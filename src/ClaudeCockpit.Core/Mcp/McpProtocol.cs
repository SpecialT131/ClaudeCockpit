// McpProtocol.cs – Namen, Fassungen und Fehlercodes des MCP-Servers „cockpit-aufgaben“
// Zweck: Eine Stelle für alles, was Server (cockpit-mcp.exe), Sitzungsdatei und HookSession gemeinsam kennen müssen.
// Stand: 2026-12-02
namespace ClaudeCockpit.Core.Mcp;

public static class McpProtocol
{
    /// <summary>Name des Servers in <c>mcp.json</c> und in <c>serverInfo.name</c>.</summary>
    public const string ServerName = "cockpit-aufgaben";

    /// <summary>Name des zweiten Servers (Statistik für Claude) in <c>serverInfo.name</c>.</summary>
    public const string StatsServerName = "cockpit-statistik";

    /// <summary>Fassung des Handschlags, die der Server spricht und auf die er bei unbekannten Fassungen ausweicht.</summary>
    public const string LatestVersion = "2025-11-25";

    /// <summary>Präfix der Werkzeugnamen, wie Claude sie in Hooks und Erlaubnisregeln nennt.</summary>
    public const string ToolPrefix = "mcp__" + ServerName + "__";

    /// <summary>Matcher der vierten <c>PostToolUse</c>-Gruppe der Sitzungsdatei (regulärer Ausdruck).</summary>
    public const string HookMatcher = ToolPrefix + ".*";

    /// <summary>Fassungen, die <c>initialize</c> unverändert zurückgibt, die neueste zuerst.</summary>
    public static IReadOnlyList<string> SupportedVersions { get; } = [LatestVersion, "2025-06-18", "2025-03-26"];

    /// <summary>Kein gültiges JSON (auch: Zeile zu lang, kein UTF-8).</summary>
    public const int ParseError = -32700;

    /// <summary>JSON, aber keine gültige Anfrage (Liste, Wert, ohne <c>jsonrpc</c> „2.0“, ungültige <c>id</c>).</summary>
    public const int InvalidRequest = -32600;

    /// <summary>Unbekannte Methode (auch <c>server/discover</c>, damit Claude auf <c>initialize</c> zurückfällt).</summary>
    public const int MethodNotFound = -32601;

    /// <summary>Ungültige Parameter, auch ein unbekanntes Werkzeug bei <c>tools/call</c>.</summary>
    public const int InvalidParams = -32602;

    /// <summary>True, wenn <paramref name="toolName"/> ein Werkzeug dieses Servers ist (Präfix ordinal, Name dahinter).</summary>
    public static bool IsTasksTool(string? toolName) =>
        toolName is not null &&
        toolName.Length > ToolPrefix.Length &&
        toolName.StartsWith(ToolPrefix, StringComparison.Ordinal);
}
