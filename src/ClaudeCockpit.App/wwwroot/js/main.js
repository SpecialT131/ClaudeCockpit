// main.js
// Stand: 2026-12-17

import { termOf, MAIN_TERM } from './bridge.js';
import { createPageEntry } from './page-entry.js';
import { statusBarTexts } from './texts/status-bar.js';
import { filesTexts } from './texts/files.js';
import { searchTexts } from './texts/search.js';
import { previewTexts } from './texts/preview.js';
import { usageTexts } from './texts/usage.js';
import { artifactsTexts } from './texts/artifacts.js';
import { modelTexts } from './texts/model.js';
import { voiceTexts } from './texts/voice.js';
import { sessionSwitchTexts } from './texts/session-switch.js';
import { cockpitTexts } from './texts/cockpit.js';
import { createStartup } from './startup.js';
import { createTerminal, stepFontSize, wheelZoomStep } from './terminal.js';
import { createStatusBar } from './status-bar.js';
import { createSearchBar } from './search-bar.js';
import { createBannerBar } from './banner-bar.js';
import {
  focusHintAction, FULLSCREEN_WAIT_MS, FOCUS_HINT_TEXT, FOCUS_HINT_ENABLE, FOCUS_HINT_NEVER, FOCUS_HINT_ENABLED_TEXT,
  FOCUS_NEEDS_FULLSCREEN_TEXT,
} from './focus-hint.js';
import { createExitPanel } from './exit-panel.js';
import { installFileDrop, terminalDropHandlers } from './file-drop.js';
import { cockpitKeyAction, focusAfter, previewEscapeStep, tabFocus } from './cockpit-keys.js';
import { createSidebar } from './sidebar.js';
import { SIDEBAR_DEFAULTS } from './sidebar-policy.js';
import { createAgentTiles } from './agent-tiles.js';
import { createAgentDetail } from './agent-detail.js';
import { createModelSwitch } from './model-switch.js';
import { createVoiceButton } from './voice-button-view.js';
import { createSessionSwitch } from './session-switch.js';
import { focusIsNowhere, installPointerFocusGuard } from './pointer-focus.js';
import { createTabs, MAX_PREVIEW_TABS, TERMINAL_TAB, USAGE_TAB, seenTurns, terminalBadge } from './view-tabs-policy.js';
import { createViewTabs } from './view-tabs.js';
import { createUsageBars } from './usage-bars.js';
import { createUsageView } from './usage-view.js';
import { createPreviewPane } from './preview-pane.js';
import { DOCK_OUT, requestFromState } from './preview-dock-state.js';
import { openDecision, pathKey } from './file-kinds.js';
import { formatChangeTime, headDiffView } from './preview-text.js';
import { createMarkdownRenderer } from './markdown-render.js';
import { createDetailMarkdownDom } from './detail-markdown.js';
import { createFilesTab } from './files-tab.js';
import { createMessagesTab } from './messages-tab.js';
import { createArtifactsTab } from './artifacts-tab.js';
import { createEditorChoice } from './editor-choice.js';
import { createCloseBackground } from './close-background.js';
import { createUpdateDialog } from './update-dialog.js';
import { createUpdateIdleReporter } from './update-idle.js';
import { screenLock } from './session-switch-sequence.js';
import { createGitStatus } from './git-status.js';
import { createContextMenu } from './context-menu.js';
import { createFileMenu } from './file-menu.js';
import { createSettingsMenu } from './settings-menu.js';
import { createGuide } from './guide-bubble.js';
import { createGuideDialog } from './guide-dialog.js';
import { COCKPIT_GUIDE_START, cockpitGuideStep } from './guide-cockpit.js';
import { hintById, knownItems } from './guide-hints.js';
import { createOverlayWatch } from './overlay-watch.js';
import { createArtifactView } from './artifact-view.js';
import { VIEW_TEXT } from './artifact-view-policy.js';

// Bridge über chrome.webview, Fehler der Seite ins Protokoll des Hosts und Farbschema.
// Ein neues Farbschema frischt die Farben des Terminals auf (gibt es noch keins, liest es sie beim Anlegen). Den
// Empfänger „message“ meldet page.start() am Ende dieses Moduls an, nach allen bridge.on.
const page = createPageEntry({
  texts: { statusBar: statusBarTexts, files: filesTexts, search: searchTexts, preview: previewTexts, usage: usageTexts, artifacts: artifactsTexts, model: modelTexts, voice: voiceTexts, sessionSwitch: sessionSwitchTexts, cockpit: cockpitTexts },
  onThemeApplied: () => {
    if (terminal) terminal.refreshTheme();
  },
});
const { bridge, byId, webview } = page;

const terminalHost = byId('terminal');
const previewLayer = byId('preview-layer');
const usageLayer = byId('usage-layer');
const viewTabsBar = byId('view-tabs');

let terminal = null;
let searchBar = null;
// Anzeige claude.ai: entsteht nach dem Reiter „Artefakte“; vorher meldet niemand eine Fläche.
let artifactView = null;
let artifactsInApp = false; // config.sidebar.artifactsInApp bzw. die letzte Wahl im Menü „⚙“
let tasksMcp = false; // config.sidebar.tasksMcp bzw. die letzte Wahl im Menü „⚙“
let statsMcp = false; // config.sidebar.statsMcp bzw. die letzte Wahl im Menü „⚙“
let focusView = false; // config.terminal.focusView bzw. die letzte Wahl im Menü „⚙“
// Alles, was über die Schublade ragen kann, meldet Öffnen und Schließen hier.
const overlays = createOverlayWatch(() => {
  if (artifactView) artifactView.reportBounds();
});
// Letzte keymap { layout, ctrl, ctrlShift } (ersetzt die vorige ganz); einzige Stelle, die sie hält. Sie kommt bei
// jedem ready vor dem Start von Claude, bei einem neu geladenen Fenster also auch vor dem Bau des Terminals – darum
// meldet sich main.js beim Laden an und das Terminal liest sie erst beim Kodieren (createTerminal, getKeymap).
let keymap = null;

// ---------- Reiterleiste und Vorschau ----------

// Workfiles der Sitzung (files): pathKey → Eintrag; openPath liest hasChanges, die Kopfzeile der Vorschau relPath.
let workfileIndex = new Map();
// Arbeitsordner der Sitzung (files.snapshot.root) – Wurzel für Wurzel-Links in Markdown.
let sessionRoot = null;
let waiting = 0; // attention.waiting – Abzeichen „waiting“ am Reiter „Terminal“
let turns; // session-state.turns
let turnsSeen = null; // zuletzt gesehener Wert (seenTurns) – Abzeichen „done“ am Reiter „Terminal“
// Die Suchleiste des Terminals schließt beim Wechsel in einen Vorschau-Reiter, ohne den Fokus zu bewegen (den setzt
// der Wechsel selbst: in die Vorschau oder auf den Reiter in der Leiste).
let closingSearchForTab = false;

/** Zeit einer Änderung im Reiter „Änderungen“: heute „HH:MM“, sonst „TT.MM. HH:MM“, Ortszeit (preview-text.js). */
function formatTime(at) {
  return formatChangeTime(at, Date.now());
}

// Markdown-Vorschau: markdown-it lädt als klassisches Skript vor diesem Modul (index.html,
// window.markdownit). Fehlt es oder scheitert der Aufbau, zeigt die Vorschau Markdown als Text.
function makeMarkdownRenderer() {
  if (typeof window.markdownit !== 'function') {
    bridge.log('error', 'markdown-it fehlt – Markdown wird als Text gezeigt.');
    return null;
  }
  try {
    return createMarkdownRenderer(window.markdownit);
  } catch (err) {
    bridge.log('error', `markdown-it ließ sich nicht einrichten (${err && err.name ? err.name : typeof err}) – Markdown als Text.`);
    return null;
  }
}

const pane = createPreviewPane(previewLayer, {
  send: bridge.send,
  openPath,
  formatTime,
  // Quelle „Gegen HEAD“ der Ansicht „Änderungen“: git-diff an den Host, die Antwort über setDiff (unten).
  requestDiff: (source, path) => {
    if (source === 'head') bridge.send('git-diff', { path });
  },
  renderer: makeMarkdownRenderer(),
  root: () => sessionRoot,
  log: (level, text) => bridge.log(level, text),
  // Tasten im Rahmen der Markdown-Vorschau steigen nicht in die Seite auf: derselbe Empfänger wie für
  // die Seite, damit Esc, Strg+Tab, Strg+W, Strg+F und Strg+Umschalt+F auch dort wirken.
  onKey: ev => handleCockpitKey(ev, { inTerminal: false, previewFocused: true, inPreview: true }),
  // „⧉ Abdocken“: Schnappschuss der Ansicht an den Host; der Reiter bleibt, bis preview-windows ihn
  // nennt.
  dock: {
    ...DOCK_OUT,
    onPress: id => {
      const s = pane.snapshot(id);
      if (s) bridge.send('preview-undock', { tab: id, path: s.path, kind: s.kind, state: s.state });
    },
  },
});

// Kontextmenü an Dateizeilen: ein Menü #file-menu für alle
// Dateilisten der Seite (Reiter „Dateien“ mit Ordnersuche, Detailansicht, git-Liste). Fokus zurück wie beim Dialog
// „Öffnen mit …“: nicht ins Terminal direkt, sondern über focusActiveView mit dem Auslöser (mit einer Taste erst nach dem
// Loslassen). „Diff gegen HEAD“ wie der Knopf der git-Liste; „kopiert“ als kurzer Hinweis.
// Vor der Reiterleiste angelegt, damit onActivated es schon kennt; gitStatus und bannerBar liest es erst beim Auslösen.
const fileMenu = createFileMenu({
  menu: createContextMenu({
    id: 'file-menu',
    label: cockpitTexts.menus.file,
    canRestore: node => !terminalHost.contains(node),
    onClosed: focusActiveView,
    overlays,
  }),
  send: bridge.send,
  onDiff: (path, trigger) => closeGitListAfter(openPath({ path, line: 1, query: null, view: 'changes', diffSource: 'head' }), trigger),
  onCopied: text => bannerBar.notice(text),
});

