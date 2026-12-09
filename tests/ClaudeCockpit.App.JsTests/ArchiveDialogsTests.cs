// ArchiveDialogsTests.cs – Tests für archive-dialogs.js
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class ArchiveDialogsTests
{
    internal const string Setup = """
        const posted = [];
        const send = (type, fields) => posted.push({ type, ...fields });
        const types = () => posted.map(m => m.type);
        const last = type => posted.filter(m => m.type === type).slice(-1)[0] ?? null;
        const count = type => posted.filter(m => m.type === type).length;
        const root = node('div', 'ar-dialogs', 'ar-dialogs');
        const trigger = node('button', 'ar-menu-button', 'button');
        document.body.append(trigger, root);
        trigger.focus();
        let closedCalls = 0;
        const onClosed = () => { closedCalls++; };
        const buttons = scope => walk(scope, n => n.tagName === 'BUTTON');
        const buttonByText = (scope, label) => buttons(scope).filter(b => b.textContent === label || (scope.id === 'archive-menu' && b.textContent.includes(label)))[0] ?? null;
        const press = (target, key, f = {}) => target.fire('keydown', { type: 'keydown', key, repeat: false, ...f });
        const setDay = (input, value) => { input.value = value; input.fire('input', { type: 'input' }); };
        const overlayOf = name => byClass(root, 'ar-dialog--' + name)[0];
        const pv = (from, to, f = {}) => ({ type: 'archive-pack-preview-result', from, to, sessions: 412, bytes: 1288490189, estimatedZipBytes: 429496730, refusal: null, ...f });
        const packed = (f = {}) => ({ type: 'archive-packed', archives: null, current: null, result: null, error: null, ...f });
        const zip = (name, f = {}) => ({ path: 'D:\\archiv\\gepackt\\' + name, name, folder: 'D:\\archiv', from: '2026-10-01', to: '2026-10-31', bytes: 1288490189, ...f });
        const GB = 1024 * 1024 * 1024;
        const loc = (project, folder, f = {}) => ({ project, folder, hasArchive: true, bytes: 3221225472, sessions: 412, freeBytes: 21474836480, drive: 'D:',
          state: 'running', ...f });
        const locs = (f = {}) => ({ type: 'archive-locations-list', enabled: true, folder: loc(null, 'D:\\archiv'), auto: false, room: null,
          projects: [loc('F:\\Projekte\\Alpha', 'E:\\alpha-archiv')], former: [loc(null, 'C:\\alt', { freeBytes: null, drive: null, state: 'former' })], error: null, ...f });
        // Frage beim Ordnerwechsel (AS7): archive-folder-ask wie vom Host (ArchiveHostMessages.ArchiveFolderAsk).
        const askMsg = (f = {}) => ({ type: 'archive-folder-ask', id: 7, target: 'default', project: null, from: 'D:\\archiv', to: 'E:\\neu',
          bytes: Math.round(3.45 * GB), freeBytes: 410 * GB, drive: 'E:', canMove: true, ...f });
        const answers = () => posted.filter(m => m.type === 'archive-folder-answer');
        // Symbolname eines Platzes (Gestaltung C: verglichen wird der Name aus ICONS, nie ein Zeichen im Test).
        const iconName = node => { const g = node ? walk(node, n => n.className.split(' ').includes('wb-icon'))[0] : null;
          return g ? Object.keys(ICONS).find(k => ICONS[k] === g.textContent) ?? null : null; };
        const hiddenIn = (n, top) => { for (let p = n; p && p !== top; p = p.parentNode) if (p.hidden) return true; return false; };
        const reachable = o => walk(o, n => (n.tagName === 'BUTTON' || n.tagName === 'INPUT') && n.disabled !== true && !hiddenIn(n, o));

        """;

    private static void Check(string body) =>
        JsModule.Load("archive-dialogs.js", "archive-page.js", "bridge.js", "archive-format.js", "icons.js")
            .Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + body);

    [Fact]
    public void Packen_ist_ohne_gueltige_Vorschau_gesperrt() => Check("""
        const d = createPackDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('pack');
        const from = document.getElementById('ar-pack-from'), to = document.getElementById('ar-pack-to');
        const packButton = buttonByText(o, 'Packen');
        eq([o.hidden, packButton.disabled, document.activeElement === from], [false, true, true], 'offen, Packen gesperrt, Fokus im Feld „von“');
        setDay(from, '2026-10-01');
        eq(packButton.disabled, true, 'nur „von“: gesperrt');
        setDay(to, '2026-10-31');
        eq([packButton.disabled, count('archive-pack-preview')], [true, 0], 'noch keine Vorschau: gesperrt, nichts vor Ablauf der 300 ms');
        advance(PREVIEW_DELAY_MS);
        eq(last('archive-pack-preview'), { type: 'archive-pack-preview', from: '2026-10-01', to: '2026-10-31' }, 'Vorschau nach 300 ms');
        eq(packButton.disabled, true, 'bis zur Antwort gesperrt');
        d.update(pv('2026-10-01', '2026-10-31'));
        eq(packButton.disabled, false, 'gültige, passende Vorschau: frei');
        eq(text(o, 'ar-dialog__status').includes('412 Sitzungen'), true, 'Zahl der Sitzungen in der Vorschau');
        eq(text(o, 'ar-dialog__status').includes('1,2 GB → etwa 409 MB gepackt'), true, 'Größe und Schätzung');
        // refusal sperrt und steht als Hinweis
        setDay(to, '2026-10-30');
        advance(PREVIEW_DELAY_MS);
        d.update(pv('2026-10-01', '2026-10-30', { sessions: 0, refusal: 'Der Zeitraum reicht bis heute.' }));
        eq([packButton.disabled, text(o, 'ar-dialog__status')], [true, 'Der Zeitraum reicht bis heute.'], 'Verweigerung als Hinweis, Packen gesperrt');
        // von nach bis: nichts anfragen
        const before = count('archive-pack-preview');
        setDay(from, '2026-11-05');
        advance(1000);
        eq([count('archive-pack-preview'), packButton.disabled, text(o, 'ar-dialog__status')], [before, true, '„Von“ liegt nach „bis“.'], 'von nach bis: keine Anfrage');
        packButton.click();
        eq(count('archive-pack'), 0, 'gesperrtes Packen sendet nichts');
        """);

    [Fact]
    public void Vorschau_wird_gebuendelt_und_veraltete_Antworten_fallen_weg() => Check("""
        const d = createPackDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('pack');
        const from = document.getElementById('ar-pack-from'), to = document.getElementById('ar-pack-to');
        setDay(from, '2026-10-01');
        setDay(to, '2026-10-05');
        advance(200);
        setDay(to, '2026-10-06');
        advance(200);
        setDay(to, '2026-10-07');
        eq(count('archive-pack-preview'), 0, 'Änderungen innerhalb von 300 ms senden nichts');
        advance(PREVIEW_DELAY_MS - 1);
        eq(count('archive-pack-preview'), 0, 'noch nicht');
        advance(1);
        eq(posted.filter(m => m.type === 'archive-pack-preview'), [{ type: 'archive-pack-preview', from: '2026-10-01', to: '2026-10-07' }], 'genau eine Anfrage mit dem letzten Stand');
        d.update(pv('2026-10-01', '2026-10-05'));
        eq(buttonByText(o, 'Packen').disabled, true, 'Antwort zu einem älteren Zeitraum: verworfen');
        d.update(pv('2026-10-01', '2026-10-07'));
        eq(buttonByText(o, 'Packen').disabled, false, 'passende Antwort gilt');
        setDay(to, '2026-10-08');
        eq(buttonByText(o, 'Packen').disabled, true, 'jede Änderung sperrt wieder');
        d.update(pv('2026-10-01', '2026-10-07'));
        eq(buttonByText(o, 'Packen').disabled, true, 'späte Antwort zum alten Zeitraum bleibt wirkungslos');
        """);

    [Fact]
    public void Abbrechen_schickt_archive_pack_cancel() => Check("""
        let state = null;
        const d = createPackDialog(root, { send, onClosed, getState: () => state });
        d.open(trigger);
        const o = overlayOf('pack');
        const from = document.getElementById('ar-pack-from'), to = document.getElementById('ar-pack-to');
        setDay(from, '2026-10-01'); setDay(to, '2026-10-31');
        advance(PREVIEW_DELAY_MS);
        d.update(pv('2026-10-01', '2026-10-31'));
        const cancel = buttonByText(o, 'Abbrechen');
        eq(cancel.hidden, true, 'ohne Lauf kein Abbrechen');
        buttonByText(o, 'Packen').click();
        eq(last('archive-pack'), { type: 'archive-pack', from: '2026-10-01', to: '2026-10-31' }, 'Packen sendet von und bis');
        eq([cancel.hidden, buttonByText(o, 'Packen').disabled, from.disabled, to.disabled], [false, true, true, true], 'Lauf: Abbrechen da, Eingaben gesperrt');
        state = { type: 'archive-state', phase: 'pack', done: 40, total: 100 };
        d.update(state);
        eq(text(o, 'ar-dialog__progress'), 'Packen (40 %)', 'Fortschritt aus archive-state');
        cancel.click();
        eq(count('archive-pack-cancel'), 1, 'archive-pack-cancel');
        cancel.click();
        eq(count('archive-pack-cancel'), 1, 'nur einmal');
        eq(text(o, 'ar-dialog__progress'), 'Wird abgebrochen …', 'Hinweis nach dem Abbrechen');
        d.update(packed({ result: { zips: [], sessions: 0, zipBytes: 0, cancelled: true, leftovers: 0, error: null } }));
        eq([cancel.hidden, from.disabled, text(o, 'ar-dialog__line')], [true, false, 'Abgebrochen – alles bleibt beim Alten.'], 'Ergebnis „abgebrochen“, Eingaben frei');
        """);

    [Fact]
    public void Ergebnis_zeigt_Zips_Sitzungen_und_Reste_oder_den_Fehler() => Check("""
        const d = createPackDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('pack');
        const from = document.getElementById('ar-pack-from'), to = document.getElementById('ar-pack-to');
        setDay(from, '2026-10-01'); setDay(to, '2026-10-31');
        advance(PREVIEW_DELAY_MS);
        d.update(pv('2026-10-01', '2026-10-31'));
        buttonByText(o, 'Packen').click();
        d.update(packed({ result: { zips: ['D:\\a\\gepackt\\archiv-2026-10-01_2026-10-31.zip', 'E:\\b\\gepackt\\archiv-2026-10-01_2026-10-31.zip'],
          sessions: 412, zipBytes: 429496730, cancelled: false, leftovers: 3, error: null } }));
        eq(text(o, 'ar-dialog__line'), '412 Sitzungen in 2 Zip-Dateien gepackt (409 MB).', 'Zusammenfassung');
        eq(text(o, 'ar-dialog__warn'), '3 Rohkopien ließen sich nicht löschen.', 'Reste sichtbar (R48)');
        eq(byClass(o, 'ar-dialog__zip').map(n => n.textContent), ['D:\\a\\gepackt\\archiv-2026-10-01_2026-10-31.zip', 'E:\\b\\gepackt\\archiv-2026-10-01_2026-10-31.zip'], 'Zips als Text');
        eq(buttonByText(o, 'Packen').disabled, true, 'nach dem Packen erst nach neuer Eingabe wieder frei');
        setDay(to, '2026-10-30');
        advance(PREVIEW_DELAY_MS);
        d.update(pv('2026-10-01', '2026-10-30'));
        buttonByText(o, 'Packen').click();
        d.update(packed({ result: { zips: [], sessions: 0, zipBytes: 0, cancelled: false, leftovers: 0, error: 'Zu wenig Platz: <b>x</b>' } }));
        eq(text(o, 'ar-dialog__warn'), 'Zu wenig Platz: <b>x</b>', 'Fehler als Text, kein Markup');
        eq(byClass(o, 'ar-dialog__zip').length, 0, 'keine Zips bei Fehler');
        """);

    [Fact]
    public void Gepackte_Archive_oeffnen_ein_Eintrag_oder_andere_Datei() => Check("""
        let known = packed({ archives: null });
        const d = createPackedList(root, { send, onClosed, getPacked: () => known });
        d.open(trigger);
        const o = overlayOf('packed');
        eq([count('archive-packed-list'), text(o, 'ar-dialog__status')], [1, 'Liste wird geholt …'], 'beim Öffnen die Liste holen');
        d.update(packed({ archives: [zip('archiv-2026-10-01_2026-10-31.zip'), zip('archiv-2026-09-01_2026-09-30.zip', { from: '2026-09-01', to: '2026-09-30', bytes: 52428800 })],
          current: { name: 'archiv-2026-09-01_2026-09-30.zip', from: '2026-09-01', to: '2026-09-30' } }));
        const entries = byClass(o, 'ar-entry');
        eq(entries.map(e => e.dataset.path), ['D:\\archiv\\gepackt\\archiv-2026-10-01_2026-10-31.zip', 'D:\\archiv\\gepackt\\archiv-2026-09-01_2026-09-30.zip'], 'ein Eintrag je Zip');
        eq(entries[0].textContent.includes('archiv-2026-10-01_2026-10-31.zip'), true, 'Name');
        eq(text(o, 'ar-entry__meta'), '01.10.2026–31.10.2026 · 1,2 GB · D:\\archiv', 'Zeitraum, Größe und Ort');
        eq(entries[1].textContent.includes('geöffnet'), true, 'der geöffnete ist gekennzeichnet');
        eq(document.activeElement === entries[0], true, 'Fokus auf dem ersten Eintrag');
        entries[1].click();
        eq(last('archive-open-packed'), { type: 'archive-open-packed', path: 'D:\\archiv\\gepackt\\archiv-2026-09-01_2026-09-30.zip' }, 'Eintrag öffnet mit path');
        eq([d.isOpen(), document.activeElement === trigger], [false, true], 'Dialog zu, Fokus zurück an den Auslöser');
        d.open(trigger);
        buttonByText(o, 'Andere Datei …').click();
        eq(last('archive-open-packed'), { type: 'archive-open-packed' }, '„Andere Datei …“ ohne path');
        d.open(trigger);
        d.update(packed({ archives: [] }));
        eq(text(o, 'ar-dialog__status').startsWith('Keine gepackten Archive'), true, 'leere Liste');
        """);

    [Fact]
    public void Gepackte_Archive_Pfeiltasten_und_bekannte_Liste() => Check("""
        const known = packed({ archives: [zip('a.zip'), zip('b.zip'), zip('c.zip')] });
        const d = createPackedList(root, { send, onClosed, getPacked: () => known });
        d.open(trigger);
        const o = overlayOf('packed');
        const entries = byClass(o, 'ar-entry');
        eq(entries.length, 3, 'bekannte Liste sofort da');
        press(entries[0], 'ArrowDown');
        press(document.activeElement, 'ArrowDown');
        eq(document.activeElement === entries[2], true, '↓ ↓ → dritter Eintrag');
        press(document.activeElement, 'Home');
        eq(document.activeElement === entries[0], true, 'Pos1');
        press(document.activeElement, 'End');
        eq(document.activeElement === entries[2], true, 'Ende');
        """);

    [Fact]
    public void Ablageorte_zeigen_Projekte_und_freien_Platz() => Check("""
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        eq(count('archive-locations'), 1, 'beim Öffnen die Orte holen');
        d.update(locs());
        const rows = byClass(o, 'ar-loc');
        eq(rows.map(r => r.getAttribute('aria-label')), ['Standardort', 'Projekt F:\\Projekte\\Alpha', 'Früherer Ort'], 'Standardort, Projekt, früherer Ort');
        eq(rows.map(r => text(r, 'ar-loc__label')), [null, 'F:\\Projekte\\Alpha', null], 'nur die Zeile eines Projekts nennt das Projekt');
        eq(rows.map(r => text(r, 'ar-loc__folder')), ['D:\\archiv', 'E:\\alpha-archiv', 'C:\\alt'], 'Ordner');
        eq(text(rows[0], 'ar-loc__meta'), 'läuft · 3 GB · 412 Sitzungen · 20 GB frei auf D:', 'Zustand, Größe, Sitzungen und freier Platz des Standardorts');
        eq(text(rows[1], 'ar-loc__meta'), 'läuft · 3 GB · 412 Sitzungen · 20 GB frei auf D:', 'ebenso beim Projekt');
        eq(text(rows[2], 'ar-loc__meta'), 'nur lesend · 3 GB · 412 Sitzungen · freier Platz unbekannt', 'früherer Ort ohne Zahl für den Platz');
        eq(rows.map(r => iconName(one(r, 'ar-loc__icon'))), ['check', 'check', 'info'], 'Symbolnamen der Zustände');
        eq(rows.map(r => buttons(r).map(b => b.textContent)), [['Ändern …'], ['Ändern …', 'Entfernen'], []], 'Knöpfe: frühere Orte nur lesend, kein Zusammenführen (R76)');
        eq(buttonByText(o, 'Projekt hinzufügen …') !== null, true, 'Projekt hinzufügen');
        eq(o.textContent.includes('Zusammenführen'), false, 'kein Angebot zum Zusammenführen');
        d.update(locs({ projects: [loc('F:\\P', 'E:\\neu', { hasArchive: false, bytes: 0, sessions: null, freeBytes: null })] }));
        eq(text(byClass(o, 'ar-loc')[1], 'ar-loc__meta'), 'läuft · noch kein Archiv · freier Platz unbekannt', 'Projekt ohne Archiv');
        d.update(locs({ projects: [], former: [] }));
        eq([byClass(o, 'ar-loc').length, byClass(o, 'ar-locs__none').map(n => n.textContent)], [1, ['(keine)', '(keine)']], 'ohne Projekte und frühere Orte „(keine)“');
        """);

    [Fact]
    public void Drei_Abschnitte_mit_Info_Knopf() => Check("""
        // AS11: „ⓘ“ neben jeder Überschrift klappt einen Erklärsatz auf (aria-expanded, aria-controls, Name „Erklärung: …“, Symbol info).
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        d.update(locs());
        const o = overlayOf('locations');
        eq(byClass(o, 'ar-locs__title').map(n => n.textContent), ['Standardort', 'Projekte mit eigenem Ort', 'Frühere Orte'], 'drei Abschnitte');
        eq(text(o, 'ar-locs__note'), '(nur lesend, bleiben durchsuchbar)', 'Zusatz der früheren Orte');
        const infos = walk(o, n => n.tagName === 'BUTTON' && n.getAttribute('aria-expanded') === 'false');
        eq(infos.length, 3, 'drei Knöpfe „ⓘ“, alle zu');
        eq(infos.map(b => b.getAttribute('aria-label')), ['Erklärung: Standardort', 'Erklärung: Projekte mit eigenem Ort', 'Erklärung: Frühere Orte'], 'Namen');
        eq(infos.map(b => iconName(b)), ['info', 'info', 'info'], 'Symbol info');
        const explain = b => document.getElementById(b.getAttribute('aria-controls'));
        eq(infos.map(b => explain(b).tagName), ['P', 'P', 'P'], 'aria-controls zeigt auf den Satz');
        eq(infos.map(b => explain(b).hidden), [true, true, true], 'Sätze starten verborgen');
        eq(infos.map(b => explain(b).textContent), [
          'Hier sichert das Cockpit alle Gespräche, die keinem Projekt mit eigenem Ort gehören – je Projekt in einem Unterordner. Die Suche findet alles, was hier liegt. „Ändern …“ fragt, ob das bisherige Archiv mitkommt.',
          'Gespräche aus diesem Projektordner, auch aus seinen Unterordnern, liegen nur an seinem eigenen Ort. Die Suche findet sie zusammen mit allen anderen.',
          'Hier lag das Archiv früher. Das Cockpit legt dort nichts Neues ab; die Suche findet aber weiter alles, was dort liegt.'], 'Erklärsätze wörtlich');
        infos[0].click();
        eq([infos[0].getAttribute('aria-expanded'), explain(infos[0]).hidden], ['true', false], 'Klick klappt auf');
        infos[0].click();
        eq([infos[0].getAttribute('aria-expanded'), explain(infos[0]).hidden], ['false', true], 'Klick klappt zu');
        infos[2].focus();
        const e = press(infos[2], 'Enter');
        eq([infos[2].getAttribute('aria-expanded'), explain(infos[2]).hidden, e.defaultPrevented], ['true', false, true], 'Enter wie Klick');
        d.update(locs({ projects: [] }));
        eq([infos[2].isConnected, explain(infos[2]).hidden, document.activeElement === infos[2]], [true, false, true], 'neue Liste: Satz bleibt offen, Fokus am Knopf');
        """);

    [Fact]
    public void Standardort_ohne_Vorschlag_Wort() => Check("""
        // AS10: „(Vorschlag)“ und „noch nicht gewählt“ entfallen; das Häkchen ebenso (AS7).
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        const std = 'C:\\Users\\o\\AppData\\Local\\ClaudeCockpit\\archiv';
        for (const state of ['pending', 'noRoom', 'running', 'off', 'paused', 'invalid', 'notSetUp']) {
          d.update(locs({ auto: true, folder: loc(null, std, { hasArchive: false, bytes: 0, sessions: null, state }),
            room: state === 'noRoom' ? { drive: 'C:', freeBytes: 6.25 * GB, neededBytes: 17 * GB } : null }));
          eq([state, o.textContent.includes('Vorschlag'), o.textContent.includes('noch nicht gewählt'), o.textContent.includes('Vorhandene Kopien dorthin verschieben')],
            [state, false, false, false], 'kein Wort vom Vorschlag');
          eq(text(byClass(o, 'ar-loc')[0], 'ar-loc__folder'), std, 'der Ordner, der gilt');
        }
        d.update(locs({ auto: true, folder: loc(null, std, { hasArchive: false, bytes: 0, sessions: null, state: 'pending', freeBytes: 38 * GB + 5, drive: 'C:' }) }));
        eq([text(byClass(o, 'ar-loc')[0], 'ar-loc__meta'), iconName(one(byClass(o, 'ar-loc')[0], 'ar-loc__icon'))], ['wird eingerichtet · 38 GB frei auf C:', 'pending'],
          'erster Lauf: wird eingerichtet, mit freiem Platz');
        """);

    [Fact]
    public void Standardort_nicht_eingerichtet() => Check("""
        // Fix (Klein 1): Richtet dieses Cockpit den Standardort nicht ein (Prüf-Option, freier Platz unbekannt),
        // steht „nicht eingerichtet“ statt „wird eingerichtet“, Symbol info, und „ⓘ“ des Standardorts nennt den Grund.
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        const std = 'C:\\Users\\o\\AppData\\Local\\ClaudeCockpit\\archiv';
        const general = 'Hier sichert das Cockpit alle Gespräche, die keinem Projekt mit eigenem Ort gehören – je Projekt in einem Unterordner. Die Suche findet alles, was hier liegt. „Ändern …“ fragt, ob das bisherige Archiv mitkommt.';
        const why = 'Dieses Cockpit richtet den Standardort nicht selbst ein – etwa weil es mit einer Prüf-Option läuft, der freie Platz unbekannt ist oder es noch keine Gespräche von Claude gibt.';
        const info = () => walk(o, n => n.tagName === 'BUTTON' && n.getAttribute('aria-label') === 'Erklärung: Standardort')[0];
        const explain = () => document.getElementById(info().getAttribute('aria-controls'));
        d.update(locs({ auto: true, folder: loc(null, std, { hasArchive: false, bytes: 0, sessions: null, state: 'notSetUp', freeBytes: 38 * GB + 5, drive: 'C:' }) }));
        const row = byClass(o, 'ar-loc')[0];
        eq([text(row, 'ar-loc__meta'), iconName(one(row, 'ar-loc__icon')), one(row, 'ar-loc__state').dataset.state, one(row, 'ar-loc__state').dataset.warn],
          ['nicht eingerichtet · 38 GB frei auf C:', 'info', 'notSetUp', 'false'], 'Zustand, Symbol, keine Warnung');
        eq(o.textContent.includes('wird eingerichtet'), false, 'kein „wird eingerichtet“');
        eq(explain().textContent, `${general} ${why}`, 'Erklärsatz mit dem Grund');
        eq(explain().hidden, true, 'startet verborgen');
        info().click();
        eq(explain().hidden, false, '„ⓘ“ klappt auf');
        d.update(locs({ auto: true, folder: loc(null, std, { hasArchive: false, bytes: 0, sessions: null, state: 'pending', freeBytes: 38 * GB + 5, drive: 'C:' }) }));
        eq([explain().textContent, explain().hidden], [general, false], 'wird eingerichtet: nur der allgemeine Satz, bleibt offen');
        """);

    [Fact]
    public void Standardort_Zustand_und_Zahlen() => Check("""
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        d.update(locs({ folder: loc(null, 'C:\\Users\\o\\AppData\\Local\\ClaudeCockpit\\archiv', { bytes: Math.round(3.45 * GB), sessions: 412, freeBytes: 61 * GB, drive: 'C:' }) }));
        const row = byClass(o, 'ar-loc')[0];
        eq(text(row, 'ar-loc__meta'), 'läuft · 3,4 GB · 412 Sitzungen · 61 GB frei auf C:', 'eine Zeile: Zustand · Größe · Sitzungen · frei (Skizze 6.3)');
        eq([iconName(one(row, 'ar-loc__icon')), one(row, 'ar-loc__state').dataset.state, one(row, 'ar-loc__state').dataset.warn], ['check', 'running', 'false'], 'Symbol check, Zustand');
        eq(one(row, 'ar-loc__icon').getAttribute('aria-hidden') === 'true' || one(one(row, 'ar-loc__icon'), 'wb-icon').getAttribute('aria-hidden') === 'true', true, 'Symbol aria-hidden');
        d.update(locs({ folder: loc(null, 'C:\\a', { sessions: 1, state: 'paused', freeBytes: GB, drive: 'C:' }) }));
        const r2 = byClass(o, 'ar-loc')[0];
        eq([text(r2, 'ar-loc__meta'), iconName(one(r2, 'ar-loc__icon')), one(r2, 'ar-loc__state').dataset.warn], ['angehalten: wenig Platz · 3 GB · 1 Sitzung · 1 GB frei auf C:', 'warn', 'true'],
          'angehalten, Einzahl');
        d.update(locs({ enabled: false, folder: loc(null, 'C:\\a', { state: 'off' }) }));
        eq([text(byClass(o, 'ar-loc')[0], 'ar-loc__meta').startsWith('ausgeschaltet · '), iconName(one(byClass(o, 'ar-loc')[0], 'ar-loc__icon'))], [true, 'pause'], 'ausgeschaltet');
        """);

    [Fact]
    public void Zu_wenig_Platz_Zustand() => Check("""
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        const room = { drive: 'C:', freeBytes: 6.25 * GB, neededBytes: 17 * GB };
        d.update(locs({ auto: true, room, folder: loc(null, 'C:\\std', { hasArchive: false, bytes: 0, sessions: null, freeBytes: 6.25 * GB, drive: 'C:', state: 'noRoom' }) }));
        const row = byClass(o, 'ar-loc')[0];
        eq([text(row, 'ar-loc__meta'), iconName(one(row, 'ar-loc__icon')), one(row, 'ar-loc__state').dataset.warn],
          ['nicht eingerichtet: zu wenig Platz · 6,2 GB frei auf C:', 'warn', 'true'], 'Zustand noRoom mit Symbol warn');
        eq(text(row, 'ar-loc__room'), roomText(room), 'darunter der Satz AS5 mit dem nötigen Platz');
        eq(buttons(row).map(b => b.textContent), ['Ändern …'], 'anderen Ordner wählen über „Ändern …“');
        d.update(locs());
        eq(byClass(o, 'ar-loc__room').length, 0, 'ohne room kein Satz');
        // Ruling nach Task 4: ungültiger archive.folder als Rohwert, Zustand invalid, ohne Größe, frei und Laufwerk.
        d.update(locs({ folder: { project: null, folder: '\\\\server\\archiv', hasArchive: false, bytes: null, sessions: null, freeBytes: null, drive: null, state: 'invalid' } }));
        const bad = byClass(o, 'ar-loc')[0];
        eq([text(bad, 'ar-loc__folder'), text(bad, 'ar-loc__meta'), iconName(one(bad, 'ar-loc__icon'))], ['\\\\server\\archiv', 'ungültiger Ordner – bitte neu wählen', 'warn'], 'ungültiger Ordner');
        """);

    [Fact]
    public void Kein_Haekchen_mehr() => Check("""
        // AS7: statt „Vorhandene Kopien dorthin verschieben“ fragt der Host nach der Ordnerwahl; „Ändern …“ sendet kein move.
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        d.update(locs());
        eq([document.getElementById('ar-loc-move'), walk(o, n => n.tagName === 'INPUT').length], [null, 0], 'kein Häkchen');
        const rows = () => byClass(o, 'ar-loc');
        buttonByText(rows()[0], 'Ändern …').click();
        eq(last('archive-choose-folder'), { type: 'archive-choose-folder', target: 'default' }, 'Standardort ändern ohne move');
        buttonByText(rows()[1], 'Ändern …').click();
        eq(last('archive-choose-folder'), { type: 'archive-choose-folder', target: 'project', project: 'F:\\Projekte\\Alpha' }, 'Projekt ändern ohne move');
        eq(posted.filter(m => m.type === 'archive-choose-folder').some(m => 'move' in m), false, 'nie ein Feld move');
        """);

    [Fact]
    public void Frage_erscheint_mit_Fokus_auf_Ja() => Check("""
        focusEvents = true;
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        d.update(locs());
        const o = overlayOf('locations');
        const change = buttonByText(byClass(o, 'ar-loc')[0], 'Ändern …');
        change.focus();
        change.click();
        d.update(askMsg());
        const q = byClass(o, 'ar-ask')[0];
        eq([q.hidden, q.getAttribute('role'), q.getAttribute('aria-labelledby') === one(q, 'ar-ask__title').id, q.getAttribute('aria-describedby') === one(q, 'ar-ask__text').id],
          [false, 'alertdialog', true, true], 'eigene Ebene im Dialog');
        eq(text(q, 'ar-ask__title'), 'Bisheriges Archiv (3,4 GB) in den neuen Ordner mitnehmen?', 'Titel mit Größe');
        eq(text(q, 'ar-ask__text'), 'Am Ziel sind 410 GB frei. Es wird kopiert, geprüft und erst danach am alten Ort entfernt.', 'Satz mit freiem Platz');
        eq(text(q, 'ar-ask__hint'), 'Nein: Neue Kopien gehen in den neuen Ordner, das bisherige Archiv bleibt als früherer Ort durchsuchbar.', 'Zusatz unter den Knöpfen');
        eq(buttons(q).map(b => b.textContent), ['Ja', 'Nein', 'Abbrechen'], 'drei Knöpfe');
        eq(document.activeElement === buttonByText(q, 'Ja'), true, 'Fokus auf „Ja“');
        // Ruling (c): modal – „Ändern …“, „Projekt hinzufügen …“, „Entfernen“ sind nicht erreichbar, Tab bleibt in der Frage.
        eq(reachable(o).map(b => b.textContent), ['Ja', 'Nein', 'Abbrechen'], 'nur die Knöpfe der Frage');
        const ja = buttonByText(q, 'Ja'), abbrechen = buttonByText(q, 'Abbrechen');
        abbrechen.focus();
        const t = press(abbrechen, 'Tab');
        eq([document.activeElement === ja, t.defaultPrevented], [true, true], 'Tab am Ende → „Ja“');
        const s = press(ja, 'Tab', { shiftKey: true });
        eq([document.activeElement === abbrechen, s.defaultPrevented], [true, true], 'Umschalt+Tab am Anfang → „Abbrechen“');
        trigger.focus();
        eq(q.contains(document.activeElement), true, 'Fokus von außen kommt in die Frage zurück');
        eq(answers(), [], 'noch keine Antwort');
        """);

    [Fact]
    public void Frage_Ja_gesperrt_Fokus_auf_Nein() => Check("""
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        d.update(locs());
        const o = overlayOf('locations');
        d.update(askMsg({ freeBytes: 4 * GB, canMove: false }));
        const q = byClass(o, 'ar-ask')[0];
        const reason = 'Am Ziel sind nur 4 GB frei; zum Mitnehmen braucht es etwa 5,4 GB. Mit „Nein“ bleibt das bisherige Archiv als früherer Ort durchsuchbar.';
        const ja = buttonByText(q, 'Ja');
        eq([ja.disabled, ja.getAttribute('title'), text(q, 'ar-ask__text')], [true, reason, reason], '„Ja“ gesperrt, Grund im Titel und im Satz');
        eq(document.activeElement === buttonByText(q, 'Nein'), true, 'Fokus auf „Nein“');
        eq(reachable(o).map(b => b.textContent), ['Nein', 'Abbrechen'], 'gesperrtes „Ja“ nicht erreichbar');
        ja.click();
        eq(answers(), [], 'gesperrtes „Ja“ sendet nichts');
        d.update(askMsg({ id: 8 }));
        eq([buttonByText(q, 'Ja').disabled, buttonByText(q, 'Ja').getAttribute('title')], [false, null], 'neue Frage mit Platz: „Ja“ wieder frei, ohne Titel');
        """);

    [Theory]
    [InlineData("Ja", "move")]
    [InlineData("Nein", "keep")]
    [InlineData("Abbrechen", "cancel")]
    public void Frage_Antworten(string label, string choice) => Check($$"""
        let state = { phase: 'idle' };
        const d = createLocationsDialog(root, { send, onClosed, getState: () => state });
        d.open(trigger);
        d.update(locs());
        const o = overlayOf('locations');
        const change = buttonByText(byClass(o, 'ar-loc')[0], 'Ändern …');
        change.focus();
        change.click();
        d.update(askMsg());
        const q = byClass(o, 'ar-ask')[0];
        const b = buttonByText(q, '{{label}}');
        b.click();
        eq(answers(), [{ type: 'archive-folder-answer', id: 7, choice: '{{choice}}' }], 'genau eine Antwort mit id und choice');
        eq([q.hidden, d.isOpen(), o.hidden], [true, true, false], 'Frage weg, Dialog „Ablageorte“ bleibt offen');
        eq(document.activeElement === change, true, 'Fokus zurück an „Ändern …“');
        b.click();
        press(b, 'Enter');
        eq(answers().length, 1, 'nie ein zweites Mal');
        eq(reachable(o).some(n => n.textContent === 'Projekt hinzufügen …'), true, 'Liste wieder erreichbar');
        state = { type: 'archive-state', phase: 'move', done: 10, total: 100 };
        d.update(state);
        eq(text(o, 'ar-dialog__progress'), 'Verschieben (10 %)', 'danach Fortschritt aus archive-state wie heute');
        """);

    [Fact]
    public void Frage_Esc_ist_Abbrechen() => Check("""
        const outer = [];
        document.addEventListener('keydown', ev => outer.push(ev.key));
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        d.update(locs());
        const o = overlayOf('locations');
        d.update(askMsg());
        const q = byClass(o, 'ar-ask')[0];
        const e = press(document.activeElement, 'Escape');
        eq([answers(), e.defaultPrevented, outer], [[{ type: 'archive-folder-answer', id: 7, choice: 'cancel' }], true, []], 'Esc = „Abbrechen“');
        eq([q.hidden, d.isOpen(), o.hidden], [true, true, false], 'Esc schließt nur die Frage');
        d.update(askMsg({ id: 9 }));
        press(document.activeElement, 'Escape', { repeat: true });
        eq([answers().length, q.hidden], [1, false], 'eine Wiederholung antwortet nicht');
        press(document.activeElement, 'Escape');
        press(document.activeElement, 'Escape');
        eq([answers().map(a => a.id), d.isOpen()], [[7, 9], false], 'das zweite Esc schließt danach den Dialog, ohne weitere Antwort');
        """);

    [Fact]
    public void Frage_oeffnet_Dialog_wenn_zu() => Check("""
        const d = createLocationsDialog(root, { send, onClosed });
        trigger.focus();
        d.update(askMsg({ target: 'project', project: 'F:\\Projekte\\Alpha', from: 'E:\\alpha-archiv', to: 'G:\\alpha' }));
        const o = overlayOf('locations');
        const q = byClass(o, 'ar-ask')[0];
        eq([d.isOpen(), o.hidden, q.hidden, document.activeElement === buttonByText(q, 'Ja')], [true, false, false, true], 'Dialog offen mit Frage, Fokus auf „Ja“');
        eq(count('archive-locations'), 1, 'die Orte werden geholt');
        d.update(locs());
        eq([q.hidden, document.activeElement === buttonByText(q, 'Ja')], [false, true], 'die Liste dahinter nimmt die Frage nicht weg');
        buttonByText(q, 'Nein').click();
        eq(answers(), [{ type: 'archive-folder-answer', id: 7, choice: 'keep' }], 'Antwort');
        eq(document.activeElement === buttonByText(byClass(o, 'ar-loc')[1], 'Ändern …'), true, 'Fokus an „Ändern …“ des Projekts der Frage');
        d.close();
        eq(document.activeElement === trigger, true, 'danach an den Auslöser');
        // Ungültige Fragen fallen weg.
        d.update(askMsg({ id: 0 }));
        d.update(askMsg({ id: 'x' }));
        eq([d.isOpen(), answers().length], [false, 1], 'Kennung keine ganze Zahl > 0: nichts');
        """);

    [Fact]
    public void Frage_Fokus_nach_neuer_Liste() => Check("""
        // Kommt während der Frage eine neue Liste (Zeilen neu gebaut), geht der Fokus danach an „Ändern …“ desselben Orts der neuen Liste.
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        d.update(locs());
        const o = overlayOf('locations');
        const old = buttonByText(byClass(o, 'ar-loc')[0], 'Ändern …');
        old.focus();
        old.click();
        d.update(askMsg());
        d.update(locs({ folder: loc(null, 'D:\\archiv', { sessions: 413 }) }));
        const fresh = buttonByText(byClass(o, 'ar-loc')[0], 'Ändern …');
        eq([old.isConnected, fresh === old, byClass(o, 'ar-ask')[0].hidden], [false, false, false], 'Zeilen neu gebaut, Frage bleibt');
        buttonByText(byClass(o, 'ar-ask')[0], 'Abbrechen').click();
        eq([answers().map(a => a.choice), document.activeElement === fresh], [['cancel'], true], 'Fokus an „Ändern …“ der neuen Zeile');
        """);

    [Fact]
    public void Frage_Groesse_unbekannt() => Check("""
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        d.update(askMsg({ bytes: null, freeBytes: null, drive: null }));
        const q = byClass(o, 'ar-ask')[0];
        eq([text(q, 'ar-ask__title'), text(q, 'ar-ask__text')],
          ['Bisheriges Archiv in den neuen Ordner mitnehmen?', 'Der freie Platz am Ziel ist unbekannt. Es wird kopiert, geprüft und erst danach am alten Ort entfernt.'],
          'ohne Größe und ohne freien Platz');
        eq(buttonByText(q, 'Ja').disabled, false, '„Ja“ frei');
        """);

    [Fact]
    public void Neue_Frage_ersetzt_die_angezeigte() => Check("""
        // Ruling (c) nach dem Review von Task 5: nur die neueste Kennung gilt.
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        d.update(askMsg());
        d.update(askMsg({ id: 8, bytes: 2 * GB }));
        const q = byClass(o, 'ar-ask');
        eq([q.length, text(q[0], 'ar-ask__title'), document.activeElement === buttonByText(q[0], 'Ja')],
          [1, 'Bisheriges Archiv (2 GB) in den neuen Ordner mitnehmen?', true], 'eine Frage, die neueste');
        buttonByText(q[0], 'Nein').click();
        eq(answers(), [{ type: 'archive-folder-answer', id: 8, choice: 'keep' }], 'nur die neueste antwortet');
        d.update(askMsg({ id: 10 }));
        d.close();
        eq(answers().map(a => [a.id, a.choice]), [[8, 'keep'], [10, 'cancel']], 'Schließen mit offener Frage = „Abbrechen“');
        """);

    [Fact]
    public void Ablageorte_senden_Aendern_Hinzufuegen_Entfernen() => Check("""
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        d.update(locs());
        const rows = () => byClass(o, 'ar-loc');
        buttonByText(rows()[0], 'Ändern …').click();
        eq(last('archive-choose-folder'), { type: 'archive-choose-folder', target: 'default' }, 'Standardort ändern');
        buttonByText(rows()[1], 'Ändern …').click();
        eq(last('archive-choose-folder'), { type: 'archive-choose-folder', target: 'project', project: 'F:\\Projekte\\Alpha' }, 'Projekt ändern');
        buttonByText(o, 'Projekt hinzufügen …').click();
        eq(last('archive-choose-folder'), { type: 'archive-choose-folder', target: 'project-new' }, 'Projekt hinzufügen');
        d.update(locs({ projects: [loc('F:\\P', 'E:\\neu', { hasArchive: false })] }));
        buttonByText(rows()[1], 'Entfernen').click();
        eq(last('archive-remove-project'), { type: 'archive-remove-project', path: 'F:\\P' }, 'Entfernen');
        // R85: kein zeitgesteuertes Neuholen nach den Aktionen (der Host schickt die Orte nach config.json selbst)
        const asked = count('archive-locations');
        advance(5000);
        eq(count('archive-locations'), asked, 'kein Neuholen nach Zeit');
        // Pfade aus Nachrichten sind Text
        d.update(locs({ folder: loc(null, '<img src=x onerror=alert(1)>') }));
        eq([byClass(o, 'img').length, walk(o, n => n.tagName === 'IMG').length, text(rows()[0], 'ar-loc__folder')], [0, 0, '<img src=x onerror=alert(1)>'], 'Pfad als Text');
        """);

    [Fact]
    public void Ablageorte_zeigen_den_Fortschritt_des_Verschiebens() => Check("""
        let state = { phase: 'move', done: 50, total: 100 };
        const d = createLocationsDialog(root, { send, onClosed, getState: () => state });
        d.open(trigger);
        const o = overlayOf('locations');
        d.update(locs());
        eq(text(o, 'ar-dialog__progress'), 'Verschieben (50 %)', 'Verschieben mit Fortschritt');
        state = { phase: 'idle' };
        d.update({ type: 'archive-state', phase: 'idle' });
        eq(byClass(o, 'ar-dialog__progress')[0].hidden, true, 'danach verborgen');
        d.update(locs({ enabled: false }));
        eq(text(o, 'ar-dialog__status').includes('ausgeschaltet'), true, 'Hinweis bei ausgeschalteter Übernahme');
        """);

    [Fact]
    public void Esc_schliesst_nur_den_Dialog() => Check("""
        const outer = [];
        document.addEventListener('keydown', ev => outer.push(ev.key));
        const d = createLocationsDialog(root, { send, onClosed });
        d.open(trigger);
        const o = overlayOf('locations');
        d.update(locs());
        const e = press(document.activeElement, 'Escape');
        eq([d.isOpen(), o.hidden, e.defaultPrevented, outer], [false, true, true, []], 'Esc schließt den Dialog; das Dokument sieht die Taste nicht');
        eq(document.activeElement === trigger, true, 'Fokus zurück an den Auslöser');
        eq(types().includes('command'), false, 'Esc schließt nie das Fenster');
        d.open(trigger);
        press(document.activeElement, 'Escape', { repeat: true });
        eq(d.isOpen(), true, 'eine Wiederholung schließt nicht');
        press(document.activeElement, 'Escape', { shiftKey: true });
        eq(d.isOpen(), true, 'Esc mit Umschalt ebenfalls nicht');
        press(document.activeElement, 'F3');
        eq(outer, [], 'keine Taste erreicht die Seite (F3, Strg+F, …)');
        press(document.activeElement, 'F4', { altKey: true, keyCode: 115 });
        eq(outer, ['F4'], 'Alt+F4 geht durch (das Fenster schließt wie sonst)');
        """);

    [Fact]
    public void Fokus_bleibt_im_Dialog_und_laeuft_an_den_Raendern_rundum() => Check("""
        focusEvents = true;
        const d = createPackedList(root, { send, onClosed, getPacked: () => packed({ archives: [zip('a.zip')] }) });
        d.open(trigger);
        const o = overlayOf('packed');
        const list = buttons(o);
        const order = [byClass(o, 'ar-entry')[0], buttonByText(o, 'Andere Datei …'), buttonByText(o, 'Schließen')];
        eq(list.length === 3 && list.every((b, i) => b === order[i]), true, 'Reihenfolge der Knöpfe');
        order[2].focus();
        const t = press(order[2], 'Tab');
        eq([document.activeElement === order[0], t.defaultPrevented], [true, true], 'Tab am Ende → zum ersten');
        const s = press(order[0], 'Tab', { shiftKey: true });
        eq([document.activeElement === order[2], s.defaultPrevented], [true, true], 'Umschalt+Tab am Anfang → zum letzten');
        order[1].focus();
        const middle = press(order[1], 'Tab');
        eq(middle.defaultPrevented, false, 'dazwischen führt der Browser');
        trigger.focus();
        eq(o.contains(document.activeElement), true, 'Fokus von außen kommt zurück');
        d.close();
        eq([document.activeElement === trigger, closedCalls], [true, 0], 'danach an den Auslöser');
        """);

    [Fact]
    public void Fokus_ohne_Auslöser_geht_an_onClosed() => Check("""
        document.body.focus ? document.body.focus() : null;
        document.activeElement = document.body;
        const d = createPackedList(root, { send, onClosed, getPacked: () => packed({ archives: [] }) });
        d.open(null);
        d.close();
        eq(closedCalls, 1, 'onClosed (die Seite: Suchfeld), wenn kein Auslöser mehr da ist');
        """);

    [Fact]
    public void Einhaengung_in_die_Seite_Menue_Nachrichten_und_Tasten() => Check("""
        const bridge = createBridge(json => posted.push(JSON.parse(json)));
        const ids = ['ar-query', 'ar-project', 'ar-range', 'ar-from', 'ar-to'];
        const field = (tag, id) => { const n = node(tag, id, ''); return n; };
        const q = field('input', 'ar-query'), proj = field('select', 'ar-project'), range = field('select', 'ar-range'), from = field('input', 'ar-from'), to = field('input', 'ar-to');
        range.value = 'all';
        const custom = node('span', 'ar-range-custom'); custom.hidden = true;
        const menuButton = trigger; // Setup legt #ar-menu-button schon an
        const packedEl = node('div', 'ar-packed'); packedEl.hidden = true;
        const pt = node('span', 'ar-packed-text'), pc = node('button', 'ar-packed-close');
        const banners = node('div', 'banners');
        const hint = node('p', 'ar-index-hint'), fh = node('p', 'ar-folder-hint'), ft = node('span', 'ar-folder-text'), fb = node('button', 'ar-folder-button');
        fh.hidden = true;
        fh.append(ft, fb);
        const st = node('p', 'ar-list-status'), sc = node('div', 'ar-list-scroll'), lst = node('ul', 'ar-list');
        const more = node('button', 'ar-more'), std = node('button', 'ar-standard'), sh = node('h2', 'ar-standard-head'), sl = node('ul', 'ar-standard-list');
        const agentBox = node('div', 'ar-agent'), filters = node('div', 'ar-filters'), counter = node('span', 'ar-counter');
        const prev = node('button', 'ar-prev'), next = node('button', 'ar-next'), back = node('button', 'ar-back');
        const empty = node('p', 'ar-empty'), strand = node('ol', 'ar-strand'), files = node('aside', 'ar-files'), foot = node('footer', 'ar-foot');
        const choice = node('div', 'editor-choice');
        const dialogs = root; // Setup legt #ar-dialogs schon an
        for (const n of [q, proj, range, custom, from, to, packedEl, pt, pc, banners, hint, fh, st, sc, lst, more, std, sh, sl, agentBox, filters,
          counter, prev, next, back, empty, strand, files, foot, choice]) document.body.append(n);
        let api = null;
        const page = createArchivePage({ bridge, byId: id => document.getElementById(id), doc: document, win: { addEventListener() {}, getSelection: () => ({ isCollapsed: true, rangeCount: 0 }) },
          startBridge() {}, setTheme() {}, dialogs: a => { api = a; return createArchiveDialogs(a); } });
        page.start();
        eq(api.root === dialogs, true, 'Platz #ar-dialogs');
        menuButton.focus(); // ein Klick im Browser fokussiert den Knopf
        menuButton.click();
        buttonByText(document.getElementById('archive-menu'), 'Zeitraum packen …').click();
        const o = byClass(dialogs, 'ar-dialog--pack')[0];
        eq(o.hidden, false, 'Menü öffnet den Packen-Dialog');
        // Tasten der Seite ruhen: Strg+F geht nicht ins Suchfeld, Alt+F4 doch
        q.value = 'x';
        press(document.activeElement, 'f', { ctrlKey: true });
        eq(document.activeElement === q, false, 'Strg+F im Dialog erreicht die Seite nicht');
        bridge.receive(JSON.stringify(pv('2026-10-01', '2026-10-31')));
        eq(buttonByText(o, 'Packen').disabled, true, 'Nachricht ohne passende Eingabe wirkt nicht');
        press(document.activeElement, 'Escape');
        eq([o.hidden, document.activeElement === menuButton], [true, true], 'Esc: Dialog zu, Fokus am Menüknopf');
        // Zu wenig Platz (AS5, 6.5): „Ordner wählen …“ im Hinweis wählt direkt, ohne Umweg über den Dialog; die Frage AS7 öffnet ihn.
        bridge.receive(JSON.stringify({ type: 'archive-state', room: { drive: 'C:', freeBytes: 6.25 * GB, neededBytes: 17 * GB }, phase: 'idle', space: 'ok' }));
        eq([fh.hidden, ft.textContent], [false, 'Zu wenig Platz für das Archiv auf C: 6,2 GB frei, etwa 17 GB nötig – anderen Ordner wählen'], 'Hinweis mit dem Satz AS5');
        fb.click();
        const lo = byClass(dialogs, 'ar-dialog--locations')[0];
        eq([last('archive-choose-folder'), lo.hidden, posted.filter(m => m.type === 'archive-locations').length],
          [{ type: 'archive-choose-folder', target: 'default' }, true, 0], 'Knopf wählt direkt den Standardort, Dialog bleibt zu');
        bridge.receive(JSON.stringify(askMsg()));
        const ask = byClass(lo, 'ar-ask')[0];
        eq([lo.hidden, ask.hidden, document.activeElement === buttonByText(ask, 'Ja'), posted.filter(m => m.type === 'archive-locations').length], [false, false, true, 1],
          'archive-folder-ask öffnet den Dialog mit der Frage und holt die Orte');
        press(document.activeElement, 'f', { ctrlKey: true });
        eq(document.activeElement === buttonByText(ask, 'Ja'), true, 'Tasten der Seite ruhen während der Frage');
        buttonByText(ask, 'Nein').click();
        eq(last('archive-folder-answer'), { type: 'archive-folder-answer', id: 7, choice: 'keep' }, 'Antwort über die Bridge');
        bridge.receive(JSON.stringify(locs()));
        eq(byClass(lo, 'ar-loc').length, 3, 'archive-locations-list kommt im Dialog an');
        // Gepackte Archive: Handschlag mit archives null, dann die Liste
        menuButton.click();
        buttonByText(document.getElementById('archive-menu'), 'Gepacktes Archiv öffnen …').click();
        eq([lo.hidden, byClass(dialogs, 'ar-dialog--packed')[0].hidden], [true, false], 'ein Dialog zur Zeit');
        bridge.receive(JSON.stringify(packed({ archives: [zip('a.zip')] })));
        eq(byClass(dialogs, 'ar-entry').length, 1, 'archive-packed füllt die Liste');
        eq(posted.filter(m => m.type === 'log').length, 0, 'keine Fehler im Protokoll');
        """);

    // ---------- Englisch ----------

    private const string EnUs = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    /// <summary>alle Texte der drei Dialoge und der Frage kommen aus texts/archive-dialogs.en.js; Größen und Datum nach dem Profil en-US.</summary>
    [Fact]
    public void Dialoge_englisch()
    {
        JsModule.LoadWithQuery(EnUs, "archive-dialogs.js", "archive-page.js", "bridge.js", "archive-format.js", "icons.js")
            .Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + Setup + """
            const german = /[äöüÄÖÜß„“]|\b(Sitzung|Sitzungen|Packen|Ablage\w*|Archiv|Zeitraum|Schließen|Abbrechen|Ändern|Entfernen|Erklärung)\b/;
            const staticTexts = o => walk(o, n => ['H2', 'H3', 'BUTTON', 'LABEL', 'SPAN'].includes(n.tagName) || (n.className ?? '').split(' ').includes('ar-dialog__text')
              || (n.className ?? '').split(' ').includes('ar-locs__explain') || (n.className ?? '').split(' ').includes('ar-dialog__hint'))
              .filter(n => !(n.className ?? '').split(' ').some(c => ['ar-loc__meta', 'ar-loc__folder', 'ar-loc__label', 'ar-ask__line'].includes(c))).map(n => n.textContent + ' ' + (n.getAttribute('aria-label') ?? ''));

            // Zeitraum packen
            const pack = createPackDialog(root, { send, onClosed });
            pack.open(trigger);
            const po = overlayOf('pack');
            eq(text(po, 'ar-dialog__title'), 'Pack period…', 'Titel');
            const packButton = buttonByText(po, 'Pack');
            eq([packButton !== null, buttonByText(po, 'Cancel') !== null, buttonByText(po, 'Close') !== null], [true, true, true], 'Knöpfe');
            eq(text(po, 'ar-dialog__text').includes('one zip file per storage location'), true, 'Einleitung: storage location');
            eq(text(po, 'ar-dialog__status'), 'Choose a period: from and to.', 'Aufforderung');
            const from = document.getElementById('ar-pack-from'), to = document.getElementById('ar-pack-to');
            setDay(from, '2026-12-04'); setDay(to, '2026-10-01');
            eq(text(po, 'ar-dialog__status'), '"From" is after "To".', 'vertauscht');
            setDay(to, '2026-12-05');
            eq(text(po, 'ar-dialog__status'), 'Calculating preview…', 'Vorschau wird berechnet');
            advance(PREVIEW_DELAY_MS);
            pack.update(pv('2026-12-04', '2026-12-05', { sessions: 1, bytes: 1.5 * GB, estimatedZipBytes: 600 * 1024 * 1024 }));
            eq(text(po, 'ar-dialog__status'), '1 session, 1.5 GB → about 600 MB packed', 'Vorschau: Größe mit Punkt');
            packButton.click();
            eq(text(po, 'ar-dialog__progress'), 'Packing…', 'läuft');
            buttonByText(po, 'Cancel').click();
            eq(text(po, 'ar-dialog__progress'), 'Cancelling…', 'wird abgebrochen');
            pack.update(packed({ result: { zips: ['D:\\a\\x.zip'], sessions: 3, zipBytes: 1.5 * GB, cancelled: true, leftovers: 2, error: null } }));
            const lines = byClass(po, 'ar-dialog__warn').map(n => n.textContent);
            eq(lines, ['Cancelled – 3 sessions already packed into 1 zip file (1.5 GB); the rest stays as it was.', '2 raw copies could not be deleted.'], 'Ergebnis');
            eq(staticTexts(po).filter(t => german.test(t)), [], 'kein Deutsch im Dialog Packen');
            pack.close();

            // Gepackte Archive
            const list = createPackedList(root, { send, onClosed });
            list.open(trigger);
            const ko = overlayOf('packed');
            eq(text(ko, 'ar-dialog__title'), 'Open packed archive…', 'Titel');
            eq(text(ko, 'ar-dialog__status'), 'Loading the list…', 'Liste wird geholt');
            list.update(packed({ archives: [zip('a.zip', { from: '2026-12-04', to: '2026-12-31', bytes: 1.5 * GB })], current: { name: 'a.zip', path: 'D:\\archiv\\gepackt\\a.zip' } }));
            eq(text(ko, 'ar-entry__meta'), '12/4/2026–12/31/2026 · 1.5 GB · D:\\archiv · open', 'Datum und Größe nach dem Profil');
            list.update(packed({ archives: [] }));
            eq(text(ko, 'ar-dialog__status'), 'There are no packed archives at the storage locations. "Other file…" opens a zip file by hand.', 'leer');
            eq(buttonByText(ko, 'Other file…') !== null, true, 'Andere Datei');
            eq(staticTexts(ko).filter(t => german.test(t)), [], 'kein Deutsch im Dialog gepackte Archive');
            list.close();

            // Ablageorte und Frage
            const dlg = createLocationsDialog(root, { send, onClosed });
            dlg.open(trigger);
            const lo = overlayOf('locations');
            dlg.update(locs());
            eq(text(lo, 'ar-dialog__title'), 'Storage locations…', 'Titel');
            eq(walk(lo, n => n.tagName === 'H3' && n.className === 'ar-locs__title').map(n => n.textContent),
              ['Default location', 'Projects with their own location', 'Former locations'], 'Überschriften');
            eq(buttonByText(lo, 'Add project…') !== null && buttonByText(lo, 'Change…') !== null && buttonByText(lo, 'Remove') !== null, true, 'Knöpfe');
            eq(byClass(lo, 'ar-loc__meta').map(n => n.textContent.split(' · ')[0]), ['running', 'running', 'read only'], 'Zustände');
            eq(walk(lo, n => n.tagName === 'BUTTON' && n.getAttribute('aria-label') === 'Change storage location of project F:\\Projekte\\Alpha').length, 1, 'aria-label');
            eq(staticTexts(lo).filter(t => german.test(t)), [], 'kein Deutsch in den Ablageorten');
            dlg.update(askMsg());
            const ask = byClass(lo, 'ar-ask')[0];
            eq([buttonByText(ask, 'Yes') !== null, buttonByText(ask, 'No') !== null, buttonByText(ask, 'Cancel') !== null], [true, true, true], 'Frage: Knöpfe');
            eq(byClass(ask, 'ar-ask__line').map(n => n.textContent), ['Previous: D:\\archiv', 'New: E:\\neu'], 'Bisher und Neu');
            eq(text(ask, 'ar-ask__hint'), 'No: New copies go to the new folder; the previous archive stays searchable as a former location.', 'Zusatz zu Nein');
            """);
    }
}
