// central-stats-hints.js (texts) – Textmodul „centralStatsHints“: Texte der Hinweise im Bereich „Statistik“ der Zentrale in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: centralStatsHintsTexts.
//        Gruppen: units, times, rules, limits, what, checked, seenOn, hints (Aufrufer: central-stats-hints-format.js, das daraus HINT_TEXTS
//        in der alten Form baut). Zahlen und Daten kommen fertig formatiert (statInt, statPercent, format.js).
// Stand: 2026-12-08

import { pickTexts } from './pick.js';
import de from './central-stats-hints.de.js';
import en from './central-stats-hints.en.js';

export const centralStatsHintsTexts = pickTexts(de, en);
