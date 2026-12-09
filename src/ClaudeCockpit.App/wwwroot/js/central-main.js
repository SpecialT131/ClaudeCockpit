// central-main.js – Einstieg der Seite der Zentrale
// Zweck: legt das gemeinsame Einstiegsmodul an (page-entry.js: Bridge an chrome.webview, Fehlerprotokoll, Farbschema) und
//        darauf die Seitenlogik (central-page.js), dann start(): Empfänger anmelden und genau einmal central-ready. Alles
//        Weitere steht in central-page.js; dieses Modul
//        lässt sich in Jint nicht laden (window, document).
// Stand: 2026-12-08

import { createPageEntry } from './page-entry.js';
import { createCentralPage } from './central-page.js';
import { centralTexts } from './texts/central.js';
import { centralListTexts } from './texts/central-list.js';
import { centralTalksTexts } from './texts/central-talks.js';
import { centralFilesTexts } from './texts/central-files.js';
import { centralArtifactsTexts } from './texts/central-artifacts.js';
import { centralStatsTexts } from './texts/central-stats.js';
import { centralDetailTexts } from './texts/central-detail.js';
import { artifactsTexts } from './texts/artifacts.js';

// Alle Bereiche, die central.html per data-t… nennt.
const entry = createPageEntry({ texts: {
  central: centralTexts, centralList: centralListTexts, centralTalks: centralTalksTexts, centralFiles: centralFilesTexts,
  centralArtifacts: centralArtifactsTexts, centralStats: centralStatsTexts, centralDetail: centralDetailTexts, artifacts: artifactsTexts,
} });
const page = createCentralPage({
  bridge: entry.bridge,
  byId: entry.byId,
  doc: document,
  win: window, // Aktivierung des Fensters (Nachlesen pausiert) und Größenänderungen der Menüs
  webview: entry.webview,
  startBridge: entry.start,
  setTheme: entry.setTheme,
  getTheme: entry.theme,
  markdownit: typeof window.markdownit === 'function' ? window.markdownit : null,
  prism: window.Prism ?? null,
});
page.start();
