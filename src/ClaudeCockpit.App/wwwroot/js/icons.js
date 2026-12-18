// icons.js – kleine Symbole der Oberfläche als SVG
// Zweck: Das Zeichen ⎇ (U+2387) fehlt den Schriften der Oberfläche (Segoe UI Variable, Cascadia Mono); Chromium nahm
//        ein Ersatzzeichen, das in Statusleiste und git-Liste wie ein winziges „⌐“ aussah. branchIcon() liefert dafür ein Symbol aus fester Form: Stamm mit zwei
//        Knoten und ein abzweigender Ast mit drittem Knoten. Es steht in der Statusleiste (#status-git), im Kopf der
//        git-Liste, auf der Kachel eines Agenten im eigenen Worktree (.tile__branch) und im Kopf der Detailansicht.
// Stand: 2026-12-17

const SVG_NS = 'http://www.w3.org/2000/svg';
// Stamm von Knoten zu Knoten, Ast vom rechten Knoten in einem Bogen zum Stamm (16 × 16).
const BRANCH_LINES = 'M4.5 3.5v9M11.5 4.5v1.25c0 3.25-3.25 3.75-7 4.75';
const BRANCH_NODES = Object.freeze([[4.5, 3.5], [4.5, 12.5], [11.5, 4.5]]);
const NODE_RADIUS = '2';

/** Class des Branch-Symbols (Gestaltung in cockpit.css; Tests und Rauchtests erkennen es daran). */
export const BRANCH_ICON_CLASS = 'branch-icon';

/**
 * Branch-Symbol als SVG (aria-hidden, currentColor).
 * @returns {SVGSVGElement | null} null ohne createElementNS
 */
export function branchIcon() {
  if (typeof document === 'undefined' || typeof document.createElementNS !== 'function') return null;
  const svg = document.createElementNS(SVG_NS, 'svg');
  svg.setAttribute('class', BRANCH_ICON_CLASS);
  svg.setAttribute('viewBox', '0 0 16 16');
  svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('focusable', 'false');
  const lines = document.createElementNS(SVG_NS, 'path');
  lines.setAttribute('d', BRANCH_LINES);
  lines.setAttribute('fill', 'none');
  lines.setAttribute('stroke', 'currentColor');
  lines.setAttribute('stroke-width', '1.5');
  lines.setAttribute('stroke-linecap', 'round');
  svg.append(lines);
  for (const [cx, cy] of BRANCH_NODES) {
    const node = document.createElementNS(SVG_NS, 'circle');
    node.setAttribute('cx', String(cx));
    node.setAttribute('cy', String(cy));
    node.setAttribute('r', NODE_RADIUS);
    node.setAttribute('fill', 'currentColor');
    svg.append(node);
  }
  return svg;
}

/** Die eine Tabelle der Symbole des Cockpits (Name → Zeichen der Symbolschrift, nur als Escape-Folge). */
export const ICONS = Object.freeze({
  running: '\uE895', waiting: '\uEA8F', idle: '\uE708', done: '\uE930', error: '\uEA39', ended: '\uE71A',
  unknown: '\uE9CE', check: '\uE73E', pending: '\uE823', warn: '\uE7BA', info: '\uE946', mic: '\uE720',
  record: '\uE7C8', chevronDown: '\uE70D', chevronRight: '\uE76C', chevronLeft: '\uE76B', chevronUp: '\uE70E',
  search: '\uE721', sidebar: '\uE90D', tasks: '\uE916', archive: '\uE8F1', agentWindow: '\uECA5',
  central: '\uE80F', release: '\uE78B', reframe: '\uE944', settings: '\uE713', terminal: '\uE756',
  markdown: '\uE8A5', text: '\uE7C3', program: '\uE943', usage: '\uEC4A', close: '\uE711', agents: '\uE99A',
  folder: '\uE8B7', message: '\uE8BD', artifact: '\uE8A1', team: '\uE902', background: '\uE81E',
  back: '\uE72B', history: '\uE81C', changed: '\uE70F', copy: '\uE8C8', play: '\uE768', more: '\uE712',
  refresh: '\uE72C', external: '\uE8A7', prompt: '\uE77B', tool: '\uE90F', send: '\uE724', reply: '\uE8CA',
  forward: '\uE89C', mail: '\uE715', workflow: '\uE9D5', flag: '\uE7C1', lock: '\uE72E', attach: '\uE723',
  sent: '\uEA3A', added: '\uE710', deleted: '\uE74D', renamed: '\uE8AC', typechange: '\uE8AB', artifactDoc: '\uE70B',
  read: '\uE890', linked: '\uE71B', all: '\uE8A9',
  lightbulb: '\uE82F',
  sessionSwitch: '\uE8EE',
  pause: '\uE769', budget: '\uE8C7', calendar: '\uE787', unlock: '\uE785', explorer: '\uE838', editor: '\uE8E5',
  update: '\uE74A',
});

const ICON_SIZES = Object.freeze(['small', 'head', 'large']);

/**
 * Symbol aus ICONS als <span class="wb-icon" aria-hidden="true">.
 * @param {string} name Name in ICONS
 * @param {{ size?: 'small' | 'head' | 'large', spin?: boolean }} [options] spin nur mit „running“
 * @returns {HTMLSpanElement | null} null ohne document.createElement
 * @throws bei unbekanntem Namen, unbekannter Größe oder spin ohne „running“
 */
export function icon(name, { size, spin } = {}) {
  if (!Object.prototype.hasOwnProperty.call(ICONS, name)) throw new Error(`Unbekanntes Symbol: ${name}`);
  if (size !== undefined && !ICON_SIZES.includes(size)) throw new Error(`Unbekannte Symbolgröße: ${size}`); // de: Programmierfehler
  if (spin && name !== 'running') throw new Error('Nur „running“ dreht sich'); // de: Programmierfehler
  if (typeof document === 'undefined' || typeof document.createElement !== 'function') return null;
  const span = document.createElement('span');
  let cls = 'wb-icon';
  if (size) cls += ` wb-icon--${size}`;
  if (spin) cls += ' wb-icon--spin';
  span.className = cls;
  span.setAttribute('aria-hidden', 'true');
  span.textContent = ICONS[name];
  return span;
}

const drawn = new WeakMap();

/**
 * Setzt das Symbol `name` in den Platz `node` (z. B. .status-symbol), baut es nur bei einer Änderung neu; `name` null leert den
 * Platz. Ohne DOM (Schein-Knoten in Tests) steht das Zeichen als Text.
 * @param {Element | null} node
 * @param {string | null} name Name in ICONS oder null
 * @param {{ size?: 'small' | 'head' | 'large', spin?: boolean }} [options]
 */
export function setIcon(node, name, options = {}) {
  if (!node) return;
  const key = name === null ? '' : `${name}|${options.size ?? ''}|${options.spin === true}`;
  if (drawn.get(node) === key) return;
  drawn.set(node, key);
  if (name === null) {
    if (typeof node.replaceChildren === 'function') node.replaceChildren();
    else node.textContent = '';
    return;
  }
  const glyph = icon(name, options);
  if (glyph !== null && typeof node.replaceChildren === 'function') node.replaceChildren(glyph);
  else node.textContent = ICONS[name];
}
