// history-tab.js – Ansicht „Verlauf“ des Agentenfensters
// Zweck: zeigt die Ereignisse der Sitzung aus der Nachricht history (neueste oben) in #aw-history: „‹HH:MM› ‹Symbol›
//        ‹Text› · ‹Zusatz›“ je Zeile (history-format.js). Enter oder Klick führen zum Agenten bzw. Lauf. Muster:
//        createMessagesTab (messages-tab.js) für Anfrage, Versionen und „verborgen nur merken“; die Verdrahtung
//        (Empfänger, Reiter, Ziele) macht agents-page.js.
// Stand: 2026-12-06

import { el, moveFocus, onPress, placeInOrder, scrollWithin, setAttr, dropAttr, setClass, setData, setHidden, setText } from './dom.js';
import { EMPTY_HISTORY, historyDroppedText, historyItemsNewestFirst, historyRow } from './history-format.js';
import { PAGE_SIZE, olderText } from './message-format.js';
import { setIcon } from './icons.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

const LIST_LABEL = T.history.listLabel;
const MOVE_KEYS = new Set(['ArrowDown', 'ArrowUp', 'Home', 'End']);

const plainKey = ev => !ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey && !ev.isComposing;

/** Lokaler Kalendertag von `ms` als Text. */
function dayKey(ms) {
  const d = new Date(ms);
  return `${d.getFullYear()}-${d.getMonth()}-${d.getDate()}`; // format-ok: Rechnung (Schlüssel, nie angezeigt)
}

/** Zwei Mengen mit gleichen Einträgen? */
function sameSet(a, b) {
  if (a.size !== b.size) return false;
  for (const value of a) if (!b.has(value)) return false;
  return true;
}

/**
 * @param {HTMLElement} panel #aw-history
 * @param {{ send: (type: string, fields: object) => void,
 *           onOpenAgent?: (agentId: string, event: Event) => void, onOpenRun?: (runKey: string, event: Event) => void,
 *           onFocusLost?: () => void }} handlers onOpenAgent/onOpenRun: Enter oder Klick auf eine Zeile mit bekanntem Ziel;
 *        onFocusLost: die Zeile mit dem Fokus ist weg (Seite: Reiter „Verlauf“)
 * @returns {{ shown(): void, hidden(): void, update(message: object): void, agents(snapshot: object): void }}
 */
