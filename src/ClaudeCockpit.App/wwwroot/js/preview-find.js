// preview-find.js – Suche in einem Vorschau-Reiter
// Zweck: createPreviewFind(options) baut die Suchleiste eines Vorschau-Reiters (Markup wie #search-bar in index.html,
//        über el()), verbindet sie über createSearchBar (search-bar.js) mit der Ansicht des Reiters und markiert die
//        Treffer über die CSS Custom Highlight API. Die Ansicht liefert die Quelle: Zeilen, Bereich eines Treffers und
//        den Bildlauf zu ihm (text-view.js, „Änderungen“ in preview-pane.js) – oder sucht selbst.
// Stand: 2026-12-06

import { el } from './dom.js';
import { createSearchBar } from './search-bar.js';
import { findAll } from './preview-text.js';
import { searchTexts } from './texts/search.js';
import { previewTexts } from './texts/preview.js';

const SVG_NS = 'http://www.w3.org/2000/svg';
const HIGHLIGHT_ALL = 'preview-find';
const HIGHLIGHT_ACTIVE = 'preview-find-active';

const validText = text => (typeof text === 'string' && text !== '' ? text : null);

const highlightsAvailable = () =>
  typeof CSS !== 'undefined' && !!CSS && !!CSS.highlights && typeof Highlight === 'function';

/** Symbol einer Schaltfläche der Suchleiste (feste Vorlage wie #search-bar in index.html). */
function icon(d) {
  if (typeof document.createElementNS !== 'function') return null;
  const svg = document.createElementNS(SVG_NS, 'svg');
  svg.setAttribute('class', 'button__icon');
  svg.setAttribute('viewBox', '0 0 16 16');
  svg.setAttribute('aria-hidden', 'true');
  const path = document.createElementNS(SVG_NS, 'path');
  path.setAttribute('d', d);
  path.setAttribute('fill', 'none');
  path.setAttribute('stroke', 'currentColor');
  path.setAttribute('stroke-width', '1.5');
  svg.append(path);
  return svg;
}

/** Nimmt die Markierungen der Suche im Reiter weg (kein Reiter gezeigt, gezeigter Reiter ohne Treffer). */
export function clearPreviewHighlights() {
  if (!highlightsAvailable()) return;
  CSS.highlights.delete(HIGHLIGHT_ALL);
  CSS.highlights.delete(HIGHLIGHT_ACTIVE);
}

const atOrAfter = (hits, line, start) => {
  const index = hits.findIndex(hit => hit.line > line || (hit.line === line && hit.start >= start));
  return index < 0 ? 0 : index;
};

/**
 * @param {{ name: string, body?: HTMLElement, isShown: () => boolean,
 *           source: () => ({ lines: { no: number, text: string }[], rangeFor: (hit: object) => Range | null,
 *                            reveal: (hit: object, range: Range | null) => void } | null),
 *           topLine?: () => number, onClosed?: () => void }} options
 */
