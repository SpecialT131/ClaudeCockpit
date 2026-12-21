// session-switch.js – Knopf, Popup und Ankündigung des Sitzungswechsels in der Statusleiste
// Zweck: zeigt den Zustand der Wechsel-Automatik als Knopf mit Symbol, Kurzwort
//        und Punkt, als Popup (Zustand mit Gründen, Kontext, Bericht, Zähler, Schalter, „Jetzt wechseln“, „Fortsetzen“, Info)
//        und als Streifen mit Countdown („Abbrechen“); führt die Läufe `precheck`, `clear`, `prompt` und `stop` des Hosts
//        (`session-switch-run`) mit der Folge aus session-switch-sequence.js im Takt SWITCH_TICK_MS über die Terminal-API aus
//        und meldet das Ergebnis (`session-switch-report`). Reine Helfer (reasonText, stateText, shortText) bilden Sätze aus
//        Codes; alle Texte kommen aus texts/session-switch.*.js, nie ein Text als Bedeutung.
// Stand: 2026-12-21

import { dropAttr, el, setAttr, setData, setHidden, setText } from './dom.js';
import { setIcon } from './icons.js';
import { formatTime } from './format.js';
import { SWITCH_TICK_MS } from './picker-sequence.js';
import { runPhase, SESSION_SWITCH_LIMITS, startRun, stepRun } from './session-switch-sequence.js';

const COUNTDOWN_TICK_MS = 1000;
const EMPTY_MESSAGE = Object.freeze({
  state: 'off', reasons: [], step: null, runId: null, auto: false, ownRoutine: false, projectsValid: true, report: 'none',
  percent: null, count: 0, maxInRow: null, countdownEndsAt: null, now: [], pause: null, prompt: null, loader: null, notes: [],
}); // `routine` fehlt hier mit Absicht: unbekannt heißt „nicht mitsenden“
// Symbol je Zustand (Zustände immer mit Symbol, Text und Farbe; nur „läuft“ dreht sich).
const STATE_ICONS = Object.freeze({
  off: 'idle', unavailable: 'warn', 'waiting-report': 'waiting', waiting: 'waiting', countdown: 'waiting', switching: 'running',
  paused: 'pause',
});

const has = (object, key) => Object.prototype.hasOwnProperty.call(object, key);

// ---- reine Helfer ----

/** Text eines Grundes `{ code, count?, until? }`; ein unbekannter Code erscheint als Code (nie verschweigen). */
export function reasonText(reason, texts) {
  const code = reason && typeof reason.code === 'string' ? reason.code : '';
  if (!has(texts.reason, code)) return code;
  const text = texts.reason[code];
  if (typeof text !== 'function') return text;
  return text({ count: reason.count ?? 0, time: typeof reason.until === 'number' ? formatTime(new Date(reason.until)) : '' });
}

function reasonList(list, texts) {
  return (Array.isArray(list) ? list : []).map(reason => reasonText(reason, texts)).join(texts.separator);
}

/** Text der Pause (`pause.code`): jeder gemeldete failed-*-Code zeigt „failed“ mit dem Schritt. */
function pauseText(message, texts) {
  const pause = message.pause;
  if (!pause || typeof pause.code !== 'string') return '';
  if (pause.code === 'max-in-row') return texts.pause['max-in-row']({ count: message.count });
  if (pause.code === 'loop') return texts.pause.loop({ percent: message.percent ?? '?' });
  if (pause.code === 'cancelled' || pause.code === 'input') return texts.pause[pause.code];
  return texts.pause.failed({ step: pause.step ?? '?' });
}

/** Sekunden bis zum Wechsel (aufgerundet, nie negativ) aus `countdownEndsAt` (Unix-Millisekunden). */
function secondsLeft(message, now) {
  return typeof message.countdownEndsAt === 'number' ? Math.max(0, Math.ceil((message.countdownEndsAt - now) / 1000)) : 0;
}

/** Zustand mit Gründen als ein Satz, z. B. „Wartet: 2 Agenten laufen, Du tippst gerade“. */
export function stateText(message, texts, now) {
  const m = message ?? EMPTY_MESSAGE;
  switch (m.state) {
    case 'off': return texts.state.off;
    case 'unavailable': return texts.state.unavailable({ reason: reasonList(m.reasons, texts) });
    case 'waiting-report': return texts.state['waiting-report'];
    case 'waiting': {
      const reasons = reasonList(m.reasons, texts);
      return reasons === '' ? texts.state.waitingIdle : texts.state.waiting({ reasons });
    }
    case 'countdown': return texts.state.countdown({ seconds: secondsLeft(m, now) });
    case 'switching': return texts.state.switching({ step: m.step ?? 1 });
    case 'paused': return texts.state.paused({ reason: pauseText(m, texts) });
    default: return String(m.state);
  }
}