// Reiter „Nutzung“: Inhalt aus usage (Balken, Kopf) und usage-report (Bericht, nur
// zwischen usage-open und usage-close). Zeilen mit Pfad öffnen das Dateimenü (Liste usage); das Kopieren der Zusammenfassung
// geht als clipboard-write an den Host (der Host tippt nichts an Claude), der Hinweis zeigt bannerBar.
const usageView = createUsageView(usageLayer, {
  send: bridge.send,
  fileMenu,
  notice: text => bannerBar.notice(text),
  now: () => Date.now(),
  // „⧉ Abdocken“: der Abschnitt, den die Ansicht zeigt, an den Host; der Reiter bleibt, bis usage-docked-out kommt
  // (die Nachricht kommt erst, wenn das Fenster steht, und nur dann schließt views.usageDockedOut ihn ohne usage-close).
  dock: {
    ...DOCK_OUT,
    onPress: () => bridge.send('usage-undock', { section: usageView.currentSection() }),
  },
});

const views = createViewTabs(
  {
    bar: viewTabsBar, terminalTab: byId('view-tab-terminal'), badge: byId('view-tab-badge'),
    arrowLeft: byId('view-tabs-arrow-left'), arrowRight: byId('view-tabs-arrow-right'),
    badgeText: byId('view-tab-badge-text'), layer: previewLayer, terminal: terminalHost, doc: document, win: window,
    usage: { root: byId('view-tab-usage-root'), tab: byId('view-tab-usage'), close: byId('view-tab-usage-close'), layer: usageLayer },
  },
  {
    tabs: createTabs({ max: MAX_PREVIEW_TABS }),
    pane,
    focusTerminal,
    onActivated: id => {
      // Reiterwechsel: ein Menü an einer jetzt verborgenen Zeile geht zu.
      fileMenu.closeIfDetached();
      if (id !== TERMINAL_TAB && searchBar && searchBar.isOpen) {
        closingSearchForTab = true;
        try {
          searchBar.close();
        } finally {
          closingSearchForTab = false;
        }
      }
      if (id === TERMINAL_TAB) turnsSeen = seenTurns(turnsSeen, turns, true);
      renderTerminalBadge();
    },
    // abgedockte zählen mit.
    onLimit: () => bannerBar.show('info',
      cockpitTexts.messages.previewLimit({ max: MAX_PREVIEW_TABS })),
    // Eine abgedockte Datei erneut geöffnet – das Vorschaufenster zeigt den Wunsch, kein zweiter Reiter.
    onDetachedOpen: (id, r) => bridge.send('preview-reveal', {
      tab: id, view: r.view ?? null, line: r.line ?? null, query: r.query ?? null, anchor: r.anchor ?? null, diffSource: r.diffSource ?? null,
    }),
    // Reiter „Nutzung“: Der Host liest nur zwischen usage-open und usage-close (Ressourcen vor Tempo): usage-open einmal je
    // Öffnen, usage-close auf jedem Weg, auf dem der Reiter verschwindet (✕, Mittelklick, Strg+W); ein neu geladenes Fenster
    // beginnt ohne Reiter, der Host nimmt das Neuladen selbst als Schließen.
    onUsageOpen: (section, created) => {
      if (created) bridge.send('usage-open', { section });
      usageView.showSection(section);
    },
    onUsageClose: () => {
      bridge.send('usage-close', {});
      usageView.reset(); // Bericht und Listen weg: beim nächsten Öffnen steht „wird nachgelesen …“ statt Altem
    },
    // Nutzung abgedockt: Klick auf einen Balken bei „abgedockt“ → usage-undock (der Host holt das Fenster
    // nach vorn); usage-docked-out schließt den Reiter ohne usage-close und leert nur die Ansicht.
    onUsageUndock: section => bridge.send('usage-undock', { section }),
    onUsageReset: () => usageView.reset(),
    focusUsage: () => usageView.focus(),
  });

/** Abzeichen „waiting“ (Freigabe oder Frage offen) bzw. „done“ (fertig seit dem letzten Blick) am Reiter „Terminal“ – nur bei Vorschau. */
function renderTerminalBadge() {
  views.setBadge(terminalBadge({ waiting, turnsSeen, turns, previewActive: views.previewActive }));
}

/** Fokus in die aktive Ansicht: Terminal oder aktiver Vorschau-Reiter. trigger = auslösendes Ereignis: ein keydown legt den Fokus erst nach dem
 *  Loslassen aller Tasten ins Terminal, Klick oder kein
 *  Auslöser sofort. */
function focusActiveView(trigger) {
  views.focusActive(focusAfter(trigger));
}

/**
 * Öffnet eine Datei nach Tabelle 13.5 – der eine Weg für Klicks auf Dateien (Seitenleiste,
 * Detailansicht, Ordnersuche, git-Liste, preview-show aus dem Agentenfenster; Tasks 7–10).
 * Editor → open-file an den Host; sonst Reiter öffnen oder zu ihm wechseln, Fokus in die Vorschau. Ein ausdrückliches view „changes“ öffnet immer den Reiter;
 * fehlt changedInSession, gilt hasChanges aus den Workfiles. anchor geht an
 * die Vorschau. Ist die Datei abgedockt, geht nur preview-reveal an den Host (onDetachedOpen) und die Schublade bleibt
 * offen; die Rückgabe ist dann dieselbe wie für einen Reiter.
 * @param {{ path: string, line?: number, query?: string, changedInSession?: boolean, view?: 'preview' | 'changes',
 *           diffSource?: string, anchor?: string }} request
 * @returns {'preview' | 'changes' | 'editor' | 'detached' | null} null = kein Pfad oder Höchstzahl der Reiter erreicht (Hinweis)
 */
function openPath(request) {
  if (!request || typeof request.path !== 'string' || request.path === '') return null;
  const decision = openDecision(request, workfileIndex.get(pathKey(request.path)));
  if (decision.open === 'editor') {
    bridge.send('open-file', { path: request.path, line: decision.line });
    return 'editor';
  }
  const id = views.open({
    path: request.path, kind: decision.kind, view: decision.view, line: decision.line, query: decision.query,
    anchor: typeof request.anchor === 'string' ? request.anchor : null,
    diffSource: typeof request.diffSource === 'string' ? request.diffSource : 'session',
  });
  if (id === null) return null;
  return views.isDetached(id) ? 'detached' : decision.open;
}

/** Nach einem Öffnen aus der git-Liste: Liste zu – außer bei „detached“. */
function closeGitListAfter(outcome, trigger) {
  if (outcome !== 'detached') gitStatus.close(trigger);
}

// ---------- Teile der Oberfläche ----------

const statusBar = createStatusBar(
  {
    claude: byId('status-claude'), conpty: byId('status-conpty'), searchButton: byId('search-open'),
    agentWindow: byId('status-agent-window'), archive: byId('status-archive'), tasks: byId('status-tasks'),
    central: byId('status-central'), frame: byId('status-frame'), sidebarToggle: byId('sidebar-toggle'), settings: byId('status-settings'),
    update: byId('status-update'),
  },
  {
    // Knopf „Agentenfenster“: öffnet oder holt das Fenster nach vorn. Über onPress, die gehaltene
    // Eingabetaste schickt einmal; der Host wartet zusätzlich auf das Loslassen. Der Fokus bleibt auf dem Knopf.
    // Knopf „Update“: öffnet den Dialog; verschwindet er mit dem Fokus, geht dieser in die aktive Ansicht.
    onUpdate: () => updateDialog.open(updateView, byId('status-update')),
    onUpdateGone: focusActiveView,
    onAgentWindow: () => bridge.send('agent-window-open', {}),
    // Knopf „Archiv“: öffnet oder holt das Archivfenster nach vorn; der Host wartet auf das Loslassen.
    onArchive: () => bridge.send('archive-open', {}),
    // Knopf „⏱ Aufgaben“: öffnet oder holt das Fenster „Aufgaben“ nach vorn; der Host wartet auf das Loslassen.
    onTasks: () => bridge.send('tasks-open', {}),
    // Knopf „◈ Zentrale“: holt die laufende Zentrale nach vorn oder startet eine; über onPress
    // genau einmal, der Host wartet auf das Loslassen. Der Fokus bleibt, wo er war (pointer-focus.js, Tastatur: auf dem Knopf).
    onCentral: () => bridge.send('central-open', {}),
    // Knopf „⇱ Lösen“ / „⇤ In den Rahmen“: bewusst ohne Präfix central- (der Router der Hauptseite
    // verwirft jede weitere central-*-Nachricht); über onPress genau einmal, Lage und Rechteck kennt nur der Host.
    onFrameRelease: () => bridge.send('frame-release', {}),
    onFrameRequest: () => bridge.send('frame-request', {}),
    // Verschwindet der Knopf mit dem Fokus (Zentrale beendet), geht der Fokus in die aktive Ansicht (wie ein verschwundener Knopf).
    onFrameGone: () => focusActiveView(),
    // „Suchen“ sucht im Terminal: erst zum Reiter „Terminal“ (ohne Fokus ins Terminal), dann die Suchleiste.
    onSearch: () => {
      if (!searchBar) return;
      views.showTerminal({ focus: 'none' });
      searchBar.open();
    },
  });

