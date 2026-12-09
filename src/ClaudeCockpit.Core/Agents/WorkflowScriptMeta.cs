// WorkflowScriptMeta.cs – Phasen aus dem meta-Block eines Workflow-Skripts (`export const meta = { … }`)
// Zweck: Die Gates eines Laufs kommen live aus meta.phases des Skripts –
//        aus tool_input.script des Workflow-Aufrufs bzw. der Datei unter scriptPath. Claude Code verlangt,
//        dass `export const meta` die erste Anweisung und ein reines Objektliteral ist (Doku Workflows, „Edit a saved
//        script“: „keep export const meta as the first statement, and keep it a plain object literal“; ein phase()-Titel
//        entspricht genau dem title eines Eintrags). Deshalb genügt ein kleiner Leser statt einer JS-Engine.
// Stand: 2026-10-21
namespace ClaudeCockpit.Core.Agents;

/// <summary>Eine Phase eines Workflows (ein Gate): Titel wie in <c>phase('…')</c>, optional eine Beschreibung.</summary>
public sealed record WorkflowPhase(string Title, string? Detail);

public static class WorkflowScriptMeta
{
    /// <summary>Längere Skripte werden nicht gelesen (1 MiB Zeichen).</summary>
    public const int MaxScriptChars = 1_048_576;

    /// <summary>Höchste Verschachtelung von Objekten und Arrays; das meta-Objekt selbst ist Tiefe 1.</summary>
    private const int MaxDepth = 32;

    /// <summary>
    /// Phasen aus <c>meta.phases</c>. null = kein lesbares <c>meta</c> (fehlt, ist nicht die erste Anweisung, enthält
    /// etwas anderes als Literale, ist nicht geschlossen, Skript leer oder länger als <see cref="MaxScriptChars"/>);
    /// leere Liste = <c>phases</c> fehlt, ist leer oder kein Array. Einträge: Objekte mit Text-<c>title</c> (optional
    /// Text-<c>detail</c>), Texte als Titel; Einträge ohne Titel aus Text (auch leer oder nur Leerraum) entfallen. Bei
    /// doppelten Schlüsseln gilt der letzte (wie in JS). Titel und Beschreibung bleiben, wie sie im Skript stehen
    /// (Vergleich mit dem Journal macht der Tracker nach Trim). Wirft nie.
    /// </summary>
    public static IReadOnlyList<WorkflowPhase>? ReadPhases(string? script)
    {
        if (string.IsNullOrEmpty(script) || script.Length > MaxScriptChars) return null;
        var reader = new Reader(script);
        if (!reader.TryReadMeta(out var meta)) return null;
        if (!meta.TryGetValue("phases", out var value) || value is not List<object?> list) return [];

        var phases = new List<WorkflowPhase>();
        foreach (var item in list)
        {
            switch (item)
            {
                case string title when !string.IsNullOrWhiteSpace(title):
                    phases.Add(new WorkflowPhase(title, null));
                    break;
                case Dictionary<string, object?> entry
                    when entry.TryGetValue("title", out var t) && t is string title && !string.IsNullOrWhiteSpace(title):
                    var detail = entry.TryGetValue("detail", out var d) && d is string s && !string.IsNullOrWhiteSpace(s) ? s : null;
                    phases.Add(new WorkflowPhase(title, detail));
                    break;
            }
        }
        return phases.ToArray();
    }

    /// <summary>
    /// Kleiner Leser für den meta-Block. Werte: <see cref="Dictionary{TKey,TValue}"/> (Objekt), <see cref="List{T}"/>
    /// (Array), <see cref="string"/> (Text), <see cref="Literal"/> (Zahl, Wahrheitswert, null – ihr Wert wird nicht
    /// gebraucht). Jede Methode liefert false bei allem, was sie nicht versteht; dann ist das ganze meta unlesbar.
    /// </summary>
    private sealed class Reader(string text)
    {
        private static readonly object Literal = new();
        private readonly string _s = text;
        private int _pos;

