// archive-format.js – Aufbereitung der Archivdaten für die Seite des Archivfensters
// Zweck: reine Funktionen ohne DOM: Trefferzeile (hitRowView), Sitzungszeile (sessionRowView), Eintrag im Strang, Kopf und Familie (headView), Fußzeile (footerParts, footerText), Hinweis
//        über den Treffern (indexHint), Fenster um eine Fundstelle in einer großen Ausgabe (outputWindow), Zerlegung von
//        Texten in markierte Stücke (rangeSegments für die Fundstellen des Hosts, markSegments für den Ausschnitt einer
//        Trefferzeile), Zeiten, Größen und Zeiträume, Workflow-Lauf eines Eintrags; headView nimmt den
//        Aufrufer aus agent.callerKey. archive-list.js, archive-strand.js und archive-page.js zeichnen damit.
// Stand: 2026-12-08

/** Höchstzahl der Zeilen einer großen Ausgabe um die Fundstelle. */
export const WINDOW_LINES = 200;
/** Ab so vielen Zeilen bzw. Zeichen beginnt ein Text eingeklappt („Lange Inhalte sind eingeklappt“, 5.3). */
export const LONG_TEXT_LINES = 30;
export const LONG_TEXT_CHARS = 6000;
/** Länge der Vorschau (erste Zeile) eingeklappter Einträge. */
export const PREVIEW_CHARS = 160;

import { formatDate, formatDayMonth, formatDecimal, formatTime as clockOf } from './format.js';
import { archiveDialogsTexts } from './texts/archive-dialogs.js';
import { archiveTexts } from './texts/archive.js';

const LD = archiveDialogsTexts.locations;
const T_KINDS = archiveTexts.kinds;
const T_WORDS = archiveTexts.words;
const T_ROLES = archiveTexts.roles;
const T_FOOTER = archiveTexts.footer;
const T_PHASES = archiveTexts.phases;

const GIB = 1024 * 1024 * 1024;
const MIB = 1024 * 1024;
const KIB = 1024;

/** Arten der Fundstellen einer Trefferzeile: Name aus ICONS (icons.js) und Wort. */
export const HIT_KINDS = Object.freeze({
  changed: { icon: 'changed', label: T_KINDS.changed },
  read: { icon: 'text', label: T_KINDS.read },
  message: { icon: 'mail', label: T_KINDS.message },
  text: { icon: 'message', label: T_KINDS.text },
  error: { icon: 'error', label: T_KINDS.error },
  tool: { icon: 'tool', label: T_KINDS.tool },
  attachment: { icon: 'attach', label: T_KINDS.attachment },
});

/** Zustand am Ende: Name aus ICONS, Wort, Klasse (Farbe in archive.css). */
export const AGENT_STATES = Object.freeze({
  done: { icon: 'done', text: archiveTexts.states.done, cls: 'done' },
  error: { icon: 'error', text: archiveTexts.states.error, cls: 'error' },
  stopped: { icon: 'ended', text: archiveTexts.states.stopped, cls: 'stopped' },
  unknown: { icon: 'unknown', text: archiveTexts.states.unknown, cls: 'unknown' },
});

const ROLES = Object.freeze({ main: T_ROLES.main, subagent: T_ROLES.subagent, teammate: T_ROLES.teammate, workflowAgent: T_ROLES.workflowAgent });

const isText = v => typeof v === 'string' && v !== '';
/** Schlüssel der Hauptsitzung: `‹sitzung›/main`, frühere Fassung `‹sitzung›/main#‹zeitstempel›` (ArchiveCatalog); nie am gespeicherten Namen erkannt. */
const isMainKey = key => isText(key) && key.split('#')[0].endsWith('/main');
const pad = n => String(n).padStart(2, '0'); // format-ok: Rechnung (dayOf, Tagesschlüssel)

// ---------- Zeiten, Größen ----------

/** ISO-Text → Date oder null. */
export function parseTime(iso) {
  if (!isText(iso)) return null;
  const ms = Date.parse(iso);
  return Number.isFinite(ms) ? new Date(ms) : null;
}

/** „HH:MM:SS“ in Ortszeit (Strang). */
export function formatTime(iso) {
  const d = parseTime(iso);
  return d ? `${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}` : ''; // format-ok: Rechnung
}

/** „TT.MM. HH:MM“ in Ortszeit (Listen, Kopf). */
export function formatWhen(iso) {
  const d = parseTime(iso);
  return d ? `${formatDayMonth(d)} ${clockOf(d)}` : '';
}

/** „HH:MM“ am selben Tag wie now, sonst „TT.MM. HH:MM“ (Fußzeile). */
export function formatClock(iso, now = Date.now()) {
  const d = parseTime(iso);
  if (!d) return '';
  const today = new Date(now);
  const sameDay = d.getFullYear() === today.getFullYear() && d.getMonth() === today.getMonth() && d.getDate() === today.getDate(); // format-ok: Rechnung
  return sameDay ? clockOf(d) : formatWhen(iso);
}

