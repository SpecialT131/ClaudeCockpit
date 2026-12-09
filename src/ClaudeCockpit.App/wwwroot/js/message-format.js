// message-format.js – Nachrichtenzeilen, Filter, Abschnitte der Zeitleiste und Runden als reine Regeln
// Zweck: bereitet die Einträge der Nachricht messages (MessageItemDto) für den Reiter „Nachrichten“ der Seitenleiste
//        und der Detailansicht auf: eine Zeile je Eintrag mit Zeit, Zeichen der Art,
//        „Absender → Empfänger“ mit Farben, einzeiliger Zusammenfassung, Zustellstand und Runde; der aufgeklappte Text,
//        der Filter, die Abschnitte „Frühere Sitzung“/„Diese Sitzung“, der Rundenkopf und der Agent eines Eintrags. Die DOM-Schicht zeichnet nur noch.
// Stand: 2026-12-06

import { isFinalState, parseTime, stateView } from './agent-states.js';
import { formatChangeTime } from './preview-text.js';
import { teammateColorVar } from './team-format.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

/** Höchstlänge der einzeiligen Zusammenfassung (Global Constraints, Grenzen). */
export const SUMMARY_MAX = 200;
/** Höchstlänge des aufgeklappten Texts je Eintrag in Code-Einheiten (wie MessageLog im Host). */
export const MESSAGE_TEXT_MAX = 16384;
/** Zeilen der Liste auf einmal; „Ältere Einträge zeigen“ lädt je so viele nach. */
export const PAGE_SIZE = 200;

export const EMPTY_TIMELINE = T.messages.emptyTimeline;
export const EMPTY_AGENT = T.messages.emptyAgent;
export const EMPTY_FILTER = T.messages.emptyFilter;
export const RUNNING_FOOTER = T.messages.runningFooter;
/** Hinweis unter einem gekürzten Text: nennt die Grenze je Eintrag und die Gesamtgrenze des Hosts. */
export const TRUNCATED_TEXT = T.messages.truncated;
/** Knopf der aufgeklappten Workflow-Zeile statt „Zum Agenten“. */
export const OPEN_WORKFLOW_TEXT = T.messages.openWorkflow;

// Namen aus ICONS (icons.js), gezeichnet von message-list.js mit setIcon.
const KIND_ICONS = Object.freeze({ briefing: 'send', 'follow-up': 'forward', result: 'reply', team: 'mail', workflow: 'workflow' });
const PREFIXES = Object.freeze({ briefing: T.messages.prefixBriefing, 'follow-up': T.messages.prefixFollowUp, result: T.messages.prefixResult });
const DELIVERY = Object.freeze({
  sent: Object.freeze({ icon: 'sent', text: T.messages.delivery.sent }),
  delivered: Object.freeze({ icon: 'check', text: T.messages.delivery.delivered }),
  pending: Object.freeze({ icon: 'pending', text: T.messages.delivery.pending }),
});
/** Für Tests und message-list.js: die Symbol-Namen der Tabellen (Schlüssel von ICONS) und die Wörter des Zustellstands. */
export { KIND_ICONS as MESSAGE_ICONS, DELIVERY as MESSAGE_DELIVERY };
const ROUND_STATES = Object.freeze({ running: T.messages.roundState.running, done: T.messages.roundState.done });
const CONTROLS = Object.freeze({ ...T.messages.controls });
const UNKNOWN_CONTROL = T.messages.unknownControl;
const RESULT_PREFIX = T.messages.resultPrefix;
const WORKFLOW_KEY = 'wf:';
/** Parteien, die nie ein Agent sind: Hauptsitzung und Nutzer (dazu jede Kennung „wf:…“). */
const NOT_AGENTS = new Set(['main', 'user']);

function textOf(value) {
  return typeof value === 'string' ? value : value == null ? '' : String(value);
}

function isHighSurrogate(text, index) {
  const code = text.charCodeAt(index);
  return code >= 0xd800 && code <= 0xdbff;
}

/** Kürzt auf höchstens max Code-Einheiten; mit mark wird die letzte Stelle „…“. Ersatzpaare bleiben ganz. */
function clip(text, max, mark) {
  if (text.length <= max) return text;
  let cut = mark ? max - 1 : max;
  if (cut > 0 && isHighSurrogate(text, cut - 1)) cut--;
  return mark ? text.slice(0, cut) + '…' : text.slice(0, cut);
}

