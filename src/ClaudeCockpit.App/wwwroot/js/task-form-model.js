// task-form-model.js – reine Regeln des Formulars im Fenster „Aufgaben“
// Zweck: alles, was das Formular („+ Neue Aufgabe“, „Ändern“, Vorschlag aus task-prefill) und „Erlauben und erneut starten“
//        ohne DOM und ohne Uhr rechnen: Entwurf (Formfelder als Text) aus dem Nichts oder aus einer Aufgabe aus tasks-state,
//        der Takt aus den Formfeldern in der Form von tasks.json, die lokale Prüfung (nur Pflichtfelder und Formate; die volle
//        Prüfung macht der Host mit AutoTask.Validate), die Aufgabe für task-save, die Regeln aus Ablehnungen, Vorschläge aus
//        den anderen Aufgaben, der geerbte Freigabemodus je Ordner und die Vorschau in Worten. task-form.js baut daraus Knoten.
// Stand: 2026-12-13

import { formatWhen } from './tasks-format.js';
import { formatDecimal, formatTime } from './format.js';

export const SCHEDULE_KINDS = Object.freeze([
  { value: 'everyHours', label: 'alle n Stunden' },
  { value: 'daily', label: 'täglich' },
  { value: 'everyDays', label: 'alle n Tage' },
  { value: 'weekdays', label: 'an Wochentagen' },
  { value: 'everyWeeks', label: 'alle n Wochen' },
  { value: 'monthly', label: 'monatlich' },
  { value: 'once', label: 'einmalig' },
  { value: 'cron', label: 'eigener Cron-Ausdruck' },
  { value: 'manual', label: 'nur von Hand' },
]);

/** Freigabemodi; nie bypassPermissions. */
export const APPROVAL_CHOICES = Object.freeze([
  { value: 'inherit', label: 'Wie deine Sitzungen', hint: 'Kein eigener Modus: es gilt der Standard aus deinen Einstellungen.' },
  { value: 'default', label: 'Nur erlaubte Werkzeuge',
    hint: 'Läufe fragen nie nach: Werkzeuge, die eine Freigabe bräuchten und nicht erlaubt sind, werden abgelehnt (--permission-mode default).' },
  { value: 'acceptEdits', label: 'Dateien ändern erlaubt', hint: 'Dazu darf Claude Dateien im Ordner ohne Nachfrage ändern (acceptEdits).' },
  { value: 'auto', label: 'Auto', hint: 'Claudes Prüfer entscheidet je Werkzeug (auto).' },
]);

/** Wochentage, Montag zuerst; value wie in tasks.json (0 = Sonntag). */
export const WEEKDAY_CHOICES = Object.freeze([
  { value: 1, short: 'Mo', label: 'Montag' },
  { value: 2, short: 'Di', label: 'Dienstag' },
  { value: 3, short: 'Mi', label: 'Mittwoch' },
  { value: 4, short: 'Do', label: 'Donnerstag' },
  { value: 5, short: 'Fr', label: 'Freitag' },
  { value: 6, short: 'Sa', label: 'Samstag' },
  { value: 0, short: 'So', label: 'Sonntag' },
]);

/** Höchstdauer eines Laufs ohne Angabe (Minuten; AutoTask.DefaultMaxMinutes). */
export const DEFAULT_MAX_MINUTES = 30;

const KINDS = new Set(SCHEDULE_KINDS.map(k => k.value));
const APPROVALS = new Set(APPROVAL_CHOICES.map(a => a.value));

const KIND_FIELDS = {
  everyHours: ['interval', 'startTime', 'startDate'],
  daily: ['times'],
  everyDays: ['interval', 'times', 'startDate'],
  weekdays: ['days', 'times'],
  everyWeeks: ['interval', 'days', 'times', 'startDate'],
  monthly: ['dayOfMonth', 'times'],
  once: ['onceDate', 'onceTime'],
  cron: ['cron'],
  manual: [],
};

const INTERVALS = {
  everyHours: { min: 1, max: 24, fallback: '4', label: 'Abstand in Stunden (1–24)', error: 'Bei „alle n Stunden“ muss n zwischen 1 und 24 liegen.' },
  everyDays: { min: 2, max: 365, fallback: '2', label: 'Abstand in Tagen (2–365)', error: 'Bei „alle n Tage“ muss n zwischen 2 und 365 liegen.' },
  everyWeeks: { min: 1, max: 52, fallback: '1', label: 'Abstand in Wochen (1–52)', error: 'Bei „alle n Wochen“ muss n zwischen 1 und 52 liegen.' },
};

