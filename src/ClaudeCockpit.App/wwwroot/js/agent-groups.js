// agent-groups.js – Kacheln, Gruppen, Einfrieren, Höhenverteilung und Kacheltexte der Agenten-Seitenleiste
// Zweck: alle Entscheidungen über die Kacheln als reine Funktionen; die DOM-Schicht (agent-tiles.js) zeichnet nur noch.
//        Kein DOM, keine Uhr: die Zeit kommt als Parameter (Millisekunden).
// Stand: 2026-12-06

import { topLevelTiles, teamKeyOf, waitingText } from './sidebar-policy.js';
import {
  stateView, formatDuration, formatTokens, parseTime, elapsedMs, attentionText, isFinalState, toolsText, metricsLine,
  runDurationMs, activityLine, countText, gateTitle, agentTitle, worktreeLine, stateSinceText,
} from './agent-states.js';
import { taskListView, progressText, teamHeadText } from './team-format.js';
import { agentsTexts as T } from './texts/agents.js';

export const GROUP_ORDER = Object.freeze(['pinned', 'waiting', 'running', 'idle', 'done', 'earlier']);
/** Höchstzahl der „letzten Arbeitszeilen“ je laufender oder wartender Kachel. */
export const TILE_MAX_RECENT = 4;

const HEADINGS = Object.freeze({
  pinned: T.groups.pinned, waiting: T.groups.waiting, running: T.groups.running, idle: T.groups.idle, done: T.groups.done,
  earlier: T.groups.earlier,
});
const TEAMMATE_HINT = T.tile.teammateHint;

function lastById(agents) {
  const byId = new Map();
  for (const agent of agents) byId.set(agent.id, agent);
  return byId;
}

function startOf(value) {
  return parseTime(value) ?? Infinity;
}

function byStartThenId(a, b) {
  const x = startOf(a.started);
  const y = startOf(b.started);
  if (x !== y) return x < y ? -1 : 1;
  return a.id < b.id ? -1 : a.id > b.id ? 1 : 0;
}

/**
 * Agenten eines Laufs je Gate: `[{ key, agentIds }]` in der Reihenfolge von `run.gates` (`key` = `String(gate.index)`),
 * je Gate nach Startzeit, dann `id`; eine Kennung steht nur im ersten Gate, das sie nennt, unbekannte fehlen. Agenten des
 * Laufs ohne Gate stehen unter `-1` (hinter den Gates; nennt der Tracker selbst ein Gate −1, werden sie dort einsortiert).
 * Gates ohne Agenten bleiben mit leerer Liste.
 */
export function gateMembers(run, agents) {
  if (!run || typeof run !== 'object') return [];
  const byId = lastById(Array.isArray(agents) ? agents : []);
  const seen = new Set();
  const result = [];
  for (const gate of Array.isArray(run.gates) ? run.gates : []) {
    const members = (Array.isArray(gate.agentIds) ? gate.agentIds : [])
      .filter(id => byId.has(id) && !seen.has(id)).map(id => byId.get(id)).sort(byStartThenId);
    for (const member of members) seen.add(member.id);
    result.push({ key: String(gate.index), members });
  }
  const rest = [...byId.values()].filter(agent => agent.workflowKey === run.key && !seen.has(agent.id));
  if (rest.length > 0) {
    const none = result.find(entry => entry.key === '-1');
    if (none) none.members = [...none.members, ...rest].sort(byStartThenId);
    else result.push({ key: '-1', members: rest.sort(byStartThenId) });
  }
  return result.map(entry => ({ key: entry.key, agentIds: entry.members.map(member => member.id) }));
}

/** Ids der Agenten eines Laufs: flach aus `gateMembers` (erst je Gate, dann die ohne Gate). */
export function workflowChildren(run, agents) {
  return gateMembers(run, agents).flatMap(entry => entry.agentIds);
}

/** Eintrag aus `team.members` zu einem Agenten: gleiche Kennung (`agentId`), sonst gleicher Name; sonst null. */
function memberLookup(team) {
  const byAgentId = new Map();
  const byName = new Map();
  for (const entry of Array.isArray(team?.members) ? team.members : []) {
    if (!entry || typeof entry !== 'object') continue;
    if (typeof entry.agentId === 'string' && !byAgentId.has(entry.agentId)) byAgentId.set(entry.agentId, entry);
    if (typeof entry.name === 'string' && !byName.has(entry.name)) byName.set(entry.name, entry);
  }
  return agent => byAgentId.get(agent.id) ?? (typeof agent.name === 'string' ? byName.get(agent.name) : undefined) ?? null;
}

