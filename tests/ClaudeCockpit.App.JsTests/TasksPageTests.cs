// TasksPageTests.cs – Tests für tasks-page.js
// Zweck: prüft die Seite ohne Fenster im Schein-DOM (AgentWindowDom): Handschlag und Farbschema, Liste mit Zeilen, Punkten
//        und Tab-Halt, Detail der Aufgabe, Wahl eines Laufs (task-detail nach der Pause bzw. sofort, veraltete Antworten
//        verworfen, Ergebnis ohne markdown-it als Text, Ablehnungen mit Vorschlag, MCP-Server, task-seen genau einmal und
//        nur für beendete Läufe), „läuft seit“ im Takt und neues Detail nach dem Ende, die Folge der Zeilen bleibt, solange
//        die Maus über der Liste ist, Löschen nur nach der eigenen Rückfrage, Strg+Enter, Pausieren und Fortsetzen, die
//        Hinweise ohne Ausführer, Alt+F4, das Ziel eines Toasts (task-select) mit Aufklappen und die Pfeiltasten, der
//        Einstiegspunkt des Formulars – und dass die Seite nur Nachrichten der festen Liste sendet
//        (TasksWindowMessages) und nichts ins Protokoll schreibt.
//        Schein-Bridge wie ArchivePageTests: createBridge mit Rekorder, Host-Nachrichten über bridge.receive(JSON).
//        Vermerke „von Claude“ und „⚠ bitte prüfen“ in Liste und Kopf, der
//        Auftrag als Text, bei „bitte prüfen“ „Jetzt starten“ gesperrt und kein „Erlauben …“, „▶ Fortsetzen“ mit dem gezeigten
//        Stand und ohne Vermerk alles wie bisher. Die Aufgaben der Fixture tragen die Felder des
//        Hosts (claudeChangedAt null, needsReview false).
//        „Meldung von Claude“ (claudeError, Anfang von stderr.log) als Text in <pre>.
//        Pausieren schickt den gezeigten Stand wie Fortsetzen; weicht „Erlauben …“ dem
//        Grund, bekommt der Satz den Fokus. changedAt geht nur mit, wenn das Detail die Aufgabe zeigt, nicht einen
//        Lauf (Test Fortsetzen_schickt_den_gezeigten_Stand).
// Stand: 2026-12-18
namespace ClaudeCockpit.App.JsTests;

public sealed partial class TasksPageTests
{
    internal const string Setup = """
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const sent = () => posted.map(j => JSON.parse(j));
        const types = () => sent().map(m => m.type);
        const last = type => sent().filter(m => m.type === type).slice(-1)[0] ?? null;
        const count = type => sent().filter(m => m.type === type).length;
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ type, ...fields }));

        // Seite wie tasks.html
        const app = node('div', 'app', 'tk-app');
        const head = node('header', 'tk-head', 'tk-head');
        const newButton = node('button', 'tk-new', 'button');
        const runnerEl = node('p', 'tk-runner', 'tk-runner');
        head.append(newButton, runnerEl);
        const noteEl = node('p', 'tk-runner-note', 'tk-hint'); noteEl.hidden = true;
        const banners = node('div', 'banners', 'banner-stack');
        const bodyEl = node('div', null, 'tk-body');
        const left = node('section', 'tk-left', 'tk-left');
        const warningsEl = node('p', 'tk-warnings', 'tk-warnings'); warningsEl.hidden = true;
        const emptyEl = node('p', 'tk-empty', 'tk-empty'); emptyEl.hidden = true;
        const scroller = node('div', 'tk-list-scroll', 'tk-list-scroll');
        const tree = node('ul', 'tk-tree', 'tk-tree');
        scroller.append(tree);
        left.append(warningsEl, emptyEl, scroller);
        const detailEl = node('section', 'tk-detail', 'tk-detail');
        bodyEl.append(left, detailEl);
        const foot = node('footer', 'tk-foot', 'tk-foot');
        const runNowButton = node('button', 'tk-run-now', 'button');
        const editButton = node('button', 'tk-edit', 'button');
        const pauseButton = node('button', 'tk-pause', 'button');
        const deleteButton = node('button', 'tk-delete', 'button');
        const stopButton = node('button', 'tk-stop', 'button');
        foot.append(runNowButton, editButton, pauseButton, deleteButton, stopButton);
        const formEl = node('div', 'tk-form', 'tk-form'); formEl.hidden = true;
        const confirmEl = node('div', 'tk-confirm', 'tk-confirm'); confirmEl.hidden = true;
        const confirmTitle = node('h2', 'tk-confirm-title');
        const confirmText = node('p', 'tk-confirm-text');
        const confirmYes = node('button', 'tk-confirm-yes', 'button');
        const confirmNo = node('button', 'tk-confirm-no', 'button');
        confirmEl.append(confirmTitle, confirmText, confirmYes, confirmNo);
        app.append(head, noteEl, banners, bodyEl, foot, formEl, confirmEl);
        document.body.append(app);

        const themes = [];
        const win = { listeners: {}, addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); } };
        const open = (extra = {}) => {
          const page = createTasksPage({ bridge, byId: id => document.getElementById(id), doc: document, win, startBridge: () => {},
            setTheme: t => themes.push(t), ...extra });
          page.start();
          return page;
        };
        const press = (target, key, f = {}) => target.fire('keydown', { type: 'keydown', key, repeat: false, ctrlKey: false, altKey: false,
          shiftKey: false, metaKey: false, isComposing: false, keyCode: 0, ...f });
        const rowEl = key => walk(tree, n => n.dataset && n.dataset.key === key)[0] ?? null;
        const keys = () => tree.childNodes.map(n => n.dataset.key);
        const buttonIn = (root, label) => walk(root, n => n.tagName === 'BUTTON' && plainWords(n.textContent) === label)[0] ?? null;
        const glyphOf = n => walk(n, x => x.className.split(' ').includes('wb-icon'))[0] ?? null;
        const glyphs = n => walk(n, x => x.className.split(' ').includes('wb-icon'));

        // Daten wie vom Host (tasks-state, task-run-detail); Uhr der Tests 10:10 UTC, Zeiten als ISO-Text.
        const iso = s => new Date(BASE + s * 1000).toISOString().replace('.000Z', 'Z');
        const run = (runId, f = {}) => ({ runId, scheduled: null, started: iso(0), ended: iso(60), state: 'done', summary: 'Kurz ' + runId,
          costUsd: 0.21, durationMs: 60000, catchUp: false, manual: false, seen: true, lastTool: null, detail: null, ...f });
        const task = (id, name, runs = [], f = {}) => ({ id, name, prompt: 'Prüfe die Lage.', folder: 'C:\\p', schedule: { kind: 'daily' },
          model: null, effort: null, approval: 'inherit', allowedTools: [], maxBudgetUsd: null, maxMinutes: 30, toastOnDone: false,
          active: true, describe: 'täglich um 15:00', nextRuns: [iso(3600)], inheritedMode: 'bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“',
          missed: 0, missedNote: null, claudeChangedAt: null, needsReview: false, runs, ...f });
        const stateMsg = (tasks, f = {}) => host('tasks-state', { runner: 'self', nextRun: iso(3600), tasks, warnings: [], ...f });
        const detailMsg = (taskId, runId, f = {}) => host('task-run-detail', { taskId, runId, state: 'done', scheduled: null, started: iso(0),
          ended: iso(60), catchUp: false, manual: false, summary: 'x', costUsd: 0.21, durationMs: 60000, lastTool: null, detail: null,
          resultText: '## Ergebnis\nAlles gut.', errorText: null, denials: [], mcpServers: [], model: 'claude-x', permissionMode: 'default',
          canContinue: true, ...f });
        const A = '0000000a', B = '0000000b';
        const R1 = '20261021-090000', R2 = '20261021-050000';
        const allowed = ['tasks-ready', 'task-run-now', 'task-stop', 'task-set-active', 'task-delete', 'task-save', 'task-preview', 'task-allow',
          'task-seen', 'task-detail', 'task-continue', 'task-open-folder', 'open-link', 'log', 'command', 'clipboard-write',
          'task-review', // Aufgaben-Freigaben, Task 10: Prüf-Dialog (TasksWindowMessages.Accepts)
          'task-rule-check']; // Aufgaben-Freigaben, Task 12B: Regelhinweise im Dialog „Erlauben“ (TasksWindowMessages.Accepts)
        const onlyAllowed = () => eq(sent().filter(m => !allowed.includes(m.type) || (m.type === 'command' && m.name !== 'close')).map(m => m.type), [],
          'nur Nachrichten der festen Liste (TasksWindowMessages)');
        const noLogs = () => eq(sent().filter(m => m.type === 'log').map(m => m.text), [], 'nichts im Protokoll');

        """;

    private static void Check(string body) =>
        JsModule.Load("tasks-page.js", "tasks-format.js", "icons.js", "bridge.js", "texts/task-review.js", "texts/task-rules.js").Check(AgentWindowDom.FakeDom + Setup + body);

    // mit dem echten Formular.
    private static void CheckWithForm(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-page.js", "tasks-format.js", "task-form.js", "icons.js", "bridge.js",
            "texts/task-review.js", "texts/task-rules.js", "task-review-model.js").Check(AgentWindowDom.FakeDom + Setup + body);

