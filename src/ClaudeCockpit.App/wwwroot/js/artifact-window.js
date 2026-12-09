// artifact-window.js – Kopfzeile des Fensters der Anzeige claude.ai
// Zweck: Abgedockt zeigt ein eigenes Fenster oben diese Cockpit-Seite als Kopfzeile (40 px) und darunter,
//        in einer eigenen Zeile, das native WebView2 der Anzeige – dort überlappt nichts. Der Kopf zeigt den Titel, den Zustand
//        (Symbol und Text wie in der Schublade: „Lädt …“, Fehler, Sperre, Hinweis vor der Anmeldung; ohne eigenen Titel bleibt
//        die Titelstelle leer, denn „claude.ai“ steht als Marke links), „Weiter“, „Neu laden“ (nur nach einem Fehler), „Im Browser
//        öffnen“ und „Andocken“. Texte aus artifact-view-policy.js. Den Hinweis zeigt der Kopf in zwei Zeilen (files.css),
//        ganz im Tooltip.
// Stand: 2026-12-06

import { dropAttr, el, onPress, setAttr, setData, setHidden, setText } from './dom.js';
import { createBannerBar } from './banner-bar.js';
import { VIEW_ICONS, VIEW_TEXT, artifactTabsState, artifactViewState, stateView, viewTitle } from './artifact-view-policy.js';
import { icon, setIcon } from './icons.js';
import { createArtifactTabs } from './artifact-tabs.js';
import { createPageEntry } from './page-entry.js';
import { artifactsTexts } from './texts/artifacts.js';

/**
 * Gestaltung des Fensters: Die Seite trägt statisch data-surface="cockpit"; das Fenster der Zentrale (Fragment #central)
 * setzt „central“ vor dem ersten Zeichnen.
 * @param {Document} doc
 * @param {string} hash
 */
export function markSurface(doc, hash) {
  if (hash === '#central') setAttr(doc.documentElement, 'data-surface', 'central');
}

/** Knopf des Fensters: Symbol (eigenes Element, aria-hidden) und Wort (button__label); der Name des Knopfs ist das Wort. */
function setLabelled(node, text, iconName) {
  node.replaceChildren(...[icon(iconName), el('span', { className: 'button__label', text })].filter(child => child !== null));
}

/**
 * @param {{ bridge: { send: Function, on: Function }, byId: (id: string) => any, doc?: Document, startBridge: () => void,
 *           setTheme: (setting: unknown) => void, canDock?: boolean, tabs?: boolean }} options
 * @returns {{ start(): void }}
 */
