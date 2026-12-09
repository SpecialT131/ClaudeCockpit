// files-tab.js – Reiter „Dateien“ der Seitenleiste
// Zweck: oben der Umschalter „In der Sitzung | Im Ordner“, darunter ein Suchfeld und – nur „Im Ordner“ – die
//        Statuszeile, darunter die Liste: „In der Sitzung“ die Workfiles der Sitzung (workfile-list.js, Nachricht files),
//        „Im Ordner“ die Treffer der Ordnersuche (folder-search.js, search/search-results) in den Gruppen
//        „Dateinamen“ und „Im Inhalt“ mit Zahl (wb-count). Klicks gehen über onOpen an den einen Weg zum Öffnen (main.js
//        openFromCockpit → openPath, Tabelle 13.5). Gestaltung in css/files.css.
// Stand: 2026-12-06

import { el, onPress, placeInOrder, setAttr, setData, setHidden, setText } from './dom.js';
import { setIcon } from './icons.js';
import { attachListMenu, createMenuHold } from './context-menu.js';
import { pathKey } from './file-kinds.js';
import { createFolderSearch, markRanges, searchStatus } from './folder-search.js';
import { holdOrder } from './workfile-format.js';
import { createWorkfileList } from './workfile-list.js';
import { filesTexts } from './texts/files.js';

const INPUT_ID = 'files-search-input';
const SEARCH_DELAY_MS = 250;
const MODES = Object.freeze({
  session: { label: filesTexts.mode.sessionLabel, placeholder: filesTexts.mode.sessionPlaceholder },
  folder: { label: filesTexts.mode.folderLabel, placeholder: filesTexts.mode.folderPlaceholder },
});
const FOLDER_GROUPS = Object.freeze({
  names: { prefix: 'n:', title: filesTexts.folder.groupNames },
  content: { prefix: 'c:', title: filesTexts.folder.groupContent },
});

const plainKey = ev => !ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey && !ev.isComposing;

function splitPath(path) {
  const cut = Math.max(path.lastIndexOf('\\'), path.lastIndexOf('/'));
  return { dir: path.slice(0, cut + 1), name: path.slice(cut + 1) };
}

/**
 * @param {HTMLElement} panel #sidebar-panel-files
 * @param {{ send: (type: string, fields: object) => void, onOpen: (request: object) => void,
 *           onEscape: (ev: KeyboardEvent) => void, onFocusLost?: () => void,
 *           fileMenu?: { show: (row: object, place: object) => boolean, closeIfDetached: (options?: object) => void } }}
 *        handlers onFocusLost: die Zeile mit dem Fokus und alle übrigen sind verschwunden (workfile-list.js) – main.js legt
 *        ihn auf den Reiter „Dateien“; fileMenu: Kontextmenü der Zeilen
 * @returns {{ update(snapshot: object): void, results(message: object): void, focusSearch(): void,
 *             hasChanges(path: string): boolean }}
 */
