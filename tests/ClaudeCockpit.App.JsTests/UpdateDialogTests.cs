// UpdateDialogTests.cs – Tests für update-dialog.js
// Zweck: prüft die DOM-Schicht ohne Fenster nach dem Muster von CloseBackgroundTests: Titel, „installiert“, „Neu:“ mit dem
//        Auszug als reiner Text (ein <b> erscheint wörtlich, nie als Element), Link-Knopf „Alle Neuerungen“ nur mit
//        hasReleasePage (schickt update-open-notes ohne Adresse), „Später“ als Hauptknopf mit dem Fokus, Esc und Später schließen,
//        Tab läuft rundum, kein keydown erreicht das Dokument außer Alt+F4, Fokus zurück, update(view) schließt bei Phasenwechsel,
//        Meldung an das Register der Überdeckung. Das Schein-DOM kommt aus EditorChoiceTests.FakeDomBase.
//        Fehlschlag-Zeile mit jedem Grund, Fensterliste (jede Zeilenart, Hinweise, nie umsortiert, nur bei Änderung neu
//        gebaut), Zusammenfassung (Einzahl, Mehrzahl, Entfallen), Satz zu Hintergrund-Sitzungen, Knöpfe je Phase, Fokus auf „Später“,
//        gesendete Nachrichten (update-install, update-wait, update-wait-cancel, update-dialog true/false), installing schließt.
// Stand: 2026-12-17
namespace ClaudeCockpit.App.JsTests;

public sealed class UpdateDialogTests
{
    private const string Setup = """

        const outside = document.createElement('button');
        document.body.append(outside);
        const dialog = document.createElement('div');
        dialog.id = 'update-dialog';
        dialog.hidden = true;
        document.body.append(dialog);
        const sent = [];
        const closed = [];
        let restorable = true;
        const dlg = createUpdateDialog(dialog, {
          send: (type, fields) => sent.push([type, fields]),
          onClosed: trigger => closed.push(trigger ? trigger.type : 'ohne'),
          canRestore: () => restorable,
          overlays: globalThis.testOverlays ?? null,
        });
        const ready = (o = {}) => ({ enabled: true, disabled: null, installed: '1.5.0', phase: 'ready', version: '1.6.0',
          excerpt: 'Neu: schneller', hasReleasePage: true, reason: null, lastCheckAt: null, lastCheckOutcome: null,
          lastCheckHttpStatus: null, checking: false, autoCheck: true, canCheckNow: true, ...o });
        const key = (k, x = {}) => dialog.fire('keydown', { key: k, target: document.activeElement, ...x });
        const sentX = () => sent.filter(m => m[0] !== 'update-dialog');
        const later = () => one(dialog, 'update-dialog__later');
        const install = () => one(dialog, 'update-dialog__install');
        const wait = () => one(dialog, 'update-dialog__wait');
        const win = (o = {}) => ({ kind: 'session', name: 'demo', state: 'done', newSession: false, noStartArgs: false, attached: false, ...o });
        const rows = () => byClass(dialog, 'update-dialog__window').map(r => [one(r, 'update-dialog__name').textContent, one(r, 'update-dialog__state').textContent]);
        const notes = () => one(dialog, 'update-dialog__notes');

        """;

    private static void Check(string body) =>
        JsModule.Load("update-dialog.js").Check(EditorChoiceTests.FakeDomBase + Setup + body);

    private static void CheckRegister(string body) =>
        JsModule.Load("update-dialog.js").Check(OverlayWatchTests.FakeRegister + EditorChoiceTests.FakeDomBase + Setup + body);

    [Fact]
    public void Zeigt_Titel_installiert_Neu_und_Knoepfe() => Check("""
        outside.focus();
        dlg.open(ready(), outside);
        eq([dialog.hidden, dlg.isOpen()], [false, true], 'offen');
        const title = walk(dialog, n => n.tagName === 'H2')[0];
        eq([title.textContent, dialog.attrs['aria-labelledby'], title.attrs.id], ['Update auf Claude Cockpit 1.6.0', 'update-dialog-title', 'update-dialog-title'], 'Titel');
        eq(one(dialog, 'update-dialog__installed').textContent, 'installiert: 1.5.0', 'installiert');
        eq([one(dialog, 'update-dialog__label').textContent, one(dialog, 'update-dialog__excerpt').textContent], ['Neu:', 'Neu: schneller'], 'Neu und Auszug');
        eq(buttons(dialog).map(b => b.textContent.trim().replace(/[\uE000-\uF8FF]/g, '')), ['Alle Neuerungen', 'Jetzt aktualisieren', 'Wenn alle fertig sind', 'Später'], 'Knöpfe');
        eq([later().textContent, later().className.split(' ').includes('button--primary'), install().className.split(' ').includes('button--primary')], ['Später', false, true], 'Jetzt ist die Hauptaktion');
        eq(document.activeElement === later(), true, 'Fokus auf Später');
        eq(dialog.attrs['aria-describedby'] ?? null, null, 'kein describedby auf den Auszug nötig');
        """);

