// Program.cs – ClaudeTaskProbe: Ersatz für claude.exe in den Läufen automatischer Aufgaben
// Stand: 2026-12-02
using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ClaudeTaskProbe;

internal static class Program
{
    /// <summary>Antwort auf genau „--version“ (Kopf).</summary>
    internal const string VersionLine = "9.9.9 (Claude Code Prüfprogramm)";

    private static int Main(string[] args)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var folder = AppContext.BaseDirectory;
            var (modeLine, mode, modeError) = ModeFile.Read(Path.Combine(folder, "mode.txt"));

            int n;
            try
            {
                n = CallLog.Append(Path.Combine(folder, "calls.jsonl"), number => CallLog.Entry(number, modeLine, args));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Output.Error($"claude-task-probe: calls.jsonl nicht schreibbar ({ex.GetType().Name}).");
                return 4;
            }

            if (mode is not { } known)
            {
                Output.Error(modeError ?? $"claude-task-probe: unbekannter Modus in mode.txt: „{modeLine}“ " +
                                          "(erlaubt: ok, denied, denied-cd, budget, quota, error, slow:‹Sekunden 0–3600›, crash, " +
                                          "focus, focus:‹Sekunden 1–3600›, links, tlinks, tlinks:main).");
                return 2;
            }

            // genau „--version“ (PrerequisiteProbe der Zentrale, wenn das Prüfprogramm über claudePath
            // „Claude“ ist) antwortet sofort mit einer festen Versionszeile, gleich welcher bekannte Modus gilt.
            if (args is ["--version"])
            {
                new Output(Console.OpenStandardOutput()).Text(VersionLine);
                return 0;
            }

            if (args is [AgentsRun.Command, ..])
                return AgentsRun.Execute(args, known, Path.Combine(folder, AgentsRun.FileName), new Output(Console.OpenStandardOutput()));

            if (known.Kind == ModeKind.TerminalLinks)
                return new FocusRun(known.Seconds, Path.Combine(folder, FocusRun.FileName), new Output(Console.OpenStandardOutput()), new TerminalLinksLayout(known.Alt, Path.Combine(folder, FocusRun.MouseFileName))).Execute();

            if (known.Kind == ModeKind.Focus)
                return new FocusRun(known.Seconds, Path.Combine(folder, FocusRun.FileName), new Output(Console.OpenStandardOutput())).Execute();

            return new ProbeRun(n, new ClaudeArgs(args), known, new Output(Console.OpenStandardOutput()), clock).Execute();
        }
        catch (Exception ex)
        {
            Output.Error($"claude-task-probe: unerwarteter Fehler ({ex.GetType().Name}).");
            return 4;
        }
    }
}

/// <summary>Verhalten eines Laufs (Kopf der Datei).</summary>
internal enum ModeKind
{
    Ok,
    Slow,
    Denied,
    DeniedCd,
    Budget,
    Quota,
    Error,
    Crash,
    Focus,
    TerminalLinks,
    Links,
}

/// <summary>Modus mit Sekunden (Pause bei slow, Dauer bei focus).</summary>
internal readonly record struct ProbeMode(ModeKind Kind, int Seconds = 0, bool Alt = true)
{
    internal const int MaxSlowSeconds = 3600;

    /// <summary>Dauer von „focus“ ohne Angabe – so lange wie „slow:900“ im Rauchtest der Zentrale.</summary>
    internal const int DefaultFocusSeconds = 900;

    /// <summary>Modus aus der Zeile von mode.txt; null = unbekannt.</summary>
    internal static ProbeMode? Parse(string line)
    {
        var text = line.Trim().ToLowerInvariant();
        switch (text)
        {
            case "ok": return new ProbeMode(ModeKind.Ok);
            case "denied": return new ProbeMode(ModeKind.Denied);
            case "denied-cd": return new ProbeMode(ModeKind.DeniedCd);
            case "budget": return new ProbeMode(ModeKind.Budget);
            case "quota": return new ProbeMode(ModeKind.Quota);
            case "error": return new ProbeMode(ModeKind.Error);
            case "crash": return new ProbeMode(ModeKind.Crash);
            case "focus": return new ProbeMode(ModeKind.Focus, DefaultFocusSeconds);
            case "links": return new ProbeMode(ModeKind.Links);
            case "tlinks": return new ProbeMode(ModeKind.TerminalLinks, DefaultFocusSeconds);
            case "tlinks:main": return new ProbeMode(ModeKind.TerminalLinks, DefaultFocusSeconds, Alt: false);
        }
        const string slow = "slow:";
        if (text.StartsWith(slow, StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(slow.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds <= MaxSlowSeconds)
            return new ProbeMode(ModeKind.Slow, seconds);
        const string focus = "focus:";
        if (text.StartsWith(focus, StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(focus.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var duration)
            && duration is >= 1 and <= MaxSlowSeconds)
            return new ProbeMode(ModeKind.Focus, duration);
        return null;
    }
}

internal static class ModeFile
{
    private const int MaxBytes = 64 * 1024;
    private const int MaxShown = 200;

    /// <summary>Zeile für calls.jsonl, Modus (null = unbekannt) und ggf. die Meldung für stderr.</summary>
    internal static (string Line, ProbeMode? Mode, string? Error) Read(string path)
    {
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return ("(keine Datei)", new ProbeMode(ModeKind.Ok), null);
            if (info.Length > MaxBytes) return ("(nicht lesbar)", null, "claude-task-probe: mode.txt ist zu groß.");
            text = File.ReadAllText(path); // erkennt und überliest ein BOM
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ("(nicht lesbar)", null, $"claude-task-probe: mode.txt nicht lesbar ({ex.GetType().Name}).");
        }

        var line = text.Split('\n')
            .Select(l => l.Trim().Trim('﻿').Trim())
            .FirstOrDefault(l => l.Length > 0);
        if (line is null) return ("(leer)", new ProbeMode(ModeKind.Ok), null);
        return (line.Length > MaxShown ? line[..MaxShown] : line, ProbeMode.Parse(line), null);
    }
}

/// <summary>Die Schalter, die das Prüfprogramm auswertet (letztes Vorkommen gilt; „--name wert“ und „--name=wert“).</summary>
internal sealed class ClaudeArgs(string[] args)
{
    internal string? Model => Value("--model");

    internal string? Effort => Value("--effort");

    internal string? PermissionMode => Value("--permission-mode");

    internal string? MaxBudgetUsd => Value("--max-budget-usd");

    /// <summary>Alle Regeln aus --allowedTools bzw. --allowed-tools, am Komma getrennt.</summary>
    internal IReadOnlyList<string> AllowedTools =>
        Values("--allowedTools").Concat(Values("--allowed-tools"))
            .SelectMany(v => v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .ToArray();

    private string? Value(string name) => Values(name).LastOrDefault();

    private IEnumerable<string> Values(string name)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == name && i + 1 < args.Length)
                yield return args[++i];
            else if (args[i].StartsWith(name + "=", StringComparison.Ordinal))
                yield return args[i][(name.Length + 1)..];
        }
    }
}

