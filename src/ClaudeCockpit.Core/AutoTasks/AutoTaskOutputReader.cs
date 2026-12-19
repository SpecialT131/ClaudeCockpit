// AutoTaskOutputReader.cs – Ausgabe eines Laufs lesen (output.jsonl aus claude -p --output-format stream-json --verbose)
// Stand: 2026-12-18
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Eine Ablehnung eines Werkzeugs; <paramref name="Detail"/> = Host einer URL bzw. erstes Wort des Befehls,
/// soweit <c>tool_input</c> ihn trägt. <paramref name="Command"/> = der ganze Befehl aus
/// <c>tool_input.command</c>, unverändert, aber höchstens <c>AutoTaskCommandParser.MaxCommandChars</c> Zeichen und „…“ (länger →
/// gilt er in der Zerlegung als nicht zerlegbar); <paramref name="CommandTruncated"/> = der Leser hat den Befehl gekürzt; null ohne Befehl (Meldungen system/permission_denied, ältere Läufe).</summary>
public sealed record AutoTaskDenial(string Tool, string? Detail, string? Command = null, bool CommandTruncated = false,
    string? Reason = null, string? ReasonType = null);

/// <summary>Ein MCP-Server aus <c>system/init</c> mit Claudes Status (z. B. <c>connected</c>, <c>needs-auth</c>).</summary>
public sealed record AutoTaskMcpServer(string Name, string Status);

/// <summary>Was ein Lauf ergeben hat (Regeln im Kopf von <c>AutoTaskOutputReader.cs</c>).</summary>
public sealed record AutoTaskOutcome(
    AutoTaskRunState State,
    string? Summary,
    string? ResultText,
    string? ErrorText,
    string? Subtype,
    string? SessionId,
    decimal? CostUsd,
    long? DurationMs,
    string? Model,
    string? PermissionMode,
    IReadOnlyList<AutoTaskDenial> Denials,
    IReadOnlyList<AutoTaskMcpServer> McpServers,
    string? LastTool)
{
    /// <summary>true, wenn die Ausgabe eine (vollständige) Ergebnisnachricht hat – dann gilt sie auch nach „Stoppen“ oder
    /// dem Zeitlimit.</summary>
    public bool HasResult { get; init; }
}

public static partial class AutoTaskOutputReader
{
    /// <summary>Längere Zeilen verwirft der Leser (Zeichen ohne „\n“).</summary>
    public const int MaxLineChars = 4 * 1024 * 1024;

    /// <summary>Höchstlänge der Kurzfassung samt „…“ (Global Constraints).</summary>
    public const int SummaryMax = 120;

    /// <summary>Höchstlänge von Ergebnis- und Fehlertext; darüber gekürzt + „…“.</summary>
    public const int ResultTextMax = 200_000;

    /// <summary>LastTool liest höchstens so viele Bytes vom Ende.</summary>
    public const int TailBytes = 64 * 1024;

    internal const int NameMax = 200;
    internal const int MaxDenials = 100;
    internal const int MaxMcpServers = 500;

    /// <summary>Höchstlänge von <see cref="StderrHead"/>.</summary>
    public const int StderrHeadMax = 2000;

    /// <summary>Höchstlänge der Begründung einer Ablehnung (<c>decision_reason</c>) samt „…“.</summary>
    public const int ReasonMax = 300;

    private const int StderrReadBytes = 4 * StderrHeadMax + 192;   // genug für 2000 Zeichen und ihren Umbruch am Ende

