// key-pipeline.js – Weg einer Taste im Terminal: Zwischenablage, Kitty, win32-input-mode oder xterm.js
// Zweck: createKeyPipeline({ modes, encodeWin32, encodeKitty, isWindowKey, clipboardAction, onClipboard, send })
//        → (ev, keyDown) → boolean entscheidet für jedes keydown/keyup im Terminal, wer die Taste bekommt.
//        toKeyEventHandler(pipeline) macht daraus den Handler für term.attachCustomKeyEventHandler (terminal.js).
//        Reines Modul ohne DOM: alle Abhängigkeiten kommen als Parameter.
// Stand: 2026-11-19

/** Antworten von clipboardAction, die die Taste verbrauchen (nichts an Claude). */
const CLIPBOARD_ACTIONS = new Set(['copy', 'paste', 'deselect', 'select-all']);

/** Tasten ohne Eingabe (Windows Terminal, Terminal::IsInputKey): Umschalt, Strg, Alt (auch links/rechts), Windows, Druck. */
const NON_INPUT_KEY_CODES = new Set([
  0x10, 0x11, 0x12, // VK_SHIFT, VK_CONTROL, VK_MENU (Chromium meldet AltGr als 0x12)
  0xa0, 0xa1, 0xa2, 0xa3, 0xa4, 0xa5, // VK_LSHIFT … VK_RMENU
  0x5b, 0x5c, // VK_LWIN, VK_RWIN
  0x2c, // VK_SNAPSHOT
]);

/** Eine Taste mit Eingabe (nicht Umschalt, Strg, Alt, Windows, Druck). */
export function isInputKey(ev) {
  return !NON_INPUT_KEY_CODES.has(ev.keyCode);
}

function isUserInput(ev, keyDown) {
  return keyDown === true && isInputKey(ev);
}

/**
 * Künstliche Taste als Ereignis: nur die Felder, die Encoder und Pipeline lesen, alle Modifier aus.
 * @param {{ key: string, code: string, keyCode: number }} k
 * @param {boolean} keyDown
 * @param {boolean} [repeat] Wiederholung einer gehaltenen Taste (nur beim Drücken; Diktat-Knopf, encodeHeldKey)
 */
export function syntheticKeyEvent(k, keyDown, repeat = false) {
  return {
    type: keyDown ? 'keydown' : 'keyup',
    key: k.key,
    code: k.code,
    keyCode: k.keyCode,
    shiftKey: false,
    ctrlKey: false,
    altKey: false,
    metaKey: false,
    repeat: keyDown === true && repeat === true,
    isComposing: false,
    getModifierState: () => false,
    preventDefault() {},
  };
}

/**
 * Gehaltene künstliche Taste: `phase` 'down' = Drücken,
 * bei schon gehaltener Taste eine Wiederholung (ev.repeat: Kitty mit Flag 2 kodiert sie als Art 2, ohne Flag 2 und
 * win32 wie ein Drücken – wie eine echte gehaltene Taste durch die Pipeline); 'up' = Loslassen, nur für eine gehaltene
 * Taste. `held` = Menge der ev.code gehaltener Tasten; sie ändert sich nur, wenn kodiert wurde (Drücken) bzw. beim
 * Loslassen. Kodierung wie encodeTyped (Kitty vor win32).
 * @param {{ key: string, code: string, keyCode: number }} k
 * @param {'down' | 'up'} phase
 * @param {Set<string>} held
 * @param {{ modes: object, encodeKitty?: Function, encodeWin32: Function }} deps
 * @returns {string | null} Sequenz; null = nicht kodierbar, Loslassen ohne gehaltene Taste oder unbekannte Phase
 */
