// ModelSwitchTests.cs – Tests für model-switch.js mit Schein-DOM
// Zweck: prüft die DOM-Schicht des Schalters ohne Fenster: Statusleiste aus session-state (Modell · Effort, Hook-Zustand),
//        Auswahl nur auf Klick (Haken, Fokus, rollender tabindex, ↑/↓/Pos1/Ende, Esc → Terminal, Tab, Klick außerhalb,
//        Größenänderung), Sperre mit Grund (beim Öffnen, alle 250 ms, Tooltip), Ausführung der Folge über die
//        Terminal-API (sendKeys, screenSnapshot, onUserInput) gegen das falsche Claude aus FakeClaude.cs, Ende mit
//        Protokollzeile, vorläufigem Wert oder Hinweis, Fokus zurück ins Terminal, Abbruch durch Eingabe des Nutzers,
//        nicht bereite Tastatur, „nicht bereit“ mitten in der Folge, Ende von Claude und Neustart. Jede Folge prüft,
//        dass keine verbotene Taste (Enter, Tab, Fremdes) in Claudes Regler oder Modellwahl ankam. Das Schein-DOM bildet
//        nur nach, was model-switch.js und dom.js benutzen; das echte Verhalten im Fenster belegt der Rauchtest.
//        Seit Fix 7, Runde 2: Esc in der Auswahl meldet das keydown an focusTerminal.
//        Meldung an das Register der Überdeckung (CheckRegister mit
//        OverlayWatchTests.FakeRegister: einmal angemeldet, changed() bei Öffnen und Schließen, danach nichts „offen“).
//        Sperre, solange der Diktat-Knopf die Leertaste hält (otherRunning), und isRunning().
//        gegenseitige Sperre mit dem Sitzungswechsel (sessionSwitchRunning; der Schalter
//        startet nicht, solange der Wechsel tippt, und meldet seinerseits sessionSwitchBusy).
// Stand: 2026-12-11
namespace ClaudeCockpit.App.JsTests;

