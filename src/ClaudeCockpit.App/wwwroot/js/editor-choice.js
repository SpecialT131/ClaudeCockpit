// editor-choice.js – Dialog „Öffnen mit …“
// Zweck: zeigt die Nachricht editor-choice { request, editors: [{ id, name }] } als modalen Dialog in der Seite, die
//        gefragt hat (Haupt- oder Agentenfenster): Titel „Öffnen mit …“, ein Satz, je erkanntem Editor ein Knopf mit
//        seinem Namen, „Anderes Programm …“ und „Abbrechen“. Die Antwort geht als editor-chosen { request, choice } an
//        den Host: die Kennung des Editors, „other“ (der Host zeigt seinen Dateidialog) oder "" (abgebrochen). Ob er die
//        Wahl annimmt und speichert, entscheidet allein der Host (FileActions.EditorChosen); die Seite schickt nie einen
//        Programmpfad. Gestaltung in css/files.css (.editor-choice, deckende Ebene über der ganzen Seite, z-index 40).
// Stand: 2026-12-06

import { el, inOtherModal, moveFocus, onPress, setAttr, setHidden } from './dom.js';
import { windowKeyAction } from './cockpit-keys.js';
import { filesTexts } from './texts/files.js';

const TITLE = filesTexts.editor.title;
const TEXT = filesTexts.editor.text;
const OTHER = 'other';
const NAV_KEYS = new Set(['ArrowDown', 'ArrowUp', 'Home', 'End']);

const validRequest = value => Number.isInteger(value) && value >= 1;

/** Angebotene Editoren: nur mit Kennung (Text), ohne Namen gilt die Kennung. */
function offered(editors) {
  if (!Array.isArray(editors)) return [];
  const out = [];
  for (const editor of editors) {
    if (!editor || typeof editor.id !== 'string' || editor.id === '') continue;
    const name = typeof editor.name === 'string' && editor.name !== '' ? editor.name : editor.id;
    out.push({ id: editor.id, name });
  }
  return out;
}

/**
 * @param {HTMLElement} root div#editor-choice
 * @param {{ send: (type: string, fields: object) => void, onClosed?: (trigger?: Event) => void,
 *           canRestore?: (element: Element) => boolean, overlays?: { track: Function, changed: Function } | null }} handlers
 * @returns {{ show(message: object): void, isOpen(): boolean }}
 */
