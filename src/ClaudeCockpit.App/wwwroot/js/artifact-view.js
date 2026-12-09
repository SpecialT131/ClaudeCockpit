// artifact-view.js – Kopf und Fläche der Anzeige claude.ai im Reiter „Artefakte“ der Schublade
// Zweck: Die Anzeige claude.ai ist ein natives WebView2 des Hosts über einer Fläche dieser Seite. Dieses Modul zeigt, solange
//        die Nachricht artifact-view nicht „closed“ meldet, im Reiter „Artefakte“ statt der Liste den Kopf („Liste“, Titel,
//        „Im Browser öffnen“, „Abdocken“) und darunter die Fläche (Platzhalter), deren Rechteck es dem Host meldet
//        (artifact-view-bounds). In der Fläche stehen die Zustände, die die Seite selbst zeichnet: Hinweis vor der ersten
//        Anmeldung mit „Weiter“, „claude.ai lädt …“ (liegt unter dem nativen Fenster, bis claude.ai zeichnet), Fehler mit „Neu
//        laden“ und „Im Browser öffnen“, Sperre mit „Im Browser öffnen“ (Texte: artifact-view-policy.js). Abgedockt steht
//        über der Liste eine Zeile „‹Titel› · Im eigenen Fenster“ mit „Andocken“; die Liste bleibt bedienbar (ein Klick lädt
//        im Fenster).
// Stand: 2026-12-06

import { el, onPress, setAttr, setData, setHidden, setText } from './dom.js';
import {
  HIDDEN_BOUNDS, VIEW_ICONS, VIEW_TEXT, artifactViewBounds, artifactViewState, canUndock, sameBounds, stateView, viewTitle,
} from './artifact-view-policy.js';
import { icon, setIcon } from './icons.js';
import { artifactsTexts as T } from './texts/artifacts.js';

const LABEL = T.window.viewLabel;

/** So lange leuchtet der Kopf nach revealAgain(). */
export const NOTICE_MS = 1600;

/**
 * @param {HTMLElement} panel #sidebar-panel-artifacts
 * @param {{ send: (type: string, fields: object) => void,
 *           sidebar: { isOpen(): boolean, currentTab(): string, open(): void, selectTab(id: string): void, wide(on: boolean): void },
 *           overlays?: { overlaps(rect: object): boolean } | null, doc?: Document, win?: Window | null,
 *           handle?: HTMLElement | null, onListFocus?: (() => void) | null,
 *           onCover?: ((covered: boolean) => void) | null,
 *           setTimer?: (fn: () => void, ms: number) => unknown, clearTimer?: (id: unknown) => void }} deps onCover: die Anzeige belegt den Reiter „Artefakte“ (angedockt) bzw.
 *           gibt ihn frei
 * @returns {{ update(status: object): void, reportBounds(): void, focusBack(): void, reveal(): void,
 *            revealAgain(): boolean }}
 */
