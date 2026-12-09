// kitty-input.js – Encoder für das Kitty-Tastaturprotokoll wie Windows Terminal 1.25
// Zweck: encodeKitty(ev, keyDown, flags, layout) kodiert ein keydown/keyup für Programme, die mit CSI > flags u bzw.
//        CSI = flags ; mode u das Kitty-Protokoll eingeschaltet haben (Zustand in key-modes.js). Die ConPTY erzeugt
//        selbst keine Kitty-Sequenzen und reicht sie unverändert durch; in Windows Terminal
//        kodiert deshalb das Terminal, mit Vorrang vor dem win32-input-mode (key-pipeline.js).
//        kittyAltVSequence(flags) liefert Alt+V für „Bild einfügen“.
//        Reines Modul ohne DOM (Jint-Tests); die Layout-Tabelle kommt als Parameter.
// Stand: 2026-10-20
import { scanCodeOf } from './scancodes.js';

/** Kitty-Flags. */
export const KITTY_FLAGS = Object.freeze({
  DISAMBIGUATE: 1,
  REPORT_EVENT_TYPES: 2,
  REPORT_ALTERNATE_KEYS: 4,
  REPORT_ALL_KEYS: 8,
  REPORT_TEXT: 16,
  ALL: 31,
});

const F = KITTY_FLAGS;
const CSI = '\u001b[';
const ESC = '\u001b';
const INVALID = 0x110000;
const TEXT_KEY = 0; // WT KittyKeyCodeTextSentinel: keine Funktionstaste
const LEGACY_KEY = 1; // WT KittyKeyCodeLegacySentinel: klassische Kodierung (_encodeRegular)
const KP_0 = 57399;
const KP_BEGIN = 57427;
const MOD_SHIFT = 1;
const MOD_ALT = 2;
const MOD_CTRL = 4;
const MOD_CAPS_LOCK = 64;
const MOD_NUM_LOCK = 128;

const has = (object, key) => typeof key === 'string' && Object.prototype.hasOwnProperty.call(object, key);

/** Vk → Kitty-Code (WT _getKittyFunctionalKeyCode, Tabelle „lut“). */
const FUNCTIONAL_KEYS = new Map([
  [0x14, 57358], [0x91, 57359], [0x90, 57360], [0x2c, 57361], [0x13, 57362], [0x5d, 57363], // Sperr-, Druck-, Pause-, Menütaste
  [0x70, LEGACY_KEY], [0x71, LEGACY_KEY], [0x72, LEGACY_KEY], [0x73, LEGACY_KEY], [0x74, LEGACY_KEY], [0x75, LEGACY_KEY],
  [0x76, LEGACY_KEY], [0x77, LEGACY_KEY], [0x78, LEGACY_KEY], [0x79, LEGACY_KEY], [0x7a, LEGACY_KEY], [0x7b, LEGACY_KEY], // F1–F12
  [0x7c, 57376], [0x7d, 57377], [0x7e, 57378], [0x7f, 57379], [0x80, 57380], [0x81, 57381], [0x82, 57382], [0x83, 57383],
  [0x84, 57384], [0x85, 57385], [0x86, 57386], [0x87, 57387], // F13–F24
  [0x60, 57399], [0x61, 57400], [0x62, 57401], [0x63, 57402], [0x64, 57403], [0x65, 57404], [0x66, 57405], [0x67, 57406],
  [0x68, 57407], [0x69, 57408], // KP_0–KP_9
  [0x6e, 57409], [0x6f, 57410], [0x6a, 57411], [0x6d, 57412], [0x6b, 57413], [0x0d, 57414], [0x6c, 57416], // KP-Rechenzeichen, KP_ENTER
  [0x25, 57417], [0x27, 57418], [0x26, 57419], [0x28, 57420], [0x21, 57421], [0x22, 57422], [0x24, 57423], [0x23, 57424],
  [0x2d, 57425], [0x2e, 57426], [0x0c, LEGACY_KEY], // Ziffernblock ohne NumLock (nicht erweitert)
  [0xb3, 57430], [0xb2, 57432], [0xb0, 57435], [0xb1, 57436], [0xae, 57438], [0xaf, 57439], [0xad, 57440], // Medien
  [0xa0, 57441], [0xa2, 57442], [0xa4, 57443], [0x5b, 57444], [0xa1, 57447], [0xa3, 57448], [0xa5, 57449], [0x5c, 57450],
]);