/** Tag „yyyy-MM-dd“ → „TT.MM.“ (withYear: „TT.MM.JJJJ“); Ungültiges → ''. */
export function formatDay(day, withYear = false) {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(typeof day === 'string' ? day : '');
  if (!m) return '';
  const date = new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3]));
  if (date.getMonth() !== Number(m[2]) - 1 || date.getDate() !== Number(m[3])) return withYear ? `${m[3]}.${m[2]}.${m[1]}` : `${m[3]}.${m[2]}.`; // kein gültiger Tag: wie gespeichert // format-ok: Rechnung
  return withYear ? formatDate(date) : formatDayMonth(date);
}

/** Bytes → „3,4 GB“, „512 MB“, „12 KB“, „80 B“ (Basis 1024, abgerundet). */
export function formatBytes(bytes) {
  const n = Math.max(0, Number(bytes) || 0);
  if (n >= GIB) return `${formatDecimal(Math.floor((n * 10) / GIB) / 10)} GB`;
  if (n >= MIB) return `${Math.floor(n / MIB)} MB`;
  if (n >= KIB) return `${Math.floor(n / KIB)} KB`;
  return `${Math.floor(n)} B`;
}

/** Tag als „yyyy-MM-dd“ in Ortszeit. */
export function dayOf(ms) {
  const d = new Date(ms);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; // format-ok: Rechnung
}

/**
 * Zeitraum der Auswahl „Zeitraum:“ als Tage (Ortszeit): all → beide null; today → heute; '7', '30', '365' → die letzten
 * n Kalendertage bis heute (auch über die Zeitumstellung: in Tagen der Ortszeit gerechnet, nicht in n × 24 h; mittags,
 * damit kein ausgelassener Zeitpunkt den Tag verschiebt); custom → from/to aus den Feldern (vertauscht, wenn von > bis;
 * leer = offen).
 */
export function rangeDates(choice, now = Date.now(), custom = {}) {
  const today = dayOf(now);
  if (choice === 'today') return { from: today, to: today };
  const days = Number(choice);
  if (Number.isInteger(days) && days > 0) {
    const d = new Date(now);
    return { from: dayOf(new Date(d.getFullYear(), d.getMonth(), d.getDate() - (days - 1), 12).getTime()), to: today }; // format-ok: Rechnung
  }
  if (choice === 'custom') {
    const valid = v => (typeof v === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(v) ? v : null);
    let from = valid(custom.from);
    let to = valid(custom.to);
    if (from && to && from > to) [from, to] = [to, from];
    return { from, to };
  }
  return { from: null, to: null };
}

// ---------- Suchbegriffe und Markierungen ----------

/** Faltet für den Vergleich: „\“ → „/“, je Zeichen toLowerCase, wenn es dabei ein Zeichen bleibt (Stellen bleiben gleich). */
export function fold(text) {
  let out = '';
  for (const c of String(text ?? '')) {
    if (c === '\\') {
      out += '/';
      continue;
    }
    // for…of liefert Code-Punkte; Ersatzpaare bleiben zwei UTF-16-Zeichen wie im Original.
    const lower = c.toLowerCase();
    out += lower.length === c.length ? lower : c;
  }
  return out;
}

/** Suchbegriffe der Eingabe (gefaltet), wie ArchiveQuery.Parse. */
export function queryTerms(query) {
  if (typeof query !== 'string') return [];
  const s = query;
  const terms = [];
  const push = t => {
    const term = fold(t.trim());
    if (term.length >= 3 && !terms.includes(term)) terms.push(term);
  };
  let i = 0;
  while (i < s.length) {
    const c = s[i];
    if (/\s/.test(c)) {
      i++;
    } else if (c === '"') {
      const end = s.indexOf('"', i + 1);
      push(end < 0 ? s.slice(i + 1) : s.slice(i + 1, end));
      i = end < 0 ? s.length : end + 1;
    } else {
      let j = i;
      while (j < s.length && !/\s/.test(s[j]) && s[j] !== '"') j++;
      push(s.slice(i, j));
      i = j;
    }
  }
  return terms;
}

/**
 * Zerlegt text an den Bereichen ranges ([{ at, length, occ }], Stellen in UTF-16-Zeichen) in Stücke
 * [{ text, occ }] (occ null = ohne Markierung). Bereiche außerhalb oder überlappend mit einem früheren fallen weg.
 */
export function rangeSegments(text, ranges) {
  const source = typeof text === 'string' ? text : '';
  const sorted = (Array.isArray(ranges) ? ranges : [])
    .filter(r => r && Number.isInteger(r.at) && Number.isInteger(r.length) && r.length > 0 && r.at >= 0 && r.at + r.length <= source.length)
    .slice()
    .sort((a, b) => a.at - b.at || b.length - a.length);
  const out = [];
  let pos = 0;
  for (const r of sorted) {
    if (r.at < pos) continue;
    if (r.at > pos) out.push({ text: source.slice(pos, r.at), occ: null });
    out.push({ text: source.slice(r.at, r.at + r.length), occ: r.occ ?? 0 });
    pos = r.at + r.length;
  }
  if (pos < source.length || out.length === 0) out.push({ text: source.slice(pos), occ: null });
  return out;
}

