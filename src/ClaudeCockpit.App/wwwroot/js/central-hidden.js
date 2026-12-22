// central-hidden.js – welche Projekte der Zentrale gerade ausgeblendet sind und in welchen eine Sitzung offen ist (reine Funktionen)
// Stand: 2026-12-22
import { folderKey, isOpenRow } from './central-format.js';
import { toMs } from './usage-format.js';

const listOf = value => (Array.isArray(value) ? value.filter(v => v !== null && typeof v === 'object') : []);

/** Läufe, mit denen die Regel rechnen darf; null = unbekannt (noch keine Liste, oder nicht lesbar und nie gelesen). */
export function knownRuns(runs, error) {
  return Array.isArray(runs) && !(runs.length === 0 && error === 'unreadable') ? runs : null;
}

/**
 * hidden = [{ path, hiddenAt }] aus central-state, sessions ohne die Kennungen der Läufe und runs = RunView[] (beides aus mergeTaskRuns),
 * runs null = unbekannt, folders = Ordnerliste → { hiddenKeys: Map Ordnerschlüssel → Pfad aus hidden, openKeys: Set der Ordnerschlüssel }.
 */
export function projectVisibility({ hidden, sessions, runs, folders } = {}) {
  const since = new Map();
  for (const entry of listOf(hidden)) {
    const key = folderKey(entry.path);
    const ms = typeof entry.hiddenAt === 'string' ? toMs(entry.hiddenAt) : null;
    if (key !== null && ms !== null && !since.has(key)) since.set(key, { ms, path: entry.path });
  }
  const known = Array.isArray(runs);
  const hiddenKeys = new Map([...since].map(([key, entry]) => [key, entry.path]));
  const openKeys = new Set();
  const open = path => {
    const key = folderKey(path);
    if (key === null) return;
    openKeys.add(key);
    hiddenKeys.delete(key);
  };
  const worked = (path, iso) => {
    const key = folderKey(path);
    const ms = toMs(iso);
    if (ms !== null && since.has(key) && ms > since.get(key).ms) hiddenKeys.delete(key);
  };
  for (const row of listOf(sessions)) {
    if (isOpenRow(row)) open(row.cwd);
    else if (known && since.size > 0) worked(row.cwd, row.lastActivity);
  }
  for (const run of listOf(runs)) if (run.open === 'inCockpit') open(run.folder);
  if (known && since.size > 0) for (const f of listOf(folders)) worked(f.path, f.lastUsed);
  return { hiddenKeys, openKeys };
}
