// HistoryTabTests.cs – Tests für history-tab.js
// Zweck: Anfrage history-request genau einmal nach Anzeige und erstem agents, Versionen (ältere verworfen, verborgen nur
//        merken), Zeilen neueste oben mit wiederverwendeten Knoten, eine Haltestelle mit rollendem tabindex und ↑/↓/Pos1/Ende, Enter und Klick führen zum Agenten bzw. Lauf – nur zu bekannten, sonst aria-disabled,
//        höchstens 200 Zeilen mit „Ältere Einträge zeigen“, weggefallene Einträge und Leersatz, Fokus bei
//        verschwundener Zeile (onFocusLost). Schein-DOM und Daten aus AgentWindowDom; erwartete Uhrzeiten über
//        clockText derselben Maschine. die Pfeile rollen nur #aw-history (scrollWithin), nie das
//        Dokument (Schein-Maße über layout aus AgentWindowDom).
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class HistoryTabTests
{
    private const string Setup = """
        const panel = node('div', 'aw-history', 'aw-history');
        document.body.append(panel);
        const sent = [];
        const opened = [];
        let lost = 0;
        const handlers = {
          send: (type, fields) => sent.push([type, fields]),
          onOpenAgent: (id, ev) => opened.push(['agent', id, ev ? ev.type : null]),
          onOpenRun: (key, ev) => opened.push(['run', key, ev ? ev.type : null]),
          onFocusLost: () => { lost++; },
        };
        const tab = createHistoryTab(panel, handlers);
        const H = (id, kind, f = {}) => ({ id, at: iso(id), kind, agentId: null, name: null, agentKind: null, state: null, runKey: null,
          runName: null, gateIndex: null, gateTitle: null, done: null, total: null, waitKind: null, tool: null, summary: null,
          endedAt: null, durationMs: null, reason: null, ...f });
        const hist = (items, version = 1, dropped = 0) => ({ type: 'history', items, dropped, version });
        const many = n => Array.from({ length: n }, (_, i) => H(i + 1, 'main-done'));
        const rows = () => byClass(panel, 'history-row');
        const ids = () => rows().map(r => r.dataset.historyId);
        const rowOf = id => rows().find(r => r.dataset.historyId === String(id)) ?? null;
        const press = (target, k, f = {}) => target.fire('keydown', { type: 'keydown', key: k, repeat: false, shiftKey: false, ctrlKey: false,
          altKey: false, metaKey: false, isComposing: false, ...f });
        const focused = () => document.activeElement;
        const SNAP = snap([agent('a1')], [runOf([])]);
        const start = () => { tab.shown(); tab.agents(SNAP); };

        """;

    private static void Check(string body) =>
        JsModule.Load("history-tab.js", "agent-states.js", "icons.js").Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + body);

    [Fact]
    public void Fragt_einmal_nach_Anzeige_und_erstem_agents() => Check("""
        eq(sent, [], 'nichts vor Anzeige und Handschlag');
        tab.shown();
        eq(sent, [], 'gezeigt, aber vor dem ersten agents keine Anfrage');
        tab.agents(SNAP);
        eq(sent, [['history-request', {}]], 'nach dem ersten agents genau eine Anfrage');
        tab.hidden();
        tab.shown();
        tab.agents(SNAP);
        eq(sent.length, 1, 'zweites Zeigen und weitere agents: keine weitere Anfrage');

        // Andere Reihenfolge: erst der Handschlag, dann das Zeigen.
        const panel2 = node('div', 'p2', 'aw-history');
        document.body.append(panel2);
        const sent2 = [];
        const tab2 = createHistoryTab(panel2, { send: (type, fields) => sent2.push([type, fields]) });
        tab2.agents(SNAP);
        eq(sent2, [], 'nie gezeigt: keine Anfrage');
        tab2.shown();
        tab2.shown();
        eq(sent2, [['history-request', {}]], 'beim ersten Zeigen nach dem Handschlag, einmal');
        eq([one(panel2, 'history-list').tagName, one(panel2, 'history-list').attrs['aria-label']], ['OL', 'Verlauf'], 'Liste als ol mit Namen');
        """);

    [Fact]
    public void Datum_erscheint_nach_Mitternacht_ohne_neue_Nachricht() => Check("""
        const realNow = Date.now;
        const stamp = H(1, 'main-done').at;
        const ms = Date.parse(stamp);
        try {
          Date.now = () => ms;
          start();
          tab.update(hist([H(1, 'main-done')], 1));
          const clock = text(rowOf(1), 'history-row__time');
          eq(clock.includes('.'), false, 'am selben Tag nur die Uhrzeit');
          tab.hidden();
          tab.shown();
          eq(text(rowOf(1), 'history-row__time'), clock, 'gleicher Tag: unverändert');
          tab.hidden();
          Date.now = () => ms + 2 * 86400000;
          tab.shown();
          const later = text(rowOf(1), 'history-row__time');
          eq(/^\d\d\.\d\d\. /.test(later) && later.endsWith(clock), true, 'nächster Tag: Datum vor der Uhrzeit');
          Date.now = () => ms;
          tab.agents(SNAP);
          Date.now = () => ms + 4 * 86400000;
          tab.agents(snap([agent('a1')], [runOf([])]));
          eq(/^\d\d\.\d\d\. /.test(text(rowOf(1), 'history-row__time')), true, 'auch agents zeichnet bei neuem Tag');
        } finally { Date.now = realNow; }
        """);

    [Fact]
    public void Symbole_der_Zeilen_aus_ICONS_ohne_Drehen() => Check("""
        start();
        tab.update(hist([H(1, 'gate-done', { runKey: 'w1', gateTitle: 'Prüfen', done: 2, total: 2 }), H(2, 'run-started', { runKey: 'w1', runName: 'review' })], 1));
        const done = one(rowOf(1), 'history-row__symbol');
        const glyph = one(done, 'wb-icon');
        eq([glyph.textContent, done.className], [ICONS.done, 'history-row__symbol state-done'], 'gate-done: Symbol done');
        const started = one(one(rowOf(2), 'history-row__symbol'), 'wb-icon');
        eq([started.textContent, started.className.includes('wb-icon--spin')], [ICONS.workflow, false], 'run-started: workflow ohne Drehen');
        eq(one(rowOf(2), 'history-row__symbol').className, 'history-row__symbol state-event', 'run-started: Ereignis ohne Zustandsfarbe');
        // Geänderter Text (fill läuft durch): gleiches Symbol im selben Knoten, der Text ist neu.
        tab.update(hist([H(1, 'gate-done', { runKey: 'w1', gateTitle: 'Prüfen zwei', done: 2, total: 2 }), H(2, 'run-started', { runKey: 'w1', runName: 'review' })], 2));
        eq(text(rowOf(1), 'history-row__text').includes('Prüfen zwei'), true, 'Zeile neu geschrieben');
        eq(one(one(rowOf(1), 'history-row__symbol'), 'wb-icon') === glyph, true, 'neues Zeichnen derselben Zeile: gleicher Knoten');
        """);

    [Fact]
    public void Ältere_Version_wird_verworfen() => Check("""
        start();
        tab.update(hist([H(1, 'main-done'), H(2, 'run-started', { runKey: 'w1', runName: 'review' })], 3));
        eq(ids(), ['2', '1'], 'neueste oben');
        tab.update(hist([H(1, 'main-done')], 3));
        eq(ids(), ['2', '1'], 'gleiche Version verworfen');
        tab.update(hist([H(1, 'main-done')], 2));
        eq(ids(), ['2', '1'], 'ältere Version verworfen');
        tab.update({ type: 'history', items: [], dropped: 0 });
        tab.update(null);
        eq(ids(), ['2', '1'], 'ohne Version verworfen');
        const two = rowOf(2);
        tab.update(hist([H(1, 'main-done'), H(2, 'run-started', { runKey: 'w1', runName: 'review' }), H(3, 'main-failed', { reason: '<i>x</i>' })], 4));
        eq([ids(), rowOf(2) === two], [['3', '2', '1'], true], 'neue Zeile oben, der alte Knoten bleibt');
        const r3 = rowOf(3);
        eq([text(r3, 'history-row__time'), one(one(r3, 'history-row__symbol'), 'wb-icon').textContent === ICONS.error, one(r3, 'history-row__symbol').attrs['aria-hidden'],
          text(r3, 'history-row__label'), text(r3, 'history-row__text'), text(r3, 'history-row__detail')],
          [clockText(iso(3)), true, 'true', '', 'Claude: Fehler', '· <i>x</i>'],
          'Zeit, Zeichen (aria-hidden), Text und Zusatz als Text; das Wort „Fehler“ steht schon im Text');
        eq(one(r3, 'history-row__label').hidden, true, 'Wort für Bildschirmleser dann verborgen');
        eq([one(r3, 'history-row__symbol').className, r3.tagName, r3.attrs.type, r3.dataset.kind], ['history-row__symbol state-error', 'BUTTON', 'button', 'main-failed'],
          'Farbe am Zeichen, echter Knopf');
        eq(one(rowOf(2), 'history-row__detail').hidden, true, 'ohne Zusatz verborgen');

        tab.hidden();
        tab.update(hist([...many(3), H(4, 'main-done')], 5));
        eq(ids(), ['3', '2', '1'], 'verborgen nicht gezeichnet');
        tab.update(hist([H(1, 'main-done')], 5));
        tab.shown();
        eq(ids(), ['4', '3', '2', '1'], 'beim Zeigen der gemerkte Stand (Version 5 bleibt)');
        """);

    [Fact]
    public void Pfeile_bewegen_eine_Haltestelle() => Check("""
        focusEvents = true;
        start();
        tab.update(hist(many(3), 1));
        eq(rows().map(r => r.attrs.tabindex), ['0', '-1', '-1'], 'eine Haltestelle: die oberste Zeile');
        tab.update(hist(many(4), 2));
        eq(rows().map(r => r.attrs.tabindex), ['0', '-1', '-1', '-1'], 'ohne Fokus in der Liste folgt sie der neuesten Zeile');
        rowOf(4).focus();
        const down = press(rowOf(4), 'ArrowDown');
        eq([down.prevented, focused() === rowOf(3), rows().map(r => r.attrs.tabindex)], [true, true, ['-1', '0', '-1', '-1']], '↓');
        // Fix FB-4b: Schein-Maße – der Verlauf rollt (ab y = 0, 60 px hoch), Zeile ‹id› 30 px hoch bei (4 − id) · 30, ihr
        // Rechteck rückt mit dem Bildlauf; die Pfeile rollen nur ihn (nearest über scrollWithin, kein scrollIntoView).
        panel.rect = { left: 0, top: 0, right: 300, bottom: 60 };
        panel.clientHeight = 60;
        panel.scrollHeight = 1000;
        const rowY = n => (4 - Number(n.dataset.historyId)) * 30 - panel.scrollTop;
        layout = n => (n !== panel && panel.contains(n) && 'historyId' in n.dataset
          ? { left: 0, top: rowY(n), right: 300, bottom: rowY(n) + 30 } : null);
        press(focused(), 'End');
        eq([focused() === rowOf(1), panel.scrollTop, scrolled], [true, 60, []], 'Ende: nur der Verlauf rollt, Unterkante an den Rand');
        press(focused(), 'ArrowDown');
        eq([focused() === rowOf(1), panel.scrollTop], [true, 60], '↓ am Ende bleibt');
        press(focused(), 'Home');
        eq([focused() === rowOf(4), panel.scrollTop, scrolled], [true, 0, []], 'Pos1: Oberkante an den Rand');
        press(focused(), 'ArrowUp');
        eq(focused() === rowOf(4), true, '↑ am Anfang bleibt');
        const ctrl = press(focused(), 'ArrowDown', { ctrlKey: true });
        const shift = press(focused(), 'ArrowDown', { shiftKey: true });
        eq([ctrl.prevented, shift.prevented, focused() === rowOf(4)], [false, false, true], 'mit Zusatztaste nicht genommen');
        rowOf(2).focus();
        eq(rows().map(r => r.attrs.tabindex), ['-1', '-1', '0', '-1'], 'Fokus per Maus oder Tab nimmt die Haltestelle mit');

        // Neue Einträge rücken oben nach: der Fokus bleibt auf seiner Zeile.
        tab.update(hist(many(6), 3));
        eq([ids(), focused() === rowOf(2), rows().map(r => r.attrs.tabindex)], [['6', '5', '4', '3', '2', '1'], true, ['-1', '-1', '-1', '-1', '0', '-1']],
          'Fokus und Haltestelle bleiben');
        eq(lost, 0, 'kein Rückfall');
        document.body.focus();
        tab.update(hist(many(7), 4));
        eq(rows().map(r => r.attrs.tabindex).indexOf('0'), 5, 'die vom Nutzer gewählte Haltestelle bleibt auch ohne Fokus (Zeile 2)');
        """);

    [Fact]
    public void Enter_auf_Zeile_führt_zum_Agenten_oder_Lauf() => Check("""
        start();
        tab.update(hist([
          H(1, 'agent-ended', { agentId: 'a1', name: 'A', state: 'done' }),
          H(2, 'run-started', { runKey: 'w1', runName: 'review' }),
          H(3, 'main-done'),
          H(4, 'agent-ended', { agentId: 'weg', name: 'W', state: 'done' }),
          H(5, 'run-ended', { runKey: 'w9', runName: 'alt', state: 'done', total: 1 }),
          H(6, 'wait', { name: 'Hauptsitzung', waitKind: 'question', summary: 'Weiter?' }),
        ], 1));
        const enter = id => press(rowOf(id), 'Enter');
        const e1 = enter(1);
        eq([e1.prevented, opened], [true, [['agent', 'a1', 'keydown']]], 'Agent: onOpenAgent mit dem Ereignis');
        enter(2);
        eq(opened.slice(-1), [['run', 'w1', 'keydown']], 'Lauf: onOpenRun');
        rowOf(1).fire('click', { detail: 1 });
        eq(opened.slice(-1), [['agent', 'a1', 'click']], 'Klick');
        press(rowOf(1), 'Enter', { repeat: true });
        eq(opened.length, 3, 'gehaltene Eingabetaste wirkt nicht');
        for (const id of [3, 4, 5, 6]) {
          enter(id);
          rowOf(id).fire('click', { detail: 1 });
        }
        eq([opened.length, [3, 4, 5, 6].map(id => rowOf(id).attrs['aria-disabled'])], [3, ['true', 'true', 'true', 'true']],
          'ohne Ziel oder mit unbekanntem: aria-disabled, nichts geschieht');
        eq([rowOf(1).attrs['aria-disabled'], rowOf(2).attrs['aria-disabled']], [undefined, undefined], 'bekannte Ziele ohne aria-disabled');
        eq([text(rowOf(6), 'history-row__label'), one(rowOf(6), 'history-row__label').className, one(rowOf(6), 'history-row__label').hidden],
          ['wartet: ', 'history-row__label visually-hidden', false], 'offenes Warten: „wartet“ für Bildschirmleser (steht nicht im Text)');
        tab.agents(snap([agent('a1'), agent('weg')], [runOf([]), runOf([], { key: 'w9' })], 2));
        eq([rowOf(4).attrs['aria-disabled'], rowOf(5).attrs['aria-disabled'], rowOf(3).attrs['aria-disabled']], [undefined, undefined, 'true'],
          'agents macht bekannte Ziele erreichbar');
        enter(4);
        enter(5);
        eq(opened.slice(-2), [['agent', 'weg', 'keydown'], ['run', 'w9', 'keydown']], 'jetzt mit Ziel');
        """);

    [Fact]
    public void Dropped_und_leer() => Check("""
        focusEvents = true;
        start();
        const empty = one(panel, 'history-empty');
        const dropped = one(panel, 'history-dropped');
        eq([empty.hidden, empty.textContent, dropped.hidden, rows().length], [false, 'Noch keine Ereignisse in dieser Sitzung.', true, 0], 'vor den Daten: Leersatz');
        tab.update(hist([], 0));
        eq([empty.hidden, empty.textContent], [false, 'Noch keine Ereignisse in dieser Sitzung.'], 'leerer Verlauf (Version 0)');
        tab.update(hist([H(3, 'main-done'), H(4, 'main-done')], 1, 1));
        eq([empty.hidden, dropped.hidden, dropped.textContent], [true, false, '1 älterer Eintrag wird nicht mehr gehalten.'], 'Einzahl');
        rowOf(3).focus();
        tab.update(hist([H(4, 'main-done'), H(5, 'main-done')], 2, 2));
        eq([dropped.textContent, ids(), lost], ['2 ältere Einträge werden nicht mehr gehalten.', ['5', '4'], 1],
          'Mehrzahl; die Zeile mit dem Fokus fiel weg: onFocusLost');
        eq(rows().map(r => r.attrs.tabindex), ['0', '-1'], 'die Haltestelle springt auf die oberste Zeile');
        tab.update(hist([H(4, 'main-done'), H(5, 'main-done'), H(6, 'main-done')], 3, 2));
        eq(lost, 1, 'ohne Fokus in der Liste kein Rückfall');
        """);

    [Fact]
    public void Höchstens_200_Zeilen_und_Ältere_zeigen() => Check("""
        focusEvents = true;
        start();
        tab.update(hist(many(450), 1));
        const older = one(panel, 'history-older');
        eq([rows().length, ids()[0], ids()[199], older.hidden, older.textContent, older.tagName],
          [200, '450', '251', false, 'Ältere Einträge zeigen (250)', 'BUTTON'], 'die neuesten 200, darunter „Ältere …“');
        eq(panel.childNodes.map(n => n.className), ['history-dropped', 'history-list', 'button history-older', 'history-empty'], 'Folge im Bereich');
        rowOf(251).focus();
        tab.update(hist(many(451), 2));
        eq([rows().length, ids()[0], focused() === rowOf(251), lost], [201, '451', true, 0], 'die Zeile mit dem Fokus bleibt im Fenster');
        older.focus();
        press(older, 'Enter');
        eq([rows().length, older.textContent, focused() === older], [401, 'Ältere Einträge zeigen (50)', true], '200 weitere, Fokus bleibt am Knopf');
        press(older, 'Enter');
        eq([rows().length, older.hidden, focused() === rowOf(50)], [451, true, true], 'alle gezeigt: der Fokus geht auf die erste neue Zeile');
        eq(rowOf(50).attrs.tabindex, '0', 'und nimmt die Haltestelle mit');
        """);

    // Reiter „Verlauf“ mit ?lang=en – Listenname, Leersatz, Zeilen, Hinweise, „Ältere“.
    [Fact]
    public void Verlauf_Reiter_englisch() => JsModule.LoadWithQuery("?lang=en", "history-tab.js", "agent-states.js", "icons.js")
        .Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + """
        focusEvents = true;
        start();
        eq(one(panel, 'history-list').attrs['aria-label'], 'History', 'Listenname');
        const empty = one(panel, 'history-empty');
        eq(empty.textContent, 'No events in this session yet.', 'Leersatz');
        tab.update(hist([H(1, 'main-failed', { reason: 'x' }), H(2, 'run-started', { runKey: 'w1', runName: 'review' })], 1, 1));
        eq(one(rowOf(1), 'history-row__text').textContent, 'Claude: error', 'Claude Fehler');
        eq(one(rowOf(2), 'history-row__text').textContent, 'Workflow review started', 'Lauf gestartet');
        eq(one(panel, 'history-dropped').textContent, '1 older entry is no longer kept.', 'Hinweis');
        tab.update(hist(many(450), 2));
        eq(one(panel, 'history-older').textContent, 'Show older entries (250)', 'Ältere zeigen');
        eq(/[äöüÄÖÜß„“]/.test(panel.textContent), false, 'kein deutsches Zeichen');
        """);
}
