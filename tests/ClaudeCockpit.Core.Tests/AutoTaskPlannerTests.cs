// AutoTaskPlannerTests.cs – Planung der Läufe: Nachlauf nach Start oder Aufwachen, fällige Läufe, verpasste Termine
// Stand: 2026-11-17
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskPlannerTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);
    private static readonly TimeSpan Summer = TimeSpan.FromHours(2);

    private static TimeOnly H(int hour, int minute = 0) => new(hour, minute);

    /// <summary>Zeitpunkt im November 2026 (Winterzeit, +01:00).</summary>
    private static DateTimeOffset Nov(int day, int hour, int minute = 0, int second = 0) =>
        new(2026, 11, day, hour, minute, second, Winter);

    private static readonly AutoTaskSchedule Hourly = new(ScheduleKind.EveryHours, Interval: 1, StartTime: H(0));
    private static readonly AutoTaskSchedule Daily9 = new(ScheduleKind.Daily, Times: [H(9)]);
    private static readonly AutoTaskSchedule Monthly1st = new(ScheduleKind.Monthly, Times: [H(9)], DayOfMonth: 1);

    /// <summary>Aktive Aufgabe mit Takt, ab <paramref name="activeSince"/> zählend, zuletzt geplant gelaufen am
    /// <paramref name="last"/>.</summary>
    private static AutoTask Task(string id, AutoTaskSchedule schedule, DateTimeOffset activeSince, DateTimeOffset? last = null,
                                 bool active = true) =>
        AutoTaskStoreTests.Sample(id, schedule: schedule) with
        {
            CreatedAt = activeSince, ActiveSince = activeSince, LastScheduledRun = last, Active = active,
        };


    [Fact]
    public void Nach_zehn_Stunden_Ruhezustand_je_Aufgabe_ein_Lauf()
    {
        var now = Nov(17, 10, 30);
        var tasks = new[]
        {
            Task("0000000a", Hourly, Nov(10, 8), last: Nov(17, 0)),
            Task("0000000b", Hourly, Nov(10, 8), last: Nov(17, 0)),
        };

        var due = AutoTaskPlanner.Due(tasks, lastTick: now.AddHours(-10), now, Berlin);

        Assert.Equal(2, due.Count);
        Assert.Equal(["0000000a", "0000000b"], due.Select(r => r.TaskId));
        Assert.All(due, r =>
        {
            Assert.Equal(Nov(17, 10), r.Scheduled);
            Assert.False(r.Manual);
        });
    }

    [Fact]
    public void Nachlauf_nur_letzter_Termin_der_letzten_sieben_Tage()
    {
        // täglich 09:00, zuletzt gelaufen am 05.11., seither verpasst: 06.11. bis 16.11.
        var task = Task("0000000a", Daily9, Nov(1, 12), last: Nov(5, 9));
        var now = Nov(17, 8);

        var runs = AutoTaskPlanner.CatchUp([task], now, Berlin);

        var run = Assert.Single(runs);
        Assert.Equal(new PlannedRun("0000000a", Nov(16, 9), CatchUp: true, Manual: false), run);
        // älter als 7 Tage (bis 10.11. 08:00): 06., 07., 08. und 09.11.
        Assert.Equal(4, AutoTaskPlanner.Missed(task, now, Berlin));
    }

    [Fact]
    public void Nachlauf_aelter_als_sieben_Tage_kein_Lauf_aber_Missed()
    {
        // monatlich am 1. um 09:00; gelaufen am 01.10. (Sommerzeit), verpasst am 01.11. – 16 Tage her
        var task = Task("0000000a", Monthly1st, new DateTimeOffset(2026, 9, 15, 12, 0, 0, Summer),
                        last: new DateTimeOffset(2026, 10, 1, 9, 0, 0, Summer));
        var now = Nov(17, 10);

        Assert.Empty(AutoTaskPlanner.CatchUp([task], now, Berlin));
        Assert.Equal(1, AutoTaskPlanner.Missed(task, now, Berlin));
    }

    [Fact]
    public void Pausierte_Aufgabe_kein_Lauf()
    {
        var task = Task("0000000a", Daily9, Nov(1, 12), last: Nov(2, 9), active: false);
        var now = Nov(17, 9, 0, 30);

        Assert.Empty(AutoTaskPlanner.CatchUp([task], now, Berlin));
        Assert.Empty(AutoTaskPlanner.Due([task], lastTick: Nov(17, 8, 59, 30), now, Berlin));
        Assert.Empty(AutoTaskPlanner.Due([task], lastTick: now.AddDays(-3), now, Berlin));
        Assert.Equal(0, AutoTaskPlanner.Missed(task, now, Berlin));
    }

    [Fact]
    public void Neue_Aufgabe_kein_Nachlauf_vor_der_Anlage()
    {
        var created = Nov(17, 15);
        var task = AutoTask.ForSave(null, AutoTaskStoreTests.Sample(schedule: Daily9), created);
        var restart = Nov(17, 16);

        Assert.Empty(AutoTaskPlanner.CatchUp([task], restart, Berlin));
        Assert.Equal(0, AutoTaskPlanner.Missed(task, restart, Berlin));
        Assert.Empty(AutoTaskPlanner.Due([task], lastTick: restart.AddDays(-2), restart, Berlin));
    }

    [Fact]
    public void Nach_Fortsetzen_kein_Nachlauf_aus_der_Pause()
    {
        // täglich 09:00, gelaufen Mo 16.11. 09:00, pausiert Mo 12:00, fortgesetzt Do 19.11. 10:00, Neustart Do 12:00
        var task = Task("0000000a", Daily9, Nov(9, 12), last: Nov(16, 9))
            .WithActive(false, Nov(16, 12))
            .WithActive(true, Nov(19, 10));
        var restart = Nov(19, 12);

        Assert.Equal(Nov(19, 10), task.ActiveSince);
        Assert.Empty(AutoTaskPlanner.CatchUp([task], restart, Berlin));
        Assert.Equal(0, AutoTaskPlanner.Missed(task, restart, Berlin));
        // ohne die Pause wäre der Termin Do 09:00 nachgeholt worden
        var unpaused = Task("0000000a", Daily9, Nov(9, 12), last: Nov(16, 9));
        Assert.Equal(Nov(19, 9), Assert.Single(AutoTaskPlanner.CatchUp([unpaused], restart, Berlin)).Scheduled);
    }

    [Fact]
    public void Geaenderter_Takt_kein_Nachlauf_vor_der_Aenderung()
    {
        var previous = Task("0000000a", Daily9, Nov(10, 9), last: Nov(16, 9));
        var changedAt = Nov(17, 10);
        var restart = Nov(17, 12);

        // nur der Name geändert: Der Termin 17.11. 09:00 wird nachgeholt
        var renamed = AutoTask.ForSave(previous, previous with { Name = "Anderer Name" }, changedAt);
        Assert.Equal(Nov(17, 9), Assert.Single(AutoTaskPlanner.CatchUp([renamed], restart, Berlin)).Scheduled);

        // Takt geändert (täglich 08:00): kein Termin vor der Änderung zählt
        var retimed = AutoTask.ForSave(previous, previous with { Schedule = new(ScheduleKind.Daily, Times: [H(8)]) }, changedAt);
        Assert.Equal(changedAt, retimed.ActiveSince);
        Assert.Empty(AutoTaskPlanner.CatchUp([retimed], restart, Berlin));
        // auch später nie als verpasst gezählt: am 24.11. 09:30 läge der 17.11. 08:00 mehr als 7 Tage zurück
        Assert.Equal(0, AutoTaskPlanner.Missed(retimed, Nov(24, 9, 30), Berlin));
        Assert.Equal(1, AutoTaskPlanner.Missed(renamed, Nov(24, 9, 30), Berlin));   // ohne Änderung: 17.11. 09:00
    }

    [Fact]
    public void Manual_nie_faellig()
    {
        var task = Task("0000000a", new AutoTaskSchedule(ScheduleKind.Manual), Nov(1, 9));
        var now = Nov(17, 9);

        Assert.Empty(AutoTaskPlanner.CatchUp([task], now, Berlin));
        Assert.Empty(AutoTaskPlanner.Due([task], lastTick: now.AddDays(-10), now, Berlin));
        Assert.Equal(0, AutoTaskPlanner.Missed(task, now, Berlin));
    }

    [Fact]
    public void Due_beachtet_LastScheduledRun()
    {
        var lastTick = Nov(17, 8, 59, 30);
        var now = Nov(17, 9, 0, 30);

        var alreadyRun = Task("0000000a", Daily9, Nov(1, 12), last: Nov(17, 9));
        Assert.Empty(AutoTaskPlanner.Due([alreadyRun], lastTick, now, Berlin));

        var notYet = Task("0000000b", Daily9, Nov(1, 12), last: Nov(16, 9));
        Assert.Equal(new PlannedRun("0000000b", Nov(17, 9), CatchUp: false, Manual: false),
                     Assert.Single(AutoTaskPlanner.Due([notYet], lastTick, now, Berlin)));
    }


    [Fact]
    public void Fenster_unten_ausgeschlossen_oben_eingeschlossen()
    {
        // Termin genau auf ActiveSince zählt nicht
        var createdAtTerm = Task("0000000a", Daily9, Nov(17, 9));
        Assert.Empty(AutoTaskPlanner.CatchUp([createdAtTerm], Nov(17, 12), Berlin));
        Assert.Empty(AutoTaskPlanner.Due([createdAtTerm], Nov(17, 8, 59), Nov(17, 9, 1), Berlin));

        // Termin genau auf lastTick zählt nicht (der vorige Aufruf hatte ihn schon), Termin genau auf now zählt
        var task = Task("0000000b", Daily9, Nov(1, 12), last: Nov(15, 9));
        Assert.Empty(AutoTaskPlanner.Due([task], lastTick: Nov(16, 9), now: Nov(16, 9, 1), Berlin));
        Assert.Equal(Nov(16, 9), Assert.Single(AutoTaskPlanner.Due([task], lastTick: Nov(16, 8, 59), now: Nov(16, 9), Berlin)).Scheduled);
        Assert.Equal(Nov(16, 9), Assert.Single(AutoTaskPlanner.CatchUp([task], now: Nov(16, 9), Berlin)).Scheduled);
    }

    [Fact]
    public void Termin_genau_sieben_Tage_zurueck_ist_verpasst_nicht_nachgeholt()
    {
        // montags 09:00, zuletzt gelaufen Mo 02.11.; now = Mo 16.11. 09:00: Nachlauf ist der Termin auf now selbst,
        // Mo 09.11. 09:00 liegt genau 7 Tage zurück und ist verpasst; einen Tick früher liegt er noch im Fenster
        var monday = Task("0000000a", new AutoTaskSchedule(ScheduleKind.Weekdays, Times: [H(9)], Days: [DayOfWeek.Monday]),
                          Nov(1, 12), last: Nov(2, 9));
        var now = Nov(16, 9);

        Assert.Equal(Nov(16, 9), Assert.Single(AutoTaskPlanner.CatchUp([monday], now, Berlin)).Scheduled);
        Assert.Equal(1, AutoTaskPlanner.Missed(monday, now, Berlin));
        Assert.Equal(0, AutoTaskPlanner.Missed(monday, now.AddTicks(-1), Berlin));
        Assert.Equal(Nov(9, 9), Assert.Single(AutoTaskPlanner.CatchUp([monday], now.AddTicks(-1), Berlin)).Scheduled);
    }

    [Fact]
    public void Due_holt_hoechstens_sieben_Tage_nach()
    {
        // eigene Entscheidung: nach 20 Tagen Ruhezustand kommt der monatliche Termin vom 01.11. nicht mehr
        var task = Task("0000000a", Monthly1st, new DateTimeOffset(2026, 9, 15, 12, 0, 0, Summer),
                        last: new DateTimeOffset(2026, 10, 1, 9, 0, 0, Summer));
        var now = Nov(21, 10);

        Assert.Empty(AutoTaskPlanner.Due([task], lastTick: Nov(1, 8), now, Berlin));
        Assert.Equal(1, AutoTaskPlanner.Missed(task, now, Berlin));
        // derselbe Termin 6 Tage danach: nachgeholt
        var six = AutoTaskPlanner.Due([task], lastTick: Nov(1, 8), Nov(7, 9), Berlin);
        Assert.Equal(new PlannedRun("0000000a", Nov(1, 9), CatchUp: true, Manual: false), Assert.Single(six));
    }

    [Fact]
    public void Due_spaeter_Termin_ist_Nachlauf_puenktlicher_nicht()
    {
        var task = Task("0000000a", Daily9, Nov(1, 12), last: Nov(16, 9));

        Assert.False(Assert.Single(AutoTaskPlanner.Due([task], Nov(17, 8, 59, 1), Nov(17, 9, 0, 1), Berlin)).CatchUp);
        // genau LateMinutes zu spät: noch pünktlich
        var limit = Nov(17, 9).AddMinutes(AutoTaskPlanner.LateMinutes);
        Assert.False(Assert.Single(AutoTaskPlanner.Due([task], Nov(17, 8, 59), limit, Berlin)).CatchUp);
        Assert.True(Assert.Single(AutoTaskPlanner.Due([task], Nov(17, 8, 59), limit.AddTicks(1), Berlin)).CatchUp);
        // nach dem Aufwachen um 09:30
        Assert.True(Assert.Single(AutoTaskPlanner.Due([task], Nov(17, 1), Nov(17, 9, 30), Berlin)).CatchUp);
    }

    [Fact]
    public void Due_ueber_die_Umstellung_der_Sommerzeit_puenktlich()
    {
        // 29.03.2026: 02:00 MEZ → 03:00 MESZ; „täglich 02:30“ läuft zur ersten gültigen Minute
        var task = Task("0000000a", new AutoTaskSchedule(ScheduleKind.Daily, Times: [H(2, 30)]),
                        new DateTimeOffset(2026, 3, 20, 12, 0, 0, Winter), last: new DateTimeOffset(2026, 3, 28, 2, 30, 0, Winter));
        var lastTick = new DateTimeOffset(2026, 3, 29, 1, 59, 40, Winter);
        var now = new DateTimeOffset(2026, 3, 29, 3, 0, 40, Summer);   // 61 s später

        var run = Assert.Single(AutoTaskPlanner.Due([task], lastTick, now, Berlin));
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 3, 0, 0, Summer), run.Scheduled);
        Assert.False(run.CatchUp);
    }

    [Fact]
    public void Due_mit_zurueckgestellter_Uhr_leer()
    {
        var task = Task("0000000a", Daily9, Nov(1, 12), last: Nov(16, 9));
        Assert.Empty(AutoTaskPlanner.Due([task], lastTick: Nov(17, 10), now: Nov(17, 9, 30), Berlin));
    }

    [Fact]
    public void Missed_zaehlt_hoechstens_zehntausend()
    {
        var task = Task("0000000a", Hourly, new DateTimeOffset(2024, 1, 1, 0, 0, 0, Winter));
        Assert.Equal(AutoTaskPlanner.MissedMax, AutoTaskPlanner.Missed(task, Nov(17, 9), Berlin));
        Assert.Equal(10_000, AutoTaskPlanner.MissedMax);
    }

    [Fact]
    public void Missed_springt_ueber_Jahre_ohne_Termin()
    {
        // Cron am 29. Februar: AutoTaskSchedule.Next sucht nur 366 Tage weit; die Zählung springt weiter bis 2028
        var task = Task("0000000a", new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 9 29 2 *"),
                        new DateTimeOffset(2025, 1, 1, 0, 0, 0, Winter));
        var now = new DateTimeOffset(2029, 1, 1, 12, 0, 0, Winter);

        Assert.Equal(1, AutoTaskPlanner.Missed(task, now, Berlin));
        Assert.Empty(AutoTaskPlanner.CatchUp([task], now, Berlin));
    }

    [Fact]
    public void Einmalig_im_Fenster_wird_nachgeholt_aelter_nur_gezaehlt()
    {
        var once = Task("0000000a", new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 15, 15, 0, 0)),
                        Nov(10, 9));

        var run = Assert.Single(AutoTaskPlanner.CatchUp([once], Nov(17, 9), Berlin));
        Assert.Equal(new PlannedRun("0000000a", Nov(15, 15), CatchUp: true, Manual: false), run);
        Assert.Equal(0, AutoTaskPlanner.Missed(once, Nov(17, 9), Berlin));

        Assert.Empty(AutoTaskPlanner.CatchUp([once], Nov(23, 9), Berlin));
        Assert.Equal(1, AutoTaskPlanner.Missed(once, Nov(23, 9), Berlin));
    }

    [Fact]
    public void Reihenfolge_der_Aufgaben_bleibt_und_jede_einzeln()
    {
        var tasks = new[]
        {
            Task("0000000c", Daily9, Nov(1, 12), last: Nov(15, 9)),
            Task("0000000a", new AutoTaskSchedule(ScheduleKind.Manual), Nov(1, 12)),
            Task("0000000b", Hourly, Nov(16, 12), last: Nov(17, 6)),
        };

        var runs = AutoTaskPlanner.CatchUp(tasks, Nov(17, 9, 30), Berlin);

        Assert.Equal(
            [new PlannedRun("0000000c", Nov(17, 9), true, false), new PlannedRun("0000000b", Nov(17, 9), true, false)],
            runs);
    }
}
