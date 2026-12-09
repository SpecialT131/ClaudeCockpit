// MessagesTabTests.cs – Tests für messages-tab.js und message-list.js mit Schein-DOM und Schein-Uhr
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class MessagesTabTests
{
    private const string FakeDom = """
        let clock = new Date(2026, 9, 27, 12, 0).getTime();
        Date.now = () => clock;
        const timers = new Map();
        let nextTimer = 1;
        globalThis.setTimeout = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + ms }); return id; };
        globalThis.clearTimeout = id => { timers.delete(id); };
        const advance = ms => {
          const end = clock + ms;
          for (;;) {
            let next = null;
            for (const entry of timers) if (entry[1].at <= end && (!next || entry[1].at < next[1].at)) next = entry;
            if (!next) break;
            const [id, timer] = next;
            clock = timer.at;
            timers.delete(id);
            timer.fn();
          }
          clock = end;
        };
        let created = 0;
        const scrolled = [];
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
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = '';
            this.scrollTop = 0; this.scrollHeight = 0; this.clientHeight = 0; this.clientWidth = 0; this.value = '';
            this.style = { props: {}, setProperty(k, v) { this.props[k] = String(v); }, removeProperty(k) { delete this.props[k]; } };
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          get isConnected() { for (let n = this; n; n = n.parentNode) if (n === document.body) return true; return false; }
          getClientRects() {
            if (!this.isConnected) return [];
            for (let n = this; n; n = n.parentNode) if (n.hidden) return [];
            return [{}];
          }
          insertBefore(node, ref) {
            if (node.parentNode) {
              if (node.contains(document.activeElement)) document.activeElement = document.body; // wie im Browser
              node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1);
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
            if (parent) { parent.childNodes.splice(parent.childNodes.indexOf(this), 1); this.parentNode = null; }
          }
          replaceChildren(...nodes) {
            for (const c of this.childNodes) {
              if (c.contains(document.activeElement)) document.activeElement = document.body;
              c.parentNode = null;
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
            const e = Object.assign({ type, target: this, prevented: false, stopped: false, preventDefault() { this.prevented = true; },
              stopPropagation() { this.stopped = true; } }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() {
            document.activeElement = this;
            if (this.listeners.focusin) this.fire('focusin');
          }
          scrollIntoView(opts) { scrolled.push([this.dataset.id ?? '', opts]); }
        }
        globalThis.document = {
          body: new FakeElement('body'),
          documentElement: { clientWidth: 1000, clientHeight: 800 },
          activeElement: null,
          createElement: tag => { created++; return new FakeElement(tag); },
          createTextNode: text => new FakeText(text),
          addEventListener: () => {},
        };
        // Ereignis wie im Browser (vereinfacht): vom Ziel über die Vorfahren, bis ein Empfänger stopPropagation ruft.
        const eventOf = (type, target, fields) => Object.assign({ type, target, prevented: false, stopped: false, ctrlKey: false,
          altKey: false, shiftKey: false, metaKey: false, isComposing: false, repeat: false, button: 0, detail: 1, code: '',
          key: '', preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, fields);
        const bubble = (node, type, fields = {}) => {
          const e = eventOf(type, node, fields);
          for (let n = node; n; n = n.parentNode) for (const fn of n.listeners[type] ?? []) { if (e.stopped) return e; fn(e); }
          return e;
        };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];
        const visible = node => { for (let n = node; n; n = n.parentNode) if (n.hidden) return false; return true; };

        // Daten wie in MessageFormatTests (Ortszeit, damit „10:15“ in jeder Zeitzone gilt).
        const L = (h, m, d = 27) => new Date(2026, 9, d, h, m).toISOString();
        const p = (key, name, color = null) => ({ key, name, color });
        const HAUPT = p('main', 'Haupt'), UI = p('a-ui', 'forscher-ui', 'blue'), WID = p('a-wid', 'widerleger', 'green');
        const SUB = p('a-sub', 'Explore');
        const m = (id, kind, x = {}) => ({ id, kind, at: L(10, 15), from: HAUPT, to: UI, summary: 'Bitte auch hell prüfen',
          text: 'Bitte auch hell prüfen.', truncated: false, control: null, delivery: null, deliveredAt: null, round: 1,
          roundState: null, runKey: null, sessionId: 's1', currentSession: true, ...x });
        const RUN = { key: 'r1', name: 'review-branch', state: 'running', agentCount: 5, doneCount: 3,
          gates: [{ index: 0 }, { index: 1 }, { index: -1 }] };
        const wf = (x = {}) => m('w1', 'workflow', { to: p('wf:r1', 'review-branch'), summary: 'review-branch', text: '',
          round: null, runKey: 'r1', ...x });
        const msgs = (items, version = 1, dropped = 0) => ({ type: 'messages', items, dropped, version });
        const agent = (id, kind) => ({ id, kind, name: id, state: 'running', round: 1, teamKey: null });
        const SNAP = { agents: [agent('a-ui', 'teammate'), agent('a-wid', 'teammate'), agent('a-sub', 'subagent')], workflows: [RUN] };

        const terminal = document.createElement('div');
        const reiter = document.createElement('button'); // Reiter „Nachrichten“ (onFocusLost in main.js)
        const panel = document.createElement('div');
        document.body.append(terminal, reiter, panel);
        const sent = [];
        const opened = [];
        const escapes = [];
        const lost = [];
        const reached = []; // Tasten, die bis zur Seitenleiste aufsteigen (dort wartet detail.escape, main.js)
        panel.addEventListener('keydown', ev => reached.push(ev.key));
        const tab = createMessagesTab(panel, {
          send: (type, fields) => sent.push([type, fields]),
          onOpenAgent: (id, entry) => opened.push([id, entry]),
          onEscape: ev => escapes.push(ev.key),
          onFocusLost: () => { lost.push('reiter'); reiter.focus(); },
        });
        const start = (snap = SNAP) => { tab.shown(); tab.agents(snap); };
        const input = one(panel, 'messages-filter');
        const body = one(panel, 'messages-body');
        const rows = () => byClass(body, 'msg-row');
        const rowOf = id => rows().find(r => r.dataset.id === id);
        const mainOf = id => one(rowOf(id), 'msg-row__main');
        const ids = () => rows().map(r => r.dataset.id);
        const key = (node, k, x = {}) => bubble(node, 'keydown', { key: k, ...x });
        const typeIn = text => { input.value = text; input.fire('input'); };
        const textOf = (node, cls) => one(node, cls).textContent;
        const clips = () => sent.filter(s => s[0] === 'clipboard-write').map(s => s[1].text);
        const rowHeight = () => Object.defineProperty(body, 'scrollHeight', { get: () => byClass(body, 'msg-row').length * 20, configurable: true });

        """;

    private static void Check(string body) =>
        JsModule.Load("messages-tab.js", "message-list.js", "message-format.js", "icons.js").Check(FakeDom + body);

    [Fact]
    public void Aufklappzustand_und_Fokus_bleiben_bei_neuen_Daten() => Check("""
        // Review Focus 5: neue Daten, während eine Zeile aufgeklappt und ein Knopf darin fokussiert ist.
        start();
        tab.update(msgs([m('m1', 'briefing'), m('m2', 'team', { from: WID, text: 'Ganzer Text <b>fett</b>' })]));
        eq(byClass(rowOf('m2'), 'msg-row__body').length, 0, 'Körper erst beim Aufklappen');
        const arrowName = id => { const a = one(rowOf(id), 'msg-row__arrow'); return [a.childNodes.map(n => n.className), a.textContent, a.attrs['aria-hidden']]; };
        eq([arrowName('m2'), ICONS.chevronRight !== ICONS.chevronDown], [[['wb-icon wb-icon--small'], ICONS.chevronRight, 'true'], true], 'zu: Pfeil chevronRight als Symbol, anders als offen');
        const enter = key(mainOf('m2'), 'Enter');
        eq([enter.prevented, mainOf('m2').attrs['aria-expanded'], one(rowOf('m2'), 'msg-row__text').textContent,
          textOf(rowOf('m2'), 'msg-row__arrow')], [true, 'true', 'Ganzer Text <b>fett</b>', ICONS.chevronDown], 'Enter klappt auf, Text bleibt Text');
        const copy = one(rowOf('m2'), 'msg-copy');
        copy.focus();
        const node = rowOf('m2');
        tab.update(msgs([m('m1', 'briefing'), m('m2', 'team', { from: WID, text: 'Ganzer Text <b>fett</b>', summary: 'neu' }),
          m('m3', 'result', { from: UI, to: HAUPT })], 2));
        eq([rowOf('m2') === node, mainOf('m2').attrs['aria-expanded'], document.activeElement === copy, ids(),
          textOf(rowOf('m2'), 'msg-row__summary')], [true, 'true', true, ['m1', 'm2', 'm3'], 'neu'],
          'gleicher Knoten, aufgeklappt, Fokus bleibt, neue Zeile unten');
        tab.update(msgs([m('m1', 'briefing')], 2));
        eq(ids(), ['m1', 'm2', 'm3'], 'Version ≤ der gezeichneten verworfen');
        tab.update({ type: 'messages', items: [], dropped: 0 });
        eq(ids(), ['m1', 'm2', 'm3'], 'ohne Version verworfen');
        const held = key(mainOf('m1'), 'Enter', { repeat: true });
        eq([mainOf('m1').attrs['aria-expanded'], held.prevented], ['false', true], 'gehaltene Eingabetaste klappt nichts');
        mainOf('m2').fire('click', { detail: 0 });
        const bodyNode = one(rowOf('m2'), 'msg-row__body');
        eq([mainOf('m2').attrs['aria-expanded'], bodyNode.hidden, document.activeElement === mainOf('m2'),
          document.activeElement === terminal], ['false', true, true, false],
          'Leertaste (Klick) klappt zu; Körper bleibt verborgen im DOM; Fokus aus dem Körper auf die Zeile, nie ins Terminal');
        mainOf('m2').fire('click', { detail: 1 });
        eq([one(rowOf('m2'), 'msg-row__body') === bodyNode, bodyNode.hidden], [true, false], 'wieder auf: derselbe Körper');
        """);

    [Fact]
    public void Leertext_und_erste_Anfrage() => Check("""
        // P6, L-C11 (H2): erst nach dem Zeigen und dem Handschlag (erstes agents) fragen, einmal je Laden.
        const empty = one(body, 'msg-empty');
        eq([visible(empty), empty.textContent, rows().length], [true, 'Noch keine Übergaben in dieser Sitzung.', 0], 'Leersatz');
        tab.shown();
        eq(sent, [], 'vor dem Handschlag keine Anfrage');
        tab.agents(SNAP);
        eq(sent, [['messages-request', {}]], 'nach dem ersten agents genau eine Anfrage');
        tab.hidden();
        tab.shown();
        tab.agents(SNAP);
        eq(sent.length, 1, 'zweites Zeigen und weitere agents: keine weitere Anfrage');

        // Andere Reihenfolge: erst der Handschlag, dann das Zeigen.
        const panel2 = document.createElement('div');
        document.body.append(panel2);
        const sent2 = [];
        const tab2 = createMessagesTab(panel2, { send: (type, fields) => sent2.push([type, fields]) });
        tab2.agents(SNAP);
        eq(sent2, [], 'Reiter nie gezeigt: keine Anfrage');
        tab2.shown();
        tab2.shown();
        eq(sent2, [['messages-request', {}]], 'beim ersten Zeigen nach dem Handschlag');
        tab.update(msgs([], 1));
        eq([visible(empty), empty.textContent], [true, 'Noch keine Übergaben in dieser Sitzung.'], 'leere Zeitleiste');
        """);

    [Fact]
    public void Verborgen_nur_merken_und_beim_Zeigen_zeichnen() => Check("""
        // P-C2: verborgen prüft update nur die Version und merkt den Stand; shown zeichnet und läuft unten mit.
        start();
        rowHeight();
        body.clientHeight = 30;
        tab.update(msgs([m('m1', 'team'), m('m2', 'team')]));
        eq([ids(), body.scrollTop], [['m1', 'm2'], 40], 'gezeigt: gezeichnet und unten');
        tab.hidden();
        body.clientHeight = 0;
        body.scrollTop = 0;
        body.fire('scroll'); // verborgen: zählt nicht als „nicht mehr unten“
        tab.update(msgs([m('m1', 'team'), m('m2', 'team'), m('m3', 'team')], 2));
        eq(ids(), ['m1', 'm2'], 'verborgen nicht gezeichnet');
        tab.update(msgs([m('m1', 'team')], 2));
        tab.agents(SNAP);
        eq(ids(), ['m1', 'm2'], 'verborgen auch bei agents nicht gezeichnet');
        body.clientHeight = 30;
        tab.shown();
        eq([ids(), body.scrollTop], [['m1', 'm2', 'm3'], 60], 'beim Zeigen der gemerkte Stand (Version 2 bleibt), unten');
        tab.update(msgs([m('m1', 'team')], 2));
        eq(ids(), ['m1', 'm2', 'm3'], 'Version ≤ der gemerkten bleibt verworfen');
        """);

    [Fact]
    public void Zeile_mit_Zeit_Zeichen_Parteien_und_Zustellstand() => Check("""
        // N5, N6; L-C9 (H7): ↪ an einen Teammate ohne Runde, an einen Subagenten mit Runde.
        start();
        tab.update(msgs([
          m('m1', 'follow-up', { to: SUB, delivery: 'delivered', round: 2, roundState: 'running' }),
          m('m2', 'follow-up', { to: UI, delivery: 'delivered', round: 2, roundState: 'running' }),
          m('m3', 'team', { from: WID, to: UI, summary: 'Kein recipient_kind' }),
          m('m4', 'control', { from: HAUPT, to: UI, control: 'shutdown-request', summary: '', text: '{"type":"shutdown_request"}' }),
          m('m5', 'follow-up', { to: SUB, delivery: 'pending' }),
          wf(),
        ]));
        const r1 = rowOf('m1');
        eq([textOf(r1, 'msg-row__time'), textOf(r1, 'msg-row__icon'), one(r1, 'msg-row__icon').attrs['aria-hidden'], r1.dataset.kind,
          r1.attrs.role, one(r1, 'msg-row__main').tagName, one(r1, 'msg-row__main').attrs.type, one(r1, 'msg-row__arrow').attrs['aria-hidden']],
          ['10:15', ICONS.forward, 'true', 'follow-up', 'listitem', 'BUTTON', 'button', 'true'], 'Zeit, Zeichen (aria-hidden), Art, Zeile als Knopf');
        eq([byClass(r1, 'msg-party').map(n => n.textContent), textOf(r1, 'msg-row__summary')],
          [['Haupt', 'Explore'], 'Nachgereicht: Bitte auch hell prüfen'], 'Absender → Empfänger, Inhalt einzeilig');
        const s1 = one(r1, 'msg-row__status');
        eq([plainWords(s1.textContent), s1.dataset.delivery, s1.hidden], ['angekommen · Runde 2 läuft', 'delivered', false], 'Zustellstand und Runde');
        eq([s1.childNodes[0].className, s1.childNodes[0].textContent, s1.childNodes[1].textContent], ['wb-icon wb-icon--small', ICONS.check, 'angekommen · Runde 2 läuft'],
          'Zustellung: Symbol im eigenen Element vor den Wörtern, Runde folgt in Wörtern');
        const r2 = rowOf('m2');
        const parties = byClass(r2, 'msg-party');
        eq([parties[0].style.props['--party-color'] ?? null, parties[1].style.props['--party-color']], [null, 'var(--teammate-blue)'],
          'Teammate in seiner Farbe, Haupt ohne');
        eq(plainWords(textOf(r2, 'msg-row__status')), 'angekommen', 'an einen Teammate keine Runde in der Seitenleiste (L-C9)');
        const r3 = rowOf('m3');
        eq([textOf(r3, 'msg-row__icon'), textOf(r3, 'msg-row__summary'), one(r3, 'msg-row__status').hidden,
          byClass(r3, 'msg-party').map(n => n.style.props['--party-color'])],
          [ICONS.mail, 'Kein recipient_kind', true, ['var(--teammate-green)', 'var(--teammate-blue)']], 'Teammate-Symbol ohne Präfix und ohne Zustellstand');
        eq([textOf(rowOf('m4'), 'msg-row__summary'), textOf(rowOf('m4'), 'msg-row__icon')], ['Herunterfahren angefragt', ICONS.forward],
          'Steuerzeile kurz, nie JSON');
        eq([plainWords(textOf(rowOf('m5'), 'msg-row__status')), one(rowOf('m5'), 'msg-row__status').dataset.delivery],
          ['noch nicht aufgenommen', 'pending'], 'noch nicht aufgenommen (N5)');
        const statusMark = id => one(one(rowOf(id), 'msg-row__status'), 'wb-icon').textContent;
        eq([statusMark('m1'), statusMark('m2'), statusMark('m5')], [ICONS.check, ICONS.check, ICONS.pending], 'angekommen trägt überall dasselbe Symbol, noch nicht aufgenommen ein anderes');
        const w = rowOf('w1');
        eq([byClass(w, 'msg-party').map(n => n.textContent), textOf(w, 'msg-row__summary'), textOf(w, 'msg-row__icon')],
          [['Haupt', 'Workflow review-branch'], '5 Agenten in 2 Gates · läuft 3/5', ICONS.workflow], 'Workflow-Zeile mit Zähler aus dem Lauf');
        // Review 7, 7B1-6: Das Zeichen ist aria-hidden; ✉ und Steuerzeilen nennen ihre Art für Screenreader direkt vor der
        // Zusammenfassung (▶/↪/◀ tragen sie schon im Präfix, die Workflow-Zeile im Empfänger).
        const kindOf = r => byClass(one(r, 'msg-row__main'), 'visually-hidden').filter(visible).map(n => n.textContent);
        eq([kindOf(r3), kindOf(rowOf('m4')), kindOf(r1), kindOf(r2), kindOf(w)], [['Nachricht: '], ['Steuerung: '], [], [], []],
          'Art als Text nur bei Teammate-Nachrichten und Steuerzeilen');
        const main3 = one(r3, 'msg-row__main');
        const label3 = byClass(main3, 'visually-hidden')[0];
        eq([main3.childNodes.indexOf(label3) + 1 === main3.childNodes.indexOf(one(r3, 'msg-row__summary')), main3.textContent],
          [true, '10:15' + ICONS.mail + 'widerleger → forscher-ui' + ICONS.chevronRight + 'Nachricht: Kein recipient_kind'], 'direkt vor der Zusammenfassung, im Namen der Zeile');
        tab.update(msgs([m('m3', 'team', { from: WID, to: UI, summary: '', text: '' })], 2));
        eq([kindOf(rowOf('m3')), one(rowOf('m3'), 'msg-row__summary').hidden], [[], true], 'ohne Zusammenfassung auch ohne Art');
        """);

    [Fact]
    public void Kopieren_Zum_Agenten_und_Im_Agentenfenster_zeigen() => Check("""
        // N6, P12, C8; L-C7 („Kopieren“ nur mit Text), L-C10 („Zum Agenten“ nur für Agenten aus dem Schnappschuss).
        start();
        tab.update(msgs([
          m('m1', 'briefing', { to: SUB }),
          m('m2', 'team', { from: WID, to: UI, text: 'Ganzer Text' }),
          m('m3', 'control', { from: HAUPT, to: UI, control: 'shutdown-request', text: '{"type":"shutdown_request"}' }),
          m('x', 'team', { from: HAUPT, to: p('user', 'Du') }),
          m('y', 'follow-up', { to: p('forscher-x', 'forscher-x') }),
          wf({ text: '3 Befunde' }),
          m('w2', 'workflow', { to: p('wf:r2', 'andere'), summary: 'andere', text: '', round: null, runKey: 'r2' }),
        ]));
        key(mainOf('m2'), 'Enter');
        const copy = one(rowOf('m2'), 'msg-copy');
        eq([copy.tagName, copy.attrs.type, copy.textContent, visible(copy)], ['BUTTON', 'button', 'Kopieren', true], 'Kopieren');
        copy.fire('click', { detail: 1 });
        eq([clips(), copy.textContent], [['Ganzer Text'], 'Kopiert'], 'Text in die Zwischenablage (über den Host)');
        advance(1499);
        eq(copy.textContent, 'Kopiert', 'noch 1 ms');
        advance(1);
        eq(copy.textContent, 'Kopieren', 'nach 1,5 s zurück');
        mainOf('m3').fire('click', { detail: 1 });
        one(rowOf('m3'), 'msg-copy').fire('click', { detail: 1 });
        eq([clips()[1], textOf(rowOf('m3'), 'msg-row__text')], ['Herunterfahren angefragt', 'Herunterfahren angefragt'], 'Steuerzeile kopiert ihren kurzen Text');

        const toAgent = one(rowOf('m2'), 'msg-agent');
        eq([toAgent.tagName, toAgent.textContent, toAgent.dataset.pointerFocus, visible(toAgent)], ['BUTTON', 'Zum Agenten', 'take', true],
          '„Zum Agenten“ nimmt mit der Maus den Fokus');
        const held = key(toAgent, 'Enter', { repeat: true });
        eq([opened, held.prevented], [[], true], 'gehaltene Eingabetaste: nichts');
        const press = key(toAgent, 'Enter');
        eq([opened, press.prevented], [[['a-wid', 'm2']], true], 'Absender bei Teammate-Nachricht');
        mainOf('m1').fire('click', { detail: 1 });
        one(rowOf('m1'), 'msg-agent').fire('click', { detail: 1 });
        eq(opened[1], ['a-sub', 'm1'], 'Empfänger bei Auftrag');
        mainOf('x').fire('click', { detail: 1 });
        eq(byClass(rowOf('x'), 'msg-agent').filter(visible).length, 0, 'ohne Agent kein „Zum Agenten“');
        mainOf('y').fire('click', { detail: 1 });
        eq(byClass(rowOf('y'), 'msg-agent').filter(visible).length, 0, 'Empfänger nicht im Schnappschuss (H8): kein „Zum Agenten“');
        tab.agents({ agents: SNAP.agents.concat([agent('forscher-x', 'subagent')]), workflows: [RUN] });
        eq(byClass(rowOf('y'), 'msg-agent').filter(visible).length, 1, 'erscheint mit dem Agenten im Schnappschuss');

        mainOf('w1').fire('click', { detail: 1 });
        const w = rowOf('w1');
        eq([byClass(w, 'msg-agent').filter(visible).length, plainWords(textOf(w, 'msg-workflow')), visible(one(w, 'msg-workflow')),
          one(w, 'msg-workflow').dataset.pointerFocus ?? null, textOf(w, 'msg-row__text'), one(one(w, 'msg-workflow'), 'wb-icon').textContent],
          [0, 'Im Agentenfenster zeigen', true, null, 'Ergebnis: 3 Befunde', ICONS.agentWindow], 'Workflow-Zeile: Lauf statt Agent (C8, Plan Stufe 3a, P14)');
        key(one(w, 'msg-workflow'), 'Enter');
        key(one(w, 'msg-workflow'), 'Enter', { repeat: true });
        eq(sent.filter(s => s[0] === 'agent-window-open'), [['agent-window-open', { runKey: 'r1' }]], 'zeigt den Lauf im Agentenfenster, einmal');
        eq(sent.filter(s => s[0] === 'workflow-window'), [], 'kein workflow-window mehr');
        mainOf('w2').fire('click', { detail: 1 });
        eq([visible(one(rowOf('w2'), 'msg-copy')), visible(one(rowOf('w2'), 'msg-row__text'))], [false, false],
          'Lauf ohne Ergebnis: nichts zu kopieren (L-C7)');
        """);

    [Fact]
    public void Ohne_onOpenRun_schickt_die_Liste_agent_window_open() => Check("""
        // Plan Stufe 3a, P14: „Im Agentenfenster zeigen“ schickt ohne onOpenRun agent-window-open { runKey } (Hauptfenster);
        // mit onOpenRun (Agentenfenster) ruft der Knopf onOpenRun(runKey, Ereignis) und schickt nichts.
        start();
        tab.update(msgs([wf()]));
        mainOf('w1').fire('click', { detail: 1 });
        one(rowOf('w1'), 'msg-workflow').fire('click', { detail: 1 });
        eq(sent.filter(s => s[0] === 'agent-window-open'), [['agent-window-open', { runKey: 'r1' }]], 'ohne onOpenRun: an den Host');

        const runs = [];
        const own = [];
        const panel2 = document.createElement('div');
        document.body.append(panel2);
        const tab2 = createMessagesTab(panel2, {
          send: (type, fields) => own.push([type, fields]),
          onOpenAgent: () => {},
          onOpenRun: (runKey, ev) => runs.push([runKey, ev.type, ev.key ?? null]),
        });
        tab2.shown();
        tab2.agents(SNAP);
        tab2.update(msgs([wf()]));
        const row2 = byClass(panel2, 'msg-row').find(r => r.dataset.id === 'w1');
        one(row2, 'msg-row__main').fire('click', { detail: 1 });
        const button = one(row2, 'msg-workflow');
        eq([plainWords(button.textContent), visible(button)], ['Im Agentenfenster zeigen', true], 'gleicher Knopf');
        key(button, 'Enter');
        key(button, 'Enter', { repeat: true });
        button.fire('click', { detail: 1 });
        eq(runs, [['r1', 'keydown', 'Enter'], ['r1', 'click', null]], 'mit onOpenRun: Lauf und auslösendes Ereignis, Wiederholung ohne Wirkung');
        eq(own.filter(s => s[0] === 'agent-window-open' || s[0] === 'workflow-window'), [], 'nichts an den Host');
        """);

    [Fact]
    public void Zum_Agenten_gibt_das_auslösende_Ereignis_mit() => Check("""
        // Plan Stufe 3a, Task 10: das Agentenfenster bewegt den Fokus erst nach dem Loslassen der Eingabetaste.
        const seen = [];
        const panel3 = document.createElement('div');
        document.body.append(panel3);
        const tab3 = createMessagesTab(panel3, { send: () => {}, onOpenAgent: (id, entry, ev) => seen.push([id, entry, ev.type]) });
        tab3.shown();
        tab3.agents(SNAP);
        tab3.update(msgs([m('m1', 'briefing', { to: SUB })]));
        const row = byClass(panel3, 'msg-row').find(r => r.dataset.id === 'm1');
        one(row, 'msg-row__main').fire('click', { detail: 1 });
        key(one(row, 'msg-agent'), 'Enter');
        eq(seen, [['a-sub', 'm1', 'keydown']], 'Kennung, Eintrag und keydown');
        """);

    [Fact]
    public void Filter_sofort_und_Esc_wie_im_Reiter_Dateien() => Check("""
        // N6, Review Focus 5, P-C5.
        start();
        eq([input.tagName, input.attrs.id, input.attrs.type, input.attrs.role, input.attrs.placeholder, input.attrs.spellcheck,
          input.attrs.autocomplete], ['INPUT', 'messages-filter-input', 'text', 'searchbox', 'Nachrichten filtern …', 'false', 'off'], 'Filterfeld');
        const label = walk(panel, n => n.tagName === 'LABEL')[0];
        eq([label.attrs.for, label.className, label.textContent], ['messages-filter-input', 'visually-hidden', 'Nachrichten filtern'], 'Beschriftung');
        tab.update(msgs([m('m1', 'briefing', { to: SUB, summary: 'Suche' }), m('m2', 'team', { from: WID, to: UI, summary: 'Feldliste' }),
          m('m3', 'result', { from: SUB, to: HAUPT, summary: 'Fertig', text: 'Alles fertig' })]));
        key(mainOf('m2'), 'Enter');
        typeIn('forscher');
        eq(ids(), ['m2'], 'nur passende Zeilen (Name des Empfängers)');
        typeIn('ALLES');
        eq(ids(), ['m3'], 'ohne Groß- und Kleinschreibung, auch im Text');
        typeIn('nichts davon');
        const empty = one(body, 'msg-empty');
        eq([ids(), visible(empty), empty.textContent], [[], true, 'Keine Übergabe passt zum Filter.'], 'ohne Treffer');
        reached.length = 0;
        const esc = key(input, 'Escape');
        eq([input.value, esc.prevented, esc.stopped, escapes, reached], ['', true, true, [], []], 'Esc mit Text leert, steigt nicht auf');
        eq([ids(), mainOf('m2').attrs['aria-expanded'], visible(empty)], [['m1', 'm2', 'm3'], 'true', false],
          'weggefilterte aufgeklappte Zeile ist wieder aufgeklappt');
        const esc2 = key(input, 'Escape');
        eq([escapes, esc2.prevented, esc2.stopped, reached], [['Escape'], true, true, []], 'Esc im leeren Feld → onEscape, steigt nicht auf');
        input.value = 'x';
        const shifted = key(input, 'Escape', { shiftKey: true });
        const ime = key(input, 'Escape', { isComposing: true });
        eq([input.value, shifted.prevented, ime.prevented, escapes.length], ['x', false, false, 1], 'mit Umschalt oder in der Komposition nichts');
        input.value = '';
        reached.length = 0;
        const atRow = key(mainOf('m1'), 'Escape');
        eq([atRow.prevented, atRow.stopped, reached, escapes.length], [false, false, ['Escape'], 1],
          'Esc an einer Zeile: kein eigener Empfänger, steigt zur Seitenleiste auf (P-C5)');
        """);

    [Fact]
    public void Tab_Reihenfolge() => Check("""
        // Review Focus 5: Aktionen direkt nach ihrer Zeile, „Ältere …“ vor den Zeilen, kein tabindex > 0.
        start();
        const filler = [];
        for (let i = 0; i < 199; i++) filler.push(m('a' + i, 'team', { from: WID, to: UI }));
        tab.update(msgs(filler.concat([m('m1', 'briefing', { to: SUB }), m('m2', 'team', { from: WID, to: UI }),
          m('m3', 'result', { from: SUB, to: HAUPT })])));
        key(mainOf('m2'), 'Enter');
        const rowId = n => { for (let x = n; x; x = x.parentNode) if (x.dataset && x.dataset.id) return x.dataset.id; return ''; };
        const name = n => n.tagName === 'INPUT' ? 'Filter'
          : n.className.includes('msg-older') ? 'Ältere'
          : n.className.includes('msg-row__main') ? 'Zeile ' + rowId(n)
          : n.className.includes('msg-copy') ? 'Kopieren ' + rowId(n)
          : n.className.includes('msg-agent') ? 'Zum Agenten ' + rowId(n) : n.className;
        const order = walk(panel, n => (n.tagName === 'INPUT' || n.tagName === 'BUTTON') && visible(n)).map(name);
        eq([order.slice(0, 3), order.length], [['Filter', 'Ältere', 'Zeile a2'], 1 + 1 + 200 + 2], 'Feld, „Ältere …“, dann die Zeilen');
        eq(order.slice(-5), ['Zeile m1', 'Zeile m2', 'Kopieren m2', 'Zum Agenten m2', 'Zeile m3'], 'Aktionen direkt nach ihrer Zeile');
        eq(walk(panel, n => Number(n.attrs.tabindex) > 0).length, 0, 'kein tabindex > 0');
        """);

    [Fact]
    public void Mitlaufen_nur_wenn_unten() => Check("""
        // N6: neueste unten, mitlaufen nur, wenn die Liste schon unten steht.
        start();
        rowHeight();
        body.clientHeight = 30;
        tab.update(msgs([m('m1', 'team'), m('m2', 'team')]));
        eq(body.scrollTop, 40, 'erstes Zeichnen unten');
        tab.update(msgs([m('m1', 'team'), m('m2', 'team'), m('m3', 'team')], 2));
        eq(body.scrollTop, 60, 'läuft mit');
        body.scrollTop = 0;
        body.fire('scroll');
        tab.update(msgs([m('m1', 'team'), m('m2', 'team'), m('m3', 'team'), m('m4', 'team')], 3));
        eq(body.scrollTop, 0, 'liest weiter oben: bleibt');
        body.scrollTop = 50;
        body.fire('scroll');
        tab.update(msgs([m('m1', 'team'), m('m2', 'team'), m('m3', 'team'), m('m4', 'team'), m('m5', 'team')], 4));
        eq(body.scrollTop, 100, 'zurück unten: läuft wieder mit');
        body.scrollTop = 0;
        body.fire('scroll');
        typeIn('bitte');
        eq(body.scrollTop, 100, 'neuer Filter: nach unten');
        """);

    [Fact]
    public void Frühere_Sitzung_als_Abschnitt() => Check("""
        // Review Focus 2, N6; L-C14 (data-section), L-C22 (Fokus nach dem Wandern einer Zeile).
        start();
        tab.update(msgs([m('m1', 'team', { currentSession: false }), m('m2', 'team'), m('m3', 'team')]));
        const groups = () => byClass(body, 'msg-group').map(g => [g.dataset.section, visible(one(g, 'msg-group__head')),
          one(g, 'msg-group__head').textContent, byClass(g, 'msg-row').map(r => r.dataset.id)]);
        eq(groups(), [['earlier', true, 'Frühere Sitzung', ['m1']], ['current', true, 'Diese Sitzung', ['m2', 'm3']]],
          '„Frühere Sitzung“ vor „Diese Sitzung“');
        eq(walk(body, n => n.tagName === 'H3').length, 2, 'Abschnittsköpfe als h3');
        tab.update(msgs([m('m2', 'team'), m('m3', 'team')], 2));
        eq(groups(), [['current', false, '', ['m2', 'm3']]], 'nur aktuelle: keine Überschrift');
        mainOf('m2').focus();
        tab.update(msgs([m('m2', 'team', { currentSession: false }), m('m3', 'team')], 3));
        eq([groups(), document.activeElement === mainOf('m2')], [[['earlier', true, 'Frühere Sitzung', ['m2']],
          ['current', true, 'Diese Sitzung', ['m3']]], true], 'nach /clear wandert die Zeile, der Fokus bleibt auf ihr');
        """);

    [Fact]
    public void Viele_und_lange_Einträge_bleiben_bedienbar() => Check("""
        // Review Focus 3, C11; L-C18 (vorher nach oben rollen).
        start();
        const many = [];
        for (let i = 0; i < 1999; i++) many.push(m('m' + i, 'team', { from: WID, to: UI, summary: 'Eintrag ' + i, text: 'Text ' + i }));
        many.push(m('m1999', 'team', { from: WID, to: UI, summary: 'y'.repeat(300000), text: 'x'.repeat(1000000) }));
        rowHeight();
        body.clientHeight = 30;
        tab.update(msgs(many, 1, 3));
        eq([rows().length, ids()[0], ids()[199], body.scrollTop], [200, 'm1800', 'm1999', 4000], 'genau 200 Zeilen, die neuesten, unten');
        eq(textOf(body, 'msg-dropped'), '3 ältere Übergaben werden nicht mehr gehalten.', 'weggefallene Einträge');
        const older = one(body, 'msg-older');
        eq([older.tagName, older.textContent, visible(older)], ['BUTTON', 'Ältere Einträge zeigen (1800)', true], '„Ältere Einträge zeigen“');
        const last = textOf(rowOf('m1999'), 'msg-row__summary');
        eq([last.length <= 200, last[0], last[last.length - 1]], [true, 'y', '…'], 'Zusammenfassung höchstens 200 Zeichen (Teammate-Nachricht ohne Präfix)');
        mainOf('m1999').fire('click', { detail: 1 });
        eq([textOf(rowOf('m1999'), 'msg-row__text').length, textOf(rowOf('m1999'), 'msg-row__note')], [16384, TRUNCATED_TEXT],
          'aufgeklappt höchstens 16 384 Zeichen mit Hinweis');
        body.scrollTop = 0;
        body.fire('scroll');
        older.fire('click', { detail: 1 });
        eq([rows().length, ids()[0], body.scrollTop, older.textContent], [400, 'm1600', 4000, 'Ältere Einträge zeigen (1600)'],
          'je 200 nachgeladen, Lesestelle bleibt');
        const changed = many.slice();
        changed[1700] = m('m1700', 'team', { from: WID, to: UI, summary: 'geändert', text: 'Text 1700' });
        created = 0;
        tab.update(msgs(changed, 2, 3));
        eq([created <= 12, textOf(rowOf('m1700'), 'msg-row__summary'), rows().length, body.scrollTop], [true, 'geändert', 400, 4000],
          'eine geänderte Zeile: kein Neubau, Fenster und Lesestelle bleiben');
        body.scrollTop = 8000 - 30;
        body.fire('scroll');
        const next = changed.slice(1);
        next.push(m('m2000', 'team', { from: WID, to: UI }));
        tab.update(msgs(next, 3, 4));
        eq([rows().length, ids()[0], ids()[199], older.textContent], [200, 'm1801', 'm2000', 'Ältere Einträge zeigen (1800)'],
          'unten mitlaufend wieder die neuesten 200');
        """);

    [Fact]
    public void Fenster_bleibt_stehen_wenn_nicht_unten() => Check("""
        // Ohne Mitlaufen rücken die gelesenen Zeilen nicht oben heraus; unten mitlaufend ab mehr als 400 wieder die letzten 200.
        start();
        rowHeight();
        body.clientHeight = 30;
        const many = n => { const out = []; for (let i = 0; i < n; i++) out.push(m('m' + i, 'team', { from: WID, to: UI })); return out; };
        tab.update(msgs(many(200)));
        eq([rows().length, ids()[0], visible(one(body, 'msg-older'))], [200, 'm0', false], 'alle 200');
        body.scrollTop = 0;
        body.fire('scroll');
        tab.update(msgs(many(201), 2));
        eq([rows().length, ids()[0], visible(one(body, 'msg-older')), body.scrollTop], [201, 'm0', false, 0],
          'oben lesend: Anfang bleibt, neue Zeile unten');
        body.scrollTop = 201 * 20 - 30;
        body.fire('scroll');
        tab.update(msgs(many(400), 3));
        eq([rows().length, ids()[0]], [400, 'm0'], 'unten: bis 400 bleibt der Anfang');
        tab.update(msgs(many(401), 4));
        eq([rows().length, ids()[0], textOf(body, 'msg-older')], [200, 'm201', 'Ältere Einträge zeigen (201)'], 'über 400: die letzten 200');
        tab.update(msgs(many(402), 5));
        eq([rows().length, ids()[0]], [200, 'm202'], 'unten mitlaufend rückt das Fenster nach');
        """);

    [Fact]
    public void Ältere_Einträge_mit_der_Tastatur() => Check("""
        // Verschwindet „Ältere …“ mit dem Fokus, bekommt ihn die oberste Zeile; die gehaltene Taste lädt nichts nach.
        start();
        const many = [];
        for (let i = 0; i < 250; i++) many.push(m('m' + i, 'team', { from: WID, to: UI }));
        tab.update(msgs(many));
        const older = one(body, 'msg-older');
        older.focus();
        key(older, 'Enter', { repeat: true });
        eq([rows().length, older.textContent], [200, 'Ältere Einträge zeigen (50)'], 'gehaltene Taste: nichts');
        const press = key(older, 'Enter');
        eq([press.prevented, rows().length, ids()[0], visible(older), document.activeElement === mainOf('m0')],
          [true, 250, 'm0', false, true], 'alle gezeigt, Knopf weg, Fokus auf der obersten Zeile');
        """);

    [Fact]
    public void Zeile_mit_Fokus_verschwindet() => Check("""
        // Review Focus 5: nächste, vorige Zeile, sonst onFocusLost – nie body oder Terminal.
        start();
        tab.update(msgs([m('m1', 'team'), m('m2', 'team'), m('m3', 'team')]));
        mainOf('m1').focus();
        tab.update(msgs([m('m2', 'team'), m('m3', 'team')], 2));
        eq(document.activeElement === mainOf('m2'), true, 'nächste Zeile');
        key(mainOf('m3'), 'Enter');
        one(rowOf('m3'), 'msg-copy').focus();
        tab.update(msgs([m('m2', 'team')], 3));
        eq(document.activeElement === mainOf('m2'), true, 'Knopf einer verschwundenen letzten Zeile → vorige Zeile');
        tab.update(msgs([], 4));
        eq([lost, document.activeElement === reiter], [['reiter'], true], 'alle weg → onFocusLost (Reiter)');
        """);

    [Fact]
    public void Knopf_Zum_Agenten_verschwindet_mit_dem_Fokus() => Check("""
        // Agent fällt aus dem Schnappschuss, während „Zum Agenten“ den Fokus hat: Fokus auf die Zeile.
        start();
        tab.update(msgs([m('m1', 'team', { from: WID, to: UI })]));
        key(mainOf('m1'), 'Enter');
        const toAgent = one(rowOf('m1'), 'msg-agent');
        toAgent.focus();
        tab.agents({ agents: [agent('a-ui', 'teammate')], workflows: [] });
        eq([visible(toAgent), document.activeElement === mainOf('m1')], [false, true], 'verborgen, Fokus auf der Zeile');
        """);

    [Fact]
    public void Agenten_Schnappschuss_für_Workflow_Zeilen() => Check("""
        // P14: Zähler und Zustand des Laufs aus dem Schnappschuss; der Filter sucht im Namen des Laufs.
        tab.shown();
        tab.agents({ agents: [], workflows: [RUN] });
        tab.update(msgs([wf(), m('m1', 'team', { from: WID, to: UI })]));
        eq(textOf(rowOf('w1'), 'msg-row__summary'), '5 Agenten in 2 Gates · läuft 3/5', 'läuft');
        tab.agents({ agents: [], workflows: [Object.assign({}, RUN, { state: 'done', doneCount: 5 })] });
        eq(textOf(rowOf('w1'), 'msg-row__summary'), '5 Agenten in 2 Gates · fertig 5/5', 'fertig');
        typeIn('umbenannt');
        eq(ids(), [], 'Name des Laufs noch alt');
        tab.agents({ agents: [], workflows: [Object.assign({}, RUN, { name: 'umbenannt' })] });
        eq(ids(), ['w1'], 'neuer Name des Laufs: Filter trifft (Suchtext neu)');
        // Review 7, K2: gleiche Kennung, neuer Inhalt (Ergebnis des Laufs am Ende, F-C5; vom Host nachgetragene Zusammenfassung).
        typeIn('befunde');
        eq(ids(), [], 'Lauf ohne Ergebnis: kein Treffer');
        tab.update(msgs([wf({ text: '3 Befunde' }), m('m1', 'team', { from: WID, to: UI })], 2));
        eq(ids(), ['w1'], 'Ergebnis „3 Befunde“ derselben Kennung: Filter trifft (Suchtext neu)');
        tab.update(msgs([wf({ text: '3 Befunde' }), m('m1', 'team', { from: WID, to: UI, summary: 'Befunde gesammelt' })], 3));
        eq(ids(), ['w1', 'm1'], 'nachgetragene Zusammenfassung derselben Kennung: Filter trifft');
        """);

    [Fact]
    public void Version_0_angenommen_und_nicht_zweimal() => Check("""
        // Review 7, K3; L-C13: Die erste Antwort auf messages-request kann Version 0 tragen (Anfangswert der Seite −1).
        start();
        tab.update(msgs([m('m1', 'team')], 0));
        eq(ids(), ['m1'], 'Version 0 angenommen');
        tab.update(msgs([m('m1', 'team'), m('m2', 'team')], 0));
        eq(ids(), ['m1'], 'nochmals Version 0 mit anderem Inhalt verworfen');
        tab.update(msgs([m('m1', 'team'), m('m2', 'team')], 1));
        eq(ids(), ['m1', 'm2'], 'Version 1 angenommen');
        """);

    [Fact]
    public void Druck_der_Maus_neben_Knöpfen_lässt_den_Fokus_im_Terminal() => Check("""
        // R3 (Task 7A): Kopf, Leersatz, Abschnitte, Körper – preventDefault; Knöpfe regelt pointer-focus.js; der aufgeklappte
        // Text bleibt markierbar; das Filterfeld nimmt den Fokus; die Bildlaufleiste der Liste bleibt bedienbar.
        start();
        tab.update(msgs([m('m1', 'team', { currentSession: false }), m('m2', 'team')], 1, 2));
        key(mainOf('m2'), 'Enter');
        body.clientWidth = 240;
        body.clientHeight = 300;
        const press = (node, x = {}) => bubble(node, 'mousedown', x).prevented;
        eq([press(one(panel, 'messages-head')), press(input), press(one(body, 'msg-group__head')), press(one(body, 'msg-dropped')),
          press(rowOf('m2')), press(one(rowOf('m2'), 'msg-row__body')), press(one(rowOf('m2'), 'msg-row__actions'))],
          [true, false, true, true, true, true, true], 'neben Knöpfen kein Fokuswechsel, das Feld nimmt ihn');
        eq([press(mainOf('m2')), press(one(rowOf('m2'), 'msg-row__summary')), press(one(rowOf('m2'), 'msg-copy'))], [false, false, false],
          'Knöpfe und ihr Inhalt: pointer-focus.js');
        eq(press(one(rowOf('m2'), 'msg-row__text')), false, 'aufgeklappter Text bleibt markierbar');
        eq([press(body, { offsetX: 245, offsetY: 10 }), press(body, { offsetX: 10, offsetY: 10 })], [false, true],
          'Bildlaufleiste der Liste ja, freie Fläche nein');
        """);

    [Fact]
    public void Liste_allein_mit_reveal_reset_und_open() => Check("""
        // Für Task 8 (Detailansicht): reveal mit data-target (L-C14), reset, open beim ersten Sehen, ohne Arten die Runde
        // (H7: in der Detailansicht ja), ohne onOpenAgent weder „Zum Agenten“ noch „Im Agentenfenster zeigen“, Fuß.
        const root = document.createElement('div');
        document.body.append(root);
        const sentL = [];
        const list = createMessageList(root, { send: (type, fields) => sentL.push([type, fields]), scroller: root });
        const items = [];
        for (let i = 0; i < 250; i++) items.push(m('m' + i, 'team', { from: WID, to: UI }));
        items.push(m('f', 'follow-up', { to: UI, delivery: 'delivered', round: 2, roundState: 'running' }));
        const group = { key: 'r2', heading: 'Runde 2 · seit 10:15', items, footer: 'Abschluss: läuft …' };
        list.update([group], { empty: 'Dieser Agent hat noch keine Nachrichten.', open: ['f'] });
        const lrows = () => byClass(root, 'msg-row');
        const lrow = id => lrows().find(r => r.dataset.id === id);
        const g = one(root, 'msg-group');
        eq([lrows().length, g.dataset.section, textOf(g, 'msg-group__head'), textOf(g, 'msg-group__footer'), visible(one(g, 'msg-group__footer'))],
          [200, 'r2', 'Runde 2 · seit 10:15', 'Abschluss: läuft …', true], 'Abschnitt mit Kopf und Fuß');
        eq([plainWords(textOf(lrow('f'), 'msg-row__status')), one(lrow('f'), 'msg-row__main').attrs['aria-expanded']],
          ['angekommen · Runde 2 läuft', 'true'], 'ohne Arten mit Runde; open: beim ersten Sehen aufgeklappt');
        eq([byClass(lrow('f'), 'msg-agent').length, byClass(lrow('f'), 'msg-workflow').length], [0, 0], 'ohne onOpenAgent keine Sprünge');
        one(lrow('f'), 'msg-row__main').fire('click', { detail: 1 });
        list.update([group], { empty: '', open: ['f'] });
        eq(one(lrow('f'), 'msg-row__main').attrs['aria-expanded'], 'false', 'open wirkt nur beim ersten Sehen');
        const before = document.activeElement;
        // Fix FB-4b: Schein-Maße – root rollt (ab y = 0, 100 px hoch, Inhalt 100 000 px), Zeile ‹id› 20 px hoch bei ROW_Y[id],
        // ihr Rechteck rückt mit dem Bildlauf; in die Mitte gerollt heißt root.scrollTop = y − 40.
        const ROW_Y = { m10: 1000, m200: 2000 };
        root.clientHeight = 100;
        root.scrollHeight = 100000;
        FakeElement.prototype.getBoundingClientRect = function () {
          if (this === root) return { left: 0, top: 0, right: 400, bottom: 100, width: 400, height: 100 };
          const y = root.contains(this) ? ROW_Y[this.dataset.id] : undefined;
          if (y === undefined) return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 };
          return { left: 0, top: y - root.scrollTop, right: 400, bottom: y + 20 - root.scrollTop, width: 400, height: 20 };
        };
        eq(list.reveal('m10'), true, 'reveal findet einen älteren Eintrag');
        eq([lrows().length, lrows()[0].dataset.id, lrow('m10').dataset.target, one(lrow('m10'), 'msg-row__main').attrs['aria-expanded'],
          root.scrollTop, scrolled, document.activeElement === before], [241, 'm10', 'true', 'true', 960, [], true],
          'Fenster zurück, aufgeklappt, markiert, in die Mitte gerollt (nur der scroller, kein scrollIntoView), kein Fokus');
        eq(list.reveal('m200'), true, 'zweites Ziel');
        eq([lrow('m10').dataset.target ?? null, lrow('m200').dataset.target, root.scrollTop], [null, 'true', 1960], 'Markierung wandert');
        eq(list.reveal('gibt-es-nicht'), false, 'unbekannt → false');
        list.reset();
        eq([lrows().length, byClass(root, 'msg-group').length], [0, 0], 'reset leert');
        list.update([group], { empty: '' });
        eq([lrows().length, lrows()[0].dataset.id, one(lrow('m210'), 'msg-row__main').attrs['aria-expanded'], lrow('m200').dataset.target ?? null],
          [200, 'm51', 'false', null], 'nach reset: letzte 200, nichts aufgeklappt, keine Markierung');
        list.update([], { empty: 'Dieser Agent hat noch keine Nachrichten.' });
        eq([lrows().length, textOf(root, 'msg-empty')], [0, 'Dieser Agent hat noch keine Nachrichten.'], 'Leersatz');
        """);

    [Fact]
    public void Liste_allein_leere_Abschnitte_nur_mit_Option() => Check("""
        // Stufen-Review C, 8-1 (N7 „je Runde ein Kopf“): Mit emptySections (nur die Detailansicht) erscheinen Abschnitte ohne
        // Einträge mit Kopf und Fuß, der Leersatz entfällt; ein leerer Abschnitt vor dem Anfang des Fensters erscheint nicht
        // (wie seine Nachbarn dort). Ohne die Option (Seitenleiste) bleibt alles wie bisher.
        const root = document.createElement('div');
        document.body.append(root);
        const list = createMessageList(root, { scroller: root });
        const none = (key, heading, footer = '') => ({ key, heading, items: [], footer });
        const full = (key, prefix, n) => ({ key, heading: 'Runde ' + key, items: Array.from({ length: n }, (_, i) => m(prefix + i, 'team')), footer: '' });
        const sections = () => byClass(root, 'msg-group').map(g => [g.dataset.section, textOf(g, 'msg-group__head'),
          visible(one(g, 'msg-group__footer')) ? textOf(g, 'msg-group__footer') : '', visible(one(g, 'msg-group__list')),
          byClass(g, 'msg-row').length]);
        const emptyLine = () => visible(one(root, 'msg-empty'));
        list.update([none('r1', 'Runde 1 · seit 10:00', 'Abschluss: läuft …')], { empty: 'Dieser Agent hat noch keine Nachrichten.' });
        eq([sections(), emptyLine()], [[], true], 'ohne Option: kein Abschnitt ohne Einträge, Leersatz (Seitenleiste)');
        list.update([none('r1', 'Runde 1 · 10:00–10:01'), none('r2', 'Runde 2 · seit 10:02', 'Abschluss: läuft …')],
          { empty: 'Dieser Agent hat noch keine Nachrichten.', emptySections: true });
        eq([sections(), emptyLine()], [[['r1', 'Runde 1 · 10:00–10:01', '', false, 0], ['r2', 'Runde 2 · seit 10:02', 'Abschluss: läuft …', false, 0]], false],
          'mit Option: Köpfe (und Fuß der laufenden) statt Leersatz; leere Liste verborgen');
        // Fenster: r0 leer, r1 50 Einträge, r2 leer, r3 200 Einträge, r4 leer (läuft) → die letzten 200 = r3.
        const groups = [none('r0', 'Runde 0'), full('r1', 'a', 50), none('r2', 'Runde 2'), full('r3', 'b', 200),
          none('r4', 'Runde 4 · seit 10:30', 'Abschluss: läuft …')];
        list.update(groups, { empty: 'Dieser Agent hat noch keine Nachrichten.', emptySections: true });
        eq(sections().map(s => [s[0], s[4]]), [['r3', 200], ['r4', 0]], 'leere Runden vor dem Anfang des Fensters fehlen, die laufende danach steht');
        one(root, 'msg-older').fire('click', { detail: 1 });
        eq(sections().map(s => [s[0], s[4]]), [['r0', 0], ['r1', 50], ['r2', 0], ['r3', 200], ['r4', 0]], 'nach „Ältere …“ alle Runden in Reihenfolge');
        """);

    [Fact]
    public void Gleicher_Schnappschuss_zeichnet_nicht_neu() => Check("""
        // Stufen-Review C, Hinweis für Task 9, Punkt 5 (R9): agents() zeichnet nur, wenn sich Arten, Kennungen oder das, was
        // die Liste von einem Lauf liest (Name, Zustand, Zähler), geändert haben; sonst nur merken. render liest die Uhr
        // genau einmal je Zeichnen – die gezählten Aufrufe von Date.now sind die Zahl der Zeichnungen.
        start();
        tab.update(msgs([wf(), m('f', 'follow-up', { to: UI, delivery: 'delivered', round: 2, roundState: 'running' })]));
        let draws = 0;
        Date.now = () => { draws++; return clock; };
        tab.agents(SNAP);
        tab.agents({ agents: SNAP.agents.map(a => ({ ...a, state: 'waiting', round: 2 })), workflows: [{ ...RUN, gates: RUN.gates.map(g => ({ ...g })) }] });
        eq(draws, 0, 'gleiche Arten, Kennungen und Läufe (andere Objekte, anderer Zustand der Agenten): kein Zeichnen');
        tab.agents({ agents: SNAP.agents, workflows: [{ ...RUN, name: 'umbenannt' }] });
        eq(draws, 1, 'neuer Name des Laufs: neu gezeichnet');
        tab.agents({ agents: SNAP.agents, workflows: [{ ...RUN, name: 'umbenannt', doneCount: 4 }] });
        eq([draws, textOf(rowOf('w1'), 'msg-row__summary')], [2, '5 Agenten in 2 Gates · läuft 4/5'], 'Zähler des Laufs: neu gezeichnet (P14)');
        const more = SNAP.agents.concat([agent('a-neu', 'subagent')]);
        const runs2 = [{ ...RUN, name: 'umbenannt', doneCount: 4 }];
        tab.agents({ agents: more, workflows: runs2 });
        eq(draws, 3, 'neuer Agent: neu gezeichnet');
        tab.agents({ agents: more.map(a => (a.id === 'a-ui' ? { ...a, kind: 'subagent' } : a)), workflows: runs2 });
        eq([draws, plainWords(textOf(rowOf('f'), 'msg-row__status'))], [4, 'angekommen · Runde 2 läuft'], 'andere Art (kein Teammate mehr): neu gezeichnet, mit Runde');
        tab.hidden();
        tab.agents({ agents: more.map(a => (a.id === 'a-ui' ? { ...a, kind: 'subagent' } : a)), workflows: runs2 });
        tab.shown();
        eq(draws, 4, 'verborgen gleicher Schnappschuss: beim Zeigen nichts nachzuzeichnen');
        tab.hidden();
        tab.agents({ agents: more, workflows: runs2 });
        eq(draws, 4, 'verborgen geändert: nur gemerkt');
        tab.shown();
        eq(draws, 5, 'beim Zeigen gezeichnet');
        eq(sent.filter(s => s[0] === 'messages-request').length, 1, 'Anfrage nach dem Handschlag unverändert einmal');
        """);

    // Reiter „Nachrichten“ mit ?lang=en – Filter, Leertext, Zeilen, Knöpfe, Auftrag.
    [Fact]
    public void Nachrichten_englisch() => JsModule.LoadWithQuery("?lang=en", "messages-tab.js", "message-list.js", "message-format.js", "icons.js").Check(FakeDom + """
        eq([one(panel, 'visually-hidden').textContent, input.attrs.placeholder], ['Filter messages', 'Filter messages …'], 'Filterfeld');
        eq(one(body, 'msg-empty').textContent, 'No handoffs in this session yet.', 'Leersatz');
        start();
        const lines = n => Array.from({ length: n }, (_, i) => 'Line ' + (i + 1)).join('\n');
        tab.update(msgs([
          m('m1', 'briefing', { to: p('a-sub', 'Explore'), summary: 'Line 1', text: lines(25) }),
          m('m2', 'team', { from: WID, to: UI, text: 'Full text' }),
          m('m3', 'control', { from: HAUPT, to: UI, control: 'shutdown-request', text: '{"type":"shutdown_request"}' }),
          wf({ text: '3 findings' }),
        ]));
        const r1 = rowOf('m1');
        eq(textOf(r1, 'msg-row__summary'), 'Prompt: Line 1', 'Präfix');
        key(mainOf('m1'), 'Enter');
        eq(one(r1, 'msg-row__more').textContent, 'Show full prompt (25 lines)', 'Auftrag zeigen');
        one(r1, 'msg-row__more').fire('click');
        eq(one(r1, 'msg-row__more').textContent, 'Collapse prompt', 'Auftrag einklappen');
        eq(one(r1, 'msg-agent').textContent, 'Go to agent', 'Zum Agenten');
        key(mainOf('m2'), 'Enter');
        const copy = one(rowOf('m2'), 'msg-copy');
        eq(copy.textContent, 'Copy', 'Kopieren');
        copy.fire('click', { detail: 1 });
        eq([clips(), copy.textContent], [['Full text'], 'Copied'], 'Kopiert');
        eq(textOf(rowOf('m2'), 'msg-row__kind'), 'Message: ', 'Art');
        eq(textOf(rowOf('m3'), 'msg-row__kind'), 'Control: ', 'Steuerung');
        eq(one(rowOf('m2'), 'msg-row__actions').attrs['aria-label'], 'Actions', 'Aktionen');
        key(mainOf('w1'), 'Enter');
        eq(plainWords(one(rowOf('w1'), 'msg-workflow').textContent), 'Show in the Agents window', 'Workflow zeigen');
        typeIn('zzzz');
        eq(one(body, 'msg-empty').textContent, 'No handoff matches the filter.', 'Filter ohne Treffer');
        eq(/[äöüÄÖÜß„“]/.test(panel.textContent), false, 'kein deutsches Zeichen');
        """);
}