/** Zerlegt text an jedem Vorkommen der Begriffe (gefaltet verglichen) in Stücke [{ text, mark }] (Ausschnitt, 5.2). */
export function markSegments(text, terms) {
  const source = typeof text === 'string' ? text : '';
  const folded = fold(source);
  const ranges = [];
  for (const term of Array.isArray(terms) ? terms : []) {
    if (!isText(term)) continue;
    for (let i = folded.indexOf(term); i >= 0; i = folded.indexOf(term, i + term.length)) ranges.push({ at: i, length: term.length, occ: 1 });
  }
  return rangeSegments(source, ranges).map(s => ({ text: s.text, mark: s.occ !== null }));
}

// ---------- Listen ----------

/**
 * Trefferzeile: Arten der Fundstellen (Symbolname und Wort), Zahl, Name, Beschreibung, Datum, Projekt,
 * „frühere Fassung“, Ausschnitt (erst mit archive-counts-result).
 * @param {{ key: string, events?: number, kinds?: string[], newest?: string, name?: string, description?: string,
 *           project?: string, olderVersion?: boolean, count?: number | null, snippet?: string | null }} hit
 */
export function hitRowView(hit) {
  const h = hit ?? {};
  const kinds = (Array.isArray(h.kinds) ? h.kinds : []).filter(k => HIT_KINDS[k]);
  const events = Number.isInteger(h.events) && h.events > 0 ? h.events : 0;
  const exact = Number.isInteger(h.count) && h.count >= 0;
  return {
    key: h.key,
    kinds: kinds.map(k => ({ icon: HIT_KINDS[k].icon, label: HIT_KINDS[k].label })),
    kindsText: kinds.map(k => HIT_KINDS[k].label).join(', '),
    count: exact ? String(h.count) : `≥ ${events}`,
    countTitle: exact
      ? archiveTexts.list.countTitle({ n: h.count })
      : archiveTexts.list.countTitleUnsure({ n: events }),
    exact,
    name: isText(h.name) ? (isMainKey(h.key) ? T_ROLES.main : h.name) : T_ROLES.agent,
    description: isText(h.description) ? h.description : '',
    when: formatWhen(h.newest),
    project: isText(h.project) ? h.project : '',
    workflow: isText(h.workflowName) ? archiveTexts.list.workflow({ name: h.workflowName }) : '',
    older: h.olderVersion === true,
    snippet: isText(h.snippet) ? h.snippet : null,
  };
}

/** Sitzungszeile ohne Suchbegriff: Titel, Datum der letzten Zeile, Projekt, Zahl der Agenten. */
export function sessionRowView(row) {
  const r = row ?? {};
  const agents = Number.isInteger(r.agents) && r.agents > 0 ? r.agents : 0;
  return {
    key: r.key,
    sessionId: r.sessionId,
    title: isText(r.title) ? r.title : archiveTexts.list.noTitle,
    when: formatWhen(r.last ?? r.started),
    project: isText(r.project) ? r.project : '',
    agents: agents > 0 ? archiveTexts.list.agents({ n: agents }) : '',
  };
}

// ---------- Strang ----------

/** Erste nicht leere Zeile, gekürzt auf PREVIEW_CHARS (liest nur bis dorthin, nicht den ganzen Text). */
export function firstLine(text) {
  if (!isText(text)) return '';
  for (let start = 0; start < text.length;) {
    let end = text.indexOf('\n', start);
    if (end < 0) end = text.length;
    const line = text.slice(start, Math.min(end, start + PREVIEW_CHARS * 4)).replace(/\r$/, '').trim();
    if (line !== '') return line.length > PREVIEW_CHARS ? line.slice(0, PREVIEW_CHARS) + '…' : line;
    start = end + 1;
  }
  return '';
}

/** Zahl der Zeilen, höchstens bis max + 1 gezählt. */
function lineCount(text, max) {
  if (!isText(text)) return 0;
  let n = 1;
  for (let i = text.indexOf('\n'); i >= 0 && n <= max; i = text.indexOf('\n', i + 1)) n++;
  return n;
}

const isLong = text => isText(text) && (text.length > LONG_TEXT_CHARS || lineCount(text, LONG_TEXT_LINES) > LONG_TEXT_LINES);

const T = text => ({ text });
const F = field => ({ field });

/** Arten, die der Strang in Folgen zusammenfasst und eingeklappt zeigt. */
export const GROUPED_KINDS = Object.freeze(['other', 'attachment', 'standardAttachment']);
const MUTED = new Set(GROUPED_KINDS);
const TOOL_LIKE = new Set(['tool', 'toolResult', 'toolOutput', 'fileChange', 'fileRead', 'workflow', 'rejected', 'interrupted']);
const OPEN_KINDS = new Set(['prompt', 'text', 'messageIn', 'agentReturn', 'result', 'apiError', 'localCommand']);

