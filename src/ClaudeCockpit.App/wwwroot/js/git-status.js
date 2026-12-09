// git-status.js – Git-Anzeige in der Statusleiste und Liste der nicht committeten Dateien
// Stand: 2026-12-06

import { dropAttr, el, moveFocus, onPress, placeInOrder, setAttr, setClass, setData, setHidden, setText } from './dom.js';
import { attachListMenu, createMenuHold } from './context-menu.js';
import { pathKey } from './file-kinds.js';
import { BRANCH_ICON, gitLabel, gitRows } from './git-format.js';
import { branchIcon, icon, setIcon } from './icons.js';
import { holdOrder } from './workfile-format.js';
import { windowKeyAction } from './cockpit-keys.js';
import { filesTexts } from './texts/files.js';
import { agentDetailTexts } from './texts/agent-detail.js';

const EDGE = 8; // Abstand zum Fensterrand in px
const NAV_KEYS = new Set(['ArrowDown', 'ArrowUp', 'Home', 'End']);
const KINDS = new Set(['modified', 'added', 'deleted', 'renamed', 'copied', 'typechange', 'untracked', 'conflict']);

const keyOf = row => pathKey(row.path);

/** Ordner und Name eines Anzeigepfads (die Auslassung trifft so den Ordner). Ein Ordner mit \ am Ende bleibt ganz. */
function splitPath(path) {
  const trimmed = path.replace(/[\\/]$/, '');
  const cut = Math.max(trimmed.lastIndexOf('\\'), trimmed.lastIndexOf('/'));
  return { dir: path.slice(0, cut + 1), name: path.slice(cut + 1) };
}

/**
 * @param {{ button: HTMLButtonElement, panel: HTMLElement }} elements button mit .status-symbol und .status-value
 * @param {{ send: (type: string, fields: object) => void, onOpen?: (request: object, trigger?: Event) => void,
 *           onDiff?: (path: string, trigger?: Event) => void, onClosed?: (trigger?: Event) => void,
 *           canRestore?: (element: Element) => boolean, doc?: Document, win?: Window,
 *           fileMenu?: { show: (row: object, place: object) => boolean, closeIfDetached: (options?: object) => void,
 *                        contains: (node: unknown) => boolean, pressedKey: () => (KeyboardEvent | null) } }} handlers
 *        fileMenu: Kontextmenü der Zeilen
 */
