// central-stats.js – Bereich „Statistik“ der Zentrale: Umfang aus der Auswahl links, Zeitraum, Kopf mit Chips und „vorläufig“,
//                    Quellen- und Zählzeile, Leisten, Sprungleiste, Abschnitte mit Überblick und Ranglisten, Drill-down, „Alle ‹n›
//                    zeigen“, MCP-Server, „So zählt die Statistik“, leere Zustände und Tasten
// Zweck: verdrahtet die Übersicht central-stats und den Zählstand
//        central-stats-reading mit dem festen Gerüst in central.html (#central-panel-stats) über die reinen Regeln
//        (central-stats-format.js) und das Zeichnen (central-stats-view.js). Hier wird nichts gerechnet außer der Folge unter der Maus.
// Stand: 2026-12-08

import { dropAttr, setAttr, setHidden } from './dom.js';
import { pinMultiClick } from './central-roll.js';
import { keepOrder } from './central-list.js';
import { artifactsDayKey, artifactsMemberKey } from './central-artifacts.js';
import { STATS_TEXTS, normalizeStats, statsScope, statsView } from './central-stats-format.js';
import { createStatsHints } from './central-stats-hints.js';
import {
  STATS_SECTION_ICONS, createStatsSections, drawStatsBars, drawStatsChips, drawStatsEmpty, drawStatsJump, drawStatsReading, drawStatsSource,
  statsJumpTop,
} from './central-stats-view.js';

/** So viele Zeilen zeigt eine Rangliste zuerst. */
export const STATS_SHOWN = 10;
/** „Alle ‹n› zeigen“ zeigt bis hierhin, „‹k› weitere zeigen“ legt so viele dazu (4.8; nie mehr als 200 neue Zeilen auf einmal, 4.14). */
export const STATS_STEP = 200;
/** Zahlen rücken höchstens einmal je so viele Millisekunden vor. */
const DATA_MS = 1000;

const T = STATS_TEXTS;
const plainKey = ev => !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.isComposing;
const isText = value => typeof value === 'string' && value !== '';
const count = value => (Number.isInteger(value) && value >= 0 ? value : 0);

/**
 * Bereich „Statistik“ (Vertrag und Regeln im Kopf).
 */
