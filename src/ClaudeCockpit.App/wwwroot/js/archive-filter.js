// archive-filter.js – Filter des Strangs und Zusammenfassen grauer Folgen
// Zweck: visibleItems(items, filter, hitItemIds) wählt die Einträge, die ein Filter zeigt; Einträge mit Fundstellen bleiben
//        unter jedem Filter sichtbar. strandEntries(items) fasst Folgen von mindestens zwei Einträgen der Arten
//        „Sonstiges“, „Anhang“ und „Standard-Anhang“ zu einer eingeklappten Gruppe zusammen.
// Stand: 2026-12-08

import { GROUPED_KINDS } from './archive-format.js';
import { archiveTexts } from './texts/archive.js';

/** Filter in der Folge der Knöpfe. */
export const FILTERS = Object.freeze([
  { id: 'all', label: archiveTexts.filters.all },
  { id: 'messages', label: archiveTexts.filters.messages },
  { id: 'files', label: archiveTexts.filters.files },
  { id: 'tools', label: archiveTexts.filters.tools },
  { id: 'text', label: archiveTexts.filters.text },
]);

const KINDS = Object.freeze({
  messages: new Set(['prompt', 'agentCall', 'agentReturn', 'messageOut', 'messageIn', 'result']),
  files: new Set(['fileChange', 'fileRead']),
  tools: new Set(['tool', 'toolResult', 'toolOutput', 'fileChange', 'fileRead', 'agentCall', 'messageOut', 'workflow', 'rejected', 'interrupted']),
  text: new Set(['text', 'thinking']),
});

/** Gilt der Filter für diese Art? (all und Unbekanntes: immer) */
export function filterMatches(filter, kind) {
  const kinds = KINDS[filter];
  return !kinds || kinds.has(kind);
}

/**
 * Einträge, die der Filter zeigt, in ihrer Folge; Einträge mit Fundstellen immer.
 * @param {{ id: number, kind: string }[]} items
 * @param {string} filter
 * @param {Set<number> | number[] | null} [hitItemIds]
 */
export function visibleItems(items, filter, hitItemIds) {
  const hits = hitItemIds instanceof Set ? hitItemIds : new Set(Array.isArray(hitItemIds) ? hitItemIds : []);
  return (Array.isArray(items) ? items : []).filter(item => item && (filterMatches(filter, item.kind) || hits.has(item.id)));
}

const GROUPED = new Set(GROUPED_KINDS);

/**
 * Folge des Strangs: { type: 'item', item } bzw. { type: 'group', id: 'g:‹erste Nummer›', items } für Folgen von
 * mindestens zwei grauen Einträgen (Sonstiges, Anhang, Standard-Anhang).
 */
export function strandEntries(items) {
  const out = [];
  let run = [];
  const flush = () => {
    if (run.length >= 2) out.push({ type: 'group', id: `g:${run[0].id}`, items: run });
    else for (const item of run) out.push({ type: 'item', item });
    run = [];
  };
  for (const item of Array.isArray(items) ? items : []) {
    if (item && GROUPED.has(item.kind)) {
      run.push(item);
      continue;
    }
    flush();
    if (item) out.push({ type: 'item', item });
  }
  flush();
  return out;
}

/** Text einer Gruppe: „5 Anhänge und Sonstiges“ bzw. „3 Anhänge“ / „2 × Sonstiges“. */
export function groupLabel(items) {
  const list = Array.isArray(items) ? items : [];
  const attachments = list.filter(i => i.kind === 'attachment' || i.kind === 'standardAttachment').length;
  const other = list.length - attachments;
  if (other === 0) return archiveTexts.filters.attachments({ n: attachments });
  if (attachments === 0) return archiveTexts.filters.others({ n: other });
  return archiveTexts.filters.mixed({ n: list.length });
}