public sealed class ModelSwitchTests
{
    private const string FakeDom = """
        // ---- Uhr und Zeitgeber (schedule/cancel des Schalters) ----
        let clock = 100000;
        const timers = new Map();
        let nextTimer = 1;
        const schedule = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + ms }); return id; };
        const cancel = id => { timers.delete(id); };
        const advance = ms => {
          const end = clock + ms;
          for (;;) {
            let due = null;
            for (const entry of timers) if (entry[1].at <= end && (!due || entry[1].at < due[1].at)) due = entry;
            if (!due) break;
            timers.delete(due[0]);
            clock = due[1].at;
            due[1].fn();
          }
          clock = end;
        };

        // ---- Schein-DOM ----
        const doc = { activeElement: null, documentElement: { clientWidth: 1000 }, listeners: [] };
        const win = { listeners: [] };
        const hiddenUp = node => { for (let n = node; n; n = n.parentNode) if (n.hidden) return true; return false; };
        class FakeElement {
          constructor(tag, className = '') {
            this.tagName = tag.toUpperCase(); this.className = className; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this._hidden = false; this.disabled = false;
            this.style = {}; this.text = '';
          }
          get hidden() { return this._hidden; }
          set hidden(v) {
            this._hidden = !!v;
            if (this._hidden && this.contains(doc.activeElement)) doc.activeElement = body;   // wie im Browser
          }
          appendChild(node) { node.parentNode = this; this.childNodes.push(node); return node; }
          replaceChildren(...nodes) { this.childNodes = []; this.text = ''; for (const n of nodes) this.appendChild(n); }
          get textContent() { return this.childNodes.length ? this.childNodes.map(c => c.textContent).join('') : this.text; }
          set textContent(v) { this.childNodes = []; this.text = String(v); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { delete this.attrs[k]; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() { if (!this.disabled && !hiddenUp(this)) doc.activeElement = this; }
          matches(selector) {
            if (selector.startsWith('.')) return this.className.split(' ').includes(selector.slice(1));
            const m = /^\[([\w-]+)="([^"]*)"\]$/.exec(selector);
            return !!m && this.getAttribute(m[1]) === m[2];
          }
          querySelectorAll(selector) {
            const out = [];
            const walk = n => { for (const c of n.childNodes) { if (c.matches(selector)) out.push(c); walk(c); } };
            walk(this);
            return out;
          }
          querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
          getBoundingClientRect() { return { left: 780, right: 900, top: 572, bottom: 594, width: 120, height: 22 }; }
        }
        globalThis.document = { createElement: tag => new FakeElement(tag) };   // icon() baut seine Symbole damit
        doc.addEventListener = (type, fn, capture) => doc.listeners.push({ type, fn, capture: capture === true });
        win.addEventListener = (type, fn) => win.listeners.push({ type, fn });
        const event = (target, extra = {}) => Object.assign({
          target, prevented: false, isComposing: false, ctrlKey: false, altKey: false, metaKey: false, shiftKey: false,
          preventDefault() { this.prevented = true; }, stopPropagation() {},
        }, extra);
        // Erfassung am Dokument, dann Ziel und Vorfahren (Bubbling), dann Bubbling am Dokument.
        function dispatch(target, type, extra = {}) {
          const ev = event(target, extra);
          for (const l of doc.listeners) if (l.type === type && l.capture) l.fn(ev);
          for (let n = target; n; n = n.parentNode) for (const fn of n.listeners[type] ?? []) fn(ev);
          for (const l of doc.listeners) if (l.type === type && !l.capture) l.fn(ev);
          return ev;
        }
        const resize = () => { for (const l of win.listeners) if (l.type === 'resize') l.fn({}); };
        // Klick wie im Browser: mousedown (Fokus auf eine Schaltfläche), dann click.
        function click(node) {
          dispatch(node, 'mousedown');
          if (node.tagName === 'BUTTON') node.focus();
          if (!node.disabled) dispatch(node, 'click');
        }
        const press = (key, extra = {}) => dispatch(doc.activeElement, 'keydown', { key, ...extra });

        const body = new FakeElement('body');
        const ui = {};
        ui.terminal = body.appendChild(new FakeElement('textarea', 'xterm-helper-textarea'));
        ui.search = body.appendChild(new FakeElement('input', 'search-input'));
        const statusItem = (tag, cls) => {
          const node = new FakeElement(tag, cls);
          node.appendChild(new FakeElement('span', 'status-symbol'));
          node.appendChild(new FakeElement('span', 'status-value'));
          if (tag === 'button') node.appendChild(new FakeElement('span', 'status-chevron'));
          return node;
        };
        ui.hooks = body.appendChild(statusItem('span', 'status-item'));
        ui.hooks.dataset.state = 'pending';
        ui.hooks.querySelector('.status-value').textContent = 'Hooks warten';
        ui.button = body.appendChild(statusItem('button', 'status-button'));
        ui.button.setAttribute('aria-expanded', 'false');
        ui.button.querySelector('.status-value').textContent = '–';
        ui.picker = body.appendChild(new FakeElement('div', 'model-picker'));
        ui.picker.setAttribute('role', 'menu');
        ui.picker.setAttribute('tabindex', '-1');
        ui.picker.hidden = true;
        ui.reason = ui.picker.appendChild(new FakeElement('p', 'model-picker__reason'));
        ui.reason.hidden = true;
        for (const [kind, values] of [['effort', EFFORT_LEVELS], ['model', MODEL_FAMILIES.map(f => f.id)]]) {
          const group = ui.picker.appendChild(new FakeElement('div', 'model-picker__group'));
          for (const value of values) {
            const item = group.appendChild(new FakeElement('button', 'model-picker__item'));
            item.setAttribute('role', 'menuitemradio');
            item.setAttribute('aria-checked', 'false');
            item.setAttribute('tabindex', '-1');
            item.dataset.kind = kind;
            item.dataset.value = value;
            item.appendChild(new FakeElement('span', 'model-picker__check'));
            item.appendChild(new FakeElement('span')).textContent = value;
          }
        }
        doc.activeElement = ui.terminal;

        // ---- Terminal mit falschem Claude (FakeClaude.cs) ----
        let claude = fakeClaude();
        let terminalBuilt = true;
        let keyboardReady = true;
        const sent = [];
        const inputListeners = new Set();
        const term = {
          focus() { doc.activeElement = ui.terminal; },
          sendKeys(keys) {
            if (!keyboardReady) return false;
            for (const k of keys) { sent.push(k.key); claude.press(k.key, clock); }
            return true;
          },
          screenSnapshot() { return claude.screen(clock); },
          onUserInput(listener) { inputListeners.add(listener); return () => { inputListeners.delete(listener); }; },
        };
        const userInput = kind => { for (const l of [...inputListeners]) l(kind); };
        const typeInClaude = text => { for (const ch of text) claude.press(ch, clock); };

        // ---- Schalter ----
        const logs = [], banners = [];
        let terminalFocus = 0;
        const focusTriggers = []; // Art des Auslösers je focusTerminal (Fix 7, Runde 2)
        let voiceBusy = false; // Diktat-Knopf hält gerade die Leertaste (Plan Mikrofon-Knopf, Task 4)
        let sessionSwitchBusy = false; // der Sitzungswechsel tippt gerade (Plan Unendlich-Sitzung Teil 1, Task 10)
        const sw = createModelSwitch(
          { button: ui.button, hooks: ui.hooks, picker: ui.picker, reason: ui.reason },
          {
            getTerminal: () => (terminalBuilt ? term : null),
            bridge: { log: (level, text) => logs.push([level, text]) },
            showBanner: (level, text) => banners.push([level, text]),
            focusTerminal: t => { terminalFocus++; focusTriggers.push(t ? t.type : 'ohne'); term.focus(); },
            now: () => clock, schedule, cancel, doc, win,
            overlays: globalThis.testOverlays ?? null, // Stufe B (nur CheckRegister)
            otherRunning: () => voiceBusy,
            sessionSwitchRunning: () => sessionSwitchBusy,
          });
        const READY = { model: 'Sonnet 5.5', modelId: 'claude-sonnet-5-5', effort: 'high', permissionMode: 'default', ready: true, notReady: null, hooks: 'ok' };
        const state = (extra = {}) => sw.setSessionState({ type: 'session-state', ...READY, ...extra });
        const items = () => ui.picker.querySelectorAll('[role="menuitemradio"]');
        const itemOf = (kind, value) => items().find(i => i.dataset.kind === kind && i.dataset.value === value);
        const keyOf = node => node ? (node.dataset.kind ? node.dataset.kind + ':' + node.dataset.value : node.className) : null;
        const checked = () => items().filter(i => i.getAttribute('aria-checked') === 'true').map(keyOf);
        const disabledCount = () => items().filter(i => i.disabled).length;
        const tabbable = () => items().filter(i => i.getAttribute('tabindex') === '0').map(keyOf);
        const value = node => node.querySelector('.status-value').textContent;
        const symbol = node => node.querySelector('.status-symbol');
        const focused = () => keyOf(doc.activeElement);
        // Takt laufen lassen, bis keine Folge mehr läuft (höchstens 20 s).
        function settle() {
          for (let i = 0; i < 400 && ui.button.dataset.state === 'running'; i++) advance(50);
        }

        """;