const NAME_MAX = 80;
const PROMPT_MAX = 8000;
const RULE_MAX = 500;
const RULES_MAX = 100;
const TIMES_MAX = 24;
const MIN_MINUTES = 5;
const MAX_MINUTES = 240;
const SAFE_VALUE = /^[A-Za-z0-9][A-Za-z0-9._:[\]-]{0,63}$/;
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;
const CONTROL_EXCEPT_TEXT = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f]/;
const WORKDAYS = [1, 2, 3, 4, 5];

const pad = n => String(n).padStart(2, '0');
const str = v => (typeof v === 'string' ? v : '');
const blank = v => str(v).trim() === '';
const short = text => (text.length <= 60 ? text : `${text.slice(0, 59)}…`);

/** Ganze Zahl aus einem Text aus Ziffern; sonst null. */
function intOf(value) {
  if (typeof value === 'number') return Number.isInteger(value) ? value : null;
  const text = str(value).trim();
  return /^\d{1,6}$/.test(text) ? Number(text) : null;
}

/** Datum „JJJJ-MM-TT“ (gültiger Kalendertag, Jahre 2000–9000 wie die Datei); sonst null. */
function dateOf(value) {
  const text = str(value).trim();
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(text);
  if (!match) return null;
  const [y, m, d] = [Number(match[1]), Number(match[2]), Number(match[3])];
  if (y < 2000 || y > 9000 || m < 1 || m > 12 || d < 1) return null;
  const days = new Date(Date.UTC(y, m, 0)).getUTCDate();
  return d <= days ? text : null;
}

/** Felder, die eine Takt-Art im Formular zeigt. */
export function kindFields(kind) {
  return KIND_FIELDS[kind] ? [...KIND_FIELDS[kind]] : [];
}

/** Bereich, Standard und Beschriftung des Abstands einer Art; ohne Abstand null. */
export function intervalOf(kind) {
  const range = INTERVALS[kind];
  return range ? { min: range.min, max: range.max, fallback: range.fallback, label: range.label } : null;
}

function emptySchedule() {
  return { kind: 'daily', interval: '', times: '09:00', startTime: '', startDate: '', days: [], dayOfMonth: '1', onceDate: '', onceTime: '', cron: '' };
}

/** Leerer Entwurf („+ Neue Aufgabe“): Ordner als Vorschlag, „Wie deine Sitzungen“, 30 Minuten, aktiv, täglich um 09:00. */
export function emptyDraft(folder) {
  return {
    id: null, name: '', prompt: '', folder: str(folder), schedule: emptySchedule(), model: '', effort: '', approval: 'inherit',
    allowedTools: '', maxBudgetUsd: '', maxMinutes: String(DEFAULT_MAX_MINUTES), toastOnDone: false, active: true,
  };
}

function daysOf(value) {
  const days = (Array.isArray(value) ? value : []).filter(d => Number.isInteger(d) && d >= 0 && d <= 6);
  return [...new Set(days)].sort((a, b) => a - b);
}

/** Zahl als Text mit Komma („1,5“); keine Zahl → ''. */
function decimalText(value) {
  return typeof value === 'number' && Number.isFinite(value) ? formatDecimal(value) : '';
}

/** Entwurf aus einer Aufgabe aus tasks-state (alle Felder der Definition) oder aus task-prefill (id null). */
export function draftFromTask(task) {
  const t = task && typeof task === 'object' ? task : {};
  const s = t.schedule && typeof t.schedule === 'object' ? t.schedule : {};
  const kind = KINDS.has(s.kind) ? s.kind : 'daily';
  const schedule = emptySchedule();
  schedule.kind = kind;
  schedule.interval = INTERVALS[kind] && Number.isInteger(s.interval) ? String(s.interval) : '';
  schedule.times = Array.isArray(s.times) ? s.times.filter(x => typeof x === 'string').join(', ') : '';
  schedule.startTime = str(s.startTime);
  schedule.startDate = str(s.startDate);
  schedule.days = daysOf(s.days);
  schedule.dayOfMonth = s.dayOfMonth === 0 ? 'last' : Number.isInteger(s.dayOfMonth) ? String(s.dayOfMonth) : '1';
  const onceAt = str(s.onceAt);
  schedule.onceDate = onceAt.slice(0, 10);
  schedule.onceTime = onceAt.slice(11, 16);
  schedule.cron = str(s.cron);
  return {
    id: typeof t.id === 'string' && t.id !== '' ? t.id : null,
    name: str(t.name),
    prompt: str(t.prompt),
    folder: str(t.folder),
    schedule,
    model: str(t.model),
    effort: str(t.effort),
    approval: APPROVALS.has(t.approval) ? t.approval : 'inherit',
    allowedTools: Array.isArray(t.allowedTools) ? t.allowedTools.filter(r => typeof r === 'string').join('\n') : '',
    maxBudgetUsd: decimalText(t.maxBudgetUsd),
    maxMinutes: Number.isInteger(t.maxMinutes) ? String(t.maxMinutes) : String(DEFAULT_MAX_MINUTES),
    toastOnDone: t.toastOnDone === true,
    active: t.active !== false,
  };
}

