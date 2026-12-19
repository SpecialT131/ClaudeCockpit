// TaskFormTests.Englisch.cs – englische Texte des Formulars und der Dialoge (task-form.js, Modul texts/task-form)
// Zweck: das Formular „Neue Aufgabe“, „Bearbeiten“ und „Erlauben und erneut starten“ im
//        englischen Profil ohne deutsche Zeichen, die Rückfrage „Änderungen verwerfen?“ mit den Wörtern des Glossars, der Tag im Monat
//        mit englischer Ordnungszahl, im Deutschen „1.“ … „31.“,
//        und die Uhrzeit im Textfeld, die auch im 12-Stunden-Profil 24 h bleibt (der Hinweis sagt es). Deutsch wortgleich steht in
//        TaskFormTests und TaskFormOptionsTests. Zeitzone Europe/Berlin, Uhr der Tests Mi 2026-10-21 12:10 (Ortszeit).
// Stand: 2026-12-18
namespace ClaudeCockpit.App.JsTests;

public sealed class TaskFormEnglishTests
{
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private const string Helpers = """
        const $ = id => document.getElementById(id);
        const type = (id, value) => { const n = $(id); n.value = value; n.fire('input'); };
        const choose = (id, value) => { const n = $(id); n.value = value; n.fire('change'); };
        const ctrlEnter = target => press(target, 'Enter', { ctrlKey: true });
        const openForm = () => open({ form: api => createTaskForm(api) });
        const german = /[äöüÄÖÜß„“‚‘]/;
        const germanWords = /\b(Aufgabe|Speichern|Abbrechen|Ordner|Werkzeuge|Auftrag|Regel|Verwerfen|bearbeiten|erlaubt|Uhrzeit|Tag)\b/;
        /** Text und Beschriftungen (title, aria-label) aller Knoten unter root. */
        const wordsOf = root => [root.textContent, ...walk(root, n => typeof n.getAttribute === 'function')
          .flatMap(n => [n.getAttribute('title'), n.getAttribute('aria-label')].filter(Boolean))].join('\n');

        """;

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-page.js", "tasks-format.js", "task-form.js",
                "icons.js", "bridge.js", "texts/task-rules.js", "texts/task-review.js", "texts/tasks-page.js", "texts/tasks.js", "texts/task-form.js", "format.js")
            .Check(AgentWindowDom.FakeDom + TasksPageTests.Setup + Helpers + body);

    private static void CheckDe(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-page.js", "tasks-format.js", "task-form.js", "icons.js", "bridge.js",
                "texts/task-rules.js", "texts/task-form.js", "format.js")
            .Check(AgentWindowDom.FakeDom + TasksPageTests.Setup + Helpers + body);

    [Fact]   // Neu, Bearbeiten und Erlauben im englischen Profil ohne deutsche Zeichen, Glossar-Wörter genau
    public void Formular_englisch_ohne_deutsche_Zeichen() => CheckEn("""
        openForm();
        stateMsg([task(A, 'Research', [run(R1, { state: 'toolDenied' })], { allowedTools: ['Read'], prompt: 'Check the situation.', describe: 'daily at 3:00 PM', inheritedMode: 'for you: Ask (nothing set)' })]);
        newButton.click();
        eq($('tk-f-title').textContent, 'New task', 'Titel Neu');
        eq([$('tk-f-save').textContent, $('tk-f-cancel').textContent], ['Save', 'Cancel'], 'Knöpfe');
        eq(formEl.textContent.includes('Ctrl+Enter saves · Esc cancels'), true, 'Tasten');
        eq(walk($('tk-f-panel'), n => n.tagName === 'H3').map(n => n.textContent), ['Task', 'Schedule', 'Claude', 'Limits and notifications'], 'Gruppen');
        eq(walk($('tk-f-panel'), n => n.tagName === 'LABEL' && n.className.includes('ffield__label')).map(n => n.textContent).filter(Boolean).slice(0, 8),
           ['Name', 'Prompt', 'Folder', 'Type', 'from time', 'Time(s)', 'Day of month', 'Start date (empty = today)'], 'Beschriftungen');
        eq(walk($('tk-f-panel'), n => n.tagName === 'LEGEND').map(n => n.textContent), ['Schedule', 'Weekdays', 'Permission mode'], 'Legenden');
        eq($('tk-f-workdays').textContent, 'weekdays', 'werktags');
        eq($('tk-f-workdays').getAttribute('title'), 'Select Monday to Friday', 'Titel von werktags');
        eq(wordsOf($('tk-f-panel')).includes('Also notify when done'), true, 'Auch melden, wenn fertig');
        eq(german.test(wordsOf($('tk-f-panel'))), false, 'Neu ohne deutsches Zeichen: ' + wordsOf($('tk-f-panel')));
        eq(germanWords.test(wordsOf($('tk-f-panel'))), false, 'Neu ohne deutsches Wort');
        // Rückfrage mit den Wörtern des Glossars
        type('tk-f-name', 'Draft');
        press($('tk-f-name'), 'Escape');
        eq([$('tk-f-discard-title').textContent, $('tk-f-discard-text').textContent, $('tk-f-discard-yes').textContent, $('tk-f-discard-no').textContent],
           ['Discard changes?', 'Your entries in this form will be lost.', 'Discard', 'Keep editing'], 'Rückfrage');
        $('tk-f-discard-yes').click();
        eq(formEl.hidden, true, 'verworfen');
        // Bearbeiten
        rowEl('t:' + A).click();
        editButton.click();
        eq($('tk-f-title').textContent, 'Edit task "Research"', 'Titel Bearbeiten');
        eq(german.test(wordsOf($('tk-f-panel'))), false, 'Bearbeiten ohne deutsches Zeichen');
        press($('tk-f-name'), 'Escape');
        eq(formEl.hidden, true, 'ohne Änderung ohne Rückfrage');
        // Erlauben und erneut starten
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [
          { tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' },
          { tool: 'Read', detail: null, suggestion: 'Read' }] });
        buttonIn(detailEl, 'Allow and run again…').click();
        eq($('tk-a-title').textContent, 'Allow and run again', 'Titel Erlauben');
        eq($('tk-a-task').textContent, 'Task "Research"', 'Aufgabe');
        eq([0, 1].map(i => $('tk-a-rule-' + i + '-from').textContent), ['denied: WebFetch · example.com', 'denied: Read · already allowed'], 'Herkunft');
        eq($('tk-a-known').textContent, 'Already allowed: Read', 'schon erlaubt');
        eq([$('tk-a-apply').textContent, $('tk-a-take-0').getAttribute('aria-label'), $('tk-a-rule-1').getAttribute('aria-label')],
           ['Adopt and run again', 'Adopt rule 1', 'Rule 2'], 'Knöpfe und Beschriftungen');
        eq(german.test(wordsOf($('tk-a-panel'))), false, 'Erlauben ohne deutsches Zeichen: ' + wordsOf($('tk-a-panel')));
        eq(germanWords.test(wordsOf($('tk-a-panel'))), false, 'Erlauben ohne deutsches Wort');
        $('tk-a-apply').click();
        host('task-rule-hints', { hints: [{ rule: 'WebFetch(domain:example.com)', codes: [], broad: false }, { rule: 'Read', codes: [], broad: false }] });
        eq(banners.textContent.includes('"Allow and run again" requested for "Research".'), true, 'Meldung: ' + banners.textContent);
        """);

    [Fact]   // der Verbraucher von ordinalDay ist die Auswahl „Tag im Monat“
    public void Tag_im_Monat_englisch_Ordnungszahl() => CheckEn("""
        openForm();
        stateMsg([task(A, 'Research', [], { describe: 'daily at 3:00 PM', inheritedMode: 'for you: Ask (nothing set)' })]);
        newButton.click();
        choose('tk-f-kind', 'monthly');
        const options = walk($('tk-f-dayOfMonth'), n => n.tagName === 'OPTION').map(n => n.textContent);
        eq(options.length, 32, '31 Tage und letzter Tag');
        eq([1, 2, 3, 4, 11, 12, 13, 21, 22, 23, 31].map(n => options[n - 1]),
           ['1st', '2nd', '3rd', '4th', '11th', '12th', '13th', '21st', '22nd', '23rd', '31st'], 'Ordnungszahlen');
        eq(options[31], 'last day', 'letzter Tag');
        eq(walk($('tk-f-dayOfMonth'), n => n.tagName === 'OPTION').map(n => n.getAttribute('value')).slice(0, 2), ['1', '2'], 'Werte bleiben Zahlen');
        eq(walk($('tk-f-panel'), n => n.tagName === 'LABEL').some(n => n.textContent === 'Day of month'), true, 'Beschriftung');
        eq($('tk-f-dayOfMonth-hint').textContent, 'If the day does not exist in a month, the last day applies.', 'Hinweis');
        """);

    [Fact]
    public void Tag_im_Monat_deutsch_wie_bisher() => CheckDe("""
        openForm();
        stateMsg([task(A, 'Erste')]);
        newButton.click();
        choose('tk-f-kind', 'monthly');
        const options = walk($('tk-f-dayOfMonth'), n => n.tagName === 'OPTION').map(n => n.textContent);
        eq(options.slice(0, 3), ['1.', '2.', '3.'], 'Anfang');
        eq([options[10], options[30], options[31]], ['11.', '31.', 'letzter Tag'], 'Ende');
        eq($('tk-f-title').textContent, 'Neue Aufgabe', 'Titel');
        eq($('tk-f-workdays').textContent, 'werktags', 'werktags');
        """);

    [Fact]   // die Eingabe der Uhrzeiten bleibt 24 h, auch im 12-Stunden-Profil; der Hinweis sagt es
    public void Uhrzeit_bleibt_24_Stunden_mit_Hinweis() => CheckEn("""
        openForm();
        stateMsg([task(A, 'Research', [], { describe: 'daily at 3:00 PM', inheritedMode: 'for you: Ask (nothing set)' })]);
        newButton.click();
        eq($('tk-f-times-hint').textContent.includes('24-hour'), true, 'Hinweis nennt 24 h: ' + $('tk-f-times-hint').textContent);
        eq($('tk-f-times-hint').textContent, 'one or more, 24-hour, e.g. 09:00 or 09:00, 15:00', 'Wortlaut');
        type('tk-f-name', 'Evening check');
        type('tk-f-prompt', 'Check the situation please.');
        type('tk-f-folder', 'C:\\p');
        type('tk-f-times', '15:30');
        ctrlEnter($('tk-f-name'));
        const save = last('task-save');
        eq(save !== undefined && save !== null, true, 'gesendet: ' + wordsOf($('tk-f-panel')));
        eq(save.task.schedule.times, ['15:30'], '15:30 gilt');
        eq(german.test(wordsOf($('tk-f-panel'))), false, 'ohne deutsches Zeichen');
        """);
}
