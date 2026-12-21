// SessionSwitchViewTests.cs – Tests für session-switch.js
// Stand: 2026-12-21
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class SessionSwitchViewTests
{
    private const string FakeDom = """
        // ---- Uhr und Zeitgeber (setInterval/clearInterval des Sitzungswechsels) ----
        let clock = 1000000;
        const timers = new Map();
        let nextTimer = 1;
        const fakeSetInterval = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, every: ms, at: clock + ms }); return id; };
        const fakeClearInterval = id => { timers.delete(id); };
        const advance = ms => {
          const end = clock + ms;
          for (;;) {
            let due = null;
            for (const entry of timers) if (entry[1].at <= end && (!due || entry[1].at < due[1].at)) due = entry;
            if (!due) break;
            clock = due[1].at;
            due[1].at += due[1].every;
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
            if (this._hidden && this.contains(doc.activeElement)) doc.activeElement = body;
          }
          appendChild(node) { node.parentNode = this; this.childNodes.push(node); return node; }
          append(...nodes) { for (const n of nodes) this.appendChild(n); }
          replaceChildren(...nodes) { this.childNodes = []; this.text = ''; for (const n of nodes) this.appendChild(n); }
          get textContent() { return this.childNodes.length ? this.childNodes.map(c => c.textContent).join('') : this.text; }
          set textContent(v) { this.childNodes = []; this.text = String(v); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { delete this.attrs[k]; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() { if (!this.disabled && !hiddenUp(this)) doc.activeElement = this; }
          matches(selector) { return selector.startsWith('.') && this.className.split(' ').includes(selector.slice(1)); }
          querySelectorAll(selector) {
            const out = [];
            const walk = n => { for (const c of n.childNodes) { if (c.matches(selector)) out.push(c); walk(c); } };
            walk(this);
            return out;
          }
          querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
          getBoundingClientRect() { return { left: 780, right: 900, top: 572, bottom: 594, width: 120, height: 22 }; }
        }
        globalThis.document = { createElement: tag => new FakeElement(tag), createTextNode: text => { const n = new FakeElement('#text'); n.text = text; return n; } };
        doc.addEventListener = (type, fn, capture) => doc.listeners.push({ type, fn, capture: capture === true });
        win.addEventListener = (type, fn) => win.listeners.push({ type, fn });
        function dispatch(target, type, extra = {}) {
          const ev = Object.assign({ type, target, prevented: false, isComposing: false, ctrlKey: false, altKey: false, metaKey: false,
            shiftKey: false, preventDefault() { this.prevented = true; }, stopPropagation() {} }, extra);
          for (const l of doc.listeners) if (l.type === type && l.capture) l.fn(ev);
          for (let n = target; n; n = n.parentNode) for (const fn of n.listeners[type] ?? []) fn(ev);
          for (const l of doc.listeners) if (l.type === type && !l.capture) l.fn(ev);
          return ev;
        }
        // Klick wie im Browser: mousedown (Fokus auf eine Schaltfläche), dann click (nicht bei gesperrter Schaltfläche).
        function click(node) {
          dispatch(node, 'mousedown');
          if (node.tagName === 'BUTTON' && !node.disabled) node.focus();
          if (!node.disabled) dispatch(node, 'click');
        }
        const press = (key, extra = {}) => dispatch(doc.activeElement, 'keydown', { key, ...extra });
        const find = (root, test) => { for (const c of root.childNodes) { if (test(c)) return c; const f = find(c, test); if (f) return f; } return null; };

        const body = new FakeElement('body');
        const ui = {};
        ui.terminal = body.appendChild(new FakeElement('textarea', 'xterm-helper-textarea'));
        ui.other = body.appendChild(new FakeElement('button', 'other'));
        ui.button = body.appendChild(new FakeElement('button', 'status-button status-button--switch'));
        ui.button.setAttribute('aria-expanded', 'false');
        for (const cls of ['status-symbol', 'status-value', 'status-dot', 'status-dot-text']) ui.button.appendChild(new FakeElement('span', cls));
        ui.dot = ui.button.querySelector('.status-dot');
        ui.dot.hidden = true;
        ui.popup = body.appendChild(new FakeElement('div', 'model-picker session-switch'));
        ui.popup.hidden = true;
        ui.strip = body.appendChild(new FakeElement('div', 'session-switch-strip'));
        ui.strip.hidden = true;
        ui.stripText = ui.strip.appendChild(new FakeElement('span', 'session-switch-strip__text'));
        ui.stripCancel = ui.strip.appendChild(new FakeElement('button', 'button session-switch-strip__cancel'));
        doc.activeElement = ui.terminal;

        const part = name => find(ui.popup, n => n.dataset.part === name);
        const control = name => find(ui.popup, n => n.dataset.action === name);
        const value = () => ui.button.querySelector('.status-value').textContent;

        // ---- Schein-Terminal (Bildschirm wählt der Test) ----
        let screenNow = swScreen('');
        let terminalBuilt = true;
        let typeOk = true, keysOk = true, screenThrows = null;
        const typed = [], keysSent = [];
        const inputListeners = new Set();
        const term = {
          screenSnapshot() { if (screenThrows) throw screenThrows; return screenNow; },
          typeText(text) { if (!typeOk) return false; typed.push(text); return true; },
          sendKeys(keys) { if (!keysOk) return false; keysSent.push(keys.map(k => k.key)); return true; },
          onUserInput(listener) { inputListeners.add(listener); return () => { inputListeners.delete(listener); }; },
        };
        const userInput = () => { for (const l of [...inputListeners]) l('key', { press: true }); };
        // Modifier allein und Loslassen: das Terminal meldet sie mit press: false (IsInputKey)
        const nonInput = () => { for (const l of [...inputListeners]) l('key', { press: false }); };

        // ---- Sitzungswechsel ----
        const sends = [], logs = [], focusTriggers = [];
        let hiddenPage = false, other = false;
        const ss = createSessionSwitch({
          button: ui.button, popup: ui.popup, strip: ui.strip,
          getTerminal: () => (terminalBuilt ? term : null),
          bridge: { send: (type, fields) => sends.push([type, fields]), log: (level, text) => logs.push([level, text]) },
          texts: sessionSwitchTexts, now: () => clock, setInterval: fakeSetInterval, clearInterval: fakeClearInterval,
          otherRunning: () => other, focusTerminal: t => { focusTriggers.push(t && t.key ? t.key : 'ohne'); doc.activeElement = ui.terminal; },
          isHidden: () => hiddenPage, doc, win,
        });
        const msg = (o = {}) => ({
          type: 'session-switch', state: 'off', reasons: [], step: null, runId: null, auto: false, ownRoutine: false, listed: false,
          projectsValid: true, report: 'none', percent: null, count: 0, maxInRow: 3, countdownEndsAt: null, now: [], pause: null,
          prompt: null, loader: null, ...o,
        });
        const runMsg = (run, id, text = null, settleMs = null) => ({ type: 'session-switch-run', run, id, text, settleMs });
        const actions = () => sends.filter(s => s[0] === 'session-switch-action').map(s => s[1]);
        const reports = () => sends.filter(s => s[0] === 'session-switch-report').map(s => s[1]);

        """;

    private static void Check(string body) =>
        JsModule.Load("picker-sequence.js", "session-switch-sequence.js", "icons.js", "session-switch.js", "texts/session-switch.js")
            .Check("const LANG = 'de';\n" + FakeClaude.Script + FakeDom + body);

    private static void CheckEnglish(string body) =>
        JsModule.LoadWithQuery("?lang=en", "picker-sequence.js", "session-switch-sequence.js", "icons.js", "session-switch.js", "texts/session-switch.js")
            .Check("const LANG = 'en';\n" + FakeClaude.Script + FakeDom + body);

    /// <summary>Gleicher Körper in beiden Sprachen; `LANG` steht bereit.</summary>
    private static void CheckBoth(string body)
    {
        Check(body);
        CheckEnglish(body);
    }

    // ---- Texte ----

    [Fact]
    public void Zustandstexte_de_en() => CheckBoth("""
        const T = sessionSwitchTexts;
        const codes = ['agents', 'background', 'crons', 'tasks-unknown', 'claude-working', 'claude-waiting', 'prompt-not-empty', 'user-typing',
          'interval', 'no-mark', 'mark-outdated', 'no-stop', 'quiet', 'minimized', 'page-hidden', 'page-slow', 'hooks-off', 'claude-ended',
          'no-loader', 'folder-invalid', 'no-prompt-line', 'menu-open', 'other-sequence'];
        for (const code of codes) {
          const text = reasonText({ code, count: 2, until: clock + 600000 }, T);
          eq([code, typeof text === 'string' && text.length > 3 && text !== code], [code, true], 'Grund hat Text: ' + code);
        }
        eq(reasonText({ code: 'etwas-neues' }, T), 'etwas-neues', 'unbekannter Code erscheint als Code');
        const states = ['off', 'unavailable', 'waiting-report', 'waiting', 'countdown', 'switching', 'paused'];
        for (const state of states) {
          const text = stateText(msg({ state, reasons: [{ code: 'hooks-off' }], step: 2, countdownEndsAt: clock + 9500, pause: { code: 'cancelled' } }), T, clock);
          eq([state, typeof text === 'string' && text.length > 2], [state, true], 'Zustand hat Text: ' + state);
        }
        for (const code of ['max-in-row', 'loop', 'cancelled', 'input', 'failed-clear-echo', 'failed-no-session-start', 'failed-no-submit', 'failed-keys']) {
          const text = stateText(msg({ state: 'paused', count: 3, percent: 12, pause: { code, step: 5 } }), T, clock);
          eq([code, text.length > 10], [code, true], 'Pause hat Text: ' + code);
        }
        const X = {
          de: {
            waiting: 'Wartet: 2 Agenten laufen, Du tippst gerade', idle: 'Wartet auf einen ruhigen Moment', countdown: 'Wechsel in 10 s',
            switching: 'Wechselt … (Schritt 2 von 5)', loop: 'Pausiert: Neue Sitzung schon bei 12 % – möglicher Kreislauf',
            failed: 'Pausiert: Schritt 5 ohne Ergebnis – bitte im Terminal prüfen', maxInRow: 'Pausiert: 3 Wechsel in Folge ohne deine Eingabe',
            unavailable: 'Nicht verfügbar: Ohne Cockpit-Hooks nicht verfügbar, Claude ist beendet', one: '1 Agent läuft',
          },
          en: {
            waiting: 'Waiting: 2 agents running, You are typing', idle: 'Waiting for a quiet moment', countdown: 'Switching in 10 s',
            switching: 'Switching… (step 2 of 5)', loop: 'Paused: New session already at 12% – possible loop',
            failed: 'Paused: Step 5 had no result – please check the terminal', maxInRow: 'Paused: 3 switches in a row without your input',
            unavailable: 'Unavailable: Not available without Cockpit hooks, Claude has ended', one: '1 agent running',
          },
        }[LANG];
        eq(stateText(msg({ state: 'waiting', reasons: [{ code: 'agents', count: 2 }, { code: 'user-typing' }] }), T, clock), X.waiting, 'Wartet mit Gründen');
        eq(reasonText({ code: 'agents', count: 1 }, T), X.one, 'Einzahl');
        eq(stateText(msg({ state: 'waiting' }), T, clock), X.idle, 'Wartet ohne Grund');
        eq(stateText(msg({ state: 'countdown', countdownEndsAt: clock + 9500 }), T, clock), X.countdown, 'Countdown rundet auf');
        eq(stateText(msg({ state: 'switching', step: 2 }), T, clock), X.switching, 'Schritt');
        eq(stateText(msg({ state: 'paused', percent: 12, pause: { code: 'loop' } }), T, clock), X.loop, 'Kreislauf mit Prozent');
        eq(stateText(msg({ state: 'paused', pause: { code: 'failed-no-submit', step: 5 } }), T, clock), X.failed, 'failed-* mit Schritt');
        eq(stateText(msg({ state: 'paused', count: 3, pause: { code: 'max-in-row' } }), T, clock), X.maxInRow, 'max-in-row mit Zähler');
        eq(stateText(msg({ state: 'unavailable', reasons: [{ code: 'hooks-off' }, { code: 'claude-ended' }] }), T, clock), X.unavailable, 'Nicht verfügbar');
        eq(reasonText({ code: 'interval', until: clock + 60000 }, T).includes(':'), true, 'Mindestabstand nennt eine Uhrzeit');
        eq(Object.keys(T.state).length, 8, 'jeder Zustand und „wartet ohne Grund“');
        """);

    [Fact]
    public void Kurzwort_nur_bei_Automatik() => CheckBoth("""
        const T = sessionSwitchTexts;
        eq(shortText(msg({ state: 'waiting', auto: false }), T, clock), '', 'ohne Automatik kein Kurzwort');
        eq(shortText(null, T, clock), '', 'ohne Zustand kein Kurzwort');
        const word = shortText(msg({ state: 'waiting', auto: true }), T, clock);
        eq(word.length > 0, true, 'mit Automatik ein Kurzwort');
        eq(shortText(msg({ state: 'countdown', auto: true, countdownEndsAt: clock + 3000 }), T, clock), '3 s', 'Countdown als Sekunden');
        ss.applyState(msg({ state: 'waiting', auto: false }));
        eq(value(), '', 'Knopf ohne Automatik: kein Wort');
        ss.applyState(msg({ state: 'waiting', auto: true }));
        eq(value(), word, 'Knopf mit Automatik: Kurzwort');
        eq(ui.button.dataset.state, 'waiting', 'Zustand am Knopf');
        eq(ui.button.getAttribute('title').startsWith(T.title + ': '), true, 'Tooltip nennt Namen und Zustand');
        eq(ui.button.querySelector('.status-symbol').textContent, ICONS.sessionSwitch, 'Symbol aus ICONS');
        """);

    [Fact]
    public void Punkt_bei_Pause_und_nicht_verfügbar() => Check("""
        eq(ui.dot.hidden, true, 'Aus: kein Punkt');
        for (const [state, shown] of [['waiting', false], ['paused', true], ['unavailable', true], ['countdown', false], ['switching', false], ['off', false]]) {
          ss.applyState(msg({ state, auto: true, pause: state === 'paused' ? { code: 'cancelled' } : null, countdownEndsAt: clock + 5000 }));
          eq([state, ui.dot.hidden], [state, !shown], 'Punkt bei ' + state);
        }
        ss.applyState(msg({ state: 'paused', auto: true, pause: { code: 'cancelled' } }));
        eq(ui.button.querySelector('.status-dot-text').textContent, 'Pausiert: Sitzungswechsel abgebrochen', 'Sprechtext zum Punkt');
        ss.applyState(msg({ state: 'switching', auto: true, step: 1 }));
        eq(ui.button.querySelector('.status-symbol').textContent, ICONS.running, 'läuft: Symbol „running“');
        eq(ui.button.dataset.running, 'true', 'läuft: dreht (cockpit.css)');
        ss.applyState(msg({ state: 'waiting', auto: true }));
        eq(ui.button.dataset.running, 'false', 'sonst nicht');
        """);

    // ---- Popup ----

    [Fact]
    public void Popup_meldet_offen_und_zu() => Check("""
        ss.applyState(msg());
        eq([ui.popup.hidden, ui.button.getAttribute('aria-expanded')], [true, 'false'], 'startet zu');
        eq(actions(), [], 'ohne Klick nichts gesendet');
        click(ui.button);
        eq([ui.popup.hidden, ui.button.getAttribute('aria-expanded'), actions()], [false, 'true', [{ action: 'popup', open: true }]], 'Klick öffnet und meldet');
        eq(doc.activeElement === ui.popup || ui.popup.contains(doc.activeElement), true, 'Fokus im Popup');
        click(ui.button);
        eq([ui.popup.hidden, ui.button.getAttribute('aria-expanded'), actions().slice(-1)], [true, 'false', [{ action: 'popup', open: false }]], 'zweiter Klick schließt und meldet');
        click(ui.button);
        dispatch(ui.other, 'mousedown');
        eq([ui.popup.hidden, actions().slice(-1)], [true, [{ action: 'popup', open: false }]], 'Klick außerhalb schließt');
        click(ui.button);
        dispatch(part('info'), 'mousedown');
        eq(ui.popup.hidden, false, 'Klick im Popup lässt es offen');
        """);

    [Fact]
    public void Esc_schließt_und_gibt_dem_Terminal_den_Fokus() => Check("""
        ss.applyState(msg());
        click(ui.button);
        eq(ui.popup.hidden, false, 'offen');
        const ev = press('Escape');
        eq([ui.popup.hidden, ev.prevented, focusTriggers, doc.activeElement === ui.terminal], [true, true, ['Escape'], true], 'Esc: zu, Fokus mit dem keydown ins Terminal');
        eq(actions().slice(-1), [{ action: 'popup', open: false }], 'Schließen gemeldet');
        click(ui.button);
        press('Tab', { shiftKey: true });
        eq([ui.popup.hidden, doc.activeElement === ui.button], [true, true], 'Umschalt+Tab am Anfang schließt, Fokus auf dem Knopf');
        """);

    [Fact]
    public void Jetzt_wechseln_gesperrt_mit_Grund_als_Tooltip() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg({ state: 'waiting', auto: true, now: [{ code: 'user-typing' }, { code: 'agents', count: 2 }] }));
        click(ui.button);
        const now = control('now');
        eq(now.getAttribute('aria-disabled'), 'true', 'gesperrt');
        eq(now.getAttribute('title'), T.reason['user-typing'] + T.separator + T.reason.agents({ count: 2 }), 'Tooltip nennt die Gründe');
        const before = actions().length;
        click(now);
        eq([actions().length, ui.popup.hidden], [before, false], 'gesperrt: kein Befehl, Popup bleibt');
        ss.applyState(msg({ state: 'waiting', auto: true, now: [] }));
        eq([now.getAttribute('aria-disabled'), now.getAttribute('title')], [null, null], 'frei: ohne Sperre und Tooltip');
        click(now);
        eq(actions().slice(before), [{ action: 'now' }, { action: 'popup', open: false }], 'frei: now, Popup zu');
        eq(focusTriggers.length, 1, 'Fokus danach ins Terminal');
        eq(now.textContent, T.button.now, 'Beschriftung aus dem Textmodul');
        """);

    [Fact]
    public void Fortsetzen_nur_bei_Pause() => Check("""
        for (const state of ['off', 'unavailable', 'waiting-report', 'waiting', 'countdown', 'switching']) {
          ss.applyState(msg({ state }));
          click(ui.button);
          eq([state, control('resume').hidden], [state, true], 'Fortsetzen verborgen bei ' + state);
          click(ui.button);
        }
        ss.applyState(msg({ state: 'paused', pause: { code: 'input', step: 3 } }));
        click(ui.button);
        eq(control('resume').hidden, false, 'Fortsetzen bei Pause sichtbar');
        const before = actions().length;
        click(control('resume'));
        eq(actions().slice(before), [{ action: 'resume' }, { action: 'popup', open: false }], 'Fortsetzen sendet resume');
        """);

    [Fact]
    public void Schalter_senden_set_mit_beiden_Werten() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg({ auto: false, ownRoutine: true }));
        click(ui.button);
        eq([control('auto').getAttribute('aria-checked'), control('own').getAttribute('aria-checked')], ['false', 'true'], 'Stellung aus dem Zustand');
        eq([control('auto').getAttribute('role'), control('auto').childNodes[1].textContent, control('own').childNodes[1].textContent], ['switch', T.toggle.auto, T.toggle.own], 'Schalter mit Beschriftung');
        click(control('auto'));
        eq(actions().slice(-1), [{ action: 'set', auto: true, ownRoutine: true }], 'auto an, own bleibt');
        ss.applyState(msg({ auto: true, ownRoutine: true }));
        click(control('own'));
        eq(actions().slice(-1), [{ action: 'set', auto: true, ownRoutine: false }], 'own aus, auto bleibt');
        click(control('auto'));
        eq(actions().slice(-1), [{ action: 'set', auto: false, ownRoutine: true }], 'auto aus, own bleibt');
        eq(ui.popup.hidden, false, 'Popup bleibt offen');
        """);

    [Fact]
    public void Schalter_gesperrt_bei_ungültiger_Liste() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg({ projectsValid: true }));
        click(ui.button);
        eq([control('auto').disabled, control('own').disabled, part('invalid').hidden], [false, false, true], 'gültig: frei, kein Hinweis');
        ss.applyState(msg({ projectsValid: false }));
        eq([control('auto').disabled, control('own').disabled, part('invalid').hidden, part('invalid').textContent], [true, true, false, T.listInvalid], 'ungültig: gesperrt mit Grund');
        const before = actions().length;
        click(control('auto'));
        click(control('own'));
        eq(actions().length, before, 'gesperrt: kein set');
        """);

    [Fact]
    public void Popup_zeigt_Kontext_Bericht_Zähler_und_Lader() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg({ state: 'waiting', report: 'marked', percent: 41, count: 2, maxInRow: 3, ownRoutine: false, loader: 'user' }));
        click(ui.button);
        eq(part('state').textContent, stateText(msg({ state: 'waiting' }), T, clock), 'Zustand');
        eq(part('context').textContent, T.context.known({ percent: 41 }), 'Kontext bekannt');
        eq(part('report').textContent, T.report.marked, 'Bericht');
        eq(part('count').textContent, T.count({ count: 2, max: 3 }), 'Zähler');
        eq(part('loader').hidden, true, 'Lader nur mit eigener Routine');
        ss.applyState(msg({ state: 'waiting', percent: null, report: 'outdated', ownRoutine: true, loader: 'project' }));
        eq(part('context').textContent, T.context.none, 'Kontext unbekannt');
        eq(part('report').textContent, T.report.outdated, 'Bericht veraltet');
        eq([part('loader').hidden, part('loader').textContent], [false, T.loader.found({ source: T.source.project })], 'Lader gefunden');
        ss.applyState(msg({ state: 'waiting', ownRoutine: true, loader: 'none' }));
        eq(part('loader').textContent, T.loader.missing, 'Lader fehlt');
        eq(ui.popup.dataset.state, 'waiting', 'Zustand am Popup');
        """);

    [Fact]
    public void Info_Text_mit_Prompt_und_Max() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg({ prompt: 'Mach bitte weiter', maxInRow: 5 }));
        click(ui.button);
        const text = part('info').textContent;
        eq(text, T.info({ prompt: 'Mach bitte weiter', max: 5 }), 'Info aus dem Textmodul');
        eq([text.includes('Mach bitte weiter'), text.includes('5'), text.includes('/clear')], [true, true, true], 'nennt Prompt, Grenze und /clear');
        ss.applyState(msg({ prompt: null, maxInRow: 3 }));
        eq(part('info').textContent.includes(T.defaultPrompt), true, 'ohne Prompt: der Standard der Sprache');
        eq(T.defaultPrompt, LANG === 'de' ? 'weiter' : 'continue', 'Standard je Sprache');
        """);

    // ---- Übergabe-Routine: Schalter, Hinweise, sichtbare Tipp-Sperre ----

    [Fact]
    public void Schalter_Routine_sendet_set_mit_routine() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg({ routine: false }));
        click(ui.button);
        eq([control('routine').getAttribute('aria-checked'), control('routine').getAttribute('role'), control('routine').childNodes[1].textContent],
          ['false', 'switch', T.toggle.routine], 'Schalter aus, mit Beschriftung');
        click(control('routine'));
        eq(actions().slice(-1), [{ action: 'set', auto: false, ownRoutine: false, routine: true }], 'Routine an');
        ss.applyState(msg({ auto: true, routine: true }));
        eq(control('routine').getAttribute('aria-checked'), 'true', 'Stellung aus dem Zustand');
        click(control('auto'));
        eq(actions().slice(-1), [{ action: 'set', auto: false, ownRoutine: false, routine: true }], 'auto sendet routine mit dem aktuellen Wert');
        click(control('own'));
        eq(actions().slice(-1), [{ action: 'set', auto: true, ownRoutine: true, routine: true }], 'own sendet routine mit dem aktuellen Wert');
        click(control('routine'));
        eq(actions().slice(-1), [{ action: 'set', auto: true, ownRoutine: false, routine: false }], 'Routine aus');
        ss.applyState(msg({ projectsValid: false, routine: true }));
        eq(control('routine').disabled, true, 'bei ungültiger Liste gesperrt');
        """);

    [Fact]
    public void Hinweis_ab_nächstem_Start() => CheckBoth("""
        const T = sessionSwitchTexts;
        const notes = () => ui.popup.querySelectorAll('.session-switch__note').map(n => n.textContent);
        ss.applyState(msg({ routine: true, notes: [] }));
        click(ui.button);
        eq(notes(), [], 'ohne Code kein Hinweis');
        ss.applyState(msg({ routine: true, notes: ['routine-pending'] }));
        eq(notes(), [T.note['routine-pending']], 'Hinweis „ab dem nächsten Start“');
        ss.applyState(msg({ routine: true, notes: [] }));
        eq(notes(), [], 'wieder weg');
        """);

    [Fact]
    public void Hinweise_doppelt_ohne_Prozent_alte_CLI() => CheckBoth("""
        const T = sessionSwitchTexts;
        const notes = () => ui.popup.querySelectorAll('.session-switch__note').map(n => n.textContent);
        click(ui.button);
        for (const code of ['routine-double', 'routine-no-percent', 'cli-old']) {
          ss.applyState(msg({ routine: true, notes: [code] }));
          eq([code, notes()], [code, [T.note[code]]], 'Text je Code');
        }
        ss.applyState(msg({ routine: true, notes: ['routine-pending', 'cli-old'] }));
        eq(notes(), [T.note['routine-pending'], T.note['cli-old']], 'mehrere in der Reihenfolge des Hosts');
        ss.applyState(msg({ routine: true, notes: ['gibt-es-nicht', 'toString', 'cli-old'] }));
        eq(notes(), [T.note['cli-old']], 'unbekannter Code: nichts, kein Fehler');
        ss.applyState(msg({ routine: true, notes: 'kein-array' }));
        eq(notes(), [], 'kein Array: nichts');
        """);

    [Fact]
    public void Ältere_Nachricht_ohne_neue_Felder() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg());
        click(ui.button);
        eq(control('routine').getAttribute('aria-checked'), 'false', 'Routine aus');
        eq(ui.popup.querySelectorAll('.session-switch__note').length, 0, 'keine Hinweise');
        eq(part('routine-info').hidden, true, 'kein Satz zur Statuszeile');
        click(control('auto'));
        eq(actions().slice(-1), [{ action: 'set', auto: true, ownRoutine: false }], 'ohne bekannten Wert kein routine im set');
        eq(Object.keys(T.note).sort(), ['cli-old', 'routine-double', 'routine-no-percent', 'routine-pending'], 'Codes der Hinweise');
        """);

    [Fact]
    public void Satz_zur_Statuszeile_nur_bei_eingeschalteter_Routine() => CheckBoth("""
        const T = sessionSwitchTexts;
        click(ui.button);
        ss.applyState(msg({ routine: true }));
        eq([part('routine-info').hidden, part('routine-info').textContent], [false, T.routineInfo], 'an: sichtbar');
        eq(T.routineInfo.includes('? for shortcuts'), true, 'nennt Claudes Hinweis');
        ss.applyState(msg({ routine: false }));
        eq(part('routine-info').hidden, true, 'aus: verborgen');
        ss.applyState(msg({ routine: true }));
        ss.applyState(msg());
        eq(part('routine-info').hidden, true, 'Feld fehlt: verborgen');
        """);

    [Fact]
    public void Jetzt_wechseln_gesperrt_während_Tippen_mit_sichtbarem_Grund() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg({ state: 'waiting', auto: true, now: [] }));
        userInput();
        advance(5000);
        click(ui.button);
        const now = control('now');
        const line = part('now-reason');
        eq([now.getAttribute('aria-disabled'), line.hidden, line.textContent], ['true', false, T.reason['user-typing']], 'bei 5 s gesperrt, Grund sichtbar');
        eq(now.getAttribute('title'), T.reason['user-typing'], 'auch als Tooltip');
        advance(4999);
        eq(now.getAttribute('aria-disabled'), 'true', 'bei 9999 ms noch gesperrt');
        advance(1);
        eq([now.getAttribute('aria-disabled'), now.getAttribute('title'), line.hidden], [null, null, true], 'bei 10 000 ms frei, Zeile verborgen');
        """);

    [Fact]
    public void Klick_bei_Sperre_sendet_nichts_und_lässt_Popup_offen() => Check("""
        ss.applyState(msg({ state: 'waiting', auto: true, now: [] }));
        userInput();
        click(ui.button);
        const before = actions().length;
        click(control('now'));
        eq([actions().length, ui.popup.hidden], [before, false], 'kein Befehl, Popup bleibt offen');
        advance(10000);
        click(control('now'));
        eq(actions().slice(before), [{ action: 'now' }, { action: 'popup', open: false }], 'danach frei');
        """);

    [Fact]
    public void Sichtbarer_Grund_auch_für_Host_Gründe() => CheckBoth("""
        const T = sessionSwitchTexts;
        ss.applyState(msg({ state: 'waiting', auto: true, now: [{ code: 'no-mark' }] }));
        click(ui.button);
        eq(part('now-reason').hidden, false, 'Zeile sichtbar');
        eq(part('now-reason').textContent, T.reason['no-mark'], 'Text des Host-Grundes, nicht nur title');
        userInput();
        eq(part('now-reason').textContent, T.reason['no-mark'] + T.separator + T.reason['user-typing'], 'plus Tipp-Sperre');
        ss.applyState(msg({ state: 'waiting', auto: true, now: [{ code: 'user-typing' }] }));
        eq(part('now-reason').textContent, T.reason['user-typing'], 'derselbe Grund nur einmal');
        """);

    [Fact]
    public void Takt_nur_bei_offenem_Popup_und_Tippsperre() => Check("""
        ss.applyState(msg({ state: 'waiting', auto: true }));
        userInput();
        eq(timers.size, 0, 'Popup zu: kein Takt');
        click(ui.button);
        eq([timers.size, [...timers.values()].map(t => t.every)], [1, [1000]], 'offen in der Sperre: ein Takt von 1000 ms');
        click(ui.button);
        eq(timers.size, 0, 'Schließen beendet den Takt');
        click(ui.button);
        eq(timers.size, 1, 'erneut offen: wieder einer');
        advance(10000);
        eq(timers.size, 0, 'nach Ende der Sperre beendet');
        eq([ui.popup.hidden, timers.size], [false, 0], 'offen ohne Sperre: kein Takt');
        userInput();
        eq(timers.size, 1, 'Eingabe bei offenem Popup startet den Takt');
        eq(part('now-reason').hidden, false, 'und zeigt den Grund');
        """);

    // ---- Ankündigung ----

    [Fact]
    public void Ankündigung_zählt_herunter_und_Abbrechen_sendet_cancel() => CheckBoth("""
        const T = sessionSwitchTexts;
        eq(ui.strip.hidden, true, 'ohne Ankündigung zu');
        ss.applyState(msg({ state: 'countdown', auto: true, countdownEndsAt: clock + 3000 }));
        eq([ui.strip.hidden, ui.stripText.textContent], [false, T.strip.countdown({ seconds: 3 })], '3 Sekunden');
        advance(1000);
        eq(ui.stripText.textContent, T.strip.countdown({ seconds: 2 }), '2 Sekunden');
        eq(value(), '2 s', 'Kurzwort am Knopf zählt mit');
        advance(2500);
        eq(ui.stripText.textContent, T.strip.countdown({ seconds: 0 }), 'nie negativ');
        eq(ui.stripCancel.listeners.click.length, 1, 'Abbrechen hat einen Empfänger');
        dispatch(ui.stripCancel, 'click');
        eq(actions(), [{ action: 'cancel' }], 'Abbrechen sendet cancel');
        ss.applyState(msg({ state: 'paused', auto: true, pause: { code: 'cancelled' } }));
        eq([ui.strip.hidden, timers.size], [true, 0], 'danach zu, Zeitgeber aus');
        """);

    [Fact]
    public void Eingabe_im_Terminal_während_Ankündigung_sendet_cancel() => Check("""
        ss.applyState(msg({ state: 'countdown', auto: true, countdownEndsAt: clock + 9000 }));
        eq(inputListeners.size, 1, 'hört auf die Eingabe des Nutzers');
        userInput();
        userInput();
        eq(actions(), [{ action: 'cancel' }], 'genau ein cancel je Ankündigung');
        ss.applyState(msg({ state: 'paused', auto: true, pause: { code: 'cancelled' } }));
        userInput();
        eq(actions().length, 1, 'ohne Ankündigung nichts');
        ss.applyState(msg({ state: 'countdown', auto: true, countdownEndsAt: clock + 9000 }));
        userInput();
        eq(actions().length, 2, 'die nächste Ankündigung kann wieder abbrechen');
        """);

    [Fact]
    public void Modifier_und_Loslassen_in_der_Ankündigung_senden_kein_cancel() => Check("""
        ss.applyState(msg({ state: 'countdown', auto: true, countdownEndsAt: clock + 9000 }));
        nonInput(); // Alt, Strg oder Umschalt allein (keydown)
        nonInput(); // Loslassen von „x“ (keyup)
        eq(actions(), [], 'kein cancel');
        userInput(); // Drücken von „x“
        eq(actions(), [{ action: 'cancel' }], 'das Drücken bricht ab');
        """);

    [Fact]
    public void Loslassen_in_W2_meldet_kein_input_und_ein_Modifier_setzt_lastInputAt_nicht() => Check("""
        ss.applyState(msg({ state: 'switching', auto: true, step: 2, runId: 2 }));
        nonInput();
        eq(reports(), [], 'Loslassen meldet kein input');
        ss.applyState(msg({ state: 'waiting', auto: true }));
        nonInput();
        screenNow = swScreen('');
        ss.applyRun(runMsg('clear', 7));
        advance(400);
        eq([typed.length, reports().some(r => r.result === 'user-typing')], [1, false], 'ein Modifier allein sperrt nicht mit user-typing');
        ss.applyRun(null);
        userInput();
        ss.applyRun(runMsg('clear', 8));
        advance(400);
        eq(reports().some(r => r.id === 8 && r.result === 'user-typing'), true, 'Gegenprobe: ein gedrücktes „x“ sperrt');
        """);

    // ---- Läufe ----

    [Fact]
    public void Lauf_führt_Aktionen_aus_und_meldet() => Check("""
        // Vorprüfung: zwei freie Takte → ok, keine Taste.
        ss.applyRun(runMsg('precheck', 1));
        eq([ss.isRunning(), timers.size], [false, 1], 'Vorprüfung läuft im Takt, sperrt aber nichts');
        advance(100);
        eq([reports(), timers.size, typed, keysSent], [[{ id: 1, result: 'ok' }], 0, [], []], 'Vorprüfung ok, Takt aus');
        // W1: /clear tippen, Enter nur nach Echo, dann sent.
        ss.applyRun(runMsg('clear', 2));
        advance(100);
        eq([typed, keysSent], [['/clear'], []], '/clear getippt, noch kein Enter');
        screenNow = swScreen('/clear', { list: [SW_LIST_CLEAR] });
        advance(100);
        eq(keysSent, [['Enter']], 'Enter nach Echo');
        advance(50);
        eq([reports().slice(-1), ss.isRunning(), timers.size], [[{ id: 2, result: 'sent' }], false, 0], 'sent gemeldet, Lauf beendet');
        eq(logs.slice(-1), [['info', 'Sitzungswechsel: Lauf clear → sent']], 'Protokoll nur Art und Code');
        advance(500);
        eq([typed.length, keysSent.length, reports().length], [1, 1, 2], 'nach dem Bericht keine Taste mehr');
        // W3/W4: Folge-Prompt nach settleMs, Enter nach Echo.
        screenNow = swScreen('');
        ss.applyRun(runMsg('prompt', 3, 'weiter', 1000));
        advance(900);
        eq(typed.length, 1, 'vor settleMs nichts getippt');
        advance(200);
        eq(typed.slice(-1), ['weiter'], 'Folge-Prompt getippt');
        screenNow = swScreen('weiter');
        advance(150);
        eq(keysSent.slice(-1), [['Enter']], 'Enter nach Echo');
        advance(100);
        eq([reports().slice(-1), ss.isRunning()], [[{ id: 3, result: 'sent' }], false], 'prompt gemeldet');
        // typeText liefert false → failed-keys, keine weitere Taste.
        screenNow = swScreen('');
        typeOk = false;
        const typedBefore = typed.length;
        ss.applyRun(runMsg('clear', 4));
        advance(300);
        eq([reports().slice(-1), typed.length - typedBefore, ss.isRunning(), timers.size], [[{ id: 4, result: 'failed-keys' }], 0, false, 0], 'typeText false → failed-keys');
        typeOk = true;
        // sendKeys liefert false → failed-keys.
        ss.applyRun(runMsg('clear', 5));
        advance(100);
        screenNow = swScreen('/clear', { list: [SW_LIST_CLEAR] });
        keysOk = false;
        advance(200);
        eq([reports().slice(-1), keysSent.length], [[{ id: 5, result: 'failed-keys' }], 2], 'sendKeys false → failed-keys');
        keysOk = true;
        // Eingabe des Nutzers nach dem ersten Zeichen: die Folge meldet input.
        screenNow = swScreen('');
        ss.applyRun(runMsg('clear', 6));
        advance(100);
        screenNow = swScreen('/clear', { list: [SW_LIST_CLEAR] });
        userInput();
        advance(100);
        eq(reports().slice(-1), [{ id: 6, result: 'input' }], 'Eingabe im Lauf → input (von der Folge)');
        eq(reports().filter(r => r.id === 6).length, 1, 'genau eine Meldung');
        """);

    [Fact]
    public void Lauf_ohne_Terminal_und_mit_Ausnahme_endet_ohne_Taste() => Check("""
        screenThrows = new TypeError('Inhalt der Zeile darf nie ins Protokoll');
        ss.applyRun(runMsg('clear', 1));
        advance(100);
        eq(reports(), [{ id: 1, result: 'failed-internal' }], 'Ausnahme → failed-internal');
        eq(logs.filter(l => l[0] === 'warn'), [['warn', 'Sitzungswechsel: TypeError']], 'ins Protokoll nur der Typname');
        eq(JSON.stringify(logs).includes('Inhalt'), false, 'kein Text der Ausnahme');
        eq([typed, keysSent, timers.size], [[], [], 0], 'keine Taste, Takt aus');
        screenThrows = null;
        terminalBuilt = false;
        ss.applyRun(runMsg('prompt', 2, 'weiter', 0));
        advance(100);
        eq(reports().slice(-1), [{ id: 2, result: 'failed-internal' }], 'ohne Terminal → failed-internal');
        """);

    [Fact]
    public void Stop_und_neuer_Lauf_ersetzen_ohne_Taste_und_ohne_Meldung() => Check("""
        ss.applyRun(runMsg('clear', 1));
        advance(100);
        eq(typed, ['/clear'], 'getippt');
        ss.applyRun(runMsg('stop', 2));
        eq([ss.isRunning(), timers.size], [false, 0], 'stop beendet den Lauf');
        screenNow = swScreen('/clear', { list: [SW_LIST_CLEAR] });
        advance(500);
        eq([keysSent, reports()], [[], []], 'nach stop weder Taste noch Meldung');
        screenNow = swScreen('');
        ss.applyRun(runMsg('clear', 3));
        ss.applyRun(runMsg('precheck', 4));
        eq(timers.size, 1, 'ein neuer Lauf ersetzt den aktiven');
        advance(100);
        eq(reports(), [{ id: 4, result: 'ok' }], 'nur der neue Lauf meldet');
        ss.applyRun(null);
        ss.applyRun(runMsg('gibt-es-nicht', 5));
        eq([timers.size, reports().length], [0, 1], 'unbekannte Art und fehlender Befehl starten nichts');
        """);

    [Fact]
    public void Eingabe_in_W2_meldet_input() => Check("""
        ss.applyState(msg({ state: 'switching', auto: true, step: 2, runId: 2 }));
        eq(inputListeners.size, 1, 'hört auf die Eingabe des Nutzers');
        userInput();
        eq(reports(), [{ id: 2, result: 'input' }], 'genau eine Meldung mit der Kennung aus dem Zustand');
        userInput();
        userInput();
        eq(reports().length, 1, 'weitere Eingaben melden nichts mehr');
        eq(actions(), [], 'kein cancel (nur in der Ankündigung)');
        ss.applyState(msg({ state: 'switching', auto: true, step: 5, runId: 3 }));
        userInput();
        eq(reports().slice(-1), [{ id: 3, result: 'input' }], 'W5: eine Meldung je Kennung (P28)');
        ss.applyState(msg({ state: 'switching', auto: true, step: 2, runId: null }));
        userInput();
        eq(reports().length, 2, 'ohne Kennung nichts');
        ss.applyState(msg({ state: 'waiting', auto: true, runId: 4 }));
        userInput();
        eq(reports().length, 2, 'nur in switching');
        """);

    [Fact]
    public void Precheck_bei_verborgener_Seite_sofort() => Check("""
        hiddenPage = true;
        ss.applyRun(runMsg('precheck', 9));
        eq([reports(), timers.size, ss.isRunning()], [[{ id: 9, result: 'page-hidden' }], 0, false], 'precheck: page-hidden sofort, kein Takt');
        ss.applyRun(runMsg('clear', 10));
        eq([reports().slice(-1), timers.size, typed, keysSent], [[{ id: 10, result: 'page-hidden' }], 0, [], []], 'clear ebenso, ohne Taste');
        ss.applyRun(runMsg('prompt', 11, 'weiter', 0));
        eq([reports().length, timers.size, ss.isRunning()], [2, 1, true], 'prompt wartet im Takt (die Folge tippt nie bei verborgener Seite)');
        advance(1000);
        eq([typed, keysSent, reports().length], [[], [], 2], 'verborgen: nichts getippt, nichts gemeldet');
        hiddenPage = false;
        advance(300);
        eq(typed, ['weiter'], 'sichtbar: jetzt getippt');
        """);

    [Fact]
    public void Gegenseitige_Sperre_von_Start_bis_Meldung() => Check("""
        eq(ss.isRunning(), false, 'ohne Lauf frei');
        ss.applyRun(runMsg('precheck', 1));
        eq(ss.isRunning(), false, 'Vorprüfung sperrt nicht (sie tippt nicht)');
        advance(100);
        // clear: gesperrt vom Start bis zur Meldung, auch zwischen dem Tippen und Enter.
        ss.applyRun(runMsg('clear', 2));
        eq(ss.isRunning(), true, 'clear: gesperrt ab Start');
        advance(100);
        eq([typed, ss.isRunning()], [['/clear'], true], 'clear: nach dem Tippen, vor Enter gesperrt');
        screenNow = swScreen('/clear', { list: [SW_LIST_CLEAR] });
        advance(100);
        eq([keysSent, ss.isRunning()], [[['Enter']], true], 'clear: nach Enter, vor der Meldung gesperrt');
        advance(50);
        eq([reports().slice(-1), ss.isRunning()], [[{ id: 2, result: 'sent' }], false], 'clear: mit der Meldung frei');
        // prompt: ebenso, auch in W3 (Warten auf die Zeile).
        screenNow = swScreen('');
        ss.applyRun(runMsg('prompt', 3, 'weiter', 1000));
        advance(300);
        eq([typed.length, ss.isRunning()], [1, true], 'prompt: in W3 gesperrt');
        advance(800);
        eq([typed.slice(-1), ss.isRunning()], [['weiter'], true], 'prompt: nach dem Tippen gesperrt');
        ss.applyRun(runMsg('stop', 4));
        eq(ss.isRunning(), false, 'stop gibt frei');
        // Schalter oder Diktat tippen: die Folge tippt dann nicht (otherRunning).
        other = true;
        screenNow = swScreen('');
        ss.applyRun(runMsg('precheck', 5));
        advance(100);
        eq(reports().slice(-1), [{ id: 5, result: 'other-sequence' }], 'Vorprüfung meldet other-sequence');
        ss.applyRun(runMsg('prompt', 6, 'weiter', 0));
        advance(2000);
        eq(typed.length, 2, 'prompt tippt nicht, solange Schalter oder Diktat tippen');
        """);

    [Fact]
    public void Schrittanzeige_folgt_der_Phase_des_Laufs() => Check("""
        ss.applyState(msg({ state: 'switching', auto: true, step: 1, runId: 4 }));
        click(ui.button);
        eq(part('state').textContent, 'Wechselt … (Schritt 1 von 5)', 'Schritt des Hosts');
        ss.applyRun(runMsg('prompt', 4, 'weiter', 0));
        eq(part('state').textContent, 'Wechselt … (Schritt 3 von 5)', 'W3 (P23): die Phase des Laufs');
        advance(150);
        eq(part('state').textContent, 'Wechselt … (Schritt 4 von 5)', 'W4 nach dem Tippen');
        """);

    // ---- Quelltext ----

    [Fact]
    public void typeText_nur_im_Sitzungswechsel()
    {
        var hits = new List<string>();
        foreach (var file in Directory.GetFiles(JsModule.Root, "*.js", SearchOption.AllDirectories))
        {
            var code = Regex.Replace(File.ReadAllText(file), @"/\*[\s\S]*?\*/|//[^\r\n]*", "");
            if (code.Contains("typeText(", StringComparison.Ordinal)) hits.Add(Path.GetFileName(file));
        }
        Assert.Equal(["session-switch.js", "terminal.js"], hits.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Der_Sitzungswechsel_tippt_nur_über_typeText_und_sendKeys_der_Folge()
    {
        var code = Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, "session-switch.js")), @"/\*[\s\S]*?\*/|//[^\r\n]*", "");
        Assert.DoesNotContain("innerHTML", code, StringComparison.Ordinal);
        Assert.DoesNotContain("holdKey", code, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(code, @"\.typeText\("));
        Assert.Single(Regex.Matches(code, @"\.sendKeys\("));
    }
}
