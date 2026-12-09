// agent-states.js – Zustandsanzeige, Zeit- und Zahlenformate und Wartegrund der Agenten-Kacheln
// Zweck: gemeinsame, reine Anzeigeregeln für Kacheln, Detailansicht, Workflow-Seite und
//        Statusleiste. Kein DOM, keine Uhr: die Zeit kommt als Parameter (Millisekunden).
// Stand: 2026-12-06

import { formatDecimal, formatInteger as formatGrouped, formatTime } from './format.js';
import { agentsTexts as T } from './texts/agents.js';

const VIEWS = Object.freeze({
  running: { symbol: '✻', label: T.state.running, icon: 'running' },
  waiting: { symbol: '◆', label: T.state.waiting, icon: 'waiting' },
  idle: { symbol: '∙', label: T.state.idle, icon: 'idle' },
  done: { symbol: '✓', label: T.state.done, icon: 'done' },
  error: { symbol: '✗', label: T.state.error, icon: 'error' },
  stopped: { symbol: '■', label: T.state.stopped, icon: 'ended' },
  ended: { symbol: '■', label: T.state.ended, icon: 'ended' },
});
const UNKNOWN = Object.freeze({ symbol: '?', label: T.state.unknown, icon: 'unknown' });
const ACTIVE = new Set(['running', 'waiting', 'idle']);
const FINAL = new Set(['done', 'error', 'stopped', 'ended']);

/**
 * Symbol, Text und CSS-Klasse eines Zustands (Klasse `state-<zustand>`, unbekannt `state-unknown`). `icon` ist der Name in ICONS: die Darstellung setzt das Symbol als eigenes Element; `symbol` bleibt für Fenstertitel und Ausgabe.
 */
export function stateView(state) {
  const known = typeof state === 'string' && Object.hasOwn(VIEWS, state);
  const view = known ? VIEWS[state] : UNKNOWN;
  return { symbol: view.symbol, label: view.label, icon: view.icon, className: known ? `state-${state}` : 'state-unknown' };
}

export function isActiveState(state) {
  return ACTIVE.has(state);
}

export function isFinalState(state) {
  return FINAL.has(state);
}

