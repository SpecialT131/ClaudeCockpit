// model.js (texts) – Textmodul „model“: Modellwahl (Schalter für Modell und Effort nur für diese Sitzung)
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: modelTexts.
//        Schlüsselgruppen: menu (festes Markup), family, run, lock, reasons, notes. Nur Texte für den Nutzer; die Tastenfolge,
//        Claudes Bildschirmtext (menuLabel) und switchLogText (Protokoll, bleibt deutsch) hängen nicht daran.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './model.de.js';
import en from './model.en.js';

export const modelTexts = pickTexts(de, en);