/** Schlüssel eines Entwurfs für „geändert?“ (feste Folge der Felder). */
export function draftKey(draft) {
  const d = draft && typeof draft === 'object' ? draft : {};
  const s = d.schedule && typeof d.schedule === 'object' ? d.schedule : {};
  return JSON.stringify([d.id ?? null, str(d.name), str(d.prompt), str(d.folder),
    [str(s.kind), str(s.interval), str(s.times), str(s.startTime), str(s.startDate), daysOf(s.days), str(s.dayOfMonth), str(s.onceDate),
      str(s.onceTime), str(s.cron)],
    str(d.model), str(d.effort), str(d.approval), str(d.allowedTools), str(d.maxBudgetUsd), str(d.maxMinutes), d.toastOnDone === true,
    d.active !== false]);
}

/** Wechsel der Takt-Art: Felder der neuen Art, die leer oder außerhalb ihres Bereichs sind, bekommen einen Standard. */
export function switchKind(schedule, kind, today) {
  const next = { ...emptySchedule(), ...(schedule && typeof schedule === 'object' ? schedule : {}) };
  next.days = daysOf(next.days);
  if (!KINDS.has(kind)) return next;
  next.kind = kind;
  const uses = KIND_FIELDS[kind];
  const range = INTERVALS[kind];
  if (range) {
    const n = intOf(next.interval);
    if (n === null || n < range.min || n > range.max) next.interval = range.fallback;
  }
  if (uses.includes('times') && blank(next.times)) next.times = '09:00';
  if (uses.includes('startTime') && blank(next.startTime)) next.startTime = '08:00';
  if (uses.includes('startDate') && blank(next.startDate)) next.startDate = str(today);
  if (kind === 'weekdays' && next.days.length === 0) next.days = [...WORKDAYS];
  if (kind === 'everyWeeks' && next.days.length === 0) next.days = [1];
  if (kind === 'monthly' && blank(next.dayOfMonth)) next.dayOfMonth = '1';
  if (kind === 'once' && blank(next.onceDate)) next.onceDate = str(today);
  return next;
}

/** Eine Uhrzeit: „9“, „9:30“, „09.30“, „15 Uhr“, „08:00:00“ → „hh:mm“; sonst null (nur volle Minuten). */
export function parseTime(text) {
  const t = str(text).trim().replace(/\s*uhr$/i, '');
  const match = /^(\d{1,2})(?:[:.](\d{2})(?::00)?)?$/.exec(t);
  if (!match) return null;
  const hours = Number(match[1]);
  const minutes = match[2] === undefined ? 0 : Number(match[2]);
  if (hours > 23 || minutes > 59) return null;
  return `${pad(hours)}:${pad(minutes)}`; // format-ok: Rechnung (Eingabefeld 24 h)
}

/** Mehrere Uhrzeiten („09:00, 15:00“, auch „;“, „und“, Leerzeichen): aufsteigend, je einmal; Fehler als Satz. */
export function parseTimes(text) {
  const tokens = str(text).replace(/\buhr\b/gi, ' ').split(/\s*[,;]\s*|\s+und\s+|\s+/).map(s => s.trim()).filter(Boolean);
  const times = [];
  for (const token of tokens) {
    const time = parseTime(token);
    if (time === null) return { times: [], error: `„${short(token)}“ ist keine Uhrzeit (hh:mm, z. B. 09:00).` };
    if (!times.includes(time)) times.push(time);
  }
  times.sort();
  if (times.length === 0) return { times, error: 'Es fehlt eine Uhrzeit.' };
  if (times.length > TIMES_MAX) return { times, error: `Höchstens ${TIMES_MAX} Uhrzeiten – zwischen zwei Terminen liegt mindestens 1 Stunde.` };
  return { times, error: null };
}