function hasText(value) {
  return typeof value === 'string' && value.trim() !== '';
}

/**
 * Mitglieder eines Teams in fester Reihenfolge: Schlüssel `joined` des passenden Eintrags aus `team.members`,
 * ohne Eintrag der Start des Agenten (beide liegen beim Spawn), dann die Kennung – nie der Zustand. Fehlt dem Agenten
 * die Farbe, trägt eine flache Kopie die des Eintrags; sonst bleibt der Agent selbst. `runs` kennt die Schlüssel der
 * bekannten Läufe (`has`); deren Agenten sind keine Mitglieder. Auch für das Agentenfenster.
 */
export function teamMembers(teamKey, team, agents, runs) {
  const lookup = memberLookup(team);
  const entries = agents
    .filter(agent => teamKeyOf(agent) === teamKey && !(agent.workflowKey != null && runs.has(agent.workflowKey)))
    .map(agent => {
      const entry = lookup(agent);
      const order = parseTime(entry?.joined) ?? parseTime(agent.started) ?? Infinity;
      const member = !hasText(agent.color) && hasText(entry?.color) ? { ...agent, color: entry.color } : agent;
      return { member, order };
    });
  entries.sort((a, b) => {
    if (a.order !== b.order) return a.order < b.order ? -1 : 1;
    return a.member.id < b.member.id ? -1 : a.member.id > b.member.id ? 1 : 0;
  });
  return entries.map(entry => entry.member);
}

/** Frühester Start der Mitglieder (Wert des Hosts) oder null. */
function earliestStart(members) {
  let best = null;
  let bestMs = Infinity;
  for (const agent of members) {
    const ms = parseTime(agent.started);
    if (ms !== null && ms < bestMs) {
      bestMs = ms;
      best = agent.started;
    }
  }
  return best;
}

/**
 * Kacheln der obersten Ebene mit ihren Daten. Agenten-Kachel: `agent`; Workflow-Kachel: `run`, `children`
 * (Agenten-Ids, nach Gate geordnet) und `members` (die zugehörigen Agenten in derselben Reihenfolge). Team-Kachel: `team` (TeamDto oder null ohne Nachricht `team`), `children` und `members` (die Agenten mit
 * diesem `teamKey` in Eintrittsreihenfolge – Kacheln nur über `teamKey`, nie über `team.members[].agentId`),
 * `started` = frühester Start; ein Rahmen nur aus dem Team (Aufgaben ohne Mitglieds-Kachel) hat keine Mitglieder und
 * `started` null.
 * @param {object | null} snapshot TrackerSnapshot
 * @param {object[] | null} [teams] TeamDto aus der Nachricht `team`, null = unbekannt
 * @returns {{ key: string, type: string, state: string, started: *, currentSession: boolean, agent?: object,
 *   run?: object, team?: object | null, children: string[], members: object[] }[]}
 */
export function buildTiles(snapshot, teams = null) {
  const agents = Array.isArray(snapshot?.agents) ? snapshot.agents : [];
  const workflows = Array.isArray(snapshot?.workflows) ? snapshot.workflows : [];
  const byId = lastById(agents);
  const runs = new Map(workflows.map(run => [run.key, run]));
  const teamsByKey = new Map();
  for (const team of Array.isArray(teams) ? teams : []) {
    if (team && typeof team.key === 'string') teamsByKey.set(team.key, team);
  }
  return topLevelTiles(snapshot, teams).map(tile => {
    if (tile.type === 'workflow') {
      const run = runs.get(tile.id);
      const children = workflowChildren(run, agents);
      return {
        key: tile.key, type: 'workflow', state: tile.state, started: run.started,
        currentSession: tile.currentSession, run, children, members: children.map(id => byId.get(id)),
      };
    }
    if (tile.type === 'team') {
      const team = teamsByKey.get(tile.id) ?? null;
      const members = teamMembers(tile.id, team, [...byId.values()], runs);
      return {
        key: tile.key, type: 'team', state: tile.state, started: earliestStart(members),
        currentSession: tile.currentSession, team, children: members.map(agent => agent.id), members,
      };
    }
    const agent = byId.get(tile.id);
    return {
      key: tile.key, type: 'agent', state: tile.state, started: agent.started,
      currentSession: tile.currentSession, agent, children: [], members: [],
    };
  });
}

