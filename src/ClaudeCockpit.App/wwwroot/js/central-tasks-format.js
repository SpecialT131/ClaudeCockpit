// central-tasks-format.js – reine Regeln des Bereichs „Aufgaben“ der Zentrale
// Zweck: alles am Bereich „Aufgaben“, was ohne DOM geht: Zustand eines Laufs → Wort, Symbol und Ton der Zentrale, Umfang aus der
//        Auswahl links, Filter und ihre Zahlen, Reihenfolge nach Dringlichkeit, Aufklappen beim ersten Zeigen, Zahl und Punkt am
//        Reiter, Ausführerzeile, Leisten, leere Zustände und was eine Zeile der Liste zeigt samt ihrem Namen für Bildschirmleser.
//        central-tasks.js und central-tasks-view.js bauen daraus den Bereich; JsTests prüfen die Regeln (CentralTasksFormatTests).
// Stand: 2026-12-16

import { LOG_CLAMP_LINES, folderKey, folderName, logLines, normalizeFrame, sessionTitle } from './central-format.js';
import { formatTime } from './format.js';
import { taskReviewTexts } from './texts/task-review.js';
import { proposalPending } from './task-review-model.js';
import { taskRulesTexts } from './texts/task-rules.js';
import {
  approvalLabel, claudeNote, denialNotes, formatBudget, formatCost, formatDuration, formatWhen, mcpStatusView, mcpSummary, permissionLabel, runUnseen,
  stateLabel,
} from './tasks-format.js';

/** Symbole des Bereichs. */
export const TASK_ICONS = Object.freeze({
  area: '\uE916', active: '\uE787', paused: '\uE769', review: '\uE7BA', claude: '\uE99A', folder: '\uE8B7', all: '\uE8A9',
  session: '\uE8BD', side: '\uF57C', add: '\uE710', search: '\uE721', close: '\uE711', warn: '\uE7BA', info: '\uE946', settings: '\uE713',
  expanded: '\uE70D', collapsed: '\uE76C', more: '\uE712', unknown: '\uE9CE',
});

const look = (word, icon, tone) => Object.freeze({ word, icon, tone });

/** Zustand eines Laufs → Wort, Symbol und Ton der Zentrale (4.12; „eingereiht“ statt „wartet“, 1, Punkt 5). */
export const TASK_RUN_LOOK = Object.freeze({
  waiting: look('eingereiht', '\uE823', 'queued'),
  running: look('läuft', '\uE895', 'running'),
  done: look('fertig', '\uE930', 'done'),
  toolDenied: look('Werkzeug abgelehnt', '\uE72E', 'warn'),
  quotaExhausted: look('Kontingent erschöpft', '\uEC4A', 'warn'),
  error: look('Fehler', '\uEA39', 'error'),
  budgetLimit: look('Kostengrenze', '\uE8C7', 'warn'),
  timeLimit: look('Zeitlimit', '\uE916', 'warn'),
  stopped: look('gestoppt', '\uE71A', 'ended'),
  aborted: look('abgebrochen', '\uE9CE', 'error'),
});

/** Segmente des Filters (4.5). */
export const TASK_FILTERS = Object.freeze(['all', 'active', 'paused', 'review']);

/** Feste Texte des Bereichs. */
export const TASKS_TEXTS = Object.freeze({
  title: 'Aufgaben',
  allProjects: 'Alle Projekte',
  sessionFolder: title => `Ordner der Sitzung „${title}“`,
  side: n => `Nebeneinander, ${n} Ordner`,
  unknownFolder: 'Ordner unbekannt',
  newTask: 'Neue Aufgabe',
  newIn: name => `Neue Aufgabe im Ordner ${name}`,
  newAnywhere: 'Neue Aufgabe – den Ordner wählst du im Formular',
  newLoading: 'Die Aufgaben werden noch gelesen.',
  newUnknown: 'Ordner unbekannt.',
  filterNames: Object.freeze({ all: 'Alle', active: 'Aktiv', paused: 'Pausiert', review: 'Bitte prüfen' }),
  loading: 'Aufgaben werden gelesen …',
  nothingTitle: 'Keine Aufgabe gewählt',
  nothingText: 'Wähle in der Liste eine Aufgabe oder einen Lauf.', // stimmt nebeneinander und untereinander
  promptHit: 'im Auftrag',
  allProjectsShow: 'Alle Projekte zeigen',
  review: 'bitte prüfen',
  byClaude: 'von Claude',
  paused: 'pausiert',
  manual: 'von Hand',
});

const RUNNER_TIP = '„Jetzt starten“ und „Stoppen“ gehen als Anfrage an dieses Cockpit; die Hinweise zu den Läufen zeigt es.';
/** Leisten ohne Ausführer (4.3); dieselben Sätze trägt der Tooltip von „Jetzt starten“ und „Stoppen“ im Detail (4.6). */
const BAR_NONE = Object.freeze({ title: 'Gerade führt nichts die Aufgaben aus.',
  text: 'Ein Cockpit oder die Zentrale mit eingeschalteten Aufgaben übernimmt das innerhalb von 30 s. Bis dahin bleiben „Jetzt starten“ und „Stoppen“ ohne Wirkung.' });
const BAR_OFF = Object.freeze({ title: 'Aufgaben sind in der Zentrale ausgeschaltet.',
  text: '„tasks.enabled“ ist aus (config.json), und kein Cockpit führt Aufgaben aus. Läufe starten erst, wenn eines mit eingeschalteten Aufgaben läuft.' });
const UNKNOWN_TONE = 'unknown';
const RELATIVE = Object.freeze({ relative: true });

const isText = value => typeof value === 'string' && value !== '';
const isTask = task => !!task && typeof task === 'object' && isText(task.id);
const tasksOf = list => (Array.isArray(list) ? list.filter(isTask) : []);
const runsOf = task => (task && Array.isArray(task.runs) ? task.runs.filter(run => run && typeof run === 'object') : []);
const isActive = task => task.active !== false;
const lower = value => (typeof value === 'string' ? value.toLowerCase() : '');
const toMs = iso => {
  if (!isText(iso)) return null;
  const ms = Date.parse(iso);
  return Number.isNaN(ms) ? null : ms;
};

/**
 * Erster lesbarer Termin einer Aufgabe (nextRuns; ISO-Text) oder null – die eine Regel „nächster Termin“ für Liste, Ausführerzeile,
 * Kurzform und Fahrplan.
 */
export function nextRunOf(task) {
  return task && Array.isArray(task.nextRuns) ? task.nextRuns.find(iso => toMs(iso) !== null) ?? null : null;
}

/**
 * Ein Lauf mit Problem (4.4, 4.14): alles außer eingereiht, läuft, fertig und gestoppt – Unbekanntes zählt dazu. Die eine Regel für
 * Fahrplan, Kurzform und Punkt am Reiter.
 */
export function isProblemState(state) {
  return state !== 'done' && state !== 'stopped' && state !== 'running' && state !== 'waiting';
}

export function unseenProblem(run, task) {
  return !!run && typeof run === 'object' && runUnseen(run, task) && isProblemState(run.state);
}

/** Wort, Symbol und Ton eines Zustands; unbekannt mit dem Wert (gekürzt, ohne Steuerzeichen) in der zweiten Textfarbe. */
export function runLook(state) {
  if (typeof state === 'string' && Object.prototype.hasOwnProperty.call(TASK_RUN_LOOK, state)) return TASK_RUN_LOOK[state];
  return { word: stateLabel(state), icon: TASK_ICONS.unknown, tone: UNKNOWN_TONE };
}

// ---------- Umfang ----------

