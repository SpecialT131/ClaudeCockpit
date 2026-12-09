// workfile-list.js – Liste der Workfiles
// Zweck: zeichnet die Gruppen aus workfile-format.js ins DOM – dieselbe Komponente im Reiter „Dateien“ der Seitenleiste
//        (files-tab.js) und im Reiter „Dateien“ der Detailansicht eines Agenten (agent-detail.js): Abschnitte „Zuletzt geändert“, „Geändert“ + Zahl,
//        „Gelesen“ + Zahl, je Datei eine Zeile als Knopf, darunter die Aktionszeile der aktiven Zeile, der Leersatz und der
//        Hinweis zur Shell. Gestaltung in css/files.css (.file-row, .file-row__main, .file-row__symbol, .file-row__path,
//        .file-row__meta, .file-actions, .file-tag, .files-hint).
// Stand: 2026-12-06

import { el, onPress, placeInOrder, setAttr, setClass, setData, setHidden, setText } from './dom.js';
import { setIcon } from './icons.js';
import { attachListMenu, createMenuHold } from './context-menu.js';
import { pathKey } from './file-kinds.js';
import { fileRow, groupFiles, holdOrder } from './workfile-format.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

const COPIED_MS = 1500;
const GROUPS = Object.freeze(['recent', 'changed', 'read']);
const KINDS = new Set(['created', 'modified', 'staged', 'read']);
// Kopf = Label und Zahl.
const TITLES = Object.freeze({ recent: T.workfiles.groupRecent, changed: T.workfiles.groupChanged, read: T.workfiles.groupRead });
const COUNTED = Object.freeze({ recent: false, changed: true, read: true });

const keyOf = entry => pathKey(entry.path);

/** Ordner und Name eines Anzeigepfads (die Auslassung trifft so den Ordner, der Name bleibt sichtbar). */
function splitPath(path) {
  const cut = Math.max(path.lastIndexOf('\\'), path.lastIndexOf('/'));
  return { dir: path.slice(0, cut + 1), name: path.slice(cut + 1) };
}

/**
 * @param {HTMLElement} root
 * @param {{ send: (type: string, fields: object) => void, onOpen: (request: object) => void,
 *           onFocusLost?: () => void, fileMenu?: { show: (row: object, place: object) => boolean,
 *           closeIfDetached: (options?: object) => void } }} handlers onFocusLost: die Zeile mit dem Fokus ist samt allen
 *           übrigen verschwunden – der Aufrufer legt den Fokus auf seinen Reiter; fileMenu: Kontextmenü der Zeilen
 * @returns {{ update(entries: object[], options?: { agentId?: string | null, filter?: string }): void }}
 */