    private static void Check(string body) =>
        JsModule.Load("model-switch.js", "picker-sequence.js", "status-bar.js", "agent-states.js", "icons.js").Check(FakeClaude.Script + FakeDom + body);

    private static void CheckRegister(string body) =>
        JsModule.Load("model-switch.js", "picker-sequence.js", "status-bar.js", "agent-states.js", "icons.js").Check(FakeClaude.Script + OverlayWatchTests.FakeRegister + FakeDom + body);

    // Die Auswahl meldet Öffnen und Schließen an das Register der
    // Überdeckung (die Anzeige claude.ai blendet sich darunter aus); nach Esc, Klick daneben und Größenänderung bleibt nichts „offen“.
    [Fact]
    public void Auswahl_meldet_Oeffnen_und_Schliessen_an_das_Register() => CheckRegister("""
        eq([ovl.parts.length, ovl.changes, ovl.parts[0].isOpen()], [1, 0, false], 'beim Anlegen einmal angemeldet, zu');
        state();
        click(ui.button);
        eq([ovl.changes, ovl.parts[0].isOpen()], [1, true], 'Klick öffnet: gemeldet, offen');
        press('Escape');
        eq([ovl.changes, ovl.parts[0].isOpen()], [2, false], 'Esc: gemeldet, zu');
        click(ui.button);
        dispatch(ui.search, 'mousedown');
        eq([ovl.changes, ovl.parts[0].isOpen()], [4, false], 'Klick daneben: gemeldet, zu');
        click(ui.button);
        resize();
        eq([ovl.changes, ovl.parts[0].isOpen()], [6, false], 'Größenänderung: gemeldet, zu');
        """);

    [Fact]
    public void Statusleiste_folgt_session_state_ohne_Fokuswechsel() => Check("""
        eq([value(ui.button), ui.hooks.dataset.state, value(ui.hooks)], ['–', 'pending', 'Hooks warten'], 'vor dem ersten Hook');
        state();
        eq([value(ui.button), symbol(ui.button).textContent], ['Sonnet 5.5 · high', ''], 'Modell · Effort');
        eq([ui.hooks.dataset.state, symbol(ui.hooks).textContent, value(ui.hooks), ui.hooks.getAttribute('title')],
           ['ok', ICONS[describeHooks('ok').icon], 'Hooks aktiv', 'Cockpit-Hooks aktiv.'], 'Hook-Zustand');
        eq(ui.button.getAttribute('title'), 'Modell: Sonnet 5.5 (claude-sonnet-5-5)\nEffort: high\n'
          + 'Klicken: Modell oder Effort nur für diese Sitzung umschalten.', 'Tooltip frei');
        state({ hooks: 'off' });
        eq([ui.hooks.dataset.state, symbol(ui.hooks).textContent, value(ui.hooks)], ['warn', ICONS[describeHooks('off').icon], 'Hooks aus'], 'ohne Hooks');
        eq([describeHooks('ok').icon === describeHooks('off').icon, ICONS.running === ICONS.done], [false, false], 'Symbole der Zustände verschieden');
        eq(symbol(ui.hooks).childNodes.map(n => n.className), ['wb-icon'], 'genau ein Symbol aus ICONS');
        eq(ui.button.getAttribute('title').split('\n').pop(), 'Ohne Cockpit-Hooks nicht verfügbar.', 'Tooltip gesperrt');
        eq([focused(), terminalFocus, ui.picker.hidden], ['xterm-helper-textarea', 0, true], 'Fokus bleibt im Terminal, keine Auswahl');
        """);

