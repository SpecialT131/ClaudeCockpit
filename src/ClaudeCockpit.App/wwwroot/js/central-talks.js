// central-talks.js – Gruppe „In Gesprächen“ im Band der Zentrale und der Abschnitt „Fundstellen“ der Seite einer Sitzung
// Zweck: Das Suchfeld der Kopfzeile filtert weiter sofort Titel und Ordner; zusätzlich sucht die Zentrale mit lesbarem Agenten-Archiv im
//        Volltext der Gespräche. Dieses Modul hält dafür die Anfrage (archive-search nach 350 ms Ruhe), prüft die Antworten
//        (central-talks), zeichnet die Gruppe im festen Gerüst #central-talks (Kopf, listbox der Treffer, Sätze, Ansage) und meldet die Wahl
//        eines Treffers an die Seite. Die reinen Regeln stehen in central-talks-format.js.
// Stand: 2026-12-03

import { dropAttr, el, moveFocus, onPress, placeInOrder, scrollWithin, setAttr, setClass, setHidden, setText } from './dom.js';
import {
  TALKS_DELAY_MS, TALK_ICONS, TALKS_TEXTS, normalizeTalks, talkPeriod, talkQuery, talkRowView, talkTerms, talksAnnounce, talksHead, talksMore,
  talksNotes, talksState,
} from './central-talks-format.js';

/** Abstand zwischen Leeren und Schreiben der Ansage (wie central-side.js), damit derselbe Satz wieder angesagt wird. */
const ANNOUNCE_MS = 50;
const MORE_KEY = 'more';
/** Kennungen der Knöpfe in den Sätzen (talksNotes) für den Rauchtest. */
const NOTE_ACTS = Object.freeze({ retry: 'retry-talks', 'open-config': 'open-config', 'period-all': 'period-all' });

const plain = ev => !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.isComposing;
const icon = (code, cls = 'wb-icon') => el('span', { className: cls, attrs: { 'aria-hidden': 'true' }, text: code });

/** Segmente als Text-Knoten und <mark class="wb-match"> (kein HTML). */
function segmentNodes(segments) {
  return (Array.isArray(segments) ? segments : []).map(s => (s.mark ? el('mark', { className: 'wb-match', text: s.text }) : s.text));
}

/**
 * Gruppe „In Gesprächen“ (Vertrag und Regeln im Kopf).
 */
