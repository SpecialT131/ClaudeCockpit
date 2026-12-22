// central-format.js – reine Aufbereitung der Zeilen der Zentrale
// Stand: 2026-12-22

import { barLevel, toMs } from './usage-format.js';
import { formatDate, formatDateShort, formatDayMonth, formatTime, weekdayShort } from './format.js';
import { centralListTexts as T } from './texts/central-list.js';

/** Symbole der Zentrale. */
export const CENTRAL_ICONS = Object.freeze({
  waiting: '\uEA8F',
  running: '\uE895',
  done: '\uE930',
  idle: '\uE708',
  ended: '\uE71A',
  past: '\uEA3A',
  unknown: '\uE9CE',
  terminal: '\uE756',
  background: '\uE81E',
  attached: '\uE71B',
  folder: '\uE8B7',
  all: '\uE8A9',
  expanded: '\uE70D',
  collapsed: '\uE76C',
  more: '\uE712',
  // Lage im Rahmen und Nebeneinander
  inFrame: '\uE9A6',
  side: '\uF57C',
  release: '\uE78B',
  // Gruppe „Aufgaben“ (Gestaltungsnachtrag „Gruppe Aufgaben“ 5): Kopf der Gruppe, Marke „Fehler“, „Im Cockpit offen“
  tasks: '\uE916',
  error: '\uEA39',
  inCockpit: '\uE7C4',
});

const STATES = Object.freeze({
  waiting: Object.freeze({ label: T.states.waiting, cls: 'waiting', icon: CENTRAL_ICONS.waiting }),
  working: Object.freeze({ label: T.states.working, cls: 'running', icon: CENTRAL_ICONS.running }),
  done: Object.freeze({ label: T.states.done, cls: 'done', icon: CENTRAL_ICONS.done }),
  idle: Object.freeze({ label: T.states.idle, cls: 'idle', icon: CENTRAL_ICONS.idle }),
});
const ENDED = Object.freeze({ label: T.ended, cls: 'ended', icon: CENTRAL_ICONS.ended });
const PAST = Object.freeze({ label: T.past, cls: 'past', icon: CENTRAL_ICONS.past });
/** Verwaiste Hintergrund-Sitzung (open gone: ohne Prozess und Protokoll): steht wie eine frühere, ist nicht mehr zu öffnen. */
const GONE = Object.freeze({ label: T.gone, cls: 'past', icon: CENTRAL_ICONS.past });
const UNKNOWN_WORD = T.states.unknown;

const MARKS = Object.freeze({
  attached: Object.freeze({ kind: 'attached', label: T.marks.attached, icon: CENTRAL_ICONS.attached,
    title: T.marks.attachedTitle }),
  terminal: Object.freeze({ kind: 'terminal', label: T.marks.terminal, icon: CENTRAL_ICONS.terminal, title: T.marks.terminalTitle }),
  background: Object.freeze({ kind: 'background', label: T.marks.background, icon: CENTRAL_ICONS.background, title: T.marks.backgroundTitle }),
});

const RANKS = Object.freeze({ waiting: 0, running: 1, done: 2, idle: 3, unknown: 4, ended: 5, past: 6 });
const ACTIVE_STATES = new Set(['working', 'waiting', 'done', 'idle']);
const LIVE_SOURCES = new Set(['cockpit', 'terminal', 'background']);
const PERIOD_DAYS = Object.freeze({ today: 1, '7d': 7, '30d': 30 });
const DAY_MS = 24 * 60 * 60 * 1000;
const UNKNOWN_FOLDER = T.list.unknownFolder;
const UNKNOWN_TIME = T.list.unknownTime;
const NO_TITLE = T.list.noTitle;

const own = (object, key) => Object.prototype.hasOwnProperty.call(object, key);
const isText = value => typeof value === 'string' && value !== '';

