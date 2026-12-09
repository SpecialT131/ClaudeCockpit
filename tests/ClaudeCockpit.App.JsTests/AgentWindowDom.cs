// AgentWindowDom.cs – gemeinsames Schein-DOM und Testdaten der Agentenseite
// Stand: 2026-11-30
namespace ClaudeCockpit.App.JsTests;

internal static class AgentWindowDom
{
    /// <summary>Schein-Dokument, Uhr und Zeitgeber (vor den Daten und dem Aufbau des Tests).</summary>
    public const string FakeDom = """
        const BASE = Date.parse('2026-10-21T10:00:00Z');
        let clock = BASE + 600 * 1000;                              // 10:10 UTC
        const NOW = clock;
        Date.now = () => clock;
        const timers = new Map();
        let nextTimer = 1;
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
        let focusEvents = false;  // Tests schalten es zu: focus() feuert synchron focusout/focusin wie der Browser
        const observers = [];
        globalThis.ResizeObserver = class {
          constructor(cb) { this.cb = cb; this.nodes = []; observers.push(this); }
          observe(node) { this.nodes.push(node); }
          disconnect() { this.nodes = []; }
        };
        const resize = () => { for (const o of observers) o.cb([]); };
        // Schein-MouseEvent für dispatchEvent (Teil 7b, Task 7, Fix-Runde 2): nur die Felder aus init und type.
        globalThis.MouseEvent = class FakeMouseEvent {
          constructor(type, init = {}) { Object.assign(this, init); this.type = type; }
        };
        const rafQueue = [];
        globalThis.requestAnimationFrame = fn => { rafQueue.push(fn); return rafQueue.length; };
        const nextFrame = () => { for (const fn of rafQueue.splice(0)) fn(clock); };
        let moves = 0, writes = 0;
        let fakeCompactHeight = 0;  // Höhe kompakter Kacheln ohne gesetztes offsetHeight (Kacheln entstehen erst beim Zeichnen)
        const scrolled = [];
        let layout = null;  // Schein-Layout (Fix FB-4b): el → Rechteck oder null für Elemente ohne eigenes rect
        const sibling = node => {
          const parent = node.parentNode;
          return parent ? parent.childNodes[parent.childNodes.indexOf(node) + 1] ?? null : null;
        };
        const camel = name => name.replace(/-([a-z])/g, (_, c) => c.toUpperCase());
        class FakeText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { writes++; this.data = String(v); }
          get nextSibling() { return sibling(this); }
          remove() { if (this.parentNode) { writes++; this.parentNode.childNodes.splice(this.parentNode.childNodes.indexOf(this), 1); this.parentNode = null; } }
          contains(other) { return other === this; }
        }
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.listeners = {}; this._hidden = false; this._className = '';
            this.dataset = new Proxy({}, {
              set(t, k, v) { writes++; t[k] = String(v); return true; },
              deleteProperty(t, k) { writes++; delete t[k]; return true; },
            });
            this.scrollTop = 0; this.scrollHeight = 0; this.clientHeight = 0; this.clientWidth = 0;
            this.offsetWidth = 0; this.rect = null; this.value = '';
            this.style = {
              props: {},
              setProperty(k, v) { writes++; this.props[k] = String(v); },
              removeProperty(k) { writes++; delete this.props[k]; },
              getPropertyValue(k) { return this.props[k] ?? ''; },
            };
          }
          /** Gesetzt gilt der gesetzte Wert; sonst fakeCompactHeight für kompakte Kacheln, 0 für alle anderen. */
          get offsetHeight() {
            if (this._offsetHeight !== undefined) return this._offsetHeight;
            return this._className.split(' ').includes('tile--compact') ? fakeCompactHeight : 0;
          }
          set offsetHeight(v) { this._offsetHeight = v; }
          get id() { return this.attrs.id ?? ''; }
          set id(v) { this.setAttribute('id', v); }
          get className() { return this._className; }
          set className(v) { writes++; this._className = String(v); }
          get hidden() { return this._hidden; }
          set hidden(v) { writes++; this._hidden = !!v; }
          get firstChild() { return this.childNodes[0] ?? null; }
          get lastChild() { return this.childNodes[this.childNodes.length - 1] ?? null; }
          get nextSibling() { return sibling(this); }
          get children() { return this.childNodes.filter(c => c.nodeType === 1); }
          get parentElement() { return this.parentNode && this.parentNode.nodeType === 1 ? this.parentNode : null; }
          get isConnected() { return document.documentElement.contains(this); }
          insertBefore(node, ref) {
            writes++;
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
            if (parent) { writes++; parent.childNodes.splice(parent.childNodes.indexOf(this), 1); this.parentNode = null; }
          }
          replaceChildren(...nodes) {
            for (const c of this.childNodes) {
              if (c.contains(document.activeElement)) document.activeElement = document.body;
              c.parentNode = null;
            }
            writes++;
            this.childNodes = [];
            this.append(...nodes);
          }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { writes++; this.replaceChildren(); if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { writes++; this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          hasAttribute(k) { return k in this.attrs; }
          removeAttribute(k) { writes++; delete this.attrs[k]; }
          /** Lauscher mit capture (true oder { capture: true }) stehen getrennt in captures und laufen in der Fangphase. */
          addEventListener(type, fn, opts) {
            const capture = opts === true || (opts !== null && typeof opts === 'object' && opts.capture === true);
            if (capture) ((this.captures ??= {})[type] ??= []).push(fn);
            else (this.listeners[type] ??= []).push(fn);
          }
          removeEventListener(type, fn, opts) {
            const capture = opts === true || (opts !== null && typeof opts === 'object' && opts.capture === true);
            const list = capture ? (this.captures ?? {})[type] : this.listeners[type];
            if (list && list.includes(fn)) list.splice(list.indexOf(fn), 1);
          }
          /** Ereignis am Element: erst die Fangphase (Lauscher mit capture von außen bis zum Ziel), dann steigt es über die
           *  Eltern bis zum Dokument auf (bubbles: false nur am Ziel); stopPropagation beendet beides. */
          fire(type, ev = {}) {
            let stopped = false;
            const e = Object.assign({
              type, target: this, prevented: false, defaultPrevented: false, bubbles: true,
              preventDefault() { this.prevented = true; this.defaultPrevented = true; },
              stopPropagation() { stopped = true; },
            }, ev);
            const path = [];
            for (let n = this; n; n = n.parentNode) path.push(n);
            for (let i = path.length - 1; i >= 0 && !stopped; i--) {
              const caps = path[i].captures ? path[i].captures[type] : null;
              if (!caps || caps.length === 0) continue;
              e.currentTarget = path[i];
              for (const fn of [...caps]) { if (stopped) break; fn(e); }
            }
            for (let n = this; n && !stopped; n = n.parentNode) {
              e.currentTarget = n;
              for (const fn of [...(n.listeners[type] ?? [])]) fn(e);
              if (!e.bubbles) return e;
            }
            if (!stopped && document.documentElement.contains(this)) document.fire(type, e);
            return e;
          }
          /** Wie dispatchEvent im Browser: das Ereignis (z. B. new MouseEvent(…)) läuft wie fire; false, wenn verhindert. */
          dispatchEvent(ev) { return !this.fire(ev.type, ev).defaultPrevented; }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          /** Einfache Selektoren, auch zusammengesetzt ohne Leerzeichen: Tag, .klasse, [attr], [attr="wert"] (data-… über dataset). */
          matches(selector) {
            return String(selector).split(',').map(s => s.trim()).some(s => {
              const parts = s.match(/\.[\w-]+|\[[^\]]+\]|^[a-zA-Z][\w-]*/g) ?? [];
              if (parts.length === 0 || parts.join('') !== s) return false;
              return parts.every(part => {
                if (part.startsWith('.')) return this.className.split(' ').includes(part.slice(1));
                if (part.startsWith('[')) {
                  const attr = /^\[([a-z-]+)(?:="([^"]*)")?\]$/.exec(part);
                  if (!attr) return false;
                  if (attr[1].startsWith('data-')) {
                    const key = camel(attr[1].slice('data-'.length));
                    return key in this.dataset && (attr[2] === undefined || this.dataset[key] === attr[2]);
                  }
                  return attr[1] in this.attrs && (attr[2] === undefined || this.attrs[attr[1]] === attr[2]);
                }
                return this.tagName === part.toUpperCase();
              });
            });
          }
          closest(selector) {
            for (let n = this; n && n.nodeType === 1; n = n.parentNode) if (n.matches(selector)) return n;
            return null;
          }
          querySelector(selector) { return walk(this, n => n.matches(selector))[0] ?? null; }
          querySelectorAll(selector) { return walk(this, n => n.matches(selector)); }
          /** Klick wie element.click() im Browser (ein click-Ereignis, steigt auf). */
          click() { return this.fire('click', { detail: 0 }); }
          getBoundingClientRect() {
            const r = typeof this.rect === 'function' ? this.rect() : (this.rect ?? (layout ? layout(this) : null));
            return Object.assign({ left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 }, r ?? {});
          }
          focus() {
            const old = document.activeElement;
            document.activeElement = this;
            if (focusEvents && old !== this && document.documentElement.contains(this)) {
              if (old && old !== document.body) old.fire('focusout', { type: 'focusout', relatedTarget: this });
              this.fire('focusin', { type: 'focusin', relatedTarget: old === document.body ? null : old });
            }
          }
          blur() { if (document.activeElement === this) document.activeElement = document.body; }
          scrollIntoView(opts) { scrolled.push([this.dataset.frame ?? this.dataset.stop ?? this.dataset.key ?? this.id, opts ?? null]); }
        }
        const docRoot = new FakeElement('html');
        const body = new FakeElement('body');
        docRoot.childNodes.push(body);
        body.parentNode = docRoot;
        globalThis.document = {
          documentElement: docRoot,
          body,
          activeElement: body,
          listeners: {},
          createElement: tag => new FakeElement(tag),
          createElementNS: (ns, tag) => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
          getElementById: id => walk(docRoot, n => n.id === id)[0] ?? null,
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); },
          removeEventListener(type, fn) { const list = this.listeners[type]; if (list && list.includes(fn)) list.splice(list.indexOf(fn), 1); },
          hasFocus: () => true,
          /** Ereignis am Dokument (direkt oder am Ende des Aufsteigens). */
          fire(type, ev = {}) {
            const e = ev.type ? ev : Object.assign({ type, target: body, prevented: false,
              preventDefault() { this.prevented = true; this.defaultPrevented = true; }, stopPropagation() {} }, ev);
            e.currentTarget = this;
            for (const fn of [...(this.listeners[type] ?? [])]) fn(e);
            return e;
          },
        };
        function walk(root, pred, out = []) {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        }
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];
        const text = (root, cls) => { const n = one(root, cls); return n ? n.textContent : null; };
        const node = (tag, id, cls = '') => { const n = new FakeElement(tag); if (id) n.id = id; if (cls) n.className = cls; return n; };

        """;

