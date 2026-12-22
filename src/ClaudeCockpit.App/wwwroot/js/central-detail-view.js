// central-detail-view.js – reine Aufbereitung der Detailseite der Zentrale: Sitzung, Projekt, „Alle Projekte“, Willkommen,
//                          Laden, „Nebeneinander“
// Zweck: macht aus Auswahl und Stand die Ansicht der Detailseite – nur Daten, ohne DOM und ohne Uhr (now und tz kommen vom
//        Aufrufer). central-detail.js zeichnet sie blockweise und reicht jeden Namen dieses Moduls unverändert
//        weiter (export … from); die Rahmenlogik steht in central-side.js.
// Stand: 2026-12-22

import { formatTokens } from './usage-format.js';
import {
  contextView, filterCentralRows, filterFolders, folderKey, folderNames, formatState, frameLage, groupByProject, longWhenText, projectName,
  sessionTitle, sideView, sortSessions, stateChip, whenText,
} from './central-format.js';
import { listEmptyView } from './central-list.js';
import {
  NO_CLAUDE_REASON, detailAction as action, frameActions, frontTitle, rowTarget, sideDetailView, sideMenuEntry,
} from './central-side.js';
import { tasksDigest, tasksScope } from './central-tasks-format.js';
import { artifactsDigest, artifactsScope } from './central-artifacts-format.js';
import { RUNS_TEXTS, runningFor } from './central-runs.js';
import { formatCost, formatDuration } from './tasks-format.js';
import { TALKS_TEXTS, TALK_ICONS, spotsView } from './central-talks-format.js';
import { statsSessionFigures } from './central-stats-session.js';
import { centralDetailTexts } from './texts/central-detail.js';
import { centralListTexts } from './texts/central-list.js';
import { centralTalksTexts } from './texts/central-talks.js';

/** Symbole der Detailseite. */
export const DETAIL_ICONS = Object.freeze({
  front: '\uE7C4', play: '\uE768', add: '\uE710', history: '\uE81C', explorer: '\uE838', copy: '\uE8C8', hide: '\uED1A', unhide: '\uE890',
  folder: '\uE8B7', all: '\uE8A9', more: '\uE712', info: '\uE946', warn: '\uE7BA', error: '\uEA39', check: '\uE73E',
  link: '\uE71B', background: '\uE81E', terminal: '\uE756', ended: '\uE71A', waiting: '\uEA8F', refresh: '\uE72C',
  down: '\uE70D', right: '\uE76C',
  side: '\uF57C', release: '\uE78B', reframe: '\uE944', sideRemove: '\uE738', close: '\uE711', inFrame: '\uE9A6',
  // Gruppe „Aufgaben“ (Gestaltungsnachtrag „Gruppe Aufgaben“ 4.8): Chip „Lauf einer Aufgabe“, „Zur Aufgabe“, „Im Gespräch fortsetzen“
  taskRun: '\uE787', toTask: '\uE72B', continue: '\uE8BD',
});
const D = centralDetailTexts;
const L = centralListTexts;
const PERIOD_WORDS = centralTalksTexts.periods;   // Zeiträume nur hier
export const ELSEWHERE_REASON = D.reasons.elsewhere;
export const NO_FOLDER_REASON = D.reasons.noFolder;
/** Verwaiste Hintergrund-Sitzung (open gone): weder fortsetzen noch anhängen. */
const GONE_REASON = D.reasons.gone;
export const NO_BACKGROUND_REASON = D.reasons.noBackground;
export const ATTACH_HINT = D.attach.hint;
/** Kasten „Ordner unbekannt“. */
export const NO_FOLDER_TEXT = D.callouts.noFolderText;
/** Zeilen einer Tabelle vor „Alle n zeigen“ (6.7). */
export const TABLE_LIMIT = 20;
export const RECENT_LIMIT = 10;
export { LOG_CLAMP_LINES, LOG_LINE_CHARS, logLines } from './central-format.js';

const I = DETAIL_ICONS;
const LIVE = new Set(['cockpit', 'terminal', 'background']);
const RUN_BOX_STATES = new Set(['error', 'timeLimit', 'budgetLimit', 'toolDenied']);   // Kasten der Seite eines Laufs
const NO_CONVERSATION = Object.freeze({ level: 'info', icon: '\uE946', title: D.callouts.noConversationTitle, text: D.callouts.noConversationText });
const STALE_TEXT = D.callouts.staleText;
const PROJECT_EMPTY = D.hints.projectEmpty;

const isText = value => typeof value === 'string' && value !== '';
const isPid = row => !!row && typeof row.sessionId === 'string' && row.sessionId.startsWith('pid:');
const pidOf = row => {
  if (Number.isInteger(row.pid) && row.pid > 0) return row.pid;
  const n = Number(String(row.sessionId).slice(4));
  return Number.isInteger(n) && n > 0 ? n : null;
};


// ---------- Sitzung ----------

