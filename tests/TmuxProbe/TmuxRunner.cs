// TmuxRunner.cs – Befehle des Ersatzes tmux.exe nach der Tabelle „Antworten des Ersatzes“
// Stand: 2026-11-16
using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Teammates;

namespace TmuxProbe;

/// <summary>Antwort eines Aufrufs.</summary>
internal sealed record CallResult(int Exit, string Stdout, string Stderr)
{
    internal static CallResult Ok(string stdout = "") => new(0, stdout, "");
    internal static CallResult Fail(string stderr) => new(1, "", stderr.EndsWith('\n') ? stderr : stderr + "\n");
}

internal sealed partial class TmuxRunner(ProbeContext context, ProbeMode mode, CallLog log)
{
    internal const string Version = "tmux 3.5a";

    private TmuxState _state = new();
    private bool _changed;

    [GeneratedRegex(@"^claude-swarm-(\d+)$")]
    private static partial Regex SwarmSocket();

    [GeneratedRegex(@"#\{([A-Za-z_]+)\}")]
    private static partial Regex FormatVariable();

    internal CallResult Run(string[] argv)
    {
        var global = GlobalOptions.Parse(argv);
        log.Socket = global.Socket;
        log.Command = global.Command;
        if (global.Version)
            return mode == ProbeMode.NotReady ? CallResult.Fail("tmux: nicht bereit (Lauf C1 der Messung E1)") : CallResult.Ok(Version + "\n");
        if (global.Error is not null) return CallResult.Fail(global.Error);
        var socket = global.Socket;
        var match = socket is null ? null : SwarmSocket().Match(socket);
        if (socket is null || match is null || !match.Success)
            return CallResult.Fail($"no server running on {socket ?? "default"} (Ersatz der Messung E1: nur -L claude-swarm-‹pid›)");
        log.SocketPidMatchesParent = int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var socketPid) &&
                                     socketPid == log.ParentPid;
        if (global.Command is null) return CallResult.Fail("kein Befehl");

