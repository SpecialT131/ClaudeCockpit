// agent-window-view.js – linke Spalte des Agentenfensters: Rahmen, Familien, Kacheln bzw. Zeilen und Gates
// Zweck: zeichnet die Rahmen aus buildFrames (agent-window-groups.js) ins DOM von #aw-left: „Hauptsitzung hat
//        gestartet“, Team-Rahmen (team-frame.js), Workflow-Läufe mit Kopf und Gates, „Frühere Sitzung“ mit inneren Rahmen; je Familie eine
//        Rasterzelle mit der vollen Kachel der Wurzel und den kompakten, eingerückten Kacheln der Nachkommen
//        (agent-tile-view.js), die Zeile „n fertig“ und die Laufzeile eines fertigen Laufs. In der Ansicht „Liste“
//        steht statt jeder Kachel eine Zeile (createRowView unten). Was gilt (Folge, auf/zu,
//        Einklappen, Zähler), entscheiden die Regeln; die Seite (agents-page.js) hält Auswahl und Wahl des Nutzers.
// Stand: 2026-12-06

import { el, setText, setAttr, setData, setClass, setHidden, dropAttr, placeInOrder, scrollWithin } from './dom.js';
import { createTileView, tileMark, drawCounts, createMoreLine, drawMoreLine } from './agent-tile-view.js';
import { createTeamFrame } from './team-frame.js';
import {
  stateView, countText, countWord, isActiveState, agentTitle, kindLabel, metricsLine, activityLine, attentionText,
  formatDuration, elapsedMs, formatTokens, formatInteger, toolsText, clockText, metricCounts, metricCountText,
} from './agent-states.js';
import {
  BACKGROUND_HINT, backgroundStateView, backgroundTitle, agentsText, sessionsCountText, backgroundWaitingText,
} from './background-format.js';
import { teammateColorVar } from './team-format.js';
import { TILE_MAX_RECENT, foldNames } from './agent-groups.js';
import { teamHeadText, progressText, taskListView } from './team-format.js';
import { runHeader } from './workflow-gates.js';
import { icon, setIcon } from './icons.js';
import { tileColumns, familyRows } from './agent-window-groups.js';
import { agentsTexts } from './texts/agents.js';
import { agentWindowTexts } from './texts/agent-window.js';

const MAIN_TITLE = agentWindowTexts.view.mainTitle;
const EARLIER_TITLE = agentsTexts.groups.earlier;
const EARLIER_PREFIX = 'earlier/';
const BACKGROUND_TITLE = agentWindowTexts.view.backgroundTitle;
const BACKGROUND_LIST_LABEL = agentWindowTexts.view.backgroundList;
const FRAME_BODY_PREFIX = 'aw-frame-';
const GATE_BODY_PREFIX = 'aw-gate-';
const DEFAULT_TILE_MIN = Object.freeze({ width: 340, height: 200 });
/** Waagrechter Abstand zwischen left.clientWidth und der Breite eines Rasters: Innenabstand von .aw-left links (8 px) und
 *  Rand plus Innenabstand eines Panels (2 × (1 + 10) px) = 30 – muss zu agent-window.css passen. */
const GRID_INSET = 30;
/** Lücke zwischen den Spalten und den Reihen eines Rasters (--space-1). */
const GRID_GAP = 8;
/** Abstand der Kacheln in einer Familie (--tile-gap, tokens.css) – muss zu agent-window.css passen. */
const FAMILY_GAP = 4;
const KINDS = Object.freeze({ a: 'agent', f: 'frame', d: 'done', u: 'idle', r: 'run', g: 'gate' });
/** Spalten der Liste mit nur einer Rasterspalte (die Zeile legt ihre Spalten selbst an, agent-window.css). */
const LIST_COLUMNS = 'minmax(0, 1fr)';
const ARRIVED_PREFIX = '↪ '; // Zeichen: Claude-Daten (Präfix des Trackers)
const NEAREST = Object.freeze({ block: 'nearest', inline: 'nearest' });

function hasText(value) {
  return typeof value === 'string' && value !== '';
}

function dropData(node, name) {
  if (node.dataset[name] !== undefined) delete node.dataset[name];
}

function toMap(byId) {
  if (byId instanceof Map) return byId;
  return new Map(byId && typeof byId === 'object' ? Object.entries(byId) : []);
}

function normalizeMin(min) {
  const width = Number.isFinite(min?.width) && min.width > 0 ? min.width : DEFAULT_TILE_MIN.width;
  const height = Number.isFinite(min?.height) && min.height > 0 ? min.height : DEFAULT_TILE_MIN.height;
  return { width, height };
}

function topOf(node) {
  if (!node || typeof node.getBoundingClientRect !== 'function') return null;
  const top = node.getBoundingClientRect().top;
  return Number.isFinite(top) ? top : null;
}

/** Laufendes Gate im Kopf des Laufs: „Gate 2 · Prüfen“, ohne eigenen Titel „Gate 2“, ohne Nummer nur der Titel. */
function gateLabel(view) {
  if (!view.number) return view.title;
  const plain = agentsTexts.gate.numbered({ number: view.number });
  return view.title === plain ? plain : `${plain} · ${view.title}`;
}

// drawCounts wohnt seit der Fixrunde Stufe C in agent-tile-view.js (auch die Seitenleiste zeichnet damit); hier nur
// weitergereicht, damit die Seite (agents-page.js) ihren Import behält.
export { drawCounts };

/** Zustände der Zähler-Chips im Kopf, in dieser Folge; „fertig“, „gestoppt“, „beendet“ zeigen nur die Rahmenköpfe. */
const HEAD_STATES = Object.freeze(['waiting', 'running', 'idle', 'error']);
const headKeys = new WeakMap();

/**
 * Zähler-Chips im Kopf des Agentenfensters: je Zustand aus HEAD_STATES mit Zahl > 0 ein Chip aus
 * Symbol (aria-hidden, dreht nie), Zahl und Wort; title = countText, damit das Wort auch bei verstecktem Wort bleibt. Schreibt nur,
 * wenn sich Zustände oder Zahlen ändern (der Knoten ist eine Live-Region, role=status).
 * @param {HTMLElement} node
 * @param {{ state: string, count: number }[]} counts aus stateCounts
 */
export function drawHeadChips(node, counts) {
  const list = Array.isArray(counts) ? counts : [];
  const shown = HEAD_STATES.map(state => ({ state, count: countOf(list.find(c => c.state === state)?.count) })).filter(c => c.count > 0);
  const key = shown.map(c => `${c.state}:${c.count}`).join(',');
  if (headKeys.get(node) === key) return;
  headKeys.set(node, key);
  // Zwischen den Chips ein Leerzeichen: ein Bildschirmleser und textContent trennen sonst „1 wartet12 laufen“ (im Flex-Container fällt es weg).
  const chips = shown.map(({ state, count }) => {
    const look = stateView(state);
    return el('span', { className: `wb-chip wb-chip--state aw-chip ${look.className}`, dataset: { state }, attrs: { title: countText(state, count) } },
      icon(look.icon, { size: 'small' }), el('span', { className: 'aw-chip__count', text: formatInteger(count) }), ' ',
      el('span', { className: 'aw-chip__word', text: countWord(state, count) }));
  });
  node.replaceChildren(...chips.flatMap((chip, at) => (at === 0 ? [chip] : [' ', chip])).map(n => (typeof n === 'string' ? document.createTextNode(n) : n)));
}

