// ArchiveReviewCTests.cs
// Stand: 2026-12-03
namespace ClaudeCockpit.App.JsTests;

public sealed class ArchiveReviewCTests
{
    private const string PageExtra = """
        const state = (f = {}) => host('archive-state', { phase: 'idle', done: 0, total: 0, completeness: 1, lastSync: null, sessions: 3, bytes: 2048,
          packedCount: 0, packedBytes: 0, space: 'ok', freeBytes: null, drive: null, room: null, unreachable: [], skippedFiles: 0,
          invalidSource: null, leftovers: 0, busy: [], ...f });
        const mainView = (items, f = {}) => host('archive-agent-view', { key: 's1/main', query: null, agent: mainDto, path: [mainDto], children: [],
          items, files: [], occurrences: [], error: null, ...f });
        const openMain = items => { sessions([srow('s1')]); one(rowOf('s1/main'), 'ar-row__button').click(); mainView(items); };
        const rowKeysOf = () => byClass(listEl, 'ar-row').map(r => r.dataset.key);

        """;

    private static void Page(string body) =>
        JsModule.Load("archive-page.js", "bridge.js", "archive-format.js", "icons.js").Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + ArchivePageTests.Setup + PageExtra + body);

    private static void Dialogs(string body) =>
        JsModule.Load("archive-dialogs.js", "archive-page.js", "bridge.js", "archive-format.js", "icons.js")
            .Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + ArchiveDialogsTests.Setup + body);

    [Fact]
    public void W2_gleichnamige_Zips_verschiedener_Orte_sind_verschiedene_Quellen() => Page("""
        open();
        sessions([srow('s1')]);
        const cur = path => ({ name: 'archiv-2026-10-01_2026-10-31.zip', from: '2026-10-01', to: '2026-10-31', path });
        const a = 'D:\\archiv\\gepackt\\archiv-2026-10-01_2026-10-31.zip', b = 'E:\\projekt\\gepackt\\archiv-2026-10-01_2026-10-31.zip';
        host('archive-packed', { archives: [], current: cur(a), result: null, error: null });
        eq([packedEl.hidden, packedText.getAttribute('title'), count('archive-sessions')], [false, a, 2], 'Leiste mit dem Pfad im Tooltip, Liste neu');
        sessions([srow('s9')]);
        one(rowOf('s9/main'), 'ar-row__button').click();
        host('archive-agent-view', { key: 's9/main', query: null, agent: dto('s9/main', { role: 'main' }), path: [], children: [],
          items: [it(0, 'text', { text: 'aus A' })], files: [], occurrences: [], error: null });
        eq(strandEl.hidden, false, 'Strang aus A');
        host('archive-packed', { archives: [], current: cur(b), result: null, error: null });
        eq([count('archive-sessions'), strandEl.hidden, rowKeysOf(), packedText.getAttribute('title')], [3, true, [], b],
          'gleichnamiges Zip eines anderen Orts: neue Quelle, Liste neu, Strang geleert');
        host('archive-packed', { archives: [], current: cur(b), result: null, error: null });
        eq(count('archive-sessions'), 3, 'dasselbe Zip: nichts neu');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void W4_nach_dem_Packen_die_geltende_Liste_und_den_Strang_neu() => Page("""
        open();
        sessions([srow('s1'), srow('s2')], { projects: [{ name: 'C--p', path: 'C:\\p', last: iso(1) }] });
        projectEl.value = 'C--p';
        projectEl.fire('change', { type: 'change' });
        sessions([srow('s1'), srow('s2')], { project: 'C--p' });
        one(rowOf('s1/main'), 'ar-row__button').click();
        mainView([it(0, 'text', { text: 'x' })]);
        const res = (f = {}) => host('archive-packed', { archives: null, current: null, error: null,
          result: { zips: ['D:\\a\\gepackt\\x.zip'], sessions: 2, zipBytes: 10, cancelled: false, leftovers: 0, error: null, ...f } });
        let s = count('archive-sessions'), a = count('archive-agent');
        res();
        eq([count('archive-sessions') - s, last('archive-sessions'), count('archive-agent') - a, last('archive-agent')],
          [1, { type: 'archive-sessions', project: 'C--p', from: null, to: null, cursor: null }, 1, { type: 'archive-agent', key: 's1/main', query: null }],
          'Sitzungen mit denselben Filtern neu, offener Agent neu geholt');
        s = count('archive-sessions');
        res({ zips: [], sessions: 0 });
        res({ zips: [], sessions: 0, error: 'Zu wenig Platz.' });
        eq(count('archive-sessions'), s, 'ohne gepackte Sitzungen oder mit Fehler: nichts neu');
        res({ cancelled: true, sessions: 1 });
        eq(count('archive-sessions'), s + 1, 'Abbruch nach einem fertigen Ort: neu');
        search('suche');
        results('suche', [hit('s1/a')]);
        const q = count('archive-search');
        res();
        eq([count('archive-search') - q, last('archive-search').query, last('archive-search').cursor], [1, 'suche', null],
          'Trefferliste mit demselben Begriff neu (Enter täte das nicht, R80)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void R86_Fehler_der_Zaehlung_und_gestartet_von_ueber_callerKey() => Page("""
        open();
        search('suche');
        results('suche', [hit('s1/a'), hit('s1/b')]);
        advance(200);
        eq(count('archive-counts'), 1, 'Zahlen angefragt');
        host('archive-counts-result', { query: 'suche', items: [{ key: 's1/a', count: 0, snippet: null }], error: 'Die Anfrage ist gescheitert.' });
        eq([statusEl.textContent, text(rowOf('s1/a'), 'ar-row__count')], ['Die Anfrage ist gescheitert.', '≥ 3'], 'Fehler als Hinweis, die Zeile bleibt bei „≥ n“');
        listScroll.fire('scroll', { type: 'scroll', bubbles: false });
        advance(200);
        eq(count('archive-counts'), 2, 'die Schlüssel sind wieder frei');
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'text', { text: 'x' })], [], { agent: dto('s1/a', { callerKey: 's1/rufer' }) });
        const rufer = walk(agentEl, n => n.tagName === 'BUTTON' && n.dataset.key === 's1/rufer');
        eq([rufer.length, rufer.length ? rufer[0].textContent : null, agentEl.textContent.includes('gestartet von s1/rufer')], [1, 's1/rufer', true],
          '„gestartet von ‹Aufrufer›“ als Link über callerKey (Entwurf 5.4)');
        rufer[0].click();
        eq(last('archive-agent'), { type: 'archive-agent', key: 's1/rufer', query: 'suche' }, 'Link öffnet den Aufrufer');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void W6_Workflow_Lauf_mit_Phasen_und_Agenten_als_Links() => Page("""
        open();
        const run = { name: 'review', runId: 'wf_1', phases: [{ title: 'Sammeln', agents: [{ key: 's1/w1', name: 'Finder' }, { key: 's1/w2', name: 'Prüfer' }] },
          { title: null, agents: [{ key: 's1/w3', name: 'Rest' }] }, { title: 'leer', agents: [] }] };
        openMain([it(0, 'workflow', { title: 'review', text: 'Lauf', run }), it(1, 'tool', { title: 'Bash', text: 'ls' })]);
        eq([one(itemEl(0), 'ar-item__symbol').textContent, text(itemEl(0), 'ar-item__label')], [ICONS.workflow, 'Workflow review Lauf'], 'Symbol, Workflow ‹Name›');
        eq(byClass(itemEl(0), 'ar-run__phase').map(p => p.textContent), ['Sammeln: Finder · Prüfer', 'Rest'], 'Phasen mit Titel, ohne Titel nur die Agenten (R84)');
        eq(byClass(itemEl(1), 'ar-run').length, 0, 'andere Einträge ohne Lauf');
        const links = () => walk(itemEl(0), n => n.tagName === 'BUTTON' && n.dataset.key);
        eq(links().map(l => l.dataset.key), ['s1/w1', 's1/w2', 's1/w3'], 'Agenten als Links');
        links()[1].click();
        eq(last('archive-agent'), { type: 'archive-agent', key: 's1/w2', query: null }, 'Klick öffnet den Agenten');
        host('archive-agent-view', { key: 's1/w2', query: null, agent: dto('s1/w2', { role: 'workflowAgent' }), path: [mainDto, dto('s1/w2')], children: [],
          items: [it(0, 'text', { text: 'y' })], files: [], occurrences: [], error: null });
        press(document.body, 'ArrowLeft', { altKey: true });
        eq(last('archive-agent'), { type: 'archive-agent', key: 's1/main', query: null }, 'Alt+← zurück zur Hauptsitzung');
        mainView([it(0, 'workflow', { title: 'review', text: 'Lauf', run })]);
        const enter = press(links()[0], 'Enter');
        eq([last('archive-agent'), enter.defaultPrevented], [{ type: 'archive-agent', key: 's1/w1', query: null }, true], 'Enter öffnet ebenso');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void M3_Fokus_bleibt_am_Knopf_und_M9_Rohdaten_nach_Fehler_neu() => Page("""
        open();
        openMain([it(0, 'tool', { title: 'Bash', text: 'ls', output: 'a' }), it(1, 'text', { text: 'x' })]);
        const toggle = one(itemEl(0), 'ar-item__toggle');
        toggle.focus();
        press(toggle, 'Enter');
        eq([bodyOf(0).hidden, document.activeElement === toggle, one(itemEl(0), 'ar-item__toggle') === toggle, toggle.getAttribute('aria-expanded')],
          [false, true, true, 'true'], 'Enter klappt auf, der Fokus bleibt am selben Knopf (M3)');
        press(toggle, 'Enter');
        eq([bodyOf(0).hidden, document.activeElement === toggle], [true, true], 'und wieder zu');
        const raw = one(itemEl(1), 'ar-raw__button');
        raw.click();
        host('archive-raw-result', { key: 's1/main', item: 1, lines: [], error: 'Die Kopie hat sich geändert – bitte erneut versuchen.' });
        eq(one(itemEl(1), 'ar-raw__lines').textContent, 'Die Kopie hat sich geändert – bitte erneut versuchen.', 'Fehler gezeigt');
        raw.click();
        raw.click();
        eq([count('archive-raw'), one(itemEl(1), 'ar-raw__lines').textContent], [2, 'Rohdaten werden geholt …'], 'ein Fehler wird beim nächsten Aufklappen neu geholt (M9)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void M11_weiter_in_langen_Feldern_und_Diffs() => Page("""
        open();
        const lines = []; for (let i = 0; i < 1000; i++) lines.push('Zeile ' + i);
        const diff = []; for (let i = 0; i < 1000; i++) diff.push({ op: '+', text: 'neu ' + i });
        openMain([it(0, 'tool', { title: 'Bash', text: 'cat', output: lines.join('\n') }),
          it(1, 'fileChange', { title: 'Write', text: 'C:\\a', path: 'C:\\a', diff, added: 1000 })]);
        one(itemEl(0), 'ar-item__toggle').click();
        const field = () => one(itemEl(0), 'ar-field--output');
        eq([field().textContent.includes('Zeile 199'), field().textContent.includes('Zeile 200\n'), byClass(field(), 'ar-window-hint').map(h => h.textContent),
          text(field(), 'ar-window-more')], [true, false, ['… 800 Zeilen danach'], 'weiter (200 Zeilen)'], 'ohne Fundstelle der Anfang mit „weiter“');
        const more = one(itemEl(0), 'ar-window-more');
        more.focus();
        press(more, 'Enter');
        eq([field().textContent.includes('Zeile 399'), field().textContent.includes('Zeile 400\n'), byClass(field(), 'ar-window-hint').map(h => h.textContent),
          document.activeElement === one(itemEl(0), 'ar-window-more')], [true, false, ['… 600 Zeilen danach'], true], '200 Zeilen mehr, Fokus am Knopf');
        one(itemEl(1), 'ar-item__toggle').click();
        eq([byClass(itemEl(1), 'ar-diff__line').length, text(itemEl(1), 'ar-window-more'), byClass(itemEl(1), 'ar-window-hint').map(h => h.textContent)],
          [200, 'weiter (200 Zeilen)', ['… 800 Zeilen danach']], 'Diff mit demselben Fenster (nie 1000 Zeilen DOM auf einmal)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void M7_Hinweis_im_gepackten_Archiv_und_M12_Stapel_ohne_Doppelte() => Page("""
        open();
        state({ phase: 'copy', done: 1, total: 3 });
        eq(indexHintEl.hidden, false, 'laufendes Archiv: Hinweis');
        host('archive-packed', { archives: [], current: { name: 'a.zip', from: '2026-10-01', to: '2026-10-31', path: 'D:\\a.zip' }, result: null, error: null });
        eq(indexHintEl.hidden, true, 'Übernahme des laufenden Archivs betrifft das gepackte nicht (M7)');
        state({ phase: 'packed-index', done: 1, total: 4, completeness: 0 });
        eq([indexHintEl.hidden, indexHintEl.textContent], [false, 'Index im Aufbau (25 %) – Treffer können fehlen'], 'eigener Index des gepackten Archivs');
        host('archive-packed', { archives: [], current: null, result: null, error: null });
        search('suche');
        results('suche', [hit('s1/a')]);
        one(rowOf('s1/a'), 'ar-row__button').click();
        view('s1/a', [it(0, 'agentCall', { title: 'b', text: 'x', counterpart: 'b', counterpartKey: 's1/b' }),
          it(1, 'agentCall', { title: 'c', text: 'y', counterpart: 'c', counterpartKey: 's1/c' })], []);
        const link = key => walk(strandEl, n => n.tagName === 'BUTTON' && n.dataset.key === key)[0];
        link('s1/b').click();
        link('s1/c').click();
        view('s1/c', [it(0, 'text', { text: 'c' })], []);
        press(document.body, 'ArrowLeft', { altKey: true });
        eq(last('archive-agent').key, 's1/a', 'Alt+← zum vorigen');
        view('s1/a', [it(0, 'text', { text: 'a' })], []);
        const n = count('archive-agent');
        press(document.body, 'ArrowLeft', { altKey: true });
        eq(count('archive-agent'), n, 'der Agent stand nur einmal auf dem Stapel (M12)');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void W3_Abbruch_nach_fertigem_Ort_und_M2_Fortschritt_aus_der_Nachricht() => Dialogs("""
        const d = createPackDialog(root, { send, onClosed, getState: () => ({ phase: 'idle' }) });
        d.open(trigger);
        const o = overlayOf('pack');
        setDay(document.getElementById('ar-pack-from'), '2026-10-01');
        setDay(document.getElementById('ar-pack-to'), '2026-10-31');
        advance(PREVIEW_DELAY_MS);
        d.update(pv('2026-10-01', '2026-10-31'));
        buttonByText(o, 'Packen').click();
        d.update({ type: 'archive-state', phase: 'pack', done: 40, total: 100 });
        eq(text(o, 'ar-dialog__progress'), 'Packen (40 %)', 'Fortschritt aus der übergebenen Nachricht (M2)');
        d.update(packed({ result: { zips: ['D:\\archiv\\gepackt\\archiv-2026-10-01_2026-10-31.zip'], sessions: 7, zipBytes: 1048576, cancelled: true, leftovers: 0, error: null } }));
        const result = byClass(o, 'ar-dialog__result')[0];
        eq([result.textContent.includes('Abgebrochen – 7 Sitzungen schon in 1 Zip-Datei gepackt (1 MB), der Rest bleibt beim Alten.'),
          result.textContent.includes('alles bleibt beim Alten'), byClass(result, 'ar-dialog__zip').map(z => z.textContent)],
          [true, false, ['D:\\archiv\\gepackt\\archiv-2026-10-01_2026-10-31.zip']], 'nennt, was schon gepackt ist, mit der Zip-Liste (W3)');
        """);

    [Fact]
    public void W2_Liste_kennzeichnet_nach_Pfad_und_W5_Standardort_mit_freiem_Platz() => Dialogs("""
        const list = createPackedList(root, { send, onClosed });
        list.open(trigger);
        const same = 'archiv-2026-10-01_2026-10-31.zip';
        list.update(packed({ archives: [zip(same), zip(same, { path: 'E:\\projekt\\gepackt\\' + same, folder: 'E:\\projekt' })],
          current: { name: same, from: '2026-10-01', to: '2026-10-31', path: 'E:\\projekt\\gepackt\\' + same } }));
        eq(byClass(overlayOf('packed'), 'ar-entry').map(e => e.textContent.includes('geöffnet')), [false, true], 'nur das Zip mit demselben Pfad ist geöffnet (W2)');
        list.close();
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        // Archiv-Standardort, Task 6 (AS10): statt des Vorschlags die Zeile des Standardorts mit Zustand und freiem Platz (W5).
        d.update(locs({ auto: true, folder: loc(null, 'C:\\Users\\o\\AppData\\Local\\ClaudeCockpit\\archiv',
          { hasArchive: false, bytes: 0, sessions: null, freeBytes: 38 * 1024 * 1024 * 1024 + 5, drive: 'C:', state: 'pending' }) }));
        const first = byClass(overlayOf('locations'), 'ar-loc')[0];
        eq([first.getAttribute('aria-label'), text(first, 'ar-loc__folder'), text(first, 'ar-loc__meta')],
          ['Standardort', 'C:\\Users\\o\\AppData\\Local\\ClaudeCockpit\\archiv', 'wird eingerichtet · 38 GB frei auf C:'], 'Standardort mit freiem Platz und Laufwerk (W5, AS10)');
        buttonByText(first, 'Ändern …').click();
        eq(last('archive-choose-folder'), { type: 'archive-choose-folder', target: 'default' }, 'Ändern ohne move (AS7)');
        """);

    [Fact]
    public void M1_Stand_baut_die_Orte_nicht_neu_und_M5_M6_Hinweis_und_Neuholen_nur_nach_Antwort() => Dialogs("""
        const d = createLocationsDialog(root, { send, onClosed, getState: () => ({ phase: 'idle' }) });
        d.open(trigger);
        d.update(locs());
        const o = overlayOf('locations');
        const change = buttonByText(byClass(o, 'ar-loc')[0], 'Ändern …');
        d.update({ type: 'archive-state', phase: 'move', done: 30, total: 100 });
        eq([change.isConnected, text(o, 'ar-dialog__progress')], [true, 'Verschieben (30 %)'], 'nur die Fortschrittszeile, Knöpfe bleiben (M1), Stand aus der Nachricht (M2)');
        const asked = count('archive-locations');
        change.click();
        advance(5000);
        eq(count('archive-locations'), asked, 'keine Anfrage während der Ordnerwahl (R85)');
        d.update({ type: 'banner', level: 'warn', text: 'Netzlaufwerke sind als Ablageort nicht erlaubt.' });
        const notice = byClass(o, 'ar-dialog__notice')[0];
        eq([notice.hidden, notice.textContent, count('archive-locations')], [false, 'Netzlaufwerke sind als Ablageort nicht erlaubt.', asked + 1],
          'Hinweis im offenen Dialog (M5), danach die Orte neu (Antwort des Hosts)');
        d.close();
        d.update({ type: 'banner', level: 'warn', text: 'anderes' });
        eq(count('archive-locations'), asked + 1, 'geschlossen: nichts');
        d.open(trigger);
        eq(byClass(o, 'ar-dialog__notice')[0].hidden, true, 'beim Öffnen ohne alten Hinweis');
        """);

    [Fact]
    public void M4_Umschalt_Tab_im_Datumsfeld_laeuft_erst_beim_Verlassen_um() => Dialogs("""
        const d = createPackDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('pack');
        const from = document.getElementById('ar-pack-from');
        eq(document.activeElement === from, true, 'Fokus im Feld „von“');
        const ev = press(from, 'Tab', { shiftKey: true });
        eq([ev.defaultPrevented, document.activeElement === from], [false, true], 'Umschalt+Tab bleibt beim Browser (Teilfelder des Datums)');
        focusEvents = true;
        const outside = node('button', 'draussen');
        document.body.insertBefore(outside, document.body.firstChild);
        outside.focus();
        eq(document.activeElement === buttonByText(o, 'Schließen'), true, 'verlässt der Fokus den Dialog nach hinten, läuft er zum letzten Knopf');
        outside.focus();
        eq(document.activeElement === buttonByText(o, 'Schließen'), true, 'sonst zurück an den zuletzt fokussierten');
        """);

    private const string LongOutput = """
        open();
        const lines = []; for (let i = 0; i < 1000; i++) lines.push('Zeile ' + i);
        const out = lines.join('\n');
        const openAt = n => {
          sessions([srow('s1')]);
          one(rowOf('s1/main'), 'ar-row__button').click();
          mainView([it(0, 'tool', { title: 'Bash', text: 'cat', output: out })], { occurrences: [occ(0, 'output', out.indexOf('Zeile ' + n), String(n).length + 6)] });
        };
        const field = () => one(itemEl(0), 'ar-field--output');
        const range = () => { const t = one(field(), 'ar-field__pre').textContent.split('\n'); return [t[0], t[t.length - 1]]; };
        const pressIn = cls => { const b = one(field(), cls); b.focus(); press(b, 'Enter'); };

        """;

    [Fact]
    public void N3_Fundstelle_in_der_Mitte_weiter_nur_unten_davor_nur_oben() => Page(LongOutput + """
        openAt(500);
        eq([range(), byClass(field(), 'ar-window-hint').map(h => h.textContent), text(field(), 'ar-window-less'), text(field(), 'ar-window-more')],
          [['Zeile 400', 'Zeile 599'], ['… 400 Zeilen davor', '… 400 Zeilen danach'], 'davor (200 Zeilen)', 'weiter (200 Zeilen)'], 'Fenster um die Fundstelle');
        pressIn('ar-window-more');
        eq([range(), document.activeElement === one(field(), 'ar-window-more')], [['Zeile 400', 'Zeile 799'], true], '„weiter“ hängt 200 Zeilen nur unten an, Fokus am Knopf');
        pressIn('ar-window-less');
        eq([range(), document.activeElement === one(field(), 'ar-window-less'), active().map(m => m.textContent)], [['Zeile 200', 'Zeile 799'], true, ['Zeile 500']],
          '„davor“ 200 Zeilen nur oben, die Fundstelle bleibt markiert');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void N3_Fundstelle_nahe_dem_Ende_davor_erreicht_den_Anfang() => Page(LongOutput + """
        openAt(950);
        eq([range(), byClass(field(), 'ar-window-more').length, text(field(), 'ar-window-less')], [['Zeile 800', 'Zeile 999'], 0, 'davor (200 Zeilen)'],
          'am Ende: kein „weiter“, aber „davor“');
        for (let i = 0; i < 4; i++) pressIn('ar-window-less');
        eq([range(), byClass(field(), 'ar-window-less').length, byClass(field(), 'ar-window-hint').length, document.activeElement === one(itemEl(0), 'ar-item__toggle')],
          [['Zeile 0', 'Zeile 999'], 0, 0, true], '„davor“ erreicht den Anfang, nichts bleibt unerreichbar; Fokus dann am Eintrag');
        eq(logs(), [], 'keine Fehler');
        """);

    [Fact]
    public void N4_neue_Aktion_leert_den_Hinweis_im_Ablageorte_Dialog() => Dialogs("""
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        d.update(locs());
        const o = overlayOf('locations');
        const notice = byClass(o, 'ar-dialog__notice')[0];
        const warn = text => d.update({ type: 'banner', level: 'warn', text });
        warn('Netzlaufwerke sind als Ablageort nicht erlaubt.');
        eq(notice.hidden, false, 'Hinweis steht');
        buttonByText(byClass(o, 'ar-loc')[0], 'Ändern …').click();
        eq([notice.hidden, notice.textContent], [true, ''], '„Ändern …“ leert den alten Hinweis');
        d.update(locs({ folder: loc(null, 'F:\\neu') }));
        eq(notice.hidden, true, 'neuer gültiger Ort ohne den alten Fehler');
        warn('a');
        buttonByText(o, 'Projekt hinzufügen …').click();
        eq(notice.hidden, true, '„Projekt hinzufügen …“ ebenso');
        warn('b');
        buttonByText(byClass(o, 'ar-loc')[1], 'Entfernen').click();
        eq(notice.hidden, true, '„Entfernen“ ebenso');
        """);
}
