// CentralTasksTests.cs – Tests des Bereichs „Aufgaben“ der Zentrale im Schein-DOM
// Stand: 2026-12-13
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralTasksTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js", "central-areas.js",
            "central-tasks.js", "texts/task-rules.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + body);

    /// <summary>Projekte Alpha und Beta, eine Sitzung ohne Ordner, Aufgaben wie vom Host.</summary>
    internal const string Rig = """
        const P = 'C:\\Projekte\\Alpha', PK = 'p:c:\\projekte\\alpha';
        const B = 'D:\\Beta', BK = 'p:d:\\beta';
        const tabS = byId('central-tab-sessions'), tabF = byId('central-tab-files'), tabT = byId('central-tab-tasks');
        const paneS = byId('central-panel-sessions'), paneT = byId('central-panel-tasks');
        const tcount = () => tabT.children.find(n => n.className === 'wb-count');
        const tdot = () => tabT.children.find(n => n.className === 'wb-dot');
        const ttree = byId('central-tasks-tree');
        const trows = () => walk(ttree, n => n.getAttribute('role') === 'treeitem');
        const trow = key => trows().find(n => n.dataset.key === key) ?? null;
        const keys = () => trows().map(r => r.dataset.key);
        const tsearch = byId('central-tasks-search');
        const tfilter = byId('central-tasks-filter');
        const opt = v => tfilter.children.find(b => b.dataset.filter === v);
        const tdetail = byId('central-tasks-detail');
        const chipTexts = () => walk(byId('central-tasks-chips'), n => n.className.split(' ').includes('wb-chip__text')).map(n => n.textContent);
        const loc = (day, hm) => `2026-10-${day}T${hm}:00+02:00`;
        const task = (id, f = {}) => ({ id, name: 'Aufgabe ' + id, prompt: 'Tu etwas', folder: P, active: true, needsReview: false,
          claudeChangedAt: null, describe: 'täglich um 02:00', nextRuns: [], runs: [], toastOnDone: false, ...f });
        const run = (runId, st, f = {}) => ({ runId, state: st, scheduled: null, started: loc(21, '02:00'), ended: null, summary: '', costUsd: null,
          durationMs: null, catchUp: false, manual: false, seen: true, lastTool: null, detail: null, ...f });
        const tstate = (tasks, f = {}) => host('tasks-state', { runner: 'self', nextRun: null, tasks, warnings: [], cockpitFolder: '',
          suggestions: { models: [], efforts: [] }, ...f });
        const RUN = G(1);
        const projects = () => state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }),
          row(G(2), { cwd: B, title: 'In Beta' }),
          row(G(3), { cwd: null, title: 'Ohne Ordner' }),
        ], { folders: [folder(P), folder(B)] });
        const TASKS = () => [
          task('a0000001', { name: 'Nachtbuild und Tests', nextRuns: [loc(22, '02:00')],
            runs: [run('20261021-0200', 'done', { summary: 'Build ok', durationMs: 252000 })] }),
          task('a0000002', { name: 'Morgendlicher Bericht', prompt: 'Fasse zusammen, was gestern lief.', nextRuns: [loc(21, '17:00')] }),
          task('a0000003', { name: 'Links prüfen', folder: B, runs: [run('20261021-1205', 'running', { started: loc(21, '12:05'), lastTool: 'Bash' })] }),
          task('a0000004', { name: 'Abhängigkeiten prüfen', folder: B, active: false, needsReview: true, claudeChangedAt: loc(21, '11:05') }),
          task('a0000005', { name: 'Fremder Ordner', folder: 'E:\\Fremd', active: false }),
        ];
        const showTasks = () => {
          open();
          config();
          projects();
          tabT.fire('click', { detail: 1 });
        };
        if (typeof FakeElement.prototype.select !== 'function') FakeElement.prototype.select = function () {};

        """;

    [Fact]   // 4.1, 8: Reiter nach „Dateien“ und „Artefakte“, nie gesperrt; Strg+Tab, Pfeile, Pos1/Ende durch fünf Bereiche
    public void Reiter_nie_gesperrt_und_Strg_Tab_durch_fuenf_Bereiche() => Check("""
        open();
        config();
        projects();
        eq([tabT.getAttribute('aria-disabled'), tabT.getAttribute('aria-selected'), tabT.getAttribute('tabindex'), paneT.hidden],
          [null, 'false', '-1', true], 'Reiter „Aufgaben“ frei und nicht gewählt');
        byId('central-search').focus();
        docKey('Tab', 9, { ctrlKey: true });
        eq(last('central-area').area, 'artifacts', 'Strg+Tab: „Dateien“ gesperrt, weiter zu „Artefakte“ (seit 7c-1)');
        docKey('Tab', 9, { ctrlKey: true });
        eq([last('central-area'), paneT.hidden, paneS.hidden, tabT.getAttribute('aria-selected'), tabT.getAttribute('tabindex')],
          [{ type: 'central-area', area: 'tasks' }, false, true, 'true', '0'], 'dann „Aufgaben“');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq([tabT.getAttribute('aria-disabled'), paneT.hidden], [null, false], 'auch mit einer Sitzung ohne Ordner nie gesperrt, bleibt gezeigt');
        docKey('Tab', 9, { ctrlKey: true });
        eq(last('central-area').area, 'stats', 'dann „Statistik“ (seit 7d)');
        docKey('Tab', 9, { ctrlKey: true });
        eq(last('central-area').area, 'sessions', 'rundum, „Dateien“ ohne Ordner übersprungen');
        rowEl(PK).fire('click', { detail: 1 });
        const seen = [];
        for (let i = 0; i < 5; i++) { docKey('Tab', 9, { ctrlKey: true }); seen.push(last('central-area').area); }
        eq(seen, ['files', 'artifacts', 'tasks', 'stats', 'sessions'], 'mit Projekt: fünf Bereiche rundum');
        docKey('Tab', 9, { ctrlKey: true, shiftKey: true });
        docKey('Tab', 9, { ctrlKey: true, shiftKey: true });
        eq(last('central-area').area, 'tasks', 'Strg+Umschalt+Tab rückwärts');
        tabT.focus();
        press(tabT, 'ArrowRight');
        const tabX = byId('central-tab-stats');
        eq([last('central-area').area, document.activeElement === tabX], ['stats', true], '→ in der Reiterleiste zu „Statistik“');
        press(tabX, 'ArrowRight');
        eq([last('central-area').area, document.activeElement === tabS], ['sessions', true], '→ rundum');
        press(tabS, 'End');
        eq([last('central-area').area, document.activeElement === tabX], ['stats', true], 'Ende: letzter Bereich');
        onlyAllowed();
        """);

    [Fact]   // 8: F6 Suchfeld der Kopfzeile → Liste des Bands → Suchfeld „Aufgaben“ → Liste der Aufgaben → Detail; Strg+F ohne eigene Belegung
    public void F6_Folge_im_Bereich_Aufgaben() => Check("""
        showTasks();
        tstate(TASKS());
        byId('central-search').focus();
        const where = () => {
          const a = document.activeElement;
          if (a === byId('central-search')) return 'kopf';
          if (listEl.contains(a)) return 'liste';
          if (a === tsearch) return 'suche';
          if (ttree.contains(a)) return 'aufgaben';
          if (a === tdetail || tdetail.contains(a)) return 'detail';
          return a.id || a.tagName;
        };
        const seen = [];
        for (let i = 0; i < 5; i++) { docKey('F6', 117); seen.push(where()); }
        eq(seen, ['liste', 'suche', 'aufgaben', 'detail', 'kopf'], 'F6 durch die fünf Regionen');
        opt('active').focus();
        docKey('F6', 117);
        eq(where(), 'aufgaben', 'F6 aus der Werkzeugleiste: in die Liste der Aufgaben (Review K-3)');
        byId('central-tasks-new').focus();
        docKey('F6', 117);
        eq(where(), 'aufgaben', 'F6 aus dem Kopf des Bereichs: in die Liste der Aufgaben');
        opt('active').focus();
        docKey('F6', 117, { shiftKey: true });
        eq(where(), 'liste', 'Umschalt+F6 aus der Werkzeugleiste: Liste des Bands');
        byId('central-search').focus();
        docKey('F6', 117, { shiftKey: true });
        eq(where(), 'detail', 'Umschalt+F6 rückwärts');
        eq(regionOrder('tasks', false), ['search', 'list', 'tasks-search', 'tasks-tree', 'tasks-detail'], 'Regionen des Bereichs (rein)');
        trow('t:a0000004').focus();
        press(trow('t:a0000004'), 'F6', { keyCode: 117 });
        eq(where(), 'detail', 'F6 aus der Liste der Aufgaben: der Bereich lässt die Taste der Seite (passKey)');
        trow('t:a0000004').focus();
        press(trow('t:a0000004'), 'f', { keyCode: 70, ctrlKey: true });
        eq(where(), 'kopf', 'Strg+F: Suchfeld der Kopfzeile, keine eigene Belegung');
        onlyAllowed();
        """);

    [Fact]   // 5, F3 a: Klick wählt nur, Eingabe legt den Fokus ins Suchfeld „Aufgaben“, Strg+Klick wie überall
    public void Klick_und_Eingabe_auf_laufende_Sitzung_im_Bereich_Aufgaben() => Check("""
        showTasks();
        tstate(TASKS());
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([last('central-select'), count('central-front'), count('central-side-front')], [{ type: 'central-select', scope: 'session', key: RUN }, 0, 0],
          'Klick: wählt nur, kein Cockpit nach vorn');
        eq([chipTexts(), keys()], [['Alpha', P, 'Ordner der Sitzung „Läuft in Alpha“'], ['t:a0000002', 't:a0000001']],
          'Umfang = Ordner der Sitzung, Chips nach 4.2');
        press(rowEl('s:' + RUN), 'Enter');
        eq([count('central-front'), document.activeElement === tsearch], [0, true], 'Eingabe: Fokus ins Suchfeld „Aufgaben“');
        rowEl('s:' + RUN).fire('click', { detail: 1, ctrlKey: true });
        eq([last('central-side-toggle'), paneT.hidden], [{ type: 'central-side-toggle', sessionId: RUN, raise: true }, false],
          'Strg+Klick wirkt wie in jedem Bereich; der Bereich bleibt „Aufgaben“');
        onlyAllowed();
        """);

    [Fact]   // central-frame-bounds misst das gezeigte Panel – auch das Panel „Aufgaben“
    public void Rahmenflaeche_mit_dem_Panel_Aufgaben() => Check("""
        pane.rect = { left: 389, top: 118, right: 1000, bottom: 900, width: 611, height: 782 };
        paneTasks.rect = { left: 389, top: 118, right: 1898, bottom: 1040, width: 1509, height: 922 };
        open();
        nextFrame();
        eq(last('central-frame-bounds').width, 611, 'Bereich „Sitzungen“');
        config();
        projects();
        tabT.fire('click', { detail: 1 });
        nextFrame();
        eq(last('central-frame-bounds'), { type: 'central-frame-bounds', x: 389, y: 118, width: 1509, height: 922 }, 'gezeigt ist das Panel „Aufgaben“');
        onlyAllowed();
        """);

    [Fact]   // Liste ohne Neubau, Projekt in der Zeile unter „Alle Projekte“, flach mit Ebene, Stelle und Zahl
    public void Liste_ohne_Neubau_mit_Projekt_in_der_Zeile() => Check("""
        showTasks();
        tstate(TASKS());
        eq(keys(), ['t:a0000004', 't:a0000003', 'r:a0000003:20261021-1205', 't:a0000002', 't:a0000001', 't:a0000005'],
          'G4 a: zu prüfen, laufend (aufgeklappt), nach Termin, pausiert');
        const a1 = trow('t:a0000001');
        const proj = r => one(r, 'wb-trow__proj');
        eq([text(a1, 'wb-trow__name'), text(a1, 'wb-trow__desc'), text(a1, 'wb-trow__projname'), proj(a1).hidden, proj(a1).getAttribute('title'),
            text(trow('t:a0000005'), 'wb-trow__projname'), proj(trow('t:a0000005')).getAttribute('title'), text(a1, 'wb-trow__next')],
          ['Nachtbuild und Tests', 'täglich um 02:00', 'Alpha', false, P, 'Fremd', 'E:\\Fremd', 'morgen 02:00'],
          'Projekt in der Zeile: Name des Bands, sonst letzter Teil des Ordners; voller Pfad im Tooltip');
        eq([ttree.getAttribute('aria-label'), a1.getAttribute('aria-level'), a1.getAttribute('aria-posinset'), a1.getAttribute('aria-setsize'),
            a1.getAttribute('title')], ['Aufgaben und Läufe', '1', '4', '5', 'Nachtbuild und Tests'], 'flach: Ebene 1, Stelle 4 von 5');
        const r3 = trow('r:a0000003:20261021-1205');
        eq([r3.getAttribute('aria-level'), r3.getAttribute('aria-posinset'), r3.getAttribute('aria-setsize')], ['2', '1', '1'], 'Lauf: Ebene 2');
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [{ ...t.runs[0], summary: 'Build rot' }] } : t)));
        eq(trow('t:a0000001') === a1, true, 'neuer Stand: dieselbe Zeile, kein Neubau');
        rowEl(PK).fire('click', { detail: 1 });
        eq([keys(), proj(trow('t:a0000001')).hidden, trow('t:a0000001') === a1, a1.getAttribute('aria-posinset'), a1.getAttribute('aria-setsize')],
          [['t:a0000002', 't:a0000001'], true, true, '2', '2'], 'Projekt: nur seine Aufgaben, ohne Projekt in der Zeile, dieselbe Zeile');
        const review = trow('t:a0000004');
        eq(review, null, 'Aufgabe außerhalb des Umfangs fehlt');
        rowEl('all').fire('click', { detail: 1 });
        const r4 = trow('t:a0000004');
        eq([one(r4, 'wb-tmark--review').hidden, text(r4, 'wb-tmark--review'), one(r4, 'wb-tmark--claude').hidden, one(r4, 'wb-tmark--claude').getAttribute('title'),
            one(r4, 'wb-trow__icon').dataset.tone, text(r4, 'wb-trow__icon'), text(r4, 'wb-trow__next'), one(r4, 'wb-trow__next').dataset.muted],
          [false, '\uE7BAbitte prüfen', false, 'von Claude · 11:05', 'review', '\uE7BA', 'pausiert', 'true'],
          'Marken „bitte prüfen“ und „von Claude“, Warnsymbol, „pausiert“ leise');
        eq(r4.getAttribute('aria-label'), 'Abhängigkeiten prüfen, täglich um 02:00, pausiert, bitte prüfen, von Claude 11:05, Projekt Beta',
          'Name der Zeile nach 8');
        onlyAllowed();
        """);

    [Fact]   // 4.5, 8: zugeklappt mit letztem Lauf; Pfeil klappt nur; Laufzeilen; „läuft seit“ nur gezeigt und bei aktiver Zentrale
    public void Zugeklappt_mit_letztem_Lauf_und_laeuft_seit_nur_gezeigt_und_aktiv() => Check("""
        showTasks();
        tstate(TASKS());
        const a1 = trow('t:a0000001');
        const lastOf = r => one(r, 'wb-trow__last');
        eq([a1.getAttribute('aria-expanded'), lastOf(a1).hidden, lastOf(a1).className, text(lastOf(a1), 'wb-trow__lw'), text(lastOf(a1), 'wb-trow__lt'),
            text(lastOf(a1), 'wb-icon')], ['false', false, 'wb-trow__last wb-st--done', 'fertig', '02:00', '\uE930'], 'zugeklappt mit dem letzten Lauf');
        eq(a1.getAttribute('aria-label'), 'Nachtbuild und Tests, täglich um 02:00, nächster Lauf morgen 02:00, Projekt Alpha, letzter Lauf fertig 02:00',
          'Name mit dem letzten Lauf');
        one(a1, 'wb-trow__twisty').fire('click', { detail: 1 });
        eq([a1.getAttribute('aria-expanded'), lastOf(a1).hidden, a1.getAttribute('aria-selected'), count('task-detail')], ['true', true, 'false', 0],
          'Pfeil klappt nur, wählt nicht');
        const r1 = trow('r:a0000001:20261021-0200');
        eq([text(r1, 'wb-trow__when'), text(r1, 'wb-trow__state'), text(r1, 'wb-trow__sum'), text(r1, 'wb-trow__dur'), one(r1, 'wb-trow__note').hidden],
          ['02:00', 'fertig', 'Build ok', '4:12', true], 'Laufzeile: Zeit, Wort, Kurzfassung, Dauer');
        a1.fire('dblclick', { detail: 2 });
        eq(a1.getAttribute('aria-expanded'), 'false', 'Doppelklick klappt');
        const tw = one(a1, 'wb-trow__twisty');
        tw.fire('click', { detail: 1 });
        tw.fire('click', { detail: 2 });
        tw.fire('dblclick', { detail: 2 });
        eq(a1.getAttribute('aria-expanded'), 'false', 'Doppelklick auf den Pfeil: zwei Klicks klappen hin und zurück, das dblclick nicht noch einmal (Review K-4)');
        const a3 = trow('t:a0000003'), r3 = trow('r:a0000003:20261021-1205');
        const sym = one(r3, 'wb-trow__sym');
        eq([a3.getAttribute('aria-expanded'), text(r3, 'wb-trow__when'), text(r3, 'wb-trow__state'), text(r3, 'wb-trow__tool'), sym.className,
            one(sym, 'wb-icon').className, one(r3, 'wb-trow__state').className],
          ['true', '12:05', 'läuft seit 5:00', 'Bash', 'wb-trow__sym wb-st--running', 'wb-icon wb-icon--spin', 'wb-trow__state wb-st--running'],
          'laufend aufgeklappt; das Symbol dreht nur über .wb-st--running (O5)');
        advance(2000);
        eq(text(r3, 'wb-trow__state'), 'läuft seit 5:02', 'zählt je Sekunde');
        win.fire('blur');
        advance(3000);
        eq(text(r3, 'wb-trow__state'), 'läuft seit 5:02', 'Zentrale nicht aktiv: steht');
        win.fire('focus');
        eq(text(r3, 'wb-trow__state'), 'läuft seit 5:05', 'zurück: sofort aufgefrischt');
        one(a3, 'wb-trow__twisty').fire('click', { detail: 1 });
        eq([lastOf(a3).hidden, lastOf(a3).className, text(lastOf(a3), 'wb-trow__lw'), text(lastOf(a3), 'wb-trow__lt')],
          [false, 'wb-trow__last wb-st--running', 'läuft seit 5:05', ''], 'zugeklappt: der laufende Lauf zählt auch in der Zeile der Aufgabe');
        advance(1000);
        eq(text(lastOf(a3), 'wb-trow__lw'), 'läuft seit 5:06', 'zählt zugeklappt');
        tabS.fire('click', { detail: 1 });
        advance(5000);
        eq(text(lastOf(a3), 'wb-trow__lw'), 'läuft seit 5:06', 'Bereich versteckt: kein Zählen');
        tabT.fire('click', { detail: 1 });
        eq(text(lastOf(a3), 'wb-trow__lw'), 'läuft seit 5:11', 'wieder gezeigt: sofort aufgefrischt');
        onlyAllowed();
        """);

    [Fact]   // 4.5, 8: Filter als radiogroup (ein Tab-Halt, rollender tabindex, Pfeile), Zahlen im Umfang; Filter bleibt beim Wechsel
    public void Filter_als_radiogroup_mit_rollendem_tabindex() => Check("""
        showTasks();
        tstate(TASKS());
        const radios = () => tfilter.children.map(b => [b.dataset.filter, b.getAttribute('aria-checked'), b.getAttribute('tabindex'), b.getAttribute('aria-label'),
          text(b, 'wb-tarea__n')]);
        eq(radios(), [['all', 'true', '0', 'Alle, 5 Aufgaben', '5'], ['active', 'false', '-1', 'Aktiv, 3 Aufgaben', '3'],
          ['paused', 'false', '-1', 'Pausiert, 2 Aufgaben', '2'], ['review', 'false', '-1', 'Bitte prüfen, 1 Aufgabe', '1']],
          'Zahlen im Umfang (laufende zählen als aktiv)');
        eq(one(opt('review'), 'wb-tarea__warn').hidden, false, '„Bitte prüfen“ mit Warnsymbol bei mehr als 0');
        opt('paused').fire('click', { detail: 1 });
        eq([keys(), opt('paused').getAttribute('aria-checked'), opt('paused').getAttribute('tabindex'), opt('all').getAttribute('tabindex')],
          [['t:a0000004', 't:a0000005'], 'true', '0', '-1'], '„Pausiert“ zeigt auch die zu prüfende');
        opt('paused').focus();
        press(opt('paused'), 'ArrowRight');
        eq([document.activeElement === opt('review'), keys()], [true, ['t:a0000004']], '→ wählt das nächste Segment');
        press(opt('review'), 'Home');
        eq([opt('all').getAttribute('aria-checked'), document.activeElement === opt('all')], ['true', true], 'Pos1');
        press(opt('all'), 'End');
        eq(opt('review').getAttribute('aria-checked'), 'true', 'Ende');
        rowEl(PK).fire('click', { detail: 1 });
        eq([opt('review').getAttribute('aria-checked'), radios().map(r => r[4]), one(opt('review'), 'wb-tarea__warn').hidden],
          ['true', ['2', '2', '0', '0'], true], 'Filter bleibt beim Wechsel des Umfangs; Zahlen des neuen Umfangs');
        eq(tabT.getAttribute('aria-label'), 'Aufgaben, 2', 'die Zahl am Reiter folgt dem Umfang, nicht dem Filter');
        onlyAllowed();
        """);

    [Fact]   // 4.5, 8: Suche in Name und Auftrag, Treffer als mark; Esc leert bzw. geht in die Liste des Bands; ↓ in die Liste
    public void Suche_markiert_mit_mark_Esc_und_Pfeil() => Check("""
        showTasks();
        tstate(TASKS());
        tsearch.value = 'BERICHT';
        tsearch.fire('input');
        eq(keys(), ['t:a0000002'], 'sofort gefiltert');
        const name = one(trow('t:a0000002'), 'wb-trow__name');
        eq([name.textContent, walk(name, n => n.tagName === 'MARK').map(m => [m.className, m.textContent])],
          ['Morgendlicher Bericht', [['wb-match', 'Bericht']]], 'Treffer als mark');
        tsearch.value = 'gestern';
        tsearch.fire('input');
        eq([keys(), walk(trow('t:a0000002'), n => n.tagName === 'MARK').length, byId('central-tasks-search-clear').hidden], [['t:a0000002'], 0, false],
          'Treffer im Auftrag: ohne Markierung im Namen; „Suche leeren“ sichtbar');
        const hitMark = one(trow('t:a0000002'), 'wb-tmark--hit');
        eq([hitMark.hidden, hitMark.textContent, hitMark.parentNode.className, hitMark.parentNode.children[0] === hitMark,
            trow('t:a0000002').getAttribute('aria-label').endsWith(', Treffer im Auftrag')],
          [false, 'im Auftrag', 'wb-trow__l2', true, true], 'Marke „im Auftrag“ vorn in Zeile 2, Name endet darauf (UX K5)');
        tsearch.value = 'bericht';
        tsearch.fire('input');
        eq(one(trow('t:a0000002'), 'wb-tmark--hit').hidden, true, 'Treffer im Namen: keine Marke');
        tsearch.focus();
        press(tsearch, 'Escape');
        eq([tsearch.value, keys().length, byId('central-tasks-search-clear').hidden, document.activeElement === tsearch], ['', 6, true, true], 'Esc leert');
        press(tsearch, 'Escape');
        eq(listEl.contains(document.activeElement), true, 'leer: Esc in die Liste des Bands');
        tsearch.focus();
        press(tsearch, 'ArrowDown');
        eq(document.activeElement === trow('t:a0000004'), true, '↓ in die Liste der Aufgaben');
        tsearch.value = 'x';
        tsearch.fire('input');
        byId('central-tasks-search-clear').fire('click', { detail: 1 });
        eq([tsearch.value, document.activeElement === tsearch], ['', true], '„Suche leeren“');
        onlyAllowed();
        """);

    [Fact]   // 4.2: Unterordner-Zeile am Ende der Liste; „Alle Projekte zeigen“ wählt links „Alle Projekte“
    public void Unterordner_Zeile_waehlt_Alle_Projekte() => Check("""
        showTasks();
        tstate([...TASKS(), task('a0000006', { name: 'Buchhaltung', folder: P + '\\buchhaltung' })]);
        rowEl(PK).fire('click', { detail: 1 });
        const sub = byId('central-tasks-sub');
        eq([sub.hidden, byId('central-tasks-sub-text').textContent, trow('t:a0000006')], [false, '1 Aufgabe liegt in einem Unterordner dieses Ordners.', null],
          'nicht in der Liste, aber gezählt');
        sub.children.find(n => n.dataset.act === 'all-projects').fire('click', { detail: 1 });
        eq([last('central-select'), sub.hidden, trow('t:a0000006') !== null], [{ type: 'central-select', scope: 'all' }, true, true], 'wählt „Alle Projekte“');
        onlyAllowed();
        """);

    [Fact]   // 4.11: lädt, keine Aufgaben, keine im Projekt, Filter und Suche ohne Treffer, Sitzung ohne Ordner, nichts gewählt
    public void Leere_Zustaende_und_Laden() => Check("""
        showTasks();
        const loading = byId('central-tasks-loading');
        const neu = byId('central-tasks-new');
        eq([loading.hidden, walk(loading, n => n.className === 'wb-tarea__skel').length, ttree.getAttribute('aria-busy'), text(loading, 'visually-hidden'),
            byId('central-tasks-runner').hidden, byId('central-tasks-runner').textContent, text(opt('all'), 'wb-tarea__n'),
            neu.getAttribute('aria-disabled'), neu.getAttribute('title'), tdetail.children.length],
          [false, 6, 'true', 'Aufgaben werden gelesen …', false, '', '', 'true', 'Die Aufgaben werden noch gelesen.', 0],
          'lädt: sechs stille Platzhalter, aria-busy, keine Zahlen, Ausführerzeile ohne Text mit ihrer Höhe (UX K2), Detail leer');
        tstate([]);
        const wide = byId('central-tasks-wide');
        eq([loading.hidden, ttree.getAttribute('aria-busy'), wide.hidden, byId('central-tasks-split').hidden, byId('central-tasks-toolbar').hidden,
            text(wide, 'wb-empty__title'), text(wide, 'wb-empty__text'), text(wide, 'wb-hint'), text(wide, 'wb-btn__label')],
          [true, null, false, true, true, 'Noch keine Aufgaben',
            'Eine Aufgabe lässt Claude zu festen Zeiten ohne Terminal arbeiten – etwa jeden Morgen einen Bericht schreiben. Sie läuft, solange die Zentrale oder ein Cockpit offen ist.',
            'Claude kann Aufgaben auch selbst anlegen, wenn „Aufgaben für Claude freigeben (MCP)“ im Menü Einstellungen an ist.', 'Neue Aufgabe'],
          'keine Aufgaben: leerer Zustand über die ganze Breite');
        eq([neu.className, walk(wide, n => n.dataset.act === 'new')[0].className], ['wb-btn', 'wb-btn wb-btn--primary'],
          'eine gefüllte Hauptaktion: im leeren Zustand, nicht im Kopf (UX K4)');
        tstate([task('a0000003', { folder: B })]);
        rowEl(PK).fire('click', { detail: 1 });
        const empty = byId('central-tasks-empty');
        eq([wide.hidden, empty.hidden, text(empty, 'wb-tarea__empty-title'), text(empty, 'wb-tarea__empty-text'), text(empty, 'wb-linkbtn'),
            empty.getAttribute('role')],
          [true, false, 'Keine Aufgaben in diesem Ordner.', '„Neue Aufgabe“ legt eine an, die in Alpha arbeitet.', 'Neue Aufgabe', null], 'keine im Projekt');
        eq([text(tdetail, 'wb-empty__title'), text(tdetail, 'wb-empty__text')], ['Keine Aufgabe gewählt', 'Wähle in der Liste eine Aufgabe oder einen Lauf.'],
          'Detail: nichts gewählt');
        rowEl('all').fire('click', { detail: 1 });
        opt('review').fire('click', { detail: 1 });
        eq([text(empty, 'wb-tarea__empty-title'), text(empty, 'wb-linkbtn'), empty.getAttribute('role')], ['Keine Aufgabe ist zu prüfen.', 'Filter: Alle', 'status'],
          'Filter ohne Treffer, role status');
        one(empty, 'wb-linkbtn').fire('click', { detail: 1 });
        eq([opt('all').getAttribute('aria-checked'), empty.hidden, keys()], ['true', true, ['t:a0000003']], '„Filter: Alle“');
        tsearch.value = 'xyz';
        tsearch.fire('input');
        eq([text(empty, 'wb-tarea__empty-title'), text(empty, 'wb-linkbtn')], ['Keine Aufgabe passt zu „xyz“.', 'Suche leeren'], 'Suche ohne Treffer');
        one(empty, 'wb-linkbtn').fire('click', { detail: 1 });
        eq([tsearch.value, empty.hidden], ['', true], '„Suche leeren“');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq([wide.hidden, byId('central-tasks-split').hidden, text(wide, 'wb-empty__title'), text(wide, 'wb-empty__text'), text(wide, 'wb-linkbtn'),
            neu.getAttribute('aria-disabled'), neu.getAttribute('title'), byId('central-tasks-runner').hidden],
          [false, true, 'Ordner unbekannt', 'Für diese Sitzung ist kein Ordner bekannt – ihr lassen sich keine Aufgaben zuordnen.', 'Alle Projekte zeigen',
            'true', 'Ordner unbekannt.', true], 'Sitzung ohne Ordner: über die ganze Breite, „Neue Aufgabe“ gesperrt');
        walk(wide, n => n.dataset.act === 'all-projects')[0].fire('click', { detail: 1 });
        eq([last('central-select'), wide.hidden], [{ type: 'central-select', scope: 'all' }, true], '„Alle Projekte zeigen“');
        onlyAllowed();
        """);

    [Fact]   // unter der Maus bleibt die Folge – Neues hinten, Entferntes weg
    public void Unter_der_Maus_bleibt_die_Folge_Neues_hinten_Entferntes_weg() => Check("""
        showTasks();
        tstate(TASKS());
        const ls = byId('central-tasks-list-scroll');
        const taskKeys = () => keys().filter(k => k.startsWith('t:'));
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000002', 't:a0000001', 't:a0000005'], 'Ausgang G4 a');
        ls.fire('pointerenter');
        // Nachtbuild bekommt einen eingereihten Lauf (Rang 3 → 1), „Fremder Ordner“ fällt weg, Claude legt eine Aufgabe an (Rang 0).
        const next = TASKS().filter(t => t.id !== 'a0000005').map(t => (t.id === 'a0000001'
          ? { ...t, runs: [run(null, 'waiting', { started: null, manual: true }), ...t.runs] } : t));
        next.push(task('a0000006', { name: 'Neu von Claude', active: false, needsReview: true }));
        tstate(next);
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000002', 't:a0000001', 't:a0000006'],
          'unter der Maus: vorhandene bleiben stehen, Neues hinten, Entferntes weg');
        eq(trows().filter(r => r.dataset.key.startsWith('t:')).map(r => [r.getAttribute('aria-posinset'), r.getAttribute('aria-setsize')]),
          [['1', '5'], ['2', '5'], ['3', '5'], ['4', '5'], ['5', '5']], 'Stelle wie gezeichnet (Review K-1)');
        tstate(next.map(t => (t.id === 'a0000002' ? { ...t, runs: [run('r9', 'error', { seen: false })] } : t)));
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000002', 't:a0000001', 't:a0000006'], 'reine Umsortierung wartet ebenso');
        ls.fire('pointerleave');
        eq(taskKeys(), ['t:a0000004', 't:a0000006', 't:a0000003', 't:a0000001', 't:a0000002'], 'nach dem Verlassen: G4 a');
        eq(trows().filter(r => r.dataset.key.startsWith('t:')).map(r => r.getAttribute('aria-posinset')), ['1', '2', '3', '4', '5'], 'Stelle neu');
        onlyAllowed();
        """);

    [Fact]   // nie ins Nichts – nach „Filter: Alle“ das Segment, nach „Alle Projekte zeigen“ die Liste der Aufgaben
    public void Fokus_nach_Filter_Alle_und_Alle_Projekte_zeigen() => Check("""
        showTasks();
        tstate([...TASKS(), task('a0000006', { name: 'Buchhaltung', folder: P + '\\buchhaltung' })]);
        rowEl(PK).fire('click', { detail: 1 });
        opt('review').fire('click', { detail: 1 });
        const empty = byId('central-tasks-empty');
        const all = one(empty, 'wb-linkbtn');
        all.focus();
        press(all, 'Enter');
        eq([opt('all').getAttribute('aria-checked'), document.activeElement === opt('all')], ['true', true], '„Filter: Alle“: Fokus auf das Segment „Alle“');
        const sub = byId('central-tasks-sub').children.find(n => n.dataset.act === 'all-projects');
        sub.focus();
        press(sub, 'Enter');
        eq([last('central-select'), ttree.contains(document.activeElement)], [{ type: 'central-select', scope: 'all' }, true],
          'Unterordner-Zeile: Fokus in die Liste der Aufgaben');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        const wideAll = walk(byId('central-tasks-wide'), n => n.dataset.act === 'all-projects')[0];
        wideAll.focus();
        press(wideAll, 'Enter');
        eq([last('central-select'), ttree.contains(document.activeElement)], [{ type: 'central-select', scope: 'all' }, true],
          '„Ordner unbekannt“: Fokus in die Liste der Aufgaben');
        onlyAllowed();
        """);

    [Fact]   // im Nebeneinander eine Zeile für die Aufgaben in Unterordnern aller Spaltenordner
    public void Nebeneinander_mit_Unterordner_Zeile() => Check("""
        open();
        config();
        state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha', frame: 'framed', column: 1 }),
          row(G(2), { cwd: B, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4712, title: 'In Beta', frame: 'framed', column: 2 }),
        ], { folders: [folder(P), folder(B)], frame: { maxColumns: 2, columns: [RUN, G(2)] } });
        tabT.fire('click', { detail: 1 });
        tstate([...TASKS(), task('a0000006', { name: 'Buchhaltung', folder: P + '\\buchhaltung' }),
          task('a0000007', { name: 'Archiv', folder: B + '\\archiv' })]);
        rowEl('side').fire('click', { detail: 1 });
        const subText = () => byId('central-tasks-sub-text').textContent;
        eq([chipTexts(), byId('central-tasks-sub').hidden, subText()],
          [['Nebeneinander, 2 Ordner'], false, '2 Aufgaben liegen in Unterordnern dieser beiden Ordner.'], 'eine Zeile mit Zahl über alle Spaltenordner');
        // Fix-Runde 2 (Code N-2, Ruling R7-5): Wortlaut nach der Zahl der Ordner (Tabelle des UX-Nach-Reviews, Zusatzfrage 1).
        tstate([...TASKS(), task('a0000006', { name: 'Buchhaltung', folder: P + '\\buchhaltung' })]);
        eq(subText(), '1 Aufgabe liegt in einem Unterordner dieser beiden Ordner.', 'zwei Ordner, eine Aufgabe');
        const framed = (id, cwd, column, pid) => row(id, { cwd, source: 'cockpit', open: 'inCockpit', state: 'working', pid, title: 'Spalte ' + column,
          frame: 'framed', column });
        state([framed(RUN, P, 1, 4711), framed(G(2), P, 2, 4712)], { folders: [folder(P), folder(B)], frame: { maxColumns: 2, columns: [RUN, G(2)] } });
        eq([chipTexts(), subText()], [['Nebeneinander, 1 Ordner'], '1 Aufgabe liegt in einem Unterordner dieses Ordners.'],
          'zwei Spalten im selben Ordner: wie bei einem Ordner');
        tstate([...TASKS(), task('a0000006', { name: 'Buchhaltung', folder: P + '\\buchhaltung' }),
          task('a0000007', { name: 'Archiv', folder: P + '\\archiv' })]);
        eq(subText(), '2 Aufgaben liegen in Unterordnern dieses Ordners.', 'ein Ordner, mehrere Aufgaben');
        const E = 'E:\\Gamma';
        state([framed(RUN, P, 1, 4711), framed(G(2), B, 2, 4712), framed(G(4), E, 3, 4713)],
          { folders: [folder(P), folder(B), folder(E)], frame: { maxColumns: 3, columns: [RUN, G(2), G(4)] } });
        tstate([...TASKS(), task('a0000006', { name: 'Buchhaltung', folder: P + '\\buchhaltung' }),
          task('a0000007', { name: 'Archiv', folder: B + '\\archiv' }), task('a0000008', { name: 'Gamma unten', folder: E + '\\unten' })]);
        eq([chipTexts(), subText()], [['Nebeneinander, 3 Ordner'], '3 Aufgaben liegen in Unterordnern dieser drei Ordner.'], 'drei Ordner, mehrere');
        tstate([...TASKS(), task('a0000008', { name: 'Gamma unten', folder: E + '\\unten' })]);
        eq(subText(), '1 Aufgabe liegt in einem Unterordner dieser drei Ordner.', 'drei Ordner, eine Aufgabe');
        onlyAllowed();
        """);

    [Fact]   // untereinander rollt die Fläche gleich nach dem ersten Klick; der zweite Klick eines
             // Doppelklicks landet dann auf einer anderen Zeile. Der Doppelklick gilt trotzdem der Zeile des ersten Klicks.
    public void Doppelklick_nach_dem_Rollen_gilt_der_Zeile_des_ersten_Klicks() => Check("""
        showTasks();
        tstate(TASKS());
        const scroll = byId('central-tasks-scroll');
        const split = byId('central-tasks-split');
        focusEvents = true;
        scroll.rect = { left: 400, right: 1000, top: 100, bottom: 400, width: 600, height: 300 };
        scroll.clientHeight = 300;
        scroll.scrollHeight = 600;
        scroll.scrollTop = 0;
        split.rect = () => ({ left: 400, right: 1000, top: 260 - scroll.scrollTop, bottom: 560 - scroll.scrollTop, width: 600, height: 300 });
        const A = trow('t:a0000001'), Z = trow('t:a0000005');
        const name = r => one(r, 'wb-trow__name');
        eq(A.getAttribute('aria-expanded'), 'false', 'Ausgang: A zugeklappt');
        pointerClick(name(A), 1);
        eq([A.getAttribute('aria-selected'), document.activeElement === A, scroll.scrollTop], ['true', true, 0], 'erster Klick: A gewählt, noch nicht gerollt');
        advance(0);
        eq(scroll.scrollTop, 160, 'gleich nach dem Klick: bis zur Teilung gerollt – unter dem Zeiger liegt jetzt eine andere Zeile');
        pointerClick(name(Z), 2);
        eq([A.getAttribute('aria-selected'), Z.getAttribute('aria-selected'), A.getAttribute('aria-expanded'), document.activeElement === A],
          ['true', 'false', 'true', true], 'zweiter Klick und Doppelklick an der neuen Stelle: A bleibt gewählt und klappt auf, Z wird nicht gewählt');
        pointerClick(one(A, 'wb-trow__twisty'), 1);
        eq(A.getAttribute('aria-expanded'), 'false', 'Klick auf den Pfeil klappt A zu');
        pointerClick(name(Z), 2);
        eq([A.getAttribute('aria-expanded'), A.getAttribute('aria-selected'), Z.getAttribute('aria-selected')], ['true', 'true', 'false'],
          'Doppelklick auf den Pfeil, zweiter Klick woanders: zweimal geklappt wie ohne Rollen (Review K-4), Z unberührt');
        pointerClick(name(Z), 1);
        eq([Z.getAttribute('aria-selected'), document.activeElement === Z], ['true', true], 'ein neuer Klick trifft seine Zeile');
        focusEvents = false;
        onlyAllowed();
        """);

    [Fact]
    public void Unter_der_Maus_gilt_ein_Wechsel_des_Owners_sofort() => Check("""
        showTasks();
        tstate(TASKS());
        const ls = byId('central-tasks-list-scroll');
        const taskKeys = () => keys().filter(k => k.startsWith('t:'));
        ls.fire('pointerenter');
        const next = TASKS().filter(t => t.id !== 'a0000005').map(t => (t.id === 'a0000001'
          ? { ...t, runs: [run(null, 'waiting', { started: null, manual: true }), ...t.runs] } : t));
        next.push(task('a0000006', { name: 'Neu von Claude', active: false, needsReview: true }));
        tstate(next);
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000002', 't:a0000001', 't:a0000006'], 'Datenwechsel unter der Maus: gehalten');
        rowEl(PK).fire('click', { detail: 1 });
        eq(taskKeys(), ['t:a0000006', 't:a0000001', 't:a0000002'], 'Umfang Alpha: sofort G4 a (nicht die alte Folge)');
        rowEl('all').fire('click', { detail: 1 });
        eq(taskKeys(), ['t:a0000004', 't:a0000006', 't:a0000003', 't:a0000001', 't:a0000002'], 'zurück zu „Alle Projekte“: G4 a');
        const done = next.map(t => (t.id === 'a0000003' ? { ...t, runs: [run('20261021-1205', 'done', { started: loc(21, '12:05') })] } : t));
        tstate(done);
        eq(taskKeys(), ['t:a0000004', 't:a0000006', 't:a0000003', 't:a0000001', 't:a0000002'], 'Datenwechsel danach: wieder gehalten');
        tsearch.value = 'e';
        tsearch.fire('input');
        eq(taskKeys(), ['t:a0000004', 't:a0000006', 't:a0000001', 't:a0000002', 't:a0000003'],
          'Suche, die alle trifft (reine Umsortierung): sofort G4 a');
        tstate(next);
        eq(taskKeys(), ['t:a0000004', 't:a0000006', 't:a0000001', 't:a0000002', 't:a0000003'], 'Datenwechsel: gehalten');
        opt('all').focus();
        press(opt('all'), 'ArrowRight');
        eq([opt('active').getAttribute('aria-checked'), taskKeys()], ['true', ['t:a0000003', 't:a0000001', 't:a0000002']], 'Filter „Aktiv“: sofort G4 a');
        ls.fire('pointerleave');
        eq(taskKeys(), ['t:a0000003', 't:a0000001', 't:a0000002'], 'nach dem Verlassen: dieselbe Folge');
        onlyAllowed();
        """);

    [Fact]   // untereinander rollt der Kopf mit; ohne Auswahl nimmt die Liste die Höhe; Fokus in Liste oder Detail rollt dorthin
    public void Untereinander_Teilung_ohne_Auswahl_und_Fokus_rollt() => Check("""
        showTasks();
        tstate(TASKS());
        const scroll = byId('central-tasks-scroll');
        const split = byId('central-tasks-split');
        eq([split.dataset.pick, scroll.contains(byId('central-tasks-top')), scroll.contains(split), scroll.contains(byId('central-tasks-wide'))],
          ['none', true, true, true], 'ohne Auswahl: data-pick none; Kopf, Teilung und leerer Zustand in einer Rollfläche');
        trow('t:a0000002').fire('click', { detail: 1 });
        eq(split.dataset.pick, 'some', 'mit Auswahl: some');
        focusEvents = true;
        scroll.rect = { left: 400, right: 1000, top: 100, bottom: 400, width: 600, height: 300 };
        scroll.clientHeight = 300;
        scroll.scrollHeight = 600;
        scroll.scrollTop = 0;
        split.rect = { left: 400, right: 1000, top: 260, bottom: 560, width: 600, height: 300 };
        trow('t:a0000001').focus();
        eq(scroll.scrollTop, 160, 'Fokus in die Liste: die Rollfläche rollt bis zur Teilung');
        opt('active').focus();
        eq(scroll.scrollTop, 0, 'Fokus in die Werkzeugleiste: an den Anfang');
        scroll.scrollTop = 0;
        tdetail.focus();
        eq(scroll.scrollTop, 160, 'Fokus ins Detail: bis zur Teilung');
        // Mausklick: der Fokus kommt beim pointerdown – gerollt wird erst nach dem Loslassen, sonst läge beim mouseup eine andere
        // Zeile unter dem Zeiger und der Klick träfe die Liste statt der Zeile.
        opt('active').focus();
        const r3 = trow('t:a0000003');
        r3.fire('pointerdown', { button: 0 });
        r3.focus();
        eq(scroll.scrollTop, 0, 'Maus gedrückt: noch nicht gerollt');
        document.fire('pointerup', { type: 'pointerup', button: 0 });
        eq(scroll.scrollTop, 0, 'pointerup: erst nach dem Klick');
        advance(0);
        eq(scroll.scrollTop, 160, 'nach dem Klick: bis zur Teilung');
        opt('active').focus();
        trow('t:a0000002').focus();
        eq(scroll.scrollTop, 160, 'danach wieder sofort (Tastatur)');
        focusEvents = false;
        """);

    [Fact]   // der Pfad steht auch im Tooltip des Projekt-Chips (unter 640 px fällt der Pfad-Chip weg)
    public void Pfad_im_Tooltip_des_Projekt_Chips() => Check("""
        showTasks();
        tstate(TASKS());
        rowEl(BK).fire('click', { detail: 1 });
        const chips = walk(byId('central-tasks-chips'), n => n.className.split(' ').includes('wb-chip'));
        eq([chips.map(c => c.className), chips[0].getAttribute('title')], [['wb-chip wb-chip--project', 'wb-chip wb-chip--path'], 'Beta – D:\\Beta'],
          'Projekt-Chip mit Pfad im Tooltip');
        """);

    [Fact]   // 4.3: Ausführerzeile (self, other, Termin im Umfang) und Leisten (kein Ausführer, ausgeschaltet, Datei teils unlesbar)
    public void Ausfuehrerzeile_und_Leisten() => Check("""
        showTasks();
        tstate(TASKS());
        const runnerEl = byId('central-tasks-runner');
        const bars = byId('central-tasks-bars');
        eq([runnerEl.hidden, runnerEl.textContent, runnerEl.getAttribute('title'), bars.children.length],
          [false, 'Die Zentrale führt die Aufgaben aus. Nächster Lauf heute 17:00.', null, 0], 'self mit dem frühesten Termin im Umfang');
        tstate(TASKS(), { runner: 'other' });
        rowEl(BK).fire('click', { detail: 1 });
        eq([runnerEl.textContent, runnerEl.getAttribute('title')], ['Ein Cockpit führt die Aufgaben aus.',
          '„Jetzt starten“ und „Stoppen“ gehen als Anfrage an dieses Cockpit; die Hinweise zu den Läufen zeigt es.'], 'other, im Umfang ohne Termin');
        rowEl('all').fire('click', { detail: 1 });
        tstate(TASKS(), { runner: 'none' });
        const one1 = bars.children[0];
        eq([runnerEl.hidden, bars.children.length, one1.getAttribute('role'), one1.className, text(one1, 'wb-tarea__notice-title'), text(one1, 'wb-icon')],
          [true, 1, 'status', 'wb-tarea__notice', 'Gerade führt nichts die Aufgaben aus.', '\uE7BA'], 'kein Ausführer: Leiste statt Zeile');
        const firstBar = bars.children[0];
        tstate(TASKS(), { runner: 'none' });
        eq(bars.children[0] === firstBar, true, 'gleiche Leiste: nicht neu gebaut (role status meldet nur einmal)');
        tstate(TASKS(), { runner: 'off', warnings: ['Zeile 3 unlesbar.', 'Zeile 9 unlesbar.', 'Aufgabe doppelt.', 'Kennung falsch.'] });
        eq([bars.children.length, bars.children[0].className, text(bars.children[0], 'wb-tarea__notice-title'), text(bars.children[1], 'wb-tarea__notice-title'),
            walk(bars.children[1], n => n.tagName === 'LI').map(n => n.textContent), text(bars.children[1], 'wb-tarea__notice-more')],
          [2, 'wb-tarea__notice wb-tarea__notice--info', 'Aufgaben sind in der Zentrale ausgeschaltet.', 'Nicht alles in der Aufgaben-Datei ist lesbar.',
            ['Zeile 3 unlesbar.', 'Zeile 9 unlesbar.', 'Aufgabe doppelt.'], 'und 1 weitere'], 'ausgeschaltet und Datei: zwei Leisten');
        walk(bars.children[0], n => n.dataset.act === 'open-config')[0].fire('click', { detail: 1 });
        eq(last('open-config'), { type: 'open-config' }, '„Einstellungen öffnen“');
        onlyAllowed();
        """);

    [Fact]   // Zahl und Punkt am Reiter in allen Bereichen aus dem letzten tasks-state; der versteckte Bereich zeichnet nichts
    public void Zahl_und_Punkt_am_Reiter_in_allen_Bereichen() => Check("""
        open();
        config();
        projects();
        eq([tcount().hidden, tdot().hidden, tabT.getAttribute('aria-label')], [true, true, 'Aufgaben'], 'vor dem ersten Stand keine Zahl');
        tstate(TASKS());
        eq([tcount().hidden, tcount().textContent, tdot().hidden, tabT.getAttribute('aria-label')], [false, '5', false, 'Aufgaben, 5, es gibt Neues'],
          'im Bereich „Sitzungen“: Zahl und Punkt (bitte prüfen)');
        eq([trows().length, byId('central-tasks-runner').textContent, text(opt('all'), 'wb-tarea__n')], [0, '', ''],
          'versteckt: Liste, Ausführerzeile und Filter zeichnen nichts');
        rowEl(PK).fire('click', { detail: 1 });
        eq([tcount().textContent, tdot().hidden, tabT.getAttribute('aria-label')], ['2', true, 'Aufgaben, 2'], 'Umfang Alpha ohne Neues');
        tabF.fire('click', { detail: 1 });
        tstate([...TASKS(), task('a0000007', { runs: [run('r1', 'error', { seen: false })] })]);
        eq([tcount().textContent, tdot().hidden, tabT.getAttribute('aria-label')], ['3', false, 'Aufgaben, 3, es gibt Neues'],
          'im Bereich „Dateien“: ungesehener Lauf mit Problem');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq([tcount().hidden, tdot().hidden, tabT.getAttribute('aria-label')], [true, true, 'Aufgaben'], 'Sitzung ohne Ordner: keine Zahl');
        onlyAllowed();
        """);

    [Fact]   // task-select (Toast) zeigt „Aufgaben“, stellt den Umfang auf das Projekt des Ordners bzw. „Alle Projekte“, Filter und Suche zurück
    public void task_select_ausserhalb_des_Umfangs_waehlt_das_Projekt_und_setzt_Filter_zurueck() => Check("""
        showTasks();
        tstate(TASKS());
        rowEl(PK).fire('click', { detail: 1 });
        opt('active').fire('click', { detail: 1 });
        tsearch.value = 'Bericht';
        tsearch.fire('input');
        tabS.fire('click', { detail: 1 });
        host('task-select', { taskId: 'a0000003', runId: '20261021-1205' });
        eq([paneT.hidden, last('central-area'), last('central-select'), opt('all').getAttribute('aria-checked'), tsearch.value],
          [false, { type: 'central-area', area: 'tasks' }, { type: 'central-select', scope: 'project', key: B }, 'true', ''],
          'Bereich „Aufgaben“, Projekt des Ordners, Filter und Suche zurückgesetzt');
        eq([trow('r:a0000003:20261021-1205').getAttribute('aria-selected'), last('task-detail'), document.activeElement === trow('r:a0000003:20261021-1205')],
          ['true', { type: 'task-detail', taskId: 'a0000003', runId: '20261021-1205' }, true], 'Lauf gewählt, Detail angefordert');
        host('task-select', { taskId: 'a0000005', runId: '20261020-0800' });
        eq(last('central-select'), { type: 'central-select', scope: 'all' }, 'Ordner ohne Projekt im Band: „Alle Projekte“');
        const n = count('central-select');
        host('task-select', { taskId: 'a0000003', runId: '20261021-1205' });
        eq([count('central-select'), trow('r:a0000003:20261021-1205').getAttribute('aria-selected')], [n, 'true'],
          'liegt im Umfang „Alle Projekte“: kein Wechsel, nur gewählt');
        host('task-select', { taskId: 'a0000002', runId: 'x' });
        host('task-select', { taskId: 'ffffffff', runId: 'x' });
        eq(walk(toasts, n => n.textContent.includes('Die Aufgabe gibt es nicht mehr.')).length > 0, true, 'Aufgabe weg: Hinweis');
        onlyAllowed();
        """);

    [Fact]   // onOutside wird in tasks-page.js ohne try/catch gerufen – der Rückruf der Zentrale wirft nie
    public void Rueckruf_onOutside_wirft_nie() => JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks.js", "bridge.js")
        .Check(AgentWindowDom.FakeDom + CentralDom.Build + """
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const sent = () => posted.map(j => JSON.parse(j));
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ type, ...fields }));
        const areaCalls = [];
        const t = createCentralTasks(byId('central-panel-tasks'), { bridge, byId, doc: document, win: null, now: () => Date.now(),
          notices: { show() {}, notice() {} }, send: (type, f) => bridge.send(type, f),
          chooseSelection: () => { throw new Error('kaputt'); }, onArea: name => areaCalls.push(name), onBadge: () => {} });
        t.start();
        t.update({ shown: true, active: true, minimized: false, selection: 'p:c:\\projekte\\alpha', sessions: [],
          projects: [{ key: 'p:c:\\projekte\\alpha', cwd: 'C:\\Projekte\\Alpha', name: 'Alpha' }], frame: null });
        host('tasks-state', { runner: 'self', tasks: [{ id: 'b0000001', name: 'Beta', prompt: '', folder: 'D:\\Beta', active: true, describe: '',
          nextRuns: [], runs: [{ runId: 'r1', state: 'done', started: '2026-10-21T02:00:00+02:00', seen: true }] }], warnings: [] });
        host('task-select', { taskId: 'b0000001', runId: 'r1' });
        const logs = sent().filter(m => m.type === 'log').map(m => m.text);
        eq(logs.some(l => l.startsWith('Fehler bei Nachricht')), false, 'kein Fehler bis zur Bridge');
        eq(logs.filter(l => l.startsWith('Aufgaben: Umfang nicht gestellt')).length, 1, 'eigene feste Protokollzeile');
        eq(areaCalls, ['tasks'], 'task-select zeigt den Bereich (onArea)');
        """);

    [Fact]   // select(taskId, runId) wählt den Lauf; ein Lauf, den tasks-state nicht (mehr) führt, wählt die Aufgabe
    public void select_waehlt_Lauf_oder_Aufgabe() => JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks.js", "bridge.js")
        .Check(AgentWindowDom.FakeDom + CentralDom.Build + """
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const sent = () => posted.map(j => JSON.parse(j));
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ type, ...fields }));
        const areaCalls = [];
        const t = createCentralTasks(byId('central-panel-tasks'), { bridge, byId, doc: document, win: null, now: () => Date.now(),
          notices: { show() {}, notice() {} }, send: (type, f) => bridge.send(type, f), chooseSelection: () => {}, onArea: name => areaCalls.push(name),
          onBadge: () => {} });
        t.start();
        t.update({ shown: true, active: true, minimized: false, selection: 'all', sessions: [], projects: [], frame: null });
        host('tasks-state', { runner: 'self', tasks: [{ id: 'b0000001', name: 'Beta', prompt: '', folder: 'D:\\Beta', active: true, describe: '',
          nextRuns: [], runs: [{ runId: 'r1', state: 'done', started: '2026-10-21T02:00:00+02:00', seen: true }] }], warnings: [] });
        const rows = () => { const out = []; const walkTree = n => { for (const c of n.children ?? []) { if (c.getAttribute && c.getAttribute('role') === 'treeitem') out.push(c); walkTree(c); } };
          walkTree(byId('central-tasks-tree')); return out; };
        const selected = () => rows().filter(r => r.getAttribute('aria-selected') === 'true').map(r => r.dataset.key);
        t.select('b0000001', 'r1');
        eq([areaCalls, selected()], [['tasks'], ['r:b0000001:r1']], 'ein Lauf von tasks-state: der Lauf ist gewählt');
        t.select('b0000001', 'weg');
        eq([areaCalls.length, selected()], [2, ['t:b0000001']], 'ein Lauf, den tasks-state nicht führt: die Aufgabe ist gewählt');
        t.select('b0000001', 'r1');
        eq(selected(), ['r:b0000001:r1'], 'wieder der Lauf');
        const n = sent().filter(m => m.type === 'log').length;
        t.select(5, 'r1');
        t.select('b0000001', null);
        eq([areaCalls.length, sent().filter(m => m.type === 'log').length], [3, n], 'ungültige Aufrufe tun nichts');
        """);

    [Fact]   // Strg+Eingabe startet nur in Liste und Detail; Pfeile, Eingabe und Klick starten nie
    public void Strg_Eingabe_nur_in_Liste_und_Detail() => Check("""
        showTasks();
        tstate(TASKS());
        tsearch.focus();
        press(tsearch, 'Enter', { ctrlKey: true });
        eq(count('task-run-now'), 0, 'im Suchfeld nicht');
        trow('t:a0000002').fire('click', { detail: 1 });
        press(trow('t:a0000002'), 'ArrowDown');
        press(document.activeElement, 'Enter');
        eq(count('task-run-now'), 0, 'Pfeile, Eingabe und Klick starten nie');
        trow('t:a0000002').focus();
        trow('t:a0000002').fire('click', { detail: 1 });
        press(trow('t:a0000002'), 'Enter', { ctrlKey: true });
        eq([last('task-run-now'), walk(toasts, n => n.textContent.includes('Lauf von „Morgendlicher Bericht“ angefordert.')).length > 0],
          [{ type: 'task-run-now', taskId: 'a0000002' }, true], 'in der Liste: „Jetzt starten“ mit Hinweis');
        trow('t:a0000004').fire('click', { detail: 1 });
        press(trow('t:a0000004'), 'Enter', { ctrlKey: true });
        eq(count('task-run-now'), 1, '„bitte prüfen“: nichts');
        onlyAllowed();
        """);

    [Fact]   // kein Knopf „Aufgaben“ in der Kopfzeile, kein central-tasks-open; tasks-window und tasks-dot wirken nicht
    public void Kopfzeile_ohne_Knopf_Aufgaben() => Check("""
        open();
        config();
        projects();
        eq([byId('central-tasks'), byId('central-tasks-dot'), walk(head, n => n.className.split(' ').includes('wb-tasks')).length], [null, null, 0],
          'kein Knopf „Aufgaben“');
        host('tasks-window', { open: true });
        host('tasks-dot', { count: 1, review: 1 });
        eq([tdot().hidden, count('central-tasks-open')], [true, 0], 'tasks-window und tasks-dot wirken nicht mehr');
        onlyAllowed();
        """);

    [Fact]   // central-page.js nennt central-tasks-open, tasks-window und tasks-dot nicht mehr
    public void Quelltext_ohne_Knopf_Aufgaben()
    {
        var page = File.ReadAllText(Path.Combine(JsModule.Root, "central-page.js"));
        var code = System.Text.RegularExpressions.Regex.Replace(page, @"^\s*//[^\n]*", "", System.Text.RegularExpressions.RegexOptions.Multiline);
        foreach (var gone in new[] { "central-tasks-open", "'tasks-window'", "'tasks-dot'", "'central-tasks'" })
            Assert.DoesNotContain(gone, code, StringComparison.Ordinal);
        Assert.Contains("createCentralTasks(", code, StringComparison.Ordinal);
        var tasks = File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks.js"));
        Assert.Contains("onOutside", tasks, StringComparison.Ordinal);
        Assert.DoesNotMatch("[\uE000-\uF8FF]", tasks + File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks-view.js")));
    }
}
