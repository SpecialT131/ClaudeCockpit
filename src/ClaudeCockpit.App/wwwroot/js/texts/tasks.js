// tasks.js (texts) – Textmodul „tasks“: gemeinsame Wörter der Aufgaben (Fenster, Zentrale, Formular, Prüf-Dialog)
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: tasksTexts.
//        Gruppen: states, approvals, modes, mcp, facts, fields, time, money, runner, run, actions, keys, more, delete, marks, hint.
//        Aufrufer: tasks-format.js (und darüber Fenster und Zentrale).
// Stand: 2026-12-18

import { pickTexts } from './pick.js';
import de from './tasks.de.js';
import en from './tasks.en.js';

export const tasksTexts = pickTexts(de, en);
