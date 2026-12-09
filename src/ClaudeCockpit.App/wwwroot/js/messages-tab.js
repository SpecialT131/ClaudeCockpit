// messages-tab.js – Reiter „Nachrichten“ der Seitenleiste und Ansicht „Nachrichten“ des Agentenfensters
// Zweck: oben ein Filterfeld wie im Reiter „Dateien“, darunter die Zeitleiste aller Übergaben der Sitzung (neueste
//        unten, wie ein Chat) mit der gemeinsamen Liste aus message-list.js. Daten: Nachricht messages (items, dropped,
//        version; nie im Handschlag, erst nach messages-request) und der Schnappschuss der Nachricht agents (Arten der
//        Agenten, bekannte Kennungen, Läufe). Die Verdrahtung (Empfänger, Reiter, Detailansicht) macht main.js
//        bzw. im Agentenfenster agents-page.js.
// Stand: 2026-12-06

import { el } from './dom.js';
import { EMPTY_FILTER, EMPTY_TIMELINE, messageSearchText, timelineSections } from './message-format.js';
import { isAtBottom } from './detail-format.js';
import { createMessageList } from './message-list.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

const INPUT_ID = 'messages-filter-input';
const LABEL_TEXT = T.messages.filterLabel;
const PLACEHOLDER = T.messages.filterPlaceholder;

const plainKey = ev => !ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey && !ev.isComposing;
/** Was die Liste von einem Lauf liest: Name (Filter) sowie Zustand und Zähler der Workflow-Zeile. */
const runSignature = run => JSON.stringify([run.name ?? null, run.state ?? null, run.agentCount ?? null, run.doneCount ?? null,
  Array.isArray(run.gates) ? run.gates.map(gate => (gate && typeof gate === 'object' ? gate.index ?? null : null)) : null]);

/** Zwei Maps mit gleichen Schlüsseln und Werten (===)? */
function sameMap(a, b) {
  if (a.size !== b.size) return false;
  for (const [key, value] of a) if (!b.has(key) || b.get(key) !== value) return false;
  return true;
}
const isItem = item => !!item && typeof item === 'object' && typeof item.id === 'string' && item.id !== '';
const partyOf = party => (party && typeof party === 'object' ? [party.key, party.name] : [null, null]);

/**
 * @param {HTMLElement} panel #sidebar-panel-messages
 * @param {{ send: (type: string, fields: object) => void,
 *           onOpenAgent?: (agentId: string, entryId: string, event: Event) => void,
 *           onOpenRun?: (runKey: string, event: Event) => void,
 *           onEscape?: (ev: KeyboardEvent) => void, onFocusLost?: () => void }} handlers onOpenAgent: „Zum Agenten“
 *        (main.js öffnet die Detailansicht auf dem Reiter „Nachrichten“ an diesem Eintrag); onOpenRun: „Im
 *        Agentenfenster zeigen“ (ohne: agent-window-open an den Host); onEscape: Esc im leeren Feld; onFocusLost: die
 *        Zeile mit dem Fokus und alle übrigen sind weg (main.js: Reiter „Nachrichten“)
 * @returns {{ shown(): void, hidden(): void, update(message: object): void, agents(snapshot: object): void }}
 */