/** Kurzwahl der Wochentage: „werktags“ → Mo–Fr; unbekannt → []. */
export function daysShortcut(name) {
  return name === 'werktags' ? [...WORKDAYS] : [];
}

/** Takt in der Form von tasks.json aus den Formfeldern (Regeln im Kopf); today = „JJJJ-MM-TT“ für fehlende Startdaten. */
export function scheduleFromFields(fields, today) {
  const f = fields && typeof fields === 'object' ? fields : {};
  const kind = KINDS.has(f.kind) ? f.kind : 'daily';
  const uses = KIND_FIELDS[kind];
  const out = { kind, interval: 1 };
  if (INTERVALS[kind]) out.interval = intOf(f.interval) ?? 0;
  if (uses.includes('times')) out.times = parseTimes(f.times).times;
  if (uses.includes('startDate')) {
    const date = dateOf(f.startDate) ?? (blank(f.startDate) ? dateOf(today) : null);
    if (date) out.startDate = date;
  }
  if (uses.includes('startTime')) {
    const time = parseTime(f.startTime);
    if (time) out.startTime = time;
  }
  if (uses.includes('days')) out.days = daysOf(f.days);
  if (uses.includes('dayOfMonth')) {
    const day = f.dayOfMonth === 'last' ? 0 : intOf(f.dayOfMonth);
    if (day !== null) out.dayOfMonth = day;
  }
  if (kind === 'once') {
    const date = dateOf(f.onceDate);
    const time = parseTime(f.onceTime);
    if (date && time) out.onceAt = `${date}T${time}`;
  }
  if (kind === 'cron' && !blank(f.cron)) out.cron = str(f.cron).trim();
  return out;
}

/**
 * Lokale Prüfung des Takts (Pflichtfelder, Bereiche, Formate; Sätze des Hosts): { field, text } mit dem Formfeld, das den
 * Fehler trägt (interval, startTime, times, days, dayOfMonth, startDate, onceDate, onceTime, cron; null = die Art selbst),
 * oder null = für die Vorschau bereit.
 */
export function scheduleCheck(fields) {
  const f = fields && typeof fields === 'object' ? fields : {};
  const kind = f.kind;
  const fail = (field, text) => ({ field, text });
  const timeError = value => `„${short(str(value).trim())}“ ist keine Uhrzeit (hh:mm, z. B. 09:00).`;
  if (!KINDS.has(kind)) return fail(null, 'Unbekannte Takt-Art.');
  const uses = KIND_FIELDS[kind];
  const range = INTERVALS[kind];
  if (range) {
    const n = intOf(f.interval);
    if (n === null || n < range.min || n > range.max) return fail('interval', range.error);
  }
  if (kind === 'everyHours') {
    if (blank(f.startTime)) return fail('startTime', 'Die Startzeit fehlt.');
    if (parseTime(f.startTime) === null) return fail('startTime', timeError(f.startTime));
  }
  if (kind === 'once') {
    if (blank(f.onceDate) || blank(f.onceTime)) return fail(blank(f.onceDate) ? 'onceDate' : 'onceTime', 'Datum und Uhrzeit fehlen.');
    if (dateOf(f.onceDate) === null) return fail('onceDate', 'Das Datum ist ungültig.');
    if (parseTime(f.onceTime) === null) return fail('onceTime', timeError(f.onceTime));
    return null;
  }
  if (kind === 'cron') return blank(f.cron) ? fail('cron', 'Der Cron-Ausdruck fehlt.') : null;
  if (uses.includes('startDate') && !blank(f.startDate) && dateOf(f.startDate) === null) return fail('startDate', 'Das Startdatum ist ungültig.');
  if (uses.includes('days') && daysOf(f.days).length === 0) return fail('days', 'Es ist kein Wochentag gewählt.');
  if (kind === 'monthly' && f.dayOfMonth !== 'last') {
    const day = intOf(f.dayOfMonth);
    if (day === null || day < 1 || day > 31) return fail('dayOfMonth', 'Der Tag im Monat muss zwischen 1 und 31 liegen oder „letzter Tag“ sein.');
  }
  if (uses.includes('times')) {
    const { error } = parseTimes(f.times);
    if (error !== null) return fail('times', error);
  }
  return null;
}

