// central-talks.js (texts) – Textmodul „centralTalks“: Texte der Gruppe „In Gesprächen“ und die Zeiträume in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Gruppen: periods, talks, roles (Aufrufer: central-talks-format.js, central-detail-view.js).
// Stand: 2026-12-07

import { pickTexts } from './pick.js';
import de from './central-talks.de.js';
import en from './central-talks.en.js';

export const centralTalksTexts = pickTexts(de, en);
