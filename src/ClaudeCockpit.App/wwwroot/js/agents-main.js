// agents-main.js – Einstieg der Agentenseite
// Zweck: legt das gemeinsame Einstiegsmodul an (page-entry.js: Bridge an chrome.webview, Fehlerprotokoll, Farbschema)
//        und darauf die Seitenlogik (agents-page.js), dann start(): Empfänger anmelden und genau einmal agents-ready.
//        Alles Weitere steht in agents-page.js (dort ohne Fenster getestet); dieses Modul lässt sich in Jint nicht laden.
// Stand: 2026-12-06

import { createPageEntry } from './page-entry.js';
import { agentWindowTexts } from './texts/agent-window.js';
import { agentsTexts } from './texts/agents.js';
import { agentDetailTexts } from './texts/agent-detail.js';
import { createAgentsPage } from './agents-page.js';

function localStorageOrNull() {
  try {
    return window.localStorage ?? null;
  } catch {
    return null;
  }
}

// Bereiche der statischen Texte von agents.html
const entry = createPageEntry({ texts: { agentWindow: agentWindowTexts, agents: agentsTexts, agentDetail: agentDetailTexts } });
const page = createAgentsPage({
  bridge: entry.bridge,
  byId: entry.byId,
  doc: document,
  storage: localStorageOrNull(),
  startBridge: entry.start,
  setTheme: entry.setTheme,
  setTermScheme: entry.setTermScheme, // Schema des Terminals
  win: window, // blur verwirft eine vorgemerkte Taste
  // Agententexte als Markdown in der Detailansicht: klassische Skripte vor diesem Modul
  // (agents.html); fehlt markdown-it, null – die Seite meldet es einmal und zeigt Rohtext.
  markdownit: typeof window.markdownit === 'function' ? window.markdownit : null,
  prism: window.Prism ?? null,
});
page.start();