    [Fact]
    public void Haken_und_Pfeil_kommen_aus_ICONS() => Check("""
        state();
        eq(ui.button.querySelector('.status-chevron').childNodes.map(n => [n.className, n.textContent]),
           [['wb-icon wb-icon--small', ICONS.chevronDown]], 'Pfeil nach dem Wert');
        click(ui.button);
        const marks = node => node.querySelector('.model-picker__check').childNodes.map(n => [n.className, n.textContent]);
        const on = items().filter(i => i.getAttribute('aria-checked') === 'true');
        const off = items().filter(i => i.getAttribute('aria-checked') !== 'true');
        eq(on.length > 0 && off.length > 0, true, 'gewählte und nicht gewählte Einträge');
        eq(on.map(marks), on.map(() => [['wb-icon wb-icon--small', ICONS.check]]), 'gewählt: ein Haken aus ICONS');
        eq(off.map(marks), off.map(() => []), 'nicht gewählt: leerer Platz');
        """);

    [Fact]
    public void Tooltip_nennt_den_Sperrgrund_beim_Überfahren() => Check("""
        state();
        typeInClaude('abc');
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('title').split('\n'),
           ['Modell: Sonnet 5.5 (claude-sonnet-5-5)', 'Effort: high', 'Eingabezeile nicht leer.'], 'gesperrt');
        for (let i = 0; i < 3; i++) claude.press('Backspace', clock);
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('title').split('\n').pop(), 'Klicken: Modell oder Effort nur für diese Sitzung umschalten.', 'frei');
        eq(focused(), 'xterm-helper-textarea', 'Überfahren nimmt keinen Fokus');
        """);

    [Fact]
    public void Auswahl_öffnet_auf_Klick_mit_Haken_und_Fokus() => Check("""
        state();
        click(ui.button);
        eq([ui.picker.hidden, ui.button.getAttribute('aria-expanded'), ui.picker.style.right], [false, 'true', '100px'], 'offen, rechtsbündig zur Schaltfläche');
        eq(checked(), ['effort:high', 'model:sonnet'], 'Haken nach session-state');
        eq([disabledCount(), ui.reason.hidden], [0, true], 'alles frei');
        eq([focused(), tabbable()], ['effort:high', ['effort:high']], 'Fokus auf dem angehakten Eintrag');
        state({ effort: 'max', model: 'Default (recommended)' });
        eq(checked(), ['effort:max'], 'offene Auswahl folgt session-state, „Standard“ nie angehakt');
        eq(focused(), 'effort:high', 'Fokus bleibt, wo er war');
        click(ui.button);
        eq([ui.picker.hidden, ui.button.getAttribute('aria-expanded'), focused()], [true, 'false', 'status-button'], 'zweiter Klick schließt');
        eq(timers.size, 0, 'kein Zeitgeber bei geschlossener Auswahl');
        """);

    [Fact]
    public void Pfeile_Pos1_Ende_wandern_über_freie_Einträge() => Check("""
        state();
        click(ui.button);
        let ev = press('ArrowDown');
        eq([focused(), tabbable(), ev.prevented], ['effort:xhigh', ['effort:xhigh'], true], '↓');
        press('End');
        eq(focused(), 'model:fable', 'Ende');
        press('ArrowDown');
        eq(focused(), 'model:fable', 'kein Umlauf unten');
        press('Home');
        eq(focused(), 'effort:low', 'Pos1');
        press('ArrowUp');
        eq(focused(), 'effort:low', 'kein Umlauf oben');
        ev = press('ArrowDown', { ctrlKey: true });
        eq([focused(), ev.prevented], ['effort:low', false], 'mit Strg nichts');
        ev = press('Enter');
        eq([ev.prevented, ui.picker.hidden], [false, false], 'Enter bleibt dem Knopf (nativer Klick)');
        """);

    [Fact]
    public void Esc_Tab_Klick_außerhalb_und_Größenänderung_schließen() => Check("""
        state();
        click(ui.button);
        const esc = press('Escape');
        eq([ui.picker.hidden, esc.prevented, focused(), terminalFocus], [true, true, 'xterm-helper-textarea', 1], 'Esc → Terminal');

        click(ui.button);
        const tab = press('Tab');
        eq([ui.picker.hidden, tab.prevented, focused(), terminalFocus], [true, false, 'status-button', 1],
           'Tab schließt; der Browser führt Tab von der Schaltfläche aus weiter');

        click(ui.button);
        dispatch(ui.search, 'mousedown');
        eq([ui.picker.hidden, terminalFocus], [true, 1], 'Klick außerhalb schließt ohne Fokus ins Terminal');

        click(ui.button);
        dispatch(itemOf('effort', 'low'), 'mousedown');
        eq(ui.picker.hidden, false, 'mousedown in der Auswahl schließt nicht');
        resize();
        eq([ui.picker.hidden, timers.size], [true, 0], 'Größenänderung schließt');
        eq([sent, banners, logs], [[], [], []], 'nichts gesendet, kein Hinweis');
        """);

    // Esc in der Auswahl gibt focusTerminal das keydown – main.js legt den Fokus
    // damit erst nach dem Loslassen ins Terminal (ein gehaltenes Esc ginge sonst an Claude).
    [Fact]
    public void Esc_in_der_Auswahl_meldet_das_keydown() => Check("""
        state();
        click(ui.button);
        press('Escape', { type: 'keydown' });
        eq([ui.picker.hidden, focusTriggers], [true, ['keydown']], 'Esc: focusTerminal mit dem keydown');
        """);

