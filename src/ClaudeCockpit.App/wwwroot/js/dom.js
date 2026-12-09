// dom.js – kleine DOM-Hilfe für die Seitenleiste und alles, was Texte aus Claudes Daten zeigt
// Stand: 2026-11-29

/**
 * @param {string} tag
 * @param {{ className?: string, text?: string, attrs?: Record<string, string>,
 *           dataset?: Record<string, string>, on?: Record<string, (event: Event) => void> }} [options]
 * @param {...(Node | string | number | null | undefined | false)} children
 */
export function el(tag, options, ...children) {
  const { className, text, attrs, dataset, on } = options ?? {};
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined && text !== null) node.textContent = String(text);
  if (attrs) for (const [name, value] of Object.entries(attrs)) node.setAttribute(name, String(value));
  if (dataset) for (const [name, value] of Object.entries(dataset)) node.dataset[name] = String(value);
  if (on) for (const [type, handler] of Object.entries(on)) node.addEventListener(type, handler);
  for (const child of children) {
    if (child === null || child === undefined || child === false) continue;
    node.append(typeof child === 'object' ? child : document.createTextNode(String(child)));
  }
  return node;
}

/**
 * Betätigen eines Knopfs: handler(ev) beim Klick (Maus; die Leertaste klickt im Browser
 * erst beim Loslassen) und beim ersten keydown der Eingabetaste – dort ohne den Klick des Browsers, der sonst schon beim
 * Drücken und bei jeder Wiederholung käme. So bekommt der Aufrufer das keydown und legt den Fokus erst nach dem
 * Loslassen ins Terminal (focusAfter, cockpit-keys.js). Wiederholungen nimmt der Knopf ohne Wirkung; Strg, Alt, die
 * Windows-Taste und eine IME-Komposition lassen die Eingabetaste unberührt (der Browser klickt dann auch nicht).
 * @param {HTMLElement} button
 * @param {(event: Event) => void} handler
 */
export function onPress(button, handler) {
  button.addEventListener('click', ev => handler(ev));
  button.addEventListener('keydown', ev => {
    if (ev.key !== 'Enter' || ev.ctrlKey || ev.altKey || ev.metaKey || ev.isComposing) return;
    ev.preventDefault();
    if (!ev.repeat) handler(ev);
  });
}

/**
 * Wiederholungen einer gehaltenen Eingabetaste nehmen der Knopf ohne Wirkung: der Browser klickt auf
 * einem Knopf bei jedem wiederholten keydown. Das erste Drücken bleibt unberührt (Klick wie bisher), ebenso Maus und Leertaste.
 * Für Knöpfe, die nur auf `click` hören und den Fokus von einem anderen Knopf geerbt haben, der noch gedrückt ist.
 * @param {HTMLElement} button
 */
export function ignoreHeldEnter(button) {
  button.addEventListener('keydown', ev => {
    if (ev.key === 'Enter' && ev.repeat) ev.preventDefault();
  });
}

/**
 * Zerlegt einen Namen oder Pfad an seinen Trennstellen in Stücke: nach `/`, `\`, `.`, `-` und `_`, der Trenner bleibt am
 * Ende des Stücks. Leer → [].
 */
export function splitForWrap(text) {
  return typeof text === 'string' && text !== '' ? text.match(/[^/\\._-]*[/\\._-]|[^/\\._-]+/g) ?? [] : [];
}

/** Hängt `text` als Text-Knoten an `parent`, zwischen den Stücken von splitForWrap ein `<wbr>` (Umbruchstelle ohne Trennzeichen). */
export function appendBreakable(parent, text) {
  splitForWrap(text).forEach((piece, i) => {
    if (i > 0) parent.append(document.createElement('wbr'));
    parent.append(document.createTextNode(piece));
  });
}

/**
 * Stellt eine Radiogruppe ein: aria-checked je Knopf und genau eine Haltestelle (rollender tabindex) – die gewählte, ohne Wahl
 * (checked < 0) die erste.
 */
export function syncRadios(buttons, checked) {
  const stop = checked >= 0 && checked < buttons.length ? checked : 0;
  buttons.forEach((button, at) => {
    setAttr(button, 'aria-checked', at === checked ? 'true' : 'false');
    setAttr(button, 'tabindex', at === stop ? '0' : '-1');
  });
}

/**
 * Tasten einer Radiogruppe: →/↓ nächste, ←/↑ vorige Stellung, Pos1 erste, Ende letzte (ohne Umlauf, ohne Zusatztaste). Die
 * Wahl geschieht beim Bewegen: choose(index), danach geht der Fokus auf den gewählten Knopf.
 */
