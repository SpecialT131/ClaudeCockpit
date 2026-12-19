// tasks-format.js – reine Regeln der Seite des Fensters „Aufgaben“
// Stand: 2026-12-18

import { windowKeyAction } from './cockpit-keys.js';
import { moveFocus } from './dom.js';
import { formatDate, formatDayMonth, formatDecimal, formatInteger, formatTime, weekdayShort } from './format.js';
import { taskReviewTexts } from './texts/task-review.js';
import { tasksTexts } from './texts/tasks.js';

const MAX_RAW = 40;

const ST = tasksTexts.states;
const STATES = new Map([
  ['waiting', { label: ST.waiting, icon: 'pending', tone: 'waiting' }],
  ['running', { label: ST.running, icon: 'running', tone: 'running' }],
  ['done', { label: ST.done, icon: 'done', tone: 'done' }],
  ['toolDenied', { label: ST.toolDenied, icon: 'lock', tone: 'warn' }],
  ['quotaExhausted', { label: ST.quotaExhausted, icon: 'usage', tone: 'warn' }],
  ['error', { label: ST.error, icon: 'error', tone: 'error' }],
  ['budgetLimit', { label: ST.budgetLimit, icon: 'budget', tone: 'warn' }],
  ['timeLimit', { label: ST.timeLimit, icon: 'tasks', tone: 'warn' }],
  ['stopped', { label: ST.stopped, icon: 'ended', tone: 'stopped' }],
  ['aborted', { label: ST.aborted, icon: 'unknown', tone: 'error' }],
]);

const APPROVALS = new Map([
  ['inherit', tasksTexts.approvals.inherit],
  ['default', tasksTexts.approvals.default],
  ['acceptEdits', tasksTexts.approvals.acceptEdits],
  ['auto', tasksTexts.approvals.auto],
]);

// Freigabemodus eines Laufs (permissionLabel). Wörter wie AutoTaskView.ModeWord (Core), damit Kopf und Formular gleich
// sprechen – außer bei default: ModeWord sagt „Nachfragen“ (so verhalten sich die Sitzungen), ein Lauf mit -p fragt aber
// nie, er lehnt ab.
const MODES = new Map(Object.entries(tasksTexts.modes));

const MCP = new Map([
  ['connected', { icon: 'check', text: tasksTexts.mcp.connected, tone: 'done' }],
  ['needs-auth', { icon: 'warn', text: tasksTexts.mcp.needsAuth, tone: 'warn' }],
  ['failed', { icon: 'error', text: tasksTexts.mcp.failed, tone: 'error' }],
  ['pending', { icon: 'pending', text: tasksTexts.mcp.pending, tone: 'waiting' }],
]);

/** Läufe je Aufgabe ohne Aufklappen. */
export const RUNS_SHOWN = 3;

const pad = n => String(n).padStart(2, '0'); // format-ok: Rechnung (Geld, Dauer)
const isNumber = v => typeof v === 'number' && Number.isFinite(v);
const text = v => (typeof v === 'string' ? v : '');

/** Wert aus Claudes Daten zum Anzeigen: Steuerzeichen als Leerzeichen, höchstens MAX_RAW Zeichen. */
function clean(value) {
  const plain = String(value).replace(/[\u0000-\u001f\u007f-\u009f]/g, ' ');
  return plain.length <= MAX_RAW ? plain : `${plain.slice(0, MAX_RAW - 1)}…`;
}

function stateOf(state) {
  const known = typeof state === 'string' ? STATES.get(state) : undefined;
  if (known) return known;
  const raw = state === null || state === undefined || state === '' ? null : clean(state);
  return { label: raw === null ? ST.unknown : ST.unknownRaw({ raw }), icon: 'unknown', tone: 'error' };
}

/** Text des Zustands; unbekannt → „unbekannt (‹wert›)“. */
export function stateLabel(state) {
  return stateOf(state).label;
}

