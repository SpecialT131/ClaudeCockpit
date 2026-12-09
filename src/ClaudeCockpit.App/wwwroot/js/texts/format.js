// format.js (texts) – Textmodul „format“: Wochentagsnamen in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts.
// Stand: 2026-12-05

import { pickTexts } from './pick.js';
import de from './format.de.js';
import en from './format.en.js';

export const formatTexts = pickTexts(de, en);