/** Haupt- und weitere Aktionen einer Sitzung (6.6). */
export function sessionActions(row, { canStart = true, frame = null, sessions = [], folders = [] } = {}) {
  const r = row && typeof row === 'object' ? row : {};
  const id = isText(r.sessionId) ? r.sessionId : '';
  const pid = isPid(r);
  const cwd = isText(r.cwd) ? r.cwd : null;
  const noStart = canStart === false ? NO_CLAUDE_REASON : null;
  const lage = frameLage(r, frame);
  const target = rowTarget(r);
  const ctx = { frame, sessions, folders };   // Rahmen (central-side.js, Tabelle 4.3)
  let primary;
  let hint = '';
  let frameActs = [];
  if (r.open === 'inCockpit') {
    const n = pid ? pidOf(r) : null;
    const column = !!lage && lage.kind === 'column' && target !== null;
    primary = action('front', L.side.frontAction, I.front, {
      primary: true, title: frontTitle(lage),
      message: column ? { type: 'central-side-front', fields: target } : { type: 'central-front', fields: pid ? { pid: n } : { sessionId: id } },
      reason: pid && n === null ? ELSEWHERE_REASON : null,
    });
    frameActs = frameActions(r, ctx);
  } else if (r.open === 'backgroundRunning') {
    const bg = isText(r.backgroundId) ? r.backgroundId : null;
    primary = action('attach', D.actions.attach, I.link, {
      primary: true, start: true, reason: noStart ?? (cwd ? null : NO_FOLDER_REASON) ?? (bg ? null : NO_BACKGROUND_REASON),
      message: { type: 'central-attach', fields: { backgroundId: bg, cwd } },
    });
    hint = ATTACH_HINT;
  } else if (r.open === 'elsewhere' || r.open === 'gone') {
    primary = action('resume', D.actions.resume, I.play, {
      primary: true, start: true, reason: r.open === 'gone' ? GONE_REASON : ELSEWHERE_REASON,
      message: { type: 'central-resume', fields: { sessionId: id } },
    });
  } else if (pid) {
    primary = action('new', D.actions.newSession, I.add, {
      primary: true, start: true, reason: noStart ?? (cwd ? null : NO_FOLDER_REASON), message: { type: 'central-new', fields: { cwd } },
    });
  } else {
    primary = action('resume', D.actions.resume, I.play, {
      primary: true, start: true, reason: noStart ?? (cwd ? null : NO_FOLDER_REASON),
      message: { type: 'central-resume', fields: { sessionId: id } },
    });
    // ruhend mit Ordner (4.3): „Nebeneinander“ setzt fort, in einer Spalte („Startet …“)
    if (cwd) frameActs = frameActions(r, ctx, { resting: true, reason: noStart });
  }
  const others = [...frameActs, action('reveal', L.runs.actionExplorer, I.explorer, {
    reason: cwd ? null : NO_FOLDER_REASON, message: { type: 'central-reveal', fields: { cwd } },
  })];
  if (!pid && id !== '') others.push(action('copy', L.runs.actionCopyId, I.copy, { message: { type: 'central-copy-id', fields: { sessionId: id } } }));
  return { primary, others, hint };
}

/** Kasten einer Sitzung (6.6, Vorrang von oben) oder null. */
export function sessionCallout(row) {
  const r = row && typeof row === 'object' ? row : {};
  if (r.open === 'gone') {
    const C = D.callouts;
    const remove = isText(r.backgroundId) ? C.goneRemoveWithId({ id: r.backgroundId }) : C.goneRemoveNoId;
    return { level: 'info', icon: I.background, title: L.chip.unopenable, text: C.goneText({ remove }) };
  }
  if (!isText(r.cwd)) return { level: 'warn', icon: I.warn, title: L.list.unknownFolder, text: NO_FOLDER_TEXT };
  if (r.attached === true) {
    return { level: 'info', icon: I.link, title: L.marks.attachedTitle, text: D.callouts.attachedText };
  }
  if (r.open === 'elsewhere') {
    return { level: 'info', icon: I.info, title: D.callouts.elsewhereTitle, text: D.callouts.elsewhereText({ waiting: r.state === 'waiting' }) };
  }
  if (r.open === 'backgroundRunning') {
    return { level: 'info', icon: I.background, title: L.marks.backgroundTitle, text: D.callouts.backgroundText };
  }
  if (r.state === 'ended' && (r.endedCockpit === true || (r.source === 'cockpit' && isPid(r)))) {
    if (isPid(r) && r.endHint === 'no-conversation') return { ...NO_CONVERSATION };
    return { level: 'info', icon: I.ended, title: D.callouts.endedTitle, text: isPid(r) ? D.callouts.endedPid : D.callouts.endedText };
  }
  if (r.state === 'waiting') {
    const C = D.callouts;
    if (r.waitingFor === 'permission') return { level: 'warn', icon: I.waiting, title: C.permissionTitle, text: C.permissionText };
    if (r.waitingFor === 'question') return { level: 'warn', icon: I.waiting, title: C.questionTitle, text: C.questionText };
    if (isText(r.waitingFor)) return { level: 'warn', icon: I.waiting, title: C.waitingTitle, text: r.waitingFor };
  }
  return null;
}