/** Kurzwort am Knopf: nur bei eingeschalteter Automatik, sonst leer. */
export function shortText(message, texts, now) {
  if (!message || message.auto !== true || !has(texts.short, message.state)) return '';
  const word = texts.short[message.state];
  return typeof word === 'function' ? word({ seconds: secondsLeft(message, now) }) : word;
}

// ---- Knopf, Popup, Streifen und Läufe ----

/**
 * @param {{ button: HTMLButtonElement, popup: HTMLElement, strip: HTMLElement, getTerminal: () => object | null,
 *           bridge: { send: (type: string, fields: object) => void, log: (level: string, text: string) => void },
 *           texts: object, now: () => number, setInterval: (fn: () => void, ms: number) => unknown,
 *           clearInterval: (id: unknown) => void, otherRunning?: () => boolean,
 *           focusTerminal: (trigger?: Event) => void, isHidden?: () => boolean, doc?: Document, win?: Window,
 *           overlays?: { track: Function, changed: Function } | null }} deps
 *        button mit .status-symbol, .status-value (Kurzwort), .status-dot, .status-dot-text; popup leer (die Teile baut dieses
 *        Modul); strip mit .session-switch-strip__text und .session-switch-strip__cancel
 * @returns {{ applyState(message: object): void, applyRun(message: object): void, isRunning(): boolean }}
 */
