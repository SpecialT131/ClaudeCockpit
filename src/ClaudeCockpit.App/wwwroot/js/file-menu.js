// file-menu.js – Einträge des Kontextmenüs an Dateizeilen
// Zweck: Welche Aktionen eine Zeile im Kontextmenü bekommt und welche Nachricht eine Wahl an den Host schickt – eine
//        reine Regel für alle Dateilisten (Workfiles der Seitenleiste, der Detailansicht und des Agentenfensters,
//        Ordnersuche, Liste der Git-Anzeige). createFileMenu verbindet sie mit dem Menü-Baustein (context-menu.js).
// Stand: 2026-12-06

import { filesTexts } from './texts/files.js';
import { agentDetailTexts } from './texts/agent-detail.js';

const LABELS = Object.freeze({
  diff: filesTexts.menu.diff,
  editor: agentDetailTexts.openInEditor,
  reveal: agentDetailTexts.workfiles.revealInExplorer,
  'copy-path': agentDetailTexts.workfiles.copyPath,
  'copy-rel': agentDetailTexts.workfiles.copyRelPath,
});

const COPIED = Object.freeze({ 'copy-path': filesTexts.menu.copiedPath, 'copy-rel': filesTexts.menu.copiedRelPath });

const isText = value => typeof value === 'string' && value !== '';

/** Relativer Pfad, der sich vom vollen unterscheidet, sonst null. */
function relativeOf(row) {
  return isText(row.relPath) && row.relPath !== row.path ? row.relPath : null;
}

/**
 * Einträge der Zeile in fester Reihenfolge.
 * @param {{ list: 'workfiles' | 'folder' | 'git' | 'usage', path: string, relPath?: string | null, line?: number,
 *           canDiff?: boolean, canOpen?: boolean, folder?: boolean } | null | undefined} row
 * @returns {{ id: string, label: string }[]}
 */
export function fileMenuItems(row) {
  if (!row || !isText(row.path)) return [];
  const git = row.list === 'git';
  const canOpen = row.canOpen !== false;
  const folder = row.folder === true;
  const ids = [];
  if (git && row.canDiff === true) ids.push('diff');
  if (!folder && (!git || canOpen)) ids.push('editor');
  if (!git || canOpen || folder) ids.push('reveal');
  ids.push('copy-path');
  if (relativeOf(row) !== null) ids.push('copy-rel');
  return ids.map(id => ({ id, label: LABELS[id] }));
}

/**
 * Nachricht an den Host für einen Eintrag.
 * @param {string} id
 * @param {{ path: string, relPath?: string | null, line?: number }} row
 * @returns {[string, object] | null}
 */
export function fileMenuMessage(id, row) {
  if (!row || !isText(row.path)) return null;
  switch (id) {
    case 'editor': {
      const line = Number.isInteger(row.line) && row.line >= 1 ? row.line : 1;
      return ['open-file', { path: row.path, line }];
    }
    case 'reveal':
      return ['reveal-file', { path: row.path }];
    case 'copy-path':
      return ['clipboard-write', { text: row.path }];
    case 'copy-rel': {
      const rel = relativeOf(row);
      return rel === null ? null : ['clipboard-write', { text: rel }];
    }
    default:
      return null;
  }
}

/**
 * Menü der Dateizeilen einer Seite auf dem Menü-Baustein.
 * @param {{ menu: { open: (spec: object) => boolean, closeIfDetached: (options?: object) => void,
 *                   contains: (node: unknown) => boolean, pressedKey: () => (KeyboardEvent | null) },
 *           send: (type: string, fields: object) => void, onDiff?: (path: string, trigger?: Event) => void,
 *           onCopied?: (text: string) => void }} deps
 */
export function createFileMenu({ menu, send, onDiff, onCopied }) {
  return {
    /**
     * @param {object} row Zeile wie bei fileMenuItems (wird kopiert)
     * @param {{ via: 'pointer' | 'keyboard', point?: { x: number, y: number } | null, restore?: Element | null,
     *           key?: KeyboardEvent | null, anchor: Element, fallback?: () => void, onHidden?: () => void }} place
     * @returns {boolean} geöffnet
     */
    show(row, place) {
      const held = Object.assign({}, row);
      const items = fileMenuItems(held);
      return menu.open(Object.assign({}, place, {
        items,
        onChoose: (id, trigger) => {
          if (id === 'diff') {
            if (onDiff) onDiff(held.path, trigger);
            return;
          }
          const message = fileMenuMessage(id, held);
          if (message === null) return;
          send(message[0], message[1]);
          if (COPIED[id] && onCopied) onCopied(COPIED[id]);
        },
      }));
    },
    /** Schließt das Menü, wenn seine Zeile verschwunden oder verborgen ist (neue Daten des Hosts, Reiterwechsel). */
    closeIfDetached(options) {
      menu.closeIfDetached(options);
    },
    contains(node) {
      return menu.contains(node);
    },
    /** Letztes keydown im offenen Menü, solange seine Taste gehalten wird. */
    pressedKey() {
      return menu.pressedKey();
    },
  };
}
