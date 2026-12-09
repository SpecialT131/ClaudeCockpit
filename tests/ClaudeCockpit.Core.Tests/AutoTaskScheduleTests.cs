// AutoTaskScheduleTests.cs – Takt einer automatischen Aufgabe: nächste und letzte Termine, Prüfung, Beschreibung, Cron
// Stand: 2026-11-17
using ClaudeCockpit.Core.AutoTasks;
using Xunit;
using static System.DayOfWeek;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskScheduleTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static DateTimeOffset At(int year, int month, int day, int hour, int minute, int offsetHours) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(offsetHours));

    private static TimeOnly T(int hour, int minute = 0) => new(hour, minute);

    private static readonly DayOfWeek[] MoFr = [Monday, Tuesday, Wednesday, Thursday, Friday];

    [Fact]
    public void Alle_vier_Stunden_ab_acht_fortlaufend()
    {
        var s = new AutoTaskSchedule(ScheduleKind.EveryHours, 4, StartDate: new DateOnly(2026, 11, 17), StartTime: T(8));
        Assert.Null(s.Validate());
        Assert.Equal(
            [At(2026, 11, 17, 8, 0, 1), At(2026, 11, 17, 12, 0, 1), At(2026, 11, 17, 16, 0, 1), At(2026, 11, 17, 20, 0, 1),
             At(2026, 11, 18, 0, 0, 1), At(2026, 11, 18, 4, 0, 1), At(2026, 11, 18, 8, 0, 1)],
            s.NextN(At(2026, 11, 17, 7, 0, 1), Berlin, 7));
        // Vor dem Startdatum gibt es keinen Termin; mitten im Takt geht es beim nächsten weiter.
        Assert.Equal(At(2026, 11, 17, 8, 0, 1), s.Next(At(2026, 11, 10, 22, 0, 1), Berlin));
        Assert.Equal(At(2026, 11, 19, 0, 0, 1), s.Next(At(2026, 11, 18, 21, 0, 1), Berlin));
        Assert.Equal(At(2026, 11, 17, 12, 0, 1), s.Next(At(2026, 11, 17, 8, 0, 1), Berlin));   // echt danach
    }

    [Fact]
    public void Taeglich_zwei_Uhrzeiten()
    {
        var s = new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(15), T(9)]);
        Assert.Null(s.Validate());
        Assert.Equal(
            [At(2026, 11, 17, 15, 0, 1), At(2026, 11, 18, 9, 0, 1), At(2026, 11, 18, 15, 0, 1)],
            s.NextN(At(2026, 11, 17, 10, 0, 1), Berlin, 3));
    }

    [Fact]
    public void Alle_zwei_Tage_ueber_den_Monatswechsel()
    {
        var s = new AutoTaskSchedule(ScheduleKind.EveryDays, 2, [T(15)], StartDate: new DateOnly(2026, 11, 30));
        Assert.Null(s.Validate());
        Assert.Equal(
            [At(2026, 11, 30, 15, 0, 1), At(2026, 12, 2, 15, 0, 1), At(2026, 12, 4, 15, 0, 1)],
            s.NextN(At(2026, 11, 30, 0, 0, 1), Berlin, 3));

        // Auch über den Jahreswechsel fest ab dem Startdatum gezählt.
        var y = s with { StartDate = new DateOnly(2026, 12, 30) };
        Assert.Equal(
            [At(2026, 12, 30, 15, 0, 1), At(2027, 1, 1, 15, 0, 1), At(2027, 1, 3, 15, 0, 1)],
            y.NextN(At(2026, 12, 1, 0, 0, 1), Berlin, 3));

        // Ein Startdatum weit voraus (mehr als 400 Tage) findet sich trotzdem.
        Assert.Equal(At(2028, 6, 1, 15, 0, 2), (s with { StartDate = new DateOnly(2028, 6, 1) }).Next(At(2026, 11, 17, 0, 0, 1), Berlin));
    }

    [Fact]
    public void Alle_zwei_Wochen_montags()
    {
        // 17.11.2026 ist ein Dienstag: erster Lauf am nächsten Montag, dann alle zwei Wochen.
        var s = new AutoTaskSchedule(ScheduleKind.EveryWeeks, 2, [T(9)], StartDate: new DateOnly(2026, 11, 17), Days: [Monday]);
        Assert.Null(s.Validate());
        Assert.Equal(
            [At(2026, 11, 23, 9, 0, 1), At(2026, 12, 7, 9, 0, 1), At(2026, 12, 21, 9, 0, 1)],
            s.NextN(At(2026, 11, 1, 0, 0, 1), Berlin, 3));

        // Startdatum an einem Montag: dieser Montag zählt.
        var m = s with { StartDate = new DateOnly(2026, 11, 16) };
        Assert.Equal(
            [At(2026, 11, 16, 9, 0, 1), At(2026, 11, 30, 9, 0, 1)],
            m.NextN(At(2026, 11, 1, 0, 0, 1), Berlin, 2));

        // Mehrere Tage: die Woche des ersten gewählten Tags am oder nach dem Startdatum ist die erste Woche.
        var mf = s with { Days = [Monday, Friday] };
        Assert.Equal(
            [At(2026, 11, 20, 9, 0, 1), At(2026, 11, 30, 9, 0, 1), At(2026, 12, 4, 9, 0, 1)],
            mf.NextN(At(2026, 11, 1, 0, 0, 1), Berlin, 3));
    }

    [Fact]
    public void Monatlich_am_31_im_Februar_am_letzten_Tag()
    {
        var s = new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9)], DayOfMonth: 31);
        Assert.Null(s.Validate());
        Assert.Equal(
            [At(2026, 2, 28, 9, 0, 1), At(2026, 3, 31, 9, 0, 2), At(2026, 4, 30, 9, 0, 2)],
            s.NextN(At(2026, 1, 31, 10, 0, 1), Berlin, 3));
    }

    [Fact]
    public void Monatlich_letzter_Tag()
    {
        var s = new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(18)], DayOfMonth: 0);
        Assert.Null(s.Validate());
        // 2028 ist ein Schaltjahr; die Sommerzeit beginnt dort am 26.03.
        Assert.Equal(
            [At(2028, 2, 29, 18, 0, 1), At(2028, 3, 31, 18, 0, 2), At(2028, 4, 30, 18, 0, 2)],
            s.NextN(At(2028, 1, 31, 19, 0, 1), Berlin, 3));
    }

    [Fact]
    public void Einmalig_danach_kein_Termin()
    {
        var s = new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 20, 15, 0, 0));
        Assert.Null(s.Validate());
        Assert.Equal(At(2026, 11, 20, 15, 0, 1), s.Next(At(2026, 11, 17, 10, 0, 1), Berlin));
        Assert.Null(s.Next(At(2026, 11, 20, 15, 0, 1), Berlin));
        Assert.Equal([At(2026, 11, 20, 15, 0, 1)], s.NextN(At(2026, 11, 17, 10, 0, 1), Berlin, 3));
        Assert.Null(new AutoTaskSchedule(ScheduleKind.Manual).Next(At(2026, 11, 17, 10, 0, 1), Berlin));
    }

    [Fact]
    public void Lücke_der_Sommerzeit_laeuft_zur_naechsten_gueltigen_Minute()
    {
        // 29.03.2026: um 02:00 MEZ springt die Uhr auf 03:00 MESZ, 02:30 gibt es nicht.
        var s = new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(2, 30)]);
        Assert.Equal(
            [At(2026, 3, 29, 3, 0, 2), At(2026, 3, 30, 2, 30, 2)],
            s.NextN(At(2026, 3, 28, 12, 0, 1), Berlin, 2));

        var once = new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 3, 29, 2, 30, 0));
        Assert.Equal(At(2026, 3, 29, 3, 0, 2), once.Next(At(2026, 3, 28, 0, 0, 1), Berlin));

        // Stündlich durch die Lücke: 02:00 läuft zu 03:00 und fällt mit 03:00 zusammen, zählt also einmal.
        var h = new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartDate: new DateOnly(2026, 3, 29), StartTime: T(0));
        Assert.Equal(
            [At(2026, 3, 29, 0, 0, 1), At(2026, 3, 29, 1, 0, 1), At(2026, 3, 29, 3, 0, 2), At(2026, 3, 29, 4, 0, 2)],
            h.NextN(At(2026, 3, 28, 23, 30, 1), Berlin, 4));

        var c = new AutoTaskSchedule(ScheduleKind.Cron, Cron: "30 2 * * *");
        Assert.Equal(
            [At(2026, 3, 29, 3, 0, 2), At(2026, 3, 30, 2, 30, 2)],
            c.NextN(At(2026, 3, 28, 12, 0, 1), Berlin, 2));
    }

    [Fact]
    public void Doppelte_Stunde_nur_einmal()
    {
        // 25.10.2026: um 03:00 MESZ springt die Uhr auf 02:00 MEZ zurück, 02:30 gibt es zweimal.
        var s = new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(2, 30)]);
        Assert.Equal(
            [At(2026, 10, 25, 2, 30, 2), At(2026, 10, 26, 2, 30, 1), At(2026, 10, 27, 2, 30, 1)],
            s.NextN(At(2026, 10, 24, 12, 0, 2), Berlin, 3));
        // Das zweite Vorkommen fällt aus, auch wenn „danach“ zwischen beiden liegt.
        Assert.Equal(At(2026, 10, 26, 2, 30, 1), s.Next(At(2026, 10, 25, 2, 30, 2), Berlin));
        Assert.Equal(At(2026, 10, 26, 2, 30, 1), s.Next(At(2026, 10, 25, 2, 0, 1), Berlin));

        var day = s.NextN(At(2026, 10, 24, 22, 0, 2), Berlin, 5)
            .Where(t => t < At(2026, 10, 26, 0, 0, 1)).ToList();
        Assert.Single(day);

        // Stündlich: 02:00 nur im ersten Durchlauf.
        var h = new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartDate: new DateOnly(2026, 10, 25), StartTime: T(0));
        Assert.Equal(
            [At(2026, 10, 25, 0, 0, 2), At(2026, 10, 25, 1, 0, 2), At(2026, 10, 25, 2, 0, 2), At(2026, 10, 25, 3, 0, 1),
             At(2026, 10, 25, 4, 0, 1)],
            h.NextN(At(2026, 10, 24, 23, 0, 2), Berlin, 5));

        var c = new AutoTaskSchedule(ScheduleKind.Cron, Cron: "30 2 * * *");
        Assert.Equal(
            [At(2026, 10, 25, 2, 30, 2), At(2026, 10, 26, 2, 30, 1)],
            c.NextN(At(2026, 10, 24, 12, 0, 2), Berlin, 2));
    }

    [Fact]
    public void Mindestabstand_unter_einer_Stunde_wird_abgelehnt()
    {
        var daily = new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(9), T(9, 30)]).Validate();
        Assert.NotNull(daily);
        Assert.Contains("1 Stunde", daily);
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "*/30 * * * *").Validate());

        Assert.Null(new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(9), T(10)]).Validate());
        Assert.Null(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 * * * *").Validate());

        // Über Mitternacht: 23:30 und am nächsten Tag 00:10 liegen 40 min auseinander.
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(23, 30), T(0, 10)]).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [T(0, 10), T(23, 30)], Days: [Monday, Tuesday]).Validate());
        Assert.Null(new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [T(0, 10), T(23, 30)], Days: [Monday, Wednesday]).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryWeeks, 1, [T(0, 10), T(23, 30)], new DateOnly(2026, 11, 17),
            Days: [Sunday, Monday]).Validate());

        // Am selben Tag, auch an Tagen außerhalb der Prüfwoche (Monat, Cron im Juni).
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9), T(9, 30)], DayOfMonth: 20).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0,30 9 15 6 *").Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(9), T(9)]).Validate());   // doppelt
    }

    [Fact]
    public void Bereiche_werden_geprueft()
    {
        var d = new DateOnly(2026, 11, 17);
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryHours, 0, StartTime: T(8)).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryHours, 25, StartTime: T(8)).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryHours, 4).Validate());                    // Startzeit fehlt
        Assert.Null(new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartTime: T(8)).Validate());
        Assert.Null(new AutoTaskSchedule(ScheduleKind.EveryHours, 24, StartTime: T(8)).Validate());

        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryDays, 1, [T(9)], d).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryDays, 366, [T(9)], d).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryDays, 2, [T(9)]).Validate());              // Startdatum fehlt
        Assert.Null(new AutoTaskSchedule(ScheduleKind.EveryDays, 365, [T(9)], d).Validate());

        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryWeeks, 0, [T(9)], d, Days: [Monday]).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryWeeks, 53, [T(9)], d, Days: [Monday]).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryWeeks, 2, [T(9)], d, Days: []).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.EveryWeeks, 2, [T(9)], Days: [Monday]).Validate());   // Startdatum fehlt
        Assert.Null(new AutoTaskSchedule(ScheduleKind.EveryWeeks, 52, [T(9)], d, Days: [Monday]).Validate());

        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [T(9)], Days: []).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [T(9)]).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [T(9)], Days: [(DayOfWeek)9]).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Daily, Times: []).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Daily).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Daily, Times: [new TimeOnly(9, 0, 30)]).Validate());   // Sekunden

        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9)], DayOfMonth: 32).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9)], DayOfMonth: -1).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9)]).Validate());
        Assert.Null(new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9)], DayOfMonth: 0).Validate());
        Assert.Null(new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9)], DayOfMonth: 31).Validate());

        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Once).Validate());
        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 20, 15, 0, 10)).Validate());

        Assert.NotNull(new AutoTaskSchedule(ScheduleKind.Cron).Validate());
        Assert.Contains("Minute", new AutoTaskSchedule(ScheduleKind.Cron, Cron: "61 * * * *").Validate());
        Assert.Null(new AutoTaskSchedule(ScheduleKind.Manual).Validate());
        Assert.NotNull(new AutoTaskSchedule((ScheduleKind)99).Validate());
    }

    [Fact]
    public void Last_findet_letzten_Termin_im_Bereich()
    {
        var s = new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(9), T(15)]);
        Assert.Equal(At(2026, 11, 17, 9, 0, 1), s.Last(At(2026, 11, 17, 14, 0, 1), At(2026, 11, 10, 14, 0, 1), Berlin));
        // Beide Grenzen gehören zum Bereich.
        Assert.Equal(At(2026, 11, 17, 9, 0, 1), s.Last(At(2026, 11, 17, 9, 0, 1), At(2026, 11, 17, 9, 0, 1), Berlin));
        Assert.Equal(At(2026, 11, 16, 15, 0, 1), s.Last(At(2026, 11, 17, 8, 59, 1), At(2026, 11, 16, 15, 0, 1), Berlin));
        Assert.Null(s.Last(At(2026, 11, 17, 8, 59, 1), At(2026, 11, 16, 15, 1, 1), Berlin));
        Assert.Null(s.Last(At(2026, 11, 16, 0, 0, 1), At(2026, 11, 17, 0, 0, 1), Berlin));            // verkehrter Bereich

        var cron = new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 9 * * 1-5");
        Assert.Equal(At(2026, 11, 20, 9, 0, 1), cron.Last(At(2026, 11, 22, 12, 0, 1), At(2026, 11, 15, 12, 0, 1), Berlin));

        var once = new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 20, 15, 0, 0));
        Assert.Equal(At(2026, 11, 20, 15, 0, 1), once.Last(At(2026, 11, 22, 0, 0, 1), At(2026, 11, 15, 0, 0, 1), Berlin));
        Assert.Null(once.Last(At(2026, 11, 20, 14, 59, 1), At(2026, 11, 15, 0, 0, 1), Berlin));
        Assert.Null(new AutoTaskSchedule(ScheduleKind.Manual).Last(At(2026, 11, 22, 0, 0, 1), At(2026, 11, 15, 0, 0, 1), Berlin));
    }

    [Fact]
    public void FromCron_erkennt_einfache_Arten()
    {
        var h4 = AutoTaskSchedule.FromCron("0 */4 * * *");
        Assert.Equal(ScheduleKind.EveryHours, h4.Kind);
        Assert.Equal(4, h4.Interval);
        Assert.Equal(T(0), h4.StartTime);
        Assert.Null(h4.Validate());

        var h2 = AutoTaskSchedule.FromCron("0 2-23/4 * * *");
        Assert.Equal(ScheduleKind.EveryHours, h2.Kind);
        Assert.Equal(4, h2.Interval);
        Assert.Equal(T(2), h2.StartTime);

        var wd = AutoTaskSchedule.FromCron("0 15 * * 1-5");
        Assert.Equal(ScheduleKind.Weekdays, wd.Kind);
        Assert.Equal(MoFr, wd.Days);
        Assert.Equal([T(15)], wd.Times);
        Assert.Null(wd.Validate());

        var daily = AutoTaskSchedule.FromCron("30 9 * * *");
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(9, 30)]), daily);
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9)], DayOfMonth: 1), AutoTaskSchedule.FromCron("0 9 1 * *"));
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [T(15)], Days: [Monday, Wednesday, Friday]),
            AutoTaskSchedule.FromCron("0 15 * * 5,1,3"));

        // Gleiche Menge der Termine wie der Cron-Ausdruck selbst.
        foreach (var text in new[] { "0 */4 * * *", "0 2-23/4 * * *", "7 */6 * * *", "0 15 * * 1-5", "30 9 * * *", "0 9 1 * *" })
        {
            var after = At(2026, 10, 20, 0, 30, 2);
            Assert.Equal(
                new AutoTaskSchedule(ScheduleKind.Cron, Cron: text).NextN(after, Berlin, 40),
                AutoTaskSchedule.FromCron(text).NextN(after, Berlin, 40));
        }
    }

    [Fact]
    public void FromCron_behaelt_Cron_bei_anderer_Terminmenge()
    {
        // 8-23/4 läuft nur um 8, 12, 16 und 20 Uhr; „alle 4 Stunden ab 08:00“ liefe auch um 0 und 4 Uhr.
        var a = AutoTaskSchedule.FromCron("0 8-23/4 * * *");
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 8-23/4 * * *"), a);
        Assert.Equal(
            [At(2026, 11, 17, 8, 0, 1), At(2026, 11, 17, 12, 0, 1), At(2026, 11, 17, 16, 0, 1), At(2026, 11, 17, 20, 0, 1),
             At(2026, 11, 18, 8, 0, 1)],
            a.NextN(At(2026, 11, 17, 7, 0, 1), Berlin, 5));

        // 24 ist nicht durch 5 teilbar: der Cron-Ausdruck beginnt jeden Tag neu um 0 Uhr.
        Assert.Equal(ScheduleKind.Cron, AutoTaskSchedule.FromCron("0 */5 * * *").Kind);
        // Am 31.: Cron läuft nur in Monaten mit 31 Tagen, „monatlich am 31.“ am letzten Tag jedes Monats.
        Assert.Equal(ScheduleKind.Cron, AutoTaskSchedule.FromCron("0 9 31 * *").Kind);
        Assert.Equal(ScheduleKind.Cron, AutoTaskSchedule.FromCron("*/30 * * * *").Kind);
        Assert.Equal(ScheduleKind.Cron, AutoTaskSchedule.FromCron("0 9 1 * 1").Kind);
        Assert.Equal(ScheduleKind.Cron, AutoTaskSchedule.FromCron("0 9 * 6 *").Kind);

        var broken = AutoTaskSchedule.FromCron("kein cron");
        Assert.Equal(ScheduleKind.Cron, broken.Kind);
        Assert.Equal("kein cron", broken.Cron);
        Assert.NotNull(broken.Validate());
    }

    [Fact]
    public void Ungueltiger_Takt_wirft_nie()
    {
        var now = At(2026, 11, 18, 0, 0, 1);
        AutoTaskSchedule[] broken =
        [
            new(ScheduleKind.EveryHours, 100_000_000, StartDate: new DateOnly(2026, 11, 17), StartTime: T(8)),
            new(ScheduleKind.EveryHours, int.MaxValue, StartTime: T(8)),
            new(ScheduleKind.EveryDays, int.MaxValue, [T(8)], new DateOnly(2026, 11, 17)),
            new(ScheduleKind.EveryWeeks, int.MaxValue, [T(8)], new DateOnly(2026, 11, 17), Days: [Monday]),
            new(ScheduleKind.Daily),
            new(ScheduleKind.Weekdays, Times: [T(8)]),
            new(ScheduleKind.Cron, Cron: "kein cron"),
        ];
        foreach (var s in broken)
        {
            Assert.NotNull(s.Validate());
            Assert.Null(s.Next(now, Berlin));
            Assert.Empty(s.NextN(now, Berlin, 3));
            Assert.Null(s.Last(now.AddDays(7), now, Berlin));
        }
    }

    [Fact]
    public void Cron_ohne_Termin_wird_abgelehnt()
    {
        Assert.Equal("Der Cron-Ausdruck trifft innerhalb eines Jahres nie zu.",
            new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 0 30 2 *").Validate());
        Assert.Null(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 0 29 2 *").Validate());   // Schaltjahr: innerhalb von 366 Tagen ab dem festen Montag
    }

    [Fact]
    public void Describe_Texte()
    {
        var d = new DateOnly(2026, 11, 17);
        Assert.Equal("alle 4 Stunden ab 08:00", new AutoTaskSchedule(ScheduleKind.EveryHours, 4, StartDate: d, StartTime: T(8)).Describe());
        Assert.Equal("alle 5 Stunden ab 08:00 am 17.11.2026", new AutoTaskSchedule(ScheduleKind.EveryHours, 5, StartDate: d, StartTime: T(8)).Describe());
        Assert.Equal("alle 5 Stunden ab 08:00", new AutoTaskSchedule(ScheduleKind.EveryHours, 5, StartTime: T(8)).Describe());
        Assert.Equal("jede Stunde ab 00:00", new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartTime: T(0)).Describe());
        Assert.Equal("täglich um 09:00 und 15:00", new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(15), T(9)]).Describe());
        Assert.Equal("täglich um 08:00, 12:00 und 18:00", new AutoTaskSchedule(ScheduleKind.Daily, Times: [T(8), T(12), T(18)]).Describe());
        Assert.Equal("alle 2 Tage um 15:00 ab 17.11.2026", new AutoTaskSchedule(ScheduleKind.EveryDays, 2, [T(15)], d).Describe());
        Assert.Equal("Mo–Fr um 08:00", new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [T(8)], Days: MoFr).Describe());
        Assert.Equal("Mo, Mi, Fr um 15:00", new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [T(15)], Days: [Friday, Monday, Wednesday]).Describe());
        Assert.Equal("alle 2 Wochen Mo um 09:00 ab 17.11.2026",
            new AutoTaskSchedule(ScheduleKind.EveryWeeks, 2, [T(9)], d, Days: [Monday]).Describe());
        Assert.Equal("jede Woche Sa, So um 10:00 ab 17.11.2026",
            new AutoTaskSchedule(ScheduleKind.EveryWeeks, 1, [T(10)], d, Days: [Sunday, Saturday]).Describe());
        Assert.Equal("monatlich am 1. um 09:00", new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(9)], DayOfMonth: 1).Describe());
        Assert.Equal("monatlich am letzten Tag um 18:00", new AutoTaskSchedule(ScheduleKind.Monthly, Times: [T(18)], DayOfMonth: 0).Describe());
        Assert.Equal("einmalig am 20.11.2026 um 15:00",
            new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 20, 15, 0, 0)).Describe());
        Assert.Equal("Cron 0 15 * * 1-5", new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 15 * * 1-5").Describe());
        Assert.Equal("nur von Hand", new AutoTaskSchedule(ScheduleKind.Manual).Describe());
    }

    [Fact]
    public void Gleiche_Takte_sind_gleich()
    {
        var a = new AutoTaskSchedule(ScheduleKind.Weekdays, Times: new List<TimeOnly> { T(9) }, Days: new List<DayOfWeek> { Monday, Friday });
        var b = new AutoTaskSchedule(ScheduleKind.Weekdays, Times: new[] { T(9) }, Days: new[] { Monday, Friday });
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(a, a with { Times = [T(9)] });
        Assert.NotEqual(a, a with { Times = [T(10)] });
        Assert.NotEqual(a, a with { Days = null });

        // Der Takt hält eine eigene Kopie der Liste.
        var times = new List<TimeOnly> { T(9) };
        var c = new AutoTaskSchedule(ScheduleKind.Daily, Times: times);
        times.Add(T(15));
        Assert.Equal(new[] { T(9) }, c.Times);
    }
}
