// workfile-format.js – Gruppen und Zeilen der Workfiles
// Zweck: reine Regeln für den Reiter „Dateien“ der Seitenleiste und der Detailansicht: groupFiles teilt die Einträge der
//        Nachricht files (WorkFileEntry) in „Zuletzt geändert“, „Geändert“ und „Gelesen“, fileRow liefert die Texte
//        einer Zeile, matchesFilter den Filter nach dem Pfad, openMessage die Nachricht des Agentenfensters für einen
//        Klick und holdOrder das Festhalten der Anordnung, solange die Maus über
//        der Liste ist. Kein DOM, keine Uhr (Jint-Tests: WorkfileFormatTests).
// Stand: 2026-12-06

import { parseTime } from './agent-states.js';
import { formatTime } from './format.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

/** Höchstzahl der Einträge unter „Zuletzt geändert“. */
export const RECENT_MAX = 3;

/** Hinweis unter der Liste: Änderungen per Shell melden keine Hooks. */
export const SHELL_HINT = T.workfiles.shellHint;

export const KINDS = Object.freeze({
  created: { icon: 'added', label: T.workfiles.kinds.created },
  modified: { icon: 'changed', label: T.workfiles.kinds.modified },
  staged: { icon: 'pending', label: T.workfiles.kinds.staged },
  read: { icon: 'text', label: T.workfiles.kinds.read },
});
const MAIN_AGENT = 'main';
const MAIN_SHORT = T.workfiles.mainShort;
const MAX_NAMES = 2;
const MINUS = '−';

const EMPTY_SESSION = T.workfiles.emptySession;
const EMPTY_AGENT = T.workfiles.emptyAgent;
const EMPTY_FILTER = T.workfiles.emptyFilter;

const text = value => (typeof value === 'string' ? value : '');
const count = value => (Number.isInteger(value) && value > 0 ? value : 0);
const timeOf = value => {
  const ms = parseTime(value);
  return ms === null ? -Infinity : ms;
};

/** Anzeigepfad: relativ zum Arbeitsordner, außerhalb voller Pfad. */
function shownPath(entry) {
  const rel = text(entry.relPath);
  return rel !== '' ? rel : text(entry.path);
}

/** Touch des Agenten oder null. */
function touchOf(entry, agentId) {
  if (agentId === null || agentId === undefined || !Array.isArray(entry.touches)) return null;
  return entry.touches.find(touch => touch && touch.agentId === agentId) ?? null;
}

/** Werte, nach denen gruppiert und gezeichnet wird: aus dem Touch des Agenten (Detailansicht) oder dem Eintrag. */
function facts(entry, agentId) {
  const touch = touchOf(entry, agentId);
  if (touch !== null) {
    const kind = text(touch.kind);
    return {
      kind, last: touch.last, lastChanged: kind === 'read' ? null : touch.last, count: count(touch.count),
      added: count(touch.added), removed: count(touch.removed), line: touch.line, currentSession: touch.currentSession !== false,
    };
  }
  return {
    kind: text(entry.kind), last: entry.last, lastChanged: entry.lastChanged ?? null, count: count(entry.count),
    added: count(entry.added), removed: count(entry.removed), line: entry.line, currentSession: entry.currentSession !== false,
  };
}

const changing = f => f.kind !== 'read';

/** Absteigend nach Zeit, bei Gleichstand in der Reihenfolge des Hosts (stabil auch ohne stabiles sort). */
function byTimeDesc(items, pick) {
  return items
    .map((item, index) => ({ item, index, at: timeOf(pick(item)) }))
    .sort((a, b) => (b.at - a.at) || (a.index - b.index))
    .map(x => x.item);
}

/**
 * Trifft der Filter den Eintrag? Teilzeichenkette im angezeigten Pfad, ohne Groß- und Kleinschreibung, / wie \.
 * @param {{ path: string, relPath?: string | null }} entry
 * @param {string} filter
 */