export function createMessagesTab(panel, { send, onOpenAgent = null, onOpenRun = null, onEscape = null, onFocusLost = null } = {}) {
  // ---------- Gerüst (feste Vorlage) ----------
  const label = el('label', { className: 'visually-hidden', attrs: { for: INPUT_ID }, text: LABEL_TEXT });
  const input = el('input', {
    className: 'messages-filter',
    attrs: { id: INPUT_ID, type: 'text', role: 'searchbox', placeholder: PLACEHOLDER, spellcheck: 'false', autocomplete: 'off' },
  });
  const head = el('div', { className: 'messages-head' }, label, input);
  const body = el('div', { className: 'messages-body' });
  panel.append(head, body);
  const list = createMessageList(body, { send, scroller: body, onOpenAgent, onOpenRun, onFocusLost });

  let items = [];
  let itemIds = [];
  let dropped = 0;
  let version = -1;
  let kinds = new Map();
  let agentIds = new Set();
  let runs = new Map();
  let runSigs = new Map(); // Schlüssel des Laufs → runSignature (Vergleich in agents())
  let visible = false;
  let stale = false; // verborgen etwas gemerkt, das noch nicht gezeichnet ist
  let atBottom = true;
  let wanted = false; // der Reiter wurde gezeigt
  let handshake = false; // erstes agents ist da
  let requested = false;
  const searchCache = new Map(); // Kennung → { item, runName, text }

  // ---------- Filter ----------

  function sameContent(a, b) {
    if (a.kind !== b.kind || a.text !== b.text || a.summary !== b.summary || a.control !== b.control) return false;
    const [fromKey, fromName] = partyOf(a.from);
    const [toKey, toName] = partyOf(a.to);
    const [otherFromKey, otherFromName] = partyOf(b.from);
    const [otherToKey, otherToName] = partyOf(b.to);
    return fromKey === otherFromKey && fromName === otherFromName && toKey === otherToKey && toName === otherToName;
  }

  /** Kleingeschriebener Suchtext eines Eintrags, zwischengespeichert. */
  function searchTextOf(item) {
    const run = item.kind === 'workflow' && typeof item.runKey === 'string' ? runs.get(item.runKey) ?? null : null;
    const runName = run ? run.name : null;
    const cached = searchCache.get(item.id);
    if (cached && cached.runName === runName && (cached.item === item || sameContent(cached.item, item))) {
      cached.item = item;
      return cached.text;
    }
    const text = messageSearchText(item, run);
    searchCache.set(item.id, { item, runName, text });
    return text;
  }

  function pruneCache() {
    if (searchCache.size === 0) return;
    const present = new Set(itemIds);
    for (const id of searchCache.keys()) if (!present.has(id)) searchCache.delete(id);
  }

  // ---------- Zeichnen ----------

  function draw({ latest = false } = {}) {
    stale = false;
    const needle = input.value.trim().toLowerCase();
    const filtered = needle === '' ? items : items.filter(item => searchTextOf(item).includes(needle));
    const groups = timelineSections(filtered).map(section => ({ key: section.key, heading: section.heading, items: section.items, footer: '' }));
    list.update(groups, {
      empty: items.length === 0 ? EMPTY_TIMELINE : EMPTY_FILTER,
      dropped,
      runs,
      follow: atBottom,
      kinds,
      agentIds,
      present: itemIds,
      latest,
    });
    if (atBottom) body.scrollTop = body.scrollHeight;
  }

  function maybeRequest() {
    if (!wanted || !handshake || requested || !send) return;
    requested = true;
    send('messages-request', {});
  }

  /** Lage neu lesen (nur sichtbar und mit Höhe; sonst gilt der Merker weiter). */
  function readPosition() {
    if (!visible || !(body.clientHeight > 0)) return;
    atBottom = isAtBottom(body.scrollTop, body.scrollHeight, body.clientHeight);
  }

  body.addEventListener('scroll', readPosition);
  // Aufklappen oder „Ältere …“ ändern die Höhe ohne scroll-Ereignis: danach die Lage neu lesen.
  body.addEventListener('click', readPosition);
  body.addEventListener('keydown', ev => {
    if (ev.key === 'Enter') readPosition();
  });

  // ---------- Feld ----------

  input.addEventListener('input', () => {
    atBottom = true;
    draw({ latest: true });
  });
  input.addEventListener('keydown', ev => {
    if (ev.key !== 'Escape' || !plainKey(ev)) return;
    ev.preventDefault();
    ev.stopPropagation();
    if (input.value !== '') {
      input.value = '';
      atBottom = true;
      draw({ latest: true });
    } else if (onEscape) {
      onEscape(ev);
    }
  });
  // Ein Druck neben das Feld nimmt dem Terminal den Fokus nicht.
  head.addEventListener('mousedown', ev => {
    if (ev.target !== input) ev.preventDefault();
  });

  draw();

  return {
    /** Der Reiter ist sichtbar (Wechsel auf „Nachrichten“ oder Leiste geöffnet): Gemerktes zeichnen, unten mitlaufen. */
    shown() {
      visible = true;
      wanted = true;
      maybeRequest();
      if (stale) draw();
      else if (atBottom) body.scrollTop = body.scrollHeight;
    },
    /** Der Reiter ist verborgen: ab jetzt nur merken. */
    hidden() {
      visible = false;
    },
    /** Nachricht messages: { items, dropped, version }; eine version ≤ der gemerkten wird verworfen. */
    update(message) {
      if (!message || typeof message !== 'object' || !Number.isFinite(message.version)) return;
      if (message.version <= version) return;
      version = message.version;
      items = Array.isArray(message.items) ? message.items.filter(isItem) : [];
      itemIds = items.map(item => item.id);
      dropped = Number.isInteger(message.dropped) && message.dropped > 0 ? message.dropped : 0;
      pruneCache();
      if (visible) draw();
      else stale = true;
    },
    /**
     * Schnappschuss der Nachricht agents: Arten, bekannte Agenten, Läufe; das erste ist der Handschlag.
     * Zeichnet bzw. merkt nur, wenn sich Arten, Kennungen oder Läufe (runSignature) geändert haben.
     */
    agents(snapshot) {
      handshake = true;
      let changed = false;
      if (snapshot && typeof snapshot === 'object') {
        const nextKinds = new Map();
        for (const agent of Array.isArray(snapshot.agents) ? snapshot.agents : []) {
          if (!agent || typeof agent.id !== 'string' || agent.id === '') continue;
          nextKinds.set(agent.id, typeof agent.kind === 'string' ? agent.kind : null);
        }
        const nextRuns = new Map();
        const nextSigs = new Map();
        for (const run of Array.isArray(snapshot.workflows) ? snapshot.workflows : []) {
          if (!run || typeof run.key !== 'string' || run.key === '') continue;
          nextRuns.set(run.key, run);
          nextSigs.set(run.key, runSignature(run));
        }
        // agentIds sind genau die Schlüssel von kinds: der Vergleich der Arten deckt die Kennungen mit ab.
        changed = !sameMap(kinds, nextKinds) || !sameMap(runSigs, nextSigs);
        kinds = nextKinds;
        agentIds = new Set(nextKinds.keys());
        runs = nextRuns;
        runSigs = nextSigs;
      }
      maybeRequest();
      if (!changed) return;
      if (visible) draw();
      else stale = true;
    },
  };
}