    [Fact]
    public void Auszug_ist_reiner_Text() => Check("""
        const evil = '<b>fett</b> <img src=x onerror=alert(1)> & "q"';
        dlg.open(ready({ excerpt: evil }), outside);
        const ex = one(dialog, 'update-dialog__excerpt');
        eq(ex.textContent, evil, 'wörtlich');
        eq(ex.childNodes.every(c => c.nodeType === 3), true, 'nur Text-Knoten');
        eq(walk(dialog, n => n.tagName === 'B' || n.tagName === 'IMG').length, 0, 'kein Element daraus');
        eq(Object.keys(ex.attrs), [], 'kein Attribut');
        dlg.update(ready({ version: '<i>9</i>', installed: '<u>1</u>' }));
        eq([walk(dialog, n => n.tagName === 'H2')[0].textContent, one(dialog, 'update-dialog__installed').textContent],
           ['Update auf Claude Cockpit <i>9</i>', 'installiert: <u>1</u>'], 'Version und installiert nur als Text');
        eq(walk(dialog, n => n.tagName === 'I' || n.tagName === 'U').length, 0, 'keine Elemente');
        """);

    [Fact]
    public void Ohne_Auszug_entfaellt_der_Absatz() => Check("""
        dlg.open(ready({ excerpt: '' }), outside);
        eq([one(dialog, 'update-dialog__news').hidden], [true], 'Absatz verborgen');
        dlg.update(ready({ excerpt: 'wieder da' }));
        eq([one(dialog, 'update-dialog__news').hidden, one(dialog, 'update-dialog__excerpt').textContent], [false, 'wieder da'], 'kommt zurück');
        dlg.update(ready({ excerpt: 42 }));
        eq(one(dialog, 'update-dialog__news').hidden, true, 'Nicht-Text: kein Absatz');
        """);

    [Fact]
    public void Link_Knopf_nur_mit_hasReleasePage_und_ohne_Adresse() => Check("""
        dlg.open(ready({ hasReleasePage: false }), outside);
        eq([notes() === undefined, buttons(dialog).length], [true, 3], 'ohne Seite kein Link-Knopf');
        dlg.update(ready({ hasReleasePage: true }));
        eq(notes() !== undefined, true, 'mit Seite da');
        eq(notes().textContent.includes('Alle Neuerungen'), true, 'Beschriftung');
        eq(walk(notes(), n => n.className.split(' ').includes('wb-icon')).length, 1, 'Symbol für extern');
        notes().fire('click', { detail: 1 });
        eq(sentX(), [['update-open-notes', {}]], 'Nachricht ohne Adresse');
        eq(dlg.isOpen(), true, 'Dialog bleibt offen');
        const enter = notes().fire('keydown', { key: 'Enter' });
        notes().fire('keydown', { key: 'Enter', repeat: true });
        eq([sentX().length, enter.prevented], [2, true], 'Eingabetaste einmal, Wiederholung nichts');
        """);

    [Fact]
    public void Spaeter_und_Esc_schliessen_Fokus_zurueck() => Check("""
        outside.focus();
        dlg.open(ready(), outside);
        later().fire('click', { detail: 1 });
        eq([dialog.hidden, dlg.isOpen(), document.activeElement === outside, sentX()], [true, false, true, []], 'Später schließt, Fokus zurück, nichts gesendet');
        dlg.open(ready(), outside);
        const esc = key('Escape');
        eq([esc.prevented, esc.stopped, dialog.hidden, document.activeElement === outside], [true, true, true, true], 'Esc');
        dlg.open(ready(), outside);
        key('Escape', { repeat: true });
        key('Escape', { shiftKey: true });
        key('Escape', { ctrlKey: true });
        eq(dlg.isOpen(), true, 'Wiederholung, Umschalt und Strg nicht');
        outside.remove();
        key('Escape');
        eq(closed, ['keydown'], 'Element weg: onClosed mit dem keydown');
        document.body.append(outside);
        restorable = false;
        dlg.open(ready(), outside);
        later().fire('click', { detail: 1 });
        eq(closed.at(-1), 'click', 'canRestore nein: onClosed');
        dlg.close();
        eq(closed.length, 2, 'close() bei geschlossenem Dialog tut nichts');
        """);

