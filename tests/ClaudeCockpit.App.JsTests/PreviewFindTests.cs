// PreviewFindTests.cs – Tests für preview-find.js (Suche in einem Vorschau-Reiter) an einem Schein-DOM
// Zweck: hält die Suche im Reiter fest, unabhängig von der Ansicht:
//        Leiste wie #search-bar (role="search", Name des Reiters), open(query) belegt vor und sucht, Zähler „n von m“,
//        Markierungen über die CSS Custom Highlight API (Schein-API; aktiver Treffer mit priority 1), Bildlauf über
//        die Quelle der Ansicht nur im gezeigten Reiter, Eingabe/Umschalt+Eingabe, neue Suche ab der obersten Zeile,
//        refresh() nach neuem Inhalt mit gleichem aktiven Treffer, Esc schließt (onClosed, sonst Fokus in body),
//        close() meldet, ob offen war; ein verdeckter Reiter lässt die Markierungen unberührt;
//        eine Ansicht mit eigener Suche.
//        Aus PreviewPaneTests ausgelagert; die Wege über den Reiter
//        (Zeigen, Neuladen, vorbelegte Suche) prüft weiter PreviewPaneTests. Schein-DOM nach PreviewPaneTests (eigene
//        Kopie: value/select, Highlight und CSS.highlights). query (Suchbegriff der offenen Suche).
//        open(query, { keepView: true }) rollt nicht – erster ganz sichtbarer Treffer, sonst
//        der nächste nach der Lesestelle; das erste „Weiter“ zeigt ihn.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class PreviewFindTests
{
    private const string FakeDom = """
        class FakeText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
          contains(other) { return other === this; }
        }
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = ''; this.value = '';
          }
          append(...nodes) { for (const n of nodes) { const c = typeof n === 'object' ? n : new FakeText(n); c.parentNode = this; this.childNodes.push(c); } }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { for (const c of this.childNodes) c.parentNode = null; this.childNodes = []; if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          fire(type, ev = {}) {
            const e = Object.assign({ target: this, prevented: false, preventDefault() { this.prevented = true; }, stopPropagation() {} }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() { document.activeElement = this; }
          select() {}
        }
        globalThis.Highlight = class { constructor() { this.ranges = []; this.priority = 0; } add(r) { this.ranges.push(r); } };
        globalThis.CSS = { highlights: new Map() };
        globalThis.document = {
          body: new FakeElement('body'),
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
        };
        const marked = name => CSS.highlights.has(name) ? CSS.highlights.get(name).ranges.map(r => r.text) : null;
        // Quelle einer Ansicht: Zeilen { no, text }, Bereich = Text des Treffers, Bildlauf mitgeschrieben.
        const fakeSource = text => {
          const src = {
            lines: text.split('\n').map((t, i) => ({ no: i + 1, text: t })),
            revealed: [],
            rangeFor: hit => ({ line: hit.line, text: src.lines[hit.line - 1].text.slice(hit.start, hit.start + hit.length) }),
            reveal: (hit, range) => { src.revealed.push([hit.line, range.text]); },
          };
          return src;
        };
        const parts = find => {
          const [input, count, previous, next, close] = find.bar.childNodes;
          return { input, count, previous, next, close };
        };

        """;

    private static void Check(string body) => JsModule.Load("preview-find.js").Check(FakeDom + body);

    [Fact]
    public void Suche_mit_Zähler_Markierungen_und_Bildlauf() => Check("""
        let source = fakeSource('Zeile eins\nzwei ZEILE\nnichts');
        let shown = true;
        let top = 1;
        let closed = 0;
        const find = createPreviewFind({ name: 'notes.txt', isShown: () => shown, source: () => source, topLine: () => top, onClosed: () => closed++ });
        const { input, count } = parts(find);
        eq([find.bar.hidden, find.isOpen, find.close(), find.bar.getAttribute('role'), find.bar.getAttribute('aria-label'), find.bar.className],
           [true, false, false, 'search', 'In notes.txt suchen', 'search-bar preview__find'], 'zu, nichts zu schließen');
        find.open('zeile');
        eq([find.isOpen, input.value, count.textContent, document.activeElement === input], [true, 'zeile', '1 von 2', true], 'vorbelegt, erster Treffer');
        eq([marked('preview-find'), marked('preview-find-active'), CSS.highlights.get('preview-find-active').priority], [['Zeile', 'ZEILE'], ['Zeile'], 1], 'Markierungen');
        eq(source.revealed, [[1, 'Zeile']], 'Bildlauf über die Quelle');
        input.fire('keydown', { key: 'Enter', shiftKey: false, isComposing: false });
        eq([count.textContent, marked('preview-find-active')], ['2 von 2', ['ZEILE']], 'Eingabe: nächster Treffer');
        input.fire('keydown', { key: 'Enter', shiftKey: true, isComposing: false });
        eq(count.textContent, '1 von 2', 'Umschalt+Eingabe: voriger Treffer');
        input.fire('keydown', { key: 'Enter', shiftKey: false, isComposing: false });

        source = fakeSource('Zeile eins\nzwei ZEILE\nnoch eine zeile');
        find.refresh();
        eq([count.textContent, marked('preview-find')], ['2 von 3', ['Zeile', 'ZEILE', 'zeile']], 'neuer Inhalt: neu gesucht, aktiver Treffer bleibt');

        top = 3;
        input.value = 'zwei';
        input.fire('input');
        input.value = 'zeile';
        input.fire('input');
        eq(count.textContent, '2 von 3', 'Weitersuchen beim Tippen bleibt am aktiven Treffer (oder dem nächsten danach)');
        input.fire('keydown', { key: 'Escape', shiftKey: false, isComposing: false });
        find.open();
        eq([count.textContent, input.value], ['3 von 3', 'zeile'], 'neue Suche beginnt bei der obersten Zeile; open() ohne Text behält ihn');

        shown = false;
        const before = source.revealed.length;
        input.fire('keydown', { key: 'Enter', shiftKey: false, isComposing: false });
        eq([source.revealed.length, marked('preview-find')], [before, ['Zeile', 'ZEILE', 'zeile']], 'verdeckt: kein Bildlauf, Markierungen (die eines anderen Reiters) unberührt');
        find.refresh();
        eq(marked('preview-find'), ['Zeile', 'ZEILE', 'zeile'], 'verdeckt neu gesucht: Markierungen unberührt (Review Task 7, W2)');
        shown = true;
        find.paint();
        input.fire('keydown', { key: 'Escape', shiftKey: false, isComposing: false });
        eq([find.bar.hidden, find.isOpen, CSS.highlights.has('preview-find'), CSS.highlights.has('preview-find-active'), count.textContent, closed],
           [true, false, false, false, '', 2], 'Esc: zu, Markierungen weg, onClosed');
        find.open('nichts da');
        eq([count.textContent, find.close(), find.isOpen, closed], ['Keine Treffer', true, false, 3], 'close() meldet die offene Suche');
        """);

    // Markdown-Vorschau: Die Ansicht im Rahmen sucht selbst (Textknoten des Rahmens, eigenes
    // Register der Markierungen); die Leiste reicht Suchtext, Richtung und Tippen durch und zeigt das Ergebnis.
    [Fact]
    public void Ansicht_sucht_selbst() => Check("""
        const calls = [];
        let result = { resultIndex: 0, resultCount: 2 };
        const own = {
          find: (query, options) => { calls.push(['find', query, options.direction, options.incremental]); return result; },
          refreshFind: query => { calls.push(['refresh', query]); return { resultIndex: 1, resultCount: 5 }; },
          clearFind: () => calls.push(['clear']),
        };
        let closed = 0;
        CSS.highlights.set('preview-find', new Highlight());
        const find = createPreviewFind({ name: 'plan.md', isShown: () => true, source: () => own, onClosed: () => closed++ });
        const { input, count } = parts(find);
        find.refresh();
        eq(calls, [], 'zu: kein Neusuchen');
        find.open('plan');
        eq([calls.at(-1), count.textContent, CSS.highlights.has('preview-find')], [['find', 'plan', 1, true], '1 von 2', false],
           'Öffnen: Suche der Ansicht (beim Tippen), Zähler, Markierungen der Seite weg');
        result = { resultIndex: 1, resultCount: 2 };
        input.fire('keydown', { key: 'Enter', shiftKey: false, isComposing: false });
        input.fire('keydown', { key: 'Enter', shiftKey: true, isComposing: false });
        eq([calls.slice(-2), count.textContent], [[['find', 'plan', 1, false], ['find', 'plan', -1, false]], '2 von 2'], 'Weiter, Zurück');
        find.refresh();
        eq([calls.at(-1), count.textContent], [['refresh', 'plan'], '2 von 5'], 'Neu laden: neu gesucht über die Ansicht');
        input.value = '';
        input.fire('input');
        eq([calls.at(-1), count.textContent], [['clear'], ''], 'leeres Feld: Markierungen der Ansicht weg');
        input.value = 'x';
        input.fire('input');
        input.fire('keydown', { key: 'Escape', shiftKey: false, isComposing: false });
        eq([calls.at(-1), closed, find.isOpen], [['clear'], 1, false], 'Esc: Markierungen weg, onClosed');
        find.refresh();
        eq(calls.at(-1), ['clear'], 'zu: refresh sucht nicht');
        """);

    [Fact]
    public void Ohne_Inhalt_und_ohne_onClosed() => Check("""
        const body = new FakeElement('div');
        const find = createPreviewFind({ name: 'leer.txt', body, isShown: () => true, source: () => null });
        const { input, count } = parts(find);
        find.open('x');
        eq([count.textContent, CSS.highlights.has('preview-find')], ['Keine Treffer', false], 'ohne Ansicht: keine Treffer');
        input.fire('keydown', { key: 'Escape', shiftKey: false, isComposing: false });
        eq(document.activeElement === body, true, 'ohne onClosed: Fokus in den Inhalt');
        clearPreviewHighlights();
        eq(CSS.highlights.size, 0, 'clearPreviewHighlights');
        """);

    // Beim Abdocken geht der Suchbegriff der offenen Suche mit (state.query).
    [Fact]
    public void Suchbegriff_der_offenen_Suche() => Check("""
        const find = createPreviewFind({ name: 'notes.txt', isShown: () => true, source: () => fakeSource('Zeile eins\nzwei') });
        const { input } = parts(find);
        eq(find.query, '', 'zu: leer');
        find.open('Zeile');
        eq(find.query, 'Zeile', 'offen: Text der Suche');
        input.value = 'zwei';
        input.fire('input');
        eq(find.query, 'zwei', 'getippt');
        find.close();
        eq(find.query, '', 'geschlossen: leer');
        find.open();
        eq(find.query, 'zwei', 'wieder offen: das Feld behält den Text');
        """);

    // open(query, { keepView: true }) – die mitgegebene Suche aus einem
    // Zustand mit Lesestelle (Ab- und Andocken) – rollt nicht: aktiv ist der erste ganz sichtbare Treffer, ohne einen
    // der nächste ab der obersten sichtbaren Zeile (danach keiner: von vorn); das erste „Weiter“ zeigt dann diesen,
    // statt ihn zu überspringen. Ohne keepView (Strg+F, Inhaltstreffer) wie bisher ab topLine() mit Bildlauf.
    [Fact]
    public void Mitgegebene_Suche_rollt_nicht() => Check("""
        const source = fakeSource(Array.from({ length: 30 }, (_, i) => 'Zeile ' + (i + 1)).join('\n'));
        let view = { first: 10, last: 14 }; // 10 und 14 angeschnitten, 11–13 ganz im Blick
        source.visibleLines = () => view;
        source.isVisible = hit => hit.line > view.first && hit.line < view.last;
        const find = createPreviewFind({ name: 'notes.txt', isShown: () => true, source: () => source, topLine: () => view.first });
        const { input, count } = parts(find);
        const enter = (shiftKey = false) => input.fire('keydown', { key: 'Enter', shiftKey, isComposing: false });
        find.open('zeile', { keepView: true });
        eq([find.isOpen, document.activeElement === input, count.textContent, marked('preview-find').length, source.revealed],
           [true, true, '11 von 30', 30, []], 'erster ganz sichtbarer Treffer (Zeile 11), markiert, kein Bildlauf');
        enter();
        eq([count.textContent, source.revealed], ['12 von 30', [[12, 'Zeile']]], 'Weiter: nächster Treffer wie sonst');
        find.close();

        let before = source.revealed.length;
        find.open('zeile 2', { keepView: true });
        eq([count.textContent, source.revealed.length - before], ['2 von 11', 0], 'keiner im Blick: der nächste nach der Lesestelle (Zeile 20), kein Bildlauf');
        enter();
        eq([count.textContent, source.revealed.at(-1)], ['2 von 11', [20, 'Zeile 2']], 'erstes Weiter rollt zu diesem Treffer, ohne ihn zu überspringen');
        enter();
        eq([count.textContent, source.revealed.at(-1)], ['3 von 11', [21, 'Zeile 2']], 'danach weiter wie sonst');
        find.close();

        find.open('zeile 2', { keepView: true });
        view = { first: 18, last: 24 }; // von Hand hingerollt: Zeile 20 ganz im Blick
        enter();
        eq([count.textContent, source.revealed.at(-1)], ['3 von 11', [21, 'Zeile 2']], 'inzwischen im Blick: Weiter geht zum nächsten');
        find.close();

        view = { first: 10, last: 14 };
        find.open('zeile 2', { keepView: true });
        enter(true);
        eq([count.textContent, source.revealed.at(-1)], ['1 von 11', [2, 'Zeile 2']], 'Zurück: der Treffer vor der Lesestelle (Zeile 2)');
        find.close();

        view = { first: 25, last: 30 };
        before = source.revealed.length;
        find.open('zeile 1', { keepView: true });
        eq([count.textContent, source.revealed.length - before], ['1 von 11', 0], 'nach der Lesestelle keiner: von vorn, kein Bildlauf');
        find.close();
        find.open('zeile');
        eq([count.textContent, source.revealed.at(-1)], ['25 von 30', [25, 'Zeile']], 'ohne keepView (Strg+F, Inhaltstreffer): ab topLine() mit Bildlauf');
        find.close();

        delete source.visibleLines;
        delete source.isVisible;
        view = { first: 10, last: 14 };
        before = source.revealed.length;
        find.open('zeile', { keepView: true });
        eq([count.textContent, source.revealed.length - before], ['10 von 30', 0], 'Quelle ohne Blick: ab topLine(), ohne Bildlauf');
        enter();
        eq([count.textContent, source.revealed.at(-1)], ['10 von 30', [10, 'Zeile']], 'erstes Weiter zeigt ihn');

        const calls = [];
        const own = {
          find: (query, options) => { calls.push([query, options.direction, options.incremental, options.keepView === true]); return { resultIndex: 0, resultCount: 1 }; },
          refreshFind: () => ({ resultIndex: 0, resultCount: 1 }),
          clearFind: () => {},
        };
        const md = createPreviewFind({ name: 'plan.md', isShown: () => true, source: () => own });
        md.open('plan', { keepView: true });
        parts(md).input.fire('keydown', { key: 'Enter', shiftKey: false, isComposing: false });
        eq(calls, [['plan', 1, true, true], ['plan', 1, false, false]], 'Ansicht mit eigener Suche: keepView nur beim Öffnen weitergereicht');
        """);

    /// <summary>Beschriftungen der Suche im Reiter in Englisch (Knöpfe aus searchTexts.bar).</summary>
    [Fact]
    public void Suche_in_der_Vorschau_englisch() => JsModule.LoadWithQuery("?lang=en", "preview-find.js").Check(FakeDom + """
        const source = fakeSource('Zeile eins\nzwei ZEILE\nnichts');
        const find = createPreviewFind({ name: 'notes.txt', isShown: () => true, source: () => source, topLine: () => 1 });
        const { input, count } = parts(find);
        eq([find.bar.getAttribute('aria-label'), input.getAttribute('placeholder'), input.getAttribute('aria-label')], ['Search in notes.txt', 'Search', 'Search text'], 'Leiste und Feld');
        find.open('zeile');
        eq(count.textContent, '1 of 2', 'Zähler');
        const buttons = find.bar.childNodes.filter(n => n.tagName === 'BUTTON');
        eq(buttons.map(b => [b.getAttribute('aria-label'), b.getAttribute('title')]),
           [['Previous match', 'Previous (Shift+Enter)'], ['Next match', 'Next (Enter)'], ['Close search', 'Close (Esc)']], 'Knöpfe');
        input.value = 'zzz';
        input.fire('keydown', { key: 'Enter', shiftKey: false, isComposing: false });
        eq(count.textContent, 'No matches', 'keine Treffer');
        """);
}
