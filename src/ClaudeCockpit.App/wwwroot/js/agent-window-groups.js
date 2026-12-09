// agent-window-groups.js – Regeln für Rahmen und Familien des Agentenfensters
// Stand: 2026-12-06

import { teamKeyOf } from './sidebar-policy.js';
import { gateMembers, teamMembers } from './agent-groups.js';
import { gateView, gateExpanded, fallbackGate } from './workflow-gates.js';
import { stateCounts, isFinalState, parseTime, clockText } from './agent-states.js';
import { BACKGROUND_FRAME, backgroundSessions } from './background-format.js';
import { agentsTexts } from './texts/agents.js';
import { agentWindowTexts } from './texts/agent-window.js';

/** Tiefste Einrückung; tiefere Nachkommen behalten sie und nennen ihren Aufrufer. */
export const MAX_INDENT = 3;

const EARLIER = 'earlier';
const EARLIER_PREFIX = 'earlier/';
const MAX_NAMES = 3;

function hasText(value) {
  return typeof value === 'string' && value !== '';
}

function hasContent(value) {
  return typeof value === 'string' && value.trim() !== '';
}

function lastById(agents) {
  const byId = new Map();
  for (const agent of Array.isArray(agents) ? agents : []) {
    if (agent && typeof agent === 'object' && hasText(agent.id)) byId.set(agent.id, agent);
  }
  return byId;
}

function runList(runs) {
  const list = runs instanceof Map ? [...runs.values()] : Array.isArray(runs) ? runs : [];
  return list.filter(run => run && typeof run === 'object' && hasText(run.key));
}

function runsByKey(runs) {
  const map = new Map();
  for (const run of runList(runs)) map.set(run.key, run);
  return map;
}

/** TeamDto-Liste aus der Nachricht `team` ({ teams, … }) oder einer Liste. */
function teamList(teams) {
  const list = Array.isArray(teams) ? teams : Array.isArray(teams?.teams) ? teams.teams : [];
  return list.filter(team => team && typeof team === 'object' && hasText(team.key));
}

/** Wert zu einem Schlüssel aus einer Map oder einem Objekt. */
function lookup(source, key) {
  if (source instanceof Map) return source.get(key);
  if (source && typeof source === 'object' && Object.hasOwn(source, key)) return source[key];
  return undefined;
}

function choiceOf(choices, key) {
  const choice = lookup(choices, key);
  return typeof choice === 'boolean' ? choice : null;
}

function contains(keys, key) {
  if (keys instanceof Set) return keys.has(key);
  return Array.isArray(keys) && keys.includes(key);
}

function startOf(value) {
  return parseTime(value) ?? Infinity;
}

function compareText(a, b) {
  const x = String(a);
  const y = String(b);
  return x < y ? -1 : x > y ? 1 : 0;
}

function byStartThenId(a, b) {
  const x = startOf(a.started);
  const y = startOf(b.started);
  if (x !== y) return x < y ? -1 : 1;
  return compareText(a.id, b.id);
}

/** Neuester oben: späterer Start zuerst, ohne Start ganz oben; dann der Schlüssel. */
function newestFirst(a, b) {
  const x = startOf(a.started);
  const y = startOf(b.started);
  if (x !== y) return x > y ? -1 : 1;
  return compareText(a.key, b.key);
}

function nameOf(agent) {
  if (!agent || typeof agent !== 'object') return '';
  return hasText(agent.name) ? agent.name : String(agent.id ?? '');
}

function callerOf(agent) {
  return hasText(agent?.callerId) ? agent.callerId : null;
}

/** Rahmen einer Wurzel-Art (Lauf, Team, Teammate oder Workflow-Agent ohne Team/Lauf) oder null. */
function rootFrameOf(agent, runs, byId) {
  if (agent.workflowKey != null && runs.has(agent.workflowKey)) {
    // Ruft ein Agent desselben Laufs ihn auf, ist er dessen Nachkomme, keine Wurzel.
    const caller = callerOf(agent);
    if (caller !== null && byId.get(caller)?.workflowKey === agent.workflowKey) return null;
    return `run:${agent.workflowKey}`;
  }
  const teamKey = teamKeyOf(agent);
  if (teamKey !== null) return `team:${teamKey}`;
  if (agent.kind === 'teammate' || agent.kind === 'workflow-agent') return 'main';
  return null;
}

