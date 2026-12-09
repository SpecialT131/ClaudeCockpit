// central-stats.js (texts) – Textmodul „centralStats“: Texte des Bereichs „Statistik“ der Zentrale in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: centralStatsTexts.
//        Gruppen: chips, sections, thousands, units, spoken, percent, range, texts (Aufrufer: central-stats-format.js, das daraus
//        STATS_TEXTS in der alten Form baut). Zeiträume („heute“, „in 7 Tagen“) stehen nur in centralTalksTexts.periods.
// Stand: 2026-12-08

import { pickTexts } from './pick.js';
import de from './central-stats.de.js';
import en from './central-stats.en.js';

export const centralStatsTexts = pickTexts(de, en);
