// path-links.js – Link-Anbieter für Pfade im Terminaltext und die Anfragen an den Host
// Zweck: Das Hauptterminal macht Pfade als Klartext klickbar, aber erst, wenn der Host bestätigt, dass es Datei oder Ordner
//        gibt (link-check → link-check-result). Dieses Modul liest die Zeile unter dem Zeiger aus dem Puffer von xterm.js,
//        findet Kandidaten (links.js findPathCandidates), fragt den Host und liefert xterm.js die Links.
//        createLinkChecker (Anfragen mit Zwischenspeicher) kennt kein xterm.js; createPathLinkProvider baut darauf auf.
// Stand: 2026-11-25

import { findPathCandidates, linkActionText } from './links.js';

export const MAX_CHECK_ITEMS = 20;
export const MAX_CHECK_TEXT = 1024;
/** Wie lange eine Antwort des Hosts gilt (wie TerminalLinkCache im Host). */
export const CHECK_TTL_MS = 3000;
/** Höchstens so viele Anfragen gleichzeitig offen; weitere Zeilen bekommen vorerst keinen Link. */
export const MAX_OPEN_CHECKS = 6;
/** Eine Anfrage ohne Antwort gilt danach als gescheitert. */
export const CHECK_PENDING_MS = 5000;
const CACHE_LIMIT = 512;
export const MAX_LOGICAL_ROWS = 20;
export const MAX_LOGICAL_CHARS = 2048;
const KINDS = new Set(['markdown', 'file', 'folder']);

/**
 * Anfragen an den Host mit Zwischenspeicher.
 * @param {{ send: (type: string, fields: object) => void, now?: () => number }} deps
 */
export function createLinkChecker({ send, now = () => Date.now() }) {
  const cache = new Map(); // Text → { kind, at }
  const pending = new Map(); // Text → { at, waiters: Array<(kind) => void> }
  const requests = new Map(); // id → { texts, at }
  let nextId = 1;

  function settle(text, kind) {
    const known = KINDS.has(kind) ? kind : null;
    if (cache.size >= CACHE_LIMIT) cache.clear();
    cache.set(text, { kind: known, at: now() });
    const entry = pending.get(text);
    pending.delete(text);
    if (entry) for (const waiter of entry.waiters) waiter(known);
  }

  function prune(t) {
    for (const [id, request] of [...requests]) {
      if (t - request.at <= CHECK_PENDING_MS) continue;
      requests.delete(id);
      for (const text of request.texts) {
        const entry = pending.get(text);
        pending.delete(text);
        if (entry) for (const waiter of entry.waiters) waiter(null); // nicht zwischenspeichern: die nächste Frage darf neu fragen
      }
    }
  }

  function lookupMany(texts, done) {
    const t = now();
    prune(t);
    const unique = [...new Set(texts)];
    const kinds = new Map();
    const toSend = [];
    let waiting = 0;
    const finish = () => done(texts.map(text => kinds.get(text) ?? null));
    const wait = text => {
      waiting++;
      return kind => {
        kinds.set(text, kind);
        if (--waiting === 0) finish();
      };
    };
    for (const text of unique) {
      if (typeof text !== 'string' || text === '' || text.length > MAX_CHECK_TEXT) {
        kinds.set(text, null);
        continue;
      }
      const hit = cache.get(text);
      if (hit && t - hit.at < CHECK_TTL_MS) {
        kinds.set(text, hit.kind);
        continue;
      }
      const open = pending.get(text);
      if (open) {
        open.waiters.push(wait(text));
        continue;
      }
      if (requests.size >= MAX_OPEN_CHECKS || toSend.length >= MAX_CHECK_ITEMS) {
        kinds.set(text, null);
        continue;
      }
      pending.set(text, { at: t, waiters: [wait(text)] });
      toSend.push(text);
    }
    if (toSend.length > 0) {
      const id = nextId++;
      requests.set(id, { texts: toSend, at: t });
      send('link-check', { id, items: toSend });
    }
    if (waiting === 0) finish();
  }

  /** Antwort des Hosts: { id, items: [{ text, kind }] }; unbekannte Kennungen und Einträge ohne Anfrage zählen nicht. */
  function receive(message) {
    const request = message && Number.isInteger(message.id) ? requests.get(message.id) : undefined;
    if (!request) return;
    requests.delete(message.id);
    const answered = new Set();
    for (const item of Array.isArray(message.items) ? message.items : []) {
      if (!item || typeof item.text !== 'string' || !request.texts.includes(item.text) || answered.has(item.text)) continue;
      answered.add(item.text);
      settle(item.text, item.kind);
    }
    for (const text of request.texts) if (!answered.has(text)) settle(text, null);
  }

  return { lookupMany, receive };
}

/**
 * Die logische Zeile um eine Pufferzeile: alle Zeilen, die durch Umbruch (isWrapped) zusammenhängen, als ein Text, dazu je
 * Zeichen die Zelle im Puffer.
 * @param {object} buffer term.buffer.active (getLine(y), 0-basiert)
 * @param {number} row 0-basierte Pufferzeile
 * cutStart/cutEnd: Anfang bzw. Ende der logischen Zeile fehlen (Kappung bei MAX_LOGICAL_ROWS oder MAX_LOGICAL_CHARS, oder
 * die erste Zeile ist selbst umgebrochen, ihr Vorgänger aber nicht mehr im Puffer) – ein Wort dort kann ein Teilstück sein.
 * @returns {{ text: string, map: Array<{ row: number, col: number, width: number }>, cutStart: boolean, cutEnd: boolean } | null}
 */
