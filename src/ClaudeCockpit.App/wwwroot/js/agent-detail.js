// agent-detail.js – Detailansicht eines Agenten mit den Reitern „Verlauf“, „Ausgabe“ (Schlüssel terminal),
//                   „Dateien“ und „Nachrichten“
// Zweck: dieselbe Komponente für die Schublade im Hauptfenster (layout 'drawer') und die rechte Hälfte des
//        Workflow-Fensters bzw. des Agentenfensters (layout 'pane'). Kopf mit Zustand,
//        „Name · Beschreibung“ und Kennzahlen (im Agentenfenster dazu „gestartet von …“); Reiter
//        „Verlauf“ (Auftrag, Arbeit mit aufklappbaren Schritten, Wartehinweis, Ergebnis, „Protokoll kopieren“),
//        „Ausgabe“ (Protokoll in der Darstellung von Claude, nur lesen), „Dateien (n)“ (Workfiles dieses Agenten,
//        detail.files, mit derselben Liste wie die Seitenleiste: workfile-list.js mit agentId) und „Nachrichten (n)“ (die
//        Runden dieses Agenten, detail.rounds, mit derselben Liste wie der Reiter „Nachrichten“ der Seitenleiste:
//        message-list.js). Die Aufbereitung kommt aus detail-format.js, workfile-format.js bzw. message-format.js.
// Stand: 2026-12-06

import { el, onPress, setText, setAttr, setClass, setData, setHidden, placeInOrder, appendBreakable } from './dom.js';
import {
  briefingView, workSteps, stepView, terminalLines, copyStepText, transcriptText, waitingNotice, diffEntries,
  isAtBottom, detailKeyAction, tabKeyAction, sectionText as entryText,
} from './detail-format.js';
import {
  stateView, stateSinceText, elapsedMs, isActiveState, metricsLine, metricCounts, metricCountText, agentTitle, worktreeLine,
} from './agent-states.js';
import { createWorkfileList } from './workfile-list.js';
import { createMessageList } from './message-list.js';
import { EMPTY_AGENT, firstBriefingId, roundSections } from './message-format.js';
import { branchIcon, icon, setIcon } from './icons.js';
import { pathKey } from './file-kinds.js';
import { createDetailMarkdown, linkPath, TOO_LONG_NOTE } from './detail-markdown.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

const TICK_MS = 1000;
const COPIED_MS = 1500;
const TABS = ['history', 'terminal', 'files', 'messages'];
// Reiter: Schlüssel und Kennungen bleiben („terminal“), das Wort heißt „Ausgabe“ (Tooltip „Ausgabe wie im Terminal“).
const TAB_LABELS = { ...T.view.tabs };
const TAB_ICONS = { history: 'history', terminal: 'terminal', files: 'folder', messages: 'message' };
const TAB_TITLES = { terminal: T.view.tabTitleTerminal };
const STATUS_CLASS = { ok: 'state-done', error: 'state-error', pending: 'state-running' };
const TEAMMATE_HINT = T.view.teammateHint;
const BRIEFING_CLASS = 'detail__text detail__briefing';

/**
 * Kennung einer Dateiliste (detail.files) aus path und relPath jedes Eintrags, unabhängig von der Reihenfolge: Der
 * Host sortiert nach der letzten Änderung (WorkFileTracker), ein Umsortieren ändert an den Links nichts.
 */
function filesKey(files) {
  if (!Array.isArray(files)) return '';
  return files.map(entry => (entry && typeof entry === 'object' ? `${entry.path}\u0001${entry.relPath}` : '')).sort().join('\u0000');
}

/** Text ohne Schluss-Zeilenumbrüche, Zeilenenden vereinheitlicht; kein Text → ''. */
function cleanText(text) {
  return typeof text === 'string' ? text.replace(/\r\n?/g, '\n').replace(/\n+$/, '') : '';
}

/**
 * Text als einziger Text-Knoten, geschrieben nur bei Änderung – anders als setText auch dann, wenn vorher aufbereitete
 * Knoten mit demselben Text darin standen.
 */
function setPlain(node, text) {
  const nodes = node.childNodes;
  const same = text === '' ? nodes.length === 0 : nodes.length === 1 && nodes[0].nodeType === 3 && nodes[0].textContent === text;
  if (!same) node.textContent = text;
}

const INITIAL_SCROLL = Object.freeze({ history: 'top', terminal: 'end', files: 'top', messages: 'end' });
/** So viele Bilder lang hält scrollToEnd „ans Ende“. */
const END_FRAMES = 3;

/**
 * @param {HTMLElement} root Schublade (section#agent-detail) bzw. rechte Hälfte des Agentenfensters
 * @param {{ send: (type: string, fields: object) => void, layout?: 'drawer' | 'pane',
 *           onClose?: (trigger?: Event) => void,
 *           onOpenFile?: (request: { path: string, line: number, query: null, changedInSession: boolean }) => void,
 *           fileMenu?: { show: (row: object, place: object) => boolean, closeIfDetached: (options?: object) => void },
 *           agents?: { startedBy: (summary: object) => ({ text: string, agentId: string | null } | null),
 *                      spawned: (id: string) => ({ state: string, title?: string } | null),
 *                      onOpenAgent: (id: string, trigger?: Event) => void },
 *           markdown?: object | null, schedule?: (fn: () => void) => void, sessionRoot?: () => string | null }} options
 */