export function encodeHeldKey(k, phase, held, deps) {
  if (!k || typeof k.code !== 'string' || !(held instanceof Set)) return null;
  if (phase === 'down') {
    const data = encodeTyped(syntheticKeyEvent(k, true, held.has(k.code)), true, deps);
    if (data !== null) held.add(k.code);
    return data;
  }
  if (phase === 'up') {
    if (!held.has(k.code)) return null;
    held.delete(k.code);
    return encodeTyped(syntheticKeyEvent(k, false), false, deps);
  }
  return null;
}

/** Tasten, deren ev.key ein Name ist, die aber ein Zeichen erzeugen (wie im Encoder). */
const NAMED_CHARACTER_KEYS = new Set(['Enter', 'Tab', 'Backspace', 'Escape']);

/** Ein einzelnes Zeichen (auch ein Surrogatpaar), kein Tastenname. */
function isSingleCharacter(key) {
  if (typeof key !== 'string' || key.length === 0 || key.length > 2) return false;
  return key.length === 1 || key.codePointAt(0) > 0xffff;
}

/** Erzeugt die Taste ein Zeichen? Dann verbraucht sie eine wartende tote Taste. */
function producesCharacter(ev) {
  return isSingleCharacter(ev.key) || NAMED_CHARACTER_KEYS.has(ev.key);
}

/** Text statt Kürzel: ein Zeichen ohne Windows-Taste und ohne Strg oder Alt allein (AltGr, Strg+Alt erzeugen Zeichen). */
function isTextKey(ev) {
  if (!isSingleCharacter(ev.key) || ev.metaKey) return false;
  const altGr = typeof ev.getModifierState === 'function' && ev.getModifierState('AltGraph') === true;
  return altGr || !!ev.ctrlKey === !!ev.altKey;
}

/** Kitty-Flags der Modi; fehlt der Wert (Modi ohne Kitty), gilt 0. */
function kittyFlagsOf(modes) {
  const flags = modes.kittyFlags;
  return Number.isInteger(flags) && flags > 0 ? flags : 0;
}

const isSequence = data => typeof data === 'string' && data !== '';

/**
 * Schritte 4 und 5: Kitty bei Flags ≠ 0 (außer `skipKitty`), sonst bzw. bei leerer Antwort win32-input-mode, wenn an.
 * @param {object} ev Tastenereignis (auch syntheticKeyEvent)
 * @param {boolean} keyDown
 * @param {{ modes: { readonly win32: boolean, readonly kittyFlags?: number },
 *           encodeKitty?: (ev: object, keyDown: boolean, flags: number) => string | null,
 *           encodeWin32: (ev: object, keyDown: boolean) => string | null }} deps
 * @param {boolean} [skipKitty] Loslassen einer von der Zwischenablage verbrauchten Taste
 * @returns {string | null} Sequenz oder null (xterm.js bzw. nichts)
 */
export function encodeTyped(ev, keyDown, { modes, encodeKitty = () => null, encodeWin32 }, skipKitty = false) {
  const kittyFlags = kittyFlagsOf(modes);
  let data = kittyFlags !== 0 && !skipKitty ? encodeKitty(ev, keyDown, kittyFlags) : null;
  if (!isSequence(data)) data = modes.win32 ? encodeWin32(ev, keyDown) : null;
  return isSequence(data) ? data : null;
}

/**
 * @param {{
 *   modes: { readonly win32: boolean, readonly kittyFlags?: number },
 *   encodeWin32: (ev: KeyboardEvent, keyDown: boolean) => string | null,
 *   encodeKitty?: (ev: KeyboardEvent, keyDown: boolean, flags: number) => string | null,
 *   isWindowKey?: (ev: KeyboardEvent) => boolean,
 *   clipboardAction: (ev: KeyboardEvent, keyDown: boolean) => 'copy' | 'paste' | 'deselect' | 'select-all' | 'pass',
 *   onClipboard: (action: 'copy' | 'paste' | 'deselect' | 'select-all') => void,
 *   send: (data: string, userInput: boolean) => void,
 * }} deps
 * @returns {((ev: KeyboardEvent, keyDown: boolean) => boolean) & { keyPress: (ev: KeyboardEvent) => boolean }}
 *   false = behandelt (xterm.js tut nichts); keyPress für keypress
 */
