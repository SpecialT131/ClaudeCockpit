// McpConfigFileTests.cs – Inhalt der Datei mcp.json, die das Cockpit mit --mcp-config an Claude gibt (McpConfigFile)
// Stand: 2026-12-05
using System.Text.Json;
using ClaudeCockpit.Core.Mcp;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpConfigFileTests
{
    private const string Exe = @"C:\Programme\Cockpit\cockpit-mcp.exe";

    private static JsonElement Server(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(["mcpServers"], root.EnumerateObject().Select(p => p.Name));
        var server = Assert.Single(root.GetProperty("mcpServers").EnumerateObject());
        Assert.Equal("cockpit-aufgaben", server.Name);
        Assert.Equal(McpProtocol.ServerName, server.Name);
        return server.Value.Clone();
    }

    private static string[] Args(JsonElement server) =>
        [.. server.GetProperty("args").EnumerateArray().Select(a => a.GetString()!)];

    [Fact]
    public void Genau_ein_Server_mit_Ordner()
    {
        Assert.Equal("cockpit-mcp.exe", McpConfigFile.ServerExeName);

        var json = McpConfigFile.Build(Exe, @"F:\Projekt", tasksData: null, UiLanguage.De);

        Assert.Equal("""{"mcpServers":{"cockpit-aufgaben":{"type":"stdio","command":"C:\\Programme\\Cockpit\\cockpit-mcp.exe","args":["--folder","F:\\Projekt","--language","de"]}}}""",
                     json);
        var server = Server(json);
        Assert.Equal(["type", "command", "args"], server.EnumerateObject().Select(p => p.Name));   // kein env
        Assert.Equal("stdio", server.GetProperty("type").GetString());
        Assert.Equal(Exe, server.GetProperty("command").GetString());
        Assert.Equal(["--folder", @"F:\Projekt", "--language", "de"], Args(server));
    }

    [Fact]
    public void Mit_Pruef_Option_tasks_data()
    {
        const string temp = @"C:\Users\Max\AppData\Local\Temp\";
        const string data = @"C:\Users\Max\AppData\Local\Temp\Cockpit Prüfung\tasks-data";

        var server = Server(McpConfigFile.Build(Exe, @"F:\Projekt", data, UiLanguage.De));

        Assert.Equal(["--folder", @"F:\Projekt", "--tasks-data", data, "--language", "de"], Args(server));
        Assert.False(server.TryGetProperty("env", out _));

        // Der Server nimmt genau diese Argumente an.
        var options = McpServerOptions.Parse(Args(server), temp, @"C:\Users\Max\AppData\Roaming", @"C:\Users\Max\AppData\Local");
        Assert.Equal(@"F:\Projekt", options.Folder);
        Assert.Equal(data, options.TasksData);
        var plain = McpServerOptions.Parse(Args(Server(McpConfigFile.Build(Exe, @"F:\Projekt", null, UiLanguage.De))), temp,
                                           @"C:\Users\Max\AppData\Roaming", @"C:\Users\Max\AppData\Local");
        Assert.Null(plain.TasksData);
    }

    [Fact]
    public void Pfade_mit_Leerzeichen_und_Umlauten()
    {
        const string exe = @"C:\Users\A B\AppData\Local\Programs\Claude Cockpit\cockpit-mcp.exe";
        const string folder = @"C:\Users\A B\Prüfung";
        const string data = @"C:\Users\A B\AppData\Local\Temp\Cockpit Prüfung\Daten ä ö ü ß";

        var json = McpConfigFile.Build(exe, folder, data, UiLanguage.De);

        var server = Server(json);
        Assert.Equal(exe, server.GetProperty("command").GetString());
        Assert.Equal(["--folder", folder, "--tasks-data", data, "--language", "de"], Args(server));
        // Reines ASCII (der Standard-Encoder maskiert alles andere): gleich in jeder Kodierung, nie ein BOM.
        Assert.All(json, c => Assert.True(c < 0x80, $"Zeichen U+{(int)c:X4} ist kein ASCII"));
        Assert.DoesNotContain('\uFEFF', json);
        Assert.DoesNotContain('\n', json);
    }

    internal const string PinnedPlain =
        """{"mcpServers":{"cockpit-aufgaben":{"type":"stdio","command":"C:\\Programme\\Cockpit\\cockpit-mcp.exe","args":["--folder","F:\\Projekt","--language","de"]}}}""";

    internal const string PinnedTestData =
        """{"mcpServers":{"cockpit-aufgaben":{"type":"stdio","command":"C:\\Programme\\Cockpit\\cockpit-mcp.exe","args":["--folder","F:\\Projekt","--tasks-data","C:\\Users\\Max\\AppData\\Local\\Temp\\Cockpit Pr\u00FCfung\\tasks-data","--language","de"]}}}""";

    internal const string PinnedUmlauts =
        """{"mcpServers":{"cockpit-aufgaben":{"type":"stdio","command":"C:\\Users\\A B\\AppData\\Local\\Programs\\Claude Cockpit\\cockpit-mcp.exe","args":["--folder","C:\\Users\\A B\\Pr\u00FCfung","--tasks-data","C:\\Users\\A B\\AppData\\Local\\Temp\\Cockpit Pr\u00FCfung\\Daten \u00E4 \u00F6 \u00FC \u00DF","--language","de"]}}}""";

    private const string UmlautExe = @"C:\Users\A B\AppData\Local\Programs\Claude Cockpit\cockpit-mcp.exe";
    private const string UmlautFolder = @"C:\Users\A B\Prüfung";
    private const string UmlautData = @"C:\Users\A B\AppData\Local\Temp\Cockpit Prüfung\Daten ä ö ü ß";
    private const string MaxData = @"C:\Users\Max\AppData\Local\Temp\Cockpit Prüfung\tasks-data";

    [Fact]
    public void Build_bleibt_byte_gleich()
    {
        Assert.Equal(PinnedPlain, McpConfigFile.Build(Exe, @"F:\Projekt", null, UiLanguage.De));
        Assert.Equal(PinnedTestData, McpConfigFile.Build(Exe, @"F:\Projekt", MaxData, UiLanguage.De));
        Assert.Equal(PinnedUmlauts, McpConfigFile.Build(UmlautExe, UmlautFolder, UmlautData, UiLanguage.De));
    }

    [Fact]
    public void Nur_Aufgaben_ueber_BuildServers_gleich_Build()
    {
        Assert.Equal(PinnedPlain, McpConfigFile.BuildServers(Exe, [McpConfigFile.TasksEntry(@"F:\Projekt", null, UiLanguage.De)]));
        Assert.Equal(PinnedTestData, McpConfigFile.BuildServers(Exe, [McpConfigFile.TasksEntry(@"F:\Projekt", MaxData, UiLanguage.De)]));
        Assert.Equal(PinnedUmlauts, McpConfigFile.BuildServers(UmlautExe, [McpConfigFile.TasksEntry(UmlautFolder, UmlautData, UiLanguage.De)]));

        var entry = McpConfigFile.TasksEntry(@"F:\Projekt", MaxData, UiLanguage.De);
        Assert.Equal("cockpit-aufgaben", entry.Name);
        Assert.Equal(["--folder", @"F:\Projekt", "--tasks-data", MaxData, "--language", "de"], entry.Args);
        Assert.Equal(["--folder", @"F:\Projekt", "--language", "de"], McpConfigFile.TasksEntry(@"F:\Projekt", null, UiLanguage.De).Args);
    }

    private const string Temp = @"C:\Users\Max\AppData\Local\Temp\";
    private const string Roaming = @"C:\Users\Max\AppData\Roaming";
    private const string Local = @"C:\Users\Max\AppData\Local";
    private const string StatsData = @"C:\Users\Max\AppData\Local\Temp\Cockpit Prüfung\stats";
    private const string TestMutex = @"Local\ClaudeCockpit.Central.0123456789abcdef";

    [Fact]
    public void Nur_Statistik()
    {
        var json = McpConfigFile.BuildServers(Exe, [McpConfigFile.StatsEntry(@"F:\Projekt", null, null, UiLanguage.De)]);

        Assert.Equal("""{"mcpServers":{"cockpit-statistik":{"type":"stdio","command":"C:\\Programme\\Cockpit\\cockpit-mcp.exe","args":["--server","statistik","--folder","F:\\Projekt","--language","de"]}}}""",
                     json);
        using var doc = JsonDocument.Parse(json);
        var server = Assert.Single(doc.RootElement.GetProperty("mcpServers").EnumerateObject());
        Assert.Equal(McpProtocol.StatsServerName, server.Name);
        Assert.Equal(["type", "command", "args"], server.Value.EnumerateObject().Select(p => p.Name));   // kein env
        var args = Args(server.Value);

        // Der Server nimmt genau diese Argumente an: ohne Prüf-Optionen die echte Statistik und der echte Mutex.
        var options = McpServerOptions.Parse(args, Temp, Roaming, Local);
        Assert.Equal(McpServerOptions.StatsServerName, options.Server);
        Assert.Equal(@"F:\Projekt", options.Folder);
        Assert.Null(options.StatsData);
        Assert.Null(options.CentralMutex);
        Assert.Null(options.TasksData);
    }

    [Fact]
    public void Statistik_mit_Pruef_Optionen()
    {
        var entry = McpConfigFile.StatsEntry(@"F:\Projekt", StatsData, TestMutex, UiLanguage.De);
        Assert.Equal("cockpit-statistik", entry.Name);
        Assert.Equal(["--server", "statistik", "--folder", @"F:\Projekt", "--stats-data", StatsData, "--central-mutex", TestMutex, "--language", "de"],
                     entry.Args);
        Assert.Equal(["--server", "statistik", "--folder", @"F:\Projekt", "--stats-data", StatsData, "--language", "de"],
                     McpConfigFile.StatsEntry(@"F:\Projekt", StatsData, null, UiLanguage.De).Args);

        using var doc = JsonDocument.Parse(McpConfigFile.BuildServers(Exe, [entry]));
        var server = Assert.Single(doc.RootElement.GetProperty("mcpServers").EnumerateObject());
        var options = McpServerOptions.Parse(Args(server.Value), Temp, Roaming, Local);
        Assert.Equal(StatsData, options.StatsData);
        Assert.Equal(TestMutex, options.CentralMutex);

        // Der Name, den das Cockpit aus --cockpit-cockpits-dir bildet, hat die Form, die der Server verlangt.
        var fromFolder = ClaudeCockpit.Core.Central.CockpitStatusPaths.CentralMutexName(@"C:\Users\Max\AppData\Local\Temp\Cockpit Prüfung\cockpits");
        var parsed = McpServerOptions.Parse(McpConfigFile.StatsEntry(@"F:\Projekt", StatsData, fromFolder, UiLanguage.De).Args, Temp, Roaming, Local);
        Assert.Equal(fromFolder, parsed.CentralMutex);
    }

    [Fact]
    public void Beide_Server_Aufgaben_vor_Statistik()
    {
        var tasks = McpConfigFile.TasksEntry(@"F:\Projekt", null, UiLanguage.De);
        var stats = McpConfigFile.StatsEntry(@"F:\Projekt", null, null, UiLanguage.De);

        var json = McpConfigFile.BuildServers(Exe, [tasks, stats]);

        Assert.Equal("""{"mcpServers":{"cockpit-aufgaben":{"type":"stdio","command":"C:\\Programme\\Cockpit\\cockpit-mcp.exe","args":["--folder","F:\\Projekt","--language","de"]},"cockpit-statistik":{"type":"stdio","command":"C:\\Programme\\Cockpit\\cockpit-mcp.exe","args":["--server","statistik","--folder","F:\\Projekt","--language","de"]}}}""",
                     json);
        // Feste Folge auch bei anderer Reihenfolge der Liste.
        Assert.Equal(json, McpConfigFile.BuildServers(Exe, [stats, tasks]));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(["cockpit-aufgaben", "cockpit-statistik"],
                     doc.RootElement.GetProperty("mcpServers").EnumerateObject().Select(p => p.Name));

        // Mit allen Prüf-Optionen und Umlauten: reines ASCII, eine Zeile, kein BOM.
        var full = McpConfigFile.BuildServers(UmlautExe, [McpConfigFile.StatsEntry(UmlautFolder, UmlautData, TestMutex, UiLanguage.De),
                                                          McpConfigFile.TasksEntry(UmlautFolder, UmlautData, UiLanguage.De)]);
        Assert.StartsWith(PinnedUmlauts[..^2] + ",", full, StringComparison.Ordinal);   // erst Aufgaben, unverändert
        Assert.All(full, c => Assert.True(c < 0x80, $"Zeichen U+{(int)c:X4} ist kein ASCII"));
        Assert.DoesNotContain('\n', full);
    }

    [Fact]
    public void BuildServers_falsche_Aufrufe_werfen()
    {
        var tasks = McpConfigFile.TasksEntry(@"F:\P", null, UiLanguage.De);
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.BuildServers(null!, [tasks]));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.BuildServers("", [tasks]));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.BuildServers(Exe, null!));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.BuildServers(Exe, []));                    // keiner: keine Datei
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.BuildServers(Exe, [tasks, tasks]));        // doppelt
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.BuildServers(Exe, [new McpServerEntry("fremd", ["--folder", @"F:\P"])]));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.BuildServers(Exe, [new McpServerEntry("cockpit-aufgaben", ["--folder", ""])]));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.TasksEntry("", null, UiLanguage.De));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.TasksEntry(@"F:\P", "", UiLanguage.De));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.StatsEntry("", null, null, UiLanguage.De));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.StatsEntry(@"F:\P", "", null, UiLanguage.De));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.StatsEntry(@"F:\P", StatsData, "", UiLanguage.De));
        // --central-mutex nur mit --stats-data (sonst lehnte der Server die Argumente ab, McpServerOptions).
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.StatsEntry(@"F:\P", null, TestMutex, UiLanguage.De));
    }

    [Fact]
    public void Falsche_Aufrufe_werfen()
    {
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.Build(null!, @"F:\P", null, UiLanguage.De));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.Build("", @"F:\P", null, UiLanguage.De));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.Build(Exe, null!, null, UiLanguage.De));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.Build(Exe, "", null, UiLanguage.De));
        Assert.ThrowsAny<ArgumentException>(() => McpConfigFile.Build(Exe, @"F:\P", "", UiLanguage.De));
    }

    [Fact]
    public void TasksEntry_haengt_language_zuletzt_an()
    {
        Assert.Equal(["--folder", @"F:\X", "--language", "en"], McpConfigFile.TasksEntry(@"F:\X", null, UiLanguage.En).Args);
        Assert.Equal(["--folder", @"F:\X", "--tasks-data", "T", "--language", "de"],
                     McpConfigFile.TasksEntry(@"F:\X", "T", UiLanguage.De).Args);
    }

    [Fact]
    public void StatsEntry_haengt_language_hinter_central_mutex_an()
    {
        Assert.Equal(["--server", "statistik", "--folder", @"F:\X", "--language", "en"],
                     McpConfigFile.StatsEntry(@"F:\X", null, null, UiLanguage.En).Args);
        Assert.Equal(["--server", "statistik", "--folder", @"F:\X", "--stats-data", StatsData, "--central-mutex", TestMutex, "--language", "en"],
                     McpConfigFile.StatsEntry(@"F:\X", StatsData, TestMutex, UiLanguage.En).Args);
    }

    [Fact]
    public void Eintraege_mit_language_nimmt_der_Parser_an()
    {
        var tasks = McpServerOptions.Parse(McpConfigFile.TasksEntry(@"F:\X", null, UiLanguage.En).Args, Temp, Roaming, Local);
        Assert.Equal(UiLanguage.En, tasks.Language);
        var stats = McpServerOptions.Parse(McpConfigFile.StatsEntry(@"F:\X", null, null, UiLanguage.En).Args, Temp, Roaming, Local);
        Assert.Equal(UiLanguage.En, stats.Language);
    }
}