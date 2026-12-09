// layout-map.js – Tabelle des aktiven Tastaturlayouts über die Keyboard Map API
// Zweck: requestLayoutMap(keyboard, onMap, onError) fragt navigator.keyboard.getLayoutMap() ab (nur lesend) und gibt
//        die Tabelle (code → Zeichen ohne Modifier) an onMap; terminal.js reicht sie an encodeKitty weiter
//        (unverschobene Taste mit Umschalt). Reines Modul: keyboard kommt als Parameter (Jint-Tests).
// Stand: 2026-12-06

/**
 * @param {{ getLayoutMap?: () => PromiseLike<Map<string, string>> } | null | undefined} keyboard navigator.keyboard
 * @param {(map: Map<string, string>) => void} onMap
 * @param {(err: unknown) => void} onError
 * @returns {boolean} true = Abfrage läuft
 */
export function requestLayoutMap(keyboard, onMap, onError) {
  if (!keyboard || typeof keyboard.getLayoutMap !== 'function') return false;
  let request;
  try {
    request = keyboard.getLayoutMap();
  } catch (err) {
    onError(err);
    return false;
  }
  if (!request || typeof request.then !== 'function') {
    onError(new TypeError('getLayoutMap lieferte kein Promise.')); // de: Programmierfehler
    return false;
  }
  request.then(onMap, onError);
  return true;
}