/** Kitty-Code einer Taste; 0 = Texttaste, 1 = klassisch (Pfeile, F1–F12, Pos1 …). */
function functionalKeyCode(vk, scanCode, extended) {
  let key = vk;
  switch (vk) {
    case 0x1b: return 27; // ESCAPE
    case 0x0d: return extended ? 57414 : 13; // KP_ENTER : ENTER
    case 0x09: return 9; // TAB
    case 0x08: return 127; // BACKSPACE
    case 0x25: case 0x26: case 0x27: case 0x28: case 0x21: case 0x22: case 0x24: case 0x23: case 0x2d: case 0x2e:
      if (extended) return LEGACY_KEY; // nicht Ziffernblock
      break;
    case 0x10: key = scanCode === 0x36 ? 0xa1 : 0xa0; break; // VK_SHIFT → rechts/links nach Scan-Code
    case 0x11: key = extended ? 0xa3 : 0xa2; break; // VK_CONTROL
    case 0x12: key = extended ? 0xa5 : 0xa4; break; // VK_MENU
    default: break;
  }
  return FUNCTIONAL_KEYS.get(key & 0xff) ?? TEXT_KEY;
}

/** Steuerzeichen und Privatbereich (WT isKittyFunctionalKey). */
function isKittyFunctionalKey(cp) {
  return (cp > LEGACY_KEY && cp <= 0x1f) || (cp >= 0x7f && cp <= 0x9f) || (cp >= 0xe000 && cp <= 0xf8ff);
}

/** Text ohne Steuerzeichen (WT isKittyValidText). */
function isKittyValidText(cp) {
  return (cp > 0x1f && cp < 0x7f) || (cp > 0x9f && cp < INVALID);
}

/** Unverschobene Zeichen des US-Layouts je ev.code (Basistaste, Flag 4). IntlBackslash: VK_OEM_102 → „\“ (Annahme). */
const US_BASE_CHARS = (() => {
  const chars = {
    Backquote: '`', Minus: '-', Equal: '=', BracketLeft: '[', BracketRight: ']', Backslash: '\\', Semicolon: ';',
    Quote: '\'', Comma: ',', Period: '.', Slash: '/', Space: ' ', IntlBackslash: '\\',
  };
  for (let d = 0; d <= 9; d++) chars['Digit' + d] = String(d);
  for (let c = 0x61; c <= 0x7a; c++) chars['Key' + String.fromCharCode(c - 0x20)] = String.fromCharCode(c);
  return Object.freeze(chars);
})();

/**
 * VK des Ziffernblocks im US-Layout: WT nimmt MapVirtualKeyExW(Scan-Code ohne E0, MAPVK_VSC_TO_VK_EX, US)
 * (getKittyUSBaseKey), gemessen 2026-10-20: die Ziffern ohne NumLock-VK (0x4F → VK_END), 0x37 → VK_MULTIPLY,
 * 0x4A/0x4E → VK_SUBTRACT/VK_ADD, 0x1C → VK_RETURN.
 */
const NUMPAD_US_VK = Object.freeze({
  Numpad0: 0x2d, Numpad1: 0x23, Numpad2: 0x28, Numpad3: 0x22, Numpad4: 0x25, Numpad5: 0x0c, Numpad6: 0x27,
  Numpad7: 0x24, Numpad8: 0x26, Numpad9: 0x21, NumpadDecimal: 0x2e, NumpadMultiply: 0x6a, NumpadSubtract: 0x6d,
  NumpadAdd: 0x6b, NumpadEnter: 0x0d,
});

/**
 * Ziffernblock-Tasten, deren Scan-Code im US-Layout auf eine Texttaste fällt: Ziffernblock-/ hat 0x35 (mit E0),
 * ohne E0 ist das die /-Taste (MapVirtualKeyEx → VK_OEM_2, gemessen 2026-10-20) → Basistaste „/“ 47 wie in WT.
 */
const NUMPAD_US_TEXT = Object.freeze({ NumpadDivide: '/' });

/** Vk der F-Tasten F5–F20 → DECFNK-Nummer (WT _encodeRegular). */
const F5_TO_F20 = [15, 17, 18, 19, 20, 21, 23, 24, 25, 26, 28, 29, 31, 32, 33, 34];

function modifierState(ev, name) {
  return typeof ev.getModifierState === 'function' && ev.getModifierState(name) === true;
}

