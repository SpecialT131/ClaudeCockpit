// central-stats-format.js – reine Regeln des Bereichs „Statistik“ der Zentrale und der Kennzahlen der Sitzungsseite
// Zweck: alles am Bereich „Statistik“, was ohne DOM geht: die Übersicht central-stats (HostMessages.CentralStats) prüfen und aufbereiten,
//        den Umfang aus der Auswahl links (der der Artefakte), die Gewichte je Antwort, die Summen je Umfang und Zeitraum für Überblick und
//        Ranglisten, die Reihenfolge, die Zahlenformen, die leeren Zustände, die Kennzahlen der Sitzungsseite und den Wortlaut.
//        central-stats.js und central-stats-view.js und die Sitzungsseite bauen daraus; JsTests prüfen die Regeln
//        (CentralStatsFormatTests).
// Stand: 2026-12-22

import { artifactsScope } from './central-artifacts-format.js';
import { talkPeriod } from './central-talks-format.js';
import { folderKey, folderName, rowTime, sessionTitle } from './central-format.js';
import { nameKey } from './artifact-format.js';
import { formatDate, formatDecimal, formatInteger } from './format.js';
import { centralStatsTexts } from './texts/central-stats.js';
import { centralTalksTexts } from './texts/central-talks.js';

const NNBSP = '\u202F';
const DASH = '–';
const SHORT_ID = 8;

/** Symbole des Bereichs. */
export const STATS_ICONS = Object.freeze({
  area: '\uE9D2', all: '\uE8A9', folder: '\uE8B7', session: '\uE8BD', side: '\uF57C', models: '\uE950', agents: '\uE99A',
  skills: '\uEA86', tools: '\uE90F', mcp: '\uE968', files: '\uE8A5', unknown: '\uE9CE', image: '\uE91B', info: '\uE946',
  warn: '\uE7BA', collapsed: '\uE76C', expanded: '\uE70D', attached: '\uE71B',
});

// Texte der Sprache der Seite (texts/central-stats.js); Zeiträume nur aus centralTalks
const X = centralStatsTexts;
const TX = X.texts;
const PERIODS = centralTalksTexts.periods;
const own = (object, key) => Object.prototype.hasOwnProperty.call(object, key);
const periodIn = period => (own(PERIODS, period) ? PERIODS[period] : PERIODS.all);

/** Tag „JJJJ-MM-TT“ als Datum-Ersatz für format.js (ohne Überlauf ungültiger Tage). */
const dayParts = day => ({ getFullYear: () => Number(day.slice(0, 4)), getMonth: () => Number(day.slice(5, 7)) - 1, getDate: () => Number(day.slice(8, 10)) });

/** „2026-11-24“ → „24.11.2026“; sonst „–“. */
function shownDate(day) {
  return typeof day === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(day) ? formatDate(dayParts(day)) : DASH;
}

/** Verhältnis mit dem Dezimalzeichen des Profils, höchstens drei Nachkommastellen („1,25“, „0,025“). */
function ratioText(x) {
  if (typeof x !== 'number' || !Number.isFinite(x)) return DASH;
  return formatDecimal(Math.round(x * 1000) / 1000);
}
const rangeText = r => (r.min === r.max ? ratioText(r.min) : X.range({ min: ratioText(r.min), max: ratioText(r.max) }));

export const STATS_TEXTS = Object.freeze({
  ...TX,
  sections: X.sections,
  sessionChip: title => TX.sessionChip({ title }),
  sideChip: n => TX.sideChip({ n, one: n === 1 }),
  periodChip: period => (own(X.chips, period) ? X.chips[period] : X.chips.all),
  periodIn,
  source: ({ date = null, archive = true, period = 'all' } = {}) => TX.source({ date: shownDate(date), archive: archive !== false, all: period === 'all' }),
  readingAll: (done, total, percent) => TX.readingAll({ done, total, one: total === 1, percent }),
  readingProject: percent => TX.readingProject({ percent }),
  readingSession: percent => TX.readingSession({ percent }),
  readingSide: (done, total, percent) => TX.readingSide({ done, total, percent }),
  overviewSub: (period, unknown) => TX.overviewSub({ when: periodIn(period), unknown }),
  figProjectsSub: period => TX.figProjectsSub({ when: periodIn(period) }),
  figWholeSub: period => TX.figWholeSub({ when: periodIn(period) }),
  figProjectSub: (share, period) => TX.figProjectSub({ share, when: periodIn(period) }),
  figAnswersSub: n => TX.figAnswersSub({ n }),
  figBaselineSub: (avg, max) => TX.figBaselineSub({ avg, max }),
  figBaselineSessionSub: (share, context) => TX.figBaselineSessionSub({ share, context }),
  segmentTokens: (kind, share) => TX.segmentTokens({ kind, share }),
  segmentUse: (kind, share) => TX.segmentUse({ kind, share }),
  firstText: kind => TX.firstText({ kind }),
  captionFirst: (name, shown, total) => TX.captionFirst({ name, shown: statInt(shown), total: statInt(total) }),
  unknownTitle: n => TX.unknownTitle({ n: statInt(n), one: n === 1 }),
  unknownText: ids => TX.unknownText({ ids }),
  byUserSome: n => TX.byUserSome({ n: statInt(n) }),
  answersShort: n => TX.answersShort({ n: statInt(n) }),
  showAll: n => TX.showAll({ n: statInt(n) }),
  showMore: k => TX.showMore({ n: statInt(k) }),
  mcpTools: n => TX.mcpTools({ n: statInt(n), one: n === 1 }),
  mcpToggle: (server, n) => TX.mcpToggle({ server, n: statInt(n), one: n === 1 }),
  mcpToolOf: server => TX.mcpToolOf({ server }),
  unknownSession: id => TX.unknownSession({ id: String(id).slice(0, SHORT_ID) }),
  projectPick: name => TX.projectPick({ name }),
  sessionPick: title => TX.sessionPick({ title }),
  projectsPending: n => TX.projectsPending({ n: statInt(n), one: n === 1 }),
  agentsTotal: share => TX.agentsTotal({ share }),
  filesSub: images => TX.filesSub({ images }),
  // So zählt die Statistik (4.13; Faktoren und Grundpreise aus statsView().how, nie als Text)
  howFacts: how => {
    const h = how && typeof how === 'object' ? how : {};
    const f = h.factors;
    const base = Array.isArray(h.models) && h.models.length > 0 ? ` (${h.models.map(m => `${m.name} ${ratioText(m.base)}`).join(', ')})` : '';
    const date = h.date ?? DASH;
    const share = f
      ? TX.howShare({ w5: rangeText(f.w5), w1h: rangeText(f.w1h), read: rangeText(f.read), out: rangeText(f.out), base, date })
      : TX.howShareBare({ date });
    return [[...TX.howCounted], [TX.howShareTerm, share], [...TX.howEstimated], [...TX.howBaseline], [...TX.howContext], [...TX.howPeriod], [...TX.howSources]];
  },
  empty: Object.freeze({ ...TX.empty, periodText: period => TX.empty.periodText({ when: periodIn(period) }) }),
  session: Object.freeze({
    ...TX.session,
    windowOf: (share, size) => TX.session.windowOf({ share, size }),
    baseline: value => TX.session.baseline({ value }),
    inAgents: n => TX.session.inAgents({ n }),
    cacheRead: share => TX.session.cacheRead({ share }),
  }),
  band: (done, total) => TX.band({ done, total, one: total === 1 }),
});