/** Liegt `id` auf einem Kreis von Aufrufern (über Agenten, die keine Wurzel-Art sind)? */
function onCycle(id, byId, rootKinds) {
  const seen = new Set();
  let current = callerOf(byId.get(id));
  while (current !== null && byId.has(current) && !rootKinds.has(current)) {
    if (current === id) return true;
    if (seen.has(current)) return false;
    seen.add(current);
    current = callerOf(byId.get(current));
  }
  return false;
}

/** Gemeinsame Grundlage von placeAgents und buildFrames. */
function analyze(agents, runs, teams) {
  const byId = lastById(agents);
  const runMap = runsByKey(runs);
  const teamMap = new Map(teamList(teams).map(team => [team.key, team]));
  const list = [...byId.values()];

  const rootKinds = new Map();
  for (const agent of list) {
    const frame = rootFrameOf(agent, runMap, byId);
    if (frame !== null) rootKinds.set(agent.id, frame);
  }
  const roots = new Map(); // id → { base, unknownCaller }
  const parent = new Map(); // id → Aufrufer (nur Nachkommen)
  for (const agent of list) {
    if (rootKinds.has(agent.id)) {
      roots.set(agent.id, { base: rootKinds.get(agent.id), unknownCaller: null });
      continue;
    }
    const caller = callerOf(agent);
    if (caller === null) roots.set(agent.id, { base: 'main', unknownCaller: null });
    else if (!byId.has(caller)) roots.set(agent.id, { base: 'main', unknownCaller: caller });
    else if (onCycle(agent.id, byId, rootKinds)) roots.set(agent.id, { base: 'main', unknownCaller: null });
    else parent.set(agent.id, caller);
  }

  // Wurzel und Tiefe je Agent; die Kette der Nachkommen ist kreisfrei (wer auf einem Kreis liegt, ist Wurzel).
  const rootOf = new Map();
  const depthOf = new Map();
  for (const id of roots.keys()) {
    rootOf.set(id, id);
    depthOf.set(id, 0);
  }
  for (const id of parent.keys()) {
    const path = [];
    let current = id;
    while (!rootOf.has(current)) {
      path.push(current);
      current = parent.get(current);
    }
    const root = rootOf.get(current);
    let depth = depthOf.get(current);
    for (let i = path.length - 1; i >= 0; i--) {
      depth += 1;
      rootOf.set(path[i], root);
      depthOf.set(path[i], depth);
    }
  }

  const children = new Map(); // Aufrufer → Kennungen der Nachkommen nach Startzeit
  for (const [id, caller] of parent) {
    if (!children.has(caller)) children.set(caller, []);
    children.get(caller).push(byId.get(id));
  }
  for (const [caller, kids] of children) children.set(caller, kids.sort(byStartThenId).map(agent => agent.id));

  const teamRoots = new Map(); // teamKey → Wurzeln
  for (const [id, info] of roots) {
    if (!info.base.startsWith('team:')) continue;
    const key = info.base.slice('team:'.length);
    if (!teamRoots.has(key)) teamRoots.set(key, []);
    teamRoots.get(key).push(byId.get(id));
  }
  const teamEarlier = key => {
    const team = teamMap.get(key);
    if (team) return team.currentSession === false;
    return !(teamRoots.get(key) ?? []).some(agent => agent.currentSession === true);
  };
  const isEarlier = (base, root) => {
    if (base.startsWith('run:')) return runMap.get(base.slice('run:'.length)).currentSession === false;
    if (base.startsWith('team:')) return teamEarlier(base.slice('team:'.length));
    return root.currentSession === false;
  };

  const gatesByRun = new Map(); // runKey → { entries, gateOf }
  for (const run of runMap.values()) {
    const entries = gateMembers(run, list);
    const gateOf = new Map();
    for (const entry of entries) {
      for (const id of entry.agentIds) if (!gateOf.has(id)) gateOf.set(id, entry.key);
    }
    gatesByRun.set(run.key, { entries, gateOf });
  }

  const placement = new Map();
  for (const agent of list) {
    const rootId = rootOf.get(agent.id);
    const info = roots.get(rootId);
    const earlier = isEarlier(info.base, byId.get(rootId));
    const gate = info.base.startsWith('run:')
      ? gatesByRun.get(info.base.slice('run:'.length)).gateOf.get(rootId) ?? '-1'
      : null;
    placement.set(agent.id, {
      frame: earlier ? EARLIER : info.base, inner: earlier ? info.base : null, gate, rootId,
      depth: depthOf.get(agent.id), unknownCaller: agent.id === rootId ? info.unknownCaller : null,
    });
  }
  return { byId, runMap, teamMap, roots, parent, children, teamRoots, teamEarlier, gatesByRun, placement };
}

