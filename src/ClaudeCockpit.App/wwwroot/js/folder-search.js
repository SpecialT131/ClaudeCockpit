// folder-search.js – Ordnersuche des Reiters „Dateien“
// Zweck: reine Steuerung der Suche „Im Ordner“: Tipp-Pause, Anfragen search { id, query } an den Host, Zusammenführen
//        der Teilergebnisse search-results (SearchBatch) zu einem Zustand und die Hervorhebung des Suchtexts in einem
//        Ausschnitt (markRanges). Zeitgeber und send kommen als Parameter (Jint-Tests: FolderSearchTests); das Zeichnen
//        macht files-tab.js.
// Stand: 2026-12-06

import { pathKey } from './file-kinds.js';
import { formatInteger } from './agent-states.js';
import { searchTexts } from './texts/search.js';

/** Höchstlänge des Suchtexts. */
export const MAX_QUERY_CHARS = 200;

const IDLE_TEXT = searchTexts.folder.idle;

const idle = id => ({ id, query: '', names: [], content: [], done: true, truncated: false, scanned: 0, error: null });

/** Getrimmt und gekürzt, ohne ein Ersatzpaar zu zerschneiden. */
function normalize(text) {
  let query = typeof text === 'string' ? text.trim() : '';
  if (query.length > MAX_QUERY_CHARS) {
    query = query.slice(0, MAX_QUERY_CHARS);
    const last = query.charCodeAt(query.length - 1);
    if (last >= 0xd800 && last <= 0xdbff) query = query.slice(0, -1);
    query = query.trimEnd();
  }
  return query;
}

const str = value => (typeof value === 'string' ? value : '');
const int = value => (Number.isInteger(value) && value >= 0 ? value : 0);

/** Ein Treffer (SearchFileHit) aus dem Host, geprüft; ohne Pfad → null. */
function fileHit(raw) {
  if (!raw || typeof raw.path !== 'string' || raw.path === '') return null;
  const relPath = str(raw.relPath) !== '' ? raw.relPath : raw.path;
  const hits = (Array.isArray(raw.hits) ? raw.hits : [])
    .filter(hit => hit && Number.isInteger(hit.line) && hit.line >= 1)
    .map(hit => ({ line: hit.line, snippet: str(hit.snippet), matchStart: hit.matchStart, matchLength: hit.matchLength }));
  return {
    path: raw.path, relPath, inSession: raw.inSession === true, nameRank: int(raw.nameRank),
    hitCount: Math.max(int(raw.hitCount), hits.length), hits,
  };
}

function byRank(a, b) {
  if (a.nameRank !== b.nameRank) return b.nameRank - a.nameRank;
  const x = a.relPath.toLowerCase();
  const y = b.relPath.toLowerCase();
  return x < y ? -1 : x > y ? 1 : 0;
}

/** Fügt die Treffer eines Teils ein: gleicher Schlüssel ersetzt an seiner Stelle, Neues ans Ende. */
function merge(list, raw) {
  const out = [...list];
  const at = new Map(out.map((item, index) => [pathKey(item.path), index]));
  for (const item of (Array.isArray(raw) ? raw : []).map(fileHit)) {
    if (item === null) continue;
    const key = pathKey(item.path);
    if (at.has(key)) out[at.get(key)] = item;
    else {
      at.set(key, out.length);
      out.push(item);
    }
  }
  return out;
}

/**
 * @param {{ send: (type: string, fields: object) => void, setTimer: (fn: () => void, ms: number) => unknown,
 *           clearTimer: (id: unknown) => void, delayMs?: number, onChange?: (state: object) => void }} options
 * @returns {{ input(text: string): void, flush(): void, onResults(message: object): object, readonly state: object }}
 */
export function createFolderSearch({ send, setTimer, clearTimer, delayMs = 250, onChange } = {}) {
  let lastId = 0;
  let state = idle(0);
  let timer = null;
  let pending = null;

  const changed = () => {
    if (onChange) onChange(state);
  };

  function cancelTimer() {
    if (timer !== null) clearTimer(timer);
    timer = null;
    pending = null;
  }

  function start(query) {
    lastId += 1;
    state = query === ''
      ? idle(lastId)
      : { id: lastId, query, names: [], content: [], done: false, truncated: false, scanned: 0, error: null };
    send('search', { id: lastId, query });
    changed();
  }

  return {
    /** Text des Suchfelds nach jeder Eingabe. */
    input(text) {
      const query = normalize(text);
      cancelTimer();
      if (query === state.query) return;
      if (query === '') {
        start('');
        return;
      }
      pending = query;
      timer = setTimer(() => {
        timer = null;
        const next = pending;
        pending = null;
        if (next !== null) start(next);
      }, delayMs);
    },
    /** Enter: wartende Anfrage sofort senden. */
    flush() {
      if (timer === null) return;
      const next = pending;
      cancelTimer();
      if (next !== null) start(next);
    },
    /** Nachricht search-results; andere Kennung → verworfen. */
    onResults(message) {
      if (!message || message.id !== state.id || state.query === '') return state;
      const error = str(message.error) !== '' ? message.error : state.error;
      state = {
        id: state.id,
        query: state.query,
        names: merge(state.names, message.names).sort(byRank),
        content: merge(state.content, message.content),
        done: message.done === true || error !== null,
        truncated: state.truncated || message.truncated === true,
        scanned: Math.max(state.scanned, int(message.scanned)),
        error,
      };
      changed();
      return state;
    },
    get state() {
      return state;
    },
  };
}

const files = n => (n === 1 ? searchTexts.folder.filesOne : searchTexts.folder.filesMany({ n: formatInteger(n) }));

/**
 * Statuszeile der Ordnersuche (files-tab.js, role="status").
 * @param {{ query: string, names: object[], content: object[], done: boolean, truncated: boolean, scanned: number,
 *           error: string | null }} state
 * @returns {{ kind: 'idle' | 'running' | 'done' | 'none' | 'error', text: string }}
 */
export function searchStatus(state) {
  if (!state || state.query === '') return { kind: 'idle', text: IDLE_TEXT };
  if (str(state.error) !== '') return { kind: 'error', text: state.error };
  if (!state.done) return { kind: 'running', text: searchTexts.folder.running({ files: files(state.scanned) }) };
  if (state.names.length === 0 && state.content.length === 0) return { kind: 'none', text: searchTexts.folder.none({ query: state.query }) };
  const scanned = searchTexts.folder.done({ files: files(state.scanned) });
  return { kind: 'done', text: state.truncated ? `${scanned} ${searchTexts.folder.more}` : scanned };
}

/**
 * Teile eines Ausschnitts mit hervorgehobenem Treffer (Text-Knoten und mark, nie innerHTML – files-tab.js).
 * @param {string} snippet
 * @param {number} start Anfang des Treffers im Ausschnitt (UTF-16)
 * @param {number} length Länge des Treffers
 * @returns {{ text: string, mark: boolean }[]}
 */
export function markRanges(snippet, start, length) {
  const value = str(snippet);
  if (value === '' || !Number.isInteger(start) || !Number.isInteger(length) || start < 0 || length <= 0
      || start >= value.length) {
    return [{ text: value, mark: false }];
  }
  const end = Math.min(value.length, start + length);
  const parts = [
    { text: value.slice(0, start), mark: false },
    { text: value.slice(start, end), mark: true },
    { text: value.slice(end), mark: false },
  ];
  return parts.filter(part => part.text !== '');
}