const T = STATS_TEXTS;

// ---------- Zahlen (4.15) ----------

const isCount = n => typeof n === 'number' && Number.isFinite(n) && n >= 0;
const comma = text => formatDecimal(text);
/** Nachkommastellen ohne Nullen am Ende („1,60“ → „1,6“, „2,00“ → „2“). */
const trimmed = text => (text.includes('.') ? text.replace(/0+$/, '').replace(/\.$/, '') : text);

/** Zahl und Einheit der Kurzform (erst runden, dann die Einheit wählen) oder null. */
function tokenParts(n) {
  if (!isCount(n)) return null;
  if (Math.round(n) < 1000) return { num: String(Math.round(n)), unit: '' };
  if (n < 9950) return { num: comma(trimmed((n / 1e3).toFixed(1))), unit: 'k' };
  if (Math.round(n / 1e3) < 1000) return { num: String(Math.round(n / 1e3)), unit: 'k' };
  if (n < 99.95e6) return { num: comma(trimmed((n / 1e6).toFixed(1))), unit: 'M' };
  if (Math.round(n / 1e6) < 1000) return { num: String(Math.round(n / 1e6)), unit: 'M' };
  const g = n / 1e9;
  const digits = g < 9.995 ? 2 : g < 99.95 ? 1 : 0;
  return { num: comma(trimmed(g.toFixed(digits))), unit: 'Mrd' };
}

/** Token in Kurzform: „812“, „4,1 k“, „38 k“, „1,2 M“, „212 M“, „1,65 Mrd“ (en „1.65 B“; U+202F vor der Einheit); ungültig „–“. */
export function statTokens(n) {
  const p = tokenParts(n);
  if (!p) return DASH;
  return p.unit === '' ? p.num : `${p.num}${NNBSP}${X.units[p.unit]}`;
}

/** Token ausgeschrieben für Bildschirmleser: „1,65 Milliarden“, „212 Millionen“, „38 Tausend“, „812“; ungültig „–“. */
export function statTokensSpoken(n) {
  const p = tokenParts(n);
  if (!p) return DASH;
  return p.unit === '' ? p.num : `${p.num} ${X.spoken[p.unit]({ one: p.num === '1' })}`;
}

/** Ganze Zahl mit Tausendertrenner: de immer U+202F („34 494“), en nach dem Profil der Region; ungültig „–“. */
export function statInt(n) {
  if (typeof n !== 'number' || !Number.isFinite(n)) return DASH;
  if (X.thousands === null) return formatInteger(n);
  const r = Math.round(n);
  const digits = String(Math.abs(r));
  let out = '';
  for (let i = 0; i < digits.length; i++) {
    if (i > 0 && (digits.length - i) % 3 === 0) out += X.thousands;
    out += digits[i];
  }
  return r < 0 ? `-${out}` : out;
}

/** Prozent: ab 10 ganz („31 %“), darunter eine Nachkommastelle („4,3 %“), unter 0,1 „< 0,1 %“, null „0 %“ (en „31%“); ungültig „–“. */
export function statPercent(p) {
  if (!isCount(p)) return DASH;
  if (p === 0) return X.percent.value({ n: '0' });
  if (p < 0.1) return X.percent.less({ n: formatDecimal('0.1') });
  if (p >= 9.95) return X.percent.value({ n: String(Math.round(p)) });
  return X.percent.value({ n: comma(p.toFixed(1)) });
}

// ---------- Übersicht (central-stats) ----------

const isText = value => typeof value === 'string' && value !== '';
const list = value => (Array.isArray(value) ? value : []);
const count = value => (isCount(value) ? value : 0);
const lowerId = value => (isText(value) ? value.toLowerCase() : '');
const DAY_RE = /^\d{4}-\d{2}-\d{2}$/;
const dayOf = value => (typeof value === 'string' && DAY_RE.test(value) ? value : null);
const USAGE_KINDS = new Set(['all', 'effort', 'agent']);
const TOOL_KINDS = new Set(['tool', 'mcp', 'skill', 'file']);
const flag = value => value === 1 || value === true;

