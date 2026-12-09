// agent-tile-view.js – Kachel eines Agenten als Baustein, voll und kompakt
// Zweck: baut und befüllt die Kachel eines Agenten für die Seitenleiste (agent-tiles.js) und das Agentenfenster
//        – eine Quelle für Aufbau, Texte und Farbstreifen. Texte aus tileText (agent-groups.js) und
//        metricsLine (agent-states.js); Gestaltung in css/agents.css.
// Stand: 2026-12-06

import { el, setText, setAttr, setClass, setData, setHidden, dropAttr } from './dom.js';
import { branchIcon, icon, setIcon } from './icons.js';
import {
  stateView, isActiveState, metricsLine, metricCounts, metricCountText, activityLine, countText,
} from './agent-states.js';
import { tileText } from './agent-groups.js';
import { teammateColorVar } from './team-format.js';
import { agentsTexts as T } from './texts/agents.js';

/** Präfix der Arbeitszeile nach einer zugestellten Nachricht. */
export const ARRIVED_PREFIX = '↪ ';

const SMALL = Object.freeze({ size: 'small' });

/**
 * Zeile „‹n› fertig“ bzw. „‹n› untätig (‹Namen›)“: Knopf 28 px mit Pfeil (chevronRight/chevronDown, 12), Zustandssymbol
 * (done bzw. idle), Wort und, nur zugeklappt und mit Namen, die Namen (caption, kürzt). Aufklappen steht in aria-expanded.
 * @param {'done' | 'idle'} kind
 * @param {string} className
 * @param {(button: HTMLButtonElement) => void} [onButton]
 */
export function createMoreLine(kind, className, onButton) {
  const arrow = el('span', { className: 'tile-more__arrow', attrs: { 'aria-hidden': 'true' } });
  const symbol = el('span', {
    className: kind === 'idle' ? 'tile-more__symbol state-idle' : 'tile-more__symbol state-done', attrs: { 'aria-hidden': 'true' },
  });
  const text = el('span', { className: 'tile-more__text' });
  const names = el('span', { className: 'tile-more__names' });
  names.hidden = true;
  setIcon(arrow, 'chevronRight', SMALL);
  setIcon(symbol, kind);
  const button = el('button', { className, attrs: { type: 'button', 'aria-expanded': 'false' } }, arrow, symbol, text, names);
  if (onButton) onButton(button);
  return { button, arrow, symbol, text, names };
}

/** Schreibt Wort, Namen und Zustand einer Einklapp-Zeile; die Namen stehen nur zugeklappt (und nur, wenn es welche gibt). */
export function drawMoreLine(line, word, expanded, names = '') {
  setText(line.text, word);
  setText(line.names, expanded ? '' : names);
  setHidden(line.names, expanded || names === '');
  setIcon(line.arrow, expanded ? 'chevronDown' : 'chevronRight', SMALL);
  setAttr(line.button, 'aria-expanded', String(expanded));
}

function dropData(node, name) {
  if (node.dataset[name] !== undefined) delete node.dataset[name];
}

const countsKeys = new WeakMap();

/**
 * Zähler je Zustand in einem Knoten: je Zustand span.aw-count ‹state-…› mit Symbol (aria-hidden) und Wortform
 * (countText), dazwischen „ · “ – Text wie summaryCountsText (agent-states.js). Schreibt nur bei Änderung.
 * Kopf des Agentenfensters und Kasten der Seitenleiste teilen sie.
 * @param {HTMLElement} node
 * @param {{ state: string, count: number }[]} counts aus stateCounts bzw. Frame.counts
 */
export function drawCounts(node, counts) {
  const list = Array.isArray(counts) ? counts : [];
  const key = list.map(c => `${c.state}:${c.count}`).join(',');
  if (countsKeys.get(node) === key) return;
  countsKeys.set(node, key);
  const nodes = [];
  list.forEach(({ state, count }, at) => {
    if (at > 0) nodes.push(' · ');
    const look = stateView(state);
    nodes.push(el('span', { className: `aw-count ${look.className}` },
      icon(look.icon, { size: 'small' }), ` ${countText(state, count)}`));
  });
  node.replaceChildren(...nodes.map(n => (typeof n === 'string' ? document.createTextNode(n) : n)));
}

/**
 * Symbol vor einer Zeile, aria-hidden: `chevronRight` (Arbeitszeile), `forward` (zugestellte
 * Nachricht), `waiting` (Wartegrund) – Name in ICONS, klein (12 px).
 */
export function tileMark(name) {
  return el('span', { className: 'tile__mark', attrs: { 'aria-hidden': 'true' } }, icon(name, { size: 'small' }));
}

