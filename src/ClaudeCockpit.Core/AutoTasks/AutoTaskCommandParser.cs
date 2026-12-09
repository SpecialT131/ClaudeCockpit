// AutoTaskCommandParser.cs – abgelehnte Bash- und PowerShell-Befehle aus Läufen automatischer Aufgaben textlich zerlegen
// Stand: 2026-12-02
using System.Text;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Werkzeug eines abgelehnten Befehls: bestimmt Dialekt der Zerlegung und Werkzeugnamen der Regeln.</summary>
public enum AutoTaskShell { Bash, PowerShell }

/// <summary>Ergebnis der Zerlegung. Rules: je Teil „‹Bash|PowerShell›(‹Wort› *)“, ohne Doppel, in der Reihenfolge;
/// FolderChange: irgendwo ein Ordnerwechsel; FolderTargets: Ziele der Ordnerwechsel (Literal ohne Anführungszeichen, ohne
/// Doppel); Parsed: false = nicht zerlegbar.</summary>
public sealed record AutoTaskCommandAnalysis(IReadOnlyList<string> Rules, bool FolderChange, IReadOnlyList<string> FolderTargets, bool Parsed);

/// <summary>Zerlegt abgelehnte Bash- und PowerShell-Befehle rein textlich (Regeln im Kopf der Datei).</summary>
public static class AutoTaskCommandParser
{
    /// <summary>Längere Befehle gelten als nicht zerlegbar.</summary>
    public const int MaxCommandChars = 10_000;

    /// <summary>Tiefste Verschachtelung, die noch nach Ordnerwechseln durchsucht wird.</summary>
    private const int MaxDepth = 64;

    private const string ForbiddenInCommandWord = "$(),\"'<>;|&`*{}";

    private static readonly HashSet<string> BashFolder = new(StringComparer.Ordinal) { "cd", "pushd", "popd" };

    private static readonly HashSet<string> PowerShellFolder = new(StringComparer.OrdinalIgnoreCase)
    {
        "cd", "chdir", "sl", "Set-Location", "pushd", "Push-Location", "popd", "Pop-Location",
    };

    private static readonly HashSet<string> BashControl = new(StringComparer.Ordinal)
    {
        "if", "then", "else", "elif", "fi", "for", "while", "until", "do", "done", "case", "esac", "function", "select",
        "[[", "]]", "!", "coproc",
    };

    private static readonly HashSet<string> PowerShellControl = new(StringComparer.OrdinalIgnoreCase)
    {
        "if", "elseif", "else", "foreach", "for", "while", "do", "until", "switch", "try", "catch", "finally", "function",
        "filter", "param", "return", "exit", "throw", "trap", "begin", "process", "end",
    };

    /// <summary>Wörter vor dem Befehl, die die Suche nach Ordnerwechseln überspringt (Bash).</summary>
    private static readonly HashSet<string> BashLeading = new(StringComparer.Ordinal)
    {
        "then", "else", "elif", "do", "if", "while", "until", "!", "coproc",
    };

