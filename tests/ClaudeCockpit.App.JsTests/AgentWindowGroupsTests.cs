// AgentWindowGroupsTests.cs – Tests für agent-window-groups.js (Rahmen und Familien des Agentenfensters)
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentWindowGroupsTests
{
    private static void Check(string body) => JsModule.Load("agent-window-groups.js").Check(Prelude + body);

    private const string Prelude = """
        const BASE = Date.parse('2026-10-21T10:00:00Z');
        const iso = s => new Date(BASE + s * 1000).toISOString().replace('.000Z', 'Z');
        const at = v => (typeof v === 'number' ? iso(v) : v);
        const L = (h, m) => new Date(2026, 9, 21, h, m).toISOString();
        const NOW = BASE + 600 * 1000;   // 10:10 UTC
        const agent = (id, f = {}) => ({ id, kind: 'subagent', name: id, description: '', state: 'running', currentSession: true,
            callerId: null, workflowKey: null, teamKey: null, attention: null, lastText: null, recent: [], ...f,
            started: at(f.started ?? 0), finished: f.finished == null ? null : at(f.finished) });
        const sub = (id, callerId, f = {}) => agent(id, { callerId, ...f });
        const K = 'session-2ccd1790#1';
        const tm = (id, f = {}) => agent(id, { kind: 'teammate', teamKey: K, color: 'blue', ...f });
        const wa = (id, f = {}) => agent(id, { kind: 'workflow-agent', workflowKey: 'w1', ...f });
        const gate = (f = {}) => ({ index: 0, title: 'Gate', detail: null, state: 'running', total: 1, done: 0, agentIds: [], ...f });
        const runOf = (gates, f = {}) => ({ key: 'w1', name: 'review', runId: 'wf_1', state: 'running', agentCount: 1, doneCount: 0,
            gates, sessionId: 's1', currentSession: true, ...f, started: at(f.started ?? 0), finished: f.finished == null ? null : at(f.finished) });
        const team = (f = {}) => ({ key: K, name: 'session-2ccd1790', members: [], tasks: null, ended: false, currentSession: true, ...f });
        const TASKS = { items: [], allDone: false, total: 0 };
        const snap = (agents, workflows = []) => ({ agents, workflows });
        const ui = (f = {}) => ({ view: 'tiles', selectedId: null, frameChoices: new Map(), doneExpanded: new Set(), gateChoices: {},
            hoverFrame: null, finalSince: new Map(), collapseDoneMs: 30000, idleExpanded: new Set(), idleSince: new Map(), ...f });
        const frames = (agents, f = {}, workflows = [], teams = null, now = NOW) => buildFrames(snap(agents, workflows), teams, ui(f), now);
        const place = (agents, runs = [], teams = null) => placeAgents(agents, runs, teams);
        const keysOf = list => list.map(frame => frame.key);
        const ids = frame => frame.families.map(family => family.members.map(m => m.id));
        const frameOf = (list, key) => list.find(frame => frame.key === key);

        """;

    [Fact]
    public void Ordner_der_Sitzung() => Check("""
        // UX Teil 3, Task 4 (R0-1): letzter Teil des Pfads für die Unterzeile des Kopfs.
        eq(windowFolder('C:\\work\\Werkbank\\'), 'Werkbank', 'Trenner am Ende zählt nicht');
        eq(windowFolder('C:\\work\\Werkbank'), 'Werkbank', 'ohne Trenner am Ende');
        eq(windowFolder('C:\\'), 'C:\\', 'Laufwerkswurzel bleibt');
        eq(windowFolder('/home/x/proj'), 'proj', 'Schrägstriche');
        eq([windowFolder(''), windowFolder(null), windowFolder(undefined)], ['', '', ''], 'ohne Pfad leer');
        """);

    [Fact]
    public void Subagent_der_Hauptsitzung_im_Rahmen_Hauptsitzung() => Check("""
        eq(place([agent('a')]).get('a'), { frame: 'main', inner: null, gate: null, rootId: 'a', depth: 0, unknownCaller: null }, 'Platz');
        const f = frames([agent('a')]);
        eq(keysOf(f), ['main'], 'nur „Hauptsitzung hat gestartet“');
        eq([f[0].kind, f[0].expanded, ids(f[0])], ['main', true, [['a']]], 'Rahmen');
        eq(f[0].families[0], { rootId: 'a', members: [{ id: 'a', depth: 0, indent: 0, callerName: null, color: null }] }, 'Familie');
        eq([f[0].gates, f[0].done, f[0].run, f[0].runNumber, f[0].runLine, f[0].team, f[0].inner],
           [null, null, null, null, null, null, null], 'keine Felder für Lauf, Team oder innere Rahmen');
        eq(f[0].counts, [{ state: 'running', count: 1 }], 'Zähler');
        """);

    [Fact]
    public void Team_mit_zwei_Teammates_und_Subagent_eingerückt() => Check("""
        const list = [tm('alpha', { started: 0 }), tm('beta', { started: 5 }), sub('s', 'alpha', { started: 10 })];
        eq(place(list).get('s'), { frame: `team:${K}`, inner: null, gate: null, rootId: 'alpha', depth: 1, unknownCaller: null },
           'Subagent eines Teammates im Team-Rahmen');
        const f = frames(list, {}, [], { teams: [team()], sessionTasks: null, version: 3 });
        eq(keysOf(f), [`team:${K}`], 'kein Rahmen Hauptsitzung');
        eq(ids(f[0]), [['alpha', 's'], ['beta']], 'Familien');
        eq(f[0].families[0].members[1], { id: 's', depth: 1, indent: 1, callerName: 'alpha', color: null }, 'eingerückt mit Aufrufer');
        eq([f[0].kind, f[0].team.key, f[0].families[0].members[0].color], ['team', K, 'blue'], 'Team und Farbe');
        """);

    [Fact]
    public void Familien_im_Team_in_Eintrittsfolge() => Check("""
        // L-B15: joined → started → id wie die Seitenleiste; die Farbe aus dem Team, wenn dem Agenten eine fehlt.
        const list = [tm('alpha', { started: 0 }), tm('beta', { started: 5 }), tm('gamma', { started: 7, color: null })];
        const t = team({ members: [
          { agentId: 'beta', name: 'beta', color: 'green', joined: iso(-10) },
          { agentId: 'alpha', name: 'alpha', color: 'blue', joined: iso(-5) },
          { agentId: 'gamma', name: 'gamma', color: 'red', joined: iso(1) }] });
        const f = frames(list, {}, [], [t]);
        eq(ids(f[0]), [['beta'], ['alpha'], ['gamma']], 'nach joined, nicht nach Start');
        eq(f[0].families.map(x => x.members[0].color), ['blue', 'blue', 'red'], 'eigene Farbe geht vor, sonst die des Teams');
        eq(ids(frames(list)[0]), [['alpha'], ['beta'], ['gamma']], 'ohne Team-Nachricht nach Start');
        """);

    [Fact]
    public void Kette_über_vier_Ebenen_gekappt() => Check("""
        const list = [agent('a', { started: 0 }), sub('b', 'a', { started: 1 }), sub('c', 'b', { started: 2 }),
                      sub('d', 'c', { started: 3 }), sub('e', 'd', { started: 4 })];
        eq([place(list).get('e').rootId, place(list).get('e').depth], ['a', 4], 'Tiefe 4');
        eq(frames(list)[0].families[0].members.map(m => [m.id, m.depth, m.indent, m.callerName]),
           [['a', 0, 0, null], ['b', 1, 1, 'a'], ['c', 2, 2, 'b'], ['d', 3, 3, 'c'], ['e', 4, 3, 'd']], 'Einrückung bis zur dritten Ebene');
        eq(MAX_INDENT, 3, 'Grenze');
        // Nachkommen nach Startzeit, jeweils direkt unter ihrem Aufrufer (Tiefensuche)
        const tree = [agent('r', { started: 0 }), sub('b', 'r', { started: 2 }), sub('x', 'r', { started: 1 }), sub('y', 'x', { started: 3 })];
        eq(ids(frames(tree)[0]), [['r', 'x', 'y', 'b']], 'Kinder unter ihrem Aufrufer');
        """);

    [Fact]
    public void Unbekannter_Aufrufer_oben_mit_Kennung() => Check("""
        const list = [sub('x', 'x9'), tm('t', { callerId: 'zz', teamKey: null, started: 1 })];
        eq(place(list).get('x'), { frame: 'main', inner: null, gate: null, rootId: 'x', depth: 0, unknownCaller: 'x9' }, 'oben mit Kennung');
        eq([place(list).get('t').frame, place(list).get('t').unknownCaller], ['main', null],
           'Teammate ohne Team: Wurzel in main, Aufrufer nur im Kopf der Detailansicht');
        eq(ids(frames(list)[0]), [['x'], ['t']], 'beide Wurzeln');
        """);

    [Fact]
    public void Kreis_hängt_nicht() => Check("""
        const list = [sub('a', 'b', { started: 0 }), sub('b', 'a', { started: 1 }), sub('c', 'a', { started: 2 }), sub('d', 'd', { started: 3 })];
        const p = place(list);
        eq(['a', 'b', 'c', 'd'].map(id => [p.get(id).rootId, p.get(id).depth]), [['a', 0], ['b', 0], ['a', 1], ['d', 0]],
           'Kreis: beide Wurzeln; c unter a; d ruft sich selbst');
        eq(ids(frames(list)[0]), [['a', 'c'], ['b'], ['d']], 'jeder genau einmal');
        """);

    [Fact]
    public void Subagent_eines_Workflow_Agenten_im_Gate_des_Laufs() => Check("""
        const run = runOf([gate({ index: 0, agentIds: ['w'] }), gate({ index: 1, title: 'Bericht', state: 'pending', total: 2 })]);
        const list = [wa('w', { started: 0 }), sub('s', 'w', { started: 5 }), wa('v', { started: 6 }), wa('x', { workflowKey: 'w9', started: 7 })];
        const p = place(list, [run]);
        eq(p.get('s'), { frame: 'run:w1', inner: null, gate: '0', rootId: 'w', depth: 1, unknownCaller: null }, 'im Gate des Laufs');
        eq([p.get('v').gate, p.get('x').frame, p.get('x').gate], ['-1', 'main', null], 'ohne Gate unter −1; ohne bekannten Lauf in main');
        const f = frames(list, {}, [run]);
        eq(keysOf(f), ['main', 'run:w1'], 'Rahmen');
        const r = frameOf(f, 'run:w1');
        eq(r.gates.map(g => [g.key, g.families.map(x => x.members.map(m => m.id))]), [['0', [['w', 's']]], ['1', []], ['-1', [['v']]]],
           'Gates mit Familien, „Ohne Gate“ zuletzt');
        eq([r.gates[0].expanded, r.gates[1].view.label, r.gates[1].expanded, r.gates[2].view.title, r.gates[2].expanded],
           [true, 'noch nicht begonnen', false, 'Ohne Gate', true], 'Regeln des Workflow-Fensters');
        eq([r.kind, r.families, r.done, r.run.key, r.runNumber, r.runLine], ['run', [], null, 'w1', 1, null], 'Familien stehen in den Gates');
        eq(r.gates[0].families[0].members[1].callerName, 'w', 'Aufrufer des Subagenten');
        """);

    [Fact]
    public void Kind_aus_anderer_Sitzung_folgt_der_Wurzel() => Check("""
        const a = [agent('r', { started: 0 }), sub('c', 'r', { currentSession: false, started: 1 })];
        eq([place(a).get('c').frame, keysOf(frames(a))], ['main', ['main']], 'Kind aus früherer Sitzung bei seiner Wurzel');
        const b = [agent('o', { currentSession: false }), sub('n', 'o', { currentSession: true, started: 1 })];
        eq([place(b).get('n').frame, place(b).get('n').inner], ['earlier', 'main'], 'die Sitzung der Wurzel zählt');
        const f = frames(b);
        eq(keysOf(f), ['earlier'], 'nur „Frühere Sitzung“');
        eq([f[0].kind, f[0].families, f[0].inner.map(x => [x.key, x.kind]), ids(f[0].inner[0])],
           ['earlier', [], [['earlier/main', 'main']], [['o', 'n']]], 'innen gleich gegliedert (L-B3)');
        """);

    [Fact]
    public void Rahmenfolge_und_neueste_oben() => Check("""
        const K2 = 'team-2#1';
        const list = [agent('m', { started: 0 }), tm('t1', { started: 10 }), tm('t2', { teamKey: K2, started: 20 }),
                      wa('a1', { started: 1 }), wa('a2', { workflowKey: 'w2', started: 31 }),
                      agent('e', { currentSession: false, started: 2 }), tm('t3', { teamKey: 'alt#1', currentSession: false, started: 3 }),
                      wa('a3', { workflowKey: 'w3', started: 4 })];
        const runs = [runOf([], { key: 'w1', started: 0 }), runOf([], { key: 'w2', started: 30 }),
                      runOf([], { key: 'w3', started: 3, currentSession: false })];
        const f = frames(list, {}, runs);
        eq(keysOf(f), ['main', `team:${K2}`, `team:${K}`, 'run:w2', 'run:w1', 'earlier'], 'Hauptsitzung, Teams, Läufe, Frühere Sitzung');
        eq(keysOf(frameOf(f, 'earlier').inner), ['earlier/main', 'earlier/team:alt#1', 'earlier/run:w3'], 'innen dieselbe Folge');
        """);

    [Fact]
    public void Rahmen_nur_mit_Inhalt() => Check("""
        eq([frames([]), buildFrames(null, null, ui(), NOW), buildFrames(snap([]), null, null, NOW)], [[], [], []], 'ohne alles kein Rahmen');
        const f = frames([], {}, [runOf([gate({ state: 'pending' })])], [team({ tasks: TASKS }), team({ key: 'leer#1' })]);
        eq(keysOf(f), [`team:${K}`, 'run:w1'], 'Team nur aus Aufgaben (wie 2c) und Lauf ohne Agenten (L-B14); Team ohne beides nicht');
        eq([f[0].families, f[0].team.key, f[0].counts], [[], K, []], 'Team-Rahmen ohne Mitglieder');
        eq(f[1].gates.map(g => [g.key, g.view.icon, 'symbol' in g.view, g.families]), [['0', 'pending', false, []]], 'Gate „noch nicht begonnen“');
        // Ein Team ohne Mitglieder steht als neuestes oben, untereinander in der Folge von `teams`.
        const g = frames([tm('x', { teamKey: 'alt#1' })], {}, [], [team({ key: 'b#1', tasks: TASKS }), team({ key: 'a#1', tasks: TASKS })]);
        eq(keysOf(g), ['team:b#1', 'team:a#1', 'team:alt#1'], 'ohne Mitglieder oben in der Folge von teams');
        """);

    [Fact]
    public void Zähler_zählen_Nachkommen() => Check("""
        const list = [agent('a', { started: 0 }), sub('s1', 'a', { state: 'done', started: 1, finished: 2 }), sub('s2', 's1', { state: 'waiting', started: 3 })];
        eq(frames(list)[0].counts, [{ state: 'waiting', count: 1 }, { state: 'running', count: 1 }, { state: 'done', count: 1 }], 'alle Glieder');
        const old = [agent('o', { currentSession: false, state: 'done', finished: 1 }), wa('w', { state: 'error', finished: 1 })];
        const f = frames(old, {}, [runOf([], { currentSession: false, state: 'done', finished: 2 })]);
        eq(f.map(x => [x.key, x.counts]), [['earlier', [{ state: 'done', count: 1 }, { state: 'error', count: 1 }]]],
           'Frühere Sitzung über alle inneren Rahmen, auch eingeklappte');
        eq(f[0].inner.map(x => [x.key, x.counts]), [['earlier/main', [{ state: 'done', count: 1 }]], ['earlier/run:w1', [{ state: 'error', count: 1 }]]],
           'innere Rahmen je für sich');
        """);

    [Fact]
    public void Familie_klappt_erst_ein_wenn_alle_fertig() => Check("""
        const running = [agent('alpha', { state: 'done', finished: 0 }), sub('c', 'alpha', { state: 'running', started: 1 })];
        let m = frames(running)[0];
        eq([ids(m), m.done], [[['alpha', 'c']], null], 'Kind läuft: nichts klappt ein');
        const done = [agent('alpha', { state: 'done', finished: 0 }), sub('c', 'alpha', { state: 'done', started: 1, finished: 570 })];
        m = frames(done)[0];
        eq([ids(m), m.done], [[['alpha', 'c']], null], 'genau collapseDoneMs nach dem letzten Ende: noch nicht (strikt größer, L-B16)');
        m = frames(done, {}, [], null, NOW + 1)[0];
        eq([ids(m), m.done], [[], { count: 1, names: ['alpha'], more: false, expanded: false }], 'danach eingeklappt');
        eq(m.counts, [{ state: 'done', count: 2 }], 'Zähler zählen Eingeklappte');
        const noEnd = [agent('alpha', { state: 'done', finished: 0 }), sub('c', 'alpha', { state: 'stopped', started: 1 })];
        eq(frames(noEnd)[0].done, null, 'ohne Ende und ohne finalSince bleibt sie stehen');
        eq(frames(noEnd, { finalSince: new Map([['c', NOW - 31000]]) })[0].done.count, 1, 'finalSince je Kennung');
        eq(frames(noEnd, { finalSince: { c: NOW - 31000 } })[0].done.count, 1, 'finalSince auch als Objekt');
        eq(frames(noEnd, { finalSince: new Map([['c', NOW - 29000]]) })[0].done, null, 'finalSince: Frist noch nicht um');
        eq(frames(done, { collapseDoneMs: 0 }, [], null, NOW + 1)[0].done, null, 'collapseDoneMs 0 = nie');
        """);

    [Fact]
    public void Fehler_klappt_nie_von_selbst_ein() => Check("""
        const list = [agent('alpha', { state: 'done', finished: 0 }), sub('c', 'alpha', { state: 'error', started: 1, finished: 1 })];
        const m = frames(list, {}, [], null, NOW + 3600000)[0];
        eq([ids(m), m.done], [[['alpha', 'c']], null], 'Familie mit Fehler bleibt stehen');
        """);

    [Fact]
    public void Gewählte_Familie_und_Maus_halten_offen() => Check("""
        const list = [agent('a', { state: 'done', finished: 0 }), sub('c', 'a', { state: 'done', started: 1, finished: 1 }),
                      agent('b', { state: 'done', started: 2, finished: 2 })];
        eq(frames(list)[0].done.count, 2, 'ohne Auswahl beide eingeklappt');
        let m = frames(list, { selectedId: 'c' })[0];
        eq([ids(m), m.done.names], [[['a', 'c']], ['b']], 'ein gewähltes Glied hält seine Familie');
        m = frames(list, { hoverFrame: 'main' })[0];
        eq([ids(m), m.done], [[['a', 'c'], ['b']], null], 'Maus über dem Rahmen (ohne hoverSince): nichts klappt ein');
        eq(frames(list, { hoverFrame: 'run:w1' })[0].done.count, 2, 'Maus über einem anderen Rahmen');
        """);

    [Fact]
    public void Maus_hält_Einklappen_an_ohne_Eingeklapptes_aufzuklappen() => Check("""
        // Seit hoverSince ist die Maus über dem Rahmen: was davor schon einklappte, bleibt zu; was danach fällig wird, wartet.
        const list = [agent('a', { state: 'done', finished: 0 }), sub('c', 'a', { state: 'done', started: 1, finished: 1 }),
                      agent('b', { state: 'done', started: 2, finished: 2 }), agent('d', { state: 'done', started: 3, finished: 580 })];
        let m = frames(list, { hoverFrame: 'main', hoverSince: NOW - 1000 }, [], null, NOW + 60000)[0];
        eq([ids(m), m.done.names], [[['d']], ['a', 'b']], 'Eingeklapptes bleibt zu, d wartet');
        m = frames(list, {}, [], null, NOW + 60000)[0];
        eq([ids(m), m.done.names], [[], ['a', 'b', 'd']], 'Maus weg: auch d');
        """);

    [Fact]
    public void Gewählte_Kachel_hält_Frühere_Sitzung_offen() => Check("""
        const list = [agent('n', { started: 5 }), agent('o', { currentSession: false })];
        eq(frames(list).map(x => [x.key, x.expanded]), [['main', true], ['earlier', false]], 'Frühere Sitzung anfangs zu');
        eq(frameOf(frames(list, { selectedId: 'o' }), 'earlier').expanded, true, 'gewählte Kachel darin hält sie offen');
        eq(frameOf(frames(list, { selectedId: 'o', frameChoices: new Map([['earlier', false]]) }), 'earlier').expanded, false,
           'ausdrückliche Wahl „zu“ gewinnt gegen die Auswahl (L-B17)');
        eq(frameOf(frames(list, { frameChoices: new Map([['earlier', true]]) }), 'earlier').expanded, true, 'von Hand aufgeklappt');
        """);

    [Fact]
    public void Nach_clear_eigene_Schlüssel_für_frühere_Hauptsitzung() => Check("""
        // L-B3: nach /clear gibt es main und earlier/main; eine Wahl für den einen klappt den anderen nicht.
        const list = [agent('n', { started: 5 }), agent('o', { currentSession: false })];
        let f = frames(list, { frameChoices: new Map([['earlier', true], ['earlier/main', false]]) });
        eq([frameOf(f, 'main').expanded, frameOf(f, 'earlier').expanded, frameOf(f, 'earlier').inner.map(x => [x.key, x.expanded])],
           [true, true, [['earlier/main', false]]], 'Wahl für earlier/main');
        f = frames(list, { frameChoices: new Map([['main', false]]) });
        eq([frameOf(f, 'main').expanded, frameOf(f, 'earlier').inner[0].expanded], [false, true], 'Wahl für main trifft earlier/main nicht');
        const done = [agent('n', { state: 'done', started: 5, finished: 5 }), agent('o', { currentSession: false, state: 'done', finished: 0 })];
        f = frames(done, { doneExpanded: new Set(['main']) });
        eq([frameOf(f, 'main').done.expanded, frameOf(f, 'earlier').inner[0].done.expanded], [true, false], 'doneExpanded je Schlüssel');
        f = frames(done, { hoverFrame: 'earlier' });
        eq([frameOf(f, 'main').done.count, frameOf(f, 'earlier').inner[0].done], [1, null], 'Maus über „Frühere Sitzung“ hält die inneren Rahmen');
        f = frames(done, { hoverFrame: 'earlier/main' });
        eq([frameOf(f, 'main').done.count, frameOf(f, 'earlier').inner[0].done], [1, null], 'Maus über dem inneren Rahmen');
        """);

    [Fact]
    public void Namen_nach_drei_gekürzt() => Check("""
        const list = ['a', 'b', 'c', 'd'].map((id, i) => agent(id, { state: 'done', started: 3 - i, finished: 3 - i }));
        eq(frames(list)[0].done, { count: 4, names: ['d', 'c', 'b'], more: true, expanded: false }, 'drei Namen in Startfolge, dann mehr (L-B20)');
        eq(frames(list.slice(0, 3))[0].done, { count: 3, names: ['c', 'b', 'a'], more: false, expanded: false }, 'drei: kein mehr');
        const plain = ['a', 'b', 'c', 'd'].map((id, i) => agent(id, { state: 'done', started: i, finished: i }));
        eq(frames(plain)[0].done, { count: 4, names: ['a', 'b', 'c'], more: true, expanded: false }, 'Planfall');
        """);

    [Fact]
    public void Aufgeklappte_Fertige_bleiben_an_ihrem_Platz() => Check("""
        const list = [agent('a', { state: 'done', finished: 0 }), agent('b', { started: 1 }), agent('c', { state: 'done', started: 2, finished: 2 })];
        eq(ids(frames(list)[0]), [['b']], 'zu: nur die laufende');
        const m = frames(list, { doneExpanded: new Set(['main']) })[0];
        eq([ids(m), m.done], [[['a'], ['b'], ['c']], { count: 2, names: ['a', 'c'], more: false, expanded: true }],
           'aufgeklappt: an ihrem Platz, done bleibt für „einklappen“');
        """);

    [Fact]
    public void In_der_Liste_klappt_nichts_ein() => Check("""
        const list = [agent('a', { state: 'done', finished: 0 }), wa('w', { state: 'done', finished: 3 })];
        const run = runOf([gate({ state: 'done', agentIds: ['w'], done: 1 })], { state: 'done', finished: 5, doneCount: 1 });
        const f = frames(list, { view: 'list' }, [run]);
        eq(f.map(x => [x.key, x.expanded, x.done]), [['main', true, null], ['run:w1', true, null]], 'weder Familie noch Lauf');
        eq([ids(f[0]), f[1].gates[0].done, typeof f[1].runLine], [[['a']], null, 'string'], 'fertige ausgeschrieben, Laufzeile bleibt');
        const t = frames(list, {}, [run]);
        eq([ids(t[0]), t[1].expanded], [[], false], 'in den Kacheln schon');
        """);

    [Fact]
    public void Fertiger_Lauf_als_Zeile_mit_Fehler_offen() => Check("""
        const run = runOf([gate({ index: 0, state: 'done', total: 7, done: 7, agentIds: ['w'] })],
                          { state: 'done', started: L(14, 2), finished: L(14, 19), agentCount: 7, doneCount: 7 });
        const ok = [wa('w', { state: 'done', started: L(14, 3), finished: L(14, 18) })];
        const msOf = (h, m) => new Date(2026, 9, 21, h, m).getTime();
        const later = msOf(14, 30);
        let f = frames(ok, {}, [run], null, later);
        eq([f[0].key, f[0].expanded, f[0].runLine], ['run:w1', false, 'Workflow review · Lauf 1 · 7/7 · 14:02–14:19'], 'fertiger Lauf als Zeile');
        eq(runLineText({ ...run, state: 'stopped' }, [run]), 'Workflow review · Lauf 1 · 7/7 · 14:02–14:19', 'gestoppt');
        eq([runLineText({ ...run, state: 'stopped' }, [run]).startsWith('Workflow '), f[0].runLine.startsWith('Workflow ')], [true, true], 'Zeile trägt nur Wörter, das Zustandswort setzt die Ansicht');
        f = frames([wa('w', { state: 'error', started: L(14, 3), finished: L(14, 18) })], {}, [run], null, later);
        eq([f[0].expanded, f[0].runLine], [true, null], 'mit Fehler offen');
        f = frames(ok, {}, [{ ...run, state: 'error' }], null, later);
        eq([f[0].expanded, f[0].runLine], [true, null], 'Lauf mit Fehler offen');
        eq(frames(ok, { selectedId: 'w' }, [run], null, later)[0].expanded, true, 'die Auswahl hält ihn offen (L-B17)');
        eq(frames(ok, { selectedId: 'w', frameChoices: new Map([['run:w1', false]]) }, [run], null, later)[0].expanded, false, 'Wahl „zu“ gewinnt');
        eq(frames(ok, { frameChoices: new Map([['run:w1', true]]) }, [run], null, later)[0].expanded, true, 'von Hand aufgeklappt');
        eq(frames(ok, { hoverFrame: 'run:w1', hoverSince: msOf(14, 10) }, [run], null, later)[0].expanded, true, 'unter der Maus fertig geworden: wartet');
        eq(frames(ok, { hoverFrame: 'run:w1', hoverSince: msOf(14, 20) }, [run], null, later)[0].expanded, false, 'war schon Zeile: bleibt Zeile');
        eq(frames(ok, { hoverFrame: 'run:w1' }, [run], null, later)[0].expanded, true, 'ohne hoverSince wartet er');
        """);

    [Fact]
    public void Fertiger_Lauf_wird_erst_nach_der_Frist_zur_Zeile() => Check("""
        const run = runOf([gate({ index: 0, state: 'done', agentIds: ['w'], done: 1 })],
                          { state: 'done', started: L(14, 2), finished: L(14, 19), doneCount: 1 });
        const ok = [wa('w', { state: 'done', started: L(14, 3), finished: L(14, 18) })];
        const msOf = (h, m, sec = 0) => new Date(2026, 9, 21, h, m, sec).getTime();
        const r = frames(ok, {}, [run], null, msOf(14, 19, 20))[0];
        eq([r.expanded, typeof r.runLine], [true, 'string'], 'innerhalb der Frist offen, Zeile schon gesetzt');
        eq(frames(ok, {}, [run], null, msOf(14, 19, 30))[0].expanded, true, 'genau die Frist: noch offen (strikt)');
        eq(frames(ok, {}, [run], null, msOf(14, 19, 31))[0].expanded, false, 'danach Zeile');
        const noEnd = { ...run, finished: null };
        eq(frames(ok, {}, [noEnd], null, msOf(14, 18, 20))[0].expanded, true, 'ohne finished zählt das späteste Ende der Glieder: offen');
        eq(frames(ok, {}, [noEnd], null, msOf(14, 18, 40))[0].expanded, false, 'danach Zeile');
        """);

    [Fact]
    public void Ohne_Frist_bleibt_der_Lauf_offen() => Check("""
        const run = runOf([gate({ index: 0, state: 'done', agentIds: ['w'], done: 1 })],
                          { state: 'done', started: L(14, 2), finished: L(14, 19), doneCount: 1 });
        const ok = [wa('w', { state: 'done', started: L(14, 3), finished: L(14, 18) })];
        const r = frames(ok, { collapseDoneMs: 0 }, [run], null, new Date(2026, 9, 21, 20, 0).getTime())[0];
        eq([r.expanded, typeof r.runLine], [true, 'string'], 'collapseDoneMs 0: nie Zeile');
        """);

    [Fact]
    public void Mitgliederzahl_zählt_Wurzeln_auch_eingeklappte() => Check("""
        const list = [tm('alpha', { started: 0, state: 'done', finished: 1 }), tm('beta', { started: 5 }),
                      sub('s1', 'alpha', { started: 6, state: 'done', finished: 7 }), sub('s2', 'beta', { started: 8 }), sub('s3', 'beta', { started: 9 })];
        const t = frameOf(frames(list, {}, [], [team()]), `team:${K}`);
        eq([t.rootCount, t.families.length, t.done.count], [2, 1, 1], 'alpha eingeklappt, trotzdem 2 Mitglieder');
        const main = frames([agent('a'), agent('b'), sub('c', 'a')])[0];
        eq(main.rootCount, 2, 'main: Wurzeln, nicht Glieder');
        const run = runOf([gate({ index: 0, agentIds: ['w'] }), gate({ index: 1, agentIds: ['v'] })]);
        const r = frameOf(frames([wa('w'), wa('v'), sub('s', 'w')], {}, [run]), 'run:w1');
        eq(r.rootCount, 2, 'Lauf über alle Gates');
        const e = frames([agent('o', { currentSession: false }), agent('p', { currentSession: false }), agent('q')])
          .find(x => x.key === 'earlier');
        eq([e.rootCount, e.inner[0].rootCount], [2, 2], 'earlier: Summe der inneren');
        """);

    [Fact]
    public void Subagent_eines_Workflow_Agenten_mit_Laufschlüssel_eingerückt() => Check("""
        const run = runOf([gate({ index: 0, agentIds: ['w1a'] })]);
        const list = [wa('w1a', { started: 0 }), wa('w2', { started: 5, callerId: 'w1a' })];
        const p = place(list, [run]);
        eq(p.get('w2'), { frame: 'run:w1', inner: null, gate: '0', rootId: 'w1a', depth: 1, unknownCaller: null }, 'Glied der Familie im Gate');
        const r = frameOf(frames(list, {}, [run]), 'run:w1');
        eq(r.gates[0].families.map(x => x.members.map(m => m.id)), [['w1a', 'w2']], 'eine Familie');
        eq([r.gates[0].families[0].members[1].depth, r.gates[0].families[0].members[1].callerName], [1, 'w1a'], 'eingerückt, Aufrufer genannt');
        // Gegenfälle: Hauptsitzung, Agent ohne bzw. mit anderem Laufschlüssel → Wurzel im Lauf
        const other = [agent('x', { started: 0 }), agent('y', { started: 0, workflowKey: 'w9', kind: 'workflow-agent' }),
                       wa('a', { started: 1, callerId: 'x' }), wa('b', { started: 2, callerId: 'y' }), wa('c', { started: 3 })];
        const q = place(other, [run]);
        eq(['a', 'b', 'c'].map(id => [q.get(id).frame, q.get(id).rootId, q.get(id).depth]),
           [['run:w1', 'a', 0], ['run:w1', 'b', 0], ['run:w1', 'c', 0]], 'weiter Wurzeln');
        """);

    [Fact]
    public void Laufnummer_je_Name_und_Sitzung() => Check("""
        const r1 = runOf([], { key: 'w1', started: L(13, 0) }), r2 = runOf([], { key: 'w2', started: L(13, 10) });
        const r3 = runOf([], { key: 'w3', name: 'andere', started: L(13, 5) }), r4 = runOf([], { key: 'w4', sessionId: 's2', started: L(13, 3) });
        const all = [r2, r4, r3, r1];
        eq([r1, r2, r3, r4].map(r => runNumber(r, all)), [1, 2, 1, 1], 'je Name und Sitzung nach Start');
        eq(runNumber(r2, [r1]), 2, 'ein Lauf, den die Liste nicht kennt, zählt selbst');
        const live = runOf([], { key: 'w2', started: L(14, 2), agentCount: 3, doneCount: 0 });
        eq(runLineText(live, [r1, live]), 'Workflow review · Lauf 2 · 0/3 · 14:02', 'ohne Ende nur der Beginn');
        """);

    [Fact]
    public void Dringendster_Agent() => Check("""
        const w1 = agent('w1', { state: 'waiting', started: 5, attention: { kind: 'question', tool: null, summary: 'Welche?', since: iso(20) } });
        const w2 = agent('w2', { state: 'waiting', started: 1, attention: { kind: 'permission', tool: 'Bash', summary: 'x', since: iso(10) } });
        const r1 = agent('r1', { started: 2 }), r2 = agent('r2', { started: 8 });
        const d = agent('d', { state: 'done', started: 30, finished: 31 });
        eq(mostUrgent([r1, w1, r2, w2, d]), 'w2', 'wartet vor läuft: frühestes attention.since');
        eq(mostUrgent([r1, r2, d]), 'r2', 'läuft: jüngster Start');
        eq(mostUrgent([agent('i', { state: 'idle', started: 40 }), d]), 'i', 'sonst der jüngste');
        eq([mostUrgent([]), mostUrgent(null)], [null, null], 'leer');
        eq(mostUrgent([w2, agent('n', { state: 'waiting', started: 0 })]), 'n', 'ohne since zählt der Start');
        const old = agent('o', { state: 'waiting', currentSession: false, attention: { since: iso(0) } });
        eq(mostUrgent([old, d]), 'd', 'frühere Sitzung nur, wenn es keine aktuellen gibt (L-B18)');
        eq(mostUrgent([old]), 'o', 'nur frühere: unter allen');
        """);

    [Fact]
    public void Verschwundene_Auswahl_wählt_den_dringendsten() => Check("""
        const a = agent('a', { started: 0 }), b = agent('b', { state: 'waiting', started: 1 });
        eq([chooseSelection('weg', null, [a, b]), mostUrgent([a, b])], ['b', 'b'], 'verschwunden → dringendster');
        eq(chooseSelection('a', 'b', [a, b]), 'a', 'die aktuelle bleibt');
        eq(chooseSelection(null, null, []), null, 'ohne Agenten keine');
        """);

    [Fact]
    public void Letzte_Auswahl_gilt_wenn_vorhanden() => Check("""
        const a = agent('a', { started: 0 }), b = agent('b', { state: 'waiting', started: 1 });
        eq(chooseSelection(null, 'a', [a, b]), 'a', 'gemerkte gilt (P9)');
        eq(chooseSelection(null, 'x', [a, b]), 'b', 'gemerkte fehlt → dringendster');
        eq(chooseSelection('weg', 'a', [a, b]), 'a', 'verschwundene aktuelle → gemerkte');
        """);

    [Fact]
    public void Gestartet_von() => Check("""
        const main = agent('m'), caller = agent('c', { name: 'alpha' }), child = sub('s', 'c'), lost = sub('l', 'x9'), w = wa('w');
        const byId = new Map([main, caller, child, lost, w].map(x => [x.id, x]));
        const runs = [runOf([])];
        eq(startedBy(main, byId, runs), { text: 'Hauptsitzung', agentId: null }, 'Hauptsitzung');
        eq(startedBy(child, byId, runs), { text: 'alpha', agentId: 'c' }, 'Name des Aufrufers');
        eq(startedBy(w, byId, runs), { text: 'Workflow review', agentId: null }, 'Workflow');
        eq(startedBy(lost, byId, runs), { text: 'x9', agentId: null }, 'unbekannt: Kennung');
        eq(startedBy(wa('v', { workflowKey: 'w9' }), byId, runs), { text: 'Workflow', agentId: null }, 'Workflow-Agent ohne bekannten Lauf');
        eq(startedBy(tm('t', { callerId: 'c' }), byId, runs), { text: 'alpha', agentId: 'c' }, 'Teammate: Aufrufer im Kopf');
        eq(startedBy(null, byId, runs), { text: '', agentId: null }, 'ohne Agent');
        """);

    [Fact]
    public void Gestartet_von_Agent_desselben_Laufs_führt_zu_ihm() => Check("""
        // K3: Ruft ein Agent desselben Laufs ihn auf, steht er unter diesem – der Kopf nennt den Aufrufer mit Link zurück.
        const w1 = wa('w1a', { name: 'beta' }), other = agent('y', { workflowKey: 'w9', kind: 'workflow-agent' }), m = agent('c', { name: 'alpha' });
        const byId = new Map([w1, other, m].map(x => [x.id, x]));
        const runs = [runOf([])];
        eq(startedBy(wa('w2', { callerId: 'w1a' }), byId, runs), { text: 'beta', agentId: 'w1a' }, 'Aufrufer im selben Lauf');
        eq(startedBy(wa('b', { callerId: 'y' }), byId, runs), { text: 'Workflow review', agentId: null }, 'Aufrufer aus anderem Lauf');
        eq(startedBy(wa('a', { callerId: 'c' }), byId, runs), { text: 'Workflow review', agentId: null }, 'Aufrufer ohne Lauf');
        eq(startedBy(wa('u', { callerId: 'fehlt' }), byId, runs), { text: 'Workflow review', agentId: null }, 'unbekannter Aufrufer');
        """);

    [Fact]
    public void Aufrufer_kommt_später_hängt_um() => Check("""
        const before = place([sub('s', 'a', { started: 5 })]).get('s');
        eq([before.rootId, before.depth, before.unknownCaller], ['s', 0, 'a'], 'erst unbekannt: eigene Wurzel mit Kennung');
        const list = [agent('a', { started: 0 }), sub('s', 'a', { started: 5 })];
        const after = place(list).get('s');
        eq([after.rootId, after.depth, after.unknownCaller], ['a', 1, null], 'dann Glied der Familie');
        eq(ids(frames(list)[0]), [['a', 's']], 'hängt um');
        """);

    [Fact]
    public void Team_einer_früheren_Sitzung_in_Frühere_Sitzung() => Check("""
        // L-B4: Platz nach TeamDto.currentSession, ohne TeamDto nach den Mitgliedern; nach /clear bleibt das Team oben (A13).
        const old = [tm('a', { currentSession: false })];
        eq(keysOf(frames(old, {}, [], [team({ currentSession: true })])), [`team:${K}`], 'Team überlebt /clear und bleibt oben');
        const f = frames(old, {}, [], [team({ currentSession: false })]);
        eq([keysOf(f), f[0].inner.map(x => [x.key, x.kind, x.team.key])], [['earlier'], [[`earlier/team:${K}`, 'team', K]]],
           'Team einer früheren Sitzung');
        eq(keysOf(frames(old)), ['earlier'], 'ohne TeamDto: kein Mitglied aktuell');
        eq(keysOf(frames([...old, tm('b', { started: 3 })])), [`team:${K}`], 'ohne TeamDto: ein Mitglied aktuell');
        eq([place(old, [], [team({ currentSession: false })]).get('a').frame, place(old, [], [team({ currentSession: false })]).get('a').inner],
           ['earlier', `team:${K}`], 'placeAgents mit Teams');
        eq(place(old, [], [team({ currentSession: true })]).get('a').frame, `team:${K}`, 'placeAgents: Team oben');
        eq(keysOf(frames([], {}, [], [team({ currentSession: false, tasks: TASKS })])), ['earlier'], 'Team nur aus Aufgaben, früher');
        """);

    [Fact]
    public void Gates_nach_Wahl_und_Auswahl() => Check("""
        const run = runOf([gate({ index: 0, state: 'running', agentIds: ['a'] }), gate({ index: 1, state: 'done', agentIds: ['b'] })]);
        const list = [wa('a'), wa('b', { state: 'done', started: 1, finished: 2 })];
        let r = frames(list, {}, [run])[0];
        eq(r.gates.map(g => [g.key, g.expanded]), [['0', true], ['1', false]], 'laufend offen, fertig zu');
        eq([r.gates[1].done, r.gates[1].families, r.done], [{ count: 1, names: ['b'], more: false, expanded: false }, [], null],
           'fertige je Gate, nicht am Rahmen');
        eq(r.counts, [{ state: 'running', count: 1 }, { state: 'done', count: 1 }], 'Zähler über alle Gates');
        r = frames(list, { selectedId: 'b' }, [run])[0];
        eq([r.gates[1].expanded, r.gates[1].done, r.gates[1].families.length], [true, null, 1], 'Gate mit der Auswahl offen');
        eq(frames(list, { selectedId: 'b', gateChoices: { w1: { '1': false } } }, [run])[0].gates[1].expanded, false, 'Wahl „zu“ gewinnt');
        eq(frames(list, { gateChoices: { w1: { '0': false, '1': true } } }, [run])[0].gates.map(g => g.expanded), [false, true], 'Wahl des Nutzers');
        r = frames(list, { doneExpanded: new Set(['run:w1:1']) }, [run])[0];
        eq([r.gates[1].families.length, r.gates[1].done.expanded], [1, true], 'Fertige eines Gates über ‹Rahmen›:‹Gate› aufgeklappt');
        """);

    [Fact]
    public void Spalten_mindestens_eine() => Check("""
        eq([tileColumns(200, 340), tileColumns(1000, 340), tileColumns(680, 340), tileColumns(679, 340)], [1, 2, 2, 1], 'Breite ÷ Mindestbreite');
        eq([tileColumns(0, 340), tileColumns(500, 0), tileColumns(NaN, 340), tileColumns(500, undefined)], [1, 1, 1, 1], 'mindestens eine');
        """);

    [Fact]
    public void Reihen_einer_Familie() => Check("""
        const h = n => Array(n).fill(66);
        eq([familyRows(h(3), 200, 4, 8), familyRows(h(1), 200, 4, 8), familyRows(h(5), 200, 4, 8), familyRows(h(6), 200, 4, 8)], [2, 1, 2, 3],
          'A7: 410 px → 2; ein Unteragent 270 → 1; fünf 550 → 2; sechs 620 → 3');
        eq([familyRows([204], 200, 4, 8), familyRows([203], 200, 4, 8)], [2, 1], 'genau zwei Kacheln samt Abstand (408) → 2, ein Pixel weniger → 1');
        eq(familyRows(h(5), 120, 4, 8), 3, 'Mindesthöhe 120: oberste Kachel zählt mit 120, 120 + 5 × 70 = 470 → (470 + 8) ÷ 128 → 3');
        eq([familyRows([], 200, 4, 8), familyRows(null, 200, 4, 8), familyRows(h(3), 0, 4, 8), familyRows(h(3), NaN, 4, 8)], [1, 1, 1, 1],
          'ohne Nachkommen oder ungültig: 1');
        eq(familyRows([66, NaN, -5, 66, 66], 200, 4, 8), 2, 'ungültige Höhen zählen als 0 (nur der Abstand bleibt)');
        """);

    [Fact]
    public void Kurzblick_Text() => Check("""
        const q = agent('q', { state: 'waiting', attention: { kind: 'question', tool: null, summary: 'Welche Datei?', since: iso(1) }, lastText: 'alt' });
        eq(peekText(q, null), 'Welche Datei?', 'wartend: Frage bzw. Freigabe');
        const d = agent('d', { state: 'done', lastText: 'kurz' });
        eq(peekText(d, { summary: d, result: 'Ergebnis in voller Länge' }), 'Ergebnis in voller Länge', 'fertig: Ergebnis der Detailansicht');
        eq(peekText(d, null), 'kurz', 'ohne Detail: letzter Text');
        eq(peekText(d, { summary: { id: 'anderer' }, result: 'fremd' }), 'kurz', 'Detail eines anderen Agenten zählt nicht');
        eq(peekText(agent('r', { lastText: 'läuft noch' }), { summary: { id: 'r' }, result: 'alt' }), 'läuft noch', 'laufend: letzter Text');
        eq([peekText(agent('e'), null), peekText(null, null)], ['', ''], 'sonst leer');
        """);

    // ---------- Rahmen „Hintergrund“ ----------

    private const string Background = """
        const bg = (key, f = {}) => ({ key, jobId: key, state: 'running', agents: 0, since: iso(0), lastActivity: iso(60), attention: null, ...f });
        const withBg = (agents, sessions, workflows = [], f = {}) =>
          buildFrames({ ...snap(agents, workflows), background: { sessions, movedTo: null } }, null, ui(f), NOW);

        """;

    [Fact]
    public void Hintergrund_Rahmen_vor_Frueherer_Sitzung() => Check(Background + """
        const run = runOf([gate({ index: 0, agentIds: ['w'] })]);
        const list = [agent('a'), wa('w', { started: 1 }), agent('o', { currentSession: false, started: 2 })];
        const f = withBg(list, [bg('e111df78'), bg('s:bg-2', { jobId: null, state: 'waiting' })], [run]);
        eq(keysOf(f), ['main', 'run:w1', 'background', 'earlier'], 'Folge: Hauptsitzung, Lauf, Hintergrund, Frühere Sitzung');
        const b = frameOf(f, 'background');
        eq([b.kind, b.expanded, b.rootCount, b.counts, b.families, b.gates, b.done, b.inner],
          ['background', true, 2, null, [], [], null, null], 'Felder des Rahmens');
        eq(b.sessions.map(s => s.key), ['e111df78', 's:bg-2'], 'Sitzungen in der Folge des Hosts');
        eq(keysOf(withBg([], [bg('x1')])), ['background'], 'auch ohne Agenten');
        eq(frameOf(f, 'earlier').inner.map(x => x.key), ['earlier/main'], 'nie innen in „Frühere Sitzung“');
        """);

    [Fact]
    public void Hintergrund_Rahmen_nur_mit_Inhalt() => Check(Background + """
        eq(keysOf(withBg([agent('a')], [])), ['main'], 'ohne Sitzungen kein Rahmen');
        eq(keysOf(frames([agent('a')])), ['main'], 'Schnappschuss ohne background');
        eq(keysOf(buildFrames({ ...snap([agent('a')]), background: null }, null, ui(), NOW)), ['main'], 'background null');
        eq(keysOf(withBg([agent('a')], [null, { key: '', state: 'running' }, { key: 'x', state: 'done' }, { key: 7, state: 'ready' }])),
          ['main'], 'nur ungültige Einträge: kein Rahmen');
        eq(keysOf(buildFrames(null, null, ui(), NOW)), [], 'ohne Schnappschuss nichts');
        """);

    [Fact]
    public void Hintergrund_Rahmen_zuklappbar() => Check(Background + """
        const shut = withBg([], [bg('x1')], [], { frameChoices: new Map([['background', false]]) });
        eq(frameOf(shut, 'background').expanded, false, 'Wahl zu');
        const open = withBg([], [bg('x1')], [], { frameChoices: new Map([['background', true]]) });
        eq(frameOf(open, 'background').expanded, true, 'Wahl auf');
        eq(frameOf(withBg([], [bg('x1')], [], { view: 'list' }), 'background').expanded, true, 'ohne Wahl offen, auch in der Liste');
        """);

    [Fact]
    public void Untätige_Teammates_klappen_im_Team_Rahmen_ein() => Check("""
        const key = `team:${K}`;
        const list = [tm('a', { started: 0 }), tm('b', { started: 1, state: 'idle' }), tm('c', { started: 2, state: 'idle' }),
                      tm('d', { started: 3, state: 'idle' }), tm('e', { started: 4, state: 'idle' })];
        const since = new Map(['b', 'c', 'd', 'e'].map(id => [id, NOW - 31000]));
        let f = frameOf(frames(list, { idleSince: since }), key);
        eq([ids(f), f.idle], [[['a']], { count: 4, names: ['b', 'c', 'd'], more: true, expanded: false }], 'Zeile, Namen in Eintrittsfolge');
        eq([f.rootCount, f.counts], [5, [{ state: 'running', count: 1 }, { state: 'idle', count: 4 }]], 'Kopf zählt alle (U6)');
        f = frameOf(frames(list, { idleSince: new Map([...since, ['e', NOW - 30000]]) }), key);
        eq([ids(f), f.idle.count], [[['a'], ['e']], 3], 'genau die Frist: noch nicht (strikt)');
        eq(frameOf(frames(list), key).idle, null, 'ohne Beginn der Untätigkeit nie');
        eq(frameOf(frames(list, { idleSince: since, collapseDoneMs: 0 }), key).idle, null, '0 = nie');
        f = frameOf(frames(list, { idleSince: since, idleExpanded: new Set([key]) }), key);
        eq([ids(f), f.idle.expanded], [[['a'], ['b'], ['c'], ['d'], ['e']], true], 'aufgeklappt: alle an ihrem Platz');
        eq(frameOf(frames(list, { idleSince: since, view: 'list' }), key).idle, null, 'Liste: nichts klappt ein (A15)');
        """);

    [Fact]
    public void Untätige_Familie_nur_ohne_tätige_Glieder() => Check("""
        const s2 = new Map([['a', NOW - 31000], ['b', NOW - 31000]]);
        const fam = [tm('a', { state: 'idle' }), sub('s', 'a', { started: 1 }), tm('b', { started: 2, state: 'idle' }),
                     sub('x', 'b', { started: 3, state: 'done', finished: 4 })];
        const g = frameOf(frames(fam, { idleSince: s2 }), `team:${K}`);
        eq([ids(g), g.idle.names], [[['a', 's']], ['b']], 'laufender Subagent hält seinen Teammate, ein fertiger nicht');
        const err = [tm('a', { state: 'idle' }), sub('s', 'a', { started: 1, state: 'error', finished: 2 })];
        eq(frameOf(frames(err, { idleSince: s2 }), `team:${K}`).idle, null, 'Fehler hält die Familie');
        eq(frames([agent('m', { kind: 'teammate', state: 'idle' })], { idleSince: new Map([['m', NOW - 31000]]) })[0].idle.count, 1,
           'Teammate ohne Team im Rahmen Hauptsitzung');
        const old = [tm('o', { state: 'idle', currentSession: false })];
        const e = frameOf(frames(old, { idleSince: new Map([['o', NOW - 31000]]) }, [], { teams: [team({ currentSession: false })] }), 'earlier');
        eq([e.idle, e.inner[0].idle.count], [null, 1], 'innen in „Frühere Sitzung“, nicht am äußeren Rahmen');
        """);

    [Fact]
    public void Untätige_Familie_Frist_auch_ab_dem_Ende_fertiger_Glieder() => Check("""
        // Ruling R2-4: Ein lange untätiger Teammate, dessen Subagent eben fertig wurde, klappt erst nach der Frist ein.
        const key = `team:${K}`;
        const since = new Map([['a', NOW - 300000]]);
        const late = [tm('a', { state: 'idle' }), sub('s', 'a', { started: 1, state: 'done', finished: 590 })];
        eq(frameOf(frames(late, { idleSince: since }), key).idle, null, 'Subagent vor 10 s fertig: noch sichtbar');
        eq(frameOf(frames(late, { idleSince: since }, [], null, NOW + 21000), key).idle.count, 1, 'danach eingeklappt');
        const noEnd = [tm('a', { state: 'idle' }), sub('s', 'a', { started: 1, state: 'stopped' })];
        eq(frameOf(frames(noEnd, { idleSince: since }), key).idle, null, 'fertiges Glied ohne Ende: nie');
        eq(frameOf(frames(noEnd, { idleSince: since, finalSince: new Map([['s', NOW - 31000]]) }), key).idle.count, 1,
           'finalSince ersetzt finished');
        """);

    [Fact]
    public void Untätige_Auswahl_und_Maus_halten() => Check("""
        const k3 = `team:${K}`;
        const three = [tm('a', { state: 'idle' }), tm('b', { started: 1, state: 'idle' }), tm('c', { started: 2, state: 'idle' })];
        const s3 = new Map([['a', NOW - 40000], ['b', NOW - 40000], ['c', NOW - 31000]]);
        let h = frameOf(frames(three, { idleSince: s3, selectedId: 'b' }), k3);
        eq([ids(h), h.idle.names], [[['b']], ['a', 'c']], 'die Auswahl bleibt stehen');
        h = frameOf(frames(three, { idleSince: s3, hoverFrame: k3, hoverSince: NOW - 5000 }), k3);
        eq([ids(h), h.idle.names], [[['c']], ['a', 'b']], 'unter der Maus: Eingeklapptes bleibt zu, c wartet');
        h = frameOf(frames(three, { idleSince: s3, hoverFrame: k3 }), k3);
        eq([ids(h), h.idle], [[['a'], ['b'], ['c']], null], 'Maus ohne hoverSince: nichts klappt ein');
        h = frameOf(frames([three[0], three[1], tm('c', { started: 2 })], { idleSince: s3, hoverFrame: k3, hoverSince: NOW - 5000 }), k3);
        eq(ids(h), [['c']], 'wer tätig wird, steht sofort da, auch unter der Maus (U5)');
        """);

    [Fact]
    public void Untätig_und_fertig_nebeneinander() => Check("""
        const both = [tm('a', { state: 'idle' }), tm('b', { started: 1, state: 'done', finished: 1 }), tm('c', { started: 2 })];
        const bf = frameOf(frames(both, { idleSince: new Map([['a', NOW - 31000]]) }), `team:${K}`);
        eq([ids(bf), bf.idle.count, bf.done.count], [[['c']], 1, 1], 'beide Zeilen, getrennt gezählt');
        const runF = frames([wa('w')], {}, [runOf([gate({ agentIds: ['w'] })])])[0];
        eq([runF.kind, runF.idle], ['run', null], 'Lauf ohne Zeile');
        """);

    // Unter der Maus hielt nur die aktuelle Auswahl eine Familie; wechselte die
    // Auswahl, verschwand die eben noch gewählte unter dem Zeiger. ui.keepRoots (Wurzeln der zuletzt gezeigten Familien,
    // die Seite merkt sie unter der Maus) hält sie – nur in gehaltenen Rahmen.
    private const string Four = """
        const key = `team:${K}`;
        const four = [tm('alpha', { started: 0 }), tm('beta', { started: 1, state: 'idle' }), tm('gamma', { started: 2 }),
                      tm('delta', { started: 3, state: 'idle' })];
        const since = new Map([['beta', NOW - 120000], ['delta', NOW - 120000]]);
        const keep = new Set(['alpha', 'beta', 'gamma']);

        """;

    [Fact]
    public void Untätig_unter_der_Maus_bleiben_gezeigte_Familien_beim_Auswahlwechsel() => Check(Four + """
        const hover = { idleSince: since, hoverFrame: key, hoverSince: NOW - 60000 };
        let f = frameOf(frames(four, { ...hover, selectedId: 'beta' }), key);
        eq([ids(f), f.idle.names], [[['alpha'], ['beta'], ['gamma']], ['delta']], 'beta gewählt und sichtbar, delta eingeklappt');
        f = frameOf(frames(four, { ...hover, selectedId: 'gamma' }), key);
        eq([ids(f), f.idle.names], [[['alpha'], ['gamma']], ['beta', 'delta']], 'ohne keepRoots verschwände beta unter der Maus');
        f = frameOf(frames(four, { ...hover, selectedId: 'gamma', keepRoots: keep }), key);
        eq([ids(f), f.idle], [[['alpha'], ['beta'], ['gamma']], { count: 1, names: ['delta'], more: false, expanded: false }],
           'Auswahl wechselt auf gamma: beta bleibt sichtbar, „1 untätig (delta)“');
        eq(ids(frameOf(frames(four, { ...hover, selectedId: 'gamma', keepRoots: ['alpha', 'beta', 'gamma'] }), key)),
           [['alpha'], ['beta'], ['gamma']], 'keepRoots auch als Liste');
        f = frameOf(frames(four, { idleSince: since, selectedId: 'gamma', keepRoots: new Set() }), key);
        eq([ids(f), f.idle.names], [[['alpha'], ['gamma']], ['beta', 'delta']], 'Maus weg, keepRoots leer: beta eingeklappt');
        eq(frameOf(frames(four, { ...hover, selectedId: 'gamma', keepRoots: 'beta' }), key).idle.names, ['beta', 'delta'],
           'keepRoots weder Set noch Liste: leer');
        // Aufgeklappt steht jede Familie ohnehin an ihrem Platz: keepRoots nimmt der Zeile dann keine weg (Review Task 3, W1:
        // unter der Maus bleibt „n untätig einklappen“ stehen, sonst verschwände die Zeile bei neuen Daten).
        f = frameOf(frames(four, { ...hover, keepRoots: new Set(['alpha', 'beta', 'gamma', 'delta']), idleExpanded: new Set([key]) }), key);
        eq([ids(f), f.idle], [[['alpha'], ['beta'], ['gamma'], ['delta']], { count: 2, names: ['beta', 'delta'], more: false, expanded: true }],
           'aufgeklappt unter der Maus: die Zeile bleibt mit beiden');
        """);

    [Fact]
    public void Fertig_unter_der_Maus_bleiben_gezeigte_Familien_beim_Auswahlwechsel() => Check("""
        const list = [agent('a', { started: 0 }), agent('b', { started: 1, state: 'done', finished: 10 }), agent('c', { started: 2 }),
                      agent('d', { started: 3, state: 'done', finished: 10 })];
        const hover = { hoverFrame: 'main', hoverSince: NOW - 60000 };
        let m = frames(list, { ...hover, selectedId: 'b' })[0];
        eq([ids(m), m.done.names], [[['a'], ['b'], ['c']], ['d']], 'b gewählt und sichtbar, d eingeklappt');
        m = frames(list, { ...hover, selectedId: 'c' })[0];
        eq([ids(m), m.done.names], [[['a'], ['c']], ['b', 'd']], 'ohne keepRoots verschwände b unter der Maus');
        m = frames(list, { ...hover, selectedId: 'c', keepRoots: new Set(['a', 'b', 'c']) })[0];
        eq([ids(m), m.done], [[['a'], ['b'], ['c']], { count: 1, names: ['d'], more: false, expanded: false }],
           'Auswahl wechselt auf c: b bleibt sichtbar, „+ 1 fertig (d)“');
        m = frames(list, { selectedId: 'c', keepRoots: new Set() })[0];
        eq([ids(m), m.done.names], [[['a'], ['c']], ['b', 'd']], 'Maus weg, keepRoots leer: b eingeklappt');
        m = frames(list, { ...hover, keepRoots: new Set(['a', 'b', 'c', 'd']), doneExpanded: new Set(['main']) })[0];
        eq([ids(m), m.done], [[['a'], ['b'], ['c'], ['d']], { count: 2, names: ['b', 'd'], more: false, expanded: true }],
           'aufgeklappt unter der Maus: die Zeile bleibt mit beiden');
        // Gates eines Laufs: dieselbe Regel je Gate.
        const run = runOf([gate({ agentIds: ['w', 'v'] })]);
        const gl = [wa('w', { state: 'done', finished: 10 }), wa('v', { started: 1, state: 'done', finished: 10 })];
        const gateOf = f => frames(gl, f, [run])[0].gates[0];
        let g = gateOf({ hoverFrame: 'run:w1', hoverSince: NOW - 60000, keepRoots: new Set(['w']) });
        eq([g.families.map(x => x.rootId), g.done.names], [['w'], ['v']], 'im Gate unter der Maus gehalten');
        g = gateOf({ keepRoots: new Set(['w']) });
        eq([g.families, g.done.names], [[], ['w', 'v']], 'ohne Maus nicht');
        """);

    [Fact]
    public void Gehaltene_Familien_nur_in_gehaltenen_Rahmen() => Check(Four + """
        const pick = { idleSince: since, selectedId: 'gamma', keepRoots: keep };
        eq(frameOf(frames(four, { ...pick, hoverFrame: 'main', hoverSince: NOW - 60000 }), key).idle.names, ['beta', 'delta'],
           'Maus über einem anderen Rahmen: keepRoots gilt hier nicht');
        eq(frameOf(frames(four, pick), key).idle.names, ['beta', 'delta'], 'ohne Maus gilt keepRoots nicht');
        // „Frühere Sitzung“: die Maus über dem äußeren Rahmen hält auch die inneren (wie die Bezugszeit).
        const old = four.map(a => ({ ...a, currentSession: false }));
        const teams = { teams: [team({ currentSession: false })] };
        const inner = h => frameOf(frames(old, { ...pick, ...h }, [], teams), 'earlier').inner[0];
        eq(inner({ hoverFrame: 'earlier', hoverSince: NOW - 60000 }).idle.names, ['delta'], 'Maus über „Frühere Sitzung“ hält die inneren Rahmen');
        eq(inner({ hoverFrame: `earlier/team:${K}`, hoverSince: NOW - 60000 }).idle.names, ['delta'], 'Maus über dem inneren Rahmen');
        eq(inner({ hoverFrame: 'main', hoverSince: NOW - 60000 }).idle.names, ['beta', 'delta'], 'sonst nicht');
        """);

    [Fact]
    public void Gruppen_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-window-groups.js").Check(Prelude + """
        const run = runOf([gate({ index: 0, state: 'done', total: 7, done: 7, agentIds: ['w'] })],
                          { state: 'done', started: L(14, 2), finished: L(14, 19), agentCount: 7, doneCount: 7 });
        const line = runLineText(run, [run]);
        eq(line, 'Workflow review · Run 1 · 7/7 · 14:02–14:19', 'Laufzeile');
        eq(runLineText({ ...run, name: '' }, [run]).startsWith('Workflow · Run 1'), true, 'Lauf ohne Namen');
        const main = agent('m'), caller = agent('c', { name: 'alpha' }), w = wa('w');
        const byId = new Map([main, caller, w].map(x => [x.id, x]));
        const runs = [runOf([])];
        eq([startedBy(main, byId, runs).text, startedBy(w, byId, runs).text, startedBy(wa('v', { workflowKey: 'w9' }), byId, runs).text],
          ['Main session', 'Workflow review', 'Workflow'], 'Absender im Kopf der Detailansicht');
        eq([line, startedBy(main, byId, runs).text].every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
