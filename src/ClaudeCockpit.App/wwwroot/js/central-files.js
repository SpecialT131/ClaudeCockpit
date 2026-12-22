// central-files.js – Bereich „Dateien“ der Zentrale: Suche, Trefferliste, „Nicht committet“ und Vorschau je Projekt
// Stand: 2026-12-22

import { dropAttr, el, onPress, placeInOrder, scrollWithin, setAttr, setClass, setData, setHidden, setText } from './dom.js';
import { attachListMenu, createMenuHold } from './context-menu.js';
import { fileKind, pathKey } from './file-kinds.js';
import { createFolderSearch } from './folder-search.js';
import { holdOrder } from './workfile-format.js';
import { createPreviewPane } from './preview-pane.js';
import { followFocus } from './central-roll.js';
import { headDiffView } from './preview-text.js';
import { branchIcon } from './icons.js';
import { centralFilesTexts as T } from './texts/central-files.js';
import {
  FILES_DRAW_MS, FILES_ICONS, FILES_PREVIEW_DELAY_MS, FILES_SEARCH_DELAY_MS, FILES_TEXTS as TEXTS, filesListView, filesStatus,
  gitKinds, groupedLabel, linkPlan, openLineOf, previewPlan, splitRelPath,
} from './central-files-format.js';

const isText = value => typeof value === 'string' && value !== '';
const plainKey = ev => !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.isComposing;

/**
 * Bereich „Dateien“ in root (main#central-files; Vertrag und Regeln im Kopf).
 */