/** Name des Symbols des Zustands in ICONS; unbekannt → 'unknown'. */
export function stateIcon(state) {
  return stateOf(state).icon;
}

/** Farbton des Zustands für data-tone (tasks.css); unbekannt → error. */
export function stateTone(state) {
  return stateOf(state).tone;
}

/** Betrag mit zwei Nachkommastellen, Dezimal- und Gruppenzeichen des Profils („1.234,50“, „1,234.50“). */
function money(usd) {
  const cents = Math.round(usd * 100);
  const whole = formatInteger(Math.floor(cents / 100));
  return `${whole}${formatDecimal((cents % 100) / 100, 2).slice(1)}`;
}

/** Kosten laut Claude: „≈ 0,21 $“; unter einem halben Cent „< 0,01 $“; ohne Zahl ''. */
export function formatCost(usd) {
  if (!isNumber(usd) || usd < 0) return '';
  if (usd > 0 && usd < 0.005) return tasksTexts.money.under;
  return tasksTexts.money.approx({ amount: money(usd) });
}

/** Höchstkosten einer Aufgabe: „1,50 $“; ohne Zahl ''. */
export function formatBudget(usd) {
  if (!isNumber(usd) || usd < 0) return '';
  return tasksTexts.money.exact({ amount: money(usd) });
}

/** Dauer „m:ss“, ab einer Stunde „h:mm:ss“ (Sekunden abgeschnitten); ohne gültige Zahl ''. */
export function formatDuration(ms) {
  if (!isNumber(ms) || ms < 0) return '';
  const total = Math.floor(ms / 1000);
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const seconds = total % 60;
  return hours > 0 ? `${hours}:${pad(minutes)}:${pad(seconds)}` : `${minutes}:${pad(seconds)}`;
}

function toMs(iso) {
  if (typeof iso !== 'string' || iso === '') return null;
  const ms = Date.parse(iso);
  return Number.isNaN(ms) ? null : ms;
}

const sameDay = (a, b) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate(); // format-ok: Rechnung

/** Derselbe Kalendertag wie nowMs, um days verschoben (Ortszeit; setDate hält Zeitumstellung und Jahreswechsel richtig). */
function shiftedDay(nowMs, days) {
  const day = new Date(nowMs);
  day.setDate(day.getDate() + days); // format-ok: Rechnung
  return day;
}

/**
 * Teile eines Zeitpunkts in Ortszeit: { kind, clock, date }; ungültig null. kind: 'today' (derselbe Kalendertag wie nowMs),
 * 'yesterday' und 'tomorrow' (nur mit options.relative, auch über den Jahreswechsel), 'year' (anderes Jahr, und ohne nowMs immer),
 * sonst 'date'. clock = Uhrzeit nach Profil; date = Wochentag und Tag.Monat, bei 'year' mit Jahr. Entschieden wird über die Art,
 * nie über ein Wort oder die Form des Textes.
 */
export function whenParts(iso, nowMs, options) {
  const ms = toMs(iso);
  if (ms === null) return null;
  const d = new Date(ms);
  const clock = formatTime(d);
  const date = `${weekdayShort(d)} ${formatDayMonth(d)}`;
  const dateWithYear = `${weekdayShort(d)} ${formatDate(d)}`;
  if (!isNumber(nowMs)) return { kind: 'year', clock, date: dateWithYear };
  const now = new Date(nowMs);
  if (!!options && typeof options === 'object' && options.relative === true) {
    if (sameDay(d, now)) return { kind: 'today', clock, date };
    if (sameDay(d, shiftedDay(nowMs, -1))) return { kind: 'yesterday', clock, date };
    if (sameDay(d, shiftedDay(nowMs, 1))) return { kind: 'tomorrow', clock, date };
  }
  if (now.getFullYear() !== d.getFullYear()) return { kind: 'year', clock, date: dateWithYear };
  if (sameDay(d, now)) return { kind: 'today', clock, date };
  return { kind: 'date', clock, date };
}

