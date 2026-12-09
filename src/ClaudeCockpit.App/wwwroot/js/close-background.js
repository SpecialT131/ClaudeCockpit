// close-background.js – Dialog „Cockpit schließen“ bei laufenden Hintergrund-Sitzungen
// Zweck: zeigt die Nachricht close-background { request, sessions: [{ jobId, state }], canStop } als modalen Dialog:
//        Titel „Cockpit schließen“, ein Satz (Einzahl/Mehrzahl), je Sitzung eine Zeile „‹Kurzkennung› · ‹Zustand›“, dann
//        „Weiterlaufen lassen“ (Standard, Fokus), „Stoppen“ und „Abbrechen“. Ohne canStop (Rückfall über cmd.exe oder keine
//        Kennung) steht statt des Knopfs „Stoppen“ je Kennung der Satz „Stoppen im Terminal mit claude stop ‹id›.“, bei einer
//        Zeile ohne Kennung dazu ein allgemeiner Satz. Die
//        Antwort geht als close-background-chosen { request, choice } an den Host, choice genau keep | stop | cancel; was
//        daraus folgt (Fenster schließen, Sitzungen stoppen), entscheidet allein der Host. Texte kommen aus
//        background-format.js (closeDialogText, closeStateText); Kennungen und Zustände aus der Nachricht nur als Text.
// Stand: 2026-12-06

import { el, inOtherModal, onPress, setAttr, setHidden, setText } from './dom.js';
import { windowKeyAction } from './cockpit-keys.js';
import { closeDialogText, closeStateText } from './background-format.js';
import { cockpitTexts } from './texts/cockpit.js';

const TITLE = cockpitTexts.closeBackground.title;
const NO_ID = cockpitTexts.closeBackground.noId;
const NO_ID_TERMINAL = cockpitTexts.closeBackground.noIdTerminal;
const NO_ID_STOPPING = cockpitTexts.closeBackground.noIdStopping;

const validRequest = value => Number.isInteger(value) && value >= 1;

/** Sitzungen der Nachricht: nur Objekte; Kennung nur als nicht leerer Text, sonst null. */
function sessionsOf(list) {
  if (!Array.isArray(list)) return [];
  const out = [];
  for (const entry of list) {
    if (!entry || typeof entry !== 'object') continue;
    out.push({ jobId: typeof entry.jobId === 'string' && entry.jobId !== '' ? entry.jobId : null, state: entry.state });
  }
  return out;
}

/**
 * @param {HTMLElement} root div#close-background
 * @param {{ send: (type: string, fields: object) => void, onClosed?: (trigger?: Event) => void,
 *           canRestore?: (element: Element) => boolean, overlays?: { track: Function, changed: Function } | null }} handlers
 * @returns {{ show(message: object): void, isOpen(): boolean }}
 */