function singleLine(text) {
  return textOf(text).replace(/\s+/g, ' ').trim();
}

/** Erste nicht leere Zeile des Textes (Zeilen an \n, \r am Ende fällt mit dem Leerraum weg). */
function firstLine(text) {
  const value = textOf(text);
  let start = 0;
  while (start <= value.length) {
    const end = value.indexOf('\n', start);
    const line = singleLine(value.slice(start, end === -1 ? value.length : end));
    if (line !== '') return line;
    if (end === -1) break;
    start = end + 1;
  }
  return '';
}

/** Einzeilige Zusammenfassung des Eintrags ohne Präfix (summary, sonst Anfang des Textes), begrenzt. */
function contentOf(item) {
  const summary = singleLine(item.summary);
  return clip(summary !== '' ? summary : firstLine(item.text), SUMMARY_MAX, true);
}

function keyOf(party) {
  return party && typeof party === 'object' ? textOf(party.key) : '';
}

function isWorkflowParty(party) {
  return keyOf(party).startsWith(WORKFLOW_KEY);
}

function partyName(party) {
  if (!party || typeof party !== 'object') return '';
  const name = textOf(party.name).trim();
  const key = keyOf(party);
  if (key.startsWith(WORKFLOW_KEY)) return T.messages.workflowParty({ name: name !== '' ? name : key.slice(WORKFLOW_KEY.length) });
  return name !== '' ? name : key;
}

function partyColor(party) {
  if (!party || typeof party !== 'object' || isWorkflowParty(party)) return null;
  return typeof party.color === 'string' && party.color.trim() !== '' ? teammateColorVar(party.color) : null;
}

function controlTextOf(item) {
  return Object.hasOwn(CONTROLS, item.control) ? CONTROLS[item.control] : UNKNOWN_CONTROL;
}

function iconOf(item) {
  if (item.kind === 'control') return NOT_AGENTS.has(keyOf(item.from)) ? KIND_ICONS['follow-up'] : KIND_ICONS.team;
  return Object.hasOwn(KIND_ICONS, item.kind) ? KIND_ICONS[item.kind] : KIND_ICONS.team;
}

function count(value) {
  return Number.isInteger(value) && value > 0 ? value : 0;
}

/** Zähler eines Laufs: „5 Agenten in 2 Gates · läuft 3/5“; „Ohne Gate“ (index −1) zählt nicht. */
function runSummary(run) {
  const agents = count(run.agentCount);
  const gates = Array.isArray(run.gates) ? run.gates.filter(gate => gate && Number.isInteger(gate.index) && gate.index >= 0).length : 0;
  const head = T.messages.agentsCount({ n: agents }) + (gates > 0 ? T.messages.inGates({ gates: T.messages.gatesCount({ n: gates }) }) : '');
  return `${head} · ${stateView(run.state).label} ${count(run.doneCount)}/${agents}`;
}

function runOf(item, run) {
  return item.kind === 'workflow' && run && typeof run === 'object' ? run : null;
}

/**
 * Eine Zeile der Zeitleiste bzw. einer Runde.
 * @param {object} item MessageItemDto
 * @param {number} nowMs jetzt (für „heute“ in der Zeit)
 * @param {object | null} run WorkflowSummary des Laufs bei Workflow-Zeilen (Zähler und Zustand), sonst ignoriert
 * @param {string | null} recipientKind Art des Empfängers aus dem Schnappschuss; 'teammate' → keine Runde
 * @returns {{ time: string, icon: string, from: string, to: string, fromColor: string | null, toColor: string | null,
 *   summary: string, deliveryText: string, deliveryState: string, roundText: string, controlText: string }}
 */
