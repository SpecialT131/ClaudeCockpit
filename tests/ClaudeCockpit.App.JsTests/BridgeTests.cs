// BridgeTests.cs – Tests für bridge.js (createBridge, termOf, MAIN_TERM)
// Zweck: übernimmt die Prüfungen der Task-9-Vorlage (task-9-jstests.mjs, Abschnitt bridge.js) wörtlich in das Gate.
// Stand: 2026-10-20
namespace ClaudeCockpit.App.JsTests;

public sealed class BridgeTests
{
    /// <summary>Hilfe aus der Vorlage: sammelt, was die Bridge an den Host schickt.</summary>
    private const string Recorder = """
        function recorder() {
          const posted = [];
          return { posted, post: json => posted.push(json) };
        }
        """;

    private static void Check(string body) => JsModule.Load("bridge.js").Check(Recorder + "\n" + body);

    [Fact]
    public void Send_schreibt_type_zuerst_dann_die_Felder() => Check("""
        const r = recorder();
        const bridge = createBridge(r.post);
        bridge.send('ready', { term: 'main', cols: 80, rows: 24 });
        eq(r.posted, ['{"type":"ready","term":"main","cols":80,"rows":24}'], 'ready');
        """);

    [Fact]
    public void Send_ohne_Felder() => Check("""
        const r = recorder();
        createBridge(r.post).send('bell');
        eq(r.posted, ['{"type":"bell"}'], 'bell');
        """);

    [Fact]
    public void Felder_überschreiben_type_nicht() => Check("""
        const r = recorder();
        createBridge(r.post).send('input', { type: 'x', term: 'main', data: 'a' });
        eq(r.posted, ['{"type":"input","term":"main","data":"a"}'], 'type bleibt');
        """);

    [Fact]
    public void Receive_ruft_die_Handler_des_Typs_in_Reihenfolge() => Check("""
        const r = recorder();
        const bridge = createBridge(r.post);
        const seen = [];
        bridge.on('output', m => seen.push('a:' + m.data));
        bridge.on('output', m => seen.push('b:' + m.data));
        bridge.on('exit', () => seen.push('exit'));
        bridge.receive('{"type":"output","term":"main","data":"x"}');
        eq(seen, ['a:x', 'b:x'], 'zwei Handler');
        eq(r.posted, [], 'nichts gesendet');
        """);

    [Fact]
    public void Receive_nimmt_auch_ein_Objekt() => Check("""
        const bridge = createBridge(() => {});
        let got = null;
        bridge.on('focus', m => { got = m.type; });
        bridge.receive({ type: 'focus' });
        eq(got, 'focus', 'Objekt');
        """);

    [Fact]
    public void Unbekannter_Typ_wird_still_verworfen() => Check("""
        const r = recorder();
        createBridge(r.post).receive('{"type":"agents","snapshot":{}}');
        eq(r.posted, [], 'still');
        """);

    [Fact]
    public void Ungültiges_JSON_meldet_log_warn_ohne_Inhalt() => Check("""
        const r = recorder();
        createBridge(r.post).receive('{"type":"output","data":"geheim');
        eq(r.posted.length, 1, 'eine Meldung');
        const m = JSON.parse(r.posted[0]);
        eq([m.type, m.level], ['log', 'warn'], 'log warn');
        eq(m.text.indexOf('geheim'), -1, 'kein Inhalt im Log');
        """);

    [Fact]
    public void Nachricht_ohne_type_meldet_log_warn() => Check("""
        const r = recorder();
        createBridge(r.post).receive('{"data":"x"}');
        eq(JSON.parse(r.posted[0]).level, 'warn', 'warn');
        """);

    [Fact]
    public void Fehler_im_Handler_übrige_Handler_laufen_log_error() => Check("""
        const r = recorder();
        const bridge = createBridge(r.post);
        const seen = [];
        bridge.on('banner', () => { throw new Error('kaputt'); });
        bridge.on('banner', m => seen.push(m.text));
        bridge.receive('{"type":"banner","level":"info","text":"t"}');
        eq(seen, ['t'], 'zweiter Handler lief');
        const m = JSON.parse(r.posted[0]);
        eq([m.type, m.level], ['log', 'error'], 'log error');
        eq(m.text.indexOf('banner') >= 0 && m.text.indexOf('kaputt') >= 0, true, 'Typ und Meldung im Text');
        """);

    [Fact]
    public void On_liefert_eine_Abmeldung() => Check("""
        const bridge = createBridge(() => {});
        const seen = [];
        const off = bridge.on('focus', () => seen.push(1));
        bridge.receive({ type: 'focus' });
        off();
        bridge.receive({ type: 'focus' });
        eq(seen, [1], 'nur einmal');
        """);

    [Fact]
    public void TermOf_fehlt_null_leer_ergibt_main() => Check("""
        eq([termOf({}), termOf({ term: null }), termOf({ term: '' }), termOf({ term: 'x' }), MAIN_TERM],
           ['main', 'main', 'main', 'x', 'main'], 'termOf');
        """);
}
