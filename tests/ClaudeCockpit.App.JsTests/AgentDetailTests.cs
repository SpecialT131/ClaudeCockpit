// AgentDetailTests.cs – Tests für agent-detail.js mit Schein-DOM und Schein-Uhr
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentDetailTests
{
    private const string FakeDom = """
        let clock = Date.UTC(2026, 9, 21, 10, 5, 0, 500);          // Start 10:00:00.123 (sieben Nachkommastellen) → 5:00
        Date.now = () => clock;
        const timers = new Map();
        let nextTimer = 1;
        globalThis.setInterval = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, ms, at: clock + ms, repeat: true }); return id; };
        globalThis.setTimeout = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, ms, at: clock + ms, repeat: false }); return id; };
        globalThis.clearInterval = globalThis.clearTimeout = id => { timers.delete(id); };
        const advance = ms => {
          const end = clock + ms;
          for (;;) {
            let next = null;
            for (const entry of timers) if (entry[1].at <= end && (!next || entry[1].at < next[1].at)) next = entry;
            if (!next) break;
            const [id, timer] = next;
            clock = timer.at;
            if (timer.repeat) timer.at += timer.ms; else timers.delete(id);
            timer.fn();
          }
          clock = end;
        };
        let moves = 0;
        const scrolled = []; // scrollIntoView je Zeile (reveal der Nachrichtenliste, Task 8)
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
            this.scrollTop = 0; this.scrollHeight = 0; this.clientHeight = 0;
            this.style = { props: {}, setProperty(k, v) { this.props[k] = String(v); }, removeProperty(k) { delete this.props[k]; } };
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          insertBefore(node, ref) {
            if (node.parentNode) {
              if (node.contains(document.activeElement)) document.activeElement = document.body; // wie im Browser
              node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1); moves++;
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
            const e = Object.assign({ target: this, prevented: false, preventDefault() { this.prevented = true; }, stopPropagation() {} }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() { document.activeElement = this; }
          scrollIntoView(opts) { scrolled.push([this.dataset.id ?? '', opts]); }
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
        const T = (h, m, s) => `2026-10-21T${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}.1234567+00:00`;
        const sum = (extra = {}) => ({
          id: 'x', kind: 'subagent', name: 'Explore', agentType: 'Explore', description: 'TODO-Suche', model: 'Opus 5.5',
          state: 'running', attention: null, contextTokens: 42000, outputTokens: 3100, tools: 18, started: T(10, 0, 0),
          finished: null, hasTranscript: true, version: 1, ...extra,
        });
        const tool = (seq, extra = {}) => ({
          seq, kind: 'tool', tool: 'Bash', title: '', text: 'dotnet test', detail: 'dotnet test ClaudeCockpit.slnx',
          detailStyle: 'command', output: 'ok\n38 bestanden', status: 'ok', path: null, diff: null, ...extra,
        });
        const entries = () => [
          { seq: 1, kind: 'briefing', title: '', text: 'Finde TODOs', detail: '', detailStyle: 'none', output: null, status: 'ok' },
          { seq: 2, kind: 'text', title: '', text: 'Ich suche zuerst.', detail: '', detailStyle: 'none', output: null, status: 'ok' },
          tool(3),
          tool(4, { tool: 'Edit', text: 'src/a.cs', detail: 'alt/neu', detailStyle: 'content', output: null, path: 'C:\\p\\src\\a.cs',
            line: 12, diff: [{ op: '@', text: '@@ -1,1 +1,1 @@' }, { op: '-', text: 'x' }, { op: '+', text: 'y' }] }),
          { seq: 5, kind: 'result', title: '', text: 'Fertig.', detail: '', detailStyle: 'none', output: null, status: 'ok' },
        ];
        const det = (summaryExtra = {}, list = entries()) => ({ summary: sum(summaryExtra), briefing: 'Finde TODOs', result: 'Fertig.', entries: list });
        const many = n => Array.from({ length: n }, (_, i) => tool(i + 1, {
          tool: 'Read', text: 'f' + (i + 1), detail: '', detailStyle: 'none', output: 'x', path: 'C:\\p\\f' + (i + 1) }));
        const msg = (d, id = 'x') => ({ type: 'agent-detail', id, detail: d });
        // Runden (AgentDetail.rounds, Plan Stufe 2c, Task 8): Zeiten lokal, weil T(…) UTC ist und die Köpfe Ortszeit zeigen.
        const L = (h, m) => new Date(2026, 9, 21, h, m).toISOString();
        const party = (key, name, color = null) => ({ key, name, color });
        const item = (id, kind, at, x = {}) => ({ id, kind, at, from: party('main', 'Haupt'), to: party('x', 'Explore'), summary: 'S ' + id,
          text: 'T ' + id, truncated: false, control: null, delivery: null, deliveredAt: null, round: 1, roundState: null,
          runKey: null, sessionId: 's1', currentSession: true, ...x });
        const twoRounds = () => [
          { number: 1, started: L(10, 0), ended: L(10, 1), items: [item('b1', 'briefing', L(10, 0)),
            item('r1', 'result', L(10, 1), { from: party('x', 'Explore'), to: party('main', 'Haupt') })] },
          { number: 2, started: L(10, 2), ended: null, items: [item('f1', 'follow-up', L(10, 2), { round: 2, delivery: 'delivered', roundState: 'running' })] },
        ];
        // Workfiles des Agenten x (AgentDetail.files: WorkFileEntry mit den Touches nur dieses Agenten; Plan Stufe 2b, Task 9)
        const touchX = (kind, x = {}) => ({ agentId: 'x', name: 'Explore', kind, first: T(10, 1, 0), last: T(10, 2, 0), count: 1,
          added: 0, removed: 0, line: 1, sessionId: 's1', currentSession: true, ...x });
        const wfile = (relPath, kind, x = {}) => ({ path: 'C:\\p\\' + relPath, relPath, kind, first: T(10, 1, 0), last: T(10, 2, 0),
          lastChanged: kind === 'read' ? null : T(10, 2, 0), count: 1, added: 0, removed: 0, line: 1, hasChanges: kind !== 'read',
          currentSession: true, ...x, touches: [touchX(kind, x)] });
        const root = new FakeElement('section');
        root.id = 'agent-detail';
        root.hidden = true;
        const terminal = new FakeElement('textarea');
        document.activeElement = terminal;
        const sent = [];
        const openedFiles = []; // onOpenFile (Klick auf einen Pfad oder eine Zeile im Reiter „Dateien“)
        let closed = 0;
        const closedWith = []; // Art des Auslösers je onClose (Fix 7, Runde 2)
        const closedInfo = []; // zweites Argument von onClose: { id } des geschlossenen Agenten (Task 7)
        const detail = createAgentDetail(root, { send: (type, fields) => sent.push([type, fields]), layout: 'drawer',
          onClose: (t, info) => { closed++; closedWith.push(t ? t.type : 'ohne'); closedInfo.push(info); }, onOpenFile: request => openedFiles.push(request) });
        const panel = key => one(root, 'detail__panel--' + key);
        const stepOf = seq => byClass(root, 'step').find(s => s.dataset.seq === String(seq));
        const tabOf = key => byClass(root, 'detail__tab').find(t => t.attrs.id === 'agent-detail-tab-' + key);
        const button = text => walk(root, n => n.tagName === 'BUTTON' && plainWords(n.textContent) === text)[0];
        const message = () => one(root, 'detail__message');
        const tabWords = () => byClass(root, 'detail__tab').map(t => plainWords(t.textContent));

        """;

    private static void Check(string body) => JsModule.Load("agent-detail.js", "detail-format.js", "agent-states.js", "icons.js").Check(FakeDom + body);

    // reveal der Nachrichtenliste rollt nur den Reiter „Nachrichten“ (scrollWithin, dom.js), nie das
    // Dokument und ohne scrollIntoView. Schein-Maße nur in den Tests, die es einbinden: der Reiter ab y = 0, 100 px hoch,
    // Inhalt 100 000 px; die Zeile ‹id› 20 px hoch bei ROW_Y[id] im Inhalt, ihr Rechteck rückt mit dem Bildlauf. In die
    // Mitte gerollt heißt dann scrollTop = ROW_Y[id] − 40; centered() nennt die Zeile dazu (sonst null).
    private const string RowLayout = """
        const box = panel('messages');
        const ROW_Y = { b1: 1000, r1: 2000, f1: 3000 };
        box.clientHeight = 100;
        box.scrollHeight = 100000;
        FakeElement.prototype.getBoundingClientRect = function () {
          if (this === box) return { left: 0, top: 0, right: 400, bottom: 100, width: 400, height: 100 };
          const y = box.contains(this) ? ROW_Y[this.dataset.id] : undefined;
          if (y === undefined) return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 };
          return { left: 0, top: y - box.scrollTop, right: 400, bottom: y + 20 - box.scrollTop, width: 400, height: 20 };
        };
        const centered = () => Object.keys(ROW_Y).find(id => box.scrollTop === ROW_Y[id] - 40) ?? null;

        """;

    [Fact]
    public void Öffnen_fordert_an_und_Schließen_nur_bei_offener_Schublade() => Check("""
        detail.close();
        eq([sent.length, closed, root.hidden], [0, 0, true], 'close ohne offene Schublade wirkungslos');
        detail.open('x');
        eq(sent, [['agent-detail', { id: 'x' }]], 'Anforderung an den Host');
        eq([root.hidden, detail.currentId()], [false, 'x'], 'offen');
        eq([message().hidden, message().textContent], [false, 'Lade …'], 'Platzhalter');
        eq([panel('history').hidden, panel('terminal').hidden], [true, true], 'Reiter erst mit Daten');
        detail.open('x');
        eq(sent.length, 1, 'gleiche Kennung: nichts');
        eq(document.activeElement === terminal, true, 'Öffnen ändert den Fokus nicht');
        const x = one(root, 'detail__list');
        eq([x.tagName, x.attrs.type, x.attrs['aria-label']], ['BUTTON', 'button', 'Zur Liste (Esc)'], 'Knopf „Liste“');
        x.fire('click');
        eq(sent[1], ['agent-detail', { id: '' }], 'Schließen meldet „“');
        eq([closed, root.hidden, detail.currentId()], [1, true, null], 'geschlossen, onClose einmal');
        detail.close();
        eq([sent.length, closed], [2, 1], 'zweites close wirkungslos');
        detail.update(msg(det()));
        eq(root.hidden, true, 'Daten nach dem Schließen verworfen');
        """);

    [Fact]
    public void Kopf_Auftrag_Arbeit_und_Ergebnis_als_Text() => Check("""
        detail.open('x');
        detail.update(msg(det({ name: '<b>Explore</b>' })));
        eq(message().hidden, true, 'Platzhalter weg');
        const sym = one(root, 'detail__symbol');
        eq([one(sym, 'wb-icon').textContent, sym.attrs['aria-hidden'], sym.className], [ICONS.running, 'true', 'detail__symbol'], 'Zustandssymbol als Symbol im Chip');
        eq(one(root, 'detail__name').textContent, '<b>Explore</b> · TODO-Suche', 'Name aus Claudes Daten bleibt Text');
        detail.update(msg(det({ name: 'zaehler: Dateien zählen', description: 'zaehler: Dateien zählen', version: 2 })));
        eq(one(root, 'detail__name').textContent, 'zaehler: Dateien zählen', 'Name gleich Beschreibung: einmal');
        detail.update(msg(det({ name: '<b>Explore</b>', version: 3 })));
        eq([one(root, 'detail__state').textContent, one(root, 'detail__chip').className],
          [stateSinceText(sum(), { capital: true }), 'detail__chip state-running'], 'Zustand als Text im Chip');
        const meta = one(root, 'detail__meta');
        eq(meta.textContent, 'Subagent · Opus 5.5 · 5:00 · 42k Kontext · ↓ 3,1k · 18 Tools', 'Kennzahlen');
        eq(meta.attrs.title, 'Kontext 42.000 Tokens · Ausgabe 3.100 Tokens · 18 Tools', 'Kennzahlen ausführlich');
        // Plan Stufe 2b, Task 10: Dateizähler und Worktree-Branch im Kopf.
        detail.update(msg(det({ name: '<b>Explore</b>', version: 4, worktreeBranch: 'worktree-agent-a1', changedFiles: 2, readFiles: 1 })));
        eq(plainWords(meta.textContent), 'Subagent · Opus 5.5 · 5:00 · 42k Kontext · ↓ 3,1k · 18 Tools · 2 Dateien · Worktree-Branch worktree-agent-a1', 'Kopf mit Dateien und Branch');
        // Stufen-Review C: Branch-Symbol als SVG vor dem Namen (⎇ fehlte den Schriften), „Worktree-Branch“ unsichtbar.
        const icon = walk(meta, n => n.attrs.class === 'branch-icon')[0];
        eq([icon !== undefined, icon && icon.attrs['aria-hidden']], [true, 'true'], 'Branch-Symbol im Kopf');
        eq(meta.attrs.title, 'Kontext 42.000 Tokens · Ausgabe 3.100 Tokens · 18 Tools · 2 Dateien geändert, 1 gelesen · Worktree-Branch worktree-agent-a1',
          'Hinweis mit Dateien und Branch');
        detail.update(msg(det({ name: '<b>Explore</b>', version: 5 })));
        eq(meta.textContent, 'Subagent · Opus 5.5 · 5:00 · 42k Kontext · ↓ 3,1k · 18 Tools', 'ohne Branch wie vorher');
        // Fix-Runde 1 (K5b): auch die Nachrichten stehen als Wort im Kopf, nach den Dateien.
        detail.update(msg(det({ name: '<b>Explore</b>', version: 6, changedFiles: 2, messageCount: 3 })));
        eq(plainWords(meta.textContent), 'Subagent · Opus 5.5 · 5:00 · 42k Kontext · ↓ 3,1k · 18 Tools · 2 Dateien · 3 Nachrichten', 'Kopf mit Dateien und Nachrichten');
        detail.update(msg(det({ name: '<b>Explore</b>', version: 7, messageCount: 3 })));
        eq(plainWords(meta.textContent), 'Subagent · Opus 5.5 · 5:00 · 42k Kontext · ↓ 3,1k · 18 Tools · 3 Nachrichten', 'Kopf nur mit Nachrichten');
        detail.update(msg(det({ name: '<b>Explore</b>', version: 8 })));
        eq(meta.textContent, 'Subagent · Opus 5.5 · 5:00 · 42k Kontext · ↓ 3,1k · 18 Tools', 'ohne Zahlen wie vorher');
        const tabs = one(root, 'detail__tabs');
        eq([tabs.attrs.role, byClass(tabs, 'detail__tab').map(t => [plainWords(t.textContent), t.attrs.role, t.attrs['aria-selected'], t.attrs.tabindex])],
          ['tablist', [['Verlauf', 'tab', 'true', '0'], ['Ausgabe', 'tab', 'false', '-1'], ['Dateien', 'tab', 'false', '-1'],
            ['Nachrichten', 'tab', 'false', '-1']]],
          'Reiter (ohne Workfiles „Dateien“ ohne Zahl, ohne Runden „Nachrichten“ ohne Zahl)');
        eq([panel('history').hidden, panel('history').attrs.role, panel('history').attrs['aria-labelledby']],
          [false, 'tabpanel', 'agent-detail-tab-history'], 'Verlauf sichtbar');
        eq(byClass(root, 'detail__heading').map(h => h.textContent), ['Auftrag', 'Arbeit', 'Ergebnis'], 'Abschnitte in Normalschreibung');
        eq(one(root, 'detail__briefing').textContent, 'Finde TODOs', 'Auftrag');
        eq(byClass(root, 'step').map(s => [s.dataset.seq, s.dataset.kind]), [['2', 'text'], ['3', 'tool'], ['4', 'tool']], 'nur Arbeitsschritte');
        const bash = stepOf(3);
        eq([one(bash, 'step__tool').textContent, one(bash, 'step__text').textContent], ['Bash', 'dotnet test'], 'Werkzeug und Kurzzeile');
        eq([one(one(bash, 'step__status'), 'wb-icon').textContent, one(bash, 'step__status').attrs['aria-hidden'], one(bash, 'visually-hidden').textContent],
          [ICONS.check, 'true', 'erfolgreich'], 'Status mit Symbol und Text');
        eq([one(bash, 'step__head').tagName, one(bash, 'step__head').attrs['aria-expanded'], one(one(bash, 'step__arrow'), 'wb-icon').textContent],
          ['BUTTON', 'false', ICONS.chevronRight], 'Schritt ist ein zugeklappter Knopf mit Pfeil nach rechts');
        eq([one(stepOf(2), 'step__tool').hidden, one(stepOf(2), 'step__text').textContent, byClass(stepOf(2), 'step__status').length],
          [true, 'Ich suche zuerst.', 0], 'Textschritt ohne Werkzeug und Status');
        eq(byClass(root, 'step__body').length, 0, 'Bodies erst beim Aufklappen');
        eq(one(root, 'detail__result').textContent, 'Fertig.', 'Ergebnis');
        eq([!!button('Ergebnis kopieren'), !!button('Protokoll kopieren'), !!button('Alle aufklappen')], [true, true, true], 'Knöpfe');
        eq(document.activeElement === terminal, true, 'Aktualisierung ändert den Fokus nicht');
        """);

    [Fact]
    public void Fremde_Kennung_gleiche_Version_und_fehlende_Daten() => Check("""
        detail.open('x');
        detail.update(msg(det(), 'y'));
        eq(message().textContent, 'Lade …', 'fremde Kennung verworfen');
        detail.update(msg(null));
        eq([message().hidden, message().textContent], [false, 'Zu diesem Agenten liegen keine Daten vor.'], 'keine Daten');
        detail.update(msg(det()));
        eq(message().hidden, true, 'Daten danach gezeichnet');
        const d2 = det();
        d2.result = 'Anders.';
        d2.entries[4].text = 'Anders.';
        detail.update(msg(d2));
        eq(one(root, 'detail__result').textContent, 'Fertig.', 'gleiche Version nicht neu gezeichnet');
        d2.summary.version = 2;
        detail.update(msg(d2));
        eq(one(root, 'detail__result').textContent, 'Anders.', 'neue Version gezeichnet');
        """);

    [Fact]
    public void Nur_geänderte_Schritte_werden_neu_befüllt() => Check("""
        detail.open('x');
        detail.update(msg(det({}, many(2000))));
        const list = one(root, 'step-list');
        eq(list.childNodes.length, 2000, '2000 Schritte');
        const before = new Map(list.childNodes.map(n => [n.dataset.seq, n]));
        one(stepOf(1500), 'step__head').fire('click');
        const p = panel('history');
        p.scrollHeight = 40000; p.clientHeight = 600; p.scrollTop = 500;
        one(stepOf(1499), 'step__text').textContent = 'MARKE';
        one(stepOf(1500), 'step__text').textContent = 'MARKE';
        moves = 0;
        const next = many(2001).slice(1);                       // Eintrag 1 vorne abgeschnitten, 2001 neu
        next[1498].status = 'error';                            // seq 1500
        next[1498].output = 'kaputt';
        detail.update(msg(det({ version: 2 }, next)));
        eq([list.childNodes.length, list.childNodes[0].dataset.seq, list.childNodes[1999].dataset.seq], [2000, '2', '2001'], 'einer weg, einer neu');
        eq(['2', '1499', '1500', '1501', '2000'].every(k => stepOf(k) === before.get(k)), true, 'Elemente bleiben');
        eq(one(stepOf(1499), 'step__text').textContent, 'MARKE', 'unveränderter Schritt nicht neu befüllt');
        eq([one(stepOf(1500), 'step__text').textContent, stepOf(1500).dataset.status], ['f1500', 'error'], 'geänderter Schritt neu befüllt');
        eq(one(stepOf(1500), 'step__head').attrs['aria-expanded'], 'true', 'bleibt aufgeklappt');
        eq(byClass(stepOf(1500), 'step__line').map(l => [l.textContent, l.className]), [['kaputt', 'step__line step__line--err']], 'Body neu');
        eq([moves, p.scrollTop], [0, 500], 'nichts verschoben, Scrollstand bleibt');
        """);

    // Der Pfad eines Datei-Schritts ist ein Link (Klick → onOpenFile mit Zeile und
    // changedInSession aus detail.files, ohne Option open-file), daneben „Im Editor öffnen“ (immer open-file).
    [Fact]
    public void Schritt_klappt_auf_mit_Pfad_Zeilen_und_Kopieren() => Check("""
        detail.open('x');
        const d = det();
        d.files = [wfile('src\\a.cs', 'modified', { added: 1, removed: 1, line: 12 })];
        detail.update(msg(d));
        const edit = stepOf(4);
        const head = one(edit, 'step__head');
        const arrowClosed = one(edit, 'step__arrow').textContent;
        head.fire('click');
        eq([head.attrs['aria-expanded'], one(edit, 'step__arrow').textContent !== arrowClosed], ['true', true], 'aufgeklappt');
        const path = one(edit, 'step__path');
        eq([path.tagName, path.className, path.attrs.type, path.textContent, path.attrs.title],
          ['BUTTON', 'detail-link step__path', 'button', 'C:\\p\\src\\a.cs', 'Öffnen: C:\\p\\src\\a.cs'], 'Pfad als Link');
        path.fire('click', { type: 'click', detail: 1 });
        eq(openedFiles, [{ path: 'C:\\p\\src\\a.cs', line: 12, query: null, changedInSession: true }],
          'Klick auf den Pfad: onOpenFile mit Zeile, changedInSession aus detail.files');
        const actions = one(edit, 'step__actions');
        const editor = walk(actions, n => n.tagName === 'BUTTON' && n.textContent === 'Im Editor öffnen')[0];
        eq([!!editor, editor && editor.hidden, walk(actions, n => n.tagName === 'BUTTON').map(b => b.textContent)],
          [true, false, ['Kopieren', 'Im Editor öffnen']], '„Im Editor öffnen“ neben „Kopieren“');
        editor.fire('click', { type: 'click', detail: 1 });
        eq([sent.at(-1), openedFiles.length], [['open-file', { path: 'C:\\p\\src\\a.cs', line: 12 }], 1], 'Im Editor öffnen: open-file');
        const count = sent.length;
        const held = editor.fire('keydown', { type: 'keydown', key: 'Enter', repeat: true });
        eq([sent.length, held.prevented], [count, true], 'gehaltene Eingabetaste startet den Editor nicht noch einmal');
        const d2 = det({ version: 2 });
        d2.entries[3] = { ...d2.entries[3], line: null };
        d2.files = d.files;
        detail.update(msg(d2));
        one(edit, 'step__path').fire('click', { type: 'click', detail: 1 });
        eq(openedFiles.at(-1), { path: 'C:\\p\\src\\a.cs', line: 1, query: null, changedInSession: true }, 'Schritt ohne Zeile: Zeile 1');
        eq(byClass(edit, 'step__line').map(l => [l.textContent, l.className.replace('step__line step__line--', '')]),
          [['@@ -1,1 +1,1 @@', 'hunk'], ['-x', 'del'], ['+y', 'add']], 'Diff nach Klassen');
        const copy = walk(edit, n => n.tagName === 'BUTTON' && n.textContent === 'Kopieren')[0];
        eq(walk(copy, n => n.attrs['aria-live'] === 'polite').length, 1, 'Rückmeldung als aria-live');
        copy.fire('click');
        eq(sent.at(-1), ['clipboard-write', { text: 'C:\\p\\src\\a.cs\n@@ -1,1 +1,1 @@\n-x\n+y' }], 'Kopiertext vollständig');
        eq(copy.textContent, 'Kopiert', 'Rückmeldung');
        advance(1499);
        eq(copy.textContent, 'Kopiert', 'noch 1,5 s');
        advance(1);
        eq(copy.textContent, 'Kopieren', 'danach wieder');
        head.fire('click');
        eq([head.attrs['aria-expanded'], byClass(edit, 'step__body').length], ['false', 0], 'zugeklappt ohne Body');
        const bash = stepOf(3);
        one(bash, 'step__head').fire('click');
        eq(byClass(bash, 'step__line').map(l => [l.textContent, l.className.replace('step__line step__line--', '')]),
          [['$ dotnet test ClaudeCockpit.slnx', 'cmd'], ['ok', 'out'], ['38 bestanden', 'out']], 'Befehl und Ausgabe');
        eq(byClass(bash, 'step__path').map(p => p.hidden), [true], 'ohne Pfad keine Pfadzeile');
        eq(walk(bash, n => n.tagName === 'BUTTON' && n.textContent === 'Im Editor öffnen').map(b => b.hidden), [true],
          'ohne Pfad kein „Im Editor öffnen“');

        // Ohne Option onOpenFile (z. B. ein anderer Aufrufer): der Pfad-Klick schickt open-file.
        const otherRoot = new FakeElement('section');
        const otherSent = [];
        const other = createAgentDetail(otherRoot, { send: (type, fields) => otherSent.push([type, fields]), layout: 'pane' });
        other.open('x');
        const d3 = det();
        d3.entries[3] = { ...d3.entries[3], line: null };
        other.update(msg(d3));
        const otherEdit = byClass(otherRoot, 'step').find(s => s.dataset.seq === '4');
        one(otherEdit, 'step__head').fire('click');
        one(otherEdit, 'step__path').fire('click', { type: 'click', detail: 1 });
        eq(otherSent.at(-1), ['open-file', { path: 'C:\\p\\src\\a.cs', line: 1 }], 'ohne onOpenFile: open-file (Zeile 1)');
        """);

    [Fact]
    public void Auftrag_einklappen_und_Alle_aufklappen() => Check("""
        const long = Array.from({ length: 30 }, (_, i) => 'z' + (i + 1)).join('\n');
        const d = det();
        d.briefing = long;
        d.entries[0].text = long;
        detail.open('x');
        detail.update(msg(d));
        const text = one(root, 'detail__briefing');
        const toggle = one(root, 'detail__briefing-toggle');
        eq(text.textContent.split('\n').length, 8, 'eingeklappt: 8 Zeilen');
        eq([toggle.textContent, toggle.attrs['aria-expanded'], toggle.hidden], ['Ganzen Auftrag zeigen (30 Zeilen)', 'false', false], 'Knopf');
        toggle.fire('click');
        eq([text.textContent.split('\n').length, toggle.textContent, toggle.attrs['aria-expanded']], [30, 'Auftrag einklappen', 'true'], 'ganzer Auftrag');
        const all = one(root, 'detail__all');
        eq(all.textContent, 'Alle aufklappen', 'Beschriftung');
        all.fire('click');
        eq([byClass(root, 'step__head').map(h => h.attrs['aria-expanded']), all.textContent], [['true', 'true', 'true'], 'Alle zuklappen'], 'alle auf');
        const d2 = det({ version: 2 }, [...entries().slice(0, 4), tool(6, { text: 'git status', detail: 'git status' }), entries()[4]]);
        d2.briefing = long;
        d2.entries[0].text = long;
        detail.update(msg(d2));
        eq([one(stepOf(6), 'step__head').attrs['aria-expanded'], byClass(stepOf(6), 'step__body').length], ['true', 1], 'neuer Schritt kommt aufgeklappt');
        eq(text.textContent.split('\n').length, 30, 'Auftrag bleibt aufgeklappt');
        all.fire('click');
        eq([byClass(root, 'step__body').length, all.textContent], [0, 'Alle aufklappen'], 'alle zu');
        one(stepOf(3), 'step__head').fire('click');
        eq(all.textContent, 'Alle aufklappen', 'einzeln aufklappen ändert die Beschriftung nicht');
        """);

    [Fact]
    public void Leere_Abschnitte_Wartehinweis_und_Teammate() => Check("""
        detail.open('x');
        detail.update(msg({ summary: sum({ state: 'waiting', hasTranscript: false,
          attention: { kind: 'permission', tool: 'Bash', summary: 'dotnet test', since: T(10, 4, 0) } }), briefing: null, result: null, entries: [] }));
        const empty = cls => one(root, cls);
        eq([empty('detail__briefing-empty').hidden, empty('detail__briefing-empty').textContent, one(root, 'detail__briefing').hidden],
          [false, 'Kein Auftrag bekannt.', true], 'kein Auftrag');
        eq([empty('detail__work-empty').hidden, empty('detail__work-empty').textContent, one(root, 'detail__all').hidden],
          [false, 'Das Protokoll dieses Agenten liegt noch nicht vor.', true], 'kein Protokoll');
        const notice = one(root, 'detail__notice');
        eq([notice.hidden, plainWords(notice.textContent), one(notice, 'detail__notice-symbol').attrs['aria-hidden'],
            one(one(notice, 'detail__notice-symbol'), 'wb-icon').textContent],
          [false, 'Wartet auf deine Freigabe im Terminal: Bash „dotnet test“', 'true', ICONS.waiting], 'Wartehinweis mit Symbol „wartet“');
        eq([empty('detail__result-empty').textContent, one(root, 'detail__result').hidden, button('Ergebnis kopieren').hidden],
          ['Noch kein Ergebnis – der Agent läuft.', true, true], 'läuft noch');
        eq(one(root, 'detail__hint').hidden, true, 'kein Teammate-Hinweis');
        detail.update(msg({ summary: sum({ kind: 'teammate', state: 'done', finished: T(10, 4, 0), version: 2 }), briefing: 'Teste',
          result: null, entries: [{ seq: 1, kind: 'briefing', text: 'Teste', status: 'ok' }] }));
        eq([one(root, 'detail__hint').hidden, one(root, 'detail__hint').textContent],
          [false, 'Ansprechen über Claudes Agenten-Panel im Terminal (↑/↓, Enter, x)'], 'Teammate-Hinweis');
        eq([notice.hidden, empty('detail__result-empty').textContent], [true, 'Kein Ergebnis gemeldet.'], 'fertig ohne Ergebnis');
        eq([empty('detail__work-empty').hidden, empty('detail__work-empty').textContent], [false, 'Noch keine Arbeitsschritte.'], 'Protokoll ohne Schritte');
        """);

    [Fact]
    public void Ganz_unten_folgt_live() => Check("""
        detail.open('x');
        const p = panel('history');
        Object.defineProperty(p, 'scrollHeight', { get: () => 100 + 20 * one(root, 'step-list').childNodes.length });
        p.clientHeight = 200;
        detail.update(msg(det({}, many(10))));
        eq(p.scrollTop, 0, 'erstes Zeichnen: oben');
        p.scrollTop = 100;                                      // 300 − 100 − 200 = 0: ganz unten
        detail.update(msg(det({ version: 2 }, many(15))));
        eq(p.scrollTop, 400, 'folgt ans Ende');
        p.scrollTop = 50;
        detail.update(msg(det({ version: 3 }, many(20))));
        eq(p.scrollTop, 50, 'nicht unten: bleibt stehen');
        """);

    // Das Detail liegt in der Karte; mit einem anderen Reiter der Schublade ist es
    // display:none (der Browser verliert Bildlauf, clientHeight ist 0). setShown merkt die Lage und stellt sie wieder her.
    [Fact]
    public void Lage_bleibt_beim_Verbergen_durch_den_Reiterwechsel() => Check("""
        detail.open('x');
        const p = panel('history');
        Object.defineProperty(p, 'scrollHeight', { get: () => (p.clientHeight === 0 ? 0 : 100 + 20 * one(root, 'step-list').childNodes.length) });
        p.clientHeight = 200;
        detail.update(msg(det({}, many(10))));                  // scrollHeight 300
        p.scrollTop = 40; p.fire('scroll');                     // mitten im Verlauf (der Nutzer rollt)
        // Echte Reihenfolge (sidebar.js): data-tab gesetzt, das Detail ist schon display:none, erst dann kommt setShown(false).
        p.scrollTop = 0; p.clientHeight = 0;
        detail.setShown(false);
        detail.update(msg(det({ version: 2 }, many(12))));      // verborgen gezeichnet
        eq(p.scrollTop, 0, 'verborgen wird nichts gerollt');
        p.clientHeight = 200;
        detail.setShown(true);
        eq(p.scrollTop, 40, 'zurück auf „Agenten“: dieselbe Bildlaufposition');
        p.scrollTop = p.scrollHeight - p.clientHeight; p.fire('scroll'); // ganz unten: folgt
        p.scrollTop = 0; p.clientHeight = 0;
        detail.setShown(false);
        detail.update(msg(det({ version: 3 }, many(15))));      // verborgen: mit der Messung 0 nicht „unten“ verlieren
        p.clientHeight = 200;
        detail.setShown(true);
        eq(p.scrollTop, p.scrollHeight, 'war unten: folgt ans Ende, auch mit dem Eintrag aus der Zwischenzeit');
        """);

    [Fact]
    public void Terminal_Reiter_nur_sichtbar_und_je_Eintrag() => Check("""
        detail.open('x');
        const d = det();
        detail.update(msg(d));
        const view = one(root, 'term-view');
        eq(view.childNodes.length, 0, 'unsichtbar: nicht gezeichnet');
        tabOf('terminal').fire('click');
        eq([panel('history').hidden, panel('terminal').hidden, tabOf('terminal').attrs['aria-selected'], tabOf('terminal').attrs.tabindex],
          [true, false, 'true', '0'], 'Reiter gewechselt');
        const lines = () => byClass(view, 'term-line');
        eq(lines().map(l => l.textContent), terminalLines(d).map(l => l.text), 'Zeilen wie terminalLines');
        eq(lines().map(l => l.className), terminalLines(d).map(l => 'term-line term-line--' + l.cls), 'Klassen');
        eq([one(root, 'detail__badge').textContent, one(root, 'detail__badge-hint').textContent],
          ['nur lesen', 'Protokoll in Terminal-Darstellung'], 'Abzeichen');
        eq(view.dataset.state, 'running', 'Zustand für die Kopfzeile');
        const blocks = byClass(view, 'term-block');
        const textLine = one(blocks[2], 'term-line');
        const bashLine = one(blocks[3], 'term-line');
        const d2 = det({ version: 2 });
        d2.entries[2].output = 'neu';
        detail.update(msg(d2));
        eq(lines().map(l => l.textContent), terminalLines(d2).map(l => l.text), 'aktualisiert');
        eq(byClass(view, 'term-block').every((b, i) => b === blocks[i]), true, 'Blöcke bleiben');
        eq([one(blocks[2], 'term-line') === textLine, one(blocks[3], 'term-line') === bashLine], [true, false], 'nur der geänderte Eintrag neu');
        const tl = one(root, 'detail__tabs');
        const ev = tl.fire('keydown', { key: 'ArrowLeft' });
        eq([tabOf('history').attrs['aria-selected'], document.activeElement === tabOf('history'), ev.prevented], ['true', true, true], 'Pfeil links');
        eq(view.childNodes.length, 0, 'Terminal-Reiter verlassen: geleert');
        tl.fire('keydown', { key: 'ArrowRight' });
        eq(tabOf('terminal').attrs['aria-selected'], 'true', 'Pfeil rechts');
        eq(lines().map(l => l.textContent), terminalLines(d2).map(l => l.text), 'beim Umschalten einmal ganz');
        tl.fire('keydown', { key: 'Home' });
        eq(tabOf('history').attrs['aria-selected'], 'true', 'Pos1');
        tl.fire('keydown', { key: 'ArrowRight' });
        tl.fire('keydown', { key: 'ArrowRight' });
        tl.fire('keydown', { key: 'ArrowRight' });
        eq(tabOf('messages').attrs['aria-selected'], 'true', 'dreimal Pfeil rechts: „Nachrichten“');
        tl.fire('keydown', { key: 'ArrowRight' });
        eq(tabOf('history').attrs['aria-selected'], 'true', 'Pfeil rechts läuft über vier Reiter um');
        tl.fire('keydown', { key: 'ArrowRight', ctrlKey: true });
        eq(tabOf('history').attrs['aria-selected'], 'true', 'mit Strg nichts');
        """);

    // Reiter „Dateien (n)“ mit den Workfiles des Agenten (dieselbe Liste wie in der
    // Seitenleiste, workfile-list.js, mit agentId: kein „Zuletzt geändert“, Werte aus dem Touch); Abgleich nur der Zeilen;
    // verschwindet die Zeile mit dem Fokus, geht er auf die nächste Zeile, sonst auf den Reiter.
    [Fact]
    public void Reiter_Dateien_mit_Workfiles_des_Agenten() => Check("""
        detail.open('x');
        const d = det();
        d.files = [wfile('src\\a.cs', 'modified', { added: 2, removed: 1, line: 12 }), wfile('CLAUDE.md', 'read')];
        detail.update(msg(d));
        eq(tabWords(), ['Verlauf', 'Ausgabe', 'Dateien (2)', 'Nachrichten'], 'vier Reiter, Zahl der Dateien');
        const tl = one(root, 'detail__tabs');
        tl.fire('keydown', { key: 'End' });
        eq([tabOf('messages').attrs['aria-selected'], tabOf('messages').attrs.tabindex, document.activeElement === tabOf('messages'),
            panel('messages').hidden, panel('files').hidden, panel('history').hidden, panel('terminal').hidden],
          ['true', '0', true, false, true, true, true], 'Ende: Nachrichten');
        tl.fire('keydown', { key: 'ArrowLeft' });
        eq([tabOf('files').attrs['aria-selected'], document.activeElement === tabOf('files'), panel('files').hidden, panel('messages').hidden],
          ['true', true, false, true], 'Pfeil links von „Nachrichten“: „Dateien“');
        tl.fire('keydown', { key: 'ArrowRight' });
        eq(tabOf('messages').attrs['aria-selected'], 'true', 'Pfeil rechts von „Dateien“: „Nachrichten“');
        tl.fire('keydown', { key: 'ArrowRight' });
        eq(tabOf('history').attrs['aria-selected'], 'true', 'Pfeil rechts von „Nachrichten“: rundum zu „Verlauf“');
        tl.fire('keydown', { key: 'ArrowLeft' });
        eq(tabOf('messages').attrs['aria-selected'], 'true', 'Pfeil links von „Verlauf“: „Nachrichten“');
        tl.fire('keydown', { key: 'Home' });
        eq(tabOf('history').attrs['aria-selected'], 'true', 'Pos1');
        tabOf('files').fire('click');
        const fp = panel('files');
        eq([fp.attrs.role, fp.attrs.id, fp.attrs['aria-labelledby'], fp.hidden], ['tabpanel', 'agent-detail-panel-files',
            'agent-detail-tab-files', false], 'Panel');
        const heads = () => byClass(fp, 'files-group').filter(s => !s.hidden).map(s => one(s, 'files-group__label').textContent + (one(s, 'wb-count').hidden ? '' : ' ' + one(s, 'wb-count').textContent));
        const paths = () => byClass(fp, 'file-row__path').map(p => p.textContent);
        eq([heads(), paths()], [['Geändert 1', 'Gelesen 1'], ['src\\a.cs', 'CLAUDE.md']], 'Abschnitte ohne „Zuletzt geändert“');
        const rows = byClass(fp, 'file-row');
        eq([one(rows[0], 'file-row__symbol').textContent, one(rows[0], 'file-row__add').textContent, one(rows[0], 'file-row__del').textContent,
            one(rows[0], 'file-row__main').attrs['aria-label']], [ICONS.changed, '+2', '−1', 'geändert: src\\a.cs'], 'Zeile mit Art und +n −m');
        eq(one(rows[0], 'file-row__symbol').textContent !== one(rows[1], 'file-row__symbol').textContent, true, 'geändert und gelesen tragen verschiedene Symbole');
        eq(one(fp, 'files-hint').textContent, 'Per Shell (Bash, PowerShell) angelegte oder geänderte Dateien fehlen hier – „Im Ordner“ findet sie.',
          'Hinweis zur Shell');
        one(rows[0], 'file-row__main').fire('click', { type: 'click', detail: 1 });
        eq(openedFiles.at(-1), { path: 'C:\\p\\src\\a.cs', line: 12, query: null, changedInSession: true }, 'Klick: onOpenFile mit Zeile');
        one(rows[1], 'file-row__main').fire('click', { type: 'click', detail: 1 });
        eq(openedFiles.at(-1), { path: 'C:\\p\\CLAUDE.md', line: 1, query: null, changedInSession: false }, 'gelesene Datei');
        const actions = one(fp, 'file-actions');
        byClass(actions, 'file-action')[0].fire('click', { type: 'click', detail: 1 });
        eq(sent.at(-1), ['open-file', { path: 'C:\\p\\CLAUDE.md', line: 1 }], 'Aktionszeile sendet über send der Detailansicht');

        const d2 = det({ version: 2 });
        const neu = () => wfile('neu.md', 'created', { last: T(10, 3, 0), lastChanged: T(10, 3, 0) }); // neuer als a.cs: steht davor
        d2.files = [wfile('src\\a.cs', 'modified', { added: 5, removed: 1, line: 12 }), wfile('CLAUDE.md', 'read'), neu()];
        moves = 0;
        detail.update(msg(d2));
        const after = byClass(fp, 'file-row');
        eq([after.length, after.includes(rows[0]), after.includes(rows[1]), moves, one(rows[0], 'file-row__add').textContent],
          [3, true, true, 0, '+5'], 'neue Version: dieselben Zeilen abgeglichen, nur die neue dazu');
        eq(plainWords(tabOf('files').textContent), 'Dateien (3)', 'Zahl im Reiter');

        one(rows[0], 'file-row__main').focus();
        const d3 = det({ version: 3 });
        d3.files = [wfile('CLAUDE.md', 'read'), neu()];
        detail.update(msg(d3));
        eq(document.activeElement === one(rows[1], 'file-row__main'), true, 'Zeile mit dem Fokus weg: Fokus auf die nächste Zeile');
        const d4 = det({ version: 4 });
        d4.files = [];
        detail.update(msg(d4));
        eq([document.activeElement === tabOf('files'), plainWords(tabOf('files').textContent), one(fp, 'files-empty').textContent],
          [true, 'Dateien', 'Dieser Agent hat noch keine Dateien angefasst.'], 'keine Zeile mehr: Fokus auf den Reiter, Leersatz');
        """);

    // Esc in der Schublade und ✕ mit der Eingabetaste geben onClose das keydown
    // (beim ✕ ohne Klick des Browsers) – main.js legt den Fokus damit erst nach dem Loslassen ins Terminal.
    [Fact]
    public void Schließen_mit_einer_Taste_meldet_das_keydown() => Check("""
        detail.open('x');
        root.fire('keydown', { type: 'keydown', key: 'Escape' });
        eq([detail.currentId(), closedWith], [null, ['keydown']], 'Esc: onClose mit dem keydown');
        detail.open('x');
        const x = one(root, 'detail__list');
        const enter = x.fire('keydown', { type: 'keydown', key: 'Enter' });
        eq([detail.currentId(), closedWith.at(-1), enter.prevented], [null, 'keydown', true], 'Eingabe auf „Liste“: onClose mit dem keydown, ohne Klick des Browsers');
        detail.open('x');
        x.fire('click', { type: 'click', detail: 1 });
        eq([detail.currentId(), closedWith.at(-1)], [null, 'click'], 'Klick auf „Liste“: onClose mit dem Klick');
        detail.open('x');
        eq([detail.escape({ type: 'keydown', key: 'Escape', preventDefault() {} }), closedWith.at(-1)], [true, 'keydown'],
           'escape(ev) von der Seitenleiste: onClose mit dem keydown');
        detail.open('x');
        detail.close();
        eq(closedWith.at(-1), 'ohne', 'close() aus dem Code: ohne Auslöser');
        """);

    // In der Schublade (jetzt in der Karte) ersetzt der Knopf „Liste“ (Symbol back, erstes Element der
    // Titelzeile) das ✕; im Agentenfenster (pane) gibt es ihn nicht. onClose bekommt dazu die Kennung des geschlossenen Agenten.
    [Fact]
    public void Kopf_mit_Liste_nur_in_der_Schublade() => Check("""
        detail.open('x');
        detail.update(msg(det()));
        const top = one(root, 'detail__head').childNodes[0];
        const list = top.childNodes[0];
        eq([top.className, list.tagName, list.className, list === one(root, 'detail__list'), list.attrs.type], ['detail__top', 'BUTTON', 'detail__list', true, 'button'],
          'erstes Element der ersten Kopfzeile');
        eq(top.childNodes[1] === one(root, 'detail__chip'), true, 'der Chip steht neben „Liste“');
        eq([one(list, 'wb-icon').textContent, one(list, 'detail__list-label').textContent, list.attrs['aria-label']],
          [ICONS.back, 'Liste', 'Zur Liste (Esc)'], 'Symbol back und das Wort „Liste“');
        eq(byClass(root, 'detail__close').length, 0, 'kein ✕ mehr');
        list.fire('click', { type: 'click', detail: 1 });
        eq([detail.currentId(), closedWith.at(-1), closedInfo.at(-1)], [null, 'click', { id: 'x' }], 'Klick: onClose(ev, { id })');
        detail.open('y');
        root.fire('keydown', { type: 'keydown', key: 'Escape' });
        eq(closedInfo.at(-1), { id: 'y' }, 'Esc: onClose(ev, { id })');
        detail.open('z');
        detail.close();
        eq([closedWith.at(-1), closedInfo.at(-1)], ['ohne', { id: 'z' }], 'close() aus dem Code: ohne Auslöser, mit Kennung');
        const paneRoot = new FakeElement('section');
        const pane = createAgentDetail(paneRoot, { send: () => {}, layout: 'pane' });
        pane.open('x');
        pane.update(msg(det()));
        eq(byClass(paneRoot, 'detail__list').length, 0, 'pane: kein „Liste“');
        eq(one(paneRoot, 'detail__top').childNodes.map(n => n.className), ['detail__chip state-running'], 'pane: nur der Chip in der ersten Zeile');
        """);

    // Kopf = Zeile [Liste, Chip], Titel mit Umbruchstellen, Unterzeile, Reiter.
    [Fact]
    public void Kopf_mit_Chip_und_Titel() => Check("""
        detail.open('x');
        detail.update(msg(det({ name: 'aaa/bbb.ccc-ddd', description: '' })));
        const head = one(root, 'detail__head');
        eq(head.childNodes.map(n => n.className), ['detail__top', 'detail__name', 'detail__meta', 'detail__tabs'], 'Aufbau des Kopfs in der Schublade');
        const chip = one(root, 'detail__chip');
        const glyph = one(chip, 'wb-icon');
        eq([chip.tagName, chip.className, glyph.textContent, glyph.className.includes('wb-icon--small'), glyph.attrs['aria-hidden'],
            one(chip, 'detail__state').textContent],
          ['SPAN', 'detail__chip state-running', ICONS.running, true, 'true', stateSinceText(sum(), { capital: true })], 'Chip: Symbol 12 und „Läuft seit …“');
        const name = one(root, 'detail__name');
        eq([name.tagName, name.textContent, walk(name, n => n.tagName === 'WBR').length], ['H2', 'aaa/bbb.ccc-ddd', 3], 'Titel mit <wbr> an den Trennstellen');
        const first = name.childNodes[0];
        detail.update(msg(det({ name: 'aaa/bbb.ccc-ddd', description: '', version: 2 })));
        eq(name.childNodes[0] === first, true, 'gleicher Titel: Knoten bleiben');
        detail.update(msg(det({ name: 'x', description: '<b>', state: 'done', finished: T(10, 5, 0), version: 3 })));
        eq([chip.className, one(chip, 'wb-icon').textContent, one(chip, 'detail__state').textContent, name.textContent],
          ['detail__chip state-done', ICONS.done, stateSinceText(sum({ state: 'done', finished: T(10, 5, 0) }), { capital: true }), 'x · <b>'],
          'fertig: Symbol, Wort mit Zeit und Farbklasse wechseln');
        detail.update(msg(det({ state: 'waiting', version: 4 })));
        eq([chip.className, one(chip, 'wb-icon').textContent], ['detail__chip state-waiting', ICONS.waiting], 'wartet');
        eq(one(root, 'detail__top').childNodes.map(n => n.className), ['detail__list', 'detail__chip state-waiting'], 'Zeile: Liste, Chip');
        """);

    // Detailreiter mit Symbol, Wort und Zahl im Wort (Label, title und aria-label); Schlüssel und Kennungen bleiben.
    [Fact]
    public void Detailreiter_mit_Symbol_Wort_und_Zahl() => Check("""
        detail.open('x');
        const d = det();
        d.files = Array.from({ length: 120 }, (_, i) => wfile('f' + i + '.cs', 'modified'));
        const rounds = [{ number: 1, started: L(10, 0), ended: null, items: Array.from({ length: 99 }, (_, i) => item('m' + i, 'follow-up', L(10, 1), { round: 1 })) }];
        detail.update(msg({ ...d, rounds }));
        const expected = [['history', 'Verlauf', ICONS.history], ['terminal', 'Ausgabe', ICONS.terminal], ['files', 'Dateien (120)', ICONS.folder],
          ['messages', 'Nachrichten (99)', ICONS.message]];
        for (const [key, words, glyph] of expected) {
          const tab = tabOf(key);
          const iconBox = one(tab, 'detail__tab-icon');
          eq([tab.tagName, tab.childNodes.map(n => n.className), one(iconBox, 'wb-icon').textContent, iconBox.attrs['aria-hidden'],
              one(tab, 'detail__tab-label').textContent, tab.attrs['aria-label'], tab.attrs.id, tab.attrs['aria-controls']],
            ['BUTTON', ['detail__tab-icon', 'detail__tab-label'], glyph, 'true', words, words.startsWith('Ausgabe') ? 'Ausgabe' : words,
              'agent-detail-tab-' + key, 'agent-detail-panel-' + key], key);
        }
        eq(tabOf('terminal').attrs.title, 'Ausgabe wie im Terminal', 'Tooltip der Ausgabe');
        eq([tabOf('files').attrs.title, tabOf('messages').attrs.title, tabOf('history').attrs.title], ['Dateien (120)', 'Nachrichten (99)', 'Verlauf'], 'Zahl auch im title');
        eq(panel('terminal').attrs.id, 'agent-detail-panel-terminal', 'Kennung des Panels bleibt');
        eq(one(root, 'detail__tabs').attrs['aria-label'], 'Ansichten der Detailansicht', 'Name der Reiterleiste');
        """);

    // Abschnittsköpfe in Normalschreibung, „Ergebnis“ mit Kopieren (Symbol copy), „Arbeit“ mit „Alle aufklappen“.
    [Fact]
    public void Abschnitte_mit_Koepfen_in_Normalschreibung() => Check("""
        detail.open('x');
        detail.update(msg(det()));
        eq(byClass(root, 'detail__heading').map(h => h.textContent), ['Auftrag', 'Arbeit', 'Ergebnis'], 'Köpfe');
        const copy = button('Ergebnis kopieren');
        eq([copy.tagName, one(copy, 'wb-icon').textContent, plainWords(copy.textContent)], ['BUTTON', ICONS.copy, 'Ergebnis kopieren'], 'Ergebnis kopieren mit Symbol');
        eq(one(copy, 'wb-icon').attrs['aria-hidden'], 'true', 'Symbol für Bildschirmleser verborgen');
        const heads = byClass(root, 'detail__section-head');
        eq(heads.map(h => h.childNodes.map(n => n.tagName)), [['H3'], ['H3', 'BUTTON'], ['H3', 'BUTTON']], 'Abschnittsköpfe');
        eq(plainWords(heads[1].childNodes[1].textContent), 'Alle aufklappen', 'Textknopf in „Arbeit“');
        copy.fire('click');
        eq([plainWords(copy.textContent), one(copy, 'wb-icon').textContent], ['Kopiert', ICONS.copy], 'Rückmeldung bei bleibendem Symbol');
        advance(1500);
        eq(plainWords(copy.textContent), 'Ergebnis kopieren', 'danach wieder der Name');
        """);

    // Schritte mit Pfeil, Symbol je Art und Status als Symbol (statt Zeichen).
    [Fact]
    public void Schritte_mit_Symbolen() => Check("""
        const list = [tool(1, { tool: 'Bash' }), tool(2, { tool: 'Read', path: 'C:\\p\\a.md' }), tool(3, { tool: 'Edit', status: 'error', path: 'C:\\p\\a.cs' }),
          tool(4, { tool: 'Agent' }), tool(5, { tool: 'SendMessage' }), { seq: 6, kind: 'text', title: '', text: 'Ich denke.', detail: '', detailStyle: 'none', output: null, status: 'ok' }];
        detail.open('x');
        detail.update(msg(det({}, list)));
        const glyphOf = (seq, cls) => { const node = one(stepOf(seq), cls); const g = node && one(node, 'wb-icon'); return g ? g.textContent : null; };
        eq([1, 2, 3, 4, 5, 6].map(seq => glyphOf(seq, 'step__kind')), [ICONS.tool, ICONS.text, ICONS.changed, ICONS.send, ICONS.mail, ICONS.message], 'Symbol der Art');
        eq([1, 3, 6].map(seq => glyphOf(seq, 'step__status')), [ICONS.check, ICONS.error, null], 'Status als Symbol, Textschritt ohne');
        eq(one(stepOf(1), 'step__kind').attrs['aria-hidden'], 'true', 'Art-Symbol verborgen');
        eq([1, 2].map(seq => one(stepOf(seq), 'step__arrow').attrs['aria-hidden']), ['true', 'true'], 'Pfeil verborgen');
        eq(glyphOf(1, 'step__arrow'), ICONS.chevronRight, 'zugeklappt: Pfeil nach rechts');
        one(stepOf(1), 'step__head').fire('click');
        eq([glyphOf(1, 'step__arrow'), glyphOf(2, 'step__arrow')], [ICONS.chevronDown, ICONS.chevronRight], 'aufgeklappt: Pfeil nach unten');
        one(stepOf(1), 'step__head').fire('click');
        eq(glyphOf(1, 'step__arrow'), ICONS.chevronRight, 'wieder zugeklappt');
        """);

    [Fact]
    public void Oeffnen_setzt_den_Fokus_auf_Liste_nur_aus_der_Schublade() => Check("""
        detail.open('x');
        eq(document.activeElement === terminal, true, 'ohne focus bleibt der Fokus (das Terminal verliert ihn nie)');
        detail.close();
        detail.open('x', { focus: false });
        eq(document.activeElement === terminal, true, 'focus: false: der Fokus bleibt');
        detail.close();
        detail.open('x', { focus: true });
        eq(document.activeElement === one(root, 'detail__list'), true, 'focus: true: auf „Liste“');
        terminal.focus();
        detail.open('x', { focus: true, tab: 'files' });
        eq(document.activeElement === one(root, 'detail__list'), true, 'derselbe Agent, focus: true: wieder auf „Liste“');
        terminal.focus();
        detail.open('x', { tab: 'messages' });
        eq(document.activeElement === terminal, true, 'derselbe Agent ohne focus: der Fokus bleibt');
        const paneRoot = new FakeElement('section');
        const pane = createAgentDetail(paneRoot, { send: () => {}, layout: 'pane' });
        pane.open('x', { focus: true });
        eq(document.activeElement === terminal, true, 'pane: focus wirkt nicht');
        """);

    [Fact]
    public void Esc_schließt_nur_die_Schublade_und_pane_ohne_Schließen() => Check("""
        detail.open('x');
        root.fire('keydown', { key: 'Escape', ctrlKey: true });
        eq(detail.currentId(), 'x', 'Strg+Esc schließt nicht');
        const ev = root.fire('keydown', { key: 'Escape' });
        eq([detail.currentId(), closed, sent.at(-1), ev.prevented], [null, 1, ['agent-detail', { id: '' }], true], 'Esc schließt');
        const paneRoot = new FakeElement('section');
        const paneSent = [];
        const pane = createAgentDetail(paneRoot, { send: (type, fields) => paneSent.push([type, fields]), layout: 'pane' });
        eq([byClass(paneRoot, 'detail__list').length, byClass(paneRoot, 'detail__close').length], [0, 0], 'kein „Liste“, kein ✕');
        eq([paneRoot.hidden, one(paneRoot, 'detail__message').textContent], [false, 'Links einen Agenten wählen.'], 'anfangs leer');
        pane.open('x');
        paneRoot.fire('keydown', { key: 'Escape' });
        eq([pane.currentId(), paneSent], ['x', [['agent-detail', { id: 'x' }]]], 'Esc wirkt im Aufbau „pane“ (Agentenfenster) nicht');
        // escape(ev): dieselbe Regel für die Seite (Liste, Seitenleiste).
        const key = extra => ({ key: 'Escape', prevented: false, preventDefault() { this.prevented = true; }, ...extra });
        const modified = key({ shiftKey: true });
        eq([pane.escape(modified), modified.prevented, pane.currentId()], [false, false, 'x'], 'mit Zusatztaste nichts');
        const other = key({ key: 'Enter' });
        eq([pane.escape(other), other.prevented], [false, false], 'andere Taste nichts');
        const plainEsc = key();
        eq([pane.escape(plainEsc), plainEsc.prevented, pane.currentId(), paneSent.at(-1)], [true, true, null, ['agent-detail', { id: '' }]],
           'Esc schließt');
        const again = key();
        eq([pane.escape(again), again.prevented], [false, false], 'ohne offene Ansicht nichts');
        pane.open('x');
        pane.close();
        eq([paneRoot.hidden, one(paneRoot, 'detail__message').textContent, paneSent.at(-1)],
          [false, 'Links einen Agenten wählen.', ['agent-detail', { id: '' }]], 'nach close wieder leer');
        """);

    [Fact]
    public void Laufzeit_im_Sekundentakt_und_neuer_Agent_verwirft_den_Zustand() => Check("""
        detail.open('x');
        detail.update(msg(det()));
        const meta = one(root, 'detail__meta');
        eq(meta.textContent.split(' · ')[2], '5:00', 'Laufzeit');
        advance(1000);
        eq(meta.textContent.split(' · ')[2], '5:01', 'im Sekundentakt');
        detail.update(msg(det({ version: 2, state: 'done', finished: T(10, 5, 1) })));
        advance(5000);
        eq([meta.textContent.split(' · ')[2], timers.size], ['5:01', 0], 'fertig: kein Takt');
        one(stepOf(3), 'step__head').fire('click');
        tabOf('terminal').fire('click');
        detail.open('y');
        eq([sent.at(-1), message().textContent, tabOf('terminal').attrs['aria-selected']],
          [['agent-detail', { id: 'y' }], 'Lade …', 'true'], 'neuer Agent lädt, Reiter bleibt');
        detail.update(msg(det({ version: 2 }), 'y'));
        tabOf('history').fire('click');
        eq(byClass(root, 'step__body').length, 0, 'aufgeklappte Schritte verworfen');
        detail.close();
        eq(timers.size, 0, 'kein Takt nach dem Schließen');
        """);

    [Fact]
    public void Ergebnis_und_Protokoll_kopieren() => Check("""
        detail.open('x');
        const d = det();
        detail.update(msg(d));
        button('Ergebnis kopieren').fire('click');
        eq(sent.at(-1), ['clipboard-write', { text: 'Fertig.' }], 'Ergebnis');
        advance(1500);
        button('Protokoll kopieren').fire('click');
        eq(sent.at(-1), ['clipboard-write', { text: transcriptText(d) }], 'Protokoll');
        eq(document.activeElement === terminal, true, 'Fokus unverändert');
        """);

    // Die Liste „Dateien“ der Detailansicht bekommt das
    // Kontextmenü (fileMenu reicht die Ansicht an workfile-list.js); Reiterwechsel und Schließen prüfen das Menü
    // (closeIfDetached: der Reiterwechsel selbst, das Schließen über das Leeren der Liste). Zweite Ansicht mit fileMenu,
    // die erste (oben, ohne fileMenu) bleibt unberührt.
    [Fact]
    public void Dateien_der_Detailansicht_mit_Kontextmenü() => Check("""
        const shows = [];
        const detachedLog = [];
        const fileMenu = { show: (row, place) => { shows.push([row, place]); return true; },
          closeIfDetached: options => detachedLog.push(options === undefined ? 'ohne' : options), contains: () => false };
        const root2 = new FakeElement('section');
        root2.id = 'agent-detail-2';
        root2.hidden = true;
        const sent2 = [];
        const detail2 = createAgentDetail(root2, { send: (type, fields) => sent2.push([type, fields]), layout: 'drawer', fileMenu });
        const tab2 = key => byClass(root2, 'detail__tab').find(t => t.attrs.id === 'agent-detail-2-tab-' + key);
        const bubble = (node, type, fields = {}) => {
          const e = Object.assign({ type, target: node, prevented: false, stopped: false, ctrlKey: false, altKey: false, shiftKey: false,
            metaKey: false, isComposing: false, repeat: false, button: 0, clientX: 0, clientY: 0, code: '', key: '',
            preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, fields);
          for (let n = node; n && !e.stopped; n = n.parentNode) for (const fn of n.listeners[type] ?? []) { if (e.stopped) break; fn(e); }
          return e;
        };
        detail2.open('x');
        const d = det();
        d.files = [wfile('src\\a.cs', 'modified', { added: 2, removed: 1, line: 12 }), wfile('CLAUDE.md', 'read')];
        detail2.update(msg(d));
        tab2('files').fire('click');
        const fp = one(root2, 'detail__panel--files');
        const mainA = one(byClass(fp, 'file-row')[0], 'file-row__main');
        eq([bubble(mainA, 'mousedown', { button: 2 }).prevented, bubble(mainA, 'contextmenu', { clientX: 5, clientY: 6 }).prevented], [true, true],
           'Rechtsklick auf eine Zeile: kein Fokuswechsel, kein Browsermenü');
        eq(shows.length === 1 ? shows[0][0] : shows, { list: 'workfiles', path: 'C:\\p\\src\\a.cs', relPath: 'src\\a.cs', line: 12 },
           'show mit der Zeile des Agenten');
        eq([shows[0][1].anchor === mainA, shows[0][1].via, byClass(fp, 'file-actions').length, openedFiles.length], [true, 'pointer', 0, 0],
           'Anker = Knopf, keine aktive Zeile, nichts geöffnet');
        eq(bubble(byClass(fp, 'files-group__head')[0], 'contextmenu', {}).prevented, true, 'Überschrift: kein Browsermenü');
        eq(shows.length, 1, 'Überschrift: kein show');
        detachedLog.length = 0;
        tab2('history').fire('click');
        eq(detachedLog, ['ohne'], '„Verlauf“: ein closeIfDetached (Anker jetzt verborgen)');
        detachedLog.length = 0;
        detail2.close();
        eq([detachedLog, root2.hidden], [['ohne'], true], 'close(): ein closeIfDetached (die Liste wird geleert)');
        """);

    // vierter Reiter „Nachrichten“ mit den Runden des Agenten –
    // dieselbe Liste wie in der Seitenleiste (message-list.js), Köpfe je Runde, Fuß nur an der laufenden Runde eines nicht
    // finalen Agenten, Runde auch beim Teammate, kein „Zum Agenten“, Host-Daten bewegen den Fokus nicht.
    [Fact]
    public void Reiter_Nachrichten_mit_Runden_und_Köpfen() => Check("""
        const rounds = twoRounds();
        detail.open('x');
        detail.update(msg({ ...det({ version: 2, round: 2 }), rounds }));
        eq(tabWords(), ['Verlauf', 'Ausgabe', 'Dateien', 'Nachrichten (3)'],
          'vierter Reiter (S2) mit der Zahl der Einträge (Plan Stufe 3a, P4)');
        const tab = tabOf('messages');
        eq([tab.attrs.role, tab.attrs['aria-controls'], tab.attrs['aria-selected'], tab.attrs.tabindex, panel('messages').hidden],
          ['tab', 'agent-detail-panel-messages', 'false', '-1', true], 'Reiter mit Kennungen (D1), Panel verborgen');
        tabOf('messages').fire('click');
        const box = panel('messages');
        eq([box.hidden, box.attrs.role, box.attrs.id, box.attrs['aria-labelledby'], box.attrs.tabindex],
          [false, 'tabpanel', 'agent-detail-panel-messages', 'agent-detail-tab-messages', '0'], 'Reiter sichtbar');
        eq(byClass(box, 'msg-group').map(g => g.dataset.section), ['r1', 'r2'], 'je Runde ein Abschnitt r‹n› (L-C14)');
        eq(byClass(box, 'msg-group__head').map(h => h.textContent), ['Runde 1 · 10:00–10:01', 'Runde 2 · seit 10:02'], 'Rundenköpfe (N7)');
        eq(byClass(box, 'msg-row').map(r => r.dataset.id), ['b1', 'r1', 'f1'], 'neueste unten');
        eq(byClass(box, 'msg-group__footer').filter(f => !f.hidden).map(f => [f.parentNode.dataset.section, f.textContent]),
          [['r2', 'Abschluss: läuft …']], 'nur am Ende der laufenden Runde');
        eq(plainWords(one(byClass(box, 'msg-row')[2], 'msg-row__status').textContent), 'angekommen · Runde 2 läuft', 'gleiche Zeile wie in der Seitenleiste');
        eq([byClass(box, 'msg-agent').length, byClass(box, 'msg-workflow').length, document.activeElement === terminal], [0, 0, true],
          'kein „Zum Agenten“, Fokus bleibt');
        detail.update(msg({ ...det({ version: 3, round: 2, kind: 'teammate' }), rounds }));
        eq(plainWords(one(byClass(box, 'msg-row')[2], 'msg-row__status').textContent), 'angekommen · Runde 2 läuft', 'beim Teammate auch mit Runde (H7)');
        detail.update(msg({ ...det({ version: 4, round: 2, state: 'done', finished: T(10, 3, 0) }), rounds }));
        eq(byClass(box, 'msg-group__footer').filter(f => !f.hidden).length, 0, 'Agent fertig: kein „Abschluss: läuft …“ (K3)');
        detail.update(msg({ ...det({ version: 5, round: 1 }), rounds }));
        eq(byClass(box, 'msg-group__footer').filter(f => !f.hidden).length, 0, 'Runde über summary.round: kein Fuß (K3)');
        eq(document.activeElement === terminal, true, 'Fokus bleibt bei neuen Versionen');
        """);

    // „Zum Agenten“ (main.js) öffnet den Reiter „Nachrichten“ am Eintrag – Reiter sofort, Eintrag nach den
    // Daten aufgeklappt, markiert und in die Mitte gerollt; derselbe Agent ohne neue Anfrage.
    [Fact]
    public void Zum_Eintrag_öffnen() => Check(RowLayout + """
        const rounds = twoRounds();
        detail.open('x', { tab: 'messages', entryId: 'r1' });
        eq([sent, tabOf('messages').attrs['aria-selected'], tabOf('messages').attrs.tabindex, scrolled, centered()],
          [[['agent-detail', { id: 'x' }]], 'true', '0', [], null], 'Reiter schon vor den Daten gewählt');
        detail.update(msg({ ...det({ version: 2, round: 2 }), rounds }));
        const rowOf = id => byClass(panel('messages'), 'msg-row').find(r => r.dataset.id === id);
        const row = rowOf('r1');
        eq([panel('messages').hidden, one(row, 'msg-row__main').attrs['aria-expanded'], row.dataset.target, centered(), scrolled],
          [false, 'true', 'true', 'r1', []], 'aufgeklappt, markiert und in die Mitte gerollt (nur der Reiter, kein scrollIntoView)');
        eq(document.activeElement === terminal, true, 'kein Fokuswechsel');
        box.scrollTop = 5;                            // der Owner rollt weg
        detail.update(msg({ ...det({ version: 3, round: 2 }), rounds }));
        eq(box.scrollTop, 5, 'gezeigt: nicht bei jeder Version wieder');
        tabOf('history').fire('click');
        detail.open('x', { tab: 'messages', entryId: 'f1' });
        eq([sent.filter(s => s[0] === 'agent-detail').length, tabOf('messages').attrs['aria-selected'], centered()],
          [1, 'true', 'f1'], 'gleicher Agent: keine neue Anfrage, Reiter gewechselt, Eintrag sofort gezeigt');
        eq([byClass(panel('messages'), 'msg-row').filter(r => r.dataset.target === 'true').map(r => r.dataset.id),
          document.activeElement === terminal], [['f1'], true], 'Markierung wandert, Fokus bleibt');
        box.scrollTop = 5;
        detail.open('x');
        eq([tabOf('messages').attrs['aria-selected'], box.scrollTop], ['true', 5], 'ohne Optionen bleibt der Reiter, nichts gezeigt');
        tabOf('history').fire('click');
        detail.open('x', { entryId: 'b1', tab: 'gibt-es-nicht' });
        eq([tabOf('history').attrs['aria-selected'], centered()], ['true', null], 'ohne gültigen Reiter: der Eintrag wartet');
        tabOf('messages').fire('click');
        eq(centered(), 'b1', 'beim Wechsel auf „Nachrichten“ gezeigt');
        detail.open('y', { tab: 'messages', entryId: 'f1' });
        eq([sent.at(-1), message().textContent, tabOf('messages').attrs['aria-selected']], [['agent-detail', { id: 'y' }], 'Lade …', 'true'],
          'anderer Agent lädt auf „Nachrichten“');
        detail.update(msg({ ...det({ version: 1, round: 2 }), rounds }, 'y'));
        eq([centered(), rowOf('f1').dataset.target, scrolled], ['f1', 'true', []], 'nach den Daten des neuen Agenten gezeigt');
        eq(document.activeElement === terminal, true, 'Fokus bleibt im Terminal');
        """);

    // Zeilen zugeklappt außer dem Auftrag der ersten Runde, der wie AUFTRAG im Verlauf ab 21
    // Zeilen gekürzt aufklappt; open wirkt nur beim ersten Sehen, ein anderer Agent beginnt neu (reset).
    [Fact]
    public void Auftrag_der_ersten_Runde_aufgeklappt_und_ab_21_Zeilen_gekürzt() => Check("""
        const lines = n => Array.from({ length: n }, (_, i) => 'Zeile ' + (i + 1)).join('\n');
        const withBrief = n => { const r = twoRounds(); r[0].items[0] = { ...r[0].items[0], text: lines(n) }; return r; };
        detail.open('x', { tab: 'messages' });
        detail.update(msg({ ...det({ version: 2, round: 2 }), rounds: withBrief(25) }));
        const box = panel('messages');
        const rowOf = id => byClass(box, 'msg-row').find(r => r.dataset.id === id);
        const expanded = () => byClass(box, 'msg-row').map(r => [r.dataset.id, one(r, 'msg-row__main').attrs['aria-expanded']]);
        eq(expanded(), [['b1', 'true'], ['r1', 'false'], ['f1', 'false']], 'nur der Auftrag der ersten Runde offen (N7)');
        const first = rowOf('b1');
        const text = one(first, 'msg-row__text');
        const more = one(first, 'msg-row__more');
        eq([text.textContent.split('\n').length, more.hidden, more.textContent, more.attrs['aria-expanded']],
          [8, false, 'Ganzen Auftrag zeigen (25 Zeilen)', 'false'], 'ab 21 Zeilen gekürzt auf 8');
        more.fire('click');
        eq([text.textContent.split('\n').length, more.textContent, more.attrs['aria-expanded']], [25, 'Auftrag einklappen', 'true'], 'ganzer Auftrag');
        eq([byClass(rowOf('r1'), 'msg-row__body').length, byClass(rowOf('f1'), 'msg-row__body').length], [0, 0], 'übrige ohne Körper');
        one(first, 'msg-row__main').fire('click');
        detail.update(msg({ ...det({ version: 3, round: 2 }), rounds: withBrief(25) }));
        eq(expanded()[0], ['b1', 'false'], 'vom Nutzer zugeklappt: bleibt bei neuer Version zu');
        detail.open('y');
        detail.update(msg({ ...det({ version: 1, round: 2 }), rounds: withBrief(20) }, 'y'));
        eq([expanded(), rowOf('b1') === first], [[['b1', 'true'], ['r1', 'false'], ['f1', 'false']], false],
          'anderer Agent: neue Zeilen, der erste Auftrag wieder offen (reset)');
        eq([one(rowOf('b1'), 'msg-row__text').textContent.split('\n').length, one(rowOf('b1'), 'msg-row__more').hidden], [20, true],
          '20 Zeilen: ganz, ohne Knopf');
        """);

    [Fact]
    public void Leertext_ohne_Nachrichten() => Check("""
        detail.open('x', { tab: 'messages' });
        detail.update(msg(det({ version: 2 })));
        const box = panel('messages');
        const empty = one(box, 'msg-empty');
        eq([box.hidden, empty.hidden, empty.textContent, byClass(box, 'msg-group').length],
          [false, false, 'Dieser Agent hat noch keine Nachrichten.', 0], 'ohne Feld rounds: Leertext (N7)');
        detail.update(msg({ ...det({ version: 3 }), rounds: [] }));
        eq([empty.hidden, empty.textContent, byClass(box, 'msg-group__head').length], [false, 'Dieser Agent hat noch keine Nachrichten.', 0],
          'keine Runden: Leertext, keine Köpfe');
        detail.update(msg({ ...det({ version: 4, round: 2 }), rounds: twoRounds() }));
        eq([empty.hidden, byClass(box, 'msg-row').length], [true, 3], 'mit Einträgen kein Leertext');
        detail.update(msg({ ...det({ version: 5 }), rounds: null }));
        eq([empty.hidden, byClass(box, 'msg-row').length], [false, 0], 'rounds null: wieder leer');
        """);

    // neue Runden gleichen die Zeilen ab (Knoten und Aufklappzustand bleiben), der
    // Reiter folgt nur, wenn er ganz unten stand; ein Eintrag aus open, den es noch nicht gibt, wird gezeigt, sobald er
    // kommt, close() vergisst ihn.
    [Fact]
    public void Neue_Runden_behalten_Aufklappzustand_und_folgen_nur_unten() => Check("""
        const third = (version, extra = []) => {
          const next = twoRounds();
          next[1] = { ...next[1], ended: L(10, 3) };
          next.push({ number: 3, started: L(10, 4), ended: null,
            items: [item('f2', 'follow-up', L(10, 4), { round: 3, delivery: 'sent', roundState: 'running' }), ...extra] });
          return msg({ ...det({ version, round: 3 }), rounds: next });
        };
        const team = (id, m) => item(id, 'team', L(10, m), { from: party('x', 'Explore'), to: party('a-wid', 'widerleger', 'green') });
        detail.open('x', { tab: 'messages' });
        detail.update(msg({ ...det({ version: 2, round: 2 }), rounds: twoRounds() }));
        const box = panel('messages');
        const rowOf = id => byClass(box, 'msg-row').find(r => r.dataset.id === id);
        const r1Row = rowOf('r1');
        one(r1Row, 'msg-row__main').fire('click');
        eq(one(r1Row, 'msg-row__main').attrs['aria-expanded'], 'true', 'r1 aufgeklappt');
        detail.update(third(3));
        eq([rowOf('r1') === r1Row, one(r1Row, 'msg-row__main').attrs['aria-expanded'], byClass(box, 'msg-row').map(r => r.dataset.id)],
          [true, 'true', ['b1', 'r1', 'f1', 'f2']], 'neue Runde: Knoten und Aufklappzustand bleiben');
        eq([byClass(box, 'msg-group__head').map(h => h.textContent),
            byClass(box, 'msg-group__footer').filter(f => !f.hidden).map(f => f.parentNode.dataset.section)],
          [['Runde 1 · 10:00–10:01', 'Runde 2 · 10:02–10:03', 'Runde 3 · seit 10:04'], ['r3']], 'Kopf beendet, Fuß wandert zur laufenden Runde');
        box.scrollHeight = 500; box.clientHeight = 100; box.scrollTop = 400;
        detail.update(third(4, [team('t1', 5)]));
        eq(box.scrollTop, 500, 'ganz unten: folgt ans Ende');
        box.scrollTop = 0;
        detail.update(third(5, [team('t1', 5), team('t2', 6)]));
        eq(box.scrollTop, 0, 'hochgerollt: bleibt stehen');
        // Fix FB-4b: Schein-Maße wie RowLayout, im Inhalt von 500 px: t3 bei 300, t4 bei 350 (20 px hoch); in die Mitte
        // gerollt heißt scrollTop = y − 40 (nur der Reiter rollt).
        const ROW_Y = { t3: 300, t4: 350 };
        FakeElement.prototype.getBoundingClientRect = function () {
          if (this === box) return { left: 0, top: 0, right: 400, bottom: 100, width: 400, height: 100 };
          const y = box.contains(this) ? ROW_Y[this.dataset.id] : undefined;
          if (y === undefined) return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 };
          return { left: 0, top: y - box.scrollTop, right: 400, bottom: y + 20 - box.scrollTop, width: 400, height: 20 };
        };
        detail.open('x', { tab: 'messages', entryId: 't3' });
        eq([scrolled, box.scrollTop, sent.filter(s => s[0] === 'agent-detail').length], [[], 0, 1],
          'Eintrag noch unbekannt: nichts gezeigt, keine Anfrage');
        detail.update(third(6, [team('t1', 5), team('t2', 6), team('t3', 7)]));
        eq([box.scrollTop, scrolled, rowOf('t3').dataset.target, one(rowOf('t3'), 'msg-row__main').attrs['aria-expanded']],
          [260, [], 'true', 'true'], 'gezeigt, sobald er mit einer späteren Version kommt');
        detail.open('x', { entryId: 't4' });
        detail.close();
        detail.open('x', { tab: 'messages' });
        detail.update(third(7, [team('t1', 5), team('t2', 6), team('t3', 7), team('t4', 8)]));
        eq([box.scrollTop, scrolled, byClass(box, 'msg-row').filter(r => r.dataset.target === 'true').length, document.activeElement === terminal],
          [500, [], 0, true], 'close() vergisst den Eintrag (und die Markierung): wieder unten wie beim ersten Zeigen, t4 nicht in der Mitte');
        """);

    // Höchstens 200 Zeilen auch im verborgenen Reiter: Hat er „Ende“ gemerkt, folgt seine Liste den
    // neuesten Zeilen (sonst bliebe ihr Anfang stehen und das Fenster wüchse mit jeder Version); ein Reiter, den der
    // Nutzer weiter oben verlassen hat, behält seinen Anfang.
    [Fact]
    public void Verborgen_bleibt_das_Fenster_bei_den_neuesten_Zeilen() => Check("""
        const lots = (version, n) => msg({ ...det({ version, round: 1 }), rounds: [{ number: 1, started: L(10, 0), ended: null,
          items: Array.from({ length: n }, (_, i) => item('e' + i, 'team', L(10, 0))) }] });
        const rows = () => byClass(panel('messages'), 'msg-row');
        detail.open('x');
        detail.update(lots(2, 450));
        eq([rows().length, rows()[0].dataset.id], [200, 'e250'], 'verborgen, „Ende“ (Anfang): die letzten 200');
        detail.update(lots(3, 700));
        eq([rows().length, rows()[0].dataset.id], [200, 'e500'], 'neue Version: weiter die letzten 200');
        tabOf('messages').fire('click');
        const box = panel('messages');
        box.scrollHeight = 4000; box.clientHeight = 400; box.scrollTop = 1000;
        tabOf('history').fire('click');
        detail.update(lots(4, 900));
        eq([rows().length, rows()[0].dataset.id], [400, 'e500'], 'oben verlassen: der Anfang bleibt stehen');
        """);

    // Der Aufbau „pane“ (Agentenfenster) ohne Option onOpenAgent (die Agentenseite übergibt sie, dieser Test prüft den
    // Aufbau ohne sie): dieselbe Liste ohne „Zum Agenten“ und ohne „Liste“, Kopieren über den Host.
    [Fact]
    public void Aufbau_pane_ohne_onOpenAgent_ohne_Zum_Agenten() => Check("""
        const wfRoot = new FakeElement('section');
        wfRoot.id = 'wf-detail';
        const wfSent = [];
        const pane = createAgentDetail(wfRoot, { send: (type, fields) => wfSent.push([type, fields]), layout: 'pane' });
        const wfTab = key => byClass(wfRoot, 'detail__tab').find(t => t.attrs.id === 'wf-detail-tab-' + key);
        pane.open('x');
        const rounds = [{ number: 1, started: L(10, 0), ended: L(10, 1), items: [
          item('b1', 'briefing', L(10, 0), { from: party('wf:r1', 'review-branch') }),
          item('r1', 'result', L(10, 1), { from: party('x', 'Explore'), to: party('wf:r1', 'review-branch') })] }];
        pane.update(msg({ ...det({ version: 2, round: 1, kind: 'workflow-agent', state: 'done', finished: T(10, 1, 0) }), rounds }));
        eq([byClass(wfRoot, 'detail__list').length, plainWords(wfTab('messages').textContent), wfTab('messages').attrs['aria-controls']],
          [0, 'Nachrichten (2)', 'wf-detail-panel-messages'], 'kein „Liste“, vierter Reiter mit den Kennungen des Aufbaus „pane“ (D1) und Zahl (P4)');
        wfTab('messages').fire('click');
        const box = one(wfRoot, 'detail__panel--messages');
        eq([box.hidden, byClass(box, 'msg-group__head').map(h => h.textContent), byClass(box, 'msg-group__footer').filter(f => !f.hidden).length],
          [false, ['Runde 1 · 10:00–10:01'], 0], 'eine Runde, fertig ohne Fuß');
        eq(byClass(box, 'msg-row').map(r => one(r, 'msg-row__parties').textContent),
          ['Workflow review-branch → Explore', 'Explore → Workflow review-branch'], 'Partei des Laufs (L-C8)');
        const result = byClass(box, 'msg-row')[1];
        one(result, 'msg-row__main').fire('click');
        one(result, 'msg-copy').fire('click');
        eq(wfSent.at(-1), ['clipboard-write', { text: 'T r1' }], 'Kopieren über den Host');
        eq([byClass(box, 'msg-agent').length, byClass(box, 'msg-workflow').length], [0, 0], 'kein „Zum Agenten“, kein „Im Agentenfenster zeigen“');
        """);

    [Fact]
    public void Pfeiltasten_über_vier_Reiter() => Check("""
        detail.open('x');
        detail.update(msg({ ...det({ version: 2, round: 2 }), rounds: twoRounds() }));
        const tl = one(root, 'detail__tabs');
        tabOf('history').focus();
        const left = tl.fire('keydown', { key: 'ArrowLeft' });
        eq([tabOf('messages').attrs['aria-selected'], tabOf('messages').attrs.tabindex, document.activeElement === tabOf('messages'), left.prevented,
            panel('messages').hidden, panel('history').hidden], ['true', '0', true, true, false, true], 'Pfeil links von „Verlauf“: rundum zu „Nachrichten“');
        tl.fire('keydown', { key: 'Home' });
        eq([tabOf('history').attrs['aria-selected'], document.activeElement === tabOf('history')], ['true', true], 'Pos1: „Verlauf“');
        tl.fire('keydown', { key: 'End' });
        eq([tabOf('messages').attrs['aria-selected'], document.activeElement === tabOf('messages')], ['true', true], 'Ende: „Nachrichten“');
        tl.fire('keydown', { key: 'ArrowRight' });
        eq([tabOf('history').attrs['aria-selected'], document.activeElement === tabOf('history')], ['true', true],
          'Pfeil rechts von „Nachrichten“: rundum zu „Verlauf“');
        tl.fire('keydown', { key: 'ArrowLeft', altKey: true });
        eq(tabOf('history').attrs['aria-selected'], 'true', 'mit Alt nichts');
        """);

    // Runden ohne Einträge stehen mit Kopf und – laufend – mit „Abschluss: läuft …“; der Leertext entfällt, sobald eine Runde steht.
    // Bekommt die leere Runde danach Einträge, bleiben Fokus, Aufklappzustand und der Abschnitt.
    [Fact]
    public void Leere_Runden_mit_Kopf_und_Fuß() => Check("""
        detail.open('x', { tab: 'messages' });
        const roundOne = () => twoRounds()[0];
        detail.update(msg({ ...det({ version: 2, round: 2 }), rounds: [roundOne(), { number: 2, started: L(10, 2), ended: null, items: [] }] }));
        const box = panel('messages');
        const groups = () => byClass(box, 'msg-group').map(g => [g.dataset.section, one(g, 'msg-group__head').textContent,
          one(g, 'msg-group__footer').hidden ? '' : one(g, 'msg-group__footer').textContent, byClass(g, 'msg-row').map(r => r.dataset.id)]);
        const rowOf = id => byClass(box, 'msg-row').find(r => r.dataset.id === id);
        eq([groups(), one(box, 'msg-empty').hidden],
          [[['r1', 'Runde 1 · 10:00–10:01', '', ['b1', 'r1']], ['r2', 'Runde 2 · seit 10:02', 'Abschluss: läuft …', []]], true],
          'laufende leere Runde 2 nach Runde 1: Kopf „seit …“ und Fuß');
        const r2Node = byClass(box, 'msg-group')[1];
        one(rowOf('r1'), 'msg-row__main').fire('click');
        one(rowOf('r1'), 'msg-row__main').focus();
        detail.update(msg({ ...det({ version: 3, round: 2 }), rounds: twoRounds() }));
        eq([groups(), byClass(box, 'msg-group')[1] === r2Node,
          byClass(box, 'msg-row').map(r => [r.dataset.id, one(r, 'msg-row__main').attrs['aria-expanded']]),
          document.activeElement === one(rowOf('r1'), 'msg-row__main')],
          [[['r1', 'Runde 1 · 10:00–10:01', '', ['b1', 'r1']], ['r2', 'Runde 2 · seit 10:02', 'Abschluss: läuft …', ['f1']]], true,
            [['b1', 'true'], ['r1', 'true'], ['f1', 'false']], true],
          'leere Runde bekommt Einträge: derselbe Abschnitt, Aufklappzustand und Fokus bleiben');
        detail.open('y');
        detail.update(msg({ ...det({ version: 1, round: 2 }), rounds: [{ number: 1, started: L(10, 0), ended: L(10, 1), items: [] },
          { number: 2, started: L(10, 2), ended: null, items: [] }] }, 'y'));
        eq([groups(), one(box, 'msg-empty').hidden],
          [[['r1', 'Runde 1 · 10:00–10:01', '', []], ['r2', 'Runde 2 · seit 10:02', 'Abschluss: läuft …', []]], true],
          'nur leere Runden: Köpfe (beendet „‹von›–‹bis›“) statt Leertext');
        detail.update(msg({ ...det({ version: 2 }), rounds: [] }, 'y'));
        eq([groups(), one(box, 'msg-empty').hidden, one(box, 'msg-empty').textContent], [[], false, 'Dieser Agent hat noch keine Nachrichten.'],
          'keine Runde: Leertext');
        """);

    // Die Reiter brechen nicht um und kürzen in einer schmalen Schublade; der volle Text steht als
    // Tooltip an allen vier, bei „Dateien (n)“ mitlaufend.
    [Fact]
    public void Reiter_mit_vollem_Text_als_Tooltip() => Check("""
        const titles = () => byClass(root, 'detail__tab').map(t => [plainWords(t.textContent), t.attrs.title ?? null]);
        eq(titles(), [['Verlauf', 'Verlauf'], ['Ausgabe', 'Ausgabe wie im Terminal'], ['Dateien', 'Dateien'], ['Nachrichten', 'Nachrichten']], 'beim Bau');
        detail.open('x');
        const d = det({ version: 2 });
        d.files = [wfile('src\\a.cs', 'modified', { added: 1, removed: 1, line: 12 }), wfile('CLAUDE.md', 'read')];
        detail.update(msg(d));
        eq(titles()[2], ['Dateien (2)', 'Dateien (2)'], '„Dateien (n)“ mit Zahl auch im Tooltip');
        detail.update(msg({ ...det({ version: 3 }), files: [] }));
        eq(titles()[2], ['Dateien', 'Dateien'], 'ohne Workfiles');
        detail.update(msg({ ...d, summary: sum({ version: 4 }) }));
        detail.open('y');
        eq(titles(), [['Verlauf', 'Verlauf'], ['Ausgabe', 'Ausgabe wie im Terminal'], ['Dateien', 'Dateien'], ['Nachrichten', 'Nachrichten']],
          'anderer Agent: zurück auf „Dateien“');
        """);

    // ---------- Agentenfenster (Aufbau „pane“ mit der Option agents) ----------

    // Die Seite antwortet aus ihrem Snapshot: startedBy liest origin, spawned liest states – bei jedem Aufruf neu.
    // Aufrufe in startedCalls ([id, version] der summary) bzw. spawnedCalls, onOpenAgent in opened.
    private const string AgentsPane = """
        let origin = { text: 'Hauptsitzung', agentId: null };
        const states = { b: { state: 'running', title: 'Explore · TODO-Suche' } };
        const startedCalls = [];
        const spawnedCalls = [];
        const opened = [];
        const awRoot = new FakeElement('section');
        awRoot.id = 'aw-detail';
        const awSent = [];
        const aw = createAgentDetail(awRoot, { send: (type, fields) => awSent.push([type, fields]), layout: 'pane', agents: {
          startedBy: s => { startedCalls.push([s.id, s.version]); return origin; },
          spawned: id => { spawnedCalls.push(id); return states[id] ?? null; },
          onOpenAgent: id => opened.push(id),
        } });
        const awStep = seq => byClass(awRoot, 'step').find(s => s.dataset.seq === String(seq));
        const originOf = () => one(awRoot, 'detail__origin');
        const agentStep = (seq, extra = {}) => tool(seq, { tool: 'Agent', text: 'Explore „TODO-Suche“', detail: 'Finde TODOs',
          detailStyle: 'content', output: null, status: 'pending', spawnedId: 'b', ...extra });
        const enter = (node, repeat = false) => node.fire('keydown', { type: 'keydown', key: 'Enter', repeat });
        const lastClass = node => node.className.split(' ').at(-1);

        """;

    // „gestartet von ‹…›“ als eigene Zeile unter dem Titel; die Hauptsitzung ist kein Agent → Text ohne Knopf.
    [Fact]
    public void Gestartet_von_Hauptsitzung_ohne_Link() => Check(AgentsPane + """
        aw.open('x');
        aw.update(msg(det()));
        const o = originOf();
        eq([o.hidden, o.textContent, walk(o, n => n.tagName === 'BUTTON').length], [false, 'gestartet von Hauptsitzung', 0],
          'Zeile „gestartet von“ ohne Knopf');
        eq(one(awRoot, 'detail__head').childNodes.map(n => n.className), ['detail__top', 'detail__name', 'detail__origin', 'detail__meta', 'detail__tabs'],
          'eigene Zeile unter dem Titel');
        eq(startedCalls, [['x', 1]], 'startedBy mit der summary des Agenten');
        origin = { text: '<b>Workflow review</b>', agentId: null };
        aw.refreshAgents();
        eq(o.textContent, 'gestartet von <b>Workflow review</b>', 'Text aus Claudes Daten bleibt Text');
        origin = null;
        aw.refreshAgents();
        eq(o.hidden, true, 'ohne Antwort keine Zeile');
        origin = { text: 'Hauptsitzung', agentId: null };
        aw.update(msg(det({ version: 2 })));
        eq([o.hidden, o.textContent, startedCalls.length], [false, 'gestartet von Hauptsitzung', 4], 'neue Version fragt neu');
        aw.open('y');
        eq(o.hidden, true, 'Lade …: keine Zeile');
        eq(document.activeElement === terminal, true, 'Fokus bleibt');
        """);

    // Der Aufrufer kann nach dem Kind bekannt werden – refreshAgents zeichnet die Zeile neu.
    [Fact]
    public void Gestartet_von_Agent_führt_zu_ihm() => Check(AgentsPane + """
        origin = null;
        aw.open('x');
        aw.update(msg(det()));
        eq(originOf().hidden, true, 'Aufrufer noch unbekannt');
        origin = { text: 'alpha', agentId: 'a1' };
        aw.refreshAgents();
        const o = originOf();
        const link = one(o, 'detail__origin-link');
        eq([o.hidden, o.textContent, link.tagName, link.attrs.type, link.className, link.textContent, link.attrs.title],
          [false, 'gestartet von alpha', 'BUTTON', 'button', 'detail-link detail__origin-link', 'alpha', 'Zur Kachel von alpha'],
          'Aufrufer kommt später: Link-Knopf');
        link.fire('click', { type: 'click', detail: 1 });
        eq(opened, ['a1'], 'Klick führt zum Aufrufer');
        const down = enter(link);
        enter(link, true);
        enter(link, true);
        eq([opened, down.prevented], [['a1', 'a1'], true], 'gehaltene Eingabetaste öffnet nur einmal');
        origin = { text: 'beta', agentId: 'a2' };
        aw.refreshAgents();
        eq([one(o, 'detail__origin-link') === link, link.textContent], [true, 'beta'], 'derselbe Knopf, neuer Name');
        link.fire('click', { type: 'click', detail: 1 });
        eq(opened.at(-1), 'a2', 'der Knopf liest die Kennung beim Betätigen');
        origin = { text: 'a9f3', agentId: null };
        aw.refreshAgents();
        eq([o.textContent, byClass(o, 'detail__origin-link').length], ['gestartet von a9f3', 0], 'Aufrufer nicht mehr bekannt: Text ohne Knopf');
        eq(document.activeElement === terminal, true, 'Fokus bleibt');
        """);

    // Der Zustand des gestarteten Agenten steht im Kopf-Knopf des Schritts, getrennt vom Status des
    // Werkzeugs; „Zum Agenten“ ist ein eigener Knopf daneben. Ein später bekanntes spawnedId zeichnet neu.
    [Fact]
    public void Agent_Schritt_trägt_Zustand_und_führt_zur_Kachel() => Check(AgentsPane + """
        const plan = spawnedId => tool(7, { tool: 'Agent', text: 'Plan „Entwurf“', status: 'ok', spawnedId });
        aw.open('x');
        aw.update(msg(det({}, [...entries(), agentStep(6), plan(null)])));
        const step = awStep(6);
        const head = one(step, 'step__head');
        const state = one(step, 'step__agent');
        eq([state.parentNode === head, state.className, state.attrs.title], [true, 'step__agent state-running', 'Explore · TODO-Suche: läuft'],
          'Zustand des gestarteten Agenten im Kopf des Schritts');
        eq([one(one(state, 'step__agent-symbol'), 'wb-icon').textContent, one(state, 'step__agent-symbol').attrs['aria-hidden'],
            one(state, 'step__agent-label').textContent], [ICONS.running, 'true', 'läuft'], 'Symbol (aria-hidden) und Text');
        eq(head.childNodes.map(n => n.className),
          ['step__arrow', 'step__kind', 'step__tool', 'step__text', 'step__agent state-running', 'step__status state-running', 'visually-hidden'],
          'getrennt vom Status des Werkzeugs');
        eq([one(one(step, 'step__status'), 'wb-icon').textContent, one(step, 'step__tool').textContent, one(one(step, 'step__kind'), 'wb-icon').textContent],
          [ICONS.running, 'Agent', ICONS.send], 'Werkzeug läuft noch, Art „Agent“');
        const go = one(step, 'step__agent-open');
        eq([go.tagName, go.attrs.type, go.textContent, go.parentNode === step, step.childNodes.indexOf(go),
            walk(head, n => n.tagName === 'BUTTON').length, go.attrs.title],
          ['BUTTON', 'button', 'Zum Agenten', true, 1, 0, 'Zur Kachel von Explore · TODO-Suche'], 'eigener Knopf neben dem Kopf, nicht darin');
        go.fire('click', { type: 'click', detail: 1 });
        eq([opened, head.attrs['aria-expanded']], [['b'], 'false'], 'Klick führt zum Agenten und klappt nicht auf');
        enter(go);
        enter(go, true);
        eq(opened, ['b', 'b'], 'gehaltene Eingabetaste nur einmal');
        head.fire('click');
        eq(step.childNodes.map(lastClass), ['step__head', 'step__agent-open', 'step__body'], 'aufgeklappt: Körper unter Kopf und Knopf');
        eq([byClass(awRoot, 'step__agent').length, byClass(awRoot, 'step__agent-open').length, byClass(awStep(7), 'step__agent').length],
          [1, 1, 0], 'nur der Schritt mit gestartetem Agenten');
        one(awStep(7), 'step__head').fire('click');
        aw.update(msg(det({ version: 2 }, [...entries(), agentStep(6), plan('c')])));
        eq([byClass(awStep(7), 'step__agent').length, byClass(awStep(7), 'step__agent-open').length, spawnedCalls.includes('c')],
          [0, 0, true], 'spawnedId kommt später, Agent unbekannt (spawned → null): weder Zustand noch Knopf');
        states.c = { state: 'waiting', title: '' };
        aw.refreshAgents();
        const seven = awStep(7);
        eq([plainWords(one(seven, 'step__agent').textContent), one(seven, 'step__agent').attrs.title, one(seven, 'step__agent-open').attrs.title,
            seven.childNodes.map(lastClass)],
          ['wartet', 'wartet', 'Zur Kachel des Agenten', ['step__head', 'step__agent-open', 'step__body']],
          'jetzt bekannt: Zustand und Knopf, der Knopf vor dem offenen Körper');
        one(seven, 'step__agent-open').fire('click', { type: 'click', detail: 1 });
        eq(opened.at(-1), 'c', 'zum Agenten c');
        delete states.c;
        aw.refreshAgents();
        eq([byClass(seven, 'step__agent').length, byClass(seven, 'step__agent-open').length, seven.childNodes.map(lastClass)],
          [0, 0, ['step__head', 'step__body']], 'wieder unbekannt: beides weg');
        eq(document.activeElement === terminal, true, 'Fokus bleibt');
        """);

    // Eine gleiche summary.version zeichnet nichts; den Zustand eines anderen Agenten bringt refreshAgents – und
    // nur ihn (dieselben Knoten, keine Verschiebung, Texte der übrigen Schritte und des Kopfs unberührt).
    [Fact]
    public void refreshAgents_zeichnet_nur_den_Zustand() => Check(AgentsPane + """
        aw.refreshAgents();
        eq([startedCalls.length, spawnedCalls.length], [0, 0], 'ohne Daten: nichts');
        aw.open('x');
        aw.update(msg(det({}, [...entries(), agentStep(6)])));
        const step = awStep(6);
        const state = one(step, 'step__agent');
        const go = one(step, 'step__agent-open');
        const label = one(state, 'step__agent-label');
        const textOf = node => node.childNodes[0];
        const kept = () => [textOf(one(awRoot, 'detail__name')), textOf(one(awRoot, 'detail__meta-text')), textOf(one(awRoot, 'detail__state')),
          textOf(one(awRoot, 'detail__origin-name')), textOf(one(awStep(3), 'step__text')), textOf(one(awStep(4), 'step__status')),
          textOf(one(step, 'step__text')), textOf(one(step, 'step__status'))];
        const before = kept();
        const movesBefore = moves;
        startedCalls.length = 0;
        spawnedCalls.length = 0;
        aw.update(msg(det({}, [...entries(), agentStep(6)])));
        eq([spawnedCalls, startedCalls], [[], []], 'gleiche Version: update zeichnet nichts');
        states.b = { state: 'done', title: 'Explore · TODO-Suche' };
        aw.refreshAgents();
        eq([one(one(state, 'step__agent-symbol'), 'wb-icon').textContent + ' ' + label.textContent, state.className, state.attrs.title],
          [ICONS.done + ' fertig', 'step__agent state-done', 'Explore · TODO-Suche: fertig'], 'Schritt zeigt den neuen Zustand');
        eq([one(step, 'step__agent') === state, one(step, 'step__agent-open') === go], [true, true], 'dieselben Knoten');
        eq([kept().every((n, i) => n === before[i]), moves - movesBefore, spawnedCalls, startedCalls.length], [true, 0, ['b'], 1],
          'sonst nichts neu geschrieben oder verschoben');
        eq(document.activeElement === terminal, true, 'Fokus bleibt');
        """);

    // Schublade des Hauptfensters ohne Option agents: kein „gestartet von“, kein Zustand und kein „Zum Agenten“ am
    // Agent-Schritt, Kopf und Schritt wie bisher; refreshAgents ist wirkungslos.
    [Fact]
    public void Ohne_Option_wie_bisher() => Check("""
        detail.open('x');
        detail.update(msg(det({ callerId: 'a1' }, [...entries(),
          tool(6, { tool: 'Agent', text: 'Explore „TODO-Suche“', status: 'pending', spawnedId: 'b' })])));
        eq(one(root, 'detail__head').childNodes.map(n => n.className), ['detail__top', 'detail__name', 'detail__meta', 'detail__tabs'], 'Kopf wie bisher');
        eq([byClass(root, 'detail__origin').length, byClass(root, 'step__agent').length, byClass(root, 'step__agent-open').length,
            !!button('Zum Agenten')], [0, 0, 0, false], 'kein „gestartet von“, kein Zustand, kein „Zum Agenten“');
        eq(one(stepOf(6), 'step__head').childNodes.map(n => n.className),
          ['step__arrow', 'step__kind', 'step__tool', 'step__text', 'step__status state-running', 'visually-hidden'], 'Kopf des Schritts wie bisher');
        eq(stepOf(6).childNodes.length, 1, 'nur der Kopf');
        detail.refreshAgents();
        eq(byClass(root, 'step__agent').length, 0, 'refreshAgents ohne Option wirkungslos');
        """);

    // „Nachrichten (n)“ mit n = Summe der Einträge aller Runden (wie AgentSummary.messageCount und ✉ n), title
    // mitlaufend, in beiden Aufbauten; ohne Einträge und beim Agentenwechsel „Nachrichten“.
    [Fact]
    public void Reiter_Nachrichten_mit_Zahl() => Check(AgentsPane + """
        const rounds = () => [
          { number: 1, started: L(10, 0), ended: L(10, 1), items: [item('b1', 'briefing', L(10, 0)),
            item('r1', 'result', L(10, 1), { from: party('x', 'Explore'), to: party('main', 'Haupt') })] },
          { number: 2, started: L(10, 2), ended: null, items: ['f1', 'f2', 'f3'].map(id => item(id, 'follow-up', L(10, 2), { round: 2 })) },
        ];
        const label = node => [plainWords(node.textContent), node.attrs.title];
        detail.open('x');
        detail.update(msg({ ...det({ version: 2, round: 2 }), rounds: rounds() }));
        eq(label(tabOf('messages')), ['Nachrichten (5)', 'Nachrichten (5)'], 'Schublade: 2 + 3 Einträge, title mitlaufend');
        detail.update(msg({ ...det({ version: 3, round: 2 }), rounds: [rounds()[0], { number: 2, started: L(10, 2), ended: null, items: [] }] }));
        eq(label(tabOf('messages')), ['Nachrichten (2)', 'Nachrichten (2)'], 'leere Runde zählt nicht');
        detail.update(msg({ ...det({ version: 4 }), rounds: [null, { number: 1, started: L(10, 0), ended: null, items: null }] }));
        eq(label(tabOf('messages')), ['Nachrichten', 'Nachrichten'], 'ohne Einträge ohne Zahl');
        detail.update(msg({ ...det({ version: 5, round: 2 }), rounds: rounds() }));
        detail.open('y');
        eq(label(tabOf('messages')), ['Nachrichten', 'Nachrichten'], 'anderer Agent: zurück auf „Nachrichten“');
        detail.update(msg(det({ version: 1 }), 'y'));
        eq(label(tabOf('messages')), ['Nachrichten', 'Nachrichten'], 'ohne Feld rounds: ohne Zahl');
        aw.open('x');
        aw.update(msg({ ...det({ version: 2, round: 2 }), rounds: rounds() }));
        const awTab = byClass(awRoot, 'detail__tab').find(t => t.attrs.id === 'aw-detail-tab-messages');
        eq(label(awTab), ['Nachrichten (5)', 'Nachrichten (5)'], 'Agentenfenster: dieselbe Zahl');
        """);

    // ---------- Agententexte als Markdown ----------
    // Schein-DOM aus AgentWindowDom (isConnected, querySelector, Ereignisse mit Aufsteigen): colorPending färbt nur
    // eingehängte Codeblöcke. markdown ist eine echte Instanz aus createMarkdownDom mit markdown-it 15.0.3 und Prism 1.30.0
    // (Ladefolge wie die Seiten: prism-setup.js, dann die Komponenten). Agenten „fertig“, damit kein 1-s-Takt läuft und
    // timers nur die Färbe-Durchgänge zeigt; der Arbeitsordner der Sitzung ist C:\p.

    private static readonly string MarkdownItPath =
        Path.Combine(AppContext.BaseDirectory, "vendor", "markdown-it", "markdown-it.umd.min.js");

    private static readonly string[] PrismComponents =
        ["core", "clike", "markup", "css", "javascript", "typescript", "json", "csharp", "powershell", "bash", "python",
         "yaml", "sql"];

    private const string MarkdownSetup = """
        const T = s => new Date(BASE + s * 1000).toISOString();
        const sum = (extra = {}) => ({ id: 'x', kind: 'subagent', name: 'Explore', agentType: 'Explore', description: 'Suche',
          model: 'Opus 5.5', state: 'done', attention: null, contextTokens: 1000, outputTokens: 100, tools: 1, started: T(0),
          finished: T(60), hasTranscript: true, version: 1, ...extra });
        const entry = (seq, kind, text, extra = {}) => ({ seq, kind, title: '', text, detail: '', detailStyle: 'none', output: null,
          status: 'ok', ...extra });
        const textEntry = (seq, text, extra = {}) => entry(seq, 'text', text, extra);
        const toolEntry = (seq, extra = {}) => entry(seq, 'tool', 'dotnet test', { tool: 'Bash', detail: 'dotnet test',
          detailStyle: 'command', output: 'ok', path: null, diff: null, ...extra });
        const det = ({ briefing = 'Auftrag', result = 'Fertig.', steps = [], files = [], ...extra } = {}) => ({
          summary: sum(extra), briefing, result, files, rounds: [],
          entries: [entry(1, 'briefing', briefing), ...steps, ...(result === null ? [] : [entry(99, 'result', result)])] });
        const msg = (d, id = 'x') => ({ type: 'agent-detail', id, detail: d });
        const sent = [];
        const openedFiles = [];
        let detail = null;
        const markdown = createMarkdownDom(markdownit, { prism: Prism, onLink: (info, ev) => detail.openLink(info, ev) });
        const root = node('section', 'agent-detail', 'agent-detail');
        body.append(root);
        detail = createAgentDetail(root, { send: (type, fields) => sent.push([type, fields]), layout: 'drawer',
          onOpenFile: request => openedFiles.push(request), markdown, sessionRoot: () => 'C:\\p' });
        const panel = key => one(root, 'detail__panel--' + key);
        const stepOf = seq => byClass(root, 'step').find(s => s.dataset.seq === String(seq));
        const tabOf = key => byClass(root, 'detail__tab').find(t => t.attrs.id === 'agent-detail-tab-' + key);
        const button = label => walk(root, n => n.tagName === 'BUTTON' && plainWords(n.textContent) === label)[0];
        const mds = (within = root) => byClass(within, 'md');
        const pending = (within = root) => walk(within, n => n.matches('pre.md-code--pending'));
        const tokSpans = within => walk(within, n => n.className.split(' ').some(c => c.startsWith('tok-')));
        /** Führt genau einen fälligen Zeitgeber aus (advance führte auch die dabei neu geplanten aus). */
        const runOne = () => {
          const first = [...timers][0];
          if (!first) return false;
          timers.delete(first[0]);
          first[1].fn();
          return true;
        };

        """;

    private static void CheckMarkdown(string body)
    {
        var js = JsModule.Load("agent-detail.js", "detail-format.js", "markdown-dom.js", "detail-markdown.js");
        js.Engine.Evaluate(File.ReadAllText(MarkdownItPath));
        js.Engine.Execute(File.ReadAllText(Path.Combine(JsModule.Root, "prism-setup.js")));
        foreach (var name in PrismComponents)
            js.Engine.Execute(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vendor", "prism", $"prism-{name}.min.js")));
        js.Check(AgentWindowDom.FakeDom + MarkdownSetup + body);
    }

    [Fact]
    public void Ergebnis_als_Markdown() => CheckMarkdown("""
        detail.open('x');
        detail.update(msg(det({ result: '## Kopf\n\n- a' })));
        const result = one(root, 'detail__result');
        const blocks = mds(result);
        eq(blocks.length, 1, 'ERGEBNIS als div.md');
        const head = blocks[0] ? blocks[0].querySelector('div.md-h') : null;
        eq(head ? [head.getAttribute('role'), head.getAttribute('aria-level'), head.textContent] : null, ['heading', '5', 'Kopf'],
          'Überschrift unter den Abschnittsköpfen (M12)');
        eq(blocks[0] ? blocks[0].querySelectorAll('li').map(n => n.textContent) : null, ['a'], 'Liste');
        button('Ergebnis kopieren').fire('click');
        eq(sent.at(-1), ['clipboard-write', { text: '## Kopf\n\n- a' }], '„Ergebnis kopieren“ liefert den Rohtext (M8)');
        button('Protokoll kopieren').fire('click');
        eq(sent.at(-1)[1].text.endsWith('Ergebnis\n## Kopf\n\n- a'), true, '„Protokoll kopieren“ ebenso roh');
        eq(document.activeElement === body, true, 'Zeichnen ändert den Fokus nicht');
        """);

    [Fact]
    public void Text_Schritt_Titel_ohne_Zeichen() => CheckMarkdown("""
        detail.open('x');
        detail.update(msg(det({ steps: [textEntry(2, '**Fertig:** ok\nmehr')] })));
        const step = stepOf(2);
        eq(one(step, 'step__text').textContent, 'Fertig: ok', 'Titel = erste Zeile ohne Markdown-Zeichen (M7)');
        eq(mds(step).length, 0, 'zugeklappt: noch nicht aufbereitet (Bodies erst beim Aufklappen)');
        one(step, 'step__head').fire('click');
        const blocks = mds(step);
        eq([blocks.length, blocks[0] ? blocks[0].querySelector('strong').textContent : null], [1, 'Fertig:'], 'aufgeklappt: div.md');
        eq(byClass(step, 'step__line--text').length, 0, 'keine Rohzeilen');
        walk(step, n => n.tagName === 'BUTTON' && n.textContent === 'Kopieren')[0].fire('click');
        eq(sent.at(-1), ['clipboard-write', { text: '**Fertig:** ok\nmehr' }], 'Kopie des Schritts roh (M8)');
        """);

    [Fact]
    public void Text_Schritt_wie_vom_Host_ohne_laeuft() => CheckMarkdown("""
        // Der Host schickt Text-Einträge mit status 'pending' (AgentModel setzt einen Status nur bei Werkzeugen; gefunden im
        // Rauchtest 3c-markdown.ps1, K1): ein Text läuft nie – kein „läuft …“ darunter, aufbereitet und abgeschaltet.
        detail.open('x');
        detail.update(msg(det({ steps: [textEntry(2, 'Fertig mit `x`.', { status: 'pending' }), toolEntry(3, { status: 'pending' })] })));
        one(stepOf(2), 'step__head').fire('click');
        one(stepOf(3), 'step__head').fire('click');
        const dim = s => byClass(s, 'step__line--dim').map(n => n.textContent);
        eq([mds(stepOf(2)).length, dim(stepOf(2))], [1, []], 'Text-Schritt aufbereitet, ohne „läuft …“');
        eq(dim(stepOf(3)).includes('läuft …'), true, 'laufendes Werkzeug weiter mit „läuft …“');
        detail.applyConfig({ markdown: false });
        eq([dim(stepOf(2)), byClass(stepOf(2), 'step__line--text').map(n => n.textContent)], [[], ['Fertig mit `x`.']],
          'abgeschaltet ebenso ohne „läuft …“');
        """);

    [Fact]
    public void Auftrag_nach_Hoehe_eingeklappt() => CheckMarkdown("""
        const long = Array.from({ length: 30 }, (_, i) => i === 24 ? '[l](https://example.com)' : 'z' + (i + 1)).join('\n');
        detail.open('x');
        detail.update(msg(det({ briefing: long })));
        const brief = one(root, 'detail__briefing');
        const toggle = one(root, 'detail__briefing-toggle');
        const clamped = () => brief.className.split(' ').includes('detail__briefing--clamped');
        const link = () => brief.querySelector('a.md-link');
        eq(clamped(), true, 'eingeklappt nach Höhe (Klasse, M9)');
        eq([mds(brief).length, brief.textContent.split('\n').length], [1, 30], 'ganzer Auftrag aufbereitet, die Höhe begrenzt das CSS');
        eq([toggle.hidden, toggle.textContent, toggle.attrs['aria-expanded']], [false, '… 22 weitere Zeilen', 'false'],
          'Knopf zählt Quellzeilen (30 − 8)');
        // Ruling R10: eingeklappt ist der Inhalt inert – der Link in Zeile 25 ist kein Tab-Ziel und nicht klickbar; nur der
        // Knopf bleibt erreichbar (er steht außerhalb).
        eq([brief.inert, !!link(), brief.contains(toggle)], [true, true, false], 'eingeklappt: Inhalt inert, Knopf außerhalb');
        const first = mds(brief)[0];
        toggle.fire('click');
        eq([clamped(), toggle.textContent, toggle.attrs['aria-expanded']], [false, 'Auftrag einklappen', 'true'], 'Klick hebt sie auf');
        eq([brief.inert, link().getAttribute('tabindex')], [false, '0'], 'aufgeklappt: nicht inert, der Link ist ein Tab-Ziel');
        toggle.fire('click');
        eq([clamped(), mds(brief)[0] === first, toggle.textContent, brief.inert], [true, true, '… 22 weitere Zeilen', true],
          'wieder eingeklappt, derselbe Knoten, wieder inert');
        detail.applyConfig({ markdown: false });
        eq([brief.inert, brief.textContent.split('\n').length], [false, 8], 'abgeschaltet: Vorschau als Text wie vorher, nicht inert');
        detail.applyConfig({});
        eq(brief.inert, true, 'wieder an: eingeklappt inert');
        detail.update(msg(det({ briefing: 'kurz', version: 2 })));
        eq([brief.className, toggle.hidden, brief.textContent, brief.inert], ['detail__text detail__briefing', true, 'kurz', false],
          'kurzer Auftrag: keine Begrenzung, kein Knopf, nicht inert');
        """);

    [Fact]
    public void Auftrag_neu_aufbereitet_faerbt() => CheckMarkdown("""
        const briefingText = ['Bitte `a.cs` ändern:', '```ts', 'const a: number = 1;', '```', ...Array.from({ length: 25 }, (_, i) => 'z' + i)].join('\n');
        detail.open('x');
        detail.update(msg(det({ briefing: briefingText })));
        advance(1);
        const brief = one(root, 'detail__briefing');
        eq([pending(brief).length, tokSpans(brief).length > 0], [0, true], 'erste Version gefärbt');
        detail.update(msg(det({ briefing: briefingText, version: 2, files: [{ path: 'C:\\p\\b.cs', relPath: 'b.cs' }] })));
        eq([timers.size, pending(brief).length], [0, 0], 'eine Datei, die keine Angabe trifft: kein Neuaufbau, kein Durchgang');
        detail.update(msg(det({ briefing: briefingText, version: 3, files: [{ path: 'C:\\p\\a.cs', relPath: 'a.cs' }] })));
        eq([pending(brief).length, timers.size, brief.querySelectorAll('a.md-link--file').length], [1, 1, 1],
          'die Datei trifft `a.cs`: neu aufgebaut (mit Link), Codeblock wartet, Durchgang geplant');
        advance(1);
        eq([pending(brief).length, tokSpans(brief).length > 0], [0, true], 'nach dem Durchgang gefärbt');
        one(root, 'detail__briefing-toggle').fire('click');
        eq([pending(brief).length, timers.size], [0, 0], 'Umschalten ohne Änderung: derselbe Knoten, kein Durchgang');
        """);

    // eine Fabrik für beide Seiten (main.js, agents-page.js).
    [Fact]
    public void Fabrik_der_Instanz() => CheckMarkdown("""
        const logs = [];
        const log = line => logs.push(line);
        eq([createDetailMarkdownDom(undefined, { log }), logs], [null, ['markdown-it fehlt – Agententexte der Detailansicht als Text.']],
          'ohne markdown-it: null und eine Warnung');
        logs.length = 0;
        eq([createDetailMarkdownDom(() => { throw new TypeError('x'); }, { log }), logs],
          [null, ['Markdown der Detailansicht ließ sich nicht einrichten (TypeError) – Agententexte als Text.']], 'Aufbau scheitert: Typ im Protokoll');
        logs.length = 0;
        const links = [];
        const made = createDetailMarkdownDom(markdownit, { prism: Prism, onLink: info => links.push(info.target), log });
        const madeNode = made.render('[w](https://e.com)\n\n```ts\nlet a = 1;\n```');
        body.append(madeNode);
        madeNode.querySelector('a').click();
        eq([links, made.colorPending(madeNode, 1000), tokSpans(madeNode).length > 0, logs], [['https://e.com'], false, true, []],
          'Instanz mit onLink und Prism, ohne Meldung');
        const broken = opts => { const m = markdownit(opts); m.parse = () => { throw new RangeError('kaputt'); }; return m; };
        eq([createDetailMarkdownDom(broken, { log }).render('x'), logs], [null, ['Agententext als Rohtext gezeigt: Fehler beim Aufbereiten (RangeError).']],
          'Fehler beim Aufbereiten: eine Zeile nur mit dem Typ');
        let thrown = null;
        try { createDetailMarkdownDom(null); } catch (e) { thrown = String(e); }
        eq(thrown, null, 'ohne log wirft sie nicht');
        // Abschluss-Review 3c-1, K6: Titel und Farben melden sich mit eigenem Text (nicht „als Rohtext gezeigt“).
        logs.length = 0;
        eq(createDetailMarkdownDom(broken, { log }).plainTitle('**a** b'), '**a** b', 'Titel fällt auf die erste Zeile zurück');
        eq(logs, ['Titel eines Text-Schritts roh gezeigt: Fehler beim Aufbereiten (RangeError).'], 'Titel: eigener Text');
        logs.length = 0;
        const colored = createDetailMarkdownDom(markdownit, { prism: Prism, log });
        const coloredNode = colored.render('```ts\nlet a = 1;\n```');
        body.append(coloredNode);
        coloredNode.querySelector('pre').querySelector = () => { throw new TypeError('weg'); };
        colored.colorPending(coloredNode, 1000);
        eq(logs, ['Codeblock ohne Syntaxfarben gezeigt: Fehler beim Färben (TypeError).'], 'Farben: eigener Text');
        """);

    [Fact]
    public void Terminal_Reiter() => CheckMarkdown("""
        detail.open('x');
        const d = det({ briefing: 'Finde **TODOs**', result: '**Fertig.**', steps: [textEntry(2, 'Ich *suche* zuerst.'), toolEntry(3)] });
        detail.update(msg(d));
        tabOf('terminal').fire('click');
        const view = one(root, 'term-view');
        const blocks = byClass(view, 'term-block');
        eq(blocks.length, 5, 'Kopf, Auftrag, Text, Werkzeug, Ergebnis');
        eq(byClass(blocks[1], 'term-line').map(l => [l.textContent, l.className]), [['> Finde **TODOs**', 'term-line term-line--user']],
          'Auftrag weiter als Zitatzeile „> …“');
        const row = one(blocks[2], 'term-md');
        eq(row ? [row.childNodes[0].textContent, row.childNodes[1].className, one(row, 'md').querySelector('em').textContent] : null,
          ['⏺ ', 'md', 'suche'], 'Text-Schritt aufbereitet hinter „⏺ “');
        eq(byClass(blocks[3], 'term-line').map(l => l.textContent), terminalLines({ entries: [toolEntry(3)] }).map(l => l.text),
          'Werkzeugzeilen bleiben');
        const last = one(blocks[4], 'term-md');
        eq(last ? [last.childNodes[0].textContent, one(last, 'md').querySelector('strong').textContent] : null, ['⏺ ', 'Fertig.'],
          'Ergebnis aufbereitet hinter „⏺ “');
        eq(byClass(view, 'term-line--text').length, 0, 'keine Rohzeilen der Texte');
        detail.update(msg(det({ briefing: 'Finde **TODOs**', result: null, version: 2, steps: [textEntry(2, 'Ich *suche* zuerst.'), toolEntry(3)] })));
        eq([blocks[4].childNodes.length, blocks[2].childNodes[0] === row], [0, true], 'ohne Ergebnis leer, der Text-Schritt bleibt');
        """);

    [Fact]
    public void Abschalten() => CheckMarkdown("""
        detail.open('x');
        const d = det({ result: '**R**', steps: [textEntry(2, '**T** eins\nzwei')] });
        detail.update(msg(d));
        one(stepOf(2), 'step__head').fire('click');
        eq(mds().length, 3, 'an: Auftrag, Ergebnis und Schritt aufbereitet');
        detail.applyConfig({ markdown: false });
        eq(mds().length, 0, 'aus (M10): kein div.md');
        eq([one(root, 'detail__result').textContent, one(root, 'detail__result').childNodes.map(n => n.nodeType)], ['**R**', [3]],
          'Ergebnis als Rohtext wie vorher');
        eq(one(root, 'detail__briefing').childNodes.map(n => [n.nodeType, n.textContent]), [[3, 'Auftrag']],
          'Auftrag als Rohtext, auch bei gleichem Text');
        eq(byClass(stepOf(2), 'step__line').map(l => [l.textContent, l.className]),
          [['**T** eins', 'step__line step__line--text'], ['zwei', 'step__line step__line--text']], 'Schritt in Zeilen wie vorher');
        eq(one(stepOf(2), 'step__text').textContent, '**T** eins', 'Titel roh wie vorher');
        tabOf('terminal').fire('click');
        eq(byClass(one(root, 'term-view'), 'term-line').map(l => l.textContent), terminalLines(d).map(l => l.text),
          'Terminal wie terminalLines');
        detail.applyConfig({});
        eq(mds().length, 5, 'wieder an: Verlauf (Auftrag, Ergebnis, offener Schritt) und Terminal (Text, Ergebnis) aufbereitet');
        eq(one(stepOf(2), 'step__text').textContent, 'T eins', 'Titel wieder ohne Zeichen');
        detail.applyConfig(null);
        eq(mds().length, 5, 'ohne Angabe bleibt es an');
        detail.applyConfig({ markdown: false });
        eq([mds().length, byClass(one(root, 'term-view'), 'term-line').map(l => l.textContent)], [0, terminalLines(d).map(l => l.text)],
          'im Reiter „Terminal“ abgeschaltet: sofort Zeilen');
        """);

    [Fact]
    public void Nur_geaenderter_Eintrag_neu() => CheckMarkdown("""
        const R = 'Siehe [w](https://example.com).';
        detail.open('x');
        const p = panel('history');
        Object.defineProperty(p, 'scrollHeight', { get: () => 1000 + 10 * mds().length + 10 * byClass(root, 'step').length });
        p.clientHeight = 200;
        detail.update(msg(det({ result: R, steps: [textEntry(2, 'eins'), textEntry(3, 'zwei')] })));
        button('Alle aufklappen').fire('click');
        const [first, second] = [one(stepOf(2), 'md'), one(stepOf(3), 'md')];
        const result = one(one(root, 'detail__result'), 'md');
        eq([!!first, !!second, !!result], [true, true, true], 'beide Schritte und Ergebnis aufbereitet');
        p.scrollTop = p.scrollHeight - p.clientHeight;          // ganz unten
        moves = 0;
        detail.update(msg(det({ result: R, version: 2, steps: [textEntry(2, 'eins'), textEntry(3, 'zwei, länger'), textEntry(4, 'drei')] })));
        eq([one(stepOf(2), 'md') === first, one(one(root, 'detail__result'), 'md') === result], [true, true],
          'unveränderte Einträge: dieselben Knoten');
        eq([one(stepOf(3), 'md') !== second, one(stepOf(3), 'md').textContent], [true, 'zwei, länger'], 'geänderter Eintrag neu');
        eq(moves, 0, 'nichts verschoben');
        eq(p.scrollTop, p.scrollHeight, 'stand ganz unten: folgt ans Ende');
        tabOf('terminal').fire('click');
        const tp = panel('terminal');
        Object.defineProperty(tp, 'scrollHeight', { get: () => 500 + 10 * mds(tp).length });
        tp.clientHeight = 100;
        const termOf = seq => mds(tp).find(n => n.textContent === seq);
        const [t1, t2] = [termOf('eins'), termOf('drei')];
        tp.scrollTop = tp.scrollHeight - tp.clientHeight;
        const link = one(tp, 'md-link');
        link.focus();
        detail.update(msg(det({ result: R, version: 3, steps: [textEntry(2, 'eins'), textEntry(3, 'zwei, länger'), textEntry(4, 'drei, mehr')] })));
        eq([termOf('eins') === t1, !!termOf('drei, mehr'), termOf('drei, mehr') !== t2], [true, true, true],
          'Terminal: nur der geänderte Eintrag neu');
        eq(tp.scrollTop, tp.scrollHeight, 'Terminal folgt ans Ende');
        eq(document.activeElement === link, true, 'Fokus auf einem Link im unveränderten Ergebnis bleibt');
        """);

    [Fact]
    public void Ende_bleibt_Ende_nach_dem_Bild() => CheckMarkdown("""
        // Ruling R12 (Rauchtest 3c-markdown.ps1, K8): Blöcke des Reiters „Terminal“ außerhalb des Bilds haben bis zu ihrem
        // ersten Zeichnen nur die geschätzte Höhe (content-visibility: auto, agents.css); erst das Bild legt sie aus, die
        // Ansicht wächst. „Ans Ende“ gilt deshalb noch nach den nächsten Bildern – außer der Nutzer rollt dazwischen.
        detail.open('x');
        tabOf('terminal').fire('click');
        const tp = panel('terminal');
        let extra = 0;
        Object.defineProperty(tp, 'scrollHeight', { get: () => 1000 + extra });
        tp.clientHeight = 100;
        detail.update(msg(det({ steps: [textEntry(2, 'eins')] })));
        eq(tp.scrollTop, 1000, 'erstes Zeichnen: ans Ende (geschätzte Höhe)');
        extra = 300; nextFrame();
        eq(tp.scrollTop, 1300, 'nach dem Bild (Blöcke unten ausgelegt) wieder am Ende');
        extra = 350; nextFrame();
        eq(tp.scrollTop, 1350, 'auch nach dem zweiten Bild');
        detail.update(msg(det({ version: 2, steps: [textEntry(2, 'eins'), textEntry(3, 'zwei')] })));
        extra = 500; nextFrame();
        eq(tp.scrollTop, 1500, 'neuer Eintrag: folgt ans Ende, auch wenn er erst im Bild seine Höhe bekommt');
        tp.scrollTop = 200;
        extra = 600; nextFrame();
        eq(tp.scrollTop, 200, 'dazwischen nach oben gerollt: bleibt stehen');
        for (let i = 0; i < 4; i++) nextFrame();
        eq(tp.scrollTop, 200, 'auch später kein Sprung ans Ende');
        """);

    // Das Halten „ans Ende“ (scrollToEnd) endet mit dem Agentenwechsel, mit
    // close() und mit dem Reiterwechsel – ein Folgebild rollt dann kein Reiterfeld mehr. Gemeinsamer Aufbau: Agent x im
    // Reiter „Terminal“, erstes Zeichnen am Ende (1000), danach wächst die Ansicht im Bild (+300), der Bildlauf bleibt
    // dort, wo der Job ihn hinsetzte (kein Hochrollen, das ihn ohnehin beendete).
    private const string EndJobSetup = """
        detail.open('x');
        tabOf('terminal').fire('click');
        const tp = panel('terminal');
        let extra = 0;
        Object.defineProperty(tp, 'scrollHeight', { get: () => 1000 + extra });
        tp.clientHeight = 100;
        detail.update(msg(det({ steps: [textEntry(2, 'eins')] })));
        eq(tp.scrollTop, 1000, 'Ausgang: am Ende, „ans Ende“ wartet auf das nächste Bild');

        """;

    [Fact]
    public void Ende_halten_endet_beim_Agentenwechsel() => CheckMarkdown(EndJobSetup + """
        detail.open('y');
        extra = 300;
        for (let i = 0; i < 4; i++) nextFrame();
        eq(tp.scrollTop, 1000, 'anderer Agent: das Halten von x rollt nicht mehr');
        """);

    [Fact]
    public void Ende_halten_endet_mit_close() => CheckMarkdown(EndJobSetup + """
        detail.close();
        extra = 300;
        for (let i = 0; i < 4; i++) nextFrame();
        eq(tp.scrollTop, 1000, 'geschlossen: das Halten rollt nicht mehr');
        """);

    [Fact]
    public void Ende_halten_endet_beim_Reiterwechsel() => CheckMarkdown(EndJobSetup + """
        tabOf('history').fire('click');
        extra = 300;
        for (let i = 0; i < 4; i++) nextFrame();
        eq(tp.scrollTop, 1000, 'Reiter „Verlauf“: das verborgene Terminal rollt nicht mehr');
        """);

    [Fact]
    public void Agentenwechsel_waehrend_Faerben() => CheckMarkdown("""
        detail.open('a');
        detail.update(msg(det({ id: 'a', result: '```ts\nconst a: number = 1;\n```' }), 'a'));
        const preA = root.querySelector('pre.md-code');
        eq([preA ? preA.className : null, timers.size], ['md-code md-code--pending', 1], 'A: Codeblock wartet, ein Durchgang geplant');
        detail.open('b');
        let thrown = null;
        try { advance(10); } catch (e) { thrown = String(e); }
        eq(thrown, null, 'kein Wurf');
        eq([preA.className, tokSpans(preA).length], ['md-code md-code--pending', 0], 'A nach dem Wechsel nicht gefärbt');
        eq(timers.size, 0, 'der Durchgang für A endet, ohne einen weiteren zu planen');
        detail.update(msg(det({ id: 'b', result: '```js\nlet b = 2;\n```' }), 'b'));
        const preB = root.querySelector('pre.md-code');
        eq([preB !== preA, walk(root, n => n === preA).length], [true, 0], 'B mit eigenem Block, keiner von A in der Ansicht');
        advance(10);
        eq([preB.className, tokSpans(preB).length > 0, preB.textContent], ['md-code', true, 'let b = 2;'], 'B gefärbt, Text gleich');
        eq(tokSpans(preA).length, 0, 'A bleibt ungefärbt');
        """);

    [Fact]
    public void Faerben_in_Durchgaengen() => CheckMarkdown("""
        let t = 0;
        globalThis.performance = { now: () => (t += 30) };      // jeder Blick auf die Uhr kostet 30 ms: Budget 50 ms
        detail.open('x');
        detail.update(msg(det({ result: ['```js\nlet a = 1;\n```', '```py\nb = 2\n```', '```cs\nvar c = 3;\n```'].join('\n\n') })));
        const pres = root.querySelectorAll('pre.md-code');
        eq([pres.length, pending().length, timers.size], [3, 3, 1], 'nach dem Zeichnen: drei ausstehend, ein Durchgang geplant');
        runOne();
        eq([pending().length, timers.size], [1, 1], 'erster Durchgang: Budget erschöpft, der Rest im nächsten');
        runOne();
        eq([pending().length, timers.size], [0, 0], 'zweiter Durchgang: alle gefärbt, keiner mehr geplant');
        eq(pres.every(p => tokSpans(p).length > 0), true, 'Farben als tok-*');
        detail.update(msg(det({ version: 2, result: ['```js\nlet a = 1;\n```', '```py\nb = 2\n```', '```cs\nvar c = 3;\n```'].join('\n\n') })));
        eq(timers.size, 0, 'unveränderter Text: kein neuer Durchgang');
        """);

    [Fact]
    public void Zu_langer_Text() => CheckMarkdown("""
        const note = 'Als Text gezeigt – zu lang zum Aufbereiten.';
        const long = 'x'.repeat(100001);
        detail.open('x');
        detail.update(msg(det({ result: long, steps: [textEntry(2, 'y'.repeat(100001))] })));
        const result = one(root, 'detail__result');
        eq(mds(result).length, 0, 'nicht aufbereitet (M5)');
        eq(timers.size, 0, 'nichts zu färben: kein Durchgang');
        eq([one(result, 'detail__md-note') ? one(result, 'detail__md-note').textContent : null, result.textContent], [note, note + long],
          'Hinweis, dann der Rohtext');
        one(stepOf(2), 'step__head').fire('click');
        const step = stepOf(2);
        eq([one(step, 'detail__md-note') ? one(step, 'detail__md-note').textContent : null, byClass(step, 'step__line--text').length],
          [note, 1], 'Schritt: Hinweis und Rohzeile wie vorher');
        button('Ergebnis kopieren').fire('click');
        eq(sent.at(-1)[1].text.length, 100001, 'Kopieren vollständig');
        tabOf('terminal').fire('click');
        const lines = byClass(one(root, 'term-view'), 'term-line');
        // Abschluss-Review 3c-1, K7: eigener Zeilentyp – term-line--dim färbte in einem Block mit data-status „pending“
        // (Text-Einträge vom Host) in der Farbe „läuft“.
        eq(lines.filter(l => l.textContent === note).map(l => l.className), ['term-line term-line--note', 'term-line term-line--note'],
          'Terminal: Hinweis vor Text-Schritt und Ergebnis, eigener Zeilentyp');
        """);

    // der Hinweis über einem zu langen Text-Schritt, wie ihn der Host schickt (status pending).
    [Fact]
    public void Hinweis_im_Terminal_nicht_wie_laufend() => CheckMarkdown("""
        detail.open('x');
        detail.update(msg(det({ result: null, steps: [textEntry(2, 'y'.repeat(100001), { status: 'pending' })] })));
        tabOf('terminal').fire('click');
        const block = byClass(one(root, 'term-view'), 'term-block').find(b => b.textContent.startsWith('Als Text gezeigt'));
        eq(block ? [block.dataset.status, byClass(block, 'term-line--dim').length, byClass(block, 'term-line--note').length] : null,
          ['pending', 0, 1], 'Block mit status pending, der Hinweis ohne term-line--dim (die Regel für „läuft“ trifft ihn nicht)');
        """);

    // Rohtext-Knoten (zu lang oder Fehler) merkt der Eintrag des Merkzettels; vorher baute jedes
    // Zeichnen des Reiters „Terminal“ das Ergebnis neu, eine Markierung darin ging bei jeder Version verloren.
    [Fact]
    public void Rueckfall_bleibt_derselbe_Knoten() => CheckMarkdown("""
        const long = 'x'.repeat(100001);
        detail.open('x');
        detail.update(msg(det({ result: long })));
        tabOf('terminal').fire('click');
        const block = one(one(root, 'term-view'), 'term-block--result');
        const first = [...block.childNodes];
        eq([first.length, first[0].textContent], [2, 'Als Text gezeigt – zu lang zum Aufbereiten.'], 'Hinweis und Rohtext');
        detail.update(msg(det({ result: long, version: 2, steps: [textEntry(2, 'neu')] })));
        eq(block.childNodes.length === first.length && block.childNodes.every((n, i) => n === first[i]), true,
          'neue Version: dieselben Knoten');
        tabOf('history').fire('click');
        const result = one(root, 'detail__result');
        const before = [...result.childNodes];
        detail.update(msg(det({ result: long, version: 3, steps: [textEntry(2, 'neu')], files: [{ path: 'C:\\p\\a.cs', relPath: 'a.cs' }] })));
        eq(result.childNodes.length === before.length && result.childNodes.every((n, i) => n === before[i]), true,
          'Verlauf: auch nach einer neuen Dateiliste dieselben Knoten');
        """);

    // Dateiangaben in Code in schon gezeichneten Texten werden nach einem neuen Workfile ein
    // Link – im Verlauf (aufgeklappter Text-Schritt, Ergebnis) und im Reiter „Terminal“; Texte ohne Angabe behalten ihren
    // Knoten, ebenso Texte, deren Angabe die neue Datei nicht trifft.
    [Fact]
    public void Dateiangaben_nach_neuem_Workfile_verlinkt() => CheckMarkdown("""
        const a = { path: 'C:\\p\\src\\a.cs', relPath: 'src\\a.cs', hasChanges: true };
        const b = { path: 'C:\\p\\src\\b.cs', relPath: 'src\\b.cs', hasChanges: true };
        const steps = () => [textEntry(2, 'Ich ändere `src/a.cs:3`.'), textEntry(3, 'Ohne Code.'), textEntry(4, 'Danach `src/b.cs`.')];
        const fileLinks = within => within.querySelectorAll('a.md-link--file').map(n => n.textContent);
        detail.open('x');
        detail.update(msg(det({ result: 'Fertig mit `src/a.cs`.', steps: steps() })));
        button('Alle aufklappen').fire('click');
        eq([fileLinks(stepOf(2)), fileLinks(one(root, 'detail__result'))], [[], []], 'ohne Workfiles keine Links');
        const plain = one(stepOf(3), 'md');
        const later = one(stepOf(4), 'md');
        detail.update(msg(det({ version: 2, files: [a], result: 'Fertig mit `src/a.cs`.', steps: steps() })));
        eq([fileLinks(stepOf(2)), fileLinks(one(root, 'detail__result'))], [['src/a.cs:3'], ['src/a.cs']],
          'Verlauf: Text-Schritt und Ergebnis nach dem neuen Workfile verlinkt');
        eq([one(stepOf(3), 'md') === plain, one(stepOf(4), 'md') === later], [true, true],
          'ohne Angabe bzw. mit einer Angabe, die die neue Datei nicht trifft: dieselben Knoten');
        tabOf('terminal').fire('click');
        const view = one(root, 'term-view');
        const termOf = text => mds(view).find(n => n.textContent === text);
        eq(fileLinks(termOf('Ich ändere src/a.cs:3.')), ['src/a.cs:3'], 'Terminal: beim Zeichnen schon mit Link');
        const termPlain = termOf('Ohne Code.');
        detail.update(msg(det({ version: 3, files: [a, b], result: 'Fertig mit `src/a.cs`.', steps: steps() })));
        eq(fileLinks(termOf('Danach src/b.cs.')), ['src/b.cs'], 'Terminal sichtbar: nach dem zweiten Workfile verlinkt');
        eq(termOf('Ohne Code.') === termPlain, true, 'Terminal: Text ohne Angabe bleibt derselbe Knoten');
        termOf('Danach src/b.cs.').querySelector('a').click();
        eq(openedFiles.at(-1), { path: 'C:\\p\\src\\b.cs', line: 1, query: null, changedInSession: true }, 'der neue Link öffnet das Workfile');
        """);

    // Schrumpft die Ansicht zwischen zwei
    // Bildern (geschätzte Höhen größer als die echten), klemmt der Browser scrollTop auf scrollHeight − clientHeight. Das
    // ist kein Hochrollen des Nutzers – „ans Ende“ gilt weiter. Schein-scrollTop mit Klemme wie im Browser.
    [Fact]
    public void Ende_halten_bei_geklemmtem_Bildlauf() => CheckMarkdown("""
        detail.open('x');
        tabOf('terminal').fire('click');
        const tp = panel('terminal');
        let height = 1000;
        let top = 0;
        Object.defineProperty(tp, 'scrollHeight', { get: () => height });
        Object.defineProperty(tp, 'scrollTop', { get: () => top, set: v => { top = Math.max(0, Math.min(v, height - tp.clientHeight)); } });
        tp.clientHeight = 100;
        detail.update(msg(det({ steps: [textEntry(2, 'eins')] })));
        eq(tp.scrollTop, 900, 'erstes Zeichnen: am Ende (geklemmt)');
        height = 700;
        tp.scrollTop = tp.scrollTop;                              // der Browser klemmt nach dem Schrumpfen: 600
        nextFrame();
        eq(tp.scrollTop, 600, 'nach dem Bild am (neuen) Ende');
        height = 1200;
        nextFrame();
        eq(tp.scrollTop, 1100, 'wächst die Ansicht im nächsten Bild: folgt weiter ans Ende');
        """);

    [Fact]
    public void Ohne_Instanz() => CheckMarkdown("""
        const otherRoot = node('section', 'aw-detail', 'agent-detail');
        body.append(otherRoot);
        const other = createAgentDetail(otherRoot, { send: () => {}, layout: 'pane' });
        other.open('x');
        const d = det({ result: '## Kopf', steps: [textEntry(2, '**Fertig:** ok')] });
        other.update(msg(d));
        const step = byClass(otherRoot, 'step')[0];
        one(step, 'step__head').fire('click');
        eq([mds(otherRoot).length, one(otherRoot, 'detail__result').textContent], [0, '## Kopf'], 'ohne Instanz kein div.md, Rohtext');
        eq([one(step, 'step__text').textContent, byClass(step, 'step__line--text').map(l => l.textContent)], ['**Fertig:** ok', ['**Fertig:** ok']],
          'Titel und Zeilen wie vor 3c-1');
        other.applyConfig({});
        eq([mds(otherRoot).length, timers.size], [0, 0], 'applyConfig ohne Instanz: weiter Rohtext, kein Durchgang');
        """);

    [Fact]
    public void Links_aus_der_Detailansicht() => CheckMarkdown("""
        detail.open('x');
        const files = [{ path: 'C:\\p\\src\\a.cs', relPath: 'src\\a.cs', hasChanges: true }];
        detail.update(msg(det({ files,
          result: '[w](https://example.com) [f](docs/a.md#L3) [r](/CLAUDE.md) [g](D:/q/b.txt) [o](../aus.md) `src/a.cs:12`' })));
        const links = one(root, 'detail__result').querySelectorAll('a.md-link');
        eq(links.map(a => a.textContent), ['w', 'f', 'r', 'g', 'o', 'src/a.cs:12'], 'sechs Links');
        const press = (link, key, f = {}) => link.fire('keydown', { key, repeat: false, ctrlKey: false, altKey: false, metaKey: false, ...f });
        const before = sent.length;
        press(links[0], ' ');
        links[0].fire('keyup', { key: ' ' });
        eq(sent.length, before, 'Leertaste öffnet keinen Link (R9: nur Klick und Enter)');
        press(links[0], 'Enter');
        press(links[0], 'Enter', { repeat: true });
        eq(sent.slice(before), [['open-link', { uri: 'https://example.com' }]], 'Enter genau einmal, die Wiederholung nicht');
        links[0].click();
        eq(sent.at(-1), ['open-link', { uri: 'https://example.com' }], 'Web-Link → open-link (der Host prüft mit UrlPolicy)');
        const enter = links[1].fire('keydown', { key: 'Enter', repeat: false, ctrlKey: false, altKey: false, metaKey: false });
        eq([openedFiles.at(-1), enter.defaultPrevented], [{ path: 'C:\\p\\docs\\a.md', line: 3, query: null, changedInSession: false }, true],
          'Datei-Link relativ zum Arbeitsordner, Zeile aus #L3, Enter wie Klick');
        links[2].click();
        eq(openedFiles.at(-1), { path: 'C:\\p\\CLAUDE.md', line: 1, query: null, changedInSession: false }, 'Wurzel-Link');
        links[3].click();
        eq(openedFiles.at(-1), { path: 'D:\\q\\b.txt', line: 1, query: null, changedInSession: false }, 'Laufwerk für sich');
        const count = openedFiles.length;
        links[4].click();
        eq(openedFiles.length, count, '„..“ aus dem Arbeitsordner heraus: nichts');
        links[5].click();
        eq(openedFiles.at(-1), { path: 'C:\\p\\src\\a.cs', line: 12, query: null, changedInSession: true },
          'Dateiangabe im Code (M15): Workfile mit Zeile, wie ein Pfad eines Schritts');
        const opened = sent.filter(m => m[0] === 'open-file').length;
        eq(opened, 0, 'Datei-Links gehen über onOpenFile, nicht als open-file');
        """);

    // ---------- Verdrahtung in main.js (Quelltextprüfung; main.js läuft in keinem Test, Muster CockpitKeysTests) ----------
    // Die Prüfungen grenzen jeweils einen Block über seinen Namen ein (ohne Kommentarzeilen),
    // damit sie nicht zufällig durch einen Treffer an anderer Stelle grün sind.

    private static string MainCode() =>
        string.Join('\n', File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "wwwroot", "js", "main.js"))
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    /// <summary>Text ab <paramref name="start"/> bis vor <paramref name="end"/> (beide müssen vorkommen, end nach start).</summary>
    private static string Block(string code, string start, string end)
    {
        var at = code.IndexOf(start, StringComparison.Ordinal);
        Assert.True(at >= 0, $"„{start}“ fehlt in main.js");
        var to = code.IndexOf(end, at + start.Length, StringComparison.Ordinal);
        Assert.True(to > at, $"„{end}“ fehlt hinter „{start}“ in main.js");
        return code[at..to];
    }

    [Fact]   // git-diff reicht die Art der Datei an headDiffView durch
    public void Git_Diff_reicht_die_Art_der_Datei_durch()
    {
        var code = MainCode();
        var handler = Block(code, "bridge.on('git-diff', message => {", "\n});");
        Assert.Contains("headDiffView(message, { gitKind: pane.gitKindOf(message.path) })", handler, StringComparison.Ordinal);
        Assert.Contains("pane.setDiff(message.path, 'head',", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void Liste_und_Esc_geben_den_Fokus_der_Kachel()
    {
        var code = MainCode();
        var onClose = Block(code, "onClose: (trigger, { id }) => {", "\n  },");
        Assert.Contains("sidebar.setDetailOpen(false);", onClose, StringComparison.Ordinal);
        Assert.Contains("tiles.setSelected(null);", onClose, StringComparison.Ordinal);
        var keep = onClose.IndexOf("if (keepFocusOnDetailClose) return;", StringComparison.Ordinal);
        var tile = onClose.IndexOf("tiles.focusTile(id)", StringComparison.Ordinal);
        var tab = onClose.IndexOf("byId('sidebar-tab-agents').focus()", StringComparison.Ordinal);
        Assert.True(keep > 0 && tile > keep && tab > tile, "onClose: erst keepFocusOnDetailClose, dann die Kachel, sonst der Reiter „Agenten“");
        Assert.DoesNotContain("focusActiveView", onClose, StringComparison.Ordinal); // der Fokus geht nicht mehr ins Terminal
    }

    [Fact]
    public void Zum_Agenten_waehlt_den_Reiter_Agenten()
    {
        var code = MainCode();
        var open = Block(code, "function openDetail(", "\n}");
        var tab = open.IndexOf("sidebar.selectTab('agents');", StringComparison.Ordinal);
        var shown = open.IndexOf("sidebar.setDetailOpen(true);", StringComparison.Ordinal);
        var call = open.IndexOf("detail.open(id,", StringComparison.Ordinal);
        Assert.True(tab >= 0 && call > tab, "openDetail wählt den Reiter „Agenten“ vor detail.open");
        Assert.True(shown >= 0 && call > shown, "openDetail meldet „Detail offen“ vor detail.open");
        // der Fokusort wird vor jeder Änderung von Reiter und Layout abgeleitet.
        var focus = open.IndexOf("const focus = sidebarElement.contains(document.activeElement);", StringComparison.Ordinal);
        Assert.True(focus >= 0 && focus < tab && focus < shown, "openDetail leitet focus vor selectTab und setDetailOpen ab");
        Assert.Contains("{ ...options, focus }", open, StringComparison.Ordinal);
        // detail.open steht nur in openDetail: jeder Weg (Kachel, „Zum Agenten“) läuft darüber.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(code, @"detail\.open\("));
        Assert.Contains("onOpen: id => openDetail(id),", code, StringComparison.Ordinal);
        Assert.Contains("onOpenAgent: (id, entryId) => openDetail(id, { tab: 'messages', entryId }),", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Reiterwechsel_behaelt_das_Detail()
    {
        var code = MainCode();
        var onSelect = Block(code, "onSelect: id => {", "onOpened:");
        Assert.DoesNotContain("detail.close", onSelect, StringComparison.Ordinal); // ein Reiterwechsel schließt nichts
        // bei eingeklappter Schublade ist auch das Panel „Agenten“ display:none (sidebar.js: Lage nur bei
        // onOpened oder bei onSelect mit offener Leiste); das Zeigen kommt dann mit onOpened.
        Assert.Contains("detail.setShown(id === 'agents' && sidebar.isOpen());", onSelect, StringComparison.Ordinal);
        var onOpened = Block(code, "onOpened: id => {", "onHidden:");
        Assert.Contains("detail.setShown(id === 'agents');", onOpened, StringComparison.Ordinal);
        // Die Lage merkt agent-detail.js laufend (scroll-Hörer), nicht erst in setShown(false) – dort ist das
        // Detail schon display:none. Beim Einklappen der Schublade gilt dasselbe (onHidden), sonst ginge der Bildlauf verloren.
        var onHidden = Block(code, "onHidden: () => {", "overlays,");
        Assert.Contains("detail.setShown(false);", onHidden, StringComparison.Ordinal);
        // sidebar.js kennt das Detail (Fokus beim Verbergen).
        Assert.Contains("detail: byId('agent-detail')", code, StringComparison.Ordinal);
        var escape = Block(code, "byId('sidebar').addEventListener('keydown'", ");\n");
        Assert.Contains("sidebar.currentTab() === 'agents'", escape, StringComparison.Ordinal); // Esc schließt kein verborgenes Detail
    }

    [Fact]
    public void Esc_der_Vorschau_schliesst_kein_Detail()
    {
        var code = MainCode();
        var esc = Block(code, "case 'preview-escape':", "default: break;");
        Assert.DoesNotContain("drawerOpen", esc, StringComparison.Ordinal);
        Assert.DoesNotContain("closeDetailKeepingFocus", esc, StringComparison.Ordinal);
        Assert.DoesNotContain("'drawer'", esc, StringComparison.Ordinal);
    }

    [Fact]
    public void Kein_Schliessen_durch_Terminal_Vorschau_Nutzung()
    {
        var code = MainCode();
        foreach (var gone in new[] { "terminalHost.addEventListener('pointerdown'", "previewLayer.addEventListener('pointerdown'",
            "usageLayer.addEventListener('pointerdown'", "onPointerDown:", "onShown:" })
            Assert.DoesNotContain(gone, code, StringComparison.Ordinal);
        var docked = Block(code, "bridge.on('preview-docked',", "\n});");
        Assert.DoesNotContain("detail", docked, StringComparison.Ordinal);
        Assert.Contains("views.attach(m.tab, requestFromState(m.path, m.kind, m.state));", docked, StringComparison.Ordinal);
        // Übrig bleibt allein closeDetailKeepingFocus (Einklappen, Esc der Vorschau, „Agenten“ der Statusleiste).
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(code, @"detail\.close\("));
        var keeping = Block(code, "function closeDetailKeepingFocus() {", "\n}");
        Assert.Contains("detail.close();", keeping, StringComparison.Ordinal);
    }

    // dieselbe Detailansicht mit ?lang=en – Beschriftungen, Knöpfe, Hinweise und Leertexte englisch.
    [Fact]
    public void Detail_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-detail.js", "detail-format.js", "agent-states.js", "icons.js").Check(FakeDom + """
        detail.open('x');
        eq(message().textContent, 'Loading…', 'Platzhalter');
        const back = one(root, 'detail__list');
        eq([back.attrs['aria-label'], back.attrs.title, plainWords(back.textContent)], ['Back to list (Esc)', 'Back to the list (Esc)', 'List'], 'Liste');
        const long = Array.from({ length: 30 }, (_, i) => 'z' + (i + 1)).join('\n');
        const d = det();
        d.briefing = long;
        d.entries[0].text = long;
        detail.update(msg(d));
        eq(tabWords().map(w => w.replace(/ \(\d+\)$/, '')), ['History', 'Output', 'Files', 'Messages'], 'Reiter');
        eq(tabOf('terminal').attrs.title, 'Output as in the terminal', 'Tooltip der Ausgabe');
        eq(byClass(root, 'detail__heading').map(h => h.textContent), ['Prompt', 'Work', 'Result'], 'Überschriften');
        const toggle = one(root, 'detail__briefing-toggle');
        eq(toggle.textContent, 'Show full prompt (30 lines)', 'Auftrag zeigen');
        toggle.fire('click');
        eq(toggle.textContent, 'Collapse prompt', 'Auftrag einklappen');
        eq([!!button('Copy result'), !!button('Copy transcript'), !!button('Expand all')], [true, true, true], 'Knöpfe');
        button('Expand all').fire('click');
        eq(one(root, 'detail__all').textContent, 'Collapse all', 'Alle zuklappen');
        const edit = stepOf(4);
        eq(one(edit, 'step__path').attrs.title, 'Open: C:\\p\\src\\a.cs', 'Pfad-Tooltip');
        eq(walk(one(edit, 'step__actions'), n => n.tagName === 'BUTTON').map(b => b.textContent), ['Copy', 'Open in editor'], 'Schrittknöpfe');
        detail.update(msg({ summary: sum({ state: 'waiting', hasTranscript: false, version: 50,
          attention: { kind: 'permission', tool: 'Bash', summary: 'dotnet test', since: T(10, 4, 0) } }), briefing: null, result: null, entries: [] }));
        eq(one(root, 'detail__briefing-empty').textContent, 'No prompt known.', 'kein Auftrag');
        eq(one(root, 'detail__work-empty').textContent, "This agent's transcript is not available yet.", 'kein Protokoll');
        eq(plainWords(one(root, 'detail__notice').textContent), 'Waiting for your permission in the terminal: Bash "dotnet test"', 'Wartehinweis');
        eq(one(root, 'detail__result-empty').textContent, 'No result yet – the agent is running.', 'Ergebnis offen');
        detail.update(msg({ summary: sum({ kind: 'teammate', state: 'done', finished: T(10, 4, 0), version: 51 }), briefing: 'Teste',
          result: null, entries: [{ seq: 1, kind: 'briefing', text: 'Teste', status: 'ok' }] }));
        eq(one(root, 'detail__hint').textContent, "Talk to it via Claude's agent panel in the terminal (↑/↓, Enter, x)", 'Teammate-Hinweis');
        eq(one(root, 'detail__result-empty').textContent, 'No result reported.', 'fertig ohne Ergebnis');
        eq(one(root, 'detail__work-empty').textContent, 'No work steps yet.', 'ohne Schritte');
        detail.update({ type: 'agent-detail', id: 'x', detail: null });
        eq(message().textContent, 'No data available for this agent.', 'keine Daten');
        eq(/[äöüÄÖÜß„“]/.test(root.textContent), false, 'kein deutsches Zeichen');
        """);
}
