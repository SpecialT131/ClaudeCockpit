// central-artifacts-detail.js – Detail und Kontextmenü des Bereichs „Artefakte“ der Zentrale: das Detail nach der Wahl, seine Knöpfe
//                              („Anzeigen“, „Im Browser öffnen“, „Link kopieren“, „Zur Sitzung“, Sitzung einer Tabellenzeile, „Alle ‹n› zeigen“),
//                              „Kopiert“, Eingabe und Doppelklick, Strg+C in der Liste, Esc im Detail und das Kontextmenü an den Zeilen
// Zweck: alles am Detail und am Menü mit eigenem Zustand („Alle ‹n› zeigen“ je Artefakt, „Kopiert“, zuletzt gerollte Wahl, das offene
//        Menü). central-artifacts.js behält Übersicht, Umfang, Zeitraum, Suche, Sortierung, Liste und ihre Tasten und ruft dieses
//        Modul für Zeichnen, Hauptaktion, Kopieren und das Halten der Folge.
// Stand: 2026-12-08

import { scrollWithin, setData } from './dom.js';
import { attachListMenu, createContextMenu, createMenuHold } from './context-menu.js';
import {
  ARTIFACT_DETAIL_TEXTS, ARTIFACTS_TEXTS, actionOf, artifactActions, artifactDetailView, artifactMenuItems, artifactTarget, bandRowOf, refMenuItems,
} from './central-artifacts-format.js';
import { drawArtCopied, drawArtDetail, focusArtVisible } from './central-artifacts-view.js';

/** So lange steht „Kopiert“ am Knopf „Link kopieren“ (C 6.6; wie COPIED_MS der Seite). */
const COPIED_FOR_MS = 2000;

const plainKey = ev => !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.isComposing;
const errName = err => (err && typeof err.name === 'string' ? err.name : 'Fehler'); // de: Protokoll

/**
 * Detail und Kontextmenü des Bereichs „Artefakte“ (Vertrag und Regeln im Kopf).
 */
