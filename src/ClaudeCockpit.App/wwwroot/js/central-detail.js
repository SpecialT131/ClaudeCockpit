// central-detail.js – Detailseite der Zentrale: Sitzung, Projekt, „Alle Projekte“, Willkommen, Laden
// Stand: 2026-12-22

import { dropAttr, el, onPress, placeInOrder, setAttr, setClass, setHidden, setText } from './dom.js';
import { branchIcon } from './icons.js';
import { createSideCards, makeLageMark } from './central-side.js';
import { DETAIL_ICONS, LOG_CLAMP_LINES, logLines } from './central-detail-view.js';
import { createTalkSpotsPart } from './central-talks.js';
import { createArtDigestPart } from './central-artifacts-view.js';
import { ARTIFACT_DIGEST_TEXTS } from './central-artifacts-format.js';
import { STATS_TEXTS } from './central-stats-format.js';
import { centralDetailTexts } from './texts/central-detail.js';
import { centralListTexts } from './texts/central-list.js';

const D = centralDetailTexts;
const L = centralListTexts;

export {
  DETAIL_ICONS, ELSEWHERE_REASON, NO_FOLDER_REASON, NO_BACKGROUND_REASON, ATTACH_HINT, NO_FOLDER_TEXT, TABLE_LIMIT, RECENT_LIMIT,
  LOG_CLAMP_LINES, LOG_LINE_CHARS, sessionActions, sessionCallout, sessionChips, sessionFigures, sessionFacts, logLines,
  latestSession, projectActions, projectCallout, visibilityAction, rowMenuItems, emptyView, buildDetailView,
} from './central-detail-view.js';

const I = DETAIL_ICONS;

// ---------- DOM ----------

const icon = (code, extra = '') => el('span', { className: extra ? `wb-icon ${extra}` : 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: code });
const iconClass = spin => (spin ? 'wb-icon wb-icon--spin' : 'wb-icon');
/** Fester Behälter eines Blocks (display: contents), damit ein Block ohne Inhalt seine Stelle behält. */
const slot = name => el('div', { className: `wb-slot wb-slot--${name}` });
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
/** Gegenstücke der Aktionen des Rahmens für den Fokus. */
const COUNTERPARTS = Object.freeze({
  release: ['reframe'], reframe: ['release'], side: ['side-remove'], 'side-add': ['side-remove'], 'side-remove': ['side-add', 'side'],
});

/**
 * Detailseite (Vertrag und Regeln im Kopf).
 * @param {HTMLElement} root main#central-detail
 */
