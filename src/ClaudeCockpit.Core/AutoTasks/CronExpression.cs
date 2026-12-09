// CronExpression.cs – Cron-Ausdruck mit fünf Feldern: zerlegen, prüfen und den nächsten Termin in Wanduhrzeit finden
// Stand: 2026-11-17
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace ClaudeCockpit.Core.AutoTasks;

public sealed class CronExpression
{
    /// <summary>Tage, die <see cref="NextLocal"/> höchstens nach dem Tag des Suchbeginns durchsucht.</summary>
    public const int SearchDays = 366;

    private readonly bool[] _minutes;   // 0–59
    private readonly bool[] _hours;     // 0–23
    private readonly bool[] _days;      // 1–31 (Index 0 unbenutzt)
    private readonly bool[] _months;    // 1–12 (Index 0 unbenutzt)
    private readonly bool[] _weekdays;  // 0–6, Sonntag = 0 (7 ist zu 0 gefaltet)
    private readonly bool _dayStar;     // Feld „Tag im Monat“ beginnt mit „*“
    private readonly bool _weekdayStar; // Feld „Wochentag“ beginnt mit „*“

    private CronExpression(string text, bool[] minutes, bool[] hours, bool[] days, bool[] months, bool[] weekdays,
        bool dayStar, bool weekdayStar)
    {
        Text = text;
        _minutes = minutes;
        _hours = hours;
        _days = days;
        _months = months;
        _weekdays = weekdays;
        _dayStar = dayStar;
        _weekdayStar = weekdayStar;
    }

    /// <summary>Der Ausdruck ohne Leerraum am Anfang und Ende.</summary>
    public string Text { get; }

    public override string ToString() => Text;

    /// <summary>Minuten des Ausdrucks, aufsteigend.</summary>
    internal IEnumerable<int> MinuteValues => Indices(_minutes);

    /// <summary>Stunden des Ausdrucks, aufsteigend.</summary>
    internal IEnumerable<int> HourValues => Indices(_hours);

    /// <summary>Wochentage des Feldes „Wochentag“ (Sonntag = 0 zuerst).</summary>
    internal IEnumerable<DayOfWeek> WeekdayValues => Indices(_weekdays).Select(i => (DayOfWeek)i);

    /// <summary>Zerlegt und prüft <paramref name="text"/>; bei Fehler ist <paramref name="error"/> ein deutscher Satz,
    /// der das Feld nennt.</summary>
    public static bool TryParse(string text, [NotNullWhen(true)] out CronExpression? cron, [NotNullWhen(false)] out string? error)
    {
        cron = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Der Cron-Ausdruck ist leer.";
            return false;
        }