export function bindRadioKeys(buttons, choose) {
  buttons.forEach((button, at) => button.addEventListener('keydown', ev => {
    if (ev.ctrlKey || ev.altKey || ev.metaKey || ev.shiftKey || ev.isComposing) return;
    let next;
    if (ev.key === 'ArrowRight' || ev.key === 'ArrowDown') next = Math.min(buttons.length - 1, at + 1);
    else if (ev.key === 'ArrowLeft' || ev.key === 'ArrowUp') next = Math.max(0, at - 1);
    else if (ev.key === 'Home') next = 0;
    else if (ev.key === 'End') next = buttons.length - 1;
    else return;
    ev.preventDefault();
    choose(next);
    buttons[next].focus({ preventScroll: true });
  }));
}

/** Schreibt den Text nur bei Änderung (kein unnötiges Neuzeichnen, Auswahl bleibt erhalten). */
export function setText(node, text) {
  const value = text === undefined || text === null ? '' : String(text);
  if (node.textContent !== value) node.textContent = value;
}

/** Setzt ein Attribut nur bei Änderung. */
export function setAttr(node, name, value) {
  if (node.getAttribute(name) !== value) node.setAttribute(name, value);
}

/** Entfernt ein Attribut nur, wenn es vorhanden ist. */
export function dropAttr(node, name) {
  if (node.getAttribute(name) !== null) node.removeAttribute(name);
}

/** Setzt ein data-Attribut nur bei Änderung. */
export function setData(node, name, value) {
  if (node.dataset[name] !== value) node.dataset[name] = value;
}

/** Setzt className nur bei Änderung. */
export function setClass(node, value) {
  if (node.className !== value) node.className = value;
}

/** Setzt hidden nur bei Änderung. */
export function setHidden(node, value) {
  if (node.hidden !== value) node.hidden = value;
}

/**
 * Liegt `node` in einem anderen sichtbaren Dialog (aria-modal="true", nicht hidden) als `ownRoot`? Die Fokusfallen
 * gestapelter Dialoge (editor-choice.js, close-background.js) holen den Fokus dann nicht zurück: sonst
 * riefen sie sich im focusin gegenseitig. Läuft von `node` aufwärts, braucht also kein querySelectorAll.
 */
export function inOtherModal(node, ownRoot) {
  for (let n = node; n; n = n.parentNode) {
    if (n === ownRoot) return false;
    if (typeof n.getAttribute === 'function' && n.getAttribute('aria-modal') === 'true' && !n.hidden) return true;
  }
  return false;
}

/** Nächster Schlüssel für ↓/↑ (ohne Umlauf), Pos1, Ende; unbekannter aktueller → erster; andere Taste oder leere Liste → null. */
export function moveFocus(keys, currentKey, key) {
  if (!Array.isArray(keys) || keys.length === 0) return null;
  const at = keys.indexOf(currentKey);
  switch (key) {
    case 'ArrowDown': return at < 0 ? keys[0] : keys[Math.min(at + 1, keys.length - 1)];
    case 'ArrowUp': return at < 0 ? keys[0] : keys[Math.max(at - 1, 0)];
    case 'Home': return keys[0];
    case 'End': return keys[keys.length - 1];
    default: return null;
  }
}

/**
 * Bringt `nodes` in dieser Reihenfolge in `parent`. Fremde Kinder (z. B. feste Texte oder Elemente, die gleich in einen
 * anderen Behälter wandern) werden übersprungen; verschoben wird nur, was nicht an seiner Stelle steht.
 */
export function placeInOrder(parent, nodes) {
  const wanted = new Set(nodes);
  let ref = parent.firstChild;
  for (const node of nodes) {
    while (ref && ref !== node && !wanted.has(ref)) ref = ref.nextSibling;
    if (ref === node) {
      ref = ref.nextSibling;
      continue;
    }
    parent.insertBefore(node, ref);
  }
}

const SCROLL_MODES = new Set(['start', 'center', 'nearest']);

/** Endliche Zahl, sonst 0 (Elemente ohne Layout-Box, Schein-DOMs der Tests). */
function finite(value) {
  return Number.isFinite(value) ? value : 0;
}