    [Fact]
    public void Gesperrt_mit_Grund_und_Fokus_auf_der_Auswahl() => Check("""
        click(ui.button);
        eq([ui.reason.hidden, ui.reason.textContent, disabledCount()], [false, 'Claude hat sich noch nicht gemeldet.', 10], 'vor dem ersten Hook');
        eq([focused(), tabbable()], ['model-picker', []], 'Fokus auf der Auswahl selbst');
        press('Escape');

        state({ ready: false, notReady: 'working' });
        click(ui.button);
        eq(ui.reason.textContent, 'Claude arbeitet.', 'Grund des Trackers mit einem Punkt');
        press('Escape');

        state();
        terminalBuilt = false;
        click(ui.button);
        eq(ui.reason.textContent, 'Claudes Eingabezeile ist nicht zu sehen.', 'ohne Terminal');
        press('Escape');
        terminalBuilt = true;

        typeInClaude('abc');
        click(ui.button);
        eq([ui.reason.textContent, disabledCount()], ['Eingabezeile nicht leer.', 10], 'getippter Text');
        click(itemOf('effort', 'low'));
        eq([sent, ui.picker.hidden], [[], false], 'gesperrter Eintrag sendet nichts');
        """);

    [Fact]
    public void Sperre_wird_alle_250_ms_aufgefrischt() => Check("""
        state();
        click(ui.button);
        eq(focused(), 'effort:high', 'frei');
        typeInClaude('x');
        advance(240);
        eq(disabledCount(), 0, 'vor 250 ms unverändert');
        advance(10);
        eq([disabledCount(), ui.reason.textContent, focused()], [10, 'Eingabezeile nicht leer.', 'model-picker'], 'gesperrt, Fokus auf der Auswahl');
        claude.press('Backspace', clock);
        advance(250);
        eq([disabledCount(), ui.reason.hidden, focused()], [0, true, 'effort:high'], 'wieder frei, Fokus zurück auf den Haken');
        press('Escape');
        eq(timers.size, 0, 'Auffrischen endet mit der Auswahl');
        """);

    [Fact]
    public void Wahl_führt_die_Folge_aus_und_zeigt_den_Wert_vorläufig() => Check("""
        state();
        click(ui.button);
        click(itemOf('effort', 'low'));
        eq([ui.picker.hidden, focused()], [true, 'status-button'], 'Auswahl zu, Fokus auf der Schaltfläche');
        eq([ui.button.dataset.state, ui.button.getAttribute('aria-busy'), symbol(ui.button).textContent, value(ui.button)],
           ['running', 'true', ICONS.running, 'Effort → low …'], 'läuft');
        eq(symbol(ui.button).childNodes.map(n => n.className), ['wb-icon wb-icon--spin'], 'das Symbol „läuft“ dreht (wb-icon--spin)');
        eq(ui.button.getAttribute('title').includes(ICONS.running), false, 'kein Zeichen der Symbolschrift im Tooltip');
        click(ui.button);
        eq(ui.picker.hidden, true, 'Klick während der Folge öffnet nichts');
        settle();
        eq(sent, ['/', 'e', 'f', 'f', 'o', 'r', 't', 'Enter', 'ArrowLeft', 'ArrowLeft', 's'], 'Tasten');
        eq(claude.violations, [], 'keine verbotene Taste in Claudes Menüs');
        eq(claude.state().effort, 'low', 'Claude hat low');
        eq([logs, banners], [[['info', 'Schalter: Effort → low, erfolgreich']], []], 'Protokoll, kein Hinweis');
        eq([ui.button.dataset.state, ui.button.getAttribute('aria-busy'), value(ui.button), symbol(ui.button).textContent],
           ['pending', null, 'Sonnet 5.5 · low', ''], 'vorläufiger Wert');
        eq(ui.button.getAttribute('title').includes('Neu eingestellt; Claude bestätigt den Wert mit dem nächsten Hook.'), true, 'Tooltip vorläufig');
        eq([focused(), terminalFocus, inputListeners.size, timers.size], ['xterm-helper-textarea', 1, 0, 0], 'Fokus zurück, abgemeldet, kein Takt');
        state({ effort: 'low' });
        eq([ui.button.dataset.state, value(ui.button)], ['idle', 'Sonnet 5.5 · low'], 'Claude bestätigt');
        click(ui.button);
        eq(checked(), ['effort:low', 'model:sonnet'], 'Haken auf dem neuen Wert');
        """);

    [Fact]
    public void Modell_über_die_Familie() => Check("""
        state();
        click(ui.button);
        click(itemOf('model', 'fable'));
        eq(value(ui.button), 'Modell → Fable …', 'läuft');
        settle();
        eq(sent.slice(0, 7), ['/', 'm', 'o', 'd', 'e', 'l', 'Enter'], 'Befehl');
        eq(sent[sent.length - 1], 's', 'nur für die Sitzung');
        eq(claude.violations, [], 'keine verbotene Taste');
        eq([logs, banners], [[['info', 'Schalter: Modell → Fable, erfolgreich']], []], 'Protokoll');
        eq([value(ui.button), ui.button.dataset.state], ['Fable 5.1 · high', 'pending'], 'vorläufiges Modell aus Claudes Ergebniszeile');
        click(ui.button);
        eq(checked(), ['effort:high', 'model:fable'], 'Haken folgt dem angezeigten Wert');
        """);

