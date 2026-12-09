// CentralPageTests.Laeufe.cs – Tests der Seite eines Aufgabenlaufs, der Projektseite und des Hinweises (Teildatei von CentralPageTests)
// Stand: 2026-11-28
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralPageTests
{
    private const string RunsRig = """
        const TK = 't:c:\\projekte\\alpha';
        const trun = (id, f = {}) => ({ sessionId: id, taskId: 'c0000001', runId: 'r-' + id.slice(-2), name: 'Nachtbericht', folder: ALPHA,
          started: iso(-5400), ended: iso(-5300), state: 'done', costUsd: 0.12, seen: true, ...f });
        const trunState = (runId, f = {}) => ({ runId, state: 'done', started: iso(-5400), ended: iso(-5300), seen: true, costUsd: 0.12,
          durationMs: 125000, summary: 'Alles in Ordnung.', ...f });
        const expand = () => { if (rowEl(TK).getAttribute('aria-expanded') === 'false') rowEl(TK).fire('click', { detail: 1 }); };
        const chips = () => byClass(view(), 'wb-chip__text').map(n => n.textContent);
        const acts = () => walk(view(), n => n.tagName === 'BUTTON' && n.dataset.act && n.dataset.act !== 'messages').map(n => n.dataset.act);
        const hints = () => byClass(view(), 'wb-hint').map(n => n.textContent).filter(t => t !== '');
        const facts = () => {
          const dl = one(view(), 'wb-facts');
          const out = {};
          for (let i = 0; i + 1 < dl.children.length; i += 2) out[dl.children[i].textContent] = dl.children[i + 1].textContent;
          return out;
        };
        const setup = (runState = {}, run = {}, sessions = three()) => {
          open();
          config();
          tstate([ttask('c0000001', { name: 'Nachtbericht', runs: [trunState('r-03', runState), trunState('r-05', { state: 'running', ended: null }),
            trunState('r-07', { state: 'error' })] })]);
          state(sessions, { folders: [folder(ALPHA)] });
          host('central-task-runs', { runs: [trun(PAST, run)], error: null });
          expand();
        };

        """;

    [Fact]   // 4.8: Titel = Name der Aufgabe, Chips „Lauf einer Aufgabe“ und Zustand, Aktionen, Fakten nur aus tasks-state
    public void Seite_des_Laufs_Kopf_Chips_Aktionen() => Check(Three + TasksRig + RunsRig + """
        setup();
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq([view().dataset.view, view().dataset.key, text(view(), 'wb-d__title')], ['run', 's:' + PAST, 'Nachtbericht'], 'Seite des Laufs, Titel = Name der Aufgabe');
        eq(chips(), ['Lauf einer Aufgabe', 'fertig'], 'Chips');
        eq(acts(), ['run-continue', 'run-task', 'reveal', 'copy'], 'Aktionen');
        eq([label(act('run-continue')), act('run-continue').getAttribute('aria-disabled'), act('run-continue').className.includes('wb-btn--primary')],
          ['Im Gespräch fortsetzen', null, true], 'Hauptaktion frei bei done');
        eq(last('central-select'), { type: 'central-select', scope: 'session', key: PAST }, 'der Host wählt die Sitzung des Laufs');
        const f = facts();
        eq([f['Aufgabe'], f['Projekt'], f['Ordner'], f['Dauer'], f['Ergebnis'], f['Kennung']], ['Nachtbericht', 'Alpha', ALPHA, '2:05', 'Alles in Ordnung.', PAST],
          'Fakten aus Lauf und tasks-state');
        eq(/0,12/.test(f['Kosten']), true, 'Kosten');
        eq([label(act('run-task')), label(act('reveal')), label(act('copy'))], ['Zur Aufgabe', 'Im Explorer zeigen', 'Kennung kopieren'], 'Beschriftungen');
        eq(one(view(), 'wb-callout'), undefined, 'ohne Problem kein Kasten');
        onlyAllowed();
        """);

    [Fact]   // 4.8: läuft er, ist „Im Gespräch fortsetzen“ gesperrt, der Kasten sagt warum
    public void Laufender_Lauf_sperrt_Fortsetzen_mit_Grund() => Check(Three + TasksRig + RunsRig + """
        setup({ state: 'running', ended: null }, { state: 'running', ended: null });
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq([act('run-continue').getAttribute('aria-disabled'), act('run-continue').getAttribute('aria-description')],
          ['true', 'Der Lauf ist noch nicht zu Ende.'], 'gesperrt mit Grund');
        eq([text(view(), 'wb-callout__title'), text(view(), 'wb-callout__text')],
          ['Der Lauf arbeitet ohne Terminal.', 'Im Gespräch fortsetzen geht erst nach seinem Ende.'], 'Kasten');
        act('run-continue').fire('click', { detail: 1 });
        eq(count('central-resume'), 0, 'gesperrt schickt nichts');
        onlyAllowed();
        """);

    [Fact]   // 4.8: „Im Gespräch fortsetzen“ schickt central-resume mit der Kennung, „Startet …“ bis zum nächsten Stand
    public void Fortsetzen_schickt_central_resume() => Check(Three + TasksRig + RunsRig + """
        setup();
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        act('run-continue').fire('click', { detail: 1 });
        eq([count('central-resume'), last('central-resume')], [1, { type: 'central-resume', sessionId: PAST }], 'central-resume mit der Kennung');
        eq([label(act('run-continue')), act('run-continue').getAttribute('aria-busy')], ['Startet …', 'true'], 'Startet …');
        act('run-continue').fire('click', { detail: 1 });
        eq(count('central-resume'), 1, 'kein zweiter Start');
        onlyAllowed();
        """);

    [Fact]   // 4.8: fortgesetzt (im Cockpit offen) zeigt „Cockpit nach vorn“ statt „Im Gespräch fortsetzen“
    public void Im_Cockpit_offen_zeigt_Cockpit_nach_vorn() => Check(Three + TasksRig + RunsRig + """
        setup();
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        state(three().map(r => r.sessionId === PAST ? { ...r, source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 7100 } : r), { folders: [folder(ALPHA)] });
        eq([view().dataset.view, acts()], ['run', ['front', 'run-task', 'reveal', 'copy']], 'Seite bleibt, Hauptaktion wechselt');
        eq(chips().includes('Im Cockpit offen'), true, 'Chip „Im Cockpit offen“');
        act('front').fire('click', { detail: 1 });
        eq(last('central-front'), { type: 'central-front', sessionId: PAST }, 'holt das Cockpit nach vorn');
        onlyAllowed();
        """);

    [Fact]   // 4.8: „Zur Aufgabe“ wechselt in den Bereich „Aufgaben“ und wählt den Lauf
    public void Zur_Aufgabe_wechselt_den_Bereich_und_waehlt_den_Lauf() => Check(Three + TasksRig + RunsRig + """
        setup();
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        act('run-task').fire('click', { detail: 1 });
        eq([byId('central-tab-tasks').getAttribute('aria-selected'), last('task-detail')],
          ['true', { type: 'task-detail', taskId: 'c0000001', runId: 'r-03' }], 'Bereich „Aufgaben“, Lauf gewählt');
        onlyAllowed();
        """);

    [Fact]   // die Seite eines ungesehenen Laufs mit Problem schickt task-seen, genau einmal
    public void Seite_des_Laufs_mit_Problem_schickt_task_seen_einmal() => Check(Three + TasksRig + RunsRig + """
        setup({ state: 'error', seen: false }, { state: 'error', seen: false });
        eq(count('task-seen'), 0, 'vor der Wahl nichts');
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq([count('task-seen'), last('task-seen')], [1, { type: 'task-seen', taskId: 'c0000001', runId: 'r-03' }], 'task-seen mit Aufgabe und Lauf');
        state(three(), { folders: [folder(ALPHA)] });
        host('central-task-runs', { runs: [trun(PAST, { state: 'error', seen: false })], error: null });
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq(count('task-seen'), 1, 'je Lauf höchstens einmal, solange er ungesehen bleibt');
        onlyAllowed();
        """);

    [Fact]   // bei inaktiver Zentrale erst mit dem Aktivieren
    public void Seite_des_Laufs_task_seen_erst_bei_aktiver_Zentrale() => Check(Three + TasksRig + RunsRig + """
        setup({ state: 'error', seen: false }, { state: 'error', seen: false });
        win.fire('blur');
        eq(document.documentElement.getAttribute('data-window'), 'inactive', 'Zentrale inaktiv');
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq([view().dataset.view, count('task-seen')], ['run', 0], 'Seite gezeigt, aber inaktiv: nichts');
        win.fire('focus');
        eq([count('task-seen'), last('task-seen')], [1, { type: 'task-seen', taskId: 'c0000001', runId: 'r-03' }], 'beim Aktivieren');
        onlyAllowed();
        """);

    [Fact]   // kein task-seen für gesehene, laufende und fertige Läufe, nicht im Bereich „Aufgaben“ (dort sendet dessen Seite)
    public void Seite_des_Laufs_ohne_Problem_schickt_kein_task_seen() => Check(Three + TasksRig + RunsRig + """
        setup({ state: 'error', seen: true }, { state: 'error', seen: true });
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq(count('task-seen'), 0, 'gesehener Fehler');
        setup({ state: 'running', ended: null, seen: false }, { state: 'running', ended: null, seen: false });
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq(count('task-seen'), 0, 'läuft');
        setup({ state: 'done', seen: false }, { state: 'done', seen: false });
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq(count('task-seen'), 0, 'fertig ist kein Problem');
        onlyAllowed();
        """);

    [Fact]   // 4.8, 4.11: Aufgabe gelöscht → „Zur Aufgabe“ gesperrt mit Grund, der Titel bleibt der gespeicherte Name
    public void Zur_Aufgabe_gesperrt_bei_geloeschter_Aufgabe() => Check(Three + TasksRig + RunsRig + """
        setup({}, { taskId: 'weg', runId: 'r-x' });
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq([act('run-task').getAttribute('aria-disabled'), act('run-task').getAttribute('aria-description'), text(view(), 'wb-d__title')],
          ['true', 'Die Aufgabe gibt es nicht mehr.', 'Nachtbericht'], 'gesperrt mit Grund');
        act('run-task').fire('click', { detail: 1 });
        eq(byId('central-tab-tasks').getAttribute('aria-selected'), 'false', 'bleibt im Bereich „Sitzungen“');
        onlyAllowed();
        """);

    [Fact]
    public void Fehlerkasten_bei_Problem() => Check(Three + TasksRig + RunsRig + """
        setup({ state: 'error' }, { state: 'error' });
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq([one(view(), 'wb-callout').dataset.level, text(view(), 'wb-callout__text')],
          ['error', 'Der Lauf endete mit einem Fehler. Die Meldung steht im Bereich „Aufgaben“.'], 'Kasten bei Fehler');
        onlyAllowed();
        """);

    [Fact]   // 4.8: Kasten nur bei Fehler, Zeitlimit, Kostengrenze, Werkzeug abgelehnt – nicht bei „abgebrochen“
    public void Kein_Kasten_bei_abgebrochen() => Check(Three + TasksRig + RunsRig + """
        setup({ state: 'aborted' }, { state: 'aborted' });
        rowEl('r:' + PAST).fire('click', { detail: 1 });
        eq(byClass(view(), 'wb-callout').length, 0, 'kein Kasten bei abgebrochen');
        onlyAllowed();
        """);

    [Fact]   // 4.10: ein Projekt nur mit Läufen hat seine Seite mit dem Satz, darunter der Hinweis auf die Gruppe
    public void Projektseite_nur_mit_Laeufen_und_Fuss_der_Kurzform() => Check(Three + TasksRig + RunsRig + """
        setup();
        host('central-task-runs', { runs: [trun(PAST), trun(G(8), { folder: 'E:\\Gamma', runId: 'r-08' })], error: null });
        rowEl('p:e:\\gamma').fire('click', { detail: 1 });
        eq([view().dataset.view, text(view(), 'wb-d__title')], ['project', 'Gamma'], 'Projektseite');
        eq(text(view(), 'wb-empty-text'), 'In diesem Projekt gibt es nur Läufe von Aufgaben, keine eigenen Sitzungen.', 'Satz der leeren Tabelle');
        eq(hints(), ['Die Läufe stehen links in der Gruppe „Aufgaben“.'], 'Fuß unter der Kurzform');
        eq(last('central-select'), { type: 'central-select', scope: 'project', key: 'E:\\Gamma' }, 'der Host wählt das Projekt');
        onlyAllowed();
        """);

    [Fact]   // 4.10: Tabellen und Zahlen von Projektseite und „Alle Projekte“ rechnen ohne Läufe
    public void Tabelle_der_Projektseite_ohne_Laeufe() => Check(Three + TasksRig + RunsRig + """
        setup();
        eq(byClass(view(), 'wb-chip__text').map(n => n.textContent), ['2 Projekte', '2 Sitzungen insgesamt'], '„Alle Projekte“ zählt die Läufe nicht');
        rowEl(AK).fire('click', { detail: 1 });
        eq(walk(view(), n => n.dataset && n.dataset.goto).map(n => n.dataset.goto), ['s:' + WAIT], 'Tabelle ohne den Lauf');
        eq(hints(), ['Die Läufe stehen links in der Gruppe „Aufgaben“.'], 'das Projekt hat Läufe: Fuß');
        rowEl(BK).fire('click', { detail: 1 });
        eq(hints(), [], 'ein Projekt ohne Läufe: kein Fuß');
        onlyAllowed();
        """);

    [Fact]   // 4.11: Liste der Aufgabenläufe unlesbar → Hinweis unter der Liste mit „Erneut versuchen“ (central-refresh)
    public void Hinweis_unlesbar_Erneut_versuchen_schickt_central_refresh() => Check(Three + TasksRig + RunsRig + """
        setup();
        const note = () => byId('central-runs-note') ?? null;
        eq(note(), null, 'solange lesbar: kein Hinweis');
        host('central-task-runs', { runs: [trun(PAST)], error: 'unreadable' });
        eq([note().getAttribute('role'), note().textContent.includes('Die Liste der Aufgabenläufe ließ sich nicht lesen – Läufe fehlen gerade hier.'),
            byId('central-notes').hidden], ['status', true, false], 'Hinweis mit role status');
        eq(rowEl(TK) !== null, true, 'die zuletzt gelesenen Läufe bleiben');
        const retry = walk(note(), n => n.tagName === 'BUTTON')[0];
        eq(retry.textContent, 'Erneut versuchen', 'Textknopf');
        retry.fire('click', { detail: 1 });
        eq([count('central-refresh'), last('central-refresh')], [1, { type: 'central-refresh' }], 'central-refresh');
        host('central-task-runs', { runs: [trun(PAST)], error: null });
        eq(note(), null, 'wieder lesbar: der Hinweis geht');
        onlyAllowed();
        """);

    [Fact]   // eine Sitzung, die sich als Lauf herausstellt, zeigt die Seite des Laufs, auch wenn die Gruppe zu ist
    public void Wahl_eines_Laufs_ohne_gezeigte_Zeile_zeigt_die_Seite_und_haelt_den_Host() => Check(Three + TasksRig + RunsRig + """
        open();
        config();
        tstate([ttask('c0000001', { name: 'Nachtbericht', runs: [trunState('r-03')] })]);
        state(three(), { folders: [folder(ALPHA)] });
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        eq(last('central-select'), { type: 'central-select', scope: 'session', key: PAST }, 'als Sitzung gewählt');
        host('central-task-runs', { runs: [trun(PAST)], error: null });
        eq(rowEl('r:' + PAST), null, 'die Laufzeile steht nicht in der Liste (Gruppe zu)');
        eq([view().dataset.view, text(view(), 'wb-d__title')], ['run', 'Nachtbericht'], 'die Seite zeigt den Lauf, nicht „Alle Projekte“');
        eq(last('central-select'), { type: 'central-select', scope: 'session', key: PAST }, 'der Host bleibt bei der Sitzung des Laufs');
        // Der Bereich „Dateien“ findet den Ordner des Laufs (die Sitzung steht nicht in der Liste der Sitzungen).
        eq(byId('central-tab-files').getAttribute('aria-disabled'), null, 'Reiter „Dateien“ frei: der Ordner des Laufs gilt');
        onlyAllowed();
        """);

    [Fact]   // Klick auf einen Lauf bei gezeigtem Bereich „Aufgaben“ wählt den Lauf dort zusätzlich
    public void Klick_auf_Lauf_bei_gezeigtem_Bereich_Aufgaben_waehlt_dort_den_Lauf() => Check(Three + TasksRig + RunsRig + """
        setup();
        byId('central-tab-tasks').fire('click', { detail: 1 });
        eq(byId('central-tab-tasks').getAttribute('aria-selected'), 'true', 'Bereich „Aufgaben“ vorn');
        const n = count('task-detail');
        pointerClick(rowEl('r:' + PAST));
        eq([count('task-detail') > n, last('task-detail')], [true, { type: 'task-detail', taskId: 'c0000001', runId: 'r-03' }],
          'der Lauf ist dort gewählt');
        onlyAllowed();
        """);

    [Fact]   // buildDetailView: r:‹id› und s:‹id› zeigen für eine Kennung aus ctx.runs dieselbe Seite; ohne Lauf „Alle Projekte“
    public void buildDetailView_Seite_des_Laufs_aus_ctx_runs() => Check(Three + """
        const run = { sessionId: PAST, taskId: 't1', runId: 'r1', name: 'Nachtbericht', taskGone: false, folder: 'C:\\Projekte\\Alpha', started: iso(-60),
          ended: null, state: 'running', durationMs: null, costUsd: null, summary: null, live: null, open: 'notOpen',
          look: { word: 'läuft', icon: '\uE895', cls: 'wb-st--running', spin: true } };
        const ctx = { loaded: true, sessions: three(), folders: [], now: NOW, runs: [run] };
        const a = buildDetailView('r:' + PAST, ctx), b = buildDetailView('s:' + PAST, ctx);
        eq([a.kind, b.kind, a.key, a.title], ['run', 'run', 's:' + PAST, 'Nachtbericht'], 'beide Schlüssel');
        eq([a.callout.title, a.actions.primary.reason], ['Der Lauf arbeitet ohne Terminal.', 'Der Lauf ist noch nicht zu Ende.'], 'läuft: Kasten und Sperre');
        eq(buildDetailView('r:' + PAST, { ...ctx, runs: [] }).kind, 'all', 'ohne Lauf „Alle Projekte“ wie bisher');
        eq(buildDetailView('all', { loaded: true, sessions: [], folders: [], now: NOW, runs: [run] }).kind, 'all', 'nur Läufe: nicht „Willkommen“');
        """);
}