function countOf(value) {
  return Number.isFinite(value) && value > 0 ? value : 0;
}

/** Letzte Aktion einer Zeile: wartend Symbol waiting und ‹Wartegrund›, sonst die Arbeitszeile (▸, nach einer Nachricht ↪). */
function activityCell(agent) {
  const reason = agent.state === 'waiting' ? attentionText(agent.attention) : '';
  if (reason) return el('span', { className: 'aw-row__activity aw-row__attention' }, tileMark('waiting'), reason);
  const line = activityLine(agent);
  if (!line) return el('span', { className: 'aw-row__activity' });
  const arrived = line.startsWith(ARRIVED_PREFIX);
  return el('span', { className: 'aw-row__activity' }, tileMark(arrived ? 'forward' : 'chevronRight'), arrived ? line.slice(ARRIVED_PREFIX.length) : line);
}

/**
 * Marken der Listenzeile: je Art mit Zahl > 0 span.aw-row__mark[data-kind] mit dem kleinen Symbol (changed bzw. mail),
 * der Zahl und dem Wort sichtbar versteckt; title der Zelle = „3 Dateien · 2 Nachrichten“ (metricCountText).
 */
function marksCell(agent) {
  const counts = metricCounts(agent);
  const kinds = [['files', 'changed', counts.files, agentWindowTexts.view.fileMany, agentWindowTexts.view.fileOne],
    ['messages', 'mail', counts.messages, agentWindowTexts.view.messageMany, agentWindowTexts.view.messageOne]];
  const marks = [];
  const titles = [];
  for (const [kind, name, n, many, one] of kinds) {
    if (n <= 0) continue;
    titles.push(metricCountText(kind, n));
    marks.push(el('span', { className: 'aw-row__mark', dataset: { kind } },
      el('span', { className: 'aw-row__mark-icon', attrs: { 'aria-hidden': 'true' } }, icon(name, { size: 'small' })),
      ` ${formatInteger(n)}`,
      el('span', { className: 'visually-hidden', text: ` ${n === 1 ? one : many}` })));
  }
  const cell = el('span', { className: 'aw-row__marks' });
  if (marks.length > 0) {
    marks.forEach((mark, at) => {
      if (at > 0) cell.append(' ');
      cell.append(mark);
    });
    setAttr(cell, 'title', titles.join(' · '));
  }
  return cell;
}

/**
 * Zeile eines Agenten in der Ansicht „Liste“ (5.4) mit derselben Schnittstelle wie createTileView: element = div.aw-row,
 * main = button.aw-row__main; fill(tile, nowMs, recentCount, { selected, callerName, startedBy }) baut die Spalten nur
 * bei geänderter Signatur neu (Rückgabe true), tickDuration(nowMs) schreibt nur die Laufzeit aktiver Agenten.
 */
function createRowView() {
  // Zustandszelle: entsteht einmal und bleibt über alle neuen Stände im Knopf stehen – ein Neuaufbau (auch ein
  // Herausnehmen und Wiedereinsetzen) ließe die Drehung des Symbols neu beginnen.
  const stateSymbol = el('span', { className: 'state-symbol', attrs: { 'aria-hidden': 'true' } });
  const stateLabel = el('span', { className: 'aw-row__label' });
  const stateCell = el('span', { className: 'aw-row__state' }, stateSymbol, stateLabel);
  const main = el('button', { className: 'aw-row__main', attrs: { type: 'button' } }, stateCell);
  const element = el('div', { className: 'aw-row' }, main);
  let signature = null;
  let current = null; // Agent des letzten fill (Takt)
  let duration = null; // Knoten der Laufzeit
  let stripe = null;

  function fillStripe(agent) {
    const mate = agent.kind === 'teammate';
    setClass(element, mate ? 'aw-row aw-row--teammate' : 'aw-row');
    const value = mate ? `var(${teammateColorVar(agent.color)})` : null;
    if (value === stripe) return;
    stripe = value;
    if (value === null) element.style.removeProperty('--row-stripe');
    else element.style.setProperty('--row-stripe', value);
  }

  function fill(tile, nowMs, recentCount, { selected = false, callerName = null, startedBy = null } = {}) {
    const agent = tile.agent;
    const caller = hasText(callerName) ? callerName : null;
    const origin = hasText(startedBy) ? startedBy : null;
    current = agent;
    const next = JSON.stringify([agent.id, agent.version, agent.state, selected === true, caller, origin, agent.color ?? null]);
    if (next === signature) return false;
    signature = next;

    const look = stateView(agent.state);
    setData(element, 'state', String(agent.state));
    setData(element, 'kind', String(agent.kind || 'agent'));
    fillStripe(agent);
    if (selected === true) {
      setData(element, 'selected', 'true');
      setAttr(main, 'aria-current', 'true');
    } else {
      dropData(element, 'selected');
      dropAttr(main, 'aria-current');
    }
    const metrics = metricsLine(agent, undefined, { callerName: caller });
    setAttr(main, 'title', metrics.title);
    setClass(stateCell, `aw-row__state ${look.className}`);
    setClass(stateSymbol, `state-symbol ${look.className}`);
    setIcon(stateSymbol, look.icon, { spin: agent.state === 'running' });
    setText(stateLabel, look.label);
    duration = el('span', { className: 'aw-row__duration', text: formatDuration(elapsedMs(agent.started, agent.finished, nowMs)) });
    const cells = [
      el('span', { className: 'aw-row__name' },
        el('span', { className: 'aw-row__title', text: agentTitle(agent.name, agent.description) }),
        origin ? el('span', { className: 'aw-row__origin', text: agentsTexts.tile.startedBy({ name: origin }) }) : null),
      el('span', { className: 'aw-row__kind', text: `${caller ? agentsTexts.kind.subagentOf({ name: caller }) : kindLabel(agent.kind)} · ${agent.model || '–'}` }),
      duration,
      el('span', { className: 'aw-row__tokens', text: `${agentsTexts.metrics.context({ tokens: formatTokens(agent.contextTokens) })} · ↓ ${formatTokens(agent.outputTokens)}` }),
      el('span', { className: 'aw-row__tools', text: toolsText(agent.tools) }),
      marksCell(agent),
      activityCell(agent),
    ];
    // Leerzeichen zwischen den Spalten: im Raster ohne Wirkung, im Namen des Knopfs (Screenreader) getrennte Wörter.
    // Die Zustandszelle bleibt stehen; nur was hinter ihr steht, wird ersetzt.
    while (stateCell.nextSibling) stateCell.nextSibling.remove();
    for (const cell of cells) {
      main.append(document.createTextNode(' '));
      main.append(cell);
    }
    return true;
  }

  function tickDuration(nowMs) {
    if (!current || !duration || !isActiveState(current.state)) return;
    setText(duration, formatDuration(elapsedMs(current.started, current.finished, nowMs)));
  }

  return { element, main, fill, tickDuration };
}

/**
 * @param {{ left: HTMLElement, frames: HTMLElement, empty: HTMLElement }} elements
 * @param {{ onSelect?: (id: string) => void, onToggleFrame?: (key: string, expanded: boolean) => void,
 *   onToggleDone?: (key: string, expanded: boolean) => void, onToggleIdle?: (key: string, expanded: boolean) => void,
 *   onToggleGate?: (runKey: string, gateKey: string, expanded: boolean) => void,
 *   onHover?: (frameKey: string | null) => void }} handlers
 */
