// text-view.js – Text-Ansicht eines Vorschau-Reiters: Zeilennummern, Text, markierte Zeile, Lesestelle
// Zweck: createTextView(body, { flavor }) zeichnet den Inhalt einer Antwort preview (Text mit Nummern ab firstLine) in
//        .preview__body, setzt die Markierung einer Zeile (Inhaltstreffer), liest und setzt die Lesestelle nach
//        Zeilennummer und liefert der Suche im Reiter (preview-find.js) ihre Quelle. Gegenstück zur Markdown-Ansicht: preview-pane.js wählt die Ansicht nach viewMode und spricht beide gleich an.
//        Die Aufbereitung (Zeilen, Einfärbung, Lesestelle) kommt rein aus preview-text.js.
// Stand: 2026-12-06

import { el, setHidden, setText } from './dom.js';
import { isAtBottom } from './detail-format.js';
import { formatInteger } from './agent-states.js';
import { COLORIZE_MAX_CHARS, anchorOf, breakPictures, colorize, createLocator, scrollTopFor, toLines } from './preview-text.js';
import { previewTexts as T } from './texts/preview.js';

const LINE_HEIGHT_FALLBACK = 18;

let lineHeightPx = 0; // einmal gemessen (alle Reiter einer Seite haben dieselbe Zeilenhöhe)

const sameContent = (a, b) => !!a && !!b && a.text === b.text && a.firstLine === b.firstLine;

/** Liegt die Zeile top/height senkrecht nicht ganz im sichtbaren Teil von body? */
const outsideRows = (body, top, height) => top < body.scrollTop || top + height > body.scrollTop + body.clientHeight;

/**
 * Waagerechter Überstand des Bereichs über den sichtbaren Teil von body rechts der stehenden Nummern (inset): < 0 links
 * heraus, > 0 rechts heraus, 0 ganz drin oder nicht messbar.
 */
function overhang(body, inset, range) {
  if (!range || typeof range.getBoundingClientRect !== 'function' || typeof body.getBoundingClientRect !== 'function') return 0;
  const rect = range.getBoundingClientRect();
  const box = body.getBoundingClientRect();
  const left = box.left + inset;
  if (rect.left < left) return rect.left - left;
  if (rect.right > box.right) return rect.right - box.right;
  return 0;
}

/**
 * Rollt body so, dass ein Treffer im Blick steht: senkrecht nach top/height (liegt er außerhalb, steht er danach auf
 * einem Drittel der Höhe), waagerecht nach dem Rechteck des Bereichs (inset = Breite der stehenden Nummern links).
 * @param {HTMLElement} body
 * @param {{ top: number, height: number, inset?: number }} box
 * @param {Range | null} range
 */
export function revealInBody(body, { top, height, inset = 0 }, range) {
  if (outsideRows(body, top, height)) {
    body.scrollTop = Math.max(0, top - Math.floor(body.clientHeight / 3));
  }
  const side = overhang(body, inset, range);
  if (side < 0) body.scrollLeft -= -side + 24;
  else if (side > 0) body.scrollLeft += side + 24;
}

// offsetWidth der Nummern ist auf ganze Pixel gerundet, das Rechteck des Bereichs nicht: Ein Treffer am Zeilenanfang
// stünde sonst je nach Schriftbreite um Bruchteile eines Pixels „links heraus“. Bis zu einem Pixel Überstand gilt deshalb als im Blick.
const SUBPIXEL = 1;

/**
 * Steht ein Treffer ganz im Blick von body (dieselben Maße wie revealInBody, waagerecht bis SUBPIXEL Überstand)? Für die
 * mitgegebene Suche ohne Bildlauf.
 * @param {HTMLElement} body
 * @param {{ top: number, height: number, inset?: number }} box
 * @param {Range | null} range
 */
export function isInBody(body, { top, height, inset = 0 }, range) {
  return !outsideRows(body, top, height) && Math.abs(overhang(body, inset, range)) <= SUBPIXEL;
}

/**
 * @param {HTMLElement} body div.preview__body des Reiters (eigener Bildlauf, Bezug von offsetTop)
 * @param {{ flavor?: 'json' | 'xml' | 'log' | 'plain', markNumber?: boolean }} [options] Art des Texts (textFlavor aus
 *        file-kinds.js); markNumber: die Markierung trägt die Zeilennummer (Zentrale)
 */
