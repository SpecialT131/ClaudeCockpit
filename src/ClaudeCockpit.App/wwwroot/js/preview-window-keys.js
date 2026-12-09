// preview-window-keys.js – Tastenregeln des Vorschaufensters
// Zweck: previewWindowKeyAction(ev) sagt, was ein keydown im Vorschaufenster bedeutet; preview-window-page.js setzt es um
//        (am Dokument und für Tasten aus dem Rahmen der Markdown-Vorschau über onKey). Reines Modul ohne DOM (Jint-Tests:
//        PreviewWindowKeysTests).
// Stand: 2026-11-29

import { cockpitKeyAction, windowKeyAction } from './cockpit-keys.js';

// Im Vorschaufenster liegt der Fokus immer in der Vorschau, und genau ein Vorschau-Reiter ist aktiv.
const CONTEXT = Object.freeze({ previewActive: true, previewFocused: true });

// Aktionen der Hauptseite → Aktionen des Fensters.
const ACTIONS = Object.freeze({
  close: 'close',
  'tab-close': 'close',
  'preview-find': 'find',
  'preview-escape': 'escape',
  'tab-next': 'swallow',
  'tab-prev': 'swallow',
  'folder-search': 'swallow',
  devtools: 'swallow',
});

/**
 * @param {KeyboardEvent | null | undefined} ev keydown am Dokument oder aus dem Rahmen der Markdown-Vorschau
 * @returns {'close' | 'find' | 'escape' | 'swallow' | null}
 */
export function previewWindowKeyAction(ev) {
  if (!ev) return null;
  if (windowKeyAction(ev) === 'close') return 'close';
  const action = cockpitKeyAction(ev, false, CONTEXT);
  return action === null ? null : ACTIONS[action] ?? null;
}
