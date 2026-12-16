// TasksFormatTests.cs – Tests für tasks-format.js
// Zweck: Die reinen Regeln der Seite tasks.html ohne Fenster: Zustände mit Symbol, Text und Farbe,
//        deutsche Zahlen (Kosten „≈ 0,21 $“, Dauer „4:12“), Zeiten in Ortszeit, die Zeilen „Ausführer“
//        mit dem Hinweis ohne Ausführer, Lauf- und Aufgabenzeilen der Liste (Nachlauf, wartet, läuft seit),
//        der Punkt „ungesehen“ wie am Knopf, die Zeilen der Liste mit Aufklappen, Pfeiltasten und die
//        Tasten des Fensters, die Rückfrage beim Löschen, Freigabemodus, MCP-Status und der Kopf des Details. Unbekannte
//        Werte der CLI erscheinen, wie sie sind (Gedächtnis „Werte der CLI ändern sich“). Zeitzone der Engine Europe/Berlin,
//        „jetzt“ ist Di 2026-11-17 10:00 (Ortszeit). Dazu der Quelltext aller tasks-*.js ohne innerHTML und scrollIntoView.
//        die Vermerke „von Claude · ‹Zeit›“ (claudeNote), „von Claude geändert – bitte prüfen“
//        (reviewNote) und ihr Abzeichen in der Liste (taskFlag). formatWhen mit
//        options.relative („gestern“, „morgen“) und taskActions.
// Stand: 2026-12-16
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class TasksFormatTests
{
    private static JsModule Berlin() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-format.js", "texts/task-review.js", "texts/task-rules.js");

    private const string Now = "const now = Date.parse('2026-11-17T10:00:00+01:00');\n";

    [Fact]
    public void Zustaende_mit_Symbol_Text_und_Farbe() => Berlin().Check("""
        const all = ['waiting', 'running', 'done', 'toolDenied', 'quotaExhausted', 'error', 'budgetLimit', 'timeLimit', 'stopped', 'aborted'];
        eq(all.map(stateLabel), ['wartet', 'läuft', 'fertig', 'Werkzeug abgelehnt', 'Kontingent erschöpft', 'Fehler', 'Kostengrenze',
          'Zeitlimit', 'gestoppt', 'abgebrochen'], 'Texte');
        eq(new Set(all.slice(0, 9).map(stateIcon)).size, 9, 'neun verschiedene Symbole');
        eq(stateIcon('aborted'), 'unknown', 'abgebrochen: Symbol „unbekannt“');
        eq(all.map(stateTone), ['waiting', 'running', 'done', 'warn', 'warn', 'error', 'warn', 'warn', 'stopped', 'error'], 'Farben');
        """);

    [Fact]
    public void Unbekannter_Zustand_wird_gezeigt_nicht_verschluckt() => Berlin().Check("""
        eq([stateLabel('paused2'), stateIcon('paused2'), stateTone('paused2')], ['unbekannt (paused2)', 'unknown', 'error'], 'neuer Wert');
        eq(stateLabel('10'), 'unbekannt (10)', 'Zahl aus StateName');
        eq(stateLabel(null), 'unbekannt', 'fehlt');
        eq(stateLabel('constructor'), 'unbekannt (constructor)', 'kein Name aus dem Prototyp');
        eq(stateLabel('a\u0007b'), 'unbekannt (a b)', 'Steuerzeichen als Leerzeichen');
        eq(stateLabel('x'.repeat(60)), `unbekannt (${'x'.repeat(39)}…)`, 'höchstens 40 Zeichen');
        """);

    [Fact]
    public void Kosten_deutsch_mit_Komma_und_Naeherung() => Berlin().Check("""
        eq(formatCost(0.21), '≈ 0,21 $', 'Beispiel des Entwurfs');
        eq(formatCost(0.216), '≈ 0,22 $', 'gerundet');
        eq(formatCost(3), '≈ 3,00 $', 'ganze Zahl');
        eq(formatCost(1234.5), '≈ 1.234,50 $', 'Tausenderpunkt');
        eq(formatCost(0), '≈ 0,00 $', 'null Dollar');
        eq(formatCost(0.004), '< 0,01 $', 'unter einem Cent');
        eq([formatCost(null), formatCost(-1), formatCost(Number.NaN), formatCost('0.21')], ['', '', '', ''], 'ohne gültige Zahl');
        eq([formatBudget(1.5), formatBudget(20), formatBudget(null)], ['1,50 $', '20,00 $', ''], 'Höchstkosten ohne Näherung');
        """);

    [Fact]
    public void Dauer_als_Minuten_und_Sekunden() => Berlin().Check("""
        eq(formatDuration(252000), '4:12', 'Beispiel des Entwurfs');
        eq(formatDuration(0), '0:00', 'null');
        eq(formatDuration(59999), '0:59', 'abgeschnitten, nicht gerundet');
        eq(formatDuration(600000), '10:00', 'zehn Minuten');
        eq(formatDuration(3723000), '1:02:03', 'über eine Stunde');
        eq([formatDuration(null), formatDuration(-5), formatDuration(Number.NaN)], ['', '', ''], 'ohne gültige Zahl');
        """);

    [Fact]
    public void Zeiten_heute_nur_Uhrzeit_sonst_Wochentag_und_Datum() => Berlin().Check(Now + """
        eq(formatWhen('2026-11-17T22:00:00+01:00', now), '22:00', 'heute');
        eq(formatWhen('2026-11-17T00:05:00+01:00', now), '00:05', 'heute früh');
        eq(formatWhen('2026-11-17T21:00:00Z', now), '22:00', 'UTC in Ortszeit');
        eq(formatWhen('2026-11-18T08:00:00+01:00', now), 'Mi 18.11. 08:00', 'morgen');
        eq(formatWhen('2026-11-16T18:00:00+01:00', now), 'Mo 16.11. 18:00', 'gestern');
        eq(formatWhen('2026-07-01T12:00:00+02:00', now), 'Mi 01.07. 12:00', 'Sommerzeit');
        eq(formatWhen('2025-11-17T09:00:00+01:00', now), 'Mo 17.11.2025 09:00', 'anderes Jahr');
        eq(formatWhen('2026-11-17T22:00:00+01:00'), 'Di 17.11.2026 22:00', 'ohne jetzt: lange Form');
        eq([formatWhen('gestern', now), formatWhen(null, now), formatWhen('', now)], ['', '', ''], 'ungültig');
        """);

    [Fact]
    public void Ausfuehrer_Zeilen() => Berlin().Check(Now + """
        eq(runnerLine({ runner: 'self', nextRun: '2026-11-17T22:00:00+01:00' }, now), 'Ausführer: dieses Cockpit · nächster Lauf 22:00', 'dieses');
        eq(runnerLine({ runner: 'self', nextRun: null }, now), 'Ausführer: dieses Cockpit', 'ohne Termin');
        eq(runnerLine({ runner: 'other', nextRun: '2026-11-18T08:00:00+01:00' }, now),
           'Ausführer: ein anderes Cockpit · nächster Lauf Mi 18.11. 08:00', 'anderes');
        eq(runnerLine({ runner: 'none', nextRun: '2026-11-17T22:00:00+01:00' }, now), 'Kein Cockpit führt Aufgaben aus', 'keines');
        eq(runnerLine({ runner: 'off', nextRun: null }, now), 'Automatische Aufgaben sind in diesem Cockpit ausgeschaltet', 'aus');
        eq(runnerLine({ runner: 'later' }, now), 'Ausführer: unbekannt (later)', 'neuer Wert');
        eq(runnerLine(null, now), 'Ausführer: unbekannt', 'ohne Stand');
        """);

    [Fact]
    public void Hinweis_ohne_Ausfuehrer_erklaert_warum_nichts_passiert() => Berlin().Check("""
        eq([runnerNote('self'), runnerNote('other'), runnerNote('later'), runnerNote(undefined)], [null, null, null, null], 'mit Ausführer kein Hinweis');
        eq(runnerNote('none'), 'Gerade führt kein Cockpit Aufgaben aus; ein Cockpit mit eingeschalteten Aufgaben übernimmt das innerhalb von 30 s. '
          + 'Bis dahin bleiben „Jetzt starten“ und „Stoppen“ ohne Wirkung.', 'keines');
        eq(runnerNote('off'), '„tasks.enabled“ ist in diesem Cockpit aus (config.json), und kein anderes führt Aufgaben aus. '
          + '„Jetzt starten“ und „Stoppen“ wirken erst, wenn ein Cockpit mit eingeschalteten Aufgaben läuft.', 'aus');
        """);

    [Fact]
    public void Laufzeile_fertig_mit_Kurzfassung() => Berlin().Check(Now + """
        const run = { runId: '20261117-090000', scheduled: '2026-11-17T09:00:00+01:00', started: '2026-11-17T09:00:02+01:00',
          ended: '2026-11-17T09:04:14+01:00', state: 'done', summary: '3 neue CVEs zu WebView2', costUsd: 0.21, durationMs: 252000,
          catchUp: false, manual: false, seen: true, lastTool: 'WebSearch', detail: null };
        const line = runLine(run, now);
        eq([line.icon, line.label, line.tone, line.when, line.text, line.note, line.running],
           ['done', 'fertig', 'done', '09:00', 'fertig · 3 neue CVEs zu WebView2', null, false], 'Zeile');
        eq(line.title.split('\n'), ['fertig', 'Termin 09:00', 'Start 09:00', 'Dauer 4:12', 'Kosten ≈ 0,21 $ (Schätzung von Claude)'], 'Tooltip');
        const denied = runLine({ ...run, state: 'toolDenied', summary: null }, now);
        eq([denied.icon, denied.text, denied.tone], ['lock','Werkzeug abgelehnt', 'warn'], 'abgelehnt ohne Kurzfassung');
        const manual = runLine({ ...run, scheduled: null, manual: true }, now);
        eq(manual.title.split('\n')[1], 'von Hand gestartet', 'von Hand im Tooltip');
        """);

    [Fact]
    public void Laufzeile_wartet_und_Nachlauf() => Berlin().Check(Now + """
        const timed = runLine({ runId: null, scheduled: '2026-11-17T12:00:00+01:00', started: null, ended: null, state: 'waiting',
          catchUp: false, manual: false, seen: true }, now);
        eq([timed.icon, timed.label, timed.tone, timed.when, timed.text], ['pending','wartet', 'waiting', '12:00', 'wartet'], 'nach Takt');
        const catchUp = runLine({ runId: null, scheduled: '2026-11-16T22:00:00+01:00', state: 'waiting', catchUp: true, manual: false,
          seen: true }, now);
        eq([catchUp.when, catchUp.text], ['', 'wartet · Nachlauf für Mo 16.11. 22:00'], 'Nachlauf wartet');
        const manual = runLine({ runId: null, scheduled: null, state: 'waiting', catchUp: false, manual: true, seen: true }, now);
        eq([manual.when, manual.text], ['', 'wartet · von Hand'], 'von Hand wartet');
        const ranCatchUp = runLine({ runId: '20261117-095000', scheduled: '2026-11-16T22:00:00+01:00', started: '2026-11-17T09:50:00+01:00',
          ended: '2026-11-17T09:51:00+01:00', state: 'done', summary: 'Nichts Neues', catchUp: true, manual: false, seen: false }, now);
        eq([ranCatchUp.when, ranCatchUp.text], ['09:50', 'fertig · Nachlauf für Mo 16.11. 22:00 · Nichts Neues'], 'Nachlauf gelaufen');
        eq(ranCatchUp.title.split('\n')[1], 'Nachlauf für Mo 16.11. 22:00', 'Tooltip nennt den Termin');
        """);

    [Fact]
    public void Laufzeile_laeuft_seit_mit_letztem_Werkzeug() => Berlin().Check(Now + """
        const run = { runId: '20261117-095800', scheduled: null, started: '2026-11-17T09:58:00+01:00', ended: null, state: 'running',
          catchUp: false, manual: true, seen: false, lastTool: 'WebFetch', durationMs: null };
        const line = runLine(run, now);
        eq([line.icon, line.tone, line.when, line.text, line.running], ['running','running', '09:58', 'läuft seit 2:00 · WebFetch', true], 'läuft');
        eq(runLine({ ...run, lastTool: null }, now).text, 'läuft seit 2:00', 'ohne Werkzeug');
        eq(runLine({ ...run, started: '2026-11-17T10:00:05+01:00' }, now).text, 'läuft seit 0:00 · WebFetch', 'Uhr knapp vor dem Start');
        eq(runLine({ ...run, started: null }, now).text, 'läuft · WebFetch', 'ohne Start');
        """);

    [Fact]
    public void Laufzeile_Hinweis_des_Cockpits_als_kleine_Zeile() => Berlin().Check(Now + """
        const line = runLine({ runId: '20261117-090000', started: '2026-11-17T09:00:00+01:00', state: 'error', summary: null,
          detail: '3 ältere Termine verpasst · claude.exe nicht gefunden', catchUp: false, manual: false, seen: false }, now);
        eq([line.text, line.note], ['Fehler', '3 ältere Termine verpasst · claude.exe nicht gefunden'], 'Hinweis');
        eq(runLine({ state: 'done', detail: '' }, now).note, null, 'leerer Hinweis');
        eq(runLine({ state: 'unbekannt2', summary: 'x' }, now).text, 'unbekannt (unbekannt2) · x', 'unbekannter Zustand');
        eq(runLine(null, now).text, 'unbekannt', 'ohne Lauf');
        """);

    [Fact]
    public void Ungesehen_wie_der_Punkt_am_Knopf() => Berlin().Check("""
        const task = { toastOnDone: false };
        eq(runUnseen({ state: 'done', seen: false }, task), false, 'fertig ohne Toast');
        eq(runUnseen({ state: 'done', seen: false }, { toastOnDone: true }), true, 'fertig mit Toast');
        eq(runUnseen({ state: 'toolDenied', seen: false }, task), true, 'abgelehnt');
        eq(runUnseen({ state: 'toolDenied', seen: true }, task), false, 'gesehen');
        eq(runUnseen({ state: 'stopped', seen: false }, task), false, 'gestoppt (Ruling P-3)');
        eq(runUnseen({ state: 'running', seen: false }, task), false, 'läuft');
        eq(runUnseen({ state: 'waiting', seen: true }, task), false, 'wartet');
        eq(runUnseen({ state: 'later', seen: false }, task), true, 'unbekannt ≠ fertig');
        eq(runUnseen(null, task), false, 'ohne Lauf');
        """);

    [Fact]
    public void Aufgabenzeile_Takt_naechster_Termin_pausiert() => Berlin().Check(Now + """
        const task = { id: '0000000a', name: 'Sicherheits-Recherche', describe: 'alle 4 Stunden ab 8:00', active: true,
          nextRuns: ['2026-11-17T12:00:00+01:00', '2026-11-17T16:00:00+01:00', '2026-11-18T00:00:00+01:00'] };
        eq(taskLine(task, now), { name: 'Sicherheits-Recherche', describe: 'alle 4 Stunden ab 8:00', next: '12:00', paused: false,
          title: 'Nächste Termine: 12:00, 16:00, Mi 18.11. 00:00' }, 'aktiv');
        eq(taskLine({ ...task, active: false, nextRuns: [] }, now),
          { name: 'Sicherheits-Recherche', describe: 'alle 4 Stunden ab 8:00', next: 'pausiert', paused: true, title: '' }, 'pausiert');
        eq(taskLine({ ...task, nextRuns: [] }, now).next, '', 'ohne Termin (nur von Hand)');
        eq(taskLine({}, now).name, '', 'ohne Felder');
        """);

    private const string Sample = """
        const run = (id, state = 'done') => ({ runId: id, state, scheduled: null, started: null, seen: true });
        const state = { runner: 'self', nextRun: null, warnings: [], tasks: [
          { id: '0000000a', name: 'A', runs: [{ runId: null, state: 'waiting', scheduled: null, seen: true }, run('20261117-090000'),
            run('20261117-050000'), run('20261117-010000'), run('20261116-210000')] },
          { id: '0000000b', name: 'B', runs: [run('20261117-080000', 'toolDenied')] },
          { id: '0000000c', name: 'C', runs: [] },
          { id: 7, name: 'kaputt', runs: [] },
          { id: '0000000d', name: 'D', runs: 'kaputt' },
        ] };
        const keys = rows => rows.map(r => r.key);

        """;

    [Fact]
    public void Zeilen_der_Liste_mit_Aufklappen_und_weiteren_Laeufen() => Berlin().Check(Sample + """
        eq(RUNS_SHOWN, 3, 'drei Läufe je Aufgabe ohne Aufklappen');
        const rows = taskRows(state, { collapsed: new Set(), showAll: new Set() });
        eq(keys(rows), ['t:0000000a', 'w:0000000a:0', 'r:0000000a:20261117-090000', 'r:0000000a:20261117-050000', 'm:0000000a',
          't:0000000b', 'r:0000000b:20261117-080000', 't:0000000c', 't:0000000d'], 'Standard');
        eq(rows.map(r => r.kind), ['task', 'waiting', 'run', 'run', 'more', 'task', 'run', 'task', 'task'], 'Arten');
        eq(rows.map(r => r.level), [1, 2, 2, 2, 2, 1, 2, 1, 1], 'Ebenen');
        eq([rows[0].expanded, rows[5].expanded, rows[7].expanded], [true, true, null], 'aufgeklappt, ohne Läufe nichts zu klappen');
        eq([rows[4].count, moreLabel(rows[4])], [2, '2 weitere Läufe zeigen'], 'weitere');
        eq([rows[2].taskId, rows[2].runId, rows[1].runId], ['0000000a', '20261117-090000', null], 'Kennungen');
        const closed = taskRows(state, { collapsed: new Set(['0000000a']), showAll: new Set() });
        eq(keys(closed).slice(0, 2), ['t:0000000a', 't:0000000b'], 'zugeklappt');
        eq(closed[0].expanded, false, 'aria-expanded false');
        const all = taskRows(state, { collapsed: new Set(), showAll: new Set(['0000000a']) });
        eq(keys(all).slice(0, 7), ['t:0000000a', 'w:0000000a:0', 'r:0000000a:20261117-090000', 'r:0000000a:20261117-050000',
          'r:0000000a:20261117-010000', 'r:0000000a:20261116-210000', 'm:0000000a'], 'alle');
        eq(moreLabel(all[6]), 'Weniger Läufe zeigen', 'zurück');
        eq(moreLabel({ kind: 'more', count: 1 }), '1 weiteren Lauf zeigen', 'Einzahl');
        eq(keys(taskRows(null, {})), [], 'ohne Stand');
        """);

    [Fact]
    public void Pfeile_waehlen_und_klappen() => Berlin().Check(Sample + """
        const rows = taskRows(state, { collapsed: new Set(['0000000b']), showAll: new Set() });
        eq(treeStep(rows, 't:0000000a', 'ArrowDown'), { select: 'w:0000000a:0' }, 'runter');
        eq(treeStep(rows, 't:0000000a', 'ArrowUp'), { select: 't:0000000a' }, 'oben bleibt');
        eq(treeStep(rows, 't:0000000a', 'End'), { select: 't:0000000d' }, 'Ende');
        eq(treeStep(rows, 'm:0000000a', 'Home'), { select: 't:0000000a' }, 'Pos1');
        eq(treeStep(rows, 'x', 'ArrowDown'), { select: 't:0000000a' }, 'unbekannt → erste');
        eq(treeStep(rows, 't:0000000a', 'ArrowRight'), { select: 'w:0000000a:0' }, 'rechts: aufgeklappt → erster Lauf');
        eq(treeStep(rows, 't:0000000b', 'ArrowRight'), { expand: '0000000b' }, 'rechts: zugeklappt → aufklappen');
        eq(treeStep(rows, 't:0000000c', 'ArrowRight'), null, 'rechts: ohne Läufe nichts');
        eq(treeStep(rows, 'r:0000000a:20261117-090000', 'ArrowRight'), null, 'rechts im Lauf nichts');
        eq(treeStep(rows, 'r:0000000a:20261117-090000', 'ArrowLeft'), { select: 't:0000000a' }, 'links im Lauf → Aufgabe');
        eq(treeStep(rows, 'm:0000000a', 'ArrowLeft'), { select: 't:0000000a' }, 'links auf „weitere“ → Aufgabe');
        eq(treeStep(rows, 't:0000000a', 'ArrowLeft'), { collapse: '0000000a' }, 'links: zuklappen');
        eq(treeStep(rows, 't:0000000b', 'ArrowLeft'), null, 'links: schon zu');
        eq(treeStep(rows, 't:0000000a', 'a'), null, 'andere Taste');
        eq(treeStep([], 'x', 'ArrowDown'), null, 'leere Liste');
        """);

    [Fact]
    public void Tasten_des_Fensters() => Berlin().Check("""
        const k = (key, more = {}) => ({ type: 'keydown', key, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false,
          repeat: false, isComposing: false, keyCode: 0, ...more });
        const tree = { area: 'tree', overlay: false };
        eq(tasksKeyAction(k('F4', { altKey: true, keyCode: 115 }), { area: 'tree', overlay: true }), 'close', 'Alt+F4 immer');
        eq(tasksKeyAction(k('ArrowDown'), { area: 'tree', overlay: true }), null, 'Dialog offen: er bedient sich selbst');
        eq(tasksKeyAction(k('Enter', { ctrlKey: true }), { area: 'other', overlay: false }), 'run-now', 'Strg+Enter überall');
        eq(tasksKeyAction(k('Enter', { ctrlKey: true, repeat: true }), tree), 'swallow', 'gehalten: nur einmal');
        eq(tasksKeyAction(k('Enter', { ctrlKey: true, shiftKey: true }), tree), null, 'Strg+Umschalt+Enter nicht');
        eq(['ArrowDown', 'ArrowUp', 'Home', 'End', 'ArrowLeft', 'ArrowRight'].map(key => tasksKeyAction(k(key), tree)),
           ['step', 'step', 'step', 'step', 'step', 'step'], 'Pfeile in der Liste');
        eq(tasksKeyAction(k('Enter'), tree), 'open', 'Enter öffnet');
        eq(tasksKeyAction(k('Enter', { repeat: true }), tree), 'swallow', 'Enter gehalten');
        eq(tasksKeyAction(k('Delete'), tree), 'delete', 'Entf löscht nach Rückfrage');
        eq(tasksKeyAction(k('Delete', { shiftKey: true }), tree), null, 'Umschalt+Entf nicht');
        eq(tasksKeyAction(k('Delete', { repeat: true }), tree), 'swallow', 'Entf gehalten: eine Rückfrage');
        eq(tasksKeyAction(k('ArrowDown'), { area: 'other', overlay: false }), null, 'Pfeile außerhalb der Liste: Element');
        eq(tasksKeyAction(k('Delete'), { area: 'detail', overlay: false }), null, 'Entf im Detail nicht');
        eq(tasksKeyAction(k('Escape'), { area: 'detail', overlay: false }), 'back', 'Esc im Detail → zurück in die Liste');
        eq(tasksKeyAction(k('Escape'), tree), null, 'Esc in der Liste nichts (schließt nie das Fenster)');
        eq(tasksKeyAction({ ...k('Enter'), type: 'keyup' }, tree), null, 'keyup');
        eq(tasksKeyAction(k('Enter', { isComposing: true }), tree), null, 'IME');
        """);

    [Fact]
    public void Rueckfrage_nennt_den_Namen() => Berlin().Check("""
        eq(deleteQuestion({ name: 'Outlook prüfen', runs: [{ state: 'done', runId: '20261117-080000' }] }),
          { title: 'Aufgabe „Outlook prüfen“ löschen?', text: 'Die Aufgabe und ihre gespeicherten Läufe werden gelöscht.' }, 'ohne laufenden Lauf');
        eq(deleteQuestion({ name: 'Outlook prüfen', runs: [{ state: 'running', runId: '20261117-080000' }] }).text,
          'Die Aufgabe und ihre gespeicherten Läufe werden gelöscht. Der laufende Lauf wird vorher gestoppt.', 'mit laufendem Lauf');
        eq(deleteQuestion(null).title, 'Aufgabe „“ löschen?', 'ohne Aufgabe');
        """);

    [Fact]
    public void Freigabemodus_und_MCP_Status_in_Worten() => Berlin().Check("""
        eq(['inherit', 'default', 'acceptEdits', 'auto', 'neu'].map(approvalLabel),
           ['Wie deine Sitzungen', 'Nur erlaubte Werkzeuge', 'Dateien ändern erlaubt', 'Auto', 'neu'], 'Freigabe der Aufgabe');
        eq([permissionLabel('bypassPermissions'), permissionLabel('acceptEdits'), permissionLabel('default'), permissionLabel('neu'), permissionLabel(null)],
           ['volle Rechte ohne Rückfrage (bypassPermissions)', 'Dateien ändern erlaubt (acceptEdits)', 'Nur erlaubte Werkzeuge (default)', 'neu', ''],
           'Freigabemodus des Laufs laut Claude');
        const bare = v => ({ text: v.text, tone: v.tone });
        eq(bare(mcpStatusView('connected')), { text: 'verbunden', tone: 'done' }, 'verbunden');
        eq(bare(mcpStatusView('needs-auth')), { text: 'Anmeldung nötig', tone: 'warn' }, 'Anmeldung');
        eq(bare(mcpStatusView('failed')), { text: 'fehlgeschlagen', tone: 'error' }, 'fehlgeschlagen');
        eq(new Set(['connected', 'needs-auth', 'failed', 'pending'].map(s => mcpStatusView(s).icon)).size, 4, 'vier verschiedene Symbole');
        eq(mcpStatusView('pending'), { icon: 'pending', text: 'verbindet', tone: 'waiting' }, 'verbindet');
        eq(mcpStatusView('weird'), { icon: 'unknown', text: 'weird', tone: 'idle' }, 'unbekannt roh');
        eq(mcpStatusView(null), { icon: 'unknown', text: 'unbekannt', tone: 'idle' }, 'fehlt');
        eq(mcpSummary([{ name: 'a', status: 'connected' }, { name: 'b', status: 'needs-auth' }, { name: 'c', status: 'connected' }]),
           '3 MCP-Server · 2 verbunden · 1 Anmeldung nötig', 'Zusammenfassung');
        eq([mcpSummary([]), mcpSummary(null)], ['', ''], 'ohne Server');
        """);

    [Fact]
    public void Detailkopf_mit_Dauer_Kosten_Modell_und_Freigabe() => Berlin().Check(Now + """
        const detail = { taskId: '0000000a', runId: '20261117-090000', state: 'done', scheduled: '2026-11-17T09:00:00+01:00',
          started: '2026-11-17T09:00:02+01:00', ended: '2026-11-17T09:04:14+01:00', catchUp: false, manual: false, summary: 'x',
          costUsd: 0.21, durationMs: 252000, lastTool: 'WebSearch', detail: null, model: 'claude-sonnet-4-5', permissionMode: 'acceptEdits' };
        const head = detailHead(detail, now);
        eq([head.icon, head.label, head.tone, head.note], ['done','fertig', 'done', null], 'Zustand');
        eq(head.facts, [{ text: '4:12', title: 'Dauer' }, { text: '≈ 0,21 $', title: 'Kosten: Schätzung von Claude', note: 'Schätzung von Claude' },
          { text: 'claude-sonnet-4-5', title: 'Modell' }], 'Kopfzeile');
        eq(head.meta, [['Termin', '09:00'], ['Start', '09:00'], ['Ende', '09:04'], ['Freigabe', 'Dateien ändern erlaubt (acceptEdits)']], 'Angaben');
        const running = detailHead({ ...detail, state: 'running', ended: null, durationMs: null, costUsd: null, model: null,
          permissionMode: null, started: '2026-11-17T09:58:00+01:00', lastTool: 'WebFetch', catchUp: true,
          scheduled: '2026-11-16T22:00:00+01:00', detail: '3 ältere Termine verpasst' }, now);
        eq(running.facts, [{ text: 'läuft seit 2:00', title: 'Dauer' }], 'läuft');
        eq(running.meta, [['Nachlauf für', 'Mo 16.11. 22:00'], ['Start', '09:58'], ['Letztes Werkzeug', 'WebFetch']], 'Nachlauf');
        eq(running.note, '3 ältere Termine verpasst', 'Hinweis');
        eq(detailHead({ ...detail, scheduled: null, manual: true }, now).meta[0], ['Gestartet', 'von Hand'], 'von Hand');
        """);

    // Vermerke „von Claude · ‹Zeit›“ und „von Claude geändert – bitte prüfen“.
    [Fact]
    public void claudeNote_heute_und_anderer_Tag() => Berlin().Check(Now + """
        eq(claudeNote({ claudeChangedAt: '2026-11-17T09:05:12+01:00' }, now), 'von Claude · 09:05', 'heute nur die Uhrzeit');
        eq(claudeNote({ claudeChangedAt: '2026-11-16T18:30:00+01:00' }, now), 'von Claude · Mo 16.11. 18:30', 'anderer Tag mit Datum');
        eq(claudeNote({ claudeChangedAt: '2025-11-17T09:00:00+01:00' }, now), 'von Claude · Mo 17.11.2025 09:00', 'anderes Jahr');
        eq(claudeNote({ claudeChangedAt: '2026-11-17T08:05:12Z' }, now), 'von Claude · 09:05', 'UTC in Ortszeit');
        eq(claudeNote({ claudeChangedAt: '2026-11-17T09:05:12+01:00' }), 'von Claude · Di 17.11.2026 09:05', 'ohne jetzt: lange Form');
        eq(claudeNote({ claudeChangedAt: 'gestern' }, now), 'von Claude', 'unlesbare Zeit: der Vermerk bleibt sichtbar');
        eq(claudeNote({ claudeChangedAt: '2026-11-17T09:05:12+01:00', needsReview: true }, now), 'von Claude · 09:05', 'auch bei bitte prüfen');
        eq([claudeNote({ claudeChangedAt: null }, now), claudeNote({}, now), claudeNote(null, now), claudeNote({ claudeChangedAt: 5 }, now),
            claudeNote({ claudeChangedAt: '' }, now)], [null, null, null, null, null], 'ohne Vermerk');
        """);

    [Fact]
    public void reviewNote_nur_bei_needsReview() => Berlin().Check("""
        eq(REVIEW_NOTE, 'von Claude geändert – bitte prüfen', 'Text des Vermerks');
        eq(reviewNote({ needsReview: true, claudeChangedAt: '2026-11-17T09:05:12+01:00' }), REVIEW_NOTE, 'bitte prüfen');
        eq(reviewNote({ needsReview: true }), REVIEW_NOTE, 'auch ohne Zeit');
        eq([reviewNote({ needsReview: false, claudeChangedAt: '2026-11-17T09:05:12+01:00' }), reviewNote({}), reviewNote(null),
            reviewNote({ needsReview: 'true' }), reviewNote({ needsReview: 1 })], [null, null, null, null, null], 'nur ein echtes true');
        """);

    [Fact]
    public void Vermerk_der_Listenzeile() => Berlin().Check(Now + """
        eq(taskFlag({ claudeChangedAt: '2026-11-17T09:05:12+01:00' }, now), { text: 'von Claude · 09:05', tone: 'info', title: 'von Claude · 09:05', icon: 'agents' }, 'von Claude');
        eq(taskFlag({ claudeChangedAt: '2026-11-16T18:30:00+01:00', needsReview: true }, now),
           { text: 'bitte prüfen · Mo 16.11. 18:30', tone: 'warn', title: 'von Claude geändert – bitte prüfen · Mo 16.11. 18:30', icon: 'warn' }, 'bitte prüfen geht vor, Zeit sichtbar');
        eq(taskFlag({ needsReview: true }, now), { text: 'bitte prüfen', tone: 'warn', title: 'von Claude geändert – bitte prüfen', icon: 'warn' }, 'ohne Zeit');
        eq(taskFlag({ claudeChangedAt: 'gestern' }, now), { text: 'von Claude', tone: 'info', title: 'von Claude', icon: 'agents' }, 'unlesbare Zeit');
        eq([taskFlag({ claudeChangedAt: null, needsReview: false }, now), taskFlag({}, now), taskFlag(null, now)], [null, null, null], 'ohne Vermerk');
        """);

    // „gestern ‹Zeit›“ und „morgen ‹Zeit›“ nur mit der Option relative.
    [Fact]
    public void formatWhen_relativ_gestern_heute_morgen() => Berlin().Check(Now + """
        const rel = { relative: true };
        eq(formatWhen('2026-11-17T22:00:00+01:00', now, rel), '22:00', 'heute nur die Uhrzeit');
        eq(formatWhen('2026-11-16T18:00:00+01:00', now, rel), 'gestern 18:00', 'gestern');
        eq(formatWhen('2026-11-18T08:00:00+01:00', now, rel), 'morgen 08:00', 'morgen');
        eq(formatWhen('2026-11-15T09:00:00+01:00', now, rel), 'So 15.11. 09:00', 'vorgestern mit Datum');
        eq(formatWhen('2026-11-19T07:30:00+01:00', now, rel), 'Do 19.11. 07:30', 'übermorgen mit Datum');
        eq(formatWhen('2025-11-17T09:00:00+01:00', now, rel), 'Mo 17.11.2025 09:00', 'anderes Jahr');
        eq(formatWhen('2026-11-16T23:59:00+01:00', Date.parse('2026-11-17T00:00:30+01:00'), rel), 'gestern 23:59', 'kurz nach Mitternacht');
        eq(formatWhen('2027-01-01T00:15:00+01:00', Date.parse('2026-12-31T23:30:00+01:00'), rel), 'morgen 00:15', 'morgen im neuen Jahr');
        eq(formatWhen('2026-12-31T18:00:00+01:00', Date.parse('2027-01-01T08:00:00+01:00'), rel), 'gestern 18:00', 'gestern im alten Jahr');
        eq(formatWhen('2026-10-25T01:30:00+02:00', Date.parse('2026-10-26T00:30:00+01:00'), rel), 'gestern 01:30', 'über das Ende der Sommerzeit');
        eq(formatWhen('2026-03-29T00:30:00+01:00', Date.parse('2026-03-30T00:30:00+02:00'), rel), 'gestern 00:30', 'über den Beginn der Sommerzeit');
        eq(formatWhen('2026-11-18T08:00:00+01:00', undefined, rel), 'Mi 18.11.2026 08:00', 'ohne jetzt: lange Form');
        eq([formatWhen('gestern', now, rel), formatWhen(null, now, rel)], ['', ''], 'ungültig');
        // Ohne die Option (auch null oder relative: false) wie bisher: das Fenster bleibt gleich.
        eq([formatWhen('2026-11-18T08:00:00+01:00', now), formatWhen('2026-11-18T08:00:00+01:00', now, { relative: false }),
            formatWhen('2026-11-18T08:00:00+01:00', now, null), formatWhen('2026-11-16T18:00:00+01:00', now, {})],
           ['Mi 18.11. 08:00', 'Mi 18.11. 08:00', 'Mi 18.11. 08:00', 'Mo 16.11. 18:00'], 'ohne Option mit Wochentag und Datum');
        """);

    // die Formate liefern Namen aus ICONS, zusätzlich zu den Zeichen.
    private static JsModule WithIcons() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-format.js", "icons.js");

    [Fact]
    public void Zustaende_liefern_Symbolnamen_aus_ICONS() => WithIcons().Check(Now + """
        const names = { waiting: 'pending', running: 'running', done: 'done', toolDenied: 'lock', quotaExhausted: 'usage', error: 'error',
          budgetLimit: 'budget', timeLimit: 'tasks', stopped: 'ended', aborted: 'unknown' };
        for (const [state, name] of Object.entries(names)) {
          eq(stateIcon(state), name, 'stateIcon ' + state);
          eq(Object.hasOwn(ICONS, name), true, 'Name in ICONS: ' + name);
        }
        eq([stateIcon('paused2'), stateIcon(null), stateIcon(undefined)], ['unknown', 'unknown', 'unknown'], 'unbekannt');
        const run = { runId: '20261117-090000', scheduled: '2026-11-17T09:00:00+01:00', started: '2026-11-17T09:00:02+01:00',
          state: 'done', catchUp: false, manual: false, seen: true };
        eq(runLine(run, now).icon, 'done', 'runLine fertig');
        eq(runLine({ ...run, state: 'running' }, now).icon, 'running', 'runLine läuft');
        eq(runLine({ ...run, state: 'budgetLimit' }, now).icon, 'budget', 'runLine Kostengrenze');
        eq(runLine({ ...run, runId: null, state: 'waiting' }, now).icon, 'pending', 'runLine wartet');
        eq(runLine({ ...run, state: 'seltsam' }, now).icon, 'unknown', 'runLine unbekannt');
        eq(detailHead({ state: 'toolDenied' }, now).icon, 'lock', 'detailHead');
        eq(detailHead({ state: 'stopped' }, now).icon, 'ended', 'detailHead gestoppt');
        eq(detailHead(null, now).icon, 'unknown', 'detailHead ohne Angaben');
        // Task 5b: keine Zeichen mehr, nur noch Namen.
        eq([typeof stateSymbol, typeof WARN_SYMBOL, typeof PAUSE_SYMBOL, typeof PLAY_SYMBOL], ['undefined', 'undefined', 'undefined', 'undefined'],
           'Zeichen und Konstanten entfallen');
        eq([Object.hasOwn(runLine(run, now), 'symbol'), Object.hasOwn(detailHead({ state: 'done' }, now), 'symbol')], [false, false], 'kein Feld symbol');
        """);

    [Fact]
    public void MCP_Status_liefert_Symbolnamen_aus_ICONS() => WithIcons().Check("""
        eq(['connected', 'needs-auth', 'failed', 'pending', 'seltsam', null].map(s => mcpStatusView(s).icon),
           ['check', 'warn', 'error', 'pending', 'unknown', 'unknown'], 'Namen');
        eq(['check', 'warn', 'error', 'pending', 'unknown'].every(n => Object.hasOwn(ICONS, n)), true, 'alle in ICONS');
        eq(Object.hasOwn(mcpStatusView('connected'), 'symbol'), false, 'kein Feld symbol');
        """);

    [Fact]
    public void Abzeichen_der_Aufgabe_liefert_Symbolnamen() => WithIcons().Check(Now + """
        eq(taskFlag({ needsReview: true }, now).text, 'bitte prüfen', 'Text ohne Zeichen');
        eq(taskFlag({ needsReview: true }, now).icon, 'warn', 'bitte prüfen');
        eq(taskFlag({ needsReview: true, claudeChangedAt: '2026-11-16T18:30:00+01:00' }, now).icon, 'warn', 'bitte prüfen mit Zeit');
        eq(taskFlag({ claudeChangedAt: '2026-11-17T09:05:12+01:00' }, now).icon, 'agents', 'von Claude');
        eq(taskFlag({ claudeChangedAt: 'gestern' }, now).icon, 'agents', 'von Claude, unlesbare Zeit');
        eq(['warn', 'agents'].every(n => Object.hasOwn(ICONS, n)), true, 'in ICONS');
        eq(taskFlag({}, now), null, 'ohne Vermerk');
        """);

    [Fact]
    public void Knopfwoerter_wie_die_Zentrale() => Berlin().Check("""
        const T = TASK_ACTION_TEXTS;
        // Task 11A: der Grund der Sperre verweist auf den Prüf-Dialog (Entwurf 5.4); reviewResume entfällt, review ist der Titel des Einstiegs.
        eq([T.edit, T.resume, T.reviewLock], ['Aufgabe bearbeiten', 'Aktivieren: es zählt der nächste Termin',
          'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.'], 'Bearbeiten, Aktivieren');
        eq([T.pause, T.review, Object.hasOwn(T, 'reviewResume')], ['Pausieren: keine Läufe und kein Nachholen, bis du sie aktivierst',
          'Claudes Änderung ansehen: aktivieren, zurücknehmen oder die Prüfung verwerfen', false], 'Pausieren');
        eq(Object.values(T).filter(v => plainWords(v) !== v), [], 'keine Zeichen');
        eq([T.runNow, T.continue, T.noDenials, T.noTask], ['Einen Lauf jetzt einreihen (Strg+Enter)',
          'Neues Cockpit im Ordner der Aufgabe, das dieses Gespräch fortsetzt', 'Dieser Lauf hat keine abgelehnten Werkzeuge.',
          'Erst links eine Aufgabe wählen.'], 'unverändert');
        """);

    // taskActions ist die Logik des Fußes des Fensters (drawToolbar), Sperren ohne Knöpfe.
    [Fact]
    public void taskActions_wie_der_Fuss_des_Fensters() => Berlin().Check("""
        const T = TASK_ACTION_TEXTS;
        eq(T, { noTask: 'Erst links eine Aufgabe wählen.', noForm: 'Das Formular für Aufgaben ist noch nicht da.',
          reviewLock: 'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.',
          review: 'Claudes Änderung ansehen: aktivieren, zurücknehmen oder die Prüfung verwerfen',
          runNow: 'Einen Lauf jetzt einreihen (Strg+Enter)', edit: 'Aufgabe bearbeiten',
          pause: 'Pausieren: keine Läufe und kein Nachholen, bis du sie aktivierst', resume: 'Aktivieren: es zählt der nächste Termin',
          remove: 'Aufgabe samt ihren Läufen löschen (Entf), mit Rückfrage', stop: 'Den laufenden Lauf dieser Aufgabe beenden',
          notRunning: 'Kein Lauf dieser Aufgabe läuft.',
          allow: 'Vorgeschlagene Regeln prüfen, als erlaubte Werkzeuge übernehmen und einen Lauf einreihen',
          noDenials: 'Dieser Lauf hat keine abgelehnten Werkzeuge.',
          continue: 'Neues Cockpit im Ordner der Aufgabe, das dieses Gespräch fortsetzt',
          continueNoSession: 'Ohne Sitzungskennung (Lauf ohne Ergebnis) lässt sich der Lauf nicht fortsetzen.',
          continueRunning: 'Erst nach dem Ende des Laufs möglich.', continueLoading: 'Der Lauf wird noch geladen.' }, 'Texte des Fensters');
        const off = text => ({ enabled: false, reason: text, title: text });
        const on = text => ({ enabled: true, reason: null, title: text });
        const base = { id: '0000000a', name: 'A', active: true, needsReview: false, claudeChangedAt: null, runs: [] };
        // Ohne Wahl
        eq(taskActions(null, { selectionKind: null, runner: 'self', hasForm: true }), {
          runNow: off(T.noTask), edit: off(T.noTask), pause: { ...off(T.noTask), resume: false, toReview: false, changedAt: null },
          review: { enabled: false, reason: null, title: T.review, changedAt: null },
          remove: off(T.noTask), stop: { ...off(T.noTask), runId: null }, allow: { ...off(T.noDenials), review: false },
          continue: off(T.continueLoading) }, 'ohne Wahl alles gesperrt');
        eq(taskActions(null, { hasForm: false }).edit, off(T.noForm), 'ohne Formular und ohne Wahl: zuerst das Formular');
        // Aufgabe gewählt, Ausführer da, Formular da
        const a = taskActions(base, { selectionKind: 'task', runner: 'self', hasForm: true });
        eq([a.runNow, a.edit, a.remove, a.stop], [on(T.runNow), on(T.edit), on(T.remove), { ...off(T.notRunning), runId: null }], 'ohne Lauf kein Stoppen');
        eq(a.pause, { ...on(T.pause), resume: false, toReview: false, changedAt: null }, 'Pausieren');
        // Ohne Formular
        eq(taskActions(base, { selectionKind: 'task', runner: 'self', hasForm: false }).edit, off(T.noForm), 'ohne Formular kein Ändern');
        eq(taskActions(base).edit, off(T.noForm), 'ohne Angaben: kein Formular');
        // Lauf läuft (nur mit Kennung; ein wartender ohne runId zählt nicht)
        const running = { ...base, runs: [{ runId: null, state: 'waiting' }, { runId: '20261117-090000', state: 'running' }] };
        const RUN = '20261117-090000';
        eq(taskActions(running, { selectionKind: 'task', runner: 'self', hasForm: true }).stop, { ...on(T.stop), runId: RUN }, 'Stoppen frei, mit dem Lauf');
        eq(taskActions({ ...base, runs: [{ runId: null, state: 'running' }] }, { runner: 'self' }).stop, { ...off(T.notRunning), runId: null },
           'ohne Kennung nicht');
        eq(taskActions(running, { selectionKind: 'task', runner: 'self', hasForm: true }).runNow, on(T.runNow), 'Jetzt starten reiht ein');
        // Ohne Ausführer: bedienbar, der Titel nennt den Grund
        for (const runner of ['none', 'off']) {
          const r = taskActions(running, { selectionKind: 'task', runner, hasForm: true });
          eq([r.runNow, r.stop], [on(runnerNote(runner)), { ...on(runnerNote(runner)), runId: RUN }], 'ohne Ausführer (' + runner + ')');
        }
        // Pausiert
        const paused = { ...base, active: false };
        eq(taskActions(paused, { selectionKind: 'task', runner: 'self', hasForm: true }).pause,
           { ...on(T.resume), resume: true, toReview: false, changedAt: null }, 'Fortsetzen');
        // Bitte prüfen (Task 11A, D3 umgekehrt): Jetzt starten gesperrt (vor dem Satz ohne Ausführer); Fortsetzen einer pausierten
        // Aufgabe öffnet den Prüf-Dialog (toReview), aus jeder Wahl, nie ein Stand außer aus der Aufgabe
        const at = '2026-11-17T09:05:12+01:00';
        const review = { ...base, active: false, needsReview: true, claudeChangedAt: at };
        const rt = taskActions(review, { selectionKind: 'task', runner: 'none', hasForm: true });
        eq([rt.runNow, rt.edit], [off(T.reviewLock), on(T.edit)], 'gesperrt mit Grund, Ändern frei');
        eq(rt.pause, { ...on(T.review), resume: true, toReview: true, changedAt: at }, 'öffnet den Dialog, Titel des Einstiegs');
        eq(['run', 'waiting', 'more', null].map(selectionKind => {
          const p = taskActions(review, { selectionKind, runner: 'self', hasForm: true }).pause;
          return [p.toReview, p.changedAt];
        }), [[true, null], [true, null], [true, null], [true, null]], 'aus jeder Wahl der Dialog; nie ein Stand außer aus der Aufgabe');
        // Von Claude ohne „bitte prüfen“: Stand nur aus dem Detail der Aufgabe (R-F1, R-F10)
        const byClaude = { ...base, claudeChangedAt: at };
        eq([taskActions(byClaude, { selectionKind: 'task' }).pause.changedAt, taskActions(byClaude, { selectionKind: 'run' }).pause.changedAt,
            taskActions({ ...base, claudeChangedAt: '' }, { selectionKind: 'task' }).pause.changedAt], [at, null, null], 'changedAt');
        // Eigene Texte (Zentrale) ersetzen nur die genannten
        const own = taskActions(review, { selectionKind: 'task', runner: 'self', hasForm: true, texts: { reviewLock: 'Erst prüfen und aktivieren.' } });
        eq([own.runNow.reason, own.pause.title], ['Erst prüfen und aktivieren.', T.review], 'Texte von außen');
        """);

    [Fact]
    public void taskActions_Pruefen_bei_Vermerk() => Berlin().Check("""
        const T = TASK_ACTION_TEXTS;
        const E = taskReviewTexts.entry;
        const off = text => ({ enabled: false, reason: text, title: text });
        const on = text => ({ enabled: true, reason: null, title: text });
        const at = '2026-11-17T09:05:12+01:00';
        const base = { id: '0000000a', name: 'A', active: true, needsReview: false, claudeChangedAt: null, runs: [] };
        const pausedR = { ...base, active: false, needsReview: true, claudeChangedAt: at };
        const activeR = { ...pausedR, active: true };
        const of = (task, more = {}) => taskActions(task, { selectionKind: 'task', runner: 'self', hasForm: true, ...more });
        // pausiert + Vermerk: Einstieg frei, Fortsetzen öffnet den Dialog
        const p = of(pausedR);
        eq(p.review, { enabled: true, reason: null, title: E.title, changedAt: at }, 'review frei, Titel und Stand der Aufgabe');
        eq([p.pause.toReview, p.pause.resume, p.pause.title], [true, true, E.title], 'Fortsetzen öffnet den Dialog');
        // aktiv + Vermerk: review frei, aber Pausieren hält sofort an wie in 1.4.0
        const a = of(activeR);
        eq(a.review, { enabled: true, reason: null, title: E.title, changedAt: at }, 'aktiv: review frei');
        eq(a.pause, { ...on(T.pause), resume: false, toReview: false, changedAt: at }, 'aktiv: Pausieren wie 1.4.0 (D3 umgekehrt)');
        // ohne Formular: gesperrt mit dem Grund; Fortsetzen ebenso (kein Dialog möglich)
        const nf = of(pausedR, { hasForm: false });
        eq(nf.review, { enabled: false, reason: T.noForm, title: T.noForm, changedAt: at }, 'ohne Formular gesperrt');
        eq([nf.pause.enabled, nf.pause.title, nf.pause.toReview], [false, T.noForm, true], 'Fortsetzen ohne Formular gesperrt');
        eq(of(activeR, { hasForm: false }).pause, { ...on(T.pause), resume: false, toReview: false, changedAt: at }, 'Pausieren braucht kein Formular');
        // ohne Vermerk
        const n = of(base);
        eq(n.review, { enabled: false, reason: null, title: E.title, changedAt: null }, 'ohne Vermerk kein Einstieg');
        eq(of({ ...base, active: false }).pause.toReview, false, 'pausiert ohne Vermerk: kein Dialog');
        // alte Form: ohne die Schlüssel needsReview und claudeChangedAt wie 1.4.0
        const old = { id: '0000000a', name: 'A', active: false, runs: [] };
        const o = of(old);
        eq([o.review.enabled, o.pause.toReview, o.pause.title, o.runNow.enabled], [false, false, T.resume, true], 'alte Form');
        // Sperrsatz: Jetzt starten und Erlauben sagen, wohin es geht
        eq(a.runNow, off(E.lock), 'runNow gesperrt mit entry.lock');
        const denied = { taskId: '0000000a', runId: 'r', state: 'toolDenied', denials: [{ tool: 'WebFetch', suggestion: 'WebFetch' }] };
        eq(of(activeR, { selectionKind: 'run', detail: denied }).allow, { ...off(E.lock), review: true }, 'allow gesperrt mit entry.lock');
        eq(E.lock.includes('Auftrag prüfen'), true, 'der Grund nennt den Einstieg');
        """);

    // „Erlauben …“, „Im Gespräch fortsetzen“ und der laufende Lauf stehen nur hier.
    [Fact]
    public void taskActions_Erlauben_Fortsetzen_und_laufender_Lauf() => Berlin().Check("""
        const T = TASK_ACTION_TEXTS;
        const off = text => ({ enabled: false, reason: text, title: text });
        const on = text => ({ enabled: true, reason: null, title: text });
        const base = { id: '0000000a', name: 'A', active: true, needsReview: false, claudeChangedAt: null, runs: [] };
        const review = { ...base, active: false, needsReview: true, claudeChangedAt: '2026-11-17T09:05:12+01:00' };
        const denied = { taskId: '0000000a', runId: '20261117-090000', state: 'toolDenied', ended: '2026-11-17T09:04:14+01:00', canContinue: true,
          denials: [null, { tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] };
        const of = (task, detail, more = {}) => taskActions(task, { selectionKind: 'run', runner: 'self', hasForm: true, detail, ...more });
        // Erlauben: nur mit Ablehnungen, nicht bei „bitte prüfen“, nur mit Formular (Reihenfolge der Gründe wie im Fenster)
        eq(of(base, denied).allow, { ...on(T.allow), review: false }, 'frei');
        eq(of(base, { ...denied, denials: [null] }).allow, { ...off(T.noDenials), review: false }, 'ohne Ablehnungen');
        eq(of(base, null).allow, { ...off(T.noDenials), review: false }, 'ohne Detail');
        eq(of(review, denied, { hasForm: false }).allow, { ...off(T.reviewLock), review: true }, 'bitte prüfen vor dem Formular');
        eq(T.reviewLock, taskReviewTexts.entry.lock, 'Grund = entry.lock');
        eq(of(base, denied, { hasForm: false }).allow, { ...off(T.noForm), review: false }, 'ohne Formular');
        // Im Gespräch fortsetzen: nur mit Detail und canContinue; Gründe wie der Knopf des Fensters
        eq(of(base, denied).continue, on(T.continue), 'frei');
        eq(of(base, { ...denied, canContinue: false }).continue, off(T.continueNoSession), 'beendet ohne Sitzung');
        eq(of(base, { ...denied, canContinue: false, ended: null }).continue, off(T.continueRunning), 'läuft noch');
        eq(of(base, null).continue, off(T.continueLoading), 'Detail fehlt noch');
        eq(of(review, denied).continue, on(T.continue), 'bitte prüfen sperrt das Fortsetzen nicht');
        // Eigene Texte
        eq(of(review, denied, { texts: { reviewLock: 'Erst prüfen und aktivieren.' } }).allow.reason, 'Erst prüfen und aktivieren.', 'Texte von außen');
        """);

    [Fact]
    public void Quelltext_ohne_innerHTML_und_scrollIntoView()
    {
        // Regeln des Bereichs: Inhalte aus dem Host und aus Claudes Ergebnis nie über innerHTML (nur Text und Knoten aus el(),
        // das Ergebnis über markdown-dom.js), Bildlauf nur über scrollWithin (dom.js), keine Dialoge des Browsers.
        var files = Directory.GetFiles(JsModule.Root, "tasks-*.js").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["tasks-format.js", "tasks-main.js", "tasks-page.js"], files);
        foreach (var file in files)
        {
            // Code ohne Kommentare (Block- und Zeilenkommentare; die Köpfe nennen die Regeln selbst).
            var source = Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, file!)), @"/\*.*?\*/", "", RegexOptions.Singleline);
            var code = Regex.Replace(source, @"^\s*//.*$", "", RegexOptions.Multiline);
            Assert.DoesNotMatch(@"\binnerHTML\b|\bouterHTML\b|insertAdjacentHTML|document\.write|scrollIntoView|\bconfirm\(|\balert\(|\bprompt\(", code);
        }
    }

    private const string AllowSetup = """
        const T = TASK_ACTION_TEXTS;
        const off = text => ({ enabled: false, reason: text, title: text });
        const base = { id: '0000000a', name: 'A', active: true, needsReview: false, claudeChangedAt: null, runs: [] };
        const mk = (denials, f = {}) => ({ taskId: '0000000a', runId: '20261117-090000', state: 'toolDenied', canContinue: true, denials, ...f });
        const of = d => taskActions(base, { selectionKind: 'run', runner: 'self', hasForm: true, detail: d }).allow;
        """;

    // bewusst ersetzt – vorher Allow_gesperrt_ohne_Regeln_mit_Hinweis und
    // Allow_gesperrt_ohne_Regeln (Sperre mit noRulesHint bzw. noRules). Ohne enge Regel bietet der Dialog breitere an.
    [Fact]
    public void Allow_frei_auch_ohne_enge_Regel() => Berlin().Check(AllowSetup + """
        const on = text => ({ enabled: true, reason: null, title: text });
        eq(of(mk([{ tool: 'Bash', rules: [], broadRules: ['Bash'], folderChange: true }], { folderHint: 'Hinweis' })), { ...on(T.allow), review: false },
          'Ordnerwechsel mit Hinweis: frei');
        eq(of(mk([{ tool: 'Bash', rules: [] }, { tool: 'Bash', rules: [] }])), { ...on(T.allow), review: false }, 'ohne enge Regel und ohne breite: frei');
        eq(of(mk([{ tool: 'Bash', rules: [] }], { folderHint: '' })).enabled, true, 'leerer Hinweis: frei');
        eq([Object.hasOwn(T, 'noRules'), Object.hasOwn(T, 'noRulesHint')], [false, false], 'die Sätze der Sperre entfallen');
        const review = { ...base, active: false, needsReview: true, claudeChangedAt: '2026-11-17T09:05:12+01:00' };
        eq(taskActions(review, { selectionKind: 'run', runner: 'self', hasForm: true, detail: mk([{ tool: 'Bash', rules: [] }]) }).allow,
          { ...off(T.reviewLock), review: true }, 'gesperrt bleibt es bei „bitte prüfen“');
        eq(taskActions(base, { selectionKind: 'run', runner: 'self', hasForm: false, detail: mk([{ tool: 'Bash', rules: [] }]) }).allow,
          { ...off(T.noForm), review: false }, 'und ohne Formular');
        """);

    [Fact]
    public void Allow_frei_mit_einer_Regel() => Berlin().Check(AllowSetup + """
        const a = of(mk([{ tool: 'Bash', rules: [], folderChange: true }, { tool: 'Bash', rules: ['Bash(npm *)'] }], { folderHint: 'Hinweis' }));
        eq([a.enabled, a.reason, a.title], [true, null, T.allow], 'eine Regel genügt');
        """);

    [Fact]
    public void Allow_alte_Form() => Berlin().Check(AllowSetup + """
        const a = of(mk([{ tool: 'WebSearch', detail: null, suggestion: 'WebSearch' }]));
        eq([a.enabled, a.title], [true, T.allow], 'ohne rules wie heute frei');
        eq(of(mk([{ tool: 'WebSearch', suggestion: null }])).enabled, true, 'auch ohne Vorschlag frei (Werkzeugname)');
        """);

    // Zeilen unter einer Ablehnung (nur an Codes und Feldern, nie am Wortlaut)
    [Fact]
    public void Hinweise_einer_Ablehnung() => Berlin().Check("""
        const R = taskRulesTexts, D = R.denial;
        eq(denialNotes({ coveredBy: 'mcp__claude_ai_X__*', connector: true }, R),
          [{ kind: 'covered', text: D.covered({ rule: 'mcp__claude_ai_X__*' }) + ' ' + D.coveredConnector }], 'trotz Regel und Konnektor: ein Eintrag');
        eq(denialNotes({ coveredBy: 'Bash(*)' }, R), [{ kind: 'covered', text: D.covered({ rule: 'Bash(*)' }) }], 'trotz Regel ohne Konnektor');
        eq(denialNotes({ connector: true }, R), [{ kind: 'connector', text: D.connector }], 'nur Konnektor');
        eq(denialNotes({ connector: 'ja', coveredBy: 7 }, R), [], 'nur true und nur Text zählen');
        eq(denialNotes({ reason: 'Organization policy requires approval', reasonType: 'rule' }, R),
          [{ kind: 'reason', text: 'Organization policy requires approval' }], 'Begründung genau als Text');
        eq([5, '', '   ', null, {}].map(reason => denialNotes({ reason }, R)), [[], [], [], [], []], 'Begründung nur als nicht leerer Text');
        eq(denialNotes({ broadRules: ['Bash'] }, R), [{ kind: 'broader', text: D.broader, rules: ['Bash'] }], 'breiter');
        eq(denialNotes({ broadRules: ['', 7, ' Bash '] }, R), [{ kind: 'broader', text: D.broader, rules: ['Bash'] }], 'nur Texte, getrimmt');
        eq(denialNotes({ broadRules: [] }, R), [], 'ohne Regel kein Eintrag');
        eq(denialNotes({ reason: 'r', connector: true, coveredBy: 'Bash(*)', broadRules: ['Bash'] }, R).map(n => n.kind),
          ['broader', 'covered', 'reason'], 'Folge: breiter, trotz Regel (mit Konnektor im selben Eintrag), Begründung');
        eq(denialNotes({ reason: 'r', connector: true, broadRules: ['WebFetch'] }, R).map(n => n.kind), ['broader', 'connector', 'reason'], 'Folge mit Konnektor allein');
        eq([{ tool: 'Bash', rules: ['Bash(npm *)'], suggestion: 'Bash(npm *)' }, { tool: 'WebFetch' }, null, 'x', 4, undefined].map(d => denialNotes(d, R)),
          [[], [], [], [], [], []], 'alte Form und Unsinn: keine Einträge');
        """);
}