        public bool TryReadMeta(out Dictionary<string, object?> meta)
        {
            meta = null!;
            // erste Anweisung: export const meta = { … }; dazwischen Leerraum und Kommentare
            if (!SkipTrivia() || !Keyword("export") || !SkipTrivia(required: true)
                || !Keyword("const") || !SkipTrivia(required: true)
                || !Keyword("meta") || !SkipTrivia() || !Expect('=') || !SkipTrivia()
                || Peek() != '{')
                return false;
            if (!TryReadValue(depth: 0, out var value) || value is not Dictionary<string, object?> obj) return false;
            meta = obj;
            return true;
        }

        private char Peek(int offset = 0) => _pos + offset < _s.Length ? _s[_pos + offset] : '\0';
        private bool AtEnd => _pos >= _s.Length;

        private bool Expect(char c)
        {
            if (AtEnd || _s[_pos] != c) return false;
            _pos++;
            return true;
        }

        /// <summary>Genau dieses Wort, danach kein Zeichen eines Bezeichners (<c>metadata</c> ist nicht <c>meta</c>).</summary>
        private bool Keyword(string word)
        {
            if (_pos + word.Length > _s.Length || !_s.AsSpan(_pos, word.Length).SequenceEqual(word)) return false;
            if (_pos + word.Length < _s.Length && IsIdentifierPart(_s[_pos + word.Length])) return false;
            _pos += word.Length;
            return true;
        }

        /// <summary>Überspringt Leerraum, <c>// …</c> und <c>/* … */</c>; false bei offenem Blockkommentar oder,
        /// mit <paramref name="required"/>, wenn nichts übersprungen wurde (zwischen zwei Wörtern).</summary>
        private bool SkipTrivia(bool required = false)
        {
            var start = _pos;
            while (!AtEnd)
            {
                var c = _s[_pos];
                if (char.IsWhiteSpace(c) || c == '\uFEFF') { _pos++; continue; }
                if (c == '/' && Peek(1) == '/')
                {
                    _pos += 2;
                    while (!AtEnd && !IsLineTerminator(_s[_pos])) _pos++;
                    continue;
                }
                if (c == '/' && Peek(1) == '*')
                {
                    var end = _s.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                    if (end < 0) return false;
                    _pos = end + 2;
                    continue;
                }
                break;
            }
            return !required || _pos > start;
        }

        private bool TryReadValue(int depth, out object? value)
        {
            value = null;
            if (AtEnd) return false;
            var c = _s[_pos];
            switch (c)
            {
                case '{': return TryReadObject(depth + 1, out value);
                case '[': return TryReadArray(depth + 1, out value);
                case '\'' or '"' or '`':
                    if (!TryReadString(out var text)) return false;
                    value = text;
                    return true;
            }
            if (Keyword("true") || Keyword("false") || Keyword("null") || TryReadNumber())
            {
                value = Literal;
                return true;
            }
            return false;
        }

        private bool TryReadObject(int depth, out object? value)
        {
            value = null;
            if (depth > MaxDepth) return false;
            _pos++; // '{'
            var obj = new Dictionary<string, object?>(StringComparer.Ordinal);
            while (true)
            {
                if (!SkipTrivia()) return false;
                if (Expect('}')) { value = obj; return true; }
                if (!TryReadKey(out var key) || !SkipTrivia() || !Expect(':') || !SkipTrivia()
                    || !TryReadValue(depth, out var member) || !SkipTrivia())
                    return false;
                obj[key] = member; // doppelter Schlüssel: der letzte gilt
                if (Expect(',')) continue;   // auch ein abschließendes Komma vor '}'
                if (Expect('}')) { value = obj; return true; }
                return false;
            }
        }