    [Fact]
    public void Tab_laeuft_rundum_und_Tasten_erreichen_das_Dokument_nicht() => Check("""
        dlg.open(ready(), outside);
        eq(document.activeElement === later(), true, 'Start: Später');
        key('Tab');
        eq(document.activeElement === notes(), true, 'Tab rundum zum Link');
        key('Tab');
        eq(document.activeElement === install(), true, 'Tab zu Jetzt');
        key('Tab');
        eq(document.activeElement === wait(), true, 'Tab zu Wenn alle fertig sind');
        key('Tab');
        eq(document.activeElement === later(), true, 'Tab zu Später');
        key('Tab', { shiftKey: true });
        eq(document.activeElement === wait(), true, 'Umschalt+Tab rückwärts');
        key('Tab', { shiftKey: true }); key('Tab', { shiftKey: true });
        eq(document.activeElement === notes(), true, 'Umschalt+Tab bis zum Link');
        key('Tab', { shiftKey: true });
        eq(document.activeElement === later(), true, 'Umschalt+Tab rundum');
        const a = key('a');
        eq(a.stopped, true, 'normale Taste gestoppt');
        const f4 = key('F4', { code: 'F4', keyCode: 0x73, altKey: true });
        eq(f4.stopped, false, 'Alt+F4 erreicht das Fenster');
        outside.focus();
        eq(document.activeElement === notes() || document.activeElement === later(), true, 'Fokus wandert in den Dialog zurück');

        dlg.update(ready({ hasReleasePage: false }));
        key('Tab');
        eq(document.activeElement === install(), true, 'ohne Link: Tab von Später zu Jetzt');
        """);

    [Fact]
    public void Nicht_bereit_oeffnet_nicht_und_Phasenwechsel_schliesst() => Check("""
        for (const phase of ['none', 'downloading', 'untrusted', 'installing']) {
          dlg.open(ready({ phase }), outside);
          eq(dlg.isOpen(), false, 'nicht offen bei ' + phase);
        }
        dlg.open(ready({ enabled: false, disabled: 'notInstalled' }), outside);
        eq(dlg.isOpen(), false, 'deaktiviert');
        dlg.open(null, outside);
        eq([dlg.isOpen(), dialog.hidden], [false, true], 'ohne Nachricht');
        outside.focus();
        dlg.open(ready(), outside);
        dlg.update(ready({ version: '1.7.0' }));
        eq([dlg.isOpen(), walk(dialog, n => n.tagName === 'H2')[0].textContent], [true, 'Update auf Claude Cockpit 1.7.0'], 'bereit: aktualisiert');
        dlg.update(ready({ phase: 'none', version: null }));
        eq([dlg.isOpen(), dialog.hidden, document.activeElement === outside], [false, true, true], 'none schließt, Fokus zurück');
        dlg.open(ready(), outside);
        dlg.update(null);
        eq(dlg.isOpen(), false, 'null schließt');
        dlg.update(ready());
        eq(dlg.isOpen(), false, 'update öffnet nie');
        dlg.open(ready(), outside);
        dlg.update(ready({ enabled: false, disabled: 'notInstalled' }));
        eq(dlg.isOpen(), false, 'deaktiviert schließt');
        """);

    [Fact]
    public void Zweites_open_bei_offenem_Dialog_aktualisiert_nur() => Check("""
        outside.focus();
        dlg.open(ready(), outside);
        dlg.open(ready({ version: '1.8.0' }), outside);
        eq(walk(dialog, n => n.tagName === 'H2')[0].textContent, 'Update auf Claude Cockpit 1.8.0', 'neue Daten');
        later().fire('click', { detail: 1 });
        eq(document.activeElement === outside, true, 'Fokus zurück an das Element vor dem ersten open');
        """);

