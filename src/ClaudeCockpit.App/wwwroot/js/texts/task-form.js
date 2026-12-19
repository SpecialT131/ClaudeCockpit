// task-form.js (texts) – Textmodul „task-form“: Texte des Aufgabenformulars (Modell: Takt-Arten, Freigabehinweise, Prüfsätze, Vorschau)
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: taskFormTexts.
//        Gruppen: kinds, approvals, checks, preview, ordinalDay; groups, fields, hints, titles, keys, buttons, dialogs,
//        messages, allow.
//        Aufrufer: task-form-model.js und task-form.js.
// Stand: 2026-12-18

import { pickTexts } from './pick.js';
import de from './task-form.de.js';
import en from './task-form.en.js';

export const taskFormTexts = pickTexts(de, en);
