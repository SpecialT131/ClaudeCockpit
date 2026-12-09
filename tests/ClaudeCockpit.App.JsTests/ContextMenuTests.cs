// ContextMenuTests.cs – Tests für context-menu.js mit Schein-DOM
// Stand: 2026-11-27
namespace ClaudeCockpit.App.JsTests;

public sealed class ContextMenuTests
{
    private const string FakeDom = """
        const docListeners = { capture: {}, bubble: {} };
        const winListeners = {};
        // Ereignis wie im Browser: Erfassung am Dokument, dann an den Vorfahren von außen nach innen, Ziel, Sprudeln über
        // die Vorfahren bis zum Dokument; stopPropagation hält an. Rückgabe: das Ereignis (prevented, stopped).
        const makeEvent = (type, target, fields) => Object.assign({ type, target, prevented: false, stopped: false,
          ctrlKey: false, altKey: false, shiftKey: false, metaKey: false, isComposing: false, repeat: false,
          button: 0, clientX: 0, clientY: 0, code: '', key: '',
          preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, fields);
        const dispatch = (node, type, fields = {}) => {
          const e = makeEvent(type, node, fields);
          const path = [];
          for (let n = node; n; n = n.parentNode) path.push(n);
          for (const fn of docListeners.capture[type] ?? []) { if (e.stopped) return e; fn(e); }
          for (let i = path.length - 1; i >= 0; i--) for (const fn of path[i].listeners.capture[type] ?? []) { if (e.stopped) return e; fn(e); }
          for (const n of path) for (const fn of n.listeners.bubble[type] ?? []) { if (e.stopped) return e; fn(e); }
          for (const fn of docListeners.bubble[type] ?? []) { if (e.stopped) return e; fn(e); }
          return e;
        };
        const bubble = (node, type, fields = {}) => dispatch(node, type, fields);
        // Nur die Empfänger am Dokument (Erfassung, dann Sprudeln) – z. B. ein keyup, dessen Ziel außerhalb liegt.
        const fireDoc = (type, fields = {}) => {
          const e = makeEvent(type, fields.target ?? null, fields);
          for (const fn of docListeners.capture[type] ?? []) fn(e);
          for (const fn of docListeners.bubble[type] ?? []) fn(e);
          return e;
        };
        const fireWin = type => { for (const fn of winListeners[type] ?? []) fn({ type }); };
        const sibling = node => {
          const parent = node.parentNode;
          return parent ? parent.childNodes[parent.childNodes.indexOf(node) + 1] ?? null : null;
        };
        class FakeText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
          get nextSibling() { return sibling(this); }
          contains(other) { return other === this; }
        }
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = { capture: {}, bubble: {} }; this.hidden = false;
            this.className = ''; this.title = ''; this.disabled = false; this.style = {};
            this.offsetWidth = 240; this.offsetHeight = 200; this.rect = { left: 0, top: 0, right: 0, bottom: 0 };
          }
          get id() { return this.attrs.id ?? ''; }
          set id(v) { this.attrs.id = String(v); }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          get isConnected() { for (let n = this; n; n = n.parentNode) if (n === document.body) return true; return false; }
          insertBefore(node, ref) {
            if (node.parentNode) node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1);
            const at = ref ? this.childNodes.indexOf(ref) : this.childNodes.length;
            this.childNodes.splice(at < 0 ? this.childNodes.length : at, 0, node);
            node.parentNode = this;
            return node;
          }
          appendChild(node) { return this.insertBefore(node, null); }
          append(...nodes) { for (const n of nodes) this.insertBefore(typeof n === 'object' ? n : new FakeText(n), null); }
          remove() {
            const parent = this.parentNode;
            if (parent) { parent.childNodes.splice(parent.childNodes.indexOf(this), 1); this.parentNode = null; }
          }
          replaceChildren(...nodes) {
            for (const c of this.childNodes) c.parentNode = null;
            this.childNodes = [];
            this.append(...nodes);
          }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { this.replaceChildren(); if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { delete this.attrs[k]; }
          addEventListener(type, fn, capture) { const map = capture ? this.listeners.capture : this.listeners.bubble; (map[type] ??= []).push(fn); }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          getClientRects() {
            if (!this.isConnected) return [];
            for (let n = this; n; n = n.parentNode) if (n.hidden) return [];
            return [{}];
          }
          getBoundingClientRect() { return this.rect; }
          // Wie im Browser: nur sichtbare Elemente nehmen den Fokus; focusin steigt bis zum Dokument auf.
          focus() {
            if (this.getClientRects().length === 0) return;
            document.activeElement = this;
            dispatch(this, 'focusin');
          }
        }
        globalThis.document = {
          body: new FakeElement('body'),
          documentElement: { clientWidth: 1000, clientHeight: 800 },
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createElementNS: (ns, tag) => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
          addEventListener: (type, fn, capture) => { const map = capture ? docListeners.capture : docListeners.bubble; (map[type] ??= []).push(fn); },
          removeEventListener: () => {},
        };
        const win = { addEventListener: (type, fn) => { (winListeners[type] ??= []).push(fn); } };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };

        // Seite: Terminal (fokussiert), ein anderer Knopf, ein Menüknopf (opener), Liste mit Überschrift und Zeilen.
        const terminal = document.createElement('textarea');
        const other = document.createElement('button');
        const opener = document.createElement('button');
        const list = document.createElement('div');
        const heading = document.createElement('div');
        heading.textContent = 'Zuletzt geändert';
        const rowA = document.createElement('button'); rowA.dataset.key = 'a'; rowA.rect = { left: 120, top: 700, right: 260, bottom: 722 };
        const rowB = document.createElement('button'); rowB.dataset.key = 'b'; rowB.rect = { left: 120, top: 100, right: 260, bottom: 122 };
        list.append(heading, rowA, rowB);
        document.body.append(terminal, other, opener, list);
        document.activeElement = terminal;
        const opened = [];
        const chosen = [];
        const closed = [];
        let lastTrigger = null; // Auslöser des letzten onClosed (K1: das gehaltene keydown)
        const menu = createContextMenu({ id: 'file-menu', label: 'Aktionen der Datei', doc: document, win,
          canRestore: n => n !== terminal,
          // wie focusActiveView in main.js: in die aktive Ansicht (hier das Terminal)
          onClosed: t => { closed.push(t ? t.type : 'ohne'); lastTrigger = t ?? null; terminal.focus(); } });
        const menuRoot = document.body.childNodes[document.body.childNodes.length - 1];
        const items = [{ id: 'editor', label: 'Im Editor öffnen' }, { id: 'copy-path', label: 'Pfad kopieren' }];
        const onChoose = (id, t) => chosen.push([id, t ? t.type : 'ohne', menuRoot.hidden]);
        attachListMenu(list, {
          find: t => (t === rowA || t === rowB ? { row: { key: t.dataset.key }, anchor: t } : null),
          show: (found, place) => opened.push(menu.open({ items, anchor: found.anchor, ...place, onChoose })),
          doc: document,
        });
        const buttons = () => walk(menuRoot, n => n.tagName === 'BUTTON');
        const items0 = () => buttons()[0];
        const items1 = () => buttons()[1];
        const key = (node, k, x = {}) => dispatch(node, 'keydown', Object.assign({ key: k }, x));

        """;

    private static void Check(string body) => JsModule.Load("context-menu.js", "icons.js").Check(FakeDom + body);

