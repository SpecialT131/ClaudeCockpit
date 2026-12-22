// CentralFilesTests.cs – Tests für den Bereich „Dateien“ der Zentrale
// Zweck: prüft im Schein-DOM (AgentWindowDom.FakeDom, Gerüst CentralDom) den Bereich so, wie der Host ihn bedient: Reiter gesperrt ohne Projekt mit Grund, bleibt bei „Alle Projekte“ gewählt (leerer Zustand),
//        central-area je Wechsel; ohne Suchtext „Nicht committet“ aus gitRows (F6 a; version 0 = lädt, git erst nach ready bzw.
//        version 0); Suche über createFolderSearch (Tipp-Pause 250 ms, Gruppen, Treffer als Ebene 2, Anordnung unter der Maus
//        gehalten, höchstens alle 250 ms gezeichnet, Ende einmal als role status); „pausiert“; Wählen (Klick sofort, Pfeile nach
//        200 ms Ruhe), Öffnen nur mit Eingabe und Doppelklick; Kontextmenü aus fileMenuItems mit Kopie als Hinweis und „Diff gegen
//        HEAD“; Programmdatei nur als Änderungen gegen HEAD, sonst Karte; nie file-changes; Projektwechsel (neue Kennung, Vorschau
//        weg, git verworfen), lost und ready; Ordner nur aus der Auswahl des Hosts (nichts vor dem central-select); F3 a (Klick und
//        Eingabe auf eine laufende Sitzung im Bereich „Dateien“), Strg+Tab, Strg+Umschalt+F, F6 und Strg+F in der Vorschau; nur
//        Nachrichten der Tür. Dazu die reinen Regeln (filesTarget, filesTabState, previewPlan, filesStatus). Zeitzone Europe/Berlin.
//        drei Bereiche – Strg+Tab mit gesperrtem „Dateien“ geht weiter zu „Aufgaben“ (bewusst angepasst),
//        stepArea und regionOrder kennen „tasks“.
//        untereinander rollt der Bereich als Ganzes,
//        data-pick der Teilung (ohne gewählte Datei nimmt die Liste die Höhe), Fokus in Liste oder Vorschau rollt bis zur Teilung.
//        Doppelklick nach dem Rollen öffnet die Datei des ersten Klicks
//        (Mausweg mit Klickzahl); Karte „Wähle in der Liste eine Datei …“.
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralFilesTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js",
            "central-files-format.js", "central-areas.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + body);

    /// <summary>Zwei Projekte, eine Sitzung ohne Ordner, Helfer für den Bereich „Dateien“.</summary>
    private const string Rig = """
        const P = 'C:\\Projekte\\Alpha', PK = 'p:c:\\projekte\\alpha';
        const B = 'D:\\Beta', BK = 'p:d:\\beta';
        const tabF = byId('central-tab-files'), tabS = byId('central-tab-sessions');
        const paneF = byId('central-panel-files'), paneS = byId('central-panel-sessions');
        const filesEl = byId('central-files');
        const fsearch = () => byId('central-files-search');
        const ftree = () => byId('central-files-tree');
        const frows = () => walk(ftree(), n => n.getAttribute('role') === 'treeitem');
        const frow = (rel, root = P) => frows().find(n => n.getAttribute('aria-level') === '1' && n.dataset.path === root + '\\' + rel) ?? null;
        const fgroups = () => walk(ftree(), n => n.className === 'wb-fgroup').map(n => n.textContent);
        const fnote = () => { const n = one(filesEl, 'wb-flist-empty'); return n.hidden ? null : text(n, 'wb-flist-empty__text'); };
        const fstatus = () => text(byId('central-files-status'), 'wb-fstatus__text');
        if (typeof FakeElement.prototype.select !== 'function') FakeElement.prototype.select = function () {};
        const flive = () => walk(filesEl, n => n.getAttribute('role') === 'status' && n.className === 'visually-hidden')[0].textContent;
        const ch = (rel, kind, f = {}) => ({ path: P + '\\' + rel, relPath: rel, kind, staged: false, unstaged: true, agents: [], ...f });
        const git = (version, changed, f = {}) => host('git', { snapshot: { state: 'ok', version, branch: 'main', head: 'abc1234', upstream: null,
          ahead: 0, behind: 0, changed, changedTotal: changed.length, commits: [], hint: null, ...f } });
        const RUN = G(1);
        const projects = () => state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }),
          row(G(2), { cwd: B, title: 'In Beta' }),
          row(G(3), { cwd: null, title: 'Ohne Ordner' }),
        ], { folders: [folder(P), folder(B)] });
        const showFiles = () => {
          open();
          config();
          projects();
          rowEl(PK).fire('click', { detail: 1 });
          tabF.fire('click', { detail: 1 });
          host('central-files', { state: 'ready' });
        };
        const nameHit = (rel, rank = 1) => ({ path: P + '\\' + rel, relPath: rel, inSession: false, nameRank: rank, hitCount: 0, hits: [] });
        const batch = (id, f = {}) => host('search-results', { id, names: [], content: [], done: false, truncated: false, scanned: 0, error: null, ...f });
        const type = value => { fsearch().value = value; fsearch().fire('input'); advance(250); return last('search'); };
        const prevEl = () => byId('central-files-preview');
        const card = () => one(prevEl(), 'wb-prev__state');
        const cardTitle = () => card().hidden ? null : text(card(), 'wb-prev__title-text');

        """;

    [Fact]   // 6.1, 9: gesperrt ohne Projekt mit Grund; gewählt bleibt er bei „Alle Projekte“
    public void Reiter_gesperrt_ohne_Projekt_und_bleibt_bei_Alle_Projekte() => Check("""
        open();
        config();
        projects();
        const disabled = () => [tabF.getAttribute('aria-disabled'), tabF.getAttribute('title'), tabF.getAttribute('aria-description')];
        eq(disabled(), ['true', 'Projekt links wählen', 'Projekt links wählen'], 'Alle Projekte: gesperrt mit Grund (title, aria-description)');
        tabF.fire('click', { detail: 1 });
        eq([count('central-area'), paneF.hidden, tabF.getAttribute('aria-selected')], [0, true, 'false'], 'gesperrt: ohne Wirkung');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq(disabled(), ['true', 'Ordner unbekannt', 'Ordner unbekannt'], 'Sitzung ohne Ordner: Grund „Ordner unbekannt“');
        rowEl(PK).fire('click', { detail: 1 });
        eq(disabled(), [null, null, null], 'Projekt gewählt: frei');
        tabF.fire('click', { detail: 1 });
        eq([last('central-area'), paneF.hidden, paneS.hidden, tabF.getAttribute('aria-selected'), tabF.getAttribute('tabindex'),
            tabS.getAttribute('aria-selected'), tabS.getAttribute('tabindex')],
          [{ type: 'central-area', area: 'files' }, false, true, 'true', '0', 'false', '-1'], 'Bereich „Dateien“ gezeigt, ein Tab-Halt');
        eq([text(filesEl, 'wb-files__name'), one(filesEl, 'wb-files').hidden, one(filesEl, 'wb-files__pad').hidden], ['Alpha', false, true],
          'Kopf mit dem Ordnernamen');
        rowEl('all').fire('click', { detail: 1 });
        eq([tabF.getAttribute('aria-selected'), tabF.getAttribute('aria-disabled'), one(filesEl, 'wb-files').hidden,
            text(filesEl, 'wb-empty__title'), text(filesEl, 'wb-empty__text')],
          ['true', null, true, 'Dateien gibt es je Projekt',
            'Wähle links ein Projekt oder eine Sitzung, um die Dateien in ihrem Ordner zu durchsuchen und zu lesen.'],
          '„Alle Projekte“: der Bereich springt nicht zurück, leerer Zustand, Reiter frei');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq([text(filesEl, 'wb-empty__title'), text(filesEl, 'wb-empty__text')], ['Ordner unbekannt', 'Für diese Sitzung ist kein Ordner bekannt.'],
          'Sitzung ohne Ordner');
        tabS.fire('click', { detail: 1 });
        eq([last('central-area'), paneF.hidden, paneS.hidden, disabled()[1]], [{ type: 'central-area', area: 'sessions' }, true, false, 'Ordner unbekannt'],
          'zurück zu „Sitzungen“: central-area, „Dateien“ wieder gesperrt');
        eq([count('search'), count('preview-open'), count('git-diff')], [0, 0, 0], 'ohne Ordner nichts an den Host');
        onlyAllowed();
        """);

    [Fact]   // F6 a, 6.4: ohne Suchtext die nicht committeten Dateien aus gitRows
    public void Ohne_Suchtext_Nicht_committet_aus_gitRows() => Check("""
        showFiles();
        eq([fgroups(), fnote(), ftree().getAttribute('aria-busy')], [[], 'Lade …', 'true'], 'vor der ersten Lesung: lädt');
        host('git', { snapshot: { state: 'no-repo', version: 0, changed: [], changedTotal: 0 } });
        eq(fnote(), 'Lade …', 'version 0 heißt „noch nicht gelesen“, nicht „kein Repository“');
        git(1, [ch('src\\b.cs', 'modified', { staged: true, unstaged: false }), ch('docs\\a.md', 'added'), ch('neu\\', 'untracked'), ch('x.txt', 'deleted')],
          { changedTotal: 6 });
        eq([fgroups(), fnote(), ftree().getAttribute('aria-busy')], [['Nicht committet (6)'], null, null], 'Gruppe mit changedTotal');
        eq(frows().map(r => [r.dataset.path.slice(P.length + 1), r.getAttribute('aria-label')]),
          [['docs\\a.md', 'Nicht committet, 6: a.md, in docs, neu im Index'], ['neu\\', 'neu, nicht verfolgter Ordner'],
            ['src\\b.cs', 'b.cs, in src, geändert, vorgemerkt'], ['x.txt', 'x.txt, gelöscht, und 2 weitere nicht gezeigt']],
          'Zeilen in der Ordnung von gitRows, Name „‹Datei›, in ‹Ordner›, Art, vorgemerkt“; erste mit Gruppenkopf, letzte mit dem Rest (UX K9)');
        const b = frow('src\\b.cs');
        eq([text(b, 'wb-frow__name'), text(b, 'wb-frow__dir'), one(b, 'wb-gmark').className, one(b, 'wb-gmark').getAttribute('title'),
            one(b, 'wb-gmark').getAttribute('aria-hidden'), text(b, 'wb-frow__kind'), text(b, 'wb-frow__note'), b.getAttribute('title')],
          ['b.cs', 'src', 'wb-gmark wb-g--modified', 'geändert', 'true', 'geändert', 'vorgemerkt', 'src\\b.cs'],
          'Name, Ordner, git-Marke (Glyphe, Wort im Tooltip), Wort und „vorgemerkt“');
        eq([text(one(b, 'wb-gmark'), 'wb-icon'), text(frow('x.txt'), 'wb-icon'), text(frow('docs\\a.md'), 'wb-icon')], ['\uE70F', '\uE7C3', '\uE8A5'],
          'Glyphen aus 4.7: geändert, Art Text bzw. Doku');
        eq([text(ftree(), 'wb-flist-more'), text(filesEl, 'wb-chip--changes')], ['… und 2 weitere', '6 nicht committet'], '„… und n weitere“ und der Chip im Kopf');
        eq(fstatus(), 'Dateinamen und Inhalte im Arbeitsordner durchsuchen (.gitignore gilt).', 'Statuszeile ohne Suchtext');
        git(2, [], { changedTotal: 0 });
        eq([fgroups(), fnote(), one(filesEl, 'wb-chip--changes').hidden], [[], 'Keine nicht committeten Dateien.', true], 'nichts geändert');
        host('git', { snapshot: { state: 'no-repo', version: 3, changed: [], changedTotal: 0 } });
        eq(fnote(), 'Gib oben einen Suchtext ein.', 'kein Repository: Satz zur Suche');
        onlyAllowed();
        """);

    [Fact]   // 6.4, 6.5: createFolderSearch, Gruppen, Anordnung unter der Maus, Takt, Ende einmal als role status
    public void Suche_Treffer_ohne_Springen_und_Ende() => Check("""
        showFiles();
        git(1, [ch('src\\b.cs', 'modified')]);
        fsearch().value = 'Rahmen';
        fsearch().fire('input');
        eq(count('search'), 0, 'Tipp-Pause');
        advance(250);
        const s = last('search');
        eq([s.query, Number.isInteger(s.id)], ['Rahmen', true], 'search { id, query } nach 250 ms');
        batch(s.id, { names: [nameHit('docs\\rahmen.md', 2)], scanned: 120 });
        eq([fgroups(), fstatus()], [['Dateinamen (1)'], 'Suche … 120 Dateien durchsucht'], 'erste Antwort sofort');
        eq(walk(frow('docs\\rahmen.md'), n => n.tagName === 'MARK').map(m => [m.className, m.textContent]), [['wb-match', 'rahmen']], 'Suchtext im Namen markiert');
        ftree().fire('pointerenter');
        batch(s.id, { names: [nameHit('zeta\\Rahmen.cs', 3)], scanned: 400, content: [{ path: P + '\\src\\b.cs', relPath: 'src\\b.cs', inSession: false,
          nameRank: 0, hitCount: 2, hits: [{ line: 112, snippet: ' der Rahmen ist ', matchStart: 5, matchLength: 6 },
            { line: 118, snippet: 'Rahmen lösen', matchStart: 0, matchLength: 6 }] }] });
        eq(fstatus(), 'Suche … 120 Dateien durchsucht', 'höchstens alle 250 ms gezeichnet');
        advance(250);
        const level1 = () => frows().filter(r => r.getAttribute('aria-level') === '1').map(r => r.dataset.path.slice(P.length + 1));
        eq([fgroups(), level1(), fstatus()], [['Dateinamen (2)', 'Im Inhalt (1)'], ['docs\\rahmen.md', 'zeta\\Rahmen.cs', 'src\\b.cs'], 'Suche … 400 Dateien durchsucht'],
          'unter der Maus bleibt die Anordnung, Neues ans Ende');
        ftree().fire('pointerleave');
        eq(level1(), ['zeta\\Rahmen.cs', 'docs\\rahmen.md', 'src\\b.cs'], 'danach neu geordnet (nameRank)');
        const content = frow('src\\b.cs');
        const hits = frows().filter(r => r.getAttribute('aria-level') === '2');
        eq([content.getAttribute('aria-label'), text(content, 'wb-frow__note'), hits.map(h => [h.getAttribute('aria-label'), text(h, 'wb-frow__ln'),
          walk(h, n => n.tagName === 'MARK')[0].textContent])],
          ['Im Inhalt, 1: b.cs, in src, geändert, 2 Treffer', '2 Treffer', [['Zeile 112: der Rahmen ist', '112', 'Rahmen'], ['Zeile 118: Rahmen lösen', '118', 'Rahmen']]],
          'Inhaltstreffer mit Zahl und git-Wort, Treffer als Ebene 2');
        eq(flive(), '', 'während der Suche kein Ergebnis im Live-Bereich');
        batch(s.id, { done: true, scanned: 812 });
        eq([fstatus(), flive()], ['812 Dateien durchsucht.', '812 Dateien durchsucht.'], 'Ende: Statuszeile und einmal role status');
        const t = type('Gibtsnicht');
        batch(t.id, { done: true, scanned: 5 });
        eq([fstatus(), fgroups(), flive()], ['Keine Treffer für „Gibtsnicht“.', [], 'Keine Treffer für „Gibtsnicht“.'], 'ohne Treffer');
        const e = type('kaputt');
        batch(e.id, { done: true, error: 'Der Arbeitsordner lässt sich nicht durchsuchen (kein lokales Laufwerk).' });
        eq([fstatus(), byId('central-files-status').className, one(byId('central-files-status'), 'wb-icon').hidden],
          ['Der Arbeitsordner lässt sich nicht durchsuchen (kein lokales Laufwerk).', 'wb-fstatus wb-fstatus--error', false], 'Fehler mit Symbol und Farbe');
        onlyAllowed();
        """);

    [Fact]   // „pausiert“ als search-results mit paused
    public void Pausiert_Zusatz_der_Statuszeile() => Check("""
        showFiles();
        const s = type('neu');
        batch(s.id, { paused: true });
        eq(fstatus(), 'Suche … 0 Dateien durchsucht (pausiert, solange die Zentrale nicht aktiv ist)', 'pausiert');
        batch(s.id, { paused: false });
        eq(fstatus(), 'Suche … 0 Dateien durchsucht', 'läuft wieder: Zusatz weg');
        batch(s.id, { paused: true });
        batch(s.id, { names: [nameHit('neu.md')], scanned: 30 });
        eq(fstatus(), 'Suche … 30 Dateien durchsucht', 'ein Batch ohne paused hebt den Zusatz auf');
        batch(s.id + 99, { paused: true });
        eq(fstatus(), 'Suche … 30 Dateien durchsucht', 'fremde Kennung: verworfen');
        """);

    [Fact]   // 6.5: Klick sofort, Pfeile nach 200 ms Ruhe; Öffnen nur mit Eingabe und Doppelklick
    public void Waehlen_mit_200_ms_Ruhe_Oeffnen_nur_mit_Eingabe_und_Doppelklick() => Check("""
        showFiles();
        git(1, [ch('docs\\a.md', 'modified'), ch('notes.txt', 'modified'), ch('src\\c.cs', 'modified'), ch('src\\d.cs', 'untracked')]);
        eq([cardTitle(), prevEl().getAttribute('aria-label')], ['Keine Datei gewählt', 'Vorschau'], 'nichts gewählt');
        frow('docs\\a.md').fire('click', { detail: 1 });
        eq([last('preview-open'), count('open-file'), frow('docs\\a.md').getAttribute('aria-selected'), frow('docs\\a.md').getAttribute('tabindex'),
            document.activeElement === frow('docs\\a.md'), prevEl().getAttribute('aria-label'), cardTitle()],
          [{ type: 'preview-open', tab: 'z1', path: P + '\\docs\\a.md' }, 0, 'true', '0', true, 'Vorschau: a.md', null],
          'Klick: wählen und sofort zeigen, nicht im Editor öffnen');
        press(document.activeElement, 'ArrowDown');
        eq([count('preview-open'), document.activeElement === frow('notes.txt'), frow('notes.txt').getAttribute('aria-selected')], [1, true, 'true'],
          'Pfeil: Fokus und Auswahl sofort, Vorschau noch nicht');
        advance(199);
        eq(count('preview-open'), 1, 'vor 200 ms Ruhe nichts');
        advance(1);
        eq([last('preview-close'), last('preview-open')], [{ type: 'preview-close', tab: 'z1' }, { type: 'preview-open', tab: 'z2', path: P + '\\notes.txt' }],
          'nach 200 ms: alter Reiter zu, neuer offen (höchstens einer)');
        press(document.activeElement, 'Enter');
        eq(last('open-file'), { type: 'open-file', path: P + '\\notes.txt', line: 1 }, 'Eingabe: im Editor öffnen');
        press(document.activeElement, 'Enter', { repeat: true });
        eq(count('open-file'), 1, 'Wiederholung ohne Wirkung');
        frow('docs\\a.md').fire('dblclick', { detail: 2 });
        eq(last('open-file'), { type: 'open-file', path: P + '\\docs\\a.md', line: 1 }, 'Doppelklick: im Editor öffnen');
        press(document.activeElement, 'Escape');
        eq(document.activeElement === fsearch(), true, 'Esc in der Liste: ins Suchfeld');
        press(fsearch(), 'ArrowDown');
        eq(document.activeElement.getAttribute('role'), 'treeitem', '↓ im Suchfeld: in die Liste');
        onlyAllowed();
        """);

    [Fact]   // 6.3: Programmdateien nur als Änderungen gegen HEAD, sonst Karte; nie file-changes
    public void Programmdatei_nur_als_Aenderungen_gegen_HEAD() => Check("""
        showFiles();
        git(1, [ch('src\\c.cs', 'modified'), ch('src\\d.cs', 'untracked'), ch('gone.md', 'deleted'), ch('neu\\', 'untracked')]);
        frow('src\\c.cs').fire('click', { detail: 1 });
        eq([count('preview-open'), last('git-diff')], [0, { type: 'git-diff', path: P + '\\src\\c.cs' }], 'geändert: kein Lesen, Diff gegen HEAD');
        host('git-diff', { path: P + '\\src\\c.cs', lines: [{ op: '@', text: '@@ -1,2 +1,3 @@' }, { op: '+', text: '+neu' }], added: 1, removed: 0, error: null });
        eq(walk(prevEl(), n => n.className === 'change-block__label').map(n => n.textContent), ['Gegen HEAD · +1 −0'], 'Änderungen gegen HEAD gezeigt');
        eq(byClass(prevEl(), 'preview__sources')[0].hidden, true, 'keine Quelle „In der Sitzung“');
        frow('src\\d.cs').fire('click', { detail: 1 });
        eq([cardTitle(), text(card(), 'wb-prev__text'), count('git-diff'), count('preview-open')],
          ['Programmdatei', 'Den Inhalt zeigt der Editor. Geänderte Programmdateien stehen hier als Änderungen gegen HEAD.', 1, 0],
          'nicht verfolgt: Karte ohne Lesen');
        const edit = walk(card(), n => n.tagName === 'BUTTON' && !n.hidden)[0];
        eq([text(edit, 'wb-btn__label'), edit.className.includes('wb-btn--primary')], ['Im Editor öffnen', true], 'Hauptknopf der Karte');
        edit.fire('click', { detail: 1 });
        eq(last('open-file'), { type: 'open-file', path: P + '\\src\\d.cs', line: 1 }, 'Karte: im Editor öffnen');
        frow('gone.md').fire('click', { detail: 1 });
        eq([count('preview-open'), last('git-diff')], [0, { type: 'git-diff', path: P + '\\gone.md' }], 'gelöscht: Änderungen statt Vorschau');
        press(frow('gone.md'), 'Enter');
        eq(count('open-file'), 1, 'gelöscht: kein „Im Editor öffnen“');
        frow('neu\\').fire('click', { detail: 1 });
        eq([cardTitle(), text(card(), 'wb-prev__text'), count('preview-open')], ['neu', 'Keine Vorschau: ein Ordner, keine Datei.', 0], 'Ordner: Karte ohne Lesen');
        press(frow('neu\\'), 'Enter');
        eq(last('reveal-file'), { type: 'reveal-file', path: P + '\\neu\\' }, 'Ordner: Eingabe zeigt ihn im Explorer');
        eq(count('file-changes'), 0, 'nie file-changes (Quelle „In der Sitzung“ gibt es hier nicht)');
        frow('src\\c.cs').fire('click', { detail: 1 });
        const diffs = count('git-diff');
        host('git', { snapshot: { state: 'no-repo', version: 0, changed: [], changedTotal: 0 } });
        eq(count('git-diff'), diffs, 'git version 0 fragt „Gegen HEAD“ nicht neu an');
        rowEl(BK).fire('click', { detail: 1 });
        eq([count('git-diff'), cardTitle()], [diffs, 'Keine Datei gewählt'], 'Projektwechsel: kein Diff des alten Pfads, Vorschau weg');
        onlyAllowed();
        """);

    [Fact]   // 6.5: Einträge aus fileMenuItems, Kopie als Hinweis, „Diff gegen HEAD“ zeigt „Änderungen“
    public void Kontextmenue_aus_fileMenuItems() => Check("""
        showFiles();
        git(1, [ch('notes.txt', 'modified')]);
        const menu = () => byId('central-files-menu');
        const labels = () => walk(menu(), n => n.getAttribute('role') === 'menuitem').map(n => text(n, 'context-menu__label'));
        press(frow('notes.txt'), 'ContextMenu');
        eq([menu().hidden, labels()], [false, ['Diff gegen HEAD', 'Im Editor öffnen', 'Im Explorer zeigen', 'Pfad kopieren', 'Relativen Pfad kopieren']],
          'Einträge der git-Zeile');
        walk(menu(), n => n.getAttribute('role') === 'menuitem').find(n => text(n, 'context-menu__label') === 'Pfad kopieren').fire('click', { detail: 1 });
        eq([last('clipboard-write'), walk(toasts, n => n.className.split(' ').includes('wb-toast')).map(t => t.textContent.includes('Pfad kopiert.'))],
          [{ type: 'clipboard-write', text: P + '\\notes.txt' }, [true]], 'Kopie geht an den Host, Rückmeldung als Hinweis');
        press(frow('notes.txt'), 'ContextMenu');
        walk(menu(), n => n.getAttribute('role') === 'menuitem').find(n => text(n, 'context-menu__label') === 'Diff gegen HEAD').fire('click', { detail: 1 });
        eq([last('git-diff'), last('preview-open').path, frow('notes.txt').getAttribute('aria-selected')],
          [{ type: 'git-diff', path: P + '\\notes.txt' }, P + '\\notes.txt', 'true'],
          '„Diff gegen HEAD“: die Vorschau zeigt „Änderungen“ (Text bleibt umschaltbar), die Zeile ist gewählt');
        const s = type('notes');
        batch(s.id, { names: [nameHit('notes.txt')], done: true, scanned: 3 });
        press(frow('notes.txt'), 'ContextMenu');
        eq(labels(), ['Im Editor öffnen', 'Im Explorer zeigen', 'Pfad kopieren', 'Relativen Pfad kopieren'], 'Treffer der Suche: ohne „Diff gegen HEAD“');
        walk(menu(), n => n.getAttribute('role') === 'menuitem').find(n => text(n, 'context-menu__label') === 'Im Editor öffnen').fire('click', { detail: 1 });
        eq(last('open-file'), { type: 'open-file', path: P + '\\notes.txt', line: 1 }, 'Im Editor öffnen');
        onlyAllowed();
        """);

    [Fact]   // Projektwechsel, Ordner nur aus der Auswahl des Hosts, lost und ready
    public void Projektwechsel_neue_Kennung_Vorschau_weg_Ordner_des_Hosts() => Check("""
        showFiles();
        git(1, [ch('notes.txt', 'modified')]);
        frow('notes.txt').fire('click', { detail: 1 });
        const s = type('Rahmen');
        eq(last('preview-open').tab, 'z1', 'Reiter offen');
        const before = sent().length;
        rowEl(BK).focus();
        rowEl(BK).fire('click', { detail: 1 });
        const after = sent().slice(before);
        eq(after.map(m => m.type), ['central-select', 'search'], 'Wechsel: central-select, dann neu (kein search "" – der Host vergisst selbst; K-6)');
        eq([after[1].query, after[1].id > s.id, fsearch().value], ['Rahmen', true, 'Rahmen'],
          'Suchtext bleibt im Feld, neue Kennung');
        eq([text(filesEl, 'wb-files__name'), cardTitle(), count('preview-close')], ['Beta', 'Keine Datei gewählt', 0],
          'gewählte Datei und Vorschau gehen weg (der Host hat sie schon vergessen)');
        git(5, [{ path: B + '\\alt.txt', relPath: 'alt.txt', kind: 'modified' }]);
        fsearch().value = '';
        fsearch().fire('input');
        eq(fnote(), 'Lade …', 'git des alten Stands verworfen, bis version 0 bzw. ready');
        host('git', { snapshot: { state: 'no-repo', version: 0, changed: [], changedTotal: 0 } });
        host('git', { snapshot: { state: 'ok', version: 1, branch: 'dev', changed: [{ path: B + '\\b.txt', relPath: 'b.txt', kind: 'modified' }], changedTotal: 1 } });
        eq([frows().map(r => r.dataset.path), text(filesEl, 'wb-chip--branch')], [[B + '\\b.txt'], 'dev'], 'ab version 0 gilt git des neuen Ordners');

        // Tasten: central-select erst nach 200 ms – bis dahin geht keine Suche an den Host (Ordner nur aus seiner Auswahl).
        const t = type('Kopf');
        const n = sent().length;
        rowEl(BK).focus();
        press(rowEl(BK), 'ArrowUp');
        eq(sent().slice(n).map(m => m.type), [],
          'Pfeil: central-select wartet, die neue Suche auch (Auswahl des Hosts; kein search "", K-6)');
        advance(200);
        const sel = sent().slice(n).filter(m => m.type === 'central-select' || (m.type === 'search' && m.query !== ''));
        eq(sel.map(m => m.type), ['central-select', 'search'], 'nach central-select die gehaltene Suche');
        eq([sel[1].id > t.id, sel[1].query], [true, 'Kopf'], 'mit neuer Kennung und demselben Text');
        onlyAllowed();
        """);

    [Fact]   // central-files lost und ready
    public void Lost_und_ready() => Check("""
        // lost: Suche und Vorschau vergessen; erst nach ready neu fragen (Reiter mit neuer Kennung).
        showFiles();
        git(1, [ch('notes.txt', 'modified')]);
        frow('notes.txt').fire('click', { detail: 1 });
        const u = type('Plan');
        const m0 = sent().length;
        host('central-files', { state: 'lost' });
        eq(sent().slice(m0).filter(m => m.type === 'search' && m.query !== '' || m.type === 'preview-open').length, 0, 'lost: nichts, bis ready');
        host('central-files', { state: 'ready' });
        const again = sent().slice(m0).filter(m => m.type === 'search' && m.query !== '' || m.type === 'preview-open');
        eq([again.map(m => m.type), again[0].query, again[0].id > u.id, again[1].path, again[1].tab !== 'z1'],
          [['search', 'preview-open'], 'Plan', true, P + '\\notes.txt', true], 'ready nach lost: neue Suche und derselbe Reiter neu');
        const m1 = sent().length;
        host('central-files', { state: 'ready' });
        eq(sent().length, m1, 'ready ohne lost: nichts neu (der Host setzt fort)');
        onlyAllowed();
        """);

    [Fact]   // F3 a, 4.5, 8: im Bereich „Dateien“ holt weder Klick noch Eingabe ein Cockpit nach vorn
    public void Klick_und_Eingabe_auf_laufende_Sitzung_im_Bereich_Dateien() => Check("""
        showFiles();
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([last('central-select'), count('central-front'), count('central-side-front'), text(filesEl, 'wb-files__name')],
          [{ type: 'central-select', scope: 'session', key: RUN }, 0, 0, 'Alpha'], 'Klick: wählt nur (Filter des Bereichs), kein central-front');
        press(rowEl('s:' + RUN), 'Enter');
        eq([count('central-front'), document.activeElement === fsearch()], [0, true], 'Eingabe: Fokus ins Suchfeld des Bereichs');
        rowEl('s:' + RUN).fire('click', { detail: 1, ctrlKey: true });
        eq(last('central-side-toggle'), { type: 'central-side-toggle', sessionId: RUN, raise: true }, 'Strg+Klick wirkt in jedem Bereich gleich');
        tabS.fire('click', { detail: 1 });
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(last('central-front'), { type: 'central-front', sessionId: RUN }, 'im Bereich „Sitzungen“ wie bisher nach vorn (ZE18)');
        onlyAllowed();
        """);

    [Fact]   // 8: Strg+Tab, Strg+Umschalt+F, F6 im Bereich „Dateien“, Strg+F in der Vorschau, Pfeile in der Reiterleiste
    public void Tasten_Bereiche_F6_und_Suche() => Check("""
        open();
        config();
        projects();
        byId('central-search').focus();
        docKey('Tab', 9, { ctrlKey: true });
        eq([last('central-area'), paneF.hidden], [{ type: 'central-area', area: 'artifacts' }, true],
          'Strg+Tab: „Dateien“ gesperrt, übersprungen – weiter zu „Artefakte“ (seit Zentrale 7c-1, G4 a)');
        docKey('Tab', 9, { ctrlKey: true, shiftKey: true });
        eq(last('central-area').area, 'sessions', 'zurück zu „Sitzungen“');
        docKey('F', 70, { ctrlKey: true, shiftKey: true });
        eq([last('central-area'), paneF.hidden, document.activeElement === byId('central-search') ? 'kopf' : document.activeElement.dataset.key],
          [{ type: 'central-area', area: 'files' }, false, 'all'], 'Strg+Umschalt+F ohne Projekt: leerer Zustand, Fokus in der Liste');
        docKey('Tab', 9, { ctrlKey: true, shiftKey: true });
        eq(last('central-area').area, 'sessions', 'Strg+Umschalt+Tab: voriger Bereich');
        rowEl(PK).fire('click', { detail: 1 });
        docKey('Tab', 9, { ctrlKey: true });
        eq(last('central-area').area, 'files', 'mit Projekt: Strg+Tab nächster Bereich');
        tabF.focus();
        press(tabF, 'ArrowLeft');
        eq([last('central-area').area, document.activeElement === tabS], ['sessions', true], '← in der Reiterleiste: wählt und fokussiert');
        press(tabS, 'ArrowRight');
        eq([last('central-area').area, document.activeElement === tabF], ['files', true], '→ wählt „Dateien“');
        docKey('F', 70, { ctrlKey: true, shiftKey: true });
        eq(document.activeElement === fsearch(), true, 'Strg+Umschalt+F mit Projekt: Fokus ins Suchfeld');
        host('central-files', { state: 'ready' });
        git(1, [ch('notes.txt', 'modified')]);
        byId('central-search').focus();
        const where = () => {
          const a = document.activeElement;
          if (a === byId('central-search')) return 'kopf';
          if (listEl.contains(a)) return 'liste';
          if (a === fsearch()) return 'suche';
          if (ftree().contains(a)) return 'treffer';
          if (prevEl().contains(a)) return 'vorschau';
          return a.id || a.tagName;
        };
        const seen = [];
        for (let i = 0; i < 5; i++) { docKey('F6', 117); seen.push(where()); }
        eq(seen, ['liste', 'suche', 'treffer', 'vorschau', 'kopf'], 'F6: Kopf → Liste → Suchfeld „Dateien“ → Trefferliste → Vorschau');
        docKey('F6', 117, { shiftKey: true });
        eq(where(), 'vorschau', 'Umschalt+F6 rückwärts');
        docKey('F', 70, { ctrlKey: true });
        eq(where(), 'kopf', 'Strg+F in der Vorschau ohne Datei: Suchfeld der Kopfzeile');
        frow('notes.txt').fire('click', { detail: 1 });
        docKey('F6', 117);
        eq(where(), 'vorschau', 'mit Datei: von der Trefferliste in die Vorschau');
        docKey('F', 70, { ctrlKey: true });
        eq([where(), walk(prevEl(), n => n.className.includes('preview__find'))[0].hidden], ['vorschau', false], 'Strg+F in der Vorschau: deren Suche');
        onlyAllowed();
        """);

    [Fact]   // ↓↑ binnen 200 ms – der Host bleibt beim Ordner, git bleibt gültig
    public void Git_bleibt_beim_Hin_und_Her_binnen_200_ms() => Check("""
        showFiles();
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        git(1, [ch('notes.txt', 'modified')]);
        frow('notes.txt').fire('click', { detail: 1 });
        eq(last('preview-open').tab, 'z1', 'Reiter offen');
        const n = sent().length;
        rowEl('s:' + RUN).focus();
        press(rowEl('s:' + RUN), 'ArrowDown');
        eq([text(filesEl, 'wb-files__name'), fnote()], ['Beta', 'Lade …'], 'Auswahl der Seite auf B: git (des Hosts, A) nicht gezeigt');
        press(document.activeElement, 'ArrowUp');
        advance(250);
        eq(sent().slice(n).filter(m => m.type !== 'search').map(m => m.type), [], 'kein central-select (gleich dem gesendeten), kein preview-close');
        eq([text(filesEl, 'wb-files__name'), frows().map(r => r.dataset.path), prevEl().getAttribute('aria-label')],
          ['Alpha', [P + '\\notes.txt'], 'Vorschau: notes.txt'], 'zurück bei A: git und der Reiter stehen wieder da');
        git(2, [ch('neu.txt', 'modified')]);
        eq([frows().map(r => r.dataset.path), text(filesEl, 'wb-chip--changes')], [[P + '\\neu.txt'], '1 nicht committet'],
          'git(2) wird angenommen und gezeigt (vorher blieb „Lade …“ stehen)');
        onlyAllowed();
        """);

    [Fact]   // lost → ready → v0 → v1 → central-state mit neuem cwd
    public void Git_nach_lost_ready_und_neuem_cwd() => Check("""
        showFiles();
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        git(1, [ch('notes.txt', 'modified')]);
        const C = 'E:\\Gamma';
        host('central-files', { state: 'lost' });
        host('central-files', { state: 'ready' });
        host('git', { snapshot: { state: 'no-repo', version: 0, changed: [], changedTotal: 0 } });
        host('git', { snapshot: { state: 'ok', version: 1, branch: 'main', changed: [{ path: C + '\\a.txt', relPath: 'a.txt', kind: 'modified' }], changedTotal: 1 } });
        state([
          row(RUN, { cwd: C, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Gamma' }),
          row(G(2), { cwd: B, title: 'In Beta' }),
        ], { folders: [folder(P), folder(B)] });
        advance(250);
        eq([text(filesEl, 'wb-files__name'), frows().map(r => r.dataset.path)], ['Gamma', [C + '\\a.txt']],
          'nach dem Stand mit neuem cwd: git des Hosts gilt weiter');
        host('git', { snapshot: { state: 'ok', version: 2, branch: 'main', changed: [{ path: C + '\\b.txt', relPath: 'b.txt', kind: 'added' }], changedTotal: 1 } });
        eq(frows().map(r => r.dataset.path), [C + '\\b.txt'], 'git(2) sichtbar (vorher blieb „Lade …“ stehen)');
        onlyAllowed();
        """);

    [Fact]   // Eingabe auf „Nebeneinander“ holt in jedem Bereich alle Spalten nach vorn
    public void Eingabe_auf_Nebeneinander_in_jedem_Bereich() => Check("""
        open();
        config();
        const framed = (r, column) => ({ ...r, frame: 'framed', column });
        state([framed(row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711 }), 1),
          framed(row(G(2), { cwd: B, source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 4712 }), 2)],
          { folders: [folder(P), folder(B)], frame: { maxColumns: 3, columns: [RUN, G(2)] } });
        rowEl(PK).fire('click', { detail: 1 });
        tabF.fire('click', { detail: 1 });
        rowEl('side').focus();
        const n = count('central-side-front');
        press(rowEl('side'), 'Enter');
        eq([count('central-side-front') - n, last('central-side-front')], [1, { type: 'central-side-front' }],
          'Bereich „Dateien“: Eingabe auf „Nebeneinander“ → alle Spalten nach vorn (keine tote Taste)');
        rowEl('side').fire('click', { detail: 1 });
        eq(count('central-side-front') - n, 1, 'ein Klick wählt nur (F3 a)');
        onlyAllowed();
        """);

    [Fact]   // Esc auf einem Knopf der Suchleiste der Vorschau schließt nur die Suche
    public void Esc_in_der_Suchleiste_der_Vorschau_macht_einen_Schritt() => Check("""
        showFiles();
        git(1, [ch('notes.txt', 'modified')]);
        frow('notes.txt').fire('click', { detail: 1 });
        host('preview', { tab: 'z1', path: P + '\\notes.txt', relPath: 'notes.txt', state: 'ok', text: 'eins\nzwei', binary: false, truncated: false,
          totalBytes: 9, firstLine: 1 });
        docKey('F6', 117);
        docKey('F', 70, { ctrlKey: true });
        const findBar = walk(prevEl(), n => n.className.includes('preview__find'))[0];
        const next = walk(findBar, n => n.tagName === 'BUTTON')[1];
        next.focus();
        press(next, 'Escape');
        eq([findBar.hidden, document.activeElement === fsearch(), prevEl().contains(document.activeElement)], [true, false, true],
          'Suche zu, Fokus bleibt in der Vorschau (nicht zugleich ins Suchfeld „Dateien“)');
        press(document.activeElement, 'Escape');
        eq(document.activeElement === fsearch(), true, 'das nächste Esc: ins Suchfeld „Dateien“');
        """);

    [Fact]   // Bildlauf um den klebenden Kopf der Gruppe ausgeglichen
    public void Bildlauf_unter_dem_klebenden_Gruppenkopf() => Check("""
        showFiles();
        git(1, [ch('a.txt', 'modified'), ch('b.txt', 'modified')]);
        const col = byId('central-files-list');
        col.rect = { left: 0, top: 100, right: 400, bottom: 300, width: 400, height: 200 };
        col.clientHeight = 200;
        col.scrollHeight = 2000;
        col.scrollTop = 500;
        const headNode = one(ftree(), 'wb-fgroup');
        headNode.rect = { left: 0, top: 100, right: 400, bottom: 128, width: 400, height: 28 };
        const a = frow('a.txt');
        a.rect = { left: 0, top: 110, right: 400, bottom: 142, width: 400, height: 32 };
        a.fire('click', { detail: 1 });
        eq(col.scrollTop < 500, true, 'die Zeile unter dem Kopf rückt um dessen Höhe nach unten');
        """);

    [Fact]   // Inhaltstreffer im Text – Nummer der markierten Zeile und Suchtext passiv markiert
    public void Treffer_im_Text_markiert_Zeile_und_Suchtext() => Check("""
        showFiles();
        const s = type('Rahmen');
        host('search-results', { id: s.id, names: [], content: [{ path: P + '\\cfg.json', relPath: 'cfg.json', inSession: false, nameRank: 0, hitCount: 1,
          hits: [{ line: 2, snippet: 'Rahmen', matchStart: 0, matchLength: 6 }] }], done: true, truncated: false, scanned: 3, error: null });
        frows().find(r => r.getAttribute('aria-level') === '2').fire('click', { detail: 1 });
        host('preview', { tab: 'z1', path: P + '\\cfg.json', relPath: 'cfg.json', state: 'ok', text: '{\n"Rahmen": 1\n}', binary: false, truncated: false,
          totalBytes: 14, firstLine: 1 });
        const mark = one(prevEl(), 'preview__mark');
        eq([mark.hidden, mark.textContent], [false, '2'], 'die Markierung trägt die Zeilennummer (Option markNumber)');
        eq(walk(prevEl(), n => n.className.includes('preview__find'))[0].hidden, true, 'die Suchleiste bleibt zu (passiv)');
        """);

    [Fact]   // kein search '' bei verborgenem Bereich; Protokoll über bridge.log
    public void Kein_search_leer_verborgen_und_Protokoll_gedrosselt() => Check("""
        showFiles();
        type('Rahmen');
        tabS.fire('click', { detail: 1 });
        const n = sent().length;
        rowEl(BK).fire('click', { detail: 1 });
        eq(sent().slice(n).map(m => m.type), ['central-select'], 'Projektwechsel im Bereich „Sitzungen“: nur central-select, kein search');
        tabF.fire('click', { detail: 1 });
        eq(sent().slice(n).map(m => m.type === 'search' ? `search:${m.query}` : m.type), ['central-select', 'central-area', 'search:Rahmen'],
          'zurück im Bereich: die gehaltene Suche mit dem Text geht hinaus');
        """);

    [Fact]   // untereinander dasselbe Muster wie „Aufgaben“
    public void Untereinander_Teilung_ohne_Datei_und_Fokus_rollt() => Check("""
        showFiles();
        git(1, [ch('notes.txt', 'modified')]);
        const box = one(filesEl, 'wb-files');
        const split = one(filesEl, 'wb-files__split');
        eq([split.dataset.pick, box.contains(fsearch()), box.contains(split)], ['none', true, true], 'ohne Datei: data-pick none; Suchleiste und Teilung rollen zusammen');
        frow('notes.txt').fire('click', { detail: 1 });
        eq(split.dataset.pick, 'some', 'mit gewählter Datei: some');
        focusEvents = true;
        box.rect = { left: 400, right: 1000, top: 100, bottom: 400, width: 600, height: 300 };
        box.clientHeight = 300;
        box.scrollHeight = 620;
        box.scrollTop = 0;
        split.rect = { left: 400, right: 1000, top: 280, bottom: 580, width: 600, height: 300 };
        fsearch().focus();
        eq(box.scrollTop, 0, 'Fokus ins Suchfeld: bleibt am Anfang');
        frow('notes.txt').focus();
        eq(box.scrollTop, 180, 'Fokus in die Liste: bis zur Teilung');
        fsearch().focus();
        eq(box.scrollTop, 0, 'Fokus ins Suchfeld: an den Anfang');
        focusEvents = false;
        """);

    [Fact]   // untereinander rollt die Fläche gleich nach dem ersten Klick; der zweite Klick eines
             // Doppelklicks landet dann auf einer anderen Zeile. Der Doppelklick öffnet trotzdem die Datei des ersten Klicks, nie eine andere.
    public void Doppelklick_nach_dem_Rollen_oeffnet_die_Datei_des_ersten_Klicks() => Check("""
        showFiles();
        git(1, [ch('a.txt', 'modified'), ch('b.txt', 'modified'), ch('c.txt', 'modified')]);
        const box = one(filesEl, 'wb-files');
        const split = one(filesEl, 'wb-files__split');
        focusEvents = true;
        box.rect = { left: 400, right: 1000, top: 100, bottom: 400, width: 600, height: 300 };
        box.clientHeight = 300;
        box.scrollHeight = 620;
        box.scrollTop = 0;
        split.rect = () => ({ left: 400, right: 1000, top: 280 - box.scrollTop, bottom: 580 - box.scrollTop, width: 600, height: 300 });
        const A = frow('a.txt'), Bf = frow('b.txt'), C = frow('c.txt');
        const name = r => one(r, 'wb-frow__name');
        pointerClick(name(A), 1);
        eq([A.getAttribute('aria-selected'), document.activeElement === A, box.scrollTop, count('open-file')], ['true', true, 0, 0],
          'erster Klick: A gewählt, noch nicht gerollt');
        advance(0);
        eq(box.scrollTop, 180, 'gleich nach dem Klick: bis zur Teilung gerollt – unter dem Zeiger liegt jetzt eine andere Zeile');
        pointerClick(name(C), 2);
        eq([count('open-file'), last('open-file'), A.getAttribute('aria-selected'), C.getAttribute('aria-selected'), document.activeElement === A],
          [1, { type: 'open-file', path: P + '\\a.txt', line: 1 }, 'true', 'false', true],
          'zweiter Klick und Doppelklick an der neuen Stelle: A öffnet im Editor, C wird weder gewählt noch geöffnet');
        pointerClick(name(C), 1);
        eq([C.getAttribute('aria-selected'), document.activeElement === C, count('open-file')], ['true', true, 1], 'ein neuer Klick trifft seine Zeile');
        pointerClick(fsearch(), 1);
        pointerClick(name(Bf), 2);
        eq([count('open-file'), Bf.getAttribute('aria-selected'), document.activeElement === fsearch()], [1, 'false', true],
          'erster Druck im Suchfeld, zweiter auf einer Zeile: kein Doppelklick auf die Zeile');
        focusEvents = false;
        onlyAllowed();
        """);

    [Fact]   // untereinander landet der zweite Druck eines Doppelklicks auf eine .md-Zeile oft auf der
             // Vorschau; ihr Rahmen nimmt ihn nicht (data-pin hält ihn frei, central.css), der Doppelklick öffnet die zuerst geklickte Datei
    public void Doppelklick_auf_Markdown_oeffnet_die_Datei_trotz_Vorschau() => Check("""
        showFiles();
        git(1, [ch('notes.md', 'modified'), ch('b.txt', 'modified')]);
        const box = one(filesEl, 'wb-files');
        focusEvents = true;
        const A = frow('notes.md');
        pointerClick(one(A, 'wb-frow__name'), 1);
        eq([A.getAttribute('aria-selected'), box.dataset.pin], ['true', 'hold'], 'erster Klick: gewählt, Rahmen der Vorschau nehmen den nächsten Druck nicht');
        pointerClick(prevEl(), 2);
        eq([count('open-file'), last('open-file'), document.activeElement === A], [1, { type: 'open-file', path: P + '\\notes.md', line: 1 }, true],
          'zweiter Druck auf der Vorschau: die zuerst geklickte Datei öffnet im Editor');
        eq(box.dataset.pin, undefined, 'nach dem Doppelklick frei');
        focusEvents = false;
        onlyAllowed();
        """);

    [Fact]   // Protokoll über bridge.log; Bereiche und reine Regeln in eigenen Modulen
    public void Protokoll_gedrosselt_und_Module_getrennt()
    {
        var page = File.ReadAllText(Path.Combine(JsModule.Root, "central-page.js"));
        Assert.Contains("bridge.log(level, text)", page, StringComparison.Ordinal);
        Assert.DoesNotContain("log: (level, text) => send('log'", page, StringComparison.Ordinal);
        foreach (var name in new[] { "central-files-format.js", "central-areas.js" })
            Assert.True(File.Exists(Path.Combine(JsModule.Root, name)), $"{name} fehlt");
        var files = File.ReadAllText(Path.Combine(JsModule.Root, "central-files.js"));
        Assert.Contains("from './central-files-format.js'", files, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"export function (filesTarget|filesListView|previewPlan)\b", files);
        Assert.DoesNotMatch(@"function (setArea|stepArea|drawTabs)\b", page);
    }

    [Fact]   // gelöschte und fehlende Datei ohne „Im Editor öffnen“, Hinweiszeile ohne Knöpfe
    public void Geloeschte_und_fehlende_Datei_ohne_Im_Editor_oeffnen() => Check("""
        showFiles();
        git(1, [ch('alt.md', 'deleted'), ch('notes.txt', 'modified')]);
        const art = () => walk(prevEl(), n => n.className === 'preview' && !n.hidden)[0];
        const btn = (where, word) => walk(art(), n => n.tagName === 'BUTTON' && n.parentNode.className === where && n.textContent.includes(word))[0];
        frow('alt.md').fire('click', { detail: 1 });
        eq([btn('preview__head', 'Im Editor öffnen').hidden, btn('preview__head', 'Im Explorer zeigen').hidden], [true, false],
          'gelöscht: kein „Im Editor öffnen“ (6.5, wie canOpen), „Im Explorer zeigen“ bleibt');
        frow('notes.txt').fire('click', { detail: 1 });
        const tab = last('preview-open').tab;
        eq(btn('preview__head', 'Im Editor öffnen').hidden, false, 'vorhandene Datei: der Knopf ist da');
        host('preview', { tab, path: P + '\\notes.txt', state: 'missing' });
        eq([btn('preview__head', 'Im Editor öffnen').hidden, btn('preview__note', 'Im Editor öffnen').hidden, btn('preview__note', 'Im Explorer zeigen').hidden],
          [true, true, true], 'fehlt: weder im Kopf noch in der Hinweiszeile; die Hinweiszeile trägt keine Knöpfe (N7)');
        host('preview', { tab, path: P + '\\notes.txt', relPath: 'notes.txt', state: 'ok', text: 'a', binary: false, truncated: false, totalBytes: 1, firstLine: 1 });
        eq(btn('preview__head', 'Im Editor öffnen').hidden, false, 'wieder da: der Knopf auch');
        onlyAllowed();
        """);

    // Die Optionen look.notes, look.changes.symbols und look.changes.iconClass entfallen, weil ihr
    // Wert Standard geworden ist – die Vorschau der Zentrale zeigt dieselben Symbole wie vorher.
    [Fact]
    public void Vorschau_der_Zentrale_zeigt_dieselben_Symbole_ohne_die_entfallenen_Optionen() => Check("""
        showFiles();
        git(1, [ch('src\\c.cs', 'modified'), ch('notes.txt', 'modified')]);
        frow('src\\c.cs').fire('click', { detail: 1 });
        host('git-diff', { path: P + '\\src\\c.cs', lines: [{ op: '@', text: '@@ -1,2 +1,3 @@' }, { op: '+', text: '+neu' }], added: 1, removed: 0, error: null });
        const sym = () => walk(prevEl(), n => n.className === 'change-block__symbol wb-icon')[0];
        eq(sym().textContent, GIT_GLYPHS.modified.icon, 'Art „geändert“: dasselbe Zeichen wie bisher (E70F)');
        frow('notes.txt').fire('click', { detail: 1 });
        const tab = last('preview-open').tab;
        const note = () => walk(prevEl(), n => n.className === 'preview__note-symbol wb-icon')[0];
        host('preview', { tab, path: P + '\\notes.txt', state: 'missing' });
        eq(note().textContent, FILES_ICONS.warn, 'warn wie FILES_ICONS');
        host('preview', { tab, path: P + '\\notes.txt', state: 'error', reason: 'x' });
        eq(note().textContent, FILES_ICONS.error, 'error wie FILES_ICONS');
        host('preview', { tab, path: P + '\\notes.txt', state: 'ok', text: '', binary: true, truncated: false, totalBytes: 1, firstLine: 1 });
        eq(note().textContent, FILES_ICONS.info, 'info wie FILES_ICONS');
        onlyAllowed();
        """);

    // central-files.js wird als ES-Modul geladen, das an createPreviewPane übergebene Objekt ist daher nicht
    // abfangbar. Geprüft wird nur das Muster eines Objektschlüssels (nach „{“ oder „,“, ohne Kommentare), nicht ein Teilstring.
    [Fact]
    public void Zentrale_uebergibt_keine_entfallenen_Optionen_an_die_Vorschau()
    {
        var code = File.ReadAllText(Path.Combine(JsModule.Root, "central-files.js"));
        code = System.Text.RegularExpressions.Regex.Replace(code, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        code = System.Text.RegularExpressions.Regex.Replace(code, @"(?m)(^|\s)//.*$", "");
        Assert.DoesNotMatch(@"[{,]\s*(notes|symbols)\s*:", code);
        var changes = System.Text.RegularExpressions.Regex.Match(code, @"\bchanges\s*:\s*\{([^}]*)\}");
        Assert.True(changes.Success, "look.changes fehlt");
        Assert.DoesNotMatch(@"(^|[{,])\s*(iconClass|symbols)\s*:", changes.Groups[1].Value);
        Assert.Matches(@"(^|[{,])\s*editIcon\s*:\s*FILES_ICONS\.edit", changes.Groups[1].Value);
    }

    [Fact]   // leere Liste mit Satz, Fehler in der Liste, Karte ohne „Wähle links …“
    public void Leere_Liste_mit_Satz_und_passender_Karte() => Check("""
        showFiles();
        const cardText = () => text(card(), 'wb-prev__text');
        const noteEl = () => one(filesEl, 'wb-flist-empty');
        const pick = 'Wähle in der Liste eine Datei, um sie hier zu lesen. Eingabe öffnet sie im Editor.'; // Ruling R7-3 (Fix-Runde 2)
        const searchText = 'Suche oben nach einer Datei, um sie hier zu lesen.';
        eq([fnote(), cardText()], ['Lade …', pick], 'beim Laden: wie bisher');
        git(1, []);
        eq([fnote(), cardText(), noteEl().getAttribute('aria-hidden')], ['Keine nicht committeten Dateien.', searchText, null],
          'nichts zu wählen: die Karte sagt, wo es weitergeht; der Satz der Liste ist hier der einzige (nicht verborgen)');
        const s = type('Zzz');
        host('search-results', { id: s.id, names: [], content: [], done: true, truncated: false, scanned: 9, error: null });
        eq([fnote(), noteEl().getAttribute('aria-hidden'), noteEl().className, one(noteEl(), 'wb-icon').hidden, cardText()],
          ['Keine Treffer für „Zzz“.', 'true', 'wb-flist-empty', true, searchText],
          'keine Treffer: derselbe Satz wie die Statuszeile auch in der Liste, für Bildschirmleser verborgen');
        const t = type('Rahmen');
        host('search-results', { id: t.id, names: [], content: [], done: true, truncated: false, scanned: 9, error: 'Suche abgebrochen: Der Ordner ist nicht lesbar.' });
        eq([fnote(), noteEl().className, one(noteEl(), 'wb-icon').hidden, text(noteEl(), 'wb-icon'), noteEl().getAttribute('aria-hidden'), cardText()],
          ['Suche abgebrochen: Der Ordner ist nicht lesbar.', 'wb-flist-empty wb-flist-empty--error', false, '\uEA39', 'true', searchText],
          'Fehler in der Liste mit Symbol, in --wb-error (Klasse), verborgen (die Statuszeile meldet ihn)');
        const u = type('Kopf');
        host('search-results', { id: u.id, names: [nameHit('kopf.txt')], content: [], done: true, truncated: false, scanned: 9, error: null });
        eq([fnote(), cardText()], [null, pick], 'mit Treffern: kein Satz, die Karte wie bisher');
        onlyAllowed();
        """);

    [Fact]   // neu angelegte Gruppe (ready, git version 0) nimmt Auswahl und Fokus nicht weg
    public void Auswahl_und_Fokus_bleiben_beim_Laden_nach_ready_und_Version_0() => Check("""
        showFiles();
        git(1, [ch('notes.txt', 'modified'), ch('zeta.txt', 'modified')]);
        const row0 = frow('zeta.txt');
        row0.fire('click', { detail: 1 });
        row0.focus();
        eq([frow('zeta.txt').getAttribute('aria-selected'), document.activeElement === frow('zeta.txt')], ['true', true], 'Ausgang: gewählt, Fokus auf der Zeile');
        host('central-files', { state: 'ready' });
        host('git', { snapshot: { state: 'no-repo', version: 0, changed: [], changedTotal: 0 } });
        eq(fnote(), 'Lade …', 'Gruppe neu angelegt: lädt');
        git(1, [ch('notes.txt', 'modified'), ch('zeta.txt', 'modified')]);
        eq([frow('zeta.txt').getAttribute('aria-selected'), document.activeElement === frow('zeta.txt')], ['true', true],
          'mit Version 1: Auswahl und Fokus unverändert (nicht ins Suchfeld)');
        eq(document.activeElement === fsearch(), false, 'Fokus nicht im Suchfeld');
        onlyAllowed();
        """);

    private static void CheckStandalone(string body) =>
        JsModule.Load("central-files.js").Check(AgentWindowDom.FakeDom + Standalone + body);

    private const string Standalone = """
        const sent = [];
        const root = document.createElement('main'); root.setAttribute('tabindex', '-1'); document.body.append(root);
        const files = createCentralFiles(root, { send: (type, f) => sent.push({ type, ...f }) });
        const FOLDER = { kind: 'folder', folder: 'C:\\Alpha', folderKey: 'c:\\alpha', name: 'Alpha', branch: null, exists: true, hidden: false, open: false };
        const upd = (target, f = {}) => files.update({ shown: true, target, hostFolder: target.folderKey ?? null, hostKey: 'k', ...f });
        const allOf = (n, f, out = []) => { if (f(n)) out.push(n); for (const c of n.children) allOf(c, f, out); return out; };
        const nodeOfClass = c => allOf(root, n => n.className === c)[0];
        const prevEl = () => allOf(root, n => n.getAttribute && n.getAttribute('id') === 'central-files-preview')[0];
        const layerEl = () => nodeOfClass('preview-layer wb-prev__layer');
        const cardEl = () => nodeOfClass('wb-prev__state');
        """;

    [Fact]   // Datei-Link in der Markdown-Vorschau – der Fokus bleibt in der Vorschau
    public void Fokus_nach_einem_Datei_Link_nie_auf_body() => CheckStandalone("""
        upd(FOLDER);
        files.filesState({ state: 'ready' });
        files.openLinked({ path: 'C:\\Alpha\\a.md' });
        eq(sent.filter(m => m.type === 'preview-open').length, 1, 'Reiter z1 offen');
        const frame = layerEl().children[0];
        frame.setAttribute('tabindex', '0');
        frame.focus();
        eq(prevEl().contains(document.activeElement), true, 'Ausgang: Fokus im Rahmen der Vorschau');
        files.openLinked({ path: 'C:\\Alpha\\b.md' });
        eq(sent.filter(m => m.type === 'preview-open').length, 2, 'neuer Reiter');
        eq([document.activeElement === document.body, prevEl().contains(document.activeElement)], [false, true], 'Link zu einer Datei: Fokus in der Vorschau');
        files.openLinked({ path: 'C:\\Alpha\\c.exe' });
        eq([cardEl().hidden, document.activeElement === cardEl()], [false, true], 'Link zu einer Programmdatei: Fokus auf der Karte');
        """);

    [Fact]   // der Knopf bei fehlendem Ordner
    public void Projekt_ausblenden_bei_fehlendem_Ordner_mit_Sperre() => CheckStandalone("""
        const hides = [];
        const box = document.createElement('main'); document.body.append(box);
        const area = createCentralFiles(box, { send: () => {}, onHide: cwd => hides.push(cwd) });
        const show = f => area.update({ shown: true, target: { ...FOLDER, exists: false, ...f }, hostFolder: 'c:\\alpha', hostKey: 'k' });
        const button = () => { const b = allOf(box, n => n.tagName === 'BUTTON' && n.textContent === 'Projekt ausblenden')[0];
          b.fire('click', { detail: 1 }); return [b.hidden === true, b.getAttribute('aria-disabled'), b.getAttribute('title'), b.getAttribute('aria-description'), hides.length]; };
        const REASON = 'Dort ist noch eine Sitzung offen.';
        show({ open: true });
        eq(button(), [false, 'true', REASON, REASON, 0], 'offene Sitzung: gesperrt mit Grund, ohne Wirkung');
        show({});
        eq([button(), hides], [[false, null, null, null, 1], ['C:\\Alpha']], 'frei: blendet aus, kein Grund mehr am Knopf');
        show({ hidden: true });
        eq(button()[0], true, 'schon ausgeblendet: kein Knopf');
        """);

    [Fact]   // „Projekt ausblenden“ – der Fokus bleibt im Bereich
    public void Fokus_nach_Projekt_ausblenden_nie_auf_body() => CheckStandalone("""
        upd({ ...FOLDER, exists: false });
        const hideBtn = allOf(root, n => n.tagName === 'BUTTON' && n.textContent === 'Projekt ausblenden')[0];
        eq(!!hideBtn && !hideBtn.hidden, true, 'Karte „Ordner nicht gefunden“ mit dem Knopf');
        hideBtn.focus();
        upd({ kind: 'none' });
        eq([document.activeElement === document.body, document.activeElement === root], [false, true], 'Karte weg: Fokus auf dem Bereich');
        """);

    [Fact]   // Reine Regeln
    public void Reine_Regeln_des_Bereichs() => Check("""
        const projectsList = [{ key: PK, cwd: P, name: 'Alpha', branch: 'main', exists: true, hidden: true, open: false },
          { key: 'p:x:\\weg', cwd: 'X:\\weg', name: 'weg', branch: null, exists: false, hidden: false, open: true }];
        const sessions = [row(G(1), { cwd: P }), row(G(2), { cwd: null })];
        eq(filesTarget('all', { sessions, projects: projectsList }), { kind: 'none' }, 'Alle Projekte');
        eq(filesTarget('side', { sessions, projects: projectsList }), { kind: 'none' }, 'Nebeneinander');
        eq(filesTarget(PK, { sessions, projects: projectsList }), { kind: 'folder', folder: P, folderKey: 'c:\\projekte\\alpha', name: 'Alpha', branch: 'main',
          exists: true, hidden: true, open: false }, 'Projekt, auch ein ausgeblendetes');
        const inside = filesTarget('s:' + G(1), { sessions, projects: projectsList });
        eq([inside.folderKey, inside.hidden, inside.open], ['c:\\projekte\\alpha', true, false], 'Sitzung mit Ordner');
        eq(filesTarget('s:' + G(2), { sessions, projects: projectsList }), { kind: 'unknown' }, 'Sitzung ohne Ordner');
        eq(filesTarget('s:' + G(9), { sessions, projects: projectsList, remembered: { key: 's:' + G(9), row: row(G(9), { cwd: P }) } }).kind, 'folder',
          'fehlende Zeile: der gemerkte Stand gilt');
        const gone = filesTarget('p:x:\\weg', { sessions, projects: projectsList });
        eq([gone.exists, gone.hidden, gone.open], [false, false, true], 'Ordner fehlt');
        eq([filesTabState('sessions', { kind: 'none' }), filesTabState('sessions', { kind: 'unknown' }), filesTabState('files', { kind: 'none' }),
            filesTabState('sessions', { kind: 'folder' })],
          [{ disabled: true, reason: 'Projekt links wählen' }, { disabled: true, reason: 'Ordner unbekannt' }, { disabled: false, reason: null },
            { disabled: false, reason: null }], 'Reiter gesperrt nur außerhalb des Bereichs');
        const plan = (path, f = {}, ctx = {}) => previewPlan({ path, group: 'git', line: 1, ...f }, ctx);
        eq(plan('C:\\a\\x.cs', {}, { gitKind: 'modified' }), { kind: 'tab', request: { path: 'C:\\a\\x.cs', kind: 'program', view: 'changes', diffSource: 'head' } },
          'Programmdatei geändert: Änderungen gegen HEAD');
        eq([plan('C:\\a\\x.cs', {}, { gitKind: 'untracked' }), plan('C:\\a\\x.cs', {}, {})], [{ kind: 'program' }, { kind: 'program' }], 'sonst Karte');
        eq(plan('C:\\a\\x.md', { group: 'content', line: 7 }, { query: 'Rahmen' }), { kind: 'tab', request: { path: 'C:\\a\\x.md', view: 'preview',
          diffSource: 'head', query: 'Rahmen' } }, 'Doku aus einem Inhaltstreffer: Suche vorbelegt');
        eq([plan('C:\\a\\x.txt', { group: 'hit', line: 7 }, { query: 'Rahmen' }).request.line, plan('C:\\a\\x.txt', { group: 'hit', line: 7 },
          { query: 'Rahmen' }).request.highlight], [7, 'Rahmen'], 'Text aus einem Treffer: Zeile markiert, Suchtext passiv (UX W2)');
        eq(plan('C:\\a\\x.txt', { group: 'names' }, { query: 'Rahmen' }).request.highlight, undefined, 'Namenstreffer: keine Markierung');
        // Code K-4: Datei-Links aus der Markdown-Vorschau folgen derselben Regel.
        eq([linkPlan({ path: 'C:\\a\\src\\a.cs' }, {}), linkPlan({ path: 'C:\\a\\src\\a.cs' }, { gitKind: 'modified' }).request.view,
            linkPlan({ path: 'C:\\a\\b.md', anchor: 'start' }, {}).request.anchor, linkPlan({ path: '' }, {})],
          [{ kind: 'program' }, 'changes', 'start', null], 'Link: unveränderte Programmdatei → Karte, geänderte → Änderungen, Doku mit Sprungmarke');
        // UX K9: Gruppenkopf vor der ersten Zeile, Rest hinter der letzten.
        const grp = { name: 'Nicht committet', count: 12, rest: 3 };
        eq([groupedLabel({ label: 'a.md' }, { group: grp, first: true }), groupedLabel({ label: 'z.md' }, { group: grp, last: true }),
            groupedLabel({ label: 'm.md' }, { group: grp }), groupedLabel({ label: 'x' }, { group: { name: 'Im Inhalt', count: 1, rest: 0 }, first: true, last: true })],
          ['Nicht committet, 12: a.md', 'z.md, und 3 weitere nicht gezeigt', 'm.md', 'Im Inhalt, 1: x'], 'Namen in der Gruppe');
        // Ruling R8-3: Bereiche und F6-Regionen (central-areas.js), rein.
        eq([stepArea('sessions', 1, () => true), stepArea('sessions', 1, n => n !== 'files'), stepArea('files', -1, () => true), stepArea('files', 1, () => true),
            stepArea('tasks', 1, () => true), stepArea('sessions', -1, () => true), stepArea('sessions', 1, n => n === 'sessions')],
          ['files', 'artifacts', 'sessions', 'artifacts', 'stats', 'stats', null],
          'nächster bzw. voriger freier Bereich, gesperrte übersprungen (fünf Bereiche seit Zentrale 7d)');
        eq([regionOrder('files', true), regionOrder('files', false), regionOrder('sessions', true)],
          [['search', 'list', 'files-search', 'files-tree', 'files-preview'], ['search', 'list', 'detail'], ['search', 'list', 'detail']], 'Regionen je Bereich');
        eq([nextRegion(['a', 'b', 'c'], 'c', 1), nextRegion(['a', 'b', 'c'], null, 1), nextRegion(['a', 'b', 'c'], null, -1), nextRegion(['a', 'b', 'c'], 'a', -1)],
          ['a', 'a', 'c', 'c'], 'F6 weiter, aus einer unbekannten Region vorwärts die erste, rückwärts die letzte');
        eq(plan('C:\\a\\neu\\', { folder: true }), { kind: 'folder' }, 'Ordner');
        eq(filesStatus({ query: 'x', search: { query: 'x', names: [], content: [], done: false, truncated: false, scanned: 2, error: null }, paused: true }).text,
          'Suche … 2 Dateien durchsucht (pausiert, solange die Zentrale nicht aktiv ist)', 'pausiert');
        eq([fileTypeIcon('a.md'), fileTypeIcon('a.json'), fileTypeIcon('Makefile'), fileTypeIcon('a.cs'), fileTypeIcon('neu\\')],
          ['\uE8A5', '\uE7C3', '\uE7C3', '\uE943', '\uE8B7'], 'Art-Symbole (4.7)');
        eq(['modified', 'added', 'untracked', 'deleted', 'renamed', 'copied', 'typechange', 'conflict', 'neu'].map(k => gitGlyph(k).icon),
          ['\uE70F', '\uE710', '\uE9CE', '\uE74D', '\uE8AC', '\uE8C8', '\uE8AB', '\uE7BA', '\uE70F'], 'git-Glyphen (4.7)');
        """);

    // Gründe, Gruppen, Zeilennamen, Pausentext und Karten mit ?lang=en; Sätze aus files, search, agentDetail,
    // preview, centralList und centralDetail sind dort schon da und werden nur importiert.
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    [Fact]
    public void Dateien_englisch() => JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"),
        "central-files-format.js", "texts/files.js", "texts/agent-detail.js", "texts/central-list.js", "texts/central-detail.js", "texts/preview.js",
        "texts/central-files.js").Check("""
        const German = /[äöüÄÖÜß„“]|\b(Datei|Dateien|Ordner|Suche|Treffer|Zeile|Projekt|Sitzung|nicht|und|weitere)\b/;
        eq([filesTabState('sessions', { kind: 'none' }).reason, filesTabState('sessions', { kind: 'unknown' }).reason],
          ['Choose a project on the left', 'Folder unknown'], 'Gründe des gesperrten Reiters');
        eq(FILES_PAUSED, ' (paused while the Hub is not active)', 'Pausentext');
        eq(Object.values(FILES_TEXTS).concat(Object.values(FILES_TAB_REASONS), [FILES_PAUSED]).filter(t => German.test(t)), [], 'kein deutsches Wort in den Texten');
        eq([FILES_TEXTS.noneTitle, FILES_TEXTS.missingTitle, FILES_TEXTS.clear, FILES_TEXTS.loading, FILES_TEXTS.program, FILES_TEXTS.preview],
          ['Files belong to a project', 'Folder not found', 'Clear search', 'Loading…', 'Program file', 'Preview'], 'Karten und Leertexte');
        // Ein Satz an einer Stelle: dieselben Werte wie in den Modulen der Vorlagen
        eq([FILES_TEXTS.edit === agentDetailTexts.openInEditor, FILES_TEXTS.reveal === agentDetailTexts.workfiles.revealInExplorer,
            FILES_TEXTS.searchName === filesTexts.mode.folderLabel, FILES_TEXTS.noChanges === filesTexts.git.empty,
            FILES_TEXTS.loading === agentDetailTexts.view.loading, FILES_TEXTS.unknownTitle === centralListTexts.list.unknownFolder,
            FILES_TEXTS.missingTitle === centralListTexts.list.folderMissing, FILES_TEXTS.clear === centralListTexts.list.clearSearch,
            FILES_TEXTS.hide === centralDetailTexts.actions.hide, FILES_TEXTS.preview === previewTexts.pane.previewText,
            FILES_TAB_REASONS.unknown === centralListTexts.list.unknownFolder],
          [true, true, true, true, true, true, true, true, true, true, true], 'Sätze aus E2 und Task 6/7 importiert');
        const P = 'C:\\P';
        const ch = (rel, kind, f = {}) => ({ path: P + '\\' + rel, relPath: rel, kind, staged: false, unstaged: true, agents: [], ...f });
        const gitView = filesListView({ git: { state: 'ok', version: 1, branch: 'main', changed: [ch('docs\\a.md', 'added'), ch('src\\b.cs', 'modified', { staged: true, unstaged: false })],
          changedTotal: 4 } });
        const grp = gitView.groups[0];
        eq(centralFilesTexts.changedChip({ n: 4 }), '4 uncommitted', 'Chip im Kopf');
        eq([grp.name, grp.title, grp.rest, grp.rows.map(r => r.label)],
          ['Uncommitted', 'Uncommitted (4)', 2, ['a.md, in docs, new in index', 'b.cs, in src, changed, staged']], 'Gruppe ohne Suchtext');
        eq([groupedLabel(grp.rows[0], { group: grp, first: true }), groupedLabel(grp.rows[1], { group: grp, last: true })],
          ['Uncommitted, 4: a.md, in docs, new in index', 'b.cs, in src, changed, staged, and 2 more not shown'], 'Gruppenkopf und Rest');
        const search = { query: 'rahmen', names: [{ path: P + '\\docs\\rahmen.md', relPath: 'docs\\rahmen.md', nameRank: 1, hitCount: 0, hits: [] }],
          content: [{ path: P + '\\x.cs', relPath: 'x.cs', nameRank: 0, hitCount: 3, hits: [{ line: 7, snippet: ' the rahmen ', matchStart: 5, matchLength: 6 }] },
            { path: P + '\\y.cs', relPath: 'y.cs', nameRank: 0, hitCount: 25, hits: [] }], done: true, truncated: false, scanned: 5, error: null };
        const found = filesListView({ query: 'rahmen', search });
        eq(found.groups.map(g => g.title), ['File names (1)', 'In contents (2)'], 'Gruppen der Suche');
        eq([found.groups[0].rows[0].label, found.groups[1].rows[0].label, found.groups[1].rows[1].label, found.groups[1].rows[0].hits[0].label],
          ['rahmen.md, in docs', 'x.cs, 3 matches', 'y.cs, over 20 matches', 'Line 7: the rahmen'], 'Zeilen der Suche');
        eq(filesStatus({ query: 'rahmen', search: { ...search, done: false, scanned: 2 }, paused: true }).text,
          'Searching… 2 files searched (paused while the Hub is not active)', 'Statuszeile pausiert');
        eq(filesListView({ query: 'zzz', search: { ...search, names: [], content: [] } }).note, 'No matches for "zzz".', 'keine Treffer');
        """);
}
