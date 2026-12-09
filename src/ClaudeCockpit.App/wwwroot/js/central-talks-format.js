// central-talks-format.js – reine Regeln der Gruppe „In Gesprächen“ im Band der Zentrale und der Fundstellen auf der Seite einer Sitzung
// Zweck: alles an der Suche in Gesprächen, was ohne DOM geht: die Begriffe nach derselben Regel wie ArchiveQuery.Parse des Hosts, der
//        Zeitraum als Tage für archive-search, die Markierung der Begriffe in einem Ausschnitt als Segmente (kein HTML), die geprüfte
//        Antwort central-talks, Kopf, Zustand, Sätze und Ansage der Gruppe, Zeile und Name eines Treffers, „‹n› weitere Treffer zeigen“ und
//        die Fundstellen einer Sitzung. central-talks.js zeichnet daraus die Gruppe, central-detail-view.js den Abschnitt „Fundstellen“.
// Stand: 2026-12-07

import { folderName, projectName, rowTime, whenText } from './central-format.js';
import { centralListTexts } from './texts/central-list.js';
import { centralTalksTexts } from './texts/central-talks.js';

/** Ruhe nach dem letzten Zeichen, bevor die Seite sucht. */
export const TALKS_DELAY_MS = 350;
/** Sitzungen je Seite der Antwort (CentralTalks.PageSize). */
export const TALKS_PAGE = 20;
/** So viele Seiten zeigt „weitere zeigen“ höchstens. */
export const TALKS_MAX_PAGES = 20;
/** Längster Suchtext, den der Parser annimmt (WebMessageParser.MaxQueryChars). */
export const TALKS_MAX_QUERY = 200;
/** Fundstellen je Sitzung (CentralTalks.SpotsPerSession). */
export const TALK_SPOTS = 5;
/** Kürzer findet der Tokenizer trigram nichts (ArchiveQuery.MinTermChars). */
const MIN_CHARS = 3;

/** Symbole der Gruppe und der Fundstellen. */
export const TALK_ICONS = Object.freeze({
  talks: '\uE721', session: '\uE8BD', archive: '\uE8F1', info: '\uE946', warn: '\uE7BA', more: '\uE712',
});

/** Wort des Zeitraums („heute“, „in 7 Tagen“, „in 30 Tagen“; Texte in texts/central-talks.js); „Alle“ und Unbekanntes ''. */
const PERIODS = centralTalksTexts.periods;
const periodWord = period => (period !== 'all' && Object.prototype.hasOwnProperty.call(PERIODS, period) ? PERIODS[period] : '');

/** Wortlaut der Gruppe und der Fundstellen; Texte in texts/central-talks.js, hier in der alten Aufrufform. */
const X = centralTalksTexts.talks;
const ROLES = centralTalksTexts.roles;
export const TALKS_TEXTS = Object.freeze({
  title: X.title,
  listName: X.listName,
  busy: X.busy,
  hits: n => X.hits({ n }),
  spots: n => X.spots({ n }),
  inAgents: k => X.inAgents({ k }),
  inAgent: name => X.inAgent({ name }),
  snippet: text => X.snippet({ text }),
  more: n => X.more({ n }),
  short: X.short,
  noArchiveTitle: X.noArchiveTitle,
  noArchiveText: X.noArchiveText,
  // der echte Grund; kein Knopf bei zu wenig Platz (die Zentrale ist nur lesend).
  offNoArchive: X.offNoArchive,
  noRoom: drive => X.noRoom({ drive }),
  noRoomDrive: X.noRoomDrive,
  openConfig: X.openConfig,
  off: X.off,
  // „teilweise“: ein Ort scheiterte ganz oder nur bei Ausschnitten bzw. Titeln (CentralTalks, partial).
  partial: X.partial,
  none: (query, period) => X.none({ query, when: periodWord(period) }),
  periodAll: centralListTexts.list.periodAll,
  failed: X.failed,
  archiveBusy: X.archiveBusy,
  retry: centralListTexts.runs.retry,
  announce: n => X.announce({ n }),
  spotsTitle: query => X.spotsTitle({ query }),
  main: ROLES.main,
  agent: name => (isText(name) ? ROLES.agent({ name }) : ROLES.agentPlain),
  moreSpots: n => X.moreSpots({ n }),
  spotsNote: X.spotsNote,
  openInArchive: X.openInArchive,
  spotsNone: X.spotsNone,
  fromArchive: X.fromArchive,
  source: X.source,
  placeholder: X.placeholder,
  label: X.label,
  placeholderPlain: X.placeholderPlain,
  labelPlain: X.labelPlain,
});