/**
 * Zeitpunkt in Ortszeit: heute „22:00“, sonst „Mi 18.11. 08:00“, anderes Jahr mit Jahr; ohne nowMs immer mit Jahr.
 * options.relative: gestern „gestern 02:00“, morgen „morgen 07:30“ (auch über den
 * Jahreswechsel); ohne die Option (auch null) wie bisher. Englisch „yesterday 2:00 AM“, „tomorrow 7:30 AM“.
 */
export function formatWhen(iso, nowMs, options) {
  const parts = whenParts(iso, nowMs, options);
  if (parts === null) return '';
  const { kind, clock, date } = parts;
  if (kind === 'today') return clock;
  if (kind === 'yesterday') return tasksTexts.time.yesterday({ clock });
  if (kind === 'tomorrow') return tasksTexts.time.tomorrow({ clock });
  return tasksTexts.time.dateClock({ date, clock });
}

/** Kopfzeile: wer die Aufgaben ausführt und der nächste Termin über alle Aufgaben. */
export function runnerLine(state, nowMs) {
  const runner = state ? state.runner : undefined;
  const next = state ? formatWhen(state.nextRun, nowMs) : '';
  const R = tasksTexts.runner;
  const tail = next ? R.nextRun({ when: next }) : '';
  switch (runner) {
    case 'self': return `${R.self}${tail}`;
    case 'other': return `${R.other}${tail}`;
    case 'none': return R.none;
    case 'off': return R.off;
    default:
      return runner === undefined || runner === null || runner === '' ? R.unknown : R.unknownRaw({ raw: clean(runner) });
  }
}

/** Warum „Jetzt starten“ und „Stoppen“ ohne Ausführer nichts tun; mit Ausführer null. */
export function runnerNote(runner) {
  if (runner === 'none') return tasksTexts.runner.noteNone;
  if (runner === 'off') return tasksTexts.runner.noteOff;
  return null;
}

/** „läuft seit 2:14“ ab dem Start (eine Uhr knapp vor dem Start zählt als 0:00); ohne Start „läuft“. */
function runningSince(started, nowMs) {
  const start = toMs(started);
  if (start === null || !isNumber(nowMs)) return tasksTexts.run.running;
  return tasksTexts.run.runningSince({ duration: formatDuration(Math.max(0, nowMs - start)) });
}

/** Eine Zeile der Liste für einen Lauf. */
export function runLine(run, nowMs) {
  const r = run && typeof run === 'object' ? run : {};
  const view = stateOf(r.state);
  const running = r.state === 'running';
  const waiting = r.state === 'waiting';
  const scheduled = formatWhen(r.scheduled, nowMs);
  const catchUp = r.catchUp === true && scheduled !== '' ? tasksTexts.run.catchUp({ when: scheduled }) : '';
  const summary = text(r.summary);
  const lastTool = text(r.lastTool);

  const parts = [];
  if (running) parts.push(runningSince(r.started, nowMs));
  else parts.push(view.label);
  if (catchUp) parts.push(catchUp);
  if (waiting && r.manual === true) parts.push(tasksTexts.run.manual);
  if (running && lastTool) parts.push(lastTool);
  if (!running && !waiting && summary) parts.push(summary);

  let when = formatWhen(r.started, nowMs);
  if (when === '' && !(waiting && (catchUp || r.manual === true))) when = scheduled;

  const cost = formatCost(r.costUsd);
  const duration = formatDuration(r.durationMs);
  const title = [
    view.label,
    catchUp || (r.manual === true ? tasksTexts.run.manualStarted : scheduled ? tasksTexts.run.scheduled({ when: scheduled }) : ''),
    r.started ? tasksTexts.run.start({ when: formatWhen(r.started, nowMs) }) : '',
    duration ? tasksTexts.run.duration({ duration }) : '',
    cost ? tasksTexts.run.cost({ cost }) : '',
  ].filter(Boolean).join('\n');

  const note = text(r.detail).trim();
  return { icon: view.icon, label: view.label, tone: view.tone, when, text: parts.join(' · '), note: note || null, title, running };
}

