// message-list.js
// Zweck: zeichnet Abschnitte (Zeitleiste: „Frühere Sitzung“/„Diese Sitzung“; Detailansicht: Runden) mit je einer Zeile
//        je Eintrag (MessageItemDto): Zeit, Zeichen der Art, „Absender → Empfänger“ in ihren Farben, Zusammenfassung,
//        Zustellstand und Runde; ein Klick klappt die Zeile auf (Text, „Kopieren“, „Zum Agenten“ bzw.
//        „Im Agentenfenster zeigen“). Alle Texte und Regeln kommen aus message-format.js; hier wird nur gezeichnet.
//        Gestaltung in css/messages.css.
// Stand: 2026-12-06

import { el, onPress, placeInOrder, scrollWithin, setAttr, setClass, setData, setHidden, setText } from './dom.js';
import { MESSAGE_DELIVERY, OPEN_WORKFLOW_TEXT, PAGE_SIZE, agentOf, droppedText, messageRow, messageText, olderText } from './message-format.js';
import { icon, setIcon } from './icons.js';
import { briefingView } from './detail-format.js';
import { POINTER_FOCUS_TAKE } from './pointer-focus.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';


const SMALL = Object.freeze({ size: 'small' });
const COPIED_MS = 1500;
const COPY_TEXT = T.messages.copy;
const COPIED_TEXT = T.messages.copied;
const AGENT_TEXT = T.messages.toAgent;
const BRIEF_CLOSE_TEXT = T.messages.briefCollapse;
const briefOpenText = lines => T.messages.briefFull({ n: lines });
/** Art für Screenreader vor der Zusammenfassung. */
const KIND_LABELS = Object.freeze({ team: T.messages.kindTeam, control: T.messages.kindControl });

const isItem = item => !!item && typeof item === 'object' && typeof item.id === 'string' && item.id !== '';
const partyKey = party => (party && typeof party === 'object' && typeof party.key === 'string' ? party.key : '');

/**
 * @param {HTMLElement} root Behälter der Liste (Seitenleiste: .messages-body)
 * @param {{ send?: (type: string, fields: object) => void, scroller?: HTMLElement | null,
 *           onOpenAgent?: ((agentId: string, entryId: string, event: Event) => void) | null,
 *           onOpenRun?: ((runKey: string, event: Event) => void) | null, onFocusLost?: (() => void) | null }} options
 *        scroller: das rollende Element (Lesestelle bei „Ältere …“, Bildlaufleiste); onOpenAgent: „Zum Agenten“ und
 *        „Im Agentenfenster zeigen“ (Zeitleisten der Seitenleiste und des Agentenfensters); onOpenRun: Ziel von
 *        „Im Agentenfenster zeigen“ (ohne: agent-window-open an den Host); onFocusLost: die Zeile mit dem Fokus und
 *        alle übrigen sind weg
 * @returns {{ update(groups: { key: string, heading: string, items: object[], footer?: string }[], options?: object): void,
 *             reveal(entryId: string): boolean, reset(): void }}
 */