    [Fact]
    public void Handschlag_Liste_und_Detail_der_Aufgabe() => Check("""
        open();
        eq(types(), ['tasks-ready'], 'genau einmal tasks-ready');
        eq(detailEl.textContent, 'Lade die Aufgaben …', 'vor dem Stand');
        host('config', { terminal: { theme: 'light' } });
        eq(themes, ['light'], 'Farbschema aus config');
        stateMsg([task(A, 'Sicherheits-Recherche', [run(R1), run(R2, { state: 'toolDenied', seen: false })]), task(B, 'Outlook prüfen')]);
        eq(keys(), ['t:' + A, `r:${A}:${R1}`, `r:${A}:${R2}`, 't:' + B], 'Zeilen in der Folge des Hosts');
        eq(runnerEl.textContent.startsWith('Ausführer: dieses Cockpit · nächster Lauf '), true, 'Ausführer');
        eq(noteEl.hidden, true, 'mit Ausführer kein Hinweis');
        eq([rowEl('t:' + A).getAttribute('aria-selected'), rowEl('t:' + A).getAttribute('tabindex'), rowEl('t:' + B).getAttribute('tabindex')],
           ['true', '0', '-1'], 'erste Aufgabe gewählt, ein Tab-Halt');
        eq(document.activeElement === rowEl('t:' + A), true, 'Fokus in der Liste');
        eq([rowEl('t:' + A).getAttribute('aria-expanded'), rowEl('t:' + B).getAttribute('aria-expanded')], ['true', null], 'Aufklappen');
        eq(text(rowEl(`r:${A}:${R2}`), 'tk-text'), `Werkzeug abgelehnt · Kurz ${R2}`, 'Laufzeile mit Zustand als Text');
        eq(one(rowEl(`r:${A}:${R2}`), 'tk-row').dataset.tone, 'warn', 'Farbe des Zustands');
        eq([one(rowEl(`r:${A}:${R2}`), 'tk-dot').hidden, one(rowEl(`r:${A}:${R1}`), 'tk-dot').hidden], [false, true], 'Punkt nur am ungesehenen');
        eq(text(detailEl, 'tk-dtitle'), 'Sicherheits-Recherche', 'Detail der Aufgabe');
        eq(text(detailEl, 'tk-prompt'), 'Prüfe die Lage.', 'Auftrag als Text');
        eq(walk(detailEl, n => n.tagName === 'DD').map(n => n.textContent).includes('Wie deine Sitzungen – bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“'),
           true, 'Freigabe mit geerbtem Modus');
        eq([runNowButton.getAttribute('aria-disabled'), stopButton.getAttribute('aria-disabled'), editButton.getAttribute('aria-disabled'),
            newButton.getAttribute('aria-disabled')], [null, 'true', 'true', 'true'], 'Knöpfe: ohne Lauf kein Stoppen, ohne Formular kein Ändern');
        eq(stopButton.getAttribute('title'), 'Kein Lauf dieser Aufgabe läuft.', 'Grund am gesperrten Knopf');
        buttonIn(detailEl, 'Ordner').click();
        eq(last('task-open-folder'), { type: 'task-open-folder', taskId: A }, 'Ordner nur mit Kennung');
        stateMsg([], { warnings: ['Eintrag 2 übergangen: Takt ungültig'] });
        eq([emptyEl.hidden, warningsEl.hidden, plainWords(warningsEl.textContent)], [false, false, 'Aufgaben-Datei: Eintrag 2 übergangen: Takt ungültig'],
           'Leersatz und Warnungen');
        eq(glyphOf(warningsEl).textContent, ICONS.warn, 'Warnung mit Symbol');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Lauf_waehlen_Detail_und_gesehen_genau_einmal() => Check("""
        open();
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied', seen: false }), run(R2)])]);
        press(rowEl('t:' + A), 'ArrowDown');
        eq(document.activeElement === rowEl(`r:${A}:${R1}`), true, 'Pfeil wählt den Lauf');
        eq(count('task-detail'), 0, 'nicht sofort (gehaltener Pfeil schickt nicht je Zeile)');
        advance(150);
        eq(last('task-detail'), { type: 'task-detail', taskId: A, runId: R1 }, 'nach der Pause');
        eq(text(detailEl, 'tk-muted'), 'Lade den Lauf …', 'lädt');
        detailMsg(A, R2);
        eq(text(detailEl, 'tk-muted'), 'Lade den Lauf …', 'Antwort zu einem anderen Lauf verworfen');
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebFetch', detail: 'https://example.com', suggestion: 'WebFetch(domain:example.com)' }],
          mcpServers: [{ name: 'claude.ai Gmail', status: 'needs-auth' }] });
        eq(text(detailEl, 'tk-raw'), '## Ergebnis\nAlles gut.', 'Ergebnis ohne markdown-it als Text');
        eq(byClass(detailEl, 'tk-code').map(n => n.textContent), ['WebFetch', 'WebFetch(domain:example.com)'], 'Ablehnung mit Vorschlag');
        eq(text(detailEl, 'tk-mcp__summary'), '1 MCP-Server · 1 Anmeldung nötig', 'MCP-Server');
        eq(buttonIn(detailEl, 'Erlauben und erneut starten …').getAttribute('aria-disabled'), 'true', 'ohne Formular gesperrt');
        eq(sent().filter(m => m.type === 'task-seen'), [{ type: 'task-seen', taskId: A, runId: R1 }], 'gesehen');
        detailMsg(A, R1, { state: 'toolDenied' });
        eq(count('task-seen'), 1, 'nicht doppelt');
        buttonIn(detailEl, 'Im Gespräch fortsetzen').click();
        eq(last('task-continue'), { type: 'task-continue', taskId: A, runId: R1 }, 'Im Gespräch fortsetzen');
        rowEl(`r:${A}:${R2}`).click();
        eq(last('task-detail'), { type: 'task-detail', taskId: A, runId: R2 }, 'Klick holt sofort');
        detailMsg(A, R2, { canContinue: false, resultText: null });
        eq(count('task-seen'), 1, 'gesehener Lauf: kein task-seen');
        eq(text(detailEl, 'tk-muted'), 'Kein Ergebnistext.', 'ohne Ergebnis');
        const cont = buttonIn(detailEl, 'Im Gespräch fortsetzen');
        eq(cont.getAttribute('aria-disabled'), 'true', 'ohne Sitzung gesperrt');
        eq(cont.getAttribute('title'), 'Ohne Sitzungskennung (Lauf ohne Ergebnis) lässt sich der Lauf nicht fortsetzen.', 'mit Grund');
        cont.click();
        eq(count('task-continue'), 1, 'gesperrt schickt nichts');
        press(detailEl, 'Escape');
        eq(document.activeElement === rowEl(`r:${A}:${R2}`), true, 'Esc im Detail zurück in die Liste');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Meldung_von_Claude_als_Text() => Check("""
        open();
        stateMsg([task(A, 'A', [run(R1, { state: 'error' })])]);
        press(rowEl('t:' + A), 'ArrowDown');
        advance(150);
        // Task 10 (PB8): der Anfang von stderr.log als Text in <pre>, nie als HTML; ohne Feld kein Abschnitt.
        const msg = "error: option '--permission-mode <mode>' argument 'default' is invalid. <b>fett</b>";
        detailMsg(A, R1, { state: 'error', resultText: null, claudeError: msg });
        const titles = () => byClass(detailEl, 'tk-dsec__title').map(n => n.textContent);
        eq(titles().includes('Meldung von Claude'), true, 'Abschnitt „Meldung von Claude“: ' + JSON.stringify(titles()));
        const pre = walk(detailEl, n => n.tagName === 'PRE' && n.textContent === msg)[0];
        eq(pre !== undefined, true, 'der Text steht als Text in einem <pre>');
        eq(walk(pre, n => n.tagName === 'B').length, 0, 'kein Markup aus dem Text');
        detailMsg(A, R1, { state: 'error', resultText: null, claudeError: null });
        eq(titles().includes('Meldung von Claude'), false, 'ohne Feld kein Abschnitt');
        detailMsg(A, R1, { state: 'error', resultText: null, claudeError: '   ' });
        eq(titles().includes('Meldung von Claude'), false, 'nur Leerraum: kein Abschnitt');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Laeuft_seit_zaehlt_Stoppen_und_Ende_holt_das_Detail() => Check("""
        open();
        const id = '20261021-100900';
        const running = run(id, { state: 'running', started: iso(540), ended: null, durationMs: null, costUsd: null, summary: null,
          lastTool: 'WebFetch', seen: false });
        stateMsg([task(A, 'A', [running])]);
        eq(text(rowEl(`r:${A}:${id}`), 'tk-text'), 'läuft seit 1:00 · WebFetch', 'läuft');
        advance(5000);
        eq(text(rowEl(`r:${A}:${id}`), 'tk-text'), 'läuft seit 1:05 · WebFetch', 'zählt im Takt');
        eq(stopButton.getAttribute('aria-disabled'), null, 'Stoppen frei');
        stopButton.click();
        eq(last('task-stop'), { type: 'task-stop', taskId: A, runId: id }, 'Stoppen mit Lauf');
        rowEl(`r:${A}:${id}`).click();
        detailMsg(A, id, { state: 'running', ended: null, resultText: null, canContinue: false, durationMs: null, lastTool: 'WebFetch' });
        eq(count('task-seen'), 0, 'kein „gesehen“ während des Laufs');
        eq(text(detailEl, 'tk-muted'), 'Noch kein Ergebnis – der Lauf läuft.', 'Ergebnis folgt');
        eq(buttonIn(detailEl, 'Im Gespräch fortsetzen').getAttribute('title'), 'Erst nach dem Ende des Laufs möglich.', 'Grund während des Laufs');
        const before = count('task-detail');
        stateMsg([task(A, 'A', [{ ...running, state: 'done', ended: iso(700), summary: 'fertig', seen: false }])]);
        eq(count('task-detail'), before + 1, 'Ende holt das Detail neu');
        eq(stopButton.getAttribute('aria-disabled'), 'true', 'nichts mehr zu stoppen');
        noLogs();
        """);

    [Fact]
    public void Folge_der_Zeilen_bleibt_solange_die_Maus_ueber_der_Liste_ist() => Check("""
        open();
        stateMsg([task(A, 'A', [run(R2)]), task(B, 'B')]);
        scroller.fire('pointerenter', { bubbles: false });
        stateMsg([task(B, 'B'), task(A, 'A', [run(R2, { summary: 'geändert' })])]);
        eq(keys(), ['t:' + A, `r:${A}:${R2}`, 't:' + B], 'reine Umsortierung wartet');
        eq(text(rowEl(`r:${A}:${R2}`), 'tk-text'), 'fertig · geändert', 'Texte frischen sofort auf');
        scroller.fire('pointerleave', { bubbles: false });
        eq(keys(), ['t:' + B, 't:' + A, `r:${A}:${R2}`], 'nach dem Verlassen');
        // K1: Neues und Wegfallendes gilt sofort, auch mit der Maus über der Liste.
        scroller.fire('pointerenter', { bubbles: false });
        stateMsg([task(B, 'B'), task(A, 'A', [run(R1, { summary: 'neu' }), run(R2)])]);
        eq(keys(), ['t:' + B, 't:' + A, `r:${A}:${R1}`, `r:${A}:${R2}`], 'neuer Lauf sofort');
        stateMsg([task(A, 'A', [run(R1), run(R2)])]);
        eq(keys(), ['t:' + A, `r:${A}:${R1}`, `r:${A}:${R2}`], 'gelöschte Aufgabe sofort');
        // Eigene Aktion: auch eine Umsortierung gilt sofort.
        stateMsg([task(A, 'A', [run(R1), run(R2)]), task(B, 'B')]);
        scroller.fire('pointerenter', { bubbles: false });
        runNowButton.click();
        stateMsg([task(B, 'B'), task(A, 'A', [run(R1), run(R2)])]);
        eq(keys(), ['t:' + B, 't:' + A, `r:${A}:${R1}`, `r:${A}:${R2}`], 'nach „Jetzt starten“ sofort');
        stateMsg([task(A, 'A', [run(R1), run(R2)]), task(B, 'B')]);
        eq(keys(), ['t:' + B, 't:' + A, `r:${A}:${R1}`, `r:${A}:${R2}`], 'ohne eigene Aktion wieder wartend');
        scroller.fire('pointerleave', { bubbles: false });
        // Klappen gilt sofort, auch mit der Maus über der Liste.
        scroller.fire('pointerenter', { bubbles: false });
        rowEl('t:' + A).focus();
        press(rowEl('t:' + A), 'ArrowLeft');
        eq(keys(), ['t:' + A, 't:' + B], 'zugeklappt');
        noLogs();
        """);

    [Fact]
    public void Loeschen_nur_nach_eigener_Rueckfrage() => Check("""
        open();
        stateMsg([task(A, 'Erste', [run(R1, { state: 'running', ended: null })]), task(B, 'Zweite')]);
        press(rowEl('t:' + A), 'Delete');
        eq([confirmEl.hidden, confirmTitle.textContent, document.activeElement === confirmNo], [false, 'Aufgabe „Erste“ löschen?', true],
           'Rückfrage mit Namen, Fokus auf „Abbrechen“');
        eq(confirmText.textContent, 'Die Aufgabe und ihre gespeicherten Läufe werden gelöscht. Der laufende Lauf wird vorher gestoppt.', 'Text');
        press(confirmNo, 'Enter', { ctrlKey: true });
        eq(count('task-run-now'), 0, 'Tasten der Seite ruhen, solange die Rückfrage offen ist');
        press(confirmNo, 'Tab');
        eq(document.activeElement === confirmYes, true, 'Tab bleibt im Dialog');
        press(confirmYes, 'Escape');
        eq([confirmEl.hidden, count('task-delete'), document.activeElement === rowEl('t:' + A)], [true, 0, true], 'Esc bricht ab, Fokus zurück');
        deleteButton.click();
        eq(confirmEl.hidden, false, 'auch über den Knopf');
        confirmYes.click();
        eq(last('task-delete'), { type: 'task-delete', taskId: A }, 'gelöscht erst nach „Löschen“');
        eq([rowEl('t:' + B).getAttribute('aria-selected'), document.activeElement === rowEl('t:' + B)], ['true', true], 'nächste Aufgabe gewählt');
        stateMsg([task(B, 'Zweite')]);
        eq(keys(), ['t:' + B], 'Stand ohne die gelöschte');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Strg_Enter_Pausieren_Fortsetzen_ohne_Ausfuehrer_und_Alt_F4() => Check("""
        open();
        stateMsg([task(A, 'A')], { runner: 'none', nextRun: null });
        eq(runnerEl.textContent, 'Kein Cockpit führt Aufgaben aus', 'Kopf');
        eq([noteEl.hidden, plainWords(noteEl.textContent).startsWith('Gerade führt kein Cockpit Aufgaben aus'), glyphOf(noteEl).textContent],
           [false, true, ICONS.warn], 'Hinweis, warum nichts passiert, mit Symbol');
        eq(plainWords(pauseButton.textContent), 'Pausieren', 'Knopf heißt Pausieren');
        eq(runNowButton.getAttribute('aria-disabled'), null, '„Jetzt starten“ bleibt bedienbar');
        eq(runNowButton.getAttribute('title').startsWith('Gerade führt kein Cockpit'), true, 'Titel nennt den Grund');
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
        eq(last('task-run-now'), { type: 'task-run-now', taskId: A }, 'Strg+Enter');
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true, repeat: true });
        eq(count('task-run-now'), 1, 'gehalten nur einmal');
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: false }, 'Pausieren');
        stateMsg([task(A, 'A', [], { active: false, nextRuns: [] })], { runner: 'off', nextRun: null });
        eq(runnerEl.textContent, 'Automatische Aufgaben sind in diesem Cockpit ausgeschaltet', 'aus');
        eq([plainWords(pauseButton.textContent), glyphOf(pauseButton).textContent], ['Aktivieren', ICONS.check], 'Knopf heißt jetzt Aktivieren');
        eq([plainWords(text(rowEl('t:' + A), 'tk-task__next')), glyphOf(one(rowEl('t:' + A), 'tk-task__next')).textContent], ['pausiert', ICONS.pause],
           'pausiert in der Liste');
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: true }, 'Fortsetzen');
        press(rowEl('t:' + A), 'F4', { altKey: true, keyCode: 115 });
        eq(last('command'), { type: 'command', name: 'close' }, 'Alt+F4 schließt nur dieses Fenster');
        press(rowEl('t:' + A), 'Escape');
        eq(count('command'), 1, 'Esc schließt nie');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Toast_Ziel_klappt_auf_und_waehlt_Pfeile_klappen() => Check("""
        open();
        const ids = ['20261021-090000', '20261021-080000', '20261021-070000', '20261021-060000', '20261021-050000'];
        stateMsg([task(A, 'A', ids.map(id => run(id)))]);
        eq(keys(), ['t:' + A, ...ids.slice(0, 3).map(id => `r:${A}:${id}`), 'm:' + A], 'drei Läufe und „weitere“');
        eq(text(rowEl('m:' + A), 'tk-more'), '2 weitere Läufe zeigen', 'weitere');
        host('task-select', { taskId: A, runId: ids[4] });
        eq(keys().includes(`r:${A}:${ids[4]}`), true, 'aufgeklappt bis zum Lauf');
        eq(document.activeElement === rowEl(`r:${A}:${ids[4]}`), true, 'gewählt');
        eq(last('task-detail'), { type: 'task-detail', taskId: A, runId: ids[4] }, 'Detail sofort');
        eq(text(rowEl('m:' + A), 'tk-more'), 'Weniger Läufe zeigen', 'zurück');
        press(rowEl(`r:${A}:${ids[4]}`), 'ArrowLeft');
        eq(document.activeElement === rowEl('t:' + A), true, '← im Lauf: zur Aufgabe');
        rowEl('t:' + A).focus();
        press(rowEl('t:' + A), 'ArrowLeft');
        eq([keys(), rowEl('t:' + A).getAttribute('aria-expanded')], [['t:' + A], 'false'], '← zuklappen');
        press(rowEl('t:' + A), 'ArrowRight');
        eq(keys().length, 7, '→ aufklappen (alle bleiben gezeigt)');
        press(rowEl('t:' + A), 'End');
        eq(document.activeElement === rowEl('m:' + A), true, 'Ende');
        press(rowEl('m:' + A), 'Enter');
        eq(keys().length, 5, 'Enter auf „weniger“');
        noLogs();
        """);

    [Fact]
    public void Rueckfrage_Fokusfalle_Esc_nach_Klick_und_Umschalt_Tab() => Check("""
        focusEvents = true;
        open();
        stateMsg([task(A, 'Erste'), task(B, 'Zweite')]);
        press(rowEl('t:' + A), 'Delete');
        eq(confirmEl.hidden, false, 'Rückfrage offen');
        eq(confirmText.fire('mousedown').prevented, true, 'Druck auf den Text bewegt den Fokus nicht');
        stopButton.focus();
        eq(document.activeElement === confirmNo, true, 'Fokus außerhalb kehrt in den Dialog zurück');
        press(confirmNo, 'Tab', { shiftKey: true });
        eq(document.activeElement === confirmYes, true, 'Umschalt+Tab bleibt im Dialog');
        press(confirmYes, 'Tab', { shiftKey: true });
        eq(document.activeElement === confirmNo, true, 'und kreist');
        document.activeElement = document.body;
        press(confirmText, 'Escape');
        eq([confirmEl.hidden, count('task-delete')], [true, 0], 'Esc schließt immer, auch ohne Fokus im Dialog');
        noLogs();
        """);

    [Fact]
    public void Erneuter_Klick_auf_den_gewaehlten_Lauf_laedt_nicht_neu_und_fehlender_Lauf_hat_Text() => Check("""
        open();
        stateMsg([task(A, 'A', [run(R1), run(R2)])]);
        rowEl(`r:${A}:${R1}`).click();
        eq(count('task-detail'), 1, 'erster Klick lädt');
        detailMsg(A, R1, { mcpServers: [{ name: 's', status: 'connected' }] });
        const sig = detailEl.childNodes[0];
        rowEl(`r:${A}:${R1}`).click();
        press(rowEl(`r:${A}:${R1}`), 'Enter');
        eq([count('task-detail'), detailEl.childNodes[0] === sig], [1, true], 'erneuter Klick und Enter laden nichts neu');
        // K4: Lauf, den der Stand nicht kennt.
        host('task-select', { taskId: A, runId: '20200101-000000' });
        eq(text(detailEl, 'tk-muted'), 'Den Lauf gibt es nicht mehr.', 'klarer Text statt „Lade den Lauf …“');
        noLogs();
        """);

    [Fact]
    public void Kosten_zeigen_den_Hinweis_Schaetzung_sichtbar() => Check("""
        open();
        stateMsg([task(A, 'A', [run(R1)])]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { costUsd: 0.21 });
        eq(byClass(detailEl, 'tk-fact').map(n => n.textContent).includes('≈ 0,21 $'), true, 'Kosten');
        eq(byClass(detailEl, 'tk-fact-note').map(n => n.textContent), ['Schätzung von Claude'], 'Hinweis als Text neben den Kosten');
        noLogs();
        """);

    [Fact]
    public void Um_Mitternacht_zeichnen_sich_die_Zeiten_neu() => Check("""
        open();
        stateMsg([task(A, 'A', [run(R1)])]);
        const before = text(rowEl(`r:${A}:${R1}`), 'tk-when');
        eq(/^\d\d:\d\d$/.test(before), true, 'heute nur die Uhrzeit');
        advance(86400000 + 5000);
        const after = text(rowEl(`r:${A}:${R1}`), 'tk-when');
        eq(after.includes('21.10.'), true, 'am nächsten Tag mit Datum: ' + after);
        noLogs();
        """);

    [Fact]
    public void Einstiegspunkt_fuer_das_Formular() => Check("""
        const calls = [];
        let formOpen = false;
        open({ form: api => {
          calls.push(['api', typeof api.send, typeof api.on, api.container === formEl, typeof api.selectTask]);
          return { open: request => calls.push([request.mode, request.task ? request.task.id : null, request.detail ? request.detail.runId : null]),
                   isOpen: () => formOpen };
        } });
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })])]);
        eq([newButton.getAttribute('aria-disabled'), editButton.getAttribute('aria-disabled')], [null, null], 'mit Formular frei');
        newButton.click();
        editButton.click();
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebSearch', detail: null, suggestion: 'WebSearch' }] });
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        eq(calls, [['api', 'function', 'function', true, 'function'], ['new', null, null], ['edit', A, null], ['allow', A, R1]], 'Anfragen ans Formular');
        formOpen = true;
        press(rowEl(`r:${A}:${R1}`), 'Enter', { ctrlKey: true });
        press(rowEl(`r:${A}:${R1}`), 'Delete');
        eq([count('task-run-now'), confirmEl.hidden], [0, true], 'offenes Formular: keine Tasten der Seite');
        noLogs();
        """);

    [Fact]   // der Fokus folgt data-act, nicht der Beschriftung
    public void Fokus_folgt_data_act_nicht_Beschriftung() => Check("""
        let word = 'Pausieren';
        const view = { ...WINDOW_VIEW, detailKey: () => word, detail: () => {
          const b = document.createElement('button');
          b.textContent = word;
          b.dataset.act = 'pause';
          return [b];
        } };
        open({ view });
        stateMsg([task(A, 'Erste')]);
        const first = walk(detailEl, n => n.tagName === 'BUTTON')[0];
        eq(first.textContent, 'Pausieren', 'Knopf mit data-act');
        first.focus();
        word = 'Fortsetzen';
        stateMsg([task(A, 'Erste', [], { nextRuns: [iso(7200)] })]);
        const again = walk(detailEl, n => n.tagName === 'BUTTON')[0];
        eq([again !== first, again.textContent, again.dataset.act, document.activeElement === again], [true, 'Fortsetzen', 'pause', true],
          'Fokus bleibt auf dem Knopf mit data-act="pause", obwohl er jetzt anders heißt');
        noLogs();
        """);

    [Fact]
    public void Neuaufbau_des_Details_haelt_den_Fokus_auf_demselben_Knopf() => Check("""
        open();
        stateMsg([task(A, 'Erste')]);
        rowEl('t:' + A).click();
        const folder = buttonIn(detailEl, 'Ordner');
        folder.focus();
        eq(document.activeElement === folder, true, 'Fokus auf „Ordner“');
        stateMsg([task(A, 'Erste', [], { nextRuns: [iso(7200)] })]);
        const again = buttonIn(detailEl, 'Ordner');
        eq([again !== folder, document.activeElement === again], [true, true], 'Detail neu gebaut, Fokus auf dem neuen Knopf');
        noLogs();
        """);

    // ---------- Vermerke „von Claude“ und „bitte prüfen“ ----------

    private const string Review = """
        const C = '0000000c';
        const LOCK = taskReviewTexts.entry.lock; // Task 11A: „Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.“
        const flagOf = key => one(rowEl(key), 'tk-task__flag');
        const review = (f = {}) => ({ claudeChangedAt: iso(300), needsReview: true, active: false, nextRuns: [], ...f });

        """;

    [Fact]
    public void Liste_zeigt_von_Claude_und_bitte_pruefen() => Check(Review + """
        open();
        stateMsg([task(A, 'Von Claude', [], { claudeChangedAt: iso(300) }), task(B, 'Zu prüfen', [], review()), task(C, 'Ohne')]);
        eq([flagOf('t:' + A).hidden, /^von Claude · \d\d:\d\d$/.test(plainWords(flagOf('t:' + A).textContent)), flagOf('t:' + A).dataset.tone], [false, true, 'info'], 'von Claude mit Zeit sichtbar (R-T9B-1): ' + flagOf('t:' + A).textContent);
        eq(/^von Claude · \d\d:\d\d$/.test(flagOf('t:' + A).getAttribute('title')), true, 'Zeit im Tooltip: ' + flagOf('t:' + A).getAttribute('title'));
        eq([flagOf('t:' + B).hidden, /^bitte prüfen · \d\d:\d\d$/.test(plainWords(flagOf('t:' + B).textContent)), flagOf('t:' + B).dataset.tone], [false, true, 'warn'], 'bitte prüfen mit Zeit');
        eq(/^von Claude geändert – bitte prüfen · \d\d:\d\d$/.test(flagOf('t:' + B).getAttribute('title')), true, 'Tooltip mit Zeit');
        eq(plainWords(text(rowEl('t:' + B), 'tk-task__next')), 'pausiert', 'daneben pausiert');
        eq([flagOf('t:' + C).hidden, flagOf('t:' + C).textContent, flagOf('t:' + C).getAttribute('title')], [true, '', null], 'ohne Vermerk nichts');
        eq(one(rowEl('t:' + A), 'tk-row').children.map(n => n.className),
           ['tk-twisty', 'tk-task__name', 'tk-task__describe', 'tk-task__flag', 'tk-task__next', 'tk-dot', 'visually-hidden'], 'Vermerk vor dem Termin');
        // Ein neuer Vermerk ändert nur den Text der vorhandenen Zeile (kein Neuaufbau der Liste).
        const row = rowEl('t:' + A);
        stateMsg([task(A, 'Von Claude', [], review()), task(B, 'Zu prüfen', [], review()), task(C, 'Ohne')]);
        eq([rowEl('t:' + A) === row, plainWords(flagOf('t:' + A).textContent).startsWith('bitte prüfen · '), flagOf('t:' + A).dataset.tone], [true, true, 'warn'], 'dieselbe Zeile, neuer Vermerk');
        stateMsg([task(A, 'Von Claude'), task(B, 'Zu prüfen', [], review()), task(C, 'Ohne')]);
        eq([rowEl('t:' + A) === row, flagOf('t:' + A).hidden, flagOf('t:' + A).textContent, flagOf('t:' + A).getAttribute('title')],
           [true, true, '', null], 'Vermerk entfernt');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Kopf_zeigt_Hinweise_und_Auftrag_als_Text() => Check(Review + """
        open();
        const prompt = 'Neuer Auftrag <b>fett</b>\n<img src=x onerror=alert(1)>\n## keine Überschrift';
        stateMsg([task(A, 'Geändert', [], review({ prompt })), task(B, 'Nur von Claude', [], { claudeChangedAt: iso(300) })]);
        const dhead = one(detailEl, 'tk-dhead');
        eq(/^von Claude · \d\d:\d\d$/.test(text(dhead, 'tk-dflag')), true, '„von Claude · Zeit“ im Kopf: ' + text(dhead, 'tk-dflag'));
        eq(one(dhead, 'tk-dflag').dataset.tone, 'info', 'Farbe über data-tone');
        eq([plainWords(one(dhead, 'tk-dreview').childNodes[1].textContent), glyphOf(one(dhead, 'tk-dreview')).textContent], ['von Claude geändert – bitte prüfen', ICONS.warn], 'bitte prüfen im Kopf');
        eq(plainWords(buttonIn(one(dhead, 'tk-dreview'), 'Auftrag prüfen …').textContent), 'Auftrag prüfen …', 'Einstieg in der Zeile des Vermerks (P1)');
        eq(buttonIn(one(detailEl, 'tk-dhead'), 'Auftrag prüfen …').getAttribute('aria-disabled'), 'true', 'ohne Formular gesperrt, mit Grund');
        eq([one(dhead, 'tk-dreview').dataset.tone, one(dhead, 'tk-dreview').childNodes[0].getAttribute('aria-hidden')], ['warn', 'true'],
           'Symbol, Text und Farbe');
        eq(dhead.children.map(n => n.className.split(' ')[0]), ['tk-dtitle', 'tk-dflag', 'tk-dreview', 'tk-dstate', 'tk-meta'], 'Hinweise unter dem Namen');
        const pre = one(detailEl, 'tk-prompt');
        eq([pre.textContent, pre.children.length], [prompt, 0], 'Auftrag vollständig und nur als Text');
        eq(detailEl.children.map(n => n.className), ['tk-dhead', 'tk-dsec', 'tk-dactions'], 'Auftrag unter dem Kopf');
        rowEl('t:' + B).click();
        const headB = one(detailEl, 'tk-dhead');
        eq([byClass(headB, 'tk-dflag').length, byClass(headB, 'tk-dreview').length], [1, 0], 'nur von Claude: kein „bitte prüfen“');
        noLogs();
        """);

    [Fact]
    public void Bitte_pruefen_sperrt_Jetzt_starten_und_verbirgt_Erlauben() => Check(Review + """
        const calls = [];
        open({ form: () => ({ open: request => calls.push(request.mode), isOpen: () => false }) });
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })], review())], { runner: 'none', nextRun: null });
        eq([runNowButton.getAttribute('aria-disabled'), runNowButton.getAttribute('title')], ['true', LOCK], 'Jetzt starten gesperrt mit Grund (vor dem Hinweis ohne Ausführer)');
        runNowButton.click();
        press(rowEl('t:' + A), 'Enter', { ctrlKey: true });
        eq(count('task-run-now'), 0, 'weder Klick noch Strg+Enter');
        eq([plainWords(pauseButton.textContent), pauseButton.getAttribute('aria-disabled')], [taskReviewTexts.entry.label, null], 'pausiert + Vermerk: der Knopf führt in den Dialog');
        eq(editButton.getAttribute('aria-disabled'), null, 'Ändern bleibt frei');
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] });
        eq(buttonIn(detailEl, 'Erlauben und erneut starten …') === null, true, 'kein „Erlauben und erneut starten …“');
        eq(byClass(detailEl, 'tk-code').map(n => n.textContent), ['WebFetch', 'WebFetch(domain:example.com)'], 'Ablehnungen bleiben sichtbar');
        eq(text(detailEl, 'tk-review-lock'), LOCK, 'an seiner Stelle der Grund');
        eq(runNowButton.getAttribute('aria-disabled'), 'true', 'auch mit einem Lauf gewählt gesperrt');
        // Ohne Vermerk (z. B. nach dem Speichern) ist der Knopf wieder da – ohne neues Detail; ein neuer Vermerk nimmt ihn wieder.
        const before = count('task-detail');
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })])]);
        eq([buttonIn(detailEl, 'Erlauben und erneut starten …') !== null, byClass(detailEl, 'tk-review-lock').length], [true, 0], 'nach dem Prüfen wieder da');
        eq(runNowButton.getAttribute('aria-disabled'), null, 'Jetzt starten wieder frei');
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })], review({ claudeChangedAt: iso(400) }))]);
        eq([buttonIn(detailEl, 'Erlauben und erneut starten …') === null, text(detailEl, 'tk-review-lock')], [true, LOCK], 'neuer Vermerk: Knopf weg');
        eq([count('task-detail'), calls], [before, []], 'kein neues Detail, kein Formular');
        // Task 11A (P1): im Sperrsatz des Laufs der Textknopf, er öffnet den Dialog der Aufgabe
        eq(plainWords(one(detailEl, 'tk-review-entry').textContent), LOCK + taskReviewTexts.entry.label, 'Satz und Knopf');
        buttonIn(detailEl, taskReviewTexts.entry.label).click();
        eq([calls, count('task-set-active')], [['review'], 0], 'Knopf öffnet den Dialog, sendet nichts');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Fokus_bleibt_im_Detail_wenn_Erlauben_dem_Satz_weicht() => Check(Review + """
        open();
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })])]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] });
        buttonIn(detailEl, 'Erlauben und erneut starten …').focus();
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })], review())]);
        eq(byClass(detailEl, 'tk-review-lock').length, 1, 'Satz statt Knopf');
        const lock = one(detailEl, 'tk-review-lock');
        // Ruling R-F4 (Web K2): Der Fokus geht auf den Satz mit dem Grund (tabindex -1), nie auf body.
        eq([document.activeElement === lock, lock.getAttribute('tabindex'), document.activeElement === document.body], [true, '-1', false],
           'Fokus auf dem Grund');
        // Ohne Fokus im Detail nimmt der Satz ihn nie.
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })])]);
        rowEl(`r:${A}:${R1}`).focus();
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })], review({ claudeChangedAt: iso(400) }))]);
        eq(document.activeElement === rowEl(`r:${A}:${R1}`), true, 'Fokus in der Liste bleibt');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Fortsetzen_bei_Vermerk_oeffnet_den_Dialog_sonst_mit_Stand() => Check(Review + """
        const calls = [];
        open({ form: () => ({ open: request => { calls.push([request.mode, request.task.id]); return true; }, isOpen: () => false }) });
        const shown = '2026-10-21T12:05:12+02:00';
        const later = '2026-10-21T12:07:00+02:00';
        // Task 11A (D3 umgekehrt): pausiert + Vermerk – Fortsetzen öffnet den Prüf-Dialog und sendet nichts, aus Aufgabe wie aus Lauf.
        stateMsg([task(A, 'A', [run(R1)], review({ claudeChangedAt: shown }))]);
        eq(pauseButton.getAttribute('title'), taskReviewTexts.entry.title, 'Titel führt in den Dialog');
        pauseButton.click();
        eq([count('task-set-active'), calls], [0, [['review', A]]], 'Dialog geöffnet, nichts gesendet');
        rowEl(`r:${A}:${R1}`).click();
        pauseButton.click();
        eq([count('task-set-active'), calls.length, rowEl(`r:${A}:${R1}`).getAttribute('aria-selected')], [0, 2, 'true'], 'aus dem Lauf: Dialog, die Wahl bleibt');
        eq(banners.textContent.includes('erst rechts prüfen'), false, 'kein Hinweis „erst rechts prüfen“ mehr');
        // „von Claude“ ohne „bitte prüfen“: Fortsetzen schickt den Stand ebenso (R-B12), auch aus einem Lauf.
        stateMsg([task(A, 'A', [run(R1)], { claudeChangedAt: later, active: false, nextRuns: [] })]);
        eq(pauseButton.getAttribute('title'), 'Aktivieren: es zählt der nächste Termin', 'Titel wie bisher');
        rowEl(`r:${A}:${R1}`).click();
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: true }, 'Lauf gewählt: ohne Stand (R-F10)');
        stateMsg([task(A, 'A', [run(R1)], { claudeChangedAt: later, active: false, nextRuns: [] })]);
        rowEl('t:' + A).click();
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: true, changedAt: later }, 'von Claude: Aufgabe gezeigt, Stand mit');
        // Ruling R-F1: Pausieren schickt den gezeigten Stand ebenso – nur mit ihm entfernt der Host „von Claude“.
        stateMsg([task(A, 'A', [run(R1)], { claudeChangedAt: later })]);
        rowEl(`r:${A}:${R1}`).click();
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: false }, 'Pausieren aus einem Lauf: ohne Stand (R-F10)');
        rowEl('t:' + A).click();
        stateMsg([task(A, 'A', [run(R1)], { claudeChangedAt: later })]);
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: false, changedAt: later }, 'Pausieren mit Stand');
        stateMsg([task(A, 'A', [run(R1)], review({ claudeChangedAt: shown, active: true }))]);
        rowEl('t:' + A).click();
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: false, changedAt: shown }, 'auch bei „bitte prüfen“ (aktiv)');
        // Ohne Text (null, '', älterer Host ohne das Feld) nie ein changedAt.
        stateMsg([task(A, 'A', [run(R1)], { claudeChangedAt: '' })]);
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: false }, 'Pausieren ohne Stand bei leerem Text');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Vorschlag_steht_in_der_Vermerkzeile_und_oeffnet_den_Dialog_nicht() => Check(Review + """
        open();
        const prop = [{ rule: 'Bash', codes: ['broadShell'], broad: true }, { rule: 'Read', codes: [], broad: false }];
        stateMsg([task(A, 'Mit', [], review({ proposal: prop })), task(B, 'Ohne', [], review())]);
        const before = sent().length;
        rowEl('t:' + A).click();
        const line = one(one(detailEl, 'tk-dhead'), 'tk-dreview');
        eq(plainWords(line.textContent).includes(taskReviewTexts.proposal.pending({ n: 2 })), true, 'Vermerkzeile nennt den Vorschlag: ' + line.textContent);
        eq(plainWords(line.textContent).includes(REVIEW_NOTE), true, 'Vermerk bleibt');
        eq(sent().slice(before).filter(m => m.type !== 'log').map(m => m.type), [], 'Anklicken öffnet den Dialog nicht und sendet nichts');
        stateMsg([task(A, 'Mit', [], review({ proposal: prop })), task(B, 'Ohne', [], review({ proposal: null }))]);
        rowEl('t:' + B).click();
        eq(plainWords(one(one(detailEl, 'tk-dhead'), 'tk-dreview').textContent).includes(taskReviewTexts.proposal.pending({ n: 2 })), false, 'ohne Vorschlag wie bisher');
        onlyAllowed();
        """);

    [Fact]
    public void Neuer_Vorschlag_zeichnet_die_Vermerkzeile_neu() => Check(Review + """
        open();
        const pr = n => Array.from({ length: n }, (_, i) => ({ rule: 'R' + i, codes: [], broad: false }));
        const pendingOf = () => plainWords(one(one(detailEl, 'tk-dhead'), 'tk-dreview').textContent);
        stateMsg([task(A, 'Mit', [], review({ proposal: pr(2) }))]);
        rowEl('t:' + A).click();
        eq(pendingOf().includes(taskReviewTexts.proposal.pending({ n: 2 })), true, 'Aufgabe: 2');
        stateMsg([task(A, 'Mit', [], review({ proposal: pr(3) }))]);
        eq(pendingOf().includes(taskReviewTexts.proposal.pending({ n: 3 })), true, 'Aufgabe: neuer Zustand mit 3 zeichnet neu');
        const wait = () => run(null, { state: 'waiting', started: null, ended: null, manual: true, durationMs: null, costUsd: null, summary: null });
        stateMsg([task(A, 'Mit', [wait()], review({ proposal: pr(2) }))]);
        rowEl('w:' + A + ':0').click();
        eq(pendingOf().includes(taskReviewTexts.proposal.pending({ n: 2 })), true, 'eingereihter Lauf: 2');
        stateMsg([task(A, 'Mit', [wait()], review({ proposal: pr(3) }))]);
        eq(pendingOf().includes(taskReviewTexts.proposal.pending({ n: 3 })), true, 'eingereihter Lauf: neuer Zustand mit 3 zeichnet neu');
        // Fix-Welle M23: die Zeile zeigt nur die Zahl – bei gleicher Zahl und anderen Regeln beweist der Text nichts, also zählt der Knoten.
        const lineNode = one(detailEl, 'tk-dhead');
        stateMsg([task(A, 'Mit', [wait()], review({ proposal: [{ rule: 'X', codes: [], broad: false }, { rule: 'Y', codes: [], broad: false }, { rule: 'Z', codes: [], broad: false }] }))]);
        eq([one(detailEl, 'tk-dhead') !== lineNode, pendingOf().includes(taskReviewTexts.proposal.pending({ n: 3 }))], [true, true], 'gleiche Zahl, andere Regeln: neu gezeichnet, Satz bleibt');
        onlyAllowed();
        """);

    [Fact]
    public void Ohne_Vermerk_wie_bisher() => Check(Review + """
        const calls = [];
        open({ form: () => ({ open: request => calls.push([request.mode, request.detail ? request.detail.runId : null]), isOpen: () => false }) });
        // Auch ein Stand ohne die Felder der Stufe 6b (älterer Host) gilt als „ohne Vermerk“.
        const { claudeChangedAt, needsReview, ...bare } = task(B, 'B', [], { active: false, nextRuns: [] });
        stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })], { active: false, nextRuns: [] }), bare]);
        eq([flagOf('t:' + A).hidden, flagOf('t:' + B).hidden], [true, true], 'kein Vermerk in der Liste');
        eq([byClass(detailEl, 'tk-dflag').length, byClass(detailEl, 'tk-dreview').length], [0, 0], 'keine Hinweise im Kopf');
        eq([runNowButton.getAttribute('aria-disabled'), runNowButton.getAttribute('title')], [null, 'Einen Lauf jetzt einreihen (Strg+Enter)'], 'Jetzt starten frei');
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: A, active: true }, 'Fortsetzen ohne changedAt');
        rowEl('t:' + B).click();
        pauseButton.click();
        eq(last('task-set-active'), { type: 'task-set-active', taskId: B, active: true }, 'auch ohne die Felder');
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebSearch', detail: null, suggestion: 'WebSearch' }] });
        eq(byClass(detailEl, 'tk-review-lock').length, 0, 'kein Grund statt des Knopfs');
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        eq(calls, [['allow', R1]], '„Erlauben …“ wie bisher');
        onlyAllowed();
        noLogs();
        """);

    // ---------- Einstiege bei Vermerk ----------

    private const string DialogSetup = """
        const $ = id => document.getElementById(id);
        const shown = () => { const start = $('tk-r-panel'); if (!start) return false; for (let n = start; n && n !== document.body; n = n.parentNode) if (n.hidden) return false; return true; };
        const closeDialog = () => press($('tk-r-rows'), 'Escape');
        const CH = '2026-10-21T09:05:00+02:00';
        const before = { name: 'A', prompt: 'Alt bitte prüfen.', schedule: { kind: 'daily' }, describe: 'täglich um 15:00', model: null,
          effort: null, maxMinutes: 30, toastOnDone: false, active: true };
        const waitingRun = () => run(null, { state: 'waiting', started: null, ended: null, manual: true, durationMs: null, costUsd: null, summary: null });
        const dlg = f => task(A, 'A', [run(R1), waitingRun()], review({ claudeChangedAt: CH, beforeClaude: { ...before }, ...f }));
        const LABEL = taskReviewTexts.entry.label;

        """;

    [Fact]
    public void Bei_Vermerk_oeffnet_jeder_Weg_den_Dialog() => CheckWithForm(Review + DialogSetup + """
        const page = open({ form: api => createTaskForm(api) });
        stateMsg([dlg()]);
        // pausiert + Vermerk: der Knopf der Leiste, aus Aufgabe, Lauf und eingereihtem Lauf
        for (const key of ['t:' + A, `r:${A}:${R1}`, `w:${A}:0`]) {
          rowEl(key).click();
          eq(plainWords(pauseButton.textContent), LABEL, 'Knopf bei ' + key);
          pauseButton.click();
          eq([shown(), count('task-set-active'), rowEl(key).getAttribute('aria-selected')], [true, 0, 'true'], 'Dialog bei ' + key + ', nichts gesendet, Wahl bleibt');
          closeDialog();
          eq(shown(), false, 'Esc schließt');
        }
        // aktiv + Vermerk: act.review, Textknopf der Aufgabe, Textknopf im Sperrsatz des Laufs
        stateMsg([dlg({ active: true, nextRuns: [iso(3600)] })]);
        rowEl('t:' + A).click();
        eq(plainWords(pauseButton.textContent), 'Pausieren', 'aktiv: Knopf bleibt „Pausieren“');
        eq(page.act.review(), true, 'act.review (gewählte Aufgabe)');
        eq(shown(), true, 'Dialog');
        closeDialog();
        buttonIn(one(detailEl, 'tk-dreview'), LABEL).click();
        eq(shown(), true, 'Textknopf in der Zeile des Vermerks');
        closeDialog();
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] });
        buttonIn(one(detailEl, 'tk-review-entry'), LABEL).click();
        eq(shown(), true, 'Textknopf im Sperrsatz des Laufs');
        closeDialog();
        eq(count('task-set-active'), 0, 'kein Weg sendet etwas');
        // act.review(taskId): eine nicht gewählte Aufgabe, die Wahl bleibt; ohne Vermerk und unbekannt false (A7)
        stateMsg([dlg(), task(B, 'B', [], {})]);
        rowEl('t:' + B).click();
        eq(page.act.review(A), true, 'nicht gewählte Aufgabe');
        eq([shown(), page.selection().key], [true, 't:' + B], 'Dialog, Wahl unverändert');
        closeDialog();
        eq([page.act.review(B), page.act.review('ffffffff'), shown()], [false, false, false], 'ohne Vermerk, unbekannt: false, nichts offen');
        eq(page.act.review(A), true, 'wieder offen');
        eq(page.act.review(A), false, 'schon offen: false (open liefert false)');
        onlyAllowed();
        noLogs();
        """);

    [Fact]   // eingereihter Lauf im Fenster – bei Vermerk dieselbe Zeile mit „Auftrag prüfen …“; sie folgt dem Stand
    public void Eingereihter_Lauf_zeigt_den_Einstieg_und_folgt_dem_Vermerk() => CheckWithForm(Review + DialogSetup + """
        const page = open({ form: api => createTaskForm(api) });
        stateMsg([dlg({ needsReview: false })]);
        rowEl(`w:${A}:0`).click();
        eq(!!one(detailEl, 'tk-dreview'), false, 'ohne Vermerk keine Zeile');
        stateMsg([dlg()]);
        const line = one(detailEl, 'tk-dreview') ?? null;
        eq([line !== null, line !== null && plainWords(line.textContent).includes('von Claude geändert – bitte prüfen'), line !== null && buttonIn(line, LABEL) !== null],
          [true, true, true], 'Vermerk kommt bei offenem Detail: Zeile mit Knopf');
        buttonIn(line, LABEL).click();
        eq([shown(), count('task-set-active'), rowEl(`w:${A}:0`).getAttribute('aria-selected')], [true, 0, 'true'], 'öffnet den Dialog, sendet nichts, Wahl bleibt');
        closeDialog();
        stateMsg([dlg({ needsReview: false })]);
        eq(!!one(detailEl, 'tk-dreview'), false, 'Vermerk geht: Zeile weg');
        onlyAllowed();
        """);

    [Fact]
    public void Pausieren_bei_aktiv_und_Vermerk_haelt_sofort_an() => CheckWithForm(Review + DialogSetup + """
        const page = open({ form: api => createTaskForm(api) });
        stateMsg([dlg({ active: true, nextRuns: [iso(3600)] })]);
        eq([plainWords(pauseButton.textContent), pauseButton.getAttribute('aria-disabled')], ['Pausieren', null], 'Knopf „Pausieren“');
        pauseButton.click();
        eq(sent().filter(m => m.type === 'task-set-active'), [{ type: 'task-set-active', taskId: A, active: false, changedAt: CH }],
           'genau ein task-set-active wie in 1.4.0 (mit dem gezeigten Stand)');
        eq(shown(), false, 'der Dialog bleibt zu');
        const t = page.state().tasks[0];
        eq([t.needsReview, t.claudeChangedAt, t.beforeClaude.prompt], [true, CH, 'Alt bitte prüfen.'], 'Vermerk und Vorstand bleiben in den Daten der Seite');
        onlyAllowed();
        noLogs();
        """);

    // ---------- Symbole aus ICONS, Wörter der Zentrale, Nachrichten unverändert ----------

    [Fact]
    public void Zeilen_zeichnen_Symbole_aus_ICONS() => Check("""
        open();
        stateMsg([task(A, 'A', [run(R1), run(R2, { state: 'toolDenied', seen: false })], { claudeChangedAt: iso(300) }), task(B, 'B', [], { active: false, nextRuns: [] })]);
        const small = n => n.className.split(' ').includes('wb-icon--small');
        const tw = one(rowEl('t:' + A), 'tk-twisty');
        eq([glyphOf(tw).textContent, small(glyphOf(tw))], [ICONS.chevronDown, true], 'aufgeklappt: Chevron nach unten');
        eq(glyphs(one(rowEl('t:' + B), 'tk-twisty')).length, 0, 'ohne Läufe kein Chevron');
        const flag = one(rowEl('t:' + A), 'tk-task__flag');
        eq([glyphOf(flag).textContent, small(glyphOf(flag)), plainWords(flag.textContent).startsWith('von Claude · ')], [ICONS.agents, true, true], 'Marke: Symbol klein und Wort');
        const next = one(rowEl('t:' + B), 'tk-task__next');
        eq([glyphOf(next).textContent, small(glyphOf(next)), plainWords(next.textContent)], [ICONS.pause, true, 'pausiert'], 'pausiert: Symbol und Wort');
        const view = runLine(run(R2, { state: 'toolDenied' }), BASE);
        const sym = one(rowEl(`r:${A}:${R2}`), 'tk-sym');
        eq([glyphOf(sym).textContent, view.icon, sym.getAttribute('aria-hidden')], [ICONS[view.icon], 'lock', 'true'], 'Laufzeile: Symbol aus runLine');
        const dot = one(rowEl(`r:${A}:${R2}`), 'tk-dot');
        eq([dot.hidden, dot.textContent, text(rowEl(`r:${A}:${R2}`), 'visually-hidden'), one(rowEl(`r:${A}:${R1}`), 'tk-dot').hidden], [false, '', 'neu', true],
           'Punkt „neu“: leerer Knoten, Wort versteckt');
        rowEl(`r:${A}:${R2}`).click();
        detailMsg(A, R2, { state: 'toolDenied', denials: [{ tool: 'WebFetch', detail: null, suggestion: null }],
          mcpServers: [{ name: 's1', status: 'connected' }, { name: 's2', status: 'needs-auth' }, { name: 's3', status: 'failed' }] });
        const denial = one(detailEl, 'tk-denial__head');
        eq([glyphOf(denial).textContent, plainWords(denial.textContent)], [ICONS.lock, 'WebFetch'], 'abgelehntes Werkzeug mit Schloss');
        eq(byClass(detailEl, 'tk-mcp__item').map(n => glyphOf(n).textContent), [ICONS.check, ICONS.warn, ICONS.error], 'MCP-Server mit Symbol');
        rowEl('t:' + B).click();
        const box = one(detailEl, 'tk-dstate');
        eq([glyphOf(box).textContent, plainWords(box.textContent).startsWith('pausiert')], [ICONS.pause, true], 'Kasten „pausiert“ mit Symbol');
        rowEl('t:' + A).focus();
        press(rowEl('t:' + A), 'ArrowLeft');
        eq(glyphOf(one(rowEl('t:' + A), 'tk-twisty')).textContent, ICONS.chevronRight, 'zugeklappt: Chevron nach rechts');
        noLogs();
        """);

    [Fact]
    public void Laufzeile_behaelt_ihr_drehendes_Symbol() => Check("""
        open();
        const id = '20261021-100900';
        const running = run(id, { state: 'running', started: iso(540), ended: null, durationMs: null, costUsd: null, summary: null, lastTool: 'WebFetch', seen: false });
        stateMsg([task(A, 'A', [running])]);
        const key = `r:${A}:${id}`;
        const sym = one(rowEl(key), 'tk-sym');
        const g1 = glyphOf(sym);
        const spins = n => n.className.split(' ').includes('wb-icon--spin');
        eq([g1.textContent, spins(g1)], [ICONS.running, true], 'läuft: dreht');
        advance(5000);
        eq([glyphOf(sym) === g1, text(rowEl(key), 'tk-text')], [true, 'läuft seit 1:05 · WebFetch'], 'der Takt ändert nur den Text');
        stateMsg([task(A, 'A', [{ ...running, lastTool: 'Bash' }])]);
        eq([one(rowEl(key), 'tk-sym') === sym, glyphOf(sym) === g1], [true, true], 'neuer Stand im selben Zustand: dasselbe Symbol');
        stateMsg([task(A, 'A', [{ ...running, state: 'done', ended: iso(700), summary: 'fertig', seen: false }])]);
        const g2 = glyphOf(sym);
        eq([one(rowEl(key), 'tk-sym') === sym, g2 !== g1, g2.textContent, spins(g2), glyphs(sym).length], [true, true, ICONS.done, false, 1],
           'Wechsel nach fertig: derselbe Platz, kein Drehen');
        noLogs();
        """);

    [Fact]
    public void Detailkopf_behaelt_sein_drehendes_Symbol_im_Takt() => Check("""
        open();
        const id = '20261021-100900';
        const running = run(id, { state: 'running', started: iso(540), ended: null, durationMs: null, costUsd: null, summary: null, lastTool: 'WebFetch', seen: false });
        stateMsg([task(A, 'A', [running])]);
        rowEl(`r:${A}:${id}`).click();
        detailMsg(A, id, { state: 'running', ended: null, resultText: null, canContinue: false, durationMs: null, lastTool: 'WebFetch' });
        const sym = one(one(detailEl, 'tk-dstate'), 'tk-sym');
        const g1 = glyphOf(sym);
        eq([g1.textContent, g1.className.split(' ').includes('wb-icon--spin')], [ICONS.running, true], 'Kopf: läuft, dreht');
        advance(5000);
        eq([one(one(detailEl, 'tk-dstate'), 'tk-sym') === sym, glyphOf(sym) === g1], [true, true], 'Takt: derselbe Knoten, dasselbe Symbol');
        eq(plainWords(one(detailEl, 'tk-dstate').textContent).startsWith('läuft'), true, 'Text läuft weiter');
        const before = count('task-detail');
        stateMsg([task(A, 'A', [{ ...running, state: 'done', ended: iso(700), summary: 'fertig', seen: false }])]);
        detailMsg(A, id, { state: 'done' });
        const after = glyphOf(one(detailEl, 'tk-dstate'));
        eq([count('task-detail') > before, after.textContent, after.className.split(' ').includes('wb-icon--spin')], [true, ICONS.done, false], 'nach dem Ende kein Drehen');
        noLogs();
        """);

    [Fact]
    public void Knoepfe_tragen_Symbol_und_Wort_und_behalten_den_Knoten() => Check("""
        open({ form: () => ({ open: () => {}, isOpen: () => false }) });
        stateMsg([task(A, 'A', [run(R1)])]);
        const names = [[newButton, 'added'], [runNowButton, 'play'], [editButton, 'changed'], [pauseButton, 'pause'], [deleteButton, 'deleted'], [stopButton, 'ended']];
        eq(names.map(([b]) => glyphs(b).length), [1, 1, 1, 1, 1, 1], 'je ein Symbol');
        eq(names.map(([b]) => glyphOf(b).textContent), names.map(([, n]) => ICONS[n]), 'Symbole der Knöpfe (R0-5)');
        eq(plainWords(pauseButton.textContent), 'Pausieren', 'Wort');
        const slot = glyphOf(pauseButton).parentNode;
        pauseButton.focus();
        stateMsg([task(A, 'A', [run(R1)], { active: false, nextRuns: [] })]);
        eq([plainWords(pauseButton.textContent), glyphOf(pauseButton).textContent, glyphOf(pauseButton).parentNode === slot, document.activeElement === pauseButton],
           ['Aktivieren', ICONS.check, true, true], 'Wechsel: derselbe Platz und Knopf, Fokus bleibt');
        stateMsg([task(A, 'A', [run(R1)], { active: false, nextRuns: [], claudeChangedAt: iso(300), needsReview: true })]);
        eq(plainWords(pauseButton.textContent), taskReviewTexts.entry.label, 'pausiert + „bitte prüfen“: Auftrag prüfen …');
        eq(glyphOf(pauseButton).textContent, ICONS.check, 'Symbol check');
        stateMsg([task(A, 'A', [run(R1)], { active: true, nextRuns: [], claudeChangedAt: iso(300), needsReview: true })]);
        eq([plainWords(pauseButton.textContent), glyphOf(pauseButton).textContent], ['Pausieren', ICONS.pause], 'aktiv + Vermerk: weiter „Pausieren“');
        const html = names.map(([b]) => b.textContent).join('');
        eq(html.includes('Fortsetzen'), false, 'kein „Fortsetzen“ am Knopf');
        noLogs();
        """);

    [Fact]
    public void Nachrichten_der_Knoepfe_unveraendert() => Check("""
        open({ form: () => ({ open: request => {}, isOpen: () => false }) });
        const id = '20261021-100900';
        const running = run(id, { state: 'running', started: iso(540), ended: null, durationMs: null, costUsd: null, summary: null, lastTool: 'WebFetch', seen: false });
        stateMsg([task(A, 'Erste', [running]), task(B, 'Zweite', [run(R2)])]);
        runNowButton.click();
        pauseButton.click();
        stateMsg([task(A, 'Erste', [running], { active: false, nextRuns: [] }), task(B, 'Zweite', [run(R2)])]);
        pauseButton.click();
        stopButton.click();
        deleteButton.click();
        eq([confirmEl.hidden, confirmTitle.textContent], [false, 'Aufgabe „Erste“ löschen?'], 'Rückfrage');
        confirmYes.click();
        stateMsg([task(B, 'Zweite', [run(R2)])]);
        rowEl(`r:${B}:${R2}`).click();
        detailMsg(B, R2);
        buttonIn(detailEl, 'Im Gespräch fortsetzen').click();
        buttonIn(detailEl, 'Ordner').click();
        const wanted = ['task-run-now', 'task-set-active', 'task-stop', 'task-delete', 'task-continue', 'task-open-folder'];
        eq(sent().filter(m => wanted.includes(m.type)), [
          { type: 'task-run-now', taskId: A },
          { type: 'task-set-active', taskId: A, active: false },
          { type: 'task-set-active', taskId: A, active: true },
          { type: 'task-stop', taskId: A, runId: id },
          { type: 'task-delete', taskId: A },
          { type: 'task-continue', taskId: B, runId: R2 },
          { type: 'task-open-folder', taskId: B },
        ], 'Nachrichten der Knöpfe wie bisher');
        onlyAllowed();
        noLogs();
        """);

    private const string CdSetup = """
        const HINT = 'Der Befehl wechselt den Ordner.\nPasse den Auftrag an.';
        const cdDenial = { tool: 'Bash', detail: 'cd "C:/p/sub" && pwd', command: 'cd "C:/p/sub" && pwd', suggestion: null, rules: [], folderChange: true };
        const npmDenial = { tool: 'Bash', detail: 'npm run build && npx tsc', command: 'npm run build && npx tsc', suggestion: 'Bash(npm *)',
          rules: ['Bash(npm *)', 'Bash(npx *)'], folderChange: false };
        const showRun = f => {
          open();
          stateMsg([task(A, 'A', [run(R1, { state: 'toolDenied' })])]);
          rowEl(`r:${A}:${R1}`).click();
          detailMsg(A, R1, { state: 'toolDenied', ...f });
        };
        const ruleLines = () => byClass(detailEl, 'tk-denial__rule');
        const btnTexts = root => walk(root, n => n.tagName === 'BUTTON').map(n => n.textContent);
        """;

    [Fact]
    public void Ablehnung_zeigt_ganzen_Befehl_und_Regeln() => Check(CdSetup + """
        showRun({ denials: [npmDenial], folderHint: null });
        eq(byClass(detailEl, 'tk-denial__cmd').map(n => [n.tagName, n.textContent]), [['PRE', 'npm run build && npx tsc']], 'ganzer Befehl als Text');
        eq(byClass(detailEl, 'tk-denial__detail').length, 0, 'statt der Kurzfassung');
        eq(ruleLines().length, 1, 'eine Zeile der Regeln');
        eq(walk(ruleLines()[0], n => n.tagName === 'CODE').map(n => n.textContent), ['Bash(npm *)', 'Bash(npx *)'], 'zwei Regeln');
        eq(ruleLines()[0].textContent.startsWith('Vorschläge: '), true, 'mehrere: Vorschläge');
        eq(byClass(detailEl, 'tk-hint').length, 0, 'ohne folderHint kein Kasten');
        """);

    [Fact]
    public void Ein_Vorschlag_und_Ordnerwechsel_mit_Regeln() => Check(CdSetup + """
        showRun({ denials: [{ ...npmDenial, rules: ['Bash(npm *)'] }, { ...npmDenial, folderChange: true }], folderHint: HINT });
        const lines = ruleLines().map(n => n.textContent);
        eq(lines[0].startsWith('Vorschlag: '), true, 'ein Vorschlag');
        eq(lines[1].startsWith('Vorschläge für die übrigen Teile: '), true, 'mit Ordnerwechsel und Regeln');
        """);

    [Fact]
    public void Ordnerwechsel_ohne_Regel() => Check(CdSetup + """
        showRun({ denials: [cdDenial, { ...npmDenial, rules: [], folderChange: false }], folderHint: HINT });
        const lines = ruleLines();
        // Task 14 (P4, bewusst geändert): die Sätze stehen in taskRulesTexts.denial und sagen „Kein enger Vorschlag“ (neben „Breiter erlauben“).
        eq(lines.map(n => n.textContent), [taskRulesTexts.denial.folderNone, taskRulesTexts.denial.none], 'zwei Sätze');
        eq(lines.map(n => n.textContent.startsWith('Kein enger Vorschlag: ')), [true, true], 'enger Vorschlag, nicht „Kein Vorschlag“');
        eq(lines.map(n => n.className.split(' ').includes('tk-denial__rule--none')), [true, true], 'Merkmal none');
        eq(lines.map(n => walk(n, x => x.tagName === 'CODE').length), [0, 0], 'ohne code');
        """);

    // Zeilen unter der Ablehnung (breiter, trotz Regel, Konnektor, Begründung); alles nur als Text.
    [Fact]
    public void Ablehnung_mit_Begruendung_und_trotz_Regel() => Check(CdSetup + """
        const D = taskRulesTexts.denial;
        const notes = () => byClass(detailEl, 'tk-denial__note');
        showRun({ denials: [{ ...npmDenial, coveredBy: 'Bash(*)', connector: true, reason: '<b>x</b>', reasonType: 'rule', broadRules: ['Bash'] }], folderHint: null });
        eq(notes().map(n => n.className.split(' ').filter(c => c.startsWith('tk-denial__note--'))),
          [['tk-denial__note--broader'], ['tk-denial__note--covered'], ['tk-denial__note--reason']], 'drei Zeilen in fester Folge');
        eq(notes().map(n => n.textContent.replace(/[\uE000-\uF8FF]/g, '')), [D.broader + 'Bash', D.covered({ rule: 'Bash(*)' }) + ' ' + D.coveredConnector, D.reason + '<b>x</b>'], 'Texte');
        eq(walk(notes()[0], n => n.tagName === 'CODE').map(n => n.textContent), ['Bash'], 'Regel in code');
        const why = byClass(detailEl, 'tk-denial__reason')[0];
        eq([why.textContent, why.getAttribute('lang'), walk(detailEl, n => n.tagName === 'B').length], ['<b>x</b>', 'en', 0], 'Begründung als Text, lang=en, kein Element');
        eq(walk(notes()[1], n => (n.className || '').includes('tk-sym')).length, 1, 'Symbol vorweg');
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ ...npmDenial, connector: true }] });
        eq(notes().map(n => [n.className.includes('tk-denial__note--connector'), n.textContent.replace(/[\uE000-\uF8FF]/g, '')]), [[true, D.connector]], 'Konnektor allein');
        """);

    [Fact]
    public void Ablehnung_alte_Form_ohne_neue_Felder_hat_keine_Hinweiszeilen() => Check(CdSetup + """
        showRun({ denials: [npmDenial, cdDenial], folderHint: HINT });
        eq(byClass(detailEl, 'tk-denial__note').length, 0, 'keine Zeilen wie in 1.4.0');
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ ...npmDenial, reason: 5, broadRules: [], coveredBy: '', connector: false }] });
        eq(byClass(detailEl, 'tk-denial__note').length, 0, 'leere und falsche Felder zählen nicht');
        """);

    [Fact]
    public void Hinweis_kopieren_sendet_clipboard_write() => Check(CdSetup + """
        showRun({ denials: [cdDenial], folderHint: HINT });
        const box = byClass(detailEl, 'tk-hint')[0];
        eq(box.getAttribute('role'), 'note', 'Kasten');
        eq(byClass(box, 'tk-raw')[0].textContent, HINT, 'Hinweis als Text');
        eq(walk(box, n => n.tagName === 'SUMMARY').map(n => n.textContent), ['Hinweis ansehen'], 'details');
        buttonIn(box, 'Hinweis kopieren').click();
        eq(sent().filter(m => m.type === 'clipboard-write'), [{ type: 'clipboard-write', text: HINT }], 'genau der Hinweis');
        eq(btnTexts(box), ['Kopiert'], 'Knopf zeigt Kopiert');
        """);

    [Fact]
    public void Kopiert_kehrt_zurueck() => Check(CdSetup + """
        showRun({ denials: [cdDenial], folderHint: HINT });
        const box = () => byClass(detailEl, 'tk-hint')[0];
        buttonIn(box(), 'Hinweis kopieren').click();
        advance(1900);
        eq(btnTexts(box()), ['Kopiert'], 'noch nicht');
        advance(100);
        eq(btnTexts(box()), ['Hinweis kopieren'], 'nach 2000 ms zurück');
        // Detail wird neu gezeichnet, während „Kopiert“ steht: kein Fehler, der Zeitgeber endet still
        buttonIn(box(), 'Hinweis kopieren').click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [npmDenial], folderHint: null });
        advance(2500);
        eq(byClass(detailEl, 'tk-hint').length, 0, 'Kasten weg, kein Fehler');
        noLogs();
        """);

    [Fact]
    public void Ohne_folderHint_kein_Kasten() => Check(CdSetup + """
        showRun({ denials: [cdDenial], folderHint: '' });
        eq(byClass(detailEl, 'tk-hint').length, 0, 'leer');
        detailMsg(A, R1, { state: 'toolDenied', denials: [cdDenial] });
        eq(byClass(detailEl, 'tk-hint').length, 0, 'fehlt');
        """);

    [Fact]
    public void Alte_Form_mit_suggestion() => Check(CdSetup + """
        showRun({ denials: [{ tool: 'WebFetch', detail: 'https://example.com', suggestion: 'WebFetch(domain:example.com)' }] });
        eq(byClass(detailEl, 'tk-denial__cmd').length, 0, 'kein Befehl');
        eq(text(detailEl, 'tk-denial__detail'), 'https://example.com', 'Kurzfassung wie heute');
        eq(ruleLines().map(n => n.textContent), ['Vorschlag: WebFetch(domain:example.com)'], 'Vorschlag wie heute');
        eq(byClass(detailEl, 'tk-hint').length, 0, 'kein Kasten');
        """);
}
