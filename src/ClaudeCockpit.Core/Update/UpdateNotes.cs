// UpdateNotes.cs – Die Zeilen „SHA-256 …“ und „Signatur …“ in den Release-Notizen und ein Auszug für die Anzeige
// Zweck: FindLines sucht für einen Dateinamen genau eine SHA-Zeile („SHA-256 ‹Datei›: ‹64 Hex›“) und genau eine
//        Signaturzeile („Signatur ‹Datei›: ‹16 Hex klein› ‹Base64›“); der Dateiname wird ordinal verglichen. Zeilen
//        werden an „\n“ getrennt, ein „\r“ sowie Leerzeichen und Tabs am Ende entfallen (Notizen aus dem Webeditor von
//        GitHub). Excerpt gibt den ersten Absatz als eine Zeile zurück (ohne diese beiden Zeilenarten, gleich für welchen
//        Dateinamen; Steuerzeichen und Tabs werden zu Leerzeichen; höchstens 400 Zeichen, nie mitten in einem Surrogatpaar);
//        Markdown wird nicht ausgewertet. FindLines und Excerpt werfen nie (Zeitüberschreitung des Regex: null bzw. "").
//        Rein: kein Netz, keine Datei, keine Uhr.
// Stand: 2026-12-15
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Update;

public sealed record UpdateNotesLines(string Sha256Hex, string KeyId, string SignatureBase64);

public static partial class UpdateNotes
{
    public const int ExcerptMaxLength = 400;

    [GeneratedRegex(@"^SHA-256 (\S+): ([0-9A-Fa-f]{64})$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ShaLine();

    [GeneratedRegex(@"^Signatur (\S+): ([0-9a-f]{16}) ([A-Za-z0-9+/]+={0,2})$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SignatureLine();

    /// <summary>Die Zeilen für <paramref name="fileName"/>; null, wenn eine Art fehlt oder doppelt vorkommt.</summary>
    public static UpdateNotesLines? FindLines(string? body, string fileName)
    {
        try { return FindLinesCore(body, fileName); }
        catch (RegexMatchTimeoutException) { return null; }
    }

    private static UpdateNotesLines? FindLinesCore(string? body, string fileName)
    {
        if (string.IsNullOrEmpty(body)) return null;
        string? hex = null, keyId = null, signature = null;
        int shaCount = 0, sigCount = 0;
        foreach (var line in Lines(body))
        {
            var sha = ShaLine().Match(line);
            if (sha.Success)
            {
                if (string.Equals(sha.Groups[1].Value, fileName, StringComparison.Ordinal))
                {
                    shaCount++;
                    hex = sha.Groups[2].Value;
                }
                continue;
            }
            var sig = SignatureLine().Match(line);
            if (sig.Success && string.Equals(sig.Groups[1].Value, fileName, StringComparison.Ordinal))
            {
                sigCount++;
                keyId = sig.Groups[2].Value;
                signature = sig.Groups[3].Value;
            }
        }
        if (shaCount != 1 || sigCount != 1) return null;
        return new UpdateNotesLines(hex!, keyId!, signature!);
    }

    /// <summary>Erster Absatz als eine Zeile für die Anzeige; leer, wenn es keinen gibt.</summary>
    public static string Excerpt(string? body)
    {
        try { return ExcerptCore(body); }
        catch (RegexMatchTimeoutException) { return ""; }
    }

    private static string ExcerptCore(string? body)
    {
        if (string.IsNullOrEmpty(body)) return "";
        var paragraph = new List<string>();
        foreach (var line in Lines(body))
        {
            if (ShaLine().IsMatch(line) || SignatureLine().IsMatch(line)) continue;
            if (line.Length == 0)
            {
                if (paragraph.Count == 0) continue;
                break;
            }
            paragraph.Add(line);
        }
        var sb = new StringBuilder();
        var pendingSpace = false;
        foreach (var ch in string.Join(' ', paragraph))
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch)) { pendingSpace = sb.Length > 0; continue; }
            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(ch);
        }
        var text = sb.ToString();
        if (text.Length <= ExcerptMaxLength) return text;
        var cut = ExcerptMaxLength - 1;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;   // kein Surrogatpaar zerschneiden
        return text[..cut] + "…";
    }

    private static IEnumerable<string> Lines(string body)
    {
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.EndsWith('\r') ? raw[..^1] : raw;
            yield return line.TrimEnd(' ', '\t');
        }
    }
}
