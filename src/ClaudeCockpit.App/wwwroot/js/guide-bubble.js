// guide-bubble.js – Hinweis-Blase, Ring, Leistenhinweise (Chips) und Schlange der „Ersten Anleitung“
// Zweck: Das DOM zu den reinen Modulen guide-hints.js (Tabelle), guide-plan.js (Ablauf) und guide-place.js (Lage): zeigt je Fenster
//        höchstens eine Blase mit Ring, legt sie neben ihr Ziel, verwaltet die Schlange der Anzeigen und die Chips des Cockpits.
// Stand: 2026-12-05
import { el, scrollWithin } from './dom.js';
import { icon } from './icons.js';
import { GUIDE_SERIES, GUIDE_TEXTS, hintById, hintText, legendText, knownItems, fillText, splitLead } from './guide-hints.js';
import { atOpen, createSeries, nextStep, stepLabel, closeItems, isSeen } from './guide-plan.js';
import { placeGuide, unionRect, guideWidth } from './guide-place.js';

const PAUSE_MS = 250;
const RING_OUT = 5; // 3 px Abstand + 2 px Rand

/**
 * @param {object} o
 * @param {Document} o.doc
 * @param {'central'|'cockpit'|'agents'} o.win Fenster dieser Seite
 * @param {(type: string, fields?: object) => void} o.send Nachricht an den Host (Bridge)
 * @param {Element} [o.host] Elternknoten von Blase und Ring (Standard doc.body)
 */
