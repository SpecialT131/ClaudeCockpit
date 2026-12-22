// CentralStateThrottleTests.cs – Drossel der Zentrale für central-state, den Lesestand und central-quota.json
// Stand: 2026-12-22
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralStateThrottleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static CentralReading Reading(int? percent) => new(0, 1, percent);

    private static StatusQuota Quota(int percent, double atSeconds, DateTimeOffset? resetsAt = null) =>
        new([new StatusQuotaWindow("five_hour", percent, resetsAt)], T0.AddSeconds(atSeconds));

    [Fact]
    public void Stand_hoechstens_einmal_je_Sekunde_der_letzte_gewinnt()
    {
        var throttle = new CentralStateThrottle();

        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(0), minimized: false));
        throttle.StateSent(S(0), null);
        Assert.Equal(CentralSendStep.Later(S(0.7)), throttle.OfferState(S(0.3), minimized: false));
        Assert.Equal(CentralSendStep.Later(S(0.1)), throttle.OfferState(S(0.9), minimized: false));
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(1), minimized: false));
        throttle.StateSent(S(1), null);

        // Neue Seite: der erste Stand sofort.
        throttle.Reset();
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(1.2), minimized: false));
    }

    [Fact]
    public void Minimiert_nichts_senden_veraltet_merken_beim_Wiederherstellen_einmal()
    {
        var throttle = new CentralStateThrottle();
        throttle.StateSent(S(0), null);

        Assert.False(throttle.Stale);
        Assert.Equal(CentralSendStep.Hold, throttle.OfferState(S(5), minimized: true));
        Assert.Equal(CentralSendStep.Hold, throttle.OfferReading(S(6), Reading(10), minimized: true));
        Assert.True(throttle.Stale);

        // Wiederhergestellt: der ganze Stand einmal (er trägt auch den Lesestand), danach ist nichts mehr veraltet.
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(7), minimized: false));
        throttle.StateSent(S(7), Reading(10));
        Assert.False(throttle.Stale);
        Assert.Equal(CentralSendStep.Hold, throttle.OfferReading(S(7.5), Reading(10), minimized: false));   // schon gesendet
    }

    private static CentralRowView Row(string id, string state, string? waitingFor = null, string? title = "Titel",
                                      DateTimeOffset? last = null) =>
        new(new CentralSessionRow(id, CentralSource.Cockpit, @"C:\proj", "C--proj", title, state, waitingFor, last ?? T0, 4711, 0x1A2B,
                                  null, "Opus 5.5", "high", null, null), OpenKind.InCockpit);

    [Fact]
    public void Zustandswechsel_an_der_Sekunde_vorbei_hoechstens_alle_250_ms()
    {
        // Ändert sich state oder waitingFor einer Zeile, geht der Stand an der vordersten
        // Flanke hinaus, höchstens alle 250 ms; alles andere bleibt bei einer Sekunde.
        var throttle = new CentralStateThrottle();
        var idle = CentralStateThrottle.StateKey([Row("a", "idle")]);
        var working = CentralStateThrottle.StateKey([Row("a", "working")]);
        var waiting = CentralStateThrottle.StateKey([Row("a", "waiting", "permission")]);

        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(0), minimized: false, idle));
        throttle.StateSent(S(0), null, idle);
        Assert.Equal(CentralSendStep.Later(S(0.7)), throttle.OfferState(S(0.3), minimized: false, idle));   // nur andere Felder
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(0.3), minimized: false, working));          // Zustand: sofort
        throttle.StateSent(S(0.3), null, working);
        Assert.Equal(CentralSendStep.Later(S(0.15)), throttle.OfferState(S(0.4), minimized: false, waiting)); // erst 250 ms um
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(0.55), minimized: false, waiting));
        throttle.StateSent(S(0.55), null, waiting);
        Assert.Equal(CentralSendStep.Later(S(0.95)), throttle.OfferState(S(0.6), minimized: false, waiting)); // gleich: 1 s

        // Minimiert gilt weiter nur „veraltet“, auch bei einem Zustandswechsel.
        Assert.Equal(CentralSendStep.Hold, throttle.OfferState(S(0.9), minimized: true, idle));
        Assert.True(throttle.Stale);

        // Ohne Schlüssel (andere Aufrufer) wie bisher; Reset vergisst den gesendeten Schlüssel.
        Assert.Equal(CentralSendStep.Later(S(0.65)), throttle.OfferState(S(0.9), minimized: false));
        throttle.Reset();
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(0.95), minimized: false, idle));
    }

    [Fact]
    public void Aus_und_Einblenden_geht_wie_ein_Zustandswechsel()
    {
        var t = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
        var rows = CentralStateThrottle.StateKey([Row("a", "working")]);
        var none = CentralStateThrottle.WithHidden(rows, []);
        var one = CentralStateThrottle.WithHidden(rows, [new HiddenProject(@"C:\a", t)]);
        Assert.NotEqual(none, one);
        Assert.NotEqual(one, CentralStateThrottle.WithHidden(rows, [new HiddenProject(@"C:\a", t.AddMilliseconds(1))]));
        Assert.Equal(one, CentralStateThrottle.WithHidden(rows, [new HiddenProject(@"C:\a", t)]));

        var throttle = new CentralStateThrottle();
        var now = TimeSpan.FromSeconds(10);
        throttle.StateSent(now, null, none);
        Assert.Equal(CentralSend.Later, throttle.OfferState(now + TimeSpan.FromMilliseconds(400), minimized: false, none).Kind);
        Assert.Equal(CentralSend.Now, throttle.OfferState(now + TimeSpan.FromMilliseconds(400), minimized: false, one).Kind);
    }

    [Fact]
    public void Ordnerwechsel_der_Auswahl_geht_wie_ein_Zustandswechsel_R8_5()
    {
        // Wechselt der Ordner der Auswahl im Host, kommen lost, ready und git
        // sofort; central-state mit dem neuen Ordner darf dann nicht bis zur Sekunde warten (die Seite zeigte so lange git des
        // neuen Ordners unter dem alten Kopf). Der Ordner gehört zum Schlüssel; derselbe Ordner ändert nichts.
        var rows = CentralStateThrottle.StateKey([Row("a", "working")]);
        var inA = CentralStateThrottle.WithFolder(rows, @"C:\a");
        var inB = CentralStateThrottle.WithFolder(rows, @"C:\b");
        var none = CentralStateThrottle.WithFolder(rows, null);
        Assert.NotEqual(inA, inB);
        Assert.NotEqual(none, inA);
        Assert.Equal(inA, CentralStateThrottle.WithFolder(rows, @"C:\a"));
        Assert.NotEqual(rows, none);   // nie verwechselbar mit dem Schlüssel ohne Ordner
        // Trennzeichen im Ordner verwischen nichts (Länge vorweg wie bei den Zeilen).
        Assert.NotEqual(CentralStateThrottle.WithFolder(CentralStateThrottle.StateKey([]), "x;1:y"),
                        CentralStateThrottle.WithFolder(CentralStateThrottle.StateKey([]), "x"));

        var throttle = new CentralStateThrottle();
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(0), minimized: false, inA));
        throttle.StateSent(S(0), null, inA);
        Assert.Equal(CentralSendStep.Later(S(0.7)), throttle.OfferState(S(0.3), minimized: false, inA));     // gleich: 1 s
        Assert.Equal(CentralSendStep.Later(S(0.15)), throttle.OfferState(S(0.1), minimized: false, inB));    // neu: 250 ms
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(0.3), minimized: false, inB));
        throttle.StateSent(S(0.3), null, inB);
        Assert.Equal(CentralSendStep.Now, throttle.OfferState(S(0.6), minimized: false, none));              // Ordner weg
        Assert.Equal(CentralSendStep.Hold, throttle.OfferState(S(0.6), minimized: true, inA));               // minimiert wie bisher
    }

    [Fact]
    public void Schluessel_nur_aus_Kennung_Zustand_und_Wartegrund()
    {
        var a = CentralStateThrottle.StateKey([Row("a", "working"), Row("b", "waiting", "permission")]);
        // Reihenfolge, Titel und Zeit zählen nicht.
        Assert.Equal(a, CentralStateThrottle.StateKey([Row("b", "waiting", "permission", title: "neu"), Row("a", "working", last: T0.AddMinutes(1))]));
        Assert.NotEqual(a, CentralStateThrottle.StateKey([Row("a", "done"), Row("b", "waiting", "permission")]));
        Assert.NotEqual(a, CentralStateThrottle.StateKey([Row("a", "working"), Row("b", "waiting", "question")]));
        Assert.NotEqual(a, CentralStateThrottle.StateKey([Row("a", "working")]));                            // Zeile weg
        Assert.NotEqual(a, CentralStateThrottle.StateKey([Row("a", "working"), Row("b", "waiting", "permission"), Row("c", "idle")]));
        // Trennzeichen in den Werten verwischen nichts.
        Assert.NotEqual(CentralStateThrottle.StateKey([Row("a|b", "x")]), CentralStateThrottle.StateKey([Row("a", "b|x")]));
        Assert.Equal(CentralStateThrottle.StateKey([]), CentralStateThrottle.StateKey([]));
    }

    [Fact]
    public void StateKey_aendert_sich_mit_Lage_vorn_und_Spalte()
    {
        // Lage im Rahmen, „vorn“ und Spalte sind Zustände: ein Wechsel geht an der Sekunde vorbei (sonst folgte die Seite
        // dem Einlegen, Lösen und Nebeneinander nur im Sekundentakt).
        var row = Row("a", "working");
        var a = CentralStateThrottle.StateKey([row]);
        var framed = row with { Row = row.Row with { Frame = CockpitFrameStates.Framed } };
        Assert.NotEqual(a, CentralStateThrottle.StateKey([framed]));
        Assert.NotEqual(CentralStateThrottle.StateKey([framed]),
                        CentralStateThrottle.StateKey([row with { Row = row.Row with { Frame = CockpitFrameStates.Detached } }]));
        Assert.NotEqual(CentralStateThrottle.StateKey([framed]), CentralStateThrottle.StateKey([framed with { Front = true }]));
        Assert.NotEqual(CentralStateThrottle.StateKey([framed]), CentralStateThrottle.StateKey([framed with { Column = 1 }]));
        Assert.NotEqual(CentralStateThrottle.StateKey([framed with { Column = 1 }]), CentralStateThrottle.StateKey([framed with { Column = 2 }]));
        // Getauschte Spalten zweier Zeilen sind ein Wechsel, die Reihenfolge der Zeilen allein nicht.
        var b = Row("b", "working");
        var ab = CentralStateThrottle.StateKey([framed with { Column = 1 }, b with { Column = 2 }]);
        Assert.NotEqual(ab, CentralStateThrottle.StateKey([framed with { Column = 2 }, b with { Column = 1 }]));
        Assert.Equal(ab, CentralStateThrottle.StateKey([b with { Column = 2 }, framed with { Column = 1 }]));
        Assert.Equal(a, CentralStateThrottle.StateKey([Row("a", "working", title: "neu", last: T0.AddMinutes(1))]));
    }

    [Fact]
    public void Lesestand_Anfang_Ende_und_Sprung_sofort_sonst_hoechstens_je_Sekunde()
    {
        var throttle = new CentralStateThrottle();
        throttle.StateSent(S(0), null);

        Assert.Equal(CentralSendStep.Now, throttle.OfferReading(S(0.1), Reading(null), minimized: false));   // Anfang
        throttle.ReadingSent(S(0.1), Reading(null));
        Assert.Equal(CentralSendStep.Now, throttle.OfferReading(S(0.2), Reading(1), minimized: false));      // erster Anteil
        throttle.ReadingSent(S(0.2), Reading(1));
        Assert.Equal(CentralSendStep.Later(S(0.7)), throttle.OfferReading(S(0.5), Reading(4), minimized: false));   // +3 %
        Assert.Equal(CentralSendStep.Now, throttle.OfferReading(S(0.6), Reading(6), minimized: false));      // +5 %
        throttle.ReadingSent(S(0.6), Reading(6));
        Assert.Equal(CentralSendStep.Now, throttle.OfferReading(S(1.6), Reading(7), minimized: false));      // 1 s vorbei
        throttle.ReadingSent(S(1.6), Reading(7));
        Assert.Equal(CentralSendStep.Now, throttle.OfferReading(S(1.7), null, minimized: false));            // Ende
        throttle.ReadingSent(S(1.7), null);
        Assert.Equal(CentralSendStep.Hold, throttle.OfferReading(S(1.8), null, minimized: false));
    }

    [Fact]
    public void Kontingent_nur_bei_Inhalt_sonst_hoechstens_je_Minute_und_beim_Schliessen()
    {
        var saver = new CentralQuotaSaver();

        Assert.True(saver.Offer(Quota(42, 0), S(0)));                 // nichts gemerkt
        saver.Saved(Quota(42, 0), S(0));
        Assert.False(saver.Offer(Quota(42, 0), S(1)));                // gleich
        Assert.False(saver.Offer(Quota(42, 5), S(5)));                // nur die Zeit der Meldung
        Assert.Equal(Quota(42, 5), saver.Unsaved);
        Assert.True(saver.Offer(Quota(43, 6), S(6)));                 // Prozent geändert: sofort
        saver.Saved(Quota(43, 6), S(6));
        Assert.Null(saver.Unsaved);
        Assert.True(saver.Offer(Quota(43, 7, T0.AddHours(1)), S(7)));   // Rücksetzzeit geändert: sofort
        saver.Saved(Quota(43, 7, T0.AddHours(1)), S(7));
        Assert.False(saver.Offer(Quota(43, 60, T0.AddHours(1)), S(66.9)));
        Assert.True(saver.Offer(Quota(43, 67, T0.AddHours(1)), S(67)));   // eine Minute nach dem letzten Schreiben

        Assert.True(Quota(42, 0).SameWindows(Quota(42, 99)));
        Assert.False(Quota(42, 0).SameWindows(Quota(41, 0)));
        Assert.False(Quota(42, 0).SameWindows(null));
    }
}