const scopeOf = (kind, fields = {}) => {
  const folders = Array.isArray(fields.folders) ? fields.folders : [];
  return { kind, folders, name: fields.name ?? null, path: fields.path ?? null, title: fields.title ?? null, count: folders.length };
};

/** Umfang der Auswahl links (Vertrag im Kopf). */
export function tasksScope(key, { sessions = [], projects = [], frame = null, remembered = null } = {}) {
  const projectList = Array.isArray(projects) ? projects.filter(p => p && typeof p === 'object') : [];
  const rows = Array.isArray(sessions) ? sessions.filter(s => s && typeof s === 'object' && isText(s.sessionId)) : [];
  const rememberedFor = k => (remembered && remembered.key === k ? remembered : null);
  if (key === 'unknown') return scopeOf('unknown', { name: TASKS_TEXTS.unknownFolder });
  if (key === 'side') {
    const folders = [];
    for (const id of normalizeFrame(frame).columns) {
      const row = rows.find(s => s.sessionId === id);
      const fk = row ? folderKey(row.cwd) : null;
      if (fk !== null && !folders.includes(fk)) folders.push(fk);
    }
    return scopeOf('side', { folders });
  }
  if (typeof key === 'string' && key.startsWith('p:') && key.length > 2) {
    const project = projectList.find(p => p.key === key) ?? (rememberedFor(key) ? rememberedFor(key).project : null);
    const fk = project && folderKey(project.cwd) !== null ? folderKey(project.cwd) : folderKey(key.slice(2));
    if (fk === null) return scopeOf('unknown', { name: TASKS_TEXTS.unknownFolder });
    const path = project && isText(project.cwd) ? project.cwd : null;
    const name = project && isText(project.name) ? project.name : folderName(path ?? key.slice(2));
    return scopeOf('folder', { folders: [fk], name, path });
  }
  if (typeof key === 'string' && key.startsWith('s:')) {
    const row = rows.find(s => `s:${s.sessionId}` === key) ?? (rememberedFor(key) ? rememberedFor(key).row : null);
    if (!row) return scopeOf('none');
    const fk = folderKey(row.cwd);
    if (fk === null) return scopeOf('unknown', { title: sessionTitle(row) });
    const project = projectList.find(p => p.key === `p:${fk}`) ?? null;
    return scopeOf('folder', { folders: [fk], name: project && isText(project.name) ? project.name : folderName(row.cwd), path: row.cwd,
      title: sessionTitle(row) });
  }
  return scopeOf('all');
}

/** Aufgaben im Umfang und die Zahl derer in Unterordnern (4.2). */
export function scopeTasks(tasks, scope) {
  const list = tasksOf(tasks);
  const kind = scope && typeof scope === 'object' ? scope.kind : 'all';
  if (kind === 'all') return { tasks: list, subfolders: 0 };
  if (kind !== 'folder' && kind !== 'side') return { tasks: [], subfolders: 0 };
  const keys = new Set(Array.isArray(scope.folders) ? scope.folders : []);
  const inScope = [];
  let subfolders = 0;
  const prefixes = [...keys].map(k => (k.endsWith('\\') ? k : `${k}\\`)); // Projekt und Nebeneinander
  for (const task of list) {
    const fk = folderKey(task.folder);
    if (fk === null) continue;
    if (keys.has(fk)) inScope.push(task);
    else if (prefixes.some(prefix => fk.startsWith(prefix))) subfolders++;
  }
  return { tasks: inScope, subfolders };
}

// ---------- Filter, Suche, Reihenfolge ----------

const FILTER_RULES = Object.freeze({
  all: () => true,
  active: task => isActive(task),
  paused: task => !isActive(task),
  review: task => task.needsReview === true,
});

/** Zahlen der Segmente (4.5): „Pausiert“ zählt die zu prüfenden mit (sie sind pausiert). */
export function filterCounts(tasks) {
  const list = tasksOf(tasks);
  return { all: list.length, active: list.filter(FILTER_RULES.active).length, paused: list.filter(FILTER_RULES.paused).length,
    review: list.filter(FILTER_RULES.review).length };
}

/** Suchtext getrimmt in Kleinschrift; '' = keine Suche. */
export function searchNeedle(query) {
  return typeof query === 'string' ? query.trim().toLowerCase() : '';
}

/** Aufgaben nach Filter und Suche (Name und Auftrag, ohne Groß-/Kleinschreibung). */
export function filterTasks(tasks, filter, query) {
  const rule = Object.prototype.hasOwnProperty.call(FILTER_RULES, filter) ? FILTER_RULES[filter] : FILTER_RULES.all;
  const needle = searchNeedle(query);
  return tasksOf(tasks).filter(task => rule(task)
    && (needle === '' || lower(task.name).includes(needle) || lower(task.prompt).includes(needle)));
}

const problemRun = (run, task) => runUnseen(run, task);
const nextMs = task => toMs(nextRunOf(task));

function rank(task) {
  if (task.needsReview === true) return 0;
  const runs = runsOf(task);
  if (runs.some(run => run.state === 'running' || run.state === 'waiting')) return 1;
  if (runs.some(run => problemRun(run, task))) return 2;
  if (isActive(task)) return nextMs(task) !== null ? 3 : 4;
  return 5;
}

const compareText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);

export function orderTasks(tasks, nowMs) {
  void nowMs;
  const list = tasksOf(tasks).map(task => ({ task, rank: rank(task), next: nextMs(task), name: lower(task.name) }));
  list.sort((a, b) => a.rank - b.rank || (a.rank === 3 ? a.next - b.next : 0) || compareText(a.name, b.name) || compareText(a.task.id, b.task.id));
  return list.map(entry => entry.task);
}

/** Beim ersten Zeigen aufgeklappt (4.5): laufender, eingereihter oder ungesehener Lauf mit Problem. */
export function openByDefault(task) {
  return runsOf(task).some(run => run.state === 'running' || run.state === 'waiting' || problemRun(run, task));
}

// ---------- Reiter, Ausführerzeile, Leisten (4.1, 4.3) ----------

/**
 * Zahl und Punkt am Reiter (4.1): Aufgaben im Umfang ohne Filter; Punkt bei „bitte prüfen“ oder einem ungesehenen Lauf mit Problem.
 */
export function tabBadge(state, scope) {
  if (!state || typeof state !== 'object' || !Array.isArray(state.tasks)) return { count: null, dot: false, label: TASKS_TEXTS.title };
  const { tasks } = scopeTasks(state.tasks, scope);
  const count = tasks.length > 0 ? tasks.length : null;
  const dot = tasks.some(task => task.needsReview === true || runsOf(task).some(run => unseenProblem(run, task)));
  const parts = [TASKS_TEXTS.title];
  if (count !== null) parts.push(String(count));
  if (dot) parts.push('es gibt Neues');
  return { count, dot, label: parts.join(', ') };
}

/** Zeit im Satz: heute „heute 17:00“, sonst wie formatWhen relativ („morgen 07:30“, „gestern 02:00“, „Mo 23.11. 07:00“). */
export function dayTime(iso, nowMs) {
  const text = formatWhen(iso, nowMs, RELATIVE);
  return /^\d{2}:\d{2}$/.test(text) ? `heute ${text}` : text;
}

