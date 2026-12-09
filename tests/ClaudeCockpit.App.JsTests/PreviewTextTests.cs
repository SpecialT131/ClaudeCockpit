// PreviewTextTests.cs – Tests für preview-text.js (reine Aufbereitung der Text-Vorschau)
// Zweck: Zeilen mit Nummern und gekürzter Anzeige langer Zeilen, Einfärbung von JSON und XML ohne Umformatieren, Suche
//        ohne Groß- und Kleinschreibung (Länge bleibt), Lage eines Versatzes in Textabschnitten, Lesestelle nach
//        Zeilennummer, Größenangaben und Hinweis für große Dateien, „Änderungen“ als Blöcke und die Uhrzeit der
//        Änderungen; Steuerbilder für Umbruchzeichen in
//        der Anzeige; Treffer über Textknoten hinweg für die Markdown-Vorschau; Quelle „Gegen HEAD“.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class PreviewTextTests
{
    private static void Check(string body) => JsModule.Load("preview-text.js", "icons.js").Check(body);

    [Fact]
    public void Zeilen_mit_Nummern_und_Kürzung() => Check("""
        eq(toLines('a\r\nbb\n\nccc\n', 1).map(l => [l.no, l.text, l.offset]), [[1, 'a', 0], [2, 'bb', 2], [3, '', 5], [4, 'ccc', 6]], 'CRLF, Leerzeile, ohne letzte leere');
        eq(toLines('x\ny', 48213).map(l => l.no), [48213, 48214], 'Ende einer großen Datei');
        const long = toLines('z'.repeat(10005), 1)[0];
        eq([long.text.length, long.more], [10000, 5], 'lange Zeile gekürzt angezeigt');
        eq(toLines('', 1), [], 'leere Datei');
        """);

    [Fact]
    public void Steuerzeichen_bleiben_Text_nur_der_Zeilenumbruch_trennt() => Check("""
        const lines = toLines('a\u0000b\rc\r\n\u001b[31mrot\n\r', 1);
        eq(lines.map(l => l.text), ['a\u0000b\rc', '\u001b[31mrot', ''], 'NUL, ESC und \\r mitten in der Zeile bleiben');
        eq(lines.map(l => [l.offset, l.more]), [[0, 0], [6, 0], [15, 0]], 'Versätze der angezeigten Fassung');
        const cut = toLines('ab\n' + 'y'.repeat(10003) + '\nc', 7);
        eq(cut.map(l => [l.no, l.offset, l.more]), [[7, 0, 0], [8, 3, 3], [9, 10004, 0]], 'Versatz nach einer gekürzten Zeile zählt nur den gezeigten Teil');
        const pair = toLines('x'.repeat(9999) + '😀' + 'z', 1)[0];
        eq([pair.text.length, pair.more], [9999, 3], 'Ersatzpaar an der Grenze wird nicht zerschnitten');
        eq([PREVIEW_LINE_MAX_CHARS, COLORIZE_MAX_CHARS, FIND_MAX_HITS], [10000, 262144, 10000], 'Grenzen');
        eq(toLines(null, 1), [], 'kein Text');
        eq(toLines('a', undefined)[0].no, 1, 'ohne erste Zeilennummer: 1');
        """);

    [Fact]
    public void Einfärbung_formatiert_nie_um() => Check("""
        const line = '  "name": "Cockpit", "n": -1.5e3, "ok": true, "x": null }';
        const parts = colorize(line, 'json');
        eq(parts.map(p => p.text).join(''), line, 'Text unverändert');
        eq(parts.filter(p => p.cls).map(p => [p.text, p.cls]).slice(0, 4),
           [['"name"', 'key'], [':', 'punct'], ['"Cockpit"', 'string'], [',', 'punct']], 'Schlüssel und Wert');
        const st = {};
        eq(colorize('<a href="x"><!-- k', 'xml', st).filter(p => p.cls).map(p => p.cls), ['tag', 'attr', 'punct', 'string', 'tag', 'comment'], 'XML');
        eq([colorize('omm -->', 'xml', st)[0].cls, st.inComment], ['comment', false], 'Kommentar über zwei Zeilen');
        """);

    [Fact]
    public void Einfärbung_Grenzfälle() => Check("""
        const joined = (line, kind, st) => colorize(line, kind, st).map(p => p.text).join('');
        const colored = (line, kind, st) => colorize(line, kind, st).filter(p => p.cls).map(p => [p.text, p.cls]);
        eq(colored('[1, -2, 3.5E+2, false, "a\\"b"]', 'json'),
           [['[', 'punct'], ['1', 'number'], [',', 'punct'], ['-2', 'number'], [',', 'punct'], ['3.5E+2', 'number'], [',', 'punct'],
            ['false', 'literal'], [',', 'punct'], ['"a\\"b"', 'string'], [']', 'punct']], 'Zahlen, Wahrheitswert, Escape im Text');
        eq(colored('{"offen": "ohne Ende', 'json'), [['{', 'punct'], ['"offen"', 'key'], [':', 'punct'], ['"ohne Ende', 'string']], 'Text ohne Ende bis zum Zeilenende');
        eq(colorize('nix wahr - x', 'json').map(p => [p.text, p.cls]), [['nix wahr - x', '']], 'Unbekanntes bleibt ungefärbt, in einem Stück');
        eq(colorize('', 'json'), [], 'leere Zeile');
        eq(colorize('a < b', 'plain'), [{ text: 'a < b', cls: '' }], 'ohne Einfärbung ein Stück');
        const st = {};
        eq(colored('<?xml version="1.0"?><x:y a=\'1\'/>', 'xml', st),
           [['<?xml', 'tag'], ['version', 'attr'], ['=', 'punct'], ['"1.0"', 'string'], ['?>', 'tag'],
            ['<x:y', 'tag'], ['a', 'attr'], ['=', 'punct'], ["'1'", 'string'], ['/>', 'tag']], 'Kopf, Namensraum, einfache Anführungszeichen');
        eq(colored('<p>Text &amp; mehr</p>', 'xml', st), [['<p', 'tag'], ['>', 'tag'], ['</p', 'tag'], ['>', 'tag']], 'Inhalt ungefärbt');
        eq(colored('<item', 'xml', st), [['<item', 'tag']], 'Tag über mehrere Zeilen: Anfang');
        eq(colored('   name="w"', 'xml', st), [['name', 'attr'], ['=', 'punct'], ['"w"', 'string']], 'Attribut auf der nächsten Zeile');
        eq([colored('   >', 'xml', st), st.inTag], [[['>', 'tag']], false], 'Ende des Tags');
        eq(colored('<![CDATA[ <a> ', 'xml', st), [['<![CDATA[ <a> ', 'string']], 'CDATA beginnt');
        eq([colored('x ]]> <b>', 'xml', st), st.inCdata], [[['x ]]>', 'string'], ['<b', 'tag'], ['>', 'tag']], false], 'CDATA endet');
        for (const l of ['<a b="x" c=\'y\'>z</a>', '<!-- a --> <b/>', 'a < b', '<']) eq(joined(l, 'xml', {}), l, 'unverändert: ' + l);
        eq(colorize('<a>', 'xml').map(p => p.cls), ['tag', 'tag'], 'ohne Zustand');
        """);

    [Fact]
    public void Suche_ohne_Groß_und_Kleinschreibung() => Check("""
        eq(findAll(toLines('Abc abc\nxABC', 1), 'abc'), [{ line: 1, start: 0, length: 3 }, { line: 1, start: 4, length: 3 }, { line: 2, start: 1, length: 3 }], 'Treffer');
        eq(findAll(toLines('Abc', 1), ''), [], 'leere Suche');
        eq(lowerKeepLength('İx').length, 2, 'Länge bleibt');
        eq(lowerKeepLength('ÄÖÜ Straße'), 'äöü straße', 'Umlaute');
        eq(findAll(toLines('a\n'.repeat(10001), 1), 'A').length, 10000, 'höchstens 10 000 Treffer');
        eq(findAll(toLines('aaaa', 5), 'aa'), [{ line: 5, start: 0, length: 2 }, { line: 5, start: 2, length: 2 }], 'ohne Überlappung, Zeilennummer der Datei');
        eq(findAll(null, 'a'), [], 'ohne Zeilen');
        """);

    [Fact]
    public void Lage_eines_Versatzes() => Check("""
        eq(locate([3, 0, 5], 4), { index: 2, offset: 1 }, 'leerer Abschnitt übersprungen');
        eq(locate([3, 5], 3), { index: 1, offset: 0 }, 'Grenze: Anfang des nächsten');
        eq(locate([3, 5], 10), { index: 1, offset: 5 }, 'über das Ende');
        eq(locate([3, 5], 0), { index: 0, offset: 0 }, 'Anfang');
        eq(locate([], 2), { index: -1, offset: 0 }, 'ohne Abschnitte');
        const lengths = [2, 0, 7, 1, 0, 0, 4];
        const at = createLocator(lengths);
        const all = [];
        for (let o = -1; o <= 16; o++) all.push(JSON.stringify(at(o)) === JSON.stringify(locate(lengths, o)));
        eq(all.every(Boolean), true, 'createLocator rechnet wie locate');
        """);

    [Fact]
    public void Lesestelle_nach_Zeile() => Check("""
        eq(anchorOf(370, 18, 1), { line: 21, offset: 10 }, 'oberste Zeile und Rest');
        eq(scrollTopFor(21, 18, 1), 360, 'zurück');
        eq(scrollTopFor(21, 18, 30), 0, 'Zeile weggefallen');
        eq(anchorOf(0, 18, 500), { line: 500, offset: 0 }, 'Anfang eines Ausschnitts');
        eq(anchorOf(-4, 18, 1), { line: 1, offset: 0 }, 'über dem Text');
        """);

    [Fact]
    public void Große_Datei_und_Bytes() => Check("""
        eq([formatBytes(512), formatBytes(1536), formatBytes(12900000)], ['512 Byte', '1,5 KB', '12,3 MB'], 'Größen');
        eq([formatBytes(3145728), formatBytes(1048575), formatBytes(0), formatBytes(5368709120)], ['3,0 MB', '1,0 MB', '0 Byte', '5,0 GB'], 'Grenzen der Einheiten');
        eq(truncationNote({ truncated: true, totalBytes: 12900000, firstLine: 48213 }), 'Große Datei (12,3 MB): gezeigt wird nur das Ende ab Zeile 48.213.', 'Hinweis');
        eq(truncationNote({ truncated: false, totalBytes: 12900000, firstLine: 1 }), '', 'nicht gekürzt');
        eq(truncationNote(null), '', 'ohne Nachricht');
        """);

    [Fact]
    public void Änderungen_als_Blöcke() => Check("""
        const view = changeView({ path: 'C:\\p\\a.cs', truncated: true, changes: [{ agentId: 'main', name: 'Hauptsitzung', kind: 'modified',
          at: '2026-10-24T14:32:00+02:00', added: 1, removed: 1, line: 17,
          diff: [{ op: '@', text: '@@ -17,1 +17,1 @@' }, { op: '-', text: 'x' }, { op: '+', text: 'y' }] }] }, iso => 'T');
        eq(view.blocks[0], { symbol: CHANGE_ICONS.modified, title: 'Hauptsitzung', meta: 'T · +1 −1', line: 17,
          rows: [{ text: '@@ -17,1 +17,1 @@', cls: 'hunk' }, { text: '-x', cls: 'del' }, { text: '+y', cls: 'add' }] }, 'Block');
        eq([view.note, view.empty], ['Ältere Änderungen sind nicht gespeichert (höchstens 20 je Datei).', false], 'Hinweis bei Kürzung');
        const two = changeView({ path: 'C:\\p\\a.cs', truncated: false, changes: [
          { agentId: 'a1', name: 'Explore', kind: 'created', at: 'x', added: 3, removed: 0, line: 1, diff: [] },
          { agentId: 'a2', name: '', kind: 'staged', at: 'y', added: 0, removed: 2, line: 0, diff: null }] }, () => '');
        eq(two.blocks.map(b => [b.symbol, b.title, b.meta, b.line, b.rows.length]), [[CHANGE_ICONS.created, 'Explore', '+3 −0', 1, 0], [CHANGE_ICONS.staged, 'a2', '+0 −2', 1, 0]],
           'Symbole, Name fehlt → Kennung, ohne Zeit, ungültige Zeile → 1');
        eq([two.note, two.empty], ['', false], 'ohne Hinweis');
        for (const changes of [[], null]) {
          const empty = changeView({ path: 'C:\\p\\a.cs', changes, truncated: false }, () => 'T');
          eq([empty.blocks, empty.note, empty.empty], [[], 'Keine gespeicherten Änderungen aus dieser Sitzung.', true], 'leer: ' + JSON.stringify(changes));
        }
        eq(changeView(null, () => 'T').empty, true, 'ohne Nachricht');
        eq([CHANGE_KIND_TEXT[CHANGE_ICONS.created], CHANGE_KIND_TEXT[CHANGE_ICONS.modified], CHANGE_KIND_TEXT[CHANGE_ICONS.staged], CHANGE_KIND_TEXT[CHANGE_ICONS.deleted]], ['neu angelegt', 'geändert', 'vorgemerkt', 'gelöscht'], 'Text zu den Symbolen');
        eq([new Set(Object.values(CHANGE_ICONS)).size, Object.values(CHANGE_ICONS).every(name => typeof ICONS[name] === 'string')], [4, true], 'vier verschiedene Symbole, alle in ICONS');
        """);

    // gelöschte Datei gegen HEAD zeigt das Symbol „gelöscht“ statt des Stifts.
    [Fact]
    public void Gegen_HEAD_geloescht() => Check("""
        const lines = [{ op: '@', text: '@@ -1,2 +0,0 @@' }, { op: '-', text: 'a' }, { op: '-', text: 'b' }];
        const message = { path: 'C:\\p\\a.cs', lines, added: 0, removed: 2, error: null };
        eq(headDiffView(message, { gitKind: 'deleted' }).blocks[0].symbol, CHANGE_ICONS.deleted, 'gitKind deleted: Symbol gelöscht');
        eq(CHANGE_ICONS.deleted, 'deleted', 'Name in ICONS');
        eq([headDiffView(message).blocks[0].symbol, headDiffView(message, {}).blocks[0].symbol, headDiffView(message, { gitKind: 'modified' }).blocks[0].symbol,
            headDiffView(message, { gitKind: null }).blocks[0].symbol], [CHANGE_ICONS.modified, CHANGE_ICONS.modified, CHANGE_ICONS.modified, CHANGE_ICONS.modified],
          'ohne gitKind oder mit anderer Art: Symbol geändert');
        eq(ICONS[headDiffView(message, { gitKind: 'deleted' }).blocks[0].symbol], ICONS.deleted, 'wird zum Symbol der Symbolschrift');
        """);

    [Fact]
    public void Diff_gegen_HEAD_als_Block() => Check("""
        // Plan Stufe 2b, Task 10 (L-C20): git-diff { path, lines, error } in derselben Form wie changeView.
        const lines = [{ op: '@', text: '@@ -3,2 +4,3 @@ class A' }, { op: ' ', text: 'a' }, { op: '-', text: 'b' },
          { op: '+', text: 'c' }, { op: '+', text: 'd' }, { op: '@', text: '@@ -20 +22 @@' }, { op: '+', text: 'e' }];
        const v = headDiffView({ path: 'C:\\p\\a.cs', lines, error: null });
        eq([v.empty, v.note, v.level, v.blocks.length], [false, '', 'info', 1], 'ein Block');
        const b = v.blocks[0];
        eq([b.symbol, b.title, b.meta, b.line], [CHANGE_ICONS.modified, 'Gegen HEAD', '+3 −1', 5], 'Kopf, Zeile: +4 plus eine Kontextzeile vor der ersten Änderung');
        eq(b.rows, [{ text: '@@ -3,2 +4,3 @@ class A', cls: 'hunk' }, { text: ' a', cls: 'ctx' }, { text: '-b', cls: 'del' },
          { text: '+c', cls: 'add' }, { text: '+d', cls: 'add' }, { text: '@@ -20 +22 @@', cls: 'hunk' }, { text: '+e', cls: 'add' }],
          'Zeilen wie in der Detailansicht');
        const empty = headDiffView({ path: 'C:\\p\\a.cs', lines: [], error: null });
        eq([empty.blocks, empty.note, empty.empty, empty.level], [[], 'Keine Änderungen gegen HEAD.', true, 'info'], 'leer ist kein Fehler');
        const failed = headDiffView({ path: 'C:\\p\\a.cs', lines: null, error: 'Der Diff gegen HEAD ist nicht verfügbar.' });
        eq([failed.blocks, failed.note, failed.empty, failed.level],
           [[], 'Kein Diff gegen HEAD: Der Diff gegen HEAD ist nicht verfügbar.', true, 'warn'], 'Fehler mit dem Satz des Hosts');
        eq(headDiffView({ path: 'x', lines: [{ op: '@', text: 'Binärdatei: kein Text-Diff' }], error: null }).blocks[0].line, 1, 'ohne Abschnitt: Zeile 1');
        eq(headDiffView({ path: 'x', lines: [{ op: '@', text: '@@ -1,3 +0,0 @@' }, { op: '-', text: 'x' }] }).blocks[0].line, 1, 'gelöscht: Zeile 1');
        // Lauf mit echtem Claude: git diff und Claude liefern drei Kontextzeilen vor der Änderung.
        const ctx = [{ op: '@', text: '@@ -117,7 +117,7 @@' }, { op: ' ', text: 'zeile 117' }, { op: ' ', text: 'zeile 118' }, { op: ' ', text: 'zeile 119' },
          { op: '-', text: 'zeile 120' }, { op: '+', text: 'zeile 120 geändert' }, { op: ' ', text: 'zeile 121' }];
        eq(headDiffView({ path: 'x', lines: ctx, error: null }).blocks[0].line, 120, 'drei Kontextzeilen: erste geänderte Zeile');
        eq(headDiffView({ path: 'x', lines: [{ op: '@', text: '@@ -5,2 +5,2 @@' }, { op: ' ', text: 'a' }, { op: ' ', text: 'b' }], error: null }).blocks[0].line, 5, 'nur Kontext: +c');
        eq(headDiffView(null).note, 'Keine Änderungen gegen HEAD.', 'ohne Nachricht');
        """);

    [Fact]
    public void Diff_gegen_HEAD_zählt_mit_den_Zahlen_des_Hosts() => Check("""
        // Stufen-Review C, W1: Der Host kürzt git-diff auf 300 Einträge (Abschnittskopf, 298 Zeilen, Hinweis „… n weitere
        // Zeilen“) und zählt added/removed über den ganzen Diff; der Kopf des Blocks zeigt diese Zahlen, nicht die der
        // gelieferten Zeilen. Fehlen sie (alter Host) oder sind sie keine ganzen Zahlen ≥ 0, zählt die Seite selbst.
        const lines = [{ op: '@', text: '@@ -1,400 +1,400 @@' }];
        for (let i = 0; i < 298; i++) lines.push({ op: '-', text: 'alt ' + i });
        lines.push({ op: '@', text: '… 502 weitere Zeilen' });
        eq(lines.length, 300, 'gekürzt wie DiffBuilder.Limit');
        const full = headDiffView({ path: 'C:\\p\\neu.cs', lines, added: 400, removed: 400, error: null });
        eq([full.blocks[0].title, full.blocks[0].meta, full.blocks[0].line, full.blocks[0].rows.length],
           ['Gegen HEAD', '+400 −400', 1, 300], 'Zahlen des Hosts');
        eq(headDiffView({ path: 'x', lines, error: null }).blocks[0].meta, '+0 −298', 'alter Host: gezählt');
        for (const bad of [[-1, 4], [1.5, 2], ['400', 400], [null, 400], [400, undefined]])
          eq(headDiffView({ path: 'x', lines, added: bad[0], removed: bad[1] }).blocks[0].meta, '+0 −298', 'ungültig: gezählt ' + JSON.stringify(bad));
        eq(headDiffView({ path: 'x', lines: [], added: 0, removed: 0, error: null }).note, 'Keine Änderungen gegen HEAD.', 'leer bleibt leer');
        """);

    [Fact]
    public void Quellen_der_Änderungen() => Check("""
        // Plan Stufe 2b, Task 10: „In der Sitzung | Gegen HEAD“ nur, wenn beide gehen; „Gegen HEAD“ nur mit git ok und nicht
        // für nicht verfolgte Dateien (der Diff wäre leer); „Änderungen“ auch für Dateien, die nur git als geändert kennt.
        const q = x => changeSources({ hasChanges: false, gitOk: true, gitKind: null, current: 'session', ...x });
        eq(q({ hasChanges: true }), { both: true, offer: true, source: 'session' }, 'beide');
        eq(q({ hasChanges: true, gitOk: false }), { both: false, offer: true, source: 'session' }, 'ohne git nur die Sitzung');
        eq(q({ hasChanges: true, gitKind: 'untracked' }), { both: false, offer: true, source: 'session' }, 'nicht verfolgt: kein HEAD');
        eq(q({ gitKind: 'modified' }), { both: false, offer: true, source: 'head' }, 'nur git kennt die Änderung: Gegen HEAD');
        eq(q({ gitKind: 'untracked' }), { both: false, offer: false, source: 'session' }, 'nur nicht verfolgt: nichts anzubieten');
        eq(q({}), { both: false, offer: false, source: 'session' }, 'ohne Änderung');
        eq(q({ current: 'head' }).source, 'head', 'gewählte Quelle bleibt');
        eq(q({ current: 'head', hasChanges: true, gitOk: false }).source, 'session', 'HEAD nicht mehr möglich, Sitzung schon');
        eq(q({ current: 'head', gitOk: false }).source, 'head', 'keine andere Quelle: bleibt');
        eq(changeSources(undefined), { both: false, offer: false, source: 'session' }, 'ohne Angaben');
        """);

    [Fact]
    public void Uhrzeit_der_Änderungen() => Check("""
        const now = new Date(2026, 9, 24, 18, 5).getTime();
        eq(formatChangeTime(new Date(2026, 9, 24, 9, 7).getTime(), now), '09:07', 'heute: nur die Uhrzeit');
        eq(formatChangeTime(new Date(2026, 9, 23, 23, 59).getTime(), now), '23.10. 23:59', 'gestern: Tag und Monat');
        eq(formatChangeTime(new Date(2025, 0, 2, 3, 4).getTime(), now), '02.01. 03:04', 'anderes Jahr');
        eq(formatChangeTime('2026-10-24T16:05:00Z', Date.parse('2026-10-24T16:05:00Z')).length, 5, 'ISO-Zeit mit Zone');
        eq([formatChangeTime('kaputt', now), formatChangeTime(null, now)], ['', ''], 'ohne gültige Zeit');
        """);

    // Umbruchzeichen mitten in der Zeile (CSS bricht bei den Unicode-Klassen BK, CR und NL immer um)
    // erscheinen als Steuerbild gleicher Länge – Nummern, Lesestelle und Treffer bleiben an ihrer Zeile.
    [Fact]
    public void Umbruchzeichen_in_der_Zeile_als_Steuerbilder() => Check("""
        const raw = 'a\rb\u000bc\u000cd\u0085e\u2028f\u2029g';
        const shown = breakPictures(raw);
        eq([shown, shown.length], ['a\u240db\u240bc\u240cd\u2424e\u2424f\u2424g', raw.length], 'Steuerbilder, gleiche UTF-16-Länge');
        eq(breakPictures('a\u0000b\u001b[1m\tc'), 'a\u0000b\u001b[1m\tc', 'andere Steuerzeichen bleiben');
        eq([breakPictures(''), breakPictures('ohne')], ['', 'ohne'], 'leer und ohne Umbruchzeichen');
        """);

    // Suche in der Markdown-Vorschau: Treffer über die Textknoten des Rahmens hinweg
    // (**Pl**an), Ende ausschließlich im Knoten des letzten Zeichens, leere Knoten übersprungen.
    [Fact]
    public void Treffer_über_Knotengrenzen() => Check("""
        eq(findInSegments(['Plan ', 'neu', ' und PLAN'], 'plan'), [
          { startIndex: 0, startOffset: 0, endIndex: 0, endOffset: 4 }, { startIndex: 2, startOffset: 5, endIndex: 2, endOffset: 9 }], 'zwei Treffer');
        eq(findInSegments(['Pl', '', 'an'], 'plan'), [{ startIndex: 0, startOffset: 0, endIndex: 2, endOffset: 2 }], 'über einen leeren Knoten');
        eq(findInSegments(['ab', 'c'], 'bc'), [{ startIndex: 0, startOffset: 1, endIndex: 1, endOffset: 1 }], 'Anfang mitten im Knoten');
        eq(findInSegments(['ab', 'cd'], 'c'), [{ startIndex: 1, startOffset: 0, endIndex: 1, endOffset: 1 }], 'an der Grenze: Anfang des nächsten Knotens');
        eq(findInSegments(['aaaa'], 'aa').length, 2, 'ohne Überlappung');
        eq([findInSegments(['Plan'], ''), findInSegments(null, 'a'), findInSegments([], 'a')], [[], [], []], 'leer');
        eq(findInSegments(['ÄÖÜ Straße'], 'straße'), [{ startIndex: 0, startOffset: 4, endIndex: 0, endOffset: 10 }], 'Umlaute, ß');
        eq(findInSegments(['a'.repeat(5000), 'a'.repeat(5001)], 'A').length, FIND_MAX_HITS, 'höchstens FIND_MAX_HITS');
        """);

    /// <summary>Größen, Hinweis für große Dateien und Änderungen in Englisch.</summary>
    [Fact]
    public void Texte_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C", "preview-text.js", "icons.js").Check("""
        eq([formatBytes(1), formatBytes(512), formatBytes(1536)], ['1 byte', '512 bytes', '1.5 KB'], 'Größen');
        eq(truncationNote({ truncated: true, totalBytes: 2048, firstLine: 7 }), 'Large file (2.0 KB): only the end is shown, from line 7.', 'große Datei');
        eq(Object.values(CHANGE_KIND_TEXT), ['newly created', 'changed', 'staged', 'deleted'], 'Arten');
        const empty = changeView({ path: 'x', changes: [], truncated: false }, () => '');
        eq(empty.note, 'No saved changes from this session.', 'leer');
        const cut = changeView({ path: 'x', truncated: true, changes: [{ kind: 'modified', at: 'x', added: 1, removed: 0, diff: [] }] }, () => '');
        eq([cut.note, cut.blocks[0].title], ['Older changes are not saved (at most 20 per file).', 'Unknown'], 'gekürzt, ohne Name');
        eq(headDiffView({ path: 'x', lines: [], error: null }).note, 'No changes against HEAD.', 'kein Diff');
        eq(headDiffView({ path: 'x', lines: null, error: 'boom' }).note, 'No diff against HEAD: boom', 'Fehler');
        eq(headDiffView({ path: 'x', error: null, lines: [{ op: '+', text: 'a' }] }).blocks[0].title, 'Against HEAD', 'Titel des Blocks');
        """);
}