export function matchesFilter(entry, filter) {
  const needle = text(filter).trim().replace(/\//g, '\\').toLowerCase();
  if (needle === '') return true;
  if (!entry) return false;
  return shownPath(entry).replace(/\//g, '\\').toLowerCase().includes(needle);
}

/**
 * Gruppen der Liste.
 * @param {object[]} entries WorkFileEntry aus files.snapshot.files bzw. AgentDetail.files
 * @param {{ agentId?: string | null, filter?: string, includeReads?: boolean }} [options]
 * @returns {{ recent: object[], changed: object[], read: object[], hint: string, empty: string }}
 */
export function groupFiles(entries, { agentId = null, filter = '', includeReads = true } = {}) {
  const all = (Array.isArray(entries) ? entries : [])
    .filter(entry => entry && typeof entry.path === 'string' && entry.path !== '')
    .filter(entry => includeReads || changing(facts(entry, agentId)));
  const shown = all.filter(entry => matchesFilter(entry, filter));
  const changes = byTimeDesc(shown.filter(entry => changing(facts(entry, agentId))), entry => facts(entry, agentId).lastChanged);
  const recent = agentId === null
    ? changes.filter(entry => facts(entry, null).currentSession).slice(0, RECENT_MAX)
    : [];
  const inRecent = new Set(recent);
  const changed = changes.filter(entry => !inRecent.has(entry));
  const read = includeReads
    ? byTimeDesc(shown.filter(entry => !changing(facts(entry, agentId))), entry => facts(entry, agentId).last)
    : [];

  let empty = '';
  if (all.length === 0) empty = agentId === null ? EMPTY_SESSION : EMPTY_AGENT;
  else if (shown.length === 0) empty = EMPTY_FILTER;
  return { recent, changed, read, hint: SHELL_HINT, empty };
}

/** HH:MM in Ortszeit, ungültig → ''. */
function clock(value) {
  const ms = parseTime(value);
  if (ms === null) return '';
  const date = new Date(ms);
  return formatTime(date);
}

/** Namen der Touches nach last absteigend: [{ id, name }]. */
function agentNames(entry) {
  const touches = Array.isArray(entry.touches) ? entry.touches.filter(touch => touch && typeof touch.agentId === 'string') : [];
  return byTimeDesc(touches, touch => touch.last).map(touch => {
    const name = text(touch.name);
    return { id: touch.agentId, name: name !== '' ? name : touch.agentId };
  });
}

/**
 * Texte einer Zeile der Liste.
 * @param {object} entry WorkFileEntry
 * @param {string | null} agentId gesetzt in der Detailansicht: Werte aus dem Touch dieses Agenten, ohne „wer“
 * @returns {{ icon: string, kindLabel: string, path: string, title: string, delta: string, time: string, who: string,
 *             count: string, badgeSession: string, line: number }}
 */
export function fileRow(entry, agentId) {
  const own = agentId !== null && agentId !== undefined;
  const f = facts(entry, own ? agentId : null);
  const kind = KINDS[f.kind] ?? KINDS.modified;
  const accesses = f.count === 1 ? T.workfiles.accessesOne : T.workfiles.accessesMany({ n: f.count });
  const titleParts = [kind.label];
  let who = '';
  if (!own) {
    const names = agentNames(entry);
    if (names.length > 0) titleParts.push(names.map(n => n.name).join(', '));
    const short = names.slice(0, MAX_NAMES).map(n => (n.id === MAIN_AGENT ? MAIN_SHORT : n.name));
    who = short.join(', ') + (names.length > MAX_NAMES ? ` +${names.length - MAX_NAMES}` : '');
  }
  titleParts.push(accesses);
  return {
    icon: kind.icon,
    kindLabel: kind.label,
    path: shownPath(entry),
    title: `${text(entry.path)}\n${titleParts.join(' · ')}`,
    delta: f.kind === 'read' ? '' : `+${f.added} ${MINUS}${f.removed}`,
    time: clock(f.lastChanged ?? f.last),
    who,
    count: f.count > 1 ? `${f.count}×` : '',
    badgeSession: f.currentSession ? '' : T.workfiles.earlierSession,
    line: Number.isInteger(f.line) && f.line >= 1 ? f.line : 1,
  };
}

/**
 * Nachricht des Agentenfensters für einen Klick: Programmdateien direkt in den Editor, alles andere
 * zeigt das Hauptfenster als Reiter.
 * @param {{ open: 'preview' | 'changes' | 'editor', line?: number | null, query?: string | null }} action clickAction(…)
 * @param {{ path: string }} request
 * @returns {[string, object]} [type, fields] für bridge.send
 */
export function openMessage(action, request) {
  const path = text(request && request.path);
  const line = action && Number.isInteger(action.line) ? action.line : null;
  if (action && action.open === 'editor') return ['open-file', { path, line: line ?? 1 }];
  const fields = { path };
  if (line !== null) fields.line = line;
  const query = action ? text(action.query) : '';
  if (query !== '') fields.query = query;
  return ['show-in-main', fields];
}

/**
 * Anordnung festhalten (Maus über der Liste): previous = { gruppe: Schlüssel[] } der gezeigten Liste, next = { gruppe:
 * Einträge[] } aus groupFiles bzw. der Ordnersuche.
 * @returns {Record<string, object[]>} dieselben Gruppen wie next
 */
export function holdOrder(previous, next, keyOf) {
  const groups = Object.keys(next);
  if (!previous || typeof previous !== 'object') return Object.fromEntries(groups.map(g => [g, [...next[g]]]));
  const byKey = new Map();
  for (const g of groups) for (const item of next[g]) byKey.set(keyOf(item), item);
  const placed = new Set();
  const out = {};
  for (const g of groups) {
    out[g] = [];
    for (const key of Array.isArray(previous[g]) ? previous[g] : []) {
      if (byKey.has(key) && !placed.has(key)) {
        out[g].push(byKey.get(key));
        placed.add(key);
      }
    }
  }
  for (const g of groups) {
    for (const item of next[g]) {
      const key = keyOf(item);
      if (placed.has(key)) continue;
      out[g].push(item);
      placed.add(key);
    }
  }
  return out;
}
