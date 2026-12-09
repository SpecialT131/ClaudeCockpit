// DomTests.cs – Tests für dom.js (el, setText, Schreibhelfer, setHidden, dropAttr, placeInOrder) mit einem Schein-Dokument
// Stand: 2026-11-29
namespace ClaudeCockpit.App.JsTests;

public sealed class DomTests
{
    private const string FakeDocument = """
        const calls = [];
        globalThis.document = {
          createElement: tag => ({ tag, dataset: {}, children: [], listeners: {}, attrs: {}, textContent: '',
            setAttribute(n, v) { this.attrs[n] = v; }, addEventListener(t, h) { this.listeners[t] = h; },
            append(...k) { this.children.push(...k); } }),
          createTextNode: text => ({ text }),
        };

        """;

    [Fact]
    public void El_setzt_Text_Attribute_Dataset_und_Kinder_ohne_Markup() => JsModule.Load("dom.js").Check(FakeDocument + """
        const child = document.createElement('i');
        const n = el('div', { className: 'k', text: '<b>x</b>', attrs: { role: 'tab', 'aria-selected': true }, dataset: { id: 7 }, on: { click: () => 1 } },
          child, 'Text', 5, null, undefined, false);
        eq([n.tag, n.className, n.textContent], ['div', 'k', '<b>x</b>'], 'Text bleibt Text');
        eq(n.attrs, { role: 'tab', 'aria-selected': 'true' }, 'Attribute');
        eq(n.dataset, { id: '7' }, 'dataset');
        eq(typeof n.listeners.click, 'function', 'Ereignis');
        eq(n.children.length, 3, 'drei Kinder');
        eq([n.children[1], n.children[2]], [{ text: 'Text' }, { text: '5' }], 'Text-Knoten');
        """);

    [Fact]
    public void Umbruch_an_Trennstellen() => JsModule.Load("dom.js").Check(FakeDocument + """
        eq(splitForWrap('src/a.b-c_d\\e'), ['src/', 'a.', 'b-', 'c_', 'd\\', 'e'], 'Trenner am Ende des Stücks');
        eq(splitForWrap(''), [], 'leer');
        eq(splitForWrap('abc'), ['abc'], 'ohne Trenner');
        eq(splitForWrap('a//b'), ['a/', '/', 'b'], 'mehrere Trenner');
        const p = document.createElement('p');
        appendBreakable(p, 'src/a.b');
        eq(p.children.map(n => n.text !== undefined ? '#text ' + n.text : n.tag.toUpperCase()), ['#text src/', 'WBR', '#text a.', 'WBR', '#text b'],
          'je Stück ein Text-Knoten, dazwischen wbr (nach dem letzten keiner)');
        const q = document.createElement('p');
        appendBreakable(q, '');
        eq(q.children.length, 0, 'leer: nichts');
        """);

    [Fact]
    public void SetText_schreibt_nur_bei_Änderung() => JsModule.Load("dom.js").Check(FakeDocument + """
        let writes = 0;
        const node = { _t: 'a', get textContent() { return this._t; }, set textContent(v) { writes++; this._t = v; } };
        setText(node, 'a'); setText(node, 'b'); setText(node, 'b'); setText(node, null);
        eq([writes, node._t], [2, ''], 'zwei Schreibvorgänge');
        """);

    [Fact]
    public void El_nimmt_null_und_undefined_als_keine_Optionen() => JsModule.Load("dom.js").Check(FakeDocument + """
        const a = el('p', null, 'x');
        const b = el('p', undefined);
        eq([a.tag, a.children.length, b.tag, b.children.length], ['p', 1, 'p', 0], 'ohne Optionen');
        """);

