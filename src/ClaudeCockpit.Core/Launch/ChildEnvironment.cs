// ChildEnvironment.cs
// Stand: 2026-11-07
using System.Collections;
using System.Text;

namespace ClaudeCockpit.Core.Launch;

/// <summary>Eine Variable der Gruppe 3: entfernt nur beim Start aus einer Claude-Sitzung und nur, wenn der geerbte
/// Wert genau <see cref="Value"/> ist; <c>null</c> = jeder Wert.</summary>
public sealed record ToolVariable(string Name, string? Value);

/// <summary>Ergebnis von <see cref="ChildEnvironment.Sanitize"/>: die bereinigte Umgebung und die Namen der entfernten
/// Variablen (Schreibweise der Listen, sortiert ordinal; nie Werte).</summary>
public sealed record SanitizedEnvironment(IReadOnlyDictionary<string, string> Variables, IReadOnlyList<string> Removed);

public enum ToolKind { Editor, Git, ClaudeCli }

public static class ChildEnvironment
{
    /// <summary>Gruppe 1, immer entfernt: Sitzungskennungen, die Claude seinen Kindprozessen setzt.</summary>
    public static IReadOnlyList<string> SessionVariables { get; } =
    [
        "CLAUDECODE", "CLAUDE_CODE_CHILD_SESSION", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_SESSION_ID",
        "CLAUDE_CODE_SESSION_ATTENDED", "CLAUDE_PID", "CLAUDE_CODE_MESSAGING_SOCKET", "CLAUDE_CODE_MESSAGING_TOKEN",
        "CLAUDE_CODE_BRIDGE_SESSION_ID", "CLAUDE_CODE_EXECPATH", "CLAUDE_EFFORT", "CLAUDE_CODE_INVOKED_SKILLS",
        "CLAUDE_CODE_SESSION_KIND", "CLAUDE_JOB_DIR",
    ];

    /// <summary>Gruppe 2, immer entfernt: Kennungen anderer Terminals und IDEs (<c>CLAUDE_CODE_SSE_PORT</c> setzt die
    /// IDE, nicht Claude) und ein geerbtes <c>WT_SESSION</c>.</summary>
    public static IReadOnlyList<string> TerminalVariables { get; } =
    [
        "TERM_PROGRAM", "TERM_PROGRAM_VERSION", "CLAUDE_CODE_SSE_PORT", "FORCE_CODE_TERMINAL", "TERMINAL_EMULATOR",
        "ITERM_SESSION_ID", "KITTY_WINDOW_ID", "ConEmuANSI", "ConEmuPID", "ConEmuTask", "VTE_VERSION", "ZED_TERM",
        "TMUX", "TMUX_PANE", "TERM", "WT_PROFILE_ID", "WT_SESSION",
    ];

    /// <summary>Gruppe 3: Werte, die Claudes Werkzeuge setzen; entfernt nur beim Start aus einer Claude-Sitzung und nur
    /// mit genau diesem Wert (<c>null</c> = jeder).</summary>
    public static IReadOnlyList<ToolVariable> ClaudeToolVariables { get; } =
    [
        new("NO_COLOR", "1"),
        new("PYTHONIOENCODING", "utf-8:surrogateescape"),
        new("GIT_EDITOR", "true"),
        new("SHELL", null),
        new("TRACEPARENT", null),
    ];

    /// <summary>Geerbt (mit Wert) heißt: Das Cockpit wurde aus einer Claude-Sitzung gestartet.</summary>
    public static IReadOnlyList<string> ParentSessionMarkers { get; } = ["CLAUDE_CODE_CHILD_SESSION", "CLAUDE_PID"];

    /// <summary>Entfernt die drei Gruppen aus <paramref name="parent"/>; setzt nichts.</summary>
    public static SanitizedEnvironment Sanitize(IReadOnlyDictionary<string, string?> parent)
    {
        ArgumentNullException.ThrowIfNull(parent);

        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in parent)
        {
            if (string.IsNullOrEmpty(name) || value is null) continue;
            Set(env, name, value);
        }

        // Zuerst feststellen, ob das Cockpit aus einer Claude-Sitzung kommt: Die Marker selbst stehen in Gruppe 1.
        var fromClaudeSession = ParentSessionMarkers.Any(env.ContainsKey);

