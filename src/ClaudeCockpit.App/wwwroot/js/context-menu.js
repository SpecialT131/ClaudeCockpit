// context-menu.js – Menü-Baustein der Seite für das Kontextmenü an Dateizeilen und das Einstellungsmenü „⚙“
// Zweck: zeichnet und bedient ein Menü der Seite (role="menu", gestaltet wie die Auswahl des Schalters #model-picker,
//        cockpit.css .context-menu). Die Listen liefern die Einträge (file-menu.js), attachListMenu verbindet eine Liste
//        mit Maus und Tastatur, createMenuHold hält ihre Anordnung, solange das Menü offen ist. Rein und testbar:
//        menuStep, isMenuKey, placeMenu, createMenuHold.
// Stand: 2026-11-27

import { dropAttr, el, onPress, setAttr, setHidden } from './dom.js';
import { windowKeyAction } from './cockpit-keys.js';
import { ICONS, icon } from './icons.js';

/** Mindestabstand des Menüs zum Fensterrand in px. */
export const MENU_EDGE = 8;

/** Haken der Einträge mit Häkchen, wenn keine Option checkMark gesetzt ist: das Symbol „check“ aus ICONS (Tests vergleichen die Konstante). */
export const DEFAULT_CHECK_MARK = ICONS.check;

/** Klassen der Wurzel, wenn keine Option className gesetzt ist: Glas der Werkbank. */
export const DEFAULT_MENU_CLASS = 'wb-glass';

const NAV_KEYS = new Set(['ArrowDown', 'ArrowUp', 'Home', 'End']);

/**
 * Nächster Eintrag für ↓/↑ (rundum), Pos1, Ende.
 * @param {number} count Zahl der Einträge
 * @param {number} index aktueller Eintrag (< 0: keiner)
 * @param {string} key KeyboardEvent.key
 * @returns {number | null} null bei anderer Taste oder ohne Einträge
 */
export function menuStep(count, index, key) {
  if (!(count > 0)) return null;
  switch (key) {
    case 'ArrowDown': return index < 0 ? 0 : (index + 1) % count;
    case 'ArrowUp': return index < 0 ? count - 1 : (index - 1 + count) % count;
    case 'Home': return 0;
    case 'End': return count - 1;
    default: return null;
  }
}

/**
 * Taste, die ein Kontextmenü öffnet: Kontextmenütaste ohne Zusatztaste oder F10 nur mit Umschalt; nie während einer
 * IME-Komposition. Wiederholungen zählen (der Aufrufer öffnet nur beim ersten Drücken).
 * @param {KeyboardEvent | null | undefined} ev
 */
export function isMenuKey(ev) {
  if (!ev || ev.isComposing || ev.ctrlKey || ev.altKey || ev.metaKey) return false;
  if (ev.key === 'ContextMenu') return !ev.shiftKey;
  if (ev.key === 'F10') return ev.shiftKey === true;
  return false;
}

/** Wert in [edge, max]; passt das Menü nicht ins Fenster (max < edge), an den Rand. */
const clamp = (value, max, edge) => (max < edge ? edge : Math.min(Math.max(value, edge), max));

/**
 * Lage des Menüs im Fenster.
 * @param {{ point?: { x: number, y: number } | null, anchor?: { left: number, top: number, right: number,
 *           bottom: number } | null, size: { w: number, h: number }, view: { w: number, h: number }, edge?: number }} args
 *        point: am Punkt, ohne Platz rechts bzw. unten um Breite bzw. Höhe zurück; sonst an anchor: links bündig,
 *        darunter, wenn Platz ist, sonst darüber. Danach beide Werte in [edge, view − size − edge]; zu groß → edge.
 * @returns {{ left: number, top: number }}
 */
export function placeMenu({ point = null, anchor = null, size, view, edge = MENU_EDGE }) {
  const w = size.w;
  const h = size.h;
  let left;
  let top;
  if (point) {
    left = point.x + w > view.w - edge ? point.x - w : point.x;
    top = point.y + h > view.h - edge ? point.y - h : point.y;
  } else {
    const a = anchor ?? { left: edge, top: edge, right: edge, bottom: edge };
    left = a.left;
    top = a.bottom + h <= view.h - edge ? a.bottom : a.top - h;
  }
  return {
    left: Math.round(clamp(left, view.w - w - edge, edge)),
    top: Math.round(clamp(top, view.h - h - edge, edge)),
  };
}

/** Kennung einer Taste für die Sperre: code, ohne code der key. */
const keyId = ev => (ev && (ev.code || ev.key)) || '';