    [Fact]
    public void Fokus_ins_Terminal_über_onClosed_mit_dem_Auslöser() => Check("""
        eq(bubble(rowA, 'mousedown', { button: 2 }).prevented, true, 'rechte Taste: kein Fokuswechsel');
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([opened, menuRoot.hidden, document.activeElement === items0()], [[true], false, true], 'Rechtsklick: offen, Fokus im Menü');
        const esc = key(items0(), 'Escape');
        eq([esc.prevented, esc.stopped, menuRoot.hidden, closed, document.activeElement === terminal], [true, true, true, ['keydown'], true],
           'Esc: ins Terminal nur über onClosed mit dem keydown (main.js wartet auf das Loslassen)');
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        key(items1(), 'Enter');
        eq([chosen, closed], [[['copy-path', 'keydown', true]], ['keydown', 'keydown']], 'Enter: erst zu und onClosed, dann die Aktion');
        key(items1(), 'Enter', { repeat: true });
        eq(chosen.length, 1, 'Wiederholung tut nichts');
        """);

    [Fact]
    public void Taste_und_Kontextmenü_öffnen_genau_einmal() => Check("""
        rowA.focus();
        const down = key(rowA, 'ContextMenu', { code: 'ContextMenu' });
        eq([down.prevented, down.stopped, opened, document.activeElement === items0()], [true, true, [true], true], 'Taste öffnet');
        eq([bubble(items0(), 'contextmenu', {}).prevented, opened.length], [true, 1], 'contextmenu im Menü öffnet nichts');
        key(items0(), 'Escape', { code: 'Escape' });
        eq([menuRoot.hidden, document.activeElement === rowA], [true, true], 'Esc: Fokus zurück auf die Zeile');
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([opened, menuRoot.hidden], [[true, false], true], 'vor dem Loslassen kein zweites Menü');
        const up = fireDoc('keyup', { code: 'ContextMenu', target: rowA });
        eq(up.prevented, true, 'keyup der öffnenden Taste verhindert (P5, Ergänzung nach M3c)');
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([opened, menuRoot.hidden], [[true, false, true], false], 'danach öffnet ein Rechtsklick wieder');
        key(items0(), 'Escape');
        eq([key(rowB, 'F10', { code: 'F10', shiftKey: true }).prevented, opened.length, menuRoot.hidden], [true, 4, false], 'Umschalt+F10');
        """);

    [Fact]
    public void Kontextmenütaste_in_echter_Reihenfolge() => Check("""
        // Gemessen (WebView2 155): keydown → keyup → contextmenu; das contextmenu kommt nach dem keyup an das Element mit
        // dem Fokus und bleibt aus, wenn das keyup verhindert ist. Hier: keydown öffnet, Esc vor dem Loslassen schließt,
        // das keyup derselben Taste ist verhindert (dann käme kein contextmenu), danach ist die Sperre frei.
        rowA.focus();
        key(rowA, 'ContextMenu', { code: 'ContextMenu' });
        const held = key(items0(), 'ContextMenu', { code: 'ContextMenu', repeat: true });
        eq([held.prevented, held.stopped, opened, menuRoot.hidden, document.activeElement === items0()], [true, true, [true], false, true],
           'Wiederholung der gehaltenen Taste im Menü: nichts');
        key(items0(), 'Escape', { code: 'Escape' });
        const escUp = fireDoc('keyup', { code: 'Escape', target: rowA });
        eq([menuRoot.hidden, document.activeElement === rowA, escUp.prevented], [true, true, false],
           'Esc vor dem Loslassen: zu, Fokus auf der Zeile; das keyup von Esc bleibt unberührt');
        const up = fireDoc('keyup', { code: 'ContextMenu', target: rowA });
        eq(up.prevented, true, 'keyup der Kontextmenütaste verhindert: Chromium schickt dann kein contextmenu');
        eq(fireDoc('keyup', { code: 'ContextMenu', target: rowA }).prevented, false, 'nur dieses eine keyup');
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50, button: 2 });
        eq([opened, menuRoot.hidden], [[true, true], false], 'Sperre frei: ein Rechtsklick öffnet');
        key(items0(), 'Escape');
        // Umschalt+F10: keydown verhindert → kein contextmenu (M2b); Sperre bis zum keyup von F10 oder blur.
        key(rowB, 'F10', { code: 'F10', shiftKey: true });
        key(items0(), 'Escape');
        bubble(rowB, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([opened, menuRoot.hidden], [[true, true, true, false], true], 'Umschalt+F10 gehalten: kein zweites Menü');
        fireWin('blur');
        eq(fireDoc('keyup', { code: 'F10', target: rowB }).prevented, false, 'blur des Fensters hebt die Sperre auf');
        bubble(rowB, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([opened.length, menuRoot.hidden], [5, false], 'nach blur öffnet ein Rechtsklick');
        // Kontextmenütaste im offenen Menü (mit der Maus geöffnet): ihr keyup wird ebenfalls verhindert.
        key(items0(), 'ContextMenu', { code: 'ContextMenu' });
        eq([menuRoot.hidden, fireDoc('keyup', { code: 'ContextMenu', target: items0() }).prevented], [false, true],
           'Kontextmenütaste im Menü: bleibt offen, ihr keyup ist verhindert');
        """);

    [Fact]
    public void Schritt_im_Menü_rundum() => Check("""
        eq([menuStep(4, 3, 'ArrowDown'), menuStep(4, 0, 'ArrowUp'), menuStep(4, -1, 'ArrowDown'), menuStep(4, -1, 'ArrowUp'),
            menuStep(4, 2, 'Home'), menuStep(4, 1, 'End'), menuStep(4, 1, 'a'), menuStep(0, 0, 'ArrowDown')],
           [0, 3, 0, 3, 0, 3, null, null], 'menuStep');
        eq([menuStep(4, 1, 'ArrowDown'), menuStep(4, 2, 'ArrowUp'), menuStep(1, 0, 'ArrowDown')], [2, 1, 0], 'mitten und ein Eintrag');
        """);

    [Fact]
    public void Tasten_des_Menüs_erkannt() => Check("""
        const k = x => isMenuKey(Object.assign({ type: 'keydown', key: '', code: '', ctrlKey: false, altKey: false, shiftKey: false,
          metaKey: false, isComposing: false, repeat: false }, x));
        eq([k({ key: 'ContextMenu', code: 'ContextMenu' }), k({ key: 'F10', code: 'F10', shiftKey: true })], [true, true], 'Taste und Umschalt+F10');
        eq([k({ key: 'F10', code: 'F10' }), k({ key: 'ContextMenu', ctrlKey: true }), k({ key: 'ContextMenu', shiftKey: true }),
            k({ key: 'ContextMenu', altKey: true }), k({ key: 'F10', shiftKey: true, ctrlKey: true }), k({ key: 'F10', shiftKey: true, altKey: true }),
            k({ key: 'ContextMenu', isComposing: true }), k({ key: 'F10', shiftKey: true, isComposing: true }), k({ key: 'a' })],
           [false, false, false, false, false, false, false, false, false], 'sonst nicht');
        eq([isMenuKey(null), MENU_EDGE], [false, 8], 'ohne Ereignis; Randabstand');
        """);

