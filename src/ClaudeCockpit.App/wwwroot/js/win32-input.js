// win32-input.js – Encoder für den win32-input-mode: ESC [ Vk ; Sc ; Uc ; Kd ; Cs ; Rc _
// Zweck: encodeKey(ev, keyDown, ctrlTable) kodiert ein keydown- oder keyup-Ereignis so, wie Windows Terminal es an die
//        ConPTY schickt (die ConPTY fordert den Modus mit ESC[?9001h an; xterm.js 6.0.0 kann ihn nicht).
//        altVSequence() liefert Alt+V gedrückt und losgelassen. Reines Modul ohne DOM: Ereignis und Strg-Tabelle kommen als Parameter (Jint-Tests).
// Stand: 2026-10-20
import { scanCodeOf } from './scancodes.js';

/** dwControlKeyState-Bits. */
export const CONTROL_KEY_STATE = Object.freeze({
  RIGHT_ALT: 0x1,
  LEFT_ALT: 0x2,
  RIGHT_CTRL: 0x4,
  LEFT_CTRL: 0x8,
  SHIFT: 0x10,
  NUMLOCK: 0x20,
  SCROLLLOCK: 0x40,
  CAPSLOCK: 0x80,
  ENHANCED_KEY: 0x100,
});

const S = CONTROL_KEY_STATE;

/** Tasten, deren ev.key ein Name ist, die aber ein Zeichen erzeugen. */
const NAMED_KEY_CHARS = Object.freeze({ Enter: 13, Backspace: 8, Tab: 9, Escape: 27 });

/** Rückfall nur mit Strg (ohne Umschalt, ohne Alt), solange keine keymap da ist: Vk → Uc. */
const FALLBACK_CTRL_ONLY = Object.freeze({ 13: 10, 8: 127, 32: 32, 27: 27 });

const has = (object, key) => Object.prototype.hasOwnProperty.call(object, key);

function modifierState(ev, name) {
  return typeof ev.getModifierState === 'function' && ev.getModifierState(name) === true;
}

function controlKeyState(ev, altGr, extended) {
  let cs = 0;
  if (altGr) {
    cs |= S.LEFT_CTRL | S.RIGHT_ALT;
  } else {
    if (ev.ctrlKey) cs |= S.LEFT_CTRL;
    if (ev.altKey) cs |= S.LEFT_ALT;
  }
  if (ev.shiftKey) cs |= S.SHIFT;
  if (modifierState(ev, 'NumLock')) cs |= S.NUMLOCK;
  if (modifierState(ev, 'ScrollLock')) cs |= S.SCROLLLOCK;
  if (modifierState(ev, 'CapsLock')) cs |= S.CAPSLOCK;
  if (extended) cs |= S.ENHANCED_KEY;
  return cs;
}

/** UTF-16-Einheiten aus ev.key: ein Zeichen → eine oder (Surrogatpaar) zwei Einheiten; Namen → [0]. */
function keyUnits(key) {
  if (typeof key !== 'string') return [0];
  if (has(NAMED_KEY_CHARS, key)) return [NAMED_KEY_CHARS[key]];
  const codePoint = key.codePointAt(0);
  if (codePoint === undefined) return [0];
  const length = codePoint > 0xffff ? 2 : 1;
  if (key.length !== length) return [0];
  return length === 2 ? [key.charCodeAt(0), key.charCodeAt(1)] : [codePoint];
}

/** Strg-Zeichen aus der Tabelle des Hosts (keymap); fehlender oder ungültiger Eintrag → 0. */
function tableUnit(ctrlTable, vk, shift) {
  const part = shift ? ctrlTable.ctrlShift : ctrlTable.ctrl;
  if (part === null || typeof part !== 'object' || !has(part, vk)) return 0;
  const value = part[vk];
  return Number.isInteger(value) && value > 0 && value <= 0xffff ? value : 0;
}

/** Rückfall ohne keymap: gilt in den gemessenen Layouts DE und US. */
function fallbackUnit(vk, shift) {
  if (vk >= 0x41 && vk <= 0x5a) return vk & 0x1f;
  if (!shift && has(FALLBACK_CTRL_ONLY, vk)) return FALLBACK_CTRL_ONLY[vk];
  return 0;
}

function unicodeUnits(ev, vk, ctrlTable, altGr) {
  const ctrlWithoutAlt = ev.ctrlKey && !ev.altKey && !altGr;
  if (!ctrlWithoutAlt) return keyUnits(ev.key);
  return [ctrlTable == null ? fallbackUnit(vk, !!ev.shiftKey) : tableUnit(ctrlTable, vk, !!ev.shiftKey)];
}

/**
 * Kodiert ein Tastenereignis für den win32-input-mode.
 * @param {{ key: string, code: string, keyCode: number, shiftKey: boolean, ctrlKey: boolean, altKey: boolean,
 *           repeat: boolean, isComposing: boolean, getModifierState: (name: string) => boolean }} ev
 * @param {boolean} keyDown true für keydown, false für keyup
 * @param {{ ctrl: Object<string, number>, ctrlShift: Object<string, number> } | null | undefined} ctrlTable
 *        Strg-Tabelle aus der letzten keymap des Hosts; null/fehlend → Rückfall
 * @returns {string | null} Sequenz (bei einem Surrogatpaar zwei) oder null, wenn xterm.js die Taste behandeln soll
 */
export function encodeKey(ev, keyDown, ctrlTable) {
  if (!ev || ev.isComposing || ev.keyCode === 229 || ev.key === 'Dead') return null;
  const vk = Number.isInteger(ev.keyCode) && ev.keyCode >= 0 && ev.keyCode <= 0xffff ? ev.keyCode : 0;
  const { sc, extended } = scanCodeOf(ev.code);
  const altGr = modifierState(ev, 'AltGraph');
  const cs = controlKeyState(ev, altGr, extended);
  const kd = keyDown ? 1 : 0;
  return unicodeUnits(ev, vk, ctrlTable, altGr)
    .map(uc => `\u001b[${vk};${sc};${uc};${kd};${cs};1_`)
    .join('');
}

/**
 * Alt+V gedrückt und losgelassen: Alt ↓, V ↓, V ↑, Alt ↑ (Uc 118, Cs LEFT_ALT). Claude liest daraufhin selbst die
 * Zwischenablage.
 * @returns {string}
 */
export function altVSequence() {
  const alt = { key: 'Alt', code: 'AltLeft', keyCode: 18 };
  const v = { key: 'v', code: 'KeyV', keyCode: 86, altKey: true };
  return encodeKey({ ...alt, altKey: true }, true)
    + encodeKey(v, true)
    + encodeKey(v, false)
    + encodeKey({ ...alt, altKey: false }, false);
}