/** Codepunkt, wenn der Text genau ein Zeichen ist (auch ein Surrogatpaar), sonst INVALID. */
function singleCodePoint(text) {
  if (typeof text !== 'string' || text.length === 0 || text.length > 2) return INVALID;
  const cp = text.codePointAt(0);
  return (cp > 0xffff ? 2 : 1) === text.length ? cp : INVALID;
}

function lowerCodePoint(text) {
  return typeof text === 'string' ? singleCodePoint(text.toLowerCase()) : INVALID;
}

function isCased(text) {
  return typeof text === 'string' && text.toLowerCase() !== text.toUpperCase();
}

/**
 * Zeichen der Taste ohne Modifier aus der Layout-Tabelle (Map-artig: get(code)) oder undefined. KeyboardLayoutMap.get
 * liest nur (wirft nicht); Fehler beim Holen der Tabelle fängt layout-map.js ab.
 */
function layoutChar(layout, code) {
  if (!layout || typeof layout.get !== 'function' || typeof code !== 'string') return undefined;
  const value = layout.get(code);
  return typeof value === 'string' && value !== '' ? value : undefined;
}

/** AltGr-Zeichen: druckbares Zeichen mit AltGraph bzw. Strg+Alt, das nicht das Zeichen der Taste selbst ist. */
function isAltGrText(ev, layout) {
  const cp = singleCodePoint(ev.key);
  if (cp >= INVALID || cp <= 0x20 || cp === 0x7f) return false;
  if (!modifierState(ev, 'AltGraph') && !(ev.ctrlKey && ev.altKey)) return false;
  const own = layoutChar(layout, ev.code) ?? (has(US_BASE_CHARS, ev.code) ? US_BASE_CHARS[ev.code] : undefined);
  return own === undefined || ev.key.toLowerCase() !== own.toLowerCase();
}

/** Code einer Texttaste: Kleinbuchstabe der unverschobenen Taste im aktiven Layout (WT getKittyBaseKey). */
function baseKey(ev, layout, altGr) {
  if (!ev.shiftKey || altGr) return lowerCodePoint(ev.key);
  // Die Leertaste fehlt in getLayoutMap() („writing system keys“); sie ist in jedem Layout „ “.
  const plain = layoutChar(layout, ev.code) ?? (ev.code === 'Space' ? ' ' : undefined);
  if (plain !== undefined) return lowerCodePoint(plain);
  return isCased(ev.key) ? lowerCodePoint(ev.key) : INVALID;
}

/** Verschobene Taste (WT getKittyShiftedKey: mit Umschalt, ohne CapsLock). */
function shiftedKey(ev) {
  if (typeof ev.key !== 'string') return INVALID;
  const upper = ev.key.toUpperCase();
  return singleCodePoint(singleCodePoint(upper) < INVALID ? upper : ev.key);
}

/** Basistaste im US-Layout (WT getKittyUSBaseKey). */
function usBaseKey(code, vk, scanCode, extended) {
  if (!scanCode) return INVALID;
  if (has(US_BASE_CHARS, code)) return US_BASE_CHARS[code].codePointAt(0);
  if (has(NUMPAD_US_TEXT, code)) return NUMPAD_US_TEXT[code].codePointAt(0);
  const usVk = has(NUMPAD_US_VK, code) ? NUMPAD_US_VK[code] : vk;
  const key = functionalKeyCode(usVk, scanCode, extended);
  return key === TEXT_KEY || key === LEGACY_KEY ? INVALID : key;
}

/** CSI-Sequenz wie WT _formatEncodingHelper: CSI code[:verschoben[:Basis]] [; modifier[:art] [; text]] final. */
function formatCsi({ keyCode = 0, shifted = 0, base = 0, text = 0, mods = 0, eventType = 0, final }) {
  let modifier = mods;
  let code = keyCode;
  if (modifier || eventType) {
    modifier += 1; // „the modifier value is encoded as […] 1 + actual modifiers“
    code = Math.max(code, 1);
  }
  let seq = CSI;
  if (code) seq += code;
  if (shifted || base) {
    seq += ':';
    if (shifted) seq += shifted;
    if (base) seq += ':' + base;
  }
  if (modifier || text) {
    seq += ';';
    if (modifier) {
      seq += modifier;
      if (eventType) seq += ':' + eventType;
    }
    if (text) seq += ';' + text;
  }
  return seq + final;
}