/** Laufzeit wie bei Claude: `m:ss`, ab einer Stunde `h:mm:ss`; ungültig oder negativ → `0:00`. */
export function formatDuration(ms) {
  const total = Number.isFinite(ms) && ms > 0 ? Math.floor(ms / 1000) : 0;
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const ss = String(s).padStart(2, '0'); // format-ok: Rechnung (Dauer, kein Datum)
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${ss}` : `${m}:${ss}`; // format-ok: Rechnung
}

function comma(value) {
  return formatDecimal(value);
}

/** Kurzform für Tokens: 850, 1,5k, 42k, 1,2M; ungültig oder negativ → `0`. */
export function formatTokens(n) {
  if (!Number.isFinite(n) || n <= 0) return '0';
  if (n < 1000) return String(Math.round(n));
  if (n < 9950) return `${comma(Math.round(n / 100) / 10)}k`;
  if (n < 999500) return `${Math.round(n / 1000)}k`;
  if (n < 9950000) return `${comma(Math.round(n / 100000) / 10)}M`;
  return `${Math.round(n / 1000000)}M`;
}

/** Ganze Zahl mit Punkt als Tausendertrenner (ohne Intl); ungültig → `0`. */
export function formatInteger(n) {
  if (!Number.isFinite(n)) return '0';
  return formatGrouped(n);
}

const TIME = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.(\d+))?(Z|[+-]\d{2}:\d{2})?$/;

/**
 * Zeitstempel des Hosts (ISO mit Versatz) → Millisekunden seit 1970 (UTC); eine Zahl bleibt, alles andere → null.
 * Ohne Versatz gilt UTC (Annahme: der Host liefert immer einen Versatz).
 */
export function parseTime(value) {
  if (typeof value === 'number') return Number.isFinite(value) ? value : null;
  if (typeof value !== 'string') return null;
  const m = TIME.exec(value);
  if (!m) return null;
  const [, y, mo, d, h, mi, s, fraction, zone] = m;
  const ms = fraction ? Number(fraction.slice(0, 3).padEnd(3, '0')) : 0;
  let utc = Date.UTC(Number(y), Number(mo) - 1, Number(d), Number(h), Number(mi), Number(s), ms);
  if (zone && zone !== 'Z') {
    const sign = zone[0] === '-' ? -1 : 1;
    utc -= sign * (Number(zone.slice(1, 3)) * 60 + Number(zone.slice(4, 6))) * 60000;
  }
  return Number.isFinite(utc) ? utc : null;
}

/**
 * Uhrzeit eines Zeitstempels des Hosts (oder Millisekunden) in Ortszeit als „HH:MM“; ungültig oder außerhalb des Datumsbereichs → ''.
 */
export function clockText(value) {
  const ms = parseTime(value);
  if (ms === null) return '';
  const date = new Date(ms);
  if (!Number.isFinite(date.getTime())) return '';
  return formatTime(date);
}

/** Dauer von `started` bis `finished` (ohne Ende bis `nowMs`); ungültiger Start → 0, nie negativ. */
export function elapsedMs(started, finished, nowMs) {
  const start = parseTime(started);
  if (start === null) return 0;
  const end = finished == null ? null : parseTime(finished);
  const stop = end ?? nowMs;
  return Number.isFinite(stop) ? Math.max(0, stop - start) : 0;
}

export function kindLabel(kind) {
  switch (kind) {
    case 'subagent': return T.kind.subagent;
    case 'teammate': return T.kind.teammate;
    case 'workflow-agent': return T.kind.workflowAgent;
    default: return T.kind.agent;
  }
}

/**
 * Titel eines Agenten (Kachel, Detailkopf, kopiertes Protokoll): „Name · Beschreibung“. Ohne Beschreibung (auch nur
 * Leerraum) oder mit einer Beschreibung, die nach Trim dem Namen gleicht, nur der Name – Claude Code 2.1.310 gibt
 * Subagenten Namen und Beschreibung oft gleich. Kein Text → ''.
 */
export function agentTitle(name, description) {
  const n = typeof name === 'string' ? name : '';
  const d = typeof description === 'string' ? description : '';
  if (d.trim() === '' || d.trim() === n.trim()) return n;
  return `${n} · ${d}`;
}

/** Wartegrund einer Kachel: „Freigabe: Bash „dotnet test““ bzw. „Frage: …“; ohne Angabe leer. */
export function attentionText(attention) {
  if (!attention || typeof attention !== 'object') return '';
  const summary = typeof attention.summary === 'string' ? attention.summary : '';
  if (attention.kind === 'question') return summary ? T.attention.questionWith({ summary }) : T.attention.question;
  if (attention.kind === 'permission') {
    const tool = typeof attention.tool === 'string' ? attention.tool : '';
    const head = tool ? T.attention.permissionTool({ tool }) : T.attention.permission;
    return summary ? T.attention.withSummary({ head, summary }) : head;
  }
  return '';
}

/** „1 Tool“ / „n Tools“; ungültig → „0 Tools“. */
export function toolsText(n) {
  const count = Number.isFinite(n) ? n : 0;
  return count === 1 ? T.tools.one : T.tools.many({ count });
}

/**
 * Kennzahlenzeile eines Agenten (Kachel und Detailkopf) samt Hinweis mit den ungekürzten Zahlen.
 * Mit `durationMs` steht die Laufzeit hinter dem Modell (Detailkopf), ohne fehlt sie (Kachel, hat eine eigene Statuszeile).
 * Mit `callerName` (nicht leerer Text) steht vorn „Subagent von ‹Name›“ statt der Art. Dateien und Nachrichten stehen nur im Hinweis („· n Nachrichten“), nicht im Text.
 * @returns {{ text: string, title: string }}
 */
export function metricsLine(agent, durationMs, { callerName = null } = {}) {
  const a = agent || {};
  const tools = toolsText(a.tools);
  const lead = typeof callerName === 'string' && callerName !== '' ? T.kind.subagentOf({ name: callerName }) : kindLabel(a.kind);
  const parts = [lead, a.model || '–'];
  if (durationMs !== undefined) parts.push(formatDuration(durationMs));
  parts.push(T.metrics.context({ tokens: formatTokens(a.contextTokens) }), `↓ ${formatTokens(a.outputTokens)}`, tools);
  // Workfiles: der Hinweis nennt geänderte und gelesene Dateien. Die Marken „n Dateien“ und
  // „n Nachrichten“ setzt die Darstellung, nicht dieser Text.
  const changed = countOf(a.changedFiles);
  const read = countOf(a.readFiles);
  // Nachrichten: dieselbe Zahl wie „Nachrichten (n)“ am Reiter der Detailansicht.
  const messages = countOf(a.messageCount);
  let title = T.metrics.title({ context: formatInteger(a.contextTokens), output: formatInteger(a.outputTokens), tools });
  const files = filesText(changed, read);
  if (files) title += ` · ${files}`;
  if (messages > 0) title += ` · ${T.metrics.messages({ count: formatInteger(messages), n: messages })}`;
  return { text: parts.join(' · '), title };
}

const countOf = n => (Number.isFinite(n) && n > 0 ? Math.floor(n) : 0);

/** Zahlen der Marken an der Kennzeile: geänderte Dateien und Nachrichten; fehlend oder ungültig 0. */
export function metricCounts(agent) {
  const a = agent || {};
  return { files: countOf(a.changedFiles), messages: countOf(a.messageCount) };
}

/** Text einer Marke: „3 Dateien“, „1 Datei“, „2 Nachrichten“, „1 Nachricht“ (kind `files` oder `messages`). */
export function metricCountText(kind, n) {
  const count = countOf(n);
  const make = kind === 'files' ? T.metrics.files : T.metrics.messages;
  return make({ count: formatInteger(count), n: count });
}

/** „2 Dateien geändert, 5 gelesen“, „1 Datei geändert“, „3 Dateien gelesen“; ohne beides ''. */
function filesText(changed, read) {
  if (changed > 0) {
    const head = T.metrics.filesChanged({ count: formatInteger(changed), n: changed });
    return read > 0 ? T.metrics.changedAndRead({ changed: head, read: formatInteger(read) }) : head;
  }
  return read > 0 ? T.metrics.filesRead({ count: formatInteger(read), n: read }) : '';
}

/**
 * Branch eines Agenten im eigenen Worktree: der Name ohne Zeichen, ohne Branch ''. Das Branch-Symbol setzt die Darstellung
 * davor.
 */
export function worktreeLine(agent) {
  return agent && typeof agent.worktreeBranch === 'string' ? agent.worktreeBranch.trim() : '';
}

/**
 * Laufzeit eines Workflow-Laufs in Millisekunden (Kopf des Laufrahmens im Agentenfenster und Kachel): ein laufender Lauf zählt bis
 * `nowMs` weiter (`durationMs` des Hosts ist dann nur der Stand des Snapshots), ein beendeter zeigt die Endzahl des
 * Hosts, sonst Start bis Ende.
 */
export function runDurationMs(run, nowMs) {
  if (!run || typeof run !== 'object') return 0;
  if (run.state === 'running') return elapsedMs(run.started, null, nowMs);
  return run.durationMs ?? elapsedMs(run.started, run.finished, nowMs);
}

/** Erste nicht leere Zeile eines Textes (getrimmt); kein Text → leer. */
function firstLine(text) {
  if (typeof text !== 'string') return '';
  for (const line of text.split(/\r?\n/)) {
    const trimmed = line.trim();
    if (trimmed) return trimmed;
  }
  return '';
}

/**
 * Arbeitszeile eines Agenten (Kachel und Zeile der Liste im Agentenfenster): finale Agenten → erste Zeile ihres Ergebnisses
 * (`lastText`); sonst der letzte Eintrag von `recent`, Rückfall erste Zeile von `lastTool` → `lastText` → `task`.
 */
export function activityLine(agent) {
  if (!agent || typeof agent !== 'object') return '';
  if (isFinalState(agent.state)) return firstLine(agent.lastText);
  const recent = (Array.isArray(agent.recent) ? agent.recent : []).filter(line => typeof line === 'string' && line);
  if (recent.length > 0) return recent[recent.length - 1];
  return firstLine(agent.lastTool) || firstLine(agent.lastText) || firstLine(agent.task);
}

/**
 * Titel eines Gates (Kachel und Agentenfenster): Agenten ohne Gate (Index −1) → „Ohne Gate“; sonst der Titel aus
 * dem Lauf, ohne Titel „Gate <Index + 1>“. Fehlt der Index, zählt `position` (Stelle in `run.gates`, Standard 0).
 */
export function gateTitle(gate, position = 0) {
  const index = Number.isFinite(gate?.index) ? gate.index : position;
  if (index < 0) return T.gate.none;
  return typeof gate?.title === 'string' && gate.title ? gate.title : T.gate.numbered({ number: index + 1 });
}

const COUNT_ORDER = Object.freeze(['waiting', 'running', 'idle', 'done', 'error', 'stopped', 'ended']);

/**
 * Zähler je Zustand (nur > 0): wartet, läuft, untätig, fertig, Fehler, gestoppt, beendet; unbekannte Zustände danach in
 * der Reihenfolge ihres ersten Auftretens.
 * @returns {{ state: string, count: number }[]}
 */
export function stateCounts(agents) {
  const counts = new Map();
  for (const agent of Array.isArray(agents) ? agents : []) counts.set(agent.state, (counts.get(agent.state) ?? 0) + 1);
  const known = COUNT_ORDER.filter(state => counts.has(state));
  const unknown = [...counts.keys()].filter(state => !COUNT_ORDER.includes(state));
  return [...known, ...unknown].map(state => ({ state, count: counts.get(state) }));
}

export function summaryCountsText(agents) {
  const current = (Array.isArray(agents) ? agents : []).filter(agent => agent && agent.currentSession !== false);
  return stateCounts(current).map(({ state, count }) => countText(state, count)).join(' · ');
}

/**
 * Zustandswort mit Zeit: laufend mit bekanntem Start „läuft seit 14:02“ (Uhrzeit über clockText, Feld `started`),
 * wartend mit bekanntem Beginn des Wartens „wartet seit 14:35“,
 * Endzustände mit bekanntem Ende „fertig um 14:05“ (Feld `finished`), sonst und bei „untätig“ nur das Wort.
 * `capital` schreibt das erste Zeichen groß („Läuft seit 14:02“).
 */
export function stateSinceText(agent, { capital = false } = {}) {
  const a = agent && typeof agent === 'object' ? agent : {};
  const label = stateView(a.state).label;
  let text = label;
  if (isFinalState(a.state)) {
    const end = clockText(a.finished);
    if (end !== '') text = T.stateAt({ label, time: end });
  } else if (a.state === 'running') {
    const start = clockText(a.started);
    if (start !== '') text = T.stateSince({ label, time: start });
  } else if (a.state === 'waiting') {
    const since = clockText(a.attention?.since); // Beginn des Wartens, nicht der Start des Agenten
    if (since !== '') text = T.stateSince({ label, time: since });
  }
  return capital ? text.charAt(0).toUpperCase() + text.slice(1) : text;
}

/** Zähler mit Wortform je Zustand: „1 läuft“ / „2 laufen“, „1 wartet“ / „3 warten“, „2 fertig“, „1 Fehler“ …; unbekannt → „n unbekannt“. */
export function countText(state, n) {
  return `${n} ${countWord(state, n)}`;
}

/** Das Wort von countText ohne Zahl („wartet“/„warten“, „läuft“/„laufen“, sonst das Wort des Zustands; „Fehler“ in Ein- und Mehrzahl). */
export function countWord(state, n) {
  const words = typeof state === 'string' && Object.hasOwn(T.countWord, state) ? T.countWord[state] : T.countWord.unknown;
  return n === 1 ? words.one : words.other;
}

const DEFAULT_COLLAPSE_SECONDS = 30;

/**
 * Einklappfrist fertiger Kacheln (Seitenleiste, Agentenfenster): config.agents.collapseDoneSeconds in Millisekunden;
 * fehlt oder ungültig (keine Zahl, negativ) → 30 s, 0 = nie einklappen.
 */
export function collapseDoneMs(agentsConfig) {
  const seconds = agentsConfig?.collapseDoneSeconds;
  return (Number.isFinite(seconds) && seconds >= 0 ? seconds : DEFAULT_COLLAPSE_SECONDS) * 1000;
}
