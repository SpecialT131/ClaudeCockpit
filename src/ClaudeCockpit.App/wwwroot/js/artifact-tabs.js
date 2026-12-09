// artifact-tabs.js – Reiterleiste und Zustandsfläche der Kopfseite des Fensters der Anzeige claude.ai in der Zentrale
// Zweck: zeichnet aus der Nachricht artifact-tabs { front, tabs: [{ key, title, phase, reason }] } die Leiste (ein Reiter je
//        Eintrag: Symbol der Phase, Titel, ✕ als eigener Knopf) und, unter der Leiste, die Zustandsfläche des vorderen Reiters.
//        Sie steht nur, wenn der vordere Reiter nicht „angezeigt“ ist; bei „angezeigt“ ist sie leer und verborgen, weil das
//        WebView2 des Reiters darüber liegt. Keine Adresse und kein Link: aus der Nachricht werden nur key, title, phase und
//        reason übernommen (artifactTabsState), ein Reiter heißt auf der Seite nur nach seinem Schlüssel.
// Stand: 2026-12-06

import { dropAttr, el, onPress, placeInOrder, scrollWithin, setAttr, setData, setHidden, setText } from './dom.js';
import { attachListMenu, createContextMenu } from './context-menu.js';
import { TAB_CLOSE_SYMBOL, VIEW_TEXT, artifactTabsState, stateView, tabMark, tabTooltip, viewTitle } from './artifact-view-policy.js';
import { artifactsTexts as T } from './texts/artifacts.js';

/** Höchstzahl der Bildaufbauten, in denen der vordere Reiter ohne Breite der Leiste nachgefragt wird. */
const FRONT_FRAMES = 10;

/** Name des Kontextmenüs für Bildschirmleser. */
const MENU_LABEL = T.tabs.menuLabel;
/** Tooltip des gesperrten Eintrags „Andere schließen“. */
const NO_OTHERS = T.tabs.noOthers;

/**
 * @param {{ root: HTMLElement, panel: HTMLElement, doc?: Document, win?: Window, send: (type: string, fields: object) => void }} options
 * @returns {{ update(message: unknown): void, focusFront(): boolean, front(): string | null, count(): number }}
 */
