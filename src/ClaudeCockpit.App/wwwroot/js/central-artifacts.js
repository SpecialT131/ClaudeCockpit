// central-artifacts.js – Bereich „Artefakte“ der Zentrale: Umfang aus der Auswahl links, Zeitraum, Suche, Sortierung, „Gelöschte
//                        zeigen“, Liste mit aufklappbaren Bezügen, Zahl am Reiter, Lesezeile und Leiste,
//                        Detail, Öffnen, „Link kopieren“, „Zur Sitzung“, Kontextmenü und Tasten
// Stand: 2026-12-08

import { moveFocus, onPress, placeInOrder, scrollWithin, setAttr, setHidden } from './dom.js';
import { followFocus } from './central-roll.js';
import { keepOrder } from './central-list.js';
import { readingView } from './central-quota.js';
import { PROJECT_SORTS } from './artifact-project-prefs.js';
import {
  ARTIFACTS_TEXTS, artifactsEmptyView, artifactsScope, filterArtifacts, normalizeArtifacts, orderArtifacts, scopeArtifacts, sourceLine,
} from './central-artifacts-format.js';
import {
  createArtifactRows, drawArtBars, drawArtChips, drawArtDeleted, drawArtListEmpty, drawArtReading, drawArtSort, drawArtSource, drawArtSub,
  drawArtWide,
} from './central-artifacts-view.js';
import { createArtifactsDetail } from './central-artifacts-detail.js';

/** So viele Artefakte zeichnet die Liste auf einmal (4.7: DOM klein halten), „weitere Artefakte zeigen“ legt so viele dazu. */
export const ARTIFACTS_PAGE = 200;

export const artifactsMemberKey = (sel, s) => JSON.stringify([sel, s.kind, s.kind === 'folder' || s.kind === 'all' || s.kind === 'none' ? s.folders : s.sessionIds]);
/** Kalendertag der Ortszeit als Schlüssel (nach Mitternacht gelten Zeitraum und Zeiten neu; auch im Bereich „Statistik“). */
export const artifactsDayKey = ms => { const d = new Date(ms); return `${d.getFullYear()}-${d.getMonth()}-${d.getDate()}`; }; // format-ok: Rechnung
/** So viele Bezüge zeigt ein aufgeklapptes Artefakt, bevor „‹n› weitere Bezüge zeigen“ kommt (4.7). */
export const REFS_SHOWN = 3;

const plainKey = ev => !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.isComposing;
/** Strg+C ohne weitere Zusatztaste. */
const isCopyKey = ev => ev.ctrlKey === true && !ev.altKey && !ev.metaKey && !ev.shiftKey && !ev.isComposing
  && (ev.key === 'c' || ev.key === 'C' || ev.keyCode === 67);
const READING_SCOPE = Object.freeze({ all: 'all', folder: 'project', session: 'project', side: 'selection', attached: 'project', none: 'project' });
const refSigOf = ref => `${ref.at ?? ''}|${ref.change}|${ref.session ?? ''}`;

/**
 * Bereich „Artefakte“ (Vertrag und Regeln im Kopf).
 */
