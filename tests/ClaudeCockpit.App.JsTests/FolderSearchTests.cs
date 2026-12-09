// FolderSearchTests.cs – Tests für folder-search.js
// Zweck: hält die Regeln der Suche „Im Ordner“ fest: eine Anfrage erst nach 250 ms
//        Tipp-Pause und nur bei geändertem Text, Enter sucht sofort, leerer Text bricht ab (search mit query ''),
//        Antworten alter Kennungen werden verworfen, Teilergebnisse werden zusammengeführt (Namen nach
//        Rang, dann relativem Pfad; Inhalt in Ankunftsreihenfolge), Fehler beenden die Suche; dazu die Hervorhebung des
//        Suchtexts im Ausschnitt (markRanges). Zeitgeber als Schein (setTimer/clearTimer als Parameter).
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class FolderSearchTests
{
    private static void Check(string body) => JsModule.Load("folder-search.js").Check(Helpers + body);

    private const string Helpers = """
        const sent = []; const timers = new Map(); let next = 1;
        const changes = [];
        const make = (extra = {}) => createFolderSearch({ send: (type, fields) => sent.push([type, fields]),
          setTimer: (fn, ms) => { const id = next++; timers.set(id, { fn, ms }); return id; },
          clearTimer: id => timers.delete(id), delayMs: 250, ...extra });
        const fire = () => { const all = [...timers.entries()]; timers.clear(); for (const [, x] of all) x.fn(); };
        const hit = (relPath, rank, x = {}) => ({ path: 'C:\\p\\' + relPath, relPath, inSession: false, nameRank: rank,
          hitCount: rank === 0 ? 1 : 0, hits: [], ...x });

        """;

    [Fact]
    public void Tipp_Pause_250_ms_und_eine_Anfrage_je_Ruhe() => Check("""
        const fs = make();
        fs.input('r'); fs.input('ru'); fs.input('run');
        eq(sent.length, 0, 'während des Tippens nichts');
        eq([...timers.values()].map(x => x.ms), [250], 'genau ein Zeitgeber');
        [...timers.values()][0].fn();
        eq(sent, [['search', { id: 1, query: 'run' }]], 'eine Anfrage nach der Pause');
        eq([fs.state.id, fs.state.query, fs.state.done, fs.state.names.length], [1, 'run', false, 0], 'läuft');
        eq(MAX_QUERY_CHARS, 200, 'Grenze des Suchtexts');
        """);

    [Fact]
    public void Leere_Eingabe_bricht_ab() => Check("""
        const fs = make();
        fs.input('run'); fire();
        fs.input('  ');
        eq(sent.at(-1), ['search', { id: 2, query: '' }], 'Abbruch sofort, ohne Pause');
        eq(fs.state, { id: 2, query: '', names: [], content: [], done: true, truncated: false, scanned: 0, error: null }, 'Zustand leer');
        eq(timers.size, 0, 'kein Zeitgeber');
        const quiet = make();
        sent.length = 0;
        quiet.input('');
        eq([sent.length, timers.size], [0, 0], 'ohne laufende Suche und ohne Treffer nichts gesendet');
        quiet.input('ab'); quiet.input('');
        fire();
        eq([sent.length, timers.size], [0, 0], 'getippt und gleich gelöscht: der Zeitgeber ist weg, nichts gesendet');
        """);

    [Fact]
    public void Gleicher_Text_sucht_nicht_neu_und_Enter_sofort() => Check("""
        const fs = make();
        fs.input('run'); fire();
        fs.input('runx'); fs.input('run');
        fire();
        eq(sent.length, 1, 'derselbe Text wie die laufende Anfrage: keine neue');
        fs.input('  run  '); fire();
        eq(sent.length, 1, 'Leerraum am Rand zählt nicht');
        fs.input('abc'); fs.flush();
        eq([sent.at(-1), timers.size], [['search', { id: 2, query: 'abc' }], 0], 'Enter: sofort, kein Zeitgeber mehr');
        fs.flush();
        eq(sent.length, 2, 'Enter ohne neue Eingabe sucht nicht noch einmal');
        fs.input(' ' + 'x'.repeat(250)); fire();
        eq([sent.at(-1)[1].id, sent.at(-1)[1].query.length], [3, 200], 'getrimmt und auf 200 Zeichen gekürzt');
        fs.input('y'.repeat(199) + '😀'); fire();
        eq(sent.at(-1)[1].query, 'y'.repeat(199), 'kein halbes Ersatzpaar am Ende (der Host verwirft einsame Ersatzzeichen)');
        """);

    // schnelles Tippen – Antworten einer älteren Anfrage dürfen die neue nicht füllen.
    [Fact]
    public void Alte_Kennung_wird_verworfen() => Check("""
        const fs = make({ onChange: s => changes.push(s.id) });
        fs.input('a'); fire();
        fs.input('ab'); fire();
        const before = JSON.stringify(fs.state);
        fs.onResults({ id: 1, names: [hit('a.md', 2)], content: [], done: true, truncated: false, scanned: 9, error: null });
        eq(JSON.stringify(fs.state), before, 'Antwort auf Anfrage 1 nach Anfrage 2: unverändert');
        fs.onResults(null);
        eq(JSON.stringify(fs.state), before, 'keine Nachricht');
        eq(changes, [1, 2], 'onChange nur bei neuen Anfragen, nicht bei verworfenen Antworten');
        """);

    [Fact]
    public void Teilergebnisse_zusammengeführt_Namen_nach_Rang() => Check("""
        const fs = make({ onChange: s => changes.push([s.id, s.done]) });
        fs.input('runbook'); fire();
        fs.onResults({ id: 1, names: [hit('docs\\runbooks\\x.md', 1), hit('z\\runbook.md', 2)],
          content: [hit('c.md', 0, { hitCount: 2, hits: [{ line: 3, snippet: 'Runbook', matchStart: 0, matchLength: 7 }] })],
          done: false, truncated: true, scanned: 120, error: null });
        eq([fs.state.done, fs.state.scanned, fs.state.truncated], [false, 120, true], 'erster Teil');
        fs.onResults({ id: 1, names: [hit('a\\runbook-2.md', 2)], content: [hit('e.md', 0)], done: true, truncated: false,
          scanned: 80, error: null });
        eq(fs.state.names.map(x => x.relPath), ['a\\runbook-2.md', 'z\\runbook.md', 'docs\\runbooks\\x.md'],
           'Namen nach Rang absteigend, dann relativer Pfad');
        eq(fs.state.content.map(x => x.relPath), ['c.md', 'e.md'], 'Inhalt in Ankunftsreihenfolge');
        eq([fs.state.done, fs.state.truncated, fs.state.scanned, fs.state.error], [true, true, 120, null],
           'fertig; „weitere“ bleibt; größte Zahl durchsuchter Dateien');
        fs.onResults({ id: 1, names: [], content: [hit('C.md', 0, { path: 'c:\\P\\c.md', hitCount: 5 })], done: true, truncated: false, scanned: 130, error: null });
        eq([fs.state.content.length, fs.state.content[0].hitCount, fs.state.content[1].relPath], [2, 5, 'e.md'],
           'derselbe Pfad (Schlüssel ohne Groß-/Kleinschreibung) ersetzt den früheren an seiner Stelle');
        eq(changes, [[1, false], [1, false], [1, true], [1, true]], 'onChange je Anfrage und Antwort');
        eq(fs.state.names[0].hits, [], 'Namenstreffer ohne Zeilen');
        """);

    [Fact]
    public void Fehler_beendet_die_Suche() => Check("""
        const fs = make();
        fs.input('x'); fire();
        fs.onResults({ id: 1, names: [], content: [], done: true, truncated: false, scanned: 0, error: 'Arbeitsordner nicht lesbar.' });
        eq([fs.state.error, fs.state.done], ['Arbeitsordner nicht lesbar.', true], 'Fehler');
        fs.input('y'); fire();
        fs.onResults({ id: 2, names: [], content: [], done: false, truncated: false, scanned: 0, error: 'Suche fehlgeschlagen.' });
        eq([fs.state.error, fs.state.done], ['Suche fehlgeschlagen.', true], 'ein Fehler beendet die Suche auch ohne done');
        """);

    [Fact]
    public void Statuszeile_der_Suche() => Check("""
        const s = (x = {}) => ({ id: 1, query: 'runbook', names: [], content: [], done: false, truncated: false, scanned: 0, error: null, ...x });
        eq(searchStatus(s({ query: '', done: true })), { kind: 'idle', text: 'Dateinamen und Inhalte im Arbeitsordner durchsuchen (.gitignore gilt).' }, 'leer');
        eq(searchStatus(s({ scanned: 1234 })), { kind: 'running', text: 'Suche … 1.234 Dateien durchsucht' }, 'läuft');
        eq(searchStatus(s({ scanned: 1 })).text, 'Suche … 1 Datei durchsucht', 'Einzahl');
        eq(searchStatus(s({ done: true, scanned: 120, names: [{}] })), { kind: 'done', text: '120 Dateien durchsucht.' }, 'fertig');
        eq(searchStatus(s({ done: true, scanned: 120 })), { kind: 'none', text: 'Keine Treffer für „runbook“.' }, 'ohne Treffer');
        eq(searchStatus(s({ done: true, truncated: true, scanned: 900, content: [{}] })),
           { kind: 'done', text: '900 Dateien durchsucht. Weitere Treffer – Suchtext verfeinern.' }, 'Grenze erreicht');
        eq(searchStatus(s({ done: true, error: 'Arbeitsordner nicht lesbar.' })), { kind: 'error', text: 'Arbeitsordner nicht lesbar.' }, 'Fehler: Satz des Hosts');
        """);

    [Fact]
    public void Hervorhebung_in_Bereichen() => Check("""
        eq(markRanges('… das Runbook für …', 6, 7), [{ text: '… das ', mark: false }, { text: 'Runbook', mark: true }, { text: ' für …', mark: false }], 'Mitte');
        eq(markRanges('Runbook', 0, 7), [{ text: 'Runbook', mark: true }], 'ganzer Text');
        eq(markRanges('ein runbook', 4, 50), [{ text: 'ein ', mark: false }, { text: 'runbook', mark: true }], 'über das Ende → gekürzt');
        eq(markRanges('abc', 1, 0), [{ text: 'abc', mark: false }], 'Länge 0');
        eq(markRanges('abc', -1, 2), [{ text: 'abc', mark: false }], 'negativer Anfang');
        eq(markRanges('abc', 5, 2), [{ text: 'abc', mark: false }], 'Anfang hinter dem Ende');
        eq(markRanges('abc', 1.5, 1), [{ text: 'abc', mark: false }], 'keine ganze Zahl');
        eq([markRanges('', 0, 1), markRanges(null, 0, 1)], [[{ text: '', mark: false }], [{ text: '', mark: false }]], 'kein Text');
        """);

    [Fact]
    public void Ordnersuche_englisch() => JsModule.LoadWithQuery("?lang=en", "folder-search.js", "texts/search.js").Check(Helpers + """
        const no = /[äöüÄÖÜß„“]/;
        const running = { query: 'x', names: [], content: [], done: false, truncated: false, scanned: 12, error: null };
        const state = x => ({ ...running, ...x });
        eq(searchStatus(undefined), { kind: 'idle', text: 'Search file names and contents in the working folder (.gitignore applies).' }, 'leer');
        eq(searchStatus(state({})), { kind: 'running', text: 'Searching… 12 files searched' }, 'läuft');
        eq(searchStatus(state({ scanned: 1 })).text, 'Searching… 1 file searched', 'läuft, Einzahl');
        eq(searchStatus(state({ done: true, query: 'probe', scanned: 3 })), { kind: 'none', text: 'No matches for "probe".' }, 'ohne Treffer');
        const found = [{ path: 'C:\\p\\a', relPath: 'a', inSession: false, nameRank: 1, hitCount: 0, hits: [] }];
        eq(searchStatus(state({ done: true, names: found, scanned: 3 })), { kind: 'done', text: '3 files searched.' }, 'fertig');
        eq(searchStatus(state({ done: true, names: found, scanned: 3, truncated: true })).text,
          '3 files searched. More matches – refine the search text.', 'abgeschnitten');
        eq(searchStatus(state({ error: 'Meldung des Hosts' })), { kind: 'error', text: 'Meldung des Hosts' }, 'Fehler = Satz des Hosts');
        eq([searchStatus(undefined), searchStatus(state({})), searchStatus(state({ done: true }))].every(s => !no.test(s.text)), true, 'kein deutsches Zeichen');
        const fs = make();
        fs.input('run'); fire();
        eq(sent, [['search', { id: 1, query: 'run' }]], 'Anfrage unverändert');
        """);
}