/// <summary>calls.jsonl: eine Zeile je Aufruf unter exklusiver Sperre.</summary>
internal static class CallLog
{
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(10);
    private const long MaxBytes = 16 * 1024 * 1024;

    /// <summary>Hängt die Zeile <paramref name="entry"/>(n) an und liefert n (1 = erste Zeile der Datei).</summary>
    internal static int Append(string path, Func<int, byte[]> entry)
    {
        using var file = OpenLocked(path);
        if (file.Length > MaxBytes) throw new IOException("calls.jsonl ist zu groß.");
        var existing = new byte[file.Length];
        file.ReadExactly(existing);
        var unfinished = existing.Length > 0 && existing[^1] != (byte)'\n';
        var n = existing.AsSpan().Count((byte)'\n') + (unfinished ? 1 : 0) + 1;

        file.Seek(0, SeekOrigin.End);
        if (unfinished) file.WriteByte((byte)'\n');
        file.Write(entry(n));
        file.WriteByte((byte)'\n');
        file.Flush(flushToDisk: true);
        return n;
    }

    internal static byte[] Entry(int n, string modeLine, string[] args)
    {
        return Output.Json(w =>
        {
            w.WriteNumber("n", n);
            w.WriteString("time", DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture));
            w.WriteNumber("pid", Environment.ProcessId);
            w.WriteString("mode", modeLine);
            w.WriteString("sessionId", ProbeRun.SessionId(n));
            w.WriteStartArray("args");
            foreach (var arg in args) w.WriteStringValue(arg);
            w.WriteEndArray();
            w.WriteString("cwd", Environment.CurrentDirectory);
            WriteOrNull(w, "priority", Priority());
            WriteOrNull(w, "CLAUDE_CODE_DISABLE_CRON", Environment.GetEnvironmentVariable("CLAUDE_CODE_DISABLE_CRON"));
            WriteOrNull(w, "CLAUDE_COCKPIT", Environment.GetEnvironmentVariable("CLAUDE_COCKPIT"));
            w.WriteBoolean("WT_SESSION", Environment.GetEnvironmentVariable("WT_SESSION") is not null);
        });
    }

    private static FileStream OpenLocked(string path)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (clock.Elapsed < LockWait)
            {
                Thread.Sleep(Random.Shared.Next(5, 30));
            }
        }
    }

    private static string? Priority()
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            return self.PriorityClass.ToString();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private static void WriteOrNull(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null) w.WriteNull(name);
        else w.WriteString(name, value);
    }
}

