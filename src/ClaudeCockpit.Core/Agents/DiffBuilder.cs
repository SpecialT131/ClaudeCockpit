// DiffBuilder.cs – Diff-Zeilen für den Verlauf eines Agenten und die Workfiles
// Zweck: Baut aus toolUseResult.structuredPatch, aus old_string und
//        new_string eines Edit (FromStrings; gleicher Anfang und gleiches Ende als Kontext, dazwischen alt und neu,
//        bewusst ohne LCS) bzw. aus dem Inhalt eines Write (FromContent) eine anzeigefertige Liste. Begrenzt auf
//        MaxLines Einträge (Köpfe und Kürzungshinweis mitgezählt) und MaxLineChars Zeichen je Zeile. Rein, ohne
//        Dateizugriff.
//        Die Erzeugung bricht nach MaxLines ab. FromContent und FromStrings
//        arbeiten über Zeilen-Spans (Grenzen per IndexOf/LastIndexOf, kein Substring je Zeile) und zählen hinter der
//        Grenze nur noch Zeilenumbrüche; FromPatch zählt die Einträge vorab und baut nur die gezeigten. Die Ausgabe
//        (Reihenfolge, Hinweistext, MaxLineChars) bleibt Zeichen für Zeichen dieselbe. Limit bleibt für fertige
//        Folgen. Op „+“/„-“ eines Patches als Literal statt eines eigenen 1-Zeichen-Strings je Zeile.
//        Agenten-Archiv: CountStrings und CountPatch zählen „+“/„-“ ungekürzt nach denselben Regeln (Align teilt
//        FromStrings und CountStrings die Suche nach gleichem Anfang und Ende).
// Stand: 2026-12-06
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Agents;

public static class DiffBuilder
{
    /// <summary>Höchstens so viele Einträge je Diff, Köpfe („@@ … @@“) und der Kürzungshinweis mitgezählt. Wird die
    /// Grenze überschritten, folgen auf die ersten <c>MaxLines - 1</c> Einträge der Hinweis (Op „@“)
    /// „… N weitere Zeilen“; N zählt alle nicht gezeigten Einträge.</summary>
    public const int MaxLines = 300;

    /// <summary>Höchstens so viele Zeichen Text je Zeile; eine längere Zeile wird auf diese Zahl gekürzt und bekommt
    /// „…“ dazu (also 501 Zeichen: die Grenze zählt den Text ohne den Marker). Nie mitten in einem Ersatzpaar (dann
    /// ein Zeichen weniger).</summary>
    public const int MaxLineChars = 500;

    /// <summary>Je Abschnitt ein Kopf <c>@@ -&lt;oldStart&gt;,&lt;oldLines&gt; +&lt;newStart&gt;,&lt;newLines&gt; @@</c> (Op „@“),
    /// danach die Zeilen: Präfix „+“ bzw. „-“ als Op, Präfix „ “ als Kontext; eine Zeile ohne diese Präfixe (etwa
    /// „\ No newline at end of file“) ganz als Kontext. Ein „\r“ am Zeilenende entfällt. Die Zahl der Einträge steht
    /// vorab fest (je Abschnitt 1 + Zeilen); gebaut werden nur die gezeigten.</summary>
    public static IReadOnlyList<DiffLine> FromPatch(IReadOnlyList<PatchHunk> hunks)
    {
        long total = 0;
        foreach (var h in hunks) total += 1 + h.Lines.Count;
        var take = Shown(total);
        var shown = new List<DiffLine>(take + 1);
        foreach (var line in PatchLines(hunks))
        {
            if (shown.Count == take) break;
            shown.Add(ClipText(line));
        }
        AddHint(shown, total);
        return shown;
    }

    /// <summary>Diff aus den Eingaben eines Edit: gleiche Zeilen am Anfang und am Ende als Kontext, alles dazwischen
    /// erst als „-“ (alt), dann als „+“ (neu). Zeilen getrennt an „\n“ (ein „\r“ davor entfällt); ein
    /// abschließender Zeilenumbruch ergibt keine leere Zeile, ein leerer Text keine Zeile.</summary>
    public static IReadOnlyList<DiffLine> FromStrings(string oldText, string newText)
    {
        ReadOnlySpan<char> a = oldText, b = newText;
        var (prefix, aStart, bStart, suffix, aEnd, bEnd) = Align(a, b);
        var restA = a[aStart..];
        var restB = b[bStart..];
        var oldMiddle = restA[..aEnd];
        var newMiddle = restB[..bEnd];
        var total = (long)prefix + CountLines(oldMiddle) + CountLines(newMiddle) + suffix;
        var take = Shown(total);
        var shown = new List<DiffLine>(take + 1);
        AppendLines(shown, take, " ", a[..aStart]);
        AppendLines(shown, take, "-", oldMiddle);
        AppendLines(shown, take, "+", newMiddle);
        AppendLines(shown, take, " ", restA[aEnd..]);
        AddHint(shown, total);
        return shown;
    }

