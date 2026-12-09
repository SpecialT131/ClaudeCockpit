// ArchiveQuery.cs – Suchbegriffe des Archivs und Fundstellen in einem Text
// Zweck: Parse zerlegt die Eingabe,
//        ToMatch baut daraus den MATCH-Ausdruck für FTS5 (jeder Begriff als "…"-Phrase, " verdoppelt, mit AND; so ist kein
//        Zeichen der Eingabe FTS5-Syntax, Recherche 2 „Sonderzeichen“). Find sucht dieselben Begriffe in einem Textteil
//        (ArchiveText.Parts) und liefert jedes Vorkommen mit Stelle und Länge – die Fundstellen, die FTS5 nicht liefert
//        (Recherche, Ergebnis 2).
// Stand: 2026-12-07
using System.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Eine Fundstelle im Strang: Eintrag, Teil des Eintrags (<see cref="ArchiveIndex.ItemParts"/>), Stelle und
/// Länge im Text dieses Teils (UTF-16-Zeichen).</summary>
public sealed record Occurrence(int Item, int Part, int Start, int Length);

/// <summary>Zerlegte Suche: Begriffe (UND im selben Ereignis) und ggf. ein Hinweis statt einer Suche.</summary>
public sealed record ArchiveQuery(IReadOnlyList<string> Terms, string? Error)
{
    /// <summary>Kürzer findet der Tokenizer trigram nichts.</summary>
    public const int MinTermChars = 3;

    public static string TooShort => ArchiveTexts.Current.TermTooShort;

    /// <summary>true ohne Begriff.</summary>
    public bool IsEmpty => Terms.Count == 0;

    /// <summary>Leerraum trennt Begriffe, "…" bildet eine Phrase (ein offenes " reicht bis zum Ende, leere Phrasen
    /// entfallen), „\“ wird „/“. Ein Begriff unter <see cref="MinTermChars"/> Zeichen (Codepunkte, wie FTS5 zählt) setzt
    /// <see cref="Error"/>.</summary>
    public static ArchiveQuery Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var terms = new List<string>();
        var i = 0;
        while (i < input.Length)
        {
            var c = input[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            int start, end;
            if (c == '"')
            {
                start = i + 1;
                var close = input.IndexOf('"', start);
                end = close < 0 ? input.Length : close;
                i = close < 0 ? input.Length : close + 1;
                if (string.IsNullOrWhiteSpace(input[start..end])) continue;
            }
            else
            {
                start = i;
                while (i < input.Length && !char.IsWhiteSpace(input[i]) && input[i] != '"') i++;
                end = i;
            }
            terms.Add(ArchiveText.Normalize(input[start..end]));
        }
        var error = terms.Any(t => CodePoints(t) < MinTermChars) ? TooShort : null;
        return new ArchiveQuery(terms, error);
    }

    /// <summary>MATCH-Ausdruck: jeder Begriff als "…"-Phrase (" verdoppelt), verbunden mit AND.</summary>
    public string ToMatch() => string.Join(" AND ", Terms.Select(t => "\"" + t.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""));

