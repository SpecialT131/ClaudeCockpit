// central-runs.js – Läufe automatischer Aufgaben für die Liste der Zentrale (Gruppe „Aufgaben“; reine Funktionen)
// Zweck: Führt die Läufe aus central-task-runs (Host: HostMessages.CentralTaskRuns) mit den Sitzungszeilen aus central-state und
//        den Aufgaben aus tasks-state zusammen, filtert, sortiert und beschriftet sie. Ohne DOM, ohne Bridge, ohne
//        eigene Uhr: „jetzt“ (ms) und die Zeitzone (tz, Funktion ms → Abstand zu UTC in Minuten, sonst Zeitzone der Engine) kommen
//        als Argumente.
// Stand: 2026-12-07
import { folderKey, formatState, inPeriod, projectName } from './central-format.js';
import { formatDateShort, formatDayMonth, formatTime, weekdayShort } from './format.js';
import { runLook, unseenProblem } from './central-tasks-format.js';
import { formatDuration } from './tasks-format.js';
import { centralListTexts } from './texts/central-list.js';

/** Läufe je Gruppe, bevor „‹n› weitere zeigen“ steht (4.2; laufende und im Cockpit offene Läufe zählen nicht dazu). */
export const TASK_RUN_LIMIT = 5;

/** Schlüssel der Gruppe „Aufgaben“ im Modus „Nach Zeit“ (4.6). */
export const TASK_RUNS_TIME_KEY = 't:*';

const R = centralListTexts.runs;
export const RUNS_TEXTS = Object.freeze({
  group: R.group,
  groupTitle: R.groupTitle,
  markCockpit: R.markCockpit,
  moreRuns: n => R.moreRuns({ n }),
  fewerRuns: R.fewerRuns,
  chip: R.chip,
  runningBox: R.runningBox,
  runningBoxHint: R.runningBoxHint,
  problemBox: R.problemBox,
  actionContinue: R.actionContinue,
  actionFront: centralListTexts.side.frontAction,
  actionTask: R.actionTask,
  actionExplorer: R.actionExplorer,
  actionCopyId: R.actionCopyId,
  lockedNotEnded: R.lockedNotEnded,
  lockedGone: R.lockedGone,
  lockedNoTerminal: R.lockedNoTerminal,
  unreadable: R.unreadable,
  retry: R.retry,
  noMatch: query => R.noMatch({ query }),
  onlyRuns: R.onlyRuns,
  onlyRunsHint: R.onlyRunsHint,
  expandedStatus: R.expandedStatus,
  collapsedStatus: R.collapsedStatus,
  waitingTitle: n => R.waitingTitle({ n }),
  problemsTitle: n => R.problemsTitle({ n }),
  runningTitle: n => R.runningTitle({ n }),
});

const DAY_MS = 24 * 60 * 60 * 1000;
const isText = value => typeof value === 'string' && value !== '';
const lower = value => (isText(value) ? value.toLowerCase() : '');
const msOf = iso => {
  if (!isText(iso)) return null;
  const ms = Date.parse(iso);
  return Number.isNaN(ms) ? null : ms;
};

/** Schlüssel der Gruppe eines Projekts: „t:“ und Ordnerschlüssel, ohne Ordner „t:unknown“. */
export function taskGroupKey(folder) {
  const key = folderKey(folder);
  return key === null ? 't:unknown' : `t:${key}`;
}

/** Schlüssel eines Laufs in der Liste. */
export function taskRunKey(sessionId) {
  return `r:${sessionId}`;
}

// ---------- Zusammenführen ----------

/**
 * Läufe + Sitzungen + Aufgaben → { sessions ohne die Kennungen der Läufe, runs: RunView[] }.
 * tasks = null/undefined: tasks-state fehlt noch (gespeicherter Name, nie „gibt es nicht mehr“).
 */