export function sessionChips(row, now, tz, frame = null) {
  const r = row && typeof row === 'object' ? row : {};
  const state = formatState(r);
  const chips = [{ state: true, cls: state.cls, icon: state.icon, text: stateChip(r, now, tz), spin: state.cls === 'running' }];
  if (r.attached === true) chips.push({ state: false, icon: I.link, text: L.marks.attached });
  else if (r.source === 'cockpit' && r.open === 'inCockpit') chips.push({ state: false, icon: I.front, text: D.chips.inCockpit });
  else if (r.source === 'terminal') chips.push({ state: false, icon: I.terminal, text: L.marks.terminal });
  else if (r.source === 'background' || r.open === 'gone') chips.push({ state: false, icon: I.background, text: L.marks.background });
  const lage = frameLage(r, frame);
  if (lage) chips.push({ state: false, lage: true, icon: lage.chipIcon, text: lage.chip });
  return chips;
}

/** Lebend: Quelle Cockpit, Terminal oder Hintergrund und nicht beendet. */
function isLive(row) {
  const cls = formatState(row).cls;
  return LIVE.has(row.source) && cls !== 'ended' && cls !== 'past';
}

/**
 * Kennzahlen oder null.
 */
export function sessionFigures(row, state = null) {
  const r = row && typeof row === 'object' ? row : {};
  const live = isLive(r);
  const first = live ? liveFigures(r) : null;
  const more = statsSessionFigures(r, state, live);
  if (!more) return first;
  return first ? [...first, ...more] : more;
}

function liveFigures(r) {
  const F = D.figures;
  const model = isText(r.model) ? r.model : null;
  const effort = isText(r.effort) ? r.effort : null;
  const used = r.source === 'cockpit' && r.context && typeof r.context.used === 'number' && Number.isFinite(r.context.used) ? r.context.used : null;
  const ultracode = r.ultracode === true;
  if (model === null && effort === null && used === null && !ultracode) return null;
  const view = contextView(r);
  let context;
  if (view) {
    context = { key: 'context', label: F.context, value: L.side.percent({ n: view.percent }), sub: F.ofSize({ used: formatTokens(used), size: formatTokens(r.context.size) }),
      bar: { percent: Math.min(100, view.percent), level: view.level } };
  } else if (used !== null) {
    context = { key: 'context', label: F.context, value: formatTokens(used), sub: F.sizeUnknown, bar: null };
  } else {
    context = { key: 'context', label: F.context, value: '–', sub: F.unknown, bar: null };
  }
  return [
    { key: 'model', label: F.model, value: model ?? '–', sub: model ? F.byStatusLine : F.unknown, bar: null },
    { key: 'effort', label: F.effort, value: effort ?? '–', sub: ultracode ? F.ultracodeOn : effort ? F.current : F.unknown, bar: null },
    context,
  ];
}

/** Kennung einer Zeile pid:‹pid› für die Fakten. */
function pidIdText(r) {
  if (r.attached === true) return D.facts.idNoneAttached;
  if (r.endHint === 'no-conversation') return D.facts.idNoneNoConversation;
  return D.facts.idNoneYet;
}

/** Fakten (6.6): Ordner, Branch, Zuletzt aktiv, Kennung, Quelle. */
export function sessionFacts(row, { selected = null, now, tz } = {}) {
  const r = row && typeof row === 'object' ? row : {};
  const cwd = isText(r.cwd) ? r.cwd : null;
  const branch = selected && selected.scope === 'session' && selected.key === r.sessionId && isText(selected.branch) ? selected.branch : null;
  const when = longWhenText(r.lastActivity, now, tz);
  const pid = isPid(r);
  const FA = D.facts;
  const process = Number.isInteger(r.pid) ? FA.cockpitProcess({ pid: r.pid }) : FA.cockpit;
  let source;
  if (r.source === 'cockpit') source = process;
  else if (r.source === 'terminal') source = FA.otherProgram;
  else if (r.source === 'background' || r.open === 'gone') source = isText(r.backgroundId) ? FA.backgroundSessionId({ id: r.backgroundId }) : FA.backgroundSession;
  else if (r.source === 'past') source = r.endedCockpit === true ? process : FA.earlierLog;
  else source = isText(r.source) ? r.source : FA.unknown;
  return [
    { key: 'folder', label: FA.folder, value: cwd ?? FA.unknown, mono: cwd !== null, muted: cwd === null },
    { label: FA.branch, value: branch ?? '–', mono: branch !== null, muted: branch === null, branch: branch !== null },
    { label: FA.lastActive, value: when || FA.unknown, muted: !when },
    { key: 'id', label: FA.id, value: pid ? pidIdText(r) : r.sessionId, mono: !pid, muted: pid },
    { key: 'source', label: FA.source, value: source },
  ];
}

// ---------- Projekt ----------

