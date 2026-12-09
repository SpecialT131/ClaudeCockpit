// preview-window-page.js – Seitenlogik des Vorschaufensters
// Zweck: Ein Vorschaufenster zeigt genau einen abgedockten Vorschau-Reiter über dieselbe preview-pane.js wie das
//        Hauptfenster, in der Kopfzeile „Andocken“ (DOCK_IN aus preview-dock-state.js) statt „Abdocken“. Diese Seite
//        verbindet die Bridge mit der Vorschau, der Hinweiszeile (banner-bar.js), dem Dialog „Öffnen mit …“
//        (editor-choice.js) und der Tastatur (preview-window-keys.js). Ohne Fenster testbar (PreviewWindowPageTests);
//        preview-main.js legt nur das Einstiegsmodul an (page-entry.js) und ruft start().
// Stand: 2026-12-06

import { setHidden } from './dom.js';
import { ICONS } from './icons.js';
import { createPreviewPane } from './preview-pane.js';
import { DOCK_IN, requestFromState, validAnchor, validLine, validQuery } from './preview-dock-state.js';
import { TAB_ID } from './view-tabs-policy.js';
import { openDecision, pathKey } from './file-kinds.js';
import { formatChangeTime, headDiffView } from './preview-text.js';
import { createMarkdownRenderer } from './markdown-render.js';
import { createBannerBar } from './banner-bar.js';
import { createEditorChoice } from './editor-choice.js';
import { focusIsNowhere } from './pointer-focus.js';
import { previewWindowKeyAction } from './preview-window-keys.js';

const INVALID_INIT = 'preview-init ohne gültige Kennung oder Pfad verworfen.'; // de: Protokoll

// Kennung (view-tabs-policy.js) und Prüfer von Zeile, Suche und Sprungmarke (preview-dock-state.js) gibt es nur dort.
const validView = value => (value === 'preview' || value === 'changes' ? value : null);
const validSource = value => (value === 'session' || value === 'head' ? value : null);

/**
 * @param {{ bridge: { send: Function, on: Function, log: Function }, byId: (id: string) => any, doc: Document, win?: any,
 *           startBridge: () => void, setTheme: (setting: unknown) => void, setTermScheme?: (value: unknown) => void,
 *           markdownit?: Function | null }} options
 * @returns {{ start: () => void, tab: () => string | null }}
 */
