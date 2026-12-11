// VoiceButtonViewTests.cs – Tests für voice-button-view.js mit Schein-DOM
// Zweck: prüft die DOM-Schicht des Knopfs ohne Fenster gegen ein falsches Claude mit Diktat: Halten (pointerdown bis pointerup,
//        pointercancel, Verlust des Fangs, blur, verborgene Seite), Klick an/Klick aus, Tastatur auf dem Knopf (Enter,
//        Leertaste, Esc), echte Eingabe im Terminal, Diktat aus (Hinweis, Rücktasten erst nach dem Echo), kurzes Halten,
//        verspäteter Takt (höchstens drei Leertasten nachgeholt), Sperre (Schalter, Freigabe, Menü, Eingabezeile), Ende von
//        Claude, Dialog statt Eingabezeile, nicht bereite Tastatur, Menü (Modus → voice-button-mode, „Diktat einschalten“ nur
//        bei leerer Eingabe), Sichtbarkeit, Anzeige mit aria-pressed, Fokus (pointer-focus.js echt angehängt) und das
//        Protokoll (nur „Diktat-Knopf: …“, nie Bildschirmtext). „Diktat einschalten“ prüfen nur diese Tests über
//        die gesendeten Tasten (ENABLE_TEXT_KEYS, danach Enter), nie ein echtes Claude. Das Schein-DOM bildet nur nach, was voice-button-view.js,
//        dom.js und pointer-focus.js benutzen; das echte Verhalten im Fenster belegt der Rauchtest.
//        Bildschirm nach der Erkennung höchstens alle 250 ms, Dialog
//        danach, Ende durch Claude, „leer“ über den Cursor, Fokus nach dem Aufräumen, aufgerundeter Takt, Sperre
//        folgt Claudes Ausgabe (onOutput, gedrosselt).
//        „Diktat einschalten“ zweistufig, Enter erst nach dem Echo, kein Start,
//        solange Claudes Diktat noch zu sehen ist, kein verschachteltes Ende bei synchronem lostpointercapture,
//        „nicht bereit“ nach der Erkennungsphase. Das falsche Claude kennt dafür dropFirst (die ersten
//        Zeichen kommen nicht an) und list (Vorschlagsliste unter der Box, solange die Eingabe mit „/“ beginnt).
// Stand: 2026-12-10
namespace ClaudeCockpit.App.JsTests;