export function readLogicalLine(buffer, row) {
  const at = buffer.getLine(row);
  if (!at) return null;
  let first = row;
  while (row - first < MAX_LOGICAL_ROWS && buffer.getLine(first)?.isWrapped && buffer.getLine(first - 1)) first--;
  let last = row;
  while (last - first + 1 < MAX_LOGICAL_ROWS && buffer.getLine(last + 1)?.isWrapped) last++;
  const cutStart = !!buffer.getLine(first)?.isWrapped;
  let text = '';
  const map = [];
  let r = first;
  for (; r <= last && text.length < MAX_LOGICAL_CHARS; r++) {
    const line = buffer.getLine(r);
    if (!line) break;
    const wrapsOn = r < last;
    let length = line.length;
    if (!wrapsOn) { // letzte Zeile: leere Zellen am Ende gehören nicht zum Text
      while (length > 0) {
        const cell = line.getCell(length - 1);
        if (cell && (cell.getWidth() === 0 || cell.getChars() !== '')) break;
        length--;
      }
    } else if (length > 0) { // ein breites Zeichen, das nicht mehr passte, lässt die letzte Zelle leer
      const lastCell = line.getCell(length - 1);
      const nextFirst = buffer.getLine(r + 1)?.getCell(0);
      if (lastCell && lastCell.getChars() === '' && nextFirst && nextFirst.getWidth() === 2) length--;
    }
    for (let x = 0; x < length; x++) {
      const cell = line.getCell(x);
      if (!cell) continue;
      const width = cell.getWidth();
      if (width === 0) continue; // zweite Hälfte eines breiten Zeichens
      const chars = cell.getChars() === '' ? ' ' : cell.getChars();
      text += chars;
      for (let k = 0; k < chars.length; k++) map.push({ row: r, col: x, width });
    }
  }
  const cutEnd = r <= last || !!buffer.getLine(last + 1)?.isWrapped;
  return { text, map, cutStart, cutEnd };
}

/** Kandidaten, die an einer Kappung ein Teilstück sein könnten: im ersten Wort bei cutStart, im letzten bei cutEnd. Ein Pfad in Anführungszeichen über die Kappung hinweg bleibt eine bekannte Grenze. */
function cutAway(logical, c) {
  const { text } = logical;
  if (logical.cutStart) {
    const space = text.search(/\s/);
    if (space < 0 || c.start < space) return true;
  }
  if (logical.cutEnd) {
    let space = text.length - 1;
    while (space >= 0 && !/\s/.test(text[space])) space--;
    if (c.end > space + 1 || space < 0) return true;
  }
  return false;
}

/** Bereich in 1-basierten Zellen (xterm.js, Ende eingeschlossen) für die Zeichen start bis end (ausgeschlossen). */
function rangeOf(map, start, end) {
  const a = map[start];
  const b = map[end - 1];
  if (!a || !b) return null;
  return { start: { x: a.col + 1, y: a.row + 1 }, end: { x: b.col + b.width, y: b.row + 1 } };
}

/**
 * @param {{ term: object, send: (type: string, fields: object) => void, onHover?: Function, onLeave?: Function,
 *           activate: (event: object, text: string, kind: string) => void, hintFor?: (kind: string) => string,
 *           checker?: object, now?: () => number }} options
 */
export function createPathLinkProvider({ term, send, onHover, onLeave, activate, hintFor, checker, now }) {
  const lookup = checker ?? createLinkChecker({ send, now });
  const hint = hintFor ?? (kind => linkActionText(kind, {}));
  let disposed = false;

  const provider = {
    provideLinks(y, callback) {
      if (disposed) { callback(undefined); return; }
      let logical = null;
      try {
        logical = readLogicalLine(term.buffer.active, y - 1);
      } catch {
        logical = null;
      }
      if (!logical) { callback(undefined); return; }
      const candidates = [];
      for (const c of findPathCandidates(logical.text)) {
        if (cutAway(logical, c)) continue;
        const range = rangeOf(logical.map, c.start, c.end);
        if (range && range.start.y <= y && range.end.y >= y) candidates.push({ text: c.text, range });
        if (candidates.length >= MAX_CHECK_ITEMS) break;
      }
      if (candidates.length === 0) { callback(undefined); return; }
      lookup.lookupMany(candidates.map(c => c.text), kinds => {
        if (disposed) { callback(undefined); return; }
        const links = [];
        candidates.forEach((c, i) => {
          const kind = kinds[i];
          if (!kind) return;
          const link = {
            range: c.range,
            text: c.text,
            kind,
            hint: hint(kind),
            decorations: { pointerCursor: true, underline: true },
            activate: event => activate(event, c.text, kind),
            hover: event => { if (onHover) onHover(event, link); },
            leave: event => { if (onLeave) onLeave(event, link); },
          };
          links.push(link);
        });
        callback(links.length > 0 ? links : undefined);
      });
    },
  };

  return {
    provider,
    receive: message => lookup.receive(message),
    dispose() { disposed = true; },
  };
}
