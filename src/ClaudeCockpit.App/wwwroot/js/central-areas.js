// central-areas.js – Bereiche der Zentrale: Reiterleiste, Wechsel, Strg+Tab und F6-Regionen
// Zweck: hält den gezeigten Bereich und alles,
//        was ihn wechselt: Reiter (gewählt,
//        rollender tabindex, „Dateien“ gesperrt mit Grund), Klick und Eingabe auf einen Reiter, ← → Pos1 Ende in der
//        Reiterleiste, Strg+Tab / Strg+Umschalt+Tab (die Seite ruft step), central-area je Wechsel. Dazu die Reihenfolge der
//        Regionen für F6 je Bereich und das Weiterschalten. Was ein Bereich zeigt, entscheiden central-page.js und
//        central-files.js; dieses Modul kennt nur Namen, Reiter und Panels.
// Stand: 2026-11-24

import { dropAttr, onPress, setAttr, setHidden } from './dom.js';

/** Bereiche in der Reihenfolge der Reiter. */
export const CENTRAL_AREAS = Object.freeze(['sessions', 'files', 'artifacts', 'tasks', 'stats']);

/** Nächster (dir 1) bzw. voriger (dir −1) freier Bereich, rundum; keiner → null. */
export function stepArea(current, dir, enabled = () => true) {
  const at = CENTRAL_AREAS.indexOf(current);
  const n = CENTRAL_AREAS.length;
  for (let i = 1; i < n; i++) {
    const name = CENTRAL_AREAS[(((at + dir * i) % n) + n) % n];
    if (enabled(name)) return name;
  }
  return null;
}

/** Regionen für F6 je Bereich. */
export function regionOrder(area, filesShown, talksShown = false) {
  const band = talksShown === true ? ['search', 'list', 'talks'] : ['search', 'list'];
  if (area === 'tasks') return [...band, 'tasks-search', 'tasks-tree', 'tasks-detail'];
  if (area === 'artifacts') return [...band, 'artifacts-search', 'artifacts-tree', 'artifacts-detail'];
  if (area === 'stats') return [...band, 'stats-jump', 'stats-scroll'];
  return area === 'files' && filesShown === true
    ? [...band, 'files-search', 'files-tree', 'files-preview']
    : [...band, 'detail'];
}

/** Nächste bzw. vorige Region; aus einer unbekannten vorwärts die erste, rückwärts die letzte. */
export function nextRegion(order, current, dir) {
  const n = order.length;
  const at = order.indexOf(current);
  if (dir > 0) return order[(at + 1) % n];
  return order[at <= 0 ? n - 1 : at - 1];
}

/**
 * Reiterleiste und Panels der Bereiche (Vertrag im Kopf).
 */
export function createCentralAreas({ tabs = {}, panes = {}, root = null, send, doc = globalThis.document, isEnabled = () => true,
  onChange = () => {} } = {}) {
  let area = CENTRAL_AREAS[0];
  const tabOf = name => tabs[name] ?? null;
  const paneOf = name => panes[name] ?? null;

  function set(next) {
    if (next === area || !CENTRAL_AREAS.includes(next)) return false;
    const leaving = paneOf(area);
    const hadFocus = !!doc && !!leaving && leaving.contains(doc.activeElement);
    area = next;
    for (const name of CENTRAL_AREAS) if (paneOf(name)) setHidden(paneOf(name), name !== area);
    send('central-area', { area });
    onChange(area);
    if (hadFocus && tabOf(area)) tabOf(area).focus({ preventScroll: true });
    return true;
  }

  function step(dir, { focusTab = false } = {}) {
    const name = stepArea(area, dir, isEnabled);
    if (name === null || !set(name)) return false;
    if (focusTab && tabOf(name)) tabOf(name).focus({ preventScroll: true });
    return true;
  }

  /** Reiter zeichnen: gewählt, rollender tabindex; tab = Zustand des Reiters „Dateien“ ({ disabled, reason }). */
  function draw(tab) {
    for (const name of CENTRAL_AREAS) {
      const node = tabOf(name);
      if (!node) continue;
      setAttr(node, 'aria-selected', name === area ? 'true' : 'false');
      setAttr(node, 'tabindex', name === area ? '0' : '-1');
    }
    const files = tabOf('files');
    if (!files) return;
    if (tab && tab.disabled) {
      setAttr(files, 'aria-disabled', 'true');
      setAttr(files, 'title', tab.reason);
      setAttr(files, 'aria-description', tab.reason);
    } else {
      dropAttr(files, 'aria-disabled');
      dropAttr(files, 'title');
      dropAttr(files, 'aria-description');
    }
  }

  for (const name of CENTRAL_AREAS) {
    const node = tabOf(name);
    if (node) onPress(node, () => { if (isEnabled(name)) set(name); });
  }
  if (root) {
    root.addEventListener('keydown', ev => {
      if (ev.ctrlKey || ev.altKey || ev.metaKey || ev.shiftKey || ev.isComposing) return;
      const own = CENTRAL_AREAS.find(name => tabOf(name) === ev.target);
      if (!own) return;
      if (ev.key === 'Home' || ev.key === 'End') {
        ev.preventDefault();
        const list = ev.key === 'Home' ? CENTRAL_AREAS : [...CENTRAL_AREAS].reverse();
        const name = list.find(isEnabled);
        if (name) {
          set(name);
          tabOf(name).focus({ preventScroll: true });
        }
        return;
      }
      const dir = ev.key === 'ArrowRight' ? 1 : ev.key === 'ArrowLeft' ? -1 : 0;
      if (dir === 0) return;
      ev.preventDefault();
      if (!ev.repeat) step(dir, { focusTab: true });
    });
  }

  return {
    get area() {
      return area;
    },
    set,
    step,
    draw,
  };
}

/**
 * F6/Umschalt+F6 über die Regionen der Seite: order() → Namen, regionOf(node) → Name oder null, focus(name).
 */
export function createRegionCycle({ order, regionOf, focus }) {
  return {
    step(dir, active) {
      focus(nextRegion(order(), regionOf(active), dir));
    },
  };
}
