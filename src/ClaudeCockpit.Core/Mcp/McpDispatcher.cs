// McpDispatcher.cs – eine Zeile JSON-RPC 2.0 des MCP-Servers „cockpit-aufgaben“ beantworten
// Zweck: Handschlag 2025-11-25 und die Methoden des Entwurfs 5.6 ohne SDK und ohne Reflexion: lesen
//        mit JsonDocument, schreiben mit Utf8JsonWriter. Die Werkzeuge selbst liefert IMcpTools.
// Stand: 2026-12-02
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Ein Werkzeug des Servers. <paramref name="InputSchema"/> ist ein fester JSON-Text (Objekt).</summary>
public sealed record McpToolDefinition(string Name, string Title, string Description, string InputSchema, bool ReadOnly);

/// <summary>Ergebnis eines Werkzeugs: ein Text für Claude, <paramref name="IsError"/> für einen Fehler des Aufrufs.</summary>
public sealed record McpToolResult(string Text, bool IsError);

/// <summary>Werkzeuge des Servers.</summary>
public interface IMcpTools
{
    IReadOnlyList<McpToolDefinition> Definitions { get; }

    /// <summary>Ruft ein Werkzeug aus <see cref="Definitions"/> auf. <paramref name="arguments"/> ist immer ein Objekt und
    /// gilt nur, bis die zurückgegebene Task fertig ist (bei Bedarf <c>Clone()</c>).</summary>
    Task<McpToolResult> CallAsync(string name, JsonElement arguments, CancellationToken ct);
}

/// <summary>Angaben für <c>initialize</c>: Version des Servers und die Anleitung für Claude.</summary>
public sealed record McpServerInfo(string Version, string Instructions)
{
    /// <summary>Name in <c>serverInfo.name</c>; Standard der Aufgaben-Server, der Statistik-Server setzt <see cref="McpProtocol.StatsServerName"/>.</summary>
    public string Name { get; init; } = McpProtocol.ServerName;
}

public sealed class McpDispatcher
{
    private const int InternalErrorCode = -32603;
    private const string JsonRpcVersion = "2.0";
    private const string ParseErrorText = "Parse error";
    private const string InvalidRequestText = "Invalid Request";
    private const string MethodNotFoundText = "Method not found";
    private const string InvalidParamsText = "Invalid params";
    private const string InternalErrorText = "Internal error";
    private const string UnreadableName = "(unlesbarer Name)";
    private const int MaxLoggedNameLength = 64;

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    private static readonly JsonDocumentOptions ReaderOptions = new()
    {
        AllowDuplicateProperties = false,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    private static readonly JsonElement EmptyArguments = CreateEmptyObject();

    private readonly IMcpTools _tools;
    private readonly McpServerInfo _info;
    private readonly Action<string> _log;

    public McpDispatcher(IMcpTools tools, McpServerInfo info, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(log);
        _tools = tools;
        _info = info;
        _log = log;
    }

    /// <summary>Beantwortet eine Zeile (ohne \n). null = keine Antwort (Benachrichtigung, Antwort des Clients, Abbruch).</summary>
    public async Task<string?> HandleAsync(string line, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line, ReaderOptions);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {   // InvalidOperationException: maskiertes einzelnes Surrogat in einem Schlüssel (Duplikatvergleich)
            Log("Zeile verworfen: kein gültiges JSON.");
            return Error(null, McpProtocol.ParseError, ParseErrorText);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                Log("Ungültige Anfrage: kein Objekt.");
                return Error(null, McpProtocol.InvalidRequest, InvalidRequestText);
            }

            var hasId = root.TryGetProperty("id", out var idElement);
            JsonElement? id = hasId && idElement.ValueKind is JsonValueKind.String or JsonValueKind.Number
                ? idElement
                : null;

            if (!root.TryGetProperty("method", out var methodElement))
            {
                if (root.TryGetProperty("result", out _) || root.TryGetProperty("error", out _))
                    return null;   // Antwort des Clients – der Server fragt nie, also übergehen
                Log("Ungültige Anfrage: method fehlt.");
                return Error(id, McpProtocol.InvalidRequest, InvalidRequestText);
            }
            if (methodElement.ValueKind != JsonValueKind.String)
            {
                Log("Ungültige Anfrage: method ist kein Text.");
                return Error(id, McpProtocol.InvalidRequest, InvalidRequestText);
            }
            if (!root.TryGetProperty("jsonrpc", out var version) || !IsVersion2(version))
            {
                Log("Ungültige Anfrage: jsonrpc ist nicht „2.0“.");
                return Error(id, McpProtocol.InvalidRequest, InvalidRequestText);
            }
            if (hasId && id is null)
            {
                Log("Ungültige Anfrage: id ist weder Text noch Zahl.");
                return Error(null, McpProtocol.InvalidRequest, InvalidRequestText);
            }
            if (id is not { } requestId)
                return null;   // Benachrichtigung (auch unbekannte und notifications/cancelled): keine Antwort

            string method;
            try
            {
                method = methodElement.GetString()!;
            }
            catch (InvalidOperationException)
            {   // maskiertes einzelnes Surrogat
                Log("Ungültige Anfrage: method ist kein gültiger Text.");
                return Error(requestId, McpProtocol.InvalidRequest, InvalidRequestText);
            }
            try
            {
                return await DispatchAsync(requestId, method, root, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return null;   // Server endet; niemand wartet mehr auf die Antwort
            }
            catch (Exception exception)
            {
                Log($"Methode {SafeName(method)}: interner Fehler ({exception.GetType().Name}).");
                return Error(requestId, InternalErrorCode, InternalErrorText);
            }
        }
    }