    [Fact]
    public void Dialog_meldet_Zeigen_und_Schliessen_an_das_Register() => CheckRegister("""
        eq([ovl.parts.length, ovl.changes, ovl.parts[0].isOpen()], [1, 0, false], 'beim Anlegen einmal angemeldet, zu');
        outside.focus();
        dlg.open(ready(), outside);
        eq([ovl.changes, ovl.parts[0].isOpen()], [1, true], 'gezeigt: gemeldet, offen');
        key('Escape');
        eq([dialog.hidden, ovl.changes, ovl.parts[0].isOpen()], [true, 2, false], 'Esc: gemeldet, zu');
        """);

    [Fact]
    public void Fehlschlag_Zeile_mit_jedem_Grund() => Check("""
        const failedText = () => one(dialog, 'update-dialog__failedtext').textContent;
        const expected = {
          setupBlocked: 'Ein Cockpit startete während des Setups', setupCanceled: 'Setup abgebrochen', setupFailed: 'Setup mit Fehler beendet',
          mcpServerRunning: 'Ein Werkzeug-Server einer Hintergrund-Sitzung läuft noch', restartNeeded: 'Windows muss neu starten',
          otherLocation: 'An einem anderen Ort installiert', signatureInvalid: 'Signatur des Setups stimmt nicht', setupMissing: 'Setup-Datei fehlt',
          setupTimeout: 'Setup brauchte länger als 10 Minuten', helperGone: 'Hilfsprogramm beendet', helperNotStarted: 'Hilfsprogramm startete nicht',
          unknown: 'Unbekannter Fehler (siehe Protokoll)', none: 'Unbekannter Fehler (siehe Protokoll)', fremd: 'Unbekannter Fehler (siehe Protokoll)',
        };
        dlg.open(ready(), outside);
        eq(one(dialog, 'update-dialog__failed').hidden, true, 'ohne Fehlschlag verborgen');
        for (const [code, text] of Object.entries(expected)) {
          dlg.update(ready({ lastInstallReason: code, lastInstallVersion: '1.6.0' }));
          eq([one(dialog, 'update-dialog__failed').hidden, failedText()], [false, 'Letzter Versuch fehlgeschlagen: ' + text], code);
        }
        dlg.update(ready({ lastInstallReason: 'windowsDidNotClose', lastInstallDetail: 'Cockpit 2' }));
        eq(failedText(), 'Letzter Versuch fehlgeschlagen: Fenster Cockpit 2 ließ sich nicht schließen', 'mit Name');
        dlg.update(ready({ lastInstallReason: 'windowsDidNotClose', lastInstallDetail: null }));
        eq(failedText(), 'Letzter Versuch fehlgeschlagen: Ein Fenster ließ sich nicht schließen', 'ohne Name');
        eq(walk(one(dialog, 'update-dialog__failed'), n => n.className.split(' ').includes('wb-icon')).length, 1, 'Symbol dabei');
        dlg.update(ready({ lastInstallReason: null }));
        eq(one(dialog, 'update-dialog__failed').hidden, true, 'weg, wenn kein Grund mehr gesetzt');
        """);

    [Fact]
    public void Fensterliste_jede_Zeilenart_und_Hinweise() => Check("""
        const windows = [
          win({ name: 'alpha', state: 'working' }),
          win({ name: 'beta', state: 'waiting', newSession: true }),
          win({ name: 'gamma', state: 'done', noStartArgs: true }),
          win({ name: 'delta', state: 'idle', newSession: true, noStartArgs: true }),
          win({ name: 'eps', state: 'ended', newSession: true, noStartArgs: true }),
          win({ kind: 'central', name: '', state: 'idle' }),
        ];
        dlg.open(ready({ windows }), outside);
        eq(one(dialog, 'update-dialog__windowbox').hidden, false, 'Liste da');
        eq(one(dialog, 'update-dialog__windowbox').childNodes[0].textContent, 'Alle Fenster schließen und öffnen danach wieder:', 'Überschrift');
        eq(rows(), [
          ['alpha', 'Claude arbeitet gerade – wird unterbrochen'],
          ['beta', 'wartet auf dich – wird unterbrochen · öffnet mit neuer Sitzung'],
          ['gamma', 'fertig · öffnet ohne deine Startoptionen'],
          ['delta', 'fertig · öffnet mit neuer Sitzung, ohne deine Startoptionen'],
          ['eps', 'beendet – öffnet nicht wieder'],
          ['Zentrale', 'fertig'],
        ], 'Zeilen in der Reihenfolge des Hosts');
        const marks = byClass(dialog, 'update-dialog__mark').map(m => m.className.split(' ').pop());
        eq(marks, ['update-dialog__mark--working', 'update-dialog__mark--waiting', 'update-dialog__mark--done', 'update-dialog__mark--idle', 'update-dialog__mark--ended', 'update-dialog__mark--idle'], 'Klasse je Zustand');
        eq(byClass(dialog, 'update-dialog__mark').every(m => m.attrs['aria-hidden'] === 'true' && walk(m, n => n.className.split(' ').includes('wb-icon')).length === 1), true, 'Zeichen über ICONS, ohne Sprechtext');
        dlg.update(ready({ windows: [] }));
        eq(one(dialog, 'update-dialog__windowbox').hidden, true, 'leere Liste: Zeile entfällt');
        dlg.update(ready({}));
        eq(one(dialog, 'update-dialog__windowbox').hidden, true, 'fehlendes Feld: entfällt');
        """);