const T = TALKS_TEXTS;
const ERRORS = new Set(['tooShort', 'failed', 'busy']);
const DAY_MS = 24 * 60 * 60 * 1000;
const PERIOD_DAYS = Object.freeze({ today: 1, '7d': 7, '30d': 30 });
const NO_TITLE = centralListTexts.list.noTitle;   // Sitzung ohne Titel und Ordner

const own = (object, key) => Object.prototype.hasOwnProperty.call(object, key);
const isText = value => typeof value === 'string' && value !== '';
const list = value => (Array.isArray(value) ? value : []);
const count = value => (Number.isInteger(value) && value > 0 ? value : 0);
const pad = n => String(n).padStart(2, '0');

// ---------- Begriffe (Regel wie ArchiveQuery.Parse) ----------

/** Leerraum wie char.IsWhiteSpace in .NET: \s ohne U+FEFF, dazu U+0085. */
function isSpace(c) {
  return c === '\u0085' || (c !== '\uFEFF' && /\s/.test(c));
}

/** Codepunkte eines Texts (wie FTS5 zählt). */
function codePoints(text) {
  let n = 0;
  for (const _ of text) n++;
  return n;
}

/** Begriffe der Eingabe (Vertrag im Kopf). */
export function talkTerms(query) {
  const input = typeof query === 'string' ? query : '';
  const terms = [];
  const phrases = [];
  let i = 0;
  while (i < input.length) {
    const c = input[i];
    if (isSpace(c)) {
      i++;
      continue;
    }
    if (c === '"') {
      const start = i + 1;
      const close = input.indexOf('"', start);
      const end = close < 0 ? input.length : close;
      i = close < 0 ? input.length : close + 1;
      const raw = input.slice(start, end);
      if (raw.split('').every(isSpace)) continue; // leere Phrase (string.IsNullOrWhiteSpace)
      const term = raw.split('\\').join('/');
      terms.push(term);
      phrases.push(term);
      continue;
    }
    const start = i;
    while (i < input.length && !isSpace(input[i]) && input[i] !== '"') i++;
    terms.push(input.slice(start, i).split('\\').join('/'));
  }
  return { terms, phrases, short: terms.some(t => codePoints(t) < MIN_CHARS) };
}

/** Suchtext für archive-search: getrimmt, höchstens TALKS_MAX_QUERY Zeichen, ohne halbes Ersatzpaar am Schnitt. */
export function talkQuery(text) {
  const value = typeof text === 'string' ? text.trim() : '';
  if (value.length <= TALKS_MAX_QUERY) return value;
  const cut = value.charCodeAt(TALKS_MAX_QUERY - 1);
  return value.slice(0, cut >= 0xD800 && cut <= 0xDBFF ? TALKS_MAX_QUERY - 1 : TALKS_MAX_QUERY);
}

// ---------- Zeitraum (Tagesregel wie inPeriod) ----------

function offsetOf(ms, tz) {
  const minutes = typeof tz === 'function' ? Number(tz(ms)) : new Date(ms).getTimezoneOffset();
  return Number.isFinite(minutes) ? minutes : 0;
}

/** Tag yyyy-MM-dd eines in die Ortszeit verschobenen Zeitpunkts (UTC-Teile der Verschiebung). */
function dayOf(shifted) {
  const d = new Date(shifted);
  return `${d.getUTCFullYear()}-${pad(d.getUTCMonth() + 1)}-${pad(d.getUTCDate())}`;
}