public sealed class VoiceButtonViewTests
{
    private const string FakeDom = """
        // ---- Uhr und Zeitgeber (schedule/cancel des Knopfs) ----
        let clock = 0;
        const timers = new Map();
        let nextTimer = 1;
        const schedule = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + Math.max(0, ms) }); return id; };
        const cancel = id => { timers.delete(id); };
        // Zeit vorrücken; fällige Zeitgeber in Zeitfolge, ein überfälliger läuft zur jetzigen Zeit (nie früher).
        const advance = ms => {
          const end = clock + ms;
          for (let guard = 0; guard < 100000; guard++) {
            let due = null;
            for (const entry of timers) if (entry[1].at <= end && (!due || entry[1].at < due[1].at)) due = entry;
            if (!due) break;
            timers.delete(due[0]);
            clock = Math.max(clock, due[1].at);
            due[1].fn();
          }
          clock = end;
        };
        // Die Seite war blockiert: Die Zeit springt, ohne dass ein Zeitgeber läuft (advance(0) holt die überfälligen nach).
        const stall = ms => { clock += ms; };
        const until = (pred, maxMs) => { for (let i = 0; i < maxMs && !pred(); i++) advance(1); };

        // ---- Schein-DOM ----
        // true = releasePointerCapture löst lostpointercapture synchron aus (Schluss-Review K2; Chromium nach Annahme erst später).
        let syncLostCapture = false;
        const doc = { activeElement: null, documentElement: { clientWidth: 1000 }, listeners: [], visibilityState: 'visible' };
        globalThis.document = { createElement: tag => new FakeElement(tag) };   // icon() baut seine Symbole damit
        const win = { listeners: [] };
        const hiddenUp = node => { for (let n = node; n; n = n.parentNode) if (n.hidden) return true; return false; };
        class FakeElement {
          constructor(tag, className = '') {
            this.tagName = tag.toUpperCase(); this.className = className; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this._hidden = false; this.disabled = false;
            this.style = {}; this.text = ''; this.captured = null;
          }
          get parentElement() { return this.parentNode; }
          get isConnected() { return true; }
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
          getClientRects() { return hiddenUp(this) ? [] : [{}]; }
          setPointerCapture(id) { this.captured = id; }
          releasePointerCapture(id) {
            if (this.captured !== id) return;
            this.captured = null;
            if (syncLostCapture) dispatch(this, 'lostpointercapture', { pointerId: id });
          }
          hasPointerCapture(id) { return this.captured === id; }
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
          getBoundingClientRect() { return { left: 700, right: 760, top: 572, bottom: 594, width: 60, height: 22 }; }
        }
        doc.addEventListener = (type, fn, capture) => doc.listeners.push({ type, fn, capture: capture === true });
        win.addEventListener = (type, fn) => win.listeners.push({ type, fn });
        const event = (target, extra = {}) => Object.assign({
          target, prevented: false, isComposing: false, ctrlKey: false, altKey: false, metaKey: false, shiftKey: false,
          repeat: false, preventDefault() { this.prevented = true; }, stopPropagation() {},
        }, extra);
        // Erfassung am Dokument, dann Ziel und Vorfahren (Bubbling), dann Bubbling am Dokument.
        function dispatch(target, type, extra = {}) {
          const ev = event(target, { type, ...extra });
          for (const l of doc.listeners) if (l.type === type && l.capture) l.fn(ev);
          for (let n = target; n; n = n.parentNode) for (const fn of n.listeners[type] ?? []) fn(ev);
          for (const l of doc.listeners) if (l.type === type && !l.capture) l.fn(ev);
          return ev;
        }
        const fireWin = (type, extra = {}) => { for (const l of win.listeners) if (l.type === type) l.fn({ type, ...extra }); };
        const fireDoc = type => { for (const l of doc.listeners) if (l.type === type) l.fn({ type, target: doc }); };
        // Maus wie im Browser: pointerdown, mousedown (Fokus auf den Knopf, außer pointer-focus.js verhindert ihn); pointerup,
        // Ende des Fangs, mouseup, click (detail 1). Rückgabe von mouseDown: das mousedown.
        function mouseDown(node, extra = {}) {
          dispatch(node, 'pointerdown', { button: 0, pointerId: 1, pointerType: 'mouse', ...extra });
          const md = dispatch(node, 'mousedown', { button: extra.button ?? 0 });
          if (!md.prevented) { let n = node; while (n && n.tagName !== 'BUTTON') n = n.parentNode; if (n) n.focus(); }
          return md;
        }
        function mouseUp(node, extra = {}) {
          dispatch(node, 'pointerup', { button: 0, pointerId: 1, pointerType: 'mouse', ...extra });
          if (node.captured !== null) { node.captured = null; dispatch(node, 'lostpointercapture', { pointerId: 1 }); }
          dispatch(node, 'mouseup', { button: 0 });
          if (!node.disabled) dispatch(node, 'click', { detail: 1, button: 0 });
        }
        const click = node => { mouseDown(node); mouseUp(node); };
        // Leertaste auf einem Knopf: der Browser klickt beim Loslassen, ohne detail.
        const keyClick = node => dispatch(node, 'click', { detail: 0 });
        const press = (key, extra = {}) => dispatch(doc.activeElement, 'keydown', { key, ...extra });

        const body = new FakeElement('body');
        doc.body = body;
        const ui = {};
        ui.terminal = body.appendChild(new FakeElement('textarea', 'xterm-helper-textarea'));
        ui.search = body.appendChild(new FakeElement('input', 'search-input'));
        const bar = body.appendChild(new FakeElement('footer', 'status-bar'));
        ui.button = bar.appendChild(new FakeElement('button', 'status-button status-button--voice'));
        ui.button.setAttribute('aria-pressed', 'false');
        ui.symbol = ui.button.appendChild(new FakeElement('span', 'status-symbol'));
        ui.face = ui.button.appendChild(new FakeElement('span', 'status-value'));
        ui.face.textContent = IDLE_FACE;
        ui.button.appendChild(new FakeElement('span', 'visually-hidden')).textContent = 'Diktat';
        ui.button.hidden = true;
        ui.menuButton = bar.appendChild(new FakeElement('button', 'status-button status-button--voice-menu'));
        ui.menuButton.setAttribute('aria-expanded', 'false');
        ui.menuButton.appendChild(new FakeElement('span', 'status-symbol'));
        ui.menuButton.hidden = true;
        ui.menu = body.appendChild(new FakeElement('div', 'model-picker voice-menu'));
        ui.menu.setAttribute('role', 'menu');
        ui.menu.setAttribute('tabindex', '-1');
        ui.menu.dataset.pointerFocus = 'take';
        ui.menu.hidden = true;
        const group = ui.menu.appendChild(new FakeElement('div', 'model-picker__group'));
        for (const [mode, label] of [['hold', 'Halten zum Sprechen'], ['toggle', 'Klick an, Klick aus']]) {
          const item = group.appendChild(new FakeElement('button', 'model-picker__item'));
          item.setAttribute('role', 'menuitemradio');
          item.setAttribute('aria-checked', 'false');
          item.setAttribute('tabindex', '-1');
          item.dataset.mode = mode;
          item.appendChild(new FakeElement('span', 'voice-menu__check'));
          item.appendChild(new FakeElement('span')).textContent = label;
        }
        ui.enable = ui.menu.appendChild(new FakeElement('button', 'model-picker__item'));
        ui.enable.setAttribute('role', 'menuitem');
        ui.enable.setAttribute('tabindex', '-1');
        ui.enable.dataset.action = 'enable';
        ui.enable.textContent = 'Diktat einschalten (/voice hold)';
        ui.reason = ui.menu.appendChild(new FakeElement('p', 'model-picker__reason'));
        ui.reason.hidden = true;
        doc.activeElement = ui.terminal;

        // ---- Claudes Diktat wie Claude Code 2.1.328 (Messnotiz V1) ----
        // Haltemodus über schnelle Wiederholungen: Die ersten zwei Leertasten einer Folge schreibt Claude als Leerzeichen, ab der
        // dritten zeigt es „keep holding…“ in der Fußzeile, ab der sechsten nimmt es auf („listening…“ über der Box, Pegelbalken
        // an der Schreibmarke) und entfernt die beiden Leerzeichen. Eine Lücke von mehr als GAP ms beendet die Aufnahme (das
        // Loslassen selbst nicht); danach steht `said` in der Eingabe. Esc verwirft. Ohne Diktat (enabled false) ist jede
        // Leertaste ein Leerzeichen. echoMs = so spät erscheinen Änderungen der Eingabe im Puffer; st.dialog = Freigabedialog
        // statt der Box (jede Taste dann ein Verstoß). Cursor wie 2.1.328: an der Schreibmarke (Spalte 2 + Länge der Eingabe).
        // endsAt = ab dieser Zeit beendet Claude die Aufnahme selbst und nimmt danach keine Leertaste mehr als Halten
        // (jede ist ein Leerzeichen; Annahme für Ruling R4-4, nicht gemessen). dropFirst = so viele getippte Zeichen (sendKeys
        // oder Tastatur) kommen nicht an; list = Zeilen einer Vorschlagsliste unter der Box, solange die Eingabe mit „/“ beginnt.
        function voiceClaude({ enabled = true, said = 'hallo welt', echoMs = 0, endsAt = null, dropFirst = 0, list = null } = {}) {
          const GAP = 150;
          let dropped = 0;
          const st = { input: '', phase: 'idle', run: 0, lastDown: -1e9, discarded: 0, submitted: [], violations: [], dialog: false, ended: false };
          const history = [{ at: -1e9, value: '' }];
          const setInput = (at, value) => { st.input = value; history.push({ at, value }); };
          const shownAt = now => { let value = ''; for (const h of history) if (h.at + echoMs <= now) value = h.value; return value; };
          function settle(now) {
            if (endsAt !== null && !st.ended && now >= endsAt) {
              st.ended = true;
              if (st.phase === 'listening') setInput(endsAt, st.input + said);
              st.phase = 'idle';
              st.run = 0;
            }
            if (st.phase !== 'idle' && now - st.lastDown > GAP) {
              if (st.phase === 'listening') setInput(st.lastDown + GAP, st.input + said);
              st.phase = 'idle';
              st.run = 0;
            }
          }
          function down(now) {
            settle(now);
            if (st.dialog) { st.violations.push('Leertaste im Dialog'); return; }
            if (!enabled || st.ended) { setInput(now, st.input + ' '); return; }
            if (now - st.lastDown > GAP) st.run = 0;
            st.lastDown = now;
            st.run++;
            if (st.phase === 'listening') return;
            if (st.run <= 2) { setInput(now, st.input + ' '); return; }
            if (st.run < 6) { st.phase = 'warming'; return; }
            st.phase = 'listening';
            setInput(now, st.input.replace(/ {1,2}$/, ''));
          }
          function press(key, now) {
            settle(now);
            if (st.dialog) { st.violations.push(key + ' im Dialog'); return; }
            if (key === 'Escape') {
              if (st.phase !== 'idle') { st.phase = 'idle'; st.run = 0; st.discarded++; }
              return;
            }
            if (key === 'Backspace') { setInput(now, st.input.slice(0, -1)); return; }
            if (key === 'Enter') { st.submitted.push(st.input); setInput(now, ''); return; }
            if (key.length === 1) {
              if (dropped < dropFirst) { dropped++; return; }
              setInput(now, st.input + key);
            }
          }
          function screenAt(now) {
            settle(now);
            if (st.dialog) return { ...screen(['Gespräch', ...PERMISSION]), cursor: null };
            const shown = shownAt(now);
            const above = st.phase === 'listening' ? sp(60) + 'listening…' : '';
            const footer = st.phase === 'warming' ? '  ⏸ manual mode on · keep holding…' : '  ⏸ manual mode on'; // Zeichen: Claude-Daten
            const line = '❯ ' + shown + (st.phase === 'listening' ? '▁' : '');
            const below = list && shown.startsWith('/') ? list : [];
            return { ...screen(['Gespräch', above, RULE, line, RULE, footer, ...below]), cursor: { x: 2 + Array.from(shown).length, y: 3 } };
          }
          return { st, down, up() {}, press, screen: screenAt };
        }

        // ---- Terminal mit falschem Claude ----
        let claude = voiceClaude();
        let terminalBuilt = true;
        let keyboardReady = true;
        const wire = []; // was bei Claude ankam: 'down', 'up' (holdKey) und die Tasten aus sendKeys
        const inputListeners = new Set();
        const outputListeners = new Set();
        let reads = 0; // Zahl der Bildschirm-Schnappschüsse (Ruling R4-1)
        const term = {
          focus() { doc.activeElement = ui.terminal; },
          holdKey(k, phase) {
            if (!keyboardReady) return false;
            if (k.code !== 'Space') wire.push('fremde Taste ' + k.code);
            wire.push(phase);
            if (phase === 'down') claude.down(clock); else claude.up(clock);
            return true;
          },
          sendKeys(keys) {
            if (!keyboardReady) return false;
            for (const k of keys) { wire.push(k.key); claude.press(k.key, clock); }
            return true;
          },
          screenSnapshot() { reads++; return claude.screen(clock); },
          onUserInput(listener) { inputListeners.add(listener); return () => { inputListeners.delete(listener); }; },
          onOutput(listener) { outputListeners.add(listener); return () => { outputListeners.delete(listener); }; },
        };
        // Claude schreibt etwas ins Terminal (terminal.js: term.onWriteParsed).
        const output = () => { for (const l of [...outputListeners]) l(); };
        // Echte Eingabe im Terminal: erst an Claude, dann gemeldet (terminal.js: onData → sendInput → notifyUserInput).
        const userKey = key => { claude.press(key, clock); for (const l of [...inputListeners]) l('key'); };
        const userTypes = text => { for (const ch of text) userKey(ch); };
        const count = what => wire.filter(w => w === what).length;
        const input = () => { claude.screen(clock); return claude.st.input; };
        const phaseNow = () => { claude.screen(clock); return claude.st.phase; };

        // ---- Knopf ----
        const logs = [], banners = [], messages = [], focusTriggers = [];
        let switchBusy = false;
        let sessionSwitchBusy = false; // der Sitzungswechsel tippt gerade (Plan Unendlich-Sitzung Teil 1, Task 10)
        let focusLost = 0;
        const overlayChanges = [];
        const watch = createOverlayWatch(() => { overlayChanges.push(clock); });
        installPointerFocusGuard(doc, { onFocusLost: () => { focusLost++; term.focus(); } });
        const vb = createVoiceButton(
          { button: ui.button, menuButton: ui.menuButton, menu: ui.menu, reason: ui.reason },
          {
            getTerminal: () => (terminalBuilt ? term : null),
            bridge: { log: (level, text) => logs.push([level, text]), send: (type, fields) => messages.push([type, fields]) },
            showBanner: (level, text) => banners.push([level, text]),
            focusTerminal: t => { focusTriggers.push(t ? t.type : 'ohne'); term.focus(); },
            switchRunning: () => switchBusy,
            sessionSwitchRunning: () => sessionSwitchBusy,
            now: () => clock, schedule, cancel, doc, win, overlays: watch,
          });
        const READY = { model: 'Sonnet 5.5', modelId: 'claude-sonnet-5-5', effort: 'high', permissionMode: 'default', ready: true, notReady: null, hooks: 'ok' };
        const state = (extra = {}) => vb.setSessionState({ type: 'session-state', ...READY, ...extra });
        const face = () => ui.face.textContent;
        const modeItem = m => ui.menu.querySelectorAll('[role="menuitemradio"]').find(i => i.dataset.mode === m);
        const radio = m => modeItem(m).querySelector('.voice-menu__check').textContent;   // der Haken aus ICONS, leer beim anderen Modus
        const mark = () => ui.symbol.childNodes.map(n => n.textContent);
        function focused() {
          const a = doc.activeElement;
          if (a === ui.terminal) return 'terminal';
          if (a === ui.button) return 'knopf';
          if (a === ui.menuButton) return 'pfeil';
          if (a === ui.enable) return 'einschalten';
          if (a === ui.menu) return 'menü';
          if (a === body) return 'body';
          return a && a.dataset && a.dataset.mode ? a.dataset.mode : '?';
        }

        """;

    private static void Check(string body) =>
        JsModule.Load("voice-button-view.js", "voice-button.js", "picker-sequence.js", "overlay-watch.js", "pointer-focus.js", "icons.js")
            .Check(FakeClaude.Script + FakeDom + body);