/** Punkt am Lauf: ungesehen, beendet, nicht gestoppt, und ≠ fertig oder „Toast auch bei fertig“. */
export function runUnseen(run, task) {
  if (!run || run.seen !== false) return false;
  if (run.state === 'waiting' || run.state === 'running' || run.state === 'stopped') return false;
  return run.state !== 'done' || !!(task && task.toastOnDone === true);
}

/** Kopfzeile einer Aufgabe: Name, Takt in Worten, nächster Termin bzw. „pausiert“; title = die nächsten Termine. */
export function taskLine(task, nowMs) {
  const t = task && typeof task === 'object' ? task : {};
  const paused = t.active === false;
  const next = Array.isArray(t.nextRuns) ? t.nextRuns.map(at => formatWhen(at, nowMs)).filter(Boolean) : [];
  return {
    name: text(t.name),
    describe: text(t.describe),
    next: paused ? tasksTexts.run.paused : next[0] ?? '',
    paused,
    title: !paused && next.length > 0 ? tasksTexts.run.nextTimes({ list: next.join(', ') }) : '',
  };
}

/** Vermerk „von Claude geändert – bitte prüfen“. */
export const REVIEW_NOTE = tasksTexts.marks.review;

const hasClaudeNote = task => !!task && typeof task.claudeChangedAt === 'string' && task.claudeChangedAt !== '';

/** „von Claude · 09:05“ (Zeit wie formatWhen); Zeit unlesbar „von Claude“; ohne claudeChangedAt null. */
export function claudeNote(task, nowMs) {
  if (!hasClaudeNote(task)) return null;
  const when = formatWhen(task.claudeChangedAt, nowMs);
  return when ? tasksTexts.marks.byClaudeWhen({ when }) : tasksTexts.marks.byClaude;
}

/** REVIEW_NOTE bei needsReview === true, sonst null. */
export function reviewNote(task) {
  return task && task.needsReview === true ? REVIEW_NOTE : null;
}

/** Abzeichen der Listenzeile: „bitte prüfen“ (warn, Symbol warn) vor „von Claude“ (info, Symbol agents); title mit Zeit; ohne Vermerk null. */
export function taskFlag(task, nowMs) {
  const note = claudeNote(task, nowMs);
  if (reviewNote(task) !== null) {
    const when = hasClaudeNote(task) ? formatWhen(task.claudeChangedAt, nowMs) : '';
    return { text: when ? tasksTexts.marks.flagReviewWhen({ when }) : tasksTexts.marks.flagReview, tone: 'warn',
      title: when ? tasksTexts.marks.reviewWhen({ note: REVIEW_NOTE, when }) : REVIEW_NOTE, icon: 'warn' };
  }
  return note === null ? null : { text: note, tone: 'info', title: note, icon: 'agents' }; // Zeit sichtbar auch in der Liste
}

/** Wie lange der Knopf „Hinweis kopieren“ „Kopiert“ zeigt (ms; wie „Link kopieren“). */
export const HINT_COPIED_MS = 2000;

/** Texte der Ablehnungen und des Kastens „Auftrag anpassen statt erlauben“ im Fenster. */
export const HINT_TEXTS = Object.freeze({ ...tasksTexts.hint });

const isNoteText = v => typeof v === 'string' && v.trim() !== '';

