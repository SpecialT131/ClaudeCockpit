// usage.js (texts) – Textmodul „usage“: Reiter und Fenster „Nutzung“, Balken, Kopf, Tabellen und Zusammenfassung
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: usageTexts.
//        Schlüsselgruppen: page, format, search, sections, tables, context, notes, copy, summary.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './usage.de.js';
import en from './usage.en.js';

export const usageTexts = pickTexts(de, en);
