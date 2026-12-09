// page-errors.js – Fehler der Seite ins Protokoll des Hosts
// Zweck: eine Quelle für alle Seiten über page-entry.js:
//        meldet error, unhandledrejection und Verstöße gegen die Content-Security-Policy als „log“ über die Bridge.
// Stand: 2026-10-30

/**
 * @param {{ log: (level: string, text: string) => void }} bridge
 * @param {{ win?: EventTarget, doc?: EventTarget }} [targets]
 */
export function installPageErrorLog(bridge, { win = window, doc = document } = {}) {
  win.addEventListener('error', ev => {
    const where = ev.filename ? ` (${ev.filename.replace(/^.*\//, '')}:${ev.lineno})` : '';
    bridge.log('error', `${ev.message || 'Fehler'}${where}`);
  });
  win.addEventListener('unhandledrejection', ev => {
    const reason = ev.reason && ev.reason.message ? ev.reason.message : String(ev.reason);
    bridge.log('error', `Unbehandelte Ablehnung: ${reason}`);
  });
  doc.addEventListener('securitypolicyviolation', ev => {
    bridge.log('warn', `Content-Security-Policy: ${ev.effectiveDirective} blockiert ${ev.blockedURI || '(inline)'}`);
  });
}