/** Ausführerzeile (4.3): wer ausführt und der früheste Termin der gezeigten aktiven Aufgaben; ohne Ausführer null (Leiste). */
export function runnerView(state, tasks, nowMs) {
  if (!state || typeof state !== 'object') return null;
  const who = state.runner === 'self' ? 'Die Zentrale führt die Aufgaben aus.' : state.runner === 'other' ? 'Ein Cockpit führt die Aufgaben aus.' : null;
  if (who === null) return null;
  const list = tasksOf(tasks);
  const active = list.filter(isActive);
  let earliest = null;
  for (const task of active) {
    const at = nextRunOf(task);
    if (at !== null && (earliest === null || toMs(at) < toMs(earliest))) earliest = at;
  }
  let tail = '';
  if (earliest !== null) tail = ` Nächster Lauf ${dayTime(earliest, nowMs)}.`;
  else if (list.length > 0 && active.length === 0) tail = ' Keine Aufgabe ist eingeplant.';
  return { text: `${who}${tail}`, title: state.runner === 'other' ? RUNNER_TIP : null };
}

/** Leisten (4.3): höchstens eine zum Ausführer (none, off), die zur Aufgaben-Datei zusätzlich darunter. */
export function barsView(state) {
  if (!state || typeof state !== 'object') return [];
  const bars = [];
  if (state.runner === 'none') {
    bars.push({ id: 'none', level: 'warn', icon: TASK_ICONS.warn, title: BAR_NONE.title, text: BAR_NONE.text, lines: [], more: null, action: null });
  } else if (state.runner === 'off') {
    bars.push({ id: 'off', level: 'info', icon: TASK_ICONS.info, title: BAR_OFF.title, text: BAR_OFF.text, lines: [], more: null,
      action: { id: 'open-config', label: 'Einstellungen öffnen', icon: TASK_ICONS.settings } });
  }
  const warnings = Array.isArray(state.warnings) ? state.warnings.filter(isText) : [];
  if (warnings.length > 0) {
    bars.push({ id: 'warnings', level: 'warn', icon: TASK_ICONS.warn, title: 'Nicht alles in der Aufgaben-Datei ist lesbar.', text: '',
      lines: warnings.slice(0, 3), more: warnings.length > 3 ? `und ${warnings.length - 3} weitere` : null, action: null });
  }
  return bars;
}

// ---------- Leere Zustände (4.11) ----------

/** Bezug der Zeile „Unterordner“ nach der Zahl der Ordner. */
const FOLDERS_WORD = Object.freeze({ 2: 'dieser beiden Ordner', 3: 'dieser drei Ordner' });

export function subfolderText(n, { folders = 1 } = {}) {
  const count = Number.isInteger(folders) && folders > 1 ? folders : 1;
  const where = count === 1 ? 'dieses Ordners' : FOLDERS_WORD[count] ?? `dieser ${count} Ordner`;
  return n === 1 ? `1 Aufgabe liegt in einem Unterordner ${where}.` : `${n} Aufgaben liegen in Unterordnern ${where}.`;
}

const FILTER_EMPTY = Object.freeze({ active: 'Keine aktiven Aufgaben.', paused: 'Keine pausierten Aufgaben.', review: 'Keine Aufgabe ist zu prüfen.' });

/** Leerer Zustand des Bereichs bzw. der Liste (4.11) oder null. */
export function emptyView({ scope = null, total = 0, scoped = 0, shown = 0, filter = 'all', query = '' } = {}) {
  const kind = scope && typeof scope === 'object' ? scope.kind : 'all';
  if (kind === 'unknown' || kind === 'none') {
    return { place: 'wide', kind: 'unknown', icon: TASK_ICONS.folder, title: 'Ordner unbekannt',
      text: 'Für diese Sitzung ist kein Ordner bekannt – ihr lassen sich keine Aufgaben zuordnen.',
      action: { id: 'all-projects', label: TASKS_TEXTS.allProjectsShow, primary: false }, note: null, status: false };
  }
  if (total === 0) {
    return { place: 'wide', kind: 'none', icon: TASK_ICONS.area, title: 'Noch keine Aufgaben',
      text: 'Eine Aufgabe lässt Claude zu festen Zeiten ohne Terminal arbeiten – etwa jeden Morgen einen Bericht schreiben. Sie läuft, solange die Zentrale oder ein Cockpit offen ist.',
      action: { id: 'new', label: TASKS_TEXTS.newTask, primary: true },
      note: 'Claude kann Aufgaben auch selbst anlegen, wenn „Aufgaben für Claude freigeben (MCP)“ im Menü Einstellungen an ist.', status: false };
  }
  if (scoped === 0) {
    const side = kind === 'side';
    return { place: 'list', kind: 'scope', icon: null,
      title: side ? 'Keine Aufgaben in den Ordnern des Nebeneinanders.' : 'Keine Aufgaben in diesem Ordner.',
      text: !side && isText(scope.name) ? `„Neue Aufgabe“ legt eine an, die in ${scope.name} arbeitet.` : null,
      action: { id: 'new', label: TASKS_TEXTS.newTask, primary: false }, note: null, status: false };
  }
  if (shown > 0) return null;
  const needle = typeof query === 'string' ? query.trim() : '';
  if (needle !== '') {
    return { place: 'list', kind: 'search', icon: null, title: `Keine Aufgabe passt zu „${needle}“.`, text: null,
      action: { id: 'clear-search', label: 'Suche leeren', primary: false }, note: null, status: true };
  }
  return { place: 'list', kind: 'filter', icon: null, title: FILTER_EMPTY[filter] ?? FILTER_EMPTY.active, text: null,
    action: { id: 'filter-all', label: 'Filter: Alle', primary: false }, note: null, status: true };
}

// ---------- Zeilen der Liste (4.5, 4.12, 8) ----------

const clock = iso => {
  const ms = toMs(iso);
  if (ms === null) return '';
  return formatTime(new Date(ms));
};

const runningFor = (run, nowMs) => {
  const start = toMs(run.started);
  return start === null || typeof nowMs !== 'number' ? 'läuft' : `läuft seit ${formatDuration(Math.max(0, nowMs - start))}`;
};

/** Was eine Laufzeile zeigt (4.5): Symbol, Ton, Zeit, Wort, Kurzfassung bzw. letztes Werkzeug, Dauer, Hinweis, Punkt, Name. */
export function runRowView(run, task, nowMs) {
  const r = run && typeof run === 'object' ? run : {};
  const state = runLook(r.state);
  const running = r.state === 'running';
  const waiting = r.state === 'waiting';
  const scheduled = formatWhen(r.scheduled, nowMs, RELATIVE);
  let when = '';
  let word = state.word;
  let summary = null;
  let tool = null;
  if (running) {
    when = isText(r.started) ? clock(r.started) : ''; // nur die Startzeit, das Wort sagt „läuft seit“
    word = runningFor(r, nowMs);
    tool = isText(r.lastTool) ? r.lastTool : null;
  } else if (waiting) {
    const parts = [];
    if (r.catchUp === true && scheduled !== '') parts.push(`Nachlauf für ${scheduled}`);
    if (r.manual === true) parts.push(TASKS_TEXTS.manual);
    summary = parts.length > 0 ? parts.join(' · ') : null;
  } else {
    when = formatWhen(r.started ?? r.scheduled, nowMs, RELATIVE);
    summary = isText(r.summary) ? r.summary : null;
  }
  const duration = !running && !waiting ? formatDuration(r.durationMs) || null : null;
  const note = isText(r.detail) && r.detail.trim() !== '' ? r.detail.trim() : null;
  const unseen = runUnseen(r, task);
  const label = waiting
    ? [word, ...(summary ? summary.split(' · ') : [])].join(', ')
    : [`${word}${when && !running ? ` ${when}` : ''}`, summary, tool, duration ? `Dauer ${duration}` : null, note, unseen ? 'ungesehen' : null]
      .filter(Boolean).join(', ');
  const cost = formatCost(r.costUsd);
  const title = [state.word,
    r.catchUp === true && scheduled ? `Nachlauf für ${scheduled}` : r.manual === true ? 'Von Hand gestartet' : scheduled ? `Termin ${scheduled}` : '',
    isText(r.started) ? `Start ${formatWhen(r.started, nowMs, RELATIVE)}` : '',
    duration ? `Dauer ${duration}` : '',
    cost ? `Kosten ${cost} (Schätzung von Claude)` : ''].filter(Boolean).join('\n');
  return { icon: state.icon, tone: state.tone, running, waiting, when, word, summary, tool, duration, note, unseen, label, title };
}