/** Jüngste Sitzung eines Projekts nach letzter Aktivität oder null; verwaiste (open gone) zählen nicht. */
export function latestSession(sessions) {
  let best = null;
  let bestMs = null;
  for (const s of Array.isArray(sessions) ? sessions : []) {
    if (!s || typeof s !== 'object' || s.open === 'gone') continue;
    const ms = typeof s.lastActivity === 'string' ? Date.parse(s.lastActivity) : NaN;
    const value = Number.isFinite(ms) ? ms : null;
    if (best === null || (value !== null && (bestMs === null || value > bestMs))) {
      best = s;
      bestMs = value;
    }
  }
  return best;
}

/**
 * „Neue Sitzung“ zuerst: ohne Sitzung im Projekt (nur verwaiste zählen wie keine, der Host übergeht sie bei „Letzte fortsetzen“)
 * oder mit endHint no-conversation an der jüngsten.
 */
function newFirst(project, latest) {
  return !Array.isArray(project.sessions) || !project.sessions.some((s) => s && s.open !== 'gone')
    || (!!latest && latest.endHint === 'no-conversation');
}

/**
 * „Projekt ausblenden“ bzw. an einem ausgeblendeten „Wieder einblenden“; ohne Ordner null. Bei offener
 * Sitzung gesperrt mit Grund: sie holte das Projekt sofort zurück.
 */
export function visibilityAction(project) {
  const p = project && typeof project === 'object' ? project : {};
  if (!isText(p.cwd)) return null;
  const fields = { cwd: p.cwd };
  if (p.hidden === true) return action('unhide', D.actions.unhide, I.unhide, { message: { type: 'central-unhide', fields } });
  return action('hide', D.actions.hide, I.hide, { reason: p.open === true ? D.actions.hideOpen : null, message: { type: 'central-hide', fields } });
}

/** Aktionen eines Projekts (6.7). */
export function projectActions(project, latest, { canStart = true } = {}) {
  const p = project && typeof project === 'object' ? project : {};
  const cwd = isText(p.cwd) ? p.cwd : null;
  const noStart = canStart === false ? NO_CLAUDE_REASON : null;
  const visibility = visibilityAction(p);
  if (p.exists === false) {
    const list = visibility ? [visibility] : [];
    list.push(action('open-folder', D.actions.openFolder, I.add, { reason: noStart, message: { type: 'central-open-folder', fields: {} } }));
    return list;
  }
  const cont = action('continue-last', D.actions.continueLast, I.history, {
    start: true, reason: noStart, message: { type: 'central-continue-last', fields: { cwd } } });
  const neu = action('new', D.actions.newSession, I.add, { start: true, reason: noStart, message: { type: 'central-new', fields: { cwd } } });
  const list = newFirst(p, latest) ? [{ ...neu, primary: true }, cont] : [{ ...cont, primary: true }, neu];
  list.push(action('reveal', L.runs.actionExplorer, I.explorer, { message: { type: 'central-reveal', fields: { cwd } } }));
  if (visibility) list.push(action('more', D.actions.more, I.more, { menu: true }));
  return list;
}

/** Kasten eines Projekts (6.7) oder null. */
export function projectCallout(project, latest) {
  if (project && project.exists === false) {
    return { level: 'warn', icon: I.warn, title: L.list.folderMissing,
      text: D.callouts.projectMissingText };
  }
  if (latest && latest.endHint === 'no-conversation') return { ...NO_CONVERSATION };
  return null;
}

/** Einträge des Kontextmenüs einer Zeile (6.10): { items, actions } – items für context-menu.js, actions je id. */
export function rowMenuItems(info, { canStart = true, latest = null, frame = null, sessions = [], folders = [] } = {}) {
  const items = [];
  const actions = new Map();
  const add = (a, hint = '', shortcut = '') => {
    actions.set(a.act, a);
    items.push({ id: a.act, label: a.label, disabled: a.reason !== null, title: a.reason ?? '', hint, shortcut });
  };
  if (info && info.kind === 'session' && info.session) {
    const set = sessionActions(info.session, { canStart, frame, sessions, folders });
    if (set.primary.act === 'front') add(set.primary, D.actions.hintEnter, 'Enter');
    else add(set.primary);
    items.push({ kind: 'separator' });
    // Rahmen (4.6): „Nebeneinander“ als Haken, dann „Lösen“ bzw. „In den Rahmen“; danach Explorer und Kennung.
    const side = sideMenuEntry(info.session, { canStart, frame, sessions, noStartReason: NO_CLAUDE_REASON });
    if (side) {
      add(side.action, D.actions.hintCtrlSpace, 'Control+Space');
      Object.assign(items[items.length - 1], { kind: 'check', checked: side.checked });
    }
    const place = set.others.find(a => a.act === 'release' || a.act === 'reframe');
    if (place) add(place);
    if (side || place) items.push({ kind: 'separator' });
    for (const a of set.others.filter(x => x.act === 'reveal' || x.act === 'copy')) add(a);
  } else if (info && info.kind === 'side') {
    // Zeile „Nebeneinander“ (4.6)
    add(action('side-front', L.side.allFront, I.front, { message: { type: 'central-side-front', fields: {} } }), D.actions.hintEnter, 'Enter');
    add(action('side-end', L.side.end, I.close, { message: { type: 'central-side-end', fields: {} } }));
  } else if (info && info.kind === 'project' && info.project) {
    if (info.project.exists !== false) {
      // Dieselbe Folge wie die Detailseite: „Neue Sitzung“ zuerst ohne Sitzung bzw. bei no-conversation.
      const list = projectActions(info.project, latest, { canStart }).filter(a => a.act !== 'more');
      for (const a of list.filter(x => x.act !== 'reveal')) add({ ...a, primary: false });
      items.push({ kind: 'separator' });
      add(list.find(a => a.act === 'reveal'));
    }
    const visibility = visibilityAction(info.project);
    if (visibility) {
      if (items.length > 0) items.push({ kind: 'separator' });
      if (visibility.act === 'hide') add(visibility, D.actions.hintDelete, 'Delete');
      else add(visibility);
    }
  }
  return { items, actions };
}