/** Hat das Element Boxen (eingehängt, nicht unter hidden)? */
const visible = node => typeof node.getClientRects !== 'function' || node.getClientRects().length > 0;

/**
 * @param {{ id: string, label: string, doc?: Document, win?: Window, canRestore?: (element: Element) => boolean,
 *           onClosed?: (trigger?: Event | null) => void, overlays?: { track: Function, changed: Function } | null }} options
 */
export function createContextMenu({
  id, label, doc = globalThis.document, win = globalThis, canRestore, onClosed, overlays = null, className = DEFAULT_MENU_CLASS, checkMark = null,
  symbolClass = '',
} = {}) {
  const root = el('div', {
    className: typeof className === 'string' && className.trim() !== '' ? `context-menu ${className.trim()}` : 'context-menu',
    attrs: { id, role: 'menu', 'aria-label': label, tabindex: '-1' },
    dataset: { pointerFocus: 'take' },
  });
  root.hidden = true;
  doc.body.append(root);
  // Stufe B: offen und Lage für das Register der Überdeckung (die Anzeige claude.ai blendet sich darunter aus).
  if (overlays) overlays.track(() => state !== null, () => root.getBoundingClientRect());

  /** Offenes Menü: { anchor, opener, restore, fallback, onHidden, onChoose } oder null. */
  let state = null;
  /** code der Taste, deren keyup noch aussteht (Kontextmenütaste, F10), oder null. */
  let held = null;
  /** code der Taste, die das Menü geschlossen hat (Esc, Tab, Enter), bis zu ihrem keyup, oder null. */
  let closing = null;
  /** letztes keydown im offenen Menü bis zu seinem keyup (vergessen bei blur, Öffnen, Schließen). */
  let pressed = null;
  /** Knöpfe der Einträge in Reihenfolge (↑/↓). */
  let buttons = [];

  /**
   * Platz des Hakens (Spalte, hält ihren Platz): Mit der Option checkMark (die Zentrale) trägt jeder Eintrag mit Auswahl das Zeichen als
   * Text wie bisher (die Fläche blendet es aus); ohne sie steht das Symbol „check“ aus ICONS (12 px, ein eigenes Element) nur am
   * gewählten Eintrag, sonst bleibt der Haken leer. Ein Eintrag ohne Auswahl trägt einen leeren Haken.
   */
  function checkNode(choice, checked) {
    const node = el('span', { className: 'context-menu__check', attrs: { 'aria-hidden': 'true' } });
    if (!choice) return node;
    if (typeof checkMark === 'string') {
      node.textContent = checkMark;
      return node;
    }
    if (!checked) return node;
    const glyph = icon('check', { size: 'small' });
    if (glyph) node.append(glyph);
    else node.textContent = DEFAULT_CHECK_MARK;
    return node;
  }

  /** Baut die Einträge aus fester Vorlage; Rückgabe: der Eintrag, der beim Öffnen den Fokus bekommt. */
  function build(items) {
    const nodes = [];
    buttons = [];
    let preferred = null;
    let checks = false;
    let symbols = false;
    const notes = [];
    for (const item of items) {
      if (!item) continue;
      if (item.kind === 'note') {
        const noteId = `${id}-note-${notes.length + 1}`;
        notes.push(noteId);
        nodes.push(el('div', { className: 'context-menu__note', attrs: { role: 'presentation', id: noteId }, text: item.label }));
        continue;
      }
      if (item.kind === 'separator') {
        nodes.push(el('div', { className: 'context-menu__separator', attrs: { role: 'separator' } }));
        continue;
      }
      if (item.kind === 'heading') {
        nodes.push(el('div', { className: 'context-menu__heading', attrs: { role: 'presentation' }, text: item.label }));
        continue;
      }
      const radio = item.kind === 'radio';
      const check = item.kind === 'check';
      if (radio || check) checks = true;
      const role = radio ? 'menuitemradio' : (check ? 'menuitemcheckbox' : 'menuitem');
      const attrs = { type: 'button', role, tabindex: '-1' };
      if (radio || check) attrs['aria-checked'] = item.checked === true ? 'true' : 'false';
      if (item.disabled === true) attrs['aria-disabled'] = 'true';
      if (typeof item.shortcut === 'string' && item.shortcut !== '') attrs['aria-keyshortcuts'] = item.shortcut;
      // optionaler Tooltip; Text nur als Attributwert, auch für Bildschirmleser (aria-description).
      if (typeof item.title === 'string' && item.title !== '') {
        attrs.title = item.title;
        attrs['aria-description'] = item.title;
      }
      const hint = typeof item.hint === 'string' && item.hint !== ''
        ? el('span', { className: 'context-menu__key', attrs: { 'aria-hidden': 'true' }, text: item.hint })
        : null;
      const hasSymbol = typeof item.symbol === 'string' && item.symbol !== '';
      if (hasSymbol) symbols = true;
      const symbolNode = hasSymbol
        ? el('span', { className: ['context-menu__symbol', symbolClass, item.symbolClass].filter(c => typeof c === 'string' && c.trim() !== '').join(' '),
          attrs: { 'aria-hidden': 'true' }, text: item.symbol })
        : null;
      const button = el('button', { className: 'context-menu__item', attrs },
        checkNode(radio || check, item.checked === true),
        symbolNode, el('span', { className: 'context-menu__label', text: item.label }), hint);
      const itemId = item.id;
      const locked = item.disabled === true;
      onPress(button, ev => {
        if (!locked) choose(itemId, ev);
      });
      if (radio && item.checked === true && preferred === null) preferred = button;
      buttons.push(button);
      nodes.push(button);
    }
    root.replaceChildren(...nodes);
    setAttr(root, 'data-checks', checks ? 'true' : 'false');
    setAttr(root, 'data-symbols', symbols ? 'true' : 'false');
    if (notes.length > 0) setAttr(root, 'aria-describedby', notes.join(' '));
    else dropAttr(root, 'aria-describedby');
    return preferred ?? buttons[0] ?? null;
  }

  /** Zeigen, messen, im Fenster halten. */
  function place(point) {
    root.style.left = '0px';
    root.style.top = '0px';
    setHidden(root, false);
    const anchor = state.anchor && typeof state.anchor.getBoundingClientRect === 'function'
      ? state.anchor.getBoundingClientRect()
      : null;
    const at = placeMenu({
      point: point ?? null,
      anchor,
      size: { w: root.offsetWidth, h: root.offsetHeight },
      view: { w: doc.documentElement.clientWidth, h: doc.documentElement.clientHeight },
    });
    root.style.left = `${at.left}px`;
    root.style.top = `${at.top}px`;
  }

  function open(spec) {
    if (!spec || !Array.isArray(spec.items)) return false;
    if (spec.via === 'pointer' && held !== null) return false;
    if (!spec.items.some(item => item && item.kind !== 'separator' && item.kind !== 'heading' && item.kind !== 'note')) return false;
    if (state) finish(null, false);
    pressed = null;
    const first = build(spec.items);
    setAttr(root, 'aria-label', typeof spec.label === 'string' && spec.label !== '' ? spec.label : label);
    state = {
      anchor: spec.anchor ?? null,
      opener: spec.opener ?? null,
      restore: spec.restore ?? null,
      fallback: typeof spec.fallback === 'function' ? spec.fallback : null,
      onHidden: typeof spec.onHidden === 'function' ? spec.onHidden : null,
      onChoose: typeof spec.onChoose === 'function' ? spec.onChoose : null,
    };
    if (spec.key && isMenuKey(spec.key)) held = keyId(spec.key);
    if (state.anchor) setAttr(state.anchor, 'data-menu-open', 'true');
    if (state.opener) setAttr(state.opener, 'aria-expanded', 'true');
    place(spec.point);
    (first ?? root).focus({ preventScroll: true });
    if (overlays) overlays.changed();
    return true;
  }

  /**
   * Fokus nach dem Schließen; nur aufgerufen, wenn er im Menü lag. inactive (blur, Fenster inaktiv): wie
   * sonst auf ein erlaubtes Element der Seite (restore, fallback der Liste), aber nie onClosed – main.js legte den Fokus
   * sonst ins Terminal, während der Nutzer in einem anderen Fenster ist; er bleibt dann im verborgenen Menü, und beim
   * Aktivieren (Nachricht focus, focusIsNowhere) legt main.js ihn in die aktive Ansicht.
   */
  function giveBack(closedState, trigger, inactive) {
    const toView = () => {
      if (onClosed && !inactive) onClosed(trigger);
    };
    const back = closedState.restore;
    const real = !!back && back !== doc.body && back !== doc.documentElement;
    if (real && back.isConnected !== false && !root.contains(back) && visible(back)) {
      if (!canRestore || canRestore(back) !== false) {
        back.focus({ preventScroll: true });
        if (doc.activeElement === back) return;
      }
      toView();
      return;
    }
    if (real && closedState.fallback) {
      closedState.fallback();
      return;
    }
    toView();
  }

  /**
   * Schließt; mit refocus und Fokus im Menü nach der Regel zurück (inactive: ohne onClosed, giveBack). Rückgabe: der
   * geschlossene Zustand oder null.
   */
  function finish(trigger, refocus, inactive = false) {
    if (!state) return null;
    const closed = state;
    state = null;
    pressed = null;
    // Schließt eine Taste das Menü, verschluckt der Baustein ihre Wiederholungen bis zum keyup (Empfänger unten).
    closing = trigger && trigger.type === 'keydown' ? keyId(trigger) : null;
    const inside = root.contains(doc.activeElement);
    setHidden(root, true);
    if (overlays) overlays.changed();
    if (closed.anchor) dropAttr(closed.anchor, 'data-menu-open');
    if (closed.opener) setAttr(closed.opener, 'aria-expanded', 'false');
    if (refocus && inside) giveBack(closed, trigger, inactive);
    // die Liste darf jetzt neu ordnen.
    if (closed.onHidden) closed.onHidden();
    return closed;
  }

  /** erst zu und Fokus zurück, dann die Aktion. */
  function choose(itemId, trigger) {
    if (!state) return;
    const closed = finish(trigger, true);
    if (closed && closed.onChoose) closed.onChoose(itemId, trigger);
  }

  // ---------- Ereignisse ----------

  root.addEventListener('keydown', ev => {
    if (!state || ev.isComposing) return;
    if (windowKeyAction(ev) === 'close') return; // Alt+F4: das Fenster schließt wie sonst
    pressed = ev; // Auslöser, wenn closeIfDetached das Menü schließt, solange die Taste gehalten wird
    if (isMenuKey(ev)) {
      // Im offenen Menü tut die Taste nichts; ihr keyup wird verhindert, sonst käme danach ein contextmenu.
      ev.preventDefault();
      ev.stopPropagation();
      if (!ev.repeat) held = keyId(ev);
      return;
    }
    if (ev.ctrlKey || ev.altKey || ev.metaKey) return;
    if ((ev.key === 'Escape' && !ev.shiftKey) || ev.key === 'Tab') {
      ev.preventDefault();
      ev.stopPropagation();
      finish(ev, true);
      return;
    }
    if (ev.shiftKey || !NAV_KEYS.has(ev.key)) return;
    const next = menuStep(buttons.length, buttons.indexOf(doc.activeElement), ev.key);
    if (next === null) return;
    ev.preventDefault();
    ev.stopPropagation();
    buttons[next].focus({ preventScroll: true });
  });

  // Ein contextmenu im Menü (Rechtsklick, Kontextmenütaste) tut nichts – auch kein Menü des Browsers.
  root.addEventListener('contextmenu', ev => ev.preventDefault());

  if (typeof doc.addEventListener === 'function') {
    // Druck daneben (Erfassung, vor dem Fokuswechsel des Browsers): zu, Fokus zurück; der Druck wirkt danach. Ein Druck
    // auf den opener lässt das Menü offen – dessen Klick entscheidet.
    doc.addEventListener('pointerdown', ev => {
      if (!state || root.contains(ev.target) || (state.opener && state.opener.contains(ev.target))) return;
      finish(null, true);
    }, true);
    // Fokus außerhalb (Kürzel, anderer Code): zu, ohne ihn zu bewegen.
    doc.addEventListener('focusin', ev => {
      if (!state || root.contains(ev.target)) return;
      finish(null, false);
    });
    // Wiederholungen der Taste, die das Menü geschlossen hat, gehen nirgends hin (Erfassung am Dokument, vor
    // jedem anderen Empfänger) – sonst schlössen sie nach der Rückgabe an die Zeile auch Schublade oder Detailansicht. Ein
    // neues Drücken (ohne Wiederholung) beendet das, falls das keyup das Dokument nicht erreicht hat (Rahmen der Vorschau).
    doc.addEventListener('keydown', ev => {
      if (closing === null) return;
      if (ev.repeat && keyId(ev) === closing) {
        ev.preventDefault();
        ev.stopPropagation();
        return;
      }
      if (!ev.repeat) closing = null;
    }, true);
    // das keyup der öffnenden Taste verhindern (dann schickt Chromium kein contextmenu), danach ist die Sperre frei.
    // Das keyup der schließenden Taste bleibt unberührt; mit ihm endet das Verschlucken.
    doc.addEventListener('keyup', ev => {
      if (closing !== null && keyId(ev) === closing) closing = null;
      if (pressed !== null && keyId(ev) === keyId(pressed)) pressed = null;
      if (held === null || keyId(ev) !== held) return;
      ev.preventDefault();
      held = null;
    }, true);
  }
  if (win && typeof win.addEventListener === 'function') {
    win.addEventListener('resize', () => finish(null, true));
    win.addEventListener('blur', () => {
      held = null;
      pressed = null;
      const intoFrame = typeof doc.hasFocus === 'function' && doc.hasFocus() === true;
      finish(null, !intoFrame, true);
      closing = null;
    });
  }

  return {
    open,
    /** Schließt das Menü; trigger wie bei onClosed (lag der Fokus im Menü, geht er nach der Regel zurück). */
    close(trigger) {
      finish(trigger ?? null, true);
    },
    /**
     * Schließt, wenn der Anker verschwunden oder verborgen ist; refocus: false ohne Fokusregel. Wird dabei eine Taste im
     * Menü gehalten, ist ihr letztes keydown der Auslöser: Fokus ins Terminal erst nach dem Loslassen (onClosed),
     * Wiederholungen bis zum keyup verschluckt – auch mit refocus: false.
     */
    closeIfDetached({ refocus = true } = {}) {
      if (!state) return;
      const anchor = state.anchor;
      if (!anchor || (anchor.isConnected !== false && visible(anchor))) return;
      finish(pressed, refocus);
    },
    isOpen: () => state !== null,
    contains: node => root.contains(node),
    /** das letzte keydown im offenen Menü, solange seine Taste gehalten wird, sonst null. */
    pressedKey: () => pressed,
  };
}

