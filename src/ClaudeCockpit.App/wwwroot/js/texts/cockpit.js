// cockpit.js (texts) – Textmodul „cockpit“: Hauptseite (Ende-Anzeige, Hinweisleiste, Dialog „Cockpit schließen“, Fokus-Hinweise, Links, Seitenleiste)
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: cockpitTexts.
//        Schlüsselgruppen: exit, banner, closeBackground, focusHint, links, sidebar, menus, messages. Nur Texte für den Nutzer;
//        Protokollzeilen (bridge.log, Marke „de: Protokoll“) bleiben deutsch und hängen nicht daran.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './cockpit.de.js';
import en from './cockpit.en.js';

export const cockpitTexts = pickTexts(de, en);