/** Satz einer leeren Tabelle bzw. Übersicht oder null. */
export function emptyView({ shown = 0, total = 0, filter = null, project = false } = {}) {
  if (shown > 0) return null;
  if (project && total === 0) return { title: PROJECT_EMPTY, text: '', action: null };
  const view = listEmptyView({ shown: 0, total, folders: project ? 1 : total, filter });
  if (!view) return null;
  if (view.kind === 'none' && project) return { title: PROJECT_EMPTY, text: '', action: null };
  // Die Gruppe „In Gesprächen“ zeigt Treffer: der Satz weist auf sie hin.
  const talks = view.kind === 'query' && !!filter && filter.fullText === true && filter.talkHits === true;
  return { title: view.title, text: talks ? TALK_HITS_NOTE : view.text, action: view.action };
}

/** Hinweis der Detailseite neben Treffern in Gesprächen. */
const TALK_HITS_NOTE = D.hints.talkHits;

// ---------- Tabellen und Ansichten ----------

function tableRow(s, { project = false, names = null, frame = null } = {}, now, tz) {
  const state = formatState(s);
  const ctx = state.cls === 'ended' || state.cls === 'past' ? null : contextView(s);
  const name = projectName(s.cwd, names);
  const lage = frameLage(s, frame);
  return {
    key: `s:${s.sessionId}`, title: sessionTitle(s), cls: state.cls, icon: state.icon, spin: state.cls === 'running', word: state.label,
    mark: state.mark ? { icon: state.mark.icon, title: state.mark.title, label: state.mark.label } : null,
    lage: lage ? { kind: lage.kind, filled: lage.filled, glyph: lage.glyph, digit: lage.digit, title: lage.title, word: lage.word } : null,
    project: project ? name : null, when: whenText(s.lastActivity, now, tz), ctx: ctx ? { percent: Math.min(100, ctx.percent), level: ctx.level } : null,
  };
}

/** Tabelle: nur die gezeigten Zeilen werden aufbereitet; total bleibt die Zahl aller. */
function table(key, rows, { project = false, limit = TABLE_LIMIT, names = null, empty = null, showAll = null, frame = null } = {}, now, tz) {
  const all = showAll instanceof Set && showAll.has(key);
  const shown = all ? rows : rows.slice(0, limit);
  return { key, project, limit, all, total: rows.length, empty, rows: shown.map(s => tableRow(s, { project, names, frame }, now, tz)) };
}


const NO_ACTIONS = Object.freeze({ primary: null, others: [], hint: '' });

function staleCallout(kind) {
  return { level: 'info', icon: I.info, title: kind === 'project' ? D.callouts.staleProject : D.callouts.staleSession,
    text: STALE_TEXT };
}

const lowerId = value => (isText(value) ? value.toLowerCase() : '');
const periodOf = ctx => (ctx.filter && typeof ctx.filter.period === 'string' ? ctx.filter.period : 'all');

/** Kurzform „Artefakte“ eines Umfangs oder null. */
function digestOf(ctx, key, refs = {}) {
  return artifactsDigest(ctx.artifacts, artifactsScope(key, refs), { period: periodOf(ctx), now: ctx.now, tz: ctx.tz, names: folderNames(ctx.folders) });
}

/** Fundstellen des gewählten Treffers, wenn er diese Sitzung ist und der Suchtext gleich blieb, sonst null. */
function spotsOf(ctx, id) {
  const talk = ctx.talk;
  if (!talk || !isText(talk.query) || !talk.hit || lowerId(talk.hit.sessionId) !== lowerId(id)) return null;
  const spots = spotsView(talk.hit, talk.query, { now: ctx.now, tz: ctx.tz });
  // „Im Archiv öffnen“: nur bei lesbarem Archiv (filter.fullText aus central-archive), sonst ohne Ziel und damit ohne Knopf.
  return ctx.filter && ctx.filter.fullText === true ? spots : { ...spots, archiveKey: null };
}