export function createHistoryTab(panel, { send, onOpenAgent = null, onOpenRun = null, onFocusLost = null } = {}) {
  // ---------- Gerüst (feste Vorlage) ----------
  const dropped = el('p', { className: 'history-dropped' });
  const list = el('ol', { className: 'history-list', attrs: { 'aria-label': LIST_LABEL } });
  const older = el('button', { className: 'button history-older', attrs: { type: 'button' } });
  const empty = el('p', { className: 'history-empty' });
  setHidden(dropped, true);
  setHidden(older, true);
  panel.append(dropped, list, older, empty);

  const rows = new Map(); // Kennung (Text) → { id, item, li, button, time, symbol, label, text, detail, sig, target }
  let items = []; // neueste zuerst
  let droppedCount = 0;
  let version = -1;
  let agentIds = new Set();
  let runKeys = new Set();
  let limit = PAGE_SIZE;
  let shownIds = [];
  let activeId = null; // Haltestelle (tabindex 0)
  let activeByUser = false; // Haltestelle vom Nutzer gewählt (Fokus auf einer Zeile); sonst folgt sie der neuesten Zeile
  let visible = false;
  let stale = false;
  let drawnDay = ''; // lokaler Tag des letzten Zeichnens: ein neuer Tag ändert das Datum vor der Uhrzeit
  let wanted = false;
  let handshake = false;
  let requested = false;

  // ---------- Zeilen ----------

  function makeRow(id) {
    const time = el('span', { className: 'history-row__time' });
    const symbol = el('span', { className: 'history-row__symbol', attrs: { 'aria-hidden': 'true' } });
    const label = el('span', { className: 'history-row__label visually-hidden' });
    const text = el('span', { className: 'history-row__text' });
    const detail = el('span', { className: 'history-row__detail' });
    const body = el('span', { className: 'history-row__body' }, label, text, detail);
    const button = el('button', { className: 'history-row', attrs: { type: 'button', tabindex: '-1' }, dataset: { historyId: id } },
      time, symbol, body);
    const li = el('li', { className: 'history-item' }, button);
    const record = { id, item: null, li, button, time, symbol, label, text, detail, sig: null, target: null };
    onPress(button, ev => open(record, ev));
    return record;
  }

  /** Ziel der Zeile, wenn es im letzten agents steht; sonst null. */
  function reachable(target) {
    if (!target) return null;
    if (typeof target.agentId === 'string') return agentIds.has(target.agentId) ? target : null;
    if (typeof target.runKey === 'string') return runKeys.has(target.runKey) ? target : null;
    return null;
  }

  function fill(record, item, nowMs) {
    record.item = item;
    const row = historyRow(item, nowMs);
    const target = reachable(row.target);
    record.target = target;
    const sig = JSON.stringify([row, item.kind, target !== null]);
    if (sig === record.sig) return;
    record.sig = sig;
    setData(record.button, 'kind', String(item.kind));
    setText(record.time, row.time);
    setIcon(record.symbol, row.icon);
    setClass(record.symbol, `history-row__symbol ${row.className}`);
    const spoken = `${row.text} ${row.detail}`.includes(row.label) ? '' : `${row.label}: `;
    setText(record.label, spoken);
    setHidden(record.label, spoken === '');
    setText(record.text, row.text);
    setText(record.detail, row.detail === '' ? '' : `· ${row.detail}`);
    setHidden(record.detail, row.detail === '');
    if (target === null) setAttr(record.button, 'aria-disabled', 'true');
    else dropAttr(record.button, 'aria-disabled');
  }

  function open(record, ev) {
    const target = record.target;
    if (target === null) return;
    if (typeof target.agentId === 'string') {
      if (onOpenAgent) onOpenAgent(target.agentId, ev);
    } else if (onOpenRun) {
      onOpenRun(target.runKey, ev);
    }
  }

  function setActive(id) {
    if (id === activeId) return;
    const before = activeId !== null ? rows.get(activeId) : null;
    if (before) setAttr(before.button, 'tabindex', '-1');
    activeId = id;
    const now = id !== null ? rows.get(id) : null;
    if (now) setAttr(now.button, 'tabindex', '0');
  }

  function focusRow(id) {
    const record = rows.get(id);
    if (!record) return false;
    setActive(id);
    activeByUser = true;
    record.button.focus({ preventScroll: true });
    scrollWithin(panel, record.button, { block: 'nearest' }); // nur #aw-history, nie das Dokument
    return true;
  }

  /** Kennung der Zeile, in der `node` liegt (nur Zeilen der Liste), sonst null. */
  function rowIdOf(node) {
    for (let n = node; n && n !== list; n = n.parentNode) {
      if (n.dataset && typeof n.dataset.historyId === 'string' && rows.has(n.dataset.historyId)) return n.dataset.historyId;
    }
    return null;
  }

  // ---------- Zeichnen ----------

  function draw() {
    stale = false;
    const focused = document.activeElement;
    const keepId = focused && list.contains(focused) ? rowIdOf(focused) : null;
    const olderFocused = focused === older;
    const ids = items.map(item => String(item.id));
    // Die Zeile mit dem Fokus bleibt im Fenster, auch wenn neue Einträge sie nach unten schieben.
    const at = keepId !== null ? ids.indexOf(keepId) : -1;
    if (at >= limit) limit = at + 1;
    const end = Math.min(items.length, limit);
    const nowMs = Date.now();
    drawnDay = dayKey(nowMs);
    const nodes = [];
    const shown = [];
    for (let i = 0; i < end; i++) {
      const id = ids[i];
      let record = rows.get(id);
      if (!record) {
        record = makeRow(id);
        rows.set(id, record);
      }
      fill(record, items[i], nowMs);
      nodes.push(record.li);
      shown.push(id);
    }
    const keep = new Set(shown);
    for (const [id, record] of rows) {
      if (keep.has(id)) continue;
      record.li.remove();
      rows.delete(id);
    }
    placeInOrder(list, nodes);
    const before = shownIds.length;
    shownIds = shown;

    if (!activeByUser || activeId === null || !keep.has(activeId)) {
      // Ohne Wahl des Nutzers (oder seine Zeile ist weg) ist die neueste Zeile die Haltestelle.
      if (activeId !== null && !keep.has(activeId)) activeId = null;
      activeByUser = false;
      setActive(shown.length > 0 ? shown[0] : null);
    }
    for (const id of shown) setAttr(rows.get(id).button, 'tabindex', id === activeId ? '0' : '-1');

    const droppedLine = historyDroppedText(droppedCount);
    setText(dropped, droppedLine);
    setHidden(dropped, droppedLine === '');
    const rest = items.length - end;
    setText(older, olderText(rest));
    setHidden(older, rest === 0);
    setText(empty, EMPTY_HISTORY);
    setHidden(empty, items.length > 0);

    if (keepId !== null && !keep.has(keepId)) {
      // Die Zeile mit dem Fokus ist weggefallen (dropped): nie ins Nichts.
      if (onFocusLost) onFocusLost();
    } else if (olderFocused && rest === 0) {
      // „Ältere …“ ist mit dem Fokus verschwunden: die erste neu gezeigte Zeile, sonst die letzte.
      const next = shown[before] ?? shown[shown.length - 1] ?? null;
      if (next === null || !focusRow(next)) {
        if (onFocusLost) onFocusLost();
      }
    }
  }

  /** Ist seit dem letzten Zeichnen ein neuer lokaler Tag angebrochen? */
  const dayChanged = () => dayKey(Date.now()) !== drawnDay;

  function maybeRequest() {
    if (!wanted || !handshake || requested || !send) return;
    requested = true;
    send('history-request', {});
  }

  // ---------- Bedienung ----------

  list.addEventListener('keydown', ev => {
    if (!MOVE_KEYS.has(ev.key) || !plainKey(ev)) return;
    const from = rowIdOf(ev.target);
    if (from === null) return;
    ev.preventDefault();
    const next = moveFocus(shownIds, from, ev.key);
    if (next !== null && next !== from) focusRow(next);
  });

  // Fokus per Maus oder Tab: die Haltestelle wandert mit.
  list.addEventListener('focusin', ev => {
    const id = rowIdOf(ev.target);
    if (id === null) return;
    setActive(id);
    activeByUser = true;
  });

  onPress(older, () => {
    if (items.length <= limit) return;
    limit += PAGE_SIZE;
    draw();
  });

  // Ein Druck neben die Knöpfe nimmt niemandem den Fokus – außer auf die Bildlaufleiste des Bereichs (sonst rollte sie nicht).
  panel.addEventListener('mousedown', ev => {
    if (ev.target === panel && (ev.offsetX >= panel.clientWidth || ev.offsetY >= panel.clientHeight)) return;
    for (let node = ev.target; node && node !== panel; node = node.parentNode) if (node.tagName === 'BUTTON') return;
    ev.preventDefault();
  });

  draw();

  return {
    /** Die Ansicht ist sichtbar: Gemerktes zeichnen, einmal anfragen (nach dem ersten agents). */
    shown() {
      visible = true;
      wanted = true;
      maybeRequest();
      if (stale || dayChanged()) draw();
    },
    /** Die Ansicht ist verborgen: ab jetzt nur merken. */
    hidden() {
      visible = false;
    },
    /** Nachricht history: { items, dropped, version }; eine version ≤ der gemerkten wird verworfen. */
    update(message) {
      if (!message || typeof message !== 'object' || !Number.isFinite(message.version)) return;
      if (message.version <= version) return;
      version = message.version;
      items = historyItemsNewestFirst(message.items);
      droppedCount = Number.isInteger(message.dropped) && message.dropped > 0 ? message.dropped : 0;
      if (visible) draw();
      else stale = true;
    },
    /** Schnappschuss der Nachricht agents: bekannte Agenten und Läufe; das erste ist der Handschlag. */
    agents(snapshot) {
      handshake = true;
      let changed = false;
      if (snapshot && typeof snapshot === 'object') {
        const nextAgents = new Set();
        for (const agent of Array.isArray(snapshot.agents) ? snapshot.agents : []) {
          if (agent && typeof agent.id === 'string' && agent.id !== '') nextAgents.add(agent.id);
        }
        const nextRuns = new Set();
        for (const run of Array.isArray(snapshot.workflows) ? snapshot.workflows : []) {
          if (run && typeof run.key === 'string' && run.key !== '') nextRuns.add(run.key);
        }
        changed = !sameSet(agentIds, nextAgents) || !sameSet(runKeys, nextRuns);
        agentIds = nextAgents;
        runKeys = nextRuns;
      }
      maybeRequest();
      if (!changed && !(visible && dayChanged())) return;
      if (visible) draw();
      else stale = true;
    },
  };
}
