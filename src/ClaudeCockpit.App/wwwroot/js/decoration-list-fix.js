// decoration-list-fix.js – Dekorationen von xterm.js 6.0.0 gehen beim Freigeben nicht mehr verloren
// Zweck: installDecorationListFix(core) ersetzt delete der Liste, in der der DecorationService von xterm.js 6.0.0 alle
//        Dekorationen hält (term._core._decorationService._decorations, SortedList, nicht öffentlich). Rückgabe true =
//        eingehängt, false = Interna fehlen (nichts verändert).
// Stand: 2026-10-21

/**
 * @param {{ _decorationService?: { _decorations?: object } } | undefined} core term._core
 * @returns {boolean} true, wenn der Ersatz eingehängt ist
 */
export function installDecorationListFix(core) {
  const list = core && core._decorationService && core._decorationService._decorations;
  if (!list || typeof list.delete !== 'function' || typeof list._flushCleanupDeleted !== 'function'
    || typeof list._flushCleanupInserted !== 'function' || !Array.isArray(list._array)) {
    return false;
  }
  const originalDelete = list.delete;
  list.delete = function deleteWithoutLoss(value) {
    this._flushCleanupDeleted();
    if (originalDelete.call(this, value)) return true;
    this._flushCleanupInserted();
    const index = this._array.indexOf(value);
    if (index < 0) return false;
    this._array.splice(index, 1);
    return true;
  };
  return true;
}