/** Satz von scheduleCheck; null = für die Vorschau bereit. */
export function scheduleProblem(fields) {
  const check = scheduleCheck(fields);
  return check ? check.text : null;
}

/** Leerraum außerhalb von Klammern: „Read Bash“ wären zwei Regeln, „Bash(git log *)“ eine. */
function spaceOutsideParentheses(rule) {
  let depth = 0;
  for (const c of rule) {
    if (c === '(') depth++;
    else if (c === ')' && depth > 0) depth--;
    else if (depth === 0 && /\s/.test(c)) return true;
  }
  return false;
}

/** Eine Regel für --allowedTools prüfen; null = gültig. */
export function validateRule(rule) {
  const text = str(rule);
  if (text.trim() === '') return 'Eine Regel bei „Erlaubte Werkzeuge“ ist leer.';
  if (text.length > RULE_MAX) return `Eine Regel darf höchstens ${RULE_MAX} Zeichen haben.`;
  if (text.startsWith('-')) return `Die Regel „${short(text)}“ darf nicht mit „-“ beginnen – Claude hielte sie sonst für eine Option.`;
  if (CONTROL.test(text)) return 'Eine Regel bei „Erlaubte Werkzeuge“ enthält Steuerzeichen.';
  if (text.includes(',')) {
    return `Die Regel „${short(text)}“ enthält ein Komma – alle Regeln gehen durch Kommas getrennt an Claude, deshalb geht das nicht.`;
  }
  if (spaceOutsideParentheses(text)) {
    return `Die Regel „${short(text)}“ enthält Leerraum außerhalb von Klammern – Claude machte daraus mehrere Regeln, deshalb geht das nicht.`;
  }
  return null;
}

/** Regeln aus dem Textfeld: eine je Zeile, ohne Leerraum am Rand, Leerzeilen zählen nicht. */
export function rulesOf(text) {
  return str(text).split(/\r?\n|\r/).map(line => line.trim()).filter(Boolean);
}

/**
 * Regeltexte für task-rule-check aus dem Feld „Erlaubte Werkzeuge“: die Zeilen aus
 * rulesOf(text), die validateRule bestehen, je Text einmal, höchstens RULES_MAX (100) – der Host verwürfe sonst die ganze
 * Nachricht und antwortete nicht.
 */
export function ruleCheckList(text) {
  const out = [];
  const seen = new Set();
  for (const rule of rulesOf(text)) {
    if (seen.has(rule) || validateRule(rule) !== null) continue;
    seen.add(rule);
    out.push(rule);
    if (out.length >= RULES_MAX) break;
  }
  return out;
}

/** Betrag „1,50“ oder „1.5“ → Zahl; sonst null. */
function moneyOf(text) {
  const t = str(text).trim();
  return /^\d{1,9}(?:[.,]\d+)?$/.test(t) ? Number(t.replace(',', '.')) : null;
}