    /// <summary>Daten wie vom Host (nach dem Schein-Dokument; nutzt BASE).</summary>
    public const string Data = """
        const iso = s => new Date(BASE + s * 1000).toISOString().replace('.000Z', 'Z');
        const at = v => (typeof v === 'number' ? iso(v) : v);
        const agent = (id, f = {}) => ({ id, kind: 'subagent', name: id, description: '', model: 'Opus 5.5', state: 'running',
            currentSession: true, callerId: null, workflowKey: null, teamKey: null, attention: null, lastText: null, recent: [],
            contextTokens: 1000, outputTokens: 100, tools: 3, version: 1, messageCount: 0, ...f,
            started: at(f.started ?? 0), finished: f.finished == null ? null : at(f.finished) });
        const sub = (id, callerId, f = {}) => agent(id, { callerId, ...f });
        const K = 'session-2ccd1790#1';
        const tm = (id, f = {}) => agent(id, { kind: 'teammate', teamKey: K, color: 'blue', ...f });
        const wa = (id, f = {}) => agent(id, { kind: 'workflow-agent', workflowKey: 'w1', ...f });
        const gate = (f = {}) => ({ index: 0, title: 'Gate', detail: null, state: 'running', total: 1, done: 0, agentIds: [], ...f });
        const runOf = (gates, f = {}) => ({ key: 'w1', name: 'review', runId: 'wf_1', state: 'running', agentCount: 1, doneCount: 0,
            durationMs: 1000, totalTokens: 1234567, totalToolCalls: 87, gates, sessionId: 's1', currentSession: true, ...f,
            started: at(f.started ?? 0), finished: f.finished == null ? null : at(f.finished) });
        const team = (f = {}) => ({ key: K, name: 'session-2ccd1790', members: [], tasks: null, ended: false, currentSession: true, ...f });
        const snap = (agents, workflows = [], version = 1) => ({ sessionId: 's1', cwd: 'C:\\p', agents, workflows, activeCount: 0,
            waitingCount: 0, version, at: iso(600) });

        """;
}