/** Sätze { in, w5, w1h, read, out } eines Eintrags oder null, wenn einer fehlt oder ungültig ist. */
function ratesOfEntry(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const r = { in: raw.in, w5: raw.w5, w1h: raw.w1h, read: raw.read, out: raw.out };
  return isCount(r.in) && isCount(r.w5) && isCount(r.w1h) && isCount(r.read) && isCount(r.out) ? r : null;
}

function normalizeWeights(raw) {
  const w = raw && typeof raw === 'object' ? raw : {};
  const src = w.models && typeof w.models === 'object' && !Array.isArray(w.models) ? w.models : {};
  const models = new Map();
  for (const id of Object.keys(src)) {
    const base = ratesOfEntry(src[id]);
    if (!isText(id) || !base) continue;
    models.set(id, { id, name: isText(src[id].name) ? src[id].name : id, ...base, long: ratesOfEntry(src[id].long) });
  }
  return { date: dayOf(w.date), models };
}

function normalizeCatalog(raw) {
  const out = [];
  for (const m of list(raw)) {
    if (!m || typeof m !== 'object' || !isText(m.id) || out.some(x => x.id === m.id)) continue;
    out.push({ id: m.id, name: isText(m.name) ? m.name : m.id, window: isCount(m.window) && m.window > 0 ? m.window : null,
      efforts: list(m.efforts).filter(isText) });
  }
  return out;
}

/** Übersicht des Hosts geprüft und aufbereitet (Vertrag im Kopf). */
export function normalizeStats(message) {
  const m = message && typeof message === 'object' ? message : {};
  const sessions = [];
  const byId = new Map();
  const slots = [];
  for (const raw of list(m.sessions)) {
    if (!raw || typeof raw !== 'object' || !isText(raw.id)) {
      slots.push(-1);
      continue;
    }
    const known = byId.get(raw.id.toLowerCase());
    if (known) {
      slots.push(known.index);
      continue;
    }
    const s = { index: sessions.length, id: raw.id, cwd: isText(raw.cwd) ? raw.cwd : null, folder: folderKey(raw.cwd),
      baseline: isCount(raw.baseline) ? raw.baseline : null, baselineDay: dayOf(raw.baselineDay), last: isText(raw.last) ? raw.last : null,
      mainModel: null };
    sessions.push(s);
    byId.set(raw.id.toLowerCase(), s);
    slots.push(s.index);
  }
  const slot = v => (Number.isInteger(v) && v >= 0 && v < slots.length ? slots[v] : -1);
  const rowsOf = (field, minLength, make) => {
    const out = [];
    for (const r of list(m[field])) {
      if (!Array.isArray(r) || r.length < minLength) continue;
      const s = slot(r[0]);
      if (s < 0) continue;
      const row = make(r, s);
      if (row) out.push(row);
    }
    return out;
  };
  const usage = rowsOf('usage', 12, (r, s) => (USAGE_KINDS.has(r[2]) && typeof r[3] === 'string' && isText(r[4])
    ? { s, day: dayOf(r[1]), kind: r[2], key: r[3], model: r[4], tier: r[5] === 1 ? 1 : 0, answers: count(r[6]), input: count(r[7]),
      w5: count(r[8]), w1h: count(r[9]), read: count(r[10]), out: count(r[11]) }
    : null));
  const context = rowsOf('context', 5, (r, s) => ({ s, day: dayOf(r[1]), requests: count(r[2]), sum: count(r[3]), max: count(r[4]) }));
  const tools = rowsOf('tools', 9, (r, s) => (TOOL_KINDS.has(r[2]) && isText(r[3])
    ? { s, day: dayOf(r[1]), kind: r[2], key: r[3], agent: flag(r[4]), calls: count(r[5]), est: count(r[6]), images: count(r[7]), byUser: flag(r[8]) }
    : null));
  const runs = rowsOf('runs', 4, (r, s) => (typeof r[2] === 'string' ? { s, day: dayOf(r[1]), agentType: r[2], runs: count(r[3]) } : null));
  // Modell mit den meisten Hauptantworten der ganzen Sitzung, Gleichstand nach Kennung.
  const mains = new Map();
  for (const r of usage) {
    if (r.kind !== 'all' || r.key !== 'main') continue;
    const per = mains.get(r.s) ?? new Map();
    per.set(r.model, (per.get(r.model) ?? 0) + r.answers);
    mains.set(r.s, per);
  }
  for (const [s, per] of mains) {
    let best = null;
    for (const [id, answers] of per) if (!best || answers > best.answers || (answers === best.answers && id < best.id)) best = { id, answers };
    sessions[s].mainModel = best;
  }
  return {
    failed: m.failed === true, rebuilt: m.rebuilt === true, firstPass: m.firstPass === true, archive: m.archive !== false,
    recentFrom: dayOf(m.recentFrom), weights: normalizeWeights(m.weights), catalog: normalizeCatalog(m.catalog), sessions, byId,
    usage, context, tools, runs,
  };
}

const EMPTY_STATE = normalizeStats(null);
const validState = state => (state && typeof state === 'object' && Array.isArray(state.sessions) && Array.isArray(state.usage)
  && state.byId instanceof Map ? state : null);

// ---------- Umfang (4.2) und Gewichte ----------

/** Umfang der Auswahl links: derselbe wie im Bereich „Artefakte“ (Vertrag im Kopf). */
export function statsScope(key, ctx) {
  return artifactsScope(key, ctx);
}

