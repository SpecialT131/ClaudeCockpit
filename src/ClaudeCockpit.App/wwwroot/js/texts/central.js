// central.js (texts) – Textmodul „central“: Texte der Seite der Zentrale in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: centralTexts.
//        Gruppen: head, tabs, sessions, artifacts, tasks, dialogs, page, start, keys, quota.
//        Aufrufer: central.html über data-t…, central-page.js, central-start.js, central-keys.js, central-quota.js.
// Stand: 2026-12-08

import { pickTexts } from './pick.js';
import de from './central.de.js';
import en from './central.en.js';

export const centralTexts = pickTexts(de, en);
