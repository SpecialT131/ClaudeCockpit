// central-stats-hints-format.js – reine Regeln und Texte der Hinweise im Bereich „Statistik“ der Zentrale
// Zweck: alles an den Hinweisen, was ohne DOM geht: die Nachricht central-stats-hints des Hosts (HostMessages.CentralStatsHints) prüfen,
//        Umfang, Zeitraum, „gesehen“ und offene Handlungen anwenden, Gruppen und Reihenfolge bilden, Sätze, Kurzsätze und
//        Einzelheiten der Regeln aus Regel und Werten bauen, die Zustände (wird geprüft, gesperrt, unlesbar …) und die Tabelle „Was geprüft
//        wird“. central-stats-hints.js zeichnet daraus; CentralStatsHintsFormatTests prüfen die Regeln.
// Stand: 2026-12-08

import { folderKey, folderName } from './central-format.js';
import { statInt, STATS_TEXTS } from './central-stats-format.js';
import { talkPeriod } from './central-talks-format.js';
import { formatDate, formatDayMonth, formatTime } from './format.js';
import { centralStatsHintsTexts as T } from './texts/central-stats-hints.js';
import { centralStatsTexts } from './texts/central-stats.js';

const MAX_LIST = 5000;
const MAX_KEY = 4096;
const MAX_NAMES = 50;
const SHOWN_DEFAULT = 5;
const SHOWN_FOLDER = 10;
const SEEN_DEFAULT = 10;
const GROUPS_QUIET = 10;
const SEP = '\u001F';

/** Namen der Zahlen, die rules[].limits je Regel tragen muss (nur Namen, nie Werte). */
export const HINT_LIMITS = Object.freeze({
  H1: Object.freeze(['lines', 'chars']),
  H2: Object.freeze(['chars', 'preview']),
  H3: Object.freeze(['min', 'mid', 'max']),
  H4: Object.freeze(['min', 'mid', 'max']),
  H5: Object.freeze(['tokens']),
  H6: Object.freeze(['percent']),
  H7: Object.freeze(['lines']),
  H8: Object.freeze(['lines']),
  H9: Object.freeze(['tokens', 'kb']),
  H10: Object.freeze(['tokens', 'chars']),
  H15: Object.freeze(['tokens']),
});

const RULE_ORDER = Object.freeze(['H1', 'H2', 'H3', 'H4', 'H5', 'H6', 'H7', 'H8', 'H9', 'H10', 'H15']);
const own = (object, key) => Object.prototype.hasOwnProperty.call(object, key);
const isText = v => typeof v === 'string';
const isDay = v => typeof v === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(v);
const isCount = v => typeof v === 'number' && Number.isFinite(v) && v >= 0;
const list = v => (Array.isArray(v) ? v : []);

/** „2026-11-30“ → „30.11.2026“; sonst ''. */
const dayParts = day => ({ getFullYear: () => Number(day.slice(0, 4)), getMonth: () => Number(day.slice(5, 7)) - 1, getDate: () => Number(day.slice(8, 10)) });
export const shownDate = day => (isDay(day) ? formatDate(dayParts(day)) : '');
const lineText = n => T.units.lines({ n: statInt(n), one: n === 1 });
const charText = n => T.units.chars({ n: statInt(n), one: n === 1 });
const percentText = p => centralStatsTexts.percent.value({ n: statInt(p) });
const times = n => T.times({ n: statInt(n), one: n === 1 });
const sizeText = (n, unit) => (unit === 'lines' ? lineText(n) : charText(n));

/** 25 000 Zeichen → „25 KB“, sonst null (nie runden). */
function kbText(chars) {
  return Number.isFinite(chars) && chars > 0 && chars % 1000 === 0 ? T.units.kb({ n: statInt(chars / 1000) }) : null;
}

/** Letzter Teil eines Pfads (nach „\“ oder „/“) oder null. */
function baseName(path) {
  if (!isText(path)) return null;
  const cut = Math.max(path.lastIndexOf('\\'), path.lastIndexOf('/'));
  const name = path.slice(cut + 1);
  return name === '' ? null : name;
}

// ---------- Zeit ----------

function offsetOf(ms, tz) {
  const minutes = typeof tz === 'function' ? Number(tz(ms)) : new Date(ms).getTimezoneOffset();
  return Number.isFinite(minutes) ? minutes : 0;
}

/** Ortszeit als { day 'JJJJ-MM-TT', hh, mm } nach der Zeitzone-Funktion. */
function localParts(ms, tz) {
  const d = new Date(ms - offsetOf(ms, tz) * 60 * 1000);
  const two = n => String(n).padStart(2, '0');
  return { day: `${d.getUTCFullYear()}-${two(d.getUTCMonth() + 1)}-${two(d.getUTCDate())}`, hh: two(d.getUTCHours()), mm: two(d.getUTCMinutes()) };
}

const clockParts = at => ({ getHours: () => Number(at.hh), getMinutes: () => Number(at.mm) });

/** „geprüft um 21:40 Uhr“ (heute), „geprüft am 29.11. um 23:58 Uhr“ (früher); ohne Zeitpunkt null. */
function checkedText(checkedAt, now, tz) {
  if (!isCount(checkedAt) || checkedAt <= 0) return null;
  const at = localParts(checkedAt, tz);
  const today = Number.isFinite(now) ? localParts(now, tz).day : at.day;
  const time = formatTime(clockParts(at));
  return at.day === today ? T.checked.at({ time }) : T.checked.on({ day: formatDayMonth(dayParts(at.day)), time });
}

/** Summe der Tage im Zeitraum (Tagesregel wie periodTest der Statistik: ab dem ersten Tag; day null nur in „alle“). */
function periodCount(days, period, now, tz) {
  const { from } = talkPeriod(period, now, tz);
  let sum = 0;
  for (const [day, n] of days) if (from === null || (day !== null && day >= from)) sum += n;
  return sum;
}