    private static bool IsVersion2(JsonElement version)
    {
        if (version.ValueKind != JsonValueKind.String)
            return false;
        try
        {
            return version.ValueEquals(JsonRpcVersion);
        }
        catch (InvalidOperationException)
        {   // maskiertes einzelnes Surrogat
            return false;
        }
    }

    /// <summary>Antwort auf eine Zeile, die der Leser nicht liefern konnte: Parse Error mit id null.</summary>
    public string Problem(McpLineProblem problem)
    {
        var reason = problem switch
        {
            McpLineProblem.TooLong => "Zeile verworfen: zu lang.",
            McpLineProblem.NotUtf8 => "Zeile verworfen: kein gültiges UTF-8.",
            _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Kein Problem der Zeile."),
        };
        Log(reason);
        return Error(null, McpProtocol.ParseError, ParseErrorText);
    }

    private async Task<string> DispatchAsync(JsonElement id, string method, JsonElement request, CancellationToken ct)
    {
        switch (method)
        {
            case "initialize":
                return Initialize(id, request);
            case "ping":
                return Result(id, static w =>
                {
                    w.WriteStartObject();
                    w.WriteEndObject();
                });
            case "tools/list":
                return ListTools(id);
            case "tools/call":
                return await CallToolAsync(id, request, ct).ConfigureAwait(false);
            default:
                Log($"Methode unbekannt: {SafeName(method)}.");
                return Error(id, McpProtocol.MethodNotFound, MethodNotFoundText);
        }
    }

    private string Initialize(JsonElement id, JsonElement request)
    {
        string? requested = null;
        if (request.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object &&
            parameters.TryGetProperty("protocolVersion", out var asked) && asked.ValueKind == JsonValueKind.String)
            requested = asked.GetString();

        var answered = LatestVersionFor(requested);
        Log(answered == requested
            ? $"Handschlag: Fassung {answered}."
            : $"Handschlag: Fassung {answered} (angefragt: {(LooksLikeVersion(requested) ? requested : "andere")}).");

        return Result(id, w =>
        {
            w.WriteStartObject();
            w.WriteString("protocolVersion", answered);
            w.WriteStartObject("capabilities");
            w.WriteStartObject("tools");
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteStartObject("serverInfo");
            w.WriteString("name", _info.Name);
            w.WriteString("version", _info.Version);
            w.WriteEndObject();
            if (!string.IsNullOrEmpty(_info.Instructions))
                w.WriteString("instructions", _info.Instructions);
            w.WriteEndObject();
        });
    }

    private static string LatestVersionFor(string? requested)
    {
        foreach (var version in McpProtocol.SupportedVersions)
        {
            if (string.Equals(version, requested, StringComparison.Ordinal))
                return version;
        }
        return McpProtocol.LatestVersion;
    }

