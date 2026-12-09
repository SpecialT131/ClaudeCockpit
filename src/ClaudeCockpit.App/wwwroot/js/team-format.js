// team-format.js – Aufgabenliste, Kopf des Team-Rahmens und Teammate-Farben als reine Regeln
// Zweck: bereitet die Aufgaben eines Teams bzw. der Sitzung ohne Team (TaskListDto) und den Kopf des Team-Rahmens für
//        die Seitenleiste auf und bildet
//        Claudes Farbnamen der Teammates auf CSS-Variablen ab. Die DOM-Schicht zeichnet
//        nur noch; agent-groups.js nimmt Kopf und Fortschritt für die Team-Kachel, message-format.js die Farben.
// Stand: 2026-12-06

import { agentsTexts as T } from './texts/agents.js';

/** Claudes Farbnamen der Teammates mit eigener Variable in tokens.css. */
export const TEAMMATE_COLORS = Object.freeze(['red', 'blue', 'green', 'yellow', 'purple', 'orange', 'pink', 'cyan']);

const NEUTRAL = '--teammate-neutral';

const STATES = Object.freeze({
  in_progress: { rank: 0, status: 'in_progress', icon: 'running', label: T.team.taskState.in_progress, dim: false },
  pending: { rank: 1, status: 'pending', icon: 'pending', label: T.team.taskState.pending, dim: false },
  completed: { rank: 2, status: 'completed', icon: 'check', label: T.team.taskState.completed, dim: true },
});

/** Name der CSS-Variablen für Claudes Farbnamen eines Teammates, z. B. „--teammate-blue“; unbekannt neutral. */
export function teammateColorVar(name) {
  if (typeof name !== 'string') return NEUTRAL;
  const key = name.trim().toLowerCase();
  return TEAMMATE_COLORS.includes(key) ? `--teammate-${key}` : NEUTRAL;
}

function stateOf(status) {
  return Object.hasOwn(STATES, status) ? STATES[status] : STATES.pending;
}

function textOf(value) {
  return typeof value === 'string' ? value : value == null ? '' : String(value);
}

const DIGITS = /^\d+$/;

/** Nummern: reine Ziffernfolgen numerisch (ohne Rechnen, auch sehr lange), davor; sonst Textfolge. */
function compareIds(a, b) {
  const x = DIGITS.test(a);
  const y = DIGITS.test(b);
  if (x !== y) return x ? -1 : 1;
  if (x) {
    const p = a.replace(/^0+(?=\d)/, '');
    const q = b.replace(/^0+(?=\d)/, '');
    if (p.length !== q.length) return p.length < q.length ? -1 : 1;
    return p < q ? -1 : p > q ? 1 : 0;
  }
  return a < b ? -1 : a > b ? 1 : 0;
}

function emptyView() {
  return {
    counts: { pending: 0, inProgress: 0, completed: 0 },
    countsText: '',
    progress: { done: 0, inProgress: 0, total: 0 },
    rows: [],
    allDoneText: '',
    hasOwners: false,
  };
}

function blockedText(task, completed) {
  if (!Array.isArray(task.blockedBy)) return '';
  const open = [];
  for (const raw of task.blockedBy) {
    const id = textOf(raw);
    if (id === '' || completed.has(id) || open.includes(id)) continue;
    open.push(id);
  }
  return open.length === 0 ? '' : T.team.blockedBy({ ids: open.map(id => `#${id}`).join(', ') });
}

/**
 * Aufgabenliste für Block und Kopf.
 * @param {{ items: object[], allDone: boolean, total: number } | null | undefined} list TaskListDto
 * @returns {{ counts: { pending: number, inProgress: number, completed: number }, countsText: string,
 *   progress: { done: number, inProgress: number, total: number }, rows: { id: string, icon: string, status: string, stateLabel: string,
 *   text: string, owner: string | null, ownerColorVar: string | null, blockedText: string, dim: boolean }[],
 *   allDoneText: string, hasOwners: boolean }}
 */
export function taskListView(list) {
  if (!list || typeof list !== 'object') return emptyView();
  const items = (Array.isArray(list.items) ? list.items : []).filter(task => task && typeof task === 'object');

  if (list.allDone === true) {
    const total = Number.isInteger(list.total) && list.total > 0 ? list.total : items.length;
    if (total === 0) return emptyView();
    return {
      counts: { pending: 0, inProgress: 0, completed: total },
      countsText: '',
      progress: { done: total, inProgress: 0, total },
      rows: [],
      allDoneText: allDoneText(total),
      hasOwners: false,
    };
  }
  if (items.length === 0) return emptyView();

  const completed = new Set(items.filter(task => stateOf(task.status) === STATES.completed).map(task => textOf(task.id)));
  const entries = items.map((task, index) => ({ task, index, id: textOf(task.id), state: stateOf(task.status) }));
  entries.sort((a, b) => a.state.rank - b.state.rank || compareIds(a.id, b.id) || a.index - b.index);

  const counts = { pending: 0, inProgress: 0, completed: 0 };
  const rows = [];
  for (const { task, id, state } of entries) {
    if (state === STATES.in_progress) counts.inProgress++;
    else if (state === STATES.completed) counts.completed++;
    else counts.pending++;
    const subject = textOf(task.subject);
    const owner = typeof task.owner === 'string' && task.owner.trim() !== '' ? task.owner.trim() : null;
    rows.push({
      id,
      icon: state.icon,
      status: state.status,
      stateLabel: state.label,
      text: subject === '' ? `#${id}` : `#${id} ${subject}`,
      owner,
      ownerColorVar: owner === null ? null : teammateColorVar(task.ownerColor),
      blockedText: state === STATES.completed ? '' : blockedText(task, completed),
      dim: state.dim,
    });
  }
  return {
    counts,
    countsText: T.team.counts({ pending: counts.pending, inProgress: counts.inProgress, completed: counts.completed }),
    progress: { done: counts.completed, inProgress: counts.inProgress, total: rows.length },
    rows,
    allDoneText: '',
    hasOwners: rows.some(row => row.owner !== null),
  };
}

/** „alle ‹n› erledigt“ (die gehaltene Liste; das Symbol check setzt die Darstellung davor). */
export function allDoneText(count) {
  return T.team.allDone({ count });
}

/** Zähler im Kopf in Wörtern: „2/5 erledigt“; ohne Aufgaben (total nicht > 0) leer. */
export function progressText(done, total) {
  if (!(total > 0)) return '';
  return T.team.progress({ done: done ?? 0, total });
}

/** Kopf des Team-Rahmens ohne Namen: „Team · ‹n› Mitglieder“, ohne Mitglieder „Team“. */
export function teamHeadText(team) {
  const count = Array.isArray(team?.members) ? team.members.length : 0;
  if (count === 0) return T.team.head;
  return T.team.headMembers({ count });
}
