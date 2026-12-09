// PreviewWindowPageTests.cs – Tests für preview-window-page.js
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class PreviewWindowPageTests
{
    private static readonly string LibraryPath =
        Path.Combine(AppContext.BaseDirectory, "vendor", "markdown-it", "markdown-it.umd.min.js");

    private const string Setup = """
        // Seite wie preview.html: #app mit #banners, #preview-layer (layer aus PreviewPaneTests.FakeDom) und #editor-choice.
        FakeElement.prototype.removeEventListener = function (type, fn) { this.listeners[type] = (this.listeners[type] ?? []).filter(f => f !== fn); };
        const ids = {};
        const node = (tag, id, cls) => { const n = new FakeElement(tag); n.id = id; n.className = cls; ids[id] = n; return n; };
        const app = node('div', 'app', 'pv-app');
        const banners = node('div', 'banners', 'banner-stack');
        layer.id = 'preview-layer';
        layer.className = 'preview-layer pv-layer';
        ids['preview-layer'] = layer;
        const choice = node('div', 'editor-choice', 'editor-choice');
        choice.hidden = true;
        app.append(banners, layer, choice);
        document.body.append(app);
        document.activeElement = document.body;
        document.documentElement = { dataset: {} };
        document.getElementById = id => ids[id] ?? null;
        const docListeners = {};
        document.addEventListener = (type, fn) => { (docListeners[type] ??= []).push(fn); };
        document.removeEventListener = (type, fn) => { docListeners[type] = (docListeners[type] ?? []).filter(f => f !== fn); };
        // keydown am Dokument (Ziel = Element mit dem Fokus)
        const press = (key, keyCode, f = {}) => {
          const ev = { type: 'keydown', key, code: key, keyCode, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, repeat: false,
            isComposing: false, target: document.activeElement, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; },
            stopPropagation() {}, ...f };
          for (const fn of [...(docListeners.keydown ?? [])]) fn(ev);
          return ev;
        };
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const msgs = () => posted.map(j => JSON.parse(j));
        const ofType = type => msgs().filter(m => m.type === type);
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ ...fields, type }));
        const hostMsg = message => bridge.receive(JSON.stringify(message));
        let started = 0;
        const themes = [];
        const win = { addEventListener() {}, removeEventListener() {} };
        const open = (extra = {}) => {
          const page = createPreviewWindowPage({ bridge, byId: id => document.getElementById(id), doc: document, win,
            startBridge: () => { started++; }, setTheme: t => themes.push(t), markdownit, ...extra });
          page.start();
          return page;
        };
        const TXT = 'C:\\p\\notizen.txt';
        const MD = 'C:\\p\\docs\\liesmich.md';
        const init = (path, kind, value = null, tab = 'p3') => host('preview-init', { tab, path, kind, state: value });
        const files = (list = []) => host('files', { snapshot: { root: 'C:\\p', files: list, version: 1, at: 'x' } });
        const head = id => one(article(id), 'preview__head');
        const findBar = id => one(article(id), 'preview__find');
        const findInput = id => one(article(id), 'search-bar__input');
        const switchOf = id => one(article(id), 'preview__switch');
        const change = (text = 'neu') => ({ agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 4,
          diff: [{ op: '+', text }] });
        const inTab = id => article(id).contains(document.activeElement);
        const heading = (id, text, top) => { const e = h('h2', { 'data-anchor': id }, text); e.rect = { top, bottom: top + 20, left: 0, right: 100, height: 20 }; return e; };
        const noLogs = () => eq(ofType('log'), [], 'kein Protokoll (kein Fehler in einem Empfänger)');

        """;

    private static void Check(string body) => CheckWith(null, body);

    private static void CheckWith(string? query, string body)
    {
        const string a = "preview-window-page.js", b = "bridge.js", c = "preview-dock-state.js", d = "icons.js";
        var js = query is null ? JsModule.Load(a, b, c, d) : JsModule.LoadWithQuery(query, a, b, c, d);
        js.Engine.Evaluate(File.ReadAllText(LibraryPath)); // markdown-it als globaler Name markdownit (wie preview.html)
        js.Check(PreviewPaneTests.FakeDom + MarkdownViewTests.FrameDom + Setup + body);
    }

    [Fact]
    public void Start_schickt_genau_einmal_preview_ready() => Check("""
        const page = open();
        eq([started, msgs()], [1, [{ type: 'preview-ready' }]], 'Bridge an, dann genau ein preview-ready');
        page.start();
        eq([started, msgs().length], [1, 1], 'ein zweites start() tut nichts');
        eq([page.tab(), byClass(layer, 'preview').length], [null, 0], 'vor dem Handschlag kein Reiter');
        host('focus');
        host('preview-reveal', { tab: 'p3', view: null, line: 3, query: 'x', anchor: null, diffSource: null });
        hostMsg(ok('p3', TXT, 'früh'));
        eq([msgs().length, byClass(layer, 'preview').length], [1, 0], 'focus, preview-reveal und preview vor preview-init: nichts');
        noLogs();
        """);

    [Fact]
    public void Handschlag_öffnet_den_Reiter_mit_Zustand()
    {
        // Teilzustand: view, top und query; alles andere Standard.
        Check("""
            const page = open();
            host('config', { terminal: { theme: 'dark' } });
            init(MD, 'doc', { view: 'changes', top: 120, query: 'Zeile' });
            eq(page.tab(), 'p3', 'Kennung aus dem Handschlag');
            eq(msgs().slice(1), [{ type: 'preview-open', tab: 'p3', path: MD }, { type: 'file-changes', path: MD }],
               'die Vorschau fordert selbst an: preview-open, dann file-changes (Quelle „In der Sitzung“)');
            eq(ofType('git-diff'), [], 'nicht „Gegen HEAD“');
            const hd = head('p3');
            const last = hd.childNodes.at(-1);
            eq([plainWords(last.textContent), last.getAttribute('title'), last.getAttribute('aria-label'), walk(hd, n => n.tagName === 'BUTTON' && plainWords(n.textContent) === DOCK_IN.text).length, walk(hd, n => n.tagName === 'BUTTON' && plainWords(n.textContent) === DOCK_OUT.text).length],
               [DOCK_IN.text, 'Zurück in die Reiterleiste des Cockpits', 'Andocken', 1, 0], 'Kopfzeile mit „Andocken“ als letztem Knopf, ohne „Abdocken“');
            eq([layer.hidden, article('p3').hidden, byClass(layer, 'preview').length], [false, false, 1], 'Ebene und genau ein Reiter sichtbar');
            eq(inTab('p3'), true, 'Fokus im Reiter');
            eq([switchOf('p3').hidden, switchOf('p3').childNodes[1].getAttribute('aria-checked')], [false, 'true'], 'Ansicht „Änderungen“');
            host('file-changes', { path: MD, truncated: false, changes: [change()] });
            eq([bodyOf('p3').scrollTop, findBar('p3').hidden, findInput('p3').value, document.activeElement === findInput('p3')],
               [120, false, 'Zeile', true], 'gezeichnet an der Lesestelle 120 px, die Suche „Zeile“ geht auf');
            noLogs();
            """);
        // Ungültige Felder: kind, view, diffSource, top, line, query, anchor, end – je der Standard, nichts verworfen.
        Check("""
            const page = open();
            init(TXT, 'bogus', { view: 'seitlich', diffSource: 7, top: 'x', line: -3, query: '', anchor: 5, end: 'ja' });
            eq([page.tab(), msgs().slice(1)], ['p3', [{ type: 'preview-open', tab: 'p3', path: TXT }]],
               'Reiter offen, Ansicht „Vorschau“ (kein file-changes), Art aus dem Pfad');
            hostMsg(ok('p3', TXT, numbered(30)));
            eq([findBar('p3').hidden, bodyOf('p3').scrollTop, switchOf('p3').hidden, one(article('p3'), 'preview__text').textContent.startsWith('Zeile 1')],
               [true, 0, true, true], 'oben, ohne Suche, als Text');
            noLogs();
            """);
        // state ist kein Objekt: Standardanfrage.
        Check("""
            open();
            init(TXT, 'text', 'kaputt');
            hostMsg(ok('p3', TXT, numbered(5)));
            eq([byClass(layer, 'preview').length, findBar('p3').hidden, bodyOf('p3').scrollTop], [1, true, 0], 'Standard: Vorschau, oben, ohne Suche');
            noLogs();
            """);
    }

    // Kopf des Fensters mit Art-Symbol, Name über Ordner, drei Dateiaktionen mit Symbol und Wort.
    [Fact]
    public void Kopf_mit_Art_Symbol_Name_und_Aktionen() => Check("""
        open();
        init(MD, 'doc');
        hostMsg(ok('p3', MD, 'Titel', { relPath: 'docs\\liesmich.md' }));
        const hd = head('p3');
        eq([hd.childNodes[0].className, hd.childNodes[0].textContent, hd.childNodes[0].getAttribute('aria-hidden')],
           ['wb-icon wb-icon--head', ICONS.markdown, 'true'], 'Art-Symbol 20 vor dem Namen');
        eq([one(hd, 'preview__name').tagName, one(hd, 'preview__name').textContent, one(hd, 'preview__dir').tagName, one(hd, 'preview__dir').textContent],
           ['B', 'liesmich.md', 'SPAN', 'docs'], 'Name über dem Ordner (relPath)');
        const actions = walk(hd, n => n.tagName === 'BUTTON' && n.className.split(' ').includes('preview__action') && !n.className.split(' ').includes('preview__dock'))
          .map(b => [b.childNodes[0].className, b.childNodes[0].textContent, b.childNodes[1].className, b.childNodes[1].textContent]);
        eq(actions, [['wb-icon', ICONS.editor, 'preview__label', 'Im Editor öffnen'], ['wb-icon', ICONS.explorer, 'preview__label', 'Im Explorer zeigen'],
                     ['wb-icon', ICONS.copy, 'preview__label', 'Pfad kopieren']], 'drei Aktionen mit Symbol und Wort');
        const dock = one(hd, 'preview__dock');
        eq([dock.childNodes[0].textContent, one(dock, 'preview__label').textContent], [ICONS.reframe, DOCK_IN.text], '„Andocken“ mit Symbol und Wort');
        const copy = walk(hd, n => n.tagName === 'BUTTON' && n.textContent.endsWith('Pfad kopieren'))[0];
        copy.fire('click');
        eq([copy.childNodes[0].textContent, copy.childNodes[1].textContent], [ICONS.check, 'Kopiert'], 'Kopiert mit Haken');
        posted.length = 0;
        dock.fire('click');
        eq(msgs().map(m => m.type), ['preview-dock'], 'Klick auf „Andocken“: weiter preview-dock');
        noLogs();
        """);

    [Fact]
    public void Zweites_preview_init_verworfen() => Check("""
        const page = open();
        init('', 'text');
        init(TXT, 'text', null, 'p 3');
        eq([page.tab(), byClass(layer, 'preview').length, ofType('log').map(m => [m.level, m.text])],
           [null, 0, [['warn', 'preview-init ohne gültige Kennung oder Pfad verworfen.'], ['warn', 'preview-init ohne gültige Kennung oder Pfad verworfen.']]],
           'ohne Pfad bzw. mit ungültiger Kennung: kein Reiter, eine Warnung');
        posted.length = 0;
        init(TXT, 'text');
        eq([page.tab(), msgs()], ['p3', [{ type: 'preview-open', tab: 'p3', path: TXT }]], 'das erste gültige wirkt');
        hostMsg(ok('p3', TXT, 'eins\nzwei'));
        const before = posted.length;
        init(TXT, 'text', { view: 'changes' });
        init('C:\\p\\b.txt', 'text', null, 'p5');
        eq([posted.length - before, byClass(layer, 'preview').length, page.tab(), one(article('p3'), 'preview__text').textContent, switchOf('p3').hidden],
           [0, 1, 'p3', 'eins\nzwei', true], 'ein zweites preview-init (auch mit derselben Kennung) wirkt nicht');
        """);

    [Fact]
    public void Andocken_schickt_preview_dock_mit_Zustand() => Check("""
        open();
        init(MD, 'doc', { view: 'changes', top: 120 });
        const dock = one(article('p3'), 'preview__dock');
        posted.length = 0;
        const enter = repeat => dock.fire('keydown', { key: 'Enter', repeat, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });
        enter(false);
        eq(msgs(), [{ type: 'preview-dock', tab: 'p3',
             state: { view: 'changes', diffSource: 'session', line: null, offset: 0, top: 120, left: 0, end: false, anchor: null, query: null } }],
           'Eingabetaste: genau ein preview-dock mit dem Zustand der Ansicht');
        enter(true);
        enter(true);
        eq(ofType('preview-dock').length, 1, 'gehaltene Eingabetaste: nichts mehr');
        dock.fire('click');
        eq([ofType('preview-dock').length, msgs().length], [2, 2], 'Klick: noch einmal, sonst nichts');
        noLogs();
        """);

    [Fact]
    public void Reveal_setzt_Zeile_im_Text_und_Sprungmarke_mit_Suche_im_Markdown()
    {
        // Text: openDecision behält die Zeile und streicht die Suche.
        Check("""
            open();
            init(TXT, 'text');
            hostMsg(ok('p3', TXT, numbered(20)));
            posted.length = 0;
            host('preview-reveal', { tab: 'p3', view: null, line: 3, query: 'x', anchor: null, diffSource: null });
            const mark = one(article('p3'), 'preview__mark');
            eq([mark.hidden, mark.style.props['--preview-mark-index']], [false, '2'], 'Text: Zeile 3 markiert');
            eq([findBar('p3').hidden, inTab('p3')], [true, true], 'keine Suche, Fokus im Reiter');
            host('preview-reveal', { tab: 'p4', view: null, line: 9, query: null, anchor: null, diffSource: null });
            eq(mark.style.props['--preview-mark-index'], '2', 'Kennung p4: nichts');
            one(article('p3'), 'preview__dock').fire('click');
            eq([msgs().length, ofType('preview-dock')[0].state.query], [1, null], 'auch nicht als Suche vorgemerkt; sonst nichts an den Host');
            noLogs();
            """);
        // Markdown: Sprungmarke und Suche, keine Zeile.
        Check("""
            open();
            files();
            init(MD, 'doc');
            hostMsg(ok('p3', MD, '# Liesmich\n\nText x\n\n## Abschnitt 2\n\nmehr x'));
            const fwin = loadFrame(one(article('p3'), 'md-frame'),
              frameDoc(h('h1', { 'data-anchor': 'liesmich' }, 'Liesmich'), h('p', {}, 'Text x'), heading('abschnitt-2', 'Abschnitt 2', 300), h('p', {}, 'mehr x')));
            fwin.scrolls.length = 0;
            posted.length = 0;
            host('preview-reveal', { tab: 'p3', view: null, line: 3, query: 'x', anchor: 'abschnitt-2', diffSource: null });
            eq(fwin.scrolls[0], [0, 292], 'Sprungmarke gesetzt (8 px unter dem oberen Rand)');
            eq([findBar('p3').hidden, findInput('p3').value], [false, 'x'], 'Suche offen mit „x“');
            eq([byClass(article('p3'), 'preview__mark').length, byClass(article('p3'), 'preview__text').length], [0, 0], 'keine Text-Ansicht, keine markierte Zeile');
            one(article('p3'), 'preview__dock').fire('click');
            const st = ofType('preview-dock')[0].state;
            eq([st.line, st.query], [null, 'x'], 'keine Zeile vorgemerkt; Suchbegriff der offenen Suche');
            const scrolls = fwin.scrolls.length;
            host('preview-reveal', { tab: 'p4', view: null, line: null, query: 'y', anchor: 'liesmich', diffSource: null });
            eq([fwin.scrolls.length, findInput('p3').value], [scrolls, 'x'], 'Kennung p4: nichts');
            noLogs();
            """);
    }

    [Fact]
    public void Reveal_folgt_openDecision() => Check("""
        open();
        init(MD, 'doc');
        hostMsg(ok('p3', MD, '# Liesmich\n\ny'));
        posted.length = 0;
        host('preview-reveal', { tab: 'p3', view: 'changes', line: 7, query: 'y', anchor: null, diffSource: 'irgendwas' });
        eq([switchOf('p3').hidden, switchOf('p3').childNodes[1].getAttribute('aria-checked'), msgs()], [false, 'true', [{ type: 'file-changes', path: MD }]],
           '„Änderungen“, Quelle „In der Sitzung“ (eine ungültige Quelle zählt nicht)');
        host('file-changes', { path: MD, truncated: false, changes: [change('y')] });
        eq([findBar('p3').hidden, inTab('p3')], [true, true], 'keine Suche: openDecision streicht sie bei „Änderungen“ (K12)');
        host('preview-reveal', { tab: 'p3', view: 'changes', line: null, query: null, anchor: null, diffSource: 'head' });
        eq(ofType('git-diff'), [{ type: 'git-diff', path: MD }], 'Quelle „Gegen HEAD“ angefordert');
        noLogs();
        """);

    [Fact]   // Verdrahtung git + git-diff → Symbol „gelöscht“ im Block
    public void Gegen_HEAD_einer_geloeschten_Datei_zeigt_das_Symbol_geloescht() => Check("""
        open();
        const CS = 'C:\\p\\src\\app.cs';
        const diff = { path: CS, lines: [{ op: '@', text: '@@ -1,1 +0,0 @@' }, { op: '-', text: 'alt' }], added: 0, removed: 1, error: null };
        const symbol = () => one(article('p3'), 'change-block__symbol').textContent;
        init(CS, 'program', { view: 'changes', diffSource: 'head' });
        host('git-diff', diff);
        eq(symbol(), ICONS.changed, 'ohne git-Stand: Symbol „geändert“');
        host('git', { snapshot: { state: 'ok', version: 1, changedTotal: 1, changed: [{ path: CS, kind: 'deleted' }] } });
        host('git-diff', diff);
        eq(symbol(), ICONS.deleted, 'git kennt die Datei als gelöscht: Symbol „gelöscht“');
        noLogs();
        """);

    [Fact]
    public void Aktivieren_fragt_Gegen_HEAD_neu() => Check("""
        open();
        const CS = 'C:\\p\\src\\app.cs';
        init(CS, 'program', { view: 'changes', diffSource: 'head' });
        eq(msgs().slice(1), [{ type: 'git-diff', path: CS }], 'Programmdatei: kein preview-open, gleich „Gegen HEAD“');
        host('git-diff', { path: CS, lines: [{ op: '@', text: '@@ -1,1 +1,2 @@' }, { op: '+', text: 'neu' }], added: 1, removed: 0, error: null });
        document.activeElement = document.body;
        host('focus');
        eq([ofType('git-diff').length, inTab('p3')], [2, true], 'focus: noch einmal git-diff { path }, Fokus aus dem Nichts in den Reiter');
        const copy = buttons(head('p3'), 'Pfad kopieren')[0];
        copy.focus();
        host('focus');
        eq([ofType('git-diff').length, document.activeElement === copy], [3, true], 'Fokus auf einem Knopf bleibt dort');
        noLogs();
        """);

    [Fact]
    public void Datei_Links_gehen_ins_Hauptfenster_Sprungmarken_bleiben() => Check("""
        open();
        files();
        init(MD, 'doc');
        hostMsg(ok('p3', MD, '# Liesmich\n\n[Plan](plan.md#start) [Abschnitt](#abschnitt-2) [Selbst](LIESMICH.md#abschnitt-2) [Wurzel](/README.md) [Web](https://e.com/a)\n\n## Abschnitt 2\n'));
        const links = ['L1', 'L2', 'L3', 'L4', 'L5'].map(id => h('a', { 'data-link': id, class: 'md-link' }, id));
        const fdoc = frameDoc(h('h1', { 'data-anchor': 'liesmich' }, 'Liesmich'), h('p', {}, ...links), heading('abschnitt-2', 'Abschnitt 2', 300));
        const fwin = loadFrame(one(article('p3'), 'md-frame'), fdoc);
        posted.length = 0;
        const click = i => { fwin.scrollTo(0, 0); fwin.scrolls.length = 0; fdoc.fire('click', { target: links[i], button: 0 }); };
        click(0);
        eq(msgs(), [{ type: 'show-in-main', path: 'C:\\p\\docs\\plan.md', anchor: 'start' }], 'Link auf eine andere Datei: show-in-main mit Sprungmarke');
        click(1);
        eq([msgs().length, fwin.scrolls], [1, [[0, 292]]], 'Sprungmarke im Dokument: bleibt im Fenster');
        click(2);
        eq([msgs().length, fwin.scrolls], [1, [[0, 292]]], 'Link auf dieselbe Datei (andere Schreibweise) mit Sprungmarke: bleibt im Fenster');
        click(3);
        eq(msgs().slice(1), [{ type: 'show-in-main', path: 'C:\\p\\README.md' }], 'Wurzel-Link ohne Sprungmarke: nur path');
        click(4);
        eq(msgs().slice(2), [{ type: 'open-link', uri: 'https://e.com/a' }], 'Web-Link über den Host (UrlPolicy)');
        noLogs();
        """);

    [Fact]
    public void Tasten_des_Fensters()
    {
        Check("""
            const page = open();
            init(TXT, 'text');
            hostMsg(ok('p3', TXT, 'Zeile eins\nzwei'));
            posted.length = 0;
            const w = press('w', 0x57, { ctrlKey: true });
            eq([msgs(), w.defaultPrevented], [[{ type: 'command', name: 'close' }], true], 'Strg+W: command close');
            const f4 = press('F4', 0x73, { altKey: true });
            eq([ofType('command').length, f4.defaultPrevented], [2, true], 'Alt+F4: command close');
            press('w', 0x57, { ctrlKey: true, repeat: true });
            eq(ofType('command').length, 2, 'gehaltenes Strg+W: einmal');
            posted.length = 0;
            const ctrlF = press('f', 0x46, { ctrlKey: true });
            eq([findBar('p3').hidden, document.activeElement === findInput('p3'), ctrlF.defaultPrevented], [false, true, true], 'Strg+F: Suche im Reiter');
            bodyOf('p3').focus();
            press('Escape', 0x1b);
            eq([findBar('p3').hidden, msgs()], [true, []], 'Esc bei offener Suche: schließt sie, keine Nachricht');
            press('Escape', 0x1b);
            eq([msgs(), page.tab(), byClass(layer, 'preview').length, layer.hidden], [[], 'p3', 1, false], 'Esc ohne Suche: keine Nachricht, das Fenster bleibt');
            const swallowed = [['Strg+Tab', 'Tab', 0x09, { ctrlKey: true }], ['Strg+Umschalt+Tab', 'Tab', 0x09, { ctrlKey: true, shiftKey: true }],
              ['Strg+Bild↓', 'PageDown', 0x22, { ctrlKey: true }], ['Strg+Bild↑', 'PageUp', 0x21, { ctrlKey: true }],
              ['Strg+Umschalt+F', 'F', 0x46, { ctrlKey: true, shiftKey: true }], ['F12', 'F12', 0x7b, {}]];
            for (const [name, key, code, f] of swallowed) eq([press(key, code, f).defaultPrevented, msgs()], [true, []], name + ': verschluckt, keine Nachricht');
            eq([press('a', 0x41).defaultPrevented, press('F3', 0x72).defaultPrevented], [false, false], 'Buchstabe und F3 gehören dem Element');
            press('f', 0x46, { ctrlKey: true, defaultPrevented: true });
            eq(findBar('p3').hidden, true, 'eine schon genommene Taste wirkt nicht');
            noLogs();
            """);
        // Tasten aus dem Rahmen der Markdown-Vorschau kommen über onKey an dieselbe Behandlung.
        Check("""
            open();
            init(MD, 'doc');
            hostMsg(ok('p3', MD, '# Liesmich'));
            const fdoc = frameDoc(h('h1', { 'data-anchor': 'liesmich' }, 'Liesmich'));
            loadFrame(one(article('p3'), 'md-frame'), fdoc);
            posted.length = 0;
            const key = (k, keyCode, f = {}) => fdoc.fire('keydown', { key: k, code: k, keyCode, ctrlKey: false, shiftKey: false, altKey: false,
              metaKey: false, repeat: false, isComposing: false, target: fdoc.body, ...f });
            eq([key('Tab', 0x09, { ctrlKey: true }).defaultPrevented, msgs()], [true, []], 'Strg+Tab im Rahmen: verschluckt');
            key('f', 0x46, { ctrlKey: true });
            eq(findBar('p3').hidden, false, 'Strg+F im Rahmen: Suche');
            key('Escape', 0x1b);
            eq([findBar('p3').hidden, msgs()], [true, []], 'Esc im Rahmen: Suche zu, keine Nachricht');
            key('w', 0x57, { ctrlKey: true });
            eq(msgs(), [{ type: 'command', name: 'close' }], 'Strg+W im Rahmen: command close');
            noLogs();
            """);
    }

    [Fact]
    public void Nichts_erreicht_Claude() => Check("""
        const page = open();
        host('config', { terminal: { theme: 'light' } });
        files([{ path: MD, relPath: 'docs\\liesmich.md', hasChanges: true, lastChanged: 'a' }]);
        host('git', { snapshot: null });
        init(MD, 'doc');
        hostMsg(ok('p3', MD, '# Liesmich\n\n![Logo](logo.png) [Plan](plan.md) [Web](https://e.com/a)\n'));
        const links = ['L1', 'L2'].map(id => h('a', { 'data-link': id, class: 'md-link' }, id));
        const fdoc = frameDoc(h('h1', { 'data-anchor': 'liesmich' }, 'Liesmich'), h('p', {}, h('img', { 'data-img': 'I1', alt: 'Logo', class: 'md-img' }), ...links));
        loadFrame(one(article('p3'), 'md-frame'), fdoc);
        for (const link of links) fdoc.fire('click', { target: link, button: 0 });
        for (const text of ['Im Editor öffnen', 'Im Explorer zeigen', 'Pfad kopieren']) buttons(head('p3'), text)[0].fire('click');
        host('editor-choice', { request: 1, editors: [{ id: 'code', name: 'VS Code' }] });
        one(choice, 'editor-choice__cancel').fire('click');
        host('banner', { level: 'info', text: 'Andocken geht gerade nicht: Das Hauptfenster baut seine Anzeige neu auf.' });
        switchOf('p3').childNodes[1].fire('click'); // „Änderungen“ in der Sitzung → file-changes
        host('preview-reveal', { tab: 'p3', view: 'changes', line: null, query: null, anchor: null, diffSource: 'head' });
        host('focus');
        for (const [key, code, f] of [['w', 0x57, { ctrlKey: true }], ['F4', 0x73, { altKey: true }], ['F12', 0x7b, {}], ['F', 0x46, { ctrlKey: true, shiftKey: true }],
          ['Tab', 0x09, { ctrlKey: true }], ['Escape', 0x1b, {}], ['f', 0x46, { ctrlKey: true }], ['v', 0x56, { ctrlKey: true }], ['v', 0x56, { altKey: true }],
          ['Enter', 0x0d, {}], ['x', 0x58, {}]]) press(key, code, f);
        one(article('p3'), 'preview__dock').fire('click');
        bridge.receive('kein JSON');
        const allowed = ['preview-ready', 'preview-open', 'preview-image', 'file-changes', 'git-diff', 'open-file', 'reveal-file', 'editor-chosen',
          'clipboard-write', 'open-link', 'log', 'show-in-main', 'preview-dock', 'command'];
        const types = [...new Set(msgs().map(m => m.type))];
        eq(types.filter(t => !allowed.includes(t)), [], 'nur Nachrichten der festen Liste (PreviewWindowMessages)');
        eq([...new Set(ofType('command').map(m => m.name))], ['close'], 'command nur mit close (kein devtools, kein restart)');
        eq(types.filter(t => ['input', 'binary', 'resize', 'ready', 'paste-request', 'drop-files', 'preview-close', 'preview-undock', 'preview-reveal'].includes(t)), [],
           'nie input, binary, resize, ready, paste-request – nichts erreicht Claude');
        eq(allowed.filter(t => !types.includes(t)), [], 'der Ablauf hat jeden erlaubten Weg benutzt');
        eq(page.tab(), 'p3', 'das Fenster bleibt beim Reiter');
        """);

    [Fact]
    public void Terminalschema_aus_config() => Check("""
        // Plan „Terminal-Aussehen“, Task 2 (TA4, Ruling PF-3): Vorschau und Markdown liegen auf --term-background.
        const schemes = [];
        open({ setTermScheme: s => schemes.push(s) });
        host('config', { terminal: { theme: 'light', colorScheme: 'windows' } });
        host('config', { sidebar: {} });
        eq([schemes.length, schemes[0], schemes[1], themes], [2, 'windows', undefined, ['light', undefined]], 'Schema wie das Thema, fehlt es: undefined');
        noLogs();
        """);

    [Fact]
    public void Farbschema_aus_config() => Check("""
        open();
        host('config', { terminal: { theme: 'light' } });
        host('config', { terminal: { theme: 'system', fontSize: 14 } });
        host('config', { sidebar: {} });
        eq(themes, ['light', 'system', null], 'config.terminal.theme an setTheme; fehlt es, undefined (Standard „system“)');
        noLogs();
        """);

    [Fact]
    public void Hinweise_und_Öffnen_mit_geben_den_Fokus_in_die_Vorschau() => Check("""
        open();
        init(TXT, 'text');
        hostMsg(ok('p3', TXT, 'eins'));
        host('banner', { level: 'info', text: 'Pfad gesperrt.' });
        eq([byClass(banners, 'banner').length, banners.textContent.includes('Pfad gesperrt.')], [1, true], 'Hinweis in #banners');
        one(banners, 'banner__close').fire('click', { type: 'click', detail: 1 });
        eq([byClass(banners, 'banner').length, inTab('p3')], [0, true], '✕: Hinweis weg, Fokus in der Vorschau');
        const edit = buttons(head('p3'), 'Im Editor öffnen')[0];
        edit.focus();
        posted.length = 0;
        host('editor-choice', { request: 4, editors: [{ id: 'code', name: 'VS Code' }] });
        eq([choice.hidden, choice.contains(document.activeElement)], [false, true], 'Dialog „Öffnen mit …“ offen, Fokus darin');
        buttons(choice, 'VS Code')[0].fire('click');
        eq([msgs(), choice.hidden, document.activeElement === edit], [[{ type: 'editor-chosen', request: 4, choice: 'code' }], true, true],
           'editor-chosen, Fokus zurück auf „Im Editor öffnen“ in der Vorschau');
        noLogs();
        """);

    [Fact]
    public void Nachrichten_fremder_Reiter_verworfen() => Check("""
        open();
        init(TXT, 'text');
        hostMsg(ok('p4', TXT, 'fremd'));
        eq(one(article('p3'), 'preview__placeholder').textContent, 'Lade …', 'preview für p4: verworfen');
        host('preview-image', { tab: 'p4', id: 'i1', state: 'ok', mime: 'image/png', data: 'iVBO' });
        host('preview-reveal', { tab: 'p4', view: 'changes', line: null, query: null, anchor: null, diffSource: null });
        eq(switchOf('p3').hidden, true, 'preview-reveal für p4: verworfen');
        host('file-changes', { path: 'C:\\p\\andere.txt', truncated: false, changes: [change()] });
        host('git-diff', { path: 'C:\\p\\andere.txt', lines: [], added: 0, removed: 0, error: null });
        eq(one(article('p3'), 'preview__placeholder').textContent, 'Lade …', 'Antworten für einen anderen Pfad: nichts');
        hostMsg(ok('p3', TXT, 'eigen'));
        eq(one(article('p3'), 'preview__text').textContent, 'eigen', 'eigener Reiter: gezeichnet');
        // Schreibweise des Hosts (aufgelöster 8.3-Kurzname, wie views.setPath der Hauptseite)
        hostMsg(ok('p3', 'C:\\p\\NOTIZE~1.TXT', 'eigen'));
        eq(one(article('p3'), 'preview__path').getAttribute('title'), 'C:\\p\\NOTIZE~1.TXT', 'Pfad des Hosts übernommen');
        noLogs();
        """);

    /// <summary>Kopf des Vorschaufensters in Englisch – „Dock“ statt „Andocken“.</summary>
    [Fact]
    public void Fenster_englisch() => CheckWith("?lang=en", """
        open();
        init(MD, 'doc');
        hostMsg(ok('p3', MD, 'Titel', { relPath: 'docs\liesmich.md' }));
        const hd = head('p3');
        const actions = walk(hd, n => n.tagName === 'BUTTON' && n.className.split(' ').includes('preview__action') && !n.className.split(' ').includes('preview__dock'))
          .map(b => b.childNodes[1].textContent);
        eq(actions, ['Open in editor', 'Show in Explorer', 'Copy path'], 'drei Aktionen');
        const dock = one(hd, 'preview__dock');
        eq([one(dock, 'preview__label').textContent, dock.getAttribute('title'), dock.getAttribute('aria-label')],
           ['Dock', 'Back to the Cockpit tab bar', 'Dock'], '„Dock“');
        const copy = walk(hd, n => n.tagName === 'BUTTON' && n.textContent.endsWith('Copy path'))[0];
        copy.fire('click');
        eq(copy.childNodes[1].textContent, 'Copied', 'Kopiert');
        """);
}