    [Fact]
    public void Schreibhelfer_schreiben_nur_bei_Änderung() => JsModule.Load("dom.js").Check(FakeDocument + """
        let writes = 0;
        const node = { _a: {}, dataset: {}, _c: '', getAttribute(n) { return n in this._a ? this._a[n] : null; },
          setAttribute(n, v) { writes++; this._a[n] = v; },
          get className() { return this._c; }, set className(v) { writes++; this._c = v; } };
        setAttr(node, 'role', 'tab'); setAttr(node, 'role', 'tab');
        setClass(node, 'k'); setClass(node, 'k');
        const data = { _d: {}, get dataset() { return new Proxy(this._d, { set: (o, p, v) => { writes++; o[p] = v; return true; } }); } };
        setData(data, 'id', '1'); setData(data, 'id', '1');
        eq([writes, node._a.role, node._c, data._d.id], [3, 'tab', 'k', '1'], 'je ein Schreibvorgang');
        let hides = 0;
        const box = { _h: false, get hidden() { return this._h; }, set hidden(v) { hides++; this._h = v; } };
        setHidden(box, false); setHidden(box, true); setHidden(box, true);
        eq([hides, box.hidden], [1, true], 'hidden nur bei Änderung');
        """);

    [Fact]
    public void DropAttr_entfernt_nur_ein_vorhandenes_Attribut() => JsModule.Load("dom.js").Check(FakeDocument + """
        let removes = 0;
        const node = { _a: { x: '1' }, getAttribute(n) { return n in this._a ? this._a[n] : null; },
          removeAttribute(n) { removes++; delete this._a[n]; } };
        dropAttr(node, 'x'); dropAttr(node, 'x'); dropAttr(node, 'fehlt');
        eq([removes, 'x' in node._a], [1, false], 'genau ein removeAttribute');
        """);

    [Fact]
    public void PlaceInOrder_verschiebt_nur_was_nicht_an_seiner_Stelle_steht() => JsModule.Load("dom.js").Check("""
        let moves = 0;
        const parent = { kids: [],
          get firstChild() { return this.kids[0] ?? null; },
          insertBefore(node, ref) {
            if (node.parent) { node.parent.kids.splice(node.parent.kids.indexOf(node), 1); moves++; }
            const at = ref ? this.kids.indexOf(ref) : this.kids.length;
            this.kids.splice(at, 0, node); node.parent = this; return node;
          } };
        const node = name => ({ name, parent: null, get nextSibling() { return this.parent.kids[this.parent.kids.indexOf(this) + 1] ?? null; } });
        const [fixed, a, b, c] = ['fest', 'a', 'b', 'c'].map(node);
        const names = () => parent.kids.map(k => k.name);
        parent.insertBefore(fixed, null);
        placeInOrder(parent, [a, b]);
        eq([names(), moves], [['fest', 'a', 'b'], 0], 'neue hinten, fremdes Kind bleibt vorn');
        placeInOrder(parent, [a, b]);
        eq(moves, 0, 'gleiche Reihenfolge: nichts bewegt');
        placeInOrder(parent, [b, c, a]);
        eq([names(), moves], [['fest', 'b', 'c', 'a'], 1], 'nur eine Verschiebung, c neu');
        """);

    // Die Eingabetaste klickt einen Knopf im Browser schon beim Drücken (und bei
    // jeder Wiederholung); onPress gibt dem Aufrufer stattdessen das keydown, damit der Fokus erst nach dem Loslassen
    // ins Terminal geht. Leertaste und Maus bleiben beim Klick (die Leertaste klickt erst beim Loslassen).
    [Fact]
    public void OnPress_meldet_die_Eingabetaste_als_keydown_ohne_Klick_des_Browsers() => JsModule.Load("dom.js").Check("""
        const listeners = {};
        const button = {
          addEventListener(t, h) { (listeners[t] ??= []).push(h); },
          fire(t, ev = {}) {
            const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
            for (const h of listeners[t] ?? []) h(e);
            return e;
          },
        };
        const got = [];
        onPress(button, ev => got.push(ev.type));
        const enter = button.fire('keydown', { key: 'Enter' });
        eq([got, enter.prevented], [['keydown'], true], 'Eingabe: Aufrufer bekommt das keydown, kein Klick des Browsers');
        eq([button.fire('keydown', { key: 'Enter', repeat: true }).prevented, got.length], [true, 1], 'Wiederholung genommen, ohne Wirkung');
        eq([button.fire('keydown', { key: 'Enter', shiftKey: true }).prevented, got.length], [true, 2], 'Umschalt+Eingabe (klickt im Browser auch)');
        eq([button.fire('keydown', { key: 'Enter', ctrlKey: true }).prevented, button.fire('keydown', { key: 'Enter', altKey: true }).prevented,
            button.fire('keydown', { key: 'Enter', metaKey: true }).prevented, button.fire('keydown', { key: 'Enter', isComposing: true }).prevented,
            button.fire('keydown', { key: ' ' }).prevented, got.length],
           [false, false, false, false, false, 2], 'Strg, Alt, Windows-Taste, IME und Leertaste bleiben unberührt');
        button.fire('click', { detail: 1 });
        eq(got, ['keydown', 'keydown', 'click'], 'Klick (Maus; Leertaste beim Loslassen) mit dem Klick');
        """);

