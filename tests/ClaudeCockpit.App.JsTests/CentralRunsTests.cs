// CentralRunsTests.cs – Tests für central-runs.js
// Zweck: Läufe mit Sitzungen und Aufgaben zusammenführen (eine Zeile je Kennung, lebender Zustand, Name und „gelöscht“ erst mit
//        tasks-state, Zustand aus tasks-state vor der Liste), Kopf, Filter (Zeitraum, nur aktive, Suche), Sortierung, Zeitformate
//        und Namen für Bildschirmleser. Reine Funktionen ohne Fenster; Zeitzone Europe/Berlin, „jetzt“ Fr 20.11.2026 15:05.
//        Zustand und Wörter werden verglichen, nie Zeichen der Oberfläche.
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralRunsTests
{
    private static void Run(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-runs.js")
            .Check(Rig + body);

    private const string Rig = """
        const L = (y, mo, d, h = 12, mi = 0) => new Date(y, mo - 1, d, h, mi).getTime();
        const at = (...a) => new Date(L(...a)).toISOString();
        const T0 = L(2026, 11, 20, 15, 5);
        const run = (id, f = {}) => ({ sessionId: id, taskId: 't1', runId: 'r-' + id, name: 'Nachtbericht', folder: 'C:\\Projekte\\Mein Projekt',
          started: at(2026, 11, 19, 2, 0), ended: at(2026, 11, 19, 2, 5), state: 'done', costUsd: 0.12, seen: true, ...f });
        const row = (id, f = {}) => ({ sessionId: id, source: 'cockpit', open: 'inCockpit', cwd: 'C:\\Projekte\\Mein Projekt', title: 'x',
          state: 'waiting', ...f });
        const task = (f = {}) => ({ id: 't1', name: 'Nachtbericht', runs: [], ...f });
        const merged = (runs, extra = {}) => mergeTaskRuns({ sessions: [], runs, tasks: null, ...extra });
        """;

    [Fact]
    public void Lauf_nimmt_die_gleiche_Sitzung_aus_den_Sitzungen() => Run("""
        const m = mergeTaskRuns({
          sessions: [row('AAAAAAAA', { source: 'past', open: 'notOpen', state: 'ended' }), row('BBBBBBBB')],
          runs: [run('aaaaaaaa')], tasks: null });
        eq(m.sessions.map(s => s.sessionId), ['BBBBBBBB'], 'sessions');
        eq(m.runs.length, 1, 'ein Lauf');
        eq(m.runs[0].key, 'r:aaaaaaaa', 'Schlüssel');
        eq(m.runs[0].live, null, 'keine lebende Zeile');
        eq(m.runs[0].open, 'notOpen', 'nicht offen');
        """);

    [Fact]
    public void Fortgesetzter_Lauf_traegt_den_lebenden_Zustand() => Run("""
        const m = mergeTaskRuns({ sessions: [row('cccccccc', { state: 'waiting' })], runs: [run('cccccccc')], tasks: null });
        eq(m.sessions.length, 0, 'Sitzung weg');
        eq(m.runs[0].look.word, 'wartet', 'Wort der Sitzung');
        eq(m.runs[0].look.cls, 'wb-st--waiting', 'Klasse');
        eq(m.runs[0].open, 'inCockpit', 'open');
        eq(runGroupHead(m.runs).waiting, 1, 'wartet im Kopf');
        eq(runGroupHead(m.runs).running, 0, 'läuft nicht');
        """);

    [Fact]
    public void Zustand_aus_tasks_state_geht_vor() => Run("""
        const m = mergeTaskRuns({ sessions: [], runs: [run('dddddddd', { state: 'running', ended: null, seen: false })],
          tasks: [task({ runs: [{ runId: 'r-dddddddd', state: 'done', seen: true }] })] });
        eq(m.runs[0].state, 'done', 'Zustand');
        eq(m.runs[0].look.word, 'fertig', 'Wort');
        eq(m.runs[0].look.spin, false, 'dreht nicht');
        eq(m.runs[0].seen, true, 'gesehen aus tasks-state');
        const l = merged([run('eeeeeeee', { state: 'running', ended: null })]);
        eq(l.runs[0].look.spin, true, 'läuft dreht');
        eq(l.runs[0].look.word, 'läuft', 'läuft');
        """);

    [Fact]
    public void Name_und_geloescht_erst_mit_tasks_state() => Run("""
        const a = merged([run('aaaaaaaa', { name: 'Alt' })]).runs[0];
        eq([a.name, a.taskGone], ['Alt', false], 'ohne tasks');
        const b = merged([run('aaaaaaaa', { name: 'Alt' })], { tasks: [] }).runs[0];
        eq([b.name, b.taskGone], ['Alt', true], 'Aufgabe fehlt');
        const c = merged([run('aaaaaaaa', { name: 'Alt' })], { tasks: [task({ name: 'Neu' })] }).runs[0];
        eq([c.name, c.taskGone], ['Neu', false], 'umbenannt');
        """);

    [Fact]
    public void Ungesehenes_Problem_zaehlt_im_Kopf() => Run("""
        const head = (state, seen) => runGroupHead(merged([run('aaaaaaaa', { state, seen })]).runs).problems;
        eq(head('error', false), 1, 'ungesehener Fehler');
        eq(head('error', true), 0, 'gesehen');
        eq(head('done', false), 0, 'fertig ist kein Problem');
        """);

    [Fact]
    public void Sortierung_laufende_zuerst_dann_neueste() => Run("""
        const m = merged([
          run('aaaaaaaa', { started: at(2026, 11, 18, 2) }),
          run('bbbbbbbb', { started: at(2026, 11, 19, 2) }),
          run('cccccccc', { started: at(2026, 11, 10, 2), state: 'running', ended: null }),
        ]);
        eq(sortTaskRuns(m.runs).map(v => v.sessionId), ['cccccccc', 'bbbbbbbb', 'aaaaaaaa'], 'Folge');
        eq(m.runs.map(v => v.sessionId), ['aaaaaaaa', 'bbbbbbbb', 'cccccccc'], 'Eingabe unverändert');
        """);

    [Fact]
    public void Filter_Zeitraum_laesst_laufende_stehen() => Run("""
        const m = merged([
          run('aaaaaaaa', { started: at(2026, 11, 10, 2) }),
          run('bbbbbbbb', { started: at(2026, 11, 10, 2), state: 'running', ended: null }),
          run('cccccccc', { started: at(2026, 11, 20, 2) }),
        ]).runs;
        const f = filterTaskRuns(m, { query: '', period: 'today', onlyActive: false }, T0, undefined, new Map());
        eq(f.map(v => v.sessionId).sort(), ['bbbbbbbb', 'cccccccc'], 'heute');
        """);

    [Fact]
    public void Filter_nur_aktive() => Run("""
        const m = mergeTaskRuns({ sessions: [row('cccccccc', { state: 'done' })],
          runs: [run('aaaaaaaa'), run('bbbbbbbb', { state: 'running', ended: null }), run('cccccccc')], tasks: null }).runs;
        const f = filterTaskRuns(m, { query: '', period: 'all', onlyActive: true }, T0, undefined, new Map());
        eq(f.map(v => v.sessionId).sort(), ['bbbbbbbb', 'cccccccc'], 'laufend oder im Cockpit offen');
        """);

    [Fact]
    public void Suche_findet_Name_Projekt_und_Zustandswort() => Run("""
        const m = merged([
          run('aaaaaaaa', { name: 'Backup', state: 'error', folder: 'D:\\Anderes' }),
          run('bbbbbbbb', { name: 'Nachtbericht' }),
        ]).runs;
        const find = q => filterTaskRuns(m, { query: q, period: 'all', onlyActive: false }, T0, undefined, new Map()).map(v => v.sessionId);
        eq(find('fehler'), ['aaaaaaaa'], 'Zustandswort');
        eq(find('mein'), ['bbbbbbbb'], 'Projektname');
        eq(find('backup'), ['aaaaaaaa'], 'Name');
        eq(find('xyz'), [], 'kein Treffer');
        """);

    [Fact]
    public void runWhen_Formate() => Run("""
        eq(runWhen(at(2026, 11, 20, 2), T0), '02:00', 'heute');
        eq(runWhen(at(2026, 11, 19, 2), T0), 'Gestern 02:00', 'gestern');
        eq(runWhen(at(2026, 11, 18, 2), T0), 'Mi 02:00', 'Wochentag');
        eq(runWhen(at(2026, 11, 10, 2), T0), '10.11. 02:00', 'älter');
        """);

    [Fact]
    public void runningFor_Formate() => Run("""
        const s = '2026-11-20T10:00:00Z', ms = Date.parse(s);
        eq(runningFor(s, ms + 192 * 1000), '3:12', 'Minuten');
        eq(runningFor(s, ms + 3725 * 1000), '1:02:05', 'Stunde');
        const v = merged([run('aaaaaaaa', { started: s, state: 'running', ended: null })]).runs[0];
        eq(runLine2(v, ms + 192 * 1000), 'läuft seit 3:12', 'Zeile 2 läuft');
        eq(runLine2(merged([run('bbbbbbbb')]).runs[0], T0), 'fertig', 'Zeile 2 sonst');
        """);

    [Fact]
    public void Namen_fuer_Bildschirmleser() => Run("""
        eq(groupAriaLabel({ count: 8, waiting: 1, problems: 1, running: 1 }, false),
          'Aufgaben, 8 Läufe, 1 wartet, 1 mit neuem Problem, 1 läuft, zugeklappt', 'Gruppe');
        eq(groupAriaLabel({ count: 1, waiting: 0, problems: 0, running: 0 }, true), 'Aufgaben, 1 Lauf, aufgeklappt', 'einer');
        const v = merged([run('aaaaaaaa')]).runs[0];
        eq(runAriaLabel(v, 'Mein Projekt', T0), 'Aufgabe, Nachtbericht, fertig, Gestern 02:00, Projekt Mein Projekt', 'Lauf');
        const u = merged([run('bbbbbbbb', { state: 'error', seen: false })]).runs[0];
        eq(runAriaLabel(u, 'Mein Projekt', T0), 'Aufgabe, Nachtbericht, Fehler, Gestern 02:00, Projekt Mein Projekt, ungesehen', 'ungesehen');
        const o = mergeTaskRuns({ sessions: [row('cccccccc', { state: 'done' })], runs: [run('cccccccc')], tasks: null }).runs[0];
        eq(runAriaLabel(o, 'Mein Projekt', T0), 'Aufgabe, Nachtbericht, fertig, Gestern 02:00, Projekt Mein Projekt, im Cockpit offen', 'offen');
        """);

    [Fact]
    public void Schluessel_und_Konstanten() => Run("""
        eq(taskGroupKey('C:\\Projekte\\Mein Projekt\\'), 't:c:\\projekte\\mein projekt', 'Gruppe');
        eq(taskGroupKey(null), 't:unknown', 'ohne Ordner');
        eq(taskRunKey('abc'), 'r:abc', 'Lauf');
        eq([TASK_RUN_LIMIT, TASK_RUNS_TIME_KEY], [5, 't:*'], 'Konstanten');
        """);

    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    [Fact]
    public void Laeufe_englisch_ohne_deutsche_Zeichen() =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-runs.js").Check(Rig + """
        const seen = Object.values(RUNS_TEXTS).filter(v => typeof v === 'string');
        eq([RUNS_TEXTS.group, RUNS_TEXTS.groupTitle, RUNS_TEXTS.markCockpit, RUNS_TEXTS.moreRuns(3), RUNS_TEXTS.fewerRuns, RUNS_TEXTS.chip],
          ['Tasks', 'Runs of automated tasks', 'Open in Cockpit', 'Show 3 more', 'Show fewer', 'Task run'], 'Gruppe');
        eq([RUNS_TEXTS.actionContinue, RUNS_TEXTS.actionFront, RUNS_TEXTS.actionTask, RUNS_TEXTS.actionExplorer, RUNS_TEXTS.actionCopyId, RUNS_TEXTS.retry],
          ['Resume conversation', 'Bring Cockpit to front', 'Go to task', 'Show in Explorer', 'Copy ID', 'Try again'], 'Aktionen');
        eq([RUNS_TEXTS.waitingTitle(1), RUNS_TEXTS.waitingTitle(2), RUNS_TEXTS.problemsTitle(2), RUNS_TEXTS.runningTitle(1), RUNS_TEXTS.runningTitle(4)],
          ['1 waiting', '2 waiting', '2 with a new problem', '1 running', '4 running'], 'Zähler');
        eq(RUNS_TEXTS.noMatch('xyz'), 'No session and no run matches "xyz".', 'Suche');
        const head = { count: 1, waiting: 0, problems: 0, running: 0 };
        eq([groupAriaLabel(head, false), groupAriaLabel({ count: 2, waiting: 1, problems: 1, running: 1 }, true)],
          ['Tasks, 1 run, collapsed', 'Tasks, 2 runs, 1 waiting, 1 with a new problem, 1 running, expanded'], 'Name der Gruppe');
        const view = { name: 'Nightly', look: { word: 'done', spin: false }, started: at(2026, 11, 19, 2, 0), unseenProblem: true, open: 'inCockpit' };
        eq(runAriaLabel(view, 'Alpha', T0), 'Task, Nightly, done, Yesterday 2:00 AM, Project Alpha, unseen, open in Cockpit', 'Name der Laufzeile');
        eq(runLine2({ look: { word: 'running', spin: true }, started: at(2026, 11, 20, 15, 1) }, T0), 'running since 4:00', 'läuft seit');
        eq([runWhen(at(2026, 11, 19, 2, 0), T0, undefined)], ['Yesterday 2:00 AM'], 'Zeit des Laufs');
        eq([...seen, groupAriaLabel(head, true), runAriaLabel(view, 'Alpha', T0)].every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