/** Gültige Zeile aus central-state: Objekt mit nicht leerer sessionId. */
function isRow(row) {
  return row !== null && typeof row === 'object' && isText(row.sessionId);
}

// ---------- Zustand und Marke ----------

/** Marke „Angehängt“, „Terminal“ oder „Hintergrund“ (6.13), sonst null. */
function markOf(row) {
  if (row.attached === true) return MARKS.attached;
  if (row.source === 'terminal') return MARKS.terminal;
  if (row.source === 'background' || row.open === 'gone') return MARKS.background;
  return null;
}

/** Wort, Klasse, Symbol und Marke einer Zeile. */
export function formatState(row) {
  const r = row !== null && typeof row === 'object' ? row : {};
  const state = typeof r.state === 'string' ? r.state : '';
  let view;
  if (r.open === 'gone') view = GONE;
  else if (own(STATES, state)) view = STATES[state];
  else if (state === 'ended') view = r.source === 'past' && r.endedCockpit !== true ? PAST : ENDED;
  else view = { label: state !== '' ? state : UNKNOWN_WORD, cls: 'unknown', icon: CENTRAL_ICONS.unknown };
  return { label: view.label, cls: view.cls, icon: view.icon, mark: markOf(r) };
}

/** Rang für die Folge in einem Projekt. */
export function stateRank(row) {
  return RANKS[formatState(row).cls];
}

/** Offen und in einem der vier Zustände („Nur aktive“). */
export function isActiveRow(row) {
  return isRow(row) && ACTIVE_STATES.has(row.state) && LIVE_SOURCES.has(row.source);
}

/** Offen: open gesetzt und weder notOpen noch gone, oder eine lebende Quelle. */
export function isOpenRow(row) {
  if (!isRow(row)) return false;
  return (isText(row.open) && row.open !== 'notOpen' && row.open !== 'gone') || LIVE_SOURCES.has(row.source);
}

// ---------- Zeiten ----------

/** Abstand zu UTC in Minuten (UTC − Ortszeit) für den Zeitpunkt ms. */
function offsetOf(ms, tz) {
  const minutes = typeof tz === 'function' ? Number(tz(ms)) : new Date(ms).getTimezoneOffset();
  return Number.isFinite(minutes) ? minutes : 0;
}

/** Teile der Ortszeit und die Nummer des Kalendertags. */
function localParts(ms, tz) {
  const shifted = ms - offsetOf(ms, tz) * 60 * 1000;
  const d = new Date(shifted);
  return {
    year: d.getUTCFullYear(),
    month: d.getUTCMonth() + 1,
    day: d.getUTCDate(),
    weekday: d.getUTCDay(),
    hour: d.getUTCHours(),
    minute: d.getUTCMinutes(),
    dayNumber: Math.floor(shifted / DAY_MS),
  };
}

// Teile der Ortszeit als Datum-Ersatz für format.js (nur die Leser, die format.js braucht; kein Umweg über die Zeitzone des Rechners).
const asDate = p => ({
  getFullYear: () => p.year, getMonth: () => p.month - 1, getDate: () => p.day, getDay: () => p.weekday, getHours: () => p.hour, getMinutes: () => p.minute,
});
const clock = p => formatTime(asDate(p));
const dayMonth = p => formatDayMonth(asDate(p));
const dayYear = p => formatDateShort(asDate(p));

/** Zeitpunkt und „jetzt“ in Ortszeit, dazu der Abstand in Kalendertagen; ungültig → null. */
function compare(value, now, tz) {
  const ms = toMs(value);
  if (ms === null || !Number.isFinite(now)) return null;
  const p = localParts(ms, tz);
  const n = localParts(now, tz);
  return { p, n, days: n.dayNumber - p.dayNumber };
}

/** Zeit in der Zeile: „14:02“, „gestern“, „17.11.“, „17.11.25“ (6.5). */
export function rowTime(iso, now, tz) {
  const c = compare(iso, now, tz);
  if (!c) return '';
  if (c.days === 0) return clock(c.p);
  if (c.days === 1) return T.times.yesterday;
  return c.p.year === c.n.year ? dayMonth(c.p) : dayYear(c.p);
}