    [Fact]
    public void Lage_im_Fenster_gehalten() => Check("""
        const view = { w: 1000, h: 800 };
        const size = { w: 240, h: 200 };
        const at = (x, y, s = size) => { const p = placeMenu({ point: { x, y }, anchor: null, size: s, view }); return [p.left, p.top]; };
        eq(at(100, 100), [100, 100], 'Platz rechts und unten');
        eq(at(900, 100), [660, 100], 'rechts kein Platz: um die Breite zurück');
        eq(at(990, 790), [750, 590], 'unten rechts: um Breite und Höhe zurück');
        eq(at(5, 5), [8, 8], 'Rand: mindestens 8 px');
        eq(at(100, 400, { w: 240, h: 900 })[1], 8, 'höher als das Fenster: oben am Rand');
        const an = (left, top, right, bottom) => { const p = placeMenu({ point: null, anchor: { left, top, right, bottom }, size, view }); return [p.left, p.top]; };
        eq(an(120, 700, 260, 722), [120, 500], 'an der Zeile: unten kein Platz → darüber');
        eq(an(900, 100, 980, 122), [752, 122], 'an der Zeile: darunter, rechts im Fenster gehalten');
        eq(placeMenu({ point: { x: 100, y: 100 }, anchor: null, size, view, edge: 20 }).left, 100, 'eigener Rand');
        eq(placeMenu({ point: { x: 990, y: 100 }, anchor: null, size: { w: 1200, h: 200 }, view, edge: 20 }).left, 20, 'breiter als das Fenster');
        """);

    [Fact]
    public void Menü_aus_fester_Vorlage() => Check("""
        eq([menuRoot.tagName, menuRoot.id, menuRoot.className, menuRoot.getAttribute('role'), menuRoot.getAttribute('aria-label'),
            menuRoot.getAttribute('tabindex'), menuRoot.dataset.pointerFocus, menuRoot.hidden, menuRoot.childNodes.length],
           ['DIV', 'file-menu', 'context-menu wb-glass', 'menu', 'Aktionen der Datei', '-1', 'take', true, 0], 'Wurzel nach Vertrag');
        eq(menu.open({ items: [], anchor: rowA, via: 'keyboard', restore: rowA, onChoose }), false, 'ohne Einträge: nicht geöffnet');
        eq([menuRoot.hidden, menu.isOpen()], [true, false], 'bleibt zu');
        rowA.focus();
        eq(menu.open({ items: [{ kind: 'heading', label: 'Farbschema' }, { id: 'a', label: '<b>A</b>' }, { kind: 'separator' }, { id: 'b', label: 'B' }],
          anchor: rowB, via: 'keyboard', restore: rowA, opener, onChoose }), true, 'geöffnet');
        const kids = menuRoot.childNodes;
        const [b0, b1] = buttons();
        eq([kids.length, kids[0].getAttribute('role'), kids[0].textContent, kids[2].getAttribute('role'), kids[2].textContent],
           [4, 'presentation', 'Farbschema', 'separator', ''], 'Überschrift und Trenner');
        eq([b0.getAttribute('type'), b0.getAttribute('role'), b0.getAttribute('tabindex'), b0.getAttribute('aria-checked'), b0.textContent,
            walk(b0, n => n.tagName === 'B').length], ['button', 'menuitem', '-1', null, '<b>A</b>', 0], 'Eintrag: echter Knopf, Text bleibt Text');
        eq([document.activeElement === b0, menu.isOpen(), menu.contains(b1), menu.contains(rowA)], [true, true, true, false], 'Fokus auf dem ersten Eintrag');
        eq([rowB.getAttribute('data-menu-open'), opener.getAttribute('aria-expanded')], ['true', 'true'], 'Anker markiert, opener aufgeklappt');
        // Lage an der Zeile (Tastatur): rowB {120, 100, 260, 122}, Menü 240 × 200 → darunter.
        eq([menuRoot.style.left, menuRoot.style.top], ['120px', '122px'], 'Lage aus placeMenu');
        menu.close();
        eq([menuRoot.hidden, rowB.getAttribute('data-menu-open'), opener.getAttribute('aria-expanded'), document.activeElement === rowA, chosen],
           [true, null, 'false', true, []], 'zu: Markierung weg, Fokus zurück, keine Wahl');

        // Auswahl mit Haken: menuitemradio, Fokus auf dem gewählten Eintrag; Lage am Punkt (Maus).
        menu.open({ items: [{ id: 'system', label: 'Wie Windows', kind: 'radio', checked: false },
          { id: 'dark', label: 'Dunkel', kind: 'radio', checked: true }, { kind: 'separator' }, { id: 'cfg', label: 'config.json' }],
          anchor: opener, point: { x: 990, y: 790 }, via: 'pointer', restore: rowA, opener, onChoose });
        const r = buttons();
        eq(r.map(b => [b.getAttribute('role'), b.getAttribute('aria-checked')]),
           [['menuitemradio', 'false'], ['menuitemradio', 'true'], ['menuitem', null]], 'Rollen und Haken');
        eq([document.activeElement === r[1], menuRoot.style.left, menuRoot.style.top], [true, '750px', '590px'], 'Fokus auf dem Haken, Lage am Punkt');
        eq([r[1].textContent.includes('Dunkel'), r[2].textContent], [true, 'config.json'], 'Texte');
        key(r[1], 'Enter');
        eq([chosen, menuRoot.hidden, document.activeElement === rowA], [[['dark', 'keydown', true]], true, true], 'Wahl nach dem Schließen');
        """);

    [Fact]
    public void Pfeiltasten_Pos1_Ende_und_Tab() => Check("""
        const four = [{ kind: 'heading', label: 'Kopf' }, { id: 'a', label: 'A' }, { id: 'b', label: 'B' }, { kind: 'separator' },
          { id: 'c', label: 'C' }, { id: 'd', label: 'D' }];
        const openFour = () => { rowA.focus(); menu.open({ items: four, anchor: rowA, via: 'keyboard', restore: rowA, onChoose }); };
        openFour();
        const at = () => buttons().indexOf(document.activeElement);
        const step = k => { const e = key(document.activeElement, k); return [e.prevented, e.stopped, at()]; };
        eq(step('ArrowUp'), [true, true, 3], '↑ vom ersten auf den letzten');
        eq(step('ArrowDown'), [true, true, 0], '↓ vom letzten auf den ersten');
        eq(step('ArrowDown'), [true, true, 1], '↓');
        eq(step('End'), [true, true, 3], 'Ende');
        eq(step('Home'), [true, true, 0], 'Pos1');
        eq(key(document.activeElement, 'ArrowDown', { ctrlKey: true }).prevented, false, 'Strg+↓ nicht');
        const cm = key(document.activeElement, 'ContextMenu', { code: 'ContextMenu' });
        eq([cm.prevented, menuRoot.hidden, at(), opened], [true, false, 0, []], 'Kontextmenütaste im Menü tut nichts');
        fireDoc('keyup', { code: 'ContextMenu', target: document.activeElement });
        const altF4 = key(document.activeElement, 'F4', { altKey: true, keyCode: 115 });
        eq([altF4.prevented, altF4.stopped, menuRoot.hidden], [false, false, false], 'Alt+F4 bleibt beim Dokument (Fenster schließt)');
        const tab = key(document.activeElement, 'Tab');
        eq([tab.prevented, tab.stopped, menuRoot.hidden, document.activeElement === rowA, chosen], [true, true, true, true, []], 'Tab wie Esc');
        openFour();
        const back = key(document.activeElement, 'Tab', { shiftKey: true });
        eq([back.prevented, back.stopped, menuRoot.hidden, document.activeElement === rowA, chosen], [true, true, true, true, []], 'Umschalt+Tab wie Esc');
        // Mit der Maus über dem Terminal geöffnet: Tab gibt den Fokus über onClosed zurück (mit dem keydown).
        bubble(rowA, 'mousedown', { button: 2 });
        terminal.focus();
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        key(items0(), 'Tab');
        eq([menuRoot.hidden, closed], [true, ['keydown']], 'Tab nach Rechtsklick: onClosed mit dem keydown');
        """);