export function createCentralDetail(root, {
  onAction = () => {}, markdownFor = () => false, afterRender = () => {}, doc = globalThis.document,
} = {}) {
  let page = null; // { kind, key, node, parts: { … } }

  const fire = (getAction, node) => onPress(node, ev => {
    const a = getAction();
    if (a) onAction(a, node, ev);
  });

  // ---------- Fokus beim Ersetzen ----------

  function focusMark(container) {
    const active = doc ? doc.activeElement : null;
    if (!active || !container.contains(active) || !active.dataset) return null;
    return { act: active.dataset.act ?? null, goto: active.dataset.goto ?? null, table: active.dataset.table ?? null,
      index: active.dataset.index ?? null, key: active.dataset.key ?? null };
  }

  function focusables(container) {
    const out = [];
    const walk = node => {
      for (const child of node.children ?? []) {
        if (child.tagName === 'BUTTON' || child.tagName === 'A') out.push(child);
        walk(child);
      }
    };
    walk(container);
    return out;
  }

  function refocus(container, mark) {
    const all = focusables(container);
    let match = all.find(n => (mark.goto !== null ? n.dataset.goto === mark.goto
      : mark.table !== null ? n.dataset.table === mark.table
        : mark.index !== null ? n.dataset.index === mark.index && n.dataset.act === mark.act
          : mark.key !== null ? n.dataset.key === mark.key && n.dataset.act === mark.act
            : mark.act !== null && n.dataset.act === mark.act));
    // die Aktion ist mit dem Fokus verschwunden (Lösen, In den Rahmen, Hinzufügen, Herausnehmen) – ihr Gegenstück.
    if (!match && mark.goto === null && mark.table === null && mark.index === null && COUNTERPARTS[mark.act]) {
      for (const act of COUNTERPARTS[mark.act]) {
        match = all.find(n => n.dataset.act === act);
        if (match) break;
      }
    }
    (match ?? root).focus({ preventScroll: true });
  }

  /** Ersetzt die Kinder von holder; lag der Fokus darin, bekommt ihn dasselbe Element (bzw. die Detailseite). */
  function fill(holder, nodes) {
    const mark = focusMark(holder);
    const inside = !!doc && holder.contains(doc.activeElement);
    holder.replaceChildren(...nodes.filter(Boolean));
    if (mark !== null) refocus(holder, mark);
    else if (inside) root.focus({ preventScroll: true });
  }

  // ---------- Kopf ----------

  function badgePart(view, neutral) {
    const glyph = icon(view.icon ?? '', '');
    const node = el('span', { attrs: { 'aria-hidden': 'true' } }, glyph);
    const update = v => {
      setClass(node, neutral ? 'wb-d__badge wb-d__badge--neutral' : `wb-d__badge wb-st--${v.cls}`);
      setText(glyph, v.icon ?? '');
      setClass(glyph, iconClass(!!v.spin));
    };
    update(view);
    return { node, update };
  }

  function chipsPart(list) {
    const node = el('div', { className: 'wb-chips' });
    let shape = null;
    let records = [];
    const shapeOf = chips => chips.map(c => `${c.state ? 1 : 0}${c.mono ? 1 : 0}${c.branch ? 1 : 0}${c.icon ? 1 : 0}${c.lage ? 1 : 0}`).join('|');
    const build = chips => {
      records = chips.map(c => {
        const glyph = c.branch ? null : c.icon ? icon(c.icon) : null;
        const label = el('span', { className: c.mono ? 'wb-chip__text wb-mono' : 'wb-chip__text' });
        const chip = el('span', {}, c.branch ? branchIcon() : glyph, label);
        return { chip, glyph, label };
      });
      fill(node, records.map(r => r.chip));
    };
    const update = chips => {
      const next = shapeOf(chips);
      if (next !== shape) {
        shape = next;
        build(chips);
      }
      chips.forEach((c, i) => {
        const r = records[i];
        setClass(r.chip, c.state ? `wb-chip wb-chip--state wb-st--${c.cls}` : c.lage ? 'wb-chip wb-chip--lage' : 'wb-chip');
        if (r.glyph) {
          setText(r.glyph, c.icon);
          setClass(r.glyph, iconClass(!!c.spin));
        }
        setText(r.label, c.text);
        if (c.mono) setAttr(r.chip, 'title', c.text);
        else dropAttr(r.chip, 'title');
      });
    };
    update(list);
    return { node, update };
  }

  function headPart(view, neutral) {
    const badge = badgePart(view, neutral);
    const title = el('h1', { className: 'wb-d__title' });
    const chips = view.chips ? chipsPart(view.chips) : null;
    const node = el('div', { className: 'wb-d__head' }, badge.node, el('div', { className: 'wb-d__heading' }, title, chips ? chips.node : null));
    const update = v => {
      badge.update(v);
      setText(title, v.title);
      setAttr(title, 'title', v.title);
      if (chips && v.chips) chips.update(v.chips);
    };
    update(view);
    return { node, update };
  }

  // ---------- Kasten, Hinweis ----------

  function calloutPart(c) {
    const node = slot('callout');
    let last;
    const update = next => {
      if (last !== undefined && same(last, next)) return;
      last = next;
      fill(node, next ? [el('div', { className: `wb-callout wb-callout--${next.level}`, dataset: { level: next.level } }, icon(next.icon),
        el('div', { className: 'wb-callout__body' },
          el('b', { className: 'wb-callout__title', text: next.title }),
          el('p', { className: 'wb-callout__text', text: next.text })))] : []);
    };
    update(c);
    return { node, update };
  }

  function hintPart(text) {
    const node = el('p', { className: 'wb-hint wb-hint--action' });
    const update = t => {
      setText(node, t || '');
      setHidden(node, !t);
    };
    update(text);
    return { node, update };
  }

  // ---------- Aktionen ----------

  function actionsPart(list, viewKey, ui) {
    const node = el('div', { className: 'wb-actions' });
    let shape = null;
    let records = [];
    let status = null; // Ansage „Kopiert“ neben „Kennung kopieren“, nur mit diesem Knopf
    const shapeOf = acts => acts.map(a => `${a.act}|${a.menu ? 1 : 0}|${a.primary ? 1 : 0}|${a.popup ? 1 : 0}`).join(' ');
    const build = acts => {
      records = acts.map(a => {
        const glyph = icon(a.icon);
        const label = a.menu ? null : el('span', { className: 'wb-btn__label' });
        // „Kennung kopieren“ ↔ „Kopiert“ in fester Breite: der Platzhalter des längeren Worts in derselben Rasterzelle (central.css).
        const word = a.act === 'copy' ? el('span', { className: 'wb-btn__swap' }, label, el('span', { className: 'wb-btn__sizer', attrs: { 'aria-hidden': 'true' },
          text: a.label })) : label;
        // „Nebeneinander“ ▾ (4.3): Wort, rechts der Pfeil E70D in 12 px
        const chev = a.popup ? icon(I.down, 'wb-icon--small wb-btn__chev') : null;
        const button = el('button', { attrs: { type: 'button' }, dataset: { act: a.act } }, glyph, word, chev);
        const rec = { button, glyph, label, action: a };
        fire(() => rec.action, button);
        return rec;
      });
      status = acts.some(a => a.act === 'copy') ? el('span', { className: 'visually-hidden', attrs: { id: 'central-copy-status', role: 'status' } }) : null;
      fill(node, [...records.map(r => r.button), status]);
    };
    const update = (acts, key, u) => {
      const next = shapeOf(acts);
      if (next !== shape) {
        shape = next;
        build(acts);
      }
      acts.forEach((a, i) => {
        const r = records[i];
        r.action = a;
        const busy = a.start && u.busy.has(`${a.act}|${key}`);
        const copied = a.act === 'copy' && u.copied.has(key);
        setClass(r.button, a.menu ? 'wb-btn wb-btn--subtle wb-btn--icon' : a.primary ? 'wb-btn wb-btn--primary' : 'wb-btn');
        setText(r.glyph, copied ? I.check : a.icon);
        if (r.label) setText(r.label, busy ? D.actions.starting : copied ? D.actions.copied : a.label);
        if (a.menu) {
          setAttr(r.button, 'aria-label', a.label);
          setAttr(r.button, 'title', a.label);
          setAttr(r.button, 'aria-haspopup', 'menu');
          if (r.button.getAttribute('aria-expanded') === null) setAttr(r.button, 'aria-expanded', 'false');
        } else if (a.reason || a.title) {
          setAttr(r.button, 'title', a.reason || a.title);
        } else {
          dropAttr(r.button, 'title');
        }
        if (a.popup) {
          setAttr(r.button, 'aria-haspopup', 'menu');
          if (r.button.getAttribute('aria-expanded') === null) setAttr(r.button, 'aria-expanded', 'false');
        }
        if (a.reason) {
          setAttr(r.button, 'aria-disabled', 'true');
          setAttr(r.button, 'aria-description', a.reason);
        } else {
          dropAttr(r.button, 'aria-disabled');
          dropAttr(r.button, 'aria-description');
        }
        if (busy) setAttr(r.button, 'aria-busy', 'true');
        else dropAttr(r.button, 'aria-busy');
      });
      if (status) setText(status, acts.some(a => a.act === 'copy') && u.copied.has(key) ? D.actions.copied : '');
    };
    update(list, viewKey, ui);
    return { node, update };
  }

  // ---------- Kennzahlen, Fakten ----------

  function figuresPart(list) {
    const node = slot('figures');
    let shape = null;
    let records = [];
    const shapeOf = figs => (figs ? figs.map(f => `${f.key}|${f.bar ? 1 : 0}`).join(' ') : '');
    const update = figs => {
      const next = shapeOf(figs);
      if (next !== shape) {
        shape = next;
        records = (figs ?? []).map(f => {
          const k = el('div', { className: 'wb-fig__k' });
          const v = el('div', { className: 'wb-fig__v' });
          const s = el('div', { className: 'wb-fig__s' });
          const barFill = f.bar ? el('i', { className: 'wb-progress__fill' }) : null;
          const bar = f.bar ? el('div', { className: 'wb-progress wb-progress--figure', attrs: { role: 'progressbar', 'aria-label': D.figures.context,
            'aria-valuemin': '0', 'aria-valuemax': '100' } }, barFill) : null;
          return { box: el('div', { className: 'wb-fig' }, k, v, s, bar), k, v, s, bar, barFill };
        });
        // Vier Felder stehen in vier Spalten, sonst drei (zwei Reihen bei laufenden).
        fill(node, figs ? [el('div', { className: figs.length === 4 ? 'wb-figures wb-figures--four' : 'wb-figures wb-figures--rows', attrs: { role: 'group', 'aria-label': D.figures.groupLabel } },
          ...records.map(r => r.box))] : []);
      }
      (figs ?? []).forEach((f, i) => {
        const r = records[i];
        setText(r.k, f.label);
        setText(r.v, f.value);
        setAttr(r.v, 'title', f.value);
        setText(r.s, f.sub);
        if (r.bar && f.bar) {
          setAttr(r.bar, 'aria-valuenow', String(f.bar.percent));
          setClass(r.barFill, `wb-progress__fill is-${f.bar.level}`);
          if (r.barFill.style.getPropertyValue('--wb-pct') !== `${f.bar.percent}%`) r.barFill.style.setProperty('--wb-pct', `${f.bar.percent}%`);
        }
      });
    };
    update(list);
    return { node, update };
  }

  /** Textknopf „Im Bereich „Statistik“ zeigen“ unter den Kennzahlen: data-act=stats-show. */
  function statsShowPart(initial) {
    const node = slot('statshow');
    const button = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'stats-show' }, text: STATS_TEXTS.session.show });
    fire(() => ({ act: 'stats-show', reason: null }), button);
    const row = el('p', { className: 'wb-figmore' }, button);
    let shown = null;
    const update = on => {
      const next = on === true;
      if (next === shown) return;
      shown = next;
      fill(node, next ? [row] : []);
    };
    update(initial);
    return { node, update };
  }

  function factsPart(list) {
    const node = el('dl', { className: 'wb-facts' });
    let shape = null;
    let records = [];
    const update = facts => {
      const next = facts.map(f => `${f.label}|${f.branch ? 1 : 0}`).join(' ');
      if (next !== shape) {
        shape = next;
        records = facts.map(f => ({ dt: el('dt', { text: f.label }), value: el('span'), branch: f.branch }));
        fill(node, records.flatMap(r => [r.dt, el('dd', {}, r.branch ? branchIcon() : null, r.value)]));
      }
      facts.forEach((f, i) => {
        setText(records[i].value, f.value);
        setClass(records[i].value, [f.mono ? 'wb-mono' : '', f.muted ? 'wb-muted' : ''].filter(Boolean).join(' '));
      });
    };
    update(list);
    return { node, update };
  }

  // ---------- Letzte Nachrichten ----------

  function messagesPart(ui) {
    const chevron = icon(I.right);
    const disc = el('button', { className: 'wb-disc', attrs: { type: 'button', 'aria-controls': 'central-log' }, dataset: { act: 'messages' } },
      chevron, el('span', { className: 'wb-disc__text', text: D.log.title }), el('span', { className: 'wb-disc__sub', text: D.log.readOnly }));
    fire(() => ({ act: 'messages', reason: null }), disc);
    const log = slot('log');
    const node = el('div', { className: 'wb-slot wb-slot--messages' }, el('h2', { className: 'wb-h2 wb-h2--disc' }, disc), log);
    let shape; // closed | loading | not-found | failed | empty | list
    let list = null; // div.wb-log[role=list], solange shape list ist
    const entries = new Map(); // Schlüssel eines Eintrags → { key, index, node, body, at, more, opened }
    const stateBox = (glyph, text, extra = null) => el('div', { className: 'wb-log', attrs: { id: 'central-log' } },
      el('div', { className: 'wb-log__state', attrs: { role: 'status' } }, icon(glyph), el('span', { className: 'wb-log__msg', text }), extra));
    /** Ein Eintrag wird einmal gebaut (Markdown aus dem Memo) und danach nur nachgeführt. */
    const makeEntry = (item, index, key) => {
      const user = item.role === 'user';
      const body = el('div', { className: 'wb-log__text' });
      if (!markdownFor(index, item.text, body)) body.append(el('p', { className: 'wb-log__plain', text: item.text }));
      const at = el('span', { className: 'wb-log__at' });
      const rec = { key, index, body, at, more: null, opened: null, node: null };
      if (logLines(item.text) > LOG_CLAMP_LINES) {
        rec.more = el('button', { className: 'wb-linkbtn wb-log__more', attrs: { type: 'button' }, dataset: { act: 'log-more' } });
        fire(() => ({ act: 'log-more', index: rec.index, key: rec.key, reason: null }), rec.more);
      }
      rec.node = el('div', { className: user ? 'wb-log__item wb-log__item--user' : 'wb-log__item', attrs: { role: 'listitem' } },
        el('div', { className: 'wb-log__who' }, el('span', { className: 'wb-log__name', text: user ? D.log.you : D.log.claude }), at),
        el('div', { className: 'wb-log__main' }, body, rec.more));
      return rec;
    };
    const updateEntry = (rec, item, index, opened) => {
      rec.index = index;
      setText(rec.at, item.atText ?? '');
      if (!rec.more) return;
      if (rec.more.dataset.index !== String(index)) rec.more.dataset.index = String(index);
      if (rec.opened === opened) return;
      rec.opened = opened;
      setClass(rec.body, opened ? 'wb-log__text' : 'wb-log__text wb-log__text--clamped');
      setAttr(rec.more, 'aria-expanded', opened ? 'true' : 'false');
      setText(rec.more, opened ? D.log.showLess : D.log.showMore);
    };
    /** Einträge nach Inhalt (Rolle, Zeit, Text; gleiche zählen mit): neue kommen dazu, fehlende gehen, der Rest bleibt. */
    const drawList = (items, logOpen) => {
      const seen = new Map();
      const keep = new Set();
      const nodes = items.map((item, index) => {
        const base = JSON.stringify([item.role, item.at ?? null, item.text]);
        const n = (seen.get(base) ?? 0) + 1;
        seen.set(base, n);
        const key = `${base}#${n}`;
        let rec = entries.get(key);
        if (!rec) {
          rec = makeEntry(item, index, key);
          entries.set(key, rec);
        }
        keep.add(key);
        updateEntry(rec, item, index, logOpen.has(key));
        return rec.node;
      });
      const lostFocus = [...entries.values()].some(r => !keep.has(r.key) && !!doc && r.node.contains(doc.activeElement));
      for (const [key, rec] of [...entries]) {
        if (keep.has(key)) continue;
        rec.node.remove();
        entries.delete(key);
      }
      placeInOrder(list, nodes);
      if (lostFocus) disc.focus({ preventScroll: true });
    };
    const update = u => {
      const m = u.messages;
      const isOpen = !!m && m.open === true;
      setAttr(disc, 'aria-expanded', isOpen ? 'true' : 'false');
      setText(chevron, isOpen ? I.down : I.right);
      const items = isOpen && Array.isArray(m.items) ? m.items.map(i => ({ ...i, text: typeof i.text === 'string' ? i.text : '' })) : [];
      const next = !isOpen ? 'closed' : m.status !== 'ok' ? m.status : items.length === 0 ? 'empty' : 'list';
      if (next === 'list') {
        if (shape !== 'list') {
          shape = 'list';
          entries.clear();
          list = el('div', { className: 'wb-log', attrs: { id: 'central-log', role: 'list', 'aria-label': D.log.title } });
          fill(log, [list]);
        }
        drawList(items, u.logOpen instanceof Set ? u.logOpen : new Set());
        return;
      }
      if (next === shape) return; // die Kästen hängen nur vom Zustand ab
      shape = next;
      list = null;
      entries.clear();
      if (next === 'closed') fill(log, []);
      else if (next === 'loading') fill(log, [stateBox(I.refresh, D.log.reading)]);
      else if (next === 'not-found') fill(log, [stateBox(I.info, D.log.notFound)]);
      else if (next === 'failed') {
        const retry = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'messages-retry' }, text: L.runs.retry });
        fire(() => ({ act: 'messages-retry', reason: null }), retry);
        fill(log, [stateBox(I.warn, D.log.failed, retry)]);
      } else fill(log, [stateBox(I.info, D.log.none)]);
    };
    update(ui);
    return { node, update };
  }

  // ---------- Tabellen ----------

  function emptyBlock(e, below = false) {
    if (!e) return null;
    let button = null;
    if (e.action) {
      button = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'empty-action', table: `empty:${e.action.id}` },
        text: e.action.label });
      fire(() => ({ act: 'empty-action', id: e.action.id, reason: null }), button);
    }
    return el('div', { className: below ? 'wb-empty-text wb-empty-text--below' : 'wb-empty-text', attrs: { role: 'status' } },
      el('b', { text: e.title }), e.text ? el('span', { text: e.text }) : null, button);
  }

  function rowPart(r) {
    const stateIcon = icon(r.icon);
    const stateWord = el('span');
    const state = el('span', {}, stateIcon, stateWord);
    const link = el('button', { className: 'wb-link', attrs: { type: 'button' }, dataset: { goto: r.key } });
    fire(() => ({ act: 'goto', key: r.key, reason: null }), link);
    const markSlot = el('span', { className: 'wb-slot' });
    const lageMark = makeLageMark();
    const lageWord = el('span', { className: 'visually-hidden' });
    const lageSlot = el('span', { className: 'wb-slot' }, lageMark.node, lageWord);
    const projTd = el('td');
    const when = el('span', { className: 'wb-time' });
    const ctxTd = el('td');
    const tr = el('tr', { className: 'wb-tr' }, el('td', {}, state), el('td', { className: 'wb-td--title' }, link, markSlot, lageSlot), projTd,
      el('td', {}, when), ctxTd);
    // Ganze Zeile als Ziel der Maus; die Tastatur geht über den Titel.
    tr.addEventListener('click', ev => {
      if (ev && ev.target && typeof link.contains === 'function' && link.contains(ev.target)) return;
      onAction({ act: 'goto', key: r.key, reason: null }, link, ev);
    });
    let markSig;
    let ctxSig;
    const update = (row, withProject) => {
      setClass(state, `wb-cellst wb-st--${row.cls}`);
      setText(stateIcon, row.icon);
      setClass(stateIcon, iconClass(row.spin));
      setText(stateWord, row.word);
      setText(link, row.title);
      setAttr(link, 'title', row.title);
      const nextMark = row.mark ? JSON.stringify(row.mark) : '';
      if (nextMark !== markSig) {
        markSig = nextMark;
        markSlot.replaceChildren(...(row.mark ? [el('span', { className: 'wb-mark', attrs: { title: row.mark.title } }, icon(row.mark.icon),
          el('span', { className: 'visually-hidden', text: row.mark.label }))] : []));
      }
      // Lage-Marke nach Titel und Quelle; das Wort unsichtbar für Bildschirmleser.
      lageMark.update(row.lage);
      setText(lageWord, row.lage ? row.lage.word : '');
      setHidden(projTd, !withProject);
      setText(projTd, withProject ? row.project : '');
      if (withProject) setAttr(projTd, 'title', row.project);
      setText(when, row.when);
      const nextCtx = row.ctx ? 'bar' : 'none';
      if (nextCtx !== ctxSig) {
        ctxSig = nextCtx;
        if (row.ctx) {
          const fillEl = el('i', { className: 'wb-progress__fill' });
          ctxTd.replaceChildren(el('span', { className: 'wb-ctxcell' }, el('span', { className: 'wb-ctx', attrs: { 'aria-hidden': 'true' } }, fillEl),
            el('span', { className: 'wb-ctxcell__val' })));
        } else {
          ctxTd.replaceChildren(el('span', { className: 'wb-muted', text: '–' }));
        }
      }
      if (row.ctx) {
        const fillEl = ctxTd.querySelector ? ctxTd.querySelector('.wb-progress__fill') : null;
        const val = ctxTd.querySelector ? ctxTd.querySelector('.wb-ctxcell__val') : null;
        if (fillEl) {
          setClass(fillEl, `wb-progress__fill is-${row.ctx.level}`);
          if (fillEl.style.getPropertyValue('--wb-pct') !== `${row.ctx.percent}%`) fillEl.style.setProperty('--wb-pct', `${row.ctx.percent}%`);
        }
        if (val) setText(val, L.side.percent({ n: row.ctx.percent }));
      }
    };
    update(r, r.project !== null);
    return { tr, link, update };
  }

  function tablePart(t, labelId) {
    const node = slot('table');
    let shape = null;
    let tbody = null;
    let more = null;
    let emptySig;
    const rows = new Map();
    const update = next => {
      const nextShape = next.total === 0 ? 'empty' : `table|${next.project}`;
      if (nextShape !== shape) {
        shape = nextShape;
        rows.clear();
        more = null;
        emptySig = undefined;
        if (next.total === 0) {
          fill(node, []);
        } else {
          const th = (text, cls) => el('th', { className: cls, attrs: { scope: 'col' }, text });
          tbody = el('tbody');
          const tbl = el('table', { className: next.project ? 'wb-table wb-table--project' : 'wb-table', attrs: labelId ? { 'aria-labelledby': labelId } : {} },
            el('thead', {}, el('tr', {}, th(D.page.thState, 'wb-th--state'), th(D.page.thSession, 'wb-th--title'), next.project ? th(D.page.thProject, 'wb-th--project') : null,
              th(D.page.thLast, 'wb-th--time'), th(D.page.thContext, 'wb-th--ctx'))), tbody);
          fill(node, [el('div', { className: 'wb-tablewrap' }, tbl)]);
        }
      }
      if (next.total === 0) {
        const sig = JSON.stringify(next.empty);
        if (sig !== emptySig) {
          emptySig = sig;
          fill(node, [emptyBlock(next.empty)]);
        }
        return;
      }
      const wanted = new Set(next.rows.map(r => r.key));
      for (const [key, rec] of [...rows]) {
        if (wanted.has(key)) continue;
        if (doc && rec.tr.contains(doc.activeElement)) root.focus({ preventScroll: true });
        rec.tr.remove();
        rows.delete(key);
      }
      const trs = next.rows.map(r => {
        let rec = rows.get(r.key);
        if (!rec) {
          rec = rowPart(r);
          rows.set(r.key, rec);
        } else rec.update(r, next.project);
        return rec.tr;
      });
      placeInOrder(tbody, trs);
      if (next.total > next.limit) {
        if (!more) {
          more = { label: el('span', { className: 'wb-btn__label' }) };
          more.button = el('button', { className: 'wb-btn wb-btn--subtle wb-tmore', attrs: { type: 'button' }, dataset: { act: 'show-all', table: next.key } },
            more.label);
          fire(() => ({ act: 'show-all', table: next.key, reason: null }), more.button);
          node.append(more.button);
        }
        setText(more.label, next.all ? L.runs.fewerRuns : D.page.showAll({ n: next.total }));
      } else if (more) {
        if (doc && more.button.contains(doc.activeElement)) root.focus({ preventScroll: true });
        more.button.remove();
        more = null;
      }
    };
    update(t);
    return { node, update };
  }

  // ---------- Kurzform „Aufgaben“ ----------

  /**
   * Abschnitt „Aufgaben“ nach den Tabellen: Überschrift, Karte mit höchstens drei Zeilen (tasksDigest) und „Alle Aufgaben
   * zeigen“. Ohne Kurzform (null) kein Abschnitt; neu gebaut nur bei geändertem Inhalt, der Fokus bleibt auf dem Textknopf.
   */
  function tasksPart(digest, heading) {
    const node = slot('tasks');
    let sig;
    const update = next => {
      const value = next && Array.isArray(next.rows) && next.rows.length > 0 ? next : null;
      const nextSig = JSON.stringify(value);
      if (nextSig === sig) return;
      sig = nextSig;
      if (!value) {
        fill(node, []);
        return;
      }
      const more = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'tasks-all' }, text: D.page.tasksAll });
      fire(() => ({ act: 'tasks-all', reason: null }), more);
      fill(node, [
        el('h2', { className: 'wb-h2', attrs: { id: 'central-h-tasks' } }, el('span', { className: 'wb-h2__text', text: heading })),
        el('ul', { className: 'wb-tarea-digest', attrs: { 'aria-labelledby': 'central-h-tasks' } },
          ...value.rows.map(row => el('li', { className: 'wb-tarea-digest__row' },
            row.icon ? el('span', { className: 'wb-icon wb-tarea-digest__icon', attrs: { 'aria-hidden': 'true' }, dataset: { tone: row.tone ?? 'none' },
              text: row.icon }) : null,
            el('span', { className: 'wb-tarea-digest__text', text: row.text })))),
        el('p', { className: 'wb-tarea-digest__foot' }, more),
      ]);
    };
    update(digest);
    return { node, update };
  }

  // ---------- Seite „Nebeneinander“ ----------

  const cards = createSideCards({ fire, fill });
  // Kurzform „Artefakte“: Baustein aus central-artifacts-view.js mit fire und fill dieser Seite.
  const artifactsPart = createArtDigestPart({ fire, fill });
  // ---------- Ansichten ----------

  function groupsPart(view, ui) {
    const node = slot('groups');
    let shape = null;
    let parts = [];
    let emptySig;
    const update = v => {
      const next = v.groups.map(g => g.title).join('|') || 'empty';
      if (next !== shape) {
        shape = next;
        emptySig = undefined;
        parts = v.groups.map((g, i) => {
          const id = `central-h-${i}`;
          const count = el('span', { className: 'wb-count' });
          const head = el('h2', { className: 'wb-h2', attrs: { id } }, el('span', { className: 'wb-h2__text', text: g.title }), count);
          return { head, count, table: tablePart(g.table, id) };
        });
        fill(node, parts.flatMap(p => [p.head, p.table.node]));
      }
      if (v.groups.length === 0) {
        const sig = JSON.stringify(v.empty);
        if (sig !== emptySig) {
          emptySig = sig;
          fill(node, [emptyBlock(v.empty, true)]);
        }
        return;
      }
      v.groups.forEach((g, i) => {
        setText(parts[i].count, String(g.table.total));
        parts[i].table.update(g.table);
      });
    };
    update(view, ui);
    return { node, update };
  }

  function build(view, ui) {
    switch (view.kind) {
      case 'loading':
        return { node: el('div', { className: 'wb-d', attrs: { 'aria-busy': 'true' }, dataset: { view: 'loading' } },
          el('div', { className: 'wb-d__head' },
            el('span', { className: 'wb-d__badge wb-d__badge--neutral', attrs: { 'aria-hidden': 'true' } }, icon(I.all)),
            el('div', { className: 'wb-d__heading' }, el('h1', { className: 'wb-d__title', text: L.list.allProjects }),
              el('p', { className: 'wb-hint', text: L.list.loading }))),
          el('div', { className: 'wb-skelcard', attrs: { 'aria-hidden': 'true' } }),
          el('div', { className: 'wb-skelcard wb-skelcard--tall', attrs: { 'aria-hidden': 'true' } })), update: () => {} };
      case 'welcome': {
        const actions = actionsPart(view.actions, view.key, ui);
        return { node: el('div', { className: 'wb-empty', dataset: { view: 'welcome' } }, icon(I.all, 'wb-icon--large'),
          el('h1', { className: 'wb-empty__title', text: D.page.welcomeTitle }),
          el('p', { className: 'wb-empty__text', text: D.page.welcomeText }),
          actions.node), update: (v, u) => actions.update(v.actions, v.key, u) };
      }
      case 'all': {
        const head = headPart({ ...view, icon: I.all }, true);
        const actions = actionsPart(view.actions, view.key, ui);
        const groups = groupsPart(view, ui);
        const arts = artifactsPart(view.artifacts, ARTIFACT_DIGEST_TEXTS.all);
        const tasks = tasksPart(view.tasks, D.page.tasks);
        return { node: el('div', { className: 'wb-d', dataset: { view: 'all' } }, head.node, actions.node, groups.node, arts.node, tasks.node),
          update: (v, u) => {
            head.update({ ...v, icon: I.all });
            actions.update(v.actions, v.key, u);
            groups.update(v, u);
            arts.update(v.artifacts);
            tasks.update(v.tasks);
          } };
      }
      case 'side': {
        const head = headPart({ ...view, icon: I.side }, true);
        const actions = actionsPart(view.actions, view.key, ui);
        const cols = cards.colsPart(view.columns);
        const hint = el('p', { className: 'wb-hint', text: view.hint });
        return { node: el('div', { className: 'wb-d wb-d--wide', dataset: { view: 'side' } }, head.node, actions.node, cols.node, hint),
          update: (v, u) => {
            head.update({ ...v, icon: I.side });
            actions.update(v.actions, v.key, u);
            cols.update(v.columns);
            setText(hint, v.hint);
          } };
      }
      case 'project': {
        const head = headPart({ ...view, icon: I.folder }, true);
        const callout = calloutPart(view.callout);
        const actions = actionsPart(view.actions, view.key, ui);
        const tbl = tablePart(view.table, 'central-h-project');
        const arts = artifactsPart(view.artifacts, ARTIFACT_DIGEST_TEXTS.project);
        const tasks = tasksPart(view.tasks, D.page.tasksInProject);
        // Hinweis unter der Kurzform, wenn das Projekt Läufe automatischer Aufgaben hat
        const runsHint = hintPart(view.runsHint);
        return { node: el('div', { className: 'wb-d', dataset: { view: 'project' } }, head.node, callout.node, actions.node,
          el('h2', { className: 'wb-h2', attrs: { id: 'central-h-project' } }, el('span', { className: 'wb-h2__text', text: D.page.sessionsInProject })),
          tbl.node, arts.node, tasks.node, runsHint.node), update: (v, u) => {
          runsHint.update(v.runsHint);
          head.update({ ...v, icon: I.folder });
          callout.update(v.callout);
          actions.update(v.actions, v.key, u);
          tbl.update(v.table);
          arts.update(v.artifacts);
          tasks.update(v.tasks);
        } };
      }
      case 'run': // Seite eines Laufs: dieselben Blöcke wie die Seite einer Sitzung
      default: {
        const acts = v => [v.actions.primary, ...v.actions.others].filter(Boolean);
        const head = headPart(view, false);
        const callout = calloutPart(view.callout);
        const actions = actionsPart(acts(view), view.key, ui);
        const hint = hintPart(view.actions.hint);
        const figures = figuresPart(view.figures);
        const statsShow = statsShowPart(view.statsShow);
        const facts = factsPart(view.facts);
        const messages = view.messages ? messagesPart(ui) : null;
        // Fundstellen direkt unter den Aktionen (5.4), Kurzform „Artefakte“ am Ende (4.15, wie im Mockup).
        const spots = createTalkSpotsPart(view.spots ?? null, { onArchive: key => onAction({ act: 'archive-open', key }, null, null) });
        const arts = artifactsPart(view.artifacts, ARTIFACT_DIGEST_TEXTS.session);
        return { node: el('div', { className: 'wb-d', dataset: { view: view.kind === 'run' ? 'run' : 'session', key: view.key } }, head.node, callout.node, actions.node, hint.node,
          spots.node, figures.node, statsShow.node, facts.node, messages ? messages.node : null, arts.node), update: (v, u) => {
          head.update(v);
          callout.update(v.callout);
          actions.update(acts(v), v.key, u);
          hint.update(v.actions.hint);
          spots.update(v.spots ?? null);
          figures.update(v.figures);
          statsShow.update(v.statsShow);
          facts.update(v.facts);
          if (messages) messages.update(u);
          arts.update(v.artifacts);
        } };
      }
    }
  }

  function render(view, ui) {
    const u = { busy: ui.busy ?? new Set(), copied: ui.copied ?? new Set(), messages: ui.messages ?? null, logOpen: ui.logOpen ?? new Set() };
    if (page && page.kind === view.kind && page.key === view.key && page.messages === !!view.messages) {
      page.update(view, u);
      afterRender();
      return false;
    }
    const inside = !!doc && (doc.activeElement === root || root.contains(doc.activeElement));
    const built = build(view, u);
    page = { kind: view.kind, key: view.key, messages: !!view.messages, update: built.update, node: built.node };
    root.replaceChildren(built.node);
    root.scrollTop = 0;
    if (inside) root.focus({ preventScroll: true });
    afterRender();
    return true;
  }

  return {
    render,
    /** Fokus auf die Hauptaktion (Enter in der Liste, 6.17); ohne Hauptaktion auf die Detailseite. */
    focusPrimary() {
      const primary = root.querySelector ? root.querySelector('.wb-btn--primary') : null;
      (primary ?? root).focus({ preventScroll: true });
      return true;
    },
    focus() {
      root.focus({ preventScroll: true });
      return true;
    },
    contains: node => !!node && root.contains(node),
  };
}
