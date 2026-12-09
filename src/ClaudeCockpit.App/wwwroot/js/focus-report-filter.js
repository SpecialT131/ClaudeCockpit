// focus-report-filter.js – glättet die Fokusmeldungen an Claude (ESC [ I / ESC [ O, DECSET 1004)
// Stand: 2026-10-31

const FOCUS_IN = '\x1b[I';
const FOCUS_OUT = '\x1b[O';

/** So lange wartet ESC [ O auf ein ESC [ I, das es aufhebt (ms). */
export const FOCUS_OUT_HOLD_MS = 50;

/**
 * @param {(data: string) => void} send nimmt die geglätteten Daten
 * @param {{ schedule?: (fn: () => void, ms: number) => unknown, cancel?: (id: unknown) => void }} [timers]
 * @returns {((data: string) => void) & { flush: () => void }}
 */
export function createFocusReportFilter(send, timers = {}) {
  const schedule = timers.schedule || ((fn, ms) => setTimeout(fn, ms));
  const cancel = timers.cancel || (id => clearTimeout(id));
  let pending = null;

  function drop() {
    cancel(pending);
    pending = null;
  }

  function flush() {
    if (pending === null) return;
    drop();
    send(FOCUS_OUT);
  }

  function filter(data) {
    if (typeof data !== 'string' || data === '') return;
    if (data === FOCUS_OUT) {
      if (pending === null) {
        pending = schedule(() => {
          pending = null;
          send(FOCUS_OUT);
        }, FOCUS_OUT_HOLD_MS);
      }
      return;
    }
    if (data === FOCUS_IN && pending !== null) {
      drop();
      return;
    }
    flush();
    send(data);
  }

  filter.flush = flush;
  return filter;
}
