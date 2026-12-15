// TasksPageOptionsTests.cs – Tests der Optionen von tasks-page.js für den Bereich „Aufgaben“ der Zentrale
// Zweck: Jede Option von createTasksPage einmal mit und einmal ohne (Theorie mit „mit“): Id-Tabelle (ohne Fußknöpfe),
//        Wurzel und Durchlass der Tasten, Sperre der Tasten, Alt+F4, Handschlag, Typ von „Im Gespräch fortsetzen“,
//        „gesehen“ von außen, Takt „läuft seit“, Umfang und Folge (prepare), erste Wahl, task-select von außen, Hinweise
//        über den Stapel des Aufrufers, eigene Ansicht (view) aus dem Modell, Handlungen (act) mit den Sperren von
//        taskActions, Halten der Anordnung und Strg+Eingabe nur in Liste und Detail.
//        Ohne Option gilt das Verhalten des Fensters „Aufgaben“; dessen eigene Tests (TasksPageTests) bleiben unverändert.
//        Schein-DOM und Aufbau wie TasksPageTests (AgentWindowDom.FakeDom + TasksPageTests.Setup).
//        refresh(true) zeichnet eine gehaltene Umsortierung sofort.
// Stand: 2026-12-13
namespace ClaudeCockpit.App.JsTests;

public sealed class TasksPageOptionsTests
{
    private const string More = """
        const C = '0000000c';
        const review = (f = {}) => ({ claudeChangedAt: iso(300), needsReview: true, active: false, nextRuns: [], ...f });
        const footButtons = () => [runNowButton, editButton, pauseButton, deleteButton, stopButton];
        const untouched = b => b.getAttribute('aria-disabled') === null && b.getAttribute('title') === null && b.childNodes.length === 0;
        const intervals = () => [...timers.values()].filter(t => t.repeat).length;
        const selKey = page => (page.selection() ? page.selection().key : null);
        const altF4 = target => press(target, 'F4', { altKey: true, keyCode: 115 });

        """;