/// <summary>stdout (eine JSON-Zeile je Nachricht, sofort geschrieben) und stderr.</summary>
internal sealed class Output(Stream stdout)
{
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static byte[] Json(Action<Utf8JsonWriter> body)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, Options))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    internal void Line(Action<Utf8JsonWriter> body)
    {
        stdout.Write(Json(body));
        stdout.WriteByte((byte)'\n');
        stdout.Flush();
    }

    /// <summary>Text unverändert als UTF-8 mit „\n“ am Ende (agents --json).</summary>
    internal void Text(string text)
    {
        stdout.Write(Encoding.UTF8.GetBytes(text));
        stdout.WriteByte((byte)'\n');
        stdout.Flush();
    }

    /// <summary>Text unverändert als UTF-8 ohne Zeilenende (Steuerfolgen im Modus focus).</summary>
    internal void Raw(string text)
    {
        stdout.Write(Encoding.UTF8.GetBytes(text));
        stdout.Flush();
    }

    internal static void Error(string text)
    {
        try
        {
            using var stderr = Console.OpenStandardError();
            stderr.Write(Encoding.UTF8.GetBytes(text + "\n"));
            stderr.Flush();
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Ein Lauf: die stream-json-Zeilen je Modus (Kopf der Datei).</summary>
internal sealed class ProbeRun(int n, ClaudeArgs cli, ProbeMode mode, Output output, Stopwatch clock)
{
    private const string WebFetchUrl = "https://example.com/pruefung";
    private const string WebFetchHost = "example.com";
    private const string WebFetchPrompt = "Gib den Inhalt der Seite kurz wieder.";
    private const string BashCdCommand = "cd \"sub dir\" && mkdir neu";
    private const string BashCdDescription = "Prüfprogramm";

    private const string DeniedMessage =
        "Permission for this tool use was denied. It requires approval, and this session has no approval surface — " +
        "nobody can answer a permission prompt here — so it was denied automatically.";

    private static readonly string[] Tools = ["Task", "Bash", "Edit", "Glob", "Grep", "PowerShell", "Read", "WebFetch", "WebSearch", "Write"];
    private static readonly string[] CronTools = ["CronCreate", "CronDelete", "CronList"];

    private readonly string _session = SessionId(n);
    private readonly string _model = cli.Model ?? "claude-pruef-standard";
    private readonly string _permissionMode = cli.PermissionMode ?? "default";
    private int _messages;
    private int _toolUses;

    /// <summary>Sitzungskennung des n-ten Aufrufs: 00000000-0000-0000-0000-‹n mit 12 Stellen›.</summary>
    internal static string SessionId(int n) => "00000000-0000-0000-0000-" + n.ToString("D12", CultureInfo.InvariantCulture);

    internal int Execute()
    {
        Init();
        switch (mode.Kind)
        {
            case ModeKind.Ok:
                Glob(pause: 0);
                RateLimit(rejected: false);
                Finish(Report($"Prüflauf {n} ist fertig.", "Modus: **ok**", "Werkzeug: `Glob` – keine Dateien gefunden"));
                return 0;

            case ModeKind.Slow:
                Glob(pause: mode.Seconds);
                RateLimit(rejected: false);
                Finish(Report($"Prüflauf {n} ist fertig.", $"Modus: **slow** ({mode.Seconds} s Pause)",
                              "Werkzeug: `Glob` – keine Dateien gefunden"));
                return 0;

            case ModeKind.Links:
                Glob(pause: 0);
                RateLimit(rejected: false);
                Finish(Report($"Prüflauf {n} ist fertig.", "Modus: **links**", "Notizen: [notizen.md](notizen.md)",
                              "Datei-Link: [Bericht](file:///C:/Pruefung/bericht.md)",
                              "Web-Link: [Beispiel](https://example.com/pruefung)"));
                return 0;

            case ModeKind.DeniedCd:
                return BashCd();

            case ModeKind.Denied:
                return WebFetch();

            case ModeKind.Budget:
                Glob(pause: 0);
                RateLimit(rejected: false);
                Result("error_max_budget_usd", isError: true, stopReason: "end_turn", result: null,
                       errors: [$"Reached maximum budget (${cli.MaxBudgetUsd ?? "0.0001"})"], denials: null,
                       terminalReason: "budget_exhausted", cost: 0.0036341700000000004m);
                return 1;

            case ModeKind.Quota:
                RateLimit(rejected: true);
                Result("success", isError: true, stopReason: null,
                       result: "Kontingent erschöpft (Prüfprogramm; Form angenommen, nicht gemessen)", errors: null,
                       denials: null, terminalReason: null, cost: 0m, apiErrorStatus: 429);
                return 1;

            case ModeKind.Error:
                Glob(pause: 0);
                RateLimit(rejected: false);
                Result("error_during_execution", isError: true, stopReason: null, result: null,
                       errors: ["Prüfprogramm: Fehler während des Laufs (Modus error)"], denials: null,
                       terminalReason: null, cost: 0.0021m);
                return 1;

            case ModeKind.Crash:
                AssistantToolUse(NextToolId(), "Glob", w => w.WriteString("pattern", "*.md"));
                Output.Error("claude-task-probe: Absturz (Modus crash) – kein Ergebnis.");
                return 3;

            default:
                throw new InvalidOperationException("Unbekannter Modus.");
        }
    }

    // ---- Abläufe ---------------------------------------------------------------------------------------------------

    private void Glob(int pause)
    {
        var id = NextToolId();
        AssistantToolUse(id, "Glob", w => w.WriteString("pattern", "*.md"));
        if (pause > 0) Thread.Sleep(TimeSpan.FromSeconds(pause));
        UserToolResult(id, "No files found", isError: false);
    }

    private int WebFetch()
    {
        var id = NextToolId();
        AssistantToolUse(id, "WebFetch", w =>
        {
            w.WriteString("url", WebFetchUrl);
            w.WriteString("prompt", WebFetchPrompt);
        });

        var allowed = cli.AllowedTools.Any(rule => rule is "WebFetch" or "WebFetch(domain:" + WebFetchHost + ")");
        if (allowed)
        {
            UserToolResult(id, "Example Domain – Prüfseite des Prüfprogramms.", isError: false);
            RateLimit(rejected: false);
            Finish(Report($"Prüflauf {n} ist fertig.", "Modus: **denied**, erlaubt durch `--allowedTools`",
                          $"Werkzeug: `WebFetch` – `{WebFetchHost}` abgerufen"));
            return 0;
        }

        output.Line(w =>
        {
            w.WriteString("type", "system");
            w.WriteString("subtype", "permission_denied");
            w.WriteString("tool_name", "WebFetch");
            w.WriteString("tool_use_id", id);
            w.WriteString("decision_reason_type", "asyncAgent");
            w.WriteString("decision_reason", "no approval surface in this session; permission request denied automatically");
            w.WriteString("message", DeniedMessage);
            w.WriteString("uuid", Uuid());
            w.WriteString("session_id", _session);
        });
        UserToolResult(id, DeniedMessage, isError: true);
        RateLimit(rejected: false);
        var text = Report($"Prüflauf {n}: WebFetch wurde abgelehnt.", $"Abgelehnt: `WebFetch` für `{WebFetchHost}`",
                          $"Mit der Regel `WebFetch(domain:{WebFetchHost})` läuft der nächste Lauf durch.");
        AssistantText(text);
        Result("success", isError: false, stopReason: "end_turn", result: text, errors: null,
               denials: w =>
               {
                   w.WriteStartObject();
                   w.WriteString("tool_name", "WebFetch");
                   w.WriteString("tool_use_id", id);
                   w.WriteStartObject("tool_input");
                   w.WriteString("url", WebFetchUrl);
                   w.WriteString("prompt", WebFetchPrompt);
                   w.WriteEndObject();
                   w.WriteEndObject();
               },
               terminalReason: "completed", cost: 0.004936619999999999m);
        return 0;
    }

    /// <summary>Modus denied-cd: Bash mit einem Ordnerwechsel wird abgelehnt, auch mit Regeln.</summary>
    private int BashCd()
    {
        var id = NextToolId();
        AssistantToolUse(id, "Bash", w =>
        {
            w.WriteString("command", BashCdCommand);
            w.WriteString("description", BashCdDescription);
        });
        output.Line(w =>
        {
            w.WriteString("type", "system");
            w.WriteString("subtype", "permission_denied");
            w.WriteString("tool_name", "Bash");
            w.WriteString("tool_use_id", id);
            w.WriteString("decision_reason_type", "asyncAgent");
            w.WriteString("decision_reason", "no approval surface in this session; permission request denied automatically");
            w.WriteString("message", DeniedMessage);
            w.WriteString("uuid", Uuid());
            w.WriteString("session_id", _session);
        });
        UserToolResult(id, DeniedMessage, isError: true);
        RateLimit(rejected: false);
        var text = Report($"Prüflauf {n}: Bash wurde abgelehnt.", "Abgelehnt: `Bash` mit einem Ordnerwechsel",
                          "Der Ordnerwechsel bleibt abgelehnt, auch mit Regeln.");
        AssistantText(text);
        Result("success", isError: false, stopReason: "end_turn", result: text, errors: null,
               denials: w =>
               {
                   w.WriteStartObject();
                   w.WriteString("tool_name", "Bash");
                   w.WriteString("tool_use_id", "toolu_probe_cd");
                   w.WriteStartObject("tool_input");
                   w.WriteString("command", BashCdCommand);
                   w.WriteString("description", BashCdDescription);
                   w.WriteEndObject();
                   w.WriteEndObject();
               },
               terminalReason: "completed", cost: 0.004936619999999999m);
        return 0;
    }

    /// <summary>Antwort als Text und Ergebnis success mit demselben Text.</summary>
    private void Finish(string text)
    {
        AssistantText(text);
        Result("success", isError: false, stopReason: "end_turn", result: text, errors: null, denials: null,
               terminalReason: "completed", cost: 0.00422153m);
    }

    /// <summary>Markdown: ein Satz, die Überschrift „Ergebnis“, eine Liste mit den Punkten und dem Freigabemodus.</summary>
    private string Report(string sentence, params string[] items)
    {
        var text = new StringBuilder(sentence).Append("\n\n## Ergebnis\n");
        foreach (var item in items.Append($"Freigabemodus: `{_permissionMode}`"))
            text.Append("\n- ").Append(item);
        return text.ToString();
    }

    // ---- Zeilen ----------------------------------------------------------------------------------------------------

    private void Init()
    {
        var cronOff = Environment.GetEnvironmentVariable("CLAUDE_CODE_DISABLE_CRON")?.Trim().ToLowerInvariant()
            is "1" or "true" or "yes" or "on";
        output.Line(w =>
        {
            w.WriteString("type", "system");
            w.WriteString("subtype", "init");
            w.WriteString("cwd", Environment.CurrentDirectory);
            w.WriteString("session_id", _session);
            w.WriteStartArray("tools");
            foreach (var tool in cronOff ? Tools : Tools.Concat(CronTools)) w.WriteStringValue(tool);
            w.WriteEndArray();
            w.WriteStartArray("mcp_servers");
            McpServer(w, "plugin:pruef:beispiel", "connected", "plugin");
            McpServer(w, "claude.ai Prüf-Connector", "needs-auth", "claudeai");
            w.WriteEndArray();
            w.WriteString("model", _model);
            w.WriteString("permissionMode", _permissionMode);
            w.WriteStartArray("slash_commands");
            w.WriteEndArray();
            w.WriteString("apiKeySource", "none");
            w.WriteString("claude_code_version", "2.1.325");
            w.WriteString("output_style", "default");
            w.WriteString("uuid", Uuid());
            w.WriteString("original_cwd", Environment.CurrentDirectory);
            w.WriteString("fast_mode_state", "off");
            w.WriteBoolean("per_turn_effort_active", cli.Effort is not null);
        });
    }

    private static void McpServer(Utf8JsonWriter w, string name, string status, string source)
    {
        w.WriteStartObject();
        w.WriteString("name", name);
        w.WriteString("status", status);
        w.WriteString("source", source);
        w.WriteEndObject();
    }

    private void AssistantToolUse(string id, string name, Action<Utf8JsonWriter> input)
    {
        Assistant(w =>
        {
            w.WriteStartObject();
            w.WriteString("type", "tool_use");
            w.WriteString("id", id);
            w.WriteString("name", name);
            w.WriteStartObject("input");
            input(w);
            w.WriteEndObject();
            w.WriteStartObject("caller");
            w.WriteString("type", "direct");
            w.WriteEndObject();
            w.WriteEndObject();
        });
    }

    private void AssistantText(string text)
    {
        Assistant(w =>
        {
            w.WriteStartObject();
            w.WriteString("type", "text");
            w.WriteString("text", text);
            w.WriteEndObject();
        });
    }

    private void Assistant(Action<Utf8JsonWriter> content)
    {
        var messageId = $"msg_pruef_{n}_{++_messages}";
        output.Line(w =>
        {
            w.WriteString("type", "assistant");
            w.WriteStartObject("message");
            w.WriteString("model", _model);
            w.WriteString("id", messageId);
            w.WriteString("type", "message");
            w.WriteString("role", "assistant");
            w.WriteStartArray("content");
            content(w);
            w.WriteEndArray();
            w.WriteNull("container");
            w.WriteNull("stop_reason");
            w.WriteNull("stop_sequence");
            w.WriteStartObject("usage");
            w.WriteNumber("input_tokens", 2);
            w.WriteNumber("output_tokens", 24);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteNull("parent_tool_use_id");
            w.WriteString("session_id", _session);
            w.WriteString("uuid", Uuid());
            w.WriteString("timestamp", Timestamp());
        });
    }

    private void UserToolResult(string id, string content, bool isError)
    {
        output.Line(w =>
        {
            w.WriteString("type", "user");
            w.WriteStartObject("message");
            w.WriteString("role", "user");
            w.WriteStartArray("content");
            w.WriteStartObject();
            w.WriteString("type", "tool_result");
            w.WriteString("content", content);
            if (isError) w.WriteBoolean("is_error", true);
            w.WriteString("tool_use_id", id);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteNull("parent_tool_use_id");
            w.WriteString("session_id", _session);
            w.WriteString("uuid", Uuid());
            w.WriteString("timestamp", Timestamp());
        });
    }

    private void RateLimit(bool rejected)
    {
        var status = rejected ? "rejected" : "allowed";
        var resetsAt = DateTimeOffset.UtcNow.AddHours(rejected ? 3 : 72).ToUnixTimeSeconds();
        output.Line(w =>
        {
            w.WriteString("type", "rate_limit_event");
            w.WriteStartObject("rate_limit_info");
            w.WriteString("status", status);
            w.WriteNumber("resetsAt", resetsAt);
            w.WriteString("rateLimitType", "seven_day");
            w.WriteString("overageStatus", "rejected");
            w.WriteBoolean("isUsingOverage", false);
            w.WriteStartObject("unifiedWindows");
            w.WriteStartObject("seven_day");
            w.WriteNumber("utilization", rejected ? 1.0 : 0.25);
            w.WriteNumber("resetsAt", resetsAt);
            w.WriteString("status", status);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteString("uuid", Uuid());
            w.WriteString("session_id", _session);
        });
    }

    /// <summary>Ergebnisnachricht in der Reihenfolge der Felder aus der Messung.</summary>
    private void Result(string subtype, bool isError, string? stopReason, string? result, IReadOnlyList<string>? errors,
                        Action<Utf8JsonWriter>? denials, string? terminalReason, decimal cost, int? apiErrorStatus = null)
    {
        var duration = (long)clock.Elapsed.TotalMilliseconds;
        output.Line(w =>
        {
            w.WriteNumber("duration_api_ms", duration / 2);
            if (stopReason is null) w.WriteNull("stop_reason");
            else w.WriteString("stop_reason", stopReason);
            w.WriteString("session_id", _session);
            w.WriteNumber("total_cost_usd", cost);
            w.WriteStartObject("usage");
            w.WriteNumber("input_tokens", 2);
            w.WriteNumber("output_tokens", 56);
            w.WriteEndObject();
            w.WriteStartObject("modelUsage");
            w.WriteStartObject(_model);
            w.WriteNumber("inputTokens", 2);
            w.WriteNumber("outputTokens", 56);
            w.WriteNumber("costUSD", cost);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteStartArray("permission_denials");
            denials?.Invoke(w);
            w.WriteEndArray();
            if (terminalReason is not null) w.WriteString("terminal_reason", terminalReason);
            w.WriteString("fast_mode_state", "off");
            w.WriteBoolean("is_error", isError);
            w.WriteNumber("num_turns", Math.Max(1, _messages));
            w.WriteString("subtype", subtype);
            if (apiErrorStatus is { } status) w.WriteNumber("api_error_status", status);
            else w.WriteNull("api_error_status");
            if (result is not null) w.WriteString("result", result);
            if (errors is not null)
            {
                w.WriteStartArray("errors");
                foreach (var error in errors) w.WriteStringValue(error);
                w.WriteEndArray();
            }
            w.WriteString("type", "result");
            w.WriteNumber("duration_ms", duration);
            w.WriteString("uuid", Uuid());
        });
    }

    private string NextToolId() => $"toolu_pruef_{n}_{++_toolUses}";

    private static string Uuid() => Guid.NewGuid().ToString();

    private static string Timestamp() => DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}

/// <summary>„agents --json“ wie das Claude-CLI für die Zentrale.</summary>
internal static class AgentsRun
{
    internal const string Command = "agents";
    internal const string FileName = "agents.json";
    private const int MaxBytes = 1024 * 1024;   // wie ClaudeCliArgs.MaxOutputBytes

    internal static int Execute(string[] args, ProbeMode mode, string path, Output output)
    {
        if (args is not [Command, "--json"])
        {
            Output.Error("claude-task-probe: nur „agents --json“ ist bekannt.");
            return 2;
        }
        switch (mode.Kind)
        {
            case ModeKind.Error:
                Output.Error("claude-task-probe: agents --json scheitert (Modus error).");
                return 1;
            case ModeKind.Crash:
                Output.Error("claude-task-probe: agents --json bricht ab (Modus crash).");
                return 3;
            case ModeKind.Slow:
                Thread.Sleep(TimeSpan.FromSeconds(mode.Seconds));
                break;
        }
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) text = "[]";
            else if (info.Length > MaxBytes)
            {
                Output.Error("claude-task-probe: agents.json ist zu groß.");
                return 4;
            }
            else text = File.ReadAllText(path);   // erkennt und überliest ein BOM
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Output.Error($"claude-task-probe: agents.json nicht lesbar ({ex.GetType().Name}).");
            return 4;
        }
        output.Text(text);
        return 0;
    }
}

