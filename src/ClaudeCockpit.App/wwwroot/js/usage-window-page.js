// usage-window-page.js – Seitenlogik des Nutzungsfensters
// Zweck: Das Fenster zeigt den abgedockten Reiter „Nutzung“ über dieselbe usage-view.js wie die Hauptseite, in der Suchzeile
//        „⇤ Andocken“ (DOCK_IN aus preview-dock-state.js) statt „⧉ Abdocken“. Diese Seite verbindet die Bridge mit der Ansicht,
//        der Hinweiszeile (banner-bar.js), dem Dialog „Öffnen mit …“ (editor-choice.js), dem Dateimenü (Liste usage) und der
//        Tastatur (preview-window-keys.js). Ohne Fenster testbar (UsageMainTests); usage-main.js legt nur das Einstiegsmodul
//        an (page-entry.js) und ruft start().
// Stand: 2026-12-06

import { createBannerBar } from './banner-bar.js';
import { createEditorChoice } from './editor-choice.js';
import { createContextMenu } from './context-menu.js';
import { createFileMenu } from './file-menu.js';
import { createUsageView } from './usage-view.js';
import { DOCK_IN } from './preview-dock-state.js';
import { setIcon } from './icons.js';
import { focusIsNowhere } from './pointer-focus.js';
import { previewWindowKeyAction } from './preview-window-keys.js';
import { agentWindowTexts } from './texts/agent-window.js';

/** Abschnitt aus einer Nachricht des Hosts: genau „context“, sonst „top“. */
const sectionOf = value => (value === 'context' ? 'context' : 'top');

/**
 * @param {{ bridge: { send: Function, on: Function, log: Function }, byId: (id: string) => any, doc: Document, win?: any,
 *           startBridge: () => void, setTheme: (setting: unknown) => void, setTermScheme?: (value: unknown) => void }} options
 * @returns {{ start: () => void }}
 */
export function createUsageWindowPage({ bridge, byId, doc, win = null, startBridge, setTheme, setTermScheme = () => {} }) {
  const layer = byId('usage-layer');
  let started = false;

  function focusHome() {
    view.focus();
  }

  const bannerBar = createBannerBar(byId('banners'), doc, { onClosed: focusHome });
  const editorChoice = createEditorChoice(byId('editor-choice'), { send: bridge.send, onClosed: focusHome });
  const fileContextMenu = createContextMenu({ id: 'file-menu', label: agentWindowTexts.help.fileMenuLabel, doc, win: win ?? undefined, onClosed: focusHome });
  const fileMenu = createFileMenu({ menu: fileContextMenu, send: bridge.send, onCopied: text => bannerBar.notice(text) });

  const view = createUsageView(layer, {
    send: bridge.send,
    fileMenu,
    notice: text => bannerBar.notice(text),
    now: () => Date.now(),
    doc,
    // „⇤ Andocken“: der Host wartet auf das Loslassen der Eingabetaste, schließt das Fenster und öffnet den Reiter wieder.
    dock: { ...DOCK_IN, onPress: () => bridge.send('usage-dock', { section: view.currentSection() }) },
    // „Andocken“ im Kopf des Fensters statt in der Suchzeile; fehlt der Platz, bleibt es in der Suchzeile.
    dockHost: byId('usage-head-actions'),
  });
  setIcon(byId('usage-head-icon'), 'usage', { size: 'head' });

  /** Tasten am Dokument: Strg+W und Alt+F4 schließen, Strg+F sucht, Esc schließt nie. */
  doc.addEventListener('keydown', ev => {
    const action = previewWindowKeyAction(ev);
    if (action === null) return;
    if (action === 'close') {
      ev.preventDefault();
      bridge.send('command', { name: 'close' });
      return;
    }
    if (ev.defaultPrevented) return; // schon genommen (Esc im Suchfeld leert es selbst)
    ev.preventDefault();
    if (action === 'find') view.focusSearch();
  });

  // ---------- Nachrichten des Hosts (eigene Empfänger: ein Fehler in einem hält die übrigen nicht auf, bridge.js) ----------

  bridge.on('config', message => setTheme(message && message.terminal ? message.terminal.theme : undefined));
  bridge.on('config', message => setTermScheme(message && message.terminal ? message.terminal.colorScheme : undefined));
  bridge.on('banner', message => bannerBar.show(message.level, message.text, message.scope));
  bridge.on('editor-choice', message => editorChoice.show(message));
  // Vor dem ersten Bericht merkt sich die Ansicht den Abschnitt und rollt nach dem ersten Füllen.
  bridge.on('usage-init', message => view.showSection(sectionOf(message ? message.section : null)));
  bridge.on('usage', message => view.setBars(message && message.bars ? message.bars : null));
  bridge.on('usage-report', message => view.update(message && message.report ? message.report : null, !!message && message.backfilling === true));
  // Fenster aktiviert: ein Fokus im Nichts geht in die Ansicht (ein Fokus des Nutzers bleibt).
  bridge.on('focus', () => {
    if (focusIsNowhere(doc)) view.focus();
  });

  function start() {
    if (started) return;
    started = true;
    startBridge();
    bridge.send('usage-ready', {});
    view.focus();
  }

  return { start };
}
