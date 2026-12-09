// PathLinksTests.cs – Tests für path-links.js (Pfade im Terminaltext als Links, Anfragen an den Host)
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class PathLinksTests
{
    private const string Fakes = """
        function fakeCell(ch, w) { return { getChars: () => ch, getWidth: () => w }; }
        function fakeLine(text, wrapped, cols) {
          const cells = [];
          for (const ch of text) {
            const wide = ch.codePointAt(0) > 0x2E80;
            cells.push(fakeCell(ch, wide ? 2 : 1));
            if (wide) cells.push(fakeCell('', 0));
          }
          while (cells.length < cols) cells.push(fakeCell('', 1));
          return { isWrapped: wrapped, length: cols, getCell: x => cells[x] };
        }
        function fakeTerm(rows, cols) {
          return { cols, buffer: { active: { getLine: y => (y >= 0 && y < rows.length) ? fakeLine(rows[y].t, !!rows[y].w, cols) : undefined } } };
        }
        // Anbieter mit Attrappe; time ist die „Uhr“ des Tests.
        function make(rows, cols = 80) {
          const sent = [], acts = [], hovers = [], time = { t: 1000 };
          const p = createPathLinkProvider({
            term: fakeTerm(rows, cols), send: (type, fields) => sent.push({ type, ...fields }), now: () => time.t,
            activate: (event, text, kind) => acts.push({ text, kind }),
            onHover: (event, link) => hovers.push(link.text),
          });
          return { p, sent, acts, hovers, time };
        }
        // Fragt Zeile y (1-basiert) an und liefert die Antworten des Rückrufs (leer, solange er nicht kam).
        function ask(h, y) {
          const calls = [];
          h.p.provider.provideLinks(y, links => calls.push(links));
          return calls;
        }
        function answer(h, index, kinds) {
          const m = h.sent[index];
          h.p.receive({ id: m.id, items: m.items.map((text, i) => ({ text, kind: kinds[i] ?? null })) });
        }
        """;

    private static void Check(string body) => JsModule.Load("links.js", "path-links.js").Check(Fakes + "\n" + body);

    [Fact]
    public void Vor_der_Antwort_kein_Link() => Check("""
        const h = make([{ t: 'Plan unter docs/plan.md.' }]);
        const calls = ask(h, 1);
        eq(calls, [], 'der Rückruf kommt erst mit der Antwort: bis dahin kein Link');
        eq(h.sent.length, 1, 'eine Anfrage');
        eq([h.sent[0].type, h.sent[0].items, Number.isInteger(h.sent[0].id) && h.sent[0].id >= 1], ['link-check', ['docs/plan.md'], true],
           'Typ, Pfadtext, Kennung ≥ 1');
        """);

    // Ist die logische Zeile länger als MAX_LOGICAL_ROWS, ist ihr Anfang bzw. Ende abgeschnitten; ein
    // Kandidat im ersten bzw. letzten Wort wäre ein Teilstück und wird nie angefragt.
    [Fact]
    public void An_der_Kappung_nie_ein_Teilstueck() => Check("""
        const rows = (n, last) => {
          const r = [{ t: 'ab/cd/ef/g' }];
          for (let i = 1; i < n - 1; i++) r.push({ t: 'hi/jk/lm/n', w: true });
          r.push({ t: last, w: true });
          return r;
        };
        let h = make(rows(5, 'x/plan.md'), 10);
        ask(h, 5);
        eq(h.sent.map(m => m.items), [['ab/cd/ef/g' + 'hi/jk/lm/n'.repeat(3) + 'x/plan.md']], 'ohne Kappung: der ganze Pfad über fünf Zeilen');

        h = make(rows(23, 'x/plan.md'), 10);
        let calls = ask(h, 23);
        eq([h.sent.length, calls.length, calls[0] === undefined], [0, 1, true], 'Anfang abgeschnitten: keine Anfrage, kein Link');
        calls = ask(h, 1);
        eq([h.sent.length, calls.length, calls[0] === undefined], [0, 1, true], 'Ende abgeschnitten: keine Anfrage, kein Link');

        h = make(rows(23, 'q a/b.md'), 10);
        ask(h, 23);
        eq(h.sent.map(m => m.items), [['a/b.md']], 'Anfang abgeschnitten: nur das erste Wort fällt weg');
        """);

    [Fact]
    public void Antwort_ohne_Art_ist_kein_Link() => Check("""
        const h = make([{ t: 'Plan unter docs/plan.md.' }]);
        const calls = ask(h, 1);
        answer(h, 0, [null]);
        eq(calls, [undefined], 'kind null: kein Link');
        """);

    [Fact]
    public void Markdown_ein_Link_mit_Hinweis() => Check("""
        const h = make([{ t: 'Plan unter docs/plan.md.' }]);
        const calls = ask(h, 1);
        answer(h, 0, ['markdown']);
        eq(calls.length, 1, 'ein Rückruf');
        const links = calls[0];
        eq(links.length, 1, 'genau ein Link');
        eq([links[0].text, links[0].kind, links[0].hint], ['docs/plan.md', 'markdown', 'Strg+Klick öffnet die Vorschau'], 'Text, Art, Hinweis');
        eq(links[0].range, { start: { x: 12, y: 1 }, end: { x: 23, y: 1 } }, 'Bereich in Zellen, 1-basiert, Ende eingeschlossen');
        eq(links[0].decorations, { pointerCursor: true, underline: true }, 'Unterstreichung und Hand-Zeiger');
        links[0].hover({}, 'docs/plan.md');
        eq(h.hovers, ['docs/plan.md'], 'Überfahren meldet den Link');
        links[0].activate({ ctrlKey: true }, 'docs/plan.md');
        eq(h.acts, [{ text: 'docs/plan.md', kind: 'markdown' }], 'Aktivieren meldet Text und Art');
        """);

    [Fact]
    public void Hinweis_nach_Art_und_Einstellung() => Check("""
        const sent = [];
        const p = createPathLinkProvider({
          term: fakeTerm([{ t: 'a docs/x.md und src/App.cs und src/' }], 80), send: (t, f) => sent.push(f), activate: () => {},
          hintFor: kind => linkActionText(kind, { fileAction: 'explorer', precedence: false, fullscreen: true }),
        });
        let links = null;
        p.provider.provideLinks(1, l => { links = l; });
        p.receive({ id: sent[0].id, items: sent[0].items.map((text, i) => ({ text, kind: ['markdown', 'file', 'folder'][i] })) });
        eq(links.map(l => l.hint), [
          'Strg+Umschalt+Klick öffnet die Vorschau', 'Strg+Umschalt+Klick öffnet im Explorer', 'Strg+Umschalt+Klick öffnet den Ordner im Explorer',
        ], 'hintFor bestimmt den Hinweis');
        """);

    [Fact]
    public void Dieselbe_Zeile_zweimal_in_3_s_eine_Anfrage() => Check("""
        const h = make([{ t: 'Plan unter docs/plan.md.' }]);
        const first = ask(h, 1);
        answer(h, 0, ['markdown']);
        h.time.t += 2900;
        const second = ask(h, 1);
        eq(h.sent.length, 1, 'zweites Überfahren innerhalb von 3 s: keine neue Anfrage');
        eq(second.length, 1, 'die Antwort kam sofort aus dem Zwischenspeicher');
        eq(second[0].length, 1, 'mit dem Link');
        h.time.t += 200;
        ask(h, 1);
        eq(h.sent.length, 2, 'nach 3 s wird neu gefragt (eine neu angelegte Datei wird klickbar)');
        """);

    [Fact]
    public void Fehlschlag_wird_auch_zwischengespeichert() => Check("""
        const h = make([{ t: 'siehe docs/fehlt.md' }]);
        ask(h, 1);
        answer(h, 0, [null]);
        h.time.t += 1000;
        const again = ask(h, 1);
        eq([h.sent.length, again], [1, [undefined]], 'kein neues Fragen, weiter kein Link');
        """);

    [Fact]
    public void Offene_Anfrage_wird_geteilt() => Check("""
        const h = make([{ t: 'Plan unter docs/plan.md.' }]);
        const a = ask(h, 1);
        const b = ask(h, 1);
        eq(h.sent.length, 1, 'zweimal überfahren, solange die Antwort fehlt: eine Anfrage');
        answer(h, 0, ['markdown']);
        eq([a.length, b.length, a[0].length, b[0].length], [1, 1, 1, 1], 'beide Rückrufe bekommen den Link');
        """);

    [Fact]
    public void Viele_Zeilen_schnell_überfahren_höchstens_eine_offene_Anfrage_je_Zeile() => Check("""
        const rows = [];
        for (let i = 0; i < 50; i++) rows.push({ t: `Datei docs/seite${i}.md hier` });
        const h = make(rows);
        for (let pass = 0; pass < 2; pass++) for (let y = 1; y <= 50; y++) ask(h, y);
        const texts = h.sent.flatMap(m => m.items);
        eq(new Set(texts).size, texts.length, 'kein Text wird zweimal gleichzeitig offen angefragt');
        eq(h.sent.length <= 6, true, 'höchstens sechs Anfragen offen, keine Flut');
        // Nach den Antworten sind die nächsten Zeilen dran.
        for (let i = 0; i < h.sent.length; i++) answer(h, i, ['markdown']);
        const before = h.sent.length;
        ask(h, 40);
        eq(h.sent.length > before, true, 'danach wird wieder gefragt');
        """);

    [Fact]
    public void Umbruch_nur_der_ganze_Pfad() => Check("""
        // 20 Spalten: „Siehe docs/lang/plan“ + Umbruch + „ung.md ok“ – der Pfad docs/lang/planung.md liegt über zwei Zeilen.
        const h = make([{ t: 'Siehe docs/lang/plan' }, { t: 'ung.md ok', w: true }], 20);
        const calls = ask(h, 2);
        eq(h.sent.map(m => m.items), [['docs/lang/planung.md']], 'nur der ganze Pfad wird angefragt, nie ein Teilstück');
        answer(h, 0, ['markdown']);
        const link = calls[0][0];
        eq(link.text, 'docs/lang/planung.md', 'der ganze Pfad');
        eq(link.range, { start: { x: 7, y: 1 }, end: { x: 6, y: 2 } }, 'Bereich über beide Zeilen');
        const upper = ask(h, 1);
        eq([h.sent.length, upper[0][0].range], [1, link.range], 'die erste Zeile gibt denselben Link (aus dem Zwischenspeicher)');
        """);

    [Fact]
    public void Umbruch_Teilstück_ohne_Pfad_nie_angefragt() => Check("""
        const h = make([{ t: 'Das sind viele Worte und' }, { t: 'noch mehr Worte', w: true }], 24);
        const calls = ask(h, 2);
        eq([calls, h.sent.length], [[undefined], 0], 'kein Kandidat: sofort kein Link, keine Anfrage');
        """);

    [Fact]
    public void Breite_Zeichen_der_Bereich_stimmt() => Check("""
        const h = make([{ t: '漢字/a.md fertig' }]);
        const calls = ask(h, 1);
        answer(h, 0, ['file']);
        eq(calls[0][0].range, { start: { x: 1, y: 1 }, end: { x: 9, y: 1 } }, 'zwei breite Zeichen belegen vier Zellen');
        """);

    [Fact]
    public void Pfad_mit_Leerzeichen_in_Anführungszeichen_wird_angefragt() => Check("""
        const h = make([{ t: 'Datei "F:\\Meine Projekte\\Prüfung.md" fertig' }]);
        ask(h, 1);
        eq(h.sent[0].items, ['F:\\Meine Projekte\\Prüfung.md'], 'ganzer Pfad');
        const g = make([{ t: 'Datei F:\\Meine Projekte\\Prüfung.md fertig' }]);
        ask(g, 1);
        eq(g.sent[0].items, ['F:\\Meine', 'Projekte\\Prüfung.md'], 'ohne Anführungszeichen am Leerzeichen geschnitten');
        """);

    [Fact]
    public void Grenzen_der_Nachricht() => Check("""
        const many = [];
        for (let i = 0; i < 30; i++) many.push(`docs/a${i}.md`);
        const h = make([{ t: many.join(' ') }], 500);
        ask(h, 1);
        eq(h.sent.length, 1, 'eine Nachricht');
        eq(h.sent[0].items.length <= 20, true, 'höchstens 20 Einträge');
        const long = make([{ t: 'x/' + 'a'.repeat(1100) + '.md' }], 1200);
        const calls = ask(long, 1);
        eq([long.sent.length, calls], [0, [undefined]], 'zu lange Pfade werden nicht gefragt');
        """);

    [Fact]
    public void Unpassende_Antworten_zählen_nicht() => Check("""
        const h = make([{ t: 'Plan unter docs/plan.md.' }]);
        const calls = ask(h, 1);
        h.p.receive({ id: 999, items: [{ text: 'docs/plan.md', kind: 'markdown' }] });
        h.p.receive(null);
        h.p.receive({ id: h.sent[0].id, items: [{ text: 'anderes.md', kind: 'markdown' }, { text: 'docs/plan.md', kind: 'seltsam' }] });
        eq(calls, [undefined], 'unbekannte Kennung, fremder Text und unbekannte Art: kein Link');
        """);

    [Fact]
    public void Antwort_bleibt_aus_nach_5_s_wird_neu_gefragt() => Check("""
        const h = make([{ t: 'Plan unter docs/plan.md.' }]);
        const first = ask(h, 1);
        h.time.t += 5100;
        const second = ask(h, 1);
        eq([h.sent.length, first], [2, [undefined]], 'die verlorene Anfrage ist erledigt, die neue geht hinaus');
        answer(h, 1, ['markdown']);
        eq(second[0].length, 1, 'die neue Antwort gilt');
        """);

    [Fact]
    public void Nach_dem_Freigeben_kein_Link() => Check("""
        const h = make([{ t: 'Plan unter docs/plan.md.' }]);
        const calls = ask(h, 1);
        h.p.dispose();
        answer(h, 0, ['markdown']);
        eq(calls, [undefined], 'nach dispose kein Link');
        eq(ask(h, 1), [undefined], 'und keine neue Anfrage');
        eq(h.sent.length, 1, 'nichts mehr gesendet');
        """);

    [Fact]
    public void Prüfer_für_file_Links_teilt_den_Zwischenspeicher() => Check("""
        const sent = [];
        const checker = createLinkChecker({ send: (t, f) => sent.push(f), now: () => 5 });
        let kinds = null;
        checker.lookupMany(['file:///C:/a.md'], k => { kinds = k; });
        eq(kinds, null, 'vor der Antwort nichts');
        checker.receive({ id: sent[0].id, items: [{ text: 'file:///C:/a.md', kind: 'markdown' }] });
        eq(kinds, ['markdown'], 'Antwort');
        let again = null;
        checker.lookupMany(['file:///C:/a.md', ''], k => { again = k; });
        eq([again, sent.length], [['markdown', null], 1], 'Zwischenspeicher; leerer Text ohne Anfrage');
        """);
}