    [Fact]
    public void Halten_sendet_bis_zum_Loslassen() => Check("""
        state();
        eq([ui.button.hidden, ui.menuButton.hidden], [false, false], 'mit Claude sichtbar');
        mouseDown(ui.button);
        eq([count('down'), count('up'), ui.button.captured], [1, 0, 1], 'erste Leertaste sofort, Zeiger gefangen');
        advance(33);
        eq(count('down'), 2, 'nach 33 ms die erste Wiederholung');
        advance(33 * 30);
        eq(count('down'), 32, 'je 33 ms eine Leertaste');
        eq(phaseNow(), 'listening', 'Claude nimmt auf');
        mouseUp(ui.button);
        eq([count('down'), count('up')], [32, 1], 'Loslassen: genau ein Loslassen');
        eq(wire.filter(w => w !== 'down' && w !== 'up'), [], 'kein Enter, keine andere Taste');
        advance(2000);
        eq([count('down'), timers.size], [32, 0], 'Takt aus');
        eq([input(), claude.st.submitted], ['hallo welt', []], 'Text in Claudes Eingabe, keine Leerzeichen übrig, nichts abgeschickt');
        eq(logs, [['info', 'Diktat-Knopf: Start (Halten)'], ['info', 'Diktat-Knopf: Ende (1,0 s)']], 'Protokoll');
        eq([banners, focused(), vb.isRunning(), inputListeners.size], [[], 'terminal', false, 0], 'kein Hinweis, Fokus im Terminal, abgemeldet');
        """);

    [Fact]
    public void Klick_an_Klick_aus() => Check("""
        vb.applyConfig({ buttonMode: 'toggle' });
        state();
        dispatch(ui.button, 'pointerdown', { button: 0, pointerId: 1 });
        eq(count('down'), 0, 'Klick an: der Druck allein startet nicht');
        dispatch(ui.button, 'pointerup', { button: 0, pointerId: 1 });
        click(ui.button);
        eq([count('down'), ui.button.getAttribute('aria-pressed'), face()], [1, 'true', VOICE_TEXTS.recording], 'erster Klick startet');
        advance(33 * 151);
        eq([count('down'), count('up')], [152, 0], 'das Cockpit hält zwischen den Klicks');
        click(ui.button);
        eq([count('down'), count('up'), ui.button.getAttribute('aria-pressed'), face()], [152, 1, 'false', IDLE_FACE], 'zweiter Klick beendet');
        advance(1000);
        eq([count('down'), input(), claude.st.submitted], [152, 'hallo welt', []], 'Text da, nichts abgeschickt');
        eq(logs, [['info', 'Diktat-Knopf: Start (Klick)'], ['info', 'Diktat-Knopf: Ende (5,0 s)']], 'Protokoll');
        eq([focused(), focusTriggers], ['terminal', []], 'der Fokus bleibt im Terminal');
        """);

    [Fact]
    public void Tastatur_schaltet_wie_Klick() => Check("""
        state();
        ui.button.focus();
        let ev = press('Enter');
        eq([ev.prevented, count('down'), logs[0]], [true, 1, ['info', 'Diktat-Knopf: Start (Klick)']], 'Enter startet wie ein Klick, auch im Modus Halten');
        press('Enter', { repeat: true });
        advance(500);
        eq([count('up'), vb.isRunning()], [0, true], 'eine Wiederholung von Enter ändert nichts');
        ev = press('Enter');
        eq([ev.prevented, count('up'), vb.isRunning()], [true, 1, false], 'Enter beendet');
        eq([focusTriggers, focused()], [['keydown'], 'terminal'], 'Fokus ins Terminal erst nach dem Loslassen (mit dem keydown)');
        advance(200); // Claude beendet seine Aufnahme erst nach der Lücke; bis dahin ist der Knopf gesperrt (Schluss-Review K1)
        ui.button.focus();
        const before = count('down');
        keyClick(ui.button);
        eq([count('down'), vb.isRunning()], [before + 1, true], 'Leertaste (Klick des Browsers ohne detail) startet');
        advance(300);
        keyClick(ui.button);
        eq([count('up'), vb.isRunning(), focused()], [2, false, 'terminal'], 'Leertaste beendet');
        ui.button.focus();
        ev = press('Enter', { ctrlKey: true });
        eq([ev.prevented, vb.isRunning()], [false, false], 'Strg+Enter tut nichts');
        """);

    [Fact]
    public void Halten_endet_bei_pointercancel_und_blur() => Check("""
        state();
        function run(endIt, name) {
          const ups = count('up');
          mouseDown(ui.button);
          advance(400);
          eq(vb.isRunning(), true, name + ': läuft');
          endIt();
          eq([count('up'), vb.isRunning()], [ups + 1, false], name + ': beendet mit einem Loslassen');
          const downs = count('down');
          advance(500);
          eq(count('down'), downs, name + ': keine Leertaste mehr');
          mouseUp(ui.button);
          eq(count('up'), ups + 1, name + ': späteres Loslassen der Maus ändert nichts');
          advance(500);
        }
        run(() => dispatch(ui.button, 'pointercancel', { pointerId: 1 }), 'pointercancel');
        run(() => fireWin('blur'), 'blur');
        run(() => dispatch(ui.button, 'lostpointercapture', { pointerId: 1 }), 'Fang verloren');
        run(() => { doc.visibilityState = 'hidden'; fireDoc('visibilitychange'); }, 'verborgen');
        doc.visibilityState = 'visible';
        run(() => dispatch(ui.search, 'pointerup', { button: 0, pointerId: 1 }), 'Loslassen neben dem Knopf');
        run(() => fireWin('pagehide'), 'Seite geschlossen');
        eq(logs.filter(l => l[1].startsWith('Diktat-Knopf: Ende')).map(l => l[1].replace(/\(\d,\d s/, '(…')), [
          'Diktat-Knopf: Ende (…)', 'Diktat-Knopf: Ende (…, Fenster nicht mehr vorn)', 'Diktat-Knopf: Ende (…)',
          'Diktat-Knopf: Ende (…, Fenster verborgen)', 'Diktat-Knopf: Ende (…)', 'Diktat-Knopf: Ende (…, Seite geschlossen)'], 'Gründe im Protokoll');
        // Klick an: blur beendet nicht, eine verborgene Seite schon (Grenze K4).
        vb.applyConfig({ buttonMode: 'toggle' });
        click(ui.button);
        advance(300);
        fireWin('blur');
        eq(vb.isRunning(), true, 'Klick an: blur beendet nicht');
        doc.visibilityState = 'hidden';
        fireDoc('visibilitychange');
        eq(vb.isRunning(), false, 'Klick an: verborgen beendet');
        """);

    [Fact]
    public void Echte_Eingabe_beendet_Klick_an() => Check("""
        vb.applyConfig({ buttonMode: 'toggle' });
        state();
        click(ui.button);
        advance(500);
        eq(inputListeners.size, 1, 'während der Aufnahme angemeldet');
        const downs = count('down');
        userTypes('a');
        eq([count('down'), count('up'), vb.isRunning(), inputListeners.size], [downs, 1, false, 0], 'Eingabe beendet sofort, abgemeldet');
        advance(2000);
        eq([count('down'), wire.includes('Backspace')], [downs, false], 'danach keine Leertaste, nichts aufgeräumt');
        eq(input().includes('a'), true, 'die Taste kam bei Claude an');
        eq(logs[1], ['info', 'Diktat-Knopf: Ende (0,5 s, Eingabe im Terminal)'], 'Protokoll');
        """);

    [Fact]
    public void Esc_beendet_ohne_Aufräumen() => Check("""
        state();
        // Tastatur: Esc auf dem Knopf verwirft wie in Claude (Esc an Claude, dann Loslassen).
        ui.button.focus();
        press('Enter');
        advance(500);
        eq(phaseNow(), 'listening', 'Claude nimmt auf');
        const ev = press('Escape');
        eq([ev.prevented, wire.slice(-2)], [true, ['Escape', 'up']], 'Esc an Claude, dann Loslassen');
        advance(1000);
        eq([claude.st.discarded, input(), wire.includes('Backspace')], [1, '', false], 'Claude verwirft, kein Aufräumen');
        eq([focusTriggers, focused()], [['keydown'], 'terminal'], 'Fokus nach dem Loslassen ins Terminal');
        eq(logs[1], ['info', 'Diktat-Knopf: Ende (0,5 s, Esc)'], 'Protokoll');
        // Maus: Esc im Terminal ist eine echte Eingabe – sie geht an Claude, der Knopf hört auf.
        vb.applyConfig({ buttonMode: 'toggle' });
        click(ui.button);
        advance(500);
        userKey('Escape');
        eq([count('Escape'), claude.st.discarded, vb.isRunning(), count('up')], [1, 2, false, 2], 'Esc des Nutzers: Claude verwirft, Ende');
        advance(1000);
        eq([wire.includes('Backspace'), input()], [false, ''], 'kein Aufräumen');
        // Esc ohne Aufnahme ändert nichts.
        ui.button.focus();
        eq(press('Escape').prevented, false, 'Esc ohne Aufnahme bleibt beim Dokument');
        """);

    [Fact]
    public void Diktat_aus_Hinweis_und_Rücktasten() => Check("""
        claude = voiceClaude({ enabled: false });
        state();
        userTypes('x');
        mouseDown(ui.button);
        advance(1499);
        eq([vb.isRunning(), count('up'), banners], [true, 0, []], 'vor DETECT_MS läuft die Aufnahme');
        until(() => count('up') === 1, 200);
        const n = count('down');
        eq([n > 40, input()], [true, 'x' + sp(n)], 'Diktat aus: n Leerzeichen bei Claude');
        eq([banners, wire.includes('Backspace'), vb.isRunning()], [[], false, true], 'noch kein Aufräumen, noch „läuft“');
        advance(CLEANUP_DELAY_MS - 1);
        eq(wire.includes('Backspace'), false, 'wartet auf das Echo');
        advance(1);
        eq([count('Backspace'), input(), vb.isRunning()], [n, 'x', false], 'genau die eigenen Leerzeichen entfernt');
        eq(banners, [['warn', VOICE_TEXTS.off]], 'Hinweis');
        eq(logs.map(l => l[1]), ['Diktat-Knopf: Start (Halten)', 'Diktat-Knopf: Diktat aus erkannt',
          `Diktat-Knopf: Ende (1,5 s, ${n} Leerzeichen entfernt)`], 'Protokoll');
        mouseUp(ui.button);
        eq([count('up'), count('down'), count('Backspace')], [1, n, n], 'späteres Loslassen der Maus ändert nichts');
        """);