/** Kopfzeile je Art (ohne Zeichen und Uhrzeit); item = Eintrag, ctx = { main, caller }. */
function headOf(item, ctx) {
  const who = { counterpart: isText(item.counterpart) ? item.counterpart : T_WORDS.unknown, key: isText(item.counterpartKey) ? item.counterpartKey : null };
  const titled = isText(item.title) ? [T(' · '), F('title')] : [];
  const caller = isText(ctx.caller) ? ctx.caller : null;
  const fileHead = isText(item.text) ? F('text') : F('path');
  switch (item.kind) {
    case 'prompt':
      if (ctx.main) return [F('title'), T(':')];
      return caller ? [F('title'), T(T_WORDS.from), T(caller)] : [F('title')];
    case 'text':
      return [];
    case 'thinking':
    case 'apiError':
    case 'localCommand':
    case 'toolResult':
    case 'toolOutput':
    case 'other':
      return [F('title')];
    case 'tool':
      return [F('title'), T(' '), F('text')];
    case 'fileRead':
      return [F('title'), T(' '), fileHead];
    case 'fileChange':
      return [fileHead, T(` +${item.added ?? 0} −${item.removed ?? 0}`), T(' · '), F('title')];
    case 'agentCall':
      return [T(T_WORDS.promptTo), who, ...titled];
    case 'agentReturn':
      return [T(T_WORDS.resultFrom), who, ...titled];
    case 'messageOut':
      return [T(T_WORDS.messageTo), who, ...titled];
    case 'messageIn':
      return [T(T_WORDS.messageFrom), who, ...titled];
    case 'result':
      return caller ? [F('title'), T(T_WORDS.to), T(caller)] : [F('title')];
    case 'rejected':
    case 'interrupted': {
      // ownTitle (Host) entscheidet, nie der Wortlaut des Titels.
      const word = item.kind === 'rejected' ? T_WORDS.rejected : T_WORDS.interrupted;
      return item.ownTitle === true ? [F('title')] : [T(word), T(' · '), F('title'), T(' '), F('text')];
    }
    case 'workflow':
      return [T(T_WORDS.workflow), F('title'), T(' '), F('text')];
    case 'attachment':
      return [T(T_WORDS.attachment), F('title')];
    case 'standardAttachment':
      return [T(T_WORDS.standardAttachment), F('title')];
    default:
      return [F('title')];
  }
}

/**
 * Zeilenarten im Strang: Name aus ICONS und Wort. `word` ist null, wo der Kopf die Art schon sagt („Auftrag an …“,
 * „abgelehnt“, „Workflow …“); itemView streicht „Fehler“ bei apiError, wenn der Titel das Wort schon enthält. Arten ohne Eintrag
 * (thinking, localCommand, other) tragen kein Symbol.
 */
export const KIND_VIEWS = Object.freeze({
  prompt: { icon: 'prompt', word: null },
  tool: { icon: 'tool', word: T_KINDS.tool },
  toolResult: { icon: 'tool', word: T_KINDS.tool },
  toolOutput: { icon: 'tool', word: T_KINDS.tool },
  fileRead: { icon: 'text', word: T_KINDS.read },
  fileChange: { icon: 'changed', word: T_KINDS.changed },
  agentCall: { icon: 'send', word: null },
  messageOut: { icon: 'send', word: null },
  agentReturn: { icon: 'reply', word: null },
  messageIn: { icon: 'reply', word: null },
  workflow: { icon: 'workflow', word: null },
  result: { icon: 'flag', word: null },
  rejected: { icon: 'lock', word: null },
  interrupted: { icon: 'ended', word: null },
  apiError: { icon: 'error', word: T_KINDS.error },
  text: { icon: 'message', word: T_KINDS.text },
  attachment: { icon: 'attach', word: null },
  standardAttachment: { icon: 'attach', word: null },
});

/** Wort der Art oder null: kein Feld des Eintrags, steht nur neben dem Symbol und kommt nie in Fundstellen, Zähler oder F3. */
function wordOf(kind, it) {
  const word = KIND_VIEWS[kind]?.word ?? null;
  // Das Wort der Art entfällt, wenn der Titel es schon enthält.
  if (kind === 'apiError' && typeof it.title === 'string' && word && it.title.toLowerCase().includes(word.toLowerCase())) return null;
  return word;
}

/**
 * Eintrag im Strang.
 * @param {{ id: number, kind: string, time?: string, title?: string, text?: string, detail?: string | null,
 *           output?: string | null, isError?: boolean, path?: string | null, line?: number | null,
 *           diff?: { op: string, text: string }[] | null, counterpart?: string | null, counterpartKey?: string | null,
 *           added?: number, removed?: number, ownTitle?: boolean }} item
 * @param {{ main?: boolean, caller?: string | null }} [ctx] main = Strang der Hauptsitzung; caller = Name des Aufrufers
 */
export function itemView(item, ctx = {}) {
  const it = item ?? {};
  const kind = typeof it.kind === 'string' ? it.kind : 'other';
  const head = headOf(Object.assign({}, it, { kind }), ctx ?? {}).filter(s => !(s.field && !isText(fieldText(it, s.field))));
  const inHead = new Set(head.filter(s => s.field).map(s => s.field));
  const body = [];
  for (const field of ['text', 'detail', 'output', 'diff', 'path']) {
    if (inHead.has(field)) continue;
    if (field === 'path' && isText(it.path) && it.path === it.text) continue;
    if (isText(fieldText(it, field))) body.push(field);
  }
  const error = it.isError === true || kind === 'rejected' || kind === 'apiError';
  if (it.isError === true && TOOL_LIKE.has(kind) && kind !== 'rejected' && kind !== 'interrupted') head.push(T(T_WORDS.errorSuffix));
  const collapsed = !OPEN_KINDS.has(kind) || isLong(it.text);
  return {
    id: it.id,
    kind,
    time: formatTime(it.time),
    icon: KIND_VIEWS[kind]?.icon ?? null,
    word: wordOf(kind, it),
    head,
    body,
    collapsed,
    preview: collapsed && body.includes('text') ? firstLine(it.text) : '',
    error,
    muted: MUTED.has(kind),
    grouped: MUTED.has(kind),
    stats: kind === 'fileChange' ? { added: it.added ?? 0, removed: it.removed ?? 0 } : null,
  };
}