    [Fact]
    public void Druck_daneben_Fokus_daneben_Größenänderung() => Check("""
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        bubble(terminal, 'pointerdown', {});
        eq([menuRoot.hidden, chosen, closed, document.activeElement === terminal], [true, [], ['ohne'], true], 'Druck auf das Terminal: zu, keine Aktion, onClosed');
        menu.open({ items, anchor: rowA, via: 'keyboard', restore: rowA, opener, onChoose });
        bubble(opener, 'pointerdown', {});
        eq([menuRoot.hidden, opener.getAttribute('aria-expanded')], [false, 'true'], 'Druck auf den opener: bleibt offen (dessen Klick entscheidet)');
        bubble(items1(), 'pointerdown', {});
        eq(menuRoot.hidden, false, 'Druck im Menü: bleibt offen');
        other.focus();
        eq([menuRoot.hidden, document.activeElement === other, closed, opener.getAttribute('aria-expanded')], [true, true, ['ohne'], 'false'],
           'Fokus daneben: zu, Fokus bleibt, kein onClosed');
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        fireWin('resize');
        eq([menuRoot.hidden, document.activeElement === other, chosen], [true, true, []], 'Größenänderung: zu, Fokus zurück');
        // Klick auf einen Eintrag: zu, Fokus zurück, dann die Aktion mit dem Klick.
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        bubble(items0(), 'click', { detail: 1 });
        eq([chosen, menuRoot.hidden, document.activeElement === other], [[['editor', 'click', true]], true, true], 'Klick wählt');
        """);

    [Fact]
    public void Verschwundener_Anker() => Check("""
        const fallbacks = [];
        const fallback = () => { fallbacks.push(1); other.focus(); };
        rowA.focus();
        menu.open({ items, anchor: rowA, via: 'keyboard', restore: rowA, fallback, onChoose });
        rowA.remove();
        menu.closeIfDetached();
        eq([menuRoot.hidden, fallbacks, closed, document.activeElement === other], [true, [1], [], true], 'Tastatur: Zeile weg → fallback, kein onClosed');
        list.append(rowA);
        rowB.focus();
        menu.open({ items, anchor: rowA, point: { x: 40, y: 50 }, via: 'pointer', restore: rowB, fallback, onChoose });
        rowA.remove();
        menu.closeIfDetached();
        eq([menuRoot.hidden, fallbacks, closed, document.activeElement === rowB], [true, [1], [], true], 'Maus: Fokus zurück auf das Element von vorher');
        list.append(rowA);
        menu.open({ items, anchor: rowA, via: 'keyboard', restore: rowB, fallback, onChoose });
        const inside = document.activeElement;
        rowA.remove();
        menu.closeIfDetached({ refocus: false });
        eq([menuRoot.hidden, document.activeElement === inside, fallbacks, closed], [true, true, [1], []], 'refocus: false – zu ohne Fokusregel');
        list.append(rowA);
        menu.open({ items, anchor: rowB, via: 'keyboard', restore: rowB, fallback, onChoose });
        menu.closeIfDetached();
        eq(menuRoot.hidden, false, 'Anker noch da: bleibt offen');
        list.hidden = true;
        menu.closeIfDetached();
        eq([menuRoot.hidden, fallbacks, closed], [true, [1, 1], []], 'Anker verborgen (Reiter gewechselt): zu, fallback');
        """);

    // Schließt eine Taste das Menü (Esc, Tab, Enter
    // auf einem Eintrag), verschluckt der Baustein die Wiederholungen derselben Taste bis zu ihrem keyup – sonst schlössen
    // sie nach der Rückgabe an die Zeile auch Schublade oder Detailansicht (agent-detail.js übergeht Wiederholungen nicht).
    [Fact]
    public void Gehaltene_schließende_Taste_erreicht_die_Zeile_nicht() => Check("""
        const atRow = [];
        rowA.addEventListener('keydown', ev => atRow.push([ev.key, ev.repeat]));
        rowA.focus();
        key(rowA, 'ContextMenu', { code: 'ContextMenu' });
        fireDoc('keyup', { code: 'ContextMenu', target: items0() });
        atRow.length = 0;
        const esc = key(items0(), 'Escape', { code: 'Escape' });
        eq([esc.prevented, menuRoot.hidden, document.activeElement === rowA], [true, true, true], 'Esc schließt, Fokus auf der Zeile');
        const r1 = key(rowA, 'Escape', { code: 'Escape', repeat: true });
        const r2 = key(rowA, 'Escape', { code: 'Escape', repeat: true });
        eq([r1.prevented, r1.stopped, r2.prevented, r2.stopped, atRow], [true, true, true, true, []],
           'zwei Wiederholungen von Esc: verschluckt, die Zeile sieht sie nicht');
        eq(key(rowA, 'ArrowDown', { code: 'ArrowDown', repeat: true }).prevented, false, 'Wiederholung einer anderen Taste: unberührt');
        eq(fireDoc('keyup', { code: 'Escape', target: rowA }).prevented, false, 'das keyup von Esc bleibt unberührt');
        const again = key(rowA, 'Escape', { code: 'Escape' });
        const againRepeat = key(rowA, 'Escape', { code: 'Escape', repeat: true });
        eq([again.prevented, again.stopped, againRepeat.stopped, atRow], [false, false, false, [['ArrowDown', true], ['Escape', false], ['Escape', true]]],
           'nach dem keyup geht ein neues Esc (und seine Wiederholung) normal weiter');

        // Enter auf einem Eintrag: Wahl, danach Wiederholungen verschluckt; blur des Fensters hebt das auf.
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        key(items1(), 'Enter', { code: 'Enter' });
        atRow.length = 0;
        const enterRepeat = key(rowA, 'Enter', { code: 'Enter', repeat: true });
        eq([chosen.length, enterRepeat.prevented, enterRepeat.stopped, atRow], [1, true, true, []], 'Enter: gewählt, Wiederholung verschluckt');
        fireWin('blur');
        eq([key(rowA, 'Enter', { code: 'Enter', repeat: true }).stopped, atRow.length], [false, 1], 'blur des Fensters: keine Sperre mehr');

        // Tab schließt: Wiederholungen von Tab gehen nicht weiter (die Fokusreihenfolge des Browsers liefe sonst weiter).
        rowA.focus();
        key(rowA, 'ContextMenu', { code: 'ContextMenu' });
        fireDoc('keyup', { code: 'ContextMenu', target: items0() });
        key(items0(), 'Tab', { code: 'Tab' });
        const tabRepeat = key(rowA, 'Tab', { code: 'Tab', repeat: true });
        eq([menuRoot.hidden, tabRepeat.prevented, tabRepeat.stopped], [true, true, true], 'Tab: zu, Wiederholung verschluckt');
        // Ein neues Drücken (ohne Wiederholung) beendet das Verschlucken auch ohne keyup (das keyup kam z. B. im Rahmen der
        // Markdown-Vorschau an, den das Dokument nicht sieht).
        key(rowA, 'a', { code: 'KeyA' });
        eq(key(rowA, 'Tab', { code: 'Tab', repeat: true }).stopped, false, 'nach einer anderen Taste: unberührt');
        // Mit der Maus geschlossen (Klick auf einen Eintrag): nichts zu verschlucken.
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        bubble(items0(), 'click', { detail: 1 });
        eq(key(rowA, 'Enter', { code: 'Enter', repeat: true }).stopped, false, 'Klick: keine Sperre');
        """);