export function createArtifactWindow({ bridge, byId, doc = globalThis.document, startBridge, setTheme, canDock = true, tabs: withTabs = false }) {
  const head = byId('aw-head');
  const title = byId('aw-title');
  const symbol = byId('aw-symbol');
  const stateBox = byId('aw-state-box') ?? null;
  const stateText = byId('aw-state');
  const consent = byId('aw-consent');
  const reload = byId('aw-reload');
  const browser = byId('aw-browser');
  const dock = byId('aw-dock');

  setText(consent, VIEW_TEXT.consent);
  setLabelled(reload, VIEW_TEXT.reload, VIEW_ICONS.reload);
  setLabelled(browser, VIEW_TEXT.browser, VIEW_ICONS.browser);
  setLabelled(dock, VIEW_TEXT.dock, VIEW_ICONS.dock);
  setHidden(dock, !canDock); // die Zentrale hat keine Schublade: ohne Knopf von Anfang an (kein Aufblitzen)
  const backTarget = canDock ? dock : browser; // wohin ✕ am Hinweis und Umschalt+F6 den Fokus legen

  // Fenster der Zentrale mit Reitern: Leiste und Fläche statt Titel und Zustand; „Im Browser öffnen“ meint den vorderen Reiter.
  let tabsView = null;
  if (withTabs) {
    const strip = byId('aw-tabs');
    tabsView = createArtifactTabs({ root: strip, panel: byId('aw-panel'), doc, send: (type, fields) => bridge.send(type, fields) });
    setHidden(strip, false);
    setData(head, 'tabs', 'true');
    setHidden(browser, true); // erst mit dem ersten Reiter
    onPress(browser, () => {
      const key = tabsView.front();
      if (key !== null) bridge.send('artifact-tab', { action: 'browser', key });
    });
  } else {
    onPress(consent, () => bridge.send('artifact-view-consent', {}));
    onPress(reload, () => bridge.send('artifact-view-reload', {}));
    onPress(browser, () => bridge.send('artifact-view-browser', {}));
    if (canDock) onPress(dock, () => bridge.send('artifact-view-dock', {}));
  }
  const focusBack = () => {
    if (tabsView !== null) tabsView.focusFront();
    else backTarget.focus({ preventScroll: true });
  };

  /** data-state="running" an der Zustandsmarke nur bei „loading“, sonst entfernt. */
  function setRunning(on) {
    if (stateBox === null) return;
    if (on) setData(stateBox, 'state', 'running');
    else if (stateBox.dataset.state !== undefined) delete stateBox.dataset.state;
  }

  const noName = viewTitle(null); // „claude.ai“: steht schon als Marke links (#aw-brand), nie noch einmal als Titel

  function update(message) {
    const state = artifactViewState(message);
    const full = viewTitle(state);
    const name = full.trim() === noName ? '' : full;
    setText(title, name);
    if (name === '') dropAttr(title, 'title');
    else setAttr(title, 'title', name);
    const view = stateView(state.phase, state.reason);
    if (view !== null) {
      setData(head, 'level', view.level);
      // „Lädt …“ dreht nur im aktiven Fenster (files.css: .aw-head__state[data-state="running"]); sonst steht das Symbol still.
      const running = state.phase === 'loading';
      setIcon(symbol, view.icon, { spin: running });
      const text = running ? VIEW_TEXT.loading : view.text; // „Lädt …“ wie in der Schublade
      setText(stateText, text);
      setAttr(stateText, 'title', text);
      setRunning(running);
    } else {
      if (head.dataset.level !== undefined) delete head.dataset.level;
      setRunning(false);
      setIcon(symbol, null);
      setText(stateText, '');
    }
    setHidden(symbol, view === null);
    setHidden(stateText, view === null);
    setHidden(consent, !(view !== null && view.actions.includes('consent')));
    setHidden(reload, !(view !== null && view.actions.includes('reload')));
  }

  // Hinweise des Hosts: eine Zeile im Kopf, ✕ schließt, Fokus danach auf „Andocken“.
  const bannerBar = createBannerBar(byId('banners'), doc, { onClosed: focusBack, oneLine: true });

  bridge.on('config', message => setTheme(message && message.terminal ? message.terminal.theme : undefined));
  bridge.on('banner', message => {
    if (message && typeof message === 'object') bannerBar.show(message.level, message.text, message.scope);
  });
  if (tabsView !== null) {
    bridge.on('artifact-tabs', message => {
      // Erst „Im Browser öffnen“ zeigen bzw. verbergen, dann die Leiste zeichnen: sonst brächte die Leiste den vorderen Reiter
      // mit der Breite ohne Knopf ins Bild, und der Knopf schöbe ihn danach hinaus.
      setHidden(browser, artifactTabsState(message).tabs.length === 0);
      tabsView.update(message);
    });
  } else {
    bridge.on('artifact-view', message => update(message));
  }
  bridge.on('artifact-view-focus', message => {
    const target = message && typeof message === 'object' ? message.target : null;
    if (target === 'head') {
      if (tabsView !== null) tabsView.focusFront();
      else browser.focus({ preventScroll: true });
    } else if (target === 'back') focusBack();
  });

  let started = false;
  return {
    start() {
      if (started) return;
      started = true;
      startBridge();
      bridge.send('artifact-window-ready', {});
    },
  };
}

// Im Fenster (nicht in Jint): Einstiegsmodul (Bridge an chrome.webview, Fehlerprotokoll, Farbschema), dann start().
if (typeof window !== 'undefined' && typeof document !== 'undefined') {
  const entry = createPageEntry({ texts: { artifacts: artifactsTexts } });
  // Das Fenster der Anzeige der Zentrale lädt artifact-window.html#central: ohne Andocken, mit Reitern (Fragment beim Start gelesen).
  const central = window.location.hash === '#central';
  markSurface(document, window.location.hash);
  createArtifactWindow({
    bridge: entry.bridge,
    byId: entry.byId,
    doc: document,
    startBridge: entry.start,
    setTheme: entry.setTheme,
    canDock: !central,
    tabs: central,
  }).start();
}