/** Text eines Felds des Eintrags (diff: Zeilen mit „\n“ verbunden, wie Locate im Host). */
export function fieldText(item, field) {
  if (!item) return '';
  if (field === 'diff') return Array.isArray(item.diff) ? item.diff.map(d => (d && typeof d.text === 'string' ? d.text : '')).join('\n') : '';
  const value = item[field];
  return typeof value === 'string' ? value : '';
}

/** Überschrift eines Felds im aufgeklappten Eintrag. */
export const FIELD_LABELS = Object.freeze({ text: '', detail: archiveTexts.fields.detail, output: archiveTexts.fields.output, diff: archiveTexts.fields.diff, path: archiveTexts.fields.path, title: '' });

/**
 * Fenster um eine Fundstelle in einem großen Text: höchstens maxLines Zeilen, die Zeile der Fundstelle in der Mitte
 * (am Rand so weit wie möglich), ohne Fundstelle der Anfang.
 * @param {string} text
 * @param {{ at: number } | null} occurrence
 * @returns {{ start: number, end: number, firstLine: number, lastLine: number, totalLines: number, before: number,
 *            after: number }} start/end = Stellen im Text (end ohne den Zeilenumbruch), lastLine exklusiv
 */
export function outputWindow(text, occurrence, maxLines = WINDOW_LINES) {
  const source = typeof text === 'string' ? text : '';
  const starts = [0];
  for (let i = source.indexOf('\n'); i >= 0; i = source.indexOf('\n', i + 1)) starts.push(i + 1);
  const total = starts.length;
  const max = Math.max(1, Math.floor(maxLines) || WINDOW_LINES);
  let line = 0;
  const at = occurrence && Number.isInteger(occurrence.at) ? occurrence.at : null;
  if (at !== null) {
    let lo = 0;
    let hi = total - 1;
    while (lo < hi) {
      const mid = (lo + hi + 1) >> 1;
      if (starts[mid] <= at) lo = mid; else hi = mid - 1;
    }
    line = lo;
  }
  const first = total <= max ? 0 : Math.max(0, Math.min(line - Math.floor(max / 2), total - max));
  const last = Math.min(total, first + max);
  const end = last < total ? starts[last] - 1 : source.length;
  return { start: starts[first], end, firstLine: first, lastLine: last, totalLines: total, before: first, after: total - last };
}

/**
 * Fenster aus festen Zeilen: Zeilen firstLine … lastLine − 1 (begrenzt auf den Text), Form wie
 * outputWindow. „davor“ und „weiter“ verschieben nur je eine Grenze.
 */
export function lineWindow(text, firstLine, lastLine) {
  const source = typeof text === 'string' ? text : '';
  const starts = [0];
  for (let i = source.indexOf('\n'); i >= 0; i = source.indexOf('\n', i + 1)) starts.push(i + 1);
  const total = starts.length;
  const first = Math.max(0, Math.min(Math.floor(Number(firstLine) || 0), total - 1));
  const last = Math.max(first + 1, Math.min(Math.floor(Number(lastLine) || 0), total));
  const end = last < total ? starts[last] - 1 : source.length;
  return { start: starts[first], end, firstLine: first, lastLine: last, totalLines: total, before: first, after: total - last };
}

// ---------- Kopf und Familie (5.4) ----------

/** Anzeigename eines Agenten. */
export function agentName(agent) {
  if (!agent) return T_ROLES.agent;
  if (agent.role === 'main') return T_ROLES.main;
  return isText(agent.name) ? agent.name : isText(agent.agentType) ? agent.agentType : T_ROLES.agent;
}

/**
 * Workflow-Lauf eines Eintrags „▶ Workflow“: { name, phases: [{ title, agents: [{ key, name }] }] } aus
 * item.run; Phasen ohne gültigen Agenten fallen weg, title ist null ohne Titel (dann nur die Agenten). Ohne Lauf null.
 */
export function runView(run) {
  if (!run || typeof run !== 'object' || !Array.isArray(run.phases)) return null;
  const phases = [];
  for (const p of run.phases) {
    if (!p || !Array.isArray(p.agents)) continue;
    const agents = p.agents.filter(a => a && isText(a.key)).map(a => ({ key: a.key, name: isText(a.name) ? a.name : a.key }));
    if (agents.length > 0) phases.push({ title: isText(p.title) ? p.title : null, agents });
  }
  return { name: isText(run.name) ? run.name : '', phases };
}

/** Zustand am Ende: { icon, text, cls }. */
export function agentStateView(state) {
  return AGENT_STATES[state] ?? AGENT_STATES.unknown;
}