function sessionView(row, ctx, stale = false) {
  const state = formatState(row);
  const figures = sessionFigures(row, stale ? null : ctx.stats ?? null); // gerade nicht in der Liste: wie bisher
  return {
    kind: 'session', key: `s:${row.sessionId}`, id: row.sessionId, stale, title: sessionTitle(row), cls: state.cls, icon: state.icon,
    spin: state.cls === 'running', chips: sessionChips(row, ctx.now, ctx.tz, ctx.frame), callout: stale ? staleCallout('session') : sessionCallout(row),
    actions: stale ? NO_ACTIONS : sessionActions(row, { canStart: ctx.canStart, frame: ctx.frame, sessions: ctx.sessions, folders: ctx.folders }),
    figures, statsShow: !!figures && figures.some(f => f.stats === true),
    facts: sessionFacts(row, { selected: ctx.selected, now: ctx.now, tz: ctx.tz }), messages: !isPid(row),
    spots: spotsOf(ctx, row.sessionId),
    artifacts: digestOf(ctx, `s:${row.sessionId}`, { sessions: [row] }),
  };
}

/**
 * Seite einer Sitzung, die nur das Archiv kennt: aus dem Treffer gebaut wie eine frühere Sitzung; Chips „Früher,
 * zuletzt aktiv ‹Zeit›“ und „aus dem Archiv“, Fakten Ordner, Kennung, Quelle „Agenten-Archiv“; Aktionen „Fortsetzen“ (der Host nimmt den
 * Ordner aus dem Treffer), „Im Explorer zeigen“, „Kennung kopieren“ – kein Rahmen (die Liste kennt die Sitzung nicht), keine Nachrichten.
 */
function archiveSessionView(hit, ctx) {
  const row = { sessionId: hit.sessionId, source: 'past', open: 'notOpen', state: 'ended', cwd: isText(hit.cwd) ? hit.cwd : null,
    title: isText(hit.title) ? hit.title : null, lastActivity: isText(hit.newest) ? hit.newest : null, waitingFor: null, pid: null, context: null,
    model: null, effort: null, backgroundId: null, endHint: null, attached: false, endedCockpit: false };
  const base = sessionView(row, { ...ctx, frame: null });
  const facts = base.facts.filter(f => f.key === 'folder' || f.key === 'id' || f.key === 'source')
    .map(f => (f.key === 'source' ? { ...f, value: TALKS_TEXTS.source } : f));
  return {
    ...base, archive: true, figures: null, statsShow: false, messages: false, facts,
    chips: [...base.chips.filter(c => c.state), { state: false, icon: TALK_ICONS.archive, text: TALKS_TEXTS.fromArchive }],
    actions: { ...base.actions, others: base.actions.others.filter(a => a.act === 'reveal' || a.act === 'copy') },
  };
}

/** Der Lauf zu einer Sitzungskennung (ohne Groß-/Kleinschreibung) oder null. */
function runOf(runs, id) {
  const wanted = lowerId(id);
  return wanted === '' ? null : runs.find(r => lowerId(r.sessionId) === wanted) ?? null;
}

/**
 * Seite eines Laufs einer automatischen Aufgabe (Gestaltungsnachtrag „Gruppe Aufgaben“ 4.8, 7): Kopf wie bei einer Sitzung, Titel = Name der
 * Aufgabe, Chips „Lauf einer Aufgabe“, Zustand, fortgesetzt „Im Cockpit offen“ und Lage; Kasten bei Problem bzw. laufend; Aktionen
 * „Im Gespräch fortsetzen“ (gesperrt, solange er läuft) bzw. „Cockpit nach vorn“, „Zur Aufgabe“ (gesperrt, wenn es sie nicht mehr gibt),
 * „Im Explorer zeigen“, „Kennung kopieren“; Fakten nur aus den Daten des Laufs und des letzten tasks-state; „Letzte Nachrichten“.
 */