/**
 * Platz jedes Agenten: Rahmen (`main`, `team:‹k›`, `run:‹k›`, `earlier`), bei `earlier` der Rahmen innen (ohne Präfix),
 * Gate (nur im Lauf), Wurzel, Tiefe und – bei einer Wurzel mit unbekanntem Aufrufer – dessen Kennung.
 * @param {object[]} agents AgentSummary
 * @param {object[] | Map} runs WorkflowSummary (snapshot.workflows)
 * @param {object[] | { teams: object[] } | null} [teams] TeamDto bzw. die Nachricht `team`; ohne sie zählen für den
 *   Platz eines Teams seine Mitglieder
 * @returns {Map<string, { frame: string, inner: string | null, gate: string | null, rootId: string, depth: number,
 *   unknownCaller: string | null }>}
 */
export function placeAgents(agents, runs, teams = null) {
  return analyze(agents, runs, teams).placement;
}

/** Familie einer Wurzel: Tiefensuche über die Nachkommen (nach Startzeit, je direkt unter ihrem Aufrufer). */
function familyOf(rootId, ctx, rootColor) {
  const members = [];
  const stack = [[rootId, 0]];
  while (stack.length > 0) {
    const [id, depth] = stack.pop();
    const agent = ctx.byId.get(id);
    const own = hasText(agent.color) ? agent.color : null;
    members.push({
      id, depth, indent: Math.min(depth, MAX_INDENT),
      callerName: depth >= 1 ? nameOf(ctx.byId.get(ctx.parent.get(id))) : null,
      color: depth === 0 && rootColor !== undefined ? rootColor : own,
    });
    const kids = ctx.children.get(id) ?? [];
    for (let i = kids.length - 1; i >= 0; i--) stack.push([kids[i], depth + 1]);
  }
  return { rootId, members };
}

function memberIds(families) {
  return families.flatMap(family => family.members.map(member => member.id));
}

function countsOf(ids, ctx) {
  return stateCounts(ids.map(id => ctx.byId.get(id)));
}

function settingsOf(ui, nowMs) {
  const u = ui && typeof ui === 'object' ? ui : {};
  return {
    tiles: u.view === 'tiles',
    selectedId: hasText(u.selectedId) ? u.selectedId : null,
    frameChoices: u.frameChoices,
    doneExpanded: u.doneExpanded,
    gateChoices: u.gateChoices,
    hoverFrame: hasText(u.hoverFrame) ? u.hoverFrame : null,
    hoverSince: Number.isFinite(u.hoverSince) ? u.hoverSince : null,
    finalSince: u.finalSince,
    idleExpanded: u.idleExpanded,
    idleSince: u.idleSince,
    keepRoots: u.keepRoots instanceof Set || Array.isArray(u.keepRoots) ? u.keepRoots : null,
    collapseMs: Number.isFinite(u.collapseDoneMs) ? u.collapseDoneMs : 0,
    nowMs,
  };
}

/** Steht die Maus über dem Rahmen (sein Schlüssel oder, bei inneren Rahmen, `earlier`)? */
function isHeld(s, holdKeys) {
  return s.hoverFrame !== null && holdKeys.includes(s.hoverFrame);
}

/** Bezugszeit des Einklappens: jetzt, unter der Maus der Beginn des Überfahrens (ohne ihn: nie). */
function referenceTime(s, holdKeys) {
  if (!isHeld(s, holdKeys)) return s.nowMs;
  return s.hoverSince === null ? -Infinity : Math.min(s.nowMs, s.hoverSince);
}

/**
 * Zuletzt gezeigt, der Rahmen unter der Maus und die Zeile zugeklappt? Dann klappt die Familie
 * dort nicht ein. Ist die Zeile aufgeklappt, steht jede Familie ohnehin an ihrem Platz und zählt weiter zur Zeile.
 */
function isKept(family, s, keeping) {
  return keeping && contains(s.keepRoots, family.rootId);
}

function canFold(family, ctx, s, timeRef, keeping) {
  if (isKept(family, s, keeping)) return false;
  let end = -Infinity;
  for (const member of family.members) {
    if (member.id === s.selectedId) return false;
    const agent = ctx.byId.get(member.id);
    if (!isFinalState(agent.state) || agent.state === 'error') return false;
    const since = lookup(s.finalSince, member.id);
    const at = parseTime(agent.finished) ?? (Number.isFinite(since) ? since : null);
    if (at === null) return false;
    if (at > end) end = at;
  }
  return timeRef - end > s.collapseMs;
}