// „Anzeigen“ an „Neues Artefakt: …“: nur der Schlüssel geht an den Host, der den Link aus dem Tracker holt.
// die Seite zeigt die Schublade mit dem Reiter „Artefakte“ sofort selbst (auch für dasselbe Artefakt).
const bannerBar = createBannerBar(byId('banners'), document, {
  onClosed: focusActiveView,
  onShowArtifact: key => {
    bridge.send('artifact-view-open', { key });
    artifactView.reveal();
  },
  // „In der Zentrale“ – nur der Schlüssel, der Host holt den Link und fragt die Zentrale.
  onShowInCentral: key => bridge.send('artifact-tab', { action: 'to-central', key }),
  // Aktion eines Hinweises, z. B. „Als Aufgabe behalten“ – id und data unverändert zurück an den Host.
  // Aktionen der Seite gehen nie als banner-action an den Host.
  onAction: (id, data) => {
    if (id.startsWith(PAGE_ACTION_PREFIX)) pageHintAction(id);
    else bridge.send('banner-action', { id, data });
  },
});

// Hinweise zur Fokus-Ansicht: nur Hinweisleiste, nie Toast, nie eine Taste an Claude.
// Zustand: sessionFocusView = Wert der Fokus-Ansicht beim Start dieser Claude-Sitzung (so wurde die Sitzungsdatei geschrieben;
// ein Umschalten im Menü gilt erst ab dem nächsten Start), firstOutputAt = erste Ausgabe seit diesem Start, altSeen = Claudes
// Vollbild (alternativer Puffer) war aktiv. Das Angebot erscheint höchstens einmal je Prozess der Seite, der Hinweis auf den
// Vollbildmodus höchstens einmal je Start von Claude.
const PAGE_ACTION_PREFIX = 'page:';
const ACTION_FOCUS_ENABLE = 'page:focus-view-enable';
const ACTION_FOCUS_NEVER = 'page:focus-view-hint-off';
const FOCUS_HINT_SCOPE = 'focus-hint';
const FOCUS_FULLSCREEN_SCOPE = 'focus-hint-fullscreen'; // eigener scope: geht weg, sobald Claudes Vollbild doch kommt
let focusViewHintAllowed = false; // config.terminal.focusViewHint (nur true erlaubt das Angebot)
let sessionFocusView = null;
let firstOutputAt = null;
let altSeen = false;
let focusOfferShown = false;
let fullscreenHintShown = false;
let fullscreenTimer = null;

function pageHintAction(id) {
  if (id === ACTION_FOCUS_ENABLE) {
    bridge.send('focus-view', { on: true });
    applyFocusView(true);
    bannerBar.show('info', FOCUS_HINT_ENABLED_TEXT, FOCUS_HINT_SCOPE);
  } else if (id === ACTION_FOCUS_NEVER) {
    focusViewHintAllowed = false;
    bridge.send('focus-view-hint-off', {});
  }
}

function evaluateFocusHint() {
  const sinceFirstOutputMs = firstOutputAt === null ? null : performance.now() - firstOutputAt;
  if (!focusOfferShown && firstOutputAt !== null) {
    const offer = focusHintAction({
      focusView, focusViewHint: focusViewHintAllowed, shownThisProcess: false, altSeen, sinceFirstOutputMs,
    });
    if (offer === 'offer') {
      focusOfferShown = true;
      bannerBar.show('info', FOCUS_HINT_TEXT, FOCUS_HINT_SCOPE, undefined, [
        { id: ACTION_FOCUS_ENABLE, label: FOCUS_HINT_ENABLE, data: '' },
        { id: ACTION_FOCUS_NEVER, label: FOCUS_HINT_NEVER, data: '' },
      ]);
    }
  }
  if (!fullscreenHintShown && sessionFocusView !== null) {
    const action = focusHintAction({
      focusView: sessionFocusView, focusViewHint: focusViewHintAllowed, shownThisProcess: false, altSeen, sinceFirstOutputMs,
    });
    if (action === 'needs-fullscreen') {
      fullscreenHintShown = true;
      bannerBar.show('info', FOCUS_NEEDS_FULLSCREEN_TEXT, FOCUS_FULLSCREEN_SCOPE);
    }
  }
}

/** Erste Ausgabe dieses Starts von Claude: Zeitpunkt merken und die Frist für den Vollbild-Hinweis setzen. */
function noteFirstOutput() {
  if (firstOutputAt !== null) return;
  firstOutputAt = performance.now();
  fullscreenTimer = setTimeout(evaluateFocusHint, FULLSCREEN_WAIT_MS + 50);
}

/** Nach jeder verarbeiteten Ausgabe: Claudes Vollbild erkennt die Seite am alternativen Puffer (gemessen). */
function noteBuffer() {
  if (altSeen || !terminal || terminal.term.buffer.active.type !== 'alternate') return;
  altSeen = true;
  // Kam Claudes Vollbild erst nach der Frist (langsamer Start), war der Hinweis falsch: Zeile wieder entfernen.
  if (fullscreenHintShown) bannerBar.clearScope(FOCUS_FULLSCREEN_SCOPE);
}

/** „Neu starten“: neuer Start von Claude, die Zählung beginnt neu (das Angebot bleibt einmal je Prozess). */
function restartFocusHint() {
  if (fullscreenTimer !== null) clearTimeout(fullscreenTimer);
  fullscreenTimer = null;
  sessionFocusView = focusView;
  firstOutputAt = null;
  altSeen = false;
  fullscreenHintShown = false;
}

const exitPanel = createExitPanel(
  {
    panel: byId('exit-panel'), symbol: byId('exit-symbol'), text: byId('exit-text'), note: byId('exit-note'),
    restart: byId('exit-restart'), close: byId('exit-close'), central: byId('exit-central'),
  },
  {
    // Anzeige weg (exit-panel.js), Puffer und Modi zurücksetzen (terminal.reset(): xterm.js und
    // die Tastatur-Modi, win32-input-mode aus), dann neu starten. Die keymap bleibt (gehört zum Fenster).
    onRestart: trigger => {
      if (terminal) terminal.reset();
      bannerBar.clearSession();   // Hinweise der alten Sitzung, „wartet“ und „fertig“
      bannerBar.clearScope(FOCUS_HINT_SCOPE); // Angebot und „Gilt ab dem nächsten Start“ gelten nur für den alten Start
      bannerBar.clearScope(FOCUS_FULLSCREEN_SCOPE); // ebenso der Hinweis auf den Vollbildmodus
      restartFocusHint();
      restartGuide();
      modelSwitch.restarted();
      voiceButton.restarted();
      bridge.send('command', { name: 'restart' });
      focusActiveView(trigger);
    },
    onClose: () => bridge.send('command', { name: 'close' }),
    // „◈ Zentrale“: wie der Knopf der Statusleiste; die Ende-Anzeige bleibt stehen, das Cockpit schließt nicht.
    onCentral: () => bridge.send('central-open', {}),
  });

const sidebar = createSidebar(
  {
    workspace: byId('workspace'), sidebar: byId('sidebar'), handle: byId('sidebar-handle'), guide: byId('sidebar-guide'),
    tab: byId('sidebar-tab-agents'), waiting: byId('sidebar-waiting'), closeButton: byId('sidebar-close'),
    toggleButton: byId('sidebar-toggle'), panel: byId('sidebar-panel-agents'),
    filesTab: byId('sidebar-tab-files'), filesPanel: byId('sidebar-panel-files'),
    messagesTab: byId('sidebar-tab-messages'), messagesPanel: byId('sidebar-panel-messages'),
    artifactsTab: byId('sidebar-tab-artifacts'), artifactsPanel: byId('sidebar-panel-artifacts'),
    detail: byId('agent-detail'),
  },
  {
    // „Einklappen“ im Kopf der Leiste schließt auch die Detailansicht; der Fokus geht einmal in die aktive Ansicht
    // (mit der Eingabetaste erst nach dem Loslassen – vorher kein kurzer Fokus im Terminal).
    onClosed: trigger => {
      closeDetailKeepingFocus();
      // Menü an einer Zeile der jetzt verborgenen Leiste zu, ohne seine Fokusregel: den Fokus legt focusActiveView.
      fileMenu.closeIfDetached({ refocus: false });
      focusActiveView(trigger);
    },
    // Reiter „Nachrichten“: sidebar.js ruft beides erst, wenn das Panel sichtbar
    // ist – gezeigt zeichnet der Reiter das Gemerkte und läuft unten mit, verborgen merkt er nur.
    onSelect: id => {
      // Das Detail ist auf anderen Reitern display:none: Lage merken und wiederherstellen. Bei eingeklappter Schublade ist
      // auch das Panel „Agenten“ verborgen (Zuweisungen an scrollTop gingen verloren, sidebar.js): dann erst onOpened.
      detail.setShown(id === 'agents' && sidebar.isOpen());
      if (id === 'messages') messagesTab.shown();
      else messagesTab.hidden();
      // „gezeigt“ nur bei offener Schublade; bei geschlossener folgt onOpened.
      if (id === 'artifacts' && sidebar.isOpen()) artifactsTab.shown();
      else artifactsTab.hidden();
      if (artifactView) artifactView.reportBounds(); // anderer Reiter: Anzeige verborgen (Stufe B)
    },
    onOpened: id => {
      detail.setShown(id === 'agents'); // Leiste und Panel sichtbar: gemerkte Lage des Details wiederherstellen
      if (id === 'messages') messagesTab.shown();
      if (id === 'artifacts') artifactsTab.shown();
      if (artifactView) artifactView.reportBounds();
    },
    // Schublade zu: der Reiter „Artefakte“ gilt als verborgen; die Anzeige auch.
    onHidden: () => {
      // Das Detail ist mit der Schublade verborgen: gemerkte Lage statt Messung; onOpened zeigt es wieder.
      detail.setShown(false);
      artifactsTab.hidden();
      if (artifactView) artifactView.reportBounds();
    },
    overlays, // die Ziehlinie liegt beim Schmalerziehen über der Anzeige (Stufe B)
  });

