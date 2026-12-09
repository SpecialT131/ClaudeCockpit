// archive-keys.js – Tastenregeln des Archivfensters
// Zweck: archiveKeyAction(ev, ctx) sagt, was ein keydown im Archivfenster bedeutet; archive-page.js setzt die Aktion um.
// Stand: 2026-12-08

import { windowKeyAction } from './cockpit-keys.js';
import { archiveTexts } from './texts/archive.js';

/** Kurzhilfe der Tasten (Titel des Zählers). */
export const KEY_HINT = archiveTexts.keys.hint;

/**
 * @param {KeyboardEvent} ev
 * @param {{ inSearch?: boolean, inInput?: boolean, sameQuery?: boolean, hasSelection?: boolean, overlay?: boolean }} ctx
 * @returns {'keep'|'close'|'focus-search'|'search'|'next'|'prev'|'back'|'clear-selection'|null}
 */
export function archiveKeyAction(ev, ctx) {
  if (!ev || ev.type !== 'keydown' || ev.isComposing) return null;
  if (windowKeyAction(ev) === 'close') return 'close';
  const { inSearch = false, sameQuery = false, hasSelection = false, overlay = false } = ctx || {};
  if (overlay) return null;
  const key = ev.key;
  if (ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey && (key === 'f' || key === 'F')) return 'focus-search';
  if (key === 'F3' && !ev.ctrlKey && !ev.altKey && !ev.metaKey) return ev.shiftKey ? 'prev' : 'next';
  const plain = !ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey;
  if (key === 'Enter' && inSearch && plain && !ev.repeat) return sameQuery ? 'next' : 'search';
  if (key === 'ArrowLeft' && ev.altKey && !ev.ctrlKey && !ev.shiftKey && !ev.metaKey) return 'back';
  if (key === 'Escape' && plain) return hasSelection ? 'clear-selection' : inSearch ? 'keep' : null;
  return null;
}
