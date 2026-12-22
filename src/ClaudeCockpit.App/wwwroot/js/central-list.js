// central-list.js – Liste links der Zentrale: Baum der Projekte und Sitzungen
// Zweck: zeichnet und bedient die Liste im Band der Zentrale:
//        „Alle Projekte“, „Nach Projekt“ (Projekte aufklappbar, darunter ihre Sitzungen, höchstens 5 und „n weitere
//        zeigen“, „Ordner unbekannt“ am Ende) und „Nach Zeit“ (Tagesgruppen, das Projekt in der Zeile). Die Daten kommen
//        aus central-state (sessions, folders, selected), Filter und Ansicht von der Seite. Aufbereitung in
//        central-format.js.
// Stand: 2026-12-22

import { dropAttr, el, moveFocus, onPress, placeInOrder, scrollWithin, setAttr, setClass, setHidden, setText } from './dom.js';
import { attachListMenu } from './context-menu.js';
import { branchIcon } from './icons.js';
import {
  CENTRAL_ICONS, contextView, filterCentralRows, filterFolders, folderKey, folderName, formatState, frameLage, groupByProject, groupByTime,
  isActiveRow, rowTime, sessionTitle, sideView, whenText,
} from './central-format.js';
import { knownRuns, projectVisibility } from './central-hidden.js';
import { ANNOUNCE_MS, makeLageMark } from './central-side.js';
import { centralListTexts as T } from './texts/central-list.js';
import {
  RUNS_TEXTS, TASK_RUN_LIMIT, TASK_RUNS_TIME_KEY, filterTaskRuns, groupAriaLabel, mergeTaskRuns, runAriaLabel, runGroupHead, runLine2,
  runWhen, sortTaskRuns,
} from './central-runs.js';

/** Höchstzahl der Sitzungen je Projekt vor „n weitere zeigen“. */
export const MAX_PROJECT_SESSIONS = 5;
/** Ruhe vor central-select nach Pfeiltasten. */
export const SELECT_DELAY_MS = 200;
/** Zahl der Platzhalterzeilen beim Laden (6.5). */
export const PLACEHOLDER_ROWS = 9;

const PLACEHOLDER_WIDTHS = [62, 48, 70, 40, 55, 66, 44, 58, 50];
const LOADING_TEXT = T.list.loading;
const UNKNOWN_FOLDER = T.list.unknownFolder;
const LIMITED_PERIODS = new Set(['today', '7d', '30d']);
const LIVE_CLASSES = new Set(['waiting', 'running', 'done', 'idle', 'unknown']);
const SELECTABLE = new Set(['all', 'side', 'project', 'session', 'run']);
const SIDE_TITLE = T.list.sideTitle;
const NAV_KEYS = new Set(['ArrowDown', 'ArrowUp', 'Home', 'End']);
/** Schlüssel der Gruppe für Läufe ohne Ordner (Nach Projekt; wie „Ordner unbekannt“ am Ende der Liste). */
const UNKNOWN_RUNS_KEY = 't:unknown';
/** Schlüssel des Abschnitts mit den ausgeblendeten Projekten (letzte Zeile der Liste). */
const HIDDEN_KEY = 'hidden';
/** Takt von „läuft seit m:ss“. */
const RUN_TICK_MS = 1000;

const isText = value => typeof value === 'string' && value !== '';
const countText = n => T.list.sessionCount({ n });
/** Läuft ohne Terminal (nicht fortgesetzt): Strg+Klick wirkt nicht, „läuft seit“ zählt. */
const noTerminal = view => !view.live && view.state === 'running';
/** Steht außerhalb der Grenze von fünf: läuft (auch fortgesetzt) oder im Cockpit offen. */
const pinnedRun = view => view.look.spin === true || view.open === 'inCockpit';
/** Öffnet sein Projekt beim ersten Zeigen: läuft, ungesehenes Problem oder im Cockpit offen. */
const runWantsOpen = view => view.look.spin === true || view.unseenProblem === true || view.open === 'inCockpit';

// ---------- Schlüssel und Folge ----------

/** Schlüssel einer Projektzeile ('p:' + Ordnerschlüssel); kein Ordner → null. */
export function projectKey(path) {
  const key = folderKey(path);
  return key === null ? null : `p:${key}`;
}

/** Schlüssel einer Sitzungszeile ('s:' + Kennung); keine Kennung → null. */
export function sessionKey(id) {
  return isText(id) ? `s:${id}` : null;
}

/** Schlüssel aus next in der Folge von previous, danach Neues in der Folge von next. */
export function keepOrder(previous, next) {
  const list = Array.isArray(next) ? next : [];
  if (!Array.isArray(previous) || previous.length === 0) return list.slice();
  const wanted = new Set(list);
  const placed = new Set();
  const out = [];
  for (const key of previous) {
    if (wanted.has(key) && !placed.has(key)) {
      out.push(key);
      placed.add(key);
    }
  }
  for (const key of list) {
    if (!placed.has(key)) {
      out.push(key);
      placed.add(key);
    }
  }
  return out;
}

// ---------- Zeilen ----------

function normFilter(filter) {
  const f = filter && typeof filter === 'object' ? filter : {};
  const query = typeof f.query === 'string' ? f.query.trim() : '';
  return { query, needle: query.toLowerCase(), period: typeof f.period === 'string' ? f.period : 'all', onlyActive: f.onlyActive === true,
    fullText: f.fullText === true };
}

/** Name einer Sitzung für Bildschirmleser. */
function sessionLabel(row, state, ctx, projectPart, now, tz, lage = null) {
  const parts = [sessionTitle(row)];
  const when = whenText(row.lastActivity, now, tz);
  if (when === '') parts.push(state.label);
  else parts.push(LIVE_CLASSES.has(state.cls) ? T.list.since({ state: state.label, when }) : T.list.last({ state: state.label, when }));
  if (lage) parts.push(lage.word);
  if (state.mark) parts.push(state.mark.label);
  if (ctx) parts.push(T.list.context({ percent: ctx.percent }));
  if (projectPart) parts.push(projectPart);
  return parts.join(', ');
}

function sessionRow(s, { level, parent = null, group = null, flat, projectText = '', projectPart = '', now, tz, frame = null }) {
  const state = formatState(s);
  const context = isActiveRow(s) ? contextView(s) : null;
  const lage = frameLage(s, frame);
  return {
    key: `s:${s.sessionId}`, kind: 'session', level, parent, group, flat, session: s, state, title: sessionTitle(s),
    when: rowTime(s.lastActivity, now, tz), context, projectText: flat ? projectText : '', lage,
    ariaLabel: sessionLabel(s, state, context, projectPart, now, tz, lage),
  };
}

function projectRow(p, open) {
  const count = p.sessions.length;
  const runCount = Array.isArray(p.runs) ? p.runs.length : 0;
  const hidden = p.hidden === true;
  const expandable = !hidden && (count > 0 || runCount > 0);
  const expanded = expandable && open;
  const branch = expanded && isText(p.branch) ? p.branch : '';
  // Der Kopf zählt nur eigene Sitzungen, ohne Zeichen für Läufe; ein Projekt nur mit Läufen heißt „keine Sitzungen“ (4.5).
  let summary = null;
  if (!expanded) {
    if (p.waiting > 0) summary = { cls: 'waiting', icon: CENTRAL_ICONS.waiting, count: p.waiting, title: RUNS_TEXTS.waitingTitle(p.waiting) };
    else if (p.running > 0) summary = { cls: 'running', icon: CENTRAL_ICONS.running, count: p.running, title: RUNS_TEXTS.runningTitle(p.running) };
  }
  const parts = [p.name, T.list.projectWord, count === 0 && runCount > 0 ? T.list.noSessions : countText(count)];
  if (p.waiting > 0) parts.push(RUNS_TEXTS.waitingTitle(p.waiting));
  if (!p.exists) parts.push(T.list.folderMissing);
  if (branch !== '') parts.push(T.list.branch({ branch }));
  if (hidden) parts.push(T.list.hiddenWord);
  return {
    key: p.key, kind: 'project', ...(hidden ? { level: 2, parent: HIDDEN_KEY, end: true } : { level: 1 }), hidden, open: p.open === true, cwd: p.cwd, name: p.name, branch, exists: p.exists, expandable,
    expanded, when: p.when, summary, title: p.cwd, ariaLabel: parts.join(', '), project: p,
  };
}

function moreRow(parent, hidden, all) {
  const label = all ? RUNS_TEXTS.fewerRuns : RUNS_TEXTS.moreRuns(hidden);
  return { key: `m:${parent.slice(2)}`, kind: 'more', level: 2, parent, hidden, all, label, ariaLabel: label };
}

// ---------- Gruppe „Aufgaben“ ----------

