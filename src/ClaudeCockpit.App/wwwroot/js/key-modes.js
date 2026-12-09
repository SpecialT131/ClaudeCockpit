// key-modes.js – Tastatur-Modi, die das Programm im Terminal anfordert
// Zweck: createKeyModes() → { onPrivateMode(mode, enabled), onKittyCsi(prefix, params), get win32(),
//        get kittyFlags(), get alternateScreen(), snapshot(), onHardReset(), reset() } verfolgt den win32-input-mode
//        (CSI ? 9001 h/l; die ConPTY fordert ihn beim Start an) und den Zustand des Kitty-Tastaturprotokolls.
//        privateModesOf(params) zerlegt die Parameter einer CSI-?-Sequenz, wie xterm.js sie dem Handler gibt
//        ((number | number[])[]), in die Modi. Reines Modul ohne DOM (Jint-Tests); terminal.js meldet jede Sequenz
//        CSI ? … h/l und CSI >/</=/? … u hierher.
// Stand: 2026-10-20

/** DECSET/DECRST-Nummer des win32-input-mode. */
export const WIN32_INPUT_MODE = 9001;

/** DECSET-Nummern, mit denen xterm.js in den Alternativbildschirm wechselt. */
export const ALTERNATE_SCREEN_MODES = Object.freeze([47, 1047, 1049]);

/** Höchstzahl der Einträge je Kitty-Stapel (WT KittyStackMaxSize). */
export const KITTY_STACK_LIMIT = 8;

const KITTY_FLAG_MASK = 31;

/**
 * Modi aus den Parametern einer Sequenz CSI ? Pm h bzw. l: jeder Parameter ein Modus, bei Unterparametern
 * (CSI ? 9001:1 h, von xterm.js als Liste geliefert) der erste Wert; alles, was keine ganze Zahl ≥ 0 ist, entfällt.
 * @param {(number | number[])[] | null | undefined} params
 * @returns {number[]}
 */
export function privateModesOf(params) {
  if (!Array.isArray(params)) return [];
  const modes = [];
  for (const param of params) {
    const mode = Array.isArray(param) ? param[0] : param;
    if (Number.isInteger(mode) && mode >= 0) modes.push(mode);
  }
  return modes;
}

/** Wert des Parameters an der Stelle index (Unterparameter: der erste); fehlt er oder ist er ungültig: 0. */
function paramAt(params, index) {
  if (!Array.isArray(params) || index >= params.length) return 0;
  const param = params[index];
  const value = Array.isArray(param) ? param[0] : param;
  return Number.isInteger(value) && value >= 0 ? value : 0;
}

function newScreen() {
  return { flags: 0, stack: [] };
}

/** Zustand der Tastatur-Modi eines Terminals. */
export function createKeyModes() {
  let win32 = false;
  let alternateScreen = false;
  let main = newScreen();
  let alternate = newScreen();
  const active = () => (alternateScreen ? alternate : main);

  function push(screen, flags) {
    if (screen.stack.length >= KITTY_STACK_LIMIT) screen.stack.shift();
    screen.stack.push(screen.flags);
    screen.flags = flags & KITTY_FLAG_MASK;
  }

  function pop(screen, count) {
    if (count >= screen.stack.length) {
      screen.flags = 0;
      screen.stack.length = 0;
    } else {
      screen.flags = screen.stack[screen.stack.length - count];
      screen.stack.length -= count;
    }
  }

  function hardReset() {
    alternateScreen = false;
    main = newScreen();
    alternate = newScreen();
  }

  function set(screen, flags, mode) {
    const bits = flags & KITTY_FLAG_MASK;
    if (mode === 1) screen.flags = bits;
    else if (mode === 2) screen.flags |= bits;
    else if (mode === 3) screen.flags &= ~bits;
  }

  return {
    /** Ein Modus aus CSI ? mode h (enabled = true) bzw. l (false). */
    onPrivateMode(mode, enabled) {
      if (mode === WIN32_INPUT_MODE) {
        win32 = enabled === true;
      } else if (ALTERNATE_SCREEN_MODES.includes(mode)) {
        const on = enabled === true;
        if (on === alternateScreen) return;
        alternateScreen = on;
        alternate = newScreen();
      }
    },
    /**
     * Eine Kitty-Sequenz CSI <prefix> … u (prefix '>', '<', '=' oder '?'; params wie von xterm.js).
     * @returns {string | null} Antwort für die ConPTY (nur bei '?') oder null
     */
    onKittyCsi(prefix, params) {
      const screen = active();
      switch (prefix) {
        case '?':
          return `\u001b[?${screen.flags}u`;
        case '>':
          push(screen, paramAt(params, 0));
          return null;
        case '<':
          pop(screen, paramAt(params, 0) || 1);
          return null;
        case '=':
          set(screen, paramAt(params, 0), paramAt(params, 1) || 1);
          return null;
        default:
          return null;
      }
    },
    /** win32-input-mode angefordert? */
    get win32() {
      return win32;
    },
    /** Kitty-Flags des aktiven Bildschirms (0 = Kitty aus). */
    get kittyFlags() {
      return active().flags;
    },
    /** Alternativbildschirm aktiv? */
    get alternateScreen() {
      return alternateScreen;
    },
    snapshot() {
      return { win32, kittyFlags: active().flags, alternateScreen };
    },
    /**
     * RIS (ESC c): Kitty-Flags und beide Stapel leer, Hauptbildschirm – wie WT AdaptDispatch::HardReset; der
     * win32-input-mode bleibt (die ConPTY fordert ihn direkt nach RIS wieder an).
     */
    onHardReset() {
      hardReset();
    },
    /** Alles aus (Neustart von Claude). */
    reset() {
      win32 = false;
      hardReset();
    },
  };
}