    [Fact]
    public void Kurzes_Halten_räumt_ohne_Hinweis_auf() => Check("""
        claude = voiceClaude({ enabled: false });
        state();
        mouseDown(ui.button);
        advance(40);
        mouseUp(ui.button);
        eq([count('down'), count('up'), ui.button.dataset.state, vb.isRunning()], [2, 1, 'cleanup', true],
           'Loslassen, dann Aufräumen (gilt noch als laufend: Sperre des Schalters)');
        advance(CLEANUP_DELAY_MS);
        eq([count('Backspace'), input(), banners, vb.isRunning(), ui.button.dataset.state], [2, '', [], false, 'idle'], 'aufgeräumt, kein Hinweis');
        // Eine Eingabe des Nutzers beim Warten auf das Echo: keine Rücktaste (nie Text des Nutzers).
        mouseDown(ui.button);
        advance(40);
        mouseUp(ui.button);
        userTypes('a');
        advance(1000);
        eq([count('Backspace'), input(), vb.isRunning()], [2, '  a', false], 'Eingabe dazwischen: nichts gelöscht');
        """);

    [Fact]
    public void Aufräumen_wartet_auf_das_Echo() => Check("""
        claude = voiceClaude({ enabled: false, echoMs: 150 });
        state();
        mouseDown(ui.button);
        advance(40);
        mouseUp(ui.button);
        advance(CLEANUP_DELAY_MS);
        eq([wire.includes('Backspace'), vb.isRunning()], [false, true], 'Echo noch nicht im Puffer: noch keine Rücktaste');
        advance(CLEANUP_DELAY_MS);
        eq([count('Backspace'), input(), vb.isRunning()], [2, '', false], 'nächster Versuch mit frischem Bildschirm');
        // Kommt das Echo nie passend an, bleibt es nach CLEANUP_TRIES Versuchen bei 0 Rücktasten.
        claude = voiceClaude({ enabled: false, echoMs: 100000 });
        mouseDown(ui.button);
        advance(40);
        mouseUp(ui.button);
        advance(CLEANUP_DELAY_MS * CLEANUP_TRIES);
        eq([count('Backspace'), vb.isRunning(), timers.size], [2, false, 0], 'nach drei Versuchen Schluss, nichts gelöscht');
        """);

    [Fact]
    public void Verspäteter_Takt_holt_höchstens_drei_nach() => Check("""
        state();
        mouseDown(ui.button);
        advance(100);
        const before = count('down');
        eq(before, 4, 'vier Leertasten in 100 ms');
        stall(1000);
        advance(0);
        eq(count('down'), before + MAX_KEYS_PER_TICK, 'nach 1 s Stillstand höchstens drei nachgeholt');
        eq(MAX_KEYS_PER_TICK, 3, 'Obergrenze');
        advance(33);
        eq(count('down'), before + MAX_KEYS_PER_TICK + 1, 'danach wieder eine je Takt: der Rückstand verfällt');
        mouseUp(ui.button);
        """);

    // Solange der Sitzungswechsel `/clear` oder den Folge-Prompt tippt, startet der
    // Knopf nicht (auch „Diktat einschalten“ nicht); ohne Lauf bleibt er frei.
    [Fact]
    public void Ohne_Lauf_bleibt_der_Knopf_frei() => Check("""
        state();
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('aria-disabled'), null, 'ohne Sitzungswechsel frei');
        mouseDown(ui.button);
        eq([count('down'), vb.isRunning()], [1, true], 'startet');
        mouseUp(ui.button);
        """);

    [Fact]
    public void Sitzungswechsel_sperrt_den_Knopf() => Check("""
        state();
        sessionSwitchBusy = true;
        dispatch(ui.button, 'mouseenter');
        eq([ui.button.getAttribute('aria-disabled'), ui.button.getAttribute('title')],
           ['true', 'Diktat gesperrt: Der Sitzungswechsel tippt gerade.'], 'gesperrt mit Grund im Tooltip');
        mouseDown(ui.button);
        mouseUp(ui.button);
        ui.button.focus();
        press('Enter');
        keyClick(ui.button);
        eq([wire, vb.isRunning()], [[], false], 'Maus und Tastatur: nichts gesendet');
        sessionSwitchBusy = false;
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('aria-disabled'), null, 'frei, sobald der Lauf endet');
        """);

    [Fact]
    public void Sperre_mit_laufendem_Schalter() => Check("""
        state();
        switchBusy = true;
        dispatch(ui.button, 'mouseenter');
        eq([ui.button.getAttribute('aria-disabled'), ui.button.getAttribute('title')],
           ['true', 'Diktat gesperrt: Der Schalter für Modell und Effort tippt gerade.'], 'gesperrt mit Grund im Tooltip');
        mouseDown(ui.button);
        mouseUp(ui.button);
        ui.button.focus();
        press('Enter');
        keyClick(ui.button);
        eq([wire, vb.isRunning()], [[], false], 'Maus und Tastatur: nichts gesendet');
        switchBusy = false;
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('aria-disabled'), null, 'frei');
        term.focus();
        state({ ready: false, notReady: 'permission' });
        eq(ui.button.getAttribute('title'), 'Diktat gesperrt: Freigabe offen.', 'Freigabe offen');
        mouseDown(ui.button);
        mouseUp(ui.button);
        eq(wire, [], 'Freigabe offen: nichts');
        state({ hooks: 'off', ready: false });
        eq(ui.button.getAttribute('title'), 'Diktat gesperrt: Ohne Cockpit-Hooks nicht verfügbar.', 'ohne Hooks');
        state();
        claude.st.dialog = true;
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('title'), 'Diktat gesperrt: Claudes Eingabezeile ist nicht zu sehen.', 'Eingabezeile nicht zu sehen');
        claude.st.dialog = false;
        const other = watch.track(() => true, () => ({ left: 0, top: 0, right: 10, bottom: 10 }));
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('title'), 'Diktat gesperrt: Ein Menü oder Dialog ist offen.', 'ein anderes Menü ist offen');
        mouseDown(ui.button);
        mouseUp(ui.button);
        eq(wire, [], 'Menü offen: nichts');
        other();
        userTypes('abc');
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('aria-disabled'), null, 'getippter Text sperrt nicht (Diktat hängt an)');
        // Das eigene Menü zählt nicht: der Druck auf den Knopf schließt es und startet.
        click(ui.menuButton);
        eq(ui.menu.hidden, false, 'Menü offen');
        mouseDown(ui.button);
        eq([ui.menu.hidden, count('down'), vb.isRunning()], [true, 1, true], 'eigenes Menü zu, Aufnahme läuft');
        mouseUp(ui.button);
        eq(focused(), 'terminal', 'Fokus aus dem geschlossenen Menü ins Terminal (pointer-focus.js)');
        """);

    [Fact]
    public void Ende_von_Claude_stoppt_den_Takt() => Check("""
        state();
        mouseDown(ui.button);
        advance(300);
        const downs = count('down');
        vb.claudeExited();
        eq([count('up'), vb.isRunning(), ui.button.hidden, ui.menuButton.hidden], [1, false, true, true], 'Ende von Claude: Loslassen, Takt aus, unsichtbar');
        advance(1000);
        eq([count('down'), banners], [downs, []], 'keine Leertaste mehr, kein Hinweis');
        eq(logs[1], ['info', 'Diktat-Knopf: Ende (0,3 s, Claude beendet)'], 'Protokoll');
        mouseUp(ui.button);
        eq(count('up'), 1, 'späteres Loslassen ändert nichts');
        vb.restarted();
        eq([ui.button.hidden, ui.menuButton.hidden], [false, false], 'Neustart: wieder sichtbar');
        advance(200); // das falsche Claude nimmt bis zur Lücke weiter auf (K1: bis dahin gesperrt)
        // Freigabe mitten in der Aufnahme (session-state nicht bereit): sofort Schluss.
        mouseDown(ui.button);
        advance(300);
        state({ ready: false, notReady: 'permission' });
        eq([count('up'), vb.isRunning()], [2, false], 'nicht bereit: beendet');
        eq(banners, [['warn', 'Diktat beendet – Freigabe offen.']], 'Hinweis mit dem Grund');
        mouseUp(ui.button);
        // Dialog statt der Eingabezeile: nach PROMPT_MISSES Takten ohne Eingabezeile Schluss, keine Taste hinein.
        state();
        advance(1000);
        mouseDown(ui.button);
        advance(300);
        claude.st.dialog = true;
        const before = count('down');
        advance(33 * PROMPT_MISSES);
        eq([count('down'), count('up'), vb.isRunning()], [before, 3, false], 'Dialog: keine Leertaste hinein, beendet');
        eq(claude.st.violations, [], 'keine Taste im Dialog');
        eq(banners[1], ['warn', 'Diktat beendet – Claudes Eingabezeile ist nicht zu sehen.'], 'Hinweis');
        mouseUp(ui.button);
        // Claudes Tastatur nicht bereit (holdKey liefert false): keine Taste, Hinweis.
        claude.st.dialog = false;
        advance(200); // K1: die Aufnahme des falschen Claude endet erst nach der Lücke
        keyboardReady = false;
        mouseDown(ui.button);
        eq([vb.isRunning(), count('up'), banners[2]], [false, 3, ['warn', 'Diktat beendet – Claudes Tastatur ist nicht bereit.']], 'Tastatur nicht bereit');
        mouseUp(ui.button);
        keyboardReady = true;
        // stop() von außen (Wechsel der Hauptsitzung o. Ä.).
        mouseDown(ui.button);
        advance(300);
        vb.stop();
        eq([vb.isRunning(), count('up')], [false, 4], 'stop() beendet mit Loslassen');
        """);