    [Fact]
    public void Fensterwechsel_schließt_das_Menü_ohne_Aktion() => Check("""
        bubble(rowA, 'mousedown', { button: 2 });
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([menuRoot.hidden, rowA.getAttribute('data-menu-open')], [false, 'true'], 'offen über dem Terminal');
        const inMenu0 = document.activeElement;
        fireWin('blur');
        eq([menuRoot.hidden, rowA.getAttribute('data-menu-open'), chosen, closed, document.activeElement === inMenu0, inMenu0.getClientRects().length],
           [true, null, [], [], true, 0], 'zu, keine Aktion, kein onClosed: Fokus nicht ins Terminal (bleibt im verborgenen Menü bis zum Aktivieren)');
        rowB.focus();
        key(rowB, 'F10', { code: 'F10', shiftKey: true });
        fireWin('blur');
        eq([menuRoot.hidden, document.activeElement === rowB, closed, chosen], [true, true, [], []], 'mit der Tastatur geöffnet: Fokus zurück auf die Zeile');
        bubble(rowB, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([opened, menuRoot.hidden], [[true, true, true], false], 'blur hebt auch die Sperre P5 auf');
        other.focus();
        fireWin('blur');
        eq([menuRoot.hidden, closed.length, document.activeElement === other], [true, 0, true], 'Fokus schon draußen: bleibt dort');
        fireWin('blur');
        eq(closed.length, 0, 'ohne offenes Menü: nichts');
        // Zeile weg (noch nicht geprüft): fallback der Liste (erlaubtes Element der Seite); ohne fallback nichts, kein onClosed.
        const fallbacks = [];
        rowA.focus();
        menu.open({ items, anchor: rowA, via: 'keyboard', restore: rowA, fallback: () => { fallbacks.push(1); other.focus(); }, onChoose });
        rowA.remove();
        fireWin('blur');
        eq([menuRoot.hidden, fallbacks, closed, document.activeElement === other], [true, [1], [], true], 'Zeile weg: fallback der Liste');
        list.append(rowA);
        rowA.focus();
        menu.open({ items, anchor: rowA, via: 'keyboard', restore: rowA, onChoose });
        const inMenu1 = document.activeElement;
        rowA.remove();
        fireWin('blur');
        eq([menuRoot.hidden, closed, document.activeElement === inMenu1], [true, [], true], 'Zeile weg ohne fallback: zu ohne Fokuswechsel, kein onClosed');
        list.append(rowA);
        // Fokus in einen Rahmen der Seite (Markdown-Vorschau): Das Fenster meldet blur, das Dokument hat den Fokus aber
        // weiter (hasFocus) – zu ohne Fokusregel, der Klick des Nutzers in den Rahmen behält den Fokus.
        rowA.focus();
        key(rowA, 'ContextMenu', { code: 'ContextMenu' });
        fireDoc('keyup', { code: 'ContextMenu', target: items0() });
        const inMenu = document.activeElement;
        document.hasFocus = () => true;
        fireWin('blur');
        eq([menuRoot.hidden, closed.length, document.activeElement === inMenu, rowA.getAttribute('data-menu-open')], [true, 0, true, null],
           'Fokus in einem Rahmen: zu, kein Sprung zurück auf die Zeile, kein onClosed');
        """);

    [Fact]
    public void Halten_der_Anordnung_solange_das_Menü_einer_Liste_offen_ist() => Check("""
        const released = [];
        const hold = createMenuHold(() => released.push(menuRoot.hidden));
        const specs = [];
        const fake = result => spec => { specs.push(spec); return result; };
        eq(hold.held(), false, 'anfangs frei');
        eq(hold.show({ items, anchor: rowA, fallback: 'f' }, fake(true)), true, 'Rückgabe von open');
        const a = specs[0];
        eq([hold.held(), a.anchor === rowA, a.fallback, typeof a.onHidden, released], [true, true, 'f', 'function', []],
           'hält; das spec trägt onHidden, der Rest bleibt');
        a.onHidden();
        eq([hold.held(), released.length], [false, 1], 'onHidden: frei, onReleased einmal');
        a.onHidden();
        eq(released.length, 1, 'zweites onHidden desselben Öffnens: nichts');

        // Ersetzen: open schließt dabei das frühere Menü (dessen onHidden kommt während open) – kein Freigeben zwischendurch.
        hold.show({ items }, fake(true));
        const b = specs[1];
        hold.show({ items }, spec => { b.onHidden(); specs.push(spec); return true; });
        const c = specs[2];
        eq([hold.held(), released.length], [true, 1], 'ersetzt: hält weiter, kein Freigeben zwischendurch');
        b.onHidden();
        eq([hold.held(), released.length], [true, 1], 'spätes onHidden des früheren Menüs: nichts');
        c.onHidden();
        eq([hold.held(), released.length], [false, 2], 'neues Menü zu: frei');

        // Nicht geöffnet (keine Einträge, Sperre P5): ohne voriges Menü frei, mit vorigem hält dieses weiter.
        eq([hold.show({ items: [] }, fake(false)), hold.held(), released.length], [false, false, 2], 'nicht geöffnet, kein voriges: frei');
        hold.show({ items }, fake(true));
        const d = specs[4];
        hold.show({ items }, fake(false));
        eq([hold.held(), released.length], [true, 2], 'nicht geöffnet bei offenem Menü: das vorige hält weiter');
        d.onHidden();
        eq([hold.held(), released.length], [false, 3], 'das vorige zu: frei');

        // Mit dem echten Menü: Kontextmenütaste noch gehalten (Sperre P5) – ein Rechtsklick öffnet nicht (false).
        const real = spec => menu.open(spec);
        rowA.focus();
        hold.show({ items, anchor: rowA, via: 'keyboard', restore: rowA, key: { type: 'keydown', key: 'ContextMenu', code: 'ContextMenu' }, onChoose }, real);
        eq([hold.held(), menuRoot.hidden], [true, false], 'echtes Menü mit der Kontextmenütaste offen');
        eq(hold.show({ items, anchor: rowB, via: 'pointer', point: { x: 40, y: 50 }, restore: rowA, onChoose }, real), false,
           'contextmenu vor dem Loslassen: nicht geöffnet (P5)');
        eq([hold.held(), menuRoot.hidden, rowA.getAttribute('data-menu-open'), released.length], [true, false, 'true', 3],
           'das offene Menü hält weiter');
        fireDoc('keyup', { code: 'ContextMenu', target: document.activeElement });
        hold.show({ items, anchor: rowB, via: 'pointer', point: { x: 40, y: 50 }, restore: rowA, onChoose }, real);
        eq([hold.held(), released.length, rowA.getAttribute('data-menu-open'), rowB.getAttribute('data-menu-open')], [true, 3, null, 'true'],
           'echtes Menü ersetzt: kein Freigeben zwischendurch');
        key(items0(), 'Escape', { code: 'Escape' });
        eq([hold.held(), released, document.activeElement === rowA], [false, [true, true, true, true], true],
           'Esc: frei, onReleased erst nach dem Schließen');
        """);

