// history-format.js – Zeilen der Ansicht „Verlauf“ im Agentenfenster
// Zweck: reine Anzeigeregeln für die Einträge der Nachricht history:
//        historyRow(item, nowMs) → { time, icon, label, text, detail, target, className } je Art, die Reihenfolge
//        neueste zuerst (historyItemsNewestFirst), der Text bei weggefallenen Einträgen und der Leersatz. Kein DOM, keine
//        Uhr: nowMs kommt als Parameter. Gezeichnet wird in history-tab.js.
// Stand: 2026-12-06

import { clockText, formatDuration, parseTime, stateView } from './agent-states.js';
import { formatDayMonth } from './format.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

export const EMPTY_HISTORY = T.history.empty;

/** Verb je Endzustand eines Agenten bzw. Laufs. */
const AGENT_ENDED = Object.freeze({ ...T.history.agentEnded });
const RUN_ENDED = Object.freeze({ ...T.history.runEnded });

const hasText = value => typeof value === 'string' && value !== '';
const count = value => (Number.isInteger(value) && value >= 0 ? value : null);
const runText = name => (hasText(name) ? T.history.run({ name }) : T.history.runPlain);
const agentsText = n => T.history.agentsCount({ n });

/** Gültiger Eintrag: Objekt mit ganzer Kennung und Art als Text. */
function isItem(item) {
  return !!item && typeof item === 'object' && Number.isInteger(item.id) && typeof item.kind === 'string';
}

/** Lokales Datum „TT.MM. “, wenn `ms` nicht am selben Tag wie `nowMs` liegt; sonst ''. */
function dayPrefix(ms, nowMs) {
  if (ms === null || !Number.isFinite(nowMs)) return '';
  const at = new Date(ms);
  const now = new Date(nowMs);
  if (!Number.isFinite(at.getTime()) || !Number.isFinite(now.getTime())) return '';
  if (at.getFullYear() === now.getFullYear() && at.getMonth() === now.getMonth() && at.getDate() === now.getDate()) return ''; // format-ok: Rechnung
  return `${formatDayMonth(at)} `;
}

function timeText(at, nowMs) {
  const clock = clockText(at);
  return clock === '' ? '' : dayPrefix(parseTime(at), nowMs) + clock;
}

function agentEnded(item) {
  const look = stateView(item.state);
  const known = Object.hasOwn(AGENT_ENDED, item.state);
  const who = hasText(item.name) ? T.history.agentNamed({ name: item.name }) : T.history.agentPlain;
  const detail = [];
  if (hasText(item.runKey)) detail.push(runText(item.runName));
  if (hasText(item.reason)) detail.push(item.reason);
  return {
    icon: look.icon, label: look.label, className: look.className,
    text: known ? T.history.endedText({ who, word: AGENT_ENDED[item.state] }) : T.history.stateText({ who, label: look.label }),
    detail: detail.join(' · '),
    target: hasText(item.agentId) ? { agentId: item.agentId } : null,
  };
}

function gateDone(item) {
  const index = Number.isInteger(item.gateIndex) && item.gateIndex >= 0 ? item.gateIndex : null;
  const gate = hasText(item.gateTitle) ? T.history.gateNamed({ title: item.gateTitle }) : index !== null ? T.history.gateNumber({ number: index + 1 }) : T.history.gatePlain;
  const done = count(item.done);
  const total = count(item.total);
  return {
    icon: 'done', label: T.history.gateDoneLabel, className: 'state-done',
    text: T.history.gateDoneText({ gate }),
    detail: done !== null && total !== null ? `${done}/${total}` : '',
    target: hasText(item.runKey) ? { runKey: item.runKey } : null,
  };
}

function runStarted(item) {
  return {
    icon: 'workflow', label: T.history.startedLabel, className: 'state-event',
    text: T.history.startedText({ run: runText(item.runName) }),
    detail: '',
    target: hasText(item.runKey) ? { runKey: item.runKey } : null,
  };
}

