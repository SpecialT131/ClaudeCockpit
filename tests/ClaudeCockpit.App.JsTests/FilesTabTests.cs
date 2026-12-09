// FilesTabTests.cs – Tests für files-tab.js und workfile-list.js mit Schein-DOM und Schein-Uhr
// Zweck: prüft die DOM-Schicht ohne Fenster: Umschalter „In der Sitzung | Im Ordner“ mit eigenem Text je Stellung,
//        Liste der Sitzung (Abschnitte, Zeilen als Knöpfe, Abzeichen, Hinweis, Leersätze, Filter sofort), Klick und
//        Aktionszeile unter der aktiven Zeile (Editor, Explorer, Pfad kopieren), Abgleich ohne Neubau (Fokus bleibt),
//        Reihenfolge unter der Maus festgehalten, alte Version verworfen, hasChanges; Ordnersuche (Tipp-Pause, Enter
//        sofort, Treffergruppen, Abzeichen „Sitzung“, Ausschnitte mit mark als Text-Knoten, Klickziele mit Suchtext,
//        Statuszeile, Fehler); Esc im Feld (erst leeren, dann onEscape, immer ohne Aufsteigen) und focusSearch.
//        Jint hat kein DOM; das Schein-Dokument (Kopie aus AgentDetailTests, ergänzt um value, select und einen Merker
//        für stopPropagation) bildet nur nach, was die Module benutzen. Das echte Verhalten im Fenster (Fokus, Maus,
//        Strg+Umschalt+F) prüft der Rauchtest. Mausklick auf „Im Ordner“ legt
//        den Fokus ins Feld; verschwindet die Zeile mit dem Fokus, geht er auf die nächste bzw. an onFocusLost. Seit dem
//        Umschalten holt den Fokus aus dem verborgenen Teil auf den gedrückten Umschalter. Seit Plan
//        Option fileMenu (Schein-fileMenu und echtes Menü aus context-menu.js und
//        file-menu.js) – Rechtsklick, Kontextmenütaste und Umschalt+F10 auf Zeilen der Sitzung und der Ordnersuche (Zeile
//        wie der Klick), neue Daten bei offenem Menü; dazu im Schein-DOM Sprudeln (bubble),
//        Empfänger am Dokument (fireDoc), isConnected und Sichtbarkeit über hidden. Sitzungsliste
//        und Ordnersuche halten ihre Anordnung, solange das Menü an einer Zeile offen ist (a); verschwindet bei neuen
//        Treffern der Knopf mit dem Fokus, bekommt ihn derselbe Treffer, die Zeile seiner Datei bzw. onFocusLost (b).
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class FilesTabTests
{
    private const string FakeDom = """
        let clock = Date.UTC(2026, 9, 24, 12, 0, 0);
        Date.now = () => clock;
        const timers = new Map();
        let nextTimer = 1;
        globalThis.setTimeout = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + ms }); return id; };
        globalThis.clearTimeout = id => { timers.delete(id); };
        const advance = ms => {
          const end = clock + ms;
          for (;;) {
            let next = null;
            for (const entry of timers) if (entry[1].at <= end && (!next || entry[1].at < next[1].at)) next = entry;
            if (!next) break;
            const [id, timer] = next;
            clock = timer.at;
            timers.delete(id);
            timer.fn();
          }
          clock = end;
        };
        let moves = 0;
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
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = '';
            this.scrollTop = 0; this.scrollHeight = 0; this.clientHeight = 0; this.value = ''; this.selected = false;
            this.style = {}; this.offsetWidth = 240; this.offsetHeight = 120;
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          get isConnected() { for (let n = this; n; n = n.parentNode) if (n === document.body) return true; return false; }
          getClientRects() {
            if (!this.isConnected) return [];
            for (let n = this; n; n = n.parentNode) if (n.hidden) return [];
            return [{}];
          }
          getBoundingClientRect() { return { left: 10, top: 100, right: 250, bottom: 122 }; }
          insertBefore(node, ref) {
            if (node.parentNode) {
              if (node.contains(document.activeElement)) document.activeElement = document.body; // wie im Browser
              node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1); moves++;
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
            const e = Object.assign({ type, target: this, prevented: false, stopped: false, preventDefault() { this.prevented = true; },
              stopPropagation() { this.stopped = true; } }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() {
            document.activeElement = this;
            if (this.listeners.focusin) this.fire('focusin');
            for (const fn of docListeners.bubble.focusin ?? []) fn({ type: 'focusin', target: this });
          }
          select() { this.selected = true; }
        }
        // Empfänger am Dokument (Kontextmenü, Task 4): Erfassung und Sprudeln getrennt.
        const docListeners = { capture: {}, bubble: {} };
        globalThis.document = {
          body: new FakeElement('body'),
          documentElement: { clientWidth: 1000, clientHeight: 800 },
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
          addEventListener: (type, fn, capture) => {
            const map = capture === true || (capture && capture.capture === true) ? docListeners.capture : docListeners.bubble;
            (map[type] ??= []).push(fn);
          },
        };
        // Ereignis wie im Browser (vereinfacht): Erfassung am Dokument, dann vom Ziel über die Vorfahren bis zum Dokument,
        // bis ein Empfänger stopPropagation ruft (die Erfassungsphase der Elemente bildet das nicht nach).
        const eventOf = (type, target, fields) => Object.assign({ type, target, prevented: false, stopped: false, ctrlKey: false,
          altKey: false, shiftKey: false, metaKey: false, isComposing: false, repeat: false, button: 0, clientX: 0, clientY: 0,
          code: '', key: '', preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, fields);
        const bubble = (node, type, fields = {}) => {
          const e = eventOf(type, node, fields);
          for (const fn of docListeners.capture[type] ?? []) { if (e.stopped) return e; fn(e); }
          for (let n = node; n; n = n.parentNode) for (const fn of n.listeners[type] ?? []) { if (e.stopped) return e; fn(e); }
          for (const fn of docListeners.bubble[type] ?? []) { if (e.stopped) return e; fn(e); }
          return e;
        };
        const fireDoc = (type, fields = {}) => {
          const e = eventOf(type, fields.target ?? null, fields);
          for (const fn of docListeners.capture[type] ?? []) fn(e);
          for (const fn of docListeners.bubble[type] ?? []) fn(e);
          return e;
        };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];
        const byTag = (root, tag) => walk(root, n => n.tagName === tag);

        const t = (h, m) => new Date(2026, 9, 24, h, m).toISOString();
        const touch = (agentId, name, kind, last, x = {}) => ({ agentId, name, kind, first: last, last, count: 1, added: 0,
          removed: 0, line: 1, sessionId: 's1', currentSession: true, ...x });
        const e = (relPath, kind, last, x = {}) => ({ path: 'C:\\p\\' + relPath, relPath, kind, first: last, last,
          lastChanged: kind === 'read' ? null : last, count: 1, added: 0, removed: 0, line: 1, hasChanges: kind !== 'read',
          currentSession: true, touches: [touch('main', 'Hauptsitzung', kind, last)], ...x });
        const snap = (files, version = 1) => ({ root: 'C:\\p', files, version, at: t(14, 0) });
        const files = () => [
          e('docs\\plan.md', 'created', t(14, 5), { added: 40 }),
          e('src\\Tracker.cs', 'modified', t(14, 4), { added: 12, removed: 3, count: 3, line: 12,
            touches: [touch('main', 'Hauptsitzung', 'modified', t(14, 4)), touch('a1', 'Explore', 'modified', t(14, 1))] }),
          e('CLAUDE.md', 'read', t(14, 6)),
          e('alt.cs', 'modified', t(9, 0), { currentSession: false }),
        ];

        const sent = [];
        const opened = [];
        const escapes = [];
        const lost = []; // onFocusLost (main.js: Fokus auf den Reiter „Dateien“)
        const panel = document.createElement('div');
        document.body.append(panel);
        const tab = createFilesTab(panel, {
          send: (type, fields) => sent.push([type, fields]),
          onOpen: request => opened.push(request),
          onEscape: ev => escapes.push(ev.key),
          onFocusLost: () => lost.push('reiter'),
        });
        const input = one(panel, 'files-search');
        const session = one(panel, 'files-session');
        const folder = one(panel, 'files-folder');
        const status = one(panel, 'files-status');
        const [sessionButton, folderButton] = byClass(panel, 'files-mode__button');
        const typeIn = text => { input.value = text; input.fire('input'); };
        const key = (k, x = {}) => input.fire('keydown', { key: k, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false,
          isComposing: false, repeat: false, ...x });
        const heads = root => byClass(root, 'files-group').filter(s => !s.hidden).map(s => one(s, 'files-group__label').textContent);
        const counts = root => byClass(root, 'files-group').filter(s => !s.hidden).map(s => { const c = one(s, 'wb-count'); return c.hidden ? '' : c.textContent; });
        const paths = root => byClass(root, 'file-row__path').map(p => p.textContent);
        const searches = () => sent.filter(m => m[0] === 'search');

        """;

    private static void Check(string body) =>
        JsModule.Load("files-tab.js", "workfile-list.js", "git-format.js", "icons.js").Check(FakeDom + body);

    // Kontextmenü: eine zweite Instanz des Reiters mit der Option fileMenu –
    // die erste (oben, ohne fileMenu) bleibt unberührt. Schein-fileMenu merkt show und closeIfDetached; contains → false.
    private const string MenuTab = """
        const shows = [];
        const detached = [];
        const fakeMenu = { show: (row, place) => { shows.push([row, place]); return true; },
          closeIfDetached: options => detached.push(options === undefined ? 'ohne' : options), contains: () => false };
        const terminal = document.createElement('textarea');
        document.body.append(terminal);
        const makeTab = fileMenu => {
          const p = document.createElement('div');
          document.body.append(p);
          const t = createFilesTab(p, {
            send: (type, fields) => sent.push([type, fields]),
            onOpen: request => opened.push(request),
            onEscape: ev => escapes.push(ev.key),
            onFocusLost: () => lost.push('reiter'),
            fileMenu,
          });
          const [s, f] = byClass(p, 'files-mode__button');
          const field = one(p, 'files-search');
          return { tab: t, panel: p, session: one(p, 'files-session'), folder: one(p, 'files-folder'), sessionButton: s,
            folderButton: f, input: field, typeIn: text => { field.value = text; field.fire('input'); } };
        };
        const mainOf = (root, rel) => one(byClass(root, 'file-row').find(r => one(r, 'file-row__path').textContent === rel), 'file-row__main');

        """;

    private static void CheckMenu(string body, params string[] extra) =>
        JsModule.Load(["files-tab.js", "workfile-list.js", "git-format.js", "icons.js", .. extra]).Check(FakeDom + MenuTab + body);

    [Fact]
    public void Gerüst_mit_Umschalter_Suchfeld_und_Statuszeile() => Check("""
        const mode = one(panel, 'files-mode');
        eq([mode.attrs.role, mode.attrs['aria-label']], ['group', 'Ansicht'], 'Umschalter als Gruppe');
        eq([sessionButton.tagName, sessionButton.textContent, sessionButton.attrs['aria-pressed'], folderButton.textContent,
            folderButton.attrs['aria-pressed']], ['BUTTON', 'In der Sitzung', 'true', 'Im Ordner', 'false'], 'Knöpfe');
        const label = byTag(panel, 'LABEL')[0];
        eq([input.tagName, input.attrs.role, input.attrs.placeholder, input.attrs.id, label.attrs.for, label.className,
            label.textContent], ['INPUT', 'searchbox', 'Sitzung filtern …', 'files-search-input', 'files-search-input',
            'visually-hidden', 'Sitzung filtern'], 'Suchfeld mit unsichtbarer Beschriftung');
        eq([status.attrs.role, status.hidden, folder.hidden, session.hidden], ['status', true, true, false], 'Start: In der Sitzung');
        eq(one(session, 'files-empty').textContent, 'Noch keine Dateien in dieser Sitzung.', 'Leersatz vor dem ersten files');
        eq(document.activeElement, null, 'Aufbau bewegt den Fokus nicht');
        """);

    [Fact]
    public void Liste_der_Sitzung_mit_Abschnitten_Klick_und_Aktionszeile() => Check("""
        tab.update(snap(files()));
        eq([heads(session), counts(session)], [['Zuletzt geändert', 'Geändert', 'Gelesen'], ['', '1', '1']], 'Abschnitte: Label und Zahl getrennt');
        eq(byClass(session, 'files-group__head').map(h => h.childNodes.map(n => n.className)), [['files-group__label', 'wb-count'], ['files-group__label', 'wb-count'], ['files-group__label', 'wb-count']], 'Kopf = [Label, Zahl]');
        eq(paths(session), ['docs\\plan.md', 'src\\Tracker.cs', 'alt.cs', 'CLAUDE.md'], 'Gruppen und Reihenfolge');
        eq(byClass(session, 'files-group__list').map(l => l.attrs.role), ['list', 'list', 'list'], 'Listen');
        const rows = byClass(session, 'file-row');
        eq(rows.map(r => r.attrs.role), ['listitem', 'listitem', 'listitem', 'listitem'], 'Einträge');
        const main = one(rows[1], 'file-row__main');
        eq([main.tagName, main.attrs.type, main.attrs.title, main.attrs['aria-label']],
           ['BUTTON', 'button', 'C:\\p\\src\\Tracker.cs\ngeändert · Hauptsitzung, Explore · 3 Zugriffe', 'geändert: src\\Tracker.cs'], 'Zeile als Knopf');
        const symbol = one(rows[1], 'file-row__symbol');
        eq([symbol.childNodes.map(n => n.className), symbol.textContent, symbol.attrs['aria-hidden'], symbol.dataset.kind],
           [['wb-icon wb-icon--small'], ICONS.changed, 'true', 'modified'], 'Symbol: .wb-icon aus ICONS, Art in data-kind');
        eq([one(rows[1], 'file-row__dir').textContent, one(rows[1], 'file-row__name').textContent, one(rows[1], 'file-row__meta').textContent],
           ['src\\', 'Tracker.cs', '+12 −3 · Haupt, Explore · 14:04 · 3×'], 'Pfad (Ordner und Name) und rechts die Angaben');
        eq([one(rows[1], 'file-row__add').textContent, one(rows[1], 'file-row__del').textContent], ['+12', '−3'], '+n −m getrennt gefärbt');
        eq([one(rows[3], 'file-row__meta').textContent, one(rows[3], 'file-row__symbol').textContent], ['Haupt · 14:06', ICONS.text], 'gelesen');
        eq([one(rows[0], 'file-row__symbol').textContent, one(rows[0], 'file-row__symbol').dataset.kind], [ICONS.added, 'created'], 'neu angelegt: added');
        eq([one(rows[2], 'file-tag').hidden, one(rows[2], 'file-tag').textContent, one(rows[0], 'file-tag').hidden],
           [false, 'frühere Sitzung', true], 'Abzeichen');
        eq([one(session, 'files-hint').textContent, one(session, 'files-empty').hidden],
           ['Per Shell (Bash, PowerShell) angelegte oder geänderte Dateien fehlen hier – „Im Ordner“ findet sie.', true], 'Hinweis');
        eq(one(session, 'file-actions'), undefined, 'keine Aktionszeile ohne aktive Zeile');

        main.fire('click', { detail: 1 });
        eq(opened.at(-1), { path: 'C:\\p\\src\\Tracker.cs', line: 12, query: null, changedInSession: true }, 'Klick öffnet nach 13.5');
        const actions = one(session, 'file-actions');
        eq([actions.parentNode === rows[1], rows[1].className.split(' ').includes('file-row--active'), actions.attrs.role],
           [true, true, 'group'], 'Aktionszeile unter der geklickten Zeile');
        const buttons = byClass(actions, 'file-action');
        eq(buttons.map(b => [b.textContent, b.hidden]), [['Im Editor öffnen', false], ['Im Explorer zeigen', false],
           ['Pfad kopieren', false], ['Relativen Pfad kopieren', false]], 'Aktionen');
        buttons[0].fire('click', { detail: 1 });
        eq(sent.at(-1), ['open-file', { path: 'C:\\p\\src\\Tracker.cs', line: 12 }], 'Im Editor öffnen');
        const n = sent.length;
        const enter = buttons[0].fire('keydown', { key: 'Enter', repeat: true });
        eq([sent.length, enter.prevented], [n, true], 'gehaltene Eingabetaste startet den Editor nicht noch einmal');
        buttons[1].fire('click', { detail: 1 });
        eq(sent.at(-1), ['reveal-file', { path: 'C:\\p\\src\\Tracker.cs' }], 'Im Explorer zeigen');
        buttons[2].fire('click', { detail: 1 });
        eq([sent.at(-1), buttons[2].textContent], [['clipboard-write', { text: 'C:\\p\\src\\Tracker.cs' }], 'Kopiert'], 'Pfad kopieren');
        advance(1500);
        eq(buttons[2].textContent, 'Pfad kopieren', 'nach 1,5 s wieder die Beschriftung');
        buttons[3].fire('click', { detail: 1 });
        eq(sent.at(-1), ['clipboard-write', { text: 'src\\Tracker.cs' }], 'Relativen Pfad kopieren');

        one(rows[0], 'file-row__main').focus();
        eq([actions.parentNode === rows[0], rows[1].className.split(' ').includes('file-row--active')], [true, false],
           'Fokus mit der Tastatur: die Aktionszeile wandert mit');
        tab.update(snap([...files(), e('x.md', 'modified', t(14, 9), { relPath: null, path: 'D:\\anders\\x.md' })], 2));
        one(byClass(session, 'file-row').find(r => one(r, 'file-row__path').textContent === 'D:\\anders\\x.md'), 'file-row__main').fire('click', { detail: 1 });
        eq(byClass(one(session, 'file-actions'), 'file-action')[3].hidden, true, 'ohne relativen Pfad kein „Relativen Pfad kopieren“');
        tab.update(snap(files(), 3));
        eq(one(session, 'file-actions'), undefined, 'aktive Zeile weg: Aktionszeile weg');
        """);

    [Fact]
    public void Filter_sofort_Leersätze_und_Esc_im_Feld() => Check("""
        tab.update(snap(files()));
        typeIn('.cs');
        eq([paths(session), heads(session), counts(session)], [['src\\Tracker.cs', 'alt.cs'], ['Zuletzt geändert', 'Geändert'], ['', '1']], 'Filter sofort, leere Abschnitte weg');
        eq(sent.length, 0, 'der Filter fragt den Host nicht');
        typeIn('zzz');
        eq([paths(session), one(session, 'files-empty').textContent, one(session, 'files-empty').hidden],
           [[], 'Keine Datei passt zum Filter.', false], 'Filter ohne Treffer');
        const esc = key('Escape');
        eq([input.value, esc.prevented, esc.stopped, escapes, paths(session).length], ['', true, true, [], 4],
           'Esc mit Text: leeren, nicht weiter an Seitenleiste und Dokument');
        const again = key('Escape');
        eq([escapes, again.stopped], [['Escape'], true], 'Esc im leeren Feld: onEscape (Schublade bzw. aktive Ansicht)');
        key('Escape', { shiftKey: true });
        key('Escape', { isComposing: true });
        eq(escapes.length, 1, 'Umschalt+Esc und Esc in einer IME-Komposition nicht');
        """);

    [Fact]
    public void Abgleich_ohne_Neubau_Fokus_bleibt_und_alte_Version_verworfen() => Check("""
        tab.update(snap(files(), 5));
        const nodes = byClass(session, 'file-row');
        tab.update(snap([e('neu.md', 'created', t(15, 0))], 5));
        eq(paths(session).length, 4, 'gleiche Version verworfen');
        tab.update(snap([e('neu.md', 'created', t(15, 0))], 4));
        eq(paths(session).length, 4, 'ältere Version verworfen');
        const later = files();
        later[3] = e('alt.cs', 'modified', t(14, 8), { added: 1, removed: 1 });   // jetzt in der laufenden Sitzung geändert
        const focused = one(nodes[2], 'file-row__main');
        focused.focus();
        moves = 0;
        tab.update(snap(later, 6));
        const after = byClass(session, 'file-row');
        eq(paths(session), ['alt.cs', 'docs\\plan.md', 'src\\Tracker.cs', 'CLAUDE.md'], 'neu geordnet');
        eq([after.includes(nodes[0]), after.includes(nodes[1]), after.includes(nodes[2]), after.includes(nodes[3]), moves],
           [true, true, true, true, 1], 'dieselben Knoten, nur der eine verschoben');
        eq([document.activeElement === focused, one(nodes[2], 'file-actions') !== undefined], [true, true],
           'der verschobene Knopf mit dem Fokus bekommt ihn zurück, die Aktionszeile bleibt bei ihm');
        eq(one(nodes[2], 'file-row__meta').textContent, '+1 −1 · Haupt · 14:08', 'Inhalt nachgezogen');
        eq([tab.hasChanges('c:/P/SRC/tracker.cs'), tab.hasChanges('C:\\p\\CLAUDE.md'), tab.hasChanges('C:\\p\\fehlt.md'),
            tab.hasChanges(null)], [true, false, false, false], 'hasChanges über pathKey');

        session.clientHeight = 300;
        session.fire('pointerenter');
        const third = files();
        third[2] = e('CLAUDE.md', 'modified', t(15, 1), { added: 2 });
        tab.update(snap([...third, e('frisch.md', 'created', t(15, 2))], 7));
        eq(paths(session), ['alt.cs', 'docs\\plan.md', 'src\\Tracker.cs', 'frisch.md', 'CLAUDE.md'],
           'Maus über der Liste: alte Stellen bleiben, Neues ans Ende seiner Gruppe');
        eq([heads(session), counts(session)], [['Zuletzt geändert', 'Gelesen'], ['', '1']], 'Köpfe zählen, was zu sehen ist');
        session.fire('pointerleave');
        eq(paths(session), ['frisch.md', 'CLAUDE.md', 'docs\\plan.md', 'src\\Tracker.cs', 'alt.cs'], 'Maus weg: sofort neu geordnet');
        typeIn('.cs');
        session.fire('pointerenter');
        typeIn('');
        eq(paths(session), ['frisch.md', 'CLAUDE.md', 'docs\\plan.md', 'src\\Tracker.cs', 'alt.cs'],
           'ein neuer Filter ordnet auch unter der Maus sofort (das ist eine Eingabe des Nutzers)');
        session.clientHeight = 0;
        tab.update(snap([e('später.md', 'created', t(16, 0)), ...third], 8));
        eq(paths(session)[0], 'später.md', 'ausgeblendete Liste (kein pointerleave mehr) gilt nicht als „Maus darüber“');
        """);

    [Fact]
    public void Ordnersuche_mit_Pause_Treffern_Statuszeile_und_Klickzielen() => Check("""
        tab.update(snap([e('src\\Probe.cs', 'modified', t(14, 0), { line: 3 })]));
        typeIn('probe');
        folderButton.fire('click', { detail: 1 });
        eq([sessionButton.attrs['aria-pressed'], folderButton.attrs['aria-pressed'], input.value, input.attrs.placeholder,
            byTag(panel, 'LABEL')[0].textContent], ['false', 'true', '', 'Im Ordner suchen …', 'Im Ordner suchen'], 'Umschalten: eigener Text');
        eq([session.hidden, folder.hidden, status.hidden, one(status, 'files-status__text').textContent],
           [true, false, false, 'Dateinamen und Inhalte im Arbeitsordner durchsuchen (.gitignore gilt).'], 'Ordner, Statuszeile');
        typeIn('runbook');
        advance(249);
        eq(searches().length, 0, 'Tipp-Pause');
        advance(1);
        eq([searches(), status.dataset.state, one(status, 'files-status__text').textContent],
           [[['search', { id: 1, query: 'runbook' }]], 'running', 'Suche … 0 Dateien durchsucht'], 'eine Anfrage nach 250 ms');
        const release = { path: 'C:\\p\\docs\\runbooks\\release.md', relPath: 'docs\\runbooks\\release.md', inSession: false };
        tab.results({ id: 1, names: [{ ...release, nameRank: 1, hitCount: 0, hits: [] }],
          content: [{ path: 'C:\\p\\src\\Probe.cs', relPath: 'src\\Probe.cs', inSession: true, nameRank: 0, hitCount: 2,
                      hits: [{ line: 40, snippet: '// das runbook <b>', matchStart: 7, matchLength: 7 }, { line: 41, snippet: 'Runbook', matchStart: 0, matchLength: 7 }] },
                    { ...release, nameRank: 0, hitCount: 1, hits: [{ line: 3, snippet: 'Runbook für …', matchStart: 0, matchLength: 7 }] }],
          done: true, truncated: false, scanned: 3, error: null });
        eq([heads(folder), counts(folder)], [['Dateinamen', 'Im Inhalt'], ['1', '2']], 'Gruppen mit Zahl der Dateien (Label und Zahl getrennt)');
        eq(paths(folder), ['docs\\runbooks\\release.md', 'src\\Probe.cs', 'docs\\runbooks\\release.md'], 'Pfade');
        const [nameRow, probe] = byClass(folder, 'file-row');
        eq([one(nameRow, 'file-tag').hidden, one(probe, 'file-tag').hidden, one(probe, 'file-tag').textContent, one(probe, 'file-row__meta').textContent],
           [true, false, 'Sitzung', '2 Treffer'], 'Abzeichen „Sitzung“ und Zahl der Treffer');
        const hits = byClass(probe, 'file-hit');
        eq([hits.map(h => h.tagName), hits.map(h => h.textContent)], [['BUTTON', 'BUTTON'], ['40: // das runbook <b>', '41: Runbook']], 'Trefferzeilen als Text');
        eq([byTag(probe, 'MARK').map(m => [m.className, m.textContent]), byTag(probe, 'B').length],
           [[['file-match', 'runbook'], ['file-match', 'Runbook']], 0], 'Hervorhebung als mark, Markup aus dem Ausschnitt bleibt Text');
        eq([status.dataset.state, one(status, 'files-status__text').textContent], ['done', '3 Dateien durchsucht.'], 'fertig');

        one(nameRow, 'file-row__main').fire('click', { detail: 1 });
        eq(opened.at(-1), { path: 'C:\\p\\docs\\runbooks\\release.md', line: 1, query: null, changedInSession: false }, 'Namenstreffer');
        one(probe, 'file-row__main').fire('click', { detail: 1 });
        eq(opened.at(-1), { path: 'C:\\p\\src\\Probe.cs', line: 40, query: 'runbook', changedInSession: true }, 'Inhaltsdatei: erste Trefferzeile, Suchtext');
        hits[1].fire('click', { detail: 1 });
        eq(opened.at(-1), { path: 'C:\\p\\src\\Probe.cs', line: 41, query: 'runbook', changedInSession: true }, 'Treffer: seine Zeile');

        typeIn('probe');
        key('Enter');
        eq([searches().at(-1), heads(folder)], [['search', { id: 2, query: 'probe' }], []], 'Enter sucht sofort, alte Treffer weg');
        tab.results({ id: 1, names: [{ ...release, nameRank: 2, hitCount: 0, hits: [] }], content: [], done: true, truncated: false, scanned: 9, error: null });
        eq(heads(folder), [], 'Antwort einer alten Anfrage verworfen');
        tab.results({ id: 2, names: [], content: [], done: true, truncated: false, scanned: 3, error: null });
        eq([status.dataset.state, one(status, 'files-status__text').textContent], ['none', 'Keine Treffer für „probe“.'], 'ohne Treffer');
        const esc = key('Escape');
        eq([input.value, searches().at(-1), esc.stopped, escapes, status.dataset.state], ['', ['search', { id: 3, query: '' }], true, [], 'idle'],
           'Esc mit Text: leeren und abbrechen');
        typeIn('x');
        advance(250);
        tab.results({ id: 4, names: [], content: [], done: true, truncated: false, scanned: 0, error: 'Arbeitsordner nicht lesbar.' });
        eq([status.dataset.state, one(status, 'files-status__text').textContent, one(status, 'files-status__symbol').textContent,
            one(status, 'files-status__symbol').childNodes.map(n => n.className), one(status, 'files-status__symbol').hidden],
           ['error', 'Arbeitsordner nicht lesbar.', ICONS.error, ['wb-icon wb-icon--small'], false], 'Fehler mit Symbol aus ICONS, Satz des Hosts');
        sessionButton.fire('click', { detail: 1 });
        eq([input.value, input.attrs.placeholder, status.hidden, session.hidden, folder.hidden], ['probe', 'Sitzung filtern …', true, false, true],
           'zurück: Text der Sitzung');
        """);

    // Verschwindet die Zeile, in der der Fokus liegt (auch auf
    // einem Knopf der Aktionszeile), fällt er nicht ins Nichts – auf die nächste Zeile, sonst die vorige, sonst
    // onFocusLost (der Reiter „Dateien“), nie ins Terminal.
    [Fact]
    public void Fokus_einer_verschwundenen_Zeile_geht_auf_die_nächste_sonst_auf_den_Reiter() => Check("""
        tab.update(snap(files()));
        const rows = byClass(session, 'file-row');
        eq(paths(session), ['docs\\plan.md', 'src\\Tracker.cs', 'alt.cs', 'CLAUDE.md'], 'Ausgangslage');
        one(rows[1], 'file-row__main').fire('click', { detail: 1 });
        byClass(one(session, 'file-actions'), 'file-action')[0].focus();
        const [plan, tracker, claude, alt] = files();
        tab.update(snap([plan, claude, alt], 2));
        eq([document.activeElement === one(rows[2], 'file-row__main'), one(rows[2], 'file-actions') !== undefined, lost],
           [true, true, []], 'Fokus auf der Aktionszeile, Zeile weg: auf die nächste Zeile (sie wird aktiv)');
        tab.update(snap([plan, claude], 3));
        eq(document.activeElement === one(rows[3], 'file-row__main'), true, 'nächste Zeile auch über die Gruppe hinweg');
        tab.update(snap([plan], 4));
        eq(document.activeElement === one(rows[0], 'file-row__main'), true, 'letzte Zeile weg: auf die vorige');
        tab.update(snap([], 5));
        eq([lost, document.activeElement === document.body], [['reiter'], true], 'keine Zeile mehr: onFocusLost');
        input.focus();
        tab.update(snap(files(), 6));
        tab.update(snap([], 7));
        eq([lost.length, document.activeElement === input], [1, true], 'Fokus außerhalb der Liste: nichts');
        """);

    // Ein Mausklick auf „Im Ordner“ zeigt die Absicht „suchen“ – Fokus ins Feld, Text
    // markiert (wie Strg+Umschalt+F). Mit der Tastatur (Klick mit detail 0) und auf „In der Sitzung“ bleibt der Fokus,
    // wo er ist (2a-F11).
    [Fact]
    public void Mausklick_auf_Im_Ordner_legt_den_Fokus_ins_Suchfeld() => Check("""
        const terminal = document.createElement('textarea');
        terminal.focus();
        folderButton.fire('click', { detail: 0 });
        eq([folderButton.attrs['aria-pressed'], document.activeElement === terminal, input.selected], ['true', true, false],
           'Eingabe- oder Leertaste: umgeschaltet, Fokus bleibt');
        sessionButton.fire('click', { detail: 1 });
        eq([sessionButton.attrs['aria-pressed'], document.activeElement === terminal], ['true', true], '„In der Sitzung“ per Maus: Fokus bleibt');
        folderButton.fire('click', { detail: 1 });
        eq([document.activeElement === input, input.selected, input.attrs.placeholder], [true, true, 'Im Ordner suchen …'],
           'Mausklick auf „Im Ordner“: Fokus ins Feld, Text markiert');
        input.selected = false;
        terminal.focus();
        folderButton.fire('click', { detail: 1 });
        eq([document.activeElement === input, input.selected], [true, true], 'auch wenn „Im Ordner“ schon gewählt ist');
        """);

    // Lag der Fokus im Teil, den der Umschalter verbirgt (Treffer der Ordnersuche, Zeile der
    // Sitzung), geht er auf den gedrückten Umschalter (wie selectTab in sidebar.js) – sonst sähe der Wächter „nirgends“
    // und legte ihn ins Terminal. Liegt er woanders, bleibt er dort (2a-F11).
    [Fact]
    public void Umschalter_holt_den_Fokus_aus_dem_verborgenen_Teil() => Check("""
        tab.update(snap(files()));
        folderButton.fire('click', { detail: 1 });
        typeIn('runbook');
        advance(250);
        tab.results({ id: 1, names: [], content: [{ path: 'C:\\p\\src\\Probe.cs', relPath: 'src\\Probe.cs', inSession: false,
          nameRank: 0, hitCount: 1, hits: [{ line: 40, snippet: 'runbook', matchStart: 0, matchLength: 7 }] }],
          done: true, truncated: false, scanned: 1, error: null });
        byClass(folder, 'file-hit')[0].focus();
        sessionButton.fire('click', { detail: 1 });
        eq([folder.hidden, document.activeElement === sessionButton], [true, true], 'Treffer verborgen: Fokus auf „In der Sitzung“');
        one(byClass(session, 'file-row')[0], 'file-row__main').focus();
        folderButton.fire('click', { detail: 0 });
        eq([session.hidden, document.activeElement === folderButton], [true, true], 'Zeile der Sitzung verborgen: Fokus auf „Im Ordner“');
        const terminal = document.createElement('textarea');
        terminal.focus();
        sessionButton.fire('click', { detail: 1 });
        eq(document.activeElement === terminal, true, 'Fokus außerhalb: bleibt');
        """);

    [Fact]
    public void Strg_Umschalt_F_fokussiert_das_Suchfeld_Im_Ordner() => Check("""
        typeIn('plan');
        tab.focusSearch();
        eq([folderButton.attrs['aria-pressed'], folder.hidden, document.activeElement === input, input.selected],
           ['true', false, true, true], 'auf „Im Ordner“, Fokus im Feld, Text markiert');
        typeIn('runbook');
        tab.focusSearch();
        eq([input.value, input.selected], ['runbook', true], 'zweites Mal: Text bleibt, markiert');
        """);

    // Rechtsklick auf eine Zeile der Sitzung zeigt die
    // Aktionen der Zeile – ohne Fokuswechsel, ohne aktive Zeile, ohne Vorschau. Überschriften, Aktionszeile und Leerraum
    // öffnen nichts (und kein Menü des Browsers).
    [Fact]
    public void Rechtsklick_auf_eine_Datei_der_Sitzung_öffnet_das_Menü_ohne_Vorschau() => CheckMenu("""
        const m = makeTab(fakeMenu);
        m.tab.update(snap([e('src\\a.cs', 'modified', t(14, 4), { line: 7 }), e('CLAUDE.md', 'read', t(14, 6))]));
        const mainA = mainOf(m.session, 'src\\a.cs');
        const rowA = mainA.parentNode;
        terminal.focus();
        eq(bubble(mainA, 'mousedown', { button: 2 }).prevented, true, 'rechte Taste auf der Zeile: kein Fokuswechsel (P4)');
        const cm = bubble(mainA, 'contextmenu', { clientX: 30, clientY: 40 });
        eq([cm.prevented, shows.length], [true, 1], 'Rechtsklick: kein Browsermenü, ein show');
        const [row, place] = shows[0];
        eq(row, { list: 'workfiles', path: 'C:\\p\\src\\a.cs', relPath: 'src\\a.cs', line: 7 }, 'Zeile nach Vertrag (line wie die Aktionszeile)');
        eq([place.anchor === mainA, place.via, place.point, place.restore === terminal, place.key, typeof place.fallback],
           [true, 'pointer', { x: 30, y: 40 }, true, null, 'function'], 'Anker = Knopf der Zeile, Lage am Punkt, Fokus vorher im Terminal');
        eq([opened, rowA.className, one(m.session, 'file-actions'), document.activeElement === terminal], [[], 'file-row', undefined, true],
           'kein onOpen, keine aktive Zeile, Fokus bleibt');
        const head = one(m.session, 'files-group__head');
        const onHead = bubble(head, 'contextmenu', { clientX: 5, clientY: 5 });
        eq([onHead.prevented, shows.length, bubble(head, 'mousedown', { button: 2 }).prevented], [true, 1, false],
           'Gruppenüberschrift: kein Browsermenü, kein show, rechte Taste unberührt');
        eq([bubble(m.session, 'contextmenu', {}).prevented, shows.length], [true, 1], 'Leerraum der Liste: nichts');
        mainA.fire('click', { detail: 1 });
        const action = byClass(one(m.session, 'file-actions'), 'file-action')[0];
        eq([bubble(action, 'contextmenu', {}).prevented, shows.length, bubble(action, 'mousedown', { button: 2 }).prevented], [true, 1, false],
           'Aktionszeile: kein show (nur Zeilenknöpfe)');
        // Tastatur: Kontextmenütaste und Umschalt+F10 auf dem Knopf der Zeile.
        const mainC = mainOf(m.session, 'CLAUDE.md');
        mainC.focus();
        const k = bubble(mainC, 'keydown', { key: 'ContextMenu', code: 'ContextMenu' });
        eq([k.prevented, k.stopped, shows.length, shows[1][0], shows[1][1].via, shows[1][1].anchor === mainC, shows[1][1].restore === mainC],
           [true, true, 2, { list: 'workfiles', path: 'C:\\p\\CLAUDE.md', relPath: 'CLAUDE.md', line: 1 }, 'keyboard', true, true],
           'Kontextmenütaste: show an der Zeile, Fokus zurück auf ihren Knopf');
        bubble(mainC, 'keydown', { key: 'F10', code: 'F10', shiftKey: true });
        eq([shows.length, shows[2][1].via], [3, 'keyboard'], 'Umschalt+F10');
        eq(bubble(mainC, 'keydown', { key: 'Enter', code: 'Enter', repeat: true }).stopped, false, 'andere Tasten: unberührt');
        // Jede Zeichnung der Liste prüft das Menü (neue Daten, Filter).
        detached.length = 0;
        m.tab.update(snap([e('src\\a.cs', 'modified', t(14, 4), { line: 7 })], 2));
        m.typeIn('zzz');
        eq(detached, ['ohne', 'ohne'], 'closeIfDetached am Ende jedes Zeichnens');
        // Ohne fileMenu: wie bisher, ein Rechtsklick öffnet nichts und verhindert nichts.
        tab.update(snap(files()));
        const plain = mainOf(session, 'src\\Tracker.cs');
        eq([bubble(plain, 'contextmenu', {}).prevented, bubble(plain, 'mousedown', { button: 2 }).prevented], [false, false], 'ohne fileMenu: nichts');
        """);

    // Ordnersuche – Namenstreffer Zeile 1, Inhaltsdatei ihre erste Trefferzeile (wie der Klick), Inhaltstreffer
    // seine Zeile mit seinem Knopf als Anker; Umschalten „In der Sitzung | Im Ordner“ zeichnet und prüft das Menü.
    [Fact]
    public void Kontextmenütaste_in_der_Ordnersuche() => CheckMenu("""
        const m = makeTab(fakeMenu);
        m.folderButton.fire('click', { detail: 1 });
        m.typeIn('probe');
        advance(250);
        m.tab.results({ id: 1, names: [{ path: 'C:\\p\\docs\\probe.md', relPath: 'docs\\probe.md', inSession: false, nameRank: 1, hitCount: 0, hits: [] }],
          content: [{ path: 'C:\\p\\src\\Probe.cs', relPath: 'src\\Probe.cs', inSession: true, nameRank: 0, hitCount: 2,
                      hits: [{ line: 4, snippet: 'probe()', matchStart: 0, matchLength: 5 }, { line: 7, snippet: 'Probe', matchStart: 0, matchLength: 5 }] }],
          done: true, truncated: false, scanned: 2, error: null });
        const [nameRow, contentRow] = byClass(m.folder, 'file-row');
        const nameMain = one(nameRow, 'file-row__main');
        const contentMain = one(contentRow, 'file-row__main');
        const hits = byClass(contentRow, 'file-hit');
        const menuKey = node => { node.focus(); return bubble(node, 'keydown', { key: 'ContextMenu', code: 'ContextMenu' }); };
        eq(menuKey(nameMain).prevented, true, 'Taste auf dem Namenstreffer verhindert');
        eq(shows.at(-1)[0], { list: 'folder', path: 'C:\\p\\docs\\probe.md', relPath: 'docs\\probe.md', line: 1 }, 'Namenstreffer: Zeile 1');
        menuKey(contentMain);
        eq(shows.at(-1)[0], { list: 'folder', path: 'C:\\p\\src\\Probe.cs', relPath: 'src\\Probe.cs', line: 4 }, 'Inhaltsdatei: erste Trefferzeile');
        menuKey(hits[1]);
        const [row, place] = shows.at(-1);
        eq(row, { list: 'folder', path: 'C:\\p\\src\\Probe.cs', relPath: 'src\\Probe.cs', line: 7 }, 'Inhaltstreffer: seine Zeile');
        eq([place.anchor === hits[1], place.restore === hits[1], place.via, place.point, typeof place.fallback], [true, true, 'keyboard', null, 'function'],
           'Anker und Rückgabe: der Knopf des Treffers');
        eq([bubble(hits[0], 'mousedown', { button: 2 }).prevented, bubble(hits[0], 'contextmenu', { clientX: 9, clientY: 9 }).prevented,
            shows.at(-1)[0].line, shows.at(-1)[1].via], [true, true, 4, 'pointer'], 'Rechtsklick auf einen Treffer');
        const n = shows.length;
        eq([bubble(one(m.folder, 'files-group__head'), 'contextmenu', {}).prevented, bubble(one(contentRow, 'file-hits'), 'contextmenu', {}).prevented,
            shows.length], [true, true, n], 'Überschrift und Rand der Treffer: nichts');
        eq([opened, sent.filter(x => x[0] !== 'search')], [[], []], 'kein onOpen, nichts an den Host');
        detached.length = 0;
        m.sessionButton.fire('click', { detail: 1 });
        m.folderButton.fire('click', { detail: 0 });
        eq(detached, ['ohne', 'ohne'], 'Umschalten zeichnet und prüft das Menü (beide Richtungen)');
        """);

    // neue Daten des Hosts bei offenem Menü – neu geordnet: das Menü wirkt auf die
    // festgehaltene Zeile; Zeile weg: Menü zu, nie eine Aktion auf eine andere Datei, Fokus nie ins Nichts.
    [Fact]
    public void Neue_Daten_bei_offenem_Menü() => CheckMenu("""
        const closed = [];
        const menu = createContextMenu({ id: 'file-menu', label: 'Aktionen der Datei', doc: document, win: null,
          canRestore: node => node !== terminal, onClosed: tr => closed.push(tr ? tr.type : 'ohne') });
        const m = makeTab(createFileMenu({ menu, send: (type, fields) => sent.push([type, fields]) }));
        const menuRoot = document.body.childNodes.find(node => node.attrs && node.attrs.id === 'file-menu');
        const A = (line, last) => e('src\\a.cs', 'modified', last, { line });
        const B = last => e('docs\\b.md', 'created', last);
        m.tab.update(snap([A(3, t(14, 5)), B(t(14, 2))], 1));
        eq(paths(m.session), ['src\\a.cs', 'docs\\b.md'], 'Ausgangslage: A vor B');
        const mainA = mainOf(m.session, 'src\\a.cs');
        terminal.focus();
        bubble(mainA, 'mousedown', { button: 2 });
        bubble(mainA, 'contextmenu', { clientX: 30, clientY: 40 });
        eq([menuRoot.hidden, mainA.getAttribute('data-menu-open'), document.activeElement.parentNode === menuRoot], [false, 'true', true],
           'Rechtsklick auf A: offen, A markiert, Fokus im Menü');
        m.tab.update(snap([B(t(14, 10)), A(9, t(14, 1))], 2));
        // Seit Task 5 Step 0 a hält die Liste ihre Anordnung, solange das Menü an einer ihrer Zeilen offen ist.
        eq([paths(m.session), menuRoot.hidden, mainOf(m.session, 'src\\a.cs') === mainA, mainA.getAttribute('data-menu-open')],
           [['src\\a.cs', 'docs\\b.md'], false, true, 'true'], 'neue Daten (A jetzt Zeile 9, B neuer): Anordnung gehalten, offen, A markiert');
        const editor = walk(menuRoot, node => node.tagName === 'BUTTON' && node.textContent === 'Im Editor öffnen')[0];
        editor.fire('click', { detail: 1 });
        eq([sent.at(-1), menuRoot.hidden, closed], [['open-file', { path: 'C:\\p\\src\\a.cs', line: 3 }], true, ['click']],
           '„Im Editor öffnen“ wirkt auf die festgehaltene Zeile (Zeile 3)');
        eq(paths(m.session), ['docs\\b.md', 'src\\a.cs'], 'Menü zu (Maus nicht über der Liste): neu geordnet');

        mainA.focus();
        bubble(mainA, 'keydown', { key: 'ContextMenu', code: 'ContextMenu' });
        fireDoc('keyup', { key: 'ContextMenu', code: 'ContextMenu', target: document.activeElement });
        eq([menuRoot.hidden, document.activeElement.parentNode === menuRoot], [false, true], 'Kontextmenütaste auf A: offen');
        let n = sent.length;
        m.tab.update(snap([B(t(14, 10))], 3));
        eq([menuRoot.hidden, sent.length, document.activeElement === mainOf(m.session, 'docs\\b.md'), mainA.getAttribute('data-menu-open'), closed],
           [true, n, true, null, ['click']], 'A weg: zu, nichts gesendet, Fokus auf B (nächste Zeile der Anordnung beim Öffnen)');

        terminal.focus();
        const mainB = mainOf(m.session, 'docs\\b.md');
        bubble(mainB, 'mousedown', { button: 2 });
        bubble(mainB, 'contextmenu', { clientX: 30, clientY: 40 });
        eq(menuRoot.hidden, false, 'Fokus im Terminal, Rechtsklick auf B: offen');
        n = sent.length;
        m.tab.update(snap([], 4));
        eq([menuRoot.hidden, closed, sent.length, lost], [true, ['click', 'ohne'], n, []],
           'Liste leer: zu, Fokus über onClosed ohne Auslöser zurück (Terminal), nichts gesendet');
        """, "context-menu.js", "file-menu.js");

    // Solange das Kontextmenü an einer Zeile offen
    // ist, halten Sitzungsliste und Ordnersuche ihre Anordnung wie unter der Maus – fährt die Maus ins Menü (pointerleave),
    // wandert die markierte Zeile nicht unter dem Menü. Schließt es, ordnen sie neu wie nach pointerleave; ist die Maus
    // noch über der Liste, erst beim Verlassen.
    [Fact]
    public void Anordnung_bleibt_solange_das_Menü_offen_ist() => CheckMenu("""
        const closed = [];
        const menu = createContextMenu({ id: 'file-menu', label: 'Aktionen der Datei', doc: document, win: null,
          canRestore: node => node !== terminal, onClosed: tr => closed.push(tr ? tr.type : 'ohne') });
        const m = makeTab(createFileMenu({ menu, send: (type, fields) => sent.push([type, fields]) }));
        const menuRoot = document.body.childNodes.find(node => node.attrs && node.attrs.id === 'file-menu');
        const escape = () => bubble(document.activeElement, 'keydown', { key: 'Escape', code: 'Escape' });
        const A = last => e('src\\a.cs', 'modified', last);
        const B = last => e('docs\\b.md', 'created', last);

        // In der Sitzung: Rechtsklick auf A, Maus ins Menü (pointerleave), neue Daten mit B vorn.
        m.tab.update(snap([A(t(14, 5)), B(t(14, 2))], 1));
        eq(paths(m.session), ['src\\a.cs', 'docs\\b.md'], 'Ausgangslage: A vor B');
        const mainA = mainOf(m.session, 'src\\a.cs');
        m.session.clientHeight = 300;
        m.session.fire('pointerenter');
        terminal.focus();
        bubble(mainA, 'mousedown', { button: 2 });
        bubble(mainA, 'contextmenu', { clientX: 30, clientY: 40 });
        m.session.fire('pointerleave');
        eq([menuRoot.hidden, paths(m.session)], [false, ['src\\a.cs', 'docs\\b.md']], 'Maus ins Menü: offen, Anordnung bleibt');
        m.tab.update(snap([B(t(14, 10)), A(t(14, 1))], 2));
        eq([paths(m.session), menuRoot.hidden, mainA.getAttribute('data-menu-open')], [['src\\a.cs', 'docs\\b.md'], false, 'true'],
           'neue Daten bei offenem Menü: Anordnung gehalten, A bleibt markiert unter dem Menü');
        escape();
        eq([menuRoot.hidden, paths(m.session), closed], [true, ['docs\\b.md', 'src\\a.cs'], ['keydown']],
           'Menü zu, Maus draußen: sofort neu geordnet (wie nach pointerleave)');

        // Maus bleibt über der Liste: nach dem Schließen gilt weiter „unter der Maus“.
        m.session.fire('pointerenter');
        const mainB = mainOf(m.session, 'docs\\b.md');
        bubble(mainB, 'contextmenu', { clientX: 30, clientY: 40 });
        m.tab.update(snap([A(t(14, 11)), B(t(14, 10))], 3));
        eq(paths(m.session), ['docs\\b.md', 'src\\a.cs'], 'Menü offen, Maus über der Liste: gehalten');
        escape();
        eq([menuRoot.hidden, paths(m.session)], [true, ['docs\\b.md', 'src\\a.cs']], 'Menü zu, Maus noch über der Liste: Anordnung bleibt');
        m.session.fire('pointerleave');
        eq(paths(m.session), ['src\\a.cs', 'docs\\b.md'], 'Maus weg: neu geordnet');

        // Im Ordner: Treffer nach Rang; ein neuer Treffer mit höherem Rang bei offenem Menü kommt ans Ende.
        const name = (rel, rank) => ({ path: 'C:\\p\\' + rel, relPath: rel, inSession: false, nameRank: rank, hitCount: 0, hits: [] });
        m.folderButton.fire('click', { detail: 0 });
        m.typeIn('probe');
        advance(250);
        m.tab.results({ id: 1, names: [name('b\\probe.md', 1)], content: [], done: false, truncated: false, scanned: 1, error: null });
        m.folder.clientHeight = 300;
        m.folder.fire('pointerenter');
        bubble(mainOf(m.folder, 'b\\probe.md'), 'contextmenu', { clientX: 30, clientY: 40 });
        m.folder.fire('pointerleave');
        m.tab.results({ id: 1, names: [name('a\\probe.cs', 5)], content: [], done: true, truncated: false, scanned: 2, error: null });
        eq([menuRoot.hidden, paths(m.folder)], [false, ['b\\probe.md', 'a\\probe.cs']],
           'Ordnersuche: Menü offen, Maus im Menü, neuer Treffer mit höherem Rang: Anordnung gehalten, Neues ans Ende');
        escape();
        eq([menuRoot.hidden, paths(m.folder)], [true, ['a\\probe.cs', 'b\\probe.md']], 'Menü zu: nach Rang neu geordnet');
        """, "context-menu.js", "file-menu.js");

    // Verschwindet beim Zeichnen neuer Treffer der Knopf
    // mit dem Fokus, fällt der Fokus nicht ins Nichts (der Wächter legte ihn sonst ins Terminal): derselbe Treffer (gleiche
    // Zeile) neu gezeichnet → sein neuer Knopf; Treffer weg → die Zeile seiner Datei; Zeilen weg → die nächste, sonst die
    // vorige, sonst onFocusLost (main.js: Reiter „Dateien“) – wie refocusAfterLoss in workfile-list.js.
    [Fact]
    public void Fokus_eines_verschwundenen_Treffers_geht_nicht_ins_Nichts() => Check("""
        folderButton.fire('click', { detail: 0 });
        typeIn('probe');
        advance(250);
        const content = (rel, lines) => ({ path: 'C:\\p\\' + rel, relPath: rel, inSession: false, nameRank: 0, hitCount: lines.length,
          hits: lines.map(line => ({ line, snippet: 'probe ' + line, matchStart: 0, matchLength: 5 })) });
        const rowOf = rel => byClass(folder, 'file-row').find(r => one(r, 'file-row__path').textContent === rel);
        const hitOf = (rel, line) => byClass(rowOf(rel), 'file-hit').find(h => h.textContent.startsWith(line + ': '));
        tab.results({ id: 1, names: [], content: [content('a.cs', [3, 7]), content('b.cs', [2])], done: false, truncated: false, scanned: 2, error: null });
        const old = hitOf('a.cs', 7);
        old.focus();
        tab.results({ id: 1, names: [], content: [content('a.cs', [3, 5, 7])], done: false, truncated: false, scanned: 3, error: null });
        const fresh = hitOf('a.cs', 7);
        eq([fresh !== old, document.activeElement === fresh, lost], [true, true, []],
           'Treffer neu gezeichnet (weitere Treffer der Datei): Fokus auf seinen neuen Knopf (gleiche Zeile)');
        tab.results({ id: 1, names: [], content: [content('a.cs', [3])], done: true, truncated: false, scanned: 3, error: null });
        eq([document.activeElement === one(rowOf('a.cs'), 'file-row__main'), lost], [true, []], 'Treffer weg: auf die Zeile seiner Datei');
        one(rowOf('b.cs'), 'file-row__main').focus();
        typeIn('anders');
        advance(250);
        eq([byClass(folder, 'file-row').length, lost], [0, ['reiter']], 'neue Suche, alle Zeilen weg: onFocusLost (Reiter), nie ins Nichts');
        """);

    [Fact]
    public void Dateien_englisch() => JsModule.LoadWithQuery("?lang=en", "files-tab.js", "workfile-list.js", "git-format.js", "icons.js").Check(FakeDom + """
        const mode = one(panel, 'files-mode');
        const label = byTag(panel, 'LABEL')[0];
        eq([mode.attrs['aria-label'], sessionButton.textContent, folderButton.textContent], ['View', 'In session', 'In folder'], 'Umschalter');
        eq([input.attrs.placeholder, label.textContent], ['Filter session…', 'Filter session'], 'Sitzung: Feld');
        folderButton.fire('click', { detail: 1 });
        eq([input.attrs.placeholder, label.textContent], ['Search in folder…', 'Search in folder'], 'Ordner: Feld');
        eq(one(status, 'files-status__text').textContent, 'Search file names and contents in the working folder (.gitignore applies).', 'Statuszeile');
        typeIn('runbook');
        advance(250);
        eq(one(status, 'files-status__text').textContent, 'Searching… 0 files searched', 'läuft');
        tab.results({ id: 1, names: [], content: [{ path: 'C:\\p\\src\\Probe.cs', relPath: 'src\\Probe.cs', inSession: true, nameRank: 0, hitCount: 2,
          hits: [{ line: 40, snippet: '// das runbook', matchStart: 7, matchLength: 7 }, { line: 41, snippet: 'Runbook', matchStart: 0, matchLength: 7 }] },
          { path: 'C:\\p\\docs\\r.md', relPath: 'docs\\r.md', inSession: false, nameRank: 0, hitCount: 1, hits: [{ line: 3, snippet: 'Runbook', matchStart: 0, matchLength: 7 }] }],
          done: true, truncated: false, scanned: 3, error: null });
        tab.results({ id: 1, names: [{ path: 'C:\\p\\runbook.md', relPath: 'runbook.md', inSession: false, nameRank: 1, hitCount: 0, hits: [] }],
          content: [], done: true, truncated: false, scanned: 3, error: null });
        eq([heads(folder), counts(folder)], [['File names', 'In contents'], ['1', '2']], 'Gruppen');
        const probe = byClass(folder, 'file-row').find(r => one(r, 'file-row__path').textContent === 'src\\Probe.cs');
        eq([one(probe, 'file-tag').textContent, one(probe, 'file-row__meta').textContent], ['Session', '2 matches'], 'Abzeichen und Zahl');
        const hits = byClass(probe, 'file-hit');
        eq(hits.map(h => h.attrs.title), ['Open line 40', 'Open line 41'], 'Titel der Treffer');
        const other = byClass(folder, 'file-row').find(r => one(r, 'file-row__path').textContent === 'docs\\r.md');
        eq(one(other, 'file-row__meta').textContent, '1 match', 'Einzahl');
        eq(one(status, 'files-status__text').textContent, '3 files searched.', 'fertig');
        typeIn('probe');
        key('Enter');
        tab.results({ id: 2, names: [], content: [], done: true, truncated: false, scanned: 3, error: null });
        eq(one(status, 'files-status__text').textContent, 'No matches for "probe".', 'ohne Treffer');
        eq(opened.length, 0, 'nichts geöffnet');
        """);
}