export function mergeTaskRuns({ sessions, runs, tasks } = {}) {
  const sessionList = Array.isArray(sessions) ? sessions : [];
  const taskList = Array.isArray(tasks) ? tasks : null;
  const taskById = new Map();
  for (const t of taskList ?? []) if (t && typeof t === 'object' && isText(t.id)) taskById.set(t.id, t);

  // Sitzungszeilen im Cockpit einmal nach Kennung.
  const liveById = new Map();
  for (const s of sessionList) {
    if (s && s.open === 'inCockpit' && isText(s.sessionId) && !liveById.has(lower(s.sessionId))) liveById.set(lower(s.sessionId), s);
  }

  const seenIds = new Set();
  const views = [];
  for (const r of Array.isArray(runs) ? runs : []) {
    if (!r || typeof r !== 'object' || !isText(r.sessionId)) continue;
    const id = lower(r.sessionId);
    if (seenIds.has(id)) continue;
    seenIds.add(id);
    const task = taskById.get(r.taskId) ?? null;
    const own = task && Array.isArray(task.runs) ? task.runs.find(x => x && x.runId === r.runId) ?? null : null;
    const state = own && isText(own.state) ? own.state : r.state;
    const seen = own && typeof own.seen === 'boolean' ? own.seen : r.seen;
    const live = liveById.get(id) ?? null;
    const startedMs = msOf(r.started);
    const endedMs = msOf(r.ended);
    const word = live ? formatState(live) : null;
    const base = word ? { word: word.label, icon: word.icon, cls: `wb-st--${word.cls}` } : (() => {
      const l = runLook(state);
      return { word: l.word, icon: l.icon, cls: `wb-st--${l.tone}` };
    })();
    const spin = live ? live.state === 'working' : state === 'running';
    views.push({
      key: taskRunKey(r.sessionId),
      sessionId: r.sessionId,
      taskId: r.taskId,
      runId: r.runId,
      name: task && isText(task.name) ? task.name : (r.name ?? ''),
      taskGone: taskList !== null && task === null,
      folder: r.folder ?? null,
      started: r.started,
      ended: r.ended ?? null,
      state,
      seen,
      unseenProblem: unseenProblem({ state, seen }, task),
      costUsd: own && typeof own.costUsd === 'number' ? own.costUsd : (r.costUsd ?? null),
      durationMs: own && typeof own.durationMs === 'number' ? own.durationMs : (startedMs !== null && endedMs !== null ? Math.max(0, endedMs - startedMs) : null),
      summary: own && isText(own.summary) ? own.summary : null,
      live,
      open: live ? live.open : 'notOpen',
      waiting: !!live && live.state === 'waiting',
      look: { word: base.word, icon: base.icon, cls: base.cls, spin },
    });
  }
  return { sessions: sessionList.filter(s => !(s && seenIds.has(lower(s.sessionId)))), runs: views };
}

// ---------- Filter, Folge, Kopf ----------

const isRunning = view => view.look.spin === true;

/** Zeitraum nach Start (laufende und im Cockpit offene immer), „Nur aktive“, Suche in Name, Projektname und Zustandswort. */
export function filterTaskRuns(runs, filter, now, tz, names) {
  const { query = '', period = 'all', onlyActive = false } = filter && typeof filter === 'object' ? filter : {};
  const needle = typeof query === 'string' ? query.trim().toLowerCase() : '';
  return (Array.isArray(runs) ? runs : []).filter(view => {
    const active = isRunning(view) || view.open === 'inCockpit';
    if (onlyActive === true && !active) return false;
    if (!active && !inPeriod(view.started, period, now, tz)) return false;
    if (needle === '') return true;
    return lower(view.name).includes(needle)
      || projectName(view.folder, names).toLowerCase().includes(needle)
      || lower(view.look.word).includes(needle);
  });
}

/** Laufende zuerst, dann nach Start, neueste oben (neue Reihenfolge, die Eingabe bleibt). */
export function sortTaskRuns(runs) {
  const rank = view => (isRunning(view) ? 0 : 1);
  return [...(Array.isArray(runs) ? runs : [])].sort((a, b) =>
    rank(a) - rank(b) || (msOf(b.started) ?? 0) - (msOf(a.started) ?? 0) || (a.key < b.key ? -1 : a.key > b.key ? 1 : 0));
}