/** Grenzen des Zeitraums als Tage der Ortszeit (Vertrag im Kopf). */
export function talkPeriod(period, now, tz) {
  if (!own(PERIOD_DAYS, period) || !Number.isFinite(now)) return { from: null, to: null };
  const shifted = now - offsetOf(now, tz) * 60 * 1000;
  return { from: dayOf(shifted - (PERIOD_DAYS[period] - 1) * DAY_MS), to: dayOf(shifted) };
}

// ---------- Markierung ----------

/** Kleinform je Zeichen, nur wenn sie gleich lang bleibt (die Stellen gelten im Original); „\“ wie „/“. */
function fold(text) {
  let out = '';
  for (const ch of text) {
    const low = ch.toLowerCase();
    out += low.length === ch.length ? low : ch;
  }
  return out.split('\\').join('/');
}

/** Segmente mit markierten Begriffen (Vertrag im Kopf). */
export function markSegments(text, terms) {
  const value = typeof text === 'string' ? text : '';
  if (value === '') return [];
  const words = list(terms).filter(isText).map(fold).filter(t => t !== '');
  if (words.length === 0) return [{ text: value, mark: false }];
  const folded = fold(value);
  const ranges = [];
  for (const word of words) {
    for (let at = folded.indexOf(word); at >= 0; at = folded.indexOf(word, at + word.length)) ranges.push([at, at + word.length]);
  }
  if (ranges.length === 0) return [{ text: value, mark: false }];
  ranges.sort((a, b) => a[0] - b[0] || a[1] - b[1]);
  const merged = [];
  for (const range of ranges) {
    const last = merged[merged.length - 1];
    if (last && range[0] <= last[1]) last[1] = Math.max(last[1], range[1]);
    else merged.push([range[0], range[1]]);
  }
  const out = [];
  let pos = 0;
  for (const [start, end] of merged) {
    if (start > pos) out.push({ text: value.slice(pos, start), mark: false });
    out.push({ text: value.slice(start, end), mark: true });
    pos = end;
  }
  if (pos < value.length) out.push({ text: value.slice(pos), mark: false });
  return out;
}

// ---------- Antwort central-talks ----------

function normalizeSpot(raw) {
  return { main: raw.main !== false, name: isText(raw.name) ? raw.name : null, at: isText(raw.at) ? raw.at : null,
    text: typeof raw.text === 'string' ? raw.text : '', key: isText(raw.key) ? raw.key : null };
}

function normalizeHit(raw) {
  return {
    sessionId: raw.sessionId,
    title: isText(raw.title) && raw.title.trim() !== '' ? raw.title : null,
    cwd: isText(raw.cwd) ? raw.cwd : null,
    newest: isText(raw.newest) ? raw.newest : null,
    events: count(raw.events),
    agentEvents: count(raw.agentEvents),
    agentNames: list(raw.agentNames).filter(isText),
    agentCount: count(raw.agentCount),
    spots: list(raw.spots).filter(s => s && typeof s === 'object').map(normalizeSpot),
  };
}

/** Geprüfte Antwort des Hosts (Vertrag im Kopf). */
export function normalizeTalks(message) {
  const m = message && typeof message === 'object' ? message : null;
  if (!m || typeof m.query !== 'string') return null;
  const seen = new Set();
  const hits = [];
  for (const raw of list(m.hits)) {
    if (!raw || typeof raw !== 'object' || !isText(raw.sessionId) || seen.has(raw.sessionId)) continue;
    seen.add(raw.sessionId);
    hits.push(normalizeHit(raw));
  }
  const error = m.error === null || m.error === undefined ? null : ERRORS.has(m.error) ? m.error : 'failed';
  return {
    query: m.query,
    from: isText(m.from) ? m.from : null,
    to: isText(m.to) ? m.to : null,
    cursor: isText(m.cursor) ? m.cursor : null,
    total: count(m.total),
    next: Number.isInteger(m.next) && m.next >= 0 ? m.next : null,
    error,
    partial: m.partial === true,
    hits,
  };
}

