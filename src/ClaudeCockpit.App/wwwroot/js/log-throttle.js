// log-throttle.js – Grenze für Meldungen der Seite an das Protokoll des Hosts
// Zweck: createLogThrottle() → admit(key, text, now) → Zeile oder null. bridge.js fragt vor jeder log-Nachricht;
//        null = nicht senden. Grund: Fehler der Seite (error, unhandledrejection, CSP) und Fehler in
//        Empfängern der Bridge gehen je als eigene Nachricht an den Host, der jede in die Tagesdatei schreibt; ein Fehler,
//        der sich wiederholt (etwa einmal je Bild im Zeichenablauf von xterm.js), füllte sie ohne Grenze.
//        Reines Modul ohne DOM und ohne Uhr (now kommt als Parameter; Jint-Tests).
// Stand: 2026-12-06

export const LOG_REPEAT_LIMIT = 20;
export const LOG_TOTAL_LIMIT = 100;
export const LOG_WINDOW_MS = 60000;
const MAX_KEYS = 64;

/**
 * @param {{ repeatLimit?: number, totalLimit?: number, windowMs?: number }} [options]
 * @returns {(key: string, text: string, now: number) => string | null}
 */
export function createLogThrottle({
  repeatLimit = LOG_REPEAT_LIMIT, totalLimit = LOG_TOTAL_LIMIT, windowMs = LOG_WINDOW_MS,
} = {}) {
  /** key → { start, count, unreported } (unreported: seit der letzten gesendeten Zeile unterdrückt) */
  const entries = new Map();
  let totalStart = null;
  let total = 0;

  function entryFor(key, now) {
    let entry = entries.get(key);
    if (!entry) {
      entry = { start: now, count: 0, unreported: 0 };
      entries.set(key, entry);
      if (entries.size > MAX_KEYS) entries.delete(entries.keys().next().value);
    } else if (now - entry.start >= windowMs) {
      entry.start = now;
      entry.count = 0;
    }
    return entry;
  }

  return function admit(key, text, now) {
    if (totalStart === null || now - totalStart >= windowMs) {
      totalStart = now;
      total = 0;
    }
    const entry = entryFor(key, now);
    if (entry.count >= repeatLimit || total >= totalLimit) {
      entry.unreported++;
      return null;
    }
    entry.count++;
    total++;
    const notes = [];
    if (entry.unreported > 0) {
      notes.push(`gleiche Meldung davor ${entry.unreported}-mal nicht protokolliert`); // de: Protokoll
      entry.unreported = 0;
    }
    if (entry.count === repeatLimit) {
      notes.push(`weitere gleiche Meldungen werden bis zu ${Math.round(windowMs / 1000)} s lang nicht protokolliert`); // de: Protokoll
    }
    return notes.length > 0 ? `${text} (${notes.join('; ')})` : text;
  };
}
