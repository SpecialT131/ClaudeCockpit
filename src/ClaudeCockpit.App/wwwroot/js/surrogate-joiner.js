// surrogate-joiner.js – hält eine einzelne erste Hälfte eines UTF-16-Ersatzpaars zurück, bis die zweite kommt
// Zweck: createSurrogateJoiner(send) → (data) => void steht zwischen der Glättung der Fokusmeldungen
//        (focus-report-filter.js, die ihre Daten von term.onData bekommt) und bridge.send('input'). Zeichen außerhalb der BMP aus der Emoji-Leiste (Win+.) liefert Chromium
//        als zwei keypress-Ereignisse, je eines je UTF-16-Einheit, und xterm.js gibt jede Einheit einzeln an onData. Einzeln gesendet ersetzte der Host
//        jede Hälfte durch U+FFFD (Json.GetStringOrReplacement), in Claudes Eingabe kam „?“ an.
// Stand: 2026-11-01

const isLeading = unit => unit >= 0xd800 && unit <= 0xdbff;
const isTrailing = unit => unit >= 0xdc00 && unit <= 0xdfff;

/**
 * @param {(data: string) => void} send nimmt Text mit vollständigen Paaren
 * @returns {(data: string) => void}
 */
export function createSurrogateJoiner(send) {
  let pending = '';
  return function sendJoined(data) {
    if (typeof data !== 'string' || data === '') return;
    let text = data;
    if (pending !== '') {
      if (isTrailing(text.charCodeAt(0))) text = pending + text;
      pending = '';
    }
    if (isLeading(text.charCodeAt(text.length - 1))) {
      pending = text.slice(-1);
      text = text.slice(0, -1);
    }
    if (text !== '') send(text);
  };
}
