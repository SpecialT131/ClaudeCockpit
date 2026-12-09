// osc.js – Auswertung der OSC-Folgen 9, 777, 52 und 7501
// Zweck: parseOsc9, parseOsc777 und parseOsc52 machen aus den Daten, die xterm.js einem OSC-Handler gibt (alles nach
//        „<Nummer>;“), eine Nachricht für den Host (notify, progress, clipboard-write) oder null (nichts tun).
//        osc7501Action sagt für OSC 7501, ob die Seite antwortet (OSC7501_REPLY) und was roh als program-status an
//        den Host geht; isOsc7501Query erkennt die Abfrage.
//        decodeBase64Utf8 dekodiert Base64 zu Text ohne atob/TextDecoder (Jint kennt beide nicht).
//        Reines Modul ohne DOM; terminal.js registriert die Handler (term.parser.registerOscHandler).
// Stand: 2026-11-03

const UINT = /^\d+$/;
const CONEMU_COMMAND = /^(\d+)(?:;|$)/;
const MAX_PROGRESS_STATE = 4;
const MAX_PROGRESS_VALUE = 100;

/** Feld einer ConEmu-Folge: leer/fehlend → 0, vorzeichenlose Dezimalzahl → Wert, sonst null. */
function uintField(field) {
  if (field === undefined || field === '') return 0;
  return UINT.test(field) ? Number(field) : null;
}

/**
 * OSC 9: Hinweis oder Fortschritt.
 * @param {string} data alles nach „9;“
 * @returns {{ kind: 'notify', body: string } | { kind: 'progress', state: number, value: number } | null}
 */
export function parseOsc9(data) {
  if (typeof data !== 'string' || data === '') return null;
  const command = CONEMU_COMMAND.exec(data);
  if (!command) return { kind: 'notify', body: data };
  if (command[1] !== '4') return null;
  const parts = data.split(';');
  const state = uintField(parts[1]);
  const value = uintField(parts[2]);
  if (state === null || value === null || state > MAX_PROGRESS_STATE) return null;
  return { kind: 'progress', state, value: Math.min(value, MAX_PROGRESS_VALUE) };
}

/**
 * OSC 777: nur „notify;Titel;Text“.
 * @param {string} data alles nach „777;“
 * @returns {{ title: string, body: string } | null}
 */
export function parseOsc777(data) {
  if (typeof data !== 'string' || !data.startsWith('notify;')) return null;
  const rest = data.slice('notify;'.length);
  const split = rest.indexOf(';');
  const title = split < 0 ? rest : rest.slice(0, split);
  const body = split < 0 ? '' : rest.slice(split + 1);
  return title === '' && body === '' ? null : { title, body };
}

/**
 * OSC 52: Zwischenablage schreiben (nie lesen).
 * @param {string} data alles nach „52;“, also „Pc;Pd“
 * @returns {{ text: string } | null}
 */
export function parseOsc52(data) {
  if (typeof data !== 'string') return null;
  const split = data.indexOf(';');
  if (split < 0) return null;
  const payload = data.slice(split + 1);
  if (payload === '?') return null;
  const text = decodeBase64Utf8(payload);
  return text ? { text } : null;
}

const BASE64_ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
const BASE64_VALUES = (() => {
  const values = new Map();
  for (let i = 0; i < BASE64_ALPHABET.length; i++) values.set(BASE64_ALPHABET[i], i);
  return values;
})();
const ASCII_WHITESPACE = /[\t\n\f\r ]/g;

/** Base64 → Bytes wie atob (forgiving-base64 decode); ungültig → null. */
function decodeBase64(text) {
  let data = text.replace(ASCII_WHITESPACE, '');
  if (data.length % 4 === 0) {
    if (data.endsWith('==')) data = data.slice(0, -2);
    else if (data.endsWith('=')) data = data.slice(0, -1);
  }
  if (data.length % 4 === 1) return null;
  const bytes = [];
  let buffer = 0;
  let bits = 0;
  for (let i = 0; i < data.length; i++) {
    const value = BASE64_VALUES.get(data[i]);
    if (value === undefined) return null;
    buffer = ((buffer << 6) | value) & 0xffffff;
    bits += 6;
    if (bits >= 8) {
      bits -= 8;
      bytes.push((buffer >> bits) & 0xff);
    }
  }
  return bytes;
}