/**
 * Zeilen unter einer Ablehnung. texts = taskRulesTexts.
 * Folge: broader (nur mit broadRules ≥ 1; rules = die getrimmten Texte), covered (coveredBy ein Text; bei connector === true im selben
 * Eintrag dahinter denial.coveredConnector), sonst connector (connector === true), reason (nicht leerer Text; text = die Begründung
 * unverändert, reasonType wird nicht ausgewertet). Entschieden wird nur an Feldern und Codes, nie am Wortlaut; ohne die neuen Felder (ältere
 * Läufe, 1.4.0) und bei Unsinn []. Die Begründung ist Daten von Claude Code: nie ausgewertet, nie übersetzt, nie ins Protokoll.
 */
export function denialNotes(denial, texts) {
  const notes = [];
  if (!denial || typeof denial !== 'object' || !texts || !texts.denial) return notes;
  const D = texts.denial;
  const broad = Array.isArray(denial.broadRules) ? denial.broadRules.filter(isNoteText).map(r => r.trim()) : [];
  if (broad.length > 0) notes.push({ kind: 'broader', text: D.broader, rules: broad });
  const connector = denial.connector === true;
  if (isNoteText(denial.coveredBy)) {
    const rule = denial.coveredBy.trim();
    notes.push({ kind: 'covered', text: connector ? `${D.covered({ rule })} ${D.coveredConnector}` : D.covered({ rule }) });
  } else if (connector) {
    notes.push({ kind: 'connector', text: D.connector });
  }
  if (isNoteText(denial.reason)) notes.push({ kind: 'reason', text: denial.reason });
  return notes;
}

/** Titel der Knöpfe „Jetzt starten“, „Bearbeiten“, „Pausieren“/„Aktivieren“, „Löschen …“, „Stoppen“ im Fenster (Gründe der Sperren). */
export const TASK_ACTION_TEXTS = Object.freeze({
  noTask: tasksTexts.actions.noTask,
  noForm: tasksTexts.actions.noForm,
  // Sperrsatz und Titel des Einstiegs stehen im Textmodul des Prüf-Dialogs.
  reviewLock: taskReviewTexts.entry.lock,
  review: taskReviewTexts.entry.title,
  runNow: tasksTexts.actions.runNow({ key: tasksTexts.keys.runNow }),
  edit: tasksTexts.actions.edit,
  pause: tasksTexts.actions.pause,
  resume: tasksTexts.actions.resume,
  remove: tasksTexts.actions.remove({ key: tasksTexts.keys.remove }),
  stop: tasksTexts.actions.stop,
  notRunning: tasksTexts.actions.notRunning,
  allow: tasksTexts.actions.allow,
  noDenials: tasksTexts.actions.noDenials,
  continue: tasksTexts.actions.continue,
  continueNoSession: tasksTexts.actions.continueNoSession,
  continueRunning: tasksTexts.actions.continueRunning,
  continueLoading: tasksTexts.actions.continueLoading,
});

