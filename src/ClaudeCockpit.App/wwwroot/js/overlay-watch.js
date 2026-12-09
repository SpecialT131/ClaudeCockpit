// overlay-watch.js – Register der Teile der Hauptseite, die über die Schublade ragen können
// Zweck: Die Anzeige claude.ai ist ein natives WebView2 über der Fläche der Schublade; HTML der Seite zeichnet nie darüber. Ragt ein Menü, die Auswahl des Schalters, die git-Liste oder ein Dialog hinein, muss die Seite dem Host
//        „unsichtbar“ melden. Jeder dieser Teile meldet sich einmal an (track) und sagt bei jedem Öffnen und Schließen
//        Bescheid (changed); artifact-view.js fragt mit overlaps(rect), ob ein offener Teil die Fläche schneidet.
// Stand: 2026-11-19

import { rectsOverlap } from './artifact-view-policy.js';

/**
 * @param {(() => void) | null} onChange
 * @returns {{ track(isOpen: () => boolean, rect: () => object): () => void, changed(): void, overlaps(rect: object): boolean }}
 */
export function createOverlayWatch(onChange) {
  const parts = new Set();
  return {
    /** Meldet einen Teil an; Rückgabe: abmelden. */
    track(isOpen, rect) {
      const part = { isOpen, rect };
      parts.add(part);
      return () => {
        parts.delete(part);
      };
    },
    /** Ein Teil ist auf- oder zugegangen. */
    changed() {
      if (typeof onChange === 'function') onChange();
    },
    /**
     * Ist irgendein angemeldeter Teil offen – außer dem, der mit genau dieser Funktion `except` als isOpen angemeldet ist
     * (Diktat-Knopf: sein eigenes Menü schließt beim Druck auf den Knopf)? Nicht lesbar gilt als offen.
     */
    anyOpen(except = null) {
      for (const part of parts) {
        if (except !== null && part.isOpen === except) continue;
        try {
          if (part.isOpen() === true) return true;
        } catch {
          return true;
        }
      }
      return false;
    },
    /** Schneidet ein offener Teil das Rechteck? */
    overlaps(target) {
      for (const part of parts) {
        let open;
        try {
          open = part.isOpen() === true;
        } catch {
          return true;
        }
        if (!open) continue;
        let box;
        try {
          box = part.rect();
        } catch {
          return true;
        }
        if (rectsOverlap(box, target)) return true;
      }
      return false;
    },
  };
}