export function createKeyPipeline({
  modes, encodeWin32, encodeKitty = () => null, isWindowKey = () => false, clipboardAction, onClipboard, send,
}) {
  let deadKeyPending = false;
  /** ev.code der Tasten, deren keydown nach einer toten Taste an xterm.js ging (Schritt 3). */
  const composedCodes = new Set();
  /** ev.code der Tasten, deren keydown die Zwischenablage verbraucht hat (Schritt 1). */
  const consumedCodes = new Set();
  /** Zurückgehaltenes Enter nach einer toten Taste: { code, data, userInput } oder null. */
  let pendingEnter = null;
  function flushPendingEnter() {
    const pending = pendingEnter;
    pendingEnter = null;
    send(pending.data, pending.userInput);
  }
  function handleKey(ev, keyDown) {
    const composes = keyDown && deadKeyPending && isTextKey(ev);
    const deadKeyEnter = keyDown && deadKeyPending && ev.key === 'Enter' && !ev.ctrlKey && !ev.altKey && !ev.metaKey;
    if (keyDown) {
      if (ev.key === 'Dead') deadKeyPending = true;
      else if (producesCharacter(ev)) deadKeyPending = false;
    }
    if (keyDown && isWindowKey(ev) === true) {
      consumedCodes.add(ev.code);
      ev.preventDefault();
      return false;
    }
    const action = clipboardAction(ev, keyDown);
    if (CLIPBOARD_ACTIONS.has(action)) {
      if (keyDown) consumedCodes.add(ev.code);
      ev.preventDefault();
      onClipboard(action);
      return false;
    }
    let releaseOfConsumed = false;
    if (keyDown) consumedCodes.delete(ev.code);
    else releaseOfConsumed = consumedCodes.delete(ev.code);
    const kittyFlags = kittyFlagsOf(modes);
    if (!modes.win32 && kittyFlags === 0) return true;
    if (composes) {
      composedCodes.add(ev.code);
      return true;
    }
    if (!keyDown && pendingEnter !== null && pendingEnter.code === ev.code) flushPendingEnter();
    const releaseAfterComposition = !keyDown && composedCodes.delete(ev.code);
    const data = encodeTyped(ev, keyDown, { modes, encodeKitty, encodeWin32 }, releaseOfConsumed);
    if (data === null) return true;
    if (releaseAfterComposition) {
      send(data, false);
      return true;
    }
    if (deadKeyEnter) {
      composedCodes.add(ev.code);
      pendingEnter = { code: ev.code, data, userInput: isUserInput(ev, keyDown) };
      return false;
    }
    ev.preventDefault();
    send(data, isUserInput(ev, keyDown));
    return false;
  }
  handleKey.keyPress = function keyPress(ev) {
    if (pendingEnter === null || ev.key !== 'Enter') return true;
    ev.preventDefault();
    flushPendingEnter();
    return false;
  };
  return handleKey;
}

/**
 * Handler für term.attachCustomKeyEventHandler: keydown und keyup gehen an die Pipeline, keypress an
 * pipeline.keyPress, sonst behandelt xterm.js das keypress. Nach einem
 * behandelten keydown kommt kein keypress, weil die Pipeline preventDefault ruft.
 * @param {((ev: KeyboardEvent, keyDown: boolean) => boolean) & { keyPress?: (ev: KeyboardEvent) => boolean }} pipeline
 * @returns {(ev: KeyboardEvent) => boolean}
 */
export function toKeyEventHandler(pipeline) {
  return ev => {
    if (ev.type === 'keydown') return pipeline(ev, true);
    if (ev.type === 'keyup') return pipeline(ev, false);
    if (ev.type === 'keypress' && typeof pipeline.keyPress === 'function') return pipeline.keyPress(ev);
    return true;
  };
}
