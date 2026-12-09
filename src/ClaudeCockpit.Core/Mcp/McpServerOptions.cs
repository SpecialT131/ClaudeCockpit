// McpServerOptions.cs – Argumente von cockpit-mcp.exe: --folder ‹pfad› und --tasks-data ‹ordner›
// Stand: 2026-12-05
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Gelesene Argumente von cockpit-mcp.exe (Regeln im Kopf der Datei).</summary>
public sealed record McpServerOptions(string Folder, string? TasksData)
{
    /// <summary>Ordner neuer Aufgaben (Pflicht).</summary>
    public const string FolderOption = "--folder";

    /// <summary>Prüf-Datenordner (nur Rauchtests und Tests).</summary>
    public const string TasksDataOption = "--tasks-data";

    /// <summary>Wählt den Server (nur Wert <see cref="StatsServerName"/>); ohne die Option der Aufgaben-Server.</summary>
    public const string ServerOption = "--server";

    /// <summary>Prüf-Datenordner der Statistik (nur mit <c>--server statistik</c>).</summary>
    public const string StatsDataOption = "--stats-data";

    /// <summary>Name des Mutex der Zentrale (nur mit <see cref="StatsDataOption"/>, nur Prüfläufe).</summary>
    public const string CentralMutexOption = "--central-mutex";

    /// <summary>Sprache der Texte des Servers (<c>de</c> oder <c>en</c>), höchstens einmal; ohne die Option Deutsch (ältere <c>mcp.json</c>).</summary>
    public const string LanguageOption = "--language";

    /// <summary>Wert von <see cref="ServerOption"/> für den Statistik-Server.</summary>
    public const string StatsServerName = "statistik";

    private const string CentralMutexPrefix = @"Local\ClaudeCockpit.Central.";