function groupOf(state) {
  if (state === 'waiting') return 'waiting';
  if (state === 'idle') return 'idle';
  if (isFinalState(state)) return 'done';
  return 'running';
}

/** Zusatz hinter der Zahl: „davon 1 Fehler“ (Fertig), bei „Frühere Sitzung“ der Wartetext („1 wartet“), sonst ''. Nur Wörter. */
function extraOf(id, errors, waiting) {
  if (id === 'done' && errors > 0) return T.groups.errorsOf({ count: errors });
  if (id === 'earlier' && waiting > 0) return waitingText(waiting);
  return '';
}

function headingOf(id, count, errors, waiting) {
  const extra = extraOf(id, errors, waiting);
  return `${HEADINGS[id]} · ${count}${extra === '' ? '' : ` · ${extra}`}`;
}

function countStates(states) {
  const values = Object.values(states);
  return { errors: values.filter(s => s === 'error').length, waiting: values.filter(s => s === 'waiting').length };
}

/** Ende eines Rahmens: spätestes `finished`, wenn alle Mitglieder final sind und alle eines tragen, sonst null. */
function teamFinished(members) {
  if (!Array.isArray(members) || members.length === 0) return null;
  let latest = null;
  for (const agent of members) {
    const at = isFinalState(agent?.state) ? parseTime(agent.finished) : null;
    if (at === null) return null;
    if (latest === null || at > latest) latest = at;
  }
  return latest;
}

function finishedOf(tile) {
  if (tile.type === 'team') return teamFinished(tile.members);
  return parseTime(tile.type === 'workflow' ? tile.run?.finished : tile.agent?.finished);
}

/**
 * Gruppen der Seitenleiste.
 * @param {object[]} tiles Ergebnis von buildTiles
 * @param {{ pinned?: string[], collapseDoneMs?: number, doneExpanded?: boolean, earlierExpanded?: boolean | null,
 *   finalSince?: Object<string, number> }} ui
 * @returns {{ id: string, heading: string, label: string, extra: string, keys: string[], collapsed: string[], expanded: boolean, count: number,
 *   errors: number, waiting: number, states: Object<string, string> }[]}
 */
export function groupTiles(tiles, ui, nowMs) {
  const pinned = Array.isArray(ui?.pinned) ? ui.pinned : [];
  const collapseMs = Number.isFinite(ui?.collapseDoneMs) ? ui.collapseDoneMs : 0;
  const doneExpanded = ui?.doneExpanded === true;
  const earlierExpanded = typeof ui?.earlierExpanded === 'boolean' ? ui.earlierExpanded : null;
  const finalSince = ui?.finalSince && typeof ui.finalSince === 'object' ? ui.finalSince : {};

  const byKey = new Map(tiles.map(tile => [tile.key, tile]));
  const pinnedTiles = [...new Set(pinned)].filter(key => byKey.has(key)).map(key => byKey.get(key));
  const pinnedKeys = new Set(pinnedTiles.map(tile => tile.key));
  const buckets = new Map(GROUP_ORDER.map(id => [id, []]));
  buckets.set('pinned', pinnedTiles);
  for (const tile of tiles) {
    if (pinnedKeys.has(tile.key)) continue;
    buckets.get(tile.currentSession === false ? 'earlier' : groupOf(tile.state)).push(tile);
  }

  const result = [];
  for (const id of GROUP_ORDER) {
    const members = buckets.get(id);
    if (members.length === 0) continue;
    if (id !== 'pinned') members.sort((a, b) => byStartThenId({ started: a.started, id: a.key }, { started: b.started, id: b.key }));
    const states = Object.fromEntries(members.map(tile => [tile.key, tile.state]));
    const { errors, waiting } = countStates(states);
    let keys = members.map(tile => tile.key);
    let collapsed = [];
    let expanded = true;
    if (id === 'done') {
      expanded = doneExpanded;
      if (!doneExpanded && collapseMs > 0) {
        const isCollapsed = tile => {
          if (tile.state === 'error') return false;
          const since = finishedOf(tile) ?? (Number.isFinite(finalSince[tile.key]) ? finalSince[tile.key] : null);
          return since !== null && nowMs - since > collapseMs;
        };
        collapsed = keys.filter(key => isCollapsed(byKey.get(key)));
        keys = keys.filter(key => !collapsed.includes(key));
      }
    } else if (id === 'earlier') {
      expanded = earlierExpanded ?? waiting > 0;
      if (!expanded) { collapsed = keys; keys = []; }
    }
    result.push({ id, heading: headingOf(id, members.length, errors, waiting), label: HEADINGS[id],
      extra: extraOf(id, errors, waiting), keys, collapsed, expanded,
      count: members.length, errors, waiting, states });
  }
  return result;
}