    private static void Check(bool mit, string body) =>
        JsModule.Load("tasks-page.js", "tasks-format.js", "bridge.js", "texts/task-review.js")
            .Check(AgentWindowDom.FakeDom + TasksPageTests.Setup + More + "const MIT = " + (mit ? "true" : "false") + ";\n" + body);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ohne_Optionen_gleiche_Ids_Nachrichten_und_Handschlag(bool mit) => Check(mit, """
        eq(TASKS_PAGE_IDS, { new: 'tk-new', runner: 'tk-runner', runnerNote: 'tk-runner-note', warnings: 'tk-warnings', empty: 'tk-empty',
          listScroll: 'tk-list-scroll', tree: 'tk-tree', detail: 'tk-detail', form: 'tk-form', runNow: 'tk-run-now', edit: 'tk-edit',
          pause: 'tk-pause', delete: 'tk-delete', stop: 'tk-stop', confirm: 'tk-confirm', confirmTitle: 'tk-confirm-title',
          confirmText: 'tk-confirm-text', confirmYes: 'tk-confirm-yes', confirmNo: 'tk-confirm-no', banners: 'banners' }, 'Ids des Fensters');
        eq([Object.isFrozen(TASKS_PAGE_IDS), Object.isFrozen(TASKS_PAGE_TEXTS)], [true, true], 'unveränderlich');
        eq([TASKS_PAGE_TEXTS.noTask, TASKS_PAGE_TEXTS.create, TASKS_PAGE_TEXTS.taskGone, TASKS_PAGE_TEXTS.runRequested('X'), Object.hasOwn(TASKS_PAGE_TEXTS, 'reviewShow')],
           ['Erst links eine Aufgabe wählen.', 'Neue Aufgabe anlegen', 'Die Aufgabe gibt es nicht mehr.', 'Lauf von „X“ angefordert.',
            false], 'Texte des Fensters (Task 11A: reviewShow entfällt)');
        eq(TASKS_PAGE_TEXTS.reviewLock, taskReviewTexts.entry.lock, 'Sperrsatz = entry.lock');
        eq(TASKS_PAGE_TEXTS.selectionGone, null, 'ohne Hinweis, wenn die gewählte Aufgabe verschwindet (Fenster)');
        eq([typeof WINDOW_VIEW.head, typeof WINDOW_VIEW.row.create, typeof WINDOW_VIEW.row.update, typeof WINDOW_VIEW.detail, typeof WINDOW_VIEW.toolbar],
           ['function', 'function', 'function', 'function', 'function'], 'Zeichnen des Fensters');
        let started = 0;
        const defaults = { ids: TASKS_PAGE_IDS, texts: TASKS_PAGE_TEXTS, view: WINDOW_VIEW, keyRoot: null, passKey: () => false,
          keysEnabled: () => true, closeKey: true, seenWhen: null, ticking: () => true, handshake: true, listenSelect: true,
          continueType: 'task-continue', newFolder: () => '', notices: null, prepare: null, holdWhile: () => false, autoSelectFirst: true,
          runNowAreas: null, onOutside: null };
        const page = open(MIT ? { ...defaults, startBridge: () => started++ } : { startBridge: () => started++ });
        eq([types(), started], [['tasks-ready'], 1], 'Handschlag genau einmal');
        page.start();
        eq([types(), started], [['tasks-ready'], 1], 'start() nur einmal');
        eq(Object.keys(page).sort(), ['act', 'recheckSeen', 'refresh', 'select', 'selectRun', 'selection', 'start', 'state'], 'Rückgabe');
        eq(Object.keys(page.act).sort(), ['allow', 'continueRun', 'copyHint', 'create', 'edit', 'openFolder', 'remove', 'review', 'runNow', 'stop', 'toTask', 'togglePause'],
           'Handlungen');
        eq([page.state(), page.selection()], [null, null], 'vor dem Stand');
        stateMsg([task(A, 'A', [run(R1)]), task(B, 'B')]);
        eq(keys(), ['t:' + A, `r:${A}:${R1}`, 't:' + B], 'Zeilen in der Folge des Hosts');
        eq([page.selection(), page.state().tasks.length], [{ key: 't:' + A, kind: 'task', taskId: A, runId: null }, 2], 'erste Aufgabe gewählt');
        eq([runNowButton.getAttribute('title'), plainWords(pauseButton.textContent), text(detailEl, 'tk-dtitle'), runnerEl.textContent.startsWith('Ausführer: dieses Cockpit')],
           ['Einen Lauf jetzt einreihen (Strg+Enter)', 'Pausieren', 'A', true], 'Fuß, Detail und Kopf des Fensters');
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
        host('banner', { level: 'info', text: 'Vom Host', scope: null });
        eq([last('task-run-now'), banners.textContent.includes('Lauf von „A“ angefordert.'), banners.textContent.includes('Vom Host')],
           [{ type: 'task-run-now', taskId: A }, true, true], 'Strg+Enter und Hinweise');
        host('task-select', { taskId: A, runId: R1 });
        eq([selKey(page), last('task-detail')], [`r:${A}:${R1}`, { type: 'task-detail', taskId: A, runId: R1 }], 'Ziel eines Toasts');
        altF4(rowEl(`r:${A}:${R1}`));
        eq(last('command'), { type: 'command', name: 'close' }, 'Alt+F4');
        onlyAllowed();
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ids_ohne_Fussknoepfe_zeichnen_nichts_dorthin(bool mit) => Check(mit, """
        const ids = MIT ? { ...TASKS_PAGE_IDS, runNow: null, edit: null, pause: null, delete: null, stop: null } : TASKS_PAGE_IDS;
        const page = open({ ids });
        stateMsg([task(A, 'A', [run(R1, { state: 'running', ended: null })]), task(B, 'B', [], review())]);
        eq(footButtons().map(untouched), MIT ? [true, true, true, true, true] : [false, false, false, false, false], 'Fußknöpfe unberührt nur ohne Id');
        // Pre-flight K-9: Strg+Enter und Entf gehen nach taskActions, nicht nach den Knöpfen.
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
        eq(last('task-run-now'), { type: 'task-run-now', taskId: A }, 'Strg+Enter');
        press(rowEl('t:' + A), 'Delete');
        eq([confirmEl.hidden, confirmTitle.textContent], [false, 'Aufgabe „A“ löschen?'], 'Entf fragt');
        press(confirmNo, 'Escape');
        runNowButton.click();
        stopButton.click();
        pauseButton.click();
        eq([count('task-run-now'), count('task-stop'), count('task-set-active')], MIT ? [1, 0, 0] : [2, 1, 1], 'Knöpfe ohne Id sind nicht verdrahtet');
        eq(page.act.stop(), true, 'Stoppen über act');
        eq(last('task-stop'), { type: 'task-stop', taskId: A, runId: R1 }, 'mit dem laufenden Lauf');
        // „bitte prüfen“: weder Strg+Enter noch act.runNow startet.
        rowEl('t:' + B).click();
        const before = count('task-run-now');
        press(rowEl('t:' + B), 'Enter', { ctrlKey: true });
        eq([page.act.runNow(), count('task-run-now')], [false, before], 'bitte prüfen: kein Start');
        eq([page.act.edit(), page.act.remove(), confirmEl.hidden], [false, true, false], 'ohne Formular kein Bearbeiten; Löschen fragt');
        confirmYes.click();
        eq(last('task-delete'), { type: 'task-delete', taskId: B }, 'gelöscht erst nach der Rückfrage');
        onlyAllowed();
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void keyRoot_Tasten_nur_im_Bereich(bool mit) => Check(mit, """
        open(MIT ? { keyRoot: bodyEl } : {});
        stateMsg([task(A, 'A'), task(B, 'B')]);
        newButton.focus();
        const outside = press(newButton, 'Enter', { ctrlKey: true });
        eq([count('task-run-now'), outside.prevented], MIT ? [0, false] : [1, true], 'Strg+Enter im Kopf, außerhalb der Wurzel');
        const close = altF4(head);
        eq([count('command'), close.prevented], MIT ? [0, false] : [1, true], 'Alt+F4 außerhalb der Wurzel');
        rowEl('t:' + A).focus();
        press(rowEl('t:' + A), 'ArrowDown');
        eq(document.activeElement === rowEl('t:' + B), true, 'Pfeil in der Liste');
        press(rowEl('t:' + B), 'Enter', { ctrlKey: true });
        eq(last('task-run-now'), { type: 'task-run-now', taskId: B }, 'Strg+Enter in der Liste');
        press(rowEl('t:' + B), 'Delete');
        eq(confirmEl.hidden, false, 'Entf in der Liste');
        press(confirmNo, 'Escape');
        eq(confirmEl.hidden, true, 'Esc der Rückfrage gilt am Dokument');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void passKey_laesst_Strg_Tab_F6_Strg_F_F5_Alt_F4_durch(bool mit) => Check(mit, """
        const passed = [];
        const pass = ev => {
          const hit = (ev.key === 'Tab' && ev.ctrlKey) || ev.key === 'F6' || (ev.key === 'f' && ev.ctrlKey) || ev.key === 'F5'
            || (ev.key === 'F4' && ev.altKey);
          if (hit) passed.push(ev.key);
          return hit;
        };
        open(MIT ? { passKey: pass } : {});
        stateMsg([task(A, 'A')]);
        const row = rowEl('t:' + A);
        const evs = [press(row, 'Tab', { ctrlKey: true }), press(row, 'F6'), press(row, 'f', { ctrlKey: true }), press(row, 'F5'), altF4(row)];
        eq(evs.map(e => e.prevented), [false, false, false, false, !MIT], 'unberührt; ohne passKey wertet das Fenster nur Alt+F4');
        eq([count('command'), passed], MIT ? [0, ['Tab', 'F6', 'f', 'F5', 'F4']] : [1, []], 'durchgelassen');
        press(row, 'Delete');
        eq(confirmEl.hidden, false, 'übrige Tasten wie bisher');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void keysEnabled_false_wertet_nichts_aus(bool mit) => Check(mit, """
        let on = false;
        open(MIT ? { keysEnabled: () => on } : {});
        stateMsg([task(A, 'A', [run(R1)])]);
        const row = rowEl('t:' + A);
        const evs = [press(row, 'Enter', { ctrlKey: true }), press(row, 'ArrowDown'), altF4(row)];
        eq(evs.map(e => e.prevented), MIT ? [false, false, false] : [true, true, true], 'ausgewertet nur ohne Sperre');
        eq([count('task-run-now'), count('command')], MIT ? [0, 0] : [1, 1], 'gesendet nur ohne Sperre');
        eq(document.activeElement === rowEl(`r:${A}:${R1}`), !MIT, 'Pfeil wählt nur ohne Sperre');
        press(document.activeElement, 'Delete');
        eq(confirmEl.hidden, MIT, 'Entf fragt nur ohne Sperre');
        if (MIT) {
          on = true;
          press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
          eq(count('task-run-now'), 1, 'wieder frei');
        }
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void closeKey_false_kein_command_close(bool mit) => Check(mit, """
        open(MIT ? { closeKey: false } : {});
        stateMsg([task(A, 'A')]);
        const ev = altF4(rowEl('t:' + A));
        eq([count('command'), ev.prevented], MIT ? [0, false] : [1, true], 'Alt+F4');
        press(rowEl('t:' + A), 'Delete');
        const ev2 = altF4(confirmNo);
        eq([count('command'), ev2.prevented, confirmEl.hidden], MIT ? [0, false, false] : [2, true, false], 'auch bei offener Rückfrage');
        press(confirmNo, 'Escape');
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
        eq(count('task-run-now'), 1, 'übrige Tasten wie bisher');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void handshake_false_kein_tasks_ready(bool mit) => Check(mit, """
        let started = 0;
        const page = open(MIT ? { handshake: false, startBridge: () => started++ } : { startBridge: () => started++ });
        eq([count('tasks-ready'), started], MIT ? [0, 0] : [1, 1], 'Handschlag');
        stateMsg([task(A, 'A')]);
        eq([keys(), selKey(page)], [['t:' + A], 't:' + A], 'der Stand kommt trotzdem an');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void continueType_schickt_central_task_continue(bool mit) => Check(mit, """
        if (MIT) allowed.push('central-task-continue');
        const page = open(MIT ? { continueType: 'central-task-continue' } : {});
        stateMsg([task(A, 'A', [run(R1)])]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1);
        buttonIn(detailEl, 'Im Gespräch fortsetzen').click();
        const type = MIT ? 'central-task-continue' : 'task-continue';
        eq(sent().filter(m => /task-continue$/.test(m.type)), [{ type, taskId: A, runId: R1 }], 'Knopf im Detail');
        eq(page.act.continueRun(), true, 'act');
        eq([count(type), count(MIT ? 'task-continue' : 'central-task-continue')], [2, 0], 'nur der eine Typ');
        detailMsg(A, R1, { canContinue: false });
        eq([page.act.continueRun(), count(type)], [false, 2], 'ohne Sitzung nichts');
        onlyAllowed();
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void seenWhen_false_haelt_task_seen_zurueck_recheckSeen_schickt_es_einmal(bool mit) => Check(mit, """
        let seen = false;
        const allow = v => { if (MIT) seen = v; else document.hasFocus = () => v; };
        const page = open(MIT ? { seenWhen: () => seen } : {});
        allow(false);
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied', seen: false })])]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied' });
        eq(count('task-seen'), 0, 'zurückgehalten');
        page.recheckSeen();
        eq(count('task-seen'), 0, 'noch zurückgehalten');
        allow(true);
        page.recheckSeen();
        page.recheckSeen();
        for (const fn of win.listeners.focus ?? []) fn();
        eq(sent().filter(m => m.type === 'task-seen'), [{ type: 'task-seen', taskId: A, runId: R1 }], 'genau einmal');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ticking_false_zaehlt_nicht(bool mit) => Check(mit, """
        let tickOn = false;
        const page = open(MIT ? { ticking: () => tickOn } : {});
        const id = '20261021-100900';
        const running = run(id, { state: 'running', started: iso(540), ended: null, durationMs: null, costUsd: null, summary: null,
          lastTool: 'WebFetch', seen: false });
        stateMsg([task(A, 'A', [running])]);
        const line = () => text(rowEl(`r:${A}:${id}`), 'tk-text');
        eq([line(), intervals()], ['läuft seit 1:00 · WebFetch', MIT ? 0 : 1], 'beim Stand; Takt nur mit ticking');
        advance(5000);
        eq(line(), MIT ? 'läuft seit 1:00 · WebFetch' : 'läuft seit 1:05 · WebFetch', 'zählt nur mit ticking');
        if (MIT) {
          tickOn = true;
          page.refresh();
          eq([line(), intervals()], ['läuft seit 1:05 · WebFetch', 1], 'refresh frischt sofort auf und startet den Takt');
          advance(1000);
          eq(line(), 'läuft seit 1:06 · WebFetch', 'Takt');
          tickOn = false;
          advance(3000);
          eq([line(), intervals()], ['läuft seit 1:06 · WebFetch', 0], 'aus: der Takt endet');
        }
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void prepare_filtert_ordnet_und_Auswahl_ausserhalb_ist_leer(bool mit) => Check(mit, """
        let only = null;
        const prep = st => ({
          tasks: st.tasks.filter(t => only === null || only.includes(t.id)).slice().reverse(),
          open: t => t.runs.some(r => r.state === 'running'),
        });
        const page = open(MIT ? { prepare: prep } : {});
        stateMsg([task(A, 'A', [run(R1)]), task(B, 'B', [run(R2, { state: 'running', ended: null })]), task(C, 'C')]);
        eq(keys(), MIT ? ['t:' + C, 't:' + B, `r:${B}:${R2}`, 't:' + A] : ['t:' + A, `r:${A}:${R1}`, 't:' + B, `r:${B}:${R2}`, 't:' + C],
           'Umfang, Folge und Aufklappen');
        eq(selKey(page), MIT ? 't:' + C : 't:' + A, 'erste Zeile der Liste');
        // open() gilt beim ersten Zeichnen; danach bleibt der Zustand (die Liste springt nicht).
        stateMsg([task(A, 'A', [run(R1, { state: 'running', ended: null })]), task(B, 'B', [run(R2)]), task(C, 'C')]);
        eq([rowEl('t:' + A).getAttribute('aria-expanded'), rowEl('t:' + B).getAttribute('aria-expanded')], MIT ? ['false', 'true'] : ['true', 'true'],
           'Aufklappen gemerkt');
        rowEl('t:' + B).click();
        only = [A, C];
        page.refresh();
        eq(selKey(page), MIT ? null : 't:' + B, 'außerhalb des Umfangs: nichts gewählt');
        eq(keys(), MIT ? ['t:' + C, 't:' + A] : ['t:' + A, `r:${A}:${R1}`, 't:' + B, `r:${B}:${R2}`, 't:' + C], 'Umfang neu');
        eq(text(detailEl, 'tk-muted'), MIT ? 'Links eine Aufgabe oder einen Lauf wählen.' : null, 'Detail ohne Wahl');
        eq(page.select('t:' + B), !MIT, 'von außen nur, was die Liste zeigt');
        eq(page.select('t:' + A), true, 'von außen gewählt');
        // Ist die Aufgabe weg, gilt die Regel des Fensters: die nächste Zeile.
        stateMsg([task(B, 'B', [run(R2)]), task(C, 'C')]);
        eq(selKey(page), MIT ? 't:' + C : 't:' + B, 'Aufgabe weg: die nächste Zeile');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void autoSelectFirst_false_waehlt_nichts(bool mit) => Check(mit, """
        const page = open(MIT ? { autoSelectFirst: false } : {});
        stateMsg([task(A, 'A', [run(R1)])]);
        eq(selKey(page), MIT ? null : 't:' + A, 'Wahl');
        eq([rowEl('t:' + A).getAttribute('aria-selected'), rowEl('t:' + A).getAttribute('tabindex')], [MIT ? 'false' : 'true', '0'],
           'Tab-Halt auf der ersten Zeile');
        eq(document.activeElement === rowEl('t:' + A), !MIT, 'Fokus nur mit Wahl');
        eq(text(detailEl, 'tk-muted'), MIT ? 'Links eine Aufgabe oder einen Lauf wählen.' : null, 'Detail');
        stateMsg([task(A, 'A', [run(R1)])]);
        eq(selKey(page), MIT ? null : 't:' + A, 'auch beim nächsten Stand');
        eq([count('task-detail'), count('task-seen')], [0, 0], 'beim Hinsehen nichts gesendet');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void listenSelect_false_und_selectRun(bool mit) => Check(mit, """
        const page = open(MIT ? { listenSelect: false } : {});
        page.selectRun(A, R1);
        host('task-select', { taskId: B, runId: R2 });
        stateMsg([task(A, 'A', [run(R1)]), task(B, 'B', [run(R2)])]);
        eq(selKey(page), MIT ? `r:${A}:${R1}` : `r:${B}:${R2}`, 'vor dem Stand gemerkt; task-select nur ohne Option');
        eq(last('task-detail'), { type: 'task-detail', taskId: MIT ? A : B, runId: MIT ? R1 : R2 }, 'Detail sofort');
        page.selectRun(B, R2);
        eq(selKey(page), `r:${B}:${R2}`, 'selectRun wählt');
        host('task-select', { taskId: A, runId: R1 });
        eq(selKey(page), MIT ? `r:${B}:${R2}` : `r:${A}:${R1}`, 'task-select des Hosts');
        page.selectRun('0000000f', R1);
        eq(banners.textContent.includes('Die Aufgabe gibt es nicht mehr.'), true, 'fehlende Aufgabe: Hinweis');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void notices_statt_eigener_Hinweisleiste(bool mit) => Check(mit, """
        const got = [];
        const notices = { show: (level, text, scope) => got.push(['show', level, text]), notice: text => got.push(['notice', text]) };
        const page = open(MIT ? { notices } : {});
        stateMsg([task(A, 'A')]);
        host('banner', { level: 'warn', text: 'Vom Host', scope: null });
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
        page.selectRun('0000000f', R1);
        eq(banners.textContent.includes('Vom Host'), !MIT, 'banner des Hosts nur ohne notices (der Aufrufer zeigt ihn selbst)');
        eq([banners.textContent.includes('Lauf von „A“ angefordert.'), banners.textContent.includes('Die Aufgabe gibt es nicht mehr.')],
           [!MIT, !MIT], 'eigene Hinweise in der Leiste nur ohne notices');
        eq(got, MIT ? [['notice', 'Lauf von „A“ angefordert.'], ['notice', 'Die Aufgabe gibt es nicht mehr.']] : [], 'über notices');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void view_zeichnet_Zeilen_und_Detail_aus_dem_Modell(bool mit) => Check(mit, """
        const calls = { head: [], create: [], update: 0, detail: [], toolbar: [] };
        let seenCtx = null;
        let seenModel = null;
        const view = {
          head(st) { calls.head.push(st === null ? null : st.tasks.length); },
          row: {
            create(row) {
              calls.create.push(row.key);
              const li = document.createElement('li');
              li.setAttribute('role', 'treeitem');
              const label = document.createElement('span');
              li.append(label);
              return { li, label };
            },
            update(entry, row) { calls.update++; entry.label.textContent = row.kind + ':' + (row.run ? row.run.state : row.task.name); },
          },
          detail(model, ctx) {
            seenCtx = ctx;
            seenModel = model;
            calls.detail.push(model.kind);
            const p = document.createElement('p');
            p.textContent = model.kind + (model.task ? ':' + model.task.name : '') + (model.detail ? ':' + model.detail.runId : '');
            return [p];
          },
          toolbar(actions) { calls.toolbar.push(Object.keys(actions).sort().join(',')); },
        };
        open(MIT ? { view } : {});
        const waiting = run(R2, { runId: null, state: 'waiting', started: null, ended: null });
        stateMsg([task(A, 'A', [run(R1), waiting]), task(B, 'B')]);
        if (MIT) {
          eq(calls.create, ['t:' + A, `r:${A}:${R1}`, `w:${A}:0`, 't:' + B], 'je Zeile einmal angelegt');
          eq(keys(), calls.create, 'Zeilen der Ansicht in der Liste, data-key von der Seite');
          eq(byClass(tree, 'tk-item').length, 0, 'keine Zeilen des Fensters');
          eq([rowEl('t:' + A).getAttribute('aria-selected'), rowEl('t:' + A).getAttribute('tabindex')], ['true', '0'], 'Wahl und Tab-Halt setzt die Seite');
          eq([runnerEl.textContent, footButtons().map(untouched)], ['', [true, true, true, true, true]], 'Kopf und Fuß zeichnet die Ansicht');
          eq(calls.head, [null, 2], 'Kopf vor und mit dem Stand');
          eq(calls.toolbar[calls.toolbar.length - 1], 'allow,continue,create,edit,pause,remove,review,runNow,stop', 'Handlungen an den Fuß');
          eq(calls.detail, ['none', 'none', 'task'], 'Detail: ohne Stand, ohne Wahl, dann die erste Aufgabe');
          eq(Object.keys(seenModel).sort(), ['actions', 'detail', 'kind', 'run', 'state', 'task'], 'Modell');
          eq(Object.keys(seenModel.actions).sort(), ['allow', 'continue', 'create', 'edit', 'pause', 'remove', 'review', 'runNow', 'stop'], 'Handlungen im Modell');
          eq(['doc', 'now', 'act', 'markdown', 'setResultEl', 'notice', 'setLive', 'parts', 'texts', 'hasForm', 'hiddenUnseen', 'toggle', 'toggleAll']
            .filter(k => !(k in seenCtx)), [], 'ctx vollständig');
          const created = calls.create.length;
          const updates = calls.update;
          stateMsg([task(A, 'A2', [run(R1), waiting]), task(B, 'B')]);
          eq([calls.create.length, calls.update > updates, rowEl('t:' + A).textContent], [created, true, 'task:A2'], 'neuer Stand: kein Neubau, nur update');
          rowEl(`r:${A}:${R1}`).click();
          eq(detailEl.textContent, 'loading:A2', 'Lauf ohne Detail');
          detailMsg(A, R1);
          eq([detailEl.textContent, seenModel.run.runId], ['run:A2:' + R1, R1], 'Lauf mit Detail und seiner Zeile');
          rowEl(`w:${A}:0`).click();
          eq([detailEl.textContent, seenModel.run.state], ['waiting:A2', 'waiting'], 'wartender Lauf');
          host('task-select', { taskId: A, runId: '20200101-000000' });
          eq(detailEl.textContent, 'gone:A2', 'Lauf, den es nicht mehr gibt');
          eq(seenCtx.act.toTask(), true, 'act aus ctx');
          eq(detailEl.textContent, 'task:A2', 'zur Aufgabe');
        } else {
          eq(byClass(tree, 'tk-item').length, 4, 'Zeilen des Fensters');
          eq([text(detailEl, 'tk-dtitle'), runnerEl.textContent.startsWith('Ausführer: ')], ['A', true], 'Detail und Kopf des Fensters');
          eq(footButtons().map(untouched), [false, false, false, false, false], 'Fuß des Fensters');
        }
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void act_runNow_bei_bitte_pruefen_ohne_Nachricht(bool mit) => Check(mit, """
        // Mit: über act (die Zentrale); ohne: über den Knopf des Fensters – dieselbe Sperre.
        const page = open();
        stateMsg([task(A, 'A', [], review()), task(B, 'B')]);
        const go = () => (MIT ? page.act.runNow() : runNowButton.click());
        const first = go();
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
        eq([count('task-run-now'), banners.textContent.includes('angefordert')], [0, false], 'bitte prüfen: nichts gesendet, kein Hinweis');
        if (MIT) eq(first, false, 'act meldet: nichts getan');
        rowEl('t:' + B).click();
        const second = go();
        eq([last('task-run-now'), banners.textContent.includes('Lauf von „B“ angefordert.')], [{ type: 'task-run-now', taskId: B }, true],
           'ohne Vermerk wie bisher');
        if (MIT) eq(second, true, 'act meldet: gesendet');
        onlyAllowed();
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void act_togglePause_changedAt_nur_aus_dem_Detail_der_Aufgabe(bool mit) => Check(mit, """
        const calls = [];
        const page = open({ form: () => ({ open: request => { calls.push(request.mode); return true; }, isOpen: () => false }) });
        const shown = '2026-10-21T12:05:12+02:00';
        stateMsg([task(A, 'A', [run(R1)], review({ claudeChangedAt: shown }))]);
        const go = () => (MIT ? page.act.togglePause() : pauseButton.click());
        // Task 11A (D3 umgekehrt): pausiert + Vermerk öffnet den Prüf-Dialog (aus Aufgabe wie aus Lauf), task-set-active geht nicht.
        go();
        eq([count('task-set-active'), calls], [0, ['review']], 'pausiert + Vermerk: Dialog statt task-set-active');
        rowEl(`r:${A}:${R1}`).click();
        go();
        eq([count('task-set-active'), selKey(page), calls], [0, `r:${A}:${R1}`, ['review', 'review']], 'aus einem Lauf: Dialog, die Wahl bleibt');
        // aktiv + Vermerk: „Pausieren“ hält sofort an; der Stand nur aus dem Detail der Aufgabe (R-F10)
        stateMsg([task(A, 'A', [run(R1)], review({ claudeChangedAt: shown, active: true }))]);
        go();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: false }, 'aktiv + Vermerk aus einem Lauf: Pausieren ohne Stand');
        rowEl('t:' + A).click();
        go();
        eq([last('task-set-active'), calls.length], [{ type: 'task-set-active', taskId: A, active: false, changedAt: shown }, 2], 'aus der Aufgabe: mit Stand, kein Dialog');
        stateMsg([task(A, 'A', [run(R1)], { claudeChangedAt: shown, active: false, nextRuns: [] })]);
        rowEl(`r:${A}:${R1}`).click();
        go();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: true }, 'von Claude, Lauf gewählt: ohne Stand (R-F10)');
        onlyAllowed();
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void holdWhile_haelt_die_Anordnung(bool mit) => Check(mit, """
        let hold = false;
        const page = open(MIT ? { holdWhile: () => hold } : {});
        stateMsg([task(A, 'A'), task(B, 'B')]);
        hold = true;
        stateMsg([task(B, 'B'), task(A, 'A')]);
        eq(keys(), MIT ? ['t:' + A, 't:' + B] : ['t:' + B, 't:' + A], 'reine Umsortierung wartet');
        stateMsg([task(B, 'B'), task(A, 'A'), task(C, 'C')]);
        eq(keys(), ['t:' + B, 't:' + A, 't:' + C], 'Neues gilt sofort');
        stateMsg([task(C, 'C'), task(B, 'B'), task(A, 'A')]);
        scroller.fire('pointerenter', { bubbles: false });
        scroller.fire('pointerleave', { bubbles: false });
        eq(keys(), MIT ? ['t:' + B, 't:' + A, 't:' + C] : ['t:' + C, 't:' + B, 't:' + A], 'die Maus verlässt die Liste: holdWhile hält weiter');
        hold = false;
        page.refresh();
        eq(keys(), ['t:' + C, 't:' + B, 't:' + A], 'refresh danach: neue Folge');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void refresh_true_zeichnet_eine_gehaltene_Umsortierung_sofort(bool mit) => Check(mit, """
        // Teil 7b, Task 7, Fix-Runde 2 (Ruling R7-4): Nach einem Wechsel von Umfang, Filter oder Suche durch den Owner zeichnet die
        // Zentrale mit refresh(true) sofort neu (wie drawList(force) im Fenster); refresh() ohne Angabe hält wie bisher.
        let hold = false;
        const page = open({ holdWhile: () => hold });
        stateMsg([task(A, 'A'), task(B, 'B')]);
        hold = true;
        stateMsg([task(B, 'B'), task(A, 'A')]);
        eq(keys(), ['t:' + A, 't:' + B], 'reine Umsortierung wartet');
        if (MIT) page.refresh(true);
        else page.refresh();
        eq(keys(), MIT ? ['t:' + B, 't:' + A] : ['t:' + A, 't:' + B], 'refresh(true) sofort, refresh() wartet weiter');
        hold = false;
        page.refresh();
        eq(keys(), ['t:' + B, 't:' + A], 'danach frei: die neue Folge');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void runNowAreas_Strg_Eingabe_nur_in_Liste_und_Detail(bool mit) => Check(mit, """
        // Pre-flight K-8: Gestaltungsnachtrag 8 erlaubt Strg+Eingabe in der Zentrale nur in Liste und Detail.
        open(MIT ? { runNowAreas: ['tree', 'detail'] } : {});
        stateMsg([task(A, 'A')]);
        newButton.focus();
        const outside = press(newButton, 'Enter', { ctrlKey: true });
        const held = press(newButton, 'Enter', { ctrlKey: true, repeat: true });
        eq([count('task-run-now'), outside.prevented, held.prevented], MIT ? [0, false, false] : [1, true, true], 'außerhalb von Liste und Detail');
        rowEl('t:' + A).focus();
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
        detailEl.focus();
        press(detailEl, 'Enter', { ctrlKey: true });
        eq(count('task-run-now'), MIT ? 2 : 3, 'in Liste und Detail');
        noLogs();
        """);


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void selectionGone_Hinweis_nur_wenn_ein_anderer_die_Aufgabe_entfernt(bool mit) => Check(mit, """
        // Review W-1, Nachtrag 4.11: „gewählte Aufgabe verschwindet → Hinweis, Auswahl auf die nächste Zeile“ – nur mit der Option.
        const GONE = 'Die Aufgabe gibt es nicht mehr.';
        const notes = () => banners.textContent.split(GONE).length - 1;
        const page = open(MIT ? { texts: { selectionGone: GONE } } : {});
        stateMsg([task(A, 'A'), task(B, 'B'), task(C, 'C')]);
        rowEl('t:' + B).click();
        stateMsg([task(A, 'A'), task(C, 'C')]); // B ist anderswo gelöscht worden
        eq([selKey(page), notes()], ['t:' + C, MIT ? 1 : 0], 'nächste Zeile; Hinweis nur mit Option');
        // Eigenes Löschen über die Rückfrage: kein Hinweis – auch nicht, wenn die Zeile vor dem neuen Stand noch einmal gewählt wird.
        press(rowEl('t:' + C), 'Delete');
        confirmYes.click();
        eq(selKey(page), 't:' + A, 'nach dem Löschen die vorige Aufgabe');
        rowEl('t:' + C).click();
        stateMsg([task(A, 'A')]);
        eq([selKey(page), notes()], ['t:' + A, MIT ? 1 : 0], 'eigenes Löschen: kein weiterer Hinweis');
        onlyAllowed();
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void onOutside_meldet_eine_gespeicherte_Aufgabe_ausserhalb_der_Liste(bool mit) => Check(mit, """
        // Review K-6, Nachtrag 4.2 („keine Aufgabe verschwindet still“): der Aufrufer erfährt es und stellt den Umfang.
        const outside = [];
        let only = [A];
        let formApi = null;
        const page = open({ prepare: st => ({ tasks: st.tasks.filter(t => only.includes(t.id)), open: () => true }),
          form: api => { formApi = api; return { open: () => {}, isOpen: () => false }; },
          ...(MIT ? { onOutside: (taskId, why) => outside.push([taskId, why]) } : {}) });
        stateMsg([task(A, 'A')]);
        formApi.selectTask(B); // gespeichert; der Stand mit B kommt erst
        stateMsg([task(A, 'A'), task(B, 'B')]);
        eq([outside, selKey(page)], [MIT ? [[B, 'saved']] : [], 't:' + A], 'außerhalb gemeldet, die Wahl bleibt');
        formApi.selectTask(B); // schon im Stand
        page.selectRun(B, R1);
        eq(outside, MIT ? [[B, 'saved'], [B, 'saved'], [B, 'select']] : [], 'sofort gemeldet; auch selectRun');
        only = [A, B];
        page.refresh();
        formApi.selectTask(B);
        eq([selKey(page), outside.length], ['t:' + B, MIT ? 3 : 0], 'im Umfang: gewählt, nichts gemeldet');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void detailKey_baut_das_Detail_neu(bool mit) => Check(mit, """
        let key = 'alle';
        let builds = 0;
        const view = { ...WINDOW_VIEW, detail(model, ctx) { builds++; return WINDOW_VIEW.detail(model, ctx); },
          ...(MIT ? { detailKey: () => key } : {}) };
        const page = open({ view });
        stateMsg([task(A, 'A')]);
        const before = builds;
        page.refresh();
        eq(builds, before, 'gleicher Schlüssel: kein Neubau');
        key = 'projekt';
        page.refresh();
        eq(builds, MIT ? before + 1 : before, 'neuer Schlüssel baut neu (Umfang der Zentrale)');
        eq(text(detailEl, 'tk-dtitle'), 'A', 'dasselbe Detail');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void focusStandIn_eigener_Satz_sonst_das_Detail(bool mit) => Check(mit, """
        const view = { ...WINDOW_VIEW, focusStandIn: MIT ? '.mein-satz' : undefined,
          detail(model, ctx) {
            if (model.kind !== 'task') return WINDOW_VIEW.detail(model, ctx);
            if (model.task.needsReview !== true) {
              const button = document.createElement('button');
              button.textContent = 'Erlauben';
              return [button];
            }
            const p = document.createElement('p');
            p.className = 'mein-satz';
            p.setAttribute('tabindex', '-1');
            p.textContent = 'Erst prüfen';
            return [p];
          } };
        open({ view });
        stateMsg([task(A, 'A')]);
        buttonIn(detailEl, 'Erlauben').focus();
        stateMsg([task(A, 'A', [], review())]);
        eq([document.activeElement === one(detailEl, 'mein-satz'), document.activeElement === detailEl], [MIT, !MIT],
           'weicht der Knopf mit dem Fokus: der eigene Satz, ohne focusStandIn das Detail – nie body');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ctx_toggle_klappt_ohne_zu_waehlen(bool mit) => Check(mit, """
        // Nachtrag 8 „Klick auf den Pfeil klappt nur“: die Ansicht nimmt den Klick selbst und ruft ctx.toggle bzw. ctx.toggleAll.
        let seenCtx = null;
        const view = { ...WINDOW_VIEW, row: { update: WINDOW_VIEW.row.update, create(row, ctx) {
          seenCtx = ctx;
          const entry = WINDOW_VIEW.row.create(row, ctx);
          if (MIT && row.kind === 'task') entry.parts.twisty.addEventListener('click', ev => { ev.stopPropagation(); ctx.toggle(row.taskId); });
          return entry;
        } } };
        const page = open({ view });
        const ids = ['20261021-090000', '20261021-080000', '20261021-070000', '20261021-060000', '20261021-050000'];
        stateMsg([task(A, 'A', ids.map(id => run(id))), task(B, 'B')]);
        rowEl('t:' + B).click();
        one(rowEl('t:' + A), 'tk-twisty').click();
        eq([rowEl('t:' + A).getAttribute('aria-expanded'), selKey(page)], ['false', MIT ? 't:' + B : 't:' + A], 'zugeklappt; gewählt nur ohne eigenen Klick');
        one(rowEl('t:' + A), 'tk-twisty').click();
        if (MIT) seenCtx.toggleAll(A);
        else rowEl('m:' + A).click();
        eq([keys().filter(k => k.startsWith('r:')).length, text(rowEl('m:' + A), 'tk-more')], [5, 'Weniger Läufe zeigen'], 'alle Läufe');
        eq(selKey(page), MIT ? 't:' + B : 't:' + A, 'toggleAll wählt nicht');
        noLogs();
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void texts_der_Seite_ersetzen_den_Wortlaut(bool mit) => Check(mit, """
        const fake = () => ({ parse: () => [{ type: 'paragraph_open', nesting: 1, level: 0 },
          { type: 'inline', nesting: 0, children: [{ type: 'link_open', nesting: 1, attrs: [['href', 'docs/a.md']] },
            { type: 'text', nesting: 0, content: 'Datei' }, { type: 'link_close', nesting: -1 }] }, { type: 'paragraph_close', nesting: -1 }] });
        const own = { runNow: 'Eigener Start', reviewLock: 'Eigener Grund', fileLink: 'Eigener Link-Hinweis',
          runRequested: 'Lauf angefordert (als Text)', taskGone: 'Eigener Satz: weg' };
        const page = open({ markdownit: fake, ...(MIT ? { texts: own } : {}) });
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })]), task(B, 'B', [run(R2, { state: 'toolDenied' })], review())]);
        eq(runNowButton.getAttribute('title'), MIT ? 'Eigener Start' : 'Einen Lauf jetzt einreihen (Strg+Enter)', 'Titel aus taskActions');
        page.act.runNow();
        eq(banners.textContent.includes(MIT ? 'Lauf angefordert (als Text)' : 'Lauf von „A“ angefordert.'), true, 'runRequested auch als Text');
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', resultText: '[Datei](docs/a.md)' });
        walk(detailEl, n => n.tagName === 'A')[0].click();
        eq(banners.textContent.includes(MIT ? 'Eigener Link-Hinweis' : 'Datei-Links aus dem Ergebnis öffnet dieses Fenster nicht'), true, 'fileLink');
        rowEl(`r:${B}:${R2}`).click();
        detailMsg(B, R2, { state: 'toolDenied', denials: [{ tool: 'WebFetch', detail: null, suggestion: 'WebFetch' }] });
        eq(text(detailEl, 'tk-review-lock'), MIT ? 'Eigener Grund' : taskReviewTexts.entry.lock, 'Satz im Detail');
        page.selectRun('0000000f', R1);
        eq(banners.textContent.includes(MIT ? 'Eigener Satz: weg' : 'Die Aufgabe gibt es nicht mehr.'), true, 'taskGone');
        eq([count('open-link'), count('open-file')], [0, 0], 'Datei-Link öffnet nichts');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void select_von_aussen_klappt_auf_und_waehlt() => Check(true, """
        const page = open();
        const ids = ['20261021-090000', '20261021-080000', '20261021-070000', '20261021-060000', '20261021-050000'];
        stateMsg([task(A, 'A', ids.map(id => run(id))), task(B, 'B')]);
        rowEl('t:' + A).focus();
        press(rowEl('t:' + A), 'ArrowLeft');
        eq(keys(), ['t:' + A, 't:' + B], 'zugeklappt');
        eq(page.select(`r:${A}:${ids[4]}`, { expand: true }), true, 'gewählt');
        eq([keys().includes(`r:${A}:${ids[4]}`), selKey(page), last('task-detail')],
           [true, `r:${A}:${ids[4]}`, { type: 'task-detail', taskId: A, runId: ids[4] }], 'aufgeklappt bis zum Lauf, Detail sofort');
        eq(document.activeElement === rowEl(`r:${A}:${ids[4]}`), false, 'ohne focus kein Fokuswechsel');
        page.select('t:' + B, { focus: true });
        eq(document.activeElement === rowEl('t:' + B), true, 'mit focus in der Zeile');
        eq([page.select('x:1'), page.select('t:0000000f')], [false, false], 'unbekannt');
        noLogs();
        """);

    [Fact]
    public void act_Wege_wie_die_Knoepfe_des_Fensters() => Check(true, """
        const calls = [];
        const page = open({ form: () => ({ open: request => calls.push([request.mode, request.task ? request.task.id : null,
            request.detail ? request.detail.runId : null, request.folder ?? null]), isOpen: () => false }), newFolder: () => 'C:\\Projekt' });
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })])]);
        eq([page.act.create(), page.act.edit()], [true, true], 'Neu und Bearbeiten');
        newButton.click();
        eq(page.act.openFolder(), true, 'Ordner');
        eq(last('task-open-folder'), { type: 'task-open-folder', taskId: A }, 'nur mit Kennung');
        eq([page.act.allow(), page.act.continueRun(), page.act.toTask()], [false, false, false], 'ohne gewählten Lauf nichts');
        rowEl(`r:${A}:${R1}`).click();
        eq(page.act.allow(), false, 'ohne Detail nichts');
        detailMsg(A, R1, { state: 'toolDenied', denials: [] });
        eq(page.act.allow(), false, 'ohne Ablehnungen nichts');
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebSearch', detail: null, suggestion: 'WebSearch' }] });
        eq([page.act.allow(), page.act.openFolder(), page.act.toTask(), selKey(page)], [true, true, true, 't:' + A], 'Erlauben, Ordner, zur Aufgabe');
        eq(calls, [['new', null, null, 'C:\\Projekt'], ['edit', A, null, null], ['new', null, null, 'C:\\Projekt'], ['allow', A, R1, null]],
           'Anfragen ans Formular (Ordner für „Neu“ aus newFolder)');
        eq(count('task-open-folder'), 2, 'Ordner zweimal');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Ohne_Rueckfrage_Formularplatz_und_Hinweisleiste_tut_nichts() => Check(true, """
        const page = open({ ids: { ...TASKS_PAGE_IDS, confirm: null, form: null, new: null, banners: null },
          form: () => ({ open: () => { throw new Error('nie'); }, isOpen: () => false }) });
        stateMsg([task(A, 'A')]);
        press(rowEl('t:' + A), 'Delete');
        eq([page.act.remove(), page.act.create(), page.act.edit(), count('task-delete'), confirmEl.hidden], [false, false, false, 0, true],
           'ohne Rückfrage kein Löschen, ohne Platz kein Formular');
        eq(page.act.runNow(), true, 'Jetzt starten ohne Hinweisleiste');
        eq([last('task-run-now'), banners.textContent], [{ type: 'task-run-now', taskId: A }, ''], 'Hinweis ohne Ziel verworfen');
        detailEl.focus();
        press(detailEl, 'Escape');
        eq(document.activeElement === rowEl('t:' + A), true, 'Esc im Detail zurück in die Liste');
        noLogs();
        """);
}