/**
 * Kann die Familie als „untätig“ einklappen? Bezug ist das Späteste aus dem Beginn der Untätigkeit der
 * untätigen Glieder und dem Ende der fertigen (finished, sonst finalSince; ohne Ende nie, wie bei „fertig“) – so
 * klappt ein lange untätiger Teammate nicht sofort ein, wenn sein Subagent gerade fertig wird.
 */
function canFoldIdle(family, ctx, s, timeRef, keeping) {
  if (isKept(family, s, keeping)) return false;
  if (ctx.byId.get(family.rootId).state !== 'idle') return false;
  let latest = -Infinity;
  for (const member of family.members) {
    if (member.id === s.selectedId) return false;
    const agent = ctx.byId.get(member.id);
    let at;
    if (agent.state === 'idle') {
      at = lookup(s.idleSince, member.id);
    } else if (isFinalState(agent.state) && agent.state !== 'error') {
      const since = lookup(s.finalSince, member.id);
      at = parseTime(agent.finished) ?? (Number.isFinite(since) ? since : null);
    } else {
      return false;
    }
    if (!Number.isFinite(at)) return false;
    if (at > latest) latest = at;
  }
  return timeRef - latest > s.collapseMs;
}

/** Sichtbare Familien, Zeile „+ n fertig“ und Zeile „n untätig“ eines Rahmens bzw. Gates. */
function settle(families, ctx, s, holdKeys, doneKey, idleKey = null) {
  if (!s.tiles || !(s.collapseMs > 0)) return { shown: families, done: null, idle: null };
  const timeRef = referenceTime(s, holdKeys);
  const held = isHeld(s, holdKeys);
  const keepDone = held && !contains(s.doneExpanded, doneKey);
  const keepIdle = held && idleKey !== null && !contains(s.idleExpanded, idleKey);
  const foldedDone = families.filter(family => canFold(family, ctx, s, timeRef, keepDone));
  const foldedIdle = idleKey === null ? [] : families.filter(family => canFoldIdle(family, ctx, s, timeRef, keepIdle));
  if (foldedDone.length === 0 && foldedIdle.length === 0) return { shown: families, done: null, idle: null };
  // „fertig“ nennt die Wurzeln nach Startzeit, „untätig“ in der Folge der Familien (Team: Eintrittsfolge).
  const line = (folded, expandedKeys, lineKey, byStart) => {
    if (folded.length === 0) return null;
    const roots = folded.map(family => ctx.byId.get(family.rootId));
    if (byStart) roots.sort(byStartThenId);
    const texts = roots.map(nameOf);
    return { count: folded.length, names: texts.slice(0, MAX_NAMES), more: texts.length > MAX_NAMES, expanded: contains(expandedKeys, lineKey) };
  };
  const done = line(foldedDone, s.doneExpanded, doneKey, true);
  const idle = line(foldedIdle, s.idleExpanded, idleKey, false);
  const hidden = new Set([...(done?.expanded ? [] : foldedDone), ...(idle?.expanded ? [] : foldedIdle)]);
  return { shown: families.filter(family => !hidden.has(family)), done, idle };
}

function blankFrame(key, kind) {
  return {
    key, kind, expanded: true, counts: [], rootCount: 0, families: [], gates: null, done: null, idle: null,
    run: null, runNumber: null, runLine: null, team: null, inner: null,
  };
}

function familiesFrame(key, kind, families, ctx, s, holdKeys) {
  const frame = blankFrame(key, kind);
  frame.counts = countsOf(memberIds(families), ctx);
  frame.rootCount = families.length;
  const { shown, done, idle } = settle(families, ctx, s, holdKeys, key, key);
  frame.families = shown;
  frame.done = done;
  frame.idle = idle;
  frame.expanded = choiceOf(s.frameChoices, key) ?? true;
  return frame;
}

function teamFrame(key, teamKey, roots, ctx, s, holdKeys) {
  const team = ctx.teamMap.get(teamKey) ?? null;
  const ordered = roots.length > 0 ? teamMembers(teamKey, team, roots, ctx.runMap) : [];
  const families = ordered.map(member => familyOf(member.id, ctx, hasText(member.color) ? member.color : null));
  const frame = familiesFrame(key, 'team', families, ctx, s, holdKeys);
  frame.team = team;
  return frame;
}

