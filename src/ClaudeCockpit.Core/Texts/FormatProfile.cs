// FormatProfile.cs – Formatprofil der Region für die Seiten (Zahlen, Datum, Uhrzeit)
// Stand: 2026-12-05
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

/// <summary>Reihenfolge von Tag, Monat und Jahr im kurzen Datum.</summary>
public enum DateOrder
{
    DayMonthYear,
    MonthDayYear,
    YearMonthDay,
}

/// <summary>Eigenschaften der Region für die Formate der Seiten (Kopf der Datei).</summary>
public sealed record FormatProfile(
    string Decimal,
    string Group,
    DateOrder Order,
    string DateSeparator,
    bool DayPadded,
    bool MonthPadded,
    bool FourDigitYear,
    bool Clock12,
    bool HourPadded,
    string Am,
    string Pm)
{
    private const int MaxText = 8;

    // Rückfall, falls de-DE auf dem Rechner fehlt (dann wäre auch From(de-DE) ungültig).
    private static readonly FormatProfile Fallback =
        new(",", ".", DateOrder.DayMonthYear, ".", true, true, true, false, true, "", "");

    /// <summary>Das Profil von de-DE: Dezimalkomma, Punkt als Gruppenzeichen, TT.MM.JJJJ, 24 h.</summary>
    public static FormatProfile German { get; } = Compute(CultureInfo.GetCultureInfo("de-DE")) ?? Fallback;

    /// <summary>Das Profil der Kultur; bei etwas Ungültigem <see cref="German"/>; wirft nie.</summary>
    public static FormatProfile From(CultureInfo culture)
    {
        try
        {
            return culture is null ? German : Compute(culture) ?? German;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or CultureNotFoundException)
        {
            return German;
        }
    }

    private static FormatProfile? Compute(CultureInfo culture)
    {
        var nf = culture.NumberFormat;
        var dtf = culture.DateTimeFormat;
        var date = dtf.ShortDatePattern ?? "";
        var time = dtf.ShortTimePattern ?? "";

        int d = FirstOutsideQuotes(date, 'd'), m = FirstOutsideQuotes(date, 'M'), y = FirstOutsideQuotes(date, 'y');
        if (d < 0 || m < 0 || y < 0) return null;
        DateOrder order;
        if (d < m && m < y) order = DateOrder.DayMonthYear;
        else if (m < d && d < y) order = DateOrder.MonthDayYear;
        else if (y < m && m < d) order = DateOrder.YearMonthDay;
        else return null;

        var clock12 = FirstOutsideQuotes(time, 'h') >= 0;
        var profile = new FormatProfile(
            nf.NumberDecimalSeparator,
            nf.NumberGroupSeparator,
            order,
            dtf.DateSeparator,
            RunLength(date, 'd') >= 2,
            RunLength(date, 'M') >= 2,
            RunLength(date, 'y') >= 3,
            clock12,
            RunLength(time, clock12 ? 'h' : 'H') >= 2,
            clock12 ? dtf.AMDesignator : "",
            clock12 ? dtf.PMDesignator : "");

        if (!Valid(profile.Decimal) || !Valid(profile.Group) || !Valid(profile.DateSeparator)) return null;
        if (string.Equals(profile.Decimal, profile.Group, StringComparison.Ordinal)) return null;
        if (clock12 && (!Valid(profile.Am) || !Valid(profile.Pm))) return null;
        return profile;
    }

    private static bool Valid(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxText) return false;
        foreach (var c in text)
            if (char.IsControl(c)) return false;
        return true;
    }

    /// <summary>Erste Stelle von <paramref name="c"/> außerhalb von Anführungszeichen und Rückstrichen, sonst -1.</summary>
    private static int FirstOutsideQuotes(string pattern, char c)
    {
        char? quote = null;
        for (var i = 0; i < pattern.Length; i++)
        {
            var p = pattern[i];
            if (quote is { } q) { if (p == q) quote = null; continue; }
            if (p is '\'' or '"') { quote = p; continue; }
            if (p == '\\') { i++; continue; }
            if (p == c) return i;
        }
        return -1;
    }

    /// <summary>Länge des ersten Laufs gleicher Zeichen <paramref name="c"/> außerhalb von Anführungszeichen.</summary>
    private static int RunLength(string pattern, char c)
    {
        var start = FirstOutsideQuotes(pattern, c);
        if (start < 0) return 0;
        var n = 0;
        while (start + n < pattern.Length && pattern[start + n] == c) n++;
        return n;
    }
}