function ratesOf(row, weights) {
  if (!row || typeof row !== 'object' || !isText(row.model)) return null;
  const models = weights && typeof weights === 'object' ? weights.models : null;
  let entry = null;
  if (models instanceof Map) entry = models.get(row.model) ?? null;
  else if (models && typeof models === 'object' && own(models, row.model)) entry = models[row.model];
  const base = ratesOfEntry(entry);
  if (!base) return null;
  return (row.tier === 1 && ratesOfEntry(entry.long)) || base;
}

/** Gewichtet je Art: [neue Eingabe, Cache schreiben, Cache lesen, Ausgabe] (Einheit gleichgültig, nur Verhältnisse). */
const kindWeights = (row, r) => [count(row.input) * r.in / 1e6, (count(row.w5) * r.w5 + count(row.w1h) * r.w1h) / 1e6,
  count(row.read) * r.read / 1e6, count(row.out) * r.out / 1e6];

/** Gewichteter Verbrauch einer Zeile oder null (Vertrag im Kopf). */
export function weightOf(row, weights) {
  const r = ratesOf(row, weights);
  if (!r) return null;
  const k = kindWeights(row, r);
  return k[0] + k[1] + k[2] + k[3];
}

/** Eintrag des Modellkatalogs zu einer Kennung: gleich, sonst längstes Präfix mit Datum, Klammer, „@“ oder „:“ dahinter, sonst ein
 *  Eintrag mit Datum hinter der Kennung (wie ModelWeights.Find des Hosts). */
function catalogOf(id, catalog) {
  if (!isText(id)) return null;
  let best = null;
  for (const m of catalog) {
    if (m.id === id) return m;
    const rest = id.slice(m.id.length);
    if (id.startsWith(m.id) && (rest[0] === '[' || rest[0] === '@' || rest[0] === ':' || /^-\d{8}(?!\d)/.test(rest))
      && (!best || m.id.length > best.id.length)) best = m;
  }
  if (best) return best;
  return catalog.find(m => m.id.startsWith(id) && /^-\d{8}$/.test(m.id.slice(id.length))) ?? null;
}
const windowOf = (model, catalog) => (model ? catalogOf(model.id, catalog)?.window ?? null : null);
const modelName = (id, weights) => (weights.models instanceof Map && weights.models.get(id)?.name) || id;

// ---------- Summen ----------

const newAcc = () => ({ answers: 0, input: 0, write: 0, read: 0, out: 0, weight: 0, hasWeight: false, unknown: 0 });
function addUse(a, r, w) {
  a.answers += r.answers;
  a.input += r.input;
  a.write += r.w5 + r.w1h;
  a.read += r.read;
  a.out += r.out;
  if (w === null) a.unknown += r.answers;
  else {
    a.weight += w;
    a.hasWeight = true;
  }
}
/** Summe einer Gruppe um die einer anderen erweitern (Projekt aus seinen Sitzungen). */
function mergeAcc(a, b) {
  a.answers += b.answers;
  a.input += b.input;
  a.write += b.write;
  a.read += b.read;
  a.out += b.out;
  a.weight += b.weight;
  a.hasWeight = a.hasWeight || b.hasWeight;
  a.unknown += b.unknown;
}
const accOf = (map, key) => {
  let a = map.get(key);
  if (!a) map.set(key, (a = newAcc()));
  return a;
};
const tokensOf = a => ({ input: a.input, write: a.write, read: a.read, out: a.out, total: a.input + a.write + a.read + a.out });
const cacheOf = a => (a.input + a.write + a.read > 0 ? (a.read * 100) / (a.input + a.write + a.read) : null);
const shareOf = (part, whole) => (whole > 0 ? (part * 100) / whole : 0);
const compareText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const byName = (a, b) => compareText(nameKey(a.name), nameKey(b.name)) || compareText(String(a.name), String(b.name))
  || compareText(String(a.key), String(b.key));

/** Reihenfolge der genauen Listen (Rechenregeln im Kopf). */
function byUse(a, b) {
  const pa = a.pending === true;
  const pb = b.pending === true;
  if (pa !== pb) return pa ? 1 : -1;
  if (!pa) {
    const ka = a.weight !== null;
    const kb = b.weight !== null;
    if (ka !== kb) return ka ? -1 : 1;
    const d = ka ? b.weight - a.weight : b.tokens.total - a.tokens.total;
    if (d !== 0) return d;
  }
  return byName(a, b);
}
const byEst = (a, b) => (b.est ?? 0) - (a.est ?? 0) || byName(a, b);

function exactRow(key, name, a, total, extra = {}) {
  return { key, name, share: a.hasWeight ? shareOf(a.weight, total) : null, weight: a.hasWeight ? a.weight : null, answers: a.answers,
    tokens: tokensOf(a), cache: cacheOf(a), partial: a.hasWeight && a.unknown > 0, ...extra };
}

const newEst = () => ({ calls: 0, est: 0, images: 0, userCalls: 0 });
function estRow(key, name, a, sum, extra = {}) {
  const pure = a.est === 0 && a.images > 0;
  return { key, name, calls: a.calls, est: pure ? null : a.est, perCall: pure || a.calls === 0 ? null : a.est / a.calls,
    share: shareOf(a.est, sum), images: a.images, image: a.images > 0, ...extra };
}
const estSum = map => {
  let sum = 0;
  for (const a of map.values()) sum += a.est;
  return sum;
};