    [Fact]
    public void Pfeiltasten_wählen_der_Reihe_nach() => JsModule.Load("dom.js").Check("""
        const keys = ['g0', 'a', 'b', 'g1'];
        eq([moveFocus(keys, 'a', 'ArrowDown'), moveFocus(keys, 'a', 'ArrowUp')], ['b', 'g0'], 'Pfeile');
        eq([moveFocus(keys, 'g0', 'ArrowUp'), moveFocus(keys, 'g1', 'ArrowDown')], ['g0', 'g1'], 'kein Umlauf');
        eq([moveFocus(keys, 'a', 'Home'), moveFocus(keys, 'a', 'End')], ['g0', 'g1'], 'Pos1 und Ende');
        eq(moveFocus(keys, 'x', 'ArrowDown'), 'g0', 'unbekannt → erster');
        eq(moveFocus(keys, 'a', 'Enter'), null, 'andere Taste');
        eq(moveFocus([], 'a', 'ArrowDown'), null, 'leere Liste');
        """);

    // scrollIntoView rollte, was #aw-left an seinem Ende nicht schaffte, am Dokument
    // weiter (html, body { overflow: hidden } hält nur den Nutzer ab) – Kopf und Reiter rückten aus dem Bild. scrollWithin
    // rollt nur den übergebenen Behälter. Schein-Maße: Behälter ab y = 100 (98 + Rand 2 px), sichtbar 300 × 400 px ab
    // x = 50, Inhalt 900 × 2000; die Rechtecke eines Knotens rücken mit dem Bildlauf wie im Browser. Dokument, body,
    // Vorfahre und scrollIntoView halten jeden Zugriff in touched fest.
    private const string ScrollBox = """
        const touched = [];
        const scroller = name => {
          let top = 0, side = 0;
          return { name,
            get scrollTop() { return top; }, set scrollTop(v) { touched.push([name, 'top', v]); top = v; },
            get scrollLeft() { return side; }, set scrollLeft(v) { touched.push([name, 'left', v]); side = v; } };
        };
        globalThis.document = { scrollingElement: scroller('dokument'), body: scroller('body') };
        document.documentElement = document.scrollingElement;
        const outer = scroller('vorfahre');
        const box = Object.assign(scroller('behälter'), {
          parent: outer, clientTop: 2, clientLeft: 0, clientHeight: 400, clientWidth: 300, scrollHeight: 2000, scrollWidth: 900,
          getBoundingClientRect: () => ({ left: 50, top: 98, right: 350, bottom: 500, width: 300, height: 402 }),
          contains(n) { return n === this || (!!n && n.parent === this); },
        });
        const item = (x, y, w, h) => ({ parent: box,
          getBoundingClientRect: () => ({ left: 50 + x - box.scrollLeft, top: 100 + y - box.scrollTop, right: 50 + x + w - box.scrollLeft,
            bottom: 100 + y + h - box.scrollTop, width: w, height: h }),
          scrollIntoView() { touched.push(['scrollIntoView']); } });
        const others = () => touched.filter(t => t[0] !== 'behälter');

        """;

    [Fact]
    public void ScrollWithin_rollt_nur_den_Behälter_für_start_und_center() => JsModule.Load("dom.js").Check(ScrollBox + """
        const n = item(0, 600, 300, 100);
        eq(scrollWithin(box, n, { block: 'start' }), true, 'gemessen');
        eq(box.scrollTop, 600, 'start: Oberkante an die sichtbare Oberkante (Rand oben mitgerechnet)');
        scrollWithin(box, n, { block: 'center' });
        eq(box.scrollTop, 450, 'center: (400 − 100) / 2 = 150 px darüber');
        scrollWithin(box, n, { block: 'center' });
        eq(touched, [['behälter', 'top', 600], ['behälter', 'top', 450]], 'gleiches Ziel: kein weiterer Schreibzugriff, waagrecht nichts');
        scrollWithin(box, item(0, 300, 300, 50));
        eq([box.scrollTop, others()], [300, []], 'ohne Angabe wie scrollIntoView: start; Dokument, body, Vorfahre und scrollIntoView unberührt');
        """);