export function createArtifactTabs({ root, panel, doc = globalThis.document, win = globalThis, send }) {
  /** Schlüssel → { wrap, main, sym, title, close, id }. */
  const entries = new Map();
  let current = { front: null, tabs: [] };
  let order = [];
  /** Schlüssel des Reiters mit dem Tabindex 0 (wandert mit dem Fokus; ohne Fokus in der Leiste der vordere). */
  let rover = null;
  let cardSignature = null;
  let lastStructure = null;
  /** Der vordere Reiter wartet noch darauf, mit echter Breite der Leiste ins Bild zu kommen. */
  let frontPending = false;
  /** Bildaufbauten, die bringFront seit dem letzten Anlass ohne Breite nachgefragt hat (höchstens FRONT_FRAMES, nie endlos). */
  let frontFrames = 0;
  let nextId = 1;

  setAttr(root, 'aria-label', VIEW_TEXT.tabList);
  setAttr(root, 'aria-orientation', 'horizontal');

  const menu = createContextMenu({ id: 'aw-tab-menu', label: MENU_LABEL, doc, win, className: '', checkMark: '✓' });

  /**
   * Verlauf an den Rändern der Leiste (Bilder-Klein 3): nur auf der Seite, auf der weiterer Inhalt liegt; ohne Überlauf keiner.
   * Die Maske setzt files.css über data-fade-start und data-fade-end (kein Rollbalken, die Leiste rollt mit Rad und Tasten).
   */
  function updateFades() {
    const num = v => (Number.isFinite(v) ? v : 0);
    const left = num(root.scrollLeft);
    const overflow = num(root.scrollWidth) - num(root.clientWidth);
    setData(root, 'fadeStart', overflow > 1 && left > 1 ? 'true' : 'false');
    setData(root, 'fadeEnd', overflow > 1 && left < overflow - 1 ? 'true' : 'false');
  }

  /** Schlüssel des Reiters, in dem der Knoten liegt (Reiter, Titel, ✕), sonst null. */
  function keyOfNode(node) {
    if (!node || typeof node.closest !== 'function' || !root.contains(node)) return null;
    const wrap = node.closest('.aw-tab');
    return wrap && wrap.dataset.key !== undefined ? wrap.dataset.key : null;
  }

  function applyRover() {
    for (const [key, entry] of entries) setAttr(entry.main, 'tabindex', key === rover ? '0' : '-1');
  }

  function focusTab(key) {
    const entry = entries.get(key);
    if (!entry) return false;
    rover = key;
    applyRover();
    entry.main.focus({ preventScroll: true });
    scrollWithin(root, entry.wrap, { block: null, inline: 'nearest' });
    updateFades();
    return true;
  }

  /**
   * Bringt den vorderen Reiter ins Bild. Hat die Leiste noch keine Breite (Fenster oder WebView2 noch verborgen, Seite im Aufbau),
   * rollte das ins Leere: dann merkt sich frontPending das und resize, visibilitychange, focus und der nächste Bildaufbau holen es
   * nach. Ohne Merker bliebe der Reiter nach dem Wiederöffnen des Fensters außerhalb.
   */
  function bringFront(fromFrame = false) {
    const entry = current.front === null ? null : entries.get(current.front);
    if (!entry) {
      frontPending = false;
      return;
    }
    const width = root.clientWidth;
    const done = Number.isFinite(width) && width > 0 && scrollWithin(root, entry.wrap, { block: null, inline: 'nearest' });
    frontPending = !done;
    if (done || !fromFrame) frontFrames = 0;
    // Ohne Breite höchstens FRONT_FRAMES Bildaufbauten nachfragen (Ressourcen vor Tempo); danach holen resize,
    // visibilitychange und focus es nach.
    if (!done && frontFrames < FRONT_FRAMES && typeof win.requestAnimationFrame === 'function') {
      frontFrames += 1;
      win.requestAnimationFrame(retryFrame);
    }
    updateFades();
  }

  function retryFront() {
    if (frontPending) bringFront();
  }

  function retryFrame() {
    if (frontPending) bringFront(true);
  }

  function focusFront() {
    return current.front !== null && focusTab(current.front);
  }

  /** Wählen mit Eingabe oder Klick: ein anderer Reiter → select, der vordere nicht geladene → load, sonst nichts. */
  function choose(key) {
    const info = current.tabs.find(t => t.key === key);
    if (!info) return;
    if (key !== current.front) send('artifact-tab', { action: 'select', key });
    else if (info.phase === 'not-loaded') send('artifact-tab', { action: 'load', key });
  }

  function build(key) {
    const sym = el('span', { className: 'aw-tab__sym', attrs: { 'aria-hidden': 'true' } });
    const title = el('span', { className: 'aw-tab__title' });
    const id = `aw-tab-${nextId++}`;
    const main = el('button', { className: 'aw-tab__main', attrs: { type: 'button', role: 'tab', tabindex: '-1', id }, dataset: { key } }, sym, title);
    // ✕ nur für die Maus: aus dem Lesebaum und der Tab-Folge genommen; die Tastatur hat Entf und Strg+W.
    const close = el('button', { className: 'aw-tab__close', attrs: { type: 'button', tabindex: '-1', 'aria-hidden': 'true' }, dataset: { key } },
      el('span', { className: 'aw-tab__x', text: TAB_CLOSE_SYMBOL }));
    const wrap = el('div', { className: 'aw-tab', attrs: { role: 'presentation' }, dataset: { key } }, main, close);
    onPress(main, () => choose(key));
    onPress(close, () => send('artifact-tab', { action: 'close', key }));
    return { wrap, main, sym, title, close, id };
  }

  function fill(entry, tab, isFront) {
    const name = viewTitle(tab);
    const mark = tabMark(tab.phase);
    setData(entry.wrap, 'phase', tab.phase);
    setData(entry.wrap, 'front', isFront ? 'true' : 'false');
    setText(entry.title, name);
    setData(entry.title, 'text', name); // unsichtbares fettes Duplikat in CSS: die Breite springt bei der Wahl nicht
    setText(entry.sym, mark.symbol);
    setHidden(entry.sym, mark.symbol === '');
    // Tooltip nennt den Zustand; „Entf schließt“ steht nicht darin: der Satz würde zu lang, die Tastenfolge gehört in die Hilfe.
    setAttr(entry.main, 'title', tabTooltip(name, tab.phase));
    // aria-controls nur am vorderen Reiter, solange die Fläche steht.
    if (isFront && tab.phase !== 'shown') setAttr(entry.main, 'aria-controls', panel.id || 'aw-panel');
    else dropAttr(entry.main, 'aria-controls');
    setAttr(entry.main, 'aria-label', mark.word !== '' ? `${name}, ${mark.word}` : name);
    setAttr(entry.main, 'aria-selected', isFront ? 'true' : 'false');
    setAttr(entry.close, 'aria-label', VIEW_TEXT.closeTab(name));
    setAttr(entry.close, 'title', VIEW_TEXT.close);
  }

  // ---------- Zustandsfläche ----------

  function button(label, onClick) {
    const node = el('button', { className: 'button button--primary aw-card__button', attrs: { type: 'button' }, text: label });
    onPress(node, onClick);
    return node;
  }

  function buildCard(tab) {
    if (tab === null) {
      return el('div', { className: 'aw-card' }, el('h2', { className: 'aw-card__title', text: VIEW_TEXT.tabsNone }),
        el('p', { className: 'aw-card__text', text: VIEW_TEXT.tabsNoneHelp }));
    }
    const base = tab.phase === 'not-loaded'
      ? { level: 'info', text: VIEW_TEXT.notLoaded, actions: ['load'] }
      : stateView(tab.phase, tab.reason);
    // Marke in Karte und Reiter gleich, nicht die Zeichen der Schublade.
    const view = base === null ? null : { ...base, symbol: tabMark(tab.phase).symbol };
    if (view === null) return el('div', { className: 'aw-card' });
    const buttons = [];
    if (view.actions.includes('load')) buttons.push(button(VIEW_TEXT.load, () => send('artifact-tab', { action: 'load', key: tab.key })));
    if (view.actions.includes('consent')) buttons.push(button(VIEW_TEXT.consent, () => send('artifact-view-consent', {})));
    if (view.actions.includes('reload')) buttons.push(button(VIEW_TEXT.reload, () => send('artifact-tab', { action: 'reload', key: tab.key })));
    return el('div', { className: 'aw-card', dataset: { level: view.level } },
      el('span', { className: 'aw-card__symbol', attrs: { 'aria-hidden': 'true' }, text: view.symbol }),
      el('h2', { className: 'aw-card__title', text: viewTitle(tab) }),
      el('p', { className: 'aw-card__text', text: view.text }),
      buttons.length > 0 ? el('div', { className: 'aw-card__actions' }, ...buttons) : null);
  }

  /** Die Fläche zeigt den Zustand des vorderen Reiters; bei „angezeigt“ ist sie leer und verborgen. */
  function drawPanel(next) {
    const tab = next.tabs.find(t => t.key === next.front) ?? null;
    if (tab !== null && tab.phase === 'shown') {
      if (panel.childNodes.length > 0) panel.replaceChildren();
      cardSignature = null;
      dropAttr(panel, 'tabindex');
      setHidden(panel, true);
      return;
    }
    setHidden(panel, false);
    const signature = tab === null ? 'none' : [tab.key, tab.phase, tab.reason ?? '', viewTitle(tab)].join('\u0001');
    const entry = tab === null ? null : entries.get(tab.key);
    if (entry) setAttr(panel, 'aria-labelledby', entry.id);
    else if (panel.getAttribute('aria-labelledby') !== null) panel.removeAttribute('aria-labelledby');
    if (signature === cardSignature) return;
    cardSignature = signature;
    const card = buildCard(tab);
    panel.replaceChildren(card);
    // Ohne Knopf (lädt, gesperrt, Keine Reiter) wäre die Fläche für die Tastatur unerreichbar: sie nimmt den Fokus selbst.
    if (walkHasButton(card)) dropAttr(panel, 'tabindex');
    else setAttr(panel, 'tabindex', '0');
  }

  function walkHasButton(node) {
    return node.tagName === 'BUTTON' || Array.from(node.childNodes ?? []).some(walkHasButton);
  }

  // ---------- Nachricht des Hosts ----------

  /** Nachbar eines verschwundenen Reiters: der nächste vorhandene in der alten Folge, sonst der vorherige. */
  function neighbour(oldOrder, gone, kept) {
    const at = oldOrder.indexOf(gone);
    for (let i = at + 1; i < oldOrder.length; i++) if (kept.has(oldOrder[i])) return oldOrder[i];
    for (let i = at - 1; i >= 0; i--) if (kept.has(oldOrder[i])) return oldOrder[i];
    return null;
  }

  function update(message) {
    const next = artifactTabsState(message);
    const focused = keyOfNode(doc.activeElement);
    const panelHadFocus = panel.contains(doc.activeElement);
    const oldOrder = order;
    const kept = new Set(next.tabs.map(t => t.key));
    for (const [key, entry] of entries) {
      if (kept.has(key)) continue;
      entry.wrap.remove();
      entries.delete(key);
    }
    const nodes = [];
    for (const tab of next.tabs) {
      let entry = entries.get(tab.key);
      if (!entry) {
        entry = build(tab.key);
        entries.set(tab.key, entry);
      }
      fill(entry, tab, tab.key === next.front);
      nodes.push(entry.wrap);
    }
    placeInOrder(root, nodes);
    const previousFront = current.front;
    current = next;
    order = next.tabs.map(t => t.key);

    if (focused !== null) {
      // Der Fokus lag in der Leiste: er bleibt, wo er war; fiel sein Reiter weg, geht er auf den Nachbarn (nie auf body).
      rover = kept.has(focused) ? focused : (neighbour(oldOrder, focused, kept) ?? next.front);
      applyRover();
      if (!root.contains(doc.activeElement) && rover !== null) focusTab(rover);
    } else {
      rover = next.front;
      applyRover();
    }
    drawPanel(next);
    if (panelHadFocus && !panel.contains(doc.activeElement) && !root.contains(doc.activeElement)) focusFront();
    // Der vordere Reiter kommt ins Bild: beim ersten Stand (auch nach einem Neuaufbau der Seite), bei jeder Wahl und wenn Reiter
    // dazukommen oder wegfallen – nicht bei jeder Änderung der Phase (sonst rollte die Leiste gegen die Maus zurück).
    const structure = order.join('\u0001');
    if (next.front !== null && (previousFront !== next.front || structure !== lastStructure)) bringFront();
    else if (next.front === null) frontPending = false;
    lastStructure = structure;
    updateFades();
    // Jede neue Liste schließt das Menü (auch wenn sein Reiter bleibt): der Host zeigt den vorderen Reiter bei jedem artifact-tabs
    // ohnehin wieder und läge über dem Menü; das Schließen meldet onHidden (menu-close).
    if (menu.isOpen()) menu.close();
  }

  // ---------- Tasten ----------

  const plain = ev => !ev.ctrlKey && !ev.altKey && !ev.metaKey;

  root.addEventListener('keydown', ev => {
    if (ev.isComposing) return;
    const key = keyOfNode(ev.target);
    if (key === null) return;
    if (ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.shiftKey && (ev.key === 'w' || ev.key === 'W')) {
      ev.preventDefault();
      if (!ev.repeat) send('artifact-tab', { action: 'close', key });
      return;
    }
    if (!plain(ev)) return;
    const at = order.indexOf(key);
    switch (ev.key) {
      case 'ArrowRight':
      case 'ArrowLeft': {
        if (ev.shiftKey) return;
        ev.preventDefault();
        const to = order[Math.min(Math.max(at + (ev.key === 'ArrowRight' ? 1 : -1), 0), order.length - 1)];
        if (to !== undefined) focusTab(to);
        return;
      }
      case 'Home':
      case 'End': {
        if (ev.shiftKey) return;
        ev.preventDefault();
        const to = ev.key === 'Home' ? order[0] : order[order.length - 1];
        if (to !== undefined) focusTab(to);
        return;
      }
      case 'Delete':
        if (ev.shiftKey) return;
        ev.preventDefault();
        if (!ev.repeat) send('artifact-tab', { action: 'close', key });
        return;
      default:
    }
  });

  // Strg+Tab und Strg+Umschalt+Tab wählen vom vorderen Reiter aus, gleich wo in der Kopfseite der Fokus liegt.
  doc.addEventListener('keydown', ev => {
    if (ev.isComposing || ev.key !== 'Tab' || !ev.ctrlKey || ev.altKey || ev.metaKey || order.length < 2) return;
    ev.preventDefault();
    if (ev.repeat) return;
    const at = Math.max(order.indexOf(current.front), 0);
    const to = order[(at + (ev.shiftKey ? -1 : 1) + order.length) % order.length];
    send('artifact-tab', { action: 'select', key: to });
    // Der Fokus folgt auf den neuen Reiter: ist er nicht geladen, lädt Eingabe dort sofort, und er liegt im Bild.
    focusTab(to);
  });

  // Rollbalken gibt es nicht: das Mausrad rollt die Leiste waagerecht (deltaX rollt der Browser selbst).
  root.addEventListener('wheel', ev => {
    if (ev.ctrlKey || !(root.scrollWidth > root.clientWidth)) return;
    const dy = Number.isFinite(ev.deltaY) ? ev.deltaY : 0;
    if (dy === 0 || Math.abs(ev.deltaX) > Math.abs(dy)) return;
    ev.preventDefault();
    root.scrollLeft = (Number.isFinite(root.scrollLeft) ? root.scrollLeft : 0) + (ev.deltaMode === 1 ? dy * 40 : dy);
    updateFades();
  }, { passive: false });
  root.addEventListener('scroll', updateFades);
  // Größenänderung: der vordere Reiter bleibt im Bild (nearest ist ein Nichts, solange er sichtbar liegt); ein noch fehlender
  // erster Bildlauf (Breite war 0) wird hier und bei Sichtbarkeit oder Fokus des Fensters nachgeholt, nie bei bloßen Phasenwechseln.
  if (typeof win.addEventListener === 'function') {
    win.addEventListener('resize', () => { bringFront(); });
    win.addEventListener('focus', retryFront);
  }
  doc.addEventListener('visibilitychange', retryFront);

  // Mausklick und andere Wege des Fokus in die Leiste: der Tabindex wandert mit.
  root.addEventListener('focusin', ev => {
    const key = keyOfNode(ev.target);
    if (key !== null && key !== rover) {
      rover = key;
      applyRover();
    }
  });

  // ---------- Kontextmenü ----------

  function openMenu(key, anchor, place) {
    const rect = anchor.getBoundingClientRect();
    const left = rect && Number.isFinite(rect.left) ? rect.left : 0;
    const opened = menu.open({
      items: [
        { id: 'reload', label: VIEW_TEXT.reload },
        { id: 'browser', label: VIEW_TEXT.browser },
        { kind: 'separator' }, // „Schließen“ und „Andere schließen“ verlieren etwas: eigene Gruppe
        { id: 'close', label: VIEW_TEXT.close },
        current.tabs.length < 2
          ? { id: 'close-others', label: VIEW_TEXT.closeOthers, disabled: true, title: NO_OTHERS }
          : { id: 'close-others', label: VIEW_TEXT.closeOthers },
      ],
      anchor,
      point: { x: left, y: Number.isFinite(rect?.bottom) ? rect.bottom : 0 },
      restore: place.restore,
      via: place.via,
      key: place.key,
      fallback: () => { focusFront(); },
      // Jeder Weg, der das Menü schließt (Wahl, Esc, Tab, Druck oder Fokus daneben, Fensterwechsel, neue Liste), ruft onHidden
      // genau einmal; ein neues open schließt das alte vorher (menu-close, dann menu-open).
      onHidden: () => send('artifact-tab', { action: 'menu-close' }),
      onChoose: id => send('artifact-tab', { action: id, key }),
    });
    if (opened) send('artifact-tab', { action: 'menu-open' });
  }

  attachListMenu(root, {
    find: target => {
      const key = keyOfNode(target);
      const entry = key === null ? null : entries.get(key);
      return entry ? { row: { key }, anchor: entry.wrap } : null;
    },
    show: (found, place) => openMenu(found.row.key, found.anchor, place),
    doc,
  });

  return { update, focusFront, front: () => current.front, count: () => current.tabs.length };
}