export function createCentralFiles(root, {
  send, doc = globalThis.document, fileMenu = null, renderer = null, log = null, onEscape = () => {}, onKey = null,
  onHide = () => {}, setTimer = (fn, ms) => setTimeout(fn, ms), clearTimer = id => clearTimeout(id),
} = {}) {
  const post = (type, fields) => send(type, fields);
  const icon = (code, cls = 'wb-icon') => el('span', { className: cls, attrs: { 'aria-hidden': 'true' }, text: code });
  const active = () => (doc ? doc.activeElement : null);

  // ---------- Gerüst (feste Vorlage) ----------
  const emptyIcon = icon(FILES_ICONS.folder, 'wb-icon wb-icon--large');
  const emptyTitle = el('h1', { className: 'wb-empty__title' });
  const emptyText = el('p', { className: 'wb-empty__text' });
  const emptyBox = el('div', { className: 'wb-empty' }, emptyIcon, emptyTitle, emptyText);
  const missingTitle = el('b', { className: 'wb-callout__title', text: TEXTS.missingTitle });
  const hideButton = el('button', { className: 'wb-btn', attrs: { type: 'button' } }, el('span', { className: 'wb-btn__label', text: TEXTS.hide }));
  const missing = el('div', { className: 'wb-callout wb-callout--warn', dataset: { level: 'warn' } }, icon(FILES_ICONS.warn),
    el('div', { className: 'wb-callout__body' }, missingTitle, el('p', { className: 'wb-callout__text', text: TEXTS.missingText }),
      el('div', { className: 'wb-actions' }, hideButton)));
  const emptyPad = el('div', { className: 'wb-files__pad' }, emptyBox);

  const nameNode = el('h1', { className: 'wb-files__name' });
  const pathChipText = el('span', { className: 'wb-chip__text wb-mono' });
  const pathChip = el('span', { className: 'wb-chip wb-chip--path' }, pathChipText);
  const branchText = el('span', { className: 'wb-chip__text wb-mono' });
  const branchChip = el('span', { className: 'wb-chip wb-chip--branch' }, branchIcon(), branchText);
  const changedChip = el('span', { className: 'wb-chip wb-chip--changes' }, el('span', { className: 'wb-chip__text' }));
  const revealButton = el('button', { className: 'wb-btn', attrs: { type: 'button' }, dataset: { act: 'files-reveal' } },
    icon(FILES_ICONS.explorer), el('span', { className: 'wb-btn__label', text: TEXTS.reveal }));
  const head = el('div', { className: 'wb-files__head' },
    el('span', { className: 'wb-files__badge', attrs: { 'aria-hidden': 'true' } }, icon(FILES_ICONS.folder)),
    nameNode, el('div', { className: 'wb-chips' }, pathChip, branchChip, changedChip), el('span', { className: 'wb-flex' }), revealButton);

  const input = el('input', { className: 'wb-search__input', attrs: { id: 'central-files-search', type: 'search', placeholder: TEXTS.placeholder,
    'aria-label': TEXTS.searchName, 'aria-keyshortcuts': 'Control+Shift+F', autocomplete: 'off', spellcheck: 'false' } });
  const kbd = el('span', { className: 'wb-kbd', attrs: { 'aria-hidden': 'true' }, text: TEXTS.shortcut });
  const clearButton = el('button', { className: 'wb-iconbtn wb-iconbtn--small', attrs: { type: 'button', 'aria-label': TEXTS.clear, title: TEXTS.clearTitle } },
    icon(FILES_ICONS.close, 'wb-icon wb-icon--small'));
  const searchBox = el('div', { className: 'wb-search', attrs: { role: 'search' } }, icon(FILES_ICONS.search), input, kbd, clearButton);
  const statusIcon = icon(FILES_ICONS.error);
  const statusText = el('span', { className: 'wb-fstatus__text' });
  const status = el('p', { className: 'wb-fstatus', attrs: { id: 'central-files-status' } }, statusIcon, statusText);
  const live = el('span', { className: 'visually-hidden', attrs: { role: 'status' } });
  const bar = el('div', { className: 'wb-files__bar' }, searchBox, status, live);

  const tree = el('div', { className: 'wb-ftree', attrs: { id: 'central-files-tree', role: 'tree', 'aria-label': T.treeLabel, tabindex: '-1' } });
  // Satz der leeren Liste: Text und, beim Fehler, das Symbol EA39; bei keinen Treffern und beim Fehler
  // aria-hidden (die Statuszeile meldet denselben Satz schon über role="status").
  const listNoteIcon = icon(FILES_ICONS.error);
  const listNoteText = el('span', { className: 'wb-flist-empty__text' });
  const listNote = el('p', { className: 'wb-flist-empty' }, listNoteIcon, listNoteText);
  listNoteIcon.hidden = true;
  const listCol = el('div', { className: 'wb-flist', attrs: { id: 'central-files-list' } }, tree, listNote);

  const cardIcon = icon(FILES_ICONS.doc, 'wb-icon wb-icon--large');
  const cardTitle = el('h2', { className: 'wb-prev__title-text' });
  const cardText = el('p', { className: 'wb-prev__text' });
  const cardEdit = el('button', { className: 'wb-btn wb-btn--primary', attrs: { type: 'button' } }, icon(FILES_ICONS.edit),
    el('span', { className: 'wb-btn__label', text: TEXTS.edit }));
  const cardReveal = el('button', { className: 'wb-btn', attrs: { type: 'button' } }, icon(FILES_ICONS.explorer),
    el('span', { className: 'wb-btn__label', text: TEXTS.reveal }));
  const cardActions = el('div', { className: 'wb-actions' }, cardEdit, cardReveal);
  const card = el('div', { className: 'wb-prev__state', attrs: { tabindex: '-1' } }, cardIcon, cardTitle, cardText, cardActions);
  const layer = el('div', { className: 'preview-layer wb-prev__layer' });
  layer.hidden = true;
  const prev = el('section', { className: 'wb-prev', attrs: { id: 'central-files-preview', 'aria-label': TEXTS.preview } }, card, layer);
  const split = el('div', { className: 'wb-files__split' }, listCol, prev);
  const filesBox = el('div', { className: 'wb-files' }, head, bar, split);
  split.dataset.pick = 'none';

  // Untereinander rollt .wb-files: Fokus in Liste oder Vorschau rollt bis zur Teilung, in Kopf oder Suchleiste an den
  // Anfang (beim Mausklick erst nach dem Loslassen). Nebeneinander gibt es nichts zu rollen.
  followFocus(filesBox, { split, tops: [head, bar], doc, defer: fn => setTimer(fn, 0) });

  filesBox.hidden = true;
  root.replaceChildren(emptyPad, filesBox);

  // ---------- Zustand ----------
  let shown = false;
  let target = { kind: 'none' };
  let hostFolder = null;
  let lastHostKey = null;
  let lastHostFolder; // undefined: noch kein update
  let bound; // Ordner der Auswahl, zu dem Suche und gewählte Datei gehören (undefined: noch keiner)
  let awaitReady = false; // nach central-files lost: erst nach ready wieder fragen
  let held = null; // search-Anfrage, die auf die Auswahl des Hosts wartet
  let sentId = null; // Kennung der zuletzt an den Host gesendeten Suche
  let quiet = false; // Neustart ohne search ''
  let paused = false;
  let gitBound = false; // git gehört zur Gruppe des Hosts
  let git = null;
  let selected = null; // Schlüssel der gewählten Zeile
  let tab = null; // { id, request, path, folder, selected }
  let pending = null; // Reiter, der auf die Auswahl des Hosts wartet: { request }
  let cardRow = null; // Zeile der Karte (Programmdatei, Ordner)
  let cardKind = 'none'; // 'none' (keine Datei), 'program', 'folder', null (Reiter)
  let tabSeq = 0;
  let previewTimer = null;
  let drawTimer = null;
  let drawDirty = false;
  let announced = null;
  let hovering = false;
  let shownOrder = null; // { gruppe: Schlüssel[] } der gezeichneten Liste
  let shownMode = null; // 'git' | Kennung der Suche
  let rows = []; // gezeichnete Zeilen in Reihenfolge (Ebene 1 und 2)
  let focusWish = null; // Zeile mit dem Fokus, die beim Laden wegfiel: der Fokus kommt mit dem nächsten Stand zurück
  let listEmpty = false; // die Liste hat keine wählbare Zeile und lädt nicht
  let lastSig = null; // gezeigt, Ziel und Ordner des Hosts beim letzten update (nur bei Änderung neu zeichnen)
  const byKey = new Map();
  const records = new Map(); // Schlüssel → { node, sig }
  // Kontextmenü an einer Zeile offen: Anordnung halten; schließt es, neu wie nach pointerleave (createMenuHold).
  const menuHold = createMenuHold(() => {
    if (!frozen()) drawList();
  });

  const isFolderShown = () => target.kind === 'folder' && target.exists !== false;
  const canSend = () => shown && isFolderShown() && target.folderKey === hostFolder && !awaitReady;
  /** git des Hosts, wenn er zur Auswahl der Seite passt, sonst null (Liste „Lade …“). */
  const visibleGit = () => (gitBound && git && target.kind === 'folder' && target.folderKey === hostFolder ? git : null);

  // ---------- Suche ----------
  const searchSend = (type, fields) => {
    if (type !== 'search') {
      post(type, fields);
      return;
    }
    if (!isText(fields.query)) {
      held = null;
      if (!quiet && sentId !== null) post(type, fields);
      sentId = null;
      return;
    }
    if (canSend()) {
      post(type, fields);
      sentId = fields.id;
    } else {
      held = fields;
    }
  };
  const search = createFolderSearch({ send: searchSend, setTimer, clearTimer, delayMs: FILES_SEARCH_DELAY_MS, onChange: () => scheduleDraw() });

  /** Suche mit neuer Kennung und demselben Text (Wechsel, lost); gesendet erst bei passender Auswahl, ohne search ''. */
  function restartSearch() {
    held = null;
    paused = false;
    quiet = true;
    try {
      search.input('');
    } finally {
      quiet = false;
    }
    if (isText(input.value.trim())) {
      search.input(input.value);
      search.flush();
    }
  }

  // ---------- Vorschau ----------
  const pane = createPreviewPane(layer, {
    send: (type, fields) => post(type, fields),
    openPath: request => openLinked(request),
    requestDiff: (source, path) => { if (source === 'head') post('git-diff', { path }); },
    onKey: ev => frameKey(ev),
    renderer,
    root: () => (target.kind === 'folder' ? target.folder : null),
    log: (level, text) => { if (log) log(level, text); },
    sessionSource: false,
    surface: 'central',
    look: {
      title: 'split', iconClass: 'wb-icon', markNumber: true,
      icons: { edit: FILES_ICONS.edit, reveal: FILES_ICONS.explorer, copy: FILES_ICONS.copy, copied: FILES_ICONS.check },
      // Blöcke der „Änderungen“: Symbol der Art statt Zeichen, Knopf mit Symbol, bei einem Block ohne eigenen Knopf.
      changes: { editIcon: FILES_ICONS.edit, dropSingleEdit: true },
      // Fehlt die Datei (gelöscht, nicht gefunden), kein „Im Editor öffnen“; die Hinweiszeile ohne Knöpfe, der
      // Kopf trägt dieselben; Suchtext eines Inhaltstreffers passiv markiert.
      editGate: true, noteActions: false, highlight: true,
    },
  });

  function setRegionName(name) {
    setAttr(prev, 'aria-label', isText(name) ? `${TEXTS.preview}: ${name}` : TEXTS.preview);
  }

  function dropTab() {
    if (tab) {
      if (canSend()) pane.closeTab(tab.id);
      else pane.releaseTab(tab.id);
    }
    tab = null;
    pending = null;
    layer.hidden = true;
  }

  function showCard(kind, row = null) {
    dropTab();
    cardKind = kind;
    cardRow = row;
    drawCard();
  }

  /** data-pick der Teilung: ohne gewählte Datei nimmt die Liste untereinander die Höhe. */
  const markPick = () => setData(split, 'pick', cardKind === 'none' ? 'none' : 'some');

  function drawCard() {
    markPick();
    const on = cardKind !== null;
    setHidden(card, !on);
    if (!on) {
      if (tab) setRegionName(splitRelPath(tab.path).name);
      return;
    }
    const path = cardRow ? cardRow.path : '';
    const name = cardRow ? splitRelPath(cardRow.relPath ?? path).name : '';
    if (cardKind === 'program') {
      setText(cardIcon, FILES_ICONS.program);
      setText(cardTitle, TEXTS.program);
      setText(cardText, TEXTS.programText);
    } else if (cardKind === 'folder') {
      setText(cardIcon, FILES_ICONS.folder);
      setText(cardTitle, name);
      setText(cardText, TEXTS.folderText);
    } else {
      setText(cardIcon, FILES_ICONS.doc);
      setText(cardTitle, TEXTS.noFile);
      // Hat die Liste keine wählbare Zeile (außer beim Laden), zeigt die Karte, wo es weitergeht.
      setText(cardText, listEmpty ? TEXTS.noFileSearch : TEXTS.noFileText);
    }
    setHidden(cardActions, cardKind === 'none');
    setHidden(cardEdit, cardKind !== 'program');
    setHidden(cardReveal, cardKind !== 'folder');
    setRegionName(cardKind === 'none' ? '' : name);
  }

  function openNow(request) {
    const id = `z${++tabSeq}`;
    tab = { id, request, path: request.path, folder: bound, selected };
    pending = null;
    cardKind = null;
    drawCard();
    layer.hidden = false;
    // Kopf vor der ersten Antwort (und für Programmdateien ohne Lesen): der relative Pfad der Zeile, sonst stünde der volle
    // Pfad dort (preview-pane.js liest ihn aus den „Workfiles“; hasChanges false, es gibt keine Quelle „In der Sitzung“).
    pane.syncWorkfiles(isText(request.relPath)
      ? new Map([[pathKey(request.path), { path: request.path, relPath: request.relPath, hasChanges: false, lastChanged: null }]]) : new Map());
    pane.openTab(id, request);
    pane.show(id);
    setRegionName(splitRelPath(request.path).name);
  }

  /** Zeigt eine Datei in der Vorschau; ein Reiter für denselben Pfad und dieselbe Ansicht nimmt nur Zeile und Suche. */
  function showRequest(request) {
    if (tab && pathKey(tab.path) === pathKey(request.path) && (tab.request.view ?? 'preview') === (request.view ?? 'preview')) {
      tab.request = { ...tab.request, ...request };
      tab.selected = selected;
      pane.reveal(tab.id, request);
      return;
    }
    dropTab();
    if (canSend()) openNow(request);
    else {
      pending = { request };
      cardKind = null;
      drawCard();
    }
  }

  function gitKindOf(path) {
    const kind = gitKinds(visibleGit()).get(pathKey(path));
    return kind === undefined ? null : kind;
  }

  function previewRow(row) {
    if (!row) return;
    const plan = previewPlan(row, { query: search.state.query, gitKind: row.git ? row.git.kind : gitKindOf(row.path) });
    if (!plan) return;
    if (plan.kind === 'tab') showRequest({ ...plan.request, relPath: row.relPath, highlight: plan.request.highlight ?? null });
    else showCard(plan.kind, row);
  }

  /** Datei-Link aus der Markdown-Vorschau: dieselbe Regel wie eine Zeile; der Host prüft den Ordner. */
  function openLinked(request) {
    const plan = linkPlan(request, { gitKind: request && isText(request.path) ? gitKindOf(request.path) : null });
    if (!plan) return;
    const hadFocus = !!active() && prev.contains(active());
    selected = null;
    markSelection();
    if (plan.kind === 'tab') showRequest({ ...plan.request, highlight: null });
    else showCard(plan.kind, { path: request.path, relPath: request.path });
    // Der alte Reiter samt Rahmen ist weg und mit ihm der Fokus: er geht an das Neue, nie auf body.
    if (hadFocus && !prev.contains(active())) refocusPreview();
  }

  /** Fokus an die Stelle der Vorschau, die jetzt da ist: Reiter, Karte, sonst die Liste (nie ins Nichts). */
  function refocusPreview() {
    if (tab && !layer.hidden) pane.focus();
    else if (!card.hidden) card.focus({ preventScroll: true });
    else focusTree();
  }

  // ---------- Liste ----------

  function frozen() {
    return hovering || menuHold.held();
  }

  function makeRecord(row) {
    const node = el('div', { className: row.level === 2 ? 'wb-frow wb-frow--hit' : 'wb-frow',
      attrs: { role: 'treeitem', 'aria-level': String(row.level), 'aria-selected': 'false', tabindex: '-1' }, dataset: { key: row.key, path: row.path } });
    return { node, sig: null };
  }

  function partNodes(parts) {
    return parts.map(part => (part.mark ? el('mark', { className: 'wb-match', text: part.text }) : part.text));
  }

  function fillRecord(record, row) {
    const sig = JSON.stringify([row.label, row.nameParts, row.parts, row.git, row.note, row.icon, row.relPath, row.line]);
    if (sig === record.sig) return;
    record.sig = sig;
    const node = record.node;
    setAttr(node, 'aria-label', row.label);
    node.dataset.path = row.path;
    if (row.level === 2) {
      setAttr(node, 'title', T.rows.lineTitle({ line: row.line }));
      node.replaceChildren(el('span', { className: 'wb-frow__ln', attrs: { 'aria-hidden': 'true' }, text: String(row.line) }),
        el('span', { className: 'wb-frow__snip', attrs: { 'aria-hidden': 'true' } }, ...partNodes(row.parts)));
      return;
    }
    setAttr(node, 'title', row.relPath);
    // Ohne Abstandhalter: der Ordner nimmt nur den Rest und verschwindet zuerst, der Name behält mindestens 6 em.
    const parts = [icon(row.icon), el('span', { className: 'wb-frow__name', attrs: { 'aria-hidden': 'true' } }, ...partNodes(row.nameParts)),
      el('span', { className: 'wb-frow__dir', attrs: { 'aria-hidden': 'true' }, text: row.dir })];
    if (row.git) {
      parts.push(el('span', { className: `wb-gmark wb-g--${row.git.cls}`, attrs: { 'aria-hidden': 'true', title: row.git.title } },
        icon(row.git.icon, 'wb-icon')));
      if (row.showWord) parts.push(el('span', { className: `wb-frow__kind wb-g--${row.git.cls}`, attrs: { 'aria-hidden': 'true' }, text: row.git.word }));
    }
    if (isText(row.note)) parts.push(el('span', { className: 'wb-frow__note', attrs: { 'aria-hidden': 'true' }, text: row.note }));
    node.replaceChildren(...parts);
  }

  /** Behälter einer Gruppe (role none) mit Kopf und „… und ‹n› weitere“. */
  function groupRecord(g) {
    const key = `grp:${g.id}`;
    let record = records.get(key);
    if (!record) {
      const headNode = el('div', { className: 'wb-fgroup', attrs: { role: 'presentation' } });
      const moreNode = el('div', { className: 'wb-flist-more', attrs: { role: 'presentation' } });
      record = { node: el('div', { className: 'wb-fgrp', attrs: { role: 'none' }, dataset: { group: g.id } }, headNode), head: headNode, more: moreNode,
        sig: null };
      records.set(key, record);
    }
    setText(record.head, g.title);
    setText(record.more, g.more ?? '');
    return { key, record };
  }

  function currentMode() {
    return isText(search.state.query) ? `search:${search.state.id}` : 'git';
  }

  /** Zeichnet die Liste (Gruppen, Zeilen, Hinweis) und die Statuszeile. */
  function drawList() {
    if (!shown || !isFolderShown()) return;
    const query = search.state.query;
    const shownGit = visibleGit();
    const view = filesListView({ query, search: search.state, git: shownGit, loading: !shownGit });
    const mode = currentMode();
    let groups = view.groups;
    if (frozen() && shownMode === mode && shownOrder) {
      const next = {};
      for (const g of groups) next[g.id] = g.rows;
      const kept = holdOrder(shownOrder, next, r => r.key);
      groups = groups.map(g => ({ ...g, rows: kept[g.id] }));
    }
    const focused = active();
    const focusedKey = focused && focused !== tree && tree.contains(focused) && focused.dataset && focused.dataset.key ? focused.dataset.key : null;
    const before = rows.map(r => r.key);
    const containers = [];
    const seen = new Set();
    rows = [];
    byKey.clear();
    for (const g of groups) {
      const { key: groupKey, record: group } = groupRecord(g);
      seen.add(groupKey);
      containers.push(group.node);
      const nodes = [group.head];
      const place = row => {
        if (seen.has(row.key)) return;
        seen.add(row.key);
        let record = records.get(row.key);
        if (!record) {
          record = makeRecord(row);
          records.set(row.key, record);
        }
        fillRecord(record, row);
        nodes.push(record.node);
        rows.push(row);
        byKey.set(row.key, row);
      };
      g.rows.forEach((row, index) => {
        // Name für Bildschirmleser mit Gruppenkopf bzw. „und ‹n› weitere nicht gezeigt“.
        place({ ...row, label: groupedLabel(row, { group: g, first: index === 0, last: index === g.rows.length - 1 }) });
        for (const hit of Array.isArray(row.hits) ? row.hits : []) place(hit);
      });
      if (isText(g.more)) nodes.push(group.more);
      else if (group.more.parentNode) group.more.remove();
      placeInOrder(group.node, nodes);
    }
    placeInOrder(tree, containers);
    for (const [key, record] of [...records]) {
      if (seen.has(key)) continue;
      record.node.remove();
      records.delete(key);
    }
    shownOrder = {};
    for (const g of groups) shownOrder[g.id] = g.rows.map(r => r.key);
    shownMode = mode;
    // Beim Laden (neu angelegte Gruppe, version 0) bleibt die Auswahl stehen: Mit dem nächsten Stand kommen die Zeilen zurück.
    if (selected !== null && !byKey.has(selected) && !frozen() && !view.busy) selected = null;
    markSelection();
    setText(listNoteText, view.note);
    setHidden(listNote, !isText(view.note));
    setHidden(listNoteIcon, view.noteKind !== 'error');
    setClass(listNote, view.noteKind === 'error' ? 'wb-flist-empty wb-flist-empty--error' : 'wb-flist-empty');
    if (view.echo === true) setAttr(listNote, 'aria-hidden', 'true');
    else if (listNote.getAttribute('aria-hidden') !== null) listNote.removeAttribute('aria-hidden');
    const empty = rows.length === 0 && !view.busy;
    if (empty !== listEmpty) {
      listEmpty = empty;
      if (cardKind === 'none') drawCard();
    }
    if (view.busy) setAttr(tree, 'aria-busy', 'true');
    else if (tree.getAttribute('aria-busy') !== null) tree.removeAttribute('aria-busy');
    // Fokus: die Zeile mit dem Fokus ist verschwunden → dieselbe Stelle, sonst das Suchfeld (nie ins Nichts).
    if (focusedKey !== null && !byKey.has(focusedKey)) {
      if (view.busy) {
        // Lädt die Liste, hält der Fokus die Liste selbst und merkt sich die Zeile für den nächsten Stand.
        focusWish = focusedKey;
        tree.focus({ preventScroll: true });
      } else {
        const at = before.indexOf(focusedKey);
        const next = rows[Math.min(Math.max(at, 0), rows.length - 1)];
        if (next) records.get(next.key).node.focus({ preventScroll: true });
        else input.focus({ preventScroll: true });
      }
    } else if (focusWish !== null && !view.busy) {
      const wish = focusWish;
      focusWish = null;
      const now = active();
      if (byKey.has(wish) && (now === tree || now === doc.body)) records.get(wish).node.focus({ preventScroll: true });
    }
    drawStatus();
    if (fileMenu) fileMenu.closeIfDetached();
  }

  /** Während einer Suche höchstens alle FILES_DRAW_MS; die erste Antwort und das Ende sofort. */
  function scheduleDraw() {
    const state = search.state;
    const urgent = state.done || !isText(state.query) || (state.names.length === 0 && state.content.length === 0);
    if (urgent && drawTimer !== null) {
      clearTimer(drawTimer);
      drawTimer = null;
    }
    if (urgent || drawTimer === null) {
      drawDirty = false;
      drawList();
      if (!urgent) {
        drawTimer = setTimer(() => {
          drawTimer = null;
          if (drawDirty) {
            drawDirty = false;
            drawList();
          }
        }, FILES_DRAW_MS);
      }
      return;
    }
    drawDirty = true;
  }

  function drawStatus() {
    const line = filesStatus({ query: search.state.query, search: search.state, paused });
    setText(statusText, line.text);
    status.dataset.state = line.kind;
    setClass(status, line.kind === 'error' ? 'wb-fstatus wb-fstatus--error' : 'wb-fstatus');
    setHidden(statusIcon, line.kind !== 'error');
    if (line.final !== null && announced !== search.state.id) {
      announced = search.state.id;
      setText(live, line.final);
    } else if (line.final === null && line.kind !== 'idle') {
      setText(live, '');
    }
    setHidden(clearButton, input.value === '');
    setHidden(kbd, input.value !== '');
  }

  /** aria-selected und rollender tabindex: gewählte Zeile, sonst die mit dem Fokus, sonst die erste. */
  function markSelection() {
    const focused = active();
    const focusKey = focused && tree.contains(focused) && focused.dataset ? focused.dataset.key : null;
    const stop = selected !== null && byKey.has(selected) ? selected : focusKey !== null && byKey.has(focusKey) ? focusKey : rows.length > 0 ? rows[0].key : null;
    for (const row of rows) {
      const node = records.get(row.key).node;
      setAttr(node, 'aria-selected', row.key === selected ? 'true' : 'false');
      setAttr(node, 'tabindex', row.key === stop ? '0' : '-1');
    }
  }

  /** Zeile in Sicht rollen, um den klebenden Kopf ihrer Gruppe ausgeglichen. */
  function scrollToRow(node) {
    if (!scrollWithin(listCol, node, { block: 'nearest', inline: null })) return;
    const group = node.parentNode;
    const headNode = group && group.firstChild && group.firstChild !== node ? group.firstChild : null;
    if (!headNode || typeof headNode.getBoundingClientRect !== 'function') return;
    const box = listCol.getBoundingClientRect();
    const rect = node.getBoundingClientRect();
    const h = headNode.getBoundingClientRect();
    const top = box.top + (Number.isFinite(listCol.clientTop) ? listCol.clientTop : 0) + (h.bottom - h.top);
    if (rect.top < top) listCol.scrollTop = Math.max(0, listCol.scrollTop - (top - rect.top));
  }

  function select(key, { via = 'pointer', focus = false } = {}) {
    const row = byKey.get(key);
    if (!row) return;
    selected = key;
    markSelection();
    const node = records.get(key).node;
    if (focus) {
      node.focus({ preventScroll: true });
      scrollToRow(node);
    }
    if (previewTimer !== null) clearTimer(previewTimer);
    previewTimer = null;
    if (via === 'key') {
      previewTimer = setTimer(() => {
        previewTimer = null;
        previewRow(byKey.get(selected));
      }, FILES_PREVIEW_DELAY_MS);
    } else {
      previewRow(row);
    }
  }

  function openRow(row) {
    if (!row) return;
    if (row.folder) {
      post('reveal-file', { path: row.path });
      return;
    }
    if (row.canOpen === false) return; // gelöscht: kein „Im Editor öffnen“ (canOpen)
    post('open-file', { path: row.path, line: openLineOf(row) });
  }

  const rowOfNode = node => {
    const hit = node && typeof node.closest === 'function' ? node.closest('.wb-frow') : null;
    return hit && tree.contains(hit) ? byKey.get(hit.dataset.key) ?? null : null;
  };

  tree.addEventListener('click', ev => {
    const row = rowOfNode(ev.target);
    if (row) select(row.key, { via: 'pointer', focus: true });
  });
  tree.addEventListener('dblclick', ev => {
    const row = rowOfNode(ev.target);
    if (row) openRow(row);
  });
  tree.addEventListener('focusin', () => markSelection());
  tree.addEventListener('keydown', ev => {
    if (!plainKey(ev)) return;
    const row = rowOfNode(ev.target);
    const keys = rows.map(r => r.key);
    const at = row ? keys.indexOf(row.key) : -1;
    let next = null;
    if (ev.key === 'ArrowDown') next = keys[Math.min(at + 1, keys.length - 1)];
    else if (ev.key === 'ArrowUp') next = keys[Math.max(at - 1, 0)];
    else if (ev.key === 'Home' && !ev.shiftKey) next = keys[0];
    else if (ev.key === 'End' && !ev.shiftKey) next = keys[keys.length - 1];
    else if (ev.key === 'ArrowLeft' && row && row.level === 2) next = row.parent;
    else if (ev.key === 'ArrowRight' && row && Array.isArray(row.hits) && row.hits.length > 0) next = row.hits[0].key;
    else if (ev.key === 'Enter' && !ev.shiftKey) {
      ev.preventDefault();
      if (!ev.repeat && row) openRow(row);
      return;
    } else if (ev.key === 'Escape' && !ev.shiftKey) {
      ev.preventDefault();
      ev.stopPropagation();
      input.focus({ preventScroll: true });
      return;
    } else return;
    ev.preventDefault();
    if (next !== null && next !== undefined && (next !== (row ? row.key : null) || selected !== next)) select(next, { via: 'key', focus: true });
  });
  tree.addEventListener('pointerenter', () => { hovering = true; });
  tree.addEventListener('pointerleave', () => {
    hovering = false;
    if (!menuHold.held()) drawList();
  });

  if (fileMenu) {
    attachListMenu(tree, {
      doc,
      find: node => {
        const row = rowOfNode(node);
        if (!row) return null;
        const menuRow = row.group === 'git'
          ? { list: 'git', path: row.path, relPath: row.relPath, line: 1, canDiff: row.canDiff, canOpen: row.canOpen, folder: row.folder }
          : { list: 'folder', path: row.path, relPath: row.relPath, line: openLineOf(row) };
        return { row: menuRow, anchor: records.get(row.key).node, key: row.key };
      },
      show: (found, place) => {
        menuHold.show(Object.assign({}, place, {
          anchor: found.anchor,
          fallback: () => { if (!focusTree()) input.focus({ preventScroll: true }); },
        }), spec => fileMenu.show(found.row, spec));
      },
    });
  }

  // ---------- Suchfeld ----------
  input.addEventListener('input', () => {
    search.input(input.value);
    drawStatus();
  });
  input.addEventListener('keydown', ev => {
    if (!plainKey(ev) || ev.shiftKey) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      ev.stopPropagation();
      if (input.value !== '') {
        input.value = '';
        search.input('');
        drawStatus();
      } else {
        onEscape(ev);
      }
    } else if (ev.key === 'Enter') {
      ev.preventDefault();
      search.flush();
    } else if (ev.key === 'ArrowDown') {
      ev.preventDefault();
      focusTree();
    }
  });
  onPress(clearButton, () => {
    input.value = '';
    search.input('');
    drawStatus();
    input.focus({ preventScroll: true });
  });
  onPress(revealButton, () => {
    if (target.kind === 'folder') post('central-reveal', { cwd: target.folder });
  });
  onPress(hideButton, () => {
    if (target.kind === 'folder' && !target.hidden && !target.open) onHide(target.folder);
  });
  onPress(cardEdit, () => {
    if (cardRow) post('open-file', { path: cardRow.path, line: openLineOf(cardRow) });
  });
  onPress(cardReveal, () => {
    if (cardRow) post('reveal-file', { path: cardRow.path });
  });

  // Esc in der Vorschau (6.5): erst die Suche der Vorschau, dann ins Suchfeld des Bereichs. Ein Esc, das die Suchleiste schon
  // behandelt hat (preventDefault an ihren Knöpfen, search-bar.js), wirkt nicht ein zweites Mal.
  function previewEscape(ev) {
    if (!ev || ev.key !== 'Escape' || !plainKey(ev) || ev.shiftKey || ev.repeat || ev.defaultPrevented) return false;
    if (typeof ev.preventDefault === 'function') ev.preventDefault();
    if (!pane.closeFind()) input.focus({ preventScroll: true });
    return true;
  }
  prev.addEventListener('keydown', ev => {
    if (previewEscape(ev) && typeof ev.stopPropagation === 'function') ev.stopPropagation();
  });
  function frameKey(ev) {
    if (previewEscape(ev)) return;
    if (onKey) onKey(ev);
  }

  // ---------- Zeichnen des Bereichs ----------

  function drawHead() {
    const shownGit = visibleGit();
    setText(nameNode, target.name ?? '');
    setText(pathChipText, target.folder ?? '');
    setAttr(pathChip, 'title', target.folder ?? '');
    const branch = shownGit && shownGit.state === 'ok' && isText(shownGit.branch) ? shownGit.branch : target.branch;
    setText(branchText, isText(branch) ? branch : '');
    setHidden(branchChip, !isText(branch));
    const total = shownGit && shownGit.state === 'ok'
      ? Math.max(Number.isFinite(shownGit.changedTotal) ? shownGit.changedTotal : 0, Array.isArray(shownGit.changed) ? shownGit.changed.length : 0) : 0;
    setText(changedChip.firstChild, T.changedChip({ n: total }));
    setHidden(changedChip, total <= 0);
  }

  function drawArea() {
    // Lag der Fokus in der Karte „Ordner nicht gefunden“ und fällt sie weg, geht er an den Bereich.
    const padFocus = !!active() && emptyPad.contains(active());
    drawAreaBody();
    const stays = !emptyPad.hidden && emptyPad.contains(active()) && !hideButton.hidden && !missing.hidden && missing.parentNode === emptyPad;
    if (padFocus && !stays) root.focus({ preventScroll: true });
  }

  function drawAreaBody() {
    const folderShown = isFolderShown();
    setHidden(emptyPad, folderShown);
    setHidden(filesBox, !folderShown);
    if (!folderShown) {
      const missingFolder = target.kind === 'folder';
      setHidden(emptyBox, missingFolder);
      if (missingFolder) {
        if (missing.parentNode !== emptyPad) emptyPad.append(missing);
        setHidden(missing, false);
        setHidden(hideButton, target.hidden);
        // Offene Sitzung: gesperrt, aber erreichbar, mit Grund – wie die Knöpfe der Detailseite.
        for (const [name, value] of [['aria-disabled', 'true'], ['title', TEXTS.hideOpen], ['aria-description', TEXTS.hideOpen]]) {
          if (target.open) setAttr(hideButton, name, value);
          else dropAttr(hideButton, name);
        }
      } else {
        if (missing.parentNode === emptyPad) missing.remove();
        const unknown = target.kind === 'unknown';
        setText(emptyTitle, unknown ? TEXTS.unknownTitle : TEXTS.noneTitle);
        setText(emptyText, unknown ? TEXTS.unknownText : TEXTS.noneText);
      }
      return;
    }
    drawHead();
    drawList();
    drawCard();
  }

  /** Alles, was gerade an den Host darf: gehaltene Suche, wartender Reiter. */
  function flush() {
    if (!canSend()) return;
    if (held) {
      const fields = held;
      held = null;
      post('search', fields);
      sentId = fields.id;
    }
    if (pending) openNow(pending.request);
  }

  /** Der Host hat Suche, Vorschau und Gruppe vergessen. */
  function hostForgot() {
    gitBound = false;
    git = null;
    if (tab) pane.releaseTab(tab.id);
    tab = null;
    pending = null;
    layer.hidden = true;
    pane.setGitState(null); // erst nach dem Loslassen: ein Reiter „Gegen HEAD“ fragte sonst den alten Pfad neu an
    awaitReady = false;
    sentId = null;
    paused = false;
  }

  /** Die Auswahl der Seite hat einen anderen Ordner: Suche neu (gehalten), Vorschau aus dem Blick (6.1). */
  function targetChanged() {
    if (previewTimer !== null) clearTimer(previewTimer);
    previewTimer = null;
    pending = null;
    cardRow = null;
    if (tab && tab.folder === bound) {
      // Zurück beim Ordner des Reiters, ohne dass der Host gewechselt hat (↓↑ binnen 200 ms): der Reiter steht wieder da.
      selected = tab.selected;
      cardKind = null;
      markPick();
      layer.hidden = false;
      pane.show(tab.id);
      setRegionName(splitRelPath(tab.path).name);
    } else {
      if (tab) tab.selected = tab.selected ?? selected;
      selected = null;
      cardKind = 'none';
      markPick();
      layer.hidden = true;
    }
    restartSearch();
  }

  return {
    /** Bereich gezeigt, Ordner der Auswahl (filesTarget), Ordner und Schlüssel der Auswahl des Hosts (central-select). */
    update(next) {
      shown = !!next && next.shown === true;
      target = next && next.target && typeof next.target === 'object' ? next.target : { kind: 'none' };
      hostFolder = next && typeof next.hostFolder === 'string' ? next.hostFolder : null;
      const hostKey = next && typeof next.hostKey === 'string' ? next.hostKey : null;
      // Wechsel des Hosts: eine andere gesendete Auswahl mit anderem Ordner. Ändert sich nur der Ordner derselben
      // Auswahl (neue Daten), meldet der Host selbst ready, version 0 bzw. lost.
      if (lastHostFolder !== undefined && hostKey !== lastHostKey && hostFolder !== lastHostFolder) hostForgot();
      lastHostKey = hostKey;
      lastHostFolder = hostFolder;
      const folder = target.kind === 'folder' ? target.folderKey : null;
      if (folder !== bound) {
        const first = bound === undefined;
        bound = folder;
        if (!first) targetChanged();
      }
      const sig = JSON.stringify([shown, target, hostFolder, gitBound]);
      if (shown && sig !== lastSig) drawArea();
      lastSig = sig;
      flush();
    },
    /** Nachricht search-results. */
    results(message) {
      if (!message || message.id !== search.state.id) return;
      paused = message.paused === true;
      search.onResults(message); // zeichnet über onChange (scheduleDraw, höchstens alle FILES_DRAW_MS)
    },
    preview(message) {
      if (!message || !tab || message.tab !== tab.id) return;
      if (message.state === 'ok' && isText(message.path)) pane.setPath(message.tab, message.path);
      pane.update(message);
    },
    previewImage(message) {
      pane.setImage(message);
    },
    /**
     * Nachricht git ({ snapshot }): version 0 (noch nicht gelesen) bindet git an die Gruppe des Hosts, danach gilt jede
     * version, bis der Host wechselt; gezeigt nur zur passenden Auswahl.
     */
    git(message) {
      const snapshot = message && message.snapshot && typeof message.snapshot === 'object' ? message.snapshot : null;
      if (!snapshot) return;
      if (snapshot.version === 0) {
        gitBound = true;
        git = null;
      } else {
        if (!gitBound) return;
        git = snapshot;
        // version 0 geht nicht an die Vorschau: ein Reiter „Gegen HEAD“ fragte sonst zweimal an (0, dann 1).
        pane.setGitState(snapshot);
      }
      if (shown && isFolderShown()) {
        drawHead();
        drawList();
      }
    },
    gitDiff(message) {
      if (message && isText(message.path)) pane.setDiff(message.path, 'head', headDiffView(message));
    },
    /** central-files { state: ready | lost }. */
    filesState(message) {
      const state = message ? message.state : null;
      if (state === 'lost') {
        awaitReady = true;
        gitBound = false;
        git = null;
        sentId = null;
        const reopen = tab ? tab.request : pending ? pending.request : null;
        if (tab) pane.releaseTab(tab.id);
        tab = null;
        pending = reopen ? { request: reopen } : null;
        layer.hidden = true;
        restartSearch();
        if (shown && isFolderShown()) {
          drawHead();
          drawList();
        }
      } else if (state === 'ready') {
        gitBound = true;
        awaitReady = false;
        flush();
      }
    },
    /** „Diff gegen HEAD“ aus dem Kontextmenü: die Vorschau zeigt „Änderungen“ statt eines Reiters (6.5). */
    showDiff(path) {
      if (!isText(path)) return;
      const row = rows.find(r => r.level === 1 && pathKey(r.path) === pathKey(path)) ?? null;
      if (row) {
        selected = row.key;
        markSelection();
      }
      showRequest({ path, view: 'changes', diffSource: 'head', kind: fileKind(path) === 'program' ? 'program' : undefined,
        relPath: row ? row.relPath : undefined, highlight: null, canOpen: !(row && row.canOpen === false) && gitKindOf(path) !== 'deleted' });
    },
    focusSearch({ select: selectText = false } = {}) {
      if (!shown || !isFolderShown()) return false;
      input.focus({ preventScroll: true });
      if (selectText && typeof input.select === 'function') input.select();
      return true;
    },
    focusTree() {
      return focusTree();
    },
    focusPreview() {
      if (!shown || !isFolderShown()) return false;
      if (tab && !layer.hidden) {
        pane.focus();
        return true;
      }
      card.focus({ preventScroll: true });
      return true;
    },
    /** Region des Fokus im Bereich (F6): 'search', 'tree', 'preview' oder null. */
    regionOf(node) {
      if (!node) return null;
      if (searchBox.contains(node)) return 'search';
      if (listCol.contains(node)) return 'tree';
      if (prev.contains(node)) return 'preview';
      return null;
    },
    /** Datei-Link aus der Markdown-Vorschau (auch für Tests der Fokusfolge). */
    openLinked: request => openLinked(request),
    contains: node => !!node && root.contains(node),
    inPreview: node => !!node && prev.contains(node),
    /** Strg+F in der Vorschau: Suche des Reiters; false ohne Reiter (dann gilt das Suchfeld der Kopfzeile). */
    openFind() {
      if (!tab || layer.hidden) return false;
      pane.openFind();
      return true;
    },
    findOpen: () => !!tab && pane.findOpen(),
    closeFind: () => !!tab && pane.closeFind(),
    folderShown: () => shown && isFolderShown(),
  };

  function focusTree() {
    if (!shown || !isFolderShown()) return false;
    const stop = rows.find(r => records.get(r.key).node.getAttribute('tabindex') === '0') ?? rows[0] ?? null;
    if (stop) records.get(stop.key).node.focus({ preventScroll: true });
    else tree.focus({ preventScroll: true });
    return true;
  }
}
