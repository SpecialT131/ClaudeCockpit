// update-dialog.js – Dialog „Update auf Claude Cockpit ‹Version›“
// Zweck: Zeigt, dass ein geprüftes Update bereitliegt: Titel „Update auf Claude Cockpit ‹version›“, rechts „installiert:
//        ‹installed›“, darunter „Neu:“ mit dem Auszug aus den Neuerungen als reiner Text (fehlt er, entfällt der Absatz), der
//        Link-Knopf „Alle Neuerungen“ (nur mit hasReleasePage; schickt update-open-notes ohne Adresse, die Seite kennt der Host)
//        und „Später“ (schließt). bei Fehlschlag dieser Version die Zeile „Letzter Versuch
//        fehlgeschlagen: …“, die Liste der Fenster, die schließen und wieder öffnen (Zeichen je Zustand, Name, Text mit Hinweisen),
//        die Zeile „Laufen ungestört weiter: …“ samt Satz zu Hintergrund-Sitzungen und die Knöpfe je Phase:
//        bereit [Jetzt aktualisieren] (Hauptknopf) [Wenn alle fertig sind] [Später]; wartet [Doch jetzt aktualisieren] (Hauptknopf)
//        [Warten abbrechen] [Später].
// Stand: 2026-12-17

import { el, inOtherModal, onPress, setAttr, setHidden, setText } from './dom.js';
import { windowKeyAction } from './cockpit-keys.js';
import { icon } from './icons.js';
import { updateTexts as T } from './texts/update.js';
import { updateFailureReason } from './update-view.js';

const text = value => (typeof value === 'string' ? value : '');

/** Liegt ein Update bereit oder wartet es (enabled und phase „ready“ oder „waitingIdle“)? */
const isReady = view => !!view && typeof view === 'object' && view.enabled === true && (view.phase === 'ready' || view.phase === 'waitingIdle');

const STATE_ICONS = { working: 'running', waiting: 'waiting', done: 'done', idle: 'idle', ended: 'ended' };
const count = value => (Number.isInteger(value) && value > 0 ? value : 0);

/** Zeile je Fenster: Zustandstext und Hinweis; nur die ersten drei Zustände tragen Hinweise. */
function windowText(w) {
  const state = Object.prototype.hasOwnProperty.call(T.dialog.states, w.state) ? w.state : null;
  const parts = [];
  if (state !== null) parts.push(T.dialog.states[state]);
  if (state !== 'ended') {
    const hint = w.newSession === true && w.noStartArgs === true ? T.dialog.hints.both
      : w.newSession === true ? T.dialog.hints.newSession
      : w.noStartArgs === true ? T.dialog.hints.noStartArgs : null;
    if (hint !== null) parts.push(hint);
  }
  return parts.join(' · ');
}

/**
 * @param {HTMLElement} root div des Dialogs
 * @param {{ send: (type: string, fields: object) => void, onClosed?: (trigger?: Event) => void,
 *           canRestore?: (element: Element) => boolean, overlays?: { track: Function, changed: Function } | null }} handlers
 * @returns {{ open(view: object, trigger?: Element | Event): void, close(trigger?: Event): void, isOpen(): boolean, update(view: object): void }}
 */