/** Lokale Prüfung (nur Pflichtfelder und Formate, Sätze des Hosts): { feld: Satz }, leer = darf zum Host. */
export function validateLocal(draft) {
  const d = draft && typeof draft === 'object' ? draft : {};
  const errors = {};
  const name = str(d.name).trim();
  if (name === '') errors.name = 'Der Name fehlt.';
  else if (name.length > NAME_MAX) errors.name = `Der Name darf höchstens ${NAME_MAX} Zeichen haben.`;
  else if (CONTROL.test(name)) errors.name = 'Der Name darf keine Steuerzeichen enthalten.';

  const prompt = str(d.prompt).trim();
  if (prompt === '') errors.prompt = 'Der Auftrag fehlt.';
  else if (prompt.length > PROMPT_MAX) errors.prompt = `Der Auftrag darf höchstens ${PROMPT_MAX} Zeichen haben.`;
  else if (prompt.startsWith('-')) errors.prompt = 'Der Auftrag darf nicht mit „-“ beginnen – Claude hielte ihn sonst für eine Option.';
  else if (!/\s/.test(prompt)) errors.prompt = 'Der Auftrag braucht mindestens zwei Wörter (ein einzelnes Wort könnte Claude als eigenen Befehl verstehen).';
  else if (CONTROL_EXCEPT_TEXT.test(prompt)) errors.prompt = 'Der Auftrag darf außer Tabulator und Zeilenumbruch keine Steuerzeichen enthalten.';

  const folder = str(d.folder).trim();
  if (folder === '') errors.folder = 'Der Ordner fehlt.';
  else if (CONTROL.test(folder)) errors.folder = 'Der Ordner darf keine Steuerzeichen enthalten.';
  else if (!/^[A-Za-z]:[\\/]/.test(folder)) errors.folder = 'Der Ordner muss ein lokaler Pfad mit Laufwerksbuchstaben sein (z. B. C:\\Projekte\\Beispiel).';

  const schedule = scheduleProblem(d.schedule);
  if (schedule !== null) errors.schedule = schedule;

  const model = str(d.model).trim();
  if (model !== '' && !SAFE_VALUE.test(model)) {
    errors.model = 'Das Modell darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).';
  }
  const effort = str(d.effort).trim();
  if (effort !== '' && !SAFE_VALUE.test(effort)) {
    errors.effort = 'Der Effort darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).';
  }

  if (!APPROVALS.has(d.approval)) errors.approval = 'Unbekannter Freigabemodus.';

  const rules = rulesOf(d.allowedTools);
  if (rules.length > RULES_MAX) errors.allowedTools = `Höchstens ${RULES_MAX} Regeln.`;
  else {
    for (const rule of rules) {
      const problem = validateRule(rule);
      if (problem !== null) {
        errors.allowedTools = problem;
        break;
      }
    }
  }

  if (!blank(d.maxBudgetUsd)) {
    const money = moneyOf(d.maxBudgetUsd);
    if (money === null) errors.maxBudgetUsd = 'Höchstkosten als Betrag in Dollar, z. B. 1,50 (leer = keine Grenze).';
    else if (money <= 0) errors.maxBudgetUsd = 'Die Höchstkosten müssen größer als 0 sein (leer = keine Grenze).';
  }

  const minutes = intOf(d.maxMinutes);
  if (minutes === null || minutes < MIN_MINUTES || minutes > MAX_MINUTES) {
    errors.maxMinutes = `Die Höchstdauer muss zwischen ${MIN_MINUTES} und ${MAX_MINUTES} Minuten liegen.`;
  }
  return errors;
}

/** Aufgabe für task-save; id null = neu. */
export function taskFromDraft(draft, today) {
  const d = draft && typeof draft === 'object' ? draft : {};
  const model = str(d.model).trim();
  const effort = str(d.effort).trim();
  return {
    id: typeof d.id === 'string' && d.id !== '' ? d.id : null,
    name: str(d.name).trim(),
    prompt: str(d.prompt).trim(),
    folder: str(d.folder).trim(),
    schedule: scheduleFromFields(d.schedule, today),
    model: model === '' ? null : model,
    effort: effort === '' ? null : effort,
    approval: str(d.approval),
    allowedTools: rulesOf(d.allowedTools),
    maxBudgetUsd: blank(d.maxBudgetUsd) ? null : moneyOf(d.maxBudgetUsd),
    maxMinutes: intOf(d.maxMinutes) ?? 0,
    toastOnDone: d.toastOnDone === true,
    active: d.active !== false,
  };
}

/** Vorschläge für „Erlauben und erneut starten“: je Regel einmal mit ihrer Herkunft; schon erlaubte nicht vorgewählt. */
export function rulesFromDenials(denials, allowed) {
  const known = new Set((Array.isArray(allowed) ? allowed : []).filter(r => typeof r === 'string'));
  const out = [];
  const byRule = new Map();
  for (const denial of Array.isArray(denials) ? denials : []) {
    if (!denial || typeof denial !== 'object') continue;
    const tool = str(denial.tool).trim();
    const suggestion = str(denial.suggestion).trim();
    const from = denialFrom(denial);
    // cd-Hinweis: eine Liste rules gilt (leer = keine Regel, nie der Werkzeugname); sonst wie bisher.
    const rules = Array.isArray(denial.rules)
      ? denial.rules.map(r => str(r).trim()).filter(r => r !== '')
      : [(suggestion !== '' ? suggestion : tool)].filter(r => r !== '');
    for (const rule of rules) {
      const seen = byRule.get(rule);
      if (seen) {
        if (from !== '' && !seen.from.includes(from)) seen.from.push(from);
        continue;
      }
      const item = { rule, from: from === '' ? [] : [from], known: known.has(rule), take: !known.has(rule) };
      byRule.set(rule, item);
      out.push(item);
    }
  }
  return out;
}