// ---------- Regeln: Zugriff ----------

/** Regeln aus einem Stand, einer Map oder { rules, models } → { map, models }. */
function ruleSet(rules) {
  if (rules instanceof Map) return { map: rules, models: [] };
  if (rules && rules.rules instanceof Map) return { map: rules.rules, models: list(rules.models) };
  return { map: new Map(), models: [] };
}

/** Regel mit allen Zahlen, die der Text braucht, oder null (unbekannt → übergangen). */
function knownRule(set, id) {
  if (!own(HINT_LIMITS, id)) return null;
  const rule = set.map.get(id);
  if (!rule || !rule.limits) return null;
  for (const key of HINT_LIMITS[id]) if (!isCount(rule.limits[key])) return null;
  return rule;
}

const limitOf = (rule, key) => rule.limits[key];

/** Hook aus „Ereignis U+001F Hook“: Name, dahinter „ (Ereignis)“, wenn er nicht mit dem Ereignis beginnt. */
function hookText(subject) {
  if (!isText(subject)) return null;
  const cut = subject.indexOf(SEP);
  const event = cut >= 0 ? subject.slice(0, cut) : '';
  const hook = cut >= 0 ? subject.slice(cut + 1) : subject;
  if (hook === '') return null;
  return event === '' || hook.startsWith(event) ? hook : `${hook} (${event})`;
}

/** MCP-Werkzeug aus „Server/Werkzeug“ → { server | null, tool } oder null. */
function mcpParts(subject) {
  if (!isText(subject) || subject === '') return null;
  const cut = subject.indexOf('/');
  if (cut < 0) return { server: null, tool: subject };
  const server = subject.slice(0, cut);
  const tool = subject.slice(cut + 1);
  return tool === '' ? null : { server: server === '' ? null : server, tool };
}

const fileOf = item => (isText(item.name) && item.name !== '' ? item.name : baseName(item.subject));

/** nur aus models (nach Name), sonst null (nie auf die Zahl der Regel zurückfallen: ein anderes Modell hat eine andere). */
function longPrompt(item, set) {
  const hit = set.models.find(m => m && m.name === item.name && isCount(m.limit));
  return hit ? hit.limit : null;
}

// ---------- Texte je Regel ----------

/** Die festen Fenster nennt der Text der Doku selbst: 200 000 Token, mit dem Tausendertrenner der Sprache und der Region. */
const WINDOW_200K = () => statInt(200000);
const TR = T.rules;
const periodOf = c => STATS_TEXTS.periodIn(c.period);

