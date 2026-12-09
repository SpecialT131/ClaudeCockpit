// preview-main.js – Einstieg der Seite des Vorschaufensters
// Zweck: legt das gemeinsame Einstiegsmodul an (page-entry.js: Bridge an chrome.webview, Fehlerprotokoll, Farbschema) und
//        darauf die Seitenlogik (preview-window-page.js), dann start(): Empfänger anmelden und genau einmal preview-ready.
//        Alles Weitere steht in preview-window-page.js (dort ohne Fenster getestet); dieses Modul lässt sich in Jint nicht
//        laden (window, document).
// Stand: 2026-12-06

import { createPageEntry } from './page-entry.js';
import { previewTexts } from './texts/preview.js';
import { createPreviewWindowPage } from './preview-window-page.js';

// Bereiche der statischen Texte von preview.html
const entry = createPageEntry({ texts: { preview: previewTexts } });
const page = createPreviewWindowPage({
  bridge: entry.bridge,
  byId: entry.byId,
  doc: document,
  win: window,
  startBridge: entry.start,
  setTheme: entry.setTheme,
  setTermScheme: entry.setTermScheme, // Schema des Terminals
  markdownit: typeof window.markdownit === 'function' ? window.markdownit : null,
});
page.start();
