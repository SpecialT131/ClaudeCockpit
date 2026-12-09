// agents-page.js – Seitenlogik des Agentenfensters
// Stand: 2026-12-06

import { el, onPress, setText, setAttr, dropAttr, setData, setClass, setHidden } from './dom.js';
import { createAgentWindowView, drawHeadChips } from './agent-window-view.js';
import { buildFrames, chooseSelection, startedBy, mostUrgent, peekText, windowFolder } from './agent-window-groups.js';
import { stateCounts, stateView, isActiveState, isFinalState, agentTitle, parseTime, collapseDoneMs } from './agent-states.js';
import { createAgentDetail } from './agent-detail.js';
import { createDetailMarkdownDom } from './detail-markdown.js';
import { createTaskBlock } from './team-frame.js';
import { gitLabel, BRANCH_ICON } from './git-format.js';
import { branchIcon, setIcon } from './icons.js';
import { createBannerBar } from './banner-bar.js';
import { createEditorChoice } from './editor-choice.js';
import { createContextMenu } from './context-menu.js';
import { createFileMenu } from './file-menu.js';
import { clickAction, pathKey } from './file-kinds.js';
import { openMessage } from './workfile-format.js';
import { createMessagesTab } from './messages-tab.js';
import { createHistoryTab } from './history-tab.js';
import { tabKeyAction } from './detail-format.js';
import { BACKGROUND_FRAME } from './background-format.js';
import { createGuide } from './guide-bubble.js';
import { guideKey } from './guide-plan.js';
import { GUIDE_SERIES, GUIDE_TEXTS } from './guide-hints.js';
import { icon } from './icons.js';
import {
  VIEWS, KEY_LINE, KEY_LINE_PARTS, KEY_HELP, windowKey, isOpenFileRelease, nextView, nearest, firstFullyVisible,
} from './agent-window-keys.js';
import { agentWindowTexts } from './texts/agent-window.js';

/** Schlüssel der gemerkten Auswahl in localStorage. */
const SELECTED_KEY = 'cockpit.agentWindow.selected';
const TICK_MS = 1000;
const DEFAULT_TILE_MIN = Object.freeze({ width: 340, height: 200 });
const NO_FILE_TEXT = agentWindowTexts.help.noFileChanged;
const PEEK_EMPTY = agentWindowTexts.help.peekEmpty;
const PEEK_HINT = agentWindowTexts.help.peekHint;
const HELP_TITLE = agentWindowTexts.help.title;
const HELP_HINT = agentWindowTexts.help.hint;
const HELP_CLOSE = agentWindowTexts.help.close;
/** Abstand des Kurzblicks zur Kachel und zum Fensterrand (px). */
const PEEK_GAP = 4;
const PEEK_MARGIN = 8;
/** Frist eines Ziels ohne Fokus, dessen Lauf noch nicht im letzten agents stand, in ms der Seitenuhr. */
const QUIET_TARGET_MS = 30000;

/** Ansichten mit Zeitleiste statt Rahmen: „Nachrichten“ und „Verlauf“. */
const isTimeline = view => view === 'messages' || view === 'history';

function hasText(value) {
  return typeof value === 'string' && value !== '';
}

function positive(value, fallback) {
  return Number.isFinite(value) && value > 0 ? value : fallback;
}

function byIdOf(agents) {
  const map = new Map();
  for (const agent of Array.isArray(agents) ? agents : []) {
    if (agent && typeof agent === 'object' && typeof agent.id === 'string' && agent.id !== '') map.set(agent.id, agent);
  }
  return map;
}

function lineOf(entry) {
  return Number.isInteger(entry.line) && entry.line >= 1 ? entry.line : 1;
}

function isTextField(node) {
  if (!node || node.nodeType !== 1) return false;
  return node.tagName === 'INPUT' || node.tagName === 'TEXTAREA' || node.tagName === 'SELECT' || node.isContentEditable === true;
}

/** Alle Laufrahmen, auch die inneren von „Frühere Sitzung“. */
function runFramesOf(frames) {
  const out = [];
  for (const frame of Array.isArray(frames) ? frames : []) {
    if (frame.kind === 'run') out.push(frame);
    else if (frame.kind === 'earlier') out.push(...runFramesOf(frame.inner));
  }
  return out;
}

/** Wurzeln aller gezeigten Familien: Rahmen, Gates eines Laufs, innere Rahmen von „Frühere Sitzung“. */
function shownRoots(frames, out = new Set()) {
  for (const frame of Array.isArray(frames) ? frames : []) {
    for (const family of Array.isArray(frame.families) ? frame.families : []) out.add(family.rootId);
    for (const gate of Array.isArray(frame.gates) ? frame.gates : []) {
      for (const family of Array.isArray(gate.families) ? gate.families : []) out.add(family.rootId);
    }
    if (Array.isArray(frame.inner)) shownRoots(frame.inner, out);
  }
  return out;
}

/** Steht der Agent in einem Gate des Laufrahmens? */
function holdsAgent(frame, id) {
  return (Array.isArray(frame.gates) ? frame.gates : []).some(gate =>
    (Array.isArray(gate.families) ? gate.families : []).some(family => family.members.some(member => member.id === id)));
}

/** Letzte ganz sichtbare Kachel (größtes top, dann left); Gegenstück zu firstFullyVisible. */
function lastFullyVisible(candidates, viewport) {
  let best = null;
  for (const c of candidates) {
    if (c.rect.top < viewport.top || c.rect.bottom > viewport.bottom) continue;
    if (best === null || c.rect.top > best.rect.top || (c.rect.top === best.rect.top && c.rect.left > best.rect.left)) best = c;
  }
  return best === null ? null : best.key;
}

/**
 * @param {{ bridge: { send: Function, on: Function, log?: Function }, byId: (id: string) => any, doc?: Document,
 *   storage?: Storage | null, startBridge?: () => void, setTheme?: (setting: unknown) => void,
 *   setTermScheme?: (value: unknown) => void, now?: () => number,
 *   win?: Window | null, markdownit?: Function | null, prism?: object | null }} options
 * @returns {{ start: () => void, readonly target: object | null, readonly lastDetail: object | null }}
 */
