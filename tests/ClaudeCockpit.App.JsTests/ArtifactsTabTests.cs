// ArtifactsTabTests.cs – Tests für den Reiter „Artefakte“ mit Suche, „Dieses Gespräch“ und „Ganzes Projekt“ (artifacts-tab.js)
//                        und die reinen Regeln aus artifact-project-prefs.js
// Stand: 2026-12-06
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class ArtifactsTabTests
{
    // ---------- Reine Regeln (artifact-project-prefs.js) ----------

    private static void CheckPrefs(string body) => JsModule.Load("artifact-project-prefs.js").Check(body);

    [Fact]
    public void Werte_streng_mit_Standard() => CheckPrefs("""
        eq(normalizeProjectPrefs(null), { sort: 'recent', open: false }, 'fehlt');
        eq(normalizeProjectPrefs({ sort: 'name', open: true }), { sort: 'name', open: true }, 'gültig');
        eq(normalizeProjectPrefs({ sort: 'created', open: false }), { sort: 'created', open: false }, 'Erstellt');
        eq(normalizeProjectPrefs({ sort: 'Name', open: 'true' }), { sort: 'recent', open: false }, 'Groß/klein und Text: Standard');
        eq(normalizeProjectPrefs({ sort: 'toString', open: 1 }), { sort: 'recent', open: false }, 'geerbter Name, Zahl');
        eq(PROJECT_SORTS, ['recent', 'name', 'created'], 'Reihenfolge der Auswahl');
        eq(PROJECT_SORTS.map(s => PROJECT_SORT_LABELS[s]), ['Zuletzt', 'Name', 'Erstellt'], 'Beschriftungen');
        """);

    [Fact]
    public void Sichtbar_nur_offen_vorn_frei_und_aufgeklappt() => CheckPrefs("""
        const all = { shown: true, covered: false, open: true };
        eq(projectVisible(all), true, 'alles erfüllt');
        eq(projectVisible({ ...all, shown: false }), false, 'Schublade zu oder anderer Reiter');
        eq(projectVisible({ ...all, covered: true }), false, 'Anzeige claude.ai belegt den Reiter');
        eq(projectVisible({ ...all, open: false }), false, 'zugeklappt');
        eq(projectVisible({}), false, 'nichts bekannt');
        """);

    [Fact]
    public void Erstes_config_gilt_ganz_eine_Wahl_ist_unterwegs_bis_zur_Bestaetigung() => CheckPrefs("""
        const p = createProjectPrefs();
        eq(p.current(), { sort: 'recent', open: false }, 'vor dem ersten config');
        eq(p.fromConfig({ sort: 'name', open: true }, 0), true, 'erstes config: Anfangszustand (AV12, auch aufgeklappt)');
        eq(p.current(), { sort: 'name', open: true }, 'übernommen');
        eq(p.fromConfig({ sort: 'name', open: true }, 10), false, 'gleiches config: nichts');
        eq(p.choose({ sort: 'created' }, 1000), { sort: 'created', open: true }, 'Wahl gilt sofort');
        eq(p.fromConfig({ sort: 'name', open: true }, 1300), false, 'älterer Stand, solange die Wahl unterwegs ist: verworfen');
        eq(p.current().sort, 'created', 'die Wahl bleibt');
        eq(p.fromConfig({ sort: 'created', open: true }, 1600), false, 'Bestätigung: nichts zu tun');
        eq(p.fromConfig({ sort: 'recent', open: true }, 1700), true, 'danach: Änderung von Hand übernommen');
        eq(p.current(), { sort: 'recent', open: true }, 'Sortierung von Hand');
        """);

    [Fact]
    public void Frist_der_Wahl_und_Zuklappen_des_Owners_gilt_in_der_Seite() => CheckPrefs("""
        const q = createProjectPrefs();
        q.fromConfig({ sort: 'recent', open: false }, 0);
        q.choose({ open: true }, 1000);
        eq(q.fromConfig({ sort: 'name', open: true }, 1000 + PENDING_MS - 1), false, 'innerhalb der Frist: unterwegs');
        eq(q.fromConfig({ sort: 'name', open: true }, 1000 + PENDING_MS), true, 'nach der Frist: übernommen');
        eq(q.current(), { sort: 'name', open: true }, 'Sortierung von Hand');

        const r = createProjectPrefs();
        r.fromConfig({ sort: 'recent', open: true }, 0);
        r.choose({ open: false }, 10);
        eq(r.fromConfig({ sort: 'recent', open: true }, 20), false, 'Echo: klappt nicht auf');
        eq(r.fromConfig({ sort: 'recent', open: true }, 100000), false, 'auch später nie, solange der Owner hier zugeklappt hat (K7)');
        eq(r.fromConfig({ sort: 'created', open: true }, 100010), true, 'die Sortierung schon');
        eq(r.current(), { sort: 'created', open: false }, 'zu bleibt zu');
        r.choose({ open: true }, 200000);
        r.fromConfig({ sort: 'created', open: true }, 200010);
        eq(r.fromConfig({ sort: 'created', open: false }, 300000), true, 'zuklappen von außen geht immer (liest dann nicht)');
        eq(r.fromConfig({ sort: 'created', open: true }, 300010), true, 'letzte eigene Wahl war „auf“: aufklappen von außen erlaubt');

        const s = createProjectPrefs();
        s.choose({ open: true }, 0);
        eq(s.fromConfig({ sort: 'recent', open: false }, 10), false, 'Wahl vor dem ersten config: das config ist ein älterer Stand');
        eq(s.current().open, true, 'die Wahl bleibt');

        const u = createProjectPrefs();
        u.fromConfig({ sort: 'recent', open: false }, 0);
        eq(u.fromConfig({ sort: 'recent', open: true }, 10), true, 'ohne eigene Wahl: ein anderer Stand gilt (etwa von Hand)');
        """);

    // ---------- Reiter (artifacts-tab.js) ----------

    private const string TabSetup = """
        const outer = node('aside', 'sidebar', 'sidebar');
        const panel = node('div', 'sidebar-panel-artifacts', 'sidebar__panel artifacts-panel');
        outer.append(panel);
        document.body.append(outer);
        const sidebarKeys = [];
        outer.addEventListener('keydown', ev => sidebarKeys.push(ev.key));
        const sent = [];
        const opened = [];
        const menu = { open: spec => { opened.push(spec); return true; }, closeIfDetached() {} };
        const states = [];
        let lost = 0;
        let nowMs = NOW;
        const tab = createArtifactsTab(panel, { send: (type, fields) => sent.push([type, fields]), menu, now: () => nowMs,
          onState: s => states.push(s), onFocusLost: () => { lost++; } });
        const entry = (key, f = {}) => ({ key, url: `https://claude.ai/artifact/${key}`, title: `T ${key}`, kind: 'page', change: 'created',
          at: iso(500), version: 1, whoKind: 'lead', unseen: true, currentSession: true, ...f });
        const pe = (key, f = {}) => ({ key, url: `https://claude.ai/artifact/${key}`, title: `P ${key}`, kind: 'page', typeTitle: null,
          version: 2, deleted: false, lastChange: 'updated', lastAt: iso(300), firstAt: iso(100), sessionId: 's0',
          sessionTitle: 'Altes Gespräch', sessionStarted: null, aliases: [], ...f });
        const project = (...entries) => tab.updateProject({ entries, reading: false, progress: null });
        const byId = id => document.getElementById(id);
        const search = byId('artifacts-search');
        const toggle = byId('artifacts-project-toggle');
        const sortGroup = byId('artifacts-project-sort');
        const sortOpts = () => sortGroup.children.filter(n => n.dataset && n.dataset.sort !== undefined);
        const sortValue = () => (sortOpts().find(o => o.getAttribute('aria-checked') === 'true') ?? { dataset: {} }).dataset.sort;
        const pickSort = v => sortOpts().find(o => o.dataset.sort === v).click();
        const content = byId('artifacts-project-content');
        const isRow = n => n.className.split(' ').includes('artifact-row');
        const keysIn = id => walk(byId(id), isRow).map(n => n.dataset.key);
        const rowOf = key => walk(panel, n => isRow(n) && n.dataset.key === key)[0];
        const mainOf = key => one(rowOf(key), 'artifact-row__main');
        // Kopf „Ganzes Projekt“ als Text im alten Format: Wort, Zahl, Zusatz (die Teile prüft Kopf_der_Gruppen_als_Wort_und_Zahl).
        const head = () => {
          const count = one(toggle, 'wb-count');
          const extra = text(toggle, 'artifacts-project__extra');
          return text(toggle, 'artifacts-project__label') + (count.hidden ? '' : ` (${count.textContent})`) + (extra === '' ? '' : ` · ${extra}`);
        };
        const visibles = () => sent.filter(m => m[0] === 'artifacts-project-visible').map(m => m[1].visible);
        const prefsSent = () => sent.filter(m => m[0] === 'artifacts-project-prefs').map(m => m[1]);
        const typeIn = value => { search.value = value; search.fire('input'); };

        """;

    private static void CheckTab(string body) =>
        JsModule.Load("artifacts-tab.js", "artifact-project-prefs.js", "artifact-format.js", "icons.js").Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + TabSetup + body);

    [Fact]
    public void Aufbau_Suchfeld_Gruppen_Sortierung_und_Hinweis() => CheckTab("""
        eq([search.tagName, search.getAttribute('type'), search.getAttribute('placeholder'), search.getAttribute('aria-label')],
          ['INPUT', 'search', 'Name suchen …', 'Artefakte nach Namen suchen'], 'Suchfeld oben');
        eq(text(panel, 'artifacts-group__head'), 'Dieses Gespräch', 'Kopf „Dieses Gespräch“');
        eq([text(panel, 'artifacts-empty'), text(panel, 'artifacts-hint')],
          ['Noch keine Artefakte in diesem Gespräch.', 'Erstellt oder ändert Claude eins, steht es hier – mit Zeit der letzten Änderung.'],
          'leer: der bisherige Text');
        eq([toggle.tagName, toggle.getAttribute('type'), toggle.getAttribute('aria-expanded'), toggle.getAttribute('aria-controls'),
          text(toggle, 'artifacts-project__arrow'), head()],
          ['BUTTON', 'button', 'false', 'artifacts-project-content', ICONS[PROJECT_ARROW_ICONS.closed], 'Ganzes Projekt'], 'Kopf „Ganzes Projekt“ als Knopf, zu, Zahl noch unbekannt');
        eq(one(toggle, 'artifacts-project__arrow').getAttribute('aria-hidden'), 'true', 'Pfeil nur Zierde (aria-expanded trägt den Zustand)');
        eq([sortGroup.tagName, sortGroup.getAttribute('role'), sortGroup.getAttribute('aria-label'), sortGroup.className.split(' ').includes('wb-seg')],
          ['DIV', 'radiogroup', 'Sortierung', true], 'Sortierung als Segment (radiogroup)');
        eq(sortOpts().map(o => [o.tagName, o.getAttribute('role'), o.dataset.sort, o.textContent, o.className.split(' ').includes('wb-seg__opt')]),
          [['BUTTON', 'radio', 'recent', 'Zuletzt', true], ['BUTTON', 'radio', 'name', 'Name', true], ['BUTTON', 'radio', 'created', 'Erstellt', true]], 'drei Optionen');
        eq(sortOpts().map(o => [o.getAttribute('aria-checked'), o.getAttribute('tabindex')]), [['true', '0'], ['false', '-1'], ['false', '-1']],
          'genau eine gewählt, genau eine Haltestelle');
        eq(sortOpts().every(o => o.getAttribute('type') === 'button'), true, 'Knöpfe ohne Absenden');
        eq(content.hidden, true, 'zugeklappt bis zum ersten Aufklappen');
        eq(PROJECT_ARROW_ICONS, { open: 'chevronDown', closed: 'chevronRight' }, 'Pfeil als Symbolname');
        eq(one(toggle, 'artifacts-project__arrow').childNodes.map(n => [n.className, n.textContent]), [['wb-icon wb-icon--small', ICONS.chevronRight]], 'Pfeil zu: Symbol 12 px');
        eq(walk(panel, n => n.childNodes.some(c => c.nodeType === 3 && c.data.includes('Frühere Sitzung'))).length, 0, 'keine „Frühere Sitzung“');
        eq(walk(panel, n => n.dataset && n.dataset.group !== undefined).map(n => n.dataset.group), ['current', 'project'], 'zwei Gruppen');
        const stops = walk(panel, n => [search, toggle].includes(n) || n.id === 'artifacts-current-list' || n.id === 'artifacts-project-list'
          || (n.getAttribute('role') === 'radio' && n.getAttribute('tabindex') === '0'));
        eq(stops.map(n => n.id || `sort:${n.dataset.sort}`), ['artifacts-search', 'artifacts-current-list', 'artifacts-project-toggle', 'sort:recent', 'artifacts-project-list'],
          'Reihenfolge: Suchfeld → „Dieses Gespräch“ → Kopf → Sortierung → „Ganzes Projekt“');
        eq([byId('artifacts-current-list').getAttribute('role'), byId('artifacts-project-list').getAttribute('role')], ['list', 'list'], 'Listen');
        toggle.click();
        eq([toggle.getAttribute('aria-expanded'), text(toggle, 'artifacts-project__arrow'), content.hidden], ['true', ICONS[PROJECT_ARROW_ICONS.open], false], 'aufgeklappt');
        eq(text(panel, 'artifacts-project__note'),
          'Nur Artefakte aus Claudes Gesprächen in diesem Ordner; Titel und „gelöscht“ nach dem Stand dieser Gespräche.', 'fester Hinweis');
        eq(one(panel, 'artifacts-project__empty').hidden, true, 'vor der ersten Nachricht: kein Leertext (noch unbekannt)');
        project();
        eq([text(panel, 'artifacts-project__empty'), one(panel, 'artifacts-project__empty').hidden, head()],
          ['Noch keine Artefakte in diesem Ordner.', false, 'Ganzes Projekt (0)'], 'leer, sobald das Verzeichnis geantwortet hat');
        """);

    // Köpfe der Gruppen als Wort (.files-group__label) und Zahl (.wb-count) statt „GANZES PROJEKT (4)“.
    [Fact]
    public void Kopf_der_Gruppen_als_Wort_und_Zahl() => CheckTab("""
        tab.update({ artifacts: [entry('a1'), entry('a2')] });
        project(pe('p1'), pe('p2'), pe('p3'), pe('p4'));
        const cur = one(panel, 'artifacts-group__head');
        eq(cur.childNodes.map(n => n.className), ['files-group__label', 'wb-count'], '„Dieses Gespräch“: Wort und Zahl');
        eq([one(cur, 'files-group__label').textContent, one(cur, 'wb-count').textContent, one(cur, 'wb-count').hidden], ['Dieses Gespräch', '2', false], 'Zahl der Einträge');
        eq(toggle.childNodes.map(n => n.className), ['artifacts-project__arrow', 'artifacts-project__label', 'wb-count', 'artifacts-project__extra'],
          '„Ganzes Projekt“: Pfeil, Wort, Zahl, Zusatz');
        eq([text(toggle, 'artifacts-project__label'), one(toggle, 'wb-count').textContent, one(toggle, 'wb-count').hidden, text(toggle, 'artifacts-project__extra')],
          ['Ganzes Projekt', '4', false, ''], 'Wort und Zahl getrennt');
        typeIn('P p');
        eq([text(toggle, 'artifacts-project__label'), one(toggle, 'wb-count').hidden, text(toggle, 'artifacts-project__extra')], ['Ganzes Projekt', true, '4 Treffer'],
          'Suche: keine Zahl, Zusatz „4 Treffer“');
        typeIn('');
        tab.updateProject({ entries: null, reading: true, progress: 37 });
        eq([one(toggle, 'wb-count').textContent, text(toggle, 'artifacts-project__extra')], ['4', 'liest nach … 37 %'], 'Lesen im Zusatz, Zahl bleibt');
        eq(one(toggle, 'artifacts-project__extra').getAttribute('aria-hidden'), null, 'der Zusatz bleibt gesprochener Text des Knopfs');
        """);

    // Zeile mit Symbol der Art, Bezug mit Symbol, Punkt „neu“ ohne Text, Aktion „Öffnen“ mit Symbol.
    [Fact]
    public void Zeile_mit_Art_Bezug_und_Punkt() => CheckTab("""
        tab.update({ artifacts: [entry('a1', { kind: 'page', change: 'updated' }), entry('a2', { kind: 'markdown', change: 'created', unseen: false })] });
        const r = rowOf('a1');
        eq(one(r, 'artifact-row__symbol').childNodes.map(n => [n.className, n.textContent]), [['wb-icon', ICONS[ARTIFACT_KIND_ICONS.page]]], 'Symbol der Art');
        eq(one(rowOf('a2'), 'artifact-row__symbol').childNodes.map(n => n.textContent), [ICONS[ARTIFACT_KIND_ICONS.markdown]], 'Art Markdown');
        const meta = one(r, 'artifact-row__meta');
        eq(meta.childNodes.map(n => n.className), ['artifact-row__change', 'artifact-row__meta-text'], 'Bezug: Symbol, dann Zeile 2');
        eq(one(meta, 'artifact-row__change').childNodes.map(n => [n.className, n.textContent]), [['wb-icon wb-icon--small', ICONS.changed]], 'Bezug „geändert“ (klein)');
        eq(one(rowOf('a2'), 'artifact-row__change').childNodes.map(n => n.textContent), [ICONS.added], 'Bezug „neu“');
        eq(one(r, 'artifact-row__change').getAttribute('aria-hidden'), 'true', 'Symbol nur Zierde (Zeile 2 nennt den Bezug als Wort)');
        eq(text(r, 'artifact-row__meta-text').startsWith('Seite · geändert '), true, 'Zeile 2 mit Wörtern');
        const dot = one(r, 'artifact-row__dot');
        eq([dot.textContent, dot.hidden, dot.getAttribute('aria-hidden'), text(r, 'visually-hidden')], ['', false, 'true', 'Neu: '], 'Punkt ohne Text, gesprochen „Neu“');
        eq([one(rowOf('a2'), 'artifact-row__dot').hidden, text(rowOf('a2'), 'visually-hidden')], [true, ''], 'gesehen: kein Punkt, nichts gesprochen');
        const open = one(r, 'file-action');
        eq(open.childNodes.map(n => [n.className, n.textContent]), [['wb-icon wb-icon--small', ICONS.external], ['file-action__label', 'Öffnen']], '„Öffnen“ mit Symbol, ohne Pfeilzeichen');
        """);

    // Sortierung als Segment – Klick und Pfeiltasten wählen (und fokussieren), je Wechsel eine Meldung.
    [Fact]
    public void Sortierung_mit_Pfeiltasten() => CheckTab("""
        project(pe('p1', { title: 'Zebra', lastAt: iso(300) }), pe('p2', { title: 'Apfel', lastAt: iso(200) }));
        toggle.click();
        const opt = v => sortOpts().find(o => o.dataset.sort === v);
        const state = () => [sortValue(), sortOpts().map(o => o.getAttribute('tabindex')).join(','), prefsSent().length];
        eq(state(), ['recent', '0,-1,-1', 1], 'Anfang (die Meldung gehört dem Aufklappen)');
        opt('name').click();
        eq([state(), keysIn('artifacts-project-list')], [['name', '-1,0,-1', 2], ['p2', 'p1']], 'Klick auf „Name“');
        eq(prefsSent().at(-1), { sort: 'name', open: true }, 'meldet sort und open');
        opt('name').click();
        eq(prefsSent().length, 2, 'dieselbe Wahl: keine zweite Meldung');
        opt('name').focus();
        const right = opt('name').fire('keydown', { key: 'ArrowRight' });
        eq([right.prevented, state(), document.activeElement === opt('created')], [true, ['created', '-1,-1,0', 3], true], 'Pfeil rechts wählt und fokussiert');
        opt('created').fire('keydown', { key: 'ArrowRight' });
        eq([state(), document.activeElement === opt('created')], [['created', '-1,-1,0', 3], true], 'am Ende: nichts');
        opt('created').fire('keydown', { key: 'ArrowLeft' });
        eq([state(), document.activeElement === opt('name')], [['name', '-1,0,-1', 4], true], 'Pfeil links');
        opt('name').fire('keydown', { key: 'Home' });
        eq([state(), document.activeElement === opt('recent')], [['recent', '0,-1,-1', 5], true], 'Pos1');
        opt('recent').fire('keydown', { key: 'End' });
        eq([state(), document.activeElement === opt('created')], [['created', '-1,-1,0', 6], true], 'Ende');
        const mod = opt('created').fire('keydown', { key: 'ArrowLeft', ctrlKey: true });
        eq([mod.prevented, state()], [false, ['created', '-1,-1,0', 6]], 'mit Strg: nichts');
        opt('created').fire('keydown', { key: 'ArrowUp' });
        eq(sortValue(), 'name', 'Pfeil oben wie links');
        opt('name').fire('keydown', { key: 'Enter' });
        eq(prefsSent().length, 7, 'Enter auf der gewählten Option: keine neue Meldung');
        """);

    // Die Zahl erscheint erst, wenn sie bekannt ist (erste Nachricht artifacts-project mit Liste).
    [Fact]
    public void Zahl_erst_wenn_bekannt() => CheckTab("""
        tab.update({ artifacts: [entry('a1'), entry('e1', { currentSession: false, at: iso(200) })] });
        eq(head(), 'Ganzes Projekt', 'frühere Einträge des Trackers allein: Zahl noch unbekannt');
        toggle.click();
        eq([keysIn('artifacts-project-list'), one(panel, 'artifacts-project__empty').hidden], [['e1'], true], 'die Zeilen kommen sofort aus dem Tracker');
        typeIn('e1');
        eq(head(), 'Ganzes Projekt', 'auch bei Suche ohne Treffer-Zahl');
        typeIn('');
        tab.updateProject({ entries: null, reading: true, progress: 5 });
        eq(head(), 'Ganzes Projekt · liest nach … 5 %', 'Lesestand ohne Liste: Zahl weiter unbekannt');
        project(pe('p1'));
        eq(head(), 'Ganzes Projekt (2)', 'erste Liste: p1 und e1');
        tab.updateProject({ entries: null, reading: false, progress: null });
        eq(head(), 'Ganzes Projekt (2)', 'entries null danach: die Zahl bleibt');
        """);

    // Der Kopf schaltet über onPress – eine gehaltene Eingabetaste schaltet genau einmal.
    [Fact]
    public void Kopf_mit_gehaltener_Eingabetaste_schaltet_einmal() => CheckTab("""
        tab.shown();
        toggle.focus();
        const first = toggle.fire('keydown', { key: 'Enter' });
        const repeats = [1, 2, 3].map(() => toggle.fire('keydown', { key: 'Enter', repeat: true }));
        eq([first.prevented, repeats.map(r => r.prevented), toggle.getAttribute('aria-expanded')], [true, [true, true, true], 'true'],
          'Enter schaltet beim Drücken, Wiederholungen ohne Klick des Browsers und ohne Wirkung');
        eq([visibles(), prefsSent()], [[true], [{ sort: 'recent', open: true }]], 'genau eine Meldung je Art');
        toggle.click();
        eq([toggle.getAttribute('aria-expanded'), visibles(), prefsSent().length], ['false', [true, false], 2], 'Klick wie bisher');
        toggle.fire('keydown', { key: 'Enter', ctrlKey: true });
        eq(toggle.getAttribute('aria-expanded'), 'false', 'Strg+Enter: nichts');
        """);

    // Das Esc, das das Suchfeld geleert hat, verschluckt seine Wiederholungen bis zum Loslassen.
    [Fact]
    public void Gehaltenes_Esc_leert_nur_und_erreicht_die_Seitenleiste_nicht() => CheckTab("""
        tab.update({ artifacts: [entry('a1', { title: 'Plan' }), entry('a2', { title: 'Notiz' })] });
        search.focus();
        typeIn('plan');
        const first = search.fire('keydown', { key: 'Escape' });
        const repeats = [1, 2, 3].map(() => search.fire('keydown', { key: 'Escape', repeat: true }));
        eq([first.prevented, repeats.map(r => r.prevented), sidebarKeys, search.value, keysIn('artifacts-current-list')],
          [true, [true, true, true], [], '', ['a1', 'a2']], 'Wiederholungen verschluckt (preventDefault, stopPropagation)');
        search.fire('keyup', { key: 'Escape' });
        const second = search.fire('keydown', { key: 'Escape' });
        eq([second.prevented, sidebarKeys], [false, ['Escape']], 'nach dem Loslassen: ein zweites Esc gehört der Seitenleiste');
        search.fire('keydown', { key: 'Escape', repeat: true });
        eq(sidebarKeys, ['Escape', 'Escape'], 'dessen Wiederholungen wie bisher (es hat nichts geleert)');
        search.fire('keyup', { key: 'Escape' });
        typeIn('x');
        search.fire('keydown', { key: 'Escape' });
        const fresh = search.fire('keydown', { key: 'Escape' });
        eq([fresh.prevented, sidebarKeys.length], [false, 3], 'ein neues Drücken ohne keyup beendet das Verschlucken');
        typeIn('y');
        search.fire('keydown', { key: 'Escape' });
        search.fire('blur');
        search.fire('keydown', { key: 'Escape', repeat: true });
        eq(sidebarKeys.length, 4, 'blur beendet das Verschlucken');
        """);

    // offenes Kontextmenü an einer Zeile von „Ganzes Projekt“ hält die Anordnung, sein Schließen ordnet neu.
    [Fact]
    public void Kontextmenue_haelt_die_Anordnung_in_Ganzes_Projekt() => CheckTab("""
        project(pe('p1', { lastAt: iso(300) }), pe('p2', { lastAt: iso(200) }));
        toggle.click();
        eq(keysIn('artifacts-project-list'), ['p1', 'p2'], 'Zuletzt');
        mainOf('p2').fire('contextmenu', { clientX: 5, clientY: 5 });
        const spec = opened.at(-1);
        project(pe('p1', { lastAt: iso(100) }), pe('p2', { lastAt: iso(200) }), pe('p3', { lastAt: iso(400) }));
        eq(keysIn('artifacts-project-list'), ['p1', 'p2', 'p3'], 'Menü offen: Anordnung hält, neue ans Ende');
        spec.onHidden();
        eq(keysIn('artifacts-project-list'), ['p3', 'p2', 'p1'], 'Menü zu: neu geordnet');
        """);

    [Fact]   // Name gelesener Artefakte: gelesene Einträge zeigen ihren Titel in beiden Gruppen, ohne Titel die Kurzkennung
    public void Gelesene_Eintraege_zeigen_den_Titel() => CheckTab("""
        tab.update({ artifacts: [entry('a1', { change: 'read', title: 'Quartalsbericht Q3', unseen: false }),
          entry('a2', { change: 'read', title: null, url: 'https://claude.ai/artifact/geteilt-ohne-titel-5678', unseen: false })] });
        project(pe('p1', { lastChange: 'read', title: 'Teams-Protokoll' }),
          pe('p2', { lastChange: 'read', title: null, url: 'https://claude.ai/artifact/teams-ohne-titel-9999' }));
        toggle.click();
        eq([text(rowOf('a1'), 'artifact-row__title'), text(rowOf('a2'), 'artifact-row__title')], ['Quartalsbericht Q3', 'geteilt-ohne'], '„Dieses Gespräch“');
        eq([text(rowOf('p1'), 'artifact-row__title'), text(rowOf('p2'), 'artifact-row__title')], ['Teams-Protokoll', 'teams-ohne-t'], '„Ganzes Projekt“');
        eq(text(rowOf('p1'), 'artifact-row__meta-text').includes('gelesen'), true, 'Zeile 2 nennt „gelesen“');
        """);

    [Fact]
    public void Zeilen_der_Gruppen_und_Nachricht_artifacts_project() => CheckTab("""
        tab.update({ artifacts: [entry('a1'), entry('e1', { currentSession: false, at: iso(200) })] });
        project(pe('p1', { sessionTitle: 'Stufe 6 umsetzen' }),
          pe('p2', { deleted: true, lastChange: 'linked', sessionTitle: null, sessionStarted: iso(0) }),
          pe('x1', { aliases: ['a1'] }));
        eq(head(), 'Ganzes Projekt (3)', 'Zahl: p1, p2 und e1 (x1 ist a1 aus diesem Gespräch)');
        eq(keysIn('artifacts-current-list'), ['a1'], '„Dieses Gespräch“');
        eq(keysIn('artifacts-project-list'), [], 'zugeklappt: keine Zeilen gebaut');
        eq(one(panel, 'artifacts-none').hidden, true, 'Leertext weg');
        toggle.click();
        eq(keysIn('artifacts-project-list'), ['p1', 'p2', 'e1'], '„Zuletzt“: neueste oben, frühere Sitzung dabei');
        eq([text(rowOf('p1'), 'artifact-row__session'), one(rowOf('p1'), 'artifact-row__session').hidden], ['Gespräch „Stufe 6 umsetzen“', false], 'Zeile 3');
        const d = new Date(iso(0));
        eq(text(rowOf('p2'), 'artifact-row__session'),
          `Gespräch vom ${String(d.getDate()).padStart(2, '0')}.${String(d.getMonth() + 1).padStart(2, '0')}.`, 'Zeile 3 ohne Titel');
        eq([rowOf('p2').className, text(rowOf('p2'), 'artifact-row__meta-text').endsWith(' · gelöscht')], ['artifact-row artifact-row--deleted', true],
          'gelöscht: durchgestrichen, Zeile 2 endet mit „gelöscht“ (R6-2)');
        eq(one(rowOf('e1'), 'artifact-row__dot').hidden, true, 'keine Punkte in „Ganzes Projekt“');
        eq([one(rowOf('e1'), 'artifact-row__session').hidden, text(rowOf('e1'), 'artifact-row__session')], [true, ''], 'früherer Eintrag ohne Gespräch');
        eq([one(rowOf('a1'), 'artifact-row__dot').hidden, one(rowOf('a1'), 'artifact-row__session').hidden], [false, true],
          '„Dieses Gespräch“: Punkt wie Stufe A, keine Zeile 3');

        tab.updateProject({ entries: null, reading: true, progress: 37 });
        eq([keysIn('artifacts-project-list'), head()], [['p1', 'p2', 'e1'], 'Ganzes Projekt (3) · liest nach … 37 %'], 'entries null: Liste bleibt, Lesestand im Kopf');
        tab.updateProject({ entries: null, reading: false, progress: null });
        eq(head(), 'Ganzes Projekt (3)', 'fertig gelesen');
        tab.updateProject(null);
        eq(keysIn('artifacts-project-list'), ['p1', 'p2', 'e1'], 'kaputte Nachricht: nichts');

        tab.update({ artifacts: [entry('a1'), entry('e1', { currentSession: false, at: iso(200) }), entry('p1', { at: iso(550) })] });
        eq([keysIn('artifacts-current-list'), keysIn('artifacts-project-list')], [['p1', 'a1'], ['p2', 'e1']],
          'Live-Bezug: p1 wandert nach „Dieses Gespräch“, steht nur einmal');
        eq(one(rowOf('p1'), 'artifact-row__session').hidden, true, 'dort ohne Zeile 3');
        eq(sent.filter(m => m[0] === 'artifacts-project-visible'), [], 'nie sichtbar gewesen: keine Meldung');
        """);

    [Fact]
    public void Suche_filtert_beide_Gruppen_zugeklappt_bleibt_zu_Esc() => CheckTab("""
        tab.update({ artifacts: [entry('a1', { title: 'Plan Stufe C' }), entry('a2', { title: 'Notizen' })] });
        project(pe('p1', { title: 'Stufenplan (alt)' }), pe('p2', { title: 'Bericht' }));
        typeIn('PLAN');
        eq(keysIn('artifacts-current-list'), ['a1'], 'filtert „Dieses Gespräch“ sofort beim Tippen, Groß/klein egal');
        eq([toggle.getAttribute('aria-expanded'), head(), content.hidden], ['false', 'Ganzes Projekt · 1 Treffer', true],
          'zugeklappt bleibt zu, der Kopf zeigt die Treffer');
        eq(visibles(), [], 'Suche liest nichts');
        toggle.click();
        eq(keysIn('artifacts-project-list'), ['p1'], 'aufgeklappt: nur die Treffer');
        typeIn('(');
        eq([keysIn('artifacts-current-list'), keysIn('artifacts-project-list'), head()], [[], ['p1'], 'Ganzes Projekt · 1 Treffer'],
          'Sonderzeichen als reiner Teiltext');
        eq([one(panel, 'artifacts-nohits').hidden, text(panel, 'artifacts-nohits'), one(panel, 'artifacts-none').hidden], [false, 'Keine Treffer.', true],
          '„Dieses Gespräch“ ohne Treffer');
        typeIn('   ');
        eq([keysIn('artifacts-current-list'), head(), one(panel, 'artifacts-nohits').hidden], [['a1', 'a2'], 'Ganzes Projekt (2)', true], 'nur Leerraum: keine Suche');
        typeIn('Bericht');
        search.focus();
        const esc1 = search.fire('keydown', { key: 'Escape' });
        eq([esc1.prevented, search.value, sidebarKeys, keysIn('artifacts-current-list'), head()], [true, '', [], ['a1', 'a2'], 'Ganzes Projekt (2)'],
          'Esc im vollen Feld leert es und erreicht die Seitenleiste nicht');
        const esc2 = search.fire('keydown', { key: 'Escape' });
        eq([esc2.prevented, sidebarKeys], [false, ['Escape']], 'Esc im leeren Feld geht an die Seitenleiste');
        typeIn('x');
        const composing = search.fire('keydown', { key: 'Escape', isComposing: true });
        eq([composing.prevented, search.value], [false, 'x'], 'in einer IME-Komposition nicht');
        """);

    [Fact]
    public void Sortierung_ordnet_sofort_und_meldet_die_Wahl() => CheckTab("""
        project(pe('p1', { title: 'Zebra', lastAt: iso(300), firstAt: iso(10) }), pe('p2', { title: 'äpfel', lastAt: iso(200), firstAt: iso(250) }),
          pe('p3', { title: 'Mango', lastAt: iso(250), firstAt: iso(50) }));
        toggle.click();
        eq(keysIn('artifacts-project-list'), ['p1', 'p3', 'p2'], 'Zuletzt');
        pickSort('name');
        eq(keysIn('artifacts-project-list'), ['p2', 'p3', 'p1'], 'Name (ä wie a)');
        pickSort('created');
        eq(keysIn('artifacts-project-list'), ['p2', 'p3', 'p1'], 'Erstellt: erster Bezug, neueste oben');
        eq(prefsSent(), [{ sort: 'recent', open: true }, { sort: 'name', open: true }, { sort: 'created', open: true }], 'jede Wahl des Owners');
        panel.clientHeight = 300;   // sichtbar (frozen() vergisst die Maus über einem verborgenen Reiter)
        panel.fire('pointerenter');
        pickSort('recent');
        eq(keysIn('artifacts-project-list'), ['p1', 'p3', 'p2'], 'eigene Wahl ordnet auch unter der Maus sofort');
        project(pe('p1', { title: 'Zebra', lastAt: iso(100) }), pe('p2', { title: 'äpfel', lastAt: iso(200) }), pe('p3', { title: 'Mango', lastAt: iso(250) }),
          pe('p4', { title: 'Neu', lastAt: iso(400) }));
        eq(keysIn('artifacts-project-list'), ['p1', 'p3', 'p2', 'p4'], 'Daten des Hosts unter der Maus: Anordnung hält, neue ans Ende');
        panel.fire('pointerleave');
        eq(keysIn('artifacts-project-list'), ['p4', 'p3', 'p2', 'p1'], 'beim Verlassen neu geordnet');
        """);

    [Fact]
    public void Sichtbarkeit_nur_bei_Aenderung_und_nur_sichtbar_und_aufgeklappt() => CheckTab("""
        tab.shown();
        eq(visibles(), [], 'zugeklappt: nicht sichtbar, keine Meldung');
        toggle.click();
        eq([visibles(), prefsSent()], [[true], [{ sort: 'recent', open: true }]], 'aufklappen bei sichtbarem Reiter: visible, dann die Wahl');
        tab.shown();
        eq(visibles(), [true], 'nur bei Änderung');
        tab.setCovered(true);
        tab.setCovered(false);
        tab.hidden();
        tab.shown();
        toggle.click();
        eq(visibles(), [true, false, true, false, true, false], 'belegt, frei, verborgen, gezeigt, zugeklappt');
        eq(prefsSent().at(-1), { sort: 'recent', open: false }, 'zuklappen meldet die Wahl');
        tab.hidden();
        toggle.click();
        eq(visibles().length, 6, 'aufgeklappt bei verborgenem Reiter: nichts');
        tab.setCovered(true);
        tab.shown();
        eq(visibles().length, 6, 'gezeigt, aber belegt: nichts');
        tab.setCovered(false);
        eq(visibles().at(-1), true, 'frei: sichtbar');
        pickSort('name');
        eq([visibles().length, prefsSent().at(-1)], [7, { sort: 'name', open: true }], 'Sortierung meldet nur die Wahl');
        """);

    [Fact]
    public void Echo_von_config_klappt_nie_auf() => CheckTab("""
        tab.setPrefs({ sort: 'name', open: true });
        eq([toggle.getAttribute('aria-expanded'), sortValue(), prefsSent()], ['true', 'name', []], 'erstes config gilt ganz, ohne Meldung zurück');
        eq(visibles(), [], 'aufgeklappt, aber der Reiter ist nicht zu sehen');
        tab.shown();
        eq(visibles(), [true], 'liest erst, wenn sichtbar (AV6)');
        toggle.click();
        eq([toggle.getAttribute('aria-expanded'), visibles().at(-1), prefsSent()], ['false', false, [{ sort: 'name', open: false }]], 'Owner klappt zu');
        tab.setPrefs({ sort: 'name', open: true });
        eq([toggle.getAttribute('aria-expanded'), visibles().length], ['false', 2], 'Echo eines älteren Stands: bleibt zu, liest nicht');
        nowMs += 60000;
        tab.setPrefs({ sort: 'name', open: true });
        eq(toggle.getAttribute('aria-expanded'), 'false', 'auch später nicht: der Owner hat in dieser Seite zugeklappt');
        tab.setPrefs({ sort: 'created', open: true });
        eq([sortValue(), toggle.getAttribute('aria-expanded'), prefsSent().length, visibles().length], ['created', 'false', 1, 2],
          'abweichende Sortierung übernommen, ohne Meldung zurück; zu bleibt zu');
        """);

    [Fact]
    public void Tastatur_eine_Haltestelle_je_Liste_und_Fokusregeln() => CheckTab("""
        focusEvents = true;
        tab.update({ artifacts: [entry('a1'), entry('a2', { at: iso(400) })] });
        project(pe('p1'), pe('p2', { lastAt: iso(250) }), pe('p3', { lastAt: iso(200) }));
        toggle.click();
        eq(['a1', 'a2', 'p1', 'p2', 'p3'].map(k => mainOf(k).getAttribute('tabindex')), ['0', '-1', '0', '-1', '-1'], 'eine Haltestelle je Liste');
        mainOf('a1').focus();
        const down = mainOf('a1').fire('keydown', { key: 'ArrowDown' });
        eq([down.prevented, document.activeElement === mainOf('a2')], [true, true], '↓ in „Dieses Gespräch“');
        mainOf('a2').fire('keydown', { key: 'ArrowDown' });
        eq(document.activeElement === mainOf('a2'), true, '↓ am Ende bleibt in der Liste (nicht in die nächste Gruppe)');
        mainOf('p1').focus();
        mainOf('p1').fire('keydown', { key: 'End' });
        eq(document.activeElement === mainOf('p3'), true, 'Ende in „Ganzes Projekt“');
        mainOf('p3').fire('keydown', { key: 'Home' });
        eq(document.activeElement === mainOf('p1'), true, 'Pos1');
        eq(['a1', 'a2', 'p1', 'p2', 'p3'].map(k => mainOf(k).getAttribute('tabindex')), ['-1', '0', '0', '-1', '-1'], 'Haltestellen folgen dem Fokus');
        tab.focus();
        eq(document.activeElement === mainOf('a2'), true, 'focus(): Haltestelle von „Dieses Gespräch“');

        mainOf('p1').focus();
        project(pe('p2', { lastAt: iso(250) }), pe('p3', { lastAt: iso(200) }));
        eq(document.activeElement === mainOf('p2'), true, 'verschwundene Zeile: die nächste derselben Liste');
        project();
        eq([document.activeElement === toggle, lost], [true, 0], 'Liste leer: der Kopf der Gruppe');
        project(pe('p1'));
        mainOf('p1').focus();
        toggle.click();
        eq([document.activeElement === toggle, keysIn('artifacts-project-list')], [true, []], 'zugeklappt mit Fokus in der Liste: der Kopf');
        mainOf('a2').focus();
        tab.update({ artifacts: [] });
        eq(lost, 1, '„Dieses Gespräch“ leer: onFocusLost (der Reiter, wie Stufe A)');
        project();
        tab.focus();
        eq(document.activeElement === search, true, 'focus() ohne Zeilen: das Suchfeld');
        """);

    [Fact]
    public void Oeffnen_und_Kontextmenue_aus_Ganzes_Projekt() => CheckTab("""
        project(pe('p1'), pe('p2', { deleted: true, lastChange: 'deleted' }));
        toggle.click();
        sent.length = 0;
        mainOf('p1').fire('click', { detail: 1 });
        eq(sent, [['open-link', { uri: 'https://claude.ai/artifact/p1' }], ['artifact-seen', { key: 'p1' }]], 'ohne Anzeige: open-link wie Stufe A');
        sent.length = 0;
        tab.setInApp(true);
        mainOf('p1').fire('keydown', { key: 'Enter' });
        eq(sent, [['artifact-view-open', { key: 'p1' }], ['artifact-seen', { key: 'p1' }]], 'mit Anzeige: nur der Schlüssel');
        sent.length = 0;
        mainOf('p2').fire('click', { detail: 1 });
        eq(sent, [], 'gelöschter Eintrag öffnet nicht');
        eq([one(rowOf('p2'), 'artifact-row__actions').children.every(b => b.hidden)], [true], 'gelöscht: ohne „Öffnen“ und „Link kopieren“');
        mainOf('p1').fire('contextmenu', { clientX: 5, clientY: 5 });
        eq(opened.at(-1).items.map(i => i.label), ['Im Cockpit anzeigen', 'Als Reiter in der Zentrale öffnen', 'Öffnen', 'Link kopieren'],
          'Kontextmenü mit Anzeige: dazu „Als Reiter in der Zentrale öffnen“ (MA12)');
        sent.length = 0;
        opened.at(-1).onChoose(opened.at(-1).items[1].id);
        eq(sent, [['artifact-tab', { action: 'to-central', key: 'p1' }]], 'der Eintrag schickt nur Aktion und Schlüssel');
        tab.setInApp(false);
        mainOf('p1').fire('contextmenu', { clientX: 5, clientY: 5 });
        eq(opened.at(-1).items.map(i => i.label), ['Öffnen', 'Link kopieren'], 'ohne Anzeige unverändert');
        tab.setInApp(true);
        const before = opened.length;
        mainOf('p2').fire('contextmenu', { clientX: 5, clientY: 5 });
        eq(opened.length, before, 'gelöschter Eintrag: kein Menü');
        """);

    // Zeile, Zahl und Punkt am Reiter folgen „gelöscht“ aus dem Verzeichnis.
    [Fact]
    public void Im_Verzeichnis_geloescht_zaehlt_nicht_und_oeffnet_nicht() => CheckTab("""
        tab.update({ artifacts: [entry('a1'), entry('x', { change: 'linked', unseen: false, kind: null, version: null })] });
        eq(states.at(-1), { count: 2, dot: true }, 'vorher: beide');
        project(pe('X', { deleted: true, kind: 'doc', version: 4, aliases: ['x'] }));
        eq(states.at(-1), { count: 1, dot: true }, 'im Verzeichnis gelöscht: zählt nicht mehr');
        eq([rowOf('x').className, one(rowOf('x'), 'artifact-row__actions').children.every(b => b.hidden)],
          ['artifact-row artifact-row--deleted', true], 'durchgestrichen, ohne „Öffnen“ und „Link kopieren“');
        const meta = text(rowOf('x'), 'artifact-row__meta-text');
        eq([meta.startsWith('Doc · von dir verlinkt '), meta.endsWith(' · Version 4 · Lead · gelöscht')], [true, true], 'Art und Version aus dem Verzeichnis');
        sent.length = 0;
        mainOf('x').fire('click', { detail: 1 });
        eq(sent, [], 'öffnet nicht');
        """);

    // Die Suche meldet Bildschirmlesern die Treffer über eine Live-Region, nur bei Änderung des Texts.
    [Fact]
    public void Suche_meldet_Treffer_ueber_eine_Live_Region() => CheckTab("""
        const status = byId('artifacts-search-status');
        eq([status.getAttribute('aria-live'), status.className, status.textContent, status.parentNode === search.parentNode],
          ['polite', 'visually-hidden', '', true], 'Live-Region neben dem Suchfeld, leer ohne Suche');
        tab.update({ artifacts: [entry('a1', { title: 'Plan Stufe C' }), entry('a2', { title: 'Notizen' })] });
        eq(status.textContent, '', 'ohne Suche still');
        typeIn('plan');
        eq(status.textContent, '1 Treffer in diesem Gespräch', 'vor der ersten Liste des Verzeichnisses: nur dieses Gespräch');
        project(pe('p1', { title: 'Stufenplan' }), pe('p2', { title: 'Bericht' }));
        eq(status.textContent, '1 Treffer in diesem Gespräch, 1 im ganzen Projekt', 'mit Liste: beide Gruppen (auch zugeklappt)');
        const first = status.childNodes[0];
        project(pe('p1', { title: 'Stufenplan' }), pe('p2', { title: 'Bericht', lastAt: iso(320) }));
        tab.updateProject({ entries: null, reading: true, progress: 40 });
        tab.update({ artifacts: [entry('a1', { title: 'Plan Stufe C' }), entry('a2', { title: 'Notizen', at: iso(600) })] });
        eq(status.childNodes[0] === first, true, 'Host-Meldungen ohne neue Zahl: nichts neu gesetzt (keine zweite Ansage)');
        typeIn('zzz');
        eq(status.textContent, 'Keine Treffer.', 'ohne Treffer');
        typeIn('bericht');
        eq(status.textContent, '0 Treffer in diesem Gespräch, 1 im ganzen Projekt', 'nur im Projekt');
        typeIn('   ');
        eq(status.textContent, '', 'nur Leerraum: keine Suche, still');
        """);

    // ---------- Verdrahtung in main.js (Quelltext) ----------

    [Fact]
    public void Main_verdrahtet_Projektgruppe_Einstellungen_und_Sichtbarkeit()
    {
        var main = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "js", "main.js"));
        Assert.Contains("bridge.on('artifacts-project', message => artifactsTab.updateProject(message));", main, StringComparison.Ordinal);
        Assert.Matches(@"bridge\.on\('config', message => artifactsTab\.setPrefs\(\{\s*sort: message\?\.sidebar\?\.artifactsProjectSort,\s*open: message\?\.sidebar\?\.artifactsProjectOpen,?\s*\}\)\);", main);
        // Sichtbar nur bei offener Schublade (onSelect kann einen Reiter auch bei geschlossener Schublade wählen).
        Assert.Matches(@"if \(id === 'artifacts' && sidebar\.isOpen\(\)\) artifactsTab\.shown\(\);\s*else artifactsTab\.hidden\(\);", main);
        Assert.DoesNotContain("bridge.on('start-state'", main, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(main, @"bridge\.on\('artifacts-project',"));
    }

    /// <summary>Reiter „Artefakte“ der Schublade in Englisch (Suchfeld, Gruppen, Sortierung, Zeilen, Menü).</summary>
    [Fact]
    public void Artefakte_Reiter_englisch() => JsModule.LoadWithQuery("?lang=en", "artifacts-tab.js", "artifact-project-prefs.js", "artifact-format.js", "icons.js")
        .Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + TabSetup + """
        eq([search.getAttribute('placeholder'), search.getAttribute('aria-label')], ['Search name…', 'Search artifacts by name'], 'Suchfeld');
        eq(text(panel, 'artifacts-group__head'), 'This conversation', 'Kopf');
        eq([text(panel, 'artifacts-empty'), text(panel, 'artifacts-hint')],
          ['No artifacts in this conversation yet.', 'When Claude creates or changes one, it appears here – with the time of the last change.'], 'leer');
        eq([head(), sortGroup.getAttribute('aria-label'), sortOpts().map(o => o.textContent)], ['Whole project', 'Sort by', ['Recent', 'Name', 'Created']], 'Projekt und Sortierung');
        toggle.click();
        eq(text(panel, 'artifacts-project__note'), 'Only artifacts from Claude\'s conversations in this folder; titles and "deleted" as of those conversations.', 'Hinweis');
        project();
        eq(text(panel, 'artifacts-project__empty'), 'No artifacts in this folder yet.', 'Projekt leer');
        tab.update({ artifacts: [entry('a1', { title: 'Plan' }), entry('a2', { title: 'Notes', at: iso(600) })] });
        eq(plainWords(walk(rowOf('a1'), n => n.tagName === 'BUTTON' && n.className.includes('file-action')).map(n => n.textContent).join('|')), 'Open|Copy link', 'Knöpfe der Zeile');
        eq(text(rowOf('a1'), 'artifact-row__meta-text').startsWith('Page · new '), true, 'Zeile 2');
        eq(text(rowOf('a1'), 'visually-hidden'), 'New: ', 'Punkt „neu“ für Bildschirmleser');
        typeIn('zzz');
        eq(byId('artifacts-search-status').textContent, 'No matches.', 'Ansage ohne Treffer');
        typeIn('');
        mainOf('a1').fire('contextmenu', { clientX: 5, clientY: 5, button: 2 });
        eq(opened.length > 0 ? opened[0].items.map(i => i.label) : 'kein Menü', ['Open', 'Copy link'], 'Kontextmenü ohne Einstellung');
        tab.setInApp(true);
        opened.length = 0;
        mainOf('a1').fire('contextmenu', { clientX: 5, clientY: 5, button: 2 });
        eq(opened.length > 0 ? opened[0].items.map(i => i.label) : 'kein Menü', ['Show in the Cockpit', 'Open as a tab in the Hub', 'Open', 'Copy link'], 'Kontextmenü mit Einstellung');
        """);
}