    /// <summary>genau die Form von <c>CockpitStatusPaths.CentralMutexName(ordner)</c> – Präfix und 16 kleine Hex-Zeichen.</summary>
    private static bool IsTestMutexName(string? name) =>
        name is not null
        && name.Length == CentralMutexPrefix.Length + 16
        && name.StartsWith(CentralMutexPrefix, StringComparison.Ordinal)
        && name.AsSpan(CentralMutexPrefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>null (Aufgaben-Server) oder <see cref="StatsServerName"/>.</summary>
    public string? Server { get; init; }

    /// <summary>Prüf-Datenordner der Statistik (nur Statistik-Server).</summary>
    public string? StatsData { get; init; }

    /// <summary>Name des Mutex der Zentrale (nur mit <see cref="StatsData"/>).</summary>
    public string? CentralMutex { get; init; }

    /// <summary>Sprache der Texte (<see cref="LanguageOption"/>); Standard Deutsch.</summary>
    public UiLanguage Language { get; init; } = UiLanguage.De;

    private const string CockpitFolderName = "ClaudeCockpit";
    private const string LogsFolderName = "logs";

    /// <summary>Liest <paramref name="args"/>; wirft <see cref="McpOptionsException"/> bei jedem Verstoß (Kopf, „Regeln“).</summary>
    public static McpServerOptions Parse(IReadOnlyList<string> args, string tempRoot, string appData, string localAppData)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(tempRoot);
        ArgumentNullException.ThrowIfNull(appData);
        ArgumentNullException.ThrowIfNull(localAppData);

        string? folder = null, tasksData = null, server = null, statsData = null, centralMutex = null;
        bool hasFolder = false, hasTasksData = false, hasServer = false, hasStatsData = false, hasCentralMutex = false, hasLanguage = false;
        var language = UiLanguage.De;
        var withServerOption = args.Contains(ServerOption);   // nur für den Text der Meldung bei unbekannten Argumenten
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case FolderOption:
                    if (hasFolder) throw new McpOptionsException($"„{FolderOption}“ ist mehrfach angegeben.");
                    hasFolder = true;
                    folder = ValueAfter(args, ref i);
                    break;
                case TasksDataOption:
                    if (hasTasksData) throw new McpOptionsException($"„{TasksDataOption}“ ist mehrfach angegeben.");
                    hasTasksData = true;
                    tasksData = ValueAfter(args, ref i);
                    break;
                case ServerOption:
                    if (hasServer) throw new McpOptionsException($"„{ServerOption}“ ist mehrfach angegeben.");
                    hasServer = true;
                    server = ValueAfter(args, ref i);
                    break;
                case StatsDataOption:
                    if (hasStatsData) throw new McpOptionsException($"„{StatsDataOption}“ ist mehrfach angegeben.");
                    hasStatsData = true;
                    statsData = ValueAfter(args, ref i);
                    break;
                case CentralMutexOption:
                    if (hasCentralMutex) throw new McpOptionsException($"„{CentralMutexOption}“ ist mehrfach angegeben.");
                    hasCentralMutex = true;
                    centralMutex = ValueAfter(args, ref i);
                    break;
                case LanguageOption:
                    if (hasLanguage) throw new McpOptionsException($"„{LanguageOption}“ ist mehrfach angegeben.");
                    hasLanguage = true;
                    if (!UiLanguageRules.TryParse(ValueAfter(args, ref i), out language))
                        throw new McpOptionsException($"Bei „{LanguageOption}“ ist nur „de“ oder „en“ erlaubt.");
                    break;
                default:
                    throw new McpOptionsException(withServerOption
                        ? $"Unbekanntes Argument an Stelle {i + 1} (erlaubt: „{FolderOption}“, „{ServerOption}“, „{StatsDataOption}“, „{CentralMutexOption}“, „{LanguageOption}“)."
                        : $"Unbekanntes Argument an Stelle {i + 1} (erlaubt: „{FolderOption}“, „{TasksDataOption}“, „{LanguageOption}“).");
            }
        }

        if (!hasFolder)
            throw new McpOptionsException($"„{FolderOption}“ fehlt.");
        if (string.IsNullOrWhiteSpace(folder))
            throw new McpOptionsException($"Bei „{FolderOption}“ fehlt der Ordner.");
        if (!Path.IsPathFullyQualified(folder))
            throw new McpOptionsException($"Bei „{FolderOption}“ muss der Ordner ein vollständiger Pfad sein.");

        if (hasServer)
        {
            if (!string.Equals(server, StatsServerName, StringComparison.Ordinal))
                throw new McpOptionsException($"Bei „{ServerOption}“ ist nur „{StatsServerName}“ erlaubt.");
            if (hasTasksData)
                throw new McpOptionsException($"„{TasksDataOption}“ gilt nicht mit „{ServerOption} {StatsServerName}“.");
            if (hasCentralMutex && !hasStatsData)
                throw new McpOptionsException($"„{CentralMutexOption}“ gilt nur mit „{StatsDataOption}“.");
            if (hasCentralMutex && !IsTestMutexName(centralMutex))
                throw new McpOptionsException($"Bei „{CentralMutexOption}“ fehlt der Name oder er hat nicht die Form „{CentralMutexPrefix}‹16 Hex-Zeichen›“.");
            if (hasStatsData)
                return new McpServerOptions(folder, null)
                {
                    Server = StatsServerName,
                    StatsData = CheckTempData(StatsDataOption, statsData, tempRoot, appData, localAppData),
                    CentralMutex = centralMutex,
                    Language = language,
                };
            if (!Path.IsPathFullyQualified(appData) || !Path.IsPathFullyQualified(localAppData))
                throw new McpOptionsException("Die Ordner des Benutzers (AppData) sind unbekannt.");
            return new McpServerOptions(folder, null) { Server = StatsServerName, Language = language };
        }
        if (hasStatsData || hasCentralMutex)
            throw new McpOptionsException($"„{StatsDataOption}“ und „{CentralMutexOption}“ gelten nur mit „{ServerOption} {StatsServerName}“.");

        if (hasTasksData)
            return new McpServerOptions(folder, CheckTempData(TasksDataOption, tasksData, tempRoot, appData, localAppData)) { Language = language };
        // Ohne Prüf-Datenordner gelten die Orte des Benutzers; kennt Windows sie nicht (leer), lägen tasks.json und das
        // Protokoll relativ zum Arbeitsordner der Sitzung – also nie.
        if (!Path.IsPathFullyQualified(appData) || !Path.IsPathFullyQualified(localAppData))
            throw new McpOptionsException("Die Ordner des Benutzers (AppData) sind unbekannt.");
        return new McpServerOptions(folder, null) { Language = language };
    }

    /// <summary>Protokollordner für einen Fehler in den Argumenten: der Standardordner, wenn kein Element mit
    /// <see cref="TasksDataOption"/> oder <see cref="StatsDataOption"/> beginnt und <paramref name="localAppData"/> voll qualifiziert ist, sonst null (dann
    /// nur stderr).</summary>
    public static string? ErrorLogFolder(IReadOnlyList<string> args, string localAppData)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(localAppData);
        if (!Path.IsPathFullyQualified(localAppData)) return null;
        return args.Any(a => a is not null && (a.StartsWith(TasksDataOption, StringComparison.Ordinal) || a.StartsWith(StatsDataOption, StringComparison.Ordinal)))
            ? null
            : DefaultLogFolder(localAppData);
    }

    /// <summary>Protokollordner des Cockpits: <c>‹localAppData›\ClaudeCockpit\logs</c>.</summary>
    public static string DefaultLogFolder(string localAppData) =>
        Path.Combine(localAppData, CockpitFolderName, LogsFolderName);

    /// <summary>Orte der Aufgaben wie im Cockpit: mit Prüf-Datenordner <see cref="AutoTaskPaths.ForTesting"/>, sonst
    /// <see cref="AutoTaskPaths.Default"/>.</summary>
    public AutoTaskPaths Paths(string appData, string localAppData) =>
        TasksData is { } data ? AutoTaskPaths.ForTesting(data) : AutoTaskPaths.Default(appData, localAppData);

    /// <summary>Ordner des Protokolls <c>cockpit-mcp-JJJJ-MM-TT.log</c>: <c>‹tasks-data›\logs</c> bzw. der des
    /// Cockpits.</summary>
    public string LogFolder(string localAppData) =>
        (StatsData ?? TasksData) is { } data ? Path.Combine(data, LogsFolderName) : DefaultLogFolder(localAppData);

    /// <summary>Datenbank der Statistik: mit Prüf-Datenordner <see cref="StatsPaths.ForTesting"/>, sonst
    /// <see cref="StatsPaths.Default"/>.</summary>
    public string StatsDatabase(string localAppData) =>
        StatsData is { } data ? StatsPaths.ForTesting(data) : StatsPaths.Default(localAppData);

    private static string? ValueAfter(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count) return null;
        i++;
        return args[i];
    }

    private static string CheckTempData(string option, string? value, string tempRoot, string appData, string localAppData)
    {
        // dieselbe Regel wie die Prüf-Optionen des Cockpits (LaunchOptions.TempOnlyPath); nur der Ausschluss der
        // Ordner des Cockpits kommt hier dazu.
        var full = ArtifactViewFolders.CheckTempOnly(value, tempRoot, out var checkedFull) switch
        {
            TempOnlyProblem.None => checkedFull!,
            TempOnlyProblem.Missing => throw new McpOptionsException($"Bei „{option}“ fehlt der Ordner."),
            TempOnlyProblem.NotFullyQualified => throw new McpOptionsException($"Bei „{option}“ muss der Ordner ein vollständiger Pfad sein."),
            TempOnlyProblem.Invalid => throw new McpOptionsException($"Der Pfad bei „{option}“ ist ungültig."),
            _ => throw new McpOptionsException($"Bei „{option}“ muss der Ordner unter dem Temp-Ordner liegen (nur für Rauchtests)."),
        };
        if (IsWithin(full, Path.Combine(appData, CockpitFolderName)) || IsWithin(full, Path.Combine(localAppData, CockpitFolderName)))
            throw new McpOptionsException($"Bei „{option}“ darf der Ordner nicht in den Ordnern des Cockpits liegen.");
        return full;
    }

    // Gleich oder darunter (normalisiert, Groß-/Kleinschreibung egal); ein ungültiger Bezugsordner zählt nicht.
    private static bool IsWithin(string path, string folder)
    {
        if (ArtifactViewFolders.Normalize(path) is not { } p || ArtifactViewFolders.Normalize(folder) is not { } f) return false;
        return string.Equals(p, f, StringComparison.OrdinalIgnoreCase)
               || p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Ungültige Argumente von cockpit-mcp.exe; die Meldung nennt keine Werte (Muster LaunchOptionsException).</summary>
public sealed class McpOptionsException(string message) : Exception(message);
