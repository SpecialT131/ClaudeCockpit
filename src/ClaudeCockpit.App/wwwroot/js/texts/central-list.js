// central-list.js (texts) – Textmodul „centralList“: Texte der Liste der Zentrale in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Gruppen: states, ended, past, gone,
//        marks, lages, times, chip, list, side, front, runs (Aufrufer: central-format.js, central-list.js, central-side.js, central-runs.js).
// Stand: 2026-12-07

import { pickTexts } from './pick.js';
import de from './central-list.de.js';
import en from './central-list.en.js';

export const centralListTexts = pickTexts(de, en);