// Schließt die Detailansicht, ohne den Fokus zu bewegen (Leiste über „Agenten“ in der Statusleiste eingeklappt; Esc in
// der Vorschau setzt den Fokus danach selbst).
let keepFocusOnDetailClose = false;
const sidebarElement = byId('sidebar');
const detail = createAgentDetail(byId('agent-detail'), {
  send: bridge.send,
  layout: 'drawer',
  // Schließen über „Liste“ oder Esc: die Kachelliste ist wieder da, der Fokus geht auf die Kachel dieses Agenten, fehlt
  // sie, auf den Reiter „Agenten“ – nie ins Terminal (die Detailansicht liegt nicht mehr darüber).
  onClose: (trigger, { id }) => {
    sidebar.setDetailOpen(false);
    tiles.setSelected(null);
    if (keepFocusOnDetailClose) return;
    if (!tiles.focusTile(id)) byId('sidebar-tab-agents').focus();
  },
  // Klick auf einen Pfad: derselbe Weg wie aus der
  // Seitenleiste. Zeigt er einen Reiter der Leiste, wechselt views.open dorthin (der Fokus liegt dann in der Vorschau, die
  // Detailansicht bleibt offen); Editor, abgedockte Datei oder Höchstzahl der Reiter (null, mit Hinweis): alles bleibt.
  onOpenFile: request => { openFromCockpit(request); },
  fileMenu, // Kontextmenü der Zeilen im Reiter „Dateien“
  markdown: createDetailMarkdownDom(window.markdownit, {
    prism: window.Prism ?? null,
    onLink: (info, ev) => detail.openLink(info, ev),
    log: text => bridge.log('warn', text),
  }),
  sessionRoot: () => sessionRoot,
});

// Der einzige Weg, die Detailansicht zu öffnen (Kachel, „Zum Agenten“ aus den Nachrichten): zuerst der Reiter „Agenten“ (sonst
// bliebe die Detailansicht verborgen), dann „Detail offen“ (Kachelliste weg), dann öffnen; der Fokus geht auf „Liste“, wenn er
// vorher in der Seitenleiste lag (auch durch den Reiterwechsel), sonst bleibt er, wo er ist.
function openDetail(id, options = {}) {
  // Fokusort zuerst ableiten: Reiterwechsel und Layoutänderung können activeElement verändern.
  const focus = sidebarElement.contains(document.activeElement);
  sidebar.selectTab('agents');
  sidebar.setDetailOpen(true);
  detail.open(id, { ...options, focus });
  tiles.setSelected(id);
}

const tiles = createAgentTiles(sidebar.panel, {
  send: bridge.send,
  onOpen: id => openDetail(id),
});

// Reiter „Dateien“: Workfiles der Sitzung und Ordnersuche. Esc im leeren Suchfeld gibt den Fokus in die
// aktive Ansicht – mit dem keydown als Auslöser, damit Wiederholung und Loslassen von Esc Claude nicht erreichen (focusAfter);
// eine offene Detailansicht schließt es nicht.
const filesTab = createFilesTab(sidebar.filesPanel, {
  send: bridge.send,
  onOpen: openFromCockpit,
  onEscape: ev => focusActiveView(ev), // eine offene Detailansicht ist auf diesem Reiter verborgen und bleibt offen
  // Die Zeile mit dem Fokus ist samt allen übrigen verschwunden (neuer files-Schnappschuss): auf den Reiter „Dateien“,
  // nie ins Nichts und nie ins Terminal.
  onFocusLost: () => byId('sidebar-tab-files').focus(),
  fileMenu, // Kontextmenü der Zeilen „In der Sitzung“ und „Im Ordner“
});

// Reiter „Nachrichten“: Zeitleiste aller Übergaben. „Zum Agenten“
// öffnet die Detailansicht wie ein Klick auf eine Kachel. Esc im leeren
// Filterfeld und eine verschwundene Liste wie im Reiter „Dateien“.
const messagesTab = createMessagesTab(sidebar.messagesPanel, {
  send: bridge.send,
  onOpenAgent: (id, entryId) => openDetail(id, { tab: 'messages', entryId }),
  onEscape: ev => focusActiveView(ev), // eine offene Detailansicht ist auf diesem Reiter verborgen und bleibt offen
  // Die Zeile mit dem Fokus und alle übrigen sind weg: auf den Reiter „Nachrichten“, nie ins Nichts oder ins Terminal.
  onFocusLost: () => byId('sidebar-tab-messages').focus(),
});

// Reiter „Artefakte“: Liste der Artefakte aus der Nachricht
// artifacts. Öffnen geht als open-link an den Host (UrlPolicy), das Kontextmenü #artifact-menu ist ein eigenes Menü mit
// „Öffnen“ und „Link kopieren“ (Fokus zurück wie beim Dateimenü über focusActiveView). Anzahl und Punkt meldet der Reiter an
// die Seitenleiste; verschwindet die Zeile mit dem Fokus, geht er auf den Reiter.
const artifactMenu = createContextMenu({
  id: 'artifact-menu',
  label: cockpitTexts.menus.artifact,
  canRestore: node => !terminalHost.contains(node),
  onClosed: focusActiveView,
  overlays,
});
const artifactsTab = createArtifactsTab(sidebar.artifactsPanel, {
  send: bridge.send,
  menu: artifactMenu,
  notice: text => bannerBar.notice(text),
  onEscape: ev => focusActiveView(ev),
  onFocusLost: () => byId('sidebar-tab-artifacts').focus(),
  onState: state => sidebar.artifacts(state),
  // Öffnen in der Anzeige aus der Liste oder dem Kontextmenü zeigt die Schublade sofort.
  onShow: () => artifactView.reveal(),
});

// Anzeige claude.ai: Kopf und Fläche im Reiter „Artefakte“; das native Fenster legt der Host über die Fläche.
// Verschwindet der Knopf mit dem Fokus nach „← Liste“, geht er in die Liste (Haltestelle), sonst auf den Reiter.
artifactView = createArtifactView(sidebar.artifactsPanel, {
  send: bridge.send,
  sidebar,
  overlays,
  doc: document,
  win: window,
  handle: byId('sidebar-handle'),
  onListFocus: () => {
    artifactsTab.focus();
    if (!sidebar.artifactsPanel.contains(document.activeElement)) byId('sidebar-tab-artifacts').focus();
  },
  // solange die Anzeige den Reiter belegt, gelten neue Einträge nicht als angesehen.
  onCover: covered => artifactsTab.setCovered(covered),
});

/** Einstellung artifacts.inApp (config oder Menü „⚙“): Liste, Knopf „Anzeigen“ der Hinweisleiste, Haken im Menü. */
function applyArtifactsInApp(on) {
  artifactsInApp = on === true;
  artifactsTab.setInApp(artifactsInApp);
  bannerBar.showArtifact(artifactsInApp);
}

/** Einstellung terminal.focusView (config oder Menü „⚙“): hier nur der Zustand und der Haken im Menü; die Ansicht selbst hängt sich später daran. */
function applyFocusView(on) {
  focusView = on === true;
}

/** Einstellung tasks.mcp (config oder Menü „⚙“): nur der Haken im Menü; die Wirkung hat der Host beim nächsten Start. */
function applyTasksMcp(on) {
  tasksMcp = on === true;
}

/** Einstellung stats.mcp (config oder Menü „⚙“): nur der Haken im Menü; die Wirkung hat der Host beim nächsten Start. */
function applyStatsMcp(on) {
  statsMcp = on === true;
}

// Dialog „Öffnen mit …“: kommt nur als Antwort auf eine Handlung des Nutzers (open-file,
// file:-Link) und nimmt dann den Fokus. Danach zurück auf das Element von vorher – außer es lag im Terminal: dann
// focusActiveView mit dem Auslöser (ist inzwischen ein Vorschau-Reiter aktiv, dorthin; mit Eingabe- oder Esc-Taste
// ins Terminal erst nach dem Loslassen, sonst gingen Wiederholung und Loslassen an Claude).
const editorChoice = createEditorChoice(byId('editor-choice'), {
  send: bridge.send,
  canRestore: node => !terminalHost.contains(node),
  onClosed: focusActiveView,
  overlays,
});

// Dialog „Cockpit schließen“: kommt vom Host, wenn der Nutzer das Fenster schließt, während
// Hintergrund-Sitzungen dieses Cockpits laufen (close-background); antwortet genau einmal mit close-background-chosen.
// Fokus danach wie bei „Öffnen mit …“; keine Taste daraus erreicht das Dokument oder Claude (außer Alt+F4).
const closeBackground = createCloseBackground(byId('close-background'), {
  send: bridge.send,
  canRestore: node => !terminalHost.contains(node),
  onClosed: focusActiveView,
  overlays,
});