export function createGuide({
  doc, win, send, host = null, isCovered = () => false, isActive = () => true, hasProjects = () => true,
  fallbackFocus = null, announce = () => {}, keepFocus = false, triggerChip = null,
}) {
  const view = doc.defaultView;
  const mount = host ?? doc.body;
  let enabled = false;
  let gstate = null;
  let active = null; // { series: { ids, i } | null, id, revealed, announced }
  const intents = [];
  let inFlight = null;
  let timer = null;
  let gen = 0;
  let nodes = null;
  let before = null; // Element vor dem Sprung in die Blase (F6)
  let frame = 0;
  let observer = null;
  let observed = []; // die beim ResizeObserver angemeldeten Ziele
  const chips = new Map();

  // ---------- Ziele und Sichtbarkeit ----------

  const selectors = (h) => (Array.isArray(h.target) ? h.target : [h.target]);

  function exists(node) {
    if (!node || node.isConnected === false) return false;
    if (typeof node.checkVisibility === 'function' && !node.checkVisibility({ checkVisibilityCSS: true, visibilityProperty: true })) return false;
    const r = node.getBoundingClientRect();
    return r.width > 0 && r.height > 0;
  }

  function targetsOf(h) {
    const found = [];
    for (const sel of selectors(h)) {
      const node = doc.querySelector(sel);
      if (exists(node)) found.push(node);
    }
    return found;
  }

  const hintVisible = (id) => {
    const h = hintById(id);
    return !!h && targetsOf(h).length > 0;
  };

  function scroller(node) {
    for (let p = node.parentElement; p && p !== doc.body; p = p.parentElement) {
      const cs = view.getComputedStyle(p);
      if (cs.overflowY !== 'visible' || cs.overflowX !== 'visible') return p;
    }
    return null;
  }

  function clipped(node) {
    const r = node.getBoundingClientRect();
    for (let p = node.parentElement; p && p !== doc.body; p = p.parentElement) {
      const cs = view.getComputedStyle(p);
      if (cs.overflowY === 'visible' && cs.overflowX === 'visible') continue;
      const pr = p.getBoundingClientRect();
      if (r.bottom <= pr.top || r.top >= pr.bottom || r.right <= pr.left || r.left >= pr.right) return true;
    }
    return false;
  }

  // ---------- Knoten ----------

  function holdFocus(node) {
    if (!keepFocus) return;
    node.addEventListener('pointerdown', (ev) => ev.preventDefault());
    node.addEventListener('mousedown', (ev) => ev.preventDefault());
  }

  function ensureNodes() {
    if (nodes) return nodes;
    const arrow = el('span', { className: 'wb-guide__arrow', attrs: { 'aria-hidden': 'true' } });
    const badge = el('span', { className: 'wb-guide__badge', attrs: { 'aria-hidden': 'true' } }, icon('lightbulb'));
    const title = el('h2', { className: 'wb-guide__title', attrs: { id: 'wb-guide-title' } });
    const close = el('button', { className: 'wb-guide__close', attrs: { type: 'button', title: GUIDE_TEXTS.closeTip } }, icon('close', { size: 'small' }));
    const text = el('p', { className: 'wb-guide__text', attrs: { id: 'wb-guide-text' } });
    const legend = el('ul', { className: 'wb-guide__legend', attrs: { hidden: '' } });
    const step = el('span', { className: 'wb-guide__step', attrs: { id: 'wb-guide-step' } });
    const primary = el('button', { className: 'wb-guide-btn wb-guide-btn--primary wb-guide-btn--compact', attrs: { type: 'button' } });
    const check = el('input', { attrs: { type: 'checkbox' } });
    const checkText = el('span', { text: GUIDE_TEXTS.off });
    const label = el('label', { className: 'wb-guide__check' }, check, checkText);
    const note = el('p', { className: 'wb-guide__note', attrs: { hidden: '' }, text: win === 'agents' ? GUIDE_TEXTS.noteAgents : GUIDE_TEXTS.noteCockpit });
    const bubble = el('div', {
      className: 'wb-guide',
      attrs: { popover: 'manual', role: 'dialog', 'aria-labelledby': 'wb-guide-title', 'aria-describedby': 'wb-guide-text wb-guide-step', 'data-side': 'none' },
    },
    arrow,
    el('div', { className: 'wb-guide__head' }, badge, title, close),
    text, legend,
    el('div', { className: 'wb-guide__foot' }, step, primary),
    el('div', { className: 'wb-guide__opt' }, label, note));
    const ring = el('div', { className: 'wb-guide-ring', attrs: { popover: 'manual', 'aria-hidden': 'true' } });
    for (const n of [close, primary, check, label]) holdFocus(n);
    close.addEventListener('click', () => requestClose());
    primary.addEventListener('click', () => advance());
    check.addEventListener('change', () => { syncOptions(); });
    bubble.addEventListener('keydown', (ev) => {
      if (ev.key === 'Escape' && !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.shiftKey) { ev.preventDefault(); requestClose(); }
    });
    mount.append(ring, bubble);
    nodes = { arrow, title, close, text, legend, step, primary, check, note, bubble, ring };
    return nodes;
  }

  const popOpen = (n) => n.matches(':popover-open');
  function pop(n, on) {
    try {
      if (on) { if (!popOpen(n)) n.showPopover(); } else if (popOpen(n)) n.hidePopover();
    } catch { /* Popover nicht möglich: nichts zeigen */ }
  }

  function hideVisual() {
    if (!nodes) return;
    pop(nodes.bubble, false);
    pop(nodes.ring, false);
    if (observer) observer.disconnect();
    observed = [];
  }

  // ---------- Inhalt ----------

  function remainingVisible() {
    return active.series ? active.series.ids.slice(active.series.i + 1).some((id) => hintVisible(id)) : false;
  }

  function syncOptions() {
    const n = nodes;
    const checked = n.check.checked;
    if (checked) n.note.removeAttribute('hidden'); else n.note.setAttribute('hidden', '');
    n.primary.textContent = checked ? GUIDE_TEXTS.close : (active && remainingVisible() ? GUIDE_TEXTS.next : GUIDE_TEXTS.done);
    const series = !!(active && active.series);
    n.close.setAttribute('aria-label', series ? GUIDE_TEXTS.closeSeries : GUIDE_TEXTS.closeSingle);
  }

  function render() {
    const n = ensureNodes();
    const h = hintById(active.id);
    const noVoice = h.noVoice && targetsOf({ target: '#status-voice' }).length === 0;
    const title = noVoice ? hintText(h.noVoice, 'title') : hintText(h, 'title');
    const body = noVoice ? hintText(h.noVoice, 'text') : (h.textEmpty && !hasProjects() ? hintText(h, 'textEmpty') : hintText(h, 'text'));
    n.title.textContent = title;
    if (h.boldLead) {
      const { lead, rest } = splitLead(body);
      n.text.replaceChildren(...(lead ? [el('strong', { text: lead }), rest] : [body]).map((x) => (typeof x === 'string' ? doc.createTextNode(x) : x)));
    } else {
      n.text.textContent = body;
    }
    if (h.legend) {
      const rows = h.legend
        .filter((r) => !r.onlyIfVisible || targetsOf({ target: r.onlyIfVisible }).length > 0)
        .map((r) => el('li', null, icon(r.icon, { size: 'small' }),
          el('span', null, el('b', { text: legendText(r, 'name') }), ` – ${legendText(r, 'text')}`)));
      n.legend.replaceChildren(...rows);
      n.legend.removeAttribute('hidden');
    } else {
      n.legend.replaceChildren();
      n.legend.setAttribute('hidden', '');
    }
    n.step.textContent = active.series ? stepLabel(active.series) : '';
    n.bubble.setAttribute('data-step', active.series ? 'series' : 'single');
    n.ring.toggleAttribute('data-band', h.band === true);
    syncOptions();
    return title;
  }

  function sayStep(title) {
    if (active.announced === active.id) return;
    active.announced = active.id;
    announce(active.series && win !== 'cockpit'
      ? fillText(GUIDE_TEXTS.announceSeries, { n: active.series.i + 1, m: active.series.ids.length, title })
      : fillText(GUIDE_TEXTS.announceSingle, { title }));
  }

  // ---------- Lage ----------

  function layout() {
    if (!active || !nodes) return;
    const h = hintById(active.id);
    let targets = targetsOf(h);
    if (targets.length > 0 && !active.revealed) {
      active.revealed = true;
      const first = targets[0];
      const box = scroller(first);
      if (box && clipped(first)) scrollWithin(box, first, { block: 'nearest', margin: 8 });
    }
    targets = targets.filter((t) => !clipped(t));
    if (targets.length === 0 || isCovered() || !isActive()) { hideVisual(); return; }
    const vw = doc.documentElement.clientWidth;
    const vh = doc.documentElement.clientHeight;
    const rects = targets.map((t) => t.getBoundingClientRect());
    const u = unionRect(rects);
    const { bubble, ring } = nodes;
    bubble.style.width = `${guideWidth(vw)}px`;
    const focusInTarget = targets.some((t) => t.contains(doc.activeElement));
    if (!focusInTarget) pop(ring, true); // Ring vor der Blase (Reihenfolge der obersten Ebene)
    pop(bubble, true);
    const p = placeGuide({ target: u, height: bubble.offsetHeight, view: { w: vw, h: vh }, side: h.side, align: h.align, tall: h.tall });
    if (p.side === 'wait') { hideVisual(); return; }
    bubble.style.left = `${Math.round(p.x)}px`;
    bubble.style.top = `${Math.round(p.y)}px`;
    bubble.setAttribute('data-side', p.side);
    if (p.ax !== undefined) bubble.style.setProperty('--ax', `${Math.round(p.ax)}px`);
    if (p.ay !== undefined) bubble.style.setProperty('--ay', `${Math.round(p.ay)}px`);
    if (focusInTarget) {
      pop(ring, false); // nie erst ein- und im selben Lauf wieder ausschalten
    } else {
      ring.style.left = `${Math.round(Math.max(0, u.left - RING_OUT))}px`;
      ring.style.top = `${Math.round(Math.max(0, u.top - RING_OUT))}px`;
      ring.style.width = `${Math.round(Math.min(vw, u.right + RING_OUT) - Math.max(0, u.left - RING_OUT))}px`;
      ring.style.height = `${Math.round(Math.min(vh, u.bottom + RING_OUT) - Math.max(0, u.top - RING_OUT))}px`;
    }
    if (typeof view.ResizeObserver === 'function') {
      if (!observer) observer = new view.ResizeObserver(() => schedule());
      // Nur bei geänderter Menge neu anmelden: jedes observe() löst sofort eine Meldung aus, die wieder layout() ruft.
      if (targets.length !== observed.length || targets.some((t, i) => t !== observed[i])) {
        observer.disconnect();
        for (const t of targets) observer.observe(t);
        observed = targets.slice();
      }
    }
  }

  function schedule() {
    if (!active || frame) return;
    const run = () => { frame = 0; layout(); };
    frame = typeof view.requestAnimationFrame === 'function' ? view.requestAnimationFrame(run) : (run(), 0);
  }

  // ---------- Ablauf ----------

  function release() { send('guide-seen', { items: [], release: true }); }

  function afterPause() {
    if (timer !== null) return;
    timer = view.setTimeout(() => { timer = null; pump(); }, PAUSE_MS);
  }

  function pump() {
    if (inFlight || active || timer !== null || !enabledOrForced()) return;
    const intent = intents.shift();
    if (!intent) return;
    inFlight = { intent, gen };
    const fields = { known: knownItems() };
    if (intent.series) fields.series = intent.series;
    if (intent.force) fields.force = true;
    send('guide-request', fields);
  }

  const enabledOrForced = () => enabled || intents.some((i) => i.force === true);

  /** Eine Handlung des Nutzers (force) verdrängt einen Hinweis, der nur wartet (Ziel unsichtbar, Seite verdeckt oder inaktiv):
   *  Er hielt sonst `pump` auf (`active`), und die gewünschte Folge käme nie. */
  function dropWaiting() {
    if (!active) return;
    const series = !!active.series;
    active = null;
    hideVisual();
    if (series) release();
  }

  function enqueue(intent) {
    if (intent.force === true) dropWaiting();
    const key = `${intent.type}|${intent.id ?? ''}|${intent.series ?? ''}`;
    if (intents.some((i) => `${i.type}|${i.id ?? ''}|${i.series ?? ''}` === key)) return;
    if (inFlight && `${inFlight.intent.type}|${inFlight.intent.id ?? ''}|${inFlight.intent.series ?? ''}` === key) return;
    intents.push(intent);
    pump();
  }

  function begin({ ids, single }) {
    active = single ? { series: null, id: single, revealed: false, announced: null } : { series: createSeries(ids, hintVisible), id: null, revealed: false, announced: null };
    if (!single) {
      if (active.series.ids.length === 0) { active = null; return false; }
      active.id = active.series.ids[0];
    }
    ensureNodes().check.checked = false;
    sayStep(render());
    layout();
    return true;
  }

  function resolve(intent, gs) {
    const force = intent.force === true;
    const granted = gs && gs.granted === true;
    const done = (shown) => { if (!shown) { if (granted) release(); inFlight = null; pump(); } else inFlight = null; };
    if (!force && !(enabled && gs && gs.error !== true)) { done(false); return; }
    if (intent.type === 'open') {
      const plan = atOpen(win, gs, { enabled: true, hasProjects: hasProjects(), visible: hintVisible });
      if (plan.series && granted) { done(begin({ ids: plan.series })); return; }
      if (plan.single) { if (granted) release(); inFlight = null; if (!begin({ single: plan.single })) pump(); return; }
      done(false);
      return;
    }
    if (intent.type === 'series') {
      if (!force && !granted) { inFlight = null; pump(); return; }
      const ids = (GUIDE_SERIES[win] ?? []).filter((id) => {
        const h = hintById(id);
        return h && (hasProjects() || !h.needsProjects) && (intent.all === true || !isSeen(gs, h));
      });
      done(begin({ ids }));
      return;
    }
    const h = hintById(intent.id);
    if (!h || (!force && isSeen(gs, h)) || (h.kind === 'bubble' && !hintVisible(h.id))) { done(false); return; }
    if (granted) release();
    inFlight = null;
    if (h.kind === 'chip') { if (triggerChip) triggerChip(h.id); pump(); return; }
    if (!begin({ single: h.id })) pump();
  }

  function finish() {
    const hadFocus = !!(nodes && nodes.bubble.contains(doc.activeElement));
    active = null;
    hideVisual();
    if (hadFocus) {
      const back = before && before.isConnected ? before : null;
      before = null;
      if (back) back.focus(); else if (fallbackFocus) fallbackFocus();
    }
    afterPause();
  }

  function turnOff() {
    send('guide-enabled', { on: false });
    enabled = false;
    gen += 1;
    intents.length = 0;
    clearChips();
  }

  function advance() {
    if (!active) return;
    const h = hintById(active.id);
    const item = [{ id: h.id, v: h.v }];
    if (nodes.check.checked) {
      send('guide-seen', { items: item, release: !!active.series });
      finish();
      turnOff();
      return;
    }
    if (!active.series) { send('guide-seen', { items: item, release: false }); finish(); return; }
    const next = nextStep(active.series, hintVisible);
    if (next.done) { send('guide-seen', { items: item, release: true }); finish(); return; }
    send('guide-seen', { items: item, release: false });
    active.series = next.series;
    active.id = next.series.ids[next.series.i];
    active.revealed = false;
    sayStep(render());
    layout();
  }

  function requestClose() {
    if (!active) return;
    const h = hintById(active.id);
    if (nodes.check.checked) { advance(); return; }
    const items = active.series ? closeItems(active.series) : [{ id: h.id, v: h.v }];
    send('guide-seen', { items, release: !!active.series });
    finish();
  }

  // ---------- Chips ----------

  function clearChip(id) {
    const c = chips.get(id);
    if (!c) return;
    c.node.remove();
    chips.delete(id);
  }

  function clearChips() { for (const id of Array.from(chips.keys())) clearChip(id); }

  function chipButton(label, action, primary, onAction) {
    const b = el('button', { className: primary ? 'wb-guide-chip__btn wb-guide-chip__btn--primary' : 'wb-guide-chip__btn', text: label, attrs: { type: 'button' } });
    holdFocus(b);
    b.addEventListener('click', () => onAction(action));
    return b;
  }

  /** Zeichnet den Leistenhinweis `id` in `slot`; `onAction('ok'|'show'|'no')` bestimmt die Seite. Gibt den Knoten zurück. */
  function chip(id, { slot, onAction, again = false }) {
    clearChip(id);
    const h = hintById(id);
    if (!h || h.kind !== 'chip' || !slot) return null;
    const term = id === 'cockpit.terminal';
    const rest = hintText(h, again ? 'again' : 'text') || hintText(h, 'text');
    const shortText = hintText(h, again ? 'again' : 'short') || hintText(h, 'short');
    const long = term
      ? [el('b', { text: `${hintText(h, 'title')}:` }), ` ${rest}`]
      : again ? [rest] : [el('b', { text: hintText(h, 'title') }), ` ${rest}`];
    const short = term ? [el('b', { text: GUIDE_TEXTS.chipTerminalLead }), ` ${shortText}`] : [shortText];
    const node = el('span', {
      className: `wb-guide-chip ${term ? 'wb-guide-chip--term' : 'wb-guide-chip--offer'}`,
      attrs: { role: 'group', 'aria-label': GUIDE_TEXTS.chipLabel },
      dataset: { guide: id },
    },
    icon('lightbulb'),
    el('span', { className: 'wb-guide-chip__t' },
      el('span', { className: 'wb-guide-chip__long' }, ...long),
      el('span', { className: 'wb-guide-chip__short' }, ...short)),
    ...(term
      ? [chipButton(GUIDE_TEXTS.done, 'ok', false, onAction)]
      : [chipButton(GUIDE_TEXTS.show, 'show', true, onAction), chipButton(GUIDE_TEXTS.no, 'no', false, onAction)]));
    slot.classList.add('wb-guide-slot', term ? 'wb-guide-slot--term' : 'wb-guide-slot--offer');
    slot.append(node);
    chips.set(id, { node, slot });
    announce(fillText(GUIDE_TEXTS.announceSingle, { title: hintText(h, 'title') }));
    return node;
  }

  // ---------- Öffentliche Schnittstelle ----------

  function setState(gs) {
    gstate = gs;
    if (!inFlight) return;
    const { intent, gen: g } = inFlight;
    if (g !== gen) { inFlight = null; if (gs && gs.granted === true) release(); pump(); return; }
    resolve(intent, gs);
  }

  function setEnabled(on) {
    const next = on === true;
    if (enabled === next) return;
    enabled = next;
    if (next) return;
    gen += 1;
    intents.length = 0;
    clearChips();
    if (active) {
      const series = !!active.series;
      active = null;
      hideVisual();
      if (series) release();
    }
  }

  function hideSoft() {
    intents.length = 0;
    if (!active) return false;
    const series = !!active.series;
    active = null;
    hideVisual();
    if (series) release();
    return true;
  }

  function handleF6(activeElement) {
    if (!active || !nodes || !popOpen(nodes.bubble)) return false;
    if (nodes.bubble.contains(activeElement)) {
      const back = before && before.isConnected ? before : null;
      before = null;
      if (back) back.focus(); else if (fallbackFocus) fallbackFocus();
      return true;
    }
    before = activeElement ?? null;
    nodes.primary.focus();
    return true;
  }

  function closeByEsc() {
    if (!active || !nodes || !popOpen(nodes.bubble) || !nodes.bubble.contains(doc.activeElement)) return false;
    requestClose();
    return true;
  }

  const guide = {
    setState,
    setEnabled,
    openWindow() { if (enabled && win !== 'cockpit') enqueue({ type: 'open', series: win }); },
    trigger(id, { force = false } = {}) {
      if (!hintById(id) || (!enabled && !force)) return;
      enqueue({ type: 'single', id, force });
    },
    startSeries({ force = false, all = false } = {}) {
      if (!enabled && !force) return;
      enqueue({ type: 'series', series: win, force, all });
    },
    hideSoft,
    relayout() { schedule(); },
    isOpen: () => !!nodes && popOpen(nodes.bubble),
    contains: (node) => (!!nodes && nodes.bubble.contains(node)) || Array.from(chips.values()).some((c) => c.node.contains(node)),
    handleF6,
    closeByEsc,
    chip,
    clearChip,
    getState: () => ({ state: gstate, enabled }),
    announce: (text) => announce(text),
    fallbackFocus: () => { if (fallbackFocus) fallbackFocus(); },
  };

  if (view) {
    view.addEventListener('resize', () => schedule());
    doc.addEventListener('scroll', () => schedule(), { capture: true, passive: true });
    doc.addEventListener('focusin', () => schedule());
    doc.addEventListener('focusout', () => schedule());
  }
  return guide;
}