export function createArtifactsDetail({
  detail, split, tree, doc = globalThis.document, win = null, send = () => {}, notice = () => {}, log = () => {}, onToSession = () => false,
  get, selectedItem, selectedRefIndex, selectedRefSig, itemOf, rowOf, choose, focusRegion, onReleased = () => {},
} = {}) {
  const setTimer = (fn, ms) => (win && typeof win.setTimeout === 'function' ? win.setTimeout(fn, ms) : setTimeout(fn, ms));
  const clearTimer = id => (win && typeof win.clearTimeout === 'function' ? win.clearTimeout(id) : clearTimeout(id));
  const toList = () => {
    if (!focusRegion('tree')) focusRegion('search');
  };

  const refsShownAll = new Map(); // Schlüssel → Set der Tabellen mit „Alle ‹n› zeigen“ (Speicher der Seite, 4.8)
  let copiedKey = null; // Artefakt, an dessen Knopf „Kopiert“ steht (2 s, C 6.6)
  let copiedTimer = null;
  let scrolledFor = null; // Wahl (Schlüssel|Bezug), deren markierte Zeile zuletzt ins Bild gerollt wurde (4.9)
  let detailKey = null; // Artefakt, dessen Detail zuletzt stand

  const menuHold = createMenuHold(() => onReleased()); // ein offenes Menü hält die Folge wie die Maus
  // Kontextmenü (4.11; Glas wie das Band, Haken aus der Symbolschrift); schließt es ohne Wahl, geht der Fokus in die Liste.
  const menu = createContextMenu({ id: 'central-artifacts-menu', label: ARTIFACTS_TEXTS.menuLabel, doc, win: win ?? globalThis, className: 'wb-glass wb-menu',
    checkMark: '\uE73E', symbolClass: 'wb-icon', onClosed: () => toList() });

  /** Handlungen eines Artefakts mit dem Ziel von „Zur Sitzung“ (Bezug ref = Stelle, sonst jüngster Bezug im Umfang). */
  function actionsOf(item, ref = null) {
    const { inApp, band } = get();
    const target = artifactTarget(item, ref, band);
    return { target, acts: artifactActions(item.entry, { inApp, sessionKnown: target.known, session: { id: target.id, title: target.title } }) };
  }

  /** Detail nach der Wahl; gebaut wird nur bei geändertem Inhalt (drawArtDetail vergleicht). */
  function draw() {
    const g = get();
    if (!g.shown) return;
    const item = g.loaded ? selectedItem() : null;
    setData(split, 'pick', item ? 'some' : 'none');
    const view = item ? artifactDetailView(item, { now: g.now, tz: g.tz, inApp: g.inApp, sessions: g.sessions, names: g.names, band: g.band,
      selectedRef: selectedRefIndex(item), showAll: refsShownAll.get(item.entry.key) ?? new Set(), countAll: g.countAll === true }) : null;
    drawArtDetail(detail, g.loaded ? { view } : null, { onAct: (act, data) => detailAct(act, data), copied: () => !!view && copiedKey === view.key });
    // ein anderes Artefakt beginnt mit seinem Kopf – Chromium behielte die Höhe des vorigen. Ein zusammengelegter Eintrag (der
    // alte Schlüssel als Alias) ist dasselbe Artefakt.
    const key = item ? item.entry.key : null;
    const same = key !== null && detailKey !== null && (key === detailKey || item.entry.aliases.includes(detailKey));
    if (!same && key !== detailKey && detail.scrollTop !== 0) detail.scrollTop = 0;
    detailKey = key;
    // 4.9: die markierte Zeile ins Bild rollen, wenn die Wahl wechselt – nicht bei jedem neuen Stand.
    const ref = selectedRefSig();
    const want = view && ref ? `${view.key}|${ref}` : null;
    if (want === scrolledFor) return;
    scrolledFor = want;
    const tr = want ? detail.querySelector('tr[aria-current="true"]') : null;
    if (tr) scrollWithin(detail, tr, { block: 'nearest', inline: null });
  }

  /** Schickt die Nachricht einer freien Handlung (gesperrte schicken nichts). */
  function sendAction(b) {
    if (!b || b.reason !== null || !b.message) return false;
    send(b.message.type, b.message.fields);
    return true;
  }

  function showCopied(key) {
    copiedKey = key;
    if (copiedTimer !== null) clearTimer(copiedTimer);
    drawArtCopied(detail, true);
    copiedTimer = setTimer(() => {
      copiedTimer = null;
      copiedKey = null;
      drawArtCopied(detail, false);
    }, COPIED_FOR_MS);
  }

  /** Knöpfe des Details: Anzeigen, Im Browser öffnen, Link kopieren, Zur Sitzung, Sitzung einer Tabellenzeile, „Alle ‹n› zeigen“. */
  function detailAct(act, data = {}) {
    const item = selectedItem();
    if (!item) return;
    const { target, acts } = actionsOf(item, selectedRefIndex(item));
    if (act === 'view' || act === 'browser') sendAction(actionOf(acts, act));
    else if (act === 'copy') {
      if (sendAction(actionOf(acts, 'copy'))) showCopied(item.entry.key);
    } else if (act === 'to-session') toSession(target.id);
    else if (act === 'ref-session') toSession(data.session);
    else if (act === 'all-refs' && typeof data.table === 'string') {
      const set = refsShownAll.get(item.entry.key) ?? new Set();
      if (set.has(data.table)) set.delete(data.table);
      else set.add(data.table);
      refsShownAll.set(item.entry.key, set);
      draw();
    }
  }

  /**
   * „Zur Sitzung“: wählt die Sitzung links und zeigt den Bereich „Sitzungen“ (central-page.js; nie central-front). Kennt
   * central-state sie nicht, sagt ein Hinweis warum (4.14).
   */
  function toSession(id) {
    const row = bandRowOf(get().band, id);
    if (!row) {
      notice(ARTIFACT_DETAIL_TEXTS.sessionUnknown);
      return;
    }
    try {
      onToSession(row.sessionId);
    } catch (err) {
      log(`Artefakte: Sitzung nicht gewählt: ${errName(err)}.`); // de: Protokoll
    }
  }

  /**
   * Eingabe und Doppelklick (4.10): wählt die Zeile; am Artefakt die Hauptaktion des Details – mit Anzeige „Anzeigen“, sonst „Im Browser
   * öffnen“; ist sie gesperrt (gelöscht, ohne Link), nur der Fokus auf den Hauptknopf mit Grund; am Bezug „Zur Sitzung“.
   */
  function primary(row) {
    if (!row || (row.kind !== 'a' && row.kind !== 'b')) return;
    choose(row.key);
    if (row.kind === 'b') {
      toSession(row.ref.session);
      return;
    }
    const item = selectedItem();
    if (!item) return;
    const { acts } = actionsOf(item);
    if (acts.main === 'open') {
      sendAction(actionOf(acts, acts.mainAct)); // „Anzeigen“ mit Anzeige, sonst „Im Browser öffnen“
      return;
    }
    // gesperrt mit Grund (gelöscht, ohne Link) – der Fokus auf den Hauptknopf, sichtbar und im Bild.
    const button = detail.querySelector(`button[data-act="${acts.mainAct}"]`);
    if (!focusArtVisible(button, detail)) detail.focus({ preventScroll: true });
  }

  /** Strg+C in der Liste (4.10): der Link des Artefakts der Zeile mit dem Hinweis „Link kopiert.“; gelöscht der Grund als Hinweis. */
  function copy(row) {
    const entry = row.kind === 'a' ? row.item.entry : row.entry;
    const b = actionOf(artifactActions(entry, { inApp: get().inApp }), 'copy');
    if (b.reason !== null) {
      notice(b.reason);
      return;
    }
    if (sendAction(b)) notice(ARTIFACT_DETAIL_TEXTS.linkCopied);
  }

  /** Markierter Text auf der Seite? Dann kopiert Strg+C ihn (der Browser), nicht den Link. */
  function textSelected() {
    const owner = doc && typeof doc.getSelection === 'function' ? doc : win && typeof win.getSelection === 'function' ? win : null;
    if (!owner) return false;
    try {
      const sel = owner.getSelection();
      return !!sel && sel.isCollapsed === false && String(sel).trim() !== '';
    } catch {
      return false;
    }
  }

  // Esc im Detail: Fokus zurück in die Liste; das Kontextmenü behandelt sein Esc selbst.
  detail.addEventListener('keydown', ev => {
    if (ev.key !== 'Escape' || !plainKey(ev) || ev.shiftKey) return;
    ev.preventDefault();
    toList();
  });

  // ---------- Kontextmenü (4.11) ----------

  /** Einträge des Menüs an einer Zeile (Artefakt bzw. Bezug), nach dem Stand beim Öffnen. */
  function menuItemsOf(row) {
    const item = itemOf(row.kind === 'a' ? row.item.entry.key : row.entry.key);
    if (!item) return [];
    const { inApp, band } = get();
    const target = artifactTarget(item, row.kind === 'b' ? row.ref.index : null, band);
    const ctx = { inApp, sessionKnown: target.known, session: { id: target.id, title: target.title } };
    return row.kind === 'a' ? artifactMenuItems(item.entry, ctx) : refMenuItems(item.entry, ctx);
  }

  /**
   * Eine Wahl im Menü wählt die Zeile und handelt dann; „Im Browser öffnen“ ist die ausdrückliche Wahl – mit
   * Anzeige artifact-open-browser { key }, sonst open-link; „Link kopieren“ mit dem Hinweis „Link kopiert.“.
   */
  function menuAct(rowKey, id) {
    const row = rowOf(rowKey);
    if (!row || (row.kind !== 'a' && row.kind !== 'b')) return;
    choose(row.key);
    const item = selectedItem();
    if (!item) return;
    const { target, acts } = actionsOf(item, row.kind === 'b' ? row.ref.index : null);
    if (id === 'view' || id === 'browser') sendAction(actionOf(acts, id));
    else if (id === 'copy') {
      if (sendAction(actionOf(acts, 'copy'))) notice(ARTIFACT_DETAIL_TEXTS.linkCopied);
    } else if (id === 'to-session') toSession(target.id);
  }

  attachListMenu(tree, {
    doc,
    find: node => {
      const li = node && typeof node.closest === 'function' ? node.closest('li[data-key]') : null;
      if (!li || !tree.contains(li)) return null;
      const row = rowOf(li.dataset.key);
      return row && (row.kind === 'a' || row.kind === 'b') ? { row, anchor: li } : null; // „‹n› weitere …“: kein Menü
    },
    show: (found, place) => {
      const items = menuItemsOf(found.row);
      menuHold.show({ ...place, anchor: found.anchor, items, fallback: () => toList(), onChoose: id => menuAct(found.row.key, id) },
        spec => menu.open(spec));
    },
  });

  return {
    draw,
    primary,
    copy,
    textSelected,
    held: () => menuHold.held(),
    closeIfDetached: () => menu.closeIfDetached(),
    isOpen: () => menu.isOpen(),
  };
}