export function taskActions(task, { selectionKind = null, runner, hasForm = false, texts, detail = null } = {}) {
  const t = { ...TASK_ACTION_TEXTS, ...(texts && typeof texts === 'object' ? texts : {}) };
  const item = task && typeof task === 'object' ? task : null;
  const note = runnerNote(runner);
  const review = reviewNote(item) !== null;
  const form = hasForm === true;
  const entry = (enabled, title) => ({ enabled, reason: enabled ? null : title, title });
  const runs = item && Array.isArray(item.runs) ? item.runs.filter(run => run && typeof run === 'object') : [];
  const running = runs.find(run => run.state === 'running' && typeof run.runId === 'string') ?? null;
  const resume = !!item && item.active === false;
  const toReview = resume && review;
  // Fortsetzen mit Vermerk öffnet den Dialog; ohne Formular gibt es ihn nicht (Grund wie bei „Bearbeiten“).
  const pause = toReview && !form ? entry(false, t.noForm) : entry(!!item, !item ? t.noTask : !resume ? t.pause : review ? t.review : t.resume);
  pause.resume = resume;
  pause.toReview = toReview;
  pause.changedAt = selectionKind === 'task' && hasClaudeNote(item) ? item.claudeChangedAt : null;
  // Einstieg „Auftrag prüfen …“: bei Vermerk (aktiv wie pausiert); ohne Vermerk gesperrt ohne Grund (kein Knopf zu zeichnen).
  const reviewEntry = !review ? { enabled: false, reason: null, title: t.review, changedAt: null }
    : { ...entry(form, form ? t.review : t.noForm), changedAt: hasClaudeNote(item) ? item.claudeChangedAt : null };
  const stop = entry(!!running, running ? note ?? t.stop : item ? t.notRunning : t.noTask);
  stop.runId = running ? running.runId : null;
  const d = detail && typeof detail === 'object' ? detail : null;
  const denials = d && Array.isArray(d.denials) ? d.denials.filter(x => x && typeof x === 'object') : [];
  // frei bei Ablehnungen, auch ohne enge Regel – „Erlauben …“ bietet dann breitere Regeln an; gesperrt nur bei Vermerk und ohne Formular.
  const allow = denials.length === 0 ? entry(false, t.noDenials) : review ? entry(false, t.reviewLock) : !form ? entry(false, t.noForm)
    : entry(true, t.allow);
  allow.review = review;
  const ended = !!d && typeof d.ended === 'string' && d.ended !== '';
  const goOn = !d ? entry(false, t.continueLoading) : d.canContinue === true ? entry(true, t.continue)
    : entry(false, ended ? t.continueNoSession : t.continueRunning);
  return {
    runNow: entry(!!item && !review, !item ? t.noTask : review ? t.reviewLock : note ?? t.runNow),
    edit: entry(!!item && form, !form ? t.noForm : item ? t.edit : t.noTask),
    pause,
    review: reviewEntry,
    remove: entry(!!item, item ? t.remove : t.noTask),
    stop,
    allow,
    continue: goOn,
  };
}

const asSet = value => (value instanceof Set ? value : new Set(Array.isArray(value) ? value : []));

// Schlüssel der Zeilen (Regel „Schlüssel der Zeilen“ im Kopf): Helfer für taskRows, die Seite und die Zentrale.
const ROW_KEY = /^([trwm]):([0-9a-f]{8})(?::(.+))?$/;
const ROW_KINDS = Object.freeze({ t: 'task', r: 'run', w: 'waiting', m: 'more' });

/** Schlüssel der Zeile einer Aufgabe. */
export const taskKey = taskId => `t:${taskId}`;

/** Schlüssel der Zeile eines Laufs mit Kennung. */
export const runKey = (taskId, runId) => `r:${taskId}:${runId}`;

/** Schlüssel der Zeile des n-ten eingereihten Laufs (Folge der Schlange). */
export const waitingKey = (taskId, n) => `w:${taskId}:${n}`;

/** Schlüssel lesen → { kind, taskId, runId (nur Lauf), index (nur eingereiht) } oder null. */
export function parseRowKey(key) {
  const match = ROW_KEY.exec(typeof key === 'string' ? key : '');
  if (!match) return null;
  const kind = ROW_KINDS[match[1]];
  return { kind, taskId: match[2], runId: kind === 'run' ? match[3] ?? null : null,
    index: kind === 'waiting' && /^[0-9]+$/.test(match[3] ?? '') ? Number(match[3]) : null };
}

