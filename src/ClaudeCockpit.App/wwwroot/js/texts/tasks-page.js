// tasks-page.js (texts) – Textmodul „tasks-page“: Texte des Fensters „Aufgaben“ (tasks.html, tasks-page.js)
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: tasksPageTexts.
//        Gruppen: head, list, actions, keys, confirm, detail, run, empty. Aufrufer: tasks-page.js; tasks.html über data-t….
//        Gemeinsame Wörter (Zustände, Freigaben, Zeiten) stehen im Modul tasks (texts/tasks.js).
// Stand: 2026-12-18

import { pickTexts } from './pick.js';
import de from './tasks-page.de.js';
import en from './tasks-page.en.js';

export const tasksPageTexts = pickTexts(de, en);
