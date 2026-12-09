// TextSearch.cs – Inhaltssuche je Zeile mit Ausschnitt und Rang der Dateinamentreffer der Ordnersuche; Grenzen der Suche
// Stand: 2026-10-25
namespace ClaudeCockpit.Core.Files;

public static class TextSearch
{
    /// <summary>Höchste Länge eines Ausschnitts (UTF-16-Einheiten, einschließlich „…“).</summary>
    public const int MaxSnippetChars = 160;

    /// <summary>Höchstens so viele Trefferzeilen je Datei.</summary>
    public const int MaxHitsPerFile = 20;

    /// <summary>Zeichen Text vor dem Treffer, wenn eine lange Zeile gekürzt wird.</summary>
    private const int ContextBefore = 40;

    private const string Ellipsis = "…";

    /// <summary>
    /// Treffer je Zeile (Zeilen an <c>\n</c>, ein <c>\r</c> am Zeilenende gehört nicht dazu; Zeilen 1-basiert), je Zeile
    /// der erste (<c>IndexOf</c> mit OrdinalIgnoreCase), höchstens <paramref name="maxHits"/>. Leere Suche → leer.
    /// Ausschnitt: führender Leerraum fällt weg (nie mehr als bis zum Treffer); was dann höchstens
    /// <see cref="MaxSnippetChars"/> Zeichen hat, bleibt ganz, sonst ein Fenster ab <see cref="ContextBefore"/> Zeichen
    /// vor dem Treffer mit „…“ vorn bzw. hinten. <see cref="LineHit.MatchStart"/> zählt im Ausschnitt,
    /// <see cref="LineHit.MatchLength"/> endet spätestens am Ende des Ausschnittinhalts.
    /// </summary>
    public static IReadOnlyList<LineHit> FindInText(string text, string query, int maxHits)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrEmpty(query) || maxHits <= 0) return [];

        var hits = new List<LineHit>();
        var offset = 0;
        for (var lineNumber = 1; ; lineNumber++)
        {
            var newline = text.IndexOf('\n', offset);
            var end = newline < 0 ? text.Length : newline;
            if (end > offset && text[end - 1] == '\r') end--;

            var line = text.AsSpan(offset, end - offset);
            var index = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                // OrdinalIgnoreCase vergleicht Einheit für Einheit: Der Treffer ist so lang wie die Suche.
                hits.Add(Hit(lineNumber, line, index, query.Length));
                if (hits.Count >= maxHits) break;
            }

            if (newline < 0) break;
            offset = newline + 1;
        }
        return hits;
    }

    /// <summary>
    /// Rang eines Dateinamentreffers: 2 = Suche im Dateinamen, 1 = nur im Ordnerteil des relativen Pfads,
    /// 0 = kein Treffer oder leere Suche. OrdinalIgnoreCase; <c>/</c> gilt in Pfad und Suche als <c>\</c>.
    /// </summary>
    public static int NameMatchRank(string relPath, string query)
    {
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(relPath)) return 0;
        var path = relPath.Replace('/', '\\');
        var needle = query.Replace('/', '\\');

        // Dateiname = Teil nach dem letzten „\“ (wie Path.GetFileName für relative Pfade, aber ohne dessen
        // Sonderregel für Laufwerke, damit das Ergebnis nicht vom Betriebssystem abhängt).
        var name = path.AsSpan(path.LastIndexOf('\\') + 1);
        if (name.Contains(needle, StringComparison.OrdinalIgnoreCase)) return 2;
        return path.Contains(needle, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static LineHit Hit(int lineNumber, ReadOnlySpan<char> line, int index, int length)
    {
        var lead = 0;
        while (lead < index && char.IsWhiteSpace(line[lead])) lead++;
        var body = line[lead..];
        var match = index - lead;
        if (body.Length <= MaxSnippetChars) return new LineHit(lineNumber, body.ToString(), match, length);

        // Lange Zeile: Fenster ab ContextBefore Zeichen vor dem Treffer. Beginnt es auf der zweiten Hälfte eines
        // Ersatzpaars, rückt es eine Einheit nach rechts (start < match bleibt, weil start ≤ match − ContextBefore).
        var start = Math.Max(0, match - ContextBefore);
        if (start > 0 && char.IsLowSurrogate(body[start]) && char.IsHighSurrogate(body[start - 1])) start++;

        var head = start > 0;
        var end = start + MaxSnippetChars - (head ? 1 : 0);
        var tail = end < body.Length;
        if (tail)
        {
            end--;   // Platz für „…“
            if (char.IsHighSurrogate(body[end - 1]) && char.IsLowSurrogate(body[end])) end--;
        }
        else
        {
            end = body.Length;
        }

        var snippet = string.Concat(head ? Ellipsis : "", body[start..end], tail ? Ellipsis : "");
        return new LineHit(lineNumber, snippet, match - start + (head ? 1 : 0), Math.Min(length, end - match));
    }
}

/// <summary>Grenzen der Ordnersuche.</summary>
public static class SearchLimits
{
    /// <summary>Treffer gesamt (Namen + Inhaltszeilen), darüber „weitere …“.</summary>
    public const int MaxResults = 200;

    /// <summary>Im Inhalt gesucht wird nur in Dateien bis zu dieser Größe.</summary>
    public const int MaxContentFileBytes = 1024 * 1024;

    /// <summary>Tipp-Pause vor dem Start einer Suche; nur in der Seite.</summary>
    public const int TypingPauseMs = 250;

    /// <summary>Teilergebnisse höchstens alle 250 ms (≤ 4/s).</summary>
    public const int BatchIntervalMs = 250;
}
