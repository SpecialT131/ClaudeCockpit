// archive-page.js – Seitenlogik des Archivfensters
// Zweck: verbindet die Bridge mit Suchzeile (Suchfeld, Projekt, Zeitraum, Menü „Weitere Aktionen“), Leiste des gepackten Archivs,
//        Hinweiszeile, linker Liste (archive-list.js), Strang mit Kopf und Dateien (archive-strand.js), Fußzeile, Dialog
//        „Öffnen mit …“, Kontextmenü der Dateizeilen und der Tastatur (archive-keys.js). Ohne Fenster testbar
//        (ArchivePageTests); archive-main.js legt nur das Einstiegsmodul an und ruft start().
// Stand: 2026-12-08

import { el, onPress, setText, setHidden } from './dom.js';
import { footerParts, indexHint, packedText, queryTerms, rangeDates, roomText } from './archive-format.js';
import { archiveKeyAction, KEY_HINT } from './archive-keys.js';
import { createArchiveList } from './archive-list.js';
import { createArchiveStrand } from './archive-strand.js';
import { createBannerBar } from './banner-bar.js';
import { createEditorChoice } from './editor-choice.js';
import { createContextMenu } from './context-menu.js';
import { createFileMenu } from './file-menu.js';
import { setIcon } from './icons.js';
import { archiveTexts } from './texts/archive.js';
import { archiveDialogsTexts } from './texts/archive-dialogs.js';

/** Ab dieser Dauer zeigt die Liste „Suche läuft …“. */
export const SEARCH_BUSY_MS = 300;
/** Bündeln der Zahlenanfragen nach neuen Zeilen und beim Rollen. */
export const COUNTS_DELAY_MS = 120;
/** Höchstzahl der Schlüssel je archive-counts (ArchiveWindowMessages, ReadArchiveKeys). */
export const MAX_COUNT_KEYS = 200;

const MENU_ITEMS = Object.freeze([
  { id: 'pack', label: archiveDialogsTexts.pack.title },
  { id: 'packed', label: archiveDialogsTexts.packed.title },
  { id: 'locations', label: archiveDialogsTexts.locations.title },
  { kind: 'separator' },
  { id: 'rebuild', label: archiveTexts.menu.rebuild },
]);

/** Symbole im Markup: leere Plätze in archive.html, id → Name aus ICONS und Größe. */
const ICON_SLOTS = Object.freeze([
  ['ar-head-icon', 'archive', 'head'],
  ['ar-search-icon', 'search', undefined],
  ['ar-project-chevron', 'chevronDown', 'small'],
  ['ar-range-chevron', 'chevronDown', 'small'],
  ['ar-menu-icon', 'more', undefined],
  ['ar-packed-icon', 'back', 'small'],
  ['ar-folder-warn', 'warn', 'small'],
  ['ar-folder-icon', 'folder', 'small'],
  ['ar-prev-icon', 'chevronUp', 'small'],
  ['ar-next-icon', 'chevronDown', 'small'],
  ['ar-back-icon', 'back', 'small'],
]);

const isText = v => typeof v === 'string' && v !== '';
const orNull = v => (v === undefined ? null : v);