export function createAgentsPage({
  bridge, byId, doc = document, storage = null, startBridge = () => {}, setTheme = () => {}, setTermScheme = () => {},
  now = () => Date.now(),
  win = typeof window !== 'undefined' ? window : null, markdownit, prism = null,
} = {}) {
  const send = (type, fields) => bridge.send(type, fields);
  const app = byId('app');
  const left = byId('aw-left');
  const messagesEl = byId('aw-messages');
  const historyEl = byId('aw-history');
  const detailRoot = byId('aw-detail');
  const viewsEl = byId('aw-views');
  const viewTabs = {
    tiles: byId('aw-view-tiles'), list: byId('aw-view-list'), messages: byId('aw-view-messages'), history: byId('aw-view-history'),
  };
  const peekEl = byId('aw-peek');
  const helpEl = byId('aw-help');

  // ---------- Zustand ----------
  let snapshot = null; // letzte Nachricht agents (TrackerSnapshot)
  let sessionRoot = null; // geprüfter Arbeitsordner der Sitzung aus session.info.cwd; null = unbekannt bzw. abgelehnt
  let agentsById = new Map();
  let seenAgents = false;
  let teamMessage = null; // letzte Nachricht team
  let teamVersion = -1; // gezeichnete Version von team (der Handschlag schickt 0)
  let selectedId = null;
  let storedId = readStored();
  let tileMin = DEFAULT_TILE_MIN;
  let sessionExpanded = false;
  let focusedAtOpen = false;
  let pendingRelease = null; // { key, fn }: Fokus nach dem Loslassen der Taste
  let armed = null; // { target }: O gedrückt, geöffnet wird beim Loslassen
  let timer = null;
  let ready = false;
  let rendering = false;
  let current = 'tiles'; // sichtbare Ansicht (tiles | list | messages | history)
  let pendingTarget = null; // Ziel des Hosts vor dem ersten agents
  let quietTarget = null; // { runKey, at }: Ziel ohne Fokus, dessen Lauf noch nicht im letzten agents stand
  let lastDetail = null; // letzte Nachricht agent-detail (Kurzblick, O)
  let overlay = null; // 'peek' | 'help' | null
  let overlayReturn = null; // Element mit dem Fokus vor der Einblendung
  const listLines = new Map(); // Laufrahmen → beginnt in der Liste als Zeile (bis die Liste verlassen wird)
  const ui = {
    view: 'tiles', frameChoices: new Map(), doneExpanded: new Set(), gateChoices: {}, hoverFrame: null, hoverSince: null,
    finalSince: new Map(), collapseDoneMs: collapseDoneMs(null), idleExpanded: new Set(), idleSince: new Map(),
    keepRoots: new Set(), // Wurzeln, die unter der Maus zuletzt zu sehen waren
  };

  // ---------- Speicher ----------
  function readStored() {
    try {
      const value = storage ? storage.getItem(SELECTED_KEY) : null;
      return typeof value === 'string' && value !== '' ? value : null;
    } catch {
      return null;
    }
  }

  function writeStored(id) {
    try {
      if (storage) storage.setItem(SELECTED_KEY, id);
    } catch {
      // Ohne Speicher gilt die Auswahl nur bis zum Schließen.
    }
  }

  // ---------- Linke Spalte ----------
  // Aufgaben ohne Team: oben in der linken Spalte, vor Leersatz und Rahmen.
  const sessionBlock = createTaskBlock({
    progress: true, owners: 'auto',
    onToggle: () => {
      sessionExpanded = !sessionExpanded;
      drawSessionTasks();
    },
  });
  setClass(sessionBlock.root, 'task-block task-block--session');
  setAttr(sessionBlock.root, 'id', 'session-tasks');
  left.insertBefore(sessionBlock.root, byId('aw-empty'));

  const view = createAgentWindowView({ left, frames: byId('aw-frames'), empty: byId('aw-empty') }, {
    onSelect: id => select(id),
    onToggleFrame: (key, open) => {
      ui.frameChoices.set(key, open);
      render();
    },
    // Die Bedienung von „‹n› fertig“ und „‹n› untätig“ gibt das Einfrieren frei (wie in der Schublade), sonst ließe sich
    // unter der Maus nichts mehr einklappen.
    onToggleDone: (key, open) => {
      if (open) ui.doneExpanded.add(key);
      else ui.doneExpanded.delete(key);
      ui.keepRoots = new Set();
      render();
    },
    onToggleIdle: (key, open) => {
      if (open) ui.idleExpanded.add(key);
      else ui.idleExpanded.delete(key);
      ui.keepRoots = new Set();
      render();
    },
    onToggleGate: (runKey, gateKey, open) => {
      const choices = ui.gateChoices[runKey] ?? (ui.gateChoices[runKey] = {});
      choices[gateKey] = open;
      render();
    },
    onHover: key => {
      if (key === ui.hoverFrame) return;
      ui.hoverFrame = key;
      ui.hoverSince = key === null ? null : now();
      render();
    },
  });

  const messagesTab = createMessagesTab(messagesEl, {
    send,
    onOpenAgent: (agentId, entryId, ev) => openFromMessages(agentId, entryId, ev),
    onOpenRun: (runKey, ev) => runTarget({ runKey, agentId: null }, ev),
    onEscape: () => {}, // Esc im leeren Filterfeld: sonst nichts (5.8)
    onFocusLost: () => viewTabs.messages.focus(),
  });

  // Ansicht „Verlauf“: history-request schickt die Ansicht selbst.
  const historyTab = createHistoryTab(historyEl, {
    send,
    onOpenAgent: (agentId, ev) => openAgent(agentId, ev),
    onOpenRun: (runKey, ev) => runTarget({ runKey, agentId: null }, ev),
    onFocusLost: () => viewTabs.history.focus(),
  });

  /** Bereich und Steuerung einer Zeitleisten-Ansicht. */
  const timelineOf = key => (key === 'history' ? { panel: historyEl, tab: historyTab } : { panel: messagesEl, tab: messagesTab });

  // ---------- Detailansicht, Kontextmenü, Hinweise, Dialog ----------
  // Kontextmenü der Dateizeilen: ohne Terminal, ohne „Diff gegen HEAD“; bannerBar liest es erst beim Kopieren.
  const fileMenu = createFileMenu({
    menu: createContextMenu({ id: 'file-menu', label: agentWindowTexts.help.fileMenuLabel, doc, onClosed: () => focusHome() }),
    send,
    onCopied: text => bannerBar.notice(text),
  });

  const detail = createAgentDetail(detailRoot, {
    send,
    layout: 'pane',
    // Klick auf eine Datei: Programmdateien ohne Änderungen in den Editor, alles andere als Reiter im Hauptfenster.
    onOpenFile: request => bridge.send(...openMessage(clickAction(request), request)),
    fileMenu,
    markdown: markdownit === undefined ? null : createDetailMarkdownDom(markdownit, {
      prism,
      onLink: (info, ev) => detail.openLink(info, ev),
      log: text => { if (typeof bridge.log === 'function') bridge.log('warn', text); },
    }),
    // Relative Datei-Links eines Agententexts gegen den Arbeitsordner der Sitzung.
    sessionRoot: () => sessionRoot,
    agents: {
      startedBy: summary => {
        const id = summary && typeof summary.id === 'string' ? summary.id : null;
        const agent = (id !== null ? agentsById.get(id) : undefined) ?? summary;
        return startedBy(agent, agentsById, snapshot?.workflows);
      },
      spawned: id => {
        const agent = agentsById.get(id);
        return agent ? { state: agent.state, title: agentTitle(agent.name, agent.description) } : null;
      },
      onOpenAgent: (id, ev) => openAgent(id, ev),
    },
  });
  setData(detailRoot, 'empty', 'true');

  const bannerBar = createBannerBar(byId('banners'), doc, { onClosed: () => focusHome() });
  const editorChoice = createEditorChoice(byId('editor-choice'), { send, onClosed: () => focusHome() });

  // ---------- Kopf ----------
  const gitEl = byId('aw-git');
  const countsEl = byId('aw-counts');
  const folderEl = byId('aw-folder');
  const sepEl = byId('aw-sub-sep');
  setIcon(byId('aw-head-icon'), 'agents', { size: 'head' });
  const gitIcon = el('span', { className: 'aw-head__git-icon' }, branchIcon());
  const gitMark = el('span', { className: 'aw-head__git-mark' }); // Symbol bei Fehler und zu altem git (label.mark)
  const gitValue = el('span', { className: 'aw-head__git-value' });
  gitEl.replaceChildren(gitIcon, gitMark, el('span', { className: 'visually-hidden', text: 'Git: ' }), gitValue);
  // Fuß: je Paar kbd.wb-kbd (Tasten) + Wort; title trägt die ganze Zeile.
  const keysEl = byId('aw-keys');
  setAttr(keysEl, 'title', KEY_LINE);
  keysEl.replaceChildren(...KEY_LINE_PARTS.map(({ keys, word }) =>
    el('span', { className: 'aw-keys__item' }, el('kbd', { className: 'wb-kbd', text: keys }), ` ${word}`)));

  function drawHead() {
    const present = [...agentsById.values()].filter(agent => agent.currentSession !== false);
    drawHeadChips(countsEl, stateCounts(present));
  }

  // Unterzeile: Ordner der Sitzung · git; der Trenner steht nur, wenn beide sichtbar sind.
  function drawSub() {
    const folder = windowFolder(sessionRoot);
    setHidden(folderEl, folder === '');
    setText(folderEl, folder);
    if (folder === '') dropAttr(folderEl, 'title'); else setAttr(folderEl, 'title', sessionRoot);
    setHidden(sepEl, folderEl.hidden || gitEl.hidden);
  }

  function drawGit(gitSnapshot) {
    const label = gitLabel(gitSnapshot);
    setHidden(gitEl, label.hidden);
    if (label.hidden) {
      dropAttr(gitEl, 'title');
      drawSub();
      return;
    }
    setData(gitEl, 'state', label.state);
    setHidden(gitIcon, label.icon !== BRANCH_ICON);
    setIcon(gitMark, label.mark ?? null);
    setText(gitValue, label.icon === BRANCH_ICON ? label.value : label.text);
    // Nur Anzeige: der letzte Satz „Klicken zeigt die Liste.“ gilt nur für den Knopf der Statusleiste.
    const lines = label.title.split('\n');
    setAttr(gitEl, 'title', (label.clickable ? lines.slice(0, -1) : lines).join('\n'));
    drawSub();
  }

  function drawSessionTasks() {
    const tasks = teamMessage && teamMessage.sessionTasks && typeof teamMessage.sessionTasks === 'object'
      ? teamMessage.sessionTasks : null;
    sessionBlock.update(tasks, { expanded: sessionExpanded });
  }

  // ---------- Kurzblick und Hilfe (feste Vorlagen; Texte als Text) ----------
  setAttr(peekEl, 'tabindex', '-1');
  const peekSymbol = el('span', { className: 'state-symbol', attrs: { 'aria-hidden': 'true' } });
  const peekState = el('span', { className: 'aw-peek__state' });
  const peekName = el('span', { className: 'aw-peek__name' });
  const peekBody = el('p', { className: 'aw-peek__text' });
  peekEl.replaceChildren(el('p', { className: 'aw-peek__head' }, peekSymbol, peekState, peekName), peekBody,
    el('p', { className: 'aw-peek__hint', text: PEEK_HINT }));

  setAttr(helpEl, 'tabindex', '-1');
  const helpClose = el('button', { className: 'button aw-help__close', attrs: { type: 'button' }, text: HELP_CLOSE });
  onPress(helpClose, () => closeOverlay(true));
  // „Hinweise erneut zeigen“ (Erste Anleitung, G 10): vergisst die drei Hinweise des Fensters und startet die Folge neu.
  const helpGuide = el('button', { className: 'button aw-help__guide', attrs: { type: 'button' } }, icon('lightbulb'),
    el('span', { text: GUIDE_TEXTS.agentsAgain }));
  onPress(helpGuide, () => {
    send('guide-reset', { ids: [...GUIDE_SERIES.agents] });
    closeOverlay(true);
    guide.startSeries({ force: true, all: true }); // all: Reset und Anfrage haben beim Host keine feste Reihenfolge
  });
  helpEl.replaceChildren(
    el('h2', { className: 'aw-help__title', text: HELP_TITLE }),
    el('table', { className: 'aw-help__table' }, el('tbody', null, ...KEY_HELP.map(({ keys, text }) =>
      el('tr', { className: 'aw-help__row' }, el('th', { attrs: { scope: 'row' }, text: keys }), el('td', { text }))))),
    el('div', { className: 'aw-help__foot' }, el('span', { text: HELP_HINT }), helpGuide, helpClose));

  // ---------- Erste Anleitung ----------
  // Drei Hinweise (agents.views, agents.frames, agents.detail) als Folge beim ersten Öffnen, sobald die erste Kachel da ist; die Freigabe
  // der Folge je Prozess vergibt der Host (abgelehnt: die Seite fragt bis zum nächsten Öffnen nicht erneut). Blase nie mit Fokuszug.
  let guideConfigured = false; // config mit dem Teil guide ist da
  let guideOpened = false; // die Folge beim Öffnen ist entschieden (angefragt oder wegen „aus“ übergangen)
  const guideLive = byId('aw-guide-live');
  const guide = createGuide({
    doc, win: 'agents', send, host: byId('aw-guide-host') ?? null,
    isCovered: () => overlay !== null, // Hilfe oder Kurzblick offen
    isActive: () => doc.hidden !== true,
    fallbackFocus: () => focusHome(),
    announce: text => {
      if (!guideLive) return;
      setText(guideLive, '');
      setText(guideLive, text);
    },
  });
  /** Die Folge beim Öffnen: einmal, nach config (mit guide) und der ersten Kachel. „Aus“ gilt als entschieden. */
  function guideTryOpen() {
    if (guideOpened || !guideConfigured || !seenAgents || agentsById.size === 0) return;
    guideOpened = true;
    guide.openWindow();
  }
  /** Nach jeder Änderung von Ansicht, Rahmen, Detail oder Einblendung: eine wartende Blase erscheint, sobald ihr Ziel sichtbar ist. */
  const guideRelayout = () => { guideTryOpen(); guide.relayout(); };
  doc.addEventListener('visibilitychange', guideRelayout);

  // ---------- Zeichnen und Takt ----------
  function render() {
    const nowMs = now();
    // Vor dem ersten agents gibt es noch keinen Stand: weder Leersatz noch Rahmen.
    // Einfrieren: ohne Maus über einem Rahmen hält nichts; unter der Maus gilt, was zuletzt zu sehen war.
    if (ui.hoverFrame === null) ui.keepRoots = new Set();
    if (seenAgents) {
      const base = { ...ui, selectedId };
      const frames = buildFrames(snapshot, teamMessage, base, nowMs);
      // Nur die Kacheln merken: in der Liste klappt nichts ein, zurück in den Kacheln gilt wieder deren letzter Stand.
      if (ui.hoverFrame !== null && ui.view === 'tiles') ui.keepRoots = shownRoots(frames);
      if (ui.view === 'list') startRunsAsLines(frames, base, nowMs);
      rendering = true;
      try {
        view.render(frames, agentsById, { view: ui.view, selectedId, nowMs, tileMin });
      } finally {
        rendering = false;
      }
    }
    drawHead();
    syncTimer(nowMs);
    guideRelayout();
  }

  /** Liste (5.4): ein Lauf, der nach den Regeln der Kacheln schon eine Zeile ist, beginnt auch hier als Zeile. */
  function startRunsAsLines(frames, base, nowMs) {
    const runs = runFramesOf(frames);
    if (runs.some(frame => !listLines.has(frame.key))) {
      const asTiles = new Map(runFramesOf(buildFrames(snapshot, teamMessage, { ...base, view: 'tiles' }, nowMs))
        .map(frame => [frame.key, frame]));
      for (const frame of runs) {
        if (listLines.has(frame.key)) continue;
        const tiles = asTiles.get(frame.key);
        listLines.set(frame.key, !!tiles && tiles.runLine !== null && tiles.expanded === false);
      }
    }
    for (const frame of runs) {
      if (listLines.get(frame.key) !== true || frame.runLine === null || ui.frameChoices.has(frame.key)) continue;
      if (selectedId !== null && holdsAgent(frame, selectedId)) continue;
      frame.expanded = false;
    }
  }

  /** Muss der 1-s-Takt laufen? Aktive Agenten, laufende Läufe, Einklappfristen von Familien und Laufzeilen. */
  function needsTick(nowMs) {
    const pending = end => ui.collapseDoneMs > 0 && Number.isFinite(end) && nowMs - end <= ui.collapseDoneMs;
    for (const agent of agentsById.values()) {
      if (isActiveState(agent.state)) return true;
      if (isFinalState(agent.state) && pending(parseTime(agent.finished) ?? ui.finalSince.get(agent.id))) return true;
    }
    for (const run of Array.isArray(snapshot?.workflows) ? snapshot.workflows : []) {
      if (!run || typeof run !== 'object') continue;
      if (run.state === 'running' || pending(parseTime(run.finished))) return true;
    }
    return false;
  }

  function syncTimer(nowMs) {
    const busy = needsTick(nowMs);
    if (busy && timer === null) timer = setInterval(render, TICK_MS);
    else if (!busy && timer !== null) {
      clearInterval(timer);
      timer = null;
    }
  }

  function trackFinal(nowMs) {
    const next = new Map();
    for (const agent of agentsById.values()) {
      if (!isFinalState(agent.state)) continue;
      const since = ui.finalSince.get(agent.id);
      next.set(agent.id, Number.isFinite(since) ? since : nowMs);
    }
    ui.finalSince = next;
  }

  /** Beginn der Untätigkeit je Agent: gemerkt, solange er idle bleibt, sonst entfernt. */
  function trackIdle(nowMs) {
    const next = new Map();
    for (const agent of agentsById.values()) {
      if (agent.state !== 'idle') continue;
      const since = ui.idleSince.get(agent.id);
      next.set(agent.id, Number.isFinite(since) ? since : nowMs);
    }
    ui.idleSince = next;
  }

  // ---------- Ansichten ----------
  function drawViewTabs() {
    for (const key of VIEWS) {
      setAttr(viewTabs[key], 'aria-selected', String(key === current));
      setAttr(viewTabs[key], 'tabindex', key === current ? '0' : '-1');
    }
    setData(app, 'view', current);
  }

  /**
   * Verbirgt den Bereich einer Zeitleisten-Ansicht. Ein Fokus darin fiele beim Verbergen ohnehin auf body (Chromium);
   * ausdrücklich, damit das nächste Zeichnen ihn nicht als „verschwunden“ auf die Auswahl legt, solange der Aufrufer
   * selbst entscheidet.
   */
  function hideTimeline(key) {
    const { panel, tab } = timelineOf(key);
    const lost = !nothingFocused(doc.activeElement) && panel.contains(doc.activeElement) ? doc.activeElement : null;
    setHidden(panel, true);
    tab.hidden();
    if (lost && typeof lost.blur === 'function') lost.blur();
  }

  /**
   * Wechselt die Ansicht. focusTab: Fokus auf den Reiter (Umschalter); moveFocus false: der Aufrufer bewegt den Fokus
   * selbst („Zum Agenten“, Ziel). Sonst geht ein Fokus im nun verborgenen Teil auf den Reiter bzw. die Auswahl.
   */
  function setView(next, { focusTab = false, moveFocus = true } = {}) {
    if (!VIEWS.includes(next)) return;
    if (next !== current && overlay === 'peek') closeOverlay(true); // der Kurzblick bliebe an der alten Stelle
    const before = current;
    const active = doc.activeElement;
    const onSwitcher = !nothingFocused(active) && viewsEl.contains(active);
    const inLeft = !nothingFocused(active) && left.contains(active);
    if (next !== before) {
      current = next;
      drawViewTabs();
      if (isTimeline(next)) {
        if (isTimeline(before)) hideTimeline(before); // „Nachrichten“ ↔ „Verlauf“
        const { panel, tab } = timelineOf(next);
        setHidden(panel, false); // erst sichtbar, dann shown()
        tab.shown();
      } else {
        if (next !== ui.view) {
          if (ui.view === 'list') listLines.clear();
          ui.view = next;
        }
        // Auch zurück aus „Nachrichten“ oder „Verlauf“ in dieselbe Ansicht: Solange sie offen waren, waren die Rahmen
        // verborgen und die Reihen der Familien ungemessen.
        render(); // noch mit sichtbarer Zeitleiste: ein Fokus dort gilt der Ansicht nicht als verschwunden
        if (isTimeline(before)) hideTimeline(before);
      }
    }
    if (focusTab || onSwitcher) viewTabs[next].focus();
    else if (moveFocus && inLeft && next !== before) {
      if (isTimeline(next)) viewTabs[next].focus();
      else if (isTimeline(before) && !view.focusSelected()) viewTabs[next].focus();
    }
  }

  for (const key of VIEWS) viewTabs[key].addEventListener('click', () => setView(key, { focusTab: true }));
  // ←/→/Pos1/Ende am Umschalter (role=tab): wechseln die Ansicht und nehmen den Fokus mit.
  viewsEl.addEventListener('keydown', ev => {
    const action = tabKeyAction(ev);
    if (action === null) return;
    ev.preventDefault();
    const at = VIEWS.indexOf(current);
    const n = VIEWS.length;
    const next = action === 'first' ? 0 : action === 'last' ? n - 1 : (at + (action === 'next' ? 1 : -1) + n) % n;
    setView(VIEWS[next], { focusTab: true });
  });

  // ---------- Auswahl und Fokus ----------
  function applySelection(id, options) {
    selectedId = id;
    if (id !== null) {
      storedId = id;
      writeStored(id);
      detail.open(id, options);
    } else {
      detail.close();
    }
    setData(detailRoot, 'empty', String(id === null));
    if (overlay === 'peek') {
      // Ohne Rückgabe des Fokus: Die Anzeige der Kacheln ist noch die alte. Der Fokus im verborgenen Kurzblick
      // fiele im Browser auf body; die Aufrufer (keepFocus, goToSelection) setzen ihn danach.
      const box = peekEl;
      closeOverlay(false);
      if (box.contains(doc.activeElement) && typeof doc.activeElement.blur === 'function') doc.activeElement.blur();
    }
  }

  function select(id) {
    if (typeof id !== 'string' || id === '' || !agentsById.has(id) || id === selectedId) return;
    applySelection(id);
    render();
  }

  const nothingFocused = node => !node || node === doc.body || node === doc.documentElement;

  /** Schlüssel des Haltepunkts, in dem `node` liegt (nur in der linken Spalte), sonst null. */
  function stopOf(node) {
    const stop = node && typeof node.closest === 'function' ? node.closest('[data-stop]') : null;
    return stop && left.contains(stop) ? stop.dataset.stop : null;
  }

  /** Fokus auf die Auswahl, nur so weit wie nötig gerollt. */
  function focusSelection() {
    const key = view.selectedStop();
    return key !== null && view.focusStop(key, { scroll: 'nearest' });
  }

  /** Zur Auswahl gehen: per Klick sofort mit Fokus, per Eingabetaste jetzt nur in Sicht, Fokus nach dem Loslassen. */
  function goToSelection(ev) {
    const key = view.selectedStop();
    if (key === null) return;
    if (ev && ev.type === 'keydown') {
      view.revealStop(key);
      pendingRelease = { key: ev.key, fn: () => focusSelection() };
    } else {
      pendingRelease = null;
      view.focusStop(key, { scroll: 'nearest' });
    }
  }

  /** „Zum Agenten“ und „gestartet von“ der Detailansicht. */
  function openAgent(id, ev) {
    if (!agentsById.has(id)) return;
    if (isTimeline(current)) setView(ui.view, { moveFocus: false });
    select(id);
    goToSelection(ev);
  }

  /** „Zum Agenten“ in der Ansicht „Nachrichten“ (5.5). */
  function openFromMessages(agentId, entryId, ev) {
    if (!agentsById.has(agentId)) return;
    setView(ui.view, { moveFocus: false });
    const options = { tab: 'messages', entryId };
    if (agentId !== selectedId) applySelection(agentId, options);
    else detail.open(agentId, options);
    render();
    goToSelection(ev);
  }

  function runOf(runKey) {
    const runs = Array.isArray(snapshot?.workflows) ? snapshot.workflows : [];
    return runs.find(run => run && typeof run === 'object' && run.key === runKey) ?? null;
  }

  /** Ziel vorbereiten (Rahmen auf); liefert die gewünschte Auswahl oder null. */
  function prepareTarget(target) {
    if (target.frame === BACKGROUND_FRAME) {
      // Rahmen „Hintergrund“: auf, die Auswahl bleibt (er hat keine Agenten und keine Detailansicht).
      ui.frameChoices.set(BACKGROUND_FRAME, true);
      return null;
    }
    if (target.runKey !== null) {
      const run = runOf(target.runKey);
      if (run) {
        const earlier = run.currentSession === false;
        if (earlier) ui.frameChoices.set('earlier', true);
        ui.frameChoices.set(`${earlier ? 'earlier/' : ''}run:${run.key}`, true);
        const id = mostUrgent([...agentsById.values()].filter(agent => agent.workflowKey === run.key));
        if (id !== null) return id;
      }
    }
    return target.agentId !== null && agentsById.has(target.agentId) ? target.agentId : null;
  }

  /**
   * Nach dem Zeichnen: zum Lauf rollen, die Auswahl in Sicht und (gleich bzw. nach dem Loslassen) mit Fokus. Rahmen
   * „Hintergrund“: an den Anfang der Spalte rollen, Fokus auf seinen Kopf; fehlt er (keine Sitzung mehr), die Auswahl.
   */
  function finishTarget(target, ev) {
    if (target.frame === BACKGROUND_FRAME) {
      if (view.scrollToFrame(BACKGROUND_FRAME) && view.focusStop(`f:${BACKGROUND_FRAME}`, { scroll: 'nearest' })) return;
      goToSelection(ev);
      return;
    }
    if (target.runKey !== null && runOf(target.runKey)) view.scrollToFrame(`run:${target.runKey}`);
    goToSelection(ev);
  }

  /** Hat das Ziel einen Inhalt (Lauf, Agent oder Rahmen „Hintergrund“)? */
  const hasGoal = target => target.runKey !== null || target.agentId !== null || target.frame === BACKGROUND_FRAME;

  /** „Im Agentenfenster zeigen“ und agent-window-target. */
  function runTarget(target, ev = null) {
    if (!hasGoal(target)) {
      if (!isTimeline(current)) focusSelection();
      return;
    }
    if (isTimeline(current)) setView(ui.view, { moveFocus: false });
    const id = prepareTarget(target);
    if (id !== null && id !== selectedId) applySelection(id);
    render();
    finishTarget(target, ev);
  }

  /**
   * Ziel ohne Fokus: nur in den Rahmenansichten zum Rahmen rollen (frameKey „run:‹k›“ bzw. „background“);
   * alles andere bleibt, auch die Wahl am Kopf (frameChoices).
   */
  function scrollQuietly(frameKey) {
    if (isTimeline(current)) return;
    view.scrollToFrame(frameKey);
    if (overlay === 'peek') refreshPeek(); // der offene Kurzblick bleibt an seiner Kachel
  }

  /**
   * agent-window-target mit focus: false nach dem ersten agents; ein Lauf, der noch fehlt, wartet auf agents.
   * Rahmen „Hintergrund“: nur rollen, wenn es ihn gibt (gemerkt wird er nicht; der Host schickt ihn ohne Fokus nie).
   */
  function quietTargetNow(target) {
    quietTarget = null;
    if (target.frame === BACKGROUND_FRAME) {
      scrollQuietly(BACKGROUND_FRAME);
      return;
    }
    if (target.runKey === null) return;
    if (runOf(target.runKey)) scrollQuietly(`run:${target.runKey}`);
    else quietTarget = { runKey: target.runKey, at: now() };
  }

  /** Nach jedem agents: ein gemerktes Ziel ohne Fokus ausführen, sobald sein Lauf da ist; nach 30 s verfällt es. */
  function runQuietTarget() {
    if (quietTarget === null) return;
    const waiting = quietTarget;
    if (!(now() - waiting.at <= QUIET_TARGET_MS)) {
      quietTarget = null;
      return;
    }
    if (!runOf(waiting.runKey)) return;
    quietTarget = null;
    scrollQuietly(`run:${waiting.runKey}`);
  }

  /** Reiterleiste der Detailansicht (gewählter Reiter), nur wenn sie zu sehen ist (nicht bei „Lade …“). */
  function focusDetailTabs() {
    const tab = typeof detailRoot.querySelector === 'function' ? detailRoot.querySelector('.detail__tab[aria-selected="true"]') : null;
    if (!tab) return;
    for (let n = tab; n && n !== detailRoot; n = n.parentNode) if (n.hidden) return;
    tab.focus();
  }

  doc.addEventListener('keyup', ev => {
    if (pendingRelease && ev.key === pendingRelease.key) {
      const { fn } = pendingRelease;
      pendingRelease = null;
      fn();
    }
    if (armed && (ev.key === 'o' || ev.key === 'O')) {
      // Jedes Loslassen von o/O verwirft die Vormerkung; geöffnet wird nur ohne Strg/Alt/Win.
      const { target } = armed;
      armed = null;
      if (isOpenFileRelease(ev)) openFile(target);
    }
  }, true);

  // Fensterwechsel bei gehaltener Taste: nichts mehr nachholen.
  if (win && typeof win.addEventListener === 'function') {
    win.addEventListener('blur', () => {
      pendingRelease = null;
      armed = null;
    });
  }

  // Die Auswahl folgt dem Fokus auf Kacheln bzw. Zeilen (auch per Tab), nicht auf Köpfen (5.8).
  left.addEventListener('focusin', ev => {
    if (rendering) return;
    const key = stopOf(ev.target);
    if (key !== null && key.startsWith('a:')) select(key.slice(2));
  });

  /** Verliert ein fokussiertes Element durch neue Daten den Fokus (er fiele auf body), geht er auf die Auswahl. */
  function keepFocus(fn) {
    const before = doc.activeElement;
    fn();
    if (!nothingFocused(before) && nothingFocused(doc.activeElement)) focusHome();
  }

  /** Fokus „nach Hause“: in „Nachrichten“ und „Verlauf“ der Umschalter, sonst die Auswahl, zuletzt der Umschalter. */
  function focusHome() {
    if (isTimeline(current) || !view.focusSelected()) viewTabs[current].focus();
  }

  /** beim Öffnen einmal auf die Auswahl, solange noch nichts den Fokus hat. */
  function focusAtOpen() {
    if (focusedAtOpen || selectedId === null) return;
    focusedAtOpen = true;
    if (nothingFocused(doc.activeElement)) view.focusSelected();
  }

  // ---------- Kurzblick und Hilfe ----------
  function detailFor(id) {
    const message = lastDetail;
    return message && message.id === id && message.detail && typeof message.detail === 'object' ? message.detail : null;
  }

  /** Neue Daten bei offenem Kurzblick: Text neu, Lage an der Kachel; fehlt sie, schließt er. */
  function refreshPeek() {
    fillPeek();
    if (overlay !== 'peek') return;
    const key = view.selectedStop();
    const anchor = key !== null ? view.stops().find(stop => stop.key === key)?.element ?? null : null;
    if (anchor) placePeek(anchor);
    else closeOverlay(true);
  }

  function fillPeek() {
    const agent = selectedId !== null ? agentsById.get(selectedId) : null;
    if (!agent) {
      closeOverlay(true);
      return;
    }
    const look = stateView(agent.state);
    setIcon(peekSymbol, look.icon);
    setClass(peekSymbol, `state-symbol ${look.className}`);
    setText(peekState, look.label);
    setClass(peekState, `aw-peek__state ${look.className}`);
    setText(peekName, agentTitle(agent.name, agent.description));
    const value = peekText(agent, detailFor(agent.id));
    setText(peekBody, value !== '' ? value : PEEK_EMPTY);
    setData(peekBody, 'empty', String(value === ''));
  }

  /** Unter der Kachel, sonst darüber; im Fenster gehalten (Maße aus dem Dokument, ohne Maße nur unter der Kachel). */
  function placePeek(anchor) {
    const r = anchor && typeof anchor.getBoundingClientRect === 'function' ? anchor.getBoundingClientRect() : null;
    if (!r) return;
    const box = peekEl.getBoundingClientRect();
    const vh = doc.documentElement ? doc.documentElement.clientHeight : 0;
    const vw = doc.documentElement ? doc.documentElement.clientWidth : 0;
    let top = r.bottom + PEEK_GAP;
    let x = r.left;
    if (vh > 0 && box.height > 0) {
      if (top + box.height > vh - PEEK_MARGIN) top = r.top - PEEK_GAP - box.height;
      top = Math.min(Math.max(PEEK_MARGIN, top), Math.max(PEEK_MARGIN, vh - PEEK_MARGIN - box.height));
    }
    if (vw > 0 && box.width > 0) x = Math.min(Math.max(PEEK_MARGIN, x), Math.max(PEEK_MARGIN, vw - PEEK_MARGIN - box.width));
    peekEl.style.setProperty('top', `${Math.round(top)}px`);
    peekEl.style.setProperty('left', `${Math.round(x)}px`);
  }

  function openPeek() {
    const agent = selectedId !== null ? agentsById.get(selectedId) : null;
    if (!agent) return false;
    const key = view.selectedStop();
    if (key !== null) view.revealStop(key);
    overlayReturn = doc.activeElement;
    overlay = 'peek';
    fillPeek();
    setHidden(peekEl, false);
    const anchor = key !== null ? view.stops().find(stop => stop.key === key)?.element ?? null : null;
    placePeek(anchor);
    peekEl.focus();
    guideRelayout();
    return true;
  }

  function openHelp() {
    if (overlay !== null) return false;
    overlayReturn = doc.activeElement;
    overlay = 'help';
    setHidden(helpEl, false);
    helpEl.focus();
    guideRelayout();
    return true;
  }

  /** Schließt die Einblendung; restore: Fokus zurück auf das Element von vorher (sonst die Auswahl bzw. den Reiter). */
  function closeOverlay(restore) {
    if (overlay === null) return;
    const box = overlay === 'peek' ? peekEl : helpEl;
    overlay = null;
    setHidden(box, true);
    const back = overlayReturn;
    overlayReturn = null;
    guideRelayout();
    if (!restore) return;
    let visible = !!back && !nothingFocused(back) && !!doc.documentElement && doc.documentElement.contains(back);
    for (let n = back; visible && n && n !== doc.documentElement; n = n.parentNode) if (n.hidden) visible = false;
    // Gehört das Ziel einem anderen Agenten als der Auswahl, führte sein focusin die Auswahl zurück.
    const owner = visible ? stopOf(back) : null;
    if (owner !== null && owner.startsWith('a:') && owner.slice(2) !== selectedId) visible = false;
    if (visible) {
      back.focus();
      if (doc.activeElement === back) return;
    }
    focusHome();
  }

  // Verlässt der Fokus die Einblendung im Fenster (Klick daneben, Tab), schließt sie ohne Rückgabe; ein Fensterwechsel
  // (kein Ziel, Dokument ohne Fokus) lässt sie offen.
  for (const box of [peekEl, helpEl]) {
    box.addEventListener('focusout', ev => {
      if (overlay === null || (overlay === 'peek' ? peekEl : helpEl) !== box) return;
      const to = ev.relatedTarget ?? null;
      if (to && box.contains(to)) return;
      if (to === null && typeof doc.hasFocus === 'function' && !doc.hasFocus()) return;
      closeOverlay(false);
    });
  }

  // ---------- O: Datei im Editor ----------
  function openFileTarget() {
    if (selectedId === null) return null;
    const own = detailFor(selectedId);
    const files = own && Array.isArray(own.files) ? own.files.filter(f => f && typeof f === 'object' && hasText(f.path)) : [];
    const active = doc.activeElement;
    const row = !nothingFocused(active) && detailRoot.contains(active) && typeof active.closest === 'function'
      ? active.closest('.file-row') : null;
    if (row && hasText(row.dataset.key)) {
      const entry = files.find(f => pathKey(f.path) === row.dataset.key);
      if (entry) return { path: entry.path, line: lineOf(entry) };
    }
    const changed = files.find(f => f.lastChanged != null);
    if (changed) return { path: changed.path, line: lineOf(changed) };
    const agent = agentsById.get(selectedId);
    if (agent && !(Number.isFinite(agent.changedFiles) && agent.changedFiles > 0)) return { notice: NO_FILE_TEXT };
    return null; // das Detail ist noch nicht da
  }

  function openFile(target) {
    if (!target) return;
    if (target.notice) bannerBar.notice(target.notice);
    else send('open-file', { path: target.path, line: target.line });
  }

  // ---------- Tasten (5.8) ----------
  function keyContext() {
    const active = doc.activeElement;
    const none = nothingFocused(active);
    const field = !none && isTextField(active);
    const inOverlay = !none && (peekEl.contains(active) || helpEl.contains(active));
    const inside = !none && (left.contains(active) || detailRoot.contains(active));
    return {
      view: current,
      inInput: field || (!none && !inside && !inOverlay),
      inDetail: !field && !none && detailRoot.contains(active),
      overlay,
    };
  }

  /** Fokus auf einen Haltepunkt, nur so weit wie nötig gerollt; eine Kachel bzw. Zeile wird gewählt. */
  function goTo(key) {
    if (!view.focusStop(key, { scroll: 'nearest' })) return;
    if (key.startsWith('a:')) select(key.slice(2));
  }

  function arrow(dir) {
    const list = view.stops();
    if (list.length === 0) return;
    const from = stopOf(doc.activeElement);
    const at = from === null ? -1 : list.findIndex(stop => stop.key === from);
    if (at < 0) {
      goTo(view.selectedStop() ?? list[0].key);
      return;
    }
    let next = null;
    if (ui.view === 'list') next = list[at + (dir === 'down' ? 1 : -1)]?.key ?? null;
    else {
      const rects = list.map(stop => ({ key: stop.key, rect: stop.element.getBoundingClientRect() }));
      next = nearest(rects[at], rects, dir);
    }
    if (next !== null) goTo(next);
  }

  function edge(last) {
    const list = view.stops();
    if (list.length > 0) goTo(list[last ? list.length - 1 : 0].key);
  }

  /** Bild↑/Bild↓: um die Höhe der Spalte, dann die erste ganz sichtbare Kachel (rollt nichts mehr: Bild↓ die letzte). */
  function page(dir) {
    const before = left.scrollTop;
    const height = Number.isFinite(left.clientHeight) ? left.clientHeight : 0;
    left.scrollTop = Math.max(0, before + dir * height);
    const moved = left.scrollTop !== before;
    const box = left.getBoundingClientRect();
    const viewport = { top: box.top, bottom: box.bottom };
    const tiles = view.stops().filter(stop => stop.kind === 'agent')
      .map(stop => ({ key: stop.key, rect: stop.element.getBoundingClientRect() }));
    let key = firstFullyVisible(tiles, viewport);
    if (!moved && dir > 0) key = lastFullyVisible(tiles, viewport) ?? key;
    if (key !== null) goTo(key);
  }

  /**
   * Enter: Kachel → Reiterleiste der Detailansicht (nach dem Loslassen); Kopf, „‹n› fertig“, „‹n› untätig“, Laufzeile →
   * betätigen.
   */
  function activate(ev) {
    const key = stopOf(doc.activeElement);
    if (key === null) return false;
    if (key.startsWith('a:')) {
      select(key.slice(2));
      pendingRelease = { key: ev.key, fn: focusDetailTabs };
      return true;
    }
    const stop = view.stops().find(s => s.key === key);
    if (!stop || typeof stop.element.click !== 'function') return false;
    stop.element.click();
    return true;
  }

  function peekKey() {
    if (overlay === 'peek') {
      closeOverlay(true);
      return true;
    }
    const active = doc.activeElement;
    if (!nothingFocused(active) && stopOf(active) === null) return false; // andere Knöpfe behalten die Leertaste
    return openPeek();
  }

  /** Setzt eine Aktion aus windowKey um; true = genommen (preventDefault). */
  function handleKey(action, ev, ctx) {
    switch (action) {
      case 'close':
        send('command', { name: 'close' });
        return true;
      case 'swallow':
        return true;
      case 'next-view':
      case 'prev-view': {
        // In „Nachrichten“ und „Verlauf“ legt die Seite den Fokus selbst auf den Umschalter (die Kachel ist verborgen);
        // Strg+Tab hinaus führt deshalb wieder auf die Auswahl, damit Pfeile, Leertaste und ? sofort wirken.
        const parked = isTimeline(current) && !nothingFocused(doc.activeElement) && viewsEl.contains(doc.activeElement);
        setView(nextView(current, action === 'next-view' ? 1 : -1));
        if (parked && !isTimeline(current)) view.focusSelected();
        return true;
      }
      case 'guide':
        guide.handleF6(doc.activeElement); // F6 und Umschalt+F6: in die Blase und zurück (G 7)
        return true;
      case 'help':
        return openHelp();
      case 'escape':
        if (overlay !== null) {
          closeOverlay(true);
          return true;
        }
        if (!ctx.inDetail) return false;
        focusHome(); // in „Nachrichten“ und „Verlauf“ ist die Kachel verborgen: dann der Umschalter
        return true;
      case 'peek':
        return peekKey();
      case 'open-file-arm':
        armed = { target: openFileTarget() };
        return true;
      case 'left':
      case 'right':
      case 'up':
      case 'down':
        arrow(action);
        return true;
      case 'home':
      case 'end':
        edge(action === 'end');
        return true;
      case 'page-up':
      case 'page-down':
        page(action === 'page-down' ? 1 : -1);
        return true;
      case 'enter':
        return activate(ev);
      default:
        return false;
    }
  }

  // Im Aufsteigen: was ein Element schon genommen hat (Filterfeld, onPress-Knöpfe, Reiter), bleibt dort.
  doc.addEventListener('keydown', ev => {
    if (ev.defaultPrevented) return;
    const ctx = keyContext();
    if (ctx.inInput) armed = null; // eine Taste im Eingabefeld verwirft die Vormerkung
    // Erste Anleitung (G 7): Esc schließt die Blase nur bei Fokus in der Blase; F6 geht über windowKey (guideOpen).
    const gk = guideKey(ev, { open: guide.isOpen(), inBubble: guide.contains(doc.activeElement) });
    if (gk === 'close' && guide.closeByEsc()) {
      ev.preventDefault();
      return;
    }
    const action = windowKey(ev, { ...ctx, guideOpen: guide.isOpen() });
    if (action !== null && handleKey(action, ev, ctx)) ev.preventDefault();
  });

  // ---------- Nachrichten des Hosts ----------
  // Arbeitsordner der Sitzung: der Host schickt ihn im Handschlag geprüft (UrlPolicy.CheckLocalPath), null = abgelehnt.
  bridge.on('session', message => {
    const cwd = message && message.info && typeof message.info === 'object' ? message.info.cwd : null;
    sessionRoot = typeof cwd === 'string' && cwd !== '' ? cwd : null;
    drawSub();
  });

  bridge.on('config', message => {
    setTheme(message.terminal ? message.terminal.theme : undefined);
    setTermScheme(message.terminal ? message.terminal.colorScheme : undefined);
    ui.collapseDoneMs = collapseDoneMs(message.agents);
    const sizes = message.agentWindow;
    tileMin = {
      width: positive(sizes?.tileMinWidth, DEFAULT_TILE_MIN.width),
      height: positive(sizes?.tileMinHeight, DEFAULT_TILE_MIN.height),
    };
    if (message.guide && typeof message.guide === 'object') { // schaltet live auch hier: OnConfigChanged → ApplyConfig → config
      guideConfigured = true;
      guide.setEnabled(message.guide.enabled === true);
    }
    keepFocus(() => {
      detail.applyConfig(message.agents); // agents.markdown; ein Wechsel zeichnet die Texte neu
      render();
    });
  });

  bridge.on('agents', message => {
    const target = seenAgents ? null : pendingTarget;
    seenAgents = true;
    pendingTarget = null;
    keepFocus(() => {
      snapshot = message.snapshot && typeof message.snapshot === 'object' ? message.snapshot : null;
      agentsById = byIdOf(snapshot?.agents);
      const seenAt = now();
      trackFinal(seenAt);
      trackIdle(seenAt);
      messagesTab.agents(snapshot);
      historyTab.agents(snapshot);
      let next = chooseSelection(selectedId, storedId, [...agentsById.values()]);
      if (target) next = prepareTarget(target) ?? next;
      if (next !== selectedId) applySelection(next);
      render();
      detail.refreshAgents();
      if (overlay === 'peek') refreshPeek();
    });
    if (target) {
      focusedAtOpen = true;
      if (hasGoal(target)) finishTarget(target, null);
      else focusSelection();
    } else {
      focusAtOpen();
    }
    runQuietTarget();
  });

  bridge.on('team', message => {
    const version = message?.version;
    if (typeof version !== 'number' || !Number.isFinite(version) || version <= teamVersion) return;
    teamVersion = version;
    teamMessage = message;
    keepFocus(() => {
      drawSessionTasks();
      render();
    });
  });

  bridge.on('agent-detail', message => {
    lastDetail = message;
    keepFocus(() => detail.update(message));
    guideRelayout();
    if (overlay === 'peek') refreshPeek();
  });

  bridge.on('messages', message => messagesTab.update(message));

  bridge.on('history', message => historyTab.update(message));

  bridge.on('git', message => drawGit(message.snapshot));

  bridge.on('guide-state', message => {
    guide.setState(message && typeof message === 'object' ? message : null);
    guideRelayout();
  });

  bridge.on('banner', message => bannerBar.show(message.level, message.text, message.scope));

  bridge.on('editor-choice', message => editorChoice.show(message));

  bridge.on('agent-window-target', message => {
    const target = {
      runKey: hasText(message.runKey) ? message.runKey : null,
      agentId: hasText(message.agentId) ? message.agentId : null,
      // nur genau „background“ zählt, jeder andere Rahmen gilt wie keiner.
      frame: message.frame === BACKGROUND_FRAME ? BACKGROUND_FRAME : null,
    };
    // Vor dem ersten agents wie bisher, auch bei focus: false (Notiz 13A, Punkt 2): Ein frisch geöffnetes Fenster
    // legt die Auswahl auf den Lauf und den Fokus darauf.
    if (!seenAgents) {
      pendingTarget = target;
      return;
    }
    if (message.focus === false) {
      quietTargetNow(target); // nur rollen
      return;
    }
    quietTarget = null; // ein neueres Ziel ersetzt das gemerkte ohne Fokus
    runTarget(target, null);
  });

  drawViewTabs();

  // ---------- Schnittstelle ----------
  function start() {
    if (ready) return;
    ready = true;
    startBridge();
    bridge.send('agents-ready', {});
  }

  return {
    start,
    /** Ziel des Hosts, das noch auf das erste agents wartet (sonst null). */
    get target() { return pendingTarget; },
    /** Zuletzt empfangene Nachricht agent-detail. */
    get lastDetail() { return lastDetail; },
  };
}
