// central-roll.js – Rollfläche der Bereiche „Dateien“ und „Aufgaben“ der Zentrale in der Anordnung untereinander
// Zweck: Untereinander (Detailseite unter 880 px breit) rollen Kopf, Leisten und Werkzeugleiste mit der Rollfläche, die Teilung
//        aus Liste und Detail ist so hoch wie die sichtbare Fläche (CSS der Bereiche). Weil die Bereiche überall
//        focus({ preventScroll: true }) nutzen, folgt die Rollfläche dem Fokus hier selbst:
//          - Fokus in der Teilung (Liste, Detail, Vorschau) → bis zur Teilung rollen;
//          - Fokus in Kopf, Leisten oder Werkzeugleiste → an den Anfang, wenn das Ziel dort ganz zu sehen ist; sonst (Kopf höher
//            als die Fläche, z. B. zwei Leisten bei Zoom 200 %) nur so weit, dass es zu sehen ist.
//        Beim Mausklick setzt der Browser den Fokus schon beim pointerdown; gerollt wird dann erst nach dem Loslassen (nach dem
//        click), sonst läge beim mouseup eine andere Zeile unter dem Zeiger und der Klick träfe die Liste statt der Zeile.
//        Nebeneinander gibt es nichts zu rollen (scrollWithin begrenzt auf 0 … scrollHeight − clientHeight).
//        Doppelklick: Rollt der erste Klick die Fläche (oder verkleinert er die Liste), landet der zweite
//        Klick eines Doppelklicks an derselben Stelle des Bildschirms auf einer anderen Zeile – Windows zählt den Doppelklick nach
//        Zeit und Abstand des Zeigers, nicht nach dem Element. pinMultiClick (followFocus hängt es mit an) hält deshalb jeden
//        weiteren Druck derselben Folge (detail ≥ 2) am Ziel des ersten Drucks: Landet er woanders, verhindert es das mousedown
//        (der Fokus bleibt), verwirft click und dblclick in der Fangphase und schickt sie noch einmal an das Ziel des ersten
//        Drucks – die Bereiche handeln dann genau wie ohne Verschiebung (Klick wählt, Doppelklick öffnet bzw. klappt). Lag der
//        erste Druck nicht auf einem bedienbaren Teil der Fläche (außerhalb, leere Stelle) oder ist sein Ziel weg, verborgen oder
//        inert, geht nichts weiter.
//          - Der erste Druck gilt nur für seine Folge. Umgelenkt werden click und dblclick nur, wenn das mousedown derselben
//            Folge gesehen wurde und verrutscht war (ein künstliches dblclick eines Rauchtests nach einem echten Klick bleibt bei
//            seinem Ziel). Vergessen wird der erste Druck, sobald der Fokus in einen Rahmen (iframe) geht – dessen Drücke sieht
//            die Seite nicht –, beim Fensterwechsel (blur) und wenn seit dem letzten Druck der Folge mehr als SEQUENCE_MS vergangen
//            sind (die größte Doppelklickzeit, die Windows zulässt: SetDoubleClickTime begrenzt auf 5000 ms).
//          - Nach dem ersten Druck auf einem bedienbaren Teil trägt die Fläche data-pin="hold"; central.css nimmt Rahmen darin
//            dann die Zeigerereignisse (pointer-events: none), sodass der zweite Druck eines Doppelklicks auf der Markdown-Vorschau
//            in der Seite landet und dem ersten gilt. Frei wird sie nach HOLD_MS (über der üblichen Doppelklickzeit von 500 ms),
//            sobald der Zeiger mehr als MOVE_PX vom ersten Druck wegrückt (dann folgt kein Doppelklick mehr; Windows nimmt 4 px),
//            mit dem dblclick und mit einem ersten Druck außerhalb.
//          - Die Kopie geht nur an ein Ziel, das noch dargestellt ist (Layout-Box über getClientRects, also nicht per CSS
//            verborgen wie das Detail hinter dem offenen Formular) – an das innere Ziel des ersten Drucks, solange es in der Fläche
//            hängt, sonst an seine Zeile bzw. sein Steuerelement.
// Stand: 2026-11-23