export function createAgentDetail(root, {
  send, layout = 'drawer', onClose, onOpenFile, fileMenu, agents = null, markdown = null,
  schedule = fn => setTimeout(fn, 0), sessionRoot = () => null,
  frame = typeof requestAnimationFrame === 'function' ? fn => requestAnimationFrame(fn) : null,
} = {}) {
  const drawer = layout !== 'pane';
  const prefix = root.id || 'agent-detail';
  // Agententexte als Markdown: Merkzettel und Färben im Takt; colorPending färbt in dieser Ansicht.
  const md = createDetailMarkdown({ markdown, schedule, scope: () => root });

  // ---------- Zustand ----------
  let openId = null;
  let detail = null; // zuletzt gezeichnete Daten
  let drawnVersion = null;
  let contentShown = false;
  let tab = 'history';
  let scrollPlan = { ...INITIAL_SCROLL }; // beim nächsten Zeigen anwenden: 'top' | 'end' | Zahl | null
  let endJob = null; // „ans Ende“ über die nächsten Bilder; ein neues Ziel oder Reset löst es ab
  let shown = true; // false, solange ein anderer Reiter der Schublade gewählt und das Detail display:none ist (setShown)
  let tickTimer = null;
  let pendingEntry = null; // Eintrag aus open(id, { entryId }), der im Reiter „Nachrichten“ gezeigt werden soll

  let stepEntries = new Map(); // seq → neuester Eintrag der Arbeitsschritte
  let historyState = null; // diffEntries(…).next des Verlaufs
  const steps = new Map(); // seq → Datensatz eines Schritts
  const expanded = new Set();
  let allExpanded = false;
  let briefingOpen = false;
  let briefingDrawn = null;
  let resultDrawn = null;

  let terminalState = null; // diffEntries(…).next des Terminal-Reiters; null = beim nächsten Zeichnen ganz
  const termBlocks = new Map(); // seq → Block
  let termFixed = null; // { head, briefing, result } mit je { node, key }
  let filesDrawn = null; // filesKey(detail.files) beim letzten Zeichnen; null = noch nichts gezeichnet

  // ---------- Kopiertasten ----------
  function copyButton(label, getText, className, iconName = null) {
    const text = el('span', { text: label, attrs: { 'aria-live': 'polite' } });
    const button = el('button', { className, attrs: { type: 'button' } }, iconName ? icon(iconName, { size: 'small' }) : null, text);
    let timer = null;
    const reset = () => {
      if (timer !== null) clearTimeout(timer);
      timer = null;
      setText(text, label);
    };
    button.addEventListener('click', () => {
      const value = getText();
      if (typeof value !== 'string' || value === '') return;
      send('clipboard-write', { text: value });
      setText(text, T.view.copied);
      if (timer !== null) clearTimeout(timer);
      timer = setTimeout(() => {
        timer = null;
        setText(text, label);
      }, COPIED_MS);
    });
    return { button, reset };
  }

  // ---------- Gerüst (feste Vorlage) ----------
  // Kopf: erste Zeile [„Liste“ (nur 'drawer'), Chip mit Symbol und „Läuft seit 14:02“], darunter der Titel, „gestartet von“, Kennzahlen und die Reiter.
  const symbol = el('span', { className: 'detail__symbol', attrs: { 'aria-hidden': 'true' } });
  const stateEl = el('span', { className: 'detail__state' });
  const chip = el('span', { className: 'detail__chip' }, symbol, stateEl);
  const nameEl = el('h2', { className: 'detail__name' });
  let nameDrawn = null; // zuletzt gesetzter Titel: gleicher Text, gleiche Knoten
  // „Liste“: nur in der Schublade, erstes Element der ersten Kopfzeile; ersetzt das ✕ und schließt wie Esc.
  const listButton = drawer
    ? el('button', {
      className: 'detail__list',
      attrs: { type: 'button', 'aria-label': T.view.backLabel, title: T.view.backTitle },
    }, icon('back', { size: 'small' }), el('span', { className: 'detail__list-label', text: T.view.backText }))
    : null;
  if (listButton) onPress(listButton, ev => close(ev));
  const topRow = el('div', { className: 'detail__top' }, listButton, chip);
  const metaText = el('span', { className: 'detail__meta-text' });
  const meta = el('div', { className: 'detail__meta' }, metaText);
  let metaBranch = null; // Teil „ · <Branch-Symbol> <Branch>“, nur bei einem Agenten im eigenen Worktree

  // „gestartet von ‹…›“: nur mit agents, eigene Zeile unter dem Titel. Der Name steht als
  // Text (Hauptsitzung, Workflow, unbekannter Aufrufer) oder als Link-Knopf zum Aufrufer (agentId, beim Betätigen gelesen).
  const origin = agents ? {
    row: null,
    name: el('span', { className: 'detail__origin-name' }),
    link: el('button', { className: 'detail-link detail__origin-link', attrs: { type: 'button' } }),
    text: '',
    agentId: null,
  } : null;
  if (origin) {
    origin.row = el('div', { className: 'detail__origin' }, T.view.startedBy, origin.name);
    setHidden(origin.row, true);
    onPress(origin.link, ev => { if (origin.agentId !== null) agents.onOpenAgent(origin.agentId, ev); });
  }

  // Reiter: Symbol (aria-hidden) und Wort, die Zahl steht im Wort („Dateien (2)“), im title und im aria-label (setTabCount).
  const tabButtons = {};
  const tabLabels = {};
  for (const key of TABS) {
    const iconBox = el('span', { className: 'detail__tab-icon', attrs: { 'aria-hidden': 'true' } });
    setIcon(iconBox, TAB_ICONS[key]);
    tabLabels[key] = el('span', { className: 'detail__tab-label', text: TAB_LABELS[key] });
    tabButtons[key] = el('button', {
      className: 'detail__tab',
      attrs: {
        type: 'button', role: 'tab', id: `${prefix}-tab-${key}`, 'aria-controls': `${prefix}-panel-${key}`,
        'aria-selected': String(key === tab), tabindex: key === tab ? '0' : '-1',
        title: TAB_TITLES[key] ?? TAB_LABELS[key], 'aria-label': TAB_LABELS[key],
      },
      on: { click: () => selectTab(key) },
    }, iconBox, tabLabels[key]);
  }
  const tabList = el('div', {
    className: 'detail__tabs',
    attrs: { role: 'tablist', 'aria-label': T.view.tabsLabel },
    on: { keydown: onTabKey },
  }, ...TABS.map(key => tabButtons[key]));
  const head = el('div', { className: 'detail__head' }, topRow, nameEl, origin ? origin.row : null, meta, tabList);

  const messageEl = el('p', { className: 'detail__message', attrs: { role: 'status' } });

  // Verlauf
  const heading = (key, text) => el('h3', { className: 'detail__heading', text, attrs: { id: `${prefix}-heading-${key}` } });
  const briefingEl = el('div', { className: BRIEFING_CLASS });
  const briefingEmpty = el('p', { className: 'detail__empty detail__briefing-empty', text: T.view.briefingNone });
  const briefingToggle = el('button', {
    className: 'detail-link detail__briefing-toggle',
    attrs: { type: 'button', 'aria-expanded': 'false' },
    on: { click: () => { briefingOpen = !briefingOpen; renderBriefing(); } },
  });
  const allToggle = el('button', {
    className: 'detail-link detail__all', text: T.view.expandAll, attrs: { type: 'button' },
    on: { click: toggleAll },
  });
  const stepList = el('div', { className: 'step-list', attrs: { role: 'list' } });
  const workEmpty = el('p', { className: 'detail__empty detail__work-empty' });
  const noticeText = el('span');
  const noticeSymbol = el('span', { className: 'detail__notice-symbol', attrs: { 'aria-hidden': 'true' } });
  setIcon(noticeSymbol, 'waiting', { size: 'small' });
  const notice = el('p', { className: 'detail__notice' }, noticeSymbol, noticeText);
  const hint = el('p', { className: 'detail__hint', text: TEAMMATE_HINT });
  const resultEl = el('div', { className: 'detail__text detail__result' });
  const resultEmpty = el('p', { className: 'detail__empty detail__result-empty' });
  const resultCopy = copyButton(T.view.copyResult, () => sectionText('result'), 'detail-link', 'copy');
  const transcriptCopy = copyButton(T.view.copyTranscript, () => (detail ? transcriptText(detail) : ''), 'button');

  const historyPanel = el('div', {
    className: 'detail__panel detail__panel--history',
    attrs: { role: 'tabpanel', id: `${prefix}-panel-history`, 'aria-labelledby': `${prefix}-tab-history`, tabindex: '0' },
  },
  el('section', { className: 'detail__section', attrs: { 'aria-labelledby': `${prefix}-heading-briefing` } },
    el('div', { className: 'detail__section-head' }, heading('briefing', T.view.headingBriefing)),
    briefingEl, briefingEmpty, briefingToggle),
  el('section', { className: 'detail__section', attrs: { 'aria-labelledby': `${prefix}-heading-work` } },
    el('div', { className: 'detail__section-head' }, heading('work', T.view.headingWork), allToggle),
    stepList, workEmpty),
  notice,
  hint,
  el('section', { className: 'detail__section', attrs: { 'aria-labelledby': `${prefix}-heading-result` } },
    el('div', { className: 'detail__section-head' }, heading('result', T.view.headingResult), resultCopy.button),
    resultEl, resultEmpty),
  el('div', { className: 'detail__footer' }, transcriptCopy.button));

  // Ausgabe (Schlüssel terminal)
  const termView = el('div', { className: 'term-view' });
  const terminalPanel = el('div', {
    className: 'detail__panel detail__panel--terminal',
    attrs: { role: 'tabpanel', id: `${prefix}-panel-terminal`, 'aria-labelledby': `${prefix}-tab-terminal`, tabindex: '0' },
  },
  el('div', { className: 'detail__badges' },
    el('span', { className: 'detail__badge', text: T.view.readOnly }),
    el('span', { className: 'detail__badge-hint', text: T.view.transcriptHint })),
  termView);

  // Dateien: Workfiles dieses Agenten, dieselbe Liste wie in der Seitenleiste.
  const filesPanel = el('div', {
    className: 'detail__panel detail__panel--files',
    attrs: { role: 'tabpanel', id: `${prefix}-panel-files`, 'aria-labelledby': `${prefix}-tab-files`, tabindex: '0' },
  });
  const filesList = createWorkfileList(filesPanel, {
    send,
    onOpen: openFile,
    onFocusLost: () => tabButtons.files.focus(),
    fileMenu, // Kontextmenü der Zeilen; die Liste prüft es am Ende jedes Zeichnens, auch beim Leeren in close()
  });

  // Nachrichten: die Runden dieses Agenten in derselben Liste wie der Reiter
  // „Nachrichten“ der Seitenleiste – ohne onOpenAgent (kein „Zum Agenten“) und ohne Arten.
  // Das Panel rollt (scroller), die Liste liegt in einem eigenen Behälter darin.
  const messagesPanel = el('div', {
    className: 'detail__panel detail__panel--messages',
    attrs: { role: 'tabpanel', id: `${prefix}-panel-messages`, 'aria-labelledby': `${prefix}-tab-messages`, tabindex: '0' },
  });
  const messagesRoot = el('div', { className: 'detail__messages' });
  messagesPanel.append(messagesRoot);
  const messageList = createMessageList(messagesRoot, {
    send,
    scroller: messagesPanel,
    onFocusLost: () => tabButtons.messages.focus(),
  });

  const panels = { history: historyPanel, terminal: terminalPanel, files: filesPanel, messages: messagesPanel };
  root.replaceChildren(head, messageEl, historyPanel, terminalPanel, filesPanel, messagesPanel);

  // Lage der sichtbaren Reiterfelder, laufend gemerkt: Beim Reiterwechsel der Schublade ist das Detail
  // schon display:none, wenn setShown(false) kommt (Maße 0, „am Ende“ wäre immer wahr); der letzte Wert aus einem Bildlauf des
  // sichtbaren Felds (clientHeight > 0) gilt dann. Gleiches beim Einklappen der Schublade und beim Abdocken.
  const lastSeen = {};
  for (const key of TABS) {
    panels[key].addEventListener('scroll', () => {
      const p = panels[key];
      if (shown && contentShown && p.clientHeight > 0) lastSeen[key] = atBottom(p) ? 'end' : p.scrollTop;
    }, { passive: true });
  }

  // ---------- Agententexte als Markdown ----------
  const filesOf = () => (detail && Array.isArray(detail.files) ? detail.files : []);
  const historyNote = () => el('p', { className: 'detail__md-note', text: TOO_LONG_NOTE });
  // Eigener Zeilentyp: term-line--dim färbt in einem Block mit data-status „pending“ – so
  // schickt der Host Text-Einträge – in der Farbe „läuft“.
  const terminalNote = () => el('div', { className: 'term-line term-line--note', text: TOO_LONG_NOTE });
  /** Rohtext-Knoten als Knoten (ein Text wird ein Text-Knoten), damit attach sie beim nächsten Zeichnen wiedererkennt. */
  const asNodes = list => list.map(item => (typeof item === 'string' ? document.createTextNode(item) : item));
  // Wie Claude im eigenen Terminal: „⏺ “ vor dem Text, der Text daneben eingerückt (div.term-md, markdown-detail.css).
  const terminalWrap = node => el('div', { className: 'term-md' },
    el('span', { className: 'term-md__mark', text: '⏺ ', attrs: { 'aria-hidden': 'true' } }), node);

  /**
   * Knoten eines Agententexts: [div.md] bzw. [wrap(div.md)] aus dem Merkzettel; zu lang oder Fehler beim
   * Aufbereiten: legacy(), bei Überlänge mit note() davor – einmal je Eintrag gebaut und in
   * prepared.raw gemerkt. null = aus.
   */
  function markdownNodes(view, key, text, legacy, note, wrap = null) {
    const prepared = md.prepare(view, key, text, filesOf(), wrap);
    if (prepared === null) return null;
    if (prepared.node) return [prepared.node];
    prepared.raw ??= asNodes(prepared.tooLong ? [note(), ...legacy()] : legacy());
    return prepared.raw;
  }

  /** Text-Schritt bzw. Ergebnis im Reiter „Ausgabe“: aufbereitet hinter „⏺ “; leer → keine Knoten; null = aus. */
  function terminalTextNodes(key, text) {
    if (!md.active()) return null;
    const clean = cleanText(text);
    if (clean === '') return [];
    return markdownNodes('terminal', key, clean,
      () => termLines(terminalLines({ entries: [{ kind: 'text', text: clean }] })), terminalNote, terminalWrap);
  }

  /**
   * Link aus einem Agententext: web → open-link (der Host prüft mit UrlPolicy);
   * Datei → mit Laufwerk für sich, sonst gegen den Arbeitsordner der Sitzung, dann wie ein Pfad eines Schritts.
   */
  function openLink(info) {
    if (!info || typeof info.target !== 'string' || info.target === '') return;
    if (info.kind === 'web') {
      send('open-link', { uri: info.target });
      return;
    }
    if (info.kind !== 'file') return;
    const path = linkPath(info.target, sessionRoot());
    if (path !== null) openFile({ path, line: info.line });
  }

  /**
   * Konfiguration der Agenten: markdown === false schaltet die Aufbereitung ab. Ein Wechsel zeichnet
   * die Texte des offenen Agenten neu (Auftrag, Ergebnis, Titel und offene Schritte, der Reiter „Ausgabe“ ganz).
   */
  function applyConfig(agentsConfig) {
    const on = !(agentsConfig && typeof agentsConfig === 'object' && agentsConfig.markdown === false);
    if (!md.setEnabled(on) || !markdown || !detail) return;
    briefingDrawn = null;
    resultDrawn = null;
    terminalState = null;
    drawHistory();
    for (const record of steps.values()) fillStep(record);
    if (tab === 'terminal' && contentShown) drawTerminal();
    md.flush();
  }

  // ---------- Dateien öffnen ----------
  /** Workfile-Eintrag dieses Pfads aus detail.files (Schlüssel pathKey) oder null. */
  function fileEntry(path) {
    const files = detail && Array.isArray(detail.files) ? detail.files : [];
    const key = pathKey(path);
    return files.find(entry => entry && typeof entry.path === 'string' && pathKey(entry.path) === key) ?? null;
  }

  /** Klick auf eine Datei: changedInSession aus detail.files ergänzt, dann onOpenFile bzw. open-file. */
  function openFile(request) {
    if (!request || typeof request.path !== 'string' || request.path === '') return;
    const entry = fileEntry(request.path);
    const line = Number.isInteger(request.line) && request.line >= 1 ? request.line : 1;
    const full = {
      path: request.path,
      line,
      query: null,
      changedInSession: request.changedInSession === true || !!(entry && entry.hasChanges === true),
    };
    if (onOpenFile) onOpenFile(full);
    else send('open-file', { path: full.path, line });
  }

  /**
   * Text eines Reiters mit Zahl und derselbe Text als Tooltip.
   */
  function setTabCount(key, count) {
    const text = count > 0 ? `${TAB_LABELS[key]} (${count})` : TAB_LABELS[key];
    setText(tabLabels[key], text);
    setAttr(tabButtons[key], 'aria-label', text);
    setAttr(tabButtons[key], 'title', TAB_TITLES[key] ?? text);
  }

  function drawFiles() {
    const files = Array.isArray(detail.files) ? detail.files : [];
    const s = detail.summary || {};
    filesList.update(files, { agentId: typeof s.id === 'string' ? s.id : openId });
    setTabCount('files', files.length);
  }

  // ---------- Nachrichten ----------
  function drawMessages(follow) {
    const rounds = Array.isArray(detail.rounds) ? detail.rounds : [];
    const briefing = firstBriefingId(rounds);
    messageList.update(roundSections(rounds, Date.now(), detail.summary || null), {
      empty: EMPTY_AGENT,
      follow,
      open: briefing !== null ? [briefing] : [],
      emptySections: true,
    });
    // n = Einträge aller Runden (dieselbe Zahl wie AgentSummary.messageCount und „✉ n“ in der Kennzeile).
    setTabCount('messages', rounds.reduce((n, round) => n + (round && Array.isArray(round.items) ? round.items.length : 0), 0));
  }

  /** Zeigt den Eintrag aus open(id, { entryId }), sobald Inhalt und Reiter „Nachrichten“ sichtbar sind und er da ist. */
  function revealPending() {
    if (pendingEntry === null || !contentShown || tab !== 'messages') return;
    if (messageList.reveal(pendingEntry)) pendingEntry = null;
  }

  // ---------- Anzeige-Zustände ----------
  function applyPanels() {
    for (const key of TABS) setHidden(panels[key], !(contentShown && key === tab));
  }

  function showMessage(text) {
    contentShown = false;
    setText(messageEl, text);
    setHidden(messageEl, false);
    for (const node of [chip, nameEl, meta, tabList]) setHidden(node, true);
    if (origin) setHidden(origin.row, true);
    setHidden(head, !drawer); // im Agentenfenster ohne Daten kein Kopf (kein „Liste“)
    applyPanels();
  }

  function showContent() {
    contentShown = true;
    setHidden(messageEl, true);
    for (const node of [head, chip, nameEl, meta, tabList]) setHidden(node, false);
    if (origin) setHidden(origin.row, origin.text === ''); // Inhalt aus drawOrigin (ohne neue Frage an die Seite)
    applyPanels();
    applyScrollPlan(tab);
  }

  function applyScrollPlan(key) {
    const plan = scrollPlan[key];
    if (plan === null) return;
    scrollPlan[key] = null;
    lastSeen[key] = plan === 'top' ? 0 : plan; // gilt, bis der Bildlauf (scroll-Hörer) etwas anderes meldet
    const panel = panels[key];
    endJob = null;
    if (plan === 'end') scrollToEnd(panel);
    else panel.scrollTop = plan === 'top' ? 0 : plan;
  }

  function atBottom(panel) {
    return isAtBottom(panel.scrollTop, panel.scrollHeight, panel.clientHeight);
  }

  /**
   * Ans Ende rollen – und nach den nächsten END_FRAMES Bildern noch einmal: Die Blöcke des
   * Reiters „Ausgabe“ außerhalb des Bilds haben bis zu ihrem ersten Zeichnen nur ihre geschätzte Höhe
   * (content-visibility: auto, agents.css); erst das Bild legt sie aus, die Ansicht wächst, und „Ende“ wäre verloren –
   * damit auch das Folgen (atBottom). Rollt der Nutzer dazwischen nach oben, bleibt es dabei. Ohne frame (keine
   * requestAnimationFrame) nur das sofortige Rollen wie vorher.
   */
  function scrollToEnd(panel) {
    panel.scrollTop = panel.scrollHeight;
    if (!frame) return;
    const job = { panel, top: panel.scrollTop, frames: 0 };
    endJob = job;
    const step = () => {
      if (endJob !== job) return;
      // Dazwischen nach oben gerollt? Verglichen mit dem, was jetzt noch geht: Schrumpft die Ansicht im Bild (geschätzte
      // Höhen größer als die echten), klemmt der Browser scrollTop selbst – das ist kein Hochrollen.
      if (panel.scrollTop < Math.min(job.top, panel.scrollHeight - panel.clientHeight) - 1) { endJob = null; return; }
      panel.scrollTop = panel.scrollHeight;
      job.top = panel.scrollTop;
      if (++job.frames < END_FRAMES) frame(step);
      else endJob = null;
    };
    frame(step);
  }

  // ---------- Zurücksetzen (anderer Agent, keine Daten, Schließen) ----------
  function resetAgent() {
    detail = null;
    drawnVersion = null;
    stepEntries = new Map();
    historyState = null;
    steps.clear();
    stepList.replaceChildren();
    expanded.clear();
    allExpanded = false;
    setText(allToggle, T.view.expandAll);
    briefingOpen = false;
    briefingDrawn = null;
    resultDrawn = null;
    clearTerminal();
    filesList.update([], { agentId: null });
    setTabCount('files', 0);
    setTabCount('messages', 0); // keine Zahl des vorigen Agenten
    messageList.reset(); // Zeilen, Aufklappzustand, Fenster und Markierung weg; der nächste Agent beginnt neu
    pendingEntry = null;
    scrollPlan = { ...INITIAL_SCROLL };
    for (const key of TABS) delete lastSeen[key];
    endJob = null;
    resultCopy.reset();
    transcriptCopy.reset();
    stopTick();
    md.reset(); // Merkzettel leer; ein geplanter Färbe-Durchgang des vorigen Agenten endet ohne Wirkung
    filesDrawn = null;
  }

  function clearTerminal() {
    terminalState = null;
    termBlocks.clear();
    termFixed = null;
    termView.replaceChildren();
  }

  // ---------- Kopf ----------
  function sectionText(kind) {
    if (!detail) return '';
    return cleanText(entryText(detail, kind, kind === 'briefing' ? detail.briefing : detail.result));
  }

  function drawMeta() {
    if (!detail) return;
    const s = detail.summary || {};
    const metrics = metricsLine(s, elapsedMs(s.started, s.finished, Date.now()));
    const branch = worktreeLine(s);
    // Dateien und Nachrichten als Wörter hinter den Kennzahlen.
    const counts = metricCounts(s);
    const countWords = [counts.files > 0 ? metricCountText('files', counts.files) : '', counts.messages > 0 ? metricCountText('messages', counts.messages) : ''].filter(Boolean);
    setText(metaText, [metrics.text, ...countWords].join(' · '));
    // Branch mit Symbol als SVG; einmal gebaut, im Takt nur der Text.
    if (branch === '' && metaBranch !== null) {
      metaBranch.node.remove();
      metaBranch = null;
    } else if (branch !== '') {
      if (metaBranch === null) {
        const name = el('span', { className: 'detail__branch-name' });
        const node = el('span', { className: 'detail__branch' },
          ' · ', branchIcon(), el('span', { className: 'visually-hidden', text: T.view.worktreeBranch }), name);
        meta.append(node);
        metaBranch = { node, name };
      }
      setText(metaBranch.name, branch);
    }
    setAttr(meta, 'title', branch ? T.view.worktreeBranchTitle({ metrics: metrics.title, branch }) : metrics.title);
  }

  function drawHead() {
    const s = detail.summary || {};
    const view = stateView(s.state);
    // Chip: Symbol (12 px) und Wort mit Zeit in der Zustandsfarbe („Läuft seit 14:02“, „Fertig um 14:05“).
    setIcon(symbol, view.icon, { size: 'small' });
    setClass(chip, `detail__chip ${view.className}`);
    setText(stateEl, stateSinceText(s, { capital: true }));
    // Titel mit Umbruchstellen (<wbr>); nur bei geändertem Text neu, sonst bleiben die Knoten.
    const title = agentTitle(s.name, s.description);
    if (title !== nameDrawn) {
      nameDrawn = title;
      nameEl.replaceChildren();
      appendBreakable(nameEl, title);
    }
    drawOrigin();
    drawMeta();
  }

  /**
   * Zeile „gestartet von ‹…›“ aus agents.startedBy: mit agentId der Name als
   * Link-Knopf, sonst als Text; ohne Antwort oder Text verborgen, ebenso solange kein Inhalt gezeigt wird.
   */
  function drawOrigin() {
    if (!origin) return;
    const by = detail ? agents.startedBy(detail.summary || {}) : null;
    const text = by && typeof by.text === 'string' ? by.text : '';
    const agentId = text !== '' && typeof by.agentId === 'string' && by.agentId !== '' ? by.agentId : null;
    origin.text = text;
    origin.agentId = agentId;
    const shown = agentId !== null ? origin.link : origin.name;
    const spare = agentId !== null ? origin.name : origin.link;
    if (spare.parentNode) spare.remove();
    if (!shown.parentNode) origin.row.append(shown);
    setText(shown, text);
    if (agentId !== null) setAttr(origin.link, 'title', T.view.toTile({ name: text }));
    setHidden(origin.row, !contentShown || text === '');
  }

  // ---------- Verlauf ----------
  function renderBriefing() {
    const view = briefingView(briefingDrawn);
    const has = view.lines.length > 0;
    setHidden(briefingEl, !has);
    setHidden(briefingEmpty, has);
    const clamped = md.active() && view.collapsible && !briefingOpen;
    if (md.active()) {
      // ganz aufbereitet, eingeklappt nach Höhe (CSS); der Knopf zählt die verdeckten Quellzeilen.
      md.attach(briefingEl, has ? markdownNodes('history', 'briefing', briefingDrawn, () => [view.lines.join('\n')], historyNote) : []);
      setClass(briefingEl, clamped ? `${BRIEFING_CLASS} detail__briefing--clamped` : BRIEFING_CLASS);
      setText(briefingToggle, briefingOpen ? T.view.briefingCollapse
        : T.view.briefingMore({ n: view.hidden }));
    } else {
      setClass(briefingEl, BRIEFING_CLASS);
      setPlain(briefingEl, (view.collapsible && !briefingOpen ? view.preview : view.lines).join('\n'));
      setText(briefingToggle, briefingOpen ? T.view.briefingCollapse : T.view.briefingFull({ n: view.lines.length }));
    }
    // eingeklappt ist der aufbereitete Auftrag inert – Links und Codeblöcke unter der Kante sind keine Tab-Ziele
    // und nicht klickbar; erreichbar bleibt nur der Knopf (außerhalb). Aufgeklappt und ohne Aufbereitung nicht inert.
    if (briefingEl.inert !== clamped) briefingEl.inert = clamped;
    setHidden(briefingToggle, !view.collapsible);
    setAttr(briefingToggle, 'aria-expanded', String(briefingOpen));
    md.flush(); // ein neu aufbereiteter Auftrag (Umschalten, eine Datei mehr) bekommt seine Farben
  }

  function createStep(seq) {
    const record = {
      seq,
      root: null,
      head: null,
      arrow: el('span', { className: 'step__arrow', attrs: { 'aria-hidden': 'true' } }),
      kind: el('span', { className: 'step__kind', attrs: { 'aria-hidden': 'true' } }),
      tool: el('span', { className: 'step__tool' }),
      text: el('span', { className: 'step__text' }),
      status: el('span', { className: 'step__status', attrs: { 'aria-hidden': 'true' } }),
      statusText: el('span', { className: 'visually-hidden' }),
      body: null,
      path: null,
      lines: null,
      editor: null,
      spawnedId: null, // gestarteter Agent, den agents.spawned kennt, sonst null
      agent: null, // { state, symbol, label, open } – Zustand im Kopf und Knopf „Zum Agenten“, nur mit spawnedId
    };
    record.head = el('button', {
      className: 'step__head', attrs: { type: 'button', 'aria-expanded': 'false' },
      on: { click: () => toggleStep(seq) },
    }, record.arrow, record.kind, record.tool, record.text, record.status, record.statusText);
    setIcon(record.arrow, 'chevronRight', { size: 'small' });
    record.root = el('div', { className: 'step', attrs: { role: 'listitem' }, dataset: { seq: String(seq) } }, record.head);
    return record;
  }

  function fillStep(record) {
    const entry = stepEntries.get(record.seq);
    if (!entry) return;
    const view = stepView(entry);
    const isTool = view.kind === 'tool';
    const toolName = entry.tool || T.view.toolFallback;
    setData(record.root, 'kind', view.kind === 'tool' ? 'tool' : 'text');
    setData(record.root, 'status', view.status);
    setIcon(record.kind, view.kindIcon, { size: 'small' });
    setText(record.tool, isTool ? toolName : '');
    setHidden(record.tool, !isTool);
    // der Titel eines Text-Schritts ohne Markdown-Zeichen (Klartext des ersten Blocks), aus: erste Zeile roh.
    setText(record.text, isTool ? view.title.slice(toolName.length).trim() : (md.title(entry.text) ?? view.title));
    if (isTool) {
      setIcon(record.status, view.statusIcon, { size: 'small' });
      setClass(record.status, `step__status ${STATUS_CLASS[view.status] || STATUS_CLASS.ok}`);
      setText(record.statusText, view.statusText);
      if (!record.status.parentNode) record.head.append(record.status, record.statusText);
    } else if (record.status.parentNode) {
      record.status.remove();
      record.statusText.remove();
    }
    if (agents) drawSpawned(record, isTool ? entry.spawnedId : null);
    if (expanded.has(record.seq)) renderBody(record, view);
  }

  /**
   * Zustand des gestarteten Agenten am Werkzeugschritt: span.step__agent
   * im Kopf-Knopf vor dem Status des Werkzeugs, daneben im div.step der eigene Knopf „Zum Agenten“ (vor einem offenen
   * Körper). Ohne spawnedId oder wenn agents.spawned den Agenten nicht kennt (null): weder Zustand noch Knopf.
   */
  function drawSpawned(record, spawnedId) {
    const id = typeof spawnedId === 'string' && spawnedId !== '' ? spawnedId : null;
    const info = id !== null ? agents.spawned(id) : null;
    if (!info || typeof info !== 'object') {
      record.spawnedId = null;
      if (record.agent) {
        record.agent.state.remove();
        record.agent.open.remove();
        record.agent = null;
      }
      return;
    }
    record.spawnedId = id;
    if (!record.agent) {
      const symbolNode = el('span', { className: 'step__agent-symbol', attrs: { 'aria-hidden': 'true' } });
      const label = el('span', { className: 'step__agent-label' });
      const state = el('span', { className: 'step__agent' }, symbolNode, label);
      const open = el('button', { className: 'detail-link step__agent-open', text: T.view.toAgent, attrs: { type: 'button' } });
      onPress(open, ev => { if (record.spawnedId !== null) agents.onOpenAgent(record.spawnedId, ev); });
      record.head.insertBefore(state, record.status.parentNode === record.head ? record.status : null);
      record.root.insertBefore(open, record.head.nextSibling);
      record.agent = { state, symbol: symbolNode, label, open };
    }
    const view = stateView(info.state);
    const title = typeof info.title === 'string' ? info.title : '';
    setIcon(record.agent.symbol, view.icon, { size: 'small' });
    setText(record.agent.label, view.label);
    setClass(record.agent.state, `step__agent ${view.className}`);
    setAttr(record.agent.state, 'title', title !== '' ? `${title}: ${view.label}` : view.label);
    setAttr(record.agent.open, 'title', title !== '' ? T.view.toTile({ name: title }) : T.view.toTileFallback);
  }

  /** Pfad und Zeile des Schritts, wie er jetzt ist (die Knöpfe lesen beim Klick, nicht beim Zeichnen). */
  function stepTarget(seq) {
    const view = stepView(stepEntries.get(seq) || {});
    return { path: view.path, line: view.line ?? 1 };
  }

  function renderBody(record, view = stepView(stepEntries.get(record.seq) || {})) {
    if (!record.body) {
      record.path = el('button', { className: 'detail-link step__path', attrs: { type: 'button' } });
      onPress(record.path, () => {
        const target = stepTarget(record.seq);
        if (target.path !== '') openFile({ path: target.path, line: target.line });
      });
      record.lines = el('div', { className: 'step__lines' });
      const copy = copyButton(T.view.copy, () => {
        const entry = stepEntries.get(record.seq);
        return entry ? copyStepText(entry) : '';
      }, 'detail-link');
      record.editor = el('button', { className: 'detail-link step__editor', text: T.openInEditor, attrs: { type: 'button' } });
      onPress(record.editor, () => {
        const target = stepTarget(record.seq);
        if (target.path !== '') send('open-file', { path: target.path, line: target.line });
      });
      record.body = el('div', { className: 'step__body' }, record.path, record.lines,
        el('div', { className: 'step__actions' }, copy.button, record.editor));
      record.root.append(record.body);
    }
    setText(record.path, view.path);
    setAttr(record.path, 'title', T.view.openPath({ path: view.path }));
    setHidden(record.path, view.path === '');
    setHidden(record.editor, view.kind !== 'tool' || view.path === '');
    const lineNodes = lines => lines.map(line => el('div', { className: `step__line step__line--${line.cls}`, text: line.text }));
    const entry = view.kind === 'text' ? stepEntries.get(record.seq) : null;
    const prepared = entry ? md.prepare('history', record.seq, entry.text, filesOf()) : null;
    if (prepared === null) {
      record.lines.replaceChildren(...lineNodes(view.body));
    } else if (prepared.node) {
      // Aufbereitet: derselbe Knoten, solange sich der Text nicht ändert. Kein „läuft …“: ein Text läuft
      // nie, auch wenn der Host ihn mit status 'pending' schickt.
      md.attach(record.lines, [prepared.node]);
    } else {
      // Rohtext einmal je Eintrag, wie markdownNodes.
      prepared.raw ??= prepared.tooLong ? [historyNote(), ...lineNodes(view.body)] : lineNodes(view.body);
      md.attach(record.lines, prepared.raw);
    }
  }

  /**
   * Neue Dateiliste: aufgeklappte Text-Schritte im Verlauf noch einmal abrufen – der Merkzettel bereitet nur die
   * neu auf, deren Dateiangaben in Code jetzt anders verlinken; alle übrigen behalten ihren Knoten (attach ohne Wirkung).
   */
  function relinkSteps() {
    for (const record of steps.values()) {
      const entry = stepEntries.get(record.seq);
      if (record.body && entry && entry.kind === 'text') renderBody(record);
    }
  }

  function setExpanded(record, value) {
    if (value) {
      expanded.add(record.seq);
      renderBody(record);
      md.flush(); // Codeblöcke im aufgeklappten Text färben (ein Durchgang für alle, auch bei „Alle aufklappen“)
    } else {
      expanded.delete(record.seq);
      if (record.body) {
        record.body.remove();
        record.body = null;
        record.path = null;
        record.lines = null;
        record.editor = null;
      }
    }
    setAttr(record.head, 'aria-expanded', String(value));
    setIcon(record.arrow, value ? 'chevronDown' : 'chevronRight', { size: 'small' });
  }

  function toggleStep(seq) {
    const record = steps.get(seq);
    if (!record) return;
    const value = !expanded.has(seq);
    if (!value && allExpanded) {
      allExpanded = false;
      setText(allToggle, T.view.expandAll);
    }
    setExpanded(record, value);
  }

  function toggleAll() {
    allExpanded = !allExpanded;
    for (const record of steps.values()) {
      if (expanded.has(record.seq) !== allExpanded) setExpanded(record, allExpanded);
    }
    setText(allToggle, allExpanded ? T.view.collapseAll : T.view.expandAll);
  }

  function drawSteps(list) {
    const diff = diffEntries(historyState, list);
    historyState = diff.next;
    for (const seq of diff.remove) {
      const record = steps.get(seq);
      if (record) record.root.remove();
      steps.delete(seq);
      expanded.delete(seq);
    }
    for (const seq of diff.update) {
      const record = steps.get(seq);
      if (record) fillStep(record);
    }
    for (const seq of diff.add) {
      if (steps.has(seq)) continue;
      const record = createStep(seq);
      steps.set(seq, record);
      fillStep(record);
      if (allExpanded) setExpanded(record, true);
    }
    const order = [];
    const seen = new Set();
    for (const entry of list) {
      if (seen.has(entry.seq)) continue;
      seen.add(entry.seq);
      const record = steps.get(entry.seq);
      if (record) order.push(record.root);
    }
    placeInOrder(stepList, order);
  }

  /** @param {boolean} [relink] neue Dateiliste: gezeichnete Texte noch einmal abrufen. */
  function drawHistory(relink = false) {
    const s = detail.summary || {};
    const briefing = sectionText('briefing');
    if (briefing !== briefingDrawn || relink) {
      briefingDrawn = briefing;
      renderBriefing();
    }

    const list = workSteps(detail.entries);
    stepEntries = new Map(list.map(entry => [entry.seq, entry]));
    drawSteps(list);
    if (relink) relinkSteps();
    const hasEntries = Array.isArray(detail.entries) && detail.entries.length > 0;
    setHidden(allToggle, list.length === 0);
    setHidden(workEmpty, list.length > 0);
    setText(workEmpty, !hasEntries && s.hasTranscript === false
      ? T.view.workNoTranscript
      : T.view.workNone);

    const waiting = s.state === 'waiting' ? waitingNotice(s.attention || {}) : '';
    setText(noticeText, waiting);
    setHidden(notice, waiting === '');
    setHidden(hint, s.kind !== 'teammate');

    const result = sectionText('result');
    const running = isActiveState(s.state);
    const key = `${running}\u0000${result}`;
    if (key !== resultDrawn || relink) {
      resultDrawn = key;
      const has = result !== '';
      if (md.active()) md.attach(resultEl, has ? markdownNodes('history', 'result', result, () => [result], historyNote) : []);
      else setPlain(resultEl, result);
      setHidden(resultEl, !has);
      setText(resultEmpty, running ? T.view.resultRunning : T.view.resultNone);
      setHidden(resultEmpty, has);
      setHidden(resultCopy.button, !has);
    }
  }

  // ---------- Terminal ----------
  function termLines(lines) {
    return lines.map(line => el('div', { className: `term-line term-line--${line.cls}`, text: line.text }));
  }

  /** Fester Block des Terminals (Kopf, Auftrag, Ergebnis): einmal angelegt, danach derselbe Knoten. */
  function termSlot(slot) {
    if (!termFixed[slot]) termFixed[slot] = { node: el('div', { className: `term-block term-block--${slot}` }), key: null };
    return termFixed[slot];
  }

  function fixedBlock(slot, lines) {
    const key = lines.map(line => `${line.cls}\u0000${line.text}`).join('\n');
    const block = termSlot(slot);
    if (block.key !== key) {
      block.key = key;
      block.node.replaceChildren(...termLines(lines));
    }
    return block.node;
  }

  /** Ergebnis im Reiter „Ausgabe“, aufbereitet; dieselbe Hülle wie fixedBlock. */
  function markdownBlock(slot, text) {
    const block = termSlot(slot);
    block.key = null; // die Zeilen-Fassung (fixedBlock) zeichnet danach neu
    md.attach(block.node, terminalTextNodes(slot, text));
    return block.node;
  }

  function fillTermBlock(block, entry) {
    setData(block, 'status', typeof entry.status === 'string' ? entry.status : 'ok');
    const nodes = entry.kind === 'text' ? terminalTextNodes(entry.seq, entry.text) : null;
    if (nodes !== null) md.attach(block, nodes);
    else block.replaceChildren(...termLines(terminalLines({ entries: [entry] })));
  }

  /** @param {boolean} [relink] neue Dateiliste: auch unveränderte Text-Blöcke noch einmal abrufen. */
  function drawTerminal(relink = false) {
    if (terminalState === null) clearTerminal();
    if (!termFixed) termFixed = { head: null, briefing: null, result: null };
    const s = detail.summary || null;
    const entries = Array.isArray(detail.entries) ? detail.entries : [];
    setData(termView, 'state', s && typeof s.state === 'string' ? s.state : '');

    const list = workSteps(entries);
    const diff = diffEntries(terminalState, list);
    terminalState = diff.next;
    for (const seq of diff.remove) {
      const block = termBlocks.get(seq);
      if (block) block.remove();
      termBlocks.delete(seq);
    }
    const bySeq = new Map(list.map(entry => [entry.seq, entry]));
    for (const seq of diff.update) {
      const block = termBlocks.get(seq);
      if (block) fillTermBlock(block, bySeq.get(seq));
    }
    for (const seq of diff.add) {
      if (termBlocks.has(seq)) continue;
      const block = el('div', { className: 'term-block' });
      fillTermBlock(block, bySeq.get(seq));
      termBlocks.set(seq, block);
    }
    if (relink) {
      // Wie relinkSteps: nur Texte, deren Dateiangaben jetzt anders verlinken, bekommen neue Knoten (das Ergebnis ruft
      // markdownBlock unten bei jedem Zeichnen ab).
      for (const [seq, entry] of bySeq) {
        const block = entry && entry.kind === 'text' ? termBlocks.get(seq) : null;
        if (block) fillTermBlock(block, entry);
      }
    }

    const order = [
      fixedBlock('head', s ? terminalLines({ summary: s }) : []),
      fixedBlock('briefing', terminalLines({ entries: entries.filter(e => e && e.kind === 'briefing'), briefing: detail.briefing })),
    ];
    const seen = new Set();
    for (const entry of list) {
      if (seen.has(entry.seq)) continue;
      seen.add(entry.seq);
      const block = termBlocks.get(entry.seq);
      if (block) order.push(block);
    }
    order.push(md.active()
      ? markdownBlock('result', sectionText('result'))
      : fixedBlock('result', terminalLines({ entries: entries.filter(e => e && e.kind === 'result'), result: detail.result })));
    placeInOrder(termView, order);
  }

  // ---------- Reiter ----------
  function selectTab(key, { focus = false } = {}) {
    if (!TABS.includes(key)) return;
    if (key !== tab) {
      endJob = null; // „ans Ende“ des verlassenen Reiters gilt nicht mehr
      if (contentShown) {
        const leaving = panels[tab];
        scrollPlan[tab] = atBottom(leaving) ? 'end' : leaving.scrollTop;
        delete lastSeen[tab]; // der Plan gilt; der Hörer merkt neu, sobald der Reiter wieder gezeigt wird
      }
      if (tab === 'terminal') clearTerminal(); // unsichtbar wird das Terminal nicht gezeichnet
      tab = key;
      for (const name of TABS) {
        setAttr(tabButtons[name], 'aria-selected', String(name === tab));
        setAttr(tabButtons[name], 'tabindex', name === tab ? '0' : '-1');
      }
      if (contentShown) {
        if (tab === 'terminal') drawTerminal();
        applyPanels();
        applyScrollPlan(tab);
        md.flush(); // Codeblöcke des eben gezeichneten Terminals färben
      }
      // Kontextmenü einer jetzt verborgenen Zeile im Reiter „Dateien“: zu.
      if (fileMenu) fileMenu.closeIfDetached();
      revealPending(); // ein Eintrag aus open(id, { entryId }) wartete auf den Reiter „Nachrichten“
    }
    if (focus) tabButtons[key].focus();
  }

  function onTabKey(ev) {
    const action = tabKeyAction(ev);
    if (action === null) return;
    ev.preventDefault();
    const index = TABS.indexOf(tab);
    const next = action === 'first' ? 0
      : action === 'last' ? TABS.length - 1
        : (index + (action === 'next' ? 1 : -1) + TABS.length) % TABS.length;
    selectTab(TABS[next], { focus: true });
  }

  // ---------- Takt ----------
  function stopTick() {
    if (tickTimer !== null) clearInterval(tickTimer);
    tickTimer = null;
  }

  function syncTick() {
    const active = openId !== null && !!detail && isActiveState((detail.summary || {}).state);
    if (active && tickTimer === null) tickTimer = setInterval(drawMeta, TICK_MS);
    else if (!active) stopTick();
  }

  // ---------- Tasten ----------
  /** Esc ohne Zusatztaste bei offener Ansicht schließt sie (preventDefault); → true, wenn behandelt. */
  function escape(ev) {
    if (detailKeyAction(ev) !== 'close' || openId === null) return false;
    ev.preventDefault();
    close(ev);
    return true;
  }

  if (drawer) root.addEventListener('keydown', escape);

  // ---------- Schnittstelle ----------
  /**
   * Öffnet die Ansicht für den Agenten: tab wählt einen Reiter (ohne Fokus), entryId ist
   * ein Eintrag, den der Reiter „Nachrichten“ aufgeklappt, markiert und in der Mitte zeigt, sobald er da ist. Derselbe
   * Agent: keine neue Anfrage, nur Reiter und Eintrag. Ohne Optionen bleibt der gewählte Reiter.
   * focus: true setzt den Fokus auf „Liste“ (nur in der Schublade; main.js, wenn er vorher in der Seitenleiste lag).
   * @param {string} id
   * @param {{ tab?: string | null, entryId?: string | null, focus?: boolean }} [options]
   */
  function open(id, { tab: wanted = null, entryId = null, focus = false } = {}) {
    const key = typeof id === 'string' ? id : '';
    if (key === '') return;
    const entry = typeof entryId === 'string' && entryId !== '' ? entryId : null;
    if (key === openId) {
      pendingEntry = entry;
      if (TABS.includes(wanted)) selectTab(wanted);
      revealPending();
      focusList(focus);
      return;
    }
    openId = key;
    resetAgent();
    if (drawer) setHidden(root, false);
    showMessage(T.view.loading);
    // Erst nach showMessage: ohne gezeigten Inhalt merkt selectTab keine Lage und wendet keinen Bildlaufplan an.
    if (TABS.includes(wanted)) selectTab(wanted);
    pendingEntry = entry;
    if (pendingEntry !== null) scrollPlan.messages = null; // die Lage bestimmt dann reveal (Mitte), nicht „Ende“
    send('agent-detail', { id: key });
    focusList(focus);
  }

  /**
   * Das Detail in der Karte wird mit einem anderen Reiter der Schublade verborgen (display:none: der Browser verliert den
   * Bildlauf, clientHeight ist 0) und beim Zurückwechseln gezeigt.
   * Verbergen merkt Bildlauf oder „ans Ende folgen“ des sichtbaren Reiters als Plan (wie beim Wechsel der eigenen Reiter),
   * update() misst solange nicht, Zeigen wendet den Plan an.
   * @param {boolean} visible
   */
  function setShown(visible) {
    const next = visible !== false;
    if (next === shown) return;
    shown = next;
    if (!contentShown) return;
    if (!shown) {
      const panel = panels[tab];
      // Gemerkte Lage (scroll-Hörer); ohne sie nur messen, solange das Feld Maße hat, sonst der vorige Plan, zuletzt „Ende“.
      if (lastSeen[tab] !== undefined) scrollPlan[tab] = lastSeen[tab];
      else if (panel.clientHeight > 0) scrollPlan[tab] = atBottom(panel) ? 'end' : panel.scrollTop;
      else scrollPlan[tab] ??= 'end';
      endJob = null;
    } else {
      applyScrollPlan(tab);
    }
  }

  /** Fokus auf „Liste“, wenn er vorher in der Schublade lag (main.js übergibt focus); sonst bleibt er, wo er ist. */
  function focusList(wanted) {
    if (wanted === true && listButton) listButton.focus();
  }

  /** @param {Event} [trigger] auslösendes Ereignis (Esc, Eingabe oder Klick auf „Liste“) – geht an onClose. */
  function close(trigger) {
    if (openId === null) return;
    const id = openId;
    openId = null;
    pendingEntry = null;
    resetAgent();
    if (drawer) setHidden(root, true);
    else showMessage(T.view.pickAgent);
    send('agent-detail', { id: '' });
    if (onClose) onClose(trigger, { id });
  }

  function update(message) {
    if (!message || openId === null || message.id !== openId) return;
    const next = message.detail;
    if (!next || typeof next !== 'object') {
      resetAgent();
      showMessage(T.view.noData);
      return;
    }
    const version = next.summary && Number.isFinite(next.summary.version) ? next.summary.version : null;
    if (version !== null && version === drawnVersion) return;

    const first = !contentShown;
    const visible = panels[tab];
    // Verborgen (display:none, clientHeight 0) gilt der gemerkte Plan statt einer Messung (setShown).
    const follow = !first && tab !== 'files' && (shown ? atBottom(visible) : scrollPlan[tab] === 'end'); // die Liste der Dateien folgt nicht ans Ende
    detail = next;
    drawnVersion = version;
    // Ändert sich die Dateiliste, verlinken Dateiangaben in schon gezeichneten Texten vielleicht anders.
    const fileKey = filesKey(next.files);
    const relink = md.active() && filesDrawn !== null && fileKey !== filesDrawn;
    filesDrawn = fileKey;
    drawHead();
    drawHistory(relink);
    drawFiles();
    drawMessages(tab === 'messages' && shown ? follow : scrollPlan.messages === 'end'); // folgt jeder Version, auch verborgen
    if (tab === 'terminal') drawTerminal(relink);
    if (first) showContent();
    else if (follow && shown) scrollToEnd(visible);
    syncTick();
    revealPending(); // nach Bildlaufplan und Folgen: der Eintrag aus open(id, { entryId }) bestimmt die Lage
    md.flush(); // Syntaxfarben neu eingehängter Texte im nächsten Durchgang
  }

  /**
   * fragt agents neu (die Seite ruft es nach jedem agents) und zeichnet nur „gestartet von“ und
   * die Agent-Schritte – der Aufrufer kann nach dem Kind bekannt werden, der Zustand des gestarteten
   * Agenten ändert sich ohne neue Version dieses Agenten. Ohne agents oder ohne Daten wirkungslos.
   */
  function refreshAgents() {
    if (!agents || !detail) return;
    drawOrigin();
    for (const record of steps.values()) {
      const entry = stepEntries.get(record.seq);
      const id = entry && entry.kind === 'tool' ? entry.spawnedId : null;
      if (record.agent || (typeof id === 'string' && id !== '')) drawSpawned(record, id);
    }
  }

  if (drawer) setHidden(root, true);
  else showMessage(T.view.pickAgent);

  return {
    open,
    close,
    update,
    currentId: () => openId,
    setShown,
    escape,
    refreshAgents,
    applyConfig,
    openLink,
  };
}