    [Fact]
    public void ScrollWithin_am_Ende_begrenzt_und_nie_das_Dokument() => JsModule.Load("dom.js").Check(ScrollBox + """
        const last = item(0, 1900, 300, 100);       // letzter Rahmen: start bräuchte 1900, möglich sind 2000 − 400 = 1600
        scrollWithin(box, last, { block: 'start' });
        eq([box.scrollTop, others()], [1600, []], 'auf scrollHeight − clientHeight begrenzt; der Rest geht nicht ans Dokument');
        scrollWithin(box, last, { block: 'center' });
        eq([box.scrollTop, touched.length], [1600, 1], 'center am Ende: ebenso begrenzt, nichts Neues geschrieben');
        scrollWithin(box, item(0, 0, 300, 50), { block: 'center' });
        eq([box.scrollTop, others()], [0, []], 'am Anfang: nicht unter 0');
        """);

    [Fact]
    public void ScrollWithin_nearest_wie_scrollIntoView_in_beiden_Richtungen() => JsModule.Load("dom.js").Check(ScrollBox + """
        box.scrollTop = 500;                          // sichtbar 500–900
        touched.length = 0;
        scrollWithin(box, item(0, 600, 300, 100), { block: 'nearest' });
        eq(touched, [], 'ganz zu sehen: nichts geschrieben');
        scrollWithin(box, item(0, 1000, 300, 100), { block: 'nearest' });
        eq(box.scrollTop, 700, 'unten heraus: Unterkante an die Unterkante (1100 − 400)');
        scrollWithin(box, item(0, 200, 300, 100), { block: 'nearest' });
        eq(box.scrollTop, 200, 'oben heraus: Oberkante an die Oberkante');
        scrollWithin(box, item(0, 500, 300, 600), { block: 'nearest' });
        eq(box.scrollTop, 500, 'größer als der Behälter, unten heraus: Oberkante an die Oberkante');
        box.scrollTop = 800;                          // sichtbar 800–1200, Knoten 500–1100: oben heraus und größer
        scrollWithin(box, item(0, 500, 300, 600), { block: 'nearest' });
        eq(box.scrollTop, 700, 'größer, oben heraus: Unterkante an die Unterkante');
        box.scrollTop = 600;                          // sichtbar 600–1000: der Knoten ragt über beide Ränder
        touched.length = 0;
        scrollWithin(box, item(0, 500, 300, 600), { block: 'nearest' });
        eq(touched, [], 'über beide Ränder: bleibt');
        scrollWithin(box, item(500, 700, 200, 100), { block: 'nearest', inline: 'nearest' });
        eq([box.scrollLeft, box.scrollTop], [400, 600], 'waagrecht wie senkrecht: rechte Kante an den rechten Rand (700 − 300)');
        scrollWithin(box, item(0, 700, 200, 100), { block: 'nearest', inline: null });
        eq([box.scrollLeft, others()], [400, []], 'inline null: waagrecht bleibt; nie Dokument oder Vorfahre');
        """);

    [Fact]   // margin hält Abstand zum Rand (Fokusring außerhalb des Knopfs); ohne margin wie oben
    public void ScrollWithin_margin_haelt_Abstand_zum_Rand() => JsModule.Load("dom.js").Check(ScrollBox + """
        box.scrollTop = 500;                          // sichtbar 500–900
        touched.length = 0;
        scrollWithin(box, item(0, 506, 300, 32), { block: 'nearest', inline: null, margin: 8 });
        eq(box.scrollTop, 498, 'oben fast am Rand: 8 px Luft über dem Knoten (506 − 8)');
        scrollWithin(box, item(0, 520, 300, 32), { block: 'nearest', inline: null, margin: 8 });
        eq(touched.length, 1, 'mit Luft ganz zu sehen: nichts geschrieben');
        scrollWithin(box, item(0, 880, 300, 32), { block: 'nearest', inline: null, margin: 8 });
        eq(box.scrollTop, 520, 'unten heraus: Unterkante plus 8 px an die Unterkante (912 + 8 − 400)');
        scrollWithin(box, item(0, 880, 300, 32), { block: 'start', inline: null, margin: 8 });
        eq(box.scrollTop, 872, 'start: 8 px unter der Oberkante');
        scrollWithin(box, item(0, 1400, 300, 32), { block: 'nearest', inline: null, margin: -5 });
        eq(box.scrollTop, 1032, 'negativer Abstand zählt als 0 (Unterkante 1432 an die Unterkante)');
        """);