/** Name einer Laufzeile für Bildschirmleser (8). */
export function runRowName(run, { nowMs, task = null } = {}) {
  return runRowView(run, task, nowMs).label;
}

/** Was eine Aufgabenzeile zeigt (4.5): Symbol und Ton, nächster Termin, Marken, Projekt, letzter Lauf (nur zugeklappt), Name. */
export function taskRowView(task, { nowMs, project = null, collapsed = false, unseen = false, needle = '' } = {}) {
  const t = task && typeof task === 'object' ? task : {};
  const review = t.needsReview === true;
  const active = t.active !== false;
  const tone = review ? 'review' : active ? 'active' : 'paused';
  const icon = review ? TASK_ICONS.review : active ? TASK_ICONS.active : TASK_ICONS.paused;
  const firstNext = nextRunOf(t);
  const next = !active ? { text: TASKS_TEXTS.paused, muted: true }
    : firstNext !== null ? { text: formatWhen(firstNext, nowMs, RELATIVE), muted: false } : { text: TASKS_TEXTS.manual, muted: true };
  const note = claudeNote(t, nowMs);
  const claudeWhen = isText(t.claudeChangedAt) ? formatWhen(t.claudeChangedAt, nowMs, RELATIVE) : '';
  const claude = note === null ? null : { text: TASKS_TEXTS.byClaude, title: note };
  const runs = runsOf(t);
  let last = null;
  if (collapsed && runs.length > 0) {
    const r = runRowView(runs[0], t, nowMs);
    last = { icon: r.icon, tone: r.tone, word: r.word, when: r.running || r.waiting ? '' : r.when, running: r.running };
  }
  const name = isText(t.name) ? t.name : '';
  const describe = isText(t.describe) ? t.describe : '';
  const label = [name, describe || null, !active ? TASKS_TEXTS.paused : firstNext !== null ? `nächster Lauf ${next.text}` : TASKS_TEXTS.manual,
    review ? TASKS_TEXTS.review : null, claude ? `${TASKS_TEXTS.byClaude}${claudeWhen ? ` ${claudeWhen}` : ''}` : null,
    isText(project) ? `Projekt ${project}` : null, last ? `letzter Lauf ${last.word}${last.when ? ` ${last.when}` : ''}` : null,
    unseen ? 'ungesehen' : null].filter(Boolean).join(', ');
  // passt der Suchtext nur im Auftrag, sagt eine Marke warum die Aufgabe da ist.
  const search = typeof needle === 'string' ? needle : '';
  const promptHit = search !== '' && !lower(name).includes(search) && lower(t.prompt).includes(search);
  return { name, describe, icon, tone, next, review, claude, project: isText(project) ? project : null, last, promptHit,
    label: promptHit ? `${label}, Treffer im Auftrag` : label, title: name };
}

/** Name einer Aufgabenzeile für Bildschirmleser (8). */
export function taskRowName(task, ctx = {}) {
  return taskRowView(task, ctx).label;
}

// ---------- Detail, Kontextmenü, Ordner-Chips des Formulars ----------

export const CENTRAL_PAGE_TEXTS = Object.freeze({
  noTask: 'Erst in der Liste eine Aufgabe wählen.',
  // Sperrsatz aus dem Textmodul des Prüf-Dialogs; reviewResume und
  // reviewShow (alte Sätze zu „Geprüft, aktivieren“) entfallen.
  reviewLock: taskReviewTexts.entry.lock,
  runNow: 'Einen Lauf jetzt einreihen (Strg+Eingabe)',
  edit: 'Aufgabe bearbeiten',
  pause: 'Pausieren: keine Läufe und kein Nachholen, bis du sie aktivierst',
  resume: 'Aktivieren: es zählt der nächste Termin',
  remove: 'Aufgabe samt ihren Läufen löschen (Entf), mit Rückfrage',
  stop: 'Den laufenden Lauf dieser Aufgabe beenden',
  notRunning: 'Kein Lauf dieser Aufgabe läuft.',
  allow: 'Vorgeschlagene Regeln prüfen, als erlaubte Werkzeuge übernehmen und einen Lauf einreihen',
  noDenials: 'Für diesen Lauf sind keine abgelehnten Werkzeuge gespeichert – es gibt keine Regel zum Übernehmen.',
  continue: 'Setzt dieses Gespräch in einem Cockpit im Rahmen fort',
  continueNoSession: 'Ohne Sitzungskennung (Lauf ohne Ergebnis) lässt sich der Lauf nicht fortsetzen.',
  continueRunning: 'Erst nach dem Ende des Laufs möglich.',
  continueLoading: 'Erst möglich, wenn der Lauf geladen ist.',
  fileLink: 'Datei-Links aus dem Ergebnis öffnet die Zentrale nicht; „Im Explorer zeigen“ zeigt den Ordner der Aufgabe.',
  selectionGone: 'Die Aufgabe gibt es nicht mehr.',
});

/** Sätze der Leisten ohne Ausführer (4.3) – auch der Tooltip von „Jetzt starten“ und „Stoppen“ (4.6, wie runnerNote im Fenster). */
const RUNNER_SENTENCES = Object.freeze({
  none: `${BAR_NONE.title} ${BAR_NONE.text}`,
  off: `${BAR_OFF.title} ${BAR_OFF.text}`,
});

const DASH = '–';
const QUEUE_TIP = 'Reiht einen weiteren Lauf ein – er startet nach dem laufenden';
const REVEAL_TIP = 'Ordner der Aufgabe im Explorer zeigen';
const BACK = Object.freeze({ title: 'Zur Aufgabe' });
const ICON = Object.freeze({ runNow: '\uE768', check: '\uE73E', stop: '\uE71A', edit: '\uE70F', reveal: '\uE838', resume: '\uE8BD', unlock: '\uE785',
  queued: '\uE823', lock: '\uE72E', quota: '\uEC4A', card: '\uE8C7', watch: '\uE916', error: '\uEA39' });

/** Status eines MCP-Servers → Symbol und Ton (4.12); das Wort kommt aus mcpStatusView (tasks-format.js). */
const MCP_LOOK = Object.freeze({
  connected: Object.freeze({ icon: '\uE73E', tone: 'done' }),
  'needs-auth': Object.freeze({ icon: '\uE7BA', tone: 'warn' }),
  failed: Object.freeze({ icon: '\uEA39', tone: 'error' }),
  pending: Object.freeze({ icon: '\uE823', tone: 'queued' }),
});

/** Eintrag einer Handlung aus taskActions (fehlt sie: frei, ohne Titel). */
const entryOf = (actions, key) => (actions && actions[key] && typeof actions[key] === 'object' ? actions[key] : { enabled: true, reason: null, title: null });
const cap = word => (isText(word) ? word.charAt(0).toUpperCase() + word.slice(1) : '');
const textOrDash = (value, f = {}) => (isText(value) ? { value, ...f } : { value: DASH, muted: true });