/** Text der Herkunft einer Ablehnung („‹Werkzeug› · ‹Ziel›“, leer ohne beides) wie in rulesFromDenials. */
function denialFrom(denial) {
  return [str(denial.tool).trim(), str(denial.detail).trim()].filter(Boolean).join(' · ');
}

/**
 * Breitere Vorschläge für „Erlauben und erneut starten“: aus denials[].broadRules
 * je Regel einmal mit ihrer Herkunft, nie vorgewählt (take false), known = schon erlaubt (allowed); Regeln, die schon als
 * enger Vorschlag dastehen (narrow: Regeltexte oder Zeilen aus rulesFromDenials, über alle Ablehnungen), fehlen. Ablehnungen
 * ohne Liste broadRules (alte Form) liefern nichts.
 */
export function broadFromDenials(denials, allowed, narrow) {
  const known = new Set((Array.isArray(allowed) ? allowed : []).filter(r => typeof r === 'string'));
  const skip = new Set((Array.isArray(narrow) ? narrow : [])
    .map(x => (typeof x === 'string' ? x : x && typeof x === 'object' ? str(x.rule) : '').trim()).filter(r => r !== ''));
  const out = [];
  const byRule = new Map();
  for (const denial of Array.isArray(denials) ? denials : []) {
    if (!denial || typeof denial !== 'object' || !Array.isArray(denial.broadRules)) continue;
    const from = denialFrom(denial);
    for (const rule of denial.broadRules.map(r => str(r).trim()).filter(r => r !== '')) {
      if (skip.has(rule)) continue;
      const seen = byRule.get(rule);
      if (seen) {
        if (from !== '' && !seen.from.includes(from)) seen.from.push(from);
        continue;
      }
      const item = { rule, from: from === '' ? [] : [from], known: known.has(rule), take: false };
      byRule.set(rule, item);
      out.push(item);
    }
  }
  return out;
}

/**
 * Regelhinweise je Regeltext aus denials[].hints [{ rule, codes, broad }]: Map
 * Regel → { codes, broad }. Die Hinweise sind eine reine Funktion der Regel (AutoTaskRuleHints im Kern), deshalb gilt der erste
 * Eintrag je Regel. Kaputte Einträge (rule kein Text oder leer, codes keine Liste) fehlen; als Codes nur Texte; broad nur bei
 * true. Ohne hints (alte Form) eine leere Map.
 */
export function hintsFromDenials(denials) {
  const out = new Map();
  for (const denial of Array.isArray(denials) ? denials : []) {
    if (!denial || typeof denial !== 'object' || !Array.isArray(denial.hints)) continue;
    for (const hint of denial.hints) {
      if (!hint || typeof hint !== 'object' || typeof hint.rule !== 'string' || !Array.isArray(hint.codes)) continue;
      const rule = hint.rule.trim();
      if (rule === '' || out.has(rule)) continue;
      out.set(rule, { codes: hint.codes.filter(code => typeof code === 'string'), broad: hint.broad === true });
    }
  }
  return out;
}

/**
 * Texte der Regelhinweise in der Folge der Codes: texts = Textmodul taskRulesTexts (Text je Code
 * unter texts.hints). Ein unbekannter Code fehlt (nie geraten), jeder Code zählt einmal.
 */
export function hintTexts(codes, texts) {
  const table = texts && typeof texts === 'object' && texts.hints && typeof texts.hints === 'object' ? texts.hints : null;
  if (!table || !Array.isArray(codes)) return [];
  const out = [];
  const seen = new Set();
  for (const code of codes) {
    if (typeof code !== 'string' || seen.has(code) || !Object.hasOwn(table, code) || typeof table[code] !== 'string') continue;
    seen.add(code);
    out.push(table[code]);
  }
  return out;
}

/**
 * Braucht die Wahl im Dialog „Erlauben“ den Bestätigungshaken?
 * chosen = gewählte Regeltexte, hints = Map Regel → { codes, broad } (hintsFromDenials und die Antworten von task-rule-hints),
 * auto = „Auto“ gewählt (nur true zählt; bei einer Aufgabe mit „Auto“ gibt die Seite false). null, wenn zu einer gewählten Regel
 * der Eintrag fehlt oder broad kein Wahrheitswert ist – erst alle Hinweise, dann entscheiden, nie „frei“; sonst true bei auto
 * oder einer breiten Regel (auch einem engen Vorschlag mit Breit-Code, F2), false sonst. Leere Texte und Nicht-Texte zählen nicht.
 */