/** Marken des zugeklappten Kopfs in der Folge wartet, Fehler, läuft (4.1); nur fürs Auge, der Name der Zeile nennt sie. */
function groupMarks(head) {
  const marks = [];
  if (head.waiting > 0) {
    marks.push({ kind: 'waiting', cls: 'waiting', icon: CENTRAL_ICONS.waiting, count: head.waiting, title: RUNS_TEXTS.waitingTitle(head.waiting) });
  }
  if (head.problems > 0) {
    marks.push({ kind: 'error', cls: 'error', icon: CENTRAL_ICONS.error, count: head.problems, title: RUNS_TEXTS.problemsTitle(head.problems) });
  }
  if (head.running > 0) {
    marks.push({ kind: 'running', cls: 'running', icon: CENTRAL_ICONS.running, count: head.running, title: RUNS_TEXTS.runningTitle(head.running) });
  }
  return marks;
}

/**
 * Läufe einer Gruppe planen: Folge (unter der Maus gehalten), Eltern, hinter „weitere“ versteckte Läufe. Laufende und im Cockpit
 * offene stehen außerhalb der Grenze von TASK_RUN_LIMIT (4.2). Schreibt order, parentOf und limited; liefert, was zu zeigen ist.
 */
function planRuns(key, parent, views, { held, order, parentOf, limited, showAll }) {
  const sorted = sortTaskRuns(views);
  const byKey = new Map(sorted.map(v => [v.key, v]));
  const keys = held(key, sorted.map(v => v.key));
  order.children.set(key, keys);
  if (parent !== null) parentOf.set(key, parent);
  for (const k of keys) parentOf.set(k, key);
  const rest = keys.filter(k => !pinnedRun(byKey.get(k)));
  const over = rest.length > TASK_RUN_LIMIT ? new Set(rest.slice(TASK_RUN_LIMIT)) : new Set();
  const everything = showAll.has(key);
  if (!everything) for (const k of over) limited.add(k);
  return { key, parent, keys, byKey, over, everything, head: runGroupHead(sorted) };
}

/** Kopf der Gruppe (4.1): Ebene 2 im Projekt, Ebene 1 am Ende der Liste (end). */
function groupRow(plan, { level, open, end }) {
  return { key: plan.key, kind: 'tgroup', level, parent: plan.parent, group: null, expanded: open, head: plan.head, end,
    marks: open ? [] : groupMarks(plan.head), title: RUNS_TEXTS.groupTitle, ariaLabel: groupAriaLabel(plan.head, open) };
}

/** Zeile eines Laufs (4.2–4.4, 6): zweizeilig; fortgesetzt mit dem lebenden Zustand, „Im Cockpit offen“ und der Lage. */
function runRow(view, { level, parent, end, projectText = '', ariaProject = '', projectPart = '', now, tz, frame }) {
  const lage = view.live ? frameLage(view.live, frame) : null;
  const parts = [runAriaLabel(view, ariaProject, now, tz)];
  if (projectPart) parts.push(projectPart);
  if (lage) parts.push(lage.word);
  const name = isText(view.name) ? view.name : RUNS_TEXTS.chip;
  return {
    key: view.key, kind: 'run', level, parent, group: null, flat: false, end, run: view, name, lage, projectText,
    when: runWhen(view.started, now, tz), line2: view.live ? view.look.word : runLine2(view, now), ticking: noTerminal(view),
    title: noTerminal(view) ? `${name}\n${RUNS_TEXTS.lockedNoTerminal}` : name, ariaLabel: parts.join(', '),
  };
}

/** „‹n› weitere zeigen“ / „Weniger zeigen“ der Läufe (4.2): Schlüssel 'mt:…', eine Ebene unter dem Kopf. */
function runMoreRow(plan, level, end) {
  const label = plan.everything ? RUNS_TEXTS.fewerRuns : RUNS_TEXTS.moreRuns(plan.over.size);
  return { key: `m${plan.key}`, kind: 'more', level, parent: plan.key, end, hidden: plan.everything ? 0 : plan.over.size, all: plan.everything,
    label, ariaLabel: label };
}

/** Kopf, bei offener Gruppe die gezeigten Läufe und „weitere“ in out. */
function pushRuns(out, plan, { level, open, end, rowOf }) {
  out.push(groupRow(plan, { level, open, end }));
  if (!open) return;
  for (const k of plan.keys) if (plan.everything || !plan.over.has(k)) out.push(rowOf(plan.byKey.get(k), level + 1));
  if (plan.over.size > 0) out.push(runMoreRow(plan, level + 1, end));
}

/** list geteilt nach test: [trifft nicht zu, trifft zu]. */
function partition(list, test) {
  const parts = [[], []];
  for (const item of list) parts[test(item) ? 1 : 0].push(item);
  return parts;
}

/** Ausgeblendetes Projekt mit Treffer in Name, Pfad, Titel einer Sitzung oder Name eines Laufs; ohne Suchtext jedes. */
function hiddenMatches(p, needle) {
  if (needle === '') return true;
  const texts = [p.name, p.cwd, ...p.sessions.map(s => s.title), ...(p.runs ?? []).map(r => r.name)];
  return texts.some(text => isText(text) && text.toLowerCase().includes(needle));
}

/** Abschnitt der ausgeblendeten Projekte ans Ende von out; liefert ihre Zahl, 0 = kein Abschnitt. */
function pushHidden(out, projects, { filter, open, held, order, parentOf }) {
  const byKey = new Map(filter.onlyActive ? [] : projects.filter(p => hiddenMatches(p, filter.needle)).map(p => [p.key, p]));
  if (byKey.size === 0) return 0;
  const keys = held(HIDDEN_KEY, [...byKey.keys()]);
  order.children.set(HIDDEN_KEY, keys);
  for (const p of byKey.values()) {
    parentOf.set(p.key, HIDDEN_KEY);
    for (const s of p.sessions) parentOf.set(`s:${s.sessionId}`, p.key);
    for (const run of p.runs ?? []) parentOf.set(run.key, p.key);
  }
  const label = open ? T.list.hiddenProjects({ n: byKey.size }) : T.list.showHidden({ n: byKey.size });
  out.push({ key: HIDDEN_KEY, kind: 'hgroup', level: 1, parent: null, group: null, end: true, count: byKey.size, expanded: open, label, ariaLabel: label });
  if (open) for (const k of keys) out.push(projectRow(byKey.get(k), false));
  return byKey.size;
}

/** aria-setsize und aria-posinset: Ebene 1 gemeinsam, jede tiefere Ebene je Eltern. */
function setPositions(rows) {
  const top = rows.filter(r => r.kind !== 'group' && r.level === 1);
  top.forEach((r, i) => {
    r.posinset = i + 1;
    r.setsize = top.length;
  });
  const byParent = new Map();
  for (const r of rows) {
    if (r.kind === 'group' || r.level < 2) continue;
    if (!byParent.has(r.parent)) byParent.set(r.parent, []);
    byParent.get(r.parent).push(r);
  }
  for (const list of byParent.values()) {
    list.forEach((r, i) => {
      r.posinset = i + 1;
      r.setsize = list.length;
    });
  }
}

/**
 * Satz der leeren Liste; etwas zu zeigen → null. runs = Zahl der Läufe der Gruppe „Aufgaben“ vor
 * den Filtern: mit Läufen nennt der Satz der Suche auch Läufe, sonst wie bisher.
 */
export function listEmptyView({ shown = 0, total = 0, folders = 0, filter = null, runs = 0 } = {}) {
  if (shown > 0) return null;
  const f = normFilter(filter);
  const none = { kind: 'none', title: T.list.emptyTitle, text: T.list.emptyText, action: null };
  if (total === 0 && folders === 0 && !(runs > 0)) return none;
  if (f.query !== '') {
    // Mit lesbarem Archiv sucht die Zentrale auch in Gesprächen: der Satz sagt, worin hier nichts passt.
    const title = runs > 0 ? RUNS_TEXTS.noMatch(f.query)
      : f.fullText ? T.list.noMatchFullText({ query: f.query }) : T.list.noMatch({ query: f.query });
    return { kind: 'query', title, text: '', action: { id: 'clear-search', label: T.list.clearSearch } };
  }
  if (f.onlyActive) {
    return { kind: 'only', title: T.list.noneOpen, text: '', action: { id: 'only-active-off', label: T.list.onlyActiveOff } };
  }
  if (LIMITED_PERIODS.has(f.period)) {
    return { kind: 'period', title: T.list.noneInPeriod, text: '', action: { id: 'period-all', label: T.list.periodAll } };
  }
  return none;
}

/**
 * Zeilen der Liste aus dem Stand (Regeln im Kopf).
 * ui = { expanded: Map, defaults: Map, showAll: Set, searchCollapsed: Set, runsSeen: Set, hold: order | null } (nur gelesen).
 * input.taskRuns = Einträge aus central-task-runs (undefined: noch keine Liste – keine Gruppe, kein Platzhalter), input.tasks =
 * tasks-state.tasks oder null (Name, Zustand, „gibt es nicht mehr“; central-runs.js). input.hidden und input.taskRunsError bestimmen die
 * ausgeblendeten Projekte (central-hidden.js).
 */