// ---------- Zustand, Kopf, Sätze (5.2, 5.5) ----------

/** Zustand der Gruppe (Vertrag im Kopf). */
export function talksState({ query = '', archive = null, active = false, answer = null } = {}) {
  const terms = talkTerms(query);
  if (terms.terms.length === 0 || !archive || typeof archive !== 'object') return 'none';
  if (!(Number.isFinite(archive.readable) && archive.readable > 0)) return 'noArchive';
  if (terms.short) return 'short';
  if (active === true || !answer) return 'busy';
  if (answer.error === 'busy') return 'archiveBusy';
  if (answer.error === 'tooShort') return 'short';
  if (answer.error) return 'failed';
  return list(answer.hits).length > 0 ? 'results' : 'empty';
}

/** Kopf der Gruppe: Zahl der Treffer mit Zeitraum oder „Sucht …“. */
export function talksHead({ total = null, period = 'all', busy = false } = {}) {
  if (busy === true) return T.busy;
  if (!Number.isInteger(total) || total < 0) return '';
  return periodWord(period) ? `${T.hits(total)} ${periodWord(period)}` : T.hits(total);
}

const offArchive = archive => !!archive && archive.enabled === false && Number.isFinite(archive.readable) && archive.readable > 0;

/** Sätze der Gruppe je Zustand (Vertrag im Kopf). */
export function talksNotes({ state, query = '', period = 'all', archive = null, partial = false, pageError = null } = {}) {
  const q = talkQuery(query);
  const notes = [];
  if (state === 'short') notes.push({ kind: 'short', icon: null, title: null, text: T.short, action: null });
  else if (state === 'noArchive') {
    const open = { id: 'open-config', label: T.openConfig };
    const room = archive && archive.room && typeof archive.room === 'object' ? archive.room : null;
    if (archive && archive.enabled === false) notes.push({ kind: 'noArchiveOff', icon: TALK_ICONS.info, title: null, text: T.offNoArchive, action: open });
    else if (room) notes.push({ kind: 'noRoom', icon: TALK_ICONS.warn, title: null, text: T.noRoom(isText(room.drive) ? room.drive : T.noRoomDrive), action: null });
    else notes.push({ kind: 'noArchive', icon: TALK_ICONS.info, title: T.noArchiveTitle, text: T.noArchiveText, action: open });
  } else if (state === 'empty') {
    notes.push({ kind: 'empty', icon: null, title: null, text: T.none(q, period),
      action: periodWord(period) ? { id: 'period-all', label: T.periodAll } : null });
  } else if (state === 'failed' || state === 'archiveBusy') {
    notes.push({ kind: state, icon: TALK_ICONS.warn, title: null, text: state === 'failed' ? T.failed : T.archiveBusy, action: { id: 'retry', label: T.retry } });
  } else if (state === 'results' && (pageError === 'failed' || pageError === 'busy')) {
    // eine Folgeseite scheiterte – die Treffer bleiben, der Satz der Stufe steht darunter.
    notes.push({ kind: pageError === 'busy' ? 'pageBusy' : 'pageFailed', icon: TALK_ICONS.warn, title: null,
      text: pageError === 'busy' ? T.archiveBusy : T.failed, action: { id: 'retry', label: T.retry } });
  }
  if (partial === true && (state === 'results' || state === 'empty')) notes.push({ kind: 'partial', icon: null, title: null, text: T.partial, action: null });
  if (offArchive(archive) && ['busy', 'results', 'empty', 'failed', 'archiveBusy'].includes(state)) {
    notes.push({ kind: 'off', icon: null, title: null, text: T.off, action: null });
  }
  return notes;
}

/** Ansage nach einer abgeschlossenen Suche (Live-Bereiche sparsam, 10): Zahl der Treffer, leerer Zustand oder Fehler; sonst ''. */
export function talksAnnounce(state, answer, query, period) {
  const partial = !!answer && answer.partial === true ? ` ${T.partial}` : '';
  if (state === 'results') return T.announce(answer && Number.isInteger(answer.total) ? answer.total : 0) + partial;
  if (state === 'empty') return T.none(talkQuery(query), period) + partial;
  if (state === 'failed') return T.failed;
  if (state === 'archiveBusy') return T.archiveBusy;
  return '';
}