/** Kopf der Gruppe: Zahl, wartende (fortgesetzte), ungesehene Probleme, laufende. */
export function runGroupHead(runs) {
  const list = Array.isArray(runs) ? runs : [];
  return {
    count: list.length,
    waiting: list.filter(v => v.waiting === true).length,
    problems: list.filter(v => v.unseenProblem === true).length,
    running: list.filter(isRunning).length,
  };
}

// ---------- Zeiten ----------

function localParts(ms, tz) {
  const minutes = typeof tz === 'function' ? Number(tz(ms)) : new Date(ms).getTimezoneOffset();
  const shifted = ms - (Number.isFinite(minutes) ? minutes : 0) * 60 * 1000;
  const d = new Date(shifted);
  return { year: d.getUTCFullYear(), month: d.getUTCMonth() + 1, day: d.getUTCDate(), weekday: d.getUTCDay(),
    hour: d.getUTCHours(), minute: d.getUTCMinutes(), dayNumber: Math.floor(shifted / DAY_MS) };
}

/** „02:00“ heute, „Gestern 02:00“, „Mi 02:00“ innerhalb von sieben Tagen, sonst „17.11. 02:00“ (anderes Jahr „17.11.25 02:00“). */
export function runWhen(iso, now, tz) {
  const ms = msOf(iso);
  if (ms === null || !Number.isFinite(now)) return '';
  const p = localParts(ms, tz);
  const n = localParts(now, tz);
  const when = { getFullYear: () => p.year, getMonth: () => p.month - 1, getDate: () => p.day, getDay: () => p.weekday, getHours: () => p.hour, getMinutes: () => p.minute };
  const clock = formatTime(when);
  const days = n.dayNumber - p.dayNumber;
  if (days === 0) return clock;
  if (days === 1) return R.yesterdayAt({ clock });
  if (days >= 2 && days < 7) return `${weekdayShort(when)} ${clock}`;
  return p.year === n.year ? `${formatDayMonth(when)} ${clock}` : `${formatDateShort(when)} ${clock}`;
}

/** „3:12“, ab einer Stunde „1:02:05“. */
export function runningFor(startedIso, nowMs) {
  const start = msOf(startedIso);
  if (start === null || !Number.isFinite(nowMs)) return '';
  return formatDuration(Math.max(0, nowMs - start));
}

// ---------- Beschriftungen ----------

/** Zeile 2: Zustandswort, laufend „läuft seit 3:12“. */
export function runLine2(view, now) {
  if (view.look.spin !== true) return view.look.word;
  const since = runningFor(view.started, now);
  return since === '' ? view.look.word : R.since({ word: view.look.word, since });
}

/** Name der Gruppenzeile für Bildschirmleser. */
export function groupAriaLabel(head, expanded) {
  const h = head && typeof head === 'object' ? head : {};
  const parts = [R.group, R.runCount({ n: h.count ?? 0 })];
  if (h.waiting > 0) parts.push(RUNS_TEXTS.waitingTitle(h.waiting));
  if (h.problems > 0) parts.push(RUNS_TEXTS.problemsTitle(h.problems));
  if (h.running > 0) parts.push(RUNS_TEXTS.runningTitle(h.running));
  parts.push(expanded ? R.expanded : R.collapsed);
  return parts.join(', ');
}

export function runAriaLabel(view, projectText, now, tz) {
  const parts = [R.task, view.name, view.look.word, runWhen(view.started, now, tz)];
  if (isText(projectText)) parts.push(centralListTexts.list.project({ name: projectText }));
  if (view.unseenProblem) parts.push(R.unseen);
  if (view.open === 'inCockpit') parts.push(R.openInCockpit);
  return parts.filter(isText).join(', ');
}
