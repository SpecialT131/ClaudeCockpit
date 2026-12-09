// view-tabs-policy.js – Regeln der Reiterleiste über dem Terminal
// Stand: 2026-11-27

import { baseName, pathKey } from './file-kinds.js';

export const TERMINAL_TAB = 'terminal';
export const MAX_PREVIEW_TABS = 12;
/** Der feste Reiter „Nutzung“ (kein Dateireiter; Kennung passt zu TAB_ID, wird aber nie an den Host geschickt). */
export const USAGE_TAB = 'usage';

// Kennung eines Reiters wie „tab“ der Bridge; p‹n› sind die Kennungen dieser Seite.
/** Kennung eines Reiters wie term; auch preview-window-page.js. */
export const TAB_ID =/^[A-Za-z0-9_-]{1,40}$/;
const OWN_ID = /^p(\d+)$/;

/**
 * @param {{ max?: number }} [options]
 * @returns {{ open(path: string): { id: string | null, created: boolean, refused: boolean, detached?: true },
 *             activate(id: string): boolean, close(id: string): string, next(): string, prev(): string,
 *             detach(id: string): string, attach(id: string): boolean, adopt(id: string, path: string): boolean,
 *             reserve(id: string): void, openUsage(): { created: boolean }, closeUsage(): string, isDetached(id: string): boolean, setPath(id: string, path: string): void, pathOf(id: string): string | null,
 *             idOf(path: string): string | null, readonly active: string, readonly list: { id: string, path: string }[],
 *             readonly detachedList: { id: string, path: string }[], readonly count: number, readonly usageOpen: boolean,
 *             readonly order: string[] }}
 */
export function createTabs({ max = MAX_PREVIEW_TABS } = {}) {
  const tabs = []; // angedockte { id, path, keys: Set<pathKey> } in der Reihenfolge der Leiste
  const detached = []; // abgedockte, gleiche Form, in der Reihenfolge des Abdockens bzw. Übernehmens
  let active = TERMINAL_TAB;
  let counter = 0;
  let usageOpen = false; // der feste Reiter „Nutzung“

  const indexOf = id => tabs.findIndex(tab => tab.id === id);
  const detachedIndexOf = id => detached.findIndex(tab => tab.id === id);
  const entryOf = id => tabs[indexOf(id)] ?? detached[detachedIndexOf(id)] ?? null;
  const order = () => [TERMINAL_TAB, ...(usageOpen ? [USAGE_TAB] : []), ...tabs.map(tab => tab.id)];

  const byKey = key => tabs.find(tab => tab.keys.has(key)) ?? detached.find(tab => tab.keys.has(key)) ?? null;

  /** Nachbar des Reiters an der Stelle at, nachdem er aus der Leiste genommen wurde (rechts, sonst links, sonst Terminal). */
  const neighbourAt = at => (tabs[at] ?? tabs[at - 1] ?? { id: usageOpen ? USAGE_TAB : TERMINAL_TAB }).id;

  function open(path) {
    const key = pathKey(path);
    const found = byKey(key);
    if (found) {
      if (detachedIndexOf(found.id) >= 0) return { id: found.id, created: false, refused: false, detached: true };
      active = found.id;
      return { id: found.id, created: false, refused: false };
    }
    if (tabs.length + detached.length >= max) return { id: null, created: false, refused: true };
    counter += 1;
    const id = `p${counter}`;
    tabs.push({ id, path, keys: new Set([key]) });
    active = id;
    return { id, created: true, refused: false };
  }

  function activate(id) {
    if (id !== TERMINAL_TAB && !(id === USAGE_TAB && usageOpen) && indexOf(id) < 0) return false;
    active = id;
    return true;
  }

  function close(id) {
    const at = indexOf(id);
    if (at < 0) {
      // Abgedockt (sein Fenster ist zu): nur aus dem Modell, ohne Wirkung auf den aktiven Reiter.
      const off = detachedIndexOf(id);
      if (off >= 0) detached.splice(off, 1);
      return active;
    }
    tabs.splice(at, 1);
    if (active === id) active = neighbourAt(at);
    return active;
  }

  function detach(id) {
    const at = indexOf(id);
    if (at < 0) return active;
    detached.push(tabs.splice(at, 1)[0]);
    if (active === id) active = neighbourAt(at);
    return active;
  }

  function attach(id) {
    const at = detachedIndexOf(id);
    if (at < 0) return false;
    tabs.push(detached.splice(at, 1)[0]);
    active = id;
    return true;
  }

  /** Zähler über eine gültige Kennung p‹n› des Hosts heben; alles andere hebt nichts. */
  function reserve(id) {
    if (typeof id !== 'string' || !TAB_ID.test(id)) return;
    const own = OWN_ID.exec(id);
    if (!own) return;
    const n = Number(own[1]);
    if (Number.isSafeInteger(n) && n > counter) counter = n;
  }

  function adopt(id, path) {
    reserve(id); // auch wenn der Eintrag gleich abgelehnt wird
    if (typeof id !== 'string' || !TAB_ID.test(id) || id === TERMINAL_TAB || id === USAGE_TAB) return false;
    if (typeof path !== 'string' || path === '') return false;
    const key = pathKey(path);
    if (entryOf(id) !== null || byKey(key) !== null) return false;
    detached.push({ id, path, keys: new Set([key]) });
    return true;
  }

  function step(delta) {
    const ids = order();
    const at = Math.max(0, ids.indexOf(active));
    active = ids[(at + delta + ids.length) % ids.length];
    return active;
  }

  return {
    open,
    activate,
    close,
    next: () => step(1),
    prev: () => step(-1),
    detach,
    attach,
    adopt,
    reserve,
    /** Reiter „Nutzung“ öffnen und aktiv machen; created false, wenn er schon offen war (es gibt ihn nur einmal). */
    openUsage() {
      const created = !usageOpen;
      usageOpen = true;
      active = USAGE_TAB;
      return { created };
    },
    /** Reiter „Nutzung“ schließen; war er aktiv, folgt der rechte Nachbar, sonst „Terminal“. Rückgabe: aktiver Reiter. */
    closeUsage() {
      if (!usageOpen) return active;
      usageOpen = false;
      if (active === USAGE_TAB) active = (tabs[0] ?? { id: TERMINAL_TAB }).id;
      return active;
    },
    get usageOpen() {
      return usageOpen;
    },
    /** Reihenfolge für Strg+Tab, Pos1 und Ende: Terminal, Nutzung (wenn offen), angedockte Reiter (Kopie). */
    get order() {
      return order();
    },
    isDetached: id => detachedIndexOf(id) >= 0,
    setPath(id, path) {
      const tab = entryOf(id);
      if (!tab) return;
      tab.path = path;
      tab.keys.add(pathKey(path)); // die alte Schreibweise findet den Reiter weiter
    },
    pathOf(id) {
      const tab = entryOf(id);
      return tab ? tab.path : null;
    },
    /** Kennung des Reiters, der diesen Pfad (in irgendeiner seiner Schreibweisen) zeigt, sonst null – auch abgedockt. */
    idOf(path) {
      if (typeof path !== 'string' || path === '') return null;
      const tab = byKey(pathKey(path));
      return tab ? tab.id : null;
    },
    get active() {
      return active;
    },
    /** Nur angedockte, in der Reihenfolge der Leiste (Kopie). */
    get list() {
      return tabs.map(({ id, path }) => ({ id, path }));
    },
    /** Abgedockte in der Reihenfolge des Abdockens bzw. Übernehmens (Kopie). */
    get detachedList() {
      return detached.map(({ id, path }) => ({ id, path }));
    },
    /** Alle Einträge, angedockt und abgedockt. */
    get count() {
      return tabs.length + detached.length;
    },
  };
}