        _state = TmuxState.Load(context.StatePath);
        var result = global.Command switch
        {
            "has-session" => HasSession(socket, global.Arguments),
            "new-session" => NewSession(socket, global.Arguments),
            "list-windows" => ListWindows(socket, global.Arguments),
            "list-panes" => ListPanes(socket, global.Arguments),
            "new-window" => NewWindow(socket, global.Arguments),
            "split-window" => SplitWindow(socket, global.Arguments),
            "set-option" => SetOption(socket, global.Arguments),
            "select-pane" => SelectPane(socket, global.Arguments),
            "select-layout" => SelectLayout(socket, global.Arguments),
            "respawn-pane" => RespawnPane(socket, global.Arguments),
            "kill-pane" => KillPane(socket, global.Arguments),
            "attach-session" or "attach" or "a" => CallResult.Fail("attach: nicht unterstützt (Ersatz der Messung E1)"),
            _ => CallResult.Fail($"unknown command: {global.Command}"),
        };
        if (_changed) _state.Save(context.StatePath);
        return result;
    }

    // --- Befehle -------------------------------------------------------------------------------------------------------

    private CallResult HasSession(string socket, List<string> args)
    {
        if (Flags.Parse(args, "", "t", out var error) is not { } f) return CallResult.Fail(error!);
        if (f.Value('t') is not { } target) return CallResult.Fail("has-session: kein Ziel (-t)");
        if (Server(socket) is not { } server) return NoServer(socket);
        return FindSession(server, target) is null ? CallResult.Fail($"can't find session: {target}") : CallResult.Ok();
    }

    private CallResult NewSession(string socket, List<string> args)
    {
        if (Flags.Parse(args, "AdDEPX", "cefFnstxy", out var error) is not { } f) return CallResult.Fail(error!);
        if (!f.Has('d')) return CallResult.Fail("new-session: nur mit -d (kein Terminal; Ersatz der Messung E1)");
        if (!_state.Servers.TryGetValue(socket, out var server))
        {
            server = new TmuxServer();
            _state.Servers[socket] = server;
        }
        var name = f.Value('s') ?? server.Sessions.Count.ToString(CultureInfo.InvariantCulture);
        if (FindSession(server, name) is not null) return CallResult.Fail($"duplicate session: {name}");
        var command = string.Join(' ', f.Positional);
        var window = CreateWindow(server, f.Value('n') ?? DefaultWindowName(command), command);
        var session = new TmuxSession { Name = name, Windows = [window] };
        server.Sessions.Add(session);
        _changed = true;
        return f.Has('P') ? CallResult.Ok(Expand(f.Value('F') ?? "#{session_name}:", session, window, window.Panes[0]) + "\n") : CallResult.Ok();
    }

    private CallResult ListWindows(string socket, List<string> args)
    {
        if (Flags.Parse(args, "a", "Fft", out var error) is not { } f) return CallResult.Fail(error!);
        if (f.Has('f')) return CallResult.Fail("list-windows: -f nicht unterstützt");
        if (Server(socket) is not { } server) return NoServer(socket);
        IEnumerable<TmuxSession> sessions;
        if (f.Has('a')) sessions = server.Sessions;
        else if (f.Value('t') is not { } target) return CallResult.Fail("list-windows: kein Ziel (-t)");
        else if (FindSession(server, target) is not { } session) return CallResult.Fail($"can't find session: {target}");
        else sessions = [session];
        var format = f.Value('F') ?? "#{window_index}: #{window_name} (#{window_panes} panes)";
        var lines = sessions.SelectMany(s => s.Windows.Select(w => Expand(format, s, w, w.Panes.FirstOrDefault())));
        return CallResult.Ok(Lines(lines));
    }

    private CallResult ListPanes(string socket, List<string> args)
    {
        if (Flags.Parse(args, "as", "Fft", out var error) is not { } f) return CallResult.Fail(error!);
        if (f.Has('f')) return CallResult.Fail("list-panes: -f nicht unterstützt");
        if (Server(socket) is not { } server) return NoServer(socket);
        var format = f.Value('F') ?? "#{pane_index}: #{pane_id}";
        IEnumerable<(TmuxSession S, TmuxWindow W)> windows;
        if (f.Has('a')) windows = server.Sessions.SelectMany(s => s.Windows.Select(w => (s, w)));
        else if (f.Value('t') is not { } target) return CallResult.Fail("list-panes: kein Ziel (-t)");
        else if (f.Has('s'))
        {
            if (FindSession(server, target) is not { } session) return CallResult.Fail($"can't find session: {target}");
            windows = session.Windows.Select(w => (session, w));
        }
        else if (FindWindow(server, target) is not { } found) return CallResult.Fail($"can't find window: {target}");
        else windows = [found];
        return CallResult.Ok(Lines(windows.SelectMany(x => x.W.Panes.Select(p => Expand(format, x.S, x.W, p)))));
    }

    private CallResult NewWindow(string socket, List<string> args)
    {
        if (Flags.Parse(args, "abdkPS", "cenFt", out var error) is not { } f) return CallResult.Fail(error!);
        if (Server(socket) is not { } server) return NoServer(socket);
        if (f.Value('t') is not { } target) return CallResult.Fail("new-window: kein Ziel (-t)");
        if (FindSession(server, target) is not { } session) return CallResult.Fail($"can't find session: {target}");
        var command = string.Join(' ', f.Positional);
        var window = CreateWindow(server, f.Value('n') ?? DefaultWindowName(command), command);
        session.Windows.Add(window);
        _changed = true;
        return f.Has('P')
            ? CallResult.Ok(Expand(f.Value('F') ?? "#{session_name}:#{window_index}.#{pane_index}", session, window, window.Panes[0]) + "\n")
            : CallResult.Ok();
    }

    private CallResult SplitWindow(string socket, List<string> args)
    {
        if (Flags.Parse(args, "bdfhIvPZ", "celptF", out var error) is not { } f) return CallResult.Fail(error!);
        if (Server(socket) is not { } server) return NoServer(socket);
        if (f.Value('t') is not { } target) return CallResult.Fail("split-window: kein Ziel (-t)");
        if (FindPane(server, target) is not { } found) return CallResult.Fail($"can't find pane: {target}");
        var pane = new TmuxPane { Id = "%" + server.NextPane++.ToString(CultureInfo.InvariantCulture), Command = string.Join(' ', f.Positional) };
        var index = found.W.Panes.IndexOf(found.P);
        found.W.Panes.Insert(f.Has('b') ? index : index + 1, pane);
        _changed = true;
        return f.Has('P')
            ? CallResult.Ok(Expand(f.Value('F') ?? "#{session_name}:#{window_index}.#{pane_index}", found.S, found.W, pane) + "\n")
            : CallResult.Ok();
    }

    private CallResult SetOption(string socket, List<string> args)
    {
        if (Flags.Parse(args, "aFgopqsuUw", "t", out var error) is not { } f) return CallResult.Fail(error!);
        var option = f.Positional.FirstOrDefault();
        var value = string.Join(' ', f.Positional.Skip(1));
        if (option is null) { log.Notes.Add("set-option ohne Option"); return CallResult.Ok(); }
        var target = f.Value('t');
        var server = Server(socket);
        if (target is null || server is null) { log.Notes.Add("set-option ohne bekanntes Ziel (nichts gemerkt)"); return CallResult.Ok(); }
        if (f.Has('p'))
        {
            if (FindPane(server, target) is { } p) { p.P.Options[option] = value; _changed = true; }
            else log.Notes.Add($"set-option -p: Pane {target} unbekannt");
        }
        else if (FindWindow(server, target) is { } w) { w.W.Options[option] = value; _changed = true; }
        else log.Notes.Add($"set-option: Ziel {target} unbekannt");
        return CallResult.Ok();
    }

    private CallResult SelectPane(string socket, List<string> args)
    {
        if (Flags.Parse(args, "DdeLlMmRUZ", "Tt", out var error) is not { } f) return CallResult.Fail(error!);
        if (f.Value('T') is { } title && f.Value('t') is { } target && Server(socket) is { } server)
        {
            if (FindPane(server, target) is { } p) { p.P.Title = title; _changed = true; }
            else log.Notes.Add($"select-pane: Pane {target} unbekannt");
        }
        return CallResult.Ok();
    }

    private CallResult SelectLayout(string socket, List<string> args)
    {
        if (Flags.Parse(args, "Enop", "t", out var error) is not { } f) return CallResult.Fail(error!);
        if (f.Value('t') is { } target && Server(socket) is { } server)
        {
            if (FindWindow(server, target) is { } w) { w.W.Layout = f.Positional.FirstOrDefault(); _changed = true; }
            else log.Notes.Add($"select-layout: Ziel {target} unbekannt");
        }
        return CallResult.Ok();
    }

    private CallResult RespawnPane(string socket, List<string> args)
    {
        if (Flags.Parse(args, "k", "cet", out var error) is not { } f) return CallResult.Fail(error!);
        if (Server(socket) is not { } server) return NoServer(socket);
        if (f.Value('t') is not { } target) return CallResult.Fail("respawn-pane: kein Ziel (-t)");
        if (FindPane(server, target) is not { } found) return CallResult.Fail($"can't find pane: {target}");
        var pane = found.P;
        pane.Respawns++;
        _changed = true;
        var line = f.Positional.Count == 1 ? f.Positional[0] : null;
        var parse = line is null ? null : TeammateLaunchLine.Parse(line);
        log.Launch = log.DescribeLaunch(line, f.Positional.Count, parse);
        if (mode != ProbeMode.Start)
        {
            log.Notes.Add($"Lauf {ProbeContext.ModeName(mode)}: Startzeile nur protokolliert, kein Start");
            pane.Command = "(nur protokolliert)";
            return CallResult.Ok();
        }
        if (f.Has('c') || f.Has('e')) return CallResult.Fail("respawn-pane: -c und -e nicht unterstützt (Ersatz der Messung E1)");
        if (line is null || parse is null) return CallResult.Fail("respawn-pane: erwartet genau eine Startzeile");
        if (!parse.Recognized) return CallResult.Fail($"respawn-pane: Startzeile nicht erkannt ({parse.Reason})");
        var launch = parse.Line!;
        if (CheckStartable(launch, out var program, out var directory) is { } refused) return CallResult.Fail("respawn-pane: " + refused);

        if (pane.Teammate is int previous && previous < _state.Started.Count && _state.Started[previous] is { EndedAt: null } old &&
            NativeProcess.IsSameAndAlive(old.Pid, old.CreationFileTimeUtc))
        {
            if (!f.Has('k')) return CallResult.Fail($"pane {pane.Id} still active");
            log.Kill = EndTeammate(old, "respawn-pane -k");
        }

        var environment = launch.BuildEnvironment(CurrentEnvironment());
        var name = launch.OptionValue("--agent-name") ?? "?";
        var started = NativeProcess.Start(program, launch.Arguments, environment, directory,
            $"E1 Teammate {name} ({pane.Id})", out var startError);
        if (started is not { } s) return CallResult.Fail($"respawn-pane: Start von claude.exe gescheitert (Fehler {startError})");
        var record = new TeammateRecord
        {
            Socket = socket,
            Pane = pane.Id,
            Pid = s.Pid,
            CreationFileTimeUtc = s.Creation,
            StartedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
            AgentName = launch.OptionValue("--agent-name"),
            AgentId = launch.OptionValue("--agent-id"),
            Program = program,
            WorkingDirectory = directory,
        };
        _state.Started.Add(record);
        pane.Teammate = _state.Started.Count - 1;
        pane.Command = $"claude.exe (Teammate {name})";
        log.Teammate = new JsonObject
        {
            ["pid"] = s.Pid,
            ["creationFileTimeUtc"] = s.Creation,
            ["agentName"] = record.AgentName,
            ["agentId"] = record.AgentId,
            ["environmentCount"] = environment.Count,
            ["removedByEmpty"] = new JsonArray(launch.Assignments.Where(a => a.Value.Length == 0)
                .Select(a => (JsonNode?)JsonValue.Create(a.Name)).ToArray()),
        };
        return CallResult.Ok();
    }

    private CallResult KillPane(string socket, List<string> args)
    {
        if (Flags.Parse(args, "a", "t", out var error) is not { } f) return CallResult.Fail(error!);
        if (f.Has('a')) return CallResult.Fail("kill-pane: -a nicht unterstützt (Ersatz der Messung E1)");
        if (Server(socket) is not { } server) return NoServer(socket);
        if (f.Value('t') is not { } target) return CallResult.Fail("kill-pane: kein Ziel (-t)");
        if (FindPane(server, target) is not { } found) return CallResult.Fail($"can't find pane: {target}");
        if (found.P.Teammate is int index && index < _state.Started.Count && _state.Started[index] is { EndedAt: null } record)
            log.Kill = EndTeammate(record, "kill-pane");
        else
            log.Kill = new JsonObject { ["teammate"] = false };
        found.W.Panes.Remove(found.P);
        if (found.W.Panes.Count == 0) found.S.Windows.Remove(found.W);
        if (found.S.Windows.Count == 0) server.Sessions.Remove(found.S);
        if (server.Sessions.Count == 0) _state.Servers.Remove(socket);
        _changed = true;
        return CallResult.Ok();
    }

    // --- Hilfen ----------------------------------------------------------------------------------------------------------

    /// <summary>Darf diese Zeile in Lauf B starten? null = ja (mit den geprüften Pfaden für den Start), sonst der Grund
    /// (Kopf der Datei, „Schutz in Lauf B“). Erst alle Prüfungen ohne Dateizugriff – Programm und Arbeitsordner nur als
    /// lokale, vollständige Laufwerkspfade (UrlPolicy.CheckLocalPath: reine Zeichenkettenarbeit, sperrt UNC, \\?\, \\.\
    /// und relative Pfade) –, erst danach File.Exists und Directory.Exists.</summary>
    private static string? CheckStartable(TeammateLaunchLine launch, out string program, out string directory)
    {
        program = "";
        directory = "";
        if (UrlPolicy.CheckLocalPath(launch.Program) is not { } checkedProgram ||
            !string.Equals(Path.GetFileName(checkedProgram), "claude.exe", StringComparison.OrdinalIgnoreCase))
            return "nur claude.exe als vollständiger lokaler Laufwerkspfad";
        if (UrlPolicy.CheckLocalPath(launch.WorkingDirectory) is not { } checkedDirectory)
            return "Arbeitsordner ist kein vollständiger lokaler Laufwerkspfad";
        if (!ProbeContext.IsUnder(checkedDirectory, ProbeContext.ScratchRoots("Cockpit Prüfung")))
            return "Arbeitsordner nur unter %TEMP%\\Cockpit Prüfung";
        if (!launch.HasOption("--agent-id") || !launch.HasOption("--agent-name"))
            return "keine Teammate-Zeile (--agent-id und --agent-name fehlen)";
        if (launch.HasOption("--dangerously-skip-permissions") || launch.HasOption("--allow-dangerously-skip-permissions") ||
            string.Equals(launch.OptionValue("--permission-mode"), "bypassPermissions", StringComparison.OrdinalIgnoreCase))
            return "keine Teammates mit übersprungenen Freigaben (Messung E1)";
        if (!File.Exists(checkedProgram)) return "claude.exe nicht gefunden";
        if (!Directory.Exists(checkedDirectory)) return "Arbeitsordner fehlt";
        program = checkedProgram;
        directory = checkedDirectory;
        return null;
    }

    private static JsonObject EndTeammate(TeammateRecord record, string by)
    {
        var (outcome, descendants) = NativeProcess.KillTree(record.Pid, record.CreationFileTimeUtc);
        record.EndedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
        record.EndedBy = $"{by} ({outcome})";
        return new JsonObject
        {
            ["teammate"] = true,
            ["pid"] = record.Pid,
            ["agentName"] = record.AgentName,
            ["outcome"] = outcome.ToString(),
            ["descendants"] = descendants,
            ["by"] = by,
        };
    }

    private static IEnumerable<KeyValuePair<string, string>> CurrentEnvironment()
    {
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            if (e.Key is string name && e.Value is string value) yield return new(name, value);
        }
    }

    private TmuxServer? Server(string socket) => _state.Servers.GetValueOrDefault(socket);

    private static CallResult NoServer(string socket) => CallResult.Fail($"no server running on {socket}");

    private static TmuxWindow CreateWindow(TmuxServer server, string name, string command)
        => new()
        {
            Id = "@" + server.NextWindow++.ToString(CultureInfo.InvariantCulture),
            Name = name,
            Panes = [new TmuxPane { Id = "%" + server.NextPane++.ToString(CultureInfo.InvariantCulture), Command = command }],
        };

    private static string DefaultWindowName(string command)
    {
        var first = command.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return first is null ? "sh" : Path.GetFileNameWithoutExtension(first);
    }

    private static string Lines(IEnumerable<string> lines)
    {
        var text = string.Join('\n', lines);
        return text.Length == 0 ? "" : text + "\n";
    }

    private string Expand(string format, TmuxSession session, TmuxWindow window, TmuxPane? pane)
        => FormatVariable().Replace(format, m => m.Groups[1].Value switch
        {
            "pane_id" => pane?.Id ?? "",
            "pane_index" => pane is null ? "" : window.Panes.IndexOf(pane).ToString(CultureInfo.InvariantCulture),
            "pane_title" => pane?.Title ?? "",
            "pane_pid" => pane?.Teammate is int i && i < _state.Started.Count ? _state.Started[i].Pid.ToString(CultureInfo.InvariantCulture) : "",
            "window_id" => window.Id,
            "window_index" => session.Windows.IndexOf(window).ToString(CultureInfo.InvariantCulture),
            "window_name" => window.Name,
            "window_panes" => window.Panes.Count.ToString(CultureInfo.InvariantCulture),
            "session_name" => session.Name,
            var other => Unknown(other),
        });

    private string Unknown(string variable)
    {
        if (!log.UnknownFormats.Contains(variable)) log.UnknownFormats.Add(variable);
        return "";
    }

    // Ziele: Sitzung „S“ oder „=S“ (ein „:…“ dahinter zählt nicht); Fenster „S:W“ (Name, Index oder @N; ohne „:“ das
    // erste Fenster), „@N“ oder „%N“ (Fenster der Pane); Pane „%N“ oder „S:W[.index]“ (ohne Index die erste Pane).

    private static TmuxSession? FindSession(TmuxServer server, string target)
    {
        var t = target.StartsWith('=') ? target[1..] : target;
        var colon = t.IndexOf(':');
        if (colon >= 0) t = t[..colon];
        return server.Sessions.FirstOrDefault(s => s.Name == t);
    }

    private static (TmuxSession S, TmuxWindow W)? FindWindow(TmuxServer server, string target)
    {
        if (target.StartsWith('%')) return FindPane(server, target) is { } p ? (p.S, p.W) : null;
        if (target.StartsWith('@')) return WindowById(server, target);
        if (FindSession(server, target) is not { } session) return null;
        var colon = target.IndexOf(':');
        var part = colon < 0 ? "" : target[(colon + 1)..];
        var dot = part.IndexOf('.');
        if (dot >= 0) part = part[..dot];
        TmuxWindow? window;
        if (part.Length == 0) window = session.Windows.FirstOrDefault();
        else if (part.StartsWith('@')) window = session.Windows.FirstOrDefault(w => w.Id == part);
        else if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            window = index < session.Windows.Count ? session.Windows[index] : null;
        else window = session.Windows.FirstOrDefault(w => w.Name == part);
        return window is null ? null : (session, window);
    }

    private static (TmuxSession S, TmuxWindow W, TmuxPane P)? FindPane(TmuxServer server, string target)
    {
        if (target.StartsWith('%'))
        {
            foreach (var s in server.Sessions)
                foreach (var w in s.Windows)
                    foreach (var p in w.Panes)
                        if (p.Id == target) return (s, w, p);
            return null;
        }
        if (FindWindow(server, target) is not { } found) return null;
        var colon = target.IndexOf(':');
        var part = colon < 0 ? "" : target[(colon + 1)..];
        var dot = part.IndexOf('.');
        if (dot < 0) return found.W.Panes.Count > 0 ? (found.S, found.W, found.W.Panes[0]) : null;
        if (!int.TryParse(part[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= found.W.Panes.Count)
            return null;
        return (found.S, found.W, found.W.Panes[index]);
    }

    private static (TmuxSession S, TmuxWindow W)? WindowById(TmuxServer server, string id)
    {
        foreach (var s in server.Sessions)
            foreach (var w in s.Windows)
                if (w.Id == id) return (s, w);
        return null;
    }
}

/// <summary>Globale Optionen von tmux (Kopf von TmuxRunner.cs).</summary>
internal sealed class GlobalOptions
{
    internal bool Version { get; private set; }
    internal string? Socket { get; private set; }
    internal string? Error { get; private set; }
    internal string? Command { get; private set; }
    internal List<string> Arguments { get; } = [];

    internal static GlobalOptions Parse(string[] argv)
    {
        var g = new GlobalOptions();
        var i = 0;
        for (; i < argv.Length; i++)
        {
            var a = argv[i];
            if (a == "--") { i++; break; }
            if (a.Length < 2 || a[0] != '-') break;
            // Unterstützt sind nur -V und -L; im Bündel zählt deshalb das erste Zeichen: -V… gibt die Version aus
            // (tmux gibt sie sofort aus), -L… nimmt den Rest oder das nächste Wort als Namen, alles andere ist ein Fehler.
            var flag = a[1];
            if (flag == 'V') { g.Version = true; return g; }
            if (flag != 'L')
            {
                g.Error = flag is 'S' or 'f' or 'u'
                    ? $"globale Option -{flag} nicht unterstützt (Ersatz der Messung E1)"
                    : $"unbekannte globale Option -{flag}";
                return g;
            }
            string? value = a.Length > 2 ? a[2..] : i + 1 < argv.Length ? argv[++i] : null;
            if (value is null) { g.Error = "-L ohne Namen"; return g; }
            g.Socket = value;
        }
        if (i < argv.Length)
        {
            g.Command = argv[i];
            g.Arguments.AddRange(argv.Skip(i + 1));
        }
        return g;
    }
}

/// <summary>Optionen eines Befehls nach getopt (bis zum ersten Nicht-Optionswort oder --).</summary>
internal sealed class Flags
{
    private readonly Dictionary<char, string?> _values = [];

    internal List<string> Positional { get; } = [];

    internal bool Has(char flag) => _values.ContainsKey(flag);

    internal string? Value(char flag) => _values.GetValueOrDefault(flag);

    internal static Flags? Parse(List<string> args, string boolFlags, string valueFlags, out string? error)
    {
        error = null;
        var f = new Flags();
        var i = 0;
        for (; i < args.Count; i++)
        {
            var a = args[i];
            if (a == "--") { i++; break; }
            if (a.Length < 2 || a[0] != '-') break;
            for (var k = 1; k < a.Length; k++)
            {
                var flag = a[k];
                if (boolFlags.Contains(flag)) { f._values[flag] = null; continue; }
                if (valueFlags.Contains(flag))
                {
                    string? value = k + 1 < a.Length ? a[(k + 1)..] : i + 1 < args.Count ? args[++i] : null;
                    if (value is null) { error = $"Option -{flag} ohne Wert"; return null; }
                    f._values[flag] = value;
                    break;
                }
                error = $"unknown flag -{flag}";
                return null;
            }
        }
        f.Positional.AddRange(args.Skip(i));
        return f;
    }
}
