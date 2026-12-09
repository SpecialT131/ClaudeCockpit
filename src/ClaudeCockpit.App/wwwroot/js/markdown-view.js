// markdown-view.js – gerenderte Markdown-Ansicht eines Vorschau-Reiters im Sandbox-Rahmen
// Zweck: createMarkdownView(frame, handlers) zeigt das Ergebnis von markdown-render.js (render) im iframe des Reiters:
//        srcdoc aus frameDocument (eigene CSP, Stile, Thema der Seite), nach jedem load Empfänger auf dem Dokument
//        des Rahmens (Links, Tasten, Klicks), Bilder als Blob-URL (die Seite fragt sie über preview-pane.js beim Host
//        an), Lesestelle über das Neuladen, Suche im Reiter mit Markierungen im Rahmen, Sprungmarken. Gegenstück zur
//        Text-Ansicht (text-view.js); preview-pane.js spricht beide gleich an (type, position, restore, findSource).
// Stand: 2026-12-06

import { MAX_IMAGES_PER_DOC, frameDocument } from './markdown-render.js';
import { findInSegments } from './preview-text.js';
import { previewTexts as T } from './texts/preview.js';

const SHOW_TEXT = 4; // NodeFilter.SHOW_TEXT
const SANDBOX = 'allow-same-origin';
const HIGHLIGHT_ALL = 'preview-find';
const HIGHLIGHT_ACTIVE = 'preview-find-active';
const ANCHOR_MARGIN = 8;
const IMAGE_HOLD_MS = 3000;
const TOO_MANY_IMAGES = T.images.tooMany({ max: MAX_IMAGES_PER_DOC });
const BROKEN_IMAGE = T.images.unreadable;
const NO_RESULTS = Object.freeze({ resultIndex: -1, resultCount: 0 });
const SPACES = /[\t\n\v\f\r]/g;

const pageTheme = () => {
  const root = typeof document !== 'undefined' ? document.documentElement : null;
  return root && root.dataset && root.dataset.theme === 'light' ? 'light' : 'dark';
};

/** Gestaltung der Seite (data-surface): „central“, „cockpit“ oder null. */
const pageSurface = () => {
  const root = typeof document !== 'undefined' ? document.documentElement : null;
  const surface = root && root.dataset ? root.dataset.surface : null;
  return surface === 'central' || surface === 'cockpit' ? surface : null;
};

/** Schema des Terminals der Seite (data-term-scheme, page-entry.js): „werkbank“, „windows“ oder null (ohne gültiges Attribut). */
const pageTermScheme = () => {
  const root = typeof document !== 'undefined' ? document.documentElement : null;
  const scheme = root && root.dataset ? root.dataset.termScheme : null;
  return scheme === 'werkbank' || scheme === 'windows' ? scheme : null;
};

const before = (a, b) => a.startIndex < b.startIndex || (a.startIndex === b.startIndex && a.startOffset < b.startOffset);

/**
 * @param {HTMLIFrameElement} frame Rahmen des Reiters (sandbox="allow-same-origin" schon gesetzt)
 * @param {{ onLink?: (link: object) => void, onImageNeeded?: (image: object) => void, onKey?: (ev: KeyboardEvent) => void,
 *           onPointerDown?: () => void, onLoad?: () => void, now?: () => number, surface?: string | null }} [handlers]
 */
