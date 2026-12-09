// sidebar.js – Seitenleiste rechts neben dem Terminal
// Zweck: verbindet die reinen Regeln aus sidebar-policy.js mit dem DOM: Ein- und Ausklappen (automatisch und von
//        Hand), Breite (config.sidebar.width, Ziehgriff mit Maus und Tastatur), Reiter „Agenten n“, Zähler
//        „◆ n“ und die Schaltfläche „Seitenleiste“ in der Statusleiste. Den Inhalt des Reiters (Kacheln und den
//        Leersatz) baut agent-tiles.js in `panel`. zweiter Reiter „Dateien“
//        (filesTab, filesPanel; Inhalt baut files-tab.js) mit selectTab/currentTab.
//        dritter Reiter „Nachrichten“ (messagesTab, messagesPanel; Inhalt baut messages-tab.js) und die Rückrufe
//        onSelect(id) und onOpened(id), über die main.js den Reiter „Nachrichten“ zeigt oder verbirgt.
//        vierter Reiter „Artefakte“ (artifactsTab, artifactsPanel; Inhalt baut
//        artifacts-tab.js), artifacts({ count, dot }) für Beschriftung und Punkt (am Reiter immer, am Knopf „Seitenleiste“ nur bei
//        geschlossener Schublade, mit verstecktem Sprechtext) und der Rückruf onHidden.
// Stand: 2026-12-06

import {
  createSidebarPolicy, normalizeSidebarConfig, sidebarWidth, dragWidth, keyWidth, agentsTabLabel, sidebarToggleText, waitingText,
  sidebarTabKey, SIDEBAR_LIMITS,
} from './sidebar-policy.js';
import { icon, setIcon } from './icons.js';
import { tabLabel, toggleDot } from './artifact-format.js';
import { el, onPress, setAttr, dropAttr, setHidden, setText } from './dom.js';
import { ARTIFACT_VIEW_LIMITS, artifactViewWidth, clampArtifactViewWidth } from './artifact-view-policy.js';
import { cockpitTexts } from './texts/cockpit.js';

// Wörter und Symbole der Reiter: title und aria-label kommen von hier, nie aus dem Inhalt des Reiters.
const TAB_WORDS = cockpitTexts.sidebar.tabs;
const TAB_ICONS = Object.freeze({ agents: 'agents', files: 'folder', messages: 'message', artifacts: 'artifact' });
const TICK_MS = 1000;
const KEY_COMMIT_MS = 400;

/**
 * @param {{ workspace: HTMLElement, sidebar: HTMLElement, handle: HTMLElement, guide: HTMLElement, tab: HTMLElement,
 *           waiting: HTMLElement, closeButton: HTMLButtonElement, toggleButton: HTMLButtonElement,
 *           panel: HTMLElement, filesTab: HTMLButtonElement, filesPanel: HTMLElement, messagesTab: HTMLButtonElement,
 *           messagesPanel: HTMLElement, artifactsTab?: HTMLButtonElement, artifactsPanel?: HTMLElement }} elements
 * @param {{ onClosed?: (trigger: Event) => void, onSelect?: (id: string) => void, onOpened?: (id: string) => void,
 *           onHidden?: () => void, overlays?: { track: Function, changed: Function } | null }}
 *        handlers onClosed: nach „Einklappen“ im Kopf (Fokus zurück ins Terminal; trigger = Klick oder keydown der
 *        Eingabetaste); onSelect: nach einem echten Wechsel des Reiters ('agents' | 'files' | 'messages' | 'artifacts'), das neue Panel
 *        ist nicht mehr hidden – beim automatischen Öffnen ist die Leiste dabei noch zu (dann folgt onOpened);
 *        onOpened: nach dem Öffnen der Leiste mit dem gewählten Reiter, Leiste und Panel sind sichtbar; onHidden: nach jedem
 *        Einklappen (der Reiter „Artefakte“ gilt dann als verborgen)
 */
