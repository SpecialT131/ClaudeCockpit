// central-files.js (texts) – Textmodul „centralFiles“: Texte des Bereichs „Dateien“ der Zentrale in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: centralFilesTexts.
//        Gruppen: tabReasons, paused, texts, groupGit, treeLabel, changedChip, rows (Aufrufer: central-files-format.js, central-files.js).
// Stand: 2026-12-08

import { pickTexts } from './pick.js';
import de from './central-files.de.js';
import en from './central-files.en.js';

export const centralFilesTexts = pickTexts(de, en);