/** Klassische Kodierung mit Kitty (WT _encodeRegular mit kitty = true); null = Text/Altkodierung über win32. */
function encodeRegular(vk, { ctrl, alt, shift, mods, eventType }) {
  let final = '';
  let keyCode = 0;
  let plain = '';
  let altPrefix = false;
  switch (vk) {
    case 0x08: altPrefix = true; plain = ctrl ? '\b' : '\u007f'; break; // DECBKM aus
    case 0x09: altPrefix = true; plain = shift ? CSI + 'Z' : '\t'; break;
    case 0x0d: altPrefix = true; plain = ctrl ? '\n' : '\r'; break; // LNM aus
    case 0x13: plain = '\u001a'; break; // Pause → ^Z
    case 0x70: case 0x71: case 0x73: final = 'PQRS'[vk - 0x70]; break; // F1, F2, F4
    case 0x72: final = '~'; keyCode = 13; break; // F3 (Kitty: CSI R kollidiert mit der Cursor-Positionsmeldung)
    case 0x25: case 0x26: case 0x27: case 0x28: final = 'DACB'[vk - 0x25]; break;
    case 0x0c: final = 'E'; break;
    case 0x24: final = 'H'; break;
    case 0x23: final = 'F'; break;
    case 0x2d: case 0x2e: final = '~'; keyCode = 2 + (vk - 0x2d); break;
    case 0x21: case 0x22: final = '~'; keyCode = 5 + (vk - 0x21); break;
    default:
      if (vk >= 0x74 && vk <= 0x83) {
        final = '~';
        keyCode = F5_TO_F20[vk - 0x74];
      }
      break;
  }
  const prefix = altPrefix && alt ? ESC : '';
  if (final) return prefix + formatCsi({ keyCode, mods, eventType, final });
  if (plain) return prefix + plain;
  return null;
}

/**
 * Kodiert ein Tastenereignis nach dem Kitty-Protokoll.
 * @param {{ key: string, code: string, keyCode: number, shiftKey: boolean, ctrlKey: boolean, altKey: boolean,
 *           repeat: boolean, isComposing: boolean, getModifierState: (name: string) => boolean }} ev
 * @param {boolean} keyDown true für keydown, false für keyup
 * @param {number} flags aktuelle Kitty-Flags (key-modes.js kittyFlags)
 * @param {{ get(code: string): string | undefined } | null} [layout] Zeichen je ev.code ohne Modifier im aktiven
 *        Layout (navigator.keyboard.getLayoutMap()); fehlt sie, gelten nur Buchstaben und Tasten ohne Umschalt
 * @returns {string | null} Sequenz oder null (Text/Altkodierung/nichts: der win32-input-Weg)
 */