    [Fact]
    public void Modus_im_Menü_wählen_schickt_voice_button_mode() => Check("""
        state();
        eq([radio('hold'), radio('toggle'), modeItem('hold').getAttribute('aria-checked'), modeItem('toggle').getAttribute('aria-checked')],
           [ICONS.check, '', 'true', 'false'], 'Standard: Halten');
        eq(modeItem('hold').querySelector('.voice-menu__check').childNodes.map(n => n.className), ['wb-icon wb-icon--small'], 'der gewählte Modus trägt einen Haken aus ICONS');
        eq(modeItem('toggle').querySelector('.voice-menu__check').childNodes.length, 0, 'der andere einen leeren Haken');
        click(ui.menuButton);
        eq([ui.menu.hidden, ui.menuButton.getAttribute('aria-expanded'), ui.menu.style.right], [false, 'true', '240px'], 'Menü offen, rechtsbündig zum Pfeil');
        eq([focused(), overlayChanges.length], ['hold', 1], 'Fokus auf dem gewählten Modus, beim Register gemeldet');
        press('ArrowDown');
        eq(focused(), 'toggle', '↓');
        press('Enter');
        eq(messages, [['voice-button-mode', { mode: 'toggle' }]], 'Wahl an den Host');
        eq([ui.menu.hidden, ui.menuButton.getAttribute('aria-expanded'), radio('toggle'), radio('hold'), overlayChanges.length],
           [true, 'false', ICONS.check, '', 2], 'Menü zu, Punkt beim neuen Modus');
        eq([focusTriggers, focused()], [['keydown'], 'terminal'], 'mit der Maus geöffnet: Fokus ins Terminal nach dem Loslassen');
        click(ui.button);
        eq(vb.isRunning(), true, 'ein Klick startet jetzt');
        advance(500);
        click(ui.button);
        eq(vb.isRunning(), false, 'ein zweiter beendet');
        vb.applyConfig({ buttonMode: 'hold' });
        eq([radio('hold'), radio('toggle')], [ICONS.check, ''], 'config setzt den Modus');
        vb.applyConfig({ buttonMode: 'toggle' });
        vb.applyConfig({ buttonMode: 'x' });
        eq(radio('hold'), ICONS.check, 'unbekannter Wert → Halten');
        vb.applyConfig(undefined);
        eq(radio('hold'), ICONS.check, 'ohne voice → Halten');
        // Mit der Tastatur geöffnet: Esc und Tab zurück auf den Pfeil.
        ui.menuButton.focus();
        keyClick(ui.menuButton);
        eq([ui.menu.hidden, focused()], [false, 'hold'], 'mit der Tastatur offen');
        press('Escape');
        eq([ui.menu.hidden, focused()], [true, 'pfeil'], 'Esc: zurück auf den Pfeil');
        keyClick(ui.menuButton);
        const tab = press('Tab');
        eq([ui.menu.hidden, focused(), tab.prevented], [true, 'pfeil', false], 'Tab schließt, der Browser führt Tab vom Pfeil aus weiter');
        // Mit der Maus geöffnet: Esc ins Terminal; Klick daneben und Größenänderung schließen.
        term.focus();
        click(ui.menuButton);
        press('Escape');
        eq([ui.menu.hidden, focused(), focusTriggers.slice(-1)], [true, 'terminal', ['keydown']], 'Esc: Terminal');
        click(ui.menuButton);
        dispatch(ui.search, 'mousedown');
        eq(ui.menu.hidden, true, 'Klick daneben schließt');
        click(ui.menuButton);
        fireWin('resize');
        eq([ui.menu.hidden, timers.size, focused()], [true, 0, 'terminal'], 'Größenänderung schließt, kein Auffrischen mehr');
        click(ui.menuButton);
        click(ui.menuButton);
        eq(ui.menu.hidden, true, 'zweiter Klick auf den Pfeil schließt');
        eq(messages.length, 1, 'nur die eine Wahl ging an den Host');
        """);

    [Fact]
    public void Diktat_einschalten_nur_bei_leerer_Eingabe() => Check("""
        claude = voiceClaude({ enabled: false });
        state();
        click(ui.menuButton);
        eq([ui.enable.disabled, ui.reason.hidden], [false, true], 'leere Eingabe: frei');
        userTypes('abc');
        advance(250);
        eq([ui.enable.disabled, ui.reason.hidden, ui.reason.textContent], [true, false, 'Eingabezeile nicht leer.'], 'Text in der Eingabe: gesperrt (alle 250 ms aufgefrischt)');
        click(ui.enable);
        eq(wire, [], 'gesperrt: nichts gesendet');
        for (let i = 0; i < 3; i++) userKey('Backspace');
        advance(250);
        eq([ui.enable.disabled, ui.reason.hidden], [false, true], 'wieder frei');
        // Nur Leerzeichen gelten nicht als leer (Ruling R4-5: Cursor direkt nach der Eingabemarke, sonst gesperrt).
        userTypes('   ');
        advance(250);
        eq([ui.enable.disabled, ui.reason.textContent], [true, 'Eingabezeile nicht leer.'], 'nur Leerzeichen: gesperrt');
        click(ui.enable);
        eq(wire, [], 'nur Leerzeichen: nichts gesendet');
        for (let i = 0; i < 3; i++) userKey('Backspace');
        advance(250);
        eq(ui.enable.disabled, false, 'wieder leer: frei');
        state({ ready: false, notReady: 'working' });
        eq([ui.enable.disabled, ui.reason.textContent], [true, 'Claude arbeitet.'], 'Claude arbeitet: gesperrt');
        state();
        click(ui.enable);
        eq(wire, ['/', 'v', 'o', 'i', 'c', 'e', ' ', 'h', 'o', 'l', 'd'], 'zuerst nur /voice hold, noch kein Enter (Ruling RF-1)');
        eq([vb.isRunning(), ui.button.dataset.state, ui.menu.hidden, focused()], [true, 'enable', true, 'terminal'],
           'läuft (sperrt den Schalter), Menü zu, Fokus ins Terminal');
        advance(ENABLE_TICK_MS);
        eq(count('Enter'), 0, 'eine Lesung mit Echo: noch kein Enter');
        advance(ENABLE_TICK_MS);
        eq([wire.slice(-1), claude.st.submitted, vb.isRunning(), banners], [['Enter'], ['/voice hold'], false, []],
           'zwei gleiche Lesungen: Enter – das einzige Enter, Claude bekam den Befehl');
        eq(logs, [['info', 'Diktat-Knopf: /voice hold getippt'], ['info', 'Diktat-Knopf: /voice hold gesendet']], 'Protokoll');
        // Während einer Aufnahme (mit der Tastatur gestartet) gesperrt.
        ui.button.focus();
        press('Enter');
        click(ui.menuButton);
        eq([ui.enable.disabled, ui.reason.textContent], [true, 'Das Diktat läuft gerade.'], 'Aufnahme läuft: gesperrt');
        press('Escape');
        vb.stop();
        // Mit Enter auf dem Eintrag: Fokus ins Terminal erst nach dem Loslassen (sonst gingen Wiederholungen an Claude).
        advance(1000);
        while (input().length) userKey('Backspace');
        ui.menuButton.focus();
        keyClick(ui.menuButton);
        press('ArrowDown');
        press('ArrowDown');
        eq(focused(), 'einschalten', 'Pfeile bis „Diktat einschalten“');
        const before = focusTriggers.length;
        const ev = press('Enter');
        eq([ev.prevented, focusTriggers.slice(before), count('Enter')], [true, ['keydown'], 1], 'Enter: getippt, Fokus nach dem Loslassen');
        advance(2 * ENABLE_TICK_MS);
        eq([count('Enter'), claude.st.submitted.length], [2, 2], 'nach dem Echo: Enter');
        """);

    [Fact]
    public void Knopf_unsichtbar_ohne_Claude() => Check("""
        terminalBuilt = false;
        vb.applyConfig({ buttonMode: 'hold' });
        eq([ui.button.hidden, ui.menuButton.hidden], [true, true], 'ohne Terminal unsichtbar');
        terminalBuilt = true;
        state();
        eq([ui.button.hidden, ui.menuButton.hidden], [false, false], 'mit Claude sichtbar');
        click(ui.menuButton);
        eq(focused(), 'hold', 'Fokus im Menü');
        vb.claudeExited();
        eq([ui.button.hidden, ui.menuButton.hidden, ui.menu.hidden, focused()], [true, true, true, 'terminal'], 'Ende: unsichtbar, Menü zu, Fokus ins Terminal');
        dispatch(ui.button, 'pointerdown', { button: 0, pointerId: 1 });
        eq(wire, [], 'nach dem Ende nichts');
        vb.restarted();
        eq([ui.button.hidden, ui.menuButton.hidden], [false, false], 'Neustart: sichtbar');
        """);