export function createGitStatus({ button, panel }, {
  send, onOpen, onDiff, onClosed, canRestore, doc = globalThis.document, win = globalThis, fileMenu, overlays = null,
} = {}) {
  const symbolEl = button.querySelector ? button.querySelector('.status-symbol') : null;
  const valueEl = button.querySelector ? button.querySelector('.status-value') : null;
  const symbolNode = symbolEl ?? button.childNodes[0];
  const valueNode = valueEl ?? button.childNodes[1];
  const countEl = button.querySelector ? button.querySelector('.wb-count') : null;
  const arrowsEl = button.querySelector ? button.querySelector('.status-git-arrows') : null;

  // ---------- Vorlage ----------
  // Kopf: Branch-Symbol, „Branch“ für Screenreader, dann der Text aus gitRows.
  const titleText = el('span', { className: 'git-panel__title-text' });
  const title = el('span', { className: 'git-panel__title' },
    branchIcon(), el('span', { className: 'visually-hidden', text: filesTexts.git.branchWord }), titleText);
  const heading = el('h3', { className: 'files-group__head git-panel__heading' });
  const list = el('div', { className: 'git-panel__list', attrs: { role: 'list', 'aria-label': filesTexts.git.panelLabel } });
  const more = el('p', { className: 'git-panel__more' });
  const empty = el('p', { className: 'files-empty' });
  const commitsHead = el('h3', { className: 'files-group__head', text: filesTexts.git.recentCommits });
  const commitList = el('div', { className: 'git-panel__commits', attrs: { role: 'list', 'aria-label': filesTexts.git.recentCommits } });
  const hint = el('p', { className: 'files-hint' });
  panel.replaceChildren(
    el('div', { className: 'git-panel__head' }, title),
    el('div', { className: 'git-panel__body' }, heading, list, more, empty, commitsHead, commitList, hint));

  const rows = new Map(); // Schlüssel → { node, main, symbol, dir, name, tag, who, row }
  let snapshot = null;
  let label = gitLabel(null);
  let open = false;
  // Stufe B: offen und Lage für das Register der Überdeckung.
  if (overlays) overlays.track(() => open, () => panel.getBoundingClientRect());
  let previous = null; // Element mit dem Fokus vor dem Öffnen
  let shown = null; // zuletzt gezeigte Anordnung (Schlüssel)
  let activeKey = null;
  let hovering = false;
  // Kontextmenü an einer Zeile offen: Anordnung halten; schließt es, nach Pfad wie nach pointerleave.
  const menuHold = createMenuHold(() => {
    if (open && !frozen()) render({ hold: false });
  });
  let commitsKey = null;
  let symbolIcon = null; // Branch-Symbol im Knopf (einmal gebaut)
  let held = null; // letztes keydown in der Liste bis zu seinem keyup

  // ---------- Aktionszeile ----------
  const actionButton = (text, handler) => {
    const node = el('button', { className: 'button file-action', text, attrs: { type: 'button' } });
    onPress(node, ev => {
      const record = activeKey !== null ? rows.get(activeKey) : null;
      if (record) handler(record.row, ev);
    });
    return node;
  };
  const diffButton = actionButton(filesTexts.menu.diff, (row, ev) => { if (onDiff) onDiff(row.path, ev); });
  const editorButton = actionButton(agentDetailTexts.openInEditor, row => send('open-file', { path: row.path, line: 1 }));
  const revealButton = actionButton(agentDetailTexts.workfiles.revealInExplorer, row => send('reveal-file', { path: row.path }));
  const actions = el('div', { className: 'file-actions', attrs: { role: 'group' } }, diffButton, editorButton, revealButton);

  function fillActions(record) {
    const { row } = record;
    setAttr(actions, 'aria-label', agentDetailTexts.workfiles.actionsFor({ path: row.relPath }));
    setHidden(diffButton, !row.canDiff);
    setHidden(editorButton, !row.canOpen);
    setHidden(revealButton, !row.canOpen && !row.folder);
  }

  function setActive(key) {
    const record = key !== null ? rows.get(key) ?? null : null;
    const previousRecord = activeKey !== null ? rows.get(activeKey) ?? null : null;
    if (previousRecord !== null && previousRecord !== record) setClass(previousRecord.node, 'file-row');
    activeKey = record !== null ? key : null;
    if (record === null) {
      if (actions.parentNode) actions.remove();
      return;
    }
    setClass(record.node, 'file-row file-row--active');
    fillActions(record);
    if (actions.parentNode !== record.node) record.node.append(actions);
  }

  // ---------- Zeilen ----------
  function press(key, ev) {
    setActive(key);
    const record = rows.get(key);
    if (!record) return;
    const { row } = record;
    if (row.folder) send('reveal-file', { path: row.path });
    else if (!row.canOpen) { if (onDiff) onDiff(row.path, ev); }
    else if (onOpen) onOpen({ path: row.path, line: 1, query: null }, ev);
  }

  function makeRow(key) {
    const symbol = el('span', { className: 'file-row__symbol', attrs: { 'aria-hidden': 'true' } });
    const dir = el('span', { className: 'file-row__dir' });
    const name = el('span', { className: 'file-row__name' });
    const tag = el('span', { className: 'file-tag' });
    const who = el('span', { className: 'git-row__who' });
    const main = el('button', { className: 'file-row__main', attrs: { type: 'button' } },
      symbol, el('span', { className: 'file-row__path' }, dir, name), tag, who);
    const node = el('div', { className: 'file-row', attrs: { role: 'listitem' }, dataset: { key } }, main);
    onPress(main, ev => press(key, ev));
    main.addEventListener('focusin', () => setActive(key));
    return { node, main, symbol, dir, name, tag, who, row: null };
  }

  function fill(record, row) {
    record.row = row;
    const { dir, name } = splitPath(row.relPath);
    setIcon(record.symbol, row.icon, { size: 'small' });
    setData(record.symbol, 'kind', KINDS.has(row.kind) ? row.kind : 'modified');
    setText(record.dir, dir);
    setText(record.name, name);
    setText(record.tag, row.staged);
    setHidden(record.tag, row.staged === '');
    setText(record.who, row.who);
    setClass(record.who, row.unassigned ? 'git-row__who git-row__who--none' : 'git-row__who');
    setAttr(record.main, 'title', row.title);
    const parts = [row.staged, row.who].filter(part => part !== '');
    setAttr(record.main, 'aria-label', `${row.kindLabel}: ${row.relPath}, ${parts.join(', ')}`);
    if (activeKey !== null && rows.get(activeKey) === record) fillActions(record);
  }

  function rowKeyOf(node) {
    for (const [key, record] of rows) if (record.node.contains(node)) return key;
    return null;
  }

  /** Die Zeile mit dem Fokus ist verschwunden: nächste der vorigen Anordnung, sonst die vorige, sonst die Liste. */
  function refocusAfterLoss(order, lostKey) {
    const at = order.indexOf(lostKey);
    let next = null;
    for (let i = at + 1; at >= 0 && next === null && i < order.length; i++) next = rows.get(order[i]) ?? null;
    for (let i = at - 1; at >= 0 && next === null && i >= 0; i--) next = rows.get(order[i]) ?? null;
    if (next !== null) next.main.focus({ preventScroll: true });
    else panel.focus({ preventScroll: true });
  }

  function renderCommits(commits) {
    const key = JSON.stringify(commits);
    if (key === commitsKey) return;
    commitsKey = key;
    commitList.replaceChildren(...commits.map(commit => el('div', { className: 'git-commit', attrs: { role: 'listitem' } },
      el('span', { className: 'git-commit__hash', text: commit.hash }), ' ',
      el('span', { className: 'git-commit__subject', text: commit.subject }))));
    setHidden(commitsHead, commits.length === 0);
    setHidden(commitList, commits.length === 0);
  }

  /** Anordnung festhalten: Maus über der sichtbaren Liste oder Kontextmenü an einer Zeile offen. */
  function frozen() {
    if (hovering && !(list.clientHeight > 0)) hovering = false;
    return hovering || menuHold.held();
  }

  function render({ hold = frozen() } = {}) {
    const view = gitRows(snapshot);
    setText(titleText, view.title);
    setText(heading, view.heading);
    setHidden(heading, view.empty !== '');
    let ordered = view.rows;
    if (hold && shown) ordered = holdOrder({ rows: shown }, { rows: view.rows }, keyOf).rows;

    const focused = doc.activeElement;
    const keep = focused && list.contains(focused) ? focused : null;
    const keepKey = keep !== null ? rowKeyOf(keep) : null;
    const before = keepKey !== null && shown ? shown.slice() : null;
    const seen = new Set();
    const nodes = [];
    for (const row of ordered) {
      const key = keyOf(row);
      if (seen.has(key)) continue;
      seen.add(key);
      let record = rows.get(key);
      if (!record) {
        record = makeRow(key);
        rows.set(key, record);
      }
      fill(record, row);
      nodes.push(record.node);
    }
    placeInOrder(list, nodes);
    for (const [key, record] of rows) {
      if (seen.has(key)) continue;
      if (key === activeKey) setActive(null);
      record.node.remove();
      rows.delete(key);
    }
    shown = nodes.map(node => node.dataset.key);
    setText(more, view.more);
    setHidden(more, view.more === '');
    setText(empty, view.empty);
    setHidden(empty, view.empty === '');
    renderCommits(view.commits);
    setText(hint, view.hint);
    setHidden(hint, view.hint === '');
    if (keep !== null && doc.activeElement !== keep && list.contains(keep)) keep.focus({ preventScroll: true });
    else if (keep !== null && !list.contains(keep) && before !== null) refocusAfterLoss(before, keepKey);
    // Zeile des offenen Kontextmenüs verschwunden: Menü zu.
    if (fileMenu) fileMenu.closeIfDetached();
  }

  // ---------- Kontextmenü ----------

  /** Druck oder Fokus im Kontextmenü der Liste: zählt als „in der Liste“. */
  const inMenu = node => !!fileMenu && fileMenu.contains(node);

  /** Zeile, deren Knopf `target` ist oder enthält (nie die Aktionszeile), sonst null. */
  function findRow(target) {
    for (let node = target; node && node !== list; node = node.parentNode) {
      const holder = node.parentNode;
      const key = holder && holder.dataset ? holder.dataset.key : undefined;
      const record = key !== undefined ? rows.get(key) : undefined;
      if (record && record.main === node) {
        const { row } = record;
        return {
          key,
          row: { list: 'git', path: row.path, relPath: row.relPath, line: 1, canDiff: row.canDiff, canOpen: row.canOpen, folder: row.folder },
          anchor: node,
        };
      }
    }
    return null;
  }

  if (fileMenu) {
    attachListMenu(list, {
      find: findRow,
      show: (found, place) => {
        const order = shown ? shown.slice() : [];
        // Anordnung halten, bis dieses Menü schließt (createMenuHold, context-menu.js).
        menuHold.show(Object.assign({}, place, { anchor: found.anchor, fallback: () => refocusAfterLoss(order, found.key) }),
          spec => fileMenu.show(found.row, spec));
      },
      doc,
    });
  }

  // ---------- Knopf ----------
  /** Symbole im Knopf: das Branch-Symbol (einmal gebaut, bleibt stehen) und bei einem Fehler oder zu altem git das Symbol aus ICONS
   *  (next.mark: error bzw. warn; Wort steht im Wert). Nur bei einer Änderung neu gesetzt. */
  let markName = null;
  let markIcon = null;
  function drawSymbol(next) {
    if (!symbolNode) return;
    const branch = next.icon === BRANCH_ICON ? (symbolIcon ??= branchIcon()) : null;
    if (next.mark !== markName) {
      markName = next.mark;
      markIcon = markName ? icon(markName) : null;
    }
    const wanted = [branch, markIcon].filter(Boolean);
    const nodes = symbolNode.childNodes;
    if (nodes.length === wanted.length && wanted.every((node, at) => nodes[at] === node)) return;
    symbolNode.replaceChildren(...wanted);
  }

  // ---------- Öffnen und Schließen ----------
  function place() {
    if (typeof button.getBoundingClientRect !== 'function' || !panel.style) return;
    const rect = button.getBoundingClientRect();
    const root = doc.documentElement;
    const width = root && root.clientWidth > 0 ? root.clientWidth : win.innerWidth;
    const own = panel.offsetWidth > 0 ? panel.offsetWidth : 0;
    let left = Math.round(rect.left);
    if (Number.isFinite(width) && width > 0) left = Math.min(left, width - own - EDGE);
    panel.style.left = `${Math.max(EDGE, left)}px`;
  }

  function openPanel() {
    if (open || !label.clickable) return;
    open = true;
    previous = doc.activeElement;
    hovering = false;
    held = null;
    setHidden(panel, false);
    setAttr(button, 'aria-expanded', 'true');
    render({ hold: false });
    place();
    if (overlays) overlays.changed();
    const first = shown && shown.length > 0 ? rows.get(shown[0]) : null;
    if (first) first.main.focus({ preventScroll: true });
    else panel.focus({ preventScroll: true });
  }

  function restorable(node) {
    if (!node || node === doc.body || node === doc.documentElement || node.isConnected === false) return false;
    if (panel.contains(node)) return false;
    if (typeof node.getClientRects === 'function' && node.getClientRects().length === 0) return false;
    return !canRestore || canRestore(node) === true;
  }

  /** Schließt die Liste; lag der Fokus in ihr, zurück auf das Element von vorher, sonst onClosed(trigger). */
  function closePanel(trigger) {
    if (!open) return;
    open = false;
    // Ein Fokus im Kontextmenü einer Zeile zählt als Fokus in der Liste.
    const inside = panel.contains(doc.activeElement) || inMenu(doc.activeElement);
    setHidden(panel, true);
    if (overlays) overlays.changed();
    // Kontextmenü einer Zeile zu, ohne seine Fokusregel (sie führte auf eine jetzt verborgene Zeile): den Fokus gibt die
    // Liste unten zurück. Erst nach dem Verbergen – dann gilt sein Anker als verborgen.
    if (fileMenu) fileMenu.closeIfDetached({ refocus: false });
    setAttr(button, 'aria-expanded', 'false');
    hovering = false;
    held = null;
    const back = previous;
    previous = null;
    if (!inside) return;
    if (restorable(back) && typeof back.focus === 'function') {
      back.focus({ preventScroll: true });
      if (doc.activeElement === back) return;
    }
    if (onClosed) onClosed(trigger);
  }

  // ---------- Ereignisse ----------
  onPress(button, ev => {
    if (open) closePanel(ev);
    else openPanel();
  });

  panel.addEventListener('keydown', ev => {
    if (windowKeyAction(ev) === 'close' || ev.isComposing) return; // Alt+F4: das Fenster schließt wie sonst
    held = ev;
    const bare = !ev.ctrlKey && !ev.altKey && !ev.metaKey;
    if (ev.key === 'Escape' && bare && !ev.shiftKey) {
      ev.preventDefault();
      ev.stopPropagation();
      if (!ev.repeat) closePanel(ev);
      return;
    }
    if (ev.key === 'Tab' && bare) {
      ev.preventDefault();
      const all = focusables();
      // Leere Liste: kein Knopf – der Fokus bleibt auf der Liste selbst.
      if (all.length === 0) {
        if (doc.activeElement !== panel) panel.focus({ preventScroll: true });
        return;
      }
      const at = all.indexOf(doc.activeElement);
      const step = ev.shiftKey ? -1 : 1;
      const next = at < 0 ? (ev.shiftKey ? all.length - 1 : 0) : (at + step + all.length) % all.length;
      all[next].focus({ preventScroll: true });
      return;
    }
    if (NAV_KEYS.has(ev.key) && bare && !ev.shiftKey) {
      const order = shown ?? [];
      const current = rowKeyOf(doc.activeElement);
      if (current === null || doc.activeElement !== rows.get(current).main) return;
      const target = moveFocus(order, current, ev.key);
      if (target === null) return;
      ev.preventDefault();
      rows.get(target).main.focus({ preventScroll: true });
    }
  });

  /** Sichtbare Knöpfe der Liste in Dokumentreihenfolge (Tab rundum). */
  function focusables() {
    const out = [];
    const walk = node => {
      for (const child of node.childNodes) {
        if (child.nodeType !== 1 || child.hidden) continue;
        if (child.tagName === 'BUTTON' && !child.disabled) out.push(child);
        walk(child);
      }
    };
    walk(panel);
    return out;
  }

  // Losgelassen: kein gehaltenes keydown mehr (das keyup kommt in der Liste an, solange sie offen ist und den Fokus hat).
  panel.addEventListener('keyup', ev => { if (held !== null && ev.code === held.code) held = null; });

  list.addEventListener('pointerenter', () => { hovering = true; });
  list.addEventListener('pointerleave', () => {
    hovering = false;
    // Maus ins Kontextmenü einer Zeile: Anordnung bleibt, bis es schließt (menuHold oben).
    if (open && !menuHold.held()) render({ hold: false });
  });

  if (typeof doc.addEventListener === 'function') {
    // Druck daneben (Erfassung, vor dem Fokuswechsel des Browsers): zu, Fokus zurück; der Druck selbst wirkt danach.
    // Ein Druck im Kontextmenü einer Zeile zählt als Druck in der Liste.
    doc.addEventListener('pointerdown', ev => {
      if (!open || panel.contains(ev.target) || button.contains(ev.target) || inMenu(ev.target)) return;
      closePanel(null);
    }, true);
    // Fokus außerhalb (Kürzel, anderer Code): zu, ohne ihn zu bewegen. Der Fokus im Kontextmenü einer Zeile bleibt „in
    // der Liste“.
    doc.addEventListener('focusin', ev => {
      if (!open || panel.contains(ev.target) || ev.target === button || inMenu(ev.target)) return;
      closePanel(null);
    });
  }
  if (win && typeof win.addEventListener === 'function') {
    win.addEventListener('resize', () => closePanel(null));
    // Ohne Fenster kommt das keyup nie: das gemerkte keydown gilt nicht mehr (sonst wartete main.js auf ein Loslassen).
    win.addEventListener('blur', () => { held = null; });
  }

  return {
    /** Nachricht git: Knopf nachziehen, offene Liste abgleichen; verborgen oder gesperrt → Liste zu. */
    update(next) {
      snapshot = next && typeof next === 'object' ? next : null;
      label = gitLabel(snapshot);
      const focusedButton = doc.activeElement === button;
      setHidden(button, label.hidden);
      // aria-disabled statt disabled: ein gesperrter Knopf bleibt mit der Tastatur erreichbar (Hinweis im Tooltip und in
      // der Beschriftung), und ein Mausklick darauf nimmt dem Terminal den Fokus nicht (pointer-focus.js lässt
      // disabled-Knöpfe aus).
      if (label.clickable) dropAttr(button, 'aria-disabled');
      else setAttr(button, 'aria-disabled', 'true');
      setData(button, 'state', label.state);
      if (button.title !== label.title) button.title = label.title;
      setAttr(button, 'aria-label', label.hidden ? 'Git' : `Git: ${label.title.split('\n').join(', ')}`);
      drawSymbol(label);
      // im Wert nur der Name (er kürzt nach CSS), Zahl und Pfeile stehen dahinter und bleiben sichtbar.
      if (valueNode) setText(valueNode, label.name);
      if (countEl) {
        setHidden(countEl, label.count === 0);
        if (label.count > 0) setText(countEl, String(label.count));
      }
      if (arrowsEl) {
        setHidden(arrowsEl, label.arrows === '');
        if (label.arrows !== '') setText(arrowsEl, label.arrows);
      }
      // Gehaltene Taste der Liste oder – Fokus im Kontextmenü einer Zeile – des Menüs: mit dem keydown als Auslöser geht der Fokus erst nach
      // dem Loslassen ins Terminal (main.js, Weg 'release'); die Wiederholungen erreichen Claude nicht (das Menü
      // verschluckt sie bis zum keyup).
      // Liegt der Fokus im Menü, zählt nur dessen Taste: held der Liste kann dann veraltet sein.
      if (!label.clickable) closePanel(inMenu(doc.activeElement) ? fileMenu.pressedKey() : held);
      else if (open) render();
      // Der Knopf mit dem Fokus ist verschwunden: nicht ins Nichts, sondern in die aktive Ansicht.
      if (focusedButton && label.hidden && onClosed) onClosed(null);
    },
    /** Schließt die Liste (main.js nach onOpen/onDiff); trigger wie bei onClosed. */
    close(trigger) {
      closePanel(trigger);
    },
    isOpen: () => open,
  };
}