/** Satz des Kastens bei „bitte prüfen“, bei einem Vorschlag von Claude um „Claude schlägt n Werkzeuge vor.“ ergänzt. */
function withPending(text, task) {
  const pending = proposalPending(task, taskReviewTexts);
  return pending === null ? text : `${text} ${pending}`;
}

/**
 * Detail einer Aufgabe (4.6): { name, icon, tone, label, chips [{ state?, icon, text, tone?, title? }], callout { level, icon,
 * title, text } | null, buttons [{ act, label, icon, primary, menu, reason, title }], prompt { text, review, clamp }, facts [{ label,
 * value | rules, mono?, muted? }] }. actions = taskActions der Seite; project = Name des
 * Projekts, nur unter „Alle Projekte“ und „Nebeneinander“; runner für den Tooltip ohne Ausführer.
 */
export function taskDetailView(task, { nowMs = null, project = null, actions = null, runner = null } = {}) {
  const t = task && typeof task === 'object' ? task : {};
  const review = t.needsReview === true;
  const paused = t.active === false;
  const running = runsOf(t).some(run => run.state === 'running');
  const next = (Array.isArray(t.nextRuns) ? t.nextRuns : []).filter(iso => toMs(iso) !== null);
  const name = isText(t.name) ? t.name : '';
  const describe = isText(t.describe) ? t.describe : '';
  const tone = review ? 'review' : paused ? 'paused' : 'active';
  const icon = review ? TASK_ICONS.review : paused ? TASK_ICONS.paused : TASK_ICONS.active;
  const stateText = review ? 'Bitte prüfen' : paused ? 'Pausiert' : next.length > 0 ? `Aktiv, nächster Lauf ${dayTime(next[0], nowMs)}` : 'Aktiv, nur von Hand';
  const chips = [{ state: true, icon, text: stateText, tone }];
  if (describe) chips.push({ icon: TASK_ICONS.active, text: describe });
  if (isText(project)) chips.push({ icon: TASK_ICONS.folder, text: project, title: isText(t.folder) ? `${project} – ${t.folder}` : project });
  if (isText(t.claudeChangedAt)) {
    const when = dayTime(t.claudeChangedAt, nowMs);
    chips.push({ icon: TASK_ICONS.claude, text: when ? `von Claude · ${when}` : TASKS_TEXTS.byClaude });
  }
  let callout = null;
  if (review) {
    // Wortlaut aus dem Textmodul des Prüf-Dialogs; aktiv + Vermerk behauptet keine Pause.
    callout = { level: 'warn', icon: TASK_ICONS.review, title: taskReviewTexts.callout.title,
      text: withPending(paused ? taskReviewTexts.callout.paused : taskReviewTexts.callout.active, t) };
  } else if (paused) {
    callout = { level: 'info', icon: TASK_ICONS.paused, title: 'Pausiert',
      text: 'Keine Läufe und kein Nachholen, bis du die Aufgabe aktivierst. „Jetzt starten“ geht trotzdem.' };
  } else if (isText(t.missedNote)) {
    callout = { level: 'info', icon: ICON.queued, title: 'Termine verpasst', text: t.missedNote };
  }
  const runNowE = entryOf(actions, 'runNow');
  const editE = entryOf(actions, 'edit');
  const pauseE = entryOf(actions, 'pause');
  const stopE = entryOf(actions, 'stop');
  const runNow = { act: 'run-now', label: 'Jetzt starten', icon: ICON.runNow, primary: false, menu: false, reason: runNowE.reason,
    title: runNowE.reason ?? RUNNER_SENTENCES[runner] ?? (running ? QUEUE_TIP : runNowE.title ?? CENTRAL_PAGE_TEXTS.runNow) };
  const edit = { act: 'edit', label: 'Bearbeiten', icon: ICON.edit, primary: false, menu: false, reason: editE.reason,
    title: editE.reason ?? editE.title ?? CENTRAL_PAGE_TEXTS.edit };
  const pause = { act: 'pause', label: 'Pausieren', icon: TASK_ICONS.paused, primary: false, menu: false, reason: pauseE.reason, title: pauseE.title };
  const activate = { act: 'activate', label: 'Aktivieren', icon: ICON.check, primary: true, menu: false, reason: pauseE.reason, title: pauseE.title };
  // bei Vermerk der Einstieg in den Prüf-Dialog (primär); er gibt nie frei, sendet nichts und öffnet nur den Dialog.
  const reviewE = entryOf(actions, 'review');
  const reviewBtn = { act: 'review', label: taskReviewTexts.entry.label, icon: ICON.check, primary: true, menu: false, reason: reviewE.reason,
    title: reviewE.reason ?? reviewE.title ?? taskReviewTexts.entry.title };
  const stop = { act: 'stop', label: 'Stoppen', icon: ICON.stop, primary: false, menu: false, reason: stopE.reason,
    title: stopE.reason ?? RUNNER_SENTENCES[runner] ?? stopE.title };
  const reveal = { act: 'reveal', label: 'Im Explorer zeigen', icon: ICON.reveal, primary: false, menu: false, reason: null, title: REVEAL_TIP };
  const more = { act: 'more', label: 'Weitere Aktionen', icon: TASK_ICONS.more, primary: false, menu: true, reason: null, title: 'Weitere Aktionen' };
  let buttons;
  // läuft ein Lauf, steht „Stoppen“ vorn – auch bei pausierter oder zu prüfender Aufgabe („Jetzt starten“ geht trotzdem).
  const stopFirst = list => (running ? [stop, ...list] : list);
  // pausiert + Vermerk nur der Einstieg; aktiv + Vermerk zusätzlich „Pausieren“ an der Stelle wie in 1.4.0.
  if (paused && review) buttons = stopFirst([reviewBtn, edit, runNow, reveal, more]);
  else if (review) buttons = stopFirst([reviewBtn, edit, pause, runNow, reveal, more]);
  else if (paused) buttons = stopFirst([activate, runNow, edit, reveal, more]);
  else if (running) buttons = [stop, runNow, edit, pause, reveal, more];
  else buttons = [{ ...runNow, primary: true }, edit, pause, reveal, more];
  const prompt = isText(t.prompt) ? t.prompt : '';
  const approval = approvalLabel(t.approval);
  const tools = Array.isArray(t.allowedTools) ? t.allowedTools.filter(isText) : [];
  const facts = [
    { label: 'Takt', ...textOrDash(describe) },
    { label: 'Nächste Termine', ...textOrDash(paused ? '' : next.slice(0, 3).map(iso => dayTime(iso, nowMs)).join(' · ')) },
    { key: 'folder', label: 'Ordner', ...textOrDash(t.folder, { mono: true }) },
    { label: 'Freigabe', ...textOrDash(approval && t.approval === 'inherit' && isText(t.inheritedMode) ? `${approval} – ${t.inheritedMode}` : approval) },
    tools.length > 0 ? { label: 'Erlaubte Werkzeuge', rules: tools, mono: true } : { label: 'Erlaubte Werkzeuge', value: 'keine eigenen', muted: true },
    isText(t.model) ? { label: 'Modell', value: t.model } : { label: 'Modell', value: 'Claudes Standard', muted: true },
    isText(t.effort) ? { label: 'Effort', value: t.effort } : { label: 'Effort', value: 'Standard', muted: true },
    formatBudget(t.maxBudgetUsd) ? { label: 'Höchstkosten', value: formatBudget(t.maxBudgetUsd) } : { label: 'Höchstkosten', value: 'keine Grenze', muted: true },
    { label: 'Höchstdauer', ...textOrDash(Number.isInteger(t.maxMinutes) && t.maxMinutes > 0 ? `${t.maxMinutes} min` : '') },
    { label: 'Hinweis bei „fertig“', value: t.toastOnDone === true ? 'ja' : 'nein' },
  ];
  return { name, icon, tone, label: `Aufgabe: ${name}`, chips, callout, buttons,
    // mit Vermerk „von Claude“ nie gekürzt, wie bei „bitte prüfen“ und wie im Fenster – „gezeigt“
    // heißt der ganze Auftrag, damit changedAt aus Detail und Menü gedeckt ist.
    prompt: { text: prompt, review, clamp: !review && !isText(t.claudeChangedAt) && logLines(prompt) > LOG_CLAMP_LINES }, facts };
}