/// <summary>Eine Eingabe im Modus focus (Kopf der Datei, focus.jsonl).</summary>
internal enum FocusInputKind
{
    Focus,
    Key,
    Text,
}

/// <summary>Fokusmeldung (<see cref="In"/>), Taste (Felder des win32-input-mode) oder Zeichen (<see cref="Ch"/>).</summary>
internal readonly record struct FocusInput(FocusInputKind Kind, bool In = false, int Vk = 0, int Sc = 0, int Ch = 0,
                                           bool Down = false, int Ctrl = 0, int Repeat = 1)
{
    internal static FocusInput FocusChange(bool focused) => new(FocusInputKind.Focus, In: focused);

    internal static FocusInput Char(int ch) => new(FocusInputKind.Text, Ch: ch);
}

/// <summary>Zerlegt Zeichen vom Terminal in Fokusmeldungen (ESC [ I, ESC [ O), Tasten im win32-input-mode
/// (ESC [ Vk;Sc;Uc;Kd;Cs;Rc _, fehlende Felder 0, Rc 1) und übrige Zeichen; jede andere Folge sind Zeichen. Eine
/// unvollständige Folge am Ende wartet auf den nächsten Aufruf; <see cref="Flush"/> gibt sie als Zeichen aus.</summary>
internal sealed class Win32InputParser
{
    private const char Esc = '\u001b';
    private const int MaxSequence = 64;
    private readonly StringBuilder _pending = new();

