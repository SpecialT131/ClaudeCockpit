// WorkflowGatesTests.cs – Tests für workflow-gates.js (reine Regeln der Gates und des Kopfs eines Laufs)
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class WorkflowGatesTests
{
    private static void Check(string body) => JsModule.Load("workflow-gates.js", "agent-states.js", "icons.js").Check(Prelude + body);

    // started: Sekunden ab 10:00:00 als ISO-Text, wie der Host ihn liefert.
    private const string Prelude = """
        const BASE = Date.parse('2026-10-21T10:00:00Z');
        const iso = s => new Date(BASE + s * 1000).toISOString().replace('.000Z', 'Z');
        const agent = (f = {}) => ({ id: 'a', name: 'Agent', state: 'running', workflowKey: 'w1', recent: [], ...f,
            started: f.started === undefined || f.started === null ? iso(0) : iso(f.started) });
        const gate = (f = {}) => ({ index: 0, title: 'Gate', state: 'running', total: 1, done: 0, agentIds: [], ...f });
        const runOf = (gates, f = {}) => ({ key: 'w1', name: 'review', runId: 'wf_1', state: 'running', started: iso(0), finished: null,
            gates, totalTokens: null, totalToolCalls: null, durationMs: null, ...f });

        """;

    [Fact]
    public void Nutzerwahl_hat_Vorrang_und_bleibt_über_Aktualisierungen() => Check("""
        const running = gate({ index: 0, title: 'Prüfen', state: 'running' });
        const done = gate({ index: 1, title: 'Bericht', state: 'done' });
        eq([gateExpanded(running, {}), gateExpanded(done, {})], [true, false], 'Regel');
        const choices = { '0': false, '1': true };
        eq([gateExpanded(running, choices), gateExpanded(done, choices)], [false, true], 'Wahl des Nutzers');
        const later = gate({ index: 0, title: 'Prüfen', state: 'done' });   // Gate wird fertig, Wahl bleibt
        eq(gateExpanded(later, { '0': true }), true, 'fertig, aber vom Nutzer offen');
        """);

    [Fact]
    public void Zähler_je_Zustand_in_fester_Reihenfolge() => Check("""
        const s = ['done', 'running', 'waiting', 'done', 'error', 'foo'].map(state => agent({ state }));
        eq(stateCounts(s), [{ state: 'waiting', count: 1 }, { state: 'running', count: 1 }, { state: 'done', count: 2 },
                            { state: 'error', count: 1 }, { state: 'foo', count: 1 }], 'Reihenfolge');
        eq(stateCounts([]), [], 'leer');
        const all = ['ended', 'stopped', 'idle', 'bar', 'foo', 'bar'].map(state => agent({ state }));
        eq(stateCounts(all).map(c => [c.state, c.count]),
           [['idle', 1], ['stopped', 1], ['ended', 1], ['bar', 2], ['foo', 1]], 'feste Reihenfolge, Unbekannte nach erstem Auftreten');
        """);

    [Fact]
    public void Ohne_Gate_steht_zuletzt_und_heißt_Ohne_Gate() => Check("""
        const v = gateView(gate({ index: -1, title: 'x', total: 2, done: 1 }));
        eq([v.key, v.number, v.title, v.counter], ['-1', '', 'Ohne Gate', '1/2'], 'Ohne Gate');
        const w = gateView(gate({ index: 2, title: 'Bericht', total: 4, done: 1 }));
        eq([w.key, w.number, w.title, w.counter], ['2', '3', 'Bericht', '1/4'], 'Index 2');
        eq(gateView(gate({ index: 4, title: 'Eigenes' })).number, '5', 'eigenes Gate hinter meta.phases');
        eq([gateView(gate({ detail: 'Text' })).detail, gateView(gate({})).detail, gateView(gate({ detail: null })).detail],
           ['Text', '', ''], 'detail');
        const r = gateView(gate({ state: 'running' }));
        eq([r.icon, r.label, r.className, r.state], [stateView('running').icon, 'läuft', 'state-running', 'running'], 'läuft');
        const d = gateView(gate({ state: 'done', total: 2, done: 2 }));
        eq([d.icon, d.label, d.className], [stateView('done').icon, 'fertig', 'state-done'], 'fertig');
        eq(['symbol' in r, 'symbol' in d, 'symbol' in gateView(gate({ state: 'pending' }))], [false, false, false], 'kein Feld symbol (R0-10)');
        eq([r.icon, d.icon], ['running', 'done'], 'icon läuft, fertig');
        eq([r.icon, d.icon].every(i => i in ICONS), true, 'icon ist Schlüssel von ICONS');
        """);

    [Fact]
    public void Nicht_begonnenes_Gate_grau_mit_Text() => Check("""
        const g = gate({ state: 'pending', total: 3, done: 0 });
        const v = gateView(g);
        eq(['symbol' in v, v.icon !== stateView('running').icon, v.label, v.className], [false, true, 'noch nicht begonnen', 'gate--pending'], 'Anzeige');
        eq([v.icon, v.icon in ICONS], ['pending', true], 'icon nicht begonnen');
        eq(gateExpanded(g, {}), false, 'zu');
        """);

    [Fact]
    public void Gate_mit_nicht_fertigen_Agenten_heißt_beendet() => Check("""
        // „beendet“, sobald nicht alle Agenten fertig wurden (done < total), nicht erst bei 0.
        const v = gateView(gate({ state: 'done', total: 2, done: 0 }));
        eq([v.icon, v.label, v.className, v.counter], [stateView('ended').icon, 'beendet', 'state-ended', '0/2'], 'alle gestoppt oder fehlerhaft');
        eq([v.icon, v.icon in ICONS], [stateView('ended').icon, true], 'icon beendet');
        const mixed = gateView(gate({ state: 'done', total: 2, done: 1 }));
        eq([mixed.icon, mixed.label, mixed.className, mixed.counter], [stateView('ended').icon, 'beendet', 'state-ended', '1/2'], 'einer fertig, einer mit Fehler');
        eq(gateExpanded(gate({ state: 'done', total: 2, done: 0 }), {}), false, 'zugeklappt wie jedes done');
        eq(gateView(gate({ state: 'done', total: 2, done: 2 })).label, 'fertig', 'alle fertig');
        eq(gateView(gate({ state: 'done', total: 0, done: 0 })).label, 'fertig', 'leeres Gate bleibt fertig');
        eq(gateView(gate({ state: 'running', total: 2, done: 0 })).label, 'läuft', 'laufendes Gate unberührt');
        """);

    [Fact]
    public void Gate_ohne_Eintrag_im_Lauf_aus_seinen_Agenten() => Check("""
        // Nur bei unstimmigen Daten: „Ohne Gate“ aus gateMembers, das run.gates nicht nennt.
        eq(fallbackGate('-1', [agent({ id: 'a', state: 'running' }), agent({ id: 'b', state: 'done' })]),
           { index: -1, title: '', detail: null, state: 'running', total: 2, done: 1 }, 'läuft, solange einer aktiv ist');
        eq(fallbackGate('-1', [agent({ state: 'done' }), agent({ state: 'error' }), undefined]),
           { index: -1, title: '', detail: null, state: 'done', total: 2, done: 1 }, 'sonst fertig; fehlende Agenten zählen nicht');
        const view = gateView(fallbackGate('-1', [agent({ state: 'done' }), agent({ state: 'error' })]));
        eq([view.title, view.label, view.counter], ['Ohne Gate', 'beendet', '1/2'], 'Anzeige wie jedes Gate');
        eq(fallbackGate('3', null), { index: 3, title: '', detail: null, state: 'done', total: 0, done: 0 }, 'ohne Agenten');
        """);

    [Fact]
    public void Endstand_bleibt_nach_dem_Ende_des_Laufs() => Check("""
        const run = runOf([gate({ state: 'done', total: 2, done: 2 })], { state: 'done', finished: iso(700), durationMs: 754000 });
        const h1 = runHeader(run, [], BASE + 1000), h2 = runHeader(run, [], BASE + 99999999);
        eq([h1.duration, h2.duration], ['12:34', '12:34'], 'für jedes now');
        eq([h1.icon, h1.label, h1.className, 'symbol' in h1], [stateView('done').icon, 'fertig', 'state-done', false], 'Kopfsymbol');
        eq([h1.icon, h1.icon in ICONS], [stateView(run.state).icon, true], 'Kopf icon');
        eq(gateExpanded(run.gates[0], {}), false, 'Gate zu');
        const live = runHeader(runOf([], { state: 'running', durationMs: 5000 }), [], BASE + 62000);
        eq(live.duration, '1:02', 'laufender Lauf zählt weiter');
        """);

    [Fact]
    public void Kopf_mit_Namen_Zählern_Tokens_und_Tools() => Check("""
        const agents = [agent({ id: 'a', state: 'running' }), agent({ id: 'b', state: 'running' }), agent({ id: 'c', state: 'waiting' }),
                        agent({ id: 'd', state: 'done' })];
        const h = runHeader(runOf([], { totalTokens: 1234567, totalToolCalls: 87 }), agents, BASE);
        eq([h.name, h.runId, h.tokens, h.tools], ['review', 'wf_1', '1,2M Tokens', '87 Tools'], 'Kennzahlen');
        eq(h.counts, [{ state: 'waiting', count: 1, icon: 'waiting', className: 'state-waiting', text: '1 wartet' },
                      { state: 'running', count: 2, icon: 'running', className: 'state-running', text: '2 laufen' },
                      { state: 'done', count: 1, icon: 'done', className: 'state-done', text: '1 fertig' }], 'Zähler');
        eq(h.counts.every(c => c.icon === stateView(c.state).icon && c.icon in ICONS), true, 'Zähler icon');
        eq(h.counts.some(c => 'symbol' in c), false, 'Zähler ohne Feld symbol');
        const none = runHeader(runOf([], { totalTokens: null, totalToolCalls: null }), [], BASE);
        eq([none.tokens, none.tools], ['–', '–'], 'ohne Summen');
        eq(runHeader(runOf([], { totalToolCalls: 1 }), [], BASE).tools, '1 Tool', 'Einzahl');
        eq(runHeader(runOf([], { runId: null }), [], BASE).runId, '', 'ohne runId');
        """);

    [Fact]
    public void Nur_Regeln_der_Gates_und_der_Kopf_bleiben() => Check("""
        // Plan Stufe 3a, Task 11: Was nur die Workflow-Seite brauchte, fiel mit ihr; der Laufrahmen nutzt den Rest (P13).
        eq([typeof RUN_KEY_PATTERN, typeof runKeyFromHash, typeof isOwnWorkflow, typeof layoutGates, typeof agentRow],
           ['undefined', 'undefined', 'undefined', 'undefined', 'undefined'], 'gefallen');
        eq([typeof gateView, typeof gateExpanded, typeof fallbackGate, typeof runHeader],
           ['function', 'function', 'function', 'function'], 'bleiben');
        """);

    [Fact]
    public void Gates_englisch() => JsModule.LoadWithQuery("?lang=en", "workflow-gates.js", "agent-states.js", "icons.js").Check(Prelude + """
        const pending = gateView(gate({ state: 'pending', index: 1, title: '' }));
        eq([pending.label, pending.title], ['not started yet', 'Gate 2'], 'nicht begonnen');
        eq([gateView(gate({ index: -1, state: 'running' })).title, gateView(gate({ state: 'done', total: 2, done: 1 })).label], ['No gate', 'ended'], 'Ohne Gate, beendet');
        const head = runHeader(runOf([], { totalTokens: 1500, totalToolCalls: 2 }), [agent(), agent({ id: 'b', state: 'waiting' })], BASE + 5000);
        eq([head.tokens.endsWith(' tokens'), head.tools, head.counts.map(c => c.text)], [true, '2 tools', ['1 waiting', '1 running']], 'Kopf');
        eq([pending.label, pending.title, head.tokens, head.tools, ...head.counts.map(c => c.text)].every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
