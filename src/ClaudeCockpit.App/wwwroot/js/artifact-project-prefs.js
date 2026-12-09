// artifact-project-prefs.js – Sortierung, Auf-/Zugeklappt und Sichtbarkeit der Gruppe „Ganzes Projekt“ im Reiter „Artefakte“
// Zweck: reine Regeln ohne DOM und ohne Uhr (die Zeit kommt als Millisekunden): welche Werte aus config.sidebar
//        (artifactsProjectSort, artifactsProjectOpen) die Seite übernimmt und wann die Gruppe als sichtbar gilt – nur dann darf
//        der Host Claudes Protokolle lesen (artifacts-project-visible). artifacts-tab.js nutzt beides.
// Stand: 2026-12-06

import { artifactsTexts as T } from './texts/artifacts.js';

export const PROJECT_SORTS = Object.freeze(['recent', 'name', 'created']);
export const PROJECT_SORT_LABELS = Object.freeze({ ...T.list.sorts });
export const PENDING_MS = 5000;

/** { sort, open } aus config.sidebar bzw. einer Wahl; unbekannt → Standard ('recent', zugeklappt). */
export function normalizeProjectPrefs(raw) {
  const sort = raw && typeof raw.sort === 'string' && PROJECT_SORTS.includes(raw.sort) ? raw.sort : 'recent';
  return { sort, open: !!raw && raw.open === true };
}

/** Ist „Ganzes Projekt“ wirklich zu sehen? */
export function projectVisible({ shown, covered, open } = {}) {
  return shown === true && covered !== true && open === true;
}

const same = (a, b) => a.sort === b.sort && a.open === b.open;

/**
 * Zustand der Einstellungen einer Seite.
 * @param {{ pendingMs?: number }} [options]
 * @returns {{ current(): { sort: string, open: boolean }, choose(change: object, nowMs: number): { sort: string, open: boolean },
 *            fromConfig(raw: object, nowMs: number): boolean }} fromConfig: true, wenn sich die gezeigten Werte ändern
 */
export function createProjectPrefs({ pendingMs = PENDING_MS } = {}) {
  let prefs = normalizeProjectPrefs(null);
  let initialized = false; // erstes config oder erste Wahl gesehen
  let own = null;          // letzte eigene Wahl in dieser Seite
  let ownAt = 0;
  let pending = false;

  function apply(next) {
    if (same(next, prefs)) return false;
    prefs = next;
    return true;
  }

  return {
    current: () => ({ sort: prefs.sort, open: prefs.open }),
    choose(change, nowMs) {
      prefs = normalizeProjectPrefs({ ...prefs, ...change });
      own = { sort: prefs.sort, open: prefs.open };
      ownAt = nowMs;
      pending = true;
      initialized = true;
      return { sort: prefs.sort, open: prefs.open };
    },
    /** Werte aus config.sidebar (jedes config, auch das Echo nach einem Speichern). */
    fromConfig(raw, nowMs) {
      const next = normalizeProjectPrefs(raw);
      if (!initialized) {
        initialized = true;
        return apply(next);
      }
      if (pending && same(next, own)) {
        pending = false; // bestätigt
        return apply(next);
      }
      if (pending && nowMs - ownAt < pendingMs) return false;
      pending = false;
      const open = next.open && !(own !== null && own.open === false);
      return apply({ sort: next.sort, open });
    },
  };
}