export function buildListRows(input, ui = {}) {
  const src = input && typeof input === 'object' ? input : {};
  const mode = src.mode === 'time' ? 'time' : 'project';
  const filter = normFilter(src.filter);
  const now = typeof src.now === 'number' && Number.isFinite(src.now) ? src.now : 0;
  const tz = src.tz;
  const allSessions = Array.isArray(src.sessions) ? src.sessions : [];
  const allFolders = Array.isArray(src.folders) ? src.folders : [];
  // Läufe: jede Sitzung mit der Kennung eines Laufs steht nur als Lauf; vor der ersten Liste wie bisher.
  const runsKnown = Array.isArray(src.taskRuns);
  const merged = runsKnown ? mergeTaskRuns({ sessions: allSessions, runs: src.taskRuns, tasks: Array.isArray(src.tasks) ? src.tasks : null })
    : { sessions: allSessions, runs: [] };
  const ownSessions = merged.sessions;
  // Ausgeblendete Projekte fallen vor allen Filtern weg; ihr Abschnitt am Ende bildet sich gesondert, ohne den Zeitraum.
  const { hiddenKeys, openKeys } = projectVisibility({ hidden: src.hidden, sessions: ownSessions, folders: allFolders,
    runs: runsKnown ? knownRuns(merged.runs, src.taskRunsError) : null });
  const isHidden = path => hiddenKeys.size > 0 && hiddenKeys.has(folderKey(path));
  const [shownSessions, hiddenSessions] = partition(ownSessions, s => isHidden(s?.cwd));
  const [shownFolders, hiddenFolders] = partition(allFolders, f => isHidden(f?.path));
  const [shownRuns, hiddenRuns] = partition(merged.runs, v => isHidden(v.folder));
  const rows = filterCentralRows(shownSessions, src.filter, now, tz);
  const expanded = ui.expanded instanceof Map ? ui.expanded : new Map();
  const defaults = ui.defaults instanceof Map ? ui.defaults : new Map();
  const showAll = ui.showAll instanceof Set ? ui.showAll : new Set();
  const searchCollapsed = ui.searchCollapsed instanceof Set ? ui.searchCollapsed : new Set();
  const runsSeen = ui.runsSeen instanceof Set ? ui.runsSeen : new Set();
  const hold = ui.hold && ui.hold.mode === mode ? ui.hold : null;
  const held = (key, list) => (hold ? keepOrder(hold.children.get(key), list) : list);
  const frame = src.frame && typeof src.frame === 'object' ? src.frame : null;
  const out = [{ key: 'all', kind: 'all', level: 1, count: countText(rows.length), ariaLabel: `${T.list.allProjects}, ${countText(rows.length)}` }];
  // unter der Maus bleibt die Zeile „Nebeneinander“, wie sie war (fehlt bzw. steht mit dem gehaltenen Stand). Ein fortgesetzter
  // Lauf zählt wie jede Sitzung im Cockpit: die Spalten kommen aus allen Zeilen, nicht nur den eigenen Sitzungen.
  const live = sideView(allSessions, frame);
  const side = hold && Object.prototype.hasOwnProperty.call(hold, 'side') ? (hold.side ? live ?? hold.side : null) : live;
  if (side) {
    out.push({ key: 'side', kind: 'side', level: 1, count: countText(side.count), title: SIDE_TITLE,
      ariaLabel: `${T.list.side}, ${countText(side.count)}`, side });
  }
  const order = { mode, top: [], children: new Map(), side };
  const parentOf = new Map();
  const limited = new Set(); // Schlüssel hinter „weitere zeigen“ (Sitzungen und Läufe; revealKey)
  const firstSeen = [];
  const runFirstSeen = [];
  const names = new Map();
  for (const f of allFolders) {
    if (f && typeof f === 'object' && isText(f.path) && isText(f.name) && !names.has(folderKey(f.path))) names.set(folderKey(f.path), f.name);
  }
  const runs = runsKnown ? filterTaskRuns(shownRuns, src.filter, now, tz, names) : [];
  const runKeys = new Map(merged.runs.map(v => [v.sessionId.toLowerCase(), v.key]));
  const plan = { held, order, parentOf, limited, showAll };
  const groupOpen = key => (filter.needle !== '' ? !searchCollapsed.has(key) : expanded.get(key) === true);

  if (mode === 'project') {
    const open = new Set();
    for (const s of ownSessions) {
      if (isActiveRow(s)) {
        const key = projectKey(s.cwd);
        if (key !== null) open.add(key);
      }
    }
    const groups = groupByProject(rows, filterFolders(shownFolders, src.filter), now,
      { selected: src.selected, tz, openKeys, runs: runsKnown ? runs : null });
    const projects = groups.filter(g => !g.unknown);
    const orphan = groups.find(g => g.unknown) ?? null;
    const byKey = new Map(projects.map(p => [p.key, p]));
    order.top = hold ? keepOrder(hold.top, projects.map(p => p.key)) : projects.map(p => p.key);
    for (const key of order.top) {
      const p = byKey.get(key);
      const projectRuns = Array.isArray(p.runs) ? p.runs : [];
      let choice;
      if (expanded.has(key)) choice = expanded.get(key) === true;
      else {
        if (defaults.has(key)) choice = defaults.get(key) === true;
        else {
          choice = open.has(key);
          firstSeen.push([key, choice]);
        }
        // Erstes Zeigen mit der Liste der Läufe (4.5): ein laufender Lauf, ein ungesehenes Problem oder ein im Cockpit offener Lauf
        // klappt das Projekt einmal auf (auch, wenn die Liste erst nach dem ersten Stand kommt); die Gruppe bleibt zu.
        if (runsKnown && !runsSeen.has(key)) {
          choice = choice || projectRuns.some(runWantsOpen);
          runFirstSeen.push([key, choice]);
        }
      }
      const isOpen = filter.needle !== '' ? !searchCollapsed.has(key) : choice;
      const bySession = new Map(p.sessions.map(s => [`s:${s.sessionId}`, s]));
      const keys = held(key, p.sessions.map(s => `s:${s.sessionId}`));
      order.children.set(key, keys);
      for (const k of keys) parentOf.set(k, key);
      if (!showAll.has(key)) for (const k of keys.slice(MAX_PROJECT_SESSIONS)) limited.add(k);
      const runPlan = projectRuns.length > 0 ? planRuns(`t:${key.slice(2)}`, key, projectRuns, plan) : null;
      const head = projectRow(p, isOpen);
      out.push(head);
      if (!head.expanded) continue;
      const everything = showAll.has(key);
      const shown = everything || keys.length <= MAX_PROJECT_SESSIONS ? keys : keys.slice(0, MAX_PROJECT_SESSIONS);
      for (const k of shown) out.push(sessionRow(bySession.get(k), { level: 2, parent: key, flat: false, now, tz, frame }));
      if (keys.length > MAX_PROJECT_SESSIONS) out.push(moreRow(key, everything ? 0 : keys.length - MAX_PROJECT_SESSIONS, everything));
      // Gruppe unten im Projekt, nach den Sitzungen und „weitere“; Läufe auf Ebene 3.
      if (runPlan) {
        pushRuns(out, runPlan, { level: 2, open: groupOpen(runPlan.key), end: false,
          rowOf: (view, level) => runRow(view, { level, parent: runPlan.key, end: false, now, tz, frame }) });
      }
    }
    if (orphan) {
      const bySession = new Map(orphan.sessions.map(s => [`s:${s.sessionId}`, s]));
      const keys = held('unknown', orphan.sessions.map(s => `s:${s.sessionId}`));
      order.children.set('unknown', keys);
      out.push({ key: 'g:unknown', kind: 'group', label: UNKNOWN_FOLDER });
      for (const k of keys) {
        // Unter der Gruppe „Ordner unbekannt“ steht der Name nicht noch einmal in Zeile 2; im Namen der Zeile bleibt er.
        out.push(sessionRow(bySession.get(k), { level: 1, group: 'g:unknown', flat: true, projectText: '',
          projectPart: UNKNOWN_FOLDER, now, tz, frame }));
      }
    }
    // Läufe ohne Ordner: eine Gruppe am Ende der Liste wie „Ordner unbekannt“, nicht klebend.
    const orphanRuns = runs.filter(v => folderKey(v.folder) === null);
    if (orphanRuns.length > 0) {
      const runPlan = planRuns(UNKNOWN_RUNS_KEY, null, orphanRuns, plan);
      pushRuns(out, runPlan, { level: 1, open: groupOpen(runPlan.key), end: true,
        rowOf: (view, level) => runRow(view, { level, parent: runPlan.key, end: true, projectPart: UNKNOWN_FOLDER, now, tz, frame }) });
    }
  } else {
    const groups = groupByTime(rows, now, tz);
    const byKey = new Map(groups.map(g => [g.key, g]));
    order.top = hold ? keepOrder(hold.top, groups.map(g => g.key)) : groups.map(g => g.key);
    for (const gk of order.top) {
      const g = byKey.get(gk);
      const bySession = new Map(g.sessions.map(s => [`s:${s.sessionId}`, s]));
      const keys = held(gk, g.sessions.map(s => `s:${s.sessionId}`));
      order.children.set(gk, keys);
      out.push({ key: `g:${gk}`, kind: 'group', label: g.label });
      for (const k of keys) {
        const s = bySession.get(k);
        const fk = folderKey(s.cwd);
        const name = fk === null ? '' : names.get(fk) ?? folderName(s.cwd);
        out.push(sessionRow(s, { level: 1, group: `g:${gk}`, flat: true, projectText: name !== '' ? name : UNKNOWN_FOLDER,
          projectPart: name !== '' ? T.list.project({ name }) : UNKNOWN_FOLDER, now, tz, frame }));
      }
    }
    // „Nach Zeit“: eine eigene Gruppe „Aufgaben“ am Ende, Ebene 1, nicht klebend; Läufe auf Ebene 2 mit dem Projekt in Zeile 2.
    if (runs.length > 0) {
      const runPlan = planRuns(TASK_RUNS_TIME_KEY, null, runs, plan);
      pushRuns(out, runPlan, { level: 1, open: groupOpen(runPlan.key), end: true, rowOf: (view, level) => {
        const fk = folderKey(view.folder);
        const name = fk === null ? '' : names.get(fk) ?? folderName(view.folder);
        return runRow(view, { level, parent: runPlan.key, end: true, projectText: name !== '' ? name : UNKNOWN_FOLDER, ariaProject: name,
          projectPart: name !== '' ? '' : UNKNOWN_FOLDER, now, tz, frame });
      } });
    }
  }

  const shown = out.filter(r => r.kind === 'project' || r.kind === 'session' || r.kind === 'tgroup' || r.kind === 'run').length;
  const total = ownSessions.filter(s => s && typeof s === 'object' && isText(s.sessionId)).length;
  const folderCount = allFolders.filter(f => f && typeof f === 'object' && isText(f.path)).length;
  const hiddenCount = hiddenKeys.size === 0 ? 0 : pushHidden(out,
    groupByProject(hiddenSessions, hiddenFolders, now, { selected: src.selected, tz, hiddenKeys, openKeys, runs: runsKnown ? hiddenRuns : null }),
    { filter, open: groupOpen(HIDDEN_KEY), held, order, parentOf });
  setPositions(out);
  // Der leere Satz gilt den sichtbaren Zeilen: nicht, wenn die Suche nur unten trifft, und nicht, wenn es sonst nichts gibt.
  const nothingElse = shownSessions.length + shownFolders.length + shownRuns.length === 0;
  const empty = hiddenCount > 0 && (filter.needle !== '' || nothingElse) ? null
    : listEmptyView({ shown, total, folders: folderCount, filter: src.filter, runs: merged.runs.length });
  return { rows: out, byKey: new Map(out.map(r => [r.key, r])), empty, order, parentOf, firstSeen, runFirstSeen, limited, runKeys,
    count: rows.length };
}

