// session-switch-sequence.js – Folge der Seite beim Sitzungswechsel
// Zweck: reine Logik der Läufe, die der Host mit `session-switch-run` anstößt: `precheck` (Vorprüfung),
//        `clear`, `prompt` und `stop`. Jeder Takt bekommt
//        Zustand und Ansicht (Bildschirm, Zeit, letzte Eingabe, andere Folge, verborgene Seite) und liefert den neuen Zustand
//        mit höchstens einer Aktion: Text tippen, Tasten senden oder ein Ergebnis melden. Die DOM-Schicht führt die
//        Aktion aus (terminal.typeText, terminal.sendKeys, Nachricht `session-switch-report`). Kein DOM, keine Uhr, keine
//        Timer: die Zeit kommt als Parameter (Millisekunden), den Abstand der Takte führt der Zustand.
// Stand: 2026-12-11

import { readPrompt, readSuggestions, foreignDialog, ownMenu, rowText, KEYS, SWITCH_TICK_MS } from './picker-sequence.js';

export const SESSION_SWITCH_LIMITS = Object.freeze({ clearMs: 3000, promptLineMs: 20000, promptMs: 3000, userQuietMs: 10000, slowGapMs: 250 });

const CLEAR_COMMAND = '/clear';
const MAX_PROMPT_LENGTH = 200;
// Hinweis des Vim-Modus in der Fußzeile unter der Eingabebox. Gemessen ist nur „-- INSERT --“; dass
// jeder andere Hinweis die Form „-- WORT --“ hat (etwa VISUAL), ist eine **Annahme**: VISUAL ist nicht gemessen, NORMAL zeigt
// keinen Hinweis und bleibt unsichtbar.
const VIM_HINT = /^\s{0,4}-- [A-Z][A-Z ]* --(?:\s|$)/;
const LETTER_OR_DIGIT = /^[\p{L}\p{Nd}]$/u;
const CONTROL_OR_SEPARATOR = /[\p{Cc}\p{Zl}\p{Zp}]/u;

// ---- Hilfsfunktionen ----

/**
 * Darf der Folge-Prompt getippt werden? Regeln wie `SessionSwitchPrompt.IsValid` (Host): 1–200 Zeichen, erstes Zeichen
 * Buchstabe oder Ziffer, keine Steuerzeichen und keine Zeilen- oder Absatztrenner (U+2028/U+2029). → boolean
 */
export function validPrompt(text) {
  if (typeof text !== 'string' || text.length < 1 || text.length > MAX_PROMPT_LENGTH) return false;
  if (!LETTER_OR_DIGIT.test(text[0])) return false; // nur die erste UTF-16-Einheit, wie char.IsLetterOrDigit(text[0])
  return !CONTROL_OR_SEPARATOR.test(text);
}

/** Text ohne jeden Leerraum (auch Zeilenumbruch, geschütztes Leerzeichen): Vergleich für umbrochene Eingaben. */
export function compactText(text) {
  return typeof text === 'string' ? text.replace(/\s+/g, '') : '';
}

/**
 * Zeigt Claude unter der Eingabezeile eine Vim-Hinweiszeile (`-- INSERT --`, `-- VISUAL --` …)? Dann steht die Eingabe in
 * einem Modus, in dem getippter Text anders wirkt; der Normalmodus zeigt nichts und bleibt unsichtbar.
 * Nur Zeilen unter der Eingabezeile zählen, ein Zitat im Gespräch nie. → boolean
 */
export function vimHint(screen) {
  const prompt = readPrompt(screen);
  if (!prompt.found) return false;
  for (let k = prompt.row + 1; k < screen.rows.length; k++) {
    if (VIM_HINT.test(rowText(screen.rows[k]))) return true;
  }
  return false;
}

/**
 * Warum darf auf diesem Bildschirm nichts getippt werden? → null (frei) | 'menu-open' | 'no-prompt-line' | 'prompt-not-empty'.
 * Reihenfolge: ein eigenes Menü oder fremder Dialog ersetzt
 * die Eingabebox – das ist `menu-open`, nicht `no-prompt-line`; dann fehlende Zeile; dann Vorschlagsliste oder Vim-Hinweis
 * (`menu-open`); zuletzt Text in der Zeile. Ein grauer Vorschlag zählt als leer.
 */
