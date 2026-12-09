// PreviewPaneTests.cs – Tests für preview-pane.js (Inhalt der Vorschau-Reiter) an einem Schein-DOM
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class PreviewPaneTests
{
    // internal: PreviewWindowPageTests teilt das Schein-DOM, wie MarkdownViewTests.FrameDom.
    internal const string FakeDom = """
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
            this.style = { props: {}, setProperty(k, v) { this.props[k] = v; } };
            this.value = ''; this.scrollTop = 0; this.scrollLeft = 0; this.scrollHeight = 0; this.clientHeight = 0;
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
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
          select() {}
          // wie im Browser: ein Element unter hidden hat keine Boxen (focusIsNowhere, pointer-focus.js)
          getClientRects() { for (let n = this; n; n = n.parentNode) if (n.hidden) return []; return [{}]; }
        }
        class FakeRange {
          setStart(node, offset) { this.start = [node, offset]; }
          setEnd(node, offset) { this.end = [node, offset]; }
          get text() { return this.start[0] === this.end[0] ? this.start[0].data.slice(this.start[1], this.end[1]) : null; }
        }
        globalThis.Highlight = class { constructor() { this.ranges = []; this.priority = 0; } add(r) { this.ranges.push(r); } };
        globalThis.CSS = { highlights: new Map() };
        globalThis.document = {
          body: new FakeElement('body'),
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
          createRange: () => new FakeRange(),
        };
        let clock = 0;
        let nextTimer = 1;
        const timers = new Map();
        globalThis.setTimeout = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + ms }); return id; };
        globalThis.clearTimeout = id => { timers.delete(id); };
        const advance = ms => {
          clock += ms;
          for (const [id, timer] of [...timers]) if (timer.at <= clock) { timers.delete(id); timer.fn(); }
        };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];

        const layer = new FakeElement('section');
        layer.hidden = true;
        const sent = [];
        const make = (options = {}) => createPreviewPane(layer, { send: (type, fields) => sent.push([type, fields]), formatTime: () => 'T', ...options });
        const article = id => byClass(layer, 'preview').find(a => a.dataset.tab === id);
        const bodyOf = id => one(article(id), 'preview__body');
        const buttons = (root, text) => walk(root, n => n.tagName === 'BUTTON' && (n.textContent === text || (n.childNodes.length > 1 && n.childNodes.at(-1).textContent === text)));
        const numbered = (count, from = 1) => Array.from({ length: count }, (_, i) => 'Zeile ' + (i + from)).join('\n');
        const ok = (tab, path, text, more = {}) => ({ type: 'preview', tab, path, relPath: null, state: 'ok', text, binary: false,
          truncated: false, totalBytes: text.length, firstLine: 1, ...more });
        const state = (tab, path, value, more = {}) => ({ type: 'preview', tab, path, relPath: null, state: value, text: null, binary: false,
          truncated: false, totalBytes: 0, firstLine: 1, ...more });
        const showTab = (pane, id) => { layer.hidden = false; pane.show(id); };

        """;

    private static void Check(string body) => JsModule.Load("preview-pane.js", "preview-text.js", "icons.js").Check(FakeDom + body);

    // Markdown-Vorschau: Rahmen der Seite mit Protokoll (Attribute, srcdoc, Einhängen),
    // Dokument und Fenster des Rahmens aus MarkdownViewTests.FrameDom, Blob/URL/atob als Schein, ein Schein-Renderer.
    private const string MarkdownPrelude = """
        document.documentElement = { dataset: { theme: 'dark' } };
        FakeElement.prototype.removeEventListener = function (type, fn) { this.listeners[type] = (this.listeners[type] ?? []).filter(f => f !== fn); };
        FakeElement.prototype.count = function (type) { return (this.listeners[type] ?? []).length; };
        let dropSandbox = false; // K3: Rahmen, dem das Attribut sandbox fehlt (setAttribute ohne Wirkung)
        const insertNode = FakeElement.prototype.insertBefore;
        FakeElement.prototype.insertBefore = function (node, ref) { const r = insertNode.call(this, node, ref); if (node.log) node.log.push('eingehängt'); return r; };
        const createNode = document.createElement;
        document.createElement = tag => {
          const node = createNode(tag);
          if (tag !== 'iframe') return node;
          node.log = [];
          const setAttribute = node.setAttribute.bind(node);
          node.setAttribute = (k, v) => {
            if (k === 'sandbox' && dropSandbox) { node.log.push('attr:sandbox verworfen'); return; }
            setAttribute(k, v);
            node.log.push('attr:' + k);
          };
          Object.defineProperty(node, 'srcdoc', {
            get() { return this._srcdoc; },
            set(v) { this._srcdoc = v; this.log.push(this.parentNode ? 'srcdoc (eingehängt)' : 'srcdoc'); },
          });
          node.contentDocument = null;
          node.contentWindow = null;
          return node;
        };
        const blobs = [];
        const revoked = [];
        globalThis.Blob = class { constructor(parts, options) { this.parts = parts; this.type = options && options.type; } };
        globalThis.URL = {
          createObjectURL: blob => { blobs.push(blob); return 'blob:https://cockpit.example/' + blobs.length; },
          revokeObjectURL: url => revoked.push(url),
        };
        globalThis.atob = text => { if (text === '!') throw new Error('kein Base64'); return 'PN'; };
        const logs = [];
        const opened = [];
        const keys = [];
        let downs = 0;
        const renders = [];
        const plan = {
          html: '<h1 data-anchor="plan">Plan</h1>',
          links: [
            { id: 'L1', kind: 'anchor', target: '', fragment: 'Start' },
            { id: 'L2', kind: 'web', target: 'https://e.com/a', fragment: '' },
            { id: 'L3', kind: 'file', target: 'runbook.md', fragment: 'start' },
            { id: 'L4', kind: 'file', target: '/README.md', fragment: '' },
            { id: 'L5', kind: 'file', target: '../../../x.md', fragment: '' },
            { id: 'L6', kind: 'file', target: '/../x.md', fragment: '' }],
          images: [],
          headings: [{ id: 'plan', text: 'Plan', level: 1 }, { id: 'start', text: 'Start', level: 2 }],
          tooLarge: false,
        };
        let images = [];
        const renderer = {
          render(text) {
            renders.push(text);
            if (text === 'kaputt') throw new TypeError('geheimer Inhalt');
            if (text === 'groß') return { html: '', links: [], images: [], headings: [], tooLarge: true };
            return { ...plan, images };
          },
        };
        const makeMd = (more = {}) => make({
          renderer, root: () => 'C:\\p', log: (level, text) => logs.push([level, text]),
          openPath: request => { opened.push(request); return 'preview'; }, onKey: ev => keys.push(ev.key), onPointerDown: () => downs++, ...more,
        });
        const frameOf = id => one(article(id), 'md-frame');
        const planDoc = () => {
          const start = h('h2', { 'data-anchor': 'start' }, 'Start');
          start.rect = { top: 300, bottom: 320, left: 0, right: 100, height: 20 };
          return frameDoc(h('h1', { 'data-anchor': 'plan' }, 'Plan'), start,
            h('p', {}, ...plan.links.map(l => h('a', { 'data-link': l.id, class: 'md-link' }, 'Link ' + l.id))),
            h('p', {}, ...images.map(i => h('img', { 'data-img': i.id, alt: i.alt, class: 'md-img' }))));
        };
        const sentOf = type => sent.filter(([t]) => t === type).map(([, f]) => f);
        const PLAN = 'C:\\p\\docs\\plan.md';

        """;

    private static void CheckMarkdown(string body) =>
        JsModule.Load("preview-pane.js", "preview-text.js", "icons.js").Check(FakeDom + MarkdownViewTests.FrameDom + MarkdownPrelude + body);

    [Fact]
    public void Markdown_im_Sandbox_Rahmen_und_Rückfall_auf_Text() => CheckMarkdown("""
        const pane = makeMd();
        pane.openTab('p1', { path: PLAN, kind: 'doc', view: 'preview' });
        showTab(pane, 'p1');
        bodyOf('p1').focus();
        pane.update(ok('p1', PLAN, '# Plan'));
        const frame = frameOf('p1');
        eq([frame.tagName, frame.getAttribute('sandbox'), frame.getAttribute('title'), frame.log],
           ['IFRAME', 'allow-same-origin', 'Vorschau: plan.md', ['attr:sandbox', 'attr:title', 'srcdoc', 'eingehängt']],
           'sandbox ohne allow-scripts, dann srcdoc, dann einhängen (nie leer: sonst about:blank, Messung E10 (k))');
        eq([frame.srcdoc.includes('data-theme="dark"'), frame.srcdoc.includes('<h1 data-anchor="plan">Plan</h1>'), bodyOf('p1').getAttribute('tabindex'), document.activeElement === frame],
           [true, true, '-1', true], 'frameDocument im Thema der Seite; Fokus aus dem Inhalt in den Rahmen');
        const editTitle = id => buttons(one(article(id), 'preview__head'), 'Im Editor öffnen')[0].getAttribute('title');
        eq(editTitle('p1'), 'Im Editor öffnen', '8C, Punkt 4: im Markdown-Reiter ohne „oberste sichtbare Zeile“ (dort Zeile 1)');
        pane.update(ok('p1', PLAN, '# Plan'));
        eq([renders, frame.log.length], [['# Plan'], 4], 'gleicher Text: nicht neu gerendert, kein neues srcdoc');
        pane.update(state('p1', PLAN, 'missing'));
        eq([frameOf('p1') === frame, one(article('p1'), 'preview__note-text').textContent], [true, 'Die Datei ist nicht mehr da (gelöscht oder umbenannt).'],
           'gelöscht: gerenderter Inhalt bleibt mit Hinweis');
        pane.update(ok('p1', PLAN, '# Plan\nmehr'));
        eq([frameOf('p1') === frame, frame.log.at(-1), one(article('p1'), 'preview__note').hidden], [true, 'srcdoc (eingehängt)', true], 'neuer Text: derselbe Rahmen, neues srcdoc');

        pane.update(ok('p1', PLAN, 'kaputt'));
        const note = () => one(article('p1'), 'preview__note').hidden ? null
          : [one(article('p1'), 'preview__note').dataset.level, one(article('p1'), 'preview__note-text').textContent];
        eq([byClass(article('p1'), 'md-frame').length, one(article('p1'), 'preview__text').textContent, note(), bodyOf('p1').getAttribute('tabindex')],
           [0, 'kaputt', ['warn', 'Markdown konnte nicht dargestellt werden – als Text gezeigt.'], '0'], 'Ausnahme im Renderer: Datei als Text mit Hinweis');
        eq([logs, JSON.stringify(logs).includes('geheim'), JSON.stringify(logs).includes('kaputt')],
           [[['error', 'Markdown konnte nicht dargestellt werden (TypeError).']], false, false], 'Protokoll nur mit dem Namen der Ausnahme, ohne Inhalt');
        eq(editTitle('p1'), 'Im Editor öffnen (oberste sichtbare Zeile)', 'Text-Ansicht: mit Zusatz');
        eq(frame.count('load'), 0, 'alter Rahmen freigegeben');
        pane.update(ok('p1', PLAN, 'groß'));
        eq([one(article('p1'), 'preview__text').textContent, note()], ['groß', ['info', 'Große Markdown-Datei – als Text gezeigt.']], 'tooLarge: als Text mit Hinweis');
        pane.update(ok('p1', PLAN, '# klein'));
        eq(note(), null, 'wieder gerendert: kein Hinweis');
        pane.update(ok('p1', PLAN, 'y'.repeat(10), { totalBytes: 600 * 1024 }));
        eq([renders.at(-1), one(article('p1'), 'preview__text').textContent, note()], ['# klein', 'y'.repeat(10), ['info', 'Große Markdown-Datei – als Text gezeigt.']],
           'über 512 KiB (viewMode nach Bytes): kein Rendern, als Text mit Hinweis');
        pane.update(ok('p1', PLAN, 'x'.repeat(10), { truncated: true, totalBytes: 3000000 }));
        eq([renders.at(-1), note()[1].startsWith('Große Datei')], ['# klein', true], 'gekürzt: kein Rendern, Hinweis der Kürzung geht vor');

        const plain = make();
        plain.openTab('p9', { path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        showTab(plain, 'p9');
        plain.update(ok('p9', 'C:\\p\\a.md', '# A'));
        eq([byClass(article('p9'), 'md-frame').length, one(article('p9'), 'preview__text').textContent], [0, '# A'], 'ohne Renderer: Markdown als Text');

        // Review Task 8, K3: Fehlt dem Rahmen die Sandbox, setzt markdown-view.js kein srcdoc – der Reiter zeigt Text.
        dropSandbox = true;
        const guarded = makeMd();
        guarded.openTab('p8', { path: 'C:\\p\\c.md', kind: 'doc', view: 'preview' });
        showTab(guarded, 'p8');
        guarded.update(ok('p8', 'C:\\p\\c.md', '# C'));
        eq([byClass(article('p8'), 'md-frame').length, one(article('p8'), 'preview__text').textContent, one(article('p8'), 'preview__note-text').textContent, logs.at(-1)],
           [0, '# C', 'Markdown konnte nicht dargestellt werden – als Text gezeigt.', ['error', 'Rahmen der Markdown-Vorschau ohne Sandbox – Markdown als Text.']],
           'ohne sandbox kein srcdoc: als Text mit Hinweis und Protokoll');
        dropSandbox = false;
        """);

    // Regeln des Bildspeichers (Anfragen, Gründe, Zwischenspeicher, Freigabe): MarkdownImagesTests.
    // Hier nur der Weg im Reiter: erst nach load, Kennung des Reiters, Ziel aus Pfad und Arbeitsordner, Antwort ins
    // Dokument des Rahmens, unbekannter Reiter verworfen, neues render, Schließen.
    [Fact]
    public void Bilder_der_Markdown_Vorschau() => CheckMarkdown("""
        images = [{ id: 'I1', src: 'img/logo.png', alt: 'Logo' }, { id: 'I2', src: '/bild.png', alt: 'B' }, { id: 'I3', src: '../../../x.png', alt: 'X' }];
        const pane = makeMd();
        pane.openTab('p1', { path: PLAN, kind: 'doc', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', PLAN, '# Plan'));
        eq(sentOf('preview-image'), [], 'vor load keine Anfrage');
        let doc = planDoc();
        loadFrame(frameOf('p1'), doc);
        const titleOf = alt => doc.querySelectorAll('span').filter(s => s.textContent === alt).map(s => s.getAttribute('title'))[0] ?? null;
        eq(sentOf('preview-image'), [{ tab: 'p1', id: 'i1', path: 'C:\\p\\docs\\img\\logo.png' }, { tab: 'p1', id: 'i2', path: 'C:\\p\\bild.png' }],
           'nach load: relativ zur Datei bzw. zum Arbeitsordner (Wurzel-Link)');
        eq(titleOf('X'), 'Bild nicht geladen: außerhalb des Laufwerks', 'nicht auflösbar');

        pane.setImage({ type: 'preview-image', tab: 'p9', id: 'i1', state: 'ok', mime: 'image/png', data: 'iVBO' });
        eq(blobs.length, 0, 'unbekannter Reiter: verworfen');
        pane.setImage({ type: 'preview-image', tab: 'p1', id: 'i1', state: 'ok', mime: 'image/png', data: 'iVBO' });
        pane.setImage({ type: 'preview-image', tab: 'p1', id: 'i2', state: 'denied' });
        const srcs = () => doc.querySelectorAll('img').map(i => [i.getAttribute('data-img'), i.src ?? null]);
        eq([srcs(), titleOf('B')], [[['I1', 'blob:https://cockpit.example/1']], 'Bild nicht geladen: außerhalb des Arbeitsordners'], 'Antworten im Dokument des Rahmens');

        images = [{ id: 'I1', src: 'a.png', alt: 'A' }];
        pane.update(ok('p1', PLAN, '# A'));
        eq(revoked, ['blob:https://cockpit.example/1'], 'neues render: nicht mehr gebrauchter Blob freigegeben');
        doc = planDoc();
        loadFrame(frameOf('p1'), doc);
        pane.setImage({ type: 'preview-image', tab: 'p1', id: sentOf('preview-image').at(-1).id, state: 'ok', mime: 'image/gif', data: 'R0lG' });
        eq(srcs(), [['I1', 'blob:https://cockpit.example/2']], 'Bild des neuen Dokuments');
        pane.closeTab('p1');
        eq([revoked.at(-1), sentOf('preview-close')], ['blob:https://cockpit.example/2', [{ tab: 'p1' }]], 'Schließen gibt die Blobs frei');
        """);

    [Fact]
    public void Links_Sprungmarken_Tasten_und_Suche_in_der_Markdown_Vorschau() => CheckMarkdown("""
        const pane = makeMd();
        pane.openTab('p1', { path: PLAN, kind: 'doc', view: 'preview', anchor: 'Start' });
        showTab(pane, 'p1');
        pane.update(ok('p1', PLAN, '# Plan'));
        const doc = planDoc();
        const win = loadFrame(frameOf('p1'), doc);
        eq(win.scrolls, [[0, 292]], 'Sprungmarke aus der Anfrage nach load (anchorFor: „Start“ → start)');
        const link = id => doc.querySelectorAll('a').find(a => a.getAttribute('data-link') === id);
        win.scrollTo(0, 0);
        doc.fire('click', { target: link('L1'), button: 0 });
        eq(win.scrollY, 292, 'Sprungmarke im Reiter');
        doc.fire('click', { target: link('L2'), button: 0 });
        eq(sentOf('open-link'), [{ uri: 'https://e.com/a' }], 'Web-Link über den Host (UrlPolicy)');
        doc.fire('click', { target: link('L3'), button: 0 });
        doc.fire('click', { target: link('L4'), button: 0 });
        eq(opened, [{ path: 'C:\\p\\docs\\runbook.md', anchor: 'start' }, { path: 'C:\\p\\README.md' }], 'Datei-Links über openPath (13.5), Wurzel-Link gegen den Arbeitsordner');
        const note = () => [one(article('p1'), 'preview__note').hidden, one(article('p1'), 'preview__note').dataset.level, one(article('p1'), 'preview__note-text').textContent];
        doc.fire('click', { target: link('L5'), button: 0 });
        eq(note(), [false, 'warn', 'Der Link führt aus dem Laufwerk heraus.'], 'über die Laufwerkswurzel');
        doc.fire('click', { target: link('L6'), button: 0 });
        eq([note()[2], opened.length], ['Der Link führt aus dem Arbeitsordner heraus.', 2], 'Wurzel-Link über den Arbeitsordner hinaus');
        doc.fire('keydown', { target: doc.body, key: 'Escape' });
        doc.fire('pointerdown', { target: doc.body });
        eq([keys, downs], [['Escape'], 1], 'Tasten und Klicks aus dem Rahmen an onKey/onPointerDown (main.js: handleCockpitKey, Schublade zu)');
        win.scrollTo(0, 0);
        pane.reveal('p1', { anchor: 'START' });
        eq(win.scrollY, 292, 'reveal mit Sprungmarke: sofort, wenn geladen');

        pane.openFind('start');
        const bar = one(article('p1'), 'preview__find');
        const input = one(article('p1'), 'search-bar__input');
        eq([bar.hidden, one(article('p1'), 'search-bar__count').textContent, win.CSS.highlights.get('preview-find').ranges.map(r => r.text)],
           [false, '1 von 1', ['Start']], 'Suche im Reiter über die Ansicht im Rahmen');
        input.fire('keydown', { key: 'Escape', shiftKey: false, isComposing: false });
        eq([bar.hidden, win.CSS.highlights.has('preview-find'), document.activeElement === frameOf('p1')], [true, false, true], 'Esc: zu, Fokus in den Rahmen');
        eq(pane.findOpen(), false, 'findOpen');

        pane.openTab('p2', { path: 'C:\\p\\b.md', kind: 'doc', view: 'preview', query: 'Plan' });
        showTab(pane, 'p2');
        pane.focus();
        pane.update(ok('p2', 'C:\\p\\b.md', '# B'));
        eq([one(article('p2'), 'preview__find').hidden, document.activeElement === frameOf('p2')], [true, true], 'vorbelegte Suche wartet auf load');
        loadFrame(frameOf('p2'), planDoc());
        const input2 = one(article('p2'), 'search-bar__input');
        eq([one(article('p2'), 'preview__find').hidden, input2.value, document.activeElement === input2], [false, 'Plan', true], 'nach load: Suche vorbelegt');
        """);

    // Die Lesestelle eines Markdown-Reiters merkt die Ansicht im Rahmen selbst – record.pos (Text,
    // „Änderungen“) gilt dort nie, und ein Sprung (Sprungmarke) zählt sofort als letzte Lesestelle, auch wenn das
    // scroll-Ereignis noch aussteht. Reihenfolge wie views.open: erst reveal, dann show.
    [Fact]
    public void Lesestelle_und_Sprungmarke_des_Markdown_Reiters_beim_Zeigen() => CheckMarkdown("""
        const change = { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 4, diff: [{ op: '+', text: 'z' }] };
        const pane = makeMd();
        pane.openTab('p1', { path: PLAN, kind: 'doc', view: 'preview' });
        pane.openTab('p2', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', PLAN, '# Plan'));
        loadFrame(frameOf('p1'), planDoc());
        pane.syncWorkfiles(new Map([['c:\\p\\docs\\plan.md', { path: PLAN, hasChanges: true, lastChanged: 'a' }]]));
        const sw = one(article('p1'), 'preview__switch');
        sw.childNodes[1].fire('click');
        pane.setChanges({ path: PLAN, truncated: false, changes: [change] });
        sw.childNodes[0].fire('click');
        let win = loadFrame(frameOf('p1'), planDoc());
        win.scrollTo(0, 500);
        win.fire('scroll');
        showTab(pane, 'p2');
        win.scrollY = 0; // verdeckt legt der Browser den Bildlauf still
        showTab(pane, 'p1');
        eq(win.scrollY, 500, '„Änderungen“ → „Vorschau“ → gerollt → anderer Reiter und zurück: Lesestelle bleibt');
        showTab(pane, 'p2');
        showTab(pane, 'p1');
        eq(win.scrollY, 500, 'auch beim nächsten Zeigen');

        pane.update(ok('p1', PLAN, 'kaputt'));
        pane.update(ok('p1', PLAN, '# Plan neu'));
        win = loadFrame(frameOf('p1'), planDoc());
        win.scrollTo(0, 400);
        win.fire('scroll');
        showTab(pane, 'p2');
        showTab(pane, 'p1');
        eq(win.scrollY, 400, 'nach einer Text-Ansicht (Ausnahme im Renderer): keine Zeilen-Lesestelle im Rahmen');

        win.scrollTo(0, 100);
        win.fire('scroll');
        pane.reveal('p1', { path: PLAN, view: 'preview', anchor: 'start' });
        pane.show('p1');
        eq(win.scrollY, 392, 'reveal mit Sprungmarke, gleich danach show (views.open): an der Überschrift, nicht an der alten Stelle');
        // N1 (Nachprüfung Fix 8): Ein Bild lädt danach und schiebt die Überschrift 50 px nach unten (Schein-Rechteck:
        // nach dem Sprung läge sie bei 8 px) → die gehaltene Stelle bleibt die Überschrift, nicht die alten Pixel.
        const fdoc = frameOf('p1').contentDocument;
        const startNode = fdoc.querySelectorAll('[data-anchor]').filter(n => n.getAttribute('data-anchor') === 'start')[0];
        startNode.rect = { ...startNode.rect, top: 58 };
        fdoc.fire('load', { target: fdoc.body });
        eq(win.scrollY, 442, 'nachladendes Bild nach Sprungmarke auf die eigene Datei: wieder an der Überschrift');
        startNode.rect = { ...startNode.rect, top: 300 };

        showTab(pane, 'p2');
        win.scrollY = 0;
        pane.reveal('p1', { path: PLAN, view: 'preview', anchor: 'Start' });
        showTab(pane, 'p1');
        eq(win.scrollY, 292, 'Sprungmarke in einen verdeckten Reiter: gilt nach dem Zeigen');
        """);

    // Zeichnen, Einfärbung, Kürzung und Steuerzeichen prüft TextViewTests (text-view.js); hier nur der Weg im Reiter:
    // Platzhalter vor der Antwort, Art des Texts aus dem Pfad (textFlavor), Text in der Ansicht, kein Hinweis.
    [Fact]
    public void Text_im_Reiter_mit_Platzhalter_und_Art_aus_dem_Pfad() => Check("""
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\data.json', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        eq(one(article('p1'), 'preview__placeholder').textContent, 'Lade …', 'vor der Antwort');
        pane.update(ok('p1', 'C:\\p\\data.json', '{"a": 1}\nzwei'));
        const a = article('p1');
        eq([one(a, 'preview__gutter').textContent, byClass(a, 'code-key').map(n => n.textContent), one(a, 'preview__text').textContent],
           ['1\n2', ['"a"'], '{"a": 1}\nzwei'], '.json: Nummern und Einfärbung im Reiter');
        eq([one(a, 'preview__note').hidden, byClass(a, 'preview__placeholder').length], [true, 0], 'kein Hinweis, kein Platzhalter');

        pane.openTab('p2', { path: 'C:\\p\\roh.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p2');
        pane.update(ok('p2', 'C:\\p\\roh.txt', '{"a": 1}'));
        eq([byClass(article('p2'), 'code-key').length, one(article('p2'), 'preview__text').childNodes.map(n => n.nodeType)], [0, [3]], '.txt: ungefärbt, ein Textknoten');
        """);

    [Fact]
    public void Zustände_in_der_Hinweiszeile() => Check("""
        const pane = make();
        const note = id => one(article(id), 'preview__note');
        const noteText = id => one(article(id), 'preview__note-text').textContent;
        const noteButtons = id => note(id).childNodes.slice(2).filter(n => !n.hidden).map(n => n.textContent);
        pane.openTab('p1', { path: 'C:\\p\\bin.dat', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(state('p1', 'C:\\p\\bin.dat', 'ok', { binary: true, totalBytes: 10 }));
        eq([note('p1').hidden, note('p1').dataset.level, one(article('p1'), 'preview__note-symbol').textContent, noteText('p1'), noteButtons('p1')],
           [false, 'info', ICONS.info, 'Binärdatei – keine Vorschau.', ['Im Editor öffnen', 'Im Explorer zeigen']], 'binär');
        note('p1').childNodes[3].fire('click');
        note('p1').childNodes[2].fire('click');
        eq(sent.slice(-2), [['reveal-file', { path: 'C:\\p\\bin.dat' }], ['open-file', { path: 'C:\\p\\bin.dat', line: 1 }]], 'Knöpfe der Hinweiszeile');

        pane.openTab('p2', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p2');
        const shown = () => byClass(article('p2'), 'preview__text').map(n => n.textContent);
        pane.update(ok('p2', 'C:\\p\\notes.txt', 'eins\nzwei'));
        pane.update(state('p2', 'C:\\p\\notes.txt', 'missing'));
        eq([shown(), noteText('p2'), note('p2').dataset.level, one(article('p2'), 'preview__note-symbol').textContent, noteButtons('p2')],
           [['eins\nzwei'], 'Die Datei ist nicht mehr da (gelöscht oder umbenannt).', 'warn', ICONS.warn, ['Im Editor öffnen']], 'gelöscht: Inhalt bleibt');
        pane.update(state('p2', 'C:\\p\\notes.txt', 'error', { reason: 'von einem anderen Programm gesperrt' }));
        eq([shown(), noteText('p2'), note('p2').dataset.level, noteButtons('p2')],
           [['eins\nzwei'], 'Lesen fehlgeschlagen: von einem anderen Programm gesperrt', 'error', ['Im Editor öffnen']], 'Fehler beim Neulesen: Inhalt bleibt');
        pane.update(state('p2', 'C:\\p\\notes.txt', 'denied', { reason: 'außerhalb des Arbeitsordners' }));
        eq([shown(), noteText('p2'), noteButtons('p2')], [[], 'Keine Vorschau: außerhalb des Arbeitsordners.', ['Im Editor öffnen']], 'gesperrt: Inhalt weg');
        pane.update(state('p2', 'C:\\p\\notes.txt', 'missing'));
        eq([shown(), noteText('p2')], [[], 'Datei nicht gefunden.'], 'nicht gefunden ohne Inhalt');
        pane.update(ok('p2', 'C:\\p\\notes.txt', ''));
        eq([noteText('p2'), noteButtons('p2')], ['Die Datei ist leer.', []], 'leer');
        pane.update(ok('p2', 'C:\\p\\notes.txt', 'x\ny', { truncated: true, totalBytes: 3145728, firstLine: 48213 }));
        eq([noteText('p2'), one(article('p2'), 'preview__gutter').textContent], ['Große Datei (3,0 MB): gezeigt wird nur das Ende ab Zeile 48.213.', '48213\n48214'],
           'gekürzt: Hinweis, Nummern ab firstLine');
        pane.update(ok('p9', 'C:\\x', 'fremd'));
        eq(walk(layer, n => n.textContent === 'fremd').length, 0, 'unbekannter Reiter verworfen');
        """);

    [Fact]
    public void Kopfzeile_und_Pfad_kopieren() => Check("""
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\notes.txt', numbered(300)));
        const head = one(article('p1'), 'preview__head');
        bodyOf('p1').scrollTop = 370;
        bodyOf('p1').fire('scroll');
        buttons(head, 'Im Editor öffnen')[0].fire('click');
        eq(sent[sent.length - 1], ['open-file', { path: 'C:\\p\\notes.txt', line: 21 }], 'oberste sichtbare Zeile');
        eq(buttons(head, 'Im Editor öffnen')[0].getAttribute('title'), 'Im Editor öffnen (oberste sichtbare Zeile)', 'Titel der Text-Ansicht');
        buttons(head, 'Im Explorer zeigen')[0].fire('click');
        eq(sent[sent.length - 1], ['reveal-file', { path: 'C:\\p\\notes.txt' }], 'Explorer');
        const copy = buttons(head, 'Pfad kopieren')[0];
        copy.fire('click');
        eq([sent[sent.length - 1], copy.textContent, copy.getAttribute('aria-live')], [['clipboard-write', { text: 'C:\\p\\notes.txt' }], 'Kopiert', 'polite'], 'kopiert');
        advance(1499);
        eq(copy.textContent, 'Kopiert', 'noch 1,5 s');
        advance(1);
        eq(copy.textContent, 'Pfad kopieren', 'danach wieder der Name');
        eq(one(article('p1'), 'preview__switch').hidden, true, 'ohne gespeicherte Änderungen kein Umschalter');

        let selected = null;
        globalThis.getSelection = () => ({ selectAllChildren: node => { selected = node; } });
        const key = fields => bodyOf('p1').fire('keydown', { key: 'a', keyCode: 0x41, ctrlKey: true, altKey: false, shiftKey: false, metaKey: false, ...fields });
        eq([key().prevented, selected === one(article('p1'), 'preview__text')], [true, true], 'Strg+A markiert nur den Text des Reiters');
        selected = null;
        eq([key({ shiftKey: true }).prevented, key({ ctrlKey: false }).prevented, key({ altKey: true }).prevented, selected], [false, false, false, null], 'andere Tasten nicht');
        """);

    [Fact]
    public void Gehaltene_Eingabetaste_startet_Editor_und_Explorer_einmal() => Check("""
        // Stufen-Review C, K5: „Im Editor öffnen“ und „Im Explorer zeigen“ in Kopf- und Hinweiszeile und „Im Editor öffnen“
        // je Block über onPress – die Eingabetaste wirkt beim ersten keydown (ohne Klick des Browsers), Wiederholungen
        // nicht; der Browser klickte sonst bei jeder Wiederholung (Editor bzw. Explorer mehrmals).
        const enter = (node, repeat = false) => node.fire('keydown', { key: 'Enter', repeat, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });
        const count = type => sent.filter(m => m[0] === type).length;
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\notes.txt', numbered(30)));
        const head = one(article('p1'), 'preview__head');
        sent.length = 0;
        const first = enter(buttons(head, 'Im Editor öffnen')[0]);
        enter(buttons(head, 'Im Editor öffnen')[0], true);
        enter(buttons(head, 'Im Editor öffnen')[0], true);
        eq([first.prevented, count('open-file')], [true, 1], 'Kopfzeile: Editor einmal');
        enter(buttons(head, 'Im Explorer zeigen')[0]);
        enter(buttons(head, 'Im Explorer zeigen')[0], true);
        eq(count('reveal-file'), 1, 'Kopfzeile: Explorer einmal');
        buttons(head, 'Im Editor öffnen')[0].fire('click', { detail: 1 });
        eq(count('open-file'), 2, 'Klick wirkt weiter');

        pane.openTab('p2', { path: 'C:\\p\\bild.bin', kind: 'unknown', view: 'preview' });
        showTab(pane, 'p2');
        pane.update({ ...ok('p2', 'C:\\p\\bild.bin', ''), binary: true });
        const note = one(article('p2'), 'preview__note');
        sent.length = 0;
        enter(buttons(note, 'Im Editor öffnen')[0]);
        enter(buttons(note, 'Im Editor öffnen')[0], true);
        enter(buttons(note, 'Im Explorer zeigen')[0]);
        enter(buttons(note, 'Im Explorer zeigen')[0], true);
        eq([count('open-file'), count('reveal-file')], [1, 1], 'Hinweiszeile: je einmal');

        pane.openTab('p3', { path: 'C:\\p\\a.cs', kind: 'program', view: 'changes' });
        showTab(pane, 'p3');
        pane.setChanges({ type: 'file-changes', path: 'C:\\p\\a.cs', truncated: false, changes: [
          { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 9, diff: [{ op: '+', text: 'a' }] }] });
        sent.length = 0;
        const block = one(article('p3'), 'change-block');
        enter(buttons(block, 'Im Editor öffnen')[0]);
        enter(buttons(block, 'Im Editor öffnen')[0], true);
        eq(sent, [['open-file', { path: 'C:\\p\\a.cs', line: 9 }]], 'Block: einmal an seiner Zeile');
        """);

    [Fact]
    public void Änderungen_umschalten_und_zeichnen() => Check("""
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\plan.md', kind: 'doc', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\plan.md', '# Plan\nText', { relPath: 'plan.md' }));
        const a = article('p1');
        const sw = one(a, 'preview__switch');
        const pressed = () => sw.childNodes.map(n => n.getAttribute('aria-checked'));
        const files = lastChanged => new Map([['c:\\p\\plan.md', { path: 'C:\\p\\plan.md', relPath: 'plan.md', hasChanges: true, lastChanged }]]);
        eq(sw.hidden, true, 'ohne hasChanges kein Umschalter');
        pane.syncWorkfiles(files('2026-10-25T10:00:00+02:00'));
        eq([sw.hidden, pressed()], [false, ['true', 'false']], 'Umschalter sichtbar, „Vorschau“ gedrückt');
        sent.length = 0;
        sw.childNodes[1].fire('click');
        eq([sent, pressed(), one(a, 'preview__placeholder').textContent], [[['file-changes', { path: 'C:\\p\\plan.md' }]], ['false', 'true'], 'Lade Änderungen …'], 'angefordert');
        pane.setChanges({ type: 'file-changes', path: 'c:/P/plan.md', truncated: true, changes: [
          { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 1, line: 17,
            diff: [{ op: '@', text: '@@ -17,1 +17,1 @@' }, { op: '-', text: 'alt' }, { op: '+', text: 'neu' }] },
          { agentId: 'a1', name: 'Explore', kind: 'created', at: 'y', added: 2, removed: 0, line: 1, diff: [{ op: '+', text: 'a' }] }] });
        const blocks = byClass(a, 'change-block');
        eq(blocks.map(b => one(b, 'change-block__label').textContent), ['Hauptsitzung · T · +1 −1', 'Explore · T · +2 −0'], 'Blöcke in der Reihenfolge des Hosts');
        eq(byClass(blocks[0], 'change-line').map(r => [r.className, r.textContent]),
           [['change-line change-line--hunk', '@@ -17,1 +17,1 @@'], ['change-line change-line--del', '-alt'], ['change-line change-line--add', '+neu']], 'Diffzeilen');
        eq([one(blocks[1], 'change-block__symbol').textContent, one(blocks[1], 'change-block__symbol').getAttribute('title')], [ICONS.added, 'neu angelegt'], 'Symbol mit Text');
        eq(one(a, 'preview__note-text').textContent, 'Ältere Änderungen sind nicht gespeichert (höchstens 20 je Datei).', 'Hinweis bei Kürzung');
        buttons(one(a, 'preview__head'), 'Im Editor öffnen')[0].fire('click');
        eq(sent[sent.length - 1], ['open-file', { path: 'C:\\p\\plan.md', line: 17 }], 'Kopfzeile: Zeile des ersten Blocks');
        eq(buttons(one(a, 'preview__head'), 'Im Editor öffnen')[0].getAttribute('title'), 'Im Editor öffnen (Zeile der neuesten Änderung)', 'Titel in „Änderungen“');
        buttons(blocks[1], 'Im Editor öffnen')[0].fire('click');
        eq(sent[sent.length - 1], ['open-file', { path: 'C:\\p\\plan.md', line: 1 }], 'Block: seine Zeile');

        sent.length = 0;
        pane.syncWorkfiles(files('2026-10-25T10:05:00+02:00'));
        eq([sent, byClass(a, 'change-block').length], [[['file-changes', { path: 'C:\\p\\plan.md' }]], 2], 'neue Änderung: neu angefordert, alte Blöcke bis zur Antwort');
        pane.syncWorkfiles(files('2026-10-25T10:05:00+02:00'));
        eq(sent.length, 1, 'gleiche Änderung: keine Anfrage');
        pane.setChanges({ path: 'C:\\p\\anders.md', changes: [], truncated: false });
        eq(byClass(a, 'change-block').length, 2, 'Antwort zu einer anderen Datei: nicht zugeordnet');
        pane.setChanges({ path: 'C:\\p\\plan.md', changes: [], truncated: false });
        eq([byClass(a, 'change-block').length, one(a, 'preview__note-text').textContent], [0, 'Keine gespeicherten Änderungen aus dieser Sitzung.'], 'leer');
        pane.update(state('p1', 'C:\\p\\plan.md', 'missing'));
        sw.childNodes[0].fire('click');
        eq([one(a, 'preview__text').textContent, pressed(), sent.length, sw.hidden], ['# Plan\nText', ['true', 'false'], 1, false],
           'zurück zur Vorschau ohne Anfrage; gelöscht mit Inhalt: Umschalter bleibt');
        eq(one(a, 'preview__note-text').textContent, 'Die Datei ist nicht mehr da (gelöscht oder umbenannt).', 'Hinweis der Vorschau');

        sent.length = 0;
        pane.openTab('p2', { path: 'C:\\p\\src\\a.cs', kind: 'program', view: 'changes' });
        eq([sent, one(article('p2'), 'preview__switch').hidden], [[['file-changes', { path: 'C:\\p\\src\\a.cs' }]], true],
           'Programmdatei: nur Änderungen, kein preview-open, kein Umschalter');
        pane.setPath('p2', 'C:\\p\\Quellen\\a.cs');
        pane.setChanges({ path: 'C:\\p\\src\\a.cs', truncated: false, changes: [
          { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 4, diff: [{ op: '+', text: 'z' }] }] });
        eq([byClass(article('p2'), 'change-block').length, one(article('p2'), 'preview__path').getAttribute('title')], [1, 'C:\\p\\Quellen\\a.cs'],
           'Pfad des Hosts übernommen: die Antwort zur alten Schreibweise findet den Reiter');
        """);

    [Fact]
    public void Andere_Quellen_für_Änderungen() => Check("""
        const asked = [];
        const pane = make({ requestDiff: (source, path) => asked.push([source, path]) });
        pane.openTab('p1', { path: 'C:\\p\\a.cs', kind: 'program', view: 'changes', diffSource: 'head' });
        showTab(pane, 'p1');
        eq([asked, sent.filter(s => s[0] === 'file-changes').length], [[['head', 'C:\\p\\a.cs']], 0], 'Quelle head über requestDiff');
        const change = { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 2, diff: [{ op: '+', text: 'x' }] };
        pane.setChanges({ path: 'C:\\p\\a.cs', changes: [change], truncated: false });
        eq(byClass(article('p1'), 'change-block').length, 0, 'Antwort der Sitzung gilt nicht für head');
        const view = { blocks: [{ symbol: 'Q', title: 'Gegen HEAD', meta: '+1 −0', line: 3, rows: [{ text: '+x', cls: 'add' }] }], note: '', empty: false };
        pane.setDiff('C:\\p\\a.cs', 'session', view);
        eq(byClass(article('p1'), 'change-block').length, 0, 'andere Quelle verworfen');
        pane.setDiff('c:/p/A.cs', 'head', view);
        eq(byClass(article('p1'), 'change-block__label').map(n => n.textContent), ['Gegen HEAD · +1 −0'], 'head gezeichnet');
        pane.setDiff('C:\\p\\a.cs', 'head', { blocks: [], note: 'Keine Änderungen gegen HEAD.', empty: true });
        eq([byClass(article('p1'), 'change-block').length, one(article('p1'), 'preview__note-text').textContent], [0, 'Keine Änderungen gegen HEAD.'], 'Hinweis der Quelle');
        pane.reveal('p1', { path: 'C:\\p\\a.cs', view: 'changes', diffSource: 'session' });
        eq(sent[sent.length - 1], ['file-changes', { path: 'C:\\p\\a.cs' }], 'erneut geöffnet mit der Quelle der Sitzung');

        const plain = make();
        plain.openTab('p5', { path: 'C:\\p\\b.cs', kind: 'program', view: 'changes', diffSource: 'head' });
        eq(one(article('p5'), 'preview__note-text').textContent, 'Diese Quelle gibt es noch nicht.', 'ohne requestDiff');
        """);

    [Fact]   // Art der Datei aus dem letzten Stand git, Grundlage des Symbols „gelöscht“
    public void gitKindOf_liefert_die_Art_der_Datei_aus_dem_git_Stand() => Check("""
        const pane = make();
        const snapshot = { state: 'ok', version: 1, changedTotal: 2,
          changed: [{ path: 'C:\\p\\weg.cs', kind: 'deleted' }, { path: 'C:\\p\\neu.cs', kind: 'untracked' }] };
        eq([pane.gitKindOf('C:\\p\\weg.cs'), pane.gitKindOf('c:/p/WEG.cs'), pane.gitKindOf('C:\\p\\neu.cs')], [null, null, null], 'vor dem ersten git-Stand: unbekannt');
        pane.setGitState(snapshot);
        eq([pane.gitKindOf('C:\\p\\weg.cs'), pane.gitKindOf('c:/p/WEG.cs'), pane.gitKindOf('C:\\p\\neu.cs')], ['deleted', 'deleted', 'untracked'],
           'Art über pathKey, auch in anderer Schreibweise');
        eq([pane.gitKindOf('C:\\p\\andere.cs'), pane.gitKindOf(undefined), pane.gitKindOf(5)], [null, null, null], 'unbekannter Pfad oder kein Text: null');
        pane.setGitState(null);
        eq(pane.gitKindOf('C:\\p\\weg.cs'), null, 'ohne Stand wieder unbekannt');
        """);

    [Fact]
    public void Quelle_Gegen_HEAD_mit_Umschalter_und_neuer_git_Version() => Check("""
        // Plan Stufe 2b, Task 10: „In der Sitzung | Gegen HEAD“, wenn beide Quellen gehen (Änderungen in der Sitzung und git
        // ok); „Gegen HEAD“ fragt beim ersten Zeigen und nach jeder neuen git-version neu an – nur Reiter, die diese Quelle
        // zeigen (Aufgabentabelle T10). „Änderungen“ auch für Dateien, die nur git als geändert kennt (dann „Gegen HEAD“).
        const asked = [];
        const pane = make({ requestDiff: (source, path) => asked.push([source, path]) });
        const git = (version, changed = [], state = 'ok') => ({ state, version, changed, changedTotal: changed.length });
        const aChanged = [{ path: 'C:\\p\\a.md', kind: 'modified' }];
        const head = { blocks: [{ symbol: 'Q', title: 'Gegen HEAD', meta: '+1 −0', line: 3, rows: [{ text: '+x', cls: 'add' }] }], note: '', empty: false };
        pane.setGitState(git(1, aChanged));
        pane.syncWorkfiles(new Map([['c:\\p\\a.md', { path: 'C:\\p\\a.md', relPath: 'a.md', hasChanges: true, lastChanged: 'x' }]]));
        pane.openTab('p1', { path: 'C:\\p\\a.md', kind: 'doc', view: 'changes' });
        showTab(pane, 'p1');
        const a = article('p1');
        const sources = one(a, 'preview__sources');
        const pressed = () => sources.childNodes.map(n => n.getAttribute('aria-checked'));
        eq([sources.hidden, sources.childNodes.map(n => n.textContent), pressed()], [false, ['In der Sitzung', 'Gegen HEAD'], ['true', 'false']],
           'beide Quellen: Umschalter, „In der Sitzung“ gedrückt');
        eq(sources.getAttribute('aria-label'), 'Quelle der Änderungen', 'Gruppe beschriftet');
        sent.length = 0;
        sources.childNodes[1].fire('click');
        eq([asked, pressed(), sent.length], [[['head', 'C:\\p\\a.md']], ['false', 'true'], 0], '„Gegen HEAD“ fordert den Diff an');
        pane.setDiff('C:\\p\\a.md', 'head', head);
        eq(byClass(a, 'change-block__label').map(n => n.textContent), ['Gegen HEAD · +1 −0'], 'gezeichnet');
        pane.setGitState(git(1, aChanged));
        eq(asked.length, 1, 'gleiche Version: keine Anfrage');
        pane.setGitState(git(2, aChanged));
        eq([asked.length, byClass(a, 'change-block').length], [2, 1], 'neue Version: neu angefordert, alter Diff bis zur Antwort');
        pane.setDiff('C:\\p\\a.md', 'head', { blocks: [], note: 'Kein Diff gegen HEAD: x', empty: true, level: 'warn' });
        eq([one(a, 'preview__note').dataset.level, one(a, 'preview__note-symbol').textContent, one(a, 'preview__note-text').textContent],
           ['warn', ICONS.warn, 'Kein Diff gegen HEAD: x'], 'Fehler als Warnung mit Symbol');
        sources.childNodes[0].fire('click');
        eq([sent, pressed()], [[['file-changes', { path: 'C:\\p\\a.md' }]], ['true', 'false']], 'zurück zur Sitzung');
        pane.setGitState(git(3, aChanged));
        eq(asked.length, 2, 'Sitzung gezeigt: keine git-Anfrage');
        pane.setGitState(git(4, [], 'off'));
        eq(sources.hidden, true, 'git aus: nur die Sitzung, kein Umschalter');
        pane.setGitState(git(5, [{ path: 'C:\\p\\a.md', kind: 'untracked' }]));
        eq(sources.hidden, true, 'nicht verfolgt: kein „Gegen HEAD“ (der Diff wäre leer)');

        // Doku, die nur git als geändert kennt: „Änderungen“ wählbar und zeigt „Gegen HEAD“.
        pane.openTab('p2', { path: 'C:\\p\\b.md', kind: 'doc', view: 'preview' });
        const sw = one(article('p2'), 'preview__switch');
        eq(sw.hidden, true, 'ohne Änderung kein Umschalter');
        pane.setGitState(git(6, [{ path: 'c:/p/B.md', kind: 'modified' }]));
        eq(sw.hidden, false, 'git kennt die Änderung: Umschalter');
        sw.childNodes[1].fire('click');
        eq(asked[asked.length - 1], ['head', 'C:\\p\\b.md'], '„Änderungen“ zeigt „Gegen HEAD“');
        eq(one(article('p2'), 'preview__sources').hidden, true, 'nur eine Quelle: kein zweiter Umschalter');
        sw.childNodes[0].fire('click');
        eq(sw.hidden, false, 'zurück zur Vorschau: Umschalter bleibt');

        // Programmdatei aus der git-Liste ohne Änderung in der Sitzung (L-C5): Reiter „Änderungen“ mit „Gegen HEAD“.
        const before = asked.length;
        pane.openTab('p3', { path: 'C:\\p\\c.cs', kind: 'program', view: 'changes', diffSource: 'head' });
        eq(asked.slice(before), [['head', 'C:\\p\\c.cs']], 'Programmdatei: sofort angefordert');
        pane.setGitState(git(7, [{ path: 'C:\\p\\b.md', kind: 'modified' }]));
        eq(asked.slice(before + 1), [['head', 'C:\\p\\c.cs']], 'neue Version: nur der Reiter mit „Gegen HEAD“, auch verdeckt');
        """);

    [Fact]
    public void Gegen_HEAD_fragt_auch_bei_Inhaltsänderung_neu() => Check("""
        // Review vor dem Merge von 2b: Eine Inhaltsänderung an einer schon geänderten Datei bringt keine neue git-version.
        // „Gegen HEAD“ fragt deshalb auch nach dem Neulesen der Vorschau, bei neuem lastChanged, beim erneuten Zeigen und
        // mit refreshHead() (Fenster aktiviert) neu – nur Reiter, die diese Quelle zeigen.
        const asked = [];
        const pane = make({ requestDiff: (source, path) => asked.push([source, path]) });
        pane.setGitState({ state: 'ok', version: 1, changed: [{ path: 'C:\\p\\a.md', kind: 'modified' }], changedTotal: 1 });
        pane.openTab('p1', { path: 'C:\\p\\a.md', kind: 'doc', view: 'changes', diffSource: 'head' });
        showTab(pane, 'p1');
        eq(asked, [['head', 'C:\\p\\a.md']], 'erstes Zeigen: eine Anfrage');
        pane.update(ok('p1', 'C:\\p\\a.md', 'eins'));
        eq(asked.length, 1, 'erstes preview: keine neue Anfrage');
        pane.update(ok('p1', 'C:\\p\\a.md', 'zwei'));
        eq(asked.length, 2, 'neu gelesen: neu angefordert');
        const wf = last => new Map([['c:\\p\\a.md', { path: 'C:\\p\\a.md', relPath: 'a.md', hasChanges: true, lastChanged: last }]]);
        pane.syncWorkfiles(wf('t1'));
        eq(asked.length, 3, 'neues lastChanged: neu angefordert');
        pane.syncWorkfiles(wf('t1'));
        eq(asked.length, 3, 'gleiches lastChanged: keine Anfrage');
        pane.refreshHead();
        eq(asked.length, 4, 'refreshHead: der gezeigte Reiter fragt neu');
        pane.openTab('p2', { path: 'C:\\p\\b.cs', kind: 'program', view: 'changes', diffSource: 'head' });
        showTab(pane, 'p2');
        eq(asked.slice(4), [['head', 'C:\\p\\b.cs']], 'Programmdatei: eine Anfrage beim Öffnen, keine zweite beim ersten Zeigen');
        showTab(pane, 'p1');
        eq(asked.slice(5), [['head', 'C:\\p\\a.md']], 'verdeckter Reiter erneut gezeigt: neu angefordert');
        showTab(pane, 'p1');
        eq(asked.length, 6, 'schon sichtbar: keine Anfrage');
        pane.reveal('p1', { path: 'C:\\p\\a.md', view: 'changes', diffSource: 'session' });
        const before = asked.length;
        pane.update(ok('p1', 'C:\\p\\a.md', 'drei'));
        pane.syncWorkfiles(wf('t2'));
        pane.refreshHead();
        eq(asked.length, before, 'Quelle der Sitzung: kein git-diff');
        """);

    [Fact]
    public void Lesestelle_beim_Neuladen_und_Log() => Check("""
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\notes.txt', numbered(300)));
        const body = bodyOf('p1');
        eq(body.scrollTop, 0, 'Text öffnet oben');
        body.scrollTop = 149 * 18 + 5;
        body.scrollLeft = 30;
        body.fire('scroll');
        pane.update(ok('p1', 'C:\\p\\notes.txt', numbered(300).replace('Zeile 10\n', 'Zeile zehn\n')));
        eq([body.scrollTop, body.scrollLeft], [149 * 18 + 5, 30], 'Zeile 10 geändert: oberste Zeile bleibt 150');
        const drawn = one(article('p1'), 'preview__text');
        pane.update(ok('p1', 'C:\\p\\notes.txt', numbered(300).replace('Zeile 10\n', 'Zeile zehn\n')));
        eq(one(article('p1'), 'preview__text') === drawn, true, 'gleicher Inhalt: nichts neu gezeichnet');
        pane.update(ok('p1', 'C:\\p\\notes.txt', numbered(300, 101), { truncated: true, totalBytes: 3000000, firstLine: 101 }));
        eq(body.scrollTop, (150 - 101) * 18 + 5, 'neues firstLine: Lesestelle nach Zeilennummer');

        pane.openTab('p2', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p2');
        pane.update(ok('p1', 'C:\\p\\notes.txt', numbered(300, 131), { truncated: true, totalBytes: 3000000, firstLine: 131 }));
        body.scrollTop = 0; // verdeckt (display: none) verliert der Inhalt seinen Bildlauf
        showTab(pane, 'p1');
        eq(body.scrollTop, (150 - 131) * 18 + 5, 'verdeckt neu geladen: Lesestelle beim Zeigen');
        pane.update(ok('p1', 'C:\\p\\notes.txt', numbered(300, 400), { truncated: true, totalBytes: 3000000, firstLine: 400 }));
        eq(body.scrollTop, 0, 'Zeile weggefallen: Anfang');

        pane.openTab('p3', { path: 'C:\\p\\app.log', kind: 'text', view: 'preview' });
        showTab(pane, 'p3');
        const log = bodyOf('p3');
        Object.defineProperty(log, 'scrollHeight', { get: () => (byClass(article('p3'), 'preview__text')[0]?.textContent.split('\n').length ?? 0) * 18 });
        log.clientHeight = 400;
        pane.update(ok('p3', 'C:\\p\\app.log', numbered(200)));
        eq(log.scrollTop, 3600, 'Log öffnet am Ende');
        log.scrollTop = 3200;
        log.fire('scroll');
        pane.update(ok('p3', 'C:\\p\\app.log', numbered(205)));
        eq(log.scrollTop, 205 * 18, 'ganz unten: folgt der neuen letzten Zeile');
        log.scrollTop = 1000;
        log.fire('scroll');
        pane.update(ok('p3', 'C:\\p\\app.log', numbered(210)));
        eq(log.scrollTop, 1000, 'hochgerollt: bleibt stehen');

        pane.openTab('p4', { path: 'C:\\p\\m.txt', kind: 'text', view: 'preview', line: 120 });
        showTab(pane, 'p4');
        const m = bodyOf('p4');
        m.clientHeight = 300;
        pane.update(ok('p4', 'C:\\p\\m.txt', numbered(300)));
        const mark = one(article('p4'), 'preview__mark');
        eq([mark.hidden, mark.style.props['--preview-mark-index'], m.scrollTop], [false, '119', 119 * 18 - 100], 'Zeile 120 markiert, auf ein Drittel gerollt');
        pane.reveal('p4', { path: 'C:\\p\\m.txt', view: 'preview', line: 30 });
        eq([mark.style.props['--preview-mark-index'], m.scrollTop], ['29', 29 * 18 - 100], 'schon offen: neue Zeile');
        pane.reveal('p4', { path: 'C:\\p\\m.txt', view: 'preview', line: 900 });
        eq(mark.hidden, true, 'Zeile nicht im Text: keine Markierung');
        """);

    [Fact]
    public void Suche_im_Reiter() => Check("""
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\notes.txt', 'Zeile eins\nzwei ZEILE\nnichts'));
        const a = article('p1');
        const bar = one(a, 'preview__find');
        const input = one(a, 'search-bar__input');
        const count = one(a, 'search-bar__count');
        const marked = name => CSS.highlights.has(name) ? CSS.highlights.get(name).ranges.map(r => r.text) : null;
        eq([bar.hidden, pane.findOpen(), pane.closeFind()], [true, false, false], 'zu, nichts zu schließen');
        pane.openFind('zeile');
        eq(pane.findOpen(), true, 'findOpen: Suche des gezeigten Reiters offen');
        eq([bar.hidden, input.value, count.textContent, document.activeElement === input], [false, 'zeile', '1 von 2', true], 'vorbelegt, erster Treffer');
        eq([marked('preview-find'), marked('preview-find-active'), CSS.highlights.get('preview-find-active').priority], [['Zeile', 'ZEILE'], ['Zeile'], 1], 'Markierungen');
        input.fire('keydown', { key: 'Enter', shiftKey: false, isComposing: false });
        eq([count.textContent, marked('preview-find-active')], ['2 von 2', ['ZEILE']], 'Eingabe: nächster Treffer');
        pane.update(ok('p1', 'C:\\p\\notes.txt', 'Zeile eins\nzwei ZEILE\nnoch eine zeile'));
        eq([count.textContent, marked('preview-find')], ['2 von 3', ['Zeile', 'ZEILE', 'zeile']], 'neu geladen: neu gesucht, aktiver Treffer bleibt');

        pane.openTab('p2', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p2');
        eq(CSS.highlights.has('preview-find'), false, 'anderer Reiter: keine Markierungen');
        showTab(pane, 'p1');
        eq(marked('preview-find').length, 3, 'zurück: Markierungen des gezeigten Reiters');
        input.fire('keydown', { key: 'Escape', shiftKey: false, isComposing: false });
        eq([bar.hidden, CSS.highlights.has('preview-find'), document.activeElement === bodyOf('p1')], [true, false, true], 'Esc: zu, Fokus in den Inhalt');
        pane.openFind();
        eq([bar.hidden, pane.closeFind(), bar.hidden, document.activeElement === bodyOf('p1')], [false, true, true, true], 'closeFind (Esc im Inhalt)');

        // Treffer über gefärbte Abschnitte: TextViewTests.Treffer_über_gefärbte_Abschnitte.
        pane.openTab('p4', { path: 'C:\\p\\plan.md', kind: 'doc', view: 'preview', query: 'Runbook' });
        showTab(pane, 'p4');
        pane.focus();
        eq([one(article('p4'), 'preview__find').hidden, document.activeElement === bodyOf('p4')], [true, true], 'vor dem Inhalt: Fokus im Inhalt');
        pane.update(ok('p4', 'C:\\p\\plan.md', 'Ein Runbook\nmehr'));
        const input4 = one(article('p4'), 'search-bar__input');
        eq([one(article('p4'), 'preview__find').hidden, input4.value, document.activeElement === input4, one(article('p4'), 'search-bar__count').textContent],
           [false, 'Runbook', true, '1 von 1'], 'Inhaltstreffer einer Doku: Suche vorbelegt, sobald der Inhalt da ist');
        """);

    // Ein verdeckter Reiter mit offener Suche (wachsendes Log, neu gezeichnete „Änderungen“) lässt
    // die Markierungen des gezeigten stehen; nur Zeigen, Verbergen und Schließen ändern sie.
    [Fact]
    public void Verdeckter_Reiter_lässt_die_Markierungen_des_gezeigten() => Check("""
        const marked = name => CSS.highlights.has(name) ? CSS.highlights.get(name).ranges.map(r => r.text) : null;
        const change = text => ({ agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 1, diff: [{ op: '+', text }] });
        const pane = make();
        pane.openTab('p2', { path: 'C:\\p\\app.log', kind: 'text', view: 'preview' });
        showTab(pane, 'p2');
        pane.update(ok('p2', 'C:\\p\\app.log', 'Fehler eins\nFehler zwei'));
        pane.openFind('fehler');
        pane.openTab('p3', { path: 'C:\\p\\a.cs', kind: 'program', view: 'changes' });
        showTab(pane, 'p3');
        pane.setChanges({ path: 'C:\\p\\a.cs', truncated: false, changes: [change('zeile neu')] });
        pane.openFind('zeile');
        pane.openTab('p1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\notes.txt', 'Zeile eins\nzwei ZEILE'));
        pane.openFind('zeile');
        eq([marked('preview-find'), marked('preview-find-active')], [['Zeile', 'ZEILE'], ['Zeile']], 'p1 gezeigt und markiert');
        pane.update(ok('p2', 'C:\\p\\app.log', 'Fehler eins\nFehler zwei\nFehler drei'));
        eq([marked('preview-find'), marked('preview-find-active')], [['Zeile', 'ZEILE'], ['Zeile']], 'verdecktes Log wächst: Markierungen von p1 bleiben');
        pane.setChanges({ path: 'C:\\p\\a.cs', truncated: false, changes: [change('zeile neu'), change('noch eine zeile')] });
        eq(marked('preview-find'), ['Zeile', 'ZEILE'], 'verdeckte „Änderungen“ neu gezeichnet: Markierungen von p1 bleiben');
        showTab(pane, 'p2');
        eq(marked('preview-find'), ['Fehler', 'Fehler', 'Fehler'], 'Zeigen: Markierungen des gezeigten Reiters, verdeckt neu gesucht');
        showTab(pane, 'p3');
        eq(marked('preview-find'), ['zeile', 'zeile'], '„Änderungen“ verdeckt neu gesucht (+zeile neu, +noch eine zeile)');
        pane.hide();
        eq(CSS.highlights.has('preview-find'), false, 'Verbergen löscht');
        showTab(pane, 'p1');
        eq(marked('preview-find').length, 2, 'Zeigen malt');
        pane.closeTab('p1');
        eq([CSS.highlights.has('preview-find'), CSS.highlights.has('preview-find-active')], [false, false], 'Schließen des gezeigten löscht');
        """);

    // Verschwindet ein fokussierter Knopf durch eine Host-Nachricht (Hinweiszeile, Umschalter,
    // Block der „Änderungen“), bleibt der Fokus im Reiter (Inhalt) – sonst wirkten Esc, Strg+Tab, Strg+W nicht mehr.
    [Fact]
    public void Fokus_fällt_nicht_ins_Nichts_wenn_ein_Knopf_verschwindet() => Check("""
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\notes.txt', 'eins'));
        pane.update(state('p1', 'C:\\p\\notes.txt', 'missing'));
        one(article('p1'), 'preview__note').childNodes[2].focus();
        pane.update(ok('p1', 'C:\\p\\notes.txt', 'eins'));
        eq([one(article('p1'), 'preview__note').hidden, document.activeElement === bodyOf('p1')], [true, true], 'Hinweiszeile weg: Fokus in den Inhalt');

        pane.openTab('p2', { path: 'C:\\p\\plan.md', kind: 'doc', view: 'preview' });
        showTab(pane, 'p2');
        pane.update(ok('p2', 'C:\\p\\plan.md', '# Plan'));
        pane.syncWorkfiles(new Map([['c:\\p\\plan.md', { path: 'C:\\p\\plan.md', hasChanges: true, lastChanged: 'a' }]]));
        const sw = one(article('p2'), 'preview__switch');
        sw.childNodes[0].focus();
        pane.syncWorkfiles(new Map());
        eq([sw.hidden, document.activeElement === bodyOf('p2')], [true, true], 'Umschalter weg: Fokus in den Inhalt');

        pane.openTab('p3', { path: 'C:\\p\\a.cs', kind: 'program', view: 'changes' });
        showTab(pane, 'p3');
        const change = { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 4, diff: [{ op: '+', text: 'z' }] };
        pane.setChanges({ path: 'C:\\p\\a.cs', truncated: false, changes: [change] });
        buttons(one(article('p3'), 'change-block'), 'Im Editor öffnen')[0].focus();
        pane.setChanges({ path: 'C:\\p\\a.cs', truncated: false, changes: [change, change] });
        eq(document.activeElement === bodyOf('p3'), true, '„Änderungen“ neu gezeichnet: Fokus in den Inhalt');

        const outside = new FakeElement('textarea');
        outside.focus();
        pane.setChanges({ path: 'C:\\p\\a.cs', truncated: false, changes: [change] });
        eq(document.activeElement === outside, true, 'Fokus außerhalb des Reiters bleibt, wo er ist');
        const reveal = buttons(one(article('p3'), 'preview__head'), 'Im Explorer zeigen')[0];
        reveal.focus();
        pane.setChanges({ path: 'C:\\p\\a.cs', truncated: false, changes: [change, change] });
        eq(document.activeElement === reveal, true, 'sichtbarer Knopf behält den Fokus');
        """);

    // ---------- Abdocken ----------

    // Optionen sessionSource false, look und surface. Ohne Quelle
    // „In der Sitzung“ beginnt jeder Reiter mit „Gegen HEAD“ (auch gegen eine Anfrage mit „session“), schickt nie file-changes und
    // zeigt keinen Umschalter der Quellen; look.title 'split' zeigt Name über Ordner, look.icons Symbol und Wort je Knopf.
    private const string CentralLook = """
        const CENTRAL = { sessionSource: false, surface: 'central',
          look: { title: 'split', iconClass: 'wb-icon', icons: { edit: 'E', reveal: 'R', copy: 'C', copied: 'K' } } };
        """;

    [Fact]
    public void Optionen_der_Zentrale_ohne_Sitzung_mit_Name_und_Symbolen() => Check(CentralLook + """
        const asked = [];
        const pane = make({ ...CENTRAL, requestDiff: (source, path) => asked.push([source, path]) });
        pane.syncWorkfiles(new Map([['c:\\p\\docs\\a.md', { path: 'C:\\p\\docs\\a.md', relPath: 'docs\\a.md', hasChanges: true, lastChanged: 'x' }]]));
        pane.setGitState({ state: 'ok', version: 1, changed: [{ path: 'C:\\p\\docs\\a.md', kind: 'modified' }], changedTotal: 1 });
        pane.openTab('z1', { path: 'C:\\p\\docs\\a.md', kind: 'doc', view: 'changes', diffSource: 'session' });
        showTab(pane, 'z1');
        eq([asked, sent.filter(([t]) => t === 'file-changes').length], [[['head', 'C:\\p\\docs\\a.md']], 0],
          'ohne Quelle „In der Sitzung“: „Gegen HEAD“, nie file-changes – auch bei hasChanges und diffSource session');
        eq(one(article('z1'), 'preview__sources').hidden, true, 'kein Umschalter der Quellen');
        eq(one(article('z1'), 'preview__sources').childNodes.length, 0, 'ohne Quelle „In der Sitzung“ keine Knöpfe');
        pane.reveal('z1', { diffSource: 'session' });
        eq([asked.length, sent.filter(([t]) => t === 'file-changes').length], [1, 0], 'reveal mit session: ohne Wirkung');
        pane.update(ok('z1', 'C:\\p\\docs\\a.md', 'x', { relPath: 'docs\\a.md' }));
        const head = one(article('z1'), 'preview__head');
        eq([one(head, 'preview__name').textContent, one(head, 'preview__dir').textContent, one(head, 'preview__dir').hidden,
            one(head, 'preview__path').getAttribute('title')],
          ['a.md', 'docs', false, 'C:\\p\\docs\\a.md'], 'Name über dem Ordner, voller Pfad im title');
        pane.openTab('z2', { path: 'C:\\p\\top.txt', kind: 'text', view: 'preview' });
        pane.update(ok('z2', 'C:\\p\\top.txt', 'x', { relPath: 'top.txt' }));
        eq([one(article('z2'), 'preview__name').textContent, one(article('z2'), 'preview__dir').hidden], ['top.txt', true], 'im Wurzelordner ohne Ordner');
        const labels = walk(head, n => n.tagName === 'BUTTON' && n.className.includes('preview__action'))
          .map(b => [b.childNodes[0].className, b.childNodes[0].getAttribute('aria-hidden'), b.childNodes[0].textContent, b.childNodes[1].textContent]);
        eq(labels, [['wb-icon', 'true', 'E', 'Im Editor öffnen'], ['wb-icon', 'true', 'R', 'Im Explorer zeigen'], ['wb-icon', 'true', 'C', 'Pfad kopieren']],
          'Knöpfe der Kopfzeile mit Symbol (aria-hidden) und Wort');
        const copy = walk(head, n => n.tagName === 'BUTTON' && n.textContent.endsWith('Pfad kopieren'))[0];
        copy.fire('click');
        eq([copy.childNodes[0].textContent, copy.childNodes[1].textContent, sent.at(-1)], ['K', 'Kopiert', ['clipboard-write', { text: 'C:\\p\\docs\\a.md' }]], 'Kopiert mit Haken');
        advance(1500);
        eq([copy.childNodes[0].textContent, copy.childNodes[1].textContent], ['C', 'Pfad kopieren'], 'danach wieder Symbol und Wort');

        // Ohne Optionen wie bisher (Schublade, Vorschaufenster): Quelle „In der Sitzung“, Pfad als ein Text, Knöpfe nur Wort.
        const plain = make({ requestDiff: (source, path) => asked.push([source, path]) });
        plain.syncWorkfiles(new Map([['c:\\p\\b.md', { path: 'C:\\p\\b.md', relPath: 'b.md', hasChanges: true, lastChanged: 'y' }]]));
        sent.length = 0;
        plain.openTab('p9', { path: 'C:\\p\\b.md', kind: 'doc', view: 'changes' });
        eq(sent.filter(([t]) => t === 'file-changes'), [['file-changes', { path: 'C:\\p\\b.md' }]], 'Standard: Quelle „In der Sitzung“');
        eq([one(article('p9'), 'preview__name'), one(article('p9'), 'preview__path').textContent], [undefined, 'b.md'], 'Standard: ein Pfadtext');
        eq(buttons(one(article('p9'), 'preview__head'), 'Im Editor öffnen').length, 1, 'Standard: Knopf nur mit dem Wort');
        """);

    // look.headIcon setzt vor den Namen das Art-Symbol 20 (markdown, program, sonst text); ohne die Option
    // (Hauptfenster, Zentrale) kein Knoten.
    [Fact]
    public void Option_headIcon_setzt_das_Art_Symbol_vor_den_Namen() => Check(CentralLook + """
        const win = make({ look: { ...CENTRAL.look, headIcon: true } });
        const cases = [['h1', 'C:\\p\\a.md', 'doc', ICONS.markdown], ['h2', 'C:\\p\\a.cs', 'program', ICONS.program], ['h3', 'C:\\p\\a.txt', 'text', ICONS.text]];
        const seen = [];
        for (const [id, path, kind] of cases) {
          win.openTab(id, { path, kind, view: 'preview' });
          win.update(ok(id, path, 'x', { relPath: 'a' }));
          const head = one(article(id), 'preview__head');
          const first = head.childNodes[0];
          seen.push([first.className, first.getAttribute('aria-hidden'), first.textContent,
            walk(head.childNodes[1], n => n === one(head, 'preview__name')).length, head.childNodes[1].className.includes('preview__path')]);
        }
        eq(seen, cases.map(c => ['wb-icon wb-icon--head', 'true', c[3], 1, true]), 'Art-Symbol 20 vor dem Pfad mit dem Namen');
        const central = make({ look: CENTRAL.look });
        central.openTab('c1', { path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        const chead = one(article('c1'), 'preview__head');
        eq([chead.childNodes[0].className.includes('preview__path'), chead.childNodes.filter(n => n.className.split(' ').includes('wb-icon--head')).length],
          [true, 0], 'ohne die Option kein Knoten (Zentrale)');
        const plain = make({});
        plain.openTab('m1', { path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        eq(one(article('m1'), 'preview__head').childNodes[0].className, 'preview__path', 'ohne look wie bisher (Hauptfenster)');
        """);

    [Fact]
    public void Option_surface_setzt_data_surface_am_Rahmen() => CheckMarkdown(CentralLook + """
        const pane = makeMd(CENTRAL);
        pane.openTab('z1', { path: PLAN, kind: 'doc', view: 'preview' });
        showTab(pane, 'z1');
        pane.update(ok('z1', PLAN, '# Plan'));
        eq(frameOf('z1').srcdoc.includes('data-theme="dark" data-surface="central"'), true, 'Rahmen der Zentrale mit data-surface');
        const other = makeMd();
        other.openTab('p1', { path: PLAN, kind: 'doc', view: 'preview' });
        other.update(ok('p1', PLAN, '# Plan'));
        eq(frameOf('p1').srcdoc.includes('data-surface'), false, 'ohne Option kein data-surface');
        """);

    // look.markNumber (Nummer in der Markierung), request.highlight mit look.highlight, look.changes (Symbol statt Zeichen, Knopf mit Symbol, bei einem Block keiner), Titel „Änderungen“
    // ohne Quelle „In der Sitzung“; ohne Optionen wie bisher.
    [Fact]
    public void Markierung_mit_Nummer_passiver_Suchtext_und_Bloecke_der_Zentrale() => Check("""
        const asked = [];
        const pane = make({ sessionSource: false, requestDiff: (source, path) => asked.push([source, path]),
          look: { iconClass: 'wb-icon', markNumber: true, highlight: true,
            changes: { editIcon: 'I', dropSingleEdit: true } } });
        pane.openTab('z1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview', line: 2, highlight: 'Zeile' });
        showTab(pane, 'z1');
        pane.update(ok('z1', 'C:\\p\\notes.txt', numbered(3)));
        const mark = one(article('z1'), 'preview__mark');
        eq([mark.hidden, mark.textContent], [false, '2'], 'die Markierung trägt die Zeilennummer');
        eq([CSS.highlights.get('preview-find').ranges.length, one(article('z1'), 'preview__find').hidden], [3, true],
          'Suchtext passiv markiert (alle Treffer), die Leiste bleibt zu');
        pane.update(ok('z1', 'C:\\p\\notes.txt', numbered(4)));
        eq(CSS.highlights.get('preview-find').ranges.length, 4, 'nach dem Neulesen neu markiert');
        pane.reveal('z1', { highlight: null });
        eq(CSS.highlights.get('preview-find') ?? null, null, 'reveal ohne Suchtext nimmt die Markierung weg');
        eq(buttons(one(article('z1'), 'preview__head'), 'Änderungen')[0].getAttribute('title'), 'Änderungen dieser Datei gegen HEAD',
          'ohne Quelle „In der Sitzung“ nennt der Umschalter nur „gegen HEAD“ (UX K4)');

        pane.openTab('z2', { path: 'C:\\p\\c.cs', kind: 'program', view: 'changes', diffSource: 'head' });
        showTab(pane, 'z2');
        const block = (symbol, line) => ({ symbol, title: 'Gegen HEAD', meta: '+1 −0', line, rows: [{ text: '+x', cls: 'add' }] });
        pane.setDiff('C:\\p\\c.cs', 'head', { blocks: [block('deleted', 3)], note: '', empty: false });
        const one1 = one(article('z2'), 'change-block');
        eq([one(one1, 'change-block__symbol').textContent, one(one1, 'change-block__symbol').className, walk(one1, n => n.tagName === 'BUTTON').length],
          [ICONS.deleted, 'change-block__symbol wb-icon', 0], 'ein Block: Symbol der Art aus ICONS (Name im Block), ohne eigenen Knopf (der Kopf öffnet dort)');
        pane.setDiff('C:\\p\\c.cs', 'head', { blocks: [block('deleted', 3), block('?', 9)], note: '', empty: false });
        const edits = walk(article('z2'), n => n.tagName === 'BUTTON' && n.className.includes('preview__action') && n.parentNode.className === 'change-block__head');
        eq(edits.map(b => [b.childNodes[0].textContent, b.childNodes[0].getAttribute('aria-hidden'), b.childNodes[1].textContent]),
          [['I', 'true', 'Im Editor öffnen'], ['I', 'true', 'Im Editor öffnen']], 'mehrere Blöcke: Knopf mit Symbol und Wort');
        eq(byClass(article('z2'), 'change-block__symbol').map(n => n.textContent), [ICONS.deleted, ICONS.changed], 'unbekannter Name: das Symbol „geändert“');
        edits[1].fire('click');
        eq(sent.at(-1), ['open-file', { path: 'C:\\p\\c.cs', line: 9 }], 'Knopf öffnet an der Zeile seines Blocks');

        // Ohne Optionen wie bisher: keine Nummer in der Markierung, keine passive Markierung, Zeichen und Knopf je Block.
        const plain = make({ requestDiff: () => {} });
        plain.openTab('p9', { path: 'C:\\p\\n.txt', kind: 'text', view: 'preview', line: 2, highlight: 'Zeile' });
        showTab(plain, 'p9');
        plain.update(ok('p9', 'C:\\p\\n.txt', numbered(3)));
        eq(one(article('p9'), 'preview__mark').textContent, '', 'Standard: Markierung ohne Nummer');
        eq(CSS.highlights.get('preview-find')?.ranges.length ?? 0, 0, 'Standard: request.highlight markiert nichts (nur mit look.highlight; Code N-4)');
        """);

    // Die Symbole der Hinweiszeile sind Standard (aus ICONS, Klasse wb-icon); die Option look.notes gibt es nicht mehr.
    [Fact]
    public void Hinweiszeile_mit_Symbolen() => Check("""
        const plain = make({});
        plain.openTab('p1', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview' });
        showTab(plain, 'p1');
        plain.update({ tab: 'p1', path: 'C:\\p\\b.txt', state: 'missing' });
        const sym = one(article('p1'), 'preview__note-symbol');
        eq([sym.textContent, sym.className, sym.getAttribute('aria-hidden')], [ICONS.warn, 'preview__note-symbol wb-icon', 'true'], 'warn: Symbol der Symbolschrift ohne jede Option');
        plain.update({ tab: 'p1', path: 'C:\\p\\b.txt', state: 'error', reason: 'Zugriff verweigert' });
        eq(sym.textContent, ICONS.error, 'error');
        plain.update({ tab: 'p1', path: 'C:\\p\\b.txt', state: 'ok', text: '', binary: true, truncated: false, totalBytes: 9, firstLine: 1 });
        eq(sym.textContent, ICONS.info, 'info');
        eq(new Set([ICONS.info, ICONS.warn, ICONS.error]).size, 3, 'drei verschiedene Symbole der Hinweiszeile');
        // look.notes wirkt nicht mehr: Zentrale und Cockpit zeigen dieselben Symbole.
        const legacy = make({ look: { notes: { warn: 'W' }, iconClass: 'x' } });
        legacy.openTab('p2', { path: 'C:\\p\\c.txt', kind: 'text', view: 'preview' });
        showTab(legacy, 'p2');
        legacy.update({ tab: 'p2', path: 'C:\\p\\c.txt', state: 'missing' });
        eq(one(article('p2'), 'preview__note-symbol').textContent, ICONS.warn, 'look.notes ist ohne Wirkung');
        """);

    // „Vorschau | Änderungen“ und „In der Sitzung | Gegen HEAD“ als Radiogruppen mit rollendem tabindex;
    // Pfeile, Pos1 und Ende wählen beim Bewegen (wie ein Klick) und fokussieren die gewählte Stellung.
    [Fact]
    public void Umschalter_als_Radiogruppe_mit_Pfeiltasten() => Check("""
        const asked = [];
        const pane = make({ requestDiff: (source, path) => asked.push([source, path]) });
        pane.setGitState({ state: 'ok', version: 1, changed: [{ path: 'C:\\p\\a.md', kind: 'modified' }], changedTotal: 1 });
        pane.syncWorkfiles(new Map([['c:\\p\\a.md', { path: 'C:\\p\\a.md', relPath: 'a.md', hasChanges: true, lastChanged: 'x' }]]));
        pane.openTab('p1', { path: 'C:\\p\\a.md', kind: 'doc', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\a.md', '# A'));
        const a = article('p1');
        const sw = one(a, 'preview__switch');
        const shape = group => [group.getAttribute('role'), group.getAttribute('aria-label'),
          group.childNodes.map(n => [n.getAttribute('role'), n.getAttribute('aria-checked'), n.getAttribute('tabindex'), n.tagName, n.getAttribute('type')])];
        eq(shape(sw), ['radiogroup', 'Ansicht', [['radio', 'true', '0', 'BUTTON', 'button'], ['radio', 'false', '-1', 'BUTTON', 'button']]],
          'Vorschau gewählt: genau eine Haltestelle');
        const key = (node, name, more = {}) => node.fire('keydown', { key: name, ctrlKey: false, altKey: false, metaKey: false, shiftKey: false, isComposing: false, ...more });
        sent.length = 0;
        const right = key(sw.childNodes[0], 'ArrowRight');
        eq([right.prevented, shape(sw)[2].map(o => [o[1], o[2]]), document.activeElement === sw.childNodes[1], sent],
          [true, [['false', '-1'], ['true', '0']], true, [['file-changes', { path: 'C:\\p\\a.md' }]]], 'Pfeil rechts wählt „Änderungen“, zeigt sie wie ein Klick und fokussiert');
        key(sw.childNodes[1], 'ArrowRight');
        eq(shape(sw)[2].map(o => o[1]), ['false', 'true'], 'am Ende kein Umlauf');
        key(sw.childNodes[1], 'ArrowLeft');
        eq([shape(sw)[2].map(o => o[1]), document.activeElement === sw.childNodes[0]], [['true', 'false'], true], 'Pfeil links zurück zur Vorschau');
        key(sw.childNodes[0], 'End');
        eq(shape(sw)[2].map(o => o[1]), ['false', 'true'], 'Ende');
        key(sw.childNodes[1], 'Home');
        eq(shape(sw)[2].map(o => o[1]), ['true', 'false'], 'Pos1');
        const other = key(sw.childNodes[0], 'ArrowRight', { ctrlKey: true });
        eq([other.prevented, shape(sw)[2].map(o => o[1])], [false, ['true', 'false']], 'mit Strg keine Wahl');
        eq(key(sw.childNodes[0], 'x').prevented, false, 'andere Taste unberührt');

        // Quellen: beide gehen (Sitzung und git), in „Änderungen“ sichtbar.
        sw.childNodes[1].fire('click');
        const sources = one(a, 'preview__sources');
        eq(shape(sources), ['radiogroup', 'Quelle der Änderungen', [['radio', 'true', '0', 'BUTTON', 'button'], ['radio', 'false', '-1', 'BUTTON', 'button']]],
          'Quellen: Radiogruppe, „In der Sitzung“ gewählt');
        asked.length = 0;
        const next = key(sources.childNodes[0], 'ArrowRight');
        eq([next.prevented, shape(sources)[2].map(o => [o[1], o[2]]), asked, document.activeElement === sources.childNodes[1]],
          [true, [['false', '-1'], ['true', '0']], [['head', 'C:\\p\\a.md']], true], 'Pfeil rechts wählt „Gegen HEAD“ und fordert sie an');
        key(sources.childNodes[1], 'ArrowLeft');
        eq(shape(sources)[2].map(o => o[1]), ['true', 'false'], 'Pfeil links zurück');
        sent.length = 0;
        key(sources.childNodes[0], 'ArrowRight');
        eq(sent, [], 'Quelle head: keine Anfrage an file-changes');
        """);

    // „Datei nicht gefunden.“ ohne Inhalt – kein Umschalter „Vorschau | Änderungen“.
    [Fact]
    public void Fehlende_Datei_ohne_Umschalter() => Check("""
        const pane = make();
        pane.syncWorkfiles(new Map([['c:\\p\\a.txt', { path: 'C:\\p\\a.txt', relPath: 'a.txt', hasChanges: true, lastChanged: 'x' }]]));
        pane.openTab('p1', { path: 'C:\\p\\a.txt', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        const sw = one(article('p1'), 'preview__switch');
        eq(sw.hidden, false, 'mit Änderungen: Umschalter');
        pane.update({ tab: 'p1', path: 'C:\\p\\a.txt', state: 'missing' });
        eq([one(article('p1'), 'preview__note-text').textContent, sw.hidden], ['Datei nicht gefunden.', true], 'fehlt ohne Inhalt: kein Umschalter');
        pane.update(ok('p1', 'C:\\p\\a.txt', 'eins'));
        eq(sw.hidden, false, 'wieder da: Umschalter zurück');
        pane.update({ tab: 'p1', path: 'C:\\p\\a.txt', state: 'missing' });
        eq([one(article('p1'), 'preview__note-text').textContent, sw.hidden], ['Die Datei ist nicht mehr da (gelöscht oder umbenannt).', false],
          'fehlt mit Inhalt: der Umschalter bleibt nach canSwitch');
        """);

    // Titel und Chips der Änderungen mit Umbruchstellen (<wbr> nach / \ . - _).
    [Fact]
    public void Umbruchstellen_in_Titel_und_Chips_der_Aenderungen() => Check("""
        const wbrs = node => walk(node, n => n.tagName === 'WBR').length;
        const pane = make({ sessionSource: false, look: { title: 'split' } });
        pane.openTab('z1', { path: 'C:\\p\\docs\\lange-datei_name.md', kind: 'doc', view: 'changes', diffSource: 'head' });
        showTab(pane, 'z1');
        pane.update(ok('z1', 'C:\\p\\docs\\lange-datei_name.md', 'x', { relPath: 'docs\\lange-datei_name.md' }));
        const head = one(article('z1'), 'preview__head');
        eq([one(head, 'preview__name').textContent, one(head, 'preview__dir').textContent, wbrs(one(head, 'preview__name')) > 0], ['lange-datei_name.md', 'docs', true],
          'Titel in der Form split: Text gleich, Umbruchstellen im Namen');
        pane.setDiff('C:\\p\\docs\\lange-datei_name.md', 'head', { blocks: [{ symbol: 'changed', title: 'general-purpose_agent', meta: '+1 −0', line: 1, rows: [{ text: '+x', cls: 'add' }] }], note: '', empty: false });
        const block = one(article('z1'), 'change-block');
        eq([one(block, 'change-block__title').textContent, wbrs(one(block, 'change-block__title')) > 0, one(block, 'change-block__label').textContent],
          ['general-purpose_agent', true, 'general-purpose_agent · +1 −0'], 'Chip der Änderungen: Umbruchstellen, Text unverändert');
        """);

    // look.editGate – kein „Im Editor öffnen“ im Kopf, solange die Datei
    // fehlt (request.canOpen false oder Zustand missing); look.noteActions false – Hinweiszeile ohne Knöpfe; nach Strg+F und Esc
    // bleibt die passive Markierung weg, auch nach dem Neulesen; ohne Optionen wie bisher.
    [Fact]
    public void Kein_Editor_fuer_fehlende_Datei_Hinweis_ohne_Knoepfe_und_Markierung_nach_Esc() => Check("""
        const headButton = (id, word) => walk(one(article(id), 'preview__head'), n => n.tagName === 'BUTTON' && n.textContent.includes(word))[0];
        const noteButtons = id => walk(one(article(id), 'preview__note'), n => n.tagName === 'BUTTON');
        const pane = make({ sessionSource: false, look: { editGate: true, noteActions: false, highlight: true } });
        pane.openTab('z1', { path: 'C:\\p\\alt.cs', kind: 'program', view: 'changes', diffSource: 'head', canOpen: false });
        showTab(pane, 'z1');
        eq([headButton('z1', 'Im Editor öffnen').hidden, headButton('z1', 'Im Explorer zeigen').hidden], [true, false],
          'canOpen false (gelöscht): kein „Im Editor öffnen“, „Im Explorer zeigen“ bleibt');
        pane.openTab('z2', { path: 'C:\\p\\a.txt', kind: 'text', view: 'preview', highlight: 'Zeile' });
        showTab(pane, 'z2');
        pane.update(ok('z2', 'C:\\p\\a.txt', numbered(3)));
        eq(headButton('z2', 'Im Editor öffnen').hidden, false, 'vorhandene Datei: der Knopf ist da');
        eq(CSS.highlights.get('preview-find').ranges.length, 3, 'passiv markiert (look.highlight)');
        pane.update({ type: 'preview', tab: 'z2', path: 'C:\\p\\a.txt', state: 'missing' });
        eq([headButton('z2', 'Im Editor öffnen').hidden, noteButtons('z2').map(b => b.hidden)], [true, [true, true]],
          'fehlt: kein Knopf im Kopf, die Hinweiszeile trägt keine Knöpfe');
        pane.update(ok('z2', 'C:\\p\\a.txt', numbered(3)));
        eq(headButton('z2', 'Im Editor öffnen').hidden, false, 'wieder da: der Knopf auch');
        pane.reveal('z2', { canOpen: false });
        eq(headButton('z2', 'Im Editor öffnen').hidden, true, 'reveal mit canOpen false nimmt ihn weg');
        pane.reveal('z2', { canOpen: true });
        eq(headButton('z2', 'Im Editor öffnen').hidden, false, 'und canOpen true bringt ihn zurück');
        // Code N-2: Strg+F, dann Esc – die passive Markierung bleibt weg, auch wenn die Datei neu gelesen wird.
        pane.openFind();
        eq(pane.closeFind(), true, 'Suche geschlossen');
        pane.update(ok('z2', 'C:\\p\\a.txt', numbered(4)));
        eq(CSS.highlights.get('preview-find')?.ranges.length ?? 0, 0, 'nach dem Schließen: auch nach dem Neulesen keine passive Markierung');

        // Ohne Optionen wie bisher (Schublade, Vorschaufenster).
        const plain = make({});
        plain.openTab('p1', { path: 'C:\\p\\alt.cs', kind: 'program', view: 'changes', diffSource: 'head', canOpen: false });
        showTab(plain, 'p1');
        eq(headButton('p1', 'Im Editor öffnen').hidden, false, 'ohne Option: canOpen ändert den Kopf nicht');
        plain.openTab('p2', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview', highlight: 'Zeile' });
        showTab(plain, 'p2');
        plain.update(ok('p2', 'C:\\p\\b.txt', numbered(3)));
        eq(CSS.highlights.get('preview-find')?.ranges.length ?? 0, 0, 'ohne Option: request.highlight markiert nichts (Code N-4)');
        plain.update({ type: 'preview', tab: 'p2', path: 'C:\\p\\b.txt', state: 'missing' });
        eq([headButton('p2', 'Im Editor öffnen').hidden, noteButtons('p2').map(b => b.hidden)], [false, [false, true]],
          'ohne Option: fehlt → „Im Editor öffnen“ im Kopf und in der Hinweiszeile wie bisher');
        """);

    private static void CheckDock(string body) => JsModule.Load("preview-pane.js", "preview-dock-state.js", "icons.js").Check(FakeDom + body);

    [Fact]
    public void Knopf_Abdocken_am_Ende_der_Kopfzeile() => CheckDock("""
        const enter = (node, repeat = false) => node.fire('keydown', { key: 'Enter', repeat, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });
        const pressed = [];
        const pane = make({ dock: { ...DOCK_OUT, onPress: id => pressed.push(id) } });
        pane.openTab('p1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'preview' });
        const head = one(article('p1'), 'preview__head');
        const dock = head.childNodes.at(-1);
        const dockWord = node => one(node, 'preview__label').textContent;
        const dockIcon = node => one(node, 'wb-icon');
        eq([dock.tagName, dock.className, dockWord(dock), dockIcon(dock).textContent, dockIcon(dock).getAttribute('aria-hidden'), dock.getAttribute('title'), dock.getAttribute('aria-label'), dock.getAttribute('type')],
           ['BUTTON', 'button preview__action preview__dock', 'Abdocken', ICONS.release, 'true', 'In einem eigenen Fenster zeigen', 'Abdocken', 'button'], 'letzter Knopf der Kopfzeile: Symbol und Wort „Abdocken“');
        eq(head.childNodes.at(-2).textContent, 'Pfad kopieren', 'gleich nach „Pfad kopieren“');
        sent.length = 0;
        dock.fire('click');
        eq(pressed, ['p1'], 'Klick: onPress mit der Kennung des Reiters');
        const first = enter(dock);
        eq([pressed, first.prevented], [['p1', 'p1'], true], 'Eingabetaste (ohne Klick des Browsers)');
        enter(dock, true);
        enter(dock, true);
        eq([pressed.length, sent], [2, []], 'gehaltene Eingabetaste wirkt einmal; die Vorschau selbst schickt nichts');
        pane.openTab('p2', { path: 'C:\\p\\a.cs', kind: 'program', view: 'changes' });
        one(article('p2'), 'preview__head').childNodes.at(-1).fire('click');
        eq(pressed.at(-1), 'p2', 'auch für Programmdateien');

        const back = [];
        const docked = make({ dock: { ...DOCK_IN, onPress: id => back.push(id) } });
        docked.openTab('p3', { path: 'C:\\p\\plan.md', kind: 'doc', view: 'preview' });
        const andock = one(article('p3'), 'preview__head').childNodes.at(-1);
        andock.fire('click');
        eq([dockWord(andock), dockIcon(andock).textContent, andock.getAttribute('title'), andock.getAttribute('aria-label'), back],
           ['Andocken', ICONS.reframe, 'Zurück in die Reiterleiste des Cockpits', 'Andocken', ['p3']], 'Vorschaufenster: „Andocken“ mit Symbol');

        const plain = make();
        plain.openTab('p4', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview' });
        eq([byClass(article('p4'), 'preview__dock').length, one(article('p4'), 'preview__head').childNodes.at(-1).textContent], [0, 'Pfad kopieren'],
           'ohne dock kein Knopf');
        """);

    [Fact]
    public void Schnappschuss_für_Text_Änderungen_und_Markdown() => CheckMarkdown("""
        const asked = [];
        const pane = makeMd({ requestDiff: (source, path) => asked.push([source, path]) });
        const TXT = 'C:\\p\\notes.txt';
        const base = { view: 'preview', diffSource: 'session', line: null, offset: 0, top: null, left: 0, end: false, anchor: null, query: null };
        pane.openTab('p1', { path: TXT, kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', TXT, numbered(100)));
        const body = bodyOf('p1');
        body.clientHeight = 400;
        body.scrollTop = 39 * 18 + 5;
        body.scrollLeft = 12;
        body.fire('scroll');
        const textState = { ...base, line: 40, offset: 5, left: 12 };
        eq(pane.snapshot('p1'), { path: TXT, kind: 'text', state: textState }, 'Text: Zeile 40, Rest 5, waagerecht 12');
        pane.openFind('Zeile 45'); // Treffer im Blick: die Suche rollt nicht
        eq(pane.snapshot('p1').state, { ...textState, query: 'Zeile 45' }, 'offene Suche: query');
        pane.closeFind();
        eq(pane.snapshot('p1').state, textState, 'geschlossene Suche: query null');

        // „Änderungen“ einer Doku: die Markdown-Ansicht ist dann freigegeben (V19, K10), keine Sprungmarke.
        pane.openTab('p2', { path: PLAN, kind: 'doc', view: 'preview' });
        showTab(pane, 'p2');
        eq(pane.snapshot('p1').state, textState, 'verdeckter Text-Reiter: die gemerkte Lesestelle');
        pane.update(ok('p2', PLAN, '# Plan'));
        loadFrame(frameOf('p2'), planDoc());
        pane.reveal('p2', { path: PLAN, view: 'changes', diffSource: 'head' });
        pane.setDiff(PLAN, 'head', { blocks: [{ symbol: 'Q', title: 'Gegen HEAD', meta: '+1 −0', line: 3, rows: [{ text: '+x', cls: 'add' }] }], note: '', empty: false });
        bodyOf('p2').scrollTop = 120;
        bodyOf('p2').fire('scroll');
        eq([asked, pane.snapshot('p2')], [[['head', PLAN]], { path: PLAN, kind: 'doc', state: { ...base, view: 'changes', diffSource: 'head', top: 120 } }],
           '„Änderungen“ mit Quelle „Gegen HEAD“: Pixel, keine Zeile, keine Sprungmarke');

        // Markdown: Pixel und Sprungmarke der obersten Überschrift (Q4).
        const MD = 'C:\\p\\docs\\b.md';
        pane.openTab('p3', { path: MD, kind: 'doc', view: 'preview' });
        showTab(pane, 'p3');
        pane.update(ok('p3', MD, '# B'));
        const heads = [['abschnitt-1', -200], ['abschnitt-2', -5], ['abschnitt-3', 300]].map(([id, top]) => {
          const e = h('h2', { 'data-anchor': id }, id);
          e.rect = { top, bottom: top + 20, left: 0, right: 100, height: 20 };
          return e;
        });
        const win = loadFrame(frameOf('p3'), frameDoc(...heads));
        win.scrollTo(0, 640);
        win.fire('scroll');
        eq(pane.snapshot('p3'), { path: MD, kind: 'doc', state: { ...base, top: 640, anchor: 'abschnitt-2' } }, 'Markdown: topAnchor „abschnitt-2“');
        eq(pane.snapshot('p7'), null, 'unbekannte Kennung');
        """);

    // Wer abdockt, bevor der Inhalt da ist bzw. die angefragte Lesestelle angewandt
    // wurde, liest im Fenster dort weiter, wo er hinwollte – der Schnappschuss nimmt dann initialPos, eine noch
    // nicht gesetzte Zeile, pendingAnchor und pendingQuery statt der (leeren) Lesestelle der Ansicht.
    [Fact]
    public void Abdocken_vor_dem_Laden_behält_Lesestelle_Sprungmarke_und_Suche() => CheckMarkdown("""
        const base = { view: 'preview', diffSource: 'session', line: null, offset: 0, top: null, left: 0, end: false, anchor: null, query: null };
        const pane = makeMd();
        const TXT = 'C:\\p\\notes.txt';
        pane.openTab('p1', { path: TXT, kind: 'text', view: 'preview', pos: { kind: 'anchor', anchor: { line: 40, offset: 5 }, left: 3 }, query: 'Zeile' });
        showTab(pane, 'p1');
        eq(pane.snapshot('p1'), { path: TXT, kind: 'text', state: { ...base, line: 40, offset: 5, left: 3, query: 'Zeile' } },
           'Text vor dem Inhalt: Lesestelle und Suche der Anfrage');
        pane.update(ok('p1', TXT, numbered(100)));
        eq(pane.snapshot('p1').state, { ...base, line: 40, offset: 5, left: 3, query: 'Zeile' }, 'gezeichnet, Suche wartet auf den Fokus: weiter mitgenommen');
        bodyOf('p1').scrollTop = 10 * 18;
        eq(pane.snapshot('p1').state.line, 11, 'danach die gelebte Lesestelle');

        pane.openTab('p2', { path: 'C:\\p\\c.txt', kind: 'text', view: 'preview', line: 70 });
        showTab(pane, 'p2');
        eq(pane.snapshot('p2').state, { ...base, line: 70 }, 'Zeile der Anfrage (Inhaltstreffer) vor dem Inhalt');

        pane.openTab('p3', { path: 'C:\\p\\a.cs', kind: 'program', view: 'changes', pos: { kind: 'top', top: 120, left: 4 } });
        showTab(pane, 'p3');
        eq(pane.snapshot('p3').state, { ...base, view: 'changes', top: 120, left: 4 }, '„Änderungen“ vor dem Zeichnen');

        pane.openTab('p4', { path: PLAN, kind: 'doc', view: 'preview', pos: { kind: 'top', top: 300, left: 0 }, anchor: 'start', query: 'Plan' });
        showTab(pane, 'p4');
        const md = { ...base, top: 300, anchor: 'start', query: 'Plan' };
        eq(pane.snapshot('p4').state, md, 'Markdown vor dem Inhalt: Pixel, Sprungmarke und Suche der Anfrage');
        pane.update(ok('p4', PLAN, '# Plan'));
        eq(pane.snapshot('p4').state, md, 'Rahmen angelegt, noch nicht geladen');
        loadFrame(frameOf('p4'), planDoc());
        eq(pane.snapshot('p4').state.anchor, 'plan', 'nach dem load ist die Sprungmarke angewandt: die oberste Überschrift über dem Rand („plan“; „start“ steht bei 300 px) statt der Anfrage');
        """);

    [Fact]
    public void Reiter_lösen_ohne_preview_close() => CheckMarkdown("""
        images = [{ id: 'I1', src: 'img/logo.png', alt: 'Logo' }];
        const pane = makeMd();
        pane.openTab('p1', { path: PLAN, kind: 'doc', view: 'preview' });
        eq(sentOf('preview-open'), [{ tab: 'p1', path: PLAN }], 'preview-open beim Öffnen');
        showTab(pane, 'p1');
        pane.update(ok('p1', PLAN, '# Plan'));
        const frame = frameOf('p1');
        const doc = planDoc();
        loadFrame(frame, doc);
        pane.setImage({ type: 'preview-image', tab: 'p1', id: sentOf('preview-image')[0].id, state: 'ok', mime: 'image/png', data: 'iVBO' });
        pane.openFind('Plan');
        CSS.highlights.set('preview-find', new Highlight());
        eq([blobs.length, pane.findOpen()], [1, true], 'Bild geladen, Suche offen');
        pane.releaseTab('p1');
        eq([article('p1') ?? null, byClass(layer, 'md-frame').length, frame.count('load'), doc.count('click'), revoked, sentOf('preview-close'), pane.findOpen()],
           [null, 0, 0, 0, ['blob:https://cockpit.example/1'], [], false], 'gelöst: Reiter, Rahmen und Bilder frei, kein preview-close');
        eq(CSS.highlights.has('preview-find'), false, 'Markierungen des gezeigten Reiters weg');
        pane.update(ok('p1', PLAN, '# neu'));
        pane.setImage({ type: 'preview-image', tab: 'p1', id: 'i1', state: 'ok', mime: 'image/png', data: 'iVBO' });
        eq([renders, byClass(layer, 'preview').length, blobs.length, pane.snapshot('p1')], [['# Plan'], 0, 1, null], 'spätere Antworten bleiben wirkungslos');
        pane.releaseTab('p9');
        pane.openTab('p2', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview' });
        pane.closeTab('p2');
        eq(sentOf('preview-close'), [{ tab: 'p2' }], 'closeTab schickt weiter preview-close');
        """);

    [Fact]
    public void Lesestelle_aus_der_Anfrage_beim_ersten_Zeichnen() => CheckMarkdown("""
        const pane = makeMd();
        const TXT = 'C:\\p\\notes.txt';
        const at40 = { kind: 'anchor', anchor: { line: 40, offset: 5 }, left: 0 };
        pane.openTab('p1', { path: TXT, kind: 'text', view: 'preview', pos: at40 });
        showTab(pane, 'p1');
        const body = bodyOf('p1');
        pane.update(ok('p1', TXT, numbered(100)));
        eq(body.scrollTop, 39 * 18 + 5, 'erstes Zeichnen: Anfang des Texts + 39 Zeilen + 5');
        body.scrollTop = 10 * 18;
        body.fire('scroll');
        pane.update(ok('p1', TXT, numbered(101)));
        eq(body.scrollTop, 10 * 18, 'Neulesen: die gelebte Lesestelle, nicht die der Anfrage');

        pane.openTab('p2', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview', pos: { kind: 'anchor', anchor: { line: 20, offset: 0 }, left: 30 } });
        pane.update(ok('p2', 'C:\\p\\b.txt', numbered(50)));
        showTab(pane, 'p2');
        eq([bodyOf('p2').scrollTop, bodyOf('p2').scrollLeft], [19 * 18, 30], 'verdeckt gezeichnet: Lesestelle beim Zeigen');

        pane.openTab('p3', { path: 'C:\\p\\c.txt', kind: 'text', view: 'preview', line: 70, pos: at40 });
        showTab(pane, 'p3');
        bodyOf('p3').clientHeight = 300;
        pane.update(ok('p3', 'C:\\p\\c.txt', numbered(100)));
        eq([bodyOf('p3').scrollTop, one(article('p3'), 'preview__mark').hidden], [69 * 18 - 100, false], 'eine Zeile der Anfrage (Inhaltstreffer) geht vor');

        pane.openTab('p4', { path: 'C:\\p\\app.log', kind: 'text', view: 'preview', pos: { kind: 'anchor', anchor: { line: 3, offset: 0 }, left: 0 } });
        showTab(pane, 'p4');
        const log = bodyOf('p4');
        Object.defineProperty(log, 'scrollHeight', { get: () => 3600 });
        log.clientHeight = 400;
        pane.update(ok('p4', 'C:\\p\\app.log', numbered(200)));
        eq(log.scrollTop, 2 * 18, 'Log: die Lesestelle der Anfrage statt des Endes');

        const change = { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 4, diff: [{ op: '+', text: 'z' }] };
        pane.openTab('p5', { path: 'C:\\p\\a.cs', kind: 'program', view: 'changes', pos: { kind: 'top', top: 120, left: 4 } });
        showTab(pane, 'p5');
        pane.setChanges({ path: 'C:\\p\\a.cs', truncated: false, changes: [change] });
        eq([bodyOf('p5').scrollTop, bodyOf('p5').scrollLeft], [120, 4], '„Änderungen“: Lesestelle der Anfrage');
        bodyOf('p5').scrollTop = 60;
        bodyOf('p5').fire('scroll');
        pane.setChanges({ path: 'C:\\p\\a.cs', truncated: false, changes: [change, change] });
        eq(bodyOf('p5').scrollTop, 60, 'neu gezeichnet: die gelebte Lesestelle');

        pane.openTab('p6', { path: PLAN, kind: 'doc', view: 'preview', pos: { kind: 'top', top: 300, left: 0 } });
        showTab(pane, 'p6');
        pane.update(ok('p6', PLAN, '# Plan'));
        const win = loadFrame(frameOf('p6'), planDoc());
        eq(win.scrolls, [[0, 300]], 'Markdown: der neue Rahmen nimmt die Lesestelle der Anfrage (restore)');
        win.scrollTo(0, 500);
        win.fire('scroll');
        pane.update(ok('p6', PLAN, '# Plan neu'));
        const win2 = loadFrame(frameOf('p6'), planDoc());
        eq(win2.scrolls, [[0, 500]], 'Neuladen: die gelebte Lesestelle');

        pane.openTab('p7', { path: 'C:\\p\\docs\\c.md', kind: 'doc', view: 'preview', pos: at40 });
        showTab(pane, 'p7');
        pane.update(ok('p7', 'C:\\p\\docs\\c.md', '# C'));
        eq(loadFrame(frameOf('p7'), planDoc()).scrolls, [], 'Markdown: nur eine Lesestelle in Pixeln (kind top) gilt');

        pane.openTab('p8', { path: 'C:\\p\\d.txt', kind: 'text', view: 'preview', pos: { kind: 'anchor' } });
        showTab(pane, 'p8');
        pane.update(ok('p8', 'C:\\p\\d.txt', numbered(10)));
        eq(bodyOf('p8').scrollTop, 0, 'unvollständige Lesestelle: oben');
        """);

    [Fact]
    public void Vorbelegte_Suche_in_Änderungen() => Check("""
        const change = text => ({ agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 0, line: 3, diff: [{ op: '+', text }] });
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\notes.txt', kind: 'text', view: 'changes', query: 'neu' });
        showTab(pane, 'p1');
        pane.focus();
        const bar = one(article('p1'), 'preview__find');
        const input = one(article('p1'), 'search-bar__input');
        eq([bar.hidden, document.activeElement === bodyOf('p1')], [true, true], 'vor den Änderungen: Fokus im Inhalt, die Suche wartet');
        pane.setChanges({ type: 'file-changes', path: 'C:\\p\\notes.txt', truncated: false, changes: [change('neu')] });
        eq([bar.hidden, input.value, document.activeElement === input], [false, 'neu', true], 'nach setChanges: Suche offen mit „neu“');

        pane.openTab('p2', { path: 'C:\\p\\b.txt', kind: 'text', view: 'changes', query: 'alt' });
        showTab(pane, 'p2');
        const outside = new FakeElement('textarea');
        outside.focus();
        pane.setChanges({ type: 'file-changes', path: 'C:\\p\\b.txt', truncated: false, changes: [change('alt')] });
        eq([one(article('p2'), 'preview__find').hidden, document.activeElement === outside], [true, true], 'Fokus außerhalb des Reiters: die Suche wartet');
        pane.focus();
        eq(one(article('p2'), 'preview__find').hidden, false, 'focus(): jetzt offen');
        """);

    // Eine mitgegebene Suche aus einem Zustand mit Lesestelle (request.pos
    // ohne line – Ab- und Andocken) rollt nicht: aktiv ist der erste ganz sichtbare Treffer, ohne einen der nächste nach
    // der Lesestelle; erst „Weiter“ rollt. In „Änderungen“ zählt dabei die oberste sichtbare Zeile. Gegenproben: ein
    // Inhaltstreffer der Ordnersuche (query ohne pos) und ein erneutes Öffnen (reveal) rollen weiter zum Treffer.
    [Fact]
    public void Mitgegebene_Suche_beim_Ab_und_Andocken_hält_die_Lesestelle() => Check("""
        // „Änderungen“: Zeilen je 20 px ab 30 px unter dem Anfang des Inhalts (offsetTop, offsetHeight der Zeile).
        const rowTop = node => {
          let root = node;
          while (root.parentNode && !root.className.split(' ').includes('preview__changes')) root = root.parentNode;
          return 30 + byClass(root, 'change-line').indexOf(node) * 20;
        };
        const isRow = node => node.className.split(' ').includes('change-line');
        Object.defineProperty(FakeElement.prototype, 'offsetTop', { configurable: true, get() { return isRow(this) ? rowTop(this) : 0; } });
        Object.defineProperty(FakeElement.prototype, 'offsetHeight', { configurable: true, get() { return isRow(this) ? 20 : 0; } });
        const count = id => one(article(id), 'search-bar__count').textContent;
        const enter = id => one(article(id), 'search-bar__input').fire('keydown', { key: 'Enter', shiftKey: false, isComposing: false });
        const at84 = { kind: 'anchor', anchor: { line: 84, offset: 6 }, left: 0 }; // 83 · 18 + 6 = 1500 px wie im Rauchtest D1
        const pane = make();
        const TXT = 'C:\\p\\notes.txt';

        pane.openTab('p1', { path: TXT, kind: 'text', view: 'preview', pos: at84, query: 'Zeile' });
        showTab(pane, 'p1');
        const b1 = bodyOf('p1');
        b1.clientHeight = 360; // 20 Zeilen
        b1.focus();
        pane.update(ok('p1', TXT, numbered(300)));
        eq([one(article('p1'), 'preview__find').hidden, b1.scrollTop, count('p1')], [false, 1500, '85 von 300'],
           'Text: Suche offen, Lesestelle bleibt (1500 px), aktiv der erste ganz sichtbare Treffer (Zeile 85; 84 ist angeschnitten)');
        enter('p1');
        eq([b1.scrollTop, count('p1')], [1500, '86 von 300'], 'Weiter: nächster Treffer, schon im Blick');

        pane.openTab('p2', { path: 'C:\\p\\b.txt', kind: 'text', view: 'preview', pos: at84, query: 'Zeile 25' });
        showTab(pane, 'p2');
        const b2 = bodyOf('p2');
        b2.clientHeight = 360;
        b2.focus();
        pane.update(ok('p2', 'C:\\p\\b.txt', numbered(300)));
        eq([b2.scrollTop, count('p2')], [1500, '2 von 11'], 'kein Treffer im Blick: der nächste nach der Lesestelle (Zeile 250), ohne Bildlauf');
        enter('p2');
        eq([b2.scrollTop, count('p2')], [249 * 18 - 120, '2 von 11'], 'erst Weiter rollt – zu diesem Treffer, ohne ihn zu überspringen');

        const diff = Array.from({ length: 100 }, (_, i) => ({ op: '+', text: 'Zeile ' + (i + 1) }));
        const change = { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 100, removed: 0, line: 1, diff };
        pane.openTab('p3', { path: 'C:\\p\\a.cs', kind: 'program', view: 'changes', pos: { kind: 'top', top: 400, left: 0 }, query: 'Zeile' });
        showTab(pane, 'p3');
        const b3 = bodyOf('p3');
        b3.clientHeight = 300;
        b3.focus();
        pane.setChanges({ type: 'file-changes', path: 'C:\\p\\a.cs', truncated: false, changes: [change] });
        eq([one(article('p3'), 'preview__find').hidden, b3.scrollTop, count('p3')], [false, 400, '20 von 100'],
           '„Änderungen“: Lesestelle bleibt (400 px), aktiv der erste ganz sichtbare Treffer (Zeile 20; 19 ist angeschnitten)');

        pane.openTab('p4', { path: 'C:\\p\\plan.md', kind: 'doc', view: 'preview', query: 'Zeile 250' });
        showTab(pane, 'p4');
        const b4 = bodyOf('p4');
        b4.clientHeight = 360;
        b4.focus();
        pane.update(ok('p4', 'C:\\p\\plan.md', numbered(300)));
        eq([b4.scrollTop, count('p4')], [249 * 18 - 120, '1 von 1'], 'Gegenprobe Inhaltstreffer der Ordnersuche (query ohne Lesestelle): rollt zum Treffer');

        showTab(pane, 'p1');
        pane.reveal('p1', { path: TXT, query: 'Zeile 290' });
        pane.focus();
        eq([b1.scrollTop, count('p1')], [289 * 18 - 120, '1 von 1'], 'Gegenprobe erneut geöffnet (reveal mit query): rollt zum Treffer');
        """);

    [Fact]
    public void Aenderungen_englisch() => JsModule.LoadWithQuery("?lang=en", "preview-pane.js", "preview-text.js", "icons.js").Check(FakeDom + """
        const pane = make();
        pane.openTab('p1', { path: 'C:\\p\\plan.md', kind: 'doc', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(ok('p1', 'C:\\p\\plan.md', '# Plan\nText', { relPath: 'plan.md' }));
        const a = article('p1');
        const sw = one(a, 'preview__switch');
        pane.syncWorkfiles(new Map([['c:\\p\\plan.md', { path: 'C:\\p\\plan.md', relPath: 'plan.md', hasChanges: true, lastChanged: '2026-10-25T10:00:00+02:00' }]]));
        sw.childNodes[1].fire('click');
        const sources = one(a, 'preview__sources');
        eq(sources.getAttribute('aria-label'), 'Source of changes', 'Beschriftung des Umschalters');
        eq(sources.childNodes.map(n => n.textContent), ['In session', 'Against HEAD'], 'Quellen');
        eq(sources.childNodes.map(n => n.getAttribute('title')), ['Saved changes from this session',
          'Uncommitted changes against the last commit (git diff HEAD)'], 'Titel der Quellen');
        sources.childNodes[0].fire('click');
        pane.setChanges({ type: 'file-changes', path: 'c:/P/plan.md', truncated: false, changes: [
          { agentId: 'main', name: 'Hauptsitzung', kind: 'modified', at: 'x', added: 1, removed: 1, line: 17,
            diff: [{ op: '-', text: 'alt' }, { op: '+', text: 'neu' }] },
          { agentId: 'a1', name: 'Explore', kind: 'created', at: 'y', added: 2, removed: 0, line: 1, diff: [{ op: '+', text: 'a' }] }] });
        const blocks = byClass(a, 'change-block');
        const edit = buttons(blocks[1], 'Open in editor')[0];
        eq(edit.getAttribute('title'), 'Open in editor at line 1', 'Titel am Block');
        eq(buttons(blocks[0], 'Open in editor').length, 1, 'Text des Knopfs');
        """);

    /// <summary>Kopf, Umschalter, Hinweise und Platzhalter der Vorschau in Englisch.</summary>
    [Fact]
    public void Vorschau_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C", "preview-pane.js", "preview-text.js", "icons.js").Check(FakeDom + """
        const pane = make();
        const noteText = id => one(article(id), 'preview__note-text').textContent;
        pane.openTab('p1', { path: 'C:\\p\\bin.dat', kind: 'text', view: 'preview' });
        showTab(pane, 'p1');
        pane.update(state('p1', 'C:\\p\\bin.dat', 'ok', { binary: true, totalBytes: 10 }));
        const a = article('p1');
        const sw = one(a, 'preview__switch');
        eq([sw.getAttribute('aria-label'), sw.childNodes.map(n => n.textContent)], ['View', ['Preview', 'Changes']], 'Umschalter');
        eq(sw.childNodes[1].getAttribute('title'), 'Changes to this file (in the session or against HEAD)', 'Titel mit Sitzungsquelle');
        eq(noteText('p1'), 'Binary file – no preview.', 'binär');
        eq([buttons(a, 'Open in editor').length >= 1, buttons(a, 'Show in Explorer').length >= 1, buttons(a, 'Copy path').length], [true, true, 1], 'Knöpfe');
        eq(bodyOf('p1').getAttribute('aria-label'), 'Contents of bin.dat', 'Name des Inhalts');
        eq(one(a, 'preview__find').getAttribute('aria-label'), 'Search in bin.dat', 'Suche im Reiter');
        pane.update(state('p1', 'C:\\p\\bin.dat', 'missing'));
        eq(noteText('p1'), 'File not found.', 'fehlt');
        pane.update(state('p1', 'C:\\p\\bin.dat', 'denied', { reason: 'locked' }));
        eq(noteText('p1'), 'No preview: locked.', 'gesperrt');
        pane.update(state('p1', 'C:\\p\\bin.dat', 'error', { reason: 'busy' }));
        eq(noteText('p1'), 'Reading failed: busy', 'Fehler');
        pane.update(state('p1', 'C:\\p\\bin.dat', 'error'));
        eq(noteText('p1'), 'Reading failed: unknown', 'Fehler ohne Grund');
        pane.update(ok('p1', 'C:\\p\\bin.dat', ''));
        eq(noteText('p1'), 'The file is empty.', 'leer');
        pane.update(ok('p1', 'C:\\p\\bin.dat', 'x', { truncated: true, totalBytes: 1536, firstLine: 12 }));
        eq(noteText('p1'), 'Large file (1.5 KB): only the end is shown, from line 12.', 'große Datei');
        """);
}