export function createCentralArtifacts(root, {
  bridge, byId, doc = globalThis.document, win = null, now = () => Date.now(), tz = undefined, notices = null, send = () => {},
  chooseSelection = () => {}, onArea = () => {}, onEscape = () => {}, onBadge = () => {}, onPrefs = () => {}, onToSession = () => false,
} = {}) {
  const els = {
    scroll: byId('central-artifacts-scroll'), top: byId('central-artifacts-top'), chips: byId('central-artifacts-chips'),
    source: byId('central-artifacts-source'), reading: byId('central-artifacts-reading'), readingText: byId('central-artifacts-reading-text'),
    readingBar: byId('central-artifacts-reading-bar'), bars: byId('central-artifacts-bars'), toolbar: byId('central-artifacts-toolbar'),
    search: byId('central-artifacts-search'), searchClear: byId('central-artifacts-search-clear'), sort: byId('central-artifacts-sort'),
    deleted: byId('central-artifacts-deleted'), split: byId('central-artifacts-split'), listScroll: byId('central-artifacts-list-scroll'),
    loading: byId('central-artifacts-loading'), tree: byId('central-artifacts-tree'), empty: byId('central-artifacts-empty'),
    sub: byId('central-artifacts-sub'), subText: byId('central-artifacts-sub-text'), subAct: byId('central-artifacts-sub-act'),
    detail: byId('central-artifacts-detail'), wide: byId('central-artifacts-wide'),
  };
  const readingParts = { box: els.reading, text: els.readingText, bar: els.readingBar,
    fill: els.readingBar ? Array.from(els.readingBar.children ?? [])[0] ?? null : null };
  const log = text => {
    if (bridge && typeof bridge.log === 'function') bridge.log('warn', text);
  };
  const notice = text => {
    if (notices && typeof notices.notice === 'function') notices.notice(text);
  };
  const setTimer = (fn, ms) => (win && typeof win.setTimeout === 'function' ? win.setTimeout(fn, ms) : setTimeout(fn, ms));

  let state = null; // letzte erfolgreiche Übersicht (normalizeArtifacts)
  let failed = false; // das letzte Lesen des Verzeichnisses ist gescheitert (Leiste, 4.5)
  let archive = null; // central-archive { enabled, readable, places }
  let shown = false;
  let active = true;
  let minimized = false;
  let selectionKey = 'all';
  let rowsOfBand = [];
  let projects = [];
  let frame = null;
  let remembered = null;
  let period = 'all';
  let inApp = false;
  let sort = 'recent';
  let reading = null;
  let scope = artifactsScope('all', {});
  let scopeSig = JSON.stringify(scope); // ganze Angabe (Chips, Titel)
  const memberOf = artifactsMemberKey;
  const resultOf = s => JSON.stringify([s.kind, s.folders, s.sessionIds]); // was scopeArtifacts liest
  let memberSig = memberOf('all', scope);
  let resultSig = resultOf(scope);
  let names = new Map(); // folderKey → Name des Projekts im Band
  let query = '';
  let showDeleted = false;
  let limit = ARTIFACTS_PAGE;
  const open = new Set(); // aufgeklappte Artefakte (Schlüssel)
  const allRefs = new Set(); // Artefakte mit allen Bezügen („weitere Bezüge zeigen“)
  let selected = null; // { key: Schlüssel des Artefakts, ref: Signatur des gewählten Bezugs oder null }
  let focusKey = null; // Zeile mit dem Tab-Halt
  let hovering = false;
  let drawnOrder = []; // Schlüssel der Artefakte in der zuletzt gezeichneten Folge (Halten unter der Maus)
  let cache = null;
  let badgeSig = null;
  const dayOf = artifactsDayKey;
  let day = dayOf(now()); // Kalendertag der Ortszeit beim letzten update (nach Mitternacht gelten Zeitraum und Zeiten neu)
  let lastView = null; // { rows, byKey } der zuletzt gezeichneten Liste
  const entries = new Map(); // Zeilenschlüssel → Eintrag von createArtifactRows

  // Kontextmenü: ein offenes Menü hält die Folge wie die Maus (detail.held(), central-artifacts-detail.js).
  const holding = () => hovering || detail.held();
  const needle = () => query.trim().toLowerCase();
  const loaded = () => state !== null;
  const showProject = () => scope.kind === 'all' || scope.kind === 'side';
  // showSession: im Umfang „Sitzung“ nennt der Kopf sie; countAll: „‹n› Bezüge“ nach refCount bei „Alle Projekte“ und Zeitraum
  // „Alle“.
  const ctx = () => ({ now: now(), tz, sort, showProject: showProject(), showSession: scope.kind !== 'session', countAll: scope.kind === 'all' && period === 'all',
    sessions: state ? state.sessions : new Map(), names, needle: needle() });

  /** Bezüge im Umfang und Zeitraum – einmal je Stand, Umfang, Zeitraum und Minute (der Zeitraum hängt am Tag). */
  function scoped() {
    if (!state) return null;
    const t = now();
    const key = `${resultSig}|${period}|${Math.floor(t / 60000)}`;
    if (cache && cache.state === state && cache.key === key) return cache.result;
    const result = scopeArtifacts(state, scope, { period, now: t, tz });
    cache = { state, key, result };
    return result;
  }

  // ---------- Zahl am Reiter ----------

  function badgeNow() {
    const r = scoped();
    if (!r) return { count: null, label: ARTIFACTS_TEXTS.title };
    const n = r.items.filter(item => !item.entry.deleted).length;
    return n > 0 ? { count: n, label: `${ARTIFACTS_TEXTS.title}, ${n}` } : { count: null, label: ARTIFACTS_TEXTS.title };
  }

  function drawBadge() {
    const badge = badgeNow();
    const sig = JSON.stringify(badge);
    if (sig === badgeSig) return;
    badgeSig = sig;
    try {
      onBadge(badge);
    } catch (err) {
      log(`Artefakte: Reiter nicht gezeichnet: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
    }
  }

  // ---------- Auswahl ----------

  function ownerChange() {
    drawnOrder = [];
    limit = ARTIFACTS_PAGE;
  }

  /** Gewähltes Artefakt nur, wenn es im Umfang und Zeitraum liegt und nicht als gelöschtes ausgeblendet ist (4.2, 4.3). */
  function keepSelectionInScope() {
    if (!selected || !state) return;
    const r = scoped();
    const item = r ? r.items.find(i => i.entry.key === selected.key) ?? null : null;
    if (!item || (item.entry.deleted && !showDeleted)) selected = null;
  }

  /** Neue Übersicht: die Wahl folgt einem zusammengelegten Eintrag (Alias), ein verschwundener sagt es (4.12, 4.14). */
  function followData() {
    for (const set of [open, allRefs]) {
      for (const key of [...set]) {
        const entry = state.byKey.get(key) ?? null;
        set.delete(key);
        if (entry) set.add(entry.key);
      }
    }
    if (!selected) return;
    const entry = state.byKey.get(selected.key) ?? null;
    if (!entry) {
      selected = null;
      if (shown && notices && typeof notices.notice === 'function') notices.notice(ARTIFACTS_TEXTS.gone);
      return;
    }
    if (entry.key !== selected.key) selected = { key: entry.key, ref: selected.ref };
    // Claude hat das gewählte Artefakt gelöscht, „Gelöschte zeigen“ ist aus – es fällt aus der Liste wie ein
    // verschwundenes, also derselbe Hinweis (4.12, 4.14).
    if (entry.deleted && !showDeleted) {
      selected = null;
      if (shown && notices && typeof notices.notice === 'function') notices.notice(ARTIFACTS_TEXTS.gone);
      return;
    }
    keepSelectionInScope();
  }

  /** Zeilenschlüssel der Wahl in der gezeichneten Liste (Bezug über seine Signatur, sonst das Artefakt). */
  function selectedRowKey() {
    if (!selected || !state) return null;
    const entry = state.byKey.get(selected.key) ?? null;
    if (!entry) return null;
    if (selected.ref) {
      const ref = entry.refs.find(r => refSigOf(r) === selected.ref) ?? null;
      if (ref) return `b:${entry.key}:${ref.index}`;
    }
    return `a:${entry.key}`;
  }

  // ---------- Liste (4.7) ----------

  function rowsFor(ordered) {
    const out = [];
    const shownItems = ordered.slice(0, limit);
    const more = ordered.length - shownItems.length;
    const size = shownItems.length + (more > 0 ? 1 : 0);
    shownItems.forEach((item, i) => {
      const key = item.entry.key;
      const expandable = item.refs.length > 1;
      const expanded = expandable ? open.has(key) : null;
      out.push({ kind: 'a', key: `a:${key}`, item, expanded, pos: i + 1, size });
      if (!expanded) return;
      const all = allRefs.has(key);
      const refs = all ? item.refs : item.refs.slice(0, REFS_SHOWN);
      const rest = item.refs.length - REFS_SHOWN;
      const level2 = refs.length + (rest > 0 ? 1 : 0);
      refs.forEach((ref, j) => out.push({ kind: 'b', key: `b:${key}:${ref.index}`, ref, entry: item.entry, parent: `a:${key}`, pos: j + 1, size: level2 }));
      if (rest > 0) out.push({ kind: 'm', key: `m:${key}`, entryKey: key, parent: `a:${key}`, n: all ? 0 : rest, pos: level2, size: level2 });
    });
    if (more > 0) out.push({ kind: 'x', key: 'x:more', n: Math.min(ARTIFACTS_PAGE, more), pos: size, size });
    return out;
  }

  /** Die gezeigten Artefakte: Umfang → Suche → „Gelöschte zeigen“ → Sortierung, unter der Maus in der gehaltenen Folge. */
  function orderedItems(r) {
    const visible = filterArtifacts(r.items, query, showDeleted);
    let ordered = orderArtifacts(visible, sort);
    if (holding() && drawnOrder.length > 0) {
      const byKey = new Map(ordered.map(item => [item.entry.key, item]));
      ordered = keepOrder(drawnOrder, ordered.map(item => item.entry.key)).map(key => byKey.get(key));
    }
    drawnOrder = ordered.map(item => item.entry.key);
    return ordered;
  }

  const rowView = createArtifactRows({ onToggle: key => toggle(key) });

  function drawRows(rows) {
    const c = ctx();
    const wanted = new Set(rows.map(row => row.key));
    const focusedKey = doc && doc.activeElement && els.tree.contains(doc.activeElement) && doc.activeElement.dataset
      ? doc.activeElement.dataset.key ?? null : null;
    for (const [key, entry] of [...entries]) {
      if (wanted.has(key)) continue; // der Schlüssel trägt die Art der Zeile (a:, b:, m:, x:) – sie wechselt nie
      entry.li.remove();
      entries.delete(key);
    }
    const nodes = [];
    for (const row of rows) {
      let entry = entries.get(row.key);
      if (!entry) {
        entry = rowView.create(row);
        entry.li.dataset.key = row.key;
        entries.set(row.key, entry);
      }
      rowView.update(entry, row, c);
      nodes.push(entry.li);
    }
    placeInOrder(els.tree, nodes);
    // Gewählt und Tab-Halt (rollender tabindex): der Fokus, sonst die Wahl, sonst die erste Zeile.
    // ein gewählter Bezug ohne gezeichnete Zeile (zugeklappt, nicht im Umfang) markiert sein Artefakt.
    let sel = selectedRowKey();
    if (sel !== null && !wanted.has(sel) && selected) sel = `a:${selected.key}`;
    if (focusKey === null || !wanted.has(focusKey)) focusKey = sel !== null && wanted.has(sel) ? sel : rows.length > 0 ? rows[0].key : null;
    for (const [key, entry] of entries) {
      if (entry.kind === 'a' || entry.kind === 'b') setAttr(entry.li, 'aria-selected', key === sel ? 'true' : 'false');
      setAttr(entry.li, 'tabindex', key === focusKey ? '0' : '-1');
    }
    // Die Zeile mit dem Fokus ist weg (zugeklappt, gefiltert): der Tab-Halt nimmt ihn (nie ins Nichts).
    if (focusedKey !== null && !wanted.has(focusedKey) && focusKey !== null && doc && (doc.activeElement === doc.body || !els.tree.contains(doc.activeElement))) {
      const target = entries.get(focusKey);
      if (target) target.li.focus({ preventScroll: true });
    }
    lastView = { rows, byKey: new Map(rows.map(row => [row.key, row])) };
  }

  function drawSub(r) {
    let sub = null;
    if (r && !els.split.hidden) {
      if (scope.kind === 'session' && r.elsewhere > 0) sub = { act: 'whole-project', text: ARTIFACTS_TEXTS.elsewhereSession(r.elsewhere) };
      else if (scope.kind === 'side' && r.elsewhere > 0) sub = { act: 'all-projects', text: ARTIFACTS_TEXTS.elsewhereSide(r.elsewhere) };
      else if (scope.kind === 'folder' && r.subfolders > 0) sub = { act: 'all-projects', text: ARTIFACTS_TEXTS.subfolders(r.subfolders) };
    }
    const hadFocus = !!doc && doc.activeElement === els.subAct;
    drawArtSub({ box: els.sub, text: els.subText, act: els.subAct }, sub);
    if (hadFocus && !sub && !focusRegion('tree')) focusRegion('search');
  }

  function drawReading() {
    const view = readingView(reading, !active, { scope: READING_SCOPE[scope.kind] ?? 'project' });
    drawArtReading(readingParts, view);
  }

  /** Kopf und Liste neu (nur gezeigt). Liste ohne Neubau; leere Zustände, Ordner-Zeile, Schalter, Detail. */
  function draw() {
    if (!shown) return;
    drawArtChips(els.chips, scope);
    drawArtSource(els.source, sourceLine(archive));
    drawReading();
    drawArtBars(els.bars, failed);
    drawArtSort(els.sort, sort);
    setHidden(els.searchClear, els.search.value === '');
    const r = scoped();
    const isLoading = !loaded();
    setHidden(els.loading, !isLoading);
    if (isLoading) setAttr(els.tree, 'aria-busy', 'true');
    else if (els.tree.getAttribute('aria-busy') !== null) els.tree.removeAttribute('aria-busy');
    keepSelectionInScope();
    const ordered = isLoading ? [] : orderedItems(r);
    const empty = artifactsEmptyView({ scope, state, total: state ? state.entries.length : 0, scoped: r ? r.items.length : 0, shown: ordered.length,
      deleted: r ? r.deleted : 0, anyTime: r ? r.anyTime : 0, query, period, showDeleted, reading: reading !== null });
    const wide = empty && empty.place === 'wide' ? empty : null;
    setHidden(els.toolbar, wide !== null);
    setHidden(els.split, wide !== null);
    setHidden(els.wide, wide === null);
    drawArtWide(els.wide, wide, { onAction: id => act(id) });
    drawArtListEmpty(els.empty, empty && empty.place === 'list' ? empty : null, { onAction: id => act(id) });
    drawArtDeleted(els.deleted, wide === null && r ? r.deleted : 0, showDeleted);
    drawRows(rowsFor(ordered));
    detail.closeIfDetached(); // die Zeile des Menüs ist weg (gefiltert, zugeklappt): das Menü schließt
    drawSub(isLoading ? null : r);
    detail.draw();
  }

  // ---------- Detail ----------

  /** Gewähltes Artefakt im Umfang und Zeitraum (Eintrag aus scopeArtifacts) oder null. */
  function selectedItem(r = scoped()) {
    return selected && r ? r.items.find(i => i.entry.key === selected.key) ?? null : null;
  }

  /** Stelle des gewählten Bezugs in refs seines Artefakts oder null. */
  function selectedRefIndex(item) {
    if (!selected || !selected.ref || !item) return null;
    const ref = item.entry.refs.find(x => refSigOf(x) === selected.ref) ?? null;
    return ref ? ref.index : null;
  }

  // ---------- Bedienung der Liste ----------

  function toggle(key) {
    if (open.has(key)) open.delete(key);
    else open.add(key);
    draw();
  }

  /** Wählt die Zeile (Artefakt oder Bezug); andere Zeilen nur der Tab-Halt. */
  function choose(rowKey, { focus = false } = {}) {
    const row = lastView ? lastView.byKey.get(rowKey) ?? null : null;
    if (!row) return;
    if (row.kind === 'a') selected = { key: row.item.entry.key, ref: null };
    else if (row.kind === 'b') selected = { key: row.entry.key, ref: refSigOf(row.ref) };
    focusKey = rowKey;
    draw();
    if (focus) focusRow(rowKey);
  }

  function focusRow(rowKey) {
    const entry = entries.get(rowKey);
    if (!entry) return false;
    entry.li.focus({ preventScroll: true });
    scrollWithin(els.listScroll, entry.li, { block: 'nearest', inline: null });
    return true;
  }

  /** „‹n› weitere …“: Bezüge bzw. 200 weitere Artefakte; liegt der Fokus darauf und die Zeile geht weg, nimmt ihn die erste neue. */
  function more(row) {
    if (row.kind === 'm') {
      if (allRefs.has(row.entryKey)) allRefs.delete(row.entryKey);
      else allRefs.add(row.entryKey);
      focusKey = row.key;
      draw();
      return;
    }
    const firstNew = lastView ? lastView.rows.filter(r => r.kind === 'a').length : 0;
    const hadFocus = !!doc && entries.get('x:more') && doc.activeElement === entries.get('x:more').li;
    limit += ARTIFACTS_PAGE;
    draw();
    const next = lastView ? lastView.rows.filter(r => r.kind === 'a')[firstNew] ?? null : null;
    if (next && (hadFocus || (doc && doc.activeElement === doc.body))) {
      focusKey = next.key;
      draw();
      focusRow(next.key);
    }
  }

  els.tree.addEventListener('click', ev => {
    const li = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('li[data-key]') : null;
    if (!li || !els.tree.contains(li)) return;
    const row = lastView ? lastView.byKey.get(li.dataset.key) ?? null : null;
    if (!row) return;
    if (row.kind === 'm' || row.kind === 'x') more(row);
    else choose(row.key);
  });

  // Doppelklick (4.10): die Hauptaktion wie Eingabe; pinMultiClick (über followFocus an #central-artifacts-scroll) hält den zweiten Druck an
  // der Zeile des ersten. Ein Doppelklick auf den Pfeil klappt nur (zweimal), er öffnet nichts.
  els.tree.addEventListener('dblclick', ev => {
    const li = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('li[data-key]') : null;
    if (!li || !els.tree.contains(li) || !lastView) return;
    const row = lastView.byKey.get(li.dataset.key) ?? null;
    if (!row || (row.kind !== 'a' && row.kind !== 'b')) return;
    const twisty = typeof ev.target.closest === 'function' ? ev.target.closest('.wb-artrow__twisty') : null;
    if (twisty && row.kind === 'a' && row.expanded !== null) return;
    detail.primary(row);
  });

  els.tree.addEventListener('keydown', ev => {
    const li = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('li[data-key]') : null;
    if (!li || !lastView) return;
    const row = lastView.byKey.get(li.dataset.key) ?? null;
    if (!row) return;
    // Strg+C (4.10): der Link des Artefakts, außer es ist Text markiert (dann kopiert der Browser); gehalten einmal.
    if (isCopyKey(ev)) {
      if ((row.kind !== 'a' && row.kind !== 'b') || detail.textSelected()) return;
      ev.preventDefault();
      if (!ev.repeat) detail.copy(row);
      return;
    }
    if (!plainKey(ev)) return;
    const keys = lastView.rows.map(r => r.key);
    if (!ev.shiftKey && (ev.key === 'ArrowDown' || ev.key === 'ArrowUp' || ev.key === 'Home' || ev.key === 'End')) {
      ev.preventDefault();
      const next = moveFocus(keys, row.key, ev.key);
      if (next === null) return;
      const target = lastView.byKey.get(next);
      if (target && (target.kind === 'a' || target.kind === 'b')) choose(next, { focus: true });
      else {
        focusKey = next;
        draw();
        focusRow(next);
      }
      return;
    }
    if (ev.shiftKey) return;
    if (ev.key === 'ArrowRight') {
      ev.preventDefault();
      if (row.kind !== 'a' || row.expanded === null) return;
      if (!row.expanded) {
        open.add(row.item.entry.key);
        focusKey = row.key;
        draw();
        focusRow(row.key);
        return;
      }
      const child = lastView.rows.find(r => r.parent === row.key && r.kind === 'b');
      if (child) choose(child.key, { focus: true });
      return;
    }
    if (ev.key === 'ArrowLeft') {
      ev.preventDefault();
      if (row.kind === 'a') {
        if (row.expanded) {
          open.delete(row.item.entry.key);
          focusKey = row.key;
          draw();
          focusRow(row.key);
        }
        return;
      }
      if (row.parent) choose(row.parent, { focus: true });
      return;
    }
    if (ev.key === 'Enter' && (row.kind === 'a' || row.kind === 'b')) {
      ev.preventDefault();
      if (!ev.repeat) detail.primary(row); // gehaltene Eingabe wirkt einmal (onPress-Regel)
      return;
    }
    if ((ev.key === 'Enter' || ev.key === ' ') && (row.kind === 'm' || row.kind === 'x')) {
      ev.preventDefault();
      if (!ev.repeat) more(row);
    }
  });

  // ---------- Detail und Kontextmenü (4.8–4.11; central-artifacts-detail.js) ----------

  // Getter statt Kopien: das Detail liest Wahl, Umfang, Anzeige und die Liste der Zentrale bei jedem Aufruf neu.
  const detail = createArtifactsDetail({
    detail: els.detail, split: els.split, tree: els.tree, doc, win, send, notice, log, onToSession,
    get: () => ({ shown, loaded: loaded(), inApp, band: rowsOfBand, sessions: state ? state.sessions : new Map(), names, now: now(), tz,
      countAll: ctx().countAll }), // countAll wie die Zeilen: dieselbe Bezugszahl in Zeile und Detail
    selectedItem: () => selectedItem(),
    selectedRefIndex,
    selectedRefSig: () => (selected && selected.ref ? selected.ref : null),
    itemOf: key => {
      const r = scoped();
      return r ? r.items.find(i => i.entry.key === key) ?? null : null;
    },
    rowOf: rowKey => (lastView ? lastView.byKey.get(rowKey) ?? null : null),
    choose: rowKey => choose(rowKey),
    focusRegion: name => focusRegion(name),
    onReleased: () => draw(),
  });

  // Fokus in der Liste: die Zeile mit dem Fokus nimmt den Tab-Halt (Maus, Tab).
  els.tree.addEventListener('focusin', ev => {
    const li = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('li[data-key]') : null;
    if (!li || li.dataset.key === focusKey) return;
    focusKey = li.dataset.key;
    for (const [key, entry] of entries) setAttr(entry.li, 'tabindex', key === focusKey ? '0' : '-1');
  });

  // ---------- Handlungen aus leeren Zuständen und der Ordner-Zeile ----------

  function act(id) {
    if (id === 'clear-search') {
      clearSearch(true);
    } else if (id === 'show-deleted') {
      if (!showDeleted) {
        showDeleted = true;
        ownerChange();
        draw();
      }
      if (els.deleted && !els.deleted.hidden) els.deleted.focus({ preventScroll: true });
    } else if (id === 'period-all') {
      onPrefs({ period: 'all' });
      if (!focusRegion('tree')) focusRegion('search');
    } else if (id === 'all-projects' || id === 'whole-project') {
      const key = id === 'whole-project' && scope.folders.length > 0 ? `p:${scope.folders[0]}` : 'all';
      try {
        chooseSelection(key);
      } catch (err) {
        log(`Artefakte: Umfang nicht gestellt: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
      }
      if (doc && (doc.activeElement === doc.body || (els.wide.contains(doc.activeElement) && els.wide.hidden))) {
        if (!focusRegion('tree')) focusRegion('search');
      }
    }
  }

  if (els.subAct) onPress(els.subAct, () => act(els.subAct.dataset.act));

  // ---------- Werkzeugleiste: Suche, Sortierung, „Gelöschte zeigen“ (4.6) ----------

  function clearSearch(focus) {
    els.search.value = '';
    if (query !== '') {
      query = '';
      ownerChange();
      draw();
    }
    setHidden(els.searchClear, true);
    if (focus) els.search.focus({ preventScroll: true });
  }

  els.search.addEventListener('input', () => {
    const value = typeof els.search.value === 'string' ? els.search.value : '';
    setHidden(els.searchClear, value === '');
    if (value === query) return;
    query = value;
    ownerChange();
    draw();
  });
  els.search.addEventListener('keydown', ev => {
    if (!plainKey(ev)) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      if (els.search.value !== '') clearSearch(false);
      else onEscape();
    } else if (ev.key === 'ArrowDown' && !ev.shiftKey) {
      ev.preventDefault();
      focusRegion('tree');
    }
  });
  if (els.searchClear) onPress(els.searchClear, () => clearSearch(true));

  const sortOptions = () => Array.from(els.sort.children ?? []).filter(n => n.dataset && PROJECT_SORTS.includes(n.dataset.sort));

  function setSort(value, focus) {
    if (!PROJECT_SORTS.includes(value)) return;
    if (value !== sort) {
      sort = value;
      ownerChange();
      draw();
      onPrefs({ artifactsSort: value });
    }
    drawArtSort(els.sort, sort);
    if (focus) {
      const node = sortOptions().find(n => n.dataset.sort === value);
      if (node) node.focus({ preventScroll: true });
    }
  }

  els.sort.addEventListener('click', ev => {
    const node = sortOptions().find(n => n === ev.target || (typeof n.contains === 'function' && n.contains(ev.target)));
    if (node) setSort(node.dataset.sort, false);
  });
  els.sort.addEventListener('keydown', ev => {
    if (!plainKey(ev) || ev.shiftKey) return;
    const list = sortOptions();
    const at = list.findIndex(n => n === ev.target);
    if (at < 0) return;
    let next = -1;
    if (ev.key === 'ArrowRight' || ev.key === 'ArrowDown') next = Math.min(list.length - 1, at + 1);
    else if (ev.key === 'ArrowLeft' || ev.key === 'ArrowUp') next = Math.max(0, at - 1);
    else if (ev.key === 'Home') next = 0;
    else if (ev.key === 'End') next = list.length - 1;
    else if (ev.key === ' ' || ev.key === 'Enter') {
      ev.preventDefault();
      if (!ev.repeat) setSort(list[at].dataset.sort, false);
      return;
    } else return;
    ev.preventDefault();
    setSort(list[next].dataset.sort, true);
  });

  if (els.deleted) {
    onPress(els.deleted, () => {
      showDeleted = !showDeleted;
      ownerChange();
      draw();
    });
  }

  // ---------- Halten unter der Maus, Anordnung untereinander ----------

  els.listScroll.addEventListener('pointerenter', () => { hovering = true; });
  els.listScroll.addEventListener('pointerleave', () => {
    hovering = false;
    draw(); // die Folge nach der Sortierung
  });
  // Untereinander rollt #central-artifacts-scroll: Fokus in Liste oder Detail rollt bis zur Teilung, in den Kopf an den Anfang.
  followFocus(els.scroll, { split: els.split, tops: [els.top], doc, defer: fn => setTimer(fn, 0) });

  // ---------- Bereich ----------

  function focusRegion(name) {
    if (name === 'search') {
      if (els.toolbar.hidden) return false;
      els.search.focus({ preventScroll: true });
      return true;
    }
    if (name === 'tree') {
      if (els.split.hidden) return false;
      const items = Array.from(els.tree.children ?? []);
      const stop = items.find(li => li.getAttribute('tabindex') === '0') ?? items[0] ?? null;
      if (!stop) return false;
      stop.focus({ preventScroll: true });
      return true;
    }
    if (name === 'detail') {
      if (els.split.hidden) {
        if (els.wide.hidden) return false;
        const button = els.wide.querySelector('button');
        (button ?? root).focus({ preventScroll: true });
        return true;
      }
      els.detail.focus({ preventScroll: true });
      return true;
    }
    return false;
  }

  return {
    start() {},
    /** Gezeigt, Fenster, Auswahl links, Zeitraum, Sortierung und Lesestand (central-page.js ruft es bei jedem Stand und jeder Wahl). */
    update({ shown: nextShown = false, active: nextActive = true, minimized: nextMinimized = false, selection = 'all', sessions = [],
      projects: nextProjects = [], frame: nextFrame = null, remembered: nextRemembered = null, period: nextPeriod = 'all', inApp: nextInApp = false,
      sort: nextSort = 'recent', reading: nextReading = null } = {}) {
      rowsOfBand = Array.isArray(sessions) ? sessions : [];
      projects = Array.isArray(nextProjects) ? nextProjects : [];
      frame = nextFrame;
      remembered = nextRemembered;
      const inAppChanged = (nextInApp === true) !== inApp; // Anzeige claude.ai an/aus: andere Handlungen und Satz im Detail (4.8)
      inApp = nextInApp === true;
      const nextNames = new Map();
      for (const p of projects) {
        if (p && typeof p.key === 'string' && p.key.startsWith('p:') && typeof p.name === 'string' && p.name !== '') nextNames.set(p.key.slice(2), p.name);
      }
      const namesChanged = JSON.stringify([...nextNames]) !== JSON.stringify([...names]);
      names = nextNames;
      const nextScope = artifactsScope(selection, { sessions: rowsOfBand, projects, frame, remembered });
      const nextSig = JSON.stringify(nextScope);
      const scopeChanged = nextSig !== scopeSig || selection !== selectionKey; // auch nur die Anzeige (neu zeichnen)
      const nextMember = memberOf(selection, nextScope);
      const memberChanged = nextMember !== memberSig;
      const nextResult = resultOf(nextScope);
      const resultChanged = nextResult !== resultSig;
      const periodChanged = nextPeriod !== period;
      const sortValue = PROJECT_SORTS.includes(nextSort) ? nextSort : 'recent';
      const sortChanged = sortValue !== sort;
      const readingKind = (reading === null) !== (nextReading === null);
      const readingChanged = JSON.stringify(reading) !== JSON.stringify(nextReading);
      const windowChanged = nextActive !== active;
      // Mitternacht (die Seite zeichnet dann neu, scheduleMidnight): „heute“ und die Zeiten der Zeilen gelten neu, ohne neue Daten.
      const nextDay = dayOf(now());
      const dayChanged = nextDay !== day;
      day = nextDay;
      selectionKey = selection;
      if (memberChanged || periodChanged || sortChanged) ownerChange();
      scope = nextScope;
      scopeSig = nextSig;
      memberSig = nextMember;
      resultSig = nextResult;
      period = nextPeriod;
      sort = sortValue;
      reading = nextReading && typeof nextReading === 'object' ? nextReading : null;
      active = nextActive !== false;
      minimized = nextMinimized === true;
      const becameShown = nextShown === true && !shown;
      shown = nextShown === true;
      if (memberChanged || resultChanged || periodChanged || dayChanged) keepSelectionInScope();
      if (resultChanged || periodChanged || dayChanged) drawBadge();
      if (!shown) {
        if (detail.isOpen()) detail.closeIfDetached(); // Bereich verlassen (Strg+Tab): kein Menü an einer verborgenen Zeile
        return;
      }
      if (becameShown || scopeChanged || periodChanged || sortChanged || namesChanged || readingKind || dayChanged || inAppChanged) draw();
      else {
        if (readingChanged || windowChanged) drawReading();
        detail.draw(); // die Liste der Zentrale kennt „Zur Sitzung“ und Titel; gebaut wird nur bei geändertem Inhalt
      }
    },
    /** central-artifacts und central-archive des Hosts (auch bei verstecktem Bereich). */
    receive(message) {
      if (!message || typeof message !== 'object') return;
      if (message.type === 'central-archive') {
        archive = { enabled: message.enabled === true, readable: Number.isFinite(message.readable) ? message.readable : 0,
          places: Number.isFinite(message.places) ? message.places : 0 };
        if (shown) drawArtSource(els.source, sourceLine(archive));
        return;
      }
      if (message.type !== 'central-artifacts') return;
      const next = normalizeArtifacts(message);
      if (next.failed) {
        failed = true; // der letzte Stand bleibt stehen (4.5)
        if (shown) draw();
        return;
      }
      failed = false;
      state = next;
      cache = null;
      followData();
      drawBadge();
      if (shown) draw();
    },
    focusSearch() {
      return focusRegion('search');
    },
    regionOf(node) {
      if (!node) return null;
      if (node === els.search || (els.top && els.top.contains(node))) return 'search'; // Kopf und Werkzeugleiste (wie „Aufgaben“)
      if (els.listScroll.contains(node)) return 'tree';
      if (node === els.detail || els.detail.contains(node) || els.wide.contains(node)) return 'detail';
      return null;
    },
    focusRegion,
    badge: () => badgeNow(),
    /** Letzte erfolgreiche Übersicht oder null. */
    state: () => state,
    /**
     * Wählt ein Artefakt über Schlüssel oder Alias; false, wenn die Übersicht es nicht kennt oder
     * es nicht im Umfang und Zeitraum liegt bzw. als gelöschtes ausgeblendet ist – dann bleibt die bisherige Wahl.
     */
    select(key, { focus = false, clearSearch: clear = false } = {}) {
      const entry = state && typeof key === 'string' ? state.byKey.get(key) ?? null : null;
      if (!entry) return false;
      const r = scoped();
      const item = r ? r.items.find(i => i.entry.key === entry.key) ?? null : null;
      if (!item || (item.entry.deleted && !showDeleted)) return false;
      // Stelle in der Folge, die nach dem Leeren der Suche gilt.
      const wanted = clear ? '' : query;
      const at = orderArtifacts(filterArtifacts(r.items, wanted, showDeleted), sort).findIndex(i => i.entry.key === entry.key);
      if (at < 0) return false;
      if (clear && els.search.value !== '') clearSearch(false);
      limit = Math.max(limit, Math.ceil((at + 1) / ARTIFACTS_PAGE) * ARTIFACTS_PAGE); // hinter der Seitengrenze: die Zeile gehört gezeichnet
      selected = { key: entry.key, ref: null };
      focusKey = `a:${entry.key}`;
      draw();
      if (!entries.has(focusKey)) return false;
      if (focus) focusRow(focusKey);
      return true;
    },
  };
}
