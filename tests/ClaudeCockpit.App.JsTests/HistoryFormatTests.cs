// HistoryFormatTests.cs – Tests für history-format.js (Zeilen der Ansicht „Verlauf“ im Agentenfenster)
// Zweck: historyRow je Art, Warten mit „erledigt“, neueste zuerst, Zeiten des Hosts mit
//        Versatz und 1 bzw. 7 Nachkommastellen (Notiz 13A, Punkt 3), Datum nur, wenn der Eintrag nicht von heute ist,
//        Text bei weggefallenen Einträgen. Erwartete Uhrzeiten rechnet clockText derselben Maschine.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class HistoryFormatTests
{
    private const string Helpers = """
        const AT = '2026-11-03T09:15:04.5+01:00';
        const NOW_MS = parseTime(AT);
        const H = (id, kind, f = {}) => ({ id, at: AT, kind, agentId: null, name: null, agentKind: null, state: null, runKey: null,
          runName: null, gateIndex: null, gateTitle: null, done: null, total: null, waitKind: null, tool: null, summary: null,
          endedAt: null, durationMs: null, reason: null, ...f });
        const T = clockText(AT);
        const pick = item => { const r = historyRow(item, NOW_MS); return [r.time, 'symbol' in r === false, r.label, r.text, r.detail, r.target, r.className]; };

        """;

    private static void Check(string body) => JsModule.Load("history-format.js", "agent-states.js", "icons.js").Check(Helpers + body);

    [Fact]
    public void Zeilen_je_Art() => Check("""
        eq(pick(H(1, 'agent-ended', { agentId: 'a1', name: 'Recherche A', agentKind: 'workflow-agent', state: 'done', runKey: 'w1', runName: 'review' })),
          [T, true, 'fertig', 'Agent „Recherche A“ fertig', 'Workflow review', { agentId: 'a1' }, 'state-done'], 'Agent fertig im Lauf');
        eq(pick(H(2, 'agent-ended', { agentId: 'a2', name: 'Bauen', state: 'error', reason: 'Build <b>kaputt</b>' })),
          [T, true, 'Fehler', 'Agent „Bauen“ mit Fehler', 'Build <b>kaputt</b>', { agentId: 'a2' }, 'state-error'], 'Agent mit Fehler und Grund');
        eq(pick(H(3, 'agent-ended', { agentId: 'a3', name: 'x', state: 'stopped' })).slice(1, 5), [true, 'gestoppt', 'Agent „x“ gestoppt', ''], 'gestoppt');
        eq(pick(H(4, 'agent-ended', { agentId: 'a4', name: 'x', state: 'ended', runKey: 'w2' })).slice(1, 5), [true, 'beendet', 'Agent „x“ beendet', 'Workflow'],
          'beendet; Lauf ohne Namen „Workflow“');
        eq(pick(H(5, 'agent-ended', { agentId: 'a5', state: 'done' })).slice(3, 4), ['Agent fertig'], 'ohne Namen ohne Anführung');
        eq(pick(H(6, 'agent-ended', { agentId: 'a6', name: 'x', state: 'seltsam' })).slice(1, 7),
          [true, 'unbekannt', 'Agent „x“: Zustand unbekannt', '', { agentId: 'a6' }, 'state-unknown'], 'unbekannter Zustand über stateView');
        eq(pick(H(7, 'agent-ended', { name: 'x', state: 'done' }))[5], null, 'ohne Kennung kein Ziel');

        eq(pick(H(8, 'gate-done', { runKey: 'w1', runName: 'review', gateIndex: 1, gateTitle: 'Prüfen', done: 4, total: 4 })),
          [T, true, 'abgeschlossen', 'Gate „Prüfen“ abgeschlossen', '4/4', { runKey: 'w1' }, 'state-done'], 'Gate');
        eq(pick(H(9, 'gate-done', { runKey: 'w1', gateIndex: 1, done: 2, total: 3 })).slice(3, 5), ['Gate 2 abgeschlossen', '2/3'], 'Gate ohne Titel');

        eq(pick(H(10, 'run-started', { runKey: 'w1', runName: 'review' })),
          [T, true, 'gestartet', 'Workflow review gestartet', '', { runKey: 'w1' }, 'state-event'], 'Lauf gestartet (Ereignis ohne Zustandsfarbe, R0-18 g1)');
        eq(pick(H(11, 'run-started', { runKey: 'w3' })).slice(3, 4), ['Workflow gestartet'], 'Lauf ohne Namen');

        eq(pick(H(12, 'run-ended', { runKey: 'w1', runName: 'review', state: 'done', done: 7, total: 7, durationMs: 1020000 })),
          [T, true, 'fertig', 'Workflow review fertig', '7 Agenten · Dauer 17:00', { runKey: 'w1' }, 'state-done'], 'Lauf fertig');
        eq(pick(H(13, 'run-ended', { runKey: 'w1', runName: 'review', state: 'error', done: 0, total: 1, durationMs: 65000 })).slice(1, 7),
          [true, 'Fehler', 'Workflow review mit Fehler beendet', '1 Agent · Dauer 1:05', { runKey: 'w1' }, 'state-error'], 'Lauf mit Fehler');
        eq(pick(H(14, 'run-ended', { runKey: 'w1', runName: 'review', state: 'stopped', done: 1, total: 3 })).slice(1, 7),
          [true, 'gestoppt', 'Workflow review gestoppt', '3 Agenten', { runKey: 'w1' }, 'state-stopped'], 'gestoppt, ohne Dauer');

        eq(pick(H(15, 'main-done')), [T, true, 'fertig', 'Claude fertig', '', null, 'state-done'], 'Claude fertig');
        eq(pick(H(16, 'main-failed', { reason: 'API überlastet' })), [T, true, 'Fehler', 'Claude: Fehler', 'API überlastet', null, 'state-error'],
          'Claude mit Fehler und Grund');
        eq(pick(H(17, 'main-failed')).slice(3, 5), ['Claude: Fehler', ''], 'ohne Grund');
        eq(pick(H(18, 'neu-erfunden')).slice(1, 7), [true, 'unbekannt', 'Unbekanntes Ereignis', '', null, 'state-unknown'], 'unbekannte Art');
        eq(historyRow(H(30, 'main-done'), NOW_MS).icon !== historyRow(H(31, 'main-failed'), NOW_MS).icon, true, 'Fertig und Fehler tragen verschiedene Symbole');
        eq(new Set(['gate-done', 'run-started', 'main-done', 'main-failed', 'neu-erfunden'].map((k, i) => historyRow(H(40 + i, k, { state: 'done' }), NOW_MS).icon)).size, 4, 'Arten tragen Symbole nach R0-10 (gate-done und main-done teilen done)');
        eq([historyRow(H(50, 'agent-ended', { agentId: 'a', state: 'error' }), NOW_MS).icon, historyRow(H(51, 'neu-erfunden'), NOW_MS).icon], [stateView('error').icon, stateView('unbekannt-xyz').icon], 'Symbole kommen aus stateView');
        const ic = item => historyRow(item, NOW_MS).icon;
        eq([ic(H(60, 'gate-done')), ic(H(61, 'run-started')), ic(H(62, 'wait')), ic(H(63, 'wait', { endedAt: AT })), ic(H(64, 'main-done')),
            ic(H(65, 'main-failed')), ic(H(66, 'agent-ended', { state: 'error' })), ic(H(67, 'agent-ended', { state: 'stopped' })),
            ic(H(68, 'run-ended', { state: 'done' })), ic(H(69, 'neu-erfunden'))],
          ['done', 'workflow', 'waiting', 'ended', 'done', 'error', 'error', 'ended', 'done', 'unknown'], 'icon je Art (R0-10, R0-18 g1)');
        eq([ic(H(70, 'agent-ended', { state: 'seltsam' })), ic(H(71, 'run-ended', { state: 'seltsam' }))], ['unknown', 'unknown'], 'unbekannter Zustand');
        eq(['gate-done', 'run-started', 'wait', 'main-done', 'main-failed', 'neu-erfunden'].every((k, i) => ic(H(80 + i, k)) in ICONS), true, 'icon ist Schlüssel von ICONS');
        """);

    [Fact]
    public void Warten_mit_erledigt() => Check("""
        const wait = f => H(20, 'wait', { name: 'Hauptsitzung', waitKind: 'permission', tool: 'Bash', summary: 'git status', ...f });
        eq(pick(wait()), [T, true, 'wartet', 'Freigabe: Bash git status', '', null, 'state-waiting'], 'Freigabe offen');
        const ended = '2026-11-03T09:21:30.1234567+01:00';
        eq(pick(wait({ endedAt: ended, durationMs: 385623 })).slice(1, 7),
          [true, 'erledigt', 'Freigabe: Bash git status', `erledigt ${clockText(ended)}`, null, 'state-stopped'], 'erledigt mit Uhrzeit');
        eq([pick(wait())[6], pick(wait({ endedAt: ended }))[6]], ['state-waiting', 'state-stopped'], 'Klasse offen / erledigt');
        eq(pick(wait({ waitKind: 'question', tool: 'AskUserQuestion', summary: 'Weiter?' }))[3], 'Frage: Weiter?', 'Frage');
        eq(pick(wait({ waitKind: 'question', tool: null, summary: null }))[3], 'Frage', 'Frage ohne Text');
        eq(pick(wait({ tool: null, summary: null }))[3], 'Freigabe', 'Freigabe ohne Werkzeug');
        eq(pick(wait({ summary: null }))[3], 'Freigabe: Bash', 'Freigabe nur mit Werkzeug');
        """);

    [Fact]
    public void Neueste_zuerst() => Check("""
        const items = [H(1, 'main-done'), null, H(2, 'run-started'), { id: 'x', kind: 'main-done' }, { id: 4 }, H(3, 'main-failed'), H(2, 'main-done')];
        eq(historyItemsNewestFirst(items).map(i => i.id), [3, 2, 1], 'neueste oben; Ungültige und doppelte Kennungen fallen weg');
        eq(historyItemsNewestFirst(items)[1].kind, 'run-started', 'bei doppelter Kennung gilt der erste Eintrag');
        eq(items.length, 7, 'Eingabe unverändert');
        eq([historyItemsNewestFirst(null), historyItemsNewestFirst('x')], [[], []], 'keine Liste');
        """);

    [Fact]
    public void Zeiten_mit_Versatz_und_Datum_nur_wenn_nicht_heute() => Check("""
        const one = '2026-11-03T09:15:04.5+01:00';
        const seven = '2026-11-03T23:59:59.9999999-05:00';
        eq([parseTime(one), parseTime(seven)], [Date.UTC(2026, 10, 3, 8, 15, 4, 500), Date.UTC(2026, 10, 4, 4, 59, 59, 999)],
          'Versatz und 1 bzw. 7 Nachkommastellen');
        eq(historyRow(H(1, 'main-done', { at: one }), parseTime(one)).time, clockText(one), 'eine Nachkommastelle, heute: nur HH:MM');
        eq(historyRow(H(1, 'main-done', { at: seven }), parseTime(seven)).time, clockText(seven), 'sieben Nachkommastellen');
        const local = new Date(parseTime(one));
        const day = `${String(local.getDate()).padStart(2, '0')}.${String(local.getMonth() + 1).padStart(2, '0')}. `;
        eq(historyRow(H(1, 'main-done', { at: one }), parseTime(one) + 3 * 86400000).time, day + clockText(one), 'anderer Tag: Datum davor');
        eq(historyRow(H(1, 'main-done', { at: 'gestern' }), NOW_MS).time, '', 'ungültige Zeit');
        eq(historyRow(H(1, 'main-done'), NaN).time, T, 'ohne Uhr nur die Uhrzeit');
        """);

    [Fact]
    public void Weggefallene_und_Leersatz() => Check("""
        eq([historyDroppedText(0), historyDroppedText(-2), historyDroppedText(null)], ['', '', ''], 'keine');
        eq(historyDroppedText(1), '1 älterer Eintrag wird nicht mehr gehalten.', 'Einzahl');
        eq(historyDroppedText(37), '37 ältere Einträge werden nicht mehr gehalten.', 'Mehrzahl');
        eq(EMPTY_HISTORY, 'Noch keine Ereignisse in dieser Sitzung.', 'Leersatz');
        """);

    // Zeilen des Verlaufs mit ?lang=en (Zustandswörter aus agents.js, Anführungszeichen gerade).
    [Fact]
    public void Verlauf_englisch() => JsModule.LoadWithQuery("?lang=en", "history-format.js", "agent-states.js", "icons.js").Check(Helpers + """
        eq(EMPTY_HISTORY, 'No events in this session yet.', 'leer');
        eq(pick(H(1, 'agent-ended', { agentId: 'a1', name: 'Research A', state: 'done', runKey: 'w1', runName: 'review' })).slice(2, 5),
          ['done', 'Agent "Research A" done', 'Workflow review'], 'Agent fertig im Lauf');
        eq(pick(H(2, 'agent-ended', { agentId: 'a2', name: 'Build', state: 'error' })).slice(2, 4), ['error', 'Agent "Build" with an error'], 'mit Fehler');
        eq(pick(H(3, 'agent-ended', { agentId: 'a3', name: 'x', state: 'stopped' }))[3], 'Agent "x" stopped', 'gestoppt');
        eq(pick(H(4, 'agent-ended', { agentId: 'a4', state: 'ended' }))[3], 'Agent ended', 'ohne Namen');
        eq(pick(H(5, 'agent-ended', { agentId: 'a5', name: 'x', state: 'weird' }))[3], 'Agent "x": state unknown', 'unbekannter Zustand');
        eq(pick(H(6, 'gate-done', { runKey: 'w1', runName: 'review', gateIndex: 1, gateTitle: 'Check', done: 4, total: 4 })).slice(2, 5),
          ['completed', 'Gate "Check" completed', '4/4'], 'Gate');
        eq(pick(H(7, 'gate-done', { runKey: 'w1', gateIndex: 1, done: 2, total: 3 }))[3], 'Gate 2 completed', 'Gate ohne Titel');
        eq(pick(H(8, 'run-started', { runKey: 'w1', runName: 'review' })).slice(2, 4), ['started', 'Workflow review started'], 'Lauf gestartet');
        eq(pick(H(9, 'run-ended', { runKey: 'w1', runName: 'review', state: 'done', done: 7, total: 7, durationMs: 1020000 })).slice(3, 5),
          ['Workflow review done', '7 agents · Duration 17:00'], 'Lauf fertig');
        eq(pick(H(10, 'run-ended', { runKey: 'w1', runName: 'review', state: 'error', done: 0, total: 1 })).slice(3, 5),
          ['Workflow review ended with an error', '1 agent'], 'Lauf mit Fehler');
        eq(pick(H(11, 'wait', { waitKind: 'question', summary: 'Which?' })).slice(2, 5), ['waiting', 'Question: Which?', ''], 'Frage');
        eq(pick(H(12, 'wait', { waitKind: 'permission', tool: 'Bash', summary: 'ls' }))[3], 'Permission: Bash ls', 'Freigabe');
        eq(pick(H(13, 'wait', { waitKind: 'permission' }))[3], 'Permission', 'Freigabe ohne Werkzeug');
        eq(pick(H(14, 'wait', { waitKind: 'question', endedAt: AT })).slice(2, 5), ['resolved', 'Question', 'resolved ' + clockText(AT)], 'erledigt');
        eq(pick(H(15, 'main-done')).slice(2, 4), ['done', 'Claude done'], 'Claude fertig');
        eq(pick(H(16, 'main-failed')).slice(2, 4), ['error', 'Claude: error'], 'Claude Fehler');
        eq(pick(H(17, 'neu-erfunden', { state: 'done' }))[3], 'Unknown event', 'unbekannte Art');
        eq([historyDroppedText(1), historyDroppedText(4), historyDroppedText(0)], ['1 older entry is no longer kept.', '4 older entries are no longer kept.', ''], 'Hinweis');
        """);
}