export function createPreviewWindowPage({ bridge, byId, doc, startBridge, setTheme, setTermScheme = () => {}, markdownit = null }) {
  const layer = byId('preview-layer');
  let ownTab = null; // Kennung aus dem ersten gültigen preview-init
  let ownPath = null; // Pfad des Reiters in der Schreibweise des Hosts
  const keys = new Set(); // alle Pfadschlüssel des Reiters (wie record.keys in preview-pane.js)
  let workfileIndex = new Map(); // pathKey → Workfile (files)
  let sessionRoot = null; // Arbeitsordner der Sitzung (files.snapshot.root) für Wurzel-Links
  let started = false;

  /** Renderer aus markdown-it (wie main.js); fehlt es oder scheitert der Aufbau, Markdown als Text. */
  function makeRenderer() {
    if (typeof markdownit !== 'function') {
      bridge.log('error', 'markdown-it fehlt – Markdown wird als Text gezeigt.');
      return null;
    }
    try {
      return createMarkdownRenderer(markdownit);
    } catch (err) {
      bridge.log('error', `markdown-it ließ sich nicht einrichten (${err && err.name ? err.name : typeof err}) – Markdown als Text.`);
      return null;
    }
  }

  const own = message => ownTab !== null && !!message && message.tab === ownTab;

  /** Tasten am Dokument und aus dem Rahmen der Markdown-Vorschau. */
  function handleKey(ev) {
    const action = previewWindowKeyAction(ev);
    if (action === null) return;
    if (action === 'close') {
      ev.preventDefault();
      bridge.send('command', { name: 'close' });
      return;
    }
    if (ev.defaultPrevented) return; // schon genommen (Esc im Suchfeld schließt die Suche selbst)
    ev.preventDefault();
    if (action === 'find') pane.openFind();
    else if (action === 'escape') pane.closeFind(); // sonst nichts, nie das Fenster
  }

  /** Datei-Link aus der Vorschau: dieselbe Datei bleibt im Fenster, jede andere geht ins Hauptfenster. */
  function openPath(request) {
    if (ownTab === null || !request || typeof request.path !== 'string' || request.path === '') return;
    const line = validLine(request.line);
    const anchor = validAnchor(request.anchor);
    if (keys.has(pathKey(request.path))) {
      const here = {};
      if (anchor !== null) here.anchor = anchor;
      if (line !== null) here.line = line;
      pane.reveal(ownTab, here);
      return;
    }
    const fields = { path: request.path };
    if (line !== null) fields.line = line;
    if (anchor !== null) fields.anchor = anchor;
    bridge.send('show-in-main', fields);
  }

  /** „Andocken“: Schnappschuss der Ansicht an den Host (er holt den Reiter in die Leiste und schließt das Fenster). */
  function dockTab(id) {
    const snap = pane.snapshot(id);
    if (snap) bridge.send('preview-dock', { tab: id, state: snap.state });
  }

  const pane = createPreviewPane(layer, {
    send: bridge.send,
    openPath,
    formatTime: at => formatChangeTime(at, Date.now()),
    // Quelle „Gegen HEAD“ der Ansicht „Änderungen“: git-diff an den Host, die Antwort über setDiff.
    requestDiff: (source, path) => {
      if (source === 'head') bridge.send('git-diff', { path });
    },
    // Tasten im Rahmen der Markdown-Vorschau steigen nicht in die Seite auf: dieselbe Behandlung wie am Dokument.
    onKey: handleKey,
    renderer: makeRenderer(),
    root: () => sessionRoot,
    log: (level, text) => bridge.log(level, text),
    dock: { ...DOCK_IN, onPress: dockTab },
    // Fensterkopf: Name über Ordner, Symbol und Wort je Dateiaktion, Art-Symbol vor dem Namen.
    look: {
      title: 'split',
      icons: { edit: ICONS.editor, reveal: ICONS.explorer, copy: ICONS.copy, copied: ICONS.check },
      iconClass: 'wb-icon',
      headIcon: true,
    },
  });

  // Hinweise und „Öffnen mit …“: Fokus danach in die Vorschau (es gibt kein Terminal).
  const bannerBar = createBannerBar(byId('banners'), doc, { onClosed: () => pane.focus() });
  const editorChoice = createEditorChoice(byId('editor-choice'), { send: bridge.send, onClosed: () => pane.focus() });

  /** Handschlag: nur das erste gültige preview-init öffnet den Reiter. */
  function init(message) {
    if (ownTab !== null) return;
    if (!message || typeof message.tab !== 'string' || !TAB_ID.test(message.tab) || typeof message.path !== 'string' || message.path === '') {
      bridge.log('warn', INVALID_INIT);
      return;
    }
    ownTab = message.tab;
    ownPath = message.path;
    keys.add(pathKey(message.path));
    pane.openTab(ownTab, requestFromState(message.path, message.kind, message.state));
    setHidden(layer, false);
    pane.show(ownTab);
    pane.focus();
  }

  /** Pfad in der Schreibweise des Hosts (preview mit state ok), nur bei anderem Schlüssel – wie views.setPath. */
  function adoptPath(path) {
    const key = pathKey(path);
    if (key === pathKey(ownPath)) return;
    ownPath = path;
    keys.add(key);
    pane.setPath(ownTab, path);
  }

  /** preview-reveal: dieselbe Regel wie openPath der Hauptseite (openDecision), dann in der Vorschau zeigen. */
  function reveal(message) {
    const decision = openDecision(
      { path: ownPath, line: message.line, query: validQuery(message.query), view: validView(message.view) },
      workfileIndex.get(pathKey(ownPath)));
    const request = { line: decision.line, query: decision.query };
    if (decision.view !== null) request.view = decision.view;
    const anchor = validAnchor(message.anchor);
    if (anchor !== null) request.anchor = anchor;
    const source = validSource(message.diffSource);
    if (source !== null) request.diffSource = source;
    pane.reveal(ownTab, request);
    pane.focus();
  }

  doc.addEventListener('keydown', handleKey);

  // ---------- Nachrichten des Hosts (eigene Empfänger: ein Fehler in einem hält die übrigen nicht auf, bridge.js) ----------

  bridge.on('config', message => {
    setTheme(message && message.terminal ? message.terminal.theme : undefined);
    setTermScheme(message && message.terminal ? message.terminal.colorScheme : undefined);
  });
  bridge.on('banner', message => bannerBar.show(message.level, message.text, message.scope));
  bridge.on('editor-choice', message => editorChoice.show(message));
  bridge.on('preview-init', message => init(message));
  bridge.on('preview', message => {
    if (!own(message)) return;
    if (message.state === 'ok' && typeof message.path === 'string' && message.path !== '') adoptPath(message.path);
    pane.update(message);
  });
  bridge.on('preview-image', message => {
    if (own(message)) pane.setImage(message);
  });
  bridge.on('file-changes', message => pane.setChanges(message));
  bridge.on('git', message => pane.setGitState(message ? message.snapshot : null));
  bridge.on('git-diff', message => {
    if (message && typeof message.path === 'string') pane.setDiff(message.path, 'head', headDiffView(message, { gitKind: pane.gitKindOf(message.path) }));
  });
  bridge.on('files', message => {
    const snapshot = message && message.snapshot ? message.snapshot : null;
    const list = snapshot && Array.isArray(snapshot.files) ? snapshot.files : [];
    workfileIndex = new Map(list.filter(entry => entry && typeof entry.path === 'string').map(entry => [pathKey(entry.path), entry]));
    const root = snapshot ? snapshot.root : null;
    sessionRoot = typeof root === 'string' && root !== '' ? root : null;
    pane.syncWorkfiles(workfileIndex);
  });
  bridge.on('preview-reveal', message => {
    if (own(message)) reveal(message);
  });
  // Fenster aktiviert: „Gegen HEAD“ neu, Fokus aus dem Nichts in die Vorschau (ein Fokus des Nutzers bleibt).
  bridge.on('focus', () => {
    pane.refreshHead();
    if (focusIsNowhere(doc)) pane.focus();
  });

  function start() {
    if (started) return;
    started = true;
    startBridge();
    bridge.send('preview-ready', {});
  }

  return { start, tab: () => ownTab };
}
