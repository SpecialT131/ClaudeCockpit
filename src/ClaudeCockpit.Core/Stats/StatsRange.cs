// StatsRange.cs – Zeiträume der Statistik für Claude (MCP)
// Stand: 2026-12-02
using System.Globalization;

namespace ClaudeCockpit.Core.Stats;

public sealed record StatsRange(DateOnly From, DateOnly To, string Label, bool All, bool OpenEnd = false)
{
    /// <summary>Frühester Tag; davor lehnt Parse ab, damit Verschiebungen nie unter DateOnly.MinValue fallen.</summary>
    public static readonly DateOnly Earliest = new(2000, 1, 1);

    /// <summary>Anzahl der Tage, beide Enden eingeschlossen.</summary>
    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>Der Tag von <paramref name="utcNow"/> in der Zeitzone <paramref name="tz"/> (Mitternacht Ortszeit).</summary>
    public static DateOnly Today(DateTimeOffset utcNow, TimeZoneInfo tz) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);

    /// <summary>Liest die Eingaben; bei Fehler <c>null</c> und die Meldung in <paramref name="error"/>.</summary>
    public static StatsRange? Parse(string? period, string? month, string? from, string? to, DateOnly today, DateOnly? firstDay, out string? error)
    {
        error = null;
        var p = Norm(period);
        var m = Norm(month);
        var f = Norm(from);
        var t = Norm(to);

        if (f is not null || t is not null)
        {
            if (p is not null) { error = StatsTexts.PeriodAndFromTo; return null; }
            if (f is null) { error = StatsTexts.ToWithoutFrom; return null; }
            if (!TryDate(f, out var fromDay)) { error = StatsTexts.BadDate("from", f); return null; }
            var toDay = today;
            if (t is not null)
            {
                if (!TryDate(t, out toDay)) { error = StatsTexts.BadDate("to", t); return null; }
                if (toDay > today) toDay = today;
            }
            if (fromDay < Earliest) { error = StatsTexts.TooEarly(fromDay); return null; }
            if (fromDay > today) { error = StatsTexts.FromAfterToday(fromDay, today); return null; }
            if (fromDay > toDay) { error = StatsTexts.FromAfterTo(fromDay, toDay); return null; }
            return Dated(fromDay, toDay);
        }

        if (m is not null && p is not null && !p.Equals("month", StringComparison.OrdinalIgnoreCase)) { error = StatsTexts.MonthNeedsPeriodMonth; return null; }
        p ??= m is not null ? "month" : "7d";
        switch (p.ToLowerInvariant())
        {
            case "today": return new StatsRange(today, today, "heute", false, true);
            case "yesterday":
                var y = today.AddDays(-1);
                return new StatsRange(y, y, "gestern", false);
            case "7d": return new StatsRange(today.AddDays(-6), today, "letzte 7 Tage", false, true);
            case "30d": return new StatsRange(today.AddDays(-29), today, "letzte 30 Tage", false, true);
            case "all":
                var first = firstDay ?? today;
                if (first > today) first = today;
                if (first < Earliest) first = Earliest;
                return new StatsRange(first, today, "alle Daten", true);
            case "month":
                var key = m ?? today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                if (!TryMonth(key, out var start)) { error = StatsTexts.BadMonth(key); return null; }
                if (start < Earliest) { error = StatsTexts.TooEarly(start); return null; }
                if (start > new DateOnly(today.Year, today.Month, 1)) { error = StatsTexts.FutureMonth(key); return null; }
                return new StatsRange(start, start.AddMonths(1).AddDays(-1), start.ToString("yyyy-MM", CultureInfo.InvariantCulture), false);
            default:
                error = StatsTexts.UnknownPeriod(p);
                return null;
        }
    }

    /// <summary>Gleich lang, direkt davor.</summary>
    public StatsRange Previous() => ShiftDays(-Days);

    /// <summary>Um <paramref name="days"/> Tage verschoben (negativ = früher).</summary>
    public StatsRange ShiftDays(int days) => Dated(From.AddDays(days), To.AddDays(days));

    /// <summary>Um Kalendermonate verschoben; Tage werden auf das Monatsende begrenzt.</summary>
    public StatsRange ShiftMonths(int months) => Dated(From.AddMonths(months), To.AddMonths(months));

    private static StatsRange Dated(DateOnly from, DateOnly to) =>
        new(from, to, from == to ? Fmt(from) : $"{Fmt(from)} bis {Fmt(to)}", false);

    private static string Fmt(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? Norm(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool TryDate(string s, out DateOnly d) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    private static bool TryMonth(string s, out DateOnly first)
    {
        first = default;
        if (s.Length != 7 || s[4] != '-') return false;
        return DateOnly.TryParseExact(s + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out first);
    }
}