export function createEditorChoice(root, { send, onClosed, canRestore, overlays = null } = {}) {
  const doc = root.ownerDocument || document;
  const prefix = root.id || 'editor-choice';

  // ---------- Gerüst (feste Vorlage) ----------
  const title = el('h2', { className: 'editor-choice__title', text: TITLE, attrs: { id: `${prefix}-title` } });
  const text = el('p', { className: 'editor-choice__text', text: TEXT, attrs: { id: `${prefix}-text` } });
  const options = el('div', { className: 'editor-choice__options', attrs: { role: 'group', 'aria-labelledby': `${prefix}-title` } });
  const otherButton = el('button', { className: 'editor-choice__option editor-choice__other', text: filesTexts.editor.other, attrs: { type: 'button' } });
  const cancelButton = el('button', { className: 'button editor-choice__cancel', text: filesTexts.editor.cancel, attrs: { type: 'button' } });
  // Glaskarte nur auf den Seiten des Cockpits: Die Zentrale (data-surface="central") hat ihren eigenen Kasten.
  const glass = doc.documentElement?.dataset?.surface === 'cockpit';
  const panel = el('div', { className: glass ? 'editor-choice__panel wb-glass' : 'editor-choice__panel' }, title, text, options,
    el('div', { className: 'editor-choice__actions' }, cancelButton));
  root.replaceChildren(panel);
  setAttr(root, 'aria-labelledby', `${prefix}-title`);
  setAttr(root, 'aria-describedby', `${prefix}-text`);
  onPress(otherButton, ev => choose(OTHER, ev));
  onPress(cancelButton, ev => choose('', ev));

  // ---------- Zustand ----------
  let current = null; // offene Anfrage (Kennung) oder null
  if (overlays) overlays.track(() => current !== null, () => root.getBoundingClientRect());
  let editorButtons = [];
  let previous = null; // Element mit dem Fokus vor der ersten offenen Anfrage
  let lastFocused = null; // zuletzt fokussierter Knopf im Dialog

  const choiceButtons = () => [...editorButtons, otherButton];
  const allButtons = () => [...editorButtons, otherButton, cancelButton];

  function focusButton(button) {
    if (button) button.focus({ preventScroll: true });
  }

  function restorable(node) {
    if (!node || node === doc.body || node === doc.documentElement || root.contains(node)) return false;
    if (node.isConnected === false) return false;
    if (typeof node.getClientRects === 'function' && node.getClientRects().length === 0) return false;
    return !canRestore || canRestore(node) === true;
  }

  /** Antwortet auf die offene Anfrage und schließt; Fokus zurück, sonst onClosed(trigger). */
  function choose(choice, trigger) {
    if (current === null) return;
    const request = current;
    current = null;
    setHidden(root, true);
    if (overlays) overlays.changed();
    send('editor-chosen', { request, choice });
    const back = previous;
    previous = null;
    lastFocused = null;
    if (restorable(back)) {
      back.focus({ preventScroll: true });
      if (doc.activeElement === back) return;
    }
    if (onClosed) onClosed(trigger);
  }

  function fillOptions(editors) {
    editorButtons = editors.map(editor => {
      const button = el('button', { className: 'editor-choice__option', text: editor.name, attrs: { type: 'button' },
        dataset: { choice: editor.id } });
      onPress(button, ev => choose(editor.id, ev));
      return button;
    });
    options.replaceChildren(...editorButtons, otherButton);
  }

  // ---------- Tasten und Fokus ----------
  root.addEventListener('keydown', ev => {
    if (windowKeyAction(ev) === 'close') return; // Alt+F4: das Fenster schließt wie sonst
    ev.stopPropagation(); // keine Taste aus dem Dialog erreicht das Dokument (Kürzel, Ordnersuche, Terminal)
    if (current === null || ev.isComposing) return;
    const bare = !ev.ctrlKey && !ev.altKey && !ev.metaKey;
    if (ev.key === 'Escape' && bare && !ev.shiftKey) {
      ev.preventDefault();
      if (!ev.repeat) choose('', ev);
      return;
    }
    if (ev.key === 'Tab' && bare) {
      ev.preventDefault();
      const list = allButtons();
      const at = list.indexOf(doc.activeElement);
      const step = ev.shiftKey ? -1 : 1;
      const next = at < 0 ? (ev.shiftKey ? list.length - 1 : 0) : (at + step + list.length) % list.length;
      focusButton(list[next]);
      return;
    }
    if (NAV_KEYS.has(ev.key) && bare && !ev.shiftKey) {
      const list = choiceButtons();
      if (!list.includes(doc.activeElement)) return;
      ev.preventDefault();
      focusButton(moveFocus(list, doc.activeElement, ev.key));
    }
  });

  // Druck auf die deckende Ebene (neben dem Kasten) oder auf Titel, Satz und Kasten: kein
  // Fokuswechsel – sonst läge der Fokus auf body, und Esc erreichte den Dialog nicht mehr –, keine Bedienung dahinter.
  // Ein Druck auf einen Knopf (auch auf seinen Text) wirkt wie üblich.
  root.addEventListener('mousedown', ev => {
    for (let node = ev.target; node && node !== root; node = node.parentNode) if (node.tagName === 'BUTTON') return;
    ev.preventDefault();
  });

  if (typeof doc.addEventListener === 'function') {
    doc.addEventListener('focusin', ev => {
      if (current === null) return;
      if (root.contains(ev.target)) {
        lastFocused = ev.target;
        return;
      }
      if (inOtherModal(ev.target, root)) return; // gestapelter Dialog darüber
      focusButton(lastFocused && root.contains(lastFocused) ? lastFocused : choiceButtons()[0]);
    });
  }

  return {
    /** Nachricht editor-choice: zeigt den Dialog (beantwortet vorher eine noch offene Anfrage mit ""). */
    show(message) {
      if (!message || !validRequest(message.request) || message.request === current) return;
      if (current !== null) {
        send('editor-chosen', { request: current, choice: '' });
      } else {
        previous = doc.activeElement;
      }
      current = message.request;
      lastFocused = null;
      fillOptions(offered(message.editors));
      setHidden(root, false);
      if (overlays) overlays.changed();
      focusButton(choiceButtons()[0]);
    },
    isOpen: () => current !== null,
  };
}
