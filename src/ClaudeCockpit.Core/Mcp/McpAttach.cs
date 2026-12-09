// McpAttach.cs – Entscheidung, ob das Cockpit seine MCP-Server (cockpit-aufgaben, cockpit-statistik) an eine Sitzung hängt,
//                und die Protokollzeilen
// Stand: 2026-12-02
namespace ClaudeCockpit.Core.Mcp;

public static class McpAttach
{
    /// <summary>Grund: <c>tasks.mcp</c> bzw. <c>stats.mcp</c> ist aus (Standard).</summary>
    public const string SwitchOff = "Schalter aus";

    /// <summary>Grund: Die Nutzer-Argumente enthalten <c>--strict-mcp-config</c>.</summary>
    public const string StrictMcpConfig = "--strict-mcp-config des Nutzers";

    /// <summary>Grund: Das Cockpit hat keine gültigen Orte der Aufgaben (<c>StartupState.TaskPaths</c> null).</summary>
    public const string NoTaskPaths = "keine Orte der Aufgaben";

    /// <summary>Grund (Statistik): weder Prüf-Ordner noch Standardort der Statistik (<see cref="HasStatsPath"/>).</summary>
    public const string NoStatsPath = "kein Ort der Statistik";

    /// <summary>Grund: <c>cockpit-mcp.exe</c> liegt nicht neben <c>ClaudeCockpit.exe</c>.</summary>
    public const string ServerExeMissing = McpConfigFile.ServerExeName + " fehlt";

    /// <summary>Grund des Aufrufers: <see cref="Check"/> sagte ja, aber ohne Sitzungsdatei des Cockpits hängt
    /// <c>HookSetup.Decide</c> nicht an (<c>HookSetupResult.McpAttached</c> false).</summary>
    public const string NoSessionFile = "ohne Sitzungsdatei des Cockpits";

    /// <summary>Präfix der Zeilen des Aufgaben-Servers.</summary>
    public const string TasksPrefix = "Aufgaben für Claude: ";

    /// <summary>Präfix der Zeilen des Statistik-Servers.</summary>
    public const string StatsPrefix = "Statistik für Claude: ";

    private const string StrictOption = "--strict-mcp-config";
    private const string StrictOptionWithValue = StrictOption + "=";

    /// <summary>
    /// Ob das Cockpit den Server anhängt: null = ja, sonst der erste Grund dagegen in der Reihenfolge
    /// <see cref="SwitchOff"/>, <see cref="StrictMcpConfig"/>, <see cref="NoTaskPaths"/>, <see cref="ServerExeMissing"/>.
    /// </summary>
    /// <param name="enabled">Einstellung <c>tasks.mcp</c>.</param>
    /// <param name="hasTaskPaths">Das Cockpit hat gültige Orte der Aufgaben.</param>
    /// <param name="serverExeExists"><c>cockpit-mcp.exe</c> liegt neben <c>ClaudeCockpit.exe</c>.</param>
    /// <param name="userArgs">Argumente des Nutzers für Claude (ohne Cockpit-Optionen).</param>
    public static string? Check(bool enabled, bool hasTaskPaths, bool serverExeExists, IReadOnlyList<string> userArgs)
    {
        ArgumentNullException.ThrowIfNull(userArgs);
        if (!enabled) return SwitchOff;
        if (HasStrictMcpConfig(userArgs)) return StrictMcpConfig;
        if (!hasTaskPaths) return NoTaskPaths;
        if (!serverExeExists) return ServerExeMissing;
        return null;
    }

    /// <summary>
    /// Ob das Cockpit den Statistik-Server anhängt: null = ja, sonst der erste Grund dagegen in der
    /// Reihenfolge <see cref="SwitchOff"/>, <see cref="StrictMcpConfig"/>, <see cref="NoStatsPath"/>,
    /// <see cref="ServerExeMissing"/>.
    /// </summary>
    /// <param name="enabled">Einstellung <c>stats.mcp</c>.</param>
    /// <param name="hasStatsPath">Der Ort der Statistik ist bekannt (<see cref="HasStatsPath"/>).</param>
    /// <param name="serverExeExists"><c>cockpit-mcp.exe</c> liegt neben <c>ClaudeCockpit.exe</c>.</param>
    /// <param name="userArgs">Argumente des Nutzers für Claude (ohne Cockpit-Optionen).</param>
    public static string? CheckStats(bool enabled, bool hasStatsPath, bool serverExeExists, IReadOnlyList<string> userArgs)
    {
        ArgumentNullException.ThrowIfNull(userArgs);
        if (!enabled) return SwitchOff;
        if (HasStrictMcpConfig(userArgs)) return StrictMcpConfig;
        if (!hasStatsPath) return NoStatsPath;
        if (!serverExeExists) return ServerExeMissing;
        return null;
    }

