// archive-strand.js – Mitte und rechte Spalte des Archivfensters: Kopf und Familie, Strang mit Fundstellen, Dateien
// Zweck: zeichnet einen geöffneten Agenten (archive-agent-view): Kopf (Pfad der Familie, Kinder, Name, Art, Beschreibung,
//        Zustand, „gestartet von“, Team bzw. Workflow, Zeitraum, Modell; jedes Glied ein Link), den Strang in zeitlicher
//        Folge (itemView, Filter und graue Gruppen aus archive-filter.js) und rechts die Dateien (geändert mit +n −m und
//        „3 ×“, darunter abgesetzt die gelesenen). Markiert alle Fundstellen als <mark>, springt mit F3 / Umschalt+F3
//        (createHitCursor) und klappt dabei Gruppe, Eintrag und Fenster einer großen Ausgabe auf; Rohdaten auf Wunsch.
// Stand: 2026-12-08

import { el, onPress, setText, setAttr, setHidden, scrollWithin, syncRadios, bindRadioKeys } from './dom.js';
import { setIcon } from './icons.js';
import { itemView, headView, fieldText, FIELD_LABELS, outputWindow, lineWindow, rangeSegments, runView, WINDOW_LINES } from './archive-format.js';
import { createHitCursor } from './archive-hits.js';
import { visibleItems, strandEntries, groupLabel } from './archive-filter.js';
import { diffLineView } from './detail-format.js';
import { attachListMenu } from './context-menu.js';
import { archiveTexts } from './texts/archive.js';

const T = archiveTexts.strand;
const EMPTY_TEXT = T.empty;
const LOADING_TEXT = T.loading;
const RAW_LOADING = T.rawLoading;

/** replaceChildren ohne leere Stellen (null, undefined, false; im Browser würde null sonst der Text „null“). */
function fill(parent, ...nodes) {
  parent.replaceChildren(...nodes.filter(Boolean));
}