export function createUpdateDialog(root, { send, onClosed, canRestore, overlays = null } = {}) {
  const doc = root.ownerDocument || document;
  const prefix = root.id || 'update-dialog';

  // ---------- Gerüst (feste Vorlage) ----------
  const title = el('h2', { className: 'update-dialog__title', attrs: { id: `${prefix}-title` } });
  const installed = el('span', { className: 'update-dialog__installed' });
  const head = el('div', { className: 'update-dialog__head' }, title, installed);
  const label = el('p', { className: 'update-dialog__label', text: T.dialog.news });
  const excerpt = el('p', { className: 'update-dialog__excerpt' });
  const news = el('div', { className: 'update-dialog__news' }, label, excerpt);
  const notesLabel = el('span', { text: T.dialog.notes });
  const notesButton = el('button', { className: 'button update-dialog__notes', attrs: { type: 'button' } }, notesLabel);
  const notesIcon = icon('external');
  if (notesIcon) notesButton.append(notesIcon);
  const failedText = el('span', { className: 'update-dialog__failedtext' });
  const failed = el('p', { className: 'update-dialog__failed' });
  const failedIcon = icon('warn');
  if (failedIcon) failed.append(failedIcon);
  failed.append(failedText);
  const windowsLabel = el('p', { className: 'update-dialog__label', text: T.dialog.windowsLabel });
  const windowList = el('ul', { className: 'update-dialog__windows' });
  const windowsBox = el('div', { className: 'update-dialog__windowbox' }, windowsLabel, windowList);
  const continues = el('p', { className: 'update-dialog__continues' });
  const bgNote = el('p', { className: 'update-dialog__bgnote', text: T.dialog.backgroundNote });
  const installButton = el('button', { className: 'button button--primary update-dialog__install', attrs: { type: 'button' } });
  const waitButton = el('button', { className: 'button update-dialog__wait', attrs: { type: 'button' } });
  const laterButton = el('button', { className: 'button update-dialog__later', text: T.dialog.later, attrs: { type: 'button' } });
  const actions = el('div', { className: 'update-dialog__actions' });
  const panel = el('div', { className: 'update-dialog__panel wb-glass' }, head, failed, news, windowsBox, continues, bgNote, actions);
  root.replaceChildren(panel);
  setAttr(root, 'aria-labelledby', `${prefix}-title`);
  onPress(notesButton, () => send('update-open-notes', {}));
  onPress(laterButton, ev => close(ev));
  onPress(installButton, ev => {
    send('update-install', {});
    close(ev);
  });
  onPress(waitButton, () => send(phase === 'waitingIdle' ? 'update-wait-cancel' : 'update-wait', {}));

  // ---------- Zustand ----------
  let opened = false;
  if (overlays) overlays.track(() => opened, () => root.getBoundingClientRect());
  let previous = null; // Element mit dem Fokus vor dem Öffnen
  let lastFocused = null; // zuletzt fokussierter Knopf im Dialog
  let notesShown = false;
  let phase = 'ready';
  let windowsKey = null; // Inhalt der gezeichneten Liste; nur bei Änderung neu bauen

  const allButtons = () => (notesShown ? [notesButton, installButton, waitButton, laterButton] : [installButton, waitButton, laterButton]);

  function drawWindows(list) {
    const rows = (Array.isArray(list) ? list : []).filter(w => w && typeof w === 'object');
    const key = JSON.stringify(rows.map(w => [w.kind, w.name, w.state, w.newSession === true, w.noStartArgs === true]));
    if (key === windowsKey) return;
    windowsKey = key;
    windowList.replaceChildren(...rows.map(w => {
      const state = Object.prototype.hasOwnProperty.call(STATE_ICONS, w.state) ? w.state : 'unknown';
      const mark = el('span', { className: `update-dialog__mark update-dialog__mark--${state}`, attrs: { 'aria-hidden': 'true' } });
      const glyph = icon(STATE_ICONS[state] ?? 'unknown');
      if (glyph) mark.append(glyph);
      const named = text(w.name);
      const name = w.kind === 'central' ? T.dialog.central : (named === '' ? T.dialog.session : named);
      return el('li', { className: `update-dialog__window update-dialog__window--${state}` }, mark,
        el('span', { className: 'update-dialog__name', text: name }), el('span', { className: 'update-dialog__state', text: windowText(w) }));
    }));
    setHidden(windowsBox, rows.length === 0);
  }

  function focusButton(button) {
    if (button) button.focus({ preventScroll: true });
  }

  function restorable(node) {
    if (!node || node === doc.body || node === doc.documentElement || root.contains(node)) return false;
    if (node.isConnected === false) return false;
    if (typeof node.getClientRects === 'function' && node.getClientRects().length === 0) return false;
    return !canRestore || canRestore(node) === true;
  }

  function fill(view) {
    const version = text(view.version);
    setText(title, T.dialog.title({ version }));
    setText(installed, T.dialog.installed({ installed: text(view.installed) }));
    const body = text(view.excerpt);
    setText(excerpt, body);
    setHidden(news, body === '');
    phase = view.phase === 'waitingIdle' ? 'waitingIdle' : 'ready';
    const reason = updateFailureReason(view);
    setText(failedText, reason === null ? '' : T.dialog.lastFailed({ reason }));
    setHidden(failed, reason === null);
    drawWindows(view.windows);
    const runs = count(view.taskRuns), background = count(view.backgroundSessions);
    const parts = [];
    if (runs > 0) parts.push(T.dialog.taskRuns({ n: runs }));
    if (background > 0) parts.push(T.dialog.backgroundSessions({ n: background }));
    setText(continues, parts.length === 0 ? '' : `${T.dialog.continues} ${parts.join(' · ')}`);
    setHidden(continues, parts.length === 0);
    setHidden(bgNote, background === 0);
    setText(installButton, phase === 'waitingIdle' ? T.dialog.installNowAnyway : T.dialog.installNow);
    setText(waitButton, phase === 'waitingIdle' ? T.dialog.cancelWait : T.dialog.waitForAll);
    notesShown = view.hasReleasePage === true;
    const buttons = allButtons();
    if (actions.childNodes.length !== buttons.length || buttons.some((b, i) => actions.childNodes[i] !== b)) {
      const hadFocus = doc.activeElement && actions.contains(doc.activeElement) ? doc.activeElement : null;
      actions.replaceChildren(...buttons);
      if (hadFocus) focusButton(buttons.includes(hadFocus) ? hadFocus : laterButton);
    }
  }

  function close(trigger) {
    if (!opened) return;
    opened = false;
    windowsKey = null;
    send('update-dialog', { open: false });
    setHidden(root, true);
    if (overlays) overlays.changed();
    const back = previous;
    previous = null;
    lastFocused = null;
    if (restorable(back)) {
      back.focus({ preventScroll: true });
      if (doc.activeElement === back) return;
    }
    if (onClosed) onClosed(trigger);
  }

  // ---------- Tasten und Fokus ----------
  root.addEventListener('keydown', ev => {
    if (windowKeyAction(ev) === 'close') return; // Alt+F4: das Fenster schließt wie sonst
    ev.stopPropagation(); // keine Taste aus dem Dialog erreicht das Dokument (Kürzel, Ordnersuche, Terminal)
    if (!opened || ev.isComposing) return;
    const bare = !ev.ctrlKey && !ev.altKey && !ev.metaKey;
    if (ev.key === 'Escape' && bare && !ev.shiftKey) {
      ev.preventDefault();
      if (!ev.repeat) close(ev);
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

  // Druck auf die deckende Ebene, Titel, Text und Kasten: kein Fokuswechsel, keine Bedienung dahinter; ein Knopf wirkt wie üblich.
  root.addEventListener('mousedown', ev => {
    for (let node = ev.target; node && node !== root; node = node.parentNode) if (node.tagName === 'BUTTON') return;
    ev.preventDefault();
  });

  if (typeof doc.addEventListener === 'function') {
    doc.addEventListener('focusin', ev => {
      if (!opened) return;
      if (root.contains(ev.target)) {
        lastFocused = ev.target;
        return;
      }
      if (inOtherModal(ev.target, root)) return; // gestapelter Dialog darüber
      focusButton(lastFocused && root.contains(lastFocused) ? lastFocused : laterButton);
    });
  }

  return {
    /** Öffnet den Dialog (nur bei einem bereiten Update); ein offener Dialog wird nur neu gezeichnet. trigger (Knopf oder Ereignis) ist nur der Anlass und ändert nichts am Fokus. */
    open(view, trigger = null) {
      if (!isReady(view)) return;
      if (opened) {
        fill(view);
        return;
      }
      previous = doc.activeElement; // wie close-background.js: Fokus im Terminal → nach dem Schließen über onClosed zurück
      opened = true;
      lastFocused = null;
      fill(view);
      setHidden(root, false);
      if (overlays) overlays.changed();
      send('update-dialog', { open: true });
      focusButton(laterButton);
    },
    close,
    isOpen: () => opened,
    /** Neue Nachricht update: bei „bereit“ neu zeichnen, sonst schließen; öffnet nie. */
    update(view) {
      if (!opened) return;
      if (isReady(view)) fill(view);
      else close();
    },
  };
}
