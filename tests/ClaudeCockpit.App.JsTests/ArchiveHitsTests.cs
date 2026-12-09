// ArchiveHitsTests.cs – Tests für archive-hits.js
// Zweck: F3 erreicht jede Fundstelle genau einmal in Zeitfolge (auch drei in einer Ausgabe), Zähler „3 von 12“, nach der
//        letzten wieder die erste; Umschalt+F3 geht zurück; target() liefert den aufgelösten Teil.
// Stand: 2026-11-06
namespace ClaudeCockpit.App.JsTests;

public sealed class ArchiveHitsTests
{
    private const string Fixture = """
        // Zwölf Fundstellen, vom Host nicht ganz geordnet: drei in der Ausgabe von Eintrag 7, zwei im Text von Eintrag 2.
        const occ = (item, start, field = 'text', part = 0) => ({ item, part, start, length: 5, field, at: start });
        const list = [
          occ(7, 40, 'output'), occ(2, 3), occ(7, 10, 'output'), occ(7, 25, 'output'), occ(2, 30), occ(9, 0, 'title'),
          occ(11, 5), occ(12, 1, 'diff'), occ(12, 1, 'detail', 1), occ(15, 7), occ(20, 2), occ(21, 9, 'path'),
        ];
        const order = ['2:0:3', '2:0:30', '7:0:10', '7:0:25', '7:0:40', '9:0:0', '11:0:5', '12:0:1', '12:1:1', '15:0:7', '20:0:2', '21:0:9'];
        const id = t => `${t.item}:${t.part}:${t.start}`;
        """;

    private static void Check(string body) => JsModule.Load("archive-hits.js").Check(Fixture + body);

    [Fact]
    public void F3_erreicht_jede_Fundstelle_genau_einmal_in_Zeitfolge() => Check("""
        const c = createHitCursor(list);
        eq([c.count, c.current(), c.label(), c.target()], [12, -1, '12 Fundstellen', null], 'vor dem ersten Sprung');
        const seen = [];
        const labels = [];
        for (let i = 0; i < 12; i++) { c.next(); seen.push(id(c.target())); labels.push(c.label()); }
        eq(seen, order, 'jede Fundstelle genau einmal, in Zeitfolge (drei in einer Ausgabe nacheinander)');
        eq(new Set(seen).size, 12, 'keine doppelt');
        eq([labels[0], labels[2], labels[11]], ['1 von 12', '3 von 12', '12 von 12'], 'Zähler');
        c.next();
        eq([c.current(), c.label()], [0, '1 von 12'], 'nach der letzten wieder die erste');
        eq(c.target(), { item: 2, part: 0, start: 3, length: 5, field: 'text', at: 3, index: 0 }, 'aufgelöster Teil (R32)');
        """);

    [Fact]
    public void Umschalt_F3_geht_zurueck() => Check("""
        const c = createHitCursor(list);
        c.prev();
        eq([c.current(), c.label(), id(c.target())], [11, '12 von 12', '21:0:9'], 'von „keine“ zurück zur letzten');
        c.go(0);
        c.next(); c.next();
        c.prev();
        eq([c.current(), c.label(), id(c.target())], [1, '2 von 12', '2:0:30'], 'eine zurück');
        c.prev(); c.prev();
        eq([c.current(), c.label()], [11, '12 von 12'], 'von der ersten zurück zur letzten');
        const seen = [];
        for (let i = 0; i < 12; i++) { seen.push(id(c.target())); c.prev(); }
        eq(seen, order.slice().reverse(), 'rückwärts jede genau einmal');
        """);

    [Fact]
    public void Ohne_Fundstellen_und_mit_ungueltigen() => Check("""
        const empty = createHitCursor([]);
        eq([empty.count, empty.next(), empty.prev(), empty.label(), empty.target()], [0, null, null, '', null], 'leer');
        const c = createHitCursor([null, { item: -1 }, { item: 'x' }, { item: 4, part: 0, start: 2, length: 3, field: null, at: null }]);
        eq([c.count, c.next().item, c.target().field, c.target().at], [1, 4, null, null], 'nur gültige; Feld unbekannt bleibt null');
        """);
}
