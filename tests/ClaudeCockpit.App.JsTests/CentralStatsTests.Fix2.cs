// CentralStatsTests.Fix2.cs
// Stand: 2026-11-24
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralStatsTests
{
    [Fact]   // Mittelstufe: Klassen je Liste, c-tok an Kopf und Zellen, Rohzeile nur in der Namenszelle gezählter Zeilen der --r-Listen
    public void Mittelstufe_Rohzeile_in_der_Namenszelle_der_Listen_mit_Token_Spalten() => Check("""
        showStats();
        state([row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }), row(G(4), { cwd: B, title: 'In Beta' }), row(G(9), { cwd: 'E:\\Neu', title: 'Neu' })],
          { folders: [folder(P), folder(B), folder('E:\\Neu')] });
        xstate({ firstPass: true });
        const raws = n => walk(n, x => cls(x, 'wb-stattab__raw'));
        const rawText = n => (n.nodeType === 3 ? n.data : cls(n, 'visually-hidden') ? '' : n.childNodes.map(rawText).join(''));
        const tableCls = list => ['--r1', '--r2', '--r3', '--exact', '--est', '--wide'].filter(s => cls(tbl(list), 'wb-stattab' + s));
        const checkList = (list, classes) => {
          eq(tableCls(list), classes, list + ': Klassen');
          const th = walk(tbl(list), n => n.tagName === 'TH' && cls(n, 'wb-stattab__c-tok')).map(n => n.dataset.col);
          eq(th, ['input', 'write', 'read', 'out'], list + ': c-tok an den vier Köpfen');
          const counted = trs(list).filter(r => !cls(r, 'wb-stattab__row--pending'));
          eq(walk(tbl(list), n => n.tagName === 'TD' && cls(n, 'wb-stattab__c-tok')).length, 4 * trs(list).length, list + ': c-tok an den Zellen jeder Zeile');
          eq(counted.length > 0, true, list + ': hat gezählte Zeilen');
          for (const tr of trs(list)) {
            if (cls(tr, 'wb-stattab__row--pending')) { eq(raws(tr).length, 0, list + ': keine Rohzeile in noch nicht gezählter Zeile'); continue; }
            const name = cellOf(tr, 'name');
            eq([raws(tr).length, raws(name).length], [1, 1], list + ': genau eine Rohzeile, in der Namenszelle');
            const v = c => seen(cellOf(tr, c)).trim();
            eq(rawText(raws(name)[0]).trim(), 'Token: Neue Eingabe ' + v('input') + ' · Cache schreiben ' + v('write') + ' · Cache lesen ' + v('read') + ' · Ausgabe ' + v('out'),
              list + ': Wortlaut und Zahlen der Rohzeile');
            eq(raws(name)[0].getAttribute('aria-hidden'), null, 'die Rohzeile selbst ist nicht aria-hidden (sie trägt die Token in der Mittelstufe)');
          }
        };
        checkList('projects', ['--r1', '--exact']);
        rowEl(PK).fire('click', { detail: 1 });
        checkList('sessions', ['--r1', '--exact']);
        checkList('models', ['--r2', '--exact']);
        checkList('agents', ['--r3', '--exact']);
        for (const list of ['files', 'skills', 'tools', 'mcp']) {
          eq(tbl(list) !== null, true, list + ' vorhanden');
          eq([raws(tbl(list)).length, walk(tbl(list), n => cls(n, 'wb-stattab__c-tok')).length], [0, 0], list + ': keine Rohzeile, keine c-tok');
        }
        onlyAllowed();
        """);
}