export function createCentralTalks(zone, {
  send = () => {}, doc = globalThis.document, win = null, now = () => Date.now(), tz = undefined, names = () => new Map(), onPick = () => {},
  onEscape = () => {}, onPeriodAll = () => {}, onHits = () => {},
} = {}) {
  const find = cls => (zone ? zone.querySelector(`.${cls}`) : null);
  const countEl = find('wb-hits__n');
  const listEl = find('wb-hits__list');
  const notesEl = find('wb-hits__notes');
  const liveEl = zone ? zone.querySelector('[role="status"]') : null;
  const setTimer = (fn, ms) => (win && typeof win.setTimeout === 'function' ? win.setTimeout(fn, ms) : setTimeout(fn, ms));
  const clearTimer = id => (win && typeof win.clearTimeout === 'function' ? win.clearTimeout(id) : clearTimeout(id));

  let query = '';
  let period = 'all';
  let archive = null;
  let active = true;
  let minimized = false;
  let timer = null;
  let owed = null; // { cursor } – Anfrage zum Suchtext, die noch zu schicken ist
  let sent = null; // { query, period, from, to, cursor, answered } – zuletzt geschickte Anfrage
  let view = null; // { query, period, total, next, error, partial, hits, pages, pageError } – letzte angenommene Antwort (mit Folgeseiten)
  let pickedId = null;
  let pickedQuery = null;
  let focusId = null;
  let moreFocused = false; // der Fokus lag auf „weitere zeigen“, als die Folgeseite angefordert wurde
  let notesSig = null;
  let announceTimer = null;
  const rows = new Map(); // sessionId → { li, title, time, meta, snip, sig }
  let moreRow = null; // { li, label }
  let hadHits = false; // zuletzt an onHits gemeldet

  const searchable = q => {
    const t = talkTerms(q);
    return t.terms.length > 0 && !t.short;
  };
  const canSend = () => active && !minimized && !!archive && archive.readable > 0;
  const currentAnswer = () => (view && view.query === query && view.period === period ? view : null);
  const pending = () => (owed ? { cursor: owed.cursor } : sent && !sent.answered && sent.query === query && sent.period === period ? sent : null);

  // ---------- Anfrage ----------

  function stopTimer() {
    if (timer === null) return;
    clearTimer(timer);
    timer = null;
  }

  /** Schickt die offene Anfrage, sobald es geht (aktiv, nicht minimiert, lesbarer Ort, nach der Ruhe). */
  function flush() {
    if (!owed || timer !== null || !canSend() || !searchable(query)) return;
    const { from, to } = talkPeriod(period, now(), tz);
    const request = { query, from, to, cursor: owed.cursor };
    owed = null;
    sent = { ...request, period, answered: false };
    send('archive-search', request);
  }

  function announce(text) {
    if (!liveEl || text === '') return;
    if (announceTimer !== null) clearTimer(announceTimer);
    setText(liveEl, '');
    announceTimer = setTimer(() => {
      announceTimer = null;
      setText(liveEl, text);
    }, ANNOUNCE_MS);
  }

  // ---------- Zeichnen ----------

  function rowFor(hit) {
    let rec = rows.get(hit.sessionId);
    if (rec) return rec;
    const title = el('span', { className: 'wb-hit__t' });
    const time = el('span', { className: 'wb-hit__time' });
    const meta = el('span', { className: 'wb-hit__m' });
    const snip = el('span', { className: 'wb-hit__s' });
    const li = el('li', { className: 'wb-hit', attrs: { role: 'option', 'aria-selected': 'false', tabindex: '-1' }, dataset: { session: hit.sessionId } },
      icon(TALK_ICONS.session), title, time, meta, snip);
    rec = { li, title, time, meta, snip, sig: null };
    rows.set(hit.sessionId, rec);
    return rec;
  }

  function drawRow(rec, row) {
    setText(rec.title, row.title);
    setText(rec.time, row.time);
    setText(rec.meta, row.meta);
    setAttr(rec.li, 'aria-label', row.label);
    setAttr(rec.li, 'title', row.title);
    const sig = JSON.stringify(row.segments);
    if (sig !== rec.sig) {
      rec.sig = sig;
      rec.snip.replaceChildren(...segmentNodes(row.segments));
    }
    setHidden(rec.snip, row.segments.length === 0);
  }

  /** Rollender tabindex: nur der Halt (focusId) trägt 0. */
  function setRoving() {
    for (const [id, rec] of rows) setAttr(rec.li, 'tabindex', id === focusId ? '0' : '-1');
    if (moreRow) setAttr(moreRow.li, 'tabindex', focusId === MORE_KEY ? '0' : '-1');
  }

  function drawList(state, answer, shown, dim, busy, paging) {
    const hits = shown;
    const wanted = new Set(hits.map(h => h.sessionId));
    for (const [id, rec] of [...rows]) {
      if (wanted.has(id)) continue;
      rec.li.remove();
      rows.delete(id);
    }
    const terms = view ? talkTerms(view.query).terms : [];
    const ctx = { now: now(), tz, names: names(), terms };
    const nodes = hits.map(hit => {
      const rec = rowFor(hit);
      drawRow(rec, talkRowView(hit, ctx));
      return rec.li;
    });
    const moreLabel = state === 'results' && answer ? talksMore({ total: answer.total, shown: answer.hits.length, next: answer.next, pages: answer.pages }) : null;
    if (moreLabel !== null) {
      if (!moreRow) {
        const label = el('span', { className: 'wb-hit__morel' });
        const li = el('li', { className: 'wb-hit wb-hit--more', attrs: { role: 'option', 'aria-selected': 'false', tabindex: '-1' }, dataset: { act: 'more-talks' } },
          icon(TALK_ICONS.more), label);
        moreRow = { li, label };
      }
      setText(moreRow.label, moreLabel);
      if (paging) setAttr(moreRow.li, 'aria-disabled', 'true');
      else dropAttr(moreRow.li, 'aria-disabled');
      nodes.push(moreRow.li);
    } else if (moreRow) {
      moreRow.li.remove();
      moreRow = null;
    }
    placeInOrder(listEl, nodes);
    // Rollender tabindex: der Fokus, sonst der gewählte Treffer, sonst der erste.
    const keys = [...hits.map(h => h.sessionId), ...(moreRow ? [MORE_KEY] : [])];
    if (focusId === null || !keys.includes(focusId)) focusId = pickedId !== null && keys.includes(pickedId) ? pickedId : keys[0] ?? null;
    const dimmed = dim && nodes.length > 0;
    for (const [id, rec] of rows) {
      setAttr(rec.li, 'aria-selected', id === pickedId ? 'true' : 'false');
      // Gedimmte Treffer (Sucht …, „kurz“) wählen nicht: als inaktiv gekennzeichnet, fokussierbar bleiben sie.
      if (dimmed) setAttr(rec.li, 'aria-disabled', 'true');
      else dropAttr(rec.li, 'aria-disabled');
    }
    setRoving();
    setHidden(listEl, nodes.length === 0);
    setClass(listEl, dimmed ? 'wb-hits__list wb-hits__list--busy' : 'wb-hits__list');
    if (dimmed && busy) setAttr(listEl, 'aria-busy', 'true');
    else dropAttr(listEl, 'aria-busy');
  }

  function drawNotes(state, answer, paging) {
    const notes = talksNotes({ state, query, period, archive, partial: !!answer && answer.partial,
      pageError: answer && !paging ? answer.pageError ?? null : null });
    const sig = JSON.stringify(notes);
    if (sig === notesSig) return;
    notesSig = sig;
    notesEl.replaceChildren(...notes.map(note => {
      let button = null;
      if (note.action) {
        button = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: NOTE_ACTS[note.action.id] ?? note.action.id }, text: note.action.label });
        const id = note.action.id;
        onPress(button, () => noteAction(id));
      }
      return el('p', { className: note.icon ? 'wb-hits__note wb-hits__note--icon' : 'wb-hits__note', dataset: { kind: note.kind } },
        note.icon ? icon(note.icon) : null,
        el('span', { className: 'wb-hits__notebody' },
          note.title ? el('b', { className: 'wb-hits__notetitle', text: note.title }) : null,
          note.title ? ' ' : null,
          el('span', { className: 'wb-hits__text', text: note.text }),
          button ? ' ' : null,
          button));
    }));
  }

  /** Was vor dem Zeichnen den Fokus hatte: null (nicht in der Gruppe) oder { act } (Knopf eines Satzes bzw. null). */
  function focusBefore() {
    if (!doc || !zone || !doc.activeElement || !zone.contains(doc.activeElement)) return null;
    const a = doc.activeElement;
    return { act: notesEl.contains(a) && a.dataset ? a.dataset.act ?? null : null };
  }

  /** Der Fokus lag in der Gruppe und sein Element ist weg: derselbe Knopf, der Halt, ein Knopf, sonst das Suchfeld – nie body. */
  function keepFocus(before) {
    if (!before || !doc) return;
    const a = doc.activeElement;
    if (a && a !== doc.body && zone.contains(a) && !zone.hidden) return;
    if (!zone.hidden) {
      const same = before.act ? notesEl.querySelector(`[data-act="${before.act}"]`) : null;
      if (same) {
        same.focus({ preventScroll: true });
        return;
      }
      if (!listEl.hidden && focusKey(focusId)) return;
      const button = notesEl.querySelector('button');
      if (button) {
        button.focus({ preventScroll: true });
        return;
      }
    }
    onEscape();
  }

  function draw() {
    if (!zone) return;
    const before = focusBefore();
    const p = pending();
    const paging = !!p && p.cursor !== null;
    const answer = currentAnswer();
    const state = talksState({ query, archive, active: !!p && !paging, answer });
    setHidden(zone, state === 'none');
    if (state === 'none') {
      setText(countEl, '');
      drawList(state, null, [], false, false, false);
      drawNotes(state, null, false);
    } else {
      const busy = state === 'busy';
      // Welche Treffer stehen: die Antwort im Ergebnis; die vorigen gedimmt während „Sucht …“ und „kurz“; bei
      // unlesbar gewordenem Archiv die Antwort zum Suchtext, ungedimmt (ihr Ergebnis gilt).
      const shown = !view ? [] : state === 'results' || busy || state === 'short' ? view.hits : state === 'noArchive' && answer ? answer.hits : [];
      const total = state === 'results' || state === 'empty' ? answer.total : null;
      setText(countEl, talksHead({ total, period, busy: busy || paging }));
      drawList(state, answer, shown, busy || state === 'short', busy, paging);
      drawNotes(state, answer, paging);
    }
    keepFocus(before);
    // Gedimmte (veraltete) Treffer zählen nicht: der Hinweis der Detailseite spräche sonst von Treffern, die nicht wählbar sind.
    const has = !zone.hidden && rows.size > 0 && state !== 'busy' && state !== 'short';
    if (has !== hadHits) {
      hadHits = has;
      onHits(has);
    }
  }

  // ---------- Bedienung ----------

  function focusKey(key) {
    if (key === null) return false;
    const node = key === MORE_KEY ? (moreRow ? moreRow.li : null) : (rows.get(key) ?? {}).li ?? null;
    if (!node) return false;
    focusId = key;
    setRoving();
    node.focus({ preventScroll: true });
    scrollWithin(listEl, node, { block: 'nearest', inline: null });
    return true;
  }

  function noteAction(id) {
    if (id === 'retry') retry();
    else if (id === 'open-config') send('open-config', {});
    else if (id === 'period-all') onPeriodAll();
  }

  function more() {
    const answer = currentAnswer();
    if (!answer || pending()) return;
    if (talksMore({ total: answer.total, shown: answer.hits.length, next: answer.next, pages: answer.pages }) === null) return;
    moreFocused = !!doc && !!moreRow && doc.activeElement === moreRow.li;
    owed = { cursor: String(answer.next) };
    if (answer.pageError) view = { ...view, pageError: null };
    flush();
    draw();
  }

  function pick(id) {
    const answer = currentAnswer();
    const hit = answer ? answer.hits.find(h => h.sessionId === id) ?? null : null;
    if (!hit) return;
    pickedId = id;
    pickedQuery = query;
    focusId = id;
    draw();
    onPick(hit, query);
  }

  function activate(li) {
    if (li.dataset.act === 'more-talks') more();
    else if (li.dataset.session) pick(li.dataset.session);
  }

  function retry() {
    if (!searchable(query)) return;
    // Scheiterte nur eine Folgeseite, wiederholt „Erneut versuchen“ genau sie.
    const answer = currentAnswer();
    if (answer && answer.pageError && !pending()) {
      const fromNote = !!doc && notesEl.contains(doc.activeElement);
      more();
      if (fromNote) moreFocused = true; // nach dem Laden der Fokus auf den ersten neuen Treffer
      return;
    }
    stopTimer();
    owed = { cursor: null };
    flush();
    draw();
  }

  if (listEl) {
    listEl.addEventListener('click', ev => {
      const li = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('li[role="option"]') : null;
      if (!li || !listEl.contains(li)) return;
      activate(li);
    });
    listEl.addEventListener('keydown', ev => {
      const li = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('li[role="option"]') : null;
      if (!li || !plain(ev)) return;
      const key = li.dataset.session ?? MORE_KEY;
      if (!ev.shiftKey && (ev.key === 'ArrowDown' || ev.key === 'ArrowUp' || ev.key === 'Home' || ev.key === 'End')) {
        ev.preventDefault();
        const order = Array.from(listEl.children ?? []).map(n => n.dataset.session ?? MORE_KEY);
        const next = moveFocus(order, key, ev.key);
        if (next !== null) focusKey(next);
        return;
      }
      if (ev.shiftKey) return;
      if (ev.key === 'Enter' || ev.key === ' ') {
        ev.preventDefault();
        if (!ev.repeat) activate(li);
        return;
      }
      if (ev.key === 'Escape') {
        ev.preventDefault();
        onEscape();
      }
    });
    listEl.addEventListener('focusin', ev => {
      const li = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('li[role="option"]') : null;
      if (!li) return;
      const key = li.dataset.session ?? MORE_KEY;
      if (key === focusId) return;
      focusId = key;
      setRoving();
    });
  }

  draw();

  return {
    /** Suchtext der Kopfzeile (bei jeder Eingabe); getrimmt gleich → nichts. */
    setQuery(text) {
      const next = talkQuery(text);
      if (next === query) return;
      query = next;
      pickedId = null;
      pickedQuery = null;
      stopTimer();
      owed = null;
      if (searchable(query)) {
        owed = { cursor: null };
        timer = setTimer(() => {
          timer = null;
          flush();
          draw();
        }, TALKS_DELAY_MS);
      }
      draw();
    },
    /** Zeitraum der Kopfzeile; mit Suchtext sofort neu gesucht (5.6). */
    setPeriod(next) {
      if (typeof next !== 'string' || next === period) return;
      period = next;
      if (searchable(query)) {
        stopTimer();
        owed = { cursor: null };
        flush();
      }
      draw();
    },
    /** Lage des Archivs (central-archive): Platzhalter macht die Seite, hier Zustand und eine offene Eingabe. */
    setArchive(message) {
      const m = message && typeof message === 'object' ? message : {};
      archive = { enabled: m.enabled === true, readable: Number.isFinite(m.readable) ? m.readable : 0, places: Number.isFinite(m.places) ? m.places : 0,
        room: m.room && typeof m.room === 'object' ? { drive: typeof m.room.drive === 'string' && m.room.drive !== '' ? m.room.drive : null } : null };
      flush();
      draw();
    },
    /** Fenster aktiv bzw. minimiert (blur, focus, visibilitychange). */
    setActive(nextActive, nextMinimized = false) {
      active = nextActive !== false;
      minimized = nextMinimized === true;
      // Minimiert bricht der Host die laufende Suche ab und antwortet nicht (CentralWindow.Talks, UpdateTalksStage): einmal wiederholen.
      if (minimized && sent && !sent.answered && !owed && sent.query === query && sent.period === period) owed = { cursor: sent.cursor };
      if (active && !minimized) flush();
      draw();
    },
    /** central-talks des Hosts. */
    receive(message) {
      const a = normalizeTalks(message);
      if (!a || !sent || sent.answered) return;
      if (a.query !== sent.query || a.from !== sent.from || a.to !== sent.to || a.cursor !== sent.cursor) return;
      sent.answered = true;
      if (sent.query !== query || sent.period !== period) return; // älterer Suchtext oder Zeitraum: verworfen
      if (owed && owed.cursor === sent.cursor) owed = null; // die Wiederholung nach dem Minimieren ist nicht mehr nötig
      if (a.cursor === null) {
        view = { query, period, total: a.total, next: a.next, error: a.error, partial: a.partial, hits: a.error ? [] : a.hits, pages: 1, pageError: null };
        draw();
        const state = talksState({ query, archive, active: false, answer: view });
        announce(talksAnnounce(state, view, query, period));
        return;
      }
      if (!view || view.query !== query || view.period !== period) return;
      if (a.error) {
        // Eine Folgeseite scheiterte: Treffer und „weitere zeigen“ bleiben, der Satz steht darunter.
        view = { ...view, pageError: a.error === 'busy' ? 'busy' : 'failed' };
        moreFocused = false;
        draw();
        announce(talksAnnounce(view.pageError === 'busy' ? 'archiveBusy' : 'failed', view, query, period));
        return;
      }
      const known = new Set(view.hits.map(h => h.sessionId));
      const added = a.hits.filter(h => !known.has(h.sessionId));
      view = { ...view, total: a.total, next: a.next, partial: view.partial || a.partial, hits: [...view.hits, ...added], pages: view.pages + 1,
        pageError: null };
      const focusNew = moreFocused || (!!doc && doc.activeElement === doc.body);
      moreFocused = false;
      draw();
      if (focusNew && added.length > 0) focusKey(added[0].sessionId);
    },
    retry,
    regionOf: node => (zone && node && !zone.hidden && zone.contains(node) ? 'talks' : null),
    /** Fokus in die Gruppe: der Halt der Treffer, sonst der erste Knopf eines Satzes. */
    focus() {
      if (!zone || zone.hidden) return false;
      if (!listEl.hidden && focusKey(focusId)) return true;
      const button = notesEl.querySelector('button');
      if (!button) return false;
      button.focus({ preventScroll: true });
      return true;
    },
    picked() {
      const answer = currentAnswer();
      const hit = pickedId !== null && answer ? answer.hits.find(h => h.sessionId === pickedId) ?? null : null;
      return hit ? { hit, query: pickedQuery } : null;
    },
    unpick() {
      if (pickedId === null) return;
      pickedId = null;
      pickedQuery = null;
      draw();
    },
    /** Zeigt die Gruppe wählbare (ungedimmte) Treffer? Für den leeren Satz der Detailseite. */
    hasHits: () => hadHits,
    /** Steht die Gruppe mit etwas Fokussierbarem da? */
    shown: () => !!zone && !zone.hidden && ((!listEl.hidden && listEl.children.length > 0) || !!notesEl.querySelector('button')),
    /** Neu zeichnen ohne neue Daten (Mitternacht: Zeiten der Treffer). */
    refresh: () => draw(),
  };
}