export function createCentralStats(root, {
  bridge, byId, doc = globalThis.document, win = null, now = () => Date.now(), tz = undefined, send = () => {},
  chooseSelection = () => {}, onEscape = () => {}, onPrefs = () => {},
} = {}) {
  const els = {
    scroll: byId('central-stats-scroll'), title: byId('central-stats-title'), chips: byId('central-stats-chips'), source: byId('central-stats-source'),
    reading: byId('central-stats-reading'), readingText: byId('central-stats-reading-text'), readingBar: byId('central-stats-reading-bar'),
    bars: byId('central-stats-bars'), jump: byId('central-stats-jump'), body: byId('central-stats-body'), loading: byId('central-stats-loading'),
    empty: byId('central-stats-empty'), sections: byId('central-stats-sections'),
  };
  const readingParts = { box: els.reading, text: els.readingText, bar: els.readingBar,
    fill: els.readingBar ? Array.from(els.readingBar.children ?? [])[0] ?? null : null };
  const log = text => {
    if (bridge && typeof bridge.log === 'function') bridge.log('warn', text);
  };
  const setTimer = (fn, ms) => (win && typeof win.setTimeout === 'function' ? win.setTimeout(fn, ms) : setTimeout(fn, ms));
  const clearTimer = id => (win && typeof win.clearTimeout === 'function' ? win.clearTimeout(id) : clearTimeout(id));

  let latest = null; // letzte erfolgreiche Übersicht (normalizeStats)
  let drawn = null; // die zuletzt gezeichnete (bis zum gebündelten Zeichnen bleibt sie für andere Anlässe)
  let failed = false;
  let firstPass = false; // neuester Stand (Host)
  let drawnFirst = false; // der mit den Zahlen gezeichnete: folgt im selben 1-s-Takt
  let pendingTop = false; // Umfang wechselte bei verstecktem Bereich: beim nächsten Zeigen an den Anfang
  let reading = null; // { done, total, percent, paused } aus central-stats-reading
  let shown = false;
  let active = true;
  let minimized = false;
  let selection = 'all';
  let rowsOfBand = [];
  let projects = [];
  let frame = null;
  let remembered = null;
  let period = 'all';
  let scope = statsScope('all', {});
  let scopeSig = JSON.stringify(scope);
  const memberOf = artifactsMemberKey;
  let memberSig = memberOf('all', scope);
  let bandSig = '';
  const dayOf = artifactsDayKey;
  let day = dayOf(now());
  let timer = null; // gebündeltes Zeichnen eines neuen Stands
  let lastDataAt = -Infinity;
  const limits = new Map(); // Liste → Zahl der gezeigten Zeilen
  const mcpOpen = new Set();
  let howOpen = false;
  let hovering = false;
  let held = false; // unter der Maus wurde gezeichnet: beim Verlassen gilt die Folge nach Verbrauch neu
  let drawing = false; // mitten im Zeichnen: ein Freigeben der Maus daraus zeichnet nicht ein zweites Mal
  let redrawAfter = false; // die Maus wurde mitten im Zeichnen frei: danach einmal nach Verbrauch zeichnen (nicht verschachtelt)
  const drawnOrder = new Map(); // Liste → Schlüssel in der zuletzt gezeichneten Folge
  let jumpStop = 'overview';
  let view = null;
  let hintsShown = false; // der Abschnitt „Hinweise“ ist gezeichnet und zu sehen
  let hintsHover = false; // Maus über ihm
  let hintsHeld = false; // dabei gezeichnet: beim Verlassen ordnet er nach der Regel

  // ---------- Folge, Länge ----------

  const limitOf = list => limits.get(list) ?? STATS_SHOWN;

  /** Folge einer Liste: unter der Maus die gezeichnete (keepOrder), sonst die nach Verbrauch. */
  function arrange(list, rows) {
    if (!hovering || !drawnOrder.has(list)) {
      drawnOrder.set(list, rows.map(r => r.key));
      return rows;
    }
    const byKey = new Map(rows.map(r => [r.key, r]));
    const keys = keepOrder(drawnOrder.get(list), rows.map(r => r.key));
    drawnOrder.set(list, keys);
    return keys.map(k => byKey.get(k));
  }

  // ---------- Fokus ----------

  const hiddenUp = node => {
    for (let n = node; n && n !== root; n = n.parentNode) if (n.hidden) return true;
    return false;
  };
  const connected = node => !!node && (typeof node.isConnected === 'boolean' ? node.isConnected : root.contains(node));

  /** Wo lag der Fokus im Bereich? (Knopf mit data-act, data-key, data-list bzw. data-sec) */
  function focusSpot() {
    const a = doc ? doc.activeElement : null;
    if (!a || !root.contains(a)) return null;
    const d = a.dataset ?? {};
    return { node: a, act: d.act ?? null, key: d.key ?? null, list: d.list ?? null, sec: d.sec ?? null };
  }

  /** Nach dem Zeichnen: derselbe Knopf, sonst der an seine Stelle getretene, sonst die Rollfläche (nie ins Nichts). */
  function refocus(spot) {
    if (!spot || !doc) return;
    const a = doc.activeElement;
    if (a && a !== doc.body && !root.contains(a)) return; // der Fokus ist anderswo hingegangen: nicht zurückholen
    if (a === spot.node && connected(a) && !hiddenUp(a)) return;
    if (a && a !== doc.body && a !== spot.node && !hiddenUp(a)) return;
    if (connected(spot.node) && !hiddenUp(spot.node)) { // nur verschoben: derselbe Knoten (auch ein Verweis in „Hinweise“)
      spot.node.focus({ preventScroll: true });
      return;
    }
    const buttons = Array.from(root.querySelectorAll ? root.querySelectorAll('button') : []).filter(b => !hiddenUp(b));
    let target = null;
    if (spot.sec !== null) target = buttons.find(b => b.dataset.sec === spot.sec) ?? buttons.find(b => b.dataset.sec === jumpStop) ?? null;
    else if (spot.act !== null) {
      target = buttons.find(b => b.dataset.act === spot.act && (spot.key === null || b.dataset.key === spot.key) && (spot.list === null || b.dataset.list === spot.list)) ?? null;
      if (!target && (spot.act === 'more' || spot.act === 'less')) {
        target = buttons.find(b => b.dataset.act === (spot.act === 'more' ? 'less' : 'more') && b.dataset.list === spot.list) ?? null;
      }
    }
    (target ?? els.scroll).focus({ preventScroll: true });
  }

  // ---------- Zeichnen ----------

  /** Zählzeile (4.5): Wortlaut je Umfang, „pausiert“ vom Host oder bei nicht aktiver Zentrale; ohne Stand verborgen. */
  function readingNow() {
    if (!reading) return null;
    const percent = Math.max(0, Math.min(100, Math.round(Number(reading.percent) || 0)));
    const done = count(reading.done);
    const total = count(reading.total);
    const kind = scope.kind;
    const base = kind === 'folder' ? T.readingProject(percent)
      : kind === 'session' || kind === 'attached' ? T.readingSession(percent)
        : kind === 'side' ? T.readingSide(done, total, percent) : T.readingAll(done, total, percent);
    return { text: reading.paused === true || !active ? `${base}${T.paused}` : base, percent };
  }

  function drawReading() {
    drawStatsReading(readingParts, readingNow());
  }

  // ---------- Hinweise ----------

  const hints = createStatsHints({
    doc, win, now, tz, send,
    copy: text => send('clipboard-write', { text }),
    openLink: uri => send('open-link', { uri }),
    onMore: () => handle('all-projects'),
  });
  hints.node.addEventListener('pointerenter', () => { hintsHover = true; });
  hints.node.addEventListener('pointerleave', () => {
    hintsHover = false;
    if (!hintsHeld) return;
    hintsHeld = false;
    redrawHints();
  });

  /** Abschnitt „Hinweise“ zeichnen; ein Fehler darin hält den übrigen Bereich nicht auf. */
  function drawHints() {
    if (hintsHover) hintsHeld = true;
    try {
      hints.update({ scope, period, projects, active, firstPass: drawnFirst, hovering: hintsHover });
    } catch (err) {
      log(`Statistik: Hinweise nicht gezeichnet: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
    }
  }

  /** Nur „Hinweise“ neu (neue Nachricht, Zentrale aktiv oder nicht, Maus weg), ohne den übrigen Bereich. */
  function redrawHints() {
    if (!shown || minimized || !hintsShown) return;
    const spot = focusSpot();
    drawHints();
    refocus(spot);
  }

  /** Der Abschnitt ist nicht zu sehen: es kommt kein pointerleave, und ein wartender Rest ruht. */
  function releaseHints() {
    hints.hide();
    hintsHover = false;
    hintsHeld = false;
  }

  const sectionsView = createStatsSections(els.sections, {
    first: STATS_SHOWN,
    extra: { hints: hints.node },
    onAct: (act, data) => handle(act, data),
    onHover: on => {
      if (hovering === on) return;
      hovering = on;
      if (on || !held) return;
      held = false;
      if (!drawing) draw(); // die Folge nach Verbrauch
      else redrawAfter = true; // beim Zeichnen selbst: gleich danach einmal, sonst bliebe die gehaltene Folge bis zu neuen Daten stehen
    },
  });

  /** Bereich zeichnen (nur gezeigt und nicht minimiert) mit dem zuletzt gezeigten Stand. */
  function draw() {
    if (!shown || minimized) return;
    if (hovering) held = true;
    drawing = true;
    try {
      const spot = focusSpot();
      const data = drawn;
      view = data ? statsView(data, scope, { period, now: now(), tz, titles: rowsOfBand, firstPass: drawnFirst, projects }) : null;
      const empty = view ? view.empty : null;
      const loading = !view || (empty !== null && empty.place === 'loading');
      const provisional = !loading && drawnFirst && !(empty && (empty.kind === 'attached' || empty.kind === 'nothing'));
      drawStatsChips(els.chips, { scope, period, provisional });
      drawStatsSource(els.source, data ? T.source({ date: data.weights.date, archive: data.archive, period }) : '');
      drawReading();
      drawStatsBars(els.bars, { failed, rebuilt: data ? data.rebuilt : false });
      setHidden(els.loading, !loading);
      if (loading) setAttr(els.body, 'aria-busy', 'true');
      else dropAttr(els.body, 'aria-busy');
      drawStatsEmpty(els.empty, loading ? null : empty, { onAction: id => handle(id, {}) });
      const content = !loading && empty === null;
      // Zeitraum ohne Antworten: „Hinweise“ bleibt stehen
      const only = !loading && empty !== null && empty.kind === 'period' && view.sections.includes('hints') ? ['hints'] : null;
      setHidden(els.sections, !content && only === null);
      setHidden(els.jump, !content);
      hintsShown = only !== null || (content && view.sections.includes('hints'));
      if (hintsShown) drawHints();
      else releaseHints();
      if (!content && only === null) sectionsView.settle();
      if (content) {
        if (!view.sections.includes(jumpStop)) jumpStop = view.sections[0];
        drawStatsJump(els.jump, view.sections.map(key => ({ key, label: T.sections[key], icon: STATS_SECTION_ICONS[key] })), jumpStop);
      }
      if (content || only !== null) sectionsView.update({ view, firstPass: drawnFirst, period, limitOf, arrange, mcpOpen, howOpen, only });
      refocus(spot);
    } catch (err) {
      log(`Statistik: Bereich nicht gezeichnet: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
    } finally {
      drawing = false;
      if (redrawAfter) {
        redrawAfter = false;
        setTimer(() => draw(), 0);
      }
    }
  }

  /** Neuer Stand: sofort, wenn der letzte länger als eine Sekunde her ist, sonst gebündelt zur nächsten Sekunde. */
  function drawData() {
    if (!shown || minimized) return;
    if (timer !== null) return;
    const wait = lastDataAt + DATA_MS - now();
    if (wait <= 0) {
      drawLatest();
      return;
    }
    timer = setTimer(() => {
      timer = null;
      drawLatest();
    }, wait);
  }

  /** Mit dem neuesten Stand zeichnen. */
  function drawLatest() {
    if (timer !== null) {
      clearTimer(timer);
      timer = null;
    }
    if (!shown || minimized) return;
    if (drawn !== latest || drawnFirst !== firstPass) lastDataAt = now();
    drawn = latest;
    drawnFirst = firstPass;
    draw();
  }

  // ---------- Handlungen ----------

  function focusContent() {
    if (!focusRegion('jump')) focusRegion('scroll');
  }

  function handle(act, data = {}) {
    if (act === 'more') {
      const limit = limitOf(data.list);
      limits.set(data.list, limit <= STATS_SHOWN ? STATS_STEP : limit + STATS_STEP);
      draw();
    } else if (act === 'less') {
      limits.set(data.list, STATS_SHOWN);
      draw();
    } else if (act === 'mcp') {
      if (mcpOpen.has(data.key)) mcpOpen.delete(data.key);
      else mcpOpen.add(data.key);
      draw();
    } else if (act === 'how') {
      howOpen = !howOpen;
      draw();
    } else if (act === 'pick') {
      if (!isText(data.key)) return;
      choose(data.key);
      if (els.title) els.title.focus({ preventScroll: true });
    } else if (act === 'period-all') {
      try {
        onPrefs({ period: 'all' });
      } catch (err) {
        log(`Statistik: Zeitraum nicht gestellt: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
      }
      focusContent();
    } else if (act === 'all-projects') {
      choose('all');
      focusContent();
    }
  }

  function choose(key) {
    try {
      chooseSelection(key);
    } catch (err) {
      log(`Statistik: Umfang nicht gestellt: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
    }
  }

  // ---------- Sprungleiste (4.6) ----------

  const jumpButtons = () => Array.from(els.jump.children ?? []).filter(b => b.dataset && isText(b.dataset.sec));

  function setStop(sec) {
    jumpStop = sec;
    for (const b of jumpButtons()) setAttr(b, 'tabindex', b.dataset.sec === sec ? '0' : '-1');
  }

  /** Zum Abschnitt rollen (scrollTop, nie scrollIntoView), bis seine Überschrift 12 px unter der Leiste steht; Fokus auf sie. */
  function jumpTo(sec) {
    const head = byId(`central-stats-h-${sec}`);
    if (!head || hiddenUp(head)) return;
    setStop(sec);
    const box = els.scroll.getBoundingClientRect();
    const nav = els.jump.getBoundingClientRect();
    const rect = head.getBoundingClientRect();
    const clientTop = Number.isFinite(els.scroll.clientTop) ? els.scroll.clientTop : 0;
    const top = statsJumpTop({ current: els.scroll.scrollTop, viewTop: box.top + clientTop, headingTop: rect.top, navHeight: nav.bottom - nav.top,
      max: els.scroll.scrollHeight - els.scroll.clientHeight });
    if (els.scroll.scrollTop !== top) els.scroll.scrollTop = top;
    head.focus({ preventScroll: true });
  }

  els.jump.addEventListener('click', ev => {
    const b = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('button') : null;
    if (b && els.jump.contains(b) && isText(b.dataset.sec)) jumpTo(b.dataset.sec);
  });
  els.jump.addEventListener('keydown', ev => {
    if (!plainKey(ev)) return;
    const b = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('button') : null;
    if (!b || !els.jump.contains(b) || !isText(b.dataset.sec)) return;
    if (ev.key === 'Enter') {
      ev.preventDefault(); // kein Klick des Browsers dazu; gehalten wirkt es einmal
      if (!ev.repeat) jumpTo(b.dataset.sec);
      return;
    }
    if (ev.shiftKey) return;
    const list = jumpButtons();
    const at = list.indexOf(b);
    let next = -1;
    if (ev.key === 'ArrowRight') next = Math.min(list.length - 1, at + 1);
    else if (ev.key === 'ArrowLeft') next = Math.max(0, at - 1);
    else if (ev.key === 'Home') next = 0;
    else if (ev.key === 'End') next = list.length - 1;
    else return;
    ev.preventDefault();
    setStop(list[next].dataset.sec);
    list[next].focus({ preventScroll: true });
  });
  // Fokus in der Sprungleiste (Maus, Tab): der Knopf mit dem Fokus nimmt den Tab-Halt.
  els.jump.addEventListener('focusin', ev => {
    const b = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('button') : null;
    if (b && isText(b.dataset.sec) && b.dataset.sec !== jumpStop) setStop(b.dataset.sec);
  });

  // Esc im Bereich: Fokus in die Liste des Bands (wie Esc im leeren Suchfeld der anderen Bereiche).
  els.scroll.addEventListener('keydown', ev => {
    if (ev.key !== 'Escape' || !plainKey(ev) || ev.shiftKey || ev.defaultPrevented) return;
    ev.preventDefault();
    onEscape();
  });

  // Doppelklick: der zweite Druck gilt dem Ziel des ersten (der erste Klick baut den Inhalt um).
  pinMultiClick(els.scroll, { doc, win: win ?? undefined });

  // ---------- Bereich ----------

  function focusRegion(name) {
    if (name === 'jump') {
      if (els.jump.hidden) return false;
      const list = jumpButtons();
      const stop = list.find(b => b.getAttribute('tabindex') === '0') ?? list[0] ?? null;
      if (!stop) return false;
      stop.focus({ preventScroll: true });
      return true;
    }
    if (name === 'scroll') {
      els.scroll.focus({ preventScroll: true });
      return true;
    }
    return false;
  }

  /** Signatur des Bands, soweit sie den Bereich ändert (Titel und Ordner der Sitzungen, Namen der Projekte). */
  const bandOf = (sessions, list) => `${sessions.map(r => `${r.sessionId}\u0001${r.title ?? ''}\u0001${r.cwd ?? ''}`).join('\u0002')}\u0003`
    + list.map(p => (p && typeof p === 'object' ? `${p.key}\u0001${p.name ?? ''}\u0001${p.cwd ?? ''}\u0001${p.exists !== false}` : '')).join('\u0002');

  return {
    start() {},
    /** Gezeigt, Fenster, Auswahl links und Zeitraum (central-page.js ruft es bei jedem Stand, jeder Wahl und jedem Bereichswechsel). */
    update({ shown: nextShown = false, active: nextActive = true, minimized: nextMinimized = false, selection: nextSelection = 'all', sessions = [],
      projects: nextProjects = [], frame: nextFrame = null, remembered: nextRemembered = null, period: nextPeriod = 'all' } = {}) {
      rowsOfBand = Array.isArray(sessions) ? sessions.filter(s => s && typeof s === 'object' && isText(s.sessionId)) : [];
      projects = Array.isArray(nextProjects) ? nextProjects : [];
      frame = nextFrame;
      remembered = nextRemembered;
      const nextScope = statsScope(nextSelection, { sessions: rowsOfBand, projects, frame, remembered });
      const nextScopeSig = JSON.stringify(nextScope);
      const scopeChanged = nextScopeSig !== scopeSig || nextSelection !== selection;
      const nextMember = memberOf(nextSelection, nextScope);
      const memberChanged = nextMember !== memberSig;
      const periodChanged = nextPeriod !== period;
      const nextDay = dayOf(now());
      const dayChanged = nextDay !== day;
      const activeChanged = (nextActive !== false) !== active;
      const becameShown = nextShown === true && !shown;
      const restored = nextMinimized !== true && minimized;
      if (shown && nextShown !== true) hints.leave(); // offene Zeilen schließen sich
      if (becameShown) hints.enter(); // wird neu geprüft, auch wenn der Abschnitt gerade nicht zu sehen ist
      selection = nextSelection;
      scope = nextScope;
      scopeSig = nextScopeSig;
      memberSig = nextMember;
      period = nextPeriod;
      day = nextDay;
      active = nextActive !== false;
      shown = nextShown === true;
      minimized = nextMinimized === true;
      if (memberChanged || periodChanged) drawnOrder.clear(); // die gehaltene Folge gilt nicht mehr
      if (memberChanged) pendingTop = true;
      if (!shown || minimized) {
        releaseHints();
        if (hovering || held) { // verborgen: kein pointerleave – die Maus gilt nicht mehr als darüber
          hovering = false;
          held = false;
          sectionsView.release();
        }
        return;
      }
      if (pendingTop) {
        pendingTop = false; // neuer Umfang, auch bei verstecktem Bereich: an den Anfang (4.2)
        if (els.scroll.scrollTop !== 0) els.scroll.scrollTop = 0;
      }
      const nextBand = bandOf(rowsOfBand, projects);
      const bandChanged = nextBand !== bandSig;
      bandSig = nextBand;
      if (becameShown || restored || memberChanged || periodChanged) drawLatest();
      else if (scopeChanged || bandChanged || dayChanged) draw();
      else if (activeChanged) {
        drawReading();
        redrawHints(); // „werden geprüft, sobald die Zentrale aktiv ist“
      }
    },
    /** central-stats, central-stats-reading und central-stats-hints des Hosts (auch bei verstecktem Bereich). */
    receive(message) {
      if (!message || typeof message !== 'object') return;
      if (message.type === 'central-stats-hints') {
        hints.receive(message); // merkt nur
        redrawHints();
        return;
      }
      if (message.type === 'central-stats-reading') {
        const r = message.reading;
        reading = r && typeof r === 'object' ? { done: r.done, total: r.total, percent: r.percent, paused: r.paused === true } : null;
        const next = message.firstPass === true;
        const firstChanged = next !== firstPass;
        firstPass = next;
        if (!shown || minimized) return;
        drawReading();
        if (firstChanged) drawData(); // die Marke „vorläufig“ und der Kasten folgen den Zahlen im 1-s-Takt
        return;
      }
      if (message.type !== 'central-stats') return;
      const next = normalizeStats(message);
      if (next.failed) {
        failed = true; // der letzte Stand bleibt stehen (4.5)
        if (shown && !minimized) draw();
        return;
      }
      failed = false;
      latest = next;
      firstPass = next.firstPass;
      drawData();
    },
    /** Zählstand aus central-stats-reading { done, total, percent, paused } oder null – für die Zeile im Band. */
    reading() {
      return reading ? { ...reading } : null;
    },
    regionOf(node) {
      if (!node) return null;
      if (els.jump.contains(node)) return 'jump';
      if (node === els.scroll || els.scroll.contains(node) || root.contains(node)) return 'scroll';
      return null;
    },
    focusRegion,
    /** Letzte erfolgreiche Übersicht oder null. */
    state: () => latest,
  };
}