    [Fact]
    public void Fensterliste_Namen_nur_als_Text_und_nur_bei_Aenderung_neu_gebaut() => Check("""
        const evil = '<b>x</b> <img src=x>';
        dlg.open(ready({ windows: [win({ name: evil })] }), outside);
        eq(rows()[0][0], evil, 'wörtlich');
        eq(walk(dialog, n => n.tagName === 'B' || n.tagName === 'IMG').length, 0, 'kein Element daraus');
        const row = byClass(dialog, 'update-dialog__window')[0];
        dlg.update(ready({ windows: [win({ name: evil, attached: true })] }));
        eq(byClass(dialog, 'update-dialog__window')[0] === row, true, 'gleicher Inhalt: Zeile bleibt');
        dlg.update(ready({ windows: [win({ name: evil, state: 'working' })] }));
        eq(byClass(dialog, 'update-dialog__window')[0] === row, false, 'geänderter Zustand: neu');
        eq(rows()[0][1], 'Claude arbeitet gerade – wird unterbrochen', 'neuer Text');
        dlg.update(ready({ windows: [win({ name: 'a' }), win({ name: 'c' }), win({ name: 'b' })] }));
        eq(rows().map(r => r[0]), ['a', 'c', 'b'], 'nie umsortiert');
        dlg.update(ready({ windows: [win({ name: '', kind: 'session' })] }));
        eq(rows()[0][0], 'Sitzung', 'Sitzung ohne Namen');
        """);

    [Fact]
    public void Zusammenfassung_Einzahl_Mehrzahl_Entfallen_und_Satz() => Check("""
        const line = () => one(dialog, 'update-dialog__continues');
        const note = () => one(dialog, 'update-dialog__bgnote');
        dlg.open(ready({ taskRuns: 0, backgroundSessions: 0 }), outside);
        eq([line().hidden, note().hidden], [true, true], 'beide 0: entfällt');
        dlg.update(ready({ taskRuns: 1, backgroundSessions: 0 }));
        eq([line().hidden, line().textContent, note().hidden], [false, 'Laufen ungestört weiter: 1 Aufgabenlauf', true], 'ein Lauf');
        dlg.update(ready({ taskRuns: 3, backgroundSessions: 0 }));
        eq(line().textContent, 'Laufen ungestört weiter: 3 Aufgabenläufe', 'drei Läufe');
        dlg.update(ready({ taskRuns: 0, backgroundSessions: 1 }));
        eq([line().textContent, note().hidden], ['Laufen ungestört weiter: 1 Hintergrund-Sitzung', false], 'eine Sitzung, Satz');
        eq(note().textContent, 'Ihre Cockpit-Werkzeuge (Aufgaben, Statistik) stehen erst nach einem Neustart der Sitzung wieder zur Verfügung.', 'Wortlaut');
        dlg.update(ready({ taskRuns: 2, backgroundSessions: 2 }));
        eq(line().textContent, 'Laufen ungestört weiter: 2 Aufgabenläufe · 2 Hintergrund-Sitzungen', 'beide');
        dlg.update(ready({ taskRuns: -1, backgroundSessions: 'x' }));
        eq([line().hidden, note().hidden], [true, true], 'ungültig = 0');
        """);