export function needsConfirm(chosen, hints, auto) {
  const map = hints instanceof Map ? hints : null;
  let broad = auto === true;
  for (const item of Array.isArray(chosen) ? chosen : []) {
    const rule = typeof item === 'string' ? item.trim() : '';
    if (rule === '') continue;
    const entry = map ? map.get(rule) : undefined;
    if (!entry || typeof entry !== 'object' || typeof entry.broad !== 'boolean') return null;
    if (entry.broad) broad = true;
  }
  return broad;
}

/** Werte eines Felds: erst die Vorschläge des Hosts (extra), dann aus den übrigen Aufgaben (ohne Leerraum am Rand, je einmal, in der Folge der Liste), höchstens max. */
export function valueSuggestions(tasks, key, max = 6, extra = []) {
  const out = [];
  for (const value of Array.isArray(extra) ? extra : []) {
    const text = str(value).trim();
    if (text !== '' &&!out.includes(text) && out.length < max) out.push(text);
  }
  for (const task of Array.isArray(tasks) ? tasks : []) {
    if (!task || typeof task !== 'object') continue;
    const value = str(task[key]).trim();
    if (value !== '' && !out.includes(value)) out.push(value);
    if (out.length >= max) break;
  }
  return out;
}

/** Ordner für den Vergleich: Schrägstriche, Groß-/Kleinschreibung und Trenner am Ende zählen nicht. */
function folderKey(folder) {
  const text = str(folder).trim().replace(/\//g, '\\').toLowerCase();
  return text.length > 3 ? text.replace(/\\+$/, '') : text;
}

/** Text neben „Wie deine Sitzungen“ für einen Ordner: inheritedMode einer Aufgabe mit demselben Ordner; sonst null. */
export function inheritedFor(tasks, folder) {
  const key = folderKey(folder);
  if (key === '') return null;
  for (const task of Array.isArray(tasks) ? tasks : []) {
    if (!task || typeof task !== 'object') continue;
    if (folderKey(task.folder) === key && typeof task.inheritedMode === 'string' && task.inheritedMode !== '') return task.inheritedMode;
  }
  return null;
}

/** „JJJJ-MM-TT“ des Tages von nowMs in Ortszeit. */
export function todayText(nowMs) {
  const d = new Date(nowMs);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; // format-ok: Rechnung (JJJJ-MM-TT für das Datumsfeld)
}

function sameDay(a, b) {
  return a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate(); // format-ok: Rechnung
}

/** Ein Termin der Vorschau: „heute 15:00“, „morgen 09:00“, sonst wie die Liste („Fr 20.11. 09:00“, anderes Jahr mit Jahr). */
function whenText(iso, nowMs) {
  const ms = typeof iso === 'string' ? Date.parse(iso) : Number.NaN;
  if (Number.isNaN(ms)) return '';
  const at = new Date(ms);
  const now = new Date(nowMs);
  const clock = formatTime(at);
  if (sameDay(at, now)) return `heute ${clock}`;
  const tomorrow = new Date(nowMs);
  tomorrow.setDate(tomorrow.getDate() + 1); // format-ok: Rechnung
  if (sameDay(at, tomorrow)) return `morgen ${clock}`;
  return formatWhen(iso, nowMs);
}

/** Antwort task-preview-result in Worten: { error, describe, next[], note }; kind für den Satz ohne Termine. */
export function previewView(result, nowMs, kind) {
  const r = result && typeof result === 'object' ? result : {};
  if (typeof r.error === 'string' && r.error !== '') return { error: r.error, describe: '', next: [], note: null };
  const next = (Array.isArray(r.next) ? r.next : []).map(iso => whenText(iso, nowMs)).filter(Boolean);
  let note = null;
  if (next.length === 0) {
    if (kind === 'manual') note = 'Keine Termine – Läufe nur über „Jetzt starten“.';
    else if (kind === 'once') note = 'Der Zeitpunkt liegt in der Vergangenheit – die Aufgabe liefe nie.';
    else note = 'Kein Termin in den nächsten 400 Tagen.';
  }
  return { error: null, describe: str(r.describe), next, note };
}
