// TaskFormOptionsTests.cs – Tests der Optionen von task-form.js für den Bereich „Aufgaben“ der Zentrale
// Stand: 2026-12-13
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class TaskFormOptionsTests
{
    private const string Setup = """
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const sent = () => posted.map(j => JSON.parse(j));
        const last = type => sent().filter(m => m.type === type).slice(-1)[0] ?? null;
        const count = type => sent().filter(m => m.type === type).length;
        const $ = id => document.getElementById(id);
        const press = (target, key, f = {}) => target.fire('keydown', { type: 'keydown', key, repeat: false, ctrlKey: false, altKey: false,
          shiftKey: false, metaKey: false, isComposing: false, keyCode: 0, ...f });
        const type = (id, value) => { const n = $(id); n.value = value; n.fire('input'); };
        const chips = id => walk($(id), n => n.tagName === 'BUTTON');

        // Zentrale im Kleinen: Band und Liste außerhalb, im Bereich das Detail und daneben der Platz des Formulars.
        const app = node('div', 'app');
        const band = node('section', 'band');
        const bandButton = node('button', 'band-button', 'wb-btn');
        band.append(bandButton);
        const list = node('section', 'list');
        const area = node('div', 'area');
        const detail = node('section', 'detail');
        const slot = node('div', 'slot');
        slot.hidden = true;
        area.append(detail, slot);
        app.append(band, list, area);
        document.body.append(app);

        const R1 = '20261021-090000';
        const taskOf = (id, name, f = {}) => ({ id, name, prompt: 'Prüfe die Lage.', folder: 'C:\\p',
          schedule: { kind: 'daily', interval: 1, times: ['09:00'] }, model: null, effort: null, approval: 'inherit', allowedTools: [],
          maxBudgetUsd: null, maxMinutes: 30, toastOnDone: false, active: true, describe: 'täglich um 09:00', nextRuns: [],
          inheritedMode: null, claudeChangedAt: null, needsReview: false, runs: [], ...f });
        let st = { runner: 'self', nextRun: null, warnings: [], cockpitFolder: 'C:\\Cockpit', suggestions: { models: [], efforts: [] },
          tasks: [taskOf('0000000a', 'Erste', { folder: 'C:\\Andere' })] };
        const notices = [];
        const make = (extra = {}) => createTaskForm({ send: (t, f) => bridge.send(t, f), on: (t, h) => bridge.on(t, h), doc: document,
          container: slot, notice: text => notices.push(text), state: () => st, selectTask: () => {}, focusHome: () => {},
          now: () => Date.now(), ...extra });
        const denied = { taskId: '0000000a', runId: R1, state: 'toolDenied',
          denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] };

        """;

    private static void Check(bool mit, string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "task-form.js", "icons.js", "bridge.js")
            .Check(AgentWindowDom.FakeDom + Setup + "const MIT = " + (mit ? "true" : "false") + ";\n" + body);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void inline_ohne_deckende_Ebene_mit_inertTargets(bool mit) => Check(mit, """
        focusEvents = true;
        if (MIT) list.setAttribute('inert', ''); // schon gesperrt: bleibt es nach dem Schließen
        const form = make(MIT ? { inline: true, inertTargets: () => [band, list, area, slot, null] } : {});
        form.open({ mode: 'new' });
        const panel = $('tk-f-panel');
        eq([panel.getAttribute('role'), panel.getAttribute('aria-modal'), panel.getAttribute('aria-labelledby')],
           MIT ? ['region', null, 'tk-f-title'] : ['dialog', 'true', 'tk-f-title'], 'Fläche statt Dialog');
        eq([band.getAttribute('inert'), detail.getAttribute('inert'), area.getAttribute('inert'), slot.getAttribute('inert')],
           MIT ? ['', null, null, null] : [null, '', null, null], 'gesperrt: die Ziele statt der Geschwister; nie der Platz oder was ihn enthält');
        eq([band.dataset.formDim, list.dataset.formDim, detail.dataset.formDim], MIT ? ['true', undefined, undefined] : [undefined, undefined, undefined],
           'gedimmt nur, was das Formular sperrt');
        eq(slot.hidden, false, 'Platz offen');
        const name = $('tk-f-name');
        const cancel = $('tk-f-save'); // der letzte Knopf im Fuß
        cancel.focus();
        press(cancel, 'Tab');
        eq(document.activeElement === name, true, 'Tab läuft im Formular um');
        bandButton.focus();
        eq(slot.contains(document.activeElement), true, 'Fokus außerhalb kehrt zurück');
        press(name, 'Escape');
        eq([slot.hidden, band.getAttribute('inert'), band.dataset.formDim, detail.getAttribute('inert'), list.getAttribute('inert')],
           [true, null, undefined, null, MIT ? '' : null], 'zu: frei; schon Gesperrtes bleibt gesperrt');
        form.open({ mode: 'allow', task: st.tasks[0], detail: denied });
        eq([$('tk-a-panel').getAttribute('role'), $('tk-a-panel').getAttribute('aria-modal')], MIT ? ['region', null] : ['dialog', 'true'],
           'auch „Erlauben …“');
        type('tk-a-rule-0', 'WebSearch');
        press($('tk-a-rule-0'), 'Escape');
        eq([$('tk-f-discard').getAttribute('role'), $('tk-f-discard').getAttribute('aria-modal'), $('tk-f-discard').hidden],
           ['alertdialog', 'true', false], 'die Rückfrage bleibt ein modaler Dialog');
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void new_mit_folder_vor_cockpitFolder(bool mit) => Check(mit, """
        const form = make();
        form.open(MIT ? { mode: 'new', folder: 'D:\\Ziel' } : { mode: 'new' });
        eq([$('tk-f-folder').value, last('task-preview').folder], MIT ? ['D:\\Ziel', 'D:\\Ziel'] : ['C:\\Cockpit', 'C:\\Cockpit'],
           'Ordner und Vorschau');
        press($('tk-f-name'), 'Escape');
        form.open({ mode: 'new', folder: '' });
        eq($('tk-f-folder').value, 'C:\\Cockpit', 'leerer Ordner: der des Cockpits');
        press($('tk-f-name'), 'Escape');
        st = { ...st, cockpitFolder: '' };
        form.open(MIT ? { mode: 'new', folder: 'D:\\Ziel' } : { mode: 'new' });
        eq($('tk-f-folder').value, MIT ? 'D:\\Ziel' : '', 'Zentrale ohne Ordner des Cockpits');
        press($('tk-f-name'), 'Escape');
        form.open({ mode: 'edit', task: st.tasks[0], folder: 'D:\\Ziel' });
        eq($('tk-f-folder').value, 'C:\\Andere', '„Ändern“ behält den Ordner der Aufgabe');
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void folderChips_ersetzen_die_Vorschlaege(bool mit) => Check(mit, """
        let asked = null;
        let offer = [{ label: 'Mein Projekt', folder: 'F:\\Meine Projekte\\Mein Projekt' }, { label: 'Homepage', folder: 'F:\\Homepage' }];
        const form = make(MIT ? { folderChips: s => { asked = s; return offer; } } : {});
        form.open({ mode: 'new' });
        eq(chips('tk-f-folder-chips').map(n => n.textContent), MIT ? ['Mein Projekt', 'Homepage'] : ['C:\\Andere'], 'Vorschläge');
        eq(asked === st, MIT, 'bekommt den Stand');
        eq(chips('tk-f-folder-chips')[0].getAttribute('title'), MIT ? '„F:\\Meine Projekte\\Mein Projekt“ übernehmen' : '„C:\\Andere“ übernehmen',
           'Titel nennt den Ordner');
        chips('tk-f-folder-chips')[0].click();
        eq($('tk-f-folder').value, MIT ? 'F:\\Meine Projekte\\Mein Projekt' : 'C:\\Andere', 'übernommen');
        press($('tk-f-name'), 'Escape');
        $('tk-f-discard-yes').click();
        offer = [{ label: '', folder: 'X:\\Leer' }, { label: 'Ohne Ordner', folder: '' }, null];
        form.open({ mode: 'new' });
        eq(chips('tk-f-folder-chips').map(n => n.textContent), MIT ? ['X:\\Leer'] : ['C:\\Andere'], 'ohne Beschriftung der Ordner; ohne Ordner kein Chip');
        press($('tk-f-name'), 'Escape');
        offer = [];
        form.open({ mode: 'new' });
        eq($('tk-f-folder-chips').hidden, MIT, 'leere Liste: keine Chips');
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void look_Gruppen_Tastentext_und_Zeilenhinweis(bool mit) => Check(mit, """
        eq(FORM_GROUPS.map(g => [g.title, g.fields]), [['Aufgabe', ['name', 'prompt', 'folder']], ['Takt', ['schedule']],
          ['Claude', ['model', 'effort', 'approval', 'allowedTools']], ['Grenzen und Meldungen', ['maxBudgetUsd', 'maxMinutes', 'toastOnDone', 'active']]],
          'vier Gruppen nach Nachtrag 4.8');
        const look = { lineHint: 'Eingabe beginnt eine neue Zeile.',
          keysText: { save: 'Strg+Eingabe speichert · Esc bricht ab', allow: 'Strg+Eingabe übernimmt · Esc bricht ab' } };
        const form = make(MIT ? { look } : {});
        form.open({ mode: 'new' });
        const groups = byClass(slot, 'tk-fgroup');
        const fieldsIn = root => walk(root, n => 'field' in n.dataset).map(n => n.dataset.field);
        eq(groups.map(g => [text(g, 'tk-fgroup__title'), fieldsIn(g)]), FORM_GROUPS.map(g => [g.title, g.fields]), 'Felder in vier Gruppen, auch ohne Option');
        {
          eq(groups.map(g => [g.getAttribute('role'), g.getAttribute('aria-labelledby') === one(g, 'tk-fgroup__title').getAttribute('id')]),
             [['group', true], ['group', true], ['group', true], ['group', true]], 'Gruppen mit Namen');
        }
        eq(fieldsIn(slot), ['name', 'prompt', 'folder', 'schedule', 'model', 'effort', 'approval', 'allowedTools', 'maxBudgetUsd', 'maxMinutes',
          'toastOnDone', 'active'], 'Felder in der Folge des Fensters');
        eq(text($('tk-f-panel'), 'tk-fhead__keys'), MIT ? 'Strg+Eingabe speichert · Esc bricht ab' : 'Strg+Enter speichert · Esc bricht ab',
           'Tastentext des Formulars');
        eq($('tk-f-prompt-hint').textContent.endsWith('höchstens 8000 Zeichen. ' + (MIT ? 'Eingabe beginnt eine neue Zeile.' : 'Enter beginnt eine neue Zeile.')),
           true, 'Zeilenhinweis');
        press($('tk-f-name'), 'Enter', { ctrlKey: true });
        eq([$('tk-f-name-error').hidden, document.activeElement === $('tk-f-name'), count('task-save')], [false, true, 0],
           'Gruppen ändern die Regeln nicht');
        press($('tk-f-name'), 'Escape');
        form.open({ mode: 'allow', task: st.tasks[0], detail: denied });
        eq(text($('tk-a-panel'), 'tk-fhead__keys'), MIT ? 'Strg+Eingabe übernimmt · Esc bricht ab' : 'Strg+Enter übernimmt · Esc bricht ab',
           'Tastentext von „Erlauben …“ (Pre-flight K-11)');
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void look_reviewLock_Wortlaut(bool mit) => Check(mit, """
        const CENTRAL = 'Erst den Auftrag prüfen (eigener Satz der Zentrale im Test).'; // 11B: die Zentrale nutzt entry.lock; der Test hält nur fest, dass look.reviewLock gilt
        const WINDOW = 'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.';
        st = { ...st, tasks: [taskOf('0000000a', 'Erste', { needsReview: true, claudeChangedAt: '2026-10-21T12:05:12+02:00', active: false })] };
        const form = make(MIT ? { look: { reviewLock: CENTRAL } } : {});
        form.open({ mode: 'allow', task: st.tasks[0], detail: denied });
        const want = MIT ? CENTRAL : WINDOW;
        eq([$('tk-a-lock').textContent, $('tk-a-apply').getAttribute('title'), $('tk-a-apply').getAttribute('aria-disabled')], [ICONS.warn + ' ' + want, want, 'true'],
           'Wortlaut der Sperre');
        $('tk-a-apply').click();
        eq(count('task-allow'), 0, 'gesperrt sendet nichts');
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void look_Klassen_Symbole_und_Texte(bool mit) => Check(mit, """
        // Präfix nach der Regel des Plans (Bereich: .wb-tform…; Review K-4), Knopfklassen je Rolle (Nachtrag 4.8; Review K-3).
        const look = { classPrefix: 'wb-tform-', buttonClass: 'wb-btn', chipClass: 'wb-chip', textButtonClass: 'wb-linkbtn',
          confirmClass: 'wb-glass',
          texts: { folderLabel: 'Projekte:',
            ruleFrom: item => `aus: ${item.from.map(f => f.split(' · ')[0]).join(', ')}` } };
        const form = make(MIT ? { look } : {});
        form.open({ mode: 'edit', task: st.tasks[0] });
        eq($('tk-f-title').textContent, 'Aufgabe „Erste“ bearbeiten', 'Titel (Standard)');
        eq([$('tk-f-save').className, $('tk-f-cancel').className], MIT ? ['wb-btn wb-btn--primary', 'wb-btn'] : ['button button--primary', 'button'],
           'Knöpfe');
        eq([$('tk-f-workdays').className, chips('tk-f-folder-chips')[0].className],
           MIT ? ['wb-linkbtn wb-tform-fsmall', 'wb-chip wb-tform-fchip'] : ['button tk-fsmall', 'button tk-fchip'], 'Textknopf und Chip je Rolle');
        eq([$('tk-f-panel').className, $('tk-f-name').className, $('tk-f-folder').className],
           MIT ? ['wb-tform-fpanel', 'wb-tform-finput', 'wb-tform-finput wb-tform-finput--mono'] : ['tk-fpanel', 'tk-finput', 'tk-finput tk-finput--mono'],
           'Präfix');
        eq(walk(slot, n => n.className.split(' ').some(c => c.startsWith('tk-'))).length === 0, MIT, 'mit Präfix keine Klasse „tk-“');
        eq(walk(slot, n => n.className.split(' ').some(c => c === 'button' || c === 'button--primary')).length === 0, MIT, 'mit Knopfklassen kein „button“');
        eq(byClass(slot, MIT ? 'wb-tform-fchips__label' : 'tk-fchips__label')[0].textContent, MIT ? 'Projekte:' : 'Ordner anderer Aufgaben:',
           'Vorsatz der Ordner-Chips (texts.folderLabel)');
        const warn = $('tk-f-folder-hint');
        eq([warn.textContent, warn.childNodes[0].className],
          [ICONS.warn + ' Läufe vertrauen diesem Ordner ohne Nachfrage.', 'wb-icon'], 'Warnung mit Symbol');
        type('tk-f-name', '');
        press($('tk-f-name'), 'Enter', { ctrlKey: true });
        eq($('tk-f-name-error').textContent, ICONS.error + ' Der Name fehlt.', 'Fehler mit Symbol');
        press($('tk-f-name'), 'Escape');
        eq([$('tk-f-discard').hidden, $('tk-f-discard').children[0].className], [false, MIT ? 'wb-tform-confirm__box wb-glass' : 'tk-confirm__box'],
           'Rückfrage „Änderungen verwerfen?“ als Glas (Pre-flight K-11)');
        $('tk-f-discard-yes').click();
        form.open({ mode: 'allow', task: st.tasks[0], detail: denied });
        eq([$('tk-a-add').textContent, $('tk-a-add').className, $('tk-a-rule-0-from').textContent],
           MIT ? ['Weitere Regel', 'wb-linkbtn wb-tform-fsmall', 'aus: WebFetch'] : ['Weitere Regel', 'button tk-fsmall', 'abgelehnt: WebFetch · example.com'],
           'Texte und Textknopf von „Erlauben …“');
        $('tk-a-take-0').checked = false;
        $('tk-a-take-0').fire('change');
        $('tk-a-apply').click();
        eq($('tk-a-notice').textContent.startsWith(ICONS.warn + ' '), true, 'Hinweis mit Symbol');
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void onClosed_und_cancelFirst(bool mit) => Check(mit, """
        // Plan 7b, Task 8 (Zentrale): api.onClosed meldet das Schließen, bevor der Fokus zurückgeht (der Bereich zeigt dann das Detail
        // wieder, sonst fände der Fokus „Bearbeiten“ nicht); look.cancelFirst stellt „Abbrechen“ vor die Hauptaktion (Nachtrag 4.8, Fuß).
        const seen = [];
        const back = node('button', 'back');
        detail.append(back);
        const form = make(MIT ? { onClosed: () => seen.push(['zu', document.activeElement === back, slot.hidden]) } : {});
        back.focus();
        form.open({ mode: 'new' });
        eq(walk($('tk-f-panel'), n => n.tagName === 'FOOTER')[0].children.map(b => b.id), ['tk-f-cancel', 'tk-f-save'],
           'Folge im Fuß');
        form.open({ mode: 'allow', task: st.tasks[0], detail: denied });
        eq(seen, [], 'ein zweites open bei offenem Formular schließt nicht');
        press($('tk-f-name'), 'Escape');
        eq([seen, document.activeElement === back], [MIT ? [['zu', false, true]] : [], true], 'onClosed vor der Rückgabe des Fokus, einmal');
        form.open({ mode: 'allow', task: st.tasks[0], detail: denied });
        eq(walk($('tk-a-panel'), n => n.tagName === 'FOOTER')[0].children.map(b => b.id), ['tk-a-cancel', 'tk-a-apply'],
           'auch „Erlauben …“');
        $('tk-a-apply').click();
        // Aufgaben-Freigaben, Task 12B (Ruling P3): denied ohne hints – erst task-rule-check, task-allow nach der Antwort.
        eq([seen.length, count('task-allow'), last('task-rule-check')], [MIT ? 1 : 0, 0, { type: 'task-rule-check', rules: ['WebFetch(domain:example.com)'] }],
           'erst die Regelhinweise, noch offen');
        bridge.receive(JSON.stringify({ type: 'task-rule-hints', hints: [{ rule: 'WebFetch(domain:example.com)', codes: [], broad: false }] }));
        eq([seen.length, count('task-allow')], [MIT ? 2 : 0, 1], 'Übernehmen schließt ebenfalls mit onClosed');
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void errorFirst_chipPressed_und_allowIntro(bool mit) => Check(mit, """
        // Fix-Runde 1 von Task 8 (UX K2, K3, K4): Fehler vor dem Hinweis, gewählter Vorschlag, eigener Satz über „Erlauben …“.
        const INTRO = 'Eigener Satz über den Regeln.';
        const form = make({ folderChips: () => [{ label: 'P', folder: 'C:\\p' }, { label: 'Q', folder: 'D:\\q' }],
          ...(MIT ? { look: { texts: { allowIntro: INTRO } } } : {}) });
        form.open({ mode: 'new', folder: 'C:\\p' });
        const kids = id => $(id).parentNode.children.map(n => n.id || n.tagName);
        eq(kids('tk-f-prompt'), ['LABEL', 'tk-f-prompt', 'tk-f-prompt-error', 'tk-f-prompt-hint'],
           'Fehler direkt unter dem Feld');
        const box = $('tk-f-toastOnDone').parentNode.parentNode;
        eq(box.children.map(n => n.id || n.tagName), ['LABEL', 'tk-f-toastOnDone-error', 'tk-f-toastOnDone-hint'],
           'auch am Kontrollkästchen');
        const pressed = () => chips('tk-f-folder-chips').map(b => b.getAttribute('aria-pressed'));
        eq(pressed(), ['true', 'false'], 'der eingetragene Ordner ist gewählt');
        type('tk-f-folder', 'd:\\Q\\');
        eq(pressed(), ['false', 'true'], 'beim Tippen nachgeführt (ohne Groß-/Kleinschreibung und Schlusstrenner)');
        type('tk-f-name', 'Neu');
        $('tk-f-save').click();
        eq($('tk-f-prompt').getAttribute('aria-describedby'), 'tk-f-prompt-error tk-f-prompt-hint',
           'aria-describedby nennt den Fehler zuerst');
        press($('tk-f-name'), 'Escape');
        if (!$('tk-f-discard').hidden) $('tk-f-discard-yes').click();
        form.open({ mode: 'allow', task: st.tasks[0], detail: denied });
        const intro = walk($('tk-a-panel'), n => n.className === 'tk-fintro')[0];
        eq(intro.textContent, MIT ? INTRO : 'Claude hat diese Werkzeuge abgelehnt. Prüfe die vorgeschlagenen Regeln und passe sie an – '
          + 'erst „Übernehmen und erneut starten“ trägt die gewählten bei „Erlaubte Werkzeuge“ der Aufgabe ein und reiht einen neuen Lauf ein.', 'Einleitung');
        """);

    // Die sieben Optionen groups, symbols, iconClass, errorFirst, chipPressed, cancelFirst und texts.editTitle
    // gibt es nicht mehr – ihr Wert ist Standard; wer sie übergibt, ändert nichts.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Entfallene_Optionen_wirken_nicht_mehr(bool mit) => Check(mit, """
        const old = { groups: [], symbols: { warn: 'W', error: 'E', info: 'I' }, iconClass: 'x', errorFirst: false, chipPressed: false,
          cancelFirst: false, texts: { editTitle: name => `Alt ${name}` } };
        const form = make(MIT ? { look: old } : {});
        form.open({ mode: 'edit', task: st.tasks[0] });
        const kind = (id, cls) => walk($(id), n => n.className === cls);
        eq($('tk-f-title').textContent, 'Aufgabe „Erste“ bearbeiten', 'Titel');
        eq(byClass(slot, 'tk-fgroup').length, 4, 'vier Gruppen');
        eq(walk($('tk-f-panel'), n => n.tagName === 'FOOTER')[0].children.map(b => b.id), ['tk-f-cancel', 'tk-f-save'], 'Abbrechen zuerst');
        eq($('tk-f-prompt').parentNode.children.map(n => n.id || n.tagName), ['LABEL', 'tk-f-prompt', 'tk-f-prompt-error', 'tk-f-prompt-hint'], 'Fehler zuerst');
        eq(chips('tk-f-folder-chips').map(b => b.getAttribute('aria-pressed')), ['true'], 'Chips tragen aria-pressed (der Ordner der Aufgabe ist gewählt)');
        const warn = kind('tk-f-folder-hint', 'wb-icon');
        eq([warn.length, warn[0].textContent], [1, ICONS.warn], 'Symbol aus ICONS');
        """);

    // selectIcon (Standard aus) setzt jede der zwei Auswahlen in span.tk-fselect-wrap mit dem Pfeil dahinter.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void selectIcon_umschliesst_die_beiden_Auswahlen(bool mit) => Check(mit, """
        const form = make(MIT ? { look: { selectIcon: true } } : {});
        form.open({ mode: 'new' });
        const wraps = walk(slot, n => n.className === 'tk-fselect-wrap');
        eq(wraps.length, MIT ? 2 : 0, 'Rahmen nur mit Option');
        for (const id of ['tk-f-kind', 'tk-f-dayOfMonth']) {
          const select = $(id);
          eq(select.parentNode.className, MIT ? 'tk-fselect-wrap' : 'tk-ffield tk-ffield--sub', id + ': Elternknoten');
          if (MIT) {
            const mark = select.parentNode.children.filter(n => n !== select);
            eq([mark.length, mark[0].className, mark[0].textContent, mark[0].getAttribute('aria-hidden')], [1, 'wb-icon wb-icon--small', ICONS.chevronDown, 'true'], id + ': Pfeil');
          }
        }
        eq([$('tk-f-kind').className, $('tk-f-dayOfMonth').className], ['tk-fselect', 'tk-fselect'], 'Klasse bleibt');
        eq($('tk-f-kind').getAttribute('aria-describedby'), 'tk-f-preview', 'aria-describedby gleich');
        eq($('tk-f-dayOfMonth').getAttribute('aria-describedby'), 'tk-f-dayOfMonth-hint', 'aria-describedby gleich');
        eq(walk(slot, n => n.tagName === 'SELECT').map(n => n.id), ['tk-f-kind', 'tk-f-dayOfMonth'], 'Name und Folge gleich');
        """);

    // Die Zentrale übergibt die sieben Optionen nicht mehr (Muster eines Objektschlüssels, ohne Kommentare).
    [Fact]
    public void Zentrale_uebergibt_die_entfallenen_Optionen_nicht()
    {
        var code = File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks.js"));
        code = Regex.Replace(code, @"/\*.*?\*/", "", RegexOptions.Singleline);
        code = Regex.Replace(code, @"(?m)(^|\s)//.*$", "");
        var look = Regex.Match(code, @"const FORM_LOOK = Object\.freeze\(\{(.*?)\n\}\);", RegexOptions.Singleline);
        Assert.True(look.Success, "FORM_LOOK fehlt");
        Assert.DoesNotMatch(@"(^|[{,\n])\s*(groups|symbols|iconClass|errorFirst|chipPressed|cancelFirst|editTitle)\s*:", look.Groups[1].Value);
        Assert.DoesNotMatch(@"\bselectIcon\b", code);
    }
}
