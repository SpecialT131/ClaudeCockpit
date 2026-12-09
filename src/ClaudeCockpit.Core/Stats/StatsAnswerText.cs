// StatsAnswerText.cs – Antwortform des Statistik-Servers: Text mit Tabulatoren
// Zweck: Kopfzeilen (Zeitraum, Filter, Stand), Datenhinweis, Spaltenzeile, Zeilen; höchstens 16 000 Zeichen (darüber werden
//        Zeilen von hinten durch eine Restzeile ersetzt), Zellen höchstens 200 Zeichen, Fehler höchstens 500. Fremder Text
//        (Namen, Pfade) wird entschärft: Steuerzeichen und Zeilentrenner werden Leerzeichen, so bleibt jeder Eintrag eine Zeile.
//        Zahlen roh, Prozent mit einer Nachkommastelle und Punkt, Tag als JJJJ-MM-TT.
// Stand: 2026-12-02
using System.Globalization;
using System.Text;
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Die drei Kopfzeilen jeder Antwort: Zeitraum, Filter, Stand.</summary>
public sealed record StatsHeader(string Range, string Filter, string Stand);

public static class StatsAnswerText
{
    public const int MaxChars = 16_000;
    public const int MaxCell = 200;
    /// <summary>Die Filterzeile im Kopf: jeder Wert einzeln auf <see cref="MaxFilterValue"/> gekürzt (<see cref="FilterValue"/>), die Zeile selbst höchstens so lang.</summary>
    public const int MaxFilterLine = 600;
    public const int MaxFilterValue = 60;
    public const int MaxError = 500;

    /// <summary>Baut die Antwort. Ist die Tabelle zu lang, werden Zeilen von hinten durch die Restzeile ersetzt:
    /// <paramref name="restLine"/> bekommt die Zahl der weggelassenen Datenzeilen und, wenn <paramref name="lastRowIsRest"/> gilt,
    /// die vorhandene Restzeile der Abfrage (<see cref="StatsQuery"/>, letzte Zeile von <paramref name="rows"/>; sie wird dann
    /// durch die neue ersetzt, es gibt nie zwei „weitere“-Zeilen) und liefert die Zellen der Restzeile (Summen je Spalte).
    /// Ohne <paramref name="restLine"/> (null) lautet sie „weitere ‹n›“ mit n einschließlich der Zahl der vorhandenen Restzeile.
    /// Ohne Kürzung bleibt eine vorhandene Restzeile eine normale Datenzeile.</summary>
    public static string Table(StatsHeader header, IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyList<string> notes, Func<int, IReadOnlyList<string>?, IReadOnlyList<string>>? restLine, bool lastRowIsRest = false)
    {
        var head = new StringBuilder();
        head.Append("Zeitraum: ").Append(Cell(header.Range)).Append('\n');
        head.Append("Filter: ").Append(Clip(Flatten(header.Filter), MaxFilterLine)).Append('\n');
        head.Append("Stand: ").Append(Cell(header.Stand)).Append('\n');
        head.Append(StatsMcpTexts.DataNote).Append('\n');
        foreach (var note in notes) head.Append(Flatten(note)).Append('\n');
        head.Append(string.Join('\t', columns.Select(Cell)));

        var lines = new List<string>(rows.Count);
        foreach (var row in rows) lines.Add(string.Join('\t', row.Select(Cell)));

        var full = Join(head.ToString(), lines, lines.Count, null);
        if (full.Length <= MaxChars) return full;

        var data = lastRowIsRest && rows.Count > 0 ? rows.Count - 1 : rows.Count;
        var queryRest = data < rows.Count ? rows[^1] : null;
        string RestText(int dropped) => string.Join('\t', (restLine ?? DefaultRest)(dropped, queryRest).Select(Cell));

        // Größtes k, für das Kopf + k Zeilen + Restzeile noch passt.
        var used = head.Length;
        var best = 0;
        for (var k = 0; k < data; k++)
        {
            if (used + RestText(data - k).Length + 1 <= MaxChars) best = k;
            used += 1 + lines[k].Length;
            if (used > MaxChars) break;
        }
        var result = Join(head.ToString(), lines, best, RestText(data - best));
        return result.Length <= MaxChars ? result : CutSafe(result);
    }

    private static IReadOnlyList<string> DefaultRest(int dropped, IReadOnlyList<string>? queryRest)
    {
        var total = dropped;
        if (queryRest is { Count: > 0 } && queryRest[0].StartsWith("weitere ", StringComparison.Ordinal)
            && long.TryParse(queryRest[0]["weitere ".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var k))
            total = (int)Math.Min(int.MaxValue, dropped + k);
        return new[] { StatsTexts.Rest(total) };
    }

    /// <summary>Notanker: auf <see cref="MaxChars"/> kürzen, ohne ein Ersatzpaar zu zerschneiden.</summary>
    private static string CutSafe(string s)
    {
        var cut = MaxChars;
        if (char.IsHighSurrogate(s[cut - 1])) cut--;
        return s[..cut];
    }

    private static string Join(string head, List<string> lines, int count, string? rest)
    {
        var sb = new StringBuilder(head);
        for (var i = 0; i < count; i++) sb.Append('\n').Append(lines[i]);
        if (rest is not null) sb.Append('\n').Append(rest);
        return sb.ToString();
    }

    /// <summary>Eine Tabellenzelle: Steuerzeichen, Tabulator und Zeilentrenner werden Leerzeichen, höchstens <see cref="MaxCell"/> Zeichen.</summary>
    public static string Cell(string? text) => Clip(Flatten(text), MaxCell);

    /// <summary>Ein Filterwert (Name, Ordner, Kennung) für die Kopfzeile „Filter“: Zeilentrenner entschärft, höchstens <see cref="MaxFilterValue"/> Zeichen.</summary>
    public static string FilterValue(string? text) => Clip(Flatten(text), MaxFilterValue);

    public static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>Prozent mit einer Nachkommastelle und Punkt; unbekannt (null) = „–“.</summary>
    public static string Percent(decimal? p) =>
        p is { } v ? Math.Round(v, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture) : "–";

    public static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Fehlertext in einer Zeile, höchstens <see cref="MaxError"/> Zeichen.</summary>
    public static string Error(string text) => Clip(Flatten(text), MaxError);

    private static string Flatten(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (char.IsControl(chars[i]) || char.GetUnicodeCategory(chars[i]) == UnicodeCategory.Format || chars[i] is (char)0x2028 or (char)0x2029) chars[i] = ' ';
        return new string(chars);
    }

    private static string Clip(string s, int max)
    {
        if (s.Length <= max) return s;
        var cut = max - 1;
        if (char.IsHighSurrogate(s[cut - 1])) cut--;
        return s[..cut] + "…";
    }
}