    /// <summary>Zerlegt <paramref name="command"/> (Regeln im Kopf der Datei); wirft nur ArgumentNullException.</summary>
    public static AutoTaskCommandAnalysis Analyze(AutoTaskShell shell, string command, bool truncated = false)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!truncated && command.Length <= MaxCommandChars)
        {
            var scanner = new Scanner(shell, command);
            if (scanner.Run()) return scanner.Result();
        }
        return Unparsed(shell, command);
    }

    /// <summary>Ist <paramref name="word"/> ein Befehl, der den Ordner wechselt (Bash ordinal, PowerShell ohne
    /// Groß-/Kleinschreibung)?</summary>
    internal static bool IsFolderChange(AutoTaskShell shell, string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (shell != AutoTaskShell.PowerShell) return BashFolder.Contains(word);
        if (word.Equals("cd..", StringComparison.OrdinalIgnoreCase) || word.Equals("cd\\", StringComparison.OrdinalIgnoreCase)) return true;
        var slash = word.IndexOf('\\');
        if (slash > 0 && slash < word.Length - 1 && IsModuleName(word.AsSpan(0, slash))) word = word[(slash + 1)..];
        return PowerShellFolder.Contains(word);
    }

    /// <summary>Name eines Moduls vor dem Befehlswort (Name\Befehl): Buchstaben, Ziffern, . _ -, nicht nur Punkte.</summary>
    private static bool IsModuleName(ReadOnlySpan<char> name)
    {
        var letters = false;
        foreach (var c in name)
        {
            if (char.IsLetterOrDigit(c)) letters = true;
            else if (c is not ('.' or '_' or '-')) return false;
        }
        return letters;
    }

    /// <summary>Nicht zerlegbar: das erste Wort wie bisher, ein Ordnerwechsel vorn ohne Regel.</summary>
    private static AutoTaskCommandAnalysis Unparsed(AutoTaskShell shell, string command)
    {
        var word = AutoTaskOutputReader.FirstWord(command);
        if (word is null) return new([], false, [], false);
        if (word is "{" or "(" && AutoTaskOutputReader.FirstWord(command.TrimStart()[1..]) is { } inner
            && (IsFolderChange(shell, inner) || IsFolderChange(shell, StripQuotes(shell, inner))))
            return new([], true, [], false); // eine offene Klammer vorn überspringen
        var head = word.TrimStart('(', '{');
        var bare = StripQuotes(shell, head);
        if (IsFolderChange(shell, head) || IsFolderChange(shell, bare)) return new([], true, [], false);
        return IsValidCommandWord(word) ? new([Rule(shell, word)], false, [], false) : new([], false, [], false);
    }

    /// <summary>Wort ohne Maskierungszeichen und Anführungszeichen.</summary>
    private static string StripQuotes(AutoTaskShell shell, string word)
    {
        var escape = shell == AutoTaskShell.PowerShell ? '`' : '\\';
        return string.Concat(word.Where(c => c != escape && c != '\'' && c != '"'
            && !(shell == AutoTaskShell.PowerShell && TypographicQuotes.Contains(c))));
    }

    private const string TypographicQuotes = "\u2018\u2019\u201A\u201B\u201C\u201D\u201E";

    /// <summary>Befehlswort (roh), aus dem eine Regel werden darf: nicht leer, höchstens NameMax Zeichen, keine
    /// Steuerzeichen, kein Leerraum, keines der verbotenen Zeichen.</summary>
    private static bool IsValidCommandWord(string raw)
    {
        if (raw.Length is 0 or > AutoTaskOutputReader.NameMax) return false;
        foreach (var c in raw)
            if (char.IsControl(c) || char.IsWhiteSpace(c) || ForbiddenInCommandWord.Contains(c)) return false;
        return true;
    }

    private static string Rule(AutoTaskShell shell, string word) =>
        $"{(shell == AutoTaskShell.PowerShell ? "PowerShell" : "Bash")}({word} *)";

    private static bool IsAssignment(string raw)
    {
        if (raw.Length < 2 || !(char.IsAsciiLetter(raw[0]) || raw[0] == '_')) return false;
        var k = 1;
        while (k < raw.Length && (char.IsAsciiLetterOrDigit(raw[k]) || raw[k] == '_')) k++;
        if (k < raw.Length && raw[k] == '+') k++;
        return k < raw.Length && raw[k] == '=';
    }

    /// <summary>Überspringt Bash-Wrapper ab <paramref name="k"/>: Index des Befehlsworts (gleich Count = kein Befehl) oder
    /// -1, wenn die Form nach einem Wrapper unklar ist.</summary>
    private static int SkipWrappers(IReadOnlyList<Word> words, int k)
    {
        while (k < words.Count)
        {
            var hasNext = k + 1 < words.Count;
            var next = words[k].Raw switch
            {
                "timeout" => SkipTimeout(words, k + 1),
                "time" => hasNext && words[k + 1].Raw == "-p" ? k + 2 : k + 1,
                "nice" => SkipNice(words, k + 1),
                "nohup" or "noglob" => k + 1,
                "stdbuf" => SkipStdbuf(words, k + 1),
                "command" or "builtin" => hasNext && words[k + 1].Raw == "-p" ? k + 2 : k + 1,
                "xargs" when hasNext && words[k + 1].Raw.StartsWith('-') => k,   // mit Option kein Wrapper
                "xargs" => k + 1,
                _ => k,
            };
            if (next == k) return k;
            if (next < 0 || next > words.Count) return -1;
            if (next < words.Count && words[next].Raw.StartsWith('-')) return -1;
            k = next;
        }
        return k;
    }

    private static int SkipTimeout(IReadOnlyList<Word> words, int k)
    {
        while (k < words.Count)
        {
            var raw = words[k].Raw;
            if (raw is "-s" or "-k") k += 2;
            else if (raw is "--preserve-status" or "--foreground" or "-v"
                     || HasValue(raw, "--signal=") || HasValue(raw, "--kill-after=")) k++;
            else break;
        }
        return k < words.Count && IsDuration(words[k].Raw) ? k + 1 : -1;
    }

    private static int SkipNice(IReadOnlyList<Word> words, int k)
    {
        while (k < words.Count)
        {
            var raw = words[k].Raw;
            if (raw == "-n") k += 2;
            else if ((raw.Length > 1 && raw[0] == '-' && raw.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0)
                     || HasValue(raw, "--adjustment=")) k++;
            else break;
        }
        return k;
    }

    private static int SkipStdbuf(IReadOnlyList<Word> words, int k)
    {
        while (k < words.Count)
        {
            var raw = words[k].Raw;
            if (raw is "-i" or "-o" or "-e") k += 2;
            else if ((raw.Length > 2 && raw[0] == '-' && raw[1] is 'i' or 'o' or 'e')
                     || HasValue(raw, "--input=") || HasValue(raw, "--output=") || HasValue(raw, "--error=")) k++;
            else break;
        }
        return k;
    }

    private static bool HasValue(string raw, string option) =>
        raw.Length > option.Length && raw.StartsWith(option, StringComparison.Ordinal);

    /// <summary>Dauer von timeout: Ziffern, wahlweise mit Nachkommastellen, wahlweise s, m, h oder d.</summary>
    private static bool IsDuration(string raw)
    {
        var k = 0;
        while (k < raw.Length && char.IsAsciiDigit(raw[k])) k++;
        if (k == 0) return false;
        if (k < raw.Length && raw[k] == '.')
        {
            var start = ++k;
            while (k < raw.Length && char.IsAsciiDigit(raw[k])) k++;
            if (k == start) return false;
        }
        if (k < raw.Length && raw[k] is 's' or 'm' or 'h' or 'd') k++;
        return k == raw.Length;
    }

    private static string? BashTarget(List<Word> words, int k)
    {
        for (; k < words.Count; k++)
        {
            var text = words[k].Text.ToString();
            if (text == "--") return Target(k + 1 < words.Count ? words[k + 1] : null, null);
            if (text.StartsWith('-') || text.StartsWith('+')) continue;
            return Target(words[k], null);
        }
        return null;
    }

    private static string? PowerShellTarget(List<Word> words, int k)
    {
        for (var j = k; j < words.Count; j++)
        {
            var raw = words[j].Raw;
            if (raw.Equals("-Path", StringComparison.OrdinalIgnoreCase) || raw.Equals("-LiteralPath", StringComparison.OrdinalIgnoreCase))
                return Target(j + 1 < words.Count ? words[j + 1] : null, null);
            if (raw.StartsWith("-Path:", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("-LiteralPath:", StringComparison.OrdinalIgnoreCase))
            {
                var text = words[j].Text.ToString();
                return Target(words[j], text[(text.IndexOf(':') + 1)..]);
            }
        }
        for (var j = k; j < words.Count; j++)
        {
            var text = words[j].Text.ToString();
            if (text.StartsWith('-') || text.StartsWith('+'))
            {
                if (TakesValue(text)) j++;   // der Wert von -StackName u. a. ist kein Ziel
                continue;
            }
            return Target(words[j], null);
        }
        return null;
    }

    /// <summary>Parameter, die einen Wert als nächstes Wort nehmen (kein Schalter, nie ein Ziel); Kürzel ab drei Zeichen.</summary>
    private static readonly string[] PowerShellValueParameters =
    [
        "StackName", "ErrorAction", "WarningAction", "InformationAction", "ProgressAction", "ErrorVariable",
        "WarningVariable", "InformationVariable", "OutVariable", "OutBuffer", "PipelineVariable",
    ];

    private static bool TakesValue(string token)
    {
        var name = token.TrimStart('-', '+');
        if (name.Length < 3 || name.Contains(':')) return false;
        return PowerShellValueParameters.Any(p => p.StartsWith(name, StringComparison.OrdinalIgnoreCase));
    }

    private static string? Target(Word? word, string? value)
    {
        if (word is null || word.Expansion || word.Nested) return null;
        var text = value ?? word.Text.ToString();
        return text.Length == 0 || text is "-" or "~" || text.Any(char.IsControl) ? null : text;
    }

    /// <summary>Art einer Verschachtelung. Top: der ganze Befehl; Paren: ( … ); Brace: { … } bzw. @{ … }; Subst: $( … ),
    /// &lt;( … ), &gt;( … ), @( … ); Backtick: `…`; Arith: $(( … )) und Param: ${ … } (Bash) enthalten keine Teile.</summary>
    private enum Kind { Top, Paren, Brace, Subst, Backtick, Arith, Param }

    private enum Lex { Normal, Single, Double, AnsiC }

    /// <summary>Ein Wort: Raw roh aus dem Befehl, Text ohne Anführungszeichen und Maskierung.</summary>
    private sealed class Word(int start)
    {
        public readonly int Start = start;
        public string Raw = "";
        public readonly StringBuilder Text = new();
        public bool Quoted, Expansion, Nested, Redirect, NeedsTarget, HereDoc, HereDocStrip;
        public int OperatorEnd, OperatorRawEnd;
    }

    private sealed class Part
    {
        public readonly List<Word> Words = [];
        public bool Nested;
    }

    private sealed class Frame(Kind kind, int depth)
    {
        public readonly Kind Kind = kind;
        public readonly int Depth = depth;
        public Lex State;
        public Part Part = new();
        public Word? Word;
        public bool ExpectCommand, ExpectTarget, ExpectDelimiter, DelimiterStrip, PatternPending;
        public int CaseDepth, Parens;
        public bool IsCommand => Kind is not (Kind.Arith or Kind.Param);
    }

    /// <summary>Zeichen-Scanner mit einem Stapel der Verschachtelungen (kein rekursiver Aufruf).</summary>
    private sealed class Scanner(AutoTaskShell shell, string s)
    {
        private readonly AutoTaskShell shell = shell;
        private readonly bool bash = shell != AutoTaskShell.PowerShell;
        private readonly List<Frame> stack = [];
        private readonly List<Part> topParts = [];
        private readonly List<(string Delimiter, bool Strip)> hereDocs = [];
        private readonly List<string> targets = [];
        private int i;
        private bool noRules, folderChange;

        /// <summary>Liest den ganzen Befehl; false = nicht zerlegbar.</summary>
        public bool Run()
        {
            stack.Add(new Frame(Kind.Top, 0));
            while (i < s.Length)
            {
                var f = stack[^1];
                var ok = f.State switch
                {
                    Lex.Single => SingleChar(f),
                    Lex.Double => bash ? BashDoubleChar(f) : PowerShellDoubleChar(f),
                    Lex.AnsiC => AnsiCChar(f),
                    _ when !f.IsCommand => LiteralChar(f),
                    _ => bash ? BashChar(f) : PowerShellChar(f),
                };
                if (!ok) return false;
            }
            return stack.Count == 1 && stack[0].State == Lex.Normal && EndFrame(stack[0]);
        }

        public AutoTaskCommandAnalysis Result()
        {
            var comparer = bash ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
            var rules = new List<string>();
            if (!noRules)
                foreach (var part in topParts)
                    if (RuleFor(part) is { } rule && !rules.Contains(rule, comparer))
                        rules.Add(rule);
            return new AutoTaskCommandAnalysis([.. rules], folderChange, [.. targets], true);
        }

        private string? RuleFor(Part part)
        {
            if (part.Nested || part.Words.Count == 0) return null;
            var first = part.Words[0].Raw;
            var k = 0;
            if (bash)
            {
                if (IsAssignment(first)) return null;
                k = SkipWrappers(part.Words, 0);
                if (k < 0 || k >= part.Words.Count) return null;
            }
            else if (first.StartsWith('$') || first.StartsWith('&') || first == ".") return null;
            var command = part.Words[k];
            var raw = command.Raw;
            if (IsFolderChange(shell, raw) || IsFolderChange(shell, command.Text.ToString())) return null;
            return IsValidCommandWord(raw) ? Rule(shell, raw) : null;
        }

        private void FindFolderChange(Part part)
        {
            var words = part.Words.Where(w => !w.Redirect).ToList();
            var k = 0;
            if (!bash)
                while (k < words.Count && words[k].Raw is "&" or ".") k++;
            if (bash)
            {
                while (k < words.Count && (BashLeading.Contains(words[k].Raw) || IsAssignment(words[k].Raw))) k++;
                k = SkipWrappers(words, k);
            }
            if (k < 0 || k >= words.Count) return;
            var command = words[k];
            if (command.Expansion || command.Nested || !IsFolderChange(shell, command.Text.ToString())) return;
            folderChange = true;
            var target = bash ? BashTarget(words, k + 1) : PowerShellTarget(words, k + 1);
            if (target is not null && !targets.Contains(target)) targets.Add(target);
        }

        // ---- Wörter, Teile, Verschachtelung ----

        private char At(int offset) => i + offset < s.Length ? s[i + offset] : '\0';

        private Word EnsureWord(Frame f) => f.Word ??= new Word(i);

        private void Append(Frame f, char c)
        {
            if (f.IsCommand) EnsureWord(f).Text.Append(c);
        }

        private void Take(Word w, int count)
        {
            count = Math.Min(count, s.Length - i);
            w.Text.Append(s, i, count);
            i += count;
        }

        /// <summary>Innerste Ebene mit Teilen (Arith und Param haben keine eigenen).</summary>
        private Frame CommandFrame()
        {
            for (var k = stack.Count - 1; k > 0; k--)
                if (stack[k].IsCommand) return stack[k];
            return stack[0];
        }

        private void Push(Kind kind, int length, bool nested)
        {
            var owner = CommandFrame();
            var w = EnsureWord(owner);
            w.Expansion = true;
            if (nested)
            {
                w.Nested = true;
                owner.Part.Nested = true;
            }
            stack.Add(new Frame(kind, stack.Count));
            i += length;
        }

        private bool Close(Frame f, int length)
        {
            if (f.IsCommand && !EndFrame(f)) return false;
            stack.RemoveAt(stack.Count - 1);
            i += length;
            return true;
        }

        private void FinishWord(Frame f)
        {
            if (f.Word is not { } w) return;
            f.Word = null;
            w.Raw = s[w.Start..i];
            if (w.HereDoc)
            {
                if (w.Text.Length > w.OperatorEnd)
                    hereDocs.Add((w.Text.ToString(w.OperatorEnd, w.Text.Length - w.OperatorEnd), w.HereDocStrip));
                else
                {
                    f.ExpectDelimiter = true;
                    f.DelimiterStrip = w.HereDocStrip;
                }
            }
            else if (w.Redirect)
            {
                if (w.NeedsTarget && i == w.OperatorRawEnd) f.ExpectTarget = true;
            }
            else if (f.ExpectDelimiter)
            {
                hereDocs.Add((w.Text.ToString(), f.DelimiterStrip));
                f.ExpectDelimiter = false;
                w.Redirect = true;
            }
            else if (f.ExpectTarget)
            {
                f.ExpectTarget = false;
                w.Redirect = true;
            }
            if (f.Part.Words.Count == 0) OnFirstWord(f, w);
            f.Part.Words.Add(w);
            // nach „case ‹Wort› in“ beginnt ein Muster, das mit „(“ anfangen darf.
            if (bash && f.CaseDepth > 0 && f.Part.Words.Count == 3 && f.Part.Words[0].Raw == "case" && w.Raw == "in")
                f.PatternPending = true;
        }

        private void OnFirstWord(Frame f, Word w)
        {
            if ((bash ? BashControl : PowerShellControl).Contains(w.Raw)) noRules = true;
            if (!bash) return;
            f.PatternPending = false;
            if (w.Raw == "case") f.CaseDepth++;
            else if (w.Raw == "esac" && f.CaseDepth > 0) f.CaseDepth--;
        }

        /// <summary>Schließt den Teil ab (der Aufrufer hat das letzte Wort beendet, der Teil hat Wörter).</summary>
        private void EndPart(Frame f)
        {
            var part = f.Part;
            f.Part = new Part();
            f.ExpectCommand = false;
            if (f.Depth <= MaxDepth) FindFolderChange(part);
            if (f.Kind == Kind.Top) topParts.Add(part);
        }

        private bool Separator(Frame f, int length, bool binary)
        {
            FinishWord(f);
            if (f.ExpectTarget || f.ExpectDelimiter) return false;
            if (f.Part.Words.Count > 0) EndPart(f);
            else if (binary || f.ExpectCommand) return false;
            f.ExpectCommand = binary;
            i += length;
            return true;
        }

        private bool Newline(Frame f)
        {
            FinishWord(f);
            if (f.ExpectTarget || f.ExpectDelimiter) return false;
            if (!bash && NextLineStartsWithPipe())
            {
                i++;   // Fortsetzung der Pipeline: das | der nächsten Zeile trennt
                return true;
            }
            if (f.Part.Words.Count > 0) EndPart(f);   // leer: Leerzeile oder Fortsetzung nach einem Operator
            i++;
            if (hereDocs.Count > 0) SkipHereDocBodies();
            return true;
        }

        /// <summary>PowerShell: beginnt die nächste Zeile nach Leerraum mit |?</summary>
        private bool NextLineStartsWithPipe()
        {
            var k = i + 1;
            while (k < s.Length && s[k] is ' ' or '\t' or '\r') k++;
            return k < s.Length && s[k] == '|';
        }

        /// <summary>Steht das nächste Wort an der Befehlsstelle (Teil leer oder nur then/else/do/if/!-Wörter davor)?</summary>
        private static bool AtCommandStart(Frame f, bool allowFor = false)
        {
            if (f.Word is not null) return false;
            var words = f.Part.Words;
            return words.Count == 0 || words.All(w => BashLeading.Contains(w.Raw))
                || (allowFor && words.Count == 1 && words[0].Raw == "for")
                || (!allowFor && (words[0].Raw == "function" || words[^1].Raw.EndsWith("()", StringComparison.Ordinal)));   // function f { …, f() { …
        }

        /// <summary>Bash: ein (( an der Befehlsstelle ist Rechnen, wenn es ohne weitere ( bis zu )) reicht
        /// (((((cd x)))) und alles in ( … ) bleiben verschachtelte Klammern).</summary>
        private bool IsArithmeticCommand()
        {
            for (var k = i + 2; k < s.Length; k++)
            {
                if (s[k] == '(') return false;
                if (s[k] == ')') return k + 1 < s.Length && s[k + 1] == ')';
            }
            return false;
        }

        private bool EndFrame(Frame f)
        {
            FinishWord(f);
            if (f.ExpectTarget || f.ExpectDelimiter) return false;
            if (f.Part.Words.Count > 0) EndPart(f);
            else if (f.ExpectCommand) return false;
            return true;
        }

        private void SkipHereDocBodies()
        {
            foreach (var (delimiter, strip) in hereDocs)
            {
                while (i < s.Length)
                {
                    var newline = s.IndexOf('\n', i);
                    var end = newline < 0 ? s.Length : newline;
                    var line = s.AsSpan(i, end - i);
                    if (line.Length > 0 && line[^1] == '\r') line = line[..^1];
                    if (strip) line = line.TrimStart('\t');
                    i = newline < 0 ? s.Length : newline + 1;
                    if (line.SequenceEqual(delimiter.AsSpan())) break;
                }
            }
            hereDocs.Clear();
        }

        private void SkipComment()
        {
            var newline = s.IndexOf('\n', i);
            i = newline < 0 ? s.Length : newline;
        }

        /// <summary>\ (Bash) bzw. ` (PowerShell) außerhalb von Anführungszeichen.</summary>
        private bool Escape(Frame f)
        {
            if (i + 1 >= s.Length) return false;
            var next = s[i + 1];
            if (next == '\n') { i += 2; return true; }
            if (next == '\r' && At(2) == '\n') { i += 3; return true; }
            var w = EnsureWord(f);
            w.Quoted = true;
            if (next is '$' or '`') w.Expansion = true;
            w.Text.Append(next);
            i += 2;
            return true;
        }

        private bool SingleChar(Frame f)
        {
            if (!IsSingleQuote(s[i]))
            {
                Append(f, s[i]);
                i++;
            }
            else if (!bash && IsSingleQuote(At(1)))
            {
                Append(f, s[i]);
                i += 2;
            }
            else
            {
                f.State = Lex.Normal;
                i++;
            }
            return true;
        }

        /// <summary>' (Bash) bzw. ' und die typografischen ‘ ’ ‚ ‛ (PowerShell).</summary>
        private bool IsSingleQuote(char c) => c == '\'' || (!bash && c is '\u2018' or '\u2019' or '\u201A' or '\u201B');

        private static bool IsPowerShellDoubleQuote(char c) => c is '"' or '\u201C' or '\u201D' or '\u201E';

        private bool AnsiCChar(Frame f)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                Append(f, s[i + 1]);
                i += 2;
                return true;
            }
            if (c == '\'') f.State = Lex.Normal;
            else Append(f, c);
            i++;
            return true;
        }

        // ---- Bash ----

        private bool BashChar(Frame f)
        {
            var c = s[i];
            switch (c)
            {
                case ' ' or '\t' or '\r' or '\f' or '\v':
                    FinishWord(f);
                    i++;
                    return true;
                case '\n':
                    return Newline(f);
                case '\\':
                    return Escape(f);
                case '\'' or '"':
                    EnsureWord(f).Quoted = true;
                    f.State = c == '"' ? Lex.Double : Lex.Single;
                    i++;
                    return true;
                case '$':
                    return BashDollar(f);
                case '`':
                    if (f.Kind == Kind.Backtick) return Close(f, 1);
                    Push(Kind.Backtick, 1, nested: true);
                    return true;
                case '#' when f.Word is null:
                    SkipComment();
                    return true;
                case ';':
                {
                    var length = At(1) == ';' ? (At(2) == '&' ? 3 : 2) : At(1) == '&' ? 2 : 1;
                    var ok = Separator(f, length, binary: false);
                    if (ok && length >= 2 && f.CaseDepth > 0) f.PatternPending = true;   // nach „;;“, „;&“, „;;&“ folgt ein Muster
                    return ok;
                }
                case '&':
                    if (At(1) == '&') return Separator(f, 2, binary: true);
                    if (At(1) == '>') return BashRedirect(f);
                    return Separator(f, 1, binary: false);
                case '|':
                    return Separator(f, At(1) is '|' or '&' ? 2 : 1, binary: true);
                case '<' or '>':
                    if (At(1) != '(') return BashRedirect(f);
                    Push(Kind.Subst, 2, nested: true);
                    return true;
                case '(' when At(1) == '(' && AtCommandStart(f, allowFor: true) && f.Kind != Kind.Paren && IsArithmeticCommand():
                    Push(Kind.Arith, 2, nested: true);   // (( … )): Rechnen, << darin ist kein Here-Doc
                    return true;
                case '(' when f.CaseDepth > 0 && f.PatternPending && f.Word is null:
                    f.PatternPending = false;   // „(“ vor einem case-Muster, keine Unterschale
                    i++;
                    return true;
                case '(':
                    Push(Kind.Paren, 1, nested: true);
                    return true;
                case ')':
                    FinishWord(f);
                    if (f.CaseDepth > 0)
                    {
                        f.PatternPending = false;
                        // Ende eines Musters in case: kein Befehl, keine Klammer.
                        f.Part = new Part();
                        f.ExpectCommand = false;
                        i++;
                        return true;
                    }
                    return f.Kind is Kind.Paren or Kind.Subst && Close(f, 1);
                case '{' when AtCommandStart(f) && (At(1) is ' ' or '\t' or '\n' or '\r'):
                    Push(Kind.Brace, 1, nested: true);
                    return true;
                case '}' when f.Word is null && f.Part.Words.Count == 0 && IsBoundary(i + 1):
                    return f.Kind == Kind.Brace && Close(f, 1);
                default:
                    EnsureWord(f).Text.Append(c);
                    i++;
                    return true;
            }
        }

        private bool IsBoundary(int k) =>
            k >= s.Length || s[k] is ' ' or '\t' or '\r' or '\n' or ';' or '&' or '|' or ')' or '<' or '>';

        private bool BashDoubleChar(Frame f)
        {
            var c = s[i];
            switch (c)
            {
                case '"':
                    f.State = Lex.Normal;
                    i++;
                    return true;
                case '$':
                    return BashDollar(f);
                case '`':
                    Push(Kind.Backtick, 1, nested: true);
                    return true;
                case '\\' when At(1) is '"' or '\\' or '$' or '`' or '\n':
                    if (At(1) is '$' or '`') EnsureWord(CommandFrame()).Expansion = true;
                    if (At(1) != '\n') Append(f, At(1));
                    i += 2;
                    return true;
                default:
                    Append(f, c);
                    i++;
                    return true;
            }
        }

        /// <summary>$ in Bash (außerhalb von Anführungszeichen, in "…" und in Arith/Param).</summary>
        private bool BashDollar(Frame f)
        {
            if (At(1) == '(')
            {
                var arithmetic = At(2) == '(';
                Push(arithmetic ? Kind.Arith : Kind.Subst, arithmetic ? 3 : 2, nested: true);
                return true;
            }
            if (At(1) == '{')
            {
                Push(Kind.Param, 2, nested: false);
                return true;
            }
            var w = EnsureWord(CommandFrame());
            w.Expansion = true;
            if (f.State == Lex.Normal && At(1) is '\'' or '"')
            {
                w.Quoted = true;
                f.State = At(1) == '\'' ? Lex.AnsiC : Lex.Double;
                i += 2;
                return true;
            }
            Append(f, '$');
            i++;
            return true;
        }

        /// <summary>Umleitung in Bash: &lt;, &gt;, &gt;&gt;, &gt;|, &lt;&gt;, &gt;&amp;N, &lt;&amp;N, &amp;&gt;, &amp;&gt;&gt;, &lt;&lt; (Here-Doc),
        /// &lt;&lt;&lt; (Here-String); eine Zahl direkt davor gehört dazu.</summary>
        private bool BashRedirect(Frame f)
        {
            if (f.Word is { } current && !IsStreamNumber(current, allowStar: false)) FinishWord(f);
            if (f.ExpectTarget || f.ExpectDelimiter) return false;
            var w = EnsureWord(f);
            w.Redirect = true;
            w.NeedsTarget = true;
            var c = s[i];
            if (c == '&')
            {
                Take(w, 2);
                if (At(0) == '>') Take(w, 1);
            }
            else if (c == '<' && At(1) == '<')
            {
                noRules = true;
                if (At(2) == '<') Take(w, 3);
                else
                {
                    Take(w, 2);
                    w.HereDoc = true;
                    w.HereDocStrip = At(0) == '-';
                    if (w.HereDocStrip) Take(w, 1);
                }
            }
            else
            {
                Take(w, 1);
                if ((c == '>' && At(0) is '>' or '|') || (c == '<' && At(0) == '>')) Take(w, 1);
                else if (At(0) == '&')
                {
                    Take(w, 1);
                    var before = i;
                    while (char.IsAsciiDigit(At(0))) Take(w, 1);
                    if (At(0) == '-') Take(w, 1);
                    w.NeedsTarget = i == before;
                }
            }
            w.OperatorEnd = w.Text.Length;
            w.OperatorRawEnd = i;
            return true;
        }

        private static bool IsStreamNumber(Word w, bool allowStar)
        {
            if (w.Quoted || w.Expansion || w.Nested || w.Redirect || w.Text.Length == 0) return false;
            for (var k = 0; k < w.Text.Length; k++)
                if (!char.IsAsciiDigit(w.Text[k]) && !(allowStar && w.Text[k] == '*')) return false;
            return true;
        }

        /// <summary>Inhalt von $(( … )) und ${ … }: keine Teile, nur Klammern, Anführungszeichen und Ersetzungen.</summary>
        private bool LiteralChar(Frame f)
        {
            switch (s[i])
            {
                case '\\':
                    if (i + 1 >= s.Length) return false;
                    i += 2;
                    return true;
                case '\'':
                    f.State = Lex.Single;
                    i++;
                    return true;
                case '"':
                    f.State = Lex.Double;
                    i++;
                    return true;
                case '$':
                    return BashDollar(f);
                case '`':
                    Push(Kind.Backtick, 1, nested: true);
                    return true;
                case '(' when f.Kind == Kind.Arith:
                    f.Parens++;
                    i++;
                    return true;
                case ')' when f.Kind == Kind.Arith:
                    if (f.Parens == 0) return At(1) == ')' && Close(f, 2);
                    f.Parens--;
                    i++;
                    return true;
                case '}' when f.Kind == Kind.Param:
                    return Close(f, 1);
                default:
                    i++;
                    return true;
            }
        }

        // ---- PowerShell ----

        private bool PowerShellChar(Frame f)
        {
            var c = s[i];
            switch (c)
            {
                case ' ' or '\t' or '\r' or '\f' or '\v':
                    FinishWord(f);
                    i++;
                    return true;
                case '\n':
                    return Newline(f);
                case '`':
                    return Escape(f);
                case '\'' or '"' or '\u2018' or '\u2019' or '\u201A' or '\u201B' or '\u201C' or '\u201D' or '\u201E':
                    EnsureWord(f).Quoted = true;
                    f.State = IsPowerShellDoubleQuote(c) ? Lex.Double : Lex.Single;
                    i++;
                    return true;
                case '$':
                    return PowerShellDollar(f);
                case '@' when At(1) == '(':
                    Push(Kind.Subst, 2, nested: true);
                    return true;
                case '@' when At(1) == '{':
                    Push(Kind.Brace, 2, nested: true);
                    return true;
                case '@' when At(1) is '\'' or '"' && IsHereStringStart():
                    return HereString(f);
                case '#' when f.Word is null:
                    SkipComment();
                    return true;
                case '<' when f.Word is null && At(1) == '#':
                    var end = s.IndexOf("#>", i + 2, StringComparison.Ordinal);
                    if (end < 0) return false;
                    i = end + 2;
                    return true;
                case ';':
                    return Separator(f, 1, binary: false);
                case '|':
                    return Separator(f, At(1) == '|' ? 2 : 1, binary: true);
                case '&' when At(1) == '&':
                    return Separator(f, 2, binary: true);
                case '>':
                    return PowerShellRedirect(f);
                case '(' or '{':
                    if (f.Word is not null && f.Part.Words.Count == 0) FinishWord(f);   // if(…), foreach(…)
                    Push(c == '(' ? Kind.Paren : Kind.Brace, 1, nested: true);
                    return true;
                case ')':
                    return f.Kind is Kind.Paren or Kind.Subst && Close(f, 1);
                case '}':
                    return f.Kind == Kind.Brace && Close(f, 1);
                default:
                    EnsureWord(f).Text.Append(c);
                    i++;
                    return true;
            }
        }

        private bool PowerShellDoubleChar(Frame f)
        {
            var c = s[i];
            switch (c)
            {
                case '"' or '\u201C' or '\u201D' or '\u201E' when IsPowerShellDoubleQuote(At(1)):
                    Append(f, c);
                    i += 2;
                    return true;
                case '"' or '\u201C' or '\u201D' or '\u201E':
                    f.State = Lex.Normal;
                    i++;
                    return true;
                case '`':
                    if (i + 1 >= s.Length)
                    {
                        i++;
                        return true;   // das offene "…" macht den Befehl ohnehin unzerlegbar
                    }
                    if (s[i + 1] == '$') EnsureWord(f).Expansion = true;
                    Append(f, s[i + 1]);
                    i += 2;
                    return true;
                case '$':
                    return PowerShellDollar(f);
                default:
                    Append(f, c);
                    i++;
                    return true;
            }
        }

        private bool PowerShellDollar(Frame f)
        {
            if (At(1) == '(')
            {
                Push(Kind.Subst, 2, nested: true);
                return true;
            }
            var w = EnsureWord(f);
            w.Expansion = true;
            if (At(1) != '{')
            {
                w.Text.Append('$');
                i++;
                return true;
            }
            var k = i + 2;   // ${…}: bis zur schließenden Klammer, ` maskiert
            while (k < s.Length && s[k] != '}') k += s[k] == '`' ? 2 : 1;
            if (k >= s.Length) return false;
            w.Text.Append(s, i, k + 1 - i);
            i = k + 1;
            return true;
        }

        /// <summary>Umleitung in PowerShell: &gt;, &gt;&gt;, N&gt;&amp;M; eine Zahl oder * direkt davor gehört dazu.</summary>
        private bool PowerShellRedirect(Frame f)
        {
            if (f.Word is { } current && !IsStreamNumber(current, allowStar: true)) FinishWord(f);
            if (f.ExpectTarget) return false;
            var w = EnsureWord(f);
            w.Redirect = true;
            Take(w, 1);
            if (At(0) == '>') Take(w, 1);
            w.NeedsTarget = !(At(0) == '&' && char.IsAsciiDigit(At(1)));
            if (!w.NeedsTarget) Take(w, 2);
            w.OperatorEnd = w.Text.Length;
            w.OperatorRawEnd = i;
            return true;
        }

        /// <summary>@' oder @" mit nur Leerraum bis zum Zeilenende beginnt einen Here-String.</summary>
        private bool IsHereStringStart()
        {
            var k = i + 2;
            while (k < s.Length && s[k] is ' ' or '\t' or '\r') k++;
            return k < s.Length && s[k] == '\n';
        }

        /// <summary>Here-String bis zur Zeile, die mit '@ bzw. "@ beginnt (führender Leerraum erlaubt).</summary>
        private bool HereString(Frame f)
        {
            var quote = s[i + 1];
            var contentStart = s.IndexOf('\n', i) + 1;
            var line = contentStart;
            while (line < s.Length)
            {
                var k = line;
                while (k < s.Length && s[k] is ' ' or '\t') k++;
                if (k + 1 < s.Length && s[k] == quote && s[k + 1] == '@')
                {
                    var w = EnsureWord(f);
                    w.Quoted = true;
                    var content = s.AsSpan(contentStart, Math.Max(0, line - 1 - contentStart));
                    if (quote == '"' && content.Contains('$')) w.Expansion = true;
                    w.Text.Append(content);
                    i = k + 2;
                    return true;
                }
                var newline = s.IndexOf('\n', line);
                if (newline < 0) break;
                line = newline + 1;
            }
            return false;
        }
    }
}