/** Arbeitszeile: Marke `chevronRight`, nach einer zugestellten Nachricht `forward`; Text ohne Präfix. */
export function tileLine(line) {
  const text = String(line);
  if (text.startsWith(ARRIVED_PREFIX)) {
    return el('span', { className: 'tile__line' }, tileMark('forward'), text.slice(ARRIVED_PREFIX.length));
  }
  return el('span', { className: 'tile__line' }, tileMark('chevronRight'), text);
}

/**
 * Bleibender Kopf einer Kachel: Platz des Zustandssymbols (aria-hidden), Name, Zähler, Status mit Zustandswort
 * (.tile__state) und Zeit (.tile__time), getrennt, damit der Takt nur die Zeit schreibt, ohne Text dazwischen. Die Knoten
 * entstehen einmal je Kachel und werden nur beschriftet (drawTileHead), nie neu gebaut oder gelöst: ein gelöstes und neu
 * eingehängtes drehendes Symbol startet im Browser bei 0° neu.
 * @returns {{ head: HTMLElement, symbol: HTMLElement, name: HTMLElement, counter: HTMLElement, status: HTMLElement,
 *   stateWord: HTMLElement, time: HTMLElement }}
 */
export function createTileHead() {
  const symbol = el('span', { attrs: { 'aria-hidden': 'true' } });
  const name = el('span', { className: 'tile__name' });
  const counter = el('span', { className: 'tile__counter' });
  const stateWord = el('span', { className: 'tile__state' });
  const time = el('span', { className: 'tile__time' });
  const status = el('span', { className: 'tile__status' }, stateWord, time);
  const head = el('span', { className: 'tile__head' }, symbol, name, status);
  return { head, symbol, name, counter, status, stateWord, time };
}

/**
 * Beschriftet den Kopf aus createTileHead; schreibt nur, was sich ändert. Bleibt der Zustand gleich, bleibt das Symbol
 * unberührt; ein Wechsel tauscht den Inhalt im selben Knoten. Der Zähler (Läufe) wird nur ein- oder ausgehängt, wenn er
 * auftaucht oder verschwindet.
 * @param {ReturnType<typeof createTileHead>} parts
 * @param {string} state
 * @param {string} name
 * @param {string} stateWord Zustandswort („läuft“, ab Runde 2 „läuft · Runde 2“)
 * @param {string} time Laufzeit („5:00“)
 * @param {string} [counter] „fertig/gesamt“ eines Laufs; ohne den Zähler weg
 */
export function drawTileHead(parts, state, name, stateWord, time, counter) {
  const view = stateView(state);
  setClass(parts.symbol, `state-symbol ${view.className}`);
  setIcon(parts.symbol, view.icon, { spin: state === 'running' });
  setText(parts.name, name);
  if (counter !== undefined) {
    setText(parts.counter, counter);
    if (parts.counter.parentNode !== parts.head) parts.head.insertBefore(parts.counter, parts.status);
  } else if (parts.counter.parentNode) {
    parts.counter.remove();
  }
  setClass(parts.status, `tile__status ${view.className}`);
  setText(parts.stateWord, stateWord);
  setText(parts.time, time);
}

/**
 * Setzt den Inhalt von main unter den bleibenden Kopf: Der Kopf wird nie gelöst (nur beim ersten Mal eingehängt), alles
 * andere wird ersetzt. replaceChildren wäre ein Lösen und Neueinhängen auch des Kopfs und seines drehenden Symbols.
 */
export function drawBody(main, head, rest) {
  if (head.parentNode !== main) main.replaceChildren(head);
  for (const node of [...main.childNodes]) if (node !== head) node.remove();
  main.append(...rest);
}

/**
 * Kennzeile: Text der Kennzahlen, dahinter die Marken „n Dateien“ (changed) und „n Nachrichten“ (mail) mit Symbol, nur mit Zahl > 0.
 */
function metaLine(metrics, agent) {
  const counts = metricCounts(agent);
  const parts = [metrics.text];
  for (const [kind, name, n] of [['files', 'changed', counts.files], ['messages', 'mail', counts.messages]]) {
    if (n <= 0) continue;
    parts.push(' · ', el('span', { className: 'tile__count', dataset: { kind } },
      icon(name, { size: 'small' }), el('span', { className: 'tile__count-text', text: metricCountText(kind, n) })));
  }
  return el('span', { className: 'tile__meta', attrs: metrics.title ? { title: metrics.title } : undefined }, ...parts);
}