/**
 * Hält die Anordnung fest, solange die Maus über der Liste ist: jeder Schlüssel, den `previous` und `next` kennen,
 * bleibt in seiner alten Gruppe an seiner alten Stelle (Reihenfolge: sichtbare, dann eingeklappte); neue Schlüssel
 * kommen ans Ende ihrer Gruppe aus `next`; verschwundene und leere Gruppen fallen weg. Ob ein Schlüssel eingeklappt
 * ist, bestimmt `next` – außer beim Einklappen: Ein Schlüssel, der in `previous` sichtbar war, bleibt sichtbar
 * (Einklappen ist eine Bewegung unter der Maus und wartet bis zum Auftauen). Sonst läge er eingeklappt in seiner alten
 * Gruppe, etwa „Läuft“ oder „Fertig“ → „Frühere Sitzung“, wo niemand „+ N fertig“ zeichnet, und verschwände ganz.
 * `expanded` stammt aus `previous`.
 */
export function freezeLayout(previous, next) {
  const prevGroups = new Map((previous ?? []).map(group => [group.id, group]));
  const nextGroups = new Map((next ?? []).map(group => [group.id, group]));
  const shown = new Set((previous ?? []).flatMap(group => group.keys));
  const info = new Map();
  for (const group of next ?? []) {
    for (const key of group.keys) info.set(key, { collapsed: false, state: group.states?.[key] });
    for (const key of group.collapsed) info.set(key, { collapsed: !shown.has(key), state: group.states?.[key] });
  }
  const buckets = new Map();
  const placed = new Set();
  const place = (id, key) => {
    if (placed.has(key)) return;
    placed.add(key);
    if (!buckets.has(id)) buckets.set(id, []);
    buckets.get(id).push(key);
  };
  for (const group of previous ?? []) {
    for (const key of [...group.keys, ...group.collapsed]) if (info.has(key)) place(group.id, key);
  }
  for (const group of next ?? []) {
    for (const key of [...group.keys, ...group.collapsed]) place(group.id, key);
  }
  const result = [];
  for (const id of GROUP_ORDER) {
    const members = buckets.get(id);
    if (!members || members.length === 0) continue;
    const old = prevGroups.get(id);
    const base = nextGroups.get(id) ?? old;
    const states = {};
    for (const key of members) if (info.get(key).state !== undefined) states[key] = info.get(key).state;
    const known = Object.keys(states).length === members.length;
    const counted = known ? countStates(states) : { errors: base?.errors ?? 0, waiting: base?.waiting ?? 0 };
    result.push({
      id,
      heading: headingOf(id, members.length, counted.errors, counted.waiting), label: HEADINGS[id],
      extra: extraOf(id, counted.errors, counted.waiting),
      keys: members.filter(key => !info.get(key).collapsed),
      collapsed: members.filter(key => info.get(key).collapsed),
      expanded: old ? old.expanded : base.expanded,
      count: members.length, errors: counted.errors, waiting: counted.waiting, states,
    });
  }
  return result;
}

/**
 * Wie viele „letzte Arbeitszeilen“ jede laufende oder wartende Kachel zeigen darf, damit alles ohne Rollen passt.
 * Bedarf(r) = activeTiles · (tileChrome + (2 + r) · lineHeight) + extraLines · lineHeight + fixed; gewählt wird das
 * größte r von maxRecent bis minRecent, das passt. Passt nichts, gilt minRecent und `overflow` (die Liste rollt).
 * Ohne aktive Kachel bleibt es bei maxRecent (nur `fixed` kann überlaufen).
 */
