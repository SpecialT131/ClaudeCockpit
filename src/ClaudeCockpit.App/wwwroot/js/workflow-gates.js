// workflow-gates.js – reine Regeln der Gates und des Kopfs eines Workflow-Laufs
// Stand: 2026-12-06

import {
  stateView, formatDuration, formatTokens, toolsText, runDurationMs, countText, gateTitle, isActiveState, stateCounts,
} from './agent-states.js';
import { agentsTexts as T } from './texts/agents.js';

const PENDING = Object.freeze({ icon: 'pending', label: T.gate.pending, className: 'gate--pending' });

function numberOf(value) {
  return Number.isFinite(value) ? value : 0;
}

/**
 * Anzeige eines Gates. `pending` → Symbol pending + „noch nicht begonnen“ (`gate--pending`); `running`/`done` über stateView;
 * `done` mit weniger fertigen Agenten als gesamt (`done < total`) → Symbol ended + „beendet“. Titel über gateTitle.
 * @returns {{ key: string, number: string, title: string, counter: string, state: string, icon: string,
 *   label: string, className: string, detail: string }}
 */
export function gateView(gate) {
  const index = Number.isFinite(gate?.index) ? gate.index : 0;
  const total = numberOf(gate?.total);
  const done = numberOf(gate?.done);
  const state = typeof gate?.state === 'string' ? gate.state : '';
  let look;
  if (state === 'pending') look = PENDING;
  else if (state === 'done' && done < total) look = stateView('ended');
  else look = stateView(state);
  const number = index < 0 ? '' : String(index + 1);
  return {
    key: String(index), number, title: gateTitle(gate), counter: `${done}/${total}`, state,
    icon: look.icon, label: look.label, className: look.className,
    detail: typeof gate?.detail === 'string' ? gate.detail : '',
  };
}

/**
 * Gate, das der Lauf nicht nennt (nur bei unstimmigen Daten: „Ohne Gate“ aus gateMembers ohne Eintrag in `run.gates`):
 * Zustand und Zähler aus seinen Agenten – `running`, solange einer aktiv ist, sonst `done`; `done` = Zahl der fertigen.
 * Fehlende Agenten (undefined) zählen nicht. → Gate wie in `run.gates` (für gateView)
 */
export function fallbackGate(key, members) {
  const list = (Array.isArray(members) ? members : []).filter(agent => agent && typeof agent === 'object');
  return {
    index: Number(key), title: '', detail: null,
    state: list.some(agent => isActiveState(agent.state)) ? 'running' : 'done',
    total: list.length, done: list.filter(agent => agent.state === 'done').length,
  };
}

/** Offen oder zu: die Wahl des Nutzers (`choices[key]`) gilt vor der Regel (läuft offen, fertig und nicht begonnen zu). */
export function gateExpanded(gate, choices) {
  const key = String(gate?.index);
  const choice = choices?.[key];
  if (typeof choice === 'boolean') return choice;
  return gate?.state === 'running';
}

/**
 * Kopf eines Laufs: Name, Lauf-Kennung, Zustand,
 * Laufzeit (`runDurationMs`), Zähler je Zustand (Symbol, Zahl und Wort
 * in der Form der Kachel), „<n> Tokens“ und „<n> Tools“ (je „–“ ohne Angabe).
 * @returns {{ name: string, runId: string, icon: string, label: string, className: string, duration: string,
 *   counts: { state: string, count: number, icon: string, className: string, text: string }[], tokens: string, tools: string }}
 */
export function runHeader(run, agents, nowMs) {
  const look = stateView(run?.state);
  return {
    name: run?.name ?? '', runId: run?.runId ?? '',
    icon: look.icon, label: look.label, className: look.className,
    duration: formatDuration(runDurationMs(run, nowMs)),
    counts: stateCounts(agents).map(({ state, count }) => {
      const view = stateView(state);
      return { state, count, icon: view.icon, className: view.className, text: countText(state, count) };
    }),
    tokens: run?.totalTokens == null ? '–' : T.metrics.tokens({ count: formatTokens(run.totalTokens) }),
    tools: run?.totalToolCalls == null ? '–' : toolsText(run.totalToolCalls),
  };
}