        private bool TryReadArray(int depth, out object? value)
        {
            value = null;
            if (depth > MaxDepth) return false;
            _pos++; // '['
            var list = new List<object?>();
            while (true)
            {
                if (!SkipTrivia()) return false;
                if (Expect(']')) { value = list; return true; }
                if (!TryReadValue(depth, out var item) || !SkipTrivia()) return false; // ',' an dieser Stelle = Lücke → false
                list.Add(item);
                if (Expect(',')) continue;   // auch ein abschließendes Komma vor ']'
                if (Expect(']')) { value = list; return true; }
                return false;
            }
        }

        /// <summary>Schlüssel als Bezeichner (Buchstabe, <c>_</c>, <c>$</c>, danach auch Ziffern) oder Text in
        /// <c>'…'</c>/<c>"…"</c>. Zahlen, Backticks, <c>[…]</c> und <c>...</c> sind keine Schlüssel.</summary>
        private bool TryReadKey(out string key)
        {
            key = string.Empty;
            if (AtEnd) return false;
            var c = _s[_pos];
            if (c is '\'' or '"') return TryReadString(out key);
            if (!IsIdentifierStart(c)) return false;
            var start = _pos;
            while (!AtEnd && IsIdentifierPart(_s[_pos])) _pos++;
            key = _s[start.._pos];
            return true;
        }

        /// <summary>Text in <c>'…'</c>, <c>"…"</c> oder <c>`…`</c>. Escapes nur <c>\'</c>, <c>\"</c>, <c>\\</c>,
        /// <c>\n</c>; ein Zeilenumbruch nur im Backtick (CR LF und CR dort als LF wie in JS); <c>${</c> im Backtick
        /// → false.</summary>
        private bool TryReadString(out string text)
        {
            text = string.Empty;
            var quote = _s[_pos++];
            var sb = new System.Text.StringBuilder();
            while (!AtEnd)
            {
                var c = _s[_pos++];
                if (c == quote) { text = sb.ToString(); return true; }
                switch (c)
                {
                    case '\\':
                        if (AtEnd) return false;
                        var e = _s[_pos++];
                        switch (e)
                        {
                            case '\'' or '"' or '\\': sb.Append(e); break;
                            case 'n': sb.Append('\n'); break;
                            default: return false;
                        }
                        break;
                    case '$' when quote == '`' && Peek() == '{':
                        return false;
                    case '\r' when quote == '`':
                        if (Peek() == '\n') _pos++;
                        sb.Append('\n');
                        break;
                    default:
                        if (quote != '`' && c is '\n' or '\r') return false; // U+2028/2029 sind in Texten erlaubt (ES2019)
                        sb.Append(c);
                        break;
                }
            }
            return false; // nicht geschlossen
        }

        /// <summary>Dezimalzahl: optional <c>+</c>/<c>-</c>, Ziffern mit optionalem Bruch oder <c>.5</c>, optional
        /// Exponent; danach kein Zeichen eines Bezeichners und kein Punkt (<c>0x10</c>, <c>1_000</c>, <c>10n</c> → false).</summary>
        private bool TryReadNumber()
        {
            var start = _pos;
            if (Peek() is '+' or '-') _pos++;
            var digits = 0;
            while (char.IsAsciiDigit(Peek())) { _pos++; digits++; }
            if (Peek() == '.')
            {
                _pos++;
                while (char.IsAsciiDigit(Peek())) { _pos++; digits++; }
            }
            if (digits == 0) { _pos = start; return false; }
            if (Peek() is 'e' or 'E')
            {
                _pos++;
                if (Peek() is '+' or '-') _pos++;
                if (!char.IsAsciiDigit(Peek())) { _pos = start; return false; }
                while (char.IsAsciiDigit(Peek())) _pos++;
            }
            if (!AtEnd && (IsIdentifierPart(_s[_pos]) || _s[_pos] == '.')) { _pos = start; return false; }
            return true;
        }

        private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c is '_' or '$';
        private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';
        private static bool IsLineTerminator(char c) => c is '\n' or '\r' or '\u2028' or '\u2029';
    }
}