    [Fact]
    public void Knoepfe_je_Phase_und_Nachrichten() => Check("""
        outside.focus();
        dlg.open(ready(), outside);
        eq(sent, [['update-dialog', { open: true }]], 'Öffnen gemeldet');
        eq(document.activeElement === later(), true, 'Fokus auf Später (B18)');
        eq([install().textContent, wait().textContent], ['Jetzt aktualisieren', 'Wenn alle fertig sind'], 'bereit');
        wait().fire('click', { detail: 1 });
        eq([sentX(), dlg.isOpen()], [[['update-wait', {}]], true], 'Warten: Dialog bleibt offen');
        dlg.update(ready({ phase: 'waitingIdle' }));
        eq([dlg.isOpen(), install().textContent, wait().textContent, install().className.split(' ').includes('button--primary')],
           [true, 'Doch jetzt aktualisieren', 'Warten abbrechen', true], 'wartet');
        wait().fire('click', { detail: 1 });
        eq(sentX().at(-1), ['update-wait-cancel', {}], 'Warten abbrechen');
        eq(dlg.isOpen(), true, 'bleibt offen');
        install().fire('click', { detail: 1 });
        eq(sentX().at(-1), ['update-install', {}], 'Doch jetzt');
        eq([dlg.isOpen(), dialog.hidden, document.activeElement === outside], [false, true, true], 'Dialog schließt');
        eq(sent.at(-1), ['update-dialog', { open: false }], 'Schließen gemeldet');
        """);

    [Fact]
    public void Jetzt_aktualisieren_und_Schliessen_Meldungen() => Check("""
        dlg.open(ready(), outside);
        install().fire('click', { detail: 1 });
        eq(sent, [['update-dialog', { open: true }], ['update-install', {}], ['update-dialog', { open: false }]], 'Reihenfolge');
        sent.length = 0;
        dlg.open(ready({ phase: 'waitingIdle' }), outside);
        eq(dlg.isOpen(), true, 'öffnet auch bei wartet');
        dlg.update(ready({ phase: 'installing' }));
        eq([dlg.isOpen(), dialog.hidden, sent.at(-1)], [false, true, ['update-dialog', { open: false }]], 'installing schließt und meldet');
        sent.length = 0;
        dlg.open(ready(), outside);
        key('Escape');
        eq(sent, [['update-dialog', { open: true }], ['update-dialog', { open: false }]], 'Esc meldet Schließen');
        dlg.open(ready(), outside);
        dlg.open(ready({ version: '1.8.0' }), outside);
        eq(sent.filter(m => m[1].open === true).length, 2, 'zweites open bei offenem Dialog meldet nichts');
        """);

    [Fact]
    public void Teil3_englisch() => JsModule.LoadWithQuery("?lang=en", "update-dialog.js").Check(EditorChoiceTests.FakeDomBase + Setup + """
        dlg.open(ready({ lastInstallReason: 'setupTimeout', taskRuns: 1, backgroundSessions: 2, windows: [
          win({ name: 'a', state: 'working' }), win({ name: 'b', state: 'waiting', newSession: true, noStartArgs: true }),
          win({ name: 'c', state: 'ended' }), win({ kind: 'central', name: '', state: 'done', noStartArgs: true })] }), outside);
        eq(one(dialog, 'update-dialog__failedtext').textContent, 'Last attempt failed: Setup took longer than 10 minutes', 'Fehlschlag');
        eq(rows(), [['a', 'Claude is working – will be interrupted'],
          ['b', 'waiting for you – will be interrupted · opens with a new session, without your start options'],
          ['c', 'ended – will not reopen'], ['Hub', 'done · opens without your start options']], 'Zeilen');
        eq(one(dialog, 'update-dialog__continues').textContent, 'Keep running undisturbed: 1 task run · 2 background sessions', 'Zusammenfassung');
        eq([install().textContent, wait().textContent, later().textContent], ['Update now', 'When everyone is done', 'Later'], 'Knöpfe');
        dlg.update(ready({ phase: 'waitingIdle' }));
        eq([install().textContent, wait().textContent], ['Update now anyway', 'Cancel waiting'], 'wartet');
        """);

    [Fact]
    public void Englisch() => JsModule.LoadWithQuery("?lang=en", "update-dialog.js").Check(EditorChoiceTests.FakeDomBase + Setup + """
        dlg.open(ready(), outside);
        eq(walk(dialog, n => n.tagName === 'H2')[0].textContent, 'Update to Claude Cockpit 1.6.0', 'Titel');
        eq([one(dialog, 'update-dialog__installed').textContent, one(dialog, 'update-dialog__label').textContent, later().textContent],
           ['installed: 1.5.0', 'New:', 'Later'], 'Texte');
        eq(notes().textContent.includes('All release notes'), true, 'Link');
        """);
}