    internal List<FocusInput> Feed(ReadOnlySpan<char> text)
    {
        _pending.Append(text);
        var result = new List<FocusInput>();
        while (_pending.Length > 0)
        {
            if (_pending[0] != Esc)
            {
                result.Add(FocusInput.Char(_pending[0]));
                _pending.Remove(0, 1);
                continue;
            }
            if (_pending.Length < 2) break;
            if (_pending[1] != '[')
            {
                result.Add(FocusInput.Char(Esc));
                _pending.Remove(0, 1);
                continue;
            }
            var end = -1;
            for (var i = 2; i < _pending.Length; i++)
            {
                if (_pending[i] is >= '@' and <= '~') { end = i; break; }
            }
            if (end < 0)
            {
                if (_pending.Length <= MaxSequence) break;
                result.Add(FocusInput.Char(Esc));
                _pending.Remove(0, 1);
                continue;
            }
            var body = _pending.ToString(2, end - 2);
            var final = _pending[end];
            if (body.Length == 0 && final is 'I' or 'O')
                result.Add(FocusInput.FocusChange(final == 'I'));
            else if (final == '_' && TryKey(body) is { } key)
                result.Add(key);
            else
                for (var i = 0; i <= end; i++) result.Add(FocusInput.Char(_pending[i]));
            _pending.Remove(0, end + 1);
        }
        return result;
    }

