// tasks-main.js – Einstieg der Seite des Fensters „Aufgaben“
// Zweck: legt das gemeinsame Einstiegsmodul an (page-entry.js: Bridge an chrome.webview, Fehlerprotokoll, Farbschema) und
//        darauf die Seitenlogik (tasks-page.js) mit dem Formular (task-form.js), dann start(): Empfänger anmelden und genau
//        einmal tasks-ready (der Host antwortet mit config und tasks-state). Alles Weitere steht in tasks-page.js und
//        task-form.js; dieses Modul lässt sich in Jint nicht laden (window, document).
// Stand: 2026-12-18

import { createPageEntry } from './page-entry.js';
import { createTasksPage } from './tasks-page.js';
import { createTaskForm } from './task-form.js';
import { setIcon } from './icons.js';
import { tasksPageTexts } from './texts/tasks-page.js';

const entry = createPageEntry({ texts: { tasksPage: tasksPageTexts } });
const page = createTasksPage({
  bridge: entry.bridge,
  byId: entry.byId,
  doc: document,
  win: window, // Fokus des Fensters („gesehen“ erst, wenn das Fenster vorn ist) und der Takt „läuft seit“
  startBridge: entry.start,
  setTheme: entry.setTheme,
  markdownit: typeof window.markdownit === 'function' ? window.markdownit : null,
  prism: window.Prism ?? null,
  form: api => createTaskForm({ ...api, look: { selectIcon: true, confirmClass: 'wb-glass' } }), // Pfeil hinter den Auswahlfeldern, Rückfrage als Glas
});
setIcon(entry.byId('tk-head-icon'), 'tasks', { size: 'head' }); // das feste Symbol im Kopf (tasks.html trägt nur den leeren Platz)
page.start();