function runEnded(item) {
  const look = stateView(item.state);
  const known = Object.hasOwn(RUN_ENDED, item.state);
  const detail = [];
  const total = count(item.total);
  if (total !== null) detail.push(agentsText(total));
  if (Number.isFinite(item.durationMs) && item.durationMs >= 0) detail.push(T.history.duration({ time: formatDuration(item.durationMs) }));
  return {
    icon: look.icon, label: look.label, className: look.className,
    text: known ? T.history.runEndedText({ run: runText(item.runName), word: RUN_ENDED[item.state] }) : T.history.stateText({ who: runText(item.runName), label: look.label }),
    detail: detail.join(' · '),
    target: hasText(item.runKey) ? { runKey: item.runKey } : null,
  };
}

function wait(item) {
  let text;
  if (item.waitKind === 'question') text = hasText(item.summary) ? T.history.questionSummary({ summary: item.summary }) : T.history.question;
  else {
    const head = hasText(item.tool) ? T.history.permissionTool({ tool: item.tool }) : T.history.permission;
    text = hasText(item.summary) ? T.history.permissionWithSummary({ head, summary: item.summary, hasTool: hasText(item.tool) }) : head;
  }
  const ended = item.endedAt == null ? '' : clockText(item.endedAt);
  const done = item.endedAt != null;
  return {
    icon: done ? 'ended' : 'waiting', label: done ? T.history.waitDone : T.history.waitOpen, className: done ? stateView('stopped').className : 'state-waiting',
    text,
    detail: done ? (ended !== '' ? T.history.waitDoneAt({ time: ended }) : T.history.waitDone) : '',
    target: null,
  };
}

/**
 * Zeile eines Eintrags der Nachricht history.
 * @param {object} item HistoryItemDto (id, at, kind, agentId, name, …)
 * @param {number} nowMs Uhr der Seite (nur für das Datum vor der Uhrzeit)
 * @returns {{ time: string, icon: string, label: string, text: string, detail: string,
 *             target: { agentId: string } | { runKey: string } | null, className: string }}
 */
export function historyRow(item, nowMs) {
  const entry = item && typeof item === 'object' ? item : {};
  let row;
  switch (entry.kind) {
    case 'agent-ended': row = agentEnded(entry); break;
    case 'gate-done': row = gateDone(entry); break;
    case 'run-started': row = runStarted(entry); break;
    case 'run-ended': row = runEnded(entry); break;
    case 'wait': row = wait(entry); break;
    case 'main-done':
      row = { icon: 'done', label: T.history.stateDone, className: 'state-done', text: T.history.mainDone, detail: '', target: null };
      break;
    case 'main-failed':
      row = { icon: 'error', label: T.history.stateError, className: 'state-error', text: T.history.mainFailed,
        detail: hasText(entry.reason) ? entry.reason : '', target: null };
      break;
    default: {
      const look = stateView(null);
      row = { icon: look.icon, label: look.label, className: look.className, text: T.history.unknown, detail: '', target: null };
    }
  }
  return { time: timeText(entry.at, nowMs), icon: row.icon, label: row.label, text: row.text, detail: row.detail,
    target: row.target, className: row.className };
}

/** Gültige Einträge, neueste zuerst (der Host schickt älteste zuerst); doppelte Kennungen: der erste gilt. */
export function historyItemsNewestFirst(items) {
  if (!Array.isArray(items)) return [];
  const seen = new Set();
  const out = [];
  for (const item of items) {
    if (!isItem(item) || seen.has(item.id)) continue;
    seen.add(item.id);
    out.push(item);
  }
  return out.reverse();
}

/** „1 älterer Eintrag wird nicht mehr gehalten.“ / „‹n› ältere Einträge werden nicht mehr gehalten.“; keine → ''. */
export function historyDroppedText(n) {
  const dropped = Number.isFinite(n) && n > 0 ? Math.floor(n) : 0;
  if (dropped === 0) return '';
  return dropped === 1 ? T.history.droppedOne : T.history.droppedMany({ n: dropped });
}