export function createPreviewFind({ name, body, isShown, source, topLine, onClosed }) {
  let query = '';
  let hits = [];
  let ranges = [];
  let active = -1;
  let onResults = null;
  let keepNext = false; // die Suche, die open(…, { keepView }) gerade auslöst, rollt nicht
  let held = false; // aktiver Treffer still gewählt und nicht im Blick: das erste „Weiter“ zeigt ihn
  let quiet = ''; // passiver Suchtext (highlight): Treffer markiert, ohne Leiste

  const shown = () => !!(isShown && isShown());

  /** Passive Markierung neu (highlight, refresh): alle Treffer, kein aktiver, kein Bildlauf; false, wenn sie nicht gilt. */
  function paintQuiet() {
    if (quiet === '' || ui.isOpen || ownSearch()) return false;
    compute(quiet);
    active = -1;
    paint();
    return true;
  }

  /** Quelle, die selbst sucht (markdown-view.js), sonst null. */
  const ownSearch = () => {
    const src = source();
    return src && typeof src.find === 'function' ? src : null;
  };

  function compute(text) {
    const src = source();
    query = text;
    hits = src ? findAll(src.lines, text) : [];
    ranges = hits.map(hit => src.rangeFor(hit));
  }

  /** Markierungen dieses Reiters – nur, wenn er gezeigt ist. */
  function paint() {
    if (!highlightsAvailable() || !shown()) return;
    if (ranges.length === 0) {
      clearPreviewHighlights();
      return;
    }
    const all = new Highlight();
    for (const range of ranges) if (range) all.add(range);
    CSS.highlights.set(HIGHLIGHT_ALL, all);
    const current = new Highlight();
    const range = ranges[active];
    if (range) current.add(range);
    current.priority = 1;
    CSS.highlights.set(HIGHLIGHT_ACTIVE, current);
  }

  function report() {
    if (onResults) onResults({ resultIndex: active, resultCount: hits.length });
  }

  /** Bildlauf zum aktiven Treffer (nur im gezeigten Reiter). */
  function revealHit() {
    const hit = hits[active];
    const src = source();
    if (!hit || !src || !shown()) return;
    src.reveal(hit, ranges[active] ?? null);
  }

  /** Steht der aktive Treffer gerade ganz im Blick? Ohne Auskunft der Quelle: nein. */
  function activeInView() {
    const src = source();
    return !!src && typeof src.isVisible === 'function' && !!hits[active] && src.isVisible(hits[active], ranges[active] ?? null);
  }

  /**
   * Aktiver Treffer der mitgegebenen Suche ohne Bildlauf: der erste ganz sichtbare, sonst der nächste ab
   * der obersten sichtbaren Zeile (danach keiner: der erste). Ohne Auskunft der Quelle ab topLine().
   * @returns {{ index: number, inView: boolean }}
   */
  function quietChoice() {
    if (hits.length === 0) return { index: -1, inView: false };
    const src = source();
    const view = src && typeof src.visibleLines === 'function' ? src.visibleLines() : null;
    if (!view) return { index: atOrAfter(hits, topLine ? topLine() : 1, 0), inView: false };
    const from = hits.findIndex(hit => hit.line >= view.first);
    if (from < 0) return { index: 0, inView: false };
    if (typeof src.isVisible === 'function') {
      for (let i = from; i < hits.length && hits[i].line <= view.last; i++) {
        if (src.isVisible(hits[i], ranges[i] ?? null)) return { index: i, inView: true };
      }
    }
    return { index: from, inView: false };
  }

  const step = (text, direction, incremental) => {
    const keep = keepNext;
    keepNext = false;
    const own = ownSearch();
    if (own) {
      query = text;
      hits = [];
      ranges = [];
      active = -1;
      held = false;
      paint();
      if (onResults) onResults(own.find(text, keep ? { direction, incremental, keepView: true } : { direction, incremental }));
      return;
    }
    if (keep) {
      // Mitgegebene Suche aus einem Zustand mit Lesestelle (Ab- und Andocken): wählen, markieren, nicht rollen.
      compute(text);
      const chosen = quietChoice();
      active = chosen.index;
      held = active >= 0 && !chosen.inView;
      paint();
      report();
      return;
    }
    // Erstes „Weiter“ nach einer still gewählten Suche: den Treffer zeigen, statt ihn zu überspringen – außer er steht
    // inzwischen im Blick.
    const showHeld = held && text === query && !incremental && direction > 0 && hits.length > 0 && !activeInView();
    held = false;
    if (showHeld) {
      paint();
      revealHit();
      report();
      return;
    }
    const previous = hits[active];
    if (text !== query || incremental) {
      compute(text);
      if (hits.length === 0) active = -1;
      else if (incremental && previous) active = atOrAfter(hits, previous.line, previous.start);
      else active = atOrAfter(hits, topLine ? topLine() : 1, 0);
      if (direction < 0 && !incremental && active >= 0) active = (active - 1 + hits.length) % hits.length;
    } else if (hits.length > 0) {
      active = (active + direction + hits.length) % hits.length;
    }
    paint();
    revealHit();
    report();
  };

  const reset = () => {
    const own = ownSearch();
    if (own) own.clearFind();
    query = '';
    hits = [];
    ranges = [];
    active = -1;
    held = false;
    paint();
  };

  const input = el('input', {
    className: 'search-bar__input',
    attrs: { type: 'text', placeholder: searchTexts.bar.placeholder, spellcheck: 'false', autocomplete: 'off', 'aria-label': searchTexts.bar.inputLabel },
  });
  const count = el('span', { className: 'search-bar__count', attrs: { 'aria-live': 'polite' } });
  const button = (label, title, d) => el('button', { className: 'icon-button', attrs: { type: 'button', 'aria-label': label, title } }, icon(d));
  const previous = button(searchTexts.bar.previousLabel, searchTexts.bar.previousTitle, 'M3.5 10 8 5.5 12.5 10');
  const next = button(searchTexts.bar.nextLabel, searchTexts.bar.nextTitle, 'M3.5 6 8 10.5 12.5 6');
  const close = button(searchTexts.bar.closeLabel, searchTexts.bar.closeTitle, 'M4 4l8 8M12 4l-8 8');
  const bar = el('div', { className: 'search-bar preview__find', attrs: { role: 'search', 'aria-label': previewTexts.find.label({ name }) } },
    input, count, previous, next, close);
  bar.hidden = true;

  const ui = createSearchBar({ bar, input, count, previous, next, close }, {
    next: (text, incremental) => step(text, 1, !!incremental),
    previous: text => step(text, -1, false),
    clear: reset,
    // Schließen nimmt auch die passive Markierung.
    close: () => {
      quiet = '';
      reset();
    },
    onResults: cb => { onResults = cb; },
  }, {
    onClosed: () => {
      if (onClosed) onClosed();
      else if (body) body.focus({ preventScroll: true });
    },
  });

  return {
    bar,
    /**
     * Öffnet die Suche (Fokus ins Feld); query belegt das Feld vor. keepView: die Suche mit diesem Text wählt ihren aktiven Treffer im Blick und rollt nicht.
     */
    open(text, { keepView = false } = {}) {
      const value = validText(text);
      if (value !== null) input.value = value;
      keepNext = keepView === true && value !== null;
      try {
        ui.open();
      } finally {
        keepNext = false;
      }
    },
    /** Schließt eine offene Suche; true, wenn sie offen war. */
    close() {
      if (!ui.isOpen) return false;
      ui.close();
      return true;
    },
    get isOpen() {
      return ui.isOpen;
    },
    /** Text im Feld der offenen Suche, sonst ''. */
    get query() {
      return ui.isOpen ? input.value : '';
    },
    /** Passive Markierung eines Suchtexts ohne Leiste. */
    highlight(text) {
      quiet = validText(text) ?? '';
      if (ui.isOpen) return;
      if (paintQuiet()) return;
      if (ownSearch()) return;
      query = '';
      hits = [];
      ranges = [];
      active = -1;
      paint();
    },
    /** Nach dem Neuzeichnen: offene Suche mit demselben Text neu (Lesestelle bleibt, kein Sprung). */
    refresh() {
      if (paintQuiet()) return;
      const own = ownSearch();
      if (own) {
        if (ui.isOpen && query !== '' && onResults) onResults(own.refreshFind(query));
        return;
      }
      if (!ui.isOpen || query === '') {
        paint();
        return;
      }
      const before = hits[active];
      compute(query);
      active = hits.length === 0 ? -1 : before ? atOrAfter(hits, before.line, before.start) : 0;
      paint();
      report();
    },
    paint,
  };
}