import { scrollWithin } from './dom.js';

/**
 * Bedienbare Teile, an denen ein Druck „landet“: Zeilen (role treeitem, tabindex) und Steuerelemente. Ein zweiter Druck auf
 * einem anderen solchen Teil als der erste gilt als verschoben.
 */
const SPOT = 'button, a, input, select, textarea, label, summary, [role="treeitem"], [role="radio"], [role="tab"], [role="menuitem"], [tabindex]';

/** Hat `node` eine Layout-Box? (wie hasBox in dom.js: getClientRects, sonst Breite oder Höhe ungleich 0) */
function hasBox(node, rect) {
  if (typeof node.getClientRects === 'function') return node.getClientRects().length > 0;
  return rect.right - rect.left !== 0 || rect.bottom - rect.top !== 0;
}

/** Wird `node` noch dargestellt? */
function rendered(node) {
  return typeof node.getClientRects !== 'function' || node.getClientRects().length > 0;
}

const finite = value => (Number.isFinite(value) ? value : 0);

/** Platz am Rand für Rahmen und Fokusring eines Ziels im Kopf (Ring 2 px mit Abstand, Rahmen des Suchfelds; px). */
const RING = 8;

/** Höchstens so lange nach dem letzten Druck gehört ein Druck noch zur Folge. */
export const SEQUENCE_MS = 5000;

/** So lange nach dem ersten Druck nehmen Rahmen in der Fläche keinen Druck an. */
export const HOLD_MS = 600;

/** Weiter weg vom ersten Druck kann kein Doppelklick mehr folgen (px; Windows: SM_CXDOUBLECLK, 4 px). */
const MOVE_PX = 4;

/**
 * Lässt die Rollfläche `box` dem Fokus folgen und hält Doppelklicks am ersten Druck (pinMultiClick).
 * @param {Element} box Rollfläche (untereinander overflow-y: auto)
 * @param {{ split: Element, tops?: Element[], doc?: Document, defer?: (fn: () => void) => void }} options
 *   split: die Teilung; tops: Kopf, Leisten, Werkzeugleiste; doc: für pointerup/pointercancel; defer: nach dem click ausführen.
 */
export function followFocus(box, { split, tops = [], doc = globalThis.document, defer = fn => setTimeout(fn, 0) } = {}) {
  if (!box || !split || typeof box.addEventListener !== 'function') return;
  let pressed = false; // eine Maustaste ist in der Rollfläche gedrückt
  let pending = null; // Ziel des Fokus, das beim Loslassen gerollt wird

  /**
   * Fokus im Kopf: an den Anfang, wenn das Ziel dort samt Fokusring ganz zu sehen ist; sonst nur bis an den nächsten Rand, mit
   * RING Platz für Rahmen und Fokusring.
   */
  const toTop = target => {
    const rect = typeof target.getBoundingClientRect === 'function' ? target.getBoundingClientRect() : null;
    if (rect && hasBox(target, rect) && typeof box.getBoundingClientRect === 'function') {
      const view = box.getBoundingClientRect();
      const current = finite(box.scrollTop);
      const height = finite(box.clientHeight);
      const start = finite(rect.top) - (finite(view.top) + finite(box.clientTop)) + current;
      const end = start + (finite(rect.bottom) - finite(rect.top));
      if (end + RING > height) {
        let next = current;
        if (start - RING < current) next = start - RING;
        else if (end + RING > current + height) next = end + RING - height;
        next = Math.min(Math.max(0, next), Math.max(0, finite(box.scrollHeight) - height));
        if (next !== current) box.scrollTop = next;
        return;
      }
    }
    if (box.scrollTop !== 0) box.scrollTop = 0;
  };

  const roll = target => {
    if (!target) return;
    if (split.contains(target)) scrollWithin(box, split, { block: 'start', inline: null });
    else if (tops.some(node => node && node.contains(target))) toTop(target);
  };

  const release = () => {
    if (!pressed) return;
    pressed = false;
    const target = pending;
    pending = null;
    if (target) defer(() => roll(target));
  };

  box.addEventListener('pointerdown', () => {
    pressed = true;
    pending = null;
  }, true);
  if (doc && typeof doc.addEventListener === 'function') {
    doc.addEventListener('pointerup', release, true);
    doc.addEventListener('pointercancel', release, true);
  }
  box.addEventListener('focusin', ev => {
    const target = ev ? ev.target : null;
    if (pressed) pending = target;
    else roll(target);
  });
  pinMultiClick(box, { doc });
}

