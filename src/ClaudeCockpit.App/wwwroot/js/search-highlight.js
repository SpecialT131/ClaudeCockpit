// search-highlight.js – Lage des aktiven Suchtreffers für seine Hervorhebung über der Auswahl
// Zweck: matchSegments(range, cols) zerlegt den Bereich aus term.getSelectionPosition() in Zeilenstücke
//        { row, x, width }; search-session.js legt je Stück einen Marker und eine Dekoration der oberen Ebene
//        (layer 'top') mit eigenem Hinter- und Vordergrund an (Farben aus tokens.css, --search-active-*).
//        rangeOfSegments ist der Rückweg (Lage des gemerkten aktiven Treffers aus den Zeilen seiner Marker), sameRange
//        vergleicht zwei Lagen (ist der aktive Treffer schon ausgewählt? hat ein Linksklick die Auswahl geändert?),
//        selectionLength gibt die Länge für term.select, und searchRefreshAction entscheidet, ob eine Neusuche die
//        Auswahl anfassen darf.
//        Reines Modul ohne DOM (Jint-Tests).
// Stand: 2026-10-21

/** Höchstzahl der Zeilen eines Treffers, die hervorgehoben werden. */
export const MAX_MATCH_ROWS = 256;

const isCell = p => !!p && Number.isInteger(p.x) && Number.isInteger(p.y) && p.x >= 0 && p.y >= 0;

/**
 * @param {{ start: { x: number, y: number }, end: { x: number, y: number } } | undefined} range
 * @param {number} cols Spalten des Terminals
 * @returns {{ row: number, x: number, width: number }[]}
 */
export function matchSegments(range, cols) {
  if (!range || !isCell(range.start) || !isCell(range.end) || !Number.isInteger(cols) || cols <= 0) return [];
  const { start, end } = range;
  if (end.y < start.y || (end.y === start.y && end.x <= start.x)) return [];
  if (end.y - start.y >= MAX_MATCH_ROWS) return [];
  const segments = [];
  for (let row = start.y; row <= end.y; row++) {
    const from = row === start.y ? Math.min(start.x, cols) : 0;
    const to = row === end.y ? Math.min(end.x, cols) : cols;
    if (to > from) segments.push({ row, x: from, width: to - from });
  }
  return segments;
}

const isSegment = s => !!s && Number.isInteger(s.row) && Number.isInteger(s.x) && Number.isInteger(s.width)
  && s.row >= 0 && s.x >= 0 && s.width > 0;

/**
 * Lage aus Zeilenstücken (Rückweg von matchSegments).
 * @param {{ row: number, x: number, width: number }[] | undefined} segments
 * @returns {{ start: { x: number, y: number }, end: { x: number, y: number } } | undefined}
 */
export function rangeOfSegments(segments) {
  if (!Array.isArray(segments) || segments.length === 0 || !segments.every(isSegment)) return undefined;
  for (let i = 1; i < segments.length; i++) {
    if (segments[i].row !== segments[i - 1].row + 1) return undefined;
  }
  const first = segments[0];
  const last = segments[segments.length - 1];
  return { start: { x: first.x, y: first.row }, end: { x: last.x + last.width, y: last.row } };
}

/** true, wenn beide Bereiche vorhanden und gleich sind. */
export function sameRange(a, b) {
  return !!a && !!b && !!a.start && !!a.end && !!b.start && !!b.end
    && a.start.x === b.start.x && a.start.y === b.start.y && a.end.x === b.end.x && a.end.y === b.end.y;
}

/** Länge für term.select(start.x, start.y, length): Zellen vom Anfang bis zum Ende (ausschließlich). */
export function selectionLength(range, cols) {
  return (range.end.y - range.start.y) * cols + range.end.x - range.start.x;
}

/**
 * Darf eine Neusuche (Addon nach Ausgabe, Themenwechsel, Nachholen) die Auswahl anfassen?
 * @param {boolean} hasSelection term.hasSelection()
 * @param {boolean} userSelection die Auswahl stammt vom Nutzer (letzte Meldung von onSelectionChange außerhalb
 *        eigener Aufrufe der Suche; search-session.js)
 * @param {boolean} [pointerHeld] linke Maustaste im Terminal gedrückt
 * @returns {'run' | 'defer' | 'run-unselected'}
 */
export function searchRefreshAction(hasSelection, userSelection, pointerHeld = false) {
  if (pointerHeld) return 'defer';
  if (!hasSelection) return 'run-unselected';
  return userSelection ? 'defer' : 'run';
}
