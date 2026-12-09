// FitThrottleTests.cs – Tests für createFitScheduler aus terminal.js (Anpassung der Terminalgröße beim Ziehen)
// Zweck: Beim Verkleinern mit der Maus zog das Terminal nach. Die
//        Messung zeigte die Ursache: Die Anpassung war rein nachlaufend entprellt (50 ms); kamen die Größenmeldungen
//        dichter, passte sich das Terminal erst nach dem Loslassen an. Eine reine Drosselung auf 50 ms folgte dem
//        Ziehen, brachte aber verschobene Bilder: Claudes Neuzeichnen braucht beim Ziehen 20–50 ms und kam dann für die
//        vorige Breite erst nach der nächsten Anpassung an. Jetzt: wie bisher 50 ms Ruhe, beim Dauerziehen spätestens
//        100 ms nach der ersten offenen Meldung, und zwei Anpassungen nie näher als 100 ms. run liest die Größe erst
//        beim Aufruf. Schein-Uhr und Schein-Zeitgeber, ohne Fenster.
// Stand: 2026-10-24
namespace ClaudeCockpit.App.JsTests;

public sealed class FitThrottleTests
{
    private const string Fake = """
        let clock = 1000;
        let timers = [];
        let nextId = 1;
        const schedule = (fn, ms) => { const id = nextId++; timers.push({ id, at: clock + ms, fn }); return id; };
        const cancel = id => { timers = timers.filter(t => t.id !== id); };
        const advance = ms => {
          const end = clock + ms;
          for (;;) {
            timers.sort((a, b) => a.at - b.at);
            const next = timers[0];
            if (!next || next.at > end) break;
            timers.shift();
            clock = next.at;
            next.fn();
          }
          clock = end;
        };
        const runs = [];
        const request = createFitScheduler(() => runs.push(clock), { now: () => clock, schedule, cancel });

        """;

    private static void Check(string body) => JsModule.Load("terminal.js").Check(Fake + body);

    [Fact]
    public void Einzelne_Änderung_nach_50_ms_Ruhe_wie_bisher() => Check("""
        eq([RESIZE_QUIET_MS, RESIZE_MIN_INTERVAL_MS], [50, 100], 'Zeiten in terminal.js');
        request(); request(); request();
        eq(timers.length, 1, 'ein Zeitgeber für gleichzeitige Meldungen');
        advance(49);
        eq(runs, [], 'noch keine Anpassung vor 50 ms Ruhe');
        advance(1);
        eq(runs, [1050], 'eine Anpassung nach 50 ms Ruhe');
        advance(500);
        request(); advance(50);
        eq(runs, [1050, 1600], 'nach langer Ruhe wieder 50 ms');
        """);

    [Fact]
    public void Beim_Dauerziehen_spätestens_alle_100_ms() => Check("""
        // Ziehen: alle 16 ms eine Meldung, 60 Schritte (vorher keine einzige Anpassung bis zum Ende)
        for (let i = 0; i < 60; i++) { request(); advance(16); }
        const lastRequest = clock - 16;
        advance(300);
        const gaps = runs.slice(1).map((t, i) => t - runs[i]);
        eq(gaps.every(g => g >= 100), true, `nie näher als 100 ms (${gaps.join(',')})`);
        eq(runs[0] - 1000 <= 100, true, 'die erste spätestens 100 ms nach Beginn');
        eq(runs.length >= 9 && runs.length <= 11, true, `Anpassungen während des Ziehens (${runs.length})`);
        eq(runs[runs.length - 1] >= lastRequest, true, 'die letzte nach der letzten Meldung (liest die Endgröße)');
        eq(runs[runs.length - 1] - lastRequest <= 100, true, 'spätestens 100 ms nach der letzten Meldung');
        """);

    [Fact]
    public void Zwei_Anpassungen_nie_näher_als_100_ms() => Check("""
        request(); advance(50);
        eq(runs, [1050], 'erste nach 50 ms Ruhe');
        advance(10);
        request();
        advance(50);
        eq(runs, [1050], '50 ms Ruhe reichen nicht, die vorige Anpassung ist erst 60 ms her');
        advance(40);
        eq(runs, [1050, 1150], 'zweite 100 ms nach der ersten');
        """);
}