/** Satz, Kurzsatz und Warum je Regel; c = { item, rule, set, count, period }. Rückgabe null = nicht sicher zu bilden. Wortlaut: texts/central-stats-hints.js. */
const RULE_TEXT = Object.freeze({
  H1: {
    sentence: c => {
      const n = c.item.n;
      const size = isCount(n) && (c.item.unit === 'lines' || c.item.unit === 'chars') ? sizeText(n, c.item.unit) : null;
      const chars = limitOf(c.rule, 'chars');
      return TR.H1.sentence({ size, lines: statInt(limitOf(c.rule, 'lines')), limit: kbText(chars) ?? charText(chars) });
    },
    short: () => TR.H1.short(),
    why: c => {
      const chars = limitOf(c.rule, 'chars');
      const kb = kbText(chars);
      return TR.H1.why({ lines: statInt(limitOf(c.rule, 'lines')), limit: kb ?? charText(chars), exact: kb ? charText(chars) : null });
    },
    todo: TR.H1.todo,
    label: TR.H1.label, key: 'file',
  },
  H2: {
    sentence: c => {
      const hook = hookText(c.item.subject);
      return hook === null || c.count === null ? null
        : TR.H2.sentence({ hook, period: periodOf(c), times: times(c.count), limit: charText(limitOf(c.rule, 'chars')) });
    },
    short: c => {
      const hook = hookText(c.item.subject);
      return hook === null ? null : TR.H2.short({ hook });
    },
    why: c => TR.H2.why({ limit: charText(limitOf(c.rule, 'chars')), preview: charText(limitOf(c.rule, 'preview')) }),
    todo: c => TR.H2.todo({ limit: charText(limitOf(c.rule, 'chars')) }),
    label: TR.H2.label,
    value: c => hookText(c.item.subject),
  },
  H3: {
    sentence: c => {
      const file = fileOf(c.item);
      return file === null || c.count === null ? null
        : TR.H3.sentence({ file, period: periodOf(c), times: times(c.count), min: statInt(limitOf(c.rule, 'min')), max: statInt(limitOf(c.rule, 'max')) });
    },
    short: c => {
      const file = fileOf(c.item);
      return file === null ? null : TR.H3.short({ file });
    },
    why: c => TR.H3.why({ min: statInt(limitOf(c.rule, 'min')), window: WINDOW_200K(), mid: statInt(limitOf(c.rule, 'mid')), max: statInt(limitOf(c.rule, 'max')) }),
    todo: TR.H3.todo,
    label: TR.H3.label, key: 'file',
  },
  H4: {
    sentence: c => {
      const file = fileOf(c.item);
      const g = isCount(c.item.g) ? c.item.g : (c.item.window === 'unknown' ? limitOf(c.rule, 'max') : null);
      if (file === null || !isCount(c.item.n) || g === null) return null;
      return TR.H4.sentence({ file, disk: c.disk === true, n: statInt(c.item.n), unknown: c.item.window === 'unknown', g: statInt(g) });
    },
    short: c => {
      const file = fileOf(c.item);
      return file === null ? null : TR.H4.short({ file });
    },
    why: c => {
      const g = statInt(isCount(c.item.g) ? c.item.g : limitOf(c.rule, 'max'));
      let frame = '';
      if (c.item.window === '200k') frame = TR.H4.frame.w200k({ g, window: WINDOW_200K() });
      else if (c.item.window === '1m') frame = TR.H4.frame.w1m({ g });
      else if (c.item.window === 'big' && isText(c.item.model) && c.item.model !== '') frame = TR.H4.frame.big({ g, model: c.item.model });
      else if (c.item.window === 'unknown') frame = TR.H4.frame.unknown();
      const version = isText(c.rule.checkedVersion) && c.rule.checkedVersion !== '' ? c.rule.checkedVersion : null;
      return TR.H4.why({ frame, version });
    },
    todo: TR.H4.todo,
    label: TR.H4.label, key: 'file',
  },
  H5: {
    sentence: c => (isCount(c.item.n)
      ? TR.H5.sentence({ n: statInt(c.item.n), m: isCount(c.item.m) ? statInt(c.item.m) : null, one: c.item.m === 1, limit: statInt(limitOf(c.rule, 'tokens')) })
      : null),
    short: () => TR.H5.short(),
    why: c => TR.H5.why({ limit: statInt(limitOf(c.rule, 'tokens')) }),
    todo: TR.H5.todo,
    label: TR.H5.label,
  },
  H6: {
    sentence: c => (isCount(c.item.n) && isCount(c.item.m) ? TR.H6.sentence({ n: statInt(c.item.n), m: statInt(c.item.m), one: c.item.n === 1 }) : null),
    short: () => TR.H6.short(),
    why: c => TR.H6.why({ percent: percentText(limitOf(c.rule, 'percent')) }),
    todo: TR.H6.todo,
    label: TR.H6.label,
  },
  H7: {
    sentence: c => {
      const file = fileOf(c.item);
      return file === null || !isCount(c.item.n) ? null
        : TR.H7.sentence({ file, disk: c.disk === true, size: lineText(c.item.n), limit: statInt(limitOf(c.rule, 'lines')) });
    },
    short: c => {
      const file = fileOf(c.item);
      return file === null ? null : TR.H7.short({ file, limit: statInt(limitOf(c.rule, 'lines')) });
    },
    why: c => TR.H7.why({ limit: statInt(limitOf(c.rule, 'lines')) }),
    todo: TR.H7.todo,
    label: TR.H7.label, key: 'file',
  },
  H8: {
    sentence: c => (isCount(c.item.n)
      ? TR.H8.sentence({ skill: isText(c.item.name) && c.item.name !== '' ? c.item.name : null, size: lineText(c.item.n), limit: statInt(limitOf(c.rule, 'lines')) })
      : null),
    short: c => TR.H8.short({ skill: isText(c.item.name) && c.item.name !== '' ? c.item.name : null, limit: statInt(limitOf(c.rule, 'lines')) }),
    why: c => TR.H8.why({ limit: statInt(limitOf(c.rule, 'lines')) }),
    todo: TR.H8.todo,
    label: TR.H8.label, key: 'file',
  },
  H9: {
    sentence: c => {
      const file = fileOf(c.item);
      if (file === null || c.count === null) return null;
      let detail = '';
      if (isCount(c.item.n) && isCount(c.item.g)) {
        if (c.item.unit === 'token') detail = TR.H9.detail.token({ n: statInt(c.item.n), g: statInt(c.item.g) });
        else if (c.item.unit === 'kb') detail = TR.H9.detail.kb({ n: statInt(c.item.n), g: statInt(c.item.g) });
      }
      return TR.H9.sentence({ file, period: periodOf(c), times: times(c.count), detail });
    },
    short: c => {
      const file = fileOf(c.item);
      return file === null ? null : TR.H9.short({ file });
    },
    why: c => TR.H9.why({ tokens: statInt(limitOf(c.rule, 'tokens')), kb: statInt(limitOf(c.rule, 'kb')) }),
    todo: TR.H9.todo,
    label: TR.H9.label, key: 'file',
  },
  H10: {
    sentence: c => {
      const parts = mcpParts(c.item.subject);
      return parts === null || c.count === null ? null
        : TR.H10.sentence({ tool: parts.tool, server: parts.server, period: periodOf(c), times: times(c.count) });
    },
    short: c => {
      const parts = mcpParts(c.item.subject);
      return parts === null ? null : TR.H10.short({ tool: parts.tool, server: parts.server });
    },
    why: c => TR.H10.why({ tokens: statInt(limitOf(c.rule, 'tokens')), chars: charText(limitOf(c.rule, 'chars')) }),
    todo: TR.H10.todo,
    label: TR.H10.label,
    value: c => mcpParts(c.item.subject)?.tool ?? null,
  },
  H15: {
    sentence: c => {
      const model = isText(c.item.name) && c.item.name !== '' ? c.item.name : null;
      const limit = longPrompt(c.item, c.set);
      return model === null || c.count === null || limit === null ? null
        : TR.H15.sentence({ n: statInt(c.count), one: c.count === 1, model, period: periodOf(c), limit: statInt(limit) });
    },
    short: c => {
      const model = isText(c.item.name) && c.item.name !== '' ? c.item.name : null;
      const limit = longPrompt(c.item, c.set);
      return model === null || limit === null ? null : TR.H15.short({ model, limit: statInt(limit) });
    },
    why: c => {
      const limit = longPrompt(c.item, c.set);
      if (limit === null) return null;
      const model = isText(c.item.name) && c.item.name !== '' ? c.item.name : TR.H15.anyModel;
      return TR.H15.why({ model, limit: statInt(limit) });
    },
    todo: TR.H15.todo,
    label: TR.H15.label,
    value: c => (isText(c.item.name) && c.item.name !== '' ? c.item.name : null),
  },
});