// ---------- Fundstellen auf der Seite einer Sitzung (5.4) ----------

/**
 * Abschnitt „Fundstellen zu „‹Text›““ (spots aus spotsView oder null): section mit aria-labelledby auf die Überschrift (h2 mit Zähler), je
 * Fundstelle eine Zeile (wer, wann, Ausschnitt mit markierten Begriffen), „und ‹n› weitere Fundstellen“ und die Quelle. Neu gebaut nur bei
 * geändertem Inhalt; ohne spots leer (der Platz bleibt).
 */
export function createTalkSpotsPart(initial, { onArchive = () => {} } = {}) {
  const node = el('div', { className: 'wb-slot wb-slot--spots' });
  let sig;
  const update = spots => {
    const value = spots && typeof spots === 'object' ? spots : null;
    const next = JSON.stringify(value);
    if (next === sig) return;
    sig = next;
    if (!value) {
      node.replaceChildren();
      return;
    }
    const head = el('h2', { className: 'wb-h2', attrs: { id: 'central-h-spots' } }, el('span', { className: 'wb-h2__text', text: value.title }),
      el('span', { className: 'wb-count', text: String(value.count) }));
    const list = el('ul', { className: 'wb-hitspots__list' }, ...value.rows.map(row => el('li', { className: 'wb-hitspots__row' },
      el('div', { className: 'wb-hitspots__who' }, el('span', { className: 'wb-hitspots__name', text: row.who }), el('span', { className: 'wb-hitspots__at', text: row.when })),
      el('p', { className: 'wb-hitspots__text' }, ...segmentNodes(row.segments)))));
    // „Im Archiv öffnen“: nur mit einem Schlüssel (die Seite lässt ihn ohne lesbares Archiv weg); gehaltene Eingabe einmal (onPress),
    // ein Doppelklick wirkt einmal (der zweite Klick wird ignoriert).
    let open = null;
    if (typeof value.archiveKey === 'string' && value.archiveKey !== '') {
      const key = value.archiveKey;
      const button = el('button', { className: 'wb-btn', attrs: { type: 'button' }, dataset: { act: 'archive-open' } },
        icon(TALK_ICONS.archive), el('span', { className: 'wb-btn__label', text: TALKS_TEXTS.openInArchive }));
      onPress(button, ev => {
        if (ev && ev.type === 'click' && ev.detail > 1) return;
        onArchive(key);
      });
      open = el('p', { className: 'wb-hitspots__open' }, button);
    }
    node.replaceChildren(el('section', { className: 'wb-hitspots', attrs: { 'aria-labelledby': 'central-h-spots' } }, head,
      value.rows.length > 0 ? list : null, value.more ? el('p', { className: 'wb-hint', text: value.more }) : null, el('p', { className: 'wb-hint', text: value.note }), open));
  };
  update(initial);
  return { node, update };
}