export function createArtifactView(panel, {
  send, sidebar, overlays = null, doc = globalThis.document, win = globalThis, handle = null,
  onListFocus = null, onCover = null,
  setTimer = (fn, ms) => globalThis.setTimeout(fn, ms), clearTimer = id => globalThis.clearTimeout(id),
} = {}) {
  // Knopf: Symbol (eigenes Element, aria-hidden) und Wort (button__label); der Name des Knopfs ist das Wort, nie das Symbol.
  // withTitle: der Tooltip nennt das Wort, das der Kopf bei Enge nur sichtbar versteckt.
  const button = (cls, text, iconName = null, withTitle = false) => el('button',
    { className: `button ${cls}`, attrs: withTitle ? { type: 'button', title: text } : { type: 'button' } },
    iconName === null ? null : icon(iconName), el('span', { className: 'button__label', text }));

  // ---------- Gerüst (feste Vorlage) ----------
  const back = button('artifact-view__back', VIEW_TEXT.back, VIEW_ICONS.back);
  const title = el('span', { className: 'artifact-view__title' });
  // „Lädt …“ im Kopf: Während „loading“ deckt das native Fenster die Fläche; fester Zustand running (dreht nur im aktiven
  // Fenster, files.css), nicht angesagt (die Fläche trägt aria-live).
  const loading = el('span', { className: 'artifact-view__loading', attrs: { 'aria-hidden': 'true' } },
    icon('running', { spin: true }), el('span', { className: 'artifact-view__loading-word', text: VIEW_TEXT.loading }));
  setData(loading, 'state', 'running');
  setHidden(loading, true);
  const browser = button('artifact-view__browser', VIEW_TEXT.browser, VIEW_ICONS.browser, true);
  const undock = button('artifact-view__undock', VIEW_TEXT.undock, VIEW_ICONS.undock, true);
  const head = el('div', { className: 'artifact-view__head' }, back, title, loading, browser, undock);

  const symbol = el('span', { className: 'artifact-view__symbol', attrs: { 'aria-hidden': 'true' } });
  const text = el('p', { className: 'artifact-view__text', attrs: { 'aria-live': 'polite' } });
  const consent = button('button--primary artifact-view__consent', VIEW_TEXT.consent);
  const reload = button('artifact-view__reload', VIEW_TEXT.reload, VIEW_ICONS.reload);
  const stateBrowser = button('artifact-view__state-browser', VIEW_TEXT.browser, VIEW_ICONS.browser);
  const actions = el('div', { className: 'artifact-view__actions' }, consent, reload, stateBrowser);
  const box = el('div', { className: 'artifact-view__state' }, symbol, el('div', { className: 'artifact-view__body' }, text, actions));
  const surface = el('div', { className: 'artifact-view__surface' }, box);

  const stripTitle = el('span', { className: 'artifact-view__detached-title' });
  const stripSep = el('span', { className: 'artifact-view__detached-sep', text: '·' });
  const stripText = el('span', { className: 'artifact-view__detached-text', text: VIEW_TEXT.detached });
  const dock = button('artifact-view__dock', VIEW_TEXT.dock, VIEW_ICONS.dock);
  const strip = el('div', { className: 'artifact-view__detached' }, stripTitle, stripSep, stripText, dock);

  const root = el('section', { className: 'artifact-view', attrs: { 'aria-label': LABEL } }, strip, head, surface);
  setHidden(root, true);
  panel.insertBefore(root, panel.firstChild);

  onPress(back, () => send('artifact-view-close', {}));
  onPress(browser, () => send('artifact-view-browser', {}));
  onPress(stateBrowser, () => send('artifact-view-browser', {}));
  onPress(undock, () => send('artifact-view-undock', {}));
  onPress(consent, () => send('artifact-view-consent', {}));
  onPress(reload, () => send('artifact-view-reload', {}));
  onPress(dock, () => send('artifact-view-dock', {}));

  // ---------- Zustand ----------
  let state = artifactViewState(null);
  let pending = false;
  let last = HIDDEN_BOUNDS;
  let noticeTimer = null; // läuft, solange der Kopf leuchtet

  const schedule = fn => {
    if (typeof globalThis.requestAnimationFrame === 'function') globalThis.requestAnimationFrame(fn);
    else fn();
  };
  const rectOf = node => (node && typeof node.getBoundingClientRect === 'function' ? node.getBoundingClientRect() : null);
  const focusOn = node => node.focus({ preventScroll: true });

  /** Liegt node sichtbar in der Wurzel (kein Vorfahr bis zum Reiter verborgen)? */
  function visibleInPanel(node) {
    for (let n = node; n && n !== panel; n = n.parentNode) if (n.hidden) return false;
    return true;
  }

  // ---------- Zeichnen ----------

  function render() {
    const s = state;
    const open = s.phase !== 'closed';
    setHidden(root, !open);
    if (open) setData(panel, 'artifactView', s.docked ? 'docked' : 'detached');
    else if (panel.dataset.artifactView !== undefined) delete panel.dataset.artifactView;
    setHidden(head, !s.docked);
    setHidden(surface, !s.docked);
    setHidden(strip, !(open && s.detached));

    const name = viewTitle(s);
    setText(title, name);
    setAttr(title, 'title', name);
    setText(stripTitle, name);
    setAttr(stripTitle, 'title', name);
    setHidden(undock, !canUndock(s.phase));
    setHidden(loading, !(open && s.phase === 'loading'));

    const view = stateView(s.phase, s.reason);
    setHidden(box, view === null);
    if (view !== null) {
      setData(box, 'level', view.level);
      setIcon(symbol, view.icon);
      setText(text, view.text);
      setHidden(consent, !view.actions.includes('consent'));
      setHidden(reload, !view.actions.includes('reload'));
      setHidden(stateBrowser, !view.actions.includes('browser'));
    }
  }

  /** Der Knopf mit dem Fokus ist verschwunden: angedockt „Liste“, abgedockt „Andocken“, zu die Liste. */
  function refocus() {
    if (state.docked) focusOn(back);
    else if (state.phase !== 'closed' && state.detached) focusOn(dock);
    else if (onListFocus) onListFocus();
  }

  /** Aufleuchten beenden (Zeit um, zu oder abgedockt). */
  function endNotice() {
    if (noticeTimer !== null) clearTimer(noticeTimer);
    noticeTimer = null;
    if (root.dataset.noticed !== undefined) delete root.dataset.noticed;
  }

  function startNotice() {
    if (noticeTimer !== null) clearTimer(noticeTimer);
    setData(root, 'noticed', 'true');
    noticeTimer = setTimer(() => {
      noticeTimer = null;
      endNotice();
    }, NOTICE_MS);
  }

  // ---------- Fläche ----------

  function flush() {
    let bounds;
    try {
      bounds = artifactViewBounds({
        placeholder: state.docked ? rectOf(surface) : null,
        handle: rectOf(handle),
        sidebarOpen: sidebar.isOpen() === true,
        tab: sidebar.currentTab(),
        overlaps: overlays ? rect => overlays.overlaps(rect) : null,
      });
    } catch {
      bounds = HIDDEN_BOUNDS; // nicht lesbar: lieber verborgen
    }
    if (sameBounds(bounds, last)) return;
    last = bounds;
    send('artifact-view-bounds', { visible: bounds.visible, x: bounds.x, y: bounds.y, width: bounds.width, height: bounds.height });
  }

  /** Meldet die Fläche im nächsten Bild (gebündelt; gesendet nur bei Änderung). */
  function reportBounds() {
    if (pending) return;
    pending = true;
    schedule(() => {
      pending = false;
      flush();
    });
  }

  if (typeof globalThis.ResizeObserver === 'function') new globalThis.ResizeObserver(() => reportBounds()).observe(surface);
  if (win && typeof win.addEventListener === 'function') win.addEventListener('resize', () => reportBounds());

  return {
    /** Nachricht artifact-view des Hosts (Phase, Schlüssel, Titel, abgedockt, Grund). */
    update(message) {
      const before = state;
      const next = artifactViewState(message);
      const active = doc ? doc.activeElement : null;
      const inView = !!active && root.contains(active);
      const inList = !!active && !inView && panel.contains(active);
      state = next;
      render();
      if (!next.docked) endNotice();
      if (next.docked !== before.docked) {
        sidebar.wide(next.docked);
        if (onCover) onCover(next.docked);
      }
      if (next.docked && (!before.docked || next.key !== before.key)) {
        sidebar.open();
        sidebar.selectTab('artifacts');
      }
      if (next.docked && inList) focusOn(back);
      else if (inView && !visibleInPanel(active)) refocus();
      reportBounds();
    },
    reportBounds,
    reveal() {
      if (state.phase !== 'closed' && state.detached) return;
      sidebar.open();
      sidebar.selectTab('artifacts');
    },
    /**
     * artifact-view-focus „reveal“: Link auf das schon angedockt offene Artefakt. Zeigt es und lässt den Kopf kurz aufleuchten.
     * @returns {boolean} true: die Seite wird gezeigt (Hinweis „schon offen“); false: zu oder abgedockt (nichts getan), lädt, Fehler …
     */
    revealAgain() {
      if (!state.docked) return false;
      sidebar.open();
      sidebar.selectTab('artifacts');
      startNotice();
      return state.phase === 'shown';
    },
    /** artifact-view-focus „back“ (Umschalt+F6 in der Anzeige): „Liste“, abgedockt „Andocken“. */
    focusBack() {
      if (state.docked) focusOn(back);
      else if (state.phase !== 'closed' && state.detached) focusOn(dock);
    },
  };
}