    [Fact]
    public void Abbruch_zeigt_einen_Hinweis_und_keinen_Wert() => Check("""
        claude = fakeClaude({ ignoreArrows: true });
        state();
        click(ui.button);
        click(itemOf('effort', 'max'));
        settle();
        eq(sent.slice(7), ['Enter', 'ArrowRight', 'Escape'], 'ein Pfeil, dann Esc');
        eq(claude.violations, [], 'keine verbotene Taste');
        eq(logs, [['info', 'Schalter: Effort → max, abgebrochen']], 'Protokoll');
        eq(banners.length === 1 && banners[0][0] === 'warn' && banners[0][1].startsWith('Schalter: '), true, 'Hinweis „warn“');
        eq([ui.button.dataset.state, value(ui.button)], ['idle', 'Sonnet 5.5 · high'], 'kein vorläufiger Wert');
        eq([focused(), terminalFocus], ['xterm-helper-textarea', 1], 'Fokus zurück ins Terminal');
        """);

    [Fact]
    public void Eingabe_des_Nutzers_bricht_ohne_weitere_Taste_ab() => Check("""
        state();
        click(ui.button);
        click(itemOf('effort', 'low'));
        while (!sent.includes('Enter')) advance(50);
        const before = sent.length;
        term.focus();                 // der Nutzer klickt ins Terminal …
        userInput('key');             // … und tippt
        advance(2000);
        eq(sent.length, before, 'danach keine Taste');
        eq(banners, [['warn', 'Schalter: Abgebrochen: Eingabe im Terminal.']], 'Hinweis');
        eq(logs, [['info', 'Schalter: Effort → low, abgebrochen']], 'Protokoll');
        eq([inputListeners.size, timers.size, terminalFocus], [0, 0, 0], 'abgemeldet; Fokus lag schon im Terminal');
        eq(claude.violations, [], 'keine verbotene Taste');
        """);

    // ---- Englisch: nur Texte, gleiche Tasten ----

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery("?lang=en", "model-switch.js", "picker-sequence.js", "status-bar.js", "agent-states.js", "icons.js")
            .Check(FakeClaude.Script + FakeDom + body);

    [Fact]
    public void Texte_englisch_Tooltip_Hinweis_und_Protokoll() => CheckEn("""
        state();
        eq(ui.button.getAttribute('title').split('\n').pop(), 'Click: switch model or effort for this session only.', 'Tooltip frei');
        state({ hooks: 'off' });
        eq(ui.button.getAttribute('title').split('\n').pop(), 'Not available without Cockpit hooks.', 'Tooltip gesperrt');
        state();
        click(ui.button);
        click(itemOf('effort', 'low'));
        eq(value(ui.button), 'Effort → low…', 'Beschriftung während der Folge');
        while (!sent.includes('Enter')) advance(50);
        userInput('key');
        advance(2000);
        eq(banners, [['warn', 'Switch: Cancelled: input in the terminal.']], 'Hinweis englisch');
        eq(logs, [['info', 'Schalter: Effort → low, abgebrochen']], 'Protokoll bleibt deutsch');
        eq(claude.violations, [], 'keine verbotene Taste');
        """);

    [Fact]
    public void Nicht_bereite_Tastatur_sendet_nichts() => Check("""
        state();
        keyboardReady = false;
        click(ui.button);
        click(itemOf('model', 'opus'));
        eq(sent, [], 'nichts gesendet');
        eq(banners, [['warn', 'Schalter: Claudes Tastatur ist nicht bereit.']], 'Hinweis');
        eq(logs, [['info', 'Schalter: Modell → Opus, abgebrochen']], 'Protokoll');
        eq([ui.button.dataset.state, inputListeners.size, timers.size], ['idle', 0, 0], 'beendet');
        """);

    [Fact]
    public void Bereit_false_mitten_in_der_Folge_endet_ohne_Taste() => Check("""
        // /effort und /model lösen kein Hook-Ereignis aus; ready false heißt Freigabe, Frage oder Arbeit.
        state();
        click(ui.button);
        click(itemOf('effort', 'xhigh'));
        while (!sent.includes('Enter')) advance(50);
        const before = sent.length;
        state({ ready: false, notReady: 'permission' });
        advance(2000);
        eq(sent.length, before, 'danach keine Taste');
        eq([ui.button.dataset.state, ui.button.getAttribute('aria-busy'), value(ui.button)], ['idle', null, 'Sonnet 5.5 · high'],
           'beendet, kein vorläufiger Wert');
        eq(banners, [['warn', 'Schalter: Freigabe offen; bitte im Terminal prüfen.']], 'Hinweis mit dem Grund des Trackers');
        eq(logs, [['info', 'Schalter: Effort → xhigh, abgebrochen']], 'Protokoll');
        eq([inputListeners.size, timers.size, focused(), terminalFocus], [0, 0, 'xterm-helper-textarea', 1], 'abgemeldet, Fokus zurück ins Terminal');
        eq(claude.violations, [], 'keine verbotene Taste');
        """);

