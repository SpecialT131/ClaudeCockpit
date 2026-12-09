// clipboard-keys.js – Zwischenablage im Terminal wie Windows Terminal: Tasten, Rechtsklick, Einfügetext
// Zweck: clipboardAction(ev, keyDown, hasSelection) → 'copy' | 'paste' | 'deselect' | 'select-all' | 'pass'
//        entscheidet für die Tasten-Pipeline (key-pipeline.js, Schritt 1), ob eine Taste die Zwischenablage bedient
//        oder an Claude geht; rightClickAction(ev, hasSelection, mouseTrackingActive, onScreen) dasselbe für den
//        Rechtsklick, singleLineSelection(range, cols, readRow) den Text für Umschalt+Rechtsklick. filterPasteText,
//        hostPasteAction, imagePasteSequence und emptyPasteSequence bereiten das Einfügen vor (terminal.js führt aus).
//        Reines Modul ohne DOM: Ereignis, Auswahl und Mausmodus kommen als Parameter (Jint-Tests).
// Stand: 2026-10-24

import { altVSequence } from './win32-input.js';

const VK_RETURN = 0x0d;
const VK_ESCAPE = 0x1b;
const VK_A = 0x41;
const VK_INSERT = 0x2d;
const VK_C = 0x43;
const VK_V = 0x56;

/** Genau diese Modifier: Strg und Umschalt wie angegeben, kein Alt, keine Windows-Taste. */
function exactly(ev, ctrl, shift) {
  return !!ev.ctrlKey === ctrl && !!ev.shiftKey === shift && !ev.altKey && !ev.metaKey;
}

function isCopyChord(ev) {
  if (ev.keyCode === VK_C) return exactly(ev, true, false) || exactly(ev, true, true);
  if (ev.keyCode === VK_INSERT) return exactly(ev, true, false);
  return false;
}

function isPasteChord(ev) {
  if (ev.keyCode === VK_V) return exactly(ev, true, false) || exactly(ev, true, true);
  if (ev.keyCode === VK_INSERT) return exactly(ev, false, true);
  return false;
}

/**
 * Taste im Terminal: Zwischenablage oder an Claude (Schritt 1 der Tasten-Pipeline).
 * @param {KeyboardEvent} ev
 * @param {boolean} keyDown true = keydown, false = keyup
 * @param {boolean} hasSelection Auswahl in xterm.js (term.hasSelection(), beim Aufruf abgefragt)
 * @returns {'copy' | 'paste' | 'deselect' | 'select-all' | 'pass'}
 */
export function clipboardAction(ev, keyDown, hasSelection) {
  if (keyDown !== true || !ev || ev.isComposing) return 'pass';
  if (ev.keyCode === VK_ESCAPE) return hasSelection ? 'deselect' : 'pass';
  if (ev.keyCode === VK_RETURN && exactly(ev, false, false)) return hasSelection ? 'copy' : 'pass';
  if (ev.keyCode === VK_A && exactly(ev, true, true)) return 'select-all';
  if (isCopyChord(ev)) return hasSelection ? 'copy' : 'pass';
  if (isPasteChord(ev)) return 'paste';
  return 'pass';
}

/**
 * Rechtsklick im Terminal (mousedown mit button 2).
 * @param {MouseEvent} ev
 * @param {boolean} hasSelection
 * @param {boolean} mouseTrackingActive Claude hat Mausmeldungen angefordert (term.modes.mouseTrackingMode ≠ 'none')
 * @param {boolean} [onScreen] Klick auf der Zeichenfläche (.xterm-screen); false = z. B. Bildlaufleiste, fehlt = ja
 * @returns {'copy' | 'copy-single-line' | 'paste' | 'pass'} 'pass' = nichts tun (im Mausmodus hat xterm.js die
 *          Meldung gesendet); 'copy-single-line' = mit Umschalt einzeilig kopieren (singleLineSelection)
 */