    /// <summary>Ob der Ort der Statistik bekannt ist: mit Prüf-Ordner (<c>--cockpit-stats-data</c>) dieser als voll
    /// qualifizierter Pfad, sonst ein voll qualifiziertes <paramref name="localAppData"/> (<c>StatsPaths.Default</c>).
    /// Ob Ordner oder Datei bestehen, prüft die Methode nicht (rein).</summary>
    public static bool HasStatsPath(string? statsData, string? localAppData) =>
        statsData is not null
            ? Path.IsPathFullyQualified(statsData)
            : !string.IsNullOrEmpty(localAppData) && Path.IsPathFullyQualified(localAppData);

    /// <summary>Ob <paramref name="userArgs"/> vor dem ersten „--“ ein Argument <c>--strict-mcp-config</c> oder
    /// <c>--strict-mcp-config=…</c> enthalten (Name genau, ordinal).</summary>
    public static bool HasStrictMcpConfig(IReadOnlyList<string> userArgs)
    {
        ArgumentNullException.ThrowIfNull(userArgs);
        foreach (var arg in userArgs)
        {
            if (arg == "--") return false;
            if (arg == StrictOption || arg.StartsWith(StrictOptionWithValue, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>Grund des Aufrufers, wenn <c>mcp.json</c> sich nicht schreiben ließ: „mcp.json nicht geschrieben
    /// (‹Typ›)“ – nur der Typname des Fehlers, nie ein Pfad oder eine Meldung.</summary>
    public static string NotWritten(string errorType)
    {
        ArgumentException.ThrowIfNullOrEmpty(errorType);
        return $"{McpConfigFile.FileName} nicht geschrieben ({errorType})";
    }

    /// <summary>
    /// Ergebnis eines Servers nach dem Start: angehängt genau dann, wenn <paramref name="mcpAttached"/>
    /// (die <c>mcp.json</c> geht an Claude) und <paramref name="checkReason"/> null ist; sonst <paramref name="checkReason"/>,
    /// dann <paramref name="writeFailure"/> (dann eine Warnung), sonst <see cref="NoSessionFile"/>.
    /// </summary>
    /// <param name="checkReason">Grund aus <see cref="Check"/> bzw. <see cref="CheckStats"/> für genau diesen Server.</param>
    /// <param name="mcpAttached"><c>HookSetupResult.McpAttached</c> (gemeinsam für beide Server).</param>
    /// <param name="writeFailure">Grund aus <see cref="NotWritten"/>, wenn die <c>mcp.json</c> sich nicht schreiben ließ.</param>
    public static McpServerOutcome Outcome(string? checkReason, bool mcpAttached, string? writeFailure)
    {
        if (checkReason is not null) return new McpServerOutcome(checkReason, Warning: false);
        if (mcpAttached) return new McpServerOutcome(null, Warning: false);
        return writeFailure is not null
            ? new McpServerOutcome(writeFailure, Warning: true)
            : new McpServerOutcome(NoSessionFile, Warning: false);
    }

    /// <summary>
    /// Protokollzeile des Starts: „Aufgaben für Claude: Server angehängt.“ bzw. „Aufgaben für Claude: nicht angehängt
    /// (‹Grund›).“. Angehängt mit Grund oder nicht angehängt ohne Grund ist ein Programmierfehler (<see cref="ArgumentException"/>).
    /// </summary>
    public static string LogLine(bool attached, string? reason) => Line(TasksPrefix, attached, reason);

    /// <summary>Protokollzeile des Statistik-Servers: „Statistik für Claude: Server angehängt.“ bzw. „Statistik für
    /// Claude: nicht angehängt (‹Grund›).“; Fehler wie <see cref="LogLine"/>.</summary>
    public static string LogLineStats(bool attached, string? reason) => Line(StatsPrefix, attached, reason);

    public static string NotWrittenBeforeRestart(bool tasksAttached, string errorType)
    {
        ArgumentException.ThrowIfNullOrEmpty(errorType);
        return $"{(tasksAttached ? TasksPrefix : StatsPrefix)}{McpConfigFile.FileName} vor dem Neustart nicht geschrieben ({errorType}).";
    }

    private static string Line(string prefix, bool attached, string? reason)
    {
        if (attached)
        {
            if (reason is not null) throw new ArgumentException("Angehängt hat keinen Grund.", nameof(reason));
            return prefix + "Server angehängt.";
        }
        ArgumentException.ThrowIfNullOrEmpty(reason);
        return $"{prefix}nicht angehängt ({reason}).";
    }
}

/// <summary>Ergebnis eines MCP-Servers des Cockpits nach dem Start (<see cref="McpAttach.Outcome"/>): <see cref="Reason"/> null
/// = angehängt; <see cref="Warning"/> = die Zeile ist eine Warnung (die <c>mcp.json</c> ließ sich nicht schreiben).</summary>
public readonly record struct McpServerOutcome(string? Reason, bool Warning)
{
    /// <summary>Der Server hängt an (kein Grund).</summary>
    public bool Attached => Reason is null;
}
