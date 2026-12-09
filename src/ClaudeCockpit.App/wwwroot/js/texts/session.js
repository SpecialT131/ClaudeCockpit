// session.js (texts) – Textmodul „session“: Zustand „nicht bereit“ in der Sprache der Seite
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts.
// Stand: 2026-12-05

import { pickTexts } from './pick.js';
import de from './session.de.js';
import en from './session.en.js';

export const sessionTexts = pickTexts(de, en);

/** Satz (ohne Schlusszeichen) zu einem Code des Hosts (NotReadyCodes); `null` bei fehlendem oder unbekanntem Code. */
export function notReadyText(code) {
  return typeof code === 'string' && Object.prototype.hasOwnProperty.call(sessionTexts.notReady, code)
    ? sessionTexts.notReady[code] : null;
}
