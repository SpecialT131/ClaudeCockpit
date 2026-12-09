// sidebar-policy.js – reine Regeln der Seitenleiste
// Stand: 2026-12-06

import { countText } from './agent-states.js';
import { agentsTexts as T } from './texts/agents.js';

export const SIDEBAR_DEFAULTS = Object.freeze({ autoOpen: true, autoCloseSeconds: 60, width: 380 });
export const SIDEBAR_MIN_WIDTH = 300;
export const SIDEBAR_MAX_WIDTH = 600;
/** Mindestanteil des Terminals an der Fensterbreite. */
export const TERMINAL_MIN_SHARE = 0.6;
export const KEY_STEP = 16;
export const KEY_STEP_LARGE = 64;
/** Reiter der Seitenleiste in dieser Reihenfolge. */
export const SIDEBAR_TABS = Object.freeze(['agents', 'files', 'messages', 'artifacts']);

const ACTIVE = new Set(['running', 'waiting', 'idle']);
/** Rang der Zustände für den Team-Rahmen: der dringendste zuerst. */
const TEAM_RANK = Object.freeze(['waiting', 'running', 'idle', 'error', 'done', 'stopped', 'ended']);

/** Schlüssel des Teams eines Agenten (`teamKey`, nicht leer) oder null. */
export function teamKeyOf(agent) {
  return typeof agent?.teamKey === 'string' && agent.teamKey !== '' ? agent.teamKey : null;
}

/** Zustand des Rahmens: der des ersten Mitglieds mit dem kleinsten Rang; ein unbekannter Zustand zählt wie running. */
function teamState(states) {
  const rankOf = state => {
    const at = TEAM_RANK.indexOf(state);
    return at < 0 ? TEAM_RANK.indexOf('running') : at;
  };
  let best = null;
  for (const state of states) {
    if (best === null || rankOf(state) < rankOf(best)) best = state;
  }
  return best;
}

/**
 * Kacheln der obersten Ebene: erst die Läufe, dann in der Reihenfolge der Agenten die Teams (beim ersten Mitglied) und
 * die Agenten ohne bekannten Lauf und ohne Team, zuletzt die Teams mit Aufgaben, zu denen noch keine Mitglieds-Kachel
 * gehört. Agenten eines bekannten Laufs haben keine eigene Kachel, auch mit `teamKey`.
 * Doppelte Kennungen: der letzte Eintrag gilt (Platz des ersten).
 * Team-Kachel `t:‹teamKey›`: Zustand des dringendsten Mitglieds; `currentSession` nach `TeamDto.currentSession`, wenn
 * `teams` das Team kennt, sonst irgendein
 * Mitglied der aktuellen Sitzung. Ein Rahmen nur aus dem Team (ohne Mitglied) hat Zustand running, ist aber nicht
 * `active` – er öffnet die Leiste nie.
 * @param {object | null} snapshot TrackerSnapshot
 * @param {object[] | null} [teams] TeamDto aus der Nachricht `team`, null = unbekannt
 * @returns {{ key: string, type: 'agent' | 'workflow' | 'team', id: string, state: string, active: boolean,
 *   currentSession: boolean }[]}
 */
