// archive-list.js – linke Spalte des Archivfensters: Treffer bzw. Sitzungen
// Zweck: zeichnet die Zeilen der Trefferliste (je Agent eine Zeile: Arten mit Symbol und Wort, Zahl „≥ n“ bzw. genau, Name,
//        Beschreibung, Datum, Projekt, „frühere Fassung“, Ausschnitt mit markiertem Begriff) bzw. der Sitzungsliste ohne
//        Suchbegriff (Titel, Datum, Projekt, Zahl der Agenten) und darunter die eigene Liste „Nur in Standard-Anhängen“.
//        Die Anfragen stellt archive-page.js; hier nur Zeichnen, Entdoppeln, Auswahl, Tastatur der Liste und welche
//        sichtbaren Zeilen noch eine Zahl brauchen.
// Stand: 2026-12-08

import { el, onPress, setText, setAttr, dropAttr, setHidden, moveFocus, placeInOrder, scrollWithin } from './dom.js';
import { hitRowView, sessionRowView, markSegments } from './archive-format.js';
import { setIcon } from './icons.js';
import { archiveTexts } from './texts/archive.js';

const FALLBACK_VISIBLE = 40;

export function createArchiveList({ listEl, standardListEl, standardHead, scrollEl, doc, onOpen }) {
  /** key → { li, button, count, snippet, data, exact } */
  const rows = new Map();
  let order = [];
  let standardOrder = [];
  let currentMode = null;
  const seenSessions = new Set();
  let selected = null;

  function snippetNodes(node, text, terms) {
    node.replaceChildren(...markSegments(text, terms).map(s => (s.mark ? el('mark', { className: 'ar-mark', text: s.text }) : doc.createTextNode(s.text))));
  }

  /** Art einer Fundstelle: Symbol (12 px) und sichtbares Wort. */
  function kindNode(kind) {
    const slot = el('span', { className: 'ar-kind__icon' });
    setIcon(slot, kind.icon, { size: 'small' });
    return el('span', { className: 'ar-kind' }, slot, el('span', { className: 'ar-kind__word', text: kind.label }));
  }

  function hitRow(hit, terms) {
    const v = hitRowView(hit);
    const count = el('span', { className: 'ar-row__count', text: v.count, attrs: { title: v.countTitle } });
    const snippet = el('span', { className: 'ar-row__snippet' });
    if (v.snippet) snippetNodes(snippet, v.snippet, terms); else snippet.hidden = true;
    const meta = [v.when, v.workflow, v.project, v.older ? archiveTexts.list.olderVersion : null].filter(Boolean).join(' · ');
    const button = el('button', { className: 'ar-row__button', attrs: { type: 'button', tabindex: '-1' } },
      el('span', { className: 'ar-row__line' },
        v.kinds.length > 0 ? el('span', { className: 'ar-row__kinds' }, ...v.kinds.map(kindNode)) : null,
        count,
        el('span', { className: 'ar-row__name', text: v.name }),
        v.description ? el('span', { className: 'ar-row__desc', text: v.description }) : null),
      el('span', { className: 'ar-row__meta', text: meta }),
      snippet);
    const li = el('li', { className: 'ar-row', dataset: { key: v.key } }, button);
    const key = v.key;
    onPress(button, () => onOpen(key));
    return { li, button, count, snippet, data: hit, exact: v.exact, fixed: false, counted: v.exact };
  }

  function sessionRow(row) {
    const v = sessionRowView(row);
    const meta = [v.when, v.project, v.agents].filter(Boolean).join(' · ');
    const button = el('button', { className: 'ar-row__button', attrs: { type: 'button', tabindex: '-1' } },
      el('span', { className: 'ar-row__line' }, el('span', { className: 'ar-row__name', text: v.title })),
      el('span', { className: 'ar-row__meta', text: meta }));
    const li = el('li', { className: 'ar-row ar-row--session', dataset: { key: v.key } }, button);
    const key = v.key;
    onPress(button, () => onOpen(key));
    return { li, button, count: null, snippet: null, data: row, exact: true, fixed: false, counted: true };
  }

  function reset(mode) {
    rows.clear();
    order = [];
    standardOrder = [];
    seenSessions.clear();
    selected = null;
    currentMode = mode;
    listEl.replaceChildren();
    standardListEl.replaceChildren();
    setHidden(standardListEl, true);
    setHidden(standardHead, true);
  }

  function roving() {
    const keys = [...order, ...standardOrder];
    const focusKey = selected !== null && rows.has(selected) ? selected : keys[0];
    for (const key of keys) setAttr(rows.get(key).button, 'tabindex', key === focusKey ? '0' : '-1');
  }

  function showSessions(list, append) {
    if (!append || currentMode !== 'sessions') reset('sessions');
    for (const row of Array.isArray(list) ? list : []) {
      if (!row || typeof row.key !== 'string' || typeof row.sessionId !== 'string') continue;
      if (seenSessions.has(row.sessionId) || rows.has(row.key)) continue;
      seenSessions.add(row.sessionId);
      rows.set(row.key, sessionRow(row));
      order.push(row.key);
    }
    placeInOrder(listEl, order.map(k => rows.get(k).li));
    roving();
  }

  function showHits(hits, { append = false, standard = false, terms = [] } = {}) {
    if (!append || currentMode !== 'hits') reset('hits');
    const target = standard ? standardOrder : order;
    for (const hit of Array.isArray(hits) ? hits : []) {
      if (!hit || typeof hit.key !== 'string' || rows.has(hit.key)) continue;
      rows.set(hit.key, hitRow(hit, terms));
      target.push(hit.key);
    }
    placeInOrder(listEl, order.map(k => rows.get(k).li));
    placeInOrder(standardListEl, standardOrder.map(k => rows.get(k).li));
    if (standard) {
      setHidden(standardHead, false);
      setHidden(standardListEl, false);
    }
    roving();
  }

  /** Die Zeile, die der Nutzer im Blick hat (Fokus, sonst Auswahl), wenn sie im Rollbereich ganz sichtbar ist. */
  function watchedRow() {
    const active = doc.activeElement && typeof doc.activeElement.closest === 'function' ? doc.activeElement.closest('.ar-row') : null;
    const key = active && active.dataset ? active.dataset.key : selected;
    const row = key !== null && key !== undefined ? rows.get(key) : null;
    if (!row || !scrollEl || typeof scrollEl.getBoundingClientRect !== 'function') return null;
    const box = scrollEl.getBoundingClientRect();
    const r = row.li.getBoundingClientRect();
    // 1 px Toleranz: Nach „Ende“ ragt die letzte Zeile im Fenster um Bruchteile eines Pixels über die Kante.
    return r.bottom - r.top > 0 && r.top >= box.top - 1 && r.bottom <= box.bottom + 1 ? row : null;
  }

  /** Zahlen und Ausschnitte aus archive-counts-result; die beobachtete Zeile bleibt sichtbar. */
  function setCounts(items, terms) {
    const watched = watchedRow();
    for (const item of Array.isArray(items) ? items : []) {
      const row = item && typeof item.key === 'string' ? rows.get(item.key) : null;
      if (!row || !row.count || !Number.isInteger(item.count)) continue;
      const v = hitRowView(Object.assign({}, row.data, { count: item.count, snippet: item.snippet }));
      row.counted = true;
      if (!row.fixed) setText(row.count, v.count);
      if (!row.fixed) setAttr(row.count, 'title', v.countTitle);
      if (!row.fixed) row.exact = true;
      if (v.snippet) {
        snippetNodes(row.snippet, v.snippet, terms);
        setHidden(row.snippet, false);
      }
    }
    // Die Zeilen wachsen um den Ausschnitt (mehrzeilig möglich, kein fester Platz): war die beobachtete Zeile sichtbar, bleibt sie es.
    if (watched) scrollWithin(scrollEl, watched.li, { block: 'nearest' });
  }

  /** Genaue Zahl beim Öffnen des Agenten. */
  function setExact(key, n) {
    const row = rows.get(key);
    if (!row || !row.count || !Number.isInteger(n)) return;
    const v = hitRowView(Object.assign({}, row.data, { count: n }));
    setText(row.count, v.count);
    setAttr(row.count, 'title', v.countTitle);
    row.exact = true;
    row.fixed = true;
  }

  function select(key) {
    if (selected !== null && rows.has(selected)) {
      const old = rows.get(selected);
      if (old.li.dataset.selected !== undefined) delete old.li.dataset.selected;
      dropAttr(old.button, 'aria-current');
    }
    selected = rows.has(key) ? key : null;
    if (selected !== null) {
      const row = rows.get(selected);
      row.li.dataset.selected = 'true';
      setAttr(row.button, 'aria-current', 'true');
    }
    roving();
  }

  function keysNeedingCounts(max = 200) {
    const keys = [...order, ...standardOrder].filter(k => !rows.get(k).counted && rows.get(k).count);
    const box = scrollEl && typeof scrollEl.getBoundingClientRect === 'function' ? scrollEl.getBoundingClientRect() : null;
    const height = box ? box.bottom - box.top : 0;
    if (!box || !(height > 0)) return keys.slice(0, Math.min(max, FALLBACK_VISIBLE));
    const top = box.top - height;
    const bottom = box.bottom + height;
    const out = [];
    for (const key of keys) {
      const r = rows.get(key).li.getBoundingClientRect();
      if (r.bottom > top && r.top < bottom && r.bottom - r.top > 0) out.push(key);
      if (out.length >= max) break;
    }
    return out;
  }

  // Tastatur der Liste: ↑/↓/Pos1/Ende über alle Zeilen (beide Listen), Fokus mit Bildlauf in der Spalte.
  scrollEl.addEventListener('keydown', ev => {
    if (ev.defaultPrevented || ev.altKey || ev.ctrlKey || ev.metaKey || ev.shiftKey) return;
    const keys = [...order, ...standardOrder];
    const current = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('.ar-row') : null;
    const next = moveFocus(keys, current ? current.dataset.key : null, ev.key);
    if (next === null) return;
    ev.preventDefault();
    for (const key of keys) setAttr(rows.get(key).button, 'tabindex', key === next ? '0' : '-1');
    const button = rows.get(next).button;
    button.focus({ preventScroll: true });
    scrollWithin(scrollEl, rows.get(next).li, { block: 'nearest' });
  });

  return {
    showSessions,
    showHits,
    setCounts,
    setExact,
    select,
    clear: () => reset(null),
    mode: () => currentMode,
    size: () => order.length + standardOrder.length,
    keysNeedingCounts,
    hasRow: key => rows.has(key),
    firstKey: () => order[0] ?? standardOrder[0] ?? null,
    focusSelected() {
      const key = selected ?? order[0] ?? null;
      if (key !== null && rows.has(key)) rows.get(key).button.focus({ preventScroll: true });
    },
  };
}
