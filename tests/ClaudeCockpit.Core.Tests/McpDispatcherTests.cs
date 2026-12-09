// McpDispatcherTests.cs – JSON-RPC 2.0 des Servers „cockpit-aufgaben“: Handschlag 2025-11-25, Fehler, Werkzeuge
// Zweck: Der Dispatcher beantwortet eine Zeile mit genau einer Zeile oder gar nicht
//        (Benachrichtigung). server/discover → −32601 (Claude fällt auf initialize zurück, X1); initialize gibt die
//        angefragte Fassung zurück, wenn unterstützt, sonst 2025-11-25; tools/list mit readOnlyHint bzw.
//        _meta „anthropic/requiresUserInteraction“; ein Werkzeugfehler ist isError, kein Absturz, und das Protokoll nennt
//        nur den Typnamen. Keine Antwort enthält einen Zeilenumbruch. Werkzeuge hier als Fake (McpFakeTools).
// Stand: 2026-12-02
using System.Collections.Concurrent;
using System.Text.Json;
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpDispatcherTests
{
    private const string Instructions = "Anleitung für Claude: Aufgaben des Cockpits lesen und – mit Rückfrage – ändern.";
    private readonly McpFakeTools _tools = new();
    private readonly ConcurrentQueue<string> _log = new();

    private McpDispatcher Dispatcher() => new(_tools, new McpServerInfo("1.1.0", Instructions), _log.Enqueue);

    private static string Request(string id, string method, string? parameters = null) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"" + method + "\"" +
        (parameters is null ? "" : ",\"params\":" + parameters) + "}";

    private static string Call(string id, string tool, string? arguments = null) =>
        Request(id, "tools/call", "{\"name\":\"" + tool + "\"" + (arguments is null ? "" : ",\"arguments\":" + arguments) + "}");

    /// <summary>Fragt und prüft die Form jeder Antwort: eine Zeile ohne \n und \r, gültiges JSON, jsonrpc 2.0.</summary>
    private async Task<JsonElement> Ask(string line)
    {
        var answer = await Dispatcher().HandleAsync(line, CancellationToken.None);
        Assert.NotNull(answer);
        return Parse(answer);
    }

    internal static JsonElement Parse(string answer)
    {
        Assert.DoesNotContain('\n', answer);
        Assert.DoesNotContain('\r', answer);
        using var doc = JsonDocument.Parse(answer);
        var root = doc.RootElement.Clone();
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
        return root;
    }

    internal static int ErrorCode(JsonElement answer)
    {
        Assert.False(answer.TryGetProperty("result", out _));
        return answer.GetProperty("error").GetProperty("code").GetInt32();
    }

    private static void AssertIdNull(JsonElement answer)
    {
        Assert.True(answer.TryGetProperty("id", out var id), "id fehlt");
        Assert.Equal(JsonValueKind.Null, id.ValueKind);
    }

    [Fact]
    public async Task Discover_ist_unbekannt()
    {
        var answer = await Ask(Request("1", "server/discover", "{}"));
        Assert.Equal(-32601, ErrorCode(answer));
        Assert.Equal(1, answer.GetProperty("id").GetInt32());
        Assert.False(string.IsNullOrEmpty(answer.GetProperty("error").GetProperty("message").GetString()));
    }

    [Fact]
    public async Task Initialize_nennt_den_Namen_aus_McpServerInfo()
    {
        var statistik = new McpDispatcher(_tools, new McpServerInfo("1.1.0", Instructions) { Name = McpProtocol.StatsServerName }, _log.Enqueue);
        var line = await statistik.HandleAsync(Request("0", "initialize", "{\"protocolVersion\":\"2025-11-25\"}"), CancellationToken.None);
        var name = Parse(line!).GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString();
        Assert.Equal("cockpit-statistik", name);
        Assert.Equal("cockpit-statistik", McpProtocol.StatsServerName);
        Assert.Equal("cockpit-aufgaben", new McpServerInfo("1", "").Name);
    }

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-03-26")]
    [InlineData("2025-11-25")]
    public async Task Initialize_mit_unterstuetzter_Fassung(string version)
    {
        var answer = await Ask(Request("0", "initialize",
            "{\"protocolVersion\":\"" + version + "\",\"capabilities\":{\"roots\":{\"listChanged\":true}," +
            "\"elicitation\":{\"form\":{},\"url\":{}}},\"clientInfo\":{\"name\":\"claude-code\",\"version\":\"2.1.327\"}}"));
        Assert.Equal(0, answer.GetProperty("id").GetInt32());
        var result = answer.GetProperty("result");
        Assert.Equal(version, result.GetProperty("protocolVersion").GetString());
        Assert.Equal("{\"tools\":{}}", result.GetProperty("capabilities").GetRawText());
        var server = result.GetProperty("serverInfo");
        Assert.Equal("cockpit-aufgaben", server.GetProperty("name").GetString());
        Assert.Equal("1.1.0", server.GetProperty("version").GetString());
        Assert.Equal(Instructions, result.GetProperty("instructions").GetString());
        Assert.Contains(_log, l => l.Contains(version, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\"protocolVersion\":\"2026-07-28\",\"capabilities\":{}}")]
    [InlineData("{\"protocolVersion\":\"2024-11-05\"}")]
    [InlineData("{\"protocolVersion\":\"\"}")]
    [InlineData("{\"protocolVersion\":20251125}")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData(null)]
    public async Task Initialize_mit_neuer_Fassung_antwortet_2025_11_25(string? parameters)
    {
        var answer = await Ask(Request("1", "initialize", parameters));
        var result = answer.GetProperty("result");
        Assert.Equal("2025-11-25", result.GetProperty("protocolVersion").GetString());
        Assert.Equal("{\"tools\":{}}", result.GetProperty("capabilities").GetRawText());
    }

    [Theory]
    [InlineData("notifications/initialized")]
    [InlineData("notifications/cancelled")]
    [InlineData("notifications/neu")]
    [InlineData("ping")]
    [InlineData("tools/call")]
    public async Task Benachrichtigungen_ohne_Antwort(string method)
    {
        var line = "{\"jsonrpc\":\"2.0\",\"method\":\"" + method + "\",\"params\":{\"requestId\":3,\"name\":\"aendern\"}}";
        Assert.Null(await Dispatcher().HandleAsync(line, CancellationToken.None));
        Assert.Equal(0, _tools.Calls);   // auch ein tools/call ohne id ruft nichts auf
    }

    [Fact]
    public async Task Ping_leeres_Ergebnis()
    {
        var answer = await Ask(Request("3", "ping"));
        Assert.Equal(3, answer.GetProperty("id").GetInt32());
        Assert.Equal("{}", answer.GetProperty("result").GetRawText());
        Assert.False(answer.TryGetProperty("error", out _));
    }

    [Theory]
    [InlineData("\"a-1\"")]
    [InlineData("7")]
    [InlineData("0")]
    [InlineData("-12")]
    [InlineData("9007199254740993")]
    [InlineData("\"ä😀 x\"")]
    [InlineData("\"\"")]
    public async Task Id_als_Text_und_Zahl_unveraendert(string id)
    {
        var answer = await Ask(Request(id, "ping"));
        Assert.Equal(id, answer.GetProperty("id").GetRawText());
        var error = await Ask(Request(id, "gibt/es/nicht"));
        Assert.Equal(id, error.GetProperty("id").GetRawText());
    }

    [Theory]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,")]
    [InlineData("nicht json")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"} x")]
    [InlineData("{\"a\":1}{\"b\":2}")]
    [InlineData("{'jsonrpc':'2.0','id':1,'method':'ping'}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"lesen\",\"arguments\":{\"\\ud83d\":\"x\"}}}")]   // einzelnes Surrogat im Schlüssel
    [InlineData(" ")]
    public async Task Kaputtes_JSON_ist_Parse_Error_mit_id_null(string line)
    {
        var answer = await Ask(line);
        Assert.Equal(-32700, ErrorCode(answer));
        AssertIdNull(answer);
    }

    [Fact]
    public async Task Doppelte_Schluessel_sind_Parse_Error()
    {
        // Sonst sähe eine Prüfung der Argumente einen anderen Wert als das Werkzeug.
        var answer = await Ask("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":" +
                               "{\"name\":\"lesen\",\"arguments\":{\"taskId\":\"a\",\"taskId\":\"b\"}}}");
        Assert.Equal(-32700, ErrorCode(answer));
        AssertIdNull(answer);
        Assert.Equal(0, _tools.Calls);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("3")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}]")]
    public async Task Liste_und_Wert_sind_Invalid_Request(string line)
    {
        var answer = await Ask(line);
        Assert.Equal(-32600, ErrorCode(answer));
        AssertIdNull(answer);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[1]")]
    public async Task Ungueltige_id_ist_Invalid_Request_mit_id_null(string id)
    {
        var answer = await Ask(Request(id, "ping"));
        Assert.Equal(-32600, ErrorCode(answer));
        AssertIdNull(answer);
    }

    [Theory]
    [InlineData("{\"id\":4,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"1.0\",\"id\":4,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":2.0,\"id\":4,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":5}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":4}")]
    [InlineData("{\"jsonrpc\":\"\\ud800\",\"id\":4,\"method\":\"ping\"}")]   // einzelnes Surrogat
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"\\ud800\"}")]
    public async Task Ohne_jsonrpc_2_0_oder_Methode_ist_Invalid_Request(string line)
    {
        var answer = await Ask(line);
        Assert.Equal(-32600, ErrorCode(answer));
        Assert.Equal(4, answer.GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":9,\"result\":{}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":9,\"error\":{\"code\":-32601,\"message\":\"x\"}}")]
    public async Task Antwort_des_Clients_wird_uebergangen(string line) =>
        Assert.Null(await Dispatcher().HandleAsync(line, CancellationToken.None));

    [Theory]
    [InlineData("resources/list")]
    [InlineData("prompts/list")]
    [InlineData("notifications/initialized")]
    public async Task Unbekannte_Methode_meldet_32601(string method)
    {
        var answer = await Ask(Request("5", method));
        Assert.Equal(-32601, ErrorCode(answer));
        Assert.Equal(5, answer.GetProperty("id").GetInt32());
        Assert.Contains(_log, l => l.Contains(method, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tools_list_mit_Hinweisen()
    {
        var answer = await Ask(Request("2", "tools/list", "{\"cursor\":\"x\"}"));
        var result = answer.GetProperty("result");
        Assert.False(result.TryGetProperty("nextCursor", out _));   // keine Seiten
        var tools = result.GetProperty("tools");
        Assert.Equal(2, tools.GetArrayLength());

        var read = tools[0];
        Assert.Equal("lesen", read.GetProperty("name").GetString());
        Assert.Equal("Aufgaben lesen", read.GetProperty("title").GetString());
        Assert.Equal("Liest die Aufgaben des Cockpits.", read.GetProperty("description").GetString());
        Assert.True(read.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.False(read.TryGetProperty("_meta", out _));
        using (var schema = JsonDocument.Parse(McpFakeTools.ReadSchema))
            Assert.True(JsonElement.DeepEquals(schema.RootElement, read.GetProperty("inputSchema")));

        var write = tools[1];
        Assert.Equal("aendern", write.GetProperty("name").GetString());
        Assert.Equal("Aufgabe ändern", write.GetProperty("title").GetString());
        Assert.True(write.GetProperty("_meta").GetProperty("anthropic/requiresUserInteraction").GetBoolean());
        Assert.False(write.TryGetProperty("annotations", out _));
        using (var schema = JsonDocument.Parse(McpFakeTools.WriteSchema))
            Assert.True(JsonElement.DeepEquals(schema.RootElement, write.GetProperty("inputSchema")));
    }

    [Fact]
    public async Task Werkzeugaufruf_reicht_Argumente_und_Ergebnis_durch()
    {
        string? seenName = null, seenArguments = null;
        _tools.Call = (name, arguments, _) =>
        {
            seenName = name;
            seenArguments = arguments.GetRawText();
            return Task.FromResult(new McpToolResult("Angelegt: „Grüße 😀“.", false));
        };
        var answer = await Ask(Call("\"c-1\"", "aendern", "{\"name\":\"Grüße 😀\",\"n\":3}"));
        Assert.Equal("aendern", seenName);
        using (var expected = JsonDocument.Parse("{\"name\":\"Grüße 😀\",\"n\":3}"))
        using (var seen = JsonDocument.Parse(seenArguments!))
            Assert.True(JsonElement.DeepEquals(expected.RootElement, seen.RootElement));
        var result = answer.GetProperty("result");
        Assert.False(result.GetProperty("isError").GetBoolean());
        var content = Assert.Single(result.GetProperty("content").EnumerateArray());
        Assert.Equal("text", content.GetProperty("type").GetString());
        Assert.Equal("Angelegt: „Grüße 😀“.", content.GetProperty("text").GetString());
        Assert.False(result.TryGetProperty("structuredContent", out _));

        // Ohne arguments (oder mit null) bekommt das Werkzeug ein leeres Objekt.
        await Ask(Call("2", "lesen"));
        Assert.Equal("{}", seenArguments);
        await Ask(Call("3", "lesen", "null"));
        Assert.Equal("{}", seenArguments);

        // Ergebnis mit isError wird durchgereicht.
        _tools.Call = (_, _, _) => Task.FromResult(new McpToolResult("Diese Aufgabe gibt es nicht.", true));
        var failed = (await Ask(Call("4", "lesen", "{}"))).GetProperty("result");
        Assert.True(failed.GetProperty("isError").GetBoolean());
        Assert.Equal("Diese Aufgabe gibt es nicht.", failed.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Theory]
    [InlineData("{\"name\":\"loeschen\",\"arguments\":{}}")]
    [InlineData("{\"name\":\"LESEN\",\"arguments\":{}}")]
    [InlineData("{\"arguments\":{}}")]
    [InlineData("{\"name\":5}")]
    [InlineData("{\"name\":\"lesen\",\"arguments\":[]}")]
    [InlineData("{\"name\":\"lesen\",\"arguments\":\"x\"}")]
    [InlineData("[]")]
    [InlineData(null)]
    public async Task Unbekanntes_Werkzeug_meldet_32602(string? parameters)
    {
        var answer = await Ask(Request("6", "tools/call", parameters));
        Assert.Equal(-32602, ErrorCode(answer));
        Assert.Equal(6, answer.GetProperty("id").GetInt32());
        Assert.Equal(0, _tools.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Werkzeugfehler_ist_isError_nicht_Absturz(bool synchronous)
    {
        _tools.Call = synchronous
            ? (_, _, _) => throw new InvalidOperationException("Geheimer Auftrag 4711")
            : async (_, _, _) =>
            {
                await Task.Yield();
                throw new InvalidOperationException("Geheimer Auftrag 4711");
            };
        var answer = await Ask(Call("8", "aendern", "{\"name\":\"Geheimname\"}"));
        var result = answer.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Equal(McpTexts.InternalError, result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Contains(_log, l => l.Contains("InvalidOperationException", StringComparison.Ordinal) &&
                                   l.Contains("aendern", StringComparison.Ordinal));
        Assert.DoesNotContain(_log, l => l.Contains("Geheim", StringComparison.Ordinal) || l.Contains("4711", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Antwort_enthaelt_keinen_Zeilenumbruch()
    {
        // kein \n, kein \r in der Zeile; nach dem Parsen derselbe Text (mit \n, \r\n, \u2028 und \u2029).
        const string text = "Zeile 1\nZeile 2\r\nZeile 3\u2028Absatz\u2029Ende – „ä“ 😀 \t Tab";
        _tools.Call = (_, _, _) => Task.FromResult(new McpToolResult(text, false));
        var answer = await Ask(Call("1", "lesen", "{\"taskId\":\"zeile\\nzwei\"}"));
        Assert.Equal(text, answer.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());

        // Auch Instructions mit Umbruch und ein Schema über mehrere Zeilen (McpFakeTools.ReadSchema) bleiben eine Zeile.
        var dispatcher = new McpDispatcher(_tools, new McpServerInfo("1.1.0", "Erste Zeile\nZweite Zeile\r\n"), _log.Enqueue);
        var init = Parse((await dispatcher.HandleAsync(Request("2", "initialize", "{}"), CancellationToken.None))!);
        Assert.Equal("Erste Zeile\nZweite Zeile\r\n", init.GetProperty("result").GetProperty("instructions").GetString());
        Parse((await dispatcher.HandleAsync(Request("3", "tools/list"), CancellationToken.None))!);
    }

    [Fact]
    public async Task Abbruch_waehrend_des_Werkzeugs_gibt_keine_Antwort()
    {
        using var cts = new CancellationTokenSource();
        _tools.Call = async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new McpToolResult("nie", false);
        };
        var pending = Dispatcher().HandleAsync(Call("1", "lesen"), cts.Token);
        await cts.CancelAsync();
        Assert.Null(await pending.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Zeilenproblem_ist_Parse_Error_mit_id_null()
    {
        var dispatcher = Dispatcher();
        foreach (var problem in new[] { McpLineProblem.TooLong, McpLineProblem.NotUtf8 })
        {
            var answer = Parse(dispatcher.Problem(problem));
            Assert.Equal(-32700, ErrorCode(answer));
            AssertIdNull(answer);
        }
        Assert.Contains(_log, l => l.Contains("zu lang", StringComparison.Ordinal));
        Assert.Contains(_log, l => l.Contains("UTF-8", StringComparison.Ordinal));
        Assert.Throws<ArgumentOutOfRangeException>(() => dispatcher.Problem(McpLineProblem.None));
    }

    [Fact]
    public async Task Protokoll_nennt_keine_Inhalte()
    {
        await Ask(Request("1", "Geheimer Auftrag 😀"));
        await Ask(Call("2", "Geheimes Werkzeug"));
        await Ask("{\"Geheim\":\"Wert\"");
        await Ask(Request("3", "initialize", "{\"protocolVersion\":\"Geheime Fassung\"}"));
        await Ask(Call("4", "lesen", "{\"taskId\":\"Geheime Kennung\"}"));
        Assert.NotEmpty(_log);
        Assert.DoesNotContain(_log, l => l.Contains("Geheim", StringComparison.Ordinal) || l.Contains("😀", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Fehler_im_Protokoll_stoert_die_Antwort_nicht()
    {
        var dispatcher = new McpDispatcher(_tools, new McpServerInfo("1.1.0", Instructions), _ => throw new IOException("Platte voll"));
        var answer = Parse((await dispatcher.HandleAsync(Request("1", "gibt/es/nicht"), CancellationToken.None))!);
        Assert.Equal(-32601, ErrorCode(answer));
    }

    [Fact]
    public void Konstanten_wie_im_Plan()
    {
        Assert.Equal("cockpit-aufgaben", McpProtocol.ServerName);
        Assert.Equal("2025-11-25", McpProtocol.LatestVersion);
        Assert.Equal("mcp__cockpit-aufgaben__", McpProtocol.ToolPrefix);
        Assert.Equal("mcp__cockpit-aufgaben__.*", McpProtocol.HookMatcher);
        Assert.Equal(["2025-11-25", "2025-06-18", "2025-03-26"], McpProtocol.SupportedVersions);
        Assert.Equal((-32700, -32600, -32601, -32602),
            (McpProtocol.ParseError, McpProtocol.InvalidRequest, McpProtocol.MethodNotFound, McpProtocol.InvalidParams));
        Assert.False(string.IsNullOrWhiteSpace(McpTexts.InternalError));
    }

    [Theory]
    [InlineData("mcp__cockpit-aufgaben__list_tasks", true)]
    [InlineData("mcp__cockpit-aufgaben__create_task", true)]
    [InlineData("mcp__cockpit-aufgaben__", false)]
    [InlineData("MCP__cockpit-aufgaben__list_tasks", false)]
    [InlineData("mcp__Cockpit-Aufgaben__list_tasks", false)]
    [InlineData("mcp__cockpit-aufgaben-alt__list_tasks", false)]
    [InlineData("mcp__claude_ai_Claude_Docs__read", false)]
    [InlineData("Bash", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTasksTool_prueft_den_Praefix_ordinal(string? toolName, bool expected) =>
        Assert.Equal(expected, McpProtocol.IsTasksTool(toolName));
}

/// <summary>Werkzeuge als Fake: „lesen“ (lesend, Schema über mehrere Zeilen) und „aendern“ (ändernd).</summary>
internal sealed class McpFakeTools : IMcpTools
{
    // Absichtlich über mehrere Zeilen und mit \n in einer Beschreibung: Die Antwort muss trotzdem eine Zeile bleiben.
    public const string ReadSchema = """
        {
          "type": "object",
          "properties": {
            "taskId": { "type": "string", "description": "Kennung der Aufgabe – „8 Zeichen“\nzweite Zeile" }
          },
          "additionalProperties": false
        }
        """;

    public const string WriteSchema =
        """{"type":"object","properties":{"name":{"type":"string","maxLength":80}},"required":["name"],"additionalProperties":false}""";

    private int _calls;

    public IReadOnlyList<McpToolDefinition> Definitions { get; } =
    [
        new("lesen", "Aufgaben lesen", "Liest die Aufgaben des Cockpits.", ReadSchema, ReadOnly: true),
        new("aendern", "Aufgabe ändern", "Ändert eine Aufgabe – mit Rückfrage.", WriteSchema, ReadOnly: false),
    ];

    /// <summary>Verhalten eines Aufrufs; Vorgabe: „ok ‹name›“ ohne Fehler.</summary>
    public Func<string, JsonElement, CancellationToken, Task<McpToolResult>> Call { get; set; } =
        (name, _, _) => Task.FromResult(new McpToolResult("ok " + name, false));

    public int Calls => Volatile.Read(ref _calls);

    public Task<McpToolResult> CallAsync(string name, JsonElement arguments, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        return Call(name, arguments, ct);
    }
}