export function distributeHeight({ available, fixed, activeTiles, extraLines, lineHeight, tileChrome,
  maxRecent = TILE_MAX_RECENT, minRecent = 1 }) {
  const need = r => activeTiles * (tileChrome + (2 + r) * lineHeight) + extraLines * lineHeight + fixed;
  if (!(activeTiles > 0)) return { recent: maxRecent, overflow: need(maxRecent) > available };
  for (let r = maxRecent; r >= minRecent; r--) {
    if (need(r) <= available) return { recent: r, overflow: false };
  }
  return { recent: minRecent, overflow: true };
}

/**
 * Namen der Einklapp-Zeile: die Namen mit „, “ verbunden, bei `more` dahinter „ …“; ohne Namen ''.
 * Schublade (agent-tiles.js) und Agentenfenster (agent-window-view.js) schreiben sie hinter das Wort der Zeile.
 * @param {{ names?: string[] | null, more?: boolean }} line
 */
export function foldNames(line) {
  const names = line && Array.isArray(line.names) ? line.names : [];
  if (names.length === 0) return '';
  return `${names.join(', ')}${line.more ? ' …' : ''}`;
}

function idleSinceOf(source, id) {
  const value = source instanceof Map ? source.get(id) : source && typeof source === 'object' && Object.hasOwn(source, id) ? source[id] : undefined;
  return Number.isFinite(value) ? value : null;
}

/**
 * Untätige Mitglieder eines Rahmens einklappen.
 * @param {object[]} members Agenten in Anzeigefolge
 * @param {{ idleSince: Object<string, number> | Map<string, number>, collapseMs: number, nowMs: number,
 *   selectedId: string | null, keepIds: Set<string> | null, expanded: boolean }} opts
 * @returns {{ shownIds: string[], idle: { count: number, names: string[], more: boolean, expanded: boolean } | null }}
 */
export function foldIdleMembers(members, opts) {
  const list = Array.isArray(members) ? members : [];
  const { idleSince, collapseMs, nowMs, selectedId = null, keepIds = null, expanded = false } = opts ?? {};
  const folded = new Set();
  if (collapseMs > 0) {
    for (const member of list) {
      if (member.state !== 'idle' || member.id === selectedId || (keepIds && keepIds.has(member.id))) continue;
      const since = idleSinceOf(idleSince, member.id);
      if (since !== null && nowMs - since > collapseMs) folded.add(member.id);
    }
  }
  const shownIds = list.filter(member => expanded || !folded.has(member.id)).map(member => member.id);
  if (folded.size === 0) return { shownIds, idle: null };
  const names = list.filter(member => folded.has(member.id)).map(member => (typeof member.name === 'string' && member.name !== '' ? member.name : String(member.id)));
  return { shownIds, idle: { count: folded.size, names: names.slice(0, 3), more: names.length > 3, expanded: !!expanded } };
}

function agentLines(agent, recentCount) {
  const state = agent.state;
  if (isFinalState(state)) {
    const line = activityLine(agent);
    return line ? [line] : [];
  }
  const limit = state === 'idle' ? Math.min(1, recentCount) : recentCount;
  if (!(limit > 0)) return [];
  const recent = (Array.isArray(agent.recent) ? agent.recent : []).filter(line => typeof line === 'string' && line);
  if (recent.length > 0) return recent.slice(-limit);
  const fallback = activityLine(agent);
  return fallback ? [fallback] : [];
}

function phrase(members) {
  const count = state => members.filter(agent => agent.state === state).length;
  const parts = [];
  for (const state of ['running', 'done', 'waiting', 'error', 'stopped']) {
    const n = count(state);
    if (n > 0) parts.push(countText(state, n));
  }
  return parts.join(', ');
}

