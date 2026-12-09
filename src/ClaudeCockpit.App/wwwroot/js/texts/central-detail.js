// central-detail.js (texts) – Textmodul „centralDetail“: Texte der Detailseite der Zentrale in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Gruppen: reasons, attach, actions,
//        callouts, chips, figures, facts, groups, hints, page, log (Aufrufer: central-detail-view.js, central-detail.js). Die Zeiträume
//        stehen in texts/central-talks.js, Zustände, Marken, Lagen und Aktionen des Rahmens in texts/central-list.js.
// Stand: 2026-12-07

import { pickTexts } from './pick.js';
import de from './central-detail.de.js';
import en from './central-detail.en.js';

export const centralDetailTexts = pickTexts(de, en);