/** Grundlast über Sitzungen: Anteil nach Anfragen gemittelt, Ø und höchstens der Grundlast (4.7). */
function baselineSummary(items) {
  let weighted = 0;
  let requests = 0;
  let sum = 0;
  let n = 0;
  let max = null;
  for (const x of items) {
    if (x.baselineShare !== null && x.requests > 0) {
      weighted += x.baselineShare * x.requests;
      requests += x.requests;
    }
    if (x.baseline !== null) {
      sum += x.baseline;
      n++;
      if (max === null || x.baseline > max) max = x.baseline;
    }
  }
  return { share: requests > 0 ? weighted / requests : null, avg: n > 0 ? sum / n : null, max };
}

/** Höchster Kontext über Sitzungen samt Fenster der Sitzung, die ihn hält. */
function contextTop(items) {
  let top = null;
  for (const x of items) if (x.contextMax !== null && (!top || x.contextMax > top.contextMax)) top = x;
  return top ? { contextMax: top.contextMax, window: top.window, contextPercent: top.contextPercent } : { contextMax: null, window: null, contextPercent: null };
}

function titleMap(titles) {
  const map = new Map();
  if (titles instanceof Map) {
    for (const [id, title] of titles) if (isText(id)) map.set(id.toLowerCase(), typeof title === 'string' && title.trim() !== '' ? title : null);
  } else {
    for (const row of list(titles)) if (row && typeof row === 'object' && isText(row.sessionId)) map.set(row.sessionId.toLowerCase(), sessionTitle(row));
  }
  return map;
}

function bandMap(projects) {
  const map = new Map();
  for (const p of list(projects)) {
    if (!p || typeof p !== 'object' || p.unknown === true || !isText(p.key) || !p.key.startsWith('p:')) continue;
    const fk = folderKey(p.cwd) ?? folderKey(p.key.slice(2));
    if (fk !== null && !map.has(fk)) map.set(fk, p);
  }
  return map;
}

/** Zeitraum als Prüfung des Tags: ab dem ersten Tag (talkPeriod, Tagesregel von inPeriod); day null nur in „Alle“. */
function periodTest(period, now, tz) {
  const { from } = talkPeriod(period, now, tz);
  return from === null ? () => true : day => day !== null && day >= from;
}

/** Sitzungen im Umfang als Feld von Wahrheitswerten nach Stelle. */
function scopeMask(data, scope) {
  const kind = scope.kind;
  if (kind === 'all') return data.sessions.map(() => true);
  if (kind === 'folder') {
    const folders = new Set(list(scope.folders));
    return data.sessions.map(s => s.folder !== null && folders.has(s.folder));
  }
  if (kind === 'session' || kind === 'side') {
    const ids = new Set(list(scope.sessionIds).map(lowerId));
    return data.sessions.map(s => ids.has(s.id.toLowerCase()));
  }
  return data.sessions.map(() => false);
}

/** Abschnitte je Umfang in der Folge der Sprungleiste (4.2, 4.6); angehängt und ohne Umfang keine. „Hinweise“ nach dem Überblick, nicht bei einer Sitzung. */
const SECTIONS = Object.freeze({
  all: Object.freeze(['overview', 'hints', 'projects', 'models', 'agents', 'skills', 'tools', 'mcp', 'files']),
  folder: Object.freeze(['overview', 'hints', 'sessions', 'models', 'agents', 'skills', 'tools', 'mcp', 'files']),
  side: Object.freeze(['overview', 'hints', 'sessions', 'models', 'agents', 'skills', 'tools', 'mcp', 'files']),
  session: Object.freeze(['overview', 'models', 'agents', 'skills', 'tools', 'mcp', 'files']),
});

/** Faktoren und Grundpreise aus der Tabelle des Hosts. */
function howView(weights) {
  const models = [...weights.models.values()].filter(m => m.in > 0);
  const date = weights.date ? shownDate(weights.date) : null;
  if (models.length === 0) return { date, factors: null, models: [] };
  const range = key => {
    const values = models.map(m => Math.round((m[key] / m.in) * 1000) / 1000);
    return { min: Math.min(...values), max: Math.max(...values) };
  };
  const top = Math.max(...models.map(m => m.in));
  const sorted = models.slice().sort((a, b) => b.in - a.in || compareText(nameKey(a.name), nameKey(b.name)));
  return { date, factors: { w5: range('w5'), w1h: range('w1h'), read: range('read'), out: range('out') },
    models: sorted.map(m => ({ name: m.name, base: m.in / top })) };
}

const emptyOf = (kind, place, title, { icon = null, text = null, action = null, status = false } = {}) => ({ kind, place, icon, title, text, action, status });

/** Leerer Zustand nach 4.14 oder null. */
function emptyView({ state, kind, failed, firstPass, period, global, counted, anyTime, inPeriod }) {
  const E = T.empty;
  if (!state || (failed && state.sessions.length === 0)) return emptyOf('loading', 'loading', E.loading);
  if (kind === 'attached') {
    return emptyOf('attached', 'wide', E.attachedTitle, { icon: STATS_ICONS.attached, text: E.attachedText,
      action: { id: 'all-projects', label: E.allProjectsShow } });
  }
  const notCounted = () => (kind === 'folder' ? emptyOf('notCounted', 'body', E.notCountedProjectTitle, { text: E.notCountedProjectText })
    : kind === 'session' ? emptyOf('notCounted', 'body', E.notCountedSessionTitle, { text: E.notCountedSessionText })
      : emptyOf('notCounted', 'body', E.notCountedAllTitle, { text: E.notCountedAllText }));
  if (global === 0) return firstPass ? notCounted() : emptyOf('nothing', 'wide', E.nothingTitle, { icon: STATS_ICONS.area, text: E.nothingText });
  if (!counted) return kind === 'folder' || kind === 'session' ? notCounted() : emptyOf('scope', 'body', E.scopeTitle, { text: E.scopeText });
  if (anyTime === 0) return emptyOf('scope', 'body', E.scopeTitle, { text: E.scopeText });
  if (inPeriod === 0) {
    return emptyOf('period', 'body', E.periodTitle, { text: E.periodText(period), action: { id: 'period-all', label: E.periodAction }, status: true });
  }
  return null;
}