/** Kasten eines Laufs nach seinem Zustand (4.7) oder null. */
function runCallout(state, { task, denials, review, note, noRule = false, hint = false, notStarted = false, hasMessage = true }) {
  switch (state) {
    case 'toolDenied': {
      const n = denials.length;
      const what = n === 1 ? 'ein Werkzeug' : n > 1 ? `${n} Werkzeuge` : 'Werkzeuge';
      const next = review ? CENTRAL_PAGE_TEXTS.reviewLock : n === 0 ? CENTRAL_PAGE_TEXTS.noDenials
        : noRule ? (hint ? taskRulesTexts.denial.calloutNoRule : taskRulesTexts.denial.calloutNoRulePlain)
        : '„Erlauben und erneut starten …“ übernimmt die Regeln, die du dort prüfst.';
      return { level: 'warn', icon: ICON.lock, title: 'Werkzeug abgelehnt', text: `Claude durfte in diesem Lauf ${what} nicht benutzen. ${next}` };
    }
    case 'quotaExhausted':
      return { level: 'warn', icon: ICON.quota, title: 'Kontingent erschöpft', text: 'Claudes Kontingent war aufgebraucht. Die nächsten Läufe starten wie geplant.' };
    case 'budgetLimit': {
      const budget = formatBudget(task.maxBudgetUsd);
      return { level: 'warn', icon: ICON.card, title: 'Kostengrenze erreicht', text: `Claude hat den Lauf bei der Höchstgrenze${budget ? ` von ${budget}` : ''} beendet. „Bearbeiten“ an der Aufgabe ändert sie.` };
    }
    case 'timeLimit': {
      const minutes = Number.isInteger(task.maxMinutes) && task.maxMinutes > 0 ? `${task.maxMinutes} min` : 'der Höchstdauer';
      return { level: 'warn', icon: ICON.watch, title: 'Zeitlimit erreicht', text: `Der Lauf wurde nach ${minutes} beendet. „Bearbeiten“ an der Aufgabe ändert die Höchstdauer.` };
    }
    case 'error': {
      if (notStarted) {
        // Lauf ohne Prozess: der Host nennt den Grund in detail; ohne Grund ein fester Satz.
        const why = note ? (/[.!?]$/.test(note) ? note : `${note}.`) : 'Claude ließ sich für diesen Lauf nicht starten.';
        return { level: 'error', icon: ICON.error, title: 'Nicht gestartet', text: `${why} Die nächsten Läufe starten wie geplant.` };
      }
      return { level: 'error', icon: ICON.error, title: 'Fehler', text: hasMessage
        ? 'Der Lauf endete mit einem Fehler – die Meldung steht unten.' : 'Der Lauf endete mit einem Fehler; Claude hat keine Meldung hinterlassen.' };
    }
    case 'aborted':
      return { level: 'error', icon: TASK_ICONS.unknown, title: 'Abgebrochen', text: 'Der Lauf endete ohne Ergebnis, etwa weil das Cockpit oder Windows beendet wurde.' };
    case 'stopped':
      return { level: 'info', icon: ICON.stop, title: 'Gestoppt', text: `Du hast den Lauf gestoppt.${note ? ` (${note})` : ''}` };
    default:
      return null;
  }
}

/**
 * Detail eines Laufs (4.7) aus dem Detail des Hosts (task-run-detail): { back { label, title }, icon, tone, spin, title, label, chips,
 * callout, buttons, figures [{ label, value, sub }], facts, denials [{ tool, detail, command, rules, folderChange, suggestion, notes? }], folderHint, errorText, claudeError, result
 * { state: 'running' | 'empty' | 'text', text }, mcp { summary, items [{ icon, tone, name, word }] } | null, lock }. run = Zeile
 * des Laufs in der Liste (laufend: letztes Werkzeug von dort); lock = der Kasten trägt die Sperre „bitte prüfen“ statt „Erlauben …“.
 */