/**
 * Neue Bildlaufposition auf einer Achse wie „scroll an element into view“ (CSSOM View) für start, center und nearest.
 * current = scrollTop bzw. scrollLeft; portStart, portSize = sichtbarer Bereich des Behälters; start, size = Knoten –
 * alles in Bildschirmkoordinaten.
 */
function alignScroll(current, portStart, portSize, start, size, mode) {
  const delta = start - portStart;
  if (mode === 'start') return current + delta;
  if (mode === 'center') return current + delta - (portSize - size) / 2;
  const before = start < portStart;
  const after = start + size > portStart + portSize;
  if (before === after) return current; // ganz zu sehen oder über beide Ränder hinaus: bleibt
  // Oben heraus und kleiner bzw. unten heraus und größer: Oberkante an den Rand; sonst Unterkante an den Rand.
  return before !== (size > portSize) ? current + delta : current + delta - (portSize - size);
}

/**
 * Hat `node` eine Layout-Box? Ohne (display: none, auch über einen verborgenen Vorfahren) liefert getClientRects nichts
 * und getBoundingClientRect lauter Nullen; scrollIntoView rollt dann nicht (CSSOM View). Schein-DOMs ohne getClientRects:
 * Breite und Höhe 0 gilt als keine Box.
 */
function hasBox(node, rect) {
  if (typeof node.getClientRects === 'function') return node.getClientRects().length > 0;
  return finite(rect.right) - finite(rect.left) !== 0 || finite(rect.bottom) - finite(rect.top) !== 0;
}

/** Setzt scrollTop bzw. scrollLeft von `current` auf `target`, begrenzt auf 0 … `max`; schreibt nur bei Änderung. */
function setScroll(container, key, current, target, max) {
  if (target === current) return; // nichts zu rollen: auch nicht nachträglich begrenzen
  const value = Math.min(Math.max(0, target), Math.max(0, max));
  if (value !== current) container[key] = value;
}

/**
 * Rollt `node` in seinem Rollbehälter `container` in Sicht – nur diesen einen Behälter (scrollTop, scrollLeft), nie das
 * Dokument und nie weitere Vorfahren: scrollIntoView reichte, was der Behälter an seinem Ende
 * nicht schaffte, ans Dokument weiter, und html, body { overflow: hidden } hält nur den Nutzer ab – der Kopf der
 * Agentenseite rückte aus dem Bild. Ausrichtung wie scrollIntoView (block 'start', inline 'nearest' ohne Angabe);
 * eine andere Angabe (auch null) lässt die Achse stehen. Der Wert bleibt in 0 … scrollHeight − clientHeight. Ein Knoten
 * ohne Layout-Box (verborgen) rollt nichts, wie bei scrollIntoView.
 * @param {HTMLElement | null} container der Rollbehälter, in dem `node` liegt (Rand oben/links über clientTop/clientLeft)
 * @param {HTMLElement | null} node
 * @param {{ block?: 'start' | 'center' | 'nearest' | null, inline?: 'start' | 'center' | 'nearest' | null }} [options]
 * @returns {boolean} false ohne Behälter oder Knoten, ohne getBoundingClientRect, wenn `node` nicht darin liegt oder
 *   keine Layout-Box hat
 */
export function scrollWithin(container, node, { block = 'start', inline = 'nearest', margin = 0 } = {}) {
  if (!container || !node || typeof container.getBoundingClientRect !== 'function'
    || typeof node.getBoundingClientRect !== 'function') return false;
  if (typeof container.contains === 'function' && !container.contains(node)) return false;
  const rect = node.getBoundingClientRect();
  if (!hasBox(node, rect)) return false;
  const box = container.getBoundingClientRect();
  const m = Number.isFinite(margin) && margin > 0 ? margin : 0; // Abstand zum Rand (Fokusring); 0 wie vorher
  if (SCROLL_MODES.has(block)) {
    const current = finite(container.scrollTop);
    const height = finite(container.clientHeight);
    const top = finite(rect.top) - m;
    setScroll(container, 'scrollTop', current, alignScroll(current, finite(box.top) + finite(container.clientTop), height,
      top, finite(rect.bottom) + m - top, block), finite(container.scrollHeight) - height);
  }
  if (SCROLL_MODES.has(inline)) {
    const current = finite(container.scrollLeft);
    const width = finite(container.clientWidth);
    const left = finite(rect.left) - m;
    setScroll(container, 'scrollLeft', current, alignScroll(current, finite(box.left) + finite(container.clientLeft), width,
      left, finite(rect.right) + m - left, inline), finite(container.scrollWidth) - width);
  }
  return true;
}