/** Modell des Bereichs für Umfang und Zeitraum (Vertrag im Kopf). */
export function statsView(state, scope, ctx = {}) {
  const c = ctx && typeof ctx === 'object' ? ctx : {};
  const given = validState(state);
  const data = given ?? EMPTY_STATE;
  const sc = scope && typeof scope === 'object' && typeof scope.kind === 'string' ? scope : statsScope('all', {});
  const kind = sc.kind;
  const period = typeof c.period === 'string' ? c.period : 'all';
  const now = typeof c.now === 'number' && Number.isFinite(c.now) ? c.now : Date.now();
  const catalog = Array.isArray(c.catalog) ? normalizeCatalog(c.catalog) : data.catalog;
  const firstPass = typeof c.firstPass === 'boolean' ? c.firstPass : data.firstPass;
  const titles = titleMap(c.titles);
  const band = bandMap(c.projects);
  const inPeriod = periodTest(period, now, c.tz);
  const mask = scopeMask(data, sc);
  const sessionOf = s => data.sessions[s];

  // Verbrauch (usage): je Sitzung, Modell, Paar Modell/Effort und Agentenart; dazu das Ganze und je Ordner (Anteil am Ganzen und am Projekt).
  const total = newAcc();
  const knownTokens = newAcc();
  const useKinds = [0, 0, 0, 0];
  const bySession = new Map();
  const byModel = new Map();
  const byPair = new Map();
  const byAgent = new Map();
  const unknownIds = new Map();
  const grandByFolder = new Map();
  let grand = 0;
  let global = 0;
  let anyTime = 0;
  let agentAnswers = 0;
  for (const r of data.usage) {
    if (r.kind === 'all') {
      global += r.answers;
      if (mask[r.s]) anyTime += r.answers;
    }
    if (!inPeriod(r.day)) continue;
    const rates = ratesOf(r, data.weights);
    const k = rates ? kindWeights(r, rates) : null;
    const w = k ? k[0] + k[1] + k[2] + k[3] : null;
    if (r.kind === 'all' && w !== null) {
      grand += w;
      const fk = sessionOf(r.s).folder;
      grandByFolder.set(fk, (grandByFolder.get(fk) ?? 0) + w);
    }
    if (!mask[r.s]) continue;
    if (r.kind === 'all') {
      addUse(total, r, w);
      if (r.key === 'agent') agentAnswers += r.answers;
      if (w !== null) {
        addUse(knownTokens, r, w);
        for (let i = 0; i < 4; i++) useKinds[i] += k[i];
      } else unknownIds.set(r.model, (unknownIds.get(r.model) ?? 0) + r.answers);
      addUse(accOf(bySession, r.s), r, w);
      addUse(accOf(byModel, r.model), r, w);
    } else if (r.kind === 'effort') {
      let per = byPair.get(r.model);
      if (!per) byPair.set(r.model, (per = new Map()));
      addUse(accOf(per, r.key), r, w);
    } else addUse(accOf(byAgent, r.key), r, w);
  }
  const bezug = total.weight;

  // Kontext der Hauptsitzung im Zeitraum.
  const ctxBySession = new Map();
  for (const r of data.context) {
    if (!mask[r.s] || !inPeriod(r.day)) continue;
    const x = ctxBySession.get(r.s) ?? { requests: 0, sum: 0, max: 0 };
    x.requests += r.requests;
    x.sum += r.sum;
    if (r.max > x.max) x.max = r.max;
    ctxBySession.set(r.s, x);
  }

  // Sitzungen, die im Umfang und Zeitraum erscheinen.
  const appearing = [];
  for (const [s, a] of bySession) {
    const session = sessionOf(s);
    const cx = ctxBySession.get(s) ?? { requests: 0, sum: 0, max: 0 };
    const baseline = session.baseline;
    const baselineShare = baseline !== null && cx.requests > 0 && cx.sum > 0 ? Math.min(100, (baseline * cx.requests * 100) / cx.sum) : null;
    const contextMax = cx.max > 0 ? cx.max : null;
    const win = windowOf(session.mainModel, catalog);
    appearing.push({ s, session, a, requests: cx.requests, baseline, baselineShare, contextMax, window: win,
      contextPercent: contextMax !== null && win ? (contextMax * 100) / win : null });
  }

  const projectNameOf = (fk, cwd) => (fk === null ? STATS_TEXTS.unknownFolder : (band.get(fk) && isText(band.get(fk).name) ? band.get(fk).name : folderName(cwd) || STATS_TEXTS.unknownFolder));
  const projectOf = session => ({ key: session.folder !== null ? `p:${session.folder}` : null, name: projectNameOf(session.folder, session.cwd) });

  // Projekte („Alle Projekte“, 4.9).
  let projects = null;
  if (kind === 'all') {
    const groups = new Map();
    for (const x of appearing) {
      const fk = x.session.folder;
      let g = groups.get(fk);
      if (!g) groups.set(fk, (g = { fk, cwd: x.session.cwd, a: newAcc(), items: [] }));
      g.items.push(x);
      mergeAcc(g.a, x.a);
    }
    const rows = [];
    for (const g of groups.values()) {
      const p = g.fk !== null ? band.get(g.fk) ?? null : null;
      rows.push(exactRow(g.fk !== null ? `p:${g.fk}` : null, projectNameOf(g.fk, g.cwd), g.a, bezug, {
        path: p && isText(p.cwd) ? p.cwd : g.cwd, pending: false, missing: p ? p.exists === false : false, sessions: g.items.length,
        baseline: baselineSummary(g.items), ...contextTop(g.items),
      }));
    }
    let pending = 0;
    if (firstPass) {
      const counted = new Set(data.sessions.map(s => s.folder));
      for (const [fk, p] of band) {
        if (counted.has(fk) || p.onlyHidden === true) continue; // nur noch in der Liste der Ausgeblendeten: nichts zu zählen
        pending++;
        rows.push(exactRow(`p:${fk}`, isText(p.name) ? p.name : folderName(p.cwd) || fk, newAcc(), bezug, {
          path: isText(p.cwd) ? p.cwd : null, pending: true, missing: p.exists === false, sessions: 0,
          baseline: { share: null, avg: null, max: null }, contextMax: null, window: null, contextPercent: null,
        }));
      }
    }
    rows.sort(byUse);
    projects = { rows, pending };
  }

  // Sitzungen (Projekt und Nebeneinander, 4.9).
  let sessions = null;
  if (kind === 'folder' || kind === 'side') {
    const rows = appearing.map(x => {
      const id = x.session.id;
      const title = titles.has(id.toLowerCase()) ? titles.get(id.toLowerCase()) : undefined;
      return exactRow(`s:${id}`, title ?? T.unknownSession(id), x.a, bezug, {
        id, known: title !== undefined, last: x.session.last, when: rowTime(x.session.last, now, c.tz), project: projectOf(x.session),
        baseline: x.baseline, baselineShare: x.baselineShare, contextMax: x.contextMax, window: x.window, contextPercent: x.contextPercent,
      });
    });
    rows.sort(byUse);
    sessions = { rows };
  }

  // Modelle und Kreuztabelle.
  const modelRows = [];
  for (const [id, a] of byModel) {
    modelRows.push(exactRow(id, modelName(id, data.weights), a, bezug, { id, known: a.hasWeight,
      answerShare: a.hasWeight ? shareOf(a.answers - a.unknown, total.answers - total.unknown) : null }));
  }
  modelRows.sort(byUse);
  const present = new Set();
  for (const per of byPair.values()) for (const e of per.keys()) present.add(e);
  const order = [];
  const take = e => {
    if (present.has(e) && !order.includes(e)) order.push(e);
  };
  for (const row of modelRows) catalogOf(row.id, catalog)?.efforts.forEach(take);
  for (const m of catalog) m.efforts.forEach(take);
  const rest = [...present].filter(e => e !== '' && !order.includes(e)).sort(compareText);
  const columns = [...order, ...rest, ...(present.has('') ? [''] : [])].map(key => ({ key, name: key === '' ? T.noEffort : key }));
  const pairRows = modelRows.map(row => {
    const per = byPair.get(row.id) ?? new Map();
    return { key: row.key, name: row.name, known: row.known, share: row.share, answers: row.answers,
      cells: columns.map(col => {
        const a = per.get(col.key);
        return { key: col.key, empty: !a, share: a && row.known ? shareOf(a.weight, bezug) : null, answers: a ? a.answers : 0 };
      }) };
  });

  // Agenten (4.11): Art, Anteil, Läufe.
  const runs = new Map();
  let runsTotal = 0;
  for (const r of data.runs) {
    if (!mask[r.s] || !inPeriod(r.day)) continue;
    runs.set(r.agentType, (runs.get(r.agentType) ?? 0) + r.runs);
    runsTotal += r.runs;
  }
  for (const key of runs.keys()) if (!byAgent.has(key)) byAgent.set(key, { ...newAcc(), hasWeight: true });
  let agentWeight = 0;
  const agentRows = [];
  for (const [key, a] of byAgent) {
    agentWeight += a.weight;
    agentRows.push(exactRow(key, key === '' ? T.noType : key, a, bezug, { runs: runs.get(key) ?? 0 }));
  }
  agentRows.sort(byUse);

  // Geschätzte Listen (4.12): Werkzeuge, Skills, MCP-Werkzeuge, Dateien.
  const est = { tool: new Map(), skill: new Map(), mcp: new Map(), file: new Map() };
  const fileInfo = new Map();
  for (const r of data.tools) {
    if (!mask[r.s] || !inPeriod(r.day)) continue;
    let key = r.key;
    if (r.kind === 'file') {
      const session = sessionOf(r.s);
      key = `${session.folder ?? ''}\u0000${r.key}`;
      if (!fileInfo.has(key)) fileInfo.set(key, { path: r.key, project: projectOf(session) });
    }
    const a = est[r.kind].get(key) ?? newEst();
    a.calls += r.calls;
    a.est += r.est;
    a.images += r.images;
    if (r.byUser) a.userCalls += r.calls;
    est[r.kind].set(key, a);
  }
  const simple = map => {
    const sum = estSum(map);
    const rows = [...map].map(([key, a]) => estRow(key, key, a, sum)).sort(byEst);
    return { rows, est: sum };
  };
  const tools = simple(est.tool);
  const skillSum = estSum(est.skill);
  const skills = { rows: [...est.skill].map(([key, a]) => {
    const onlyUser = a.calls > 0 && a.userCalls >= a.calls;
    return estRow(key, onlyUser ? `/${key}` : key, a, skillSum, { userCalls: a.userCalls, onlyUser });
  }).sort(byEst), est: skillSum };
  const mcpSum = estSum(est.mcp);
  const servers = new Map();
  for (const [key, a] of est.mcp) {
    const at = key.lastIndexOf('/');
    const server = at > 0 ? key.slice(0, at) : key;
    const tool = at > 0 ? key.slice(at + 1) : key;
    let g = servers.get(server);
    if (!g) servers.set(server, (g = { a: newEst(), children: [] }));
    g.a.calls += a.calls;
    g.a.est += a.est;
    g.a.images += a.images;
    g.children.push(estRow(key, tool, a, mcpSum));
  }
  const mcp = { rows: [...servers].map(([server, g]) => estRow(server, server, g.a, mcpSum, { tools: g.children.length, children: g.children.sort(byEst) }))
    .sort(byEst), est: mcpSum };
  const fileSum = estSum(est.file);
  const fileRows = [...est.file].map(([key, a]) => {
    const info = fileInfo.get(key);
    const at = Math.max(info.path.lastIndexOf('/'), info.path.lastIndexOf('\\'));
    return estRow(key, at < 0 ? info.path : info.path.slice(at + 1), a, fileSum, { path: info.path, dir: at < 0 ? '' : info.path.slice(0, at),
      project: info.project });
  }).sort(byEst);
  const fileProjects = new Set(fileRows.map(r => r.project.key));
  const files = { rows: fileRows, est: fileSum, withProject: kind === 'all' || (kind === 'side' && fileProjects.size > 1), images: fileRows.some(r => r.image) };

  // Überblick (4.7).
  const known = tokensOf(knownTokens);
  const useSum = useKinds[0] + useKinds[1] + useKinds[2] + useKinds[3];
  const kinds = ['input', 'write', 'read', 'out'].map((key, i) => ({ key, tokens: known[key], tokenShare: shareOf(known[key], known.total),
    useShare: shareOf(useKinds[i], useSum) }));
  let baseline;
  if (kind === 'session') {
    const x = appearing[0] ?? null;
    baseline = x ? { value: x.baseline, share: x.baselineShare, avg: null, max: null, contextMax: x.contextMax, window: x.window,
      contextPercent: x.contextPercent }
      : { value: null, share: null, avg: null, max: null, contextMax: null, window: null, contextPercent: null };
  } else baseline = { value: null, ...baselineSummary(appearing), ...contextTop(appearing) };
  const sessionFolder = kind === 'session'
    ? (data.byId.get(lowerId(list(sc.sessionIds)[0]))?.folder ?? list(sc.folders)[0] ?? null) : null;
  const unknownList = [...unknownIds].sort((a, b) => b[1] - a[1] || compareText(a[0], b[0]));
  const overview = {
    kind, total: bezug,
    projects: projects ? projects.rows.filter(p => !p.pending).length : null,
    wholeShare: kind === 'all' ? null : grand > 0 ? (bezug * 100) / grand : null,
    projectShare: kind === 'session' && sessionFolder !== null && (grandByFolder.get(sessionFolder) ?? 0) > 0
      ? (bezug * 100) / grandByFolder.get(sessionFolder) : null,
    answers: total.answers, agentAnswers, tokens: known, kinds, cache: cacheOf(knownTokens), baseline,
    unknown: { answers: unknownList.reduce((n, x) => n + x[1], 0), ids: unknownList.map(x => x[0]) },
  };

  // Zustand (4.14): gezählt heißt, stats.db kennt eine Sitzung der Auswahl.
  const ids = list(sc.sessionIds).map(lowerId);
  const folders = new Set(list(sc.folders));
  const counted = kind === 'all' ? data.sessions.length > 0
    : kind === 'folder' ? data.sessions.some(s => s.folder !== null && folders.has(s.folder))
      : kind === 'session' || kind === 'side' ? ids.some(id => data.byId.has(id)) : false;
  const empty = emptyView({ state: given, kind, failed: data.failed, firstPass, period, global, counted, anyTime, inPeriod: total.answers });

  return {
    kind, period, firstPass, sections: own(SECTIONS, kind) ? [...SECTIONS[kind]] : [],
    overview, projects, sessions,
    models: { rows: modelRows, answers: total.answers },
    pair: { columns, rows: pairRows },
    agents: { rows: agentRows, share: shareOf(agentWeight, bezug), runs: runsTotal },
    skills, tools, mcp, files,
    how: howView(data.weights),
    empty,
  };
}

