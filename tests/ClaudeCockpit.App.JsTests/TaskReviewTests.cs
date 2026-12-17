// TaskReviewTests.cs – Tests für den Prüf-Dialog „Auftrag prüfen“
// Stand: 2026-12-17
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class TaskReviewTests
{
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static readonly string[] Files =
        ["tasks-page.js", "tasks-format.js", "task-form.js", "icons.js", "bridge.js", "texts/task-review.js", "task-review-model.js", "texts/task-rules.js"];

    private const string Helpers = """
        const $ = id => document.getElementById(id);
        const shown = id => { const start = $(id); if (!start) return false; for (let n = start; n && n !== document.body; n = n.parentNode) if (n.hidden) return false; return true; };
        const T = taskReviewTexts;
        let formHandle = null;
        let closedCount = 0;
        const openPage = (wrap = api => api) => open({ form: api => (formHandle = createTaskForm(wrap(api))) });
        const CHANGED = '2026-10-21T09:05:00.1234567+02:00';
        const before = { name: 'A', prompt: 'Alt bitte prüfen.', schedule: { kind: 'daily' }, describe: 'täglich um 15:00', model: 'sonnet',
          effort: null, maxMinutes: 30, toastOnDone: false, active: true };
        const reviewTask = (f = {}) => task(A, 'A', [], { prompt: 'Neu bitte prüfen.', model: 'opus', active: false, needsReview: true,
          claudeChangedAt: CHANGED, beforeClaude: { ...before }, ...f });
        const openReview = t => formHandle.open({ mode: 'review', task: t });
        const panel = () => $('tk-r-panel');
        const acts = () => walk(panel(), n => n.tagName === 'BUTTON' && n.dataset.act !== undefined).map(n => n.dataset.act);
        const act = name => walk(panel(), n => n.tagName === 'BUTTON' && n.dataset.act === name)[0] ?? null;
        const locks = () => ['activate', 'revert', 'dismiss', 'edit', 'cancel'].map(name => act(name).getAttribute('aria-disabled'));
        const note = () => ($('tk-r-notice').hidden ? null : plainWords($('tk-r-notice').textContent));
        const changedFields = () => walk($('tk-r-rows'), n => n.dataset.changed === 'true').map(n => n.dataset.field);
        const cell = (field, col) => {
          const row = walk($('tk-r-rows'), n => n.dataset.field === field)[0];
          const c = row ? walk(row, n => n.dataset.col === col)[0] : null;
          return c ? one(c, 'tk-rrow__value').textContent : null;
        };
        const result = (result, f = {}) => host('task-review-result', { taskId: A, action: 'activate', result, fields: [], ...f });
        const bannerHas = s => banners.textContent.includes(s);

        """;

    private const string Prop = """
        const prop = [{ rule: 'Bash', codes: ['broadShell'], broad: true }, { rule: 'Read', codes: [], broad: false },
          { rule: 'WebFetch(domain:x.de)', codes: ['connector'], broad: false }];
        const propTask = (f = {}) => reviewTask({ proposal: prop, approval: 'auto', inheritedMode: '', allowedTools: ['Glob', 'Grep'], ...f });
        const tickP = (id, on) => { const n = $(id); n.checked = on; n.fire('change'); };

        """;

    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), Files)
            .Check(AgentWindowDom.FakeDom + TasksPageTests.Setup + Helpers + Prop + body);

    [Fact]
    public void Dialog_zeigt_Vorher_und_Jetzt() => Check("""
        focusEvents = true;
        openPage();
        stateMsg([reviewTask()]);
        const trigger = document.activeElement;
        eq(trigger === rowEl('t:' + A), true, 'Fokus vorher in der Liste');
        eq(openReview(reviewTask()), true, 'open liefert true (A7)');
        eq(formHandle.isOpen(), true, 'isOpen auch im Modus review');
        eq([formEl.hidden, shown('tk-r-panel'), shown('tk-f-panel'), shown('tk-a-panel'), shown('tk-f-discard')], [false, true, false, false, false],
           'nur der Dialog sichtbar');
        eq([panel().getAttribute('role'), panel().getAttribute('aria-modal'), panel().getAttribute('aria-labelledby')], ['dialog', 'true', 'tk-r-title'],
           'modaler Dialog');
        eq([head.getAttribute('inert'), bodyEl.getAttribute('inert'), foot.getAttribute('inert'), banners.getAttribute('inert'), formEl.getAttribute('inert')],
           ['', '', '', '', null], 'Hintergrund inert');
        eq($('tk-r-title').textContent, 'Auftrag prüfen – „A“', 'Titel');
        eq($('tk-r-intro').textContent, 'Claude hat die Aufgabe geändert (09:05).', 'Zeit über formatWhen');
        eq(plainWords($('tk-r-state').textContent), T.statePaused, 'pausiert');
        eq(one(panel(), 'tk-fhead__keys').textContent, 'Esc schließt', 'Tasten');
        eq(acts(), ['activate', 'revert', 'dismiss', 'edit', 'cancel'], 'Knöpfe in der Folge des Plans');
        eq(walk(panel(), n => n.tagName === 'BUTTON').map(n => n.textContent),
           ['Geprüft, aktivieren', 'Zurücknehmen', 'Prüfung verwerfen', 'Bearbeiten …', 'Abbrechen'], 'Beschriftungen');
        eq(act('activate').className.split(' ').includes('button--primary'), true, 'aktivieren ist primär');
        eq(['activate', 'revert', 'dismiss', 'edit'].map(name => act(name).getAttribute('title')),
           [T.titles.activate, T.titles.revert, T.titles.dismiss, T.titles.edit], 'Erklärungen als Titel');
        eq(locks(), [null, null, null, null, null], 'alle frei');
        eq([document.activeElement === $('tk-r-rows'), $('tk-r-rows').getAttribute('tabindex')], [true, '0'], 'Fokus auf dem Vergleich, nie auf einem Knopf');
        eq(changedFields(), ['prompt', 'model', 'active'], 'geändert genau an den geänderten Feldern');
        eq([cell('prompt', 'before'), cell('prompt', 'now'), cell('model', 'before'), cell('model', 'now'), cell('active', 'now')],
           ['Alt bitte prüfen.', 'Neu bitte prüfen.', 'sonnet', 'opus', 'pausiert'], 'Vorher und Jetzt');
        eq(walk($('tk-r-rows'), n => n.dataset.changed === 'true').every(n => plainWords(one(n, 'tk-rmark').textContent) === T.changed), true,
           'Wort „geändert“ an der Zeile');
        eq(walk($('tk-r-rows'), n => n.dataset.changed === 'false').every(n => !one(n, 'tk-rmark')), true, 'sonst kein Vermerk');
        eq(shown('tk-r-nobefore'), false, 'mit Vorstand kein Satz noBefore');
        eq(note(), null, 'kein Hinweis');
        eq(count('task-review'), 0, 'Öffnen sendet nichts');
        // Aktiv mit Vermerk (A2): der Satz des Zustands
        press($('tk-r-rows'), 'Escape');
        eq(openReview(reviewTask({ active: true })), true, 'aktiv mit Vermerk');
        eq(plainWords($('tk-r-state').textContent), T.stateActive, 'aktiv');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Inhalte_nur_als_Text() => Check("""
        openPage();
        const evil = '<img src=x onerror=alert(1)> Bitte <b>fett</b> prüfen.';
        const t = reviewTask({ name: '<b>N</b>', prompt: evil + '\n\nZweite Zeile', beforeClaude: { ...before, name: '<i>alt</i>', prompt: '<script>x</script> alt' } });
        stateMsg([t]);
        openReview(t);
        eq($('tk-r-title').textContent, 'Auftrag prüfen – „<b>N</b>“', 'Name als Text im Titel');
        eq(cell('prompt', 'now'), evil + '\n\nZweite Zeile', 'Auftrag ganz und als Text');
        eq(cell('name', 'before'), '<i>alt</i>', 'Vorstand als Text');
        eq(walk(panel(), n => ['IMG', 'B', 'I', 'SCRIPT'].includes(n.tagName)).length, 0, 'kein Markup aus den Daten');
        """);

    [Fact]
    public void Ohne_Vorstand_fehlt_Zuruecknehmen() => Check("""
        openPage();
        const missing = reviewTask();
        delete missing.beforeClaude; // Stand von 1.4.0 (V3)
        for (const [name, t] of [['null', reviewTask({ beforeClaude: null })], ['Schlüssel fehlt', missing]]) {
          stateMsg([t]);
          eq(openReview(t), true, `${name}: öffnet`);
          eq(act('revert').hidden, true, `${name}: „Zurücknehmen“ verborgen`);
          eq([shown('tk-r-nobefore'), plainWords($('tk-r-nobefore').textContent)], [true, T.noBefore], `${name}: Satz noBefore`);
          eq(walk($('tk-r-rows'), n => n.dataset.col === 'before').length, 0, `${name}: keine Spalte „Vorher“`);
          eq(walk($('tk-r-rows'), n => n.dataset.col === 'now').length, 8, `${name}: acht Werte „Jetzt“`);
          eq(changedFields(), [], `${name}: nichts als geändert markiert`);
          eq($('tk-r-rows').className.split(' ').includes('tk-rrows--single'), true, `${name}: einspaltig`);
          act('revert').click();
          eq(count('task-review'), 0, `${name}: verborgen sendet nichts`);
          press($('tk-r-rows'), 'Escape');
        }
        // Mit Vorstand ist der Knopf wieder da (dasselbe Panel).
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        eq([act('revert').hidden, shown('tk-r-nobefore'), $('tk-r-rows').className.split(' ').includes('tk-rrows--single')], [false, false, false],
           'mit Vorstand wieder zweispaltig');
        onlyAllowed();
        """);

    [Fact]
    public void Aktionen_senden_den_gezeigten_Stand() => Check("""
        focusEvents = true;
        openPage();
        stateMsg([reviewTask()]);
        const trigger = document.activeElement;
        openReview(reviewTask());
        act('activate').click();
        eq(last('task-review'), { type: 'task-review', taskId: A, action: 'activate', changedAt: '2026-10-21T09:05:00.1234567+02:00' },
           'gezeigter Stand unverändert als Text');
        eq(locks(), ['true', 'true', 'true', null, null], 'drei Aktionen gesperrt, Bearbeiten und Abbrechen frei');
        eq([act('activate').textContent, act('revert').textContent], [T.working, 'Zurücknehmen'], '„Wird ausgeführt …“ am geklickten');
        act('activate').click();
        act('revert').click();
        press(act('dismiss'), 'Enter');
        eq(count('task-review'), 1, 'kein Doppelsenden, solange die Anfrage läuft');
        eq([formEl.hidden, note()], [false, null], 'nichts als erledigt ohne Antwort');
        result('done');
        eq([formEl.hidden, shown('tk-r-panel'), formHandle.isOpen()], [true, false, false], 'done schließt');
        eq(bannerHas('„A“ ist geprüft und aktiv.'), true, 'Hinweis der Seite');
        eq(document.activeElement === trigger, true, 'Fokus zurück am Auslöser');
        eq([head.getAttribute('inert'), bodyEl.getAttribute('inert'), foot.getAttribute('inert')], [null, null, null], 'Hintergrund frei');
        result('done');
        eq(count('task-review'), 1, 'eine zweite Antwort ändert nichts');
        // Neu geöffnet: wieder frei, gleicher Text auf den Knöpfen
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        eq([locks(), act('activate').textContent, note()], [[null, null, null, null, null], 'Geprüft, aktivieren', null], 'neu geöffnet frei');
        act('dismiss').click();
        eq(last('task-review'), { type: 'task-review', taskId: A, action: 'dismiss', changedAt: CHANGED }, 'Verwerfen mit Stand');
        result('done', { action: 'dismiss' });
        eq(bannerHas('Prüfung von „A“ verworfen – die Aufgabe ist pausiert.'), true, 'Satz des Verwerfens');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Antwort_einer_anderen_Aufgabe_oder_Aktion_zaehlt_nicht() => Check("""
        openPage();
        stateMsg([reviewTask(), task(B, 'B')]);
        openReview(reviewTask());
        act('revert').click();
        result('done', { taskId: B, action: 'revert' });
        result('done', { action: 'activate' });
        result('done', { taskId: 7, action: 'revert' });
        host('task-review-result', { taskId: A });
        eq([shown('tk-r-panel'), locks(), note()], [true, ['true', 'true', 'true', null, null], null], 'andere Aufgabe oder Aktion zählt nicht');
        result('done', { action: 'revert' });
        eq([formEl.hidden, bannerHas('„A“ ist auf den Stand vor Claudes Änderung zurückgenommen.')], [true, true], 'die passende Antwort');
        onlyAllowed();
        """);

    [Fact]
    public void Erneute_Aenderung_zeigt_neuen_Stand() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        const NEW = '2026-10-21T11:40:00+02:00';
        stateMsg([reviewTask({ claudeChangedAt: NEW, prompt: 'Noch neuer bitte prüfen.', name: 'A2' })]);
        eq([cell('prompt', 'before'), cell('prompt', 'now'), cell('name', 'now')], ['Alt bitte prüfen.', 'Noch neuer bitte prüfen.', 'A2'],
           'neuer Stand, Vorstand bleibt (A3)');
        eq([$('tk-r-title').textContent, $('tk-r-intro').textContent], ['Auftrag prüfen – „A2“', 'Claude hat die Aufgabe geändert (11:40).'], 'Kopf neu');
        eq(note(), T.changedAgain, 'Satz changedAgain');
        eq(changedFields(), ['name', 'prompt', 'model', 'active'], 'geändert neu berechnet');
        eq(locks(), [null, null, null, null, null], 'frei');
        act('dismiss').click();
        eq(last('task-review'), { type: 'task-review', taskId: A, action: 'dismiss', changedAt: NEW }, 'der nächste Klick schickt den neuen Stand');
        // Ein weiterer Stand mit demselben claudeChangedAt baut die Zeilen nicht neu.
        const promptCell = walk($('tk-r-rows'), n => n.dataset.field === 'prompt')[0];
        stateMsg([reviewTask({ claudeChangedAt: NEW, prompt: 'Noch neuer bitte prüfen.', name: 'A2' })]);
        eq(walk($('tk-r-rows'), n => n.dataset.field === 'prompt')[0] === promptCell, true, 'gleicher Stand: Zeilen bleiben');
        eq(locks(), ['true', 'true', 'true', null, null], 'Anfrage läuft weiter');
        onlyAllowed();
        """);

    [Fact]
    public void Stale_bleibt_offen() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('activate').click();
        result('stale');
        eq([shown('tk-r-panel'), note(), $('tk-r-notice').dataset.tone], [true, T.changedAgain, 'warn'], 'stale: offen, Warnung');
        eq([locks(), act('activate').textContent], [[null, null, null, null, null], 'Geprüft, aktivieren'], 'wieder frei');
        eq(bannerHas(T.changedAgain), false, 'nicht als Hinweis der Seite');
        """);

    [Fact]
    public void beforeInvalid_nennt_Felder() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('revert').click();
        result('beforeInvalid', { action: 'revert', fields: ['name'] });
        eq([shown('tk-r-panel'), $('tk-r-notice').dataset.tone, note().includes('(Name)')], [true, 'warn', true], 'Feld genannt: ' + note());
        act('revert').click();
        result('beforeInvalid', { action: 'revert', fields: ['prompt', 'name'] });
        eq(note().includes('(Name, Auftrag)'), true, 'Folge der Felder: ' + note());
        act('revert').click();
        result('noBefore', { action: 'revert' });
        eq([note(), $('tk-r-notice').dataset.tone], [T.result.noBefore, 'warn'], 'noBefore');
        """);

    [Fact]
    public void Belegt_und_Fehler() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('activate').click();
        result('busy');
        eq([note(), $('tk-r-notice').dataset.tone, $('tk-r-notice').getAttribute('role'), locks()[0]], [T.result.busy, 'warn', 'alert', null], 'busy');
        act('activate').click();
        eq(note(), null, 'neuer Klick nimmt den alten Satz weg');
        result('failed');
        eq([note(), $('tk-r-notice').dataset.tone, locks()[0]], [T.result.failed, 'error', null], 'failed');
        act('activate').click();
        result('neu-und-unbekannt');
        eq([note(), $('tk-r-notice').dataset.tone], [T.result.failed, 'error'], 'unbekannter Code wie failed');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Anderswo_erledigt() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        stateMsg([reviewTask({ needsReview: false, beforeClaude: null, active: true })]);
        eq([shown('tk-r-panel'), note(), $('tk-r-notice').dataset.tone], [true, T.resolved, 'info'], 'Satz resolved');
        eq(locks(), ['true', 'true', 'true', null, null], 'drei Aktionen gesperrt, Bearbeiten und Abbrechen frei');
        eq(['activate', 'revert', 'dismiss'].map(name => act(name).getAttribute('title')), [T.resolved, T.resolved, T.resolved], 'Grund als Titel');
        eq(cell('prompt', 'before'), 'Alt bitte prüfen.', 'der gezeigte Vergleich bleibt');
        act('activate').click();
        press(act('dismiss'), 'Enter');
        eq(count('task-review'), 0, 'gesperrt sendet nichts');
        // Kommt danach eine neue Änderung von Claude, ist der Dialog wieder frei.
        stateMsg([reviewTask({ claudeChangedAt: '2026-10-21T12:00:00+02:00' })]);
        eq([note(), locks()], [T.changedAgain, [null, null, null, null, null]], 'neue Änderung: wieder frei');
        onlyAllowed();
        """);

    [Fact]
    public void Geloescht_schliesst() => Check("""
        openPage();
        stateMsg([reviewTask(), task(B, 'B')]);
        openReview(reviewTask());
        act('activate').click();
        stateMsg([task(B, 'B')]);
        eq([formEl.hidden, shown('tk-r-panel'), formHandle.isOpen()], [true, false, false], 'gelöscht schließt');
        eq(bannerHas(T.gone), true, 'Hinweis gone');
        result('gone');
        eq(banners.textContent.split(T.gone).length - 1, 1, 'die Antwort danach meldet es nicht noch einmal');
        onlyAllowed();
        """);

    [Fact]
    public void Keine_Antwort_nach_10_s() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('activate').click();
        advance(REVIEW_ANSWER_MS - 1);
        eq([locks()[0], note()], ['true', null], 'wartet bis zur Frist');
        advance(1);
        eq([locks(), act('activate').textContent, note(), $('tk-r-notice').dataset.tone],
           [[null, null, null, null, null], 'Geprüft, aktivieren', T.noAnswer, 'warn'], 'nach 10 s frei mit Satz noAnswer');
        result('done');
        eq([formEl.hidden, bannerHas('„A“ ist geprüft und aktiv.')], [true, true], 'eine späte Antwort zählt noch');
        onlyAllowed();
        """);

    [Fact]
    public void Antwort_bei_geschlossenem_Dialog_kommt_als_Hinweis() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('activate').click();
        press($('tk-r-rows'), 'Escape');
        eq(formEl.hidden, true, 'Esc schließt auch während der Anfrage');
        openReview(reviewTask());
        eq([locks(), act('activate').textContent], [['true', 'true', 'true', null, null], T.working], 'neu geöffnet: Anfrage läuft noch');
        act('activate').click();
        eq(count('task-review'), 1, 'kein Doppelsenden über Schließen und Öffnen');
        press($('tk-r-rows'), 'Escape');
        result('busy');
        eq([formEl.hidden, bannerHas(T.result.busy)], [true, true], 'Antwort als Hinweis der Seite');
        openReview(reviewTask());
        act('dismiss').click();
        press($('tk-r-rows'), 'Escape');
        advance(REVIEW_ANSWER_MS);
        eq(bannerHas(T.noAnswerNamed({ name: 'A' })), true, 'auch keine Antwort wird sichtbar (Fix 1, Review 10 H2: mit dem Namen der Aufgabe)');
        onlyAllowed();
        """);


    [Fact]   // die späte Antwort der ersten Aktion geht nach Fristablauf und zweiter Aktion nicht still verloren
    public void Spaete_Antwort_der_ersten_Aktion_bleibt_sichtbar() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('activate').click();
        advance(REVIEW_ANSWER_MS);
        act('dismiss').click();
        eq(count('task-review'), 2, 'zweite Aktion nach der Frist gesendet');
        result('done', { action: 'activate' });
        eq(bannerHas('„A“ ist geprüft und aktiv.'), true, 'späte Antwort zu „aktivieren“ als Hinweis');
        eq([shown('tk-r-panel'), locks()[2]], [true, 'true'], 'der Dialog bleibt, die zweite Anfrage wartet weiter');
        result('done', { action: 'activate' });
        eq(banners.textContent.split('ist geprüft und aktiv').length - 1, 1, 'ein zweites Mal meldet es nichts');
        result('done', { action: 'dismiss' });
        eq([formEl.hidden, bannerHas('Prüfung von „A“ verworfen')], [true, true], 'die Antwort der zweiten Aktion schließt wie gewohnt');
        onlyAllowed();
        """);

    [Fact]   // keine Antwort bei geschlossenem Dialog nennt die Aufgabe
    public void Keine_Antwort_bei_geschlossenem_Dialog_nennt_die_Aufgabe() => Check("""
        openPage();
        stateMsg([reviewTask(), task(B, 'Zweite')]);
        openReview(reviewTask());
        act('activate').click();
        press($('tk-r-rows'), 'Escape');
        advance(REVIEW_ANSWER_MS);
        eq([bannerHas('Keine Antwort vom Cockpit zu „A“'), bannerHas(T.noAnswer)], [true, false], 'Satz mit dem Namen, nicht der namenlose');
        onlyAllowed();
        """);

    [Fact]   // „Auftrag prüfen …“ bei schon offenem Dialog oder Formular bleibt nicht still, schickt aber nichts
    public void Auftrag_pruefen_bei_offenem_Formular_meldet_es() => Check("""
        const page = openPage();
        stateMsg([reviewTask(), task(B, 'Zweite', [], { needsReview: true, claudeChangedAt: CHANGED })]);
        formHandle.open({ mode: 'new' });
        eq(page.act.review(A), false, 'Formular offen: nichts geöffnet');
        eq([$('tk-f-notice').hidden, plainWords($('tk-f-notice').textContent), $('tk-f-notice').dataset.tone], [false, T.entry.formOpen, 'info'], 'Satz im offenen Formular');
        press($('tk-f-name'), 'Escape');
        const discard = $('tk-f-discard-yes');
        if (discard && !discard.hidden && shown('tk-f-discard')) discard.click();
        openReview(reviewTask());
        eq(page.act.review(B), false, 'Dialog offen: nichts geöffnet');
        eq(note(), T.entry.formOpen, 'Satz im offenen Dialog');
        eq([$('tk-r-title').textContent, count('task-review')], ['Auftrag prüfen – „A“', 0], 'der Dialog bleibt bei seiner Aufgabe, nichts gesendet');
        onlyAllowed();
        """);

    [Fact]   // fehlt claudeChangedAt, fehlt changedAt in der Nachricht (der Host antwortet stale)
    public void Ohne_Stand_geht_task_review_ohne_changedAt() => Check("""
        openPage();
        const t = reviewTask({ claudeChangedAt: undefined, beforeClaude: null });
        stateMsg([t]);
        openReview(t);
        act('dismiss').click();
        eq(sent().filter(m => m.type === 'task-review'), [{ type: 'task-review', taskId: A, action: 'dismiss' }], 'ohne changedAt');
        onlyAllowed();
        """);

    [Fact]   // dieselbe Aktion nach der Frist noch einmal; die Antwort zählt für die neue Anfrage, nichts bleibt hängen
    public void Dieselbe_Aktion_nach_der_Frist_noch_einmal() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('activate').click();
        advance(REVIEW_ANSWER_MS);
        eq(locks()[0], null, 'nach der Frist frei');
        act('activate').click();
        eq([count('task-review'), locks()[0]], [2, 'true'], 'zweite Anfrage gesendet und gesperrt');
        advance(REVIEW_ANSWER_MS - 1);
        eq(locks()[0], 'true', 'die Frist der ersten läuft nicht in die zweite hinein');
        result('done');
        eq([formEl.hidden, bannerHas('„A“ ist geprüft und aktiv.')], [true, true], 'eine Antwort genügt');
        onlyAllowed();
        """);

    [Fact]   // ändert Claude bei laufender Anfrage erneut, bleibt die Sperre; der nächste Klick schickt den neuen Stand
    public void Erneute_Aenderung_bei_laufender_Anfrage() => Check("""
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('activate').click();
        const NEWER = '2026-10-21T11:00:00+02:00';
        stateMsg([reviewTask({ claudeChangedAt: NEWER, prompt: 'Noch neuer bitte.' })]);
        eq([note(), locks()[0]], [T.changedAgain, 'true'], 'Hinweis, die Anfrage läuft weiter');
        result('stale');
        eq([note(), locks()[0]], [T.changedAgain, null], 'stale: wieder frei');
        act('activate').click();
        eq(sent().filter(m => m.type === 'task-review').map(m => m.changedAt), [CHANGED, NEWER], 'der nächste Klick trägt den neuen Stand');
        onlyAllowed();
        """);

    [Fact]
    public void Bearbeiten_oeffnet_das_Formular() => Check("""
        focusEvents = true;
        openPage(api => ({ ...api, onClosed: () => { closedCount += 1; } }));
        stateMsg([reviewTask()]);
        const trigger = document.activeElement;
        openReview(reviewTask());
        stateMsg([reviewTask({ prompt: 'Aktueller Auftrag bitte.', claudeChangedAt: '2026-10-21T11:00:00+02:00' })]);
        act('edit').click();
        eq([shown('tk-f-panel'), shown('tk-r-panel'), formEl.hidden], [true, false, false], 'Formular statt Dialog');
        eq([$('tk-f-title').textContent, $('tk-f-prompt').value], ['Aufgabe „A“ bearbeiten', 'Aktueller Auftrag bitte.'], 'mit dem aktuellen Eintrag');
        eq([count('task-review'), closedCount], [0, 0], 'nichts gesendet, kein onClosed');
        eq([head.getAttribute('inert'), bodyEl.getAttribute('inert')], ['', ''], 'Hintergrund bleibt inert');
        eq(document.activeElement === $('tk-f-name'), true, 'Fokus im Formular');
        press($('tk-f-name'), 'Escape');
        eq([formEl.hidden, closedCount], [true, 1], 'Formular zu, onClosed einmal');
        eq(document.activeElement === trigger, true, 'Rückkehrziel ist das des Dialogs');
        eq([head.getAttribute('inert'), bodyEl.getAttribute('inert')], [null, null], 'Hintergrund frei');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Esc_schliesst_ohne_Rueckfrage() => Check("""
        focusEvents = true;
        openPage(api => ({ ...api, onClosed: () => { closedCount += 1; } }));
        stateMsg([reviewTask()]);
        const trigger = document.activeElement;
        openReview(reviewTask());
        press($('tk-r-rows'), 'Escape');
        eq([formEl.hidden, shown('tk-f-discard'), closedCount, count('task-review')], [true, false, 1, 0], 'Esc schließt ohne Rückfrage, sendet nichts');
        eq([panel().hidden, panel().getAttribute('inert')], [true, null], 'verborgen, nicht inert');
        eq(document.activeElement === trigger, true, 'Fokus zurück');
        eq([head.getAttribute('inert'), bodyEl.getAttribute('inert'), foot.getAttribute('inert')], [null, null, null], 'Hintergrund frei');
        openReview(reviewTask());
        act('cancel').click();
        eq([formEl.hidden, shown('tk-f-discard'), closedCount, count('task-review')], [true, false, 2, 0], '„Abbrechen“ ebenso');
        openReview(reviewTask());
        focusEvents = false; // der Fokus bleibt außerhalb (sonst holt ihn die Fokusfalle zurück)
        trigger.focus();
        press(trigger, 'Escape');
        eq(formEl.hidden, true, 'Esc bei Fokus außerhalb');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Tasten_und_Fokusfalle() => Check("""
        focusEvents = true;
        openPage();
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        const rows = $('tk-r-rows');
        const cancel = act('cancel');
        cancel.focus();
        press(cancel, 'Tab');
        eq(document.activeElement === rows, true, 'Tab am Ende → Vergleich');
        press(rows, 'Tab', { shiftKey: true });
        eq(document.activeElement === cancel, true, 'Umschalt+Tab am Anfang → letzter Knopf');
        press(rows, 'Enter');
        press(rows, 'Enter', { ctrlKey: true });
        press(act('activate'), 'Enter', { ctrlKey: true });
        eq([count('task-review'), formEl.hidden], [0, false], 'Enter und Strg+Enter tun im Dialog nichts');
        press(rows, 'Delete');
        press(rows, 'n');
        eq([confirmEl.hidden, count('task-run-now'), count('task-delete')], [true, 0, 0], 'keine Taste der Seite');
        stopButton.focus();
        eq(panel().contains(document.activeElement), true, 'Fokus außerhalb kehrt zurück');
        eq(one(panel(), 'tk-fhead').fire('mousedown').prevented, true, 'Druck auf den Kopf bewegt den Fokus nicht');
        eq(one(rows, 'tk-rrow__value').fire('mousedown').prevented, false, 'Druck in den Vergleich wie gewohnt (Text markieren)');
        eq(act('dismiss').fire('mousedown').prevented, false, 'Druck auf einen Knopf wie gewohnt');
        host('task-select', { taskId: A, runId: 'x' });
        eq(formEl.contains(document.activeElement), true, 'Ziel eines Toasts nimmt dem Dialog den Fokus nicht');
        press(rows, 'F4', { altKey: true, keyCode: 115 });
        eq(last('command'), { type: 'command', name: 'close' }, 'Alt+F4 schließt das Fenster');
        noLogs();
        """);

    [Fact]
    public void Vorschlag_wartet_und_open_liefert_boolean() => Check("""
        openPage();
        stateMsg([reviewTask(), task(B, 'B')]);
        eq(openReview(task(B, 'B')), false, 'ohne Vermerk öffnet nichts (A7)');
        eq(openReview(reviewTask({ needsReview: 'true' })), false, 'nur needsReview true');
        eq([openReview(null), formHandle.open(null)], [false, false], 'ohne Aufgabe');
        eq([formEl.hidden, formHandle.isOpen()], [true, false], 'nichts offen');
        eq(openReview(reviewTask()), true, 'mit Vermerk');
        eq(openReview(reviewTask()), false, 'schon offen');
        eq(formHandle.open({ mode: 'new' }), false, 'anderes Formular nicht darüber');
        host('task-prefill', { task: task(B, 'Vorschlag'), note: null });
        eq([shown('tk-r-panel'), note().startsWith('Ein Vorschlag von Claude wartet'), $('tk-r-notice').dataset.tone], [true, true, 'info'],
           'Vorschlag wartet sichtbar im Dialog (A4)');
        press($('tk-r-rows'), 'Escape');
        eq([shown('tk-r-panel'), shown('tk-f-panel'), $('tk-f-title').textContent], [false, true, 'Neue Aufgabe aus Claudes Planung'],
           'nach dem Schließen öffnet der Vorschlag');
        press($('tk-f-name'), 'Escape');
        eq(formHandle.open({ mode: 'new' }), true, 'andere Arten liefern true');
        press($('tk-f-name'), 'Escape');
        // Vorschlag wartend und „Bearbeiten …“: der Hinweis bleibt im Formular sichtbar.
        openReview(reviewTask());
        host('task-prefill', { task: task(B, 'Vorschlag'), note: null });
        act('edit').click();
        eq(plainWords($('tk-f-notice').textContent).startsWith('Ein Vorschlag von Claude wartet'), true, 'Hinweis wandert ins Formular');
        onlyAllowed();
        """);

    [Fact]
    public void Zentrale_als_Flaeche_mit_Praefix() => Check("""
        openPage(api => ({ ...api, inline: true, look: { classPrefix: 'wb-tform-', buttonClass: 'wb-btn' } }));
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        eq([panel().getAttribute('role'), panel().getAttribute('aria-modal')], ['region', null], 'Fläche statt Dialog');
        eq(panel().className.split(' ').every(c => c.startsWith('wb-tform-')), true, 'Fläche mit Präfix: ' + panel().className);
        const classes = walk(panel(), n => true).flatMap(n => n.className.split(' ').filter(Boolean));
        eq(classes.filter(c => c.startsWith('tk-')), [], 'keine Klasse des Fensters');
        eq(classes.includes('wb-tform-rrow') && classes.includes('wb-tform-rrows'), true, 'Vergleich mit Präfix');
        eq(act('activate').className, 'wb-btn wb-btn--primary', 'Knopfklassen der Zentrale');
        eq(acts(), ['activate', 'revert', 'dismiss', 'edit', 'cancel'], 'gleiche Knöpfe');
        """);


    [Fact]
    public void Vorschlag_Abschnitt_mit_Auswahl_und_Hinweisen() => Check("""
        openPage();
        stateMsg([propTask()]);
        eq(openReview(propTask()), true, 'öffnet');
        const sec = $('tk-r-proposal');
        eq(sec !== null && shown('tk-r-proposal'), true, 'Abschnitt sichtbar');
        const words = plainWords(sec.textContent);
        eq(words.includes(T.proposal.title), true, 'Überschrift: ' + words);
        eq(words.includes('Freigabemodus: Auto · schon erlaubt: 2 Regeln'), true, 'Modus der Aufgabe (fester Text) und Zahl erlaubter Regeln: ' + words);
        eq(T.proposal.title, 'Vorgeschlagene Werkzeuge (von Claude)', 'Wortlaut Titel');
        eq(walk(sec, n => n.tagName === 'CODE').map(n => n.textContent), ['Bash', 'Read', 'WebFetch(domain:x.de)'], 'Regeln als code');
        eq([0, 1, 2].map(i => $('tk-r-p-' + i).checked), [false, true, true], 'nur enge vorgewählt');
        eq([0, 1, 2].map(i => $('tk-r-p-' + i).getAttribute('type')), ['checkbox', 'checkbox', 'checkbox'], 'Auswahlfelder');
        eq(words.includes(taskRulesTexts.hints.broadShell), true, 'Hinweis aus hintTexts');
        eq(words.includes(taskRulesTexts.hints.connector), true, 'Hinweis der engen Regel');
        eq(words.split(T.proposal.broad).length - 1, 1, 'genau eine Regel trägt „breit“');
        eq(words.includes(T.proposal.dropNote), true, 'Satz dropNote sichtbar');
        eq(shown('tk-r-confirm'), false, 'Haken verborgen, solange nichts Breites gewählt ist');
        // Ohne Vorschlag kein Abschnitt, auch nicht mit null und leerer Liste.
        press($('tk-r-rows'), 'Escape');
        for (const proposal of [undefined, null, []]) {
          const t = reviewTask(proposal === undefined ? {} : { proposal });
          stateMsg([t]);
          openReview(t);
          eq($('tk-r-proposal') === null || !shown('tk-r-proposal'), true, 'kein Abschnitt bei ' + JSON.stringify(proposal));
          press($('tk-r-rows'), 'Escape');
        }
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Vorschlag_Kopfzeile_nennt_den_Freigabemodus_der_Aufgabe() => Check("""
        openPage();
        const ctx = () => plainWords($('tk-r-proposal-context').textContent);
        for (const [approval, inherited, expected] of [
          ['inherit', 'bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“', 'Freigabemodus: Wie deine Sitzungen – bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“ · schon erlaubt: 2 Regeln'],
          ['inherit', undefined, 'Freigabemodus: Wie deine Sitzungen · schon erlaubt: 2 Regeln'],
          [undefined, undefined, 'Freigabemodus: Wie deine Sitzungen · schon erlaubt: 2 Regeln'],
          ['default', undefined, 'Freigabemodus: Nur erlaubte Werkzeuge · schon erlaubt: 2 Regeln'],
          ['acceptEdits', undefined, 'Freigabemodus: Dateien ändern erlaubt · schon erlaubt: 2 Regeln'],
          ['auto', undefined, 'Freigabemodus: Auto · schon erlaubt: 2 Regeln']]) {
          const t = propTask({ approval, inheritedMode: inherited });
          stateMsg([t]);
          openReview(t);
          eq(ctx(), expected, 'approval ' + approval + ' / ' + inherited);
          press($('tk-r-rows'), 'Escape');
        }
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_Aktivieren_sendet_gewaehlte_Regeln() => Check("""
        openPage();
        stateMsg([propTask()]);
        openReview(propTask());
        act('activate').click();
        eq(last('task-review'), { type: 'task-review', taskId: A, action: 'activate', changedAt: CHANGED, tools: ['Read', 'WebFetch(domain:x.de)'] },
           'gewählte Regeln in Vorschlagsfolge');
        result('done');
        // Nichts gewählt: tools ist trotzdem da, leer.
        openReview(propTask());
        tickP('tk-r-p-1', false);
        tickP('tk-r-p-2', false);
        act('activate').click();
        eq(last('task-review').tools, [], 'nichts gewählt: leere Liste');
        result('done');
        // Ohne Vorschlag: kein Schlüssel tools.
        stateMsg([reviewTask()]);
        openReview(reviewTask());
        act('activate').click();
        eq(Object.hasOwn(last('task-review'), 'tools'), false, 'ohne Vorschlag kein Schlüssel tools');
        result('done');
        // Zurücknehmen und Verwerfen schicken nie tools.
        stateMsg([propTask()]);
        openReview(propTask());
        act('dismiss').click();
        eq(Object.hasOwn(last('task-review'), 'tools'), false, 'verwerfen ohne tools');
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_breite_Regel_braucht_den_Haken() => Check("""
        focusEvents = true;
        openPage();
        stateMsg([propTask()]);
        openReview(propTask());
        tickP('tk-r-p-0', true);
        eq([shown('tk-r-confirm'), $('tk-r-confirm').checked, plainWords($('tk-r-confirm-row').textContent)], [true, false, taskRulesTexts.allow.confirm],
           'Haken erscheint, leer, mit dem Satz des Dialogs „Erlauben“');
        act('activate').click();
        eq([count('task-review'), document.activeElement === $('tk-r-confirm'), note()], [0, true, taskRulesTexts.allow.confirmLock],
           'ohne Haken nichts gesendet, Fokus auf dem Haken, Satz confirmLock');
        tickP('tk-r-confirm', true);
        act('activate').click();
        eq(last('task-review').tools, ['Bash', 'Read', 'WebFetch(domain:x.de)'], 'mit Haken gesendet');
        result('done');
        // Haken fällt, wenn nichts Breites mehr gewählt ist.
        openReview(propTask());
        tickP('tk-r-p-0', true);
        tickP('tk-r-confirm', true);
        tickP('tk-r-p-0', false);
        eq([shown('tk-r-confirm'), $('tk-r-confirm').checked], [false, false], 'nichts Breites: verborgen und leer');
        tickP('tk-r-p-0', true);
        eq($('tk-r-confirm').checked, false, 'wieder breit gewählt: Haken bleibt leer');
        onlyAllowed();
        """);

    // Core stuft Bash(**) und Edit(//**) jetzt als breit ein (AutoTaskRuleHintsTests); der Dialog wählt sie nicht vor und verlangt den Haken.
    [Fact]
    public void Vorschlag_breite_Regeln_in_anderer_Schreibweise_brauchen_den_Haken() => Check("""
        openPage();
        const other = [{ rule: 'Bash(**)', codes: ['broadShell'], broad: true }, { rule: 'Edit(//**)', codes: ['broadFiles'], broad: true }];
        stateMsg([propTask({ proposal: other })]);
        openReview(propTask({ proposal: other }));
        eq([0, 1].map(i => $('tk-r-p-' + i).checked), [false, false], 'nicht vorgewählt');
        tickP('tk-r-p-0', true);
        tickP('tk-r-p-1', true);
        act('activate').click();
        eq([count('task-review'), note()], [0, taskRulesTexts.allow.confirmLock], 'ohne Haken nichts gesendet');
        tickP('tk-r-confirm', true);
        act('activate').click();
        eq(last('task-review').tools, ['Bash(**)', 'Edit(//**)'], 'mit Haken gesendet');
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_weitere_breite_Regel_leert_den_Haken() => Check("""
        openPage();
        const two = [{ rule: 'Bash', codes: ['broadShell'], broad: true }, { rule: 'Edit', codes: ['broadFiles'], broad: true }, { rule: 'Read', codes: [], broad: false }];
        stateMsg([propTask({ proposal: two })]);
        openReview(propTask({ proposal: two }));
        tickP('tk-r-p-0', true);
        tickP('tk-r-confirm', true);
        eq($('tk-r-confirm').checked, true, 'bestätigt');
        tickP('tk-r-p-1', true);
        eq($('tk-r-confirm').checked, false, 'eine weitere breite Regel leert den Haken');
        tickP('tk-r-confirm', true);
        tickP('tk-r-p-2', false);
        eq($('tk-r-confirm').checked, true, 'eine enge Regel abwählen ändert den Haken nicht');
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_ersetzt_zeichnet_neu_mit_neuer_Vorauswahl() => Check("""
        openPage();
        stateMsg([propTask()]);
        openReview(propTask());
        tickP('tk-r-p-0', true);
        tickP('tk-r-confirm', true);
        tickP('tk-r-p-1', false);
        const NEW = '2026-10-21T11:40:00+02:00';
        const other = [{ rule: 'Edit', codes: ['broadFiles'], broad: true }, { rule: 'Glob', codes: [], broad: false }];
        stateMsg([propTask({ claudeChangedAt: NEW, proposal: other })]);
        eq(walk($('tk-r-proposal'), n => n.tagName === 'CODE').map(n => n.textContent), ['Edit', 'Glob'], 'Liste neu');
        eq([0, 1].map(i => $('tk-r-p-' + i).checked), [false, true], 'Vorauswahl neu');
        eq([$('tk-r-p-2'), shown('tk-r-confirm'), $('tk-r-confirm').checked], [null, false, false], 'Haken leer und verborgen, nichts übrig');
        eq(note(), T.changedAgain, 'Satz changedAgain');
        act('activate').click();
        eq(last('task-review'), { type: 'task-review', taskId: A, action: 'activate', changedAt: NEW, tools: ['Glob'] }, 'sendet die neue Wahl und den neuen Stand');
        // Gleicher Vorschlag, anderer Zustand: Wahl bleibt.
        result('stale');
        tickP('tk-r-p-0', true);
        stateMsg([propTask({ claudeChangedAt: NEW, proposal: other, name: 'A3' })]);
        eq($('tk-r-p-0').checked, true, 'derselbe Vorschlag: Wahl bleibt');
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_beforeInvalid_nennt_Erlaubte_Werkzeuge() => Check("""
        openPage();
        stateMsg([propTask()]);
        openReview(propTask());
        act('activate').click();
        result('beforeInvalid', { fields: ['allowedTools'] });
        eq(note().includes(T.fields.allowedTools), true, 'Satz nennt den Feldnamen: ' + note());
        eq(T.fields.allowedTools, 'Erlaubte Werkzeuge', 'Wortlaut');
        eq(shown('tk-r-panel'), true, 'Dialog bleibt offen');
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_Bearbeiten_uebernimmt_die_gewaehlten_Regeln_ins_Formular() => Check("""
        openPage();
        const t = propTask({ allowedTools: ['Read'] });
        stateMsg([t]);
        openReview(t);
        act('edit').click();
        eq([shown('tk-f-panel'), shown('tk-r-panel')], [true, false], 'Formular statt Dialog');
        eq($('tk-f-allowedTools').value, 'Read\nWebFetch(domain:x.de)', 'gewählte Regeln hinten, ohne Doppel zu vorhandenen');
        eq([shown('tk-f-intro'), plainWords($('tk-f-intro').textContent).includes(T.proposal.formAdded({ n: 2 }))], [true, true], 'Satz formAdded im Vorspann');
        eq(count('task-review'), 0, 'nichts gesendet');
        press($('tk-f-name'), 'Escape');
        eq(shown('tk-f-discard'), true, 'Regeln angefügt: Esc fragt nach (Speichern wäre nötig)');
        $('tk-f-discard-yes').click();
        // Nichts gewählt: nichts angefügt, Speichern verwirft den Vorschlag.
        stateMsg([t]);
        openReview(t);
        tickP('tk-r-p-1', false);
        tickP('tk-r-p-2', false);
        act('edit').click();
        eq([$('tk-f-allowedTools').value, plainWords($('tk-f-intro').textContent).includes(T.proposal.formDrops)], ['Read', true], 'nichts gewählt: Feld unverändert, Satz formDrops');
        press($('tk-f-name'), 'Escape');
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_Bearbeiten_nach_resolved_uebergibt_keine_Regeln() => Check("""
        openPage();
        const t = propTask({ allowedTools: ['Read'] });
        stateMsg([t]);
        openReview(t);
        stateMsg([propTask({ allowedTools: ['Read'], needsReview: false, beforeClaude: null, active: true, proposal: null })]);
        eq(note(), T.resolved, 'resolved');
        act('edit').click();
        eq([shown('tk-f-panel'), $('tk-f-allowedTools').value], [true, 'Read'], 'Formular ohne die alten Regeln des Vorschlags');
        eq(plainWords($('tk-f-intro').textContent).includes(T.proposal.formAdded({ n: 2 })), false, 'kein Satz „aus Claudes Vorschlag angefügt“');
        press($('tk-f-name'), 'Escape');
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_Formular_direkt_sagt_dass_Speichern_verwirft() => Check("""
        openPage();
        const t = propTask();
        stateMsg([t]);
        formHandle.open({ mode: 'edit', task: t });
        eq($('tk-f-allowedTools').value, 'Glob\nGrep', 'Feld unverändert');
        eq([shown('tk-f-intro'), plainWords($('tk-f-intro').textContent).includes(T.proposal.formDrops)], [true, true], 'Satz formDrops');
        press($('tk-f-name'), 'Escape');
        const plain = reviewTask();
        formHandle.open({ mode: 'edit', task: plain });
        eq(shown('tk-f-intro'), false, 'ohne Vorschlag kein Satz');
        press($('tk-f-name'), 'Escape');
        onlyAllowed();
        """);

    [Fact]
    public void Vorschlag_Texte_Englisch_ohne_deutsche_Zeichen() => JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), Files)
        .Check(AgentWindowDom.FakeDom + TasksPageTests.Setup + Helpers + Prop + """
        openPage();
        stateMsg([propTask()]);
        openReview(propTask());
        const words = $('tk-r-proposal').textContent.replace($('tk-r-proposal-context').textContent, ''); // der Modus kommt aus tasks-format.js (deutsch bis E4)
        eq(/[äöüÄÖÜß„“]/.test(words), false, 'Abschnitt englisch: ' + words);
        tickP('tk-r-p-0', true);
        act('activate').click();
        const all = $('tk-r-notice').textContent;
        eq(/[äöüÄÖÜß„“]/.test(all), false, 'Hinweis englisch: ' + all);
        """);

    [Fact]
    public void Englisch() => JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), Files)
        .Check(AgentWindowDom.FakeDom + TasksPageTests.Setup + Helpers + """
        openPage();
        const ascii = { name: 'Report', prompt: 'Check the news please.', describe: 'daily at 15:00', beforeClaude: { ...before, name: 'Report',
          prompt: 'Check the old news.', describe: 'daily at 15:00' }, claudeChangedAt: '2026-10-19T09:05:00+02:00' };
        stateMsg([reviewTask(ascii)]);
        openReview(reviewTask(ascii));
        const words = panel().textContent;
        eq(/[äöüÄÖÜß„“]/.test(words), false, 'kein deutsches Zeichen: ' + words);
        eq($('tk-r-title').textContent, 'Review prompt – "Report"', 'Titel englisch');
        eq(act('revert').textContent, 'Revert', 'Knopf englisch');
        act('activate').click();
        result('stale');
        eq(/[äöüÄÖÜß„“]/.test(panel().textContent), false, 'Hinweis englisch');
        stateMsg([reviewTask({ ...ascii, beforeClaude: null })]);
        eq(/[äöüÄÖÜß„“]/.test(panel().textContent), false, 'Satz ohne Vorstand englisch');
        """);

    [Fact]
    public void Quelltext_ohne_innerHTML_und_scrollIntoView()
    {
        // Regeln des Bereichs: Inhalte aus dem Host (Namen, Aufträge) nie über innerHTML, nur Text und Knoten aus el(); Bildlauf nur
        // über scrollWithin (dom.js); keine Dialoge des Browsers; der Dialog ändert nie selbst etwas (nur task-review an den Host).
        var files = Directory.GetFiles(JsModule.Root, "task-review*.js").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["task-review-model.js", "task-review.js"], files);
        foreach (var file in files)
        {
            var source = Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, file!)), @"/\*.*?\*/", "", RegexOptions.Singleline);
            var code = Regex.Replace(source, @"^\s*//.*$", "", RegexOptions.Multiline);
            Assert.DoesNotMatch(@"\binnerHTML\b|\bouterHTML\b|insertAdjacentHTML|document\.write|scrollIntoView|\bconfirm\(|\balert\(|\bprompt\(", code);
            Assert.DoesNotMatch(@"task-(save|set-active|allow|run-now|delete)", code);
        }
    }
}
