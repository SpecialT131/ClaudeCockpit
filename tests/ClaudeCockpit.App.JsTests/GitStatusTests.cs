// GitStatusTests.cs – Tests für git-status.js mit Schein-DOM
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class GitStatusTests
{
    private const string FakeDom = """
        const sibling = node => {
          const parent = node.parentNode;
          return parent ? parent.childNodes[parent.childNodes.indexOf(node) + 1] ?? null : null;
        };
        const docListeners = {};
        const fireDoc = (type, target) => {
          const e = { type, target };
          for (const fn of docListeners[type] ?? []) fn(e);
        };
        class FakeText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
          get nextSibling() { return sibling(this); }
          contains(other) { return other === this; }
        }
        let moves = 0;
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = ''; this.title = '';
            this.disabled = false; this.style = {}; this.clientHeight = 0; this.offsetWidth = 300;
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          get isConnected() { for (let n = this; n; n = n.parentNode) if (n === document.body) return true; return false; }
          insertBefore(node, ref) {
            if (node.parentNode) {
              if (node.contains(document.activeElement)) document.activeElement = document.body;
              node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1);
              moves++;
            }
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
            const e = Object.assign({ type, target: this, prevented: false, stopped: false, ctrlKey: false, altKey: false,
              shiftKey: false, metaKey: false, isComposing: false, repeat: false,
              preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          // Nur einfache Klassen-Selektoren (".name"), wie sie git-status.js im Knopf nutzt (Task 6b).
          querySelector(selector) {
            const cls = selector.slice(1);
            const find = node => { for (const c of node.childNodes) if (c.nodeType === 1) { if (c.className.split(' ').includes(cls)) return c; const r = find(c); if (r) return r; } return null; };
            return find(this);
          }
          getClientRects() {
            if (!this.isConnected) return [];
            for (let n = this; n; n = n.parentNode) if (n.hidden) return [];
            return [{}];
          }
          getBoundingClientRect() { return { left: 120, right: 260, top: 700, bottom: 722 }; }
          // Wie im Browser: focusin steigt vom Element über die Vorfahren bis zum Dokument auf.
          focus() {
            if (this.getClientRects().length === 0) return;
            document.activeElement = this;
            for (let n = this; n; n = n.parentNode) for (const fn of n.listeners.focusin ?? []) fn({ type: 'focusin', target: this });
            fireDoc('focusin', this);
          }
        }
        globalThis.document = {
          body: new FakeElement('body'),
          documentElement: { clientWidth: 1000 },
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createElementNS: (ns, tag) => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
          addEventListener: (type, fn) => { (docListeners[type] ??= []).push(fn); },
          removeEventListener: (type, fn) => { docListeners[type] = (docListeners[type] ?? []).filter(f => f !== fn); },
        };
        const winListeners = {};
        const win = { addEventListener: (type, fn) => { (winListeners[type] ??= []).push(fn); } };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];
        const buttonsIn = root => walk(root, n => n.tagName === 'BUTTON');
        const button = (root, text) => buttonsIn(root).find(b => b.textContent === text);

        // Seite: Terminal (vorher fokussiert), ein anderer Knopf, Statusleiste mit #status-git, dahinter #git-panel.
        const terminal = document.createElement('textarea');
        const other = document.createElement('button');
        const statusButton = document.createElement('button');
        const symbolEl = document.createElement('span'); symbolEl.className = 'status-symbol';
        const valueEl = document.createElement('span'); valueEl.className = 'status-value';
        const countEl = document.createElement('span'); countEl.className = 'wb-count'; countEl.hidden = true;
        const arrowsEl = document.createElement('span'); arrowsEl.className = 'status-git-arrows'; arrowsEl.hidden = true;
        statusButton.append(symbolEl, valueEl, countEl, arrowsEl);
        statusButton.hidden = true;
        const panel = document.createElement('div');
        panel.hidden = true;
        document.body.append(terminal, other, statusButton, panel);
        document.activeElement = terminal;
        const sent = [];
        const opened = [];
        const diffs = [];
        const closed = [];
        let lastTrigger = null;
        const git = createGitStatus({ button: statusButton, panel }, {
          send: (type, fields) => sent.push([type, fields]),
          onOpen: (request, trigger) => opened.push([request, trigger ? trigger.type : 'ohne']),
          onDiff: (path, trigger) => diffs.push([path, trigger ? trigger.type : 'ohne']),
          // wie focusActiveView in main.js: in die aktive Ansicht (hier das Terminal)
          onClosed: trigger => { closed.push(trigger ? trigger.type : 'ohne'); lastTrigger = trigger ?? null; terminal.focus(); },
          canRestore: node => node !== terminal,
          doc: document,
          win,
          overlays: globalThis.testOverlays ?? null, // Stufe B (nur CheckRegister)
        });
        const c = (relPath, kind, agents, x = {}) => ({ path: 'C:\\p\\' + relPath, relPath, kind, origPath: null,
          staged: false, unstaged: true, agents, ...x });
        const snap = (changed, x = {}) => ({ state: 'ok', hint: null, branch: 'main', head: 'a1b2c3d', upstream: 'origin/main',
          ahead: 1, behind: 0, changed, changedTotal: changed.length, commits: [{ hash: 'a1b2c3d', subject: 'feat: <b>x</b>' }],
          version: 1, at: '2026-10-25T10:00:00Z', ...x });
        const three = () => [c('src\\b.cs', 'modified', ['Explore']), c('a.txt', 'untracked', []),
          c('weg.cs', 'deleted', [], { staged: true })];
        const rows = () => byClass(panel, 'file-row');
        const keys = () => rows().map(r => r.dataset.key);
        const mainOf = key => one(rows().find(r => r.dataset.key === key), 'file-row__main');
        const click = node => node.fire('click', { detail: 1 });
        // keydown wie im Browser: vom Ziel über die Vorfahren, bis ein Empfänger stopPropagation ruft.
        const key = (node, k, x = {}) => {
          const e = Object.assign({ type: 'keydown', key: k, target: node, prevented: false, stopped: false, ctrlKey: false,
            altKey: false, shiftKey: false, metaKey: false, isComposing: false, repeat: false,
            preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, x);
          for (let n = node; n && !e.stopped; n = n.parentNode) for (const fn of n.listeners.keydown ?? []) fn(e);
          return e;
        };
        const keyUp = (node, k, code) => {
          const e = { type: 'keyup', key: k, code, target: node, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false };
          for (let n = node; n; n = n.parentNode) for (const fn of n.listeners.keyup ?? []) fn(e);
          return e;
        };
        const open = () => click(statusButton);

        """;

    private static void Check(string body) => JsModule.Load("git-status.js", "git-format.js", "icons.js").Check(FakeDom + body);

    private static void CheckRegister(string body) =>
        JsModule.Load("git-status.js", "git-format.js", "icons.js").Check(OverlayWatchTests.FakeRegister + FakeDom + body);

    // Die Liste meldet Öffnen und Schließen an das Register der Überdeckung;
    // nach Esc und einem Druck daneben bleibt nichts „offen“.
    [Fact]
    public void Liste_meldet_Oeffnen_und_Schliessen_an_das_Register() => CheckRegister("""
        eq([ovl.parts.length, ovl.changes, ovl.parts[0].isOpen()], [1, 0, false], 'beim Anlegen einmal angemeldet, zu');
        git.update(snap(three()));
        open();
        eq([ovl.changes, ovl.parts[0].isOpen()], [1, true], 'geöffnet: gemeldet, offen');
        key(mainOf('c:\\p\\a.txt'), 'Escape');
        eq([ovl.changes, ovl.parts[0].isOpen()], [2, false], 'Esc: gemeldet, zu');
        open();
        fireDoc('pointerdown', terminal);
        eq([panel.hidden, ovl.changes, ovl.parts[0].isOpen()], [true, 4, false], 'Druck daneben: gemeldet, zu');
        """);

    [Fact]
    public void Knopf_in_der_Statusleiste_nach_dem_Zustand() => Check("""
        eq(statusButton.hidden, true, 'vor der ersten Nachricht verborgen');
        git.update(snap(three()));
        eq([statusButton.hidden, statusButton.getAttribute('aria-disabled'), statusButton.dataset.state, symbolEl.textContent, valueEl.textContent],
           [false, null, 'ok', '', 'main'], 'ok: sichtbar und bedienbar, im Wert nur der Branch');
        eq([countEl.textContent, countEl.hidden, arrowsEl.textContent, arrowsEl.hidden], ['3', false, '↑1', false], 'Zahl und Pfeile eigene Teile');
        git.update(snap([], { upstream: null }));
        eq([countEl.hidden, arrowsEl.hidden, valueEl.textContent], [true, true, 'main'], 'ohne Dateien und Upstream beide verborgen');
        git.update(snap(three()));
        // Stufen-Review C: Branch-Symbol als SVG (das Zeichen fehlte den Schriften der Oberfläche), aria-hidden, Farbe der Zeile.
        const icon = symbolEl.childNodes[0];
        eq([symbolEl.childNodes.length, icon.attrs.class, icon.attrs['aria-hidden'], icon.attrs.viewBox], [1, 'branch-icon', 'true', '0 0 16 16'], 'Branch-Symbol');
        git.update(snap(three(), { version: 2, ahead: 2 }));
        eq(symbolEl.childNodes[0] === icon, true, 'neue Nachricht: dasselbe Symbol (kein Neubau)');
        eq(statusButton.title.split('\n')[0], 'Branch main', 'Tooltip');
        eq(statusButton.getAttribute('aria-label').startsWith('Git: Branch main, 3 nicht committete Dateien'), true, 'Beschriftung');
        git.update(snap([], { state: 'too-old', hint: 'git ≥ 2.45 nötig' }));
        // aria-disabled statt disabled: mit der Tastatur erreichbar, ein Mausklick nimmt dem Terminal den Fokus nicht
        // (pointer-focus.js übergeht disabled-Knöpfe).
        eq([statusButton.hidden, statusButton.disabled, statusButton.getAttribute('aria-disabled'), statusButton.dataset.state,
            symbolEl.textContent, valueEl.textContent, statusButton.title],
           [false, false, 'true', 'warn', ICONS.warn, 'git ≥ 2.45 nötig', 'git ≥ 2.45 nötig'], 'zu alt: sichtbar, gesperrt, mit Hinweis');
        eq(symbolEl.childNodes.map(n => n.className), ['wb-icon'], 'zu alt: genau ein Symbol aus ICONS');
        eq(walk(symbolEl, n => n.attrs.class === 'branch-icon').length, 0, 'zu alt: Warnsymbol statt Branch-Symbol');
        open();
        eq([panel.hidden, statusButton.getAttribute('aria-expanded'), document.activeElement === terminal], [true, null, true],
           'Klick auf den gesperrten Knopf öffnet nichts');
        git.update(snap([], { state: 'error', hint: 'git antwortet nicht.' }));
        eq([statusButton.getAttribute('aria-disabled'), statusButton.dataset.state, symbolEl.textContent, valueEl.textContent],
           ['true', 'error', ICONS.error, GIT_ERROR_TEXT], 'Fehler: das Symbol aus ICONS, dazu das Wort');
        eq([symbolEl.childNodes.length, symbolEl.childNodes[0].attrs.class, symbolEl.childNodes[1].className], [2, 'branch-icon', 'wb-icon'], 'Fehler: Branch-Symbol unverändert, dazu ein Symbol aus ICONS');
        for (const state of ['off', 'no-repo', 'no-git']) {
          git.update(snap([], { state }));
          eq(statusButton.hidden, true, state + ': verborgen');
        }
        eq(document.activeElement === terminal, true, 'Nachrichten bewegen den Fokus nicht');
        """);

    [Fact]
    public void Liste_öffnen_zeigt_Zeilen_Commits_und_Hinweis() => Check("""
        git.update(snap(three()));
        eq(panel.childNodes.length > 0, true, 'Vorlage gebaut');
        open();
        eq([panel.hidden, statusButton.getAttribute('aria-expanded'), git.isOpen()], [false, 'true', true], 'offen');
        eq(panel.style.left, '120px', 'linksbündig mit dem Knopf');
        eq(one(panel, 'git-panel__title').textContent, 'Branch main · origin/main ↑1', 'Kopf (Symbol als SVG, „Branch“ unsichtbar)');
        eq(one(panel, 'git-panel__title').childNodes[0].attrs.class, 'branch-icon', 'Kopf beginnt mit dem Branch-Symbol');
        eq(one(panel, 'git-panel__heading').textContent, '3 nicht committete Dateien', 'Überschrift');
        eq(keys(), ['c:\\p\\a.txt', 'c:\\p\\src\\b.cs', 'c:\\p\\weg.cs'], 'nach Pfad, Schlüssel pathKey');
        const b = rows()[1];
        const kindMark = row => { const s = one(row, 'file-row__symbol'); return [s.dataset.kind, s.getAttribute('aria-hidden'),
          s.childNodes.map(n => n.className), s.textContent]; };
        eq(kindMark(b), ['modified', 'true', ['wb-icon wb-icon--small'], ICONS[GIT_KINDS.modified.icon]], 'Symbol mit Art: .wb-icon aus ICONS');
        eq(kindMark(rows()[0]), ['untracked', 'true', ['wb-icon wb-icon--small'], ICONS.unknown], 'nicht verfolgt: unknown');
        eq([one(b, 'file-row__dir').textContent, one(b, 'file-row__name').textContent, one(b, 'git-row__who').textContent],
           ['src\\', 'b.cs', 'Explore'], 'Pfad und Zuordnung');
        eq(one(b, 'file-row__main').getAttribute('aria-label'), 'geändert: src\\b.cs, Explore', 'Art als Text');
        const a = rows()[0];
        eq([one(a, 'git-row__who').textContent, one(a, 'git-row__who').className], ['ohne Zuordnung', 'git-row__who git-row__who--none'], 'ohne Zuordnung gedimmt');
        eq([one(a, 'file-tag').hidden, one(rows()[2], 'file-tag').textContent, one(rows()[2], 'file-tag').hidden], [true, 'teilweise vorgemerkt', false], 'Vormerkung als Abzeichen');
        eq(byClass(panel, 'git-commit').map(n => [one(n, 'git-commit__hash').textContent, one(n, 'git-commit__subject').textContent]),
           [['a1b2c3d', 'feat: <b>x</b>']], 'Commits als Text');
        eq(one(panel, 'files-hint').textContent, '„ohne Zuordnung“: nicht über Claudes Datei-Werkzeuge geändert, z. B. per Shell.', 'Hinweis');
        eq([one(panel, 'git-panel__more').hidden, one(panel, 'files-empty').hidden], [true, true], 'kein Rest, nicht leer');
        eq(document.activeElement === mainOf('c:\\p\\a.txt'), true, 'Fokus auf der ersten Zeile');

        const many = Array.from({ length: 4 }, (_, i) => c('f' + i + '.txt', 'untracked', []));
        git.update(snap(many, { changedTotal: 2504, version: 2 }));
        const more = one(panel, 'git-panel__more');
        eq([more.hidden, more.textContent, more.tagName], [false, '… und 2500 weitere', 'P'], 'Rest nicht anklickbar');
        eq(one(panel, 'git-panel__heading').textContent, '2504 nicht committete Dateien', 'Überschrift zählt alle');
        git.update(snap([], { version: 3 }));
        eq([one(panel, 'files-empty').hidden, one(panel, 'files-empty').textContent, one(panel, 'git-panel__heading').hidden],
           [false, 'Keine nicht committeten Dateien.', true], 'leer');
        eq(document.activeElement === panel, true, 'alle Zeilen weg: Fokus auf die Liste, nie ins Nichts');
        """);

    [Fact]
    public void Klick_auf_Zeile_ohne_close_lässt_Liste_und_Fokus_in_Ruhe() => Check("""
        git.update(snap(three()));
        open();
        click(mainOf('c:\\p\\a.txt'));
        eq([opened.map(o => o[1]), closed, panel.hidden, document.activeElement === mainOf('c:\\p\\a.txt')], [['click'], [], false, true],
           'onOpen ohne close: keine Fokusrückgabe, nichts im Terminal');
        git.close(null);
        eq([closed, document.activeElement === terminal], [['ohne'], true], 'zum Vergleich: close führt über onClosed ins Terminal');
        """);

    [Fact]
    public void Schließen_und_Fokus_zurück() => Check("""
        git.update(snap(three()));
        open();
        const esc = key(mainOf('c:\\p\\a.txt'), 'Escape');
        eq([panel.hidden, statusButton.getAttribute('aria-expanded'), esc.prevented, esc.stopped], [true, 'false', true, true], 'Esc schließt');
        eq([closed, document.activeElement === terminal], [['keydown'], true], 'vorher im Terminal: onClosed mit dem keydown');

        other.focus();
        open();
        key(mainOf('c:\\p\\a.txt'), 'Escape', { repeat: true });
        eq(panel.hidden, false, 'gehaltenes Esc schließt nicht');
        key(mainOf('c:\\p\\a.txt'), 'Escape', { ctrlKey: true });
        eq(panel.hidden, false, 'Strg+Esc nicht');
        key(mainOf('c:\\p\\a.txt'), 'Escape');
        eq([panel.hidden, document.activeElement === other, closed.length], [true, true, 1], 'Fokus zurück auf das Element von vorher');

        other.focus();
        open();
        click(statusButton);
        eq([panel.hidden, document.activeElement === other], [true, true], 'zweiter Klick auf den Knopf schließt');

        open();
        fireDoc('pointerdown', terminal);
        eq([panel.hidden, document.activeElement === other], [true, true], 'Druck daneben schließt, Fokus zurück');
        open();
        fireDoc('pointerdown', mainOf('c:\\p\\a.txt'));
        fireDoc('pointerdown', symbolEl);
        eq(panel.hidden, false, 'Druck in Liste oder Knopf schließt nicht von selbst');
        terminal.focus();
        eq(panel.hidden, true, 'Fokus wandert hinaus: zu, ohne ihn zu bewegen');
        eq(document.activeElement === terminal, true, 'Fokus bleibt, wo er hinging');

        other.focus();
        open();
        for (const fn of winListeners.resize) fn({});
        eq([panel.hidden, document.activeElement === other], [true, true], 'Größenänderung schließt');

        open();
        git.update(snap([], { state: 'off', version: 9 }));
        eq([panel.hidden, statusButton.hidden, document.activeElement === other], [true, true, true], 'Anzeige aus: Liste zu, Fokus zurück');
        git.update(snap(three(), { version: 10 }));
        git.close();
        eq(panel.hidden, true, 'close() ohne offene Liste tut nichts');
        """);

    [Fact]
    public void Zeilen_und_Aktionen_nach_Art() => Check("""
        const folder = c('neu\\', 'untracked', [], { path: 'C:\\p\\neu\\' });
        git.update(snap([...three(), folder]));
        open();
        click(mainOf('c:\\p\\src\\b.cs'));
        eq(opened, [[{ path: 'C:\\p\\src\\b.cs', line: 1, query: null }, 'click']], 'Klick öffnet nach 13.5');
        const actions = () => one(panel, 'file-actions');
        const shown = () => buttonsIn(actions()).filter(b => !b.hidden).map(b => b.textContent);
        eq([actions().parentNode === rows()[2], shown()], [true, ['Diff gegen HEAD', 'Im Editor öffnen', 'Im Explorer zeigen']],
           'Aktionszeile unter der aktiven Zeile');
        key(button(actions(), 'Diff gegen HEAD'), 'Enter');
        key(button(actions(), 'Im Editor öffnen'), 'Enter', { repeat: true });
        click(button(actions(), 'Im Editor öffnen'));
        click(button(actions(), 'Im Explorer zeigen'));
        eq(diffs, [['C:\\p\\src\\b.cs', 'keydown']], 'Diff gegen HEAD mit dem Auslöser');
        eq(sent, [['open-file', { path: 'C:\\p\\src\\b.cs', line: 1 }], ['reveal-file', { path: 'C:\\p\\src\\b.cs' }]],
           'Editor und Explorer (gehaltene Eingabe ohne Wirkung)');

        mainOf('c:\\p\\a.txt').focus();
        eq(shown(), ['Im Editor öffnen', 'Im Explorer zeigen'], 'nicht verfolgt: kein Diff');
        click(mainOf('c:\\p\\weg.cs'));
        eq([shown(), diffs[diffs.length - 1]], [['Diff gegen HEAD'], ['C:\\p\\weg.cs', 'click']], 'gelöscht: Klick zeigt den Diff, kein Öffnen');
        sent.length = 0;
        click(mainOf('c:\\p\\neu\\'));
        eq([shown(), sent, opened.length], [['Im Explorer zeigen'], [['reveal-file', { path: 'C:\\p\\neu\\' }]], 1],
           'nicht verfolgter Ordner: nur Explorer (P-C5)');
        eq(one(rows()[1], 'file-row__main').getAttribute('aria-label'), 'nicht verfolgter Ordner: neu\\, ohne Zuordnung', 'Ordner beschriftet');
        eq([one(rows()[1], 'file-row__symbol').childNodes.map(n => n.className), one(rows()[1], 'file-row__symbol').textContent,
          one(rows()[1], 'file-row__symbol').dataset.kind], [['wb-icon wb-icon--small'], ICONS.unknown, 'untracked'], 'nicht verfolgter Ordner: Symbol unknown in fester Spalte');
        """);

    [Fact]
    public void Abgleich_behält_Knoten_und_Fokus() => Check("""
        git.update(snap(three()));
        open();
        const b = mainOf('c:\\p\\src\\b.cs');
        b.focus();
        moves = 0;
        git.update(snap([c('src\\b.cs', 'modified', ['Explore', 'Hauptsitzung']), ...three().slice(1)], { version: 2 }));
        eq([mainOf('c:\\p\\src\\b.cs') === b, document.activeElement === b, moves], [true, true, 0], 'gleiche Knoten, Fokus bleibt');
        eq(one(rows()[1], 'git-row__who').textContent, 'Explore, Hauptsitzung', 'Inhalt neu');
        git.update(snap([c('a.txt', 'untracked', []), c('weg.cs', 'deleted', [])], { version: 3 }));
        eq([keys(), document.activeElement === mainOf('c:\\p\\weg.cs')], [['c:\\p\\a.txt', 'c:\\p\\weg.cs'], true],
           'Zeile mit dem Fokus weg: die nächste');
        git.update(snap([c('a.txt', 'untracked', [])], { version: 4 }));
        eq(document.activeElement === mainOf('c:\\p\\a.txt'), true, 'keine nächste: die vorige');
        git.update(snap([c('A.TXT', 'untracked', [], { path: 'C:\\P\\A.TXT' })], { version: 5 }));
        eq([keys(), document.activeElement === mainOf('c:\\p\\a.txt')], [['c:\\p\\a.txt'], true], 'andere Schreibweise: dieselbe Zeile');
        """);

    [Fact]
    public void Anordnung_unter_der_Maus_festgehalten() => Check("""
        git.update(snap(three()));
        open();
        const list = one(panel, 'git-panel__list');
        list.clientHeight = 200;
        list.fire('pointerenter');
        git.update(snap([c('0-neu.cs', 'untracked', []), ...three()], { version: 2 }));
        eq(keys(), ['c:\\p\\a.txt', 'c:\\p\\src\\b.cs', 'c:\\p\\weg.cs', 'c:\\p\\0-neu.cs'], 'Neues ans Ende');
        list.fire('pointerleave');
        eq(keys(), ['c:\\p\\0-neu.cs', 'c:\\p\\a.txt', 'c:\\p\\src\\b.cs', 'c:\\p\\weg.cs'], 'beim Verlassen nach Pfad');
        """);

    [Fact]
    public void Tasten_in_der_Liste() => Check("""
        git.update(snap(three()));
        open();
        const first = mainOf('c:\\p\\a.txt');
        const down = key(first, 'ArrowDown');
        eq([down.prevented, document.activeElement === mainOf('c:\\p\\src\\b.cs')], [true, true], '↓ zur nächsten Zeile');
        key(document.activeElement, 'End');
        eq(document.activeElement === mainOf('c:\\p\\weg.cs'), true, 'Ende');
        key(document.activeElement, 'ArrowDown');
        eq(document.activeElement === mainOf('c:\\p\\weg.cs'), true, 'ohne Umlauf');
        key(document.activeElement, 'Home');
        eq(document.activeElement === first, true, 'Pos1');
        // Die Aktionszeile wandert mit dem Fokus; die sichtbaren Knöpfe deshalb jeweils neu lesen.
        const visible = () => buttonsIn(panel).filter(b => b.getClientRects().length > 0);
        let all = visible();
        all[all.length - 1].focus();
        all = visible();
        const last = all[all.length - 1];
        last.focus();
        eq(last.textContent, 'Diff gegen HEAD', 'letzter Knopf: Aktion der letzten Zeile');
        const tab = key(last, 'Tab');
        eq([tab.prevented, document.activeElement === all[0]], [true, true], 'Tab bleibt in der Liste (rundum)');
        const before = visible();
        key(document.activeElement, 'Tab', { shiftKey: true });
        eq(document.activeElement === before[before.length - 1], true, 'Umschalt+Tab rundum');
        const chord = key(first, 'f', { ctrlKey: true, shiftKey: true });
        eq([chord.prevented, chord.stopped], [false, false], 'andere Tasten gehen weiter (Kürzel des Cockpits)');
        const alt = key(first, 'Escape', { altKey: true });
        eq([alt.prevented, panel.hidden], [false, false], 'Alt+Esc nicht');
        """);

    [Fact]
    public void Verborgener_Knopf_gibt_den_Fokus_in_die_aktive_Ansicht() => Check("""
        // Stufen-Review C, K1 (a): Liegt der Fokus auf #status-git, wenn eine Nachricht git den Knopf verbirgt (git.enabled
        // false, .git verschwindet), fiele er ins Nichts – jetzt über onClosed(null) in die aktive Ansicht.
        git.update(snap(three()));
        statusButton.focus();
        eq(document.activeElement === statusButton, true, 'Fokus mit Tab auf dem Knopf');
        git.update(snap([], { state: 'off', version: 2 }));
        eq([statusButton.hidden, closed, document.activeElement === terminal], [true, ['ohne'], true],
           'verborgen: onClosed ohne Auslöser, Fokus in der aktiven Ansicht');
        git.update(snap(three(), { version: 3 }));
        statusButton.focus();
        git.update(snap([], { state: 'error', hint: 'git antwortet nicht.', version: 4 }));
        eq([document.activeElement === statusButton, closed.length], [true, 1], 'gesperrt bleibt sichtbar: Fokus bleibt auf dem Knopf');
        other.focus();
        git.update(snap([], { state: 'no-repo', version: 5 }));
        eq([document.activeElement === other, closed.length], [true, 1], 'Fokus woanders: Verbergen bewegt ihn nicht');
        """);

    [Fact]
    public void Gehaltene_Taste_beim_Schließen_durch_eine_Nachricht() => Check("""
        // Stufen-Review C, K1 (b): Schließt eine Nachricht git die Liste, während eine Taste der Liste gehalten wird, geht
        // das letzte keydown als Auslöser an onClosed (main.js: Fokus erst nach dem Loslassen ins Terminal, Weg 'release').
        git.update(snap(three()));
        open();
        key(mainOf('c:\\p\\a.txt'), 'ArrowDown', { code: 'ArrowDown' });
        key(document.activeElement, 'ArrowDown', { code: 'ArrowDown', repeat: true });
        git.update(snap([], { state: 'error', hint: 'Zeitlimit.', version: 2 }));
        eq([panel.hidden, closed, lastTrigger && lastTrigger.code, lastTrigger && lastTrigger.repeat], [true, ['keydown'], 'ArrowDown', true],
           'gehaltenes ↓: onClosed mit dem letzten keydown');

        closed.length = 0;
        git.update(snap(three(), { version: 3 }));
        open();
        key(mainOf('c:\\p\\a.txt'), 'ArrowDown', { code: 'ArrowDown' });
        keyUp(document.activeElement, 'ArrowDown', 'ArrowDown');
        git.update(snap([], { state: 'error', hint: 'Zeitlimit.', version: 4 }));
        eq(closed, ['ohne'], 'losgelassen: sofort (kein Auslöser)');

        closed.length = 0;
        git.update(snap(three(), { version: 5 }));
        open();
        key(mainOf('c:\\p\\a.txt'), 'ArrowDown', { code: 'ArrowDown' });
        for (const fn of winListeners.blur ?? []) fn({});
        git.update(snap([], { state: 'error', hint: 'Zeitlimit.', version: 6 }));
        eq(closed, ['ohne'], 'Fenster verlor den Fokus: kein Auslöser (das keyup käme nie)');

        closed.length = 0;
        git.update(snap(three(), { version: 7 }));
        open();
        key(mainOf('c:\\p\\a.txt'), 'ArrowDown', { code: 'ArrowDown' });
        key(document.activeElement, 'Escape', { code: 'Escape' });
        eq(closed, ['keydown'], 'Esc schließt wie bisher');
        git.update(snap(three(), { version: 8 }));
        open();
        git.update(snap([], { state: 'error', hint: 'Zeitlimit.', version: 9 }));
        eq(closed, ['keydown', 'ohne'], 'neu geöffnet: das alte keydown gilt nicht mehr');
        """);

    [Fact]
    public void Tab_bleibt_in_der_leeren_Liste() => Check("""
        // Stufen-Review C, K2: Ohne Knöpfe (sauberes Repository: nur der Leersatz und die Commits) verließe Tab die Liste.
        git.update(snap([]));
        open();
        eq(document.activeElement === panel, true, 'leer: Fokus auf der Liste');
        const tab = key(panel, 'Tab');
        eq([tab.prevented, document.activeElement === panel, panel.hidden], [true, true, false], 'Tab bleibt');
        const back = key(panel, 'Tab', { shiftKey: true });
        eq([back.prevented, document.activeElement === panel, panel.hidden], [true, true, false], 'Umschalt+Tab bleibt');
        """);

    // Kontextmenü: eine zweite Git-Anzeige mit der Option fileMenu – die erste
    // (oben, ohne fileMenu) bleibt unberührt. Schein-fileMenu: merkt show und closeIfDetached in log; contains(n) nur für
    // menuNode (ein Knoten außerhalb der Liste, wie die Wurzel des Menüs am Ende von body).
    private const string MenuGit = """
        const log = [];
        const shows = [];
        const menuNode = document.createElement('div');
        document.body.append(menuNode);
        const fileMenu = { show: (row, place) => { shows.push([row, place]); return true; },
          closeIfDetached: options => log.push(['closeIfDetached', options === undefined ? 'ohne' : options]),
          contains: node => node === menuNode, pressedKey: () => null };
        const button2 = document.createElement('button');
        button2.append(document.createElement('span'), document.createElement('span'));
        button2.childNodes[0].className = 'status-symbol';
        button2.childNodes[1].className = 'status-value';
        button2.hidden = true;
        const panel2 = document.createElement('div');
        panel2.hidden = true;
        document.body.append(button2, panel2);
        const git2 = createGitStatus({ button: button2, panel: panel2 }, {
          send: (type, fields) => sent.push([type, fields]),
          onOpen: (request, trigger) => opened.push([request, trigger ? trigger.type : 'ohne']),
          onDiff: (path, trigger) => diffs.push([path, trigger ? trigger.type : 'ohne']),
          onClosed: trigger => { log.push(['onClosed', trigger ? trigger.type : 'ohne']); terminal.focus(); },
          canRestore: node => node !== terminal,
          doc: document,
          win,
          fileMenu,
        });
        const rows2 = () => byClass(panel2, 'file-row');
        const main2 = key => one(rows2().find(r => r.dataset.key === key), 'file-row__main');
        const active2 = () => rows2().filter(r => r.className.split(' ').includes('file-row--active')).map(r => r.dataset.key);
        // Ereignis wie im Browser (vereinfacht): vom Ziel über die Vorfahren, bis ein Empfänger stopPropagation ruft.
        const bubble = (node, type, fields = {}) => {
          const e = Object.assign({ type, target: node, prevented: false, stopped: false, ctrlKey: false, altKey: false, shiftKey: false,
            metaKey: false, isComposing: false, repeat: false, button: 0, clientX: 0, clientY: 0, code: '', key: '',
            preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, fields);
          for (let n = node; n && !e.stopped; n = n.parentNode) for (const fn of n.listeners[type] ?? []) { if (e.stopped) break; fn(e); }
          return e;
        };
        const rightClick = node => [bubble(node, 'mousedown', { button: 2 }).prevented,
          bubble(node, 'contextmenu', { button: 2, clientX: 200, clientY: 300 }).prevented];

        """;

    private static void CheckMenu(string body) => JsModule.Load("git-status.js", "git-format.js", "icons.js").Check(FakeDom + MenuGit + body);

    // Zeilen der Git-Liste mit Diff, Editor, Explorer und Kopien nach Art; ein Rechtsklick ändert die
    // aktive Zeile nicht und öffnet nichts.
    [Fact]
    public void Kontextmenü_einer_Zeile() => CheckMenu("""
        git2.update(snap([...three(), c('neu\\', 'untracked', [])]));
        click(button2);
        eq([panel2.hidden, active2()], [false, ['c:\\p\\a.txt']], 'offen, Fokus und aktive Zeile auf der ersten Zeile');
        eq(rightClick(main2('c:\\p\\src\\b.cs')), [true, true], 'rechte Taste und Kontextmenü verhindert');
        eq(shows[0][0], { list: 'git', path: 'C:\\p\\src\\b.cs', relPath: 'src\\b.cs', line: 1, canDiff: true, canOpen: true, folder: false },
           'geänderte Datei');
        eq([shows[0][1].anchor === main2('c:\\p\\src\\b.cs'), shows[0][1].via, shows[0][1].point, shows[0][1].restore === main2('c:\\p\\a.txt'),
            typeof shows[0][1].fallback], [true, 'pointer', { x: 200, y: 300 }, true, 'function'], 'Anker = Knopf, Fokus vorher auf der ersten Zeile');
        rightClick(main2('c:\\p\\weg.cs'));
        eq(shows[1][0], { list: 'git', path: 'C:\\p\\weg.cs', relPath: 'weg.cs', line: 1, canDiff: true, canOpen: false, folder: false }, 'gelöscht');
        rightClick(main2('c:\\p\\neu\\'));
        eq(shows[2][0], { list: 'git', path: 'C:\\p\\neu\\', relPath: 'neu\\', line: 1, canDiff: false, canOpen: false, folder: true }, 'Ordner');
        eq([active2(), opened, diffs, sent, panel2.hidden], [['c:\\p\\a.txt'], [], [], [], false], 'keine neue aktive Zeile, nichts geöffnet, Liste offen');
        const k = key(main2('c:\\p\\a.txt'), 'ContextMenu', { code: 'ContextMenu' });
        eq([k.prevented, k.stopped, shows[3][0].canDiff, shows[3][1].via, shows[3][1].restore === main2('c:\\p\\a.txt'), panel2.hidden],
           [true, true, false, 'keyboard', true, false], 'Kontextmenütaste: nicht verfolgte Datei, ohne Diff, Liste bleibt offen');
        const actions = one(panel2, 'file-actions');
        eq([bubble(buttonsIn(actions)[0], 'contextmenu', {}).prevented, shows.length], [true, 4], 'Aktionszeile: kein show');
        log.length = 0;
        git2.update(snap(three(), { version: 2 }));
        eq(log, [['closeIfDetached', 'ohne']], 'jede Zeichnung prüft das Menü');
        """);

    // Druck und Fokus im Menü gelten als „in der Liste“ – sonst schlösse die Liste
    // sich, sobald das Menü mit der Tastatur den Fokus nimmt.
    [Fact]
    public void Menü_über_der_Liste_schließt_sie_nicht() => CheckMenu("""
        git2.update(snap(three()));
        click(button2);
        fireDoc('pointerdown', menuNode);
        eq(panel2.hidden, false, 'Druck im Menü: Liste bleibt offen');
        menuNode.focus();
        eq([panel2.hidden, document.activeElement === menuNode], [false, true], 'Fokus im Menü: Liste bleibt offen');
        main2('c:\\p\\src\\b.cs').focus();
        eq(panel2.hidden, false, 'zurück in die Liste: offen');
        other.focus();
        eq(panel2.hidden, true, 'Fokus anderswo: zu wie bisher');
        """);

    // Echtes Menü: eine dritte Git-Anzeige mit createFileMenu auf createContextMenu – wie
    // FilesTabTests.Neue_Daten_bei_offenem_Menü. menuLog hält fest, wer den Fokus zurückgibt: das Menü (seine Fokusregel,
    // onClosed) oder die Liste (ihr onClosed, mit dem Zustand von Menü und Liste in diesem Moment).
    private const string RealMenuGit = """
        const menuLog = [];
        const realMenu = createContextMenu({ id: 'file-menu', label: 'Aktionen der Datei', doc: document, win,
          canRestore: node => node !== terminal,
          onClosed: t => { menuLog.push(['Menü: onClosed', t ? t.type : 'ohne']); terminal.focus(); } });
        const fileMenu3 = createFileMenu({ menu: realMenu, send: (type, fields) => sent.push([type, fields]) });
        const menuRoot = document.body.childNodes.find(node => node.attrs && node.attrs.id === 'file-menu');
        const button3 = document.createElement('button');
        button3.append(document.createElement('span'), document.createElement('span'));
        button3.childNodes[0].className = 'status-symbol';
        button3.childNodes[1].className = 'status-value';
        button3.hidden = true;
        const panel3 = document.createElement('div');
        panel3.hidden = true;
        document.body.append(button3, panel3);
        let listTrigger = null;
        const git3 = createGitStatus({ button: button3, panel: panel3 }, {
          send: (type, fields) => sent.push([type, fields]),
          onOpen: (request, trigger) => opened.push([request, trigger ? trigger.type : 'ohne']),
          onDiff: (path, trigger) => diffs.push([path, trigger ? trigger.type : 'ohne']),
          onClosed: t => {
            menuLog.push(['Liste: onClosed', t ? t.type : 'ohne', menuRoot.hidden, panel3.hidden]);
            listTrigger = t ?? null;
            terminal.focus();
          },
          canRestore: node => node !== terminal,
          doc: document,
          win,
          fileMenu: fileMenu3,
        });
        const main3 = key => one(byClass(panel3, 'file-row').find(r => r.dataset.key === key), 'file-row__main');
        // Ereignis wie im Browser (vereinfacht): erst die Empfänger am Dokument (das Menü hört dort in der Erfassung), dann
        // vom Ziel über die Vorfahren, bis ein Empfänger stopPropagation ruft.
        const press = (node, type, fields = {}) => {
          const e = Object.assign({ type, target: node, prevented: false, stopped: false, ctrlKey: false, altKey: false, shiftKey: false,
            metaKey: false, isComposing: false, repeat: false, button: 0, clientX: 0, clientY: 0, code: '', key: '',
            preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, fields);
          for (const fn of docListeners[type] ?? []) { if (e.stopped) return e; fn(e); }
          for (let n = node; n && !e.stopped; n = n.parentNode) for (const fn of n.listeners[type] ?? []) { if (e.stopped) break; fn(e); }
          return e;
        };
        const rightClick3 = node => {
          press(node, 'mousedown', { button: 2 });
          press(node, 'contextmenu', { button: 2, clientX: 200, clientY: 300 });
        };

        """;

    private static void CheckRealMenu(string body) =>
        JsModule.Load("git-status.js", "context-menu.js", "file-menu.js").Check(FakeDom + RealMenuGit + body);

    [Fact]
    public void Liste_zu_schließt_das_Menü_ohne_Fokussprung() => CheckRealMenu("""
        git3.update(snap(three()));
        click(button3);
        const anchor = main3('c:\\p\\src\\b.cs');
        rightClick3(anchor);
        eq([panel3.hidden, menuRoot.hidden, anchor.getAttribute('data-menu-open'), realMenu.contains(document.activeElement)],
           [false, false, 'true', true], 'Rechtsklick: Menü offen, Fokus im Menü, Liste bleibt offen');
        menuLog.length = 0;
        git3.update(snap([], { state: 'off', version: 2 }));
        eq([panel3.hidden, menuRoot.hidden, anchor.getAttribute('data-menu-open'), menuLog, document.activeElement === terminal],
           [true, true, null, [['Liste: onClosed', 'ohne', true, true]], true],
           'Liste verborgen, dann das Menü zu ohne seine Fokusregel, danach die Regel der Liste genau einmal (Fokus im Menü zählt als in der Liste)');
        """);

    // Liegt der Fokus im Menü einer Zeile und hält der
    // Nutzer eine Taste, wenn eine Nachricht git die Liste schließt, ist das letzte keydown im Menü der Auslöser – main.js
    // legt den Fokus dann erst nach dem Loslassen ins Terminal –, und das Menü verschluckt die Wiederholungen bis zum keyup.
    // (held der Liste sieht nur Tasten im Panel; das Menü hängt am Ende von body.)
    [Fact]
    public void Gehaltene_Taste_im_Menü_beim_Schließen_durch_eine_Nachricht() => CheckRealMenu("""
        git3.update(snap(three()));
        click(button3);
        rightClick3(main3('c:\\p\\a.txt'));
        press(document.activeElement, 'keydown', { key: 'ArrowDown', code: 'ArrowDown' });
        const last = press(document.activeElement, 'keydown', { key: 'ArrowDown', code: 'ArrowDown', repeat: true });
        eq([realMenu.contains(document.activeElement), fileMenu3.pressedKey() === last], [true, true], '↓ im Menü gehalten');
        menuLog.length = 0;
        git3.update(snap([], { state: 'error', hint: 'Zeitlimit.', version: 2 }));
        eq([panel3.hidden, menuRoot.hidden, menuLog.map(x => x.slice(0, 2)), listTrigger === last], [true, true, [['Liste: onClosed', 'keydown']], true],
           'Nachricht git schließt: onClosed der Liste mit dem letzten keydown im Menü');
        const r = press(terminal, 'keydown', { key: 'ArrowDown', code: 'ArrowDown', repeat: true });
        eq([r.prevented, r.stopped], [true, true], 'Wiederholung verschluckt: erreicht Claude nicht');
        press(terminal, 'keyup', { key: 'ArrowDown', code: 'ArrowDown' });
        eq(press(terminal, 'keydown', { key: 'ArrowDown', code: 'ArrowDown', repeat: true }).stopped, false, 'nach dem keyup: unberührt');

        // Losgelassen, bevor die Nachricht kommt: ohne Auslöser (sofort).
        git3.update(snap(three(), { version: 3 }));
        click(button3);
        rightClick3(main3('c:\\p\\a.txt'));
        press(document.activeElement, 'keydown', { key: 'ArrowDown', code: 'ArrowDown' });
        press(document.activeElement, 'keyup', { key: 'ArrowDown', code: 'ArrowDown' });
        menuLog.length = 0;
        git3.update(snap([], { state: 'error', hint: 'Zeitlimit.', version: 4 }));
        eq([menuLog.map(x => x.slice(0, 2)), listTrigger], [[['Liste: onClosed', 'ohne']], null], 'losgelassen: onClosed ohne Auslöser');

        // Nachprüfung Stufe B, R1: Umschalt+F10 auf einer Zeile der Liste – Umschalt wird im Menü losgelassen (die Liste
        // sieht dieses keyup nicht). Ein veraltetes held der Liste darf dann nicht als Auslöser gelten.
        git3.update(snap(three(), { version: 5 }));
        click(button3);
        const row = main3('c:\\p\\a.txt');
        row.focus();
        press(row, 'keydown', { key: 'Shift', code: 'ShiftLeft', shiftKey: true });
        press(row, 'keydown', { key: 'F10', code: 'F10', shiftKey: true });
        eq(realMenu.contains(document.activeElement), true, 'Umschalt+F10 öffnet das Menü');
        press(document.activeElement, 'keyup', { key: 'F10', code: 'F10', shiftKey: true });
        press(document.activeElement, 'keyup', { key: 'Shift', code: 'ShiftLeft' });
        menuLog.length = 0;
        git3.update(snap([], { state: 'error', hint: 'Zeitlimit.', version: 6 }));
        eq([menuLog.map(x => x.slice(0, 2)), listTrigger], [[['Liste: onClosed', 'ohne']], null],
           'Umschalt im Menü losgelassen: kein veraltetes held der Liste als Auslöser');
        """);

    // Solange das Kontextmenü an einer Zeile offen ist, hält die Liste
    // ihre Anordnung wie unter der Maus (fährt die Maus ins Menü, kommt pointerleave); meldet das Menü sein Ende (onHidden
    // aus show), ordnet sie neu wie nach pointerleave – unter der Maus erst beim Verlassen. Ein spätes onHidden eines
    // früheren Menüs ändert nichts.
    [Fact]
    public void Anordnung_bleibt_solange_das_Menü_offen_ist() => CheckMenu("""
        git2.update(snap(three()));
        click(button2);
        const list = one(panel2, 'git-panel__list');
        const keys2 = () => rows2().map(r => r.dataset.key);
        list.clientHeight = 200;
        list.fire('pointerenter');
        rightClick(main2('c:\\p\\src\\b.cs'));
        const first = shows.at(-1)[1];
        eq(typeof first.onHidden, 'function', 'show mit onHidden');
        list.fire('pointerleave');
        git2.update(snap([c('0-neu.cs', 'untracked', []), ...three()], { version: 2 }));
        eq(keys2(), ['c:\\p\\a.txt', 'c:\\p\\src\\b.cs', 'c:\\p\\weg.cs', 'c:\\p\\0-neu.cs'], 'Menü offen, Maus im Menü: Anordnung bleibt, Neues ans Ende');
        first.onHidden();
        eq(keys2(), ['c:\\p\\0-neu.cs', 'c:\\p\\a.txt', 'c:\\p\\src\\b.cs', 'c:\\p\\weg.cs'], 'Menü zu, Maus draußen: nach Pfad');

        list.fire('pointerenter');
        rightClick(main2('c:\\p\\weg.cs'));
        const second = shows.at(-1)[1];
        git2.update(snap([c('00-neu.cs', 'untracked', []), c('0-neu.cs', 'untracked', []), ...three()], { version: 3 }));
        const held = ['c:\\p\\0-neu.cs', 'c:\\p\\a.txt', 'c:\\p\\src\\b.cs', 'c:\\p\\weg.cs', 'c:\\p\\00-neu.cs'];
        eq(keys2(), held, 'Menü offen, Maus über der Liste: gehalten');
        second.onHidden();
        eq(keys2(), held, 'Menü zu, Maus noch über der Liste: Anordnung bleibt');
        first.onHidden();
        eq(keys2(), held, 'spätes onHidden des früheren Menüs: nichts');
        list.fire('pointerleave');
        eq(keys2(), ['c:\\p\\0-neu.cs', 'c:\\p\\00-neu.cs', 'c:\\p\\a.txt', 'c:\\p\\src\\b.cs', 'c:\\p\\weg.cs'], 'Maus weg: nach Pfad (ordinal)');
        """);

    [Fact]
    public void Git_englisch() => JsModule.LoadWithQuery("?lang=en", "git-status.js", "git-format.js", "icons.js").Check(FakeDom + """
        git.update(snap(three()));
        eq(statusButton.getAttribute('aria-label'), 'Git: Branch main, 3 uncommitted files, Upstream origin/main: 1 ahead, 0 behind '
          + '(locally known state), Click to show the list.', 'Beschriftung des Knopfs');
        open();
        eq(one(panel, 'git-panel__title').textContent, 'Branch main · origin/main ↑1', 'Kopf');
        eq(one(panel, 'git-panel__heading').textContent, '3 uncommitted files', 'Überschrift');
        eq(one(panel, 'git-panel__list').attrs['aria-label'], 'Uncommitted files', 'Beschriftung der Zeilenliste');
        eq(byClass(panel, 'files-group__head').map(h => h.textContent), ['3 uncommitted files', 'Recent commits'], 'Köpfe');
        eq(byClass(panel, 'git-panel__commits')[0].attrs['aria-label'], 'Recent commits', 'Beschriftung der Commits');
        const b = rows()[1];
        eq(one(b, 'file-row__main').getAttribute('aria-label'), 'changed: src\\b.cs, Explore', 'Art als Text');
        eq([one(rows()[0], 'git-row__who').textContent, one(rows()[2], 'file-tag').textContent], ['unassigned', 'partly staged'], 'Zuordnung, Vormerkung');
        eq(one(panel, 'files-hint').textContent, '"unassigned": not changed through Claude\'s file tools, e.g. via shell.', 'Hinweis');
        mainOf('c:\\p\\src\\b.cs').focus();
        eq(buttonsIn(panel).map(x => x.textContent).filter(t => /^(Diff|Open|Show)/.test(t)), ['Diff against HEAD', 'Open in editor', 'Show in Explorer'], 'Aktionen');
        eq(one(panel, 'file-actions').getAttribute('aria-label'), 'Actions for src\\b.cs', 'Beschriftung der Aktionen');
        git.update(snap(Array.from({ length: 4 }, (_, i) => c('f' + i + '.txt', 'untracked', [])), { changedTotal: 2504, version: 2 }));
        eq(one(panel, 'git-panel__more').textContent, '… and 2500 more', 'Rest');
        git.update(snap([], { state: 'error', hint: null, version: 3 }));
        eq(valueEl.textContent, 'Git error', 'Fehler im Knopf');
        """);
}