    internal List<FocusInput> Flush()
    {
        var result = new List<FocusInput>();
        for (var i = 0; i < _pending.Length; i++) result.Add(FocusInput.Char(_pending[i]));
        _pending.Clear();
        return result;
    }

    private static FocusInput? TryKey(string body)
    {
        var parts = body.Split(';');
        if (parts.Length > 6) return null;
        var values = new[] { 0, 0, 0, 0, 0, 1 };
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0) continue;
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return null;
            values[i] = v;
        }
        return new FocusInput(FocusInputKind.Key, Vk: values[0], Sc: values[1], Ch: values[2], Down: values[3] != 0,
                              Ctrl: values[4], Repeat: values[5]);
    }
}

/// <summary>Modus focus (Kopf der Datei): Fokusmeldungen anfordern, jede Eingabe nach focus.jsonl, Ende nach der Dauer.</summary>
/// <summary>Bild und Mausprotokoll des Modus tlinks (Alt = alternativer Puffer mit Mausmodus 1003/1006).</summary>
internal sealed record TerminalLinksLayout(bool Alt, string MousePath);

internal sealed unsafe partial class FocusRun(int seconds, string logPath, Output output, TerminalLinksLayout? links = null)
{
    internal const string FileName = "focus.jsonl";
    internal const string MouseFileName = "mouse.jsonl";
    internal const string FocusRequest = "\u001b[?1004h";
    internal const string ReadyLine = "claude-task-probe (focus): Fokusmeldungen an, jede Eingabe nach focus.jsonl.";

    private const int StdInputHandle = -10;
    private const int StdOutputHandle = -11;
    private const uint EnableProcessedInput = 0x0001;
    private const uint EnableLineInput = 0x0002;
    private const uint EnableEchoInput = 0x0004;
    private const uint EnableVirtualTerminalInput = 0x0200;
    private const uint EnableVirtualTerminalProcessing = 0x0004;
    private const ushort KeyEvent = 0x0001;
    private const ushort FocusEvent = 0x0010;
    private const ushort MouseEvent = 0x0002;
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 0x102;

    private readonly TimeSpan _limit = TimeSpan.FromSeconds(seconds);
    private readonly Win32InputParser _parser = new();

