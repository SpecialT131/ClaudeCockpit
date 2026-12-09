// settings.js (texts) – Textmodul „settings“: Beschriftungen des Einstellungsmenüs ⚙ in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts.
// Stand: 2026-12-05

import { pickTexts } from './pick.js';
import de from './settings.de.js';
import en from './settings.en.js';

export const settingsTexts = pickTexts(de, en);
