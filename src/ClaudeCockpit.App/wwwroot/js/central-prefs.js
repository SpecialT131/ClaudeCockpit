// central-prefs.js – Ansicht der Zentrale: Zeitraum, „Liste ordnen“, „Nur aktive“
// Zweck: prüft die Werte von central.listMode, central.period und central.onlyActive aus config und hält eine eigene Wahl gegen
//        ältere Echos des Hosts. Ohne DOM und ohne Uhr (nowMs kommt vom Aufrufer); central-page.js reicht die Namen der Seite
//        unverändert weiter (export … from), samePrefs ist neu sichtbar (vorher nur innen).
// Stand: 2026-11-23

import { PROJECT_SORTS } from './artifact-project-prefs.js';

const sortOf = value => (PROJECT_SORTS.includes(value) ? value : 'recent');

export const CENTRAL_PERIODS = Object.freeze(['today', '7d', '30d', 'all']);
export const CENTRAL_LIST_MODES = Object.freeze(['project', 'time']);
/** So lange nach einer Wahl gilt ein abweichendes config als älterer Stand (Muster PENDING_MS der Stufe C). */
export const PREFS_PENDING_MS = 5000;

// ---------- Ansicht (central.listMode, period, onlyActive) ----------

export function normalizeCentralPrefs(raw) {
  const r = raw && typeof raw === 'object' ? raw : {};
  return {
    listMode: CENTRAL_LIST_MODES.includes(r.listMode) ? r.listMode : 'project',
    period: CENTRAL_PERIODS.includes(r.period) ? r.period : '30d',
    onlyActive: r.onlyActive === true,
    artifactsSort: sortOf(r.artifactsSort),
  };
}

export const samePrefs = (a, b) => a.listMode === b.listMode && a.period === b.period && a.onlyActive === b.onlyActive
  && sortOf(a.artifactsSort) === sortOf(b.artifactsSort);

export function createCentralPrefs({ pendingMs = PREFS_PENDING_MS } = {}) {
  let prefs = normalizeCentralPrefs(null);
  let own = null;
  let ownAt = 0;
  let pending = false;
  return {
    current: () => ({ ...prefs }),
    choose(change, nowMs) {
      const next = normalizeCentralPrefs({ ...prefs, ...(change && typeof change === 'object' ? change : {}) });
      if (samePrefs(next, prefs)) return null;
      prefs = next;
      own = next;
      ownAt = nowMs;
      pending = true;
      return { ...prefs };
    },
    fromConfig(raw, nowMs) {
      const next = normalizeCentralPrefs(raw);
      if (pending) {
        if (samePrefs(next, own) || nowMs - ownAt >= pendingMs) pending = false;
        if (pending) return false;
      }
      if (samePrefs(next, prefs)) return false;
      prefs = next;
      return true;
    },
  };
}
