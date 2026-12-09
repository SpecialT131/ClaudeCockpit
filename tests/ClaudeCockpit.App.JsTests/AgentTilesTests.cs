// AgentTilesTests.cs – Tests für agent-tiles.js mit Schein-DOM und Schein-Uhr
// Zweck: prüft die DOM-Schicht ohne Fenster: Gruppen mit Überschrift und Symbol, Leersatz, Texte aus Claudes Daten nur
//        als Text, Abgleich über Schlüssel (nur geänderte Kacheln neu befüllen, nichts unnötig verschieben),
//        Einfrieren der Anordnung bei Maus über der Liste, Einklappen fertiger Kacheln (auch ohne finished ab dem
//        ersten Sehen) und die Zeile „n fertig“, „Frühere Sitzung“ als Knopf, Klicks (öffnen, anheften, Workflow aufklappen,
//        „⧉“), Auswahl, Fokus bleibt bei Host-Nachrichten unverändert, Höhenverteilung nach dem Messen, Ausnahme
//        data-pointer-focus="take" nur an Knöpfen, die die Detailansicht öffnen. Jint hat kein
//        DOM; das Schein-Dokument bildet nur nach, was agent-tiles.js und dom.js benutzen. Das echte Verhalten im
//        Fenster (Zeiten, 30 Kacheln, Maus über CDP) belegt der Rauchtest.
//        Dateizähler in den Kennzahlen und Zeile .tile__branch, die bei der Höhenverteilung als Zusatzzeile zählt.
//        Schein-Elemente mit style (setProperty/removeProperty, CSSOM) – der
//        Aufgabenblock und die Teammate-Kacheln schreiben Breiten und Variablen darüber; Team-Rahmen
//        und Aufgaben prüft TeamFrameTests. 📌 über onPress (Eingabetaste beim
//        ersten keydown, gehalten ohne Wirkung).
//        Knopf „⧉“ der Workflow-Kachel springt ins Agentenfenster; Kasten bei offenem Fenster.
//        Zeile „‹n› im Hintergrund“ (Knopf #sidebar-background) mit Klick ins Agentenfenster.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentTilesTests
{
    private const string FakeDom = """
        let clock = Date.UTC(2026, 9, 21, 10, 5, 0);
        Date.now = () => clock;
        const timers = new Map();
        let nextTimer = 1;
        globalThis.setInterval = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, ms, at: clock + ms }); return id; };
        globalThis.clearInterval = id => { timers.delete(id); };
        const advance = ms => {
          const end = clock + ms;
          for (;;) {
            let next = null;
            for (const entry of timers) if (entry[1].at <= end && (!next || entry[1].at < next[1].at)) next = entry;
            if (!next) break;
            clock = next[1].at;
            next[1].at += next[1].ms;
            next[1].fn();
          }
          clock = end;
        };
        let frames = [];
        globalThis.requestAnimationFrame = fn => { frames.push(fn); return frames.length; };
        const flushFrames = () => { const list = frames; frames = []; for (const fn of list) fn(clock); };
        let resized = null;
        globalThis.ResizeObserver = class { constructor(fn) { resized = fn; } observe() {} disconnect() {} };
        globalThis.getComputedStyle = () => ({
          paddingTop: '8px', paddingBottom: '8px',
          getPropertyValue: name => ({ '--tile-line-height': ' 18px', '--tile-chrome': ' 16px', '--tile-gap': ' 4px' })[name] ?? '',
        });
        let moves = 0;
        const sibling = node => {
          const parent = node.parentNode;
          return parent ? parent.childNodes[parent.childNodes.indexOf(node) + 1] ?? null : null;
        };
        class FakeText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
          get nextSibling() { return sibling(this); }
        }
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = ''; this.title = '';
            this.clientHeight = 0; this.detaches = 0;
            this.style = { props: {}, setProperty(k, v) { this.props[k] = String(v); }, removeProperty(k) { delete this.props[k]; } };
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          insertBefore(node, ref) {
            if (node.parentNode) {
              if (node.contains(document.activeElement)) document.activeElement = document.body; // wie im Browser
              node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1); moves++; node.detaches++;
            }
            const at = ref ? this.childNodes.indexOf(ref) : this.childNodes.length;
            this.childNodes.splice(at < 0 ? this.childNodes.length : at, 0, node);
            node.parentNode = this;
            return node;
          }
          appendChild(node) { return this.insertBefore(node, null); }
          append(...nodes) { for (const n of nodes) this.insertBefore(typeof n === 'object' ? n : new FakeText(n), null); }
          remove() {
            const parent = this.parentNode;
            if (parent && this.contains(document.activeElement)) document.activeElement = document.body;
            if (parent) { parent.childNodes.splice(parent.childNodes.indexOf(this), 1); this.parentNode = null; this.detaches++; }
          }
          replaceChildren(...nodes) {
            for (const c of this.childNodes) {
              if (c.contains?.(document.activeElement)) document.activeElement = document.body;
              c.parentNode = null; c.detaches = (c.detaches ?? 0) + 1;
            }
            this.childNodes = [];
            this.append(...nodes);
          }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { this.replaceChildren(); if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { delete this.attrs[k]; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          fire(type, ev = {}) {
            const e = Object.assign({ target: this, preventDefault() {}, stopPropagation() {} }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() { document.activeElement = this; }
          get offsetHeight() { return 0; }
        }
        globalThis.document = {
          body: new FakeElement('body'),
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createElementNS: (ns, tag) => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
        };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];
        const tileOf = key => byClass(panel, 'tile').find(t => t.dataset.key === key);
        const group = id => byClass(panel, 'tile-group').find(g => g.dataset.group === id);
        const keysOf = id => group(id) ? byClass(group(id), 'tile').map(t => t.dataset.key) : null;
        const T = (h, m, s) => `2026-10-21T${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}+00:00`;
        const a = (id, state, extra = {}) => ({
          id, kind: 'subagent', name: id, agentType: 'Explore', description: null, task: null, model: 'Opus 5.5', state,
          attention: null, contextTokens: 1000, outputTokens: 100, tools: 1, started: T(10, 0, 0), finished: null,
          lastTool: null, lastText: null, recent: [], workflowKey: null, currentSession: true, version: 1, ...extra,
        });
        const snap = (agents, workflows = []) => ({ agents, workflows, activeCount: 0, waitingCount: 0 });
        const panel = new FakeElement('div');
        panel.clientHeight = 4000;
        const terminal = new FakeElement('textarea');
        document.activeElement = terminal;
        const sent = [];
        const opened = [];
        const tiles = createAgentTiles(panel, { send: (type, fields) => sent.push([type, fields]), onOpen: id => opened.push(id) });

        """;

    private static void Check(string body) => JsModule.Load("agent-tiles.js", "agent-states.js", "icons.js").Check(FakeDom + body);

    [Fact]
    public void Gruppen_mit_Überschrift_Texte_als_Text_und_Leersatz() => Check("""
        const empty = one(panel, 'sidebar__empty');
        eq([one(empty, 'sidebar__empty-text').textContent, empty.hidden], ['Noch keine Agenten in dieser Sitzung.', false], 'Leersatz ohne Kacheln');
        tiles.update(snap([
          a('r', 'running', { name: '<b>Explore</b>', description: 'TODO-Suche', recent: ['Grep TODO'] }),
          a('w', 'waiting', { attention: { kind: 'permission', tool: 'Bash', summary: 'dotnet test' } }),
          a('d', 'done', { finished: T(10, 4, 50), lastText: 'Ergebnis' }),
        ]));
        eq(empty.hidden, true, 'Leersatz weg, sobald es Kacheln gibt');
        eq(byClass(panel, 'tile-group').map(g => g.dataset.group), ['waiting', 'running', 'done'], 'Gruppen in fester Reihenfolge');
        // UX Teil 2, Task 6 (Entwurf 6.2.3): Symbol, Wort und Zahl als eigene Teile statt „Läuft · 1“.
        eq(byClass(panel, 'tile-group__heading').map(h => [h.tagName, one(h, 'tile-group__label').textContent, one(h, 'wb-count').textContent]),
          [['H3', 'Wartet', '1'], ['H3', 'Läuft', '1'], ['H3', 'Fertig', '1']], 'Überschriften: Wort und Zahl getrennt');
        eq(byClass(panel, 'tile-group__symbol').every(s => s.attrs['aria-hidden'] === 'true'), true, 'Gruppensymbol aria-hidden');
        eq(['waiting', 'running', 'done'].map(id => one(one(group(id), 'tile-group__symbol'), 'wb-icon').textContent),
          [ICONS.waiting, ICONS.running, ICONS.done], 'Zustandssymbol je Gruppe aus ICONS');
        eq(byClass(panel, 'tile-group__heading').flatMap(h => byClass(h, 'wb-icon--spin')).length, 0, 'das Gruppensymbol dreht nie');
        eq(byClass(panel, 'tile-group__extra').map(x => x.hidden), [true, true, true], 'ohne Zusatz verborgen');
        eq(byClass(panel, 'tile-group').map(g => one(g, 'tile-list').attrs.role), ['list', 'list', 'list'], 'Listen mit role="list"');
        const r = tileOf('a:r');
        eq([r.dataset.state, r.dataset.kind, r.attrs.role], ['running', 'subagent', 'listitem'], 'Kachel mit Zustand und Art');
        eq(one(r, 'tile__name').textContent, '<b>Explore</b> · TODO-Suche', 'Name aus Claudes Daten bleibt Text');
        eq([one(r, 'tile__state').textContent, one(r, 'tile__time').textContent, one(r, 'tile__status').className], ['läuft', '5:00', 'tile__status state-running'], 'Status');
        eq([one(one(r, 'state-symbol'), 'wb-icon').textContent, one(r, 'state-symbol').attrs['aria-hidden']], [ICONS.running, 'true'], 'Symbol');
        eq(plainWords(one(r, 'tile__meta').textContent), 'Subagent · Opus 5.5 · 1k Kontext · ↓ 100 · 1 Tool', 'Kennzahlen');
        eq(one(r, 'tile__meta').attrs.title, 'Kontext 1.000 Tokens · Ausgabe 100 Tokens · 1 Tool', 'Kennzahlen ausführlich');
        eq(byClass(r, 'tile__line').map(l => plainWords(l.textContent)), ['Grep TODO'], 'Arbeitszeile');
        eq(one(r, 'tile__main').tagName + '/' + one(r, 'tile__main').attrs.type, 'BUTTON/button', 'Inhalt ist ein Knopf');
        eq(plainWords(one(tileOf('a:w'), 'tile__attention').textContent), 'Freigabe: Bash „dotnet test“', 'Wartegrund');
        eq(byClass(tileOf('a:d'), 'tile__line').map(l => plainWords(l.textContent)), ['Ergebnis'], 'Ergebnis der fertigen Kachel');
        eq(document.activeElement === terminal, true, 'Aktualisierung ändert den Fokus nicht');
        tiles.update(snap([]));
        eq([empty.hidden, byClass(panel, 'tile').length], [false, 0], 'wieder leer');
        """);

    [Fact]
    public void Leere_Liste_mit_Symbol_und_Titel() => Check("""
        // UX Teil 2, Task 6 (Entwurf 6.2.3, „leer“): Symbol agents 32 px, Titel „Keine Agenten“, Satz wie bisher; der Kasten bei offenem Agentenfenster
        // nutzt weiter den Satz.
        const empty = one(panel, 'sidebar__empty');
        const big = one(empty, 'wb-icon--large');
        eq([big.textContent, big.className, big.attrs['aria-hidden']], [ICONS.agents, 'wb-icon wb-icon--large', 'true'], 'Symbol groß, aria-hidden');
        eq([one(empty, 'sidebar__empty-title').textContent, one(empty, 'sidebar__empty-text').textContent],
          ['Keine Agenten', 'Noch keine Agenten in dieser Sitzung.'], 'Titel und Satz');
        tiles.setAgentWindowOpen(true);
        eq(one(one(panel, 'agent-window-box'), 'agent-window-box__summary').textContent, 'Noch keine Agenten in dieser Sitzung.', 'der Kasten nutzt den Satz');
        """);

    [Fact]
    public void Angeheftet_ohne_Zustandssymbol() => Check("""
        // Fix-Runde 1, K5 (UC16): die Gruppe „Angeheftet“ trägt kein Zustandssymbol, nur Wort und Zahl.
        tiles.update(snap([a('x', 'running', { started: T(10, 0, 0) }), a('y', 'running', { started: T(10, 0, 1) })]));
        one(tileOf('a:x'), 'tile__pin').fire('click');
        const head = one(group('pinned'), 'tile-group__heading');
        eq([byClass(head, 'tile-group__symbol').length, byClass(head, 'wb-icon').length], [0, 0], 'kein Zustandssymbol');
        eq([one(head, 'tile-group__label').textContent, one(head, 'wb-count').textContent], ['Angeheftet', '1'], 'Wort und Zahl');
        eq(one(one(group('running'), 'tile-group__heading'), 'wb-icon').textContent, ICONS.running, 'andere Gruppen behalten ihr Symbol');
        """);

    [Fact]
    public void Frühere_Sitzung_mit_Wartenden_zeigt_den_Wartetext() => Check("""
        tiles.update(snap([a('x', 'running'), a('o1', 'waiting', { currentSession: false, attention: { kind: 'permission', tool: 'Bash', summary: 'ls' } }),
          a('o2', 'waiting', { currentSession: false })]));
        const head = one(group('earlier'), 'tile-group__heading');
        eq([one(head, 'tile-group__label').textContent, one(head, 'wb-count').textContent, one(head, 'tile-group__extra').textContent, one(head, 'tile-group__extra').hidden],
          ['Frühere Sitzung', '2', '2 warten', false], 'Zusatz = Wartetext, nur Wörter');
        eq(one(head, 'tile-group__extra').textContent.length, '2 warten'.length, 'ohne Zeichen');
        """);

    [Fact]
    public void Nur_geänderte_Kacheln_werden_neu_befüllt() => Check("""
        const list = [a('x', 'running', { started: T(10, 0, 0) }), a('y', 'running', { started: T(10, 0, 1) }),
          a('z', 'running', { started: T(10, 0, 2) })];
        tiles.update(snap(list));
        const heads = () => Object.fromEntries(byClass(panel, 'tile').map(t => [t.dataset.key, one(t, 'tile__meta')]));
        const before = heads();
        const roots = byClass(panel, 'tile');
        // Auch ein gleicher Wert erzeugt im Browser einen Mutationsdatensatz – der Leersatz wird nur bei
        // Änderung geschrieben.
        const empty = one(panel, 'sidebar__empty');
        let hiddenValue = empty.hidden;
        let hiddenWrites = 0;
        Object.defineProperty(empty, 'hidden', { get: () => hiddenValue, set: v => { hiddenWrites++; hiddenValue = v; } });
        moves = 0;
        tiles.update(snap([list[0], { ...list[1], version: 2, recent: ['Read a.cs'] }, list[2]]));
        const after = heads();
        eq(['a:x', 'a:y', 'a:z'].map(k => before[k] === after[k]), [true, false, true], 'nur y neu befüllt');
        eq(byClass(panel, 'tile').every((t, i) => t === roots[i]), true, 'Kachel-Elemente bleiben');
        eq(moves, 0, 'nichts verschoben');
        eq([hiddenValue, hiddenWrites], [true, 0], 'Leersatz nicht neu geschrieben');
        eq(byClass(tileOf('a:y'), 'tile__line').map(l => plainWords(l.textContent)), ['Read a.cs'], 'neuer Inhalt');
        tiles.update(snap([list[0], { ...list[1], version: 3, state: 'done', finished: T(10, 4, 59) }, list[2]]));
        eq([keysOf('running'), keysOf('done'), moves], [['a:x', 'a:z'], ['a:y'], 1], 'Wechsel der Gruppe: eine Verschiebung');
        """);

    [Fact]
    public void Maus_über_der_Liste_friert_die_Anordnung_ein() => Check("""
        tiles.update(snap([a('a', 'running', { started: T(10, 0, 0) }), a('b', 'running', { started: T(10, 0, 1) })]));
        panel.fire('pointerenter');
        tiles.update(snap([
          a('a', 'done', { started: T(10, 0, 0), finished: T(10, 4, 59), version: 2 }),
          a('b', 'running', { started: T(10, 0, 1) }),
          a('d', 'running', { started: T(9, 0, 0) }),
        ]));
        eq([keysOf('running'), keysOf('done')], [['a:a', 'a:b', 'a:d'], null], 'a bleibt an seinem Platz, d ans Ende');
        eq(tileOf('a:a').dataset.state, 'done', 'Inhalt trotzdem aktuell');
        advance(1000);
        eq(keysOf('running'), ['a:a', 'a:b', 'a:d'], 'der Takt ordnet nicht neu');
        panel.fire('pointerleave');
        eq([keysOf('running'), keysOf('done')], [['a:d', 'a:b'], ['a:a']], 'beim Verlassen sofort neu geordnet');
        """);

    [Fact]
    public void Eingefroren_verschwinden_fertige_Kacheln_nicht() => Check("""
        // Die Maus liegt über der Liste, während drei laufende Agenten fertig werden und ihre Einklappfrist abläuft.
        const three = (state, extra = {}) => ['a', 'b', 'c'].map((id, i) => a(id, state, { started: T(10, 0, i), ...extra }));
        tiles.update(snap(three('running')));
        panel.fire('pointerenter');
        tiles.update(snap(three('done', { finished: T(10, 4, 59), version: 2 })));
        eq([keysOf('running'), keysOf('done')], [['a:a', 'a:b', 'a:c'], null], 'fertig, aber an der alten Stelle');
        advance(31000);
        tiles.update(snap(three('done', { finished: T(10, 4, 59), version: 3 })));
        eq(keysOf('running'), ['a:a', 'a:b', 'a:c'], 'nach Ablauf der Frist noch sichtbar (Einklappen wartet)');
        eq(byClass(panel, 'tile-more').length, 0, 'keine Zeile „n fertig“ in der alten Gruppe');
        eq(tileOf('a:a').dataset.state, 'done', 'Inhalt aktuell');
        panel.fire('pointerleave');
        eq([keysOf('running'), keysOf('done'), plainWords(one(panel, 'tile-more').textContent)], [null, [], '3 fertig'],
           'nach dem Verlassen eingeklappt, was fällig ist');
        """);

    [Fact]
    public void Fertige_klappen_ein_und_Zeile_n_fertig_klappt_auf() => Check("""
        const old = T(10, 4, 0);
        tiles.update(snap([
          a('d1', 'done', { finished: old, started: T(10, 0, 1) }), a('d2', 'done', { finished: old, started: T(10, 0, 2) }),
          a('d3', 'stopped', { finished: old, started: T(10, 0, 3) }), a('e', 'error', { finished: old, started: T(10, 0, 4) }),
          a('n', 'done', { started: T(10, 0, 5) }),
        ]));
        eq(keysOf('done'), ['a:e', 'a:n'], 'Fehler und Kachel ohne finished sichtbar');
        const more = () => one(panel, 'tile-more');
        // UX Teil 2, Task 6 (P-9): „3 fertig“ statt „+ 3 fertig“, der Pfeil zeigt das Aufklappen, Symbol done davor.
        const arrow = () => one(one(more(), 'tile-more__arrow'), 'wb-icon').textContent;
        eq([more().tagName, plainWords(more().textContent), more().attrs['aria-expanded'], arrow()], ['BUTTON', '3 fertig', 'false', ICONS.chevronRight], 'Zeile „3 fertig“');
        eq([one(one(more(), 'tile-more__symbol'), 'wb-icon').textContent, one(more(), 'tile-more__symbol').attrs['aria-hidden']], [ICONS.done, 'true'], 'Symbol done');
        const doneHead = one(group('done'), 'tile-group__heading');
        eq([one(doneHead, 'tile-group__label').textContent, one(doneHead, 'wb-count').textContent, one(doneHead, 'tile-group__extra').textContent, one(doneHead, 'tile-group__extra').hidden],
          ['Fertig', '5', 'davon 1 Fehler', false], 'Überschrift zählt alle, Fehler als Zusatz');
        advance(31000);
        eq(keysOf('done'), ['a:e'], 'ohne finished 30 s nach dem ersten Sehen eingeklappt');
        eq(plainWords(more().textContent), '4 fertig', 'jetzt vier eingeklappt');
        panel.fire('pointerenter');
        more().fire('click');
        eq(keysOf('done'), ['a:d1', 'a:d2', 'a:d3', 'a:e', 'a:n'], 'aufgeklappt, auch mit der Maus über der Liste');
        eq([plainWords(more().textContent), more().attrs['aria-expanded'], arrow()], ['4 fertig', 'true', ICONS.chevronDown], 'aufgeklappt: gleiches Wort, Pfeil nach unten, aria-expanded');
        more().fire('click');
        eq(keysOf('done'), ['a:e'], 'wieder eingeklappt');
        tiles.applyConfig({ collapseDoneSeconds: 0 });
        eq([keysOf('done').length, byClass(panel, 'tile-more').length], [5, 0], '0 = nie einklappen');
        tiles.applyConfig(undefined);
        eq(keysOf('done').length, 5, 'ohne Angabe 30 s: Einklappen wartet, solange die Maus über der Liste ist');
        panel.fire('pointerleave');
        eq(keysOf('done'), ['a:e'], 'ohne Angabe 30 s: nach dem Verlassen eingeklappt');
        """);

    [Fact]
    public void Frühere_Sitzung_eingeklappt_mit_Knopf() => Check("""
        tiles.update(snap([a('x', 'running'), a('o1', 'done', { currentSession: false, finished: T(10, 4, 0) }),
          a('o2', 'running', { currentSession: false })]));
        const toggle = one(group('earlier'), 'tile-group__toggle');
        eq([toggle.tagName, toggle.attrs['aria-expanded']], ['BUTTON', 'false'], 'Knopf');
        const chevron = () => one(one(group('earlier'), 'tile-group__symbol'), 'wb-icon').textContent;
        eq([chevron(), one(toggle, 'tile-group__label').textContent, one(toggle, 'wb-count').textContent], [ICONS.chevronRight, 'Frühere Sitzung', '2'], 'Pfeil, Wort und Zahl');
        eq(keysOf('earlier'), [], 'eingeklappt');
        toggle.fire('click');
        eq([keysOf('earlier'), one(group('earlier'), 'tile-group__toggle').attrs['aria-expanded'], chevron()], [['a:o1', 'a:o2'], 'true', ICONS.chevronDown], 'aufgeklappt');
        eq(document.activeElement === terminal, true, 'Fokus unverändert');
        """);

    // „Liste“ schließt das Detail beim ersten keydown der Eingabetaste und legt den Fokus auf die Kachel; die
    // Wiederholungen der noch gedrückten Taste dürfen dort keinen Klick auslösen (der Browser klickt bei jedem wiederholten Enter).
    [Fact]
    public void Gehaltene_Eingabetaste_auf_der_Kachel_oeffnet_nichts()=> Check("""
        tiles.update(snap([a('x', 'running')]));
        const main = one(tileOf('a:x'), 'tile__main');
        let prevented = 0;
        const press = x => { const before = prevented; main.fire('keydown', { key: 'Enter', repeat: false, preventDefault: () => { prevented++; }, ...x }); return prevented > before; };
        const first = press({});
        eq([first, opened], [false, []], 'erstes Drücken: der Browser klickt (Maus und einmaliges Enter bleiben)');
        const held = press({ repeat: true });
        eq([held, opened], [true, []], 'Wiederholung: preventDefault, kein Klick, nichts geöffnet');
        main.fire('click');
        eq(opened, ['x'], 'Klick öffnet weiter');
        """);

    [Fact]
    public void Klicks_öffnen_heften_an_und_klappen_Workflows_auf() => Check("""
        const run = { key: 'run-1', name: 'review-branch', state: 'running', agentCount: 2, doneCount: 0, started: T(10, 0, 0),
          finished: null, gates: [{ index: 0, title: 'Prüfen', state: 'running', total: 2, done: 0, agentIds: ['p1', 'p2'] }],
          totalTokens: null, totalToolCalls: null, currentSession: true, version: 1 };
        tiles.update(snap([a('x', 'running'), a('p1', 'running', { workflowKey: 'run-1', started: T(10, 0, 1) }),
          a('p2', 'waiting', { workflowKey: 'run-1', started: T(10, 0, 2), attention: { kind: 'question', tool: 'AskUserQuestion', summary: 'Welche?' } })], [run]));
        one(tileOf('a:x'), 'tile__main').fire('click');
        eq(opened, ['x'], 'Klick auf die Agenten-Kachel öffnet');
        const wf = () => tileOf('w:run-1');
        eq([wf().dataset.state, wf().dataset.kind, one(wf(), 'tile__counter').textContent], ['waiting', 'workflow', '0/2'], 'Workflow-Kachel');
        eq(byClass(wf(), 'tile__line').map(l => plainWords(l.textContent)), ['Prüfen: 1 läuft, 1 wartet'], 'Gate-Zeile');
        eq(one(wf(), 'tile__main').attrs['aria-expanded'], 'false', 'zugeklappt');
        one(wf(), 'tile__main').fire('click');
        eq([one(wf(), 'tile__main').attrs['aria-expanded'], byClass(wf(), 'tile-child').map(c => [c.tagName, c.dataset.id])],
          ['true', [['BUTTON', 'p1'], ['BUTTON', 'p2']]], 'Agenten des Laufs aufgeklappt');
        byClass(wf(), 'tile-child')[1].fire('click');
        eq(opened, ['x', 'p2'], 'Klick auf einen Agenten des Laufs öffnet ihn');
        const win = one(wf(), 'tile__window');
        eq([win.tagName, win.attrs['aria-label'], win.attrs.title, one(win, 'wb-icon').textContent],
          ['BUTTON', 'Im Agentenfenster zeigen', 'Im Agentenfenster zeigen', ICONS.agentWindow], 'Knopf mit Symbol');
        win.fire('click');
        eq(sent, [['agent-window-open', { runKey: 'run-1' }]], 'Knopf springt ins Agentenfenster (Plan Stufe 3a, Task 12)');
        const pin = one(tileOf('a:x'), 'tile__pin');
        eq([pin.attrs['aria-pressed'], pin.attrs['aria-label']], ['false', 'Kachel anheften'], 'nicht angeheftet');
        panel.fire('pointerenter');
        pin.fire('click');
        eq([byClass(panel, 'tile-group')[0].dataset.group, keysOf('pinned'), keysOf('running')], ['pinned', ['a:x'], null], 'angeheftet oben');
        eq([pin.attrs['aria-pressed'], pin.attrs['aria-label']], ['true', 'Kachel lösen'], 'Knopf zeigt den Zustand');
        // Review 7, K1: 📌 über onPress – Eingabetaste beim ersten keydown (ohne Klick des Browsers), gehalten ohne Wirkung.
        let pinPrevented = 0;
        const pinKey = x => pin.fire('keydown', { key: 'Enter', repeat: false, preventDefault: () => { pinPrevented++; }, ...x });
        pinKey({ repeat: true });
        eq([pin.attrs['aria-pressed'], pinPrevented], ['true', 1], 'gehaltene Eingabetaste am 📌 der Kachel wirkt nicht');
        pinKey();
        eq([pin.attrs['aria-pressed'], pinPrevented, keysOf('pinned')], ['false', 2, null], 'Eingabetaste löst');
        pin.fire('click');
        eq([pin.attrs['aria-pressed'], keysOf('pinned')], ['true', ['a:x']], 'Klick (Maus, Leertaste) heftet wieder an');
        tiles.setSelected('x');
        eq([tileOf('a:x').dataset.selected, one(tileOf('a:x'), 'tile__main').attrs['aria-current']], ['true', 'true'], 'gewählt');
        tiles.setSelected('p1');
        eq([tileOf('a:x').dataset.selected, one(tileOf('a:x'), 'tile__main').attrs['aria-current'],
          byClass(wf(), 'tile-child')[0].attrs['aria-current']], [undefined, undefined, 'true'], 'Auswahl im Lauf');
        eq(document.activeElement === terminal, true, 'kein Fokuswechsel von selbst');
        """);

    [Fact]
    public void Workflow_Kachel_springt_ins_Agentenfenster() => Check("""
        const run = { key: 'w1', name: 'review', state: 'running', agentCount: 1, doneCount: 0, started: T(10, 0, 0),
          finished: null, gates: [], totalTokens: null, totalToolCalls: null, currentSession: true, version: 1 };
        tiles.update(snap([a('p1', 'running', { workflowKey: 'w1' })], [run]));
        const win = one(tileOf('w:w1'), 'tile__window');
        eq([win.attrs['aria-label'], win.attrs.title, one(win, 'wb-icon').textContent], ['Im Agentenfenster zeigen', 'Im Agentenfenster zeigen', ICONS.agentWindow], 'Name und Symbol des Knopfs');
        let prevented = 0;
        const key = x => win.fire('keydown', { key: 'Enter', repeat: false, preventDefault: () => { prevented++; }, ...x });
        key();
        key({ repeat: true });
        key({ repeat: true });
        eq([sent, prevented], [[['agent-window-open', { runKey: 'w1' }]], 3], 'gehaltene Eingabetaste schickt genau einmal');
        win.fire('click');
        eq(sent.length, 2, 'Klick schickt');
        """);

    [Fact]
    public void Offenes_Fenster_zeigt_nur_Zähler_Wartende_und_Knopf() => Check("""
        const run = { key: 'run-1', name: 'review', state: 'running', agentCount: 1, doneCount: 0, started: T(10, 0, 0),
          finished: null, gates: [], totalTokens: null, totalToolCalls: null, currentSession: true, version: 1 };
        const perm = since => ({ kind: 'permission', tool: 'Bash', summary: 'dotnet test', since });
        tiles.update(snap([
          a('r', 'running'), a('d', 'done', { finished: T(10, 4, 0) }),
          a('w1', 'waiting', { started: T(10, 0, 1), attention: perm(T(10, 3, 0)) }),
          a('w2', 'waiting', { started: T(10, 0, 2), attention: perm(T(10, 2, 0)) }),
          a('wf', 'waiting', { started: T(10, 0, 3), workflowKey: 'run-1', attention: perm(T(10, 1, 0)) }),
          a('old', 'waiting', { currentSession: false, attention: perm(T(10, 0, 30)) }),
        ], [run]));
        const box = one(panel, 'agent-window-box');
        eq([box.hidden, panel.dataset.agentWindow ?? null], [true, null], 'zu: kein Kasten');
        tiles.setAgentWindowOpen(true);
        eq([box.hidden, panel.dataset.agentWindow], [false, 'open'], 'offen: Kasten da, übriger Inhalt per Attribut verborgen');
        eq(plainWords(one(box, 'agent-window-box__summary').textContent), '3 warten · 1 läuft · 1 fertig',
          'Zählerzeile nur der aktuellen Sitzung');
        const counts = byClass(one(box, 'agent-window-box__summary'), 'aw-count');
        eq(counts.map(n => n.className), ['aw-count state-waiting', 'aw-count state-running', 'aw-count state-done'], 'Farbe je Zustand (K3b)');
        eq(counts.map(n => n.childNodes[0].attrs['aria-hidden']), ['true', 'true', 'true'], 'Symbole aria-hidden (K3b)');
        const waiting = byClass(box, 'tile');
        eq(waiting.map(t => t.dataset.key), ['a:wf', 'a:w2', 'a:w1'],
          'wartende (auch aus Workflow) nach attention.since, nicht die frühere Sitzung');
        eq([waiting[0].attrs.role, plainWords(one(waiting[0], 'tile__attention').textContent)], ['listitem', 'Freigabe: Bash „dotnet test“'], 'Wartegrund');
        const button = one(box, 'sidebar__agent-window');
        eq([button.tagName, button.attrs.id, button.attrs.type, plainWords(button.textContent)], ['BUTTON', 'sidebar-agent-window', 'button', 'Alle im Agentenfenster'],
          'Knopf');
        one(waiting[1], 'tile__main').fire('click');
        eq(opened, ['w2'], 'Klick auf eine Kachel: Schublade wie heute');
        button.fire('click');
        button.fire('keydown', { key: 'Enter', repeat: false });
        button.fire('keydown', { key: 'Enter', repeat: true });
        eq(sent, [['agent-window-open', {}], ['agent-window-open', {}]], 'je Druck genau ein agent-window-open');
        // Neue Daten bei offenem Fenster: nur Zähler und Wartende.
        tiles.update(snap([a('r', 'done'), a('w1', 'waiting', { started: T(10, 0, 1), attention: perm(T(10, 3, 0)) })]));
        eq([plainWords(one(box, 'agent-window-box__summary').textContent), byClass(box, 'tile').map(t => t.dataset.key)],
          ['1 wartet · 1 fertig', ['a:w1']], 'Zähler und Wartende folgen');
        tiles.update(snap([a('r', 'done')]));
        eq([byClass(box, 'tile').length, plainWords(one(box, 'agent-window-box__summary').textContent)], [0, '1 fertig'], 'keine Wartenden');
        tiles.update(snap([]));
        eq(one(box, 'agent-window-box__summary').textContent, 'Noch keine Agenten in dieser Sitzung.', 'ohne Agenten der Leersatz');
        eq(document.activeElement === terminal, true, 'kein Fokuswechsel');
        """);

    [Fact]
    public void Schließen_zeigt_sofort_wieder_alles() => Check("""
        tiles.update(snap([a('r', 'running'), a('w', 'waiting', { attention: { kind: 'permission', tool: 'Bash', summary: 's', since: T(10, 1, 0) } })]));
        const box = one(panel, 'agent-window-box');
        tiles.setAgentWindowOpen(true);
        // Bei offenem Fenster kommt ein Agent dazu; die übrige Liste zeichnet erst das Schließen.
        tiles.update(snap([a('r', 'running'), a('w', 'waiting', { attention: { kind: 'permission', tool: 'Bash', summary: 's', since: T(10, 1, 0) } }),
          a('n', 'running', { started: T(10, 0, 5) })]));
        tiles.setAgentWindowOpen(false);
        eq([box.hidden, panel.dataset.agentWindow ?? null], [true, null], 'Kasten weg');
        eq(keysOf('running'), ['a:r', 'a:n'], 'alle Gruppen wieder da, auch der neue Agent');
        eq(keysOf('waiting'), ['a:w'], 'Wartende in ihrer Gruppe');
        tiles.setAgentWindowOpen(false);
        eq(panel.dataset.agentWindow ?? null, null, 'doppeltes Schließen schadet nicht');
        """);

    [Fact]
    public void Nur_Knöpfe_zur_Detailansicht_nehmen_mit_der_Maus_den_Fokus() => Check("""
        // Befund des Owners 2026-10-24 (2a-F11, pointer-focus.js): Anheften, „⧉“, Aufklappen eines Laufs, die Zeile „n fertig“ und
        // „Frühere Sitzung“ lassen den Fokus beim Mausklick, wo er ist; Kachel und Agenten-Zeile öffnen die
        // Detailansicht und behalten ihr Verhalten (Fokus auf der Kachel, Esc schließt von dort).
        const run = { key: 'run-1', name: 'review-branch', state: 'running', agentCount: 1, doneCount: 0, started: T(10, 0, 0),
          finished: null, gates: [{ index: 0, title: 'Prüfen', state: 'running', total: 1, done: 0, agentIds: ['p1'] }],
          totalTokens: null, totalToolCalls: null, currentSession: true, version: 1 };
        tiles.update(snap([a('x', 'running'), a('p1', 'running', { workflowKey: 'run-1', started: T(10, 0, 1) }),
          a('e', 'running', { currentSession: false }),
          a('d1', 'done', { finished: T(10, 0, 0) }), a('d2', 'done', { finished: T(10, 0, 0) })], [run]));
        advance(31000);
        const take = node => node.dataset.pointerFocus ?? null;
        eq(take(one(tileOf('a:x'), 'tile__main')), 'take', 'Agenten-Kachel öffnet die Detailansicht');
        eq(take(one(tileOf('a:x'), 'tile__pin')), null, 'Anheften');
        eq(take(one(tileOf('w:run-1'), 'tile__main')), null, 'Workflow-Kachel klappt nur auf');
        eq(take(one(tileOf('w:run-1'), 'tile__window')), null, 'Fenster-Knopf');
        one(tileOf('w:run-1'), 'tile__main').fire('click');
        eq(byClass(tileOf('w:run-1'), 'tile-child').map(take), ['take'], 'Agenten-Zeile des Laufs öffnet die Detailansicht');
        eq(take(one(group('done'), 'tile-more')), null, 'Zeile n fertig');
        eq(take(one(group('earlier'), 'tile-group__toggle')), null, 'Frühere Sitzung');
        """);

    [Fact]
    public void Worktree_Branch_und_Dateizähler_auf_der_Kachel() => Check("""
        // Plan Stufe 2b, Task 10: Marke für Dateien am Ende der Kennzahlen (seit UX Teil 2, Task 5 mit Symbol und Wort), darunter span.tile__branch; die Zeile zählt bei der
        // Höhenverteilung wie Wartezeile und Teammate-Hinweis (extraLines). Messen hier: fixed 12 (Innenabstand 16 − 4
        // Abstand), Bedarf je Kachel 16 + (2 + r) · 18, dazu 18 je Zusatzzeile → bei 150 px ohne Branch r = 4 (136),
        // mit Branch r = 3 (136 statt 154).
        panel.clientHeight = 150;
        const recent = ['1', '2', '3', '4'];
        tiles.update(snap([a('w', 'running', { worktreeBranch: 'worktree-agent-a1', changedFiles: 2, recent })]));
        flushFrames();
        const t = tileOf('a:w');
        const meta = one(t, 'tile__meta');
        eq(plainWords(meta.textContent), 'Subagent · Opus 5.5 · 1k Kontext · ↓ 100 · 1 Tool · 2 Dateien', 'Kennzahlen mit Marke für Dateien');
        const branch = one(t, 'tile__branch');
        eq([branch.tagName, branch.textContent, meta.nextSibling === branch], ['SPAN', 'Worktree-Branch worktree-agent-a1', true], 'Zeile unter den Kennzahlen');
        // Stufen-Review C: Symbol als SVG (⎇ fehlte den Schriften), „Worktree-Branch“ für Screenreader und im Tooltip.
        const icon = branch.childNodes[0];
        eq([icon.attrs.class, icon.attrs['aria-hidden'], branch.childNodes[1].className, branch.attrs.title],
           ['branch-icon', 'true', 'visually-hidden', 'Worktree-Branch worktree-agent-a1'], 'Branch-Symbol vor dem Namen');
        eq(byClass(t, 'tile__line').length, 3, 'mit Branch-Zeile: eine Arbeitszeile weniger');
        tiles.update(snap([a('w', 'running', { version: 2, changedFiles: 2, recent })]));
        flushFrames();
        eq([one(tileOf('a:w'), 'tile__branch'), byClass(tileOf('a:w'), 'tile__line').length], [undefined, 4],
          'neue Version ohne Branch: Zeile weg, wieder vier Arbeitszeilen');
        """);

    [Fact]
    public void Höhe_verteilt_sich_nach_dem_Messen() => Check("""
        panel.clientHeight = 300;
        tiles.update(snap(Array.from({ length: 10 }, (_, i) => a('r' + i, 'running', { started: T(10, 0, i), recent: ['1', '2', '3', '4'] }))));
        eq(byClass(panel, 'tile__line').length, 40, 'vor dem Messen vier Zeilen je Kachel');
        flushFrames();
        eq(byClass(panel, 'tile__line').length, 10, 'zu eng: eine Zeile je Kachel, die Liste blättert');
        flushFrames();
        eq(frames.length, 0, 'kein Messen ohne Änderung');
        panel.clientHeight = 2000;
        resized();
        flushFrames();
        eq(byClass(panel, 'tile__line').length, 40, 'nach der Größenänderung wieder vier');
        """);

    [Fact]
    public void Aufgeklappter_Lauf_gleicht_Zeilen_ab_und_behält_den_Fokus() => Check("""
        const mk = (version, extra = {}) => ({ key: 'run-1', name: 'review-branch', state: 'running', agentCount: 2, doneCount: 0,
          started: T(10, 0, 0), finished: null, gates: [{ index: 0, title: 'Prüfen', state: 'running', total: 2, done: 0, agentIds: ['p1', 'p2'] }],
          totalTokens: null, totalToolCalls: null, currentSession: true, version, ...extra });
        const agents = (v1, s1 = 'running') => [
          a('p1', s1, { name: '<b>Prüfer</b>', workflowKey: 'run-1', started: T(10, 0, 1), version: v1 }),
          a('p2', 'running', { workflowKey: 'run-1', started: T(10, 0, 2) })];
        tiles.update(snap(agents(1), [mk(1)]));
        const wf = () => tileOf('w:run-1');
        one(wf(), 'tile__main').fire('click');
        const rows = () => byClass(wf(), 'tile-child');
        const [r1, r2] = rows();
        eq(byClass(r1, 'tile-child__name')[0].textContent, '<b>Prüfer</b>', 'Fremdtext erscheint als Text');
        eq(walk(r1, n => n.tagName === 'B').length, 0, 'kein Element aus dem Namen');
        r1.focus();
        const t2 = byClass(r2, 'tile-child__status')[0].childNodes[0];
        tiles.update(snap(agents(2, 'done'), [mk(2)]));
        eq([rows()[0] === r1, rows()[1] === r2], [true, true], 'Zeilen wiederverwendet');
        eq(document.activeElement === r1, true, 'Fokus blieb auf der Zeile');
        eq([r1.dataset.state, one(r1, 'tile__state').textContent], ['done', 'fertig'], 'geänderte Zeile aktualisiert');
        eq(byClass(r2, 'tile-child__status')[0].childNodes[0] === t2, true, 'unveränderte Zeile nicht angefasst');
        tiles.update(snap(agents(3, 'done').slice(0, 1), [mk(3, { agentCount: 1, gates: [] })]));
        eq(rows().map(r => r.dataset.id), ['p1'], 'verschwundene Zeile entfernt');
        eq(document.activeElement === r1, true, 'Fokus weiter auf p1');
        """);

    [Fact]
    public void Workflow_Kachel_behält_Symbol_und_Kopf_beim_Neubau_und_Kinderzeilen_folgen_der_Kachel() => Check("""
        // K1 (Symbol bleibt Knoten und eingehängt) und K3 (Kinderzeile: Zustandswort mit Runde, dann Zeit, wie die Kachel).
        const mk = (version, extra = {}) => ({ key: 'run-1', name: 'review-branch', state: 'running', agentCount: 2, doneCount: 0,
          started: T(10, 0, 0), finished: null, gates: [{ index: 0, title: 'Prüfen', state: 'running', total: 2, done: 0, agentIds: ['p1', 'p2'] }],
          totalTokens: null, totalToolCalls: null, currentSession: true, version, ...extra });
        const agents = v => [a('p1', 'running', { workflowKey: 'run-1', started: T(10, 0, 1), version: v }),
          a('p2', 'running', { workflowKey: 'run-1', started: T(10, 0, 2), round: 2, version: v })];
        tiles.update(snap(agents(1), [mk(1)]));
        const wf = () => tileOf('w:run-1');
        one(wf(), 'tile__main').fire('click');
        const head = one(wf(), 'tile__head');
        const symbol = one(head, 'state-symbol');
        const glyph = one(symbol, 'wb-icon');
        const counter = one(head, 'tile__counter')?.textContent;
        tiles.update(snap(agents(2), [mk(2, { doneCount: 1 })]));
        eq([one(wf(), 'tile__head') === head, one(head, 'state-symbol') === symbol, one(symbol, 'wb-icon') === glyph, symbol.parentNode === head],
          [true, true, true, true], 'Kopf und Symbol derselbe Knoten');
        eq([head.detaches, symbol.detaches, glyph.detaches], [0, 0, 0], 'nie gelöst und neu eingehängt');
        eq(one(head, 'tile__counter')?.textContent !== counter, true, 'der Zähler wurde neu geschrieben (der Kopf wurde befüllt)');
        const [r1, r2] = byClass(wf(), 'tile-child');
        const status = row => one(row, 'tile-child__status');
        eq([status(r1).childNodes.map(c => c.className), status(r1).childNodes.map(c => c.textContent)],
          [['tile__state', 'tile__time'], ['läuft', '4:59']], 'Kinderzeile: Wort, dann Zeit, ohne Text dazwischen');
        eq([one(r2, 'tile__state').textContent, one(r2, 'tile__time').textContent, status(r2).className], ['läuft · Runde 2', '4:58', 'tile-child__status state-running'],
          'Kinderzeile mit Runde');
        advance(1000);
        eq([one(r2, 'tile__time').textContent, one(r2, 'tile__state').textContent], ['4:59', 'läuft · Runde 2'], 'der Takt schreibt nur die Zeit');
        """);

    // Schließen der Detailansicht setzt den Fokus auf die Kachel dieses Agenten; focusTile meldet, ob es sie gab.
    [Fact]
    public void focusTile_fokussiert_den_Knopf_der_Kachel() => Check("""
        tiles.update(snap([a('x', 'running'), a('y', 'waiting')]));
        eq(tiles.focusTile('x'), true, 'vorhandene Kachel: true');
        eq(document.activeElement === one(tileOf('a:x'), 'tile__main'), true, 'Fokus auf .tile__main');
        eq(tiles.focusTile('y'), true, 'auch eine andere Kachel');
        eq(document.activeElement === one(tileOf('a:y'), 'tile__main'), true, 'Fokus auf der Kachel y');
        const before = document.activeElement;
        eq([tiles.focusTile('nix'), tiles.focusTile(''), tiles.focusTile(null)], [false, false, false], 'unbekannt: false');
        eq(document.activeElement === before, true, 'unbekannt: der Fokus bleibt');
        """);

    [Fact]
    public void Verschobene_Kachel_bekommt_den_Fokus_zurück() => Check("""
        tiles.update(snap([a('x', 'running', { started: T(10, 0, 5) })]));
        const main = one(tileOf('a:x'), 'tile__main');
        main.focus();
        tiles.update(snap([a('x', 'running', { started: T(10, 0, 5) }), a('y', 'running', { started: T(10, 0, 1) })]));
        eq(keysOf('running'), ['a:y', 'a:x'], 'x wurde verschoben');
        eq(document.activeElement === main, true, 'Fokus zurück auf x');
        """);

    [Fact]
    public void Zeile_im_Hintergrund_und_Klick() => Check("""
        // Teil 3c-2, Task 4 (Entwurf 3c, H4): Zeile „‹n› im Hintergrund“ als erstes Kind des Reiters, bei offenem
        // Agentenfenster im Kasten über „⧉ Alle im Agentenfenster“; Klick holt das Agentenfenster mit dem Rahmen.
        const bg = (...states) => states.map((state, i) => ({ key: `k${i}`, jobId: `k${i}`, state, agents: 0, since: T(10, 0, i),
          lastActivity: T(10, 1, i), attention: null }));
        const withBg = (agents, sessions) => ({ ...snap(agents), background: { sessions, movedTo: null } });
        const line = panel.childNodes[0];
        eq([line.tagName, line.attrs.id, line.attrs.type, line.className, line.hidden], ['BUTTON', 'sidebar-background', 'button', 'sidebar-background', true],
          'Knopf als erstes Kind, ohne Sitzungen verborgen');
        eq(line.dataset.pointerFocus ?? null, null, 'Mausklick nimmt dem Terminal den Fokus nicht (kein take, pointer-focus.js)');
        tiles.update(withBg([a('r', 'running')], bg('running', 'waiting')));
        eq([line.hidden, plainWords(line.textContent)], [false, '2 im Hintergrund · 1 wartet'], 'Text mit Wartenden');
        const mark = one(line, 'aw-count');
        eq([mark.className, mark.childNodes[0].attrs['aria-hidden'], mark.childNodes[0].className.split(' ').includes('wb-icon'), mark.childNodes[0].textContent],
          ['aw-count state-waiting', 'true', true, ICONS.waiting],
          'Wartende mit Symbol (aria-hidden), Text und Farbe');
        line.fire('click');
        eq(sent, [['agent-window-open', { frame: 'background' }]], 'Klick: genau ein agent-window-open mit dem Rahmen');
        line.fire('keydown', { key: 'Enter', repeat: false });
        line.fire('keydown', { key: 'Enter', repeat: true });
        eq(sent.length, 2, 'gehaltene Eingabetaste schickt genau einmal (onPress)');
        tiles.update(withBg([a('r', 'running')], bg('ready')));
        eq([plainWords(line.textContent), byClass(line, 'aw-count').length], ['1 im Hintergrund', 0], 'Einzahl, ohne Wartende kein Zusatz');
        tiles.update(snap([a('r', 'running')]));
        eq(line.hidden, true, 'ohne Sitzungen verborgen');
        eq(document.activeElement === terminal, true, 'kein Fokuswechsel durch Daten');

        tiles.update(withBg([a('r', 'running')], bg('waiting', 'waiting', 'running')));
        tiles.setAgentWindowOpen(true);
        const box = one(panel, 'agent-window-box');
        const button = one(box, 'sidebar__agent-window');
        eq([line.parentNode === box, line.nextSibling === button, line.hidden, plainWords(line.textContent)], [true, true, false, '3 im Hintergrund · 2 warten'],
          'offenes Agentenfenster: im Kasten über dem Knopf');
        tiles.update(withBg([a('r', 'running')], bg('running')));
        eq(line.textContent, '1 im Hintergrund', 'folgt den Daten bei offenem Fenster');
        tiles.setAgentWindowOpen(false);
        eq([panel.childNodes[0] === line, line.hidden], [true, false], 'zu: wieder erstes Kind des Reiters');

        line.focus();
        tiles.setAgentWindowOpen(true);
        eq([line.parentNode === box, document.activeElement === line], [true, true], 'Fokus bleibt beim Umzug in den Kasten');
        tiles.setAgentWindowOpen(false);
        eq([panel.childNodes[0] === line, document.activeElement === line], [true, true], 'und zurück');
        const tab = new FakeElement('button');
        panel.setAttribute('aria-labelledby', 'sidebar-tab-agents');
        document.getElementById = id => (id === 'sidebar-tab-agents' ? tab : null);
        tiles.update(snap([a('r', 'running')]));
        eq([line.hidden, document.activeElement === tab], [true, true], 'verschwindet die Zeile mit dem Fokus: Reiter „Agenten“, nie body');
        """);

    [Fact]
    public void Liste_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-tiles.js", "agent-states.js", "icons.js").Check(FakeDom + """
        const empty = one(panel, 'sidebar__empty');
        eq([one(empty, 'sidebar__empty-title').textContent, one(empty, 'sidebar__empty-text').textContent],
          ['No agents', 'No agents in this session yet.'], 'leere Liste');
        tiles.update(snap([a('r', 'running', { recent: ['Grep TODO'] }), a('w', 'waiting', { attention: { kind: 'question', summary: 'Go on?' } }),
          a('d', 'done', { finished: T(10, 4, 50), lastText: 'Result' })]));
        const labels = byClass(panel, 'tile-group__label').map(l => l.textContent);
        eq(labels, ['Waiting', 'Running', 'Done'], 'Gruppenüberschriften');
        const pins = byClass(panel, 'tile__pin').map(p => p.attrs['aria-label']);
        eq(pins.every(p => p === 'Pin tile'), true, 'Anheften');
        eq(one(panel, 'sidebar__agent-window').textContent.includes('All in the Agents window'), true, 'Knopf zum Fenster');
        eq([...labels, ...pins].every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