/**
 * Hält jeden weiteren Druck einer Klickfolge (detail ≥ 2) in `box` am Ziel des ersten Drucks.
 * @param {Element} box
 * @param {{ doc?: Document, win?: Window | null, makeEvent?: ((type: string, init: object) => Event | null) | null,
 *   now?: () => number }} [options]
 *   makeEvent: baut das Ereignis, das noch einmal an das Ziel des ersten Drucks geht (Standard: MouseEvent der Seite).
 */
export function pinMultiClick(box, { doc = globalThis.document, win = undefined, makeEvent = null, now = () => Date.now() } = {}) {
  if (!box || typeof box.addEventListener !== 'function') return;
  let first; // undefined: noch kein erster Druck; null: erster Druck außerhalb von box; sonst { target, spot, x, y, last }
  let strayDown = false; // das mousedown dieser Folge war verrutscht (nur dann werden click und dblclick umgelenkt)
  let replaying = false;
  let holdTimer = null; // solange gesetzt, steht data-pin="hold" (Rahmen nehmen keinen Druck an)

  const clicks = ev => (ev && Number.isFinite(ev.detail) ? ev.detail : 0);
  const primary = ev => !ev || ev.button === undefined || ev.button === 0;
  const inside = node => !!node && typeof box.contains === 'function' && box.contains(node);
  const spotOf = node => {
    const hit = node && typeof node.closest === 'function' ? node.closest(SPOT) : null;
    return hit && inside(hit) ? hit : null;
  };
  /** Ein weiterer Druck derselben Folge, der nicht am Teil des ersten Drucks landet. */
  const stray = ev => first !== undefined && inside(ev.target) && spotOf(ev.target) !== (first ? first.spot : null);

  /** Rahmen in der Fläche nehmen wieder Drücke an. */
  const release = () => {
    if (holdTimer !== null) clearTimeout(holdTimer);
    holdTimer = null;
    if (box.dataset && box.dataset.pin !== undefined) delete box.dataset.pin;
  };
  /** bis zum Ende der Folge nimmt kein Rahmen in der Fläche den nächsten Druck (central.css). */
  const hold = () => {
    if (holdTimer !== null) clearTimeout(holdTimer);
    if (box.dataset && box.dataset.pin !== 'hold') box.dataset.pin = 'hold';
    holdTimer = setTimeout(release, HOLD_MS);
  };
  /** Die Folge ist vorbei (Fokus im Rahmen, Fensterwechsel, zu lange her); ein späterer Druck gilt nicht mehr dem alten Ziel. */
  const forget = () => {
    first = undefined;
    strayDown = false;
    release();
  };

  const build = (type, init) => {
    if (typeof makeEvent === 'function') return makeEvent(type, init);
    const view = doc && doc.defaultView ? doc.defaultView : globalThis;
    const Ctor = view && typeof view.MouseEvent === 'function' ? view.MouseEvent : null;
    return Ctor ? new Ctor(type, init) : null;
  };

  /**
   * Träfe ein Druck das Ziel jetzt noch? Nicht, wenn es oder ein Vorfahr verborgen oder inert ist (z. B. der Kopf, während das
   * Formular offen ist) – dispatchEvent liefe sonst an inert vorbei –, und nicht ohne Layout-Box.
   */
  const hittable = node => {
    for (let n = node; n && n !== doc; n = n.parentNode) {
      if (n.hidden === true || n.inert === true || (typeof n.hasAttribute === 'function' && n.hasAttribute('inert'))) return false;
    }
    return rendered(node);
  };

  /** Ziel der Kopie: das innere Ziel des ersten Drucks, solange es in der Fläche hängt, sonst seine Zeile; beide noch zu treffen. */
  const replayTarget = () => {
    if (!first || !first.spot) return null;
    if (inside(first.target) && hittable(first.target)) return first.target;
    return inside(first.spot) && hittable(first.spot) ? first.spot : null;
  };

  /** click bzw. dblclick noch einmal an das Ziel des ersten Drucks (nur, wenn es ein bedienbarer Teil ist und noch zu treffen). */
  const replay = ev => {
    const target = replayTarget();
    if (!target || typeof target.dispatchEvent !== 'function') return;
    const copy = build(ev.type, { bubbles: true, cancelable: true, composed: true, detail: clicks(ev), button: 0, buttons: 0,
      clientX: first.x, clientY: first.y, ctrlKey: !!ev.ctrlKey, shiftKey: !!ev.shiftKey, altKey: !!ev.altKey, metaKey: !!ev.metaKey });
    if (!copy) return;
    replaying = true;
    try {
      target.dispatchEvent(copy);
    } finally {
      replaying = false;
    }
  };

  box.addEventListener('mousedown', ev => {
    if (replaying || !primary(ev)) return;
    const at = now();
    if (first && at - first.last > SEQUENCE_MS) forget(); // so lange her gehört kein Druck mehr zur Folge
    if (clicks(ev) <= 1) {
      first = { target: ev.target, spot: spotOf(ev.target), x: finite(ev.clientX), y: finite(ev.clientY), last: at };
      strayDown = false;
      if (first.spot) hold(); // der zweite Druck landet nicht im Rahmen der Vorschau
      else release();
      return;
    }
    if (first) first.last = at;
    strayDown = stray(ev);
    if (strayDown) ev.preventDefault(); // kein Fokus auf die fremde Zeile, keine Wortauswahl
  }, true);
  if (doc && typeof doc.addEventListener === 'function') {
    // Ein erster Druck außerhalb von box beginnt eine Folge, die keiner Zeile in box gilt.
    doc.addEventListener('mousedown', ev => {
      if (!replaying && primary(ev) && clicks(ev) <= 1 && !inside(ev.target)) {
        first = null;
        strayDown = false;
        release();
      }
    }, true);
    // Drücke im Rahmen sieht die Seite nicht – mit dem Fokus im Rahmen ist der erste Druck vergessen.
    doc.addEventListener('focusin', ev => {
      if (ev && ev.target && ev.target.tagName === 'IFRAME') forget();
    }, true);
    // rückt der Zeiger vom ersten Druck weg, folgt kein Doppelklick mehr – die Rahmen nehmen gleich wieder an.
    doc.addEventListener('pointermove', ev => {
      if (holdTimer === null || !first || !ev) return;
      if (Math.abs(finite(ev.clientX) - first.x) > MOVE_PX || Math.abs(finite(ev.clientY) - first.y) > MOVE_PX) release();
    }, true);
  }
  const view = win === undefined ? (doc && doc.defaultView ? doc.defaultView : null) : win;
  if (view && typeof view.addEventListener === 'function') view.addEventListener('blur', () => forget()); // Fensterwechsel
  const pin = ev => {
    if (ev.type === 'dblclick' && !replaying) release(); // der Doppelklick ist da
    if (replaying || !primary(ev) || (ev.type === 'click' && clicks(ev) < 2) || !strayDown || !stray(ev)) return;
    ev.preventDefault();
    ev.stopPropagation();
    replay(ev);
    if (ev.type === 'dblclick') strayDown = false;
  };
  box.addEventListener('click', pin, true);
  box.addEventListener('dblclick', pin, true);
}