// ---------- Sitzungsseite ----------

/** Kennzahlen einer Sitzung über die ganze Sitzung (Vertrag im Kopf) oder null, wenn stats.db sie nicht kennt. */
export function sessionStats(state, sessionId, catalog) {
  const data = validState(state);
  if (!data || !isText(sessionId)) return null;
  const session = data.byId.get(sessionId.toLowerCase());
  if (!session) return null;
  const s = session.index;
  const cat = Array.isArray(catalog) ? normalizeCatalog(catalog) : data.catalog;
  let contextMax = null;
  for (const r of data.context) if (r.s === s && r.max > 0 && (contextMax === null || r.max > contextMax)) contextMax = r.max;
  let toolCalls = 0;
  let toolCallsInAgents = 0;
  for (const r of data.tools) {
    if (r.s !== s || r.kind === 'file') continue;
    toolCalls += r.calls;
    if (r.agent) toolCallsInAgents += r.calls;
  }
  const a = newAcc();
  for (const r of data.usage) if (r.s === s && r.kind === 'all') addUse(a, r, null);
  const main = session.mainModel;
  return {
    contextMax, window: windowOf(main, cat), baseline: session.baseline, toolCalls, toolCallsInAgents,
    tokens: a.input + a.write + a.read + a.out, cacheShare: cacheOf(a), model: main ? { id: main.id, name: modelName(main.id, data.weights) } : null,
  };
}