function workflowText(tile, nowMs, recentCount) {
  const run = tile.run;
  const members = Array.isArray(tile.members) ? tile.members : [];
  const lines = [];
  if (tile.state === 'running' || tile.state === 'waiting') {
    const byId = new Map(members.map(agent => [agent.id, agent]));
    const gates = Array.isArray(run.gates) ? run.gates : [];
    for (let position = 0; position < gates.length; position++) {
      const gate = gates[position];
      if (gate.state !== 'running') continue;
      const inGate = (Array.isArray(gate.agentIds) ? gate.agentIds : []).filter(id => byId.has(id)).map(id => byId.get(id));
      const title = gateTitle(gate, position);
      const detail = phrase(inGate) || (Number.isFinite(gate.total) ? `${gate.done ?? 0}/${gate.total}` : '');
      lines.push(detail ? `${title}: ${detail}` : title);
    }
    if (lines.length === 0) {
      const all = phrase(members);
      if (all) lines.push(all);
    }
  }
  const waiting = members.filter(agent => agent.state === 'waiting').length;
  const meta = [T.tile.workflow];
  if (run.totalTokens != null) meta.push(T.metrics.tokens({ count: formatTokens(run.totalTokens) }));
  if (run.totalToolCalls != null) meta.push(toolsText(run.totalToolCalls));
  return {
    name: run.name,
    counter: `${run.doneCount ?? 0}/${run.agentCount ?? 0}`,
    status: `${stateView(tile.state).label} · ${formatDuration(runDurationMs(run, nowMs))}`,
    stateWord: stateView(tile.state).label,
    time: formatDuration(runDurationMs(run, nowMs)),
    label: '',
    meta: meta.join(' · '),
    metaTitle: '',
    lines: recentCount > 0 ? lines : [],
    attention: waiting === 0 ? '' : countText('waiting', waiting),
    hint: '',
    branch: '',
  };
}

/**
 * Kopf des Team-Rahmens: name „Team · ‹n› Mitglieder“ mit n = Kacheln im Rahmen,
 * counter „‹erledigt›/‹alle› erledigt“ (Wörter) aus den Aufgaben des Teams, title = Claudes Teamname (nur Tooltip); sonst leer.
 */
function teamText(tile) {
  const members = Array.isArray(tile.members) ? tile.members : [];
  const { done, total } = taskListView(tile.team?.tasks).progress;
  return {
    name: teamHeadText({ members }),
    counter: progressText(done, total),
    title: typeof tile.team?.name === 'string' ? tile.team.name : '',
    status: '',
    meta: '',
    metaTitle: '',
    lines: [],
    attention: '',
    hint: '',
    branch: '',
  };
}

/** „ · Runde ‹n›“ ab der zweiten Runde eines Subagenten oder Workflow-Agenten; Teammates nie. */
function roundSuffix(agent) {
  if (agent.kind === 'teammate' || !Number.isInteger(agent.round) || agent.round < 2) return '';
  return T.tile.round({ round: agent.round });
}

/**
 * Texte einer Kachel. Agent: name, status („läuft · 1:12“, ab der zweiten Runde „ · Runde ‹n›“ außer bei Teammates),
 * meta, metaTitle, lines, attention, hint (Teammate außerhalb eines Rahmens; mit `tile.inTeam` keiner), branch
 * (Branch im eigenen Worktree ohne Zeichen, sonst ''). Workflow: dazu counter („fertig/gesamt“); lines = eine Zeile je
 * laufendem Gate; branch ''. Team: `teamText` (name, counter, title, sonst leer).
 */
export function tileText(tile, nowMs, recentCount) {
  if (tile.type === 'workflow') return workflowText(tile, nowMs, recentCount);
  if (tile.type === 'team') return teamText(tile);
  const agent = tile.agent;
  const name = agentTitle(agent.name, agent.description);
  const metrics = metricsLine(agent);
  const word = stateView(agent.state).label;
  const time = formatDuration(elapsedMs(agent.started, agent.finished, nowMs));
  return {
    name,
    status: `${word} · ${time}` + roundSuffix(agent),
    stateWord: word + roundSuffix(agent),
    time,
    label: `${name}, ${stateSinceText(agent)}`,
    meta: metrics.text,
    metaTitle: metrics.title,
    lines: agentLines(agent, recentCount),
    attention: agent.state === 'waiting' ? attentionText(agent.attention) : '',
    hint: agent.kind === 'teammate' && tile.inTeam !== true ? TEAMMATE_HINT : '',
    branch: worktreeLine(agent),
  };
}

/**
 * Vergleicht Signaturen (Text je Kachel, den die DOM-Schicht aus den angezeigten Werten bildet) mit dem vorigen Stand.
 * @param {Map<string, string> | null} previous
 * @param {{ key: string, signature: string }[]} entries
 * @returns {{ changed: string[], removed: string[], next: Map<string, string> }} changed = neue und geänderte Schlüssel
 */
export function diffSignatures(previous, entries) {
  const before = previous instanceof Map ? previous : new Map();
  const next = new Map();
  const changed = [];
  for (const { key, signature } of entries) {
    next.set(key, signature);
    if (before.get(key) !== signature) changed.push(key);
  }
  const removed = [...before.keys()].filter(key => !next.has(key));
  return { changed, removed, next };
}