export function messageRow(item, nowMs, run = null, recipientKind = null) {
  const kind = item.kind;
  const controlText = kind === 'control' ? controlTextOf(item) : '';
  const lauf = runOf(item, run);
  let summary;
  if (kind === 'control') summary = controlText;
  else if (lauf) summary = runSummary(lauf);
  else {
    const content = contentOf(item);
    summary = content === '' ? '' : (Object.hasOwn(PREFIXES, kind) ? PREFIXES[kind] : '') + content;
  }

  const followUp = kind === 'follow-up';
  const delivered = followUp && Object.hasOwn(DELIVERY, item.delivery);
  const roundShown = followUp && recipientKind !== 'teammate' && Number.isInteger(item.round)
    && Object.hasOwn(ROUND_STATES, item.roundState);

  return {
    time: formatChangeTime(item.at, nowMs),
    icon: iconOf(item),
    from: partyName(item.from),
    to: partyName(item.to),
    fromColor: partyColor(item.from),
    toColor: partyColor(item.to),
    summary,
    deliveryText: delivered ? DELIVERY[item.delivery].text : '',
    deliveryState: delivered ? item.delivery : '',
    roundText: roundShown ? T.messages.roundStatus({ number: item.round, state: ROUND_STATES[item.roundState] }) : '',
    controlText,
  };
}

/**
 * Aufgeklappter Text eines Eintrags: höchstens MESSAGE_TEXT_MAX Code-Einheiten, Hinweis, wenn gekürzt.
 * Steuernachricht → ihr kurzer Text (nie JSON); Lauf → leer bis zum Ende, danach „Ergebnis: …“.
 * @returns {{ text: string, note: string }}
 */
export function messageText(item) {
  if (item.kind === 'control') return { text: controlTextOf(item), note: '' };
  const raw = textOf(item.text);
  if (raw === '') return { text: '', note: '' };
  const text = clip(raw, MESSAGE_TEXT_MAX, false);
  const note = item.truncated === true || text.length < raw.length ? TRUNCATED_TEXT : '';
  return { text: item.kind === 'workflow' ? RESULT_PREFIX + text : text, note };
}

/**
 * Kleingeschriebener Suchtext eines Eintrags für den Filter (Namen, Zusammenfassung, Text bzw. Steuertext, Lauf).
 * Die Liste kann ihn je Eintrag zwischenspeichern; matchesMessageFilter rechnet ihn sonst je Aufruf neu.
 */
export function messageSearchText(item, run = null) {
  const parts = [partyName(item.from), partyName(item.to)];
  if (item.kind === 'control') parts.push(controlTextOf(item));
  else parts.push(textOf(item.summary), textOf(item.text));
  const lauf = runOf(item, run);
  if (lauf) parts.push(textOf(lauf.name));
  return parts.join('\n').toLowerCase();
}

/** Filter des Reiters „Nachrichten“: leer trifft alles; sonst Teiltext ohne Groß- und Kleinschreibung. */
export function matchesMessageFilter(item, filter, run = null) {
  const needle = textOf(filter).trim().toLowerCase();
  return needle === '' || messageSearchText(item, run).includes(needle);
}

/**
 * Abschnitte der Zeitleiste: „Frühere Sitzung“ (currentSession === false) vor „Diese Sitzung“; die Überschrift
 * „Diese Sitzung“ nur, wenn es frühere gibt. Reihenfolge des Hosts je Abschnitt.
 * @returns {{ key: 'earlier' | 'current', heading: string, items: object[] }[]}
 */
export function timelineSections(items) {
  const earlier = [];
  const current = [];
  for (const item of Array.isArray(items) ? items : []) {
    if (item && item.currentSession === false) earlier.push(item);
    else current.push(item);
  }
  const sections = [];
  if (earlier.length > 0) sections.push({ key: 'earlier', heading: T.messages.sectionEarlier, items: earlier });
  if (current.length > 0) sections.push({ key: 'current', heading: earlier.length > 0 ? T.messages.sectionCurrent : '', items: current });
  return sections;
}

/** Kopf einer Runde: „Runde 2 · 10:15–10:18“, ohne Ende „Runde 2 · seit 10:15“, ohne Start „Runde 2“. */
export function roundHeading(round, nowMs) {
  const label = Number.isInteger(round?.number) ? T.messages.roundHeading({ number: round.number }) : T.messages.roundHeadingPlain;
  const started = formatChangeTime(round?.started, nowMs);
  if (started === '') return label;
  const ended = parseTime(round.ended) === null ? '' : formatChangeTime(round.ended, nowMs);
  return ended === '' ? T.messages.roundSince({ label, started }) : `${label} · ${started}–${ended}`;
}