    private string ListTools(JsonElement id)
    {
        var definitions = _tools.Definitions;
        return Result(id, w =>
        {
            w.WriteStartObject();
            w.WriteStartArray("tools");
            foreach (var tool in definitions)
            {
                w.WriteStartObject();
                w.WriteString("name", tool.Name);
                w.WriteString("title", tool.Title);
                w.WriteString("description", tool.Description);
                w.WritePropertyName("inputSchema");
                WriteSchema(w, tool);
                if (tool.ReadOnly)
                {
                    w.WriteStartObject("annotations");
                    w.WriteBoolean("readOnlyHint", true);
                    w.WriteEndObject();
                }
                else
                {
                    w.WriteStartObject("_meta");
                    w.WriteBoolean("anthropic/requiresUserInteraction", true);
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        });
    }

    /// <summary>Schreibt das feste Schema kompakt neu (gleicher Inhalt, nie ein Zeilenumbruch in der Antwort).</summary>
    private static void WriteSchema(Utf8JsonWriter writer, McpToolDefinition tool)
    {
        using var schema = JsonDocument.Parse(tool.InputSchema, ReaderOptions);
        if (schema.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"Das Schema von {tool.Name} ist kein JSON-Objekt.");
        schema.RootElement.WriteTo(writer);
    }

    private async Task<string> CallToolAsync(JsonElement id, JsonElement request, CancellationToken ct)
    {
        if (!request.TryGetProperty("params", out var parameters) || parameters.ValueKind != JsonValueKind.Object)
        {
            Log("tools/call: params fehlen.");
            return Error(id, McpProtocol.InvalidParams, InvalidParamsText);
        }
        if (!parameters.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
        {
            Log("tools/call: name fehlt.");
            return Error(id, McpProtocol.InvalidParams, InvalidParamsText);
        }
        var requestedName = nameElement.GetString()!;
        var tool = Find(requestedName);
        if (tool is null)
        {
            Log($"tools/call: Werkzeug unbekannt: {SafeName(requestedName)}.");
            return Error(id, McpProtocol.InvalidParams, "Unknown tool: " + requestedName);
        }

        var arguments = EmptyArguments;
        if (parameters.TryGetProperty("arguments", out var given) && given.ValueKind != JsonValueKind.Null)
        {
            if (given.ValueKind != JsonValueKind.Object)
            {
                Log($"tools/call {tool.Name}: arguments ist kein Objekt.");
                return Error(id, McpProtocol.InvalidParams, InvalidParamsText);
            }
            arguments = given;
        }

        McpToolResult? result;
        try
        {
            result = await _tools.CallAsync(tool.Name, arguments, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log($"Werkzeug {tool.Name}: Ausnahme {exception.GetType().Name}.");
            result = new McpToolResult(McpTexts.InternalError, true);
        }
        if (result is null)
        {
            Log($"Werkzeug {tool.Name}: kein Ergebnis.");
            result = new McpToolResult(McpTexts.InternalError, true);
        }

        var text = result.Text ?? "";
        var isError = result.IsError;
        return Result(id, w =>
        {
            w.WriteStartObject();
            w.WriteStartArray("content");
            w.WriteStartObject();
            w.WriteString("type", "text");
            w.WriteString("text", text);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteBoolean("isError", isError);
            w.WriteEndObject();
        });
    }

    private McpToolDefinition? Find(string name)
    {
        foreach (var tool in _tools.Definitions)
        {
            if (string.Equals(tool.Name, name, StringComparison.Ordinal))
                return tool;
        }
        return null;
    }

    private static string Result(JsonElement id, Action<Utf8JsonWriter> writeResult) =>
        Envelope(id, w =>
        {
            w.WritePropertyName("result");
            writeResult(w);
        });

    private static string Error(JsonElement? id, int code, string message) =>
        Envelope(id, w =>
        {
            w.WriteStartObject("error");
            w.WriteNumber("code", code);
            w.WriteString("message", message);
            w.WriteEndObject();
        });

    /// <summary>{"jsonrpc":"2.0","id":…, ‹Rest›} als eine Zeile ohne Umbruch.</summary>
    private static string Envelope(JsonElement? id, Action<Utf8JsonWriter> writeRest)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", JsonRpcVersion);
            writer.WritePropertyName("id");
            if (id is { } value)
                writer.WriteRawValue(JsonMarshal.GetRawUtf8Value(value));   // Zeichen für Zeichen wie angefragt
            else
                writer.WriteNullValue();
            writeRest(writer);
            writer.WriteEndObject();
        }
        var span = buffer.WrittenSpan;
        // Utf8JsonWriter ohne Einrückung maskiert \n und \r in Texten; die Prüfung sichert die Zeilenregel trotzdem ab.
        if (span.IndexOfAny((byte)'\n', (byte)'\r') >= 0)
            throw new InvalidOperationException("Antwort enthielte einen Zeilenumbruch.");
        return Encoding.UTF8.GetString(span);
    }

    private void Log(string text)
    {
        try
        {
            _log(text);
        }
        catch (Exception)
        {
            // Ein Fehler beim Protokollieren (Datei gesperrt, Platte voll) darf keine Antwort an Claude verhindern.
        }
    }

    /// <summary>Name für das Protokoll: nur Buchstaben, Ziffern und „/ _ . $ -“, höchstens 64 Zeichen.</summary>
    private static string SafeName(string name)
    {
        if (name.Length is 0 or > MaxLoggedNameLength)
            return UnreadableName;
        foreach (var c in name)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '.' or '$' or '-'))
                return UnreadableName;
        }
        return name;
    }

    /// <summary>Fassung im Format JJJJ-MM-TT (nur dann erscheint eine nicht unterstützte Anfrage im Protokoll).</summary>
    private static bool LooksLikeVersion(string? text)
    {
        if (text is not { Length: 10 })
            return false;
        for (var i = 0; i < text.Length; i++)
        {
            var ok = i is 4 or 7 ? text[i] == '-' : char.IsAsciiDigit(text[i]);
            if (!ok)
                return false;
        }
        return true;
    }

    private static JsonElement CreateEmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }
}