/**
 * Kopf über dem Strang (5.4): Familie (Pfad bis zum Agenten, jedes Glied mit Key), Kinder, Name, Art, Beschreibung,
 * „gestartet von“, Team bzw. Workflow und Phase, Zeitraum, Modell, Zustand.
 * @param {{ agent: object, path?: object[], children?: object[] }} view archive-agent-view
 */
export function headView(view) {
  const agent = view?.agent ?? null;
  if (!agent) return null;
  const path = Array.isArray(view.path) ? view.path.filter(Boolean) : [];
  const family = path.length > 0 ? path : [agent];
  const children = (Array.isArray(view.children) ? view.children : []).filter(Boolean).map(a => ({ key: a.key, name: agentName(a) }));
  const at = family.findIndex(a => a.key === agent.key);
  const caller = at > 0 ? family[at - 1] : null;
  // Der Aufrufer ist agent.callerKey; sein Name aus dem Pfad, sonst „Hauptsitzung“ bzw. der Schlüssel.
  let startedBy = null;
  if (agent.role !== 'main') {
    if (isText(agent.callerKey)) {
      const known = family.find(a => a.key === agent.callerKey);
      const name = known ? agentName(known) : isMainKey(agent.callerKey) ? T_ROLES.main : agent.callerKey;
      startedBy = { key: agent.callerKey, name };
    } else if (caller) startedBy = { key: caller.key, name: agentName(caller) };
    else if (isText(agent.callerHint)) startedBy = { key: null, name: T_WORDS.unknownCall({ hint: agent.callerHint }) };
  }
  let group = null;
  if (isText(agent.teamName)) group = T_WORDS.team({ name: agent.teamName });
  else if (isText(agent.workflowName)) group = T_WORDS.workflowGroup({ name: agent.workflowName, phase: isText(agent.phase) ? agent.phase : null });
  const start = formatWhen(agent.started);
  const endDate = parseTime(agent.ended);
  const startDate = parseTime(agent.started);
  let period = start;
  if (endDate) {
    const sameDay = startDate && startDate.toDateString() === endDate.toDateString();
    period = `${start} – ${sameDay ? `${pad(endDate.getHours())}:${pad(endDate.getMinutes())}` : formatWhen(agent.ended)}`; // format-ok: Rechnung
  }
  return {
    key: agent.key,
    name: agentName(agent),
    role: ROLES[agent.role] ?? T_ROLES.agent,
    main: agent.role === 'main',
    type: isText(agent.agentType) ? agent.agentType : '',
    description: isText(agent.description) ? agent.description : '',
    family: family.map(a => ({ key: a.key, name: agentName(a), current: a.key === agent.key })),
    children,
    childrenLabel: children.length > 0 ? T_WORDS.subagents({ n: children.length }) : '',
    startedBy,
    group,
    period,
    model: isText(agent.model) ? agent.model : '',
    project: isText(agent.project) ? agent.project : '',
    branch: isText(agent.branch) ? agent.branch : '',
    state: agentStateView(agent.state),
    older: agent.olderVersion === true,
  };
}

// ---------- Fußzeile und Hinweise ----------

const RUNNING = new Set(['scan', 'copy', 'index', 'rebuild', 'packed-index']);

function percent(done, total) {
  const d = Number(done) || 0;
  const t = Number(total) || 0;
  if (t <= 0) return null;
  return Math.max(0, Math.min(100, Math.floor((d * 100) / t)));
}

const withPercent = (text, state) => {
  const p = percent(state.done, state.total);
  return T_PHASES.progress({ text, percent: p });
};

const PHASE_TEXTS = Object.freeze({
  scan: () => T_PHASES.scan,
  copy: s => withPercent(T_PHASES.copy, s),
  index: s => withPercent(T_PHASES.index, s),
  rebuild: s => withPercent(T_PHASES.rebuild, s),
  'packed-index': s => withPercent(T_PHASES.packedIndex, s),
  pack: s => withPercent(T_PHASES.pack, s),
  verify: s => withPercent(T_PHASES.verify, s),
  cleanup: s => withPercent(T_PHASES.cleanup, s),
  move: s => withPercent(T_PHASES.move, s),
  off: () => T_PHASES.off,
});

/** Text der Phase von archive-state („Packen (40 %)“, „Verschieben …“) oder null, wenn es dafür keinen gibt. */
export function phaseText(state) {
  const text = state ? PHASE_TEXTS[state.phase] : null;
  return typeof text === 'function' ? text(state) : null;
}

const gb = bytes => formatDecimal(Math.floor((Math.max(0, Number(bytes) || 0) * 10) / GIB) / 10);

/**
 * Teile der Fußzeile (5.1): „Stand: 14:32“, Sitzungen, Größe, gepackte Archive, Phase mit Fortschritt, dann Warnungen. level 'warn' für Warnungen, sonst 'info'. readOnly: ohne „Stand: …“ –
 * dieses Fenster übernimmt nie etwas.
 * @returns {{ text: string, level: 'info' | 'warn' }[]}
 */
