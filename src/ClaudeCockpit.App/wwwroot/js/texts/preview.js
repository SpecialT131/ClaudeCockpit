// preview.js (texts) – Textmodul „preview“: Reiterleiste, Vorschau-Ebene, Vorschaufenster und Markdown-Bilder
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: previewTexts.
//        Schlüsselgruppen: page, dock, tabs, pane, find, text, line, images.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './preview.de.js';
import en from './preview.en.js';

export const previewTexts = pickTexts(de, en);
