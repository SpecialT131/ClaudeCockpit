// CallLog.cs – Protokoll des Ersatzes tmux.exe: ein JSON-Eintrag je Aufruf in log\aufrufe.jsonl
// Stand: 2026-11-16
using System.Collections;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Teammates;

namespace TmuxProbe;

internal sealed class CallLog
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ProbeContext _context;
    private readonly string[] _argv;
    private readonly DateTimeOffset _start;

    internal CallLog(ProbeContext context, string[] argv, DateTimeOffset start, int parentPid, string? parentImage)
    {
        _context = context;
        _argv = argv;
        _start = start;
        ParentPid = parentPid;
        ParentImage = parentImage;
    }

    internal int ParentPid { get; }
    internal string? ParentImage { get; }
    internal string? Mode { get; set; }
    internal string? ModeRaw { get; set; }
    internal string? Socket { get; set; }
    internal bool? SocketPidMatchesParent { get; set; }
    internal string? Command { get; set; }
    internal JsonObject? Launch { get; set; }
    internal JsonObject? Teammate { get; set; }
    internal JsonObject? Kill { get; set; }
    internal List<string> UnknownFormats { get; } = [];
    internal List<string> Notes { get; } = [];
    internal string? Error { get; set; }

    /// <summary>Rohe Startzeile von respawn-pane und ob sie erkannt wurde (dann in argv nur als Platzhalter).</summary>
    internal string? LaunchText { get; set; }
    internal bool LaunchRecognized { get; set; }

    /// <summary>Geheime Werte der erkannten Startzeile, die in commandLine zusätzlich ersetzt werden.</summary>
    internal List<string> SecretValues { get; } = [];

    /// <summary>Hängt den Eintrag an log\aufrufe.jsonl an.</summary>
    internal void Append(CallResult result, TimeSpan duration)
    {
        var entry = new JsonObject
        {
            ["t"] = _start.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", System.Globalization.CultureInfo.InvariantCulture),
            ["tMs"] = _start.ToUnixTimeMilliseconds(),
            ["durationMs"] = Math.Round(duration.TotalMilliseconds, 1),
            ["pid"] = Environment.ProcessId,
            ["ppid"] = ParentPid,
            ["parentImage"] = ParentImage,
            ["inJob"] = NativeProcess.InJob(),
            ["cwd"] = Environment.CurrentDirectory,
            ["mode"] = Mode,
            ["modeRaw"] = ModeRaw,
            ["mutex"] = _context.MutexName,
            ["socket"] = Socket,
            ["socketPidMatchesParent"] = SocketPidMatchesParent,
            ["command"] = Command,
            ["argv"] = new JsonArray(_argv.Select(a => (JsonNode?)JsonValue.Create(ArgForLog(a))).ToArray()),
            ["commandLine"] = CommandLineForLog(),
            ["exit"] = result.Exit,
            ["stdout"] = result.Stdout,
            ["stderr"] = result.Stderr,
            ["env"] = EnvironmentSummary(_context),
        };
        if (Launch is not null) entry["launch"] = Launch;
        if (Teammate is not null) entry["teammate"] = Teammate;
        if (Kill is not null) entry["kill"] = Kill;
        if (UnknownFormats.Count > 0) entry["unknownFormats"] = new JsonArray(UnknownFormats.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray());
        if (Notes.Count > 0) entry["notes"] = new JsonArray(Notes.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());
        if (Error is not null) entry["error"] = Error;
        AppendLine(_context.CallLogPath, entry.ToJsonString(Json));
    }

    /// <summary>Eigene Datei für einen Aufruf, der den Mutex nicht bekam (Kopf der Datei).</summary>
    internal static void WriteMutexTimeout(ProbeContext context, string[] argv, DateTimeOffset start, TimeSpan waited)
    {
        var entry = new JsonObject
        {
            ["t"] = start.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", System.Globalization.CultureInfo.InvariantCulture),
            ["waitedMs"] = Math.Round(waited.TotalMilliseconds, 1),
            ["pid"] = Environment.ProcessId,
            ["mutex"] = context.MutexName,
            ["argv"] = new JsonArray(argv.Select(a => (JsonNode?)JsonValue.Create(TeammateLaunchLine.RedactForLog(a))).ToArray()),
            ["exit"] = 1,
        };
        var path = Path.Combine(context.LogDir,
            $"mutex-zeitlimit-{Environment.ProcessId}-{DateTime.UtcNow.Ticks}.json");
        Directory.CreateDirectory(context.LogDir);
        File.WriteAllText(path, entry.ToJsonString(Json) + "\n", new UTF8Encoding(false));
    }

    private string ArgForLog(string arg)
        => LaunchRecognized && LaunchText is not null && arg == LaunchText
            ? $"<Startzeile, {arg.Length} Zeichen; zerlegt unter launch>"
            : TeammateLaunchLine.RedactForLog(arg);

    private string CommandLineForLog()
    {
        var text = TeammateLaunchLine.RedactForLog(Environment.CommandLine);
        foreach (var secret in SecretValues.Where(s => s.Length >= 4).Distinct().OrderByDescending(s => s.Length))
        {
            text = text.Replace(secret, $"<{secret.Length} Zeichen>", StringComparison.Ordinal);
        }
        return text;
    }

    /// <summary>Umgebung nur als Merkmale und Namen (Kopf der Datei).</summary>
    internal static JsonObject EnvironmentSummary(ProbeContext context)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var first = path.Split(';').Select(p => p.Trim().Trim('"')).FirstOrDefault(p => p.Length > 0);
        var startsWithBin = false;
        if (first is not null && Path.IsPathFullyQualified(first))
        {
            try { startsWithBin = Path.GetFullPath(first).TrimEnd('\\').Equals(context.BinDir, StringComparison.OrdinalIgnoreCase); }
            catch (ArgumentException) { }
        }
        var names = new List<string>();
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            if (e.Key is string n) names.Add(n);
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return new JsonObject
        {
            ["tmux"] = Environment.GetEnvironmentVariable("TMUX") is not null,
            ["tmuxPane"] = Environment.GetEnvironmentVariable("TMUX_PANE") is not null,
            ["pathStartsWithBin"] = startsWithBin,
            ["pathFirst"] = first,
            ["claudecode"] = Environment.GetEnvironmentVariable("CLAUDECODE"),
            ["wtSession"] = Environment.GetEnvironmentVariable("WT_SESSION") is not null,
            ["claudeNames"] = new JsonArray(names.Where(n => n.StartsWith("CLAUDE", StringComparison.OrdinalIgnoreCase))
                .Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()),
            ["anthropicNames"] = new JsonArray(names.Where(n => n.StartsWith("ANTHROPIC", StringComparison.OrdinalIgnoreCase))
                .Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()),
        };
    }

    /// <summary>Beschreibung einer Startzeile für das Feld „launch“ (ohne geheime Werte).</summary>
    internal JsonObject DescribeLaunch(string? line, int positionalCount, TeammateLaunchParse? parse)
    {
        var o = new JsonObject { ["positional"] = positionalCount, ["length"] = line?.Length };
        LaunchText = line;
        if (line is null || parse is null)
        {
            o["recognized"] = false;
            o["reason"] = "nicht genau ein Wort nach den Optionen von respawn-pane";
            return o;
        }
        if (!parse.Recognized)
        {
            o["recognized"] = false;
            o["reason"] = parse.Reason;
            o["redacted"] = TeammateLaunchLine.RedactForLog(line);
            return o;
        }
        var l = parse.Line!;
        LaunchRecognized = true;
        foreach (var a in l.Assignments)
        {
            if (a.Value.Length > 0 && !TeammateLaunchLine.LoggableVariables.Contains(a.Name)) SecretValues.Add(a.Value);
        }
        foreach (var option in TeammateLaunchLine.SecretOptions)
        {
            var v = l.OptionValue(option);
            if (!string.IsNullOrEmpty(v)) SecretValues.Add(v);
        }
        o["recognized"] = true;
        // Vor jedem Dateizugriff: nur lokale, vollständige Laufwerkspfade (kein UNC, kein Gerätepfad; Kopf der Datei).
        var directory = UrlPolicy.CheckLocalPath(l.WorkingDirectory);
        var program = UrlPolicy.CheckLocalPath(l.Program);
        o["workingDirectory"] = l.WorkingDirectory;
        o["workingDirectoryLocal"] = directory is not null;
        o["workingDirectoryExists"] = directory is null ? (bool?)null : Directory.Exists(directory);
        o["program"] = l.Program;
        o["programLocal"] = program is not null;
        o["programExists"] = program is null ? (bool?)null : File.Exists(program);
        o["assignments"] = new JsonArray(l.AssignmentsForLog().Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());
        o["arguments"] = new JsonArray(l.ArgumentsForLog().Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());
        o["optionNames"] = new JsonArray(l.Arguments.Where(a => a.StartsWith("--", StringComparison.Ordinal))
            .Select(a => a.Split('=', 2)[0]).Distinct().Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());
        o["agentName"] = l.OptionValue("--agent-name");
        o["agentId"] = l.OptionValue("--agent-id");
        o["teamName"] = l.OptionValue("--team-name");
        o["agentColor"] = l.OptionValue("--agent-color");
        o["parentSessionId"] = l.OptionValue("--parent-session-id");
        o["settings"] = l.OptionValue("--settings");
        o["settingSources"] = l.OptionValue("--setting-sources");
        o["permissionMode"] = l.OptionValue("--permission-mode");
        o["model"] = l.OptionValue("--model");
        o["hasLeadVerifyKey"] = l.HasOption("--lead-verify-key");
        o["hasDangerouslySkipPermissions"] = l.HasOption("--dangerously-skip-permissions");
        return o;
    }

    private static void AppendLine(string path, string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
        stream.Write(bytes, 0, bytes.Length);
    }
}
