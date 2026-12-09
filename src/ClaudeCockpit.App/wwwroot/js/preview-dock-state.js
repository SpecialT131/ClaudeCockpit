// preview-dock-state.js – Zustand einer Vorschau-Ansicht beim Ab- und Andocken
// Zweck: Rein, ohne DOM. dockState macht aus Ansicht, Quelle, Lesestelle, Sprungmarke und Suche eines Vorschau-Reiters
//        (pane.snapshot in preview-pane.js) den Zustand state = { view, diffSource, line, offset, top, left, end, anchor,
//        query } der Nachrichten preview-undock und preview-dock; requestFromState macht aus einem
//        Zustand des Hosts (preview-docked, preview-init) die Anfrage eines Reiters (openTab mit request.pos). Dazu die
//        festen Texte der Knöpfe in der Kopfzeile der Vorschau (DOCK_OUT auf der Hauptseite, DOCK_IN im Vorschaufenster).
// Stand: 2026-12-06

import { previewTexts as T } from './texts/preview.js';

/** Namen der Symbole (ICONS in icons.js) der Knöpfe „Abdocken“ und „Andocken“; das Symbol steht im eigenen Element. */
export const DOCK_ICONS = Object.freeze({ out: 'release', in: 'reframe' });
export const DOCK_OUT = Object.freeze({ text: T.dock.undockText, title: T.dock.undockTitle, label: T.dock.undockText, icon: DOCK_ICONS.out });
export const DOCK_IN = Object.freeze({ text: T.dock.dockText, title: T.dock.dockTitle, label: T.dock.dockText, icon: DOCK_ICONS.in });

/** Höchste Zeile. */
export const MAX_LINE = 10000000;
const MAX_OFFSET = 100000;
const MAX_PIXELS = 10000000;
const MAX_TEXT = 200;
const KINDS = ['doc', 'text', 'program', 'unknown'];
// Steuerzeichen wie char.IsControl im Host: C0, DEL und C1.
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;

const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const finite = value => typeof value === 'number' && Number.isFinite(value);

/** Abgerundet und in min–max geklemmt; keine endliche Zahl → fallback. */
const clamped = (value, min, max, fallback) => (finite(value) ? Math.min(max, Math.max(min, Math.floor(value))) : fallback);

/** Zeile 1–10 000 000 oder null (unter 1 gibt es keine Zeile). */
function lineOf(value) {
  if (!finite(value)) return null;
  const line = Math.floor(value);
  return line < 1 ? null : Math.min(MAX_LINE, line);
}

const offsetOf = value => clamped(value, 0, MAX_OFFSET, 0);
const topOf = value => clamped(value, 0, MAX_PIXELS, null);
const leftOf = value => clamped(value, 0, MAX_PIXELS, 0);
const textOf = value => (typeof value === 'string' && value.length >= 1 && value.length <= MAX_TEXT ? value : null);
const anchorOf = value => (textOf(value) !== null && !CONTROL.test(value) ? value : null);

// Strenge Prüfer für Nachrichten des Hosts und Datei-Links:
// dieselben Grenzen wie oben, aber ohne Abrunden und Klemmen – ein Wert außerhalb ist ungültig (null).
/** Ganze Zeile 1–MAX_LINE oder null. */
export const validLine = value => (Number.isInteger(value) && value >= 1 && value <= MAX_LINE ? value : null);
/** Suchtext 1–200 Zeichen oder null. */
export const validQuery = textOf;
/** Sprungmarke 1–200 Zeichen ohne Steuerzeichen oder null. */
export const validAnchor = anchorOf;
const viewOf = value => (value === 'changes' ? 'changes' : 'preview');
const sourceOf = value => (value === 'head' ? 'head' : 'session');

/**
 * Zustand einer Ansicht für preview-undock und preview-dock.
 * @param {{ mode?: string, diffSource?: string, pos?: object | null, anchor?: string | null, query?: string | null }} [input]
 * @returns {{ view: string, diffSource: string, line: number | null, offset: number, top: number | null, left: number,
 *             end: boolean, anchor: string | null, query: string | null }}
 */
export function dockState(input) {
  const { mode, diffSource, pos, anchor, query } = isObject(input) ? input : {};
  const state = {
    view: viewOf(mode), diffSource: sourceOf(diffSource),
    line: null, offset: 0, top: null, left: 0, end: false, anchor: null, query: textOf(query),
  };
  let posAnchor = null;
  if (isObject(pos)) {
    if (pos.kind === 'anchor' && isObject(pos.anchor)) {
      state.line = lineOf(pos.anchor.line);
      state.offset = offsetOf(pos.anchor.offset);
      state.left = leftOf(pos.left);
    } else if (pos.kind === 'anchor') {
      posAnchor = anchorOf(pos.id);
    } else if (pos.kind === 'line') {
      state.line = lineOf(pos.line);
    } else if (pos.kind === 'end') {
      state.end = true;
    } else if (pos.kind === 'top') {
      state.top = topOf(pos.top);
      state.left = leftOf(pos.left);
    }
  }
  state.anchor = anchorOf(anchor) ?? posAnchor;
  return state;
}

/**
 * Anfrage eines Reiters (openTab) aus dem Zustand des Hosts.
 * @param {string} path
 * @param {string | null} kind
 * @param {unknown} state
 * @returns {{ path: string, kind: string | null, view: string, diffSource: string, pos: object | null,
 *             anchor: string | null, query: string | null }}
 */
export function requestFromState(path, kind, state) {
  const request = {
    path, kind: KINDS.includes(kind) ? kind : null,
    view: 'preview', diffSource: 'session', pos: null, anchor: null, query: null,
  };
  if (!isObject(state)) return request;
  request.view = viewOf(state.view);
  request.diffSource = sourceOf(state.diffSource);
  request.anchor = anchorOf(state.anchor);
  request.query = textOf(state.query);
  const line = lineOf(state.line);
  const top = topOf(state.top);
  const left = leftOf(state.left);
  if (state.end === true) request.pos = { kind: 'end' };
  else if (line !== null) request.pos = { kind: 'anchor', anchor: { line, offset: offsetOf(state.offset) }, left };
  else if (top !== null) request.pos = { kind: 'top', top, left };
  return request;
}

/**
 * Lesestelle einer Anfrage (request.pos) mit denselben Grenzen wie dockState; unvollständig oder ungültig → null.
 * @param {unknown} pos
 * @returns {{ kind: 'end' } | { kind: 'line', line: number } | { kind: 'anchor', anchor: { line: number, offset: number },
 *           left: number } | { kind: 'top', top: number, left: number } | null}
 */
export function requestPos(pos) {
  if (!isObject(pos)) return null;
  switch (pos.kind) {
    case 'end':
      return { kind: 'end' };
    case 'line': {
      const line = lineOf(pos.line);
      return line === null ? null : { kind: 'line', line };
    }
    case 'anchor': {
      const line = isObject(pos.anchor) ? lineOf(pos.anchor.line) : null;
      return line === null ? null : { kind: 'anchor', anchor: { line, offset: offsetOf(pos.anchor.offset) }, left: leftOf(pos.left) };
    }
    case 'top': {
      const top = topOf(pos.top);
      return top === null ? null : { kind: 'top', top, left: leftOf(pos.left) };
    }
    default:
      return null;
  }
}
