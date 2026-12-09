// McpConfigFile.cs – Inhalt der Datei mcp.json, die das Cockpit Claude mit --mcp-config gibt
// Stand: 2026-12-05
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Ein Server der <c>mcp.json</c>: Name unter <c>mcpServers</c> und die <c>args</c> für <c>cockpit-mcp.exe</c>
/// (je Wert ein eigenes Element, zuletzt <c>--language</c>). Nur über <see cref="McpConfigFile.TasksEntry"/> und <see cref="McpConfigFile.StatsEntry"/>
/// anlegen.</summary>
public sealed record McpServerEntry(string Name, IReadOnlyList<string> Args);

public static class McpConfigFile
{
    /// <summary>Dateiname des Servers neben <c>ClaudeCockpit.exe</c> (Build-Ziel <c>CopyMcpServer</c>, Setup <c>{app}</c>).</summary>
    public const string ServerExeName = "cockpit-mcp.exe";

    /// <summary>Name der Datei im Sitzungsordner (<c>SessionFolders.McpConfigFileName</c>).</summary>
    public const string FileName = "mcp.json";

    /// <summary>
    /// Text von <c>mcp.json</c>: genau der Server <see cref="McpProtocol.ServerName"/> mit <c>type</c> <c>stdio</c>,
    /// <c>command</c> = <paramref name="serverExe"/> und <c>args</c> = <c>--folder</c> <paramref name="folder"/>, mit
    /// <paramref name="tasksData"/> dazu <c>--tasks-data</c> und dessen Wert. Leere Werte sind ein Programmierfehler
    /// (<see cref="ArgumentException"/>); <paramref name="tasksData"/> null = ohne Prüf-Option. Gleich
    /// <see cref="BuildServers"/> mit nur <see cref="TasksEntry"/>.
    /// </summary>
    public static string Build(string serverExe, string folder, string? tasksData, UiLanguage language)
    {
        ArgumentException.ThrowIfNullOrEmpty(serverExe);
        return BuildServers(serverExe, [TasksEntry(folder, tasksData, language)]);
    }

    /// <summary>Eintrag des Aufgaben-Servers <see cref="McpProtocol.ServerName"/>: <c>--folder</c> <paramref name="folder"/>,
    /// mit <paramref name="tasksData"/> dazu <c>--tasks-data</c> und dessen Wert (null = ohne Prüf-Option).</summary>
    public static McpServerEntry TasksEntry(string folder, string? tasksData, UiLanguage language)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        if (tasksData is not null) ArgumentException.ThrowIfNullOrEmpty(tasksData);
        var code = UiLanguageRules.Code(language);
        string[] args = tasksData is null
            ? [McpServerOptions.FolderOption, folder, McpServerOptions.LanguageOption, code]
            : [McpServerOptions.FolderOption, folder, McpServerOptions.TasksDataOption, tasksData, McpServerOptions.LanguageOption, code];
        return new McpServerEntry(McpProtocol.ServerName, Array.AsReadOnly(args));
    }

    /// <summary>Eintrag des Statistik-Servers <see cref="McpProtocol.StatsServerName"/>: <c>--server statistik --folder</c>
    /// <paramref name="folder"/>, mit <paramref name="statsData"/> dazu <c>--stats-data</c>, mit
    /// <paramref name="centralMutex"/> dazu <c>--central-mutex</c> (nur zusammen mit <paramref name="statsData"/>, sonst
    /// <see cref="ArgumentException"/> – der Server nähme die Argumente nicht an). null = ohne Prüf-Option.</summary>
    public static McpServerEntry StatsEntry(string folder, string? statsData, string? centralMutex, UiLanguage language)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        if (statsData is not null) ArgumentException.ThrowIfNullOrEmpty(statsData);
        if (centralMutex is not null)
        {
            ArgumentException.ThrowIfNullOrEmpty(centralMutex);
            if (statsData is null)
                throw new ArgumentException($"{McpServerOptions.CentralMutexOption} gilt nur mit {McpServerOptions.StatsDataOption}.",
                                            nameof(centralMutex));
        }
        var args = new List<string>(10)
        {
            McpServerOptions.ServerOption, McpServerOptions.StatsServerName, McpServerOptions.FolderOption, folder,
        };
        if (statsData is not null)
        {
            args.Add(McpServerOptions.StatsDataOption);
            args.Add(statsData);
        }
        if (centralMutex is not null)
        {
            args.Add(McpServerOptions.CentralMutexOption);
            args.Add(centralMutex);
        }
        args.Add(McpServerOptions.LanguageOption);
        args.Add(UiLanguageRules.Code(language));
        return new McpServerEntry(McpProtocol.StatsServerName, args.AsReadOnly());
    }

    /// <summary>
    /// Text von <c>mcp.json</c> mit den Servern aus <paramref name="servers"/> in fester Folge,
    /// je mit <c>type</c> <c>stdio</c>, <c>command</c> = <paramref name="serverExe"/> und den <c>args</c> des Eintrags.
    /// Nur die eigenen Server, je höchstens einmal, mindestens einer, keine leeren Werte – sonst
    /// <see cref="ArgumentException"/>.
    /// </summary>
    public static string BuildServers(string serverExe, IReadOnlyList<McpServerEntry> servers)
    {
        ArgumentException.ThrowIfNullOrEmpty(serverExe);
        ArgumentNullException.ThrowIfNull(servers);
        if (servers.Count == 0) throw new ArgumentException("Ohne Server keine mcp.json.", nameof(servers));

        var ordered = new McpServerEntry?[2];   // feste Folge: [0] Aufgaben, [1] Statistik
        foreach (var server in servers)
        {
            ArgumentNullException.ThrowIfNull(server, nameof(servers));
            ArgumentNullException.ThrowIfNull(server.Args, nameof(servers));
            var slot = server.Name switch
            {
                McpProtocol.ServerName => 0,
                McpProtocol.StatsServerName => 1,
                _ => throw new ArgumentException("Nur die Server des Cockpits.", nameof(servers)),
            };
            if (ordered[slot] is not null) throw new ArgumentException("Server doppelt genannt.", nameof(servers));
            foreach (var arg in server.Args)
                ArgumentException.ThrowIfNullOrEmpty(arg, nameof(servers));
            ordered[slot] = server;
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("mcpServers");
            foreach (var server in ordered)
            {
                if (server is null) continue;
                writer.WriteStartObject(server.Name);
                writer.WriteString("type", "stdio");
                writer.WriteString("command", serverExe);
                writer.WriteStartArray("args");
                foreach (var arg in server.Args)
                    writer.WriteStringValue(arg);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
