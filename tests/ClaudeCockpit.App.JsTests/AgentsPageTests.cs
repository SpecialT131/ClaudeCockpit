// AgentsPageTests.cs – Tests für agents-page.js
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentsPageTests
{
    private const string Setup = """
        // UX Teil 3, Task 3: Wort und Namen der Einklapp-Zeilen stehen getrennt; der Test liest sie als „Wort (Namen)“.
        const moreLine = row => text(row, 'tile-more__text') + (text(row, 'tile-more__names') ? ` (${text(row, 'tile-more__names')})` : '');
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const sent = () => posted.map(j => JSON.parse(j));
        const types = () => sent().map(m => m.type);
        const logs = () => sent().filter(m => m.type === 'log');
        const details = () => sent().filter(m => m.type === 'agent-detail').map(m => m.id);
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ type, ...fields }));
        const agents = (list, workflows = [], version = 1) => host('agents', { snapshot: snap(list, workflows, version) });

        // Seite wie agents.html (ohne #file-menu und #session-tasks: die legt der Code an, L-C3)
        const app = node('div', 'app', 'aw-app');
        const head = node('header', 'aw-head', 'aw-head');
        const headIcon = node('span', 'aw-head-icon', 'aw-head__icon');
        const titleEl = node('h1', 'aw-title', 'aw-head__title');
        titleEl.append('Agenten');
        const subEl = node('p', 'aw-sub', 'aw-head__sub');
        const folderEl = node('span', 'aw-folder', 'aw-head__folder');
        folderEl.hidden = true;
        const sepEl = node('span', 'aw-sub-sep', 'aw-head__sep');
        sepEl.hidden = true;
        const gitEl = node('span', 'aw-git', 'aw-head__git');
        gitEl.hidden = true;
        subEl.append(folderEl, sepEl, gitEl);
        const countsEl = node('span', 'aw-counts', 'aw-head__counts');
        countsEl.setAttribute('role', 'status');
        const views = node('div', 'aw-views', 'aw-views wb-seg');
        views.setAttribute('role', 'tablist');
        const tabs = [['tiles', 'Kacheln'], ['list', 'Liste'], ['messages', 'Nachrichten'], ['history', 'Verlauf']].map(([key, label]) => {
          const tab = node('button', `aw-view-${key}`, 'aw-view');
          tab.setAttribute('type', 'button');
          tab.setAttribute('role', 'tab');
          tab.setAttribute('aria-selected', String(key === 'tiles'));
          tab.setAttribute('tabindex', key === 'tiles' ? '0' : '-1');
          tab.append(label);
          return tab;
        });
        views.append(...tabs);
        head.append(headIcon, titleEl, subEl, countsEl, views);
        const banners = node('div', 'banners', 'banner-stack');
        const bodyEl = node('div', null, 'aw-body');
        const left = node('div', 'aw-left', 'aw-left');
        left.clientWidth = 1100;
        const empty = node('p', 'aw-empty', 'aw-empty');
        empty.append('Noch keine Agenten in dieser Sitzung. Neue Agenten erscheinen hier, sobald sie starten.');
        empty.hidden = true;
        const framesEl = node('div', 'aw-frames', 'aw-frames');
        const messagesEl = node('div', 'aw-messages', 'aw-messages');
        messagesEl.hidden = true;
        const historyEl = node('div', 'aw-history', 'aw-history');
        historyEl.hidden = true;
        left.append(empty, framesEl, messagesEl, historyEl);
        const detailRoot = node('section', 'aw-detail', 'agent-detail aw-detail');
        bodyEl.append(left, detailRoot);
        const keysEl = node('p', 'aw-keys', 'aw-keys');
        const help = node('div', 'aw-help', 'aw-overlay aw-help wb-glass');
        help.setAttribute('role', 'dialog');
        help.hidden = true;
        const peek = node('div', 'aw-peek', 'aw-overlay aw-peek wb-glass');
        peek.setAttribute('role', 'dialog');
        peek.hidden = true;
        const choice = node('div', 'editor-choice', 'editor-choice');
        choice.hidden = true;
        app.append(head, banners, bodyEl, keysEl, help, peek, choice);
        document.body.append(app);

        const KEY = 'cockpit.agentWindow.selected';
        const store = new Map();
        let storageThrows = false;
        const storage = {
          getItem: k => { if (storageThrows) throw new Error('gesperrt'); return store.has(k) ? store.get(k) : null; },
          setItem: (k, v) => { if (storageThrows) throw new Error('gesperrt'); store.set(k, String(v)); },
        };
        let started = 0;
        const themes = [];
        // Schein-Fenster (Task 10): blur verwirft eine vorgemerkte Taste.
        const win = { listeners: {}, addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); },
          fire(type) { for (const fn of this.listeners[type] ?? []) fn({ type }); } };
        const open = (extra = {}) => createAgentsPage({ bridge, byId: id => document.getElementById(id), doc: document, storage,
          startBridge: () => { started++; }, setTheme: t => themes.push(t), win, ...extra });

        const stopEl = key => walk(left, n => n.dataset.stop === key)[0] ?? null;
        const tileOf = id => walk(left, n => n.dataset.key === 'a:' + id)[0] ?? null;
        const folded = () => { const row = stopEl('d:main'); return !!row && !row.hidden; };   // „n fertig“ sichtbar
        const waiting = (id, f = {}) => agent(id, { state: 'waiting', attention: { kind: 'question', summary: 'Weiter?', since: iso(50) }, ...f });
        const step = (seq, spawnedId) => ({ seq, kind: 'tool', tool: 'Agent', title: '', text: 'Explore „Suche“', detail: 'Finde', detailStyle: 'content',
          output: null, status: 'pending', path: null, diff: null, spawnedId });
        const detailOf = (summary, entries = []) => ({ id: summary.id, detail: { summary, briefing: 'Auftrag', result: null, entries, files: [], rounds: [] } });

        // Task 10: Tasten, Ansichten, Nachrichten, Dateien
        const press = (target, k, f = {}) => target.fire('keydown', { type: 'keydown', key: k, repeat: false, ...f });
        const release = (target, k, f = {}) => target.fire('keyup', { type: 'keyup', key: k, ...f });
        const ctrlTab = (target = document.activeElement, f = {}) => press(target, 'Tab', { keyCode: 9, ctrlKey: true, ...f });
        const focused = () => document.activeElement;
        const viewOf = () => tabs.map(t => t.attrs['aria-selected']);
        const opens = () => sent().filter(m => m.type === 'open-file');
        const frameEl = key => walk(left, n => n.dataset.frame === key)[0] ?? null;
        const party = (key, name) => ({ key, name, color: null });
        const item = (id, kind, x = {}) => ({ id, kind, at: iso(500), from: party('main', 'Haupt'), to: party('a', 'a'), summary: 'Bitte suchen',
          text: 'Bitte suchen.', truncated: false, control: null, delivery: null, deliveredAt: null, round: 1, roundState: null, runKey: null,
          sessionId: 's1', currentSession: true, ...x });
        const wfile = (rel, line, changed) => ({ path: 'C:\\p\\' + rel, relPath: rel, kind: changed ? 'modified' : 'read', first: iso(100),
          last: changed ?? iso(200), lastChanged: changed, count: 1, added: 0, removed: 0, line, hasChanges: changed !== null, currentSession: true,
          touches: [{ agentId: 'a', name: 'a', kind: changed ? 'modified' : 'read', first: iso(100), last: changed ?? iso(200), count: 1, added: 0,
            removed: 0, line, sessionId: 's1', currentSession: true }] });
        // Lauf w1, fertig seit 10:05 (die Frist von 30 s ist um): in den Kacheln eine Zeile.
        const doneRun = (ids = ['w', 'v']) => runOf([gate({ index: 0, title: 'Sammeln', state: 'done', total: ids.length, done: ids.length, agentIds: ids })],
          { state: 'done', started: 10, finished: 300, agentCount: ids.length, doneCount: ids.length });
        const runAgents = () => [agent('a', { started: 0 }), wa('w', { state: 'done', started: 10, finished: 200 }),
          wa('v', { state: 'done', started: 20, finished: 250 })];
        // Fix FB-4b: der Bildlauf geht nur über scrollWithin (dom.js) an #aw-left, nie über scrollIntoView. frameLayout()
        // gibt der Spalte Maße (ab y = 100, 400 px hoch, Inhalt fast unbegrenzt) und den Rahmen run:‹k› feste Rechtecke bei
        // FRAME_Y (sie rücken nicht mit, so verschiebt jeder Bildlauf zu einem Rahmen scrollTop um dieselbe Strecke);
        // rolls hält jede Verschiebung von left.scrollTop fest, rollsTo(k) zählt die Bildläufe zum Rahmen des Laufs k.
        const FRAME_Y = { 'run:w1': 3000, 'run:w2': 4000, 'run:w3': 5000, 'run:w4': 6000, 'run:w5': 7000, 'run:w6': 8000 };
        const rolls = [];
        const frameLayout = () => {
          let top = 0;
          Object.defineProperty(left, 'scrollTop', { get: () => top, set: v => { rolls.push(v - top); top = v; }, configurable: true });
          left.rect = { left: 0, top: 100, right: 1100, bottom: 500 };
          left.clientHeight = 400;
          left.scrollHeight = 1e9;
          layout = n => {
            const y = FRAME_Y[n.dataset.frame];
            return y === undefined ? null : { left: 8, top: y, right: 1092, bottom: y + 300 };
          };
        };
        const rollsTo = key => rolls.filter(d => d === FRAME_Y[`run:${key}`] - 100).length;

        """;

    private static void Check(string body) =>
        JsModule.Load("agents-page.js", "bridge.js", "icons.js", "agent-window-keys.js").Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + body);

    [Fact]
    public void Bereitmeldung_genau_einmal() => Check("""
        const page = open();
        eq([started, types()], [0, []], 'vor start(): Bridge zu, nichts gesendet');
        page.start();
        page.start();
        eq([started, sent()], [1, [{ type: 'agents-ready' }]], 'start(): Bridge an, genau einmal agents-ready ohne Felder');
        eq(keysEl.textContent.startsWith('←↑↓→ wählen'), true, 'Tastenzeile unten');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Fuss_mit_Tasten_Chips() => Check("""
        // UX Teil 3, Task 6 (R0-12): je Paar span.aw-keys__item > kbd.wb-kbd (Tasten) + Wort; title = KEY_LINE.
        open().start();
        const items = walk(keysEl, n => n.className === 'aw-keys__item');
        eq(items.length, 7, 'sieben Paare');
        eq(items.map(i => [i.children[0].tagName, i.children[0].className, i.children[0].textContent]),
          KEY_LINE_PARTS.map(p => ['KBD', 'wb-kbd', p.keys]), 'erstes Kind: kbd mit den Tasten');
        eq(items.map(i => i.textContent), KEY_LINE_PARTS.map(p => `${p.keys} ${p.word}`), 'Wortlaut');
        eq(keysEl.attrs.title, KEY_LINE, 'title');
        eq(keysEl.textContent.startsWith('←↑↓→ wählen'), true, 'Tastenzeile unten');
        """);

    [Fact]
    public void Erste_Auswahl_über_chooseSelection_und_gemerkt() => Check("""
        open().start();
        agents([agent('a', { started: 0 }), waiting('b', { started: 5 }), agent('c', { started: 9 })]);
        eq([store.get(KEY), details()], ['b', ['b']], 'der dringendste (wartet) gewählt, gemerkt, Detail angefragt');
        eq([tileOf('b').dataset.selected, stopEl('a:b').attrs['aria-current'], detailRoot.dataset.empty], ['true', 'true', 'false'], 'Kachel gewählt');
        eq(document.activeElement === stopEl('a:b'), true, 'Fokus beim Öffnen auf der Auswahl (A12)');
        agents([agent('a', { started: 0 }), agent('b', { started: 5, version: 2 }), agent('c', { started: 9 })], [], 2);
        eq([details(), store.get(KEY)], [['b'], 'b'], 'neue Daten: Auswahl bleibt, keine neue Anfrage');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Gemerkte_Auswahl_gilt_beim_Öffnen() => Check("""
        store.set(KEY, 'c');
        open().start();
        agents([agent('a', { started: 0 }), waiting('b', { started: 5 }), agent('c', { started: 9 })]);
        eq([details(), tileOf('c').dataset.selected], [['c'], 'true'], 'die letzte Auswahl, wenn es sie noch gibt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Gemerkte_Auswahl_fehlt_dann_der_dringendste() => Check("""
        store.set(KEY, 'weg');
        open().start();
        agents([agent('a', { started: 0 }), agent('c', { started: 9 })]);
        eq([details(), store.get(KEY)], [['c'], 'c'], 'ohne gemerkten Agenten: der jüngste laufende');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Speicher_wirft_keine_Ausnahme() => Check("""
        storageThrows = true;
        const page = open();
        page.start();
        agents([agent('a', { started: 0 }), waiting('b', { started: 5 })]);
        eq([details(), tileOf('b').dataset.selected, logs()], [['b'], 'true', []], 'Lesen und Schreiben werfen: die Seite läuft weiter');
        stopEl('a:a').fire('click', { detail: 1 });
        eq([details(), logs()], [['b', 'a'], []], 'auch beim Wechsel');
        """);

    [Fact]
    public void Ohne_Speicher_läuft_die_Seite() => Check("""
        open({ storage: null }).start();
        agents([agent('a')]);
        eq([details(), logs()], [['a'], []], 'storage null');
        """);

    [Fact]
    public void Detail_folgt_der_Auswahl() => Check("""
        open().start();
        agents([agent('a', { started: 0 }), waiting('b', { started: 5 })]);
        stopEl('a:a').fire('click', { detail: 1 });
        eq([details(), store.get(KEY), tileOf('a').dataset.selected, tileOf('b').dataset.selected ?? null], [['b', 'a'], 'a', 'true', null],
          'Klick wählt: Detail des neuen Agenten, gemerkt');
        stopEl('a:a').fire('click', { detail: 1 });
        eq(details(), ['b', 'a'], 'gleicher Agent: keine neue Anfrage');
        host('agent-detail', detailOf(agent('a', { started: 0 })));
        eq(walk(detailRoot, n => n.className === 'detail__name')[0].textContent, 'a', 'Detail zeigt den gewählten Agenten');
        agents([], [], 2);
        eq([details(), detailRoot.dataset.empty, empty.hidden], [['b', 'a', ''], 'true', false], 'ohne Agenten: keine Auswahl, Detail leer');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ohne_Auswahl_zeigt_das_Detail_nichts() => Check("""
        open().start();
        eq(detailRoot.dataset.empty, 'true', 'vor den Daten: leer (der Satz „Links einen Agenten wählen.“ ist verborgen)');
        agents([]);
        eq([detailRoot.dataset.empty, details()], ['true', []], 'ohne Agenten: leer, keine Anfrage');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Nach_jedem_agents_refreshAgents() => Check("""
        store.set(KEY, 'a');
        open().start();
        const a = agent('a', { started: 0 });
        agents([a, waiting('b', { started: 5, callerId: 'a' })]);
        host('agent-detail', detailOf(a, [step(1, 'b')]));
        const state = () => walk(detailRoot, n => n.className.startsWith('step__agent '))[0];
        eq([state().className, walk(state(), n => n.className === 'step__agent-label')[0].textContent], ['step__agent state-waiting', 'wartet'],
          'Zustand des gestarteten Agenten aus dem Snapshot');
        const origin = () => walk(detailRoot, n => n.className === 'detail__origin')[0];
        eq(origin().textContent, 'gestartet von Hauptsitzung', '„gestartet von“ aus dem Snapshot');
        agents([{ ...a, callerId: 'c', version: 2 }, agent('b', { started: 5, callerId: 'a', state: 'done', finished: 590, version: 2 }),
          agent('c', { name: 'Chef', started: 1 })], [], 2);
        eq([state().className, details()], ['step__agent state-done', ['a']], 'neuer Zustand ohne neue Version des Details');
        eq(origin().textContent, 'gestartet von Chef', 'Aufrufer aus dem neueren Snapshot (Link)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Zum_Agenten_und_gestartet_von_wählen_den_Agenten() => Check("""
        store.set(KEY, 'a');
        open().start();
        const a = agent('a', { started: 0 });
        const b = agent('b', { started: 5, callerId: 'a' });
        agents([a, b]);
        host('agent-detail', detailOf(a, [step(1, 'b')]));
        const go = walk(detailRoot, n => n.className.includes('step__agent-open'))[0];
        go.focus();
        go.fire('click', { type: 'click', detail: 1 });
        eq([details(), tileOf('b').dataset.selected, document.activeElement === stopEl('a:b')], [['a', 'b'], 'true', true],
          'Klick auf „Zum Agenten“: Auswahl und Fokus auf seine Kachel');
        host('agent-detail', detailOf(b));
        const link = walk(detailRoot, n => n.className.includes('detail__origin-link'))[0];
        link.focus();
        link.fire('keydown', { type: 'keydown', key: 'Enter' });
        eq([details(), tileOf('a').dataset.selected, document.activeElement === stopEl('a:a')], [['a', 'b', 'a'], 'true', false],
          'Eingabetaste auf „gestartet von“: gewählt, Fokus noch nicht bewegt');
        link.fire('keydown', { type: 'keydown', key: 'Enter', repeat: true });
        eq(details(), ['a', 'b', 'a'], 'Wiederholung ohne Wirkung');
        document.activeElement.fire('keyup', { type: 'keyup', key: 'Enter' });
        eq(document.activeElement === stopEl('a:a'), true, 'nach dem Loslassen: Fokus auf die Kachel des Aufrufers');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Kopf_mit_Zählern_und_Branch() => Check("""
        open().start();
        agents([waiting('a', { started: 0 }), agent('b', { started: 1 }), agent('c', { started: 2 }),
          agent('d', { started: 3, state: 'done', finished: 4 }), agent('x', { started: 4, state: 'error', finished: 5 }),
          agent('e', { started: 3, currentSession: false, state: 'done', finished: 4 }),
          agent('y', { started: 3, currentSession: false, state: 'error', finished: 4 })]);
        const chips = () => byClass(countsEl, 'aw-chip');
        eq([titleEl.textContent, plainWords(countsEl.textContent)], ['Agenten', '1 wartet 2 laufen 1 Fehler'], 'Chips nur der aktuellen Sitzung, ohne „fertig“ (P7, R0-2)');
        eq(chips().map(n => n.className), ['wb-chip wb-chip--state aw-chip state-waiting', 'wb-chip wb-chip--state aw-chip state-running',
          'wb-chip wb-chip--state aw-chip state-error'], 'mit Farbe je Zustand, kein zweiter Fehler-Chip');
        const headSymbol = byClass(headIcon, 'wb-icon');
        eq([headSymbol.length, headSymbol[0].className.includes('wb-icon--head'), headSymbol[0].textContent], [1, true, ICONS.agents], 'Symbol „agents“ im Kopf');
        eq([folderEl.hidden, sepEl.hidden, gitEl.hidden], [true, true, true], 'ohne Ordner und git: Unterzeile leer');
        host('session', { info: { cwd: 'C:\\work\\Werkbank'} });
        eq([folderEl.hidden, folderEl.textContent, sepEl.hidden], [false, 'Werkbank', true], 'Ordner sichtbar, Trenner verborgen');
        host('git', { snapshot: { state: 'ok', branch: 'feat/x', head: 'abc1234', upstream: null, ahead: 0, behind: 0, changedTotal: 2,
          changed: [{ path: 'a.txt', kind: 'modified' }, { path: 'b.txt', kind: 'added' }], commits: [] } });
        eq([gitEl.hidden, text(gitEl, 'aw-head__git-value'), walk(gitEl, n => n.attrs.class === 'branch-icon').length, gitEl.tagName, sepEl.hidden], [false, 'feat/x · 2', 1, 'SPAN', false],
          '⎇ Branch · n als Anzeige (SVG, kein Knopf), Trenner sichtbar');
        eq(gitEl.attrs.title, 'Branch feat/x\n2 nicht committete Dateien\nOhne Upstream', 'Tooltip wie die Statusleiste ohne „Klicken zeigt die Liste.“');
        host('git', { snapshot: { state: 'no-repo' } });
        eq([gitEl.hidden, sepEl.hidden, folderEl.hidden], [true, true, false], 'außerhalb eines Repositorys git und Trenner verborgen');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Takt_schreibt_die_Chips_nicht_neu() => Check("""
        // UX Teil 3, Task 4 (Review Focus 2): #aw-counts ist eine Live-Region; Takt und gleiche Zustände schreiben nichts neu.
        open().start();
        agents([agent('a', { started: 0 }), agent('x', { started: 1, state: 'error', finished: 2 })]);
        const before = byClass(countsEl, 'aw-chip');
        eq(before.length, 2, 'läuft und Fehler');
        advance(1000); advance(1000); advance(1000);
        agents([agent('a', { started: 0 }), agent('x', { started: 1, state: 'error', finished: 2 })], [], 2);
        const after = byClass(countsEl, 'aw-chip');
        eq(after.length === before.length && after.every((n, i) => n === before[i]), true, 'dieselben Chip-Knoten');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Kopf_zeigt_zu_altes_git_und_Fehler_mit_Symbol_und_Zustand() => Check("""
        // Fix-Welle, Befund 4: Zustand immer Symbol, Text und Farbe (Farbe über data-state in agent-window.css).
        open().start();
        agents([agent('a', { started: 0 })]);
        const markOf = () => byClass(gitEl, 'aw-head__git-mark')[0];
        host('git', { snapshot: { state: 'ok', branch: 'main', head: 'abc1234', upstream: null, ahead: 0, behind: 0, changedTotal: 0, changed: [], commits: [] } });
        eq([gitEl.dataset.state, markOf().textContent, markOf().children.length], ['ok', '', 0], 'in Ordnung: kein Symbol');
        host('git', { snapshot: { state: 'too-old', hint: 'git ≥ 2.45 nötig' } });
        eq([gitEl.hidden, gitEl.dataset.state, markOf().textContent !== '' || markOf().children.length > 0, text(gitEl, 'aw-head__git-value')],
           [false, 'warn', true, 'git ≥ 2.45 nötig'], 'zu altes git: Zustand warn, Symbol, Wort');
        host('git', { snapshot: { state: 'error', hint: 'git antwortet nicht.' } });
        eq([gitEl.hidden, gitEl.dataset.state, markOf().textContent !== '' || markOf().children.length > 0], [false, 'error', true], 'Fehler: Zustand error, Symbol');
        host('git', { snapshot: { state: 'ok', branch: 'main', head: 'abc1234', upstream: null, ahead: 0, behind: 0, changedTotal: 0, changed: [], commits: [] } });
        eq([gitEl.dataset.state, markOf().textContent, markOf().children.length], ['ok', '', 0], 'wieder in Ordnung: Symbol weg');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Leersatz_erst_nach_dem_ersten_agents() => Check("""
        open().start();
        host('config', { terminal: { theme: 'light' }, agents: {}, agentWindow: {} });
        eq(empty.hidden, true, 'config vor agents: kein Leersatz');
        agents([]);
        eq(empty.hidden, false, 'agents mit leerer Liste: Leersatz');
        agents([agent('a', { started: 0 })]);
        eq(empty.hidden, true, 'mit Agent verborgen');
        """);

    [Fact]
    public void Config_setzt_Terminalschema() => Check("""
        // Plan „Terminal-Aussehen“, Task 2 (TA4, Ruling PF-3): Schema aus config.terminal.colorScheme auf demselben Weg wie das Thema.
        const schemes = [];
        open({ setTermScheme: s => schemes.push(s) }).start();
        host('config', { terminal: { theme: 'light', colorScheme: 'windows' }, agents: {} });
        host('config', { agents: {} });
        eq([schemes.length, schemes[0], schemes[1], themes], [2, 'windows', undefined, ['light', undefined]], 'Schema wie das Thema, fehlt es: undefined');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Config_setzt_Thema_Raster_und_Einklappfrist() => Check("""
        open().start();
        host('config', { terminal: { theme: 'light' }, agents: { collapseDoneSeconds: 5 }, agentWindow: { tileMinWidth: 400, tileMinHeight: 250 } });
        agents([agent('a', { started: 0 }), agent('b', { started: 1, state: 'done', finished: 598 })]);
        eq([themes, left.style.props['--tile-min-w'], left.style.props['--tile-min-h']], [['light'], '400px', '250px'], 'Thema und Mindestmaße (Raster mit dem ersten agents)');
        eq([folded(), tileOf('b') !== null], [false, true], 'innerhalb der Frist steht die Familie');
        advance(4000);
        eq([folded(), tileOf('b')], [true, null], 'nach 5 s eingeklappt (1-s-Takt)');
        host('config', { agents: { collapseDoneSeconds: 0 }, agentWindow: {} });
        eq([themes.length, themes[1], folded(), tileOf('b') !== null, left.style.props['--tile-min-w']], [2, undefined, false, true, '340px'],
          '0 = nie einklappen; fehlende Werte: Standard');
        eq(logs(), [], 'keine Fehler');
        """);

    // markdownit/prism gehen an die Detailansicht (createMarkdownDom); config.agents.markdown schaltet
    // die Aufbereitung (fehlt = an); fehlt markdown-it (null), einmal log warn und Rohtext; ohne Angabe still wie bisher.
    // Schein-Fabrik statt markdown-it: jeder Text ein Absatz (die Tokens prüft MarkdownDomTests).
    [Fact]
    public void Agententexte_als_Markdown_und_Abschalten() => Check("""
        const fake = () => ({ parse: src => [{ type: 'paragraph_open', nesting: 1, level: 0 },
          { type: 'inline', nesting: 0, children: [{ type: 'text', nesting: 0, content: src }] }, { type: 'paragraph_close', nesting: -1 }] });
        open({ markdownit: fake }).start();
        agents([agent('a', { started: 0 })]);
        host('agent-detail', { id: 'a', detail: { summary: agent('a', { started: 0 }), briefing: 'Auftrag', result: 'Fertig.', entries: [],
          files: [], rounds: [] } });
        const mds = () => walk(detailRoot, n => n.className === 'md');
        const result = () => walk(detailRoot, n => n.className === 'detail__text detail__result')[0];
        eq([mds().length, one(result(), 'md') ? one(result(), 'md').textContent : null], [2, 'Fertig.'], 'Auftrag und Ergebnis aufbereitet');
        host('config', { agents: { markdown: false }, agentWindow: {} });
        eq([mds().length, result().textContent], [0, 'Fertig.'], 'agents.markdown = false: Rohtext');
        host('config', { agents: {}, agentWindow: {} });
        eq(mds().length, 2, 'ohne Angabe wieder an');
        eq(logs(), [], 'keine Fehler');
        """);

    // Relative Datei-Links lösen beide Fenster gegen denselben Ordner auf – den geprüften
    // Arbeitsordner der Sitzung (Host: session { info: { cwd } } im Handschlag, dieselbe Wurzel wie files.root der
    // Hauptseite). Vorher nahm das Agentenfenster snapshot.cwd, das cwd der letzten Hooks der Hauptsitzung; es folgt einem
    // cd von Claude (Doku code.claude.com/docs/en/hooks: „the new directory after Claude runs cd“).
    [Fact]
    public void Relative_Links_gegen_den_Arbeitsordner_der_Sitzung() => Check("""
        const fake = () => ({ parse: () => [{ type: 'paragraph_open', nesting: 1, level: 0 },
          { type: 'inline', nesting: 0, children: [{ type: 'link_open', nesting: 1, attrs: [['href', 'docs/a.md']] },
            { type: 'text', nesting: 0, content: 'Plan' }, { type: 'link_close', nesting: -1 }] }, { type: 'paragraph_close', nesting: -1 }] });
        open({ markdownit: fake }).start();
        const shows = () => sent().filter(m => m.type === 'show-in-main' || m.type === 'open-file').map(m => [m.type, m.path]);
        const result = () => walk(detailRoot, n => n.className === 'detail__text detail__result')[0];
        host('agents', { snapshot: { ...snap([agent('a', { started: 0 })]), cwd: 'C:\\p\\src' } });   // Claude war mit cd in src
        host('agent-detail', { id: 'a', detail: { summary: agent('a', { started: 0 }), briefing: 'Auftrag', result: '[Plan](docs/a.md)',
          entries: [], files: [], rounds: [] } });
        const link = () => walk(result(), n => n.tagName === 'A')[0];
        link().click();
        eq(shows(), [], 'vor session: kein Arbeitsordner bekannt – nichts (nicht das cwd der Hooks)');
        host('session', { info: { cwd: 'C:\\p' } });
        link().click();
        eq(shows(), [['show-in-main', 'C:\\p\\docs\\a.md']], 'gegen den Arbeitsordner der Sitzung, nicht gegen C:\\p\\src');
        host('session', { info: { cwd: null } });
        link().click();
        eq(shows().length, 1, 'ohne Arbeitsordner (vom Host abgelehnt): nichts');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ohne_markdown_it_eine_Warnung() => Check("""
        open({ markdownit: null }).start();
        eq(logs().map(m => [m.level, m.text]), [['warn', 'markdown-it fehlt – Agententexte der Detailansicht als Text.']], 'einmal log warn');
        agents([agent('a', { started: 0 })]);
        host('agent-detail', { id: 'a', detail: { summary: agent('a', { started: 0 }), briefing: 'Auftrag', result: '**R**', entries: [],
          files: [], rounds: [] } });
        eq([walk(detailRoot, n => n.className === 'md').length, logs().length], [0, 1], 'Rohtext, keine weitere Meldung');
        """);

    [Fact]
    public void Takt_nur_solange_etwas_läuft_oder_einklappt() => Check("""
        store.set(KEY, 's');
        open().start();
        eq(timers.size, 0, 'ohne Daten kein Takt');
        const s = agent('s', { started: 1, state: 'done', finished: 500 }); // gewählt: klappt nie ein, Frist längst vorbei
        agents([agent('a', { started: 0 }), s]);
        eq([timers.size, details()], [1, ['s']], 'läuft: Takt');
        const status = () => [one(tileOf('a'), 'tile__state'), one(tileOf('a'), 'tile__time')].map(p => p.textContent).join(' · '); // Teile getrennt gelesen
        eq(status(), 'läuft · 10:00', 'Laufzeit');
        advance(2000);
        eq(status(), 'läuft · 10:02', 'Laufzeit zählt im Takt');
        agents([agent('a', { started: 0, state: 'done', finished: 602, version: 2 }), s], [], 2);
        eq(timers.size, 1, 'fertig, Frist läuft: Takt bleibt');
        advance(31000);
        eq([timers.size, folded()], [0, true], 'eingeklappt: Takt aus');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Untätig_Beginn_neu_nach_einer_Runde() => Check("""
        store.set(KEY, 's'); // gewählt ist s (die Auswahl klappte nie ein, U4)
        open().start();
        const T0 = clock;
        const idleLine = () => { const row = stopEl('u:main'); return !!row && !row.hidden ? moreLine(row) : null; };
        const s = agent('s', { started: 5 });
        const t = (state, version) => agent('t', { kind: 'teammate', started: 0, state, version });
        agents([t('idle', 1), s]);
        eq([details(), timers.size, tileOf('t') !== null, idleLine()], [['s'], 1, true, null], 'eben untätig: Kachel, Takt läuft');
        advance(30000);
        eq([tileOf('t') !== null, idleLine()], [true, null], 'genau die Frist: noch nicht (strikt)');
        advance(1000);
        eq([clock - T0, tileOf('t'), idleLine()], [31000, null, '1 untätig (t)'], 'nach der Frist eingeklappt');
        agents([t('running', 2), s], [], 2);
        eq([tileOf('t') !== null, idleLine()], [true, null], 'neue Runde: Kachel sofort wieder da');
        advance(4000);
        agents([t('idle', 3), s], [], 3);
        advance(5000);
        eq([clock - T0, tileOf('t') !== null, idleLine()], [40000, true, null], 'wieder untätig ab 35 s: bei 40 s noch Kachel');
        advance(25000);
        eq([tileOf('t') !== null, idleLine()], [true, null], 'bei 65 s (30 s ab dem neuen Beginn) noch Kachel');
        advance(1000);
        eq([clock - T0, tileOf('t'), idleLine()], [66000, null, '1 untätig (t)'], 'bei 66 s eingeklappt');
        stopEl('u:main').fire('click', { detail: 1 });
        eq([idleLine(), stopEl('u:main').attrs['aria-expanded'], tileOf('t') !== null], ['1 untätig', 'true', true],
          'Klick: aufgeklappt (idleExpanded enthält den Rahmen)');
        advance(2000);
        eq([idleLine(), tileOf('t') !== null], ['1 untätig', true], 'bleibt aufgeklappt über den Takt');
        stopEl('u:main').fire('click', { detail: 1 });
        eq([idleLine(), stopEl('u:main').attrs['aria-expanded'], tileOf('t')], ['1 untätig (t)', 'false', null], 'zweiter Klick: wieder eingeklappt');
        eq(logs(), [], 'keine Fehler');
        """);

    // Unter der Maus merkt die Seite nach jedem Zeichnen in den Kacheln die Wurzeln
    // der gezeigten Familien (ui.keepRoots) und gibt sie beim nächsten Zeichnen mit. Ein Auswahlwechsel gibt sie nicht frei,
    // das Verlassen der Spalte und ein Klick auf „n untätig“ bzw. „n fertig“ schon; die Liste merkt nichts.
    [Fact]
    public void Untätig_unter_der_Maus_bleibt_die_vorige_Auswahl_stehen() => Check("""
        store.set(KEY, 'beta');
        open().start();
        const key = `team:${K}`;
        const idleLine = () => { const row = stopEl('u:' + key); return !!row && !row.hidden ? moreLine(row) : null; };
        const shown = () => ['alpha', 'beta', 'gamma', 'delta'].filter(id => tileOf(id) !== null);
        agents([tm('alpha', { started: 0 }), tm('beta', { started: 1, state: 'idle' }), tm('gamma', { started: 2 }),
          tm('delta', { started: 3, state: 'idle' })]);
        advance(31000);
        eq([details(), shown(), idleLine()], [['beta'], ['alpha', 'beta', 'gamma'], '1 untätig (delta)'], 'beta gewählt und sichtbar, delta eingeklappt');
        tileOf('alpha').fire('pointerover');
        advance(60000);
        stopEl('a:gamma').fire('click', { detail: 1 });
        eq([details(), shown(), idleLine()], [['beta', 'gamma'], ['alpha', 'beta', 'gamma'], '1 untätig (delta)'],
          'Klick auf gamma unter der Maus: beta bleibt an seinem Platz (die Auswahl gibt nicht frei)');
        advance(3000);
        eq([shown(), idleLine()], [['alpha', 'beta', 'gamma'], '1 untätig (delta)'], 'auch über den Takt');
        ctrlTab(focused());
        eq([app.dataset.view, shown()], ['list', ['alpha', 'beta', 'gamma', 'delta']], 'Liste unter der Maus: alle Zeilen');
        ctrlTab(focused(), { shiftKey: true });
        eq([app.dataset.view, shown(), idleLine()], ['tiles', ['alpha', 'beta', 'gamma'], '1 untätig (delta)'],
          'zurück zu den Kacheln: die Liste hat nichts gemerkt, delta bleibt zu, beta stehen');
        left.fire('pointerleave', { bubbles: false });
        eq([shown(), idleLine()], [['alpha', 'gamma'], '2 untätig (beta, delta)'], 'Maus verlässt die Spalte und damit den Rahmen: beta klappt ein');
        tileOf('alpha').fire('pointerover');
        stopEl('u:' + key).fire('click', { detail: 1 });
        eq([shown(), idleLine()], [['alpha', 'beta', 'gamma', 'delta'], '2 untätig'], 'Klick unter der Maus: aufgeklappt');
        advance(2000);
        agents([tm('alpha', { started: 0, version: 2 }), tm('beta', { started: 1, state: 'idle' }), tm('gamma', { started: 2 }),
          tm('delta', { started: 3, state: 'idle' })], [], 2);
        eq([shown(), idleLine()], [['alpha', 'beta', 'gamma', 'delta'], '2 untätig'],
          'Takt und neue Daten unter der Maus: die aufgeklappte Zeile bleibt (Review Task 3, W1)');
        stopEl('u:' + key).fire('click', { detail: 1 });
        eq([shown(), idleLine()], [['alpha', 'gamma'], '2 untätig (beta, delta)'],
          'zweiter Klick unter der Maus: wieder eingeklappt (die Bedienung gibt frei)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Fertig_unter_der_Maus_bleibt_die_vorige_Auswahl_stehen() => Check("""
        store.set(KEY, 'b');
        open().start();
        const doneLine = () => { const row = stopEl('d:main'); return !!row && !row.hidden ? moreLine(row) : null; };
        const shown = () => ['a', 'b', 'c', 'd'].filter(id => tileOf(id) !== null);
        agents([agent('a', { started: 0 }), agent('b', { started: 1, state: 'done', finished: 10 }), agent('c', { started: 2 }),
          agent('d', { started: 3, state: 'done', finished: 10 })]);
        eq([details(), shown(), doneLine()], [['b'], ['a', 'b', 'c'], '1 fertig (d)'], 'b gewählt und sichtbar, d eingeklappt');
        tileOf('a').fire('pointerover');
        advance(2000);
        stopEl('a:c').fire('click', { detail: 1 });
        eq([details(), shown(), doneLine()], [['b', 'c'], ['a', 'b', 'c'], '1 fertig (d)'], 'Klick auf c unter der Maus: b bleibt stehen');
        stopEl('d:main').fire('click', { detail: 1 });
        eq([shown(), doneLine()], [['a', 'b', 'c', 'd'], '2 fertig'], 'Klick unter der Maus: aufgeklappt');
        advance(2000);
        eq([shown(), doneLine()], [['a', 'b', 'c', 'd'], '2 fertig'], 'Takt unter der Maus: die aufgeklappte Zeile bleibt');
        stopEl('d:main').fire('click', { detail: 1 });
        eq([shown(), doneLine()], [['a', 'c'], '2 fertig (b, d)'], 'zweiter Klick unter der Maus: beide eingeklappt (die Bedienung gibt frei)');
        left.fire('pointerleave', { bubbles: false });
        eq([shown(), doneLine()], [['a', 'c'], '2 fertig (b, d)'], 'Maus weg: bleibt so');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Team_mit_Versionen_und_Aufgabenblock() => Check("""
        open().start();
        const tasks = { items: [{ id: '1', subject: 'Erste', status: 'pending', owner: null }], allDone: false, total: 1 };
        host('team', { teams: [], sessionTasks: tasks, version: 0 });
        const block = document.getElementById('session-tasks');
        eq([block !== null, block.parentNode === left, left.childNodes.indexOf(block) < left.childNodes.indexOf(empty), block.className, block.hidden],
          [true, true, true, 'task-block task-block--session', false], 'Aufgaben ohne Team oben in der linken Spalte');
        eq(text(block, 'task-block__label'), 'Aufgaben · 1 offen · 0 in Arbeit · 0 erledigt', 'Zeile des Blocks');
        one(block, 'task-block__toggle').fire('click', { detail: 1 });
        eq(byClass(block, 'task-row').length, 1, 'aufgeklappt');
        host('team', { teams: [], sessionTasks: null, version: 0 });
        eq(block.hidden, false, 'gleiche Version verworfen');
        agents([tm('t', { started: 1 })]);
        host('team', { teams: [team()], sessionTasks: null, version: 1 });
        eq([block.hidden, walk(left, n => n.dataset.frame === `team:${K}`).length], [true, 1], 'neue Version: Team-Rahmen, Block leer');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Hinweise_und_Dialog_wie_im_Agentenfenster() => Check("""
        open().start();
        agents([agent('a')]);
        host('banner', { level: 'warn', text: 'Pfad gesperrt', scope: null });
        eq([banners.childNodes.length, banners.textContent.includes('Pfad gesperrt')], [1, true], 'Hinweis in #banners');
        const before = document.activeElement;
        host('editor-choice', { request: 1, editors: [{ id: 'code', name: 'VS Code' }] });
        eq([choice.hidden, document.activeElement !== before], [false, true], 'Dialog „Öffnen mit …“ nimmt den Fokus');
        walk(choice, n => n.tagName === 'BUTTON' && n.textContent === 'Abbrechen')[0].fire('click', { detail: 1 });
        eq([sent().filter(m => m.type === 'editor-chosen'), choice.hidden, document.activeElement === before], [[{ type: 'editor-chosen', request: 1, choice: '' }], true, true],
          'Abbrechen antwortet, Fokus zurück');
        host('agent-window-target', { runKey: 'w1', agentId: null });
        eq([document.getElementById('file-menu') !== null, logs()], [true, []], 'Kontextmenü angelegt, Ziel angenommen');
        """);

    // ---------- Ansichten, Nachrichten, Ziel, Tastatur, Kurzblick, Hilfe ----------

    [Fact]
    public void Zurück_aus_Nachrichten_misst_die_Reihen_neu() => Check("""
        fakeCompactHeight = 66;
        open().start();
        const fam = n => [agent('f1', { started: 0 }), ...Array.from({ length: n }, (_, i) => sub(`f${i + 2}`, 'f1', { started: i + 1 })),
          agent('v01', { started: 20 })];
        const cellOf = id => walk(left, n => n.dataset.root === id)[0] ?? null;
        const cells = () => walk(left, n => 'root' in n.dataset);
        agents(fam(3));
        eq(cellOf('f1').style.props['grid-row'], 'span 2', 'Kacheln: zwei Reihen (Entwurf 3a, 13)');
        tabs[2].fire('click', { detail: 1 });
        for (const c of cells()) c.offsetParent = null;             // .aw-frames per CSS verborgen
        agents(fam(6), [], 2);
        eq([app.dataset.view, cellOf('f1').style.props['grid-row']], ['messages', 'span 2'], 'während „Nachrichten“ nicht gemessen');
        for (const c of cells()) delete c.offsetParent;
        tabs[0].fire('click', { detail: 1 });
        eq([app.dataset.view, cellOf('f1').style.props['grid-row']], ['tiles', 'span 3'], 'zurück in den Kacheln: einmal neu gezeichnet und gemessen');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Strg_Tab_wechselt_die_Ansicht_und_fragt_Nachrichten_einmal_an() => Check("""
        open().start();
        agents([agent('a', { started: 0 }), agent('b', { started: 1 })]);
        eq([viewOf(), app.dataset.view, messagesEl.hidden, focused() === stopEl('a:b')], [['true', 'false', 'false', 'false'], 'tiles', true, true],
          'Anfang: Kacheln, Fokus auf der Auswahl');
        const e1 = ctrlTab();
        eq([e1.prevented, viewOf(), app.dataset.view, left.dataset.view, tileOf('b').className], [true, ['false', 'true', 'false', 'false'], 'list', 'list', 'aw-row'],
          'Strg+Tab: Liste');
        eq([focused() === stopEl('a:b'), tabs.map(t => t.attrs.tabindex)], [true, ['-1', '0', '-1', '-1']], 'Fokus bleibt beim Agenten (jetzt die Zeile); rollender tabindex');
        ctrlTab();
        eq([viewOf(), app.dataset.view, messagesEl.hidden, types().filter(t => t === 'messages-request').length, focused() === tabs[2]],
          [['false', 'false', 'true', 'false'], 'messages', false, 1, true], 'Nachrichten: gezeigt, einmal angefragt, Fokus auf den Reiter (die Zeile ist verborgen)');
        host('messages', { items: [item('m1', 'briefing')], dropped: 0, version: 1 });
        eq(byClass(messagesEl, 'msg-row').length, 1, 'Zeitleiste gezeichnet');
        ctrlTab();
        eq([viewOf(), app.dataset.view, messagesEl.hidden, historyEl.hidden, focused() === tabs[3]], [['false', 'false', 'false', 'true'], 'history', true, false, true],
          'weiter zum Verlauf (Plan Stufe 3b, Task 13), der Fokus wandert mit dem Reiter');
        ctrlTab();
        eq([viewOf(), app.dataset.view, historyEl.hidden, left.dataset.view, focused() === stopEl('a:b')], [['true', 'false', 'false', 'false'], 'tiles', true, 'tiles', true],
          'zyklisch zurück zu Kacheln, der Fokus geht vom Reiter des Verlaufs wieder auf die Auswahl');
        ctrlTab();
        ctrlTab();
        ctrlTab(focused(), { shiftKey: true });
        eq([app.dataset.view, focused() === stopEl('a:b')], ['list', true], 'Strg+Umschalt+Tab aus Nachrichten: Fokus auf die Zeile der Auswahl');
        ctrlTab(focused(), { shiftKey: true });
        ctrlTab();
        ctrlTab();
        eq([app.dataset.view, types().filter(t => t === 'messages-request').length], ['messages', 1], 'erneut Nachrichten: keine zweite Anfrage');
        ctrlTab(focused(), { shiftKey: true });
        eq(app.dataset.view, 'list', 'Strg+Umschalt+Tab: vorige Ansicht');
        tabs[0].fire('click', { detail: 1 });
        eq([app.dataset.view, viewOf()], ['tiles', ['true', 'false', 'false', 'false']], 'Klick auf einen Reiter');
        const right = press(tabs[0], 'ArrowRight');
        eq([right.prevented, app.dataset.view, focused() === tabs[1]], [true, 'list', true], '→ am Umschalter: nächste Ansicht mit Fokus');
        press(tabs[1], 'End');
        eq([app.dataset.view, focused() === tabs[3]], ['history', true], 'Ende: letzte Ansicht (Verlauf)');
        press(tabs[3], 'ArrowRight');
        eq([app.dataset.view, focused() === tabs[0]], ['tiles', true], '→ am Ende: wieder die erste');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Zum_Agenten_wählt_und_öffnet_Reiter_Nachrichten() => Check("""
        open().start();
        agents([agent('a', { started: 0, messageCount: 1 }), agent('b', { started: 1 })]);
        ctrlTab();
        ctrlTab();
        host('messages', { items: [item('m1', 'briefing'), item('m2', 'briefing', { to: party('b', 'b') })], dropped: 0, version: 1 });
        const rowOf = id => walk(messagesEl, n => n.dataset.id === id)[0];
        one(rowOf('m1'), 'msg-row__main').fire('click', { detail: 1 });
        const go = one(rowOf('m1'), 'msg-agent');
        go.focus();
        // Fix FB-4b: Spalte ab y = 100, 400 px hoch; die Zeile a:a liegt fest bei 700–728 (unter dem Rand).
        left.rect = { left: 0, top: 100, right: 1100, bottom: 500 };
        left.clientHeight = 400;
        left.scrollHeight = 2000;
        layout = n => (n.dataset.stop === 'a:a' ? { left: 8, top: 700, right: 1092, bottom: 728 } : null);
        const e = press(go, 'Enter');
        eq([e.prevented, app.dataset.view, viewOf(), details(), store.get(KEY)], [true, 'list', ['false', 'true', 'false', 'false'], ['b', 'a'], 'a'],
          'zurück zur Liste (dort kam der Owner her), Agent gewählt und gemerkt');
        eq([document.getElementById('aw-detail-tab-messages').attrs['aria-selected'], tileOf('a').dataset.selected], ['true', 'true'],
          'Detailansicht auf dem Reiter „Nachrichten“');
        eq([focused() === stopEl('a:a'), left.scrollTop, scrolled], [false, 228, []],
          'Zeile sofort in Sicht (nur die Spalte: Unterkante an den Rand, 600 − 372), der Fokus erst nach dem Loslassen');
        release(focused(), 'Enter');
        eq(focused() === stopEl('a:a'), true, 'nach dem Loslassen auf der Zeile');
        host('agent-detail', { id: 'a', detail: { summary: agent('a', { started: 0, messageCount: 1 }), briefing: 'x', result: null, entries: [], files: [],
          rounds: [{ number: 1, started: iso(0), ended: null, items: [item('m1', 'briefing')] }] } });
        eq(walk(detailRoot, n => n.dataset.id === 'm1')[0].dataset.target, 'true', 'der Eintrag ist in der Detailansicht markiert');

        tabs[0].fire('click', { detail: 1 });
        ctrlTab(tabs[0], { shiftKey: true });
        ctrlTab(focused(), { shiftKey: true });
        eq(app.dataset.view, 'messages', 'von Kacheln aus über den Verlauf zurück in die Nachrichten');
        one(rowOf('m2'), 'msg-row__main').fire('click', { detail: 1 });
        one(rowOf('m2'), 'msg-agent').fire('click', { detail: 1 });
        eq([app.dataset.view, details().slice(-1), focused() === stopEl('a:b'), tileOf('b').className], ['tiles', ['b'], true, 'tile'],
          'per Klick: zurück zu Kacheln, Fokus sofort auf der Kachel');

        // „Zum Agenten“ der Detailansicht in der Ansicht Nachrichten: zurück zu den Rahmen, damit die Kachel zu sehen ist.
        ctrlTab(focused(), { shiftKey: true });
        ctrlTab(focused(), { shiftKey: true });
        eq(app.dataset.view, 'messages', 'wieder in den Nachrichten');
        host('agent-detail', detailOf(agent('b', { started: 1 }), [step(1, 'a')]));
        walk(detailRoot, n => n.className.includes('step__agent-open'))[0].fire('click', { type: 'click', detail: 1 });
        eq([app.dataset.view, details().slice(-1), focused() === stopEl('a:a')], ['tiles', ['a'], true], 'Detail „Zum Agenten“: Kacheln, Kachel mit Fokus');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Im_Agentenfenster_zeigen_springt_zum_Lauf() => Check("""
        open().start();
        frameLayout();
        agents(runAgents(), [doneRun()]);
        eq([details(), stopEl('r:w1').hidden], [['a'], false], 'Anfang: Lauf als Zeile, Auswahl außerhalb');
        ctrlTab(focused(), { shiftKey: true });
        ctrlTab(focused(), { shiftKey: true });
        host('messages', { items: [item('r1', 'workflow', { to: party('wf:w1', 'review'), runKey: 'w1', summary: 'review', text: '' })], dropped: 0, version: 1 });
        const row = walk(messagesEl, n => n.dataset.id === 'r1')[0];
        one(row, 'msg-row__main').fire('click', { detail: 1 });
        const show = one(row, 'msg-workflow');
        eq(plainWords(show.textContent), 'Im Agentenfenster zeigen', 'Knopf der Workflow-Zeile (P14)');
        show.focus();
        press(show, 'Enter');
        eq([app.dataset.view, stopEl('r:w1').hidden, one(frameEl('run:w1'), 'aw-frame__heading').hidden, details(), tileOf('v').dataset.selected],
          ['tiles', true, false, ['a', 'v'], 'true'], 'Ansicht zurück, Rahmen des Laufs offen, sein dringendster Agent gewählt');
        eq([rollsTo('w1'), scrolled, types().includes('agent-window-open')], [1, [], false],
          'zum Rahmen gerollt (nur die Spalte), nichts an den Host');
        eq(focused() === stopEl('a:v'), false, 'Fokus noch nicht');
        release(focused(), 'Enter');
        eq(focused() === stopEl('a:v'), true, 'nach dem Loslassen auf der Auswahl');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ziel_vom_Host_vor_den_Daten_wird_gemerkt() => Check("""
        open().start();
        frameLayout();
        host('agent-window-target', { runKey: 'w1', agentId: null });
        eq([details(), rolls, scrolled], [[], [], []], 'vor den Daten: nur gemerkt');
        agents(runAgents(), [doneRun()]);
        eq([details(), tileOf('v').dataset.selected, stopEl('r:w1').hidden, rollsTo('w1')], [['v'], 'true', true, 1],
          'mit dem ersten agents: Lauf offen und in Sicht, sein dringendster Agent gewählt (eine Anfrage)');
        eq(focused() === stopEl('a:v'), true, 'Fokus auf der Auswahl');
        agents(runAgents().map(x => ({ ...x, version: 2 })), [doneRun()], 2);
        eq(rollsTo('w1'), 1, 'nur einmal ausgeführt');
        const frames = layout;
        layout = n => (n.dataset.stop === 'a:a' ? { left: 8, top: 700, right: 348, bottom: 900 } : frames(n));
        host('agent-window-target', { runKey: null, agentId: 'a' });
        eq([details(), focused() === stopEl('a:a'), rolls.slice(-1), scrolled], [['v', 'a'], true, [400], []],
          'ein Agent als Ziel: gewählt, in Sicht (nur die Spalte: Unterkante an den Rand, 600 − 200), Fokus');
        document.body.focus();
        host('agent-window-target', { runKey: null, agentId: null });
        eq([details(), focused() === stopEl('a:a')], [['v', 'a'], true], 'ohne Ziel: nur der Fokus auf die Auswahl');
        host('agent-window-target', { runKey: 'unbekannt', agentId: 'weg' });
        eq([details(), logs()], [['v', 'a'], []], 'unbekanntes Ziel: Auswahl bleibt');
        """);

    [Fact]
    public void Pfeile_wählen_räumlich_und_scrollen_in_Sicht() => Check("""
        open().start();
        agents([agent('a', { started: 0 }), agent('b', { started: 1 }), agent('c', { started: 2 }), agent('d', { started: 3 })]);
        const place = (key, l, t) => { stopEl(key).rect = { left: l, top: t, right: l + 340, bottom: t + 200 }; };
        stopEl('f:main').rect = { left: 0, top: 0, right: 1080, bottom: 24 };
        place('a:a', 0, 30); place('a:b', 350, 30); place('a:c', 700, 30); place('a:d', 0, 240);
        eq([details(), focused() === stopEl('a:d')], [['d'], true], 'Anfang: der jüngste laufende, Fokus darauf');
        // Fix FB-4b: Spalte ab y = 100, 400 px hoch, um 500 px gerollt – a:a (30–230) steht oben heraus.
        left.rect = { left: 0, top: 100, right: 1100, bottom: 500 };
        left.clientHeight = 400;
        left.scrollHeight = 2000;
        left.scrollTop = 500;
        const up = press(focused(), 'ArrowUp');
        eq([up.prevented, focused() === stopEl('a:a'), details(), tileOf('a').dataset.selected], [true, true, ['d', 'a'], 'true'], '↑: die Kachel darüber, Auswahl folgt');
        eq([left.scrollTop, scrolled], [430, []], 'nur so weit wie nötig in Sicht gerollt (nur die Spalte: 500 − 70)');
        press(focused(), 'ArrowRight');
        press(focused(), 'ArrowRight', { repeat: true });
        eq([focused() === stopEl('a:c'), details().slice(-1)], [true, ['c']], '→ →: über die Reihe, auch gehalten');
        eq(press(focused(), 'ArrowRight').prevented, true, 'am Rand: genommen');
        eq(focused() === stopEl('a:c'), true, 'am Rand: bleibt');
        press(focused(), 'ArrowDown');
        eq(focused() === stopEl('a:d'), true, '↓: die nächste darunter, über die Spalten hinweg');
        press(focused(), 'ArrowUp');
        press(focused(), 'ArrowUp');
        eq([focused() === stopEl('f:main'), details().slice(-1)], [true, ['a']], '↑ auf den Rahmenkopf: Auswahl bleibt beim vorigen Agenten');
        press(focused(), 'End');
        eq([focused() === stopEl('a:d'), details().slice(-1)], [true, ['d']], 'Ende: letzter Haltepunkt');
        press(focused(), 'Home');
        eq([focused() === stopEl('f:main'), details().slice(-1)], [true, ['d']], 'Pos1: erster Haltepunkt');
        eq(press(focused(), 'ArrowDown', { shiftKey: true }).prevented, false, 'mit Umschalt: nichts');

        ctrlTab();
        press(focused(), 'ArrowDown');
        eq([focused() === stopEl('a:a'), details().slice(-1)], [true, ['a']], 'Liste ↓: nächste Zeile in der Folge');
        const side = press(focused(), 'ArrowRight');
        eq([side.prevented, focused() === stopEl('a:a')], [false, true], 'Liste →: nichts');
        document.body.focus();
        press(document.body, 'ArrowDown');
        eq(focused() === stopEl('a:a'), true, 'ohne Fokus: der erste Pfeil geht auf die Auswahl');
        stopEl('a:c').focus();
        stopEl('a:c').fire('focusin');
        eq(details().slice(-1), ['c'], 'Fokus per Tab auf eine Zeile wählt sie');
        stopEl('f:main').focus();
        stopEl('f:main').fire('focusin');
        eq(details().slice(-1), ['c'], 'Fokus auf einem Rahmenkopf: Auswahl bleibt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Enter_und_Esc_zwischen_Kachel_und_Detail() => Check("""
        open().start();
        const b = agent('b', { started: 1 });
        agents([agent('a', { started: 0 }), b]);
        host('agent-detail', detailOf(b));
        const tab = document.getElementById('aw-detail-tab-history');
        const e = press(stopEl('a:b'), 'Enter');
        eq([e.prevented, focused() === stopEl('a:b')], [true, true], 'Enter auf der Kachel: kein Klick des Browsers, Fokus noch auf der Kachel');
        eq(press(stopEl('a:b'), 'Enter', { repeat: true }).prevented, true, 'gehalten: geschluckt');
        release(stopEl('a:b'), 'Enter');
        eq(focused() === tab, true, 'nach dem Loslassen: Reiterleiste der Detailansicht (gewählter Reiter)');
        eq(press(tab, 'ArrowDown').prevented, false, 'Pfeile in der Detailansicht nimmt das Fenster nicht');
        const esc = press(tab, 'Escape');
        eq([esc.prevented, focused() === stopEl('a:b'), detailRoot.dataset.empty, details()], [true, true, 'false', ['b']],
          'Esc in der Detailansicht: zurück zur Kachel, die Ansicht bleibt offen');
        eq(press(stopEl('a:b'), 'Escape').prevented, false, 'Esc auf der Kachel: nichts (schließt nie das Fenster)');
        stopEl('a:a').fire('click', { detail: 1 });
        stopEl('a:a').focus();
        press(stopEl('a:a'), 'Enter');
        release(stopEl('a:a'), 'Enter');
        eq(focused() === stopEl('a:a'), true, '„Lade …“: kein Fokus in die verborgene Reiterleiste');
        eq([types().includes('command'), logs()], [false, []], 'kein command, keine Fehler');
        """);

    [Fact]
    public void Rahmenkopf_mit_Enter_auf_und_zu_ohne_Auswahlwechsel() => Check("""
        open().start();
        const runs = [runOf([gate({ index: 0, title: 'Sammeln', state: 'done', total: 1, done: 1, agentIds: ['w'] })],
          { state: 'done', started: 10, finished: 200, agentCount: 1, doneCount: 1 })];
        agents([agent('a', { started: 0 }), agent('b', { started: 1, state: 'done', finished: 100 }), wa('w', { state: 'done', started: 10, finished: 200 })], runs);
        const mainHead = stopEl('f:main');
        mainHead.focus();
        const e1 = press(mainHead, 'Enter');
        eq([e1.prevented, mainHead.attrs['aria-expanded'], focused() === mainHead, details()], [true, 'false', true, ['a']],
          'Enter auf dem Rahmenkopf: zu, Fokus und Auswahl bleiben');
        press(mainHead, 'Enter');
        eq(mainHead.attrs['aria-expanded'], 'true', 'wieder auf');
        const more = stopEl('d:main');
        more.focus();
        press(more, 'Enter');
        eq([more.attrs['aria-expanded'], tileOf('b') !== null, details()], ['true', true, ['a']], '„n fertig“ klappt auf');
        const line = stopEl('r:w1');
        line.focus();
        press(line, 'Enter');
        eq([line.hidden, one(frameEl('run:w1'), 'aw-frame__heading').hidden, focused() === stopEl('f:run:w1'), details()], [true, false, true, ['a']],
          'Laufzeile klappt den Lauf auf, der Fokus geht auf seinen Kopf');
        press(focused(), 'Enter');
        eq([stopEl('r:w1').hidden, focused() === stopEl('r:w1')], [false, true], 'der Kopf klappt ihn wieder zur Zeile, Fokus mit');
        press(focused(), 'Enter');
        const g = stopEl('g:run:w1:0');
        g.focus();
        press(g, 'Enter');
        eq([g.attrs['aria-expanded'], stopEl('d:run:w1:0').hidden, details()], ['true', false, ['a']],
          'Gate-Kopf klappt auf (L-C4; darin „1 fertig“), Auswahl bleibt');
        eq(press(g, 'Enter', { repeat: true }).prevented, true, 'gehalten: geschluckt');
        eq([g.attrs['aria-expanded'], logs()], ['true', []], 'kein zweites Klappen, keine Fehler');
        """);

    [Fact]
    public void Kurzblick_und_Hilfe_öffnen_und_schließen() => Check("""
        open().start();
        agents([waiting('a', { started: 0, attention: { kind: 'question', summary: 'Weiter mit Variante B?\nZweite Zeile', since: iso(50) } }),
          agent('b', { started: 1, state: 'done', finished: 590, lastText: 'kurz' })]);
        stopEl('a:a').rect = { left: 10, top: 40, right: 350, bottom: 240 };
        const sp = press(stopEl('a:a'), ' ');
        eq([sp.prevented, peek.hidden, focused() === peek, peek.attrs.tabindex], [true, false, true, '-1'], 'Leertaste: Kurzblick nimmt den Fokus');
        eq([text(peek, 'aw-peek__text'), text(peek, 'aw-peek__name'), text(peek, 'aw-peek__state')], ['Weiter mit Variante B?\nZweite Zeile', 'a', 'wartet'],
          'die Frage in voller Länge');
        const peekGlyph = one(one(peek, 'state-symbol'), 'wb-icon');
        eq([peekGlyph.textContent, peekGlyph.className.includes('wb-icon--spin'), one(peek, 'state-symbol').attrs['aria-hidden']], [ICONS.waiting, false, 'true'], 'Kurzblick-Symbol: waiting, dreht nie');
        eq([peek.style.props.left, peek.style.props.top], ['10px', '244px'], 'an der Kachel');
        eq([press(peek, 'ArrowDown').prevented, focused() === peek], [false, true], 'Pfeile im Kurzblick: nichts');
        const close = press(peek, ' ');
        eq([close.prevented, peek.hidden, focused() === stopEl('a:a')], [true, true, true], 'Leertaste schließt, Fokus zurück');
        press(stopEl('a:a'), ' ');
        press(peek, 'Escape');
        eq([peek.hidden, focused() === stopEl('a:a')], [true, true], 'Esc schließt');
        stopEl('a:b').fire('click', { detail: 1 });
        stopEl('a:b').focus();
        press(stopEl('a:b'), ' ');
        eq(text(peek, 'aw-peek__text'), 'kurz', 'fertig ohne Detail: der letzte Text');
        press(peek, 'Escape');
        host('agent-detail', { id: 'b', detail: { summary: agent('b', { started: 1, state: 'done', finished: 590 }), briefing: 'x',
          result: 'Das ganze Ergebnis\nmit zwei Zeilen', entries: [], files: [], rounds: [] } });
        press(stopEl('a:b'), ' ');
        eq(text(peek, 'aw-peek__text'), 'Das ganze Ergebnis\nmit zwei Zeilen', 'fertig mit Detail: das Ergebnis');
        press(peek, 'Escape');

        const q = press(stopEl('a:b'), '?');
        eq([q.prevented, help.hidden, focused() === help], [true, false, true], '?: Hilfe mit Fokus');
        eq([byClass(help, 'aw-help__row').length, walk(help, n => n.tagName === 'TH').map(n => n.textContent).slice(0, 2)], [12, ['← ↑ ↓ →', 'Enter']],
          'alle Tasten aus KEY_HELP');
        eq(press(help, 'ArrowDown').prevented, false, 'Pfeile in der Hilfe: nichts');
        press(help, 'Escape');
        eq([help.hidden, focused() === stopEl('a:b')], [true, true], 'Esc schließt die Hilfe, Fokus zurück');
        ctrlTab();
        ctrlTab();
        host('messages', { items: [item('m1', 'briefing')], dropped: 0, version: 1 });
        const row = one(walk(messagesEl, n => n.dataset.id === 'm1')[0], 'msg-row__main');
        row.focus();
        eq(press(row, '?').prevented, true, 'auch in „Nachrichten“');
        eq(help.hidden, false, 'Hilfe offen');
        one(help, 'aw-help__close').fire('click', { detail: 1 });
        eq([help.hidden, focused() === row], [true, true], 'Knopf „Schließen“, Fokus zurück auf die Zeile');
        press(focused(), '?');
        help.fire('focusout', { relatedTarget: stopEl('a:a') });
        eq(help.hidden, true, 'Fokus verlässt die Hilfe: sie schließt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void O_öffnet_beim_Loslassen_und_meldet_ohne_Datei() => Check("""
        open().start();
        agents([agent('a', { started: 0, changedFiles: 2 }), agent('b', { started: 1, changedFiles: 0 })]);
        const k = press(stopEl('a:b'), 'o');
        eq([k.prevented, opens()], [true, []], 'keydown o: nur vorgemerkt');
        eq(press(stopEl('a:b'), 'o', { repeat: true }).prevented, false, 'Wiederholung: nichts');
        release(stopEl('a:b'), 'o');
        eq([opens(), banners.textContent.includes('Dieser Agent hat keine Datei geändert.')], [[], true], 'ohne geänderte Datei: kurzer Hinweis');
        advance(3000);
        stopEl('a:a').fire('click', { detail: 1 });
        stopEl('a:a').focus();
        press(stopEl('a:a'), 'o');
        release(stopEl('a:a'), 'o');
        eq([opens(), banners.textContent.includes('keine Datei')], [[], false], 'Detail noch nicht da: nichts');
        const files = [wfile('read.md', 3, null), wfile('src\\x.cs', 42, iso(500)), wfile('old.cs', 7, iso(100))];
        host('agent-detail', { id: 'a', detail: { summary: agent('a', { started: 0, changedFiles: 2 }), briefing: 'x', result: null, entries: [], files, rounds: [] } });
        press(stopEl('a:a'), 'O', { shiftKey: true });
        eq(opens(), [], 'nicht beim Drücken');
        release(stopEl('a:a'), 'O', { shiftKey: true });
        eq(opens(), [{ type: 'open-file', path: 'C:\\p\\src\\x.cs', line: 42 }], 'beim Loslassen: die zuletzt geänderte Datei an ihrer Zeile, im Editor');
        document.getElementById('aw-detail-tab-files').fire('click', { detail: 1 });
        const row = walk(detailRoot, n => n.className.split(' ').includes('file-row') && n.dataset.key === 'c:\\p\\old.cs')[0];
        const rowButton = one(row, 'file-row__main');
        rowButton.focus();
        eq(press(rowButton, 'o').prevented, true, 'in der Detailansicht: vorgemerkt');
        release(rowButton, 'o');
        eq(opens().slice(-1), [{ type: 'open-file', path: 'C:\\p\\old.cs', line: 7 }], 'Fokus auf einer Zeile im Reiter „Dateien“: deren Datei');
        eq([sent().filter(m => m.type === 'show-in-main'), logs()], [[], []], 'immer im Editor, nie als Vorschau (L-C7); keine Fehler');
        """);

    [Fact]
    public void Bild_ab_wählt_die_erste_ganz_sichtbare() => Check("""
        open().start();
        const ids = ['a0', 'a1', 'a2', 'a3', 'a4', 'a5', 'a6', 'a7', 'a8'];
        agents(ids.map((id, i) => agent(id, { started: i })));
        left.clientHeight = 400;
        left.rect = { left: 0, top: 0, right: 1100, bottom: 400 };
        ids.forEach((id, i) => {
          stopEl('a:' + id).rect = () => {
            const top = 30 + Math.floor(i / 3) * 210 - left.scrollTop;
            return { left: (i % 3) * 350, right: (i % 3) * 350 + 340, top, bottom: top + 200 };
          };
        });
        stopEl('a:a0').focus();
        const down = press(focused(), 'PageDown');
        eq([down.prevented, left.scrollTop, focused() === stopEl('a:a6'), details().slice(-1)], [true, 400, true, ['a6']],
          'Bild↓: um die Höhe der Spalte, dann die erste ganz sichtbare Kachel');
        const up = press(focused(), 'PageUp');
        eq([up.prevented, left.scrollTop, focused() === stopEl('a:a0'), details().slice(-1)], [true, 0, true, ['a0']], 'Bild↑ zurück');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Buchstaben_im_Filterfeld_wirken_nicht() => Check("""
        open().start();
        agents([agent('a', { started: 0, changedFiles: 0 })]);
        ctrlTab();
        ctrlTab();
        const input = document.getElementById('messages-filter-input');
        input.focus();
        const q = press(input, '?');
        eq([q.prevented, help.hidden], [false, true], '? im Filterfeld: Text, keine Hilfe');
        press(input, 'o');
        release(input, 'o');
        eq([opens(), banners.textContent], [[], ''], 'o im Filterfeld: nichts');
        eq([press(input, ' ').prevented, press(input, 'ArrowDown').prevented], [false, false], 'Leertaste und Pfeile: dem Feld');
        input.value = 'x';
        const esc = press(input, 'Escape');
        eq([esc.prevented, input.value, app.dataset.view], [true, '', 'messages'], 'Esc leert das Feld (Reiter), die Ansicht bleibt');
        press(input, 'Escape');
        eq([app.dataset.view, focused() === input], ['messages', true], 'leeres Feld: Esc tut nichts (5.8)');
        const ct = ctrlTab(input);
        eq([ct.prevented, app.dataset.view, focused() === tabs[3]], [true, 'history', true],
          'Strg+Tab wirkt auch im Feld (A9): weiter zum Verlauf, Fokus auf dessen Reiter (der Bereich der Nachrichten ist verborgen)');
        ctrlTab();
        eq([app.dataset.view, focused() === stopEl('a:a')], ['tiles', true], 'und weiter zu den Kacheln: Fokus auf die Auswahl');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Umschalter_und_Hinweisknöpfe_behalten_ihre_Tasten() => Check("""
        // Vorgemerkt K6: Außerhalb von #aw-left und #aw-detail (Umschalter, Hinweiszeile, Dialog) gelten nur Esc und die
        // Fenstertasten; Enter, Leertaste, Pfeile und Buchstaben gehören dem Element.
        open().start();
        agents([agent('a', { started: 0 }), agent('b', { started: 1, changedFiles: 0 })]);
        tabs[0].focus();
        eq([press(tabs[0], 'Enter').prevented, press(tabs[0], ' ').prevented, peek.hidden], [false, false, true],
          'Enter und Leertaste am Reiter: der Browser betätigt ihn');
        eq([press(tabs[0], 'ArrowDown').prevented, focused() === tabs[0], details()], [false, true, ['b']], '↓ am Umschalter: nichts');
        press(tabs[0], '?');
        press(tabs[0], 'o');
        release(tabs[0], 'o');
        eq([help.hidden, banners.textContent], [true, ''], '? und o am Umschalter: nichts');
        host('banner', { level: 'warn', text: 'Pfad gesperrt', scope: null });
        const closeButton = walk(banners, n => n.tagName === 'BUTTON')[0];
        closeButton.focus();
        eq([press(closeButton, ' ').prevented, press(closeButton, 'ArrowUp').prevented, press(closeButton, 'Escape').prevented, peek.hidden],
          [false, false, false, true], 'Hinweisknopf: Leertaste, Pfeile und Esc nimmt das Fenster nicht');
        press(closeButton, 'Enter');
        eq([banners.textContent.includes('Pfad gesperrt'), focused() === stopEl('a:b')], [false, true], 'Enter betätigt den Knopf (er schließt den Hinweis)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Alt_F4_schließt_nur_das_Agentenfenster() => Check("""
        open().start();
        agents([agent('a')]);
        const f4 = press(stopEl('a:a'), 'F4', { keyCode: 0x73, altKey: true });
        eq([f4.prevented, sent().filter(m => m.type === 'command')], [true, [{ type: 'command', name: 'close' }]], 'Alt+F4: command close');
        ctrlTab();
        ctrlTab();
        press(focused(), 'F4', { keyCode: 0x73, altKey: true });
        eq(sent().filter(m => m.type === 'command').length, 2, 'auch in „Nachrichten“');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Liste_beginnt_einen_fertigen_Lauf_als_Zeile() => Check("""
        // Spec 5.4 und A15: in der Liste klappt nichts von selbst ein; ein Lauf, der beim Wechsel schon eine Zeile ist,
        // beginnt dort als Zeile; Rahmen klappen von Hand. Auswahl a (außerhalb der Läufe).
        store.set(KEY, 'a');
        open().start();
        const busy = runOf([gate({ index: 0, title: 'Prüfen', state: 'running', total: 1, done: 0, agentIds: ['v'] })],
          { key: 'w2', name: 'zwei', state: 'running', started: 300, agentCount: 1, doneCount: 0 });
        const list = [agent('a', { started: 0 }), agent('b', { started: 1, state: 'done', finished: 100 }),
          wa('w', { state: 'done', started: 10, finished: 200 }), wa('v', { workflowKey: 'w2', started: 310 })];
        agents(list, [doneRun(['w']), busy]);
        eq([stopEl('r:w1').hidden, tileOf('b')], [false, null], 'Kacheln: fertiger Lauf als Zeile, Familie eingeklappt');
        ctrlTab();
        eq([stopEl('r:w1').hidden, stopEl('r:w2').hidden, tileOf('b') !== null, stopEl('d:main').hidden], [false, true, true, true],
          'Liste: der fertige Lauf beginnt als Zeile, Fertige ausgeschrieben');
        agents(list.map(x => x.id === 'v' ? { ...x, state: 'done', finished: iso(600), version: 2 } : x),
          [doneRun(['w']), { ...busy, state: 'done', finished: iso(600), doneCount: 1 }], 2);
        advance(40000);
        eq(stopEl('r:w2').hidden, true, 'in der Liste klappt ein Lauf nicht von selbst zur Zeile');
        const line = stopEl('r:w1');
        line.focus();
        press(line, 'Enter');
        eq(stopEl('r:w1').hidden, true, 'von Hand auf');
        ctrlTab();
        ctrlTab();
        ctrlTab();
        eq([app.dataset.view, stopEl('r:w2').hidden], ['tiles', false], 'Kacheln (über Nachrichten und Verlauf): nach der Frist eine Zeile');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Vorgemerkte_Taste_verfällt_beim_Fensterwechsel() => Check("""
        open().start();
        const b = agent('b', { started: 1 });
        agents([agent('a', { started: 0 }), b]);
        host('agent-detail', detailOf(b));
        press(stopEl('a:b'), 'Enter');
        win.fire('blur');
        release(stopEl('a:b'), 'Enter');
        eq(focused() === stopEl('a:b'), true, 'Enter gehalten, Fenster verlassen: kein Fokuswechsel beim späteren Loslassen');
        press(stopEl('a:b'), 'o');
        win.fire('blur');
        release(stopEl('a:b'), 'o');
        eq([opens(), banners.textContent], [[], ''], 'o vorgemerkt, Fenster verlassen: nichts');
        eq(logs(), [], 'keine Fehler');
        """);

    // ---------- Fokus-Rückgabe, Kurzblick, O, Rückfall, Detailtasten ----------

    [Fact]
    public void Ziel_bei_offenem_Kurzblick_wählt_den_dringendsten() => Check("""
        focusEvents = true;
        open().start();
        agents(runAgents(), [doneRun()]);
        stopEl('a:a').focus();
        press(stopEl('a:a'), ' ');
        eq([peek.hidden, focused() === peek], [false, true], 'Kurzblick auf a offen');
        host('agent-window-target', { runKey: 'w1', agentId: null });
        eq([peek.hidden, walk(left, n => n.dataset.selected === 'true').map(n => n.dataset.key), details()], [true, ['a:v'], ['a', 'v']],
          'Auswahl bleibt der dringendste des Laufs (kein Rücksprung auf a), eine Anfrage');
        eq(focused() === stopEl('a:v'), true, 'Fokus auf der Auswahl');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Esc_nach_Ziel_bei_offener_Hilfe_behält_die_Auswahl() => Check("""
        focusEvents = true;
        open().start();
        agents(runAgents(), [doneRun()]);
        stopEl('a:a').focus();
        press(stopEl('a:a'), '?');
        eq(help.hidden, false, 'Hilfe offen');
        help.listeners.focusout = []; // Fenster inaktiv: der Fokuswechsel schließt die Hilfe nicht
        host('agent-window-target', { runKey: 'w1', agentId: null });
        eq([help.hidden, tileOf('v').dataset.selected], [false, 'true'], 'Ziel gewählt, Hilfe noch offen');
        press(focused(), 'Escape');
        eq([help.hidden, tileOf('v').dataset.selected, details()], [true, 'true', ['a', 'v']], 'Esc: Auswahl bleibt beim Ziel');
        eq(focused() === stopEl('a:v'), true, 'Fokus nach Hause: auf der Auswahl');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Strg_Tab_schließt_den_Kurzblick() => Check("""
        open().start();
        agents([agent('a', { started: 0 }), agent('b', { started: 1 })]);
        stopEl('a:b').focus();
        press(stopEl('a:b'), ' ');
        eq(peek.hidden, false, 'Kurzblick offen');
        ctrlTab();
        eq([app.dataset.view, peek.hidden, focused() === stopEl('a:b')], ['list', true, true], 'Liste: Kurzblick zu, Fokus auf der Zeile');
        press(stopEl('a:b'), ' ');
        eq(peek.hidden, false, 'in der Liste wieder offen');
        ctrlTab();
        eq([app.dataset.view, peek.hidden, focused() === tabs[2]], ['messages', true, true], 'Nachrichten: zu, Fokus auf dem Umschalter');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Kurzblick_folgt_seiner_Kachel_nach_neuen_Daten() => Check("""
        open().start();
        agents([agent('a', { started: 0 })]);
        stopEl('a:a').rect = { left: 10, top: 40, right: 350, bottom: 240 };
        press(stopEl('a:a'), ' ');
        eq([peek.style.props.left, peek.style.props.top], ['10px', '244px'], 'unter der Kachel');
        stopEl('a:a').rect = { left: 360, top: 300, right: 700, bottom: 500 };
        agents([agent('a', { started: 0, version: 2 })], [], 2);
        eq([peek.hidden, peek.style.props.left, peek.style.props.top], [false, '360px', '504px'], 'neue Daten: Lage folgt der Kachel');
        stopEl('a:a').rect = { left: 20, top: 50, right: 360, bottom: 250 };
        host('agent-detail', detailOf(agent('a', { started: 0, version: 2 })));
        eq([peek.style.props.left, peek.style.props.top], ['20px', '254px'], 'neue Einzelheiten: ebenso');
        agents([], [], 3);
        eq(peek.hidden, true, 'Agent weg: der Kurzblick schließt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void O_mit_Strg_losgelassen_öffnet_nicht_und_verfällt() => Check("""
        open().start();
        agents([agent('a', { started: 0, changedFiles: 1 })]);
        stopEl('a:a').focus();
        host('agent-detail', { id: 'a', detail: { summary: agent('a', { started: 0, changedFiles: 1 }), briefing: 'x', result: null, entries: [],
          files: [wfile('src\\x.cs', 42, iso(500))], rounds: [] } });
        press(stopEl('a:a'), 'o');
        release(stopEl('a:a'), 'o', { ctrlKey: true });
        eq(opens(), [], 'mit Strg losgelassen: nichts');
        ctrlTab();
        ctrlTab();
        const input = document.getElementById('messages-filter-input');
        input.focus();
        release(input, 'o');
        eq(opens(), [], 'später ein o im Filterfeld: die Vormerkung ist verfallen');
        ctrlTab();
        stopEl('a:a').focus();
        press(stopEl('a:a'), 'o');
        ctrlTab();
        input.focus();
        press(input, 'x');
        release(input, 'o');
        eq(opens(), [], 'eine Taste im Eingabefeld verwirft die Vormerkung');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Rückfall_des_Fokus_in_Nachrichten_auf_den_Umschalter() => Check("""
        open().start();
        agents([agent('a', { started: 0 })]);
        ctrlTab();
        ctrlTab();
        eq(app.dataset.view, 'messages', 'Ansicht Nachrichten');
        host('banner', { level: 'warn', text: 'Pfad gesperrt', scope: null });
        const closeButton = walk(banners, n => n.tagName === 'BUTTON')[0];
        closeButton.focus();
        press(closeButton, 'Enter');
        eq(banners.textContent.includes('Pfad gesperrt'), false, 'Hinweis geschlossen');
        eq([focused() === tabs[2], focused() === document.body], [true, false], 'Fokus auf dem Umschalter, nicht auf der verborgenen Kachel');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void O_in_Dateien_wirkt_auch_in_Nachrichten() => Check("""
        open().start();
        const a = agent('a', { started: 0, changedFiles: 1 });
        agents([a]);
        const files = [wfile('src\\x.cs', 42, iso(500)), wfile('old.cs', 7, iso(100))];
        host('agent-detail', { id: 'a', detail: { summary: a, briefing: 'x', result: null, entries: [], files, rounds: [] } });
        ctrlTab();
        ctrlTab();
        document.getElementById('aw-detail-tab-files').fire('click', { detail: 1 });
        const row = walk(detailRoot, n => n.className.split(' ').includes('file-row') && n.dataset.key === 'c:\\p\\old.cs')[0];
        const rowButton = one(row, 'file-row__main');
        rowButton.focus();
        eq([app.dataset.view, press(rowButton, 'o').prevented], ['messages', true], 'in „Nachrichten“ vorgemerkt');
        release(rowButton, 'o');
        eq(opens(), [{ type: 'open-file', path: 'C:\\p\\old.cs', line: 7 }], 'die Datei der Zeile');
        eq([press(rowButton, '?').prevented, help.hidden], [true, false], '? in der Detailansicht öffnet die Hilfe');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Esc_in_der_Detailansicht_der_Nachrichten_führt_zum_Umschalter() => Check("""
        open().start();
        const a = agent('a', { started: 0 });
        agents([a]);
        host('agent-detail', detailOf(a));
        ctrlTab();
        ctrlTab();
        eq(app.dataset.view, 'messages', 'Ansicht Nachrichten');
        const tab = document.getElementById('aw-detail-tab-history');
        tab.focus();
        const esc = press(tab, 'Escape');
        eq([esc.prevented, focused() === tabs[2], details()], [true, true, ['a']],
          'Esc: Fokus auf den Umschalter (die Kachel ist verborgen), die Detailansicht bleibt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void O_Auswahlwechsel_zwischen_Drücken_und_Loslassen() => Check("""
        open().start();
        agents([agent('a', { started: 0, changedFiles: 1 }), agent('b', { started: 1, changedFiles: 1 })]);
        stopEl('a:a').fire('click', { detail: 1 });
        stopEl('a:a').focus();
        host('agent-detail', { id: 'b', detail: { summary: agent('b', { started: 1, changedFiles: 1 }), briefing: 'x', result: null, entries: [],
          files: [wfile('b.cs', 2, iso(500))], rounds: [] } });
        host('agent-detail', { id: 'a', detail: { summary: agent('a', { started: 0, changedFiles: 1 }), briefing: 'x', result: null, entries: [],
          files: [wfile('a.cs', 1, iso(500))], rounds: [] } });
        press(stopEl('a:a'), 'o');
        stopEl('a:b').fire('click', { detail: 1 });
        stopEl('a:b').focus();
        release(stopEl('a:b'), 'o');
        eq(opens(), [{ type: 'open-file', path: 'C:\\p\\a.cs', line: 1 }], 'das Ziel stand beim Drücken fest');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Leertaste_auf_dem_Aufgabenblock_bleibt_beim_Knopf() => Check("""
        open().start();
        agents([agent('a', { started: 0 })]);
        host('team', { teams: [], sessionTasks: { items: [{ id: '1', subject: 'Erste', status: 'pending', owner: null }], allDone: false, total: 1 }, version: 0 });
        const toggle = one(document.getElementById('session-tasks'), 'task-block__toggle');
        toggle.focus();
        const space = press(toggle, ' ');
        eq([space.prevented, peek.hidden], [false, true], 'kein Kurzblick, der Knopf behält die Leertaste');
        eq(logs(), [], 'keine Fehler');
        """);

    // ---------- Ansicht „Verlauf“ und Ziel ohne Fokus ----------

    private const string HistoryItem = """
        const hi = (id, kind, f = {}) => ({ id, at: iso(id), kind, agentId: null, name: null, agentKind: null, state: null, runKey: null,
          runName: null, gateIndex: null, gateTitle: null, done: null, total: null, waitKind: null, tool: null, summary: null,
          endedAt: null, durationMs: null, reason: null, ...f });
        const histRow = id => walk(historyEl, n => n.dataset.historyId === String(id))[0] ?? null;
        const selected = () => walk(left, n => n.dataset.selected === 'true').map(n => n.dataset.key);
        frameLayout();

        """;

    [Fact]
    public void Verlauf_als_vierter_Reiter() => Check(HistoryItem + """
        open().start();
        agents([agent('a', { started: 0 }), agent('b', { started: 1 })]);
        eq(focused() === stopEl('a:b'), true, 'Anfang: Fokus auf der Auswahl');
        tabs[3].fire('click', { detail: 1 });
        eq([viewOf(), app.dataset.view, historyEl.hidden, messagesEl.hidden, focused() === tabs[3]],
          [['false', 'false', 'false', 'true'], 'history', false, true, true], 'Klick: Verlauf sichtbar, Fokus am Reiter');
        eq(types().filter(t => t === 'history-request').length, 1, 'einmal angefragt (nach dem ersten agents)');
        host('history', { items: [hi(1, 'agent-ended', { agentId: 'a', name: 'a', state: 'done' }), hi(2, 'main-done')], dropped: 0, version: 1 });
        eq(walk(historyEl, n => 'historyId' in n.dataset).map(n => n.dataset.historyId), ['2', '1'], 'Zeilen, neueste oben');
        ctrlTab();
        eq([app.dataset.view, historyEl.hidden, focused() === stopEl('a:b')], ['tiles', true, true],
          'Strg+Tab vom Verlauf: zyklisch zu Kacheln, der Fokus geht vom Reiter auf die Auswahl');
        ctrlTab(focused(), { shiftKey: true });
        eq([app.dataset.view, focused() === tabs[3]], ['history', true], 'Strg+Umschalt+Tab aus den Kacheln: Verlauf, Fokus am Reiter');
        ctrlTab(focused(), { shiftKey: true });
        eq([app.dataset.view, historyEl.hidden, messagesEl.hidden, focused() === tabs[2]], ['messages', true, false, true],
          'Nachrichten: Verlauf verborgen, der Fokus wandert mit dem Reiter');
        ctrlTab();
        eq([app.dataset.view, types().filter(t => t === 'history-request').length], ['history', 1], 'erneut Verlauf: keine zweite Anfrage');
        histRow(2).focus();
        const down = press(histRow(2), 'ArrowDown');
        eq([down.prevented, focused() === histRow(1), app.dataset.view, details()], [true, true, 'history', ['b']],
          '↓ nimmt die Liste selbst, die Auswahl bleibt');
        const e = press(histRow(1), 'Enter');
        eq([e.prevented, app.dataset.view, details(), focused() === stopEl('a:a')], [true, 'tiles', ['b', 'a'], false],
          'Enter: zurück zur Rahmenansicht, Agent gewählt, Fokus noch nicht');
        release(focused(), 'Enter');
        eq(focused() === stopEl('a:a'), true, 'nach dem Loslassen auf der Kachel');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ziel_ohne_Fokus_rollt_nur() => Check(HistoryItem + """
        focusEvents = true;
        open().start();
        agents([agent('a', { started: 0 }), agent('b', { started: 1 }), wa('x', { workflowKey: 'w2', started: 5 })],
          [runOf([gate({ agentIds: ['x'] })], { key: 'w2', name: 'build' })]);
        stopEl('a:a').fire('click', { detail: 1 });
        stopEl('a:a').focus();
        const quiet = () => host('agent-window-target', { runKey: 'w2', agentId: null, focus: false });
        const state = () => [selected(), details().slice(-1), focused() === stopEl('a:a'), app.dataset.view];
        const before = state();
        eq(before, [['a:a'], ['a'], true, 'tiles'], 'Anfang: a gewählt und fokussiert');
        quiet();
        eq([rollsTo('w2'), scrolled, state()], [1, [], before],
          'Kacheln: nur zum Rahmen gerollt (nur die Spalte); Auswahl, Detail, Fokus und Ansicht bleiben');
        press(stopEl('a:a'), ' ');
        quiet();
        eq([peek.hidden, focused() === peek, rollsTo('w2'), selected()], [false, true, 2, ['a:a']], 'offener Kurzblick bleibt samt Fokus');
        press(peek, 'Escape');
        press(stopEl('a:a'), '?');
        quiet();
        eq([help.hidden, focused() === help, rollsTo('w2')], [false, true, 3], 'offene Hilfe bleibt');
        press(help, 'Escape');
        ctrlTab();
        quiet();
        eq([rollsTo('w2'), app.dataset.view, focused() === stopEl('a:a'), selected()], [4, 'list', true, ['a:a']], 'Liste: gerollt, sonst nichts');
        tabs[2].fire('click', { detail: 1 });
        quiet();
        eq([rollsTo('w2'), app.dataset.view, focused() === tabs[2]], [4, 'messages', true], 'Nachrichten: nichts');
        tabs[3].fire('click', { detail: 1 });
        quiet();
        eq([rollsTo('w2'), app.dataset.view, focused() === tabs[3]], [4, 'history', true], 'Verlauf: nichts');
        host('agent-window-target', { runKey: 'w2', agentId: null, focus: true });
        eq([app.dataset.view, rollsTo('w2'), selected()], ['list', 5, ['a:x']], 'mit Fokus wie bisher: zurück zur Rahmenansicht, Lauf gewählt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ziel_vor_dem_Lauf_rollt_nach_dem_nächsten_agents() => Check(HistoryItem + """
        open().start();
        const base = [agent('a', { started: 0 }), agent('b', { started: 1 })];
        const run = key => runOf([gate({ agentIds: [`x${key}`] })], { key, name: key });
        const runner = key => wa(`x${key}`, { workflowKey: key, started: 5 });
        agents(base);
        stopEl('a:a').fire('click', { detail: 1 });
        stopEl('a:a').focus();
        const quiet = key => host('agent-window-target', { runKey: key, agentId: null, focus: false });
        quiet('w2');
        eq([rollsTo('w2'), details(), focused() === stopEl('a:a')], [0, ['b', 'a'], true], 'Lauf noch unbekannt: gemerkt, nichts bewegt');
        agents([...base, runner('w2')], [run('w2')], 2);
        eq([rollsTo('w2'), details(), focused() === stopEl('a:a'), selected()], [1, ['b', 'a'], true, ['a:a']],
          'das nächste agents mit dem Lauf: gerollt; Auswahl und Fokus bleiben');
        agents([...base, runner('w2')], [run('w2')], 3);
        eq(rollsTo('w2'), 1, 'nur einmal ausgeführt');

        quiet('w3');
        quiet('w4');
        agents([...base, runner('w3'), runner('w4')], [run('w3'), run('w4')], 4);
        eq([rollsTo('w3'), rollsTo('w4')], [0, 1], 'ein Platz: das neuere Ziel ersetzt das gemerkte');

        quiet('w5');
        advance(31000);
        agents([...base, runner('w5')], [run('w5')], 5);
        eq(rollsTo('w5'), 0, 'nach 30 s (Uhr der Seite) verfallen');

        quiet('w6');
        host('agent-window-target', { runKey: null, agentId: 'b' });
        agents([...base, runner('w6')], [run('w6')], 6);
        eq([rollsTo('w6'), details().slice(-1)], [0, ['b']], 'ein Ziel mit Fokus wirkt sofort und ersetzt das gemerkte');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ziel_ohne_Fokus_vor_dem_ersten_agents_wie_heute() => Check(HistoryItem + """
        // Notiz 13A, Punkt 2: Vor dem Handschlag ersetzt die Automatik ein gemerktes Ziel des Knopfs; ein frisch geöffnetes
        // Fenster bekommt trotzdem die Auswahl auf dem Lauf und den Fokus darauf.
        open().start();
        host('agent-window-target', { runKey: 'w1', agentId: null, focus: false });
        eq([details(), rollsTo('w1')], [[], 0], 'vor den Daten: nur gemerkt');
        agents(runAgents(), [doneRun()]);
        eq([details(), tileOf('v').dataset.selected, stopEl('r:w1').hidden, rollsTo('w1'), focused() === stopEl('a:v')],
          [['v'], 'true', true, 1, true], 'wie heute: Lauf offen und in Sicht, sein dringendster Agent gewählt, Fokus auf der Auswahl');
        eq(logs(), [], 'keine Fehler');
        """);

    // ---------- Ziel „Rahmen Hintergrund“ ----------

    private const string Background = """
        const bgSession = (key, f = {}) => ({ key, jobId: key, state: 'running', agents: 0, since: iso(0), lastActivity: iso(60), attention: null, ...f });
        const withBg = (list, sessions, version = 1) =>
          host('agents', { snapshot: { ...snap(list, [], version), background: { sessions, movedTo: null } } });
        const target = f => host('agent-window-target', { runKey: null, agentId: null, focus: true, frame: null, ...f });
        FRAME_Y.background = 2000;   // Rahmen „Hintergrund“ im Schein-Layout (frameLayout)
        const rollsToBg = () => rolls.filter(d => d === 2000 - 100).length;
        const bgHead = () => stopEl('f:background');

        """;

    [Fact]
    public void Ziel_Rahmen_Hintergrund_klappt_auf_und_fokussiert_den_Kopf() => Check(HistoryItem + Background + """
        open().start();
        withBg([agent('a', { started: 0 }), agent('b', { started: 1 })], [bgSession('e111df78')]);
        eq([details(), focused() === stopEl('a:b'), bgHead().attrs['aria-expanded']], [['b'], true, 'true'], 'Anfang: Auswahl b, Rahmen offen');
        bgHead().fire('click', { detail: 1 });
        eq(bgHead().attrs['aria-expanded'], 'false', 'vom Nutzer zugeklappt');
        tabs[2].fire('click', { detail: 1 });
        eq(app.dataset.view, 'messages', 'in „Nachrichten“');
        target({ frame: 'background' });
        eq([app.dataset.view, bgHead().attrs['aria-expanded'], focused() === bgHead(), rollsToBg(), scrolled],
          ['tiles', 'true', true, 1, []], 'zurück zur Rahmenansicht, Rahmen auf, zum Rahmen gerollt (nur die Spalte), Fokus auf dem Kopf');
        eq([details(), selected()], [['b'], ['a:b']], 'Auswahl und Detailansicht bleiben (keine Detailansicht für Hintergrund-Sitzungen)');
        target({ frame: 'background' });
        eq([focused() === bgHead(), rollsToBg()], [true, 2], 'ein zweites Ziel: wieder gerollt, Fokus bleibt am Kopf');
        // Ein anderer Rahmen gilt wie keiner: nur der Fokus auf die Auswahl.
        target({ frame: 'x' });
        eq([focused() === stopEl('a:b'), rollsToBg(), bgHead().attrs['aria-expanded']], [true, 2, 'true'], 'frame „x“ wie ohne Ziel');
        // Ohne Rahmen im Stand (Sitzung schon weg): Auswahl statt Kopf.
        withBg([agent('a', { started: 0 }), agent('b', { started: 1 })], [], 2);
        document.body.focus();
        target({ frame: 'background' });
        eq([bgHead(), focused() === stopEl('a:b')], [null, true], 'kein Rahmen: Fokus auf die Auswahl');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ziel_Rahmen_vor_den_Daten_wird_gemerkt() => Check(HistoryItem + Background + """
        open().start();
        target({ frame: 'background' });
        eq([details(), rolls], [[], []], 'vor den Daten: nur gemerkt');
        withBg([agent('a', { started: 0 })], [bgSession('e111df78')]);
        eq([details(), focused() === bgHead(), rollsToBg(), bgHead().attrs['aria-expanded']], [['a'], true, 1, 'true'],
          'mit dem ersten agents: Auswahl wie sonst, Rahmen offen und in Sicht, Fokus auf seinem Kopf');
        withBg([agent('a', { started: 0, version: 2 })], [bgSession('e111df78')], 2);
        eq([rollsToBg(), focused() === bgHead()], [1, true], 'nur einmal ausgeführt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ziel_Rahmen_ohne_Fokus_rollt_nur() => Check(HistoryItem + Background + """
        focusEvents = true;
        open().start();
        withBg([agent('a', { started: 0 }), agent('b', { started: 1 })], [bgSession('e111df78')]);
        stopEl('a:a').fire('click', { detail: 1 });
        stopEl('a:a').focus();
        bgHead().fire('click', { detail: 1 });
        const state = () => [selected(), details().slice(-1), focused() === stopEl('a:a'), app.dataset.view, bgHead().attrs['aria-expanded']];
        const before = state();
        eq(before, [['a:a'], ['a'], true, 'tiles', 'false'], 'Anfang: a gewählt und fokussiert, Rahmen vom Nutzer zugeklappt');
        target({ frame: 'background', focus: false });
        eq([rollsToBg(), scrolled, state()], [1, [], before], 'nur gerollt; Wahl am Kopf, Auswahl, Detail, Fokus und Ansicht bleiben');
        tabs[2].fire('click', { detail: 1 });
        target({ frame: 'background', focus: false });
        eq([rollsToBg(), app.dataset.view, focused() === tabs[2]], [1, 'messages', true], 'in „Nachrichten“: nichts');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Seite_englisch() => JsModule.LoadWithQuery("?lang=en", "agents-page.js", "bridge.js", "icons.js", "agent-window-keys.js", "texts/agent-window.js")
        .Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + """
        open().start();
        eq(keysEl.textContent.startsWith('←↑↓→ select'), true, 'Tastenzeile unten');
        eq(keysEl.attrs.title.includes('Space quick look'), true, 'title der Zeile');
        agents([agent('a', { started: 0, changedFiles: 0 }), waiting('b', { started: 5 })]);
        stopEl('a:b').rect = { left: 10, top: 40, right: 350, bottom: 240 };
        press(stopEl('a:b'), ' ');
        eq([text(peek, 'aw-peek__hint'), text(peek, 'aw-peek__text')], ['Space or Esc closes.', 'Weiter?'], 'Kurzblick');
        press(peek, 'Escape');
        press(stopEl('a:a'), '?');
        eq([text(help, 'aw-help__title'), text(help, 'aw-help__close'), byClass(help, 'aw-help__row').length], ['Keys of the Agents window', 'Close', 12], 'Hilfe');
        eq(walk(help, n => n.tagName === 'TH').map(n => n.textContent).slice(0, 4), ['← ↑ ↓ →', 'Enter', 'Esc', 'Space'], 'Tastennamen');
        eq(text(help, 'aw-help__foot').includes('Esc closes.'), true, 'Fuß der Hilfe');
        press(help, 'Escape');
        eq(agentWindowTexts.page.title, 'Agents – Claude Cockpit', 'Titel der Seite');
        const walkKeys = (node, path) => typeof node === 'string' ? [[path, node]] : Object.entries(node).flatMap(([k, v]) => typeof v === 'function' ? [] : walkKeys(v, `${path}.${k}`));
        const german = walkKeys(agentWindowTexts, 'agentWindow').filter(([, v]) => /[äöüÄÖÜß„“]/.test(v)).map(([k]) => k);
        eq(german, [], 'kein deutsches Zeichen im Modul');
        eq(logs(), [], 'keine Fehler');
        """);
}