export function createArchivePage({ bridge, byId, doc, win = null, startBridge, setTheme, setTermScheme = () => {}, now = () => Date.now(), dialogs = null, readOnly = false }) {
  const send = (type, fields) => bridge.send(type, fields);

  const queryEl = byId('ar-query');
  const projectEl = byId('ar-project');
  const rangeEl = byId('ar-range');
  const customEl = byId('ar-range-custom');
  const fromEl = byId('ar-from');
  const toEl = byId('ar-to');
  const menuButton = byId('ar-menu-button');
  const packedEl = byId('ar-packed');
  const packedTextEl = byId('ar-packed-text');
  const packedClose = byId('ar-packed-close');
  const indexHintEl = byId('ar-index-hint');
  const folderHint = byId('ar-folder-hint');
  const folderText = byId('ar-folder-text');
  const folderButton = byId('ar-folder-button');
  const statusEl = byId('ar-list-status');
  const listScroll = byId('ar-list-scroll');
  const moreButton = byId('ar-more');
  const standardButton = byId('ar-standard');
  const counterEl = byId('ar-counter');
  const backButton = byId('ar-back');
  const footEl = byId('ar-foot');

  let ready = false;
  /** Geltende Liste: { mode: 'sessions' | 'search', query, project, from, to }. */
  let list = { mode: 'sessions', query: null, project: null, from: null, to: null };
  /** Offene Anfrage der Liste (Echo) oder null. */
  let pending = null;
  let busyTimer = null;
  let nextCursor = null;
  let standardAsked = false;
  let lastSubmitted = '';
  /** Offene Anfrage des Strangs { key, query } oder null; current = gezeigter Agent. */
  let agentRequest = null;
  let currentKey = null;
  const back = [];
  let countsTimer = null;
  let countsPending = new Set();
  let projects = [];
  let lastState = null;
  let lastPacked = null;
  let packedKey = null;

  function focusHome() {
    if (queryEl && typeof queryEl.focus === 'function') queryEl.focus();
  }

  // ---------- Bausteine ----------

  const bannerBar = createBannerBar(byId('banners'), doc, { onClosed: () => focusHome() });
  const editorChoice = createEditorChoice(byId('editor-choice'), { send, onClosed: () => focusHome() });
  const fileContextMenu = createContextMenu({ id: 'file-menu', label: archiveTexts.menu.fileLabel, doc, win: win ?? undefined, onClosed: () => focusHome() });
  const fileMenu = createFileMenu({ menu: fileContextMenu, send, onCopied: text => bannerBar.notice(text) });
  const archiveMenu = createContextMenu({ id: 'archive-menu', label: archiveTexts.page.moreActions, doc, win: win ?? undefined, onClosed: () => focusHome() });

  const api = {
    send,
    on: (type, handler) => bridge.on(type, handler),
    log: (level, text) => bridge.log(level, text),
    doc,
    byId,
    root: byId('ar-dialogs'),
    focusHome,
    state: () => lastState,
    packed: () => lastPacked,
  };
  const hooks = readOnly ? null : typeof dialogs === 'function' ? dialogs(api) : dialogs;
  for (const [id, name, size] of ICON_SLOTS) setIcon(byId(id), name, size ? { size } : {});
  const readOnlyEl = byId('ar-readonly');
  if (readOnlyEl) setHidden(readOnlyEl, !readOnly);
  if (readOnly) {
    setHidden(menuButton, true);
    setHidden(folderButton, true);
  }

  const listView = createArchiveList({
    listEl: byId('ar-list'),
    standardListEl: byId('ar-standard-list'),
    standardHead: byId('ar-standard-head'),
    scrollEl: listScroll,
    doc,
    onOpen: key => openAgent(key, true),
  });

  const strand = createArchiveStrand({
    agentEl: byId('ar-agent'),
    strandEl: byId('ar-strand'),
    emptyEl: byId('ar-empty'),
    filesEl: byId('ar-files'),
    counterEl,
    prevButton: byId('ar-prev'),
    nextButton: byId('ar-next'),
    filterButtons: [...byId('ar-filters').querySelectorAll('[data-filter]')],
    doc,
    win,
    fileMenu,
    onOpenAgent: key => openAgent(key, true),
    onRaw: item => {
      const key = strand.key();
      if (key !== null) send('archive-raw', { key, item });
    },
  });
  if (counterEl) counterEl.setAttribute('title', KEY_HINT);

  function openDialog(name, trigger) {
    const dialog = hooks && hooks[name];
    if (dialog && typeof dialog.open === 'function') {
      dialog.open(trigger);
      return;
    }
    bridge.log('info', `Archiv: Dialog „${name}“ ist noch nicht eingehängt.`);
  }

  // ---------- Filter der Liste ----------

  function filterFields() {
    const project = projectEl && isText(projectEl.value) ? projectEl.value : null;
    const range = rangeDates(rangeEl ? rangeEl.value : 'all', now(), { from: fromEl ? fromEl.value : null, to: toEl ? toEl.value : null });
    return { project, from: range.from, to: range.to };
  }

  function drawProjects(entries) {
    projects = (Array.isArray(entries) ? entries : []).filter(p => p && isText(p.name));
    const chosen = projectEl.value;
    const options = [el('option', { attrs: { value: '' }, text: archiveTexts.page.allProjects })];
    for (const p of projects) options.push(el('option', { attrs: { value: p.name }, text: isText(p.path) ? p.path : p.name }));
    if (isText(chosen) && !projects.some(p => p.name === chosen)) options.push(el('option', { attrs: { value: chosen }, text: chosen }));
    projectEl.replaceChildren(...options);
    projectEl.value = chosen ?? '';
  }

  // ---------- Anfragen der Liste ----------

  function startBusy(text) {
    if (busyTimer !== null) clearTimeout(busyTimer);
    busyTimer = setTimeout(() => {
      busyTimer = null;
      if (pending) setText(statusEl, text);
    }, SEARCH_BUSY_MS);
  }

  function finishBusy() {
    if (busyTimer !== null) clearTimeout(busyTimer);
    busyTimer = null;
  }

  function request(fields, { cursor = null, standard = false } = {}) {
    if (list.mode === 'search') {
      pending = { type: 'archive-results', query: list.query, project: fields.project, from: fields.from, to: fields.to, cursor, standard };
      send('archive-search', { query: list.query, project: fields.project, from: fields.from, to: fields.to, cursor, standard });
      if (cursor === null && !standard) startBusy(archiveTexts.list.searching);
    } else {
      pending = { type: 'archive-sessions-list', project: fields.project, from: fields.from, to: fields.to, cursor };
      send('archive-sessions', { project: fields.project, from: fields.from, to: fields.to, cursor });
      if (cursor === null) startBusy(archiveTexts.list.loadingSessions);
    }
  }

  /** Erste Seite der Liste mit den jetzigen Filtern (Suche, wenn ein Begriff gilt). */
  function runList() {
    const fields = filterFields();
    list = Object.assign({}, list, fields);
    nextCursor = null;
    standardAsked = false;
    if (countsTimer !== null) clearTimeout(countsTimer);
    countsTimer = null;
    countsPending = new Set();
    request(fields);
  }

  function submit() {
    const query = queryEl.value.trim();
    lastSubmitted = query;
    list = { mode: query ? 'search' : 'sessions', query: query || null, project: null, from: null, to: null };
    runList();
    // Der offene Agent zeigt sonst die Fundstellen der alten Suche (F3 liefe durch sie): mit dem neuen Begriff neu holen.
    if (currentKey !== null) openAgent(currentKey, false);
  }

  function matches(message) {
    if (!pending || message.type !== pending.type) return false;
    for (const key of Object.keys(pending)) {
      if (key === 'type') continue;
      if (key === 'standard' ? (message.standard === true) !== pending.standard : orNull(message[key]) !== pending[key]) return false;
    }
    return true;
  }

  function onResults(message) {
    if (list.mode !== 'search' || !matches(message)) return;
    const asked = pending;
    pending = null;
    finishBusy();
    startAnswered = true;
    const terms = queryTerms(list.query);
    if (isText(message.error)) {
      if (asked.cursor === null && !asked.standard) listView.clear();
      setText(statusEl, message.error);
      setHidden(moreButton, true);
      setHidden(standardButton, true);
      applyGoto();
      return;
    }
    listView.showHits(message.hits, { append: asked.cursor !== null || asked.standard, standard: asked.standard, terms });
    if (!asked.standard) {
      nextCursor = isText(message.next) ? message.next : null;
      setText(moreButton, archiveTexts.list.moreHits);
      setHidden(moreButton, nextCursor === null);
    }
    if (asked.cursor === null && !asked.standard) {
      const n = Number.isInteger(message.standardOnlyAgents) ? message.standardOnlyAgents : 0;
      setText(standardButton, archiveTexts.list.standardMore({ n }));
      setHidden(standardButton, n <= 0);
    }
    if (asked.standard) setHidden(standardButton, true);
    setText(statusEl, listView.size() === 0 ? archiveTexts.list.noHits : '');
    scheduleCounts();
    applyGoto();
  }

  function onSessions(message) {
    if (list.mode !== 'sessions' || !matches(message)) return;
    const asked = pending;
    pending = null;
    finishBusy();
    if (asked.cursor === null && Array.isArray(message.projects)) drawProjects(message.projects);
    startAnswered = true;
    if (isText(message.error)) {
      if (asked.cursor === null) listView.clear();
      setText(statusEl, message.error);
      setHidden(moreButton, true);
      applyGoto();
      return;
    }
    listView.showSessions(message.rows, asked.cursor !== null);
    nextCursor = isText(message.next) ? message.next : null;
    setText(moreButton, archiveTexts.list.moreSessions);
    setHidden(moreButton, nextCursor === null);
    setHidden(standardButton, true);
    setText(statusEl, listView.size() === 0 ? archiveTexts.list.noSessions : '');
    applyGoto();
  }

  // ---------- Anspringen ----------

  /** Sprung des Hosts, der vor der ersten Antwort der Startliste kam. */
  let gotoWaiting = null;
  let startAnswered = false;

  function applyGoto() {
    if (gotoWaiting === null) return;
    const { key, query } = gotoWaiting;
    gotoWaiting = null;
    if (isText(query)) {
      queryEl.value = query;
      lastSubmitted = query;
      list = { mode: 'search', query, project: null, from: null, to: null };
      runList();
    }
    openAgent(key, true);
  }

  function onGoto(message) {
    if (!message || !isText(message.key)) return;
    gotoWaiting = { key: message.key, query: isText(message.query) ? message.query.trim() : null };
    if (gotoWaiting.query === '') gotoWaiting.query = null;
    if (startAnswered) applyGoto();
  }

  // ---------- Zahlen der Fundstellen ----------

  function scheduleCounts() {
    if (list.mode !== 'search') return;
    if (countsTimer !== null) clearTimeout(countsTimer);
    countsTimer = setTimeout(() => {
      countsTimer = null;
      sendCounts();
    }, COUNTS_DELAY_MS);
  }

  function sendCounts() {
    if (list.mode !== 'search' || !isText(list.query)) return;
    const keys = listView.keysNeedingCounts(MAX_COUNT_KEYS);
    if (keys.length === 0 || keys.every(k => countsPending.has(k))) return;
    countsPending = new Set(keys);
    send('archive-counts', { keys, query: list.query });
  }

  function onCounts(message) {
    if (list.mode !== 'search' || message.query !== list.query) return;
    if (isText(message.error)) {
      // Fehler der Zählung als Hinweis über der Liste; die Zeilen bleiben bei „≥ n“, die Schlüssel werden frei
      // (beim nächsten Rollen fragt die Seite neu, nie in einer Schleife).
      setText(statusEl, message.error);
      countsPending = new Set();
      return;
    }
    if (!Array.isArray(message.items)) return;
    listView.setCounts(message.items, queryTerms(list.query));
    for (const item of message.items) if (item) countsPending.delete(item.key);
  }

  // ---------- Strang ----------

  function drawBack() {
    if (backButton) backButton.disabled = back.length === 0;
  }

  function openAgent(key, push) {
    if (!isText(key)) return;
    // zwei Öffnungen vor der ersten Antwort legen den gezeigten Agenten nur einmal auf den Stapel.
    if (push && currentKey !== null && currentKey !== key && back[back.length - 1] !== currentKey) back.push(currentKey);
    drawBack();
    const query = list.mode === 'search' ? list.query : null;
    agentRequest = { key, query };
    listView.select(key);
    strand.loading();
    send('archive-agent', { key, query });
  }

  function onAgentView(message) {
    if (!agentRequest || message.key !== agentRequest.key || orNull(message.query) !== agentRequest.query) return;
    agentRequest = null;
    currentKey = message.agent ? message.key : currentKey;
    strand.show(message);
    if (message.agent && isText(message.query) && Array.isArray(message.occurrences)) listView.setExact(message.key, strand.count());
    drawBack();
  }

  function goBack() {
    const key = back.pop();
    drawBack();
    if (key !== undefined) openAgent(key, false);
  }

  /** F3 bzw. Enter beim selben Begriff: im geöffneten Agenten weiter, sonst den ersten Treffer öffnen. */
  function step(delta) {
    if (strand.count() > 0 && agentRequest === null) {
      if (delta > 0) strand.next(); else strand.prev();
      return;
    }
    if (currentKey === null && agentRequest === null && list.mode === 'search') {
      const first = listView.firstKey();
      if (first !== null) openAgent(first, true);
    }
  }

  // ---------- Kopf, Leiste, Fuß ----------

  function drawFooter() {
    const parts = footerParts(lastState ?? {}, now(), { readOnly }); // nur lesen: ohne „Stand: …“
    const nodes = [];
    parts.forEach((p, i) => {
      if (i > 0) nodes.push(doc.createTextNode(' · '));
      nodes.push(el('span', { className: p.level === 'warn' ? 'ar-foot__warn' : 'ar-foot__part', text: p.text }));
    });
    footEl.replaceChildren(...nodes);
    // Übernahme und Index des laufenden Archivs betreffen ein geöffnetes gepacktes nicht (außer seinem eigenen Index).
    const hint = packedKey !== null && !(lastState && lastState.phase === 'packed-index') ? null : indexHint(lastState);
    setText(indexHintEl, hint ?? '');
    setHidden(indexHintEl, hint === null);
    // zu wenig Platz am Standardort – der Satz mit „Ordner wählen …“; nur lesen (Zentrale): nie.
    const room = readOnly ? '' : roomText(lastState ? lastState.room : null);
    if (folderText) setText(folderText, room);
    setHidden(folderHint, room === '');
  }

  function onPacked(message) {
    lastPacked = message;
    const current = message && message.current && typeof message.current === 'object' ? message.current : null;
    // Schlüssel ist der Pfad der Zip-Datei (gleichnamige Zips verschiedener Orte); ältere Hosts ohne path: Name und Tage.
    const key = !current ? null : isText(current.path) ? current.path : `${current.name}|${current.from}|${current.to}`;
    setText(packedTextEl, current ? packedText(current, now()) : '');
    if (current) packedTextEl.setAttribute('title', isText(current.path) ? current.path : isText(current.name) ? current.name : '');
    setHidden(packedEl, current === null);
    if (key !== packedKey) {
      packedKey = key;
      // Neue Quelle: Strang und Liste gehören zur alten.
      back.length = 0;
      currentKey = null;
      agentRequest = null;
      strand.clear();
      listView.clear();
      drawBack();
      drawFooter();
      runList();
      return;
    }
    // Nach einem Packen mit gepackten Sitzungen (auch nach Abbruch, wenn ein Ort fertig war) die geltende Liste mit
    // denselben Filtern neu holen – Enter beim selben Begriff täte das nicht – und den offenen Agenten neu holen
    // (gepackt: der Host antwortet mit dem Hinweis statt des Strangs).
    const r = message && message.result && typeof message.result === 'object' ? message.result : null;
    const packedSome = r && !isText(r.error) && ((Number.isInteger(r.sessions) && r.sessions > 0) || (Array.isArray(r.zips) && r.zips.length > 0));
    if (packedSome && packedKey === null) {
      if (countsTimer !== null) clearTimeout(countsTimer);
      runList();
      if (currentKey !== null) openAgent(currentKey, false);
    }
  }

  // ---------- Bedienung ----------

  if (!readOnly) onPress(menuButton, ev => {
    if (archiveMenu.isOpen()) {
      archiveMenu.close(ev);
      return;
    }
    const keyboard = !!ev && ev.type === 'keydown';
    archiveMenu.open({
      items: MENU_ITEMS,
      anchor: menuButton,
      opener: menuButton,
      point: null,
      via: keyboard ? 'keyboard' : 'pointer',
      key: keyboard ? ev : null,
      restore: doc.activeElement,
      onChoose: (id, trigger) => {
        if (id === 'rebuild') send('archive-rebuild', {});
        else openDialog(id, trigger);
      },
    });
  });
  if (!readOnly) {
    // „Ordner wählen …“ wählt direkt einen neuen Standardort, ohne Umweg über den Dialog; fragt der Host danach,
    // öffnet archive-folder-ask den Dialog „Ablageorte“ mit der Frage (archive-dialogs.js).
    onPress(folderButton, () => send('archive-choose-folder', { target: 'default' }));
    onPress(packedClose, () => send('archive-close-packed', {}));
  }
  onPress(moreButton, () => {
    if (nextCursor !== null && !pending) request({ project: list.project, from: list.from, to: list.to }, { cursor: nextCursor });
  });
  onPress(standardButton, () => {
    if (list.mode !== 'search' || standardAsked) return;
    standardAsked = true;
    request({ project: list.project, from: list.from, to: list.to }, { standard: true });
  });
  if (backButton) onPress(backButton, () => goBack());
  const prevButton = byId('ar-prev');
  const nextButton = byId('ar-next');
  if (prevButton) onPress(prevButton, () => step(-1));
  if (nextButton) onPress(nextButton, () => step(1));

  projectEl.addEventListener('change', () => runList());
  rangeEl.addEventListener('change', () => {
    setHidden(customEl, rangeEl.value !== 'custom');
    runList();
  });
  for (const input of [fromEl, toEl]) if (input) input.addEventListener('change', () => runList());
  listScroll.addEventListener('scroll', () => scheduleCounts());

  function overlayOpen() {
    return archiveMenu.isOpen() || fileContextMenu.isOpen() || editorChoice.isOpen()
      || !!(hooks && typeof hooks.isOpen === 'function' && hooks.isOpen());
  }

  doc.addEventListener('keydown', ev => {
    if (ev.defaultPrevented) return;
    const active = doc.activeElement;
    const ctx = {
      inSearch: active === queryEl,
      inInput: !!active && (active.tagName === 'INPUT' || active.tagName === 'SELECT' || active.tagName === 'TEXTAREA'),
      sameQuery: active === queryEl && list.mode === 'search' && queryEl.value.trim() === lastSubmitted && lastSubmitted !== '',
      hasSelection: strand.hasSelection(),
      overlay: overlayOpen(),
    };
    const action = archiveKeyAction(ev, ctx);
    if (action === null) return;
    switch (action) {
      case 'close':
        send('command', { name: 'close' });
        break;
      case 'focus-search':
        queryEl.focus();
        if (typeof queryEl.select === 'function') queryEl.select();
        break;
      case 'search':
        submit();
        break;
      case 'next':
        step(1);
        break;
      case 'prev':
        step(-1);
        break;
      case 'back':
        goBack();
        break;
      case 'keep':
        break;
      case 'clear-selection':
        strand.clearSelection();
        break;
      default:
        return;
    }
    ev.preventDefault();
  });

  // ---------- Nachrichten des Hosts ----------

  // Erstes config: erst mit data-theme ist .ar-app sichtbar (archive.css), vorher wirkt focus() nicht. Darum nach dem ersten Farbschema ins Suchfeld, nur wenn der Fokus noch auf body
  // liegt; spätere config (Menü ⚙, ConfigWatcher) lassen den Fokus, wo er ist.
  let themed = false;
  bridge.on('config', message => {
    setTheme(message.terminal ? message.terminal.theme : undefined);
    setTermScheme(message.terminal ? message.terminal.colorScheme : undefined);
    if (themed) return;
    themed = true;
    if (!doc.activeElement || doc.activeElement === doc.body) focusHome();
  });
  bridge.on('archive-state', message => {
    lastState = message;
    drawFooter();
  });
  bridge.on('archive-results', message => onResults(message));
  bridge.on('archive-sessions-list', message => onSessions(message));
  bridge.on('archive-counts-result', message => onCounts(message));
  bridge.on('archive-agent-view', message => onAgentView(message));
  bridge.on('archive-raw-result', message => strand.rawResult(message));
  if (!readOnly) bridge.on('archive-packed', message => onPacked(message));
  if (readOnly) bridge.on('archive-goto', message => onGoto(message));
  bridge.on('banner', message => bannerBar.show(message.level, message.text, message.scope));
  bridge.on('editor-choice', message => editorChoice.show(message));

  drawFooter();
  drawBack();

  function start() {
    if (ready) return;
    ready = true;
    startBridge();
    send('archive-ready', {});
    runList();
    focusHome();
  }

  return { start };
}