export function encodeKitty(ev, keyDown, flags, layout) {
  const f = Number.isInteger(flags) ? flags & F.ALL : 0;
  if (!ev || (f & (F.DISAMBIGUATE | F.REPORT_EVENT_TYPES | F.REPORT_ALL_KEYS)) === 0) return null;
  if (ev.isComposing || ev.keyCode === 229 || ev.key === 'Dead') return null;
  const vk = Number.isInteger(ev.keyCode) && ev.keyCode > 0 && ev.keyCode <= 0xff ? ev.keyCode : 0;
  if (vk === 0 || vk === 0xe7) return null; // unbekannt bzw. VK_PACKET: Zeichen (WT _makeCharOutput)
  const down = keyDown === true;
  const repeat = down && ev.repeat === true;
  const modifierKey = (vk >= 0x10 && vk <= 0x12) || (vk >= 0xa0 && vk <= 0xa5);
  // Alt + Ziffernblock-Ziffer setzt Windows zu einem Zeichen zusammen (WT: „we should ignore these keys“).
  if (down && vk >= 0x60 && vk <= 0x69 && ev.altKey && !ev.ctrlKey && !modifierState(ev, 'AltGraph')) return null;
  if (repeat && modifierKey) return null; // „Suppress modifier key events at all times“
  if (modifierKey && !(f & F.REPORT_ALL_KEYS)) return null;
  const { sc, extended } = scanCodeOf(ev.code);
  if (!down) {
    if (!(f & F.REPORT_EVENT_TYPES)) return null; // „Normally only key press events are reported“
    // „The Enter, Tab and Backspace keys will not have release events unless Report all keys as escape codes“
    if (!(f & F.REPORT_ALL_KEYS) && ((vk === 0x0d && !extended) || vk === 0x09 || vk === 0x08)) return null;
  }

  const altGr = isAltGrText(ev, layout);
  const ctrl = !!ev.ctrlKey && !altGr;
  const alt = !!ev.altKey && !altGr;
  const shift = !!ev.shiftKey;
  let mods = (shift ? MOD_SHIFT : 0) | (alt ? MOD_ALT : 0) | (ctrl ? MOD_CTRL : 0);
  const fk = functionalKeyCode(vk, sc, extended);
  const textKey = fk === TEXT_KEY;
  const enc = { keyCode: 0, shifted: 0, base: 0, text: 0, eventType: 0, final: '' };

  // Flag 1: Esc, Enter/Tab/Backspace mit Modifier und alle Ziffernblock-Tasten als CSI u.
  if ((f & F.DISAMBIGUATE) && fk > LEGACY_KEY
    && (fk === 27 || (fk <= 127 && mods !== 0) || (fk >= KP_0 && fk <= KP_BEGIN))) {
    enc.keyCode = fk;
    enc.final = 'u';
  }
  // Flag 2: Wiederholung und Loslassen.
  if (f & F.REPORT_EVENT_TYPES) {
    if (!down) enc.eventType = 3;
    else if (repeat) enc.eventType = 2;
  }
  // Flag 8, Texttaste mit mehr als Umschalt (Flag 1) oder Loslassen: CSI u mit dem Code der Taste.
  if ((f & F.REPORT_ALL_KEYS) || ((f & F.DISAMBIGUATE) && textKey && mods > MOD_SHIFT) || enc.eventType === 3) {
    if (isKittyFunctionalKey(fk)) {
      enc.keyCode = fk;
      enc.final = 'u';
    } else if (textKey) {
      const cp = baseKey(ev, layout, altGr);
      if (cp < INVALID) {
        enc.keyCode = cp;
        enc.final = 'u';
      }
    }
    // Flag 16: Text der Taste (nicht beim Loslassen; mit Strg erzeugt Windows ein Steuerzeichen).
    if ((f & F.REPORT_TEXT) && enc.eventType !== 3) {
      const text = ctrl ? INVALID : singleCodePoint(ev.key);
      if (isKittyValidText(text)) enc.text = text;
    }
  }
  // Flag 4: verschobene Taste und Basistaste, nur bei Escape-Codes aus den anderen Flags.
  if ((f & F.REPORT_ALTERNATE_KEYS) && enc.keyCode) {
    if (textKey && shift) {
      const cp = shiftedKey(ev);
      if (cp < INVALID) enc.shifted = cp;
    }
    const cp = usBaseKey(ev.code, vk, sc, extended);
    if (cp < INVALID && cp !== enc.keyCode) enc.base = cp;
  }
  // Sperrtasten nur bei Funktionstasten mit CSI u oder mit Flag 8.
  if (isKittyFunctionalKey(enc.keyCode) || (f & F.REPORT_ALL_KEYS)) {
    if (modifierState(ev, 'CapsLock')) mods |= MOD_CAPS_LOCK;
    if (modifierState(ev, 'NumLock')) mods |= MOD_NUM_LOCK;
  }

  if (enc.final) return formatCsi({ ...enc, mods });
  return encodeRegular(vk, { ctrl, alt, shift, mods, eventType: enc.eventType });
}

/**
 * Alt+V gedrückt und losgelassen als Kitty-Sequenzen: Alt ↓, V ↓, V ↑, Alt ↑,
 * soweit die Flags sie melden. Nur mit Flag 1 oder 8 (sonst kodierte WT V klassisch); leer → der Aufrufer schickt
 * Alt+V über den win32-input-mode (win32-input.js altVSequence).
 * @param {number} flags aktuelle Kitty-Flags
 * @returns {string}
 */
export function kittyAltVSequence(flags) {
  const f = Number.isInteger(flags) ? flags & F.ALL : 0;
  if ((f & (F.DISAMBIGUATE | F.REPORT_ALL_KEYS)) === 0) return '';
  const alt = { key: 'Alt', code: 'AltLeft', keyCode: 0x12 };
  const v = { key: 'v', code: 'KeyV', keyCode: 0x56, altKey: true };
  return [[{ ...alt, altKey: true }, true], [v, true], [v, false], [{ ...alt, altKey: false }, false]]
    .map(([ev, keyDown]) => encodeKitty(ev, keyDown, f) ?? '')
    .join('');
}