export function createMarkdownView(frame, { onLink, onImageNeeded, onKey, onPointerDown, onLoad, now = () => Date.now(), surface = null } = {}) {
  let current = null; // zuletzt gezeigtes Ergebnis von render
  let displayed = null; // Ergebnis, dessen Dokument gerade im Rahmen steht (Links)
  let doc = null;
  let win = null;
  let loaded = false;
  let disposed = false;
  let images = new Map(); // Kennung (I<n>) → img im Dokument
  let anchors = null; // Kennung → Überschrift im Dokument (anchorNode, je load neu)
  let wanted = null; // Lesestelle, die beim nächsten load bzw. Zeigen gilt
  let last = null; // letzte sichtbare Lesestelle
  let held = null; // zuletzt gesetzte Lesestelle, die nachladende Bilder erneut setzen
  let heldUntil = 0;
  let findQuery = '';
  let searched = null; // Dokument, in dem hits und ranges gesucht wurden
  let hits = [];
  let ranges = [];
  let active = -1;
  let unshown = false; // aktiver Treffer still gewählt (keepView) und nicht im Blick: das erste „Weiter“ zeigt ihn
  let results = NO_RESULTS;

  const rendered = () => typeof frame.getClientRects !== 'function' || frame.getClientRects().length > 0;
  // Das HTML kommt nur in einen Rahmen mit genau dieser Sandbox.
  const sandboxed = () => typeof frame.getAttribute === 'function' && frame.getAttribute('sandbox') === SANDBOX;
  const live = () => ({ kind: 'top', top: win.scrollY || 0, left: win.scrollX || 0 });
  const showing = () => loaded && !!win && rendered();

  // ---------- Empfänger im Dokument des Rahmens ----------

  function linkOf(target) {
    const anchor = target && typeof target.closest === 'function' ? target.closest('a, [data-link]') : null;
    if (!anchor) return { anchor: null, link: null };
    const id = anchor.getAttribute('data-link');
    const links = displayed && Array.isArray(displayed.links) ? displayed.links : [];
    return { anchor, link: id ? links.find(link => link.id === id) ?? null : null };
  }

  function rejectDrag(ev) {
    ev.preventDefault();
    if (ev.dataTransfer) ev.dataTransfer.dropEffect = 'none';
  }

  function follow(ev, allowed) {
    const { anchor, link } = linkOf(ev.target);
    if (!anchor) return;
    ev.preventDefault();
    if (allowed && link && onLink) onLink(link);
  }

  const listeners = {
    click: ev => follow(ev, true),
    auxclick: ev => follow(ev, ev.button === 1),
    keydown: ev => {
      if (ev.key === 'Enter' && !ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey && !ev.isComposing && !ev.repeat) {
        const { anchor, link } = linkOf(ev.target);
        if (anchor && anchor.hasAttribute && anchor.hasAttribute('data-link')) {
          ev.preventDefault();
          if (link && onLink) onLink(link);
        }
      }
      held = null;
      if (onKey) onKey(ev);
    },
    pointerdown: () => {
      held = null;
      if (onPointerDown) onPointerDown();
    },
    submit: ev => ev.preventDefault(),
    // Ablegen ganz abgewiesen (Dateien wie file-drop.js, hier auch Links und Text): im Rahmen gibt es kein Ziel, ohne
    // preventDefault navigierte Chromium zur Datei bzw. zum Link.
    dragenter: rejectDrag,
    dragover: rejectDrag,
    drop: ev => ev.preventDefault(),
    wheel: () => { held = null; },
    load: () => { if (held && now() < heldUntil) apply(held); }, // Bilder (load steigt nicht auf: Erfassung)
  };

  const onScroll = () => {
    if (loaded && rendered()) last = live();
  };

  function attach() {
    for (const [type, fn] of Object.entries(listeners)) doc.addEventListener(type, fn, true);
    win.addEventListener('scroll', onScroll);
  }

  function detach() {
    if (doc) for (const [type, fn] of Object.entries(listeners)) doc.removeEventListener(type, fn, true);
    if (win) win.removeEventListener('scroll', onScroll);
  }

  // ---------- Lesestelle ----------

  /** Überschrift mit der Kennung (die erste); die Liste baut sich einmal je Dokument auf, nicht je Bild oder Sprung. */
  function anchorNode(id) {
    if (anchors === null) {
      anchors = new Map();
      for (const node of Array.from(doc.querySelectorAll('[data-anchor]'))) {
        const key = node.getAttribute('data-anchor');
        if (!anchors.has(key)) anchors.set(key, node);
      }
    }
    return anchors.get(id) ?? null;
  }

  function apply(pos) {
    if (!pos || !win || typeof win.scrollTo !== 'function') return;
    if (pos.kind === 'anchor') {
      const target = anchorNode(pos.id);
      if (!target) return;
      win.scrollTo(0, Math.max(0, target.getBoundingClientRect().top + (win.scrollY || 0) - ANCHOR_MARGIN));
    } else {
      win.scrollTo(pos.left ?? 0, pos.top ?? 0);
    }
    // Die gesetzte Stelle ist sofort die letzte sichtbare; das scroll-Ereignis kommt erst später. Sonst nähme ein
    // restore(null) direkt danach (Zeigen des Reiters nach einer Sprungmarke, views.open) den Sprung zurück.
    if (rendered()) last = live();
  }

  /** Setzt eine gewünschte (sonst die letzte sichtbare) Lesestelle, sobald der Rahmen geladen und sichtbar ist. */
  function flush() {
    if (!showing()) return;
    const pos = wanted ?? last;
    wanted = null;
    if (!pos) return;
    apply(pos);
    held = pos;
    heldUntil = now() + IMAGE_HOLD_MS;
  }

  // ---------- Bilder ----------

  function blockImage(img, reason) {
    const span = doc.createElement('span');
    span.className = 'md-img-blocked';
    span.setAttribute('title', T.images.blocked({ reason: reason || T.images.unknownReason }));
    span.textContent = img.getAttribute('alt') || T.images.alt;
    img.replaceWith(span);
  }

  function setImage(id, blobUrl, reason) {
    const img = images.get(id);
    if (!img) return;
    if (typeof blobUrl === 'string' && blobUrl.startsWith('blob:')) {
      img.addEventListener('error', () => {
        if (images.get(id) !== img) return;
        images.delete(id);
        blockImage(img, BROKEN_IMAGE);
      });
      img.src = blobUrl;
      return;
    }
    images.delete(id);
    blockImage(img, reason);
  }

  function requestImages() {
    images = new Map();
    for (const img of Array.from(doc.querySelectorAll('img[data-img]'))) images.set(img.getAttribute('data-img'), img);
    const list = current && Array.isArray(current.images) ? current.images : [];
    list.forEach((image, index) => {
      if (index < MAX_IMAGES_PER_DOC) {
        if (onImageNeeded) onImageNeeded(image);
      } else {
        setImage(image.id, null, TOO_MANY_IMAGES);
      }
    });
  }

  // ---------- Suche ----------

  function registry() {
    const css = win && win.CSS;
    return css && css.highlights && typeof win.Highlight === 'function' ? css.highlights : null;
  }

  function paint() {
    const reg = registry();
    if (!reg) return;
    if (ranges.length === 0) {
      reg.delete(HIGHLIGHT_ALL);
      reg.delete(HIGHLIGHT_ACTIVE);
      return;
    }
    const all = new win.Highlight();
    for (const range of ranges) all.add(range);
    reg.set(HIGHLIGHT_ALL, all);
    const focused = new win.Highlight();
    if (ranges[active]) focused.add(ranges[active]);
    focused.priority = 1;
    reg.set(HIGHLIGHT_ACTIVE, focused);
  }

  function compute() {
    const nodes = [];
    const walker = doc.createTreeWalker(doc.body, SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) nodes.push(node);
    hits = findInSegments(nodes.map(node => node.data.replace(SPACES, ' ')), findQuery);
    searched = doc;
    ranges = hits.map(hit => {
      const range = doc.createRange();
      range.setStart(nodes[hit.startIndex], hit.startOffset);
      range.setEnd(nodes[hit.endIndex], hit.endOffset);
      return range;
    });
  }

  /** Erster Treffer, der unten in den Blick reicht (0, wenn keiner). */
  function firstInView() {
    const index = ranges.findIndex(range => range.getBoundingClientRect().bottom > 0);
    return index < 0 ? 0 : index;
  }

  function atOrAfter(hit) {
    const index = hits.findIndex(other => !before(other, hit));
    return index < 0 ? 0 : index;
  }

  /** Nächster waagerecht rollender Block um den Bereich (Codeblock, Tabelle) oder null. */
  function scrollerOf(range) {
    for (let node = range.startContainer && range.startContainer.parentNode; node && node !== doc.body; node = node.parentNode) {
      if (node.scrollWidth > node.clientWidth && typeof node.getBoundingClientRect === 'function') return node;
    }
    return null;
  }

  /** Steht der Bereich ganz im Blick: senkrecht im Fenster des Rahmens, waagerecht in seinem rollenden Block? */
  function wholeInView(range) {
    const rect = range.getBoundingClientRect();
    if (rect.top < 0 || rect.bottom > (win.innerHeight || 0)) return false;
    const scroller = scrollerOf(range);
    if (!scroller) return true;
    const box = scroller.getBoundingClientRect();
    return rect.left >= box.left && rect.right <= box.right;
  }

  /**
   * Aktiver Treffer der mitgegebenen Suche ohne Bildlauf: der erste ganz sichtbare ab dem ersten, der
   * unten in den Blick reicht; sonst dieser (keiner: der erste); inView = der gewählte steht ganz im Blick.
   */
  function quietChoice() {
    const from = ranges.findIndex(range => range.getBoundingClientRect().bottom > 0);
    if (from < 0) return { index: 0, inView: false };
    const height = win.innerHeight || 0;
    for (let i = from; i < ranges.length; i++) {
      if (ranges[i].getBoundingClientRect().top >= height) break;
      if (wholeInView(ranges[i])) return { index: i, inView: true };
    }
    return { index: from, inView: false };
  }

  /** Bildlauf zum aktiven Treffer: liegt er außerhalb, steht er danach in der Mitte; waagerecht im rollenden Block. */
  function reveal() {
    const range = ranges[active];
    if (!range || !rendered()) return;
    const rect = range.getBoundingClientRect();
    const height = win.innerHeight || 0;
    if (rect.top < 0 || rect.bottom > height) {
      win.scrollTo(win.scrollX || 0, Math.max(0, (win.scrollY || 0) + rect.top - (height - (rect.height || 0)) / 2));
    }
    const node = scrollerOf(range);
    if (!node) return;
    const box = node.getBoundingClientRect();
    if (rect.left < box.left) node.scrollLeft -= box.left - rect.left + 24;
    else if (rect.right > box.right) node.scrollLeft += rect.right - box.right + 24;
  }

  function report() {
    results = { resultIndex: active, resultCount: hits.length };
    return results;
  }

  function clearFind() {
    findQuery = '';
    hits = [];
    ranges = [];
    active = -1;
    unshown = false;
    results = NO_RESULTS;
    if (loaded) paint();
  }

  function find(query, { direction = 1, incremental = false, keepView = false } = {}) {
    const text = typeof query === 'string' ? query : '';
    if (text === '') {
      clearFind();
      return results;
    }
    if (!loaded) {
      findQuery = text;
      return results;
    }
    if (keepView === true) {
      // Mitgegebene Suche aus einem Zustand mit Lesestelle: wählen, markieren, nicht rollen.
      findQuery = text;
      compute();
      const chosen = hits.length === 0 ? { index: -1, inView: false } : quietChoice();
      active = chosen.index;
      unshown = active >= 0 && !chosen.inView;
      paint();
      return report();
    }
    // Erstes „Weiter“ danach: den still gewählten Treffer zeigen, statt ihn zu überspringen (außer er steht schon im Blick).
    const showHeld = unshown && text === findQuery && !incremental && direction > 0 && searched === doc && !!ranges[active] &&
      !wholeInView(ranges[active]);
    unshown = false;
    if (showHeld) {
      paint();
      reveal();
      return report();
    }
    const previous = hits[active];
    if (text !== findQuery || incremental || searched !== doc) {
      findQuery = text;
      compute();
      if (hits.length === 0) active = -1;
      else if (incremental && previous) active = atOrAfter(previous);
      else active = firstInView();
      if (direction < 0 && !incremental && active >= 0) active = (active - 1 + hits.length) % hits.length;
    } else if (hits.length > 0) {
      active = (active + direction + hits.length) % hits.length;
    }
    paint();
    reveal();
    return report();
  }

  /** Nach dem Neuladen: dieselbe Suche im neuen Dokument, aktiver Treffer nach Nummer, kein Bildlauf. */
  function refreshFind(query) {
    if (typeof query === 'string' && query !== '') findQuery = query;
    if (findQuery === '' || !loaded) return results;
    const previous = active;
    compute();
    if (hits.length === 0) active = -1;
    else active = previous >= 0 ? Math.min(previous, hits.length - 1) : firstInView();
    paint();
    return report();
  }

  // ---------- Laden ----------

  function syncTheme() {
    if (!loaded || !doc || !doc.documentElement) return;
    doc.documentElement.setAttribute('data-theme', pageTheme());
    const scheme = pageTermScheme();
    if (scheme !== null) doc.documentElement.setAttribute('data-term-scheme', scheme);
  }

  function handleLoad() {
    if (disposed) return;
    const nextDoc = frame.contentDocument;
    const nextWin = frame.contentWindow;
    if (!nextDoc || !nextWin || !nextDoc.body) return;
    let href = '';
    try {
      href = String(nextWin.location.href);
    } catch {
      href = '';
    }
    if (href !== 'about:srcdoc') return; // nie leer eingehängt; ein abgebrochenes about:blank zählt nicht
    detach();
    doc = nextDoc;
    win = nextWin;
    anchors = null;
    attach();
    loaded = true;
    displayed = current;
    hits = [];
    ranges = [];
    syncTheme();
    flush();
    requestImages();
    if (onLoad) onLoad();
  }

  frame.addEventListener('load', handleLoad);

  const observer = typeof MutationObserver === 'function' && typeof document !== 'undefined' && document.documentElement
    ? new MutationObserver(syncTheme)
    : null;
  if (observer) observer.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme', 'data-term-scheme'] });

  /** Lesestelle: sichtbar aus dem Bildlauf, sonst die gewünschte bzw. letzte sichtbare. */
  function position() {
    if (showing()) return live();
    return wanted ?? last ?? { kind: 'top', top: 0, left: 0 };
  }

  /**
   * Kennung der letzten Überschrift [data-anchor], deren Oberkante höchstens ANCHOR_MARGIN unter dem oberen Rand des
   * Rahmens liegt (nach einem Sprung steht sie genau dort; unter 1 px Rundung beim Bildlauf mit Zoom zählt mit). Null
   * vor dem load, verdeckt (keine Boxen, alle Oberkanten 0) und ohne solche Überschrift.
   */
  function topAnchor() {
    if (!showing() || !doc) return null;
    let id = null;
    for (const node of Array.from(doc.querySelectorAll('[data-anchor]'))) {
      if (node.getBoundingClientRect().top < ANCHOR_MARGIN + 1) id = node.getAttribute('data-anchor');
    }
    return id;
  }

  const findSource = { find, refreshFind, clearFind };

  return {
    type: 'markdown',
    /**
     * Zeigt ein Ergebnis von render; keepScroll hält die Lesestelle über das Neuladen (Datei geändert). false: nichts
     * gesetzt – nach dispose, ohne Ergebnis oder wenn dem Rahmen sandbox="allow-same-origin" fehlt.
     */
    show(next, { keepScroll = false } = {}) {
      if (disposed || !next || !sandboxed()) return false;
      wanted = keepScroll ? position() : null;
      if (!keepScroll) last = null;
      held = null;
      current = next;
      loaded = false;
      frame.srcdoc = frameDocument(next.html, pageTheme(), { surface: surface ?? pageSurface(), termScheme: pageTermScheme() });
      return true;
    },
    setImage,
    find,
    refreshFind,
    clearFind,
    findSource,
    scrollToAnchor(id) {
      if (typeof id !== 'string' || id === '') return;
      wanted = { kind: 'anchor', id };
      flush();
    },
    focus() {
      if (typeof frame.focus === 'function') frame.focus({ preventScroll: true });
      if (loaded && win && typeof win.focus === 'function') win.focus();
    },
    position,
    topAnchor,
    /** Setzt eine Lesestelle (null: nur die gemerkte), sobald der Rahmen geladen und sichtbar ist (Zeigen des Reiters). */
    restore(pos) {
      if (pos) wanted = pos;
      flush();
    },
    get loaded() {
      return loaded;
    },
    dispose() {
      if (disposed) return;
      disposed = true;
      detach();
      frame.removeEventListener('load', handleLoad);
      if (observer) observer.disconnect();
      images = new Map();
      hits = [];
      ranges = [];
    },
  };
}