export function rightClickAction(ev, hasSelection, mouseTrackingActive, onScreen) {
  if (!ev || ev.button !== 2 || onScreen === false) return 'pass';
  if (mouseTrackingActive && !ev.shiftKey) return 'pass';
  if (!hasSelection) return 'paste';
  return ev.shiftKey ? 'copy-single-line' : 'copy';
}

const isCell = p => !!p && Number.isInteger(p.x) && Number.isInteger(p.y) && p.x >= 0 && p.y >= 0;

/**
 * Text der Auswahl in einer Zeile wie WT (Umschalt+Rechtsklick): Zeilen ohne Umbruch und ungekürzt aneinander.
 * @param {{ start: { x: number, y: number }, end: { x: number, y: number } } | undefined} range wie
 *        term.getSelectionPosition(): start einschließlich, end ausschließlich, y Zeile im ganzen Puffer
 * @param {number} cols Spalten des Terminals
 * @param {(y: number, from: number, to: number) => string} readRow Text der Zeile y von Spalte from bis to,
 *        ungekürzt (terminal.js: translateToString(false, from, to))
 * @returns {string} '' bei fehlender oder ungültiger Auswahl
 */
export function singleLineSelection(range, cols, readRow) {
  if (!range || !isCell(range.start) || !isCell(range.end) || !Number.isInteger(cols) || cols <= 0) return '';
  const { start, end } = range;
  let text = ''; // Ende vor dem Anfang: keine Zeile bzw. kein Stück, also ''
  for (let y = start.y; y <= end.y; y++) {
    const from = y === start.y ? Math.min(start.x, cols) : 0;
    const to = y === end.y ? Math.min(end.x, cols) : cols;
    if (to <= from) continue;
    const row = readRow(y, from, to);
    if (typeof row === 'string') text += row;
  }
  return text;
}

/** Ist das Zeichen ein Steuerzeichen, das WT beim Einfügen entfernt? */
function isFilteredControl(code) {
  if (code >= 0x20 && code < 0x7f) return false;
  if (code > 0x9f) return false;
  return code !== 0x09 && code !== 0x0a && code !== 0x0d;
}

/** Einfügetext ohne Steuerzeichen (wie WT FilterStringForPaste, ControlCodes); kein Text → ''. */
export function filterPasteText(text) {
  if (typeof text !== 'string') return '';
  let out = '';
  let start = 0;
  for (let i = 0; i < text.length; i++) {
    if (isFilteredControl(text.charCodeAt(i))) {
      out += text.slice(start, i);
      start = i + 1;
    }
  }
  return start === 0 ? text : out + text.slice(start);
}

/**
 * Was tun mit der Antwort des Hosts auf paste-request ({ type: 'paste', text, hasImage })?
 * @returns {'text' | 'image' | 'empty' | null} 'text' = einfügen, 'image' = nur ein Bild in der Zwischenablage →
 *          Alt+V an Claude (Claude liest das Bild selbst), 'empty' = nichts Brauchbares → emptyPasteSequence,
 *          null = keine Nachricht
 */
export function hostPasteAction(message) {
  if (!message) return null;
  if (typeof message.text === 'string' && message.text !== '') return 'text';
  return message.hasImage === true ? 'image' : 'empty';
}

/**
 * Leeres Einfügen wie WT: bei Bracketed Paste die leere Klammer ESC[200~ESC[201~ (Claude erfährt so, dass eingefügt
 * wurde), sonst nichts ('').
 */
export function emptyPasteSequence(bracketedPasteMode) {
  return bracketedPasteMode ? '\u001b[200~\u001b[201~' : '';
}

/**
 * Alt+V für ein Bild in der Zwischenablage: im win32-input-mode als win32-Sequenz (Drücken und Loslassen von Alt
 * und V), sonst wie xterm.js Alt+V kodiert (ESC v).
 */
export function imagePasteSequence(win32Active) {
  return win32Active ? altVSequence() : '\u001bv';
}
