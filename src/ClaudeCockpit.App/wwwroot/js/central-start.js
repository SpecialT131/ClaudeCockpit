// central-start.js – Startteile der Zentrale: Voraussetzungen (Leiste und Dialog), Ablegen eines Ordners, Sperre nach einem
//                    Wunsch
// Stand: 2026-12-08

import { el, onPress, setHidden, setText } from './dom.js';
import { centralTexts } from './texts/central.js';
import { centralListTexts } from './texts/central-list.js';

/** Längste Sperre nach einem Wunsch in ms. */
export const START_LOCK_MS = 2000;

const NAMES = centralTexts.start.names;
const STATES = Object.freeze({
  ok: Object.freeze({ icon: '\uE73E', cls: 'ok', text: centralTexts.start.states.ok }),
  warn: Object.freeze({ icon: '\uE7BA', cls: 'warn', text: centralTexts.start.states.warn }),
  missing: Object.freeze({ icon: '\uEA39', cls: 'miss', text: centralTexts.start.states.missing }),
});
const ICONS = Object.freeze({ error: '\uEA39', warn: '\uE7BA', refresh: '\uE72C', external: '\uE8A7', close: '\uE711', folder: '\uE8B7' });
const NO_CLAUDE = centralListTexts.side.noClaude; // ein Satz an einer Stelle (centralList)
const BLOCKED_TITLE = centralTexts.start.blockedTitle;
const BLOCKED_TEXT = centralTexts.start.blockedText;
const CHECKING = centralTexts.start.checking;
const HOWTO = centralTexts.start.howto;

const own = (object, key) => Object.prototype.hasOwnProperty.call(object, key);
const text = value => (typeof value === 'string' ? value : '');
const httpsLink = value => (/^https:\/\/[^\s]+$/i.test(text(value)) ? text(value) : '');

/** Voraussetzungen aus central-state, aufbereitet (Regeln im Kopf). */
export function prerequisiteItems(list) {
  const out = [];
  for (const item of Array.isArray(list) ? list : []) {
    if (!item || typeof item !== 'object' || !own(NAMES, text(item.id))) continue;
    const state = own(STATES, item.state) ? item.state : 'warn';
    const view = STATES[state];
    out.push({
      id: item.id, name: NAMES[item.id], state, icon: view.icon, cls: view.cls, stateText: view.text,
      detail: text(item.detail), hint: text(item.hint), link: httpsLink(item.link),
    });
  }
  return out;
}

const moreWord = n => (n === 1 ? centralTexts.start.moreOne : centralTexts.start.more({ n }));

/** Leiste über den Bereichen; null = keine. */
export function prereqBarView({ prerequisites, canStart } = {}, { dismissed = null } = {}) {
  const items = prerequisiteItems(prerequisites);
  if (items.length === 0) return null;
  const problems = items.filter(i => i.state !== 'ok');
  if (canStart === false) {
    const claude = items.find(i => i.id === 'claude' && i.state !== 'ok') ?? null;
    const more = problems.filter(i => i !== claude).length;
    return {
      level: 'error', role: 'alert', icon: ICONS.error, title: BLOCKED_TITLE, text: BLOCKED_TEXT, link: claude ? claude.link : '',
      more, moreText: more > 0 ? moreWord(more) : '', dismissible: false, signature: 'error',
    };
  }
  if (problems.length === 0) return null;
  const signature = problems.map(i => `${i.id}:${i.state}:${i.hint || i.detail}`).join('\n');
  if (dismissed !== null && dismissed === signature) return null;
  const first = problems[0];
  const more = problems.length - 1;
  return {
    level: 'warn', role: 'status', icon: ICONS.warn, title: `${first.name}:`, text: first.hint || first.detail, link: '',
    more, moreText: more > 0 ? moreWord(more) : '', dismissible: true, signature,
  };
}

const icon = code => el('span', { className: 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: code });

/** Knopf der Werkbank: Symbol + Wort (oder nur Symbol mit Namen). */
function button(act, label, { glyph = null, primary = false, iconOnly = false } = {}) {
  const attrs = { type: 'button' };
  if (iconOnly) {
    attrs['aria-label'] = label;
    attrs.title = label;
  }
  const node = el('button', {
    className: iconOnly ? 'wb-iconbtn wb-iconbtn--compact' : primary ? 'wb-btn wb-btn--primary' : 'wb-btn',
    attrs, dataset: { act },
  }, glyph ? icon(glyph) : null, iconOnly ? null : el('span', { className: 'wb-btn__label', text: label }));
  return node;
}

/**
 * Startteile der Zentrale (Vertrag und Regeln im Kopf).
 * @param {{ byId: (id: string) => any, send: (type: string, fields: object) => void, doc?: Document, win?: any,
 *           webview?: any, now?: () => number, fallbackFocus?: () => void }} options
 */