    /// <summary>Ungekürzte Zahl der „+“- und „-“-Zeilen von <see cref="FromStrings"/>.</summary>
    internal static (int Added, int Removed) CountStrings(string oldText, string newText)
    {
        ReadOnlySpan<char> a = oldText, b = newText;
        var (_, aStart, bStart, _, aEnd, bEnd) = Align(a, b);
        return (CountLines(b[bStart..][..bEnd]), CountLines(a[aStart..][..aEnd]));
    }

    /// <summary>Ungekürzte Zahl der „+“- und „-“-Zeilen von <see cref="FromPatch"/>.</summary>
    internal static (int Added, int Removed) CountPatch(IReadOnlyList<PatchHunk> hunks)
    {
        int added = 0, removed = 0;
        foreach (var h in hunks)
            foreach (var line in h.Lines)
            {
                if (line.StartsWith('+')) added++;
                else if (line.StartsWith('-')) removed++;
            }
        return (added, removed);
    }

    /// <summary>Gleicher Anfang und gleiches Ende zweier Texte (Regel von <see cref="FromStrings"/>): Zahl der gleichen
    /// Zeilen vorn (<c>Prefix</c>) und hinten (<c>Suffix</c>), Beginn der ersten verschiedenen Zeile
    /// (<c>AStart</c>/<c>BStart</c>) und Beginn des gleichen Endes im Rest dahinter (<c>AEnd</c>/<c>BEnd</c>).</summary>
    private static (int Prefix, int AStart, int BStart, int Suffix, int AEnd, int BEnd) Align(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        // Gleicher Anfang: vorwärts Zeile für Zeile; aStart/bStart = Beginn der ersten verschiedenen Zeile.
        int prefix = 0, aStart = 0, bStart = 0;
        while (aStart < a.Length && bStart < b.Length)
        {
            var aNext = NextLine(a, aStart, out var lineA);
            var bNext = NextLine(b, bStart, out var lineB);
            if (!lineA.SequenceEqual(lineB)) break;
            prefix++;
            aStart = aNext;
            bStart = bNext;
        }

        // Gleiches Ende: rückwärts über die Reste (nie in den gleichen Anfang hinein); aEnd/bEnd = Beginn des Endes im Rest.
        var restA = a[aStart..];
        var restB = b[bStart..];
        int suffix = 0, aEnd = restA.Length, bEnd = restB.Length;
        int aLimit = LastLineEnd(restA), bLimit = LastLineEnd(restB);
        while (aLimit >= 0 && bLimit >= 0)
        {
            var aLineStart = PreviousLineStart(restA, aLimit);
            var bLineStart = PreviousLineStart(restB, bLimit);
            if (!WithoutCr(restA[aLineStart..aLimit]).SequenceEqual(WithoutCr(restB[bLineStart..bLimit]))) break;
            suffix++;
            aEnd = aLineStart;
            bEnd = bLineStart;
            aLimit = aLineStart == 0 ? -1 : aLineStart - 1;
            bLimit = bLineStart == 0 ? -1 : bLineStart - 1;
        }
        return (prefix, aStart, bStart, suffix, aEnd, bEnd);
    }

    /// <summary>Diff einer neuen Datei (Write): jede Zeile als „+“; Zeilen wie bei <see cref="FromStrings"/>.</summary>
    public static IReadOnlyList<DiffLine> FromContent(string content)
    {
        var total = (long)CountLines(content);
        var take = Shown(total);
        var shown = new List<DiffLine>(take + 1);
        AppendLines(shown, take, "+", content);
        AddHint(shown, total);
        return shown;
    }

    /// <summary>Zahl der Zeilen eines Textes nach der Regel von <see cref="FromStrings"/>: je „\n“ eine, dazu eine
    /// letzte ohne abschließenden Umbruch; ein leerer Text hat keine. Zählt nur, zerlegt nichts.</summary>
    internal static int CountLines(ReadOnlySpan<char> text) =>
        text.IsEmpty ? 0 : text.Count('\n') + (text[^1] == '\n' ? 0 : 1);