    [Fact]
    public void Aufnahmeanzeige_und_aria_pressed() => Check("""
        state();
        eq([face(), ui.button.getAttribute('aria-pressed'), ui.button.dataset.state, ui.button.getAttribute('title')],
           [IDLE_FACE, 'false', 'idle', 'Diktat (Claudes /voice): gedrückt halten und sprechen; Loslassen beendet.'], 'bereit');
        eq(mark(), [ICONS.mic], 'bereit: das Mikrofon');
        eq(ui.menuButton.querySelector('.status-symbol').childNodes.map(n => [n.className, n.textContent]), [['wb-icon wb-icon--small', ICONS.chevronDown]], 'Pfeil aus ICONS');
        eq(ui.button.querySelector('.visually-hidden').textContent, 'Diktat', 'Name für Bildschirmleser bleibt');
        eq(ui.menuButton.getAttribute('title'), 'Diktat-Knopf: Modus wählen oder Claudes Diktat einschalten', 'Tooltip des Pfeils');
        mouseDown(ui.button);
        eq([face(), ui.button.getAttribute('aria-pressed'), ui.button.dataset.state, ui.button.getAttribute('title'), vb.isRunning()],
           [VOICE_TEXTS.recording, 'true', 'recording', 'Claude hört zu – Loslassen beendet.', true], 'Aufnahme');
        eq(face(), VOICE_TEXTS.recording, 'Text aus voice-button.js');
        eq([plainWords(VOICE_TEXTS.recording), VOICE_TEXTS.recording === IDLE_FACE, VOICE_TEXTS.recording], ['Aufnahme', false, 'Aufnahme'], 'sichtbares Wort der Aufnahme ohne Zeichen, anders als bereit');
        eq(mark(), [ICONS.record], 'Aufnahme: das Symbol „record“');
        advance(300);
        mouseUp(ui.button);
        eq([face(), ui.button.getAttribute('aria-pressed'), ui.button.dataset.state], [IDLE_FACE, 'false', 'idle'], 'wieder bereit');
        eq(mark(), [ICONS.mic], 'wieder das Mikrofon');
        eq(ui.button.getAttribute('title'), 'Diktat gesperrt: Claudes Diktat läuft noch.', 'solange Claude noch aufnimmt: gesperrt (K1)');
        advance(200);
        vb.applyConfig({ buttonMode: 'toggle' });
        eq(ui.button.getAttribute('title'), 'Diktat (Claudes /voice): klicken und sprechen; noch ein Klick beendet.', 'Tooltip Klick an');
        click(ui.button);
        eq(ui.button.getAttribute('title'), 'Claude hört zu – Klick oder Eingabe beendet, Esc verwirft.', 'Tooltip während Klick an');
        """);

    [Fact]
    public void Mausklick_nimmt_dem_Terminal_den_Fokus_nicht() => Check("""
        state();
        const md = mouseDown(ui.button);
        eq([md.prevented, focused()], [true, 'terminal'], 'Druck auf den Mikrofonknopf: kein Fokuswechsel');
        advance(300);
        mouseUp(ui.button);
        eq(focused(), 'terminal', 'nach dem Loslassen');
        advance(200); // K1: Claude beendet die Aufnahme erst nach der Lücke
        vb.applyConfig({ buttonMode: 'toggle' });
        click(ui.button);
        advance(300);
        click(ui.button);
        eq([focused(), focusLost, focusTriggers], ['terminal', 0, []], 'Klick an, Klick aus: Fokus bleibt im Terminal');
        const arrow = mouseDown(ui.menuButton);
        eq(arrow.prevented, true, 'Druck auf den Pfeil: kein Fokuswechsel (das Menü setzt ihn erst beim Öffnen)');
        """);

    [Fact]
    public void Protokoll_nur_Diktat_Knopf_und_kein_Bildschirmtext() => Check("""
        claude = voiceClaude({ said: 'GEHEIM' });
        state();
        mouseDown(ui.button);
        advance(500);
        mouseUp(ui.button);
        advance(500);
        vb.applyConfig({ buttonMode: 'toggle' });
        click(ui.button);
        advance(300);
        userTypes('q');
        while (input().length) userKey('Backspace');
        click(ui.menuButton);
        click(ui.enable);
        claude = voiceClaude({ enabled: false });
        click(ui.button);
        advance(1700);
        // Interner Fehler mitten in der Aufnahme: nur der Name des Fehlers ins Protokoll, Knopf nie auf „läuft“.
        claude = voiceClaude({ said: 'GEHEIM' });
        click(ui.button);
        advance(100);
        const ups = count('up');
        const snapshot = term.screenSnapshot;
        term.screenSnapshot = () => { throw new TypeError('Bildschirmtext GEHEIM'); };
        advance(33);
        eq([vb.isRunning(), count('up'), ui.button.dataset.state], [false, ups + 1, 'idle'], 'Fehler: beendet mit Loslassen');
        term.screenSnapshot = snapshot;
        eq(banners.slice(-1), [['warn', 'Diktat beendet – interner Fehler; bitte im Terminal prüfen.']], 'Hinweis');
        eq(logs.some(l => l[1] === 'Diktat-Knopf: interner Fehler (TypeError)'), true, 'nur der Name des Fehlers');
        eq(logs.every(([, text]) => text.startsWith('Diktat-Knopf: ')), true, 'nur „Diktat-Knopf: …“');
        eq(logs.some(([, text]) => /GEHEIM|listening|keep holding|❯|manual/.test(text)), false, 'kein Bildschirmtext');
        eq(logs.length >= 8, true, 'alle Wege protokolliert');
        """);


    // Bildschirm je Takt nur in der Erkennungsphase (bis DETECT_MS), danach höchstens alle 250 ms.
    [Fact]
    public void Bildschirm_nach_der_Erkennung_höchstens_alle_250_ms() => Check("""
        vb.applyConfig({ buttonMode: 'toggle' });
        state();
        const before = reads;
        click(ui.button);
        eq(reads - before, 1, 'Start: ein Schnappschuss für Sperre, Startpunkt und ersten Takt');
        advance(DETECT_MS);
        const r1 = reads, d1 = count('down');
        eq(r1 - before >= 40, true, 'in der Erkennungsphase je Takt');
        advance(2500);
        eq(SCREEN_READ_MS, 250, 'Abstand');
        eq([reads - r1 >= 8, reads - r1 <= Math.ceil(2500 / SCREEN_READ_MS) + 1], [true, true], 'danach höchstens alle 250 ms (' + (reads - r1) + ')');
        eq(count('down') - d1, 76, 'die Leertasten kommen weiter je Takt');
        eq([vb.isRunning(), phaseNow()], [true, 'listening'], 'Claude nimmt weiter auf');
        click(ui.button);
        """);

    // Nach der Erkennung zählt PROMPT_MISSES in Lesungen; nach einer Lesung ohne Eingabezeile liest schon der nächste Takt
    // wieder (ohne Leertaste dazwischen). Höchstens die Leertasten eines Leseabstands (250 ms) erreichen einen neuen Dialog.
    [Fact]
    public void Dialog_nach_der_Erkennung_endet_nach_der_nächsten_Lesung() => Check("""
        vb.applyConfig({ buttonMode: 'toggle' });
        state();
        click(ui.button);
        advance(2020); // die letzte Lesung lag bei 2013 ms
        claude.st.dialog = true;
        advance(SCREEN_READ_MS + 2 * REPEAT_MS + 10);
        eq([vb.isRunning(), count('up')], [false, 1], 'beendet mit Loslassen');
        eq(claude.st.violations.length <= Math.ceil(SCREEN_READ_MS / REPEAT_MS), true, 'höchstens ≈ 250 ms Leertasten in den Dialog (' + claude.st.violations.length + ')');
        eq(banners, [['warn', 'Diktat beendet – Claudes Eingabezeile ist nicht zu sehen.']], 'Hinweis');
        const downs = count('down');
        advance(1000);
        eq(count('down'), downs, 'danach keine Leertaste');
        """);

    // Nach der Erkennung zeigt Claude bei zwei Prüfungen hintereinander keinen Diktat-Zustand → aufhören (Loslassen),
    // Hinweis; sonst tippte „Klick an“ nach einem Ende durch Claude endlos Leerzeichen.
    [Fact]
    public void Ende_durch_Claude_beendet_Klick_an() => Check("""
        claude = voiceClaude({ endsAt: 3000 });
        vb.applyConfig({ buttonMode: 'toggle' });
        state();
        click(ui.button);
        advance(2999);
        eq([vb.isRunning(), phaseNow()], [true, 'listening'], 'Claude nimmt auf');
        until(() => count('up') === 1, 2 * SCREEN_READ_MS + 2 * REPEAT_MS + 50);
        eq([vb.isRunning(), count('up'), CLAUDE_QUIET_READS], [false, 1, 2], 'nach zwei Prüfungen ohne Diktat: Loslassen, Ende');
        eq(clock - 3000 <= 2 * (SCREEN_READ_MS + REPEAT_MS), true, 'spätestens zwei Leseabstände nach Claudes Ende (' + (clock - 3000) + ' ms)');
        const stray = input().length - 'hallo welt'.length;
        eq([input().startsWith('hallo welt'), stray <= Math.ceil(2 * (SCREEN_READ_MS + REPEAT_MS) / REPEAT_MS)], [true, true], 'Text da, nur wenige Leerzeichen danach (' + stray + ')');
        eq(banners, [['warn', 'Diktat beendet – Claude nimmt nicht mehr auf.']], 'Hinweis');
        eq(logs[1][1].endsWith(', Claude nimmt nicht mehr auf)'), true, 'Protokoll: ' + logs[1][1]);
        const downs = count('down');
        advance(2000);
        eq(count('down'), downs, 'danach keine Leertaste');
        // Eine einzelne Prüfung ohne Zeichen (etwa ein halb gezeichnetes Bild) beendet nicht.
        claude = voiceClaude();
        click(ui.button);
        advance(2000);
        const realScreen = claude.screen;
        let blank = 1;
        claude.screen = now => blank-- > 0 ? screen(['Gespräch', '', RULE, '❯ ', RULE, '  ⏸ manual mode on']) : realScreen(now); // Zeichen: Claude-Daten
        advance(1000);
        eq(vb.isRunning(), true, 'eine Prüfung ohne Zeichen: läuft weiter');
        click(ui.button);
        """);

