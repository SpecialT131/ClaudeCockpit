// FocusReportFilterTests.cs – Tests für focus-report-filter.js (createFocusReportFilter) und den Weg über createInputSender
// Zweck: Fokusmeldungen an Claude glätten. Beim Wiederherstellen des minimierten Hauptfensters setzt Windows den Fokus mehrmals auf das
//        Fenster, und WPF gibt ihn jedes Mal ans WebView2 zurück: Claude bekam ESC [ I, ESC [ O, ESC [ I, ESC [ O,
//        ESC [ I. Der Filter hält
//        ESC [ O 50 ms zurück; kommt in der Zeit ESC [ I, fallen beide weg. Schein-Uhr und Schein-Zeitgeber, ohne Fenster.
// Stand: 2026-10-31
namespace ClaudeCockpit.App.JsTests;

public sealed class FocusReportFilterTests
{
    private const string Fake = """
        const I = '\x1b[I';
        const O = '\x1b[O';
        let clock = 0;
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
        const show = d => d.replace('\x1b', 'ESC');

        """;

    private const string Filter = Fake + """
        const sent = [];
        const filter = createFocusReportFilter(d => sent.push(show(d) + ' @' + clock), { schedule, cancel });

        """;

    private static void Check(string body) => JsModule.Load("focus-report-filter.js").Check(Filter + body);

    [Fact]
    public void Haltezeit_ist_50_ms() => Check("""
        eq(FOCUS_OUT_HOLD_MS, 50, 'Konstante in focus-report-filter.js');
        """);

    [Fact]
    public void Kurzer_Fokusverlust_O_dann_I_sendet_nichts() => Check("""
        filter(O);
        advance(10);
        filter(I);
        advance(200);
        eq(sent, [], 'O und I heben sich auf');
        eq(timers.length, 0, 'kein Zeitgeber übrig');
        """);

    [Fact]
    public void O_ohne_folgendes_I_geht_nach_50_ms_hinaus() => Check("""
        filter(O);
        advance(49);
        eq(sent, [], 'vor 50 ms nichts');
        advance(1);
        eq(sent, ['ESC[O @50'], 'genau ein O nach 50 ms');
        advance(500);
        eq(sent, ['ESC[O @50'], 'kein zweites O');
        """);

    [Fact]
    public void I_ohne_wartendes_O_geht_sofort_hinaus() => Check("""
        filter(I);
        eq(sent, ['ESC[I @0'], 'sofort');
        filter(O);
        advance(60);
        filter(I);
        eq(sent, ['ESC[I @0', 'ESC[O @50', 'ESC[I @60'], 'echter Fensterwechsel: I, O, I in dieser Reihenfolge');
        """);

    [Fact]
    public void Wiederherstellen_aus_minimiert_wird_ein_I() => Check("""
        // Gemessene Folge (Rauchtest 3a, A6, 2026-10-31): I, nach 7 ms O, nach 17 ms I, nach 2 ms O, nach 7 ms I.
        filter(I);
        advance(7); filter(O);
        advance(17); filter(I);
        advance(2); filter(O);
        advance(7); filter(I);
        advance(500);
        eq(sent, ['ESC[I @0'], 'genau ein I');
        """);

    [Fact]
    public void Andere_Eingabe_schickt_ein_wartendes_O_vorher_ab() => Check("""
        filter(O);
        advance(5);
        filter('x');
        eq(sent, ['ESC[O @5', 'x @5'], 'erst O, dann die Eingabe');
        advance(500);
        eq(sent, ['ESC[O @5', 'x @5'], 'kein zweites O aus dem Zeitgeber');
        filter('y');
        eq(sent, ['ESC[O @5', 'x @5', 'y @505'], 'ohne wartendes O unverändert');
        """);

    [Fact]
    public void Flush_schickt_ein_wartendes_O_sofort() => Check("""
        filter.flush();
        eq(sent, [], 'ohne wartendes O nichts');
        filter(O);
        advance(3);
        filter.flush();
        eq(sent, ['ESC[O @3'], 'sofort');
        advance(500);
        eq(sent, ['ESC[O @3'], 'kein zweites O');
        """);

    [Fact]
    public void Zweites_O_während_der_Wartezeit_bleibt_eines() => Check("""
        filter(O);
        advance(10);
        filter(O);
        eq(timers.length, 1, 'ein Zeitgeber');
        advance(100);
        eq(sent, ['ESC[O @50'], 'ein O, Frist ab dem ersten');
        """);

    [Fact]
    public void Leere_Daten_senden_nichts_und_lassen_das_O_warten() => Check("""
        filter('');
        filter(undefined);
        eq(sent, [], 'nichts');
        filter(O);
        filter('');
        filter(I);
        advance(100);
        eq(sent, [], 'leere Daten dazwischen heben O und I nicht auf');
        """);

    [Fact]
    public void Fokusmeldungen_nur_als_ganze_Daten() => Check("""
        filter('\x1b[Ix');
        filter('a\x1b[O');
        eq(sent, ['ESC[Ix @0', 'aESC[O @0'], 'zusammen mit anderen Zeichen unverändert und sofort');
        """);

    [Fact]
    public void InputSender_glättet_Fokusmeldungen_vor_dem_Joiner() => JsModule.Load("terminal.js").Check(Fake + """
        const calls = [];
        const send = createInputSender({ send: (type, fields) => calls.push([type, fields.term, show(fields.data)]) }, { schedule, cancel });
        send(O);
        advance(10);
        send(I);
        advance(100);
        eq(calls, [], 'kurzer Fokusverlust: nichts an Claude');
        send(O);
        advance(50);
        send('\ud83d');
        send('\ude0a');
        eq(calls.map(c => c[2].length), [5, 2], 'O nach 50 ms („ESC[O“), dann das Paar in einer Sendung');
        eq(calls[0], ['input', 'main', 'ESC[O'], 'als input an das Hauptterminal');
        send(O);
        send.flush();
        eq(calls.length, 3, 'flush schickt das wartende O (vor binary)');
        """);
}