/** Zeilen der Liste: je Aufgabe ihre Zeile, aufgeklappt darunter die Läufe (bis RUNS_SHOWN, außer showAll) und „weitere“. */
export function taskRows(state, { collapsed, showAll } = {}) {
  const closed = asSet(collapsed);
  const all = asSet(showAll);
  const tasks = state && Array.isArray(state.tasks) ? state.tasks : [];
  const rows = [];
  for (const task of tasks) {
    if (!task || typeof task.id !== 'string' || task.id === '') continue;
    const id = task.id;
    const runs = (Array.isArray(task.runs) ? task.runs : []).filter(run => run && typeof run === 'object');
    const open = !closed.has(id);
    rows.push({ key: taskKey(id), kind: 'task', taskId: id, runId: null, level: 1, expanded: runs.length > 0 ? open : null, task });
    if (!open || runs.length === 0) continue;
    const everything = all.has(id);
    const shown = everything ? runs : runs.slice(0, RUNS_SHOWN);
    let waiting = 0;
    for (const run of shown) {
      if (typeof run.runId === 'string' && run.runId !== '') {
        rows.push({ key: runKey(id, run.runId), kind: 'run', taskId: id, runId: run.runId, level: 2, run, task });
      } else {
        rows.push({ key: waitingKey(id, waiting), kind: 'waiting', taskId: id, runId: null, level: 2, run, task });
        waiting++;
      }
    }
    if (runs.length > RUNS_SHOWN) {
      rows.push({ key: `m:${id}`, kind: 'more', taskId: id, runId: null, level: 2, count: everything ? 0 : runs.length - RUNS_SHOWN, task });
    }
  }
  return rows;
}

/** Text der Zeile „weitere Läufe“. */
export function moreLabel(row) {
  const count = row && isNumber(row.count) ? row.count : 0;
  if (count <= 0) return tasksTexts.more.less;
  return count === 1 ? tasksTexts.more.one : tasksTexts.more.many({ n: count });
}

/** Pfeile, Pos1 und Ende in der Liste (Baum): wählen, aufklappen, zuklappen; nichts zu tun → null. */
export function treeStep(rows, currentKey, key) {
  if (!Array.isArray(rows) || rows.length === 0) return null;
  const keys = rows.map(row => row.key);
  if (key === 'ArrowDown' || key === 'ArrowUp' || key === 'Home' || key === 'End') {
    const next = moveFocus(keys, currentKey, key);
    return next === null ? null : { select: next };
  }
  const at = keys.indexOf(currentKey);
  if (at < 0) return null;
  const row = rows[at];
  if (key === 'ArrowRight') {
    if (row.kind !== 'task' || row.expanded === null || row.expanded === undefined) return null;
    if (row.expanded === false) return { expand: row.taskId };
    const child = rows[at + 1];
    return child && child.level === 2 && child.taskId === row.taskId ? { select: child.key } : null;
  }
  if (key === 'ArrowLeft') {
    if (row.kind === 'task') return row.expanded === true ? { collapse: row.taskId } : null;
    return { select: `t:${row.taskId}` };
  }
  return null;
}

/** Was ein keydown im Fenster „Aufgaben“ bedeutet (Regeln im Kopf). ctx = { area: 'tree' | 'detail' | 'other', overlay }. */
export function tasksKeyAction(ev, ctx) {
  if (!ev || ev.type !== 'keydown' || ev.isComposing) return null;
  if (windowKeyAction(ev) === 'close') return 'close';
  const { area = 'other', overlay = false } = ctx || {};
  if (overlay) return null;
  const key = ev.key;
  const noAlt = !ev.altKey && !ev.metaKey;
  if (key === 'Enter' && ev.ctrlKey && !ev.shiftKey && noAlt) return ev.repeat ? 'swallow' : 'run-now';
  const plain = !ev.ctrlKey && !ev.shiftKey && noAlt;
  if (!plain) return null;
  if (area === 'tree') {
    if (key === 'ArrowDown' || key === 'ArrowUp' || key === 'Home' || key === 'End' || key === 'ArrowLeft' || key === 'ArrowRight') return 'step';
    if (key === 'Enter') return ev.repeat ? 'swallow' : 'open';
    if (key === 'Delete') return ev.repeat ? 'swallow' : 'delete';
    return null;
  }
  if (area === 'detail' && key === 'Escape') return 'back';
  return null;
}

