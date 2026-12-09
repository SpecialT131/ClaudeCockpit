// SidebarTests.cs – Tests für sidebar.js mit Schein-DOM und Schein-Uhr
// Zweck: prüft die Verdrahtung der Richtlinie mit dem DOM ohne Fenster: Breite aus config nur bei Änderung, Ziehen
//        und Tasten am Griff (nur die Ziehlinie bewegt sich, übernommen beim Loslassen bzw. 400 ms nach der letzten
//        Taste, Esc verwirft), Öffnen bei einem neuen Agenten ohne Fokuswechsel, Einklappen nach Ruhe und nicht bei
//        Maus über der Leiste, Einklappen von Hand, Zähler „◆ n“. Jint hat kein DOM; das Schein-Dokument
//        bildet nur nach, was sidebar.js benutzt (hidden, Attribute, Ereignisse, style, Zeitgeber, performance.now).
//        Das echte Verhalten im Fenster (Terminalbreite, Fokus) belegt der Rauchtest (task-8-notes.md, 8B).
//        Seit Fix 7, Runde 2: „Einklappen“ mit der Eingabetaste meldet das keydown an onClosed.
//        zweiter Reiter „Dateien“ (Klick, Pfeile, rollender tabindex, „beschäftigt“, solange
//        er gewählt ist; automatisches Öffnen wählt „Agenten“, Öffnen von Hand behält den Reiter).
//        dritter Reiter „Nachrichten“, onSelect(id) nur bei einem
//        echten Wechsel und onOpened(id) beim Öffnen – beide erst, wenn das Panel sichtbar ist.
//        Zähler nur „◆ n“ (aria-hidden) mit „n warten“ als title, aria-label
//        und verborgenem Text; Reiter mit title = vollem Text (Schein-DOM: createElement, append, removeAttribute).
//        wide(on) für die Breite der Anzeige claude.ai; die
//        Ziehlinie meldet jede Bewegung an das Register der Überdeckung.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class SidebarTests
{
    private const string FakeDom = """
        let clock = 0;
        const timers = new Map();
        let nextTimer = 1;
        globalThis.performance = { now: () => clock };
        globalThis.setInterval = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, ms, at: clock + ms, repeat: true }); return id; };
        globalThis.setTimeout = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, ms, at: clock + ms, repeat: false }); return id; };
        globalThis.clearInterval = globalThis.clearTimeout = id => { timers.delete(id); };
        const advance = ms => {
          const end = clock + ms;
          for (;;) {
            let next = null;
            for (const entry of timers) if (entry[1].at <= end && (!next || entry[1].at < next[1].at)) next = entry;
            if (!next) break;
            const [id, timer] = next;
            clock = timer.at;
            if (timer.repeat) timer.at += timer.ms; else timers.delete(id);
            timer.fn();
          }
          clock = end;
        };
        const windowListeners = {};
        globalThis.window = { addEventListener: (type, fn) => { (windowListeners[type] ??= []).push(fn); } };
        globalThis.document = { activeElement: null, createElement: tag => node(tag) }; // createElement: Kinder des Zählers (el)
        const node = (name, extra = {}) => withText(Object.assign({
          name, hidden: false, attrs: {}, listeners: {}, children: [], capture: null,
          style: { setProperty(k, v) { this[k] = v; } },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          removeAttribute(k) { delete this.attrs[k]; },
          append(...nodes) { this.children.push(...nodes); },
          replaceChildren(...nodes) { this.children = [...nodes]; },
          focus() { document.activeElement = this; },
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); },
          fire(type, ev = {}) {
            const e = Object.assign({ prevented: false, preventDefault() { this.prevented = true; } }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          },
          contains(other) { return other === this || this.children.some(c => c.contains(other)); },
          querySelector(selector) { return this.children.find(c => c.selector === selector) ?? null; },
          getBoundingClientRect() { return { left: 0, right: 1920, top: 0, height: 900 }; },
          setPointerCapture(id) { this.capture = id; },
          hasPointerCapture(id) { return this.capture === id; },
          releasePointerCapture() { this.capture = null; },
        }, extra));
        // textContent fasst die Kinder zusammen, eine Zuweisung ersetzt sie (wie im Browser).
        function withText(n) {
          let own = typeof n.textContent === 'string' ? n.textContent : '';
          Object.defineProperty(n, 'textContent', { configurable: true, get() { return own + this.children.map(c => c.textContent).join(''); },
            set(v) { own = String(v); this.children = []; } });
          return n;
        }
        // Reiter wie in index.html: Symbolplatz, Wort, Zahl (verborgen bei 0), je nach Reiter Punkt und gesprochenes „neu“.
        const tabNode = (name, word, more = []) => node(name, { children: [
          node(name + 'Icon', { selector: '.sidebar__tab-icon' }), node(name + 'Label', { selector: '.sidebar__tab-label', textContent: word }),
          node(name + 'Count', { selector: '.sidebar__tab-count', hidden: true }), ...more] });
        const tabPart = (t, selector) => t.children.find(c => c.selector === selector);
        const tab = tabNode('tab', 'Agenten'), waiting = node('waiting', { hidden: true, className: 'sidebar__waiting wb-badge' });
        const closeButton = node('close', { children: [node('closeIcon', { selector: '.button__icon' })] });
        const panel = node('panel'), label = node('label', { selector: '.button__label', textContent: 'Agenten' });
        const filesTab = tabNode('filesTab', 'Dateien'), filesPanel = node('filesPanel', { hidden: true });
        const messagesTab = tabNode('messagesTab', 'Nachrichten'), messagesPanel = node('messagesPanel', { hidden: true });
        const artifactsTab = tabNode('artifactsTab', 'Artefakte', [node('dot', { selector: '.sidebar__dot', hidden: true }), node('neu', { selector: '.sidebar__tab-new' })]), artifactsPanel = node('artifactsPanel', { hidden: true });
        const detailPane = node('detailPane'); // #agent-detail: Geschwister von panel, nur per CSS über data-tab verborgen (P-1)
        const elements = {
          workspace: node('workspace', { clientWidth: 1920 }),
          sidebar: node('sidebar', { hidden: true, children: [tab, filesTab, messagesTab, artifactsTab, waiting, closeButton, panel, detailPane, filesPanel, messagesPanel, artifactsPanel] }),
          handle: node('handle', { hidden: true }), guide: node('guide', { hidden: true }),
          tab, waiting, closeButton, toggleButton: node('toggle', { children: [label, node('toggleCount', { selector: '.wb-count', hidden: true })] }), panel, filesTab, filesPanel,
          messagesTab, messagesPanel, artifactsTab, artifactsPanel, detail: detailPane,
        };
        const terminal = node('terminal');
        document.activeElement = terminal;
        let closedCalls = 0;
        const closedWith = []; // Art des Auslösers je onClosed (Fix 7, Runde 2)
        // onSelect/onOpened (Plan Stufe 2c, Task 7, Teil B): je Aufruf der Reiter und ob Leiste und sein Panel da schon sichtbar sind.
        const calls = [];
        const panelOf = id => ({ agents: panel, files: filesPanel, messages: messagesPanel, artifacts: artifactsPanel })[id];
        const seen = id => !elements.sidebar.hidden && !!panelOf(id) && !panelOf(id).hidden;
        const bar = createSidebar(elements, {
          onClosed: t => { closedCalls++; closedWith.push(t ? t.type : 'ohne'); },
          onSelect: id => calls.push(['select', id, seen(id)]),
          onOpened: id => calls.push(['opened', id, seen(id)]),
          overlays: globalThis.testOverlays ?? null, // Stufe B: Register der Überdeckung (nur CheckWithView)
        });
        const { workspace, sidebar, handle, guide, toggleButton } = elements;
        const widthVar = () => workspace.style['--sidebar-width'];
        const agent = (id, state) => ({ id, kind: 'subagent', state, currentSession: true });
        const snap = (activeCount, ...agents) => ({ agents, workflows: [], activeCount });

        """;

    private static void Check(string body) => JsModule.Load("sidebar.js", "icons.js").Check(FakeDom + body);

    // echtes Register (overlay-watch.js) und echte Flächenregel (artifact-view-policy.js); jede Meldung
    // des Registers rechnet wie artifact-view.js, ob die Anzeige über der Fläche sichtbar bliebe (views).
    private const string ViewPrelude = """
        const views = [];
        // Fläche der Anzeige: rechts vom Griff bis zum Fensterrand (Fenster 1920 px, Leiste mit --sidebar-width).
        const area = () => {
          const w = parseFloat(elements.workspace.style['--sidebar-width']);
          return { left: 1920 - w + 4, top: 40, right: 1920, bottom: 900 };
        };
        const watch = createOverlayWatch(() => views.push(artifactViewBounds({ placeholder: area(), sidebarOpen: true, tab: 'artifacts',
          overlaps: r => watch.overlaps(r) }).visible));
        globalThis.testOverlays = watch;

        """;

    private static void CheckWithView(string body) =>
        JsModule.Load("sidebar.js", "overlay-watch.js", "artifact-view-policy.js").Check(ViewPrelude + FakeDom + body);

    // Die Seitenleiste trägt den gewählten Reiter und den Zustand der Detailansicht als Attribute,
    // damit cockpit.css allein danach Kachelliste und Detailansicht zeigt bzw. verbirgt.
    [Fact]
    public void Attribute_fuer_Reiter_und_Detail() => Check("""
        eq([sidebar.attrs['data-tab'], sidebar.attrs['data-detail']], ['agents', 'closed'], 'Start: Reiter Agenten, Detail zu');
        bar.selectTab('files');
        eq(sidebar.attrs['data-tab'], 'files', 'selectTab(files)');
        bar.setDetailOpen(true);
        eq([sidebar.attrs['data-tab'], sidebar.attrs['data-detail']], ['files', 'open'], 'Detail offen, Reiter bleibt');
        bar.selectTab('agents');
        eq([sidebar.attrs['data-tab'], sidebar.attrs['data-detail']], ['agents', 'open'], 'zurück auf Agenten: Detail bleibt offen');
        bar.setDetailOpen(false);
        eq(sidebar.attrs['data-detail'], 'closed', 'setDetailOpen(false)');
        """);

    // Das Detail wird mit einem anderen Reiter nur per CSS verborgen; lag der Fokus darin, geht er auf den
    // gewählten Reiter (Klick, Tasten und selectTab aus Code, z. B. artifact-view.js), nie ins Verborgene oder auf body.
    [Fact]
    public void Fokus_im_Detail_geht_beim_Reiterwechsel_auf_den_neuen_Reiter() => Check("""
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 380 });
        toggleButton.fire('click');
        bar.setDetailOpen(true);
        const link = node('link');
        detailPane.children.push(link);
        document.activeElement = link;
        bar.selectTab('artifacts');                       // aus Code, ohne focus
        eq(document.activeElement === artifactsTab, true, 'selectTab aus Code: Fokus auf dem Reiter „Artefakte“');
        bar.selectTab('agents');
        document.activeElement = link;
        filesTab.fire('click');                           // Mausklick auf einen Reiter
        eq(document.activeElement === filesTab, true, 'Klick auf „Dateien“: Fokus auf dem gewählten Reiter');
        bar.selectTab('agents');
        document.activeElement = link;
        bar.selectTab('agents');
        eq(document.activeElement === link, true, 'kein Wechsel: der Fokus bleibt im Detail');
        document.activeElement = terminal;
        bar.selectTab('messages');
        eq(document.activeElement === terminal, true, 'lag der Fokus außerhalb, bleibt er');
        """);

    [Fact]
    public void Breite_aus_config_nur_bei_Änderung_und_Ziehen_gilt_für_die_Sitzung() => Check("""
        eq(widthVar(), '380px', 'Standard vor dem ersten config');
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 450 });
        eq([widthVar(), handle.attrs['aria-valuenow']], ['450px', '450'], 'Breite aus config');
        toggleButton.fire('click');
        eq(handle.fire('mousedown').prevented, true, 'Maus am Griff nimmt dem Terminal den Fokus nicht');
        handle.fire('pointerdown', { button: 0, pointerId: 1, clientX: 1000 });
        handle.fire('pointermove', { pointerId: 1, clientX: 900 });
        eq([guide.hidden, guide.style.left, widthVar()], [false, '1369px', '450px'], 'beim Ziehen nur die Ziehlinie');
        handle.fire('pointerup', { pointerId: 1, clientX: 900 });
        eq([guide.hidden, widthVar(), handle.attrs['aria-valuenow']], [true, '550px', '550'], 'beim Loslassen übernommen');
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 450 });
        eq(widthVar(), '550px', 'gleiches config lässt die gezogene Breite');
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 500 });
        eq(widthVar(), '500px', 'geänderte Datei setzt die Breite neu');
        handle.fire('pointerdown', { button: 0, pointerId: 2, clientX: 1000 });
        handle.fire('pointermove', { pointerId: 2, clientX: 700 });
        handle.fire('pointercancel', { pointerId: 2 });
        eq([guide.hidden, widthVar(), handle.capture], [true, '500px', null], 'pointercancel verwirft');
        workspace.clientWidth = 1000;
        windowListeners.resize.forEach(fn => fn());
        eq([widthVar(), handle.attrs['aria-valuemax']], ['400px', '400'], 'schmaleres Fenster klemmt auf 40 %');
        """);

    [Fact]
    public void Tasten_am_Griff_übernehmen_nach_400_ms_Enter_sofort_Esc_verwirft() => Check("""
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 380 });
        toggleButton.fire('click');
        eq(handle.fire('keydown', { key: 'ArrowLeft', shiftKey: false }).prevented, true, 'Taste gehört dem Griff');
        eq([guide.hidden, handle.attrs['aria-valuenow'], widthVar()], [false, '396', '380px'], 'Ziehlinie und aria-valuenow');
        advance(399);
        eq(widthVar(), '380px', 'vor 400 ms');
        advance(1);
        eq([widthVar(), guide.hidden], ['396px', true], '400 ms nach der letzten Taste');
        handle.fire('keydown', { key: 'ArrowLeft', shiftKey: true });
        handle.fire('keydown', { key: 'Escape' });
        advance(1000);
        eq([widthVar(), handle.attrs['aria-valuenow']], ['396px', '396'], 'Esc verwirft');
        handle.fire('keydown', { key: 'End' });
        handle.fire('keydown', { key: 'Enter' });
        eq(widthVar(), '600px', 'Enter übernimmt sofort');
        eq(handle.fire('keydown', { key: 'a' }).prevented, false, 'andere Tasten bleiben unberührt');
        """);

    [Fact]
    public void Öffnet_ohne_Fokuswechsel_und_klappt_erst_nach_Ruhe_ohne_Maus_ein() => Check("""
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 380 });
        bar.agents(snap(1, agent('x', 'running')));
        eq([sidebar.hidden, handle.hidden, toggleButton.attrs['aria-expanded']], [false, false, 'true'], 'offen');
        eq([tabPart(elements.tab, '.sidebar__tab-label').textContent, toggleButton.children[0].textContent], ['Agenten', 'Seitenleiste'], 'Beschriftung: Reiter nur das Wort, Knopf immer „Seitenleiste“');
        eq([toggleButton.children[1].textContent, toggleButton.children[1].hidden, toggleButton.attrs.title], ['1', false, 'Seitenleiste – 1 Agent aktiv'], 'Knopf: Zahl als Marke, Tooltip');
        eq(elements.tab.attrs.title, 'Agenten · 1 aktiv', 'Tooltip des Reiters läuft mit (Review 7, 7B2-1 d; voller Text)');
        eq(elements.tab.attrs['aria-label'], 'Agenten · 1 aktiv', 'Sprechtext des Reiters');
        eq(document.activeElement === terminal, true, 'Fokus bleibt im Terminal');
        advance(5000);
        bar.agents(snap(0, agent('x', 'done')));                 // Ruhe ab 5 s
        sidebar.fire('pointerenter');
        advance(120000);
        eq(sidebar.hidden, false, 'Maus über der Leiste');
        sidebar.fire('pointerleave');                            // bei 125 s
        advance(59000);
        eq(sidebar.hidden, false, 'Frist beginnt nach der Maus neu');
        advance(1000);
        eq([sidebar.hidden, handle.hidden, toggleButton.attrs['aria-expanded'], closedCalls], [true, true, 'false', 0], 'eingeklappt, Fokus unverändert');
        eq(timers.size, 0, 'kein Takt, solange zu');
        bar.agents(snap(0, agent('x', 'done')));
        eq(sidebar.hidden, true, 'bekannte Kachel öffnet nicht wieder');
        """);

    [Fact]
    public void Detail_offen_oder_Fokus_in_der_Leiste_verhindert_das_Einklappen() => Check("""
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 380 });
        bar.agents(snap(1, agent('x', 'running')));
        bar.agents(snap(0, agent('x', 'done')));
        bar.setDetailOpen(true);
        advance(300000);
        eq(sidebar.hidden, false, 'Detailansicht offen');
        bar.setDetailOpen(false);
        document.activeElement = elements.panel;
        advance(300000);
        eq(sidebar.hidden, false, 'Fokus in der Leiste');
        document.activeElement = terminal;
        advance(60000);
        eq(sidebar.hidden, true, 'danach eingeklappt');
        """);

    [Fact]
    public void Von_Hand_ein_und_ausklappen_und_Zähler() => Check("""
        toggleButton.fire('click');
        eq([sidebar.hidden, toggleButton.attrs['aria-expanded']], [false, 'true'], 'Agenten öffnet auch ohne Agenten');
        toggleButton.fire('click');
        eq([sidebar.hidden, closedCalls], [true, 0], 'Agenten schließt, Fokus bleibt auf dem Knopf');
        bar.agents(snap(1, agent('x', 'running')));
        elements.closeButton.fire('click');
        eq([sidebar.hidden, closedCalls], [true, 1], 'Einklappen ruft onClosed');
        bar.agents(snap(1, agent('x', 'running')));
        eq(sidebar.hidden, true, 'von Hand geschlossen bleibt zu');
        bar.agents(snap(2, agent('x', 'running'), agent('y', 'running')));
        eq(sidebar.hidden, false, 'neuer Agent öffnet');
        // Review 7, 7B2-1 b, und UX Teil 2, Task 12 (R12-1, Messung M5): sichtbar nur Symbol und Zahl („◆ n“, R-F8); „n warten“ als
        // Tooltip, Name und Text der Live-Region (role="status").
        const [shown, spoken] = elements.waiting.children;
        const counter = () => [plainWords(shown.textContent), spoken.textContent, elements.waiting.attrs.title ?? null,
          elements.waiting.attrs['aria-label'] ?? null, elements.waiting.hidden];
        eq([shown.attrs['aria-hidden'], spoken.className], ['true', 'visually-hidden'], 'sichtbarer Teil aria-hidden, gesprochener verborgen');
        eq(elements.waiting.className.split(' ').includes('wb-badge'), true, 'Abzeichen ist ein wb-badge');
        bar.attention({ waiting: 2, items: [] });
        eq(counter(), ['2', '2 warten', '2 warten', '2 warten', false], 'Abzeichen');
        eq(shown.children.some(c => c.className.split(' ').includes('wb-icon') && c.textContent === ICONS.waiting), true, 'Symbol „wartet“ im sichtbaren Teil');
        bar.attention({ waiting: 1, items: [] });
        eq(counter(), ['1', '1 wartet', '1 wartet', '1 wartet', false], 'Abzeichen Einzahl');
        bar.attention({ waiting: 12, items: [] });
        eq(counter(), ['12', '12 warten', '12 warten', '12 warten', false], 'Abzeichen zweistellig');
        bar.attention({ waiting: 0, items: [] });
        eq(counter(), ['', '', null, null, true], 'Abzeichen weg');
        """);

    // Das Agentenfenster ändert die Breite der Leiste nicht und klappt sie nicht von selbst auf;
    // von Hand geht es weiter.
    [Fact]
    public void Öffnen_und_Schließen_des_Fensters_ändern_die_Breite_nicht() => Check("""
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 450 });
        eq(widthVar(), '450px', 'Ausgangsbreite');
        bar.setAgentWindowOpen(true);
        bar.agents(snap(1, agent('x', 'running')));
        eq([sidebar.hidden, widthVar(), document.activeElement === terminal], [true, '450px', true], 'bei offenem Fenster bleibt sie zu');
        toggleButton.fire('click');
        eq([sidebar.hidden, widthVar()], [false, '450px'], 'von Hand aufklappen geht, Breite bleibt');
        bar.setAgentWindowOpen(false);
        eq([sidebar.hidden, widthVar()], [false, '450px'], 'Schließen des Fensters ändert nichts');
        toggleButton.fire('click');
        bar.setAgentWindowOpen(true);
        bar.setAgentWindowOpen(false);
        bar.agents(snap(2, agent('x', 'running'), agent('y', 'running')));
        eq([sidebar.hidden, widthVar()], [false, '450px'], 'neuer Agent öffnet wieder wie bisher');
        """);

    // „Einklappen“ mit der Eingabetaste gibt onClosed das keydown (kein Klick des
    // Browsers) – main.js legt den Fokus damit erst nach dem Loslassen ins Terminal; ein Klick gibt den Klick.
    [Fact]
    public void Einklappen_mit_der_Eingabetaste_meldet_das_keydown() => Check("""
        toggleButton.fire('click');
        const enter = elements.closeButton.fire('keydown', { type: 'keydown', key: 'Enter' });
        eq([sidebar.hidden, closedWith, enter.prevented], [true, ['keydown'], true], 'Eingabe: eingeklappt, onClosed mit dem keydown, ohne Klick des Browsers');
        toggleButton.fire('click');
        elements.closeButton.fire('click', { type: 'click', detail: 1 });
        eq([sidebar.hidden, closedWith], [true, ['keydown', 'click']], 'Klick: onClosed mit dem Klick');
        """);

    // Reiter „Agenten“ und „Dateien“. Ein Mausklick wechselt den Reiter,
    // ohne den Fokus zu bewegen (pointer-focus.js); Pfeile, Pos1 und Ende am Reiter wechseln mit Fokus (rollender
    // tabindex). „Dateien“ gewählt zählt als beschäftigt – die Leiste klappt nicht ein, während man Dateien liest.
    [Fact]
    public void Reiter_wechseln_und_Dateien_hält_die_Leiste_offen() => Check("""
        const sel = () => [tab.attrs['aria-selected'], tab.attrs.tabindex, filesTab.attrs['aria-selected'], filesTab.attrs.tabindex,
          messagesTab.attrs['aria-selected'], messagesTab.attrs.tabindex, panel.hidden, filesPanel.hidden, messagesPanel.hidden,
          bar.currentTab()];
        eq(sel(), ['true', '0', 'false', '-1', 'false', '-1', false, true, true, 'agents'], 'Start: „Agenten“');
        eq(tabPart(filesTab, '.sidebar__tab-label').textContent, 'Dateien', 'Reiter ohne Zahl');
        eq([tab.attrs.title, filesTab.attrs.title, messagesTab.attrs.title], ['Agenten', 'Dateien', 'Nachrichten'],
          'jeder Reiter trägt seinen vollen Text als Tooltip (Review 7, 7B2-1 d)');
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 380 });
        toggleButton.fire('click');
        filesTab.fire('click');
        eq(sel(), ['false', '-1', 'true', '0', 'false', '-1', true, false, true, 'files'], 'Klick auf „Dateien“');
        eq(document.activeElement === terminal, true, 'der Klick bewegt den Fokus nicht');
        filesTab.focus();
        // Seit Plan Stufe 2c, Task 7, Teil B drei Reiter (L-C3): rechts von „Dateien“ steht „Nachrichten“.
        const right = filesTab.fire('keydown', { key: 'ArrowRight' });
        eq([bar.currentTab(), document.activeElement === messagesTab, right.prevented], ['messages', true, true],
           'Pfeil rechts: weiter zu „Nachrichten“, Fokus auf dem Reiter');
        const home = messagesTab.fire('keydown', { key: 'Home' });
        eq([bar.currentTab(), document.activeElement === tab, home.prevented], ['agents', true, true], 'Pos1');
        const end = tab.fire('keydown', { key: 'End' });
        eq([bar.currentTab(), document.activeElement === artifactsTab, end.prevented], ['artifacts', true, true], 'Ende: „Artefakte“');
        artifactsTab.fire('keydown', { key: 'ArrowLeft' });
        eq([bar.currentTab(), document.activeElement === messagesTab], ['messages', true], 'Pfeil links: „Nachrichten“');
        const left = messagesTab.fire('keydown', { key: 'ArrowLeft' });
        eq([bar.currentTab(), document.activeElement === filesTab, left.prevented], ['files', true, true], 'Pfeil links: „Dateien“');
        eq(filesTab.fire('keydown', { key: 'ArrowLeft', ctrlKey: true }).prevented, false, 'mit Strg nicht');
        eq([filesTab.fire('keydown', { key: 'a' }).prevented, bar.currentTab()], [false, 'files'], 'andere Tasten bleiben');

        const tile = node('tile');
        panel.children.push(tile);
        bar.selectTab('agents');
        eq(document.activeElement === filesTab, true, 'selectTab bewegt den Fokus sonst nicht');
        document.activeElement = tile;
        filesTab.fire('click');
        eq(document.activeElement === filesTab, true, 'lag der Fokus im Reiter, der verschwindet: auf den gewählten Reiter');

        document.activeElement = terminal;
        bar.agents(snap(1, agent('x', 'running')));
        bar.agents(snap(0, agent('x', 'done')));
        advance(61000);
        eq([sidebar.hidden, bar.currentTab()], [false, 'files'], '„Dateien“ gewählt: bleibt offen');
        tab.fire('click');
        advance(59000);
        eq(sidebar.hidden, false, 'zurück auf „Agenten“: die Frist beginnt neu');
        advance(1000);
        eq(sidebar.hidden, true, 'nach 60 s eingeklappt');

        toggleButton.fire('click');
        filesTab.fire('click');
        toggleButton.fire('click');
        toggleButton.fire('click');
        eq([sidebar.hidden, bar.currentTab()], [false, 'files'], 'von Hand wieder geöffnet: „Dateien“ bleibt');
        toggleButton.fire('click');
        bar.agents(snap(1, agent('y', 'running')));
        eq([sidebar.hidden, bar.currentTab(), filesPanel.hidden, panel.hidden], [false, 'agents', true, false],
           'ein neuer Agent öffnet die Leiste mit „Agenten“');
        eq([bar.filesPanel === filesPanel, bar.panel === panel], [true, true], 'Panels für main.js');
        eq(document.activeElement === terminal, true, 'Host-Nachrichten bewegen den Fokus nie');
        """);

    // dritter Reiter „Nachrichten“. Pfeile laufen über drei Reiter
    // rundum; onSelect meldet nur einen echten Wechsel (main.js: shown()/hidden() des Reiters) und erst, wenn das neue
    // Panel sichtbar ist; „Nachrichten“ gewählt zählt wie „Dateien“ als beschäftigt (man liest – die Leiste bleibt offen).
    [Fact]
    public void Drei_Reiter_mit_Pfeiltasten_und_Nachrichten_hält_die_Leiste_offen() => Check("""
        eq(tabPart(messagesTab, '.sidebar__tab-label').textContent, 'Nachrichten', 'Reiter ohne Zahl');
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 380 });
        toggleButton.fire('click');
        calls.length = 0;
        filesTab.fire('click');
        filesTab.focus();
        const toMessages = filesTab.fire('keydown', { key: 'ArrowRight' });
        eq([bar.currentTab(), document.activeElement === messagesTab, toMessages.prevented, messagesPanel.hidden, filesPanel.hidden],
          ['messages', true, true, false, true], 'Pfeil rechts: „Dateien“ → „Nachrichten“');
        const toArtifacts = messagesTab.fire('keydown', { key: 'ArrowRight' });
        eq([bar.currentTab(), document.activeElement === artifactsTab, toArtifacts.prevented, artifactsPanel.hidden, messagesPanel.hidden],
          ['artifacts', true, true, false, true], 'Pfeil rechts: „Nachrichten“ → „Artefakte“ (Plan „Artefakte im Cockpit“, Task 6)');
        const around = artifactsTab.fire('keydown', { key: 'ArrowRight' });
        eq([bar.currentTab(), document.activeElement === tab, around.prevented, artifactsPanel.hidden],
          ['agents', true, true, true], 'Pfeil rechts: „Artefakte“ → rundum „Agenten“');
        tab.fire('keydown', { key: 'End' });
        eq([bar.currentTab(), document.activeElement === artifactsTab], ['artifacts', true], 'Ende → „Artefakte“');
        eq(calls, [['select', 'files', true], ['select', 'messages', true], ['select', 'artifacts', true], ['select', 'agents', true], ['select', 'artifacts', true]],
          'onSelect je Wechsel, das neue Panel ist dabei schon sichtbar');
        eq([artifactsTab.fire('keydown', { key: 'ArrowRight', shiftKey: true }).prevented, bar.currentTab()], [false, 'artifacts'],
          'mit Umschalt nicht');

        calls.length = 0;
        document.activeElement = terminal;
        tab.fire('click');
        messagesTab.fire('click');
        eq([calls, document.activeElement === terminal], [[['select', 'agents', true], ['select', 'messages', true]], true],
          'Klick auf „Nachrichten“: onSelect einmal, der Fokus bleibt');
        messagesTab.fire('click');
        bar.selectTab('messages');
        eq(calls.length, 2, 'nochmal klicken oder wählen: kein weiterer Aufruf');
        const row = node('row');
        messagesPanel.children.push(row);
        document.activeElement = row;
        filesTab.fire('click');
        eq(document.activeElement === filesTab, true, 'Fokus im Panel „Nachrichten“, das verschwindet: auf den gewählten Reiter');
        messagesTab.fire('click');
        document.activeElement = terminal;

        bar.agents(snap(1, agent('x', 'running')));
        bar.agents(snap(0, agent('x', 'done')));
        advance(61000);
        eq([elements.sidebar.hidden, bar.currentTab()], [false, 'messages'], '„Nachrichten“ gewählt: bleibt offen');
        tab.fire('click');
        advance(60000);
        eq(elements.sidebar.hidden, true, 'zurück auf „Agenten“: nach der Frist eingeklappt');
        eq(bar.messagesPanel === messagesPanel, true, 'Panel für main.js');
        eq(document.activeElement === terminal, true, 'Host-Nachrichten bewegen den Fokus nie');
        """);

    // Beim Öffnen der Leiste meldet onOpened den gewählten Reiter, wenn Leiste und Panel schon sichtbar sind (main.js
    // ruft dann shown() des Reiters „Nachrichten“ – in einem verborgenen Element gingen Zuweisungen an scrollTop verloren).
    // Automatisches Öffnen wählt zuerst „Agenten“ (onSelect, die Leiste ist da noch zu), dann onOpened; eine offene Leiste
    // meldet nichts.
    [Fact]
    public void Öffnen_meldet_den_gewählten_Reiter_erst_sichtbar() => Check("""
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 380 });
        toggleButton.fire('click');
        eq(calls, [['opened', 'agents', true]], 'von Hand geöffnet mit „Agenten“');
        bar.open();
        eq(calls.length, 1, 'schon offen: kein weiterer Aufruf');
        messagesTab.fire('click');
        toggleButton.fire('click');
        calls.length = 0;
        toggleButton.fire('click');
        eq(calls, [['opened', 'messages', true]], 'wieder geöffnet: „Nachrichten“ bleibt gewählt und ist sichtbar');
        elements.closeButton.fire('click', { type: 'click', detail: 1 });
        calls.length = 0;
        bar.agents(snap(1, agent('x', 'running')));
        eq([calls, bar.currentTab()], [[['select', 'agents', false], ['opened', 'agents', true]], 'agents'],
          'neuer Agent: erst „Agenten“ gewählt (Leiste noch zu), dann geöffnet');
        eq(document.activeElement === terminal, true, 'der Fokus bleibt im Terminal');
        """);

    // Reiter mit Symbol und Wort; Name, Tooltip und Sprechtext kommen aus Wort-Konstanten, nie aus dem Inhalt.
    [Fact]
    public void Reiter_mit_Symbol_und_Wort() => Check("""
        const expected = [[elements.tab, 'agents', 'Agenten'], [filesTab, 'folder', 'Dateien'], [messagesTab, 'message', 'Nachrichten'],
          [artifactsTab, 'artifact', 'Artefakte']];
        const state = expected.map(([t, name]) => {
          const slot = tabPart(t, '.sidebar__tab-icon');
          return [slot.children.length, slot.children[0].className.split(' ').includes('wb-icon'), slot.children[0].textContent === ICONS[name],
            tabPart(t, '.sidebar__tab-label').textContent, t.attrs.title, /[\uE000-\uF8FF]/.test(`${t.attrs.title}${t.attrs['aria-label'] ?? ''}`)];
        });
        eq(state, expected.map(([, , word]) => [1, true, true, word, word, false]), 'je Reiter ein Symbol, das Wort als Label, title ohne Zeichen der Symbolschrift');
        eq([elements.tab.attrs['aria-label'], filesTab.attrs['aria-label'], messagesTab.attrs['aria-label']], ['Agenten', 'Dateien', 'Nachrichten'], 'aria-label = Wort');
        eq(tabPart(closeButton, '.button__icon').children[0].textContent, ICONS.chevronRight, 'Einklappen mit Chevron');
        """);

    [Fact]
    public void Zahl_im_Reiter_Agenten() => Check("""
        const count = tabPart(elements.tab, '.sidebar__tab-count'), word = tabPart(elements.tab, '.sidebar__tab-label');
        const read = () => [count.hidden, count.textContent, elements.tab.attrs.title, elements.tab.attrs['aria-label'], word.textContent];
        eq(read(), [true, '', 'Agenten', 'Agenten', 'Agenten'], 'ohne aktive Agenten: Zahl verborgen');
        bar.agents(snap(1, agent('x', 'running')));
        eq(read(), [false, '1', 'Agenten · 1 aktiv', 'Agenten · 1 aktiv', 'Agenten'], 'ein aktiver Agent: Zahl „1“, das Wort bleibt');
        bar.agents(snap(0, agent('x', 'done')));
        eq(read(), [true, '', 'Agenten', 'Agenten', 'Agenten'], 'wieder keiner: Zahl verborgen, title = Wort');
        """);

    [Fact]
    public void Punkt_neu_am_Reiter_Artefakte() => Check("""
        const count = tabPart(artifactsTab, '.sidebar__tab-count'), dot = tabPart(artifactsTab, '.sidebar__dot'), neu = tabPart(artifactsTab, '.sidebar__tab-new');
        const read = () => [count.hidden, count.textContent, dot.hidden, dot.textContent, neu.textContent, artifactsTab.attrs.title,
          tabPart(artifactsTab, '.sidebar__tab-label').textContent];
        bar.artifacts({ count: 3, dot: true });
        // Der Punkt allein wäre nur Farbe (Entwurf 7): der Tooltip nennt „neu“ als Wort (UX-Review Teil 2, U13-2).
        eq(read(), [false, '3', false, '', 'neu', 'Artefakte 3, neu', 'Artefakte'], 'drei Artefakte mit Punkt: Zahl, Punkt ohne Text, gesprochen und im Tooltip „neu“');
        bar.artifacts({ count: 3, dot: false });
        eq(read(), [false, '3', true, '', '', 'Artefakte 3', 'Artefakte'], 'ohne Punkt: Punkt verborgen, kein „neu“');
        bar.artifacts({ count: 0, dot: false });
        eq(read(), [true, '', true, '', '', 'Artefakte', 'Artefakte'], 'keine Artefakte: Zahl verborgen');
        // Name aus dem Inhalt (ohne Symbolplatz, Punkt und Verborgenes): Wort, Zahl, „neu“ – nicht nur der title.
        const spokenName = () => artifactsTab.children.filter(c => c.selector !== '.sidebar__tab-icon' && c.selector !== '.sidebar__dot'
          && !c.hidden && c.attrs['aria-hidden'] !== 'true').map(c => c.textContent).filter(Boolean).join(' ');
        bar.artifacts({ count: 3, dot: true });
        eq(spokenName(), 'Artefakte 3 neu', 'gesprochen: Wort, Zahl und neu');
        bar.artifacts({ count: 0, dot: false });
        eq(spokenName(), 'Artefakte', 'gesprochen ohne Zahl bei 0');
        """);

    // wide(true) setzt die Breite der Anzeige claude.ai
    // (50 % des Fensters, mindestens 480, das Terminal behält 360), Ziehen und Tasten am Griff bleiben in diesen Grenzen und gelten
    // bis wide(false); danach die Breite von vorher. Ohne Ziehen folgt die Breite dem Fenster; nichts davon wird gespeichert.
    [Fact]
    public void Breite_fuer_die_Anzeige_claude_ai() => Check("""
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 450 });
        toggleButton.fire('click');
        bar.wide(true);
        eq([widthVar(), handle.attrs['aria-valuemin'], handle.attrs['aria-valuemax'], handle.attrs['aria-valuenow']],
           ['960px', '480', '1560', '960'], 'breit: 50 % von 1920, Grenzen des Griffs 480 bis Fenster − 360');
        bar.wide(true);
        eq(widthVar(), '960px', 'zweimal an: nichts ändert sich');
        handle.fire('pointerdown', { button: 0, pointerId: 1, clientX: 1000 });
        handle.fire('pointermove', { pointerId: 1, clientX: 100 });
        handle.fire('pointerup', { pointerId: 1, clientX: 100 });
        eq(widthVar(), '1560px', 'Ziehen: höchstens Fenster − 360');
        workspace.clientWidth = 1200;
        for (const fn of windowListeners.resize ?? []) fn();
        eq(widthVar(), '840px', 'Fenster kleiner: die gezogene Breite bleibt in den Grenzen');
        handle.fire('keydown', { key: 'Home' });
        advance(400);
        eq(widthVar(), '480px', 'Pos1 am Griff: Untergrenze der Anzeige');
        bar.applyConfig({ autoOpen: true, autoCloseSeconds: 60, width: 420 });
        eq(widthVar(), '480px', 'neue Breite aus config gilt erst nach der Anzeige');
        bar.wide(false);
        eq([widthVar(), handle.attrs['aria-valuemin'], handle.attrs['aria-valuemax']], ['420px', '300', '480'], 'aus: die Breite von vorher (hier aus config)');
        bar.wide(true);
        eq(widthVar(), '600px', 'wieder an: ohne Ziehen 50 % des Fensters (die gezogene Breite gilt nur bis „← Liste“)');
        workspace.clientWidth = 2560;
        for (const fn of windowListeners.resize ?? []) fn();
        eq(widthVar(), '1280px', 'ohne Ziehen folgt die Breite dem Fenster');
        """);

    // Die Ziehlinie meldet jede Bewegung an das Register. Zieht man die breite Leiste schmaler, wandert die Linie in
    // die Fläche der Anzeige → „unsichtbar“; zurück heraus → „sichtbar“; beim Loslassen verschwindet sie → „sichtbar“. Ebenso mit
    // den Tasten am Griff (erst breiter, dann schmaler).
    [Fact]
    public void Ziehlinie_in_der_Flaeche_verbirgt_die_Anzeige() => CheckWithView("""
        // Lage der Linie wie im Browser: links = style.left, 2 px breit, volle Höhe.
        guide.getBoundingClientRect = () => { const left = parseFloat(guide.style.left); return { left, top: 0, right: left + 2, bottom: 900 }; };
        toggleButton.fire('click');
        bar.wide(true);
        eq(widthVar(), '960px', 'breit: Leiste ab 960');
        views.length = 0;
        handle.fire('pointerdown', { button: 0, pointerId: 1, clientX: 960 });
        eq([guide.hidden, guide.style.left, views], [false, '959px', [true]], 'Linie am Rand der Leiste: Anzeige bleibt sichtbar');
        handle.fire('pointermove', { pointerId: 1, clientX: 1160 });
        eq([guide.style.left, views.at(-1)], ['1159px', false], 'schmaler gezogen: Linie in der Fläche → unsichtbar');
        handle.fire('pointermove', { pointerId: 1, clientX: 1260 });
        eq(views.at(-1), false, 'jede Bewegung wird gemeldet (die Linie bleibt in der Fläche)');
        handle.fire('pointermove', { pointerId: 1, clientX: 900 });
        eq([guide.style.left, views.at(-1)], ['899px', true], 'breiter gezogen: Linie über dem Terminal → sichtbar');
        handle.fire('pointermove', { pointerId: 1, clientX: 1100 });
        const moves = views.length;
        handle.fire('pointerup', { pointerId: 1, clientX: 1100 });
        eq([guide.hidden, views.length, views.at(-1)], [true, moves + 1, true], 'Loslassen: Linie weg → sichtbar');
        views.length = 0;
        handle.fire('keydown', { key: 'ArrowLeft', shiftKey: true });
        eq(views, [true], 'Taste breiter: Linie links der Fläche');
        handle.fire('keydown', { key: 'ArrowRight', shiftKey: true });
        handle.fire('keydown', { key: 'ArrowRight', shiftKey: true });
        handle.fire('keydown', { key: 'ArrowRight', shiftKey: true });
        eq(views.at(-1), false, 'Tasten schmaler: Linie in der Fläche → unsichtbar');
        advance(400);
        eq([guide.hidden, views.at(-1)], [true, true], 'übernommen: Linie weg → sichtbar');
        """);

    // Reiter, Tooltips und gesprochene Wörter englisch („Agents“, „Files“, „Messages“, „Artifacts“); der Punkt „new“
    // steht im Tooltip als Wort, nicht fest im Code.
    [Fact]
    public void Reiter_englisch() => JsModule.LoadWithQuery("?lang=en", "sidebar.js", "icons.js", "texts/cockpit.js").Check(FakeDom + """
        eq([elements.tab.attrs.title, filesTab.attrs.title, messagesTab.attrs.title, artifactsTab.attrs.title],
          ['Agents', 'Files', 'Messages', 'Artifacts'], 'Tooltips der Reiter');
        eq([elements.tab.attrs['aria-label'], filesTab.attrs['aria-label'], messagesTab.attrs['aria-label']], ['Agents', 'Files', 'Messages'], 'aria-label');
        bar.agents(snap(2, agent('x', 'running'), agent('y', 'running')));
        eq([elements.tab.attrs.title, toggleButton.attrs.title], ['Agents · 2 active', 'Sidebar – 2 agents active'], 'Zähler im Tooltip');
        bar.artifacts({ count: 3, dot: true });
        eq([artifactsTab.attrs.title, tabPart(artifactsTab, '.sidebar__tab-new').textContent], ['Artifacts 3, new', 'new'], 'Tooltip mit Wort „new“');
        eq(/neu|Artefakt/.test(artifactsTab.attrs.title), false, 'kein deutsches Wort');
        eq([cockpitTexts.sidebar.closeTitle, cockpitTexts.sidebar.closeLabel, cockpitTexts.sidebar.label], ['Collapse', 'Collapse the sidebar', 'Sidebar'], 'Einklappen und Name der Leiste');
        """);
}