export function createSessionSwitch(deps) {
  const { button, popup, strip, getTerminal, bridge, texts, now, focusTerminal } = deps;
  const startTimer = deps.setInterval;
  const stopTimer = deps.clearInterval;
  const doc = deps.doc ?? document;
  const win = deps.win ?? window;
  const overlays = deps.overlays ?? null;
  const isHidden = typeof deps.isHidden === 'function' ? deps.isHidden : () => doc.visibilityState === 'hidden';
  const otherRunning = () => typeof deps.otherRunning === 'function' && deps.otherRunning() === true;
  const send = (action, fields = {}) => bridge.send('session-switch-action', { action, ...fields });

  let message = null;
  let run = null; // { state, kind, id, timer, phase }
  let lastInputAt = null;
  let listening = { terminal: null, stop: null };
  let reportedId = null; // Kennung, für die schon `input` gemeldet ist
  let cancelSent = false;
  let countdownTimer = null;
  let open = false;
  let typingTimer = null; // Takt der Tipp-Sperre im offenen Popup (nur solange sie wirkt)
  let notesKey = ''; // Codes der gezeigten Hinweise (Neuaufbau nur bei Änderung)

  const current = () => message ?? EMPTY_MESSAGE;
  /** ein aktiver Lauf nennt die Phase (1, 3 oder 4), sonst gilt der Schritt des Hosts. */
  function shown() {
    const m = current();
    const phase = run === null ? null : runPhase(run.state);
    return phase === null || m.state !== 'switching' ? m : { ...m, step: phase };
  }

  // ---------- Popup (feste Vorlage, Texte nur als Text) ----------

  const part = name => el('p', { className: `session-switch__${name}`, dataset: { part: name } });
  const symbol = el('span', { className: 'session-switch__symbol', attrs: { 'aria-hidden': 'true' } });
  const stateLine = el('span', { dataset: { part: 'state' } });
  const context = part('context');
  const report = part('report');
  const count = part('count');
  const loader = part('loader');
  const invalid = part('invalid');
  const info = part('info');
  const routineInfo = part('routine-info');
  const notesBox = el('div', { className: 'session-switch__notes', dataset: { part: 'notes' } });
  const nowReason = part('now-reason');
  const toggle = (action, label) => el('button', {
    className: 'session-switch__toggle', attrs: { type: 'button', role: 'switch', 'aria-checked': 'false' }, dataset: { action },
  }, el('span', { className: 'session-switch__check', attrs: { 'aria-hidden': 'true' } }), el('span', { text: label }));
  const autoToggle = toggle('auto', texts.toggle.auto);
  const ownToggle = toggle('own', texts.toggle.own);
  const routineToggle = toggle('routine', texts.toggle.routine);
  const nowButton = el('button', {
    className: 'button button--primary', attrs: { type: 'button' }, dataset: { action: 'now' }, text: texts.button.now,
  });
  const resumeButton = el('button', {
    className: 'button', attrs: { type: 'button' }, dataset: { action: 'resume' }, text: texts.button.resume,
  });
  popup.append(
    el('p', { className: 'session-switch__title', text: texts.title }),
    el('p', { className: 'session-switch__state' }, symbol, stateLine),
    context, report, count, loader, autoToggle, ownToggle, routineToggle, notesBox, routineInfo, invalid,
    el('div', { className: 'session-switch__actions' }, nowButton, resumeButton), nowReason,
    info);
  invalid.textContent = texts.listInvalid;
  routineInfo.textContent = texts.routineInfo;
  const controls = [autoToggle, ownToggle, routineToggle, nowButton, resumeButton];

  /** Wirkt die Tipp-Sperre (Eingabe des Nutzers vor weniger als `userQuietMs`)? */
  const typingLocked = () => lastInputAt !== null && now() - lastInputAt < SESSION_SWITCH_LIMITS.userQuietMs;
  /** Gründe, die „Jetzt wechseln“ sperren: die des Hosts, dazu die Tipp-Sperre der Seite (jeder Code einmal). */
  function nowReasons() {
    const list = Array.isArray(current().now) ? current().now : [];
    return typingLocked() && !list.some(reason => reason && reason.code === 'user-typing') ? [...list, { code: 'user-typing' }] : list;
  }

  /** Ein Takt je Sekunde nur bei offenem Popup und wirkender Tipp-Sperre, damit sie sich von selbst löst. */
  function syncTypingTimer() {
    const want = open && typingLocked();
    if (want && typingTimer === null) {
      typingTimer = startTimer(renderPopup, COUNTDOWN_TICK_MS);
    } else if (!want && typingTimer !== null) {
      stopTimer(typingTimer);
      typingTimer = null;
    }
  }

  /** Hinweise zur Übergabe-Routine nach Codes des Hosts; ein unbekannter Code erscheint nicht. */
  function renderNotes(m) {
    const codes = (Array.isArray(m.notes) ? m.notes : []).filter(code => typeof code === 'string' && has(texts.note, code));
    const key = codes.join(',');
    if (key !== notesKey) {
      notesKey = key;
      notesBox.replaceChildren(...codes.map(code => el('p', { className: 'session-switch__note', dataset: { note: code }, text: texts.note[code] })));
    }
    setHidden(notesBox, codes.length === 0);
  }

  function renderPopup() {
    const m = shown();
    const text = stateText(m, texts, now());
    setText(stateLine, text);
    setIcon(symbol, STATE_ICONS[m.state] ?? 'unknown', { size: 'small', spin: m.state === 'switching' });
    setData(popup, 'state', m.state);
    setText(context, m.percent === null || m.percent === undefined ? texts.context.none : texts.context.known({ percent: m.percent }));
    setText(report, has(texts.report, m.report) ? texts.report[m.report] : String(m.report));
    setText(count, texts.count({ count: m.count, max: m.maxInRow ?? '?' }));
    const hasLoader = m.ownRoutine === true && typeof m.loader === 'string';
    setHidden(loader, !hasLoader);
    if (hasLoader) setText(loader, m.loader === 'none' ? texts.loader.missing : texts.loader.found({ source: texts.source[m.loader] ?? m.loader }));
    const listBroken = m.projectsValid === false;
    setHidden(invalid, !listBroken);
    for (const [node, on] of [[autoToggle, m.auto === true], [ownToggle, m.ownRoutine === true], [routineToggle, m.routine === true]]) {
      setAttr(node, 'aria-checked', on ? 'true' : 'false');
      setIcon(node.childNodes[0], on ? 'check' : null, { size: 'small' });
      if (node.disabled !== listBroken) node.disabled = listBroken;
    }
    renderNotes(m);
    setHidden(routineInfo, m.routine !== true);
    const reasons = nowReasons();
    if (reasons.length > 0) {
      setAttr(nowButton, 'aria-disabled', 'true');
      setAttr(nowButton, 'title', reasonList(reasons, texts));
    } else {
      dropAttr(nowButton, 'aria-disabled');
      dropAttr(nowButton, 'title');
    }
    setHidden(nowReason, reasons.length === 0);
    setText(nowReason, reasonList(reasons, texts));
    syncTypingTimer();
    setHidden(resumeButton, m.state !== 'paused');
    setText(info, texts.info({ prompt: m.prompt ?? texts.defaultPrompt, max: m.maxInRow ?? '?' }));
  }

  const isOpen = () => open;
  if (overlays) overlays.track(isOpen, () => popup.getBoundingClientRect());

  function firstFree() {
    return controls.find(node => !node.disabled && !node.hidden) ?? null;
  }

  function openPopup() {
    const rect = button.getBoundingClientRect();
    popup.style.right = `${Math.max(0, Math.round(doc.documentElement.clientWidth - rect.right))}px`;
    open = true;
    renderPopup();
    setHidden(popup, false);
    setAttr(button, 'aria-expanded', 'true');
    (firstFree() ?? popup).focus();
    send('popup', { open: true });
    if (overlays) overlays.changed();
  }

  /** Schließt das Popup; `refocus`: lag der Fokus darin, bekommt ihn das Terminal (nur ohne Esc, das den Auslöser mitgibt). */
  function closePopup({ refocus = false } = {}) {
    if (!open) return;
    const focusInside = popup.contains(doc.activeElement);
    open = false;
    syncTypingTimer();
    setHidden(popup, true);
    setAttr(button, 'aria-expanded', 'false');
    send('popup', { open: false });
    if (overlays) overlays.changed();
    if (refocus && focusInside) focusTerminal();
  }

  button.addEventListener('click', () => {
    if (open) closePopup();
    else openPopup();
  });
  popup.addEventListener('keydown', ev => {
    if (ev.isComposing) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      closePopup();
      focusTerminal(ev); // mit dem keydown: ins Terminal erst nach dem Loslassen (main.js)
      return;
    }
    if (ev.key !== 'Tab') return;
    // Kein preventDefault: Tab am Rand der Bedienelemente führt vom Knopf aus weiter, das Popup schließt dabei.
    const free = controls.filter(node => !node.disabled && !node.hidden);
    const edge = ev.shiftKey ? free[0] : free[free.length - 1];
    if (free.length === 0 || doc.activeElement === edge) {
      closePopup();
      button.focus();
    }
  });
  doc.addEventListener('mousedown', ev => {
    if (!open || popup.contains(ev.target) || button.contains(ev.target)) return;
    closePopup();
  }, true);
  win.addEventListener('resize', () => closePopup({ refocus: true }));

  const toggled = (next) => {
    if (current().projectsValid === false) return;
    const fields = { auto: next.auto, ownRoutine: next.ownRoutine };
    if (typeof next.routine === 'boolean') fields.routine = next.routine; // nur, wenn bekannt
    send('set', fields);
  };
  const known = () => (typeof current().routine === 'boolean' ? { routine: current().routine } : {});
  autoToggle.addEventListener('click', () => toggled({ auto: current().auto !== true, ownRoutine: current().ownRoutine === true, ...known() }));
  ownToggle.addEventListener('click', () => toggled({ auto: current().auto === true, ownRoutine: current().ownRoutine !== true, ...known() }));
  routineToggle.addEventListener('click', () => toggled({ auto: current().auto === true, ownRoutine: current().ownRoutine === true, routine: current().routine !== true }));
  nowButton.addEventListener('click', ev => {
    if (nowReasons().length > 0) return;
    send('now');
    closePopup();
    focusTerminal(ev);
  });
  resumeButton.addEventListener('click', ev => {
    send('resume');
    closePopup();
    focusTerminal(ev);
  });

  // ---------- Knopf und Streifen ----------

  function renderButton() {
    const m = shown();
    const text = stateText(m, texts, now());
    const flagged = m.state === 'paused' || m.state === 'unavailable';
    const dot = button.querySelector('.status-dot');
    const spoken = button.querySelector('.status-dot-text');
    if (m.state === 'switching') setIcon(button.querySelector('.status-symbol'), 'running', { spin: true });
    else setIcon(button.querySelector('.status-symbol'), 'sessionSwitch');
    setText(button.querySelector('.status-value'), shortText(m, texts, now()));
    setData(button, 'state', m.state);
    setData(button, 'running', m.state === 'switching' ? 'true' : 'false'); // nur „läuft“ dreht das Symbol (cockpit.css)
    if (dot) {
      setIcon(dot, 'record', { size: 'small' });
      setHidden(dot, !flagged);
    }
    if (spoken) setText(spoken, flagged ? text : '');
    setAttr(button, 'title', `${texts.title}: ${text}`);
    setAttr(button, 'aria-expanded', open ? 'true' : 'false');
  }

  function renderStrip() {
    const m = current();
    const counting = m.state === 'countdown' && typeof m.countdownEndsAt === 'number';
    setHidden(strip, !counting);
    if (counting) setText(strip.querySelector('.session-switch-strip__text'), texts.strip.countdown({ seconds: secondsLeft(m, now()) }));
    if (counting && countdownTimer === null) {
      countdownTimer = startTimer(() => {
        renderStrip();
        renderButton();
      }, COUNTDOWN_TICK_MS);
    } else if (!counting && countdownTimer !== null) {
      stopTimer(countdownTimer);
      countdownTimer = null;
    }
  }

  strip.querySelector('.session-switch-strip__cancel').addEventListener('click', () => send('cancel'));

  function render() {
    renderButton();
    if (open) renderPopup();
  }

  // ---------- Eingabe des Nutzers ----------

  function reportRun(id, result) {
    bridge.send('session-switch-report', { id, result });
  }

  function onUserInput(kind, info) {
    // Wie Windows Terminal (IsInputKey): reine Modifier und Loslassen erzeugen bei Claude keine Eingabe.
    if (info && info.press === false) return;
    lastInputAt = now();
    if (open) renderPopup(); // die Tipp-Sperre wird sofort sichtbar
    const m = message;
    if (!m) return;
    if (m.state === 'countdown') {
      if (!cancelSent) {
        cancelSent = true;
        send('cancel');
      }
      return;
    }
    if (run !== null) return; // die Folge meldet `input` selbst
    if (m.state === 'switching' && Number.isInteger(m.runId) && m.runId >= 1 && reportedId !== m.runId) {
      reportedId = m.runId;
      reportRun(m.runId, 'input');
      bridge.log('info', 'Sitzungswechsel: Eingabe im Terminal gemeldet (input)');
    }
  }

  /** Meldet sich beim Terminal an (es entsteht erst beim Start und nach „Neu starten“ neu). */
  function ensureListening() {
    const terminal = getTerminal();
    if (terminal === listening.terminal) return;
    if (listening.stop) listening.stop();
    listening = { terminal: null, stop: null };
    if (terminal) listening = { terminal, stop: terminal.onUserInput(onUserInput) };
  }

  // ---------- Läufe ----------

  /** Beendet den aktiven Lauf ohne Taste und ohne Meldung. */
  function stopRun() {
    if (run === null) return;
    if (run.timer !== null) stopTimer(run.timer);
    run = null;
  }

  function finishWith(result) {
    const ended = run;
    if (ended === null) return;
    stopRun();
    reportRun(ended.id, result);
    bridge.log('info', `Sitzungswechsel: Lauf ${ended.kind} → ${result}`);
    render();
  }

  function tick() {
    const active = run;
    if (active === null) return;
    try {
      const terminal = getTerminal();
      if (!terminal) {
        finishWith('failed-internal');
        return;
      }
      const stepped = stepRun(active.state, {
        screen: terminal.screenSnapshot(), now: now(), lastUserInputAt: lastInputAt, otherRunning: otherRunning(), hidden: isHidden(),
      });
      active.state = stepped.state;
      const action = stepped.action;
      if (action === null) {
        if (runPhase(active.state) !== active.phase) {
          active.phase = runPhase(active.state);
          render();
        }
        return;
      }
      if (action.type === 'type') {
        if (!terminal.typeText(action.text)) finishWith('failed-keys');
      } else if (action.type === 'keys') {
        if (!terminal.sendKeys(action.keys)) finishWith('failed-keys');
      } else if (action.type === 'report') {
        finishWith(action.result);
      }
      if (run === active && runPhase(active.state) !== active.phase) {
        active.phase = runPhase(active.state);
        render();
      }
    } catch (err) {
      bridge.log('warn', `Sitzungswechsel: ${err && typeof err.name === 'string' ? err.name : 'Error'}`);
      if (run === active) finishWith('failed-internal');
    }
  }

  button.setAttribute('aria-expanded', 'false');
  render();
  renderStrip();

  return {
    /** Nachricht `session-switch` vom Host. */
    applyState(next) {
      message = next && typeof next === 'object' ? next : null;
      cancelSent = false;
      ensureListening();
      render();
      renderStrip();
    },
    /** Nachricht `session-switch-run` vom Host: starten, ersetzen oder (stop) beenden. */
    applyRun(command) {
      ensureListening();
      stopRun();
      const state = command && typeof command === 'object' ? startRun(command, now()) : null;
      if (state === null) {
        render();
        return;
      }
      run = { state, kind: state.kind, id: state.id, timer: null, phase: runPhase(state) };
      if (isHidden() && (state.kind === 'precheck' || state.kind === 'clear')) {
        finishWith('page-hidden'); // keine Taste, kein Takt
        return;
      }
      run.timer = startTimer(tick, SWITCH_TICK_MS);
      render();
    },
    /** Tippt ein eigener Lauf `clear` oder `prompt` gerade (Sperre von Schalter und Diktat-Knopf)? */
    isRunning() {
      return run !== null && (run.kind === 'clear' || run.kind === 'prompt');
    },
  };
}
