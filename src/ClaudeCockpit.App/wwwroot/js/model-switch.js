// model-switch.js – Schalter für Modell und Effort in der Statusleiste
// Zweck: zeigt „Modell · Effort“ der Sitzung und den Hook-Zustand (Texte aus status-bar.js) und öffnet auf Klick die
//        Auswahl #model-picker (Effort low…max, Modelle Standard/Opus/Sonnet/Haiku/Fable, nur für diese Sitzung). Eine
//        Wahl tippt die Folge aus picker-sequence.js über die Terminal-API in Claudes Eingabe (/effort bzw. /model,
//        Pfeile, s) und liest nach jedem Takt Claudes Bildschirm. Erfolg: Der Wert aus Claudes Ergebniszeile steht
//        vorläufig in der Statusleiste, bis session-state ihn meldet (settlePending). Sonst ein Hinweis „warn“.
// Stand: 2026-12-10

import {
  MODEL_FAMILIES, SWITCH_TICK_MS, matchesFamily, readPrompt, settlePending, startSwitch, stepSwitch, stopIfNotReady,
  switchLock, switchLogText, takeOverSwitch,
} from './picker-sequence.js';
import { describeHooks, describeSessionState } from './status-bar.js';
import { dropAttr, moveFocus, setAttr, setData, setHidden, setText } from './dom.js';
import { setIcon } from './icons.js';
import { modelTexts } from './texts/model.js';

const LOCK_REFRESH_MS = 250;
const NO_PROMPT = Object.freeze({ found: false, typed: '' });
// Sperre ohne Blick auf den Bildschirm: Die Eingabezeile prüft switchLock zuletzt.
const ANY_PROMPT = Object.freeze({ found: true, typed: '' });

/**
 * @param {{ button: HTMLButtonElement, hooks: HTMLElement, picker: HTMLElement, reason: HTMLElement }} elements
 *        button/hooks mit den Kindern .status-symbol und .status-value; picker mit den Einträgen
 *        [role="menuitemradio"] (data-kind effort|model, data-value)
 * @param {{ getTerminal: () => object | null, bridge: { log: (level: string, text: string) => void },
 *           showBanner: (level: string, text: string) => void, focusTerminal: (trigger?: Event) => void, now: () => number,
 *           schedule: (fn: () => void, ms: number) => unknown, cancel: (id: unknown) => void,
 *           doc?: Document, win?: Window, overlays?: { track: Function, changed: Function } | null,
 *           otherRunning?: () => boolean, sessionSwitchRunning?: () => boolean }} deps
 */
