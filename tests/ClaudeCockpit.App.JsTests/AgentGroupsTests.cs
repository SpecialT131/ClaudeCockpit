// AgentGroupsTests.cs – Tests für agent-groups.js (Kacheln, Gruppen, Einfrieren, Höhenverteilung, Kacheltexte)
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentGroupsTests
{
    private static void Check(string body) => JsModule.Load("agent-groups.js").Check(Helpers + body);

    private const string Helpers = """
        const T = (h, m, s) => `2026-10-21T${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}Z`;
        const a = (id, state, extra = {}) => ({ id, kind: 'subagent', name: id, state, currentSession: true, workflowKey: null,
            started: T(10, 0, 0), finished: null, recent: [], contextTokens: 0, outputTokens: 0, tools: 0, ...extra });
        const snap = (agents, workflows = []) => ({ agents, workflows });
        const ui = (extra = {}) => ({ pinned: [], collapseDoneMs: 30000, doneExpanded: false, earlierExpanded: null, finalSince: {}, ...extra });
        const NOW = Date.parse('2026-10-21T10:05:00Z');
        const groups = (agents, u = ui(), workflows = [], teams = null) => groupTiles(buildTiles(snap(agents, workflows), teams), u, NOW);
        const K = 'session-2ccd1790#1';
        const tm = (id, state, x = {}) => a(id, state, { kind: 'teammate', teamKey: K, color: 'blue', ...x });
        const team = (x = {}) => ({ key: K, name: 'session-2ccd1790', members: [], tasks: null, ended: false, currentSession: true, ...x });
        const task = (id, status, x = {}) => ({ id, subject: 'Aufgabe ' + id, status, owner: null, ownerColor: null, blockedBy: [], ...x });

        """;

    [Fact]
    public void Keine_Umsortierung_solange_eingefroren() => Check("""
        const prev = [{ id: 'running', keys: ['a:a', 'a:b'], collapsed: [], expanded: true },
                      { id: 'done', keys: ['a:c'], collapsed: [], expanded: true }];
        const next = [{ id: 'running', keys: ['a:b', 'a:d'], collapsed: [], expanded: true },
                      { id: 'done', keys: ['a:a', 'a:c'], collapsed: [], expanded: true }];
        const f = freezeLayout(prev, next);
        eq(f.map(g => [g.id, g.keys]), [['running', ['a:a', 'a:b', 'a:d']], ['done', ['a:c']]],
           'a bleibt an seinem Platz, d kommt ans Ende seiner Gruppe');
        const g2 = freezeLayout(prev, [{ id: 'waiting', keys: ['a:n'], collapsed: [], expanded: true }]);
        eq(g2.map(g => g.id), ['waiting'], 'verschwundene Schlüssel und leere Gruppen fallen weg');
        """);

    [Fact]
    public void Einklappen_wartet_solange_eingefroren() => Check("""
        // Drei Agenten liefen, als die Maus kam; inzwischen sind sie fertig und ihre Einklappfrist ist abgelaufen. Die
        // Anordnung hält sie in „Läuft“ – dort zeichnet niemand die Zeile „n fertig“, eingeklappt verschwänden sie ganz.
        const prev = [{ id: 'running', keys: ['a:a', 'a:b', 'a:c'], collapsed: [], expanded: true,
                        states: { 'a:a': 'running', 'a:b': 'running', 'a:c': 'running' } }];
        const next = [{ id: 'done', keys: [], collapsed: ['a:a', 'a:b', 'a:c'], expanded: false,
                        states: { 'a:a': 'done', 'a:b': 'done', 'a:c': 'done' } }];
        const f = freezeLayout(prev, next);
        eq(f.map(g => [g.id, g.keys, g.collapsed]), [['running', ['a:a', 'a:b', 'a:c'], []]], 'sichtbar geblieben, nichts eingeklappt');
        // Gleiches Muster beim Wechsel nach „Frühere Sitzung“ (/clear): dort eingeklappt, eingefroren aber in der alten Gruppe.
        const earlier = freezeLayout([{ id: 'running', keys: ['a:x'], collapsed: [], expanded: true }],
          [{ id: 'earlier', keys: [], collapsed: ['a:x'], expanded: false, states: { 'a:x': 'running' } }]);
        eq(earlier.map(g => [g.id, g.keys, g.collapsed]), [['running', ['a:x'], []]], 'Frühere Sitzung: sichtbar in der alten Gruppe');
        // Was schon eingeklappt war, bleibt es; neue Schlüssel bestimmt next (auch eingeklappt in „Fertig“).
        const kept = freezeLayout([{ id: 'done', keys: ['a:v'], collapsed: ['a:k'], expanded: false }],
          [{ id: 'done', keys: [], collapsed: ['a:k', 'a:v', 'a:neu'], expanded: false }]);
        eq(kept.map(g => [g.id, g.keys, g.collapsed]), [['done', ['a:v'], ['a:k', 'a:neu']]], 'eingeklappt bleibt, neu nach next');
        // Aufklappen (eingeklappt → sichtbar) ist kein Verschwinden: next entscheidet.
        const opened = freezeLayout([{ id: 'done', keys: [], collapsed: ['a:k'], expanded: false }],
          [{ id: 'done', keys: ['a:k'], collapsed: [], expanded: true }]);
        eq(opened.map(g => [g.keys, g.collapsed]), [[['a:k'], []]], 'aufgeklappt');
        """);

    [Fact]
    public void Gruppen_in_fester_Reihenfolge() => Check("""
        const g = groups(['waiting', 'running', 'idle', 'done', 'error', 'stopped', 'ended'].map(s => a(s, s)));
        eq(g.map(x => x.id), ['waiting', 'running', 'idle', 'done'], 'Gruppen');
        eq(g.map(x => x.heading), ['Wartet · 1', 'Läuft · 1', 'Untätig · 1', 'Fertig · 4 · davon 1 Fehler'], 'Überschriften');
        eq(g[3].count, 4, 'Zahl');
        // UX Teil 2, Task 6: Wort und Zusatz getrennt für den Gruppenkopf der Schublade; heading bleibt.
        eq(g.map(x => [x.label, x.extra]), [['Wartet', ''], ['Läuft', ''], ['Untätig', ''], ['Fertig', 'davon 1 Fehler']], 'label und extra');
        eq(groups([a('u', 'seltsam')]).map(x => [x.id, x.collapsed]), [['running', []]], 'unbekannt läuft und klappt nie ein');
        eq(groups([]).length, 0, 'leer');
        """);

    [Fact]
    public void Innerhalb_der_Gruppe_nach_Startzeit_stabil() => Check("""
        const g = groups([a('x', 'running', { started: T(10, 2, 0) }), a('y', 'running', { started: T(10, 0, 0) }),
                          a('z', 'running', { started: T(10, 1, 0) })]);
        eq(g[0].keys, ['a:y', 'a:z', 'a:x'], 'nach Start');
        const h = groups([a('b', 'running'), a('a', 'running')]);
        eq(h[0].keys, ['a:a', 'a:b'], 'gleiche Startzeit: nach Schlüssel');
        """);

    [Fact]
    public void Fehler_klappen_nie_ein_Fertige_nach_collapseDoneSeconds() => Check("""
        const agents = [a('d1', 'done', { finished: T(10, 4, 29) }), a('d2', 'done', { finished: T(10, 4, 31) }),
                        a('e', 'error', { finished: T(10, 0, 0) }), a('s', 'stopped', { finished: T(10, 4, 0) })];
        const done = u => groups(agents, u).find(x => x.id === 'done');
        eq(done(ui()).collapsed.sort(), ['a:d1', 'a:s'], 'eingeklappt');
        eq(done(ui()).keys.sort(), ['a:d2', 'a:e'], 'sichtbar');
        eq(done(ui({ doneExpanded: true })).collapsed, [], 'ausgeklappt');
        eq(done(ui({ collapseDoneMs: 0 })).collapsed, [], '0 = nie');
        """);

    [Fact]
    public void Ohne_finished_zählt_ab_dem_ersten_Sehen() => Check("""
        const agents = [a('x', 'done')];
        eq(groups(agents, ui({ finalSince: { 'a:x': NOW - 31000 } }))[0].collapsed, ['a:x'], 'alt genug');
        eq(groups(agents, ui())[0].collapsed, [], 'ohne Eintrag sichtbar');
        eq(groups(agents, ui({ finalSince: { 'a:x': NOW - 1000 } }))[0].collapsed, [], 'zu frisch');
        """);

    [Fact]
    public void Frühere_Sitzung_unten_eingeklappt() => Check("""
        const agents = [a('r', 'running'), a('o1', 'done', { currentSession: false }), a('o2', 'running', { currentSession: false })];
        const g = groups(agents);
        eq(g.map(x => x.id), ['running', 'earlier'], 'zuletzt');
        eq([g[1].expanded, g[1].keys, g[1].collapsed.sort(), g[1].heading], [false, [], ['a:o1', 'a:o2'], 'Frühere Sitzung · 2'], 'zu');
        const w = groups([a('o1', 'done', { currentSession: false }), a('o2', 'waiting', { currentSession: false })]);
        eq([w[0].expanded, w[0].keys, plainWords(w[0].heading)], [true, ['a:o1', 'a:o2'], 'Frühere Sitzung · 2 · 1 wartet'], 'offen bei Wartendem');
        eq([w[0].label, w[0].extra, g[1].extra], ['Frühere Sitzung', '1 wartet', ''], 'Zusatz = Wartetext ohne Zeichen');
        const n = groups([a('o1', 'done', { currentSession: false }), a('o2', 'waiting', { currentSession: false })], ui({ earlierExpanded: false }));
        eq(n[0].expanded, false, 'Wahl des Nutzers gewinnt');
        """);

    [Fact]
    public void Workflow_Agenten_nur_unter_ihrem_Lauf() => Check("""
        const run = { key: 'w1', name: 'Lauf', state: 'running', currentSession: true, started: T(10, 0, 0),
                      gates: [{ index: 0, title: 'G', state: 'running', agentIds: ['x'] }] };
        const agents = [a('x', 'running', { workflowKey: 'w1', phase: 'G' }), a('y', 'running', { workflowKey: 'w1', phase: null }),
                        a('z', 'running', { workflowKey: 'w9' }), a('n', 'running', { workflowKey: null })];
        const tiles = buildTiles(snap(agents, [run]));
        eq(tiles.map(t => t.key), ['w:w1', 'a:z', 'a:n'], 'Kacheln');
        eq(tiles[0].children, ['x', 'y'], 'Kinder');
        eq(workflowChildren(run, agents), ['x', 'y'], 'workflowChildren');
        const waiting = groups([a('x', 'waiting', { workflowKey: 'w1' })], ui(), [run]);
        eq(waiting.map(g => [g.id, g.keys]), [['waiting', ['w:w1']]], 'wartender Agent: Lauf wartet');
        """);

    [Fact]
    public void Angeheftete_Kachel_bleibt_oben() => Check("""
        const agents = [a('a', 'done', { finished: T(10, 0, 0) }), a('b', 'running'), a('c', 'running')];
        const g = groups(agents, ui({ pinned: ['a:b', 'a:a', 'a:fehlt'] }));
        eq(g.map(x => [x.id, x.keys, x.collapsed]), [['pinned', ['a:b', 'a:a'], []], ['running', ['a:c'], []]], 'angeheftet');
        eq(g[0].heading, 'Angeheftet · 2', 'Überschrift');
        """);

    [Fact]
    public void Doppelte_Kennungen_ergeben_eine_Kachel() => Check("""
        const tiles = buildTiles(snap([a('x', 'running', { name: 'alt' }), a('x', 'done', { name: 'neu' })]));
        eq([tiles.length, tiles[0].key, tiles[0].agent.name, tiles[0].state], [1, 'a:x', 'neu', 'done'], 'letzter gilt');
        """);

    [Fact]
    public void Höhe_verteilt_sich_auf_laufende_und_wartende() => Check("""
        const d = o => distributeHeight({ lineHeight: 18, tileChrome: 16, extraLines: 0, ...o });
        eq(d({ available: 800, fixed: 100, activeTiles: 3 }), { recent: 4, overflow: false }, 'viel Platz');
        eq(d({ available: 700, fixed: 100, activeTiles: 6 }), { recent: 2, overflow: false }, 'knapp');
        eq(d({ available: 800, fixed: 100, activeTiles: 30 }), { recent: 1, overflow: true }, 'zu viele');
        eq(d({ available: 800, fixed: 900, activeTiles: 0 }), { recent: 4, overflow: true }, 'nur Festes zu hoch');
        eq(d({ available: 800, fixed: 100, activeTiles: 0 }), { recent: 4, overflow: false }, 'nichts aktiv');
        eq(d({ available: 472, fixed: 100, activeTiles: 3 }), { recent: 4, overflow: false }, 'genau passend');
        eq(d({ available: 471, fixed: 100, activeTiles: 3 }), { recent: 3, overflow: false }, 'eine Zeile weniger');
        eq(d({ available: 472, fixed: 100, activeTiles: 3, extraLines: 3 }), { recent: 3, overflow: false }, 'Zusatzzeilen');
        """);

    [Fact]
    public void Kacheltext_eines_Subagenten() => Check("""
        const base = { name: 'Explore', description: 'TODO-Suche', kind: 'subagent', model: 'Opus 5.5', state: 'running',
            contextTokens: 42130, outputTokens: 3100, tools: 18, started: T(10, 0, 0),
            recent: ['Glob src/**/*.cs', 'Grep TODO', 'Read a.cs'] };
        const now = Date.parse(T(10, 1, 12));
        const text = (extra, n = 2) => tileText({ type: 'agent', state: extra.state ?? 'running', agent: a('x', 'running', { ...base, ...extra }) }, now, n);
        const t = text({});
        eq([t.name, t.status, t.meta], ['Explore · TODO-Suche', 'läuft · 1:12', 'Subagent · Opus 5.5 · 42k Kontext · ↓ 3,1k · 18 Tools'], 'Kopf');
        eq([t.metaTitle, t.lines, t.attention, t.hint],
           ['Kontext 42.130 Tokens · Ausgabe 3.100 Tokens · 18 Tools', ['Grep TODO', 'Read a.cs'], '', ''], 'Rest');
        eq(text({ model: null }).meta.split(' · ')[1], '–', 'ohne Modell');
        eq(text({ recent: [], lastTool: 'Bash dotnet test', lastText: 'x' }).lines, ['Bash dotnet test'], 'Rückfall Werkzeug');
        eq(text({ recent: [], lastText: 'Zeile 1\nZeile 2' }).lines, ['Zeile 1'], 'Rückfall Text');
        eq(text({ recent: [], task: 'Suche TODOs\nmehr' }).lines, ['Suche TODOs'], 'Rückfall Auftrag');
        eq(text({ state: 'waiting', attention: { kind: 'permission', tool: 'Bash', summary: 'dotnet test' } }).attention,
           'Freigabe: Bash „dotnet test“', 'Wartegrund');
        eq(text({ kind: 'teammate' }).hint, 'Ansprechen über Claudes Agenten-Panel im Terminal', 'Teammate');
        eq(text({ state: 'done', finished: T(10, 0, 42), lastText: 'Fertig.\nDetails' }).lines, ['Fertig.'], 'fertig');
        eq(text({ state: 'done', finished: T(10, 0, 42) }).status, 'fertig · 0:42', 'Dauer bis Ende');
        eq(text({ state: 'idle' }).lines, ['Read a.cs'], 'untätig: eine Zeile');
        eq(text({}, 0).lines, [], 'null Zeilen');
        eq(text({ tools: 1 }).meta.endsWith('1 Tool'), true, 'Einzahl');
        // UX Teil 2, Task 5: Zustandswort, Zeit und Name des Knopfs getrennt; status bleibt „Wort · Zeit“.
        eq([t.stateWord, t.time, t.status], ['läuft', '1:12', 'läuft · 1:12'], 'Wort und Zeit getrennt');
        eq(t.label.startsWith('Explore · TODO-Suche, läuft seit '), true, 'Name des Knopfs');
        eq(text({ state: 'waiting', attention: { kind: 'question', since: new Date(2026, 9, 21, 14, 35).getTime() } }).label.includes(', wartet seit 14:35'), true, 'wartet seit dem Beginn des Wartens (attention.since)');
        const d = text({ state: 'done', finished: T(10, 0, 42) });
        eq([d.stateWord, d.time, d.label.includes(', fertig um ')], ['fertig', '0:42', true], 'fertig um');
        const r2 = text({ round: 2 });
        eq([r2.stateWord, r2.time, r2.status], ['läuft · Runde 2', '1:12', 'läuft · 1:12 · Runde 2'], 'Runde im Zustandswort');
        eq(text({ kind: 'teammate', round: 2 }).stateWord, 'läuft', 'Teammate ohne Runde');
        eq(text({ name: 'zaehler: Dateien zählen', description: 'zaehler: Dateien zählen' }).name, 'zaehler: Dateien zählen',
           'Name gleich Beschreibung: einmal');
        """);

    [Fact]
    public void Kacheltext_mit_Worktree_Branch() => Check("""
        // Plan Stufe 2b, Task 10 (4.6, S14): Agent im eigenen Worktree → Zeile mit dem Branch (Symbol als SVG in
        // agent-tiles.js, Stufen-Review C); Dateizähler in den Kennzahlen.
        const now = Date.parse(T(10, 1, 0));
        const text = extra => tileText({ type: 'agent', state: 'running', agent: a('x', 'running', extra) }, now, 2);
        eq(text({ worktreeBranch: 'worktree-agent-a1' }).branch, 'worktree-agent-a1', 'mit Branch (ohne Zeichen; das Symbol setzt agent-tiles.js)');
        eq([text({}).branch, text({ worktreeBranch: null }).branch], ['', ''], 'ohne Branch');
        eq(text({ changedFiles: 2 }).meta, text({}).meta, 'der Dateizähler steht nicht mehr im Text (die Kachel zeichnet die Marke)');
        const run = { key: 'w1', name: 'r', state: 'running', doneCount: 0, agentCount: 0, started: T(10, 0, 0), finished: null,
          currentSession: true, gates: [] };
        eq(tileText({ type: 'workflow', state: 'running', run, members: [] }, now, 4).branch, '', 'Workflow-Kachel ohne Branch');
        """);

    [Fact]
    public void Kacheltext_eines_Workflows() => Check("""
        const gates = [{ index: 0, title: 'Umfang', state: 'done', done: 1, total: 1, agentIds: ['u'] },
                       { index: 1, title: 'Prüfen', state: 'running', done: 1, total: 4, agentIds: ['p1', 'p2', 'p3', 'p4'] }];
        const run = { key: 'w1', name: 'review-branch', state: 'running', doneCount: 3, agentCount: 7, totalTokens: 120000,
                      totalToolCalls: 48, started: T(10, 0, 0), finished: null, currentSession: true, gates };
        const members = ['p1', 'p2', 'p3', 'p4'].map(id => a(id, id === 'p4' ? 'done' : 'running', { workflowKey: 'w1' }));
        const now = Date.parse(T(10, 1, 12));
        const text = (r, ms, state = 'running') => tileText({ type: 'workflow', state, run: r, members: ms }, now, 4);
        const t = text(run, members);
        eq([t.name, t.counter, t.status, t.meta], ['review-branch', '3/7', 'läuft · 1:12', 'Workflow · 120k Tokens · 48 Tools'], 'Kopf');
        eq([t.stateWord, t.time], ['läuft', '1:12'], 'Wort und Zeit getrennt');
        eq([t.lines, t.attention], [['Prüfen: 3 laufen, 1 fertig'], ''], 'Gate-Zeile');
        eq(text({ ...run, totalTokens: null, totalToolCalls: null }, members).meta, 'Workflow', 'ohne Summen');
        const one = [a('p1', 'running'), a('p2', 'done')];
        const g1 = [{ index: 1, title: 'Prüfen', state: 'running', agentIds: ['p1'] }];
        eq(text({ ...run, gates: g1 }, one).lines, ['Prüfen: 1 läuft'], 'einer läuft');
        const w = [a('p1', 'running'), a('p2', 'waiting', { attention: { kind: 'permission', tool: 'Bash', summary: '' } })];
        const g2 = [{ index: 1, title: 'Prüfen', state: 'running', agentIds: ['p1', 'p2'] }];
        const tw = text({ ...run, gates: g2 }, w, 'waiting');
        eq([tw.lines, tw.attention], [['Prüfen: 1 läuft, 1 wartet'], '1 wartet'], 'wartend');
        const none = [a('q1', 'running'), a('q2', 'running'), ...['d1', 'd2', 'd3', 'd4', 'd5'].map(id => a(id, 'done'))];
        eq(text({ ...run, gates: [gates[0]] }, none).lines, ['2 laufen, 5 fertig'], 'ohne laufendes Gate');
        eq(text({ ...run, state: 'done', gates: [gates[0]] }, none, 'done').lines, [], 'fertiger Lauf: keine Zeile');
        const bad = [a('p1', 'running'), a('p2', 'error'), a('p3', 'stopped'), a('p4', 'stopped')];
        const g3 = [{ index: 1, title: 'Prüfen', state: 'running', agentIds: ['p1', 'p2', 'p3', 'p4'] }];
        eq(text({ ...run, gates: g3 }, bad).lines, ['Prüfen: 1 läuft, 1 Fehler, 2 gestoppt'], 'Fehler und gestoppt in der Gate-Zeile');
        const g4 = [{ index: 1, state: 'running', agentIds: [] }, { index: 2, title: 'Neu', state: 'running', done: 1, agentIds: [] }];
        eq(text({ ...run, gates: g4 }, []).lines, ['Gate 2', 'Neu'], 'ohne Titel und Zähler: „Gate N“, kein „0/0“');
        eq(text({ ...run, gates: [{ index: 1, title: 'X', state: 'running', done: 1, total: 4, agentIds: [] }] }, []).lines, ['X: 1/4'], 'Zähler bei vorhandener Summe');
        """);

    [Fact]
    public void Nur_geänderte_Kacheln_werden_neu_gezeichnet() => Check("""
        const entries = Array.from({ length: 30 }, (_, i) => ({ key: `a:${i}`, signature: `s${i}` }));
        const first = diffSignatures(null, entries);
        eq([first.changed.length, first.removed.length], [30, 0], 'erster Aufruf: alle neu');
        const second = entries.filter(e => e.key !== 'a:7').map(e => e.key === 'a:3' ? { ...e, signature: 'neu' } : e);
        second.push({ key: 'a:new', signature: 'n' });
        const d = diffSignatures(first.next, second);
        eq([d.changed, d.removed], [['a:3', 'a:new'], ['a:7']], 'Unterschied');
        eq(diffSignatures(d.next, second).changed, [], 'danach nichts');
        """);

    [Fact]
    public void Laufzeit_der_Workflow_Kachel_nach_der_gemeinsamen_Regel() => Check("""
        const run = { key: 'w1', name: 'r', doneCount: 0, agentCount: 1, started: T(10, 0, 0), finished: null, gates: [] };
        const now = Date.parse(T(10, 1, 2));
        const status = r => tileText({ type: 'workflow', state: r.state, run: r, members: [] }, now, 0).status;
        eq(status({ ...run, state: 'running', durationMs: 5000 }), 'läuft · 1:02', 'läuft: veralteter Wert ignoriert');
        eq(status({ ...run, state: 'done', finished: T(10, 0, 30), durationMs: 754000 }), 'fertig · 12:34', 'Ende: Endzahl des Hosts');
        eq(status({ ...run, state: 'done', finished: T(10, 0, 30) }), 'fertig · 0:30', 'Ende ohne Zahl');
        """);

    [Fact]
    public void Mitglieder_der_Gates_stabil_nach_Start_und_Kennung() => Check("""
        const x = (id, s, extra = {}) => a(id, 'running', { started: T(10, 0, s), workflowKey: 'w1', ...extra });
        const agents = [x('b', 1), x('a', 1), x('c', 0), x('z', 5), x('y', 3), x('other', 0, { workflowKey: 'w2' })];
        const run = { key: 'w1', gates: [
            { index: 0, agentIds: ['b', 'a', 'gibt-es-nicht'] },
            { index: 1, agentIds: [] },
            { index: 2, agentIds: ['c', 'a'] }] };
        const m = gateMembers(run, agents);
        eq(m, [{ key: '0', agentIds: ['a', 'b'] }, { key: '1', agentIds: [] }, { key: '2', agentIds: ['c'] },
               { key: '-1', agentIds: ['y', 'z'] }], 'Reihenfolge, doppelte Kennung nur im ersten Gate, Rest unter −1');
        eq(workflowChildren(run, agents), ['a', 'b', 'c', 'y', 'z'], 'flach daraus');
        eq(gateMembers(run, []), [{ key: '0', agentIds: [] }, { key: '1', agentIds: [] }, { key: '2', agentIds: [] }], 'ohne Agenten');
        const withRest = gateMembers({ key: 'w1', gates: [{ index: 0, agentIds: ['b'] }, { index: -1, agentIds: ['z'] }] }, agents);
        eq(withRest, [{ key: '0', agentIds: ['b'] }, { key: '-1', agentIds: ['c', 'a', 'y', 'z'] }], 'liefert der Tracker −1, wird der Rest dort einsortiert');
        eq(gateMembers(null, agents), [], 'ohne Lauf');
        """);

    // ein Team als eine Kachel t:‹teamKey› mit seinen Mitgliedern.
    [Fact]
    public void Team_als_eine_Kachel_mit_Mitgliedern_in_Eintrittsreihenfolge() => Check("""
        const agents = [tm('t2', 'waiting', { started: T(10, 0, 3) }), tm('t1', 'running', { started: T(10, 0, 1) }), a('s1', 'running')];
        const tiles = buildTiles(snap(agents), [team()]);
        const t = tiles.find(x => x.type === 'team');
        eq([tiles.length, t.key, t.state, t.children, t.members.map(x => x.id), t.team.name],
          [2, 't:' + K, 'waiting', ['t1', 't2'], ['t1', 't2'], 'session-2ccd1790'], 'ein Rahmen, Zustand des dringendsten Mitglieds');
        eq(tiles.some(x => x.key === 'a:t1' || x.key === 'a:t2'), false, 'Mitglieder ohne eigene Kachel');
        eq([tiles.map(x => x.key), t.started, t.currentSession], [['t:' + K, 'a:s1'], T(10, 0, 1), true],
           'Platz beim ersten Mitglied, Start des frühesten Mitglieds');
        const swapped = buildTiles(snap([tm('t2', 'running', { started: T(10, 0, 3) }), tm('t1', 'waiting', { started: T(10, 0, 1) })]), [team()]);
        eq(swapped[0].members.map(x => x.id), ['t1', 't2'], 'Zustandswechsel ändert die Reihenfolge nicht (N3)');
        eq(buildTiles(snap(agents), null).find(x => x.type === 'team').team, null, 'ohne team-Nachricht: Rahmen aus teamKey, team null');
        const twice = buildTiles(snap([tm('t1', 'running'), tm('t1', 'done', { finished: T(10, 1, 0) })]), [team()]);
        eq([twice.length, twice[0].state, twice[0].members.length, twice[0].members[0].state], [1, 'done', 1, 'done'],
           'doppelte Kennung: der letzte Eintrag gilt');
        """);

    [Fact]
    public void Zustand_des_Rahmens() => Check("""
        const state = (...states) => buildTiles(snap(states.map((s, i) => tm('m' + i, s))), [team()])[0].state;
        eq([state('running', 'idle'), state('idle', 'done'), state('done', 'error'), state('done', 'ended'), state('ended', 'ended'),
            state('stopped', 'done'), state('idle', 'waiting')], ['running', 'idle', 'error', 'done', 'ended', 'done', 'waiting'],
           'Rang: wartet, läuft, untätig, Fehler, fertig, gestoppt, beendet');
        eq([state('seltsam', 'idle'), state('running', 'seltsam'), state('seltsam', 'waiting')], ['seltsam', 'running', 'waiting'],
           'unbekannter Zustand zählt wie läuft');
        const g = groups([tm('m0', 'done', { finished: T(10, 0, 0) }), tm('m1', 'error', { finished: T(10, 0, 0) })], ui(), [], [team()]);
        eq(g.map(x => [x.id, x.heading, x.keys, x.collapsed]), [['done', 'Fertig · 1 · davon 1 Fehler', ['t:' + K], []]], 'Fehler klappt nie ein');
        eq(groups([tm('m0', 'seltsam'), tm('m1', 'idle')], ui(), [], [team()]).map(x => [x.id, x.collapsed]), [['running', []]],
           'unbekannt: Gruppe „Läuft“');
        """);

    [Fact]
    public void Rahmen_in_Gruppen_anheften_und_einklappen() => Check("""
        const members = [tm('t1', 'running'), tm('t2', 'idle')];
        eq(groups([...members, a('s', 'running')], ui({ pinned: ['t:' + K] }), [], [team()]).map(x => [x.id, x.keys]),
           [['pinned', ['t:' + K]], ['running', ['a:s']]], 'Anheften wirkt auf den ganzen Rahmen');
        const done = [tm('t1', 'done', { finished: T(10, 0, 10) }), tm('t2', 'done', { finished: T(10, 0, 5) })];
        eq(groups(done, ui(), [], [team()]).map(x => [x.id, x.keys, x.collapsed]), [['done', [], ['t:' + K]]], 'alle fertig: nach 30 s eingeklappt');
        eq(groups(done, ui({ collapseDoneMs: 292000 }), [], [team()])[0].collapsed, [], 'es zählt das späteste finished');
        const open = [tm('t1', 'done', { finished: T(10, 0, 10) }), tm('t2', 'done')];
        eq(groups(open, ui(), [], [team()])[0].collapsed, [], 'ein Mitglied ohne finished: nicht eingeklappt');
        eq(groups(open, ui({ finalSince: { ['t:' + K]: NOW - 31000 } }), [], [team()])[0].collapsed, ['t:' + K], 'dann ab dem ersten Sehen');
        eq(groups(members, ui(), [], [team({ currentSession: false })]).map(x => x.id), ['earlier'], 'Team einer früheren Sitzung');
        const cleared = members.map(m => ({ ...m, currentSession: false }));
        eq(groups(cleared, ui(), [], [team({ currentSession: true })]).map(x => [x.id, x.keys]), [['running', ['t:' + K]]],
           'nach /clear: Platz nach dem Team, nicht nach den Mitgliedern (Review Focus 2, N3)');
        eq(groups(cleared).map(x => x.id), ['earlier'], 'ohne teams: die Mitglieder entscheiden');
        eq(groups([tm('t1', 'running'), tm('t2', 'idle', { currentSession: false })]).map(x => x.id), ['running'],
           'ohne teams: ein aktuelles Mitglied genügt');
        """);

    [Fact]
    public void Rahmen_nur_aus_einem_Team_mit_Aufgaben() => Check("""
        // Stufen-Review B, Punkt 3 (L-C12, P-C1): Aufgaben eines Teams ohne Mitglieds-Kachel bleiben sichtbar.
        const tasks = { items: [task('1', 'completed'), task('2', 'pending')], allDone: false, total: 2 };
        const tiles = buildTiles(snap([a('s', 'running')]), [team({ tasks })]);
        eq(tiles.map(x => x.key), ['a:s', 't:' + K], 'nach den Agenten angehängt');
        const t = tiles[1];
        eq([t.type, t.state, t.started, t.currentSession, t.children, t.members, t.team.key],
           ['team', 'running', null, true, [], [], K], 'Zustand läuft, ohne Start, ohne Mitglieder');
        eq([tileText(t, NOW, 4).name, plainWords(tileText(t, NOW, 4).counter)], ['Team', '1/2 erledigt'], 'Kopf ohne Mitgliederzahl, mit Fortschritt in Wörtern');
        eq(groups([a('s', 'running')], ui(), [], [team({ tasks })]).map(x => [x.id, x.keys]), [['running', ['a:s', 't:' + K]]],
           'Gruppe „Läuft“, ans Ende der Gruppe');
        eq(buildTiles(null, [team({ tasks, currentSession: false })]).map(x => [x.key, x.currentSession]), [['t:' + K, false]],
           'Platz aus dem Team; ohne Schnappschuss');
        eq(buildTiles(snap([]), [team()]).length, 0, 'ohne Aufgaben und ohne Mitglied kein Rahmen');
        """);

    [Fact]
    public void Runde_nur_bei_Subagenten_und_Workflow_Agenten() => Check("""
        const status = x => tileText({ type: 'agent', agent: a('s', 'running', x) }, NOW, 4).status;
        eq(status({ round: 2 }), 'läuft · 5:00 · Runde 2', 'Subagent ab Runde 2 (N4)');
        eq([status({ round: 1 }), status({}), status({ round: null }), status({ round: '2' })],
           ['läuft · 5:00', 'läuft · 5:00', 'läuft · 5:00', 'läuft · 5:00'], 'Runde 1, fehlend oder keine Zahl');
        eq(status({ kind: 'teammate', round: 5 }), 'läuft · 5:00', 'Teammate ohne Runde');
        eq(tileText({ type: 'agent', agent: a('w', 'done', { kind: 'workflow-agent', round: 3, finished: T(10, 1, 0) }) }, NOW, 4).status,
           'fertig · 1:00 · Runde 3', 'Workflow-Agent');
        """);

    [Fact]
    public void Kopf_des_Team_Rahmens() => Check("""
        const tasks = { items: [task('1', 'completed'), task('2', 'completed'), task('3', 'in_progress'), task('4', 'pending'),
          task('5', 'pending')], allDone: false, total: 5 };
        const both = [{ agentId: 't1', name: 't1', color: 'blue', joined: T(10, 0, 0) },
                      { agentId: 't2', name: 't2', color: 'green', joined: T(10, 0, 2) }];
        const agents = [tm('t1', 'running'), tm('t2', 'idle')];
        const head = (ag, t) => tileText(buildTiles(snap(ag), t === undefined ? null : [t]).find(x => x.type === 'team'), NOW, 4);
        eq(((h) => ({ ...h, counter: plainWords(h.counter) }))(head(agents, team({ members: both, tasks }))), { name: 'Team · 2 Mitglieder', counter: '2/5 erledigt', title: 'session-2ccd1790',
           status: '', meta: '', metaTitle: '', lines: [], attention: '', hint: '', branch: '' }, 'Kopf (N2)');
        eq(head(agents, team({ members: [both[0]], tasks })).name, 'Team · 2 Mitglieder',
           'aus team.members entfernt, Kachel bleibt: Zahl = Kacheln im Rahmen (D5, L-C6)');
        eq(head([tm('t1', 'running')], team({ members: both, tasks })).name, 'Team · 1 Mitglied', 'eine Kachel');
        eq(head(agents, team()).counter, '', 'ohne Aufgaben kein Zähler');
        eq([head(agents).title, head(agents).name], ['', 'Team · 2 Mitglieder'], 'ohne team-Nachricht: kein Name, Zahl der Kacheln');
        """);

    [Fact]
    public void Reihenfolge_und_Farbe_aus_den_Mitgliedern() => Check("""
        // Festlegung des Leads zu Task 4 (A5/B10): Kacheln nur über teamKey; team.members liefert Eintritt und Farbe.
        const members = [{ agentId: 'alpha@session-2ccd1790', name: 't9', color: 'green', joined: T(10, 0, 0) },
                         { agentId: 't1', name: 't1', color: 'blue', joined: T(10, 0, 5) }];
        const agents = [tm('t1', 'running', { started: T(10, 0, 1) }), tm('t9', 'running', { started: T(10, 0, 7), color: null })];
        const t = buildTiles(snap(agents), [team({ members })])[0];
        eq(t.members.map(x => x.id), ['t9', 't1'], 't9 über den Namen (joined 10:00:00), t1 über die Kennung (10:00:05), nicht nach dem Start');
        eq([t.members[0].color, agents[1].color, t.members[1] === agents[0]], ['green', null, true],
           'fehlende Farbe aus team.members als flache Kopie, sonst der Agent selbst');
        eq(buildTiles(snap([a('s', 'running')]), [team({ members })]).map(x => x.key), ['a:s'], 'Eintrag in team.members ohne Agenten: keine Kachel');
        const gone = buildTiles(snap([...agents, tm('t5', 'ended', { started: T(10, 0, 3) })]), [team({ members })])[0];
        eq(gone.members.map(x => x.id), ['t9', 't5', 't1'], 'beendet und nicht in team.members: nach seinem Start');
        """);

    [Fact]
    public void Teammate_im_Rahmen_ohne_Hinweis() => Check("""
        eq(tileText({ type: 'agent', agent: tm('t1', 'idle'), inTeam: true }, NOW, 4).hint, '', 'im Rahmen kein Hinweis (C12)');
        eq(tileText({ type: 'agent', agent: tm('t1', 'idle') }, NOW, 4).hint, 'Ansprechen über Claudes Agenten-Panel im Terminal', 'sonst mit');
        """);

    [Fact]
    public void Untätige_Mitglieder_eines_Rahmens_einklappen() => Check("""
        const T0 = 1_000_000;
        const m = (id, state) => ({ id, name: id, state });
        const members = [m('a', 'running'), m('b', 'idle'), m('c', 'idle'), m('d', 'idle'), m('e', 'idle')];
        const opts = (f = {}) => ({ idleSince: { b: T0 - 31000, c: T0 - 31000, d: T0 - 31000, e: T0 - 31000 }, collapseMs: 30000,
          nowMs: T0, selectedId: null, keepIds: null, expanded: false, ...f });
        eq(foldIdleMembers(members, opts()), { shownIds: ['a'], idle: { count: 4, names: ['b', 'c', 'd'], more: true, expanded: false } }, 'Grundfall');
        eq(foldIdleMembers(members, opts({ expanded: true })), { shownIds: ['a', 'b', 'c', 'd', 'e'],
           idle: { count: 4, names: ['b', 'c', 'd'], more: true, expanded: true } }, 'aufgeklappt');
        eq(foldIdleMembers(members, opts({ selectedId: 'c' })).shownIds, ['a', 'c'], 'Auswahl bleibt');
        eq(foldIdleMembers(members, opts({ keepIds: new Set(['d']) })).shownIds, ['a', 'd'], 'eingefroren: Sichtbares bleibt');
        eq(foldIdleMembers(members, opts({ idleSince: { b: T0 - 30000 } })), { shownIds: ['a', 'b', 'c', 'd', 'e'], idle: null }, 'strikt; ohne Beginn nie');
        eq(foldIdleMembers(members, opts({ idleSince: new Map([['b', T0 - 31000]]) })).idle.count, 1, 'idleSince auch als Map');
        eq(foldIdleMembers(members, opts({ collapseMs: 0 })).idle, null, '0 = nie');
        """);

    [Fact]
    public void Namen_der_Einklapp_Zeile() => Check("""
        // UX Teil 3, Task 3 (R0-9): foldNames ersetzt moreText, idleMoreText, foldLineText und idleLineText; das Wort der
        // Zeile schreiben die Ansichten selbst, die Namen stehen getrennt dahinter.
        eq(foldNames({ names: ['a', 'b', 'c'], more: true }), 'a, b, c …', 'drei Namen und mehr');
        eq(foldNames({ names: ['a'] }), 'a', 'ein Name');
        eq(foldNames({ names: [] }), '', 'leere Liste');
        eq(foldNames({}), '', 'ohne Namen');
        eq(foldNames({ names: null, more: true }), '', 'names null');
        """);

    [Fact]
    public void Gruppen_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-groups.js").Check(Helpers + """
        const noGerman = s => !/[äöüÄÖÜß„“]/.test(s);
        const g = groups([a('p', 'running'), a('w', 'waiting'), a('r', 'running'), a('i', 'idle'), a('d', 'done'), a('e', 'error'),
          a('x', 'waiting', { currentSession: false })], ui({ pinned: ['a:p'], doneExpanded: true }));
        eq(g.map(x => x.label), ['Pinned', 'Waiting', 'Running', 'Idle', 'Done', 'Earlier session'], 'Überschriften je Code');
        eq(g.find(x => x.id === 'done').heading, 'Done · 2 · of which 1 error', 'Überschrift mit Fehlern');
        eq(g.find(x => x.id === 'earlier').heading, 'Earlier session · 1 · 1 waiting', 'frühere Sitzung mit Wartenden');
        const tiles = buildTiles(snap([a('m', 'running', { kind: 'teammate', model: 'opus', round: 3, started: T(10, 0, 0), lastTool: 'Bash' })]));
        const text = tileText(tiles[0], NOW, 2);
        eq([text.hint, text.stateWord, text.status.startsWith('running · ')], ["Talk to it via Claude's agent panel in the terminal", 'running', true], 'Teammate-Kachel');
        const sub = tileText(buildTiles(snap([a('s', 'running', { round: 3 })]))[0], NOW, 2);
        eq([sub.stateWord, sub.meta.startsWith('Subagent · ')], ['running · Round 3', true], 'Runde und Art');
        const wf = { key: 'w1', name: 'review', runId: 'wf_1', state: 'running', started: T(10, 0, 0), finished: null, gates: [], totalTokens: 1200, totalToolCalls: 1,
          durationMs: null, doneCount: 0, agentCount: 1, currentSession: true };
        const wt = tileText(buildTiles(snap([a('w', 'waiting', { workflowKey: 'w1' })], [wf]))[0], NOW, 2);
        eq([wt.meta.startsWith('Workflow · '), wt.meta.endsWith(' tokens · 1 tool') || wt.meta.endsWith('1 tool'), wt.attention], [true, true, '1 waiting'], 'Workflow-Kachel');
        eq([...g.map(x => x.heading), text.hint, text.status, sub.stateWord, sub.meta, wt.meta, wt.attention].every(noGerman), true, 'kein deutsches Zeichen');
        """);
}