    [Fact]
    public void Gehaltene_Taste_im_Menü_beim_Schließen_durch_neue_Daten() => Check("""
        bubble(rowA, 'mousedown', { button: 2 });
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([menuRoot.hidden, menu.pressedKey()], [false, null], 'Rechtsklick über dem Terminal: offen, keine Taste');
        key(items0(), 'ArrowDown', { code: 'ArrowDown' });
        const last = key(document.activeElement, 'ArrowDown', { code: 'ArrowDown', repeat: true });
        eq(menu.pressedKey() === last, true, 'letztes keydown im Menü gemerkt');
        rowA.remove();
        menu.closeIfDetached();
        eq([menuRoot.hidden, closed, lastTrigger === last, menu.pressedKey()], [true, ['keydown'], true, null],
           'Zeile weg bei gehaltenem ↓: onClosed mit dem letzten keydown (Fokus erst nach dem Loslassen ins Terminal)');
        const r = key(terminal, 'ArrowDown', { code: 'ArrowDown', repeat: true });
        eq([r.prevented, r.stopped], [true, true], 'Wiederholung verschluckt: erreicht Claude nicht');
        eq(fireDoc('keyup', { code: 'ArrowDown', target: terminal }).prevented, false, 'das keyup bleibt unberührt');
        eq(key(terminal, 'ArrowDown', { code: 'ArrowDown', repeat: true }).stopped, false, 'nach dem keyup: unberührt');

        // Vor den neuen Daten losgelassen: kein Auslöser, der Fokus geht sofort.
        list.append(rowA);
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        key(items0(), 'ArrowDown', { code: 'ArrowDown' });
        fireDoc('keyup', { code: 'ArrowDown', target: document.activeElement });
        eq(menu.pressedKey(), null, 'losgelassen: vergessen');
        rowA.remove();
        menu.closeIfDetached();
        eq([closed, lastTrigger], [['keydown', 'ohne'], null], 'losgelassen: onClosed ohne Auslöser');

        // refocus: false (die git-Liste schließt und gibt den Fokus selbst): keine Fokusregel, Wiederholungen verschluckt.
        list.append(rowA);
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        key(items0(), 'ArrowDown', { code: 'ArrowDown' });
        list.hidden = true;
        menu.closeIfDetached({ refocus: false });
        const r2 = key(document.activeElement, 'ArrowDown', { code: 'ArrowDown', repeat: true });
        eq([menuRoot.hidden, closed.length, r2.prevented, r2.stopped], [true, 2, true, true], 'refocus: false – zu ohne Fokusregel, Wiederholung verschluckt');
        fireDoc('keyup', { code: 'ArrowDown', target: document.activeElement });
        list.hidden = false;

        // Neues Öffnen und blur vergessen die Taste (beim blur käme das keyup nie).
        bubble(rowA, 'contextmenu', { clientX: 40, clientY: 50 });
        key(items0(), 'ArrowDown', { code: 'ArrowDown' });
        bubble(rowB, 'contextmenu', { clientX: 40, clientY: 50 });
        eq([menuRoot.hidden, menu.pressedKey()], [false, null], 'neu geöffnet: das alte keydown gilt nicht mehr');
        key(items0(), 'ArrowDown', { code: 'ArrowDown' });
        fireWin('blur');
        eq([menuRoot.hidden, menu.pressedKey(), key(rowB, 'ArrowDown', { code: 'ArrowDown', repeat: true }).stopped], [true, null, false],
           'blur: zu, Taste vergessen, nichts verschluckt');
        """);

    // open bei schon offenem Menü (Zweig in open) – das alte schließt ohne Fokusregel und ohne Wahl, das
    // neue gilt mit seinem restore und seinem onChoose.
    [Fact]
    public void Öffnen_bei_offenem_Menü_ersetzt_es_ohne_Fokusregel() => Check("""
        const fallbacks = [];
        const oldChoices = [];
        rowA.focus();
        menu.open({ items, anchor: rowA, via: 'keyboard', restore: rowA, opener, fallback: () => fallbacks.push('a'),
          onChoose: id => oldChoices.push(id) });
        eq(menu.open({ items: [{ id: 'reveal', label: 'Im Explorer zeigen' }], anchor: rowB, via: 'keyboard', restore: rowB, onChoose }),
           true, 'zweites open: geöffnet');
        eq([rowA.getAttribute('data-menu-open'), opener.getAttribute('aria-expanded'), rowB.getAttribute('data-menu-open'),
            buttons().map(b => b.textContent), document.activeElement === items0(), menuRoot.hidden],
           [null, 'false', 'true', ['Im Explorer zeigen'], true, false], 'altes Menü zu (Markierung, opener), neues offen mit Fokus');
        eq([closed, fallbacks, oldChoices, chosen], [[], [], [], []], 'ohne onClosed, fallback und Wahl des alten');
        key(items0(), 'Enter');
        eq([chosen, oldChoices, document.activeElement === rowB], [[['reveal', 'keydown', true]], [], true],
           'Wahl gilt dem neuen Menü, Fokus auf dessen restore');
        """);

    // spec.onHidden meldet jedes Ende eines Öffnens genau einmal –
    // Wahl, Esc, Druck daneben, Fokus daneben, Größenänderung, Fensterwechsel, close, ein neues open, verschwundener Anker –,
    // nach dem Schließen und der Fokusregel, vor onChoose. Die Listen halten damit ihre Anordnung, solange das Menü an
    // einer ihrer Zeilen offen ist, und ordnen danach neu.
    [Fact]
    public void Jedes_Schließen_meldet_onHidden_genau_einmal() => Check("""
        const log = [];
        const spec = (name, x = {}) => Object.assign({ items, anchor: rowA, via: 'keyboard', restore: rowA,
          onHidden: () => log.push([name, document.activeElement === rowA ? 'zeile' : 'anders', menuRoot.hidden]),
          onChoose: id => log.push(['wahl', id]) }, x);
        rowA.focus();
        menu.open(spec('enter'));
        key(items1(), 'Enter', { code: 'Enter' });
        eq(log, [['enter', 'zeile', true], ['wahl', 'copy-path']], 'Wahl: onHidden nach dem Schließen und der Fokusregel, vor onChoose');
        log.length = 0;
        menu.open(spec('esc'));
        key(items0(), 'Escape', { code: 'Escape' });
        menu.open(spec('druck'));
        bubble(terminal, 'pointerdown', {});
        menu.open(spec('fokus'));
        other.focus();
        menu.open(spec('größe'));
        fireWin('resize');
        menu.open(spec('blur'));
        fireWin('blur');
        menu.open(spec('close'));
        menu.close();
        menu.open(spec('alt'));
        menu.open(spec('neu'));
        eq(log.map(x => x[0]), ['esc', 'druck', 'fokus', 'größe', 'blur', 'close', 'alt'], 'neues open: das alte meldet sich, das neue noch nicht');
        menu.close();
        menu.open(spec('anker', { anchor: rowB }));
        rowB.remove();
        menu.closeIfDetached();
        eq(log.map(x => x[0]), ['esc', 'druck', 'fokus', 'größe', 'blur', 'close', 'alt', 'neu', 'anker'], 'jedes Ende genau einmal');
        eq(log.every(x => x[2] === true), true, 'immer erst nach dem Schließen');
        menu.close();
        fireWin('resize');
        eq(menu.open(spec('leer', { items: [{ kind: 'separator' }] })), false, 'ohne Einträge: nicht geöffnet');
        eq(log.length, 9, 'ohne offenes Menü und ohne Öffnen: kein onHidden');
        """);