export function screenLock(screen) {
  if (ownMenu(screen) || foreignDialog(screen)) return 'menu-open';
  const prompt = readPrompt(screen);
  if (!prompt.found) return 'no-prompt-line';
  if (readSuggestions(screen, prompt.boxTop) !== null || vimHint(screen)) return 'menu-open';
  return prompt.typed === '' ? null : 'prompt-not-empty';
}

const backspaces = n => Array.from({ length: n }, () => KEYS.BACKSPACE);


/**
 * Beginnt einen Lauf nach der Nachricht `session-switch-run` (`command` = { run, id, text, settleMs }). `stop`, eine
 * unbekannte Art oder ein fehlender Befehl ergeben keinen Lauf (`null`): der Aufrufer ersetzt damit jeden aktiven Lauf, ohne
 * Taste und ohne Meldung. → state | null
 */
export function startRun(command, now) {
  if (!command || typeof command !== 'object') return null;
  const kind = command.run;
  if (kind !== 'precheck' && kind !== 'clear' && kind !== 'prompt') return null;
  return {
    kind, id: command.id, text: kind === 'prompt' ? command.text : null, settleMs: kind === 'prompt' ? command.settleMs : null,
    startedAt: now, lastTickAt: now, phase: 'pre', clean: 0, echo: 0, echoAt: null, typedAt: null, done: false,
  };
}

export function runPhase(state) {
  if (!state || state.done) return null;
  if (state.kind === 'clear') return 1;
  if (state.kind === 'prompt') return state.phase === 'pre' ? 3 : 4;
  return null;
}

// ---- Aktionen ----

const wait = state => ({ state, action: null });
const end = (state, result) => ({ state: { ...state, done: true }, action: { type: 'report', result } });
const typeAction = (state, text, now) => ({
  state: { ...state, phase: 'typed', typedAt: now, echo: 0, echoAt: null }, action: { type: 'type', text },
});
const keysAction = (state, phase, keys) => ({ state: { ...state, phase }, action: { type: 'keys', keys } });

const inputAfterStart = (state, view) => typeof view.lastUserInputAt === 'number' && view.lastUserInputAt > state.startedAt;
const userTyping = view =>
  typeof view.lastUserInputAt === 'number' && view.now - view.lastUserInputAt < SESSION_SWITCH_LIMITS.userQuietMs;

function lockBeforeTyping(state, view, slow) {
  if (state.kind === 'clear' && inputAfterStart(state, view)) return 'input';
  if (view.hidden) return 'page-hidden';
  if (slow) return 'page-slow';
  if (userTyping(view)) return 'user-typing';
  if (view.otherRunning) return 'other-sequence';
  return screenLock(view.screen);
}

/**
 * Ein Takt eines Laufs. `view` = { screen, now, lastUserInputAt, otherRunning, hidden }; `hidden` = die Seite ist nicht
 * sichtbar. → `{ state, action }`; `action` ist `null`, `{ type: 'type', text }`, `{ type: 'keys', keys }` oder
 * `{ type: 'report', result }` (danach ist der Lauf beendet). Ohne Lauf (`null`) und nach dem Bericht nie eine Aktion.
 */
export function stepRun(state, view) {
  if (!state || state.done) return { state: state || null, action: null };
  if (!view || typeof view.now !== 'number') return end(state, 'failed-internal');
  const slow = view.now - state.lastTickAt > SESSION_SWITCH_LIMITS.slowGapMs;
  const current = { ...state, lastTickAt: view.now };
  if (!view.screen) return end(current, 'failed-internal');
  if (current.kind === 'precheck') return stepPrecheck(current, view, slow);
  if (current.kind === 'clear') return stepClear(current, view, slow);
  return stepPrompt(current, view, slow);
}
// precheck: zwei Takte hintereinander ohne Sperre → ok, sonst sofort der Code.
function stepPrecheck(state, view, slow) {
  const code = lockBeforeTyping(state, view, slow);
  if (code) return end(state, code);
  if (state.clean + 1 >= 2) return end(state, 'ok');
  return wait({ ...state, clean: state.clean + 1 });
}

