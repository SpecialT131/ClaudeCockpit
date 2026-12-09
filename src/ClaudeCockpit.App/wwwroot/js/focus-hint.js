// focus-hint.js – Entscheidung über die Hinweise zur Fokus-Ansicht
// Zweck: Reine Funktion ohne DOM: focusHintAction sagt, ob die Hinweisleiste das Angebot („offer“), den Hinweis auf Claudes
//        Vollbildmodus („needs-fullscreen“) oder nichts („none“) zeigen soll; dazu die festen Wortlaute. main.js führt die
//        Zustände (Start der Sitzung, erste Ausgabe, Puffer) und zeigt die Zeilen; das Cockpit tippt nie etwas in Claude.
// Stand: 2026-12-06

import { cockpitTexts } from './texts/cockpit.js';

/** Wartezeit seit der ersten Ausgabe, bevor „kein Vollbild“ als sicher gilt (ms). */
export const FULLSCREEN_WAIT_MS = 10000;

export const FOCUS_HINT_TEXT = cockpitTexts.focusHint.offer;
export const FOCUS_HINT_ENABLE = cockpitTexts.focusHint.enable;
export const FOCUS_HINT_NEVER = cockpitTexts.focusHint.never;
export const FOCUS_HINT_ENABLED_TEXT = cockpitTexts.focusHint.enabled;
export const FOCUS_NEEDS_FULLSCREEN_TEXT = cockpitTexts.focusHint.needsFullscreen;

/**
 * @param {{ focusView?: boolean, focusViewHint?: boolean, shownThisProcess?: boolean, altSeen?: boolean,
 *           sinceFirstOutputMs?: number | null }} state
 * @returns {'offer' | 'needs-fullscreen' | 'none'}
 */
export function focusHintAction(state) {
  const s = state && typeof state === 'object' ? state : {};
  if (s.focusView === true) {
    const since = s.sinceFirstOutputMs;
    if (s.altSeen === true || typeof since !== 'number' || !Number.isFinite(since) || since < FULLSCREEN_WAIT_MS) return 'none';
    return 'needs-fullscreen';
  }
  if (s.focusView === false && s.focusViewHint === true && s.shownThisProcess !== true) return 'offer';
  return 'none';
}