    // Endet eine mit Enter/Esc auf dem Knopf beendete Aufnahme erst nach dem Aufräumen, bleibt der Fokus auf dem Knopf
    // (kein später focusTerminal mit dem alten keydown – er bliebe auf dem Reiter „Terminal“ hängen).
    [Fact]
    public void Fokus_bleibt_nach_dem_Aufräumen_auf_dem_Knopf() => Check("""
        claude = voiceClaude({ enabled: false });
        state();
        ui.button.focus();
        press('Enter');
        advance(500);
        press('Enter');
        eq(ui.button.dataset.state, 'cleanup', 'Enter beendet, Aufräumen läuft');
        advance(CLEANUP_DELAY_MS);
        eq([vb.isRunning(), focused(), focusTriggers, input()], [false, 'knopf', [], ''], 'aufgeräumt, Fokus auf dem Knopf');
        press('Enter');
        advance(300);
        press('Escape');
        advance(CLEANUP_DELAY_MS);
        eq([vb.isRunning(), focused(), focusTriggers, input()], [false, 'knopf', [], ''], 'Esc ohne Diktat: aufgeräumt, Fokus auf dem Knopf');
        press('Enter');
        advance(DETECT_MS + 200);
        eq([vb.isRunning(), focused(), focusTriggers, banners], [false, 'knopf', [], [['warn', VOICE_TEXTS.off]]], 'Diktat aus: Fokus auf dem Knopf (dort geht es zum Menü)');
        """);

    // nextDelay rundet auf – ein verspäteter Takt weckt den nächsten nie vor der Fälligkeit (kein leerer Zwischentakt).
    [Fact]
    public void Verspäteter_Takt_ohne_leeren_Zwischentakt() => Check("""
        state();
        mouseDown(ui.button);
        advance(32);
        stall(2.7);
        advance(0); // der Takt von 33 ms läuft 1,7 ms zu spät
        eq(count('down'), 2, 'zweite Leertaste');
        const r0 = reads;
        advance(40);
        eq([reads - r0, count('down')], [1, 3], 'genau ein Takt bis zur nächsten Leertaste');
        mouseUp(ui.button);
        """);

    // Zeichnet Claude seine Eingabezeile ohne Hook, folgt die Sperre der Ausgabe – gedrosselt auf
    // höchstens alle 250 ms, nur solange Claude läuft und keine Aufnahme läuft.
    [Fact]
    public void Sperre_folgt_Claudes_Ausgabe_ohne_Maus() => Check("""
        claude.st.dialog = true;
        state();
        eq([ui.button.getAttribute('aria-disabled'), ui.button.getAttribute('title')],
           ['true', 'Diktat gesperrt: Claudes Eingabezeile ist nicht zu sehen.'], 'vor der Eingabezeile gesperrt');
        claude.st.dialog = false;
        const r0 = reads;
        for (let i = 0; i < 10; i++) { output(); advance(10); }
        eq(ui.button.getAttribute('aria-disabled'), 'true', 'noch nicht nachgeführt (gedrosselt)');
        advance(150);
        eq([ui.button.getAttribute('aria-disabled'), ui.button.getAttribute('title')],
           [null, 'Diktat (Claudes /voice): gedrückt halten und sprechen; Loslassen beendet.'], 'nach Claudes Ausgabe frei, ohne Maus');
        eq(reads - r0, 1, 'zehn Ausgaben: einmal gelesen');
        output();
        advance(250);
        eq(reads - r0, 2, 'nächste Ausgabe: wieder höchstens einmal je 250 ms');
        // Während einer Aufnahme liest nur der Takt.
        mouseDown(ui.button);
        advance(DETECT_MS + 100);
        const r1 = reads;
        output();
        advance(250);
        eq(reads - r1 <= 2, true, 'Ausgabe während der Aufnahme: kein zusätzliches Lesen');
        mouseUp(ui.button);
        // Nach dem Ende von Claude nichts mehr.
        vb.claudeExited();
        const r2 = reads;
        output();
        advance(1000);
        eq([reads, timers.size], [r2, 0], 'Claude beendet: kein Lesen, kein Zeitgeber');
        """);


    // Enter erst, wenn das Echo in Claudes Eingabezeile steht (hier erst nach 300 ms) und zwei Lesungen gleich sind.
    [Fact]
    public void Diktat_einschalten_Enter_erst_nach_dem_Echo() => Check("""
        claude = voiceClaude({ enabled: false, echoMs: 300 });
        state();
        click(ui.menuButton);
        click(ui.enable);
        advance(300);
        eq([count('Enter'), vb.isRunning()], [0, true], 'Echo noch nicht im Puffer: kein Enter');
        advance(2 * ENABLE_TICK_MS);
        eq([count('Enter'), claude.st.submitted, vb.isRunning(), timers.size], [1, ['/voice hold'], false, 0], 'Echo zweimal gleich gelesen: Enter');
        """);

    // Kommt ein Zeichen nicht an, geht nie Enter hinaus (sonst schickte Enter den Rest als Auftrag ab); der Text
    // steht nicht genau so da, also auch keine Rücktaste; Hinweis.
    [Fact]
    public void Diktat_einschalten_ohne_Echo_kein_Enter() => Check("""
        claude = voiceClaude({ enabled: false, dropFirst: 1 });
        state();
        click(ui.menuButton);
        click(ui.enable);
        advance(ENABLE_ECHO_MS - 1);
        eq([count('Enter'), vb.isRunning()], [0, true], 'wartet bis zur Zeitgrenze');
        advance(1);
        eq([count('Enter'), count('Backspace'), claude.st.submitted, input(), vb.isRunning(), timers.size], [0, 0, [], 'voice hold', false, 0],
           'kein Echo: nie Enter, nichts entfernt, nichts abgeschickt');
        eq(banners, [['warn', 'Diktat einschalten abgebrochen – ' + ENABLE_REASONS.echo + ' Nichts abgeschickt; bitte Claudes Eingabezeile prüfen.']], 'Hinweis');
        eq(logs.slice(-1), [['info', 'Diktat-Knopf: /voice hold nicht gesendet (kein Echo)']], 'Protokoll');
        """);

    // Ein Dialog (Freigabe eines Agenten) vor oder nach der Ankunft der Tasten, „nicht bereit“ aus session-state
    // oder eine Eingabe des Nutzers: nie Enter, keine Rücktaste.
    [Fact]
    public void Diktat_einschalten_mit_Dialog_dazwischen_kein_Enter() => Check("""
        claude = voiceClaude({ enabled: false });
        state();
        const prompt = 'Nichts abgeschickt; bitte Claudes Eingabezeile prüfen.';
        // a) Der Dialog öffnet sich zwischen der Prüfung und der Ankunft der Tasten.
        const send = term.sendKeys;
        term.sendKeys = keys => { claude.st.dialog = true; return send(keys); };
        click(ui.menuButton);
        click(ui.enable);
        term.sendKeys = send;
        advance(ENABLE_ECHO_MS + 100);
        eq([count('Enter'), count('Backspace'), claude.st.violations.some(v => v.startsWith('Enter')), vb.isRunning()], [0, 0, false, false],
           'a) kein Enter und keine Rücktaste in den Dialog (nur die getippten Zeichen kamen dort an)');
        eq(banners.slice(-1), [['warn', 'Diktat einschalten abgebrochen – ' + ENABLE_REASONS.foreign + ' ' + prompt]], 'a) Hinweis');
        // b) Der Dialog öffnet sich nach dem Echo, vor dem Enter.
        claude = voiceClaude({ enabled: false });
        click(ui.menuButton);
        click(ui.enable);
        advance(ENABLE_TICK_MS);
        claude.st.dialog = true;
        advance(ENABLE_TICK_MS);
        eq([count('Enter'), count('Backspace'), claude.st.violations, vb.isRunning()], [0, 0, [], false], 'b) nach dem Echo: keine Taste in den Dialog');
        // c) session-state „nicht bereit“ vor dem Enter: sofort Schluss ohne Taste, Hinweis mit dem Grund.
        claude = voiceClaude({ enabled: false });
        click(ui.menuButton);
        click(ui.enable);
        state({ ready: false, notReady: 'permission' });
        eq([vb.isRunning(), banners.slice(-1)], [false, [['warn', 'Diktat einschalten abgebrochen – Freigabe offen. ' + prompt]]], 'c) sofort Schluss');
        advance(ENABLE_ECHO_MS);
        eq([count('Enter'), count('Backspace'), claude.st.submitted, input()], [0, 0, [], '/voice hold'], 'c) kein Enter, keine Rücktaste');
        // d) Eingabe des Nutzers im Terminal: Schluss ohne Taste.
        state();
        claude = voiceClaude({ enabled: false });
        click(ui.menuButton);
        click(ui.enable);
        userKey('x');
        eq([vb.isRunning(), banners.slice(-1)], [false, [['warn', 'Diktat einschalten abgebrochen – Eingabe im Terminal. ' + prompt]]], 'd) Schluss');
        advance(ENABLE_ECHO_MS);
        eq([count('Enter'), count('Backspace'), input()], [0, 0, '/voice holdx'], 'd) keine Taste');
        eq(logs.filter(l => l[1].startsWith('Diktat-Knopf: /voice hold nicht gesendet')).map(l => l[1]), [
          'Diktat-Knopf: /voice hold nicht gesendet (Dialog)', 'Diktat-Knopf: /voice hold nicht gesendet (Dialog)',
          'Diktat-Knopf: /voice hold nicht gesendet (gesperrt)', 'Diktat-Knopf: /voice hold nicht gesendet (Eingabe im Terminal)'], 'Protokoll');
        """);