        var removed = new List<string>();
        foreach (var name in SessionVariables.Concat(TerminalVariables))
        {
            if (env.Remove(name)) removed.Add(name);
        }
        if (fromClaudeSession)
        {
            foreach (var tool in ClaudeToolVariables)
            {
                if (env.TryGetValue(tool.Name, out var value)
                    && (tool.Value is null || string.Equals(value, tool.Value, StringComparison.Ordinal)))
                {
                    env.Remove(tool.Name);
                    removed.Add(tool.Name);
                }
            }
        }

        removed.Sort(StringComparer.Ordinal);
        return new SanitizedEnvironment(env.AsReadOnly(), removed.AsReadOnly());
    }

    public static IReadOnlyDictionary<string, string> Build(
        IReadOnlyDictionary<string, string?> parent,
        bool emulateWindowsTerminal,
        Func<Guid> newGuid)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(newGuid);

        var env = new Dictionary<string, string>(Sanitize(parent).Variables, StringComparer.OrdinalIgnoreCase);
        Set(env, "CLAUDE_COCKPIT", "1");
        Set(env, "COLORTERM", "truecolor");
        if (emulateWindowsTerminal)
            Set(env, "WT_SESSION", newGuid().ToString());

        return env.AsReadOnly();
    }

    /// <summary>Für git-Läufe des Cockpits entfernt: Variablen, die git auf ein anderes Repository,
    /// einen anderen Index oder fremde Objekte lenken (eine Claude-Sitzung oder ein Hook kann sie geerbt haben).</summary>
    public static IReadOnlyList<string> GitRepositoryVariables { get; } =
    [
        "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_NAMESPACE",
    ];

    /// <summary>
    /// Umgebung für ein Werkzeug des Cockpits (Editor, git): <see cref="Sanitize"/>, dann je Art –
    /// Editor: ohne <c>ELECTRON_RUN_AS_NODE</c>;
    /// git: ohne <see cref="GitRepositoryVariables"/>, dazu <c>GIT_TERMINAL_PROMPT=0</c> (nie eine Anmeldefrage) und
    /// <c>GIT_LITERAL_PATHSPECS=1</c>, beide ersetzen geerbte; Claude-CLI: nur
    /// <see cref="Sanitize"/>. Setzt nie <c>CLAUDE_COCKPIT</c>, <c>COLORTERM</c> oder <c>WT_SESSION</c> (die gelten nur
    /// für Claude im Terminal, <see cref="Build"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> ForTool(IReadOnlyDictionary<string, string?> parent, ToolKind kind)
    {
        ArgumentNullException.ThrowIfNull(parent);

        var env = new Dictionary<string, string>(Sanitize(parent).Variables, StringComparer.OrdinalIgnoreCase);
        switch (kind)
        {
            case ToolKind.Editor:
                env.Remove("ELECTRON_RUN_AS_NODE");
                break;
            case ToolKind.Git:
                foreach (var name in GitRepositoryVariables) env.Remove(name);
                Set(env, "GIT_TERMINAL_PROMPT", "0");
                Set(env, "GIT_LITERAL_PATHSPECS", "1");
                break;
            case ToolKind.ClaudeCli:
                break;   // nur Sanitize (Kopf)
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unbekannte Art eines Werkzeugs.");
        }
        return env.AsReadOnly();
    }

    /// <summary>Umgebungsblock für CreateProcessW (CREATE_UNICODE_ENVIRONMENT).</summary>
    public static string ToBlock(IReadOnlyDictionary<string, string> env)
    {
        ArgumentNullException.ThrowIfNull(env);

        var names = env.Keys.ToArray();
        Array.Sort(names, StringComparer.OrdinalIgnoreCase);

        if (names.Length == 0)
            return "\0\0"; // leerer Block: zwei Null-Zeichen (aus Build kommt er nie leer)

        var block = new StringBuilder();
        foreach (var name in names)
            block.Append(name).Append('=').Append(env[name]).Append('\0');
        block.Append('\0');
        return block.ToString();
    }

    /// <summary>Umgebung des eigenen Prozesses als Wörterbuch (Namen ohne Beachtung der Groß-/Kleinschreibung).</summary>
    public static IReadOnlyDictionary<string, string?> FromCurrentProcess()
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name)
                result[name] = entry.Value as string;
        }
        return result.AsReadOnly();
    }

    // Entfernen und neu eintragen, damit auch die Schreibweise des Namens die neue ist.
    private static void Set(Dictionary<string, string> env, string name, string value)
    {
        env.Remove(name);
        env[name] = value;
    }
}