    [Fact]
    public void Liste_ohne_Zeile_und_linke_Taste() => Check("""
        const head = bubble(heading, 'contextmenu', { clientX: 5, clientY: 5 });
        eq([head.prevented, opened], [true, []], 'Überschrift: kein Browsermenü, kein Menü');
        eq(bubble(heading, 'mousedown', { button: 2 }).prevented, false, 'rechte Taste neben den Zeilen: unberührt');
        eq(bubble(rowA, 'mousedown', { button: 0 }).prevented, false, 'linke Taste auf der Zeile: unberührt');
        eq(key(rowA, 'F10', { code: 'F10' }).prevented, false, 'F10 ohne Umschalt');
        eq(key(rowA, 'ContextMenu', { code: 'ContextMenu', ctrlKey: true }).prevented, false, 'Strg+Kontextmenütaste');
        eq(key(rowA, 'ContextMenu', { code: 'ContextMenu', isComposing: true }).prevented, false, 'während einer Komposition');
        const rep = key(rowA, 'ContextMenu', { code: 'ContextMenu', repeat: true });
        eq([rep.prevented, rep.stopped], [true, true], 'Wiederholung: verschluckt');
        eq(key(heading, 'ContextMenu', { code: 'ContextMenu' }).prevented, false, 'Taste auf der Überschrift');
        eq([opened, menuRoot.hidden], [[], true], 'kein show');
        """);

    [Fact]   // Feld title je Eintrag → title und aria-description
    public void Titel_eines_Eintrags_als_title_und_aria_description() => Check("""
        const settings = createContextMenu({ id: 'settings-menu', label: 'Einstellungen', doc: document, win, onClosed: () => terminal.focus() });
        const root2 = document.body.childNodes[document.body.childNodes.length - 1];
        settings.open({ items: [{ id: 'a', label: 'Mit Tooltip', kind: 'check', checked: false, title: 'Wirkt ab dem nächsten Start.' },
          { id: 'b', label: 'Ohne' }, { id: 'c', label: 'Leer', title: '' }, { id: 'd', label: 'Kein Text', title: 5 }],
          anchor: opener, via: 'pointer', restore: terminal, opener });
        const items2 = walk(root2, n => n.tagName === 'BUTTON');
        eq(items2.map(b => [b.getAttribute('title'), b.getAttribute('aria-description')]),
           [['Wirkt ab dem nächsten Start.', 'Wirkt ab dem nächsten Start.'], [null, null], [null, null], [null, null]],
           'nur ein nichtleerer Text setzt beide Attribute');
        eq(items2[0].textContent.includes('Wirkt'), false, 'der Titel ist kein sichtbarer Text');
        """);

    [Fact]
    public void Eintrag_mit_Haken_und_Meldung_an_das_Register() => Check("""
        const parts = [];
        let changes = 0;
        const overlays = { track: (isOpen, rect) => { parts.push({ isOpen, rect }); }, changed: () => { changes++; } };
        const settings = createContextMenu({ id: 'settings-menu', label: 'Einstellungen', doc: document, win, overlays,
          onClosed: () => terminal.focus() });
        const root2 = document.body.childNodes[document.body.childNodes.length - 1];
        eq([parts.length, changes, parts[0].isOpen()], [1, 0, false], 'beim Anlegen einmal angemeldet, zu');
        root2.rect = { left: 700, top: 500, right: 940, bottom: 700 };
        settings.open({ items: [{ id: 'a', label: 'Artefakte im Cockpit anzeigen', kind: 'check', checked: true },
          { id: 'b', label: 'claude.ai im Cockpit: abmelden und Daten löschen' }], anchor: opener, via: 'pointer', restore: terminal, opener });
        const items2 = walk(root2, n => n.tagName === 'BUTTON');
        eq(items2.map(b => [b.getAttribute('role'), b.getAttribute('aria-checked')]), [['menuitemcheckbox', 'true'], ['menuitem', null]],
           'Eintrag mit Haken: menuitemcheckbox mit aria-checked');
        eq([items2[0].textContent.includes(DEFAULT_CHECK_MARK), root2.getAttribute('data-checks')], [true, 'true'], 'Haken als Zeichen, Spalte für den Haken');
        eq(document.activeElement === items2[0], true, 'Fokus auf dem ersten Eintrag (ein Haken an einem Schalter ist keine Auswahl)');
        eq([changes, parts[0].isOpen(), parts[0].rect()], [1, true, { left: 700, top: 500, right: 940, bottom: 700 }], 'Öffnen gemeldet, Lage aus dem Menü');
        settings.close();
        eq([changes, parts[0].isOpen()], [2, false], 'Schließen gemeldet');
        settings.open({ items: [{ id: 'a', label: 'A', kind: 'check', checked: false }], anchor: opener, via: 'pointer', restore: terminal, opener });
        eq(walk(root2, n => n.tagName === 'BUTTON')[0].getAttribute('aria-checked'), 'false', 'ohne Haken');
        fireWin('resize');
        eq([changes, parts[0].isOpen()], [4, false], 'Größenänderung schließt und meldet');
        eq(menu.isOpen(), false, 'ein Menü ohne overlays arbeitet wie bisher');
        """);

    [Fact]   // Aussehen der Zentrale nur auf Wunsch, gesperrte Einträge und Tastenhinweise
    public void Glas_Haken_als_Glyphe_gesperrte_Eintraege_und_Tastenhinweis() => Check("""
        const central = createContextMenu({ id: 'central-menu', label: 'Aktionen', doc: document, win, className: 'wb-glass wb-menu',
          checkMark: '\uE73E', onClosed: () => terminal.focus() });
        const root2 = document.body.childNodes[document.body.childNodes.length - 1];
        eq([root2.className, menuRoot.className], ['context-menu wb-glass wb-menu', 'context-menu wb-glass'], 'Klasse der Zentrale nur am Menü, das sie verlangt');
        const picked = [];
        central.open({ items: [{ id: 'a', label: 'Dunkel', kind: 'radio', checked: true },
          { id: 'b', label: 'Fortsetzen', disabled: true, title: 'Läuft in einem anderen Programm.' },
          { id: 'c', label: 'Aus der Ordnerliste entfernen', hint: 'Entf', shortcut: 'Delete' }],
          anchor: opener, via: 'pointer', restore: other, opener, onChoose: id => picked.push(id) });
        const b2 = walk(root2, n => n.tagName === 'BUTTON');
        eq(walk(b2[0], n => n.className === 'context-menu__check')[0].textContent, '\uE73E', 'Haken aus der Symbolschrift');
        eq([b2[1].getAttribute('aria-disabled'), b2[1].getAttribute('title')], ['true', 'Läuft in einem anderen Programm.'], 'gesperrt, mit Grund');
        bubble(b2[1], 'click', { detail: 1 });
        key(b2[1], 'Enter');
        eq([picked, central.isOpen()], [[], true], 'gesperrt: nicht wählbar, das Menü bleibt offen');
        eq(walk(b2[2], n => n.className === 'context-menu__key').map(n => [n.textContent, n.getAttribute('aria-hidden')]), [['Entf', 'true']],
          'Tastenhinweis');
        eq([b2[2].getAttribute('aria-keyshortcuts'), b2[0].getAttribute('aria-keyshortcuts')], ['Delete', null],
          'die Taste für Bildschirmleser (Fix-Runde 1, UX K11)');
        bubble(b2[2], 'click', { detail: 1 });
        eq(picked, ['c'], 'freier Eintrag wählbar');
        menu.open({ items: [{ id: 'x', label: 'X', kind: 'radio', checked: true }], anchor: rowA, via: 'pointer', restore: terminal, onChoose });
        eq([items0().textContent.includes(DEFAULT_CHECK_MARK), walk(menuRoot, n => n.className === 'context-menu__key').length], [true, 0],
          'ohne Optionen: Haken aus ICONS, kein Tastenhinweis (Vorgaben des Cockpits seit UX Teil 1, Task 10)');
        """);

