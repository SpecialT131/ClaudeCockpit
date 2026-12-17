// task-review-model.js – Regeln des Prüf-Dialogs „Auftrag prüfen“
// Zweck: Was der Dialog vergleicht (die Felder, die Claude über den Server des Cockpits ändern darf, und aktiv oder
//        pausiert), wie er sie als Text zeigt, wann ein Feld als „geändert“ gilt, in welchem Zustand ein offener Dialog nach
//        einem neuen tasks-state ist und wie er die Codes von task-review-result zeigt. task-review.js baut daraus nur Knoten.
// Stand: 2026-12-16

import { formatInteger } from './format.js';

/** Felder des Vergleichs in der Folge der Zeilen. */
export const REVIEW_FIELDS = Object.freeze(['name', 'prompt', 'schedule', 'model', 'effort', 'maxMinutes', 'toastOnDone', 'active']);

/** So lange wartet der Dialog auf task-review-result (ms), danach ist er wieder frei (wie FORM_SAVE_TIMEOUT_MS). */
export const REVIEW_ANSWER_MS = 10000;

/** Platzhalter für eine leere Liste der Felder. */
const NO_FIELDS = '–';

const str = v => (typeof v === 'string' ? v : '');
const optional = v => (typeof v === 'string' && v !== '' ? v : null);
const isObject = v => v !== null && typeof v === 'object' && !Array.isArray(v);
const minutesOf = v => (typeof v === 'number' && Number.isFinite(v) ? v : null);

/**
 * Zeilen des Vorschlags von Claude: task.proposal = [{ rule, codes, broad }] aus dem Host (AutoTaskRuleHints);
 * kein Array → []; Einträge ohne nicht leeren Text als rule fallen weg; broad zählt nur als true; codes nur Texte. preselected = nicht breit.
 */
export function proposalRows(task) {
  const list = isObject(task) && Array.isArray(task.proposal) ? task.proposal : [];
  const rows = [];
  for (const item of list) {
    if (!isObject(item) || typeof item.rule !== 'string' || item.rule === '') continue;
    const broad = item.broad === true;
    rows.push({ rule: item.rule, codes: Array.isArray(item.codes) ? item.codes.filter(c => typeof c === 'string') : [], broad, preselected: !broad });
  }
  return rows;
}

/** Satz „Claude schlägt n Werkzeuge vor.“ für Vermerkzeilen oder null ohne Vorschlag (texts = taskReviewTexts). */
export function proposalPending(task, texts) {
  const n = proposalRows(task).length;
  return n > 0 ? texts.proposal.pending({ n }) : null;
}

/** Vorstand der Aufgabe oder null (fehlt, null, kein Objekt). */
function beforeOf(task) {
  return isObject(task) && isObject(task.beforeClaude) ? task.beforeClaude : null;
}

/** Wert eines Felds zum Vergleich (nicht zur Anzeige). */
function valueOf(source, field) {
  switch (field) {
    case 'name':
    case 'prompt': return str(source[field]);
    case 'schedule': return JSON.stringify(source.schedule ?? null);
    case 'model':
    case 'effort': return optional(source[field]);
    case 'maxMinutes': return minutesOf(source.maxMinutes);
    default: return source[field] === true; // toastOnDone, active
  }
}

/** Wert eines Felds als Text der Anzeige. */
function textOf(source, field, texts) {
  const values = texts.values;
  switch (field) {
    case 'name':
    case 'prompt': return str(source[field]);
    case 'schedule': return str(source.describe);
    case 'model': return optional(source.model) ?? values.modelDefault;
    case 'effort': return optional(source.effort) ?? values.effortDefault;
    case 'maxMinutes': {
      const n = minutesOf(source.maxMinutes);
      return n === null ? '' : values.minutes({ n: formatInteger(n) });
    }
    case 'toastOnDone': return source.toastOnDone === true ? values.yes : values.no;
    default: return source.active === true ? values.active : values.paused;
  }
}

