// AgentWindowViewTests.cs – Tests für agent-window-view.js
// Zweck: prüft die DOM-Schicht der Rahmen ohne Fenster mit dem gemeinsamen Schein-DOM (AgentWindowDom): Leertext,
//        Rahmenfolge mit Köpfen und Zählern, Familien mit kompakten, eingerückten Nachkommen, Gates im Laufrahmen nach
//        den Regeln des Workflow-Fensters (die Fälle aus WorkflowViewTests leben hier weiter, an Kacheln angepasst),
//        Haltepunkte (Rahmenkopf, Kachel, „n fertig“, Laufzeile, Gate-Kopf) mit rollendem tabindex, Wahl per Klick,
//        Abgleich ohne unnötiges Schreiben, Umhängen mit Fokus, Meldung der Maus, Mindestgröße und Spalten des Rasters,
//        Bildlauf-Anker unter der Maus, Takt der Laufzeiten. Die Rahmen baut buildFrames (agent-window-groups.js)
//        wie in der Seite; die Bedienung (onToggle…) führt eine kleine Nachbildung der Seite (ui, draw).
//        Ansicht „Liste“ (eine Zeile je Agent mit Spalten, Nachkommen eingerückt, Fertige ausgeschrieben)
//        und „gestartet von ‹Kennung›“ an der Kachel einer Wurzel mit unbekanntem Aufrufer.
//        Reihen einer Familie (grid-row: span k) in jedem
//        Raster, gehalten unter der Maus, ohne Reihen in der Liste (und ohne Merker für die Maus), im verborgenen Raster
//        und ohne Layout-Box (offsetParent null) nicht gemessen, die Reihen bleiben; fakeCompactHeight im Schein-DOM.
//        scrollToFrame, revealStop und focusStop(…, nearest) rollen nur die Spalte
//        (left.scrollTop, begrenzt), nie das Dokument und ohne scrollIntoView.
//        Rahmen „Hintergrund“.
//        Zeile „n untätig“ als Haltepunkt u:‹Rahmen›
//        der Art idle (Symbol aria-hidden in state-idle, Text, aria-expanded), Platz vor „n fertig“ (im Körper der
//        Hauptsitzung bzw. nach den Mitgliedern des Team-Rahmens), Aufklappen über onToggleIdle; verschwindet die Zeile
//        mit dem Fokus, geht er auf den Kopf des Rahmens. Die Nachbildung der Seite hält ui.idleExpanded und ui.idleSince.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentWindowViewTests
{
    private const string Setup = """
        const left = node('div', 'aw-left', 'aw-left');
        left.clientWidth = 1100;
        const empty = node('p', 'aw-empty', 'aw-empty');
        empty.append('Noch keine Agenten in dieser Sitzung. Neue Agenten erscheinen hier, sobald sie starten.');
        empty.hidden = true;
        const framesEl = node('div', 'aw-frames', 'aw-frames');
        left.append(empty, framesEl);
        const outside = node('section', 'aw-detail');                // die Detailansicht rechts
        document.body.append(left, outside);
        document.activeElement = outside;
        const calls = { select: [], frame: [], done: [], idle: [], gate: [], hover: [] };
        const ui = { view: 'tiles', selectedId: null, frameChoices: new Map(), doneExpanded: new Set(), gateChoices: {},
          hoverFrame: null, hoverSince: null, finalSince: new Map(), collapseDoneMs: 30000, idleExpanded: new Set(), idleSince: new Map() };
        let state = { agents: [], workflows: [], teams: null };
        let tileMin = { width: 340, height: 200 };
        function draw(agents = state.agents, workflows = state.workflows, teams = state.teams) {
          state = { agents, workflows, teams };
          const byId = new Map(agents.map(a => [a.id, a]));
          view.render(buildFrames(snap(agents, workflows), teams, ui, clock), byId,
            { view: ui.view, selectedId: ui.selectedId, nowMs: clock, tileMin });
        }
        const view = createAgentWindowView({ left, frames: framesEl, empty }, {
          onSelect: id => { calls.select.push(id); ui.selectedId = id; draw(); },
          onToggleFrame: (key, open) => { calls.frame.push([key, open]); ui.frameChoices.set(key, open); draw(); },
          onToggleDone: (key, open) => {
            calls.done.push([key, open]);
            if (open) ui.doneExpanded.add(key); else ui.doneExpanded.delete(key);
            draw();
          },
          onToggleIdle: (key, open) => {
            calls.idle.push([key, open]);
            if (open) ui.idleExpanded.add(key); else ui.idleExpanded.delete(key);
            draw();
          },
          onToggleGate: (runKey, gateKey, open) => { calls.gate.push([runKey, gateKey, open]); (ui.gateChoices[runKey] ??= {})[gateKey] = open; draw(); },
          onHover: key => { calls.hover.push(key); },
        });
        const stopEl = key => walk(left, n => n.dataset.stop === key)[0] ?? null;
        const frameEl = key => walk(left, n => n.dataset.frame === key)[0] ?? null;
        const tileOf = id => walk(left, n => n.dataset.key === 'a:' + id)[0] ?? null;
        const stopKeys = () => view.stops().map(s => s.key);
        const frameKeys = () => framesEl.childNodes.filter(n => n.nodeType === 1).map(n => n.dataset.frame);
        const tabbable = () => walk(left, n => n.attrs.tabindex === '0' && 'stop' in n.dataset).map(n => n.dataset.stop);
        const gateEl = (key, frame = 'run:w1') => walk(frameEl(frame), n => n.tagName === 'SECTION' && n.dataset.key === key)[0] ?? null;
        const tilesIn = root => walk(root, n => 'key' in n.dataset && n.dataset.key.startsWith('a:')).map(n => n.dataset.key.slice(2));
        // Reihen einer Familie (Entwurf 3a, 13): Zelle der Wurzel und ihr grid-row (null = eine Reihe).
        const cellOf = id => walk(left, n => n.dataset.root === id)[0] ?? null;
        const span = id => cellOf(id)?.style.props['grid-row'] ?? null;
        // Kette f1 → f2 → … mit n Nachkommen bzw. n Kinder direkt unter root (Startzeiten ab from).
        const chain = n => [agent('f1'), ...Array.from({ length: n }, (_, i) => sub(`f${i + 2}`, i === 0 ? 'f1' : `f${i + 1}`, { started: i + 1 }))];
        const kids = (root, n, from = 1) => Array.from({ length: n }, (_, i) => sub(`${root}k${i + from}`, root, { started: i + from }));

        // Lauf wie im Workflow-Fenster (WorkflowViewTests): vier Gates, „Ohne Gate“ zuletzt.
        const A = {
          a1: wa('a1', { name: 'Sammler 1', state: 'done', started: 0, finished: 30, lastText: 'Ergebnis eins\nmehr' }),
          a2: wa('a2', { name: 'Sammler 2', state: 'done', started: 1, finished: 40, lastText: 'Ergebnis zwei' }),
          b1: wa('b1', { name: '<b>Prüfer</b>', state: 'running', started: 41, recent: ['Read a.txt', 'Bash ls'] }),
          b2: wa('b2', { name: 'Prüfer 2', state: 'waiting', started: 42, attention: { kind: 'permission', tool: 'Bash', summary: 'git push' } }),
          b3: wa('b3', { name: 'Prüfer 3', state: 'done', started: 43, finished: 50, lastText: 'ok' }),
          c1: wa('c1', { name: 'Extra', state: 'error', started: 44, finished: 45, lastText: 'kaputt' }),
        };
        const gates = () => [
          gate({ index: 0, title: 'Sammeln', state: 'done', total: 2, done: 2, agentIds: ['a2', 'a1'] }),
          gate({ index: 1, title: 'Prüfen', detail: 'Alles prüfen', state: 'running', total: 3, done: 1, agentIds: ['b3', 'b1', 'b2'] }),
          gate({ index: 2, title: 'Bericht', state: 'pending', total: 0 }),
          gate({ index: -1, title: 'Ohne Gate', state: 'done', total: 1, done: 0, agentIds: ['c1'] }),
        ];
        const all = (extra = {}) => Object.values({ ...A, ...extra });
        const run = (gs = gates(), f = {}) => [runOf(gs, { agentCount: 6, doneCount: 3, ...f })];

        """;

    private static void Check(string body) =>
        JsModule.Load("agent-window-view.js", "agent-window-groups.js", "agent-states.js", "icons.js").Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + body);

    [Fact]
    public void Leertext_ohne_Agenten() => Check("""
        draw([]);
        eq([empty.hidden, frameKeys(), stopKeys()], [false, [], []], 'ohne Agenten: Leertext, keine Rahmen, keine Haltepunkte');
        eq(empty.textContent, 'Noch keine Agenten in dieser Sitzung. Neue Agenten erscheinen hier, sobald sie starten.', 'Text der Vorlage bleibt');
        draw([agent('a')]);
        eq([empty.hidden, frameKeys()], [true, ['main']], 'mit Agent: Rahmen statt Leertext');
        draw([]);
        eq([empty.hidden, frameKeys(), tileOf('a')], [false, [], null], 'Agent weg: Rahmen und Kachel weg');
        """);

    [Fact]
    public void Zähler_Chips_im_Kopf() => Check("""
        // UX Teil 3, Task 4 (R0-2): nur wartet, läuft, untätig, Fehler mit Zahl > 0, Symbol + Zahl + Wort, nie drehend.
        const node1 = node('span', 'aw-counts', 'aw-head__counts');
        const chips = () => byClass(node1, 'aw-chip');
        drawHeadChips(node1, [{ state: 'waiting', count: 1 }, { state: 'running', count: 12 }, { state: 'idle', count: 2 },
          { state: 'done', count: 5 }, { state: 'error', count: 1 }]);
        eq(chips().map(n => n.className), ['wb-chip wb-chip--state aw-chip state-waiting', 'wb-chip wb-chip--state aw-chip state-running',
          'wb-chip wb-chip--state aw-chip state-idle', 'wb-chip wb-chip--state aw-chip state-error'], 'vier Chips, kein „fertig“');
        eq(chips().map(n => one(n, 'wb-icon').textContent), [ICONS.waiting, ICONS.running, ICONS.idle, ICONS.error], 'Symbole aus ICONS');
        eq(chips().map(n => one(n, 'wb-icon').className.includes('wb-icon--small')), [true, true, true, true], 'klein');
        eq(chips().map(n => n.className.includes('wb-icon--spin') || one(n, 'wb-icon').className.includes('wb-icon--spin')), [false, false, false, false], 'nie drehend');
        eq(chips().map(n => text(n, 'aw-chip__count')), ['1', '12', '2', '1'], 'Zahlen');
        eq(chips().map(n => text(n, 'aw-chip__word')), ['wartet', 'laufen', 'untätig', 'Fehler'], 'Wörter');
        eq(chips().map(n => n.attrs.title), ['1 wartet', '12 laufen', '2 untätig', '1 Fehler'], 'title = countText');
        eq(chips().map(n => n.dataset.state), ['waiting', 'running', 'idle', 'error'], 'data-state');
        eq(plainWords(node1.textContent), '1 wartet 12 laufen 2 untätig 1 Fehler', 'Wörter');
        const before = chips();
        drawHeadChips(node1, [{ state: 'waiting', count: 1 }, { state: 'running', count: 12 }, { state: 'idle', count: 2 },
          { state: 'done', count: 6 }, { state: 'error', count: 1 }]);
        eq(chips().every((n, i) => n === before[i]), true, 'gleiche Zahlen: dieselben Knoten');
        drawHeadChips(node1, []);
        eq(node1.childNodes.length, 0, 'ohne Zähler keine Kinder');
        drawHeadChips(node1, [{ state: 'done', count: 5 }, { state: 'stopped', count: 1 }, { state: 'ended', count: 1 }]);
        eq(chips().length, 0, 'fertig, gestoppt, beendet: keine Chips');
        drawHeadChips(node1, [{ state: 'error', count: 3 }]);
        eq([chips().map(n => n.attrs.title), chips().some(n => one(n, 'wb-icon').className.includes('wb-icon--spin'))], [['3 Fehler'], false], 'Fehler ohne Drehen');
        """);

    [Fact]
    public void Rahmen_in_Folge_mit_Kopf_und_Zählern() => Check("""
        const list = [agent('a1', { started: 0 }), agent('b1', { started: 5, state: 'done', finished: 590 }),
          tm('t1', { started: 10, color: null }), tm('t2', { started: 20, state: 'waiting', attention: { kind: 'question', summary: 'Weiter?' } }),
          wa('w', { started: 30 })];
        const teams = { teams: [team({ members: [{ name: 't1', color: 'green', joined: iso(10) }, { name: 't2', color: 'blue', joined: iso(20) }] })],
          sessionTasks: null, version: 1 };
        draw(list, [runOf([gate({ index: 0, title: 'Sammeln', agentIds: ['w'] })], { started: 25 })], teams);
        eq(frameKeys(), ['main', `team:${K}`, 'run:w1'], 'Folge: Hauptsitzung, Team, Lauf');
        eq(frameKeys().map(k => frameEl(k).attrs.role), ['listitem', 'listitem', 'listitem'], 'Rahmen sind Listeneinträge');

        const main = frameEl('main');
        eq([text(main, 'aw-frame__title'), plainWords(text(main, 'aw-frame__counts'))], ['Hauptsitzung hat gestartet', '1 läuft · 1 fertig'], 'Kopf der Hauptsitzung');
        eq(byClass(one(main, 'aw-frame__counts'), 'aw-count').map(n => n.className), ['aw-count state-running', 'aw-count state-done'], 'Farbe je Zustand');
        eq(byClass(main, 'aw-count').map(n => n.childNodes[0].attrs['aria-hidden']), ['true', 'true'], 'Symbole aria-hidden');
        eq(byClass(main, 'aw-count').map(n => one(n, 'wb-icon').textContent), [ICONS[stateView('running').icon], ICONS[stateView('done').icon]], 'Symbole aus ICONS');
        const toggle = stopEl('f:main');
        eq([toggle.tagName, toggle.attrs.type, toggle.attrs['aria-expanded'], text(toggle, 'aw-frame__arrow') === ICONS.chevronDown],
          ['BUTTON', 'button', 'true', true], 'Kopf ist ein Knopf');
        eq(tilesIn(main), ['a1', 'b1'], 'Kacheln der Hauptsitzung nach Start');

        const tf = frameEl(`team:${K}`);
        eq([text(tf, 'team-frame__name'), one(tf, 'team-frame__toggle').attrs.title, plainWords(text(tf, 'aw-frame__counts'))],
          ['Team · 2 Mitglieder', 'session-2ccd1790', '1 wartet · 1 läuft'], 'Team-Rahmen mit Kopf und Zählern');
        eq([stopEl(`f:team:${K}`) === one(tf, 'team-frame__toggle'), tilesIn(tf)], [true, ['t1', 't2']], 'Pfeil ist der Haltepunkt, Mitglieder in Eintrittsfolge');
        eq([tileOf('t1').style.props['--tile-stripe'], one(tileOf('t1'), 'tile__hint') ?? null], ['var(--teammate-green)', null],
          'Farbe aus dem Team, kein Hinweis „Ansprechen über …“ im Rahmen');

        const rf = frameEl('run:w1');
        eq([text(rf, 'aw-frame__title'), text(rf, 'aw-run__number'), one(rf, 'aw-run__number').attrs.title, text(rf, 'aw-run__counter')],
          ['review', 'Lauf 1', 'wf_1', '0/1'], 'Lauf: Name, Nummer mit Kennung im Tooltip, fertig/gesamt');
        eq([text(rf, 'aw-run__gate'), text(rf, 'aw-run__label'), one(rf, 'aw-run__state').className, text(one(rf, 'aw-run__state'), 'state-symbol')],
          ['Gate 1 · Sammeln', 'läuft', 'aw-run__state state-running', ICONS.running], 'laufendes Gate und Zustand');
        const runGlyph = one(one(rf, 'aw-run__state'), 'wb-icon');
        eq([runGlyph.className.includes('wb-icon--spin'), runGlyph.className.includes('wb-icon--small')], [true, true], 'Laufkopf: running dreht (klein)');
        eq([text(main, 'aw-frame__symbol'), one(main, 'aw-frame__symbol').attrs['aria-hidden'], text(rf, 'aw-frame__symbol')], [ICONS.terminal, 'true', ICONS.workflow], 'Symbol der Art im Rahmenkopf (R0-6)');
        eq([one(one(main, 'aw-frame__arrow'), 'wb-icon').className, one(one(main, 'aw-frame__arrow'), 'wb-icon').attrs['aria-hidden']], ['wb-icon wb-icon--small', 'true'], 'Pfeil: Chevron klein');
        eq([text(rf, 'aw-run__duration'), byClass(rf, 'aw-run__figure').map(n => n.textContent), one(rf, 'aw-run__waiting').hidden],
          ['9:35', ['1,2M Tokens', '87 Tools'], true], 'Laufzeit, Tokens, Tools; ohne Wartende kein „n wartet“');
        eq(rf.dataset.state, 'running', 'Zustand des Laufs am Rahmen');
        draw(list.map(a => a.id === 'w' ? { ...a, state: 'waiting', version: 2 } : a));
        eq([plainWords(text(rf, 'aw-run__waiting')), one(rf, 'aw-run__waiting').hidden, one(rf, 'aw-run__waiting').className],
          ['1 wartet', false, 'aw-run__waiting state-waiting'], 'Wartende im Kopf des Laufs');
        """);

    [Fact]
    public void Familie_mit_kompakten_Nachkommen_eingerückt() => Check("""
        const list = [agent('a', { started: 0 }), sub('s1', 'a', { started: 1 }), sub('s2', 's1', { started: 2 }),
          sub('s3', 's2', { started: 3 }), sub('s4', 's3', { started: 4 }), agent('b', { started: 5 }), sub('x', 'a', { started: 6 })];
        draw(list);
        const cells = byClass(frameEl('main'), 'aw-family');
        eq([cells.map(c => c.dataset.root), cells.map(c => c.attrs.role), one(frameEl('main'), 'aw-grid').attrs.role],
          [['a', 'b'], ['listitem', 'listitem'], 'list'], 'je Wurzel eine Rasterzelle');
        eq(cells[0].childNodes.map(t => t.dataset.key), ['a:a', 'a:s1', 'a:s2', 'a:s3', 'a:s4', 'a:x'], 'Nachkommen direkt unter ihrem Aufrufer, nach Start');
        eq(cells[0].childNodes.map(t => t.dataset.indent ?? null), [null, '1', '2', '3', '3', '1'], 'Einrückung bis zur dritten Ebene');
        eq(cells[0].childNodes.map(t => t.className), ['tile', 'tile tile--compact', 'tile tile--compact', 'tile tile--compact',
          'tile tile--compact', 'tile tile--compact'], 'nur die oberste Kachel ist voll');
        eq([text(tileOf('s4'), 'tile__meta').startsWith('Subagent von s3 · '), text(tileOf('s1'), 'tile__meta').startsWith('Subagent von a · '),
          text(tileOf('a'), 'tile__meta').startsWith('Subagent · ')], [true, true, true], 'Aufrufer in der Kennzeile nur bei Nachkommen');
        eq([one(tileOf('a'), 'tile__main').dataset.stop, one(tileOf('s4'), 'tile__main').dataset.stop], ['a:a', 'a:s4'], 'Knopf ist der Haltepunkt');
        eq(stopKeys(), ['f:main', 'a:a', 'a:s1', 'a:s2', 'a:s3', 'a:s4', 'a:x', 'a:b'], 'Haltepunkte in der Folge der Kacheln');
        """);

    [Fact]
    public void Gates_im_Laufrahmen_nach_den_Regeln_des_Workflow_Fensters() => Check("""
        ui.collapseDoneMs = 0;
        draw(all(), run());
        const keys = walk(frameEl('run:w1'), n => n.tagName === 'SECTION' && n.className === 'gate').map(n => n.dataset.key);
        eq(keys, ['0', '1', '2', '-1'], 'Gates in der Reihenfolge des Laufs, Ohne Gate zuletzt');
        const g = key => [text(gateEl(key), 'gate__number'), text(gateEl(key), 'gate__title'), text(gateEl(key), 'gate__counter'),
          text(gateEl(key), 'gate__symbol'), text(gateEl(key), 'gate__label'), one(gateEl(key), 'gate__status').className,
          gateEl(key).dataset.state, one(gateEl(key), 'gate__toggle').attrs['aria-expanded'], one(gateEl(key), 'gate__body').hidden,
          text(gateEl(key), 'gate__arrow')];
        eq(g('0'), ['1', 'Sammeln', '2/2', ICONS.done, 'fertig', 'gate__status state-done', 'done', 'false', true, ICONS.chevronRight], 'fertig: zu');
        eq(g('1'), ['2', 'Prüfen', '1/3', ICONS.running, 'läuft', 'gate__status state-running', 'running', 'true', false, ICONS.chevronDown], 'läuft: offen');
        eq(text(gateEl('1'), 'gate__arrow') !== text(gateEl('0'), 'gate__arrow'), true, 'offenes und zugeklapptes Gate tragen verschiedene Chevrons');
        eq(g('2'), ['3', 'Bericht', '0/0', ICONS.pending, 'noch nicht begonnen', 'gate__status gate--pending', 'pending', 'false', true, ICONS.chevronRight],
          'nicht begonnen: gedimmt über data-state, zu');
        eq(one(one(gateEl('2'), 'gate__symbol'), 'wb-icon').className.includes('wb-icon--spin'), false, 'nicht begonnen: Symbol pending, dreht nie');
        eq(g('-1'), ['', 'Ohne Gate', '0/1', ICONS.ended, 'beendet', 'gate__status state-ended', 'done', 'false', true, ICONS.chevronRight], 'Ohne Gate');
        eq(one(gateEl('-1'), 'gate__number').hidden, true, 'Ohne Gate ohne Nummer');
        const t1 = one(gateEl('1'), 'gate__toggle');
        eq([t1.tagName, t1.attrs.type, t1.attrs['aria-controls'], one(gateEl('1'), 'gate__body').attrs.id, t1.dataset.stop],
          ['BUTTON', 'button', 'aw-gate-w1-1', 'aw-gate-w1-1', 'g:run:w1:1'], 'Kopf ist ein Knopf mit aria-controls, Ids je Lauf');
        eq([one(t1, 'gate__arrow').attrs['aria-hidden'], one(t1, 'gate__symbol').attrs['aria-hidden']], ['true', 'true'], 'Pfeil und Symbol versteckt');
        eq([text(gateEl('1'), 'gate__detail'), one(gateEl('1'), 'gate__detail').hidden, one(gateEl('0'), 'gate__detail').hidden],
          ['Alles prüfen', false, true], 'Beschreibung nur, wenn es eine gibt');
        eq([tilesIn(gateEl('0')), tilesIn(gateEl('1')), tilesIn(gateEl('2')), tilesIn(gateEl('-1'))], [['a1', 'a2'], ['b1', 'b2', 'b3'], [], ['c1']],
          'Kacheln je Gate nach Start');
        eq([text(tileOf('b1'), 'tile__name'), tileOf('b1').dataset.state, plainWords(text(tileOf('b2'), 'tile__attention'))],
          ['<b>Prüfer</b>', 'running', 'Freigabe: Bash „git push“'], 'Kacheln mit Text aus Claudes Daten als Text');
        eq(stopKeys(), ['f:run:w1', 'g:run:w1:0', 'g:run:w1:1', 'a:b1', 'a:b2', 'a:b3', 'g:run:w1:2', 'g:run:w1:-1'],
          'Haltepunkte: Kopf, Gate-Köpfe, Kacheln offener Gates');
        eq(view.stops().filter(s => s.key.startsWith('g:')).map(s => [s.kind, s.element === one(gateEl(s.key.slice('g:run:w1:'.length)), 'gate__toggle')]),
          [['gate', true], ['gate', true], ['gate', true], ['gate', true]], 'Gate-Köpfe sind Haltepunkte der Art gate');
        """);

    [Fact]
    public void Fertig_Zeile_und_Laufzeile_sind_Haltepunkte() => Check("""
        const list = [agent('a', { started: 0 }), agent('b', { started: 1, state: 'done', finished: 100 }),
          wa('w', { state: 'done', started: 10, finished: 200 })];
        const runs = [runOf([gate({ index: 0, title: 'Sammeln', state: 'done', total: 1, done: 1, agentIds: ['w'] })],
          { state: 'done', started: 10, finished: 200, agentCount: 1, doneCount: 1 })];
        draw(list, runs);
        eq(stopKeys(), ['f:main', 'a:a', 'd:main', 'r:w1'], 'Haltepunkte: Kopf, Kachel, „n fertig“, Laufzeile');
        eq(view.stops().map(s => s.kind), ['frame', 'agent', 'done', 'run'], 'Arten');
        const more = stopEl('d:main');
        const doneSym = one(more, 'tile-more__symbol');
        eq([more.tagName, more.className, text(more, 'tile-more__text'), text(more, 'tile-more__names'), one(more, 'tile-more__names').hidden,
            text(more, 'tile-more__arrow'), doneSym.className, doneSym.textContent, more.attrs['aria-expanded'], more.attrs.tabindex, tileOf('b')],
          ['BUTTON', 'tile-more aw-more', '1 fertig', 'b', false, ICONS.chevronRight, 'tile-more__symbol state-done', ICONS.done, 'false', '-1', null],
          'eingeklappte Familie zählt in „n fertig“, Namen getrennt');
        const line = stopEl('r:w1');
        eq([line.tagName, text(line, 'aw-run-line__text'), text(line, 'state-symbol'), line.attrs['aria-expanded'],
          one(frameEl('run:w1'), 'aw-frame__heading').hidden, one(frameEl('run:w1'), 'aw-frame__body').hidden],
          ['BUTTON', runLineText(runs[0], runs), ICONS[stateView('done').icon], 'false', true, true], 'fertiger Lauf als eine Zeile');
        eq([text(line, 'aw-run-line__arrow'), plainWords(line.textContent).startsWith('fertig: Workflow'), runLineText(runs[0], runs).startsWith('Workflow ')],
          [ICONS.chevronRight, true, true], 'Laufzeile: Chevron, Wörter, Text nur aus Wörtern');
        more.fire('click', { detail: 1 });
        eq([calls.done, text(stopEl('d:main'), 'tile-more__text'), one(stopEl('d:main'), 'tile-more__names').hidden, text(stopEl('d:main'), 'tile-more__arrow'),
            stopEl('d:main').attrs['aria-expanded'], stopKeys().slice(0, 4)],
          [[['main', true]], '1 fertig', true, ICONS.chevronDown, 'true', ['f:main', 'a:a', 'a:b', 'd:main']], 'aufgeklappt: Familie an ihrem Platz, nur das Wort');
        line.fire('click', { detail: 1 });
        eq([calls.frame, stopKeys().slice(-2), one(frameEl('run:w1'), 'aw-frame__heading').hidden, stopEl('r:w1').hidden],
          [[['run:w1', true]], ['f:run:w1', 'g:run:w1:0'], false, true], 'Laufzeile klappt den Lauf auf (das fertige Gate bleibt zu)');
        """);

    [Fact]
    public void Untätig_Zeile_ist_Haltepunkt_und_klappt_auf() => Check("""
        const key = `team:${K}`;
        const list = [tm('a', { started: 0 }), tm('b', { started: 1, state: 'idle' }), tm('c', { started: 2, state: 'idle' })];
        ui.idleSince = new Map([['b', clock - 31000], ['c', clock - 31000]]);
        draw(list, [], { teams: [team()], sessionTasks: null, version: 1 });
        eq([stopKeys(), view.stops().map(s => s.kind)], [[`f:${key}`, 'a:a', `u:${key}`], ['frame', 'agent', 'idle']], 'Haltepunkt der Art idle');
        const line = stopEl(`u:${key}`);
        const sym = one(line, 'tile-more__symbol');
        eq([line.tagName, text(line, 'tile-more__text'), text(line, 'tile-more__names'), one(line, 'tile-more__names').hidden, sym.textContent,
            sym.attrs['aria-hidden'], sym.className, line.attrs['aria-expanded'], tileOf('b')],
           ['BUTTON', '2 untätig', 'b, c', false, ICONS.idle, 'true', 'tile-more__symbol state-idle', 'false', null], 'Symbol, Wort, Namen, Farbe; b eingeklappt');
        eq([line.className, line.attrs.type, line.attrs.tabindex, text(line, 'tile-more__arrow'), one(line, 'tile-more__arrow').attrs['aria-hidden']],
           ['tile-more aw-more aw-more--idle', 'button', '-1', ICONS.chevronRight, 'true'], 'Knopf wie „n fertig“');
        const root = frameEl(key);
        eq(root.childNodes.filter(n => n.nodeType === 1).map(n => n.dataset.stop ?? n.className.split(' ')[0]).slice(2),
           ['team-frame__members', `u:${key}`, `d:${key}`, 'task-block'], 'nach den Mitgliedern, vor „n fertig“');
        line.fire('click', { detail: 1 });
        eq([calls.idle, text(stopEl(`u:${key}`), 'tile-more__text'), one(stopEl(`u:${key}`), 'tile-more__names').hidden, stopKeys()],
           [[[key, true]], '2 untätig', true, [`f:${key}`, 'a:a', 'a:b', 'a:c', `u:${key}`]], 'aufgeklappt: an ihrem Platz');
        eq([stopEl(`u:${key}`).attrs['aria-expanded'], text(stopEl(`u:${key}`), 'tile-more__arrow')], ['true', ICONS.chevronDown], 'aufgeklappt: Pfeil und aria-expanded');
        stopEl(`u:${key}`).fire('click', { detail: 1 });
        eq([calls.idle[1], text(stopEl(`u:${key}`), 'tile-more__text'), text(stopEl(`u:${key}`), 'tile-more__names'), tileOf('b')], [[key, false], '2 untätig', 'b, c', null], 'zweiter Klick klappt ein');
        """);

    [Fact]
    public void Untätig_vor_fertig_im_Rahmen_Hauptsitzung() => Check("""
        ui.idleSince = new Map([['m', clock - 31000]]);
        draw([agent('x', { started: 0 }), agent('m', { kind: 'teammate', started: 1, state: 'idle' }), agent('d', { started: 2, state: 'done', finished: 1 })]);
        eq(stopKeys(), ['f:main', 'a:x', 'u:main', 'd:main'], '„n untätig“ vor „n fertig“');
        eq(one(frameEl('main'), 'aw-frame__body').childNodes.map(n => n.dataset.stop ?? n.className), ['aw-grid', 'u:main', 'd:main'],
           'im Körper: Raster, „n untätig“, „n fertig“');
        eq([text(stopEl('u:main'), 'tile-more__text'), text(stopEl('u:main'), 'tile-more__names'), text(stopEl('d:main'), 'tile-more__text'), text(stopEl('d:main'), 'tile-more__names')],
           ['1 untätig', 'm', '1 fertig', 'd'], 'beide Zeilen');
        """);

    [Fact]
    public void Untätig_Zeile_verschwindet_mit_dem_Fokus() => Check("""
        const key = `team:${K}`;
        const list = [tm('a', { started: 0 }), tm('b', { started: 1, state: 'idle' }), tm('c', { started: 2, state: 'idle' })];
        ui.idleSince = new Map([['b', clock - 31000], ['c', clock - 31000]]);
        draw(list, [], { teams: [team()], sessionTasks: null, version: 1 });
        eq([stopEl(`u:${key}`).hidden, tileOf('b'), tileOf('c')], [false, null, null], 'b und c eingeklappt');
        stopEl(`u:${key}`).focus();
        draw(list.map(x => (x.id === 'a' ? x : { ...x, state: 'running', version: x.version + 1 })));
        eq([stopEl(`u:${key}`).hidden, document.activeElement === stopEl(`f:${key}`)], [true, true], 'Fokus auf den Kopf des Rahmens');
        eq([stopKeys(), tabbable()], [[`f:${key}`, 'a:a', 'a:b', 'a:c'], [`f:${key}`]], 'Kacheln wieder da, der Kopf trägt den tabindex');
        """);

    [Fact]
    public void Untätig_Zeile_weg_beim_Wechsel_in_die_Liste() => Check("""
        // Review Task 2, Klein 2: in der Liste klappt nichts ein (A15); der Fokus auf der Zeile geht auf den Kopf des Rahmens.
        const key = `team:${K}`;
        const list = [tm('a', { started: 0 }), tm('b', { started: 1, state: 'idle' })];
        ui.idleSince = new Map([['b', clock - 31000]]);
        draw(list, [], { teams: [team()], sessionTasks: null, version: 1 });
        stopEl(`u:${key}`).focus();
        ui.view = 'list';
        draw();
        eq([stopEl(`u:${key}`).hidden, document.activeElement === stopEl(`f:${key}`), stopKeys()],
           [true, true, [`f:${key}`, 'a:a', 'a:b']], 'Liste: alle Zeilen, Fokus auf dem Kopf');
        """);

    [Fact]
    public void Untätig_Zeile_im_inneren_Rahmen_von_Frühere_Sitzung() => Check("""
        // Review Task 2, Klein 2: die inneren Rahmen von „Frühere Sitzung“ haben ihre eigene Zeile, der äußere keine.
        const inner = `earlier/team:${K}`;
        ui.frameChoices.set('earlier', true);
        ui.idleSince = new Map([['o', clock - 31000]]);
        draw([tm('o', { started: 0, state: 'idle', currentSession: false }), tm('p', { started: 1, currentSession: false })], [],
          { teams: [team({ currentSession: false })], sessionTasks: null, version: 1 });
        eq([stopKeys(), text(stopEl(`u:${inner}`), 'tile-more__text'), text(stopEl(`u:${inner}`), 'tile-more__names'), stopEl('u:earlier')],
           [['f:earlier', `f:${inner}`, 'a:p', `u:${inner}`], '1 untätig', 'o', null], 'Zeile im inneren Team-Rahmen');
        """);

    [Fact]
    public void Klick_wählt_und_ruft_onSelect() => Check("""
        draw([agent('a1', { started: 0 }), agent('a2', { started: 5 })]);
        const main = stopEl('a:a2');
        main.fire('click', { detail: 1 });
        eq(calls.select, ['a2'], 'onSelect mit der Kennung');
        eq([tileOf('a2').dataset.selected, main.attrs['aria-current'], tileOf('a1').dataset.selected ?? null, stopEl('a:a1').attrs['aria-current'] ?? null],
          ['true', 'true', null, null], 'Wahl als data-selected und aria-current (wie die Seitenleiste)');
        eq(tabbable(), ['a:a2'], 'die Auswahl trägt tabindex 0');
        stopEl('a:a1').fire('click', { detail: 1 });
        eq([calls.select, tileOf('a2').dataset.selected ?? null, tileOf('a1').dataset.selected], [['a2', 'a1'], null, 'true'], 'Wahl wechselt');
        """);

    [Fact]
    public void Neu_gebaut_wird_nur_Geändertes() => Check("""
        const list = [agent('a', { started: 0, recent: ['Read x'] }), sub('s', 'a', { started: 1 }), agent('b', { started: 2 }),
          tm('t', { started: 3 })];
        const teams = { teams: [team()], sessionTasks: null, version: 1 };
        draw(list, [], teams);
        const ids = ['a', 's', 'b', 't'];
        const before = { frames: framesEl.childNodes.slice(), tiles: ids.map(tileOf), heads: ids.map(id => one(tileOf(id), 'tile__meta')) };
        const w0 = writes, m0 = moves;
        draw();
        eq([writes - w0, moves - m0], [0, 0], 'gleiche Daten: kein Schreiben, keine Verschiebung');
        eq([framesEl.childNodes.every((n, i) => n === before.frames[i]), ids.every((id, i) => tileOf(id) === before.tiles[i])], [true, true],
          'Rahmen und Kacheln bleiben dieselben Elemente');
        draw(list.map(x => x.id === 'b' ? { ...x, version: 2, recent: ['Edit y.cs'] } : x));
        eq(ids.map((id, i) => one(tileOf(id), 'tile__meta') === before.heads[i]), [true, true, false, true], 'nur die geänderte Kachel neu befüllt');
        eq(ids.every((id, i) => tileOf(id) === before.tiles[i]), true, 'auch sie bleibt dasselbe Element');
        """);

    [Fact]
    public void Abgleich_schreibt_nur_Geändertes() => Check("""
        ui.collapseDoneMs = 0;
        draw(all(), run());
        const tilesBefore = Object.keys(A).map(tileOf);
        const gatesBefore = ['0', '1', '2', '-1'].map(k => gateEl(k));
        const w0 = writes, m0 = moves;
        draw();
        eq([writes - w0, moves - m0], [0, 0], 'gleicher Lauf: kein Schreiben, keine Verschiebung');
        draw(all({ b1: { ...A.b1, recent: ['Bash ls', 'Edit x.cs'], version: 2 } }));
        eq([Object.keys(A).every((id, i) => tileOf(id) === tilesBefore[i]), ['0', '1', '2', '-1'].every((k, i) => gateEl(k) === gatesBefore[i])],
          [true, true], 'Kacheln und Gates bleiben dieselben Elemente');
        eq([byClass(tileOf('b1'), 'tile__line').map(n => plainWords(n.textContent)).pop(), moves - m0], ['Edit x.cs', 0], 'nur die geänderte Kachel');
        const gs = gates();
        gs[1].agentIds = ['b3', 'b1', 'b2', 'b4'];
        draw(all({ b4: wa('b4', { name: 'Neu', state: 'running', started: 60 }) }), run(gs));
        eq([tilesIn(gateEl('1')), moves - m0], [['b1', 'b2', 'b3', 'b4'], 0], 'neuer Agent hinten angehängt, nichts verschoben');
        """);

    [Fact]
    public void Umhängen_behält_Auswahl_und_Fokus() => Check("""
        draw([agent('a', { started: 0 }), sub('s', 'zz', { started: 5 })]);
        ui.selectedId = 's';
        draw();
        stopEl('a:s').focus();
        eq([tileOf('s').className, tileOf('s').parentNode.dataset.root], ['tile', 's'], 'unbekannter Aufrufer: eigene Familie, volle Kachel');
        const m0 = moves;
        draw([agent('a', { started: 0 }), sub('s', 'a', { started: 5, version: 2 })]);
        eq([tileOf('s').className, tileOf('s').dataset.indent, tileOf('s').parentNode.dataset.root],
          ['tile tile--compact', '1', 'a'], 'Aufrufer bekannt: wandert kompakt in dessen Familie');
        eq([document.activeElement === stopEl('a:s'), tileOf('s').dataset.selected, stopEl('a:s').attrs.tabindex],
          [true, 'true', '0'], 'Fokus und Auswahl bleiben bei der Kachel');
        draw([agent('a', { started: 0 }), sub('s', 'a', { started: 5, version: 2 }), sub('r', 'a', { started: 1 })]);
        eq([tilesIn(frameEl('main')), document.activeElement === stopEl('a:s')], [['a', 'r', 's'], true], 'verschoben: Fokus zurück');
        draw([agent('n', { started: 1 }), agent('a', { started: 9, version: 2 }), sub('s', 'a', { started: 10, version: 2 })]);
        stopEl('a:a').focus();
        const m1 = moves;
        draw([agent('n', { started: 1 }), agent('a', { started: 0, version: 3 }), sub('s', 'a', { started: 10, version: 2 })]);
        eq([tilesIn(frameEl('main')), moves - m1 > 0, document.activeElement === stopEl('a:a'), moves - m0 > 0], [['a', 's', 'n'], true, true, true],
          'ganze Familie verschoben: Fokus bleibt auf der Kachel');
        """);

    [Fact]
    public void Maus_über_Rahmen_meldet_onHover() => Check("""
        draw([agent('a'), tm('t1', { started: 10 })], [], { teams: [team()], sessionTasks: null, version: 1 });
        stopEl('a:a').fire('pointerover');
        one(stopEl('a:a'), 'tile__name').fire('pointerover');
        one(tileOf('t1'), 'tile__name').fire('pointerover');
        stopEl(`f:team:${K}`).fire('pointerover');
        left.fire('pointerleave', { bubbles: false });
        left.fire('pointerleave', { bubbles: false });
        eq(calls.hover, ['main', `team:${K}`, null], 'Wechsel des Rahmens unter der Maus, beim Verlassen null, keine Wiederholung');
        """);

    [Fact]
    public void Kachel_hält_Mindestgröße() => Check("""
        const teams = { teams: [team()], sessionTasks: null, version: 1 };
        draw([agent('a'), agent('b', { started: 1 }), tm('t', { started: 2 }), wa('w', { started: 3 })],
          [runOf([gate({ agentIds: ['w'] })])], teams);
        eq([left.style.props['--tile-min-w'], left.style.props['--tile-min-h']], ['340px', '200px'], 'Mindestmaße als Variablen');
        const grids = () => byClass(left, 'aw-grid');
        eq(grids().length, 3, 'je Rahmen bzw. Gate ein Raster');
        eq(grids().map(g => g.style.props['grid-template-columns']), Array(3).fill('repeat(3, minmax(340px, 1fr))'),
          'Spalten = Breite ÷ Mindestbreite (tileColumns), nie schmaler als 340 px');
        left.clientWidth = 500;
        resize();
        eq(grids().map(g => g.style.props['grid-template-columns']), Array(3).fill('repeat(3, minmax(340px, 1fr))'),
          'im Rückruf des ResizeObservers noch nichts umgestellt (sonst „ResizeObserver loop …“, Rauchtest 3a A7)');
        resize();
        nextFrame();
        eq(grids().map(g => g.style.props['grid-template-columns']), Array(3).fill('repeat(1, minmax(340px, 1fr))'), 'schmal: eine Spalte im nächsten Bild, nie gequetscht');
        eq(rafQueue.length, 0, 'zwei Rückrufe im selben Bild: ein Umbau');
        tileMin = { width: 400, height: 250 };
        left.clientWidth = 1100;
        draw();
        eq([left.style.props['--tile-min-w'], left.style.props['--tile-min-h'], grids()[0].style.props['grid-template-columns']],
          ['400px', '250px', 'repeat(2, minmax(400px, 1fr))'], 'Einstellung agentWindow.tileMin… wirkt');
        const w0 = writes;
        draw();
        eq(writes - w0, 0, 'unverändert: nichts geschrieben');
        """);

    [Fact]
    public void Rasterbreite_mit_dem_Innenabstand_der_Panels() => Check("""
        // UX Teil 3, Task 5 (R0-7): GRID_INSET = 8 (Innenabstand links; rechts ist der reservierte Rollbalkenplatz der Abstand, UX Teil 4, R0-18 c)
        // + 2 × (1 + 10) (Rand und Innenabstand eines Panels) = 30.
        draw([agent('a'), agent('b', { started: 1 })]);
        const grids = () => byClass(left, 'aw-grid');
        const cols = n => `repeat(${n}, minmax(340px, 1fr))`;
        left.clientWidth = 2 * 340 + 8 + 30;
        resize();
        resize();
        nextFrame();
        eq(grids().length > 0, true, 'Raster vorhanden');
        eq(grids().map(g => g.style.props['grid-template-columns']), grids().map(() => cols(2)), '718 px: zwei Spalten');
        left.clientWidth = 2 * 340 + 8 + 30 - 1;
        resize();
        resize();
        nextFrame();
        eq(grids().map(g => g.style.props['grid-template-columns']), grids().map(() => cols(1)), '717 px: eine Spalte');
        """);

    [Fact]
    public void Familie_belegt_Reihen_nach_ihrer_Höhe() => Check("""
        fakeCompactHeight = 66;
        const vs = [1, 2, 3, 4].map(i => agent(`v0${i}`, { started: 10 + i }));
        draw([...chain(3), ...vs]);
        eq([span('f1'), span('v01'), span('v04')], ['span 2', null, null], 'drei Nachkommen (410 px) → zwei Reihen, Einzelkacheln eine');
        const w0 = writes;
        draw();
        eq(writes - w0, 0, 'unverändert: nichts geschrieben');
        draw([...chain(6), ...vs]);
        eq(span('f1'), 'span 3', 'sechs Nachkommen (620 px) → drei Reihen');
        draw([...chain(1), ...vs]);
        eq(span('f1'), null, 'ein Nachkomme (270 px) → eine Reihe, kein span');
        fakeCompactHeight = 0;
        draw([...chain(3), ...vs]);
        eq(span('f1'), null, 'ohne Messwert (0) → eine Reihe');
        """);

    [Fact]
    public void Reihen_in_jedem_Raster() => Check("""
        fakeCompactHeight = 66;
        draw([wa('w'), ...kids('w', 3), tm('t', { started: 10 }), ...kids('t', 3, 11)], [runOf([gate({ agentIds: ['w'] })])],
          { teams: [team()], sessionTasks: null, version: 1 });
        eq([span('w'), span('t'), !!cellOf('w') && frameEl('run:w1').contains(cellOf('w')), !!cellOf('t') && frameEl(`team:${K}`).contains(cellOf('t'))],
          ['span 2', 'span 2', true, true], 'Familie im Gate eines Laufs und unter einem Teammate');
        """);

    [Fact]
    public void Reihen_unter_der_Maus_gehalten() => Check("""
        fakeCompactHeight = 66;
        const vs = [agent('v01', { started: 20 }), agent('v02', { started: 21 })];
        draw([agent('f1'), ...kids('f1', 3), ...vs]);
        eq(span('f1'), 'span 2', 'Ausgang: zwei Reihen');
        tileOf('v01').fire('pointerover');
        draw([agent('f1'), ...kids('f1', 6), ...vs]);
        eq(span('f1'), 'span 2', 'Maus im Rahmen: die Familie behält ihre Reihen, obwohl sie jetzt drei bräuchte');
        draw([agent('f1'), ...kids('f1', 6), ...vs, agent('g1', { started: 30 }), ...kids('g1', 3, 31)]);
        eq([span('f1'), span('g1')], ['span 2', 'span 2'], 'neue Familie bekommt ihre Reihen sofort (sie steht am Ende)');
        left.fire('pointerleave', { bubbles: false });
        draw();
        eq([span('f1'), span('g1')], ['span 3', 'span 2'], 'Maus weg: die neue Reihenzahl gilt');
        const runs = [runOf([gate({ agentIds: ['w'] })])];
        draw([agent('f1'), ...kids('f1', 3), ...vs, wa('w', { started: 40 })], runs);
        eq(span('f1'), 'span 2', 'drei Nachkommen: zwei Reihen');
        tileOf('w').fire('pointerover');
        draw([agent('f1'), ...kids('f1', 6), ...vs, wa('w', { started: 40 })], runs);
        eq(span('f1'), 'span 3', 'Maus im Lauf: die Familie in „Hauptsitzung“ bekommt ihre neue Reihenzahl sofort');
        """);

    [Fact]
    public void Liste_ohne_Reihen() => Check("""
        fakeCompactHeight = 66;
        draw([...chain(3), agent('v01', { started: 10 })]);
        eq(span('f1'), 'span 2', 'Kacheln: zwei Reihen');
        ui.view = 'list';
        draw();
        eq(span('f1'), null, 'Liste: keine Reihen');
        ui.view = 'tiles';
        draw();
        eq(span('f1'), 'span 2', 'zurück in den Kacheln: wieder zwei Reihen');
        """);

    [Fact]
    public void Zugeklappter_Rahmen_behält_Reihen() => Check("""
        fakeCompactHeight = 66;
        draw([...chain(3), agent('v01', { started: 10 })]);
        eq(span('f1'), 'span 2', 'offen: zwei Reihen');
        stopEl('f:main').fire('click', { detail: 1 });
        fakeCompactHeight = 0;                                      // verborgen misst der Browser 0
        draw();
        eq([one(frameEl('main'), 'aw-frame__body').hidden, span('f1')], [true, 'span 2'], 'Rahmen zu: nicht gemessen, Reihen bleiben');
        fakeCompactHeight = 66;
        stopEl('f:main').fire('click', { detail: 1 });
        eq([one(frameEl('main'), 'aw-frame__body').hidden, span('f1')], [false, 'span 2'], 'wieder auf: zwei Reihen');
        """);

    [Fact]
    public void Raster_ohne_Layout_Box_wird_nicht_gemessen() => Check("""
        fakeCompactHeight = 66;
        draw([...chain(3), agent('v01', { started: 10 })]);
        eq(span('f1'), 'span 2', 'sichtbar: zwei Reihen');
        // Ansicht „Nachrichten“: .aw-frames per CSS verborgen (offsetParent null, Höhen 0); die Seite zeichnet weiter.
        const cells = () => walk(left, n => 'root' in n.dataset);
        for (const c of cells()) c.offsetParent = null;
        fakeCompactHeight = 0;
        draw([...chain(6), agent('v01', { started: 10 })]);
        eq(span('f1'), 'span 2', 'ohne Layout-Box: nicht gemessen, die Reihen bleiben');
        for (const c of cells()) delete c.offsetParent;
        fakeCompactHeight = 66;
        draw();
        eq(span('f1'), 'span 3', 'wieder sichtbar: neu gemessen');
        """);

    [Fact]
    public void Liste_hinterlässt_keine_Reihenzahl_für_die_Maus() => Check("""
        fakeCompactHeight = 66;
        draw([...chain(3), agent('v01', { started: 10 })]);
        ui.view = 'list';
        draw();
        tileOf('v01').fire('pointerover');
        ui.view = 'tiles';
        draw();
        eq(span('f1'), 'span 2', 'Maus im Rahmen beim Wechsel Liste → Kacheln: frisch gemessen, keine 1 aus der Liste gehalten');
        """);

    [Fact]
    public void Mindesthöhe_ändert_Reihen() => Check("""
        fakeCompactHeight = 66;
        draw([agent('f1'), ...kids('f1', 5), agent('v01', { started: 10 })]);
        eq(span('f1'), 'span 2', 'Mindesthöhe 200: 200 + 5 × 70 = 550 px → zwei Reihen');
        tileMin = { width: 340, height: 120 };
        draw();
        eq(span('f1'), 'span 3', 'Mindesthöhe 120: 120 + 5 × 70 = 470 px → drei Reihen');
        """);

    [Fact]
    public void Spaltenwechsel_lässt_Reihen_stehen() => Check("""
        fakeCompactHeight = 66;
        draw([...chain(3), agent('v01', { started: 10 }), agent('v02', { started: 11 })]);
        const cell = cellOf('f1');
        left.clientWidth = 500;
        resize();
        nextFrame();
        eq([one(frameEl('main'), 'aw-grid').style.props['grid-template-columns'], span('f1'), cellOf('f1') === cell],
          ['repeat(1, minmax(340px, 1fr))', 'span 2', true], 'eine Spalte: die Familie behält ihre Reihen (k hängt nicht von der Breite ab)');
        """);

    [Fact]
    public void Umhängen_rechnet_Reihen_neu() => Check("""
        fakeCompactHeight = 66;
        const a = (f = {}) => agent('a', { started: 5, ...f });
        const kidsA = [sub('a1', 'a', { started: 6 }), sub('a2', 'a', { started: 7 })];
        draw([a(), ...kidsA, agent('v01', { started: 10 })]);
        eq([span('a'), cellOf('z')], [null, null], 'a mit zwei Nachkommen (340 px): eine Reihe');
        draw([agent('z', { started: 1 }), a({ callerId: 'z' }), ...kidsA, agent('v01', { started: 10 })]);
        eq([cellOf('a'), span('z')], [null, 'span 2'], 'a hängt unter z: a, a1, a2 kompakt (410 px) → zwei Reihen in der Zelle von z');
        draw([a(), ...kidsA, agent('v01', { started: 10 })]);
        eq([span('a'), cellOf('z')], [null, null], 'a wieder Wurzel: die neue Zelle rechnet frisch, kein altes span');
        """);

    [Fact]
    public void Wieder_aufgeklappte_Familie_bekommt_ihre_Reihen() => Check("""
        fakeCompactHeight = 66;
        const done = (f = {}) => ({ state: 'done', finished: 100, ...f });
        draw([agent('a'), agent('b', done({ started: 1 })), sub('b1', 'b', done({ started: 2 })), sub('b2', 'b', done({ started: 3 })),
          sub('b3', 'b', done({ started: 4 }))]);
        eq([cellOf('b'), text(stopEl('d:main'), 'tile-more__text'), text(stopEl('d:main'), 'tile-more__names')], [null, '1 fertig', 'b'], 'fertige Familie eingeklappt');
        stopEl('d:main').fire('click', { detail: 1 });
        eq(span('b'), 'span 2', 'aufgeklappt: die Familie belegt wieder zwei Reihen');
        """);

    [Fact]
    public void Neue_Daten_verschieben_die_Kachel_unter_der_Maus_nicht() => Check("""
        const older = runOf([gate({ agentIds: ['w'] })], { key: 'w1', started: 10 });
        const newer = runOf([gate({ agentIds: ['v'] })], { key: 'w2', name: 'neu', started: 20 });
        draw([agent('a'), wa('w', { started: 12 })], [older]);
        const tile = () => stopEl('a:w');
        // Lage der Kachel: 400 px unter dem Anfang, 150 px tiefer, sobald der neue Lauf (oben) steht; minus Bildlauf.
        const place = () => ({ top: 400 + (frameEl('run:w2') ? 150 : 0) - left.scrollTop, left: 20, width: 340, height: 200 });
        tile().rect = place;
        draw([agent('a'), wa('w', { started: 12 }), wa('v', { workflowKey: 'w2', started: 21 })], [older, newer]);
        eq([frameKeys(), left.scrollTop], [['main', 'run:w2', 'run:w1'], 0], 'ohne Maus und Fokus: kein Anker');
        draw([agent('a'), wa('w', { started: 12 })], [older]);
        tile().fire('pointerover');
        draw([agent('a'), wa('w', { started: 12 }), wa('v', { workflowKey: 'w2', started: 21 })], [older, newer]);
        eq([left.scrollTop, tile().getBoundingClientRect().top], [150, 400], 'Maus darüber: Bildlauf gleicht den neuen Rahmen aus');
        left.fire('pointerleave', { bubbles: false });
        left.scrollTop = 0;
        draw([agent('a'), wa('w', { started: 12 })], [older]);
        tile().rect = place;
        tile().focus();
        draw([agent('a'), wa('w', { started: 12 }), wa('v', { workflowKey: 'w2', started: 21 })], [older, newer]);
        eq(left.scrollTop, 150, 'ohne Maus hält der Fokus die Kachel an ihrem Platz');
        // Rand der Kachel (K1): Maus über der Kachel statt über ihrem Knopf, Fokus draußen
        left.fire('pointerleave', { bubbles: false });
        left.scrollTop = 0;
        outside.focus();
        draw([agent('a'), wa('w', { started: 12 })], [older]);
        tile().rect = place;
        tileOf('w').fire('pointerover');
        draw([agent('a'), wa('w', { started: 12 }), wa('v', { workflowKey: 'w2', started: 21 })], [older, newer]);
        eq([left.scrollTop, tile().getBoundingClientRect().top], [150, 400], 'Maus am Rand der Kachel: derselbe Anker wie über dem Knopf');
        """);

    [Fact]
    public void Laufkopf_zeigt_das_Wartesymbol_als_eigenes_aria_hidden_Symbol() => Check("""
        draw(all(), run());
        const w = one(frameEl('run:w1'), 'aw-run__waiting');
        const sym = w.childNodes.find(n => n.nodeType === 1);
        eq([w.hidden, sym?.textContent, sym?.attrs['aria-hidden'], w.textContent.includes('wartet'), w.className.includes('state-waiting')],
          [false, ICONS.waiting, 'true', true, true], 'Symbol aus ICONS im eigenen span aria-hidden, Text daneben, Klasse state-waiting');
        eq(w.childNodes.filter(n => n.nodeType === 3).map(n => n.textContent).join('').includes(ICONS.waiting), false, 'Symbol nicht im Text');
        eq(plainWords(w.textContent), '1 wartet', 'Wörter ohne Symbol');
        """);

    [Fact]
    public void Laufkopf_tauscht_das_Symbol_im_selben_Platz() => Check("""
        const list = [wa('w', { started: 30 })];
        const gs = [gate({ index: 0, title: 'Sammeln', agentIds: ['w'] })];
        draw(list, [runOf(gs, { started: 25 })]);
        const rf = frameEl('run:w1');
        const place = one(one(rf, 'aw-run__state'), 'state-symbol');
        const glyph = () => one(place, 'wb-icon');
        eq([glyph().textContent, glyph().className.includes('wb-icon--spin')], [ICONS.running, true], 'läuft: dreht');
        const first = glyph();
        draw(list.map(a => ({ ...a, state: 'waiting', version: 2 })), [runOf(gs, { started: 25 })]);
        eq([one(one(rf, 'aw-run__state'), 'state-symbol') === place, glyph() === first], [true, true], 'wartender Agent: Lauf läuft weiter, das Symbol bleibt eingehängt');
        const w = one(rf, 'aw-run__waiting');
        eq([one(w, 'wb-icon').textContent, w.childNodes.find(n => n.nodeType === 1).attrs['aria-hidden'], plainWords(w.textContent)], [ICONS.waiting, 'true', '1 wartet'], 'Wartende im Kopf: Symbol aria-hidden, Wörter');
        draw(list.map(a => ({ ...a, state: 'done', finished: 200, version: 3 })), [runOf(gs, { state: 'done', started: 25, finished: 200, agentCount: 1, doneCount: 1 })]);
        eq([one(one(rf, 'aw-run__state'), 'state-symbol') === place, glyph().textContent, glyph().className.includes('wb-icon--spin')], [true, ICONS.done, false], 'fertig: derselbe Platz, Symbol done, dreht nicht');
        """);

    [Fact]
    public void Listenzeile_behaelt_ihr_drehendes_Symbol() => Check("""
        ui.view = 'list';
        draw([agent('a', { started: 0, recent: ['Read x.cs'] })]);
        const stateCell = one(tileOf('a'), 'aw-row__state');
        const place = one(stateCell, 'state-symbol');
        const glyph = one(place, 'wb-icon');
        eq(glyph.className.includes('wb-icon--spin'), true, 'läuft dreht');
        draw([agent('a', { started: 0, recent: ['Read x.cs', 'Bash ls'], version: 2 })]);
        eq([one(tileOf('a'), 'aw-row__state') === stateCell, one(stateCell, 'wb-icon') === glyph, one(tileOf('a'), 'aw-row__activity').textContent.includes('Bash ls')],
          [true, true, true], 'neuer Stand im selben Zustand: das Symbol bleibt eingehängt, die übrigen Zellen sind neu');
        clock += 2000;
        view.tick(clock);
        eq([text(tileOf('a'), 'aw-row__duration'), one(stateCell, 'wb-icon') === glyph], ['10:02', true], 'tick ändert nur die Laufzeit');
        draw([agent('a', { started: 0, state: 'waiting', attention: { kind: 'question', summary: 'Weiter?' }, version: 3 })]);
        const next = one(one(tileOf('a'), 'aw-row__state'), 'wb-icon');
        eq([one(tileOf('a'), 'aw-row__state') === stateCell, one(stateCell, 'state-symbol') === place, next.textContent, next.className.includes('wb-icon--spin')],
          [true, true, ICONS.waiting, false], 'Wechsel: derselbe Platz, neues Symbol ohne Drehen');
        """);

    [Fact]
    public void Nutzerwahl_beim_Klappen_bleibt_über_Aktualisierungen() => Check("""
        ui.collapseDoneMs = 0;
        draw(all(), run());
        stopEl('g:run:w1:0').fire('click', { detail: 1 });
        eq([one(gateEl('0'), 'gate__toggle').attrs['aria-expanded'], one(gateEl('0'), 'gate__body').hidden, text(gateEl('0'), 'gate__arrow') === text(gateEl('1'), 'gate__arrow'), calls.gate],
          ['true', false, true, [['w1', '0', true]]], 'fertiges Gate vom Nutzer geöffnet');
        stopEl('g:run:w1:1').fire('click', { detail: 1 });
        eq([one(gateEl('1'), 'gate__toggle').attrs['aria-expanded'], one(gateEl('1'), 'gate__body').hidden], ['false', true], 'laufendes Gate zu');
        const gs = gates();
        gs[1] = { ...gs[1], state: 'done', done: 3 };
        gs[2] = { ...gs[2], state: 'running', total: 1 };
        draw(all(), run(gs));
        eq(['0', '1', '2'].map(k => one(gateEl(k), 'gate__toggle').attrs['aria-expanded']), ['true', 'false', 'true'], 'Wahl gilt vor der Regel, Rest nach Regel');
        eq([calls.gate, calls.select], [[['w1', '0', true], ['w1', '1', false]], []], 'onToggleGate je Klick, Auswahl bleibt');
        """);

    [Fact]
    public void Fokus_im_Gate_hält_es_offen_und_bleibt_beim_Verschieben() => Check("""
        ui.collapseDoneMs = 0;
        draw(all(), run());
        stopEl('a:b1').focus();
        const gs = gates();
        gs[1] = { ...gs[1], state: 'done', done: 3 };
        draw(all(), run(gs));
        eq([one(gateEl('1'), 'gate__toggle').attrs['aria-expanded'], document.activeElement === stopEl('a:b1')], ['true', true],
          'Gate mit Fokus klappt nicht von selbst zu');
        outside.focus();
        draw();
        eq(one(gateEl('1'), 'gate__toggle').attrs['aria-expanded'], 'false', 'ohne Fokus darin gilt die Regel');
        draw(all(), run());
        stopEl('a:b3').focus();
        const m0 = moves;
        draw(all({ b3: { ...A.b3, started: iso(2) } }), run());
        eq([tilesIn(gateEl('1')), moves - m0 > 0, document.activeElement === stopEl('a:b3')], [['b3', 'b1', 'b2'], true, true],
          'verschobene Kachel bekommt den Fokus zurück');
        """);

    [Fact]
    public void Laufzeit_im_Sekundentakt_nur_solange_etwas_läuft() => Check("""
        ui.collapseDoneMs = 0;
        draw([agent('r', { started: 0 }), agent('d', { state: 'done', started: 0, finished: 30 }), wa('w', { started: 5 })],
          [runOf([gate({ agentIds: ['w'] })], { started: 0 })]);
        const st = n => [one(n, 'tile__state'), one(n, 'tile__time')].map(p => p.textContent).join(' · '); // Wort und Zeit als getrennte Teile gelesen
        const status = id => one(tileOf(id), 'tile__status');
        eq([st(status('r')), st(status('d')), text(frameEl('run:w1'), 'aw-run__duration')],
          ['läuft · 10:00', 'fertig · 0:30', '10:00'], 'Laufzeiten beim Zeichnen');
        const doneText = status('d').childNodes[0];
        clock += 2000;
        view.tick(clock);
        eq([st(status('r')), st(status('d')), text(frameEl('run:w1'), 'aw-run__duration'), st(tileOf('w'))],
          ['läuft · 10:02', 'fertig · 0:30', '10:02', 'läuft · 9:57'], 'Takt: laufende Zeiten zählen weiter');
        eq([status('d').childNodes[0] === doneText, timers.size], [true, 0], 'fertige bleiben unberührt; die Ansicht hat keinen eigenen Zeitgeber');
        """);

    [Fact]
    public void Ohne_Lauf_und_ohne_Agenten_ein_Hinweis() => Check("""
        draw([], [runOf([gate({ index: 0, title: 'A', state: 'pending', total: 0 })])]);
        eq([empty.hidden, frameKeys()], [true, ['run:w1']], 'Lauf ohne Agenten: eigener Rahmen, kein Leertext');
        eq([text(gateEl('0'), 'gate__symbol').length > 0, text(gateEl('0'), 'gate__label'), gateEl('0').dataset.state,
          one(gateEl('0'), 'gate__toggle').attrs['aria-expanded']], [true, 'noch nicht begonnen', 'pending', 'false'], 'Gate „noch nicht begonnen“, zu');
        eq([stopKeys(), tabbable()], [['f:run:w1', 'g:run:w1:0'], ['f:run:w1']], 'tabindex beginnt beim ersten Haltepunkt');
        draw([], []);
        eq([empty.hidden, frameKeys()], [false, []], 'ohne Lauf und ohne Agenten: Leertext');
        """);

    [Fact]
    public void Rollender_tabindex_mit_genau_einem_Haltepunkt() => Check("""
        draw([agent('a'), agent('b', { started: 1 })]);
        eq(tabbable(), ['f:main'], 'ohne Auswahl: der erste Haltepunkt');
        eq(walk(left, n => 'stop' in n.dataset).every(n => n.attrs.tabindex === '0' || n.attrs.tabindex === '-1'), true, 'alle übrigen -1');
        ui.selectedId = 'b';
        draw();
        eq(tabbable(), ['a:b'], 'mit Auswahl: die Auswahl');
        eq([view.focusStop('a:a'), document.activeElement === stopEl('a:a'), tabbable()], [true, true, ['a:a']], 'focusStop setzt Fokus und tabindex');
        stopEl('f:main').fire('focusin');
        eq(tabbable(), ['f:main'], 'Fokus per Tab oder Klick übernimmt den tabindex');
        eq([view.focusStop('a:nix'), document.activeElement === stopEl('a:a')], [false, true], 'unbekannter Haltepunkt: nichts');
        outside.focus();
        view.focusSelected();
        eq([document.activeElement === stopEl('a:b'), tabbable()], [true, ['a:b']], 'focusSelected: Fokus auf die Auswahl');
        """);

    [Fact]
    public void Rahmen_klappen_mit_dem_Kopf_und_Frühere_Sitzung_beginnt_zu() => Check("""
        draw([agent('a'), agent('e', { started: 2, currentSession: false })]);
        eq([frameKeys(), stopKeys()], [['main', 'earlier'], ['f:main', 'a:a', 'f:earlier']], 'Frühere Sitzung am Ende, zugeklappt');
        eq([text(frameEl('earlier'), 'aw-frame__title'), stopEl('f:earlier').attrs['aria-expanded'], one(frameEl('earlier'), 'aw-frame__body').hidden],
          ['Frühere Sitzung', 'false', true], 'Kopf „Frühere Sitzung“');
        eq([text(frameEl('earlier'), 'aw-frame__symbol'), text(frameEl('earlier'), 'aw-frame__arrow')], [ICONS.history, ICONS.chevronRight], 'Symbol history, zugeklappt: Chevron nach rechts');
        stopEl('f:earlier').fire('click', { detail: 1 });
        eq([calls.frame, stopKeys()], [[['earlier', true]], ['f:main', 'a:a', 'f:earlier', 'f:earlier/main', 'a:e']], 'aufgeklappt: innen gleich gegliedert');
        eq(text(frameEl('earlier/main'), 'aw-frame__title'), 'Hauptsitzung hat gestartet', 'innerer Rahmen');
        stopEl('f:main').fire('click', { detail: 1 });
        eq([calls.frame[1], one(frameEl('main'), 'aw-frame__body').hidden, stopEl('f:main').attrs['aria-expanded'], text(stopEl('f:main'), 'aw-frame__arrow') === ICONS.chevronRight],
          [['main', false], true, 'false', true], 'Kopf klappt den Rahmen zu');
        ui.selectedId = 'a';
        draw();
        outside.focus();
        view.focusSelected();
        eq(document.activeElement === stopEl('f:main'), true, 'Auswahl im zugeklappten Rahmen: Fokus auf seinen Kopf');
        // Fix FB-4b: nur die Spalte rollt (scrollWithin), kein scrollIntoView. Spalte ab y = 100, 400 px hoch; der Rahmen
        // liegt bei y = 300 im Inhalt und rückt mit dem Bildlauf.
        left.rect = { left: 0, top: 100, right: 1100, bottom: 500 };
        left.clientHeight = 400;
        left.scrollHeight = 2000;
        frameEl('main').rect = () => ({ left: 8, top: 400 - left.scrollTop, right: 1092, bottom: 900 - left.scrollTop });
        view.scrollToFrame('main');
        view.scrollToFrame('main');
        eq([left.scrollTop, scrolled], [300, []], 'scrollToFrame rollt den Rahmen nach oben, nur in der Spalte');
        """);

    [Fact]
    public void Liste_eine_Zeile_je_Agent_mit_Nachkommen_eingerückt() => Check("""
        // Spec 5.4: je Agent eine Zeile (Zustand, Name · Beschreibung, Art und Modell, Laufzeit, Tokens, Tools, Marken, letzte
        // Aktion bzw. Wartegrund), Nachkommen eingerückt mit derselben Kappung wie A4, Spalten fallen per CSS weg.
        ui.view = 'list';
        ui.selectedId = 'a';
        const list = [agent('a', { started: 0, description: 'Suche', recent: ['Read x.cs'], changedFiles: 2, messageCount: 3 }),
          sub('s1', 'a', { started: 1 }), sub('s2', 's1', { started: 2 }), sub('s3', 's2', { started: 3 }), sub('s4', 's3', { started: 4 }),
          agent('b', { started: 5, state: 'waiting', attention: { kind: 'permission', tool: 'Bash', summary: 'git push' } }),
          tm('t', { started: 6, color: 'green' })];
        draw(list);
        const cells = byClass(frameEl('main'), 'aw-family');
        eq([cells.map(c => c.dataset.root), tilesIn(frameEl(`team:${K}`))], [['a', 'b'], ['t']], 'Familien wie bei den Kacheln');
        eq(cells[0].childNodes.map(r => [r.className, r.dataset.key, r.dataset.indent ?? null]),
          [['aw-row', 'a:a', null], ['aw-row', 'a:s1', '1'], ['aw-row', 'a:s2', '2'], ['aw-row', 'a:s3', '3'], ['aw-row', 'a:s4', '3']],
          'eine Zeile je Agent, Nachkommen eingerückt bis zur dritten Ebene');
        const main = stopEl('a:a');
        eq([main.tagName, main.attrs.type, main.className, main.parentNode === tileOf('a'), main.attrs.tabindex], ['BUTTON', 'button', 'aw-row__main', true, '0'],
          'Zeile ist ein Knopf und Haltepunkt (Auswahl: tabindex 0)');
        eq(main.childNodes.filter(n => n.nodeType === 1).map(n => n.className.split(' ')[0]),
          ['aw-row__state', 'aw-row__name', 'aw-row__kind', 'aw-row__duration', 'aw-row__tokens', 'aw-row__tools', 'aw-row__marks', 'aw-row__activity'],
          'Spalten in der Folge von Spec 5.4');
        const cell = (id, cls) => text(tileOf(id), cls);
        eq(['aw-row__state', 'aw-row__name', 'aw-row__kind', 'aw-row__duration', 'aw-row__tokens', 'aw-row__tools', 'aw-row__marks', 'aw-row__activity']
          .map(cls => plainWords(cell('a', cls))), ['läuft', 'a · Suche', 'Subagent · Opus 5.5', '10:00', '1k Kontext · ↓ 100', '3 Tools', '2 Dateien 3 Nachrichten', 'Read x.cs'],
          'Texte der Spalten');
        eq([one(tileOf('a'), 'aw-row__state').className, one(one(tileOf('a'), 'aw-row__state'), 'state-symbol').attrs['aria-hidden'], main.attrs.title],
          ['aw-row__state state-running', 'true', 'Kontext 1.000 Tokens · Ausgabe 100 Tokens · 3 Tools · 2 Dateien geändert · 3 Nachrichten'],
          'Zustand mit Symbol, Text und Farbe; Kennzahlen im Tooltip');
        const stateOfRow = id => one(one(tileOf(id), 'aw-row__state'), 'state-symbol');
        eq(['a', 'b'].map(id => [text(tileOf(id), 'state-symbol'), one(stateOfRow(id), 'wb-icon').className.includes('wb-icon--spin')]),
          [[ICONS[stateView('running').icon], true], [ICONS[stateView('waiting').icon], false]], 'Zustandssymbol aus ICONS, nur „läuft“ dreht');
        const marks = one(tileOf('a'), 'aw-row__marks');
        eq([byClass(marks, 'aw-row__mark').map(n => [n.dataset.kind, one(n, 'wb-icon').textContent]), plainWords(marks.textContent), marks.attrs.title],
          [[['files', ICONS.changed], ['messages', ICONS.mail]], '2 Dateien 3 Nachrichten', '2 Dateien · 3 Nachrichten'], 'Marken: Symbol + Zahl, Wort versteckt, title');
        eq(one(tileOf('s1'), 'aw-row__marks').attrs.title ?? null, null, 'ohne Dateien und Nachrichten leer und ohne title');
        eq([cell('s4', 'aw-row__kind'), cell('s1', 'aw-row__marks')], ['Subagent von s3 · Opus 5.5', ''], 'Aufrufer bei Nachkommen, ohne Zähler leer');
        eq([plainWords(cell('b', 'aw-row__activity')), one(tileOf('b'), 'aw-row__activity').className, tileOf('b').dataset.state],
          ['Freigabe: Bash „git push“', 'aw-row__activity aw-row__attention', 'waiting'], 'wartend: der Wartegrund statt der letzten Aktion');
        eq([tileOf('t').className, tileOf('t').style.props['--row-stripe']], ['aw-row aw-row--teammate', 'var(--teammate-green)'], 'Farbstreifen eines Teammates');
        eq([tileOf('a').dataset.selected, main.attrs['aria-current'], tileOf('b').dataset.selected ?? null], ['true', 'true', null], 'Auswahl wie bei der Kachel');
        eq([left.dataset.view, one(frameEl('main'), 'aw-grid').style.props['grid-template-columns']], ['list', 'minmax(0, 1fr)'], 'eine Spalte statt Kachelraster');
        eq(stopKeys(), ['f:main', 'a:a', 'a:s1', 'a:s2', 'a:s3', 'a:s4', 'a:b', `f:team:${K}`, 'a:t'], 'Haltepunkte in der Folge der Zeilen');
        const w0 = writes;
        draw();
        eq(writes - w0, 0, 'gleiche Daten: nichts geschrieben');
        clock += 2000;
        view.tick(clock);
        eq([cell('a', 'aw-row__duration'), cell('b', 'aw-row__duration')], ['10:02', '9:57'], 'Laufzeit im Takt');
        left.clientWidth = 500;
        resize();
        nextFrame();
        eq(one(frameEl('main'), 'aw-grid').style.props['grid-template-columns'], 'minmax(0, 1fr)', 'Größenänderung: bleibt eine Spalte');
        ui.view = 'tiles';
        draw();
        eq([tileOf('a').className, tileOf('s1').className, one(frameEl('main'), 'aw-grid').style.props['grid-template-columns']],
          ['tile', 'tile tile--compact', 'repeat(1, minmax(340px, 1fr))'], 'zurück zu Kacheln: Kacheln entstehen neu');
        """);

    [Fact]
    public void Liste_zeigt_Fertige_ausgeschrieben() => Check("""
        // A15: In der Liste klappt nichts von selbst ein – fertige Familien stehen als Zeilen da, ohne „n fertig“.
        ui.view = 'list';
        const runs = [runOf([gate({ index: 0, title: 'Sammeln', state: 'done', total: 1, done: 1, agentIds: ['w'] })],
          { state: 'done', started: 10, finished: 200, agentCount: 1, doneCount: 1 })];
        const list = [agent('a', { started: 0 }), agent('b', { started: 1, state: 'done', finished: 100, lastText: 'Ergebnis\nmehr' }),
          wa('w', { state: 'done', started: 10, finished: 200 })];
        draw(list, runs);
        eq([stopKeys(), stopEl('d:main').hidden], [['f:main', 'a:a', 'a:b', 'f:run:w1', 'g:run:w1:0'], true], 'fertige Familie als Zeile, kein „n fertig“');
        eq([plainWords(text(tileOf('b'), 'aw-row__state')), text(tileOf('b'), 'aw-row__duration'), plainWords(text(tileOf('b'), 'aw-row__activity'))],
          ['fertig', '1:39', 'Ergebnis'], 'fertig: Zustand, Laufzeit bis zum Ende, erste Zeile des Ergebnisses');
        ui.view = 'tiles';
        draw();
        eq([stopKeys(), tileOf('b')], [['f:main', 'a:a', 'd:main', 'r:w1'], null], 'in den Kacheln: eingeklappt, Lauf als Zeile');
        """);

    [Fact]
    public void Unbekannter_Aufrufer_steht_an_der_Kachel() => Check("""
        // A4: Eine Wurzel, die es nur wegen eines unbekannten Aufrufers ist, zeigt „gestartet von ‹Kennung›“ an der Kachel.
        draw([agent('a', { started: 0 }), sub('s', 'zz-alt', { started: 1 }), sub('k', 'a', { started: 2 }), tm('t', { started: 3, callerId: 'qq' })]);
        eq(text(tileOf('s'), 'tile__origin'), 'gestartet von zz-alt', 'unbekannter Aufrufer an der vollen Kachel');
        eq([one(tileOf('a'), 'tile__origin') ?? null, one(tileOf('k'), 'tile__origin') ?? null, one(tileOf('t'), 'tile__origin') ?? null], [null, null, null],
          'ohne Aufrufer, mit bekanntem Aufrufer und beim Teammate (Wurzelregel) nicht');
        draw([agent('a', { started: 0 }), sub('s', 'a', { started: 1, version: 2 }), sub('k', 'a', { started: 2 }), tm('t', { started: 3, callerId: 'qq' })]);
        eq([tileOf('s').className, one(tileOf('s'), 'tile__origin') ?? null], ['tile tile--compact', null], 'Aufrufer bekannt: Nachkomme ohne Zeile');
        ui.view = 'list';
        draw([agent('a', { started: 0 }), sub('s', 'zz-alt', { started: 1, version: 3 })]);
        eq([text(tileOf('s'), 'aw-row__origin'), one(tileOf('a'), 'aw-row__origin') ?? null], ['gestartet von zz-alt', null], 'auch in der Liste');
        """);

    [Fact]
    public void ScrollToFrame_findet_auch_Läufe_der_früheren_Sitzung() => Check("""
        draw([wa('w')], [runOf([gate({ agentIds: ['w'] })], { currentSession: false })]);
        ui.frameChoices.set('earlier', true);
        draw();
        eq(frameEl('earlier/run:w1') !== null, true, 'Lauf steht innen in „Frühere Sitzung“');
        left.rect = { left: 0, top: 100, right: 1100, bottom: 500 };
        left.clientHeight = 400;
        left.scrollHeight = 2000;
        frameEl('earlier/run:w1').rect = () => ({ left: 8, top: 350 - left.scrollTop, right: 1092, bottom: 450 - left.scrollTop });
        view.scrollToFrame('run:w1');
        eq([left.scrollTop, scrolled], [250, []], 'Schlüssel ohne Präfix trifft den inneren Rahmen (nur die Spalte rollt)');
        """);

    // Ein Rahmen nahe dem Ende der Liste lässt sich nicht ganz nach oben rollen.
    // scrollIntoView({ block: 'start' }) reichte den Rest ans Dokument weiter (html, body { overflow: hidden } hält nur den
    // Nutzer ab): Kopf und Reiter rückten 55 px aus dem Bild. Jetzt rollt nur die Spalte, begrenzt auf
    // scrollHeight − clientHeight; revealStop und focusStop(…, { scroll: 'nearest' }) ebenso (scrollWithin, dom.js).
    [Fact]
    public void ScrollToFrame_am_Ende_der_Liste_rollt_nur_die_Spalte() => Check("""
        draw([agent('a'), wa('w')], [runOf([gate({ agentIds: ['w'] })])]);
        left.rect = { left: 0, top: 100, right: 1100, bottom: 500 };
        left.clientHeight = 400;
        left.scrollHeight = 1000;
        const placed = (y, h) => () => ({ left: 8, top: 100 + y - left.scrollTop, right: 1092, bottom: 100 + y + h - left.scrollTop });
        frameEl('run:w1').rect = placed(900, 100);
        eq(view.scrollToFrame('run:w1'), true, 'Rahmen gefunden');
        eq([left.scrollTop, docRoot.scrollTop, body.scrollTop, scrolled], [600, 0, 0, []],
          'am Ende: 600 = 1000 − 400 statt 900; das Dokument rollt nicht (kein scrollIntoView)');
        stopEl('a:a').rect = placed(30, 200);
        eq(view.revealStop('a:a'), true, 'Kachel in Sicht');
        eq([left.scrollTop, docRoot.scrollTop, scrolled], [30, 0, []], 'oben heraus: nur die Spalte, Oberkante an den Rand');
        stopEl('a:w').rect = placed(900, 100);
        eq(view.focusStop('a:w', { scroll: 'nearest' }), true, 'Fokus mit nearest');
        eq([document.activeElement === stopEl('a:w'), left.scrollTop, docRoot.scrollTop, scrolled], [true, 600, 0, []],
          'unten heraus: Unterkante an den Rand (begrenzt), Dokument unberührt');
        eq(view.revealStop('gibt-es-nicht'), false, 'unbekannter Haltepunkt: false');
        """);

    // ---------- Rahmen „Hintergrund“ ----------

    private const string Background = """
        const bg = (key, f = {}) => ({ key, jobId: key, state: 'running', agents: 0, since: iso(0), lastActivity: iso(300), attention: null, ...f });
        // Wie draw(), aber mit snapshot.background (Klicks am Kopf zeichnen über draw() ohne ihn – hier nicht benutzt).
        function drawBg(sessions, agents = state.agents) {
          state = { agents, workflows: [], teams: null };
          const byId = new Map(agents.map(a => [a.id, a]));
          view.render(buildFrames({ ...snap(agents, []), background: { sessions, movedTo: null } }, null, ui, clock), byId,
            { view: ui.view, selectedId: ui.selectedId, nowMs: clock, tileMin });
        }
        // Uhrzeit wie clockText (Ortszeit der Engine).
        const hm = s => { const d = new Date(BASE + s * 1000); return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`; };
        const HINT = 'In Claudes Agentenansicht öffnen: ← bei leerer Eingabe';

        """;

    [Fact]
    public void Hintergrund_Rahmen_zeigt_Kurzkennung_Zustand_Agenten_und_Satz() => Check(Background + """
        const perm = { kind: 'permission', tool: 'Bash', summary: 'ls', since: iso(200) };
        const sessions = [bg('e111df78', { agents: 2 }), bg('s:bg-2', { jobId: null, state: 'waiting', agents: 1, attention: perm, lastActivity: iso(240) }),
          bg('c3', { state: 'ready' })];
        drawBg(sessions, [agent('a')]);
        eq(frameKeys(), ['main', 'background'], 'Rahmen nach der Hauptsitzung');
        const f = frameEl('background');
        eq([f.tagName, f.attrs.role, f.dataset.kind, f.className], ['SECTION', 'listitem', 'background', 'aw-frame aw-frame--background'],
          'Rahmen ist ein Listeneintrag');
        eq([text(f, 'aw-frame__title'), plainWords(text(f, 'aw-frame__counts'))], ['Hintergrund', '3 Sitzungen · 1 wartet'], 'Kopf mit Zählern (P22)');
        const toggle = stopEl('f:background');
        eq([toggle.tagName, toggle.attrs.type, toggle.attrs['aria-expanded'], toggle.attrs['aria-controls'], text(toggle, 'aw-frame__arrow') === ICONS.chevronDown],
          ['BUTTON', 'button', 'true', 'aw-frame-background', true], 'Kopf ist ein Knopf wie bei den anderen Rahmen');
        const list = one(f, 'aw-bg');
        eq([list.attrs.role, list.attrs['aria-label']], ['list', 'Hintergrund-Sitzungen'], 'Liste');
        const items = byClass(f, 'aw-bg__session');
        eq(items.map(n => [n.tagName, n.attrs.role, n.dataset.key, n.dataset.state]),
          [['DIV', 'listitem', 'bg:e111df78', 'running'], ['DIV', 'listitem', 'bg:s:bg-2', 'waiting'], ['DIV', 'listitem', 'bg:c3', 'ready']],
          'je Sitzung ein Eintrag in der Folge des Hosts');
        eq(items.map(n => text(n, 'aw-bg__title')), ['Hintergrund e111df78', 'Hintergrund-Sitzung ohne Kurzkennung', 'Hintergrund c3'], 'Titel');
        eq(items.map(n => { const s = one(n, 'state-symbol'); return [s.textContent, s.attrs['aria-hidden'], s.className]; }),
          [[ICONS.running, 'true', 'state-symbol state-running'], [ICONS.waiting, 'true', 'state-symbol state-waiting'], [ICONS.idle, 'true', 'state-symbol state-idle']],
          'Symbol aus ICONS, aria-hidden, in der Zustandsfarbe');
        eq(items.map(n => one(one(n, 'state-symbol'), 'wb-icon').className.includes('wb-icon--spin')), [true, false, false], 'nur „läuft“ dreht');
        eq(text(f, 'aw-frame__symbol'), ICONS.background, 'Symbol des Rahmens: background');
        eq(items.map(n => [text(n, 'aw-bg__state'), one(n, 'aw-bg__state').className]),
          [['läuft', 'aw-bg__state state-running'], ['wartet', 'aw-bg__state state-waiting'], ['bereit', 'aw-bg__state state-idle']],
          'Zustand als Text in der Zustandsfarbe');
        eq(items.map(n => text(n, 'aw-bg__meta')), [`2 Agenten · zuletzt ${hm(300)}`, `1 Agent · zuletzt ${hm(240)}`, `zuletzt ${hm(300)}`],
          'Agenten (0: nichts) und letzte Aktivität');
        eq(items.map(n => [one(n, 'aw-bg__attention').hidden, plainWords(text(n, 'aw-bg__attention'))]),
          [[true, ''], [false, 'Freigabe: Bash „ls“'], [true, '']], 'nur bei „wartet“ der Wartegrund wie an Agenten-Kacheln');
        eq(one(items[1], 'tile__mark').attrs['aria-hidden'], 'true', 'Zeichen der Zeile aria-hidden');
        eq(items.map(n => text(n, 'aw-bg__hint')), [HINT, HINT, HINT], 'Satz zur Agentenansicht');
        eq([tilesIn(f), empty.hidden], [[], true], 'keine Agenten-Kacheln im Rahmen');

        const w0 = writes, m0 = moves;
        drawBg(sessions);
        eq([writes - w0, moves - m0], [0, 0], 'gleicher Stand: nichts geschrieben, nichts verschoben');
        const first = items[0];
        drawBg([bg('c3', { state: 'ready' }), bg('e111df78', { agents: 1, state: 'waiting', attention: { kind: 'question', summary: 'Weiter?' } })]);
        const after = byClass(f, 'aw-bg__session');
        eq([after.map(n => n.dataset.key), after[1] === first, plainWords(text(f, 'aw-frame__counts'))], [['bg:c3', 'bg:e111df78'], true, '2 Sitzungen · 1 wartet'],
          'Abgleich nach Schlüssel: Eintrag bleibt, der fehlende geht');
        eq([text(first, 'aw-bg__state'), text(first, 'aw-bg__meta'), plainWords(text(first, 'aw-bg__attention')), one(first, 'aw-bg__attention').hidden],
          ['wartet', `1 Agent · zuletzt ${hm(300)}`, 'Frage: Weiter?', false], 'Zustand folgt');
        drawBg([bg('c3', { state: 'ready' })]);
        eq(text(f, 'aw-frame__counts'), '1 Sitzung', 'Einzahl');
        drawBg([]);
        eq(frameKeys(), ['main'], 'ohne Sitzungen kein Rahmen');
        """);

    [Fact]
    public void Hintergrund_Kopf_zeigt_Wartende_auch_zugeklappt() => Check(Background + """
        // Nachtrag P22: hinter „‹n› Sitzungen“ „ · 1 wartet“ / „ · ‹w› warten“ mit dem Symbol waiting (Wörter wie die Seitenleiste), Symbol
        // aria-hidden, Teil in der Wartefarbe wie die Zähler der anderen Rahmen; auch im zugeklappten Kopf.
        const wait = key => bg(key, { state: 'waiting', attention: { kind: 'question', summary: 'Weiter?' } });
        drawBg([bg('a1'), wait('w1'), wait('w2')]);
        const counts = one(frameEl('background'), 'aw-frame__counts');
        eq(plainWords(counts.textContent), '3 Sitzungen · 2 warten', 'Mehrzahl');
        const mark = one(counts, 'aw-count');
        eq([mark.className, mark.childNodes[0].attrs['aria-hidden'], mark.childNodes[0].textContent], ['aw-count state-waiting', 'true', ICONS.waiting],
          'Symbol aria-hidden, Text und Farbe');
        ui.frameChoices.set('background', false);
        drawBg([bg('a1'), wait('w1')]);
        eq([stopEl('f:background').attrs['aria-expanded'], plainWords(counts.textContent)], ['false', '2 Sitzungen · 1 wartet'], 'zugeklappt: Wartende im Kopf');
        drawBg([bg('a1'), bg('w1')]);
        eq([counts.textContent, byClass(counts, 'aw-count').length], ['2 Sitzungen', 0], 'ohne Wartende nur die Sitzungen');
        const w0 = writes;
        drawBg([bg('a1'), bg('w1')]);
        eq(writes - w0, 0, 'gleicher Stand: nichts geschrieben');
        """);

    [Fact]
    public void Hintergrund_Kacheln_sind_keine_Haltepunkte() => Check(Background + """
        drawBg([bg('e111df78'), bg('c3')], [agent('a')]);
        eq(stopKeys(), ['f:main', 'a:a', 'f:background'], 'aus dem Rahmen nur der Kopf');
        eq(view.stops().find(s => s.key === 'f:background').kind, 'frame', 'Art des Kopfs');
        const f = frameEl('background');
        eq(walk(f, n => 'tabindex' in n.attrs).map(n => n.dataset.stop), ['f:background'], 'tabindex nur am Kopf');
        eq(walk(one(f, 'aw-bg'), n => n.tagName === 'BUTTON' || n.tagName === 'A' || 'stop' in n.dataset).length, 0, 'keine Knöpfe, keine Haltepunkte');
        byClass(f, 'aw-bg__session')[0].fire('click', { detail: 1 });
        eq([calls.select, calls.frame, view.focusStop('bg:e111df78'), view.focusStop('a:e111df78')], [[], [], false, false],
          'Klick auf einen Eintrag tut nichts, keine Detailansicht');
        ui.frameChoices.set('background', false);
        drawBg([bg('e111df78')]);
        eq([stopKeys(), one(f, 'aw-frame__body').hidden, stopEl('f:background').attrs['aria-expanded'], text(f, 'aw-frame__arrow') === ICONS.chevronRight],
          [['f:main', 'a:a', 'f:background'], true, 'false', true], 'zugeklappt: Kopf bleibt, Körper verborgen');
        stopEl('f:background').fire('click', { detail: 1 });
        eq(calls.frame, [['background', true]], 'Kopf meldet die Wahl wie jeder Rahmen');
        """);

    [Fact]
    public void Hintergrund_Texte_nur_als_Text() => Check(Background + """
        drawBg([bg('<b>x</b>', { jobId: '<b>x</b>', state: 'waiting', attention: { kind: 'question', summary: '<i>Weiter?</i>' } })]);
        const item = byClass(frameEl('background'), 'aw-bg__session')[0];
        eq(item.dataset.key, 'bg:<b>x</b>', 'Schlüssel als Text im data-key');
        eq(text(item, 'aw-bg__title'), 'Hintergrund-Sitzung ohne Kurzkennung', 'ungültige Kurzkennung erscheint nie als Kennung');
        eq(plainWords(text(item, 'aw-bg__attention')), 'Frage: <i>Weiter?</i>', 'Wartegrund als Text');
        eq(walk(frameEl('background'), n => n.tagName === 'B' || n.tagName === 'I').length, 0, 'kein Markup aus den Daten');
        """);

    [Fact]
    public void Liste_und_Hintergrund_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-window-view.js", "agent-window-groups.js", "agent-states.js", "icons.js")
        .Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + Background + """
        ui.view = 'list';
        ui.selectedId = 'a';
        draw([agent('a', { started: 0, description: 'Search', recent: ['Read x.cs'], changedFiles: 2, messageCount: 3, contextTokens: 1000, outputTokens: 100 }),
          sub('s1', 'a', { started: 1 }), sub('s', 'zz-alt', { started: 2 })]);
        const cell = (id, cls) => text(tileOf(id), cls);
        eq([plainWords(cell('a', 'aw-row__marks')), cell('a', 'aw-row__tokens'), cell('s1', 'aw-row__kind'), cell('s', 'aw-row__origin')],
          ['2 files 3 messages', '1k context · ↓ 100', 'Subagent of a · Opus 5.5', 'started by zz-alt'], 'Zeile');
        eq(text(frameEl('main'), 'aw-frame__title'), 'Main session started', 'Titel der Hauptsitzung');
        const perm = { kind: 'permission', tool: 'Bash', summary: 'ls', since: iso(200) };
        drawBg([bg('e111df78', { agents: 2 }), bg('s:bg-2', { jobId: null, state: 'waiting', agents: 1, attention: perm, lastActivity: iso(240) })], [agent('a')]);
        const f = frameEl('background');
        eq([text(f, 'aw-frame__title'), one(f, 'aw-bg').attrs['aria-label']], ['Background', 'Background sessions'], 'Rahmen Hintergrund');
        eq(byClass(f, 'aw-bg__session').map(n => text(n, 'aw-bg__meta')), [`2 agents · last active ${hm(300)}`, `1 agent · last active ${hm(240)}`], 'letzte Aktivität');
        const shown = [text(f, 'aw-frame__counts'), ...byClass(f, 'aw-bg__meta').map(n => n.textContent)];
        eq(shown.every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