/** „20 weitere Treffer zeigen“, am Ende der Rest; null ohne next oder nach TALKS_MAX_PAGES Seiten. */
export function talksMore({ total = 0, shown = 0, next = null, pages = 1 } = {}) {
  if (!Number.isInteger(next) || pages >= TALKS_MAX_PAGES) return null;
  const rest = total - shown;
  return T.more(rest > 0 ? Math.min(TALKS_PAGE, rest) : TALKS_PAGE);
}

/** Platzhalter und Name des Suchfelds der Kopfzeile nach der Lage des Archivs (5.1). */
export function talksSearchLabels(archive) {
  const readable = !!archive && Number.isFinite(archive.readable) && archive.readable > 0;
  return readable ? { placeholder: T.placeholder, label: T.label } : { placeholder: T.placeholderPlain, label: T.labelPlain };
}

// ---------- Treffer (5.3, 10) ----------

function titleOf(hit) {
  if (isText(hit.title) && hit.title.trim() !== '') return hit.title;
  const name = folderName(hit.cwd);
  return name !== '' ? name : NO_TITLE;
}

function agentsOf(hit) {
  if (hit.agentEvents <= 0) return '';
  if (hit.agentEvents >= hit.events && hit.agentCount === 1 && isText(hit.agentNames[0])) return T.inAgent(hit.agentNames[0]);
  return T.inAgents(hit.agentEvents);
}

/** Was die Zeile eines Treffers zeigt (Vertrag im Kopf). */
export function talkRowView(hit, ctx = {}) {
  const h = normalizeHit(hit && typeof hit === 'object' ? hit : {});
  const title = titleOf(h);
  const project = projectName(h.cwd, ctx.names);
  const countText = T.spots(h.events);
  const agents = agentsOf(h);
  const spot = h.spots.find(s => s.text !== '') ?? null;
  const snippet = spot ? spot.text : '';
  const parts = [title, project, whenText(h.newest, ctx.now, ctx.tz), countText, agents];
  if (snippet !== '') parts.push(T.snippet(snippet));
  return {
    sessionId: h.sessionId,
    title,
    time: rowTime(h.newest, ctx.now, ctx.tz),
    project,
    count: countText,
    agents,
    meta: [project, countText, agents].filter(isText).join(' · '),
    snippet,
    segments: markSegments(snippet, ctx.terms),
    label: parts.filter(isText).join(', '),
  };
}

/** Name eines Treffers für Bildschirmleser (10). */
export function talkRowName(hit, ctx = {}) {
  return talkRowView(hit, ctx).label;
}

// ---------- Fundstellen (5.4) ----------

/** Abschnitt „Fundstellen zu „‹Text›““ (Vertrag im Kopf). */
export function spotsView(hit, query, { now, tz } = {}) {
  const h = normalizeHit(hit && typeof hit === 'object' ? hit : {});
  const q = talkQuery(query);
  const terms = talkTerms(q).terms;
  const rows = h.spots.slice(0, TALK_SPOTS).map(s => ({ who: s.main ? T.main : T.agent(s.name), when: whenText(s.at, now, tz), segments: markSegments(s.text, terms) }));
  const rest = h.events - rows.length;
  // Ohne einen Ausschnitt kein „und ‹n› weitere …“ und statt der Quelle der Satz; der Zähler im Kopf bleibt.
  const archiveKey = (h.spots.find(s => s.key !== null) ?? { key: null }).key; // Ziel von „Im Archiv öffnen“ (die Seite entscheidet über den Knopf)
  if (rows.length === 0) return { title: T.spotsTitle(q), count: h.events, rows, more: null, note: T.spotsNone, archiveKey };
  return { title: T.spotsTitle(q), count: h.events, rows, more: rest > 0 ? T.moreSpots(rest) : null, note: T.spotsNote, archiveKey };
}