/** Ende eines Laufs: run.finished, sonst das späteste Ende seiner Glieder (finished bzw. finalSince); sonst null. */
function runEnd(run, ids, ctx, s) {
  const own = parseTime(run.finished);
  if (own !== null) return own;
  let end = null;
  for (const id of ids) {
    const since = lookup(s.finalSince, id);
    const at = parseTime(ctx.byId.get(id).finished) ?? (Number.isFinite(since) ? since : null);
    if (at !== null && (end === null || at > end)) end = at;
  }
  return end;
}

function runFrame(key, run, roots, ctx, s, holdKeys, workflows) {
  const frame = blankFrame(key, 'run');
  const { entries } = ctx.gatesByRun.get(run.key);
  const place = id => ctx.placement.get(id);
  const choices = lookup(s.gateChoices, run.key);
  const all = [];
  frame.gates = entries.map(entry => {
    const gateRoots = roots.filter(root => place(root.id).gate === entry.key).sort(byStartThenId);
    const families = gateRoots.map(root => familyOf(root.id, ctx));
    const ids = memberIds(families);
    all.push(...ids);
    const gate = (Array.isArray(run.gates) ? run.gates : []).find(g => g && String(g.index) === entry.key)
      ?? fallbackGate(entry.key, entry.agentIds.map(id => ctx.byId.get(id)));
    let expanded = gateExpanded(gate, choices);
    if (!expanded && typeof choices?.[entry.key] !== 'boolean' && s.selectedId !== null && ids.includes(s.selectedId)) {
      expanded = true;
    }
    const { shown, done } = settle(families, ctx, s, holdKeys, `${key}:${entry.key}`);
    return { key: entry.key, view: gateView(gate), expanded, families: shown, done };
  });
  frame.counts = countsOf(all, ctx);
  frame.rootCount = roots.length;
  frame.run = run;
  frame.runNumber = runNumber(run, workflows);
  const errored = all.some(id => ctx.byId.get(id).state === 'error');
  const asLine = (run.state === 'done' || run.state === 'stopped') && !errored;
  frame.runLine = asLine ? runLineText(run, workflows) : null;
  const choice = choiceOf(s.frameChoices, key);
  if (choice !== null) frame.expanded = choice;
  else if (asLine && s.tiles && !(s.selectedId !== null && all.includes(s.selectedId))) {
    // Erst nach der Frist; unter der Maus erst, wenn er schon vor dem Überfahren fertig war.
    const end = runEnd(run, all, ctx, s);
    const overdue = s.collapseMs > 0 && end !== null && s.nowMs - end > s.collapseMs;
    const hovering = isHeld(s, holdKeys);
    frame.expanded = !overdue || (hovering && !(s.hoverSince !== null && s.hoverSince - end > 0));
  }
  return frame;
}

function push(map, key, value) {
  if (!map.has(key)) map.set(key, []);
  map.get(key).push(value);
}

/** Rahmen eines Bereichs (oben bzw. innen in „Frühere Sitzung“) in der Folge main, Teams, Läufe. */
function scopeFrames(scope, ctx, s, teamOrder, workflows) {
  const key = base => scope.prefix + base;
  const holdOf = base => (scope.parentKey === null ? [key(base)] : [key(base), scope.parentKey]);
  const frames = [];
  const mainRoots = scope.roots.get('main');
  if (mainRoots) {
    const families = [...mainRoots].sort(byStartThenId).map(root => familyOf(root.id, ctx));
    frames.push(familiesFrame(key('main'), 'main', families, ctx, s, holdOf('main')));
  }
  const teams = [...scope.teams].map(teamKey => {
    const roots = scope.roots.get(`team:${teamKey}`) ?? [];
    const start = roots.reduce((best, root) => Math.min(best, startOf(root.started)), Infinity);
    return { teamKey, roots, start: Number.isFinite(start) ? start : null };
  });
  teams.sort((a, b) => {
    if (a.start === null || b.start === null) {
      if (a.start !== null) return 1;
      if (b.start !== null) return -1;
      const x = teamOrder.get(a.teamKey) ?? Number.MAX_SAFE_INTEGER;
      const y = teamOrder.get(b.teamKey) ?? Number.MAX_SAFE_INTEGER;
      return x !== y ? x - y : compareText(a.teamKey, b.teamKey);
    }
    if (a.start !== b.start) return b.start - a.start;
    return compareText(a.teamKey, b.teamKey);
  });
  for (const { teamKey, roots } of teams) {
    frames.push(teamFrame(key(`team:${teamKey}`), teamKey, roots, ctx, s, holdOf(`team:${teamKey}`)));
  }
  for (const run of [...scope.runs].sort(newestFirst)) {
    const base = `run:${run.key}`;
    frames.push(runFrame(key(base), run, scope.roots.get(base) ?? [], ctx, s, holdOf(base), workflows));
  }
  return frames;
}

