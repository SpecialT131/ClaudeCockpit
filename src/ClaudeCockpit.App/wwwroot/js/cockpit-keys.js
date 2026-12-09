// cockpit-keys.js – Cockpit-Kürzel außerhalb des Terminals
// Zweck: cockpitKeyAction(ev, inTerminal, context) → 'close' | 'devtools' | 'folder-search' | 'tab-next' | 'tab-prev' |
//        'tab-close' | 'preview-escape' | 'preview-find' | null entscheidet für handleCockpitKey (main.js), ob eine Taste ein
//        Cockpit-Kürzel ist; windowKeyAction(ev) → 'close' | null erkennt die Fensterkürzel, die auch im Terminal gelten
//        (die Pipeline kodiert sie nicht, key-pipeline.js). Reines Modul ohne DOM (Jint-Tests).
// Stand: 2026-11-29

const VK_TAB = 0x09;
const VK_ESCAPE = 0x1b;
const VK_PRIOR = 0x21;
const VK_NEXT = 0x22;
const VK_F4 = 0x73;
const VK_F12 = 0x7b;
const VK_F = 0x46;
const VK_W = 0x57;

/**
 * Fensterkürzel, die auch mit Fokus im Terminal gelten (wie Windows Terminal).
 * @param {KeyboardEvent} ev keydown (im Terminal oder am Dokument)
 * @returns {'close' | null}
 */
export function windowKeyAction(ev) {
  if (!ev || ev.type !== 'keydown' || ev.isComposing) return null;
  if (!ev.altKey || ev.ctrlKey || ev.shiftKey || ev.metaKey) return null;
  return ev.keyCode === VK_F4 ? 'close' : null;
}

/** Reiterwechsel (Wiederholung erlaubt): Strg+Tab, Strg+Umschalt+Tab, Strg+Bild↓, Strg+Bild↑. */
function tabSwitch(ev) {
  if (!ev.ctrlKey || ev.altKey || ev.metaKey) return null;
  if (ev.keyCode === VK_TAB) return ev.shiftKey ? 'tab-prev' : 'tab-next';
  if (ev.shiftKey) return null;
  if (ev.keyCode === VK_NEXT) return 'tab-next';
  if (ev.keyCode === VK_PRIOR) return 'tab-prev';
  return null;
}

/**
 * @param {KeyboardEvent} ev keydown am Dokument
 * @param {boolean} inTerminal das Ziel liegt in term.element (Fokus im Terminal)
 * @param {{ previewActive?: boolean, previewFocused?: boolean }} [context] ein Vorschau-Reiter ist aktiv; der Fokus
 *        liegt in der Vorschau oder in der Reiterleiste
 * @returns {'close' | 'devtools' | 'folder-search' | 'tab-next' | 'tab-prev' | 'tab-close' | 'preview-escape' |
 *           'preview-find' | null}
 */
export function cockpitKeyAction(ev, inTerminal, context) {
  if (windowKeyAction(ev) === 'close') return 'close';
  if (!ev || inTerminal || ev.type !== 'keydown' || ev.isComposing) return null;
  if (!ev.repeat && ev.ctrlKey && ev.shiftKey && !ev.altKey && !ev.metaKey && ev.keyCode === VK_F) return 'folder-search';
  const previewFocused = !!(context && context.previewFocused);
  const previewActive = !!(context && context.previewActive);

  if (previewFocused) {
    const action = tabSwitch(ev);
    if (action !== null) return action;
  }
  if (ev.repeat) return null;

  const plain = !ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey;
  if (plain && ev.keyCode === VK_F12) return 'devtools';
  if (!previewFocused) return null;
  if (plain && ev.keyCode === VK_ESCAPE) return 'preview-escape';

  const ctrlOnly = ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey;
  if (!previewActive || !ctrlOnly) return null;
  if (ev.keyCode === VK_W) return 'tab-close';
  if (ev.keyCode === VK_F) return 'preview-find';
  return null;
}

/**
 * Esc in Vorschau oder Reiterleiste: erst die Suche im Reiter, dann zum Terminal.
 * Ein offenes Detail schließt Esc hier nicht.
 * @param {{ findOpen?: boolean }} [state] findOpen: die Suche des gezeigten Reiters ist offen und die Taste kam aus der
 *        Vorschau
 * @returns {'find' | 'terminal'}
 */
export function previewEscapeStep({ findOpen = false } = {}) {
  return findOpen ? 'find' : 'terminal';
}

/**
 * Fokus nach Strg+Tab und Co.: aus der Reiterleiste bleibt er auf dem Reiter; sonst geht
 * er in die neue Ansicht, ins Terminal aber erst, wenn alle Tasten des Kürzels los sind ('release', view-tabs.js).
 * @param {boolean} targetInBar die Taste kam aus #view-tabs
 * @returns {'tab' | 'release'}
 */
export function tabFocus(targetInBar) {
  return targetInBar ? 'tab' : 'release';
}

/**
 * Wartet auf das Loslassen eines Kürzels: up(keyup) ist true, sobald
 * die auslösende Taste (gleiches code) los ist und das keyup keine Zusatztaste (Strg, Umschalt, Alt, Windows) mehr
 * meldet. Ohne Ereignis gilt das erste Loslassen ohne Zusatztaste.
 * @param {KeyboardEvent | null} down keydown, das das Kürzel ausgelöst hat
 * @returns {{ up: (ev: KeyboardEvent) => boolean }}
 */
export function chordRelease(down) {
  const code = down && typeof down.code === 'string' ? down.code : null;
  let triggerUp = code === null;
  return {
    up(ev) {
      if (!ev || ev.type !== 'keyup') return false;
      if (ev.code === code) triggerUp = true;
      return triggerUp && !ev.ctrlKey && !ev.shiftKey && !ev.altKey && !ev.metaKey;
    },
  };
}

/**
 * Fokus in die aktive Ansicht nach einer Bedienung außerhalb des Terminals: Esc in der
 * Schublade, Eingabe auf „Neu starten“, auf ✕ eines Hinweises, auf „Einklappen“, Esc und ✕ der Suchleiste, Esc in der
 * Auswahl des Schalters. War der Auslöser ein keydown, geht der Fokus erst nach dem Loslassen ins Terminal ('release',
 * view-tabs.js) – sonst gingen Wiederholungen und das Loslassen an Claude; ein Klick (Maus, Leertaste – sie klickt erst
 * beim Loslassen) oder ein Aufruf ohne Auslöser setzt ihn sofort.
 * @param {Event | null | undefined} trigger Ereignis, das die Bedienung ausgelöst hat
 * @returns {{ focus: 'release' | 'view', key: KeyboardEvent | null }} Optionen für focusActive (view-tabs.js)
 */
export function focusAfter(trigger) {
  return trigger && trigger.type === 'keydown' ? { focus: 'release', key: trigger } : { focus: 'view', key: null };
}
