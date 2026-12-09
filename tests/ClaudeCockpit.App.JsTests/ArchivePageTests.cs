// ArchivePageTests.cs – Tests für archive-page.js mit archive-list.js und archive-strand.js
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class ArchivePageTests
{
    internal const string Setup = """
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const sent = () => posted.map(j => JSON.parse(j));
        const types = () => sent().map(m => m.type);
        const logs = () => sent().filter(m => m.type === 'log');
        const last = type => sent().filter(m => m.type === type).slice(-1)[0] ?? null;
        const count = type => sent().filter(m => m.type === type).length;
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ type, ...fields }));

        // Seite wie archive.html (Kontextmenüs legt der Code an)
        const app = node('div', 'app', 'ar-app');
        const head = node('header', 'ar-head', 'ar-head');
        const queryEl = node('input', 'ar-query', 'ar-search__input');
        const projectEl = node('select', 'ar-project', 'ar-select__control');
        const allOption = node('option'); allOption.setAttribute('value', ''); allOption.append('Alle Projekte'); projectEl.append(allOption);
        const rangeEl = node('select', 'ar-range', 'ar-select__control');
        const allRange = node('option'); allRange.setAttribute('value', 'all'); allRange.append('Gesamter Zeitraum'); rangeEl.append(allRange);
        rangeEl.value = 'all';
        const customEl = node('span', 'ar-range-custom', 'ar-range-custom'); customEl.hidden = true;
        const fromEl = node('input', 'ar-from', 'ar-date');
        const toEl = node('input', 'ar-to', 'ar-date');
        customEl.append(fromEl, toEl);
        const menuButton = node('button', 'ar-menu-button', 'button ar-menu-button');
        // Platzhalter der Symbole wie in archive.html (leere span, archive-page.js setzt sie beim Start); #ar-readonly liegt im Kopf (R0-7).
        const slots = Object.fromEntries(['ar-head-icon', 'ar-search-icon', 'ar-project-chevron', 'ar-range-chevron', 'ar-menu-icon', 'ar-packed-icon',
          'ar-folder-icon', 'ar-folder-warn', 'ar-prev-icon', 'ar-next-icon', 'ar-back-icon'].map(id => [id, node('span', id, 'ar-slot')]));
        head.append(slots['ar-head-icon'], slots['ar-search-icon'], queryEl, projectEl, slots['ar-project-chevron'], rangeEl, slots['ar-range-chevron'], customEl, menuButton);
        menuButton.append(slots['ar-menu-icon']);
        const packedEl = node('div', 'ar-packed', 'ar-packed'); packedEl.hidden = true;
        const packedText = node('span', 'ar-packed-text', 'ar-packed__text');
        const packedClose = node('button', 'ar-packed-close', 'ar-link');
        packedClose.append(slots['ar-packed-icon']);
        packedEl.append(packedText, packedClose);
        const readonlyEl = node('p', 'ar-readonly', 'ar-readonly wb-winhead__sub'); readonlyEl.hidden = true;
        head.append(readonlyEl);
        readonlyEl.append('Nur lesen – Packen und Verschieben gehen im Fenster „Archiv“ eines Cockpits.');
        const banners = node('div', 'banners', 'banner-stack');
        const bodyEl = node('div', null, 'ar-body');
        const left = node('section', 'ar-left', 'ar-left');
        const indexHintEl = node('p', 'ar-index-hint', 'ar-hint'); indexHintEl.hidden = true;
        const folderHint = node('p', 'ar-folder-hint', 'ar-hint ar-hint--folder'); folderHint.hidden = true;
        const folderText = node('span', 'ar-folder-text', 'ar-hint__text');
        const folderButton = node('button', 'ar-folder-button', 'ar-link');
        folderButton.append(slots['ar-folder-icon'], 'Ordner wählen …');
        folderHint.append(slots['ar-folder-warn'], folderText, folderButton);
        const statusEl = node('p', 'ar-list-status', 'ar-list-status');
        const listScroll = node('div', 'ar-list-scroll', 'ar-list-scroll');
        const listEl = node('ul', 'ar-list', 'ar-list');
        const moreButton = node('button', 'ar-more', 'button ar-more'); moreButton.hidden = true;
        const standardButton = node('button', 'ar-standard', 'ar-link ar-standard'); standardButton.hidden = true;
        const standardHead = node('h2', 'ar-standard-head', 'ar-list-heading'); standardHead.hidden = true;
        const standardList = node('ul', 'ar-standard-list', 'ar-list'); standardList.hidden = true;
        listScroll.append(listEl, moreButton, standardButton, standardHead, standardList);
        left.append(indexHintEl, folderHint, statusEl, listScroll);
        const main = node('section', 'ar-main', 'ar-main');
        const agentEl = node('div', 'ar-agent', 'ar-agent');
        const toolbar = node('div', 'ar-toolbar', 'ar-toolbar');
        const filtersEl = node('div', 'ar-filters', 'ar-filters wb-seg'); filtersEl.setAttribute('role', 'radiogroup');
        const filterButtons = ['all', 'messages', 'files', 'tools', 'text'].map(f => {
          const b = node('button', null, 'ar-filter wb-seg__opt'); b.dataset.filter = f; b.setAttribute('role', 'radio'); b.setAttribute('aria-checked', String(f === 'all')); b.setAttribute('tabindex', f === 'all' ? '0' : '-1'); return b;
        });
        filtersEl.append(...filterButtons);
        const counterEl = node('span', 'ar-counter', 'ar-counter');
        const prevButton = node('button', 'ar-prev', 'button ar-step');
        const nextButton = node('button', 'ar-next', 'button ar-step');
        const backButton = node('button', 'ar-back', 'button ar-back');
        prevButton.append(slots['ar-prev-icon']); nextButton.append(slots['ar-next-icon']); backButton.append(slots['ar-back-icon'], 'Zurück');
        toolbar.append(filtersEl, counterEl, prevButton, nextButton, backButton);
        const emptyEl = node('p', 'ar-empty', 'ar-empty');
        const strandEl = node('ol', 'ar-strand', 'ar-strand'); strandEl.hidden = true;
        main.append(agentEl, toolbar, emptyEl, strandEl);
        const filesEl = node('aside', 'ar-files', 'ar-files');
        bodyEl.append(left, main, filesEl);
        const footEl = node('footer', 'ar-foot', 'ar-foot');
        const dialogsEl = node('div', 'ar-dialogs', 'ar-dialogs');
        const choice = node('div', 'editor-choice', 'editor-choice'); choice.hidden = true;
        app.append(head, packedEl, banners, bodyEl, footEl, dialogsEl, choice);
        document.body.append(app);

        let started = 0;
        const themes = [];
        const win = { listeners: {}, addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }, getSelection: () => selection };
        let selection = { isCollapsed: true, rangeCount: 0, anchorNode: null, removeAllRanges() { this.isCollapsed = true; this.rangeCount = 0; } };
        const open = (extra = {}) => {
          const page = createArchivePage({ bridge, byId: id => document.getElementById(id), doc: document, win, startBridge: () => { started++; },
            setTheme: t => themes.push(t), ...extra });
          page.start();
          return page;
        };

        const press = (target, k, f = {}) => target.fire('keydown', { type: 'keydown', key: k, repeat: false, ...f });
        const search = q => { queryEl.focus(); queryEl.value = q; press(queryEl, 'Enter'); };
        const rowOf = key => walk(listScroll, n => n.className.split(' ').includes('ar-row') && n.dataset.key === key)[0] ?? null;
        const rowKeys = (root = listEl) => byClass(root, 'ar-row').map(r => r.dataset.key);
        const itemEl = id => walk(strandEl, n => n.className.split(' ').includes('ar-item') && n.dataset.item === String(id))[0] ?? null;
        const marks = () => walk(strandEl, n => n.tagName === 'MARK');
        const active = () => walk(strandEl, n => n.tagName === 'MARK' && n.className.split(' ').includes('ar-mark--active'));
        const bodyOf = id => one(itemEl(id), 'ar-item__body');

        // Daten wie vom Host (Digest 19)
        const hit = (key, f = {}) => ({ key, events: 3, kinds: ['changed', 'text'], newest: iso(100), name: key, description: 'Beschreibung',
          project: 'C:\\p', olderVersion: false, ...f });
        const results = (query, hits, f = {}) => host('archive-results', { query, project: null, from: null, to: null, cursor: null, standard: false,
          hits, standardOnlyAgents: 0, next: null, error: null, ...f });
        const srow = (id, f = {}) => ({ sessionId: id, key: id + '/main', project: 'C:\\p', started: iso(0), last: iso(100), title: 'Titel ' + id, agents: 2, ...f });
        const sessions = (rows, f = {}) => host('archive-sessions-list', { project: null, from: null, to: null, cursor: null, rows, next: null,
          projects: null, error: null, ...f });
        const dto = (key, f = {}) => ({ key, sessionId: 's1', role: 'subagent', name: key, agentType: 'general-purpose', description: 'Beschreibung',
          callerKey: 's1/main', callerHint: null, teamName: null, runId: null, workflowName: null, phase: null, model: 'opus', started: iso(0),
          ended: iso(300), state: 'done', olderVersion: false, ...f });
        const mainDto = dto('s1/main', { role: 'main', name: 'Hauptsitzung', agentType: null, callerKey: null });
        const it = (id, kind, f = {}) => ({ id, kind, time: iso(id), title: kind, text: '', detail: null, output: null, isError: false, path: null,
          line: null, diff: null, counterpart: null, counterpartKey: null, added: 0, removed: 0, ...f });
        const occ = (item, field, at, length = 5, part = 0) => ({ item, part, start: at, length, field, at });
        const view = (key, items, occurrences = [], f = {}) => host('archive-agent-view', { key, query: 'suche', agent: dto(key),
          path: [mainDto, dto(key)], children: [], items, files: [], occurrences, error: null, ...f });
        const allowed = ['archive-ready', 'archive-search', 'archive-sessions', 'archive-agent', 'archive-counts', 'archive-raw', 'archive-pack-preview',
          'archive-pack', 'archive-pack-cancel', 'archive-packed-list', 'archive-open-packed', 'archive-close-packed', 'archive-locations',
          'archive-choose-folder', 'archive-folder-answer', 'archive-remove-project', 'archive-move', 'archive-rebuild', 'open-file', 'reveal-file', 'editor-chosen',
          'clipboard-write', 'log', 'command'];
        const onlyAllowed = () => eq(sent().filter(m => !allowed.includes(m.type) || (m.type === 'command' && m.name !== 'close')).map(m => m.type), [],
          'nur Nachrichten der festen Liste (ArchiveWindowMessages)');

        """;

    private static void Check(string body) =>
        JsModule.Load("archive-page.js", "bridge.js", "icons.js").Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + body);

    [Fact]
    public void Terminalschema_aus_config() => Check("""
        // Plan „Terminal-Aussehen“, Task 2 (TA4, Ruling PF-3): Der Strang liegt auf --term-background; das Schema kommt wie das Thema.
        const schemes = [];
        open({ setTermScheme: s => schemes.push(s) });
        host('config', { terminal: { theme: 'dark', colorScheme: 'windows' } });
        host('config', {});
        eq([schemes.length, schemes[0], schemes[1], themes], [2, 'windows', undefined, ['dark', undefined]], 'Schema wie das Thema, fehlt es: undefined');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Fokus_im_Suchfeld_nach_dem_ersten_config() => Check("""
        open();
        // Im Browser wirkt focus() in start() nicht: bis zum ersten data-theme ist .ar-app verborgen (archive.css), der
        // Fokus bleibt auf body (ar-archiv.ps1 R10a, Fokus „BODY.“). Das Schein-DOM kennt keine Sichtbarkeit, darum blur().
        queryEl.blur();
        eq(document.activeElement === document.body, true, 'vor dem ersten config: Fokus auf body');
        host('config', { terminal: { theme: 'dark' } });
        eq([themes, document.activeElement === queryEl], [['dark'], true], 'erstes config: Farbschema, dann Fokus im Suchfeld');
        projectEl.focus();
        host('config', { terminal: { theme: 'light' } });
        eq([themes, document.activeElement === projectEl], [['dark', 'light'], true], 'ein späteres config nimmt den Fokus nicht weg');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Erstes_config_laesst_einen_schon_gesetzten_Fokus() => Check("""
        open();
        projectEl.focus();
        host('config', { terminal: { theme: 'dark' } });
        eq(document.activeElement === projectEl, true, 'Fokus lag schon an einem Element: das erste config lässt ihn dort');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Bereitmeldung_Sitzungsliste_und_Projekte() => Check("""
        open();
        eq([started, sent().slice(0, 2)], [1, [{ type: 'archive-ready' },
          { type: 'archive-sessions', project: null, from: null, to: null, cursor: null }]], 'Bridge an, archive-ready, dann die Sitzungen (AR10)');
        eq(document.activeElement === queryEl, true, 'Fokus im Suchfeld');
        host('config', { terminal: { theme: 'light' } });
        eq(themes, ['light'], 'Farbschema aus config');
        sessions([srow('s1'), srow('s2', { title: null, agents: 0 })], { projects: [{ name: 'C--p', path: 'C:\\p', last: iso(100) },
          { name: 'D--q', path: null, last: iso(50) }] });
        eq(rowKeys(), ['s1/main', 's2/main'], 'Sitzungen');
        eq([text(rowOf('s1/main'), 'ar-row__name'), text(rowOf('s2/main'), 'ar-row__name')], ['Titel s1', 'Sitzung ohne Titel'], 'Titel');
        eq(projectEl.children.map(o => [o.getAttribute('value'), o.textContent]), [['', 'Alle Projekte'], ['C--p', 'C:\\p'], ['D--q', 'D--q']],
          'Projekte: angezeigt der Arbeitsordner, Wert der Projektordner (R74)');
        one(rowOf('s1/main'), 'ar-row__button').click();
        eq(last('archive-agent'), { type: 'archive-agent', key: 's1/main', query: null }, 'eine Sitzung öffnet ihre Hauptsitzung');
        eq(logs(), [], 'keine Fehler');
        onlyAllowed();
        """);

    [Fact]
    public void Treffer_zeigt_erst_Ereigniszahl_dann_Fundstellen() => Check("""
        open();
        search('Placement');
        eq(last('archive-search'), { type: 'archive-search', query: 'Placement', project: null, from: null, to: null, cursor: null, standard: false },
          'Enter im Suchfeld sucht');
        results('Placement', [hit('s1/a', { events: 3 }), hit('s1/b', { events: 1 })]);
        eq([text(rowOf('s1/a'), 'ar-row__count'), text(rowOf('s1/b'), 'ar-row__count')], ['≥ 3', '≥ 1'], 'zuerst die Zahl der Ereignisse (P3)');
        eq(count('archive-counts'), 0, 'gebündelt, nicht sofort je Zeile');
        advance(200);
        eq(last('archive-counts'), { type: 'archive-counts', keys: ['s1/a', 's1/b'], query: 'Placement' }, 'Zahlen für die sichtbaren Zeilen (R33)');
        host('archive-counts-result', { query: 'Placement', items: [{ key: 's1/a', count: 12, snippet: '…AgentWindowPlacement.cs…' },
          { key: 's1/b', count: 2, snippet: null }], error: null });
        eq([text(rowOf('s1/a'), 'ar-row__count'), text(rowOf('s1/b'), 'ar-row__count')], ['12', '2'], 'dann die Fundstellen');
        const snippet = one(rowOf('s1/a'), 'ar-row__snippet');
        eq([snippet.textContent, walk(snippet, n => n.tagName === 'MARK').map(m => m.textContent)], ['…AgentWindowPlacement.cs…', ['Placement']],
          'Ausschnitt mit markiertem Begriff');
        host('archive-counts-result', { query: 'Anderes', items: [{ key: 's1/b', count: 99, snippet: null }], error: null });
        eq(text(rowOf('s1/b'), 'ar-row__count'), '2', 'Zahlen zu einer anderen Suche verworfen');
        advance(500);
        eq(count('archive-counts'), 1, 'keine zweite Anfrage für schon gezählte Zeilen');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ausschnitt_auch_bei_offenem_Agenten_und_genaue_Zahl_bleibt() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a', { events: 3 }), hit('s1/b', { events: 1 })]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(1, 'text', { text: 'ein suche hier' })], [occ(1, 'text', 4, 5)]);
        advance(200);
        eq(last('archive-counts').keys.includes('s1/a'), true, 'auch die Zeile des offenen Agenten fragt ihren Ausschnitt');
        const exactText = text(rowOf('s1/a'), 'ar-row__count');
        host('archive-counts-result', { query: 'suche', items: [{ key: 's1/a', count: 12, snippet: '…ein suche hier…' },
          { key: 's1/b', count: 2, snippet: null }], error: null });
        eq(one(rowOf('s1/a'), 'ar-row__snippet').textContent, '…ein suche hier…', 'Ausschnitt der offenen Zeile');
        eq(one(rowOf('s1/a'), 'ar-row__snippet').hidden, false, 'Ausschnitt sichtbar');
        eq(text(rowOf('s1/a'), 'ar-row__count'), exactText, 'die genaue Zahl bleibt');
        advance(500);
        eq(count('archive-counts'), 1, 'keine weitere Anfrage');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Esc_im_Suchfeld_leert_das_Feld_nicht() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        queryEl.focus();
        const ev = press(queryEl, 'Escape');
        eq([ev.prevented, queryEl.value, rowKeys(), count('command')], [true, 'suche', ['s1/a'], 0], 'Esc im Suchfeld: preventDefault, Feld und Liste bleiben, kein close');
        """);

    [Fact]
    public void Zahlen_beim_Rollen_fuer_neu_sichtbare_Zeilen() => Check("""
        open();
        // Liste 400 px hoch ab y = 100; Zeilen je 50 px untereinander (rücken mit scrollTop)
        let top = 0;
        Object.defineProperty(listScroll, 'scrollTop', { get: () => top, set: v => { top = v; }, configurable: true });
        listScroll.rect = { left: 0, top: 100, right: 300, bottom: 500 };
        listScroll.clientHeight = 400;
        layout = n => {
          if (!n.className.split(' ').includes('ar-row')) return null;
          const i = rowKeys().indexOf(n.dataset.key);
          return { left: 0, top: 100 + i * 50 - top, right: 300, bottom: 150 + i * 50 - top };
        };
        search('suche');
        const hits = []; for (let i = 0; i < 60; i++) hits.push(hit('s1/a' + i));
        results('suche', hits);
        advance(200);
        const firstKeys = last('archive-counts').keys;
        eq([firstKeys.length < 60, firstKeys[0], firstKeys.includes('s1/a59')], [true, 's1/a0', false], 'nur sichtbare Zeilen (mit einem Rand)');
        top = 2000;
        listScroll.fire('scroll', { type: 'scroll', bubbles: false });
        listScroll.fire('scroll', { type: 'scroll', bubbles: false });
        advance(200);
        const second = last('archive-counts').keys;
        eq([count('archive-counts'), second.includes('s1/a45'), second.includes('s1/a0')], [2, true, false], 'beim Rollen eine Anfrage für neu sichtbare Zeilen');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Auswahl_eines_Treffers_rollt_zur_ersten_Fundstelle_und_markiert_alle() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        let top = 0;
        Object.defineProperty(strandEl, 'scrollTop', { get: () => top, set: v => { top = v; }, configurable: true });
        strandEl.rect = { left: 300, top: 100, right: 900, bottom: 700 };
        strandEl.clientHeight = 600;
        strandEl.scrollHeight = 100000;
        layout = n => (n.tagName === 'MARK' && n.dataset.occ === '0' ? { left: 320, top: 3000, right: 380, bottom: 3020 } : null);
        one(rowOf('s1/a'), 'ar-row__button').click();
        eq(last('archive-agent'), { type: 'archive-agent', key: 's1/a', query: 'suche' }, 'Auswahl öffnet den Agenten mit der Suche');
        eq(rowOf('s1/a').dataset.selected, 'true', 'Zeile gewählt');
        view('s1/a', [it(0, 'prompt', { title: 'Auftrag', text: 'Bitte suche etwas' }), it(1, 'text', { text: 'Ich suche und suche' }),
          it(2, 'tool', { title: 'Grep', text: 'suche', output: 'a suche b' })],
          [occ(0, 'text', 6), occ(1, 'text', 4), occ(1, 'text', 14), occ(2, 'text', 0), occ(2, 'output', 2)]);
        eq([strandEl.hidden, emptyEl.hidden], [false, true], 'Strang gezeigt');
        eq(marks().map(m => m.textContent), ['suche', 'suche', 'suche', 'suche'], 'alle Fundstellen in sichtbaren Teilen markiert (<mark>)');
        eq(active().map(m => m.dataset.occ), ['0'], 'die erste ist die aktuelle');
        eq(text(document.body, 'ar-counter'), '1 von 5', 'Zähler');
        eq(top, 3000 - 100 - (600 - 20) / 2, 'Strang gerollt bis zur ersten Fundstelle, mittig (scrollWithin, block center)');
        eq(text(rowOf('s1/a'), 'ar-row__count'), '5', 'beim Öffnen die genaue Zahl (P3)');
        eq(scrolled, [], 'nie scrollIntoView');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void F3_und_Umschalt_F3_auf_der_Seite() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'text', { text: 'suche suche' }), it(1, 'tool', { title: 'Bash', text: 'ls', output: 'suche\nx\nsuche' })],
          [occ(0, 'text', 0), occ(0, 'text', 6), occ(1, 'output', 0), occ(1, 'output', 8)]);
        document.body.focus();
        press(document.body, 'F3');
        eq([text(document.body, 'ar-counter'), active().map(m => m.dataset.occ)], ['2 von 4', ['1']], 'F3: nächste');
        const ev = press(document.body, 'F3');
        eq([text(document.body, 'ar-counter'), ev.defaultPrevented, bodyOf(1).hidden], ['3 von 4', true, false], 'F3 klappt das Werkzeug auf');
        press(document.body, 'F3');
        press(document.body, 'F3');
        eq(text(document.body, 'ar-counter'), '1 von 4', 'nach der letzten die erste');
        press(document.body, 'F3', { shiftKey: true });
        eq([text(document.body, 'ar-counter'), active().map(m => m.dataset.occ)], ['4 von 4', ['3']], 'Umschalt+F3 zurück');
        prevButton.click();
        nextButton.click(); nextButton.click();
        eq(text(document.body, 'ar-counter'), '1 von 4', 'Knöpfe vor und zurück');
        // Enter im Suchfeld beim selben Begriff: nächste Fundstelle, keine neue Suche
        search('suche');
        eq([count('archive-search'), text(document.body, 'ar-counter')], [1, '2 von 4'], 'Enter beim selben Begriff springt weiter');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Eingeklappte_Fundstelle_klappt_auf() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'text', { text: 'Anfang' }), it(1, 'attachment', { title: 'hook', text: 'eins' }),
          it(2, 'standardAttachment', { title: 'instructions', text: 'zwei suche drei' }), it(3, 'other', { title: 'ai-title', text: 'x' }),
          it(4, 'thinking', { title: 'Überlegung', text: 'Erst denken\ndann suche' })],
          [occ(2, 'text', 5), occ(4, 'text', 17)]);
        const group = walk(strandEl, n => n.className.split(' ').includes('ar-group'))[0];
        eq([!!group, one(group, 'ar-group__items').hidden === false, itemEl(2) && bodyOf(2).hidden], [true, true, false],
          'Gruppe der Anhänge und der eingeklappte Anhang mit der Fundstelle sind aufgeklappt (erste Fundstelle)');
        eq([one(group, 'ar-group__toggle').getAttribute('aria-expanded'), text(group, 'ar-group__label')], ['true', '3 Anhänge und Sonstiges'], 'Gruppe');
        eq([bodyOf(4).hidden, text(itemEl(4), 'ar-item__preview')], [true, 'Erst denken'], 'Überlegung noch zu, mit erster Zeile');
        press(document.body, 'F3');
        eq([bodyOf(4).hidden, active().map(m => m.textContent), one(itemEl(4), 'ar-item__toggle').getAttribute('aria-expanded')], [false, ['suche'], 'true'],
          'F3 klappt die Überlegung auf und markiert');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Eingeklappter_Eintrag_zeigt_Zahl_und_Marken_der_Vorschau() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'text', { text: 'suche eins' }), it(1, 'thinking', { title: 'Überlegung', text: 'Suche zuerst\nsuche dann suche' }),
          it(2, 'thinking', { title: 'Überlegung', text: 'nur suche' }), it(3, 'thinking', { title: 'Überlegung', text: 'ohne' })],
          [occ(0, 'text', 0), occ(1, 'text', 0), occ(1, 'text', 13), occ(1, 'text', 24), occ(2, 'text', 4)]);
        const hits = id => walk(itemEl(id), n => n.className.split(' ').includes('ar-item__hit'));
        eq([bodyOf(1).hidden, text(itemEl(1), 'ar-item__hits'), text(itemEl(2), 'ar-item__hits'), itemEl(3).textContent.includes('Fundstelle')],
          [true, '3 Fundstellen', '1 Fundstelle', false], 'Zahl der Fundstellen im Kopf des eingeklappten Eintrags');
        eq([hits(1).map(m => m.textContent), hits(2).map(m => m.textContent), hits(3).length], [['Suche'], ['suche'], 0], 'Begriff in der Vorschau markiert');
        eq([marks().length, text(document.body, 'ar-counter'), active().map(m => m.dataset.occ)], [1, '1 von 5', ['0']], 'Vorschau-Marken sind keine Fundstellen');
        press(document.body, 'F3');
        eq([text(document.body, 'ar-counter'), bodyOf(1).hidden, hits(1).length, text(itemEl(1), 'ar-item__hits')], ['2 von 5', false, 0, null],
          'F3: erste Fundstelle des Eintrags, er klappt auf, Zahl und Vorschau entfallen');
        press(document.body, 'F3'); press(document.body, 'F3'); press(document.body, 'F3');
        eq([text(document.body, 'ar-counter'), bodyOf(2).hidden], ['5 von 5', false], 'Folge unverändert, der nächste Eintrag klappt auf');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Fundstelle_tief_in_grosser_Ausgabe_wird_gezeigt() => Check("""
        open();
        search('Zeile 4000');
        results('Zeile 4000', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        const lines = []; for (let i = 0; i < 5000; i++) lines.push('Zeile ' + i);
        const out = lines.join('\n');
        host('archive-agent-view', { key: 's1/a', query: 'Zeile 4000', agent: dto('s1/a'), path: [mainDto, dto('s1/a')], children: [],
          items: [it(0, 'tool', { title: 'Bash', text: 'cat log', output: out })], files: [], occurrences: [occ(0, 'output', out.indexOf('Zeile 4000'), 10)], error: null });
        const field = one(itemEl(0), 'ar-field--output');
        const shown = field.textContent;
        eq([bodyOf(0).hidden, shown.includes('Zeile 4000'), shown.includes('Zeile 3899\n'), shown.includes('Zeile 4100\n')], [false, true, false, false],
          'aufgeklappt, 200 Zeilen um die Fundstelle');
        eq(byClass(field, 'ar-window-hint').map(h => h.textContent), ['… 3900 Zeilen davor', '… 900 Zeilen danach'], 'Hinweise vor und nach dem Fenster');
        eq(active().map(m => m.textContent), ['Zeile 4000'], 'markiert');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Alt_Pfeil_links_fuehrt_zum_vorigen_Agenten() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'agentCall', { title: 'Hilfe', text: 'mach', counterpart: 'kind', counterpartKey: 's1/b' })], [],
          { children: [dto('s1/b', { callerKey: 's1/a' })] });
        eq(backButton.disabled === true || backButton.hasAttribute('disabled'), true, 'noch kein voriger Agent');
        const link = walk(strandEl, n => n.tagName === 'BUTTON' && n.dataset.key === 's1/b')[0];
        eq(link.textContent, 'kind', 'Gegenüber als Link');
        link.click();
        eq(last('archive-agent'), { type: 'archive-agent', key: 's1/b', query: 'suche' }, 'Link öffnet das Kind mit der Suche (5.4)');
        view('s1/b', [it(0, 'text', { text: 'hallo' })], [], { agent: dto('s1/b', { callerKey: 's1/a' }), path: [mainDto, dto('s1/a'), dto('s1/b', { callerKey: 's1/a' })] });
        const family = walk(agentEl, n => n.tagName === 'BUTTON' && n.dataset.key).map(b => b.dataset.key);
        eq(family, ['s1/main', 's1/a', 's1/a'], 'Familie als Links (Pfad und „gestartet von“)');
        const ev = press(document.body, 'ArrowLeft', { altKey: true });
        eq([last('archive-agent'), ev.defaultPrevented], [{ type: 'archive-agent', key: 's1/a', query: 'suche' }, true], 'Alt+← zum vorigen Agenten');
        view('s1/a', [it(0, 'text', { text: 'x' })], []);
        press(document.body, 'ArrowLeft', { altKey: true });
        eq(count('archive-agent'), 3, 'kein weiterer voriger Agent');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Esc_schliesst_nie_das_Fenster() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'fileChange', { title: 'Edit', text: 'C:\\p\\a.cs', path: 'C:\\p\\a.cs', diff: [{ op: '+', text: 'neu' }], added: 1, line: 7 })], [],
          { files: [{ path: 'C:\\p\\a.cs', added: 1, removed: 0, changeItems: [0], onlyRead: false }] });
        one(filesEl, 'ar-file__button').click();
        eq([itemEl(0).dataset.selected, bodyOf(0).hidden], ['true', false], 'Klick auf die Datei wählt die Änderung im Strang und klappt sie auf');
        const first = press(document.body, 'Escape');
        eq([itemEl(0).dataset.selected ?? null, first.defaultPrevented], [null, true], 'Esc leert zuerst die Auswahl');
        selection = { isCollapsed: false, rangeCount: 1, anchorNode: one(itemEl(0), 'ar-item__body'), removeAllRanges() { this.isCollapsed = true; this.rangeCount = 0; } };
        press(document.body, 'Escape');
        eq(selection.isCollapsed, true, 'Esc hebt eine Textauswahl im Strang auf');
        press(document.body, 'Escape');
        queryEl.focus();
        press(queryEl, 'Escape');
        eq(count('command'), 0, 'Esc schließt nie das Fenster');
        press(document.body, 'F4', { keyCode: 115, altKey: true });
        eq(last('command'), { type: 'command', name: 'close' }, 'Alt+F4 schließt (der Host nur dieses Fenster)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Texte_nur_als_Text_keine_Elemente_aus_Daten() => Check("""
        open();
        const bad = '<img src=x onerror=alert(1)>';
        sessions([srow('s1', { title: bad, project: bad })]);
        search('img');
        results('img', [hit('s1/a', { name: bad, description: bad, project: bad })]);
        host('archive-counts-result', { query: 'img', items: [{ key: 's1/a', count: 1, snippet: bad }], error: null });
        one(rowOf('s1/a'), 'ar-row__button').click();
        host('archive-agent-view', { key: 's1/a', query: 'img', agent: dto('s1/a', { name: bad, description: bad, agentType: bad, model: bad }),
          path: [mainDto, dto('s1/a', { name: bad })], children: [dto('s1/c', { name: bad })],
          items: [it(0, 'tool', { title: bad, text: bad, detail: bad, output: bad, counterpart: bad }), it(1, 'fileChange', { title: 'Edit', text: bad, path: bad,
            diff: [{ op: '+', text: bad }] }), it(2, 'messageIn', { title: bad, text: bad, counterpart: bad, counterpartKey: 's1/c' })],
          files: [{ path: bad, added: 1, removed: 0, changeItems: [1], onlyRead: false }],
          occurrences: [occ(0, 'output', 1, 3), occ(1, 'diff', 1, 3)], error: null });
        press(document.body, 'F3');
        one(itemEl(2), 'ar-item__toggle').click();
        host('banner', { level: 'warn', text: bad });
        host('archive-raw-result', { key: 's1/a', item: 0, lines: [bad], error: null });
        const all = walk(document.documentElement, () => true);
        eq(all.filter(n => n.tagName === 'IMG' || n.tagName === 'SCRIPT').length, 0, 'kein Element aus den Daten');
        eq(all.some(n => Object.keys(n.attrs).some(a => a.startsWith('on'))), false, 'keine Ereignisattribute');
        eq([rowOf('s1/a').textContent.includes(bad), strandEl.textContent.includes(bad), agentEl.textContent.includes(bad), filesEl.textContent.includes(bad)],
          [true, true, true, true], '„<img src=x>“ bleibt Text');
        eq(marks().length > 0 && marks().every(m => m.childNodes.every(c => c.nodeType === 3)), true, 'Markierungen enthalten nur Text');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Hinweis_bei_unvollstaendigem_Index() => Check("""
        open();
        const state = (f = {}) => host('archive-state', { phase: 'idle', done: 0, total: 0, completeness: 1, lastSync: null, sessions: 3, bytes: 2048,
          packedCount: 0, packedBytes: 0, space: 'ok', freeBytes: null, drive: null, room: null, unreachable: [], skippedFiles: 0,
          invalidSource: null, leftovers: 0, busy: [], ...f });
        state({ phase: 'index', done: 63, total: 100, completeness: 0.5 });
        eq([indexHintEl.hidden, indexHintEl.textContent], [false, 'Index im Aufbau (63 %) – Treffer können fehlen'], 'Hinweis über den Treffern (AR14)');
        eq(footEl.textContent.includes('Index im Aufbau (63 %)'), true, 'Fortschritt in der Fußzeile');
        state();
        eq(indexHintEl.hidden, true, 'fertig: Hinweis verschwindet');
        eq(footEl.textContent, 'Stand: noch keine Übernahme · 3 Sitzungen · 2 KB', 'Fußzeile');
        state({ room: { drive: 'C:', freeBytes: 0, neededBytes: 10 * 1024 * 1024 * 1024 }, phase: 'off', skippedFiles: 1 });
        eq([folderHint.hidden, footEl.textContent.includes('Übernahme aus'), footEl.textContent.includes('1 Datei konnte nicht übernommen werden')],
          [false, true, true], 'zu wenig Platz, aus, übersprungene Dateien');
        eq(byClass(footEl, 'ar-foot__warn').length, 2, 'Warnungen hervorgehoben');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Rohdaten_werden_auf_Wunsch_geholt_und_als_Text_gezeigt() => Check("""
        open();
        sessions([srow('s1')]);
        one(rowOf('s1/main'), 'ar-row__button').click();
        host('archive-agent-view', { key: 's1/main', query: null, agent: mainDto, path: [mainDto], children: [],
          items: [it(0, 'prompt', { title: 'Du', text: 'Hallo' }), it(1, 'text', { text: 'Antwort' })], files: [], occurrences: [], error: null });
        eq([bodyOf(0).hidden, text(itemEl(0), 'ar-item__label')], [false, 'Du:'], 'Hauptsitzung: „Du:“ offen');
        const rawButton = one(itemEl(1), 'ar-raw__button');
        rawButton.click();
        eq(last('archive-raw'), { type: 'archive-raw', key: 's1/main', item: 1 }, 'Rohdaten auf Wunsch geholt (AR16)');
        host('archive-raw-result', { key: 's1/other', item: 1, lines: ['falsch'], error: null });
        host('archive-raw-result', { key: 's1/main', item: 1, lines: ['{"type":"assistant","x":"<b>fett</b>"}', '{"b":2}'], error: null });
        const pre = one(itemEl(1), 'ar-raw__lines');
        eq([pre.hidden, pre.textContent, walk(pre, n => n.tagName === 'B').length], [false, '{"type":"assistant","x":"<b>fett</b>"}\n{"b":2}', 0],
          'als Text gezeigt; fremde Antwort verworfen');
        eq(rawButton.getAttribute('aria-expanded'), 'true', 'Knopf aufgeklappt');
        rawButton.click();
        eq([pre.hidden, count('archive-raw')], [true, 1], 'zuklappen ohne neue Anfrage');
        rawButton.click();
        eq([pre.hidden, count('archive-raw')], [false, 1], 'wieder auf aus dem Gemerkten');
        one(itemEl(0), 'ar-raw__button').click();
        host('archive-raw-result', { key: 's1/main', item: 0, lines: [], error: 'Die Kopie hat sich geändert.' });
        eq(one(itemEl(0), 'ar-raw__lines').textContent, 'Die Kopie hat sich geändert.', 'Fehler als Text');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ueberlegung_ist_eingeklappt_mit_erster_Zeile() => Check("""
        open();
        sessions([srow('s1')]);
        one(rowOf('s1/main'), 'ar-row__button').click();
        host('archive-agent-view', { key: 's1/main', query: null, agent: mainDto, path: [mainDto], children: [],
          items: [it(0, 'thinking', { title: 'Überlegung', text: 'Erst prüfen.\nDann bauen.' })], files: [], occurrences: [], error: null });
        eq([bodyOf(0).hidden, text(itemEl(0), 'ar-item__label'), text(itemEl(0), 'ar-item__preview'),
            one(itemEl(0), 'ar-item__toggle').getAttribute('aria-expanded')], [true, 'Überlegung', 'Erst prüfen.', 'false'], 'eingeklappt mit „Überlegung“ und der ersten Zeile (AR15)');
        one(itemEl(0), 'ar-item__toggle').click();
        eq([bodyOf(0).hidden, bodyOf(0).textContent.includes('Dann bauen.'), one(itemEl(0), 'ar-item__toggle').getAttribute('aria-expanded')],
          [false, true, 'true'], 'aufklappbar');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Veraltete_Antworten_verworfen_und_Suche_laeuft() => Check("""
        open();
        search('erste');
        search('zweite');
        eq(statusEl.textContent, '', 'noch kein Hinweis');
        advance(299);
        eq(statusEl.textContent, '', 'unter 300 ms nichts');
        advance(2);
        eq(statusEl.textContent, 'Suche läuft …', 'nach ≈ 300 ms „Suche läuft …“ (R35)');
        results('erste', [hit('s1/alt')]);
        results('zweite', [hit('s1/neu')], { project: 'C--p' });
        results('zweite', [hit('s1/neu')], { cursor: 'x' });
        eq([rowKeys(), statusEl.textContent], [[], 'Suche läuft …'], 'Antworten mit fremdem Echo verworfen');
        results('zweite', [hit('s1/neu')]);
        eq([rowKeys(), statusEl.textContent], [['s1/neu'], ''], 'die passende gilt');
        one(rowOf('s1/neu'), 'ar-row__button').click();
        view('s1/alt', [it(0, 'text', { text: 'alt' })], []);
        host('archive-agent-view', { key: 's1/neu', query: 'erste', agent: dto('s1/neu'), path: [], children: [], items: [it(0, 'text', { text: 'x' })],
          files: [], occurrences: [], error: null });
        eq(strandEl.hidden, true, 'Strang zu anderem Schlüssel oder anderer Suche verworfen');
        host('archive-agent-view', { key: 's1/neu', query: 'zweite', agent: dto('s1/neu'), path: [], children: [], items: [it(0, 'text', { text: 'neu' })],
          files: [], occurrences: [], error: null });
        eq([strandEl.hidden, strandEl.textContent.includes('neu')], [false, true], 'passender Strang gilt');
        search('');
        eq(last('archive-sessions'), { type: 'archive-sessions', project: null, from: null, to: null, cursor: null }, 'leere Suche: Sitzungen');
        eq(last('archive-agent'), { type: 'archive-agent', key: 's1/neu', query: null }, 'offener Agent ohne die Fundstellen der alten Suche neu geholt');
        results('zweite', [hit('s1/x')]);
        eq(rowKeys().includes('s1/x'), false, 'späte Treffer nach dem Wechsel zu den Sitzungen verworfen');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Doppelte_ueber_Seiten_entfernt() => Check("""
        open();
        sessions([srow('s1'), srow('s2')], { next: 'c1' });
        eq([moreButton.hidden, moreButton.textContent], [false, 'Weitere Sitzungen zeigen'], 'weitere Sitzungen');
        moreButton.click();
        eq(last('archive-sessions'), { type: 'archive-sessions', project: null, from: null, to: null, cursor: 'c1' }, 'Folgeseite mit Cursor');
        sessions([srow('s2', { title: 'ältere Kopie' }), srow('s3')], { cursor: 'c1' });
        eq([rowKeys(), text(rowOf('s2/main'), 'ar-row__name'), moreButton.hidden], [['s1/main', 's2/main', 's3/main'], 'Titel s2', true],
          'Sitzung nur einmal, die zuerst gezeigte bleibt (R77)');
        search('suche');
        results('suche', [hit('s1/a'), hit('s1/b')], { next: 'n1' });
        eq(moreButton.textContent, 'Weitere Treffer zeigen', 'weitere Treffer (5.2)');
        moreButton.click();
        eq(last('archive-search').cursor, 'n1', 'Folgeseite');
        results('suche', [hit('s1/b', { name: 'zweiter Ort' }), hit('s1/c')], { cursor: 'n1' });
        eq([rowKeys(), text(rowOf('s1/b'), 'ar-row__name')], [['s1/a', 's1/b', 's1/c'], 's1/b'], 'Treffer nur einmal über alle Seiten (R75)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Treffer_nur_in_Standard_Anhaengen_auf_Wunsch() => Check("""
        open();
        search('CLAUDE');
        results('CLAUDE', [hit('s1/a')], { standardOnlyAgents: 4 });
        eq([standardButton.hidden, standardButton.textContent], [false, '+ 4 Treffer nur in Standard-Anhängen zeigen'], 'Zeile am Ende (AR14)');
        standardButton.click();
        eq(last('archive-search'), { type: 'archive-search', query: 'CLAUDE', project: null, from: null, to: null, cursor: null, standard: true },
          'dieselbe Suche mit standard: true (R72)');
        results('CLAUDE', [hit('s1/a'), hit('s2/main'), hit('s3/b')], { standard: true, standardOnlyAgents: 0 });
        eq([standardButton.hidden, standardHead.hidden, standardList.hidden, rowKeys(standardList), rowKeys()],
          [true, false, false, ['s2/main', 's3/b'], ['s1/a']], 'eigene Liste darunter, ohne Doppelte');
        advance(200);
        eq(last('archive-counts').keys, ['s1/a', 's2/main', 's3/b'], 'Zahlen auch für sie');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Projektfilter_und_Zeitraum_schicken_ihre_Felder() => Check("""
        open();
        sessions([srow('s1')], { projects: [{ name: 'C--p', path: 'C:\\p', last: iso(100) }] });
        projectEl.value = 'C--p';
        projectEl.fire('change', { type: 'change' });
        eq(last('archive-sessions'), { type: 'archive-sessions', project: 'C--p', from: null, to: null, cursor: null }, 'Sitzungen des Projekts: name geschickt (R74)');
        sessions([srow('s1')], { project: 'C--p', projects: [{ name: 'D--q', path: 'D:\\q', last: iso(100) }] });
        eq([projectEl.value, projectEl.children.map(o => o.getAttribute('value'))], ['C--p', ['', 'D--q', 'C--p']], 'gewähltes Projekt bleibt in der Liste');
        search('suche');
        eq(last('archive-search').project, 'C--p', 'Suche mit Projekt');
        rangeEl.value = 'custom';
        rangeEl.fire('change', { type: 'change' });
        eq(customEl.hidden, false, 'eigener Zeitraum: Felder');
        fromEl.value = '2026-11-05'; toEl.value = '2026-11-01';
        toEl.fire('change', { type: 'change' });
        const s = last('archive-search');
        eq([s.query, s.from, s.to], ['suche', '2026-11-01', '2026-11-05'], 'von ≤ bis (sonst verwürfe der Host die Nachricht)');
        rangeEl.value = 'all';
        rangeEl.fire('change', { type: 'change' });
        eq([customEl.hidden, last('archive-search').from], [true, null], 'zurück auf alles');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Trefferzeile_nennt_den_Workflow_und_der_Kopf_Projekt_und_Branch() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/w', { workflowName: 'review-branch', name: 'Prüfer' }), hit('s1/n')]);
        eq([text(rowOf('s1/w'), 'ar-row__meta').includes('Workflow review-branch'), text(rowOf('s1/n'), 'ar-row__meta').includes('Workflow')], [true, false],
          'Zeile des Workflow-Agenten mit „Workflow ‹Name›“');
        rowOf('s1/w').querySelector('button').click();
        view('s1/w', [it(0, 'text', { text: 'suche' })], [], { agent: dto('s1/w', { project: 'C:\Projekte\Alpha', branch: 'feat/x' }) });
        const meta = text(agentEl, 'ar-agent__meta');
        eq([meta.includes('Projekt C:\Projekte\Alpha'), meta.includes('Branch feat/x')], [true, true], 'Kopf zeigt Projekt und Branch');
        view('s1/w', [it(0, 'text', { text: 'suche' })], [], { agent: dto('s1/w') });
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Menue_mit_Einhaengepunkten_fuer_die_Dialoge() => Check("""
        const opened = [];
        let api = null;
        open({ dialogs: a => { api = a; return { pack: { open: () => opened.push('pack') }, packed: { open: () => opened.push('packed') },
          locations: { open: () => opened.push('locations') }, isOpen: () => false }; } });
        eq([typeof api.send, typeof api.on, typeof api.log, api.root === dialogsEl, typeof api.focusHome, typeof api.state, typeof api.packed],
          ['function', 'function', 'function', true, 'function', 'function', 'function'], 'Schnittstelle für Task 12');
        const menu = () => document.getElementById('archive-menu');
        const choose = label => walk(menu(), n => n.tagName === 'BUTTON' && n.textContent.includes(label))[0].click();
        menuButton.click();
        eq([menu().hidden, walk(menu(), n => n.tagName === 'BUTTON').map(b => b.textContent)], [false,
          ['Zeitraum packen …', 'Gepacktes Archiv öffnen …', 'Ablageorte …', 'Index neu aufbauen']], 'Menü der Suchzeile (5.1)');
        choose('Zeitraum packen');
        menuButton.click(); choose('Gepacktes Archiv');
        menuButton.click(); choose('Ablageorte');
        folderButton.click();
        eq(opened, ['pack', 'packed', 'locations'], 'Einhängepunkte der Dialoge');
        eq(last('archive-choose-folder'), { type: 'archive-choose-folder', target: 'default' },
          'Archiv-Standardort, Task 6: „Ordner wählen …“ im Hinweis wählt direkt, ohne den Dialog (6.5)');
        menuButton.click(); choose('Index neu aufbauen');
        eq(last('archive-rebuild'), { type: 'archive-rebuild' }, 'Index neu aufbauen direkt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Menue_ohne_Dialoge_schreibt_nur_ins_Protokoll() => Check("""
        open();
        menuButton.click();
        walk(document.getElementById('archive-menu'), n => n.tagName === 'BUTTON' && n.textContent.includes('Ablageorte'))[0].click();
        eq(logs().map(m => m.level), ['info'], 'ohne Dialog nur eine Protokollzeile');
        onlyAllowed();
        """);

    [Fact]
    public void Leiste_des_gepackten_Archivs() => Check("""
        open();
        sessions([srow('s1')]);
        host('archive-packed', { archives: null, current: null, result: null, error: null });
        eq([packedEl.hidden, count('archive-sessions')], [true, 1], 'laufendes Archiv: keine Leiste');
        host('archive-packed', { archives: [], current: { name: 'archiv-2026-10-01_2026-10-31.zip', from: '2026-10-01', to: '2026-10-31' }, result: null, error: null });
        eq([packedEl.hidden, packedText.textContent.startsWith('Gepackt: 01.10.–31.10.')], [false, true], 'Leiste „Gepackt: …“ (AR9)');
        eq([count('archive-sessions'), rowKeys()], [2, []], 'neue Quelle: Liste neu geholt');
        packedClose.click();
        eq(last('archive-close-packed'), { type: 'archive-close-packed' }, 'Zurück zum laufenden Archiv');
        host('archive-packed', { archives: [], current: null, result: null, error: null });
        eq([packedEl.hidden, count('archive-sessions')], [true, 3], 'wieder laufendes Archiv');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Hinweise_vom_Host_und_Dialog_Oeffnen_mit() => Check("""
        open();
        host('banner', { level: 'info', text: 'Die Datei gibt es nicht mehr: a.cs' });
        eq(banners.textContent.includes('Die Datei gibt es nicht mehr: a.cs'), true, 'Hinweisleiste (AR18)');
        host('editor-choice', { request: 3, editors: [{ id: 'code', name: 'VS Code' }] });
        eq(choice.hidden, false, 'Dialog „Öffnen mit …“');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Dateizeilen_springen_und_haben_das_Kontextmenue() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'fileChange', { title: 'Edit', text: 'C:\\p\\a.cs', path: 'C:\\p\\a.cs', line: 7, added: 2, removed: 1 }),
          it(1, 'text', { text: 'dazwischen' }), it(2, 'fileChange', { title: 'Edit', text: 'C:\\p\\a.cs', path: 'C:\\p\\a.cs', line: 30, added: 1 }),
          it(3, 'fileRead', { title: 'Read', text: 'C:\\p\\b.cs', path: 'C:\\p\\b.cs', line: 1 })], [],
          { files: [{ path: 'C:\\p\\a.cs', added: 3, removed: 1, changeItems: [0, 2], onlyRead: false },
            { path: 'C:\\p\\b.cs', added: 0, removed: 0, changeItems: [3], onlyRead: true }] });
        const rows = byClass(filesEl, 'ar-file');
        eq(rows.map(r => r.dataset.path), ['C:\\p\\a.cs', 'C:\\p\\b.cs'], 'geändert, darunter gelesen (5.5)');
        eq([text(rows[0], 'ar-file__stats'), text(rows[0], 'ar-file__times'), text(filesEl, 'ar-files__heading')], ['+3 −1', '2 ×', 'Gelesen'], '+n −m und „2 ×“');
        const button = one(rows[0], 'ar-file__button');
        button.click();
        eq(itemEl(0).dataset.selected, 'true', 'Klick springt zur ersten Änderung');
        button.click();
        eq([itemEl(0).dataset.selected ?? null, itemEl(2).dataset.selected], [null, 'true'], 'weitere Klicks laufen durch die Änderungen');
        rows[0].fire('contextmenu', { type: 'contextmenu', clientX: 10, clientY: 10, target: button });
        const menu = document.getElementById('file-menu');
        eq(menu.hidden, false, 'Kontextmenü an der Dateizeile (createFileMenu)');
        walk(menu, n => n.tagName === 'BUTTON' && n.textContent === 'Im Editor öffnen')[0].click();
        eq(last('open-file'), { type: 'open-file', path: 'C:\\p\\a.cs', line: 7 }, 'open-file an den Host (AR18)');
        rows[1].fire('contextmenu', { type: 'contextmenu', clientX: 10, clientY: 10, target: one(rows[1], 'ar-file__button') });
        walk(menu, n => n.tagName === 'BUTTON' && n.textContent === 'Im Explorer zeigen')[0].click();
        eq(last('reveal-file'), { type: 'reveal-file', path: 'C:\\p\\b.cs' }, 'reveal-file');
        onlyAllowed();
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Filter_blendet_aus_und_laesst_Fundstellen() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'prompt', { title: 'Auftrag', text: 'los' }), it(1, 'text', { text: 'suche hier' }), it(2, 'tool', { title: 'Bash', text: 'ls' }),
          it(3, 'fileChange', { title: 'Edit', text: 'C:\\a', path: 'C:\\a' })], [occ(1, 'text', 0)]);
        filterButtons[2].click();
        const shown = () => byClass(strandEl, 'ar-item').filter(n => !n.hidden).map(n => n.dataset.item);
        eq([shown(), filterButtons.map(b => b.getAttribute('aria-checked'))], [['1', '3'], ['false', 'false', 'true', 'false', 'false']],
          'Dateien: nur Dateien und die Fundstelle (AR11)');
        filterButtons[0].click();
        eq(shown(), ['0', '1', '2', '3'], 'Alles');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Filter_ist_ein_Segment_mit_Radios_und_Pfeiltasten() => Check("""
        // UX Teil 4, Task 4 (R0-10): role=radio, aria-checked statt aria-pressed, rollender tabindex, Tasten über bindRadioKeys.
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'prompt', { title: 'Auftrag', text: 'los' }), it(1, 'text', { text: 'suche hier' }), it(2, 'tool', { title: 'Bash', text: 'ls' }),
          it(3, 'fileChange', { title: 'Edit', text: 'C:\\a', path: 'C:\\a' })], [occ(1, 'text', 0)]);
        const state = () => filterButtons.map(b => [b.getAttribute('role'), b.getAttribute('aria-checked'), b.getAttribute('tabindex'), b.getAttribute('aria-pressed')]);
        eq(state(), [['radio', 'true', '0', null], ['radio', 'false', '-1', null], ['radio', 'false', '-1', null], ['radio', 'false', '-1', null], ['radio', 'false', '-1', null]],
          'Anfang: „Alles“ gewählt und die eine Haltestelle');
        const shown = () => byClass(strandEl, 'ar-item').filter(n => !n.hidden).map(n => n.dataset.item);
        filterButtons[0].focus();
        const ev = press(filterButtons[0], 'ArrowRight');
        const byKey = shown();
        eq([ev.defaultPrevented, document.activeElement === filterButtons[1], state().map(s => s[1]), state().map(s => s[2])],
          [true, true, ['false', 'true', 'false', 'false', 'false'], ['-1', '0', '-1', '-1', '-1']], 'Pfeil rechts wählt „Nachrichten“, Fokus und Haltestelle gehen mit');
        filterButtons[0].click();
        filterButtons[1].click();
        eq([byKey, byKey.length < 4], [shown(), true], 'gleiche Einträge wie ein Klick');
        press(filterButtons[1], 'End');
        eq([filterButtons[4].getAttribute('aria-checked'), document.activeElement === filterButtons[4]], ['true', true], 'Ende wählt den letzten');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Zeilenart_Symbol_Wort_und_Umschalter_mit_Chevron_UX_Teil_4() => Check("""
        open();
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'tool', { title: 'Bash', text: 'ls', output: 'a' }), it(1, 'text', { text: 'suche' }),
          it(2, 'attachment', { title: 'hook', text: 'x' }), it(3, 'other', { title: 'ai-title', text: 'y' }), it(4, 'prompt', { title: 'Auftrag', text: 'los' })],
          [occ(1, 'text', 0)]);
        const glyph = n => walk(n, x => x.className.split(' ').includes('wb-icon'))[0] ?? null;
        eq([glyph(one(itemEl(0), 'ar-item__symbol')).textContent, text(itemEl(0), 'ar-item__kind'), text(itemEl(1), 'ar-item__kind')],
          [ICONS.tool, 'Werkzeug', 'Text'], 'Symbol und Wort der Art');
        eq([byClass(itemEl(4), 'ar-item__kind').length, byClass(itemEl(4), 'ar-item__symbol').length], [0, 1], 'ohne Wort kein Platz, Symbol bleibt');
        const toggle = one(itemEl(0), 'ar-item__toggle');
        eq([glyph(toggle).textContent, glyph(toggle).className.split(' ').includes('wb-icon--small'), toggle.getAttribute('aria-label')],
          [ICONS.chevronRight, true, 'Eintrag aufklappen'], 'Umschalter zu: Chevron rechts');
        // Abnahme Teil 4a (ar-archiv R10c, R11a): Die Maus trifft das Symbol; setIcon tauscht es beim Umschalten aus, und der Klick
        // steigt mit dem ausgehängten Ziel weiter zur Kopfzeile – die darf nicht noch einmal umschalten.
        glyph(toggle).fire('click');
        eq([toggle.getAttribute('aria-expanded'), bodyOf(0).hidden, glyph(toggle).textContent], ['true', false, ICONS.chevronDown], 'Klick auf das Symbol klappt auf');
        glyph(toggle).fire('click');
        eq([toggle.getAttribute('aria-expanded'), bodyOf(0).hidden], ['false', true], 'Klick auf das Symbol klappt zu');
        toggle.focus();
        press(toggle, 'Enter');
        eq([glyph(toggle).textContent, one(itemEl(0), 'ar-item__toggle') === toggle, document.activeElement === toggle, document.activeElement === document.body],
          [ICONS.chevronDown, true, true, false], 'Enter: Chevron unten, derselbe Knoten behält den Fokus');
        const group = walk(strandEl, n => n.className.split(' ').includes('ar-group'))[0];
        const gt = one(group, 'ar-group__toggle');
        eq([glyph(gt).textContent, gt.getAttribute('aria-expanded')], [ICONS.chevronRight, 'false'], 'Gruppe zu');
        gt.focus();
        press(gt, 'Enter');
        eq([glyph(gt).textContent, gt.getAttribute('aria-expanded'), one(group, 'ar-group__toggle') === gt, document.activeElement === gt],
          [ICONS.chevronDown, 'true', true, true], 'Gruppe auf, Fokus am selben Knoten');
        const state = one(agentEl, 'ar-state');
        eq([glyph(state).textContent, glyph(state).className.split(' ').includes('wb-icon--small'), text(state, 'ar-state__word')], [ICONS.done, true, 'fertig'], 'Zustand: Symbol und Wort');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Wort_der_Art_ist_kein_Feld() => Check("""
        // R0-9: Das Wort (itemView.word) steht in .ar-item__kind und ist kein Feld – weder Fundstelle noch Zähler noch F3.
        open();
        search('geändert');
        results('geändert', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'fileChange', { title: 'Edit', text: 'C:\\a.cs geändert', path: 'C:\\a.cs', added: 1 })], [occ(0, 'text', 7, 8)], { query: 'geändert' });
        const kind = one(itemEl(0), 'ar-item__kind');
        eq([kind.textContent, walk(kind, n => n.tagName === 'MARK' || n.className.split(' ').includes('ar-item__hit') || n.className.split(' ').includes('ar-mark')).length],
          ['geändert', 0], 'das Wort der Art trägt keine Markierung');
        eq([marks().length, text(document.body, 'ar-counter')], [1, '1 von 1'], 'eine Fundstelle, Zähler 1 von 1');
        press(document.body, 'F3');
        eq([text(document.body, 'ar-counter'), active().length], ['1 von 1', 1], 'F3 bleibt bei der einen');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Strg_F_ins_Suchfeld_und_Fehler_der_Suche() => Check("""
        open();
        document.body.focus();
        const ev = press(document.body, 'f', { ctrlKey: true });
        eq([document.activeElement === queryEl, ev.defaultPrevented], [true, true], 'Strg+F ins Suchfeld');
        search('ab');
        results('ab', [], { error: 'Suchbegriffe brauchen mindestens 3 Zeichen.' });
        eq(statusEl.textContent, 'Suchbegriffe brauchen mindestens 3 Zeichen.', 'Hinweis des Hosts als Text');
        search('nichts');
        results('nichts', []);
        eq(statusEl.textContent, 'Keine Treffer.', 'keine Treffer');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Erste_Optionen_und_Symbole_des_Kopfs_UX_Teil_4() => Check("""
        // UX Teil 4, Task 3 (R0-6): ohne die Wörter „Projekt:“ und „Zeitraum:“ heißen die ersten Optionen „Alle Projekte“ und „Gesamter Zeitraum“;
        // archive-page.js setzt die Symbole beim Start über setIcon in die leeren Plätze (kein Zeichen im Markup).
        open();
        sessions([srow('s1')], { projects: [{ name: 'C--p', path: 'C:\\p', last: iso(100) }] });
        eq([projectEl.children[0].getAttribute('value'), projectEl.children[0].textContent], ['', 'Alle Projekte'], 'erste Option des Projekts');
        eq([rangeEl.children[0].getAttribute('value'), rangeEl.children[0].textContent], ['all', 'Gesamter Zeitraum'], 'erste Option des Zeitraums');
        const names = { 'ar-head-icon': 'archive', 'ar-search-icon': 'search', 'ar-project-chevron': 'chevronDown', 'ar-range-chevron': 'chevronDown',
          'ar-menu-icon': 'more', 'ar-packed-icon': 'back', 'ar-folder-icon': 'folder', 'ar-folder-warn': 'warn', 'ar-prev-icon': 'chevronUp', 'ar-next-icon': 'chevronDown',
          'ar-back-icon': 'back' };
        for (const [id, name] of Object.entries(names)) {
          const glyph = walk(slots[id], n => n.className.split(' ').includes('wb-icon'))[0];
          eq([id, glyph ? glyph.textContent : null], [id, ICONS[name]], 'Symbol in ' + id);
        }
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Trefferzeile_zeigt_je_Art_Symbol_und_Wort() => Check("""
        open();
        search('Placement');
        results('Placement', [hit('s1/a', { kinds: ['changed', 'read', 'message', 'text'] }), hit('s1/b', { kinds: [] })]);
        const kinds = byClass(rowOf('s1/a'), 'ar-kind');
        eq(kinds.length, 4, 'je Art ein .ar-kind');
        const expected = [['changed', 'geändert'], ['text', 'gelesen'], ['mail', 'Nachricht'], ['message', 'Text']];
        kinds.forEach((k, i) => {
          const glyph = walk(k, n => n.className.split(' ').includes('wb-icon'))[0];
          eq([glyph.className.split(' ').includes('wb-icon--small'), glyph.textContent, text(k, 'ar-kind__word')], [true, ICONS[expected[i][0]], expected[i][1]],
            'Art ' + i + ': Symbol (small) und sichtbares Wort');
        });
        eq([byClass(rowOf('s1/b'), 'ar-kind').length, byClass(rowOf('s1/b'), 'ar-row__kinds').length], [0, 0], 'ohne Arten kein Platz');
        eq(logs(), [], 'keine Fehler');
        """);

    private const string RoomRig = """
        const GB = 1024 * 1024 * 1024;
        const room = { drive: 'C:', freeBytes: 6.25 * GB, neededBytes: 17 * GB };
        const roomState = r => host('archive-state', { phase: 'idle', done: 0, total: 0, completeness: 1, lastSync: null, sessions: 0, bytes: 0, space: 'ok', room: r });
        const glyphOf = slot => { const g = walk(slot, n => n.className.split(' ').includes('wb-icon'))[0]; return g ? g.textContent : null; };
        """;

    private static void CheckRoom(string body) =>
        JsModule.Load("archive-page.js", "bridge.js", "icons.js", "archive-format.js").Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + RoomRig + body);

    [Fact]
    public void Hinweis_bei_room_mit_Knopf() => CheckRoom("""
        let opened = 0;
        open({ dialogs: { locations: { open() { opened++; } }, isOpen: () => false } });
        roomState(room);
        eq([folderHint.hidden, folderText.textContent, glyphOf(slots['ar-folder-warn'])], [false, roomText(room), ICONS.warn], 'Satz AS5 mit Symbol warn');
        eq(folderText.textContent, 'Zu wenig Platz für das Archiv auf C: 6,2 GB frei, etwa 17 GB nötig – anderen Ordner wählen', 'Wortlaut');
        eq(footEl.textContent.includes(roomText(room)), true, 'Fußzeile mit demselben Satz');
        folderButton.click();
        eq([last('archive-choose-folder'), opened, count('archive-locations')], [{ type: 'archive-choose-folder', target: 'default' }, 0, 0],
          '„Ordner wählen …“ wählt direkt, ohne den Dialog');
        press(folderButton, 'Enter');
        eq(count('archive-choose-folder'), 2, 'Enter wie Klick');
        onlyAllowed();
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Hinweis_ohne_room_verborgen() => CheckRoom("""
        open();
        eq(folderHint.hidden, true, 'Anfang verborgen');
        roomState(null);
        eq(folderHint.hidden, true, 'room null');
        host('archive-state', { phase: 'idle', done: 0, total: 0, completeness: 1, lastSync: null, sessions: 0, bytes: 0, needsFolder: true });
        eq([folderHint.hidden, footEl.textContent.includes('Kein Ablageort gewählt')], [true, false], 'needsFolder gibt es nicht mehr (AS9)');
        roomState(room);
        eq(folderHint.hidden, false, 'room: sichtbar');
        roomState(null);
        eq([folderHint.hidden, byClass(footEl, 'ar-foot__warn').length], [true, 0], 'nach der Ordnerwahl wieder verborgen, keine Warnung');
        roomState({ drive: 'C:' });
        eq(folderHint.hidden, true, 'unvollständiges room: verborgen');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Hinweis_im_Lesemodus_verborgen() => CheckRoom("""
        open({ readOnly: true });
        roomState(room);
        eq([folderHint.hidden, !!folderButton.hidden], [true, true], 'nur lesen: kein Hinweis, kein Knopf');
        folderButton.click();
        eq(count('archive-choose-folder'), 0, 'nichts gesendet');
        eq(logs(), [], 'keine Fehler');
        """);

    private const string GotoRig = """
        const goto = (key, query) => host('archive-goto', { key, query });
        const toolTypes = ['archive-pack-preview', 'archive-pack', 'archive-pack-cancel', 'archive-packed-list', 'archive-open-packed', 'archive-close-packed',
          'archive-locations', 'archive-choose-folder', 'archive-folder-answer', 'archive-remove-project', 'archive-move', 'archive-rebuild'];
        const agents = () => sent().filter(m => m.type === 'archive-agent');
        const searchesSent = () => sent().filter(m => m.type === 'archive-search');
        const packedMsg = () => host('archive-packed', { archives: [], current: { name: 'x.zip', from: '2026-10-01', to: '2026-10-31' }, result: null, error: null });
        const noRoom = () => host('archive-state', { phase: 'idle', done: 0, total: 0, completeness: 1, lastSync: null, sessions: 0, bytes: 0,
          room: { drive: 'C:', freeBytes: 0, neededBytes: 10 * 1024 * 1024 * 1024 } });
        """;

    [Fact]
    public void Nur_lesen_verbirgt_Menue_und_Ordnerknopf_und_zeigt_den_Satz() => Check(GotoRig + """
        open({ readOnly: true });
        noRoom();
        eq([!!menuButton.hidden, !!folderButton.hidden, !!folderHint.hidden, !!readonlyEl.hidden, !!packedEl.hidden],
          [true, true, true, false, true], 'Menü, Ablageort-Knopf und -Hinweis weg, Satz sichtbar, Leiste der gepackten Archive aus');
        eq(walk(head, n => n === readonlyEl).length, 1, 'der Satz liegt im Kopf (R0-7)');
        eq(readonlyEl.textContent, 'Nur lesen – Packen und Verschieben gehen im Fenster „Archiv“ eines Cockpits.', 'Satz wörtlich');
        host('archive-state', { phase: 'idle', done: 0, total: 0, completeness: 1, lastSync: null, sessions: 1007, bytes: 2048, room: null });
        eq(footEl.textContent, '1007 Sitzungen · 2 KB', 'Fuß ohne „Stand: noch keine Übernahme“');
        packedMsg();
        eq(!!packedEl.hidden, true, 'die Leiste der gepackten Archive erscheint nie');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Ohne_readOnly_bleibt_alles_wie_bisher_und_goto_wird_ignoriert() => Check(GotoRig + """
        open();
        noRoom();
        sessions([srow('s1')]);
        eq([!!menuButton.hidden, !!folderButton.hidden, !!folderHint.hidden, !!readonlyEl.hidden], [false, false, false, true], 'Menü und Ablageort da, Satz verborgen');
        packedMsg();
        eq(!!packedEl.hidden, false, 'Leiste der gepackten Archive wie bisher');
        const before = sent().length;
        goto('s1/main', 'suche');
        eq([sent().slice(before).map(m => m.type), queryEl.value], [[], ''], 'archive-goto erreicht die Seite der Cockpits nie: ignoriert');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Nur_lesen_sendet_keine_Werkzeug_Nachricht() => Check(GotoRig + """
        open({ readOnly: true });
        sessions([srow('s1')]);
        menuButton.click();
        folderButton.click();
        packedClose.click();
        press(menuButton, 'Enter');
        search('suche');
        results('suche', [hit('s1/a')]);
        goto('s1/a', 'suche');
        one(rowOf('s1/a'), 'ar-row__button').click();
        eq([...new Set(sent().map(m => m.type))], ['archive-ready', 'archive-sessions', 'archive-search', 'archive-agent'],
          'genau diese Typen, keiner der Werkzeuge');
        eq(sent().filter(m => toolTypes.includes(m.type)), [], 'keine Nachricht von Packen, Verschieben, Ablageorten, Neuaufbau');
        onlyAllowed();
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Goto_setzt_Suche_und_oeffnet_den_Agenten() => Check(GotoRig + """
        open({ readOnly: true });
        sessions([srow('s1')]);
        goto('s1/sub', 'suche');
        eq(queryEl.value, 'suche', 'Suchfeld trägt den Suchtext');
        eq(searchesSent().slice(-1), [{ type: 'archive-search', query: 'suche', project: null, from: null, to: null, cursor: null, standard: false }], 'Suche');
        eq(agents(), [{ type: 'archive-agent', key: 's1/sub', query: 'suche' }], 'Agent über den vorhandenen Weg, mit dem Suchtext');
        results('suche', [hit('s1/sub')]);
        view('s1/sub', [it(0, 'text', { text: 'suche hier' })], [occ(0, 'text', 0)]);
        eq([marks().length, rowKeys()], [1, ['s1/sub']], 'Fundstelle markiert, Treffer in der Liste');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Goto_ohne_Suchtext_laesst_die_Suche_wie_sie_ist() => Check(GotoRig + """
        open({ readOnly: true });
        sessions([srow('s1')]);
        goto('s1/main', null);
        eq([searchesSent().length, queryEl.value, agents()], [0, '', [{ type: 'archive-agent', key: 's1/main', query: null }]], 'nur der Agent, keine Suche');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Goto_vor_der_ersten_Listenantwort_wird_danach_angewendet() => Check(GotoRig + """
        open({ readOnly: true });
        goto('s1/sub', 'suche');
        eq([agents(), searchesSent(), queryEl.value], [[], [], ''], 'vor der Antwort der Startliste nichts');
        sessions([srow('s1')], { projects: [{ name: 'p', path: 'C:\\p' }] });
        eq([projectEl.children.length, agents()], [2, [{ type: 'archive-agent', key: 's1/sub', query: 'suche' }]], 'danach: Projekte gezeichnet, Sprung angewendet');
        eq([searchesSent().length, queryEl.value], [1, 'suche'], 'Suche gesetzt');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Spaete_Startliste_ueberschreibt_die_Suche_nicht() => Check(GotoRig + """
        open({ readOnly: true });
        sessions([srow('s1')]);
        goto('s1/sub', 'suche');
        results('suche', [hit('s1/sub')]);
        sessions([srow('s9')]);
        eq([rowKeys(), queryEl.value], [['s1/sub'], 'suche'], 'eine späte Antwort der Startliste lässt Liste und Suche stehen');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Zweites_Goto_springt_im_offenen_Fenster() => Check(GotoRig + """
        open({ readOnly: true });
        sessions([srow('s1')]);
        goto('s1/sub', 'suche');
        results('suche', [hit('s1/sub')]);
        view('s1/sub', [it(0, 'text', { text: 'suche hier' })], [occ(0, 'text', 0)]);
        goto('s2/main', 'zweite');
        eq(queryEl.value, 'zweite', 'neuer Suchtext');
        eq(searchesSent().slice(-1)[0].query, 'zweite', 'neue Suche');
        eq(agents().slice(-1), [{ type: 'archive-agent', key: 's2/main', query: 'zweite' }], 'neuer Agent');
        eq(backButton.disabled, false, 'Alt+← führt zum vorigen Agenten zurück');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void Goto_zu_unbekanntem_Agenten_laesst_die_Liste_mit_der_Suche_stehen() => Check(GotoRig + """
        open({ readOnly: true });
        sessions([srow('s1')]);
        goto('s1/weg', 'suche');
        results('suche', [hit('s1/a')]);
        host('archive-agent-view', { key: 's1/weg', query: 'suche', agent: null, path: [], children: [], items: [], files: [], occurrences: [],
          error: 'Dieser Agent ist nicht mehr im Archiv.' });
        eq([rowKeys(), queryEl.value], [['s1/a'], 'suche'], 'Liste und Suche bleiben');
        eq(emptyEl.textContent, 'Dieser Agent ist nicht mehr im Archiv.', 'der Strang sagt, was los ist (kein leerer Zustand ohne Text)');
        eq(logs(), [], 'keine Fehler');
        """);

    // ---------- die Seite zeigt ihre Texte aus texts/archive.en.js ----------

    [Fact]
    public void Seite_englisch()
    {
        JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM", "archive-page.js", "bridge.js", "icons.js", "archive-format.js")
            .Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + """
            const german = /[äöüÄÖÜß„“]|(Sitzung|Sitzungen|Archiv|Fundstelle|Fundstellen|Treffer|Zeitraum|Datei|Dateien|Fehler|Nachricht|Strang|Zurück|Weitere|Hauptsitzung)/;
            open();
            eq(counterEl.getAttribute('title').startsWith('Ctrl+F search box'), true, 'Kurzhilfe am Zähler');
            sessions([], { projects: [] });
            eq(statusEl.textContent, 'No sessions in the archive yet.', 'leere Liste');
            eq(projectEl.children[0].textContent, 'All projects', 'erste Option');
            search('nichts');
            results('nichts', []);
            eq(statusEl.textContent, 'No hits.', 'keine Treffer');
            search('suche');
            results('suche', [hit('s1/main', { name: 'Hauptsitzung', kinds: ['changed', 'error'] }), hit('s1/a1')]);
            eq(rowOf('s1/main').textContent.includes('Main session'), true, 'Hauptsitzung nach Schlüssel');
            eq(rowOf('s1/main').textContent.includes('Error'), true, 'Art der Fundstelle');
            one(rowOf('s1/a1'), 'ar-row__button').click();
            view('s1/a1', [it(0, 'prompt', { title: 'Prompt', text: 'hallo suche' }), it(1, 'apiError', { title: 'API error', text: 'x' }),
              it(2, 'agentCall', { title: 'Find', text: 'y', counterpart: 'Explore', counterpartKey: 's1/a2' }), it(3, 'interrupted', { title: 'interrupted', text: 'z', ownTitle: true })],
              [occ(0, 'text', 6, 5)]);
            eq(agentEl.textContent.includes('Main session'), true, 'Familie: Hauptsitzung');
            eq(agentEl.textContent.includes('started by'), true, 'gestartet von');
            eq(itemEl(2).textContent.includes('Prompt to Explore'), true, 'Auftrag an');
            eq(itemEl(1).textContent.includes('Error'), false, 'Wort „Error“ nicht doppelt');
            eq(counterEl.textContent, '1 of 1', 'Zähler');
            const texts = [statusEl.textContent, agentEl.textContent, itemEl(0).textContent, itemEl(1).textContent, itemEl(2).textContent, itemEl(3).textContent, footEl.textContent, emptyEl.textContent];
            eq(texts.filter(t => german.test(t)), [], 'kein Deutsch auf der Seite');
            eq(logs(), [], 'keine Fehler');
            """);
    }
}
