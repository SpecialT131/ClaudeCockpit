// agent-window-keys.js – Tastenregeln des Agentenfensters (reines Modul ohne DOM)
// Stand: 2026-12-06

import { windowKeyAction } from './cockpit-keys.js';
import { agentWindowTexts } from './texts/agent-window.js';

export const VIEWS = ['tiles', 'list', 'messages', 'history'];

/** Paare des Fußes (Tasten + Wort); die Seite zeichnet je Paar ein kbd.wb-kbd mit dem Wort dahinter. Texte: agentWindowTexts.keys.line. */
const LINE = agentWindowTexts.keys.line;
export const KEY_LINE_PARTS = Object.freeze([LINE.select, LINE.enter, LINE.space, LINE.open, LINE.page, LINE.view, LINE.help]
  .map(p => Object.freeze({ keys: p.keys, word: p.word })));

/** Dieselbe Zeile als Text (title des Fußes). */
export const KEY_LINE = KEY_LINE_PARTS.map(p => `${p.keys} ${p.word}`).join(' · ');

/** Zeilen der Tabelle in Spec 5.8 in deren Reihenfolge, danach Pos1/Ende. Texte: agentWindowTexts.keys.help (Tastennamen je Sprache). */
const HELP = agentWindowTexts.keys.help;
export const KEY_HELP = [HELP.arrows, HELP.enter, HELP.escape, HELP.space, HELP.open, HELP.page, HELP.view, HELP.tab, HELP.help, HELP.close, HELP.guide, HELP.ends]
  .map(h => ({ keys: h.keys, text: h.text }));

const ARROWS = { ArrowLeft: 'left', ArrowRight: 'right', ArrowUp: 'up', ArrowDown: 'down' };

function isTab(ev) {
  return ev.keyCode === 9 || ev.key === 'Tab';
}

function isO(ev) {
  return ev.key === 'o' || ev.key === 'O';
}

/**
 * @param {KeyboardEvent} ev keydown im Agentenfenster
 * @param {{ view: string, inInput?: boolean, inDetail?: boolean, overlay?: null | 'help' | 'peek', guideOpen?: boolean }} ctx
 * @returns {'left'|'right'|'up'|'down'|'home'|'end'|'enter'|'escape'|'peek'|'open-file-arm'|'page-up'|'page-down'|
 *           'next-view'|'prev-view'|'help'|'close'|'swallow'|'guide'|null}
 */
export function windowKey(ev, ctx) {
  if (!ev || ev.type !== 'keydown' || ev.isComposing) return null;
  if (windowKeyAction(ev) === 'close') return 'close';
  if (ev.ctrlKey && !ev.altKey && !ev.metaKey && isTab(ev)) return ev.shiftKey ? 'prev-view' : 'next-view';

  const { view, inInput = false, inDetail = false, overlay = null, guideOpen = false } = ctx || {};
  if (guideOpen && ev.key === 'F6' && !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.repeat) return 'guide';
  const mods = ev.ctrlKey || ev.altKey || ev.metaKey;
  const escape = ev.key === 'Escape' && !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.shiftKey;

  if (view === 'messages' || view === 'history') {
    if (inDetail && !inInput) {
      if (escape) return 'escape';
      if (overlay) return null;
      if (isO(ev) && !mods && !ev.repeat) return 'open-file-arm';
      if (ev.key === '?' && !mods && !ev.repeat) return 'help';
      return null;
    }
    if (escape && overlay) return 'escape';
    if (ev.key === '?' && !mods && !ev.repeat && !inInput && !overlay) return 'help';
    return null;
  }
  if (inInput) return escape ? 'escape' : null;
  if (overlay) {
    if (escape) return 'escape';
    if (overlay === 'peek' && ev.key === ' ' && !mods && !ev.shiftKey && !ev.repeat) return 'peek';
    return null;
  }
  if (inDetail) {
    if (escape) return 'escape';
    if (isO(ev) && !mods && !ev.repeat) return 'open-file-arm';
    if (ev.key === '?' && !mods && !ev.repeat) return 'help';
    return null;
  }

  const plain = !mods && !ev.shiftKey;
  const arrow = ARROWS[ev.key];
  if (arrow && plain) return view === 'tiles' || arrow === 'up' || arrow === 'down' ? arrow : null;
  if (plain && ev.key === 'Home') return 'home';
  if (plain && ev.key === 'End') return 'end';
  if (plain && ev.key === 'PageUp') return 'page-up';
  if (plain && ev.key === 'PageDown') return 'page-down';
  if (ev.repeat && plain && (ev.key === 'Enter' || ev.key === ' ') && (view === 'tiles' || view === 'list')) return 'swallow';
  if (ev.repeat || mods) return null;
  if (plain && ev.key === 'Enter') return 'enter';
  if (plain && ev.key === ' ') return 'peek';
  if (isO(ev)) return 'open-file-arm';
  if (ev.key === '?') return 'help';
  return null;
}