export function createArchiveStrand({ agentEl, strandEl, emptyEl, filesEl, counterEl, prevButton, nextButton, filterButtons, doc, win,
  fileMenu, onOpenAgent, onRaw }) {
  let view = null;
  let items = [];
  const byId = new Map();
  let cursor = createHitCursor([]);
  const occByItem = new Map();
  let hitIds = new Set();
  const open = new Set();
  const openGroups = new Set();
  const raw = new Map();
  const rawOpen = new Set();
  const rawNodes = new Map();
  const focusAt = new Map();
  /** Fenster je Feld nach „davor“/„weiter“ und das gezeigte (shown). */
  const spans = new Map();
  const shown = new Map();
  const nodes = new Map();
  const groups = new Map();
  const groupOf = new Map();
  const marks = new Map();
  const itemMarks = new Map();
  const fileRows = new Map();
  const fileCycle = new Map();
  let filter = 'all';
  let ctx = { main: false, caller: null };
  let activeItem = null;
  let selectedId = null;

  // ---------- Markierungen ----------

  function rangesFor(id, field, offset = 0, end = Infinity) {
    const list = occByItem.get(id) ?? [];
    return list.filter(o => o.field === field && o.at !== null && o.at >= offset && o.at < end)
      .map(o => ({ at: o.at - offset, length: o.length, occ: o.index }));
  }

  /** Hängt text an container, die Bereiche als <mark> (aktuelle Fundstelle mit ar-mark--active). */
  function appendMarked(container, id, text, ranges) {
    const current = cursor.current();
    for (const s of rangeSegments(text, ranges)) {
      if (s.occ === null) {
        if (s.text !== '') container.append(doc.createTextNode(s.text));
        continue;
      }
      const mark = el('mark', { className: s.occ === current ? 'ar-mark ar-mark--active' : 'ar-mark', dataset: { occ: String(s.occ) }, text: s.text });
      marks.set(s.occ, mark);
      (itemMarks.get(id) ?? itemMarks.set(id, []).get(id)).push(s.occ);
      container.append(mark);
    }
  }

  function dropMarks(id) {
    for (const index of itemMarks.get(id) ?? []) marks.delete(index);
    itemMarks.delete(id);
  }

  // ---------- Einträge ----------

  function nodeOf(item) {
    let node = nodes.get(item.id);
    if (node) return node;
    const v = itemView(item, ctx);
    const cls = ['ar-item', `ar-item--${v.kind}`];
    if (v.muted) cls.push('ar-item--muted');
    if (v.error) cls.push('ar-item--error');
    const id = item.id;
    // Umschalter einmal je Eintrag; neu gezeichnet wird nur info daneben, sonst fiele der Fokus nach Enter auf body.
    const toggleButton = el('button', { className: 'ar-item__toggle', attrs: { type: 'button' } });
    // Der Klick am Umschalter: setIcon tauscht das Symbol aus, das Ziel des Klicks hängt danach nicht mehr am Knopf (closest findet ihn
    // nicht) – deshalb merkt sich der Knopf sein Ereignis, sonst schaltete die Kopfzeile gleich zurück.
    let pressed = null;
    onPress(toggleButton, ev => { pressed = ev; toggle(id); });
    const info = el('span', { className: 'ar-item__info' });
    const head = el('div', { className: 'ar-item__head' }, toggleButton, info);
    const body = el('div', { className: 'ar-item__body' });
    body.hidden = true;
    // Workflow-Lauf der Hauptsitzung mit Phasen und Agenten als Links, immer sichtbar unter dem Kopf.
    const run = v.kind === 'workflow' ? runView(item.run) : null;
    const li = el('li', { className: cls.join(' '), dataset: { item: String(item.id) } }, head,
      run && run.phases.length > 0 ? runBlock(run) : null, body);
    head.addEventListener('click', ev => {
      if (ev === pressed) return;
      const target = ev.target;
      if (target && typeof target.closest === 'function' && target.closest('button')) return; // Knöpfe bedienen sich selbst
      const sel = win && typeof win.getSelection === 'function' ? win.getSelection() : null;
      if (sel && sel.isCollapsed === false) return; // Text markiert: nicht klappen
      toggle(id);
    });
    node = { li, head, info, body, toggleButton };
    nodes.set(id, node);
    return node;
  }

  /** Phasen eines Workflow-Laufs (ohne Titel nur die Agenten), Agenten als Links wie in der Familie (Alt+← zurück). */
  function runBlock(run) {
    const list = el('ul', { className: 'ar-run', attrs: { 'aria-label': T.runLabel({ name: run.name ? run.name : '' }) } });
    for (const phase of run.phases) {
      const parts = [];
      phase.agents.forEach((a, i) => {
        if (i > 0) parts.push(doc.createTextNode(' · '));
        parts.push(link(a.key, a.name));
      });
      list.append(el('li', { className: 'ar-run__phase' },
        phase.title ? el('span', { className: 'ar-run__title', text: `${phase.title}: ` }) : null, ...parts));
    }
    return list;
  }

  function toggle(id) {
    if (open.has(id)) open.delete(id); else open.add(id);
    renderItem(id);
  }

  function headSegments(container, item, v) {
    for (const s of v.head) {
      if (s.text !== undefined) container.append(doc.createTextNode(s.text));
      else if (s.field) appendMarked(container, item.id, fieldText(item, s.field), rangesFor(item.id, s.field));
      else if (s.counterpart !== undefined) {
        if (s.key) {
          const key = s.key;
          const link = el('button', { className: 'ar-link', attrs: { type: 'button', title: T.openLink }, dataset: { key }, text: s.counterpart });
          onPress(link, ev => onOpenAgent(key, ev));
          container.append(link);
        } else {
          container.append(el('span', { className: 'ar-item__who', text: s.counterpart }));
        }
      }
    }
  }

  /**
   * Fenster eines Felds über WINDOW_LINES Zeilen: zuerst um die gemerkte bzw. erste Fundstelle (ohne Fundstelle
   * der Anfang); „davor“ und „weiter“ verschieben danach nur je eine Grenze (spans). shown merkt das gezeigte Fenster.
   */
  function windowOf(item, field, text) {
    const key = `${item.id}:${field}`;
    const span = spans.get(key);
    let w;
    if (span) {
      w = lineWindow(text, span.first, span.last);
    } else {
      const first = (occByItem.get(item.id) ?? []).find(o => o.field === field && o.at !== null);
      const center = focusAt.has(key) ? focusAt.get(key) : first ? first.at : null;
      w = outputWindow(text, center === null ? null : { at: center }, WINDOW_LINES);
    }
    shown.set(key, { first: w.firstLine, last: w.lastLine, total: w.totalLines });
    return w;
  }

  const hint = text => el('div', { className: 'ar-window-hint', text });

  /**
   * „davor“ (dir < 0) bzw. „weiter“ (dir > 0): WINDOW_LINES Zeilen mehr nur nach oben bzw. unten. Der bisherige Inhalt
   * bleibt im Bild stehen (Bildlauf um die Verschiebung seines Rands), danach bekommt der Knopf den Fokus und wird mit
   * dem kleinsten Bildlauf sichtbar gehalten (fehlt er – Anfang bzw. Ende erreicht –, der andere bzw. „▸/▾“).
   */
  function extend(id, field, dir) {
    const key = `${id}:${field}`;
    const cur = shown.get(key);
    if (!cur) return;
    const contentOf = () => nodes.get(id)?.body.querySelector(`[data-window="${field}"]`) ?? null;
    const old = contentOf();
    const before = old && typeof old.getBoundingClientRect === 'function' ? old.getBoundingClientRect() : null;
    spans.set(key, dir < 0 ? { first: Math.max(0, cur.first - WINDOW_LINES), last: cur.last }
      : { first: cur.first, last: Math.min(cur.total, cur.last + WINDOW_LINES) });
    renderItem(id);
    const now = contentOf();
    if (before && now) {
      const r = now.getBoundingClientRect();
      const delta = dir < 0 ? r.bottom - before.bottom : r.top - before.top;
      if (Number.isFinite(delta) && delta !== 0) strandEl.scrollTop += delta;
    }
    const body = nodes.get(id)?.body;
    const own = dir < 0 ? `[data-less="${field}"]` : `[data-more="${field}"]`;
    const other = dir < 0 ? `[data-more="${field}"]` : `[data-less="${field}"]`;
    const again = body?.querySelector(own) ?? body?.querySelector(other) ?? nodes.get(id)?.toggleButton;
    if (again && typeof again.focus === 'function') {
      again.focus({ preventScroll: true });
      scrollWithin(strandEl, again, { block: 'nearest' });
    }
  }

  function windowButton(id, field, dir, count) {
    const step = Math.min(WINDOW_LINES, count);
    const b = el('button', { className: dir < 0 ? 'ar-window-less ar-link' : 'ar-window-more ar-link', attrs: { type: 'button' },
      dataset: dir < 0 ? { less: field } : { more: field },
      text: dir < 0 ? T.buttonBefore({ n: step }) : T.buttonAfter({ n: step }) });
    onPress(b, () => extend(id, field, dir));
    return b;
  }

  /** „… n Zeilen davor“ und „davor (‹k› Zeilen)“ über dem Inhalt. */
  function appendBefore(container, item, field, before) {
    if (before <= 0) return;
    container.append(hint(T.hintBefore({ n: before })), windowButton(item.id, field, -1, before));
  }

  /** „… n Zeilen danach“ und „weiter (‹k› Zeilen)“ unter dem Inhalt. */
  function appendAfter(container, item, field, after) {
    if (after <= 0) return;
    container.append(hint(T.hintAfter({ n: after })), windowButton(item.id, field, 1, after));
  }

  /** Feld mit Fenster: höchstens WINDOW_LINES Zeilen um die Fundstelle, erweiterbar mit „davor“ und „weiter“. */
  function windowedField(container, item, field, pre) {
    const text = fieldText(item, field);
    let lines = 1;
    for (let i = text.indexOf('\n'); i >= 0 && lines <= WINDOW_LINES; i = text.indexOf('\n', i + 1)) lines++;
    if (lines <= WINDOW_LINES) {
      appendMarked(pre, item.id, text, rangesFor(item.id, field));
      container.append(pre);
      return;
    }
    const w = windowOf(item, field, text);
    appendBefore(container, item, field, w.before);
    pre.dataset.window = field;
    appendMarked(pre, item.id, text.slice(w.start, w.end), rangesFor(item.id, field, w.start, w.end));
    container.append(pre);
    appendAfter(container, item, field, w.after);
  }

  /** Diff mit demselben Fenster wie lange Felder. */
  function diffField(container, item) {
    const lines = Array.isArray(item.diff) ? item.diff : [];
    const texts = lines.map(line => (line && typeof line.text === 'string' ? line.text : ''));
    const starts = [];
    let pos = 0;
    for (const t of texts) {
      starts.push(pos);
      pos += t.length + 1;
    }
    const w = lines.length > WINDOW_LINES ? windowOf(item, 'diff', texts.join('\n')) : null;
    const firstLine = w ? w.firstLine : 0;
    const lastLine = w ? w.lastLine : lines.length;
    if (w) appendBefore(container, item, 'diff', w.before);
    const box = el('div', { className: 'ar-diff', dataset: { window: 'diff' } });
    for (let i = firstLine; i < lastLine; i++) {
      const line = lines[i];
      const view = diffLineView(line);
      const prefix = line && (line.op === '+' || line.op === '-' || line.op === ' ') ? line.op : '';
      const row = el('div', { className: `ar-diff__line ar-diff__line--${view.cls}` });
      if (prefix) row.append(el('span', { className: 'ar-diff__op', attrs: { 'aria-hidden': 'true' }, text: prefix }));
      appendMarked(row, item.id, texts[i], rangesFor(item.id, 'diff', starts[i], starts[i] + texts[i].length + 1));
      box.append(row);
    }
    container.append(box);
    if (w) appendAfter(container, item, 'diff', w.after);
  }

  /** Abschnitt „Rohdaten“ eines Eintrags: einmal gebaut, beim Neuzeichnen des Körpers wieder eingehängt. */
  function rawSection(item) {
    const id = item.id;
    let section = rawNodes.get(id);
    if (!section) {
      const button = el('button', { className: 'ar-raw__button ar-link', attrs: { type: 'button', 'aria-expanded': 'false' } });
      const pre = el('pre', { className: 'ar-raw__lines' });
      pre.hidden = true;
      section = { box: el('div', { className: 'ar-raw' }, button, pre), button, pre };
      rawNodes.set(id, section);
      onPress(button, () => {
        if (rawOpen.has(id)) {
          rawOpen.delete(id);
        } else {
          rawOpen.add(id);
          // ein gemerkter Fehler („bitte erneut …“) wird beim nächsten Aufklappen neu geholt.
          if (!raw.has(id) || raw.get(id).error) {
            raw.delete(id);
            onRaw(id);
          }
        }
        drawRaw(id);
      });
    }
    drawRaw(id);
    return section.box;
  }

  function drawRaw(id) {
    const section = rawNodes.get(id);
    if (!section) return;
    const visible = rawOpen.has(id);
    setAttr(section.button, 'aria-expanded', String(visible));
    setText(section.button, visible ? T.rawHide : T.rawShow);
    if (visible) {
      const data = raw.get(id);
      setText(section.pre, !data ? RAW_LOADING : data.error ? data.error : data.lines.join('\n'));
    }
    setHidden(section.pre, !visible);
  }

  /** Zahl der Fundstellen eines eingeklappten Eintrags aus den schon vorhandenen Bereichen; sonst null. */
  function hitCount(id) {
    const n = (occByItem.get(id) ?? []).length;
    if (n === 0) return null;
    return el('span', { className: 'ar-item__hits', text: archiveTexts.hits.count({ n }) });
  }

  /**
   * Vorschau eines eingeklappten Eintrags; die Wortlaute der Fundstellen darin sind als ar-item__hit gezeichnet.
   * Das sind keine <mark> und keine Fundstellen: Zähler, Reihenfolge und F3 kennen sie nicht.
   */
  function previewView(item, preview) {
    const span = el('span', { className: 'ar-item__preview' });
    const words = new Set();
    const texts = new Map();   // fieldText setzt „diff“ je Aufruf neu zusammen; je Feld nur einmal (sonst Sekunden bei vielen Fundstellen)
    for (const o of occByItem.get(item.id) ?? []) {
      if (o.at === null || o.length <= 0) continue;
      let text = texts.get(o.field);
      if (text === undefined) { text = fieldText(item, o.field); texts.set(o.field, text); }
      const w = text.slice(o.at, o.at + o.length).toLowerCase();
      if (w !== '') words.add(w);
    }
    const lower = preview.toLowerCase();
    // Ändert die Kleinschreibung die Länge (z. B. „İ“), passten die Stellen nicht mehr zur Vorschau: dann ohne Marken.
    if (words.size === 0 || lower.length !== preview.length) { span.textContent = preview; return span; }
    const found = [];
    for (const w of words) {
      for (let at = lower.indexOf(w); at !== -1; at = lower.indexOf(w, at + w.length)) found.push({ at, end: at + w.length });
    }
    found.sort((a, b) => a.at - b.at || b.end - a.end);
    let pos = 0;
    for (const f of found) {
      if (f.at < pos) continue;
      if (f.at > pos) span.append(doc.createTextNode(preview.slice(pos, f.at)));
      span.append(el('span', { className: 'ar-item__hit', text: preview.slice(f.at, f.end) }));
      pos = f.end;
    }
    if (pos < preview.length) span.append(doc.createTextNode(preview.slice(pos)));
    return span;
  }

  function renderItem(id) {
    const item = byId.get(id);
    if (!item) return;
    const node = nodeOf(item);
    dropMarks(id);
    const v = itemView(item, ctx);
    const isOpen = open.has(id);
    setAttr(node.toggleButton, 'aria-expanded', String(isOpen));
    setAttr(node.toggleButton, 'aria-label', isOpen ? T.collapse : T.expand);
    setIcon(node.toggleButton, isOpen ? 'chevronDown' : 'chevronRight', { size: 'small' });
    const label = el('span', { className: 'ar-item__label' });
    headSegments(label, item, v);
    // Symbol und Wort der Art: das Wort ist ein eigener Span, kein Feld – Fundstellen, Zähler und F3 kennen es nicht.
    let symbol = null;
    if (v.icon) {
      symbol = el('span', { className: 'ar-item__symbol' });
      setIcon(symbol, v.icon, { size: 'small' });
    }
    fill(node.info,
      v.time ? el('span', { className: 'ar-item__time', text: v.time }) : null,
      symbol,
      v.word ? el('span', { className: 'ar-item__kind', text: v.word }) : null,
      label,
      !isOpen ? hitCount(id) : null,
      !isOpen && v.preview ? previewView(item, v.preview) : null);
    if (selectedId === id) node.li.dataset.selected = 'true';
    else if (node.li.dataset.selected !== undefined) delete node.li.dataset.selected;
    if (!isOpen) {
      if (node.body.childNodes.length > 0) node.body.replaceChildren();
      setHidden(node.body, true);
      return;
    }
    const parts = [];
    for (const field of v.body) {
      const box = el('div', { className: `ar-field ar-field--${field}` });
      const labelText = item.kind === 'toolOutput' && field === 'output' ? T.outputLabel : FIELD_LABELS[field];
      if (labelText) box.append(el('span', { className: 'ar-field__label', text: labelText }));
      if (field === 'diff') diffField(box, item);
      else if (field === 'path') appendMarked(box.appendChild(el('span', { className: 'ar-field__path' })), id, fieldText(item, 'path'), rangesFor(id, 'path'));
      else windowedField(box, item, field, el(field === 'text' ? 'div' : 'pre', { className: field === 'text' ? 'ar-field__text' : 'ar-field__pre' }));
      parts.push(box);
    }
    parts.push(rawSection(item));
    node.body.replaceChildren(...parts);
    setHidden(node.body, false);
  }

  // ---------- Strang ----------

  function groupNode(entry) {
    let g = groups.get(entry.id);
    if (!g) {
      const toggleButton = el('button', { className: 'ar-group__toggle', attrs: { type: 'button', 'aria-expanded': 'false' } });
      const labelEl = el('span', { className: 'ar-group__label' });
      // Symbol und Wort einmal je Gruppe; drawGroup tauscht nur das Symbol, der Knopf bleibt derselbe Knoten (Fokus).
      const iconEl = el('span', { className: 'ar-group__icon' });
      toggleButton.append(iconEl, labelEl);
      const itemsEl = el('ol', { className: 'ar-group__items' });
      itemsEl.hidden = true;
      const li = el('li', { className: 'ar-group', dataset: { group: entry.id } }, el('div', { className: 'ar-group__head' }, toggleButton), itemsEl);
      g = { li, toggleButton, labelEl, iconEl, itemsEl };
      const id = entry.id;
      onPress(toggleButton, () => {
        if (openGroups.has(id)) openGroups.delete(id); else openGroups.add(id);
        drawGroup(id);
      });
      groups.set(id, g);
    }
    g.items = entry.items;
    return g;
  }

  function drawGroup(id) {
    const g = groups.get(id);
    if (!g) return;
    const isOpen = openGroups.has(id);
    setAttr(g.toggleButton, 'aria-expanded', String(isOpen));
    setText(g.labelEl, groupLabel(g.items));
    setIcon(g.iconEl, isOpen ? 'chevronDown' : 'chevronRight', { size: 'small' });
    setHidden(g.itemsEl, !isOpen);
  }

  function renderStrand() {
    const entries = strandEntries(visibleItems(items, filter, hitIds));
    groupOf.clear();
    const top = [];
    for (const entry of entries) {
      if (entry.type === 'group') {
        const g = groupNode(entry);
        for (const item of entry.items) groupOf.set(item.id, entry.id);
        g.itemsEl.replaceChildren(...entry.items.map(item => nodeOf(item).li));
        drawGroup(entry.id);
        top.push(g.li);
      } else {
        top.push(nodeOf(entry.item).li);
      }
    }
    strandEl.replaceChildren(...top);
  }

  function updateCounter() {
    setText(counterEl, cursor.label());
    for (const b of [prevButton, nextButton]) if (b) b.disabled = cursor.count === 0;
  }

  function jumpTo(t) {
    if (!t) return;
    const item = byId.get(t.item);
    if (!item) return;
    const before = activeItem;
    activeItem = t.item;
    const gid = groupOf.get(t.item);
    if (gid && !openGroups.has(gid)) {
      openGroups.add(gid);
      drawGroup(gid);
    }
    const v = itemView(item, ctx);
    if (!v.head.some(s => s.field && s.field === t.field)) open.add(t.item);
    if (t.field && t.at !== null) {
      focusAt.set(`${t.item}:${t.field}`, t.at);
      spans.delete(`${t.item}:${t.field}`); // ein Sprung zeigt wieder das Fenster um die Stelle
    }
    if (before !== null && before !== t.item) renderItem(before);
    renderItem(t.item);
    updateCounter();
    const target = marks.get(t.index) ?? nodes.get(t.item)?.li ?? null;
    scrollWithin(strandEl, target, { block: 'center' });
  }

  // ---------- Kopf (5.4) ----------

  function link(key, text, cls = 'ar-link') {
    const button = el('button', { className: cls, attrs: { type: 'button' }, dataset: { key }, text });
    onPress(button, ev => onOpenAgent(key, ev));
    return button;
  }

  function renderHead(h) {
    if (!h) {
      agentEl.replaceChildren();
      return;
    }
    const family = el('nav', { className: 'ar-family', attrs: { 'aria-label': T.familyLabel } });
    h.family.forEach((f, i) => {
      if (i > 0) family.append(el('span', { className: 'ar-family__sep', attrs: { 'aria-hidden': 'true' }, text: ' › ' }));
      family.append(f.current ? el('span', { className: 'ar-family__current', attrs: { 'aria-current': 'page' }, text: f.name }) : link(f.key, f.name));
    });
    const childrenEl = el('div', { className: 'ar-children' });
    childrenEl.hidden = true;
    if (h.children.length > 0) {
      const toggleButton = el('button', { className: 'ar-link ar-family__children', attrs: { type: 'button', 'aria-expanded': 'false' }, text: h.childrenLabel });
      onPress(toggleButton, () => {
        const show = childrenEl.hidden;
        setHidden(childrenEl, !show);
        setAttr(toggleButton, 'aria-expanded', String(show));
      });
      family.append(el('span', { className: 'ar-family__sep', attrs: { 'aria-hidden': 'true' }, text: ' › ' }), toggleButton);
      for (const c of h.children) childrenEl.append(link(c.key, c.name));
    }
    const meta = el('p', { className: 'ar-agent__meta' });
    const add = (...nodesToAdd) => {
      if (meta.childNodes.length > 0) meta.append(doc.createTextNode(' · '));
      meta.append(...nodesToAdd);
    };
    const stateIcon = el('span', { className: 'ar-state__icon' });
    setIcon(stateIcon, h.state.icon, { size: 'small' });
    add(el('span', { className: `ar-state ar-state--${h.state.cls}` }, stateIcon, el('span', { className: 'ar-state__word', text: h.state.text })));
    add(doc.createTextNode(h.role));
    if (h.startedBy) add(doc.createTextNode(T.startedBy), h.startedBy.key ? link(h.startedBy.key, h.startedBy.name) : doc.createTextNode(h.startedBy.name));
    if (h.group) add(doc.createTextNode(h.group));
    if (h.period) add(doc.createTextNode(h.period));
    if (h.model) add(doc.createTextNode(h.model));
    if (h.project) add(doc.createTextNode(T.project({ name: h.project })));
    if (h.branch) add(doc.createTextNode(T.branch({ name: h.branch })));
    if (h.older) add(doc.createTextNode(archiveTexts.list.olderVersion));
    fill(agentEl, family, childrenEl,
      el('div', { className: 'ar-agent__title' }, el('h2', { className: 'ar-agent__name', text: h.name }),
        h.type ? el('span', { className: 'ar-agent__type', text: h.type }) : null),
      h.description ? el('p', { className: 'ar-agent__desc', text: h.description }) : null,
      meta);
  }

  // ---------- Dateien (5.5) ----------

  function selectItem(id) {
    const item = byId.get(id);
    if (!item) return;
    const old = selectedId;
    selectedId = id;
    if (!visibleItems([item], filter, hitIds).length) setFilter('all');
    const gid = groupOf.get(id);
    if (gid && !openGroups.has(gid)) {
      openGroups.add(gid);
      drawGroup(gid);
    }
    open.add(id);
    if (old !== null && old !== id) renderItem(old);
    renderItem(id);
    scrollWithin(strandEl, nodes.get(id)?.li ?? null, { block: 'center' });
  }

  function renderFiles(files) {
    fileRows.clear();
    fileCycle.clear();
    const list = (Array.isArray(files) ? files : []).filter(f => f && typeof f.path === 'string' && f.path !== '');
    if (list.length === 0) {
      filesEl.replaceChildren(el('h2', { className: 'ar-files__title', text: T.filesTitle }), el('p', { className: 'ar-files__empty', text: T.noFiles }));
      return;
    }
    const row = f => {
      const cut = Math.max(f.path.lastIndexOf('\\'), f.path.lastIndexOf('/'));
      const name = cut >= 0 ? f.path.slice(cut + 1) : f.path;
      const dir = cut >= 0 ? f.path.slice(0, cut + 1) : '';
      const changes = Array.isArray(f.changeItems) ? f.changeItems.filter(Number.isInteger) : [];
      const button = el('button', { className: 'ar-file__button', attrs: { type: 'button', title: f.path } },
        el('span', { className: 'ar-file__name', text: name }),
        dir ? el('span', { className: 'ar-file__dir', text: dir }) : null,
        f.onlyRead ? null : el('span', { className: 'ar-file__stats', text: `+${f.added ?? 0} −${f.removed ?? 0}` }),
        changes.length > 1 ? el('span', { className: 'ar-file__times', text: `${changes.length} ×` }) : null);
      const li = el('li', { className: 'ar-file', dataset: { path: f.path } }, button);
      const firstLine = changes.length > 0 ? byId.get(changes[0])?.line : null;
      fileRows.set(f.path, { list: 'workfiles', path: f.path, line: Number.isInteger(firstLine) && firstLine >= 1 ? firstLine : 1 });
      const path = f.path;
      onPress(button, () => {
        if (changes.length === 0) return;
        const next = ((fileCycle.get(path) ?? -1) + 1) % changes.length;
        fileCycle.set(path, next);
        selectItem(changes[next]);
      });
      return li;
    };
    const changed = list.filter(f => !f.onlyRead);
    const read = list.filter(f => f.onlyRead);
    fill(filesEl, el('h2', { className: 'ar-files__title', text: T.filesTitle }),
      changed.length > 0 ? el('ul', { className: 'ar-files__list' }, ...changed.map(row)) : null,
      read.length > 0 ? el('h3', { className: 'ar-files__heading', text: T.readHeading }) : null,
      read.length > 0 ? el('ul', { className: 'ar-files__list ar-files__list--read' }, ...read.map(row)) : null);
  }

  attachListMenu(filesEl, {
    doc,
    find: target => {
      const li = target && typeof target.closest === 'function' ? target.closest('.ar-file') : null;
      const row = li ? fileRows.get(li.dataset.path) : null;
      return row ? { row, anchor: li } : null;
    },
    show: (found, place) => fileMenu.show(found.row, Object.assign({}, place, { anchor: found.anchor })),
  });

  // ---------- Filter ----------

  function setFilter(id) {
    filter = typeof id === 'string' ? id : 'all';
    syncRadios(filterButtons, filterButtons.findIndex(b => b.dataset.filter === filter));
    if (view) renderStrand();
  }

  // Filter als Segment: Radios mit rollendem tabindex; Pfeile, Pos1 und Ende wählen und setzen den Fokus auf denselben Knopf.
  bindRadioKeys(filterButtons, at => setFilter(filterButtons[at].dataset.filter));
  for (const b of filterButtons) {
    const id = b.dataset.filter;
    onPress(b, () => setFilter(id));
  }

  // ---------- Schnittstelle ----------

  function clear(text = EMPTY_TEXT) {
    view = null;
    items = [];
    byId.clear();
    cursor = createHitCursor([]);
    occByItem.clear();
    hitIds = new Set();
    for (const set of [open, openGroups, rawOpen]) set.clear();
    for (const map of [raw, rawNodes, focusAt, spans, shown, nodes, groups, groupOf, marks, itemMarks, fileRows, fileCycle]) map.clear();
    activeItem = null;
    selectedId = null;
    strandEl.replaceChildren();
    setHidden(strandEl, true);
    setText(emptyEl, text);
    setHidden(emptyEl, false);
    agentEl.replaceChildren();
    filesEl.replaceChildren();
    updateCounter();
  }

  function show(message) {
    if (!message || !message.agent || !Array.isArray(message.items)) {
      clear(message && typeof message.error === 'string' && message.error !== '' ? message.error : T.openFailed);
      return;
    }
    clear();
    view = message;
    items = message.items.filter(i => i && Number.isInteger(i.id));
    for (const item of items) byId.set(item.id, item);
    const h = headView(message);
    ctx = { main: message.agent.role === 'main', caller: h && h.startedBy && h.startedBy.key ? h.startedBy.name : null };
    cursor = createHitCursor(message.occurrences);
    for (const o of cursor.list()) (occByItem.get(o.item) ?? occByItem.set(o.item, []).get(o.item)).push(o);
    hitIds = new Set(occByItem.keys());
    for (const item of items) if (!itemView(item, ctx).collapsed) open.add(item.id);
    renderHead(h);
    renderFiles(message.files);
    renderStrand();
    for (const item of items) renderItem(item.id);
    setHidden(emptyEl, true);
    setHidden(strandEl, false);
    updateCounter();
    if (cursor.count > 0) jumpTo(cursor.go(0));
  }

  function textSelected() {
    const sel = win && typeof win.getSelection === 'function' ? win.getSelection() : null;
    if (!sel || sel.isCollapsed !== false || !(sel.rangeCount > 0) || !sel.anchorNode) return false;
    return strandEl.contains(sel.anchorNode);
  }

  return {
    show,
    clear,
    loading() {
      if (view) return;
      setText(emptyEl, LOADING_TEXT);
      setHidden(emptyEl, false);
    },
    key: () => (view && view.agent ? view.agent.key : null),
    count: () => cursor.count,
    label: () => cursor.label(),
    next() {
      jumpTo(cursor.next());
    },
    prev() {
      jumpTo(cursor.prev());
    },
    setFilter,
    rawResult(message) {
      if (!view || !message || message.key !== view.agent.key || !Number.isInteger(message.item) || !byId.has(message.item)) return;
      const lines = Array.isArray(message.lines) ? message.lines.map(l => (typeof l === 'string' ? l : String(l))) : [];
      raw.set(message.item, { lines, error: typeof message.error === 'string' && message.error !== '' ? message.error : null });
      drawRaw(message.item);
    },
    hasSelection: () => selectedId !== null || textSelected(),
    clearSelection() {
      if (selectedId !== null) {
        const id = selectedId;
        selectedId = null;
        renderItem(id);
        return true;
      }
      if (textSelected()) {
        win.getSelection().removeAllRanges();
        return true;
      }
      return false;
    },
  };
}