    [Fact]
    public void Bereit_bleibt_true_mitten_in_der_Folge() => Check("""
        // Gegenstück: ein session-state mit ready true (etwa ein neuer Effort aus dem Protokoll) hält die Folge nicht an.
        state();
        click(ui.button);
        click(itemOf('effort', 'xhigh'));
        while (!sent.includes('Enter')) advance(50);
        state({ effort: 'medium' });
        settle();
        eq([logs, banners], [[['info', 'Schalter: Effort → xhigh, erfolgreich']], []], 'erfolgreich');
        """);

    [Fact]
    public void Fokus_bleibt_wo_der_Nutzer_ihn_hingesetzt_hat() => Check("""
        state();
        click(ui.button);
        click(itemOf('effort', 'medium'));
        ui.search.focus();            // der Nutzer klickt während der Folge ins Suchfeld
        settle();
        eq([logs.length, focused(), terminalFocus], [1, 'search-input', 0], 'kein Fokus ins Terminal');
        """);

    [Fact]
    public void Gesperrt_beim_Klick_vor_dem_Auffrischen() => Check("""
        // Die Einträge sind noch frei (Auffrischen alle 250 ms), Claudes Eingabezeile aber schon nicht
        // mehr leer – die Prüfung beim Klick hält die Folge an.
        state();
        click(ui.button);
        typeInClaude('x');
        eq(disabledCount(), 0, 'Einträge noch frei');
        click(itemOf('effort', 'low'));
        eq([sent, ui.picker.hidden, ui.reason.textContent, disabledCount()], [[], false, 'Eingabezeile nicht leer.', 10],
           'nichts gesendet, Auswahl offen mit Grund');
        eq([logs, banners, ui.button.dataset.state, focused()], [[], [], 'idle', 'model-picker'], 'keine Folge, Fokus in der Auswahl');
        """);

    [Fact]
    public void Fehler_im_Takt_beendet_die_Folge_ohne_Taste() => Check("""
        // Wirft das Terminal (Bildschirm, Tasten) oder die Folge, bleibt die Schaltfläche nie auf „läuft“.
        state();
        click(ui.button);
        click(itemOf('effort', 'low'));
        while (!sent.includes('Enter')) advance(50);
        const before = sent.length;
        const screenSnapshot = term.screenSnapshot;
        term.screenSnapshot = () => { throw new TypeError('Bildschirmtext gehört nicht ins Protokoll'); };
        advance(200);
        eq(sent.length, before, 'keine Taste mehr');
        eq([ui.button.dataset.state, ui.button.getAttribute('aria-busy'), value(ui.button)], ['idle', null, 'Sonnet 5.5 · high'],
           'Schaltfläche nicht mehr „läuft“');
        eq(logs, [['warn', 'Schalter: interner Fehler (TypeError).'], ['info', 'Schalter: Effort → low, abgebrochen']],
           'nur der Name des Fehlers ins Protokoll');
        eq(banners, [['warn', 'Schalter: Interner Fehler; bitte im Terminal prüfen.']], 'Hinweis');
        eq([inputListeners.size, timers.size, focused()], [0, 0, 'xterm-helper-textarea'], 'abgemeldet, kein Takt, Fokus zurück');
        term.screenSnapshot = screenSnapshot;
        click(ui.button);
        eq(ui.reason.textContent, 'Claudes Eingabezeile ist nicht zu sehen.', 'danach nicht mehr „Umschalten läuft …“ (Claudes Regler ist noch offen)');
        """);

    [Fact]
    public void Fehler_beim_Start_beendet_die_Folge() => Check("""
        state();
        term.sendKeys = () => { throw new RangeError('x'); };
        click(ui.button);
        click(itemOf('model', 'opus'));
        eq([ui.button.dataset.state, ui.button.getAttribute('aria-busy')], ['idle', null], 'Schaltfläche nicht mehr „läuft“');
        eq(logs, [['warn', 'Schalter: interner Fehler (RangeError).'], ['info', 'Schalter: Modell → Opus, abgebrochen']], 'Protokoll');
        eq([inputListeners.size, timers.size], [0, 0], 'abgemeldet, kein Takt');
        """);

    [Fact]
    public void Größenänderung_und_Ende_von_Claude_geben_den_Fokus_ans_Terminal() => Check("""
        // Schließt die Auswahl ohne Klick, während der Fokus in ihr liegt, bekommt ihn das Terminal
        // (sonst läge er auf der Seite, und Tasten gingen ins Leere).
        state();
        click(ui.button);
        resize();
        eq([ui.picker.hidden, focused(), terminalFocus], [true, 'xterm-helper-textarea', 1], 'Größenänderung, Fokus in der Auswahl');
        click(ui.button);
        ui.search.focus();
        resize();
        eq([ui.picker.hidden, focused(), terminalFocus], [true, 'search-input', 1], 'Fokus außerhalb der Auswahl bleibt');
        click(ui.button);
        terminalBuilt = false;
        resize();
        eq([doc.activeElement === body, terminalFocus], [true, 1], 'ohne Terminal kein Fokuswechsel');
        terminalBuilt = true;
        click(ui.button);
        sw.claudeExited();
        eq([ui.picker.hidden, focused(), terminalFocus], [true, 'xterm-helper-textarea', 2], 'Ende von Claude, Fokus in der Auswahl');
        """);

