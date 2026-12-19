// TasksPageTests.Englisch.cs – englische Texte des Fensters „Aufgaben“ (Teildatei von TasksPageTests)
// Zweck: die Seite mit Zustand, Wartend und Lauf-Detail im englischen Profil ohne deutsche
//        Zeichen, die Wörter der Knöpfe nach Glossar und der Fokus nach
//        data-act. Deutsch wortgleich steht in TasksPageTests. Zeitzone Europe/Berlin, 12-Stunden-Profil.
// Stand: 2026-12-19
namespace ClaudeCockpit.App.JsTests;

public sealed partial class TasksPageTests
{
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-page.js", "tasks-format.js", "icons.js", "bridge.js",
                "texts/task-review.js", "texts/task-rules.js", "texts/tasks-page.js", "texts/tasks.js")
            .Check(AgentWindowDom.FakeDom + Setup + body);

    [Fact]   // Seite mit Zustand, wartendem Lauf und Lauf-Detail (ohne Formular) ohne deutsche Zeichen
    public void Seite_englisch_ohne_deutsche_Zeichen() => CheckEn("""
        const german = /[äöüÄÖÜß„“]/;
        const en = (id, name, runs = [], f = {}) => task(id, name, runs, { prompt: 'Check the situation.', describe: 'daily at 3:00 PM',
          inheritedMode: 'for you: Ask (nothing set)', ...f });
        const everything = () => [runnerEl.textContent, noteEl.textContent, warningsEl.textContent, tree.textContent, detailEl.textContent,
          ...[runNowButton, editButton, pauseButton, deleteButton, stopButton].map(b => b.textContent + '|' + (b.getAttribute('title') ?? ''))].join('\n');
        open();
        eq(detailEl.textContent, 'Loading tasks…', 'vor dem Stand');
        stateMsg([en(A, 'Research', [run(R1, { state: 'toolDenied', seen: false, summary: 'Short' }), run(null, { state: 'waiting', manual: true, started: null, ended: null, durationMs: null, costUsd: null, summary: null })]),
          en(B, 'Mail')], { runner: 'none', warnings: ['unreadable entry'] });
        eq(text(warningsEl, 'tk-line__words'), 'Task file: unreadable entry', 'Warnung der Aufgaben-Datei');
        eq(runnerEl.textContent.startsWith('No Cockpit is running tasks'), true, 'Ausführer: ' + runnerEl.textContent);
        eq(detailEl.textContent.includes('Check the situation.'), true, 'Auftrag als Text');
        eq(walk(detailEl, n => n.tagName === 'DT').map(n => n.textContent),
          ['Schedule', 'Folder', 'Permission', 'Allowed tools', 'Model', 'Effort', 'Budget limit', 'Time limit', 'Notice when done'], 'Angaben der Aufgabe');
        eq(walk(detailEl, n => n.tagName === 'DD').map(n => n.textContent).slice(2), ['Like your sessions – for you: Ask (nothing set)', 'none of its own',
          "Claude's default", 'Default', 'no limit', '30 min', 'no'], 'Werte');
        eq(text(detailEl, 'tk-dsec__title'), 'Prompt', 'Abschnitt Auftrag');
        eq(plainWords(buttonIn(detailEl, 'Folder')?.textContent ?? ''), 'Folder', 'Ordner');
        eq(buttonIn(detailEl, 'Folder').getAttribute('title'), "Show the task's folder in Explorer", 'Titel von Ordner');
        eq([runNowButton, editButton, pauseButton, deleteButton, stopButton].map(b => plainWords(b.textContent)), ['', '', 'Pause', '', ''], 'Pausieren');
        stateMsg([en(A, 'Research', [run(R1, { state: 'toolDenied', seen: false, summary: 'Short' })], { active: false }), en(B, 'Mail')], { runner: 'none' });
        eq(plainWords(pauseButton.textContent), 'Activate', 'Aktivieren');
        eq(noteEl.hidden, false, 'Hinweis ohne Ausführer');
        eq(german.test(noteEl.textContent), false, 'Hinweis ohne Deutsch: ' + noteEl.textContent);
        // wartender Lauf
        stateMsg([en(A, 'Research', [run(R1, { state: 'toolDenied', seen: false, summary: 'Short' }), run(null, { state: 'waiting', manual: true, started: null, ended: null, durationMs: null, costUsd: null, summary: null })]),
          en(B, 'Mail')]);
        rowEl('w:' + A + ':0').click();
        eq(text(detailEl, 'tk-dtitle'), 'Research · manually', 'Titel des wartenden Laufs');
        eq(text(detailEl, 'tk-muted'), 'The run is waiting in the queue; only one run goes at a time.', 'Warteschlange');
        eq(walk(detailEl, n => n.tagName === 'DT').map(n => n.textContent), ['Started'], 'Angabe');
        // Lauf-Detail
        rowEl(`r:${A}:${R1}`).click();
        eq(text(detailEl, 'tk-muted'), 'Loading the run…', 'lädt');
        detailMsg(A, R1, { state: 'toolDenied', resultText: 'All good.', errorText: 'Boom', claudeError: 'stderr text',
          denials: [{ tool: 'WebFetch', detail: 'https://example.com', suggestion: 'WebFetch(domain:example.com)' }],
          mcpServers: [{ name: 'claude.ai Gmail', status: 'needs-auth' }] });
        eq(byClass(detailEl, 'tk-dsec__title').map(n => n.textContent), ['Denied tools (1)', 'Error message', 'Message from Claude', 'Result', 'MCP servers'], 'Abschnitte');
        eq(text(detailEl, 'tk-mcp__summary'), '1 MCP server · 1 sign-in needed', 'MCP');
        eq(['Allow and run again…', 'Resume conversation', 'Folder'].map(l => buttonIn(detailEl, l) !== null), [true, true, true], 'Knöpfe im Lauf-Detail');
        eq(german.test(everything()), false, 'kein deutsches Zeichen: ' + everything());
        // leeres Ergebnis (zuvor: Aufruf ohne Prüfung)
        detailMsg(A, R1, { state: 'done', resultText: '' });
        eq(text(detailEl, 'tk-muted'), 'No result text.', 'leeres Ergebnis');
        eq(german.test(everything()), false, 'kein deutsches Zeichen bei leerem Ergebnis: ' + everything());
        // Rückfrage und Meldungen
        rowEl('t:' + A).click();
        deleteButton.click();
        eq([confirmTitle.textContent, confirmEl.hidden], ['Delete task "Research"?', false], 'Rückfrage');
        eq(german.test(confirmText.textContent), false, 'Text der Rückfrage');
        """);

    [Fact]   // Wörter des Moduls stehen in beiden Sprachen auf demselben Platz (Knöpfe, Tasten, Rückfall im Wort)
    public void Textmodul_Gruppen_und_Wörter_englisch() => CheckEn("""
        eq([tasksPageTexts.actions.runNow, tasksPageTexts.actions.stop, tasksPageTexts.actions.edit, tasksPageTexts.actions.pause,
            tasksPageTexts.actions.resume, tasksPageTexts.actions.remove, tasksPageTexts.head.newTask],
          ['Run now', 'Stop', 'Edit', 'Pause', 'Activate', 'Delete…', 'New task'], 'Knöpfe nach Glossar (wie runner.noteNone)');
        eq(tasksTexts.runner.noteNone.includes('"Run now" and "Stop"'), true, 'noteNone nennt dieselben Knöpfe');
        eq(tasksPageTexts.keys.ctrlEnter, 'Ctrl+Enter', 'Taste');
        eq(tasksPageTexts.keys.del, 'Del', 'Taste Entf');
        eq([TASKS_PAGE_TEXTS.create, TASKS_PAGE_TEXTS.runRequested('A'), TASKS_PAGE_TEXTS.selectionGone], ['Create a new task', 'Run of "A" requested.', null], 'TASKS_PAGE_TEXTS');
        """);
}