export function createAgentWindowView(elements, { onSelect, onToggleFrame, onToggleDone, onToggleIdle, onToggleGate, onHover } = {}) {
  const { left, frames: list, empty } = elements;

  // ---------- Zustand ----------
  const tiles = new Map(); // Kennung → { id, view, shape: 'full' | 'compact' | 'row' }
  const cells = new Map(); // Kennung der Wurzel → Rasterzelle
  const frameRecs = new Map(); // Rahmenschlüssel → Elemente
  const gateRecs = new Map(); // ‹Rahmen›:‹Gate› → Elemente
  const doneRecs = new Map(); // Schlüssel von „n fertig“ → Elemente
  const idleRecs = new Map(); // Rahmenschlüssel von „n untätig“ → Elemente
  const userFrames = new Set(); // Rahmen, die der Nutzer hier geklappt hat
  const userGates = new Set(); // Gates, die der Nutzer hier geklappt hat
  const gridValues = new WeakMap(); // Raster → geschriebenes grid-template-columns
  const rowSpans = new WeakMap(); // Zelle einer Familie → geschriebene Reihenzahl
  let familyEntries = []; // je gezeichneter Familie { cell, compacts, hidden, held } für applyRows
  let stopEls = new Map(); // Haltepunkt → Element (auch verborgene)
  let order = []; // sichtbare Haltepunkte in Folge
  let cover = new Map(); // Kennung → sichtbarer Haltepunkt (die Kachel oder der Kopf, der sie verbirgt)
  let pairs = new Map(); // Laufzeile ↔ Kopf desselben Laufs, „n untätig“ → Kopf seines Rahmens (Fokus, wenn einer verschwindet)
  let listMode = false; // Ansicht „Liste“
  let agentsById = new Map();
  let selectedId = null;
  let tabStop = null;
  let hoverStop = null;
  let hoverFrame = null;
  let tileMin = DEFAULT_TILE_MIN;
  let minWritten = null;
  let width = 0;

  // ---------- Haltepunkte ----------
  function stopKeyOf(node) {
    const stop = node && typeof node.closest === 'function' ? node.closest('[data-stop]') : null;
    return stop && left.contains(stop) ? stop.dataset.stop : null;
  }

  /** Schlüssel „a:‹id›“ der Kachel (oder Zeile), in der der Knoten liegt; sonst null. */
  function tileKeyOf(node) {
    const tile = node && typeof node.closest === 'function' ? node.closest('[data-key]') : null;
    const key = tile && left.contains(tile) ? tile.dataset.key : null;
    return typeof key === 'string' && key.startsWith('a:') && stopEls.has(key) ? key : null;
  }

  function registerStop(key, element) {
    stopEls.set(key, element);
  }

  function addStop(key, element, scope) {
    stopEls.set(key, element);
    if (!scope.hidden) order.push(key);
  }

  /** Inhalt eines Kopfs: sichtbar, wenn der Kopf sichtbar und aufgeklappt ist; sonst verdeckt ihn der Kopf. */
  function childScope(scope, expanded, headKey) {
    if (scope.hidden) return scope;
    return expanded ? { hidden: false, cover: null } : { hidden: true, cover: headKey };
  }

  /** Ist der Knoten bis zur Spalte nirgends verborgen? */
  function shown(node) {
    if (!node || !left.contains(node)) return false;
    for (let n = node; n && n !== left; n = n.parentNode) if (n.hidden) return false;
    return true;
  }

  function applyTabindex() {
    for (const [key, element] of stopEls) setAttr(element, 'tabindex', key === tabStop ? '0' : '-1');
  }

  function settleTabStop() {
    const focused = stopKeyOf(document.activeElement);
    const chosen = selectedId !== null ? cover.get(selectedId) ?? null : null;
    if (focused !== null && order.includes(focused)) tabStop = focused;
    else if (chosen !== null && order.includes(chosen)) tabStop = chosen;
    else if (tabStop === null || !order.includes(tabStop)) tabStop = order[0] ?? null;
    applyTabindex();
  }

  // ---------- Bausteine ----------
  function toggleFrame(key) {
    const rec = frameRecs.get(key);
    if (!rec) return;
    userFrames.add(key);
    if (onToggleFrame) onToggleFrame(key, !rec.expanded);
  }

  function toggleDone(key) {
    const rec = doneRecs.get(key);
    if (rec && onToggleDone) onToggleDone(key, !rec.expanded);
  }

  function toggleIdle(key) {
    const rec = idleRecs.get(key);
    if (rec && onToggleIdle) onToggleIdle(key, !rec.expanded);
  }

  function toggleGate(id) {
    const rec = gateRecs.get(id);
    if (!rec) return;
    userGates.add(id);
    if (onToggleGate) onToggleGate(rec.runKey, rec.gateKey, !rec.expanded);
  }

  function createDone(key) {
    const line = createMoreLine('done', 'tile-more aw-more', button => {
      setAttr(button, 'tabindex', '-1');
      setData(button, 'stop', `d:${key}`);
      button.addEventListener('click', () => toggleDone(key));
    });
    const button = line.button;
    button.hidden = true;
    const rec = { key, button, line, expanded: false };
    doneRecs.set(key, rec);
    return rec;
  }

  /** Zeile „‹n› untätig“ eines Rahmens: Baustein der Schublade (createMoreLine), Symbol in state-idle. */
  function createIdle(key) {
    const line = createMoreLine('idle', 'tile-more aw-more aw-more--idle', button => {
      setAttr(button, 'tabindex', '-1');
      setData(button, 'stop', `u:${key}`);
      button.addEventListener('click', () => toggleIdle(key));
    });
    const button = line.button;
    button.hidden = true;
    const rec = { key, button, line, expanded: false };
    idleRecs.set(key, rec);
    return rec;
  }

  /** Kopf eines Rahmens: Pfeil (Chevron, 12 px), Symbol der Art (16 px, aria-hidden), Titel, Zähler. */
  function frameHead(key, extra = [], symbolName = null) {
    const arrow = el('span', { className: 'aw-frame__arrow', attrs: { 'aria-hidden': 'true' } });
    setIcon(arrow, 'chevronDown', { size: 'small' });
    const symbol = el('span', { className: 'aw-frame__symbol', attrs: { 'aria-hidden': 'true' } });
    if (symbolName) setIcon(symbol, symbolName);
    const title = el('span', { className: 'aw-frame__title' });
    const toggle = el('button', {
      className: 'aw-frame__toggle',
      attrs: { type: 'button', 'aria-expanded': 'true', 'aria-controls': FRAME_BODY_PREFIX + key, tabindex: '-1' },
      dataset: { stop: `f:${key}` }, on: { click: () => toggleFrame(key) },
    }, arrow, symbol, title, ...extra);
    const heading = el('h2', { className: 'aw-frame__heading' }, toggle);
    return { arrow, symbol, title, toggle, heading };
  }

  function frameRoot(key, kind, ...children) {
    return el('section', { className: `aw-frame aw-frame--${kind}`, attrs: { role: 'listitem' }, dataset: { frame: key, kind } },
      ...children);
  }

  function createMainRecord(key) {
    const counts = el('span', { className: 'aw-frame__counts' });
    const head = frameHead(key, [counts], 'terminal');
    const grid = el('div', { className: 'aw-grid', attrs: { role: 'list', 'aria-label': agentWindowTexts.view.agentsList } });
    const idle = createIdle(key);
    const done = createDone(key);
    const body = el('div', { className: 'aw-frame__body', attrs: { id: FRAME_BODY_PREFIX + key } }, grid, idle.button, done.button);
    const root = frameRoot(key, 'main', head.heading, body);
    return { key, kind: 'main', root, ...head, counts, grid, idle, done, body, expanded: true };
  }

  function createEarlierRecord(key) {
    const counts = el('span', { className: 'aw-frame__counts' });
    const head = frameHead(key, [counts], 'history');
    const inner = el('div', { className: 'aw-frames-inner', attrs: { role: 'list', 'aria-label': EARLIER_TITLE } });
    const body = el('div', { className: 'aw-frame__body', attrs: { id: FRAME_BODY_PREFIX + key } }, inner);
    const root = frameRoot(key, 'earlier', head.heading, body);
    return { key, kind: 'earlier', root, ...head, counts, inner, grid: null, done: null, body, expanded: false };
  }

  function createTeamRecord(key) {
    const counts = el('span', { className: 'aw-frame__counts' });
    const frame = createTeamFrame({ onToggle: () => toggleFrame(key), actions: counts });
    setClass(frame.root, 'team-frame aw-frame aw-frame--team');
    setData(frame.root, 'frame', key);
    setData(frame.root, 'kind', 'team');
    setClass(frame.members, 'team-frame__members aw-grid');
    setData(frame.toggle, 'stop', `f:${key}`);
    setAttr(frame.toggle, 'tabindex', '-1');
    const idle = createIdle(key);
    const done = createDone(key);
    frame.root.insertBefore(idle.button, frame.members.nextSibling);
    frame.root.insertBefore(done.button, idle.button.nextSibling);
    return {
      key, kind: 'team', root: frame.root, frame, toggle: frame.toggle, counts, grid: frame.members, idle, done,
      body: frame.members, expanded: true, tasksExpanded: false, state: null,
    };
  }

  function createRunRecord(key) {
    const lineSymbol = el('span', { className: 'state-symbol', attrs: { 'aria-hidden': 'true' } });
    const lineArrow = el('span', { className: 'aw-run-line__arrow', attrs: { 'aria-hidden': 'true' } });
    setIcon(lineArrow, 'chevronRight', { size: 'small' });
    const lineState = el('span', { className: 'visually-hidden' });
    const lineText = el('span', { className: 'aw-run-line__text' });
    const line = el('button', {
      className: 'aw-run-line', attrs: { type: 'button', 'aria-expanded': 'false', tabindex: '-1' },
      on: { click: () => toggleFrame(key) },
    }, lineSymbol, lineState, lineText,
    lineArrow);
    line.hidden = true;
    const number = el('span', { className: 'aw-run__number' });
    const counter = el('span', { className: 'aw-run__counter' });
    const gate = el('span', { className: 'aw-run__gate' });
    const stateSymbol = el('span', { className: 'state-symbol', attrs: { 'aria-hidden': 'true' } });
    const stateLabel = el('span', { className: 'aw-run__label' });
    const state = el('span', { className: 'aw-run__state' }, stateSymbol, stateLabel);
    const duration = el('span', { className: 'aw-run__duration' });
    const tokens = el('span', { className: 'aw-run__figure' });
    const tools = el('span', { className: 'aw-run__figure' });
    const waitingLabel = el('span', { className: 'aw-run__waiting-label' });
    const waitingSymbol = el('span', { attrs: { 'aria-hidden': 'true' } });
    setIcon(waitingSymbol, stateView('waiting').icon, { size: 'small' });
    const waiting = el('span', { className: 'aw-run__waiting state-waiting' },
      waitingSymbol, waitingLabel);
    const head = frameHead(key, [number, counter, gate, state, duration, tokens, tools, waiting], 'workflow');
    const gates = el('div', { className: 'aw-gates' });
    const body = el('div', { className: 'aw-frame__body', attrs: { id: FRAME_BODY_PREFIX + key } }, gates);
    const root = frameRoot(key, 'run', line, head.heading, body);
    return {
      key, kind: 'run', root, ...head, line, lineSymbol, lineState, lineText, number, counter, gate, state, stateSymbol,
      stateLabel, duration, tokens, tools, waiting, waitingLabel, gates, grid: null, done: null, body, expanded: true, run: null,
    };
  }

  /** Rahmen „Hintergrund“: Kopf mit Zähler, Körper mit der Liste der Sitzungen (ohne Raster, ohne Haltepunkte). */
  function createBackgroundRecord(key) {
    // Zähler „‹n› Sitzungen“ und, mit Wartenden, Symbol waiting und „‹w› warten“.
    const sessionsLabel = el('span', { className: 'aw-bg__count' });
    const waitingLabel = el('span');
    const bgWaitingSymbol = el('span', { attrs: { 'aria-hidden': 'true' } });
    setIcon(bgWaitingSymbol, stateView('waiting').icon, { size: 'small' });
    const waiting = el('span', { className: 'aw-bg__waiting' }, ' · ',
      el('span', { className: 'aw-count state-waiting' }, bgWaitingSymbol, ' ', waitingLabel));
    const counts = el('span', { className: 'aw-frame__counts' }, sessionsLabel);
    const head = frameHead(key, [counts], 'background');
    const list = el('div', { className: 'aw-bg', attrs: { role: 'list', 'aria-label': BACKGROUND_LIST_LABEL } });
    const body = el('div', { className: 'aw-frame__body', attrs: { id: FRAME_BODY_PREFIX + key } }, list);
    const root = frameRoot(key, 'background', head.heading, body);
    return {
      key, kind: 'background', root, ...head, counts, sessionsLabel, waiting, waitingLabel, list, sessions: new Map(), grid: null,
      done: null, body, expanded: true,
    };
  }

  function frameRecord(key, kind) {
    let rec = frameRecs.get(key);
    if (rec && rec.kind === kind) return rec;
    if (rec) rec.root.remove();
    if (kind === 'team') rec = createTeamRecord(key);
    else if (kind === 'run') rec = createRunRecord(key);
    else if (kind === 'earlier') rec = createEarlierRecord(key);
    else if (kind === 'background') rec = createBackgroundRecord(key);
    else rec = createMainRecord(key);
    frameRecs.set(key, rec);
    return rec;
  }

  function createGate(id, runKey, gateKey) {
    const bodyId = `${GATE_BODY_PREFIX}${runKey}-${gateKey}`;
    const arrow = el('span', { className: 'gate__arrow', attrs: { 'aria-hidden': 'true' } });
    setIcon(arrow, 'chevronRight', { size: 'small' });
    const number = el('span', { className: 'gate__number' });
    const title = el('span', { className: 'gate__title' });
    const counter = el('span', { className: 'gate__counter' });
    const symbol = el('span', { className: 'gate__symbol', attrs: { 'aria-hidden': 'true' } });
    const label = el('span', { className: 'gate__label' });
    const status = el('span', { className: 'gate__status' }, symbol, label);
    const toggle = el('button', {
      className: 'gate__toggle',
      attrs: { type: 'button', 'aria-expanded': 'false', 'aria-controls': bodyId, tabindex: '-1' },
      dataset: { stop: `g:${id}` }, on: { click: () => toggleGate(id) },
    }, arrow, number, title, counter, status);
    const detail = el('p', { className: 'gate__detail' });
    const grid = el('div', { className: 'aw-grid', attrs: { role: 'list', 'aria-label': agentWindowTexts.view.agentsList } });
    const done = createDone(id);
    const body = el('div', { className: 'gate__body', attrs: { id: bodyId } }, detail, grid, done.button);
    const root = el('section', { className: 'gate', dataset: { key: gateKey } }, el('h3', { className: 'gate__heading' }, toggle), body);
    return { id, runKey, gateKey, root, toggle, arrow, number, title, counter, symbol, label, status, detail, grid, done, body, expanded: false };
  }

  function cellFor(rootId) {
    let cell = cells.get(rootId);
    if (!cell) {
      cell = el('div', { className: 'aw-family', attrs: { role: 'listitem' }, dataset: { root: rootId } });
      cells.set(rootId, cell);
    }
    return cell;
  }

  /** Kachel bzw. Zeile eines Agenten; wechselt die Gestalt (voll, kompakt, Zeile), entsteht sie neu. */
  function tileFor(id, shape) {
    let rec = tiles.get(id);
    if (rec && rec.shape === shape) return rec;
    if (rec) rec.view.element.remove();
    const view = shape === 'row' ? createRowView() : createTileView({ compact: shape === 'compact' });
    setData(view.element, 'key', `a:${id}`);
    setData(view.main, 'stop', `a:${id}`);
    setAttr(view.main, 'tabindex', '-1');
    view.main.addEventListener('click', () => { if (onSelect) onSelect(id); });
    rec = { id, view, shape };
    tiles.set(id, rec);
    return rec;
  }

  /** Aufrufer einer Wurzel im Rahmen „Hauptsitzung“, den der Snapshot nicht kennt; sonst null. */
  function unknownCaller(frame, member, agent) {
    if (frame.kind !== 'main' || member.depth !== 0) return null;
    if (agent.kind === 'teammate' || agent.kind === 'workflow-agent') return null;
    return hasText(agent.callerId) && !agentsById.has(agent.callerId) ? agent.callerId : null;
  }

  // ---------- Zeichnen ----------
  function fillToggle(rec, expanded) {
    setIcon(rec.arrow, expanded ? 'chevronDown' : 'chevronRight', { size: 'small' });
    setAttr(rec.toggle, 'aria-expanded', String(expanded));
  }

  /** Auf/zu laut Regel; klappt die Regel zu, während der Fokus im Inhalt steht (ohne Wahl des Nutzers), bleibt er offen. */
  function shownExpanded(frame, rec, ctx) {
    if (frame.expanded) return true;
    return !userFrames.has(frame.key) && !!ctx.active && !!rec.body && rec.body.contains(ctx.active);
  }

  /** „n fertig“; visible false, wenn die Zeile nicht im verborgenen Inhalt steht (Team-Rahmen: neben den Mitgliedern). */
  function drawDone(done, data, scope, visible = true) {
    if (!data) {
      setHidden(done.button, true);
      registerStop(`d:${done.key}`, done.button);
      return;
    }
    done.expanded = data.expanded === true;
    setHidden(done.button, !visible);
    drawMoreLine(done.line, agentsTexts.list.doneMore({ count: data.count }), done.expanded, foldNames(data));
    addStop(`d:${done.key}`, done.button, scope);
  }

  /** „‹n› untätig“; visible wie bei drawDone. Verschwindet sie mit dem Fokus, vertritt sie der Kopf. */
  function drawIdle(idle, data, scope, visible = true) {
    const key = `u:${idle.key}`;
    pairs.set(key, `f:${idle.key}`);
    if (!data) {
      setHidden(idle.button, true);
      registerStop(key, idle.button);
      return;
    }
    idle.expanded = data.expanded === true;
    setHidden(idle.button, !visible);
    drawMoreLine(idle.line, agentsTexts.list.idleMore({ count: data.count }), idle.expanded, foldNames(data));
    addStop(key, idle.button, scope);
  }

  function drawFamilies(grid, families, frame, ctx, scope) {
    const inTeam = frame.kind === 'team';
    const placed = [];
    for (const family of Array.isArray(families) ? families : []) {
      const cell = cellFor(family.rootId);
      ctx.seen.cells.add(family.rootId);
      const members = [];
      const compacts = [];
      for (const member of family.members) {
        const agent = agentsById.get(member.id);
        if (!agent) continue;
        const nested = member.depth >= 1;
        const rec = tileFor(member.id, listMode ? 'row' : nested ? 'compact' : 'full');
        ctx.seen.tiles.add(member.id);
        if (nested && !listMode) compacts.push(rec.view.element);
        if (nested) setData(rec.view.element, 'indent', String(member.indent));
        else dropData(rec.view.element, 'indent');
        // Farbe aus dem Team: der Streifen liest agent.color.
        const shownAgent = hasText(member.color) && member.color !== agent.color ? { ...agent, color: member.color } : agent;
        const tile = inTeam ? { type: 'agent', agent: shownAgent, inTeam: true } : { type: 'agent', agent: shownAgent };
        const options = {
          selected: member.id === selectedId,
          callerName: nested ? member.callerName : null,
          startedBy: unknownCaller(frame, member, agent),
        };
        if (!rec.view.fill(tile, ctx.nowMs, TILE_MAX_RECENT, options)) rec.view.tickDuration(ctx.nowMs);
        addStop(`a:${member.id}`, rec.view.main, scope);
        cover.set(member.id, scope.hidden ? scope.cover : `a:${member.id}`);
        members.push(rec.view.element);
      }
      placeInOrder(cell, members);
      placed.push(cell);
      familyEntries.push({ cell, compacts, hidden: !!scope.hidden, held: hoverFrame !== null && hoverFrame === frame.key });
    }
    placeInOrder(grid, placed);
  }

  /**
   * Reihen der Familien: erst alle Höhen der
   * kompakten Kacheln lesen, dann schreiben. Verborgen (zugeklappter Rahmen oder Gate) wird nicht gemessen, unter der
   * Maus (Rahmen = hoverFrame) behält eine schon gemessene Familie ihre Reihen; in der Liste keine Reihen.
   */
  function applyRows() {
    // Ohne Layout-Box (Ansicht „Nachrichten“ verbirgt .aw-frames per CSS, die Seite zeichnet weiter) gälte jede Höhe 0.
    for (const e of familyEntries) if (!listMode && !e.hidden && e.cell.offsetParent === null) e.hidden = true;
    const keep = e => (e.hidden || e.held) && rowSpans.has(e.cell);
    const heights = familyEntries.map(e => (listMode || e.hidden || keep(e) ? null : e.compacts.map(n => n.offsetHeight)));
    familyEntries.forEach((e, i) => {
      if (listMode) {
        // Die Liste misst nichts: kein Merker, sonst hielte die Maus nach dem Wechsel in die Kacheln eine „1“ fest.
        if ((rowSpans.get(e.cell) ?? 1) > 1) e.cell.style.removeProperty('grid-row');
        rowSpans.delete(e.cell);
        return;
      }
      if (e.hidden && !rowSpans.has(e.cell)) return;
      const rows = keep(e) ? rowSpans.get(e.cell) : familyRows(heights[i], tileMin.height, FAMILY_GAP, GRID_GAP);
      const before = rowSpans.get(e.cell) ?? 1;
      rowSpans.set(e.cell, rows);
      if (rows === before) return;
      if (rows > 1) e.cell.style.setProperty('grid-row', `span ${rows}`);
      else e.cell.style.removeProperty('grid-row');
    });
  }

  function drawMain(frame, ctx, scope) {
    const rec = frameRecord(frame.key, 'main');
    const expanded = shownExpanded(frame, rec, ctx);
    rec.expanded = expanded;
    setText(rec.title, MAIN_TITLE);
    fillToggle(rec, expanded);
    drawCounts(rec.counts, frame.counts);
    addStop(`f:${frame.key}`, rec.toggle, scope);
    const inner = childScope(scope, expanded, `f:${frame.key}`);
    drawFamilies(rec.grid, frame.families, frame, ctx, inner);
    drawIdle(rec.idle, frame.idle, inner);
    drawDone(rec.done, frame.done, inner);
    setHidden(rec.body, !expanded);
    return rec.root;
  }

  function drawTeam(frame, ctx, scope) {
    const rec = frameRecord(frame.key, 'team');
    const expanded = shownExpanded(frame, rec, ctx);
    rec.expanded = expanded;
    const team = frame.team && typeof frame.team === 'object' ? frame.team : null;
    const tasks = team?.tasks ?? null;
    const { done, total } = taskListView(tasks).progress;
    rec.state = {
      name: teamHeadText({ members: new Array(Math.max(0, frame.rootCount || 0)) }),
      counter: progressText(done, total),
      title: hasText(team?.name) ? team.name : '',
      list: tasks,
      collapsed: !expanded,
      onTasksToggle: () => toggleTasks(frame.key),
    };
    rec.frame.update({ ...rec.state, tasksExpanded: rec.tasksExpanded });
    drawCounts(rec.counts, frame.counts);
    addStop(`f:${frame.key}`, rec.toggle, scope);
    const inner = childScope(scope, expanded, `f:${frame.key}`);
    drawFamilies(rec.grid, frame.families, frame, ctx, inner);
    drawIdle(rec.idle, frame.idle, inner, expanded);
    drawDone(rec.done, frame.done, inner, expanded);
    return rec.root;
  }

  /** Zeile „Aufgaben · …“ eines Team-Rahmens: der Zustand gilt bis zum Neuladen. */
  function toggleTasks(key) {
    const rec = frameRecs.get(key);
    if (!rec || rec.kind !== 'team' || !rec.state) return;
    rec.tasksExpanded = !rec.tasksExpanded;
    rec.frame.update({ ...rec.state, tasksExpanded: rec.tasksExpanded });
  }

  function fillGate(rec, view, expanded) {
    setData(rec.root, 'state', view.state);
    setText(rec.number, view.number);
    setHidden(rec.number, view.number === '');
    setText(rec.title, view.title);
    setText(rec.counter, view.counter);
    setIcon(rec.symbol, view.icon, { size: 'small' });
    setText(rec.label, view.label);
    setClass(rec.status, `gate__status ${view.className}`);
    setText(rec.detail, view.detail);
    setHidden(rec.detail, view.detail === '');
    setAttr(rec.toggle, 'aria-expanded', String(expanded));
    setIcon(rec.arrow, expanded ? 'chevronDown' : 'chevronRight', { size: 'small' });
    setHidden(rec.body, !expanded);
  }

  function drawGate(gate, frame, run, ctx, scope) {
    const id = `${frame.key}:${gate.key}`;
    ctx.seen.gates.add(id);
    let rec = gateRecs.get(id);
    if (!rec) {
      rec = createGate(id, run.key, gate.key);
      gateRecs.set(id, rec);
    }
    let expanded = gate.expanded === true;
    if (!expanded && !userGates.has(id) && !!ctx.active && rec.body.contains(ctx.active)) expanded = true;
    rec.expanded = expanded;
    fillGate(rec, gate.view, expanded);
    addStop(`g:${id}`, rec.toggle, scope);
    const inner = childScope(scope, expanded, `g:${id}`);
    drawFamilies(rec.grid, gate.families, frame, ctx, inner);
    drawDone(rec.done, gate.done, inner);
    return rec.root;
  }

  function drawRunHead(rec, frame, run, nowMs) {
    const head = runHeader(run, [], nowMs);
    setText(rec.title, head.name || agentsTexts.tile.workflow);
    if (head.name) setAttr(rec.title, 'title', head.name);
    else dropAttr(rec.title, 'title');
    setText(rec.number, frame.runNumber ? agentWindowTexts.view.runNumber({ number: frame.runNumber }) : '');
    setHidden(rec.number, !frame.runNumber);
    if (head.runId) setAttr(rec.number, 'title', head.runId);
    else dropAttr(rec.number, 'title');
    setText(rec.counter, `${run.doneCount ?? 0}/${run.agentCount ?? 0}`);
    const running = (Array.isArray(frame.gates) ? frame.gates : []).find(gate => gate.view.state === 'running');
    const gateText = running ? gateLabel(running.view) : '';
    setText(rec.gate, gateText);
    setHidden(rec.gate, gateText === '');
    setIcon(rec.stateSymbol, head.icon, { size: 'small', spin: head.icon === 'running' });
    setText(rec.stateLabel, head.label);
    setClass(rec.state, `aw-run__state ${head.className}`);
    setText(rec.duration, head.duration);
    setText(rec.tokens, head.tokens);
    setText(rec.tools, head.tools);
    const waiting = (Array.isArray(frame.counts) ? frame.counts : []).find(c => c.state === 'waiting')?.count ?? 0;
    setText(rec.waitingLabel, waiting > 0 ? ` ${countText('waiting', waiting)}` : '');
    setHidden(rec.waiting, waiting === 0);
  }

  function drawRun(frame, ctx, scope) {
    const rec = frameRecord(frame.key, 'run');
    const run = frame.run && typeof frame.run === 'object' ? frame.run : {};
    rec.run = run;
    const expanded = shownExpanded(frame, rec, ctx);
    rec.expanded = expanded;
    const asLine = frame.runLine !== null && frame.runLine !== undefined && !expanded;
    const lineKey = `r:${run.key}`;
    const headKey = `f:${frame.key}`;
    setData(rec.root, 'state', typeof run.state === 'string' ? run.state : '');
    setData(rec.line, 'stop', lineKey);
    if (typeof frame.runLine === 'string') {
      const look = stateView(run.state);
      setIcon(rec.lineSymbol, look.icon, { size: 'small' });
      setClass(rec.lineSymbol, `state-symbol ${look.className}`);
      setText(rec.lineState, `${look.label}: `);
      setText(rec.lineText, frame.runLine);
    }
    setHidden(rec.line, !asLine);
    setHidden(rec.heading, asLine);
    fillToggle(rec, expanded);
    drawRunHead(rec, frame, run, ctx.nowMs);
    pairs.set(lineKey, headKey);
    pairs.set(headKey, lineKey);
    if (asLine) {
      addStop(lineKey, rec.line, scope);
      registerStop(headKey, rec.toggle);
    } else {
      addStop(headKey, rec.toggle, scope);
      registerStop(lineKey, rec.line);
    }
    const inner = childScope(scope, expanded, asLine ? lineKey : headKey);
    const nodes = (Array.isArray(frame.gates) ? frame.gates : []).map(gate => drawGate(gate, frame, run, ctx, inner));
    placeInOrder(rec.gates, nodes);
    setHidden(rec.body, !expanded);
    return rec.root;
  }

  function drawEarlier(frame, ctx, scope) {
    const rec = frameRecord(frame.key, 'earlier');
    const expanded = shownExpanded(frame, rec, ctx);
    rec.expanded = expanded;
    setText(rec.title, EARLIER_TITLE);
    fillToggle(rec, expanded);
    drawCounts(rec.counts, frame.counts);
    addStop(`f:${frame.key}`, rec.toggle, scope);
    const inner = childScope(scope, expanded, `f:${frame.key}`);
    const nodes = (Array.isArray(frame.inner) ? frame.inner : []).map(child => drawFrame(child, ctx, inner));
    placeInOrder(rec.inner, nodes);
    setHidden(rec.body, !expanded);
    return rec.root;
  }

  /** Eintrag einer Hintergrund-Sitzung (feste Vorlage; Texte setzt fillBackgroundSession als Text). */
  function createBackgroundSession(sessionKey) {
    const symbol = el('span', { className: 'state-symbol', attrs: { 'aria-hidden': 'true' } });
    const title = el('span', { className: 'aw-bg__title' });
    const label = el('span', { className: 'aw-bg__state' });
    const meta = el('span', { className: 'aw-bg__meta' });
    const reason = el('span', { className: 'aw-bg__reason' });
    const attention = el('span', { className: 'aw-bg__attention' }, tileMark('waiting'), reason);
    attention.hidden = true;
    const element = el('div', {
      className: 'aw-bg__session', attrs: { role: 'listitem' }, dataset: { key: `bg:${sessionKey}` },
    }, el('span', { className: 'aw-bg__head' }, symbol, title, label), meta, attention,
    el('span', { className: 'aw-bg__hint', text: BACKGROUND_HINT }));
    return { element, symbol, title, label, meta, attention, reason };
  }

  /** Schreibt einen Eintrag (nur Geändertes: setText, setClass, setData, setHidden schreiben nur bei Änderung). */
  function fillBackgroundSession(item, session) {
    const look = backgroundStateView(session.state);
    setData(item.element, 'state', String(session.state));
    setIcon(item.symbol, look.icon, { spin: session.state === 'running' });
    setClass(item.symbol, `state-symbol ${look.cls}`);
    setText(item.title, backgroundTitle(session));
    setText(item.label, look.text);
    setClass(item.label, `aw-bg__state ${look.cls}`);
    const clock = clockText(session.lastActivity);
    const meta = [agentsText(session.agents), clock ? agentWindowTexts.view.lastActive({ time: clock }) : ''].filter(Boolean).join(' · ');
    setText(item.meta, meta);
    setHidden(item.meta, meta === '');
    const reason = session.state === 'waiting' ? attentionText(session.attention) : '';
    setText(item.reason, reason);
    setHidden(item.attention, reason === '');
  }

  function drawBackground(frame, ctx, scope) {
    const rec = frameRecord(frame.key, 'background');
    const expanded = shownExpanded(frame, rec, ctx);
    rec.expanded = expanded;
    setText(rec.title, BACKGROUND_TITLE);
    fillToggle(rec, expanded);
    const sessions = Array.isArray(frame.sessions) ? frame.sessions : [];
    setText(rec.sessionsLabel, sessionsCountText(sessions.length));
    const waiting = backgroundWaitingText(sessions);
    setText(rec.waitingLabel, waiting);
    if (waiting !== '') {
      if (rec.waiting.parentNode !== rec.counts) rec.counts.append(rec.waiting);
    } else if (rec.waiting.parentNode) {
      rec.waiting.remove();
    }
    addStop(`f:${frame.key}`, rec.toggle, scope);
    const seen = new Set();
    const nodes = [];
    for (const session of sessions) {
      if (!session || typeof session.key !== 'string' || seen.has(session.key)) continue;
      seen.add(session.key);
      let item = rec.sessions.get(session.key);
      if (!item) {
        item = createBackgroundSession(session.key);
        rec.sessions.set(session.key, item);
      }
      fillBackgroundSession(item, session);
      nodes.push(item.element);
    }
    for (const [key, item] of rec.sessions) {
      if (seen.has(key)) continue;
      item.element.remove();
      rec.sessions.delete(key);
    }
    placeInOrder(rec.list, nodes);
    setHidden(rec.body, !expanded);
    return rec.root;
  }

  function drawFrame(frame, ctx, scope) {
    ctx.seen.frames.add(frame.key);
    if (frame.kind === 'team') return drawTeam(frame, ctx, scope);
    if (frame.kind === 'run') return drawRun(frame, ctx, scope);
    if (frame.kind === 'earlier') return drawEarlier(frame, ctx, scope);
    if (frame.kind === 'background') return drawBackground(frame, ctx, scope);
    return drawMain(frame, ctx, scope);
  }

  /** Entfernt, was dieser Stand nicht mehr zeigt (Kacheln, Zellen, Gates, Rahmen). */
  function sweep(seen) {
    for (const [id, rec] of tiles) {
      if (seen.tiles.has(id)) continue;
      rec.view.element.remove();
      tiles.delete(id);
    }
    for (const [rootId, cell] of cells) {
      if (seen.cells.has(rootId)) continue;
      cell.remove();
      cells.delete(rootId);
    }
    for (const [id, rec] of gateRecs) {
      if (seen.gates.has(id)) continue;
      rec.root.remove();
      gateRecs.delete(id);
      doneRecs.delete(id);
      userGates.delete(id);
    }
    for (const [key, rec] of frameRecs) {
      if (seen.frames.has(key)) continue;
      rec.root.remove();
      frameRecs.delete(key);
      doneRecs.delete(key);
      idleRecs.delete(key);
      userFrames.delete(key);
    }
  }

  function applyTileMin() {
    const key = `${tileMin.width}x${tileMin.height}`;
    if (minWritten === key) return;
    minWritten = key;
    left.style.setProperty('--tile-min-w', `${tileMin.width}px`);
    left.style.setProperty('--tile-min-h', `${tileMin.height}px`);
  }

  function applyColumns() {
    const n = tileColumns(width - GRID_INSET + GRID_GAP, tileMin.width + GRID_GAP);
    const value = listMode ? LIST_COLUMNS : `repeat(${n}, minmax(${tileMin.width}px, 1fr))`;
    const grids = [];
    for (const rec of frameRecs.values()) if (rec.grid) grids.push(rec.grid);
    for (const rec of gateRecs.values()) grids.push(rec.grid);
    for (const grid of grids) {
      if (gridValues.get(grid) === value) continue;
      gridValues.set(grid, value);
      grid.style.setProperty('grid-template-columns', value);
    }
  }

  /** Nach dem Zeichnen: Fokus zurück, wenn ihn ein verschobenes oder neu gebautes Element verloren hat. */
  function restoreFocus(active, focusKey) {
    if (shown(active)) {
      if (document.activeElement !== active) active.focus({ preventScroll: true });
      return;
    }
    let key = focusKey !== null && order.includes(focusKey) ? focusKey : null;
    // Laufzeile aufgeklappt bzw. Lauf zur Zeile zugeklappt: der Fokus wandert zum anderen Haltepunkt desselben Laufs;
    // „‹n› untätig“ verschwunden (der letzte Untätige wurde tätig): auf den Kopf seines Rahmens.
    const partner = focusKey !== null ? pairs.get(focusKey) ?? null : null;
    if (key === null && partner !== null && order.includes(partner)) key = partner;
    if (key === null && selectedId !== null) key = cover.get(selectedId) ?? null;
    const target = key !== null ? stopEls.get(key) : null;
    if (target && document.activeElement !== target) target.focus({ preventScroll: true });
  }

  /** Bildlauf-Anker: gleicht die Verschiebung des gemessenen Haltepunkts über scrollTop aus. */
  function keepAnchor(key, before) {
    if (key === null || before === null) return;
    const node = stopEls.get(key);
    if (!shown(node)) return;
    const after = topOf(node);
    if (after === null || after === before) return;
    left.scrollTop += after - before;
  }

  // ---------- Bedienung ----------
  left.addEventListener('focusin', ev => {
    const key = stopKeyOf(ev.target);
    if (key === null || key === tabStop || !stopEls.has(key)) return;
    tabStop = key;
    applyTabindex();
  });

  left.addEventListener('pointerover', ev => {
    const target = ev.target;
    // Rückfall: Rand der Kachel (nicht der Knopf) – derselbe Schlüssel wie der Haltepunkt.
    hoverStop = stopKeyOf(target) ?? tileKeyOf(target);
    const frame = target && typeof target.closest === 'function' ? target.closest('[data-frame]') : null;
    const key = frame && left.contains(frame) ? frame.dataset.frame : null;
    if (key === hoverFrame) return;
    hoverFrame = key;
    if (onHover) onHover(key);
  });

  left.addEventListener('pointerleave', () => {
    hoverStop = null;
    if (hoverFrame === null) return;
    hoverFrame = null;
    if (onHover) onHover(null);
  });

  // Spalten erst im nächsten Bild umstellen: Ein Umbau im Rückruf ändert
  // über einen waagrechten Rollbalken (alte Spaltenzahl zu breit) die Größe von .aw-left noch im selben Bild, und
  // Chromium meldet „ResizeObserver loop completed with undelivered notifications“ als Fehler ins Protokoll.
  let resizePending = false;
  const applyResize = () => {
    resizePending = false;
    width = left.clientWidth;
    applyColumns();
  };
  if (typeof ResizeObserver === 'function') {
    new ResizeObserver(() => {
      if (typeof requestAnimationFrame !== 'function') { applyResize(); return; }
      if (resizePending) return;
      resizePending = true;
      requestAnimationFrame(applyResize);
    }).observe(left);
  }

  // ---------- Schnittstelle ----------
  /**
   * Zeichnet die Rahmen (buildFrames) im Abgleich mit dem vorigen Stand.
   * @param {object[]} frames
   * @param {Map<string, object> | Object<string, object>} byId
   * @param {{ view?: string, selectedId?: string | null, nowMs?: number, tileMin?: { width: number, height: number } }} options
   */
  function render(frames, byId, { view = 'tiles', selectedId: chosen = null, nowMs = Date.now(), tileMin: min = null } = {}) {
    const active = document.activeElement;
    const focusIn = !!active && active !== left && left.contains(active);
    const focusKey = focusIn ? stopKeyOf(active) : null;
    const anchorKey = hoverStop ?? focusKey;
    const anchorTop = anchorKey !== null ? topOf(stopEls.get(anchorKey)) : null;
    const clientWidth = left.clientWidth;

    selectedId = hasText(chosen) ? chosen : null;
    agentsById = toMap(byId);
    tileMin = normalizeMin(min);
    listMode = view === 'list';
    width = Number.isFinite(clientWidth) ? clientWidth : 0;
    stopEls = new Map();
    order = [];
    cover = new Map();
    pairs = new Map();
    familyEntries = [];
    const ctx = { nowMs, active: focusIn ? active : null, seen: { frames: new Set(), gates: new Set(), cells: new Set(), tiles: new Set() } };
    setData(left, 'view', String(view));
    applyTileMin();
    const nodes = (Array.isArray(frames) ? frames : []).map(frame => drawFrame(frame, ctx, { hidden: false, cover: null }));
    placeInOrder(list, nodes);
    sweep(ctx.seen);
    setHidden(empty, nodes.length > 0);
    applyColumns();
    applyRows();
    if (focusIn) restoreFocus(active, focusKey);
    settleTabStop();
    keepAnchor(anchorKey, anchorTop);
  }

  /** Sichtbare Haltepunkte in ihrer Folge: { key, kind, element }. */
  function stops() {
    return order.map(key => ({ key, kind: KINDS[key[0]] ?? 'agent', element: stopEls.get(key) }));
  }

  /**
   * Fokus auf einen sichtbaren Haltepunkt (übernimmt den tabindex); unbekannt oder verborgen → false. scroll 'nearest':
   * ohne den Bildlauf des Browsers fokussieren, dann nur so weit wie nötig rollen.
   */
  function focusStop(key, { scroll = 'auto' } = {}) {
    const node = stopEls.get(key);
    if (!node || !order.includes(key)) return false;
    tabStop = key;
    applyTabindex();
    if (scroll === 'nearest') {
      node.focus({ preventScroll: true });
      scrollWithin(left, node, NEAREST);
    } else {
      node.focus();
    }
    return true;
  }

  /** Sichtbarer Haltepunkt der Auswahl (ihre Kachel oder der Kopf bzw. die Zeile, die sie verbirgt); keine → null. */
  function selectedStop() {
    const key = selectedId !== null ? cover.get(selectedId) ?? null : null;
    return key !== null && order.includes(key) ? key : null;
  }

  /** Fokus auf die Auswahl; ist ihre Kachel verborgen, auf den Kopf bzw. die Zeile, die sie verbirgt. */
  function focusSelected() {
    const key = selectedStop();
    return key !== null ? focusStop(key) : false;
  }

  /** Rollt einen sichtbaren Haltepunkt nur so weit wie nötig in Sicht (ohne Fokus, nur die Spalte); unbekannt → false. */
  function revealStop(key) {
    const node = stopEls.get(key);
    if (!node || !order.includes(key)) return false;
    scrollWithin(left, node, NEAREST);
    return true;
  }

  /**
   * Rollt den Rahmen an den Anfang der Spalte; ein Schlüssel ohne Präfix trifft auch „Frühere Sitzung“. Nur die
   * Spalte rollt: Steht der Rahmen nahe dem Ende, bleibt er so weit oben, wie die Spalte rollen kann.
   */
  function scrollToFrame(key) {
    const rec = frameRecs.get(key) ?? frameRecs.get(EARLIER_PREFIX + key);
    if (!rec) return false;
    scrollWithin(left, rec.root, { block: 'start' });
    return true;
  }

  /** 1-s-Takt der Seite: nur Laufzeiten (aktive Kacheln, laufende Läufe). */
  function tick(nowMs) {
    for (const rec of tiles.values()) rec.view.tickDuration(nowMs);
    for (const rec of frameRecs.values()) {
      if (rec.kind === 'run' && rec.run && rec.run.state === 'running') setText(rec.duration, runHeader(rec.run, [], nowMs).duration);
    }
  }

  return { render, stops, focusStop, focusSelected, selectedStop, revealStop, scrollToFrame, tick };
}
