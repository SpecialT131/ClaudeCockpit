// archive-hits.js – Weg durch die Fundstellen eines Agenten
// Zweck: createHitCursor(occurrences) hält die aktuelle Fundstelle für F3 / Umschalt+F3, die Knöpfe ▲/▼ und Enter im
//        Suchfeld. Die Fundstellen kommen mit archive-agent-view vom Host, je mit aufgelöstem Teil (Item, Part, Start,
//        Length, Field, At); der Weg braucht keine weitere Anfrage.
// Stand: 2026-12-08

import { archiveTexts } from './texts/archive.js';

const isIndex = v => Number.isInteger(v) && v >= 0;

/** Vergleich zweier Fundstellen in Zeitfolge. */
export function occurrenceOrder(a, b) {
  return a.item - b.item || (a.part ?? 0) - (b.part ?? 0) || (a.start ?? 0) - (b.start ?? 0) || a.order - b.order;
}

/**
 * @param {{ item: number, part?: number, start?: number, length?: number, field?: string | null, at?: number | null }[]} occurrences
 */
export function createHitCursor(occurrences) {
  const list = (Array.isArray(occurrences) ? occurrences : [])
    .filter(o => o && isIndex(o.item))
    .map((o, order) => ({
      item: o.item,
      part: Number.isInteger(o.part) ? o.part : 0,
      start: Number.isInteger(o.start) ? o.start : 0,
      length: Number.isInteger(o.length) ? o.length : 0,
      field: typeof o.field === 'string' ? o.field : null,
      at: Number.isInteger(o.at) ? o.at : null,
      order,
    }))
    .sort(occurrenceOrder)
    .map((o, index) => ({ item: o.item, part: o.part, start: o.start, length: o.length, field: o.field, at: o.at, index }));
  let at = -1;

  const target = () => (at >= 0 && at < list.length ? list[at] : null);

  return {
    count: list.length,
    current: () => at,
    go(i) {
      if (list.length === 0) return null;
      at = Math.max(0, Math.min(list.length - 1, Math.floor(Number(i) || 0)));
      return target();
    },
    next() {
      if (list.length === 0) return null;
      at = at < 0 || at >= list.length - 1 ? 0 : at + 1;
      return target();
    },
    prev() {
      if (list.length === 0) return null;
      at = at <= 0 ? list.length - 1 : at - 1;
      return target();
    },
    label() {
      if (list.length === 0) return '';
      if (at < 0) return archiveTexts.hits.count({ n: list.length });
      return archiveTexts.hits.of({ at: at + 1, n: list.length });
    },
    target,
    /** Alle Fundstellen in Zeitfolge (mit index). */
    list: () => list.slice(),
  };
}