export function createSidebar(elements, { onClosed, onSelect, onOpened, onHidden, overlays = null } = {}) {
  const {
    workspace, sidebar, handle, guide, tab, waiting, closeButton, toggleButton, panel, filesTab, filesPanel, messagesTab,
    messagesPanel, artifactsTab, artifactsPanel, detail = null,
  } = elements;
  const tabs = {
    agents: { tab, panel },
    files: { tab: filesTab, panel: filesPanel },
    messages: { tab: messagesTab, panel: messagesPanel },
    artifacts: { tab: artifactsTab, panel: artifactsPanel },
  };
  const toggleLabel = toggleButton.querySelector('.button__label') || toggleButton;
  const toggleCount = toggleButton.querySelector('.wb-count');
  // Abzeichen: sichtbar Symbol und Zahl („◆ 2“; aria-hidden), gesprochen „2 warten“ (verborgener Teil der Live-Region).
  const waitingCount = el('span');
  const waitingShown = el('span', { className: 'sidebar__waiting-shown', attrs: { 'aria-hidden': 'true' } }, icon('waiting', { size: 'small' }), waitingCount);
  const waitingSpoken = el('span', { className: 'visually-hidden' });
  waiting.replaceChildren(waitingShown, waitingSpoken);
  // Reiter: Symbole in die leeren Plätze des HTML; Zahlen, Punkt und gesprochenes „neu“ liegen schon im Reiter.
  const tabPart = (node, selector) => node.querySelector(selector);
  for (const [key, item] of Object.entries(tabs)) setIcon(tabPart(item.tab, '.sidebar__tab-icon'), TAB_ICONS[key]);
  const closeSlot = closeButton.querySelector('.button__icon');
  if (closeSlot) setIcon(closeSlot, 'chevronRight');
  const agentsCount = tabPart(tab, '.sidebar__tab-count');
  const artifactsCount = tabPart(artifactsTab, '.sidebar__tab-count');
  const artifactsDot = tabPart(artifactsTab, '.sidebar__dot');
  const artifactsNew = tabPart(artifactsTab, '.sidebar__tab-new');
  // Derselbe Punkt am Knopf „Seitenleiste“ der Statusleiste, nur bei geschlossener Schublade (toggleDot).
  const toggleDotShown = el('span', { className: 'sidebar__dot', attrs: { 'aria-hidden': 'true' } });
  const toggleDotSpoken = el('span', { className: 'visually-hidden' });
  setHidden(toggleDotShown, true);
  toggleButton.append(toggleDotShown, toggleDotSpoken);
  let artifactsDotOn = false;
  const now = () => performance.now();

  const policy = createSidebarPolicy(undefined);
  let configWidth = null; // sidebar.width des vorigen config
  let desired = normalizeSidebarConfig(undefined).width; // gewünschte Breite (config oder Ziehen)
  let width = 0; // angewandte Breite in px
  let open = false;
  let detailOpen = false;
  let overSidebar = false;
  let overHandle = false;
  let drag = null; // { pointerId, startX, startWidth, width }
  let keyPending = null; // Breite aus Tasten am Griff, noch nicht übernommen
  let keyTimer = null;
  let tickTimer = null;
  let current = 'agents';
  let wide = false; // Anzeige claude.ai angedockt (Stufe B)
  let wideDesired = null; // gezogene Breite in der Anzeige, null = nach artifactViewWidth

  const windowWidth = () => workspace.clientWidth;
  const limits = () => (wide ? ARTIFACT_VIEW_LIMITS : SIDEBAR_LIMITS);
  if (overlays) overlays.track(() => !guide.hidden, () => guide.getBoundingClientRect());

  /** Ziehlinie verbergen; das Register der Überdeckung erfährt es (nur, wenn sie zu sehen war). */
  function hideGuide() {
    if (guide.hidden) return;
    guide.hidden = true;
    if (overlays) overlays.changed();
  }

  /** Punkt am Knopf „Seitenleiste“: nur bei geschlossener Schublade. */
  function syncToggleDot() {
    const on = toggleDot(open, artifactsDotOn);
    setHidden(toggleDotShown, !on);
    setText(toggleDotShown, on ? ' ●' : ''); // nur sichtbar mit Text: textContent bleibt sonst sauber
    setText(toggleDotSpoken, on ? cockpitTexts.sidebar.newArtifacts : '');
  }

  /** Tooltip und Name des Reiters aus dem Wort; „Artefakte“ nur title, sein Name entsteht aus Wort, Zahl und „neu“. */
  function syncTabTitle(id, node) {
    setAttr(node, 'title', TAB_WORDS[id]);
    if (id !== 'artifacts') setAttr(node, 'aria-label', TAB_WORDS[id]);
  }

  /**
   * Wählt einen Reiter (aria-selected, rollender tabindex, Panels). focus: den Reiter fokussieren (Tasten am Reiter).
   * Ohne focus bleibt der Fokus, wo er ist – außer er lag im Panel, das verschwindet. Nach einem echten Wechsel zuletzt
   * onSelect(id).
   */
  function selectTab(id, { focus = false } = {}) {
    if (!(id in tabs)) return;
    const active = document.activeElement;
    const changed = id !== current;
    const hiding = changed ? tabs[current].panel : null;
    // Das Detail liegt neben dem Panel „Agenten“ und wird mit jedem anderen Reiter nur per CSS verborgen.
    const hidingDetail = changed && id !== 'agents' && detail ? detail : null;
    current = id;
    setAttr(sidebar, 'data-tab', id);
    for (const [key, item] of Object.entries(tabs)) {
      const on = key === id;
      setAttr(item.tab, 'aria-selected', on ? 'true' : 'false');
      setAttr(item.tab, 'tabindex', on ? '0' : '-1');
      setHidden(item.panel, !on);
    }
    const lost = active !== null && ((hiding !== null && hiding.contains(active)) || (hidingDetail !== null && hidingDetail.contains(active)));
    if (focus || lost) tabs[id].tab.focus();
    if (changed && onSelect) onSelect(id);
  }

  function setHandleValue(value) {
    const available = windowWidth();
    const bounds = limits();
    handle.setAttribute('aria-valuemin', String(bounds.clamp(available, bounds.min)));
    handle.setAttribute('aria-valuemax', String(bounds.clamp(available, bounds.max)));
    handle.setAttribute('aria-valuenow', String(value));
  }

  /** Breite in der Anzeige: gezogen (in den Grenzen), sonst nach dem Fenster; sonst die gewöhnliche Leiste. */
  function wantedWidth() {
    const available = windowWidth();
    if (!wide) return sidebarWidth(available, desired);
    return wideDesired === null ? artifactViewWidth(available) : clampArtifactViewWidth(wideDesired, available);
  }

  function applyWidth() {
    width = wantedWidth();
    workspace.style.setProperty('--sidebar-width', `${width}px`);
    setHandleValue(width);
  }

  function showGuide(value) {
    const box = workspace.getBoundingClientRect();
    guide.style.left = `${Math.round(box.right - value - 1)}px`;
    guide.style.top = `${Math.round(box.top)}px`;
    guide.style.height = `${Math.round(box.height)}px`;
    guide.hidden = false;
    // Jede Bewegung: die Linie kann in die Fläche der Anzeige claude.ai wandern oder sie verlassen.
    if (overlays) overlays.changed();
  }

  function commit(value) {
    if (wide) wideDesired = value;
    else desired = value;
    applyWidth();
  }

  /** Verwirft eine offene Bewegung (Ziehen oder Tasten), ohne die Breite zu ändern. */
  function cancelAdjust() {
    clearTimeout(keyTimer);
    keyTimer = null;
    keyPending = null;
    if (drag) {
      const { pointerId } = drag;
      drag = null;
      if (handle.hasPointerCapture(pointerId)) handle.releasePointerCapture(pointerId);
    }
    hideGuide();
    setHandleValue(width);
  }

  function commitKeys() {
    clearTimeout(keyTimer);
    keyTimer = null;
    const value = keyPending;
    keyPending = null;
    hideGuide();
    if (value !== null) commit(value);
  }

  function busy() {
    const active = document.activeElement;
    // „Dateien“ oder „Nachrichten“ gewählt: man liest.
    return overSidebar || overHandle || detailOpen || drag !== null || keyPending !== null || current !== 'agents'
      || (active !== null && (sidebar.contains(active) || active === handle));
  }

  function tick() {
    if (policy.tick(now(), busy()) === 'close') hide();
  }

  function show() {
    if (open) return;
    open = true;
    applyWidth();
    sidebar.hidden = false;
    handle.hidden = false;
    toggleButton.setAttribute('aria-expanded', 'true');
    syncToggleDot();
    policy.opened(now());
    if (tickTimer === null) tickTimer = setInterval(tick, TICK_MS);
    if (onOpened) onOpened(current); // zuletzt: Leiste und Panel sind sichtbar
  }

  function hide() {
    if (!open) return;
    open = false;
    cancelAdjust();
    sidebar.hidden = true;
    handle.hidden = true;
    // Ausgeblendete Elemente melden kein pointerleave mehr.
    overSidebar = false;
    overHandle = false;
    toggleButton.setAttribute('aria-expanded', 'false');
    policy.closed(now());
    syncToggleDot();
    if (onHidden) onHidden();
    clearInterval(tickTimer);
    tickTimer = null;
  }

  // ---------- Ein- und Ausklappen von Hand ----------

  // Mit der Eingabetaste kommt das keydown mit (onPress): main.js legt den Fokus erst nach dem Loslassen ins Terminal.
  onPress(closeButton, ev => {
    hide();
    if (onClosed) onClosed(ev);
  });
  // Auch ohne Agenten: dann zeigt der Reiter den Leersatz von agent-tiles.js.
  toggleButton.addEventListener('click', () => (open ? hide() : show()));

  sidebar.addEventListener('pointerenter', () => { overSidebar = true; });
  sidebar.addEventListener('pointerleave', () => { overSidebar = false; });
  handle.addEventListener('pointerenter', () => { overHandle = true; });
  handle.addEventListener('pointerleave', () => { overHandle = false; });

  // ---------- Reiter ----------

  for (const [id, item] of Object.entries(tabs)) {
    item.tab.addEventListener('click', () => selectTab(id));
    item.tab.addEventListener('keydown', ev => {
      if (ev.ctrlKey || ev.altKey || ev.metaKey || ev.shiftKey) return;
      const next = sidebarTabKey(current, ev.key);
      if (next === null) return;
      ev.preventDefault();
      selectTab(next, { focus: true });
    });
  }

  // ---------- Ziehen mit der Maus ----------

  handle.addEventListener('mousedown', ev => ev.preventDefault()); // kein Fokuswechsel, keine Textauswahl
  handle.addEventListener('pointerdown', ev => {
    if (!open || ev.button !== 0 || drag) return;
    clearTimeout(keyTimer);
    keyTimer = null;
    keyPending = null;
    handle.setPointerCapture(ev.pointerId);
    drag = { pointerId: ev.pointerId, startX: ev.clientX, startWidth: width, width };
    showGuide(width);
  });
  handle.addEventListener('pointermove', ev => {
    if (!drag || ev.pointerId !== drag.pointerId) return;
    drag.width = dragWidth(drag.startWidth, drag.startX, ev.clientX, windowWidth(), limits());
    showGuide(drag.width);
  });
  handle.addEventListener('pointerup', ev => {
    if (!drag || ev.pointerId !== drag.pointerId) return;
    const value = dragWidth(drag.startWidth, drag.startX, ev.clientX, windowWidth(), limits());
    drag = null;
    hideGuide();
    commit(value);
  });
  // Nach pointerup ist drag schon null; sonst (Abbruch durch den Browser) verwerfen.
  for (const type of ['pointercancel', 'lostpointercapture']) {
    handle.addEventListener(type, ev => {
      if (drag && ev.pointerId === drag.pointerId) cancelAdjust();
    });
  }

  // ---------- Tastatur am Griff ----------

  handle.addEventListener('keydown', ev => {
    if (ev.altKey || ev.ctrlKey || ev.metaKey) return;
    if (ev.key === 'Escape') {
      if (drag || keyPending !== null) {
        ev.preventDefault();
        cancelAdjust();
      }
      return;
    }
    if (ev.key === 'Enter') {
      if (keyPending !== null) {
        ev.preventDefault();
        commitKeys();
      }
      return;
    }
    if (drag) return;
    const next = keyWidth(keyPending ?? width, ev.key, ev.shiftKey, windowWidth(), limits());
    if (next === null) return;
    ev.preventDefault();
    keyPending = next;
    showGuide(next);
    setHandleValue(next);
    clearTimeout(keyTimer);
    keyTimer = setTimeout(commitKeys, KEY_COMMIT_MS);
  });
  handle.addEventListener('blur', () => {
    if (keyPending !== null) commitKeys();
  });

  // ---------- Fenstergröße ----------

  window.addEventListener('resize', () => {
    if (drag || keyPending !== null) cancelAdjust();
    applyWidth();
  });

  applyWidth(); // Standardbreite bis zum ersten config
  setAttr(sidebar, 'data-detail', 'closed');
  for (const [key, item] of Object.entries(tabs)) syncTabTitle(key, item.tab);
  selectTab('agents');

  return {
    /** config.sidebar (autoOpen, autoCloseSeconds, width); fehlende oder ungültige Werte → Standard. */
    applyConfig(sidebarConfig) {
      const next = normalizeSidebarConfig(sidebarConfig);
      policy.setConfig(next);
      if (next.width !== configWidth) {
        configWidth = next.width;
        desired = next.width;
        applyWidth();
      }
    },
    /** snapshot aus der Nachricht agents (TrackerSnapshot); öffnet bei einer neuen aktiven Kachel. */
    agents(snapshot) {
      const active = snapshot?.activeCount > 0;
      const label = agentsTabLabel(snapshot?.activeCount);
      setText(agentsCount, active ? String(snapshot.activeCount) : ''); // sichtbar das Wort „Agenten“ und die Zahl
      setHidden(agentsCount, !active);
      setAttr(tab, 'title', label);                         // Tooltip und Sprechtext voll „Agenten · 2 aktiv“
      setAttr(tab, 'aria-label', label);
      const toggleText = sidebarToggleText(snapshot?.activeCount);   // Knopf der Statusleiste: Wort „Seitenleiste“, Zahl als Marke
      setText(toggleLabel, toggleText.label);
      setAttr(toggleButton, 'title', toggleText.title);
      if (toggleCount) { setText(toggleCount, toggleText.count); setHidden(toggleCount, toggleText.count === ''); }
      if (policy.agents(snapshot, now()) === 'open') {
        selectTab('agents');
        show();
      }
    },
    /** Reiter „Artefakte“: { count, dot } aus artifacts-tab.js – Beschriftung, Punkt am Reiter und am Knopf. */
    artifacts(state) {
      const has = Number.isInteger(state?.count) && state.count > 0;
      artifactsDotOn = state?.dot === true;
      setText(artifactsCount, has ? String(state.count) : '');
      setHidden(artifactsCount, !has);
      setHidden(artifactsDot, !artifactsDotOn); // der Punkt ist 8 px per CSS, ohne Text
      setText(artifactsNew, artifactsDotOn ? cockpitTexts.sidebar.newWord : '');
      // Tooltip mit dem Wort „neu“, sonst trüge der Punkt die Bedeutung nur über die Farbe.
      setAttr(artifactsTab, 'title', artifactsDotOn ? cockpitTexts.sidebar.artifactsTitleNew({ label: tabLabel(state?.count) }) : tabLabel(state?.count));
      syncToggleDot();
    },
    /** Nachricht attention ({ waiting, items }): Symbol und Zahl n, dazu „n warten“ als Tooltip, Name und gesprochener Text. */
    attention(message) {
      const spoken = waitingText(message?.waiting); // nur n > 0 (Regel in sidebar-policy.js), sonst ''
      const shown = spoken !== '';
      setText(waitingCount, shown ? String(message.waiting) : '');
      setText(waitingSpoken, spoken);
      if (shown) {
        setAttr(waiting, 'title', spoken);
        setAttr(waiting, 'aria-label', spoken);
      } else {
        dropAttr(waiting, 'title');
        dropAttr(waiting, 'aria-label');
      }
      setHidden(waiting, !shown);
    },
    /** Agentenfenster offen oder zu (Nachricht agent-window): verhindert nur das automatische Aufklappen. */
    setAgentWindowOpen(value) {
      policy.setAgentWindowOpen(value);
    },
    /**
     * Anzeige claude.ai angedockt: an = breite Leiste nach artifactViewWidth, aus = die Breite von vorher. Nur
     * ein Wechsel wirkt; er verwirft eine offene Bewegung und die in der Anzeige gezogene Breite.
     */
    wide(on) {
      const next = on === true;
      if (next === wide) return;
      cancelAdjust();
      wide = next;
      wideDesired = null;
      applyWidth();
    },
    /** Detailansicht offen: verhindert das Einklappen. */
    setDetailOpen(value) {
      detailOpen = !!value;
      setAttr(sidebar, 'data-detail', detailOpen ? 'open' : 'closed');
    },
    open: show,
    close: hide,
    isOpen: () => open,
    /**
     * Reiter wählen ('agents' | 'files' | 'messages' | 'artifacts'), ohne den Fokus zu bewegen (außer er lag im Panel, das
     * verschwindet); ein echter Wechsel ruft onSelect.
     */
    selectTab: id => selectTab(id),
    currentTab: () => current,
    panel,
    filesPanel,
    messagesPanel,
    artifactsPanel,
  };
}
