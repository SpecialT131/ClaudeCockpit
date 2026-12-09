// McpExeTests.cs – cockpit-mcp.exe als Prozess über stdio: Handschlag, Anlegen, Ende der Eingabe, ungültige Argumente
// Stand: 2026-12-02
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Mcp;
using ClaudeCockpit.Core.Stats;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpExeTests : IDisposable
{
    private const string Configuration =
#if DEBUG
        "Debug";
#else
        "Release";
#endif

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _root;
    private readonly string _data;
    private readonly string _folder;

    public McpExeTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "mcp-exe-" + Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_root, "Daten ä");
        _folder = Path.Combine(_root, "Projekt ö ü");
        Directory.CreateDirectory(_data);
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Exe
    {
        get
        {
            var exe = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Mcp", "bin", Configuration, "net10.0", "win-x64", "cockpit-mcp.exe");
            Assert.True(File.Exists(exe), $"cockpit-mcp.exe fehlt: {exe} (Projekt src/ClaudeCockpit.Mcp gebaut?)");
            return exe;
        }
    }

    private string LogText()
    {
        var logs = Path.Combine(_data, "logs");
        return Directory.Exists(logs)
            ? string.Concat(Directory.GetFiles(logs, "cockpit-mcp-*.log").Order(StringComparer.Ordinal).Select(File.ReadAllText))
            : "";
    }

    [Fact]
    public async Task Handschlag_und_Anlegen_ueber_stdio()
    {
        using var server = Server.Start(Exe, "--folder", _folder, "--tasks-data", _data);
        server.Send("""{"jsonrpc":"2.0","id":1,"method":"server/discover"}""");
        server.Send("""{"jsonrpc":"2.0","id":2,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""");
        server.Send("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}""");
        server.Send("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"create_task","arguments":{"name":"Grüße 😀","prompt":"Sag „hallo“.","schedule":{"kind":"manual"}}}}""");
        await server.WaitForLinesAsync(4);
        server.CloseInput();
        Assert.Equal(0, await server.WaitForExitAsync());

        // stdout: genau vier Zeilen, UTF-8 ohne BOM, je mit \n, kein \r
        var bytes = server.Output;
        Assert.False(bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }), "BOM auf stdout");
        var text = StrictUtf8.GetString(bytes);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        var lines = text[..^1].Split('\n');
        Assert.Equal(4, lines.Length);

        var byId = new Dictionary<int, JsonElement>();
        foreach (var line in lines)
        {
            using var doc = JsonDocument.Parse(line);
            Assert.Equal("2.0", doc.RootElement.GetProperty("jsonrpc").GetString());
            byId.Add(doc.RootElement.GetProperty("id").GetInt32(), doc.RootElement.Clone());
        }
        Assert.Equal(McpProtocol.MethodNotFound, byId[1].GetProperty("error").GetProperty("code").GetInt32());
        var init = byId[2].GetProperty("result");
        Assert.Equal("2025-11-25", init.GetProperty("protocolVersion").GetString());
        Assert.Equal(McpProtocol.ServerName, init.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Equal(ClaudeCockpit.Core.Bridge.VersionText.Format(typeof(McpServerOptions).Assembly.GetName().Version),
                     init.GetProperty("serverInfo").GetProperty("version").GetString());
        Assert.Equal(McpTexts.Instructions, init.GetProperty("instructions").GetString());
        var tools = byId[3].GetProperty("result").GetProperty("tools");
        Assert.Equal(McpToolCatalog.All.Select(t => t.Name), tools.EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        var call = byId[4].GetProperty("result");
        Assert.False(call.GetProperty("isError").GetBoolean(), call.GetRawText());

        // Aufgabe in der Prüf-tasks.json: Name unverändert, Ordner aus --folder, Vermerk „von Claude“
        var file = AutoTaskStore.Read(Path.Combine(_data, "tasks.json"));
        Assert.False(file.Unreadable);
        var task = Assert.Single(file.Tasks);
        Assert.Equal("Grüße 😀", task.Name);
        Assert.Equal("Sag „hallo“.", task.Prompt);
        Assert.Equal(_folder, task.Folder);
        Assert.Equal(ApprovalMode.Default, task.Approval);
        Assert.NotNull(task.ClaudeChangedAt);
        Assert.False(task.NeedsReview);

        // Protokoll im Prüf-Datenordner: Start, Anlage mit Kennung, Ende – nie Name oder Auftrag
        var log = LogText();
        Assert.Contains("Start (Prüf-Datenordner ja).", log, StringComparison.Ordinal);
        Assert.Contains($"create_task {task.Id}: angelegt.", log, StringComparison.Ordinal);
        Assert.Contains("Ende (Eingabe zu Ende).", log, StringComparison.Ordinal);
        Assert.DoesNotContain("Grüße", log, StringComparison.Ordinal);
        Assert.DoesNotContain("hallo", log, StringComparison.Ordinal);
        Assert.Equal("", await server.StdErrAsync());
    }

    [Fact]
    public async Task Ende_der_Eingabe_Exit_0()
    {
        using var server = Server.Start(Exe, "--folder", _folder, "--tasks-data", _data);
        server.CloseInput();
        var watch = Stopwatch.StartNew();
        Assert.Equal(0, await server.WaitForExitAsync());

        Assert.Empty(server.Output);
        Assert.Equal("", await server.StdErrAsync());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"Ende nach {watch.Elapsed}");
        var log = LogText();
        Assert.Contains("Start (Prüf-Datenordner ja).", log, StringComparison.Ordinal);
        Assert.Contains("Ende (Eingabe zu Ende).", log, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_data, "tasks.json")));
    }

    [Fact]
    public async Task Signaldatei_beendet_den_Server_mit_offener_Eingabe()
    {
        var signal = Path.Combine(Path.GetDirectoryName(Exe)!, McpStopSignal.FileName);
        using var server = Server.Start(Exe, "--folder", _folder, "--tasks-data", _data);
        try
        {
            server.Send("""{"jsonrpc":"2.0","id":1,"method":"ping"}""");
            await server.WaitForLinesAsync(1);   // läuft und antwortet
            await File.WriteAllTextAsync(signal, "");
            var watch = Stopwatch.StartNew();
            Assert.Equal(0, await server.WaitForExitAsync());
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Ende nach {watch.Elapsed}");
        }
        finally
        {
            File.Delete(signal);
        }
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}\n", StrictUtf8.GetString(server.Output));
        Assert.Contains("Ende (Signal).", LogText(), StringComparison.Ordinal);
        Assert.Equal("", await server.StdErrAsync());
    }

    [Theory]
    [InlineData("relativ")]
    [InlineData("temp")]
    [InlineData("appdata")]
    public async Task Ungueltiger_Datenordner_Exit_2_ohne_stdout(string kind)
    {
        var data = kind switch
        {
            "relativ" => Path.Combine("Cockpit Prüfung", "relativ"),
            "temp" => Path.GetTempPath(),
            _ => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeCockpit", "mcp-test"),
        };
        using var server = Server.Start(Exe, "--folder", _folder, "--tasks-data", data);
        Assert.Equal(2, await server.WaitForExitAsync());

        Assert.Empty(server.Output);
        var error = await server.StdErrAsync();
        Assert.Contains("--tasks-data", error, StringComparison.Ordinal);
        Assert.EndsWith("\n", error, StringComparison.Ordinal);
        Assert.Single(error.TrimEnd('\n').Split('\n'));
        // Nichts im Prüfordner angelegt (weder Protokoll noch Aufgaben).
        Assert.Empty(Directory.GetFileSystemEntries(_data));
    }

    private static string TestMutexName() => "Local\\ClaudeCockpit.Central." + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    private string NewStatsFolder()
    {
        var stats = Path.Combine(_root, "Statistik ä");
        Directory.CreateDirectory(stats);
        StatsTestData.Create(Path.Combine(stats, StatsPaths.FileName), DateOnly.FromDateTime(DateTime.Now));
        return stats;
    }

    private static string DbHash(string stats) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(stats, StatsPaths.FileName))));

    private static Dictionary<int, JsonElement> ParseLines(byte[] output)
    {
        var text = StrictUtf8.GetString(output);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        var result = new Dictionary<int, JsonElement>();
        foreach (var line in text[..^1].Split('\n'))
        {
            using var doc = JsonDocument.Parse(line);
            result.Add(doc.RootElement.GetProperty("id").GetInt32(), doc.RootElement.Clone());
        }
        return result;
    }

    private static string ToolText(JsonElement response, bool expectError = false)
    {
        var result = response.GetProperty("result");
        Assert.True(expectError == result.GetProperty("isError").GetBoolean(), result.GetRawText());
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static void AssertOnlyAllowedFiles(string stats)
    {
        var names = Directory.GetFileSystemEntries(stats).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        foreach (var name in names)
            Assert.Contains(name, new[] { "stats.db", "stats.db-wal", "stats.db-shm", "requests", "logs", "stats-stand.json" });
        Assert.Contains("stats.db", names);
        var requests = Path.Combine(stats, "requests");
        if (Directory.Exists(requests)) Assert.Empty(Directory.GetFileSystemEntries(requests));
    }

    [Fact]
    public async Task Statistik_Server_ohne_Zentrale_initialize_Liste_und_alle_sechs_Werkzeuge()
    {
        var stats = NewStatsFolder();
        var hash = DbHash(stats);
        using var server = Server.Start(Exe, "--server", "statistik", "--folder", _folder, "--stats-data", stats,
            "--central-mutex", TestMutexName());
        server.Send("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""");
        server.Send("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        var names = new[] { "stats_status", "stats_summary", "stats_ranking", "stats_series", "stats_compare", "stats_hints" };
        var arguments = new[] { "{}", "{}", "{\"area\":\"models\"}", "{}", "{}", "{}" };
        for (var i = 0; i < names.Length; i++)
            server.Send("{\"jsonrpc\":\"2.0\",\"id\":" + (10 + i) + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + names[i] + "\",\"arguments\":" + arguments[i] + "}}");
        await server.WaitForLinesAsync(2 + names.Length);
        server.CloseInput();
        Assert.Equal(0, await server.WaitForExitAsync());

        var byId = ParseLines(server.Output);
        var init = byId[1].GetProperty("result");
        Assert.Equal(McpProtocol.StatsServerName, init.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Equal("cockpit-statistik", McpProtocol.StatsServerName);
        Assert.Equal(StatsMcpTexts.Instructions, init.GetProperty("instructions").GetString());
        var tools = byId[2].GetProperty("result").GetProperty("tools");
        Assert.Equal(names, tools.EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.All(tools.EnumerateArray(), t => Assert.True(t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()));

        for (var i = 0; i < names.Length; i++)
        {
            var text = ToolText(byId[10 + i]);
            Assert.True(text.Length is > 0 and <= 16000, names[i]);
            if (names[i] != "stats_hints") Assert.Contains("Stand unbekannt", text, StringComparison.Ordinal);
        }
        Assert.Contains(StatsMcpTexts.NotChecked, ToolText(byId[15]), StringComparison.Ordinal);
        Assert.Contains("Antworten", ToolText(byId[11]), StringComparison.Ordinal);

        Assert.Equal(hash, DbHash(stats));
        AssertOnlyAllowedFiles(stats);
        Assert.False(Directory.Exists(Path.Combine(stats, "requests")), "ohne Zentrale keine Bitte, kein Ordner");
        var log = string.Concat(Directory.GetFiles(Path.Combine(stats, "logs"), "cockpit-mcp-*.log").Select(File.ReadAllText));
        Assert.Contains("Start Statistik (Prüf-Datenordner ja).", log, StringComparison.Ordinal);
        foreach (var name in names) Assert.Contains($"Werkzeug {name}:", log, StringComparison.Ordinal);
        Assert.Contains("Ende (Eingabe zu Ende).", log, StringComparison.Ordinal);
        Assert.Equal("", await server.StdErrAsync());
    }

    [Fact]
    public async Task Statistik_Server_mit_Zentrale_schreibt_Bitte_zieht_sie_zurueck_und_antwortet_mit_altem_Stand()
    {
        var stats = NewStatsFolder();
        var standPath = Path.Combine(stats, StatsPaths.StandFileName);
        var old = DateTimeOffset.UtcNow.AddMinutes(-5);
        Assert.True(StatsStandFile.Write(standPath, new StatsStand(old.AddMinutes(-1), old, true, StatsStore.SchemaVersion,
            StatsTestData.Catalog), out _));
        var hash = DbHash(stats);
        var mutexName = TestMutexName();
        using var central = new Mutex(false, mutexName);   // „Zentrale läuft“
        using var server = Server.Start(Exe, "--server", "statistik", "--folder", _folder, "--stats-data", stats,
            "--central-mutex", mutexName);
        server.Send("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"stats_summary","arguments":{}}}""");

        var requests = Path.Combine(stats, StatsPaths.RequestsFolderName);
        var watch = Stopwatch.StartNew();
        var seen = false;
        while (watch.Elapsed < TimeSpan.FromSeconds(5) && !seen)
        {
            seen = Directory.Exists(requests) && Directory.GetFiles(requests, "*.json").Length == 1;
            if (!seen) await Task.Delay(50);
        }
        Assert.True(seen, "Die Bitte entstand nicht.");

        await server.WaitForLinesAsync(1);   // nach ≈ 10 s (40 Abfragen à 250 ms)
        Assert.True(watch.Elapsed > TimeSpan.FromSeconds(8), $"Antwort schon nach {watch.Elapsed}");
        server.CloseInput();
        Assert.Equal(0, await server.WaitForExitAsync());

        var text = ToolText(ParseLines(server.Output)[1]);
        Assert.Contains(StatsMcpTexts.OldStand(StatsRefreshClient.NotInTime), text, StringComparison.Ordinal);
        Assert.Contains("gezählt bis", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Stand unbekannt", text, StringComparison.Ordinal);
        Assert.Equal(hash, DbHash(stats));
        AssertOnlyAllowedFiles(stats);   // Bitte zurückgezogen: requests\ leer
        Assert.Equal("", await server.StdErrAsync());
    }

    /// <summary>Variable für <see cref="Veroeffentlichte_exe_als_Statistik_Server"/>: Pfad der mit NativeAOT veröffentlichten cockpit-mcp.exe.</summary>
    public const string PublishedExeVariable = "COCKPIT_MCP_PUBLISHED_EXE";

    [PublishedExeFact]
    public async Task Veroeffentlichte_exe_als_Statistik_Server()
    {
        // NativeAOT mit e_sqlite3.dll neben der exe: derselbe Aufruf wie oben, ein tools/call auf der künstlichen Datei.
        var exe = Environment.GetEnvironmentVariable(PublishedExeVariable)!;
        Assert.True(File.Exists(exe), exe);
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "e_sqlite3.dll")), "e_sqlite3.dll neben der exe fehlt");
        var stats = NewStatsFolder();
        var hash = DbHash(stats);
        using var server = Server.Start(exe, "--server", "statistik", "--folder", _folder, "--stats-data", stats,
            "--central-mutex", TestMutexName());
        server.Send("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"stats_summary","arguments":{}}}""");
        await server.WaitForLinesAsync(1);
        server.CloseInput();
        Assert.Equal(0, await server.WaitForExitAsync());
        var text = ToolText(ParseLines(server.Output)[1]);
        Assert.Contains("Stand unbekannt", text, StringComparison.Ordinal);
        Assert.Contains("Antworten", text, StringComparison.Ordinal);
        Assert.Equal(hash, DbHash(stats));
        AssertOnlyAllowedFiles(stats);
        Assert.Equal("", await server.StdErrAsync());
    }
    /// <summary>Ein laufender Server: stdout roh in einen Puffer, stderr als UTF-8-Text.</summary>
    private sealed class Server : IDisposable
    {
        private readonly Process _process;
        private readonly MemoryStream _out = new();
        private readonly Lock _lock = new();
        private readonly Task _pump;
        private readonly Task<string> _err;

        private Server(Process process)
        {
            _process = process;
            _pump = Task.Run(async () =>
            {
                var buffer = new byte[4096];
                var stdout = process.StandardOutput.BaseStream;
                int n;
                while ((n = await stdout.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                    lock (_lock) _out.Write(buffer, 0, n);
            });
            _err = process.StandardError.ReadToEndAsync();
        }

        public static Server Start(string exe, params string[] args)
        {
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = Path.GetTempPath(),
            };
            foreach (var a in args) info.ArgumentList.Add(a);
            return new Server(Process.Start(info) ?? throw new InvalidOperationException("cockpit-mcp.exe startete nicht."));
        }

        public byte[] Output
        {
            get { lock (_lock) return _out.ToArray(); }
        }

        public void Send(string line)
        {
            var stdin = _process.StandardInput.BaseStream;
            stdin.Write(StrictUtf8.GetBytes(line + "\n"));
            stdin.Flush();
        }

        public void CloseInput() => _process.StandardInput.Close();

        /// <summary>Wartet, bis stdout <paramref name="count"/> Zeilenenden trägt (höchstens 30 s).</summary>
        public async Task WaitForLinesAsync(int count)
        {
            var watch = Stopwatch.StartNew();
            while (Output.Count(b => b == (byte)'\n') < count)
            {
                if (watch.Elapsed > Wait) Assert.Fail($"Nach {Wait} erst {Output.Count(b => b == (byte)'\n')} von {count} Antworten.");
                await Task.Delay(20);
            }
        }

        public async Task<int> WaitForExitAsync()
        {
            using var cts = new CancellationTokenSource(Wait);
            await _process.WaitForExitAsync(cts.Token);
            await _pump.WaitAsync(cts.Token);
            return _process.ExitCode;
        }

        public Task<string> StdErrAsync() => _err.WaitAsync(Wait);

        public void Dispose()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit(5000);
                }
            }
            catch (InvalidOperationException) { }
            _process.Dispose();
        }
    }
}

/// <summary>Übersprungen ohne <c>COCKPIT_MCP_PUBLISHED_EXE</c> (Pfad der veröffentlichten cockpit-mcp.exe).</summary>
public sealed class PublishedExeFactAttribute : FactAttribute
{
    public PublishedExeFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(McpExeTests.PublishedExeVariable)))
            Skip = $"Nur mit {McpExeTests.PublishedExeVariable}=<Pfad der veröffentlichten cockpit-mcp.exe> (Task 12).";
    }
}
