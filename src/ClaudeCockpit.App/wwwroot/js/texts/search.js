// search.js (texts) – Textmodul „search“: Suchleiste des Terminals, Trefferzahl und Statuszeile der Ordnersuche
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: searchTexts.
//        Schlüsselgruppen: bar, results, folder.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './search.de.js';
import en from './search.en.js';

export const searchTexts = pickTexts(de, en);