function runView(run, ctx) {
  const T = RUNS_TEXTS;
  const look = run.look;
  const cls = String(look.cls).replace(/^wb-st--/, '');
  const live = run.live && run.open === 'inCockpit' ? run.live : null;
  const running = run.state === 'running' && live === null;
  const folder = isText(run.folder) ? run.folder : null;
  const noStart = ctx.canStart === false ? NO_CLAUDE_REASON : null;
  const primary = live
    ? sessionActions(live, { canStart: ctx.canStart, frame: ctx.frame, sessions: ctx.sessions, folders: ctx.folders }).primary
    : action('run-continue', T.actionContinue, I.continue, { primary: true, start: true,
      reason: running ? T.lockedNotEnded : noStart ?? (folder ? null : NO_FOLDER_REASON),
      message: { type: 'central-resume', fields: { sessionId: run.sessionId } } });
  const others = [
    { ...action('run-task', T.actionTask, I.toTask, { reason: run.taskGone ? T.lockedGone : null }), task: { taskId: run.taskId, runId: run.runId } },
    action('reveal', T.actionExplorer, I.explorer, { reason: folder ? null : NO_FOLDER_REASON, message: { type: 'central-reveal', fields: { cwd: folder } } }),
    action('copy', T.actionCopyId, I.copy, { message: { type: 'central-copy-id', fields: { sessionId: run.sessionId } } }),
  ];
  const chips = [{ icon: I.taskRun, text: T.chip }, { state: true, cls, icon: look.icon, text: look.word, spin: look.spin === true }];
  if (live) {
    chips.push({ icon: I.front, text: T.markCockpit });
    const lage = frameLage(live, ctx.frame);
    if (lage) chips.push({ state: false, lage: true, icon: lage.chipIcon, text: lage.chip });
  }
  let callout = null;
  if (running) callout = { level: 'info', icon: I.info, title: T.runningBox, text: T.runningBoxHint };
  else if (!live && RUN_BOX_STATES.has(run.state)) {
    const hard = run.state === 'error';
    callout = { level: hard ? 'error' : 'warn', icon: hard ? I.error : I.warn, title: look.word, text: T.problemBox };
  }
  const names = folderNames(ctx.folders);
  const duration = running ? runningFor(run.started, ctx.now) : formatDuration(run.durationMs);
  const cost = formatCost(run.costUsd);
  const started = longWhenText(run.started, ctx.now, ctx.tz);
  const FA = D.facts;
  const facts = [
    { label: FA.task, value: run.name || FA.unknown, muted: !run.name },
    { label: L.list.projectWord, value: folder ? projectName(folder, names) : FA.unknown, muted: folder === null },
    { key: 'folder', label: FA.folder, value: folder ?? FA.unknown, mono: folder !== null, muted: folder === null },
    { label: FA.started, value: started || FA.unknown, muted: !started },
    { label: FA.duration, value: duration || '–', muted: !duration },
    { label: FA.cost, value: cost || '–', muted: !cost },
    { label: FA.result, value: run.summary ?? '–', muted: run.summary === null },
    { key: 'id', label: FA.id, value: run.sessionId, mono: true },
  ];
  return {
    kind: 'run', key: `s:${run.sessionId}`, id: run.sessionId, title: run.name || T.chip, cls, icon: look.icon, spin: look.spin === true, chips, callout,
    actions: { primary, others, hint: '' }, figures: null, statsShow: false, facts, messages: true, spots: null,
    artifacts: digestOf(ctx, `s:${run.sessionId}`, { sessions: [live ?? { sessionId: run.sessionId, cwd: folder }] }),
  };
}

function projectView(p, ctx, stale = false) {
  const latest = latestSession(p.sessions);
  const chips = [{ mono: true, text: p.cwd }];
  if (isText(p.branch)) chips.push({ mono: true, branch: true, text: p.branch });
  if (p.exists === false) chips.push({ state: true, cls: 'ended', icon: I.warn, text: L.list.notFound });
  const all = Array.isArray(p.sessions) ? p.sessions : [];
  const rows = sortSessions(filterCentralRows(all, ctx.filter, ctx.now, ctx.tz));
  // Projekt nur mit Läufen automatischer Aufgaben: die Sitzungen zählen ohne Läufe, der Satz erklärt die leere Tabelle.
  const runCount = Array.isArray(p.runs) ? p.runs.length : 0;
  const empty = all.length === 0 && runCount > 0 ? { title: RUNS_TEXTS.onlyRuns, text: '', action: null }
    : emptyView({ shown: rows.length, total: all.length, filter: ctx.filter, project: true });
  return {
    runsHint: runCount > 0 ? RUNS_TEXTS.onlyRunsHint : null,
    kind: 'project', key: p.key, stale, title: p.name, chips, callout: stale ? staleCallout('project') : projectCallout(p, latest),
    actions: stale ? [] : projectActions(p, latest, { canStart: ctx.canStart }),
    table: table(`project:${p.key}`, rows, { empty, showAll: ctx.showAll, frame: ctx.frame }, ctx.now, ctx.tz),
    // Kurzform „Aufgaben“: Aufgaben genau dieses Ordners, ohne Aufgaben null.
    tasks: tasksDigest(ctx.tasks, tasksScope(p.key, { projects: [p] }), ctx.now),
    // Kurzform „Artefakte“: Artefakte aus Sitzungen genau dieses Ordners, ohne Artefakte null.
    artifacts: digestOf(ctx, p.key, { projects: [p] }),
  };
}

