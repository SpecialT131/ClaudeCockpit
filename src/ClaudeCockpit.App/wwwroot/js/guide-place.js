// guide-place.js – reine Lage-Rechnung der Hinweis-Blase
// Zweck: Wo die Blase neben ihrem Ziel liegt und wohin der Pfeil zeigt: übernommen aus place() im Mockup, als reine Funktion mit top0 = 0 (kein Fensterrahmen).
// Stand: 2026-12-04

export const GUIDE_GAP = 12;
export const GUIDE_MARGIN = 8;
export const GUIDE_EDGE = 18;
export const GUIDE_MAX_WIDTH = 336;
export const GUIDE_MIN_VIEW = Object.freeze({ w: 300, h: 220 });

const TALL_TOP = 8;
const TALL_ARROW = 26;

const ORDERS = Object.freeze({
  right: ['right', 'left', 'below', 'above'],
  left: ['left', 'right', 'below', 'above'],
  below: ['below', 'above', 'right', 'left'],
  above: ['above', 'below', 'left', 'right'],
});

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

/** Breite der Blase: höchstens 336, im kleinen Fenster Fensterbreite − 16. */
export function guideWidth(viewW) {
  return Math.min(GUIDE_MAX_WIDTH, viewW - 2 * GUIDE_MARGIN);
}

/** Umschließendes Rechteck mehrerer Rechtecke; leere Liste → null. */
export function unionRect(rects) {
  let u = null;
  for (const r of rects) {
    if (!r) continue;
    u = u === null
      ? { left: r.left, top: r.top, right: r.right, bottom: r.bottom }
      : { left: Math.min(u.left, r.left), top: Math.min(u.top, r.top), right: Math.max(u.right, r.right), bottom: Math.max(u.bottom, r.bottom) };
  }
  return u;
}

/**
 * Lage der Blase: { side: 'wait' } oder { side, x, y, width, ax?, ay? }; `ax` (unten/oben) bzw. `ay` (rechts/links) ist die Lage
 * des Pfeils in der Blase. side: 'right'|'left'|'below'|'above'|'none'.
 */
export function placeGuide({ target, height, view, side = null, align = null, tall = false }) {
  const W = view.w;
  const H = view.h;
  if (W < GUIDE_MIN_VIEW.w || H < GUIDE_MIN_VIEW.h) return { side: 'wait' };
  const M = GUIDE_MARGIN;
  const G = GUIDE_GAP;
  const E = GUIDE_EDGE;
  const width = guideWidth(W);
  const t = target;
  const cx = (t.left + t.right) / 2;
  const cy = (t.top + t.bottom) / 2;
  for (const s of ORDERS[side] ?? ORDERS.right) {
    if (s === 'right' || s === 'left') {
      const x = s === 'right' ? t.right + G : t.left - G - width;
      if (x < M || x + width > W - M) continue;
      let y;
      let ay;
      if (tall) {
        y = clamp(t.top + TALL_TOP, M, H - M - height);
        ay = TALL_ARROW;
        if (y + ay < t.top || y + ay > t.bottom) continue;
      } else {
        y = clamp(cy - height / 2, M, H - M - height);
        ay = cy - y;
        if (ay < E || ay > height - E) continue;
      }
      return { side: s, x, y, width, ay };
    }
    const y = s === 'below' ? t.bottom + G : t.top - G - height;
    if (y < M || y + height > H - M) continue;
    let x = align === 'end' ? t.right - width + 24 : align === 'start' ? Math.min(t.left - 12, cx - 40) : cx - width / 2;
    x = clamp(x, M, W - M - width);
    const ax = cx - x;
    if (ax < E || ax > width - E) continue;
    return { side: s, x, y, width, ax };
  }
  return { side: 'none', x: clamp(cx - width / 2, M, W - M - width), y: cy < H / 2 ? H - M - height : M, width };
}