    // Schalter und Diktat-Knopf sperren sich gegenseitig über isRunning() – solange der Knopf die
    // Leertaste hält (otherRunning), tippt der Schalter nicht; isRunning() sagt dem Knopf, wann der Schalter tippt.
    [Fact]
    public void Gesperrt_solange_das_Diktat_läuft_und_isRunning() => Check("""
        state();
        voiceBusy = true;
        click(ui.button);
        eq([ui.reason.textContent, disabledCount()], ['Das Diktat läuft gerade.', 10], 'Diktat läuft: gesperrt mit Grund');
        eq(ui.button.getAttribute('title').split('\n').pop(), 'Das Diktat läuft gerade.', 'Tooltip');
        click(itemOf('effort', 'low'));
        eq([sent, logs], [[], []], 'nichts gesendet');
        press('Escape');
        voiceBusy = false;
        eq(sw.isRunning(), false, 'ohne Folge');
        click(ui.button);
        eq(disabledCount(), 0, 'frei, sobald das Diktat endet');
        click(itemOf('effort', 'low'));
        eq(sw.isRunning(), true, 'Folge läuft');
        settle();
        eq([sw.isRunning(), logs], [false, [['info', 'Schalter: Effort → low, erfolgreich']]], 'Folge beendet');
        state({ ready: false, notReady: 'working' });
        voiceBusy = true;
        click(ui.button);
        eq(ui.reason.textContent, 'Claude arbeitet.', 'der Grund des Trackers geht vor');
        """);

    // Solange der Sitzungswechsel `/clear` oder den Folge-Prompt tippt, tippt der
    // Schalter nicht; ohne Lauf bleibt er frei.
    [Fact]
    public void Ohne_Lauf_bleibt_der_Schalter_frei() => Check("""
        state();
        click(ui.button);
        eq([ui.reason.hidden, disabledCount()], [true, 0], 'ohne Sitzungswechsel: frei, kein Grund');
        eq(ui.button.getAttribute('title').split('\n').pop(), 'Klicken: Modell oder Effort nur für diese Sitzung umschalten.', 'Tooltip frei');
        click(itemOf('effort', 'low'));
        settle();
        eq(logs, [['info', 'Schalter: Effort → low, erfolgreich']], 'Folge läuft durch');
        """);

    [Fact]
    public void Sitzungswechsel_sperrt_den_Schalter() => Check("""
        state();
        sessionSwitchBusy = true;
        click(ui.button);
        eq([ui.reason.textContent, disabledCount()], ['Der Sitzungswechsel tippt gerade.', 10], 'gesperrt mit Grund');
        eq(ui.button.getAttribute('title').split('\n').pop(), 'Der Sitzungswechsel tippt gerade.', 'Tooltip');
        click(itemOf('effort', 'low'));
        eq([sent, logs, sw.isRunning()], [[], [], false], 'nichts gesendet, keine Folge');
        press('Escape');
        state({ ready: false, notReady: 'working' });
        click(ui.button);
        eq(ui.reason.textContent, 'Claude arbeitet.', 'der Grund des Trackers geht vor');
        press('Escape');
        state();
        voiceBusy = true;
        click(ui.button);
        eq(ui.reason.textContent, 'Der Sitzungswechsel tippt gerade.', 'der Sitzungswechsel geht vor dem Diktat');
        press('Escape');
        voiceBusy = false;
        sessionSwitchBusy = false;
        click(ui.button);
        eq(disabledCount(), 0, 'frei, sobald der Lauf endet');
        """);

    [Fact]
    public void Ende_von_Claude_bricht_ab_und_sperrt_Neustart_gibt_frei() => Check("""
        state();
        click(ui.button);
        click(itemOf('effort', 'low'));
        settle();
        eq(value(ui.button), 'Sonnet 5.5 · low', 'vorläufig');
        click(ui.button);
        click(itemOf('effort', 'max'));
        advance(100);
        const before = sent.length;
        sw.claudeExited();
        advance(1000);
        eq(sent.length, before, 'keine Taste nach dem Ende');
        eq(banners, [['warn', 'Schalter: Claude ist beendet.']], 'Hinweis');
        eq(logs[1], ['info', 'Schalter: Effort → max, abgebrochen'], 'Protokoll');
        click(ui.button);
        eq([ui.reason.textContent, disabledCount()], ['Claude läuft nicht.', 10], 'gesperrt nach dem Ende');
        sw.claudeExited();
        eq([ui.picker.hidden, timers.size], [true, 0], 'Ende schließt die Auswahl');
        sw.restarted();
        eq([value(ui.button), ui.button.dataset.state], ['Sonnet 5.5 · high', 'idle'], 'nach dem Neustart kein vorläufiger Wert');
        claude = fakeClaude();
        click(ui.button);
        eq(disabledCount(), 0, 'wieder frei');
        """);
}
