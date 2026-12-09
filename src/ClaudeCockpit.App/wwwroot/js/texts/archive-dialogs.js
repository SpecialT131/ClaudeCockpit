// archive-dialogs.js (texts) – Textmodul „archiveDialogs“: Texte der Dialoge des Archivs in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: archiveDialogsTexts.
//        Gruppen: pack (Zeitraum packen), packed (Gepacktes Archiv öffnen), move (Zeilen „Bisher“/„Neu“ der Frage), locations
//        (Ablageorte), confirm (Knöpfe und Zusatz der Frage beim Ordnerwechsel). Aufrufer: archive-dialogs.js; archive-format.js
//        baut daraus LOCATION_TEXTS. Größen und Daten kommen fertig formatiert (format.js).
// Stand: 2026-12-08

import { pickTexts } from './pick.js';
import de from './archive-dialogs.de.js';
import en from './archive-dialogs.en.js';

export const archiveDialogsTexts = pickTexts(de, en);
