// central-artifacts.js (texts) – Textmodul „centralArtifacts“: Texte des Bereichs „Artefakte“ der Zentrale in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: centralArtifactsTexts.
//        Gruppen: main, empty, detail, digest (Aufrufer: central-artifacts-format.js, -view.js, -detail.js, central-artifacts.js).
// Stand: 2026-12-08

import { pickTexts } from './pick.js';
import de from './central-artifacts.de.js';
import en from './central-artifacts.en.js';

export const centralArtifactsTexts = pickTexts(de, en);