export function topLevelTiles(snapshot, teams = null) {
  const agents = Array.isArray(snapshot?.agents) ? snapshot.agents : [];
  const workflows = Array.isArray(snapshot?.workflows) ? snapshot.workflows : [];
  const known = new Set(workflows.map(run => run.key));
  const waitingRuns = new Set(
    agents.filter(agent => known.has(agent.workflowKey) && agent.state === 'waiting').map(agent => agent.workflowKey));
  const teamsByKey = new Map();
  for (const team of Array.isArray(teams) ? teams : []) {
    if (team && typeof team.key === 'string' && team.key !== '') teamsByKey.set(team.key, team);
  }
  const unique = new Map();
  for (const agent of agents) unique.set(agent.id, agent);

  const tiles = new Map();
  for (const run of workflows) {
    const state = waitingRuns.has(run.key) ? 'waiting' : run.state;
    tiles.set(`w:${run.key}`, {
      key: `w:${run.key}`, type: 'workflow', id: run.key, state, active: ACTIVE.has(state),
      currentSession: run.currentSession === true,
    });
  }
  const members = new Map(); // teamKey → Mitglieder
  for (const agent of unique.values()) {
    if (agent.workflowKey != null && known.has(agent.workflowKey)) continue;
    const teamKey = teamKeyOf(agent);
    if (teamKey !== null) {
      if (!members.has(teamKey)) {
        members.set(teamKey, []);
        tiles.set(`t:${teamKey}`, null); // Platz beim ersten Mitglied, Inhalt unten
      }
      members.get(teamKey).push(agent);
      continue;
    }
    tiles.set(`a:${agent.id}`, {
      key: `a:${agent.id}`, type: 'agent', id: agent.id, state: agent.state, active: ACTIVE.has(agent.state),
      currentSession: agent.currentSession === true,
    });
  }
  for (const [teamKey, list] of members) {
    const state = teamState(list.map(agent => agent.state));
    const team = teamsByKey.get(teamKey);
    tiles.set(`t:${teamKey}`, {
      key: `t:${teamKey}`, type: 'team', id: teamKey, state, active: ACTIVE.has(state),
      currentSession: team ? team.currentSession === true : list.some(agent => agent.currentSession === true),
    });
  }
  for (const team of teamsByKey.values()) {
    if (members.has(team.key) || team.tasks == null || typeof team.tasks !== 'object') continue;
    tiles.set(`t:${team.key}`, {
      key: `t:${team.key}`, type: 'team', id: team.key, state: 'running', active: false,
      currentSession: team.currentSession === true,
    });
  }
  return [...tiles.values()];
}

/** Konfiguration der Leiste mit Standardwerten je Schlüssel (der Host prüft schon, die Seite bleibt robust). */
export function normalizeSidebarConfig(raw) {
  const c = raw && typeof raw === 'object' ? raw : {};
  return {
    autoOpen: typeof c.autoOpen === 'boolean' ? c.autoOpen : SIDEBAR_DEFAULTS.autoOpen,
    autoCloseSeconds: Number.isFinite(c.autoCloseSeconds) && c.autoCloseSeconds >= 0
      ? c.autoCloseSeconds : SIDEBAR_DEFAULTS.autoCloseSeconds,
    width: Number.isFinite(c.width) ? c.width : SIDEBAR_DEFAULTS.width,
  };
}

/** Breite der Leiste in ganzen Pixeln: 300 bis 600, höchstens 40 % des Fensters. */
export function sidebarWidth(windowWidth, desired) {
  const want = Number.isFinite(desired) ? Math.round(desired) : SIDEBAR_DEFAULTS.width;
  const clamped = Math.min(SIDEBAR_MAX_WIDTH, Math.max(SIDEBAR_MIN_WIDTH, want));
  const room = Number.isFinite(windowWidth) ? Math.floor(windowWidth * (1 - TERMINAL_MIN_SHARE)) : 0;
  return Math.max(0, Math.min(clamped, room));
}

/** Grenzen der gewöhnlichen Leiste: clamp(Fensterbreite, Wunsch), Pos1 = min, Ende = max (Stufe B: als Parameter). */
export const SIDEBAR_LIMITS = Object.freeze({ clamp: sidebarWidth, min: SIDEBAR_MIN_WIDTH, max: SIDEBAR_MAX_WIDTH });

/** Breite beim Ziehen am Griff: nach links wird die Leiste breiter. */
export function dragWidth(startWidth, startX, currentX, windowWidth, limits = SIDEBAR_LIMITS) {
  return limits.clamp(windowWidth, startWidth + (startX - currentX));
}

/** Neue Breite für eine Taste am Griff, null für andere Tasten. */
export function keyWidth(current, key, shift, windowWidth, limits = SIDEBAR_LIMITS) {
  const step = shift ? KEY_STEP_LARGE : KEY_STEP;
  switch (key) {
    case 'ArrowLeft': return limits.clamp(windowWidth, current + step);
    case 'ArrowRight': return limits.clamp(windowWidth, current - step);
    case 'Home': return limits.clamp(windowWidth, limits.min);
    case 'End': return limits.clamp(windowWidth, limits.max);
    default: return null;
  }
}