// Update-Funktion: Der Host schickt update { … } (Stand der Funktion; ein offener Dialog zeichnet neu oder schließt)
// und update-show-dialog (Klick auf die Meldung). Der Dialog öffnet nur bei „bereit“; Fokus danach wie bei „Cockpit schließen“.
let updateView = null;
const updateDialog = createUpdateDialog(byId('update-dialog'), {
  send: bridge.send,
  canRestore: node => !terminalHost.contains(node),
  onClosed: focusActiveView,
  overlays,
});
// Eingabe-Ruhe: in der Phase „wartet“ meldet die Seite alle 5 s, ob die Eingabezeile leer ist und wann zuletzt
// getippt wurde. Nur beobachtend: der keydown-Lauscher (capture, passive) verändert nie eine Taste (Regel „alle Tasten an Claude“).
const updateIdle = createUpdateIdleReporter({
  send: bridge.send,
  now: () => Date.now(),
  readLock: () => (terminal ? screenLock(terminal.screenSnapshot()) : 'no-prompt-line'),
  hasPrompt: true,
  setTimer: (fn, ms) => setInterval(fn, ms),
  clearTimer: handle => clearInterval(handle),
});
document.addEventListener('keydown', () => updateIdle.noteInput(), { capture: true, passive: true });

/**
 * Öffnen aus dem Cockpit (Seitenleiste, Ordnersuche, preview-show): wie openPath; „in der Sitzung geändert“ gilt auch,
 * wenn der letzte files-Schnappschuss Änderungen der Datei kennt.
 * @returns {'preview' | 'changes' | 'editor' | 'detached' | null} wie openPath
 */
function openFromCockpit(request) {
  if (!request || typeof request.path !== 'string') return null;
  return openPath({ ...request, changedInSession: request.changedInSession === true || filesTab.hasChanges(request.path) });
}

// Git-Anzeige: Knopf in der Statusleiste und Liste #git-panel. Erst öffnen, dann die Liste
// schließen: öffnet sich ein Reiter, hat die Vorschau den Fokus schon (die Liste schließt dann von selbst); bei Editor
// oder Höchstzahl der Reiter gibt close(trigger) den Fokus zurück – war er vorher im Terminal, über focusActiveView mit
// dem Auslöser (mit der Eingabetaste ins Terminal erst nach dem Loslassen).
const gitStatus = createGitStatus({ button: byId('status-git'), panel: byId('git-panel') }, {
  send: bridge.send,
  // Ist die Datei abgedockt (Rückgabe 'detached'), geht nur preview-reveal an den Host und die Liste bleibt offen wie beim
  // Editor: close(trigger) gäbe den Fokus aus der Liste über focusActiveView ins Terminal zurück (ESC [ I, ESC [ O an Claude).
  onOpen: (request, trigger) => closeGitListAfter(openFromCockpit(request), trigger),
  onDiff: (path, trigger) => closeGitListAfter(openPath({ path, line: 1, query: null, view: 'changes', diffSource: 'head' }), trigger),
  canRestore: node => !terminalHost.contains(node),
  onClosed: focusActiveView,
  fileMenu, // Kontextmenü der Zeilen; Druck und Fokus im Menü gelten als „in der Liste“
  overlays,
});

// ---------- Erste Anleitung ----------

// Hinweis „Claude Code im Terminal“ in der Reiterleiste, Angebot „Neu hier?“ in der Statusleiste, die drei Knopf-Blasen über der
// Statusleiste. Nichts liegt über dem Terminal, nichts nimmt ihm den Fokus (keepFocus); eine Taste oder ein Einfügen im Terminal
// blendet nur eine offene Blase aus – die Taste ist da schon an Claude gegangen. Den Ablauf entscheidet
// guide-cockpit.js (rein); hier stehen nur die Verdrahtung und die Aktionen.
let guideFlow = COCKPIT_GUIDE_START;
let settingsMenu = null; // der Rückgabewert von createSettingsMenu (isOpen)
let guideRequestedState = false; // nach dem Einschalten fragt die Seite einmal den frischen Stand
const guideLive = byId('guide-live');
const guide = createGuide({
  doc: document, win: 'cockpit', send: bridge.send, host: byId('guide-host'), keepFocus: true,
  // Menüs der Statusleiste verdecken die Ziele der Blasen: ⚙, Modellwahl, Diktat-Menü und der Dialog „Anleitung“.
  isCovered: () => (settingsMenu !== null && settingsMenu.isOpen()) || !byId('model-picker').hidden || !byId('voice-menu').hidden
    || guideDialog.isOpen(),
  isActive: () => document.visibilityState !== 'hidden',
  fallbackFocus: () => focusActiveView(),
  announce: text => {
    guideLive.textContent = '';
    guideLive.textContent = text;
  },
  // Leistenhinweise, die der Dialog „Anleitung“ oder das Angebot über guide.trigger anfordert (nach frischem Stand des Hosts).
  triggerChip: id => guideStep(id === 'cockpit.terminal' ? { type: 'force-terminal' } : { type: 'granted', ok: true }),
});
const guideDialog = createGuideDialog({
  doc: document, send: bridge.send, guide, win: 'cockpit',
  onResetAll: () => guideStep({ type: 'reset' }),
});

function guideStep(event) {
  const result = cockpitGuideStep(guideFlow, event);
  guideFlow = result.flow;
  for (const action of result.actions) runGuideAction(action);
}

/** Nimmt einen Hinweis weg; lag der Fokus darauf (Tastatur), geht er in die aktive Ansicht zurück. */
function removeGuideChip(id, slotId) {
  const slot = byId(slotId);
  const hadFocus = slot.contains(document.activeElement);
  guide.clearChip(id);
  if (id === 'cockpit.terminal') slot.hidden = true;
  if (hadFocus) focusActiveView();
}

function runGuideAction(action) {
  if (action === 'show-terminal-chip') {
    const slot = byId('guide-term');
    slot.hidden = false;
    guide.chip('cockpit.terminal', { slot, onAction: () => guideStep({ type: 'answer', id: 'terminal-ok' }) });
    guide.relayout();
  } else if (action === 'hide-terminal-chip') {
    removeGuideChip('cockpit.terminal', 'guide-term');
  } else if (action === 'request-offer') {
    guide.trigger('cockpit.offer');
  } else if (action === 'hide-offer') {
    removeGuideChip('cockpit.offer', 'guide-offer');
  } else if (action === 'start-series') {
    guide.startSeries({ force: true });
  } else if (action === 'start-series-force') {
    guide.startSeries({ force: true, all: true });
  } else if (action === 'hide-bubble-soft') {
    guide.hideSoft();
  } else if (action && Array.isArray(action.seen)) {
    const items = action.seen.map(id => ({ id, v: hintById(id)?.v })).filter(item => Number.isInteger(item.v));
    if (items.length > 0) bridge.send('guide-seen', { items, release: false });
  } else if (action && (action.offer === 'shown' || action.offer === 'accepted')) {
    bridge.send('guide-offer', { action: action.offer, v: hintById('cockpit.offer').v });
  } else if (action && action.show === 'offer') {
    guide.chip('cockpit.offer', {
      slot: byId('guide-offer'),
      again: action.again === true,
      onAction: what => guideStep({ type: 'answer', id: what === 'show' ? 'offer-show' : 'offer-no' }),
    });
  }
}

/** Empfänger für Eingaben im Terminal (onUserInput): nur eine offene Blase verschwindet, ungemerkt; die Taste ging schon an Claude. */
function onGuideTerminalInput(kind) {
  if (!guide.isOpen()) return;
  guideStep({ type: 'bubble', open: true });
  guideStep({ type: 'user-input', kind });
}

/** Neuer Start von Claude in diesem Fenster: Hooks, erste Ausgabe und „arbeitet“ zählen neu; Gemerktes und Angebot bleiben. */
function restartGuide() {
  guideFlow = { ...guideFlow, hooks: 'pending', firstOutput: false, working: false };
}

const relayoutGuide = () => guide.relayout();

function onGuideConfig(message) {
  if (!message || typeof message.guide !== 'object' || message.guide === null) return;
  const on = message.guide.enabled === true;
  guide.setEnabled(on);
  guideStep({ type: 'state', enabled: on });
  if (on && !guideRequestedState) {
    guideRequestedState = true;
    bridge.send('guide-request', { known: knownItems() });
  } else if (!on) {
    guideRequestedState = false;
  }
  relayoutGuide();
}
// Der Stand des Hosts: erst der Ablauf, dann die Blase (ihre Anfrage löst sich innerhalb von setState, triggerChip sieht den neuen Stand).
bridge.on('guide-state', message => {
  const state = message && typeof message === 'object' ? message : null;
  guideStep({ type: 'state', state });
  guide.setState(state);
  guideDialog.refresh(); // frischer Stand im offenen Dialog
  if (guideFlow.offerRequested) guideStep({ type: 'granted', ok: false }); // die Anfrage fand nichts zu zeigen
  relayoutGuide();
});
bridge.on('session-state', message => {
  guideStep({ type: 'session', hooks: message ? message.hooks : undefined, notReady: message ? message.notReady : undefined });
  relayoutGuide(); // Knöpfe der Statusleiste erscheinen und verschwinden mit dem Zustand
});
for (const type of ['agent-window', 'frame-state', 'archive-window', 'archive-alert', 'tasks-window', 'tasks-dot']) bridge.on(type, relayoutGuide);

