// CentralStartTests.cs – Tests für central-start.js
// Zweck: prüft ohne Fenster (Schein-DOM AgentWindowDom.FakeDom, Gerüst CentralDom): die reine Aufbereitung der Voraussetzungen
//        (Name, Symbol aus der Symbolschrift, Wort und Klasse je Zustand; nur bekannte Kennungen, Links nur https), die Leiste nach
//        Stufe (Claude Code fehlt → Fehler mit role alert, „Erneut prüfen“ und „Anleitung öffnen“, nicht ausblendbar; nur
//        Warnungen → Warnung mit role status, ausblendbar bis zum nächsten Start; mehrere → „und n weitere Voraussetzung(en)“ mit
//        „Voraussetzungen …“; erste Messung → keine Leiste), den Dialog „Voraussetzungen“ (Fokus beim Öffnen auf „Schließen“,
//        Tab bleibt im Dialog, Esc und Klick auf den Grund schließen, Fokus zurück an den Auslöser), das Ablegen eines Ordners
//        (Fläche bei Dateien, weg beim Verlassen, Ablegen → central-drop-folder mit den Dateien in den AdditionalObjects, Text
//        wird verworfen) und die kurze Sperre nach einem Wunsch.
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralStartTests
{
    private static void Check(string body) =>
        JsModule.Load("central-start.js", "bridge.js").Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + StartRig + body);

    private const string StartRig = """
        const opener = node('button', 'opener', 'wb-btn');
        head.append(opener);
        const fallbacks = [];
        const start = () => createCentralStart({ byId, send: (type, fields) => bridge.send(type, fields), doc: document, win, webview,
          fallbackFocus: () => fallbacks.push('fallback') });
        const claudeMissing = { id: 'claude', state: 'missing', detail: 'nicht gefunden', hint: 'Claude Code installieren, danach „Erneut prüfen“.',
          link: 'https://code.claude.com/docs/en/setup' };
        const editorWarn = { id: 'editor', state: 'warn', detail: 'nicht gefunden', hint: 'Kein Editor gefunden – „In Editor öffnen“ fragt dann nach.', link: null };
        const gitWarn = { id: 'git', state: 'warn', detail: 'nicht gefunden', hint: 'git nicht gefunden – die Git-Anzeige bleibt aus.',
          link: 'https://git-scm.com/downloads/win' };
        const ok = id => ({ id, state: 'ok', detail: 'da', hint: null, link: null });
        const dragEvent = (type, f = {}) => document.fire(type, { type, target: document.body, prevented: false, defaultPrevented: false,
          preventDefault() { this.prevented = true; this.defaultPrevented = true; }, stopPropagation() {}, ...f });
        const files = list => ({ types: ['Files'], files: list, dropEffect: '', getData: () => '' });

        """;

    [Fact]
    public void Voraussetzungen_mit_Symbol_Wort_und_Farbe() => Check("""
        const list = prerequisiteItems([ok('claude'), claudeMissing, editorWarn, { id: 'git', state: 'seltsam', detail: 'x', hint: null, link: 'http://x' },
          { id: 'unbekannt', state: 'ok' }, null]);
        eq(list.map(i => [i.id, i.name, i.state, i.icon, i.cls, i.stateText]),
          [['claude', 'Claude Code', 'ok', '\uE73E', 'ok', 'vorhanden'], ['claude', 'Claude Code', 'missing', '\uEA39', 'miss', 'fehlt'],
           ['editor', 'Editor', 'warn', '\uE7BA', 'warn', 'Hinweis'], ['git', 'git', 'warn', '\uE7BA', 'warn', 'Hinweis']],
          'Name, Symbol, Klasse und Wort; Unbekanntes gilt als Hinweis, unbekannte Kennungen fallen weg');
        eq([list[1].link, list[3].link], ['https://code.claude.com/docs/en/setup', ''], 'nur https-Links');
        """);

    [Fact]
    public void Leiste_nach_Stufe() => Check("""
        const v = (prerequisites, canStart = true, dismissed = null) => prereqBarView({ prerequisites, canStart }, { dismissed });
        const error = v([claudeMissing, ok('webview2')], false);
        eq([error.level, error.role, error.icon, error.title, error.text, error.link, error.dismissible, error.more],
          ['error', 'alert', '\uEA39', 'Claude Code wurde nicht gefunden.', 'Starten geht erst, wenn „Erneut prüfen“ es findet.',
           'https://code.claude.com/docs/en/setup', false, 0], 'Claude Code fehlt: Fehler, nicht ausblendbar');
        const warn = v([ok('claude'), editorWarn]);
        eq([warn.level, warn.role, warn.icon, warn.title, warn.text, warn.dismissible, warn.more, warn.moreText],
          ['warn', 'status', '\uE7BA', 'Editor:', 'Kein Editor gefunden – „In Editor öffnen“ fragt dann nach.', true, 0, ''], 'Warnung');
        const two = v([ok('claude'), gitWarn, editorWarn]);
        eq([two.title, two.more, two.moreText], ['git:', 1, 'und 1 weitere Voraussetzung'], 'mehrere: die erste vorn, Rest im Dialog');
        eq(v([claudeMissing, gitWarn, editorWarn], false).moreText, 'und 2 weitere Voraussetzungen', 'Mehrzahl');
        eq([v([]), v([ok('claude'), ok('git')]), v([], false)], [null, null, null], 'erste Messung und alles da: keine Leiste');
        eq(v([ok('claude'), editorWarn], true, warn.signature), null, 'ausgeblendet bis zum nächsten Start');
        eq(v([ok('claude'), gitWarn, editorWarn], true, warn.signature) !== null, true, 'eine neue Warnung erscheint wieder');
        eq(v([claudeMissing], false, error.signature).level, 'error', 'der Fehler lässt sich nicht ausblenden');
        """);

    [Fact]
    public void Leiste_im_Dom() => Check("""
        const s = start();
        s.update({ prerequisites: [claudeMissing, editorWarn], canStart: false });
        const bar = prereq.children[0];
        eq([bar.getAttribute('role'), bar.dataset.level, text(bar, 'wb-prereq__title'), text(bar, 'wb-prereq__more')],
          ['alert', 'error', 'Claude Code wurde nicht gefunden.', 'und 1 weitere Voraussetzung'], 'Fehlerleiste');
        const button = a => walk(bar, n => n.tagName === 'BUTTON' && n.dataset.act === a)[0];
        button('recheck').fire('click', { detail: 1 });
        button('howto').fire('click', { detail: 1 });
        eq([last('central-recheck'), last('open-link')], [{ type: 'central-recheck' }, { type: 'open-link', uri: 'https://code.claude.com/docs/en/setup' }],
          'Erneut prüfen, Anleitung öffnen');
        eq(button('dismiss'), undefined, 'nicht ausblendbar');
        button('details').fire('click', { detail: 1 });
        eq([s.isDialogOpen(), document.activeElement === dialogClose], [true, true], 'Voraussetzungen … öffnet den Dialog');
        s.closeDialog();
        s.update({ prerequisites: [ok('claude'), editorWarn], canStart: true });
        const warnBar = prereq.children[0];
        eq([warnBar.getAttribute('role'), warnBar.dataset.level], ['status', 'warn'], 'Warnleiste');
        const dismiss = walk(warnBar, n => n.tagName === 'BUTTON' && n.dataset.act === 'dismiss')[0];
        eq(dismiss.getAttribute('aria-label'), 'Hinweis ausblenden', 'Name');
        fallbacks.length = 0;
        dismiss.focus();
        dismiss.fire('click', { detail: 1 });
        eq([prereq.children.length, fallbacks], [0, ['fallback']], 'ausgeblendet; der Fokus geht an die Seite');
        s.update({ prerequisites: [ok('claude'), editorWarn], canStart: true });
        eq(prereq.children.length, 0, 'bleibt weg');
        """);

    [Fact]
    public void Dialog_Voraussetzungen() => Check("""
        const s = start();
        s.update({ prerequisites: [], canStart: true });
        opener.focus();
        s.openDialog(opener);
        eq([dialog.hidden, dialogChecking.hidden, dialogChecking.textContent, dialogList.children.length], [false, false, 'Voraussetzungen werden geprüft …', 0],
          'vor der ersten Messung');
        s.update({ prerequisites: [ok('claude'), gitWarn], canStart: true });
        eq([dialogChecking.hidden, dialogList.children.length], [true, 2], 'Liste nach der Messung');
        const li = dialogList.children[1];
        eq([text(li, 'wb-req__name'), text(li, 'wb-req__state'), text(li, 'wb-req__detail'), text(li, 'wb-req__hint'), one(li, 'wb-icon').textContent],
          ['git', ', Hinweis', 'nicht gefunden', 'git nicht gefunden – die Git-Anzeige bleibt aus.', '\uE7BA'], 'Eintrag');
        const link = one(li, 'wb-req__link');
        link.fire('click', { detail: 1 });
        eq(last('open-link'), { type: 'open-link', uri: 'https://git-scm.com/downloads/win' }, 'Anleitung öffnen');
        eq(document.activeElement === dialogClose, true, 'Fokus beim Öffnen auf Schließen');
        const tab = press(dialogClose, 'Tab');
        eq([tab.prevented, document.activeElement === dialogRecheck || document.activeElement === link], [true, true], 'Tab bleibt im Dialog');
        dialogRecheck.fire('click', { detail: 1 });
        eq(last('central-recheck'), { type: 'central-recheck' }, 'Erneut prüfen');
        press(dialogRecheck, 'Escape');
        eq([dialog.hidden, document.activeElement === opener], [true, true], 'Esc schließt, Fokus zurück');
        s.openDialog(opener);
        dialog.fire('click', { detail: 1, target: dialog });
        eq([dialog.hidden, document.activeElement === opener], [true, true], 'Klick auf den Grund schließt');
        s.openDialog(opener);
        dialogClose.fire('click', { detail: 1 });
        eq(dialog.hidden, true, 'Schließen');
        """);

    [Fact]
    public void Ordner_ablegen() => Check("""
        start();
        dragEvent('dragenter', { dataTransfer: files([]) });
        eq(drop.hidden, false, 'Dateien über dem Fenster: Fläche „Ordner hier ablegen“');
        dragEvent('dragenter', { dataTransfer: files([]) });
        dragEvent('dragleave', { dataTransfer: files([]) });
        eq(drop.hidden, false, 'Wechsel zwischen Kindern: bleibt');
        dragEvent('dragleave', { dataTransfer: files([]) });
        eq(drop.hidden, true, 'Verlassen blendet aus');
        const over = dragEvent('dragover', { dataTransfer: files([]) });
        eq(over.prevented, true, 'dragover verhindert (keine Navigation)');
        const f1 = { name: 'Projekt' };
        dragEvent('dragenter', { dataTransfer: files([]) });
        const done = dragEvent('drop', { dataTransfer: files([f1]) });
        eq([done.prevented, drop.hidden, dropped.length, dropped[0][0], dropped[0][1]], [true, true, 1, { type: 'central-drop-folder' }, [f1]],
          'Ablegen: central-drop-folder mit den Dateien');
        const textOnly = { types: ['text/plain'], files: [], getData: () => 'C:\\x' };
        dragEvent('dragenter', { dataTransfer: textOnly });
        eq(drop.hidden, true, 'Text zeigt die Fläche nicht');
        const t = dragEvent('drop', { dataTransfer: textOnly });
        eq([t.prevented, dropped.length], [true, 1], 'Text wird verworfen');
        dragEvent('dragenter', { dataTransfer: files([]) });
        docKey('Escape', 27);
        eq(drop.hidden, true, 'Esc blendet aus');
        dragEvent('dragenter', { dataTransfer: files([]) });
        dragEvent('drop', { dataTransfer: files([f1]) });
        eq(dropped.length, 1, 'gleich danach gesperrt (ein Wunsch zur Zeit)');
        """);

    [Fact]   // ohne Claude verspricht die Fläche keine neue Sitzung und sendet nichts
    public void Ablegen_ohne_Claude() => Check("""
        const s = start();
        s.update({ prerequisites: [claudeMissing], canStart: false });
        dragEvent('dragenter', { dataTransfer: files([]) });
        eq([drop.hidden, drop.dataset.blocked, dropIcon.textContent, dropTitle.textContent, dropText.hidden],
          [false, 'true', '\uEA39', 'Claude Code wurde nicht gefunden – siehe Voraussetzungen.', true], 'Fehlersymbol und Grund');
        const dt = files([]);
        dragEvent('dragover', { dataTransfer: dt });
        eq(dt.dropEffect, 'none', 'dropEffect none');
        const done = dragEvent('drop', { dataTransfer: files([{ name: 'P' }]) });
        eq([done.prevented, dropped.length, drop.hidden], [true, 0, true], 'nichts gesendet');
        s.update({ prerequisites: [ok('claude')], canStart: true });
        dragEvent('dragenter', { dataTransfer: files([]) });
        eq([drop.dataset.blocked, dropIcon.textContent, dropTitle.textContent, dropText.hidden], [undefined, '\uE8B7', 'Ordner hier ablegen', false],
          'mit Claude wie vorher');
        """);

    [Fact]
    public void Sperre_nach_einem_Wunsch() => Check("""
        const s = start();
        eq([s.claimStart(), s.claimStart()], [true, false], 'der erste Wunsch gilt');
        advance(2000);
        eq(s.claimStart(), true, 'nach 2 s frei');
        s.update({ prerequisites: [], canStart: true });
        eq(s.claimStart(), true, 'ein neuer Stand gibt frei');
        """);
    [Fact]   // Titel „Prerequisites“, Zustände und Leiste ohne deutsche Zeichen, Produktnamen unverändert
    public void Voraussetzungen_englisch() =>
        JsModule.LoadWithQuery("?lang=en", "central-start.js", "bridge.js", "texts/central.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + StartRig + """
        const german = /[äöüÄÖÜß„“]/;
        eq(centralTexts.dialogs.prereqTitle, 'Prerequisites', 'Titel des Dialogs');
        const list = prerequisiteItems([ok('claude'), editorWarn, { id: 'git', state: 'missing', detail: 'x', hint: null, link: null }, ok('webview2')]);
        eq(list.map(i => i.name), ['Claude Code', 'Editor', 'git', 'WebView2'], 'Produktnamen unverändert');
        eq(list.map(i => i.stateText), ['present', 'Note', 'missing', 'present'], 'Zustandswörter');
        const blocked = prereqBarView({ prerequisites: [claudeMissing, editorWarn, gitWarn], canStart: false });
        eq([blocked.title, blocked.text, blocked.moreText], ['Claude Code was not found.', 'Starting works only once "Check again" finds it.',
          'and 2 more prerequisites'], 'Fehlerleiste');
        const single = prereqBarView({ prerequisites: [claudeMissing, editorWarn], canStart: false });
        eq(single.moreText, 'and 1 more prerequisite', 'Einzahl');
        const warn = prereqBarView({ prerequisites: [ok('claude'), editorWarn, gitWarn], canStart: true });
        eq([warn.title, warn.moreText], ['Editor:', 'and 1 more prerequisite'], 'Warnung');
        const s = start();
        s.update({ prerequisites: [claudeMissing, gitWarn], canStart: false });
        const labels = walk(prereq, n => n.tagName === 'BUTTON').map(b => b.textContent || b.getAttribute('aria-label'));
        eq(['Check again', 'Open instructions', 'Prerequisites…'].every(w => labels.some(l => l.endsWith(w))), true, 'Knöpfe der Leiste: ' + labels.join(' | '));
        eq(german.test(prereq.textContent), false, 'kein deutsches Zeichen in der Leiste');
        s.openDialog(opener);
        eq(text(dialogList.children[1], 'wb-req__state'), ', Note', 'Zustand im Dialog');
        eq(centralTexts.start.checking, 'Checking prerequisites…', 'erste Messung');
        """);
}
