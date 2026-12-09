// ViewTabsTests.cs – Tests für view-tabs.js mit preview-pane.js (Gerüst) an einem Schein-DOM
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class ViewTabsTests
{
    private const string FakeDom = """
        const sibling = node => {
          const parent = node.parentNode;
          return parent ? parent.childNodes[parent.childNodes.indexOf(node) + 1] ?? null : null;
        };
        class FakeText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
          get nextSibling() { return sibling(this); }
          contains(other) { return other === this; }
        }
        const scrolled = [];
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = '';
            this.style = { setProperty() {} }; this.value = ''; this.scrollTop = 0; this.scrollLeft = 0;
          }
          select() {}
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          get classList() {
            const self = this;
            const set = () => new Set(self.className.split(' ').filter(Boolean));
            return {
              contains: c => set().has(c),
              toggle(c, force) {
                const s = set(); const on = force ?? !s.has(c);
                if (on) s.add(c); else s.delete(c);
                self.className = [...s].join(' ');
                return on;
              },
            };
          }
          insertBefore(node, ref) {
            if (node.parentNode) node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1);
            const at = ref ? this.childNodes.indexOf(ref) : this.childNodes.length;
            this.childNodes.splice(at < 0 ? this.childNodes.length : at, 0, node);
            node.parentNode = this;
            return node;
          }
          appendChild(node) { return this.insertBefore(node, null); }
          append(...nodes) { for (const n of nodes) this.insertBefore(typeof n === 'object' ? n : new FakeText(n), null); }
          remove() {
            const parent = this.parentNode;
            if (parent && this.contains(document.activeElement)) document.activeElement = document.body;
            if (parent) { parent.childNodes.splice(parent.childNodes.indexOf(this), 1); this.parentNode = null; }
          }
          replaceChildren(...nodes) {
            for (const c of this.childNodes) {
              if (c.contains(document.activeElement)) document.activeElement = document.body;
              c.parentNode = null;
            }
            this.childNodes = [];
            this.append(...nodes);
          }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { this.replaceChildren(); if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { delete this.attrs[k]; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          fire(type, ev = {}) {
            const e = Object.assign({ target: this, prevented: false, preventDefault() { this.prevented = true; }, stopPropagation() {} }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() { document.activeElement = this; }
          scrollIntoView(options) { scrolled.push([this, options]); }
        }
        const docListeners = {};
        globalThis.document = {
          body: new FakeElement('body'),
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
          addEventListener(type, fn) { (docListeners[type] ??= []).push(fn); },
          removeEventListener(type, fn) { docListeners[type] = (docListeners[type] ?? []).filter(f => f !== fn); },
        };
        const winListeners = {};
        const win = {
          addEventListener(type, fn) { (winListeners[type] ??= []).push(fn); },
          removeEventListener(type, fn) { winListeners[type] = (winListeners[type] ?? []).filter(f => f !== fn); },
        };
        const listening = () => (docListeners.keyup ?? []).length + (winListeners.blur ?? []).length;
        // Loslassen einer Taste (Erfassungsphase am Dokument) und Fokusverlust des Fensters
        const keyup = (code, f = {}) => {
          const ev = { type: 'keyup', code, key: code, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, target: document.activeElement, ...f };
          for (const fn of [...(docListeners.keyup ?? [])]) fn(ev);
          return ev;
        };
        const blurWindow = () => { for (const fn of [...(winListeners.blur ?? [])]) fn({ type: 'blur' }); };
        // Fokus, den der Nutzer selbst setzt (Tab, Klick): wie im Browser mit focusin am Dokument
        const focusByUser = node => { node.focus(); for (const fn of [...(docListeners.focusin ?? [])]) fn({ type: 'focusin', target: node }); };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];

        const bar = new FakeElement('div');
        const terminalTab = new FakeElement('button');
        terminalTab.className = 'view-tab view-tab--terminal view-tab--active';
        terminalTab.setAttribute('aria-selected', 'true');
        terminalTab.setAttribute('tabindex', '0');
        bar.append(terminalTab);
        // Pfeile der Leiste (UX Teil 1, Task 7): links hinter „Terminal“, rechts vor den Balken; beide starten hidden.
        const arrowLeft = new FakeElement('button');
        const arrowRight = new FakeElement('button');
        arrowLeft.hidden = true; arrowRight.hidden = true;
        arrowLeft.className = 'view-tabs__arrow view-tabs__arrow--left'; arrowRight.className = 'view-tabs__arrow view-tabs__arrow--right';
        bar.append(arrowLeft);
        // Reiter „Nutzung“ (Plan „Nutzung und Kontext“, Task 12): fester Reiter hinter „Terminal“, startet hidden, eigene Ebene.
        const usageRoot = new FakeElement('div');
        usageRoot.className = 'view-tab view-tab--usage';
        usageRoot.hidden = true;
        const usageTab = new FakeElement('button');
        usageTab.className = 'view-tab__main';
        usageTab.setAttribute('aria-selected', 'false');
        usageTab.setAttribute('tabindex', '-1');
        const usageClose = new FakeElement('button');
        usageClose.className = 'view-tab__close';
        usageRoot.append(usageTab, usageClose);
        bar.append(usageRoot);
        bar.append(arrowRight);
        const usageLayer = new FakeElement('section');
        usageLayer.hidden = true;
        const usageScroll = new FakeElement('div');
        usageLayer.append(usageScroll);
        const usageEvents = []; // ['open', Abschnitt, created] und ['close'] wie main.js sie an den Host weitergibt
        const badge = new FakeElement('span');
        const badgeText = new FakeElement('span');
        const layer = new FakeElement('section');
        layer.hidden = true;
        const term = new FakeElement('div');
        const textarea = new FakeElement('textarea');
        term.append(textarea);
        document.activeElement = textarea;
        const sent = [];
        const activated = [];
        let limits = 0;
        const pane = createPreviewPane(layer, { send: (type, fields) => sent.push([type, fields]) });
        // Aufrufe an die Vorschau mitschreiben (Plan 3c-3, Task 4): releaseTab statt closeTab, openTab beim Andocken.
        const paneCalls = [];
        for (const name of ['openTab', 'closeTab', 'releaseTab', 'reveal', 'focus']) {
          const real = pane[name];
          pane[name] = (...args) => { paneCalls.push([name, ...args]); return real(...args); };
        }
        const tabs = createTabs({ max: 3 });
        const detachedOpens = [];
        let terminalFocuses = 0;
        const views = createViewTabs({ bar, terminalTab, arrowLeft, arrowRight, badge, badgeText, layer, terminal: term, doc: document, win,
          usage: { root: usageRoot, tab: usageTab, close: usageClose, layer: usageLayer } }, {
          tabs,
          pane,
          onUsageOpen: (section, created) => usageEvents.push(['open', section, created]),
          onUsageClose: () => usageEvents.push(['close']),
          onUsageUndock: section => usageEvents.push(['undock', section]),
          onUsageReset: () => usageEvents.push(['reset']),
          focusUsage: () => usageScroll.focus(),
          // wie term.focus() im Browser: ein inertes Terminal nimmt keinen Fokus
          focusTerminal: () => { terminalFocuses++; if (!term.inert) textarea.focus(); },
          onActivated: id => activated.push(id),
          onLimit: () => { limits++; },
          onDetachedOpen: (id, request) => detachedOpens.push([id, request]),
        });
        const fileTabs = () => byClass(bar, 'view-tab--file');
        const tabRoot = id => fileTabs().find(t => t.dataset.tab === id);
        const tabMain = id => one(tabRoot(id), 'view-tab__main');
        const article = id => byClass(layer, 'preview').find(a => a.dataset.tab === id);
        const focusIn = node => node.contains(document.activeElement);

        """;

    private static void Check(string body) =>
        JsModule.Load("view-tabs.js", "preview-pane.js", "view-tabs-policy.js", "file-kinds.js", "cockpit-keys.js", "icons.js").Check(FakeDom + body);

    [Fact]
    public void Öffnen_zeigt_die_Vorschau_und_lässt_das_Terminal_stehen() => Check("""
        eq(views.open({ path: 'C:\\p\\docs\\plan.md', kind: 'doc', view: 'preview' }), 'p1', 'Kennung');
        eq([layer.hidden, views.previewActive, views.activeId, term.inert], [false, true, 'p1', true], 'Vorschau sichtbar, Terminal inert');
        eq(sent, [['preview-open', { tab: 'p1', path: 'C:\\p\\docs\\plan.md' }]], 'Inhalt angefordert');
        eq([focusIn(layer), document.activeElement === one(article('p1'), 'preview__body')], [true, true], 'Fokus in der Vorschau');
        eq([tabMain('p1').getAttribute('aria-selected'), tabMain('p1').getAttribute('tabindex'), tabMain('p1').getAttribute('aria-controls')],
           ['true', '0', 'preview-layer'], 'Reiter der Datei gewählt');
        eq([terminalTab.getAttribute('aria-selected'), terminalTab.getAttribute('tabindex'), terminalTab.classList.contains('view-tab--active')],
           ['false', '-1', false], 'Reiter „Terminal“ abgewählt');
        eq([one(tabRoot('p1'), 'view-tab__label').textContent, tabMain('p1').getAttribute('title')], ['plan.md', 'C:\\p\\docs\\plan.md'], 'Name und Pfad');
        eq([tabRoot('p1').getAttribute('role'), one(tabRoot('p1'), 'view-tab__close').getAttribute('aria-label')],
           ['presentation', 'plan.md schließen'], 'Aufbau des Reiters');
        eq([one(article('p1'), 'preview__path').textContent, one(article('p1'), 'preview__placeholder').textContent], ['C:\\p\\docs\\plan.md', 'Lade …'], 'Gerüst');
        eq(scrolled.length, 0, 'kein scrollIntoView (es rollte die Leiste auch senkrecht, Review Task 7, K3)');
        eq(activated, ['p1'], 'onActivated');

        eq(views.open({ path: 'c:/P/docs/PLAN.md', kind: 'doc', view: 'preview' }), 'p1', 'schon offen');
        eq([sent.length, fileTabs().length], [1, 1], 'kein zweiter Reiter, keine zweite Anfrage');

        views.showTerminal();
        eq([layer.hidden, views.previewActive, term.inert, document.activeElement === textarea, article('p1').hidden],
           [true, false, false, true, true], 'Terminal: Ebene weg, Fokus ins Terminal');
        eq([terminalTab.getAttribute('aria-selected'), tabMain('p1').getAttribute('tabindex')], ['true', '-1'], 'rollender tabindex');

        tabMain('p1').fire('click');
        eq([views.activeId, focusIn(layer), term.inert], ['p1', true, true], 'Klick auf den Reiter');
        terminalTab.fire('click');
        eq([views.activeId, document.activeElement === textarea], ['terminal', true], 'Klick auf „Terminal“ gibt dem Terminal den Fokus');
        views.showTerminal({ focus: 'none' });
        eq(document.activeElement === textarea, true, 'focus none bewegt nichts');
        """);

    [Fact]
    public void Schließen_gibt_den_Fokus_in_die_neue_Ansicht() => Check("""
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\src\\b.cs', kind: 'program', view: 'changes' });
        views.open({ path: 'C:\\p\\c.log', kind: 'text', view: 'preview' });
        eq(sent.filter(s => s[0] === 'preview-open').map(s => s[1].tab), ['p1', 'p3'], 'Programmdatei ohne preview-open');
        eq(sent.filter(s => s[0] === 'file-changes'), [['file-changes', { path: 'C:\\p\\src\\b.cs' }]], 'Programmdatei: Änderungen angefordert');
        eq(one(article('p2'), 'preview__placeholder').textContent, 'Lade Änderungen …', 'Platzhalter „Änderungen“');
        eq([views.open({ path: 'C:\\p\\d.txt', kind: 'text', view: 'preview' }), limits, fileTabs().length, views.activeId],
           [null, 1, 3, 'p3'], 'Höchstzahl: Hinweis, nichts still geschlossen');

        views.activate('p2');
        one(tabRoot('p2'), 'view-tab__close').fire('click');
        eq([views.activeId, focusIn(article('p3')), fileTabs().length], ['p3', true, 2], '✕: rechter Nachbar mit Fokus');
        eq(sent.filter(s => s[0] === 'preview-close').length, 0, 'kein preview-close für die Programmdatei');

        tabRoot('p1').fire('mousedown', { button: 1 });
        const middle = tabRoot('p1').fire('auxclick', { button: 1 });
        eq([middle.prevented, views.activeId, fileTabs().length], [true, 'p3', 1], 'Mittelklick auf einen anderen Reiter: der aktive bleibt');
        eq(sent[sent.length - 1], ['preview-close', { tab: 'p1' }], 'preview-close');
        eq(tabRoot('p3').fire('mousedown', { button: 1 }).prevented, true, 'Mittelklick ohne Rollen');
        eq(tabRoot('p3').fire('auxclick', { button: 2 }).prevented, false, 'rechte Taste schließt nicht');

        views.closeActive();
        eq([views.activeId, layer.hidden, term.inert, document.activeElement === textarea], ['terminal', true, false, true], 'letzter zu → Terminal mit Fokus');
        views.closeActive();
        eq(views.activeId, 'terminal', 'Terminal schließt nie');
        eq(byClass(layer, 'preview').length, 0, 'alle Vorschauen weg');
        """);

    [Fact]
    public void Pfeiltasten_in_der_Leiste_lassen_den_Fokus_auf_dem_Reiter() => Check("""
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        const press = key => bar.fire('keydown', { key, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false, isComposing: false });
        eq(press('ArrowRight').prevented, true, 'Taste genommen');
        eq([views.activeId, document.activeElement === terminalTab, layer.hidden], ['terminal', true, true], 'nach dem letzten: Terminal, Fokus auf dem Reiter');
        press('ArrowRight');
        eq([views.activeId, document.activeElement === tabMain('p1')], ['p1', true], 'zyklisch zum ersten');
        press('End');
        eq([views.activeId, document.activeElement === tabMain('p2')], ['p2', true], 'Ende');
        press('Home');
        eq(views.activeId, 'terminal', 'Pos1');
        eq(bar.fire('keydown', { key: 'ArrowRight', ctrlKey: true }).prevented, false, 'mit Strg nicht');
        views.next({ focus: 'tab' });
        eq([views.activeId, document.activeElement === tabMain('p1')], ['p1', true], 'next mit Fokus auf dem Reiter');
        views.prev();
        eq([views.activeId, document.activeElement === textarea], ['terminal', true], 'prev mit Fokus in die Ansicht');
        """);

    [Fact]
    public void Inhalt_Kopfzeile_und_Abzeichen() => Check("""
        views.open({ path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        views.open({ path: 'C:\\p\\src\\a.cs', kind: 'program', view: 'changes' });
        pane.update({ type: 'preview', tab: 'p9', path: 'C:\\x', state: 'ok', text: 'fremd' });
        eq(walk(layer, n => n.textContent === 'fremd').length, 0, 'unbekannter Reiter verworfen');
        pane.update({ type: 'preview', tab: 'p1', path: 'C:\\p\\notes.txt', relPath: 'notes.txt', state: 'ok', text: 'a\nb', binary: false });
        eq([one(article('p1'), 'preview__text').textContent, one(article('p1'), 'preview__path').textContent], ['a\nb', 'notes.txt'], 'Text als Text, relPath');
        pane.update({ type: 'preview', tab: 'p1', path: 'C:\\p\\notes.txt', relPath: null, state: 'denied', reason: 'außerhalb des Arbeitsordners', binary: false });
        eq([one(article('p1'), 'preview__note-text').textContent, one(article('p1'), 'preview__path').textContent, byClass(article('p1'), 'preview__text').length],
           ['Keine Vorschau: außerhalb des Arbeitsordners.', 'C:\\p\\notes.txt', 0], 'Zustand in der Hinweiszeile, voller Pfad ohne relPath, Inhalt weg');
        pane.syncWorkfiles(new Map([['c:\\p\\src\\a.cs', { path: 'C:\\p\\src\\a.cs', relPath: 'src\\a.cs', hasChanges: true }]]));
        eq([one(article('p2'), 'preview__path').textContent, one(article('p2'), 'preview__path').getAttribute('title')],
           ['src\\a.cs', 'C:\\p\\src\\a.cs'], 'Programmdatei: relPath aus den Workfiles (P-C7)');

        const WAIT = terminalBadge({ waiting: 1, previewActive: true });
        const DONE = terminalBadge({ waiting: 0, turnsSeen: 0, turns: 1, previewActive: true });
        eq([WAIT, DONE], ['waiting', 'done'], 'Zustandsnamen statt Zeichen');
        views.setBadge(WAIT);
        eq([badge.textContent, badge.dataset.state, badgeText.textContent, terminalTab.getAttribute('title')],
           [ICONS.waiting, 'waiting', ' – Claude wartet auf eine Freigabe oder Antwort', 'Terminal – Claude wartet auf eine Freigabe oder Antwort'], 'Wartend mit Symbol, Text und Farbe');
        views.setBadge(DONE);
        eq([badge.textContent, badge.dataset.state, one(badge, 'wb-icon').className], [ICONS.done, 'done', 'wb-icon wb-icon--small'], 'Fertig, Symbol 12 px');
        views.setBadge(null);
        eq([badge.textContent, badge.dataset.state, badgeText.textContent, terminalTab.getAttribute('title')], ['', undefined, '', 'Terminal'], 'leer');
        views.setBadge(WAIT);
        views.setBadge('');
        eq([badge.textContent, badge.dataset.state], ['', undefined], 'auch der leere Text löscht');
        """);

    [Fact]
    public void Reiter_tragen_Symbole_aus_ICONS() => Check("""
        views.open({ path: 'C:\\p\\notes.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        views.open({ path: 'C:\\p\\src\\a.cs', kind: 'program', view: 'changes' });
        const glyph = node => one(node, 'wb-icon')?.textContent;
        eq([glyph(terminalTab), glyph(usageTab), glyph(usageClose)], [ICONS.terminal, ICONS.usage, ICONS.close], 'Terminal, Nutzung und Schließen');
        eq([glyph(tabMain('p1')), glyph(tabMain('p2')), glyph(tabMain('p3'))], [ICONS.markdown, ICONS.text, ICONS.program], 'Art-Symbol der Dateien');
        eq([glyph(one(tabRoot('p1'), 'view-tab__close')), one(tabRoot('p1'), 'view-tab__close').getAttribute('tabindex'),
            one(tabRoot('p1'), 'view-tab__close').getAttribute('aria-label')], [ICONS.close, '-1', 'notes.md schließen'], 'Schließen: Name wie bisher');
        eq(one(one(tabRoot('p1'), 'view-tab__close'), 'wb-icon').className, 'wb-icon wb-icon--small', 'Schließen 12 px');
        eq([one(tabMain('p1'), 'view-tab__label').textContent, tabMain('p1').childNodes.length], ['notes.md', 2], 'Symbol vor dem Namen');
        eq(one(tabMain('p1'), 'view-tab__icon').getAttribute('aria-hidden'), null, 'der Platz trägt das Symbol, das Symbol ist aria-hidden');
        eq(one(tabMain('p1'), 'wb-icon').getAttribute('aria-hidden'), 'true', 'Symbol aria-hidden');
        """);

    [Fact]
    public void Pfeile_nur_an_ueberlaufenden_Kanten() => Check("""
        const state = () => [arrowLeft.hidden, arrowRight.hidden];
        const glyph = node => node.childNodes[0]?.textContent;
        eq([arrowLeft.getAttribute('tabindex'), arrowLeft.getAttribute('aria-hidden'), arrowRight.getAttribute('tabindex'), arrowRight.getAttribute('aria-hidden')],
           ['-1', 'true', '-1', 'true'], 'nie in der Tab-Folge, nicht vorgelesen');
        eq([glyph(arrowLeft), glyph(arrowRight)], [ICONS.chevronLeft, ICONS.chevronRight], 'Symbole');
        bar.clientWidth = 500; bar.scrollWidth = 500; bar.scrollLeft = 0;
        bar.fire('scroll');
        eq(state(), [true, true], 'ohne Überlauf beide verborgen');
        bar.scrollWidth = 1000;
        bar.fire('scroll');
        eq(state(), [true, false], 'am Anfang nur rechts');
        bar.scrollLeft = 250;
        bar.fire('scroll');
        eq(state(), [false, false], 'in der Mitte beide');
        bar.scrollLeft = 500;
        bar.fire('scroll');
        eq(state(), [false, true], 'am Ende nur links');
        bar.scrollWidth = 500; bar.scrollLeft = 0;
        for (const fn of winListeners.resize ?? []) fn({ type: 'resize' });
        eq(state(), [true, true], 'die Größe des Fensters rechnet neu');
        bar.scrollWidth = 1000;
        views.open({ path: 'C:\\p\\a.txt', kind: 'text', view: 'preview' });
        eq(state(), [true, false], 'ein neuer Reiter rechnet neu');
        bar.scrollWidth = 500;
        views.close('p1');
        eq(state(), [true, true], 'Schließen rechnet neu');
        """);

    [Fact]
    public void Pfeil_rollt_um_80_Prozent() => Check("""
        bar.clientWidth = 500; bar.scrollWidth = 2000; bar.scrollLeft = 0;
        bar.fire('scroll');
        arrowRight.fire('click');
        eq(bar.scrollLeft, 400, 'rechts: 80 % der sichtbaren Breite');
        arrowRight.fire('click');
        eq(bar.scrollLeft, 800, 'noch einmal');
        arrowLeft.fire('click');
        eq(bar.scrollLeft, 400, 'links');
        arrowLeft.fire('click'); arrowLeft.fire('click');
        eq(bar.scrollLeft, 0, 'nie unter 0');
        eq(document.activeElement === textarea, true, 'die Pfeile nehmen den Fokus nicht');
        const down = arrowRight.fire('mousedown');
        eq(down.prevented, true, 'ein Druck lässt den Fokus, wo er ist');
        """);

    [Fact]
    public void Pfad_des_Hosts_ersetzt_die_Schreibweise_der_Anfrage() => Check("""
        views.open({ path: 'C:\\p\\LANGER~1\\plan.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        eq(views.setPath('p1', 'C:\\p\\Langer Ordner\\plan.md'), true, 'anderer Schlüssel → übernommen');
        eq([tabMain('p1').getAttribute('title'), one(article('p1'), 'preview__path').getAttribute('title')],
           ['C:\\p\\Langer Ordner\\plan.md', 'C:\\p\\Langer Ordner\\plan.md'], 'Reiter und Kopfzeile');
        eq([views.open({ path: 'c:/p/langer ordner/PLAN.md', kind: 'doc', view: 'preview' }), fileTabs().length], ['p1', 2], 'neue Schreibweise findet den Reiter');
        eq([views.open({ path: 'C:\\p\\LANGER~1\\plan.md', kind: 'doc', view: 'preview' }), fileTabs().length], ['p1', 2], 'alte Schreibweise findet den Reiter weiter (Review Task 7, K2)');
        pane.syncWorkfiles(new Map([[pathKey('C:\\p\\LANGER~1\\plan.md'), { path: 'C:\\p\\LANGER~1\\plan.md', relPath: 'LANGER~1\\plan.md', hasChanges: true, lastChanged: 'a' }]]));
        eq(one(article('p1'), 'preview__switch').hidden, false, 'Workfile unter der alten Schreibweise: Umschalter da');
        eq(views.setPath('p1', 'C:\\P\\langer ordner\\plan.md'), false, 'gleicher Schlüssel: nichts zu tun');
        eq(views.setPath('p2', 'C:\\p\\Langer Ordner\\plan.md'), false, 'ein anderer Reiter hat den Schlüssel: zwei Reiter bleiben');
        eq(tabMain('p2').getAttribute('title'), 'C:\\p\\b.md', 'p2 unverändert');
        eq([views.setPath('terminal', 'C:\\x'), views.setPath('p9', 'C:\\x'), views.setPath('p2', '')], [false, false, false], 'ungültig');
        """);

    // Eine Taste aus Vorschau oder Reiterleiste, die das
    // Terminal aktiv macht, legt den Fokus zuerst auf den Reiter „Terminal“; ins Terminal geht er erst, wenn alle Tasten
    // des Kürzels los sind. Wiederholungen und das Loslassen landen so in der Leiste, nicht bei Claude. Der Tastenweg
    // wie in main.js (handleCockpitKey): cockpitKeyAction, tabFocus, views.next/prev/closeActive/showTerminal.
    private const string Keys = """
        const keydown = (fields, target = document.activeElement) => {
          const ev = { type: 'keydown', key: '', code: '', keyCode: 0, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false,
            repeat: false, isComposing: false, target, ...fields };
          const inBar = bar.contains(target);
          const action = cockpitKeyAction(ev, term.contains(target), { previewActive: views.previewActive, previewFocused: layer.contains(target) || usageLayer.contains(target) || inBar });
          if (action === 'tab-next') views.next({ focus: tabFocus(inBar), key: ev });
          else if (action === 'tab-prev') views.prev({ focus: tabFocus(inBar), key: ev });
          else if (action === 'tab-close') views.closeActive({ focus: 'release', key: ev });
          else if (action === 'preview-escape') views.showTerminal({ focus: 'release', key: ev });
          return action;
        };
        const CTRL_TAB = { key: 'Tab', code: 'Tab', keyCode: 9, ctrlKey: true };
        const ESC = { key: 'Escape', code: 'Escape', keyCode: 27 };
        const CTRL_W = { key: 'w', code: 'KeyW', keyCode: 0x57, ctrlKey: true };
        const inTerminal = () => document.activeElement === textarea;

        """;

    [Fact]
    public void Kürzel_ins_Terminal_wirkt_erst_nach_dem_Loslassen() => Check(Keys + """
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        eq(document.activeElement === one(article('p1'), 'preview__body'), true, 'Fokus in der Vorschau');
        eq(keydown(CTRL_TAB), 'tab-next', 'Strg+Tab');
        eq([views.activeId, document.activeElement === terminalTab, inTerminal(), term.inert], ['terminal', true, false, false],
           'Terminal aktiv, Fokus auf dem Reiter „Terminal“, nicht im Terminal');
        eq(keydown({ ...CTRL_TAB, repeat: true }), 'tab-next', 'Wiederholung landet in der Leiste');
        eq([views.activeId, document.activeElement === tabMain('p1'), inTerminal()], ['p1', true, false], 'Wiederholung blättert weiter, kein Fokus im Terminal');
        keydown({ ...CTRL_TAB, repeat: true });
        eq([views.activeId, document.activeElement === terminalTab, inTerminal()], ['terminal', true, false], 'noch eine Wiederholung: wieder „Terminal“');
        keyup('Tab', { ctrlKey: true });
        eq([document.activeElement === terminalTab, inTerminal()], [true, false], 'Tab los, Strg gehalten: Fokus bleibt auf dem Reiter');
        keyup('ControlLeft');
        eq([inTerminal(), listening()], [true, 0], 'alle Tasten los: Fokus im Terminal, Empfänger wieder weg');

        tabMain('p1').fire('click');
        eq(keydown({ ...CTRL_TAB, shiftKey: true }), 'tab-prev', 'Strg+Umschalt+Tab');
        keyup('Tab', { ctrlKey: true, shiftKey: true });
        keyup('ShiftLeft', { ctrlKey: true });
        eq([document.activeElement === terminalTab, inTerminal()], [true, false], 'Tab und Umschalt los, Strg gehalten: noch auf dem Reiter');
        keyup('ControlLeft');
        eq(inTerminal(), true, 'Strg als letzte los: Fokus im Terminal');

        tabMain('p1').fire('click');
        keydown(CTRL_TAB);
        blurWindow();
        keyup('Tab', { ctrlKey: true });
        keyup('ControlLeft');
        eq([document.activeElement === terminalTab, inTerminal(), listening()], [true, false, 0], 'Fenster verliert den Fokus vor dem Loslassen: Fokus bleibt auf dem Reiter');

        tabMain('p1').fire('click');
        eq(keydown(ESC), 'preview-escape', 'Esc');
        eq([views.activeId, document.activeElement === terminalTab], ['terminal', true], 'Esc: Terminal aktiv, Fokus auf dem Reiter');
        eq([keydown({ ...ESC, repeat: true }), inTerminal()], [null, false], 'Wiederholung von Esc: nichts, kein Fokus im Terminal');
        keyup('Escape');
        eq(inTerminal(), true, 'Esc los: Fokus im Terminal');

        tabMain('p1').fire('click');
        eq(keydown(CTRL_W), 'tab-close', 'Strg+W auf dem letzten Reiter');
        eq([views.activeId, fileTabs().length, document.activeElement === terminalTab], ['terminal', 0, true], 'Fokus auf dem Reiter „Terminal“');
        eq([keydown({ ...CTRL_W, repeat: true }), inTerminal()], [null, false], 'Wiederholung von Strg+W: nichts');
        keyup('KeyW', { ctrlKey: true });
        eq(inTerminal(), false, 'W los, Strg gehalten');
        keyup('ControlLeft');
        eq(inTerminal(), true, 'Strg los: Fokus im Terminal');
        """);

    [Fact]
    public void Loslassen_wirkt_nur_wenn_der_Fokus_noch_in_der_Leiste_steht() => Check(Keys + """
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        keydown(CTRL_TAB);
        const elsewhere = new FakeElement('input');
        elsewhere.focus();
        keyup('Tab', { ctrlKey: true });
        keyup('ControlLeft');
        eq([document.activeElement === elsewhere, listening()], [true, 0], 'Fokus inzwischen woanders: bleibt dort');

        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        views.activate('p1');
        keydown(CTRL_TAB);
        eq([views.activeId, document.activeElement === one(article('p2'), 'preview__body'), listening()], ['p2', true, 0],
           'zwischen Vorschau-Reitern: Fokus sofort in die Vorschau, kein Warten');
        keydown(CTRL_TAB);
        keydown({ ...CTRL_TAB, repeat: true });
        eq([views.activeId, document.activeElement === tabMain('p1')], ['p1', true], 'über „Terminal“ hinaus geblättert: Fokus auf dem Reiter');
        keyup('Tab', { ctrlKey: true });
        keyup('ControlLeft');
        eq([views.activeId, document.activeElement === one(article('p1'), 'preview__body')], ['p1', true], 'losgelassen auf einer Datei: Fokus in deren Vorschau');

        views.showTerminal({ focus: 'tab' });
        const enter = bar.fire('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false,
          repeat: false, isComposing: false, target: terminalTab });
        eq([enter.prevented, document.activeElement === terminalTab, inTerminal()], [true, true, false], 'Eingabe auf „Terminal“: kein Klick, Fokus bleibt bis zum Loslassen');
        eq(bar.fire('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false,
          repeat: true, isComposing: false, target: terminalTab }).prevented, true, 'Wiederholung genommen');
        keyup('Enter');
        eq(inTerminal(), true, 'Eingabe los: Fokus im Terminal');

        views.activate('p1', { focus: 'tab' });
        views.showTerminal({ focus: 'tab' });
        views.focusActive({ focus: 'release', key: { type: 'keydown', code: 'Escape' } });
        eq([document.activeElement === terminalTab, inTerminal()], [true, false], 'focusActive mit release (Esc schließt die Schublade aus der Leiste)');
        keyup('Escape');
        eq(inTerminal(), true, 'danach im Terminal');
        """);

    // Lässt der Nutzer Strg vor Tab los, wiederholt Windows Tab weiter – ohne Strg. Diese
    // Wiederholungen nimmt die Leiste, solange sie auf das Loslassen wartet; sonst führte die Fokusreihenfolge des Browsers
    // vom Reiter „Terminal“ ins Terminal, und die nächsten Wiederholungen und das Loslassen gingen an Claude.
    [Fact]
    public void Tab_Wiederholungen_ohne_Strg_bleiben_bis_zum_Loslassen_in_der_Leiste() => Check(Keys + """
        const tabOnBar = (f = {}) => bar.fire('keydown', { type: 'keydown', key: 'Tab', code: 'Tab', keyCode: 9, ctrlKey: false, shiftKey: false,
          altKey: false, metaKey: false, repeat: true, isComposing: false, target: document.activeElement, ...f });
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        eq(keydown(CTRL_TAB), 'tab-next', 'Strg+Tab aus der Vorschau');
        eq([views.activeId, document.activeElement === terminalTab], ['terminal', true], 'Fokus auf dem Reiter „Terminal“');
        eq(tabOnBar({ ctrlKey: true }).prevented, false, 'Strg+Tab-Wiederholung: die Leiste lässt sie für handleCockpitKey durch');
        eq(keydown({ ...CTRL_TAB, repeat: true }), 'tab-next', 'Strg+Tab-Wiederholung blättert weiter');
        keydown({ ...CTRL_TAB, repeat: true });
        eq([views.activeId, document.activeElement === terminalTab], ['terminal', true], 'wieder „Terminal“');
        keyup('ControlLeft');
        eq([document.activeElement === terminalTab, inTerminal()], [true, false], 'Strg zuerst los, Tab gehalten: Fokus bleibt auf dem Reiter');
        eq(tabOnBar().prevented, true, 'Tab-Wiederholung ohne Strg: genommen (keine Fokusreihenfolge ins Terminal)');
        eq(tabOnBar({ shiftKey: true }).prevented, true, 'Umschalt+Tab-Wiederholung ohne Strg: ebenso genommen');
        eq(tabOnBar().prevented, true, 'noch eine Wiederholung');
        eq([views.activeId, document.activeElement === terminalTab, inTerminal()], ['terminal', true, false], 'Fokus weiter auf „Terminal“');
        keyup('Tab');
        eq([inTerminal(), listening()], [true, 0], 'Tab los: Fokus im Terminal, kein Empfänger mehr');
        eq(tabOnBar({ target: terminalTab }).prevented, false, 'ohne Warten: eine Tab-Wiederholung bleibt unberührt');

        tabMain('p1').fire('click');
        eq(keydown({ ...CTRL_TAB, shiftKey: true }), 'tab-prev', 'Strg+Umschalt+Tab aus der Vorschau');
        keyup('ControlLeft', { shiftKey: true });
        eq(tabOnBar({ shiftKey: true }).prevented, true, 'Strg zuerst los: Umschalt+Tab-Wiederholung genommen');
        eq(document.activeElement === terminalTab, true, 'Fokus bleibt auf „Terminal“ (Umschalt+Tab führte sonst rückwärts aus der Seite)');
        keyup('Tab', { shiftKey: true });
        eq([document.activeElement === terminalTab, inTerminal()], [true, false], 'Tab los, Umschalt gehalten: noch auf dem Reiter');
        keyup('ShiftLeft');
        eq([inTerminal(), listening()], [true, 0], 'Umschalt los: Fokus im Terminal');

        tabMain('p1').fire('click');
        keydown(CTRL_TAB);
        keyup('Tab', { ctrlKey: true });
        keyup('ControlLeft');
        eq(inTerminal(), true, 'Strg+Tab ohne Wiederholung: wie bisher');
        // Tab neu gedrückt, solange noch eine Taste des Kürzels gehalten ist (Strg+Umschalt+Tab, Tab und Strg los, Umschalt
        // gehalten): der Nutzer geht bewusst weiter – die Fokusreihenfolge des Browsers gilt wie immer.
        tabMain('p1').fire('click');
        keydown({ ...CTRL_TAB, shiftKey: true });
        keyup('Tab', { ctrlKey: true, shiftKey: true });
        keyup('ControlLeft', { shiftKey: true });
        eq([document.activeElement === terminalTab, listening() > 0], [true, true], 'Umschalt gehalten: Warten läuft');
        eq(tabOnBar({ repeat: false, shiftKey: true }).prevented, false, 'Umschalt+Tab neu gedrückt während des Wartens: Fokusreihenfolge wie immer');
        focusByUser(textarea); // wohin der Browser den Fokus gibt
        keyup('Tab', { shiftKey: true });
        keyup('ShiftLeft');
        eq([inTerminal(), listening()], [true, 0], 'das Loslassen ändert danach nichts mehr');
        tabMain('p1').fire('click');
        keydown(ESC);
        eq(tabOnBar({ repeat: true }).prevented, false, 'Wiederholung einer anderen Taste als der auslösenden (Esc): unberührt');
        keyup('Escape');
        eq(inTerminal(), true, 'Esc los: Fokus im Terminal');
        """);

    // Umschalt+Eingabe auf „Terminal“ wie Eingabe ohne Zusatztaste (wie onPress, dom.js) –
    // kein Klick des Browsers beim Drücken, ins Terminal erst nach dem Loslassen aller Tasten.
    [Fact]
    public void Umschalt_Eingabe_auf_Terminal_wartet_auf_das_Loslassen() => Check(Keys + """
        const enterOnBar = (f = {}) => bar.fire('keydown', { type: 'keydown', key: 'Enter', code: 'Enter', keyCode: 13, ctrlKey: false, shiftKey: true,
          altKey: false, metaKey: false, repeat: false, isComposing: false, target: terminalTab, ...f });
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.showTerminal({ focus: 'tab' });
        const first = enterOnBar();
        eq([first.prevented, views.activeId, document.activeElement === terminalTab, inTerminal()], [true, 'terminal', true, false],
           'Umschalt+Eingabe auf „Terminal“: kein Klick des Browsers, Fokus bleibt bis zum Loslassen');
        eq(enterOnBar({ repeat: true }).prevented, true, 'Wiederholung genommen');
        keyup('Enter', { shiftKey: true });
        eq([document.activeElement === terminalTab, inTerminal()], [true, false], 'Eingabe los, Umschalt gehalten: noch auf dem Reiter');
        keyup('ShiftLeft');
        eq([inTerminal(), listening()], [true, 0], 'Umschalt los: Fokus im Terminal');

        // Wie onPress auf ✕ eines Hinweises: Umschalt+Eingabe aus einem Knopf außerhalb, die Wiederholung trifft „Terminal“.
        tabMain('p1').fire('click');
        views.showTerminal({ focus: 'tab' });
        views.focusActive({ focus: 'release', key: { type: 'keydown', key: 'Enter', code: 'Enter', shiftKey: true } });
        eq(enterOnBar({ repeat: true }).prevented, true, 'Umschalt+Eingabe-Wiederholung auf „Terminal“: genommen, kein Klick');
        eq([views.activeId, document.activeElement === terminalTab, inTerminal()], ['terminal', true, false], 'Fokus bleibt auf dem Reiter');
        keyup('Enter', { shiftKey: true });
        keyup('ShiftLeft');
        eq(inTerminal(), true, 'alles los: Fokus im Terminal');
        eq(enterOnBar({ ctrlKey: true, shiftKey: false, target: terminalTab }).prevented, false, 'Strg+Eingabe bleibt unberührt');
        """);

    // Bricht ein Fensterwechsel das Warten ab, bleibt der Fokus sicher auf „Terminal“. Kommt
    // das Fenster zurück (Nachricht focus), geht er in die aktive Ansicht – nur, wenn er noch dort liegt, wo das Warten ihn
    // hingelegt hat. Verdrahtet wie main.js: if (views.parkedByRelease || !focusOnCockpitControl()) focusActiveView().
    [Fact]
    public void Rückkehr_nach_Fensterwechsel_während_des_Wartens_führt_ins_Terminal() => Check(Keys + """
        const onControl = () => !!document.activeElement && document.activeElement !== document.body && !term.contains(document.activeElement);
        const windowBack = () => { if (views.parkedByRelease || !onControl()) views.focusActive(); };
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        keydown(ESC);
        eq([document.activeElement === terminalTab, views.parkedByRelease], [true, false], 'Esc gehalten: Fokus auf „Terminal“, Warten läuft (nicht geparkt)');
        blurWindow();
        eq([document.activeElement === terminalTab, inTerminal(), views.parkedByRelease, listening()], [true, false, true, 0],
           'Alt+Tab: Warten abgebrochen, Fokus bleibt auf dem Reiter, geparkt');
        focusByUser(terminalTab); // der Browser gibt dem Element beim Zurückkehren den Fokus wieder (focusin)
        eq(views.parkedByRelease, true, 'focusin auf „Terminal“ selbst hebt das Parken nicht auf');
        windowBack();
        eq([inTerminal(), views.parkedByRelease], [true, false], 'Fenster zurück: Fokus im Terminal');
        windowBack();
        eq(inTerminal(), true, 'noch einmal zurück: bleibt im Terminal');

        tabMain('p1').fire('click');
        keydown(ESC);
        blurWindow();
        const other = new FakeElement('button');
        focusByUser(other);
        eq(views.parkedByRelease, false, 'Nutzer legt den Fokus selbst woanders hin: nicht mehr geparkt');
        focusByUser(terminalTab);
        eq(views.parkedByRelease, false, 'und zurück auf „Terminal“: bleibt aufgehoben');
        windowBack();
        eq([document.activeElement === terminalTab, inTerminal()], [true, false], 'Fenster zurück: der Fokus des Nutzers bleibt auf dem Bedienelement (2a-F11)');

        views.showTerminal({ focus: 'tab' });
        windowBack();
        eq([document.activeElement === terminalTab, views.parkedByRelease], [true, false], 'Pfeiltasten/Tab auf „Terminal“ ohne Warten: bleibt dort');

        tabMain('p1').fire('click');
        keydown(ESC);
        blurWindow();
        views.activate('p1');
        eq([views.parkedByRelease, document.activeElement === one(article('p1'), 'preview__body')], [false, true], 'ein neuer Fokus der Leiste hebt das Parken auf');
        windowBack();
        eq(document.activeElement === one(article('p1'), 'preview__body'), true, 'Fokus bleibt in der Vorschau');

        keydown(ESC);
        keyup('Escape');
        eq([inTerminal(), views.parkedByRelease], [true, false], 'ohne Fensterwechsel: kein Parken');
        """);

    private const string Outside = """
        globalThis.window = { addEventListener() {} };
        globalThis.performance = { now: () => 0 };
        globalThis.setInterval = () => 1;
        globalThis.clearInterval = globalThis.clearTimeout = () => {};
        const focusActiveView = trigger => views.focusActive(focusAfter(trigger));
        const down = (key, f = {}) => ({ type: 'keydown', key, code: key, keyCode: 0, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false,
          repeat: false, isComposing: false, prevented: false, preventDefault() { this.prevented = true; }, stopPropagation() {}, ...f });
        const enterOn = node => { node.focus(); return node.fire('keydown', down('Enter')); };
        const clickOn = node => node.fire('click', { type: 'click', detail: 1 });
        const inTerminal = () => document.activeElement === textarea;
        const waiting = () => [document.activeElement === terminalTab, inTerminal()];
        const elsewhere = new FakeElement('button');
        // Ende-Anzeige (main.js: onRestart → … → focusActiveView(trigger))
        const exitEls = { panel: new FakeElement('div'), symbol: new FakeElement('span'), text: new FakeElement('span'),
          restart: new FakeElement('button'), close: new FakeElement('button') };
        exitEls.panel.hidden = true;
        const exitPanel = createExitPanel(exitEls, { onRestart: t => focusActiveView(t), onClose: () => {} });
        // Hinweisleiste
        const banners = new FakeElement('div');
        const bannerBar = createBannerBar(banners, document, { onClosed: focusActiveView });
        // Schublade (main.js: onClose → Kachel bzw. Reiter „Agenten“, hier vereinfacht focusActiveView(trigger); #sidebar keydown → detail.escape)
        const drawer = new FakeElement('section');
        const detail = createAgentDetail(drawer, { send: () => {}, layout: 'drawer', onClose: t => focusActiveView(t) });
        // Suchleiste des Terminals
        const searchEls = { bar: new FakeElement('div'), input: new FakeElement('input'), count: new FakeElement('span'),
          previous: new FakeElement('button'), next: new FakeElement('button'), close: new FakeElement('button') };
        searchEls.bar.hidden = true;
        const searchBar = createSearchBar(searchEls, { next() {}, previous() {}, clear() {}, close() {}, onResults() {} },
          { onClosed: t => focusActiveView(t) });
        // Seitenleiste (main.js: onClosed → Schublade zu ohne Fokus, dann focusActiveView(trigger))
        const sideEls = { workspace: new FakeElement('div'), sidebar: new FakeElement('aside'), handle: new FakeElement('div'),
          guide: new FakeElement('div'), tab: new FakeElement('span'), waiting: new FakeElement('span'),
          closeButton: new FakeElement('button'), toggleButton: new FakeElement('button'), panel: new FakeElement('div'),
          filesTab: new FakeElement('button'), filesPanel: new FakeElement('div'),
          messagesTab: new FakeElement('button'), messagesPanel: new FakeElement('div'),
          artifactsTab: new FakeElement('button'), artifactsPanel: new FakeElement('div') };
        sideEls.sidebar.append(sideEls.closeButton, sideEls.panel, sideEls.filesPanel, sideEls.messagesPanel);
        for (const e of [sideEls.toggleButton, sideEls.tab, sideEls.filesTab, sideEls.messagesTab, sideEls.artifactsTab, sideEls.closeButton]) e.querySelector = () => null; // Symbolplätze und Zahlen der Reiter (UX Teil 2, Task 4) fehlen im Schein-DOM
        sideEls.workspace.clientWidth = 1920;
        sideEls.workspace.getBoundingClientRect = () => ({ left: 0, right: 1920, top: 0, height: 900 });
        const sidebar = createSidebar(sideEls, { onClosed: t => focusActiveView(t) });

        """;

    private static void CheckOutside(string body) =>
        JsModule.Load("view-tabs.js", "preview-pane.js", "view-tabs-policy.js", "file-kinds.js", "cockpit-keys.js",
            "exit-panel.js", "banner-bar.js", "agent-detail.js", "search-bar.js", "sidebar.js").Check(FakeDom + Outside + body);

    [Fact]
    public void Taste_außerhalb_legt_den_Fokus_erst_nach_dem_Loslassen_ins_Terminal() => CheckOutside("""
        detail.open('x');
        one(drawer, 'detail__list').focus();
        const esc = drawer.fire('keydown', down('Escape'));
        eq([esc.prevented, drawer.hidden, ...waiting()], [true, true, true, false], 'Esc in der Schublade: zu, Fokus auf „Terminal“, nicht im Terminal');
        keyup('Escape');
        eq([inTerminal(), listening()], [true, 0], 'Esc los: Fokus im Terminal');

        detail.open('x');
        enterOn(one(drawer, 'detail__list'));
        eq([drawer.hidden, ...waiting()], [true, true, false], 'Eingabe auf „Liste“ der Schublade');
        keyup('Enter');
        eq(inTerminal(), true, 'Eingabe los: Fokus im Terminal');

        detail.open('x');
        sideEls.panel.focus();
        eq(detail.escape(down('Escape')), true, 'Esc aus der Seitenleiste (detail.escape)');
        eq(waiting(), [true, false], 'Fokus auf „Terminal“');
        keyup('Escape');
        eq(inTerminal(), true, 'Esc los: Fokus im Terminal');

        exitPanel.show(1);
        const restart = enterOn(exitEls.restart);
        eq([restart.prevented, exitEls.panel.hidden, ...waiting()], [true, true, true, false], 'Eingabe auf „Neu starten“: kein Klick des Browsers, Fokus auf „Terminal“');
        keyup('Enter');
        eq(inTerminal(), true, 'Eingabe los: Fokus im Terminal');

        bannerBar.show('info', 'Hinweis');
        enterOn(one(banners, 'banner__close'));
        eq([byClass(banners, 'banner').length, ...waiting()], [0, true, false], 'Eingabe auf ✕ eines Hinweises');
        keyup('Enter');
        eq(inTerminal(), true, 'Eingabe los: Fokus im Terminal');

        sideEls.toggleButton.fire('click');
        enterOn(sideEls.closeButton);
        eq([sideEls.sidebar.hidden, ...waiting()], [true, true, false], 'Eingabe auf „Einklappen“');
        keyup('Enter');
        eq(inTerminal(), true, 'Eingabe los: Fokus im Terminal');

        searchBar.open();
        searchEls.input.fire('keydown', down('Escape'));
        eq([searchEls.bar.hidden, ...waiting()], [true, true, false], 'Esc in der Suchleiste');
        keyup('Escape');
        eq(inTerminal(), true, 'Esc los: Fokus im Terminal');
        searchBar.open();
        enterOn(searchEls.close);
        eq([searchEls.bar.hidden, ...waiting()], [true, true, false], 'Eingabe auf ✕ der Suchleiste');
        keyup('Enter');
        eq([inTerminal(), listening()], [true, 0], 'Eingabe los: Fokus im Terminal, kein Empfänger mehr');

        bannerBar.show('info', 'Hinweis 2');
        elsewhere.focus();
        clickOn(one(banners, 'banner__close'));
        eq([inTerminal(), listening()], [true, 0], 'Mausklick auf ✕: sofort im Terminal, kein Warten');
        exitPanel.show(1);
        elsewhere.focus();
        clickOn(exitEls.restart);
        eq([inTerminal(), listening()], [true, 0], 'Mausklick auf „Neu starten“: sofort');

        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        detail.open('x');
        one(drawer, 'detail__list').focus();
        drawer.fire('keydown', down('Escape'));
        eq([document.activeElement === one(article('p1'), 'preview__body'), listening()], [true, 0], 'Vorschau aktiv: Fokus sofort in die Vorschau, kein Warten');
        """);

    // Der aktive Reiter rückt nur waagerecht in den Blick (scrollLeft der Leiste; scrollIntoView
    // rollte sie auch senkrecht um den überstehenden Pixel). „Terminal“ steht angeheftet – die anderen Reiter rücken neben ihn, für „Terminal“ selbst rollt nichts.
    [Fact]
    public void Aktiver_Reiter_rückt_nur_waagerecht_in_den_Blick() => Check("""
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\c.md', kind: 'doc', view: 'preview' });
        bar.clientWidth = 300;
        terminalTab.offsetWidth = 90;
        [['p1', 100], ['p2', 252], ['p3', 404]].forEach(([id, left]) => { tabRoot(id).offsetLeft = left; tabRoot(id).offsetWidth = 150; });
        views.activate('p3');
        eq(bar.scrollLeft, 404 + 150 - 300, 'rechts verdeckt: so weit, dass er rechts ganz zu sehen ist');
        views.activate('p3');
        eq(bar.scrollLeft, 254, 'ganz zu sehen: nichts gerollt');
        views.activate('p2');
        eq(bar.scrollLeft, 252 - 90, 'links unter „Terminal“: neben den angehefteten Reiter');
        views.activate('p1');
        eq(bar.scrollLeft, 100 - 90, 'erster Reiter');
        views.showTerminal();
        eq(bar.scrollLeft, 10, '„Terminal“ ist angeheftet: kein Rollen');
        eq([scrolled.length, bar.scrollTop], [0, 0], 'kein scrollIntoView, die Leiste rollt nie senkrecht');
        """);

    // Die Nutzungsbalken (div.usage-bars) sind das letzte Kind der
    // Leiste. Das Schein-DOM bekommt querySelector für sie (ohne ihn ist der Anker null und der Zweig bliebe ungeprüft).
    private const string WithUsage = """
        const usage = new FakeElement('div');
        usage.className = 'usage-bars';
        const usageButton = new FakeElement('button');
        usageButton.closest = sel => (sel.split(',').map(s => s.trim()).includes('.usage-bars') ? usage : null);
        usage.append(usageButton);
        bar.append(usage);
        bar.querySelector = sel => (sel === '.usage-bars' ? usage : null);
        """;

    [Fact]
    public void Neue_Reiter_stehen_vor_den_Nutzungsbalken() => Check(WithUsage + """
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        eq(bar.childNodes.map(n => n.className.split(' ')[0] + (n.dataset.tab ? ':' + n.dataset.tab : '')),
           ['view-tab', 'view-tabs__arrow', 'view-tab', 'view-tab:p1', 'view-tab:p2', 'view-tabs__arrow', 'usage-bars'],
           'Terminal, Pfeil links, Nutzung, Dateien davor dem Pfeil rechts, Balken bleiben das letzte Kind');
        views.close('p1');
        views.open({ path: 'C:\\p\\c.md', kind: 'doc', view: 'preview' });
        eq(bar.childNodes[bar.childNodes.length - 1] === usage, true, 'auch nach Schließen und neuem Reiter');
        """);

    [Fact]
    public void Aktiver_Reiter_rückt_neben_die_Nutzungsbalken() => Check(WithUsage + """
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        bar.clientWidth = 400;
        terminalTab.offsetWidth = 90;
        usage.offsetWidth = 120;
        [['p1', 100], ['p2', 252]].forEach(([id, left]) => { tabRoot(id).offsetLeft = left; tabRoot(id).offsetWidth = 150; });
        views.activate('p2');
        // sichtbar sind 400 − 120 = 280 px: rechter Rand 402 → scrollLeft 402 − 280
        eq(bar.scrollLeft, 402 - 280, 'rechts nur bis vor die Balken');
        """);

    [Fact]
    public void Pfeiltasten_in_den_Nutzungsbalken_wechseln_keinen_Reiter_und_Mausdruck_nimmt_keinen_Fokus() => Check(WithUsage + """
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.showTerminal();
        usageButton.focus();
        const key = (key, target) => bar.fire('keydown', { key, target, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false, isComposing: false });
        const fromBars = key('ArrowRight', usageButton);
        eq([fromBars.prevented, views.activeId, document.activeElement === usageButton], [false, 'terminal', true], 'Pfeil im Balkenknopf');
        eq([key('End', usageButton).prevented, views.activeId], [false, 'terminal'], 'Ende im Balkenknopf');
        eq([key('ArrowRight', terminalTab).prevented, views.activeId], [true, 'p1'], 'auf einem Reiter wirkt der Pfeil weiter');
        eq(bar.fire('mousedown', { target: usage, button: 0 }).prevented, true, 'Druck auf die Balkenfläche: Fokus bleibt');
        eq(bar.fire('mousedown', { target: usageButton, button: 0 }).prevented, false, 'Knöpfe behandelt der Wächter selbst');
        """);

    // Erst wenn preview-windows den Reiter nennt, verschwindet er aus der
    // Leiste – ohne preview-close (der Host übergibt den Eintrag dem Fenster) und ohne Fokus ins Terminal (der Fokus
    // gehört dem neuen Fenster). Die Leiste zeigt den Nachbarn wie beim Schließen.
    [Fact]
    public void Abdocken_nimmt_den_Reiter_aus_der_Leiste_ohne_preview_close() => Check("""
        const inTerminal = () => document.activeElement === textarea;
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        eq([views.activeId, term.inert, focusIn(article('p1'))], ['p1', true, true], 'p1 aktiv, Fokus in der Vorschau');
        paneCalls.length = 0; sent.length = 0; activated.length = 0; terminalFocuses = 0;
        views.syncDetached([{ tab: 'p1', path: 'C:\\p\\a.md' }]);
        eq([fileTabs().length, article('p1') ?? null], [0, null], 'kein Knopf p1 in der Leiste, Reiter der Vorschau weg');
        eq(paneCalls, [['releaseTab', 'p1']], 'releaseTab einmal, kein closeTab');
        eq(sent, [], 'kein preview-close');
        eq([terminalFocuses, inTerminal(), views.activeId, layer.hidden, term.inert, views.previewActive], [0, false, 'terminal', true, false, false],
           'Terminal aktiv mit Fokus none: nichts zieht den Fokus ins Terminal, Ebene verborgen, Terminal nicht mehr inert');
        eq([terminalTab.getAttribute('aria-selected'), terminalTab.getAttribute('tabindex'), activated], ['true', '0', ['terminal']], 'Reiter „Terminal“ gewählt, onActivated');
        eq([tabs.isDetached('p1'), tabs.count, tabs.list], [true, 1, []], 'im Modell abgedockt');
        views.syncDetached([{ tab: 'p1', path: 'C:\\p\\a.md' }]);
        eq([paneCalls.length, sent.length, activated.length, fileTabs().length, tabs.count], [1, 0, 1, 0, 1], 'derselbe Abgleich noch einmal: nichts');

        // Mit Nachbarn: der aktive geht, der rechte Nachbar wird aktiv (Fokus bleibt, wo er war).
        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\c.md', kind: 'doc', view: 'preview' });
        views.activate('p2');
        paneCalls.length = 0; terminalFocuses = 0;
        views.syncDetached([{ tab: 'p1', path: 'C:\\p\\a.md' }, { tab: 'p2', path: 'C:\\p\\b.md' }]);
        eq([fileTabs().map(t => t.dataset.tab), views.activeId, article('p3').hidden, layer.hidden, term.inert], [['p3'], 'p3', false, false, true],
           'rechter Nachbar aktiv und sichtbar, Terminal bleibt inert');
        eq([tabMain('p3').getAttribute('aria-selected'), tabMain('p3').getAttribute('tabindex')], ['true', '0'], 'rollender tabindex');
        eq([paneCalls, terminalFocuses, focusIn(layer), inTerminal()], [[['releaseTab', 'p2']], 0, false, false], 'Fokus none: nicht in die Vorschau, nicht ins Terminal');
        eq(views.open({ path: 'C:\\p\\d.md', kind: 'doc', view: 'preview' }), null, 'zwei abgedockt und einer angedockt: Höchstzahl 3');
        eq([limits, fileTabs().length], [1, 1], 'Hinweis, nichts still geschlossen');
        views.closeActive();
        eq([views.activeId, inTerminal(), sent.filter(s => s[0] === 'preview-close')], ['terminal', true, [['preview-close', { tab: 'p3' }]]],
           'Strg+W auf dem letzten angedockten: Terminal (die abgedockten zählen nicht als Nachbarn)');
        """);

    // main.js (openPath) fragt nach open, ob die Datei abgedockt ist; dann schließt die git-Liste nicht
    // (Fokus bliebe sonst über focusActiveView kurz im Terminal: ESC [ I, ESC [ O an Claude).
    [Fact]
    public void isDetached_sagt_ob_die_Datei_in_einem_Vorschaufenster_steht() => Check("""
        const a = views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        eq(views.isDetached(a), false, 'Reiter der Leiste');
        views.syncDetached([{ tab: a, path: 'C:\\p\\a.md' }]);
        eq([views.isDetached(a), views.isDetached('p9'), views.isDetached(null)], [true, false, false], 'abgedockt, unbekannt, ohne Kennung');
        """);

    // Eine abgedockte Datei erneut öffnen → onDetachedOpen (main.js: preview-reveal an den Host), kein zweiter Reiter.
    [Fact]
    public void Öffnen_einer_abgedockten_Datei_ruft_onDetachedOpen() => Check("""
        const inTerminal = () => document.activeElement === textarea;
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.showTerminal();
        views.syncDetached([{ tab: 'p1', path: 'C:\\p\\a.md' }]);
        paneCalls.length = 0; sent.length = 0; activated.length = 0;
        const request = { path: 'c:/P/A.md', kind: 'doc', view: 'preview', line: 3, query: 'x' };
        eq(views.open(request), 'p1', 'Rückgabe: Kennung des abgedockten Reiters');
        eq(detachedOpens, [['p1', request]], 'onDetachedOpen einmal mit der Anfrage');
        eq([activated, paneCalls, sent, fileTabs().length, views.activeId, inTerminal()], [[], [], [], 0, 'terminal', true],
           'kein Aktivieren, kein pane.reveal, nichts an den Host, Fokus bleibt');
        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:/P/B.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\c.md', kind: 'doc', view: 'preview' });
        eq(views.open({ path: 'C:\\p\\d.md', kind: 'doc', view: 'preview' }), null, 'Höchstzahl: abgelehnt');
        """);

    // preview-docked bringt den Reiter rechts hinter die angedockten zurück, aktiv, mit Fokus in der Vorschau.
    [Fact]
    public void Andocken_bringt_den_Reiter_aktiv_zurück() => Check("""
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        views.syncDetached([{ tab: 'p1', path: 'C:\\p\\a.md' }]);
        views.showTerminal();
        paneCalls.length = 0; sent.length = 0; activated.length = 0;
        const request = { path: 'C:\\p\\a.md', kind: 'doc', view: 'preview', diffSource: 'session', pos: { kind: 'top', top: 40, left: 0 }, anchor: null, query: null };
        eq(views.attach('p1', request), true, 'angedockt');
        eq(fileTabs().map(t => t.dataset.tab), ['p2', 'p1'], 'rechts hinter den angedockten (Q8)');
        eq(paneCalls, [['openTab', 'p1', request], ['focus']], 'pane.openTab mit der Anfrage, dann Fokus in die Vorschau');
        eq(sent, [['preview-open', { tab: 'p1', path: 'C:\\p\\a.md' }]], 'Inhalt neu angefordert');
        eq([views.activeId, tabMain('p1').getAttribute('aria-selected'), focusIn(article('p1')), term.inert, layer.hidden, tabs.isDetached('p1'), activated],
           ['p1', 'true', true, true, false, false, ['p1']], 'aktiv, Fokus in der Vorschau, Terminal inert');
        eq([one(tabRoot('p1'), 'view-tab__label').textContent, tabMain('p1').getAttribute('title')], ['a.md', 'C:\\p\\a.md'], 'Beschriftung');
        eq(views.attach('p1', request), false, 'schon angedockt: nichts');
        eq([paneCalls.length, fileTabs().length], [2, 2], 'unverändert');

        // Unbekannte Kennung (preview-windows nannte sie schon nicht mehr): erst übernommen, dann angedockt.
        const other = { ...request, path: 'C:\\p\\e.md' };
        eq(views.attach('p5', other), true, 'unbekannt: übernommen und angedockt');
        eq([fileTabs().map(t => t.dataset.tab), views.activeId, tabs.isDetached('p5'), tabs.count], [['p2', 'p1', 'p5'], 'p5', false, 3], 'rechts, aktiv');
        eq([views.attach('p7', { ...request, path: 'c:/P/B.md' }), views.attach('terminal', request), views.attach('p8', null)], [false, false, false],
           'Pfad schon in einem Reiter, Terminal, ohne Anfrage: nichts');
        eq([fileTabs().length, views.activeId, tabs.count], [3, 'p5', 3], 'unverändert');
        """);

    // Nach dem Neuladen übernimmt die Seite die abgedockten aus preview-windows und zählt über ihnen
    // weiter; ein nicht mehr genannter verschwindet aus dem Modell, die Datei bekommt dann wieder einen Reiter.
    [Fact]
    public void Abgleich_nach_dem_Neuladen() => Check("""
        views.syncDetached([{ tab: 'p4', path: 'C:\\p\\a.md' }]);
        eq([tabs.isDetached('p4'), fileTabs().length, views.activeId, paneCalls, sent], [true, 0, 'terminal', [], []], 'übernommen, ohne Reiter in der Leiste');
        eq(views.open({ path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' }), 'p5', 'zählt über der übernommenen Kennung weiter');
        views.syncDetached([]);
        eq([tabs.isDetached('p4'), tabs.pathOf('p4'), tabs.count, fileTabs().length, views.activeId], [false, null, 1, 1, 'p5'], 'nicht mehr genannt: aus dem Modell, die Leiste bleibt');
        eq([views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' }), detachedOpens], ['p6', []], 'die Datei bekommt wieder einen Reiter');
        views.syncDetached(null);
        views.syncDetached([null, 'p1', { tab: 5, path: 'C:\\x' }, { tab: 'p9' }, { tab: 'p9', path: '' }, { tab: 'terminal', path: 'C:\\x' }]);
        eq([tabs.count, tabs.detachedList, fileTabs().length, views.activeId], [2, [], 2, 'p6'], 'ungültige Einträge: nichts');
        // Ruling V27: Widersprüchliche Daten des Hosts (Pfad schon in einem Reiter, Kennung ohne Pfad) übernimmt die Seite
        // nicht – jede gültige p‹n› hebt den Zähler trotzdem, damit nie eine Kennung doppelt vergeben wird.
        views.syncDetached([{ tab: 'p30', path: 'c:/P/B.md' }, { tab: 'p40', path: '' }, { tab: 'P50', path: '' }]);
        eq([tabs.count, tabs.detachedList, fileTabs().length], [2, [], 2], 'nicht übernommen');
        eq(views.open({ path: 'C:\\p\\c.md', kind: 'doc', view: 'preview' }), 'p41', 'Zähler über p30 und p40, nicht über P50');
        """);

    // Der feste Reiter „Nutzung“ hinter „Terminal“.
    [Fact]
    public void Nutzung_öffnen_macht_Terminal_inert_und_zählt_nicht_zu_den_12() => Check("""
        eq([usageRoot.hidden, usageLayer.hidden, views.usageOpen], [true, true, false], 'zu Beginn verborgen');
        eq(views.openUsage('context'), true, 'öffnet');
        eq([usageRoot.hidden, usageLayer.hidden, layer.hidden, views.previewActive, views.activeId, term.inert], [false, false, true, true, 'usage', true],
           'Nutzung sichtbar, Ebene der Vorschau zu, Terminal inert');
        eq([usageTab.getAttribute('aria-selected'), usageTab.getAttribute('tabindex'), usageRoot.classList.contains('view-tab--active')],
           ['true', '0', true], 'Reiter gewählt, rollender tabindex');
        eq([terminalTab.getAttribute('aria-selected'), terminalTab.classList.contains('view-tab--active')], ['false', false], '„Terminal“ abgewählt');
        eq(focusIn(usageLayer), true, 'Fokus in der Nutzung, nicht im Terminal');
        eq(usageEvents, [['open', 'context', true]], 'onUsageOpen meldet Abschnitt und „neu“');
        // Die Höchstzahl der Dateien (hier 3) bleibt unberührt: Nutzung zählt nicht mit.
        for (const n of ['a', 'b', 'c']) views.open({ path: 'C:\\p\\' + n + '.md', kind: 'doc', view: 'preview' });
        eq([fileTabs().length, views.open({ path: 'C:\\p\\d.md', kind: 'doc', view: 'preview' }), limits], [3, null, 1], 'drei Dateien trotz offener Nutzung, die vierte abgelehnt');
        eq([usageLayer.hidden, layer.hidden, views.activeId], [true, false, 'p3'], 'eine Datei verdrängt die Nutzung aus der Ansicht (die Ebene geht zu)');
        eq(views.usageOpen, true, 'der Reiter bleibt offen');
        views.activate('usage');
        eq([usageLayer.hidden, layer.hidden, term.inert], [false, true, true], 'zurück zur Nutzung: nie beide Ebenen zugleich');
        views.showTerminal();
        eq([usageLayer.hidden, layer.hidden, term.inert, document.activeElement === textarea], [true, true, false, true], 'Terminal: beide Ebenen zu, Fokus ins Terminal');
        eq(usageEvents.filter(e => e[0] === 'close').length, 0, 'ein Wechsel schließt nicht (kein usage-close)');
        """);

    [Fact]
    public void Nutzung_ist_nur_einmal_da() => Check("""
        views.openUsage('top');
        views.showTerminal();
        views.openUsage('context');
        eq(byClass(bar, 'view-tab--usage').length, 1, 'ein Reiter');
        eq(usageEvents, [['open', 'top', true], ['open', 'context', false]], 'usage-open nur einmal je Öffnen (zweites Mal created false)');
        eq([views.activeId, usageLayer.hidden], ['usage', false], 'der zweite Aufruf wechselt nur dorthin');
        eq(views.usageOpen, true, 'offen');
        """);

    [Fact]
    public void Nutzung_schliessen_mit_Kreuz_Mittelklick_und_StrgW_sendet_usage_close() => Check(Keys + """
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.openUsage('top');
        usageClose.fire('click');
        eq([usageRoot.hidden, usageLayer.hidden, views.usageOpen, views.activeId, usageEvents.filter(e => e[0] === 'close').length],
           [true, true, false, 'p1', 1], '✕: zu, Nachbar (rechts) aktiv, usage-close');
        eq(focusIn(article('p1')), true, 'Fokus in der Vorschau des Nachbarn');

        views.openUsage('top');
        usageRoot.fire('mousedown', { button: 1 });
        const middle = usageRoot.fire('auxclick', { button: 1 });
        eq([middle.prevented, views.usageOpen, usageEvents.filter(e => e[0] === 'close').length], [true, false, 2], 'Mittelklick schließt');

        views.showTerminal();
        views.openUsage('top');
        eq(keydown(CTRL_W), 'tab-close', 'Strg+W im Reiter „Nutzung“');
        eq([views.usageOpen, usageRoot.hidden, usageLayer.hidden, views.activeId, usageEvents.filter(e => e[0] === 'close').length],
           [false, true, true, 'p1', 3], 'Strg+W schließt ihn und sendet usage-close');
        // Mit der Nutzung als einzigem Reiter geht es nach Terminal; der Fokus wartet auf das Loslassen.
        views.closeActive();
        views.openUsage('top');
        keydown(CTRL_W);
        eq([views.activeId, document.activeElement === terminalTab, inTerminal()], ['terminal', true, false], 'Strg+W: Terminal, Fokus erst auf dem Reiter');
        keyup('KeyW', { ctrlKey: true });
        keyup('ControlLeft');
        eq(inTerminal(), true, 'Tasten los: Fokus im Terminal');
        eq(usageEvents.filter(e => e[0] === 'close').length, usageEvents.filter(e => e[0] === 'open' && e[2] === true).length, 'jedes Öffnen hat sein usage-close');
        """);

    [Fact]
    public void Esc_wechselt_zum_Terminal_und_laesst_die_Nutzung_offen() => Check(Keys + """
        views.openUsage('top');
        eq(keydown(ESC), 'preview-escape', 'Esc');
        eq([views.activeId, views.usageOpen, document.activeElement === terminalTab, usageEvents.filter(e => e[0] === 'close').length], ['terminal', true, true, 0],
           'wie bei Vorschauen: Terminal aktiv, Reiter bleibt (kein usage-close)');
        keyup('Escape');
        eq(inTerminal(), true, 'Esc los: Fokus im Terminal');
        """);

    [Fact]
    public void StrgTab_geht_über_Nutzung() => Check(Keys + """
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.openUsage('top');
        views.showTerminal({ focus: 'tab' });
        const order = [];
        for (let i = 0; i < 3; i++) { keydown(CTRL_TAB); order.push(views.activeId); }
        eq(order, ['usage', 'p1', 'terminal'], 'Terminal → Nutzung → Datei → Terminal');
        keyup('Tab', { ctrlKey: true });
        keyup('ControlLeft');
        views.activate('usage');
        eq(keydown({ ...CTRL_TAB, shiftKey: true }), 'tab-prev', 'Strg+Umschalt+Tab aus der Nutzung (Fokus in der Nutzung zählt als Vorschau)');
        eq(views.activeId, 'terminal', 'zurück zu „Terminal“');
        // Pos1 und Ende in der Leiste kennen die Nutzung.
        const press = key => bar.fire('keydown', { key, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false, isComposing: false, target: usageTab });
        press('End');
        eq(views.activeId, 'p1', 'Ende: letzter Reiter');
        press('ArrowLeft');
        eq([views.activeId, document.activeElement === usageTab], ['usage', true], 'Pfeil links: die Nutzung, Fokus auf dem Reiter');
        """);

    [Fact]
    public void Datei_Reiter_ohne_Nachbarn_faellt_auf_Nutzung_zurueck() => Check("""
        views.openUsage('top');
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.closeActive();
        eq([views.activeId, usageLayer.hidden, views.usageOpen], ['usage', false, true], 'der linke Nachbar ist die Nutzung');
        """);

    // Die Seite führt „abgedockt“ wie die Vorschau-Reiter.
    [Fact]
    public void Abdocken_schliesst_den_Reiter_ohne_usage_close() => Check("""
        views.openUsage('context');
        usageEvents.length = 0;
        const focuses = terminalFocuses;
        views.usageDockedOut();
        eq([usageRoot.hidden, usageLayer.hidden, views.usageOpen, views.usageDetached, views.activeId, term.inert],
           [true, true, false, true, 'terminal', false], 'Reiter zu, „abgedockt“ gilt, Terminal aktiv');
        eq(usageEvents, [['reset']], 'die Ansicht wird geleert, aber kein usage-close');
        eq(terminalFocuses, focuses, 'der Fokus gehört dem neuen Fenster: nie ins Terminal');
        // Ein zweites usage-docked-out (etwa nach dem Handschlag) ändert nichts mehr.
        views.usageDockedOut();
        eq([usageEvents, views.usageDetached], [[['reset']], true], 'zweimal: nichts Neues');
        """);

    [Fact]
    public void Abdocken_mit_anderem_aktiven_Reiter_laesst_ihn_aktiv() => Check("""
        views.openUsage('top');
        views.open({ path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        views.usageDockedOut();
        eq([views.activeId, views.usageOpen, usageRoot.hidden, usageEvents.filter(e => e[0] === 'close').length], ['p1', false, true, 0], 'die Datei bleibt aktiv');
        """);

    [Fact]
    public void Abdocken_ohne_offenen_Reiter_merkt_es_nur() => Check("""
        views.usageDockedOut();
        eq([views.usageDetached, views.usageOpen, usageEvents, views.activeId], [true, false, [], 'terminal'], 'nur der Merker (Handschlag der Hauptseite)');
        """);

    [Fact]
    public void Klick_bei_abgedocktem_Reiter_schickt_usage_undock_und_oeffnet_nichts() => Check("""
        views.usageDockedOut();
        eq(views.openUsage('context'), true, 'Aufruf gilt als behandelt');
        eq(usageEvents, [['undock', 'context']], 'usage-undock mit dem Abschnitt, kein usage-open');
        eq([usageRoot.hidden, usageLayer.hidden, views.usageOpen, views.activeId], [true, true, false, 'terminal'],
           'kein Reiter, kein Aufblitzen, die Schublade bleibt');
        views.openUsage('top');
        eq(usageEvents, [['undock', 'context'], ['undock', 'top']], 'jeder Klick holt das Fenster nach vorn');
        """);

    [Fact]
    public void Fenster_zu_setzt_abgedockt_zurueck_und_oeffnet_den_Reiter_nicht() => Check("""
        views.openUsage('top');
        views.usageDockedOut();
        usageEvents.length = 0;
        views.usageWindowClosed();
        eq([views.usageDetached, views.usageOpen, usageRoot.hidden, usageEvents], [false, false, true, []], 'zu bleibt zu');
        views.openUsage('context');
        eq([views.usageOpen, usageRoot.hidden, views.activeId, usageEvents], [true, false, 'usage', [['open', 'context', true]]],
           'der nächste Klick öffnet den Reiter wieder (usage-open)');
        """);

    [Fact]
    public void Angedockt_oeffnet_den_Reiter_beim_Abschnitt() => Check("""
        views.openUsage('top');
        views.usageDockedOut();
        usageEvents.length = 0;
        views.usageDockedIn('context');
        eq([views.usageDetached, views.usageOpen, views.activeId, usageRoot.hidden, usageLayer.hidden],
           [false, true, 'usage', false, false], 'Reiter offen und aktiv');
        eq(usageEvents, [['open', 'context', true]], 'ein usage-open (der Host übernimmt das Lesen ohne Pause und schickt den Bericht)');
        eq(focusIn(usageLayer), true, 'Fokus in der Nutzung');
        views.usageDockedIn('top');
        eq(usageEvents.filter(e => e[0] === 'open' && e[2] === true).length, 1, 'ein zweites usage-docked-in öffnet keinen zweiten Reiter');
        """);

    [Fact]
    public void Abgedockt_oeffnet_nichts_einen_zweiten_Reiter() => Check("""
        views.usageDockedOut();
        for (const section of ['top', 'context', 'top']) views.openUsage(section);
        views.usageDockedOut();
        eq([views.usageOpen, views.activeId, usageRoot.hidden, byClass(bar, 'view-tab--usage').length, usageEvents.filter(e => e[0] === 'open').length],
           [false, 'terminal', true, 1, 0], 'nie ein Reiter, nie usage-open');
        eq(usageEvents.map(e => e[0]), ['undock', 'undock', 'undock'], 'nur usage-undock');
        """);

    // Der geschlossene Reiter „Nutzung“ ist nicht mehr gewählt.
    [Fact]
    public void Geschlossener_Nutzungs_Reiter_ist_nicht_mehr_gewaehlt() => Check("""
        const state = () => [usageTab.getAttribute('aria-selected'), usageTab.getAttribute('tabindex'), usageRoot.classList.contains('view-tab--active')];
        views.openUsage('top');
        eq(state(), ['true', '0', true], 'offen und aktiv');
        usageClose.fire('click');
        eq(state(), ['false', '-1', false], '✕: zurückgesetzt');
        views.openUsage('top');
        views.usageDockedOut();
        eq(state(), ['false', '-1', false], 'Abdocken: zurückgesetzt');
        views.usageWindowClosed();
        views.openUsage('top');
        views.open({ path: 'C:\p\a.md', kind: 'doc', view: 'preview' });
        views.activate('usage');
        views.closeActive();
        eq(state(), ['false', '-1', false], 'Strg+W: zurückgesetzt');
        """);

    /// <summary>Schließen-Knopf und Abzeichen der Reiterleiste in Englisch.</summary>
    [Fact]
    public void Reiter_englisch() => JsModule.LoadWithQuery("?lang=en", "view-tabs.js", "preview-pane.js", "view-tabs-policy.js", "file-kinds.js", "cockpit-keys.js", "icons.js")
        .Check(FakeDom + """
        views.open({ path: 'C:\\p\\docs\\plan.md', kind: 'doc', view: 'preview' });
        const close = one(tabRoot('p1'), 'view-tab__close');
        eq([close.getAttribute('title'), close.getAttribute('aria-label')], ['Close (Ctrl+W)', 'Close plan.md'], 'Schließen-Knopf');
        views.setBadge('waiting');
        eq(badgeText.textContent, ' – Claude is waiting for permission or an answer', 'Abzeichen wartend');
        views.setBadge('done');
        eq(badgeText.textContent, ' – Claude is done', 'Abzeichen fertig');
        """);
}
