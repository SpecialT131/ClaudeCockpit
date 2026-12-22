// CentralTasksFormatTests.cs – Tests der reinen Regeln des Bereichs „Aufgaben“ der Zentrale
// Stand: 2026-12-22
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class CentralTasksFormatTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks-format.js").Check(Data + body);

    /// <summary>Uhr und Daten wie vom Host.</summary>
    private const string Data = """
        const NOW = Date.parse('2026-10-21T10:10:00Z');   // Mittwoch, 12:10 in Berlin
        const loc = (day, hm) => `2026-10-${day}T${hm}:00+02:00`;
        const task = (id, f = {}) => ({ id, name: 'Aufgabe ' + id, prompt: 'Tu etwas', folder: 'C:\\Projekte\\Alpha', active: true,
          needsReview: false, claudeChangedAt: null, describe: 'täglich um 02:00', nextRuns: [], runs: [], toastOnDone: false, ...f });
        const run = (runId, state, f = {}) => ({ runId, state, scheduled: null, started: loc(21, '02:00'), ended: null, summary: '',
          costUsd: null, durationMs: null, catchUp: false, manual: false, seen: true, lastTool: null, detail: null, ...f });
        const ALPHA = { key: 'p:c:\\projekte\\alpha', cwd: 'C:\\Projekte\\Alpha', name: 'Alpha' };
        const BETA = { key: 'p:d:\\beta', cwd: 'D:\\Beta', name: 'Beta-Projekt' };
        const ids = list => list.map(t => t.id);

        """;

    [Fact]   // 4.12: Wort, Symbol und Farbe je Zustand; „eingereiht“ statt „wartet“ (1, Punkt 5); Unbekanntes roh
    public void TASK_RUN_LOOK_alle_zehn_Zustaende_und_unbekannt() => Check("""
        eq(Object.keys(TASK_RUN_LOOK), ['waiting', 'running', 'done', 'toolDenied', 'quotaExhausted', 'error', 'budgetLimit', 'timeLimit',
          'stopped', 'aborted'], 'die zehn Zustände aus run.json');
        eq(Object.values(TASK_RUN_LOOK).map(l => [l.word, l.icon, l.tone]), [
          ['eingereiht', '\uE823', 'queued'], ['läuft', '\uE895', 'running'], ['fertig', '\uE930', 'done'],
          ['Werkzeug abgelehnt', '\uE72E', 'warn'], ['Kontingent erschöpft', '\uEC4A', 'warn'], ['Fehler', '\uEA39', 'error'],
          ['Kostengrenze', '\uE8C7', 'warn'], ['Zeitlimit', '\uE916', 'warn'], ['gestoppt', '\uE71A', 'ended'], ['abgebrochen', '\uE9CE', 'error']],
          'Wort, Codepunkt und Ton nach 4.12');
        eq([Object.isFrozen(TASK_RUN_LOOK), Object.isFrozen(TASK_RUN_LOOK.done)], [true, true], 'eingefroren');
        eq([runLook('fertigNeu'), runLook(null), runLook('')], [
          { word: 'unbekannt (fertigNeu)', icon: '\uE9CE', tone: 'unknown' }, { word: 'unbekannt', icon: '\uE9CE', tone: 'unknown' },
          { word: 'unbekannt', icon: '\uE9CE', tone: 'unknown' }], 'unbekannt: Wort mit dem Wert, Unknown in der zweiten Textfarbe');
        eq(runLook('x\u0007'.repeat(30)).word.length <= 'unbekannt ()'.length + 40, true, 'Wert aus Claudes Daten gekürzt');
        eq(runLook('done'), TASK_RUN_LOOK.done, 'bekannte Zustände aus der Tabelle');
        """);

    [Fact]   // „Alle Projekte“ und Projekt; Vergleich über folderKey
    public void tasksScope_Projekt_gleich_ohne_Gross_Klein_und_Schlusstrenner() => Check("""
        const all = tasksScope('all', { projects: [ALPHA] });
        eq([all.kind, all.folders, all.count], ['all', [], 0], 'Alle Projekte');
        const p = tasksScope(ALPHA.key, { projects: [ALPHA, BETA] });
        eq([p.kind, p.folders, p.name, p.path, p.title, p.count], ['folder', ['c:\\projekte\\alpha'], 'Alpha', 'C:\\Projekte\\Alpha', null, 1],
          'Projekt: sein Ordner, Name und Pfad');
        const tasks = [task('b0000001'), task('b0000002', { folder: 'c:/projekte/ALPHA/' }), task('b0000003', { folder: 'C:\\Projekte\\Alpha\\buchhaltung' }),
          task('b0000004', { folder: 'C:\\Projekte\\AlphaX' }), task('b0000005', { folder: 'D:\\Beta' }), task('b0000006', { folder: '' }),
          task('b0000007', { folder: null })];
        const scoped = scopeTasks(tasks, p);
        eq([ids(scoped.tasks), scoped.subfolders], [['b0000001', 'b0000002'], 1],
          'gleich ohne Groß-/Kleinschreibung, „/“ und „\\“ am Ende; AlphaX nicht, der Unterordner nur gezählt');
        eq(ids(scopeTasks(tasks, all).tasks), ids(tasks), 'Alle Projekte: alle, auch ohne Ordner');
        const gone = tasksScope('p:c:\\projekte\\weg', { projects: [ALPHA] });
        eq([gone.kind, gone.folders, gone.path], ['folder', ['c:\\projekte\\weg'], null], 'Projekt nicht (mehr) im Band: Ordner aus dem Schlüssel');
        const remembered = tasksScope('p:d:\\beta', { projects: [], remembered: { key: 'p:d:\\beta', project: BETA } });
        eq([remembered.name, remembered.path], ['Beta-Projekt', 'D:\\Beta'], 'zuletzt bekannter Stand der Auswahl (Code K10)');
        eq(tasksScope('unknown', { projects: [ALPHA] }).kind, 'unknown', 'Gruppe „Ordner unbekannt“ des Bands');
        eq(tasksScope('Unsinn', {}).kind, 'all', 'unbekannter Schlüssel: Alle Projekte');
        """);

    [Fact]   // 4.2: Unterordner zählen, verschwinden aber nicht still; auch unter einem Laufwerk
    public void scopeTasks_Unterordner_nur_gezaehlt() => Check("""
        const root = tasksScope('p:c:\\', { projects: [{ key: 'p:c:\\', cwd: 'C:\\', name: 'C:\\' }] });
        const list = [task('c0000001', { folder: 'C:\\' }), task('c0000002', { folder: 'C:\\Werk' }), task('c0000003', { folder: 'c:\\werk\\tief' }),
          task('c0000004', { folder: 'D:\\Werk' })];
        const s = scopeTasks(list, root);
        eq([ids(s.tasks), s.subfolders], [['c0000001'], 2], 'Laufwerk: gleich nur C:\\, die tieferen gezählt');
        const alpha = tasksScope(ALPHA.key, { projects: [ALPHA] });
        eq(scopeTasks([task('c0000005', { folder: 'C:\\Projekte\\Alpha\\a' }), task('c0000006', { folder: 'C:\\Projekte\\Alpha\\b\\c' })], alpha),
          { tasks: [], subfolders: 2 }, 'nur in Unterordnern: leer mit Zahl');
        eq(scopeTasks(null, alpha), { tasks: [], subfolders: 0 }, 'ohne Stand nichts');
        eq(scopeTasks([null, 'x', task('c0000007')], alpha).tasks.length, 1, 'ungültige Einträge fallen weg');
        eq(scopeTasks(list, tasksScope('unknown', {})), { tasks: [], subfolders: 0 }, 'Ordner unbekannt: keine');
        """);

    [Fact]   // 4.2: Sitzung mit Ordner = Ordner der Sitzung; Titel für den Chip „Ordner der Sitzung“
    public void tasksScope_Sitzung_mit_Ordner() => Check("""
        const S = '0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d01';
        const sessions = [{ sessionId: S, cwd: 'D:\\Beta\\', title: 'Zentrale bauen' }];
        const s = tasksScope('s:' + S, { sessions, projects: [ALPHA, BETA] });
        eq([s.kind, s.folders, s.name, s.path, s.title], ['folder', ['d:\\beta'], 'Beta-Projekt', 'D:\\Beta\\', 'Zentrale bauen'],
          'Ordner, Name des Projekts, Pfad und Titel der Sitzung');
        const own = tasksScope('s:' + S, { sessions: [{ sessionId: S, cwd: 'E:\\Neu', title: '' }], projects: [ALPHA] });
        eq([own.name, own.title], ['Neu', 'Neu'], 'ohne Projekt im Band: letzter Teil des Ordners; Titel wie im Band');
        eq(tasksScope('s:' + S, { sessions: [], projects: [] }).kind, 'none', 'Sitzung nicht in den Daten: none');
        eq(tasksScope('s:' + S, { sessions: [], remembered: { key: 's:' + S, row: sessions[0] } }).folders, ['d:\\beta'],
          'zuletzt bekannte Zeile (Code K10)');
        """);

    [Fact]   // 4.2, 4.11: Sitzung ohne Ordner – keine Aufgaben, Zustand „Ordner unbekannt“
    public void tasksScope_Sitzung_ohne_Ordner_unknown() => Check("""
        const S = '0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d02';
        const u = tasksScope('s:' + S, { sessions: [{ sessionId: S, cwd: null, title: 'Ohne Ordner' }], projects: [ALPHA] });
        eq([u.kind, u.folders, u.title], ['unknown', [], 'Ohne Ordner'], 'unknown mit dem Titel der Sitzung');
        eq(scopeTasks([task('d0000001')], u).tasks, [], 'keine Aufgaben');
        eq(tabBadge({ tasks: [task('d0000001')] }, u), { count: null, dot: false, label: 'Aufgaben' }, 'keine Zahl am Reiter');
        """);

    [Fact]   // Vereinigung der Ordner der Spalten; beendete bzw. fehlende Spalte
    public void tasksScope_Nebeneinander_Vereinigung_der_Spalten() => Check("""
        const S1 = '0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d11', S2 = '0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d12', S3 = '0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d13';
        const S4 = '0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d14';
        const sessions = [{ sessionId: S1, cwd: 'C:\\Projekte\\Alpha', state: 'working' }, { sessionId: S2, cwd: 'D:\\Beta', state: 'ended' },
          { sessionId: S3, cwd: 'd:\\beta\\', state: 'working' }];
        const side = tasksScope('side', { sessions, frame: { maxColumns: 3, columns: [S1, S2, S3, S4] } });
        eq([side.kind, side.folders, side.count], ['side', ['c:\\projekte\\alpha', 'd:\\beta'], 2],
          'Ordner aller Spalten ohne Doppel; eine beendete Spalte zählt, eine fehlende nicht');
        const list = [task('e0000001'), task('e0000002', { folder: 'D:\\Beta' }), task('e0000003', { folder: 'D:\\Gamma' }),
          task('e0000004', { folder: 'D:\\Beta\\unter' })];
        eq(scopeTasks(list, side), { tasks: [list[0], list[1]], subfolders: 1 },
          'Vereinigung; Unterordner der Spaltenordner gezählt (Fix-Runde 1, R7-2: keine Aufgabe verschwindet still)');
        const nested = { kind: 'side', folders: ['c:\\a', 'c:\\a\\b'], name: null, path: null, title: null, count: 2 };
        eq(scopeTasks([task('e0000005', { folder: 'C:\\A\\B' }), task('e0000006', { folder: 'C:\\A\\C' }), task('e0000007', { folder: 'C:\\A\\B\\D' })], nested),
          { tasks: [task('e0000005', { folder: 'C:\\A\\B' })], subfolders: 2 }, 'Spalte unter Spalte: gleich zählt als Treffer, jede Aufgabe höchstens einmal gezählt');
        eq(tasksScope('side', { sessions, frame: null }), { kind: 'side', folders: [], name: null, path: null, title: null, count: 0 },
          'ohne Nebeneinander: leer');
        """);

    [Fact]   // 4.5: Zahlen der Segmente; „Pausiert“ zählt die zu prüfenden mit
    public void filterCounts_Pausiert_zaehlt_bitte_pruefen_mit() => Check("""
        const list = [task('f0000001'), task('f0000002', { runs: [run('r1', 'running')] }), task('f0000003', { active: false }),
          task('f0000004', { active: false, needsReview: true }), task('f0000005', { active: undefined })];
        eq(filterCounts(list), { all: 5, active: 3, paused: 2, review: 1 }, 'laufende sind aktiv; ohne active gilt aktiv');
        eq(filterCounts([]), { all: 0, active: 0, paused: 0, review: 0 }, 'leer');
        eq(TASK_FILTERS, ['all', 'active', 'paused', 'review'], 'Folge der Segmente');
        """);

    [Fact]   // 4.5: Filter und Suche (Name und Auftrag, ohne Groß-/Kleinschreibung)
    public void filterTasks_Filter_und_Suche_in_Name_und_Auftrag() => Check("""
        const list = [task('f1000001', { name: 'Morgendlicher Bericht' }), task('f1000002', { name: 'Nachtbuild', prompt: 'Schreibe einen BERICHT' }),
          task('f1000003', { name: 'Pausiert', active: false }), task('f1000004', { name: 'Prüfen', active: false, needsReview: true })];
        eq([ids(filterTasks(list, 'all', '')), ids(filterTasks(list, 'active', '')), ids(filterTasks(list, 'paused', '')),
            ids(filterTasks(list, 'review', ''))],
          [['f1000001', 'f1000002', 'f1000003', 'f1000004'], ['f1000001', 'f1000002'], ['f1000003', 'f1000004'], ['f1000004']], 'Segmente');
        eq(ids(filterTasks(list, 'all', '  bericht ')), ['f1000001', 'f1000002'], 'Suche in Name und Auftrag, getrimmt');
        eq(ids(filterTasks(list, 'active', 'nacht')), ['f1000002'], 'Filter und Suche zusammen');
        eq(ids(filterTasks(list, 'unsinn', null)), ids(list), 'unbekannter Filter: alle');
        eq(searchNeedle('  BeRi '), 'beri', 'Suchtext in Kleinschrift');
        """);

    [Fact]   // zu prüfen, laufend/eingereiht, Problem, nach Termin, von Hand nach Name, pausiert nach Name; Gleichstand Name, dann id
    public void orderTasks_G4_a_mit_Gleichstand() => Check("""
        const list = [
          task('a0000006', { name: 'Zeta pausiert', active: false }),
          task('a0000005', { name: 'beta von Hand' }),
          task('a0000004', { name: 'Später', nextRuns: [loc(21, '18:00')] }),
          task('a0000003', { name: 'Früher', nextRuns: [loc(21, '17:00')] }),
          task('a0000002', { name: 'Problem', nextRuns: [loc(21, '13:00')], runs: [run('r2', 'error', { seen: false })] }),
          task('a000000a', { name: 'eingereiht', runs: [run(null, 'waiting', { manual: true })] }),
          task('a0000001', { name: 'läuft', nextRuns: [loc(21, '13:00')], runs: [run('r1', 'running')] }),
          task('a0000000', { name: 'prüfen', active: false, needsReview: true }),
          task('a0000007', { name: 'Alpha von Hand' }),
          task('a0000009', { name: 'gleich', nextRuns: [loc(21, '18:00')] }),
          task('a0000008', { name: 'Gleich', nextRuns: [loc(21, '18:00')] }),
          task('a000000b', { name: 'Anna pausiert', active: false, runs: [run('r3', 'done', { seen: false })] }),
        ];
        eq(orderTasks(list, NOW).map(t => t.name), ['prüfen', 'eingereiht', 'läuft', 'Problem', 'Früher', 'Gleich', 'gleich', 'Später',
          'Alpha von Hand', 'beta von Hand', 'Anna pausiert', 'Zeta pausiert'],
          'Dringlichkeit; gleiche Stufe nach Name ohne Groß-/Kleinschreibung, dann id; „fertig“ ungesehen ist kein Problem');
        eq(ids(list).length, 12, 'die Eingabe bleibt unverändert');
        eq(list[0].id, 'a0000006', 'keine Sortierung an Ort und Stelle');
        eq(orderTasks(null, NOW), [], 'ohne Liste leer');
        """);

    [Fact]   // 4.5: aufgeklappt beim ersten Zeigen nur mit laufendem, eingereihtem oder ungesehenem Problem-Lauf
    public void openByDefault_nur_laufend_eingereiht_oder_ungesehenes_Problem() => Check("""
        eq([openByDefault(task('g0000001')), openByDefault(task('g0000002', { runs: [run('r', 'done')] })),
            openByDefault(task('g0000003', { runs: [run('r', 'running')] })), openByDefault(task('g0000004', { runs: [run(null, 'waiting')] })),
            openByDefault(task('g0000005', { runs: [run('r', 'done'), run('q', 'toolDenied', { seen: false })] })),
            openByDefault(task('g0000006', { runs: [run('r', 'done', { seen: false })] })),
            openByDefault(task('g0000007', { toastOnDone: true, runs: [run('r', 'done', { seen: false })] })),
            openByDefault(task('g0000008', { runs: [run('r', 'stopped', { seen: false })] }))],
          [false, false, true, true, true, false, true, false], 'Regel von runUnseen (PA8, P-3) für „Problem“');
        """);

    [Fact]   // Zahl im Umfang ohne Filter; vor dem ersten Stand keine Zahl; Punkt nur bei Problem im Umfang
    public void tabBadge_ohne_Stand_keine_Zahl_Punkt_bei_Problem_im_Umfang() => Check("""
        const alpha = tasksScope(ALPHA.key, { projects: [ALPHA] });
        eq(tabBadge(null, alpha), { count: null, dot: false, label: 'Aufgaben' }, 'vor dem ersten Stand');
        const calm = { runner: 'self', tasks: [task('h0000001'), task('h0000002', { active: false }), task('h0000003', { folder: 'D:\\Beta', needsReview: true })] };
        eq(tabBadge(calm, alpha), { count: 2, dot: false, label: 'Aufgaben, 2' }, 'Zahl im Umfang, „bitte prüfen“ anderswo ohne Punkt');
        eq(tabBadge(calm, tasksScope('all', {})), { count: 3, dot: true, label: 'Aufgaben, 3, es gibt Neues' }, 'Alle Projekte: mit Punkt');
        const problem = { tasks: [task('h0000004', { runs: [run('r', 'quotaExhausted', { seen: false })] })] };
        eq(tabBadge(problem, alpha).dot, true, 'ungesehener Lauf mit Problem');
        eq(tabBadge({ tasks: [task('h0000005', { runs: [run('r', 'done', { seen: false })] })] }, alpha).dot, false, '„fertig“ ohne Toast: kein Punkt');
        eq(tabBadge({ tasks: [] }, alpha), { count: null, dot: false, label: 'Aufgaben' }, 'ohne Aufgaben im Umfang keine Zahl');
        """);

    [Fact]   // 4.3: Ausführerzeile mit dem nächsten Termin im Umfang (nicht nextRun über alle)
    public void runnerView_Saetze_nach_4_3() => Check("""
        const list = [task('i0000001', { nextRuns: [loc(21, '17:00'), loc(22, '17:00')] }), task('i0000002', { nextRuns: [loc(22, '07:30')] }),
          task('i0000003', { active: false, nextRuns: [] })];
        eq(runnerView({ runner: 'self', nextRun: loc(21, '12:30') }, list, NOW),
          { text: 'Die Zentrale führt die Aufgaben aus. Nächster Lauf heute 17:00.', title: null }, 'self: frühester Termin der gezeigten Aufgaben, mit „heute“');
        const other = runnerView({ runner: 'other' }, [list[1]], NOW);
        eq([other.text, other.title], ['Ein Cockpit führt die Aufgaben aus. Nächster Lauf morgen 07:30.',
          '„Jetzt starten“ und „Stoppen“ gehen als Anfrage an dieses Cockpit; die Hinweise zu den Läufen zeigt es.'], 'other mit Tooltip');
        eq(runnerView({ runner: 'self' }, [task('i0000004')], NOW).text, 'Die Zentrale führt die Aufgaben aus.', 'ohne Termin: nur der erste Satz');
        eq(runnerView({ runner: 'self' }, [list[2]], NOW).text, 'Die Zentrale führt die Aufgaben aus. Keine Aufgabe ist eingeplant.', 'alle pausiert');
        eq(runnerView({ runner: 'self' }, [], NOW).text, 'Die Zentrale führt die Aufgaben aus.', 'ohne Aufgaben: nur der erste Satz');
        eq([runnerView({ runner: 'none' }, list, NOW), runnerView({ runner: 'off' }, list, NOW), runnerView(null, list, NOW),
            runnerView({ runner: 'neu' }, list, NOW)], [null, null, null, null], 'none und off: Leiste statt Zeile; ohne Stand nichts');
        eq([dayTime(loc(21, '17:00'), NOW), dayTime(loc(22, '07:30'), NOW), dayTime(loc(20, '02:00'), NOW), dayTime(loc(24, '07:00'), NOW),
            dayTime('kein Datum', NOW)],
          ['heute 17:00', 'morgen 07:30', 'gestern 02:00', 'Sa 24.10. 07:00', ''], 'Zeit im Satz');
        """);

    [Fact]   // 4.3: höchstens eine Leiste zum Ausführer, die zur Datei zusätzlich darunter
    public void barsView_Leisten_nach_4_3() => Check("""
        eq(barsView(null), [], 'ohne Stand keine Leiste');
        eq(barsView({ runner: 'self', warnings: [] }), [], 'Ausführer da, Datei lesbar');
        const none = barsView({ runner: 'none', warnings: [] });
        eq(none, [{ id: 'none', level: 'warn', icon: '\uE7BA', title: 'Gerade führt nichts die Aufgaben aus.',
          text: 'Ein Cockpit oder die Zentrale mit eingeschalteten Aufgaben übernimmt das innerhalb von 30 s. Bis dahin bleiben „Jetzt starten“ und „Stoppen“ ohne Wirkung.',
          lines: [], more: null, action: null }], 'kein Ausführer');
        const off = barsView({ runner: 'off', warnings: ['Zeile 3 unlesbar.', '', 'Zeile 9 unlesbar.', 'Aufgabe doppelt.', 'Kennung falsch.', 7] });
        eq(off.map(b => b.id), ['off', 'warnings'], 'ausgeschaltet und Datei: zwei Leisten, die Datei unten');
        eq([off[0].level, off[0].icon, off[0].title, off[0].text, off[0].action], ['info', '\uE946', 'Aufgaben sind in der Zentrale ausgeschaltet.',
          '„tasks.enabled“ ist aus (config.json), und kein Cockpit führt Aufgaben aus. Läufe starten erst, wenn eines mit eingeschalteten Aufgaben läuft.',
          { id: 'open-config', label: 'Einstellungen öffnen', icon: '\uE713' }], 'ausgeschaltet mit „Einstellungen öffnen“');
        eq([off[1].title, off[1].lines, off[1].more], ['Nicht alles in der Aufgaben-Datei ist lesbar.',
          ['Zeile 3 unlesbar.', 'Zeile 9 unlesbar.', 'Aufgabe doppelt.'], 'und 1 weitere'], 'höchstens drei Sätze, dann „und ‹n› weitere“');
        """);

    [Fact]   // 4.11: Zustände des Bereichs
    public void emptyView_Zustaende_nach_4_11() => Check("""
        const all = tasksScope('all', {});
        const alpha = tasksScope(ALPHA.key, { projects: [ALPHA] });
        const unknown = { kind: 'unknown', folders: [], name: null, path: null, title: 'Ohne Ordner', count: 0 };
        const side = { kind: 'side', folders: ['c:\\a', 'd:\\b'], name: null, path: null, title: null, count: 2 };
        const none = emptyView({ scope: all, total: 0, scoped: 0, shown: 0, filter: 'all', query: '' });
        eq([none.place, none.icon, none.title, none.text, none.action, none.note, none.status], ['wide', '\uE916', 'Noch keine Aufgaben',
          'Eine Aufgabe lässt Claude zu festen Zeiten ohne Terminal arbeiten – etwa jeden Morgen einen Bericht schreiben. Sie läuft, solange die Zentrale oder ein Cockpit offen ist.',
          { id: 'new', label: 'Neue Aufgabe', primary: true },
          'Claude kann Aufgaben auch selbst anlegen, wenn „Aufgaben für Claude freigeben (MCP)“ im Menü Einstellungen an ist.', false],
          'keine Aufgaben überhaupt: über die ganze Breite');
        const u = emptyView({ scope: unknown, total: 4, scoped: 0, shown: 0, filter: 'review', query: 'x' });
        eq([u.place, u.icon, u.title, u.text, u.action], ['wide', '\uE8B7', 'Ordner unbekannt',
          'Für diese Sitzung ist kein Ordner bekannt – ihr lassen sich keine Aufgaben zuordnen.', { id: 'all-projects', label: 'Alle Projekte zeigen', primary: false }],
          'Sitzung ohne Ordner');
        eq(emptyView({ scope: unknown, total: 0, scoped: 0, shown: 0, filter: 'all', query: '' }).title, 'Ordner unbekannt', 'unbekannt vor „Noch keine“');
        const here = emptyView({ scope: alpha, total: 3, scoped: 0, shown: 0, filter: 'paused', query: 'x' });
        eq([here.place, here.title, here.text, here.action, here.status], ['list', 'Keine Aufgaben in diesem Ordner.',
          '„Neue Aufgabe“ legt eine an, die in Alpha arbeitet.', { id: 'new', label: 'Neue Aufgabe', primary: false }, false], 'keine im Projekt');
        const s = emptyView({ scope: side, total: 3, scoped: 0, shown: 0, filter: 'all', query: '' });
        eq([s.title, s.text], ['Keine Aufgaben in den Ordnern des Nebeneinanders.', null], 'keine im Nebeneinander');
        const f = filter => emptyView({ scope: alpha, total: 3, scoped: 2, shown: 0, filter, query: '' });
        eq([f('active').title, f('paused').title, f('review').title, f('review').action, f('review').status],
          ['Keine aktiven Aufgaben.', 'Keine pausierten Aufgaben.', 'Keine Aufgabe ist zu prüfen.', { id: 'filter-all', label: 'Filter: Alle', primary: false }, true],
          'Filter ohne Treffer');
        const q = emptyView({ scope: alpha, total: 3, scoped: 2, shown: 0, filter: 'active', query: '  Bericht ' });
        eq([q.title, q.action, q.status], ['Keine Aufgabe passt zu „Bericht“.', { id: 'clear-search', label: 'Suche leeren', primary: false }, true],
          'Suche ohne Treffer geht dem Filter vor');
        eq(emptyView({ scope: alpha, total: 3, scoped: 2, shown: 2, filter: 'all', query: '' }), null, 'Treffer: kein leerer Zustand');
        eq(subfolderText(1), '1 Aufgabe liegt in einem Unterordner dieses Ordners.', 'eine im Unterordner');
        eq(subfolderText(3), '3 Aufgaben liegen in Unterordnern dieses Ordners.', 'mehrere');
        // Fix-Runde 2 (Code N-2, Ruling R7-5): im Nebeneinander nach der Zahl der Ordner (Tabelle des UX-Nach-Reviews).
        eq([subfolderText(1, { folders: 1 }), subfolderText(2, { folders: 1 })],
          ['1 Aufgabe liegt in einem Unterordner dieses Ordners.', '2 Aufgaben liegen in Unterordnern dieses Ordners.'], 'ein Ordner (auch zwei Spalten in einem)');
        eq([subfolderText(1, { folders: 2 }), subfolderText(4, { folders: 2 })],
          ['1 Aufgabe liegt in einem Unterordner dieser beiden Ordner.', '4 Aufgaben liegen in Unterordnern dieser beiden Ordner.'], 'zwei Ordner');
        eq([subfolderText(1, { folders: 3 }), subfolderText(5, { folders: 3 })],
          ['1 Aufgabe liegt in einem Unterordner dieser drei Ordner.', '5 Aufgaben liegen in Unterordnern dieser drei Ordner.'], 'drei Ordner');
        eq(subfolderText(1, { several: true }), '1 Aufgabe liegt in einem Unterordner dieses Ordners.', 'die alte Angabe several gibt es nicht mehr');
        """);

    [Fact]   // 4.5, 4.12: was eine Zeile zeigt (Zeiten relativ, Symbole, Marken, letzter Lauf zugeklappt)
    public void Zeilen_der_Liste_nach_4_5() => Check("""
        const t = task('j0000001', { name: 'Nachtbuild', nextRuns: [loc(22, '02:00')], claudeChangedAt: loc(21, '11:05'),
          runs: [run('r9', 'toolDenied', { started: loc(21, '02:00'), seen: false, summary: 'Build ok; Tests abgelehnt' })] });
        const v = taskRowView(t, { nowMs: NOW, project: 'Alpha', collapsed: true, unseen: true });
        eq([v.icon, v.tone, v.next, v.review, v.claude, v.project, v.last], ['\uE787', 'active', { text: 'morgen 02:00', muted: false }, false,
          { text: 'von Claude', title: 'von Claude · 11:05' }, 'Alpha', { icon: '\uE72E', tone: 'warn', word: 'Werkzeug abgelehnt', when: '02:00', running: false }],
          'aktiv mit Termin, Vermerk, Projekt und letztem Lauf (zugeklappt)');
        eq(v.label, 'Nachtbuild, täglich um 02:00, nächster Lauf morgen 02:00, von Claude 11:05, Projekt Alpha, letzter Lauf Werkzeug abgelehnt 02:00, ungesehen',
          'Name für Bildschirmleser (8)');
        const p = taskRowView(task('j0000002', { name: 'Prüfen', active: false, needsReview: true }), { nowMs: NOW, project: null, collapsed: false });
        eq([p.icon, p.tone, p.next, p.review, p.last, p.label], ['\uE7BA', 'review', { text: 'pausiert', muted: true }, true, null,
          'Prüfen, täglich um 02:00, pausiert, bitte prüfen'], 'bitte prüfen: Warnsymbol, pausiert, ohne Projekt im Projekt');
        const h = taskRowView(task('j0000003', { name: 'Von Hand', describe: '' }), { nowMs: NOW, project: null, collapsed: true });
        eq([h.next, h.label, h.last], [{ text: 'von Hand', muted: true }, 'Von Hand, von Hand', null], 'ohne Termin und ohne Lauf');
        const z = taskRowView(task('j0000004', { name: 'Ruhe', active: false }), { nowMs: NOW, project: null, collapsed: true });
        eq([z.icon, z.tone], ['\uE769', 'paused'], 'pausiert: Pause-Symbol in der dritten Textfarbe');
        const hit = taskRowView(task('j0000006', { name: 'Bericht', prompt: 'Fasse den Build zusammen.', describe: 'täglich' }), { nowMs: NOW, needle: 'build' });
        const named = taskRowView(task('j0000007', { name: 'Build prüfen', prompt: 'Build', describe: 'täglich' }), { nowMs: NOW, needle: 'build' });
        eq([hit.promptHit, hit.label, named.promptHit, taskRowView(task('j0000008'), { nowMs: NOW }).promptHit],
          [true, 'Bericht, täglich, von Hand, Treffer im Auftrag', false, false], 'Treffer nur im Auftrag: Marke und Name (UX K5)');
        const r = taskRowView(task('j0000005', { runs: [run('r1', 'running', { started: loc(21, '12:05') })] }), { nowMs: NOW, collapsed: true });
        eq(r.last, { icon: '\uE895', tone: 'running', word: 'läuft seit 5:00', when: '', running: true }, 'läuft: Zähler statt Zeit');
        """);

    [Fact]   // 4.5, 8: Laufzeilen und ihre Namen
    public void Laufzeilen_und_Namen_nach_8() => Check("""
        const t = task('k0000001');
        const done = runRowView(run('r1', 'done', { started: loc(20, '02:00'), summary: '12 Tests grün', durationMs: 252000, seen: false, costUsd: 0.21 }), t, NOW);
        eq([done.icon, done.tone, done.when, done.word, done.summary, done.tool, done.duration, done.note, done.unseen],
          ['\uE930', 'done', 'gestern 02:00', 'fertig', '12 Tests grün', null, '4:12', null, false], 'fertig gestern (ungesehen fertig ohne Toast: kein Punkt)');
        eq(done.label, 'fertig gestern 02:00, 12 Tests grün, Dauer 4:12', 'Name');
        eq(done.title, 'fertig\nStart gestern 02:00\nDauer 4:12\nKosten ≈ 0,21 $ (Schätzung von Claude)', 'Tooltip');
        const denied = runRowView(run('r2', 'toolDenied', { started: loc(14, '02:00'), seen: false, detail: '3 ältere Termine verpasst' }), t, NOW);
        eq([denied.when, denied.unseen, denied.note, denied.label], ['Mi 14.10. 02:00', true, '3 ältere Termine verpasst',
          'Werkzeug abgelehnt Mi 14.10. 02:00, 3 ältere Termine verpasst, ungesehen'], 'mit Hinweis und ungesehen');
        const running = runRowView(run('r3', 'running', { started: loc(21, '12:05'), lastTool: 'Bash' }), t, NOW);
        eq([running.when, running.word, running.summary, running.tool, running.running, running.label],
          ['12:05', 'läuft seit 5:00', null, 'Bash', true, 'läuft seit 5:00, Bash'], 'läuft: Startzeit ohne „seit“ (UX K6), Zähler, letztes Werkzeug');
        const queued = runRowView(run(null, 'waiting', { started: null, manual: true }), t, NOW);
        eq([queued.icon, queued.tone, queued.when, queued.word, queued.summary, queued.label], ['\uE823', 'queued', '', 'eingereiht', 'von Hand',
          'eingereiht, von Hand'], 'eingereiht von Hand');
        const catchUp = runRowView(run(null, 'waiting', { started: null, catchUp: true, scheduled: loc(20, '08:00') }), t, NOW);
        eq([catchUp.summary, catchUp.label], ['Nachlauf für gestern 08:00', 'eingereiht, Nachlauf für gestern 08:00'], 'Nachlauf');
        const odd = runRowView(run('r4', 'neuerZustand', {}), t, NOW);
        eq([odd.icon, odd.tone, odd.word], ['\uE9CE', 'unknown', 'unbekannt (neuerZustand)'], 'unbekannter Zustand');
        eq(runRowName(run('r1', 'done', { started: loc(21, '02:00') }), { nowMs: NOW, task: t }), 'fertig 02:00', 'runRowName');
        eq(taskRowName(task('k0000002', { name: 'X', describe: 'stündlich' }), { nowMs: NOW }), 'X, stündlich, von Hand', 'taskRowName');
        """);

    // ---------- Detail, Menü, Ordner-Chips ----------

    /// <summary>Wie Check, dazu tasks-format.js (taskActions mit dem Wortlaut der Zentrale, wie ihn die Seite gibt).</summary>
    private static void CheckDetail(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks-format.js", "tasks-format.js", "texts/task-review.js",
            "texts/task-rules.js").Check(Data + """
            const actsOf = (t, f = {}) => taskActions(t, { selectionKind: 'task', runner: 'self', hasForm: true, texts: CENTRAL_PAGE_TEXTS, ...f });
            const btns = view => view.buttons.map(b => [b.act, b.label, !!b.primary, b.reason]);

            """ + body);

    [Fact]   // Kopf, Chips, Kasten, Hauptaktion je Zustand, Auftrag (offen bei „bitte prüfen“), Fakten
    public void taskDetailView_nach_4_6() => CheckDetail("""
        const t = task('d0000001', { name: 'Morgendlicher Bericht', nextRuns: [loc(21, '17:00'), loc(22, '17:00'), loc(23, '17:00'), loc(24, '17:00')],
          approval: 'inherit', inheritedMode: 'bei dir: volle Rechte ohne Rückfrage', allowedTools: ['WebSearch', 'Bash(git log *)'], model: null,
          effort: 'high', maxBudgetUsd: 1.5, maxMinutes: 30, toastOnDone: true, claudeChangedAt: loc(21, '11:05') });
        const v = taskDetailView(t, { nowMs: NOW, project: 'Alpha', actions: actsOf(t), runner: 'self' });
        eq([v.name, v.icon, v.tone, v.label], ['Morgendlicher Bericht', '\uE787', 'active', 'Aufgabe: Morgendlicher Bericht'], 'Kopf');
        eq(v.chips.map(c => [c.icon, c.text, c.state === true, c.tone ?? null]), [['\uE787', 'Aktiv, nächster Lauf heute 17:00', true, 'active'],
          ['\uE787', 'täglich um 02:00', false, null], ['\uE8B7', 'Alpha', false, null], ['\uE99A', 'von Claude · heute 11:05', false, null]],
          'Chips: Zustand, Takt, Projekt (nur mit project), Vermerk');
        eq(v.callout, null, 'aktiv ohne Kasten');
        eq(btns(v), [['run-now', 'Jetzt starten', true, null], ['edit', 'Bearbeiten', false, null], ['pause', 'Pausieren', false, null],
          ['reveal', 'Im Explorer zeigen', false, null], ['more', 'Weitere Aktionen', false, null]], 'aktiv, kein Lauf: „Jetzt starten“ gefüllt');
        eq([v.buttons[0].icon, v.buttons[0].title, v.buttons[2].title, v.buttons[4].menu], ['\uE768', 'Einen Lauf jetzt einreihen (Strg+Eingabe)',
          'Pausieren: keine Läufe und kein Nachholen, bis du sie aktivierst', true], 'Symbole und Tooltips');
        eq([v.prompt.text, v.prompt.review, v.prompt.clamp], ['Tu etwas', false, false], 'Auftrag');
        eq(v.facts.map(f => [f.label, f.value ?? null, f.rules ?? null, !!f.mono, !!f.muted]), [
          ['Takt', 'täglich um 02:00', null, false, false],
          ['Nächste Termine', 'heute 17:00 · morgen 17:00 · Fr 23.10. 17:00', null, false, false],
          ['Ordner', 'C:\\Projekte\\Alpha', null, true, false],
          ['Freigabe', 'Wie deine Sitzungen – bei dir: volle Rechte ohne Rückfrage', null, false, false],
          ['Erlaubte Werkzeuge', null, ['WebSearch', 'Bash(git log *)'], true, false],
          ['Modell', 'Claudes Standard', null, false, true], ['Effort', 'high', null, false, false], ['Höchstkosten', '1,50 $', null, false, false],
          ['Höchstdauer', '30 min', null, false, false], ['Hinweis bei „fertig“', 'ja', null, false, false]], 'Fakten nach 4.6');
        const bare = taskDetailView(task('d0000002', { approval: 'default', allowedTools: [], model: '', effort: null, maxBudgetUsd: null, maxMinutes: null, describe: '' }),
          { nowMs: NOW, project: null, actions: actsOf(task('d0000002')), runner: 'self' });
        eq([bare.chips.map(c => c.text), bare.facts.filter(f => f.muted).map(f => [f.label, f.value])], [['Aktiv, nur von Hand'],
          [['Takt', '–'], ['Nächste Termine', '–'], ['Erlaubte Werkzeuge', 'keine eigenen'], ['Modell', 'Claudes Standard'], ['Effort', 'Standard'],
            ['Höchstkosten', 'keine Grenze'], ['Höchstdauer', '–']]], 'ohne Werte: „nur von Hand“ und die Wörter aus 4.6');
        const running = task('d0000003', { runs: [run('r1', 'running', { started: loc(21, '12:05') })] });
        eq(btns(taskDetailView(running, { nowMs: NOW, actions: actsOf(running), runner: 'self' })), [['stop', 'Stoppen', false, null],
          ['run-now', 'Jetzt starten', false, null], ['edit', 'Bearbeiten', false, null], ['pause', 'Pausieren', false, null],
          ['reveal', 'Im Explorer zeigen', false, null], ['more', 'Weitere Aktionen', false, null]], 'ein Lauf läuft: keine gefüllte Hauptaktion');
        eq(taskDetailView(running, { nowMs: NOW, actions: actsOf(running), runner: 'self' }).buttons[1].title,
          'Reiht einen weiteren Lauf ein – er startet nach dem laufenden', 'Tooltip „Jetzt starten“ bei laufendem Lauf');
        const paused = task('d0000004', { active: false, missedNote: '3 Termine verpasst.' });
        const pv = taskDetailView(paused, { nowMs: NOW, actions: actsOf(paused), runner: 'self' });
        eq([btns(pv), pv.callout, pv.chips[0].text, pv.facts[1].value], [[['activate', 'Aktivieren', true, null], ['run-now', 'Jetzt starten', false, null],
          ['edit', 'Bearbeiten', false, null], ['reveal', 'Im Explorer zeigen', false, null], ['more', 'Weitere Aktionen', false, null]],
          { level: 'info', icon: '\uE769', title: 'Pausiert', text: 'Keine Läufe und kein Nachholen, bis du die Aufgabe aktivierst. „Jetzt starten“ geht trotzdem.' },
          'Pausiert', '–'], 'pausiert: „Aktivieren“ (G5 a), Kasten „Pausiert“ vor „Termine verpasst“');
        eq(pv.buttons[0].title, 'Aktivieren: es zählt der nächste Termin', 'Tooltip „Aktivieren“');
        const missed = task('d0000005', { missedNote: '3 Termine verpasst.' });
        eq(taskDetailView(missed, { nowMs: NOW, actions: actsOf(missed), runner: 'self' }).callout,
          { level: 'info', icon: '\uE823', title: 'Termine verpasst', text: '3 Termine verpasst.' }, 'Termine verpasst');
        const long = 'Zeile\n'.repeat(20);
        const review = task('d0000006', { active: false, needsReview: true, claudeChangedAt: loc(21, '11:05'), prompt: long });
        const rv = taskDetailView(review, { nowMs: NOW, actions: actsOf(review), runner: 'self' });
        eq([rv.icon, rv.tone, rv.chips[0].text, rv.chips[0].tone, rv.callout.level, rv.callout.icon, rv.callout.title, rv.callout.text], ['\uE7BA', 'review',
          'Bitte prüfen', 'review', 'warn', '\uE7BA', 'Von Claude geändert – bitte prüfen',
          taskReviewTexts.callout.paused], 'bitte prüfen: Kasten Warnung (Text aus dem Textmodul des Prüf-Dialogs)');
        eq(btns(rv), [['review', 'Auftrag prüfen …', true, null], ['edit', 'Bearbeiten', false, null],
          ['run-now', 'Jetzt starten', false, 'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.'], ['reveal', 'Im Explorer zeigen', false, null],
          ['more', 'Weitere Aktionen', false, null]], '„Auftrag prüfen …“ primär (Task 11B); „Jetzt starten“ gesperrt mit Grund');
        eq([rv.buttons[0].title, rv.prompt.review, rv.prompt.clamp], [taskReviewTexts.entry.title, true, false],
          'Auftrag bei „bitte prüfen“ immer ganz offen');
        eq(taskDetailView(task('d0000007', { prompt: long }), { nowMs: NOW, actions: actsOf(task('d0000007')) }).prompt.clamp, true, 'über 16 Zeilen: zugeklappt');
        const none = taskDetailView(t, { nowMs: NOW, actions: actsOf(t, { runner: 'none' }), runner: 'none' });
        eq([none.buttons[0].title, none.buttons[0].reason], ['Gerade führt nichts die Aufgaben aus. Ein Cockpit oder die Zentrale mit eingeschalteten Aufgaben übernimmt das innerhalb von 30 s. Bis dahin bleiben „Jetzt starten“ und „Stoppen“ ohne Wirkung.', null],
          'ohne Ausführer bedienbar, der Tooltip nennt den Satz der Leiste');
        """);

    [Fact]   // 4.7: Detail eines Laufs – Zurück, Titel, Chips, Kasten je Zustand, Aktionen, Kennzahlen, Fakten, Abschnitte; eingereiht
    public void runDetailView_nach_4_7() => CheckDetail("""
        const t = task('e0000001', { name: 'Nachtbuild', maxBudgetUsd: 1.5, maxMinutes: 30, runs: [] });
        const SID = '11111111-2222-3333-4444-555555555555';
        const det = (state, f = {}) => ({ taskId: t.id, runId: 'r1', state, scheduled: loc(21, '02:00'), started: loc(21, '02:00'), ended: loc(21, '02:04'),
          durationMs: 252000, costUsd: 0.21, model: 'claude-x', permissionMode: 'default', catchUp: false, manual: false, lastTool: null, detail: null,
          resultText: 'Fertig.', errorText: null, claudeError: null, denials: [], mcpServers: [], canContinue: true, sessionId: SID, ...f });
        const view = (d, f = {}) => {
          const tk = f.task ?? t;
          return runDetailView({ task: tk, run: f.run ?? null, detail: d, nowMs: NOW, runner: 'self',
            actions: taskActions(tk, { selectionKind: 'run', runner: 'self', hasForm: true, texts: CENTRAL_PAGE_TEXTS, detail: d }) });
        };
        const denied = det('toolDenied', { denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }],
          mcpServers: [{ name: 'gh', status: 'connected' }, { name: 'drive', status: 'needs-auth' }, { name: 'x', status: 'seltsam' }] });
        const v = view(denied);
        eq([v.back, v.icon, v.tone, v.spin, v.title, v.label], [{ label: 'Nachtbuild', title: 'Zur Aufgabe' }, '\uE72E', 'warn', false, 'Lauf heute 02:00',
          'Lauf: Nachtbuild, heute 02:00'], 'Zurück, Kopf');
        eq(v.chips.map(c => [c.icon, c.text, c.state === true]), [['\uE72E', 'Werkzeug abgelehnt um 02:04', true], ['\uE787', 'Termin heute 02:00', false]], 'Chips');
        eq(v.callout, { level: 'warn', icon: '\uE72E', title: 'Werkzeug abgelehnt',
          text: 'Claude durfte in diesem Lauf ein Werkzeug nicht benutzen. „Erlauben und erneut starten …“ übernimmt die Regeln, die du dort prüfst.' }, 'Kasten');
        eq(btns(v), [['allow', 'Erlauben und erneut starten …', true, null], ['continue', 'Im Gespräch fortsetzen', false, null],
          ['reveal', 'Im Explorer zeigen', false, null]], 'Ablehnungen: „Erlauben …“ gefüllt');
        eq([v.buttons[0].icon, v.buttons[1].icon, v.buttons[1].title], ['\uE785', '\uE8BD', 'Setzt dieses Gespräch in einem Cockpit im Rahmen fort'], 'Symbole');
        eq(v.figures, [{ label: 'Dauer', value: '4:12', sub: '' }, { label: 'Kosten', value: '≈ 0,21 $', sub: 'Schätzung von Claude' },
          { label: 'Modell', value: 'claude-x', sub: 'Nur erlaubte Werkzeuge (default)', text: true }], 'Kennzahlen (Modell als Text, UX K7)');
        eq(v.facts.map(f => [f.label, f.value]), [['Start', 'heute 02:00'], ['Ende', 'heute 02:04'], ['Freigabe', 'Nur erlaubte Werkzeuge (default)']], 'Fakten');
        eq([v.denials, v.result, v.errorText, v.claudeError], [[{ tool: 'WebFetch', detail: 'example.com', command: null,
          rules: ['WebFetch(domain:example.com)'], folderChange: false, suggestion: 'WebFetch(domain:example.com)' }],
          { state: 'text', text: 'Fertig.' }, null, null], 'Abschnitte');
        eq([v.mcp.summary, v.mcp.items], ['3 MCP-Server · 1 verbunden · 1 Anmeldung nötig · 1 seltsam', [
          { icon: '\uE73E', tone: 'done', name: 'gh', word: 'verbunden' }, { icon: '\uE7BA', tone: 'warn', name: 'drive', word: 'Anmeldung nötig' },
          { icon: '\uE9CE', tone: 'unknown', name: 'x', word: 'seltsam' }]], 'MCP-Server mit Symbolen aus 4.12');
        const review = task('e0000002', { name: 'Geprüft?', needsReview: true, active: false });
        const rv = view({ ...denied, taskId: review.id }, { task: review });
        eq([rv.callout.text, rv.callout.action, btns(rv)], ['Claude durfte in diesem Lauf ein Werkzeug nicht benutzen. Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.',
          { act: 'review', label: 'Auftrag prüfen …' }, [['continue', 'Im Gespräch fortsetzen', false, null], ['reveal', 'Im Explorer zeigen', false, null]]],
          'bitte prüfen: kein „Erlauben …“, der Grund und „Auftrag prüfen“ im Kasten, keine gefüllte Hauptaktion (UX K5)');
        eq(rv.lock, true, 'der Satz trägt die Sperre (Fokusersatz)');
        const two = view(det('toolDenied', { denials: [{ tool: 'A' }, { tool: 'B' }] }));
        eq(two.callout.text.startsWith('Claude durfte in diesem Lauf 2 Werkzeuge nicht benutzen.'), true, 'Mehrzahl');
        const done = view(det('done'));
        eq([done.chips[0].text, done.callout, btns(done)], ['Fertig um 02:04', null, [['continue', 'Im Gespräch fortsetzen', true, null],
          ['reveal', 'Im Explorer zeigen', false, null]]], 'fertig mit Kennung: „Im Gespräch fortsetzen“ gefüllt');
        const lost = view(det('aborted', { canContinue: false, sessionId: null, resultText: '', durationMs: null, costUsd: null, model: null, permissionMode: null }));
        eq(lost.figures.map(f => f.sub), ['', '', ''], 'ohne Kosten kein „Schätzung von Claude“ (UX K7)');
        eq([lost.callout, btns(lost), lost.figures.map(f => f.value), lost.result],
          [{ level: 'error', icon: '\uE9CE', title: 'Abgebrochen', text: 'Der Lauf endete ohne Ergebnis, etwa weil das Cockpit oder Windows beendet wurde.' },
            [['continue', 'Im Gespräch fortsetzen', false, 'Ohne Sitzungskennung (Lauf ohne Ergebnis) lässt sich der Lauf nicht fortsetzen.'],
              ['reveal', 'Im Explorer zeigen', false, null]], ['–', '–', '–'], { state: 'empty', text: '' }], 'ohne Kennung: gesperrt mit Grund');
        const busy = task('e0000003', { name: 'Nachtbuild', runs: [run('r1', 'running', { started: loc(21, '12:05') })] });
        const live = view(det('running', { taskId: busy.id, ended: null, durationMs: null, started: loc(21, '12:05'), lastTool: 'Bash', canContinue: false,
          resultText: '' }), { task: busy });
        eq([live.title, live.spin, live.chips[0].text, btns(live), live.figures[0], live.facts.map(f => [f.label, f.value, !!f.mono]), live.result],
          ['Lauf heute 12:05', true, 'Läuft seit 5:00', [['stop', 'Stoppen', false, null],
            ['continue', 'Im Gespräch fortsetzen', false, 'Erst nach dem Ende des Laufs möglich.']], { label: 'Dauer', value: '5:00', sub: 'läuft' },
            [['Start', 'heute 12:05', false], ['Ende', '–', false], ['Freigabe', 'Nur erlaubte Werkzeuge (default)', false], ['Letztes Werkzeug', 'Bash', true]],
            { state: 'running', text: '' }], 'läuft: Stoppen, Fortsetzen gesperrt, Zähler, letztes Werkzeug');
        const boxes = ['quotaExhausted', 'budgetLimit', 'timeLimit', 'error', 'stopped'].map(s => view(det(s, { detail: s === 'stopped' ? 'nach dem Ergebnis gestoppt' : null })).callout);
        eq(boxes, [
          { level: 'warn', icon: '\uEC4A', title: 'Kontingent erschöpft', text: 'Claudes Kontingent war aufgebraucht. Die nächsten Läufe starten wie geplant.' },
          { level: 'warn', icon: '\uE8C7', title: 'Kostengrenze erreicht', text: 'Claude hat den Lauf bei der Höchstgrenze von 1,50 $ beendet. „Bearbeiten“ an der Aufgabe ändert sie.' },
          { level: 'warn', icon: '\uE916', title: 'Zeitlimit erreicht', text: 'Der Lauf wurde nach 30 min beendet. „Bearbeiten“ an der Aufgabe ändert die Höchstdauer.' },
          { level: 'error', icon: '\uEA39', title: 'Fehler', text: 'Der Lauf endete mit einem Fehler; Claude hat keine Meldung hinterlassen.' },
          { level: 'info', icon: '\uE71A', title: 'Gestoppt', text: 'Du hast den Lauf gestoppt. (nach dem Ergebnis gestoppt)' }], 'Kästen nach 4.7');
        const next = ' Die nächsten Läufe starten wie geplant.';
        const ns = view(det('error', { notStarted: true, detail: 'Claude ließ sich nicht starten: Programmdatei nicht gefunden (C:\\npm\\claude.exe)' })).callout;
        eq(ns, { level: 'error', icon: '\uEA39', title: 'Nicht gestartet',
          text: 'Claude ließ sich nicht starten: Programmdatei nicht gefunden (C:\\npm\\claude.exe).' + next }, 'Nicht gestartet mit Grund');
        eq(view(det('error', { detail: 'Start fehlgeschlagen (Windows-Fehler 2)', notStarted: true })).callout.text, 'Start fehlgeschlagen (Windows-Fehler 2).' + next, 'alter Text');
        eq(view(det('error', { detail: 'Schon mit Punkt.', notStarted: true })).callout.text, 'Schon mit Punkt.' + next, 'kein zweiter Punkt');
        eq(view(det('error', { notStarted: true })).callout.text, 'Claude ließ sich für diesen Lauf nicht starten.' + next, 'ohne Grund');
        eq(view(det('error', { errorText: 'Boom' })).callout, { level: 'error', icon: '\uEA39', title: 'Fehler', text: 'Der Lauf endete mit einem Fehler – die Meldung steht unten.' }, 'mit Meldung');
        eq(view(det('error', { claudeError: 'Boom' })).callout.text, 'Der Lauf endete mit einem Fehler – die Meldung steht unten.', 'mit Claude-Meldung');
        eq([view(det('done', { manual: true })).chips[1].text, view(det('done', { catchUp: true, scheduled: loc(20, '08:00') })).chips[1].text],
          ['Von Hand gestartet', 'Nachlauf für gestern 08:00'], 'Anlass');
        eq(view(det('done', { started: loc(19, '02:00'), ended: loc(19, '02:04') })).title, 'Lauf Mo 19.10. 02:00', 'älterer Lauf mit Datum');
        const w = waitingDetailView(t, run(null, 'waiting', { started: null, manual: true }), NOW);
        eq([w.icon, w.tone, w.title, w.chips.map(c => c.text), w.text, w.facts.map(f => [f.label, f.value]), w.back],
          ['\uE823', 'queued', 'Eingereiht · von Hand', ['Eingereiht'], 'Der Lauf steht in der Schlange; es läuft immer nur ein Lauf auf einmal.',
            [['Gestartet', 'von Hand']], { label: 'Nachtbuild', title: 'Zur Aufgabe' }], 'eingereiht von Hand');
        const wc = waitingDetailView(t, run(null, 'waiting', { started: null, catchUp: true, scheduled: loc(21, '08:00') }), NOW);
        eq([wc.title, wc.facts.map(f => [f.label, f.value])], ['Eingereiht · Nachlauf für heute 08:00', [['Nachlauf für', 'heute 08:00']]], 'Nachlauf');
        """);

    [Fact]   // der Kasten nennt den Vorschlag, sonst wie bisher
    public void Kasten_nennt_den_Vorschlag() => CheckDetail("""
        const prop = [{ rule: 'Bash', codes: ['broadShell'], broad: true }, { rule: 'Read', codes: [], broad: false }];
        const pending = taskReviewTexts.proposal.pending({ n: 2 });
        const t = task('p0000001', { active: false, needsReview: true, claudeChangedAt: loc(21, '11:05'), proposal: prop });
        const view = taskDetailView(t, { nowMs: NOW, actions: actsOf(t), runner: 'self' });
        eq(view.callout.text, taskReviewTexts.callout.paused + ' ' + pending, 'Kasten der Aufgabe nennt den Vorschlag');
        const plain = task('p0000002', { active: false, needsReview: true, claudeChangedAt: loc(21, '11:05'), proposal: null });
        eq(taskDetailView(plain, { nowMs: NOW, actions: actsOf(plain), runner: 'self' }).callout.text, taskReviewTexts.callout.paused, 'ohne Vorschlag wie bisher');
        const empty = task('p0000003', { active: true, needsReview: true, claudeChangedAt: loc(21, '11:05'), proposal: [] });
        eq(taskDetailView(empty, { nowMs: NOW, actions: actsOf(empty), runner: 'self' }).callout.text, taskReviewTexts.callout.active, 'leerer Vorschlag wie bisher');
        const w = waitingDetailView(t, run(null, 'waiting', { started: null, manual: true }), NOW);
        eq(w.callout.text, taskReviewTexts.callout.paused + ' ' + pending, 'Kasten des eingereihten Laufs nennt den Vorschlag');
        eq(w.callout.action, { act: 'review', label: taskReviewTexts.entry.label }, 'Einstieg bleibt');
        """);

    /// <summary>Hilfen für die Ablehnungen im Detail eines Laufs.</summary>
    private const string DenialRig = """
        const t = task('e0000009', { name: 'Nachtbuild', runs: [] });
        const det = (denials, f = {}) => ({ taskId: t.id, runId: 'r1', state: 'toolDenied', scheduled: loc(21, '02:00'), started: loc(21, '02:00'),
          ended: loc(21, '02:04'), durationMs: 252000, costUsd: 0.21, model: 'claude-x', permissionMode: 'default', catchUp: false, manual: false,
          lastTool: null, detail: null, resultText: 'Fertig.', errorText: null, claudeError: null, denials, mcpServers: [], canContinue: true,
          sessionId: 'sid', ...f });
        const view = (d, tk = t) => runDetailView({ task: tk, run: null, detail: d, nowMs: NOW, runner: 'self',
          actions: taskActions(tk, { selectionKind: 'run', runner: 'self', hasForm: true, texts: CENTRAL_PAGE_TEXTS, detail: d }) });
        const CD = { tool: 'Bash', detail: 'cd x', command: 'cd "C:/x/sub" && pwd', rules: [], folderChange: true, suggestion: null };
        const NPM = { tool: 'Bash', detail: 'npm', command: 'npm run build && npx tsc', rules: ['Bash(npm *)', 'Bash(npx *)'], folderChange: false, suggestion: 'Bash(npm *)' };

        """;

    [Fact]
    public void RunDetail_Ablehnung_mit_Befehl_und_Regeln() => CheckDetail(DenialRig + """
        const v = view(det([CD, NPM], { folderHint: 'Bitte den Auftrag anpassen.' }));
        eq(v.denials, [CD, NPM], 'Befehl, Regeln (Liste), Ordnerwechsel und Vorschlag je Ablehnung');
        eq(v.folderHint, 'Bitte den Auftrag anpassen.', 'der Hinweis');
        eq(v.callout.text, 'Claude durfte in diesem Lauf 2 Werkzeuge nicht benutzen. „Erlauben und erneut starten …“ übernimmt die Regeln, die du dort prüfst.',
          'eine Regel vorhanden: Satz wie bisher');
        const clean = view(det([{ ...NPM, command: 'a\u0007b', rules: ['', 7, 'Bash(npm *)'], folderChange: 'ja' }], { folderHint: '' }));
        eq([clean.denials[0].rules, clean.denials[0].folderChange, clean.folderHint], [['Bash(npm *)'], false, null], 'nur nicht leere Texte; Wahrheitswert nur bei true; leerer Hinweis ist keiner');
        """);

    [Fact]   // gleiche Einträge wie das Fenster (denialNotes); ohne die neuen Felder kein Schlüssel notes (alte Form)
    public void Lauf_mit_Konnektor_und_Begruendung() => CheckDetail(DenialRig + """
        const D = taskRulesTexts.denial;
        const v = view(det([{ ...NPM, broadRules: ['Bash'], coveredBy: 'mcp__claude_ai_X__*', connector: true, reason: 'Organization policy requires approval', reasonType: 'rule' }, NPM, CD]));
        eq(v.denials[0].notes, [{ kind: 'broader', text: D.broader, rules: ['Bash'] },
          { kind: 'covered', text: D.covered({ rule: 'mcp__claude_ai_X__*' }) + ' ' + D.coveredConnector },
          { kind: 'reason', text: 'Organization policy requires approval' }], 'Einträge wie denialNotes');
        eq([Object.hasOwn(v.denials[1], 'notes'), Object.hasOwn(v.denials[2], 'notes')], [false, false], 'alte Form: kein Schlüssel notes');
        eq(view(det([{ ...NPM, connector: true }])).denials[0].notes, [{ kind: 'connector', text: D.connector }], 'Konnektor allein');
        """);

    [Fact]
    public void RunDetail_alte_Form() => CheckDetail(DenialRig + """
        const v = view(det([{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }, { tool: 'Read' }]));
        eq(v.denials, [{ tool: 'WebFetch', detail: 'example.com', command: null, rules: ['WebFetch(domain:example.com)'], folderChange: false,
          suggestion: 'WebFetch(domain:example.com)' }, { tool: 'Read', detail: null, command: null, rules: [], folderChange: false, suggestion: null }],
          'Regeln aus suggestion, sonst leer; kein Befehl');
        eq([v.folderHint, v.callout.text], [null, 'Claude durfte in diesem Lauf 2 Werkzeuge nicht benutzen. „Erlauben und erneut starten …“ übernimmt die Regeln, die du dort prüfst.'],
          'kein Hinweis; ohne Liste zählt wie bisher als Regel (wie taskActions)');
        """);

    [Fact]
    public void Callout_ohne_Regel_mit_Hinweis() => CheckDetail(DenialRig + """
        const v = view(det([{ ...CD, broadRules: ['Bash'] }], { folderHint: 'Hinweis' }));
        eq(v.callout.text, 'Claude durfte in diesem Lauf ein Werkzeug nicht benutzen. ' + taskRulesTexts.denial.calloutNoRule, 'Satz mit Hinweis');
        eq(taskRulesTexts.denial.calloutNoRule, 'Keine enge Regel hilft – gib den Hinweis unten der Sitzung, die die Aufgabe angelegt hat, oder erlaube breiter über „Erlauben und erneut starten …“.',
          'Wortlaut aus dem Textmodul');
        eq([v.callout.title, v.callout.level, v.buttons[0].act, v.buttons[0].reason, v.buttons[0].primary], ['Werkzeug abgelehnt', 'warn', 'allow', null, true],
          '„Erlauben …“ frei (taskActions ohne noRulesHint)');
        const rv = view(det([CD], { folderHint: 'Hinweis' }), task('e0000010', { needsReview: true, active: false }));
        eq(rv.callout.text.endsWith('Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.'), true, 'bitte prüfen geht vor');
        eq(view(det([], { folderHint: 'Hinweis' })).callout.text.endsWith('Für diesen Lauf sind keine abgelehnten Werkzeuge gespeichert – es gibt keine Regel zum Übernehmen.'), true,
          'ohne Ablehnungen wie heute');
        """);

    [Fact]
    public void Callout_ohne_Regel_ohne_Hinweis() => CheckDetail(DenialRig + """
        const v = view(det([{ ...CD, folderChange: false }]));
        eq([v.folderHint, v.callout.text], [null, 'Claude durfte in diesem Lauf ein Werkzeug nicht benutzen. ' + taskRulesTexts.denial.calloutNoRulePlain],
          'Satz ohne Hinweis');
        eq(taskRulesTexts.denial.calloutNoRulePlain, 'Für diese Ablehnungen gibt es keine enge Regel – „Erlauben und erneut starten …“ bietet breitere an.',
          'Wortlaut aus dem Textmodul');
        eq([v.buttons[0].act, v.buttons[0].reason], ['allow', null], '„Erlauben …“ frei');
        """);

    [Fact]
    public void Callout_mit_Regel_wie_bisher() => CheckDetail(DenialRig + """
        const v = view(det([CD, NPM], { folderHint: 'Hinweis' }));
        eq(v.callout.text, 'Claude durfte in diesem Lauf 2 Werkzeuge nicht benutzen. „Erlauben und erneut starten …“ übernimmt die Regeln, die du dort prüfst.', 'Satz wie bisher');
        eq([v.buttons[0].act, v.buttons[0].reason, v.buttons[0].primary], ['allow', null, true], '„Erlauben …“ frei');
        """);

    [Fact]   // 4.10: Einträge des Kontextmenüs (gesperrte bleiben sichtbar); „Auftrag prüfen“ statt „Aktivieren“ bei „bitte prüfen“
    public void Menueeintraege_nach_4_10() => CheckDetail("""
        const items = list => list.map(i => i.kind === 'separator' ? '—' : [i.id, i.label, i.hint ?? null, i.disabled === true]);
        const active = task('f0000001');
        eq(items(taskMenuItems(active, actsOf(active))), [['run-now', 'Jetzt starten', 'Strg+Eingabe', false], ['edit', 'Bearbeiten', null, false],
          ['pause', 'Pausieren', null, false], '—', ['reveal', 'Im Explorer zeigen', null, false], '—', ['remove', 'Löschen …', 'Entf', false]], 'aktive Aufgabe');
        eq(taskMenuItems(active, actsOf(active))[6].shortcut, 'Delete', 'Entf für Bildschirmleser');
        const paused = task('f0000002', { active: false });
        eq(items(taskMenuItems(paused, actsOf(paused)))[2], ['activate', 'Aktivieren', null, false], 'pausiert: „Aktivieren“');
        const review = task('f0000003', { active: false, needsReview: true });
        const rv = taskMenuItems(review, actsOf(review));
        eq([items(rv)[0], items(rv)[2], rv[0].title], [['run-now', 'Jetzt starten', 'Strg+Eingabe', true], ['review', 'Auftrag prüfen …', null, false],
          'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.'], 'bitte prüfen: „Jetzt starten“ gesperrt, „Auftrag prüfen“ statt „Aktivieren“');
        const t = task('f0000004', { runs: [run('r2', 'running'), run('r1', 'toolDenied')] });
        const runItems = (r, f = {}) => items(runMenuItems(r, t, { actions: actsOf(t, { selectionKind: 'run', detail: f.detail ?? null }), selected: f.selected === true }));
        eq(runItems(t.runs[1]), [['continue', 'Im Gespräch fortsetzen', null, false], ['allow', 'Erlauben und erneut starten …', null, false], '—',
          ['to-task', 'Zur Aufgabe', null, false]], 'Lauf mit Ablehnungen (nicht gewählt: Fortsetzen erst nach dem Laden)');
        eq(runItems(t.runs[0]), [['continue', 'Im Gespräch fortsetzen', null, true], ['stop', 'Stoppen', null, false], '—', ['to-task', 'Zur Aufgabe', null, false]],
          'laufend: Fortsetzen gesperrt, Stoppen');
        eq(runMenuItems(t.runs[0], t, { actions: actsOf(t, { selectionKind: 'run' }) })[0].title, 'Erst nach dem Ende des Laufs möglich.', 'Grund im Tooltip');
        const ended = { taskId: t.id, runId: 'r1', state: 'done', ended: loc(21, '02:04'), canContinue: false, denials: [] };
        eq(runItems(run('r1', 'done'), { selected: true, detail: ended })[0], ['continue', 'Im Gespräch fortsetzen', null, true], 'gewählt mit Detail: Regel des Details');
        const rt = task('f0000005', { needsReview: true, active: false, runs: [run('r1', 'toolDenied')] });
        eq(items(runMenuItems(rt.runs[0], rt, { actions: actsOf(rt, { selectionKind: 'run' }) })).map(i => i[0] ?? i),
          ['continue', '—', 'to-task'], 'bitte prüfen: kein „Erlauben …“');
        eq(items(runMenuItems(run(null, 'waiting'), t, { actions: actsOf(t) })), [['to-task', 'Zur Aufgabe', null, false]], 'eingereiht: nur „Zur Aufgabe“');
        """);

    [Fact]   // Detail bei Vermerk – „Auftrag prüfen …“ primär; aktiv behält „Pausieren“, pausiert hat nur den Einstieg
    public void Detail_bei_Vermerk_mit_Auftrag_pruefen() => CheckDetail("""
        const paused = task('i0000001', { active: false, needsReview: true, claudeChangedAt: loc(21, '11:05') });
        const active = task('i0000002', { active: true, needsReview: true, claudeChangedAt: loc(21, '11:05'), nextRuns: [loc(21, '17:00')] });
        const view = t => taskDetailView(t, { nowMs: NOW, actions: actsOf(t), runner: 'self' });
        const pv = view(paused);
        const av = view(active);
        eq(pv.buttons.map(b => b.act), ['review', 'edit', 'run-now', 'reveal', 'more'], 'pausiert + Vermerk: der Einstieg vorn, kein „Aktivieren“');
        eq(av.buttons.map(b => b.act), ['review', 'edit', 'pause', 'run-now', 'reveal', 'more'],
          'aktiv + Vermerk: der Einstieg vorn, „Pausieren“ bleibt erreichbar (Ruling P2, D3 umgekehrt)');
        eq([pv.buttons[0].label, pv.buttons[0].primary, pv.buttons[0].reason, pv.buttons[0].title, pv.buttons[0].icon],
          [taskReviewTexts.entry.label, true, null, taskReviewTexts.entry.title, '\uE73E'], 'Einstieg: Wort aus dem Textmodul, primär, frei');
        eq([av.buttons[0].primary, av.buttons.filter(b => b.primary).length, av.buttons[2].primary, av.buttons[2].reason, av.buttons[2].label],
          [true, 1, false, null, 'Pausieren'], 'nur der Einstieg ist gefüllt; „Pausieren“ nie gesperrt und nie gefüllt');
        eq([pv.callout.level, pv.callout.title, pv.callout.text, pv.callout.action ?? null],
          ['warn', 'Von Claude geändert – bitte prüfen', taskReviewTexts.callout.paused, null], 'Kasten pausiert (Wortlaut des Prüf-Dialogs)');
        eq([av.callout.level, av.callout.text, av.tone, av.chips[0].text], ['warn', taskReviewTexts.callout.active, 'review', 'Bitte prüfen'],
          'Kasten aktiv: „… ist die Aufgabe pausiert“ steht dort nicht');
        eq([pv.buttons[2].reason, av.buttons[3].reason], [taskReviewTexts.entry.lock, taskReviewTexts.entry.lock], '„Jetzt starten“ gesperrt mit entry.lock');
        eq([pv.prompt.review, av.prompt.review, av.prompt.clamp], [true, true, false], 'Auftrag ganz gezeigt');
        const running = { ...active, runs: [run('r1', 'running', { started: loc(21, '12:05') })] };
        eq(view(running).buttons.map(b => b.act), ['stop', 'review', 'edit', 'pause', 'run-now', 'reveal', 'more'], 'mit laufendem Lauf: „Stoppen“ vorn');
        eq(view({ ...paused, runs: running.runs }).buttons.map(b => b.act), ['stop', 'review', 'edit', 'run-now', 'reveal', 'more'], 'pausiert mit Lauf: „Stoppen“ vorn');
        const noForm = taskDetailView(paused, { nowMs: NOW, actions: actsOf(paused, { hasForm: false }), runner: 'self' }).buttons[0];
        eq([noForm.act, noForm.reason], ['review', 'Das Formular für Aufgaben ist noch nicht da.'], 'ohne Formular gesperrt mit Grund');
        // alte Form: ohne Vermerk wie in 1.4.0
        const old = task('i0000003', { active: false });
        eq(btns(view(old)).map(b => b[0]), ['activate', 'run-now', 'edit', 'reveal', 'more'], 'alte Form, pausiert ohne Vermerk: „Aktivieren“');
        eq(btns(view(task('i0000004'))).map(b => b[0]), ['run-now', 'edit', 'pause', 'reveal', 'more'], 'alte Form, aktiv ohne Vermerk');
        eq(view(old).buttons.some(b => b.act === 'review'), false, 'kein Einstieg ohne Vermerk');
        """);

    [Fact]   // Kasten eines Laufs und eines eingereihten Laufs bei Vermerk führen zum Dialog
    public void Lauf_und_Eingereiht_bei_Vermerk_fuehren_zum_Dialog() => CheckDetail("""
        const review = task('j0000001', { active: false, needsReview: true, claudeChangedAt: loc(21, '11:05'), runs: [run(null, 'waiting', { started: null, manual: true })] });
        const w = waitingDetailView(review, review.runs[0], NOW);
        eq(w.callout.action, { act: 'review', label: 'Auftrag prüfen …' }, 'eingereiht: Textknopf im Kasten');
        eq([w.callout.level, w.callout.title, w.callout.text], ['warn', 'Von Claude geändert – bitte prüfen', taskReviewTexts.callout.paused], 'Kasten eingereiht, pausiert');
        const act = { ...review, active: true };
        eq(waitingDetailView(act, act.runs[0], NOW).callout.text, taskReviewTexts.callout.active, 'Kasten eingereiht, aktiv');
        const plain = task('j0000002', { runs: [run(null, 'waiting', { started: null, manual: true })] });
        eq(waitingDetailView(plain, plain.runs[0], NOW).callout ?? null, null, 'alte Form: ohne Vermerk kein Kasten');
        eq(Object.keys(waitingDetailView(plain, plain.runs[0], NOW)).includes('callout'), false, 'alte Form: Form des Ergebnisses unverändert');
        const done = { taskId: review.id, runId: 'r1', state: 'done', ended: loc(21, '02:04'), canContinue: true, denials: [] };
        const rv = runDetailView({ task: review, run: null, detail: done, nowMs: NOW, runner: 'self',
          actions: taskActions(review, { selectionKind: 'run', runner: 'self', hasForm: true, texts: CENTRAL_PAGE_TEXTS, detail: done }) });
        eq(rv.callout, null, 'ein fertiger Lauf trägt keinen Kasten (nur Zustände mit Kasten führen zum Dialog)');
        const stopped = runDetailView({ task: review, run: null, detail: { ...done, state: 'stopped' }, nowMs: NOW, runner: 'self', actions: null });
        eq(stopped.callout.action, { act: 'review', label: 'Auftrag prüfen …' }, 'Kasten eines Laufs: dasselbe Wort');
        """);

    [Fact]
    public void Kontextmenue_Auftrag_pruefen() => CheckDetail("""
        const idsOf = list => list.filter(i => i.kind !== 'separator').map(i => i.id);
        const paused = task('k0000001', { active: false, needsReview: true, claudeChangedAt: loc(21, '11:05') });
        const active = task('k0000002', { active: true, needsReview: true, claudeChangedAt: loc(21, '11:05') });
        const pm = taskMenuItems(paused, actsOf(paused));
        const am = taskMenuItems(active, actsOf(active));
        eq(idsOf(pm), ['run-now', 'edit', 'review', 'reveal', 'remove'], 'pausiert + Vermerk: nur „Auftrag prüfen …“, kein „Aktivieren“');
        eq(idsOf(am), ['run-now', 'edit', 'review', 'pause', 'reveal', 'remove'], 'aktiv + Vermerk: „Auftrag prüfen …“ und „Pausieren“ (nie schwerer als 1.4.0)');
        eq([pm[2].id, pm[2].label, pm[2].disabled], ['review', 'Auftrag prüfen …', false], 'Eintrag review');
        const pause = am.find(i => i.id === 'pause');
        eq([pause.label, pause.disabled, pause.title ?? null], ['Pausieren', false, null], '„Pausieren“ frei');
        const noForm = taskMenuItems(paused, actsOf(paused, { hasForm: false })).find(i => i.id === 'review');
        eq([noForm.disabled, noForm.title], [true, 'Das Formular für Aufgaben ist noch nicht da.'], 'ohne Formular gesperrt mit Grund');
        eq(idsOf(taskMenuItems(task('k0000003', { active: false }), actsOf(task('k0000003', { active: false })))), ['run-now', 'edit', 'activate', 'reveal', 'remove'], 'alte Form: „Aktivieren“');
        """);

    [Fact]   // 4.8: Ordner-Chips der Zentrale – zuerst die Projekte des Bands (zuletzt aktive fünf; Nebeneinander: die Spalten), dann Ordner anderer Aufgaben
    public void formFolderChips_Projekte_zuerst() => Check("""
        const proj = (name, cwd, lastMs) => ({ key: 'p:' + cwd.toLowerCase(), cwd, name, lastMs });
        const projects = [proj('Alt', 'C:\\Alt', 1), proj('Neu', 'C:\\Neu', 9), proj('Mitte', 'C:\\Mitte', 5), proj('Leer', 'C:\\Leer', null),
          proj('Vier', 'C:\\Vier', 4), proj('Drei', 'C:\\Drei', 3), { key: 'unknown', cwd: null, name: 'Ordner unbekannt', unknown: true }];
        const state = { tasks: [task('g0000001', { folder: 'c:\\neu\\' }), task('g0000002', { folder: 'D:\\Daten\\Bericht' }), task('g0000003', { folder: 'D:\\Daten\\Bericht' })] };
        eq(formFolderChips(state, { projects }), [{ label: 'Neu', folder: 'C:\\Neu' }, { label: 'Mitte', folder: 'C:\\Mitte' }, { label: 'Vier', folder: 'C:\\Vier' },
          { label: 'Drei', folder: 'C:\\Drei' }, { label: 'Alt', folder: 'C:\\Alt' }, { label: 'Bericht', folder: 'D:\\Daten\\Bericht' }],
          'fünf zuletzt aktive Projekte, dann Ordner anderer Aufgaben ohne Doppel (Vergleich über folderKey)');
        eq(formFolderChips(state, { projects, columns: [{ cwd: 'E:\\Spalte', name: 'Spalte' }, { cwd: 'C:\\Neu', name: 'Neu' }] }),
          [{ label: 'Spalte', folder: 'E:\\Spalte' }, { label: 'Neu', folder: 'C:\\Neu' }, { label: 'Bericht', folder: 'D:\\Daten\\Bericht' }],
          'Nebeneinander: zuerst die Ordner der Spalten');
        const veiled = [{ ...projects[0], hidden: true }, { ...proj('Weg', 'K:\\Weg', null), hidden: true, onlyHidden: true }];
        eq(formFolderChips(null, { projects: veiled }).map(c => c.label), ['Alt'], 'ausgeblendet wie bisher, aber nichts, das nur noch in dieser Liste steht');
        eq(formFolderChips(null, {}), [], 'ohne Stand und Projekte: keine');
        """);

    [Fact]
    public void Wortlaut_der_Seite_in_der_Zentrale() => Check("""
        eq([CENTRAL_PAGE_TEXTS.noDenials, CENTRAL_PAGE_TEXTS.continueLoading, CENTRAL_PAGE_TEXTS.reviewLock,
            CENTRAL_PAGE_TEXTS.continueRunning, CENTRAL_PAGE_TEXTS.continueNoSession, CENTRAL_PAGE_TEXTS.noTask],
          ['Für diesen Lauf sind keine abgelehnten Werkzeuge gespeichert – es gibt keine Regel zum Übernehmen.', 'Erst möglich, wenn der Lauf geladen ist.',
            'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.', 'Erst nach dem Ende des Laufs möglich.',
            'Ohne Sitzungskennung (Lauf ohne Ergebnis) lässt sich der Lauf nicht fortsetzen.', 'Erst in der Liste eine Aufgabe wählen.'], 'Sätze');
        eq(Object.values(CENTRAL_PAGE_TEXTS).filter(v => typeof v === 'string' && /[▶⏸⚠✕✓]/.test(v)), [], 'keine Zeichen (Nachtrag 9)'); // Zeichen: Abwesenheit
        eq(Object.isFrozen(CENTRAL_PAGE_TEXTS), true, 'eingefroren');
        eq(['reviewShow', 'reviewResume'].filter(k => k in CENTRAL_PAGE_TEXTS), [], 'Task 11B: die alten Sätze zu „Geprüft, aktivieren“ entfallen');
        """);

    [Fact]
    public void Nach_den_Reviews_von_Task_8() => CheckDetail("""
        // Code K-1: „Stoppen“ auch, wenn die Aufgabe pausiert (oder zu prüfen) ist und ein Lauf läuft – vorangestellt wie bei „aktiv“.
        const pausedBusy = task('h0000001', { active: false, runs: [run('r1', 'running', { started: loc(21, '12:05') })] });
        eq(btns(taskDetailView(pausedBusy, { nowMs: NOW, actions: actsOf(pausedBusy), runner: 'self' })).map(b => b[0]),
          ['stop', 'activate', 'run-now', 'edit', 'reveal', 'more'], 'pausiert mit laufendem Lauf: „Stoppen“ zuerst');
        const reviewBusy = task('h0000002', { active: false, needsReview: true, runs: [run('r1', 'running', { started: loc(21, '12:05') })] });
        eq(btns(taskDetailView(reviewBusy, { nowMs: NOW, actions: actsOf(reviewBusy), runner: 'self' })).map(b => b[0]),
          ['stop', 'review', 'edit', 'run-now', 'reveal', 'more'], 'bitte prüfen mit laufendem Lauf: „Stoppen“ zuerst');
        // R8-2: „Werkzeug abgelehnt“ ohne gespeicherte Ablehnungen – der Kasten nennt den Grund statt des „Erlauben …“-Satzes.
        const t = task('h0000003', { name: 'Nachtbuild' });
        const det = (state, f = {}) => ({ taskId: t.id, runId: 'r1', state, scheduled: loc(21, '02:00'), started: loc(21, '02:00'), ended: loc(21, '02:04'),
          durationMs: 252000, costUsd: null, model: 'claude-opus-5-5-mit-einem-langen-namen', permissionMode: 'default', catchUp: false, manual: false,
          lastTool: null, detail: null, resultText: '', errorText: null, claudeError: null, denials: [], mcpServers: [], canContinue: true, sessionId: 'x', ...f });
        const view = (d, tk = t) => runDetailView({ task: tk, run: null, detail: d, nowMs: NOW, runner: 'self',
          actions: taskActions(tk, { selectionKind: 'run', runner: 'self', hasForm: true, texts: CENTRAL_PAGE_TEXTS, detail: d }) });
        const empty = view(det('toolDenied'));
        eq([empty.callout.text, empty.callout.action ?? null, btns(empty)[0]],
          ['Claude durfte in diesem Lauf Werkzeuge nicht benutzen. Für diesen Lauf sind keine abgelehnten Werkzeuge gespeichert – es gibt keine Regel zum Übernehmen.',
            null, ['allow', 'Erlauben und erneut starten …', true, 'Für diesen Lauf sind keine abgelehnten Werkzeuge gespeichert – es gibt keine Regel zum Übernehmen.']],
          'ohne Ablehnungen: Satz von noDenials im Kasten und als Grund am Knopf');
        // UX K7: Modell als Text (zweizeilig erlaubt), „Schätzung von Claude“ nur mit Kosten.
        eq(empty.figures, [{ label: 'Dauer', value: '4:12', sub: '' }, { label: 'Kosten', value: '–', sub: '' },
          { label: 'Modell', value: 'claude-opus-5-5-mit-einem-langen-namen', sub: 'Nur erlaubte Werkzeuge (default)', text: true }], 'Kennzahlen');
        // UX K5: jeder Kasten eines Laufs bei „bitte prüfen“ führt zum Auftrag; keine gefüllte Hauptaktion.
        const review = task('h0000004', { name: 'Geprüft?', needsReview: true, active: false });
        const stopped = view(det('stopped', { taskId: review.id }), review);
        eq([stopped.callout.title, stopped.callout.action, btns(stopped).map(b => b[2])], ['Gestoppt', { act: 'review', label: 'Auftrag prüfen …' }, [false, false]],
          'gestoppt bei „bitte prüfen“: „Auftrag prüfen“ im Kasten');
        eq([view(det('done')).callout, btns(view(det('done')))[0][2]], [null, true], 'ohne „bitte prüfen“ wie bisher');
        // UX K8: Titel eines laufenden Laufs mit der Startzeit (wie beendet), die Dauer trägt der Chip.
        const busy = task('h0000005', { name: 'Nachtbuild', runs: [run('r1', 'running', { started: loc(21, '12:05') })] });
        const live = view(det('running', { taskId: busy.id, started: loc(21, '12:05'), ended: null, durationMs: null }), busy);
        eq([live.title, live.label, live.chips[0].text], ['Lauf heute 12:05', 'Lauf: Nachtbuild, heute 12:05', 'Läuft seit 5:00'], 'laufend: Titel ohne „seit“');
        // UX K10: gesperrtes „Erlauben …“ im Menü mit Grund (wie alle gesperrten Einträge).
        const menuDet = det('toolDenied', { denials: [] });
        const items = runMenuItems(run('r1', 'toolDenied'), t, { actions: actsOf(t, { selectionKind: 'run', detail: menuDet }), selected: true });
        eq(items.filter(i => i.id === 'allow').map(i => [i.disabled, i.title ?? null]),
          [[true, 'Für diesen Lauf sind keine abgelehnten Werkzeuge gespeichert – es gibt keine Regel zum Übernehmen.']], 'gesperrt mit Grund');
        // Code K-7: die Schlüssel der Zeilen stehen nur in tasks-format.js (Seite, Fenster und Zentrale lesen sie von dort).
        eq([taskKey('a0000001'), runKey('a0000001', '20261021-0200')], ['t:a0000001', 'r:a0000001:20261021-0200'], 'Schlüssel bauen');
        eq(['t:a0000001', 'r:a0000001:20261021-0200', 'w:a0000001:2', 'm:a0000001', 'x:a0000001', 't:A0000001', null].map(parseRowKey), [
          { kind: 'task', taskId: 'a0000001', runId: null, index: null }, { kind: 'run', taskId: 'a0000001', runId: '20261021-0200', index: null },
          { kind: 'waiting', taskId: 'a0000001', runId: null, index: 2 }, { kind: 'more', taskId: 'a0000001', runId: null, index: null }, null, null, null],
          'Schlüssel lesen');
        eq(taskRows({ tasks: [task('a0000001', { runs: [run('20261021-0200', 'done'), run(null, 'waiting')] })] }, {})
          .map(r => r.key), ['t:a0000001', 'r:a0000001:20261021-0200', 'w:a0000001:0'], 'dieselben Schlüssel in den Zeilen des Baums');
        """);

    [Fact]   // mit Vermerk „von Claude“ ist der Auftrag immer ganz zu sehen – „gezeigt“ heißt der ganze Auftrag
    public void Auftrag_mit_Vermerk_nie_gekuerzt() => CheckDetail("""
        const long = Array.from({ length: 20 }, (_, i) => `Zeile ${i + 1}`).join('\n');
        const noted = task('i0000001', { prompt: long, claudeChangedAt: loc(21, '11:05') });
        const plain = task('i0000002', { prompt: long });
        const view = t => taskDetailView(t, { nowMs: NOW, actions: actsOf(t), runner: 'self' }).prompt;
        eq([view(noted).clamp, view(noted).review, view(noted).text === long], [false, false, true], 'Vermerk ohne „bitte prüfen“: nicht gekürzt');
        eq(view(plain).clamp, true, 'ohne Vermerk über 16 Zeilen: weiter gekürzt');
        eq(view(task('i0000003', { prompt: long, claudeChangedAt: 'unlesbar' })).clamp, false, 'auch ein Vermerk ohne lesbare Zeit');
        """);

    [Fact]   // 4.14: Kurzform auf den Projektseiten – höchstens drei Zeilen in fester Folge; ohne Aufgaben im Umfang null
    public void tasksDigest_drei_Zeilen_in_fester_Folge_ohne_Aufgaben_null() => Check("""
        const state = tasks => ({ runner: 'self', nextRun: null, tasks, warnings: [] });
        const all = tasksScope('all', {});
        const alpha = tasksScope(ALPHA.key, { projects: [ALPHA, BETA] });
        eq([tasksDigest(null, all, NOW), tasksDigest({ tasks: 'kaputt' }, all, NOW), tasksDigest(state([]), all, NOW),
            tasksDigest(state([task('c0000001', { folder: 'D:\\Beta' })]), alpha, NOW), tasksDigest(state([task('c0000001')]), tasksScope('unknown'), NOW)],
          [null, null, null, null, null], 'ohne Stand bzw. ohne Aufgaben im Umfang: null (der Abschnitt entfällt)');
        const list = [
          task('c0000001', { name: 'Bericht', nextRuns: [loc(21, '17:00')] }),
          task('c0000002', { name: 'Prüfen eins', active: false, needsReview: true }),
          task('c0000003', { name: 'Prüfen zwei', active: false, needsReview: true, folder: 'D:\\Beta', nextRuns: [loc(21, '12:30')] }),
          task('c0000004', { name: 'Kaputt', runs: [run('r2', 'toolDenied', { seen: false, started: loc(21, '02:00') })] }),
          task('c0000005', { name: 'Wartet', runs: [run('w1', 'waiting', { runId: null, started: null }), run('r1', 'error', { seen: false, started: loc(21, '04:00') })] }),
          task('c0000006', { name: 'Gesehen', runs: [run('r3', 'error', { seen: true })] }),
          task('c0000007', { name: 'Fertig mit Hinweis', toastOnDone: true, runs: [run('r4', 'done', { seen: false })] }),
          task('c0000008', { name: 'Altes Problem', runs: [run('r6', 'done', { seen: true }), run('r5', 'error', { seen: false })] }),
          task('c0000009', { name: 'Früher', folder: 'D:\\Beta', nextRuns: [loc(21, '13:00')] }),
        ];
        eq(tasksDigest(state(list), all, NOW), { rows: [
          { id: 'review', icon: '\uE7BA', tone: 'warn', text: '2 zu prüfen' },
          { id: 'problem', icon: '\uEA39', tone: 'error', text: '3 mit neuem Problem' },
          { id: 'next', icon: '\uE787', tone: 'accent', text: 'Nächster Lauf heute 13:00: Früher' }] },
          'Folge: zu prüfen, mit neuem Problem (wie der Punkt am Reiter: jeder ungesehene Lauf mit Problem; Symbol des jüngsten), nächster Lauf (nur aktive)');
        eq(tasksDigest(state(list), alpha, NOW).rows.map(r => r.text), ['1 zu prüfen', '3 mit neuem Problem', 'Nächster Lauf heute 17:00: Bericht'],
          'Projekt: nur Aufgaben seines Ordners');
        eq(tasksDigest(state([list[7]]), all, NOW).rows[0].text, '1 mit neuem Problem',
          'UX W2, R9-3: älterer Lauf ungesehen gescheitert, neuerer gesehen fertig – zählt (wie der Punkt)');
        eq(tasksDigest(state([list[0], list[3]]), all, NOW).rows.map(r => [r.id, r.icon, r.tone]),
          [['problem', '\uE72E', 'warn'], ['next', '\uE787', 'accent']], 'feste Folge auch mit weniger Zeilen');
        eq(tasksDigest(state([task('c0000010', { active: false }), task('c0000011', { nextRuns: [] }), list[5], list[6]]), all, NOW).rows,
          [{ id: 'none', icon: '\uE787', tone: 'muted', text: 'Keine Aufgabe ist eingeplant.' }],
          'Aufgaben ohne Zeile: ein Satz (Mockup) mit dem Kalender in der dritten Textfarbe (UX K7); „fertig“ mit Hinweis ist kein Problem');
        eq(tasksDigest(state([task('c0000012', { runs: [run('r7', 'neu', { seen: false })] })]), all, NOW).rows[0],
          { id: 'problem', icon: '\uE9CE', tone: 'unknown', text: '1 mit neuem Problem' }, 'unbekannter Zustand ist ein Problem in der zweiten Textfarbe');
        eq(tasksDigest(state([task('c0000013', { nextRuns: ['2026-10-26T07:00:00+01:00'] })]), all, NOW).rows[0].text, 'Nächster Lauf Mo 26.10. 07:00: Aufgabe c0000013',
          'auch nach mehr als 24 Stunden');
        """);

    [Fact]   // Punkt am Reiter und Kurzform aus derselben Regel – Punkt ⇔ Zeile „zu prüfen“ oder „mit neuem Problem“
    public void Punkt_am_Reiter_und_Kurzform_aus_derselben_Regel() => Check("""
        const all = tasksScope('all', {});
        const cases = {
          leer: [task('c0000001')],
          pruefen: [task('c0000002', { active: false, needsReview: true })],
          fehler: [task('c0000003', { runs: [run('r1', 'error', { seen: false })] })],
          gesehen: [task('c0000004', { runs: [run('r1', 'error', { seen: true })] })],
          fertigMitHinweis: [task('c0000005', { toastOnDone: true, runs: [run('r1', 'done', { seen: false })] })],
          aelter: [task('c0000006', { runs: [run('r2', 'done', { seen: true }), run('r1', 'timeLimit', { seen: false })] })],
          gestoppt: [task('c0000007', { runs: [run('r1', 'stopped', { seen: false })] })],
          eingereiht: [task('c0000008', { runs: [run(null, 'waiting', { seen: false }), run('r1', 'quotaExhausted', { seen: false })] })],
        };
        const seen = Object.entries(cases).map(([name, tasks]) => {
          const st = { tasks };
          const rows = (tasksDigest(st, all, NOW) ?? { rows: [] }).rows.map(r => r.id);
          return [name, tabBadge(st, all).dot, rows.includes('review') || rows.includes('problem')];
        });
        eq(seen.filter(([, dot, row]) => dot !== row), [], 'Punkt genau dann, wenn eine Zeile ihn erklärt');
        eq(seen.map(([name, dot]) => [name, dot]), [['leer', false], ['pruefen', true], ['fehler', true], ['gesehen', false], ['fertigMitHinweis', false],
          ['aelter', true], ['gestoppt', false], ['eingereiht', true]], 'ungesehener Lauf mit Problem (alles außer fertig und gestoppt)');
        eq([unseenProblem(run('r', 'error', { seen: false }), task('x')), unseenProblem(run('r', 'done', { seen: false }), task('x', { toastOnDone: true })),
            unseenProblem(run('r', 'error', { seen: true }), task('x')), unseenProblem(null, task('x'))], [true, false, false, false], 'unseenProblem');
        """);

    [Fact]   // „Problem eines Laufs“ und „erster lesbarer Termin“ an einer Stelle (Fahrplan, Kurzform, Ausführerzeile, Liste)
    public void nextRunOf_und_isProblemState() => Check("""
        eq([nextRunOf(task('x', { nextRuns: ['bald', loc(21, '17:00'), loc(22, '17:00')] })), nextRunOf(task('x', { nextRuns: [] })), nextRunOf(task('x', { nextRuns: 'kaputt' })),
            nextRunOf(null)], [loc(21, '17:00'), null, null, null], 'erster lesbarer Termin oder null');
        eq(['waiting', 'running', 'done', 'stopped', 'error', 'toolDenied', 'quotaExhausted', 'budgetLimit', 'timeLimit', 'aborted', 'neu', undefined].map(isProblemState),
          [false, false, false, false, true, true, true, true, true, true, true, true], 'Problem: alles außer eingereiht, läuft, fertig, gestoppt');
        """);

    [Fact]   // rein (kein DOM, keine Uhr, kein localeCompare), Symbole als \uXXXX
    public void Modul_ist_rein()
    {
        var code = Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks-format.js")), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
        code = Regex.Replace(code, @"/\*.*?\*/", "", RegexOptions.Singleline);
        Assert.DoesNotMatch(@"\bdocument\b|\bwindow\b|(?<![\w$.])el\(|addEventListener|Date\.now|localeCompare|innerHTML", code);
        Assert.DoesNotMatch(@"from\s+'\./dom\.js'", code);
        Assert.DoesNotMatch("[\uE000-\uF8FF]", File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks-format.js")));
    }
}