export function runDetailView({ task = null, run = null, detail = null, actions = null, nowMs = null, runner = null } = {}) {
  const t = task && typeof task === 'object' ? task : {};
  const listRun = run && typeof run === 'object' ? run : null;
  const d = detail && typeof detail === 'object' ? detail : listRun ?? {};
  const look = runLook(d.state);
  const running = d.state === 'running';
  const review = t.needsReview === true;
  const name = isText(t.name) ? t.name : '';
  const started = isText(d.started) ? d.started : null;
  // auch laufend der Start wie bei beendeten Läufen (kein Sprung des Titels beim Ende); die Dauer trägt der Chip.
  const when = dayTime(started ?? d.scheduled, nowMs);
  const ended = isText(d.ended) ? clock(d.ended) : '';
  const stateText = running ? cap(runningFor(d, nowMs)) : d.state === 'waiting' ? 'Eingereiht' : `${cap(look.word)}${ended ? ` um ${ended}` : ''}`;
  const scheduled = isText(d.scheduled) ? dayTime(d.scheduled, nowMs) : '';
  const cause = d.catchUp === true && scheduled ? `Nachlauf für ${scheduled}` : d.manual === true ? 'Von Hand gestartet' : scheduled ? `Termin ${scheduled}` : null;
  const chips = [{ state: true, icon: look.icon, text: stateText, tone: look.tone, spin: running }];
  if (cause) chips.push({ icon: TASK_ICONS.active, text: cause });
  const rawDenials = (Array.isArray(d.denials) ? d.denials : []).filter(x => x && typeof x === 'object');
  // cd-Hinweis: rules immer Liste – aus rules (nur nicht leere Texte), sonst [suggestion] oder leer (ältere Form).
  const denials = rawDenials.map(x => {
    const suggestion = isText(x.suggestion) ? x.suggestion : null;
    const notes = denialNotes(x, taskRulesTexts); // Schlüssel nur mit Einträgen (ältere Läufe: Form wie in 1.4.0)
    return { tool: String(x.tool ?? ''), detail: isText(x.detail) ? x.detail : null, command: isText(x.command) ? x.command : null,
      rules: Array.isArray(x.rules) ? x.rules.filter(isText) : suggestion ? [suggestion] : [], folderChange: x.folderChange === true, suggestion,
      ...(notes.length > 0 ? { notes } : {}) };
  });
  const folderHint = isText(d.folderHint) ? d.folderHint : null;
  // Wie taskActions (tasks-format.js): „keine Regel“ nur, wenn jede Ablehnung eine Liste ohne Eintrag trägt; ohne Liste zählt wie bisher als Regel.
  const noRule = rawDenials.length > 0 && !rawDenials.some(x => (Array.isArray(x.rules) ? x.rules.some(isText) : true));
  const note = isText(d.detail) && d.detail.trim() !== '' ? d.detail.trim() : null;
  // notStarted fehlt bei älteren Hosts und zählt dann wie false; „Meldung“ = errorText oder claudeError.
  const notStarted = d.notStarted === true;
  const hasMessage = (isText(d.errorText) && d.errorText.trim() !== '') || (isText(d.claudeError) && d.claudeError.trim() !== '');
  const base = runCallout(d.state, { task: t, denials, review, note, noRule, hint: folderHint !== null, notStarted, hasMessage });
  // bei „bitte prüfen“ führt der Kasten zum Auftrag (wie „Auftrag prüfen“ im Menü, 4.10).
  const callout = base && review ? { ...base, action: { act: 'review', label: taskReviewTexts.entry.label } } : base;
  const contE = entryOf(actions, 'continue');
  const allowE = entryOf(actions, 'allow');
  const stopE = entryOf(actions, 'stop');
  const goOn = { act: 'continue', label: 'Im Gespräch fortsetzen', icon: ICON.resume, primary: false, menu: false, reason: contE.reason,
    title: contE.reason ?? contE.title ?? CENTRAL_PAGE_TEXTS.continue };
  const allow = { act: 'allow', label: 'Erlauben und erneut starten …', icon: ICON.unlock, primary: true, menu: false, reason: allowE.reason,
    title: allowE.reason ?? allowE.title ?? CENTRAL_PAGE_TEXTS.allow };
  const stop = { act: 'stop', label: 'Stoppen', icon: ICON.stop, primary: false, menu: false, reason: stopE.reason,
    title: stopE.reason ?? RUNNER_SENTENCES[runner] ?? stopE.title };
  const reveal = { act: 'reveal', label: 'Im Explorer zeigen', icon: ICON.reveal, primary: false, menu: false, reason: null, title: REVEAL_TIP };
  const denied = denials.length > 0 || d.state === 'toolDenied';
  let buttons;
  if (running) buttons = [stop, goOn];
  else if (denied && !review) buttons = [allow, goOn, reveal];
  else buttons = [{ ...goOn, primary: !review && goOn.reason === null }, reveal]; // bei „bitte prüfen“ keine gefüllte Hauptaktion
  const start = toMs(d.started);
  const duration = running ? (start !== null && typeof nowMs === 'number' ? formatDuration(Math.max(0, nowMs - start)) : '') : formatDuration(d.durationMs);
  const figures = [
    { label: 'Dauer', value: duration || DASH, sub: running ? 'läuft' : '' },
    { label: 'Kosten', value: formatCost(d.costUsd) || DASH, sub: formatCost(d.costUsd) ? 'Schätzung von Claude' : '' },
    { label: 'Modell', value: isText(d.model) ? d.model : DASH, sub: permissionLabel(d.permissionMode) || '', text: true }, // Text, keine Zahl
  ];
  const lastTool = listRun && listRun.state === 'running' && isText(listRun.lastTool) ? listRun.lastTool : d.lastTool;
  const facts = [
    { label: 'Start', ...textOrDash(started ? dayTime(started, nowMs) : '') },
    { label: 'Ende', ...textOrDash(running || !isText(d.ended) ? '' : dayTime(d.ended, nowMs)) },
    { label: 'Freigabe', ...textOrDash(permissionLabel(d.permissionMode)) },
  ];
  if (running) facts.push({ key: 'lastTool', label: 'Letztes Werkzeug', ...textOrDash(lastTool), mono: true });
  const text = isText(d.resultText) && d.resultText.trim() !== '' ? d.resultText : '';
  const result = running ? { state: 'running', text: '' } : text ? { state: 'text', text } : { state: 'empty', text: '' };
  const servers = (Array.isArray(d.mcpServers) ? d.mcpServers : []).filter(s => s && typeof s === 'object');
  const mcp = servers.length === 0 ? null : {
    summary: mcpSummary(servers),
    items: servers.map(s => {
      const known = typeof s.status === 'string' && Object.prototype.hasOwnProperty.call(MCP_LOOK, s.status) ? MCP_LOOK[s.status] : null;
      return { icon: known ? known.icon : TASK_ICONS.unknown, tone: known ? known.tone : UNKNOWN_TONE, name: String(s.name ?? ''), word: mcpStatusView(s.status).text };
    }),
  };
  const textOf = value => (isText(value) && value.trim() !== '' ? value : null);
  return { back: { label: name, title: BACK.title }, icon: look.icon, tone: look.tone, spin: running, title: when ? `Lauf ${when}` : 'Lauf',
    label: `Lauf: ${name}${when ? `, ${when}` : ''}`, chips, callout, buttons, figures, facts, denials, folderHint, errorText: textOf(d.errorText),
    claudeError: textOf(d.claudeError), result, mcp, lock: review && denied };
}

/** Detail eines eingereihten Laufs (4.7, Punkt 9): Kopf, Chip, Satz und der Termin bzw. Nachlauf bzw. „von Hand“. */
export function waitingDetailView(task, run, nowMs) {
  const t = task && typeof task === 'object' ? task : {};
  const r = run && typeof run === 'object' ? run : {};
  const name = isText(t.name) ? t.name : '';
  const scheduled = isText(r.scheduled) ? dayTime(r.scheduled, nowMs) : '';
  const catchUp = r.catchUp === true && scheduled !== '';
  const title = catchUp ? `Eingereiht · Nachlauf für ${scheduled}` : r.manual === true ? `Eingereiht · ${TASKS_TEXTS.manual}` : scheduled ? `Eingereiht · ${scheduled}` : 'Eingereiht';
  const facts = catchUp ? [{ label: 'Nachlauf für', value: scheduled }] : r.manual === true ? [{ label: 'Gestartet', value: TASKS_TEXTS.manual }]
    : scheduled ? [{ label: 'Termin', value: scheduled }] : [];
  const view = { back: { label: name, title: BACK.title }, icon: ICON.queued, tone: 'queued', title, label: `Eingereihter Lauf: ${name}`,
    chips: [{ state: true, icon: ICON.queued, text: 'Eingereiht', tone: 'queued' }],
    text: 'Der Lauf steht in der Schlange; es läuft immer nur ein Lauf auf einmal.', facts };
  // bei Vermerk ein Kasten mit dem Textknopf zum Prüf-Dialog; ohne Vermerk bleibt die Form wie in 1.4.0 (kein Schlüssel).
  if (t.needsReview === true) {
    view.callout = { level: 'warn', icon: TASK_ICONS.review, title: taskReviewTexts.callout.title,
      text: withPending(t.active === false ? taskReviewTexts.callout.paused : taskReviewTexts.callout.active, t),
      action: { act: 'review', label: taskReviewTexts.entry.label } };
  }
  return view;
}

/**
 * Kontextmenü einer Aufgabe (4.10): „Jetzt starten“ (Strg+Eingabe; bei „bitte prüfen“ gesperrt), „Bearbeiten“, „Pausieren“ bzw.
 * „Aktivieren“ – bei „bitte prüfen“ statt dessen „Auftrag prüfen …“ (gibt nie frei; aktiv bleibt „Pausieren“ dahinter) –, „Im Explorer zeigen“, „Löschen …“ (Entf).
 * Einträge für createContextMenu; gesperrte bleiben sichtbar (disabled, Grund als title).
 */
