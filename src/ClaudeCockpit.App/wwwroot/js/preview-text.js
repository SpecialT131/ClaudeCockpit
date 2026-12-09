// preview-text.js – reine Aufbereitung der Text-Vorschau
// Zweck: Zeilen mit Nummern (toLines), leichte Einfärbung von JSON und XML (colorize), Suche im Reiter, Lage eines Versatzes in den
//        Textabschnitten (locate, createLocator), Lesestelle nach Zeilennummer (anchorOf, scrollTopFor), Größen und
//        Hinweis für große Dateien
//        (formatBytes, truncationNote), „Änderungen“ als Blöcke und die Uhrzeit dazu (formatChangeTime), Steuerbilder für Umbruchzeichen in der Anzeige (breakPictures). text-view.js und
//        preview-pane.js bauen daraus das DOM. Reines Modul ohne DOM (Jint-Tests: PreviewTextTests).
// Stand: 2026-12-06

import { diffLineView } from './detail-format.js';
import { formatInteger, parseTime } from './agent-states.js';
import { formatDayMonth, formatDecimal, formatTime as clockOf } from './format.js';
import { previewTexts as T } from './texts/preview.js';
import { filesTexts } from './texts/files.js';

/** Längere Zeilen werden in der Vorschau gekürzt angezeigt. */
export const PREVIEW_LINE_MAX_CHARS = 10000;
/** JSON und XML werden bis zu dieser Textlänge eingefärbt (256 KiB), darüber als ein Textknoten gezeigt. */
export const COLORIZE_MAX_CHARS = 262144;
/** Höchstzahl der Treffer der Suche im Reiter. */
export const FIND_MAX_HITS = 10000;

/** Text zu den Symbolen der Änderungen – für Screenreader und title. */
export const CHANGE_KIND_TEXT = T.text.kinds;

/** Art der Änderung → Name in ICONS (icons.js); block.symbol trägt diesen Namen. */
export const CHANGE_ICONS = Object.freeze({ created: 'added', modified: 'changed', staged: 'pending', deleted: 'deleted' });
const EMPTY_CHANGES = T.text.emptySession;
const TRUNCATED_CHANGES = T.text.truncatedChanges;

const isHighSurrogate = code => code >= 0xd800 && code <= 0xdbff;

/** Steuerbilder (je ein UTF-16-Zeichen wie das Original) für Zeichen, an denen CSS die Zeile bräche. */
const BREAK_PICTURES = Object.freeze({
  '\r': '\u240d', '\u000b': '\u240b', '\u000c': '\u240c', '\u0085': '\u2424', '\u2028': '\u2424', '\u2029': '\u2424',
});
const BREAK_CHARS = /[\r\u000b\u000c\u0085\u2028\u2029]/g;

/**
 * Anzeige eines Zeilentexts: Umbruchzeichen (Unicode-Klassen BK, CR, NL) als Steuerbild gleicher Länge.
 * @param {string} text
 * @returns {string}
 */
export function breakPictures(text) {
  return typeof text === 'string' ? text.replace(BREAK_CHARS, ch => BREAK_PICTURES[ch]) : '';
}

// ---------------------------------------------------------------------------------------------------------------------
// Zeilen

/**
 * @param {string} text Inhalt der Antwort preview
 * @param {number} firstLine Nummer der ersten gezeigten Zeile (1 ohne Kürzung)
 * @returns {{ no: number, text: string, offset: number, more: number }[]}
 */
export function toLines(text, firstLine) {
  if (typeof text !== 'string' || text === '') return [];
  const first = Number.isInteger(firstLine) && firstLine >= 1 ? firstLine : 1;
  const raw = text.split('\n');
  if (raw[raw.length - 1] === '') raw.pop();
  const lines = [];
  let offset = 0;
  for (let i = 0; i < raw.length; i++) {
    let line = raw[i];
    if (line.endsWith('\r')) line = line.slice(0, -1);
    let more = 0;
    if (line.length > PREVIEW_LINE_MAX_CHARS) {
      let cut = PREVIEW_LINE_MAX_CHARS;
      if (isHighSurrogate(line.charCodeAt(cut - 1))) cut -= 1;
      more = line.length - cut;
      line = line.slice(0, cut);
    }
    lines.push({ no: first + i, text: line, offset, more });
    offset += line.length + 1;
  }
  return lines;
}

