// AgentTileViewTests.cs – Tests für agent-tile-view.js
// Zweck: prüft den Baustein ohne Fenster mit eigenem Schein-DOM (nach AgentTilesTests, dazu ein Zähler aller
//        Schreibzugriffe auf Knoten, Klassen, Attribute, data-Attribute und Stile): Aufbau div.tile > button.tile__main,
//        volle Kachel wie in der Seitenleiste (Kopf, Kennzeile mit Marken für Dateien und Nachrichten, Branch, Arbeitszeilen, Wartegrund,
//        Teammate-Hinweis und Farbstreifen), kompakte Kachel mit höchstens drei Zeilen, „Subagent von ‹Name›“ statt der Art vorn in der
//        Kennzeile, Neubau nur bei geänderter Signatur (sonst kein einziger Schreibzugriff), Takt nur am
//        Zeit-Knoten. Zustandssymbol aus ICONS im selben Knoten, Zustandswort und Zeit getrennt, Marken, Arbeitszeilen mit Marke. Die Seitenleiste mit dem Baustein prüfen AgentTilesTests und TeamFrameTests (unverändert).
//        Option startedBy.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentTileViewTests
{
    private const string FakeDom = """
        let writes = 0;
        const counted = () => new Proxy({}, {
          set(target, key, value) { writes++; target[key] = value; return true; },
          deleteProperty(target, key) { writes++; delete target[key]; return true; },
        });
        class FakeText {
          constructor(text) { this.value = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.value; }
          set textContent(v) { writes++; this.value = String(v); }
        }
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = counted(); this.listeners = {}; this.name = ''; this.detaches = 0;
            this.style = { props: {}, setProperty(k, v) { writes++; this.props[k] = String(v); }, removeProperty(k) { writes++; delete this.props[k]; } };
          }
          get className() { return this.name; }
          set className(v) { writes++; this.name = String(v); }
          append(...nodes) {
            for (const n of nodes) {
              const node = typeof n === 'object' ? n : new FakeText(n);
              writes++;
              if (node.parentNode) { node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1); node.detaches++; }
              node.parentNode = this;
              this.childNodes.push(node);
            }
          }
          insertBefore(node, ref) {
            writes++;
            if (node.parentNode) { node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1); node.detaches++; }
            const at = ref ? this.childNodes.indexOf(ref) : this.childNodes.length;
            this.childNodes.splice(at < 0 ? this.childNodes.length : at, 0, node);
            node.parentNode = this;
            return node;
          }
          remove() {
            writes++;
            const parent = this.parentNode;
            if (parent) { parent.childNodes.splice(parent.childNodes.indexOf(this), 1); this.parentNode = null; this.detaches++; }
          }
          replaceChildren(...nodes) {
            writes++;
            for (const c of this.childNodes) { c.parentNode = null; c.detaches = (c.detaches ?? 0) + 1; }
            this.childNodes = [];
            this.append(...nodes);
          }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { this.replaceChildren(); if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { writes++; this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { writes++; delete this.attrs[k]; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
        }
        globalThis.document = {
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
        const rows = node => node.childNodes.filter(c => c.nodeType === 1).map(c => c.className);
        const T = (h, m, s) => `2026-10-21T${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}+00:00`;
        const NOW = Date.UTC(2026, 9, 21, 10, 5, 0);
        const a = (id, state, extra = {}) => ({
          id, kind: 'subagent', name: id, agentType: 'Explore', description: null, task: null, model: 'Opus 5.5', state,
          attention: null, contextTokens: 1000, outputTokens: 100, tools: 1, started: T(10, 0, 0), finished: null,
          lastTool: null, lastText: null, recent: [], workflowKey: null, currentSession: true, version: 1, ...extra,
        });
        const tile = (agent, inTeam = false) => (inTeam ? { type: 'agent', agent, inTeam: true } : { type: 'agent', agent });
        const mainOf = view => view.element.childNodes[0];

        """;

    private static void Check(string body) => JsModule.Load("agent-tile-view.js", "agent-states.js", "icons.js").Check(FakeDom + body);

    [Fact]
    public void Volle_Kachel_wie_in_der_Seitenleiste() => Check("""
        const view = createTileView();
        const main = mainOf(view);
        eq([view.element.tagName, view.element.className, view.element.childNodes.length, main.tagName, main.className, main.attrs.type,
          view.main === main], ['DIV', 'tile', 1, 'BUTTON', 'tile__main', 'button', true], 'div.tile mit button.tile__main');
        const agent = a('r', 'running', {
          name: '<b>Explore</b>', description: 'TODO-Suche', recent: ['Read a.md', 'Grep TODO'], worktreeBranch: 'wt-a1',
          changedFiles: 2, messageCount: 3,
        });
        eq(view.fill(tile(agent), NOW, 4), true, 'erstes fill baut');
        eq(rows(main), ['tile__head', 'tile__meta', 'tile__branch', 'tile__line', 'tile__line'], 'Kopf, Kennzeile, Branch, Arbeitszeilen');
        eq([view.element.dataset.state, view.element.dataset.kind], ['running', 'subagent'], 'Zustand und Art');
        eq(one(main, 'tile__name').textContent, '<b>Explore</b> · TODO-Suche', 'Name aus Claudes Daten bleibt Text');
        const sym = one(main, 'state-symbol');
        eq([one(main, 'tile__status').className, one(main, 'tile__state').textContent, one(main, 'tile__time').textContent],
          ['tile__status state-running', 'läuft', '5:00'], 'Status: Zustandswort und Zeit getrennt');
        eq([one(main, 'tile__status').childNodes.map(c => c.className), one(main, 'tile__status').textContent],
          [['tile__state', 'tile__time'], 'läuft5:00'], 'zwei Teile ohne Text dazwischen (kein sichtbarer Punkt, R5-1)');
        eq([sym.attrs['aria-hidden'], one(sym, 'wb-icon').textContent, one(sym, 'wb-icon').className.split(' ').includes('wb-icon--spin')],
          ['true', ICONS.running, true], 'Symbol aria-hidden, läuft dreht');
        eq(main.attrs['aria-label'], `<b>Explore</b> · TODO-Suche, ${stateSinceText(agent)}`, 'Name des Knopfs');
        eq(main.attrs['aria-label'].includes(', läuft seit '), true, 'läuft seit …');
        eq(plainWords(one(main, 'tile__meta').textContent), 'Subagent · Opus 5.5 · 1k Kontext · ↓ 100 · 1 Tool · 2 Dateien · 3 Nachrichten', 'Kennzeile mit Marken');
        eq(one(main, 'tile__meta').attrs.title, 'Kontext 1.000 Tokens · Ausgabe 100 Tokens · 1 Tool · 2 Dateien geändert · 3 Nachrichten',
          'Hinweis der Kennzeile');
        eq([one(main, 'tile__branch').attrs.title, one(main, 'tile__branch').textContent], ['Worktree-Branch wt-a1', 'Worktree-Branch wt-a1'],
          'Branch-Zeile');
        eq(byClass(main, 'tile__line').map(l => plainWords(l.textContent)), ['Read a.md', 'Grep TODO'], 'Arbeitszeilen');
        const workMark = byClass(main, 'tile__mark')[0].textContent;
        eq(byClass(main, 'tile__mark').every(m => m.attrs['aria-hidden'] === 'true'), true, 'Zeichen aria-hidden');
        eq(view.extraLines, 1, 'Zusatzzeilen: Branch');
        view.fill(tile(agent), NOW, 1);
        eq(byClass(main, 'tile__line').map(l => plainWords(l.textContent)), ['Grep TODO'], 'Zahl der Arbeitszeilen');

        const mate = createTileView();
        mate.fill(tile(a('t', 'waiting', {
          kind: 'teammate', color: 'green', recent: [ARRIVED_PREFIX + 'Nachricht angekommen 10:15'],
          attention: { kind: 'permission', tool: 'Bash', summary: 'dotnet test' },
        })), NOW, 4);
        eq([mate.element.className, mate.element.style.props['--tile-stripe'], mate.element.dataset.kind],
          ['tile tile--teammate', 'var(--teammate-green)', 'teammate'], 'Farbstreifen eines Teammates');
        eq(rows(mainOf(mate)), ['tile__head', 'tile__meta', 'tile__line', 'tile__attention', 'tile__hint'], 'Zeile, Wartegrund, Hinweis');
        eq(plainWords(one(mate.element, 'tile__line').textContent), 'Nachricht angekommen 10:15', 'Text ohne Präfix');
        eq(one(mate.element, 'tile__mark').textContent !== workMark, true, 'eigenes Zeichen statt des Arbeitszeichens');
        eq(plainWords(one(mate.element, 'tile__attention').textContent), 'Freigabe: Bash „dotnet test“', 'Wartegrund');
        eq(one(mate.element, 'tile__hint').textContent, 'Ansprechen über Claudes Agenten-Panel im Terminal', 'Teammate-Hinweis');
        eq(mate.extraLines, 2, 'Zusatzzeilen: Wartegrund und Hinweis');
        mate.fill(tile(a('t', 'waiting', { kind: 'teammate', color: 'green' }), true), NOW, 4);
        eq([byClass(mate.element, 'tile__hint').length, mate.extraLines], [0, 0], 'im Rahmen ohne Hinweis');
        mate.fill(tile(a('t', 'running', { kind: 'subagent' })), NOW, 4);
        eq([mate.element.className, mate.element.style.props['--tile-stripe']], ['tile', undefined], 'kein Streifen ohne Teammate');
        """);

    [Fact]
    public void Kompakte_Kachel_hat_drei_Zeilen() => Check("""
        const view = createTileView({ compact: true });
        const main = mainOf(view);
        eq([view.element.className, view.element.className.split(' ').includes('tile--compact'), main.className],
          ['tile tile--compact', true, 'tile__main'], 'Klasse tile--compact');
        view.fill(tile(a('c', 'running', { recent: ['Read a.md', 'Grep TODO', 'Bash ls'], worktreeBranch: 'wt-c' })), NOW, 4);
        eq(rows(main), ['tile__head', 'tile__meta', 'tile__line'], 'Kopf, Kennzeile, eine Aktionszeile; keine Arbeitszeilen, kein Branch');
        eq([one(main, 'tile__state').textContent, one(main, 'tile__time').textContent, one(one(main, 'state-symbol'), 'wb-icon').textContent], ['läuft', '5:00', ICONS.running], 'Kopf mit Zustand');
        eq(plainWords(one(main, 'tile__line').textContent), 'Bash ls', 'letzte Aktion');
        const workMark = one(main, 'tile__mark').textContent;
        eq(view.extraLines, 0, 'keine Zusatzzeilen');

        view.fill(tile(a('c', 'waiting', { version: 2, recent: ['Bash ls'], attention: { kind: 'question', summary: 'Weiter?' } })), NOW, 4);
        eq(rows(main), ['tile__head', 'tile__meta', 'tile__attention'], 'wartend: Wartegrund statt Aktion');
        eq(plainWords(one(main, 'tile__attention').textContent), 'Frage: Weiter?', 'Wartegrund mit Zeichen');
        view.fill(tile(a('c', 'waiting', { version: 3, recent: ['Bash ls'] })), NOW, 4);
        eq([rows(main), plainWords(one(main, 'tile__line').textContent)], [['tile__head', 'tile__meta', 'tile__line'], 'Bash ls'],
          'wartend ohne Grund: letzte Aktion');
        view.fill(tile(a('c', 'done', { version: 4, recent: ['Bash ls'], finished: T(10, 4, 0), lastText: '\nErgebnis\nmehr' })), NOW, 4);
        eq([plainWords(one(main, 'tile__line').textContent), one(main, 'tile__state').textContent, one(main, 'tile__time').textContent], ['Ergebnis', 'fertig', '4:00'], 'fertig: Ergebnis');
        view.fill(tile(a('c', 'running', { version: 5 })), NOW, 4);
        eq(rows(main), ['tile__head', 'tile__meta'], 'ohne Aktion zwei Zeilen');

        const mate = createTileView({ compact: true });
        mate.fill(tile(a('t', 'running', { kind: 'teammate', color: 'blue', recent: [ARRIVED_PREFIX + 'Nachricht angekommen 10:15'], worktreeBranch: 'wt' })), NOW, 4);
        eq(rows(mainOf(mate)), ['tile__head', 'tile__meta', 'tile__line'], 'ohne Teammate-Hinweis und ohne Branch');
        eq([mate.element.className, mate.element.style.props['--tile-stripe']], ['tile tile--compact tile--teammate', 'var(--teammate-blue)'],
          'Farbstreifen auch kompakt');
        eq(plainWords(one(mate.element, 'tile__line').textContent), 'Nachricht angekommen 10:15', 'Text ohne Präfix');
        eq(one(mate.element, 'tile__mark').textContent !== workMark, true, 'eigenes Zeichen statt des Arbeitszeichens');
        """);

    [Fact]
    public void Subagent_von_in_der_Kennzeile() => Check("""
        const view = createTileView({ compact: true });
        const agent = a('c', 'running', { model: 'Haiku 4.5', messageCount: 1 });
        view.fill(tile(agent), NOW, 4, { callerName: 'alpha' });
        const meta = () => one(view.element, 'tile__meta');
        eq(plainWords(meta().textContent), 'Subagent von alpha · Haiku 4.5 · 1k Kontext · ↓ 100 · 1 Tool · 1 Nachricht', 'ersetzt die Art vorn');
        eq(meta().attrs.title, 'Kontext 1.000 Tokens · Ausgabe 100 Tokens · 1 Tool · 1 Nachricht', 'Hinweis unverändert');
        view.fill(tile(agent), NOW, 4);
        eq(plainWords(meta().textContent), 'Subagent · Haiku 4.5 · 1k Kontext · ↓ 100 · 1 Tool · 1 Nachricht', 'ohne Aufrufer die Art');
        view.fill(tile(agent), NOW, 4, { callerName: '' });
        eq(meta().textContent.startsWith('Subagent · '), true, 'leerer Name wie ohne');
        const full = createTileView();
        full.fill(tile(a('d', 'running', { kind: 'workflow-agent' })), NOW, 4, { callerName: '<b>alpha</b>' });
        eq(one(full.element, 'tile__meta').textContent.startsWith('Subagent von <b>alpha</b> · Opus 5.5'), true, 'volle Kachel; Name bleibt Text');
        """);

    [Fact]
    public void Nur_Geändertes_wird_geschrieben() => Check("""
        const view = createTileView();
        const main = mainOf(view);
        let agent = a('x', 'running', { recent: ['Grep TODO'] });
        view.fill(tile(agent), NOW, 4);
        const head = one(main, 'tile__head');
        const texts = walk(main, () => true).flatMap(n => n.childNodes.filter(c => c.nodeType === 3));
        const before = writes;
        eq(view.fill(tile({ ...agent }), NOW + 3000, 4), false, 'gleiche Signatur: kein Neubau');
        eq([writes - before, one(main, 'tile__head') === head], [0, true], 'kein Schreibzugriff, Kopf bleibt');
        eq(walk(main, () => true).flatMap(n => n.childNodes.filter(c => c.nodeType === 3)).every((t, i) => t === texts[i]), true,
          'Text-Knoten bleiben');
        eq(one(main, 'tile__time').textContent, '5:00', 'die Laufzeit schreibt nur der Takt');

        let recent = 4;
        let options = {};
        let inTeam = false;
        const step = (name, change) => {
          change();
          const old = one(main, 'tile__head');
          const rebuilt = view.fill(tile(agent, inTeam), NOW, recent, options);
          eq([rebuilt, one(main, 'tile__head') === old, mainOf(view) === main, old.parentNode === main, old.detaches], [true, true, true, true, 0],
            name + ': neu befüllt, Knopf und Kopf bleiben eingehängt');
        };
        step('Version', () => { agent = { ...agent, version: 2 }; });
        step('Zustand', () => { agent = { ...agent, state: 'idle' }; });
        step('Zahl der Zeilen', () => { recent = 2; });
        step('gewählt', () => { options = { selected: true }; });
        eq([view.element.dataset.selected, main.attrs['aria-current']], ['true', 'true'], 'Wahl an Kachel und Knopf');
        step('Aufrufer', () => { options = { selected: true, callerName: 'alpha' }; });
        step('im Rahmen', () => { inTeam = true; });
        step('Farbe', () => { agent = { ...agent, color: 'red' }; });
        step('Wahl weg', () => { options = {}; });
        eq([view.element.dataset.selected, main.attrs['aria-current']], [undefined, undefined], 'Wahl aufgehoben');
        """);

    [Fact]
    public void Kompakte_Kachel_mit_Symbol_und_getrennter_Zeit() => Check("""
        const view = createTileView({ compact: true });
        view.fill(tile(a('k', 'running', { recent: ['Bash ls'] })), NOW, 4);
        eq([view.element.className, rows(mainOf(view))], ['tile tile--compact', ['tile__head', 'tile__meta', 'tile__line']], 'Klasse und Zeilen wie bisher');
        eq([one(view.element, 'tile__state').textContent, one(view.element, 'tile__time').textContent, one(view.element, 'tile__status').className],
          ['läuft', '5:00', 'tile__status state-running'], 'Wort und Zeit getrennt');
        eq(one(one(view.element, 'state-symbol'), 'wb-icon').textContent, ICONS.running, 'Symbol als wb-icon');
        """);

    [Fact]
    public void Takt_schreibt_nur_die_Zeit() => Check("""
        createTileView().tickDuration(NOW);
        const view = createTileView();
        view.fill(tile(a('x', 'running', { round: 2 })), NOW, 4);
        const time = one(view.element, 'tile__time');
        const word = one(view.element, 'tile__state');
        const symbol = one(view.element, 'state-symbol');
        const symbolText = symbol.textContent;
        eq(word.textContent, 'läuft · Runde 2', 'Runde steht im Zustandswort');
        view.tickDuration(NOW + 1000);
        eq([time.textContent, one(view.element, 'tile__time') === time, one(view.element, 'tile__state') === word, word.textContent,
          one(view.element, 'state-symbol') === symbol, symbol.textContent === symbolText], ['5:01', true, true, 'läuft · Runde 2', true, true],
          'Zeit-Knoten bleibt, nur sein Text');
        const done = createTileView();
        done.fill(tile(a('d', 'done', { finished: T(10, 1, 0) })), NOW, 4);
        const after = writes;
        done.tickDuration(NOW + 60000);
        eq([writes - after, one(done.element, 'tile__time').textContent], [0, '1:00'], 'fertig: der Takt schreibt nichts');
        """);

    [Fact]
    public void Zustandswechsel_tauscht_das_Symbol_im_selben_Knoten() => Check("""
        const view = createTileView();
        const main = mainOf(view);
        view.fill(tile(a('z', 'running', { version: 1 })), NOW, 4);
        const symbol = one(main, 'state-symbol');
        const iconOf = () => one(symbol, 'wb-icon');
        eq([iconOf().textContent, iconOf().className.includes('wb-icon--spin'), symbol.className], [ICONS.running, true, 'state-symbol state-running'], 'läuft');
        view.fill(tile(a('z', 'waiting', { version: 2, attention: { kind: 'question', since: new Date(2026, 9, 21, 14, 35).getTime() } })), NOW, 4);
        eq([one(main, 'state-symbol') === symbol, iconOf().textContent, iconOf().className.includes('wb-icon--spin'), view.element.dataset.state,
          symbol.className], [true, ICONS.waiting, false, 'waiting', 'state-symbol state-waiting'], 'wartet: derselbe Knoten, ohne Drehen');
        eq(main.attrs['aria-label'].includes(', wartet seit '), true, 'Name des Knopfs folgt (wartet)');
        view.fill(tile(a('z', 'done', { version: 3, finished: T(10, 4, 0) })), NOW, 4);
        eq([one(main, 'state-symbol') === symbol, iconOf().textContent, view.element.dataset.state], [true, ICONS.done, 'done'], 'fertig');
        eq(main.attrs['aria-label'].includes(', fertig um '), true, 'Name des Knopfs folgt (fertig)');
        """);

    [Fact]
    public void Symbol_bleibt_beim_Neubau_im_selben_Knoten_und_eingehängt() => Check("""
        // K1 (Fix-Runde 1): Ein gelöstes und neu eingehängtes drehendes Symbol startet in Chromium bei 0° neu; bleibt der Zustand
        // gleich, bleiben Kopf und Symbol derselbe Knoten, ohne je gelöst zu werden (auch bei neuer Version, Werkzeug, Zeilen).
        const view = createTileView();
        const main = mainOf(view);
        view.fill(tile(a('s', 'running', { version: 1 })), NOW, 4);
        const head = one(main, 'tile__head');
        const symbol = one(main, 'state-symbol');
        const glyph = one(symbol, 'wb-icon');
        const state = one(main, 'tile__state');
        const time = one(main, 'tile__time');
        eq(glyph.className.includes('wb-icon--spin'), true, 'dreht');
        eq(view.fill(tile(a('s', 'running', { version: 2, recent: ['Bash ls'], lastTool: 'Bash' })), NOW, 4), true, 'neu gebaut');
        eq(byClass(main, 'tile__line').length, 1, 'Zeile neu');
        eq([one(main, 'tile__head') === head, one(main, 'state-symbol') === symbol, one(symbol, 'wb-icon') === glyph,
          one(main, 'tile__state') === state, one(main, 'tile__time') === time, symbol.parentNode === head, head.parentNode === main],
          [true, true, true, true, true, true, true], 'dieselben Knoten');
        eq([symbol.detaches, glyph.detaches, head.detaches], [0, 0, 0], 'nie gelöst und neu eingehängt');
        """);

    [Fact]
    public void Marken_fuer_Dateien_und_Nachrichten() => Check("""
        const agent = a('m', 'running', { changedFiles: 3, messageCount: 2 });
        eq(metricCounts(agent), { files: 3, messages: 2 }, 'metricCounts');
        eq(metricCounts(a('n', 'running')), { files: 0, messages: 0 }, 'ohne Zahlen 0');
        eq(metricsLine(agent).text, 'Subagent · Opus 5.5 · 1k Kontext · ↓ 100 · 1 Tool', 'Text ohne Marken');
        const view = createTileView();
        view.fill(tile(agent), NOW, 0);
        const marks = byClass(mainOf(view), 'tile__count');
        eq(marks.map(m => m.dataset.kind), ['files', 'messages'], 'Reihenfolge');
        eq(marks.map(m => one(m, 'wb-icon').textContent), [ICONS.changed, ICONS.mail], 'Symbole');
        eq(marks.map(m => one(m, 'wb-icon').className.includes('wb-icon--small')), [true, true], 'klein');
        eq(marks.map(m => one(m, 'tile__count-text').textContent), ['3 Dateien', '2 Nachrichten'], 'Wörter');
        view.fill(tile(a('m', 'running', { version: 2, changedFiles: 1, messageCount: 0 })), NOW, 0);
        eq(byClass(mainOf(view), 'tile__count').map(m => one(m, 'tile__count-text').textContent), ['1 Datei'], 'Einzahl, ohne Nachrichten fehlt die Marke');
        view.fill(tile(a('m', 'running', { version: 3 })), NOW, 0);
        eq(byClass(mainOf(view), 'tile__count').length, 0, 'ohne beides keine Marken');
        """);

    [Fact]
    public void Arbeitszeilen_mit_Marke() => Check("""
        const markOf = line => one(one(line, 'tile__mark'), 'wb-icon').textContent;
        const work = tileLine('Bash npm test');
        eq([markOf(work), plainWords(work.textContent), one(work, 'tile__mark').attrs['aria-hidden']], [ICONS.chevronRight, 'Bash npm test', 'true'], 'Arbeitszeile');
        eq(markOf(tileLine(ARRIVED_PREFIX + 'Nachricht angekommen 10:15')), ICONS.forward, 'zugestellte Nachricht');
        const view = createTileView({ compact: true });
        view.fill(tile(a('w', 'waiting', { attention: { kind: 'question', summary: 'Weiter?' } })), NOW, 4);
        eq(markOf(one(view.element, 'tile__attention')), ICONS.waiting, 'Wartegrund');
        """);

    [Fact]
    public void Gestartet_von_als_eigene_Zeile_der_vollen_Kachel() => Check("""
        // Plan Stufe 3a, Task 10 (A4): Wurzel mit unbekanntem Aufrufer – „gestartet von ‹Kennung›“ unter der Kennzeile.
        const view = createTileView();
        const agent = a('s', 'running', { recent: ['Read a.md'] });
        eq(view.fill(tile(agent), NOW, 4, { startedBy: 'zz-alt' }), true, 'erstes fill');
        const main = mainOf(view);
        eq([rows(main), one(main, 'tile__origin').textContent, view.extraLines], [['tile__head', 'tile__meta', 'tile__origin', 'tile__line'],
          'gestartet von zz-alt', 1], 'eigene Zeile nach der Kennzeile, zählt als Zusatzzeile');
        const before = writes;
        eq([view.fill(tile(agent), NOW, 4, { startedBy: 'zz-alt' }), writes - before], [false, 0], 'gleich: nichts geschrieben');
        eq(view.fill(tile(agent), NOW, 4, { startedBy: null }), true, 'ohne Aufrufer: neu');
        eq([rows(main), view.extraLines], [['tile__head', 'tile__meta', 'tile__line'], 0], 'Zeile weg (Seitenleiste: wie bisher)');
        const compact = createTileView({ compact: true });
        compact.fill(tile(agent), NOW, 4, { startedBy: 'zz-alt' });
        eq(rows(mainOf(compact)), ['tile__head', 'tile__meta', 'tile__line'], 'kompakt ohne die Zeile (Nachkommen haben einen bekannten Aufrufer)');
        """);

    [Fact]
    public void Kachel_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-tile-view.js", "agent-states.js", "icons.js").Check(FakeDom + """
        const view = createTileView();
        const agent = a('s', 'running', { recent: ['Read a.md'], worktreeBranch: 'feat-x' });
        view.fill(tile(agent), NOW, 4, { startedBy: 'zz-alt' });
        const main = mainOf(view);
        eq(one(main, 'tile__origin').textContent, 'started by zz-alt', 'gestartet von');
        eq([one(main, 'tile__branch').attrs.title, one(main, 'tile__branch').textContent.includes('Worktree branch ')], ['Worktree branch feat-x', true], 'Branch');
        const mate = createTileView();
        mate.fill(tile(a('t', 'running', { kind: 'teammate' })), NOW, 4);
        eq(one(mainOf(mate), 'tile__hint').textContent, "Talk to it via Claude's agent panel in the terminal", 'Teammate-Hinweis');
        const waiting = createTileView({ compact: true });
        waiting.fill(tile(a('w', 'waiting', { attention: { kind: 'question', summary: 'Go on?' } })), NOW, 4);
        eq(one(waiting.element, 'tile__attention').textContent.includes('Question: Go on?'), true, 'Wartegrund');
        eq(one(waiting.element, 'tile__state').textContent, 'waiting', 'Zustandswort');
        const text = [one(main, 'tile__origin').textContent, one(main, 'tile__branch').attrs.title, one(mainOf(mate), 'tile__hint').textContent,
          one(main, 'tile__meta').textContent];
        eq(text.every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
