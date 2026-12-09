// agents.js (texts) – Textmodul „agents“: Texte der Agenten-Kacheln, Zustände, Gruppen, Teams und Hintergrund-Sitzungen
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: agentsTexts.
//        Schlüsselgruppen: state, countWord, stateSince, stateAt, kind, attention, tools, metrics, gate, groups, tile, list,
//        sidebar, team, background.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './agents.de.js';
import en from './agents.en.js';

export const agentsTexts = pickTexts(de, en);
