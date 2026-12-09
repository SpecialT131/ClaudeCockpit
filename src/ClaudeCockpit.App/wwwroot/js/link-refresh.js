// link-refresh.js – Strg+Klick sucht den Link unter dem Zeiger neu, wenn xterm.js gerade keinen kennt
// Zweck: installLinkRefresh(core, element) hängt sich an das Drücken der linken Maustaste mit Strg über dem Terminal und
//        lässt den Linkifier von xterm.js 6.0.0 (term._core.linkifier, nicht öffentlich) die Zelle unter dem Zeiger noch
//        einmal prüfen. Rückgabe true = eingehängt, false = Interna fehlen (nichts verändert).
// Stand: 2026-12-01

/**
 * @param {{ linkifier?: object } | undefined} core term._core
 * @param {HTMLElement | null | undefined} element term.element
 * @returns {boolean} true, wenn die Auffrischung eingehängt ist
 */
export function installLinkRefresh(core, element) {
  const linkifier = core && core.linkifier;
  if (!linkifier || typeof linkifier._handleMouseMove !== 'function' || typeof linkifier._wasResized !== 'boolean'
      || !element || typeof element.addEventListener !== 'function') {
    return false;
  }
  element.addEventListener('mousedown', ev => {
    if (!ev || ev.button !== 0 || ev.ctrlKey !== true) return;
    try {
      if (linkifier.currentLink) return;
      linkifier._wasResized = true; // die gemerkten Antworten der Zeile gelten nicht mehr
      linkifier._lastBufferCell = undefined; // dieselbe Zelle noch einmal prüfen
      linkifier._handleMouseMove(ev);
    } catch {
      // Interna anders als angenommen: der Klick läuft wie bisher
    }
  }, true);
  return true;
}