export function createMessageList(root, { send, scroller = null, onOpenAgent = null, onOpenRun = null, onFocusLost = null } = {}) {
  const dropped = el('p', { className: 'msg-dropped' });
  const older = el('button', { className: 'button msg-older', attrs: { type: 'button' } });
  const empty = el('p', { className: 'msg-empty' });
  setHidden(dropped, true);
  setHidden(older, true);
  setHidden(empty, true);
  root.append(dropped, older, empty);

  const rows = new Map(); // Kennung → Datensatz der Zeile
  const sections = new Map(); // Schlüssel des Abschnitts → { node, head, list, footer }
  const expanded = new Set();
  const seen = new Set();
  let last = null; // { groups, empty, dropped, emptySections } des letzten update
  let context = { runs: null, kinds: null, agentIds: null };
  let startId = null; // erster gezeigter Eintrag, wenn das Fenster nicht „die letzten 200“ ist
  let targetId = null;
  let allIds = []; // Kennungen aller Einträge der Abschnitte (Reihenfolge der Abschnitte)
  let shownIds = []; // gezeigte Kennungen
  let shownStart = 0; // Stelle der ersten gezeigten Kennung in allIds

  // ---------- Zeilen ----------

  function makeRow(id) {
    const time = el('span', { className: 'msg-row__time' });
    const icon = el('span', { className: 'msg-row__icon', attrs: { 'aria-hidden': 'true' } });
    const from = el('span', { className: 'msg-party' });
    const to = el('span', { className: 'msg-party' });
    const arrow = el('span', { className: 'msg-row__arrow', attrs: { 'aria-hidden': 'true' } });
    setIcon(arrow, 'chevronRight', SMALL);
    const head = el('span', { className: 'msg-row__head' },
      time, icon, el('span', { className: 'msg-row__parties' }, from, ' → ', to), arrow);
    const kindLabel = el('span', { className: 'msg-row__kind visually-hidden' });
    kindLabel.hidden = true;
    const summary = el('span', { className: 'msg-row__summary' });
    const status = el('span', { className: 'msg-row__status' });
    const main = el('button', { className: 'msg-row__main', attrs: { type: 'button', 'aria-expanded': 'false' } },
      head, kindLabel, summary, status);
    const node = el('div', { className: 'msg-row', attrs: { role: 'listitem' }, dataset: { id } }, main);
    const record = { id, node, main, time, icon, from, to, arrow, kindLabel, summary, status, colors: { from: null, to: null },
      sig: null, item: null, body: null, briefOpen: false };
    onPress(main, () => toggle(id));
    return record;
  }

  function paint(node, record, side, colorVar) {
    const value = colorVar ? `var(${colorVar})` : null;
    if (record.colors[side] === value) return;
    record.colors[side] = value;
    if (value === null) node.style.removeProperty('--party-color');
    else node.style.setProperty('--party-color', value);
  }

  function runOf(item) {
    const runs = context.runs;
    return runs && typeof item.runKey === 'string' ? runs.get(item.runKey) ?? null : null;
  }

  function recipientKind(item) {
    const kinds = context.kinds;
    return kinds ? kinds.get(partyKey(item.to)) ?? null : null;
  }

  function fill(record, item, nowMs) {
    record.item = item;
    const open = expanded.has(record.id);
    const row = messageRow(item, nowMs, runOf(item), recipientKind(item));
    const sig = JSON.stringify([row, String(item.kind ?? ''), open]);
    if (sig !== record.sig) {
      record.sig = sig;
      setData(record.node, 'kind', String(item.kind ?? ''));
      setClass(record.node, open ? 'msg-row msg-row--open' : 'msg-row');
      setAttr(record.main, 'aria-expanded', open ? 'true' : 'false');
      setIcon(record.arrow, open ? 'chevronDown' : 'chevronRight', SMALL);
      setText(record.time, row.time);
      setIcon(record.icon, row.icon, SMALL);
      setText(record.from, row.from);
      setText(record.to, row.to);
      paint(record.from, record, 'from', row.fromColor);
      paint(record.to, record, 'to', row.toColor);
      const kindText = row.summary !== '' && Object.hasOwn(KIND_LABELS, item.kind) ? KIND_LABELS[item.kind] : '';
      setText(record.kindLabel, kindText);
      setHidden(record.kindLabel, kindText === '');
      setText(record.summary, row.summary);
      setHidden(record.summary, row.summary === '');
      const state = [row.deliveryText, row.roundText].filter(part => part !== '').join(' · ');
      // Zustellung: Symbol im eigenen Element vor den Wörtern, die Runde folgt in Wörtern; nur bei geänderter Zeile neu gebaut.
      const mark = row.deliveryState !== '' && Object.hasOwn(MESSAGE_DELIVERY, row.deliveryState) ? icon(MESSAGE_DELIVERY[row.deliveryState].icon, SMALL) : null;
      record.status.replaceChildren(...(mark !== null ? [mark] : []), state);
      setData(record.status, 'delivery', row.deliveryState);
      setHidden(record.status, state === '');
    }
    if (record.id === targetId) setData(record.node, 'target', 'true');
    else if (record.node.dataset.target !== undefined) delete record.node.dataset.target;
    if (open) fillBody(record, item);
    else if (record.body) setHidden(record.body.root, true);
  }

  // ---------- Körper (erst beim ersten Aufklappen) ----------

  function makeBody(record) {
    const text = el('div', { className: 'msg-row__text' });
    const more = el('button', { className: 'detail-link msg-row__more', attrs: { type: 'button', 'aria-expanded': 'false' } });
    const note = el('p', { className: 'msg-row__note' });
    const copyLabel = el('span', { text: COPY_TEXT, attrs: { 'aria-live': 'polite' } });
    const copy = el('button', { className: 'button msg-copy', attrs: { type: 'button' } }, copyLabel);
    const body = { root: null, text, more, note, copy, copyLabel, agent: null, workflow: null, actions: null, timer: null,
      source: null, message: { text: '', note: '' }, brief: null, agentId: null, runKey: null };
    copy.addEventListener('click', () => {
      const value = body.message.text;
      if (value === '' || !send) return;
      send('clipboard-write', { text: value });
      setText(copyLabel, COPIED_TEXT);
      if (body.timer !== null) clearTimeout(body.timer);
      body.timer = setTimeout(() => {
        body.timer = null;
        setText(copyLabel, COPY_TEXT);
      }, COPIED_MS);
    });
    onPress(more, () => {
      record.briefOpen = !record.briefOpen;
      drawText(record);
    });
    const buttons = [copy];
    if (onOpenAgent) {
      body.agent = el('button', { className: 'button msg-agent', attrs: { type: 'button' },
        dataset: { pointerFocus: POINTER_FOCUS_TAKE } }, AGENT_TEXT);
      onPress(body.agent, ev => {
        if (body.agentId !== null) onOpenAgent(body.agentId, record.id, ev);
      });
      body.workflow = el('button', { className: 'button msg-workflow', attrs: { type: 'button' } },
        icon('agentWindow', SMALL), OPEN_WORKFLOW_TEXT);
      onPress(body.workflow, ev => {
        if (body.runKey === null) return;
        if (onOpenRun) onOpenRun(body.runKey, ev);
        else if (send) send('agent-window-open', { runKey: body.runKey });
      });
      buttons.push(body.agent, body.workflow);
    }
    body.actions = el('div', { className: 'msg-row__actions', attrs: { role: 'group', 'aria-label': T.messages.actions } }, ...buttons);
    body.root = el('div', { className: 'msg-row__body' }, text, more, note, body.actions);
    record.node.append(body.root);
    return body;
  }

  /** Text des Körpers; ein langer Auftrag erst mit acht Zeilen. */
  function drawText(record) {
    const body = record.body;
    const { text } = body.message;
    const brief = body.brief;
    const folded = brief !== null && brief.collapsible && !record.briefOpen;
    setText(body.text, folded ? brief.preview.join('\n') : text);
    setHidden(body.text, text === '');
    const collapsible = brief !== null && brief.collapsible;
    setHidden(body.more, !collapsible);
    if (collapsible) {
      setText(body.more, record.briefOpen ? BRIEF_CLOSE_TEXT : briefOpenText(brief.lines.length));
      setAttr(body.more, 'aria-expanded', record.briefOpen ? 'true' : 'false');
    }
  }

  function sameSource(source, item) {
    return source !== null && source.kind === item.kind && source.control === item.control
      && source.truncated === item.truncated && source.text === item.text;
  }

  function fillBody(record, item) {
    if (!record.body) record.body = makeBody(record);
    const body = record.body;
    setHidden(body.root, false);
    if (!sameSource(body.source, item)) {
      body.source = { kind: item.kind, control: item.control, truncated: item.truncated, text: item.text };
      body.message = messageText(item);
      body.brief = item.kind === 'briefing' && body.message.text !== '' ? briefingView(body.message.text) : null;
      drawText(record);
      setText(body.note, body.message.note);
      setHidden(body.note, body.message.note === '');
    }
    const hasText = body.message.text !== '';
    setHidden(body.copy, !hasText);
    let showAgent = false;
    let showWorkflow = false;
    if (onOpenAgent) {
      const agentId = item.kind === 'workflow' ? null : agentOf(item);
      body.agentId = agentId !== null && context.agentIds && context.agentIds.has(agentId) ? agentId : null;
      body.runKey = item.kind === 'workflow' && typeof item.runKey === 'string' && item.runKey !== '' ? item.runKey : null;
      showAgent = body.agentId !== null;
      showWorkflow = body.runKey !== null;
      setHidden(body.agent, !showAgent);
      setHidden(body.workflow, !showWorkflow);
    }
    setHidden(body.actions, !hasText && !showAgent && !showWorkflow);
  }

  function dropRecord(id, record) {
    if (record.body && record.body.timer !== null) clearTimeout(record.body.timer);
    record.node.remove();
    rows.delete(id);
  }

  /** Auf- oder Zuklappen (Klick, Leertaste, Eingabetaste). Zuklappen: lag der Fokus im Körper, geht er auf die Zeile. */
  function toggle(id) {
    const record = rows.get(id);
    if (!record || !record.item) return;
    const closing = expanded.has(id);
    const focusInBody = closing && record.body !== null && record.body.root.contains(document.activeElement);
    if (closing) expanded.delete(id);
    else expanded.add(id);
    fill(record, record.item, Date.now());
    if (focusInBody) record.main.focus({ preventScroll: true });
  }

  // ---------- Abschnitte ----------

  function sectionFor(key) {
    let section = sections.get(key);
    if (!section) {
      const head = el('h3', { className: 'msg-group__head' });
      const list = el('div', { className: 'msg-group__list', attrs: { role: 'list' } });
      const footer = el('p', { className: 'msg-group__footer' });
      const node = el('div', { className: 'msg-group', dataset: { section: key } }, head, list, footer);
      section = { node, head, list, footer };
      sections.set(key, section);
    }
    return section;
  }

  // ---------- Fokus ----------

  /** Liegt `node` sichtbar in der Liste (kein verborgener Vorfahre bis root)? */
  function shownInList(node) {
    for (let n = node; n; n = n.parentNode) {
      if (n === root) return true;
      if (n.hidden) return false;
    }
    return false;
  }

  function rowIdOf(node) {
    for (const [id, record] of rows) if (record.node.contains(node)) return id;
    return null;
  }

  /** Die Zeile mit dem Fokus ist weg: nächste gezeigte, sonst vorige, sonst onFocusLost (Muster workfile-list.js). */
  function refocusAfterLoss(order, lostId) {
    const at = order.indexOf(lostId);
    let next = null;
    // Einfache Schleifen statt flatMap/Spread: Jint (JsTests) lieferte dabei Löcher im Feld.
    for (let i = at + 1; at >= 0 && next === null && i < order.length; i++) next = rows.get(order[i]) ?? null;
    for (let i = at - 1; at >= 0 && next === null && i >= 0; i--) next = rows.get(order[i]) ?? null;
    if (next !== null) next.main.focus({ preventScroll: true });
    if ((next === null || document.activeElement !== next.main) && onFocusLost) onFocusLost();
  }

  function focusTop() {
    const first = shownIds.length > 0 ? rows.get(shownIds[0]) ?? null : null;
    if (first !== null) first.main.focus({ preventScroll: true });
    if ((first === null || document.activeElement !== first.main) && onFocusLost) onFocusLost();
  }

  function restoreFocus(keep, keepId, before) {
    if (keep === null) return;
    if (shownInList(keep)) {
      // Verschobener Knoten: im Browser verliert er beim Verschieben den Fokus.
      if (document.activeElement !== keep) keep.focus({ preventScroll: true });
      return;
    }
    if (keep === older) {
      focusTop();
      return;
    }
    if (keepId === null) return;
    const record = rows.get(keepId);
    if (record && shownInList(record.main)) record.main.focus({ preventScroll: true });
    else refocusAfterLoss(before, keepId);
  }

  // ---------- Zeichnen ----------

  function render({ follow = false, latest = false } = {}) {
    if (last === null) return;
    const entries = []; // { item, key } in Reihenfolge der Abschnitte, ohne doppelte Kennungen
    const ids = new Set();
    const emptyAt = new Map(); // Abschnitt ohne Einträge → Zahl der Einträge davor (Option emptySections)
    for (const group of last.groups) {
      const before = entries.length;
      for (const item of group.items) {
        if (!isItem(item) || ids.has(item.id)) continue;
        ids.add(item.id);
        entries.push({ item, key: group.key });
      }
      if (entries.length === before && !emptyAt.has(group.key)) emptyAt.set(group.key, before);
    }
    for (const entry of entries) emptyAt.delete(entry.key); // derselbe Schlüssel mit Einträgen ist nicht leer
    const order = entries.map(entry => entry.item.id);
    const fallback = Math.max(0, order.length - PAGE_SIZE);
    let start = startId !== null ? order.indexOf(startId) : -1;
    if (start < 0) {
      startId = null;
      start = fallback;
    }
    if (latest) {
      startId = null;
      start = fallback;
    } else if (follow && order.length - start > 2 * PAGE_SIZE) {
      startId = null;
      start = fallback;
    } else if (!follow && startId === null && shownIds.length > 0) {
      // Nicht unten: der Anfang des Fensters bleibt, statt oben herauszurücken.
      const pinned = order.indexOf(shownIds[0]);
      if (pinned >= 0 && pinned < start) {
        start = pinned;
        startId = shownIds[0];
      }
    }

    const focused = document.activeElement;
    const keep = focused && focused !== root && root.contains(focused) ? focused : null;
    const keepId = keep !== null ? rowIdOf(keep) : null;
    const before = shownIds;

    const nowMs = Date.now();
    const nodesBySection = new Map();
    const shown = [];
    for (let i = start; i < entries.length; i++) {
      const { item, key } = entries[i];
      let record = rows.get(item.id);
      if (!record) {
        record = makeRow(item.id);
        rows.set(item.id, record);
      }
      fill(record, item, nowMs);
      if (!nodesBySection.has(key)) nodesBySection.set(key, []);
      nodesBySection.get(key).push(record.node);
      shown.push(item.id);
    }
    const shownSet = new Set(shown);
    for (const [id, record] of rows) if (!shownSet.has(id)) dropRecord(id, record);

    const sectionNodes = [];
    const used = new Set();
    for (const group of last.groups) {
      if (used.has(group.key)) continue;
      let nodes = nodesBySection.get(group.key);
      if (!nodes) {
        // Abschnitt ohne Einträge (emptySections, 8-1): nicht vor dem Anfang des Fensters (wie seine Nachbarn dort).
        const at = emptyAt.get(group.key);
        if (!last.emptySections || at === undefined || (start > 0 && at <= start)) continue;
        nodes = [];
      }
      used.add(group.key);
      const section = sectionFor(group.key);
      placeInOrder(section.list, nodes);
      setHidden(section.list, nodes.length === 0);
      const heading = typeof group.heading === 'string' ? group.heading : '';
      const footer = typeof group.footer === 'string' ? group.footer : '';
      setText(section.head, heading);
      setHidden(section.head, heading === '');
      setAttr(section.list, 'aria-label', heading !== '' ? heading : T.messages.listFallback);
      setText(section.footer, footer);
      setHidden(section.footer, footer === '');
      sectionNodes.push(section.node);
    }
    for (const [key, section] of sections) {
      if (used.has(key)) continue;
      section.node.remove();
      sections.delete(key);
    }
    placeInOrder(root, [dropped, older, ...sectionNodes, empty]);

    const droppedLine = droppedText(last.dropped);
    setText(dropped, droppedLine);
    setHidden(dropped, droppedLine === '');
    setText(older, olderText(start));
    setHidden(older, start === 0);
    setText(empty, last.empty);
    setHidden(empty, shown.length > 0 || sectionNodes.length > 0 || last.empty === '');

    allIds = order;
    shownIds = shown;
    shownStart = start;
    restoreFocus(keep, keepId, before);
  }

  // ---------- Ältere Einträge ----------

  onPress(older, () => {
    if (last === null || shownStart === 0) return;
    startId = allIds[Math.max(0, shownStart - PAGE_SIZE)];
    const top = scroller ? scroller.scrollTop : 0;
    const height = scroller ? scroller.scrollHeight : 0;
    render({ follow: false });
    // Lesestelle: feste Zuweisung (die Scroll-Verankerung des Browsers hat vielleicht schon verschoben).
    if (scroller) scroller.scrollTop = top + (scroller.scrollHeight - height);
  });

  // ---------- Maus ----------

  root.addEventListener('mousedown', ev => {
    // Bildlaufleiste des rollenden Elements (Druck rechts bzw. unten außerhalb der Innenfläche): nicht anfassen.
    if (scroller && ev.target === scroller && (ev.offsetX >= scroller.clientWidth || ev.offsetY >= scroller.clientHeight)) return;
    for (let node = ev.target; node && node !== root; node = node.parentNode) {
      if (node.tagName === 'BUTTON' || node.tagName === 'INPUT') return; // pointer-focus.js
      if (node.className === 'msg-row__text') return; // aufgeklappter Text bleibt markierbar
    }
    ev.preventDefault();
  });

  return {
    /**
     * Neue Einträge, ein neuer Filter oder ein neuer Schnappschuss.
     * @param {{ key: string, heading: string, items: object[], footer?: string }[]} groups Abschnitte in Reihenfolge
     * @param {{ empty?: string, dropped?: number, runs?: Map<string, object> | null, follow?: boolean, open?: string[],
     *           kinds?: Map<string, string> | null, agentIds?: Set<string> | null, present?: Iterable<string> | null,
     *           latest?: boolean, emptySections?: boolean }} [options] empty: Leersatz ohne Abschnitte; dropped:
     *        weggefallene Einträge; runs: Läufe nach Schlüssel (Workflow-Zeilen); follow: die Liste steht unten; open:
     *        beim ersten Sehen aufgeklappt; kinds: Art je Agent; agentIds: bekannte Agenten für „Zum Agenten“; present: alle Kennungen ohne Filter (Aufklappzustand bleibt über den Filter); latest: Fenster zurück
     *        auf die letzten 200; emptySections: Abschnitte ohne Einträge mit Kopf und Fuß zeigen (Detailansicht, 8-1)
     */
    update(groups, { empty: emptyText = '', dropped: droppedCount = 0, runs = null, follow = false, open = [], kinds = null,
      agentIds = null, present = null, latest = false, emptySections = false } = {}) {
      const list = Array.isArray(groups)
        ? groups.filter(group => group && typeof group === 'object' && Array.isArray(group.items)).map(group => ({
          key: String(group.key ?? ''), heading: group.heading, items: group.items, footer: group.footer ?? '',
        }))
        : [];
      last = { groups: list, empty: typeof emptyText === 'string' ? emptyText : '', dropped: droppedCount,
        emptySections: emptySections === true };
      context = { runs: runs instanceof Map ? runs : null, kinds: kinds instanceof Map ? kinds : null,
        agentIds: agentIds instanceof Set ? agentIds : null };

      const listed = new Set();
      for (const group of list) for (const item of group.items) if (isItem(item)) listed.add(item.id);
      const keepIds = present ? new Set(present) : listed;
      for (const id of expanded) if (!keepIds.has(id)) expanded.delete(id);
      for (const id of seen) if (!keepIds.has(id)) seen.delete(id);
      const opening = new Set(Array.isArray(open) ? open : []);
      for (const id of listed) {
        if (seen.has(id)) continue;
        seen.add(id);
        if (opening.has(id)) expanded.add(id);
      }
      render({ follow: follow === true, latest: latest === true });
    },

    /** Zeigt den Eintrag (Fenster, aufgeklappt, markiert, in die Mitte gerollt) ohne Fokuswechsel; unbekannt → false. */
    reveal(entryId) {
      if (last === null) return false;
      const at = allIds.indexOf(entryId);
      if (at < 0) return false;
      if (at < shownStart) startId = entryId;
      expanded.add(entryId);
      seen.add(entryId);
      targetId = entryId;
      render({ follow: false });
      const record = rows.get(entryId);
      if (!record) return false;
      scrollWithin(scroller, record.node, { block: 'center' }); // nur der scroller, nie das Dokument
      return true;
    },

    /** Leert Aufklappzustand, gesehene Kennungen, Fenster, Markierung und Zeilen. */
    reset() {
      expanded.clear();
      seen.clear();
      startId = null;
      targetId = null;
      last = null;
      allIds = [];
      shownIds = [];
      shownStart = 0;
      for (const [id, record] of rows) dropRecord(id, record);
      for (const section of sections.values()) section.node.remove();
      sections.clear();
      setHidden(dropped, true);
      setHidden(older, true);
      setHidden(empty, true);
    },
  };
}
