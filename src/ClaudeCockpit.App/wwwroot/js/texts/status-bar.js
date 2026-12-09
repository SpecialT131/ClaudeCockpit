// status-bar.js (texts) – Textmodul „statusBar“: Texte der Statusleiste in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts.
// Stand: 2026-12-05

import { pickTexts } from './pick.js';
import de from './status-bar.de.js';
import en from './status-bar.en.js';

export const statusBarTexts = pickTexts(de, en);