/**
 * Hält die Anordnung einer Liste, solange das Kontextmenü an einer ihrer Zeilen offen ist. Rein (ohne DOM).
 * Invarianten: Die Kennung des neuen Öffnens steht vor open (schließt open dabei ein früheres Menü, gibt dessen onHidden
 * nicht zwischendurch frei); ein spätes onHidden eines früheren Öffnens zählt nicht; öffnet open nicht, hält ein vorher offenes Menü dieser Liste weiter. pointerleave ordnet nur neu, wenn !held().
 * @param {() => void} onReleased das Menü dieser Liste ist zu – die Liste ordnet neu wie nach pointerleave (unter der Maus
 *        erst beim Verlassen)
 * @returns {{ held: () => boolean, show: (spec: object, open: (spec: object) => boolean) => boolean }} show ruft
 *          open(spec + onHidden) (fileMenu.show der Liste) und gibt dessen Ergebnis zurück
 */
export function createMenuHold(onReleased) {
  let current = null; // Kennung des offenen Menüs an einer Zeile dieser Liste, sonst null
  return {
    held: () => current !== null,
    show(spec, open) {
      const token = {};
      const previous = current;
      current = token;
      const opened = open(Object.assign({}, spec, {
        onHidden: () => {
          if (current !== token) return;
          current = null;
          onReleased();
        },
      }));
      if (opened === false && current === token) current = previous;
      return opened;
    },
  };
}