// Einstellungsmenü „⚙“: eigenes Menü #settings-menu am Ende
// von body, Fokus zurück wie beim Kontextmenü der Dateizeilen (mit der Maus geöffnet über focusActiveView ins Terminal,
// mit einer Taste erst nach dem Loslassen; mit der Tastatur auf „⚙“). Eine Farbwahl gilt sofort in der Seite
// (page.setTheme), dann geht set-theme an den Host; dessen config bestätigt sie (Empfänger unten).
settingsMenu = createSettingsMenu({
  button: byId('status-settings'),
  menu: createContextMenu({
    id: 'settings-menu',
    label: statusBarTexts.titles.settings,
    canRestore: node => !terminalHost.contains(node),
    onClosed: focusActiveView,
    overlays,
  }),
  send: bridge.send,
  getTheme: page.theme,
  setTheme: page.setTheme,
  // Anzeige claude.ai (Stufe B): Haken nach config bzw. der letzten Wahl; die Wahl gilt in der Seite sofort.
  getArtifactsInApp: () => artifactsInApp,
  setArtifactsInApp: applyArtifactsInApp,
  // Aufgaben für Claude: Haken nach config.sidebar.tasksMcp bzw. der letzten Wahl.
  getTasksMcp: () => tasksMcp,
  setTasksMcp: applyTasksMcp,
  // Statistik für Claude: Haken nach config.sidebar.statsMcp bzw. der letzten Wahl.
  getStatsMcp: () => statsMcp,
  setStatsMcp: applyStatsMcp,
  // Terminal-Aussehen: Haken nach config.terminal bzw. der letzten Wahl; die Wahl gilt sofort.
  getTermScheme: page.termScheme,
  setTermScheme: page.setTermScheme,
  getFocusView: () => focusView,
  setFocusView: applyFocusView,
  // Erste Anleitung: ⚙ → „Anleitung …“ öffnet den Dialog (nur auf eine Handlung des Nutzers).
  onGuide: () => guideDialog.open(),
  // Update-Funktion: Gruppe „Updates“ nach der letzten Nachricht update; „ansehen“ öffnet den Dialog (nur auf Handlung).
  getUpdate: () => updateView,
  onUpdateShow: () => updateDialog.open(updateView, byId('status-settings')),
});

function closeDetailKeepingFocus() {
  keepFocusOnDetailClose = true;
  try {
    detail.close();
  } finally {
    keepFocusOnDetailClose = false;
  }
}

// „Agenten“ in der Statusleiste: sidebar.js hat die Leiste schon umgeschaltet (sein Empfänger steht vorher).
byId('sidebar-toggle').addEventListener('click', () => {
  relayoutGuide();
  if (sidebar.isOpen() || detail.currentId() === null) return;
  closeDetailKeepingFocus();
});

// Esc mit Fokus in der Seitenleiste schließt die Detailansicht (kein Kürzel am Dokument; Regel in agent-detail.js) – nur auf dem
// Reiter „Agenten“, wo sie zu sehen ist; auf einem anderen Reiter bleibt die verborgene Detailansicht offen.
byId('sidebar').addEventListener('keydown', ev => {
  if (sidebar.currentTab() === 'agents') detail.escape(ev);
});

function focusTerminal() {
  if (terminal) terminal.focus();
}

// Diktat-Knopf: entsteht nach dem Schalter; dessen Sperre fragt ihn erst, wenn es ihn gibt.
let voiceButton = null;
// Sitzungswechsel: entsteht nach dem Diktat-Knopf; Schalter und Diktat-Knopf fragen ihn erst, wenn es ihn gibt.
let sessionSwitch = null;

// Schalter für Modell und Effort: Statusleiste und Auswahl; die Folge läuft über die Terminal-API. Er tippt nicht,
// solange der Diktat-Knopf die Leertaste hält (otherRunning), und umgekehrt (switchRunning unten).
const modelSwitch = createModelSwitch(
  { button: byId('status-model'), hooks: byId('status-hooks'), picker: byId('model-picker'), reason: byId('model-picker-reason') },
  {
    getTerminal: () => terminal,
    bridge,
    showBanner: (level, text) => bannerBar.show(level, text),
    focusTerminal: focusActiveView,
    now: () => Date.now(),
    schedule: (fn, ms) => setTimeout(fn, ms),
    cancel: id => clearTimeout(id),
    overlays,
    otherRunning: () => voiceButton !== null && voiceButton.isRunning(),
    sessionSwitchRunning: () => sessionSwitch !== null && sessionSwitch.isRunning(),
  });

// Diktat-Knopf „🎤 ▾“: hält über die Terminal-API (holdKey) eine Leertaste
// für Claudes eigenes Diktat; das Menü schickt voice-button-mode und tippt auf Wunsch /voice hold. Takt über performance.now
// (stetig, unabhängig von Uhrumstellungen).
voiceButton = createVoiceButton(
  { button: byId('status-voice'), menuButton: byId('status-voice-menu'), menu: byId('voice-menu'), reason: byId('voice-menu-reason') },
  {
    getTerminal: () => terminal,
    bridge,
    showBanner: (level, text) => bannerBar.show(level, text),
    focusTerminal: focusActiveView,
    switchRunning: () => modelSwitch.isRunning(),
    sessionSwitchRunning: () => sessionSwitch !== null && sessionSwitch.isRunning(),
    now: () => performance.now(),
    schedule: (fn, ms) => setTimeout(fn, ms),
    cancel: id => clearTimeout(id),
    overlays,
  });

// Sitzungswechsel „Knopf, Popup, Streifen“: tippt `/clear` und den Folge-Prompt nur auf
// Anweisung des Hosts (session-switch-run) und nur über die Folge der Seite; Zeit in Unix-Millisekunden (Countdown des Hosts).
sessionSwitch = createSessionSwitch({
  button: byId('status-switch'),
  popup: byId('session-switch-popup'),
  strip: byId('session-switch-strip'),
  getTerminal: () => terminal,
  bridge,
  texts: sessionSwitchTexts,
  now: () => Date.now(),
  setInterval: (fn, ms) => setInterval(fn, ms),
  clearInterval: id => clearInterval(id),
  otherRunning: () => modelSwitch.isRunning() || voiceButton.isRunning(),
  focusTerminal: focusActiveView,
  isHidden: () => document.visibilityState === 'hidden',
  overlays,
});
bridge.on('session-switch', message => sessionSwitch.applyState(message));
bridge.on('session-switch-run', message => sessionSwitch.applyRun(message));

/**
 * Liegt der Fokus auf einem Bedienelement des Cockpits (nicht im Terminal, nicht „nirgends“: body, entfernt oder
 * ausgeblendet)? Auf Schaltflächen landet er seit 2a-F11 nur noch über die Tastatur oder in den Ausnahmen.
 */
function focusOnCockpitControl() {
  if (focusIsNowhere(document)) return false;
  return !(terminal && terminal.element && terminal.element.contains(document.activeElement));
}

// Mausklick auf eine Schaltfläche: kein Fokuswechsel; lag der Fokus danach im Nichts, in die aktive Ansicht
// (Terminal oder Vorschau-Reiter; pointer-focus.js).
// Ein Klick auf einen Balken bei abgedocktem Reiter (usage-undock, nichts öffnet sich) lässt den Fokus, wo er ist: ins Terminal
// bekäme Claude ESC [ I und ESC [ O. Der Merker gilt nur für diesen einen Klick (keepFocusOnce).
let skipFocusRestore = false;
function keepFocusOnce() {
  skipFocusRestore = true;
  setTimeout(() => { skipFocusRestore = false; }, 0);
}
installPointerFocusGuard(document, { onFocusLost: () => {
  if (skipFocusRestore) return;
  focusActiveView();
} });

// ---------- Start-Handschlag ----------

const startup = createStartup({
  build(session, config) {
    try {
      terminal = createTerminal(terminalHost, config, bridge, session.osBuild, () => keymap, { getArtifactsInApp: () => artifactsInApp });
      searchBar = createSearchBar(
        {
          bar: byId('search-bar'), input: byId('search-input'), count: byId('search-count'),
          previous: byId('search-previous'), next: byId('search-next'), close: byId('search-close'),
          toggle: byId('search-open'),
        },
        terminal.search,
        { onClosed: trigger => { if (!closingSearchForTab) focusActiveView(trigger); } });
      terminal.onOutput(noteBuffer); // alternativer Puffer = Claudes Vollbild
      terminal.onUserInput(() => updateIdle.noteInput()); // Eingabe-Ruhe (nur die Zeit merken)
      terminal.onUserInput(onGuideTerminalInput); // Erste Anleitung: nur eine offene Blase verschwindet, ungemerkt
      terminal.start(); // fit(), dann ready mit der Größe
      terminal.focus();
    } catch (err) {
      // Kein zweiter Versuch (startup.js); den Fehler selbst protokolliert die Bridge.
      bannerBar.show('error', cockpitTexts.messages.terminalFailed);
      throw err;
    }
  },
  applyConfig(config) {
    terminal.applyConfig(config);
  },
  write(data) {
    terminal.write(data);
  },
  dropped(chars) {
    bridge.log('warn', `Ausgabe vor dem Aufbau des Terminals gekürzt: ${chars} Zeichen verworfen.`);
  },
});

bridge.on('session', message => {
  statusBar.update(message.info);
  startup.session(message.info);
});