export function taskMenuItems(task, actions) {
  const t = task && typeof task === 'object' ? task : {};
  const item = (id, label, entry, extra = {}) => ({ id, label, ...extra, disabled: !!entry && entry.enabled === false,
    ...(entry && entry.enabled === false && isText(entry.reason) ? { title: entry.reason } : {}) });
  const review = t.needsReview === true;
  // bei Vermerk „Auftrag prüfen …“ (kein „Aktivieren“); aktiv + Vermerk bleibt „Pausieren“ dahinter.
  const toggle = review ? [item('review', taskReviewTexts.entry.label, entryOf(actions, 'review')),
    ...(t.active === false ? [] : [item('pause', 'Pausieren', entryOf(actions, 'pause'))])]
    : [t.active === false ? item('activate', 'Aktivieren', entryOf(actions, 'pause')) : item('pause', 'Pausieren', entryOf(actions, 'pause'))];
  return [
    item('run-now', 'Jetzt starten', entryOf(actions, 'runNow'), { hint: 'Strg+Eingabe', shortcut: 'Control+Enter' }),
    item('edit', 'Bearbeiten', entryOf(actions, 'edit')),
    ...toggle,
    { kind: 'separator' },
    item('reveal', 'Im Explorer zeigen', null),
    { kind: 'separator' },
    item('remove', 'Löschen …', entryOf(actions, 'remove'), { hint: 'Entf', shortcut: 'Delete' }),
  ];
}

/**
 * Kontextmenü eines Laufs (4.10): „Im Gespräch fortsetzen“ (gesperrt mit Grund), „Erlauben und erneut starten …“ (nur bei
 * Ablehnungen, nicht bei „bitte prüfen“), „Stoppen“ (nur laufend), „Zur Aufgabe“; eingereiht nur „Zur Aufgabe“. selected = der Lauf
 * ist gewählt und actions stammen aus seinem Detail; sonst gilt, was die Liste weiß (laufend: gesperrt; beendet: frei, die Seite
 * lädt das Detail und entscheidet dann nach seiner Regel).
 */
export function runMenuItems(run, task, { actions = null, selected = false } = {}) {
  const r = run && typeof run === 'object' ? run : {};
  const toTask = { id: 'to-task', label: BACK.title, disabled: false };
  if (r.state === 'waiting' || !isText(r.runId)) return [toTask];
  const t = task && typeof task === 'object' ? task : {};
  const known = selected === true && actions && actions.continue && typeof actions.continue === 'object' ? actions.continue : null;
  const goOn = known ?? (r.state === 'running' ? { enabled: false, reason: CENTRAL_PAGE_TEXTS.continueRunning } : { enabled: true, reason: null });
  const items = [{ id: 'continue', label: 'Im Gespräch fortsetzen', disabled: goOn.enabled === false, ...(goOn.enabled === false && isText(goOn.reason) ? { title: goOn.reason } : {}) }];
  const allowE = selected === true ? entryOf(actions, 'allow') : null;
  if (t.needsReview !== true && (r.state === 'toolDenied' || (allowE && allowE.enabled === true))) {
    const locked = !!allowE && allowE.enabled === false;
    items.push({ id: 'allow', label: 'Erlauben und erneut starten …', disabled: locked, ...(locked && isText(allowE.reason) ? { title: allowE.reason } : {}) });
  }
  if (r.state === 'running') items.push({ id: 'stop', label: 'Stoppen', disabled: false });
  items.push({ kind: 'separator' }, toTask);
  return items;
}

/**
 * Ordner-Chips des Formulars in der Zentrale (4.8): zuerst die Projekte des Bands (die fünf zuletzt aktiven; im Nebeneinander statt
 * dessen die Ordner der Spalten), dann die Ordner anderer Aufgaben (höchstens fünf) – ohne Doppel (folderKey). → [{ label, folder }]
 * für api.folderChips von task-form.js; projects aus dem Band (lastMs), columns [{ cwd, name }].
 */
export function formFolderChips(state, { projects = [], columns = [] } = {}) {
  const out = [];
  const seen = new Set();
  const add = (folder, label) => {
    const fk = folderKey(folder);
    if (fk === null || seen.has(fk)) return false;
    seen.add(fk);
    out.push({ label: isText(label) ? label : folderName(folder), folder });
    return true;
  };
  const side = (Array.isArray(columns) ? columns : []).filter(c => c && isText(c.cwd));
  if (side.length > 0) {
    for (const c of side) add(c.cwd, c.name);
  } else {
    const recent = (Array.isArray(projects) ? projects : []).filter(p => p && p.unknown !== true && isText(p.cwd))
      .map((p, i) => ({ p, i, ms: Number.isFinite(p.lastMs) ? p.lastMs : -Infinity }))
      .sort((a, b) => b.ms - a.ms || a.i - b.i).slice(0, 5);
    for (const { p } of recent) add(p.cwd, p.name);
  }
  let others = 0;
  for (const task of tasksOf(state && typeof state === 'object' ? state.tasks : null)) {
    if (others >= 5) break;
    if (add(task.folder, null)) others++;
  }
  return out;
}

// ---------- Kurzform auf den Projektseiten ----------

/** Satz der Kurzform, wenn der Umfang Aufgaben hat, aber keine Zeile (Mockup; Wortlaut der Ausführerzeile 4.3). */
const DIGEST_NONE = 'Keine Aufgabe ist eingeplant.';

/**
 * Kurzform „Aufgaben“ (Vertrag im Kopf): höchstens drei Zeilen in fester Folge – zu prüfen, mit neuem Problem, nächster Lauf –, null
 * ohne Stand und ohne Aufgaben im Umfang. Rein; die Zeit des nächsten Laufs wie die Ausführerzeile (dayTime).
 */
export function tasksDigest(state, scope, nowMs) {
  if (!state || typeof state !== 'object' || !Array.isArray(state.tasks)) return null;
  const { tasks } = scopeTasks(state.tasks, scope);
  if (tasks.length === 0) return null;
  const rows = [];
  const review = tasks.filter(task => task.needsReview === true).length;
  if (review > 0) rows.push({ id: 'review', icon: TASK_ICONS.review, tone: 'warn', text: `${review} zu prüfen` });
  // „mit neuem Problem“: Aufgaben mit einem ungesehenen Lauf mit Problem – dieselbe Regel wie der Punkt am Reiter
  // (unseenProblem); Symbol und Ton des jüngsten dieser Läufe.
  let problems = 0;
  let newest = null;
  let newestMs = null;
  for (const task of tasks) {
    const found = runsOf(task).filter(run => unseenProblem(run, task));
    if (found.length === 0) continue;
    problems++;
    for (const run of found) {
      const ms = toMs(run.started);
      if (newest === null || (ms !== null && (newestMs === null || ms > newestMs))) {
        newest = run;
        newestMs = ms;
      }
    }
  }
  if (problems > 0) {
    const shown = runLook(newest.state);
    rows.push({ id: 'problem', icon: shown.icon, tone: shown.tone, text: `${problems} mit neuem Problem` });
  }
  // Nächster Lauf: frühester erster Termin der aktiven Aufgaben (nextRunOf); Gleichstand nach Name ohne Groß-/Kleinschreibung, dann id.
  const next = tasks.filter(isActive)
    .map(task => ({ task, iso: nextRunOf(task) }))
    .filter(entry => entry.iso !== null)
    .map(entry => ({ ...entry, ms: toMs(entry.iso), name: lower(entry.task.name) }))
    .sort((a, b) => a.ms - b.ms || compareText(a.name, b.name) || compareText(a.task.id, b.task.id))[0] ?? null;
  if (next) {
    const name = isText(next.task.name) ? `: ${next.task.name}` : '';
    rows.push({ id: 'next', icon: TASK_ICONS.active, tone: 'accent', text: `Nächster Lauf ${dayTime(next.iso, nowMs)}${name}` });
  }
  // auch der Satz ohne Zeile trägt den Kalender, leise (dritte Textfarbe), damit die Karte dieselbe Zeilenform behält.
  if (rows.length === 0) rows.push({ id: 'none', icon: TASK_ICONS.active, tone: 'muted', text: DIGEST_NONE });
  return { rows };
}