    /// <summary>Jedes Vorkommen jedes Begriffs in <paramref name="text"/> nach der Faltung von FTS5; je Begriff ohne
    /// Überlappung, geordnet nach Stelle, dann Länge.</summary>
    public static IReadOnlyList<(int Start, int Length)> Find(string text, ArchiveQuery q)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(q);
        if (q.IsEmpty || q.Error is not null || text.Length == 0) return [];
        var folded = Fold(text);
        var found = new List<(int Start, int Length)>();
        foreach (var term in q.Terms)
        {
            var t = Fold(term);
            if (t.Length == 0) continue;
            for (var at = folded.IndexOf(t, StringComparison.Ordinal); at >= 0;
                 at = at + t.Length < folded.Length ? folded.IndexOf(t, at + t.Length, StringComparison.Ordinal) : -1)
                found.Add((at, t.Length));
        }
        if (q.Terms.Count > 1) found.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Length.CompareTo(b.Length));
        return found;
    }

    /// <summary>Faltung wie FTS5 trigram mit case_sensitive 0, ohne remove_diacritics (Kopf); gleiche Länge.</summary>
    public static string Fold(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var chars = s.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (c < 128)
            {
                if (c is >= 'A' and <= 'Z') chars[i] = (char)(c + 32);
            }
            else if (char.IsHighSurrogate(c))
            {
                if (i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
                {
                    var cp = char.ConvertToUtf32(c, chars[i + 1]);
                    if (cp is >= 66560 and < 66600)
                    {
                        var low = char.ConvertFromUtf32(cp + 40);
                        chars[i] = low[0];
                        chars[i + 1] = low[1];
                    }
                    i++;
                }
                else chars[i] = '�';
            }
            else if (char.IsLowSurrogate(c) || c is '￾' or '￿') chars[i] = '�';
            else chars[i] = (char)FoldBmp(c);
        }
        return new string(chars);
    }

    private static int CodePoints(string s)
    {
        var n = 0;
        foreach (var _ in s.EnumerateRunes()) n++;
        return n;
    }

    // --- Tabelle aus sqlite3Fts5UnicodeFold (fts5_unicode2.c, SQLite 3.53.3) ---

    /// <summary>Faltung eines Zeichens der BMP ab 128: Regel der Spanne, in der es liegt (Kommentar der Quelle:
    /// Bit 0 der Flags = nur jedes zweite Zeichen ab iCode; Flags &gt;&gt; 1 = Stelle in <see cref="Offsets"/>).</summary>
    private static int FoldBmp(int c)
    {
        int lo = 0, hi = Entries.Length / 3 - 1, res = -1;
        while (hi >= lo)
        {
            var mid = (hi + lo) / 2;
            if (c - Entries[mid * 3] >= 0)
            {
                res = mid;
                lo = mid + 1;
            }
            else hi = mid - 1;
        }
        if (res < 0) return c;
        int code = Entries[res * 3], flags = Entries[res * 3 + 1], range = Entries[res * 3 + 2];
        if (c < code + range && (0x01 & flags & (code ^ c)) == 0) return (c + Offsets[flags >> 1]) & 0xFFFF;
        return c;
    }

    /// <summary>aEntry: je Regel iCode, flags, nRange.</summary>
    private static readonly int[] Entries =
    [
        65, 14, 26, 181, 64, 1, 192, 14, 23, 216, 14, 7, 256, 1, 48, 306, 1, 6, 313, 1, 16, 330, 1, 46, 376, 116, 1,
        377, 1, 6, 383, 104, 1, 385, 50, 1, 386, 1, 4, 390, 44, 1, 391, 0, 1, 393, 42, 2, 395, 0, 1, 398, 32, 1,
        399, 38, 1, 400, 40, 1, 401, 0, 1, 403, 42, 1, 404, 46, 1, 406, 52, 1, 407, 48, 1, 408, 0, 1, 412, 52, 1,
        413, 54, 1, 415, 56, 1, 416, 1, 6, 422, 60, 1, 423, 0, 1, 425, 60, 1, 428, 0, 1, 430, 60, 1, 431, 0, 1,
        433, 58, 2, 435, 1, 4, 439, 62, 1, 440, 0, 1, 444, 0, 1, 452, 2, 1, 453, 0, 1, 455, 2, 1, 456, 0, 1,
        458, 2, 1, 459, 1, 18, 478, 1, 18, 497, 2, 1, 498, 1, 4, 502, 122, 1, 503, 134, 1, 504, 1, 40, 544, 110, 1,
        546, 1, 18, 570, 70, 1, 571, 0, 1, 573, 108, 1, 574, 68, 1, 577, 0, 1, 579, 106, 1, 580, 28, 1, 581, 30, 1,
        582, 1, 10, 837, 36, 1, 880, 1, 4, 886, 0, 1, 902, 18, 1, 904, 16, 3, 908, 26, 1, 910, 24, 2, 913, 14, 17,
        931, 14, 9, 962, 0, 1, 975, 4, 1, 976, 140, 1, 977, 142, 1, 981, 146, 1, 982, 144, 1, 984, 1, 24, 1008, 136, 1,
        1009, 138, 1, 1012, 130, 1, 1013, 128, 1, 1015, 0, 1, 1017, 152, 1, 1018, 0, 1, 1021, 110, 3, 1024, 34, 16,
        1040, 14, 32, 1120, 1, 34, 1162, 1, 54, 1216, 6, 1, 1217, 1, 14, 1232, 1, 88, 1329, 22, 38, 4256, 66, 38,
        4295, 66, 1, 4301, 66, 1, 7680, 1, 150, 7835, 132, 1, 7838, 96, 1, 7840, 1, 96, 7944, 150, 8, 7960, 150, 6,
        7976, 150, 8, 7992, 150, 8, 8008, 150, 6, 8025, 151, 8, 8040, 150, 8, 8072, 150, 8, 8088, 150, 8, 8104, 150, 8,
        8120, 150, 2, 8122, 126, 2, 8124, 148, 1, 8126, 100, 1, 8136, 124, 4, 8140, 148, 1, 8152, 150, 2, 8154, 120, 2,
        8168, 150, 2, 8170, 118, 2, 8172, 152, 1, 8184, 112, 2, 8186, 114, 2, 8188, 148, 1, 8486, 98, 1, 8490, 92, 1,
        8491, 94, 1, 8498, 12, 1, 8544, 8, 16, 8579, 0, 1, 9398, 10, 26, 11264, 22, 47, 11360, 0, 1, 11362, 88, 1,
        11363, 102, 1, 11364, 90, 1, 11367, 1, 6, 11373, 84, 1, 11374, 86, 1, 11375, 80, 1, 11376, 82, 1, 11378, 0, 1,
        11381, 0, 1, 11390, 78, 2, 11392, 1, 100, 11499, 1, 4, 11506, 0, 1, 42560, 1, 46, 42624, 1, 24, 42786, 1, 14,
        42802, 1, 62, 42873, 1, 4, 42877, 76, 1, 42878, 1, 10, 42891, 0, 1, 42893, 74, 1, 42896, 1, 4, 42912, 1, 10,
        42922, 72, 1, 65313, 14, 26,
    ];

    /// <summary>aiOff: Abstand zum gefalteten Zeichen (modulo 65536).</summary>
    private static readonly int[] Offsets =
    [
        1, 2, 8, 15, 16, 26, 28, 32, 37, 38, 40, 48, 63, 64, 69, 71, 79, 80, 116, 202, 203, 205, 206, 207, 209, 210, 211,
        213, 214, 217, 218, 219, 775, 7264, 10792, 10795, 23228, 23256, 30204, 54721, 54753, 54754, 54756, 54787, 54793,
        54809, 57153, 57274, 57921, 58019, 58363, 61722, 65268, 65341, 65373, 65406, 65408, 65410, 65415, 65424, 65436,
        65439, 65450, 65462, 65472, 65476, 65478, 65480, 65482, 65488, 65506, 65511, 65514, 65521, 65527, 65528, 65529,
    ];
}
