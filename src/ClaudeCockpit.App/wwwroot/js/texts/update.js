// update.js (texts) – Textmodul „update“: Texte der Update-Funktion in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts.
// Stand: 2026-12-17

import { pickTexts } from './pick.js';
import de from './update.de.js';
import en from './update.en.js';

export const updateTexts = pickTexts(de, en);