    internal int Execute()
    {
        var input = GetStdHandle(StdInputHandle);
        if (input != 0 && input != -1 && GetConsoleMode(input, out var oldInput))
            return RunConsole(input, oldInput);
        return RunPipe();
    }

    /// <summary>In einer Konsole (ConPTY): Rohdatensätze mit ReadConsoleInputW bis zur Dauer oder bis die Konsole schließt.</summary>
    private int RunConsole(nint input, uint oldInput)
    {
        var stdout = GetStdHandle(StdOutputHandle);
        uint? oldOutput = stdout != 0 && stdout != -1 && GetConsoleMode(stdout, out var o) ? o : null;
        SetConsoleMode(input, oldInput & ~(EnableProcessedInput | EnableLineInput | EnableEchoInput | EnableVirtualTerminalInput));
        if (oldOutput is { } om) SetConsoleMode(stdout, om | EnableVirtualTerminalProcessing);
        try
        {
            output.Raw(FocusRequest);
            output.Text(ReadyLine);
            if (links is not null) DrawLinks();
            var clock = Stopwatch.StartNew();
            var buffer = stackalloc InputRecord[32];
            while (true)
            {
                var left = _limit - clock.Elapsed;
                if (left <= TimeSpan.Zero) break;
                var wait = WaitForSingleObject(input, (uint)Math.Min(1000, Math.Ceiling(left.TotalMilliseconds)));
                if (wait == WaitTimeout) continue;
                if (wait != WaitObject0 || !ReadConsoleInputW(input, buffer, 32, out var read)) break;   // Konsole geschlossen
                for (var i = 0; i < read; i++) Record(in buffer[i]);
            }
            Log(_parser.Flush());
        }
        finally
        {
            SetConsoleMode(input, oldInput);
            if (oldOutput is { } restore) SetConsoleMode(stdout, restore);
        }
        return 0;
    }

