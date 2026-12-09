// agent-window.js (texts) – Textmodul „agentWindow“: Seite, Hilfe, Tasten und Rahmen des Agentenfensters
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: agentWindowTexts.
//        Schlüsselgruppen: page, help, keys, view, started.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './agent-window.de.js';
import en from './agent-window.en.js';

export const agentWindowTexts = pickTexts(de, en);
