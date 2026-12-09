// archive.js (texts) – Textmodul „archive“: Texte der Archivseite in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: archiveTexts.
//        Gruppen: page, menu, filters, kinds, keys, list, hits, strand, roles, states, fields, words, phases, footer, ask.
//        Aufrufer: archive-page.js, -list.js, -strand.js, -filter.js, -keys.js, -hits.js, -format.js; archive.html über data-t….
//        Zahlen, Größen und Zeiten kommen fertig formatiert (format.js).
// Stand: 2026-12-08

import { pickTexts } from './pick.js';
import de from './archive.de.js';
import en from './archive.en.js';

export const archiveTexts = pickTexts(de, en);
