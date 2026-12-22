// central-page.js – Seite der Zentrale: Kopfzeile, Band mit Liste, Detailseite, Hinweise, Menüs, Tasten
// Zweck: verdrahtet die Bausteine der Zentrale mit der Bridge: Liste (central-list.js), Detailseite (central-detail.js),
//        Startteile (central-start.js), Menüs (context-menu.js, settings-menu.js) und Hinweise (banner-bar.js). Schickt nur
//        Nachrichten, die die Tür der Zentrale annimmt (CentralMessages.Accepts); nichts erreicht Claude.
// Stand: 2026-12-22

import { dropAttr, el, onPress, setAttr, setHidden, setText } from './dom.js';
import { createBannerBar } from './banner-bar.js';
import { createContextMenu, createMenuHold } from './context-menu.js';
import { createSettingsMenu } from './settings-menu.js';
import { createUpdateDialog } from './update-dialog.js';
import { createUpdateIdleReporter } from './update-idle.js';
import { UPDATE_ICON, describeUpdateButton } from './update-view.js';
import { setIcon } from './icons.js';
import { createGuide } from './guide-bubble.js';
import { createGuideDialog } from './guide-dialog.js';
import { guideKey, isSeen as guideIsSeen } from './guide-plan.js';
import { hintById, GUIDE_AREA_NAMES } from './guide-hints.js';
import { createDetailMarkdown, createDetailMarkdownDom } from './detail-markdown.js';
import { filterCentralRows, folderKey, folderNames, frameLage, groupByProject, sideView, whenText } from './central-format.js';
import { createCentralList, createSelectRelay, sessionKey } from './central-list.js';
import { buildDetailView, createCentralDetail, latestSession, rowMenuItems, sessionActions, visibilityAction } from './central-detail.js';
import { knownRuns, projectVisibility } from './central-hidden.js';
import { RUNS_TEXTS, mergeTaskRuns } from './central-runs.js';
import {
  ANNOUNCE_MS, SIDE_START_WAIT_MS, FRAME_SCOPE, createFrameBounds, createSideAnswers, leaveSideTarget, rowTarget,
  sideMenuItems, sideWithMessage,
} from './central-side.js';
import { createCentralStart } from './central-start.js';
import { centralTexts } from './texts/central.js';
import { centralListTexts } from './texts/central-list.js';
import { centralDetailTexts } from './texts/central-detail.js';
import { centralArtifactsTexts } from './texts/central-artifacts.js';
import { createCentralFiles } from './central-files.js';
import { createCentralTasks } from './central-tasks.js';
import { createCentralArtifacts } from './central-artifacts.js';
import { createCentralStats } from './central-stats.js';
import { STATS_ICONS, STATS_TEXTS } from './central-stats-format.js';
import { bandRowOf } from './central-artifacts-format.js';
import { createCentralTalks } from './central-talks.js';
import { talkQuery, talksSearchLabels } from './central-talks-format.js';
import { filesTabState, filesTarget } from './central-files-format.js';
import { createCentralAreas, createRegionCycle, regionOrder } from './central-areas.js';
import { createFileMenu } from './file-menu.js';
import { createEditorChoice } from './editor-choice.js';
import { createMarkdownRenderer } from './markdown-render.js';
import { CENTRAL_LIST_MODES, CENTRAL_PERIODS, createCentralPrefs } from './central-prefs.js';
import { quotaView, readingView } from './central-quota.js';
import { centralKeyAction, waitingTarget } from './central-keys.js';

export { CENTRAL_PERIODS, CENTRAL_LIST_MODES, PREFS_PENDING_MS, normalizeCentralPrefs, createCentralPrefs } from './central-prefs.js';
export { quotaView, readingView } from './central-quota.js';
export { waitingTarget, centralKeyAction } from './central-keys.js';

/** Längste Anzeige „Startet …“ (Sperre des Hosts, CentralStartGate: 5 s). */
export const BUSY_MS = 5000;
/** Anzeige „Kopiert“ (6.6). */
export const COPIED_MS = 2000;


const ICON = Object.freeze({ refresh: '\uE72C', warn: '\uE7BA', down: '\uE70D', right: '\uE76C', check: '\uE73E', info: '\uE946',
  error: '\uEA39', close: '\uE711' });
const START_ACTS = new Set(['resume', 'attach', 'new', 'continue-last', 'run-continue']);
const SEND_ACTS = new Set(['front', 'reveal', 'release', 'reframe', 'side-front', 'unhide']); // „hide“ und „open-folder“ haben eigene Wege
const SIDE_ACTS = new Set(['side-add', 'side-remove', 'side-toggle']);
/** Knöpfe, die eine ruhende Sitzung im Rahmen starten: „Startet …“ gilt für jede ihrer Formen. */
const SIDE_START_IDS = ['side', 'side-add', 'side-toggle'];

// ---------- Seite ----------

/**
 * Seite der Zentrale (Vertrag und Regeln im Kopf).
 */
