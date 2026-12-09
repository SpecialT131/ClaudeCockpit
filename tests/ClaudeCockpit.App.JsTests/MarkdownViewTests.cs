// MarkdownViewTests.cs – Tests für markdown-view.js (gerenderte Markdown-Ansicht im Sandbox-Rahmen) an einem Schein-DOM
// Zweck: hält fest, was die Ansicht am Rahmen tut: srcdoc mit frameDocument und dem Thema der Seite, bevor der Rahmen eingehängt ist; erst nach load
//        (nur about:srcdoc) Empfänger auf dem Dokument des Rahmens – Klicks auf Links nie als Navigation (immer
//        preventDefault, data-link → onLink), Eingabe auf einem Link, jede Taste an onKey, pointerdown, submit gesperrt; Bilder: höchstens MAX_IMAGES_PER_DOC
//        angefragt, nur blob:-Adressen als src, sonst ein gesperrtes Bild mit Alternativtext und Grund; Lesestelle über
//        das Neuladen (keepScroll), das Verbergen und nachladende Bilder; Suche über Textknoten hinweg mit
//        Markierungen im Register des Rahmens; Sprungmarken; Thema folgt der Seite; dispose. Fix 8:
//        srcdoc nur mit genau sandbox="allow-same-origin", Ziehen und Ablegen abgewiesen, eine gesetzte
//        Lesestelle gilt sofort als letzte, Überschriften einmal je Dokument gesucht.
//        topAnchor. find mit keepView rollt nicht.
//        Schein-DOM: Elemente mit matches/closest für einfache Selektoren, Dokument mit querySelectorAll,
//        createTreeWalker, createRange, Fenster mit Bildlauf, CSS.highlights und Highlight, MutationObserver der Seite.
//        data-term-scheme der Seite im srcdoc und im geladenen Rahmen, ohne Neuladen nachgeführt;
//        ohne Attribut an der Seite (Zentrale) keins im Rahmen.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class MarkdownViewTests
{
    internal const string FrameDom = """
        class FText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
        }
        class FEl {
          constructor(tag, attrs = {}) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.attrs = { ...attrs }; this.childNodes = [];
            this.parentNode = null; this.listeners = {}; this.rect = null; this.hidden = false; this.log = [];
          }
          get className() { return this.attrs.class ?? ''; }
          set className(v) { this.attrs.class = String(v); }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { this.childNodes = []; this.append(String(v)); }
          append(...nodes) { for (const n of nodes) { const c = typeof n === 'object' ? n : new FText(n); c.parentNode = this; this.childNodes.push(c); } }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          setAttribute(k, v) { this.attrs[k] = String(v); this.log.push('attr:' + k); }
          hasAttribute(k) { return k in this.attrs; }
          matches(sel) {
            return sel.split(',').some(part => {
              const m = /^([a-z]*)(?:\[([\w-]+)\])?$/.exec(part.trim());
              return !!m && (!m[1] || this.tagName === m[1].toUpperCase()) && (!m[2] || this.hasAttribute(m[2]));
            });
          }
          closest(sel) { for (let n = this; n && n.nodeType === 1; n = n.parentNode) if (n.matches(sel)) return n; return null; }
          replaceWith(node) { const p = this.parentNode; p.childNodes[p.childNodes.indexOf(this)] = node; node.parentNode = p; this.parentNode = null; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          removeEventListener(type, fn) { this.listeners[type] = (this.listeners[type] ?? []).filter(f => f !== fn); }
          count(type) { return (this.listeners[type] ?? []).length; }
          fire(type, ev = {}) {
            const e = Object.assign({ type, target: this, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } }, ev);
            for (const fn of [...(this.listeners[type] ?? [])]) fn(e);
            return e;
          }
          getBoundingClientRect() {
            if (this.rect) return this.rect;
            return this.parentNode && this.parentNode.getBoundingClientRect ? this.parentNode.getBoundingClientRect() : { top: 0, bottom: 0, left: 0, right: 0, height: 0 };
          }
          getClientRects() { for (let n = this; n; n = n.parentNode) if (n.hidden) return []; return [{}]; }
          focus() { document.activeElement = this; }
        }
        const h = (tag, attrs, ...children) => { const e = new FEl(tag, attrs ?? {}); e.append(...children); return e; };
        class FRange {
          constructor(doc) { this.doc = doc; }
          setStart(node, offset) { this.start = [node, offset]; }
          setEnd(node, offset) { this.end = [node, offset]; }
          get text() {
            const nodes = this.doc.texts();
            const a = nodes.indexOf(this.start[0]);
            const b = nodes.indexOf(this.end[0]);
            let s = '';
            for (let i = a; i <= b; i++) s += nodes[i].data.slice(i === a ? this.start[1] : 0, i === b ? this.end[1] : nodes[i].data.length);
            return s;
          }
          getBoundingClientRect() { return this.start[0].parentNode.getBoundingClientRect(); }
        }
        const listenable = target => {
          target.listeners = {};
          target.addEventListener = (type, fn) => { (target.listeners[type] ??= []).push(fn); };
          target.removeEventListener = (type, fn) => { target.listeners[type] = (target.listeners[type] ?? []).filter(f => f !== fn); };
          target.fire = (type, ev = {}) => {
            const e = Object.assign({ type, target, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } }, ev);
            for (const fn of [...(target.listeners[type] ?? [])]) fn(e);
            return e;
          };
          target.count = type => (target.listeners[type] ?? []).length;
          return target;
        };
        // Dokument im Rahmen: html › body › Kinder.
        const frameDoc = (...children) => {
          const html = new FEl('html');
          const body = new FEl('body');
          html.append(body);
          body.append(...children);
          const all = () => { const out = []; const walk = n => { for (const c of n.childNodes) if (c.nodeType === 1) { out.push(c); walk(c); } }; walk(html); return out; };
          const doc = listenable({
            documentElement: html, body,
            querySelectorAll: sel => all().filter(e => e.matches(sel)),
            texts() { const out = []; const walk = n => { for (const c of n.childNodes) { if (c.nodeType === 3) out.push(c); else walk(c); } }; walk(body); return out; },
            createTreeWalker(root, what) { const nodes = what === 4 ? doc.texts() : []; let i = -1; return { nextNode: () => nodes[++i] ?? null }; },
            createRange: () => new FRange(doc),
            createElement: tag => new FEl(tag),
          });
          return doc;
        };
        const frameWin = (href = 'about:srcdoc') => listenable({
          scrollX: 0, scrollY: 0, innerHeight: 400, location: { href }, scrolls: [], focused: 0,
          scrollTo(x, y) { this.scrollX = x; this.scrollY = y; this.scrolls.push([x, y]); },
          focus() { this.focused++; },
          CSS: { highlights: new Map() },
          Highlight: class { constructor(...ranges) { this.ranges = [...ranges]; this.priority = 0; } add(r) { this.ranges.push(r); } },
        });
        // Rahmen der Seite: protokolliert Attribute, srcdoc (mit „eingehängt“, wenn schon im DOM) und das Einhängen.
        // sandbox steht schon (ohne Eintrag im Protokoll) wie bei preview-pane.js; null = ohne Attribut.
        const makeFrame = ({ sandbox = 'allow-same-origin' } = {}) => {
          const frame = new FEl('iframe', sandbox === null ? {} : { sandbox });
          Object.defineProperty(frame, 'srcdoc', {
            get() { return this._srcdoc; },
            set(v) { this._srcdoc = v; this.log.push(this.parentNode ? 'srcdoc (eingehängt)' : 'srcdoc'); },
          });
          frame.contentDocument = null;
          frame.contentWindow = null;
          return frame;
        };
        const loadFrame = (frame, doc, win = frameWin()) => { frame.contentDocument = doc; frame.contentWindow = win; frame.fire('load'); return win; };
        // Thema der Seite und MutationObserver (theme.js setzt data-theme auf <html>).
        const observers = [];
        globalThis.MutationObserver = class {
          constructor(cb) { this.cb = cb; this.on = false; observers.push(this); }
          observe(target, options) { this.on = true; this.options = options; }
          disconnect() { this.on = false; }
        };
        const themeTo = theme => { document.documentElement.dataset.theme = theme; for (const o of observers) if (o.on) o.cb([]); };

        """;

    private const string Page = """
        globalThis.document = { documentElement: { dataset: { theme: 'light' } }, activeElement: null };
        let clock = 0;
        const calls = { links: [], kinds: [], images: [], keys: [], downs: 0, loads: 0 };
        const handlers = {
          onLink: link => { calls.links.push(link.id); calls.kinds.push(link.kind); },
          onImageNeeded: image => calls.images.push(image.id),
          onKey: ev => calls.keys.push(ev.key),
          onPointerDown: () => calls.downs++,
          onLoad: () => calls.loads++,
          now: () => clock,
        };
        const rendered = (more = {}) => ({ html: '<p>x</p>', links: [], images: [], headings: [], tooLarge: false, ...more });

        """;

    private static void Check(string body) =>
        JsModule.Load("markdown-view.js", "markdown-render.js").Check(FrameDom + Page + body);

    [Fact]
    public void Rahmen_bekommt_srcdoc_vor_dem_Einhängen_und_Empfänger_erst_nach_load() => Check("""
        const frame = makeFrame({ sandbox: null });
        frame.setAttribute('sandbox', 'allow-same-origin');
        const view = createMarkdownView(frame, handlers);
        const r = rendered({ html: '<h1 data-anchor="plan">Plan</h1>' });
        view.show(r);
        h('div').append(frame);
        frame.log.push('eingehängt');
        eq(frame.log, ['attr:sandbox', 'srcdoc', 'eingehängt'], 'srcdoc vor dem Einhängen (sonst lädt erst about:blank)');
        eq([frame.srcdoc === frameDocument(r.html, 'light'), view.loaded, view.type], [true, false, 'markdown'], 'frameDocument mit dem Thema der Seite');

        loadFrame(frame, frameDoc(h('p', {}, 'leer')), frameWin('about:blank'));
        eq([view.loaded, calls.loads, frame.contentDocument.count('click')], [false, 0, 0], 'about:blank zählt nicht');
        const doc = frameDoc(h('h1', { 'data-anchor': 'plan' }, 'Plan'));
        loadFrame(frame, doc);
        eq([view.loaded, calls.loads, doc.documentElement.getAttribute('data-theme')], [true, 1, 'light'], 'nach load: geladen, Thema gesetzt');
        eq(['click', 'auxclick', 'keydown', 'pointerdown', 'submit'].map(t => doc.count(t)), [1, 1, 1, 1, 1], 'Empfänger auf dem Dokument des Rahmens');

        view.focus();
        eq([document.activeElement === frame, frame.contentWindow.focused], [true, 1], 'focus: Rahmen und sein Fenster');
        themeTo('dark');
        eq(doc.documentElement.getAttribute('data-theme'), 'dark', 'Thema folgt der Seite ohne Neuladen');
        themeTo('system?');
        eq(doc.documentElement.getAttribute('data-theme'), 'dark', 'unbekanntes Thema → dark');
        view.show(r, { keepScroll: true });
        eq(frame.srcdoc === frameDocument(r.html, 'dark'), true, 'neues srcdoc im aktuellen Thema');

        view.dispose();
        eq([doc.count('click'), observers.every(o => !o.on), frame.count('load')], [0, true, 0], 'dispose: Empfänger weg, Beobachter getrennt');
        loadFrame(frame, frameDoc());
        eq(calls.loads, 1, 'nach dispose kein load mehr');
        """);

    [Fact]
    public void Rahmen_folgt_dem_Terminalschema_der_Seite() => Check("""
        // TA4: Der Markdown-Reiter liegt auf --term-background; sein Rahmen trägt das Schema der Seite (data-term-scheme) wie das
        // Thema – im srcdoc und nach dem load, ein Wechsel ohne Neuladen.
        document.documentElement.dataset.termScheme = 'werkbank';
        const frame = makeFrame();
        const view = createMarkdownView(frame, handlers);
        const r = rendered();
        view.show(r);
        eq(frame.srcdoc === frameDocument(r.html, 'light', { termScheme: 'werkbank' }), true, 'srcdoc mit Thema und Schema der Seite');
        eq(observers[observers.length - 1].options.attributeFilter, ['data-theme', 'data-term-scheme'], 'Beobachter auf Thema und Schema');
        const doc = frameDoc(h('p', {}, 'x'));
        loadFrame(frame, doc);
        eq(doc.documentElement.getAttribute('data-term-scheme'), 'werkbank', 'nach load: Schema gesetzt');
        const sources = frame.log.filter(e => e.startsWith('srcdoc')).length;
        document.documentElement.dataset.termScheme = 'windows';
        for (const o of observers) if (o.on) o.cb([]);
        eq([doc.documentElement.getAttribute('data-term-scheme'), doc.documentElement.getAttribute('data-theme')], ['windows', 'light'],
          'Schema folgt der Seite, Thema bleibt');
        eq(frame.log.filter(e => e.startsWith('srcdoc')).length, sources, 'ohne Neuladen');
        document.documentElement.dataset.termScheme = 'x" onload="y';
        for (const o of observers) if (o.on) o.cb([]);
        eq(doc.documentElement.getAttribute('data-term-scheme'), 'windows', 'unbekannter Wert an der Seite: nichts übernommen');
        themeTo('dark');
        eq([doc.documentElement.getAttribute('data-theme'), doc.documentElement.getAttribute('data-term-scheme')], ['dark', 'windows'],
          'ein Themawechsel lässt das Schema');
        view.dispose();
        """);

    [Fact]
    public void Rahmen_übernimmt_data_surface_der_Seite_eine_Option_geht_vor() => Check("""
        // Teil 1 der UX-Überarbeitung, Task 3 (P-3): ohne Option liest die Ansicht data-surface der Seite (nur central/cockpit).
        document.documentElement.dataset.surface = 'cockpit';
        const f1 = makeFrame();
        const view = createMarkdownView(f1, handlers);
        const r = rendered();
        view.show(r);
        eq([f1.srcdoc === frameDocument(r.html, 'light', { surface: 'cockpit' }), f1.srcdoc.includes('data-surface="cockpit"')], [true, true], 'Seite cockpit → Rahmen cockpit');
        const f2 = makeFrame();
        const v2 = createMarkdownView(f2, { ...handlers, surface: 'central' });
        v2.show(r);
        eq(f2.srcdoc === frameDocument(r.html, 'light', { surface: 'central' }), true, 'Option geht vor');
        document.documentElement.dataset.surface = 'x" onload="y';
        const f3 = makeFrame();
        const v3 = createMarkdownView(f3, handlers);
        v3.show(r);
        eq(f3.srcdoc.includes('data-surface'), false, 'unbekannter Wert der Seite: nichts übernommen');
        delete document.documentElement.dataset.surface;
        view.dispose(); v2.dispose(); v3.dispose();
        """);

    [Fact]
    public void Ohne_Terminalschema_der_Seite_keins_im_Rahmen() => Check("""
        // Gegenprobe (Zentrale: die Seite setzt kein data-term-scheme, der Zusatz der Zentrale in tokens.css bestimmt den Grund): srcdoc wie bisher,
        // auch nach load und nach einem Themawechsel kein Attribut im Rahmen.
        const frame = makeFrame();
        const view = createMarkdownView(frame, handlers);
        const r = rendered();
        view.show(r);
        eq([frame.srcdoc === frameDocument(r.html, 'light'), frame.srcdoc.includes('data-term-scheme')], [true, false], 'srcdoc ohne Schema');
        const doc = frameDoc(h('p', {}, 'x'));
        loadFrame(frame, doc);
        themeTo('dark');
        eq([doc.documentElement.getAttribute('data-term-scheme'), doc.documentElement.getAttribute('data-theme')], [null, 'dark'], 'kein Schema im Rahmen');
        view.dispose();
        """);

    // Die Ansicht, die das HTML in den Rahmen schreibt, setzt srcdoc nur in einen Rahmen mit genau
    // sandbox="allow-same-origin" – ohne Sandbox (oder mit allow-scripts) bliebe nur die CSP des Rahmens.
    [Fact]
    public void Ohne_sandbox_kein_srcdoc() => Check("""
        const r = rendered({ html: '<p>x</p>' });
        for (const sandbox of [null, '', 'allow-same-origin allow-scripts', 'allow-scripts', 'ALLOW-SAME-ORIGIN']) {
          const frame = makeFrame({ sandbox });
          const view = createMarkdownView(frame, handlers);
          eq([view.show(r), frame.srcdoc, frame.log.includes('srcdoc')], [false, undefined, false], 'sandbox ' + JSON.stringify(sandbox) + ': kein srcdoc');
        }
        const ok = makeFrame();
        const view = createMarkdownView(ok, handlers);
        eq([view.show(r), ok.srcdoc === frameDocument(r.html, 'light')], [true, true], 'genau allow-same-origin: srcdoc');
        view.dispose();
        eq(view.show(r), false, 'nach dispose nichts');
        """);

    [Fact]
    public void Klicks_und_Tasten_im_Rahmen() => Check("""
        const frame = makeFrame();
        const view = createMarkdownView(frame, handlers);
        view.show(rendered({ links: [{ id: 'L1', kind: 'file', target: 'docs/a.md', fragment: '' }, { id: 'L2', kind: 'web', target: 'https://e.com', fragment: '' }] }));
        const inner = h('em', {}, 'neu');
        const l1 = h('a', { 'data-link': 'L1', class: 'md-link' }, 'Plan ', inner);
        const l2 = h('a', { 'data-link': 'L2', class: 'md-link' }, 'Web');
        const ghost = h('a', { 'data-link': 'L9' }, 'fremd');
        const plain = h('a', {}, 'ohne');
        const p = h('p', {}, 'Text');
        const doc = frameDoc(h('p', {}, l1, l2, ghost, plain), p);
        loadFrame(frame, doc);

        const c1 = doc.fire('click', { target: inner, button: 0 });
        const c2 = doc.fire('click', { target: plain, button: 0 });
        const c3 = doc.fire('click', { target: p, button: 0 });
        const c4 = doc.fire('click', { target: ghost, button: 0 });
        eq([calls.links, c1.defaultPrevented, c2.defaultPrevented, c3.defaultPrevented, c4.defaultPrevented], [['L1'], true, true, false, true],
           'Klick im Link (auch auf ein Kind) → onLink; jedes a ohne Navigation; Text unberührt; unbekannte Kennung ohne onLink');
        const a1 = doc.fire('auxclick', { target: l2, button: 1 });
        const a2 = doc.fire('auxclick', { target: l2, button: 2 });
        eq([calls.links, a1.defaultPrevented, a2.defaultPrevented], [['L1', 'L2'], true, true], 'Mittelklick folgt, Rechtsklick nicht (beide ohne Navigation)');

        const k1 = doc.fire('keydown', { target: l1, key: 'Enter', ctrlKey: false, altKey: false, shiftKey: false, metaKey: false, isComposing: false });
        const k2 = doc.fire('keydown', { target: p, key: 'Escape' });
        const k3 = doc.fire('keydown', { target: l1, key: 'Enter', ctrlKey: true });
        eq([calls.links, k1.defaultPrevented, calls.keys], [['L1', 'L2', 'L1'], true, ['Enter', 'Escape', 'Enter']],
           'Eingabe auf einem Link → onLink; jede Taste an onKey (Strg+Eingabe folgt nicht)');
        doc.fire('pointerdown', { target: p });
        const s = doc.fire('submit', { target: p });
        eq([calls.downs, s.defaultPrevented], [1, true], 'pointerdown → onPointerDown, submit gesperrt');
        // Review Task 8, K2: Ablegen im Rahmen abgewiesen wie außerhalb des Terminals (file-drop.js) – sonst navigierte
        // Chromium zur Datei bzw. zum Link, der Host bräche ab und schriebe eine Warnung.
        const drags = ['dragenter', 'dragover'].map(type => { const t = { dropEffect: 'copy', types: ['Files'] }; return [doc.fire(type, { target: p, dataTransfer: t }).defaultPrevented, t.dropEffect]; });
        const dropped = doc.fire('drop', { target: l1, dataTransfer: { types: ['text/uri-list'] } });
        eq([drags, dropped.defaultPrevented, calls.links.length], [[[true, 'none'], [true, 'none']], true, 3], 'Ziehen und Ablegen ohne Wirkung, keine Navigation');

        view.show(rendered({ links: [{ id: 'L1', kind: 'anchor', target: '', fragment: 'x' }] }), { keepScroll: true });
        doc.fire('click', { target: l1, button: 0 });
        eq(calls.kinds.at(-1), 'file', 'bis zum nächsten load gilt das gezeigte Dokument mit seinen Links');
        const l1b = h('a', { 'data-link': 'L1' }, 'x');
        const doc2 = frameDoc(h('p', {}, l1b));
        loadFrame(frame, doc2);
        doc.fire('click', { target: l1, button: 0 });
        doc2.fire('click', { target: l1b, button: 0 });
        eq([doc.count('click'), calls.links.length, calls.kinds.at(-1)], [0, 5, 'anchor'], 'nach load: altes Dokument ohne Empfänger, neues mit den neuen Links');
        """);

    [Fact]
    public void Bilder_nur_als_Blob_und_höchstens_dreißig() => Check("""
        const frame = makeFrame();
        const view = createMarkdownView(frame, handlers);
        const images = Array.from({ length: 32 }, (_, i) => ({ id: 'I' + (i + 1), src: 'img/' + (i + 1) + '.png', alt: i === 2 ? '' : 'Bild ' + (i + 1) }));
        view.setImage('I1', 'blob:https://cockpit.example/0', '');
        view.show(rendered({ images }));
        const doc = frameDoc(h('p', {}, ...images.map(i => h('img', { 'data-img': i.id, alt: i.alt, class: 'md-img' }))));
        loadFrame(frame, doc);
        const imgs = () => doc.querySelectorAll('img');
        const blocked = () => doc.querySelectorAll('span').map(s => [s.textContent, s.getAttribute('title'), s.className]);
        eq([calls.images.length, calls.images[0], calls.images[29]], [30, 'I1', 'I30'], 'höchstens MAX_IMAGES_PER_DOC angefragt');
        eq([MAX_IMAGES_PER_DOC, blocked()], [30, [
          ['Bild 31', 'Bild nicht geladen: zu viele Bilder in dieser Datei (höchstens 30)', 'md-img-blocked'],
          ['Bild 32', 'Bild nicht geladen: zu viele Bilder in dieser Datei (höchstens 30)', 'md-img-blocked']]], 'die übrigen gesperrt');
        eq(imgs()[0].src, undefined, 'setImage vor load wirkt nicht');

        view.setImage('I1', 'blob:https://cockpit.example/1', '');
        view.setImage('I2', 'https://e.com/x.png', 'nur Blob');
        view.setImage('I3', null, 'nicht gefunden');
        view.setImage('I99', 'blob:https://cockpit.example/2', '');
        eq([imgs()[0].src, imgs().length, blocked().slice(0, 2)], ['blob:https://cockpit.example/1', 28, [
          ['Bild 2', 'Bild nicht geladen: nur Blob', 'md-img-blocked'], ['Bild', 'Bild nicht geladen: nicht gefunden', 'md-img-blocked']]],
           'blob: als src; sonst gesperrt mit Alternativtext (leer → „Bild“) und Grund');
        imgs()[0].fire('error');
        eq([imgs().length, blocked()[0]], [27, ['Bild 1', 'Bild nicht geladen: Bilddaten nicht lesbar', 'md-img-blocked']], 'Blob nicht lesbar → gesperrt');
        view.setImage('I1', 'blob:https://cockpit.example/3', '');
        eq(imgs().length, 27, 'ersetztes Bild bleibt ersetzt');
        """);

    [Fact]
    public void Lesestelle_über_Neuladen_Verbergen_und_nachladende_Bilder() => Check("""
        const frame = makeFrame();
        h('div').append(frame);
        const view = createMarkdownView(frame, handlers);
        view.show(rendered());
        let win = loadFrame(frame, frameDoc(h('p', {}, 'a')));
        eq([view.position(), win.scrolls], [{ kind: 'top', top: 0, left: 0 }, []], 'erstes Laden: oben, kein Bildlauf');
        win.scrollTo(4, 600);
        win.fire('scroll');
        eq(view.position(), { kind: 'top', top: 600, left: 4 }, 'Lesestelle aus dem Bildlauf des Rahmens');

        view.show(rendered(), { keepScroll: true });
        eq([view.loaded, view.position()], [false, { kind: 'top', top: 600, left: 4 }], 'während des Ladens die gemerkte');
        const doc2 = frameDoc(h('p', {}, h('img', { 'data-img': 'I1' }), 'b'));
        win = loadFrame(frame, doc2);
        eq([win.scrollY, win.scrollX], [600, 4], 'nach dem Neuladen an derselben Stelle (13.8.3)');
        win.scrollY = 760; // Bild oben geladen, die Verankerung des Browsers hat nachgezogen
        doc2.fire('load', { target: doc2.querySelectorAll('img')[0] });
        eq(win.scrollY, 600, 'nachladendes Bild: Lesestelle wieder gesetzt');
        doc2.fire('wheel', { target: doc2.body });
        win.scrollY = 820;
        doc2.fire('load', { target: doc2.querySelectorAll('img')[0] });
        eq(win.scrollY, 820, 'nach einer Bedienung zieht nichts mehr nach');

        win.scrollTo(0, 300);
        win.fire('scroll');
        frame.hidden = true;
        win.scrollTo(0, 0); // verdeckt: der Browser legt den Bildlauf still
        win.fire('scroll');
        eq(view.position(), { kind: 'top', top: 300, left: 0 }, 'verdeckt: die letzte sichtbare Lesestelle');
        view.show(rendered(), { keepScroll: true });
        const doc3 = frameDoc(h('p', {}, 'c'));
        win = loadFrame(frame, doc3);
        eq(win.scrollY, 0, 'verdeckt geladen: noch nicht gesetzt');
        frame.hidden = false;
        view.restore(null);
        eq(win.scrollY, 300, 'beim Zeigen gesetzt');
        clock = 10000;
        win.scrollY = 350;
        doc3.fire('load', { target: doc3.body });
        eq(win.scrollY, 350, 'nach 3 s zieht nichts mehr nach');
        view.restore({ kind: 'top', top: 50, left: 0 });
        eq(win.scrollY, 50, 'restore sichtbar sofort');
        view.restore(null);
        eq([win.scrollY, view.position()], [50, { kind: 'top', top: 50, left: 0 }],
           'Review Task 8, W1: gesetzte Lesestelle gilt sofort als letzte (scroll-Ereignis steht noch aus) – restore(null) nimmt nichts zurück');
        """);

    [Fact]
    public void Suche_über_Textknoten_mit_Markierungen_im_Rahmen() => Check("""
        const frame = makeFrame();
        h('div').append(frame);
        const view = createMarkdownView(frame, handlers);
        eq(view.find('plan'), { resultIndex: -1, resultCount: 0 }, 'vor dem Laden: nichts');
        view.show(rendered());
        const p1 = h('p', {}, 'Ein ', h('strong', {}, 'Pl'), 'an');
        const p2 = h('p', {}, 'Zwei\nPläne und PLAN');
        const p3 = h('p', {}, 'noch ein plan');
        p1.rect = { top: -50, bottom: -30, left: 0, right: 100, height: 20 };
        p2.rect = { top: 100, bottom: 120, left: 0, right: 100, height: 20 };
        p3.rect = { top: 900, bottom: 920, left: 0, right: 100, height: 20 };
        const doc = frameDoc(p1, h('div', {}, '\n'), p2, p3);
        const win = loadFrame(frame, doc);
        const marked = name => win.CSS.highlights.has(name) ? win.CSS.highlights.get(name).ranges.map(r => r.text) : null;

        eq(view.find('plan', { direction: 1, incremental: true }), { resultIndex: 1, resultCount: 3 }, 'neue Suche: erster Treffer im Blick');
        eq([marked('preview-find'), marked('preview-find-active'), win.CSS.highlights.get('preview-find-active').priority], [['Plan', 'PLAN', 'plan'], ['PLAN'], 1],
           'über Knoten hinweg (**Pl**an), Register des Rahmens');
        eq(view.find('plan'), { resultIndex: 2, resultCount: 3 }, 'Weiter');
        eq(win.scrolls.at(-1), [0, 710], 'aktiver Treffer außerhalb: mittig gerollt');
        eq(view.find('plan', { direction: -1 }), { resultIndex: 1, resultCount: 3 }, 'Zurück');
        eq(view.find('zwei pläne', { incremental: true }), { resultIndex: 0, resultCount: 1 }, 'Umbruch im Absatz wie ein Leerzeichen');
        eq(view.find('nichts'), { resultIndex: -1, resultCount: 0 }, 'keine Treffer');
        eq([marked('preview-find'), marked('preview-find-active')], [null, null], 'ohne Treffer keine Markierungen');
        view.find('plan', { incremental: true });
        view.find('plan');
        eq(view.find('plan', { direction: 0 }).resultIndex, 2, 'aktiver Treffer');

        view.show(rendered(), { keepScroll: true });
        eq(view.refreshFind('plan'), { resultIndex: 2, resultCount: 3 }, 'während des Ladens: letzter Stand');
        const doc2 = frameDoc(h('p', {}, 'plan'), h('p', {}, 'Plan'), h('p', {}, 'PLAN'), h('p', {}, 'plan'));
        const win2 = loadFrame(frame, doc2);
        const scrolled = win2.scrolls.length;
        eq(view.refreshFind('plan'), { resultIndex: 2, resultCount: 4 }, 'nach dem Neuladen: neu gesucht, aktiver Treffer bleibt (nach Nummer)');
        eq([win2.CSS.highlights.get('preview-find').ranges.length, win2.scrolls.length - scrolled], [4, 0], 'Markierungen im neuen Rahmen, kein Sprung');
        view.clearFind();
        eq([win2.CSS.highlights.has('preview-find'), win2.CSS.highlights.has('preview-find-active'), view.refreshFind('')],
           [false, false, { resultIndex: -1, resultCount: 0 }], 'clearFind');
        eq(Object.keys(view.findSource).sort(), ['clearFind', 'find', 'refreshFind'], 'Quelle für preview-find.js');
        """);

    [Fact]
    public void Sprungmarken_im_Rahmen() => Check("""
        const frame = makeFrame();
        h('div').append(frame);
        const view = createMarkdownView(frame, handlers);
        view.show(rendered());
        view.scrollToAnchor('start');
        const start = h('h2', { 'data-anchor': 'start' }, 'Start');
        start.rect = { top: 500, bottom: 520, left: 0, right: 100, height: 20 };
        const win = loadFrame(frame, frameDoc(h('h1', { 'data-anchor': 'plan' }, 'Plan'), start));
        eq(win.scrollY, 492, 'vor dem Laden gewünscht: nach load an der Überschrift (8 px Luft)');
        win.scrollY = 100;
        start.rect = { top: 400, bottom: 420, left: 0, right: 100, height: 20 };
        view.scrollToAnchor('start');
        eq(win.scrollY, 492, 'geladen: sofort');
        view.scrollToAnchor(null);
        view.scrollToAnchor('fehlt');
        eq(win.scrolls.length, 2, 'null oder unbekannt: kein Bildlauf');
        """);

    [Fact]
    public void Sprungmarke_sucht_die_Überschriften_einmal_je_Dokument() => Check("""
        const frame = makeFrame();
        h('div').append(frame);
        const view = createMarkdownView(frame, handlers);
        view.show(rendered());
        const counted = doc => {
          const all = doc.querySelectorAll;
          doc.queries = 0;
          doc.querySelectorAll = sel => { if (sel === '[data-anchor]') doc.queries++; return all(sel); };
          return doc;
        };
        const heads = () => Array.from({ length: 200 }, (_, i) => {
          const e = h('h2', { 'data-anchor': 'h-' + i }, 'H ' + i);
          e.rect = { top: 100 + 20 * i, bottom: 120 + 20 * i, left: 0, right: 100, height: 20 };
          return e;
        });
        const img = h('img', { 'data-img': 'I1' });
        const doc = counted(frameDoc(...heads(), h('p', {}, img), h('h2', { 'data-anchor': 'h-150' }, 'doppelt')));
        const win = loadFrame(frame, doc);
        view.scrollToAnchor('h-150');
        // Schein-Rechtecke hängen nicht vom Bildlauf ab: vor jedem Setzen zurück auf 0 (das Bild hat verschoben).
        for (let i = 0; i < 30; i++) { win.scrollY = 0; doc.fire('load', { target: img }); }
        eq([win.scrollY, win.scrolls.length, doc.queries], [3092, 31, 1], '30 nachladende Bilder: dieselbe Überschrift (die erste mit der Kennung), einmal gesucht');
        view.show(rendered(), { keepScroll: true });
        const doc2 = counted(frameDoc(...heads()));
        const win2 = loadFrame(frame, doc2);
        win2.scrollY = 0;
        view.scrollToAnchor('h-10');
        eq([doc2.queries, win2.scrollY], [1, 292], 'neues Dokument: neu gesucht');
        """);

    // Beim Abdocken geht für Markdown die Sprungmarke der obersten Überschrift mit – das
    // Fenster ist anders breit, Pixel träfen nach dem Umbruch eine andere Stelle.
    [Fact]
    public void Oberste_Sprungmarke_fuer_das_Abdocken() => Check("""
        const frame = makeFrame();
        const holder = h('div');
        holder.append(frame);
        const view = createMarkdownView(frame, handlers);
        view.show(rendered());
        eq(view.topAnchor(), null, 'vor dem load');
        const head = (id, top) => { const e = h('h2', { 'data-anchor': id }, id); e.rect = { top, bottom: top + 20, left: 0, right: 100, height: 20 }; return e; };
        const a1 = head('eins', -200);
        const a2 = head('zwei', -5);
        const a3 = head('drei', 300);
        loadFrame(frame, frameDoc(h('p', {}, 'Vorwort'), a1, h('p', {}, 'Text'), a2, a3));
        eq(view.topAnchor(), 'zwei', 'letzte Überschrift mit der Oberkante über dem Rand');
        a2.rect = { ...a2.rect, top: 9 };
        eq(view.topAnchor(), 'eins', '9 px unter dem Rand (mehr als ANCHOR_MARGIN): die vorige');
        a2.rect = { ...a2.rect, top: 8 };
        eq(view.topAnchor(), 'zwei', 'genau 8 px: so steht sie nach einem Sprung zur Überschrift');
        a2.rect = { ...a2.rect, top: 8.6 };
        eq(view.topAnchor(), 'zwei', 'Bruchteil eines Pixels darüber (Bildlauf mit Zoom) zählt noch');
        a1.rect = { ...a1.rect, top: 20 };
        a2.rect = { ...a2.rect, top: 40 };
        eq(view.topAnchor(), null, 'alle Überschriften weiter unten (Text vor der ersten): keine');
        a1.rect = { ...a1.rect, top: -3 };
        holder.hidden = true;
        eq(view.topAnchor(), null, 'verdeckt (der Rahmen hat keine Boxen): keine');
        holder.hidden = false;
        eq(view.topAnchor(), 'eins', 'wieder sichtbar');
        view.dispose();

        const frame2 = makeFrame();
        h('div').append(frame2);
        const view2 = createMarkdownView(frame2, handlers);
        view2.show(rendered());
        loadFrame(frame2, frameDoc(h('p', {}, 'nur Text')));
        eq(view2.topAnchor(), null, 'ohne Überschrift');
        """);

    // find(query, { keepView: true }) – die mitgegebene Suche beim Ab- und
    // Andocken – rollt nicht: aktiv ist der erste ganz sichtbare Treffer, ohne einen der erste, der unten in den Blick
    // reicht (sonst von vorn); das erste „Weiter“ zeigt dann diesen, statt ihn zu überspringen.
    [Fact]
    public void Mitgegebene_Suche_rollt_nicht() => Check("""
        const frame = makeFrame();
        h('div').append(frame);
        const view = createMarkdownView(frame, handlers);
        view.show(rendered());
        const p1 = h('p', {}, 'plan oben');
        const p2 = h('p', {}, 'plan halb');
        const p3 = h('p', {}, 'plan ganz');
        const p4 = h('p', {}, 'plan unten');
        const place = (p, top) => { p.rect = { top, bottom: top + 20, left: 0, right: 100, height: 20 }; };
        place(p1, -50); place(p2, -10); place(p3, 100); place(p4, 900);
        const win = loadFrame(frame, frameDoc(p1, p2, p3, p4));
        const keep = { direction: 1, incremental: true, keepView: true };
        let scrolls = win.scrolls.length;
        eq([view.find('plan', keep), win.scrolls.length - scrolls], [{ resultIndex: 2, resultCount: 4 }, 0],
           'erster ganz sichtbarer Treffer (p3; p2 ist angeschnitten), kein Bildlauf');
        eq(view.find('plan'), { resultIndex: 3, resultCount: 4 }, 'Weiter: nächster Treffer wie sonst');

        place(p3, 500);
        scrolls = win.scrolls.length;
        eq([view.find('plan', keep), win.scrolls.length - scrolls], [{ resultIndex: 1, resultCount: 4 }, 0],
           'keiner ganz im Blick: der erste, der unten in den Blick reicht (p2), kein Bildlauf');
        eq([view.find('plan'), win.scrolls.length - scrolls], [{ resultIndex: 1, resultCount: 4 }, 1], 'erstes Weiter rollt zu diesem Treffer');
        eq(view.find('plan'), { resultIndex: 2, resultCount: 4 }, 'danach weiter wie sonst');

        view.find('plan', keep);
        place(p2, 50);
        eq(view.find('plan'), { resultIndex: 2, resultCount: 4 }, 'inzwischen im Blick: Weiter geht zum nächsten');

        place(p1, -90); place(p2, -70); place(p3, -50); place(p4, -30);
        scrolls = win.scrolls.length;
        eq([view.find('plan', keep), win.scrolls.length - scrolls], [{ resultIndex: 0, resultCount: 4 }, 0], 'alle über dem Blick: von vorn, kein Bildlauf');
        view.clearFind();
        place(p1, -50); place(p2, -10); place(p3, 100); place(p4, 900);
        eq([view.find('plan', { direction: 1, incremental: true }), win.scrolls.length - scrolls], [{ resultIndex: 1, resultCount: 4 }, 1],
           'ohne keepView wie bisher: erster Treffer im Blick (p2), angeschnitten → gerollt');
        """);

    /// <summary>Titel und Ersatztext gesperrter Bilder in Englisch.</summary>
    [Fact]
    public void Bilder_englisch() => JsModule.LoadWithQuery("?lang=en", "markdown-view.js", "markdown-render.js").Check(FrameDom + Page + """
        const frame = makeFrame();
        const view = createMarkdownView(frame, handlers);
        const images = Array.from({ length: 32 }, (_, i) => ({ id: 'I' + (i + 1), src: 'img/' + (i + 1) + '.png', alt: i === 30 ? '' : 'Bild ' + (i + 1) }));
        view.show(rendered({ images }));
        const doc = frameDoc(h('p', {}, ...images.map(i => h('img', { 'data-img': i.id, alt: i.alt, class: 'md-img' }))));
        loadFrame(frame, doc);
        const blocked = () => doc.querySelectorAll('span').map(s => [s.textContent, s.getAttribute('title')]);
        eq(blocked(), [['Image', 'Image not loaded: too many images in this file (at most 30)'], ['Bild 32', 'Image not loaded: too many images in this file (at most 30)']], 'zu viele');
        view.setImage('I1', null, '');
        eq(blocked()[0][1], 'Image not loaded: unknown reason', 'unbekannter Grund');
        """);
}