export function createTextView(body, { flavor = 'plain', markNumber = false } = {}) {
  let lines = [];
  let firstLine = 1;
  let gutter = null;
  let text = null;
  let markNode = null;
  let segments = [];
  let locate = null;
  let drawn = null;
  let markLine = null;

  function lineHeight() {
    if (lineHeightPx > 0) return lineHeightPx;
    if (text && typeof globalThis.getComputedStyle === 'function') {
      const value = parseFloat(globalThis.getComputedStyle(text).lineHeight);
      if (value > 0) lineHeightPx = value;
    }
    return lineHeightPx > 0 ? lineHeightPx : LINE_HEIGHT_FALLBACK;
  }

  const textTop = () => (text && Number.isFinite(text.offsetTop) ? text.offsetTop : 0);

  /** Maße der Zeile eines Treffers für revealInBody und isInBody (inset = Breite der stehenden Nummern). */
  function boxOf(hit) {
    const height = lineHeight();
    return { top: textTop() + scrollTopFor(hit.line, height, firstLine), height, inset: gutter ? gutter.offsetWidth : 0 };
  }

  function placeMark() {
    if (!markNode) return;
    const last = lines.length > 0 ? lines[lines.length - 1].no : firstLine - 1;
    const shown = markLine !== null && markLine >= firstLine && markLine <= last;
    setHidden(markNode, !shown);
    if (shown) markNode.style.setProperty('--preview-mark-index', String(markLine - firstLine));
    if (markNumber) setText(markNode, shown ? String(markLine) : '');
  }

  function draw(content) {
    lines = toLines(content.text, content.firstLine);
    firstLine = Number.isInteger(content.firstLine) && content.firstLine >= 1 ? content.firstLine : 1;
    const colored = (flavor === 'json' || flavor === 'xml') && content.text.length <= COLORIZE_MAX_CHARS;
    markNode = el('div', { className: 'preview__mark', attrs: { 'aria-hidden': 'true' } });
    markNode.hidden = true;
    gutter = el('pre', { className: 'preview__gutter', attrs: { 'aria-hidden': 'true' } },
      lines.map(line => line.no).join('\n'), markNode);
    text = el('pre', { className: 'preview__text' });
    segments = [];
    let buffer = '';
    const flush = () => {
      if (buffer === '') return;
      const node = document.createTextNode(buffer);
      text.append(node);
      segments.push(node);
      buffer = '';
    };
    const state = {};
    lines.forEach((line, index) => {
      if (index > 0) buffer += '\n';
      if (colored) {
        for (const part of colorize(line.text, flavor, state)) {
          if (part.cls === '') {
            buffer += breakPictures(part.text);
            continue;
          }
          flush();
          const node = document.createTextNode(breakPictures(part.text));
          text.append(el('span', { className: `code-${part.cls}` }, node));
          segments.push(node);
        }
      } else {
        buffer += breakPictures(line.text);
      }
      if (line.more > 0) {
        flush();
        const more = T.line.more({ n: formatInteger(line.more) });
        text.append(el('span', {
          className: 'preview__cut',
          attrs: { title: T.line.cutTitle({ more }) },
          dataset: { more },
        }));
      }
    });
    flush();
    body.replaceChildren(el('div', { className: 'preview__lines' }, gutter, text));
    locate = createLocator(segments.map(node => node.data.length));
    placeMark();
  }

  /** Lesestelle aus dem sichtbaren Bildlauf. */
  function position() {
    if (flavor === 'log' && isAtBottom(body.scrollTop, body.scrollHeight, body.clientHeight)) return { kind: 'end' };
    return { kind: 'anchor', anchor: anchorOf(body.scrollTop - textTop(), lineHeight(), firstLine), left: body.scrollLeft };
  }

  function restore(pos) {
    if (!pos) return;
    if (pos.kind === 'end') {
      body.scrollTop = body.scrollHeight;
    } else if (pos.kind === 'line') {
      const top = textTop() + scrollTopFor(pos.line, lineHeight(), firstLine);
      body.scrollTop = Math.max(0, top - Math.floor((body.clientHeight || 0) / 3));
      body.scrollLeft = 0;
    } else if (pos.kind === 'anchor') {
      const kept = pos.anchor.line >= firstLine ? pos.anchor.offset : 0;
      body.scrollTop = textTop() + scrollTopFor(pos.anchor.line, lineHeight(), firstLine) + kept;
      body.scrollLeft = pos.left ?? 0;
    } else {
      body.scrollTop = pos.top ?? 0;
      body.scrollLeft = pos.left ?? 0;
    }
  }

  const findSource = {
    get lines() {
      return lines;
    },
    rangeFor(hit) {
      if (typeof document.createRange !== 'function' || !locate) return null;
      const line = lines[hit.line - firstLine];
      if (!line) return null;
      const range = document.createRange();
      const start = line.offset + hit.start;
      const a = locate(start);
      const b = locate(start + hit.length - 1);
      range.setStart(segments[a.index], a.offset);
      range.setEnd(segments[b.index], b.offset + 1);
      return range;
    },
    reveal(hit, range) {
      revealInBody(body, boxOf(hit), range);
    },
    /** Zeilen im Blick, auch angeschnittene (Nummern der Datei), oder null ohne Text. */
    visibleLines() {
      if (lines.length === 0) return null;
      const height = lineHeight();
      const top = body.scrollTop - textTop();
      const bottom = top + (body.clientHeight || 0);
      const last = lines[lines.length - 1].no;
      return {
        first: firstLine + Math.max(0, Math.floor(top / height)),
        last: Math.min(last, firstLine + Math.ceil(bottom / height) - 1),
      };
    },
    /** Steht der Treffer ganz im Blick (Zeile senkrecht, Bereich waagerecht rechts der Nummern)? */
    isVisible(hit, range) {
      return isInBody(body, boxOf(hit), range);
    },
  };

  return {
    type: 'text',
    /** Zeichnet den Inhalt; false = gleicher Text und gleiches firstLine wie zuletzt (nichts neu gezeichnet). */
    render(content) {
      if (sameContent(drawn, content)) return false;
      draw(content);
      drawn = content;
      return true;
    },
    /** Markierte Zeile (Inhaltstreffer) oder null; gilt auch für späteres Neuzeichnen. */
    mark(line) {
      markLine = Number.isInteger(line) ? line : null;
      placeMark();
    },
    position,
    restore,
    topLine(pos) {
      const at = pos === undefined ? position() : pos;
      return at && at.kind === 'anchor' ? at.anchor.line : firstLine;
    },
    editorLine(pos) {
      if (lines.length === 0) return 1;
      const last = lines[lines.length - 1].no;
      const line = pos === undefined
        ? anchorOf(body.scrollTop - textTop(), lineHeight(), firstLine).line
        : (pos && pos.kind === 'anchor' ? pos.anchor.line : firstLine);
      return Math.min(Math.max(line, firstLine), last);
    },
    findSource,
    get lines() {
      return lines;
    },
    get firstLine() {
      return firstLine;
    },
    /** pre.preview__text (Strg+A markiert nur ihn). */
    get textElement() {
      return text;
    },
  };
}
