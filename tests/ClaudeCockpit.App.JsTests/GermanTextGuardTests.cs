// GermanTextGuardTests.cs – Wächter: kein deutscher Text außerhalb der Textmodule
// Stand: 2026-12-18
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class GermanTextGuardTests
{
    private const int PendingCeiling = 52;

    private sealed record Finding(int Line, string Text);

    // ---------- Erkennung „deutsch“ ----------

    /// <summary>Wörter aus GermanTextWords.txt: [ignorecase] ohne, [exact] mit Beachtung der Schreibung.</summary>
    private static (string[] IgnoreCase, string[] Exact) ReadWords()
    {
        var path = Path.Combine(RepoRoot(), "tests", "ClaudeCockpit.App.JsTests", "GermanTextWords.txt");
        var ignore = new List<string>();
        var exact = new List<string>();
        List<string>? current = null;
        foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            var l = raw.Trim();
            if (l.Length == 0 || l.StartsWith('#')) continue;
            if (l == "[ignorecase]") current = ignore;
            else if (l == "[exact]") current = exact;
            else (current ?? throw new InvalidOperationException("Wort vor dem ersten Abschnitt: " + l)).Add(l);
        }
        return (ignore.ToArray(), exact.ToArray());
    }

    private const string Boundary = @"(?<![\p{L}\p{N}_\-])(?:§)(?![\p{L}\p{N}_\-])";

    private static readonly Lazy<(Regex IgnoreCase, Regex Exact)> WordRx = new(() =>
    {
        var (ignore, exact) = ReadWords();
        return (
            new Regex(Boundary.Replace("§", string.Join("|", ignore.Select(Regex.Escape))), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled),
            new Regex(Boundary.Replace("§", string.Join("|", exact.Select(Regex.Escape))), RegexOptions.CultureInvariant | RegexOptions.Compiled));
    });

    private static bool IsGerman(string s) =>
        s.IndexOfAny(['ä', 'ö', 'ü', 'Ä', 'Ö', 'Ü', 'ß', '„', '“']) >= 0 || WordRx.Value.IgnoreCase.IsMatch(s) || WordRx.Value.Exact.IsMatch(s);
    // ---------- freie Zeilen ----------

    private static readonly Regex Mark = new(
        @"(//|<!--)\s*de:\s*(Protokoll|Programmierfehler|Claude|Testdaten)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex CsFree = new(
        @"\.(Info|Warn|Error)\(|PostLog\(|\bLog\(|throw new (Argument\w*Exception|InvalidOperationException|NotSupportedException)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex JsFree = new(@"\bconsole\.|\bbridge\.log\(", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private sealed class Lines
    {
        private readonly string[] _lines;
        private readonly List<int> _starts = [0];

        public Lines(string s)
        {
            _lines = s.Split('\n');
            for (var i = 0; i < s.Length; i++)
                if (s[i] == '\n') _starts.Add(i + 1);
        }

        public int At(int pos)
        {
            var i = _starts.BinarySearch(pos);
            if (i < 0) i = ~i - 1;
            return i + 1;
        }

        public string Get(int line) => line >= 1 && line <= _lines.Length ? _lines[line - 1] : "";

        public bool Marked(int first, int last)
        {
            for (var l = first; l <= last; l++)
                if (Mark.IsMatch(Get(l))) return true;
            return false;
        }

        /// <summary>Zeile ist frei, wenn sie (oder die Zeile davor bei offenem Aufruf) zum Muster passt.</summary>
        public bool Matches(int line, Regex rx)
        {
            if (rx.IsMatch(Get(line))) return true;
            var prev = Get(line - 1).TrimEnd('\r', ' ', '\t');
            return prev.Length > 0 && (prev.EndsWith('(') || prev.EndsWith(',') || prev.EndsWith('+')) && rx.IsMatch(prev);
        }
    }

    private static void Add(List<Finding> found, Lines lines, string text, int startPos, int endPos, Regex? free)
    {
        if (!IsGerman(text)) return;
        var first = lines.At(startPos);
        var last = lines.At(Math.Max(startPos, endPos));
        if (lines.Marked(first, last)) return;
        if (free is not null && lines.Matches(first, free)) return;
        found.Add(new Finding(first, text.Length > 70 ? text[..70] : text));
    }

    // ---------- C# ----------

    private sealed class CsScanner(string s, Lines lines, List<Finding> found)
    {
        private int _i;

        public void Run()
        {
            _i = 0;
            Code(false);
        }

        private void Code(bool inHole)
        {
            var depth = 0;
            while (_i < s.Length)
            {
                var c = s[_i];
                if (c == '/' && _i + 1 < s.Length && s[_i + 1] == '/')
                {
                    while (_i < s.Length && s[_i] != '\n') _i++;
                }
                else if (c == '/' && _i + 1 < s.Length && s[_i + 1] == '*')
                {
                    var e = s.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                    _i = e < 0 ? s.Length : e + 2;
                }
                else if (c == '\'')
                {
                    _i++;
                    if (_i < s.Length && s[_i] == '\\') _i += 2; else _i++;
                    var guard = 0;
                    while (_i < s.Length && s[_i] != '\'' && s[_i] != '\n' && guard++ < 12) _i++;
                    _i++;
                }
                else if (c == '"' || c == '$' || c == '@')
                {
                    var j = _i;
                    var interp = false;
                    var verbatim = false;
                    while (j < s.Length && (s[j] == '$' || s[j] == '@'))
                    {
                        if (s[j] == '$') interp = true; else verbatim = true;
                        j++;
                    }
                    if (j < s.Length && s[j] == '"') String(j, interp, verbatim);
                    else _i++;
                }
                else if (c == '{') { depth++; _i++; }
                else if (c == '}')
                {
                    _i++;
                    if (inHole && depth == 0) return;
                    depth--;
                }
                else _i++;
            }
        }

        private void String(int quotePos, bool interp, bool verbatim)
        {
            var start = _i;
            var q = 0;
            while (quotePos + q < s.Length && s[quotePos + q] == '"') q++;
            if (!verbatim && q >= 3)
            {
                var close = new string('"', q);
                var e = s.IndexOf(close, quotePos + q, StringComparison.Ordinal);
                if (e < 0) e = s.Length;
                Add(found, lines, s[(quotePos + q)..e], start, e, CsFreeRx);
                _i = Math.Min(s.Length, e + q);
                return;
            }
            if (!verbatim && q == 2)
            {
                _i = quotePos + 2;
                return;
            }
            _i = quotePos + 1;
            var sb = new StringBuilder();
            while (_i < s.Length)
            {
                var c = s[_i];
                if (!verbatim && c == '\\') { sb.Append(c); if (_i + 1 < s.Length) sb.Append(s[_i + 1]); _i += 2; }
                else if (verbatim && c == '"' && _i + 1 < s.Length && s[_i + 1] == '"') { sb.Append('"'); _i += 2; }
                else if (c == '"') { _i++; break; }
                else if (interp && c == '{' && _i + 1 < s.Length && s[_i + 1] == '{') { sb.Append('{'); _i += 2; }
                else if (interp && c == '}' && _i + 1 < s.Length && s[_i + 1] == '}') { sb.Append('}'); _i += 2; }
                else if (interp && c == '{') { _i++; sb.Append(' '); Code(true); }
                else { sb.Append(c); _i++; }
            }
            Add(found, lines, sb.ToString(), start, _i - 1, CsFreeRx);
        }
    }

    private static readonly Regex CsFreeRx = CsFree;

    private static List<Finding> ScanCs(string src)
    {
        var found = new List<Finding>();
        new CsScanner(src, new Lines(src), found).Run();
        return found;
    }

    // ---------- JavaScript ----------

    private sealed class JsScanner(string s, Lines lines, List<Finding> found)
    {
        private int _i;
        private char _prev = ';';
        private string _prevWord = "";

        public void Run()
        {
            _i = 0;
            Code(false);
        }

        private void Code(bool inHole)
        {
            var depth = 0;
            while (_i < s.Length)
            {
                var c = s[_i];
                if (c == '/' && _i + 1 < s.Length && s[_i + 1] == '/')
                {
                    while (_i < s.Length && s[_i] != '\n') _i++;
                }
                else if (c == '/' && _i + 1 < s.Length && s[_i + 1] == '*')
                {
                    var e = s.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                    _i = e < 0 ? s.Length : e + 2;
                }
                else if (c == '\'' || c == '"')
                {
                    Quoted(c);
                    _prev = 'a'; _prevWord = "";
                }
                else if (c == '`')
                {
                    Template();
                    _prev = 'a'; _prevWord = "";
                }
                else if (c == '/' && (";,(=:[!&|?{}+-*%<>~^".IndexOf(_prev) >= 0 || _prevWord is "return" or "typeof" or "case"))
                {
                    Regexp();
                    _prev = 'a'; _prevWord = "";
                }
                else if (c == '{') { depth++; _i++; _prev = c; _prevWord = ""; }
                else if (c == '}')
                {
                    _i++;
                    _prev = c; _prevWord = "";
                    if (inHole && depth == 0) return;
                    depth--;
                }
                else if (char.IsLetter(c) || c == '_' || c == '$')
                {
                    var b = _i;
                    while (_i < s.Length && (char.IsLetterOrDigit(s[_i]) || s[_i] == '_' || s[_i] == '$')) _i++;
                    _prevWord = s[b.._i];
                    _prev = 'a';
                }
                else
                {
                    if (!char.IsWhiteSpace(c)) { _prev = c; _prevWord = ""; }
                    _i++;
                }
            }
        }

        private void Quoted(char q)
        {
            var start = _i;
            _i++;
            var sb = new StringBuilder();
            while (_i < s.Length && s[_i] != q && s[_i] != '\n')
            {
                if (s[_i] == '\\' && _i + 1 < s.Length) { sb.Append(s[_i + 1]); _i += 2; }
                else { sb.Append(s[_i]); _i++; }
            }
            _i++;
            Add(found, lines, sb.ToString(), start, _i - 1, JsFree);
        }

        private void Template()
        {
            var start = _i;
            _i++;
            var sb = new StringBuilder();
            while (_i < s.Length && s[_i] != '`')
            {
                if (s[_i] == '\\' && _i + 1 < s.Length) { sb.Append(s[_i + 1]); _i += 2; }
                else if (s[_i] == '$' && _i + 1 < s.Length && s[_i + 1] == '{')
                {
                    _i += 2; sb.Append(' ');
                    var p = _prev; var w = _prevWord;
                    _prev = '{'; _prevWord = "";
                    Code(true);
                    _prev = p; _prevWord = w;
                }
                else { sb.Append(s[_i]); _i++; }
            }
            _i++;
            Add(found, lines, sb.ToString(), start, _i - 1, JsFree);
        }

        private void Regexp()
        {
            _i++;
            var inClass = false;
            while (_i < s.Length && s[_i] != '\n')
            {
                var c = s[_i];
                if (c == '\\') { _i += 2; continue; }
                if (c == '[') inClass = true;
                else if (c == ']') inClass = false;
                else if (c == '/' && !inClass) { _i++; break; }
                _i++;
            }
            while (_i < s.Length && char.IsLetter(s[_i])) _i++;
        }
    }

    private static List<Finding> ScanJs(string src)
    {
        var found = new List<Finding>();
        new JsScanner(src, new Lines(src), found).Run();
        return found;
    }

    // ---------- HTML und XAML ----------

    private static readonly Regex MarkupRx = new(
        @"<(/?)([A-Za-z][\w.:\-]*)((?:""[^""]*""|'[^']*'|[^>""'])*)>|([^<]+)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex AttrRx = new(
        @"([\w:\-.]+)\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> Voids = new(StringComparer.OrdinalIgnoreCase)
        { "meta", "link", "br", "hr", "img", "input", "source", "area", "base", "col", "embed", "wbr" };

    private static string Blank(string src, Regex rx) =>
        rx.Replace(src, m => Regex.Replace(m.Value, @"[^\r\n]", " "));

    private static readonly Regex Comments = new(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Prolog = new(@"<\?.*?\?>|<!DOCTYPE[^>]*>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ScriptStyle = new(@"(?<=<script[^>]*>).*?(?=</script>)|(?<=<style[^>]*>).*?(?=</style>)", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static List<Finding> ScanMarkup(string src, bool html)
    {
        var found = new List<Finding>();
        var lines = new Lines(src);
        var clean = Blank(Blank(src, Comments), Prolog);
        if (html) clean = Blank(clean, ScriptStyle);
        string[] attrs = html ? ["title", "aria-label", "placeholder", "alt"] : ["Title", "Text", "Content", "ToolTip", "Header"];
        var stack = new List<(string Name, bool HasData)>();
        foreach (Match m in MarkupRx.Matches(clean))
        {
            if (m.Groups[4].Success)
            {
                var raw = m.Groups[4].Value;
                var text = WebUtility.HtmlDecode(raw).Trim();
                if (text.Length == 0 || text.StartsWith('{')) continue;
                if (html && stack.Any(e => e.HasData)) continue;
                Add(found, lines, text, m.Groups[4].Index, m.Groups[4].Index + raw.Length - 1, null);
                continue;
            }
            var name = m.Groups[2].Value;
            if (m.Groups[1].Value == "/")
            {
                var k = stack.FindLastIndex(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
                if (k >= 0) stack.RemoveRange(k, stack.Count - k);
                continue;
            }
            var attrText = m.Groups[3].Value;
            var present = new Dictionary<string, (string Value, int Pos)>(StringComparer.Ordinal);
            foreach (Match a in AttrRx.Matches(attrText))
            {
                var g = a.Groups[2].Success ? a.Groups[2] : a.Groups[3];
                present[a.Groups[1].Value] = (g.Value, m.Groups[3].Index + g.Index);
            }
            foreach (var attr in attrs)
            {
                if (!present.TryGetValue(attr, out var v)) continue;
                var value = WebUtility.HtmlDecode(v.Value);
                if (value.StartsWith('{')) continue;
                if (html && present.ContainsKey("data-t-" + attr)) continue;
                Add(found, lines, value, v.Pos, v.Pos + v.Value.Length, null);
            }
            var selfClosing = attrText.TrimEnd().EndsWith('/');
            if (!(html && Voids.Contains(name)) && !selfClosing)
                stack.Add((name, html && present.ContainsKey("data-t")));
        }
        return found;
    }

    // ---------- Dateien ----------

    private static List<Finding> Scan(string kind, string src) => kind switch
    {
        "cs" => ScanCs(src),
        "js" => ScanJs(src),
        "html" => ScanMarkup(src, true),
        "xaml" => ScanMarkup(src, false),
        _ => throw new ArgumentException(kind),
    };

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ClaudeCockpit.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"ClaudeCockpit.slnx nicht gefunden über {AppContext.BaseDirectory}");
    }

    private static bool Skipped(string rel) =>
        rel.Contains("/bin/") || rel.Contains("/obj/") || rel.Contains("/vendor/");

    private static bool AlwaysFree(string rel) =>
        (rel.StartsWith("src/ClaudeCockpit.Core/Texts/", StringComparison.Ordinal) && rel.EndsWith(".De.cs", StringComparison.Ordinal))
        || (rel.StartsWith("src/ClaudeCockpit.App/wwwroot/js/texts/", StringComparison.Ordinal) && rel.EndsWith(".de.js", StringComparison.Ordinal))
        || rel == "src/ClaudeCockpit.App/wwwroot/js/guide-hints.js";

    private static readonly Lazy<SortedDictionary<string, List<Finding>>> All = new(() =>
    {
        var root = RepoRoot();
        var src = Path.Combine(root, "src");
        var files = new List<string>();
        files.AddRange(Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories));
        files.AddRange(Directory.EnumerateFiles(src, "*.xaml", SearchOption.AllDirectories));
        foreach (var wwwroot in Directory.EnumerateDirectories(src, "wwwroot", SearchOption.AllDirectories))
        {
            var js = Path.Combine(wwwroot, "js");
            if (Directory.Exists(js)) files.AddRange(Directory.EnumerateFiles(js, "*.js", SearchOption.AllDirectories));
            files.AddRange(Directory.EnumerateFiles(wwwroot, "*.html", SearchOption.TopDirectoryOnly));
        }
        var result = new SortedDictionary<string, List<Finding>>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (Skipped("/" + rel) || AlwaysFree(rel)) continue;
            var kind = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".cs" => "cs", ".js" => "js", ".html" => "html", _ => "xaml",
            };
            var hits = Scan(kind, File.ReadAllText(file, Encoding.UTF8));
            if (hits.Count > 0) result[rel] = hits;
        }
        return result;
    });

    private static List<string> Pending()
    {
        var path = Path.Combine(RepoRoot(), "tests", "ClaudeCockpit.App.JsTests", "GermanTextPending.txt");
        return File.ReadAllLines(path, Encoding.UTF8)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();
    }

    // ---------- Tests ----------

    [Theory]
    [InlineData("cs", "var a = \"Ordner öffnen\";", 1)]
    [InlineData("cs", "var a = \"Open folder\";", 0)]
    [InlineData("cs", "var a = \"--cockpit-cwd\"; var b = \"yyyy-MM-dd\";", 0)]
    [InlineData("cs", "log.Info(\"Sitzung gestartet\");", 0)]
    [InlineData("cs", "throw new ArgumentException(\"Ungültiger Wert\");", 0)]
    [InlineData("cs", "var a = \"Ordner öffnen\"; // de: Protokoll", 0)]
    [InlineData("cs", "var a = \"Ordner öffnen\"; // de: Claude", 0)]
    [InlineData("cs", "// var a = \"Ordner öffnen\";\nvar b = 1;", 0)]
    [InlineData("cs", "/* \"Datei nicht gefunden\" */ var b = 1;", 0)]
    [InlineData("cs", "var a = \"Er sagte \\\"Datei und Ordner\\\" \";", 1)]
    [InlineData("cs", "var a = \"x\\\\\"; var c = \"Open\";", 0)]
    [InlineData("cs", "var a = @\"C:\\Pfad\\\"; var c = \"öffnen\";", 1)]
    [InlineData("cs", "var a = @\"say \"\"Open\"\" now\";", 0)]
    [InlineData("cs", "var a = $\"{(x ? \"x\" : \"y\")} Open\";", 0)]
    [InlineData("cs", "var a = $\"{n} Dateien öffnen\";", 1)]
    [InlineData("cs", "var a = $\"{{Ordner}} {n}\";", 1)]
    [InlineData("cs", "var a = \"\"\"Datei nicht gefunden\"\"\";", 1)]
    [InlineData("cs", "var q = '\"'; var s = \"Open\";", 0)]
    [InlineData("cs", "var q = '\\''; var s = \"Datei\";", 1)]
    [InlineData("js", "const a = 'Ordner öffnen';", 1)]
    [InlineData("js", "const a = 'Open folder';", 0)]
    [InlineData("js", "// const a = 'Ordner öffnen';\n/* 'Datei' */ const b = 1;", 0)]
    [InlineData("js", "console.log('Ordner öffnen');", 0)]
    [InlineData("js", "const r = /'/; const t = \"Open\";", 0)]
    [InlineData("js", "const r = /[/']\\//; const t = 'Datei';", 1)]
    [InlineData("js", "const t = 'It\\'s fine'; const u = \"Open\";", 0)]
    [InlineData("js", "const t = `${a} und ${b ? 'x' : 'y'}`;", 1)]
    [InlineData("js", "const t = `${a ? `Open` : 'x'} ok`;", 0)]
    [InlineData("js", "const a = 'Ordner öffnen'; // de: Testdaten", 0)]
    [InlineData("html", "<p>Ordner öffnen</p>", 1)]
    [InlineData("html", "<p data-t=\"a.b\">Ordner öffnen</p>", 0)]
    [InlineData("html", "<p>Open folder</p>", 0)]
    [InlineData("html", "<button title=\"Ordner öffnen\">x</button>", 1)]
    [InlineData("html", "<button title=\"Ordner öffnen\" data-t-title=\"a.b\">x</button>", 0)]
    [InlineData("html", "<!-- Ordner öffnen -->\n<p>x</p>", 0)]
    [InlineData("html", "<p>Ordner öffnen</p> <!-- de: Protokoll -->", 0)]
    [InlineData("html", "<img alt=\"Schließen\">", 1)]
    [InlineData("xaml", "<Button Content=\"Schließen\" />", 1)]
    [InlineData("xaml", "<Button Content=\"{Binding Name}\" />", 0)]
    [InlineData("xaml", "<!-- Schließen -->\n<Grid x:Name=\"Root\"/>", 0)]
    [InlineData("xaml", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Window Title=\"Cockpit\"/>", 0)]
    [InlineData("cs", "var a = \"Vorschau\";", 1)]
    [InlineData("cs", "var a = \"vorschau\";", 0)]
    [InlineData("js", "const a = 'Standard';", 0)]
    [InlineData("js", "const a = 'gestern';", 1)]
    [InlineData("js", "bridge.log('Vorschau geladen');", 0)]
    [InlineData("js", "Guarded('Vorschau geladen');", 1)]
    [InlineData("html", "<h1>Nutzung</h1>", 1)]
    [InlineData("html", "<title>Agenten – Claude Cockpit</title>", 1)]
    [InlineData("js", "const a = 'Zeitraum';", 1)]
    [InlineData("js", "const a = 'Projekte';", 1)]
    [InlineData("js", "const a = 'Gesamt';", 1)]
    [InlineData("js", "const a = 'Kosten';", 1)]
    [InlineData("js", "const a = 'Titel';", 1)]
    [InlineData("js", "const a = 'Period';", 0)]
    [InlineData("js", "const a = 'Termine';", 1)]
    [InlineData("js", "const a = 'Fahrplan';", 1)]
    [InlineData("js", "const a = 'Verpasst';", 1)]
    [InlineData("js", "const a = 'Eingereiht';", 1)]
    [InlineData("js", "const a = 'Freigabemodus';", 1)]
    [InlineData("js", "const a = 'Regeln';", 1)]
    [InlineData("js", "const a = 'Formular';", 1)]
    [InlineData("js", "const a = 'Ergebnis';", 1)]
    [InlineData("cs", "var a = \"Ergebnis\";", 1)]
    [InlineData("cs", "Log.Info(\"Ergebnis\");", 0)]
    [InlineData("js", "const a = 'Timetable';", 0)]
    [InlineData("js", "const a = 'Rules';", 0)]
    public void Erkennung_Selbsttest(string kind, string source, int expected)
    {
        var found = Scan(kind, source);
        Assert.True(found.Count == expected, $"{kind}: {source} -> {found.Count} Funde ({string.Join(" | ", found.Select(f => f.Line + ":" + f.Text))})");
    }

    [Fact]
    public void Woerter_kommen_aus_der_Datei()
    {
        var (ignoreArr, exactArr) = ReadWords();
        var ignore = ignoreArr.ToList();
        var exact = exactArr.ToList();
        string[] e1 =
        [
            "und", "oder", "nicht", "kein", "keine", "wird", "wurde", "ist", "sind", "bitte", "noch", "mit", "für", "von",
            "der", "die", "das", "den", "dem", "ein", "eine", "auf", "aus", "bei", "nach", "über", "öffnen", "Fehler",
            "Datei", "Ordner", "Sitzung", "Aufgabe", "heute", "gestern", "weitere",
        ];
        Assert.NotEmpty(exact);
        Assert.All(e1, w => Assert.Contains(w, ignore));
        var all = ignore.Concat(exact).Select(w => w.ToLowerInvariant()).ToList();
        Assert.True(all.Distinct().Count() == all.Count, "Wort doppelt: " + string.Join(", ", all.GroupBy(w => w).Where(g => g.Count() > 1).Select(g => g.Key)));
        string[] mustExact =
        [
            "Agenten", "Nutzung", "Vorschau", "Dateien", "Nachrichten", "Artefakte", "Artefakt", "Verlauf", "Kacheln", "Liste", "Einklappen",
            "Ausklappen", "Andocken", "Abdocken", "Fenster", "Reiter", "Treffer", "Seitenleiste", "Hinweis", "Zentrale", "Anzeige", "Suchen",
            "Weiter", "Modell", "Diktat", "Kontext", "Kontingent", "Abbrechen", "Speichern", "Kopieren", "Erneut", "Aktualisieren", "Starten",
            "Beenden", "Stoppen", "Fertig", "Wartet", "Sitzungen", "Hintergrund", "Freigabe", "Frage", "Zeilen", "Zeichen", "Rahmen", "Ansicht",
            "Kurzblick", "Hilfe", "Tasten", "Archiv", "Aufgaben", "Statistik", "Anleitung", "Einstellungen", "Ablageort", "Befehl", "Ergebnis",
        ];
        Assert.All(mustExact, w => Assert.Contains(w, exact));
        Assert.DoesNotContain(exact.Concat(ignore), w => w is "Standard" or "Agent" or "Editor" or "Taste");
    }

    [Fact]
    public void Kein_deutscher_Text_ausserhalb_der_Textmodule()
    {
        var pending = Pending().ToHashSet(StringComparer.Ordinal);
        var bad = All.Value.Where(kv => !pending.Contains(kv.Key)).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"Dateien mit deutschem Text, nicht auf GermanTextPending.txt ({bad.Count}):");
        foreach (var (file, hits) in bad) sb.AppendLine($"  {file} ({hits.Count} Funde)");
        foreach (var (file, hits) in bad.Take(15))
            foreach (var h in hits.Take(3)) sb.AppendLine($"  {file}:{h.Line}  {h.Text}");
        Assert.True(bad.Count == 0, sb.ToString());
    }

    [Fact]
    public void Ausnahmeliste_nennt_nur_Dateien_mit_deutschem_Text()
    {
        var root = RepoRoot();
        var bad = new List<string>();
        foreach (var entry in Pending())
        {
            if (!File.Exists(Path.Combine(root, entry.Replace('/', Path.DirectorySeparatorChar)))) bad.Add(entry + " (fehlt)");
            else if (!All.Value.ContainsKey(entry)) bad.Add(entry + " (ohne Fund, bitte streichen)");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Ausnahmeliste_wird_nur_kuerzer()
    {
        var entries = Pending();
        Assert.True(entries.Count <= PendingCeiling, $"{entries.Count} Einträge, erlaubt höchstens {PendingCeiling}");
        var sorted = entries.OrderBy(e => e, StringComparer.Ordinal).ToList();
        Assert.True(entries.SequenceEqual(sorted), "GermanTextPending.txt ist nicht sortiert");
        Assert.True(entries.Distinct(StringComparer.Ordinal).Count() == entries.Count, "GermanTextPending.txt hat Doppel");
        Assert.DoesNotContain(entries, e => e.Contains('\\'));
    }
}
