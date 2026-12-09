// TeammateLaunchLine.cs – Startzeile eines Teammates im externen tmux-Modus zerlegen
// Zweck: Claude Code 2.1.325 startet einen Teammate im Terminal über „respawn-pane -k -t %N -- '<zeile>'“; die Zeile
//        ist ein Befehl für eine POSIX-Shell der Form
//            cd '<ordner der sitzung>' && env NAME=WERT … '<claude.exe>' <argumente>. Ein Ersatz für tmux startet claude.exe ohne Shell
//        und braucht dafür Arbeitsordner, Zuweisungen, Programm und Argumente.
// Stand: 2026-11-15
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Teammates;

/// <summary>Zuweisung aus <c>env NAME=WERT</c>; <see cref="Value"/> leer bei <c>NAME=''</c> bzw. <c>NAME=</c>.</summary>
public sealed record LaunchAssignment(string Name, string Value);

/// <summary>Ergebnis von <see cref="TeammateLaunchLine.Parse"/>: die zerlegte Zeile oder der Grund, warum sie nicht
/// erkannt ist.</summary>
public sealed record TeammateLaunchParse(TeammateLaunchLine? Line, string? Reason)
{
    public bool Recognized => Line is not null;
}

/// <summary>Zerlegte Startzeile eines Teammates (Kopf der Datei).</summary>
public sealed partial class TeammateLaunchLine
{
    /// <summary>Namen, deren Werte ins Protokoll dürfen (Schalter und Kennungen ohne Geheimnis).</summary>
    public static readonly IReadOnlySet<string> LoggableVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "CLAUDECODE",
        "CLAUDE_CODE_EXPERIMENTAL_AGENT_TEAMS",
        "CLAUDE_CODE_TASK_LIST_ID",
        "CLAUDE_CODE_HOST_GATEWAY_LINEAGE",
        "CLAUDE_CODE_EVEN_MORE_DANGEROUSLY_SKIP_PERMISSIONS",
        "CLAUDE_CODE_SUBAGENT_MODEL",
        "DISABLE_TELEMETRY",
    };

    /// <summary>Optionen, deren Wert nie ins Protokoll kommt.</summary>
    public static readonly IReadOnlyList<string> SecretOptions =
        ["--lead-verify-key", "--mcp-config", "--managed-settings", "--plugin-url"];

    private static readonly string[] HiddenEnvironment = ["TMUX", "TMUX_PANE"];

    private TeammateLaunchLine(string workingDirectory, IReadOnlyList<LaunchAssignment> assignments, string program,
        IReadOnlyList<string> arguments)
    {
        WorkingDirectory = workingDirectory;
        Assignments = assignments;
        Program = program;
        Arguments = arguments;
    }

    /// <summary>Ordner aus <c>cd '…'</c>, wörtlich.</summary>
    public string WorkingDirectory { get; }

    /// <summary>Zuweisungen aus <c>env …</c> in ihrer Reihenfolge.</summary>
    public IReadOnlyList<LaunchAssignment> Assignments { get; }

    /// <summary>Erstes Wort nach den Zuweisungen, wörtlich (z. B. der Pfad von claude.exe).</summary>
    public string Program { get; }

    /// <summary>Alle Wörter nach dem Programm.</summary>
    public IReadOnlyList<string> Arguments { get; }

    /// <summary>Zerlegt <paramref name="line"/> nach den Regeln im Kopf der Datei.</summary>
    public static TeammateLaunchParse Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return Fail("leere Zeile");
        var tokens = new List<Token>();
        var error = Tokenize(line, tokens);
        if (error is not null) return Fail(error);

        if (tokens.Count < 5 || tokens[0].IsOperator || tokens[0].Text != "cd")
            return Fail($"erwartet „cd ‹ordner› && env …“, gefunden: „{Describe(tokens, 0)}“");
        if (tokens[1].IsOperator) return Fail("cd ohne Ordner");
        var folder = tokens[1].Text;
        if (folder.Length == 0) return Fail("cd mit leerem Ordner");
        if (folder.StartsWith('-')) return Fail($"cd-Option „{folder}“ wird nicht unterstützt");
        if (!tokens[2].IsOperator) return Fail("cd mit mehr als einem Ordner");
        if (tokens[3].IsOperator || tokens[3].Text != "env")
            return Fail($"nach „&&“ erwartet „env“, gefunden: „{Describe(tokens, 3)}“");

        var assignments = new List<LaunchAssignment>();
        var i = 4;
        for (; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.IsOperator) return Fail("Operator „&&“ vor dem Programm");
            var eq = t.Text.IndexOf('=');
            if (eq < 0)
            {
                if (t.Text.StartsWith('-')) return Fail($"env-Option „{t.Text}“ wird nicht unterstützt");
                break;
            }
            var name = t.Text[..eq];
            if (!IsName(name)) return Fail($"Zuweisung mit ungültigem Namen „{name}“");
            if (HiddenEnvironment.Contains(name, StringComparer.OrdinalIgnoreCase))
                return Fail($"TMUX oder TMUX_PANE in den Zuweisungen („{name}“)");
            assignments.Add(new LaunchAssignment(name, t.Text[(eq + 1)..]));
        }
        if (i >= tokens.Count) return Fail("kein Programm nach den Zuweisungen");
        var program = tokens[i].Text;
        if (program.Length == 0) return Fail("leeres Programm");

        var arguments = new List<string>();
        for (i++; i < tokens.Count; i++)
        {
            if (tokens[i].IsOperator) return Fail("weiterer Operator „&&“ nach dem Programm");
            arguments.Add(tokens[i].Text);
        }
        return new TeammateLaunchParse(
            new TeammateLaunchLine(folder, assignments.AsReadOnly(), program, arguments.AsReadOnly()), null);
    }

    /// <summary>Wert der Option <paramref name="option"/> (<c>--name wert</c> oder <c>--name=wert</c>, erstes
    /// Vorkommen); null, wenn sie fehlt oder kein Wert folgt.</summary>
    public string? OptionValue(string option)
    {
        for (var i = 0; i < Arguments.Count; i++)
        {
            var a = Arguments[i];
            if (a == option) return i + 1 < Arguments.Count ? Arguments[i + 1] : null;
            if (a.Length > option.Length && a[option.Length] == '=' && a.StartsWith(option, StringComparison.Ordinal))
                return a[(option.Length + 1)..];
        }
        return null;
    }

    /// <summary>Steht die Option <paramref name="option"/> (ganzer Name, auch <c>--name=…</c>) in den Argumenten?</summary>
    public bool HasOption(string option)
        => Arguments.Any(a => a == option ||
            (a.Length > option.Length && a[option.Length] == '=' && a.StartsWith(option, StringComparison.Ordinal)));

    /// <summary>Umgebung des Teammates: <paramref name="inherited"/> plus Zuweisungen (Kopf der Datei).</summary>
    public Dictionary<string, string> BuildEnvironment(IEnumerable<KeyValuePair<string, string>> inherited)
    {
        ArgumentNullException.ThrowIfNull(inherited);
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in inherited)
        {
            if (!string.IsNullOrEmpty(name)) env[name] = value;
        }
        foreach (var a in Assignments)
        {
            if (a.Value.Length == 0) env.Remove(a.Name);
            else env[a.Name] = a.Value;
        }
        foreach (var name in HiddenEnvironment) env.Remove(name);
        return env;
    }

    /// <summary>Zuweisungen fürs Protokoll: „NAME=wert“ nur für <see cref="LoggableVariables"/>, „NAME=''“ bei leerem
    /// Wert, sonst „NAME=&lt;n Zeichen&gt;“.</summary>
    public IReadOnlyList<string> AssignmentsForLog()
        => Assignments.Select(a => a.Value.Length == 0 ? $"{a.Name}=''"
            : LoggableVariables.Contains(a.Name) ? $"{a.Name}={a.Value}"
            : $"{a.Name}={Hidden(a.Value.Length)}").ToList().AsReadOnly();

    /// <summary>Argumente fürs Protokoll: Werte von <see cref="SecretOptions"/> als „&lt;n Zeichen&gt;“.</summary>
    public IReadOnlyList<string> ArgumentsForLog()
    {
        var result = new List<string>(Arguments.Count);
        for (var i = 0; i < Arguments.Count; i++)
        {
            var a = Arguments[i];
            var secret = SecretOptions.FirstOrDefault(o => a == o ||
                (a.Length > o.Length && a[o.Length] == '=' && a.StartsWith(o, StringComparison.Ordinal)));
            if (secret is null) { result.Add(a); continue; }
            if (a == secret)
            {
                result.Add(a);
                if (i + 1 < Arguments.Count) result.Add(Hidden(Arguments[++i].Length));
            }
            else
            {
                result.Add($"{secret}={Hidden(a.Length - secret.Length - 1)}");
            }
        }
        return result.AsReadOnly();
    }

    /// <summary>Beliebiger Text fürs Protokoll ohne geheime Werte (Regeln im Kopf der Datei).</summary>
    public static string RedactForLog(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var withoutOptions = SecretOptionPattern().Replace(text, m => m.Groups[1].Value + m.Groups[2].Value + Hidden(m.Groups[3].Length));
        return AssignmentPattern().Replace(withoutOptions, m =>
        {
            var name = m.Groups[1].Value;
            var raw = m.Groups[2].Value;
            if (raw.Length == 0 || raw == "''" || raw == "\"\"") return m.Value;
            var hide = (UpperName().IsMatch(name) && !LoggableVariables.Contains(name)) || SensitiveWord().IsMatch(name);
            return hide ? $"{name}={Hidden(raw.Length)}" : m.Value;
        });
    }

    // Wert eines Shell-Wortes: '…', "…" (mit \-Escapes), \x oder ein Zeichen außer Leerraum, Anführungszeichen und \.
    private const string WordValue = """(?:'[^']*'|"(?:[^"\\]|\\.)*"|\\.|[^\s'"\\])""";

    [GeneratedRegex("""(?<![A-Za-z0-9_-])([A-Za-z_][A-Za-z0-9_]*)=(""" + WordValue + "*)")]
    private static partial Regex AssignmentPattern();

    [GeneratedRegex("(--lead-verify-key|--mcp-config|--managed-settings|--plugin-url)(=|[ \t]+)(" + WordValue + "+)")]
    private static partial Regex SecretOptionPattern();

    [GeneratedRegex("^[A-Z_][A-Z0-9_]*$")]
    private static partial Regex UpperName();

    [GeneratedRegex("KEY|TOKEN|SECRET|PASSWORD|PASSWD|AUTH|CREDENTIAL|COOKIE|SESSION|PROXY|PRIVATE", RegexOptions.IgnoreCase)]
    private static partial Regex SensitiveWord();

    private static string Hidden(int length) => $"<{length} Zeichen>";

    private static TeammateLaunchParse Fail(string reason) => new(null, reason);

    private static bool IsName(string name)
        => name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') &&
           name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    /// <summary>Zeichen, die Claudes Qr ohne Anführungszeichen lässt.</summary>
    private static bool IsSafe(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '/' or ':' or '=' or '@' or '+' or ',' or '-';

    private static string Describe(List<Token> tokens, int index)
        => index < tokens.Count ? (tokens[index].IsOperator ? "&&" : tokens[index].Text) : "(Ende)";

    private readonly record struct Token(bool IsOperator, string Text);

    /// <summary>Zerlegt in Wörter und den Operator &amp;&amp;; Rückgabe: Grund, wenn die Zeile nicht erkannt ist.</summary>
    private static string? Tokenize(string line, List<Token> tokens)
    {
        for (var k = 0; k < line.Length; k++)
        {
            if (char.IsControl(line[k]) && line[k] != '\t') return $"Steuerzeichen an Stelle {k + 1}";
        }
        var word = new StringBuilder();
        var inWord = false;
        var i = 0;
        void Flush()
        {
            if (!inWord) return;
            tokens.Add(new Token(false, word.ToString()));
            word.Clear();
            inWord = false;
        }
        while (i < line.Length)
        {
            var c = line[i];
            if (c is ' ' or '\t')
            {
                Flush();
                i++;
            }
            else if (c == '\'')
            {
                var end = line.IndexOf('\'', i + 1);
                if (end < 0) return $"einfaches Anführungszeichen ohne Ende (ab Stelle {i + 1})";
                word.Append(line, i + 1, end - i - 1);
                inWord = true;
                i = end + 1;
            }
            else if (c == '"')
            {
                var start = i;
                inWord = true;
                i++;
                while (true)
                {
                    if (i >= line.Length) return $"doppeltes Anführungszeichen ohne Ende (ab Stelle {start + 1})";
                    var d = line[i];
                    if (d == '"') { i++; break; }
                    if (d == '\\' && i + 1 < line.Length && line[i + 1] is '$' or '`' or '"' or '\\')
                    {
                        word.Append(line[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (d is '$' or '`') return $"Ersetzung ({d}) in doppelten Anführungszeichen an Stelle {i + 1}";
                    word.Append(d);
                    i++;
                }
            }
            else if (c == '&')
            {
                if (i + 1 >= line.Length || line[i + 1] != '&') return $"Zeichen „&“ außerhalb von Anführungszeichen an Stelle {i + 1}";
                Flush();
                tokens.Add(new Token(true, "&&"));
                i += 2;
            }
            else if (c == '\\')
            {
                return $"Backslash außerhalb von Anführungszeichen an Stelle {i + 1}";
            }
            else if (IsSafe(c))
            {
                word.Append(c);
                inWord = true;
                i++;
            }
            else
            {
                return $"Zeichen „{c}“ außerhalb von Anführungszeichen an Stelle {i + 1}";
            }
        }
        Flush();
        return null;
    }
}