        var fields = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5)
        {
            error = "Ein Cron-Ausdruck hat genau 5 Felder (Minute, Stunde, Tag im Monat, Monat, Wochentag), "
                + $"dieser hat {fields.Length}.";
            return false;
        }

        var minutes = new bool[60];
        var hours = new bool[24];
        var days = new bool[32];
        var months = new bool[13];
        var weekdays = new bool[8];
        error = ParseField(fields[0], "Minute", 0, 59, minutes)
            ?? ParseField(fields[1], "Stunde", 0, 23, hours)
            ?? ParseField(fields[2], "Tag im Monat", 1, 31, days)
            ?? ParseField(fields[3], "Monat", 1, 12, months)
            ?? ParseField(fields[4], "Wochentag", 0, 7, weekdays);
        if (error is not null)
            return false;

        var folded = new bool[7];
        for (var i = 0; i < 7; i++)
            folded[i] = weekdays[i];
        folded[0] |= weekdays[7];

        cron = new CronExpression(text.Trim(), minutes, hours, days, months, folded,
            dayStar: fields[2][0] == '*', weekdayStar: fields[4][0] == '*');
        return true;
    }

    /// <summary>Erste passende volle Minute echt nach <paramref name="localAfter"/> (Wanduhrzeit, Kind wird
    /// übergangen); <c>null</c>, wenn in <see cref="SearchDays"/> Tagen keine passt.</summary>
    public DateTime? NextLocal(DateTime localAfter)
    {
        var minute = new DateTime(localAfter.Year, localAfter.Month, localAfter.Day, localAfter.Hour, localAfter.Minute, 0,
            DateTimeKind.Unspecified);
        if (minute >= DateTime.MaxValue.AddMinutes(-1))
            return null;
        var start = minute.AddMinutes(1);

        var day = start.Date;
        for (var i = 0; i <= SearchDays; i++)
        {
            if (_months[day.Month] && DayMatches(day))
            {
                var first = day == start.Date;
                for (var h = first ? start.Hour : 0; h < 24; h++)
                {
                    if (!_hours[h])
                        continue;
                    for (var m = first && h == start.Hour ? start.Minute : 0; m < 60; m++)
                    {
                        if (_minutes[m])
                            return day.AddHours(h).AddMinutes(m);
                    }
                }
            }
            if (day == DateTime.MaxValue.Date)
                break;
            day = day.AddDays(1);
        }
        return null;
    }

    private bool DayMatches(DateTime day)
    {
        var dayOk = _days[day.Day];
        var weekdayOk = _weekdays[(int)day.DayOfWeek];
        return _dayStar || _weekdayStar ? dayOk && weekdayOk : dayOk || weekdayOk;
    }

    private static string? ParseField(string text, string name, int min, int max, bool[] set)
    {
        foreach (var item in text.Split(','))
        {
            if (item.Length == 0)
                return $"Feld „{name}“: leerer Eintrag in „{text}“.";

            var slash = item.IndexOf('/');
            var rangeText = slash < 0 ? item : item[..slash];
            int low, high;
            if (rangeText == "*")
            {
                low = min;
                high = max;
            }
            else
            {
                var dash = rangeText.IndexOf('-');
                if (dash < 0)
                {
                    var single = Number(rangeText, name, min, max, out low);
                    if (single is not null)
                        return single;
                    high = low;
                    if (slash >= 0)
                        return $"Feld „{name}“: Ein Schritt braucht „*“ oder einen Bereich davor („{item}“).";
                }
                else
                {
                    var from = Number(rangeText[..dash], name, min, max, out low);
                    if (from is not null)
                        return from;
                    var to = Number(rangeText[(dash + 1)..], name, min, max, out high);
                    if (to is not null)
                        return to;
                    if (low > high)
                        return $"Feld „{name}“: Der Bereich „{rangeText}“ läuft rückwärts.";
                }
            }

            var step = 1;
            if (slash >= 0)
            {
                var stepText = item[(slash + 1)..];
                var widest = max - min + 1;
                if (!TryDigits(stepText, out step) || step < 1 || step > widest)
                    return $"Feld „{name}“: Der Schritt „{stepText}“ muss eine Zahl von 1 bis {widest} sein.";
            }

            for (var v = low; v <= high; v += step)
                set[v] = true;
        }
        return null;
    }

    private static string? Number(string text, string name, int min, int max, out int value)
    {
        value = 0;
        if (text.Length == 0)
            return $"Feld „{name}“: Es fehlt eine Zahl.";
        if (!TryDigits(text, out value))
        {
            return text.Any(char.IsLetter)
                ? $"Feld „{name}“: Namen wie „{text}“ sind nicht erlaubt, nur Zahlen."
                : $"Feld „{name}“: „{text}“ ist keine Zahl.";
        }
        if (value < min || value > max)
            return $"Feld „{name}“: {text} liegt außerhalb von {min} bis {max}.";
        return null;
    }

    // Nur die Ziffern 0–9; zu lange Zahlen gelten als „außerhalb“ (int.MaxValue), nie als Überlauf.
    private static bool TryDigits(string text, out int value)
    {
        value = 0;
        if (text.Length == 0 || !text.All(char.IsAsciiDigit))
            return false;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value))
            value = int.MaxValue;
        return true;
    }

    private static IEnumerable<int> Indices(bool[] set)
    {
        for (var i = 0; i < set.Length; i++)
        {
            if (set[i])
                yield return i;
        }
    }
}
