// artifacts.js (texts) – Textmodul „artifacts“: Reiter „Artefakte“ und Fenster der Anzeige „claude.ai“
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: artifactsTexts.
//        Schlüsselgruppen: window, view, state, tabs, format, list.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './artifacts.de.js';
import en from './artifacts.en.js';

export const artifactsTexts = pickTexts(de, en);