    /// <summary>Höchstens <see cref="MaxLines"/> Einträge, jeder Text höchstens <see cref="MaxLineChars"/> Zeichen –
    /// für eine fertige Folge; dieselbe Ausgabe wie die übrigen Wege.</summary>
    internal static IReadOnlyList<DiffLine> Limit(IEnumerable<DiffLine> source)
    {
        var shown = new List<DiffLine>();
        var hidden = 0L;
        foreach (var line in source)
        {
            if (hidden == 0 && shown.Count < MaxLines)
            {
                shown.Add(ClipText(line));
                continue;
            }
            if (hidden == 0)
            {
                // Erster Eintrag über der Grenze: der letzte gezeigte macht dem Hinweis Platz.
                shown.RemoveAt(shown.Count - 1);
                hidden = 1;
            }
            hidden++;
        }
        if (hidden > 0) shown.Add(Hint(hidden));
        return shown;
    }

    private static IEnumerable<DiffLine> PatchLines(IReadOnlyList<PatchHunk> hunks)
    {
        foreach (var h in hunks)
        {
            yield return new DiffLine("@", $"@@ -{h.OldStart},{h.OldLines} +{h.NewStart},{h.NewLines} @@");
            foreach (var raw in h.Lines)
            {
                var line = raw.EndsWith('\r') ? raw[..^1] : raw;
                if (line.Length > 0 && (line[0] is '+' or '-')) yield return new DiffLine(line[0] == '+' ? "+" : "-", line[1..]);
                else if (line.Length > 0 && line[0] == ' ') yield return new DiffLine(" ", line[1..]);
                else yield return new DiffLine(" ", line);
            }
        }
    }

    /// <summary>Gezeigte Einträge vor dem Hinweis: alle bis <see cref="MaxLines"/>, darüber <c>MaxLines - 1</c>.</summary>
    private static int Shown(long total) => total > MaxLines ? MaxLines - 1 : (int)total;

    private static void AddHint(List<DiffLine> shown, long total)
    {
        if (total > MaxLines) shown.Add(Hint(total - shown.Count));
    }

    private static DiffLine Hint(long hidden) => new("@", FileTexts.Current.MoreLines(hidden));

    /// <summary>Hängt die Zeilen von <paramref name="text"/> mit <paramref name="op"/> an, bis die Liste
    /// <paramref name="take"/> Einträge hat; baut nur diese.</summary>
    private static void AppendLines(List<DiffLine> list, int take, string op, ReadOnlySpan<char> text)
    {
        var start = 0;
        while (start < text.Length && list.Count < take)
        {
            start = NextLine(text, start, out var line);
            list.Add(new DiffLine(op, ClipText(line)));
        }
    }

    /// <summary>Zeile ab <paramref name="start"/> (ohne „\n“ und ohne „\r“ davor); liefert den Beginn der nächsten
    /// Zeile (hinter dem „\n“) bzw. das Textende.</summary>
    private static int NextLine(ReadOnlySpan<char> text, int start, out ReadOnlySpan<char> line)
    {
        var nl = text[start..].IndexOf('\n');
        var end = nl < 0 ? text.Length : start + nl;
        line = WithoutCr(text[start..end]);
        return nl < 0 ? text.Length : end + 1;
    }

    /// <summary>Ende (exklusiv, ohne „\n“) der letzten Zeile; −1 bei leerem Text (keine Zeile).</summary>
    private static int LastLineEnd(ReadOnlySpan<char> text) =>
        text.IsEmpty ? -1 : text[^1] == '\n' ? text.Length - 1 : text.Length;

    /// <summary>Beginn der Zeile, die bei <paramref name="end"/> (exklusiv) endet.</summary>
    private static int PreviousLineStart(ReadOnlySpan<char> text, int end) => text[..end].LastIndexOf('\n') + 1;

    private static ReadOnlySpan<char> WithoutCr(ReadOnlySpan<char> line) =>
        line.Length > 0 && line[^1] == '\r' ? line[..^1] : line;

    /// <summary>Text höchstens <see cref="MaxLineChars"/> Zeichen + „…“, nie mitten in einem Ersatzpaar; kopiert nur
    /// den gezeigten Teil.</summary>
    private static string ClipText(ReadOnlySpan<char> text)
    {
        if (text.Length <= MaxLineChars) return text.ToString();
        var cut = char.IsHighSurrogate(text[MaxLineChars - 1]) ? MaxLineChars - 1 : MaxLineChars;
        return string.Concat(text[..cut], "…");
    }

    private static DiffLine ClipText(DiffLine line) =>
        line.Text.Length <= MaxLineChars ? line : line with { Text = ClipText(line.Text.AsSpan()) };
}
