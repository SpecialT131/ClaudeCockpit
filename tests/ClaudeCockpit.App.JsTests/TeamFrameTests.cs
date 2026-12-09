// TeamFrameTests.cs – Tests für den Team-Rahmen und den Aufgabenblock der Seitenleiste mit Schein-DOM und Schein-Uhr
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class TeamFrameTests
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
            this.clientHeight = 0;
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
              if (c.contains?.(document.activeElement)) document.activeElement = document.body;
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
            const e = Object.assign({ target: this, prevented: false, preventDefault() { e.prevented = true; }, stopPropagation() {} }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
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
        const T = (h, m, s) => `2026-10-21T${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}+00:00`;
        const a = (id, state, extra = {}) => ({
          id, kind: 'subagent', name: id, agentType: 'Explore', description: null, task: null, model: 'Opus 5.5', state,
          attention: null, contextTokens: 1000, outputTokens: 100, tools: 1, started: T(10, 0, 0), finished: null,
          lastTool: null, lastText: null, recent: [], workflowKey: null, currentSession: true, version: 1, round: 1,
          teamKey: null, color: null, ...extra,
        });
        const snap = (agents, workflows = []) => ({ agents, workflows, activeCount: 0, waitingCount: 0 });
        const K = 'session-2ccd1790#1';
        const tm = (id, state, x = {}) => a(id, state, { kind: 'teammate', agentType: id, teamKey: K, color: 'blue', ...x });
        const task = (id, status, x = {}) => ({ id, subject: 'Aufgabe ' + id, status, owner: null, ownerColor: null, blockedBy: [], ...x });
        const member = (id, color, joined) => ({ agentId: id, name: id, color, joined });
        const teamMsg = (tasks, version = 1, sessionTasks = null,
          members = [member('t1', 'blue', T(10, 0, 1)), member('t2', 'green', T(10, 0, 3))]) =>
          ({ teams: [{ key: K, name: 'session-2ccd1790', members, tasks, ended: false, currentSession: true }], sessionTasks, version });
        const list5 = () => ({ items: [task('1', 'completed'), task('2', 'in_progress', { owner: 'alpha', ownerColor: 'blue' }),
          task('3', 'completed'), task('4', 'pending', { blockedBy: ['2'] }), task('5', 'pending')], allDone: false, total: 5 });
        const frameOf = key => byClass(panel, 'team-frame').find(f => f.dataset.key === key);
        const memberKeys = frame => byClass(one(frame, 'team-frame__members'), 'tile').map(t => t.dataset.key);
        const panel = new FakeElement('div');
        panel.clientHeight = 4000;
        // Reiter „Agenten“: beschriftet das Panel (index.html, aria-labelledby); Ersatzziel, wenn „Aufgaben · …“ mit dem Fokus verschwindet.
        const reiter = new FakeElement('button');
        panel.setAttribute('aria-labelledby', 'sidebar-tab-agents');
        document.getElementById = id => (id === 'sidebar-tab-agents' ? reiter : null);
        const terminal = new FakeElement('textarea');
        document.activeElement = terminal;
        const sent = [];
        const opened = [];
        const tiles = createAgentTiles(panel, { send: (type, fields) => sent.push([type, fields]), onOpen: id => opened.push(id) });

        """;

    private static void Check(string body) => JsModule.Load("agent-tiles.js", "agent-tile-view.js", "agent-states.js", "icons.js").Check(FakeDom + body);

    [Fact]
    public void Rahmen_mit_Kopf_Fortschritt_Mitgliedern_und_Farbstreifen() => Check("""
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', 'waiting', { started: T(10, 0, 3), color: 'green' }),
          a('s1', 'running')]));
        tiles.teams(teamMsg(list5()));
        const frame = one(panel, 'team-frame');
        eq([frame.dataset.key, group('waiting').contains(frame), frame.attrs.role, frame.className.split(' ').includes('tile')],
          ['t:' + K, true, 'listitem', false], 'Rahmen in der Gruppe des dringendsten Mitglieds (N3), selbst keine Kachel');
        eq([one(frame, 'team-frame__name').textContent, plainWords(one(frame, 'team-frame__counter').textContent), one(frame, 'team-frame__toggle').attrs.title],
          ['Team · 2 Mitglieder', '2/5 erledigt', 'session-2ccd1790'], 'Kopf ohne technischen Namen, der nur als Tooltip (N2); Zählung in Wörtern');
        // UX Teil 2, Task 6 (P-10): Symbol team im Kopf, Pfeil als Chevron (aufgeklappt nach unten).
        eq([one(one(frame, 'team-frame__symbol'), 'wb-icon').textContent, one(one(frame, 'team-frame__arrow'), 'wb-icon').textContent],
          [ICONS.team, ICONS.chevronDown], 'Kopf: Symbol team und Pfeil');
        eq(one(frame, 'team-frame__head').childNodes.length > 0 && byClass(one(frame, 'team-frame__head'), 'team-frame__symbol').length, 1, 'Symbol steht im Kopf');
        const bar = one(frame, 'task-progress');
        eq([bar.attrs.role, bar.attrs['aria-valuenow'], bar.attrs['aria-valuemax'], bar.attrs['aria-valuetext']],
          ['progressbar', '2', '5', '2 von 5 erledigt, 1 in Arbeit'], 'Fortschritt mit Text');
        eq([one(bar, 'task-progress__done').style.props.width, one(bar, 'task-progress__active').style.props.width], ['40%', '20%'], 'Anteile');
        const members = one(frame, 'team-frame__members');
        eq([members.attrs.role, members.attrs['aria-label']], ['list', 'Mitglieder'], 'Mitglieder als Liste');
        eq(byClass(members, 'tile').map(t => t.dataset.key), ['a:t1', 'a:t2'], 'Mitglieder nach Eintritt');
        eq(frame.contains(tileOf('a:s1')), false, 'Subagent außerhalb des Rahmens');
        eq([tileOf('a:t2').className.includes('tile--teammate'), tileOf('a:t2').style.props['--tile-stripe'],
          tileOf('a:t1').style.props['--tile-stripe'], tileOf('a:s1').style.props['--tile-stripe']],
          [true, 'var(--teammate-green)', 'var(--teammate-blue)', undefined], 'Farbstreifen (N8)');
        eq([byClass(frame, 'tile__hint').length, byClass(frame, 'tile__pin').length], [0, 1], 'kein Hinweis je Mitglied, nur der Rahmen hat 📌');
        eq([tileOf('a:t1').dataset.kind, one(tileOf('a:t1'), 'tile__main').dataset.pointerFocus], ['teammate', 'take'], 'Mitglied öffnet die Detailansicht');
        one(tileOf('a:t2'), 'tile__main').fire('click');
        eq([opened, document.activeElement === terminal], [['t2'], true], 'Klick auf ein Mitglied öffnet; Host-Daten bewegen den Fokus nicht');
        """);

    [Fact]
    public void Mitglieder_wechseln_ihren_Platz_nicht() => Check("""
        // N3, Anti-Ziel: Die Mitglieder stehen nach ihrem Eintritt, nie nach dem Zustand.
        const two = (s1, s2, v) => [tm('t1', s1, { started: T(10, 0, 1), version: v }), tm('t2', s2, { started: T(10, 0, 3), version: v })];
        tiles.update(snap(two('running', 'waiting', 1)));
        tiles.teams(teamMsg(null));
        const frame = frameOf('t:' + K);
        const [r1, r2] = byClass(frame, 'tile');
        eq([memberKeys(frame), group('waiting').contains(frame)], [['a:t1', 'a:t2'], true], 'nach Eintritt');
        moves = 0;
        tiles.update(snap(two('waiting', 'running', 2)));
        eq([memberKeys(frame), moves, byClass(frame, 'tile')[0] === r1, byClass(frame, 'tile')[1] === r2], [['a:t1', 'a:t2'], 0, true, true],
          'Zustandswechsel verschiebt nichts');
        eq([tileOf('a:t1').dataset.state, tileOf('a:t2').dataset.state], ['waiting', 'running'], 'Inhalt aktuell');
        const three = [member('t1', 'blue', T(10, 0, 1)), member('t2', 'green', T(10, 0, 3)), member('t3', 'red', T(10, 0, 5))];
        tiles.update(snap([...two('waiting', 'running', 2), tm('t3', 'running', { started: T(10, 0, 5) })]));
        tiles.teams(teamMsg(null, 2, null, three));
        eq([memberKeys(frame), moves, one(frame, 'team-frame__name').textContent], [['a:t1', 'a:t2', 'a:t3'], 0, 'Team · 3 Mitglieder'],
          'später Beigetretener ans Ende');
        tiles.update(snap([tm('t1', 'ended', { started: T(10, 0, 1), version: 3, finished: T(10, 4, 0) }),
          tm('t2', 'waiting', { started: T(10, 0, 3), version: 3 }), tm('t3', 'running', { started: T(10, 0, 5) })]));
        tiles.teams(teamMsg(null, 3, null, three.slice(1)));
        eq([memberKeys(frame), moves, group('waiting').contains(frame)], [['a:t1', 'a:t2', 'a:t3'], 0, true],
          'ein beendetes Mitglied, das aus team.members verschwindet, bleibt an seinem Platz');
        """);

    [Fact]
    public void Rahmen_nach_clear_und_zweites_Team() => Check("""
        // Review Focus 2, N3: Nach /clear tragen die Mitglieder currentSession false, das Team bleibt aktuell.
        const K2 = 'session-2ccd1790#2';
        tiles.update(snap([tm('t1', 'running', { currentSession: false, started: T(10, 0, 1) }),
          tm('t2', 'idle', { currentSession: false, started: T(10, 0, 3) })]));
        tiles.teams(teamMsg(null));
        const first = frameOf('t:' + K);
        eq([group('running').contains(first), group('earlier'), memberKeys(first)], [true, undefined, ['a:t1', 'a:t2']],
          'nach /clear in den aktuellen Gruppen, keine „Frühere Sitzung“');
        const old = [tm('t1', 'ended', { currentSession: false, started: T(10, 0, 1), version: 2 }),
          tm('t2', 'ended', { currentSession: false, started: T(10, 0, 3), version: 2 })];
        tiles.update(snap([...old, tm('n1', 'running', { teamKey: K2, started: T(10, 2, 0) }),
          tm('n2', 'running', { teamKey: K2, started: T(10, 2, 1), color: 'green' })]));
        tiles.teams({ teams: [
          { key: K, name: 'session-2ccd1790', members: [member('t1', 'blue', T(10, 0, 1)), member('t2', 'green', T(10, 0, 3))],
            tasks: null, ended: true, currentSession: true },
          { key: K2, name: 'session-2ccd1790', members: [member('n1', 'blue', T(10, 2, 0)), member('n2', 'green', T(10, 2, 1))],
            tasks: null, ended: false, currentSession: true }], sessionTasks: null, version: 2 });
        const second = frameOf('t:' + K2);
        eq(byClass(panel, 'team-frame').map(f => f.dataset.key), ['t:' + K2, 't:' + K], 'zwei Rahmen mit eigenen Schlüsseln');
        eq([group('done').contains(first), group('running').contains(second), frameOf('t:' + K) === first],
          [true, true, true], 'der alte unter „Fertig“ (derselbe Knoten), der neue läuft');
        eq([memberKeys(first), memberKeys(second)], [['a:t1', 'a:t2'], ['a:n1', 'a:n2']], 'Mitglieder je Rahmen');
        one(first, 'team-frame__toggle').fire('click');
        eq([one(first, 'team-frame__toggle').attrs['aria-expanded'], one(second, 'team-frame__toggle').attrs['aria-expanded'],
          memberKeys(first), memberKeys(second)], ['false', 'true', [], ['a:n1', 'a:n2']], 'Aufklappzustand je Rahmen');
        """);

    [Fact]
    public void Aufgabenliste_aufklappen_und_halten() => Check("""
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', 'running', { started: T(10, 0, 3), color: 'green' })]));
        tiles.teams(teamMsg(list5()));
        const frame = frameOf('t:' + K);
        const block = one(frame, 'task-block');
        const toggle = one(block, 'task-block__toggle');
        const tasks = one(block, 'task-list');
        eq([toggle.tagName, toggle.attrs.type, plainWords(toggle.textContent), toggle.attrs['aria-expanded'], tasks.hidden, block.dataset.owners],
          ['BUTTON', 'button', 'Aufgaben · 2 offen · 1 in Arbeit · 2 erledigt', 'false', true, 'true'], 'Zeile zugeklappt (C12)');
        const taskArrow = () => one(one(toggle, 'task-block__arrow'), 'wb-icon').textContent;
        const taskArrowClosed = taskArrow();
        eq([one(toggle, 'task-block__arrow').attrs['aria-hidden'], toggle.dataset.pointerFocus, taskArrowClosed], ['true', undefined, ICONS.chevronRight], 'Pfeil aria-hidden (Chevron nach rechts), kein take');
        const held = toggle.fire('keydown', { key: 'Enter', repeat: true });
        eq([toggle.attrs['aria-expanded'], held.prevented], ['false', true], 'gehaltene Eingabetaste klappt nichts');
        toggle.fire('click');
        eq([toggle.attrs['aria-expanded'], taskArrow(), tasks.hidden, tasks.attrs.role],
          ['true', ICONS.chevronDown, false, 'list'], 'aufgeklappt');
        const rows = () => byClass(tasks, 'task-row');
        const tuple = r => [one(r, 'task-row__icon').textContent.length > 0, one(r, 'visually-hidden').textContent,
          one(r, 'task-row__text').textContent, one(r, 'task-row__owner').textContent];
        eq(rows().map(tuple), [[true, 'in Arbeit: ', '#2 Aufgabe 2', 'alpha'], [true, 'offen: ', '#4 Aufgabe 4', '–'],
          [true, 'offen: ', '#5 Aufgabe 5', '–'], [true, 'erledigt: ', '#1 Aufgabe 1', '–'], [true, 'erledigt: ', '#3 Aufgabe 3', '–']],
          'Zeilen: Symbol, Zustand als Text, Nummer und Betreff, Besitzer');
        // P-10: running (ohne Drehen) / pending / check aus ICONS; „offen“ und „in Arbeit“ unterscheiden sich im Symbol.
        eq(rows().map(r => one(one(r, 'task-row__icon'), 'wb-icon').textContent), [ICONS.running, ICONS.pending, ICONS.pending, ICONS.check, ICONS.check],
          'je Zustand das Symbol aus ICONS');
        eq(byClass(tasks, 'wb-icon--spin').length, 0, 'im Aufgabenblock dreht nichts');
        const r2 = rows()[0];
        eq([r2.tagName, r2.attrs.role, r2.dataset.id, r2.dataset.status, one(r2, 'task-row__icon').attrs['aria-hidden']],
          ['DIV', 'listitem', '2', 'in_progress', 'true'], 'Zeile ist Text, kein Knopf');
        eq([one(r2, 'task-row__owner').style.props['--owner-color'], one(rows()[1], 'task-row__owner').style.props['--owner-color']],
          ['var(--teammate-blue)', undefined], 'Besitzer in seiner Farbe, ohne Besitzer „–“');
        eq(rows().map(r => byClass(r, 'task-row__blocked').map(b => b.textContent)), [[], ['⛓ blockiert durch #2'], [], [], []],
          'blockiert unter #4');
        toggle.focus();
        const items = list5().items.map(t => t.id === '2' ? { ...t, status: 'completed' } : t);
        tiles.teams(teamMsg({ items, allDone: false, total: 5 }, 2));
        eq([toggle.attrs['aria-expanded'], tasks.hidden, document.activeElement === toggle, one(frame, 'task-block__toggle') === toggle],
          ['true', false, true, true], 'neue Daten: bleibt aufgeklappt, Fokus bleibt');
        eq(rows().map(r => [r.dataset.id, byClass(r, 'task-row__blocked').length]), [['4', 0], ['5', 0], ['1', 0], ['2', 0], ['3', 0]],
          '#4 nicht mehr blockiert');
        eq(plainWords(one(frame, 'team-frame__counter').textContent), '3/5 erledigt', 'Kopf zählt mit');
        tiles.teams(teamMsg({ items: [], allDone: true, total: 5 }, 3));
        const done = one(block, 'task-block__done');
        eq([plainWords(done.textContent), done.hidden, toggle.hidden, tasks.hidden, plainWords(one(frame, 'team-frame__counter').textContent)],
          ['alle 5 erledigt', false, true, true, '5/5 erledigt'], 'gehaltene Liste: Knopf und Liste verborgen');
        eq(one(one(done, 'task-block__done-icon'), 'wb-icon').textContent, ICONS.check, '„alle erledigt“ mit Symbol check davor');
        tiles.teams(teamMsg(list5(), 2));
        eq([plainWords(one(frame, 'team-frame__counter').textContent), done.hidden], ['5/5 erledigt', false], 'ältere Version verworfen');
        """);

    [Fact]
    public void Rahmen_aufklappen_und_anheften() => Check("""
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', 'running', { started: T(10, 0, 3) }), a('s1', 'running')]));
        tiles.teams(teamMsg(list5()));
        const frame = frameOf('t:' + K);
        const toggle = one(frame, 'team-frame__toggle');
        const arrow = one(frame, 'team-frame__arrow');
        const arrowOpen = arrow.textContent;
        eq([toggle.tagName, toggle.attrs.type, toggle.attrs['aria-expanded'], arrow.textContent, arrow.attrs['aria-hidden']],
          ['BUTTON', 'button', 'true', arrowOpen, 'true'], 'anfangs aufgeklappt (C12)');
        toggle.focus();
        toggle.fire('click');
        eq([toggle.attrs['aria-expanded'], arrow.textContent !== arrowOpen, byClass(frame, 'tile').length, one(frame, 'task-block').hidden],
          ['false', true, 0, true], 'zugeklappt: keine Kacheln, kein Aufgabenblock');
        eq([one(frame, 'team-frame__name').textContent, one(frame, 'task-progress').hidden, tileOf('a:t1')],
          ['Team · 2 Mitglieder', false, undefined], 'Kopf und Fortschritt bleiben, Mitglieds-Datensätze entfernt');
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1), version: 2 }), tm('t2', 'running', { started: T(10, 0, 3) }),
          a('s1', 'running')]));
        eq([toggle.attrs['aria-expanded'], byClass(frame, 'tile').length, document.activeElement === toggle], ['false', 0, true],
          'neue agents: bleibt zu, Fokus bleibt');
        const held = toggle.fire('keydown', { key: 'Enter', repeat: true });
        eq([toggle.attrs['aria-expanded'], held.prevented], ['false', true], 'gehaltene Eingabetaste klappt nichts');
        toggle.fire('keydown', { key: 'Enter' });
        eq([toggle.attrs['aria-expanded'], arrow.textContent === arrowOpen, memberKeys(frame)], ['true', true, ['a:t1', 'a:t2']],
          'Enter klappt auf, Mitglieder neu gezeichnet');
        const pin = one(frame, 'tile__pin');
        eq([pin.attrs['aria-pressed'], pin.attrs['aria-label'], pin.dataset.pointerFocus, toggle.dataset.pointerFocus],
          ['false', 'Team anheften', undefined, undefined], 'Anheften wirkt auf den Rahmen; Pfeil und 📌 ohne take');
        panel.fire('pointerenter');
        pin.fire('click');
        eq([byClass(group('pinned'), 'team-frame').map(f => f.dataset.key), pin.attrs['aria-pressed'], pin.attrs['aria-label']],
          [['t:' + K], 'true', 'Team lösen'], 'Rahmen unter „Angeheftet“, auch mit der Maus über der Liste');
        eq(document.activeElement === toggle, true, 'Fokus nach dem Verschieben zurück auf dem Pfeil');
        // Review 7, K1: 📌 über onPress – eine gehaltene Eingabetaste heftet nicht im Takt der Wiederholung an und ab.
        const heldPin = pin.fire('keydown', { key: 'Enter', repeat: true });
        eq([pin.attrs['aria-pressed'], heldPin.prevented, group('pinned').contains(frame)], ['true', true, true],
          'gehaltene Eingabetaste am 📌 wirkt nicht (kein Klick des Browsers)');
        const enterPin = pin.fire('keydown', { key: 'Enter' });
        eq([pin.attrs['aria-pressed'], enterPin.prevented, group('pinned')], ['false', true, undefined], 'Eingabetaste (erstes keydown) löst');
        pin.fire('click', { detail: 0 });
        eq([pin.attrs['aria-pressed'], group('pinned').contains(frame), document.activeElement === toggle], ['true', true, true],
          'Leertaste bzw. Maus (Klick) heftet wieder an; Fokus bleibt auf dem Pfeil');
        tiles.update(snap([tm('t1', 'waiting', { started: T(10, 0, 1), version: 3 }), tm('t2', 'running', { started: T(10, 0, 3) }),
          a('s1', 'running')]));
        tiles.teams(teamMsg(list5(), 2));
        eq([document.activeElement === toggle, group('pinned').contains(frame)], [true, true], 'Fokus bleibt nach update() und teams()');
        """);

    [Fact]
    public void Rahmen_eingefroren_unter_der_Maus() => Check("""
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', 'waiting', { started: T(10, 0, 3) })]));
        tiles.teams(teamMsg(null));
        const frame = frameOf('t:' + K);
        eq(group('waiting').contains(frame), true, 'in „Wartet“');
        panel.fire('pointerenter');
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', 'running', { started: T(10, 0, 3), version: 2 })]));
        eq([group('waiting').contains(frame), tileOf('a:t2').dataset.state], [true, 'running'], 'eingefroren: bleibt in „Wartet“, Inhalt aktuell');
        panel.fire('pointerleave');
        eq([group('running').contains(frame), group('waiting')], [true, undefined], 'nach dem Verlassen in „Läuft“');
        """);

    [Fact]
    public void Fertiger_Rahmen_klappt_ein() => Check("""
        const fin = T(10, 0, 10);
        tiles.update(snap([tm('t1', 'done', { started: T(10, 0, 1), finished: fin }), tm('t2', 'done', { started: T(10, 0, 3), finished: fin })]));
        tiles.teams(teamMsg(null));
        eq([frameOf('t:' + K), tileOf('a:t1'), plainWords(one(group('done'), 'tile-more').textContent)], [undefined, undefined, '1 fertig'],
          'eingeklappt wie eine fertige Kachel (N3)');
        one(group('done'), 'tile-more').fire('click');
        eq([group('done').contains(frameOf('t:' + K)), memberKeys(frameOf('t:' + K))], [true, ['a:t1', 'a:t2']], 'aufgeklappt sichtbar');
        one(group('done'), 'tile-more').fire('click');
        eq(frameOf('t:' + K), undefined, 'wieder eingeklappt');
        tiles.update(snap([tm('t1', 'error', { started: T(10, 0, 1), finished: fin }), tm('t2', 'done', { started: T(10, 0, 3), finished: fin })]));
        eq([group('done').contains(frameOf('t:' + K)), byClass(panel, 'tile-more').length], [true, 0], 'mit einem Fehler nie eingeklappt');
        """);

    [Fact]
    public void Höhenverteilung_zählt_Mitglieder() => Check("""
        // Muster aus AgentTilesTests: fixed = 0 + 16 − 3 · 4 = 4; Bedarf 3 · (16 + (2 + r) · 18) + 4 → r = 2 (268 ≤ 300, r = 3
        // ergäbe 322). Der Rahmen ist keine aktive Kachel. Mit dem Block oben (40 px, L-C2) fixed = 44 → r = 1.
        panel.clientHeight = 300;
        const recent = ['1', '2', '3', '4'];
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1), recent }), tm('t2', 'running', { started: T(10, 0, 3), recent }),
          a('s1', 'running', { recent })]));
        tiles.teams(teamMsg(null));
        flushFrames();
        eq(['a:t1', 'a:t2', 'a:s1'].map(k => byClass(tileOf(k), 'tile__line').length), [2, 2, 2], 'je Kachel zwei Arbeitszeilen');
        const blockRoot = one(panel, 'task-block--session');
        Object.defineProperty(blockRoot, 'offsetHeight', { value: 40 });
        tiles.teams(teamMsg(null, 2, { items: [task('1', 'pending')], allDone: false, total: 1 }));
        flushFrames();
        eq(['a:t1', 'a:t2', 'a:s1'].map(k => byClass(tileOf(k), 'tile__line').length), [1, 1, 1], 'der Aufgabenblock oben zählt zu fixed');
        """);

    [Fact]
    public void Höhenverteilung_zählt_den_Außenabstand_von_Aufgabenblock_und_Zeile() => Check("""
        // Nachtrag Task 4 der 3c-2 (Review, Minor 3): Aufgabenblock und Zeile „im Hintergrund“ haben margin-bottom 8 px
        // (agents.css); fixed zählt sie mit, verborgen zählt nichts. Ein laufender Agent: fixed = 16 − 4 = 12 ohne beides,
        // Bedarf 16 + (2 + r) · 18 + fixed. Jede Stufe beginnt bei vier Zeilen (2000 px) und misst dann die Zielhöhe.
        const recent = ['1', '2', '3', '4'];
        const line = panel.childNodes[0];
        const blockRoot = one(panel, 'task-block--session');
        Object.defineProperty(blockRoot, 'offsetHeight', { get: () => (blockRoot.hidden ? 0 : 40) });
        Object.defineProperty(line, 'offsetHeight', { get: () => (line.hidden ? 0 : 24) });
        const base = getComputedStyle(panel);
        globalThis.getComputedStyle = node => ({ ...base, marginTop: '0px', marginBottom: node === blockRoot || node === line ? '8px' : '0px' });
        const sessions = n => Array.from({ length: n }, (_, i) => ({ key: `k${i}`, jobId: `k${i}`, state: 'running', agents: 0,
          since: T(10, 0, i), lastActivity: T(10, 1, i), attention: null }));
        const show = (bg, tasks, version) => {
          tiles.update({ ...snap([a('s1', 'running', { recent })]), background: { sessions: sessions(bg), movedTo: null } });
          tiles.teams({ teams: [], sessionTasks: tasks ? { items: [task('1', 'pending')], allDone: false, total: 1 } : null, version });
        };
        const settle = () => { resized(); flushFrames(); flushFrames(); };
        const linesAt = h => {
          panel.clientHeight = 2000;
          settle();
          panel.clientHeight = h;
          settle();
          return byClass(tileOf('a:s1'), 'tile__line').length;
        };
        show(0, true, 1);
        eq([blockRoot.hidden, line.hidden, linesAt(180)], [false, true, 3],
          'Aufgabenblock 40 + 8: fixed 60, vier Zeilen bräuchten 184 > 180 → drei (ohne Außenabstand passten vier)');
        show(2, false, 2);
        eq([blockRoot.hidden, line.hidden, linesAt(165)], [true, false, 3],
          'Zeile 24 + 8: fixed 44, vier Zeilen bräuchten 168 > 165 → drei (ohne Außenabstand passten vier)');
        show(2, true, 3);
        eq(linesAt(200), 3, 'beide: fixed 92, vier Zeilen bräuchten 216, drei 198 ≤ 200 (ohne Außenabstände 200 → vier)');
        show(0, false, 4);
        eq([blockRoot.hidden, line.hidden, linesAt(136)], [true, true, 4], 'beide verborgen: kein Außenabstand, 136 reichen für vier');
        """);

    [Fact]
    public void Aufgabenblock_ohne_Team() => Check("""
        // N13: oben im Reiter, vor Leersatz und Kacheln; Besitzerspalte nur mit Besitzern; D1/L-C14: id="session-tasks".
        // Seit Teil 3c-2, Task 4 steht davor nur die (ohne Hintergrund-Sitzungen verborgene) Zeile „‹n› im Hintergrund“.
        const empty = one(panel, 'sidebar__empty');
        const block = one(panel, 'task-block--session');
        eq([panel.childNodes[0].attrs.id, panel.childNodes[0].hidden], ['sidebar-background', true], 'davor nur die verborgene Zeile „im Hintergrund“');
        eq([panel.childNodes[1] === block, block.attrs.id, block.hidden, block.className], [true, 'session-tasks', true, 'task-block task-block--session'],
          'Block zuerst nach ihr im Panel, ohne Aufgaben verborgen');
        tiles.teams({ teams: [], sessionTasks: { items: [task('1', 'completed'), task('2', 'in_progress'), task('3', 'pending', { blockedBy: ['2'] })],
          allDone: false, total: 3 }, version: 1 });
        const toggle = one(block, 'task-block__toggle');
        eq([block.hidden, plainWords(toggle.textContent), toggle.attrs['aria-expanded'], empty.hidden], [false, 'Aufgaben · 1 offen · 1 in Arbeit · 1 erledigt', 'false', false],
          'Block sichtbar; ohne Agenten bleibt der Leersatz');
        const bar = one(block, 'task-progress');
        eq([bar.hidden, bar.attrs['aria-valuetext'], one(bar, 'task-progress__done').style.props.width, one(bar, 'task-progress__active').style.props.width],
          [false, '1 von 3 erledigt, 1 in Arbeit', '33.33%', '33.33%'], 'eigener Fortschritt');
        toggle.fire('click');
        eq([block.dataset.owners, byClass(block, 'task-row').map(r => r.dataset.id), byClass(block, 'task-row__owner').length],
          ['false', ['2', '3', '1'], 0], 'ohne Besitzer keine Besitzerspalte');
        eq(byClass(block, 'task-row__blocked').map(b => b.textContent), ['⛓ blockiert durch #2'], 'blockiert');
        tiles.teams({ teams: [], sessionTasks: { items: [task('1', 'completed'), task('2', 'in_progress', { owner: 'alpha', ownerColor: 'blue' }),
          task('3', 'pending', { blockedBy: ['2'] })], allDone: false, total: 3 }, version: 2 });
        eq([block.dataset.owners, byClass(block, 'task-row__owner').map(o => o.textContent), toggle.attrs['aria-expanded']],
          ['true', ['alpha', '–', '–'], 'true'], 'mit einem Besitzer: Spalte, sonst „–“; bleibt aufgeklappt');
        tiles.teams({ teams: [], sessionTasks: { items: [], allDone: true, total: 3 }, version: 3 });
        eq([plainWords(one(block, 'task-block__done').textContent), toggle.hidden, block.hidden, one(bar, 'task-progress__done').style.props.width],
          ['alle 3 erledigt', true, false, '100%'], 'alle erledigt, Balken voll');
        tiles.teams({ teams: [], sessionTasks: null, version: 4 });
        eq([block.hidden, empty.hidden, panel.childNodes.indexOf(empty), panel.childNodes.indexOf(one(panel, 'tile-stack'))],
          [true, false, 2, 3], 'ohne Liste verborgen; Reihenfolge Zeile „im Hintergrund“, Block, Leersatz, Kacheln');
        eq(document.activeElement === terminal, true, 'kein Fokuswechsel');
        """);

    [Fact]
    public void Aufgaben_Knopf_verschwindet_mit_dem_Fokus() => Check("""
        // Review 7, 7A-1 mit Ergänzung: Verschwindet der fokussierte Knopf „Aufgaben · …“ (alle erledigt, Liste oder Block
        // weg, Rahmen weg), geht der Fokus auf den Pfeil des Rahmens bzw. auf den Reiter „Agenten“ – nie body, nie das
        // Terminal; hatte der Knopf keinen Fokus, bleibt er, wo er ist.
        const away = () => [document.activeElement === document.body, document.activeElement === terminal];
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', 'running', { started: T(10, 0, 3) })]));
        tiles.teams(teamMsg(list5()));
        const frame = frameOf('t:' + K);
        const arrow = one(frame, 'team-frame__toggle');
        const tasksToggle = one(one(frame, 'task-block'), 'task-block__toggle');
        tasksToggle.focus();
        tiles.teams(teamMsg({ items: [], allDone: true, total: 5 }, 2));
        eq([tasksToggle.hidden, document.activeElement === arrow, ...away()], [true, true, false, false],
          'Rahmen, alle erledigt: Fokus auf den Pfeil des Rahmens');
        tiles.teams(teamMsg(list5(), 3));
        tasksToggle.focus();
        tiles.teams(teamMsg(null, 4));
        eq([one(frame, 'task-block').hidden, document.activeElement === arrow, ...away()], [true, true, false, false],
          'Rahmen, Liste weg: Fokus auf den Pfeil');
        tiles.teams(teamMsg(list5(), 5));
        tasksToggle.focus();
        arrow.fire('click'); // Maus auf dem Pfeil (nimmt den Fokus nicht): Rahmen zu, der Aufgabenblock verschwindet
        eq([one(frame, 'task-block').hidden, document.activeElement === arrow], [true, true], 'Rahmen zugeklappt: Fokus auf den Pfeil');
        arrow.fire('click');
        tasksToggle.focus();
        tiles.update(snap([a('s1', 'running')]));
        tiles.teams({ teams: [], sessionTasks: null, version: 6 });
        eq([frameOf('t:' + K), document.activeElement === reiter, ...away()], [undefined, true, false, false],
          'Rahmen ganz weg: Fokus auf den Reiter „Agenten“');

        const block = one(panel, 'task-block--session');
        const sessionToggle = one(block, 'task-block__toggle');
        tiles.teams({ teams: [], sessionTasks: { items: [task('1', 'pending')], allDone: false, total: 1 }, version: 7 });
        sessionToggle.focus();
        tiles.teams({ teams: [], sessionTasks: null, version: 8 }); // ein Teammate kommt dazu: die Liste wandert in den Rahmen (N13)
        eq([block.hidden, document.activeElement === reiter, ...away()], [true, true, false, false],
          'Block ohne Team, sessionTasks null: Fokus auf den Reiter „Agenten“');
        tiles.teams({ teams: [], sessionTasks: { items: [task('1', 'pending')], allDone: false, total: 1 }, version: 9 });
        sessionToggle.focus();
        tiles.teams({ teams: [], sessionTasks: { items: [], allDone: true, total: 1 }, version: 10 });
        eq([sessionToggle.hidden, block.hidden, document.activeElement === reiter, ...away()], [true, false, true, false, false],
          'Block ohne Team, alle erledigt: Fokus auf den Reiter „Agenten“');
        tiles.teams({ teams: [], sessionTasks: { items: [task('1', 'pending')], allDone: false, total: 1 }, version: 11 });
        sessionToggle.focus();
        tiles.teams({ teams: [], sessionTasks: { items: [task('1', 'in_progress')], allDone: false, total: 1 }, version: 12 });
        eq(document.activeElement === sessionToggle, true, 'Knopf bleibt sichtbar: Fokus bleibt');
        terminal.focus();
        tiles.teams({ teams: [], sessionTasks: null, version: 13 });
        eq(document.activeElement === terminal, true, 'Knopf ohne Fokus: kein Fokuswechsel');
        """);

    [Fact]
    public void Version_0_angenommen_und_nicht_zweimal() => Check("""
        // H1/L-C13: Der Handschlag schickt team mit Version 0; Anfangswert der Seite −1.
        const block = one(panel, 'task-block--session');
        tiles.teams({ teams: [], sessionTasks: { items: [task('1', 'pending')], allDone: false, total: 1 }, version: 0 });
        eq([block.hidden, one(panel, 'sidebar__empty').hidden], [false, false], 'Version 0 angenommen, Leersatz bleibt');
        tiles.teams({ teams: [], sessionTasks: null, version: 0 });
        eq(block.hidden, false, 'nochmals Version 0 verworfen');
        tiles.teams({ teams: [], sessionTasks: null });
        eq(block.hidden, false, 'ohne Version verworfen');
        tiles.teams({ teams: [], sessionTasks: null, version: 1 });
        eq(block.hidden, true, 'Version 1 angenommen');
        """);

    [Fact]
    public void Rahmen_nur_aus_dem_Team_ohne_Mitglieds_Kachel() => Check("""
        // Stufen-Review B, Punkt 3 (L-C12, P-C1): ein Team mit Aufgaben, aber noch ohne Kachel – auch vor dem ersten agents.
        tiles.teams(teamMsg(list5(), 1, null, []));
        const frame = frameOf('t:' + K);
        eq([group('running').contains(frame), one(frame, 'team-frame__name').textContent, plainWords(one(frame, 'team-frame__counter').textContent),
          byClass(frame, 'tile').length, one(panel, 'sidebar__empty').hidden], [true, 'Team', '2/5 erledigt', 0, true],
          'Kopf „Team“, ohne Kachel, unter „Läuft“');
        eq([one(frame, 'task-progress').hidden, one(frame, 'task-block').hidden, plainWords(one(frame, 'task-block__toggle').textContent)],
          [false, false, 'Aufgaben · 2 offen · 1 in Arbeit · 2 erledigt'], 'Fortschritt und Aufgabenblock');
        tiles.update(snap([tm('t1', 'idle', { started: T(10, 0, 1) })]));
        eq([frameOf('t:' + K) === frame, group('idle').contains(frame), memberKeys(frame), one(frame, 'team-frame__name').textContent],
          [true, true, ['a:t1'], 'Team · 1 Mitglied'], 'mit der Kachel des Mitglieds gilt der normale Rang');
        """);

    [Fact]
    public void Zeile_nach_Nachricht_und_Runde_auf_der_Kachel() => Check("""
        // N4, H13: „↪ Nachricht angekommen ‹hh:mm›“ mit dem Zeichen ↪ statt ▸; Runde ab 2 nur bei Subagenten.
        tiles.update(snap([a('s1', 'running', { recent: ['Read a.md', ARRIVED_PREFIX + 'Nachricht angekommen 10:15'], round: 2 }),
          tm('t1', 'running', { started: T(10, 0, 1), round: 5, recent: [ARRIVED_PREFIX + 'Nachricht angekommen 10:16'] })]));
        tiles.teams(teamMsg(null));
        const lines = byClass(tileOf('a:s1'), 'tile__line');
        const last = lines[lines.length - 1];
        eq([lines.map(l => plainWords(l.textContent)), one(last, 'tile__mark').textContent !== one(lines[0], 'tile__mark').textContent, one(last, 'tile__mark').attrs['aria-hidden']],
          [['Read a.md', 'Nachricht angekommen 10:15'], true, 'true'], 'eigenes Zeichen für die Nachricht, Text ohne Präfix');
        const st = n => [one(n, 'tile__state'), one(n, 'tile__time')].map(p => p.textContent).join(' · '); // Wort und Zeit als getrennte Teile gelesen
        eq(st(tileOf('a:s1')), 'läuft · Runde 2 · 5:00', 'Runde ab 2 bei Subagenten');
        eq([st(tileOf('a:t1')), byClass(tileOf('a:t1'), 'tile__line').map(l => plainWords(l.textContent))],
          ['läuft · 4:59', ['Nachricht angekommen 10:16']], 'Teammate ohne Runde (N4)');
        """);

    [Fact]
    public void Laufzeit_im_Takt_auch_für_Mitglieder() => Check("""
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', 'done', { started: T(10, 0, 3), finished: T(10, 1, 0) })]));
        tiles.teams(teamMsg(null));
        const st = n => [one(n, 'tile__state'), one(n, 'tile__time')].map(p => p.textContent).join(' · '); // Teile getrennt gelesen
        const status = one(tileOf('a:t1'), 'tile__status');
        eq(st(status), 'läuft · 4:59', 'vor dem Takt');
        advance(1000);
        eq([st(status), one(tileOf('a:t1'), 'tile__status') === status, st(one(tileOf('a:t2'), 'tile__status'))],
          ['läuft · 5:00', true, 'fertig · 0:57'], 'der Takt zählt weiter, ohne neu zu bauen');
        """);

    [Fact]
    public void Druck_auf_Zeilen_und_Balken_nimmt_dem_Terminal_den_Fokus_nicht() => Check("""
        // Aufgabenzeilen sind Text (div); ein Mausdruck darauf oder auf den Balken bewegt den Fokus nicht (im Browser fiele er
        // sonst aus dem Terminal auf body). Knöpfe lässt der Empfänger in Ruhe: Pfeile und 📌 hält pointer-focus.js, die
        // Mitglieds-Kachel nimmt den Fokus (take).
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) })]));
        tiles.teams(teamMsg(list5(), 1, { items: [task('9', 'pending')], allDone: false, total: 1 }));
        const frame = frameOf('t:' + K);
        one(frame, 'task-block__toggle').fire('click');
        const down = (root, target) => root.fire('mousedown', { target }).prevented;
        eq([down(frame, one(frame, 'task-row')), down(frame, one(frame, 'task-row__text')), down(frame, one(frame, 'task-progress')),
          down(frame, one(tileOf('a:t1'), 'tile__main')), down(frame, one(frame, 'team-frame__name'))],
          [true, true, true, false, false], 'Druck auf Zeile und Balken: kein Fokuswechsel; Knöpfe wie üblich');
        const session = one(panel, 'task-block--session');
        one(session, 'task-block__toggle').fire('click');
        eq([down(session, one(session, 'task-row')), down(session, one(session, 'task-block__toggle'))], [true, false], 'auch im Block der Sitzung');
        eq([document.activeElement === terminal, sent], [true, []], 'kein Fokuswechsel, nichts an den Host');
        """);


    private const string IdleTeam = """
        const three = [member('t1', 'blue', T(10, 0, 1)), member('t2', 'green', T(10, 0, 3)), member('t3', 'red', T(10, 0, 5))];
        const crew = (s1, s2, s3, v) => [tm('t1', s1, { started: T(10, 0, 1), version: v }),
          tm('t2', s2, { started: T(10, 0, 3), version: v }), tm('t3', s3, { started: T(10, 0, 5), version: v })];
        const idleLines = frame => byClass(frame, 'tile-more--idle');
        // Wort und, zugeklappt, die Namen in Klammern (die Namen stehen im eigenen Teil .tile-more__names, nur zugeklappt).
        const idleText = frame => {
          const line = idleLines(frame)[0];
          const names = one(line, 'tile-more__names');
          const shown = names.hidden !== true && names.textContent !== '';
          return one(line, 'tile-more__text').textContent + (shown ? ` (${names.textContent})` : '');
        };

        """;

    [Fact]
    public void Untätige_Mitglieder_einklappen_und_aufklappen() => Check(IdleTeam + """
        // U2–U4, U6, U8, U9: Nach der Frist (30 s, strikt) klappen untätige Mitglieder zur Zeile „n untätig“ direkt
        // nach den Mitgliedern ein – vom Takt, ohne neue Nachricht; Klick oder Eingabetaste klappt auf und wieder ein; die
        // Auswahl (setSelected nach onOpen, Ruling P-2) klappt nie ein; der Kopf zählt alle; kein Fokuswechsel, nichts an
        // den Host.
        tiles.update(snap(crew('running', 'idle', 'idle', 1)));
        tiles.teams(teamMsg(null, 1, null, three));
        const frame = frameOf('t:' + K);
        const line = () => idleLines(frame)[0];
        eq([memberKeys(frame), line()], [['a:t1', 'a:t2', 'a:t3'], undefined], 'vor der Frist: alle sichtbar, keine Zeile');
        one(tileOf('a:t2'), 'tile__main').fire('click');
        tiles.setSelected('t2'); // die Seite markiert nach onOpen die gewählte Kachel (Ruling P-2)
        advance(30000);
        eq([memberKeys(frame), line()], [['a:t1', 'a:t2', 'a:t3'], undefined], 'genau 30 s: noch sichtbar (strikt)');
        advance(1000);
        eq([opened, memberKeys(frame), idleText(frame)], [['t2'], ['a:t1', 'a:t2'], '1 untätig (t3)'],
          'nach 31 s klappt der Takt ein; die Auswahl bleibt stehen');
        tiles.setSelected(null);
        eq([memberKeys(frame), idleText(frame)], [['a:t1'], '2 untätig (t2, t3)'], 'ohne Auswahl klappt auch t2 ein');
        tiles.update(snap(crew('running', 'idle', 'idle', 2)));
        const members = one(frame, 'team-frame__members');
        const symbol = one(line(), 'tile-more__symbol');
        eq([memberKeys(frame), line().tagName, line().attrs.type, line().className, line().attrs['aria-expanded'], line().dataset.pointerFocus],
          [['a:t1'], 'BUTTON', 'button', 'tile-more tile-more--idle', 'false', undefined], 'update: bleibt eingeklappt; Knopf ohne take');
        eq([symbol.textContent, symbol.attrs['aria-hidden'], symbol.className, idleText(frame)],
          [ICONS.idle, 'true', 'tile-more__symbol state-idle', '2 untätig (t2, t3)'], 'Symbol aria-hidden in state-idle, Zustand als Text');
        // UX Teil 2, Task 6 (P-9): Wort „2 untätig“ und Namen in eigenen Teilen, nur zugeklappt; Pfeil nach rechts, aufgeklappt nach unten.
        const arrowOf = () => one(one(line(), 'tile-more__arrow'), 'wb-icon').textContent;
        eq([one(line(), 'tile-more__text').textContent, one(line(), 'tile-more__names').textContent, one(line(), 'tile-more__names').hidden, arrowOf()],
          ['2 untätig', 't2, t3', false, ICONS.chevronRight], 'Wort und Namen getrennt, Pfeil nach rechts');
        eq([frame.childNodes.indexOf(line()), byClass(frame, 'tile-more').length], [frame.childNodes.indexOf(members) + 1, 1],
          'direkt nach den Mitgliedern, genau eine Zeile');
        eq([group('running').contains(frame), one(frame, 'team-frame__name').textContent], [true, 'Team · 3 Mitglieder'],
          'Rahmen bleibt in „Läuft“, der Kopf zählt alle (U6)');
        line().fire('click');
        eq([memberKeys(frame), idleText(frame), line().attrs['aria-expanded']], [['a:t1', 'a:t2', 'a:t3'], '2 untätig', 'true'],
          'Klick klappt auf: alle an ihrem Platz');
        eq([one(line(), 'tile-more__names').hidden, one(line(), 'tile-more__names').textContent, arrowOf()], [true, '', ICONS.chevronDown],
          'aufgeklappt: keine Namen, Pfeil nach unten');
        const held = line().fire('keydown', { key: 'Enter', repeat: true });
        eq([memberKeys(frame).length, held.prevented], [3, true], 'gehaltene Eingabetaste wirkt nicht');
        const enter = line().fire('keydown', { key: 'Enter' });
        eq([memberKeys(frame), idleText(frame), line().attrs['aria-expanded'], enter.prevented], [['a:t1'], '2 untätig (t2, t3)', 'false', true],
          'Eingabetaste (erstes keydown) klappt wieder ein');
        line().fire('click');
        tiles.update(snap(crew('running', 'idle', 'idle', 3)));
        advance(5000);
        eq([memberKeys(frame), line().attrs['aria-expanded']], [['a:t1', 'a:t2', 'a:t3'], 'true'], 'aufgeklappt bleibt über update und Takt');
        line().fire('click');
        eq(memberKeys(frame), ['a:t1'], 'zweiter Klick klappt ein');
        eq([document.activeElement === terminal, sent], [true, []], 'kein Fokuswechsel, nichts an den Host');
        """);

    [Fact]
    public void Untätige_Mitglieder_Frist_beginnt_neu() => Check(IdleTeam + """
        // U2, U5: Die Frist zählt ab dem ersten Sehen von „untätig“; jeder andere Zustand (läuft, wartet) löscht den Beginn,
        // das nächste „untätig“ beginnt neu. agents.collapseDoneSeconds = 0: nie einklappen.
        const two = (s2, v) => [tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', s2, { started: T(10, 0, 3), version: v })];
        tiles.update(snap(two('idle', 1)));
        tiles.teams(teamMsg(null));
        const frame = frameOf('t:' + K);
        advance(20000);
        tiles.update(snap(two('running', 2)));
        advance(5000);
        tiles.update(snap(two('idle', 3)));
        advance(15000);
        eq([memberKeys(frame), idleLines(frame).length], [['a:t1', 'a:t2'], 0], 't0 + 40 s: erst 15 s untätig, sichtbar');
        advance(15000);
        eq(memberKeys(frame), ['a:t1', 'a:t2'], 't0 + 55 s: genau 30 s, noch sichtbar');
        advance(1000);
        eq([memberKeys(frame), idleText(frame)], [['a:t1'], '1 untätig (t2)'], 't0 + 56 s: eingeklappt');
        tiles.update(snap(two('waiting', 4)));
        eq([memberKeys(frame), idleLines(frame).length], [['a:t1', 'a:t2'], 0], 'wartet auf eine Freigabe: sofort wieder da');
        tiles.update(snap(two('idle', 5)));
        advance(30000);
        eq(memberKeys(frame), ['a:t1', 'a:t2'], 'die Frist beginnt beim nächsten „untätig“ neu');
        advance(1000);
        eq(memberKeys(frame), ['a:t1'], 'danach wieder eingeklappt');
        tiles.applyConfig({ collapseDoneSeconds: 0 });
        eq([memberKeys(frame), idleLines(frame).length], [['a:t1', 'a:t2'], 0], '0 = nie einklappen');
        advance(60000);
        eq(memberKeys(frame), ['a:t1', 'a:t2'], 'auch nach einer Minute nicht');
        """);

    [Fact]
    public void Untätige_Mitglieder_eingefroren() => Check(IdleTeam + """
        // U4, U5: Unter der Maus klappt nichts neu ein (eine sichtbare untätige Kachel bleibt, auch nach der Frist, weder
        // Takt noch update klappen sie ein); wer tätig wird, erscheint sofort; beim Verlassen klappt ein, was fällig ist.
        tiles.update(snap(crew('running', 'running', 'idle', 1)));
        tiles.teams(teamMsg(null, 1, null, three));
        const frame = frameOf('t:' + K);
        advance(31000);
        tiles.update(snap(crew('running', 'idle', 'idle', 2))); // t2 ab hier untätig
        eq([memberKeys(frame), idleText(frame)], [['a:t1', 'a:t2'], '1 untätig (t3)'], 't3 eingeklappt, t2 eben untätig');
        panel.fire('pointerenter');
        advance(31000);
        eq([memberKeys(frame), idleText(frame)], [['a:t1', 'a:t2'], '1 untätig (t3)'], 'Maus darüber: der Takt klappt t2 nicht ein');
        tiles.update(snap(crew('running', 'idle', 'idle', 3)));
        eq(memberKeys(frame), ['a:t1', 'a:t2'], 'update auch nicht');
        tiles.update(snap(crew('running', 'idle', 'running', 4)));
        eq([memberKeys(frame), idleLines(frame).length], [['a:t1', 'a:t2', 'a:t3'], 0], 't3 läuft: erscheint sofort, auch unter der Maus');
        panel.fire('pointerleave');
        eq([memberKeys(frame), idleText(frame)], [['a:t1', 'a:t3'], '1 untätig (t2)'], 'nach dem Verlassen klappt t2 ein');
        """);

    [Fact]
    public void Untätig_Knopf_verschwindet_mit_dem_Fokus() => Check(IdleTeam + """
        // U9 wie 7A-1: Verschwindet die fokussierte Zeile „n untätig“ (der letzte Untätige wird tätig, der Rahmen klappt
        // zu), geht der Fokus auf den Pfeil des Rahmens – nie body, nie das Terminal. Solange sie bleibt, bleibt der Fokus;
        // ohne Fokus auf der Zeile bewegt sich nichts.
        const away = () => [document.activeElement === document.body, document.activeElement === terminal];
        tiles.update(snap(crew('running', 'idle', 'idle', 1)));
        tiles.teams(teamMsg(null, 1, null, three));
        const frame = frameOf('t:' + K);
        const arrow = one(frame, 'team-frame__toggle');
        advance(31000);
        const line = idleLines(frame)[0];
        line.focus();
        tiles.update(snap(crew('running', 'idle', 'running', 2)));
        eq([idleLines(frame)[0] === line, idleText(frame), document.activeElement === line], [true, '1 untätig (t2)', true],
          'Zeile bleibt (einer weniger): Fokus bleibt');
        tiles.update(snap(crew('running', 'running', 'running', 3)));
        eq([idleLines(frame).length, document.activeElement === arrow, ...away()], [0, true, false, false],
          'der letzte Untätige läuft: Zeile weg, Fokus auf den Pfeil des Rahmens');
        tiles.update(snap(crew('running', 'idle', 'running', 4)));
        advance(31000);
        eq([idleLines(frame)[0] === line, memberKeys(frame)], [true, ['a:t1', 'a:t3']], 'wieder eingeklappt: dieselbe Zeile');
        line.focus();
        arrow.fire('click'); // Maus auf dem Pfeil (nimmt den Fokus nicht): Rahmen zu, die Zeile verschwindet
        eq([idleLines(frame).length, document.activeElement === arrow, ...away()], [0, true, false, false],
          'Rahmen zugeklappt: Fokus auf den Pfeil');
        arrow.fire('click');
        eq([memberKeys(frame), idleLines(frame)[0] === line], [['a:t1', 'a:t3'], true], 'aufgeklappt: Zeile wieder da');
        terminal.focus();
        tiles.update(snap(crew('running', 'running', 'running', 5)));
        eq([idleLines(frame).length, document.activeElement === terminal], [0, true], 'Zeile ohne Fokus: kein Fokuswechsel');
        """);

    [Fact]
    public void Aufgeklappte_Zeile_bleibt_unter_der_Maus() => Check(IdleTeam + """
        // Review Task 3, W1 (U3, U4): Mit der Maus über der Schublade aufgeklappt bleibt „n untätig einklappen“ stehen,
        // auch wenn neue Daten, der Takt oder setSelected eingefroren zeichnen; der zweite Klick klappt ein.
        tiles.update(snap(crew('running', 'idle', 'idle', 1)));
        tiles.teams(teamMsg(null, 1, null, three));
        const frame = frameOf('t:' + K);
        const line = () => idleLines(frame)[0];
        const all = ['a:t1', 'a:t2', 'a:t3'];
        advance(31000);
        panel.fire('pointerenter');
        line().fire('click');
        eq([memberKeys(frame), idleText(frame), line().attrs['aria-expanded']], [all, '2 untätig', 'true'],
          'unter der Maus aufgeklappt');
        tiles.update(snap(crew('running', 'idle', 'idle', 2)));
        advance(2000);
        tiles.setSelected(null);
        eq([idleLines(frame).length, idleText(frame), line().attrs['aria-expanded'], memberKeys(frame)],
          [1, '2 untätig', 'true', all], 'update, Takt und setSelected unter der Maus: die Zeile bleibt');
        line().focus();
        tiles.update(snap(crew('running', 'idle', 'idle', 3)));
        eq([document.activeElement === line(), idleText(frame)], [true, '2 untätig'], 'mit der Tastatur: der Fokus bleibt auf der Zeile');
        line().fire('click');
        eq([memberKeys(frame), idleText(frame), line().attrs['aria-expanded']], [['a:t1'], '2 untätig (t2, t3)', 'false'],
          'zweiter Klick klappt ein, auch unter der Maus');
        tiles.update(snap(crew('running', 'idle', 'idle', 4)));
        panel.fire('pointerleave');
        eq([memberKeys(frame), idleText(frame), document.activeElement === line()], [['a:t1'], '2 untätig (t2, t3)', true],
          'bleibt eingeklappt, auch nach dem Verlassen');
        """);

    [Fact]
    public void Fokussiertes_Mitglied_klappt_nicht_ein() => Check(IdleTeam + """
        // Review Task 3, K2 (Ruling R3-2): Ein Mitglied, in dessen Kachel der Fokus liegt, klappt nicht ein, solange es ihn
        // hat; danach klappt es mit dem nächsten Takt ein. Aufgeklappt zählt die Zeile trotzdem alle Untätigen.
        tiles.update(snap(crew('running', 'idle', 'idle', 1)));
        tiles.teams(teamMsg(null, 1, null, three));
        const frame = frameOf('t:' + K);
        const main2 = one(tileOf('a:t2'), 'tile__main');
        main2.focus(); // mit Tab hingesprungen, nicht geöffnet
        advance(31000);
        eq([memberKeys(frame), idleText(frame), document.activeElement === main2], [['a:t1', 'a:t2'], '1 untätig (t3)', true],
          'Frist abgelaufen: das fokussierte Mitglied bleibt stehen');
        tiles.update(snap(crew('running', 'idle', 'idle', 2)));
        eq([memberKeys(frame), document.activeElement === main2], [['a:t1', 'a:t2'], true], 'auch nach update');
        idleLines(frame)[0].fire('click');
        eq([memberKeys(frame), idleText(frame)], [['a:t1', 'a:t2', 'a:t3'], '2 untätig'], 'aufgeklappt: Zahl ohne Abzug');
        idleLines(frame)[0].fire('click');
        eq([memberKeys(frame), idleText(frame), document.activeElement === main2], [['a:t1', 'a:t2'], '1 untätig (t3)', true],
          'wieder eingeklappt: das fokussierte bleibt');
        terminal.focus();
        advance(1000);
        eq([memberKeys(frame), idleText(frame)], [['a:t1'], '2 untätig (t2, t3)'], 'Fokus weg: klappt mit dem nächsten Takt ein');
        """);

    [Fact]
    public void Mehr_als_drei_Untätige_mit_Auslassung() => Check(IdleTeam + """
        // Review Task 3, K4 (U3): höchstens drei Namen in Eintrittsfolge, dahinter „ …“.
        const five = [...three, member('t4', 'blue', T(10, 0, 7)), member('t5', 'green', T(10, 0, 9))];
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }),
          ...['t2', 't3', 't4', 't5'].map((id, i) => tm(id, 'idle', { started: T(10, 0, 3 + 2 * i) }))]));
        tiles.teams(teamMsg(null, 1, null, five));
        const frame = frameOf('t:' + K);
        advance(31000);
        eq([memberKeys(frame), idleText(frame), one(frame, 'team-frame__name').textContent],
          [['a:t1'], '4 untätig (t2, t3, t4 …)', 'Team · 5 Mitglieder'], 'vier eingeklappt, drei Namen und „…“');
        idleLines(frame)[0].fire('click');
        eq([memberKeys(frame).length, idleText(frame)], [5, '4 untätig'], 'aufgeklappt ohne Namen');
        """);

    [Fact]
    public void Rahmen_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-tiles.js", "agent-tile-view.js", "agent-states.js", "icons.js").Check(FakeDom + """
        tiles.update(snap([tm('t1', 'running', { started: T(10, 0, 1) }), tm('t2', 'waiting', { started: T(10, 0, 3), color: 'green' })]));
        tiles.teams(teamMsg(list5()));
        const frame = one(panel, 'team-frame');
        eq([one(frame, 'team-frame__name').textContent, plainWords(one(frame, 'team-frame__counter').textContent)], ['Team · 2 members', '2/5 done'], 'Kopf');
        const bar = one(frame, 'task-progress');
        eq([bar.attrs['aria-label'], bar.attrs['aria-valuetext']], ['Task progress', '2 of 5 done, 1 in progress'], 'Fortschritt');
        const members = one(frame, 'team-frame__members');
        eq(members.attrs['aria-label'], 'Members', 'Mitglieder');
        const texts = [one(frame, 'team-frame__name').textContent, one(frame, 'team-frame__counter').textContent, bar.attrs['aria-label'],
          bar.attrs['aria-valuetext'], members.attrs['aria-label']];
        eq(texts.every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