/** Art der Zeit in der Zeile: 'time' (heute), 'yesterday', 'date' (früher), ungültig ''; unabhängig vom Wortlaut von rowTime. */
export function rowTimeKind(iso, now, tz) {
  const c = compare(iso, now, tz);
  if (!c) return '';
  return c.days === 0 ? 'time' : c.days === 1 ? 'yesterday' : 'date';
}

/** Zeit für Namen: „14:02“, „gestern 21:30“, „17.11. 21:30“, „17.11.25 21:30“. */
export function whenText(iso, now, tz) {
  const c = compare(iso, now, tz);
  if (!c) return '';
  if (c.days === 0) return clock(c.p);
  if (c.days === 1) return T.times.yesterdayAt({ clock: clock(c.p) });
  return c.p.year === c.n.year ? `${dayMonth(c.p)} ${clock(c.p)}` : `${dayYear(c.p)} ${clock(c.p)}`;
}

/** „heute 14:02“, „gestern 21:30“, „Di 17.11.2026, 21:30“ (Fakten der Detailseite). */
export function longWhenText(iso, now, tz) {
  const c = compare(iso, now, tz);
  if (!c) return '';
  if (c.days === 0) return T.times.todayAt({ clock: clock(c.p) });
  if (c.days === 1) return T.times.yesterdayAt({ clock: clock(c.p) });
  return `${weekdayShort(asDate(c.p))} ${formatDate(asDate(c.p))}, ${clock(c.p)}`;
}

/** Name eines Tages: „Heute“, „Gestern“, „Mi 18.11.“, anderes Jahr „Mi 18.11.25“. */
export function dayLabel(ms, now, tz) {
  const c = compare(ms, now, tz);
  if (!c) return UNKNOWN_TIME;
  if (c.days === 0) return T.times.dayToday;
  if (c.days === 1) return T.times.dayYesterday;
  const day = weekdayShort(asDate(c.p));
  return c.p.year === c.n.year ? `${day} ${dayMonth(c.p)}` : `${day} ${dayYear(c.p)}`;
}

/** Chip „Zustand“ der Detailseite. */
export function stateChip(row, now, tz) {
  const view = formatState(row);
  const r = row !== null && typeof row === 'object' ? row : {};
  const when = whenText(r.lastActivity, now, tz);
  switch (view.cls) {
    case 'waiting': return when ? T.chip.waitingSince({ when }) : T.chip.waiting;
    case 'running': return when ? T.chip.runningSince({ when }) : T.chip.running;
    case 'done': return when ? T.chip.doneAt({ when }) : T.chip.done;
    case 'idle': return when ? T.chip.idleSince({ when }) : T.chip.idle;
    case 'ended': return when ? T.chip.endedAt({ when }) : T.chip.ended;
    case 'past': {
      const long = longWhenText(r.lastActivity, now, tz);
      const word = r.open === 'gone' ? T.chip.unopenable : T.chip.earlier;
      return long ? T.chip.lastActive({ word, when: long }) : word;
    }
    default: return view.label;
  }
}

// ---------- Titel, Ordner, Kontext ----------

/** Letzter Teil eines Pfads; „C:\“ bleibt „C:\“; kein Text → ''. */
export function folderName(path) {
  if (typeof path !== 'string' || path === '') return '';
  const trimmed = path.replace(/[\\/]+$/, '');
  if (trimmed === '') return path;
  if (/^[A-Za-z]:$/.test(trimmed)) return `${trimmed}\\`;
  const at = Math.max(trimmed.lastIndexOf('\\'), trimmed.lastIndexOf('/'));
  return trimmed.slice(at + 1);
}

