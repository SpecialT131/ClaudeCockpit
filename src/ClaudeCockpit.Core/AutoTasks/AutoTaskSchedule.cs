// AutoTaskSchedule.cs – Takt einer automatischen Aufgabe: Arten, Prüfung, nächste und letzte Termine, Beschreibung
// Stand: 2026-12-18
using System.Globalization;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Takt-Arten einer automatischen Aufgabe.</summary>
public enum ScheduleKind { EveryHours, Daily, EveryDays, Weekdays, EveryWeeks, Monthly, Once, Cron, Manual }

/// <summary>Takt einer automatischen Aufgabe; Felder je Art siehe Kopf der Datei.</summary>
public sealed record AutoTaskSchedule(
    ScheduleKind Kind,
    int Interval = 1,
    IReadOnlyList<TimeOnly>? Times = null,
    DateOnly? StartDate = null,
    TimeOnly? StartTime = null,
    IReadOnlyList<DayOfWeek>? Days = null,
    int? DayOfMonth = null,
    DateTime? OnceAt = null,
    string? Cron = null)
{
    /// <summary>Mindestabstand zwischen zwei Terminen in Minuten.</summary>
    public const int MinGapMinutes = 60;

    /// <summary>Tage, die <see cref="Next"/> höchstens nach dem Starttag der Suche durchsucht (Starttag = der spätere von
    /// Tag von „after“ und Startdatum).</summary>
    public const int SearchDays = 400;

    // Fester Bezugstag: Anker ohne Startdatum und Beginn der Prüfwoche. Der 01.01.2024 ist ein Montag.
    private static readonly DateOnly ReferenceMonday = new(2024, 1, 1);

    // Wochentage in der Folge der Beschreibung (Montag zuerst); die Kürzel kommen aus TaskTexts.WeekdaysShort.
    private static readonly DayOfWeek[] WeekOrder =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>Uhrzeiten (Daily, EveryDays, Weekdays, EveryWeeks, Monthly). Gespeichert als <see cref="ValueList{T}"/>.</summary>
    public IReadOnlyList<TimeOnly>? Times { get; init => field = Copy(value); } = Copy(Times);

    /// <summary>Wochentage (Weekdays, EveryWeeks). Gespeichert als <see cref="ValueList{T}"/>.</summary>
    public IReadOnlyList<DayOfWeek>? Days { get; init => field = Copy(value); } = Copy(Days);

    private static ValueList<T>? Copy<T>(IReadOnlyList<T>? list) => list is null ? null : new ValueList<T>(list);

    // ---------------------------------------------------------------------------------------------------------------
    // Termine

    /// <summary>Erster Termin echt nach <paramref name="after"/>; <c>null</c> bei Manual, bei Once nach dem Termin und
    /// wenn in <see cref="SearchDays"/> Tagen keiner kommt.</summary>
    public DateTimeOffset? Next(DateTimeOffset after, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var localAfter = TimeZoneInfo.ConvertTime(after, zone).DateTime;
        switch (Kind)
        {
            case ScheduleKind.Manual:
                return null;
            case ScheduleKind.Once:
            {
                if (OnceAt is not { } once)
                    return null;
                var at = ToInstant(once, zone);
                return at > after ? at : null;
            }
            case ScheduleKind.Cron:
                return NextCron(after, localAfter, zone);
            default:
            {
                var rule = DayRule.For(this);
                if (rule is null)
                    return null;
                var day = DateOnly.FromDateTime(localAfter);
                if (rule.FirstDay > day)
                    day = rule.FirstDay;   // vor dem Startdatum gibt es keinen Termin; die Suche beginnt dort
                for (var i = 0; i <= SearchDays; i++)
                {
                    foreach (var local in rule.On(day))
                    {
                        var at = ToInstant(local, zone);
                        if (at > after)
                            return at;
                    }
                    if (day == DateOnly.MaxValue)
                        break;
                    day = day.AddDays(1);
                }
                return null;
            }
        }
    }

    /// <summary>Die nächsten höchstens <paramref name="count"/> Termine nach <paramref name="after"/>, aufsteigend.</summary>
    public IReadOnlyList<DateTimeOffset> NextN(DateTimeOffset after, TimeZoneInfo zone, int count)
    {
        var result = new List<DateTimeOffset>();
        var cursor = after;
        while (result.Count < count && Next(cursor, zone) is { } next)
        {
            result.Add(next);
            cursor = next;
        }
        return result;
    }

    /// <summary>Letzter Termin im Bereich [<paramref name="notBefore"/>, <paramref name="notAfter"/>] (beide Grenzen
    /// eingeschlossen); <c>null</c>, wenn keiner darin liegt.</summary>
    public DateTimeOffset? Last(DateTimeOffset notAfter, DateTimeOffset notBefore, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (notBefore > notAfter)
            return null;
        DateTimeOffset? last = null;
        var cursor = notBefore == DateTimeOffset.MinValue ? notBefore : notBefore.AddTicks(-1);
        while (Next(cursor, zone) is { } next && next <= notAfter)
        {
            last = next;
            cursor = next;
        }
        return last;
    }

    private DateTimeOffset? NextCron(DateTimeOffset after, DateTime localAfter, TimeZoneInfo zone)
    {
        if (Cron is null || !CronExpression.TryParse(Cron, out var cron, out _))
            return null;
        // Jede Runde rückt mindestens eine Minute vor; übersprungen werden nur Wanduhrzeiten, deren Abbildung nicht nach
        // „after“ liegt (zweites Vorkommen der doppelten Stunde), also höchstens die Minuten einer Stunde.
        var cursor = localAfter;
        for (var guard = 0; guard < 24 * 60; guard++)
        {
            if (cron.NextLocal(cursor) is not { } local)
                return null;
            var at = ToInstant(local, zone);
            if (at > after)
                return at;
            cursor = local;
        }
        return null;
    }

    internal static DateTimeOffset ToInstant(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        for (var i = 0; i < 24 * 60 && zone.IsInvalidTime(local); i++)
            local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    // Wanduhrzeiten eines Tages für die Arten mit Tagesregel (alle außer Once, Cron, Manual); null = keine Termine.
    private sealed class DayRule
    {
        private readonly ScheduleKind _kind;
        private readonly TimeOnly[] _times;
        private readonly bool[] _weekdays = new bool[7];
        private readonly int _interval;
        private readonly DateOnly _start;
        private readonly DateTime _anchor;          // EveryHours
        private readonly DateOnly _firstMonday;     // EveryWeeks: Montag der ersten Woche
        private readonly int _dayOfMonth;           // Monthly: 1–31, 0 = letzter Tag

        private DayRule(AutoTaskSchedule s, TimeOnly[] times)
        {
            _kind = s.Kind;
            _times = times;
            _interval = s.Interval;
            _start = s.StartDate ?? ReferenceMonday;
            foreach (var d in s.Days ?? [])
            {
                if ((int)d is >= 0 and < 7)
                    _weekdays[(int)d] = true;
            }
            if (s.StartTime is { } startTime)
                _anchor = _start.ToDateTime(startTime);
            if (_kind == ScheduleKind.EveryWeeks)
            {
                var first = _start;
                while (!_weekdays[(int)first.DayOfWeek])
                    first = first.AddDays(1);
                _firstMonday = MondayOf(first);
            }
            _dayOfMonth = s.DayOfMonth ?? 0;
        }

        /// <summary>Frühester Tag mit einem Termin (Startdatum der Arten mit Anker), sonst <see cref="DateOnly.MinValue"/>.</summary>
        public DateOnly FirstDay => _kind is ScheduleKind.EveryHours or ScheduleKind.EveryDays or ScheduleKind.EveryWeeks
            ? _start
            : DateOnly.MinValue;

        public static DayRule? For(AutoTaskSchedule s)
        {
            var times = (s.Times ?? []).Distinct().Order().ToArray();
            var anyDay = (s.Days ?? []).Any(d => (int)d is >= 0 and < 7);
            var complete = s.Kind switch
            {
                // Dieselben Bereiche wie Validate: Werte darüber (von Hand bearbeitete Datei) ergeben keine Termine statt einer Ausnahme.
                ScheduleKind.EveryHours => s.Interval is >= 1 and <= 24 && s.StartTime is not null,
                ScheduleKind.Daily => times.Length > 0,
                ScheduleKind.EveryDays => s.Interval is >= 1 and <= 365 && times.Length > 0,
                ScheduleKind.Weekdays => anyDay && times.Length > 0,
                ScheduleKind.EveryWeeks => s.Interval is >= 1 and <= 52 && anyDay && times.Length > 0,
                ScheduleKind.Monthly => s.DayOfMonth is >= 0 and <= 31 && times.Length > 0,
                _ => false,
            };
            return complete ? new DayRule(s, times) : null;
        }

        public IEnumerable<DateTime> On(DateOnly day)
        {
            switch (_kind)
            {
                case ScheduleKind.EveryHours:
                {
                    var dayStart = day.ToDateTime(TimeOnly.MinValue);
                    var dayEnd = dayStart.AddDays(1);
                    if (dayEnd <= _anchor)
                        yield break;
                    var step = TimeSpan.FromHours(_interval).Ticks;
                    var k = dayStart <= _anchor ? 0 : ((dayStart - _anchor).Ticks + step - 1) / step;
                    for (var t = _anchor.AddTicks(k * step); t < dayEnd; t = t.AddTicks(step))
                        yield return t;
                    yield break;
                }
                case ScheduleKind.Daily:
                    break;
                case ScheduleKind.EveryDays:
                {
                    var diff = day.DayNumber - _start.DayNumber;
                    if (diff < 0 || diff % _interval != 0)
                        yield break;
                    break;
                }
                case ScheduleKind.Weekdays:
                    if (!_weekdays[(int)day.DayOfWeek])
                        yield break;
                    break;
                case ScheduleKind.EveryWeeks:
                {
                    if (day < _start || !_weekdays[(int)day.DayOfWeek])
                        yield break;
                    var weeks = (MondayOf(day).DayNumber - _firstMonday.DayNumber) / 7;
                    if (weeks < 0 || weeks % _interval != 0)
                        yield break;
                    break;
                }
                case ScheduleKind.Monthly:
                {
                    var last = DateTime.DaysInMonth(day.Year, day.Month);
                    var target = _dayOfMonth == 0 ? last : Math.Min(_dayOfMonth, last);
                    if (day.Day != target)
                        yield break;
                    break;
                }
                default:
                    yield break;
            }
            foreach (var t in _times)
                yield return day.ToDateTime(t);
        }

        private static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Prüfung

    /// <summary><c>null</c> = gültig, sonst ein Satz in der Sprache des Prozesses (TaskCheckTexts; Bereiche, Pflichtfelder, volle Minuten, Mindestabstand).</summary>
    public string? Validate() => FormProblem() ?? CheckGap();

    /// <summary>Der Takt ist bis auf den Mindestabstand gültig, hat aber zwei Termine mit weniger als
    /// <see cref="MinGapMinutes"/> Minuten Abstand.</summary>
    internal bool IsTooFrequent() => FormProblem() is null && CheckGap() is not null;

    // Alles außer dem Mindestabstand: Bereiche, Pflichtfelder, volle Minuten, Cron-Ausdruck.
    private string? FormProblem()
    {
        var texts = TaskCheckTexts.Current;
        return Kind switch
        {
            ScheduleKind.EveryHours => Interval is < 1 or > 24 ? texts.EveryHoursRange
                : StartTime is not { } startTime ? texts.StartTimeMissing
                : !WholeMinute(startTime) ? texts.WholeMinute
                : null,
            ScheduleKind.Daily => CheckTimes(),
            ScheduleKind.EveryDays => Interval is < 2 or > 365 ? texts.EveryDaysRange
                : StartDate is null ? texts.StartDateMissing
                : CheckTimes(),
            ScheduleKind.Weekdays => CheckDays() ?? CheckTimes(),
            ScheduleKind.EveryWeeks => Interval is < 1 or > 52 ? texts.EveryWeeksRange
                : StartDate is null ? texts.StartDateMissing
                : CheckDays() ?? CheckTimes(),
            ScheduleKind.Monthly => DayOfMonth is not { } day ? texts.DayOfMonthMissing
                : day is < 0 or > 31 ? texts.DayOfMonthRange
                : CheckTimes(),
            ScheduleKind.Once => OnceAt is not { } once ? texts.OnceMissing
                : once.Ticks % TimeSpan.TicksPerMinute != 0 ? texts.WholeMinute
                : null,
            ScheduleKind.Cron => CheckCron(),
            ScheduleKind.Manual => null,
            _ => texts.UnknownKind,
        };
    }

    private static bool WholeMinute(TimeOnly time) => time.Ticks % TimeSpan.TicksPerMinute == 0;

    private string? CheckTimes()
    {
        if (Times is not { Count: > 0 })
            return TaskCheckTexts.Current.TimeMissing;
        return Times.All(WholeMinute) ? null : TaskCheckTexts.Current.WholeMinute;
    }

    private string? CheckDays()
    {
        if (Days is not { Count: > 0 })
            return TaskCheckTexts.Current.NoWeekday;
        return Days.All(d => (int)d is >= 0 and < 7) ? null : TaskCheckTexts.Current.UnknownWeekday;
    }

    private string? CheckCron()
    {
        if (string.IsNullOrWhiteSpace(Cron))
            return TaskCheckTexts.Current.CronMissing;
        if (!CronExpression.TryParse(Cron, out var cron, out var error))
            return error;
        // Ein Termin innerhalb von 366 Tagen ab dem festen Montag (2024 ist ein Schaltjahr: „0 0 29 2 *“ gilt).
        var from = ReferenceMonday.ToDateTime(TimeOnly.MinValue).AddMinutes(-1);
        return cron.NextLocal(from) is { } first && first < from.AddMinutes(1).AddDays(366)
            ? null
            : TaskCheckTexts.Current.CronNever;
    }

    private string? CheckGap()
    {
        switch (Kind)
        {
            case ScheduleKind.Daily or ScheduleKind.EveryDays or ScheduleKind.Weekdays or ScheduleKind.EveryWeeks or ScheduleKind.Monthly:
            {
                var day = (Times ?? []).Order().Select(t => ReferenceMonday.ToDateTime(t));
                if (GapProblem(day) is { } problem)
                    return problem;
                break;
            }
            case ScheduleKind.Cron when CronExpression.TryParse(Cron!, out var cron, out _):
            {
                var day = cron.HourValues.SelectMany(h => cron.MinuteValues.Select(m => ReferenceMonday.ToDateTime(new TimeOnly(h, m))));
                if (GapProblem(day) is { } problem)
                    return problem;
                break;
            }
            default:
                return null;
        }
        return GapProblem(TestWeek());
    }

    // Termine (Wanduhrzeit) in den 8 Tagen ab dem festen Montag; Anker der Arten mit Startdatum auf diesen Montag gelegt.
    private IEnumerable<DateTime> TestWeek()
    {
        var end = ReferenceMonday.AddDays(8).ToDateTime(TimeOnly.MinValue);
        if (Kind == ScheduleKind.Cron)
        {
            if (!CronExpression.TryParse(Cron!, out var cron, out _))
                yield break;
            var cursor = ReferenceMonday.ToDateTime(TimeOnly.MinValue).AddMinutes(-1);
            while (cron.NextLocal(cursor) is { } next && next < end)
            {
                yield return next;
                cursor = next;
            }
            yield break;
        }
        var rule = DayRule.For(this with { StartDate = ReferenceMonday });
        if (rule is null)
            yield break;
        for (var i = 0; i < 8; i++)
        {
            foreach (var t in rule.On(ReferenceMonday.AddDays(i)))
                yield return t;
        }
    }

    private static string? GapProblem(IEnumerable<DateTime> ascending)
    {
        DateTime? previous = null;
        foreach (var t in ascending)
        {
            if (previous is { } p && t - p < TimeSpan.FromMinutes(MinGapMinutes))
                return TaskCheckTexts.Current.GapTooSmall(p, t);
            previous = t;
        }
        return null;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Beschreibung

    /// <summary>Kurzer Satz zum Takt in der Sprache des Prozesses („alle 4 Stunden ab 08:00“, „Mo–Fr um 08:00“, „nur von Hand“ …;
    /// Wörter und Bausteine aus <see cref="TaskTexts"/>, Ablauf und Reihenfolge der Uhrzeiten hier).</summary>
    public string Describe()
    {
        var t = TaskTexts.Current;
        var times = t.TimesSuffix((Times ?? []).Distinct().Order().ToList());
        var start = StartDate is { } d ? t.StartSuffix(d) : "";
        return Kind switch
        {
            ScheduleKind.EveryHours => (Interval == 1 ? t.EveryHour : t.EveryHours(Interval))
                + (StartTime is { } st ? t.HourStartSuffix(st) : "")
                // Geht 24 nicht durch n auf, hängt die Lage vom Startdatum ab.
                + (Interval >= 1 && 24 % Interval != 0 && StartDate is { } sd ? t.HourDaySuffix(sd) : ""),
            ScheduleKind.Daily => t.Daily + times,
            ScheduleKind.EveryDays => t.EveryDays(Interval) + times + start,
            ScheduleKind.Weekdays => DescribeDays(t) + times,
            ScheduleKind.EveryWeeks => (Interval == 1 ? t.EveryWeek : t.EveryWeeks(Interval)) + DescribeDays(t) + times + start,
            ScheduleKind.Monthly => DayOfMonth switch
            {
                0 => t.MonthlyLastDay,
                { } day => t.MonthlyOn(day),
                null => t.Monthly,
            } + times,
            ScheduleKind.Once => OnceAt is { } once ? t.OnceAt(once) : t.Once,
            ScheduleKind.Cron => t.Cron(Cron?.Trim()),
            ScheduleKind.Manual => t.Manual,
            _ => t.UnknownSchedule,
        };
    }

    // „Mo–Fr“, „Mo, Mi, Fr“: Montag zuerst, drei und mehr aufeinanderfolgende Tage als Bereich.
    private string DescribeDays(TaskTexts t)
    {
        var names = t.WeekdaysShort;
        var chosen = WeekOrder.Select(d => Days?.Contains(d) == true).ToArray();
        var parts = new List<string>();
        for (var i = 0; i < chosen.Length;)
        {
            if (!chosen[i])
            {
                i++;
                continue;
            }
            var j = i;
            while (j + 1 < chosen.Length && chosen[j + 1])
                j++;
            if (j - i >= 2)
                parts.Add(t.DayRange(names[i], names[j]));
            else
            {
                for (var k = i; k <= j; k++)
                    parts.Add(names[k]);
            }
            i = j + 1;
        }
        return string.Join(", ", parts);
    }
    // ---------------------------------------------------------------------------------------------------------------
    // Aus einem Cron-Ausdruck

    /// <summary>Takt zu einem Cron-Ausdruck: eine einfache Art, wenn sie genau dieselben Termine hat, sonst Cron mit dem
    /// Text (Regeln im Kopf der Datei).</summary>
    public static AutoTaskSchedule FromCron(string cron)
    {
        var text = (cron ?? "").Trim();
        var asCron = new AutoTaskSchedule(ScheduleKind.Cron, Cron: text);
        if (!CronExpression.TryParse(text, out var parsed, out _))
            return asCron;
        var f = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (!Plain(f[0], out var minute) || f[3] != "*")
            return asCron;

        if (f[2] == "*" && f[4] == "*" && HourStep(f[1], out var first, out var step) && 24 % step == 0 && first < step)
            return new AutoTaskSchedule(ScheduleKind.EveryHours, step, StartTime: new TimeOnly(first, minute));

        if (!Plain(f[1], out var hour))
            return asCron;
        TimeOnly[] times = [new TimeOnly(hour, minute)];
        if (f[2] == "*" && f[4] == "*")
            return new AutoTaskSchedule(ScheduleKind.Daily, Times: times);
        if (f[2] == "*" && f[4][0] != '*')
        {
            var chosen = parsed.WeekdayValues.ToHashSet();
            var days = WeekOrder.Where(chosen.Contains).ToArray();
            return days.Length == 7
                ? new AutoTaskSchedule(ScheduleKind.Daily, Times: times)
                : new AutoTaskSchedule(ScheduleKind.Weekdays, Times: times, Days: days);
        }
        if (f[4] == "*" && Plain(f[2], out var dayOfMonth) && dayOfMonth <= 28)
            return new AutoTaskSchedule(ScheduleKind.Monthly, Times: times, DayOfMonth: dayOfMonth);
        return asCron;
    }

    // Eine einfache Zahl (nur Ziffern); den Bereich hat CronExpression schon geprüft.
    private static bool Plain(string field, out int value)
    {
        value = 0;
        return field.Length > 0 && field.All(char.IsAsciiDigit)
            && int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    // „*/n“ (ab 0) oder „a-23/n“ (ab a).
    private static bool HourStep(string field, out int first, out int step)
    {
        first = 0;
        step = 0;
        var slash = field.IndexOf('/');
        if (slash < 0 || !Plain(field[(slash + 1)..], out step) || step < 1)
            return false;
        var range = field[..slash];
        if (range == "*")
            return true;
        var dash = range.IndexOf('-');
        return dash > 0 && range[(dash + 1)..] == "23" && Plain(range[..dash], out first);
    }
}