/** Bytes → Text, streng nach UTF-8 (RFC 3629); ungültig → null. */
function decodeUtf8(bytes) {
  const units = [];
  let out = '';
  const flush = () => {
    out += String.fromCharCode.apply(null, units);
    units.length = 0;
  };
  for (let i = 0; i < bytes.length;) {
    const b0 = bytes[i];
    let length;
    let codePoint;
    let min;
    let max = 0xbf;
    if (b0 < 0x80) {
      length = 1;
      codePoint = b0;
    } else if (b0 >= 0xc2 && b0 <= 0xdf) {
      length = 2;
      codePoint = b0 & 0x1f;
    } else if (b0 >= 0xe0 && b0 <= 0xef) {
      length = 3;
      codePoint = b0 & 0x0f;
    } else if (b0 >= 0xf0 && b0 <= 0xf4) {
      length = 4;
      codePoint = b0 & 0x07;
    } else {
      return null;
    }
    // Erlaubter Bereich des zweiten Bytes (RFC 3629, Abschnitt 4): keine überlangen Formen, keine Ersatzzeichen,
    // nichts über U+10FFFF.
    min = b0 === 0xe0 ? 0xa0 : b0 === 0xf0 ? 0x90 : 0x80;
    if (b0 === 0xed) max = 0x9f;
    else if (b0 === 0xf4) max = 0x8f;
    if (i + length > bytes.length) return null;
    for (let k = 1; k < length; k++) {
      const b = bytes[i + k];
      const low = k === 1 ? min : 0x80;
      const high = k === 1 ? max : 0xbf;
      if (b < low || b > high) return null;
      codePoint = (codePoint << 6) | (b & 0x3f);
    }
    if (codePoint > 0xffff) {
      const offset = codePoint - 0x10000;
      units.push(0xd800 + (offset >> 10), 0xdc00 + (offset & 0x3ff));
    } else {
      units.push(codePoint);
    }
    if (units.length >= 4096) flush();
    i += length;
  }
  flush();
  return out;
}

/**
 * Base64 (wie atob) → UTF-8-Text.
 * @param {string} text
 * @returns {string | null} null bei ungültigem Base64 oder UTF-8
 */
export function decodeBase64Utf8(text) {
  if (typeof text !== 'string') return null;
  const bytes = decodeBase64(text);
  return bytes === null ? null : decodeUtf8(bytes);
}

/**
 * Feste Antwort des Cockpits auf Claudes Abfrage OSC 7501 ; ?. Geht als input an die ConPTY; nichts darin stammt aus der Abfrage.
 */
export const OSC7501_REPLY = '\x1b]7501;?:states=idle,working,done,blocked,error:kinds=permission,question,auth\x1b\\';

/** Höchstlänge einer weitergereichten Meldung in UTF-16-Einheiten (wie ProgramStatus.MaxDataLength im Host). */
const OSC7501_MAX_DATA = 4096;

/**
 * Ist das eine Abfrage nach OSC 7501 (Daten beginnen mit „?“)?
 * @param {string} data alles nach „7501;“
 * @returns {boolean}
 */
export function isOsc7501Query(data) {
  return typeof data === 'string' && data.startsWith('?');
}

/**
 * OSC 7501: Was tut die Seite mit einer Folge?
 * Abfrage („?“ am Anfang, auch mit Zusatz) → antworten, wenn die Einstellung an ist; nie weiterreichen.
 * Jede andere Meldung mit 1–4096 Zeichen → roh an den Host, unabhängig von der Einstellung (eine laufende Sitzung,
 * der das Cockpit geantwortet hat, meldet weiter); leer oder länger → nichts.
 * @param {string} data alles nach „7501;“
 * @param {boolean} enabled terminal.programStatus der aktuellen Konfiguration
 * @returns {{ reply: boolean, forward: string | null }}
 */
export function osc7501Action(data, enabled) {
  if (isOsc7501Query(data)) return { reply: enabled === true, forward: null };
  const forward = typeof data === 'string' && data.length > 0 && data.length <= OSC7501_MAX_DATA ? data : null;
  return { reply: false, forward };
}
