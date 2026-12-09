// SearchBarTests.cs – Tests für search-bar.js (searchKeyAction, formatResults, createSearchBar)
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class SearchBarTests
{
    private static void Check(string body) => JsModule.Load("search-bar.js", "icons.js").Check(body);

    [Fact]
    public void SearchKeyAction() => Check("""
        eq([
          searchKeyAction({ key: 'Enter', shiftKey: false }),
          searchKeyAction({ key: 'Enter', shiftKey: true }),
          searchKeyAction({ key: 'Escape' }),
          searchKeyAction({ key: 'a' }),
          searchKeyAction({ key: 'Enter', isComposing: true }),
          searchKeyAction({ key: 'Escape', isComposing: true }),
          searchKeyAction({ key: 'F3', shiftKey: false }),
          searchKeyAction({ key: 'F3', shiftKey: true }),
        ], ['next', 'previous', 'close', null, null, null, 'next', 'previous'], 'Tasten');
        """);

    [Fact]
    public void FormatResults() => Check("""
        eq([
          formatResults({ resultIndex: 2, resultCount: 12 }, 'x'),
          formatResults({ resultIndex: -1, resultCount: 0 }, 'x'),
          formatResults({ resultIndex: -1, resultCount: 5 }, 'x'),
          formatResults({ resultIndex: 0, resultCount: 0 }, ''),
          formatResults(undefined, 'x'),
        ], ['3 von 12', 'Keine Treffer', '5 Treffer', '', ''], 'Texte');
        """);

    private const string FakeBar = """
        function fakeBar() {
          const calls = [];
          const element = (props = {}) => {
            const listeners = {};
            const el = Object.assign({
              value: '', textContent: '',
              addEventListener(type, cb) { (listeners[type] = listeners[type] || []).push(cb); },
              focus() {}, select() {},
            }, props);
            /** Ereignis an die Handler dieses Elements (ohne Weitergabe an Eltern; die Leiste fängt Esc selbst). */
            el.fire = (type, ev = {}) => {
              const e = Object.assign({ type, target: el, defaultPrevented: false }, ev);
              e.preventDefault = () => { e.defaultPrevented = true; };
              e.stopPropagation = () => {};
              for (const cb of listeners[type] || []) cb(e);
              return e;
            };
            return el;
          };
          const elements = {
            bar: element({ hidden: true }), input: element(), count: element(),
            previous: element(), next: element(), close: element(),
            toggle: element({ attrs: {}, setAttribute(n, v) { this.attrs[n] = v; } }),
          };
          const search = {
            next: (q, incremental) => { calls.push(['next', q, incremental]); },
            previous: q => { calls.push(['previous', q]); },
            clear: () => { calls.push(['clear']); },
            close: () => { calls.push(['close']); },
            onResults: cb => { search.results = cb; },
          };
          const triggers = []; // Art des Auslösers je onClosed (Fix 7, Runde 2)
          const ui = createSearchBar(elements, search, { onClosed: t => { calls.push(['onClosed']); triggers.push(t ? t.type : 'ohne'); } });
          return { calls, triggers, elements, search, ui, take: () => calls.splice(0) };
        }
        """;

    [Fact]
    public void Schließen_ruft_close_und_ein_geleertes_Feld_ruft_clear() => Check(FakeBar + "\n" + """
        const b = fakeBar();
        const { bar, input, count } = b.elements;
        b.ui.open();
        eq([bar.hidden, b.take()], [false, []], 'offen; leeres Feld sucht nicht');
        input.value = 'Claude';
        input.fire('input');
        eq(b.take(), [['next', 'Claude', true]], 'Eingabe sucht inkrementell');
        b.search.results({ resultIndex: 0, resultCount: 3 });
        eq(count.textContent, '1 von 3', 'Trefferzahl');

        input.value = '';
        input.fire('input');
        eq(b.take(), [['clear']], 'Feld geleert → clear (die Auswahl bleibt), nicht close');
        eq([count.textContent, bar.hidden], ['', false], 'Zahl leer, die Leiste bleibt offen');
        b.elements.next.fire('click');
        eq(b.take(), [['clear']], 'Weiter bei leerem Feld → clear');

        input.value = 'Claude';
        input.fire('input');
        b.take();
        const esc = input.fire('keydown', { key: 'Escape' });
        eq(b.take(), [['close'], ['onClosed']], 'Esc im Feld → close (wählt den aktiven Treffer aus), dann Fokus ins Terminal');
        eq([bar.hidden, esc.defaultPrevented, count.textContent], [true, true, ''], 'zu, Taste verbraucht, Zahl leer');
        b.ui.close();
        eq(b.take(), [], 'schon zu: kein zweites close');

        b.ui.open();
        eq(b.take(), [['next', 'Claude', true]], 'Öffnen mit Text sucht');
        b.elements.close.fire('click');
        eq(b.take(), [['close'], ['onClosed']], 'Knopf „Schließen“ → close');

        b.ui.open();
        b.take();
        bar.fire('keydown', { key: 'Escape', target: b.elements.next });
        eq(b.take(), [['close'], ['onClosed']], 'Esc auf einem Knopf der Leiste → close');

        b.ui.open();
        b.take();
        b.elements.next.fire('click');
        b.elements.previous.fire('click');
        input.fire('keydown', { key: 'Enter', shiftKey: true });
        eq(b.take(), [['next', 'Claude', false], ['previous', 'Claude'], ['previous', 'Claude']], 'Weiter und Zurück');
        eq(bar.hidden, false, 'Leiste bleibt offen');
        """);

    // Lupe im Feld und die Knöpfe „Vorheriger Treffer“, „Nächster Treffer“, „Suche schließen“ zeichnen
    // ihre Symbole aus ICONS (chevronUp, chevronDown, close, search) in .search-bar__icon statt SVG; ohne Platz (Suche der Vorschau) nichts.
    [Fact]
    public void Symbole_der_Leiste_kommen_aus_ICONS() => Check(FakeBar + "\n" + """
        globalThis.document = { createElement: tag => ({ tagName: tag, className: '', textContent: '', attrs: {},
          setAttribute(k, v) { this.attrs[k] = String(v); } }) };
        const place = () => ({ children: [], textContent: '', replaceChildren(...nodes) { this.children = nodes; } });
        const glyph = node => (node.children.length === 1 ? [node.children[0].className, node.children[0].textContent] : null);
        const b = fakeBar();
        const slots = { lead: place(), previous: place(), next: place(), close: place() };
        const withSlot = (el, slot) => Object.assign(el, { querySelector: sel => (sel === '.search-bar__icon' ? slot : null) });
        withSlot(b.elements.previous, slots.previous); withSlot(b.elements.next, slots.next); withSlot(b.elements.close, slots.close);
        b.elements.bar.querySelector = sel => (sel === '.search-bar__lead' ? slots.lead : null);
        createSearchBar(b.elements, b.search, { onClosed() {} });
        eq([glyph(slots.lead), glyph(slots.previous), glyph(slots.next), glyph(slots.close)],
           [['wb-icon', ICONS.search], ['wb-icon', ICONS.chevronUp], ['wb-icon', ICONS.chevronDown], ['wb-icon', ICONS.close]], 'Symbole aus ICONS');
        """);

    // Der Knopf „Suchen“ meldet „Suche offen“ als aria-expanded.
    [Fact]
    public void Der_Knopf_Suchen_meldet_offen_und_zu() => Check(FakeBar + "\n" + """
        const b = fakeBar();
        const t = b.elements.toggle;
        b.ui.open();
        eq(t.attrs['aria-expanded'], 'true', 'offen');
        b.ui.close();
        eq(t.attrs['aria-expanded'], 'false', 'zu');
        b.ui.open();
        b.elements.input.fire('keydown', { key: 'Escape' });
        eq(t.attrs['aria-expanded'], 'false', 'Esc schließt');
        """);

    // Esc und ✕ mit der Eingabetaste geben onClosed das keydown (beim ✕ ohne Klick
    // des Browsers) – main.js legt den Fokus damit erst nach dem Loslassen ins Terminal; ein Klick gibt den Klick.
    [Fact]
    public void Schließen_mit_einer_Taste_meldet_das_keydown() => Check(FakeBar + "\n" + """
        const b = fakeBar();
        const { bar, input } = b.elements;
        b.ui.open();
        input.fire('keydown', { key: 'Escape' });
        b.ui.open();
        bar.fire('keydown', { key: 'Escape', target: b.elements.next });
        b.ui.open();
        const enter = b.elements.close.fire('keydown', { key: 'Enter' });
        eq([bar.hidden, enter.defaultPrevented], [true, true], 'Eingabe auf „Schließen“: zu, ohne Klick des Browsers');
        eq(b.elements.close.fire('keydown', { key: 'Enter', repeat: true }).defaultPrevented, true, 'Wiederholung genommen');
        b.ui.open();
        b.elements.close.fire('click', { detail: 1 });
        b.ui.open();
        b.ui.close();
        eq(b.triggers, ['keydown', 'keydown', 'keydown', 'click', 'ohne'],
           'Esc im Feld, Esc auf einem Knopf, Eingabe auf ✕: keydown; Klick: Klick; close() aus dem Code: ohne Auslöser');
        """);

    [Fact]
    public void Treffer_englisch() => JsModule.LoadWithQuery("?lang=en", "search-bar.js", "icons.js", "texts/search.js").Check("""
        eq([
          formatResults({ resultIndex: 1, resultCount: 5 }, 'x'),
          formatResults({ resultIndex: -1, resultCount: 0 }, 'x'),
          formatResults({ resultIndex: -1, resultCount: 5 }, 'x'),
          formatResults({ resultIndex: -1, resultCount: 1 }, 'x'),
          formatResults({ resultIndex: 0, resultCount: 0 }, ''),
          formatResults(undefined, 'x'),
        ], ['2 of 5', 'No matches', '5 matches', '1 match', '', ''], 'Texte');
        eq(searchKeyAction({ key: 'Enter', shiftKey: true }), 'previous', 'Tasten unverändert');
        const all = JSON.stringify(searchTexts);
        eq(/[äöüÄÖÜß„“]/.test(all), false, 'kein deutsches Zeichen im Textmodul');
        eq([searchTexts.bar.previousTitle, searchTexts.bar.nextTitle, searchTexts.bar.closeTitle],
          ['Previous (Shift+Enter)', 'Next (Enter)', 'Close (Esc)'], 'Titel der Knöpfe');
        """);

    [Fact]
    public void Treffer_deutsch_Einzahl() => Check("""
        eq([formatResults({ resultIndex: -1, resultCount: 1 }, 'x'), formatResults({ resultIndex: 0, resultCount: 7 }, 'x')],
          ['1 Treffer', '1 von 7'], 'Deutsch wortgleich');
        """);
}