    /// <summary>Ein Datensatz der Konsole: Fokus direkt; eine Taste mit Tastencode direkt; ein Zeichen ohne Tastencode (so
    /// legt die Konsole übersetzte VT-Folgen ab) beim Drücken durch den Zerleger, das Loslassen dazu übergangen.</summary>
    private void Record(in InputRecord r)
    {
        if (r.EventType == FocusEvent)
        {
            Log([FocusInput.FocusChange(r.KeyDown != 0)]);
        }
        else if (r.EventType == MouseEvent && links is not null)
        {
            var (mx, my, mb, mc, mf) = (r.MouseX, r.MouseY, r.MouseButtons, r.MouseControl, r.MouseFlags);
            CallLog.Append(links.MousePath, n => Output.Json(w =>
            {
                w.WriteNumber("n", n);
                w.WriteString("time", DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture));
                w.WriteNumber("pid", Environment.ProcessId);
                w.WriteString("kind", "mouse");
                w.WriteString("src", "record");
                w.WriteNumber("x", mx);
                w.WriteNumber("y", my);
                w.WriteNumber("buttons", mb);
                w.WriteNumber("ctrl", mc);
                w.WriteNumber("flags", mf);
            }));
        }
        else if (r.EventType == KeyEvent)
        {
            if (r.VirtualKeyCode == 0)
            {
                if (r.KeyDown != 0) Log(_parser.Feed([r.UnicodeChar]));
                return;
            }
            Log(_parser.Flush());
            Log([new FocusInput(FocusInputKind.Key, Vk: r.VirtualKeyCode, Sc: r.VirtualScanCode, Ch: r.UnicodeChar,
                                Down: r.KeyDown != 0, Ctrl: (int)r.ControlKeyState, Repeat: r.RepeatCount)]);
        }
    }

    /// <summary>Ohne Konsole: stdin als UTF-8 bis zum Ende oder bis zur Dauer (Lesen auf einem eigenen Thread).</summary>
    private int RunPipe()
    {
        output.Raw(FocusRequest);
        output.Text(ReadyLine);
        var gate = new Lock();
        using var finished = new ManualResetEventSlim();
        var reader = new Thread(() =>
        {
            try
            {
                using var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
                var chunk = new char[256];
                int count;
                while ((count = stdin.Read(chunk, 0, chunk.Length)) > 0)
                {
                    lock (gate) Log(_parser.Feed(chunk.AsSpan(0, count)));
                }
                lock (gate) Log(_parser.Flush());
            }
            catch (IOException)
            {
                // stdin weg: Ende wie am Ende der Eingabe
            }
            finally
            {
                finished.Set();
            }
        }) { IsBackground = true, Name = "focus stdin" };
        reader.Start();
        finished.Wait(_limit);
        lock (gate) return 0;   // nie mitten in einer Zeile von focus.jsonl enden
    }

    private readonly StringBuilder _mouse = new();

    /// <summary>Modus tlinks: SGR-Mausfolgen (ESC [ &lt; b ; x ; y M/m) aus den Zeichen nehmen und nach mouse.jsonl schreiben.</summary>
    private List<FocusInput> FilterMouse(List<FocusInput> inputs)
    {
        var rest = new List<FocusInput>();
        void FlushMouse()
        {
            foreach (var ch in _mouse.ToString()) rest.Add(FocusInput.Char(ch));
            _mouse.Clear();
        }
        foreach (var input in inputs)
        {
            if (input.Kind != FocusInputKind.Text) { FlushMouse(); rest.Add(input); continue; }
            var c = (char)input.Ch;
            if (_mouse.Length == 0 && c != (char)0x1b) { rest.Add(input); continue; }
            _mouse.Append(c);
            var s = _mouse.ToString();
            const string prefix = "\u001b[<";
            if (s.Length <= 3 && !prefix.StartsWith(s, StringComparison.Ordinal)) { FlushMouse(); continue; }
            if (s.Length > 3 && c is 'M' or 'm')
            {
                var parts = s[3..^1].Split(';');
                if (parts.Length == 3 && int.TryParse(parts[0], out var b) && int.TryParse(parts[1], out var x) && int.TryParse(parts[2], out var y))
                {
                    CallLog.Append(links!.MousePath, n => Output.Json(w =>
                    {
                        w.WriteNumber("n", n);
                        w.WriteString("time", DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture));
                        w.WriteNumber("pid", Environment.ProcessId);
                        w.WriteString("kind", "mouse");
                        w.WriteString("src", "sgr");
                        w.WriteNumber("b", b);
                        w.WriteNumber("x", x);
                        w.WriteNumber("y", y);
                        w.WriteBoolean("press", c == 'M');
                    }));
                    _mouse.Clear();
                }
                else FlushMouse();
            }
            else if (s.Length > 32) FlushMouse();
        }
        return rest;
    }

    /// <summary>Das feste Bild des Modus tlinks (Kopf der Datei): Zeilen 1 bis 14, Umbruch in Zeile 11 und 12.</summary>
    private void DrawLinks()
    {
        SetConsoleOutputCP(65001);   // die Konsole der ConPTY ist sonst nicht UTF-8 (❯ erschiene als Zeichensalat)
        var width = 0;
        try { width = Console.WindowWidth; } catch (IOException) { }
        if (width < 40) width = 120;
        var sb = new StringBuilder();
        if (links!.Alt) sb.Append("\u001b[?1049h");
        sb.Append("\u001b[2J");
        void At(int row, string text) => sb.Append("\u001b[").Append(row + 3).Append(";1H").Append(text);   // ab Zeile 4: die Hinweisleiste des Cockpits deckt die ersten Zeilen
        At(1, "claude-task-probe (tlinks): Bild mit Links");
        At(2, "Antwort: plan.md ist fertig.");
        At(3, "Im Backtick: `plan.md` und danach Text");
        At(4, "Ordner: `unterordner\\` und danach Text");
        At(5, "Datei: notizen.txt endet hier");
        At(6, "OSC 8: \u001b[94m\u001b]8;;https://example.com/pruefung\u001b\\Beispiel-Link\u001b]8;;\u001b\\\u001b[0m Ende");   // Palettenfarbe 12 wie Claudes Links
        At(7, "Artefakt: https://claude.ai/artifact/TaRtpruefung1 Ende");
        At(8, "Fehlt: gibt-es-nicht.md Ende");
        At(9, "Netz: \\\\server\\freigabe\\datei.md Ende");
        At(11, "Umbruch " + new string('x', width - 8 - 8 - 1) + " umbruch-datei.md");
        At(14, "❯ ");
        if (links.Alt) sb.Append("\u001b[?1003h\u001b[?1006h");
        output.Raw(sb.ToString());
    }

    private void Log(List<FocusInput> inputs)
    {
        if (links is not null) inputs = FilterMouse(inputs);
        foreach (var input in inputs)
            CallLog.Append(logPath, n => Output.Json(w =>
            {
                w.WriteNumber("n", n);
                w.WriteString("time", DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture));
                w.WriteNumber("pid", Environment.ProcessId);
                switch (input.Kind)
                {
                    case FocusInputKind.Focus:
                        w.WriteString("kind", "focus");
                        w.WriteBoolean("in", input.In);
                        break;
                    case FocusInputKind.Key:
                        w.WriteString("kind", "key");
                        w.WriteNumber("vk", input.Vk);
                        w.WriteNumber("sc", input.Sc);
                        w.WriteNumber("ch", input.Ch);
                        w.WriteBoolean("down", input.Down);
                        w.WriteNumber("ctrl", input.Ctrl);
                        w.WriteNumber("repeat", input.Repeat);
                        break;
                    default:
                        w.WriteString("kind", "text");
                        w.WriteNumber("ch", input.Ch);
                        break;
                }
            }));
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GetStdHandle(int nStdHandle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint hConsoleHandle, out uint lpMode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint hConsoleHandle, uint dwMode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadConsoleInputW(nint hConsoleInput, InputRecord* lpBuffer, int nLength, out int lpNumberOfEventsRead);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll")]
    private static partial int SetConsoleOutputCP(uint codePage);

    /// <summary>INPUT_RECORD mit KEY_EVENT_RECORD bzw. FOCUS_EVENT_RECORD (bSetFocus liegt wie bKeyDown bei Offset 4; 20 Bytes,
    /// wie tests/ConsoleProbe).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 20)]
    private struct InputRecord
    {
        [FieldOffset(0)] public ushort EventType;
        [FieldOffset(4)] public int KeyDown;
        [FieldOffset(8)] public ushort RepeatCount;
        [FieldOffset(10)] public ushort VirtualKeyCode;
        [FieldOffset(12)] public ushort VirtualScanCode;
        [FieldOffset(14)] public char UnicodeChar;
        [FieldOffset(16)] public uint ControlKeyState;
        // MOUSE_EVENT_RECORD (nur Modus tlinks): Position, Tastenzustand, Umschalttasten, Ereignisart
        [FieldOffset(4)] public short MouseX;
        [FieldOffset(6)] public short MouseY;
        [FieldOffset(8)] public uint MouseButtons;
        [FieldOffset(12)] public uint MouseControl;
        [FieldOffset(16)] public uint MouseFlags;
    }
}