/** Köpfe, die nur klappen: Gruppe „Aufgaben“ und Abschnitt der ausgeblendeten Projekte. */
const isFoldHead = row => row.kind === 'tgroup' || row.kind === 'hgroup';
const canFold = row => isFoldHead(row) || (row.kind === 'project' && row.expandable === true);

/** Pfeile, Pos1 und Ende im Baum: Fokus, aufklappen, zuklappen; nichts zu tun → null. */
export function listStep(rows, currentKey, key) {
  const list = (Array.isArray(rows) ? rows : []).filter(r => r && r.kind !== 'group');
  if (list.length === 0) return null;
  if (NAV_KEYS.has(key)) {
    const next = moveFocus(list.map(r => r.key), currentKey, key);
    return next === null ? null : { focus: next };
  }
  const at = list.findIndex(r => r.key === currentKey);
  if (at < 0) return null;
  const row = list[at];
  // Projekt, Kopf der Gruppe „Aufgaben“ und Abschnitt der Ausgeblendeten klappen: → auf bzw. zur ersten Zeile darunter,
  // ← zu bzw. zum Elternteil.
  const opens = canFold(row);
  if (key === 'ArrowRight') {
    if (!opens) return null;
    if (!row.expanded) return { expand: row.key };
    const child = list[at + 1];
    return child && child.parent === row.key ? { focus: child.key } : null;
  }
  if (key === 'ArrowLeft') {
    if (opens && row.expanded) return { collapse: row.key };
    return row.level >= 2 && row.parent ? { focus: row.parent } : null;
  }
  return null;
}

// ---------- central-select entprellt ----------

/** Schickt central-select nach SELECT_DELAY_MS Ruhe bzw. sofort; nur das Neueste, nie zweimal dasselbe hintereinander. */
export function createSelectRelay(send, { delay = SELECT_DELAY_MS } = {}) {
  let timer = null;
  let pending = null;
  let last = null;
  const stop = () => {
    if (timer !== null) globalThis.clearTimeout(timer);
    timer = null;
  };
  const go = () => {
    stop();
    const payload = pending;
    pending = null;
    if (!payload) return;
    const signature = JSON.stringify(payload);
    if (signature === last) return;
    last = signature;
    send('central-select', payload);
  };
  return {
    offer(payload, { immediate = false } = {}) {
      if (!payload || typeof payload !== 'object') return;
      pending = payload;
      stop();
      if (immediate) go();
      else timer = globalThis.setTimeout(go, delay);
    },
    flush() {
      if (timer !== null) go();
    },
    reset() {
      stop();
      pending = null;
      last = null;
    },
  };
}

// ---------- Darstellung ----------

function icon(code, extra = '') {
  return el('span', { className: extra ? `wb-icon ${extra}` : 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: code });
}

function setStyleVar(node, name, value) {
  if (node.style.getPropertyValue(name) !== value) node.style.setProperty(name, value);
}

/**
 * Liste der Zentrale (Vertrag und Regeln im Kopf).
 * @param {HTMLElement} root Rollbehälter
 */