/**
 * @param {{ compact?: boolean }} [options] compact: kompakte Kachel eines Nachkommen (Kopf, Kennzeile, eine Zeile)
 * @returns {{ element: HTMLElement, main: HTMLButtonElement, readonly extraLines: number,
 *   fill: (tile: object, nowMs: number, recentCount: number,
 *     options?: { selected?: boolean, callerName?: string | null, startedBy?: string | null }) => boolean,
 *   tickDuration: (nowMs: number) => void }}
 */
export function createTileView({ compact = false } = {}) {
  const baseClass = compact ? 'tile tile--compact' : 'tile';
  const main = el('button', { className: 'tile__main', attrs: { type: 'button' } });
  const element = el('div', { className: baseClass }, main);
  let signature = null; // Signatur des gezeichneten Inhalts
  let current = null; // { tile, recentCount } des letzten fill (für den Takt)
  // Kopf mit Symbol, Name, Zustandswort und Zeit: bleibt über alle Neubauten derselbe Knoten und eingehängt, das Symbol wechselt
  // bei einem Zustandswechsel darin (kein Neustart der Drehung); der Takt schreibt nur die Zeit (parts.time).
  const parts = createTileHead();
  let stripe = null; // gesetzter Wert von --tile-stripe
  let extraLines = 0;

  /** Farbstreifen eines Teammates: Klasse tile--teammate und --tile-stripe; bei anderen beides weg. */
  function fillStripe(agent) {
    if (agent.kind !== 'teammate') {
      setClass(element, baseClass);
      if (stripe !== null) {
        element.style.removeProperty('--tile-stripe');
        stripe = null;
      }
      return;
    }
    setClass(element, `${baseClass} tile--teammate`);
    const value = `var(${teammateColorVar(agent.color)})`;
    if (stripe !== value) {
      element.style.setProperty('--tile-stripe', value);
      stripe = value;
    }
  }

  /** Dritte Zeile der kompakten Kachel: wartend der Wartegrund, sonst die letzte Aktion; ohne Text keine. */
  function compactLine(agent, text) {
    if (agent.state === 'waiting' && text.attention) {
      return el('span', { className: 'tile__attention' }, tileMark('waiting'), text.attention);
    }
    const line = activityLine(agent);
    return line ? tileLine(line) : null;
  }

  function fill(tile, nowMs, recentCount, { selected = false, callerName = null, startedBy = null } = {}) {
    const agent = tile.agent;
    const caller = typeof callerName === 'string' && callerName !== '' ? callerName : null;
    const origin = !compact && typeof startedBy === 'string' && startedBy !== '' ? startedBy : null;
    current = { tile, recentCount };
    const next = JSON.stringify([agent.id, agent.version, agent.state, recentCount, selected === true, caller,
      tile.inTeam === true, agent.color ?? null, origin]);
    if (next === signature) return false;
    signature = next;

    const text = tileText(tile, nowMs, recentCount);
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

    setAttr(main, 'aria-label', text.label);
    drawTileHead(parts, agent.state, text.name, text.stateWord, text.time);
    const metrics = caller ? metricsLine(agent, undefined, { callerName: caller }) : { text: text.meta, title: text.metaTitle };
    const meta = metaLine(metrics, agent);
    if (compact) {
      drawBody(main, parts.head, [meta, compactLine(agent, text)].filter(Boolean));
      extraLines = 0;
      return true;
    }
    // Branch eines Agenten im eigenen Worktree: eine Zeile unter den Kennzahlen; das Symbol als
    // SVG, „Worktree-Branch“ für Screenreader und im Tooltip.
    const branch = text.branch
      ? el('span', { className: 'tile__branch', attrs: { title: T.tile.worktreeBranch({ branch: text.branch }) } },
        branchIcon(), el('span', { className: 'visually-hidden', text: T.tile.worktreeBranchHidden }), text.branch)
      : null;
    const lines = text.lines.map(tileLine);
    const attention = text.attention ? el('span', { className: 'tile__attention' }, tileMark('waiting'), text.attention) : null;
    const hint = text.hint ? el('span', { className: 'tile__hint', text: text.hint }) : null;
    const started = origin ? el('span', { className: 'tile__origin', text: T.tile.startedBy({ name: origin }) }) : null;
    drawBody(main, parts.head, [meta, started, branch, ...lines, attention, hint].filter(Boolean));
    extraLines = (text.attention ? 1 : 0) + (text.hint ? 1 : 0) + (text.branch ? 1 : 0) + (origin ? 1 : 0);
    return true;
  }

  function tickDuration(nowMs) {
    if (!current || !signature || !isActiveState(current.tile.agent.state)) return;
    setText(parts.time, tileText(current.tile, nowMs, current.recentCount).time);
  }

  return {
    element,
    main,
    get extraLines() { return extraLines; },
    fill,
    tickDuration,
  };
}