/** Rahmen „Hintergrund“ oder null ohne gültige Sitzung. */
function backgroundFrame(snapshot, s) {
  const sessions = backgroundSessions(snapshot);
  if (sessions.length === 0) return null;
  return {
    key: BACKGROUND_FRAME, kind: 'background', sessions, expanded: choiceOf(s.frameChoices, BACKGROUND_FRAME) ?? true,
    rootCount: sessions.length, counts: null, families: [], gates: [], done: null, idle: null, inner: null,
  };
}

/**
 * Rahmen des Agentenfensters in ihrer Folge (main, Teams, Läufe, background, earlier), je mit Zählern, Familien bzw.
 * Gates, „+ n fertig“, „n untätig“ (idle), auf/zu und – beim Lauf – Nummer und Laufzeile. Familien eingeklappter Zeilen fehlen in
 * `families` (außer mit doneExpanded), zählen aber mit. Der Rahmen „Hintergrund“ trägt statt Familien `sessions`.
 * @param {{ agents: object[], workflows: object[], background?: object | null } | null} snapshot TrackerSnapshot
 * @param {object[] | { teams: object[] } | null} teams Nachricht `team` bzw. TeamDto-Liste
 * @param {{ view: 'tiles' | 'list', selectedId: string | null, frameChoices: Map<string, boolean>,
 *   doneExpanded: Set<string>, gateChoices: Object<string, Object<string, boolean>>, hoverFrame: string | null,
 *   hoverSince?: number | null, finalSince: Map<string, number>, collapseDoneMs: number,
 *   idleExpanded?: Set<string>, idleSince?: Map<string, number> | Object<string, number>,
 *   keepRoots?: Set<string> | string[] }} ui keepRoots: Wurzeln, die unter der Maus stehen bleiben (nur im Rahmen hoverFrame)
 * @param {number} nowMs
 * @returns {object[]} Frame: { key, kind, expanded, counts, rootCount, families, gates, done, idle, run, runNumber, runLine, team,
 *   inner } – idle { count, names, more, expanded } | null nur bei main, team und den inneren Rahmen von „Frühere Sitzung“;
 *   background: { key, kind, sessions, expanded, rootCount, counts: null, families: [], gates: [], done: null, idle: null,
 *   inner: null }
 */
export function buildFrames(snapshot, teams, ui, nowMs) {
  const agents = Array.isArray(snapshot?.agents) ? snapshot.agents : [];
  const workflows = runList(snapshot?.workflows);
  const ctx = analyze(agents, workflows, teams);
  const s = settingsOf(ui, nowMs);
  const teamOrder = new Map();
  teamList(teams).forEach((team, at) => { if (!teamOrder.has(team.key)) teamOrder.set(team.key, at); });

  const top = { prefix: '', parentKey: null, roots: new Map(), teams: new Set(), runs: [] };
  const earlier = { prefix: EARLIER_PREFIX, parentKey: EARLIER, roots: new Map(), teams: new Set(), runs: [] };
  for (const id of ctx.roots.keys()) {
    const place = ctx.placement.get(id);
    const scope = place.frame === EARLIER ? earlier : top;
    const base = place.inner ?? place.frame;
    push(scope.roots, base, ctx.byId.get(id));
    if (base.startsWith('team:')) scope.teams.add(base.slice('team:'.length));
  }
  for (const team of ctx.teamMap.values()) {
    if (ctx.teamRoots.has(team.key) || team.tasks == null || typeof team.tasks !== 'object') continue;
    (ctx.teamEarlier(team.key) ? earlier : top).teams.add(team.key);
  }
  for (const run of ctx.runMap.values()) (run.currentSession === false ? earlier : top).runs.push(run);

  const frames = scopeFrames(top, ctx, s, teamOrder, workflows);
  const background = backgroundFrame(snapshot, s);
  if (background !== null) frames.push(background);
  const inner = scopeFrames(earlier, ctx, s, teamOrder, workflows);
  if (inner.length > 0) {
    const frame = blankFrame(EARLIER, 'earlier');
    const ids = [...ctx.placement].filter(([, place]) => place.frame === EARLIER).map(([id]) => id);
    frame.counts = countsOf(ids, ctx);
    frame.inner = inner;
    frame.rootCount = inner.reduce((sum, x) => sum + x.rootCount, 0);
    frame.expanded = choiceOf(s.frameChoices, EARLIER) ?? (s.selectedId !== null && ids.includes(s.selectedId));
    frames.push(frame);
  }
  return frames;
}

