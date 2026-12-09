// LayoutMapTests.cs – Tests für layout-map.js (requestLayoutMap)
// Zweck: prüft die abgesicherte Abfrage der Layout-Tabelle über die Keyboard Map API: Wirft
//        navigator.keyboard.getLayoutMap() schon beim Aufruf, ging in terminal.js der Aufbau des Terminals bzw. die
//        Taste verloren. Jeder Fehler – synchron, abgelehnt oder kein Promise – geht an onError (terminal.js schreibt
//        eine Warnung), eine Tabelle an onMap. Die Fälschungen rufen ihre Rückrufe synchron auf (then ohne Promise),
//        damit die Prüfungen ohne Ereignisschleife laufen.
// Stand: 2026-10-20
namespace ClaudeCockpit.App.JsTests;

public sealed class LayoutMapTests
{
    private const string Rig = """
        function rig(keyboard) {
          const got = { maps: [], errors: [] };
          const started = requestLayoutMap(keyboard, map => got.maps.push(map), err => got.errors.push(err && err.name));
          return { started, ...got };
        }
        const map = new Map([['KeyA', 'a']]);
        """;

    private static void Check(string body) => JsModule.Load("layout-map.js").Check(Rig + "\n" + body);

    [Fact]
    public void Tabelle_kommt_an() => Check("""
        const r = rig({ getLayoutMap: () => ({ then: (ok) => ok(map) }) });
        eq([r.started, r.maps.length, r.maps[0].get('KeyA'), r.errors], [true, 1, 'a', []], 'Tabelle');
        """);

    [Fact]
    public void Ohne_API_nichts() => Check("""
        eq(rig(undefined), { started: false, maps: [], errors: [] }, 'kein navigator.keyboard');
        eq(rig({}), { started: false, maps: [], errors: [] }, 'ohne getLayoutMap');
        """);

    [Fact]
    public void Wirft_der_Aufruf_geht_der_Fehler_an_onError() => Check("""
        const r = rig({ getLayoutMap: () => { throw new TypeError('kaputt'); } });
        eq([r.started, r.maps, r.errors], [false, [], ['TypeError']], 'synchroner Fehler');
        """);

    [Fact]
    public void Abgelehnt_oder_kein_Promise_geht_an_onError() => Check("""
        const rejected = rig({ getLayoutMap: () => ({ then: (ok, fail) => fail(new DOMExceptionLike('NotAllowedError')) }) });
        eq([rejected.started, rejected.errors], [true, ['NotAllowedError']], 'abgelehnt');
        const plain = rig({ getLayoutMap: () => map });
        eq([plain.started, plain.maps, plain.errors], [false, [], ['TypeError']], 'kein Promise');
        function DOMExceptionLike(name) { this.name = name; }
        """);
}
