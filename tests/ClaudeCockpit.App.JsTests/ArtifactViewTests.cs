// ArtifactViewTests.cs
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class ArtifactViewTests
{
    private const string Setup = """
        const sidebarEl = node('aside', 'sidebar', 'sidebar');
        const panel = node('div', 'sidebar-panel-artifacts', 'sidebar__panel artifacts-panel');
        const listBox = node('div', null, 'files-group');
        const listRow = node('button', null, 'artifact-row__main');
        listBox.append(listRow);
        panel.append(listBox);
        sidebarEl.append(panel);
        const terminal = node('textarea', 'terminal-input');
        document.body.append(terminal, sidebarEl);
        terminal.focus();
        const sent = [];
        const sidebarCalls = [];
        let sidebarOpen = false;
        let tab = 'agents';
        const sidebar = {
          isOpen: () => sidebarOpen,
          currentTab: () => tab,
          open() { sidebarCalls.push('open'); sidebarOpen = true; },
          selectTab(id) { sidebarCalls.push(`tab:${id}`); tab = id; },
          wide(on) { sidebarCalls.push(`wide:${on}`); },
        };
        let overlapping = false;
        const overlays = { overlaps: () => overlapping, changed() {}, track() {} };
        let listFocus = 0;
        const covers = [];
        const noticeTimers = [];
        const noticeCleared = [];
        const view = createArtifactView(panel, {
          send: (type, fields) => sent.push([type, fields]),
          sidebar, overlays, doc: document, win: null,
          onListFocus: () => { listFocus++; },
          onCover: covered => covers.push(covered),
          setTimer: (fn, ms) => noticeTimers.push({ fn, ms }), clearTimer: id => noticeCleared.push(id),
        });
        layout = n => (n.className.split(' ').includes('artifact-view__surface') ? { left: 1300, top: 80, right: 1900, bottom: 860 } : null);
        const root = one(panel, 'artifact-view');
        const btn = cls => one(root, cls);
        const shownIn = n => { for (let x = n; x; x = x.parentNode) if (x.hidden) return false; return true; };
        // Sichtbare Texte (nicht unter hidden) in der Reihenfolge des Baums, ohne leere.
        const words = t => { const w = plainWords(t); return w === '' ? t : w; };
        // Sichtbare Wörter ohne die Symbole (.wb-icon, eigene Elemente; UX Teil 2, Task 10): genau der Text, kein plainWords.
        const isGlyph = n => n.className.split(' ').includes('wb-icon');
        const texts = (from = root) => walk(from, n => n.childNodes.some(c => c.nodeType === 3) && shownIn(n) && !isGlyph(n)).map(n => n.textContent).filter(t => t !== '');
        const glyphs = (from = root) => walk(from, n => isGlyph(n) && shownIn(n)).map(n => n.textContent);
        const status = (phase, f = {}) => ({ type: 'artifact-view', phase, key: 'k1', title: 'Cockpit – Entwurf', detached: false, reason: null, ...f });
        const bounds = () => sent.filter(s => s[0] === 'artifact-view-bounds').map(s => s[1]);
        const others = () => sent.filter(s => s[0] !== 'artifact-view-bounds');
        const press = cls => btn(cls).fire('click', { detail: 1 });

        """;

    private static void CheckView(string body) =>
        JsModule.Load("artifact-view.js", "artifact-view-policy.js", "icons.js").Check(AgentWindowDom.FakeDom + Setup + body);

    [Fact]
    public void Texte_je_Phase_genau() => CheckView("""
        eq([root.hidden, panel.dataset.artifactView], [true, undefined], 'vor der ersten Meldung: nichts, die Liste bleibt');
        view.update(status('consent'));
        eq([root.hidden, panel.dataset.artifactView], [false, 'docked'], 'angedockt: Kopf und Fläche statt der Liste');
        eq(texts(one(root, 'artifact-view__head')), ['Liste', 'Cockpit – Entwurf', 'Im Browser öffnen'],
           'Kopf im Hinweis: „Abdocken“ erst, wenn etwas angezeigt wird');
        eq(VIEW_ICONS, { back: 'back', browser: 'external', undock: 'release', dock: 'reframe', reload: 'refresh' }, 'Symbolnamen der Knöpfe');
        eq(STATE_ICONS, { consent: 'info', loading: 'running', failed: 'error', blocked: 'warn' }, 'Symbolnamen der Zustände');
        eq(glyphs(one(root, 'artifact-view__head')), [ICONS[VIEW_ICONS.back], ICONS[VIEW_ICONS.browser]], 'Kopf im Hinweis: Symbole „Liste“ und „Im Browser öffnen“');
        eq(glyphs(one(root, 'artifact-view__surface')), [ICONS[STATE_ICONS.consent]], 'Hinweis: Symbol „info“, „Weiter“ ohne Symbol');
        eq(texts(one(root, 'artifact-view__surface')),
           ['Du meldest dich direkt bei claude.ai an. Das Cockpit liest keine Anmeldedaten. claude.ai setzt eigene Cookies, auch zur Analyse (im Banner ablehnbar).', 'Weiter'],
           'Hinweis vor der ersten Anmeldung mit „Weiter“ (genau)');
        view.update(status('loading'));
        eq(texts(one(root, 'artifact-view__head')), ['Liste', 'Cockpit – Entwurf', 'Lädt …', 'Im Browser öffnen', 'Abdocken'], 'Kopf beim Laden (genau)');
        eq(glyphs(one(root, 'artifact-view__head')), [ICONS[VIEW_ICONS.back], ICONS.running, ICONS[VIEW_ICONS.browser], ICONS[VIEW_ICONS.undock]], 'Symbole im Kopf');
        eq([texts(one(root, 'artifact-view__surface')), glyphs(one(root, 'artifact-view__surface'))], [['claude.ai lädt …'], [ICONS.running]], 'Laden');
        view.update(status('shown'));
        eq(texts(one(root, 'artifact-view__surface')), [], 'angezeigt: die Fläche ist leer (das native Fenster liegt darüber)');
        view.update(status('failed', { reason: 'load-failed' }));
        eq(texts(one(root, 'artifact-view__surface')), ['Die Seite ließ sich nicht laden.', 'Neu laden', 'Im Browser öffnen'], 'Fehler beim Laden');
        eq(glyphs(one(root, 'artifact-view__surface')), [ICONS[STATE_ICONS.failed], ICONS[VIEW_ICONS.reload], ICONS[VIEW_ICONS.browser]], 'Fehler: Symbol, „Neu laden“ und „Im Browser öffnen“ mit Symbol');
        eq(one(root, 'artifact-view__state').dataset.level, 'error', 'Stufe als Farbe (dazu Symbol und Text)');
        view.update(status('failed', { reason: 'crashed' }));
        eq(texts(one(root, 'artifact-view__surface'))[0], 'Die Anzeige ist abgestürzt.', 'Absturz');
        view.update(status('blocked', { reason: 'folder' }));
        eq(texts(one(root, 'artifact-view__surface')), ['Anzeige gesperrt: fremder Datenordner. Das Artefakt öffnet im Browser.', 'Im Browser öffnen'], 'gesperrt');
        eq(glyphs(one(root, 'artifact-view__surface'))[0], ICONS[STATE_ICONS.blocked], 'gesperrt: Symbol „warn“');
        eq(texts(one(root, 'artifact-view__head')), ['Liste', 'Cockpit – Entwurf', 'Im Browser öffnen'], 'gesperrt: kein „Abdocken“');
        view.update(status('loading', { title: '' }));
        eq(texts(one(root, 'artifact-view__head'))[1], 'claude.ai', 'ohne Titel: „claude.ai“');
        eq(one(root, 'artifact-view__title').attrs.title, 'claude.ai', 'Tooltip = voller Titel');
        view.update(status('closed', { key: null }));
        eq([root.hidden, panel.dataset.artifactView], [true, undefined], 'zu: wieder die Liste');
        """);

    // Während „loading“ deckt das native Fenster die Fläche; der Kopf sagt „Lädt …“ mit drehendem Symbol.
    [Fact]
    public void Kopf_zeigt_Laedt_nur_beim_Laden() => CheckView("""
        const loadingEl = () => one(root, 'artifact-view__loading');
        eq([loadingEl().hidden, loadingEl().dataset.state, loadingEl().attrs['aria-hidden']], [true, 'running', 'true'], 'vor der Meldung verborgen, fester Zustand running, nicht angesagt');
        view.update(status('loading'));
        const el1 = loadingEl();
        eq([el1.hidden, texts(el1), glyphs(el1), one(el1, 'wb-icon').className.split(' ').includes('wb-icon--spin')],
           [false, ['Lädt …'], [ICONS.running], true], 'loading: Symbol running dreht, Wort „Lädt …“');
        view.update(status('loading', { title: 'Anderer' }));
        eq([loadingEl() === el1, el1.hidden], [true, false], 'dasselbe Element über zwei loading-Meldungen');
        for (const phase of ['shown', 'consent']) { view.update(status(phase)); eq(loadingEl().hidden, true, 'verborgen bei ' + phase); }
        view.update(status('failed', { reason: 'load-failed' }));
        eq(loadingEl().hidden, true, 'verborgen bei failed');
        view.update(status('loading'));
        view.update(status('closed', { key: null }));
        eq(loadingEl().hidden, true, 'verborgen bei closed');
        """);

    [Fact]
    public void Kopfknoepfe_tragen_title_und_behalten_ihr_Wort() => CheckView("""
        view.update(status('loading'));
        eq([btn('artifact-view__browser').attrs.title, btn('artifact-view__undock').attrs.title], ['Im Browser öffnen', 'Abdocken'], 'title = Wort');
        eq([one(btn('artifact-view__browser'), 'button__label').textContent, one(btn('artifact-view__undock'), 'button__label').textContent],
           ['Im Browser öffnen', 'Abdocken'], 'das Wort bleibt im Knoten (nur sichtbar versteckt, nie display: none)');
        eq(btn('artifact-view__back').attrs.title, undefined, '„Liste“ behält sein Wort ohne title');
        """);

    [Fact]
    public void Flaeche_wird_bei_gleichem_Rechteck_nicht_doppelt_gemeldet() => CheckView("""
        sidebarOpen = true; tab = 'artifacts';
        view.update(status('loading'));
        nextFrame();
        const n = bounds().length;
        view.update(status('loading'));
        nextFrame();
        view.update(status('shown'));
        nextFrame();
        eq(bounds().length, n, 'gleiche Fläche: keine zweite artifact-view-bounds');
        """);

    [Fact]
    public void Knoepfe_senden_die_Nachrichten() => CheckView("""
        view.update(status('consent'));
        press('artifact-view__consent');
        view.update(status('failed', { reason: 'load-failed' }));
        press('artifact-view__reload');
        press('artifact-view__state-browser');
        press('artifact-view__browser');
        press('artifact-view__undock');
        press('artifact-view__back');
        eq(others(), [['artifact-view-consent', {}], ['artifact-view-reload', {}], ['artifact-view-browser', {}], ['artifact-view-browser', {}],
                      ['artifact-view-undock', {}], ['artifact-view-close', {}]],
           '„Weiter“, „Neu laden“, „Im Browser öffnen“ (Fläche und Kopf), „Abdocken“, „← Liste“');
        sent.length = 0;
        const enter = btn('artifact-view__back').fire('keydown', { key: 'Enter' });
        btn('artifact-view__back').fire('keydown', { key: 'Enter', repeat: true });
        eq([others(), enter.prevented], [[['artifact-view-close', {}]], true], 'Eingabetaste: einmal, ohne Klick des Browsers');
        """);

    [Fact]
    public void Abgedockt_zeigt_Im_eigenen_Fenster_und_meldet_unsichtbar() => CheckView("""
        sidebarOpen = true; tab = 'artifacts';
        view.update(status('shown'));
        nextFrame();
        eq(bounds().at(-1), { visible: true, x: 1300, y: 80, width: 600, height: 780 }, 'angedockt: Fläche sichtbar');
        view.update(status('loading', { detached: true }));   // Abdocken geht über „laden“ (R-T2e)
        eq([panel.dataset.artifactView, one(root, 'artifact-view__head').hidden, one(root, 'artifact-view__surface').hidden],
           ['detached', true, true], 'abgedockt: kein Kopf, keine Fläche; die Liste bleibt sichtbar');
        eq(texts(), ['Cockpit – Entwurf', '·', 'Im eigenen Fenster', 'Andocken'], 'Zeile „‹Titel› · Im eigenen Fenster“ mit „Andocken“ (M1)');
        view.update(status('loading', { detached: true, title: '' }));
        eq(texts().slice(0, 3), ['claude.ai', '·', 'Im eigenen Fenster'], 'ohne Titel: „claude.ai · Im eigenen Fenster“');
        nextFrame();
        eq(bounds().at(-1), { visible: false, x: 0, y: 0, width: 0, height: 0 }, 'abgedockt: unsichtbar gemeldet');
        press('artifact-view__dock');
        eq(others(), [['artifact-view-dock', {}]], '„Andocken“ → artifact-view-dock');
        eq(sidebarCalls.filter(c => c.startsWith('wide')), ['wide:true', 'wide:false'], 'abgedockt: Schublade wieder schmal');
        """);

    [Fact]
    public void Flaeche_gebuendelt_und_nur_bei_Aenderung() => CheckView("""
        sidebarOpen = true; tab = 'artifacts';
        view.update(status('loading'));
        view.reportBounds(); view.reportBounds();
        eq(bounds().length, 0, 'vor dem nächsten Bild nichts');
        nextFrame();
        eq(bounds(), [{ visible: true, x: 1300, y: 80, width: 600, height: 780 }], 'ein Bild: eine Meldung');
        view.reportBounds(); nextFrame();
        resize(); nextFrame();
        eq(bounds().length, 1, 'gleiche Fläche: keine zweite Meldung (auch nach ResizeObserver)');
        overlapping = true; view.reportBounds(); nextFrame();
        eq(bounds().at(-1).visible, false, 'Menü oder Dialog ragt hinein: unsichtbar');
        overlapping = false; view.reportBounds(); nextFrame();
        eq(bounds().at(-1).visible, true, 'Menü zu: wieder sichtbar');
        tab = 'files'; view.reportBounds(); nextFrame();
        eq(bounds().at(-1).visible, false, 'anderer Reiter: unsichtbar');
        tab = 'artifacts'; view.reportBounds(); nextFrame();
        eq(bounds().at(-1).visible, true, 'zurück auf „Artefakte“: sichtbar');
        sidebarOpen = false; view.reportBounds(); nextFrame();
        eq(bounds().at(-1).visible, false, 'Schublade zu: unsichtbar');
        sidebarOpen = true; layout = n => (n.className.split(' ').includes('artifact-view__surface') ? { left: 1000, top: 80, right: 1900, bottom: 860 } : null);
        resize(); nextFrame();
        eq(bounds().at(-1), { visible: true, x: 1000, y: 80, width: 900, height: 780 }, 'ResizeObserver der Fläche: neue Lage');
        view.update(status('closed', { key: null })); nextFrame();
        eq(bounds().at(-1).visible, false, 'zu: unsichtbar');
        eq(bounds().map(b => b.visible), [true, false, true, false, true, false, true, false], 'jede Änderung genau einmal');
        """);

    [Fact]
    public void Breite_nur_beim_Wechsel() => CheckView("""
        view.update(status('consent'));
        view.update(status('loading'));
        view.update(status('shown'));
        view.update(status('loading', { key: 'k2' }));
        view.update(status('closed', { key: null }));
        view.update(status('closed', { key: null }));
        eq(sidebarCalls.filter(c => c.startsWith('wide')), ['wide:true', 'wide:false'], 'breit beim Öffnen, schmal nach „← Liste“, nicht je Meldung');
        """);

    [Fact]
    public void Schublade_geht_nicht_bei_jeder_Meldung_auf() => CheckView("""
        view.update(status('loading'));
        eq(sidebarCalls.filter(c => !c.startsWith('wide')), ['open', 'tab:artifacts'], 'aus „zu“: Schublade auf, Reiter „Artefakte“');
        sidebarCalls.length = 0;
        sidebarOpen = false;           // der Owner klappt die Schublade ein
        view.update(status('shown'));
        view.update(status('failed', { reason: 'load-failed' }));
        view.update(status('loading'));
        eq(sidebarCalls, [], 'gleicher Schlüssel: bleibt zu, auch nach Fehler und erneutem Laden');
        view.update(status('loading', { key: 'link:0123456789abcdef' }));
        eq(sidebarCalls, ['open', 'tab:artifacts'], 'neuer Schlüssel (auch link:‹Hex›, R-P2): wieder auf');
        sidebarCalls.length = 0;
        view.update(status('loading', { key: 'link:0123456789abcdef', detached: true }));
        view.update(status('shown', { key: 'link:0123456789abcdef', detached: true }));
        eq(sidebarCalls.filter(c => !c.startsWith('wide')), [], 'abgedockt: Schublade bleibt, wie sie ist');
        view.update(status('loading', { key: 'link:0123456789abcdef' }));
        eq(sidebarCalls.filter(c => !c.startsWith('wide')), ['open', 'tab:artifacts'], 'angedockt aus „abgedockt“: auf');
        sidebarCalls.length = 0;
        view.update(status('closed', { key: null }));
        eq(sidebarCalls.filter(c => !c.startsWith('wide')), [], '„← Liste“: Schublade bleibt offen');
        eq(document.activeElement === terminal, true, 'nichts nimmt dem Terminal den Fokus');
        """);

    [Fact]
    public void Fokus_back_und_aus_der_Liste() => CheckView("""
        view.update(status('shown'));
        eq(document.activeElement === terminal, true, 'Meldung bewegt den Fokus nicht aus dem Terminal');
        view.focusBack();
        eq(document.activeElement === btn('artifact-view__back'), true, 'artifact-view-focus back (Umschalt+F6): „← Liste“');
        view.update(status('closed', { key: null }));
        eq(listFocus, 1, '„← Liste“ verschwindet mit dem Fokus darauf: Fokus in die Liste (onListFocus)');
        listRow.focus();
        view.update(status('loading', { key: 'k3' }));
        eq(document.activeElement === btn('artifact-view__back'), true, 'Fokus lag in der Liste, die jetzt verdeckt ist: „← Liste“');
        btn('artifact-view__undock').focus();
        view.update(status('loading', { key: 'k3', detached: true }));
        eq(document.activeElement === btn('artifact-view__dock'), true, 'Knopf mit dem Fokus verschwindet beim Abdocken: „Andocken“');
        view.focusBack();
        eq(document.activeElement === btn('artifact-view__dock'), true, 'abgedockt: back → „Andocken“');
        view.update(status('consent', { key: 'k4' }));
        btn('artifact-view__consent').focus();
        view.update(status('loading', { key: 'k4' }));
        eq(document.activeElement === btn('artifact-view__back'), true, '„Weiter“ verschwindet: „← Liste“');
        """);

    [Fact]
    public void Nie_ein_Link_an_den_Host() => CheckView("""
        sidebarOpen = true; tab = 'artifacts';
        const link = 'https://claude.ai/artifact/abc-123';
        view.update(status('consent', { key: link, title: `Siehe ${link}` }));
        press('artifact-view__consent');
        view.update(status('failed', { key: link, reason: 'load-failed' }));
        press('artifact-view__reload'); press('artifact-view__state-browser'); press('artifact-view__browser'); press('artifact-view__undock');
        view.update(status('shown', { key: link, detached: true }));
        press('artifact-view__dock');
        view.update(status('shown', { key: link }));
        nextFrame();
        press('artifact-view__back');
        eq(sent.length > 6, true, 'es wurde gesendet');
        eq(sent.filter(s => JSON.stringify(s).includes('claude.ai') || JSON.stringify(s).includes('https:')), [],
           'kein send trägt einen Link, einen Schlüssel in Linkform oder den Titel');
        eq([...new Set(sent.map(s => s[0]))].sort(), ['artifact-view-bounds', 'artifact-view-browser', 'artifact-view-close',
           'artifact-view-consent', 'artifact-view-dock', 'artifact-view-reload', 'artifact-view-undock'], 'nur die Nachrichten der Bridge');
        """);

    [Fact]
    public void Eigenes_Oeffnen_zeigt_die_Schublade_sofort() => CheckView("""
        view.reveal();
        eq([sidebarCalls, sidebarOpen, tab], [['open', 'tab:artifacts'], true, 'artifacts'], 'zu: Schublade auf, Reiter „Artefakte“ (der Stand des Hosts folgt)');
        view.update(status('shown'));
        sidebarCalls.length = 0;
        sidebarOpen = false; tab = 'files';
        view.update(status('shown'));
        eq(sidebarCalls.filter(c => !c.startsWith('wide')), [], 'gleicher Stand vom Host: bleibt zu (Regel des Plans)');
        view.reveal();
        eq([sidebarCalls, sidebarOpen, tab], [['open', 'tab:artifacts'], true, 'artifacts'], 'dasselbe Artefakt erneut gewünscht: sofort auf');
        sidebarCalls.length = 0;
        view.update(status('shown', { detached: true }));
        sidebarCalls.length = 0;
        sidebarOpen = false;
        view.reveal();
        eq(sidebarCalls, [], 'abgedockt: nichts (der Host holt das Fenster nach vorn)');
        eq(document.activeElement === terminal, true, 'der Fokus bleibt');
        """);

    // Fix „Mehrfachklick auf ein Artefakt“ (2026-12-01): artifact-view-focus „reveal“ – Strg+Klick auf das schon offene Artefakt
    // öffnet die Schublade und lässt den Kopf kurz aufleuchten; ein weiterer Klick verlängert, der Fokus bleibt.
    [Fact]
    public void Schon_offenes_Artefakt_leuchtet_kurz_auf() => CheckView("""
        view.update(status('shown'));
        sidebarCalls.length = 0;
        sidebarOpen = false; tab = 'files';
        eq(view.revealAgain(), true, 'angedockt offen: gezeigt');
        eq([sidebarCalls, sidebarOpen, tab], [['open', 'tab:artifacts'], true, 'artifacts'], 'eingeklappt, anderer Reiter: auf und nach vorn');
        eq(root.dataset.noticed, 'true', 'der Kopf leuchtet');
        eq(noticeTimers.length, 1, 'ein Zeitgeber');
        eq(view.revealAgain(), true, 'noch ein Klick');
        eq([noticeTimers.length, noticeCleared], [2, [1]], 'der alte Zeitgeber ist aufgehoben');
        noticeTimers[1].fn();
        eq(root.dataset.noticed, undefined, 'danach wieder wie vorher');
        eq(document.activeElement === terminal, true, 'der Fokus bleibt');
        """);

    // Nach einem Fehler lädt der Klick neu – Schublade und Kopf ja, aber nicht „schon offen“.
    [Theory]
    [InlineData("loading")]
    [InlineData("failed")]
    [InlineData("blocked")]
    [InlineData("consent")]
    public void Ohne_gezeigte_Seite_kein_Hinweis_schon_offen(string phase) => CheckView($$"""
        view.update(status('shown'));
        view.update(status('{{phase}}'));
        sidebarCalls.length = 0;
        eq(view.revealAgain(), false, 'kein Hinweis „schon offen“');
        eq([sidebarCalls, root.dataset.noticed], [['open', 'tab:artifacts'], 'true'], 'Schublade auf, Kopf leuchtet');
        """);

    [Fact]
    public void Abgedockt_und_zu_leuchtet_nichts() => CheckView("""
        eq(view.revealAgain(), false, 'zu');
        view.update(status('shown', { detached: true }));
        sidebarCalls.length = 0;
        eq(view.revealAgain(), false, 'abgedockt');
        eq([sidebarCalls, root.dataset.noticed, noticeTimers.length], [[], undefined, 0], 'nichts');
        """);

    [Fact]
    public void Schliessen_beendet_das_Aufleuchten() => CheckView("""
        view.update(status('shown'));
        view.revealAgain();
        view.update(status('closed'));
        eq([root.dataset.noticed, noticeCleared], [undefined, [1]], 'zu: kein Aufleuchten, kein Zeitgeber');
        """);

    // onCover meldet nur den Wechsel „belegt“ (angedockt, Phase nicht zu) ↔ „frei“.
    [Fact]
    public void Belegt_den_Reiter_nur_angedockt() => CheckView("""
        view.update(status('consent'));
        view.update(status('loading'));
        view.update(status('shown'));
        view.update(status('loading', { detached: true }));
        view.update(status('loading'));
        view.update(status('closed', { key: null }));
        view.update(status('closed', { key: null }));
        eq(covers, [true, false, true, false], 'belegt beim Andocken, frei beim Abdocken und nach „← Liste“, nicht je Meldung');
        """);

    // ---------- Kopfseite des Fensters ----------

    private const string WindowSetup = """
        const ids = { 'aw-title': 'span', 'aw-symbol': 'span', 'aw-state': 'span', 'aw-consent': 'button', 'aw-reload': 'button',
          'aw-browser': 'button', 'aw-dock': 'button' };
        const head = node('header', 'aw-head', 'aw-head');
        for (const [id, tag] of Object.entries(ids)) head.append(node(tag, id));
        head.append(node('div', 'banners', 'banner-stack aw-head__banners'));
        const stateBox = node('span', 'aw-state-box', 'aw-head__state');
        head.append(stateBox);
        document.body.append(head);
        const byId = id => document.getElementById(id);
        const sent = [];
        const handlers = {};
        const themes = [];
        const bridge = { send: (type, fields) => sent.push([type, fields]), on: (type, fn) => { handlers[type] = fn; }, log() {} };
        const make = (extra = {}) => createArtifactWindow({ bridge, byId, doc: document, startBridge: () => sent.push(['start-bridge']), setTheme: t => themes.push(t), ...extra });
        const shownIn = n => { for (let x = n; x; x = x.parentNode) if (x.hidden) return false; return true; };
        const words = t => { const w = plainWords(t); return w === '' ? t : w; };
        const visible = () => Object.keys(ids).filter(id => shownIn(byId(id)) && byId(id).textContent !== '').map(id => [id, words(byId(id).textContent)]);
        const status = (phase, f = {}) => ({ type: 'artifact-view', phase, key: 'k1', title: 'Entwurf', detached: true, reason: null, ...f });

        """;

    private static void CheckWindow(string body) =>
        JsModule.Load("artifact-window.js", "artifact-view-policy.js", "banner-bar.js", "icons.js").Check(AgentWindowDom.FakeDom + WindowSetup + "const page = make();\n" + body);

    private static void CheckWindowNoDock(string body) =>
        JsModule.Load("artifact-window.js", "artifact-view-policy.js", "banner-bar.js", "icons.js").Check(AgentWindowDom.FakeDom + WindowSetup + "const page = make({ canDock: false });\n" + body);

    // das Fenster der Anzeige der Zentrale hat keinen Knopf „Andocken“ (die Zentrale
    // hat keine Schublade); der Handschlag bleibt derselbe, dock wird nie gesendet, der Fokus der Rückwege geht auf „Im Browser öffnen“.
    [Fact]
    public void Ohne_Andocken_ist_der_Knopf_verborgen_und_dock_wird_nie_gesendet() => CheckWindowNoDock("""
        page.start();
        page.start();
        eq(sent, [['start-bridge'], ['artifact-window-ready', {}]], 'Handschlag unverändert');
        eq(byId('aw-dock').hidden, true, 'Knopf „Andocken“ von Anfang an verborgen (kein Aufblitzen)');
        handlers['artifact-view'](status('shown'));
        eq(visible(), [['aw-title', 'Entwurf'], ['aw-browser', 'Im Browser öffnen']], 'angezeigt: Titel und „Im Browser öffnen“, kein „Andocken“');
        handlers['artifact-view'](status('failed', { reason: 'crashed', title: '' }));
        eq(visible().map(v => v[0]), ['aw-symbol', 'aw-state', 'aw-reload', 'aw-browser'], 'auch bei Fehler ohne „Andocken“ (ohne Titel keine Titelstelle)');
        sent.length = 0;
        byId('aw-dock').fire('click', { detail: 1 });
        byId('aw-browser').fire('click', { detail: 1 });
        eq(sent, [['artifact-view-browser', {}]], 'dock wird nie gesendet');
        """);

    [Fact]
    public void Ohne_Andocken_Fokus_nach_Banner_und_back_auf_Im_Browser_oeffnen() => CheckWindowNoDock("""
        page.start();
        handlers['artifact-view'](status('shown'));
        handlers.banner({ type: 'banner', level: 'info', text: 'Ein Hinweis.' });
        one(byId('banners').childNodes[0], 'banner__close').fire('click', { detail: 1 });
        eq(document.activeElement === byId('aw-browser'), true, '✕ am Hinweis: Fokus auf „Im Browser öffnen“');
        byId('aw-title').focus();
        handlers['artifact-view-focus']({ target: 'back' });
        eq(document.activeElement === byId('aw-browser'), true, 'Umschalt+F6 („back“): „Im Browser öffnen“');
        handlers['artifact-view-focus']({ target: 'head' });
        eq(document.activeElement === byId('aw-browser'), true, 'F6 („head“): ebenso');
        """);

    [Fact]
    public void Mit_Andocken_bleibt_der_Knopf_sichtbar_und_der_Standard() => CheckWindow("""
        page.start();
        handlers['artifact-view'](status('shown'));
        eq([byId('aw-dock').hidden === true, visible().map(v => v[0])], [false, ['aw-title', 'aw-browser', 'aw-dock']], 'Standard: mit „Andocken“');
        """);

    [Fact]
    public void Fenster_Handschlag_Knoepfe_und_Texte() => CheckWindow("""
        page.start();
        page.start();
        eq(sent, [['start-bridge'], ['artifact-window-ready', {}]], 'start: Empfänger, dann genau einmal artifact-window-ready');
        handlers.config({ terminal: { theme: 'light' } });
        eq(themes, ['light'], 'config → Farbschema');
        handlers['artifact-view'](status('shown'));
        eq(visible(), [['aw-title', 'Entwurf'], ['aw-browser', 'Im Browser öffnen'], ['aw-dock', 'Andocken']], 'angezeigt: Titel, „Im Browser öffnen“, „Andocken“');
        handlers['artifact-view'](status('loading'));
        eq(visible(), [['aw-title', 'Entwurf'], ['aw-symbol', ICONS[STATE_ICONS.loading]], ['aw-state', 'Lädt …'], ['aw-browser', 'Im Browser öffnen'], ['aw-dock', 'Andocken']], 'Laden: „claude.ai“ steht als Marke links (R0-17)');
        eq(byId('aw-state').attrs.title, 'Lädt …', 'Tooltip des Zustands = sein Text');
        handlers['artifact-view'](status('failed', { reason: 'crashed', title: '' }));
        eq([byId('aw-title').textContent, byId('aw-title').getAttribute('title')], ['', null], 'ohne Titel bleibt die Titelstelle leer (die Marke sagt schon „claude.ai“)');
        eq(visible(), [['aw-symbol', ICONS[STATE_ICONS.failed]], ['aw-state', 'Die Anzeige ist abgestürzt.'], ['aw-reload', 'Neu laden'],
                       ['aw-browser', 'Im Browser öffnen'], ['aw-dock', 'Andocken']], 'Absturz mit „Neu laden“');
        handlers['artifact-view'](status('blocked', { reason: 'debug-switch' }));
        eq(byId('aw-state').textContent, 'Anzeige gesperrt: Debug-Schalter im Browserprozess. Das Artefakt öffnet im Browser.', 'gesperrt');
        eq(byId('aw-head').dataset.level, 'warn', 'Stufe als Farbe');
        handlers['artifact-view'](status('shown', { title: 'claude.ai' }));
        eq(byId('aw-title').textContent, '', 'Rückfalltitel des Hosts ebenso');
        sent.length = 0;
        byId('aw-reload').fire('click', { detail: 1 });
        byId('aw-browser').fire('click', { detail: 1 });
        byId('aw-dock').fire('click', { detail: 1 });
        eq(sent, [['artifact-view-reload', {}], ['artifact-view-browser', {}], ['artifact-view-dock', {}]], 'nur die Nachrichten der festen Liste');
        """);

    // der Zustand im Kopf trägt data-state="running" nur bei „loading“ (dann dreht das Symbol), sonst nicht.
    [Fact]
    public void Fenster_Zustand_laeuft_nur_beim_Laden() => CheckWindow("""
        page.start();
        eq(stateBox.dataset.state, undefined, 'vor der ersten Meldung kein Zustand');
        handlers['artifact-view'](status('loading'));
        eq([stateBox.dataset.state, byId('aw-symbol').childNodes[0].className.split(' ').includes('wb-icon--spin'), byId('aw-symbol').childNodes[0].textContent],
           ['running', true, ICONS.running], 'loading: running, Symbol dreht');
        handlers['artifact-view'](status('loading', { title: 'Zwei' }));
        eq(stateBox.dataset.state, 'running', 'zweite loading-Meldung: unverändert');
        handlers['artifact-view'](status('failed', { reason: 'crashed' }));
        eq([stateBox.dataset.state, byId('aw-symbol').childNodes[0].className.split(' ').includes('wb-icon--spin')], [undefined, false], 'failed: kein running, kein Drehen');
        handlers['artifact-view'](status('loading'));
        handlers['artifact-view'](status('shown'));
        eq(stateBox.dataset.state, undefined, 'shown: entfernt');
        """);

    // Hinweis vor der Anmeldung im Fenster mit „Weiter“ → artifact-view-consent; sonst verborgen.
    [Fact]
    public void Fenster_Hinweis_mit_Weiter() => CheckWindow("""
        page.start();
        handlers['artifact-view'](status('consent'));
        eq(visible(), [['aw-title', 'Entwurf'], ['aw-symbol', ICONS[STATE_ICONS.consent]],
          ['aw-state', 'Du meldest dich direkt bei claude.ai an. Das Cockpit liest keine Anmeldedaten. claude.ai setzt eigene Cookies, auch zur Analyse (im Banner ablehnbar).'],
          ['aw-consent', 'Weiter'], ['aw-browser', 'Im Browser öffnen'], ['aw-dock', 'Andocken']], 'Hinweis mit „Weiter“');
        eq([byId('aw-head').dataset.level, byId('aw-state').attrs.title.startsWith('Du meldest dich')], ['info', true], 'Stufe info, ganzer Text im Tooltip');
        sent.length = 0;
        byId('aw-consent').fire('click', { detail: 1 });
        eq(sent, [['artifact-view-consent', {}]], '„Weiter“ → artifact-view-consent');
        handlers['artifact-view'](status('loading'));
        eq(byId('aw-consent').hidden, true, 'nach dem Hinweis verborgen');
        """);

    // banner des Hosts erscheint im Kopf (Stufe, Symbol, Text als Text, ganzer
    // Text im Tooltip, eine Zeile per CSS); ✕ schließt und legt den Fokus auf „Andocken“. Ohne banner nichts.
    [Fact]
    public void Fenster_zeigt_Hinweis_des_Hosts_im_Kopf() => CheckWindow("""
        page.start();
        const banners = byId('banners');
        handlers['artifact-view'](status('shown'));
        eq(banners.childNodes.length, 0, 'ohne banner: kein Hinweis');
        const notice = 'Andocken geht gerade nicht: Das Hauptfenster baut seine Anzeige neu auf.';
        handlers.banner({ type: 'banner', level: 'info', text: notice });
        handlers.banner({ type: 'banner', level: 'info', text: notice });
        const row = banners.childNodes[0];
        eq([banners.childNodes.length, row.dataset.level, text(row, 'banner__symbol'), text(row, 'banner__label'), text(row, 'banner__text')],
           [1, 'info', '', 'Hinweis:', notice], 'Hinweis im Kopf; derselbe Text ersetzt den alten');
        eq(one(row, 'banner__text').title, notice, 'ganzer Text im Tooltip (eine Zeile im 40-px-Kopf)');
        sent.length = 0;
        one(row, 'banner__close').fire('click', { detail: 1 });
        eq([banners.childNodes.length, document.activeElement === byId('aw-dock'), sent], [0, true, []],
           '✕: weg, Fokus auf „Andocken“, nichts an den Host');
        handlers.banner({ type: 'banner', level: 'warn', text: '' });
        handlers.banner(null);
        eq(banners.childNodes.length, 0, 'leerer Text oder keine Nachricht: nichts');
        handlers.banner({ type: 'banner', level: 'warn', text: notice });
        eq(banners.childNodes[0].dataset.level, 'warn', 'Stufe warn wie vom Host');
        """);

    [Fact]
    public void Fenster_Fokus_head_und_back() => CheckWindow("""
        page.start();
        handlers['artifact-view'](status('shown'));
        handlers['artifact-view-focus']({ target: 'head' });
        eq(document.activeElement === byId('aw-browser'), true, 'F6 in der Anzeige: „Im Browser öffnen“');
        handlers['artifact-view-focus']({ target: 'back' });
        eq(document.activeElement === byId('aw-dock'), true, 'Umschalt+F6: „Andocken“');
        byId('aw-title').focus();
        handlers['artifact-view-focus']({ target: 'anders' });
        handlers['artifact-view-focus'](null);
        eq(document.activeElement === byId('aw-title'), true, 'unbekanntes Ziel: nichts');
        """);

    // ---------- Liste mit artifacts.inApp ----------

    private const string ListSetup = """
        const panel = node('div', 'sidebar-panel-artifacts', 'sidebar__panel artifacts-panel');
        document.body.append(panel);
        const sent = [];
        const opened = [];
        const menu = { open: spec => { opened.push(spec); return true; }, closeIfDetached() {} };
        const shows = [];
        const states = [];
        let nowMs = NOW;
        const tab = createArtifactsTab(panel, { send: (type, fields) => sent.push([type, fields]), menu, now: () => nowMs,
          onShow: key => shows.push(key), onState: s => states.push(s) });
        const entry = (key, f = {}) => ({ key, url: `https://claude.ai/artifact/${key}`, title: `T ${key}`, kind: 'page', change: 'created',
          at: iso(500), version: 1, whoKind: 'lead', unseen: true, currentSession: true, ...f });
        tab.update({ artifacts: [entry('a1'), entry('a2', { change: 'deleted' })] });
        const rowOf = key => walk(panel, n => n.dataset && n.dataset.key === key)[0];
        const mainOf = key => one(rowOf(key), 'artifact-row__main');
        const openOf = key => walk(rowOf(key), n => n.tagName === 'BUTTON' && plainWords(n.textContent) === 'Öffnen')[0];

        """;

    private static void CheckList(string body) =>
        JsModule.Load("artifacts-tab.js", "artifact-format.js", "icons.js").Check(AgentWindowDom.FakeDom + AgentWindowDom.Data + ListSetup + body);

    [Fact]
    public void Liste_mit_Einstellung_zeigt_bei_Klick_und_oeffnet_den_Knopf_im_Browser_ueber_den_Schluessel() => CheckList("""
        tab.setInApp(true);
        mainOf('a1').fire('click', { detail: 1 });
        eq(sent, [['artifact-view-open', { key: 'a1' }], ['artifact-seen', { key: 'a1' }]], 'Klick: artifact-view-open { key } und artifact-seen, kein open-link');
        eq(shows, ['a1'], 'onShow: die Schublade zeigt den Reiter sofort (M3)');
        sent.length = 0;
        mainOf('a1').fire('keydown', { key: 'Enter' });
        eq(sent, [['artifact-view-open', { key: 'a1' }], ['artifact-seen', { key: 'a1' }]], 'Enter wie Klick');
        sent.length = 0;
        openOf('a1').fire('click', { detail: 1 });
        eq(sent, [['artifact-open-browser', { key: 'a1' }], ['artifact-seen', { key: 'a1' }]], '„Öffnen“ mit Einstellung: artifact-open-browser { key }, kein open-link, kein artifact-view-open (PB15, R-RB1)');
        sent.length = 0;
        mainOf('a2').fire('click', { detail: 1 });
        eq(sent, [], 'gelöschter Eintrag öffnet nicht');
        """);

    [Fact]
    public void Liste_ohne_Einstellung_wie_Stufe_A() => CheckList("""
        mainOf('a1').fire('click', { detail: 1 });
        tab.setInApp(true);
        tab.setInApp(false);
        mainOf('a1').fire('click', { detail: 1 });
        eq(sent, [['open-link', { uri: 'https://claude.ai/artifact/a1' }], ['artifact-seen', { key: 'a1' }],
                  ['open-link', { uri: 'https://claude.ai/artifact/a1' }], ['artifact-seen', { key: 'a1' }]], 'ohne (und nach dem Ausschalten): open-link');
        eq(shows, [], 'kein onShow ohne Einstellung');
        """);

    [Fact]
    public void Belegter_Reiter_zaehlt_nicht_als_angesehen() => CheckList("""
        tab.shown();
        eq(states.at(-1), { count: 1, dot: false }, 'Liste zu sehen: kein Punkt am Reiter');
        tab.setCovered(true);
        nowMs = NOW + 120000;   // 10:12; der neue Eintrag ist von 10:11:40, nach dem letzten Ansehen (10:10)
        tab.update({ artifacts: [entry('a1'), entry('a2', { change: 'deleted' }), entry('a3', { at: iso(700) })] });
        eq(states.at(-1), { count: 2, dot: true }, 'belegt: ein neuer Eintrag setzt den Punkt am Reiter');
        eq(one(rowOf('a3'), 'artifact-row__dot').hidden, false, 'Punkt am Eintrag bleibt (unseen vom Host)');
        tab.setCovered(false);
        eq(states.at(-1), { count: 2, dot: false }, 'frei („← Liste“, Reiter sichtbar): angesehen wie in Stufe A');
        tab.hidden();
        tab.setCovered(true);
        tab.setCovered(false);
        eq(states.at(-1), { count: 2, dot: false }, 'frei bei verborgenem Reiter: wie bisher (kein neuer Eintrag, kein Punkt)');
        """);

    [Fact]
    public void Kontextmenue_Im_Cockpit_anzeigen_nur_mit_Einstellung() => CheckList("""
        mainOf('a1').fire('contextmenu', { clientX: 10, clientY: 20 });
        eq(opened.at(-1).items.map(i => i.label), ['Öffnen', 'Link kopieren'], 'ohne Einstellung wie Stufe A');
        tab.setInApp(true);
        mainOf('a1').fire('contextmenu', { clientX: 10, clientY: 20 });
        eq(opened.at(-1).items.map(i => i.label), ['Im Cockpit anzeigen', 'Als Reiter in der Zentrale öffnen', 'Öffnen', 'Link kopieren'], 'mit Einstellung oben „Im Cockpit anzeigen“');
        opened.at(-1).onChoose('view');
        eq(sent, [['artifact-view-open', { key: 'a1' }], ['artifact-seen', { key: 'a1' }]], 'Wahl: artifact-view-open und artifact-seen');
        eq(shows, ['a1'], 'onShow auch aus dem Kontextmenü (M3)');
        sent.length = 0;
        opened.at(-1).onChoose('open');
        eq(sent, [['artifact-open-browser', { key: 'a1' }], ['artifact-seen', { key: 'a1' }]], '„Öffnen“ mit Einstellung: artifact-open-browser { key }, kein open-link (R-RB1)');
        """);

    /// <summary>Kopf und Zustände der Anzeige in der Schublade und im Fenster in Englisch (Reload, Open in browser, Back, Dock).</summary>
    [Fact]
    public void Anzeige_englisch() => JsModule.LoadWithQuery("?lang=en", "artifact-view.js", "artifact-view-policy.js", "icons.js").Check(AgentWindowDom.FakeDom + Setup + """
        eq(root.getAttribute('aria-label'), 'claude.ai view', 'Name des Bereichs');
        view.update(status('loading'));
        eq(texts(one(root, 'artifact-view__head')), ['Back', 'Cockpit – Entwurf', 'Loading…', 'Open in browser', 'Undock'], 'Kopf beim Laden');
        eq([btn('artifact-view__browser').getAttribute('title'), btn('artifact-view__undock').getAttribute('title')], ['Open in browser', 'Undock'], 'Tooltips nennen das Wort');
        view.update(status('failed', { reason: 'crashed' }));
        eq(texts(one(root, 'artifact-view__surface')), ['The view has crashed.', 'Reload', 'Open in browser'], 'Absturz mit „Reload“');
        view.update(status('consent'));
        eq(texts(one(root, 'artifact-view__surface'))[1], 'Continue', 'Hinweis mit „Continue“');
        view.update(status('loading', { title: '' }));
        eq(texts(one(root, 'artifact-view__head'))[1], 'claude.ai', 'ohne Titel: die Marke');
        view.update(status('shown', { detached: true }));
        eq(texts(one(root, 'artifact-view__detached')), ['Cockpit – Entwurf', '·', 'In its own window', 'Dock'], 'abgedockt: Zeile mit „Dock“');
        """);

    /// <summary>Kopfseite des Fensters in Englisch (Open in browser, Dock, Reload, Continue, Zustände).</summary>
    [Fact]
    public void Fenster_englisch() => JsModule.LoadWithQuery("?lang=en", "artifact-window.js", "artifact-view-policy.js", "banner-bar.js", "icons.js")
        .Check(AgentWindowDom.FakeDom + WindowSetup + """
        const page = make();
        page.start();
        handlers['artifact-view'](status('shown'));
        eq(visible(), [['aw-title', 'Entwurf'], ['aw-browser', 'Open in browser'], ['aw-dock', 'Dock']], 'angezeigt');
        handlers['artifact-view'](status('loading'));
        eq(byId('aw-state').textContent, 'Loading…', 'Laden');
        handlers['artifact-view'](status('failed', { reason: 'crashed', title: '' }));
        eq([byId('aw-state').textContent, plainWords(byId('aw-reload').textContent)], ['The view has crashed.', 'Reload'], 'Absturz mit „Reload“');
        handlers['artifact-view'](status('blocked', { reason: 'folder' }));
        eq(byId('aw-state').textContent, 'View blocked: foreign data folder. The artifact opens in the browser.', 'gesperrt');
        handlers['artifact-view'](status('consent'));
        eq(byId('aw-consent').textContent, 'Continue', '„Continue“ vor der Anmeldung');
        """);
}