    [Fact]   // Vorgaben des Cockpits – Glas und Haken aus ICONS
    public void Vorgaben_des_Cockpits_Glas_und_Haken() => Check("""
        eq(menuRoot.className, 'context-menu wb-glass', 'ohne Optionen trägt die Wurzel Glas');
        menu.open({ items: [{ id: 'r', label: 'Gewählt', kind: 'radio', checked: true }, { id: 's', label: 'Anderer', kind: 'radio', checked: false },
          { id: 'c', label: 'Schalter', kind: 'check', checked: true }, { id: 'd', label: 'Gesperrt', disabled: true }, { id: 'e', label: 'Frei' }],
          anchor: rowA, via: 'pointer', restore: terminal, onChoose });
        const b = buttons();
        const mark = n => walk(n, x => x.className === 'context-menu__check')[0];
        eq(b.map(n => [n.getAttribute('role'), n.getAttribute('aria-checked')]),
          [['menuitemradio', 'true'], ['menuitemradio', 'false'], ['menuitemcheckbox', 'true'], ['menuitem', null], ['menuitem', null]], 'Rollen und Zustand');
        eq([0, 2].map(i => mark(b[i]).childNodes.map(n => [n.className, n.textContent, n.getAttribute('aria-hidden')])),
          [[['wb-icon wb-icon--small', ICONS.check, 'true']], [['wb-icon wb-icon--small', ICONS.check, 'true']]], 'Haken aus ICONS an den gewählten');
        eq([1, 3, 4].map(i => [mark(b[i]).childNodes.length, mark(b[i]).textContent]), [[0, ''], [0, ''], [0, '']], 'sonst ein leerer Haken (hält den Platz)');
        eq(menuRoot.getAttribute('data-checks'), 'true', 'Spalte für den Haken');
        eq([b[3].getAttribute('aria-disabled'), b[4].getAttribute('aria-disabled')], ['true', null], 'gesperrt über aria-disabled');
        """);

    [Fact]   // die Zentrale setzt eigene Optionen und bekommt genau das Markup von vorher
    public void Zentrale_unveraendert() => Check("""
        const central = createContextMenu({ id: 'central-menu', label: 'Aktionen', doc: document, win, className: 'wb-glass wb-menu',
          checkMark: ICONS.check, symbolClass: 'wb-icon', onClosed: () => terminal.focus() });
        const root2 = document.body.childNodes[document.body.childNodes.length - 1];
        eq(root2.className, 'context-menu wb-glass wb-menu', 'Klassen der Zentrale');
        central.open({ items: [{ id: 'a', label: 'Dunkel', kind: 'radio', checked: true }, { id: 'b', label: 'Hell', kind: 'radio', checked: false },
          { id: 'c', label: 'Gesperrt', disabled: true, hint: 'Entf' }], anchor: opener, via: 'pointer', restore: other, opener, onChoose() {} });
        const b = walk(root2, n => n.tagName === 'BUTTON');
        const mark = n => walk(n, x => x.className === 'context-menu__check')[0];
        eq(b.map(n => mark(n).childNodes.map(c => [c.nodeType, c.textContent])), [[[3, ICONS.check]], [[3, ICONS.check]], []],
          'der Haken ist wie bisher ein Text an jedem Eintrag mit Auswahl (kein eigenes Symbol-Element)');
        eq([b[2].getAttribute('aria-disabled'), walk(b[2], x => x.className === 'context-menu__key').length], ['true', 1], 'gesperrt, Tastenhinweis');
        """);

    // Zustandssymbol je Eintrag, Fuß als Hinweis (kind note) im Namen
    // des Menüs (aria-describedby), Name je Öffnen (label); nur die Zentrale setzt das, das Cockpit bleibt unverändert.
    [Fact]
    public void Symbol_je_Eintrag_Hinweis_und_Name_je_Oeffnen() => Check("""
        const g = h => String.fromCharCode(h);
        const central = createContextMenu({ id: 'central-menu', label: 'Aktionen', doc: document, win, className: 'wb-glass wb-menu',
          checkMark: g(0xE73E), symbolClass: 'wb-icon', onClosed: () => terminal.focus() });
        const root2 = document.body.childNodes[document.body.childNodes.length - 1];
        central.open({ label: 'Nebeneinander mit', items: [{ kind: 'heading', label: 'Nebeneinander mit' },
          { id: 'a', label: 'Zentrale bauen', symbol: g(0xE895), symbolClass: 'wb-st--running', hint: 'Beta' },
          { id: 'b', label: 'Lose', symbol: g(0xE708), symbolClass: 'wb-st--idle', hint: 'Alpha' },
          { kind: 'separator' }, { kind: 'note', label: 'Weitere: Strg+Klick oder Strg+Leertaste in der Liste' }],
          anchor: opener, via: 'pointer', restore: other, opener, onChoose() {} });
        const b = walk(root2, n => n.tagName === 'BUTTON');
        const sym = n => walk(n, x => x.className.split(' ').includes('context-menu__symbol'))[0] ?? null;
        eq(b.map(n => [sym(n).textContent, sym(n).className, sym(n).getAttribute('aria-hidden')]),
          [[g(0xE895), 'context-menu__symbol wb-icon wb-st--running', 'true'], [g(0xE708), 'context-menu__symbol wb-icon wb-st--idle', 'true']],
          'Zustandssymbol je Eintrag, versteckt, Farbe über die Klasse');
        const note = walk(root2, n => n.className === 'context-menu__note')[0];
        eq([note.textContent, note.getAttribute('role'), root2.getAttribute('aria-describedby'), note.id, root2.getAttribute('aria-label'),
            root2.getAttribute('data-symbols'), root2.getAttribute('data-checks')],
          ['Weitere: Strg+Klick oder Strg+Leertaste in der Liste', 'presentation', 'central-menu-note-1', 'central-menu-note-1', 'Nebeneinander mit',
            'true', 'false'], 'Fuß als Hinweis, Name des Menüs je Öffnen');
        central.open({ items: [{ id: 'c', label: 'Lösen' }], anchor: opener, via: 'pointer', restore: other, opener, onChoose() {} });
        eq([root2.getAttribute('aria-label'), root2.getAttribute('aria-describedby'), root2.getAttribute('data-symbols'),
            walk(root2, n => n.className.split(' ').includes('context-menu__symbol')).length],
          ['Aktionen', null, 'false', 0], 'nächstes Öffnen ohne Angaben: Standardname, kein Hinweis, keine Symbole');
        menu.open({ items: [{ id: 'x', label: 'X' }], anchor: rowA, via: 'pointer', restore: terminal, onChoose });
        eq([menuRoot.getAttribute('aria-label'), walk(menuRoot, n => n.className.split(' ').includes('context-menu__symbol')).length],
          ['Aktionen der Datei', 0], 'Cockpit unverändert');
        """);}
