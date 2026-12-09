// startup.js – Start-Handschlag der Seite
// Zweck: Das Terminal entsteht erst, wenn session und config da sind – in beliebiger Reihenfolge, genau einmal
//        (build). Danach gehen neue config an applyConfig. Ausgabe, die vor dem Bau kommt (z. B. nach einem Neuladen
//        der Seite, während Claude läuft), wartet und wird danach in Reihenfolge geschrieben (write). Reines Modul
//        ohne DOM; main.js übergibt die Funktionen. Die Statusleiste folgt jeder session direkt (main.js).
// Stand: 2026-10-20

/** Höchstzahl wartender Zeichen vor dem Bau (UTF-16-Einheiten, etwa 8 MB). */
export const MAX_PENDING_CHARS = 4 * 1024 * 1024;

/**
 * @param {{ build: (session: object, config: object) => void, applyConfig: (config: object) => void,
 *           write: (data: string) => void, dropped?: (chars: number) => void }} actions
 * @param {{ maxPendingChars?: number }} [options]
 */
export function createStartup(actions, { maxPendingChars = MAX_PENDING_CHARS } = {}) {
  let session = null;
  let config = null;
  /** 'waiting' bis zum Bau, dann 'built' oder 'failed'. */
  let state = 'waiting';
  let pending = [];
  let pendingChars = 0;
  let droppedChars = 0;

  function discardPending() {
    pending = [];
    pendingChars = 0;
  }

  function tryBuild() {
    if (state !== 'waiting' || session === null || config === null) return;
    try {
      actions.build(session, config);
    } catch (err) {
      state = 'failed';
      discardPending();
      throw err;
    }
    state = 'built';
    const queued = pending;
    discardPending();
    for (const data of queued) actions.write(data);
    if (droppedChars > 0 && typeof actions.dropped === 'function') actions.dropped(droppedChars);
    droppedChars = 0;
  }

  return {
    get isBuilt() {
      return state === 'built';
    },
    /** Aufbau gescheitert (kein weiterer Versuch). */
    get failed() {
      return state === 'failed';
    },
    /** Zeichen, die auf den Bau warten. */
    get pendingChars() {
      return pendingChars;
    },
    session(info) {
      session = info || {};
      tryBuild();
    },
    config(terminal) {
      config = terminal || {};
      if (state === 'built') actions.applyConfig(config);
      else tryBuild();
    },
    output(data) {
      if (state === 'built') {
        actions.write(data);
        return;
      }
      if (state === 'failed' || typeof data !== 'string') return;
      pending.push(data);
      pendingChars += data.length;
      while (pendingChars > maxPendingChars && pending.length > 0) {
        const oldest = pending.shift();
        pendingChars -= oldest.length;
        droppedChars += oldest.length;
      }
    },
  };
}