    // Markiert Claudes Vorschlagsliste einen anderen Befehl (etwa einen eigenen /voice-… des Nutzers), wählte Enter
    // ihn: kein Enter, die eigenen Zeichen mit Rücktasten entfernt. Markiert sie /voice, geht Enter hinaus.
    [Fact]
    public void Diktat_einschalten_Liste_mit_anderem_Befehl_kein_Enter() => Check("""
        claude = voiceClaude({ enabled: false, list: ['  ❯ /voice-memo   eigener Befehl', '    /voice   Diktat'] });
        state();
        click(ui.menuButton);
        click(ui.enable);
        advance(2 * ENABLE_TICK_MS);
        eq([count('Enter'), count('Backspace'), input(), claude.st.submitted, vb.isRunning()], [0, 11, '', [], false],
           'anderer Befehl markiert: kein Enter, die eigenen 11 Zeichen entfernt');
        eq(banners, [['warn', 'Diktat einschalten abgebrochen – ' + ENABLE_REASONS.suggestion + ' Nichts abgeschickt, „/voice hold“ wieder entfernt.']], 'Hinweis');
        eq(logs.slice(-1), [['info', 'Diktat-Knopf: /voice hold nicht gesendet (Vorschlagsliste, 11 Zeichen entfernt)']], 'Protokoll');
        claude = voiceClaude({ enabled: false, list: ['  ❯ /voice   Diktat', '    /voice-memo   eigener Befehl'] });
        click(ui.menuButton);
        click(ui.enable);
        advance(2 * ENABLE_TICK_MS);
        eq([count('Enter'), claude.st.submitted], [1, ['/voice hold']], 'Liste markiert /voice: Enter');
        """);

    // Zeigt Claude sein Diktat noch (Aufnahme bis zur Lücke, danach „Transcribing…“), startet der Knopf nicht –
    // sonst zählte das Bild vom Start als „Diktat an“, bevor Claude eine Taste gesehen hat. Frei nach Claudes Ausgabe.
    [Fact]
    public void Kein_Start_solange_Claudes_Diktat_noch_läuft() => Check("""
        state();
        mouseDown(ui.button);
        advance(500);
        mouseUp(ui.button);
        const downs = count('down');
        eq(phaseNow(), 'listening', 'Claude nimmt noch auf (bis zur Lücke)');
        eq([ui.button.getAttribute('aria-disabled'), ui.button.getAttribute('title')], ['true', 'Diktat gesperrt: Claudes Diktat läuft noch.'], 'gesperrt mit Grund');
        mouseDown(ui.button);
        eq([count('down'), vb.isRunning()], [downs, false], 'erneuter Druck: keine Leertaste');
        mouseUp(ui.button);
        advance(200);
        output();
        advance(250);
        eq(ui.button.getAttribute('aria-disabled'), null, 'nach Claudes Ausgabe wieder frei');
        mouseDown(ui.button);
        eq([count('down'), vb.isRunning()], [downs + 1, true], 'jetzt startet der Knopf');
        mouseUp(ui.button);
        """);

    // Liefert der Browser lostpointercapture synchron in releasePointerCapture, läuft end() nicht verschachtelt –
    // der Hinweis bleibt, genau ein Aufräumen, genau ein Ende im Protokoll.
    [Fact]
    public void Synchrones_lostpointercapture_beendet_nicht_doppelt() => Check("""
        syncLostCapture = true;
        claude = voiceClaude({ enabled: false });
        state();
        mouseDown(ui.button);
        until(() => count('up') === 1, DETECT_MS + 300);
        const n = count('down');
        advance(CLEANUP_DELAY_MS * CLEANUP_TRIES + 50);
        eq([count('Backspace'), input(), vb.isRunning(), timers.size], [n, '', false, 0], 'Diktat aus: genau ein Aufräumen');
        eq(banners, [['warn', VOICE_TEXTS.off]], 'Hinweis „Diktat aus“ bleibt');
        eq(logs.filter(l => l[1].startsWith('Diktat-Knopf: Ende')).map(l => l[1]), [`Diktat-Knopf: Ende (1,5 s, ${n} Leerzeichen entfernt)`], 'ein Ende');
        mouseUp(ui.button);
        // Ende durch Claude (R4-4) im Haltemodus: der Hinweis bleibt.
        claude = voiceClaude({ endsAt: clock + 3000 });
        mouseDown(ui.button);
        until(() => count('up') === 2, 3000 + 2 * SCREEN_READ_MS + 2 * REPEAT_MS + 50);
        eq([vb.isRunning(), banners.slice(-1)], [false, [['warn', 'Diktat beendet – Claude nimmt nicht mehr auf.']]], 'Ende durch Claude: Hinweis bleibt');
        eq(logs.slice(-1)[0][1].endsWith(', Claude nimmt nicht mehr auf)'), true, 'Protokoll: ' + logs.slice(-1)[0][1]);
        mouseUp(ui.button);
        """);

    // „nicht bereit“ beendet auch nach der Erkennungsphase sofort – zwischen zwei Lesungen,
    // ohne den Bildschirm zu lesen und ohne Rücktaste.
    [Fact]
    public void Nicht_bereit_nach_der_Erkennung_beendet_sofort() => Check("""
        vb.applyConfig({ buttonMode: 'toggle' });
        state();
        click(ui.button);
        advance(2020); // nach DETECT_MS; die letzte Lesung lag bei 2013 ms, die nächste käme erst nach SCREEN_READ_MS
        const r0 = reads;
        state({ ready: false, notReady: 'permission' });
        eq([count('up'), vb.isRunning(), reads - r0], [1, false, 0], 'sofort: Loslassen und Ende, ohne Lesung');
        eq(banners, [['warn', 'Diktat beendet – Freigabe offen.']], 'Hinweis mit dem Grund');
        const downs = count('down');
        claude.st.dialog = true;
        advance(500);
        eq([count('down'), count('Backspace'), claude.st.violations], [downs, 0, []], 'danach keine Leertaste und keine Rücktaste');
        """);

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery("?lang=en", "voice-button-view.js", "voice-button.js", "picker-sequence.js", "overlay-watch.js", "pointer-focus.js", "icons.js")
            .Check(FakeClaude.Script + FakeDom + body);

    // Tooltips, Sperre, Hinweise und Gründe englisch; Tasten, Zeiten und Protokoll („Diktat-Knopf: …“)
    // bleiben wie auf Deutsch, Claudes Bildschirmtext wird weiter wortgleich erkannt (die Aufnahme beginnt, das Diktat gilt als an).
    [Fact]
    public void Diktat_englisch() => CheckEn("""
        const german = /[äöüÄÖÜß„“]|\b(Diktat|Claude hört|Halten|Loslassen|gesperrt|Schalter|nicht|Eingabe)\b/;
        state();
        eq(ui.button.getAttribute('title'), 'Dictation (Claude\'s /voice): hold down and speak; releasing ends it.', 'Tooltip Halten');
        eq(ui.menuButton.getAttribute('title'), 'Dictation button: choose the mode or turn on Claude\'s dictation', 'Tooltip des Pfeils');
        vb.applyConfig({ buttonMode: 'toggle' });
        eq(ui.button.getAttribute('title'), 'Dictation (Claude\'s /voice): click and speak; another click ends it.', 'Tooltip Klick an, Klick aus');
        vb.applyConfig({ buttonMode: 'hold' });
        switchBusy = true;
        dispatch(ui.button, 'mouseenter');
        eq(ui.button.getAttribute('title'), 'Dictation unavailable: The model and effort switch is typing.', 'gesperrt mit Grund');
        switchBusy = false;
        dispatch(ui.button, 'mouseenter');
        mouseDown(ui.button);
        eq([face(), ui.button.getAttribute('title'), count('down'), ui.button.dataset.state], ['Recording', 'Claude is listening – release to end.', 1, 'recording'], 'Aufnahme');
        advance(300);
        eq(phaseNow(), 'listening', 'Claudes „listening…“ wird erkannt');
        mouseUp(ui.button);
        advance(300);
        eq([count('down') > 5, vb.isRunning(), claude.st.violations, wire.filter(w => w.startsWith('fremde'))], [true, false, [], []], 'Tasten unverändert');
        eq(logs.map(l => l[1])[0], 'Diktat-Knopf: Start (Halten)', 'Protokoll bleibt deutsch');
        eq(banners, [], 'kein Hinweis');
        // Menü: Haken und Grund im Menü.
        click(ui.menuButton);
        state({ ready: false, notReady: 'permission' });
        eq([ui.reason.hidden, german.test(ui.reason.textContent)], [false, false], 'Grund im Menü englisch: ' + ui.reason.textContent);
        click(ui.menuButton);
        state();
        """);

    [Fact]
    public void Hinweise_englisch_Diktat_aus_und_Einschalten() => CheckEn("""
        claude = voiceClaude({ enabled: false });
        state();
        mouseDown(ui.button);
        until(() => count('up') === 1, 2000);
        advance(CLEANUP_DELAY_MS);
        eq(banners, [['warn', 'Claude\'s dictation is off – choose "Turn on dictation" in the menu or enter /voice hold.']], 'Hinweis Diktat aus');
        mouseUp(ui.button);
        banners.length = 0;
        // Einschalten ohne Echo: Abbruch ohne Enter, Hinweis englisch, Protokoll deutsch.
        claude = voiceClaude({ enabled: false, dropFirst: 1 });
        click(ui.menuButton);
        click(ui.enable);
        eq(ui.button.getAttribute('title'), 'Turning on dictation…', 'Tooltip beim Einschalten');
        advance(ENABLE_ECHO_MS);
        eq([count('Enter'), claude.st.submitted], [0, []], 'kein Enter');
        eq(banners, [['warn', 'Turning on dictation cancelled – The command did not arrive in Claude\'s input line exactly as typed. Nothing sent; check Claude\'s input line.']], 'Hinweis englisch');
        eq(logs.slice(-1), [['info', 'Diktat-Knopf: /voice hold nicht gesendet (kein Echo)']], 'Protokoll deutsch');
        // Ende durch „nicht bereit“: Hinweis englisch.
        banners.length = 0;
        claude = voiceClaude();
        vb.applyConfig({ buttonMode: 'toggle' });
        click(ui.button);
        advance(2020);
        state({ ready: false, notReady: 'permission' });
        eq([banners.length, banners[0][1].startsWith('Dictation ended – '), /[äöüß]|Freigabe/.test(banners[0][1])], [1, true, false], 'Hinweis nicht bereit: ' + banners[0][1]);
        """);
}