    /// <summary>Anfang von <c>stderr.log</c> für das Detail eines Laufs ohne Ergebnis: UTF-8 mit
    /// Ersatzzeichen, Steuerzeichen außer „\n“ als Leerzeichen, getrimmt, höchstens <see cref="StderrHeadMax"/> Zeichen plus
    /// „…“. Liest nur den Anfang der Datei. Fehlt die Datei, ist sie leer oder unlesbar: null. Claudes Daten – nie ins
    /// Protokoll. Wirft nie (außer bei null).</summary>
    public static string? StderrHead(string stderrPath)
    {
        ArgumentNullException.ThrowIfNull(stderrPath);
        byte[] buffer;
        int length;
        try
        {
            using var stream = new FileStream(stderrPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            buffer = new byte[StderrReadBytes];
            length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        }
        catch (Exception e) when (IsFileError(e))
        {
            return null;
        }
        var text = Utf8.GetString(buffer, 0, length);
        var cleaned = string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = char.IsControl(source[i]) && source[i] != '\n' ? ' ' : source[i];
        }).Trim();
        return cleaned.Length == 0 ? null : TextUtil.Truncate(cleaned, StderrHeadMax, "…");
    }

    private const int ChunkChars = 64 * 1024;
    private const int FirstLineScan = 2048;
    private const string UserPrefix = "{\"type\":\"user\"";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>Ergebnis des Laufs aus <paramref name="outputPath"/>; <paramref name="exitCode"/> null = Prozess fremd
    /// verschwunden. Wirft nie (außer bei null).</summary>
    public static AutoTaskOutcome Read(string outputPath, int? exitCode)
    {
        ArgumentNullException.ThrowIfNull(outputPath);
        var scan = new Scan();
        try
        {
            using var stream = new FileStream(outputPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                4096, FileOptions.SequentialScan);
            using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: false);
            ReadLines(reader, scan.Line);
        }
        catch (Exception e) when (IsFileError(e))
        {
            // Fehlt die Datei oder bricht das Lesen ab, gilt das bis dahin Gelesene.
        }
        return scan.Outcome(exitCode);
    }

    /// <summary>Höchstzahl Bytes vom Anfang der Datei, die <see cref="InitSessionId"/> liest.</summary>
    public const int HeadBytes = 64 * 1024;

    /// <summary>Kennung der Sitzung aus der ersten Zeile <c>system/init</c> in den ersten <see cref="HeadBytes"/> Bytes: nur
    /// vollständige Zeilen (mit Zeilenende), nur in der Form einer GUID (<c>HandoffArguments.IsSessionId</c>), sonst null. Fehlt die
    /// Datei oder ist sie nicht lesbar: null. Wirft nie (außer bei null).</summary>
    public static string? InitSessionId(string outputPath)
    {
        ArgumentNullException.ThrowIfNull(outputPath);
        byte[] head;
        int length;
        try
        {
            using var stream = new FileStream(outputPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            head = new byte[HeadBytes];
            length = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        }
        catch (Exception e) when (IsFileError(e))
        {
            return null;
        }

        ReadOnlySpan<byte> span = head.AsSpan(0, length);
        var lastNl = span.LastIndexOf((byte)'\n');   // nur ganze Zeilen; der Rest ist angeschnitten oder wird noch geschrieben
        if (lastNl < 0) return null;
        span = span[..lastNl];
        while (!span.IsEmpty)
        {
            var nl = span.IndexOf((byte)'\n');
            var line = nl < 0 ? span : span[..nl];
            span = nl < 0 ? [] : span[(nl + 1)..];
            if (line.IndexOf("\"init\""u8) < 0) continue;
            try
            {
                using var doc = JsonDocument.Parse(Utf8.GetString(line).TrimStart('﻿'));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || Str(root, "type") != "system" || Str(root, "subtype") != "init") continue;
                return Str(root, "session_id") is { } id && ClaudeCockpit.Core.Launch.HandoffArguments.IsSessionId(id) ? id : null;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
            {
                // kaputte Zeile: übergehen
            }
        }
        return null;
    }

    /// <summary>Name des letzten Werkzeugs (letzte vollständige <c>assistant</c>-Zeile mit <c>tool_use</c>) in den letzten
    /// <see cref="TailBytes"/> Bytes; sonst null. Für die Anzeige während des Laufs; wirft nie (außer bei null).</summary>
    public static string? LastTool(string outputPath)
    {
        ArgumentNullException.ThrowIfNull(outputPath);
        byte[] tail;
        int length;
        bool fromStart;
        try
        {
            using var stream = new FileStream(outputPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var size = stream.Length;
            var start = Math.Max(0, size - TailBytes);
            stream.Seek(start, SeekOrigin.Begin);
            tail = new byte[(int)(size - start)];
            length = stream.ReadAtLeast(tail, tail.Length, throwOnEndOfStream: false);
            fromStart = start == 0;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return null;
        }

        ReadOnlySpan<byte> span = tail.AsSpan(0, length);
        if (!fromStart)
        {
            var firstNl = span.IndexOf((byte)'\n');   // die erste Zeile ist angeschnitten
            if (firstNl < 0) return null;
            span = span[(firstNl + 1)..];
        }
        var lastNl = span.LastIndexOf((byte)'\n');     // nur ganze Zeilen; dahinter wird noch geschrieben
        if (lastNl < 0) return null;
        span = span[..lastNl];
        while (true)
        {
            var nl = span.LastIndexOf((byte)'\n');
            var line = span[(nl + 1)..];
            if (line.IndexOf("\"tool_use\""u8) >= 0 && ToolOfLine(Utf8.GetString(line).TrimStart('﻿')) is { } tool) return tool;
            if (nl < 0) return null;
            span = span[..nl];
        }
    }

    /// <summary>Werkzeugname aus einer <c>assistant</c>-Zeile oder null.</summary>
    private static string? ToolOfLine(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            return root.ValueKind == JsonValueKind.Object && Str(root, "type") == "assistant" ? ToolOfAssistant(root) : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Name des letzten <c>tool_use</c> in <c>message.content</c> oder null.</summary>
    private static string? ToolOfAssistant(JsonElement root)
    {
        if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return null;
        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return null;
        string? last = null;
        foreach (var item in content.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && Str(item, "type") == "tool_use" && CleanName(Str(item, "name")) is { } name)
                last = name;
        }
        return last;
    }

    /// <summary>Ganze Zeilen (mit „\n“ am Ende, ohne „\r“) bis <see cref="MaxLineChars"/> Zeichen an
    /// <paramref name="onLine"/>; längere verwirft es, ohne sie zu sammeln; der Rest ohne „\n“ zählt nicht.</summary>
    private static void ReadLines(TextReader reader, Action<string> onLine)
    {
        var buffer = new char[ChunkChars];
        var line = new StringBuilder();
        var skipping = false;
        var first = true;
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            var start = 0;
            if (first)
            {
                first = false;
                if (buffer[0] == '﻿') start = 1;
            }
            while (start < read)
            {
                var nl = Array.IndexOf(buffer, '\n', start, read - start);
                var end = nl < 0 ? read : nl;
                if (!skipping)
                {
                    if (line.Length + (end - start) > MaxLineChars)
                    {
                        skipping = true;
                        line.Clear();
                    }
                    else
                    {
                        line.Append(buffer, start, end - start);
                    }
                }
                if (nl < 0) break;
                if (!skipping)
                {
                    var length = line.Length > 0 && line[^1] == '\r' ? line.Length - 1 : line.Length;
                    if (length > 0) onLine(line.ToString(0, length));
                }
                line.Clear();
                skipping = false;
                start = nl + 1;
            }
        }
    }

    private static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException;

    /// <summary>Wert einer Eigenschaft, wenn sie ein Text ist; sonst null.</summary>
    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Eine Zeile ohne Steuerzeichen, höchstens <see cref="NameMax"/> Zeichen; leer → null.</summary>
    private static string? CleanName(string? text) =>
        TextUtil.CleanLine(text, NameMax) is { Length: > 0 } clean ? clean : null;

    /// <summary>Kurzfassung: erste nicht leere Zeile, Steuerzeichen als Leerzeichen, geglättet, höchstens
    /// <see cref="SummaryMax"/> Zeichen samt „…“; nichts → null.</summary>
    internal static string? Summarize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var rest = text.AsSpan();
        while (true)
        {
            var nl = rest.IndexOf('\n');
            var line = (nl < 0 ? rest : rest[..nl]).Trim();
            if (!line.IsEmpty)
            {
                if (line.Length > FirstLineScan) line = line[..FirstLineScan];
                var chars = line.ToArray();
                for (var i = 0; i < chars.Length; i++)
                {
                    if (char.IsControl(chars[i])) chars[i] = ' ';
                }
                return TextUtil.Clip(new string(chars), SummaryMax) is { Length: > 0 } summary ? summary : null;
            }
            if (nl < 0) return null;
            rest = rest[(nl + 1)..];
        }
    }

    /// <summary>Höchstens <see cref="ResultTextMax"/> Zeichen + „…“, sonst unverändert.</summary>
    private static string? Cut(string? text) =>
        text is null ? null : TextUtil.Truncate(text, ResultTextMax, "…");

    /// <summary>Host einer http(s)-URL, sonst null.</summary>
    internal static string? HostOf(string? url) =>
        url is not null && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            && CleanWord(uri.IdnHost) is { } host
            ? host
            : null;

    /// <summary>Erstes Wort (bis zum ersten Leerraum) ohne Steuerzeichen, höchstens <see cref="NameMax"/> Zeichen;
    /// sonst null.</summary>
    internal static string? FirstWord(string? text)
    {
        if (text is null) return null;
        var span = text.AsSpan().TrimStart();
        var end = 0;
        while (end < span.Length && !char.IsWhiteSpace(span[end])) end++;
        return CleanWord(span[..end].ToString());
    }

    private static string? CleanWord(string word) =>
        word.Length is > 0 and <= NameMax && !word.Any(char.IsControl) && !word.Any(char.IsWhiteSpace) ? word : null;

    /// <summary>Kennung einer Sitzung in der erwarteten Form, sonst null.</summary>
    private static string? SessionOrNull(string? id) => id is not null && SessionIdPattern().IsMatch(id) ? id : null;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SessionIdPattern();

    /// <summary>Werte der letzten Ergebnisnachricht (Rohwerte, gekürzt wird beim Zusammensetzen).</summary>
    private sealed record ResultInfo(
        string? Subtype,
        bool? IsError,
        string? Result,
        string? Errors,
        string? TerminalReason,
        string? SessionId,
        decimal? Cost,
        long? Duration,
        bool HasDenialList,
        int DenialCount,
        DenialList Denials,
        bool QuotaBefore);

    /// <summary>Zustand beim Lesen der Zeilen.</summary>
    internal sealed class Scan
    {
        /// <summary>Zahl der gehaltenen Ablehnungen aus den Meldungen (Tests; höchstens <see cref="MaxDenials"/>).</summary>
        internal int LiveDenialsHeld => _liveDenials.Count;
        /// <summary>Zahl der gehaltenen Zuordnungen Kennung → Begründung (Tests; höchstens <see cref="MaxDenials"/>).</summary>
        internal int ReasonsHeld => _reasons.Count;

        private string? _model;
        private string? _permissionMode;
        private string? _initSessionId;
        private List<AutoTaskMcpServer>? _mcpServers;
        private readonly DenialList _liveDenials = new();
        private readonly Dictionary<string, (string? Type, string? Reason)> _reasons = new(StringComparer.Ordinal);
        private bool _quotaSignal;
        private ResultInfo? _result;
        private string? _lastTool;

        public void Line(string line)
        {
            if (line.StartsWith(UserPrefix, StringComparison.Ordinal)) return;
            try
            {
                using var doc = JsonDocument.Parse(line);
                Apply(doc.RootElement);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
            {
                // Kaputte Zeile oder ein Wert, den System.Text.Json nicht liefern kann (z. B. "\ud800"): übergehen.
            }
        }

        private void Apply(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object) return;
            switch (Str(root, "type"))
            {
                case "system":
                    ApplySystem(root);
                    break;
                case "assistant":
                    if (ToolOfAssistant(root) is { } tool) _lastTool = tool;
                    break;
                case "rate_limit_event":
                    if (root.TryGetProperty("rate_limit_info", out var info) && info.ValueKind == JsonValueKind.Object
                        && Str(info, "status") is { Length: > 0 } status && status is not ("allowed" or "allowed_warning"))
                        _quotaSignal = true;
                    break;
                case "result":
                    _result = ReadResult(root);
                    _quotaSignal = false; // Zeichen gelten nur bis zur nächsten Ergebnisnachricht
                    break;
            }
        }

        private void ApplySystem(JsonElement root)
        {
            switch (Str(root, "subtype"))
            {
                case "init":
                    var model = CleanName(Str(root, "model"));
                    var mode = CleanName(Str(root, "permissionMode"));
                    var session = SessionOrNull(Str(root, "session_id"));
                    var servers = McpServers(root);
                    _model = model ?? _model;
                    _permissionMode = mode ?? _permissionMode;
                    _initSessionId = session ?? _initSessionId;
                    _mcpServers = servers ?? _mcpServers;
                    break;
                case "permission_denied":
                    if (CleanName(Str(root, "tool_name")) is { } denied)
                    {
                        var type = CleanName(Str(root, "decision_reason_type"));
                        var reason = TextUtil.CleanLine(Str(root, "decision_reason"), ReasonMax) is { Length: > 0 } r ? r : null;
                        _liveDenials.Add(new AutoTaskDenial(denied, null, Reason: reason, ReasonType: type));
                        // Zuordnung nur mit Kennung und mindestens einem Wert; die erste je Kennung gilt, höchstens MaxDenials.
                        if (CleanName(Str(root, "tool_use_id")) is { } id && (type is not null || reason is not null)
                            && _reasons.Count < MaxDenials) _reasons.TryAdd(id, (type, reason));
                    }
                    break;
                case "api_retry":
                    if (Str(root, "error") == "rate_limit") _quotaSignal = true;
                    break;
            }
        }

        private static List<AutoTaskMcpServer>? McpServers(JsonElement init)
        {
            if (!init.TryGetProperty("mcp_servers", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            var servers = new List<AutoTaskMcpServer>();
            foreach (var item in list.EnumerateArray())
            {
                if (servers.Count >= MaxMcpServers) break;
                if (item.ValueKind != JsonValueKind.Object || CleanName(Str(item, "name")) is not { } name) continue;
                servers.Add(new AutoTaskMcpServer(name, CleanName(Str(item, "status")) ?? ""));
            }
            return servers;
        }

        private ResultInfo ReadResult(JsonElement root)
        {
            bool? isError = root.TryGetProperty("is_error", out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? flag.GetBoolean()
                : null;
            var hasList = root.TryGetProperty("permission_denials", out var list) && list.ValueKind == JsonValueKind.Array;
            var denials = new DenialList();
            var count = 0;
            if (hasList)
            {
                foreach (var item in list.EnumerateArray())
                {
                    count++;
                    if (Denial(item, _reasons) is { } denial) denials.Add(denial);
                }
            }
            return new ResultInfo(
                Str(root, "subtype"), isError, Str(root, "result"), Errors(root), Str(root, "terminal_reason"),
                Str(root, "session_id"), Cost(root), Duration(root), hasList, count, denials, _quotaSignal);
        }

        private static AutoTaskDenial? Denial(JsonElement item, Dictionary<string, (string? Type, string? Reason)> reasons)
        {
            if (item.ValueKind != JsonValueKind.Object || CleanName(Str(item, "tool_name")) is not { } tool) return null;
            string? detail = null, command = null;
            var truncated = false;
            if (item.TryGetProperty("tool_input", out var input) && input.ValueKind == JsonValueKind.Object)
            {
                command = CommandOf(Str(input, "command"), out truncated);
                detail = HostOf(Str(input, "url")) ?? FirstWord(Str(input, "command"));
            }
            // Begründung nur über die Kennung der Meldung; ohne Kennung oder Treffer keine (kein Raten).
            string? reasonText = null, reasonType = null;
            if (CleanName(Str(item, "tool_use_id")) is { } id && reasons.TryGetValue(id, out var found)) (reasonType, reasonText) = found;
            return new AutoTaskDenial(tool, detail, command, truncated, reasonText, reasonType);
        }

        /// <summary>Der Befehl unverändert, über <c>MaxCommandChars</c> Zeichen nur der Anfang mit „…“ (Länge höchstens
        /// <c>MaxCommandChars</c> + 1); leer → null.</summary>
        private static string? CommandOf(string? command, out bool truncated)
        {
            truncated = false;
            if (string.IsNullOrWhiteSpace(command)) return null;
            const int max = AutoTaskCommandParser.MaxCommandChars;
            if (command.Length <= max) return command;
            // Ein Ersatzpaar wird nicht durchgeschnitten: sein erstes Zeichen entfällt (Länge dann max).
            var cut = char.IsHighSurrogate(command[max - 1]) ? max - 1 : max;
            truncated = true;
            return command[..cut] + "…";
        }

        /// <summary><c>errors</c> als Zeilen (Liste von Texten oder ein Text); leer → null.</summary>
        private static string? Errors(JsonElement root)
        {
            if (!root.TryGetProperty("errors", out var errors)) return null;
            if (errors.ValueKind == JsonValueKind.String) return errors.GetString() is { Length: > 0 } single ? single : null;
            if (errors.ValueKind != JsonValueKind.Array) return null;
            var parts = new List<string>();
            foreach (var item in errors.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } text) parts.Add(text);
            }
            return parts.Count > 0 ? string.Join("\n", parts) : null;
        }

        private static decimal? Cost(JsonElement root)
        {
            if (!root.TryGetProperty("total_cost_usd", out var value) || value.ValueKind != JsonValueKind.Number) return null;
            if (value.TryGetDecimal(out var exact)) return exact >= 0 ? exact : null;
            return value.TryGetDouble(out var rough) && double.IsFinite(rough) && rough is >= 0 and <= 1e15 ? (decimal)rough : null;
        }

        private static long? Duration(JsonElement root)
        {
            if (!root.TryGetProperty("duration_ms", out var value) || value.ValueKind != JsonValueKind.Number) return null;
            if (value.TryGetInt64(out var exact)) return exact >= 0 ? exact : null;
            return value.TryGetDouble(out var rough) && double.IsFinite(rough) && rough is >= 0 and <= 1e15 ? (long)Math.Round(rough) : null;
        }

        public AutoTaskOutcome Outcome(int? exitCode)
        {
            IReadOnlyList<AutoTaskMcpServer> mcp = _mcpServers ?? [];
            if (_result is not { } r)
            {
                var missing = exitCode is { } code
                    ? TaskTexts.Current.EndedWithoutResult(code)
                    : null;
                return new AutoTaskOutcome(exitCode is null ? AutoTaskRunState.Aborted : AutoTaskRunState.Error,
                    Summarize(missing), null, missing, null, _initSessionId, null, null, _model, _permissionMode,
                    Distinct(_liveDenials), mcp, _lastTool);
            }

            var success = r.Subtype == "success";
            var isError = r.IsError ?? !success;
            var denialCount = r.HasDenialList ? r.DenialCount : _liveDenials.Count;
            var state = r.Subtype == "error_max_budget_usd" || r.TerminalReason == "budget_exhausted" ? AutoTaskRunState.BudgetLimit
                : isError && r.QuotaBefore ? AutoTaskRunState.QuotaExhausted
                : success && !isError ? (denialCount > 0 ? AutoTaskRunState.ToolDenied : AutoTaskRunState.Done)
                : AutoTaskRunState.Error;

            var subtype = CleanName(r.Subtype);
            var problem = r.Errors ?? (isError ? r.Result : null);
            var errorText = state switch
            {
                AutoTaskRunState.Done or AutoTaskRunState.ToolDenied => null,
                AutoTaskRunState.BudgetLimit => problem,
                _ when success => problem,
                _ => problem is null ? subtype ?? TaskTexts.Current.SubtypeMissing : $"{subtype ?? TaskTexts.Current.SubtypeMissing}: {problem}",
            };
            var resultText = isError ? null : r.Result;
            var summary = Summarize(state is AutoTaskRunState.Done or AutoTaskRunState.ToolDenied ? r.Result : errorText ?? r.Result);
            return new AutoTaskOutcome(state, summary, Cut(resultText), Cut(errorText), subtype,
                SessionOrNull(r.SessionId) ?? _initSessionId, r.Cost, r.Duration, _model, _permissionMode,
                Distinct(r.HasDenialList ? r.Denials : _liveDenials), mcp, _lastTool) { HasResult = true };
        }

        /// <summary>Gleiche Ablehnungen (Werkzeug, Detail, Befehl, Kürzungsmarke) nur einmal, in der ersten Reihenfolge, höchstens <see cref="MaxDenials"/> (das hält schon
        /// <see cref="DenialList"/>).</summary>
        private static AutoTaskDenial[] Distinct(DenialList denials) => denials.ToArray();
    }

    /// <summary>Ablehnungen ohne Doppel in der ersten Reihenfolge, höchstens <see cref="MaxDenials"/> –
    /// weitere werden nicht mehr gehalten (sonst wüchse die Liste mit der Ausgabe). Count zählt die gehaltenen; ob es
    /// Ablehnungen gab, sagt Count &gt; 0 weiter richtig.</summary>
    private sealed class DenialList
    {
        private readonly List<AutoTaskDenial> _items = [];
        private readonly Dictionary<AutoTaskDenial, int> _seen = [];

        public int Count => _items.Count;

        public void Add(AutoTaskDenial denial)
        {
            // Entdoppelt ohne Begründung: die erste bleibt, eine spätere füllt eine fehlende auf.
            var key = denial with { Reason = null, ReasonType = null };
            if (_seen.TryGetValue(key, out var index))
            {
                var held = _items[index];
                if (held.Reason is null && held.ReasonType is null && (denial.Reason is not null || denial.ReasonType is not null))
                    _items[index] = held with { Reason = denial.Reason, ReasonType = denial.ReasonType };
                return;
            }
            if (_items.Count >= MaxDenials) return;
            _seen[key] = _items.Count;
            _items.Add(denial);
        }

        public AutoTaskDenial[] ToArray() => [.. _items];
    }
}