/**
 * Zeilen des Vergleichs „Vorher | Jetzt (von Claude)“.
 * @param {object} task Eintrag aus tasks-state
 * @param {object} texts taskReviewTexts
 * @returns {{ field: string, label: string, before: string | null, now: string, changed: boolean }[]}
 */
export function reviewRows(task, texts) {
  const now = isObject(task) ? task : {};
  const before = beforeOf(task);
  return REVIEW_FIELDS.map(field => ({
    field,
    label: str(texts.fields[field]),
    before: before ? textOf(before, field, texts) : null,
    now: textOf(now, field, texts),
    changed: before ? valueOf(before, field) !== valueOf(now, field) : false,
  }));
}

/**
 * Zustand eines offenen Dialogs nach einem neuen tasks-state.
 * @param {object | null | undefined} task neuer Eintrag derselben Aufgabe (null: nicht mehr in der Liste)
 * @param {string | null} shownChangedAt der gezeigte Stand (claudeChangedAt als Text)
 * @returns {'open' | 'changedAgain' | 'resolved' | 'gone'}
 */
export function reviewStatus(task, shownChangedAt) {
  if (!isObject(task)) return 'gone';
  if (task.needsReview !== true) return 'resolved';
  const changedAt = typeof task.claudeChangedAt === 'string' ? task.claudeChangedAt : null;
  return changedAt !== shownChangedAt ? 'changedAgain' : 'open';
}

/** Feldnamen von beforeInvalid als Text: bekannte in der Folge REVIEW_FIELDS, fremde unverändert dahinter, leer „–“. */
function fieldList(fields, texts) {
  const names = [...new Set(Array.isArray(fields) ? fields.filter(f => typeof f === 'string' && f !== '') : [])];
  const known = REVIEW_FIELDS.filter(field => names.includes(field)).map(field => str(texts.fields[field]));
  // allowedTools (Werkzeug-Vorschläge): Feldname aus den Texten, übrige Fremde unverändert dahinter.
  const extra = names.filter(name => !REVIEW_FIELDS.includes(name));
  const named = extra.filter(name => Object.hasOwn(texts.fields, name)).map(name => str(texts.fields[name]));
  const other = extra.filter(name => !Object.hasOwn(texts.fields, name));
  const all = [...known, ...named, ...other];
  return all.length > 0 ? all.join(', ') : NO_FIELDS;
}

/**
 * Was der Dialog mit einer Antwort task-review-result tut.
 * @param {object | null} message task-review-result { taskId, action, result, fields }
 * @param {{ action: string, name: string }} request die gesendete Aktion und der Name der Aufgabe im Dialog
 * @param {object} texts taskReviewTexts
 * @returns {{ close: boolean, level: 'info' | 'warn' | 'error', text: string }}
 */
export function reviewOutcome(message, request, texts) {
  const result = isObject(message) && typeof message.result === 'string' ? message.result : '';
  const action = isObject(request) ? request.action : null;
  const name = isObject(request) ? str(request.name) : '';
  const failed = { close: false, level: 'error', text: texts.result.failed };
  switch (result) {
    case 'done': {
      const done = typeof action === 'string' && Object.prototype.hasOwnProperty.call(texts.done, action) ? texts.done[action] : null;
      return typeof done === 'function' ? { close: true, level: 'info', text: done({ name }) } : failed;
    }
    case 'gone': return { close: true, level: 'warn', text: texts.gone };
    case 'stale': return { close: false, level: 'warn', text: texts.changedAgain };
    case 'noBefore': return { close: false, level: 'warn', text: texts.result.noBefore };
    case 'busy': return { close: false, level: 'warn', text: texts.result.busy };
    case 'beforeInvalid':
      return { close: false, level: 'warn', text: texts.result.beforeInvalid({ fields: fieldList(message.fields, texts) }) };
    default: return failed;
  }
}