/**
 * Der dringendste Agent: unter denen der aktuellen Sitzung
 * (currentSession !== false; ohne solche unter allen) der wartende mit dem frühesten attention.since (Rückfall
 * started), sonst der laufende mit dem jüngsten Start, sonst der jüngste; Gleichstand → kleinere Kennung; leer → null.
 */
export function mostUrgent(agents) {
  const all = [...lastById(agents).values()];
  const current = all.filter(agent => agent.currentSession !== false);
  const pool = current.length > 0 ? current : all;
  if (pool.length === 0) return null;
  const waiting = pool.filter(agent => agent.state === 'waiting');
  if (waiting.length > 0) return pickBy(waiting, agent => parseTime(agent.attention?.since) ?? parseTime(agent.started), true);
  const running = pool.filter(agent => agent.state === 'running');
  if (running.length > 0) return pickBy(running, agent => parseTime(agent.started), false);
  return pickBy(pool, agent => parseTime(agent.started), false);
}

function pickBy(list, timeOf, earliest) {
  let best = null;
  let bestAt = 0;
  for (const agent of list) {
    const at = timeOf(agent) ?? (earliest ? Infinity : -Infinity);
    const better = best === null || (earliest ? at < bestAt : at > bestAt) || (at === bestAt && compareText(agent.id, best.id) < 0);
    if (better) {
      best = agent;
      bestAt = at;
    }
  }
  return best.id;
}

/**
 * Wievielter Lauf dieses Namens in derselben Sitzung (`sessionId`) nach `started` (5.2, „Lauf ‹n›“); ein Lauf, den
 * `runs` nicht kennt, zählt selbst mit. Kein Lauf → null.
 */
export function runNumber(run, runs) {
  if (!run || typeof run !== 'object') return null;
  const same = value => (hasText(value) ? value : null);
  const list = [...runsByKey(runs).values()].filter(other =>
    other.key !== run.key && same(other.name) === same(run.name) && same(other.sessionId) === same(run.sessionId));
  list.push(run);
  list.sort((a, b) => {
    const x = startOf(a.started);
    const y = startOf(b.started);
    if (x !== y) return x < y ? -1 : 1;
    return compareText(a.key, b.key);
  });
  return list.indexOf(run) + 1;
}

/**
 * Zeile eines fertigen Laufs: „Workflow review · Lauf 2 · 7/7 · 14:02–14:19“ – nur Wörter,
 * fertig/gesamt, Uhrzeiten in Ortszeit; ohne Ende nur der Beginn, ohne gültigen Beginn keine Zeit.
 */
export function runLineText(run, runs) {
  if (!run || typeof run !== 'object') return '';
  const name = hasText(run.name) ? agentWindowTexts.started.workflowNamed({ name: run.name }) : agentsTexts.tile.workflow;
  const parts = [name, agentWindowTexts.view.runNumber({ number: runNumber(run, runs) }),
    `${run.doneCount ?? 0}/${run.agentCount ?? 0}`];
  const start = clockText(run.started);
  const end = run.finished == null ? '' : clockText(run.finished);
  if (start) parts.push(end ? `${start}–${end}` : start);
  return parts.join(' · ');
}

/**
 * „gestartet von …“ im Kopf der Detailansicht: Workflow-Agent eines bekannten Laufs → „Workflow ‹Name›“ (wie der
 * Absender im Tracker, CallerOf), außer ein bekannter Agent desselben Laufs ruft ihn auf; bekannter Aufrufer → sein Name mit Kennung; unbekannter →
 * die Kennung; ohne Aufrufer → „Hauptsitzung“, ein Workflow-Agent ohne bekannten Lauf → „Workflow“. Kein Agent → ''.
 * @param {object} agent AgentSummary
 * @param {Map<string, object> | Object<string, object>} byId Agenten des Snapshots
 * @param {object[] | Map} runs WorkflowSummary
 * @returns {{ text: string, agentId: string | null }}
 */
