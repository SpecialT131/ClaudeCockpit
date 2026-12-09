// TextUtil.cs – kleine Text-Helfer (Kürzen, Leerraum glätten, erste Zeile, eine Zeile ohne Steuerzeichen)
// Stand: 2026-12-06
using System.Text;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Text;

public static partial class TextUtil
{
    /// <summary>Fasst Leerraum zu einem Leerzeichen zusammen und schneidet Ränder ab.</summary>
    public static string Flatten(string? s) =>
        string.IsNullOrEmpty(s) ? string.Empty : Whitespace().Replace(s, " ").Trim();

    /// <summary>Eine Zeile aus fremdem Text: Steuerzeichen (C0, DEL, C1) außer Leerraum fallen weg, Leerraum wird zu
    /// einem Leerzeichen geglättet, dann auf <paramref name="max"/> Zeichen mit „…“ gekürzt (<see cref="Clip"/>);
    /// <see cref="int.MaxValue"/> glättet nur. null oder leer → leere Zeichenkette.</summary>
    public static string CleanLine(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (char.IsControl(c) && !char.IsWhiteSpace(c)) continue;
            sb.Append(c);
        }
        return max == int.MaxValue ? Flatten(sb.ToString()) : Clip(sb.ToString(), max);
    }

    /// <summary>Hinweis am Ende eines gekürzten mehrzeiligen Textes (Ergebnisse, Ausgaben, Werkzeugdetails).</summary>
    public static string CutMarker => FileTexts.Current.CutMarker;

    /// <summary>Kürzt auf <paramref name="max"/> Zeichen (inkl. „…“), nach dem Glätten; schneidet kein Ersatzpaar durch
    /// (dann ein Zeichen weniger).</summary>
    public static string Clip(string? s, int max)
    {
        var flat = Flatten(s);
        if (max < 2) return string.Empty;
        return flat.Length > max ? flat[..CutIndex(flat, max - 1)] + "…" : flat;
    }

    /// <summary>Kürzt mehrzeiligen Text ohne Glätten auf <paramref name="max"/> Zeichen und hängt einen Hinweis an
    /// (die Länge des Hinweises kommt dazu); schneidet kein Ersatzpaar durch (dann ein Zeichen weniger).</summary>
    public static string Truncate(string? s, int max, string? marker = null)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        return s.Length > max ? s[..CutIndex(s, max)] + (marker ?? CutMarker) : s;
    }

    /// <summary>Wie <see cref="Truncate"/>, aber die Gesamtlänge mit dem Hinweis überschreitet <paramref name="total"/>
    /// nie: Ein Text bis <paramref name="total"/> Zeichen bleibt unverändert.</summary>
    public static string TruncateWithin(string? s, int total, string? marker = null)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= total) return s ?? string.Empty;
        marker ??= CutMarker;
        return s[..CutIndex(s, Math.Max(0, total - marker.Length))] + marker;
    }

    /// <summary>Schnittstelle bei höchstens <paramref name="max"/> Zeichen, nie zwischen den Hälften eines Ersatzpaars.</summary>
    private static int CutIndex(string s, int max)
    {
        var cut = Math.Min(max, s.Length);
        return cut > 0 && char.IsHighSurrogate(s[cut - 1]) ? cut - 1 : cut;
    }

    /// <summary>Erste nicht leere Zeile.</summary>
    public static string FirstLine(string? s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        foreach (var line in s.Split('\n'))
        {
            var t = line.Trim();
            if (t.Length > 0) return t;
        }
        return string.Empty;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
