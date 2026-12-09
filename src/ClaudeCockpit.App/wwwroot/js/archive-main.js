// archive-main.js – Einstieg der Archivseite
// Zweck: legt das gemeinsame Einstiegsmodul an (page-entry.js: Bridge an chrome.webview, Fehlerprotokoll, Farbschema) und
//        darauf die Seitenlogik (archive-page.js), dann start(): Empfänger anmelden, genau einmal archive-ready und die
//        erste Sitzungsliste. Alles Weitere steht in archive-page.js (dort ohne Fenster getestet); dieses Modul lässt sich
//        in Jint nicht laden (window, document).
// Stand: 2026-12-08

import { createPageEntry } from './page-entry.js';
import { createArchivePage } from './archive-page.js';
import { createArchiveDialogs } from './archive-dialogs.js';
import { archiveTexts } from './texts/archive.js';
import { archiveDialogsTexts } from './texts/archive-dialogs.js';

const entry = createPageEntry({ texts: { archive: archiveTexts, archiveDialogs: archiveDialogsTexts } });
const readOnly = location.hash === '#readonly';
const page = createArchivePage({
  bridge: entry.bridge,
  byId: entry.byId,
  doc: document,
  win: window, // Textauswahl im Strang (Esc), Größenänderung und Fensterwechsel für die Menüs
  startBridge: entry.start,
  setTheme: entry.setTheme,
  setTermScheme: entry.setTermScheme, // Schema des Terminals
  dialogs: readOnly ? null : api => createArchiveDialogs(api),
  readOnly,
});
page.start();