export function createCentralList(root, {
  onSelect = () => {}, onActivate = () => {}, onContext = null, onHide = () => {}, onToggle = () => {},
  onEmptyAction = () => {}, onSideToggle = () => {}, held = () => false, label = T.list.treeLabel, doc = globalThis.document,
  now = () => Date.now(),
} = {}) {
  const tree = el('div', { className: 'wb-tree', attrs: { role: 'tree', 'aria-label': label, 'aria-busy': 'true' } });
  const skeletons = PLACEHOLDER_WIDTHS.slice(0, PLACEHOLDER_ROWS).map(width => {
    const bar = el('i');
    bar.style.setProperty('--wb-skel-w', `${width}%`);
    return el('div', { className: 'wb-skel' }, el('i'), bar);
  });
  const loading = el('div', { className: 'wb-list-loading', attrs: { 'aria-hidden': 'true' } }, ...skeletons);
  const status = el('span', { className: 'visually-hidden wb-list-status', attrs: { role: 'status' }, text: LOADING_TEXT });
  const emptyTitle = el('b');
  const emptyText = el('span');
  const emptyButton = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' } });
  const empty = el('div', { className: 'wb-list-empty', attrs: { role: 'status' } });
  root.append(tree, loading, status, empty);

  const records = new Map();
  const byNode = new Map();
  const expanded = new Map();
  const defaults = new Map();
  const showAll = new Set();
  const searchCollapsed = new Set();
  const runsSeen = new Set(); // Projekte, deren erstes Zeigen die Läufe schon kannte
  let input = null;
  let built = null;
  let lastOrder = null;
  let lastNeedle = '';
  let hovering = false;
  let selectedKey = 'all';
  let focusKey = 'all';
  let emptyAction = null;
  let runTimer = null;      // „läuft seit m:ss“: nur mit gezeigter laufender Laufzeile und aktiver Zentrale
  let announceTimer = null; // Ansage „Aufgaben aufgeklappt“ im role="status" der Liste

  const rowOf = key => (built && typeof key === 'string' ? built.byKey.get(key) ?? null : null);
  const isFocusable = key => typeof key === 'string' && records.has(key) && records.get(key).kind !== 'group';

  function recordOf(target) {
    for (let n = target; n && n !== tree; n = n.parentNode) {
      const rec = byNode.get(n);
      if (rec) return rec;
    }
    return null;
  }

  /** Nächster fokussierbarer Vorfahr (Gruppe „Aufgaben“, Projekt) nach parentOf von result; sonst null. */
  function focusableAncestor(result, key) {
    const parents = result ? result.parentOf : null;
    for (let k = parents ? parents.get(key) : undefined; k; k = parents.get(k)) if (isFocusable(k)) return k;
    return null;
  }

  function tabStopKey() {
    if (isFocusable(focusKey)) return focusKey;
    if (isFocusable(selectedKey)) return selectedKey;
    const parent = focusableAncestor(built, selectedKey);
    if (parent !== null) return parent;
    for (const row of built ? built.rows : []) if (row.kind !== 'group') return row.key;
    return null;
  }

  /** s:‹id› einer Sitzung, die als Lauf steht → r:‹id› (Groß/Klein egal); sonst null. */
  function runKeyOf(result, key) {
    if (!result || typeof key !== 'string' || !key.startsWith('s:') || result.byKey.has(key)) return null;
    return result.runKeys.get(key.slice(2).toLowerCase()) ?? null;
  }

  function markAll() {
    const stop = tabStopKey();
    for (const [key, rec] of records) {
      if (rec.kind === 'group') continue;
      setAttr(rec.node, 'tabindex', key === stop ? '0' : '-1');
      setAttr(rec.node, 'aria-selected', key === selectedKey ? 'true' : 'false');
    }
  }

  // ---------- Zeilen bauen und füllen ----------

  function makeRecord(row) {
    const attrs = { role: 'treeitem', tabindex: '-1' };
    const dataset = { key: row.key };
    let rec;
    if (row.kind === 'all') {
      const count = el('span', { className: 'wb-row__count' });
      rec = { node: el('div', { className: 'wb-row wb-row--all', attrs, dataset }, icon(CENTRAL_ICONS.all),
        el('span', { className: 'wb-row__title', text: T.list.allProjects }), count), count };
    } else if (row.kind === 'side') {
      const count = el('span', { className: 'wb-row__count' });
      rec = { node: el('div', { className: 'wb-row wb-row--all wb-row--side', attrs: { ...attrs, title: SIDE_TITLE }, dataset },
        icon(CENTRAL_ICONS.side), el('span', { className: 'wb-row__title', text: T.list.side }), count), count };
    } else if (row.kind === 'project') {
      const chevIcon = icon(CENTRAL_ICONS.collapsed);
      const chev = el('span', { className: 'wb-chev', attrs: { 'aria-hidden': 'true' } }, chevIcon);
      const name = el('span', { className: 'wb-row__name' });
      const branchText = el('span');
      const branch = el('span', { className: 'wb-row__branch' }, branchIcon(), branchText);
      const miss = el('span', { className: 'wb-row__miss', text: T.list.notFound });
      const sumIcon = icon('');
      const sumCount = el('span');
      const sum = el('span', { className: 'wb-row__sum' }, sumIcon, sumCount);
      const time = el('span', { className: 'wb-row__time' });
      rec = {
        node: el('div', { className: 'wb-row wb-row--project', attrs, dataset }, chev, icon(CENTRAL_ICONS.folder), name, branch,
          el('span', { className: 'wb-row__spacer' }), miss, sum, time),
        chev, chevIcon, name, branch, branchText, miss, sum, sumIcon, sumCount, time,
      };
    } else if (row.kind === 'session') {
      const stateIcon = icon('');
      const iconWrap = el('span', { className: 'wb-row__icon' }, stateIcon);
      const title = el('span', { className: 'wb-row__title' });
      const lage = makeLageMark();
      const markIcon = icon('');
      const mark = el('span', { className: 'wb-mark' }, markIcon);
      const ctx = el('span', { className: 'wb-ctx', attrs: { 'aria-hidden': 'true' } }, el('i'));
      const state = el('span', { className: 'wb-row__state' });
      const time = el('span', { className: 'wb-row__time' });
      const proj = el('span', { className: 'wb-row__proj' });
      const node = row.flat
        ? el('div', { className: 'wb-row wb-row--session wb-row--flat', attrs, dataset }, iconWrap, title, time,
          el('span', { className: 'wb-row__l2' }, state, proj, lage.node, mark, ctx))
        : el('div', { className: 'wb-row wb-row--session', attrs, dataset }, iconWrap, title, lage.node, mark, ctx, state, time);
      rec = { node, stateIcon, iconWrap, title, lage, markIcon, mark, ctx, state, time, proj };
    } else if (row.kind === 'tgroup') {
      // Kopf der Gruppe „Aufgaben“ (4.1): Pfeil, Symbol des Bereichs, Wort, Zahl, Marken (nur zugeklappt; aria-hidden, der Name sagt sie).
      const chevIcon = icon(CENTRAL_ICONS.collapsed);
      const chev = el('span', { className: 'wb-chev', attrs: { 'aria-hidden': 'true' } }, chevIcon);
      const count = el('span', { className: 'wb-count', attrs: { 'aria-hidden': 'true' } });
      const marks = el('span', { className: 'wb-row__tmarks', attrs: { 'aria-hidden': 'true' } });
      rec = {
        node: el('div', { className: 'wb-row wb-row--tgroup', attrs: { ...attrs, title: RUNS_TEXTS.groupTitle }, dataset }, chev,
          icon(CENTRAL_ICONS.tasks), el('span', { className: 'wb-row__name', text: RUNS_TEXTS.group }), count, marks),
        chevIcon, count, marks, markSig: null,
      };
    } else if (row.kind === 'hgroup') {
      // Abschnitt der ausgeblendeten Projekte: Pfeil und Satz mit der Zahl, sonst nichts.
      const chevIcon = icon(CENTRAL_ICONS.collapsed);
      const name = el('span', { className: 'wb-row__name' });
      rec = {
        node: el('div', { className: 'wb-row wb-row--hgroup wb-row--end', attrs, dataset },
          el('span', { className: 'wb-chev', attrs: { 'aria-hidden': 'true' } }, chevIcon), name),
        chevIcon, name,
      };
    } else if (row.kind === 'run') {
      // Lauf (4.2): Zeile 1 Zustandssymbol, Name, Punkt „ungesehen“, Zeit; Zeile 2 Zustandswort, Projekt (Nach Zeit), „Im Cockpit offen“, Lage.
      const stateIcon = icon('');
      const iconWrap = el('span', { className: 'wb-row__icon' }, stateIcon);
      const title = el('span', { className: 'wb-row__title' });
      const dot = el('span', { className: 'wb-row__dot', attrs: { 'aria-hidden': 'true' } });
      const time = el('span', { className: 'wb-row__time' });
      const state = el('span', { className: 'wb-row__state' });
      const proj = el('span', { className: 'wb-row__proj' });
      const cockpit = el('span', { className: 'wb-mark', attrs: { title: RUNS_TEXTS.markCockpit } }, icon(CENTRAL_ICONS.inCockpit));
      const lage = makeLageMark();
      const node = el('div', { className: 'wb-row wb-row--run', attrs, dataset }, iconWrap, title, dot, time,
        el('span', { className: 'wb-row__l2' }, state, proj, cockpit, lage.node));
      rec = { node, stateIcon, iconWrap, title, dot, time, state, proj, cockpit, lage };
    } else if (row.kind === 'more') {
      const text = el('span', { className: 'wb-row__label' });
      rec = { node: el('div', { className: 'wb-row wb-row--more', attrs, dataset }, icon(CENTRAL_ICONS.more), text), text };
    } else {
      rec = { node: el('div', { className: 'wb-group', attrs: { role: 'presentation' } }) };
    }
    rec.key = row.key;
    rec.kind = row.kind;
    rec.flat = row.flat === true;
    byNode.set(rec.node, rec);
    return rec;
  }

  function fillSession(rec, row) {
    const s = row.state;
    setClass(rec.iconWrap, `wb-row__icon wb-st--${s.cls}`);
    setText(rec.stateIcon, s.icon);
    setClass(rec.stateIcon, s.cls === 'running' ? 'wb-icon wb-icon--spin' : 'wb-icon');
    setText(rec.title, row.title);
    setAttr(rec.node, 'title', row.title);
    setText(rec.state, s.label);
    setClass(rec.state, `wb-row__state wb-st--${s.cls}`);
    setText(rec.time, row.when);
    setText(rec.proj, row.projectText);
    setHidden(rec.proj, !row.flat || row.projectText === '');
    if (s.mark) {
      setText(rec.markIcon, s.mark.icon);
      setAttr(rec.mark, 'title', s.mark.title);
    } else {
      setText(rec.markIcon, '');
      dropAttr(rec.mark, 'title');
    }
    setHidden(rec.mark, !s.mark);
    rec.lage.update(row.lage);
    if (row.context) {
      setStyleVar(rec.ctx, '--wb-pct', `${Math.min(100, row.context.percent)}%`);
      setClass(rec.ctx, row.context.level === 'ok' ? 'wb-ctx' : `wb-ctx is-${row.context.level}`);
    }
    setHidden(rec.ctx, !row.context);
    setAttr(rec.node, 'aria-label', row.ariaLabel);
  }

  function fillProject(rec, row) {
    const n = rec.node;
    setClass(n, `wb-row wb-row--project${row.exists ? '' : ' wb-row--missing'}${row.hidden ? ' wb-row--hidden wb-row--end' : ''}`);
    setText(rec.name, row.name);
    setAttr(n, 'title', row.title);
    setAttr(n, 'aria-label', row.ariaLabel);
    if (row.expandable) setAttr(n, 'aria-expanded', row.expanded ? 'true' : 'false');
    else dropAttr(n, 'aria-expanded');
    setHidden(rec.chev, !row.expandable);
    setText(rec.chevIcon, row.expanded ? CENTRAL_ICONS.expanded : CENTRAL_ICONS.collapsed);
    setText(rec.branchText, row.branch);
    setHidden(rec.branch, row.branch === '');
    setHidden(rec.miss, row.exists);
    const sum = row.summary;
    setText(rec.sumIcon, sum ? sum.icon : '');
    setText(rec.sumCount, sum ? String(sum.count) : '');
    setClass(rec.sum, sum ? `wb-row__sum wb-st--${sum.cls}` : 'wb-row__sum');
    if (sum) setAttr(rec.sum, 'title', sum.title);
    else dropAttr(rec.sum, 'title');
    setHidden(rec.sum, !sum);
    setText(rec.time, row.when);
  }

  function fillHidden(rec, row) {
    setText(rec.chevIcon, row.expanded ? CENTRAL_ICONS.expanded : CENTRAL_ICONS.collapsed);
    setText(rec.name, row.label);
    setAttr(rec.node, 'aria-expanded', row.expanded ? 'true' : 'false');
    setAttr(rec.node, 'aria-label', row.ariaLabel);
  }

  function fillGroup(rec, row) {
    setClass(rec.node, row.end ? 'wb-row wb-row--tgroup wb-row--end' : 'wb-row wb-row--tgroup');
    setAttr(rec.node, 'aria-expanded', row.expanded ? 'true' : 'false');
    setAttr(rec.node, 'aria-label', row.ariaLabel);
    setText(rec.chevIcon, row.expanded ? CENTRAL_ICONS.expanded : CENTRAL_ICONS.collapsed);
    setText(rec.count, String(row.head.count));
    // Marken nur bei einer Änderung neu (das Drehen von „läuft“ läuft sonst ungestört weiter).
    const sig = row.marks.map(m => `${m.kind}:${m.count}`).join('|');
    if (sig !== rec.markSig) {
      rec.markSig = sig;
      rec.marks.replaceChildren(...row.marks.map(m => el('span', { className: `wb-tmark wb-st--${m.cls}`, attrs: { title: m.title },
        dataset: { mark: m.kind } }, icon(m.icon, m.kind === 'running' ? 'wb-icon--spin' : ''), el('span', { text: String(m.count) }))));
    }
    setHidden(rec.marks, row.marks.length === 0);
  }

  function fillRun(rec, row) {
    const v = row.run;
    setClass(rec.node, ['wb-row wb-row--run', row.end ? 'wb-row--end' : '', v.taskGone ? 'wb-row--gone' : ''].filter(Boolean).join(' '));
    setClass(rec.iconWrap, `wb-row__icon ${v.look.cls}`);
    setText(rec.stateIcon, v.look.icon);
    setClass(rec.stateIcon, v.look.spin ? 'wb-icon wb-icon--spin' : 'wb-icon');
    setText(rec.title, row.name);
    setAttr(rec.node, 'title', row.title);
    setHidden(rec.dot, v.unseenProblem !== true);
    setText(rec.time, row.when);
    // „läuft seit m:ss“ mit der späteren Uhr: ein Neuaufbau nach einem Takt setzt die Zeit nicht zurück.
    setText(rec.state, row.ticking ? runLine2(v, Math.max(input ? input.now : 0, now())) : row.line2);
    setClass(rec.state, `wb-row__state ${v.look.cls}`);
    setText(rec.proj, row.projectText);
    setHidden(rec.proj, row.projectText === '');
    setHidden(rec.cockpit, v.open !== 'inCockpit');
    rec.lage.update(row.lage);
    setAttr(rec.node, 'aria-label', row.ariaLabel);
  }

  function fill(rec, row) {
    if (row.kind !== 'group') {
      setAttr(rec.node, 'aria-level', String(row.level));
      setAttr(rec.node, 'aria-setsize', String(row.setsize));
      setAttr(rec.node, 'aria-posinset', String(row.posinset));
    }
    if (row.kind === 'all' || row.kind === 'side') {
      setText(rec.count, row.count);
      setAttr(rec.node, 'aria-label', row.ariaLabel);
    } else if (row.kind === 'project') fillProject(rec, row);
    else if (row.kind === 'session') fillSession(rec, row);
    else if (row.kind === 'tgroup') fillGroup(rec, row);
    else if (row.kind === 'hgroup') fillHidden(rec, row);
    else if (row.kind === 'run') fillRun(rec, row);
    else if (row.kind === 'more') {
      // „weitere“ der Läufe: Ebene 3 im Projekt (deep), am Ende der Liste wie die Läufe dort (end).
      setClass(rec.node, row.level === 3 ? 'wb-row wb-row--more wb-row--deep' : row.end ? 'wb-row wb-row--more wb-row--end' : 'wb-row wb-row--more');
      setText(rec.text, row.label);
      setAttr(rec.node, 'aria-label', row.ariaLabel);
    } else setText(rec.node, row.label);
  }

  function drawEmpty(view) {
    const hadFocus = doc && doc.activeElement === emptyButton;
    emptyAction = view && view.action ? view.action.id : null;
    const kids = [];
    if (view) {
      setText(emptyTitle, view.title);
      kids.push(emptyTitle);
      setText(emptyText, view.text);
      if (view.text !== '') kids.push(emptyText);
      setText(emptyButton, view.action ? view.action.label : '');
      if (view.action) kids.push(emptyButton);
    }
    for (const child of [emptyTitle, emptyText, emptyButton]) if (!kids.includes(child) && child.parentNode === empty) child.remove();
    placeInOrder(empty, kids);
    if (hadFocus && !kids.includes(emptyButton)) focusList(false);
  }

  /** Nächste, sonst vorige noch gezeigte Zeile nach `lost` in der alten Folge `order`; stays(key) = sie steht noch an ihrem Platz. */
  function neighbour(order, lost, stays) {
    const at = order.indexOf(lost);
    if (at < 0) return null;
    for (let i = at + 1; i < order.length; i++) if (stays(order[i])) return order[i];
    for (let i = at - 1; i >= 0; i--) if (stays(order[i])) return order[i];
    return null;
  }

  /** Zeile pid:‹pid› mit inzwischen bekannter Kennung desselben Cockpits → deren Schlüssel; sonst null. */
  function followTarget(key) {
    if (typeof key !== 'string' || !key.startsWith('s:pid:') || !input) return null;
    const sessions = input.sessions;
    if (sessions.some(r => r && typeof r === 'object' && `s:${r.sessionId}` === key)) return null;
    const pid = Number(key.slice('s:pid:'.length));
    const match = sessions.find(r => r && typeof r === 'object' && r.source === 'cockpit' && r.pid === pid
      && isText(r.sessionId) && !r.sessionId.startsWith('pid:'));
    return match ? `s:${match.sessionId}` : null;
  }

  function draw() {
    if (input === null) return;
    const active = doc ? doc.activeElement : null;
    const activeRec = active && tree.contains(active) ? recordOf(active) : null;
    const hadFocus = activeRec && activeRec.kind !== 'group' ? activeRec.key : null;
    const before = built ? built.rows.filter(r => r.kind !== 'group').map(r => r.key) : [];
    const followed = followTarget(selectedKey);
    if (followed !== null) selectedKey = followed;
    const focusFollow = followTarget(focusKey);
    if (focusFollow !== null) focusKey = focusFollow;
    const hadFollow = hadFocus !== null ? followTarget(hadFocus) : null;
    const previous = built;

    const result = buildListRows(input, { expanded, defaults, showAll, searchCollapsed, runsSeen,
      hold: hovering || held() === true ? lastOrder : null });
    for (const [key, value] of result.firstSeen) if (!defaults.has(key)) defaults.set(key, value);
    for (const [key, value] of result.runFirstSeen) {
      defaults.set(key, value);
      runsSeen.add(key);
    }
    lastOrder = result.order;
    // Eine gewählte Sitzung, die sich als Lauf herausstellt, folgt ihrer Laufzeile.
    const runFollowed = followed === null ? runKeyOf(result, selectedKey) : null;
    if (runFollowed !== null) selectedKey = runFollowed;
    const runFocus = runKeyOf(result, focusKey);
    if (runFocus !== null) focusKey = runFocus;
    for (const [key, rec] of [...records]) {
      const row = result.byKey.get(key);
      if (row && row.kind === rec.kind && (row.flat === true) === rec.flat) continue;
      rec.node.remove();
      records.delete(key);
      byNode.delete(rec.node);
    }
    const nodes = [];
    for (const row of result.rows) {
      let rec = records.get(row.key);
      if (!rec) {
        rec = makeRecord(row);
        records.set(row.key, rec);
      }
      fill(rec, row);
      nodes.push(rec.node);
    }
    placeInOrder(tree, nodes);
    built = result;
    // Ein Projekt, das gerade in den Abschnitt der Ausgeblendeten gewandert ist, gilt wie eine verschwundene Zeile; zurück an
    // seinen Platz folgt ihm der Fokus.
    const movedAway = key => {
      const was = previous ? previous.byKey.get(key) : null;
      const is = result.byKey.get(key);
      return !!was && !!is && is.hidden === true && was.hidden === false;
    };
    const stays = key => isFocusable(key) && !movedAway(key);

    if (hadFocus !== null) {
      let key = hadFocus;
      if (!stays(key)) {
        const asRun = runKeyOf(result, hadFocus);
        if (hadFollow !== null && isFocusable(hadFollow)) key = hadFollow;
        else if (asRun !== null && isFocusable(asRun)) key = asRun;
        else if (focusKey !== hadFocus && stays(focusKey)) key = focusKey;
        else key = runAncestor(previous, hadFocus, stays) ?? neighbour(before, hadFocus, stays) ?? tabStopKey();
        focusKey = key;
      }
      markAll();
      const rec = key !== null ? records.get(key) : null;
      if (rec && doc.activeElement !== rec.node) rec.node.focus({ preventScroll: true });
    } else {
      if (movedAway(focusKey)) focusKey = neighbour(before, focusKey, stays) ?? focusKey;
      markAll();
    }
    drawEmpty(result.empty);
    syncTimer();
    if (followed !== null) onSelect(followed, infoOf(followed, 'follow', true));
    if (runFollowed !== null) onSelect(runFollowed, infoOf(runFollowed, 'follow', true));
  }

  /**
   * Verschwindet eine Zeile der Gruppe „Aufgaben“ (Lauf, „weitere“, Kopf) mit dem Fokus, geht er auf den Kopf bzw. das Projekt
   * – über die Eltern des vorigen Stands; andere Zeilen nehmen die Nachbarn wie bisher.
   */
  function runAncestor(previous, key, stays) {
    const row = previous ? previous.byKey.get(key) : null;
    if (!row || !(row.kind === 'run' || row.kind === 'tgroup' || (row.kind === 'more' && key.startsWith('mt:')))) return null;
    for (let r = row; r && r.parent; r = previous.byKey.get(r.parent) ?? null) if (stays(r.parent)) return r.parent;
    return null;
  }

  // ---------- „läuft seit m:ss“ ----------

  /** Zentrale aktiv und nicht minimiert: data-window am Wurzelelement (central-page.js) und die Sichtbarkeit der Seite. */
  function windowLive() {
    const root = doc ? doc.documentElement : null;
    const state = root && typeof root.getAttribute === 'function' ? root.getAttribute('data-window') : null;
    return state !== 'inactive' && !(doc && doc.visibilityState === 'hidden');
  }

  /** Zeitgeber je Sekunde nur, solange eine laufende Laufzeile gezeigt wird und die Zentrale aktiv ist; sonst steht die Zeit. */
  function syncTimer() {
    const want = windowLive() && !!built && built.rows.some(r => r.kind === 'run' && r.ticking);
    if (want && runTimer === null) {
      runTimer = globalThis.setInterval(tick, RUN_TICK_MS);
      tick();
    } else if (!want && runTimer !== null) {
      globalThis.clearInterval(runTimer);
      runTimer = null;
    }
  }

  function tick() {
    if (!windowLive() || !built) {
      syncTimer();
      return;
    }
    const t = Math.max(input ? input.now : 0, now());
    let any = false;
    for (const row of built.rows) {
      if (row.kind !== 'run' || !row.ticking) continue;
      any = true;
      const rec = records.get(row.key);
      if (rec) setText(rec.state, runLine2(row.run, t));
    }
    if (!any) syncTimer();
  }

  /** Status der Liste (role="status"): leeren, dann nach ANNOUNCE_MS schreiben, damit jede Ansage einmal gesprochen wird. */
  function announce(text) {
    if (announceTimer !== null) globalThis.clearTimeout(announceTimer);
    setText(status, '');
    announceTimer = globalThis.setTimeout(() => {
      announceTimer = null;
      setText(status, text);
    }, ANNOUNCE_MS);
  }

  // ---------- Bedienung ----------

  function infoOf(key, source, changed) {
    const row = rowOf(key);
    const info = { key, kind: row ? row.kind : null, source, changed, session: null, project: null, select: null };
    if (row && row.kind === 'all') info.select = { scope: 'all' };
    else if (row && row.kind === 'side') {
      info.side = row.side;
      info.select = { scope: 'side' }; // der Host nimmt die Spalten aus CentralFrameBook
    } else if (row && row.kind === 'project') {
      info.project = row.project;
      info.select = { scope: 'project', key: row.cwd };
    } else if (row && row.kind === 'run') {
      // Lauf: wählt die Sitzung des Laufs; fortgesetzt trägt er die Sitzungszeile im Cockpit (Klick holt es nach vorn).
      info.run = row.run;
      info.session = row.run.live;
      info.select = { scope: 'session', key: row.run.sessionId };
    } else if (row && row.kind === 'tgroup') {
      info.expanded = row.expanded === true;
      info.head = row.head;
    } else if (typeof key === 'string' && key.startsWith('r:') && key.length > 2) {
      // Lauf ohne gezeigte Zeile (Gruppe zu, hinter „weitere“, gefiltert): die Wahl erreicht den Host trotzdem.
      info.kind = 'run';
      info.select = { scope: 'session', key: key.slice(2) };
    } else if (typeof key === 'string' && key.startsWith('s:')) {
      const id = key.slice(2);
      info.kind = 'session';
      info.session = row ? row.session : (input ? input.sessions.find(r => r && r.sessionId === id) ?? null : null);
      info.select = { scope: 'session', key: id };
    }
    return info;
  }

  /**
   * Strg+Klick bzw. Strg+Leertaste auf einen Lauf: ein laufender Lauf ohne Terminal wirkt nicht; sonst wie bei seiner
   * Sitzung – onSideToggle('s:‹id›') mit der Zeile aus den Daten oder einer Zeile der früheren Sitzung im Ordner des Laufs.
   */
  function sideToggleRun(row, source, raise) {
    const view = row.run;
    if (noTerminal(view)) return;
    const id = view.sessionId.toLowerCase();
    const found = input ? input.sessions.find(s => s && typeof s.sessionId === 'string' && s.sessionId.toLowerCase() === id) ?? null : null;
    const session = found ?? { sessionId: view.sessionId, source: 'past', cwd: view.folder, state: 'ended' };
    const key = `s:${session.sessionId}`;
    onSideToggle(key, { key, kind: 'session', source, changed: false, session, project: null, run: view,
      select: { scope: 'session', key: session.sessionId } }, { raise });
  }

  function scrollToRow(rec) {
    if (!scrollWithin(root, rec.node, { block: 'nearest', inline: null })) return;
    const row = rowOf(rec.key);
    const head = row && row.group ? records.get(row.group) : null;
    if (!head) return;
    const box = root.getBoundingClientRect();
    const rect = rec.node.getBoundingClientRect();
    const h = head.node.getBoundingClientRect();
    const top = box.top + (Number.isFinite(root.clientTop) ? root.clientTop : 0) + (h.bottom - h.top);
    if (rect.top < top) root.scrollTop = Math.max(0, root.scrollTop - (top - rect.top));
  }

  function focusRow(key, scroll) {
    const rec = records.get(key);
    if (!rec || rec.kind === 'group') return false;
    focusKey = key;
    markAll();
    rec.node.focus({ preventScroll: true });
    if (scroll) scrollToRow(rec);
    return true;
  }

  function focusList(scroll = true) {
    const key = tabStopKey();
    return key !== null && focusRow(key, scroll);
  }

  function choose(key, source, { scroll = false } = {}) {
    const row = rowOf(key);
    if (!row || !SELECTABLE.has(row.kind)) return false;
    const changed = selectedKey !== key;
    selectedKey = key;
    focusRow(key, scroll);
    onSelect(key, infoOf(key, source, changed));
    return true;
  }

  /** Liegt der Fokus auf einer Zeile unter `key` (Projekt oder Gruppe „Aufgaben“, auch tiefer)? */
  function focusUnder(key) {
    const active = doc ? doc.activeElement : null;
    const rec = active && tree.contains(active) ? recordOf(active) : null;
    for (let row = rec ? rowOf(rec.key) : null; row && row.parent; row = rowOf(row.parent)) if (row.parent === key) return true;
    return false;
  }

  /** Projekt, Kopf der Gruppe „Aufgaben“ oder Abschnitt der Ausgeblendeten auf- bzw. zuklappen; → true, wenn sich etwas änderte. */
  function toggle(key, open) {
    const row = rowOf(key);
    if (!row || !canFold(row)) return false;
    const next = typeof open === 'boolean' ? open : !row.expanded;
    if (next === row.expanded) return false;
    const inside = focusUnder(key);
    if (lastNeedle !== '') {
      if (next) searchCollapsed.delete(key);
      else searchCollapsed.add(key);
    } else {
      expanded.set(key, next);
    }
    if (inside) focusKey = key;
    draw();
    // Die Gruppe sagt es einmal an; Projekte nennen ihren Zustand wie bisher nur über aria-expanded.
    if (row.kind === 'tgroup') announce(next ? RUNS_TEXTS.expandedStatus : RUNS_TEXTS.collapsedStatus);
    onToggle(key, next);
    return true;
  }

  function toggleMore(row) {
    if (showAll.has(row.parent)) showAll.delete(row.parent);
    else showAll.add(row.parent);
    focusKey = row.key;
    draw();
    focusRow(row.key, false);
  }

  function step(current, key) {
    const result = listStep(built ? built.rows : [], current, key);
    if (!result) return;
    if (result.focus) {
      const row = rowOf(result.focus);
      if (row && SELECTABLE.has(row.kind)) choose(result.focus, 'key', { scroll: true });
      else focusRow(result.focus, true);
    } else if (result.expand) toggle(result.expand, true);
    else if (result.collapse) toggle(result.collapse, false);
  }

  function activate(key) {
    const row = rowOf(key);
    if (!row) return;
    if (row.kind === 'more') {
      toggleMore(row);
      return;
    }
    if (isFoldHead(row)) {
      toggle(key); // Eingabe am Kopf klappt nur, wählt nichts und ruft kein onActivate
      return;
    }
    if (!SELECTABLE.has(row.kind)) return;
    if (selectedKey !== key) choose(key, 'key');
    onActivate(key, infoOf(key, 'key', false));
  }

  /** Macht `key` sichtbar: klappt alle Vorfahren auf (Projekt, Gruppe „Aufgaben“) und öffnet „weitere“, wenn es dahinter steht. */
  function revealKey(key) {
    if (!built) return;
    const chain = [];
    for (let k = built.parentOf.get(key); k; k = built.parentOf.get(k)) chain.push(k);
    // Ein ausgeblendetes Projekt ist ein Blatt: nur sein Abschnitt klappt auf.
    if (chain[chain.length - 1] === HIDDEN_KEY) chain.splice(0, chain.length - 1);
    if (chain.length === 0) return;
    let changed = false;
    for (const parent of chain) {
      const head = rowOf(parent);
      if (lastNeedle !== '') {
        if (searchCollapsed.delete(parent)) changed = true;
      } else if (!head || !head.expanded) {
        expanded.set(parent, true);
        changed = true;
      }
    }
    if (built.limited.has(key) && !showAll.has(chain[0])) {
      showAll.add(chain[0]);
      changed = true;
    }
    if (changed) draw();
  }

  /** Strg+Leertaste ohne weitere Zusatztaste. */
  const isCtrlSpace = ev => ev.ctrlKey === true && !ev.altKey && !ev.metaKey && !ev.shiftKey && !ev.isComposing
    && (ev.key === ' ' || ev.key === 'Spacebar' || ev.code === 'Space');
  const isSpace = ev => ev.key === ' ' || ev.key === 'Spacebar';

  tree.addEventListener('keydown', ev => {
    const rec = recordOf(ev.target);
    if (!rec || rec.node !== ev.target || rec.kind === 'group') return;
    if (isCtrlSpace(ev)) {
      if (rec.kind !== 'session' && rec.kind !== 'run') return;
      ev.preventDefault();
      if (ev.repeat) return;
      if (rec.kind === 'session') onSideToggle(rec.key, infoOf(rec.key, 'key', false), { raise: false });
      else if (rowOf(rec.key)) sideToggleRun(rowOf(rec.key), 'key', false);
      return;
    }
    if (ev.isComposing || ev.altKey || ev.ctrlKey || ev.metaKey || ev.shiftKey) return;
    const key = ev.key;
    if (NAV_KEYS.has(key) || key === 'ArrowLeft' || key === 'ArrowRight') {
      ev.preventDefault();
      step(rec.key, key);
    } else if (key === 'Enter') {
      ev.preventDefault();
      if (!ev.repeat) activate(rec.key);
    } else if (isSpace(ev) && isFoldHead(rec)) {
      ev.preventDefault(); // Leertaste am Kopf klappt, ohne Wiederholung; die Liste rollt nicht
      if (!ev.repeat) toggle(rec.key);
    } else if (key === 'Delete') {
      const row = rowOf(rec.key);
      if (!row || row.kind !== 'project' || !isText(row.cwd) || row.hidden) return;
      ev.preventDefault();
      if (!ev.repeat && !row.open) onHide(rec.key, infoOf(rec.key, 'key', false));
    }
  });

  tree.addEventListener('click', ev => {
    const rec = recordOf(ev.target);
    if (!rec || rec.kind === 'group') return;
    const row = rowOf(rec.key);
    if (!row) return;
    if (isFoldHead(row)) {
      // Klick auf den Kopf (ganze Zeile, auch der Pfeil) klappt und wählt nichts; der zweite Klick eines Doppelklicks zählt nicht.
      if (typeof ev.detail === 'number' && ev.detail >= 2) return;
      focusKey = row.key;
      toggle(row.key);
      focusRow(row.key, false);
      return;
    }
    const onChevron = ev.target && typeof ev.target.closest === 'function' && ev.target.closest('.wb-chev');
    if (row.kind === 'project' && row.expandable && onChevron) {
      focusKey = row.key;
      toggle(row.key);
      focusRow(row.key, false);
      return;
    }
    if (row.kind === 'more') {
      toggleMore(row);
      return;
    }
    if (typeof ev.detail === 'number' && ev.detail >= 2) return; // zweiter Klick eines Doppelklicks: wie ein Klick
    if (ev.ctrlKey === true && !ev.altKey && !ev.metaKey && (row.kind === 'session' || row.kind === 'run')) {
      focusRow(row.key, false); // Strg+Klick wählt nicht; die Seite wählt „Nebeneinander“, wenn es entsteht
      if (row.kind === 'session') onSideToggle(row.key, infoOf(row.key, 'pointer', false), { raise: true });
      else sideToggleRun(row, 'pointer', true);
      return;
    }
    choose(row.key, 'pointer');
  });

  tree.addEventListener('focusin', ev => {
    const rec = recordOf(ev.target);
    if (rec && rec.kind !== 'group' && focusKey !== rec.key) {
      focusKey = rec.key;
      markAll();
    }
  });

  const MENU_KINDS = new Set(['project', 'session', 'side', 'run', 'tgroup']);
  attachListMenu(tree, {
    find: target => {
      const rec = recordOf(target);
      return rec && MENU_KINDS.has(rec.kind) ? { row: rec, anchor: rec.node } : null;
    },
    show: (found, place) => {
      if (typeof onContext !== 'function' || !rowOf(found.row.key)) return;
      onContext(found.row.key, infoOf(found.row.key, place.via === 'keyboard' ? 'key' : 'pointer', false),
        Object.assign({}, place, { anchor: found.anchor, fallback: () => focusList(false) }));
    },
    doc,
  });

  root.addEventListener('pointerenter', () => {
    hovering = true;
  });
  root.addEventListener('pointerleave', () => {
    hovering = false;
    if (held() !== true) draw();
  });

  onPress(emptyButton, () => {
    if (emptyAction) onEmptyAction(emptyAction);
  });

  // ---------- Schnittstelle ----------

  function update(next) {
    if (!next || typeof next !== 'object') return;
    const filter = next.filter && typeof next.filter === 'object' ? next.filter : {};
    const needle = typeof filter.query === 'string' ? filter.query.trim().toLowerCase() : '';
    if (needle !== lastNeedle) {
      searchCollapsed.clear();
      lastNeedle = needle;
    }
    input = {
      sessions: Array.isArray(next.sessions) ? next.sessions : [],
      folders: Array.isArray(next.folders) ? next.folders : [],
      selected: next.selected ?? null,
      mode: next.mode === 'time' ? 'time' : 'project',
      filter,
      now: typeof next.now === 'number' && Number.isFinite(next.now) ? next.now : Date.now(),
      tz: next.tz,
      frame: next.frame && typeof next.frame === 'object' ? next.frame : null,
      // Gruppe „Aufgaben“: ohne Liste (undefined) keine Gruppe; tasks = tasks-state.tasks oder null.
      taskRuns: Array.isArray(next.taskRuns) ? next.taskRuns : undefined,
      tasks: Array.isArray(next.tasks) ? next.tasks : null,
      // Ausgeblendete Projekte (central-hidden.js): Liste des Hosts und ob die Läufe lesbar sind.
      hidden: Array.isArray(next.hidden) ? next.hidden : [],
      taskRunsError: next.taskRunsError ?? null,
    };
    if (tree.getAttribute('aria-busy') !== 'false') {
      setAttr(tree, 'aria-busy', 'false');
      setHidden(loading, true);
      setText(status, '');
    }
    draw();
  }

  return {
    update,
    refresh: () => draw(),
    /** Auswahl setzen; keepFocus lässt den Tab-Halt stehen. */
    select(key, { focus = false, reveal = false, keepFocus = false } = {}) {
      if (!isText(key)) return false;
      // Eine Sitzung, die als Lauf steht, ist ihre Laufzeile.
      const target = runKeyOf(built, key) ?? key;
      if (reveal) revealKey(target);
      selectedKey = target;
      if (!keepFocus) focusKey = target;
      markAll();
      if (focus) return focusRow(target, true);
      return isFocusable(target);
    },
    /** Projekt oder Kopf der Gruppe „Aufgaben“ auf- bzw. zuklappen (Kontextmenü der Seite); → true, wenn sich etwas änderte. */
    toggle: (key, open) => toggle(key, open),
    /** Zeitgeber „läuft seit“ neu prüfen, nachdem sich data-window oder die Sichtbarkeit geändert hat (central-page.js). */
    syncTimer: () => syncTimer(),
    focus: () => (built ? focusList(true) : false),
    /** Zeigt die Liste nur ihren leeren Zustand (kein Projekt, keine Sitzung)? Kennzeichen am Band. */
    empty: () => !!(built && built.empty),
    get selected() {
      return selectedKey;
    },
    keys: () => (built ? built.rows.filter(r => r.kind !== 'group').map(r => r.key) : []),
    rowOf,
    contains: node => root.contains(node),
  };
}