export function startedBy(agent, byId, runs) {
  if (!agent || typeof agent !== 'object') return { text: '', agentId: null };
  const caller = callerOf(agent);
  const run = agent.workflowKey != null ? runsByKey(runs).get(agent.workflowKey) : undefined;
  const sameRun = run && caller !== null ? lookup(byId, caller) : undefined;
  if (run && !(sameRun && typeof sameRun === 'object' && sameRun.workflowKey === agent.workflowKey))
    return { text: hasText(run.name) ? agentWindowTexts.started.workflowNamed({ name: run.name }) : agentsTexts.tile.workflow, agentId: null };
  if (caller !== null) {
    const found = lookup(byId, caller);
    if (found && typeof found === 'object') return { text: nameOf(found), agentId: hasText(found.id) ? found.id : caller };
    return { text: caller, agentId: null };
  }
  if (agent.kind === 'workflow-agent' || hasText(agent.workflowKey)) return { text: agentsTexts.tile.workflow, agentId: null };
  return { text: agentWindowTexts.started.mainSession, agentId: null };
}

/** Spalten des Kachelrasters (5.3): Breite ÷ Mindestbreite, mindestens eine. */
export function tileColumns(width, minWidth) {
  if (!Number.isFinite(width) || !Number.isFinite(minWidth) || minWidth <= 0) return 1;
  return Math.max(1, Math.floor(width / minWidth));
}

/**
 * Reihen, die eine Familie im Kachelraster belegt: die größte ganze Zahl k mit
 * k · minHeight + (k − 1) · rowGap ≤ natürliche Höhe, mindestens 1. Natürliche Höhe = minHeight (die oberste Kachel
 * zählt immer mit der Mindesthöhe) + Σ (Höhe jeder kompakten Kachel + tileGap). Ungültige oder negative Höhen zählen
 * als 0; ohne gültige Mindesthöhe 1.
 * @param {number[]} compactHeights Höhen der kompakten Kacheln der Nachkommen (ungestreckt)
 * @param {number} minHeight Mindesthöhe einer Kachel (agentWindow.tileMinHeight)
 * @param {number} tileGap Abstand der Kacheln in der Familie (--tile-gap)
 * @param {number} rowGap Abstand der Reihen des Rasters (--space-1)
 */
export function familyRows(compactHeights, minHeight, tileGap, rowGap) {
  if (!Number.isFinite(minHeight) || minHeight <= 0 || !Array.isArray(compactHeights)) return 1;
  const gap = Number.isFinite(tileGap) && tileGap > 0 ? tileGap : 0;
  const row = Number.isFinite(rowGap) && rowGap > 0 ? rowGap : 0;
  let height = minHeight;
  for (const h of compactHeights) height += (Number.isFinite(h) && h > 0 ? h : 0) + gap;
  return Math.max(1, Math.floor((height + row) / (minHeight + row)));
}

/**
 * Text des Kurzblicks: wartend die Frage bzw. Freigabe (attention.summary), final das Ergebnis der Detailansicht
 * (detail.result, nur wenn das Detail zu diesem Agenten gehört), sonst der letzte Text (lastText); sonst ''.
 */
export function peekText(summary, detail) {
  if (!summary || typeof summary !== 'object') return '';
  if (summary.state === 'waiting' && hasContent(summary.attention?.summary)) return summary.attention.summary;
  const own = detail && typeof detail === 'object' && (detail.summary?.id == null || detail.summary.id === summary.id);
  if (isFinalState(summary.state) && own && hasContent(detail.result)) return detail.result;
  return hasContent(summary.lastText) ? summary.lastText : '';
}

/**
 * Auswahl nach neuen Daten: die aktuelle, wenn es sie noch gibt, sonst die gemerkte, wenn es sie gibt, sonst
 * der dringendste Agent (mostUrgent); ohne Agenten null.
 */
export function chooseSelection(currentId, storedId, agents) {
  const byId = lastById(agents);
  if (hasText(currentId) && byId.has(currentId)) return currentId;
  if (hasText(storedId) && byId.has(storedId)) return storedId;
  return mostUrgent([...byId.values()]);
}

/**
 * Ordnername für die Unterzeile des Kopfs: letzter Teil des Pfads, Trenner am Ende zählen nicht,
 * „C:\“ bleibt „C:\“, sonst (kein Text, nur Trenner) ''. Dieselbe Regel wie HostTexts.FolderName und folderName der Zentrale,
 * ohne deren Modul zu laden.
 * @param {string | null | undefined} cwd
 * @returns {string}
 */
export function windowFolder(cwd) {
  if (typeof cwd !== 'string') return '';
  const trimmed = cwd.replace(/[/\\]+$/, '');
  if (/^[A-Za-z]:$/.test(trimmed)) return trimmed + '\\';
  const at = Math.max(trimmed.lastIndexOf('\\'), trimmed.lastIndexOf('/'));
  return trimmed.slice(at + 1);
}