/**
 * Läuft diese Runde gerade? Nur ohne (lesbares) Ende, mit dem Stand des Agenten, als dessen aktuelle
 * Runde (number === current.round) und bei einem nicht finalen Agenten. Eine Runde mit höherer Nummer hat noch nicht
 * begonnen (der Host liefert auch für sie ended = null), die Runde eines fertigen Agenten läuft nicht mehr.
 */
function roundRunning(round, current) {
  if (parseTime(round.ended) !== null) return false;
  if (!current || typeof current !== 'object') return false;
  return Number.isInteger(round.number) && round.number === current.round && !isFinalState(current.state);
}

/**
 * Runden eines Agenten als Abschnitte der Nachrichtenliste: je Runde der
 * Schlüssel „r‹n›“, der Kopf aus roundHeading, die Einträge des Hosts und der Fuß „Abschluss: läuft …“ nur an der laufenden Runde (roundRunning). Kein Sortieren.
 * @param {object[] | null | undefined} rounds RoundDto[] aus detail.rounds
 * @param {number} nowMs jetzt (für „heute“ in den Zeiten)
 * @param {{ round?: number, state?: string } | null} current detail.summary; ohne → nie ein Fuß
 * @returns {{ key: string, heading: string, items: object[], footer: string }[]}
 */
export function roundSections(rounds, nowMs, current = null) {
  const sections = [];
  const list = Array.isArray(rounds) ? rounds : [];
  for (let i = 0; i < list.length; i++) {
    const round = list[i];
    if (!round || typeof round !== 'object') continue;
    sections.push({
      key: Number.isInteger(round.number) ? `r${round.number}` : `r-${i + 1}`,
      heading: roundHeading(round, nowMs),
      items: Array.isArray(round.items) ? round.items : [],
      footer: roundRunning(round, current) ? RUNNING_FOOTER : '',
    });
  }
  return sections;
}

/**
 * Kennung des Auftrags (▶) der ersten Runde – der Runde mit der kleinsten Nummer – oder null. Ohne ganzzahlige Nummern gilt die erste Runde; hat sie keinen Auftrag, gibt es keinen.
 */
export function firstBriefingId(rounds) {
  let first = null;
  for (const round of Array.isArray(rounds) ? rounds : []) {
    if (!round || typeof round !== 'object') continue;
    if (first === null) first = round;
    else if (Number.isInteger(round.number) && (!Number.isInteger(first.number) || round.number < first.number)) first = round;
  }
  if (first === null || !Array.isArray(first.items)) return null;
  for (const item of first.items) {
    if (item && item.kind === 'briefing' && typeof item.id === 'string' && item.id !== '') return item.id;
  }
  return null;
}

function agentKey(party) {
  const key = keyOf(party);
  return key === '' || NOT_AGENTS.has(key) || key.startsWith(WORKFLOW_KEY) ? null : key;
}

/**
 * Agent eines Eintrags für „Zum Agenten“: Empfänger bei ▶/↪, Absender bei ◀/✉, bei Steuernachrichten die
 * Partei, die ein Agent ist; Lauf → null. Hauptsitzung, Nutzer und „wf:…“ sind nie ein Agent. Ob die Kennung im
 * Schnappschuss steht, prüft der Aufrufer.
 */
export function agentOf(item) {
  if (!item || typeof item !== 'object' || item.kind === 'workflow') return null;
  if (item.kind === 'briefing' || item.kind === 'follow-up') return agentKey(item.to);
  if (item.kind === 'control') return agentKey(item.from) ?? agentKey(item.to);
  return agentKey(item.from);
}

/** Hinweis auf weggefallene älteste Einträge; 0 → leer. */
export function droppedText(n) {
  const dropped = count(n);
  if (dropped === 0) return '';
  return dropped === 1
    ? T.messages.droppedOne
    : T.messages.droppedMany({ n: dropped });
}

/** Knopf „Ältere Einträge zeigen (‹n›)“ über der Liste; 0 → leer. */
export function olderText(n) {
  const older = count(n);
  return older === 0 ? '' : T.messages.older({ n: older });
}
