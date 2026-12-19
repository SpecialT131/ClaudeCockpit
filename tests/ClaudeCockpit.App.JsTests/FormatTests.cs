// FormatTests.cs – Tests für format.js (gemeinsame Formathilfen der Seiten)
// Stand: 2026-12-18
namespace ClaudeCockpit.App.JsTests;

public sealed class FormatTests
{
    private const string De = "?lang=de&dec=%2C&grp=.&dord=dmy&dsep=.&dpad=1&mpad=1&y4=1&clock=24&hpad=1&am=&pm=";
    private const string EnUs = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";
    private const string FrFr = "?lang=en&dec=%2C&grp=%E2%80%AF&dord=dmy&dsep=%2F&dpad=1&mpad=1&y4=1&clock=24&hpad=1&am=&pm=";
    private const string SvSe = "?lang=en&dec=%2C&grp=%C2%A0&dord=ymd&dsep=-&dpad=1&mpad=1&y4=1&clock=24&hpad=1&am=&pm=";

    private static JsModule Mod(string q) => JsModule.LoadWithQuery(q, "format.js");

    [Fact]
    public void formatDecimal_de() => Mod(De).Check("""
        eq(formatDecimal(2.5, 1), '2,5', 'eine Stelle');
        eq(formatDecimal(2, 2), '2,00', 'zwei Stellen');
        eq(formatDecimal(0.25), '0,25', 'ohne Stellenzahl wie String()');
        """);

    [Fact]
    public void formatDecimal_en_US() => Mod(EnUs).Check("eq(formatDecimal(2.5, 1), '2.5', 'Punkt');");

    [Fact]
    public void formatDecimal_fr_FR() => Mod(FrFr).Check("eq(formatDecimal(2.5, 1), '2,5', 'Komma');");

    [Fact]
    public void formatInteger_mit_Gruppierung()
    {
        Mod(De).Check("eq(formatInteger(12345), '12.345', 'de'); eq(formatInteger(999), '999', 'klein'); eq(formatInteger(-1234567), '-1.234.567', 'negativ'); eq(formatInteger(1000), '1.000', 'tausend');");
        Mod(EnUs).Check("eq(formatInteger(12345), '12,345', 'en');");
        Mod(FrFr).Check("eq(formatInteger(12345), '12\u202f345', 'fr');");
    }

    [Fact]
    public void formatDate_und_formatDayMonth()
    {
        const string js = "const d = new Date(2026, 11, 4, 9, 5); return [formatDate(d), formatDayMonth(d)];";
        Mod(De).Check($"eq((() => {{ {js} }})(), ['04.12.2026', '04.12.'], 'de');");
        Mod(EnUs).Check($"eq((() => {{ {js} }})(), ['12/4/2026', '12/4'], 'en-US');");
        Mod(SvSe).Check($"eq((() => {{ {js} }})(), ['2026-12-04', '12-04'], 'sv-SE');");
    }

    [Fact]
    public void formatTime_12h_Mitternacht_und_Mittag()
    {
        Mod(EnUs).Check("""
            eq(formatTime(new Date(2026, 11, 4, 0, 5)), '12:05 AM', 'Mitternacht');
            eq(formatTime(new Date(2026, 11, 4, 12, 0)), '12:00 PM', 'Mittag');
            eq(formatTime(new Date(2026, 11, 4, 9, 5)), '9:05 AM', 'Vormittag');
            eq(formatTime(new Date(2026, 11, 4, 23, 59)), '11:59 PM', 'Nacht');
            """);
        Mod(De).Check("eq(formatTime(new Date(2026, 11, 4, 9, 5)), '09:05', 'de');");
    }

    [Fact]
    public void formatTime_24h_folgt_hourPad()
    {
        // Region mit „H:mm“ (24 h ohne führende Null, z. B. es-ES) – wie C# mit UiText.FormatCulture.
        const string H24NoPad = "?lang=en&dec=%2C&grp=.&dord=dmy&dsep=%2F&dpad=1&mpad=1&y4=1&clock=24&hpad=0&am=&pm=";
        Mod(H24NoPad).Check("""
            eq(formatTime(new Date(2026, 11, 4, 9, 5)), '9:05', 'Vormittag');
            eq(formatTime(new Date(2026, 11, 4, 0, 5)), '0:05', 'Mitternacht');
            eq(formatTime(new Date(2026, 11, 4, 23, 59)), '23:59', 'Abend');
            """);
        Mod(De).Check("eq(formatTime(new Date(2026, 11, 4, 0, 5)), '00:05', 'de Mitternacht');");
    }

    [Fact]
    public void weekday_de_und_en()
    {
        // 2026-12-04 ist ein Freitag.
        Mod(De).Check("const d = new Date(2026, 11, 4); eq([weekdayShort(d), weekdayLong(d)], ['Fr', 'Freitag'], 'de');");
        Mod(EnUs).Check("const d = new Date(2026, 11, 4); eq([weekdayShort(d), weekdayLong(d)], ['Fri', 'Friday'], 'en');");
    }

    [Fact]
    public void weekdayOf_nach_Tagesnummer_de_und_en()
    {
        // 0 = Sonntag … 6 = Samstag (wie Date.getDay).
        Mod(De).Check("""
            const days = [0, 1, 2, 3, 4, 5, 6];
            eq(days.map(weekdayShortOf), ['So', 'Mo', 'Di', 'Mi', 'Do', 'Fr', 'Sa'], 'de kurz');
            eq(days.map(weekdayLongOf), ['Sonntag', 'Montag', 'Dienstag', 'Mittwoch', 'Donnerstag', 'Freitag', 'Samstag'], 'de lang');
            """);
        Mod(EnUs).Check("""
            const days = [0, 1, 2, 3, 4, 5, 6];
            eq(days.map(weekdayShortOf), ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'], 'en kurz');
            eq(days.map(weekdayLongOf), ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'], 'en lang');
            const d = new Date(2026, 11, 4);
            eq([weekdayShort(d), weekdayLong(d)], [weekdayShortOf(5), weekdayLongOf(5)], 'Date-Fassung gleich');
            """);
    }

    [Fact]
    public void plural_eins_und_viele() => Mod(De).Check("eq([plural(1, 'a', 'b'), plural(0, 'a', 'b'), plural(2, 'a', 'b')], ['a', 'b', 'b'], 'plural');");
}