export function footerParts(state, now = Date.now(), { readOnly = false } = {}) {
  const s = state ?? {};
  const parts = [];
  const info = text => parts.push({ text, level: 'info' });
  const warn = text => parts.push({ text, level: 'warn' });
  const clock = formatClock(s.lastSync, now);
  if (!readOnly) info(clock ? T_FOOTER.stand({ clock }) : T_FOOTER.standNone);
  const sessions = Number.isInteger(s.sessions) ? s.sessions : 0;
  info(T_FOOTER.sessions({ n: sessions }));
  info(formatBytes(s.bytes));
  if (Number.isInteger(s.packedCount) && s.packedCount > 0)
    info(T_FOOTER.packed({ n: s.packedCount, size: formatBytes(s.packedBytes) }));
  const phase = PHASE_TEXTS[s.phase];
  if (phase) info(phase(s));
  const drive = isText(s.drive) ? s.drive : T_FOOTER.drive;
  const free = Number.isFinite(s.freeBytes) ? T_FOOTER.free({ size: gb(s.freeBytes), drive }) : null;
  if (s.space === 'low') {
    warn(free ? T_FOOTER.low({ free }) : T_FOOTER.lowOn({ drive }));
  } else if (s.space === 'paused') {
    warn(free ? T_FOOTER.paused({ free }) : T_FOOTER.pausedOn({ drive }));
  }
  const room = roomText(s.room);
  if (room !== '') warn(room);
  if (isText(s.invalidSource)) warn(T_FOOTER.invalidSource({ source: s.invalidSource }));
  if (Number.isInteger(s.skippedFiles) && s.skippedFiles > 0)
    warn(T_FOOTER.skipped({ n: s.skippedFiles }));
  if (Number.isInteger(s.leftovers) && s.leftovers > 0)
    warn(T_FOOTER.leftovers({ n: s.leftovers }));
  const busy = Array.isArray(s.busy) ? s.busy.filter(isText) : [];
  if (busy.length > 0) warn(T_FOOTER.busy({ names: busy.join(', ') }));
  const unreachable = Array.isArray(s.unreachable) ? s.unreachable.filter(isText) : [];
  if (unreachable.length > 0) warn(T_FOOTER.unreachable({ names: unreachable.join(', ') }));
  return parts;
}

// ---------- Ablageorte, zu wenig Platz und Frage beim Ordnerwechsel ----------

/** Reserve, die „Ja“ beim Ordnerwechsel am Ziel zusätzlich zur Größe braucht. */
export const MOVE_RESERVE_BYTES = 2 * GIB;

const MOVE_HOW = archiveTexts.ask.how;

/**
 * Wortlaut des Dialogs „Ablageorte“ und der Frage beim Ordnerwechsel. states: Zustand einer Zeile
 * (archive-locations-list, ArchiveLocationStates) → Name aus ICONS, Wort und ob es eine Warnung ist; Tests vergleichen Namen
 * und Wörter, nie ein Zeichen der Symbolschrift.
 */
export const LOCATION_TEXTS = Object.freeze({
  states: Object.freeze({
    running: Object.freeze({ icon: 'check', text: LD.states.running, warn: false }),
    paused: Object.freeze({ icon: 'warn', text: LD.states.paused, warn: true }),
    noRoom: Object.freeze({ icon: 'warn', text: LD.states.noRoom, warn: true }),
    off: Object.freeze({ icon: 'pause', text: LD.states.off, warn: false }),
    pending: Object.freeze({ icon: 'pending', text: LD.states.pending, warn: false }),
    former: Object.freeze({ icon: 'info', text: LD.states.former, warn: false }),
    invalid: Object.freeze({ icon: 'warn', text: LD.states.invalid, warn: true }),
    // Standardort ohne Archiv, den dieses Cockpit nicht einrichtet (Prüf-Option, Platz unbekannt).
    notSetUp: Object.freeze({ icon: 'info', text: LD.states.notSetUp, warn: false }),
  }),
  /** Zusatz zum Erklärsatz des Standardorts hinter „ⓘ“ je Zustand der Zeile (nur notSetUp). */
  stateExplain: LD.stateExplain,
  headings: LD.headings,
  formerNote: LD.formerNote,
  none: LD.none,
  explain: LD.explain,
  infoPrefix: LD.infoPrefix,
  ask: archiveDialogsTexts.confirm,
});

/**
 * „Zu wenig Platz für das Archiv auf
 * ‹Laufwerk› ‹n› GB frei, etwa ‹m› GB nötig – anderen Ordner wählen“; ‹n› GiB mit einer Stelle abgerundet, ‹m› = neededBytes in
 * GiB, aufgerundet auf eine ganze Zahl. Ohne gültiges room (archive-state.room, archive-locations-list.room) ''.
 * @param {{ drive: string, freeBytes: number, neededBytes: number } | null | undefined} room
 */
export function roomText(room) {
  if (!room || typeof room !== 'object' || !isText(room.drive) || !Number.isFinite(room.freeBytes) || !Number.isFinite(room.neededBytes)) return '';
  const needed = Math.max(0, Math.floor(room.neededBytes));
  const m = Math.floor(needed / GIB) + (needed % GIB === 0 ? 0 : 1);
  return T_FOOTER.room({ drive: room.drive, free: gb(room.freeBytes), needed: m });
}