/** Adresse für den Anzeigetext ohne „https://“ und der Link (nur https). */
function sourceOf(rule) {
  if (!isText(rule.source) || rule.source === '') return null;
  const text = rule.source.replace(/^https:\/\//, '');
  return { text, url: rule.source.startsWith('https://') ? rule.source : null };
}

/** „Regel geprüft mit Claude Code ‹Version› am ‹Datum›.“ oder Teile davon; ohne beide null. */
function checkedNote(rule) {
  const version = isText(rule.checkedVersion) && rule.checkedVersion !== '' ? rule.checkedVersion : null;
  const date = shownDate(rule.checkedOn);
  if (version && date) return T.hints.ruleChecked.both({ version, date });
  if (version) return T.hints.ruleChecked.version({ version });
  if (date) return T.hints.ruleChecked.date({ date });
  return null;
}

/** Summe der Tage ohne Zeitraum (Meldung aus der Nachricht) oder der gesetzte count. */
function countOf(item) {
  if (isCount(item.count)) return item.count;
  if (!Array.isArray(item.days)) return null;
  let sum = 0;
  for (const [, n] of item.days) sum += n;
  return sum;
}

/** Eine Zeile der Ansicht (trägt raw, die Meldung der Nachricht) gilt wie ihre Meldung mit der Zahl der Zeile; sonst unverändert. */
function plain(item) {
  return item && typeof item === 'object' && item.raw && typeof item.raw === 'object' ? { ...item.raw, count: item.count } : item;
}

function contextOf(item, rules, period, disk = false) {
  const set = ruleSet(rules);
  const rule = knownRule(set, item?.rule);
  if (!rule || !own(RULE_TEXT, item.rule)) return null;
  return { item, rule, set, count: countOf(item), period, disk };
}

function sentenceOf(item, rules, period, disk) {
  if (!item || typeof item !== 'object') return null;
  const c = contextOf(item, rules, period, disk);
  return c ? RULE_TEXT[item.rule].sentence(c) : null;
}

/** Satz einer Meldung (ohne Schlusspunkt) oder null (Regel unbekannt, Wert nicht sicher). */
export function hintSentence(item, rules, period) {
  return sentenceOf(plain(item), rules, period, false);
}

/** Kurzsatz (gesehene Liste, Name der Knöpfe) oder null. */
export function hintShort(item, rules) {
  const m = plain(item);
  if (!m || typeof m !== 'object') return null;
  const c = contextOf(m, rules, 'all');
  return c ? RULE_TEXT[m.rule].short(c) : null;
}

/** Einzelheiten der aufgeklappten Meldung oder null bei unbekannter Regel. */
export function hintFacts(row, entry, rules) {
  const item = plain(row);
  if (!item || typeof item !== 'object') return null;
  const c = contextOf(item, rules, 'all');
  if (!c) return null;
  const text = RULE_TEXT[item.rule];
  let also = null;
  if (item.also && typeof item.also === 'object' && isText(item.also.rule)) {
    const lower = { ...item, rule: item.also.rule, n: item.also.n, unit: null, also: null, count: null, days: null };
    also = sentenceOf(lower, rules, 'all', item.also.disk === true);
  }
  const rose = entry && typeof entry === 'object' && entry.level === 'info' && item.level === 'warn' && shownDate(entry.at) !== '';
  const label = text.label;
  const key = text.key ?? null;
  let value = null;
  if (label !== null) value = text.value ? text.value(c) : (isText(item.subject) && item.subject !== '' ? item.subject : null);
  return {
    label: value === null ? null : label,
    value,
    isPath: key === 'file' && value !== null,
    also,
    seen: rose ? T.hints.seenRose({ date: shownDate(entry.at) }) : null,
    why: text.why(c),
    todo: typeof text.todo === 'function' ? text.todo(c) : text.todo,
    source: sourceOf(c.rule),
    checked: checkedNote(c.rule),
    names: list(item.names).filter(isText),
    more: isCount(item.more) ? item.more : 0,
    note: noteOf(item),
  };
}

/** Zusatz bei einer Datei, die seither geändert wurde: „Seither geändert – auf der Platte mindestens ‹n› Zeilen“. */
function noteOf(item) {
  if (item.disk !== true || !isCount(item.n)) return null;
  const unit = item.rule === 'H4' || item.unit === 'chars' ? 'chars' : (item.rule === 'H7' || item.unit === 'lines' ? 'lines' : null);
  return unit === null ? null : T.hints.diskNote({ n: statInt(item.n), one: item.n === 1, kind: unit });
}

// ---------- Texte ----------

/** Wortlaut der Hinweise aus texts/central-stats-hints.js; Zahlen mit statInt, Zeiträume aus STATS_TEXTS, Einzahl als one. */
const H = T.hints;
const bar = (kind, icon, text) => Object.freeze({ kind, icon, title: text.title, text: text.text });
export const HINT_TEXTS = Object.freeze({
  title: H.title,
  levelText: H.levelText,
  sub: period => H.sub({ period: STATS_TEXTS.periodIn(period) }),
  counts: (warnings, infos) => [
    warnings > 0 ? H.warnings({ n: statInt(warnings), one: warnings === 1 }) : null,
    infos > 0 ? H.infos({ n: statInt(infos), one: infos === 1 }) : null,
  ].filter(Boolean).join(', '),
  checking: H.checking,
  checked: checkedText,
  provisional: H.provisional,
  provisionalTitle: H.provisionalTitle,
  groupAll: H.groupAll,
  groupAllSum: summary => H.groupAllSum({ summary }),
  // Zustände (4)
  cardChecking: H.cardChecking,
  cardWaiting: H.cardWaiting,
  cardFailed: H.cardFailed,
  emptyFirst: H.emptyFirst,
  empty: H.empty,
  emptySeen: n => H.emptySeen({ n: statInt(n), one: n === 1 }),
  bars: Object.freeze({
    newer: bar('info', 'lock', H.bars.newer),
    unreadable: bar('warn', 'warn', H.bars.unreadable),
    saveFailed: bar('warn', 'warn', H.bars.saveFailed),
  }),
  // Gruppen, Listen, Tabelle (3, 6)
  seenTitle: H.seenTitle,
  rulesTitle: H.rulesTitle,
  seenOn: date => T.seenOn({ date }),
  appliesNow: H.appliesNow,
  appliesNot: H.appliesNot,
  appliesChecking: H.appliesChecking,
  appliesNotPeriod: period => H.appliesNotPeriod({ period: STATS_TEXTS.periodIn(period) }),
  gone: H.gone,
  when: Object.freeze({ period: date => H.when.period({ date }), state: date => H.when.state({ date }), disk: H.when.disk }),
  others: n => H.others({ n: statInt(n), one: n === 1 }),
  buttons: Object.freeze({
    seen: H.buttons.seen, seenAll: H.buttons.seenAll, restore: H.buttons.restore, restoreAll: H.buttons.restoreAll, copyPath: H.buttons.copyPath,
    copied: H.buttons.copied, showAll: n => H.buttons.showAll({ n: statInt(n) }), showLess: H.buttons.showLess,
    moreProjects: k => H.buttons.moreProjects({ n: statInt(k), one: k === 1 }), showOthers: H.buttons.showOthers,
  }),
  tips: H.tips,
  aria: Object.freeze({ seen: short => H.aria.seen({ short }), restore: short => H.aria.restore({ short }) }),
  announce: Object.freeze({
    seen: H.announce.seen, seenLast: H.announce.seenLast, seenMany: n => H.announce.seenMany({ n: statInt(n) }),
    restored: H.announce.restored, restoredLater: H.announce.restoredLater,
    restoredMany: n => H.announce.restoredMany({ n: statInt(n) }), copied: H.announce.copied,
  }),
  labels: H.labels,
  /** Namen einer Meldung: „a, b und 3 weitere“. */
  names: (names, more) => `${names.join(', ')}${more > 0 ? H.namesMore({ n: statInt(more) }) : ''}`,
  table: H.table,
  ruleScope: H.ruleScope,
  rulesFoot: (version, date) => `${version && date ? `${H.rulesChecked({ version, date })} ` : ''}${H.rulesFoot}`,
});

// ---------- Zeilen von „Was geprüft wird“ ----------

const WHAT = T.what;

/** Gilt-für je Regel: Zeitraum, Platte oder jüngste Sitzung (nach scope der Regel aus der Nachricht). */
function appliesText(rule) {
  if (rule.scope === 'period') return HINT_TEXTS.ruleScope.period;
  if (rule.scope === 'disk') return HINT_TEXTS.ruleScope.disk;
  return HINT_TEXTS.ruleScope.session;
}

/** Grenze oder Empfehlung je Regel aus rules[].limits und models. */
function limitText(id, rule, set) {
  const L = k => statInt(limitOf(rule, k));
  const tokens = k => T.units.tokens({ n: L(k), one: limitOf(rule, k) === 1 });
  const LT = T.limits;
  switch (id) {
    case 'H1': return LT.H1({ lines: L('lines'), limit: kbText(limitOf(rule, 'chars')) ?? charText(limitOf(rule, 'chars')) });
    case 'H2': return charText(limitOf(rule, 'chars'));
    case 'H3':
    case 'H4': return LT.window({ min: L('min'), max: L('max') });
    case 'H5': return tokens('tokens');
    case 'H6': return LT.H6({ percent: percentText(limitOf(rule, 'percent')) });
    case 'H7':
    case 'H8': return LT.recommend({ lines: L('lines') });
    case 'H9': return LT.H9({ tokens: L('tokens'), kb: L('kb') });
    case 'H10': return LT.H10({ tokens: L('tokens'), chars: charText(limitOf(rule, 'chars')) });
    default: {
      const models = set.models.filter(m => isText(m.name) && isCount(m.limit));
      return models.length > 0 ? models.map(m => LT.model({ name: m.name, limit: statInt(m.limit) })).join('; ') : LT.prompt({ tokens: L('tokens') });
    }
  }
}

function rulesTable(state) {
  const set = { map: state.rules, models: state.models };
  const rows = [];
  for (const id of RULE_ORDER) {
    const rule = knownRule(set, id);
    if (!rule) continue;
    rows.push({ id, level: rule.level, levelText: HINT_TEXTS.levelText[rule.level], icon: rule.level, what: WHAT[id], limit: limitText(id, rule, set),
      applies: appliesText(rule), source: sourceOf(rule) });
  }
  const used = rows.map(r => state.rules.get(r.id));
  const versions = new Set(used.map(r => r.checkedVersion ?? ''));
  const dates = new Set(used.map(r => r.checkedOn ?? ''));
  const same = used.length > 0 && versions.size === 1 && dates.size === 1;
  const version = same && [...versions][0] !== '' ? [...versions][0] : null;
  const date = same ? shownDate([...dates][0]) : '';
  return { rows, foot: HINT_TEXTS.rulesFoot(version, date === '' ? null : date) };
}

// ---------- Nachricht prüfen ----------

const LISTS = Object.freeze(['ok', 'newer', 'unreadable', 'saveFailed']);
const UNITS = Object.freeze(['token', 'kb', 'lines', 'chars']);
const WINDOWS = Object.freeze(['1m', 'big', '200k', 'unknown']);
const SCOPES = Object.freeze(['state', 'period', 'disk']);
const levelOf = v => (v === 'warn' || v === 'info' ? v : null);
const textOrNull = v => (isText(v) && v !== '' ? v : null);
const countOrNull = v => (isCount(v) ? v : null);

function normalizeRule(raw) {
  if (!raw || typeof raw !== 'object' || !isText(raw.id) || raw.id === '') return null;
  const level = levelOf(raw.level);
  if (level === null || !SCOPES.includes(raw.scope)) return null;
  const limits = {};
  if (raw.limits && typeof raw.limits === 'object') for (const [k, v] of Object.entries(raw.limits)) if (isCount(v)) limits[k] = v;
  return { id: raw.id, level, scope: raw.scope, source: textOrNull(raw.source), checkedOn: isDay(raw.checkedOn) ? raw.checkedOn : null,
    checkedVersion: textOrNull(raw.checkedVersion), limits };
}

function normalizeDays(raw) {
  if (!Array.isArray(raw)) return null;
  const days = [];
  for (const entry of raw.slice(0, MAX_LIST)) {
    if (!Array.isArray(entry) || entry.length < 2 || !(entry[0] === null || isDay(entry[0])) || !isCount(entry[1])) continue;
    days.push([entry[0], Math.round(entry[1])]);
  }
  return days;
}

function normalizeItem(raw) {
  if (!raw || typeof raw !== 'object' || !isText(raw.key) || raw.key === '' || raw.key.length > MAX_KEY || !isText(raw.rule) || raw.rule === '') return null;
  const level = levelOf(raw.level);
  if (level === null || !Number.isInteger(raw.p) || raw.p < -1) return null;
  const also = raw.also && typeof raw.also === 'object' && isText(raw.also.rule) && isCount(raw.also.n)
    ? { rule: raw.also.rule, n: raw.also.n, disk: raw.also.disk === true } : null;
  return { key: raw.key, p: raw.p, rule: raw.rule, level, subject: isText(raw.subject) ? raw.subject : '', name: textOrNull(raw.name),
    folder: textOrNull(raw.folder), at: isDay(raw.at) ? raw.at : null, days: normalizeDays(raw.days), n: countOrNull(raw.n), m: countOrNull(raw.m),
    g: countOrNull(raw.g), unit: UNITS.includes(raw.unit) ? raw.unit : null, window: WINDOWS.includes(raw.window) ? raw.window : null,
    model: textOrNull(raw.model), disk: raw.disk === true, names: list(raw.names).filter(isText).slice(0, MAX_NAMES),
    more: isCount(raw.more) ? Math.round(raw.more) : 0, also };
}

function normalizeSeen(raw) {
  if (!raw || typeof raw !== 'object' || !isText(raw.key) || raw.key === '' || raw.key.length > MAX_KEY || !isText(raw.rule) || raw.rule === '') return null;
  const level = levelOf(raw.level);
  if (level === null || !Number.isInteger(raw.p) || raw.p < -1) return null;
  return { key: raw.key, p: raw.p, dir: isText(raw.dir) ? raw.dir : '', cwd: textOrNull(raw.cwd), rule: raw.rule, level, subject: isText(raw.subject) ? raw.subject : '',
    name: textOrNull(raw.name), at: isDay(raw.at) ? raw.at : null, gone: raw.gone === true };
}

/** Eine Liste prüfen: höchstens MAX_LIST Einträge, Schlüssel doppelt → der erste. */
function normalizeList(raw, normalize) {
  const out = [];
  const keys = new Set();
  for (const entry of list(raw)) {
    const item = normalize(entry);
    if (item === null || keys.has(item.key)) continue;
    keys.add(item.key);
    out.push(item);
    if (out.length >= MAX_LIST) break;
  }
  return out;
}

/** Nachricht central-stats-hints prüfen; wirft nie. */
export function normalizeHints(message) {
  const m = message && typeof message === 'object' ? message : {};
  const rules = new Map();
  for (const raw of list(m.rules).slice(0, 100)) {
    const rule = normalizeRule(raw);
    if (rule !== null && !rules.has(rule.id)) rules.set(rule.id, rule);
  }
  const projects = [];
  for (const p of list(m.projects).slice(0, MAX_LIST)) {
    projects.push(p && typeof p === 'object' && isText(p.dir) ? { dir: p.dir, cwd: textOrNull(p.cwd) } : null);
  }
  return {
    checkedAt: isCount(m.checkedAt) && m.checkedAt > 0 ? m.checkedAt : null,
    failed: m.failed === true,
    list: LISTS.includes(m.list) ? m.list : 'ok',
    ack: isCount(m.ack) ? Math.floor(m.ack) : 0,
    recentFrom: isDay(m.recentFrom) ? m.recentFrom : null,
    rules,
    models: list(m.models).filter(x => x && typeof x === 'object' && textOrNull(x.name) !== null && isCount(x.limit) && x.limit > 0)
      .slice(0, 100).map(x => ({ name: x.name, limit: x.limit })),
    projects,
    items: normalizeList(m.items, normalizeItem),
    seen: normalizeList(m.seen, normalizeSeen),
    firstPass: m.firstPass === true,
  };
}

// ---------- Ansicht ----------

const lower = text => String(text).toLowerCase();
const byText = (a, b) => (lower(a) < lower(b) ? -1 : lower(a) > lower(b) ? 1 : (a < b ? -1 : a > b ? 1 : 0));

/** Namen der Projekte des Bands nach Schlüssel des Ordners (wie bandMap der Statistik). */
function bandNames(projects, folderOf) {
  const map = new Map();
  for (const p of list(projects)) {
    if (!p || typeof p !== 'object' || p.unknown === true || !isText(p.name) || p.name === '') continue;
    const fk = folderOf(p.cwd) ?? (isText(p.key) && p.key.startsWith('p:') ? folderOf(p.key.slice(2)) : null);
    if (fk !== null && !map.has(fk)) map.set(fk, p.name);
  }
  return map;
}

/** Offene Handlungen auf die gesehene Liste anwenden (Reihenfolge nach n); bestätigte (n ≤ ack) fallen weg. */
function seenMapOf(state, pending, items, today) {
  const map = new Map();
  for (const e of state.seen) map.set(e.key, e);
  const open = list(pending).filter(a => a && typeof a === 'object' && Number.isFinite(a.n) && a.n > state.ack && (a.action === 'seen' || a.action === 'restore'))
    .sort((a, b) => a.n - b.n);
  for (const action of open) {
    for (const it of list(action.items)) {
      if (!it || !isText(it.key)) continue;
      if (action.action === 'restore') { map.delete(it.key); continue; }
      const level = levelOf(it.level);
      const item = items.get(it.key);
      if (level === null || !item) continue;
      const old = map.get(it.key);
      map.set(it.key, { key: it.key, p: item.raw.p, dir: item.dir, cwd: item.cwd, rule: item.rule, level: old && old.level === 'warn' ? 'warn' : level,
        subject: item.subject, name: item.raw.name, at: today, gone: false });
    }
  }
  return map;
}

const RANK = Object.freeze({ info: 0, warn: 1 });

/** Hinweise für das Zeichnen (Vertrag im Kopf). */
export function hintsView(state, scope, ctx = {}) {
  const s = state && state.rules instanceof Map ? state : normalizeHints(state);
  const c = ctx && typeof ctx === 'object' ? ctx : {};
  const period = c.period;
  const { now, tz } = c;
  const kind = scope && typeof scope === 'object' ? scope.kind : null;
  const visible = kind === 'all' || kind === 'folder' || kind === 'side';
  const folderOf = typeof c.folderOf === 'function' ? c.folderOf : folderKey;
  const set = { map: s.rules, models: s.models };
  const view = {
    visible, status: 'ok', checkedAt: s.checkedAt, checked: checkedText(s.checkedAt, now, tz), provisional: false, summary: '',
    sub: HINT_TEXTS.sub(period), warnings: 0, infos: 0, groups: [], restGroups: 0, others: 0, seen: [], seenShown: 0, seenMore: 0,
    rules: rulesTable(s), bar: s.list === 'ok' ? null : s.list, locked: s.list === 'newer', empty: null,
  };
  if (s.checkedAt === null) {
    if (s.failed) { view.status = 'failed'; view.empty = { text: HINT_TEXTS.cardFailed }; }
    else if (c.active === false) { view.status = 'waiting'; view.empty = { text: HINT_TEXTS.cardWaiting }; }
    else { view.status = 'checking'; view.empty = { text: HINT_TEXTS.cardChecking }; }
    view.summary = view.status === 'checking' ? HINT_TEXTS.checking : '';
    return view;
  }
  view.provisional = s.firstPass;
  if (!visible) return view;

  const names = bandNames(c.projects, folderOf);
  const nameOf = (fk, cwd, dir) => names.get(fk) || (cwd ? folderName(cwd) : '') || dir;
  const folders = new Set(list(scope.folders));
  const today = Number.isFinite(now) ? localParts(now, tz).day : null;
  const openKeys = c.open instanceof Set ? c.open : new Set(list(c.open));

  // 1. Meldungen im Zeitraum, mit bekannter Regel und sicherem Satz
  const present = new Map();
  const bounded = period === 'today' || period === '7d' || period === '30d';
  const projectOf = p => {
    if (p === -1) return { fk: null, all: true, dir: '', cwd: null };
    const pr = s.projects[p];
    return pr ? { fk: folderOf(pr.cwd) ?? `dir:${lower(pr.dir)}`, all: false, dir: pr.dir, cwd: pr.cwd } : null;
  };
  for (const raw of s.items) {
    const rule = knownRule(set, raw.rule);
    const project = projectOf(raw.p);
    if (!rule || !project || !own(RULE_TEXT, raw.rule)) continue;
    let count = null;
    if (rule.scope === 'period') {
      if (raw.days === null) continue;
      if (bounded && !Number.isFinite(now)) continue;   // ohne „jetzt“ ist ein begrenzter Zeitraum nicht zu bilden: nie raten
      count = periodCount(raw.days, period, now, tz);
      if (count <= 0) continue;
    }
    const item = { ...raw, count };
    const sentence = hintSentence(item, s, period);
    const short = hintShort(item, s);
    if (sentence === null || short === null) continue;
    present.set(raw.key, { raw, key: raw.key, rule: raw.rule, level: raw.level, subject: raw.subject, count, sentence, short, project, dir: project.dir, cwd: project.cwd,
      scope: rule.scope });
  }

  // 2. gesehen mit offenen Handlungen
  const seenMap = seenMapOf(s, c.pending, present, today);
  const shownItems = [];
  for (const it of present.values()) {
    const entry = seenMap.get(it.key);
    if (entry && RANK[it.level] <= RANK[entry.level]) continue;
    shownItems.push({ it, rose: entry && entry.level === 'info' && it.level === 'warn' ? entry : null });
  }

  // 3. Umfang und Gruppen
  const groups = new Map();
  const groupOf = project => {
    const key = project.all ? 'all' : project.fk;
    if (!groups.has(key)) {
      const name = project.all ? HINT_TEXTS.groupAll : nameOf(project.fk, project.cwd, project.dir);
      groups.set(key, { key, name, folder: project.cwd, all: project.all, warnings: 0, infos: 0, summary: '', items: [], shown: 0, more: 0 });
    }
    return groups.get(key);
  };
  let others = 0;
  for (const { it, rose } of shownItems) {
    if (kind !== 'all' && it.project.all) { others += 1; continue; }
    if (kind !== 'all' && !folders.has(it.project.fk)) continue;
    const warn = it.level === 'warn';
    const sentence = it.sentence;
    const g = groupOf(it.project);
    const rule = s.rules.get(it.rule);
    const when = rule.scope === 'disk' ? HINT_TEXTS.when.disk : shownDate(it.raw.at) === '' ? ''
      : (rule.scope === 'period' ? HINT_TEXTS.when.period(shownDate(it.raw.at)) : HINT_TEXTS.when.state(shownDate(it.raw.at)));
    g.items.push({ key: it.key, rule: it.rule, level: it.level, warn, levelText: HINT_TEXTS.levelText[it.level], icon: it.level, sentence, short: it.short,
      note: noteOf(it.raw), when, folder: it.raw.folder, subject: it.subject, name: it.raw.name, count: it.count, open: openKeys.has(it.key), rose,
      also: it.raw.also, raw: it.raw, group: g.key });
    if (warn) g.warnings += 1; else g.infos += 1;
  }
  view.others = others;
  const limit = kind === 'folder' ? SHOWN_FOLDER : SHOWN_DEFAULT;
  const wanted = c.shown instanceof Map ? c.shown : new Map();
  for (const g of groups.values()) {
    // Warnungen zuerst, dann neu zuerst (späteres Datum vor früherem), dann nach Gegenstand
    g.items.sort((a, b) => (a.warn === b.warn ? 0 : a.warn ? -1 : 1) || ((a.raw.at ?? '') < (b.raw.at ?? '') ? 1 : (a.raw.at ?? '') > (b.raw.at ?? '') ? -1 : 0)
      || byText(a.subject, b.subject));
    const want = Math.max(limit, isCount(wanted.get(g.key)) ? wanted.get(g.key) : 0);
    g.shown = Math.min(g.items.length, Math.max(g.warnings, want));
    g.more = g.items.length - g.shown;
    g.summary = g.all ? HINT_TEXTS.groupAllSum(HINT_TEXTS.counts(g.warnings, g.infos)) : HINT_TEXTS.counts(g.warnings, g.infos);
    view.warnings += g.warnings;
    view.infos += g.infos;
  }
  const ordered = [...groups.values()].filter(g => g.items.length > 0);
  const head = ordered.filter(g => g.all);
  const rest = ordered.filter(g => !g.all).sort((a, b) => (a.warnings > 0 ? 0 : 1) - (b.warnings > 0 ? 0 : 1) || byText(a.name, b.name));
  let quiet = 0;
  const kept = [];
  for (const g of rest) {
    if (kind === 'all' && c.allGroups !== true && g.warnings === 0) { quiet += 1; if (quiet > GROUPS_QUIET) { view.restGroups += 1; continue; } }
    kept.push(g);
  }
  view.groups = [...head, ...kept];
  view.summary = HINT_TEXTS.counts(view.warnings, view.infos);

  // 4. gesehene Liste
  const seenRows = [];
  for (const e of seenMap.values()) {
    const cur = present.get(e.key);
    if (cur && RANK[cur.level] > RANK[e.level]) continue;   // Aufstieg: steht oben als Meldung
    const all = e.dir === '';
    const fk = all ? null : (folderOf(e.cwd) ?? `dir:${lower(e.dir)}`);
    if (kind !== 'all' && (all || !folders.has(fk))) continue;
    let short = hintShort({ ...e, count: null, days: null, n: null, g: null, unit: null, window: null }, s);
    if (short === null) {
      // Zahl oder Modell fehlt: bekannte Regel bleibt (wieder zeigen), Text der Tabelle „Was geprüft wird“; unbekannte Regel fällt weg
      if (!own(HINT_LIMITS, e.rule)) continue;
      short = e.name ? `${WHAT[e.rule]} – ${e.name}` : WHAT[e.rule];
    }
    const settled = s.firstPass === false;
    const gone = settled && e.gone === true;
    const rule = s.rules.get(e.rule);
    let applies = cur ? true : (settled ? false : null);
    if (gone) applies = false;
    const name = all ? HINT_TEXTS.groupAll : nameOf(fk, e.cwd, e.dir);
    seenRows.push({ key: e.key, p: e.p, dir: e.dir, cwd: e.cwd, rule: e.rule, level: e.level, subject: e.subject, name: e.name, at: e.at, gone, applies,
      appliesNote: applies === false && !gone && rule && rule.scope === 'period' ? HINT_TEXTS.appliesNotPeriod(period) : null, short,
      project: { key: all ? 'all' : fk, name, folder: e.cwd, all } });
  }
  seenRows.sort((a, b) => (a.gone === b.gone ? 0 : a.gone ? 1 : -1) || (a.project.all === b.project.all ? 0 : a.project.all ? -1 : 1)
    || byText(a.project.name, b.project.name) || ((a.at ?? '') < (b.at ?? '') ? 1 : (a.at ?? '') > (b.at ?? '') ? -1 : 0) || byText(a.key, b.key));
  view.seen = seenRows;
  view.seenShown = Math.min(seenRows.length, Math.max(SEEN_DEFAULT, isCount(c.seenShown) ? c.seenShown : 0));
  view.seenMore = seenRows.length - view.seenShown;

  // 5. leerer Zustand
  if (view.warnings + view.infos === 0) {
    const holding = seenRows.filter(r => r.applies === true).length;
    view.empty = { text: s.firstPass ? HINT_TEXTS.emptyFirst : holding > 0 ? HINT_TEXTS.emptySeen(holding) : HINT_TEXTS.empty };
  }
  return view;
}