/** Nächster Reiter für eine Taste an der Reiterleiste, null für andere Tasten. */
export function sidebarTabKey(current, key) {
  const count = SIDEBAR_TABS.length;
  const at = Math.max(0, SIDEBAR_TABS.indexOf(current));
  switch (key) {
    case 'ArrowRight': return SIDEBAR_TABS[(at + 1) % count];
    case 'ArrowLeft': return SIDEBAR_TABS[(at - 1 + count) % count];
    case 'Home': return SIDEBAR_TABS[0];
    case 'End': return SIDEBAR_TABS[count - 1];
    default: return null;
  }
}

/** Voller Text: Tooltip und Sprechtext des Reiters (Reiter „Agenten“). */
export function agentsTabLabel(activeCount) {
  return activeCount > 0 ? T.sidebar.agentsTabActive({ count: activeCount }) : T.sidebar.agentsTab;
}

/** Knopf `#sidebar-toggle` der Statusleiste: Wort immer „Seitenleiste“, Tooltip und Sprechtext nennen die aktiven Agenten, die Zahl steht getrennt als Marke. */
export function sidebarToggleText(activeCount) {
  const n = Number.isInteger(activeCount) && activeCount > 0 ? activeCount : 0;
  if (n === 0) return { label: T.sidebar.toggleLabel, title: T.sidebar.toggleTitle, count: '' };
  return { label: T.sidebar.toggleLabel, title: T.sidebar.toggleTitleActive({ count: n }), count: String(n) };
}

/** „1 wartet“ / „n warten“, bei 0 oder ungültig ''. */
export function waitingText(waiting) {
  if (!(waiting > 0)) return '';
  return countText('waiting', waiting);
}

/**
 * Zustand und Auslöser der Leiste. Der Aufrufer meldet mit opened/closed, was er tatsächlich getan hat.
 * @returns {{ setConfig(c: object): void, agents(snapshot: object, nowMs: number): 'open' | null,
 *   tick(nowMs: number, busy: boolean): 'close' | null, setAgentWindowOpen(open: boolean): void, opened(nowMs: number): void, closed(nowMs: number): void,
 *   readonly isOpen: boolean }}
 */
export function createSidebarPolicy(config) {
  let cfg = normalizeSidebarConfig(config);
  const seen = new Set();
  let open = false;
  let openedAt = 0;
  let quietSince = null;
  let lastBusy = 0;
  let windowOpen = false; // Agentenfenster offen: kein automatisches Aufklappen

  return {
    setConfig(c) {
      cfg = normalizeSidebarConfig(c);
    },
    agents(snapshot, nowMs) {
      const tiles = topLevelTiles(snapshot);
      const fresh = tiles.some(tile => tile.active && !seen.has(tile.key));
      for (const tile of tiles) seen.add(tile.key);
      if (tiles.some(tile => tile.active)) quietSince = null;
      else if (tiles.length > 0 && quietSince === null) quietSince = nowMs;
      return !open && !windowOpen && cfg.autoOpen && fresh ? 'open' : null;
    },
    tick(nowMs, busy) {
      if (busy) lastBusy = nowMs;
      if (!open || cfg.autoCloseSeconds <= 0 || quietSince === null || busy) return null;
      const since = Math.max(quietSince, openedAt, lastBusy);
      return nowMs >= since + cfg.autoCloseSeconds * 1000 ? 'close' : null;
    },
    /** Agentenfenster offen oder zu (agent-window an die Hauptseite): nur das automatische Öffnen ruht. */
    setAgentWindowOpen(value) {
      windowOpen = value === true;
    },
    opened(nowMs) {
      open = true;
      openedAt = nowMs;
    },
    closed() {
      open = false;
    },
    get isOpen() {
      return open;
    },
  };
}