/** Name des Ordners, in dem die Datei liegt ('' ohne Ordner). */
function folderName(path) {
  const parts = String(path ?? '').split(/[\\/]/);
  return parts.length >= 2 ? parts[parts.length - 2] : '';
}

/**
 * Beschriftung der Reiter: Dateiname, bei gleichem Namen mit dem Ordner.
 * @param {{ id: string, path: string }[]} list
 * @returns {{ id: string, label: string, title: string }[]}
 */
export function tabLabels(list) {
  const items = Array.isArray(list) ? list : [];
  const counts = new Map();
  for (const { path } of items) {
    const name = baseName(path).toLowerCase();
    counts.set(name, (counts.get(name) ?? 0) + 1);
  }
  return items.map(({ id, path }) => {
    const name = baseName(path);
    const folder = folderName(path);
    const label = counts.get(name.toLowerCase()) > 1 && folder ? `${name} · ${folder}` : name;
    return { id, label, title: String(path ?? '') };
  });
}

const isCount = value => typeof value === 'number' && Number.isFinite(value);

/**
 * Hinweis am Reiter „Terminal“.
 * @param {{ waiting?: number, turnsSeen?: number | null, turns?: number, previewActive?: boolean }} state
 * @returns {'waiting' | 'done' | null} Zustandsname (zugleich Name in ICONS), null = kein Abzeichen
 */
export function terminalBadge({ waiting, turnsSeen, turns, previewActive } = {}) {
  if (!previewActive) return null;
  if (isCount(waiting) && waiting > 0) return 'waiting';
  if (isCount(turns) && isCount(turnsSeen) && turns > turnsSeen) return 'done';
  return null;
}

/**
 * Gesehene Antworten nach einer Meldung von session-state.turns bzw. einem Wechsel der Ansicht.
 * @param {number | null} previous zuletzt gesehener Wert (null = noch keine Meldung)
 * @param {number | undefined} turns gemeldeter Wert
 * @param {boolean} terminalActive der Reiter „Terminal“ ist aktiv (Terminal sichtbar)
 * @returns {number | null}
 */
export function seenTurns(previous, turns, terminalActive) {
  if (!isCount(turns)) return previous;
  if (!isCount(previous) || terminalActive || turns < previous) return turns;
  return previous;
}
