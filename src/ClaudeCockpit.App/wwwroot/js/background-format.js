// background-format.js – Texte und Regeln der Hintergrund-Sitzungen
// Zweck: rein, ohne DOM und ohne Uhr: gültige Einträge aus snapshot.background.sessions (Nachricht agents), Zustand
//        mit Symbol, Text und Klasse, Titel der Kachel, Zähler in Ein- und Mehrzahl, die Zeile der Seitenleiste, der
//        Satz im Endbereich nach /bg und die Texte des Dialogs beim Schließen. Die Seiten zeichnen damit
//        (agent-window-groups.js und agent-window-view.js: Rahmen „Hintergrund“; agent-tiles.js: Zeile in der
//        Seitenleiste; exit-panel.js: Satz im Endbereich).
// Stand: 2026-12-06

import { countText } from './agent-states.js';
import { agentsTexts as T } from './texts/agents.js';

/** Schlüssel des Rahmens im Agentenfenster und Wert von frame in agent-window-open/-target (AgentWindowFrames.Background). */
export const BACKGROUND_FRAME = 'background';

/** Satz jeder Kachel im Rahmen „Hintergrund“. */
export const BACKGROUND_HINT = T.background.hint;

const STATES = Object.freeze({
  running: Object.freeze({ icon: 'running', text: T.background.state.running, cls: 'state-running' }),
  waiting: Object.freeze({ icon: 'waiting', text: T.background.state.waiting, cls: 'state-waiting' }),
  ready: Object.freeze({ icon: 'idle', text: T.background.state.ready, cls: 'state-idle' }),
});
const UNKNOWN = Object.freeze({ icon: 'unknown', text: T.background.state.unknown, cls: 'state-unknown' });

/** Regel der Kurzkennung (HookOrigin.IsValidJobId): beginnt nie mit „-“, höchstens 64 Zeichen, nur ASCII. */
const JOB_ID = /^[0-9A-Za-z][0-9A-Za-z_-]{0,63}$/;

const CLOSE_STATES = Object.freeze({
  working: T.background.closeState.working, blocked: T.background.closeState.blocked, done: T.background.closeState.done,
  failed: T.background.closeState.failed, stopped: T.background.closeState.stopped,
  running: T.background.closeState.running, waiting: T.background.closeState.waiting, ready: T.background.closeState.ready,
});

function isJobId(value) {
  return typeof value === 'string' && JOB_ID.test(value);
}

function count(n) {
  return Number.isInteger(n) && n > 0 ? n : 0;
}

/**
 * Gültige Einträge aus snapshot.background.sessions in der Folge des Hosts (nach since); sonst [].
 * @param {{ background?: { sessions?: object[] } | null } | null | undefined} snapshot TrackerSnapshot
 * @returns {object[]}
 */
export function backgroundSessions(snapshot) {
  const list = snapshot && typeof snapshot === 'object' ? snapshot.background?.sessions : null;
  if (!Array.isArray(list)) return [];
  const byKey = new Map();
  for (const session of list) {
    if (!session || typeof session !== 'object') continue;
    if (typeof session.key !== 'string' || session.key === '' || !Object.hasOwn(STATES, session.state)) continue;
    byKey.set(session.key, session);
  }
  return [...byKey.values()];
}

/** Zustand einer Hintergrund-Sitzung: { icon, text, cls } (Kopie). */
export function backgroundStateView(state) {
  const view = typeof state === 'string' && Object.hasOwn(STATES, state) ? STATES[state] : UNKNOWN;
  return { ...view };
}

/** Titel der Kachel: „Hintergrund ‹Kurzkennung›“, ohne gültige Kurzkennung „Hintergrund-Sitzung ohne Kurzkennung“. */
export function backgroundTitle(session) {
  const jobId = session && typeof session === 'object' ? session.jobId : null;
  return isJobId(jobId) ? T.background.title({ jobId }) : T.background.titleNoId;
}

/** Laufende Subagenten einer Sitzung: '' (0 oder ungültig), „1 Agent“, „‹n› Agenten“. */
export function agentsText(n) {
  const value = count(n);
  if (value === 0) return '';
  return value === 1 ? T.background.agentsOne : T.background.agentsMany({ count: value });
}

/** Zähler im Kopf des Rahmens: „1 Sitzung“ / „‹n› Sitzungen“ (ungültig → 0). */
export function sessionsCountText(n) {
  const value = count(n);
  return value === 1 ? T.background.sessionsOne : T.background.sessionsMany({ count: value });
}

function sessionList(sessions) {
  return Array.isArray(sessions) ? sessions.filter(session => session && typeof session === 'object') : [];
}

/**
 * Wartende Sitzungen als Zähler ohne Symbol: '' | „1 wartet“ | „‹w› warten“. sessions = Ergebnis von backgroundSessions.
 */
export function backgroundWaitingText(sessions) {
  const waiting = sessionList(sessions).filter(session => session.state === 'waiting').length;
  return waiting > 0 ? countText('waiting', waiting) : '';
}

/**
 * Teile der Zeile in der Seitenleiste: count „‹n› im Hintergrund“ (ohne Sitzungen ''), waiting „1 wartet“ /
 * „‹w› warten“ (ohne Wartende ''). sessions = Ergebnis von backgroundSessions.
 * @returns {{ count: string, waiting: string }}
 */
export function sidebarLineParts(sessions) {
  const list = sessionList(sessions);
  if (list.length === 0) return { count: '', waiting: '' };
  return { count: T.background.inBackground({ count: list.length }), waiting: backgroundWaitingText(list) };
}

/** Satz im Endbereich nach /bg; ungültige oder leere Kennung → ''. */
export function movedText(jobId) {
  if (!isJobId(jobId)) return '';
  return T.background.moved({ jobId });
}

/** Satz des Dialogs beim Schließen: Ein- und Mehrzahl. */
export function closeDialogText(n) {
  const value = count(n);
  return value === 1
    ? T.background.closeOne
    : T.background.closeMany({ count: value });
}

/**
 * Zustand einer Zeile des Dialogs: aus claude agents --json working „arbeitet“, blocked „wartet auf dich“,
 * done „fertig“, failed „fehlgeschlagen“, stopped „gestoppt“; eigene running „arbeitet“, waiting „wartet auf dich“,
 * ready „bereit“; sonst „läuft“.
 */
export function closeStateText(state) {
  return typeof state === 'string' && Object.hasOwn(CLOSE_STATES, state) ? CLOSE_STATES[state] : T.background.closeState.fallback;
}