/** Zustand einer Zeile des Dialogs „Ablageorte“ nach row.state: { icon, text, warn } (Kopie aus LOCATION_TEXTS), unbekannt null. */
export function locationStateView(row) {
  const state = row && typeof row === 'object' ? row.state : null;
  const entry = typeof state === 'string' && Object.prototype.hasOwnProperty.call(LOCATION_TEXTS.states, state) ? LOCATION_TEXTS.states[state] : null;
  return entry ? { icon: entry.icon, text: entry.text, warn: entry.warn } : null;
}

/**
 * Zahlen einer Zeile nach dem Zustand: ‹Größe› · ‹n› Sitzungen nur mit Archiv („1 Sitzung“), sonst „noch kein Archiv“ bei
 * Orten, die laufen sollten (läuft, angehalten, aus, unbekannt; nicht bei pending, noRoom und notSetUp – ihr Wort sagt es schon),
 * bzw. „kein Archiv mehr“ bei früheren Orten; dann ‹n› frei auf
 * ‹Laufwerk› oder „freier Platz unbekannt“. Ein ungültiger Ordner (invalid) zeigt keine Zahlen.
 * @returns {string[]}
 */
export function locationFacts(row) {
  if (!row || typeof row !== 'object' || row.state === 'invalid') return [];
  const parts = [];
  if (row.hasArchive === true) {
    if (Number.isFinite(row.bytes)) parts.push(formatBytes(row.bytes));
    if (Number.isInteger(row.sessions) && row.sessions >= 0) parts.push(T_FOOTER.sessions({ n: row.sessions }));
  } else if (row.state === 'former') {
    parts.push(T_FOOTER.noArchiveAny);
  } else if (row.state !== 'pending' && row.state !== 'noRoom' && row.state !== 'notSetUp') {
    parts.push(T_FOOTER.noArchiveYet);
  }
  parts.push(Number.isFinite(row.freeBytes) ? T_FOOTER.freeOn({ size: formatBytes(row.freeBytes), drive: isText(row.drive) ? row.drive : null }) : T_FOOTER.freeUnknown);
  return parts;
}

/**
 * Frage beim Ordnerwechsel aus archive-folder-ask: Titel mit der Größe des bisherigen Archivs (ohne Größe ohne Klammer), Satz
 * mit dem freien Platz am Ziel; canMove false (am Ziel fehlt Größe + 2 GiB) → reason = Grund, „Ja“ gesperrt.
 * @param {{ bytes?: number | null, freeBytes?: number | null, canMove?: boolean }} ask
 * @returns {{ title: string, text: string, canMove: boolean, reason: string | null, hint: string }}
 */
export function folderAskView(ask) {
  const a = ask && typeof ask === 'object' ? ask : {};
  const bytes = Number.isFinite(a.bytes) && a.bytes >= 0 ? a.bytes : null;
  const free = Number.isFinite(a.freeBytes) && a.freeBytes >= 0 ? a.freeBytes : null;
  const canMove = a.canMove !== false;
  const T_ASK = archiveTexts.ask;
  const title = T_ASK.title({ size: bytes !== null ? formatBytes(bytes) : null });
  const text = canMove
    ? (free !== null ? T_ASK.free({ size: formatBytes(free), how: MOVE_HOW }) : T_ASK.freeUnknown({ how: MOVE_HOW }))
    : T_ASK.tooSmall({ free: formatBytes(free ?? 0), needed: formatBytes((bytes ?? 0) + MOVE_RESERVE_BYTES) });
  return { title, text, canMove, reason: canMove ? null : text, hint: LOCATION_TEXTS.ask.hint };
}

/** Fußzeile als ein Text (Teile mit „ · “). */
export function footerText(state, now = Date.now(), options = {}) {
  return footerParts(state, now, options).map(p => p.text).join(' · ');
}

/**
 * Hinweis über den Treffern: solange Übernahme oder Index laufen oder der Index unvollständig ist, sonst null.
 * Index-Phasen mit Fortschritt aus done/total, sonst aus completeness.
 */
export function indexHint(state) {
  const s = state ?? {};
  const completeness = Number.isFinite(s.completeness) ? s.completeness : 1;
  if (s.phase === 'index' || s.phase === 'rebuild' || s.phase === 'packed-index') {
    const p = percent(s.done, s.total) ?? Math.floor(completeness * 100);
    return T_PHASES.indexHint({ percent: p });
  }
  if (s.phase === 'scan' || s.phase === 'copy') return T_PHASES.copyHint;
  if (completeness < 1) return T_PHASES.indexHint({ percent: Math.max(0, Math.floor(completeness * 100)) });
  return null;
}

/** Läuft gerade Übernahme oder Index? */
export function isIndexRunning(state) {
  return !!state && RUNNING.has(state.phase);
}

/** Leiste des gepackten Archivs: „Gepackt: 01.10.–31.10.“ (Jahr nur, wenn nicht das laufende). */
export function packedText(current, now = Date.now()) {
  if (!current) return '';
  const year = String(new Date(now).getFullYear());
  const from = typeof current.from === 'string' ? current.from : '';
  const to = typeof current.to === 'string' ? current.to : '';
  const withYear = !(from.startsWith(year) && to.startsWith(year));
  const range = from || to ? `${formatDay(from, withYear)}–${formatDay(to, withYear)}` : (isText(current.name) ? current.name : '');
  return T_FOOTER.packedBar({ range });
}