/**
 * Verbindet eine Liste mit dem Menü.
 * @param {HTMLElement} root Wurzel der Liste
 * @param {{ find: (target: EventTarget | null) => ({ row: object, anchor: Element } | null),
 *           show: (found: { row: object, anchor: Element }, place: { via: 'pointer' | 'keyboard',
 *                  point: { x: number, y: number } | null, restore: Element | null, key: KeyboardEvent | null }) => void,
 *           doc?: Document }} options
 */
export function attachListMenu(root, { find, show, doc = globalThis.document }) {
  // Die rechte Taste auf einer Zeile bewegt den Fokus nicht (kein focusin, keine aktive Zeile, keine Vorschau).
  root.addEventListener('mousedown', ev => {
    if (ev.button === 2 && find(ev.target)) ev.preventDefault();
  }, true);
  root.addEventListener('contextmenu', ev => {
    ev.preventDefault();
    const found = find(ev.target);
    if (!found) return;
    show(found, { via: 'pointer', point: { x: ev.clientX, y: ev.clientY }, restore: doc.activeElement, key: null });
  });
  root.addEventListener('keydown', ev => {
    if (!isMenuKey(ev)) return;
    const found = find(ev.target);
    if (!found) return;
    ev.preventDefault();
    ev.stopPropagation();
    if (!ev.repeat) show(found, { via: 'keyboard', point: null, restore: ev.target, key: ev });
  });
}
