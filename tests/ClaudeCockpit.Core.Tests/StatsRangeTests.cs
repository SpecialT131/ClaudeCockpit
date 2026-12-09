// StatsRangeTests.cs – Tests der Zeiträume der Statistik für Claude
// Zweck: jede Periode an einem festen „heute“ (Mittwoch 2026-10-21), Monat, from/to, Verschiebungen, Tagesgrenze in Ortszeit.
// Stand: 2026-12-02
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsRangeTests
{
    private static readonly DateOnly Today = new(2026, 10, 21);

    private static StatsRange Ok(string? period, string? month = null, string? from = null, string? to = null, DateOnly? first = null)
    {
        var r = StatsRange.Parse(period, month, from, to, Today, first, out var error);
        Assert.Null(error);
        Assert.NotNull(r);
        return r!;
    }

    private static string Fail(string? period, string? month = null, string? from = null, string? to = null)
    {
        var r = StatsRange.Parse(period, month, from, to, Today, null, out var error);
        Assert.Null(r);
        Assert.False(string.IsNullOrEmpty(error));
        return error!;
    }

    [Fact]
    public void Default_is_seven_days()
    {
        var r = Ok(null);
        Assert.Equal(new DateOnly(2026, 10, 15), r.From);
        Assert.Equal(Today, r.To);
        Assert.Equal(7, r.Days);
        Assert.False(r.All);
    }

    [Fact]
    public void Periods_have_the_expected_days()
    {
        var t = Ok("today");
        Assert.Equal((Today, Today), (t.From, t.To));
        var y = Ok("yesterday");
        Assert.Equal((new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 20)), (y.From, y.To));
        var d7 = Ok("7d");
        Assert.Equal((new DateOnly(2026, 10, 15), Today), (d7.From, d7.To));
        var d30 = Ok("30d");
        Assert.Equal((new DateOnly(2026, 9, 22), Today), (d30.From, d30.To));
        Assert.Equal(30, d30.Days);
    }

    [Fact]
    public void Period_is_case_and_space_tolerant_and_unknown_is_an_error()
    {
        Assert.Equal(new DateOnly(2026, 10, 15), Ok(" 7D ").From);
        var e = Fail("14d");
        Assert.Contains("today", e);
        Assert.Contains("30d", e);
    }

    [Fact]
    public void All_uses_first_day_or_today()
    {
        var r = Ok("all", first: new DateOnly(2026, 3, 2));
        Assert.True(r.All);
        Assert.Equal((new DateOnly(2026, 3, 2), Today), (r.From, r.To));
        var none = Ok("all", first: null);
        Assert.True(none.All);
        Assert.Equal((Today, Today), (none.From, none.To));
        var future = Ok("all", first: new DateOnly(2027, 1, 1));
        Assert.Equal(Today, future.From);
    }

    [Fact]
    public void Month_is_the_whole_calendar_month()
    {
        var r = Ok("month", "2026-10");
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)), (r.From, r.To));
        var feb = Ok("month", "2024-02");
        Assert.Equal(new DateOnly(2024, 2, 29), feb.To);
        var feb25 = Ok("month", "2025-02");
        Assert.Equal(new DateOnly(2025, 2, 28), feb25.To);
        var cur = Ok("month");
        Assert.Equal(new DateOnly(2026, 10, 1), cur.From);
        Assert.Equal("2026-10", cur.Label);
        Assert.Equal(new DateOnly(2026, 9, 1), Ok(null, "2026-09").From);
    }

    [Theory]
    [InlineData("2026-11")]
    [InlineData("2027-01")]
    public void Future_month_is_an_error(string month) => Assert.Contains(month, Fail("month", month));

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-1")]
    [InlineData("Oktober")]
    [InlineData("2026-10-01")]
    public void Malformed_month_is_an_error(string month) => Assert.Contains("JJJJ-MM", Fail("month", month));

    [Fact]
    public void From_to_is_inclusive_and_clamped_to_today()
    {
        var r = Ok(null, from: "2026-10-01", to: "2026-10-05");
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 5)), (r.From, r.To));
        Assert.Equal(5, r.Days);
        var open = Ok(null, from: "2026-10-18");
        Assert.Equal(Today, open.To);
        var beyond = Ok(null, from: "2026-10-18", to: "2026-12-31");
        Assert.Equal(Today, beyond.To);
    }

    [Fact]
    public void From_to_errors()
    {
        Assert.Contains("JJJJ-MM-TT", Fail(null, from: "21.10.2026"));
        Assert.Contains("JJJJ-MM-TT", Fail(null, from: "2026-10-01", to: "morgen"));
        Assert.Contains("2026-10-05", Fail(null, from: "2026-10-05", to: "2026-10-01"));
        Assert.Contains("from", Fail(null, to: "2026-10-01"));
        Assert.Contains("2026-11-01", Fail(null, from: "2026-11-01"));
        Assert.Contains("period", Fail("7d", from: "2026-10-01"));
    }

    [Fact]
    public void Previous_is_the_same_length_directly_before()
    {
        var p = Ok("7d").Previous();
        Assert.Equal((new DateOnly(2026, 10, 8), new DateOnly(2026, 10, 14)), (p.From, p.To));
        Assert.Equal(7, p.Days);
        Assert.False(Ok("all", first: new DateOnly(2026, 10, 1)).Previous().All);
    }

    [Fact]
    public void Month_with_another_period_is_an_error()
    {
        Assert.Contains("month", Fail("7d", "2026-09"));
        Assert.Contains("month", Fail("all", "2026-09"));
        Assert.Equal(new DateOnly(2026, 9, 1), Ok("month", "2026-09").From);
        Assert.Equal(new DateOnly(2026, 9, 1), Ok(null, "2026-09").From);
    }

    [Fact]
    public void Days_before_2000_are_an_error_and_shifts_do_not_throw_at_the_limit()
    {
        Assert.Contains("2000-01-01", Fail(null, from: "1999-12-31"));
        Assert.Contains("2000-01-01", Fail(null, from: "0001-01-01"));
        Assert.Contains("2000-01-01", Fail("month", "1999-12"));
        var r = Ok(null, from: "2000-01-01", to: "2000-01-03");
        Assert.Equal(new DateOnly(1999, 12, 29), r.Previous().From);
        Assert.Equal(new DateOnly(1999, 12, 1), r.ShiftMonths(-1).From);
        Assert.Equal(new DateOnly(1999, 12, 25), r.ShiftDays(-7).From);
        Assert.Equal(new DateOnly(2000, 1, 1), Ok("all", first: new DateOnly(1, 1, 1)).From);
    }

    [Fact]
    public void Shifts()
    {
        var w = Ok("7d").ShiftDays(-7);
        Assert.Equal((new DateOnly(2026, 10, 8), new DateOnly(2026, 10, 14)), (w.From, w.To));
        var m = Ok(null, from: "2026-03-29", to: "2026-03-31").ShiftMonths(-1);
        Assert.Equal((new DateOnly(2026, 2, 28), new DateOnly(2026, 2, 28)), (m.From, m.To));
        var m2 = Ok("month", "2026-10").ShiftMonths(-1);
        Assert.Equal((new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30)), (m2.From, m2.To));
    }

    [Fact]
    public void Day_boundary_follows_local_time()
    {
        var tz = FindBerlin();
        // 2026-10-20 22:30 UTC ist in Berlin (MESZ, +2) schon der 21.10., 00:30.
        Assert.Equal(new DateOnly(2026, 10, 21), StatsRange.Today(new DateTimeOffset(2026, 10, 20, 22, 30, 0, TimeSpan.Zero), tz));
        Assert.Equal(new DateOnly(2026, 10, 20), StatsRange.Today(new DateTimeOffset(2026, 10, 20, 21, 59, 0, TimeSpan.Zero), tz));
        // Winterzeit (MEZ, +1): 23:00 UTC ist schon der nächste Tag.
        Assert.Equal(new DateOnly(2026, 12, 3), StatsRange.Today(new DateTimeOffset(2026, 12, 2, 23, 0, 0, TimeSpan.Zero), tz));
    }

    private static TimeZoneInfo FindBerlin()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"); }
    }
}