export function createWorkfileList(root, { send, onOpen, onFocusLost, fileMenu } = {}) {
  const sections = {};
  for (const group of GROUPS) {
    const label = el('span', { className: 'files-group__label', text: TITLES[group] });
    const count = el('span', { className: 'wb-count' });
    setHidden(count, true);
    const head = el('h3', { className: 'files-group__head' }, label, count);
    const list = el('div', { className: 'files-group__list', attrs: { role: 'list' } });
    const section = el('section', { className: 'files-group', dataset: { group } }, head, list);
    setHidden(section, true);
    sections[group] = { section, count, list };
  }
  const empty = el('p', { className: 'files-empty' });
  const hint = el('p', { className: 'files-hint' });
  root.append(...GROUPS.map(g => sections[g].section), empty, hint);

  const rows = new Map(); // Schlüssel → { node, main, symbol, dir, name, tag, meta, metaKey, entry, row }
  let shown = null; // { recent: Schlüssel[], … } – zuletzt gezeichnete Anordnung
  let last = { entries: [], agentId: null, filter: '' };
  let activeKey = null;
  let hovering = false;
  // Kontextmenü an einer Zeile dieser Liste offen: Anordnung halten; schließt es, neu wie nach pointerleave.
  const menuHold = createMenuHold(() => {
    if (!frozen()) render(last.entries, last.agentId, last.filter, { hold: false });
  });

  // ---------- Aktionszeile ----------

  function copyButton(label, pick) {
    const text = el('span', { text: label, attrs: { 'aria-live': 'polite' } });
    const button = el('button', { className: 'button file-action', attrs: { type: 'button' } }, text);
    let timer = null;
    button.addEventListener('click', () => {
      const record = rows.get(activeKey);
      const value = record ? pick(record.entry) : '';
      if (typeof value !== 'string' || value === '') return;
      send('clipboard-write', { text: value });
      setText(text, T.workfiles.copied);
      if (timer !== null) clearTimeout(timer);
      timer = setTimeout(() => {
        timer = null;
        setText(text, label);
      }, COPIED_MS);
    });
    const reset = () => {
      if (timer !== null) clearTimeout(timer);
      timer = null;
      setText(text, label);
    };
    return { button, reset };
  }

  const actionButton = (label, handler) => {
    const button = el('button', { className: 'button file-action', attrs: { type: 'button' } }, label);
    onPress(button, () => {
      const record = rows.get(activeKey);
      if (record) handler(record);
    });
    return button;
  };
  const editorButton = actionButton(T.openInEditor, r => send('open-file', { path: r.entry.path, line: r.row.line }));
  const revealButton = actionButton(T.workfiles.revealInExplorer, r => send('reveal-file', { path: r.entry.path }));
  const copyPath = copyButton(T.workfiles.copyPath, entry => entry.path);
  const copyRel = copyButton(T.workfiles.copyRelPath, entry => entry.relPath);
  const actions = el('div', { className: 'file-actions', attrs: { role: 'group' } },
    editorButton, revealButton, copyPath.button, copyRel.button);

  /** Macht die Zeile aktiv (Aktionszeile darunter); null oder unbekannt → keine aktive Zeile. */
  function setActive(key) {
    const record = key !== null ? rows.get(key) ?? null : null;
    if (record !== null && key === activeKey && actions.parentNode === record.node) return;
    const previous = activeKey !== null ? rows.get(activeKey) ?? null : null;
    if (previous !== null && previous !== record) setClass(previous.node, 'file-row');
    if (key !== activeKey) {
      copyPath.reset();
      copyRel.reset();
    }
    activeKey = record !== null ? key : null;
    if (record === null) {
      if (actions.parentNode) actions.remove();
      return;
    }
    setClass(record.node, 'file-row file-row--active');
    fillActions(record);
    if (actions.parentNode !== record.node) record.node.append(actions);
  }

  function fillActions(record) {
    setAttr(actions, 'aria-label', T.workfiles.actionsFor({ path: record.row.path }));
    setHidden(copyRel.button, typeof record.entry.relPath !== 'string' || record.entry.relPath === '');
  }

  // ---------- Zeilen ----------

  function makeRow(key) {
    const symbol = el('span', { className: 'file-row__symbol', attrs: { 'aria-hidden': 'true' } });
    const dir = el('span', { className: 'file-row__dir' });
    const name = el('span', { className: 'file-row__name' });
    const path = el('span', { className: 'file-row__path' }, dir, name);
    const tag = el('span', { className: 'file-tag' });
    const meta = el('span', { className: 'file-row__meta' });
    const main = el('button', { className: 'file-row__main', attrs: { type: 'button' } }, symbol, path, tag, meta);
    const node = el('div', { className: 'file-row', attrs: { role: 'listitem' }, dataset: { key } }, main);
    const record = { node, main, symbol, dir, name, tag, meta, metaKey: null, entry: null, row: null };
    onPress(main, () => {
      setActive(key);
      const { entry, row } = record;
      if (onOpen) onOpen({ path: entry.path, line: row.line, query: null, changedInSession: entry.hasChanges === true });
    });
    main.addEventListener('focusin', () => setActive(key));
    return record;
  }

  function fillMeta(record, row) {
    const parts = [row.who, row.time, row.count].filter(part => part !== '');
    const metaKey = JSON.stringify([row.delta, parts]);
    if (metaKey === record.metaKey) return;
    record.metaKey = metaKey;
    const children = [];
    if (row.delta !== '') {
      const [added, removed] = row.delta.split(' ');
      children.push(el('span', { className: 'file-row__delta' },
        el('span', { className: 'file-row__add', text: added }), ' ', el('span', { className: 'file-row__del', text: removed })));
    }
    for (const part of parts) {
      if (children.length > 0) children.push(' · ');
      children.push(part);
    }
    record.meta.replaceChildren(...children.map(c => (typeof c === 'string' ? document.createTextNode(c) : c)));
  }

  function fill(record, entry, agentId) {
    const row = fileRow(entry, agentId);
    record.entry = entry;
    record.row = row;
    const { dir, name } = splitPath(row.path);
    setIcon(record.symbol, row.icon, { size: 'small' });
    setData(record.symbol, 'kind', kindOf(entry, agentId));
    setText(record.dir, dir);
    setText(record.name, name);
    setAttr(record.main, 'title', row.title);
    setAttr(record.main, 'aria-label', `${row.kindLabel}: ${row.path}`);
    setText(record.tag, row.badgeSession);
    setHidden(record.tag, row.badgeSession === '');
    fillMeta(record, row);
    if (activeKey !== null && rows.get(activeKey) === record) fillActions(record);
  }

  /** Anordnung festhalten: Maus über der sichtbaren Liste oder Kontextmenü an einer ihrer Zeilen offen. */
  function frozen() {
    if (hovering && !(root.clientHeight > 0)) hovering = false;
    return hovering || menuHold.held();
  }

  /** Schlüssel der Zeile, in der `node` liegt (Knopf der Zeile oder der Aktionszeile), sonst null. */
  function rowKeyOf(node) {
    for (const [key, record] of rows) if (record.node.contains(node)) return key;
    return null;
  }

  /**
   * Die Zeile mit dem Fokus ist verschwunden: Fokus auf die nächste noch
   * gezeigte Zeile in der vorigen Anordnung, sonst die vorige, sonst onFocusLost (Reiter) – nie ins Nichts und nie
   * ins Terminal.
   */
  function refocusAfterLoss(order, lostKey) {
    const at = order.indexOf(lostKey);
    let next = null;
    // Einfache Schleifen statt flatMap/Spread: Jint (JsTests) lieferte dabei Löcher im Feld.
    for (let i = at + 1; at >= 0 && next === null && i < order.length; i++) next = rows.get(order[i]) ?? null;
    for (let i = at - 1; at >= 0 && next === null && i >= 0; i--) next = rows.get(order[i]) ?? null;
    if (next !== null) next.main.focus({ preventScroll: true });
    // Keine Zeile oder sie nimmt den Fokus nicht (Liste verborgen, etwa nach einem Reiterwechsel bei offenem Menü).
    if ((next === null || document.activeElement !== next.main) && onFocusLost) onFocusLost();
  }

  /** Gezeigte Anordnung über alle Gruppen (Schlüssel). */
  function flatOrder() {
    const order = [];
    if (shown) for (const group of GROUPS) for (const key of shown[group]) order.push(key);
    return order;
  }

  function render(entries, agentId, filter, { hold }) {
    const grouped = groupFiles(entries, { agentId, filter });
    let groups = { recent: grouped.recent, changed: grouped.changed, read: grouped.read };
    if (hold) groups = holdOrder(shown, groups, keyOf);

    const focused = document.activeElement;
    const keep = focused && root.contains(focused) ? focused : null;
    const keepKey = keep !== null ? rowKeyOf(keep) : null;
    let before = null; // vorige Anordnung über alle Gruppen (nur, wenn der Fokus in einer Zeile liegt)
    if (keepKey !== null && shown) {
      before = [];
      for (const group of GROUPS) for (const key of shown[group]) before.push(key);
    }
    const seen = new Set();
    for (const group of GROUPS) {
      const nodes = [];
      for (const entry of groups[group]) {
        const key = keyOf(entry);
        if (seen.has(key)) continue;
        seen.add(key);
        let record = rows.get(key);
        if (!record) {
          record = makeRow(key);
          rows.set(key, record);
        }
        fill(record, entry, agentId);
        nodes.push(record.node);
      }
      const { section, count, list } = sections[group];
      placeInOrder(list, nodes);
      if (COUNTED[group]) setText(count, String(nodes.length));
      setHidden(count, !COUNTED[group] || nodes.length === 0);
      setHidden(section, nodes.length === 0);
    }
    for (const [key, record] of rows) {
      if (seen.has(key)) continue;
      if (key === activeKey) setActive(null);
      record.node.remove();
      rows.delete(key);
    }
    shown = Object.fromEntries(GROUPS.map(g => [g, groups[g].map(keyOf).filter(k => rows.has(k))]));
    setText(empty, grouped.empty);
    setHidden(empty, grouped.empty === '');
    setText(hint, grouped.hint);
    if (keep !== null && document.activeElement !== keep && root.contains(keep)) keep.focus({ preventScroll: true });
    else if (keep !== null && !root.contains(keep) && before !== null) refocusAfterLoss(before, keepKey);
    // Zeile des offenen Kontextmenüs verschwunden oder Liste verborgen: Menü zu (Fokus nach seiner Regel, fallback unten).
    if (fileMenu) fileMenu.closeIfDetached();
  }

  // ---------- Kontextmenü ----------

  /** Zeile, deren Knopf `target` ist oder enthält (nur Knöpfe der Zeilen, nie die Aktionszeile), sonst null. */
  function findRow(target) {
    for (let node = target; node && node !== root; node = node.parentNode) {
      const holder = node.parentNode;
      const key = holder && holder.dataset ? holder.dataset.key : undefined;
      const record = key !== undefined ? rows.get(key) : undefined;
      if (record && record.main === node) {
        const row = { list: 'workfiles', path: record.entry.path, relPath: record.entry.relPath ?? null, line: record.row.line };
        return { key, row, anchor: node };
      }
    }
    return null;
  }

  if (fileMenu) {
    attachListMenu(root, {
      find: findRow,
      show: (found, place) => {
        const order = flatOrder();
        // Anordnung halten, bis dieses Menü schließt (createMenuHold, context-menu.js).
        menuHold.show(Object.assign({}, place, { anchor: found.anchor, fallback: () => refocusAfterLoss(order, found.key) }),
          spec => fileMenu.show(found.row, spec));
      },
    });
  }

  root.addEventListener('pointerenter', () => { hovering = true; });
  root.addEventListener('pointerleave', () => {
    hovering = false;
    // Maus ins Kontextmenü dieser Liste: Anordnung bleibt, bis es schließt (menuHold oben).
    if (!menuHold.held()) render(last.entries, last.agentId, last.filter, { hold: false });
  });

  render([], null, '', { hold: false });

  return {
    /**
     * Neue Einträge (files bzw. AgentDetail.files) oder ein neuer Filter.
     * @param {object[]} entries
     * @param {{ agentId?: string | null, filter?: string }} [options]
     */
    update(entries, { agentId = null, filter = '' } = {}) {
      const sameView = agentId === last.agentId && filter === last.filter;
      last = { entries: Array.isArray(entries) ? entries : [], agentId, filter };
      render(last.entries, agentId, filter, { hold: sameView && frozen() });
    },
  };
}

/** Art für die Farbe des Symbols (data-kind): in der Detailansicht die des Touches, sonst die des Eintrags. */
function kindOf(entry, agentId) {
  const touch = agentId !== null && Array.isArray(entry.touches) ? entry.touches.find(t => t && t.agentId === agentId) : null;
  const kind = touch && typeof touch.kind === 'string' ? touch.kind : entry.kind;
  return KINDS.has(kind) ? kind : 'modified';
}