/** Schlüssel eines Ordners zum Vergleich: „/“ wird „\“, „\“ am Ende fällt weg (außer „C:\“), Kleinschreibung; leer → null. */
export function folderKey(path) {
  if (typeof path !== 'string' || path.trim() === '') return null;
  let p = path.replace(/\//g, '\\');
  while (p.length > 1 && p.endsWith('\\') && !/^[A-Za-z]:\\$/.test(p) && p !== '\\\\') p = p.slice(0, -1);
  return p.toLowerCase();
}

/** Titel der Zeile: title, sonst Kurzform des Ordners, sonst „Sitzung“. */
export function sessionTitle(row) {
  if (!row || typeof row !== 'object') return NO_TITLE;
  if (typeof row.title === 'string' && row.title.trim() !== '') return row.title;
  const name = folderName(row.cwd);
  return name !== '' ? name : NO_TITLE;
}

/** Anteil des Kontexts eines Cockpits in Prozent mit Stufe; ohne Fenstergröße oder außerhalb eines Cockpits null. */
export function contextView(row) {
  if (!isRow(row) || row.source !== 'cockpit' || !row.context || typeof row.context !== 'object') return null;
  const { used, size } = row.context;
  if (typeof used !== 'number' || !Number.isFinite(used) || typeof size !== 'number' || !Number.isFinite(size) || size <= 0) return null;
  const percent = Math.max(0, Math.round((used / size) * 100));
  return { percent, level: barLevel(percent) };
}

// ---------- Filter ----------

const fold = value => (typeof value === 'string' ? value.toLowerCase() : '');
const needleOf = query => (typeof query === 'string' ? query.trim().toLowerCase() : '');

export function inPeriod(value, period, now, tz) {
  if (!own(PERIOD_DAYS, period)) return true;
  const c = compare(value, now, tz);
  return c !== null && c.days < PERIOD_DAYS[period];
}

/** Zeilen nach Suche, Zeitraum und „Nur aktive“ (Regeln im Kopf). */
export function filterCentralRows(rows, filter, now, tz) {
  const { query = '', period = 'all', onlyActive = false } = filter && typeof filter === 'object' ? filter : {};
  const needle = needleOf(query);
  const list = Array.isArray(rows) ? rows : [];
  return list.filter(row => isRow(row)
    && (onlyActive !== true || isActiveRow(row))
    && (isOpenRow(row) || inPeriod(row.lastActivity, period, now, tz))
    && (needle === '' || fold(row.title).includes(needle) || fold(row.cwd).includes(needle)));
}

/** Ordner der Ordnerliste nach Suche und „Nur aktive“ (Regeln im Kopf). */
export function filterFolders(folders, filter) {
  const { query = '', onlyActive = false } = filter && typeof filter === 'object' ? filter : {};
  if (onlyActive === true) return [];
  const needle = needleOf(query);
  const list = Array.isArray(folders) ? folders : [];
  return list.filter(f => f !== null && typeof f === 'object' && isText(f.path) && folderKey(f.path) !== null
    && (needle === '' || fold(f.path).includes(needle) || fold(f.name).includes(needle)));
}

// ---------- Folge und Gruppen ----------

/** Zeitpunkt der letzten Aktivität in ms oder null. */
const lastOf = row => toMs(row.lastActivity);

/** Jüngste zuerst, ohne Zeit zuletzt. */
function byTimeDesc(a, b) {
  if (a === b) return 0;
  if (a === null) return 1;
  if (b === null) return -1;
  return b - a;
}

/** Zeilen ohne doppelte Kennung (Groß/Klein egal; die erste gewinnt). */
function unique(rows) {
  const seen = new Set();
  const out = [];
  for (const row of Array.isArray(rows) ? rows : []) {
    if (!isRow(row)) continue;
    const id = row.sessionId.toLowerCase();
    if (seen.has(id)) continue;
    seen.add(id);
    out.push(row);
  }
  return out;
}

/** Sitzungen nach Zustand, dann Zeit. */
export function sortSessions(rows) {
  const list = (Array.isArray(rows) ? rows : []).filter(isRow);
  const keyed = list.map((row, index) => ({ row, index, rank: stateRank(row), last: lastOf(row) }));
  keyed.sort((a, b) => a.rank - b.rank || byTimeDesc(a.last, b.last) || a.index - b.index);
  return keyed.map(item => item.row);
}

function newProject(key, path, index) {
  return { key: `p:${key}`, cwd: path, name: folderName(path), branch: null, exists: true, lastUsed: null,
    last: null, lastMs: null, when: '', waiting: 0, running: 0, unknown: false, hidden: false, open: false, sessions: [], index };
}

/** Projekte aus Zeilen und Ordnerliste (Regeln im Kopf). */
export function groupByProject(rows, recent, now, options = {}) {
  const { selected = null, tz, runs = null, hiddenKeys = null, openKeys = null } = options && typeof options === 'object' ? options : {};
  const withRuns = Array.isArray(runs);
  const projects = new Map();
  const orphans = [];
  for (const f of Array.isArray(recent) ? recent : []) {
    if (!f || typeof f !== 'object' || !isText(f.path)) continue;
    const key = folderKey(f.path);
    if (key === null || projects.has(key)) continue;
    const p = newProject(key, f.path, projects.size);
    if (isText(f.name)) p.name = f.name;
    p.branch = isText(f.branch) ? f.branch : null;
    p.exists = f.exists !== false;
    p.lastUsed = isText(f.lastUsed) && toMs(f.lastUsed) !== null ? f.lastUsed : null;
    projects.set(key, p);
  }
  for (const row of unique(rows)) {
    const key = folderKey(row.cwd);
    if (key === null) {
      orphans.push(row);
      continue;
    }
    let p = projects.get(key);
    if (!p) {
      p = newProject(key, row.cwd, projects.size);
      projects.set(key, p);
    }
    p.sessions.push(row);
  }
  // Läufe automatischer Aufgaben (Gestaltungsnachtrag „Gruppe Aufgaben“ 4.5): ein Projekt je Ordner, auch nur mit Läufen; ein Lauf
  // ohne Ordner gehört zu keinem Projekt (die Liste zeigt ihn gesondert).
  if (withRuns) {
    for (const p of projects.values()) p.runs = [];
    for (const run of runs) {
      const key = run && typeof run === 'object' ? folderKey(run.folder) : null;
      if (key === null) continue;
      let p = projects.get(key);
      if (!p) {
        p = newProject(key, run.folder, projects.size);
        p.runs = [];
        projects.set(key, p);
      }
      p.runs.push(run);
    }
  }
  if (hiddenKeys instanceof Map) {
    for (const [key, path] of hiddenKeys) {
      let p = projects.get(key);
      if (!p) {
        p = newProject(key, path, projects.size);
        p.onlyHidden = true;
        if (withRuns) p.runs = [];
        projects.set(key, p);
      }
      p.hidden = true;
    }
  }
  const branchKey = selectedFolder(selected, rows);
  const list = [];
  for (const [key, p] of projects) {
    p.open = openKeys instanceof Set && openKeys.has(key);
    p.sessions = sortSessions(p.sessions);
    let latest = null;
    for (const s of p.sessions) {
      const ms = lastOf(s);
      if (ms !== null && (latest === null || ms > latest.ms)) latest = { ms, iso: s.lastActivity };
      const cls = formatState(s).cls;
      if (cls === 'waiting') p.waiting++;
      else if (cls === 'running') p.running++;
    }
    // Läufe zählen für „zuletzt aktiv“ (ihr Ende, laufend ihr Beginn), nie für wartet/läuft.
    for (const run of withRuns ? p.runs : []) {
      const iso = toMs(run.ended) !== null ? run.ended : run.started;
      const ms = toMs(iso);
      if (ms !== null && (latest === null || ms > latest.ms)) latest = { ms, iso };
    }
    if (latest === null && p.lastUsed !== null) latest = { ms: toMs(p.lastUsed), iso: p.lastUsed };
    p.last = latest ? latest.iso : null;
    p.lastMs = latest ? latest.ms : null;
    p.when = rowTime(p.last, now, tz);
    if (branchKey !== null && branchKey === key) p.branch = selected.branch;
    delete p.lastUsed;
    list.push(p);
  }
  const tier = p => (p.waiting > 0 ? 0 : p.running > 0 ? 1 : 2);
  list.sort((a, b) => tier(a) - tier(b) || byTimeDesc(a.lastMs, b.lastMs) || a.index - b.index);
  for (const p of list) delete p.index;
  if (orphans.length > 0) {
    const sessions = sortSessions(orphans);
    let lastMs = null;
    for (const s of sessions) {
      const ms = lastOf(s);
      if (ms !== null && (lastMs === null || ms > lastMs)) lastMs = ms;
    }
    const last = lastMs === null ? null : new Date(lastMs).toISOString();
    list.push({ key: 'unknown', cwd: null, name: UNKNOWN_FOLDER, branch: null, exists: true, last, lastMs,
      when: rowTime(last, now, tz), waiting: 0, running: 0, unknown: true, hidden: false, open: false, sessions });
  }
  return list;
}

/** Ordnerschlüssel, dessen Branch das Echo von central-select trägt; sonst null. */
function selectedFolder(selected, rows) {
  if (!selected || typeof selected !== 'object' || !isText(selected.branch)) return null;
  if (selected.scope === 'project') return folderKey(selected.key);
  if (selected.scope === 'session' && isText(selected.key)) {
    const id = selected.key.toLowerCase();
    for (const row of Array.isArray(rows) ? rows : []) {
      if (isRow(row) && row.sessionId.toLowerCase() === id) return folderKey(row.cwd);
    }
  }
  return null;
}

// ---------- Namen der Projekte ----------

/** Namen der Ordnerliste je Ordnerschlüssel (die erste Angabe gewinnt). */
export function folderNames(folders) {
  const names = new Map();
  for (const f of Array.isArray(folders) ? folders : []) {
    if (f && typeof f === 'object' && isText(f.path) && isText(f.name) && !names.has(folderKey(f.path))) names.set(folderKey(f.path), f.name);
  }
  return names;
}

/** Name eines Projekts: aus der Ordnerliste (names), sonst der letzte Teil des Ordners; ohne Ordner „Ordner unbekannt“. */
export function projectName(cwd, names) {
  const key = folderKey(cwd);
  if (key === null) return UNKNOWN_FOLDER;
  return (names instanceof Map && names.get(key)) || folderName(cwd);
}

// ---------- Zeilen eines langen Textes ----------

/** Ein Eintrag von „Letzte Nachrichten“ (und ein langer Auftrag) über so vielen gezeigten Zeilen klappt zu. */
export const LOG_CLAMP_LINES = 16;
/** Zeichen je gezeigter Zeile eines Eintrags. */
export const LOG_LINE_CHARS = 72;

/** Gezeigte Zeilen eines Eintrags von „Letzte Nachrichten“ ohne Layout: je Textzeile max(1, ⌈Länge / 72⌉). */
export function logLines(text) {
  if (typeof text !== 'string' || text === '') return 0;
  let lines = 0;
  for (const line of text.split('\n')) lines += Math.max(1, Math.ceil(line.length / LOG_LINE_CHARS));
  return lines;
}

// ---------- Rahmen ----------

/** Höchstzahl der Spalten im Rahmen (FrameLayout.MaxColumns des Hosts). */
const MAX_FRAME_COLUMNS = 3;

const LAGES = Object.freeze({
  front: Object.freeze({ filled: true, glyph: CENTRAL_ICONS.inFrame, ...T.lages.front }),
  framed: Object.freeze({ filled: false, glyph: CENTRAL_ICONS.inFrame, ...T.lages.framed }),
  detached: Object.freeze({ filled: false, glyph: CENTRAL_ICONS.release, ...T.lages.detached }),
});

const isColumn = n => Number.isInteger(n) && n >= 1 && n <= MAX_FRAME_COLUMNS;

/** central-state.frame bereinigt: Höchstzahl 1–3 (sonst null) und die Kennungen der Spalten in ihrer Folge, je einmal. */
export function normalizeFrame(frame) {
  const f = frame !== null && typeof frame === 'object' ? frame : {};
  const max = Number.isInteger(f.maxColumns) && f.maxColumns >= 1 ? Math.min(MAX_FRAME_COLUMNS, f.maxColumns) : null;
  const columns = [];
  for (const id of Array.isArray(f.columns) ? f.columns : []) {
    if (isText(id) && !columns.includes(id) && columns.length < MAX_FRAME_COLUMNS) columns.push(id);
  }
  return { maxColumns: max, columns };
}

/** Lage einer Zeile im Rahmen (Regeln im Kopf) oder null. */
export function frameLage(row, frame) {
  if (!isRow(row)) return null;
  const { columns } = normalizeFrame(frame);
  const at = columns.indexOf(row.sessionId);
  const column = isColumn(row.column) ? row.column : at >= 0 ? at + 1 : null;
  const of = Math.max(columns.length, column ?? 0);
  if (column !== null && of >= 2) {
    const text = T.lages.columnTitle({ column, of });
    return { kind: 'column', column, of, filled: true, glyph: '', digit: String(column), word: T.lages.columnWord({ column, of }),
      title: text, chip: text, chipIcon: CENTRAL_ICONS.side };
  }
  let kind = null;
  if (row.frame === 'framed') kind = row.front === true || column !== null ? 'front' : 'framed';
  else if (row.frame === 'detached') kind = 'detached';
  if (kind === null) return null;
  const v = LAGES[kind];
  return { kind, column: null, of: 0, filled: v.filled, glyph: v.glyph, digit: '', word: v.word, title: v.title, chip: v.chip, chipIcon: v.glyph };
}

/** Nebeneinander in Spaltenfolge (Regeln im Kopf) oder null. */
export function sideView(sessions, frame) {
  if (frame === null || typeof frame !== 'object') return null;
  const { maxColumns, columns } = normalizeFrame(frame);
  if (columns.length < 2) return null;
  const list = Array.isArray(sessions) ? sessions : [];
  const rows = [];
  for (const id of columns) {
    const row = list.find(r => isRow(r) && r.sessionId === id);
    if (!row) return null;
    rows.push(row);
  }
  return { rows, count: rows.length, max: maxColumns ?? MAX_FRAME_COLUMNS };
}

/** Sitzungen nach Tagen der Ortszeit (Regeln im Kopf). */
export function groupByTime(rows, now, tz) {
  const days = new Map();
  const none = [];
  for (const row of unique(rows)) {
    const ms = lastOf(row);
    if (ms === null) {
      none.push(row);
      continue;
    }
    const day = localParts(ms, tz).dayNumber;
    if (!days.has(day)) days.set(day, { ms, rows: [] });
    days.get(day).rows.push({ row, ms, index: days.get(day).rows.length });
  }
  const order = [...days.keys()].sort((a, b) => b - a);
  const groups = order.map(day => {
    const entry = days.get(day);
    entry.rows.sort((a, b) => b.ms - a.ms || a.index - b.index);
    return { key: `d:${day}`, label: dayLabel(entry.ms, now, tz), day, sessions: entry.rows.map(item => item.row) };
  });
  if (none.length > 0) groups.push({ key: 'none', label: UNKNOWN_TIME, day: null, sessions: none });
  return groups;
}