export function createCloseBackground(root, { send, onClosed, canRestore, overlays = null } = {}) {
  const doc = root.ownerDocument || document;
  const prefix = root.id || 'close-background';

  // ---------- Gerüst (feste Vorlage) ----------
  const title = el('h2', { className: 'close-background__title', text: TITLE, attrs: { id: `${prefix}-title` } });
  const text = el('p', { className: 'close-background__text', attrs: { id: `${prefix}-text` } });
  const list = el('ul', { className: 'close-background__list' });
  const hint = el('p', { className: 'close-background__hint' });
  const keepButton = el('button', { className: 'button button--primary close-background__keep', text: cockpitTexts.closeBackground.keep, attrs: { type: 'button' } });
  const stopButton = el('button', { className: 'button close-background__stop', text: cockpitTexts.closeBackground.stop, attrs: { type: 'button' } });
  const cancelButton = el('button', { className: 'button close-background__cancel', text: cockpitTexts.closeBackground.cancel, attrs: { type: 'button' } });
  const actions = el('div', { className: 'close-background__actions' });
  const panel = el('div', { className: 'close-background__panel wb-glass' }, title, text, list, hint, actions);
  root.replaceChildren(panel);
  setAttr(root, 'aria-labelledby', `${prefix}-title`);
  setAttr(root, 'aria-describedby', `${prefix}-text`);
  onPress(keepButton, ev => choose('keep', ev));
  onPress(stopButton, ev => choose('stop', ev));
  onPress(cancelButton, ev => choose('cancel', ev));

  // ---------- Zustand ----------
  let current = null; // offene Frage (Kennung) oder null
  if (overlays) overlays.track(() => current !== null, () => root.getBoundingClientRect());
  let canStopNow = false;
  let previous = null; // Element mit dem Fokus vor der ersten offenen Frage
  let lastFocused = null; // zuletzt fokussierter Knopf im Dialog

  const allButtons = () => (canStopNow ? [keepButton, stopButton, cancelButton] : [keepButton, cancelButton]);

  function focusButton(button) {
    if (button) button.focus({ preventScroll: true });
  }

  function restorable(node) {
    if (!node || node === doc.body || node === doc.documentElement || root.contains(node)) return false;
    if (node.isConnected === false) return false;
    if (typeof node.getClientRects === 'function' && node.getClientRects().length === 0) return false;
    return !canRestore || canRestore(node) === true;
  }

  /** Antwortet auf die offene Frage und schließt; Fokus zurück, sonst onClosed(trigger). */
  function choose(choice, trigger) {
    if (current === null) return;
    const request = current;
    current = null;
    setHidden(root, true);
    if (overlays) overlays.changed();
    send('close-background-chosen', { request, choice });
    const back = previous;
    previous = null;
    lastFocused = null;
    if (restorable(back)) {
      back.focus({ preventScroll: true });
      if (doc.activeElement === back) return;
    }
    if (onClosed) onClosed(trigger);
  }

  function fill(message) {
    const sessions = sessionsOf(message.sessions);
    canStopNow = message.canStop === true;
    setText(text, closeDialogText(sessions.length));
    list.replaceChildren(...sessions.map(s =>
      el('li', { className: 'close-background__row', text: `${s.jobId ?? NO_ID} · ${closeStateText(s.state)}` })));
    const ids = sessions.map(s => s.jobId).filter(id => id !== null);
    const missing = ids.length < sessions.length;
    const sentences = [];
    if (canStopNow) {
      if (missing) sentences.push(NO_ID_STOPPING);
    } else {
      for (const id of ids) sentences.push(cockpitTexts.closeBackground.stopInTerminal({ id }));
      if (missing) sentences.push(NO_ID_TERMINAL);
    }
    setText(hint, sentences.join(' '));
    setHidden(hint, sentences.length === 0);
    actions.replaceChildren(...allButtons());
  }

  // ---------- Tasten und Fokus ----------
  root.addEventListener('keydown', ev => {
    if (windowKeyAction(ev) === 'close') return; // Alt+F4: das Fenster schließt wie sonst (keine Antwort)
    ev.stopPropagation(); // keine Taste aus dem Dialog erreicht das Dokument (Kürzel, Ordnersuche, Terminal)
    if (current === null || ev.isComposing) return;
    const bare = !ev.ctrlKey && !ev.altKey && !ev.metaKey;
    if (ev.key === 'Escape' && bare && !ev.shiftKey) {
      ev.preventDefault();
      if (!ev.repeat) choose('cancel', ev);
      return;
    }
    if (ev.key === 'Tab' && bare) {
      ev.preventDefault();
      const buttons = allButtons();
      const at = buttons.indexOf(doc.activeElement);
      const step = ev.shiftKey ? -1 : 1;
      const next = at < 0 ? (ev.shiftKey ? buttons.length - 1 : 0) : (at + step + buttons.length) % buttons.length;
      focusButton(buttons[next]);
    }
  });

  // Druck auf die deckende Ebene, Titel, Satz und Kasten: kein Fokuswechsel (sonst läge der Fokus auf body, Esc käme nicht
  // mehr an), keine Bedienung dahinter. Ein Druck auf einen Knopf wirkt wie üblich.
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
      focusButton(lastFocused && root.contains(lastFocused) ? lastFocused : keepButton);
    });
  }

  return {
    /** Nachricht close-background: zeigt den Dialog (beantwortet vorher eine noch offene Frage mit cancel). */
    show(message) {
      if (!message || !validRequest(message.request) || message.request === current) return;
      if (current !== null) {
        send('close-background-chosen', { request: current, choice: 'cancel' });
      } else {
        previous = doc.activeElement;
      }
      current = message.request;
      lastFocused = null;
      fill(message);
      setHidden(root, false);
      if (overlays) overlays.changed();
      focusButton(keepButton);
    },
    isOpen: () => current !== null,
  };
}