// ---------------------------------------------------------------------------------------------------------------------
// Einfärbung

/** Sammelt Teile; gleiche Klassen nebeneinander werden zusammengefasst. */
function partsBuilder() {
  const parts = [];
  return {
    parts,
    push(text, cls) {
      if (text === '') return;
      const last = parts[parts.length - 1];
      if (last && last.cls === cls && cls === '') last.text += text;
      else parts.push({ text, cls });
    },
  };
}

const isDigit = ch => ch >= '0' && ch <= '9';
const isLetter = ch => (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z');
const isSpace = ch => ch === ' ' || ch === '\t' || ch === '\r';
const JSON_PUNCT = new Set(['{', '}', '[', ']', ':', ',']);
const JSON_LITERALS = new Set(['true', 'false', 'null']);

/** Ende eines Textes in Anführungszeichen ab start (Index hinter dem schließenden Zeichen, sonst Zeilenende). */
function quotedEnd(line, start, quote, escapes) {
  let i = start + 1;
  while (i < line.length) {
    const ch = line[i];
    if (escapes && ch === '\\') i += 2;
    else if (ch === quote) return i + 1;
    else i += 1;
  }
  return line.length;
}

function colorizeJson(line) {
  const out = partsBuilder();
  let i = 0;
  while (i < line.length) {
    const ch = line[i];
    if (ch === '"') {
      const end = quotedEnd(line, i, '"', true);
      let j = end;
      while (j < line.length && isSpace(line[j])) j++;
      out.push(line.slice(i, end), line[j] === ':' ? 'key' : 'string');
      i = end;
    } else if (JSON_PUNCT.has(ch)) {
      out.push(ch, 'punct');
      i += 1;
    } else if (isDigit(ch) || (ch === '-' && isDigit(line[i + 1] ?? ''))) {
      const m = /^-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?/.exec(line.slice(i, i + 64));
      out.push(m[0], 'number');
      i += m[0].length;
    } else if (isLetter(ch)) {
      let j = i;
      while (j < line.length && isLetter(line[j])) j++;
      const word = line.slice(i, j);
      out.push(word, JSON_LITERALS.has(word) ? 'literal' : '');
      i = j;
    } else {
      out.push(ch, '');
      i += 1;
    }
  }
  return out.parts;
}

const isXmlName = ch => isLetter(ch) || isDigit(ch) || ch === '_' || ch === ':' || ch === '-' || ch === '.' || ch > '\u007f';

/** Ende eines Abschnitts mit Endmarke (Index hinter der Marke) oder -1. */
function closing(line, from, mark) {
  const at = line.indexOf(mark, from);
  return at < 0 ? -1 : at + mark.length;
}

function colorizeXml(line, state) {
  const out = partsBuilder();
  let i = 0;
  while (i < line.length) {
    if (state.inComment || state.inCdata) {
      const comment = state.inComment;
      // Beginnt der Kommentar hier, zählt sein eigenes „<!--“ nicht als Teil der Endmarke („<!-->“).
      const from = comment && line.startsWith('<!--', i) ? i + 4 : i;
      const end = closing(line, from, comment ? '-->' : ']]>');
      const stop = end < 0 ? line.length : end;
      out.push(line.slice(i, stop), comment ? 'comment' : 'string');
      if (end >= 0) {
        state.inComment = false;
        state.inCdata = false;
      }
      i = stop;
      continue;
    }
    const ch = line[i];
    if (state.inTag) {
      if (ch === '>' || (ch === '/' && line[i + 1] === '>') || (ch === '?' && line[i + 1] === '>')) {
        const mark = ch === '>' ? '>' : ch + '>';
        out.push(mark, 'tag');
        state.inTag = false;
        i += mark.length;
      } else if (ch === '"' || ch === "'") {
        const end = quotedEnd(line, i, ch, false);
        out.push(line.slice(i, end), 'string');
        i = end;
      } else if (ch === '=') {
        out.push(ch, 'punct');
        i += 1;
      } else if (isXmlName(ch)) {
        let j = i;
        while (j < line.length && isXmlName(line[j])) j++;
        out.push(line.slice(i, j), 'attr');
        i = j;
      } else {
        out.push(ch, '');
        i += 1;
      }
      continue;
    }
    if (ch !== '<') {
      const next = line.indexOf('<', i);
      const stop = next < 0 ? line.length : next;
      out.push(line.slice(i, stop), '');
      i = stop;
      continue;
    }
    if (line.startsWith('<!--', i)) {
      state.inComment = true;
      continue; // der Kommentar samt Marke läuft über den Zweig oben
    }
    if (line.startsWith('<![CDATA[', i)) {
      const end = closing(line, i + 9, ']]>');
      const stop = end < 0 ? line.length : end;
      out.push(line.slice(i, stop), 'string');
      state.inCdata = end < 0;
      i = stop;
      continue;
    }
    let j = i + 1;
    if (line[j] === '/' || line[j] === '?' || line[j] === '!') j++;
    const nameStart = j;
    while (j < line.length && isXmlName(line[j])) j++;
    if (j === nameStart) {
      out.push(line.slice(i, j), '');
      i = j;
      continue;
    }
    out.push(line.slice(i, j), 'tag');
    state.inTag = true;
    i = j;
  }
  return out.parts;
}

/**
 * Teilt eine Zeile in gefärbte Abschnitte, ohne sie zu verändern.
 * @param {string} line angezeigte Zeile
 * @param {'json' | 'xml' | string} kind textFlavor der Datei; andere Arten bleiben ungefärbt
 * @param {{ inComment?: boolean, inCdata?: boolean, inTag?: boolean }} [state] XML: Zustand von Zeile zu Zeile
 * @returns {{ text: string, cls: string }[]}
 */
export function colorize(line, kind, state) {
  const text = typeof line === 'string' ? line : '';
  if (text === '') return [];
  if (kind === 'json') return colorizeJson(text);
  if (kind !== 'xml') return [{ text, cls: '' }];
  const st = state && typeof state === 'object' ? state : {};
  st.inComment = st.inComment === true;
  st.inCdata = st.inCdata === true;
  st.inTag = st.inTag === true;
  return colorizeXml(text, st);
}

// ---------------------------------------------------------------------------------------------------------------------
// Suche

/** Kleinschreibung, die die Länge nicht ändert (Versätze bleiben gültig). */
export function lowerKeepLength(s) {
  const text = typeof s === 'string' ? s : '';
  const lower = text.toLowerCase();
  if (lower.length === text.length) return lower;
  let out = '';
  for (const ch of text) {
    const low = ch.toLowerCase();
    out += low.length === ch.length ? low : ch;
  }
  return out;
}

/**
 * Alle Treffer ohne Groß- und Kleinschreibung, ohne Überlappung, höchstens FIND_MAX_HITS.
 * @param {{ no: number, text: string }[]} lines
 * @returns {{ line: number, start: number, length: number }[]} line = Zeilennummer (no)
 */
export function findAll(lines, query) {
  const needle = lowerKeepLength(query);
  if (needle === '' || !Array.isArray(lines)) return [];
  const hits = [];
  for (const line of lines) {
    const hay = lowerKeepLength(line.text);
    let at = hay.indexOf(needle);
    while (at >= 0) {
      hits.push({ line: line.no, start: at, length: needle.length });
      if (hits.length >= FIND_MAX_HITS) return hits;
      at = hay.indexOf(needle, at + needle.length);
    }
  }
  return hits;
}

/**
 * Lage eines Versatzes in aufeinanderfolgenden Abschnitten (Textknoten): an einer Grenze der Anfang des nächsten
 * Abschnitts mit Text; über das Ende der letzte Abschnitt an seinem Ende.
 * @param {number[]} lengths Längen der Abschnitte
 * @returns {{ index: number, offset: number }} index -1 ohne Abschnitte
 */
export function locate(lengths, offset) {
  if (!Array.isArray(lengths) || lengths.length === 0) return { index: -1, offset: 0 };
  const at = Math.max(0, Number.isFinite(offset) ? offset : 0);
  let start = 0;
  for (let i = 0; i < lengths.length; i++) {
    if (at < start + lengths[i]) return { index: i, offset: at - start };
    start += lengths[i];
  }
  const last = lengths.length - 1;
  return { index: last, offset: lengths[last] };
}

/** Wie locate, für viele Abfragen (binäre Suche über die aufsummierten Enden). */
export function createLocator(lengths) {
  const list = Array.isArray(lengths) ? lengths : [];
  const ends = [];
  let sum = 0;
  for (const length of list) ends.push((sum += length));
  return offset => {
    if (list.length === 0) return { index: -1, offset: 0 };
    const at = Math.max(0, Number.isFinite(offset) ? offset : 0);
    let lo = 0;
    let hi = ends.length;
    while (lo < hi) {
      const mid = (lo + hi) >> 1;
      if (ends[mid] > at) hi = mid;
      else lo = mid + 1;
    }
    if (lo === ends.length) return { index: list.length - 1, offset: list[list.length - 1] };
    return { index: lo, offset: at - (ends[lo] - list[lo]) };
  };
}

/**
 * Treffer über aufeinanderfolgende Textabschnitte hinweg:
 * die Abschnitte gelten als ein Text (**Pl**an findet „Plan“); ohne Groß- und Kleinschreibung, ohne Überlappung,
 * höchstens FIND_MAX_HITS. Anfang wie locate (an einer Grenze der nächste Abschnitt mit Text), Ende ausschließlich im
 * Abschnitt des letzten Zeichens – passend für Range.setStart/setEnd.
 * @param {string[]} segments Texte der Abschnitte (kein Text zählt als leer)
 * @returns {{ startIndex: number, startOffset: number, endIndex: number, endOffset: number }[]}
 */
export function findInSegments(segments, query) {
  const needle = lowerKeepLength(query);
  if (needle === '' || !Array.isArray(segments) || segments.length === 0) return [];
  const texts = segments.map(segment => (typeof segment === 'string' ? segment : ''));
  const hay = lowerKeepLength(texts.join(''));
  const at = createLocator(texts.map(text => text.length));
  const hits = [];
  let from = hay.indexOf(needle);
  while (from >= 0) {
    const start = at(from);
    const end = at(from + needle.length - 1);
    hits.push({ startIndex: start.index, startOffset: start.offset, endIndex: end.index, endOffset: end.offset + 1 });
    if (hits.length >= FIND_MAX_HITS) break;
    from = hay.indexOf(needle, from + needle.length);
  }
  return hits;
}

// ---------------------------------------------------------------------------------------------------------------------
// Lesestelle

/** Oberste sichtbare Zeile (Nummer der Datei) und Rest in Pixeln. */
export function anchorOf(scrollTop, lineHeight, firstLine) {
  const top = Math.max(0, Number.isFinite(scrollTop) ? scrollTop : 0);
  const lh = lineHeight > 0 ? lineHeight : 1;
  const index = Math.floor(top / lh);
  return { line: (Number.isInteger(firstLine) ? firstLine : 1) + index, offset: top - index * lh };
}

/** Bildlauf (ohne Rand) für den Anfang einer Zeile; eine weggefallene Zeile → 0. */
export function scrollTopFor(line, lineHeight, firstLine) {
  const index = line - (Number.isInteger(firstLine) ? firstLine : 1);
  return Number.isFinite(index) && index > 0 ? index * lineHeight : 0;
}

// ---------------------------------------------------------------------------------------------------------------------
// Größen und Hinweise

const UNITS = ['KB', 'MB', 'GB', 'TB'];

/** Eine Nachkommastelle mit Komma (ohne toFixed). */
function oneDecimal(value) {
  const tenths = Math.round(value * 10);
  return formatDecimal(tenths / 10, 1);
}

/** 512 → „512 Byte“, 1536 → „1,5 KB“, 12 900 000 → „12,3 MB“. */
export function formatBytes(n) {
  const bytes = Number.isFinite(n) && n > 0 ? n : 0;
  if (bytes < 1024) return T.text.bytes({ n: bytes, text: formatInteger(bytes) });
  let value = bytes / 1024;
  let unit = 0;
  while (unit < UNITS.length - 1 && Math.round(value * 10) >= 10240) {
    value /= 1024;
    unit += 1;
  }
  return `${oneDecimal(value)} ${UNITS[unit]}`;
}

/** Hinweis im Reiter, wenn nur das Ende einer großen Datei gezeigt wird; sonst ''. */
export function truncationNote(message) {
  if (!message || message.truncated !== true) return '';
  const first = Number.isInteger(message.firstLine) && message.firstLine >= 1 ? message.firstLine : 1;
  return T.text.bigFile({ size: formatBytes(message.totalBytes), first: formatInteger(first) });
}

// ---------------------------------------------------------------------------------------------------------------------
// Änderungen

/**
 * Zeit einer Änderung in Ortszeit: heute „HH:MM“, sonst „TT.MM. HH:MM“; ungültig → ''.
 * @param {string | number} value ISO-Zeit (at) oder Millisekunden
 * @param {number} nowMs jetzt (Date.now())
 */
export function formatChangeTime(value, nowMs) {
  const ms = parseTime(value);
  if (ms === null) return '';
  const at = new Date(ms);
  const now = new Date(Number.isFinite(nowMs) ? nowMs : ms);
  const clock = clockOf(at);
  const today = at.getFullYear() === now.getFullYear() && at.getMonth() === now.getMonth() && at.getDate() === now.getDate(); // format-ok: Rechnung
  return today ? clock : `${formatDayMonth(at)} ${clock}`;
}

const count = n => (Number.isFinite(n) && n > 0 ? Math.round(n) : 0);

/**
 * Darstellung einer Antwort file-changes für den Reiter „Änderungen“.
 * @param {{ path: string, changes: object[] | null, truncated: boolean }} fileChanges
 * @param {(at: string) => string} formatTime
 * @returns {{ blocks: { symbol: string, title: string, meta: string, line: number,
 *             rows: { text: string, cls: string }[] }[], note: string, empty: boolean }}
 */
export function changeView(fileChanges, formatTime) {
  const changes = fileChanges && Array.isArray(fileChanges.changes) ? fileChanges.changes.filter(c => c && typeof c === 'object') : [];
  if (changes.length === 0) return { blocks: [], note: EMPTY_CHANGES, empty: true };
  const time = typeof formatTime === 'function' ? formatTime : () => '';
  const blocks = changes.map(change => {
    const when = time(change.at);
    const delta = `+${count(change.added)} −${count(change.removed)}`;
    const name = typeof change.name === 'string' && change.name !== '' ? change.name
      : typeof change.agentId === 'string' && change.agentId !== '' ? change.agentId : T.text.unknownAgent;
    return {
      symbol: CHANGE_ICONS[change.kind] ?? CHANGE_ICONS.modified,
      title: name,
      meta: typeof when === 'string' && when !== '' ? `${when} · ${delta}` : delta,
      line: Number.isInteger(change.line) && change.line >= 1 ? change.line : 1,
      rows: Array.isArray(change.diff) ? change.diff.map(diffLineView) : [],
    };
  });
  return { blocks, note: fileChanges.truncated === true ? TRUNCATED_CHANGES : '', empty: false };
}

const EMPTY_HEAD = T.text.emptyHead;
const HUNK = /^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@/;

const isCount = value => Number.isInteger(value) && value >= 0;

/**
 * Darstellung einer Antwort git-diff (Quelle „Gegen HEAD“) in der Form von changeView. +n −m im Kopf aus added/removed
 * des Hosts; fehlen
 * sie oder ist einer keine ganze Zahl ≥ 0 (älterer Host), zählt die Seite die gelieferten Zeilen.
 * @param {{ path: string, lines: { op: string, text: string }[] | null, added?: number, removed?: number,
 *           error: string | null }} message
 * @param {{ gitKind?: string | null }} [options] gitKind: Art der Datei in git.changed; 'deleted' → Symbol „gelöscht“
 * @returns {{ blocks: object[], note: string, empty: boolean, level: 'info' | 'warn' }}
 */
export function headDiffView(message, { gitKind = null } = {}) {
  const error = message && typeof message.error === 'string' && message.error !== '' ? message.error : null;
  if (error !== null) return { blocks: [], note: T.text.headError({ error }), empty: true, level: 'warn' };
  const lines = message && Array.isArray(message.lines) ? message.lines.filter(l => l && typeof l === 'object') : [];
  if (lines.length === 0) return { blocks: [], note: EMPTY_HEAD, empty: true, level: 'info' };
  let added = 0;
  let removed = 0;
  let line = null;
  let context = 0;
  let counting = false; // nach dem ersten Kopf: führende Kontextzeilen zählen, bis die erste Änderung kommt
  let changed = false;
  for (const entry of lines) {
    if (entry.op === '+') added++;
    else if (entry.op === '-') removed++;
    if (counting) {
      if (entry.op === ' ') context++;
      else { counting = false; changed = entry.op === '+' || entry.op === '-'; }
    }
    if (entry.op === '@' && line === null && typeof entry.text === 'string') {
      const hunk = HUNK.exec(entry.text);
      if (hunk) { line = Math.max(1, Number(hunk[1])); counting = true; }
    }
  }
  if (line !== null && changed) line += context; // ohne Änderung (nur Kontext, Binärdatei): +c
  if (isCount(message.added) && isCount(message.removed)) {
    added = message.added;
    removed = message.removed;
  }
  return {
    blocks: [{ symbol: gitKind === 'deleted' ? CHANGE_ICONS.deleted : CHANGE_ICONS.modified, title: filesTexts.changes.headText, meta: `+${added} −${removed}`, line: line ?? 1, rows: lines.map(diffLineView) }],
    note: '',
    empty: false,
    level: 'info',
  };
}

/**
 * Quellen der Ansicht „Änderungen“ eines Reiters.
 * @param {{ hasChanges: boolean, gitOk: boolean, gitKind: string | null, current: string }} state hasChanges: das
 *        Workfile hat gespeicherte Änderungen; gitOk: letzte Nachricht git mit state ok; gitKind: Art der Datei in
 *        git.changed (null = nicht als geändert gemeldet); current: gezeigte bzw. gemerkte Quelle
 * @returns {{ both: boolean, offer: boolean, source: 'session' | 'head' }} both: Umschalter „In der Sitzung | Gegen
 *          HEAD“; offer: „Änderungen“ anbieten; source: Quelle beim Wechsel nach „Änderungen“
 */
export function changeSources(state) {
  const { hasChanges, gitOk, gitKind, current } = state ?? {};
  const session = hasChanges === true;
  const head = gitOk === true && gitKind !== 'untracked';
  const listed = head && typeof gitKind === 'string' && gitKind !== '';
  let source;
  if (current === 'head') source = head || !session ? 'head' : 'session';
  else source = session || !listed ? 'session' : 'head';
  return { both: session && head, offer: session || listed, source };
}
