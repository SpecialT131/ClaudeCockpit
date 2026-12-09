// mouse-report-filter.js – Mausmeldungen an Claude gelten nicht als Nutzereingabe, eine Auswahl bleibt stehen
// Zweck: installMouseReportFilter(core) hängt sich in zwei Dienste von xterm.js 6.0.0 ein (term._core, nicht
//        öffentlich): Während CoreMouseService.triggerMouseEvent eine Meldung erzeugt, gibt CoreService.triggerDataEvent
//        sie mit wasUserInput = false weiter. Rückgabe true = eingehängt, false = Interna fehlen (nichts verändert).
// Stand: 2026-11-25

/**
 * @param {{ coreService?: { triggerDataEvent?: Function }, coreMouseService?: { triggerMouseEvent?: Function } } | undefined} core
 * @param {{ swallow?: (event: { col: number, row: number, button: number, action: number, ctrl: boolean, shift: boolean }) => boolean }} [options]
 *        swallow: true = dieses Drücken und das folgende Loslassen desselben Knopfes gehen nicht an Claude
 * @returns {boolean} true, wenn der Filter eingehängt ist
 */
export function installMouseReportFilter(core, options) {
  const service = core && core.coreService;
  const mouse = core && core.coreMouseService;
  if (!service || !mouse || typeof service.triggerDataEvent !== 'function' || typeof mouse.triggerMouseEvent !== 'function') {
    return false;
  }
  let reporting = false;
  const triggerMouseEvent = mouse.triggerMouseEvent;
  const triggerDataEvent = service.triggerDataEvent;
  const swallow = options && typeof options.swallow === 'function' ? options.swallow : null;
  const swallowed = new Set(); // Knöpfe, deren Drücken entfiel: das Loslassen entfällt auch
  mouse.triggerMouseEvent = function filteredTriggerMouseEvent(...args) {
    const ev = args[0];
    if (swallow && ev && typeof ev === 'object') {
      if (ev.action === 1 && ev.button >= 0 && ev.button <= 3) {
        swallowed.delete(ev.button);
        let take = false;
        try { take = swallow(ev) === true; } catch { take = false; }
        if (take) {
          swallowed.add(ev.button);
          return false;
        }
      } else if (ev.action === 0 && swallowed.has(ev.button)) {
        swallowed.delete(ev.button);
        return false;
      }
    }
    reporting = true;
    try {
      return triggerMouseEvent.apply(this, args);
    } finally {
      reporting = false;
    }
  };
  service.triggerDataEvent = function filteredTriggerDataEvent(data, wasUserInput, ...rest) {
    return triggerDataEvent.call(this, data, reporting ? false : wasUserInput, ...rest);
  };
  return true;
}
