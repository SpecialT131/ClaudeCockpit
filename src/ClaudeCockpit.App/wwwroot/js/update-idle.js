// update-idle.js – meldet dem Host, ob in diesem Fenster Ruhe herrscht
// Zweck: Das Warten auf „Wenn alle fertig sind“ (Phase waitingIdle) installiert erst, wenn kein Fenster mehr benutzt wird. Der
//        Host sieht Claudes Bildschirm nicht und nicht, ob jemand tippt; die Seite meldet deshalb alle 5 s update-idle-facts
//        { promptEmpty, lastInputAt }: promptEmpty = Eingabezeile leer (true), nicht leer oder gesperrt (false), keine
//        Eingabezeile in diesem Fenster (null, Zentrale); lastInputAt = Unix-Millisekunden der letzten Eingabe oder null.
// Stand: 2026-12-17

export const IDLE_TICK_MS = 5000;

export function createUpdateIdleReporter({ send, now, readLock, hasPrompt, setTimer, clearTimer }) {
  let lastInputAt = null;
  let sent = null; // zuletzt Gesendetes { promptEmpty, lastInputAt } oder null
  let timer = null;

  function promptEmpty() {
    const has = typeof hasPrompt === 'function' ? hasPrompt() : hasPrompt === true;
    if (!has) return null;
    try {
      return readLock() === null;
    } catch {
      return false;
    }
  }

  function tick() {
    const facts = { promptEmpty: promptEmpty(), lastInputAt };
    if (sent !== null && sent.promptEmpty === facts.promptEmpty && sent.lastInputAt === facts.lastInputAt) return;
    sent = facts;
    send('update-idle-facts', { promptEmpty: facts.promptEmpty, lastInputAt: facts.lastInputAt });
  }

  return {
    noteInput() {
      lastInputAt = now();
    },
    setView(view) {
      const waiting = !!view && typeof view === 'object' && view.phase === 'waitingIdle';
      if (waiting) {
        if (timer !== null) return;
        tick();
        timer = setTimer(tick, IDLE_TICK_MS);
        return;
      }
      if (timer !== null) {
        clearTimer(timer);
        timer = null;
      }
      sent = null;
    },
  };
}