function allView(ctx) {
  const shown = path => !ctx.hiddenKeys.has(folderKey(path));
  const sessions = ctx.sessions.filter(s => shown(s?.cwd));
  const rows = filterCentralRows(sessions, ctx.filter, ctx.now, ctx.tz);
  const projects = groupByProject(rows, filterFolders(ctx.folders.filter(f => shown(f?.path)), ctx.filter), ctx.now, { selected: ctx.selected, tz: ctx.tz })
    .filter(p => !p.unknown).length;
  const period = ctx.filter && Object.prototype.hasOwnProperty.call(PERIOD_WORDS, ctx.filter.period) ? ctx.filter.period : 'all';
  const names = folderNames(ctx.folders);
  const by = cls => sortSessions(rows.filter(s => {
    const c = formatState(s).cls;
    return cls === 'recent' ? !['waiting', 'running', 'done'].includes(c) : c === cls;
  }));
  const groups = [
    ['waiting', D.callouts.waitingTitle, TABLE_LIMIT], ['running', L.chip.running, TABLE_LIMIT], ['done', L.chip.done, TABLE_LIMIT],
    ['recent', D.groups.recent, RECENT_LIMIT],
  ].map(([cls, title, limit]) => ({ title, table: table(`all:${cls}`, by(cls), { project: true, limit, names, showAll: ctx.showAll, frame: ctx.frame },
    ctx.now, ctx.tz) }))
    .filter(g => g.table.total > 0);
  // Nur ausgeblendete Sitzungen und kein Filter, der etwas wegnimmt: kein leerer Satz (wie die Liste).
  const onlyHidden = sessions.length === 0 && ctx.sessions.length > 0 && ctx.filter.onlyActive !== true
    && !(typeof ctx.filter.query === 'string' && ctx.filter.query.trim() !== '');
  return {
    kind: 'all', key: 'all', title: L.list.allProjects,
    chips: [{ text: D.groups.projectCount({ n: projects }) },
      { text: `${L.list.sessionCount({ n: rows.length })} ${PERIOD_WORDS[period]}` }],
    actions: [action('open-folder', D.actions.openFolder, I.add, { primary: true, reason: ctx.canStart === false ? NO_CLAUDE_REASON : null,
      message: { type: 'central-open-folder', fields: {} } })],
    groups, empty: groups.length === 0 && !onlyHidden ? emptyView({ shown: 0, total: ctx.sessions.length, filter: ctx.filter }) : null,
    tasks: tasksDigest(ctx.tasks, tasksScope('all'), ctx.now), // Kurzform „Aufgaben“ über alle Aufgaben (4.14)
    artifacts: digestOf(ctx, 'all'), // Kurzform „Artefakte“ über alle Projekte, mit Projekt je Zeile
  };
}

/** Ansicht der Detailseite für die Auswahl (Regeln im Kopf). */
export function buildDetailView(selection, ctx) {
  const c = ctx && typeof ctx === 'object' ? ctx : {};
  const data = {
    sessions: Array.isArray(c.sessions) ? c.sessions : [], folders: Array.isArray(c.folders) ? c.folders : [],
    selected: c.selected ?? null, canStart: c.canStart !== false, filter: c.filter ?? {}, now: c.now, tz: c.tz,
    showAll: c.showAll instanceof Set ? c.showAll : new Set(), frame: c.frame && typeof c.frame === 'object' ? c.frame : null,
    tasks: c.tasks && typeof c.tasks === 'object' ? c.tasks : null,
    artifacts: c.artifacts && typeof c.artifacts === 'object' ? c.artifacts : null,
    stats: c.stats && typeof c.stats === 'object' ? c.stats : null,
    talk: c.talk && typeof c.talk === 'object' && c.talk.hit && typeof c.talk.hit === 'object' ? c.talk : null,
    runs: Array.isArray(c.runs) ? c.runs : [], hiddenKeys: c.hiddenKeys instanceof Map ? c.hiddenKeys : new Map(),
  };
  if (c.loaded !== true) return { kind: 'loading', key: 'loading' };
  if (selection === 'side') {
    const side = sideView(data.sessions, data.frame);
    if (side) return sideDetailView(data, side);
  }
  const remembered = c.remembered && typeof c.remembered === 'object' && c.remembered.key === selection ? c.remembered : null;
  // Läufe automatischer Aufgaben: die Kennung eines Laufs zeigt seine Seite, gleich ob als s:‹id› oder r:‹id› gewählt.
  if (typeof selection === 'string' && (selection.startsWith('s:') || selection.startsWith('r:'))) {
    const run = runOf(data.runs, selection.slice(2));
    if (run) return runView(run, data);
  }
  if (typeof selection === 'string' && selection.startsWith('s:')) {
    const row = data.sessions.find(s => s && `s:${s.sessionId}` === selection);
    if (row) return sessionView(row, data);
    if (remembered && remembered.row) return sessionView(remembered.row, data, true);
    // Nur im Archiv: die Seite aus dem gewählten Treffer.
    if (data.talk && lowerId(data.talk.hit.sessionId) === lowerId(selection.slice(2))) return archiveSessionView(data.talk.hit, data);
  } else if (typeof selection === 'string' && selection.startsWith('p:')) {
    // Die Seite reicht ihre einmal je Stand gebildeten Projekte, sonst selbst gruppieren.
    const groups = Array.isArray(c.projects) ? c.projects
      : groupByProject(data.sessions, data.folders, data.now, { selected: data.selected, tz: data.tz });
    const project = groups.find(p => p && p.key === selection);
    if (project) return projectView(project, data);
    if (remembered && remembered.project) return projectView(remembered.project, data, true);
  }
  if (data.sessions.length === 0 && data.folders.length === 0 && data.runs.length === 0) {
    return { kind: 'welcome', key: 'welcome', actions: [action('open-folder', D.actions.openFolder, I.add, {
      primary: true, reason: data.canStart ? null : NO_CLAUDE_REASON, message: { type: 'central-open-folder', fields: {} } })] };
  }
  return allView(data);
}