export function createFilesTab(panel, { send, onOpen, onEscape, onFocusLost, fileMenu } = {}) {
  // ---------- Gerüst (feste Vorlage) ----------
  const modeButton = (id, text, pressed) =>
    el('button', { className: 'files-mode__button', attrs: { type: 'button', id, 'aria-pressed': pressed } }, text);
  const sessionButton = modeButton('files-mode-session', filesTexts.mode.session, 'true');
  const folderButton = modeButton('files-mode-folder', filesTexts.mode.folder, 'false');
  const mode = el('div', { className: 'files-mode', attrs: { role: 'group', 'aria-label': filesTexts.mode.groupLabel } }, sessionButton, folderButton);
  const label = el('label', { className: 'visually-hidden', attrs: { for: INPUT_ID }, text: MODES.session.label });
  const input = el('input', {
    className: 'files-search',
    attrs: { id: INPUT_ID, type: 'text', role: 'searchbox', placeholder: MODES.session.placeholder, spellcheck: 'false', autocomplete: 'off' },
  });
  const statusSymbol = el('span', { className: 'files-status__symbol', attrs: { 'aria-hidden': 'true' } });
  const statusText = el('span', { className: 'files-status__text' });
  const status = el('p', { className: 'files-status', attrs: { id: 'files-status', role: 'status' } }, statusSymbol, statusText);
  const sessionRoot = el('div', { className: 'files-session' });
  const folderRoot = el('div', { className: 'files-folder' });
  panel.append(el('div', { className: 'files-head' }, mode, label, input, status),
    el('div', { className: 'files-body' }, sessionRoot, folderRoot));
  setHidden(status, true);
  setHidden(folderRoot, true);

  // ---------- In der Sitzung ----------
  const list = createWorkfileList(sessionRoot, { send, onOpen, onFocusLost, fileMenu });
  let files = [];
  let index = new Map();
  let drawnVersion = null;
  let current = 'session';
  const texts = { session: '', folder: '' };

  const sessionFilter = () => (current === 'session' ? input.value : texts.session);
  const drawSession = () => list.update(files, { filter: sessionFilter() });

  function hasChanges(path) {
    const entry = index.get(pathKey(path));
    return !!(entry && entry.hasChanges === true);
  }

  // ---------- Im Ordner ----------
  const groups = {};
  for (const [group, { title }] of Object.entries(FOLDER_GROUPS)) {
    const label = el('span', { className: 'files-group__label', text: title });
    const count = el('span', { className: 'wb-count' });
    const head = el('h3', { className: 'files-group__head' }, label, count);
    const listNode = el('div', { className: 'files-group__list', attrs: { role: 'list' } });
    const section = el('section', { className: 'files-group', dataset: { group } }, head, listNode);
    setHidden(section, true);
    folderRoot.append(section);
    groups[group] = { section, count, list: listNode };
  }
  const records = new Map(); // n:/c: + pathKey → { node, main, dir, name, tag, meta, hits, hitButtons, sig, item }
  let shownOrder = null; // { names: Schlüssel[], content: Schlüssel[] } der gezeichneten Suche
  let shownId = null;
  let hovering = false;
  // Kontextmenü an einem Treffer offen: Anordnung halten; schließt es, neu wie nach pointerleave.
  const folderMenu = createMenuHold(() => {
    if (!folderFrozen()) drawFolder();
  });

  function open(item, line, query) {
    if (!onOpen || !item) return;
    onOpen({ path: item.path, line, query, changedInSession: hasChanges(item.path) });
  }

  /** Zeile eines Klicks auf die Inhaltsdatei: ihre erste Trefferzeile (sonst 1). */
  const firstHitLine = item => (item && item.hits.length > 0 ? item.hits[0].line : 1);

  function makeRecord(group, key) {
    const dir = el('span', { className: 'file-row__dir' });
    const name = el('span', { className: 'file-row__name' });
    const tag = el('span', { className: 'file-tag', text: filesTexts.folder.sessionTag });
    const meta = group === 'content' ? el('span', { className: 'file-row__meta' }) : null;
    const main = el('button', { className: 'file-row__main', attrs: { type: 'button' } },
      el('span', { className: 'file-row__path' }, dir, name), tag, meta);
    const hits = group === 'content' ? el('div', { className: 'file-hits' }) : null;
    const node = el('div', { className: group === 'content' ? 'file-row file-row--content' : 'file-row', attrs: { role: 'listitem' },
      dataset: { key } }, main, hits);
    const record = { node, main, dir, name, tag, meta, hits, hitButtons: [], sig: null, item: null };
    onPress(main, () => {
      const item = record.item;
      if (group === 'names') open(item, 1, null);
      else open(item, firstHitLine(item), search.state.query);
    });
    return record;
  }

  function hitButton(record, hit) {
    const parts = markRanges(hit.snippet, hit.matchStart, hit.matchLength)
      .map(part => (part.mark ? el('mark', { className: 'file-match', text: part.text }) : part.text));
    const button = el('button', { className: 'file-hit', attrs: { type: 'button', title: filesTexts.folder.openLine({ line: hit.line }) } },
      el('span', { className: 'file-hit__line', text: `${hit.line}: ` }), el('span', { className: 'file-hit__text' }, ...parts));
    onPress(button, () => open(record.item, hit.line, search.state.query));
    return button;
  }

  function fillRecord(record, group, item) {
    record.item = item;
    const sig = JSON.stringify(group === 'content' ? [item.relPath, item.inSession, item.hitCount, item.hits] : [item.relPath, item.inSession]);
    if (sig === record.sig) return;
    record.sig = sig;
    const { dir, name } = splitPath(item.relPath);
    setText(record.dir, dir);
    setText(record.name, name);
    setAttr(record.main, 'title', item.path);
    setHidden(record.tag, !item.inSession);
    if (group === 'content') {
      setText(record.meta, filesTexts.folder.hits({ count: item.hitCount }));
      record.hitButtons = item.hits.map(hit => ({ hit, button: hitButton(record, hit) }));
      record.hits.replaceChildren(...record.hitButtons.map(entry => entry.button));
    }
  }

  /** Anordnung festhalten: Maus über den sichtbaren Treffern oder Kontextmenü an einem Treffer offen. */
  function folderFrozen() {
    if (hovering && !(folderRoot.clientHeight > 0)) hovering = false;
    return hovering || folderMenu.held();
  }

  /** Zeile (Schlüssel) und – bei einem Trefferknopf – Zeilennummer des Treffers, in dem `node` liegt, sonst null. */
  function spotOf(node) {
    for (const [key, record] of records) {
      if (!record.node.contains(node)) continue;
      const hit = record.hitButtons.find(entry => entry.button.contains(node));
      return { key, line: hit ? hit.hit.line : null };
    }
    return null;
  }

  function drawFolder({ hold = false } = {}) {
    const state = search.state;
    const wrap = g => item => ({ key: FOLDER_GROUPS[g].prefix + pathKey(item.path), item });
    let view = { names: state.names.map(wrap('names')), content: state.content.map(wrap('content')) };
    if (hold && shownId === state.id) view = holdOrder(shownOrder, view, w => w.key);

    const focused = document.activeElement;
    const keep = focused && folderRoot.contains(focused) ? focused : null;
    // wo der Fokus lag (Zeile, Treffer) und die Anordnung davor – verschwindet sein Knopf, gilt refocusFolder.
    const lost = keep !== null ? spotOf(keep) : null;
    const before = lost !== null && shownOrder ? shownOrder.names.concat(shownOrder.content) : null;
    const seen = new Set();
    for (const group of Object.keys(FOLDER_GROUPS)) {
      const nodes = [];
      for (const { key, item } of view[group]) {
        if (seen.has(key)) continue;
        seen.add(key);
        let record = records.get(key);
        if (!record) {
          record = makeRecord(group, key);
          records.set(key, record);
        }
        fillRecord(record, group, item);
        nodes.push(record.node);
      }
      const { section, count, list: listNode } = groups[group];
      placeInOrder(listNode, nodes);
      setText(count, String(nodes.length));
      setHidden(section, nodes.length === 0);
    }
    for (const [key, record] of records) {
      if (seen.has(key)) continue;
      record.node.remove();
      records.delete(key);
    }
    shownOrder = { names: view.names.map(w => w.key), content: view.content.map(w => w.key) };
    shownId = state.id;

    const line = searchStatus(state);
    setText(statusText, line.text);
    setData(status, 'state', line.kind);
    setIcon(statusSymbol, line.kind === 'error' ? 'error' : null, { size: 'small' });
    setHidden(statusSymbol, line.kind !== 'error');
    if (keep !== null && document.activeElement !== keep && folderRoot.contains(keep)) keep.focus({ preventScroll: true });
    else if (keep !== null && !folderRoot.contains(keep) && before !== null) refocusFolder(before, lost.key, lost.line);
    // Zeile oder Treffer des offenen Kontextmenüs verschwunden, Liste verborgen: Menü zu.
    if (fileMenu) fileMenu.closeIfDetached();
  }

  // ---------- Kontextmenü der Ordnersuche ----------

  function folderRow(item, line) {
    return { list: 'folder', path: item.path, relPath: item.relPath, line };
  }

  /** Knopf einer Zeile oder eines Inhaltstreffers, der `target` ist oder enthält, sonst null. */
  function findFolderRow(target) {
    for (let node = target; node && node !== folderRoot; node = node.parentNode) {
      const holder = node.parentNode;
      const ownKey = holder && holder.dataset ? holder.dataset.key : undefined;
      const record = ownKey !== undefined ? records.get(ownKey) : undefined;
      if (record && record.main === node) {
        const line = ownKey.startsWith(FOLDER_GROUPS.names.prefix) ? 1 : firstHitLine(record.item);
        return { key: ownKey, row: folderRow(record.item, line), anchor: node };
      }
      // Trefferknopf: in div.file-hits der Zeile seiner Inhaltsdatei.
      const rowNode = holder ? holder.parentNode : null;
      const hostKey = rowNode && rowNode.dataset ? rowNode.dataset.key : undefined;
      const host = hostKey !== undefined ? records.get(hostKey) : undefined;
      if (host && host.hits === holder) {
        const entry = host.hitButtons.find(candidate => candidate.button === node);
        if (entry) return { key: hostKey, row: folderRow(host.item, entry.hit.line), anchor: node, hitLine: entry.hit.line };
      }
    }
    return null;
  }

  /**
   * Regel der Liste, wenn der Knopf mit dem Fokus verschwunden ist,
   * über beide Gruppen: Steht die Datei noch da (nur ihre Treffer sind neu gezeichnet), derselbe Treffer (lostLine) bzw.
   * ihre Zeile; sonst die nächste der vorigen Anordnung, die vorige, sonst onFocusLost. Nimmt das Ziel den Fokus nicht
   * (Liste verborgen), ebenfalls onFocusLost – nie ins Nichts, nie ins Terminal.
   */
  function refocusFolder(order, lostKey, lostLine = null) {
    const at = order.indexOf(lostKey);
    let target = null;
    const same = records.get(lostKey);
    if (same) {
      const hit = lostLine !== null ? same.hitButtons.find(entry => entry.hit.line === lostLine) : undefined;
      target = hit ? hit.button : same.main;
    }
    // Einfache Schleifen statt flatMap/Spread (Jint, wie in workfile-list.js).
    for (let i = at + 1; at >= 0 && target === null && i < order.length; i++) {
      const record = records.get(order[i]);
      if (record) target = record.main;
    }
    for (let i = at - 1; at >= 0 && target === null && i >= 0; i--) {
      const record = records.get(order[i]);
      if (record) target = record.main;
    }
    if (target !== null) target.focus({ preventScroll: true });
    if ((target === null || document.activeElement !== target) && onFocusLost) onFocusLost();
  }

  if (fileMenu) {
    attachListMenu(folderRoot, {
      find: findFolderRow,
      show: (found, place) => {
        const order = shownOrder ? shownOrder.names.concat(shownOrder.content) : [];
        // Anordnung halten, bis dieses Menü schließt (createMenuHold, context-menu.js).
        folderMenu.show(Object.assign({}, place, {
          anchor: found.anchor,
          fallback: () => refocusFolder(order, found.key, found.hitLine ?? null),
        }), spec => fileMenu.show(found.row, spec));
      },
    });
  }

  const search = createFolderSearch({
    send,
    setTimer: (fn, ms) => setTimeout(fn, ms),
    clearTimer: id => clearTimeout(id),
    delayMs: SEARCH_DELAY_MS,
    onChange: state => drawFolder({ hold: state.id === shownId && folderFrozen() }),
  });

  folderRoot.addEventListener('pointerenter', () => { hovering = true; });
  folderRoot.addEventListener('pointerleave', () => {
    hovering = false;
    // Maus ins Kontextmenü eines Treffers: Anordnung bleibt, bis es schließt (folderMenu oben).
    if (!folderMenu.held()) drawFolder();
  });

  // ---------- Umschalter und Feld ----------

  function setMode(next) {
    if (next === current || !(next in MODES)) return;
    // Lag der Fokus im Teil, der jetzt verschwindet, geht er auf den gedrückten Umschalter – sonst fiele er ins Nichts, und der Wächter legte ihn ins Terminal.
    const leaving = next === 'session' ? folderRoot : sessionRoot;
    const lost = leaving.contains(document.activeElement);
    texts[current] = input.value;
    current = next;
    input.value = texts[next];
    setAttr(sessionButton, 'aria-pressed', next === 'session' ? 'true' : 'false');
    setAttr(folderButton, 'aria-pressed', next === 'folder' ? 'true' : 'false');
    setAttr(input, 'placeholder', MODES[next].placeholder);
    setText(label, MODES[next].label);
    setHidden(sessionRoot, next !== 'session');
    setHidden(folderRoot, next !== 'folder');
    setHidden(status, next !== 'folder');
    if (next === 'session') drawSession();
    else drawFolder();
    if (lost) (next === 'session' ? sessionButton : folderButton).focus({ preventScroll: true });
  }

  sessionButton.addEventListener('click', () => setMode('session'));
  // Ein Mausklick (detail ≥ 1) auf „Im Ordner“ zeigt die Absicht „suchen“: Fokus ins Feld, Text markiert – wie
  // Strg+Umschalt+F. Mit Eingabe- oder Leertaste (Klick mit detail 0) bleibt der
  // Fokus auf dem Umschalter, wie bei jedem Umschaltknopf; „In der Sitzung“ bewegt den Fokus nie (2a-F11).
  folderButton.addEventListener('click', ev => {
    setMode('folder');
    if (ev && ev.detail >= 1) {
      input.focus();
      input.select();
    }
  });

  function applyInput() {
    if (current === 'session') drawSession();
    else search.input(input.value);
  }

  input.addEventListener('input', applyInput);
  input.addEventListener('keydown', ev => {
    if (!plainKey(ev)) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      ev.stopPropagation();
      if (input.value !== '') {
        input.value = '';
        applyInput();
      } else if (onEscape) {
        onEscape(ev);
      }
      return;
    }
    if (ev.key === 'Enter' && current === 'folder') {
      ev.preventDefault();
      search.flush();
    }
  });

  drawFolder();

  return {
    /** Nachricht files: snapshot (WorkFileSnapshot); eine version ≤ der gezeichneten wird verworfen. */
    update(snapshot) {
      if (!snapshot || typeof snapshot !== 'object') return;
      const version = Number.isFinite(snapshot.version) ? snapshot.version : null;
      if (version !== null && drawnVersion !== null && version <= drawnVersion) return;
      drawnVersion = version;
      files = Array.isArray(snapshot.files)
        ? snapshot.files.filter(entry => entry && typeof entry.path === 'string' && entry.path !== '')
        : [];
      index = new Map(files.map(entry => [pathKey(entry.path), entry]));
      drawSession();
    },
    /** Nachricht search-results (SearchBatch). */
    results(message) {
      search.onResults(message);
    },
    /** Strg+Umschalt+F: „Im Ordner“, Fokus ins Feld, Text markiert. */
    focusSearch() {
      setMode('folder');
      input.focus();
      input.select();
    },
    hasChanges,
  };
}
