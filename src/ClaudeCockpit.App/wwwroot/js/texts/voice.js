// voice.js (texts) – Textmodul „voice“: Diktat-Knopf (Knopf, Menü, Hinweise)
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: voiceTexts.
//        Schlüsselgruppen: ui, menu (festes Markup), titles, lock, enableReasons, notes. Nur Texte für den Nutzer; Claudes
//        Bildschirmtext, die Tasten und das Protokoll („Diktat-Knopf: …“, bleibt deutsch) hängen nicht daran.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './voice.de.js';
import en from './voice.en.js';

export const voiceTexts = pickTexts(de, en);