export function createCentralPage({
  bridge, byId, doc = globalThis.document, win = null, webview = null, startBridge = () => {}, setTheme = () => {},
  getTheme = () => 'system', markdownit = null, prism = null, now = () => Date.now(),
} = {}) {
  const send = (type, fields = {}) => bridge.send(type, fields);
  const log = text => send('log', { level: 'warn', text });

  const search = byId('central-search');
  const searchClear = byId('central-search-clear');
  const searchKbd = byId('central-search-kbd');
  const periodGroup = byId('central-period');
  const orderGroup = byId('central-order');
  const onlyActive = byId('central-only-active');
  const badge = byId('central-badge');
  const badgeText = byId('central-badge-text');
  const badgeCount = byId('central-badge-count');
  const refresh = byId('central-refresh');
  const artifactTabs = byId('central-artifact-tabs');
  const gear = byId('central-settings');
  const listRoot = byId('central-list');
  const band = byId('central-band'); // trägt data-list-empty
  const notes = byId('central-notes');
  const openFolder = byId('central-open-folder');
  const quotaToggle = byId('central-quota-toggle');
  const quotaSum = byId('central-quota-sum');
  const quotaBody = byId('central-quota-body');
  const detailRoot = byId('central-detail');
  const toasts = byId('central-toasts');
  const versionLine = byId('central-version');
  const bandLive = byId('central-band-live');
  const filesRoot = byId('central-files');
  const tasksTab = byId('central-tab-tasks');
  const tasksRoot = byId('central-tasks-area');
  const artifactsTab = byId('central-tab-artifacts');
  const artifactsRoot = byId('central-artifacts-area');
  const statsTab = byId('central-tab-stats');
  const statsRoot = byId('central-stats-scroll');

  const prefs = createCentralPrefs();
  let query = '';
  // taskRuns: Läufe aus central-task-runs (undefined bis zur ersten Liste: dann keine Gruppe „Aufgaben“), taskRunsError „unreadable“ oder null.
  let data = { loaded: false, sessions: [], folders: [], prerequisites: [], canStart: true, quota: null, reading: null, agents: 'pending', selected: null,
    frame: null, hidden: [], taskRuns: undefined, taskRunsError: null };
  // Gezeigter Bereich: ein Klick holt nur im Bereich „Sitzungen“ ein Cockpit nach vorn (F3 a).
  let area = 'sessions';
  let confirmedKey = 'all'; // Auswahl des zuletzt gesendeten central-select (Ordner des Hosts für den Bereich „Dateien“)
  const answers = createSideAnswers({ now }); // Handlung am Nebeneinander, deren Antwort noch aussteht (Ansage, Auswahl)
  let lastSideIds = []; // Spalten des letzten Stands mit Nebeneinander
  let announceTimer = null;
  let agentsSeen = false;
  let selection = 'all';
  let paused = doc && typeof doc.hasFocus === 'function' ? doc.hasFocus() !== true : false;
  let artifactsInApp = false;
  let artifactTabCount = 0; // gemerkte Reiter der Anzeige (central-artifact-tabs des Hosts)
  let tasksMcp = false;
  let statsMcp = false; // config.sidebar.statsMcp bzw. die letzte Wahl im Menü „⚙“
  let quotaOpen = true;
  let ready = false;
  const busy = new Map(); // '‹act›|‹key›' → { sig, timer, untilAnswer: Kennung der Handlung des Rahmens oder null }
  const copied = new Map(); // key → timer
  const messages = new Map(); // sessionId → { open, status, items, version }
  const logOpen = new Map(); // sessionId → Set(index)
  const showAll = new Set();
  let remembered = null; // zuletzt bekannter Stand der Auswahl: { key, row } bzw. { key, project }
  let projectsCache = null; // { data, merged, list }: groupByProject je Stand nur einmal
  let visibilityCache = null; // { data, merged, value }: ausgeblendete Projekte und solche mit offener Sitzung
  let mergedCache = null; // { data, tasks, value }: mergeTaskRuns je Stand und tasks-state nur einmal
  let areaCache = null; // { data, run, list }: Sitzungen der Bereiche mit der Sitzung des gewählten Laufs
  let agentsNote = { sig: null, node: null };
  let runsNote = { sig: null, node: null }; // Hinweis „Liste der Aufgabenläufe unlesbar“
  let readingNote = null; // { node, text, bar, fill }
  let statsNote = null; // { node, text } – Zeile „Statistik: … gezählt“
  let quotaSignature = null;

  // ---------- Hinweise (6.9): der Stapel ist eine Glasfläche, die Hinweise darin deckend ----------

  const fallbackFocus = () => {
    if (list.focus()) return;
    if (area === 'files' && filesRoot) filesRoot.focus({ preventScroll: true });
    else if (area === 'tasks' && tasksRoot) tasksRoot.focus({ preventScroll: true });
    else if (area === 'artifacts' && artifactsRoot) artifactsRoot.focus({ preventScroll: true });
    else if (area === 'stats' && statsRoot) statsRoot.focus({ preventScroll: true });
    else detail.focus();
  };
  // Live-Bereich: der Stapel #central-toasts ist dauerhaft role="status" (central.html); Zeilen wie im Cockpit.
  const bannerBar = createBannerBar(toasts, doc, {
    onClosed: () => fallbackFocus(),
    max: 3,
    fold: false, // die Zentrale zeigt bis zu drei Hinweise untereinander
    look: { rowClass: 'wb-toast', symbolClass: 'wb-icon', symbols: { info: ICON.info, warn: ICON.warn, error: ICON.error },
      labelHidden: true, closeText: ICON.close, closeClass: 'wb-iconbtn wb-iconbtn--compact wb-icon' },
  });

  // ---------- Markdown für „Letzte Nachrichten“ ----------

  const openLink = info => {
    if (info && info.kind === 'web' && typeof info.target === 'string' && /^https?:/i.test(info.target)) {
      send('open-link', { uri: info.target }); // auch ein Artefakt-Link: der Host entscheidet (Anzeige oder Browser)
      return;
    }
    bannerBar.notice(centralTexts.page.fileLinks);
  };
  const markdown = typeof markdownit === 'function'
    ? createDetailMarkdownDom(markdownit, { prism, onLink: info => openLink(info), log, webSchemes: ['http', 'https'] })
    : null;
  const memo = createDetailMarkdown({ markdown, scope: () => detailRoot });

  /**
   * Ein Artefakt im Bereich „Artefakte“ zeigen (Kurzform): Bereich wechseln, den Suchtext des Bereichs leeren, wählen, Fokus auf seine Zeile. Liegt es nicht im Umfang der Auswahl links, nimmt die Seite „Alle
   * Projekte“. → true, wenn der Fokus gesetzt ist.
   */
  function showArtifactInArea(key) {
    areas.set('artifacts');
    if (artifactsArea.select(key, { focus: true, clearSearch: true })) return true;
    if (selection !== 'all') {
      selectKey('all');
      if (artifactsArea.select(key, { focus: true, clearSearch: true })) return true;
    }
    return artifactsArea.focusRegion('tree') || artifactsArea.focusRegion('search');
  }

  // ---------- Suche in Gesprächen ----------

  let talkPick = null; // { key, hit, query | null }: gewählter Treffer (Fundstellen, Seite aus dem Treffer), bis links etwas anderes gewählt ist
  let fullText = false; // ein Ort des Archivs ist lesbar (central-archive): Liste und Detailseite sagen „Kein Titel und kein Ordner …“
  let talkHits = false; // die Gruppe zeigt Treffer: die leere Detailseite weist auf sie hin
  const minimizedNow = () => !!doc && doc.visibilityState === 'hidden';
  const talks = createCentralTalks(byId('central-talks'), {
    send, doc, win, now,
    names: () => folderNames(data.folders),
    onPick: (hit, text) => pickTalk(hit, text),
    onEscape: () => search.focus({ preventScroll: true }),
    onPeriodAll: () => choosePrefs({ period: 'all' }),
    onHits: has => {
      talkHits = has;
      if (data.loaded) drawDetail();
    },
  });
  // Der Zeitraum der Ansicht gilt von Anfang an auch für die Gruppe.
  talks.setPeriod(prefs.current().period);

  /** Treffer gewählt: Sitzung links wählen, Bereich „Sitzungen“, nie central-front; der Suchtext bleibt. */
  function pickTalk(hit, text) {
    const row = bandRowOf(data.sessions, hit.sessionId);
    const key = sessionKey(row ? row.sessionId : hit.sessionId);
    talkPick = { key, hit, query: text };
    areas.set('sessions');
    selectKey(key);
  }

  /** Neuer Suchtext an die Gruppe; ein anderer Suchtext nimmt die Fundstellen (die Seite aus dem Treffer bleibt). */
  function syncTalksQuery() {
    talks.setQuery(query);
    if (talkPick && talkPick.query !== null && talkQuery(query) !== talkPick.query) talkPick = { ...talkPick, query: null };
  }

  // ---------- Startteile, Menüs ----------

  const start = createCentralStart({ byId, send, doc, win, webview, now, fallbackFocus: () => fallbackFocus() });
  const menuLook = { className: 'wb-glass wb-menu', checkMark: ICON.check, symbolClass: 'wb-icon' };
  const rowMenu = createContextMenu({ id: 'central-menu', label: centralTexts.page.actions, doc, win, ...menuLook, onClosed: () => fallbackFocus() });
  const settingsRoot = createContextMenu({ id: 'central-settings-menu', label: centralTexts.head.settings, doc, win, ...menuLook,
    onClosed: () => fallbackFocus() });
  const hold = createMenuHold(() => list.refresh());

  // ---------- Erste Anleitung ----------
  // Blasen nur bei aktiver, nicht minimierter Zentrale ohne Cockpits im Rahmen; sonst wartet der Hinweis ungemerkt. Die Folge
  // fragt die Seite einmal je Seite nach dem ersten Stand (guideOpened); Ereignis-Hinweise (Reiter, Fortsetzen, Umfang) kommen bei
  // ihrem Auslöser und nur, wenn die Seite den Hinweis nicht schon als gesehen kennt (keine unnötigen guide-request).
  const GUIDE_AREA_HINTS = Object.freeze({ files: 'central.tab.files', artifacts: 'central.tab.artifacts', tasks: 'central.tab.tasks', stats: 'central.tab.stats' });
  const guideLive = byId('central-guide-live');
  const prereqZone = byId('central-prereq');
  const dropZone = byId('central-drop');
  let guideConfigured = false; // config mit dem Teil guide ist da
  let guideOpened = false; // die Folge beim Öffnen ist entschieden (angefragt oder wegen „aus“ übergangen)
  let guideHadProjects = null; // null bis zum ersten Stand
  let guideResumeKey = null; // Auswahl, für die central.resume zuletzt ausgelöst wurde
  const guideShown = () => !paused && !minimizedNow() && !(data.frame && Array.isArray(data.frame.columns) && data.frame.columns.length > 0);
  const guide = createGuide({
    doc, win: 'central', send,
    isCovered: () => settingsRoot.isOpen() || rowMenu.isOpen() || start.isDialogOpen() || tasksArea.modalOpen() || guideDialog.isOpen() || updateDialog.isOpen()
      || (!!prereqZone && prereqZone.hidden !== true && (prereqZone.childNodes ?? prereqZone.children ?? []).length > 0)
      || (!!dropZone && dropZone.hidden !== true),
    isActive: guideShown,
    hasProjects: () => data.loaded && anyShown(),
    fallbackFocus: () => fallbackFocus(),
    announce: text => {
      if (!guideLive) return;
      setText(guideLive, '');
      setText(guideLive, text);
    },
  });
  const guideDialog = createGuideDialog({
    doc, send, guide, win: 'central',
    visible: id => {
      if (id === 'central.scope') return data.loaded && anyShown();
      if (id === 'central.resume') return area === 'sessions' && selection.startsWith('s:') ? true : { reason: 'needsSession' };
      const tab = Object.keys(GUIDE_AREA_HINTS).find(k => GUIDE_AREA_HINTS[k] === id);
      if (tab) return area === tab ? true : { reason: 'needsTab', tab: GUIDE_AREA_NAMES[tab] };
      return true;
    },
  });
  /** Ereignis-Hinweis nur anfragen, wenn die Seite ihn nicht schon als gesehen kennt. */
  function guideTrigger(id) {
    const h = hintById(id);
    const { state } = guide.getState();
    if (h && state && state.error !== true && guideIsSeen(state, h)) return;
    guide.trigger(id);
  }
  /** Die Folge beim Öffnen: nach dem ersten Stand und der ersten config, bei aktivem Fenster (sonst beim ersten Aktivwerden). */
  function guideTryOpen() {
    if (guideOpened || !guideConfigured || !data.loaded || !guideShown()) return;
    guideOpened = true;
    guide.openWindow();
  }
  /** Nach jedem Aufbau von Liste, Reiter oder Detail: eine wartende Blase erscheint, sobald ihr Ziel sichtbar ist. */
  const guideRelayout = () => { guideTryOpen(); guide.relayout(); };

  // Update-Funktion: Knopf mit Symbol und Version neben ⚙ (nur bei „bereit“), Gruppe „Updates“ im Menü ⚙ und der
  // Dialog; der Host schickt update { … } und update-show-dialog (Klick auf die Meldung).
  const updateButton = byId('central-update');
  const updateDialog = createUpdateDialog(byId('update-dialog'), { send, onClosed: () => fallbackFocus() });
  let updateView = null;
  // Eingabe-Ruhe: die Zentrale hat keine Eingabezeile (promptEmpty null); nur die Zeit der Tasten, rein beobachtend.
  const updateIdle = createUpdateIdleReporter({
    send, now: () => Date.now(), readLock: () => null, hasPrompt: false,
    setTimer: (fn, ms) => setInterval(fn, ms), clearTimer: handle => clearInterval(handle),
  });
  if (doc && typeof doc.addEventListener === 'function') doc.addEventListener('keydown', () => updateIdle.noteInput(), { capture: true, passive: true });
  const drawUpdateButton = () => {
    const described = describeUpdateButton(updateView);
    if (!updateButton) return;
    const hadFocus = !!doc && doc.activeElement === updateButton;
    setIcon(updateButton.querySelector('.wb-icon'), UPDATE_ICON);
    setText(updateButton.querySelector('.wb-update__text'), described.text);
    if (described.title) {
      setAttr(updateButton, 'title', described.title);
      setAttr(updateButton, 'aria-label', described.title);
    } else {
      dropAttr(updateButton, 'title');
      dropAttr(updateButton, 'aria-label');
    }
    setHidden(updateButton, !described.shown);
    if (hadFocus && !described.shown) fallbackFocus();
  };
  if (updateButton) onPress(updateButton, () => updateDialog.open(updateView, updateButton));

  createSettingsMenu({
    button: gear, menu: settingsRoot, send, getTheme, setTheme: value => setTheme(value),
    getArtifactsInApp: () => artifactsInApp, setArtifactsInApp: on => { artifactsInApp = on; },
    getTasksMcp: () => tasksMcp, setTasksMcp: on => { tasksMcp = on; },
    getStatsMcp: () => statsMcp, setStatsMcp: on => { statsMcp = on; },
    onPrerequisites: () => start.openDialog(gear), onGuide: () => guideDialog.open(gear), doc,
    getUpdate: () => updateView, onUpdateShow: () => updateDialog.open(updateView, gear),
  });

  // ---------- Liste ----------

  // central-select merkt sich, welche Auswahl der Host hat.
  const relay = createSelectRelay((type, fields) => {
    send(type, fields);
    if (type !== 'central-select') return;
    confirmedKey = keyOfSelect(fields);
    syncFiles();
  });

  const sendFront = row => {
    if (!row) return;
    const fields = typeof row.sessionId === 'string' && row.sessionId.startsWith('pid:')
      ? { pid: Number.isInteger(row.pid) ? row.pid : Number(row.sessionId.slice(4)) }
      : { sessionId: row.sessionId };
    send('central-front', fields);
  };

  /** Laufende Sitzung nach vorn: eine Spalte holt alle Spalten, diese zuletzt (F1 a), sonst central-front. */
  const frontOrSide = row => {
    const lage = frameLage(row, data.frame);
    const target = rowTarget(row);
    if (lage && lage.kind === 'column' && target) send('central-side-front', target);
    else sendFront(row);
  };

  const list = createCentralList(listRoot, {
    onSelect: (key, info) => {
      setSelection(key);
      drawDetail();
      relay.offer(info.select, { immediate: info.source !== 'key' });
      // Ist der Bereich „Aufgaben“ vorn, wählt der Klick auf einen Lauf dort zusätzlich den Lauf; gelöschte Aufgabe: nichts.
      if (info.source === 'pointer' && area === 'tasks' && info.kind === 'run' && info.run && info.run.taskGone !== true) {
        tasksArea.select(info.run.taskId, info.run.runId);
        return;
      }
      if (info.source !== 'pointer' || area !== 'sessions') return;
      if (info.kind === 'side') send('central-side-front', {});
      else if (info.session && info.session.open === 'inCockpit') frontOrSide(info.session);
    },
    onActivate: (key, info) => {
      // „Nebeneinander“: in jedem Bereich alle Spalten nach vorn.
      if (info.kind === 'side') {
        send('central-side-front', {});
        return;
      }
      // F3 a (4.5, 8): außerhalb von „Sitzungen“ holt Eingabe nichts nach vorn, sondern legt den Fokus ins Suchfeld des Bereichs.
      if (area !== 'sessions') {
        relay.flush();
        if (area === 'tasks') tasksArea.focusSearch();
        else if (area === 'artifacts') artifactsArea.focusSearch();
        else if (area === 'stats') { if (!statsArea.focusRegion('jump')) statsArea.focusRegion('scroll'); } // Sprungleiste
        else files.focusSearch({ select: false });
        return;
      }
      if (info.session && info.session.open === 'inCockpit') frontOrSide(info.session);
      else {
        relay.flush();
        detail.focusPrimary();
      }
    },
    onSideToggle: (key, info, how) => {
      const target = info.session ? rowTarget(info.session) : null;
      if (!target) return;
      const raise = !!how && how.raise === true;
      send('central-side-toggle', { ...target, raise });
      expectSide('toggle', key, raise, { row: info.session, start: info.session.open !== 'inCockpit', viaKey: !raise });
    },
    onContext: (key, info, place) => {
      // Kopf der Gruppe „Aufgaben“ (Gestaltungsnachtrag „Gruppe Aufgaben“ 6): nur „Aufklappen“ bzw. „Zuklappen“.
      if (info.kind === 'tgroup') {
        const open = info.expanded === true;
        hold.show({ ...place, items: [{ id: 'toggle', label: open ? centralTexts.page.collapse : centralTexts.page.expand, hint: centralTexts.page.hintSpace, shortcut: 'Space' }],
          onChoose: id => { if (id === 'toggle') list.toggle(key, !open); } }, spec => rowMenu.open(spec));
        return;
      }
      const latest = info.project ? latestSession(info.project.sessions) : null;
      const ctx = { canStart: data.canStart, latest, frame: data.frame, sessions: data.sessions, folders: data.folders };
      const menu = info.kind === 'run' ? runMenuItems(info.run, ctx) : rowMenuItems(info, ctx);
      if (menu.items.length === 0) return;
      hold.show({ ...place, items: menu.items, onChoose: id => {
        const a = menu.actions.get(id);
        if (a) runAction(a, key);
      } }, spec => rowMenu.open(spec));
    },
    onHide: (key, info) => {
      if (info.project && info.project.cwd) hide(info.project.cwd);
    },
    onEmptyAction: id => emptyAction(id),
    held: () => hold.held(),
    doc,
    now,
  });

  /**
   * Kontextmenü eines Laufs: „Im Gespräch fortsetzen“ (central-resume; gesperrt, solange er läuft) bzw.
   * fortgesetzt „Cockpit nach vorn“ wie bei jeder Sitzung im Cockpit, „Zur Aufgabe“ (gesperrt, wenn es sie nicht mehr gibt), Trenner,
   * „Kennung kopieren“. → { items, actions } wie rowMenuItems.
   */
  function runMenuItems(view, ctx) {
    const items = [];
    const actions = new Map();
    const add = (a, hint = '', shortcut = '') => {
      actions.set(a.act, a);
      items.push({ id: a.act, label: a.label, disabled: a.reason !== null, title: a.reason ?? '', hint, shortcut });
    };
    if (!view) return { items, actions };
    if (view.live) add(sessionActions(view.live, ctx).primary, centralDetailTexts.actions.hintEnter, 'Enter');
    else {
      const reason = view.state === 'running' ? RUNS_TEXTS.lockedNotEnded : ctx.canStart === false ? NO_CLAUDE : null;
      add({ act: 'run-continue', label: RUNS_TEXTS.actionContinue, start: true, reason,
        message: { type: 'central-resume', fields: { sessionId: view.sessionId } } });
    }
    add({ act: 'run-task', label: RUNS_TEXTS.actionTask, reason: view.taskGone ? RUNS_TEXTS.lockedGone : null, message: null,
      task: { taskId: view.taskId, runId: view.runId } });
    items.push({ kind: 'separator' });
    add({ act: 'copy', label: RUNS_TEXTS.actionCopyId, reason: null, message: { type: 'central-copy-id', fields: { sessionId: view.sessionId } } });
    return { items, actions };
  }

  // ---------- Detailseite ----------

  const detail = createCentralDetail(detailRoot, {
    onAction: (a, node, ev) => {
      if (a.act === 'goto') {
        selectKey(a.key);
        return;
      }
      if (a.act === 'more') {
        // „Weitere Aktionen“ (6.7): „Projekt ausblenden“ (Tastenhinweis „Entf“ wie in der Liste) bzw. „Wieder einblenden“.
        const item = visibilityAction(projectOf(selection));
        if (!item) return;
        const key = item.act === 'hide' ? { hint: centralDetailTexts.actions.hintDelete, shortcut: 'Delete' } : {};
        rowMenu.open({ items: [{ id: item.act, label: item.label, disabled: item.reason !== null, title: item.reason ?? '', ...key }], anchor: node,
          opener: node, point: null, via: ev && ev.type === 'keydown' ? 'keyboard' : 'pointer', key: ev && ev.type === 'keydown' ? ev : null,
          restore: node, onChoose: id => {
            if (id === item.act) runAction(item, selection);
          } });
        return;
      }
      if (a.act === 'empty-action') {
        emptyAction(a.id);
        return;
      }
      if (a.act === 'archive-open') {
        // „Im Archiv öffnen“: Schlüssel der ersten Fundstelle und der Suchtext der Seite; der Host öffnet das Archivfenster der Zentrale
        send('archive-agent', { key: a.key, query: talkQuery(query) || null });
        return;
      }
      if (a.act === 'artifact-show') {
        showArtifactInArea(a.key); // Kurzform: wählt das Artefakt im Bereich, Fokus auf seine Zeile
        return;
      }
      if (a.act === 'artifacts-all') {
        areas.set('artifacts'); // bei gleicher Auswahl; den Fokus legt der Bereichswechsel auf den Reiter
        return;
      }
      if (a.act === 'stats-show') {
        areas.set('stats'); // Kennzahlen der Sitzungsseite: bei gleicher Auswahl; den Fokus legt der Bereichswechsel auf den Reiter
        return;
      }
      if (a.act === 'tasks-all') {
        // Kurzform: in den Bereich „Aufgaben“, die Auswahl bleibt (kein central-select); den
        // Fokus legt der Bereichswechsel wie überall auf den Reiter (central-areas.js).
        areas.set('tasks');
        return;
      }
      if (a.act === 'side' && a.popup) {
        if (!a.reason) openSideMenu(a, node, ev);
        return;
      }
      runAction(a, selection);
    },
    markdownFor: (index, text, container) => {
      const id = selection.startsWith('s:') ? selection.slice(2) : '';
      const entry = messages.get(id);
      const prepared = memo.prepare('central', `${id}#${entry ? entry.version : 0}#${index}`, text, []);
      if (!prepared || !prepared.node) return false;
      memo.attach(container, [prepared.node]);
      return true;
    },
    afterRender: () => memo.flush(),
    doc,
  });

  // ---------- Bereich „Dateien“ ----------

  const filesMenu = createContextMenu({ id: 'central-files-menu', label: centralTexts.page.actions, doc, win, ...menuLook,
    onClosed: () => { if (!files.focusTree()) fallbackFocus(); } });
  const fileMenu = createFileMenu({ menu: filesMenu, send, onDiff: path => files.showDiff(path), onCopied: text => bannerBar.notice(text) });
  const files = createCentralFiles(filesRoot, {
    send, doc, fileMenu, renderer: typeof markdownit === 'function' ? createMarkdownRenderer(markdownit) : null,
    // Über bridge.log: dieselbe Meldung höchstens 20-mal.
    log: (level, text) => (typeof bridge.log === 'function' ? bridge.log(level, text) : send('log', { level, text })),
    onEscape: () => { if (!list.focus()) fallbackFocus(); },
    onKey: ev => pageKey(ev),
    onHide: cwd => hide(cwd),
  });
  const editorChoice = createEditorChoice(byId('editor-choice'), { send, onClosed: () => { if (!files.focusTree()) fallbackFocus(); } });

  // ---------- Bereich „Aufgaben“ ----------

  /** Zahl und Punkt am Reiter „Aufgaben“ (4.1): beides nur fürs Auge (aria-hidden), der Name des Reiters sagt beides. */
  function drawTasksTab(badgeView) {
    if (!tasksTab) return;
    const count = Array.from(tasksTab.children ?? []).find(n => n.className === 'wb-count') ?? null;
    const dot = Array.from(tasksTab.children ?? []).find(n => n.className === 'wb-dot') ?? null;
    if (count) {
      setText(count, badgeView.count === null ? '' : String(badgeView.count));
      setHidden(count, badgeView.count === null);
    }
    if (dot) setHidden(dot, !badgeView.dot);
    setAttr(tasksTab, 'aria-label', badgeView.label);
  }

  const tasksArea = createCentralTasks(byId('central-panel-tasks'), {
    bridge, byId, doc, win, now, markdownit, prism,
    notices: { show: (level, text, scope) => bannerBar.show(level, text, scope), notice: text => bannerBar.notice(text) },
    // Links aus dem Ergebnis eines Laufs (tasks-page.js schickt open-link) gehen wie die aus den Nachrichten ohne Hinweis an den Host.
    send,
    chooseSelection: key => selectKey(key),
    onArea: name => areas.set(name),
    onBadge: badgeView => drawTasksTab(badgeView),
    onEscape: () => { if (!list.focus()) fallbackFocus(); },
    onState: () => {
      digestChanged();
      // Gruppe „Aufgaben“: Name, Zustand und „gesehen“ kommen aus tasks-state (central-runs.js) – nur mit Läufen neu zeichnen.
      if (data.loaded && Array.isArray(data.taskRuns) && data.taskRuns.length > 0) updateList();
    },
  });

  let digestStale = false;
  function digestChanged() {
    if (area === 'sessions') {
      digestStale = false;
      drawDetail();
    } else {
      digestStale = true;
    }
  }

  /** Bereich „Aufgaben“ nachführen: gezeigt, Fenster aktiv bzw. minimiert, Auswahl links (ohne Änderung billig). */
  function syncTasks() {
    tasksArea.update({ shown: area === 'tasks', active: !paused, minimized: !!doc && doc.visibilityState === 'hidden', selection,
      sessions: areaSessions(), projects: data.loaded ? projects() : [], frame: data.frame, remembered });
  }

  // ---------- Bereich „Artefakte“ ----------

  /** Zahl am Reiter „Artefakte“ (4.1): nur fürs Auge (aria-hidden), der Name des Reiters sagt sie; kein Punkt. */
  function drawArtifactsTab(badgeView) {
    if (!artifactsTab) return;
    const count = Array.from(artifactsTab.children ?? []).find(n => n.className === 'wb-count') ?? null;
    if (count) {
      setText(count, badgeView.count === null ? '' : String(badgeView.count));
      setHidden(count, badgeView.count === null);
    }
    setAttr(artifactsTab, 'aria-label', badgeView.label);
  }

  const artifactsArea = createCentralArtifacts(byId('central-panel-artifacts'), {
    bridge, byId, doc, win, now,
    notices: { show: (level, text, scope) => bannerBar.show(level, text, scope), notice: text => bannerBar.notice(text) },
    send,
    chooseSelection: key => selectKey(key),
    onArea: name => areas.set(name),
    onEscape: () => { if (!list.focus()) fallbackFocus(); },
    onBadge: badgeView => drawArtifactsTab(badgeView),
    onPrefs: change => choosePrefs(change),
    onToSession: id => showSessionFromArea(id),
  });

  /**
   * „Zur Sitzung“ aus dem Bereich „Artefakte“: wählt links die Sitzung (central-select) und wechselt
   * in den Bereich „Sitzungen“ – nie central-front (die Seite der Sitzung bietet „Cockpit nach vorn“). Verbirgt nur der Suchtext der
   * Kopfzeile ihre Zeile, wird er geleert; Zeitraum und „Nur aktive“ bleiben, die Detailseite zeigt die Sitzung dann ohne markierte
   * Zeile. Fokus auf ihre Zeile, sonst auf die Detailseite (nie ins Nichts). false, wenn central-state die Sitzung nicht kennt.
   */
  function showSessionFromArea(id) {
    const row = typeof id === 'string' ? data.sessions.find(s => s && s.sessionId === id) ?? null : null;
    if (!row) return false;
    const f = filter();
    if (typeof f.query === 'string' && f.query.trim() !== '' && filterCentralRows([row], f, now()).length === 0
      && filterCentralRows([row], { ...f, query: '' }, now()).length > 0) clearSearch(false);
    const key = sessionKey(row.sessionId);
    areas.set('sessions');
    selectKey(key);
    if (!list.select(key, { focus: true, reveal: true })) detail.focus();
    return true;
  }

  /** Bereich „Artefakte“ nachführen (ohne Änderung billig): gezeigt, Fenster, Auswahl links, Zeitraum, Sortierung, Lesestand. */
  function syncArtifacts() {
    const p = prefs.current();
    artifactsArea.update({ shown: area === 'artifacts', active: !paused, minimized: !!doc && doc.visibilityState === 'hidden', selection,
      sessions: areaSessions(), projects: data.loaded ? projects() : [], frame: data.frame, remembered, period: p.period, inApp: artifactsInApp,
      sort: p.artifactsSort, reading: data.reading });
  }

  // ---------- Bereich „Statistik“ ----------

  const statsArea = createCentralStats(byId('central-panel-stats'), {
    bridge, byId, doc, win, now, send,
    chooseSelection: key => selectKey(key), // Drill-down: wählt nur, nie central-front
    onEscape: () => { if (!list.focus()) fallbackFocus(); },
    onPrefs: change => choosePrefs(change),
  });

  /** Bereich „Statistik“ nachführen (ohne Änderung billig): gezeigt, Fenster, Auswahl links, Zeitraum. */
  function syncStats() {
    statsArea.update({ shown: area === 'stats', active: !paused, minimized: !!doc && doc.visibilityState === 'hidden', selection,
      sessions: areaSessions(), projects: data.loaded ? projects() : [], frame: data.frame, remembered, period: prefs.current().period });
  }

  /** Auswahl (Schlüssel der Liste) aus einem gesendeten central-select. */
  function keyOfSelect(fields) {
    if (fields && fields.scope === 'project' && typeof fields.key === 'string' && folderKey(fields.key) !== null) return `p:${folderKey(fields.key)}`;
    if (fields && fields.scope === 'session' && typeof fields.key === 'string') return `s:${fields.key}`;
    if (fields && fields.scope === 'side') return 'side';
    return 'all';
  }

  /** Bereich „Dateien“ nachführen: gezeigt?, Ordner der Auswahl, Ordner des Hosts; dazu die Reiter. */
  function syncFiles() {
    const ctx = { sessions: areaSessions(), projects: data.loaded ? projects() : [], remembered };
    const target = filesTarget(selection, ctx);
    const host = filesTarget(confirmedKey, ctx);
    files.update({ shown: area === 'files', target, hostFolder: host.kind === 'folder' ? host.folderKey : null, hostKey: confirmedKey });
    areas.draw(filesTabState(area, target));
  }

  // Bereiche: Reiter, Wechsel, Pfeile in der Reiterleiste; „Dateien“ gesperrt ohne Ordner.
  const areaEnabled = name => name !== 'files' || !filesTabState(area, filesTarget(selection,
    { sessions: areaSessions(), projects: data.loaded ? projects() : [], remembered })).disabled;
  const areas = createCentralAreas({
    tabs: { sessions: byId('central-tab-sessions'), files: byId('central-tab-files'), artifacts: artifactsTab, tasks: tasksTab, stats: statsTab },
    panes: { sessions: byId('central-panel-sessions'), files: byId('central-panel-files'), artifacts: byId('central-panel-artifacts'),
      tasks: byId('central-panel-tasks'), stats: byId('central-panel-stats') },
    root: byId('central-areas'), send, doc, isEnabled: areaEnabled,
    onChange: next => {
      area = next;
      if (next === 'sessions' && digestStale) {
        digestStale = false;
        drawDetail(); // zeichnet auch syncFiles, syncTasks, syncArtifacts und syncStats
      } else {
        syncFiles();
        syncTasks();
        syncArtifacts();
        syncStats();
      }
      drawNotes(); // die Lesezeile steht im Bereich „Artefakte“ in dessen Kopf, sonst unter der Liste des Bands
      reportBounds();
      if (GUIDE_AREA_HINTS[next]) guideTrigger(GUIDE_AREA_HINTS[next]); // erstes Öffnen eines Reiters (G 6)
      guideRelayout();
    },
  });

  /**
   * Läufe automatischer Aufgaben und die Sitzungen ohne ihre Kennungen; je Stand und tasks-state nur
   * einmal. Ohne central-task-runs (noch nicht gelesen) null: dann gilt data.sessions wie bisher.
   */
  function mergedRuns() {
    if (!Array.isArray(data.taskRuns)) return null;
    const state = tasksArea.state();
    const tasks = state && Array.isArray(state.tasks) ? state.tasks : null;
    if (!mergedCache || mergedCache.data !== data || mergedCache.tasks !== tasks) {
      mergedCache = { data, tasks, value: mergeTaskRuns({ sessions: data.sessions, runs: data.taskRuns, tasks }) };
    }
    return mergedCache.value;
  }

  /**
   * Sitzungen für die Bereiche (Dateien, Aufgaben, Artefakte, Statistik): ist ein Lauf gewählt, dessen Sitzung die Liste nicht führt,
   * steht er mit seinem Ordner dabei – sonst fände kein Bereich seinen Umfang.
   */
  function areaSessions() {
    const m = mergedRuns();
    if (!m || !selection.startsWith('s:')) return data.sessions;
    const run = m.runs.find(r => `s:${r.sessionId}` === selection);
    if (!run || data.sessions.some(s => `s:${s.sessionId}` === selection)) return data.sessions;
    if (areaCache && areaCache.data === data && areaCache.run === run) return areaCache.list;
    const list = [...data.sessions, { sessionId: run.sessionId, source: 'past', open: 'notOpen', cwd: run.folder, title: run.name, state: 'ended',
      lastActivity: run.ended ?? run.started, pid: null, context: null, model: null, effort: null, backgroundId: null, endHint: null, attached: false,
      endedCockpit: false }];
    areaCache = { data, run, list };
    return list;
  }

  /** Ausgeblendete Projekte und Projekte mit offener Sitzung (central-hidden.js), je Stand nur einmal; dieselbe Regel wie in der Liste. */
  function visibility() {
    const m = mergedRuns();
    if (!visibilityCache || visibilityCache.data !== data || visibilityCache.merged !== m) {
      visibilityCache = { data, merged: m, value: projectVisibility({ hidden: data.hidden, sessions: m ? m.sessions : data.sessions,
        folders: data.folders, runs: m ? knownRuns(m.runs, data.taskRunsError) : null }) };
    }
    return visibilityCache.value;
  }

  /** Gibt es ein Projekt, das nicht ausgeblendet ist? (Hinweis „Alle Projekte“ der Anleitung) */
  const anyShown = () => projects().some(p => !p.hidden);

  /** Projekte des jetzigen Stands, auch ausgeblendete (hidden), je Stand nur einmal gruppiert (mit den Läufen: ein Projekt auch nur mit Läufen). */
  function projects() {
    const m = mergedRuns();
    if (!projectsCache || projectsCache.data !== data || projectsCache.merged !== m) {
      projectsCache = { data, merged: m, list: groupByProject(m ? m.sessions : data.sessions, data.folders, now(),
        { selected: data.selected, runs: m ? m.runs : null, ...visibility() }) };
    }
    return projectsCache.list;
  }

  function projectOf(key) {
    if (typeof key !== 'string' || !key.startsWith('p:')) return null;
    return projects().find(p => p.key === key) ?? null;
  }

  /**
   * „Startet …“ endet, wenn sich die Zeile ändert; bei einem Projekt, wenn eine Sitzung kommt oder geht oder sich ihr „offen“
   * ändert.
   * Kontext, Zeiten und Zustände anderer Sitzungen beenden es nicht.
   */
  function rowSignature(key) {
    if (key.startsWith('s:')) return JSON.stringify(data.sessions.find(s => s && `s:${s.sessionId}` === key) ?? null);
    if (key.startsWith('r:')) {
      // Lauf (Gruppe „Aufgaben“): „Startet …“ endet, wenn sich die Sitzung seiner Kennung ändert (fortgesetzt: die Zeile des Cockpits).
      const id = key.slice(2).toLowerCase();
      return JSON.stringify(data.sessions.find(s => s && typeof s.sessionId === 'string' && s.sessionId.toLowerCase() === id) ?? null);
    }
    const project = projectOf(key);
    return JSON.stringify(project ? project.sessions.map(s => `${s.sessionId}|${s.open}`).sort() : null);
  }

  /**
   * Der Host hat einen Start beantwortet (Hinweis: abgelehnt oder gescheitert): „Startet …“ endet überall, auch an den
   * Knöpfen des Rahmens – ein gescheiterter Start ohne scope („Claude fehlt“, Startsperre) ließe es sonst stehen.
   */
  function endStarts() {
    let changed = false;
    for (const [name, entry] of [...busy]) {
      clearTimeout(entry.timer);
      busy.delete(name);
      changed = true;
    }
    if (changed) drawDetail();
  }

  // ---------- Rahmen: Ansagen, Auswahl, „Nebeneinander mit“ ----------

  const keyOfTarget = fields => (fields && typeof fields.sessionId === 'string' ? `s:${fields.sessionId}`
    : fields && Number.isInteger(fields.pid) ? `s:pid:${fields.pid}` : null);

  /** Merkt eine Handlung am Nebeneinander (kind toggle | remove | end | with); select: danach „Nebeneinander“ wählen. → Kennung */
  function expectSide(kind, key, select, { row = null, start = false, viaKey = false } = {}) {
    return answers.expect({ kind, key, row: row ?? data.sessions.find(s => s && `s:${s.sessionId}` === key) ?? null, frame: data.frame,
      sessions: data.sessions, select, start, viaKey });
  }

  function announce(text) {
    if (!bandLive) return;
    if (announceTimer !== null) clearTimeout(announceTimer);
    setText(bandLive, '');
    announceTimer = setTimeout(() => {
      announceTimer = null;
      setText(bandLive, text);
    }, ANNOUNCE_MS);
  }

  function selectSide() {
    if (selection === 'side') return;
    setSelection('side');
    list.select('side', { focus: !!doc && list.contains(doc.activeElement) });
    relay.offer({ scope: 'side' }, { immediate: true }); // der Host nimmt die Spalten aus CentralFrameBook
  }

  /** „Startet …“ eines Knopfs des Rahmens endet mit der Antwort der eigenen Handlung oder ihrer Frist. */
  function endAnsweredStarts() {
    let changed = false;
    for (const [name, entry] of [...busy]) {
      if (entry.untilAnswer === null || answers.isPending(entry.untilAnswer)) continue;
      clearTimeout(entry.timer);
      busy.delete(name);
      changed = true;
    }
    return changed;
  }

  /** Startet die Sitzung gerade im Rahmen (irgendein Knopf des Rahmens)? */
  const sideStarting = key => SIDE_START_IDS.some(id => busy.has(`${id}|${key}`));
  /** Ein neuer Stand: Antwort auf die gemerkte Handlung? Dann Ansage (4.2) und, nach Strg+Klick, Auswahl „Nebeneinander“. */
  function answerSide() {
    const results = answers.answer(data.sessions, data.frame);
    endAnsweredStarts();
    if (results.length === 0) return;
    announce(results[results.length - 1].text);
    if (results.some(r => r.select)) selectSide();
  }

  /** Das gewählte Nebeneinander ist weg (4.4); den Fokus nur mitnehmen, wenn er auf der Zeile „Nebeneinander“ lag. */
  function leaveSide() {
    if (selection !== 'side' || sideView(data.sessions, data.frame)) return;
    const onSideRow = !!doc && !!doc.activeElement && doc.activeElement.dataset && doc.activeElement.dataset.key === 'side'
      && list.contains(doc.activeElement);
    const target = leaveSideTarget(data.sessions, data.frame, lastSideIds);
    const key = target ? sessionKey(target.sessionId) : 'all';
    setSelection(key);
    list.select(key, { reveal: true, focus: onSideRow });
    relay.offer(key === 'all' ? { scope: 'all' } : { scope: 'session', key: target.sessionId }, { immediate: true });
  }

  /** Menü „Nebeneinander mit“ (4.3) am Knopf „Nebeneinander“ ▾. */
  function openSideMenu(a, node, ev) {
    const row = data.sessions.find(s => s && `s:${s.sessionId}` === selection) ?? null;
    const candidates = Array.isArray(a.candidates) ? a.candidates : [];
    if (!row || candidates.length === 0) return;
    const key = selection;
    const viaKey = !!ev && ev.type === 'keydown';
    rowMenu.open({ label: centralListTexts.side.with, items: sideMenuItems(candidates), anchor: node, opener: node, point: null,
      via: viaKey ? 'keyboard' : 'pointer', key: viaKey ? ev : null, restore: node, onChoose: id => {
        const chosen = candidates.find(c => c.key === id);
        if (chosen) sideWith(key, row, chosen);
      } });
  }

  /** „Nebeneinander mit“: genau eine Nachricht central-side-with; ruhend „Startet …“ bis zur Antwort. */
  function sideWith(key, row, chosen) {
    const message = sideWithMessage(row, chosen);
    if (!message || sideStarting(key)) return;
    send(message.type, message.fields);
    const resting = row.open !== 'inCockpit';
    const id = expectSide('with', key, true, { row, start: resting });
    if (resting) setBusy('side', key, { ms: SIDE_START_WAIT_MS, untilAnswer: id });
    drawDetail();
  }
  /** Neue Auswahl: gelesene Nachrichten anderer Sitzungen fallen weg. */
  function setSelection(key) {
    // Ein Lauf ist seine Sitzung: die Seite führt ihn unter s:‹Kennung› (Bereiche, central-select und „Startet …“ teilen den Schlüssel).
    if (typeof key === 'string' && key.startsWith('r:') && key.length > 2) key = `s:${key.slice(2)}`;
    selection = key;
    // Andere Auswahl links: der gewählte Treffer, seine Fundstellen und die Seite aus dem Treffer gehen.
    if (talkPick && talkPick.key !== key) {
      talkPick = null;
      talks.unpick();
    }
    const id = key.startsWith('s:') ? key.slice(2) : null;
    for (const other of [...messages.keys()]) if (other !== id) messages.delete(other);
    for (const other of [...logOpen.keys()]) if (other !== id) logOpen.delete(other);
  }

  /** Ordnerschlüssel des gewählten Projekts bzw. des Projekts der gewählten Sitzung oder des gewählten Laufs, sonst null. */
  function selectedFolderKey() {
    if (selection.startsWith('p:')) return selection.slice(2);
    if (!selection.startsWith('s:')) return null;
    const m = mergedRuns();
    const run = m ? m.runs.find(r => `s:${r.sessionId}` === selection) : null;
    const row = data.sessions.find(s => `s:${s.sessionId}` === selection) ?? (remembered && remembered.key === selection ? remembered.row : null);
    return folderKey(run ? run.folder : row ? row.cwd : null);
  }

  /**
   * „Projekt ausblenden“; war das Projekt, eine seiner Sitzungen oder ein Lauf darin gewählt, gilt danach „Alle Projekte“. Den
   * Tab-Halt lässt die Seite stehen: mit dem nächsten Stand rückt ihn die Liste auf die Nachbarzeile.
   */
  function hide(cwd) {
    send('central-hide', { cwd });
    if (selectedFolderKey() !== folderKey(cwd)) return;
    setSelection('all');
    remembered = null;
    list.select('all', { keepFocus: true });
    relay.offer({ scope: 'all' }, { immediate: true });
    drawDetail();
  }

  function emptyAction(id) {
    if (id === 'clear-search') clearSearch(true);
    else if (id === 'only-active-off') choosePrefs({ onlyActive: false });
    else if (id === 'period-all') choosePrefs({ period: 'all' });
  }

  /**
   * „Startet …“ (6.6): endet mit dem nächsten geänderten Stand der Zeile, mit untilAnswer (Kennung der Handlung) erst mit deren
   * Antwort; immer mit einem Hinweis des Hosts (endStarts) und nach ms.
   */
  function setBusy(id, key, { ms = BUSY_MS, untilAnswer = null } = {}) {
    const name = `${id}|${key}`;
    const timer = setTimeout(() => {
      busy.delete(name);
      drawDetail();
    }, ms);
    busy.set(name, { sig: rowSignature(key), timer, untilAnswer });
  }

  function runAction(a, key) {
    if (!a || a.reason) return;
    if (typeof key === 'string' && key.startsWith('r:')) key = `s:${key.slice(2)}`; // Kontextmenü eines Laufs: dieselbe Zeile wie die Seite
    if (a.act === 'hide') {
      if (a.message && a.message.fields && a.message.fields.cwd) hide(a.message.fields.cwd);
      return;
    }
    if (a.act === 'open-folder') {
      if (start.claimStart()) send('central-open-folder', {});
      return;
    }
    if (a.act === 'messages') {
      toggleMessages();
      return;
    }
    if (a.act === 'messages-retry') {
      askMessages();
      return;
    }
    if (a.act === 'log-more') {
      const id = selection.slice(2);
      if (!logOpen.has(id)) logOpen.set(id, new Set());
      const set = logOpen.get(id);
      const entryKey = typeof a.key === 'string' ? a.key : a.index; // Schlüssel = Inhalt des Eintrags
      if (set.has(entryKey)) set.delete(entryKey);
      else set.add(entryKey);
      drawDetail();
      return;
    }
    if (a.act === 'show-all') {
      if (showAll.has(a.table)) showAll.delete(a.table);
      else showAll.add(a.table);
      drawDetail();
      return;
    }
    if (a.act === 'run-task') {
      // „Zur Aufgabe“: Bereich „Aufgaben“ zeigen und dort den Lauf wählen (wie task-select).
      if (a.task && typeof a.task.taskId === 'string' && typeof a.task.runId === 'string') tasksArea.select(a.task.taskId, a.task.runId);
      return;
    }
    if (!a.message) return;
    if (SIDE_ACTS.has(a.act)) {
      const target = keyOfTarget(a.message.fields) ?? key;
      if (a.start && sideStarting(key)) return;
      send(a.message.type, a.message.fields);
      const id = expectSide(a.act === 'side-remove' ? 'remove' : 'toggle', target, false, { start: a.start });
      if (a.start) {
        setBusy(a.act, key, { ms: SIDE_START_WAIT_MS, untilAnswer: id });
        drawDetail();
      }
      return;
    }
    if (a.act === 'side-end') {
      send(a.message.type, a.message.fields);
      expectSide('end', 'side', false);
      return;
    }
    if (START_ACTS.has(a.act)) {
      const name = `${a.act}|${key}`;
      if (busy.has(name)) return;
      send(a.message.type, a.message.fields);
      setBusy(a.act, key);
      drawDetail();
      return;
    }
    if (a.act === 'copy') {
      send(a.message.type, a.message.fields);
      if (copied.has(key)) clearTimeout(copied.get(key));
      copied.set(key, setTimeout(() => {
        copied.delete(key);
        drawDetail();
      }, COPIED_MS));
      drawDetail();
      return;
    }
    if (SEND_ACTS.has(a.act)) send(a.message.type, a.message.fields);
  }

  function toggleMessages() {
    const id = selection.startsWith('s:') ? selection.slice(2) : '';
    if (id === '') return;
    const entry = messages.get(id);
    if (entry && entry.open) {
      messages.set(id, { open: false, status: entry.status, items: [], version: entry.version }); // Speicher frei
      logOpen.delete(id);
      drawDetail();
      return;
    }
    askMessages();
  }

  function askMessages() {
    const id = selection.startsWith('s:') ? selection.slice(2) : '';
    if (id === '') return;
    const old = messages.get(id);
    messages.set(id, { open: true, status: 'loading', items: [], version: old ? old.version + 1 : 1 });
    send('central-messages', { sessionId: id });
    drawDetail();
  }

  function filter() {
    const p = prefs.current();
    return { query, period: p.period, onlyActive: p.onlyActive, fullText, talkHits };
  }

  /** Liste neu und das Kennzeichen am Band, wenn sie nur ihren leeren Zustand zeigt. */
  function updateList() {
    list.update(listInput());
    if (list.empty()) setAttr(band, 'data-list-empty', 'true');
    else dropAttr(band, 'data-list-empty');
  }

  /** Merkt den letzten Stand der Auswahl, solange sie in den Daten steht. */
  function rememberSelection() {
    if (selection.startsWith('s:')) {
      const row = data.sessions.find(s => `s:${s.sessionId}` === selection);
      if (row) remembered = { key: selection, row };
    } else if (selection.startsWith('p:')) {
      const project = projectOf(selection);
      if (project) remembered = { key: selection, project };
    }
    if (remembered && remembered.key !== selection) remembered = null;
  }

  /** „Startet …“ der Detailseite: ein Start im Rahmen gilt für jede Form seines Knopfs. */
  function busyFor(key) {
    const names = new Set([...busy.keys()].filter(k => k.endsWith(`|${key}`)));
    if (sideStarting(key)) for (const id of SIDE_START_IDS) names.add(`${id}|${key}`);
    return names;
  }

  /**
   * „Gesehen“ für die Seite eines Laufs: zeigt die Seite einen ungesehenen Lauf mit Problem und ist die
   * Zentrale aktiv, geht task-seen { taskId, runId } an den Host (wie im Bereich „Aufgaben“; der Bereich sendet dort selbst). Je Lauf
   * höchstens einmal, solange er ungesehen bleibt; wird er gesehen, ist der Lauf wieder frei.
   */
  const runSeenSent = new Set();
  let shownRun = null; // die Ansicht der gezeigten Seite eines Laufs (sonst null)
  function markRunSeen(view) {
    if (paused || area !== 'sessions' || !view || view.kind !== 'run') return;
    const merged = mergedRuns();
    const wanted = String(view.id ?? '').toLowerCase();
    const run = merged && wanted !== '' ? merged.runs.find(r => String(r.sessionId).toLowerCase() === wanted) ?? null : null;
    if (!run || typeof run.taskId !== 'string' || run.taskId === '' || typeof run.runId !== 'string' || run.runId === '') return;
    const key = `${run.taskId}|${run.runId}`;
    if (run.unseenProblem !== true) {
      runSeenSent.delete(key);
      return;
    }
    if (runSeenSent.has(key)) return;
    runSeenSent.add(key);
    send('task-seen', { taskId: run.taskId, runId: run.runId });
  }

  function drawDetail() {
    if (data.loaded) rememberSelection();
    // Ein gewähltes Projekt nimmt die Gruppen aus dem Cache.
    const merged = mergedRuns();
    const view = buildDetailView(selection, { ...data, sessions: merged ? merged.sessions : data.sessions, runs: merged ? merged.runs : [],
      hiddenKeys: visibility().hiddenKeys, filter: filter(), now: now(), showAll, remembered, projects: data.loaded && selection.startsWith('p:') ? projects() : null, tasks: tasksArea.state(), artifacts: artifactsArea.state(),
      stats: statsArea.state(), talk: talkPick && talkPick.key === selection ? talkPick : null });
    const id = selection.startsWith('s:') ? selection.slice(2) : '';
    const entry = view.kind === 'session' || view.kind === 'run' ? messages.get(id) ?? null : null;
    const ui = {
      busy: busyFor(view.key),
      copied: new Set(copied.has(view.key) ? [view.key] : []),
      messages: entry ? { ...entry, items: entry.items.map(i => ({ ...i, atText: whenText(i.at, now()) })) } : null,
      logOpen: logOpen.get(id) ?? new Set(),
    };
    detail.render(view, ui);
    shownRun = view.kind === 'run' ? view : null;
    markRunSeen(shownRun);
    syncFiles();
    syncTasks();
    syncArtifacts();
    syncStats();
    // Erste Detailseite einer Sitzung: je Auswahl höchstens einmal angefragt; der Button „Fortsetzen“ steht erst jetzt.
    if (area === 'sessions' && view.kind === 'session') {
      if (view.key !== guideResumeKey) {
        guideResumeKey = view.key;
        guideTrigger('central.resume');
      }
    } else if (view.kind !== 'session') {
      guideResumeKey = null;
    }
    guideRelayout();
  }

  function selectKey(key) {
    if (typeof key !== 'string') return;
    setSelection(key);
    list.select(key, { reveal: true, focus: false });
    const payload = key === 'all' ? { scope: 'all' }
      : key.startsWith('s:') ? { scope: 'session', key: key.slice(2) }
        : (() => { const p = projectOf(key); return p ? { scope: 'project', key: p.cwd } : { scope: 'all' }; })();
    relay.offer(payload, { immediate: true });
    drawDetail();
  }

  function listInput() {
    // Gruppe „Aufgaben“: die Läufe aus central-task-runs und die Aufgaben aus dem letzten tasks-state (Name, Zustand, „gibt es nicht mehr“).
    const tasksState = tasksArea.state();
    return { sessions: data.sessions, folders: data.folders, selected: data.selected, mode: prefs.current().listMode, filter: filter(), now: now(),
      frame: data.frame, hidden: data.hidden, taskRuns: data.taskRuns, taskRunsError: data.taskRunsError, tasks: tasksState && Array.isArray(tasksState.tasks) ? tasksState.tasks : null };
  }

  /**
   * Liste und Detailseite neu (Ansicht, Suche, Mitternacht). Vor dem ersten central-state bleiben die Platzhalter der Liste: Erst der Stand übernimmt Suche und Ansicht.
   */
  function redraw() {
    if (data.loaded) updateList();
    drawDetail();
  }

  // ---------- Kopfzeile ----------

  function segments(group, values, pick) {
    const options = () => Array.from(group.children ?? []).filter(n => n.dataset && values.includes(n.dataset.value));
    function draw(value) {
      for (const node of options()) {
        const on = node.dataset.value === value;
        setAttr(node, 'aria-checked', on ? 'true' : 'false');
        setAttr(node, 'tabindex', on ? '0' : '-1');
      }
    }
    group.addEventListener('click', ev => {
      const node = options().find(n => n === ev.target || (typeof n.contains === 'function' && n.contains(ev.target)));
      if (node) pick(node.dataset.value);
    });
    group.addEventListener('keydown', ev => {
      if (ev.ctrlKey || ev.altKey || ev.metaKey || ev.shiftKey || ev.isComposing) return;
      const list = options();
      const at = list.findIndex(n => n === ev.target);
      if (at < 0) return;
      let next = -1;
      if (ev.key === 'ArrowRight' || ev.key === 'ArrowDown') next = Math.min(list.length - 1, at + 1);
      else if (ev.key === 'ArrowLeft' || ev.key === 'ArrowUp') next = Math.max(0, at - 1);
      else if (ev.key === 'Home') next = 0;
      else if (ev.key === 'End') next = list.length - 1;
      else if (ev.key === ' ' || ev.key === 'Enter') {
        ev.preventDefault();
        if (!ev.repeat) pick(list[at].dataset.value);
        return;
      } else return;
      ev.preventDefault();
      pick(list[next].dataset.value);
      list[next].focus({ preventScroll: true });
    });
    return { draw };
  }

  const periodSeg = segments(periodGroup, CENTRAL_PERIODS, value => choosePrefs({ period: value }));
  const orderSeg = segments(orderGroup, CENTRAL_LIST_MODES, value => choosePrefs({ listMode: value }));

  function drawPrefs() {
    const p = prefs.current();
    periodSeg.draw(p.period);
    orderSeg.draw(p.listMode);
    setAttr(onlyActive, 'aria-checked', p.onlyActive ? 'true' : 'false');
  }

  function choosePrefs(change) {
    const next = prefs.choose(change, now());
    drawPrefs();
    if (!next) return;
    // Die Sortierung des Bereichs „Artefakte“ nur, wenn sie die Wahl ist.
    const fields = { listMode: next.listMode, period: next.period, onlyActive: next.onlyActive };
    if (change && Object.prototype.hasOwnProperty.call(change, 'artifactsSort')) fields.artifactsSort = next.artifactsSort;
    send('central-prefs', fields);
    talks.setPeriod(next.period); // mit Suchtext sucht die Gruppe neu (5.6)
    redraw();
  }

  onPress(onlyActive, () => choosePrefs({ onlyActive: !prefs.current().onlyActive }));

  function drawSearch() {
    setHidden(searchClear, query === '');
    setHidden(searchKbd, query !== '');
  }

  function clearSearch(focus) {
    search.value = '';
    query = '';
    drawSearch();
    syncTalksQuery();
    redraw();
    if (focus) search.focus({ preventScroll: true });
  }

  search.addEventListener('input', () => {
    query = typeof search.value === 'string' ? search.value : '';
    drawSearch();
    syncTalksQuery();
    redraw();
  });
  search.addEventListener('keydown', ev => {
    if (ev.isComposing || ev.ctrlKey || ev.altKey || ev.metaKey) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      if (search.value !== '') clearSearch(false);
      else list.focus();
    } else if (ev.key === 'ArrowDown' && !ev.shiftKey) {
      ev.preventDefault();
      list.focus();
    }
  });
  onPress(searchClear, () => clearSearch(true));

  onPress(badge, () => {
    const target = waitingTarget(data.sessions);
    if (!target) return;
    if (target.front) sendFront(target.front);
    else selectKey(sessionKey(target.select.sessionId));
  });
  onPress(refresh, () => send('central-refresh', {}));
  onPress(artifactTabs, () => send('artifact-tab', { action: 'window' }));

  // Knopf „claude.ai-Reiter“: nur mit eingeschalteter Anzeige und gemerkten Reitern; verborgen mit Fokus geht dieser auf
  // „Aktualisieren“, nie auf body.
  function drawArtifactTabs() {
    const show = artifactsInApp && artifactTabCount > 0;
    const hadFocus = !!doc && doc.activeElement === artifactTabs;
    setHidden(artifactTabs, !show);
    if (hadFocus && !show) refresh.focus({ preventScroll: true });
  }
  onPress(openFolder, () => {
    if (data.canStart === false) return;
    if (start.claimStart()) send('central-open-folder', {});
  });
  onPress(quotaToggle, () => {
    quotaOpen = !quotaOpen;
    drawQuota(true);
  });

  function drawBadge() {
    const target = waitingTarget(data.sessions);
    const hadFocus = !!doc && doc.activeElement === badge;
    setHidden(badge, target === null);
    setText(badgeText, target ? target.text : '');
    if (badgeCount) setText(badgeCount, target ? String(target.count) : '');
    if (target) {
      setAttr(badge, 'aria-label', target.label);
      setAttr(badge, 'title', target.label); // auch verdichtet (Glocke mit Zahl) nennt der Tooltip „‹n› wartet auf dich“
    }
    if (hadFocus && target === null) refresh.focus({ preventScroll: true }); // nie auf body
  }

  const OPEN_FOLDER_TITLE = centralTexts.sessions.openFolderTitle;
  const NO_CLAUDE = centralListTexts.side.noClaude; // ein Satz an einer Stelle (centralList)

  function drawOpenFolder() {
    if (data.canStart === false) {
      setAttr(openFolder, 'aria-disabled', 'true');
      setAttr(openFolder, 'aria-description', NO_CLAUDE);
      setAttr(openFolder, 'title', NO_CLAUDE); // Grund auch im Tooltip
    } else {
      if (openFolder.getAttribute('aria-disabled') !== null) openFolder.removeAttribute('aria-disabled');
      if (openFolder.getAttribute('aria-description') !== null) openFolder.removeAttribute('aria-description');
      setAttr(openFolder, 'title', OPEN_FOLDER_TITLE);
    }
  }

  /** Programmversion am Fuß des Bands: „Claude Cockpit ‹version›“; ohne Text verborgen und leer. */
  function drawVersion(raw) {
    if (!versionLine) return;
    const value = typeof raw === 'string' ? raw.trim() : '';
    setText(versionLine, value === '' ? '' : centralTexts.page.version({ version: value }));
    setHidden(versionLine, value === '');
  }

  // ---------- Hinweise unter der Liste, Kontingent ----------

  /** Hinweis zu claude agents: nur bei einem Wechsel seines Zustands neu gebaut. */
  function drawAgentsNote() {
    const showPending = data.agents === 'pending' && !agentsSeen;
    const sig = showPending ? 'pending' : data.agents === 'failed' ? 'failed' : 'none';
    if (sig === agentsNote.sig) return;
    agentsNote.sig = sig;
    const hadFocus = !!agentsNote.node && !!doc && agentsNote.node.contains(doc.activeElement);
    if (agentsNote.node) agentsNote.node.remove();
    agentsNote.node = null;
    if (sig === 'pending') {
      agentsNote.node = el('div', { className: 'wb-note' }, el('span', { className: 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: ICON.refresh }),
        el('span', { className: 'wb-note__text', text: centralTexts.page.searching }));
    } else if (sig === 'failed') {
      const retry = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, text: centralListTexts.runs.retry });
      onPress(retry, () => send('central-refresh', {}));
      agentsNote.node = el('div', { className: 'wb-note wb-note--warn', attrs: { role: 'status' } },
        el('span', { className: 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: ICON.warn }),
        el('div', { className: 'wb-note__body' },
          el('span', { className: 'wb-note__text', text: centralTexts.page.agentsFailed }),
          retry));
    }
    if (agentsNote.node) notes.insertBefore(agentsNote.node, notes.firstChild);
    if (hadFocus) fallbackFocus();
  }

  /**
   * Hinweis unter der Liste, wenn die Liste der Aufgabenläufe nicht lesbar war: Symbol, Satz und
   * Textknopf „Erneut versuchen“ (central-refresh); nur bei einem Wechsel neu gebaut. Die Sitzungen bleiben unverändert.
   */
  function drawRunsNote() {
    const sig = data.taskRunsError === 'unreadable' ? 'unreadable' : 'none';
    if (sig === runsNote.sig) return;
    runsNote.sig = sig;
    const hadFocus = !!runsNote.node && !!doc && runsNote.node.contains(doc.activeElement);
    if (runsNote.node) runsNote.node.remove();
    runsNote.node = null;
    if (sig === 'unreadable') {
      const retry = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, text: RUNS_TEXTS.retry });
      onPress(retry, () => send('central-refresh', {}));
      runsNote.node = el('div', { className: 'wb-note wb-note--warn', attrs: { role: 'status', id: 'central-runs-note' } },
        el('span', { className: 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: ICON.warn }),
        el('div', { className: 'wb-note__body' }, el('span', { className: 'wb-note__text', text: RUNS_TEXTS.unreadable }), retry));
      notes.insertBefore(runsNote.node, agentsNote.node ? agentsNote.node.nextSibling : notes.firstChild);
    }
    if (hadFocus) fallbackFocus();
  }

  /** Nachlesen an Ort und Stelle (Text, aria-valuenow, --wb-pct); ohne Lesestand weg; im Bereich „Artefakte“ steht es dort im Kopf. */
  function drawReading() {
    const reading = area === 'artifacts' ? null : readingView(data.reading, paused);
    if (!reading) {
      if (readingNote) readingNote.node.remove();
      readingNote = null;
      return;
    }
    if (!readingNote) {
      const text = el('span', { className: 'wb-reading__text' });
      const fill = el('i', { className: 'wb-progress__fill' });
      const bar = el('div', { className: 'wb-progress', attrs: { role: 'progressbar', 'aria-label': centralArtifactsTexts.main.readingName, 'aria-valuemin': '0',
        'aria-valuemax': '100' } }, fill);
      readingNote = { node: el('div', { className: 'wb-reading' }, text, bar), text, bar, fill };
      notes.append(readingNote.node);
    }
    setText(readingNote.text, reading.text);
    setAttr(readingNote.bar, 'aria-valuenow', String(reading.percent));
    if (readingNote.fill.style.getPropertyValue('--wb-pct') !== `${reading.percent}%`) readingNote.fill.style.setProperty('--wb-pct', `${reading.percent}%`);
  }

  /**
   * Zeile im Band: „Statistik: ‹n› von ‹m› Projekten gezählt – …“ nur bei gewähltem Bereich „Statistik“,
   * laufendem Zählen (Zählstand mit mindestens einem Projekt) und nicht aktiver Zentrale – dann liegt der Bereich unter einem Cockpit. Symbol
   * E9D2, caption, kein Live-Bereich; der Zählstand kommt aus dem Bereich (statsArea.reading()), nicht ein zweites Mal gemerkt.
   */
  function drawStatsNote() {
    const reading = area === 'stats' && paused ? statsArea.reading() : null;
    const total = reading && Number.isInteger(reading.total) ? reading.total : 0;
    if (!reading || total < 1) {
      if (statsNote) statsNote.node.remove();
      statsNote = null;
      return;
    }
    const done = Number.isInteger(reading.done) ? Math.max(0, Math.min(reading.done, total)) : 0;
    if (!statsNote) {
      const text = el('span', { className: 'wb-note__text' });
      statsNote = { node: el('div', { className: 'wb-note', attrs: { id: 'central-stats-note' } },
        el('span', { className: 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: STATS_ICONS.area }), text), text };
      notes.append(statsNote.node);
    }
    setText(statsNote.text, STATS_TEXTS.band(done, total));
  }

  function drawNotes() {
    drawAgentsNote();
    drawRunsNote();
    drawReading();
    drawStatsNote();
    setHidden(notes, !agentsNote.node && !runsNote.node && !readingNote && !statsNote);
  }

  function drawQuota(force = false) {
    const view = quotaView(data.quota, now());
    setAttr(quotaToggle, 'aria-expanded', quotaOpen ? 'true' : 'false');
    setHidden(quotaBody, !quotaOpen);
    const chevron = quotaToggle.querySelector ? quotaToggle.querySelector('.wb-chev-icon') : null;
    if (chevron) setText(chevron, quotaOpen ? ICON.down : ICON.right);
    setText(quotaSum, view.summary);
    const signature = JSON.stringify(view);
    if (signature === quotaSignature && !force) return;
    quotaSignature = signature;
    if (view.empty) {
      quotaBody.replaceChildren(el('p', { className: 'wb-quota__empty', text: centralTexts.quota.empty }));
      return;
    }
    const nodes = [];
    for (const row of view.rows) {
      const fill = el('i', { className: `wb-quota__fill is-${row.level}` });
      fill.style.setProperty('--wb-pct', `${row.percent ?? 0}%`);
      const attrs = { role: 'progressbar', 'aria-label': row.ariaLabel, 'aria-valuemin': '0', 'aria-valuemax': '100' };
      if (row.percent !== null) attrs['aria-valuenow'] = String(row.percent);
      nodes.push(el('span', { className: 'wb-quota__name', attrs: { title: row.label }, text: row.label }),
        el('div', { className: 'wb-progress wb-progress--quota', attrs }, fill),
        el('span', { className: 'wb-quota__val', text: row.text }));
      if (row.reset) nodes.push(el('span', { className: 'wb-quota__note', text: row.reset }));
    }
    if (view.stamp) nodes.push(el('span', { className: 'wb-quota__stamp', text: view.stamp }));
    quotaBody.replaceChildren(...nodes);
  }

  // ---------- Rahmenfläche: Spalte 2 des Panels, gebündelt, nur bei Änderung ----------

  const panes = () => [byId('central-panel-sessions'), byId('central-panel-files'), byId('central-panel-artifacts'),
    byId('central-panel-tasks'), byId('central-panel-stats')].filter(Boolean);
  const nextFrame = win && typeof win.requestAnimationFrame === 'function' ? fn => win.requestAnimationFrame(fn)
    : typeof globalThis.requestAnimationFrame === 'function' ? fn => globalThis.requestAnimationFrame(fn) : fn => setTimeout(fn, 16);
  const bounds = createFrameBounds({ panes, send, schedule: nextFrame, ready: () => ready });
  const reportBounds = () => bounds.report();
  if (typeof globalThis.ResizeObserver === 'function') {
    const observer = new globalThis.ResizeObserver(() => reportBounds());
    for (const n of [byId('central-panel'), byId('central-head'), byId('central-prereq'), byId('central-areas'), ...panes()]) if (n) observer.observe(n);
  }
  if (win && typeof win.addEventListener === 'function') win.addEventListener('resize', () => reportBounds());

  // ---------- Tasten der Seite ----------

  /** Region des Fokus für F6; Reihenfolge in central-areas.js. */
  function regionOf(active) {
    if (!active) return null;
    if (active === search) return 'search';
    if (list.contains(active)) return 'list';
    // Die Gruppe steht im Band, also in jedem Bereich – vor den Zweigen der Bereiche prüfen.
    if (talks.regionOf(active)) return 'talks';
    if (area === 'files') {
      const inner = files.regionOf(active);
      if (inner) return `files-${inner}`;
      return files.contains(active) || active === filesRoot ? 'detail' : null;
    }
    if (area === 'tasks') {
      const inner = tasksArea.regionOf(active);
      if (inner) return `tasks-${inner}`;
      return tasksRoot && (active === tasksRoot || tasksRoot.contains(active)) ? 'tasks-detail' : null;
    }
    if (area === 'artifacts') {
      const inner = artifactsArea.regionOf(active);
      if (inner) return `artifacts-${inner}`;
      return artifactsRoot && (active === artifactsRoot || artifactsRoot.contains(active)) ? 'artifacts-detail' : null;
    }
    if (area === 'stats') {
      const inner = statsArea.regionOf(active);
      return inner ? `stats-${inner}` : null;
    }
    if (detail.contains(active) || active === detailRoot) return 'detail';
    return null;
  }

  function focusRegion(name) {
    if (name === 'search') {
      search.focus({ preventScroll: true });
      return;
    }
    if (name === 'list') {
      if (!list.focus()) fallbackFocus();
      return;
    }
    if (name === 'talks' && talks.focus()) return;
    if (name === 'files-search' && files.focusSearch()) return;
    if (name === 'files-tree' && files.focusTree()) return;
    if (name === 'files-preview' && files.focusPreview()) return;
    if (name.startsWith('tasks-') && tasksArea.focusRegion(name.slice('tasks-'.length))) return;
    if (name.startsWith('artifacts-') && artifactsArea.focusRegion(name.slice('artifacts-'.length))) return;
    if (name.startsWith('stats-') && statsArea.focusRegion(name.slice('stats-'.length))) return;
    if (area === 'files' && filesRoot) filesRoot.focus({ preventScroll: true });
    else if (area === 'tasks' && tasksRoot) tasksRoot.focus({ preventScroll: true });
    else if (area === 'artifacts' && artifactsRoot) artifactsRoot.focus({ preventScroll: true });
    else if (area === 'stats' && statsRoot) statsRoot.focus({ preventScroll: true });
    else detail.focus();
  }

  // Die Gruppe „In Gesprächen“ steht als „talks“ nach der Liste, wenn sie etwas Fokussierbares trägt.
  const regionCycle = createRegionCycle({ order: () => regionOrder(area, files.folderShown(), talks.shown()), regionOf, focus: name => focusRegion(name) });

  /** Tasten der Seite (auch aus dem Rahmen der Markdown-Vorschau, central-files.js onKey). */
  function pageKey(ev) {
    // Erste Anleitung (G 7): F6 springt in die offene Blase und zurück, Esc schließt sie nur bei Fokus in der Blase.
    const gk = guideKey(ev, { open: guide.isOpen(), inBubble: guide.contains(doc.activeElement) });
    if (gk === 'enter' || gk === 'leave') {
      ev.preventDefault();
      guide.handleF6(doc.activeElement);
      return;
    }
    if (gk === 'close' && guide.closeByEsc()) {
      ev.preventDefault();
      return;
    }
    const action = centralKeyAction(ev);
    if (action === null) return;
    if (action === 'close') {
      ev.preventDefault();
      send('command', { name: 'close' });
      return;
    }
    // Formular oder Rückfrage des Bereichs „Aufgaben“ offen – außer Alt+F4 keine eigene Taste der Seite
    // (kein Bereichswechsel, kein F6, kein Strg+F, kein F5).
    if (tasksArea.modalOpen()) return;
    if (ev.defaultPrevented || start.isDialogOpen() || guideDialog.isOpen()) return; // der Dialog „Anleitung“ ist modal
    ev.preventDefault();
    if (ev.repeat && action !== 'region-next' && action !== 'region-prev') return;
    if (action === 'find') {
      // In der Vorschau öffnet Strg+F deren Suche (6.3, 8); sonst das Suchfeld der Kopfzeile (C 6.17).
      if (area === 'files' && files.inPreview(doc.activeElement) && files.openFind()) return;
      search.focus({ preventScroll: true });
      if (typeof search.select === 'function') search.select();
    } else if (action === 'refresh') {
      send('central-refresh', {});
    } else if (action === 'area-next' || action === 'area-prev') {
      areas.step(action === 'area-next' ? 1 : -1);
    } else if (action === 'files') {
      // Strg+Umschalt+F (8): Bereich „Dateien“ und Fokus ins Suchfeld; ohne Projekt der leere Zustand, Fokus in der Liste.
      areas.set('files');
      if (!files.focusSearch({ select: true })) fallbackFocus();
    } else {
      regionCycle.step(action === 'region-next' ? 1 : -1, doc ? doc.activeElement : null);
    }
  }

  doc.addEventListener('keydown', ev => pageKey(ev));

  // Fenster aktiv oder nicht: central.css hält unter data-window="inactive" das drehende „läuft“ an.
  function markWindow() {
    const root = doc ? doc.documentElement : null;
    if (root) setAttr(root, 'data-window', paused ? 'inactive' : 'active');
  }
  markWindow();

  function setWindowActive(active) {
    paused = !active;
    markWindow();
    list.syncTimer(); // „läuft seit m:ss“ der Gruppe „Aufgaben“ zählt nur bei aktiver Zentrale
    if (active) markRunSeen(shownRun); // eine Seite, die bei inaktiver Zentrale offen war, holt „gesehen“ nach
    drawNotes();
    syncTasks();
    syncArtifacts();
    syncStats();
    talks.setActive(active, minimizedNow()); // aktiv: eine offene Suche einmal nachholen
    guideRelayout(); // inaktiv: die Blase verschwindet ungemerkt, aktiv: eine wartende erscheint
  }

  // Fokus im Rahmen der Vorschau: Chromium feuert blur am Fenster auch, wenn der Fokus ins Kind-iframe der Markdown-Vorschau geht – dann bleibt
  // document.hasFocus() wahr und document.activeElement ist der Rahmen; die Zentrale bleibt aktiv. Verliert danach das ganze
  // Fenster den Fokus, bekommt nur das iframe ein blur, kommt es zurück, nur das iframe ein focus: dafür einmalige Hörer an
  // dessen Fenster (wie page-entry.js, kein Polling; ein Rahmen ohne Zugriff wirft und pausiert wie bisher). Ohne Rahmen
  // pausiert blur sofort wie bisher; ein Rahmen, der erst nach dem blur als activeElement gilt, holt ein Takt danach nach.
  // Navigation des Rahmens: Die Vorschau lädt ihren Rahmen an Ort und Stelle neu (srcdoc,
  // markdown-view.js); die WindowProxy (contentWindow) bleibt dasselbe Objekt, das Fenster dahinter mit den Hörern nicht. Darum
  // merkt sich die Seite je Art des Hörers das Dokument des Rahmens (contentDocument wechselt mit jeder Navigation), und ein
  // load-Hörer je Rahmen-Element (übersteht Navigationen) hängt danach neu an: pausiert den focus-Hörer, sonst den blur-Hörer.
  const pageHasFocus = () => !!doc && typeof doc.hasFocus === 'function' && doc.hasFocus() === true;
  const later = fn => (typeof setTimeout === 'function' ? setTimeout(fn, 0) : fn());
  const watchedDoc = { blur: null, focus: null }; // Dokument des Rahmens, an dessen Fenster der Hörer der Art hängt
  const loadHooked = typeof WeakSet === 'function' ? new WeakSet() : null;
  const loadHookedList = []; // Rückfall ohne WeakSet
  function hookLoad(inner) {
    if (loadHooked ? loadHooked.has(inner) : loadHookedList.includes(inner)) return;
    if (typeof inner.addEventListener !== 'function') return;
    inner.addEventListener('load', () => {
      if (doc && doc.activeElement === inner) watchFrame(paused ? 'focus' : 'blur');
    });
    if (loadHooked) loadHooked.add(inner); else loadHookedList.push(inner);
  }
  function onFrameBlur() {
    later(() => {
      if (pageHasFocus()) {
        watchFrame('blur'); // Fokus blieb im Fenster: zurück in die Seite oder in einen anderen Rahmen
        return;
      }
      if (!paused) setWindowActive(false);
      watchFrame('focus'); // Rückkehr mit Fokus im Rahmen meldet nur dessen Fenster; ohne Hörer holt sie das focus der Seite
    });
  }
  function onFrameFocus() {
    if (paused && pageHasFocus()) setWindowActive(true);
    watchFrame('blur');
  }
  function watchFrame(type = 'blur') {
    const inner = doc ? doc.activeElement : null;
    if (!inner || inner.tagName !== 'IFRAME') return false;
    try {
      const frameWin = inner.contentWindow ?? null;
      const frameDoc = inner.contentDocument ?? null;
      if (!frameWin || !frameDoc) return false;
      hookLoad(inner);
      if (watchedDoc[type] === frameDoc) return true;
      frameWin.addEventListener(type, () => {
        if (watchedDoc[type] === frameDoc) watchedDoc[type] = null;
        if (type === 'blur') onFrameBlur(); else onFrameFocus();
      }, { once: true });
      watchedDoc[type] = frameDoc;
      return true;
    } catch {
      return false; // fremder Ursprung: kein Hörer, die Zentrale pausiert wie bisher
    }
  }

  if (win && typeof win.addEventListener === 'function') {
    win.addEventListener('blur', () => {
      if (pageHasFocus() && watchFrame('blur')) return; // Fokus nur in den Rahmen der Vorschau
      setWindowActive(false);
      if (pageHasFocus()) later(() => { if (paused && pageHasFocus() && watchFrame('blur')) setWindowActive(true); });
    });
    win.addEventListener('focus', () => setWindowActive(true));
  }
  talks.setActive(!paused, minimizedNow());
  // Minimiert (verborgene Seite): der Bereich „Aufgaben“ zählt und dreht dann nicht.
  if (doc && typeof doc.addEventListener === 'function') {
    doc.addEventListener('visibilitychange', () => {
      list.syncTimer(); // minimiert steht „läuft seit“ der Gruppe „Aufgaben“
      syncTasks();
      syncArtifacts();
      syncStats(); // minimiert zeichnet die Statistik nichts
      talks.setActive(!paused, minimizedNow());
      guideRelayout(); // minimiert verschwindet die Blase, sonst kommt eine wartende
    });
  }

  // ---------- Mitternacht ----------

  let midnightTimer = null;
  function scheduleMidnight() {
    if (midnightTimer !== null) clearTimeout(midnightTimer);
    const at = new Date(now());
    at.setHours(24, 0, 1, 0);
    midnightTimer = setTimeout(() => {
      midnightTimer = null;
      redraw();
      talks.refresh();
      scheduleMidnight();
    }, Math.max(1000, at.getTime() - now()));
  }

  // ---------- Nachrichten des Hosts ----------

  // Update-Funktion: Stand der Funktion; ein offener Dialog zeichnet neu oder schließt.
  bridge.on('update', message => {
    updateView = message && typeof message === 'object' ? message : null;
    drawUpdateButton();
    updateDialog.update(updateView);
    updateIdle.setView(updateView);
  });
  bridge.on('update-show-dialog', () => updateDialog.open(updateView, gear));

  bridge.on('config', message => {
    setTheme(message && message.terminal ? message.terminal.theme : undefined);
    const sidebar = message && message.sidebar ? message.sidebar : {};
    artifactsInApp = sidebar.artifactsInApp === true;
    drawArtifactTabs();
    tasksMcp = sidebar.tasksMcp === true;
    statsMcp = sidebar.statsMcp === true;
    if (message && message.guide && typeof message.guide === 'object') {
      guideConfigured = true;
      guide.setEnabled(message.guide.enabled === true);
      guideDialog.refresh();
      guideTryOpen();
    }
    // Der Zeitraum geht auf jedem config an die Gruppe; gleiche Werte übergeht setPeriod.
    const changed = prefs.fromConfig(message ? message.central : null, now());
    talks.setPeriod(prefs.current().period);
    if (changed) {
      drawPrefs();
      redraw();
    } else {
      syncArtifacts(); // „Anzeige claude.ai an“ kann sich ohne neue Ansicht ändern
    }
  });

  bridge.on('central-state', message => {
    if (!message || typeof message !== 'object') return;
    data = {
      loaded: true,
      sessions: Array.isArray(message.sessions) ? message.sessions.filter(s => s && typeof s.sessionId === 'string') : [],
      folders: Array.isArray(message.folders) ? message.folders : [],
      prerequisites: Array.isArray(message.prerequisites) ? message.prerequisites : [],
      canStart: message.canStart !== false,
      quota: message.quota ?? null,
      reading: message.reading ?? null,
      agents: typeof message.agents === 'string' ? message.agents : 'pending',
      selected: message.selected ?? null,
      frame: message.frame && typeof message.frame === 'object' ? message.frame : null,
      hidden: Array.isArray(message.hidden) ? message.hidden : [],
      taskRuns: data.taskRuns, // kommt nur mit central-task-runs
      taskRunsError: data.taskRunsError,
    };
    if (data.agents !== 'pending') agentsSeen = true;
    for (const [name, entry] of [...busy]) {
      if (entry.untilAnswer !== null) continue; // endet mit der Antwort der eigenen Handlung (answerSide)
      const key = name.slice(name.indexOf('|') + 1);
      if (rowSignature(key) !== entry.sig) {
        clearTimeout(entry.timer);
        busy.delete(name);
      }
    }
    start.update({ prerequisites: data.prerequisites, canStart: data.canStart });
    // Die Auswahl bleibt stehen, auch wenn ihre Zeile kurz fehlt; die Detailseite zeigt dann den letzten Stand.
    updateList();
    leaveSide();
    answerSide();
    const side = sideView(data.sessions, data.frame);
    if (side) lastSideIds = side.rows.map(r => r.sessionId);
    drawDetail();
    drawBadge();
    drawOpenFolder();
    drawNotes();
    drawQuota();
    drawVersion(message.version);
    rowMenu.closeIfDetached();
    // Erste Projektzeile im Band: central.scope kommt einzeln, wenn die Folge ohne Projekte ihn übersprungen hat (G 2.1).
    const hasProjects = anyShown();
    if (guideHadProjects === false && hasProjects) guideTrigger('central.scope');
    guideHadProjects = hasProjects;
    guideRelayout(); // drawDetail ruft es schon; hier nach Liste, Rahmen und Band
  });
  bridge.on('guide-state', message => {
    guide.setState(message && typeof message === 'object' ? message : null);
    guideDialog.refresh();
  });

  // Gruppe „Aufgaben“: die Läufe der Liste der Aufgabensitzungen; ein neuer
  // central-state behält sie. Ohne Kennung fällt ein Eintrag weg; error „unreadable“: die zuletzt gelesenen Läufe.
  bridge.on('central-task-runs', message => {
    if (!message || typeof message !== 'object') return;
    const runs = Array.isArray(message.runs) ? message.runs.filter(r => r && typeof r === 'object' && typeof r.sessionId === 'string') : [];
    data = { ...data, taskRuns: runs, taskRunsError: message.error === 'unreadable' ? 'unreadable' : null };
    if (data.loaded) {
      updateList();
      drawDetail(); // Projektseiten und die Seite eines Laufs rechnen mit den Läufen
      drawNotes();
    }
  });

  // „Mehrere Artefakte“: Zahl der gemerkten Reiter; Unsinn zählt als keine Reiter.
  bridge.on('central-artifact-tabs', message => {
    artifactTabCount = message && Number.isInteger(message.count) && message.count > 0 ? message.count : 0;
    drawArtifactTabs();
  });

  bridge.on('central-reading', message => {
    data = { ...data, reading: message && message.reading ? message.reading : null };
    drawNotes();
    syncArtifacts();
  });

  bridge.on('central-artifacts', message => {
    artifactsArea.receive(message);
    digestChanged();
  });
  bridge.on('central-archive', message => {
    artifactsArea.receive(message);
    talks.setArchive(message);
    const labels = talksSearchLabels(message);
    setAttr(search, 'placeholder', labels.placeholder);
    setAttr(search, 'aria-label', labels.label);
    const readable = !!message && Number.isFinite(message.readable) && message.readable > 0;
    if (readable !== fullText) {
      fullText = readable;
      redraw(); // der leere Satz der Liste und der Detailseite nennt den Volltext
    }
  });
  bridge.on('central-talks', message => talks.receive(message));
  bridge.on('central-stats', message => {
    statsArea.receive(message);
    if (selection.startsWith('s:')) digestChanged();
  });
  bridge.on('central-stats-hints', message => statsArea.receive(message)); // Abschnitt „Hinweise“
  bridge.on('central-stats-reading', message => {
    statsArea.receive(message);
    if (area === 'stats' || statsNote) drawNotes(); // sonst steht die Zeile nicht und kommt beim Wechsel des Bereichs
  });

  bridge.on('central-messages', message => {
    if (!message || typeof message.sessionId !== 'string') return;
    if (selection !== `s:${message.sessionId}`) return; // nur die gezeigte Sitzung
    const entry = messages.get(message.sessionId);
    if (!entry || !entry.open) return;
    const error = message.error === 'not-found' || message.error === 'failed' ? message.error : null;
    // Nur Einträge, die Objekte sind.
    const items = error || !Array.isArray(message.items) ? []
      : message.items.filter(i => i && typeof i === 'object').map(i => ({ role: i.role === 'user' ? 'user' : 'assistant',
        at: typeof i.at === 'string' ? i.at : null, text: typeof i.text === 'string' ? i.text : '' }));
    messages.set(message.sessionId, { open: true, status: error ?? 'ok', items, version: entry.version });
    drawDetail();
  });

  bridge.on('banner', message => {
    if (!message) return;
    bannerBar.show(message.level, message.text, message.scope);
    // Hinweise der Zentrale melden einen abgelehnten oder gescheiterten Start (CentralStartBusy, HandoffFailed, …).
    // Jeder Hinweis beendet „Startet …“, auch an den Knöpfen des Rahmens.
    endStarts();
    // Das Warten auf die Antwort einer Handlung des Rahmens endet nur mit einem Hinweis dazu.
    if (message.scope === FRAME_SCOPE) answers.cancelNotice();
  });

  // Bereich „Dateien“: Antworten des Hosts an central-files.js; editor-choice an den Dialog „Öffnen mit …“.
  bridge.on('search-results', message => files.results(message));
  bridge.on('preview', message => files.preview(message));
  bridge.on('preview-image', message => files.previewImage(message));
  bridge.on('git', message => files.git(message));
  bridge.on('git-diff', message => files.gitDiff(message));
  bridge.on('central-files', message => files.filesState(message));
  bridge.on('editor-choice', message => editorChoice.show(message));

  // ---------- Anfang ----------

  drawPrefs();
  drawSearch();
  drawDetail();
  drawNotes();
  drawQuota(true);

  return {
    start() {
      if (ready) return;
      ready = true;
      scheduleMidnight();
      startBridge();
      relay.reset();
      tasksArea.start();
      send('central-ready', {});
      reportBounds();
    },
  };
}
