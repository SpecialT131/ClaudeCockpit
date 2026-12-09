// AutoTaskPlanner.cs – Planung der Läufe: Nachlauf nach Start oder Aufwachen, fällige Läufe je Minute, verpasste Termine
// Stand: 2026-11-17
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Ein geplanter Lauf: zeitlich (<paramref name="Scheduled"/> = Termin), als Nachlauf
/// (<paramref name="CatchUp"/>) oder „Jetzt starten“ (<paramref name="Manual"/>, ohne Termin).</summary>
public sealed record PlannedRun(string TaskId, DateTimeOffset? Scheduled, bool CatchUp, bool Manual);

/// <summary>Planung der Läufe. Regeln im Kopf der Datei.</summary>
public static class AutoTaskPlanner
{
    /// <summary>Ein Nachlauf holt höchstens Termine so viele Tage zurück nach.</summary>
    public const int CatchUpDays = 7;

    /// <summary>Höchste Zahl, die <see cref="Missed"/> zählt.</summary>
    public const int MissedMax = 10_000;

    /// <summary>Ein Termin, den <see cref="Due"/> mehr als so viele Minuten nach seiner Zeit findet, ist ein Nachlauf.</summary>
    public const int LateMinutes = 2;

    /// <summary>Höchstzahl der Sprünge über Spannen ohne Termin in <see cref="Missed"/> (≈ 100 Jahre).</summary>
    internal const int MaxSkips = 100;

    private static readonly TimeSpan CatchUpSpan = TimeSpan.FromDays(CatchUpDays);
    private static readonly TimeSpan Late = TimeSpan.FromMinutes(LateMinutes);

    // kürzer als jede Suchspanne von AutoTaskSchedule.Next (Cron 366 Tage ab dem Tag der Suche, sonst 400), auch mit
    // einer Stunde Sommerzeit dazwischen
    private static readonly TimeSpan Skip = TimeSpan.FromDays(364);

    /// <summary>Nachlauf beim Übernehmen der Ausführung: je aktiver Aufgabe höchstens ihr letzter Termin der letzten
    /// <see cref="CatchUpDays"/> Tage.</summary>
    public static IReadOnlyList<PlannedRun> CatchUp(IReadOnlyList<AutoTask> tasks, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(zone);
        var runs = new List<PlannedRun>();
        foreach (var task in tasks)
        {
            if (!Plannable(task)) continue;
            var lower = Max(From(task), now - CatchUpSpan);
            if (LastAfter(task.Schedule, lower, now, zone) is { } at)
                runs.Add(new PlannedRun(task.Id, at, CatchUp: true, Manual: false));
        }
        return runs;
    }

    /// <summary>Fällige Läufe seit dem vorigen Takt <paramref name="lastTick"/>: je Aufgabe höchstens ihr letzter Termin in
    /// (max(lastTick, from, now − 7 d), now].</summary>
    public static IReadOnlyList<PlannedRun> Due(IReadOnlyList<AutoTask> tasks, DateTimeOffset lastTick, DateTimeOffset now,
                                                TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(zone);
        var runs = new List<PlannedRun>();
        foreach (var task in tasks)
        {
            if (!Plannable(task)) continue;
            var lower = Max(Max(lastTick, From(task)), now - CatchUpSpan);
            if (LastAfter(task.Schedule, lower, now, zone) is { } at)
                runs.Add(new PlannedRun(task.Id, at, CatchUp: now - at > Late, Manual: false));
        }
        return runs;
    }

    /// <summary>Verpasste Termine, die kein Nachlauf mehr holt: Termine in (from, now − 7 d], höchstens
    /// <see cref="MissedMax"/>.</summary>
    public static int Missed(AutoTask task, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(zone);
        if (!Plannable(task)) return 0;
        var upper = now - CatchUpSpan;
        var cursor = From(task);
        var count = 0;
        var skips = 0;
        while (count < MissedMax && cursor < upper)
        {
            if (task.Schedule.Next(cursor, zone) is { } next)
            {
                if (next > upper) break;
                count++;
                cursor = next;
            }
            else
            {
                // keine Termine in der Suchspanne von Next ab cursor: weiter springen (z. B. Cron am 29. Februar)
                if (++skips > MaxSkips) break;
                cursor += Skip;
            }
        }
        return count;
    }

    private static bool Plannable(AutoTask? task) =>
        task is { Active: true, Schedule: not null } && task.Schedule.Kind != ScheduleKind.Manual;

    private static DateTimeOffset From(AutoTask task) =>
        task.LastScheduledRun is { } last ? Max(last, task.ActiveSince) : task.ActiveSince;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b;

    /// <summary>Letzter Termin in (lower, now] – unten ausgeschlossen.</summary>
    private static DateTimeOffset? LastAfter(AutoTaskSchedule schedule, DateTimeOffset lower, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (lower >= now) return null;
        return schedule.Last(now, lower.AddTicks(1), zone);
    }
}
