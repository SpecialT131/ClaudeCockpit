// CronExpressionTests.cs – Cron-Ausdrücke mit fünf Feldern: Zerlegen, Prüfen und nächster Termin (CronExpression)
// Zweck: Stern und Schritte, Bereich mit Schritt, Wochentag 7 = Sonntag, Tag im Monat und
//        Wochentag gelten „oder“ (beginnt eines der Felder mit „*“, gilt „und“ wie bei Vixie-Cron), Fehler nennen das
//        Feld, keine Namen und Kürzel, Suche höchstens 366 Tage. Feste Wanduhrzeiten ohne Zone, keine Uhr.
// Stand: 2026-11-17
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class CronExpressionTests
{
    private static CronExpression Parse(string text)
    {
        Assert.True(CronExpression.TryParse(text, out var cron, out var error), error);
        Assert.Null(error);
        Assert.NotNull(cron);
        return cron;
    }

    private static string Error(string text)
    {
        Assert.False(CronExpression.TryParse(text, out var cron, out var error));
        Assert.Null(cron);
        Assert.NotNull(error);
        return error;
    }

    private static DateTime L(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);

    private static List<DateTime> Following(CronExpression cron, DateTime after, int count)
    {
        var result = new List<DateTime>();
        var cursor = after;
        for (var i = 0; i < count; i++)
        {
            var next = cron.NextLocal(cursor);
            Assert.NotNull(next);
            result.Add(next.Value);
            cursor = next.Value;
        }
        return result;
    }

    [Fact]
    public void Stern_und_Schritte()
    {
        var cron = Parse("*/15 * * * *");
        Assert.Equal(L(2026, 11, 17, 10, 15), cron.NextLocal(L(2026, 11, 17, 10, 7)));
        Assert.Equal(L(2026, 11, 17, 10, 30), cron.NextLocal(L(2026, 11, 17, 10, 15)));          // echt danach
        Assert.Equal(L(2026, 11, 17, 11, 0), cron.NextLocal(L(2026, 11, 17, 10, 59)));
        Assert.Equal(L(2026, 11, 18, 0, 0), cron.NextLocal(L(2026, 11, 17, 23, 45)));
        Assert.Equal(L(2026, 11, 17, 10, 15), cron.NextLocal(new DateTime(2026, 11, 17, 10, 14, 59)));   // Sekunden zählen nicht
        Assert.Equal("*/15 * * * *", cron.Text);
    }

    [Fact]
    public void Bereich_mit_Schritt()
    {
        var cron = Parse("0 8-20/4 * * *");
        Assert.Equal(
            [L(2026, 11, 17, 8, 0), L(2026, 11, 17, 12, 0), L(2026, 11, 17, 16, 0), L(2026, 11, 17, 20, 0), L(2026, 11, 18, 8, 0)],
            Following(cron, L(2026, 11, 17, 7, 0), 5));
    }

    [Fact]
    public void Wochentag_sieben_ist_Sonntag()
    {
        // 17.11.2026 ist ein Dienstag, 22.11.2026 ein Sonntag.
        Assert.Equal(L(2026, 11, 22, 9, 0), Parse("0 9 * * 7").NextLocal(L(2026, 11, 17, 10, 0)));
        Assert.Equal(L(2026, 11, 22, 9, 0), Parse("0 9 * * 0").NextLocal(L(2026, 11, 17, 10, 0)));
        Assert.Equal(
            [L(2026, 11, 20, 9, 0), L(2026, 11, 21, 9, 0), L(2026, 11, 22, 9, 0), L(2026, 11, 27, 9, 0)],
            Following(Parse("0 9 * * 5-7"), L(2026, 11, 17, 10, 0), 4));
    }

    [Fact]
    public void Tag_und_Wochentag_gelten_oder()
    {
        // Beide eingeschränkt: am 1. oder montags (23.11., 30.11. Montag; 1.12. Dienstag; 7.12. Montag).
        Assert.Equal(
            [L(2026, 11, 23, 9, 0), L(2026, 11, 30, 9, 0), L(2026, 12, 1, 9, 0), L(2026, 12, 7, 9, 0)],
            Following(Parse("0 9 1 * 1"), L(2026, 11, 17, 10, 0), 4));

        // Nur eines eingeschränkt: dann gilt nur dieses.
        Assert.Equal(
            [L(2026, 11, 23, 9, 0), L(2026, 11, 30, 9, 0), L(2026, 12, 7, 9, 0)],
            Following(Parse("0 9 * * 1"), L(2026, 11, 17, 10, 0), 3));
        Assert.Equal(
            [L(2026, 12, 1, 9, 0), L(2027, 1, 1, 9, 0)],
            Following(Parse("0 9 1 * *"), L(2026, 11, 17, 10, 0), 2));

        // Wie Vixie-Cron: Ein Feld, das mit „*“ beginnt, zählt als nicht eingeschränkt, auch mit Schritt – dann „und“:
        // Tage 1, 11, 21, 31, die ein Montag sind (21.11.2026 Samstag, 1.12. Dienstag, 11.12. Freitag, 21.12. Montag).
        Assert.Equal(L(2026, 12, 21, 9, 0), Parse("0 9 */10 * 1").NextLocal(L(2026, 11, 17, 10, 0)));
    }

    [Fact]
    public void Ungueltig_meldet_Feld()
    {
        Assert.Contains("Minute", Error("61 * * * *"));
        Assert.Contains("Stunde", Error("0 24 * * *"));
        Assert.Contains("Tag im Monat", Error("0 0 0 * *"));
        Assert.Contains("Tag im Monat", Error("0 0 5-1 * *"));     // Bereich rückwärts
        Assert.Contains("Feld „Monat“", Error("0 0 * 13 *"));
        Assert.Contains("Wochentag", Error("0 0 * * 8"));
        Assert.Contains("Minute", Error("*/0 * * * *"));          // Schritt 0
        Assert.Contains("Minute", Error("5/15 * * * *"));         // Schritt nur nach „*“ oder einem Bereich
        Assert.Contains("Stunde", Error("0 1,,2 * * *"));         // leerer Eintrag
        Assert.Contains("Stunde", Error("0 -1 * * *"));
    }

    [Fact]
    public void Namen_sind_nicht_erlaubt()
    {
        Assert.False(CronExpression.TryParse("0 9 * * MON", out _, out var error));
        Assert.Contains("Wochentag", error);
        Assert.Contains("Feld „Monat“", Error("0 9 * JAN *"));
        Error("@daily");
        Error("0 9 ? * *");
        Error("0 9 L * *");
    }

    [Fact]
    public void Leer_und_falsche_Feldzahl_sind_ungueltig()
    {
        Error("");
        Error("   ");
        Error("0 9 * *");
        Error("0 9 * * * *");
        // Leerraum zwischen den Feldern ist beliebig.
        Assert.Equal(L(2026, 11, 18, 9, 0), Parse("  0\t9  *  * * ").NextLocal(L(2026, 11, 17, 10, 0)));
    }

    [Fact]
    public void Suche_endet_nach_einem_Jahr()
    {
        Assert.Null(Parse("0 0 30 2 *").NextLocal(L(2026, 11, 17, 10, 0)));      // 30. Februar gibt es nie
        // Genau 366 Tage danach liegt noch in der Suche (2028 ist ein Schaltjahr).
        Assert.Equal(L(2029, 1, 1, 0, 0), Parse("0 0 1 1 *").NextLocal(L(2028, 1, 1, 0, 0)));
    }
}