    [Fact]
    public void ScrollWithin_ohne_Maße_oder_mit_fremdem_Knoten_tut_nichts() => JsModule.Load("dom.js").Check(ScrollBox + """
        const n = item(0, 900, 300, 100);
        eq([scrollWithin(null, n), scrollWithin(box, null), scrollWithin(box, {}), scrollWithin({}, n)], [false, false, false, false],
          'ohne Behälter, ohne Knoten oder ohne getBoundingClientRect: false');
        const stranger = Object.assign(item(0, 900, 300, 100), { parent: outer });
        eq(scrollWithin(box, stranger, { block: 'start' }), false, 'Knoten nicht im Behälter: false');
        const flat = Object.assign(scroller('flach'), { getBoundingClientRect: () => ({}), contains: () => true });
        eq(scrollWithin(flat, n, { block: 'center', inline: 'center' }), true, 'ohne Layout-Box (verborgen): gemessen');
        eq([touched, flat.scrollTop, flat.scrollLeft], [[], 0, 0], 'nichts geschrieben, keine NaN');
        eq(scrollWithin(box, n, { block: 'end', inline: 'irgendwas' }), true, 'unbekannte Ausrichtung: Achse bleibt');
        eq(touched, [], 'nichts geschrieben');
        // Gefunden am Bild↓-Test der Agentenseite (Schein-Spalte ohne scrollHeight): Ist nichts zu rollen, bleibt auch ein
        // Wert über scrollHeight − clientHeight stehen.
        const stale = Object.assign(scroller('alt'), { clientHeight: 400, scrollHeight: 0, contains: () => true,
          getBoundingClientRect: () => ({ left: 0, top: 0, right: 300, bottom: 400 }) });
        stale.scrollTop = 400;
        touched.length = 0;
        scrollWithin(stale, { getBoundingClientRect: () => ({ left: 0, top: 50, right: 10, bottom: 100 }) }, { block: 'nearest', inline: null });
        eq([touched, stale.scrollTop], [[], 400], 'ganz zu sehen: nichts geschrieben, auch nicht nachträglich begrenzt');
        // Stufen-Review D, K1: Ein Knoten ohne Layout-Box (z. B. ein Lauf unter der zugeklappten „Frühere Sitzung“) liefert
        // lauter Nullen; scrollIntoView tat dort nichts (CSSOM View), sonst rollte die Liste um Kopf und Hinweiszeile hoch.
        box.scrollTop = 300;
        touched.length = 0;
        const zero = () => ({ left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 });
        const hidden = Object.assign(item(0, 900, 300, 100), { getClientRects: () => [], getBoundingClientRect: zero });
        eq([scrollWithin(box, hidden, { block: 'start' }), scrollWithin(box, hidden, { block: 'nearest', inline: 'nearest' })], [false, false],
          'ohne Box (getClientRects leer): false für start und nearest');
        const bare = Object.assign(item(0, 900, 300, 100), { getBoundingClientRect: zero });
        eq(scrollWithin(box, bare, { block: 'center' }), false, 'ohne getClientRects: Breite und Höhe 0 heißt keine Box');
        eq([touched, box.scrollTop], [[], 300], 'nichts geschrieben');
        const dot = Object.assign(item(0, 900, 0, 0), { getClientRects: () => [{}] });
        eq([scrollWithin(box, dot, { block: 'start' }), box.scrollTop], [true, 900], 'eine Box ohne Ausdehnung (ein Rechteck) rollt wie bisher');
        """);
}