export function createCentralStart({
  byId, send, doc = globalThis.document, win = null, webview = null, now = () => Date.now(), fallbackFocus = () => {},
} = {}) {
  const bar = byId('central-prereq');
  const dialog = byId('central-dialog');
  const box = byId('central-dialog-box');
  const list = byId('central-dialog-list');
  const checking = byId('central-dialog-checking');
  const recheck = byId('central-dialog-recheck');
  const close = byId('central-dialog-close');
  const drop = byId('central-drop');
  const dropIcon = byId('central-drop-icon');
  const dropTitle = byId('central-drop-title');
  const dropText = byId('central-drop-text');

  let state = { prerequisites: [], canStart: true };
  let dismissed = null;
  let barSignature = null;
  let lockedUntil = 0;
  let opener = null;
  let dragDepth = 0;

  // ---------- Sperre ----------

  function claimStart() {
    const at = now();
    if (at < lockedUntil) return false;
    lockedUntil = at + START_LOCK_MS;
    return true;
  }

  // ---------- Leiste ----------

  function focusedAct(root) {
    const active = doc ? doc.activeElement : null;
    return active && root.contains(active) && active.dataset ? active.dataset.act ?? null : null;
  }

  function drawBar() {
    const view = prereqBarView(state, { dismissed });
    const signature = view ? JSON.stringify(view) : null;
    if (signature === barSignature) return;
    barSignature = signature;
    const keep = focusedAct(bar);
    if (!view) {
      bar.replaceChildren();
      if (keep !== null) fallbackFocus();
      return;
    }
    const textBox = el('div', { className: 'wb-prereq__text' },
      el('b', { className: 'wb-prereq__title', text: view.title }), ' ', el('span', { className: 'wb-prereq__sentence', text: view.text }));
    const actions = [];
    if (view.level === 'error') actions.push(button('recheck', centralTexts.dialogs.recheck, { glyph: ICONS.refresh }));
    if (view.link) actions.push(button('howto', HOWTO, { glyph: ICONS.external }));
    // „und n weitere Voraussetzung(en) – Voraussetzungen …“ (6.3): der Satz steht vor dem Knopf, der den Dialog öffnet.
    if (view.more > 0) actions.push(button('details', centralTexts.start.details));
    if (view.dismissible) actions.push(button('dismiss', centralTexts.start.dismiss, { glyph: ICONS.close, iconOnly: true }));
    for (const node of actions) {
      const act = node.dataset.act;
      onPress(node, () => {
        if (act === 'recheck') send('central-recheck', {});
        else if (act === 'howto') send('open-link', { uri: view.link });
        else if (act === 'details') openDialog(node);
        else if (act === 'dismiss') {
          dismissed = view.signature;
          drawBar();
        }
      });
    }
    const row = el('div', {
      className: view.level === 'error' ? 'wb-prereq' : 'wb-prereq wb-prereq--warn',
      attrs: { role: view.role }, dataset: { level: view.level },
    }, icon(view.icon), textBox, el('div', { className: 'wb-prereq__actions' },
      ...actions.filter(n => n.dataset.act !== 'details' && n.dataset.act !== 'dismiss'),
      view.moreText ? el('span', { className: 'wb-prereq__more', text: view.moreText }) : null,
      ...actions.filter(n => n.dataset.act === 'details' || n.dataset.act === 'dismiss')));
    bar.replaceChildren(row);
    if (keep !== null) {
      const again = actions.find(n => n.dataset.act === keep);
      if (again) again.focus({ preventScroll: true });
      else fallbackFocus();
    }
  }

  // ---------- Dialog ----------

  function drawDialog() {
    const items = prerequisiteItems(state.prerequisites);
    setText(checking, items.length === 0 ? CHECKING : '');
    setHidden(checking, items.length !== 0);
    const keep = focusedAct(list);
    const nodes = items.map(item => {
      const link = item.link
        ? el('a', { className: 'wb-req__link', attrs: { role: 'link', tabindex: '0', title: item.link }, dataset: { act: `link:${item.id}` },
          text: HOWTO })
        : null;
      if (link) onPress(link, () => send('open-link', { uri: item.link }));
      return el('li', { className: `wb-req__item wb-req__item--${item.cls}`, dataset: { id: item.id } },
        el('span', { className: `wb-icon wb-req__icon wb-req--${item.cls}`, attrs: { 'aria-hidden': 'true' }, text: item.icon }),
        el('span', { className: 'wb-req__head' },
          el('b', { className: 'wb-req__name', text: item.name }),
          el('span', { className: 'wb-req__state visually-hidden', text: `, ${item.stateText}` })),
        el('span', { className: 'wb-req__detail', text: item.detail }),
        item.hint ? el('small', { className: 'wb-req__hint', text: item.hint }) : null,
        link);
    });
    list.replaceChildren(...nodes);
    if (keep !== null) {
      const again = nodes.map(n => n.querySelector ? n.querySelector('.wb-req__link') : null).find(n => n && n.dataset.act === keep);
      (again ?? close).focus({ preventScroll: true });
    }
  }

  function focusables() {
    const links = Array.from(list.querySelectorAll ? list.querySelectorAll('.wb-req__link') : []);
    return [...links, recheck, close].filter(n => n && !n.hidden);
  }

  function isDialogOpen() {
    return !dialog.hidden;
  }

  function openDialog(from) {
    opener = from ?? (doc ? doc.activeElement : null);
    drawDialog();
    setHidden(dialog, false);
    close.focus({ preventScroll: true });
  }

  function closeDialog() {
    if (!isDialogOpen()) return;
    setHidden(dialog, true);
    const back = opener;
    opener = null;
    if (back && back.isConnected !== false && typeof back.focus === 'function' && !back.hidden) {
      back.focus({ preventScroll: true });
      if (doc && doc.activeElement === back) return;
    }
    fallbackFocus();
  }

  onPress(recheck, () => send('central-recheck', {}));
  onPress(close, () => closeDialog());
  dialog.addEventListener('click', ev => {
    if (ev.target === dialog) closeDialog();
  });
  dialog.addEventListener('keydown', ev => {
    if (!isDialogOpen() || ev.isComposing) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      ev.stopPropagation();
      closeDialog();
      return;
    }
    if (ev.key !== 'Tab' || ev.ctrlKey || ev.altKey || ev.metaKey) return;
    const order = focusables();
    if (order.length === 0) return;
    const at = order.indexOf(doc.activeElement);
    ev.preventDefault();
    const next = ev.shiftKey ? (at <= 0 ? order.length - 1 : at - 1) : (at < 0 || at >= order.length - 1 ? 0 : at + 1);
    order[next].focus({ preventScroll: true });
  });
  if (doc && typeof doc.addEventListener === 'function') {
    doc.addEventListener('focusin', ev => {
      if (isDialogOpen() && ev && ev.target && !box.contains(ev.target)) close.focus({ preventScroll: true });
    });
  }

  // ---------- Ablegen ----------

  const carriesFiles = dt => {
    if (!dt) return false;
    if (dt.files && dt.files.length > 0) return true;
    const types = dt.types;
    if (!types) return false;
    for (let i = 0; i < types.length; i++) if (types[i] === 'Files') return true;
    return false;
  };

  /** Fläche „Ordner hier ablegen“; ohne Claude mit Fehlersymbol und Grund. */
  function drawDrop() {
    const blocked = state.canStart === false;
    if (blocked) drop.dataset.blocked = 'true';
    else if ('blocked' in drop.dataset) delete drop.dataset.blocked;
    if (dropIcon) setText(dropIcon, blocked ? ICONS.error : ICONS.folder);
    if (dropTitle) setText(dropTitle, blocked ? NO_CLAUDE : centralTexts.dialogs.dropTitle);
    if (dropText) setHidden(dropText, blocked);
  }

  function showDrop(on) {
    if (on) drawDrop();
    setHidden(drop, !on);
    if (!on) dragDepth = 0;
  }

  function dropVisible() {
    return !drop.hidden;
  }

  if (doc && typeof doc.addEventListener === 'function') {
    doc.addEventListener('dragenter', ev => {
      if (!carriesFiles(ev.dataTransfer)) return;
      ev.preventDefault();
      dragDepth++;
      showDrop(true);
    });
    // Text in ein Eingabefeld (Suchfeld) behält das Verhalten des Browsers (wie file-drop.js); sonst nie Navigation.
    const intoField = ev => !carriesFiles(ev.dataTransfer) && !!ev.target && ev.target.tagName === 'INPUT';
    doc.addEventListener('dragover', ev => {
      if (intoField(ev)) return;
      ev.preventDefault();
      if (ev.dataTransfer) ev.dataTransfer.dropEffect = carriesFiles(ev.dataTransfer) && state.canStart !== false ? 'copy' : 'none';
    });
    doc.addEventListener('dragleave', () => {
      if (!dropVisible()) return;
      dragDepth = Math.max(0, dragDepth - 1);
      if (dragDepth === 0) showDrop(false);
    });
    doc.addEventListener('drop', ev => {
      showDrop(false);
      if (intoField(ev)) return;
      ev.preventDefault();
      const dt = ev.dataTransfer;
      if (!dt || !dt.files || dt.files.length === 0) return; // Text außerhalb eines Felds: verworfen
      if (state.canStart === false) return; // ohne Claude nichts senden
      if (!webview || typeof webview.postMessageWithAdditionalObjects !== 'function') return;
      if (!claimStart()) return;
      webview.postMessageWithAdditionalObjects(JSON.stringify({ type: 'central-drop-folder' }), dt.files);
    });
    doc.addEventListener('keydown', ev => {
      if (ev && ev.key === 'Escape' && dropVisible()) {
        ev.preventDefault();
        showDrop(false);
      }
    });
  }
  if (win && typeof win.addEventListener === 'function') win.addEventListener('blur', () => showDrop(false));

  return {
    update(next) {
      if (!next || typeof next !== 'object') return;
      lockedUntil = 0;
      state = { prerequisites: Array.isArray(next.prerequisites) ? next.prerequisites : [], canStart: next.canStart !== false };
      drawBar();
      if (isDialogOpen()) drawDialog();
    },
    openDialog,
    closeDialog,
    isDialogOpen,
    claimStart,
    dropVisible,
    contains: node => !!node && (bar.contains(node) || dialog.contains(node) || drop.contains(node)),
  };
}