// Echo-Zähler: zwei gleiche Takte im Abstand von mindestens SWITCH_TICK_MS (wie stepEcho in picker-sequence.js).
// → `{ state, ready }`
function countEcho(state, now, matches) {
  if (!matches) return { state: { ...state, echo: 0, echoAt: null }, ready: false };
  if (state.echo === 0) return { state: { ...state, echo: 1, echoAt: now }, ready: false };
  return { state, ready: now - state.echoAt >= SWITCH_TICK_MS };
}

// clear: Vorprüfung (zwei Takte), `/clear` tippen, Enter nur nach Echo mit Markierung, Rücknahme nach 3 s.
function stepClear(state, view, slow) {
  if (state.phase === 'sent') return end(state, 'sent');
  if (state.phase === 'rollback') return end(state, 'failed-clear-echo');
  if (state.phase === 'pre') {
    const code = lockBeforeTyping(state, view, slow);
    if (code) return end(state, code);
    if (state.clean + 1 < 2) return wait({ ...state, clean: state.clean + 1 });
    return typeAction(state, CLEAR_COMMAND, view.now);
  }
  // Nach dem ersten Zeichen: kein Weg zurück; nur Enter nach Echo, Rücknahme eigener Zeichen oder Bericht.
  if (inputAfterStart(state, view)) return end(state, 'input');
  if (foreignDialog(view.screen)) return end(state, 'failed-dialog');
  const prompt = readPrompt(view.screen);
  if (view.now - state.startedAt >= SESSION_SWITCH_LIMITS.clearMs) {
    // Rücknahme nur, wenn die Zeile genau `/clear` zeigt; fremder Text bleibt stehen.
    if (prompt.found && prompt.typed === CLEAR_COMMAND) return keysAction(state, 'rollback', backspaces(CLEAR_COMMAND.length));
    return end(state, 'failed-clear-echo');
  }
  const list = prompt.found && prompt.typed === CLEAR_COMMAND ? readSuggestions(view.screen, prompt.boxTop) : null;
  const echo = countEcho(state, view.now, list !== null && list.selected === CLEAR_COMMAND);
  if (echo.ready) return keysAction(echo.state, 'sent', [KEYS.ENTER]);
  return wait(echo.state);
}

function stepPrompt(state, view, slow) {
  if (state.phase === 'sent') return end(state, 'sent');
  if (state.phase === 'rollback') return end(state, 'failed-prompt-echo');
  if (state.phase === 'pre' && !validPrompt(state.text)) return end(state, 'failed-internal'); // nie tippen
  if (foreignDialog(view.screen)) return end(state, 'failed-dialog');
  if (inputAfterStart(state, view)) return end(state, 'input');
  const elapsed = view.now - state.startedAt;

  if (state.phase === 'pre') {
    if (elapsed >= SESSION_SWITCH_LIMITS.promptLineMs) return end(state, 'failed-no-prompt-line');
    const locked = view.hidden || slow || userTyping(view) || view.otherRunning || screenLock(view.screen) !== null;
    if (locked) return wait({ ...state, clean: 0 });
    const clean = state.clean + 1;
    if (elapsed < (typeof state.settleMs === 'number' ? state.settleMs : 0) || clean < 2) return wait({ ...state, clean });
    return typeAction(state, state.text, view.now);
  }

  // Enter nur nach Echo (auch umbrochen) ohne Vorschlagsliste; nach 3 s Rücknahme nur bei genau eigenem Text.
  const prompt = readPrompt(view.screen);
  const own = prompt.found && compactText(prompt.typed) === compactText(state.text);
  if (view.now - state.typedAt >= SESSION_SWITCH_LIMITS.promptMs) {
    if (own) return keysAction(state, 'rollback', backspaces(Array.from(state.text).length));
    return end(state, 'failed-prompt-echo');
  }
  const echo = countEcho(state, view.now, own && readSuggestions(view.screen, prompt.boxTop) === null);
  if (echo.ready) return keysAction(echo.state, 'sent', [KEYS.ENTER]);
  return wait(echo.state);
}
