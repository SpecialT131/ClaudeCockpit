// view-tabs.js – Reiterleiste über dem Terminal: „Terminal“ und je offener Datei ein Reiter. Reiter kommen vor die angehefteten
//                Nutzungsbalken (.usage-bars, das letzte Kind der Leiste), und revealTab rechnet deren Breite mit.
// Zweck: createViewTabs(elements, options) baut die Reiter der Dateien in #view-tabs, schaltet zwischen Terminal und
//        Vorschau um und setzt den Fokus. Die Regeln (Kennungen, Höchstzahl, Nachbar beim Schließen, Strg+Tab,
//        Beschriftung) kommen aus view-tabs-policy.js (createTabs, tabLabels); den Inhalt der Vorschau baut
//        preview-pane.js (pane). Tasten außerhalb der Leiste entscheidet cockpit-keys.js (main.js, handleCockpitKey).
// Stand: 2026-12-09

import { el, setAttr, setText, setHidden } from './dom.js';
import { setIcon } from './icons.js';
import { TERMINAL_TAB, USAGE_TAB, tabLabels } from './view-tabs-policy.js';
import { tabKeyAction } from './detail-format.js';
import { fileKind, pathKey } from './file-kinds.js';
import { chordRelease } from './cockpit-keys.js';
import { previewTexts as T } from './texts/preview.js';

// Abzeichen am Reiter „Terminal“: Zustandsname (zugleich Name in ICONS) → Text für Leser und Tooltip.
const BADGE = {
  waiting: T.tabs.badgeWaiting,
  done: T.tabs.badgeDone,
};
// Art-Symbol der Datei-Reiter (Name in ICONS) nach fileKind; alles andere zeigt „text“.
const KIND_ICON = { doc: 'markdown', program: 'program' };
const ARROW_STEP = 0.8; // ein Klick auf einen Pfeil rollt um diesen Teil der sichtbaren Breite
const LINE_PX = 16; // Rollen der Leiste bei Rad-Angaben in Zeilen (deltaMode 1)

/**
 * @param {{ bar: HTMLElement, terminalTab: HTMLButtonElement, badge: HTMLElement, badgeText: HTMLElement,
 *           layer: HTMLElement, terminal?: HTMLElement }} elements
 * @param {{ tabs: ReturnType<import('./view-tabs-policy.js').createTabs>, pane: object, focusTerminal: () => void,
 *           onActivated?: (id: string) => void, onLimit?: () => void,
 *           onDetachedOpen?: (id: string, request: object) => void }} options
 */