export function createModelSwitch(elements, deps) {
  const { button, hooks, picker, reason } = elements;
  const { getTerminal, bridge, showBanner, focusTerminal, now, schedule, cancel } = deps;
  const doc = deps.doc ?? document;
  const win = deps.win ?? window;
  // Diktat-Knopf hält gerade die Leertaste: dann tippt der Schalter nicht.
  const otherRunning = () => typeof deps.otherRunning === 'function' && deps.otherRunning() === true;
  // Der Sitzungswechsel tippt gerade `/clear` oder den Folge-Prompt: dann tippt der Schalter nicht.
  const sessionSwitchRunning = () => typeof deps.sessionSwitchRunning === 'function' && deps.sessionSwitchRunning() === true;
  const items = Array.from(picker.querySelectorAll('[role="menuitemradio"]'));
  const keyOf = item => `${item.dataset.kind}:${item.dataset.value}`;

  let sessionState = null;
  let pending = null;
  let claudeRunning = true;
  let run = null;
  let tickTimer = null;
  let refreshTimer = null;
  let stopListening = null;

  // ---------- Sperre und Anzeige ----------

  function currentLock() {
    const base = { sessionState, claudeRunning, running: run !== null };
    const early = switchLock({ ...base, prompt: ANY_PROMPT });
    if (early !== null) return early;
    if (sessionSwitchRunning()) return modelTexts.lock.sessionSwitchRunning;
    if (otherRunning()) return modelTexts.lock.otherRunning;
    return switchLock({ ...base, prompt: visiblePrompt() });
  }

  /** Claudes Eingabezeile; ohne Terminal oder wenn der Bildschirm nicht lesbar ist, gilt sie als nicht zu sehen. */
  function visiblePrompt() {
    const terminal = getTerminal();
    if (!terminal) return NO_PROMPT;
    try {
      return readPrompt(terminal.screenSnapshot());
    } catch {
      return NO_PROMPT;
    }
  }

  /** Haken beim Wert, den die Statusleiste zeigt (describeSessionState: vorläufig vor gemeldet); „Standard“ nie. */
  function isChecked(item, shown) {
    const { kind, value } = item.dataset;
    if (kind === 'effort') return value === shown.effort;
    return value !== 'default' && matchesFamily(shown.model, value);
  }

  function runLabel(current) {
    if (current.kind === 'model') {
      const family = MODEL_FAMILIES.find(f => f.id === current.target);
      return modelTexts.run.model({ name: family ? family.label : current.target });
    }
    return modelTexts.run.effort({ level: current.target });
  }

  function renderButton(lock = currentLock()) {
    const view = describeSessionState(sessionState, pending);
    const symbol = button.querySelector('.status-symbol');
    const value = button.querySelector('.status-value');
    if (run) {
      setIcon(symbol, 'running', { spin: true });
      setText(value, runLabel(run));
      setData(button, 'state', 'running');
      setAttr(button, 'aria-busy', 'true');
    } else {
      setIcon(symbol, null);
      setText(value, view.text);
      setData(button, 'state', view.pending ? 'pending' : 'idle');
      dropAttr(button, 'aria-busy');
    }
    setAttr(button, 'title', `${view.title}\n${lock ?? modelTexts.menu.freeHint}`);
  }

  function renderHooks() {
    const view = describeHooks(sessionState ? sessionState.hooks : undefined);
    setData(hooks, 'state', view.state);
    setAttr(hooks, 'title', view.title);
    setIcon(hooks.querySelector('.status-symbol'), view.icon);
    setText(hooks.querySelector('.status-value'), view.text);
  }

  // ---------- Auswahl ----------

  const isOpen = () => !picker.hidden;
  const overlays = deps.overlays ?? null;
  if (overlays) overlays.track(isOpen, () => picker.getBoundingClientRect());

  function rollTabIndex(current) {
    for (const item of items) setAttr(item, 'tabindex', item === current ? '0' : '-1');
  }

  function preferredItem() {
    const free = items.filter(item => !item.disabled);
    return free.find(item => item.getAttribute('aria-checked') === 'true') ?? free[0] ?? null;
  }

  /** Fokus auf einen freien Eintrag; ohne freien Eintrag auf die Auswahl selbst (tabindex -1). */
  function focusItem(item) {
    rollTabIndex(item);
    (item ?? picker).focus();
  }

  /** Haken, Sperre und Grund neu; `initial` setzt den Fokus in die Auswahl (nur beim Öffnen per Klick). */
  function refreshPicker(initial) {
    const lock = currentLock();
    const active = doc.activeElement;
    const shown = describeSessionState(sessionState, pending);
    setText(reason, lock ?? '');
    setHidden(reason, lock === null);
    for (const item of items) {
      const checked = isChecked(item, shown);
      setAttr(item, 'aria-checked', checked ? 'true' : 'false');
      setIcon(item.querySelector('.model-picker__check'), checked ? 'check' : null, { size: 'small' });
      if (item.disabled !== (lock !== null)) item.disabled = lock !== null;
    }
    // Ein gesperrter Eintrag verliert den Fokus an die Auswahl; wird sie frei, wandert er auf den Haken.
    const focusInside = active === picker || items.includes(active);
    if (initial || (focusInside && (active === picker || active.disabled))) focusItem(preferredItem());
    else rollTabIndex(items.includes(active) ? active : preferredItem());
    renderButton(lock);
  }

  function armRefresh() {
    refreshTimer = schedule(() => {
      refreshTimer = null;
      if (!isOpen()) return;
      refreshPicker(false);
      armRefresh();
    }, LOCK_REFRESH_MS);
  }

  function openPicker() {
    const rect = button.getBoundingClientRect();
    picker.style.right = `${Math.max(0, Math.round(doc.documentElement.clientWidth - rect.right))}px`;
    setHidden(picker, false);
    setAttr(button, 'aria-expanded', 'true');
    refreshPicker(true);
    armRefresh();
    if (overlays) overlays.changed();
  }

  function closePicker() {
    if (!isOpen()) return;
    setHidden(picker, true);
    setAttr(button, 'aria-expanded', 'false');
    if (refreshTimer !== null) {
      cancel(refreshTimer);
      refreshTimer = null;
    }
    if (overlays) overlays.changed();
  }

  /** Schließt ohne Klick (Größenänderung, Ende von Claude); lag der Fokus in der Auswahl, bekommt ihn das Terminal. */
  function dismissPicker() {
    const focusInside = isOpen() && picker.contains(doc.activeElement);
    closePicker();
    if (focusInside && getTerminal()) focusTerminal();
  }

  // ---------- Folge ----------

  function choose(item) {
    if (run) return;
    if (currentLock() !== null) {
      refreshPicker(false);
      return;
    }
    closePicker();
    button.focus();
    guard(() => {
      const terminal = getTerminal();
      const step = startSwitch({ kind: item.dataset.kind, target: item.dataset.value }, terminal.screenSnapshot(), now());
      run = step.run;
      stopListening = terminal.onUserInput(() => takeOver(modelTexts.reasons.takeOver));
      renderButton();
      apply(terminal, step);
    });
  }

  /** Tasten eines Schritts senden, dann weiter im Takt oder Ende. */
  function apply(terminal, step) {
    run = step.run;
    if (step.keys.length > 0 && !terminal.sendKeys(step.keys)) run = takeOverSwitch(run, modelTexts.notes.keyboardNotReady).run;
    if (run.status === 'running') tickTimer = schedule(tick, SWITCH_TICK_MS);
    else finish();
  }

  function tick() {
    tickTimer = null;
    if (!run) return;
    guard(() => {
      const terminal = getTerminal();
      if (!terminal) {
        takeOver(modelTexts.notes.claudeEnded);
        return;
      }
      apply(terminal, stepSwitch(run, terminal.screenSnapshot(), now()));
    });
  }

  // Ein Schritt der Folge. Wirft er, endet die Folge ohne weitere Taste; ins Protokoll nur der Name des Fehlers (seine
  // Meldung könnte Bildschirmtext enthalten). Danach läuft eine Folge nur weiter, wenn ihr nächster Takt geplant ist –
  // die Schaltfläche bleibt nie auf „läuft“.
  function guard(step) {
    try {
      step();
    } catch (err) {
      bridge.log('warn', `Schalter: interner Fehler (${err && typeof err.name === 'string' ? err.name : 'Error'}).`);
    } finally {
      if (run !== null && tickTimer === null) {
        if (run.status === 'running') run = takeOverSwitch(run, modelTexts.notes.internalError).run;
        finish();
      }
    }
  }

  function takeOver(text) {
    if (!run || run.status !== 'running') return;
    run = takeOverSwitch(run, text).run;
    finish();
  }

  function finish() {
    const ended = run;
    run = null;
    if (tickTimer !== null) {
      cancel(tickTimer);
      tickTimer = null;
    }
    if (stopListening) {
      const stop = stopListening;
      stopListening = null;
      stop();
    }
    bridge.log('info', switchLogText(ended));
    // Hat Claude den Wert schon gemeldet (session-state vor dem Ende der Folge), endet die vorläufige Anzeige sofort.
    if (ended.status === 'done') pending = settlePending({ kind: ended.kind, value: ended.resultValue, turnStarted: false }, sessionState);
    else showBanner('warn', modelTexts.notes.banner({ reason: ended.reason }));
    renderButton();
    if (doc.activeElement === button) focusTerminal();
  }

  // ---------- Ereignisse ----------

  button.addEventListener('click', () => {
    if (run) return;
    if (isOpen()) closePicker();
    else openPicker();
  });
  button.addEventListener('mouseenter', () => renderButton());

  picker.addEventListener('keydown', ev => {
    if (ev.isComposing) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      closePicker();
      focusTerminal(ev); // mit dem keydown: ins Terminal erst nach dem Loslassen (main.js, Fix 7 Runde 2)
      return;
    }
    if (ev.key === 'Tab') {
      // Kein preventDefault: Der Browser führt Tab bzw. Umschalt+Tab von der Schaltfläche aus weiter.
      closePicker();
      button.focus();
      return;
    }
    if (ev.ctrlKey || ev.altKey || ev.metaKey) return;
    const free = items.filter(item => !item.disabled);
    const active = doc.activeElement;
    const target = moveFocus(free.map(keyOf), items.includes(active) ? keyOf(active) : null, ev.key);
    if (target === null) return;
    ev.preventDefault();
    focusItem(free.find(item => keyOf(item) === target));
  });

  for (const item of items) item.addEventListener('click', () => choose(item));

  // Klick außerhalb (Erfassungsphase, vor allem anderen) schließt, ohne den Fokus zu bewegen.
  doc.addEventListener('mousedown', ev => {
    if (!isOpen() || picker.contains(ev.target) || button.contains(ev.target)) return;
    closePicker();
  }, true);
  win.addEventListener('resize', () => dismissPicker());

  setIcon(button.querySelector('.status-chevron'), 'chevronDown', { size: 'small' });
  renderHooks();
  renderButton();

  return {
    /** Nachricht „session-state“ vom Host (Statusleiste, Sperre). */
    setSessionState(message) {
      sessionState = message && typeof message === 'object' ? message : null;
      pending = settlePending(pending, sessionState);
      // Nicht mehr bereit mitten in der Folge (Freigabe oder Frage offen, Claude arbeitet): keine Taste mehr.
      const held = stopIfNotReady(run, sessionState).run;
      if (run && held !== run) {
        run = held;
        finish();
      }
      renderHooks();
      if (isOpen()) refreshPicker(false);
      else renderButton();
    },
    /** Claude ist beendet (Nachricht „exit“): laufende Folge ohne Taste abbrechen, Auswahl zu, gesperrt. */
    claudeExited() {
      claudeRunning = false;
      takeOver(modelTexts.notes.claudeEnded);
      dismissPicker();
      renderButton();
    },
    /** „Neu starten“: Claude läuft wieder; Werte nur für die alte Sitzung gelten nicht mehr. */
    restarted() {
      claudeRunning = true;
      pending = null;
      renderButton();
    },
    /** Tippt der Schalter gerade? */
    isRunning() {
      return run !== null;
    },
  };
}