/** Eigene Rückfrage vor dem Löschen (nie confirm()): nennt den Namen der Aufgabe. */
export function deleteQuestion(task) {
  const name = task ? text(task.name) : '';
  const runs = task && Array.isArray(task.runs) ? task.runs : [];
  const running = runs.some(run => run && run.state === 'running');
  return {
    title: tasksTexts.delete.title({ name }),
    text: `${tasksTexts.delete.text}${running ? tasksTexts.delete.running : ''}`,
  };
}

/** Freigabemodus einer Aufgabe in Worten; unbekannt roh. */
export function approvalLabel(approval) {
  if (typeof approval === 'string' && APPROVALS.has(approval)) return APPROVALS.get(approval);
  return approval === null || approval === undefined || approval === '' ? '' : clean(approval);
}

/** Freigabemodus eines Laufs, wie Claude ihn meldet: „Dateien ändern erlaubt (acceptEdits)“; unbekannt roh. */
export function permissionLabel(mode) {
  if (mode === null || mode === undefined || mode === '') return '';
  if (typeof mode === 'string' && MODES.has(mode)) return `${MODES.get(mode)} (${mode})`;
  return clean(mode);
}

/** Status eines MCP-Servers aus init: Symbol, Text, Ton; unbekannt roh. */
export function mcpStatusView(status) {
  const known = typeof status === 'string' ? MCP.get(status) : undefined;
  if (known) return { ...known };
  const raw = status === null || status === undefined || status === '' ? tasksTexts.mcp.unknown : clean(status);
  return { icon: 'unknown', text: raw, tone: 'idle' };
}

/** „35 MCP-Server · 3 verbunden · 6 Anmeldung nötig“ (Zahlen je Status in der Reihenfolge des ersten Auftretens). */
export function mcpSummary(servers) {
  const list = Array.isArray(servers) ? servers.filter(s => s && typeof s === 'object') : [];
  if (list.length === 0) return '';
  const counts = new Map();
  for (const server of list) {
    const label = mcpStatusView(server.status).text;
    counts.set(label, (counts.get(label) ?? 0) + 1);
  }
  return [tasksTexts.mcp.servers({ n: list.length }), ...[...counts].map(([label, n]) => `${n} ${label}`)].join(' · ');
}

/** Kopf des Details eines Laufs: Zustand, Kopfzeile (Dauer, Kosten, Modell) und Angaben (Termin, Start, Ende, Freigabe). */
export function detailHead(detail, nowMs) {
  const d = detail && typeof detail === 'object' ? detail : {};
  const view = stateOf(d.state);
  const running = d.state === 'running';
  const facts = [];
  const duration = running ? runningSince(d.started, nowMs) : formatDuration(d.durationMs);
  if (duration) facts.push({ text: duration, title: tasksTexts.facts.duration });
  const cost = formatCost(d.costUsd);
  if (cost) facts.push({ text: cost, title: tasksTexts.facts.cost, note: tasksTexts.facts.costNote }); // sichtbar, nicht nur im Tooltip
  const model = text(d.model);
  if (model) facts.push({ text: model, title: tasksTexts.facts.model });

  const meta = [];
  const F = tasksTexts.fields;
  const scheduled = formatWhen(d.scheduled, nowMs);
  if (d.catchUp === true && scheduled) meta.push([F.catchUp, scheduled]);
  else if (d.manual === true) meta.push([F.started, F.manual]);
  else if (scheduled) meta.push([F.scheduled, scheduled]);
  const started = formatWhen(d.started, nowMs);
  if (started) meta.push([F.start, started]);
  const ended = formatWhen(d.ended, nowMs);
  if (ended) meta.push([F.end, ended]);
  const permission = permissionLabel(d.permissionMode);
  if (permission) meta.push([F.permission, permission]);
  if (running && text(d.lastTool)) meta.push([F.lastTool, d.lastTool]);

  const note = text(d.detail).trim();
  return { icon: view.icon, label: view.label, tone: view.tone, facts, meta, note: note || null };
}