export function createViewTabs(elements, {
  tabs, pane, focusTerminal, onActivated, onLimit, onDetachedOpen, onUsageOpen, onUsageClose, onUsageUndock, onUsageReset, focusUsage,
}) {
  const { bar, terminalTab, badge, badgeText, layer, terminal } = elements;
  const arrowLeft = elements.arrowLeft ?? null;
  const arrowRight = elements.arrowRight ?? null;
  const usage = elements.usage ?? null; // fester Reiter „Nutzung“: { root, tab, close, layer }
  const doc = elements.doc ?? globalThis.document;
  const win = elements.win ?? globalThis.window;
  const records = new Map(); // id → { root, main, label, close }
  let release = null; // Warten auf das Loslassen eines Kürzels (focus 'release'): { cancel, code }
  let parked = null; // blur hat das Warten abgebrochen, der Fokus liegt noch auf „Terminal“: { cancel }
  let usageDetached = false; // die Nutzung steht in einem eigenen Fenster

  const isTerminal = id => id === TERMINAL_TAB;
  const isUsage = id => id === USAGE_TAB;
  const tabButton = id => (isTerminal(id) ? terminalTab : isUsage(id) ? usage?.tab ?? null : records.get(id)?.main ?? null);
  const visualOf = id => (isTerminal(id) ? terminalTab : isUsage(id) ? usage?.root ?? null : records.get(id)?.root ?? null);

  /** Die Nutzungsbalken in der Leiste (null im Schein-DOM der Tests ohne querySelector). */
  const usageAnchor = () => (typeof bar.querySelector === 'function' ? bar.querySelector('.wb-guide-slot--term') ?? bar.querySelector('.usage-bars') : null);
  /** Die Nutzungsbalken selbst (Breite für revealTab und die Einrückung), nie der Platz des Hinweises. */
  const usageBarsNode = () => (typeof bar.querySelector === 'function' ? bar.querySelector('.usage-bars') : null);

  /** Platz für das Symbol vor dem Namen eines Reiters (das Symbol selbst baut icons.js). */
  function iconSlot(name) {
    const slot = el('span', { className: 'view-tab__icon' });
    setIcon(slot, name);
    return slot;
  }

  /** Die Breite eines Elements, wenn sie bekannt ist (sonst 0: kein Layout im Schein-DOM, verborgenes Element). */
  const widthOf = node => (node && Number.isFinite(node.offsetWidth) ? node.offsetWidth : 0);

  function buildTab(id, path) {
    const label = el('span', { className: 'view-tab__label' });
    const main = el('button', {
      className: 'view-tab__main',
      attrs: { type: 'button', role: 'tab', id: `view-tab-${id}`, 'aria-selected': 'false', 'aria-controls': 'preview-layer', tabindex: '-1' },
      on: { click: () => activate(id, { focus: 'view' }) },
    }, iconSlot(KIND_ICON[fileKind(path ?? '')] ?? 'text'), label);
    const close = el('button', {
      className: 'view-tab__close',
      attrs: { type: 'button', tabindex: '-1', title: T.tabs.closeTitle },
      on: { click: () => closeTab(id) },
    });
    setIcon(close, 'close', { size: 'small' });
    const root = el('div', {
      className: 'view-tab view-tab--file',
      attrs: { role: 'presentation' },
      dataset: { tab: id },
      on: {
        // Mittelklick: kein Rollen (mousedown ohne Standardaktion), Schließen beim Loslassen (auxclick).
        mousedown: ev => { if (ev.button === 1) ev.preventDefault(); },
        auxclick: ev => {
          if (ev.button !== 1) return;
          ev.preventDefault();
          closeTab(id);
        },
      },
    }, main, close);
    const record = { root, main, label, close };
    records.set(id, record);
    // Der rechte Pfeil und die Nutzungsbalken (usage-bars.js) bleiben die letzten Kinder der Leiste: neue Reiter davor einfügen.
    bar.insertBefore(root, arrowRight ?? usageAnchor());
    return record;
  }

  /** Beschriftung aller Reiter (gleiche Namen bekommen den Ordner, auch nach dem Schließen eines anderen). */
  function refreshLabels() {
    for (const { id, label, title } of tabLabels(tabs.list)) {
      const record = records.get(id);
      if (!record) continue;
      setText(record.label, label);
      setAttr(record.main, 'title', title);
      setAttr(record.close, 'aria-label', T.tabs.closeLabel({ label }));
    }
    updateArrows(); // die Breite der Reiter hat sich geändert
  }

  /**
   * Pfeile nur an den Kanten, an denen die Leiste überläuft (scrollLeft > 0: links, Ende nicht erreicht: rechts); ohne Maße
   * (Schein-DOM) beide verborgen. Dazu die Breiten von „Terminal“ und den Balken für die Lage der Pfeile in cockpit.css.
   */
  function updateArrows() {
    if (arrowLeft === null && arrowRight === null) return;
    const known = [bar.clientWidth, bar.scrollWidth, bar.scrollLeft].every(Number.isFinite);
    if (arrowLeft !== null) setHidden(arrowLeft, !(known && bar.scrollLeft > 1));
    if (arrowRight !== null) setHidden(arrowRight, !(known && bar.scrollLeft + bar.clientWidth < bar.scrollWidth - 1));
    if (bar.style && typeof bar.style.setProperty === 'function') {
      bar.style.setProperty('--view-tabs-left-inset', `${widthOf(terminalTab)}px`);
      bar.style.setProperty('--view-tabs-right-inset', `${widthOf(usageBarsNode())}px`);
    }
  }

  /** Klick auf einen Pfeil: um 80 % der sichtbaren Breite rollen (nie unter 0; den oberen Rand begrenzt der Browser). */
  function scrollByArrow(direction) {
    if (!Number.isFinite(bar.clientWidth)) return;
    bar.scrollLeft = Math.max(0, bar.scrollLeft + direction * Math.round(bar.clientWidth * ARROW_STEP));
    updateArrows();
  }

  /** aria-selected, rollender tabindex und Kennzeichen des aktiven Reiters. */
  function markActive(activeId) {
    for (const id of tabs.order) {
      const selected = id === activeId;
      const button = tabButton(id);
      setAttr(button, 'aria-selected', selected ? 'true' : 'false');
      setAttr(button, 'tabindex', selected ? '0' : '-1');
      visualOf(id).classList.toggle('view-tab--active', selected);
    }
  }

  /** Aktiven Reiter waagerecht in den Blick (nur scrollLeft; „Terminal“ ist angeheftet und verdeckt den Rand links). */
  function revealTab(id) {
    if (isTerminal(id)) return;
    const node = visualOf(id);
    if (!node || !Number.isFinite(node.offsetLeft) || !Number.isFinite(node.offsetWidth) || !Number.isFinite(bar.clientWidth)) return;
    // Links verdecken „Terminal“ und der linke Pfeil (sichtbar nur bei gerollter Leiste) den Rand, rechts die Balken und der rechte Pfeil.
    const pinned = widthOf(terminalTab) + widthOf(arrowLeft);
    const covered = widthOf(usageBarsNode()) + widthOf(arrowRight);
    const left = node.offsetLeft - pinned;
    const right = node.offsetLeft + node.offsetWidth;
    const visible = bar.clientWidth - covered;
    if (left < bar.scrollLeft) bar.scrollLeft = Math.max(0, left);
    else if (right > bar.scrollLeft + visible) bar.scrollLeft = right - visible;
  }

  function cancelRelease() {
    if (release === null) return;
    release.cancel();
    release = null;
  }

  function unpark() {
    if (parked === null) return;
    parked.cancel();
    parked = null;
  }

  /** Nach blur des Fensters während des Wartens: Fokus bleibt auf „Terminal“, bis das Fenster zurückkommt. */
  function park() {
    unpark();
    // Setzt der Nutzer den Fokus selbst woanders hin, gilt seine Wahl (2a-F11); der Browser gibt „Terminal“ beim
    // Zurückkehren den Fokus wieder (focusin auf dem Reiter selbst), das hebt das Parken nicht auf.
    const onFocusIn = ev => { if (ev.target !== terminalTab) unpark(); };
    doc.addEventListener('focusin', onFocusIn);
    parked = { cancel: () => doc.removeEventListener('focusin', onFocusIn) };
  }

  /** Fokus erst nach dem Loslassen aller Tasten von key in die aktive Ansicht (nur, wenn er dann noch in der Leiste steht). */
  function focusOnRelease(key) {
    cancelRelease();
    if (!doc || typeof doc.addEventListener !== 'function') return;
    const watch = chordRelease(key);
    const onKeyUp = ev => {
      if (!watch.up(ev)) return;
      cancelRelease();
      if (bar.contains(doc.activeElement)) applyFocus(tabs.active, 'view');
    };
    const onBlur = () => {
      cancelRelease();
      if (doc.activeElement === terminalTab) park();
    };
    doc.addEventListener('keyup', onKeyUp, true);
    if (win && typeof win.addEventListener === 'function') win.addEventListener('blur', onBlur);
    release = {
      code: key && typeof key.code === 'string' ? key.code : null,
      cancel() {
        doc.removeEventListener('keyup', onKeyUp, true);
        if (win && typeof win.removeEventListener === 'function') win.removeEventListener('blur', onBlur);
      },
    };
  }

  /** Fokus in die Ansicht eines Reiters außer „Terminal“: die Vorschau bzw. der Rollbereich der Nutzung. */
  function focusView(id) {
    if (isUsage(id)) {
      if (typeof focusUsage === 'function') focusUsage();
    } else {
      pane.focus();
    }
  }

  function applyFocus(id, focus, key = null) {
    unpark();
    if (focus === 'view') {
      if (isTerminal(id)) focusTerminal();
      else focusView(id);
    } else if (focus === 'release') {
      if (!isTerminal(id)) {
        focusView(id);
      } else {
        terminalTab.focus();
        focusOnRelease(key);
      }
    } else if (focus === 'tab') {
      tabButton(id)?.focus();
    }
  }

  function activate(id, { focus = 'view', key = null } = {}) {
    if (!tabs.activate(id)) return false;
    markActive(id);
    // Zwei deckende Ebenen (z-index 8), nie beide zugleich: die der Vorschau und die der Nutzung.
    if (usage) setHidden(usage.layer, !isUsage(id));
    if (isTerminal(id)) {
      if (terminal) terminal.inert = false;
      setHidden(layer, true);
      pane.hide();
    } else if (isUsage(id)) {
      setHidden(layer, true);
      pane.hide();
    } else {
      setHidden(layer, false);
      pane.show(id);
    }
    revealTab(id);
    applyFocus(id, focus, key);
    // Erst nach dem Fokus: inert nähme dem Terminal sonst den Fokus, bevor er in der Vorschau liegt.
    if (!isTerminal(id) && terminal) terminal.inert = true;
    if (onActivated) onActivated(id);
    return true;
  }

  function open(request) {
    const result = tabs.open(request.path);
    if (result.refused) {
      if (onLimit) onLimit();
      return null;
    }
    if (result.detached) {
      // Die Datei steht in einem Vorschaufenster – dort zeigen, kein zweiter Reiter, nichts wird hier aktiv.
      if (onDetachedOpen) onDetachedOpen(result.id, request);
      return result.id;
    }
    if (result.created) {
      buildTab(result.id, request.path);
      pane.openTab(result.id, request);
    } else {
      pane.reveal(result.id, request);
    }
    refreshLabels();
    activate(result.id, { focus: request.focus ?? 'view' });
    return result.id;
  }

  function closeTab(id, { focus = 'view', key = null } = {}) {
    const record = records.get(id);
    if (!record) return;
    const wasActive = tabs.active === id;
    const next = tabs.close(id);
    records.delete(id);
    record.root.remove();
    pane.closeTab(id);
    refreshLabels();
    if (wasActive) activate(next, { focus, key });
  }

  /** Reiter lösen: aus der Leiste, ohne preview-close, Nachbar mit Fokus 'none'. */
  function detachTab(id) {
    const record = records.get(id);
    if (!record) return;
    const wasActive = tabs.active === id;
    const next = tabs.detach(id);
    records.delete(id);
    record.root.remove();
    pane.releaseTab(id);
    refreshLabels();
    if (wasActive) activate(next, { focus: 'none' });
  }

  /** Abgleich mit preview-windows.tabs: genannt und angedockt → lösen; unbekannt → übernehmen; nicht mehr genannt → weg. */
  function syncDetached(list) {
    const named = new Map(); // Kennung → Pfad, in der Reihenfolge der Liste
    for (const item of Array.isArray(list) ? list : []) {
      if (!item || typeof item !== 'object' || typeof item.tab !== 'string') continue;
      tabs.reserve(item.tab); // der Host kennt die Kennung – nie doppelt vergeben, auch wenn der Eintrag nicht passt
      if (isTerminal(item.tab)) continue;
      if (typeof item.path !== 'string' || item.path === '' || named.has(item.tab)) continue;
      named.set(item.tab, item.path);
    }
    // Erst vergessen (das Fenster ist zu), dann übernehmen: so sind Platz und Pfad wieder frei.
    for (const { id } of tabs.detachedList) if (!named.has(id)) tabs.close(id);
    for (const [id, path] of named) {
      if (tabs.isDetached(id)) continue;
      if (records.has(id)) detachTab(id);
      else tabs.adopt(id, path);
    }
  }

  /** Andocken (preview-docked): rechts hinter die angedockten, Inhalt neu anfordern, aktiv mit Fokus in die Vorschau. */
  function attachTab(id, request) {
    if (typeof id !== 'string' || isTerminal(id) || records.has(id)) return false;
    if (!request || typeof request.path !== 'string' || request.path === '') return false;
    if (!tabs.isDetached(id) && !tabs.adopt(id, request.path)) return false;
    if (!tabs.attach(id)) return false;
    buildTab(id, request.path);
    pane.openTab(id, request);
    refreshLabels();
    activate(id, { focus: 'view' });
    return true;
  }

  /**
   * Reiter „Nutzung“ öffnen (oder, wenn er schon offen ist, nur zu ihm wechseln – es gibt ihn einmal). onUsageOpen(section,
   * created) kommt nach dem Aktivieren: main.js schickt usage-open nur bei created (der Host liest nur zwischen usage-open und
   * usage-close) und rollt zum Abschnitt.
   * @returns {boolean} false ohne Reiter in der Seite (Schein-DOM ohne usage)
   */
  function openUsage(section = 'top', { focus = 'view' } = {}) {
    if (!usage) return false;
    if (usageDetached) {
      // Das Fenster hat die Nutzung; kein zweiter Reiter. Der Host holt es nach vorn (zeigt dort den Abschnitt).
      if (onUsageUndock) onUsageUndock(section);
      return true;
    }
    const { created } = tabs.openUsage();
    if (created) setHidden(usage.root, false);
    updateArrows();
    activate(USAGE_TAB, { focus });
    if (onUsageOpen) onUsageOpen(section, created);
    return true;
  }

  /** Reiter „Nutzung“ schließen (✕, Mittelklick, Strg+W): usage-close über onUsageClose; war er aktiv, folgt der Nachbar. */
  function closeUsage({ focus = 'view', key = null, silent = false } = {}) {
    if (!usage || !tabs.usageOpen) return;
    const wasActive = tabs.active === USAGE_TAB;
    const next = tabs.closeUsage();
    setHidden(usage.root, true);
    setHidden(usage.layer, true);
    // Der verborgene Reiter ist nicht mehr gewählt.
    setAttr(usage.tab, 'aria-selected', 'false');
    setAttr(usage.tab, 'tabindex', '-1');
    usage.root.classList.toggle('view-tab--active', false);
    updateArrows();
    // silent (Abdocken): kein usage-close, der Host hat das Lesen dem Fenster übergeben; nur die Ansicht wird geleert.
    if (silent) {
      if (onUsageReset) onUsageReset();
    } else if (onUsageClose) {
      onUsageClose();
    }
    if (wasActive) activate(next, { focus, key });
  }

  /** usage-docked-out: „abgedockt“ merken und einen offenen Reiter ohne usage-close schließen (Fokus bleibt, wo er ist). */
  function usageDockedOut() {
    usageDetached = true;
    closeUsage({ focus: 'none', silent: true });
  }

  /** usage-window-closed: das Fenster ist ohne Andocken zu; der Reiter bleibt zu, der nächste Klick öffnet ihn wieder. */
  function usageWindowClosed() {
    usageDetached = false;
  }

  /** usage-docked-in: wieder angedockt – den Reiter beim Abschnitt öffnen (usage-open über onUsageOpen). */
  function usageDockedIn(section = 'top') {
    usageDetached = false;
    openUsage(section, { focus: 'view' });
  }

  function step(direction, focus, key) {
    const id = direction > 0 ? tabs.next() : tabs.prev();
    activate(id, { focus, key });
  }

  // Pfeiltasten, Pos1, Ende in der Leiste: Reiter wechseln, Fokus bleibt in der Leiste.
  bar.addEventListener('keydown', ev => {
    // Wiederholung der auslösenden Taste ohne Strg während des Wartens: Strg zuerst los, Tab (auch mit Umschalt)
    // wiederholt sich weiter. Ohne Wirkung genommen – die Fokusreihenfolge des Browsers führte sonst ins Terminal.
    if (release !== null && ev.repeat && ev.code === release.code && !ev.ctrlKey && !ev.altKey && !ev.metaKey) {
      ev.preventDefault();
      return;
    }
    // Die Knöpfe der Nutzungsbalken sind keine Reiter: Pfeiltasten, Pos1 und Ende wechseln dort nichts.
    // Ebenso der Hinweis der Anleitung: seine Knöpfe sind keine Reiter.
    if (ev.target && typeof ev.target.closest === 'function' && ev.target.closest('.usage-bars, .wb-guide-slot')) return;
    // Eingabe und Umschalt+Eingabe auf „Terminal“: statt des Klicks beim Drücken ins Terminal
    // erst nach dem Loslassen.
    if (ev.target === terminalTab && ev.key === 'Enter' && !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.isComposing) {
      ev.preventDefault();
      if (!ev.repeat) activate(TERMINAL_TAB, { focus: 'release', key: ev });
      return;
    }
    const action = tabKeyAction(ev);
    if (action === null) return;
    ev.preventDefault();
    if (action === 'next') step(1, 'tab');
    else if (action === 'previous') step(-1, 'tab');
    else {
      const ids = tabs.order;
      activate(action === 'first' ? ids[0] : ids[ids.length - 1], { focus: 'tab' });
    }
  });

  // Mausrad über der Leiste rollt sie waagerecht (keine Bildlaufleiste); Strg+Rad bleibt der Schriftgröße (main.js).
  bar.addEventListener('wheel', ev => {
    if (ev.ctrlKey || bar.scrollWidth <= bar.clientWidth) return;
    const delta = Math.abs(ev.deltaX) > Math.abs(ev.deltaY) ? ev.deltaX : ev.deltaY;
    if (delta === 0) return;
    ev.preventDefault();
    bar.scrollLeft += ev.deltaMode === 1 ? delta * LINE_PX : delta;
  }, { passive: false });

  // Druck auf eine leere Stelle der Leiste (zwischen und neben den Reitern) nimmt den Fokus nicht weg – er bliebe
  // sonst im Nichts (wie Knöpfe, pointer-focus.js). Knöpfe behandelt der Wächter selbst.
  bar.addEventListener('mousedown', ev => {
    const classes = ev.target && ev.target.classList;
    // Auch auf dem Platz des Anleitungs-Hinweises (.wb-guide-slot samt Text darin): der Mausdruck nimmt dem Terminal den Fokus nicht.
    const inGuide = !!ev.target && typeof ev.target.closest === 'function' && ev.target.closest('.wb-guide-slot') !== null;
    if (inGuide || ev.target === bar || (classes && (classes.contains('view-tab--file') || classes.contains('view-tab--usage') || classes.contains('usage-bars')))) ev.preventDefault();
  });

  if (usage) {
    usage.tab.addEventListener('click', () => activate(USAGE_TAB, { focus: 'view' }));
    usage.close.addEventListener('click', () => closeUsage());
    // Mittelklick wie bei den Reitern der Dateien: kein Rollen (mousedown), Schließen beim Loslassen (auxclick).
    usage.root.addEventListener('mousedown', ev => { if (ev.button === 1) ev.preventDefault(); });
    usage.root.addEventListener('auxclick', ev => {
      if (ev.button !== 1) return;
      ev.preventDefault();
      closeUsage();
    });
  }

  terminalTab.addEventListener('click', () => activate(TERMINAL_TAB, { focus: 'view' }));

  // Symbole der festen Reiter: vor dem Namen, aus ICONS.
  terminalTab.insertBefore(iconSlot('terminal'), terminalTab.firstChild);
  if (usage) {
    usage.tab.insertBefore(iconSlot('usage'), usage.tab.firstChild);
    setIcon(usage.close, 'close', { size: 'small' });
  }

  // Pfeile der Leiste: nie in der Tab-Folge, nicht vorgelesen, ein Druck lässt den Fokus, wo er ist.
  for (const [arrow, direction, icon] of [[arrowLeft, -1, 'chevronLeft'], [arrowRight, 1, 'chevronRight']]) {
    if (arrow === null) continue;
    setAttr(arrow, 'tabindex', '-1');
    setAttr(arrow, 'aria-hidden', 'true');
    setIcon(arrow, icon);
    arrow.addEventListener('mousedown', ev => ev.preventDefault());
    arrow.addEventListener('click', () => scrollByArrow(direction));
  }
  bar.addEventListener('scroll', updateArrows, { passive: true });
  if (win && typeof win.addEventListener === 'function') win.addEventListener('resize', updateArrows);
  if (typeof ResizeObserver === 'function') {
    const observer = new ResizeObserver(updateArrows);
    observer.observe(bar);
    observer.observe(terminalTab);
    if (usageBarsNode() !== null) observer.observe(usageBarsNode());
  }
  updateArrows();

  return {
    open,
    activate,
    showTerminal: ({ focus = 'view', key = null } = {}) => activate(TERMINAL_TAB, { focus, key }),
    next: ({ focus = 'view', key = null } = {}) => step(1, focus, key),
    prev: ({ focus = 'view', key = null } = {}) => step(-1, focus, key),
    closeActive({ focus = 'view', key = null } = {}) {
      if (isUsage(tabs.active)) closeUsage({ focus, key });
      else if (!isTerminal(tabs.active)) closeTab(tabs.active, { focus, key });
    },
    /** Reiter „Nutzung“ öffnen bzw. dorthin wechseln (section 'top' | 'context'); false ohne diesen Reiter in der Seite. */
    openUsage,
    closeUsage,
    usageDockedOut,
    usageWindowClosed,
    usageDockedIn,
    get usageOpen() {
      return tabs.usageOpen;
    },
    /** Steht die Nutzung in einem eigenen Fenster? (usage-docked-out gesetzt, bis usage-window-closed oder usage-docked-in) */
    get usageDetached() {
      return usageDetached;
    },
    close: id => closeTab(id),
    /** Steht die Datei dieses Reiters in einem Vorschaufenster? */
    isDetached: id => typeof id === 'string' && tabs.isDetached(id),
    /** Abgedockte Reiter nach preview-windows.tabs. */
    syncDetached,
    /** Abgedockten Reiter zurück in die Leiste (preview-docked; request aus requestFromState). @returns {boolean} */
    attach: attachTab,
    /**
     * Pfad eines Reiters in der Schreibweise des Hosts (preview mit state ok, z. B. ein aufgelöster 8.3-Kurzname):
     * nur, wenn sich der Schlüssel (pathKey) ändert und kein anderer Reiter ihn schon hat – dann bleibt es bei zwei
     * Reitern (Bekannte Grenze). Zieht Beschriftung, title und Kopfzeile der Vorschau nach.
     * @returns {boolean} true = übernommen
     */
    setPath(id, path) {
      if (isTerminal(id) || !records.has(id) || typeof path !== 'string' || path === '') return false;
      const key = pathKey(path);
      const current = tabs.pathOf(id);
      if (current === null || pathKey(current) === key) return false;
      const owner = tabs.idOf(path);
      if (owner !== null && owner !== id) return false;
      tabs.setPath(id, path);
      refreshLabels();
      if (typeof pane.setPath === 'function') pane.setPath(id, path);
      return true;
    },
    setBadge(state) {
      const text = Object.prototype.hasOwnProperty.call(BADGE, state) ? BADGE[state] : null;
      setIcon(badge, text === null ? null : state, { size: 'small' });
      if (text !== null) badge.dataset.state = state;
      else delete badge.dataset.state;
      setText(badgeText, text === null ? '' : ` – ${text}`);
      setAttr(terminalTab, 'title', text === null ? 'Terminal' : `Terminal – ${text}`);
      updateArrows(); // „Terminal“ ist mit dem Abzeichen breiter
    },
    /** Fokus in die aktive Ansicht; mit focus 'release' und key ins Terminal erst nach dem Loslassen. */
    focusActive({ focus = 'view', key = null } = {}) {
      applyFocus(tabs.active, focus === 'release' ? 'release' : 'view', key);
    },
    get previewActive() {
      return !isTerminal(tabs.active);
    },
    get activeId() {
      return tabs.active;
    },
    /**
     * Hat ein Fensterwechsel (blur) das Warten auf das Loslassen abgebrochen, und liegt der Fokus noch auf „Terminal“,
     * wo das Warten ihn hingelegt hat? Dann legt main.js ihn bei der Rückkehr (Nachricht focus) in die aktive Ansicht; ein Fokus, den der Nutzer selbst gesetzt hat, zählt nicht.
     */
    get parkedByRelease() {
      return parked !== null && doc.activeElement === terminalTab;
    },
  };
}