bridge.on('config', message => {
  // Zuerst: Scheitert der Bau des Terminals (startup.config), gilt die Seitenleiste trotzdem.
  sidebar.applyConfig(message.sidebar ?? SIDEBAR_DEFAULTS);
  applyTasksMcp(message.sidebar?.tasksMcp); // Haken „Aufgaben für Claude freigeben (MCP)“
  applyStatsMcp(message.sidebar?.statsMcp); // Haken „Statistik für Claude freigeben (MCP)“
  tiles.applyConfig(message.agents);
  const config = message.terminal || {};
  page.setTheme(config.theme); // vor dem Bau: das Terminal liest seine Farben beim Anlegen
  page.setTermScheme(config.colorScheme); // ebenso das Schema (fehlt → werkbank)
  applyFocusView(config.focusView); // Haken „Fokus-Ansicht“ im Menü ⚙
  focusViewHintAllowed = config.focusViewHint === true;
  if (sessionFocusView === null) sessionFocusView = focusView; // erster Handschlag = Wert beim Start dieser Sitzung
  startup.config(config);
  evaluateFocusHint();
});
// agents.markdown: eigener Empfänger nach dem ersten – ein Wechsel zeichnet die Texte der
// Detailansicht neu; ein Fehler dabei hält Seitenleiste, Farbschema und den Bau des Terminals nicht auf (bridge.js).
bridge.on('config', message => detail.applyConfig(message.agents));
// Anzeige claude.ai: config.sidebar.artifactsInApp (fehlt = aus); eigener, dritter Empfänger.
bridge.on('config', message => applyArtifactsInApp(message?.sidebar?.artifactsInApp === true));
// Diktat-Knopf: config.voice.buttonMode (fehlt oder unbekannt = Halten); vierter Empfänger.
bridge.on('config', message => voiceButton.applyConfig(message?.voice));
bridge.on('config', message => artifactsTab.setPrefs({ sort: message?.sidebar?.artifactsProjectSort, open: message?.sidebar?.artifactsProjectOpen }));
// Erste Anleitung: config.guide.enabled schaltet die Hinweise; sechster Empfänger, unabhängig vom Bau des Terminals.
bridge.on('config', onGuideConfig);

bridge.on('output', message => {
  if (termOf(message) !== MAIN_TERM || typeof message.data !== 'string') return;
  startup.output(message.data);
  noteFirstOutput();
  if (!guideFlow.firstOutput) guideStep({ type: 'first-output' }); // Erste Anleitung: ohne Hooks kommt der Hinweis damit
  evaluateFocusHint(); // das Angebot erscheint mit der ersten Ausgabe
});

bridge.on('exit', message => {
  if (termOf(message) !== MAIN_TERM) return;
  exitPanel.show(message.code, message.hint);
  modelSwitch.claudeExited();
  voiceButton.claudeExited();
});

bridge.on('banner', message => bannerBar.show(message.level, message.text, message.scope, message.showArtifact, message.actions));
bridge.on('banner-clear', message => bannerBar.clearScope(message.scope));   // Leisten „wartet“ und „fertig“

bridge.on('agents', message => {
  sidebar.agents(message.snapshot);
  // Ein neuer Agent wählt den Reiter „Agenten“: ein Menü an einer Zeile im Reiter „Dateien“ geht zu.
  fileMenu.closeIfDetached();
});
bridge.on('agents', message => tiles.update(message.snapshot));
// Satz im Endbereich nach /bg: eigener Empfänger; der Tracker meldet die Kurzkennung in movedTo.
bridge.on('agents', message => exitPanel.setMovedTo(message?.snapshot?.background?.movedTo ?? null));
// Team-Rahmen und Aufgaben: eigener Empfänger, flach { teams, sessionTasks, version }.
bridge.on('team', message => tiles.teams(message));
// Reiter „Nachrichten“: eigene Empfänger. agents gibt den Schnappschuss (Arten,
// bekannte Agenten, Läufe; der erste ist der Handschlag für messages-request); messages flach { items, dropped, version }.
bridge.on('agents', message => messagesTab.agents(message.snapshot));
bridge.on('messages', message => messagesTab.update(message));
// Reiter „Artefakte“: der erste ist der Handschlag, danach jede Änderung (höchstens 4 je Sekunde).
bridge.on('artifacts', message => artifactsTab.update(message?.snapshot ?? null));
// „Ganzes Projekt“: Einträge des Verzeichnisses (entries null = unverändert), Lesestand und Fortschritt.
bridge.on('artifacts-project', message => artifactsTab.updateProject(message));
// Anzeige claude.ai: Zustand des Hosts (nie die Adresse) und Umschalt+F6 aus der Anzeige.
bridge.on('artifact-view', message => artifactView.update(message));
bridge.on('artifact-view-focus', message => {
  if (message?.target === 'back') artifactView.focusBack();
  // Link auf das schon offene Artefakt (Fix „Mehrfachklick“): zeigen und es dort sagen, wo der Klick war; der Fokus bleibt.
  if (message?.target === 'reveal' && artifactView.revealAgain()) bannerBar.notice(VIEW_TEXT.alreadyOpen);
});

bridge.on('attention', message => sidebar.attention(message));

// Balken „Woche“ und „Kontext“ rechts in der Reiterleiste: Werte aus der
// Nachricht usage; sie holen nie den Fokus. Ein Klick öffnet den Reiter „Nutzung“: „Woche“ am Anfang, „Kontext“
// beim Kontext-Abschnitt.
const usageBars = createUsageBars(byId('usage-bars'), {
  bar: viewTabsBar, // misst den Platz: reicht er nicht, bleiben nur die Zahlen (Reiter gehen vor)
  onOpen: target => {
    // bei abgedocktem Reiter öffnet nichts; der Fokus darf nicht ins Terminal.
    if (views.usageDetached) keepFocusOnce();
    views.openUsage(target);
  },
});
usageBars.update(null, Date.now()); // vor dem ersten Wert: „Woche –“ und „Kontext –“ mit dem Hinweis des Hosts, sobald er kommt
bridge.on('usage', message => usageBars.update(message?.bars ?? null, Date.now()));
bridge.on('usage', message => usageView.setBars(message?.bars ?? null));
bridge.on('usage-report', message => usageView.update(message?.report ?? null, message?.backfilling === true));
// Nutzung in einem eigenen Fenster: usage-docked-out (auch im Handschlag, solange das Fenster offen
// ist) → „abgedockt“, Reiter ohne usage-close zu; usage-window-closed (✕ im Fenster) → nicht mehr abgedockt, der Reiter bleibt
// zu; usage-docked-in { section } → nicht mehr abgedockt, der Reiter öffnet beim Abschnitt (sein usage-open übergibt das Lesen).
bridge.on('usage-docked-out', () => views.usageDockedOut());
bridge.on('usage-window-closed', () => views.usageWindowClosed());
bridge.on('usage-docked-in', message => views.usageDockedIn(message?.section === 'context' ? 'context' : 'top'));

bridge.on('session-state', message => modelSwitch.setSessionState(message));
// Diktat-Knopf: Sperre und Sichtbarkeit; „nicht bereit“ mitten in einer Aufnahme beendet sie (eigener Empfänger).
bridge.on('session-state', message => voiceButton.setSessionState(message));
// Ohne Cockpit-Hooks gibt es keine Agenten: Der Knopf „Agentenfenster“ ist gesperrt, bis hooks ≠ off kommt.
bridge.on('session-state', message => statusBar.setAgentWindow({ available: !!message && message.hooks !== 'off' }));
// Agentenfenster offen oder zu: Knopf gedrückt, Reiter „Agenten“ verkleinert, Leiste klappt nicht von selbst auf.
bridge.on('agent-window', message => {
  const open = !!message && message.open === true;
  statusBar.setAgentWindow({ open });
  tiles.setAgentWindowOpen(open);
  sidebar.setAgentWindowOpen(open);
});

// Lage des Cockpits im Rahmen der Zentrale: Knopf „⇱ Lösen“ bzw. „⇤ In den
// Rahmen“ oder keiner.
bridge.on('frame-state', message => statusBar.setFrame({ frame: message ? message.frame : null, central: !!message && message.central === true }));

// Archivfenster offen oder zu (Host: archive-window { open }): Knopf gedrückt.
bridge.on('archive-window', message => statusBar.setArchive({ open: !!message && message.open === true }));

// Warnsymbol am Knopf „Archiv“: room oder space, sonst keins; der Host schickt den letzten Grund auch beim Handschlag.
bridge.on('archive-alert', message => statusBar.setArchive({ alert: message && typeof message.reason === 'string' ? message.reason : null }));

// Fenster „Aufgaben“ offen oder zu (Host: tasks-window { open }) und Punkt für ungesehene Läufe und Aufgaben „bitte prüfen“.
bridge.on('tasks-window', message => statusBar.setTasks({ open: !!message && message.open === true }));
bridge.on('tasks-dot', message => statusBar.setTasksDot(message ? message.count : 0, message ? message.review : 0));

bridge.on('agent-detail', message => detail.update(message));

// Reiterleiste und Vorschau: eigene Empfänger, damit ein Fehler hier Seitenleiste und
// Schalter nicht aufhält (bridge.js).
bridge.on('files', message => {
  const files = message && message.snapshot && Array.isArray(message.snapshot.files) ? message.snapshot.files : [];
  workfileIndex = new Map(files.filter(entry => entry && typeof entry.path === 'string').map(entry => [pathKey(entry.path), entry]));
  const root = message && message.snapshot ? message.snapshot.root : null;
  sessionRoot = typeof root === 'string' && root !== '' ? root : null;
  pane.syncWorkfiles(workfileIndex);
});

// Der Host meldet den geprüften Pfad; weicht sein Schlüssel ab (aufgelöster 8.3-Kurzname), übernimmt der Reiter ihn
// (view-tabs.js setPath; sonst bleibt es bei zwei Reitern für dieselbe Datei – Bekannte Grenze).
bridge.on('preview', message => {
  if (message && message.state === 'ok' && typeof message.path === 'string') views.setPath(message.tab, message.path);
  pane.update(message);
});

bridge.on('file-changes', message => pane.setChanges(message));

// Reiter „Dateien“: Workfiles und Treffer der Ordnersuche (eigene Empfänger, wie oben).
bridge.on('files', message => filesTab.update(message ? message.snapshot : null));
bridge.on('search-results', message => filesTab.results(message));

