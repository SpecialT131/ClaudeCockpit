// usage-main.js – Einstieg der Seite des Nutzungsfensters
// Zweck: legt das gemeinsame Einstiegsmodul an (page-entry.js: Bridge an chrome.webview, Fehlerprotokoll, Farbschema) und
//        darauf die Seitenlogik (usage-window-page.js), dann start(): Empfänger anmelden und genau einmal usage-ready. Alles
//        Weitere steht in usage-window-page.js (dort ohne Fenster getestet); dieses Modul lässt sich in Jint nicht laden
//        (window, document).
// Stand: 2026-12-06

import { createPageEntry } from './page-entry.js';
import { usageTexts } from './texts/usage.js';
import { createUsageWindowPage } from './usage-window-page.js';

const entry = createPageEntry({ texts: { usage: usageTexts } });
const page = createUsageWindowPage({
  bridge: entry.bridge,
  byId: entry.byId,
  doc: document,
  win: window,
  startBridge: entry.start,
  setTheme: entry.setTheme,
  setTermScheme: entry.setTermScheme,
});
page.start();