/** keyup von o/O ohne Strg/Alt/Win: jetzt darf die Datei geöffnet werden. Jedes keyup von o/O verwirft die Vormerkung (Seite). */
export function isOpenFileRelease(ev) {
  return !!ev && ev.type === 'keyup' && isO(ev) && !ev.ctrlKey && !ev.altKey && !ev.metaKey;
}

/** Nächste Ansicht, zyklisch über VIEWS. */
export function nextView(view, delta) {
  const n = VIEWS.length;
  const i = Math.max(0, VIEWS.indexOf(view));
  return VIEWS[(((i + delta) % n) + n) % n];
}

function center(r) {
  return { x: (r.left + r.right) / 2, y: (r.top + r.bottom) / 2 };
}

function compare(a, b) {
  return a.d - b.d || a.rect.top - b.rect.top || a.rect.left - b.rect.left;
}

/**
 * Räumlicher Nachbar. Kandidaten: Mitte jenseits der Kante von `from` in Richtung `dir`; zuerst die, die sich quer zur
 * Richtung mit `from` überlappen (nach Abstand in Richtung), sonst nach Abstand der Mitten; gleich weit → kleineres
 * top, dann left.
 * @param {{ key: string, rect: {left:number, top:number, right:number, bottom:number} }} from
 * @param {Array<{ key: string, rect: object }>} candidates
 * @param {'left'|'right'|'up'|'down'} dir
 * @returns {string | null}
 */
export function nearest(from, candidates, dir) {
  const f = from.rect;
  const fc = center(f);
  const horizontal = dir === 'left' || dir === 'right';
  const ahead = [];
  for (const c of candidates) {
    if (c.key === from.key) continue;
    const cc = center(c.rect);
    const beyond = dir === 'right' ? cc.x > f.right : dir === 'left' ? cc.x < f.left : dir === 'down' ? cc.y > f.bottom : cc.y < f.top;
    if (!beyond) continue;
    const r = c.rect;
    const across = horizontal ? r.top < f.bottom && r.bottom > f.top : r.left < f.right && r.right > f.left;
    const gap = dir === 'right' ? r.left - f.right : dir === 'left' ? f.left - r.right : dir === 'down' ? r.top - f.bottom : f.top - r.bottom;
    ahead.push({ key: c.key, rect: r, across, gap: Math.max(0, gap), dc: Math.hypot(cc.x - fc.x, cc.y - fc.y) });
  }
  if (ahead.length === 0) return null;
  const overlapping = ahead.filter(a => a.across);
  const pool = overlapping.length > 0 ? overlapping.map(a => ({ ...a, d: a.gap })) : ahead.map(a => ({ ...a, d: a.dc }));
  pool.sort(compare);
  return pool[0].key;
}

/** Erste Kachel, die senkrecht ganz im Sichtfenster liegt (kleinstes top, dann left); keine → null. */
export function firstFullyVisible(candidates, viewport) {
  let best = null;
  for (const c of candidates) {
    if (c.rect.top < viewport.top || c.rect.bottom > viewport.bottom) continue;
    if (best === null || c.rect.top < best.rect.top || (c.rect.top === best.rect.top && c.rect.left < best.rect.left)) best = c;
  }
  return best === null ? null : best.key;
}