// „Öffnen mit …“: der Dialog antwortet genau einmal je Anfrage mit editor-chosen.
bridge.on('editor-choice', message => editorChoice.show(message));
bridge.on('close-background', message => closeBackground.show(message));
bridge.on('update', message => {
  updateView = message && typeof message === 'object' ? message : null;
  statusBar.setUpdate(updateView);
  updateDialog.update(updateView);
  updateIdle.setView(updateView);
});
bridge.on('update-show-dialog', () => updateDialog.open(updateView, byId('status-update')));

// Git-Anzeige: Knopf und Liste, dazu die Quelle „Gegen HEAD“ der Vorschau (neue version → neu anfordern);
// git-diff → Darstellung aus headDiffView für den Reiter dieses Pfads (eine Antwort für einen anderen Pfad findet keinen).
bridge.on('git', message => gitStatus.update(message ? message.snapshot : null));
bridge.on('git', message => pane.setGitState(message ? message.snapshot : null));
bridge.on('git-diff', message => {
  if (message && typeof message.path === 'string') pane.setDiff(message.path, 'head', headDiffView(message, { gitKind: pane.gitKindOf(message.path) }));
});

// Bild einer Markdown-Vorschau: Blob-URL in der Seite, nur für offene Reiter (preview-pane.js).
bridge.on('preview-image', message => pane.setImage(message));

bridge.on('link-check-result', message => { if (terminal) terminal.receiveLinkCheck(message); });

bridge.on('preview-show', message => {
  if (message && typeof message.path === 'string') {
    openFromCockpit({ path: message.path, line: message.line, query: message.query, anchor: message.anchor });
  }
});

// Vorschaufenster: Was abgedockt ist, sagt der Host (Handschlag und jede
// Änderung); die Leiste löst einen Reiter erst, wenn er hier steht, und übernimmt nach dem Neuladen die abgedockten.
bridge.on('preview-windows', m => views.syncDetached(m && Array.isArray(m.tabs) ? m.tabs : []));

// Angedockt: der Reiter kommt rechts hinter die angedockten, aktiv mit Fokus in der Vorschau. Die Detailansicht bleibt offen.
bridge.on('preview-docked', m => {
  if (m && typeof m.tab === 'string' && typeof m.path === 'string') {
    views.attach(m.tab, requestFromState(m.path, m.kind, m.state));
  }
});

bridge.on('attention', message => {
  waiting = message && Number.isFinite(message.waiting) ? message.waiting : 0;
  renderTerminalBadge();
});

bridge.on('session-state', message => {
  turns = message ? message.turns : undefined;
  turnsSeen = seenTurns(turnsSeen, turns, !views.previewActive);
  renderTerminalBadge();
});

// Fenster aktiviert: Fokus in die aktive Ansicht, außer er liegt auf einem Bedienelement (2a-F11). Ausnahme: Hat ein Fensterwechsel das Warten auf das Loslassen abgebrochen und liegt der Fokus
// noch auf dem Reiter „Terminal“, wohin das Warten ihn gelegt hat (parkedByRelease), geht er in die aktive Ansicht.
bridge.on('focus', () => {
  if (views.parkedByRelease || !focusOnCockpitControl()) focusActiveView();
  pane.refreshHead(); // „Gegen HEAD“ nach einer Änderung im eigenen Editor
});

bridge.on('keymap', message => {
  keymap = message;
});

// Antwort auf paste-request bzw. drop-files: Text einfügen, nur Bild → Alt+V an Claude.
bridge.on('paste', message => {
  if (termOf(message) === MAIN_TERM && terminal) terminal.pasteFromHost(message);
});

// ---------- Ablegen (Drag & Drop) ----------

// Dateien aus dem Explorer gehen als additionalObjects an den Host (er liest CoreWebView2File.Path und schickt die
// Pfade wie Windows Terminal formatiert als „paste“ zurück); reiner Text wird direkt eingefügt. Am Dokument, damit
// eine Datei auch neben dem Terminal keine Navigation auslöst (file-drop.js). Angenommen wird nur über dem Terminal.
installFileDrop(document, terminalDropHandlers({
  terminalHost,
  getTerminal: () => terminal,
  webview,
  term: MAIN_TERM,
}));

// ---------- Eingaben außerhalb des Terminals ----------

// Strg+Mausrad außerhalb des Terminals ändert die Schriftgröße: eine Stufe je Rastung,
// kleine Werte von Touchpads werden gesammelt (wheelZoomStep).
let wheelRest = 0;
document.addEventListener('wheel', ev => {
  if (!ev.ctrlKey || !terminal) return;
  if (terminal.element && terminal.element.contains(ev.target)) return; // über dem Terminal: xterm.js
  if (previewLayer.contains(ev.target) || usageLayer.contains(ev.target)) return;
  ev.preventDefault();
  const { step, rest } = wheelZoomStep(wheelRest, ev.deltaY, ev.deltaMode);
  wheelRest = rest;
  if (step !== 0) terminal.setFontSize(stepFontSize(terminal.fontSize, -step));
}, { passive: false });

// Cockpit-Kürzel (cockpit-keys.js): Alt+F4 schließt das Fenster überall, auch mit Fokus im Terminal. F12 nur
// außerhalb des Terminals: öffnet die Entwicklerwerkzeuge, wenn devTools an ist (prüft der Host); mit Fokus im Terminal
// geht F12 an Claude. Kein stopPropagation: Andere Empfänger (Suchleiste) sehen die Taste weiter.
// Reiter und Vorschau nur mit Fokus in Vorschau oder Reiterleiste und nur, wenn kein anderer
// Empfänger die Taste schon genommen hat (defaultPrevented: Esc der Schublade, der Suchleiste, der Leiste selbst):
// Strg+Tab/Strg+Bild↓ und Strg+Umschalt+Tab/Strg+Bild↑ wechseln (in der Leiste bleibt der Fokus dort, tabFocus),
// Strg+W schließt, Strg+F sucht im Reiter, Esc nach previewEscapeStep. Brächte die Taste den Fokus ins Terminal (Strg+Tab
// bis „Terminal“, Strg+W auf dem letzten Reiter, Esc, Schublade zu bei aktivem „Terminal“), geht er zuerst auf den
// Reiter „Terminal“ und erst nach dem Loslassen aller Tasten ins Terminal: Wiederholungen und Loslassen erreichen Claude nicht. Tasten aus dem Rahmen der Markdown-Vorschau kommen
// über onKey der Vorschau mit previewFocused und inPreview true (Esc schließt so auch dort zuerst die Suche im
// Reiter). Strg+Umschalt+F öffnet überall außerhalb des Terminals die Ordnersuche: Seitenleiste auf, Reiter
// „Dateien“, Fokus ins Suchfeld „Im Ordner“ (kein Fokus ins Terminal, darum ohne Warten auf das Loslassen).
/**
 * @param {KeyboardEvent} ev
 * @param {{ inTerminal: boolean, previewFocused: boolean, inPreview?: boolean }} where inPreview: die Taste kam aus
 *        der Vorschau selbst (nicht aus der Reiterleiste); Standard nach dem Ziel, der Rahmen setzt es ausdrücklich
 *        (sein Dokument liegt nicht unter #preview-layer)
 * @returns {boolean} true = Cockpit-Kürzel ausgeführt
 */
function handleCockpitKey(ev, { inTerminal, previewFocused, inPreview = previewLayer.contains(ev.target) }) {
  const action = cockpitKeyAction(ev, inTerminal, { previewActive: views.previewActive, previewFocused });
  if (action === null) return false;
  if (action === 'close' || action === 'devtools') {
    ev.preventDefault();
    bridge.send('command', { name: action });
    return true;
  }
  if (ev.defaultPrevented) return false;
  ev.preventDefault();
  const focus = tabFocus(viewTabsBar.contains(ev.target));
  switch (action) {
    case 'tab-next': views.next({ focus, key: ev }); break;
    case 'tab-prev': views.prev({ focus, key: ev }); break;
    case 'tab-close': views.closeActive({ focus: 'release', key: ev }); break;
    case 'preview-find':
      // Strg+F im Reiter „Nutzung“ geht in dessen Suchfeld (es filtert alle Listen), sonst in die Suche der Vorschau.
      if (views.activeId === USAGE_TAB) usageView.focusSearch();
      else pane.openFind();
      break;
    case 'folder-search':
      sidebar.open();
      sidebar.selectTab('files');
      filesTab.focusSearch();
      break;
    case 'preview-escape':
      // Reihenfolge: Suche im Reiter (auch mit Fokus im Inhalt) → Terminal. Ein offenes Detail bleibt
      // offen.
      switch (previewEscapeStep({ findOpen: inPreview && pane.findOpen() })) {
        case 'find':
          pane.closeFind();
          break;
        default:
          views.showTerminal({ focus: 'release', key: ev });
          break;
      }
      break;
    default: break;
  }
  return true;
}

document.addEventListener('keydown', ev => {
  const inTerminal = !!(terminal && terminal.element && terminal.element.contains(ev.target));
  const previewFocused = previewLayer.contains(ev.target) || usageLayer.contains(ev.target) || viewTabsBar.contains(ev.target);
  handleCockpitKey(ev, { inTerminal, previewFocused });
});

// Ein Klick ins Terminal, in die Vorschau oder in die Nutzung schließt die Detailansicht nicht mehr:
// sie liegt in der Karte der Seitenleiste und verdeckt das Terminal nicht.

// Klick auf den Rand um das Terminal setzt den Fokus hinein (wie ein Klick ins Terminal).
terminalHost.addEventListener('mousedown', ev => {
  if (ev.target === terminalHost && terminal) {
    ev.preventDefault();
    terminal.focus();
  }
});

// Empfänger „message“ (bzw. ohne chrome.webview eine Warnung) erst jetzt, nach allen bridge.on (page-entry.js).
page.start();
