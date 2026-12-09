// central-stats-view.js – Zeichnen des Bereichs „Statistik“ der Zentrale: Chips des Kopfs, Quellen- und Zählzeile, Leisten,
//                         Sprungleiste, leere Zustände und die Abschnitte (Überblick mit Kennzahlen, Token nach Art, Kästen und Lesehilfe;
//                         genaue und geschätzte Ranglisten; Kreuztabelle Modell × Effort; „So zählt die Statistik“)
// Zweck: baut aus dem Modell von statsView Knoten nach festen Vorlagen; central-stats.js verdrahtet sie
//        mit dem festen Gerüst in central.html (#central-panel-stats). Gerechnet wird hier nichts: Anteile, Summen, Reihenfolge und Wortlaut
//        kommen aus den reinen Regeln, hier nur Zahlenformen (statTokens, statInt, statPercent) und die Folge der Zellen.
// Stand: 2026-12-01

import { dropAttr, el, onPress, placeInOrder, setAttr, setClass, setHidden, setText } from './dom.js';
import { STATS_ICONS, STATS_TEXTS, statInt, statPercent, statTokens, statTokensSpoken } from './central-stats-format.js';
import { artChanged, artIcon } from './central-artifacts-view.js';
import { ICONS } from './icons.js';

const T = STATS_TEXTS;
const I = STATS_ICONS;
const DASH = '–';
/** Abstand der Überschrift unter der Sprungleiste nach dem Sprung (4.6). */
const JUMP_GAP = 12;

/** Unsichtbare Überschriften der Ranglisten (4.8: „Projekte nach Verbrauch, die ersten 10 von 23“); der Wortlaut steht in STATS_TEXTS.captions. */
const CAPTIONS = T.captions;
const captionOf = (list, shown, total) => (shown < total ? T.captionFirst(CAPTIONS[list], shown, total) : CAPTIONS[list]);

/** Symbole der Abschnitte (4.16). */
export const STATS_SECTION_ICONS = Object.freeze({ overview: I.area, hints: ICONS.flag, projects: I.folder, sessions: I.session, models: I.models, agents: I.agents,
  skills: I.skills, tools: I.tools, mcp: I.mcp, files: I.files });

// icon und changed (mit ihrer Signatur-Tabelle) wortgleich aus central-artifacts-view.js.
const icon = artIcon;
const changed = artChanged;

/** Kinder genau in dieser Folge: Fremde werden entfernt, verschoben wird nur, was nicht an seiner Stelle steht. */
function setChildren(parent, nodes) {
  const wanted = new Set(nodes);
  for (const child of Array.from(parent.children ?? [])) if (!wanted.has(child)) child.remove();
  placeInOrder(parent, nodes);
}

export { setChildren as statsSetChildren }; // wortgleich für „Hinweise“ (central-stats-hints.js)

/** „≈“ für das Auge, „ungefähr “ für Bildschirmleser (4.15, Annahme: Sprachausgaben lesen „≈“ verschieden). */
const approx = () => [el('span', { className: 'wb-stat__approx', attrs: { 'aria-hidden': 'true' }, text: T.approx }),
  el('span', { className: 'visually-hidden', text: T.approxSpoken })];
/** Token kurz für das Auge, ausgeschrieben für Bildschirmleser (4.15). */
const tokenNodes = n => [el('span', { attrs: { 'aria-hidden': 'true' }, text: statTokens(n) }), el('span', { className: 'visually-hidden', text: statTokensSpoken(n) })];
/** Beschriftung einer Zahl in der schmalen Tabelle (sichtbar nur dort, aria-hidden: der Spaltenkopf trägt sie). */
const lab = text => el('span', { className: 'wb-stattab__lab', attrs: { 'aria-hidden': 'true' }, text });
const muted = (text, title = null) => el('span', { className: 'wb-stattab__muted', attrs: title ? { title } : {}, text });
/** Marke hinter dem Namen (gestrichelt, caption; nie Farbe allein). */
const mark = (text, code = null, title = null) => el('span', { className: 'wb-stattab__mark', attrs: title ? { title } : {} }, code ? icon(code) : null, text);

/** Ziel des Bildlaufs der Sprungleiste (rein, Vertrag im Kopf). */
export function statsJumpTop({ current = 0, viewTop = 0, headingTop = 0, navHeight = 0, max = 0 } = {}) {
  const f = v => (Number.isFinite(v) ? v : 0);
  const target = Math.round(f(current) + f(headingTop) - f(viewTop) - f(navHeight) - JUMP_GAP);
  return Math.min(Math.max(0, target), Math.max(0, f(max)));
}

// ---------- Kopf (4.2, 4.3, 4.5) ----------

function chip(code, text, extra = '', title = text, mono = false) {
  return el('span', { className: `wb-chip${extra}`, attrs: { title } }, code ? icon(code) : null,
    el('span', { className: mono ? 'wb-chip__text wb-mono' : 'wb-chip__text', text }));
}

/** Chips des Kopfs: Umfang (4.2), Zeitraum (4.3), „vorläufig“ beim ersten Zählen. */
export function drawStatsChips(node, { scope = null, period = 'all', provisional = false } = {}) {
  const s = scope && typeof scope === 'object' ? scope : { kind: 'all', sessionIds: [] };
  if (!changed(node, JSON.stringify([s, period, provisional]))) return;
  const chips = [];
  const name = s.name ?? '';
  const project = () => chip(I.folder, name, ' wb-statarea__projchip', s.path ? `${name} – ${s.path}` : name);
  if (s.kind === 'all') chips.push(chip(I.all, T.allProjects));
  else if (s.kind === 'folder') {
    chips.push(project());
    if (s.path) chips.push(chip(null, s.path, ' wb-statarea__path', s.path, true));
  } else if (s.kind === 'session' || s.kind === 'attached') {
    const id = Array.isArray(s.sessionIds) && s.sessionIds.length > 0 ? s.sessionIds[0] : '';
    chips.push(chip(I.session, s.title ? T.sessionChip(s.title) : T.unknownSession(id), ' wb-statarea__sesschip'));
    if (s.name) chips.push(project());
  } else if (s.kind === 'side') chips.push(chip(I.side, T.sideChip(s.count)));
  else chips.push(chip(I.folder, T.unknownFolder));
  chips.push(chip(null, T.periodChip(period), ' wb-statarea__period'));
  if (provisional) chips.push(chip(null, T.provisional, ' wb-statarea__prov', T.provisionalTitle));
  node.replaceChildren(...chips);
}

/** Quellenzeile (4.5; kein Live-Bereich). */
export function drawStatsSource(node, text) {
  setText(node, text);
}

/** Zählzeile mit Balken „Zählen“ (4.5): ohne Stand verborgen und ohne alten Text; der Balken rückt ohne Übergang vor. */
export function drawStatsReading(parts, view) {
  if (!parts || !parts.box) return;
  setHidden(parts.box, !view);
  if (!view) {
    setText(parts.text, '');
    if (parts.bar) dropAttr(parts.bar, 'aria-valuenow');
    if (parts.fill && parts.fill.style.getPropertyValue('--wb-pct') !== '') parts.fill.style.removeProperty('--wb-pct');
    return;
  }
  setText(parts.text, view.text);
  if (parts.bar) setAttr(parts.bar, 'aria-valuenow', String(view.percent));
  if (parts.fill && parts.fill.style.getPropertyValue('--wb-pct') !== `${view.percent}%`) parts.fill.style.setProperty('--wb-pct', `${view.percent}%`);
}

const barCache = new WeakMap(); // Knoten der Leisten → { warn, info }: je Art einmal gebaut (role="status" meldet sich beim Erscheinen)

function noticeOf(kind) {
  const info = kind === 'info';
  return el('div', { className: info ? 'wb-statarea__notice wb-statarea__notice--info' : 'wb-statarea__notice', attrs: { role: 'status' } },
    icon(info ? I.info : I.warn),
    el('div', { className: 'wb-statarea__notice-body' },
      el('b', { className: 'wb-statarea__notice-title', text: info ? T.rebuiltTitle : T.failedTitle }), ' ',
      el('span', { className: 'wb-statarea__notice-text', text: info ? T.rebuiltText : T.failedText })));
}

/** Leisten (4.5): „ließ sich gerade nicht lesen“ (Warnung) und „zählt nach einem Update neu“ (Hinweis); weg mit dem nächsten Erfolg. */
export function drawStatsBars(node, { failed = false, rebuilt = false } = {}) {
  if (!changed(node, `${failed}|${rebuilt}`)) return;
  let cache = barCache.get(node);
  if (!cache) barCache.set(node, (cache = {}));
  const nodes = [];
  if (failed) nodes.push(cache.warn ?? (cache.warn = noticeOf('warn')));
  else cache.warn = null;
  if (rebuilt) nodes.push(cache.info ?? (cache.info = noticeOf('info')));
  else cache.info = null;
  setChildren(node, nodes);
}

// ---------- Sprungleiste ----------

/** Sprungleiste: je Abschnitt ein Knopf (Symbol 14 px und Wort), ein Tab-Halt; gebaut nur bei anderen Abschnitten. */
export function drawStatsJump(nav, sections, stop) {
  const list = Array.isArray(sections) ? sections : [];
  if (changed(nav, JSON.stringify(list.map(s => s.key)))) {
    nav.replaceChildren(...list.map(s => el('button', { className: 'wb-statarea__go', attrs: { type: 'button', tabindex: '-1' }, dataset: { sec: s.key } },
      icon(s.icon), el('span', { className: 'wb-statarea__golabel', text: s.label }))));
  }
  for (const button of Array.from(nav.children ?? [])) setAttr(button, 'tabindex', button.dataset.sec === stop ? '0' : '-1');
}

// ---------- Leere Zustände (4.14) ----------

/** Leerer Zustand über die ganze Breite (mit Symbol 32 px) bzw. im Inhalt (ohne); Textknopf [data-act]; role="status" nach Bedarf. */
export function drawStatsEmpty(node, empty, { onAction = () => {} } = {}) {
  setHidden(node, !empty);
  if (!changed(node, JSON.stringify(empty ?? null))) return;
  if (empty && empty.status) setAttr(node, 'role', 'status');
  else dropAttr(node, 'role');
  if (!empty) {
    node.replaceChildren();
    return;
  }
  const parts = [];
  if (empty.icon) parts.push(icon(empty.icon, 'wb-icon wb-icon--large'));
  parts.push(el('h2', { className: 'wb-empty__title', text: empty.title }));
  if (empty.text) parts.push(el('p', { className: 'wb-empty__text', text: empty.text }));
  if (empty.action) {
    const button = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: empty.action.id }, text: empty.action.label });
    onPress(button, () => onAction(empty.action.id));
    parts.push(el('div', { className: 'wb-actions' }, button));
  }
  const cls = empty.place === 'wide' ? `wb-empty wb-statarea__wide${empty.kind === 'attached' ? ' wb-statarea__wide--attached' : ''}` : 'wb-empty wb-statarea__inbody';
  node.replaceChildren(el('div', { className: cls }, ...parts));
}

// ---------- Zellen ----------

const domKeyOf = key => (key === null || key === undefined ? 'p:' : String(key).split('\u0000').join('|'));
const contextText = (max, percent) => (max === null || max === undefined ? DASH
  : percent === null || percent === undefined ? statTokens(max) : `${statTokens(max)} · ${statPercent(percent)}`);

/** Anteil (4.8): Balken 56 × 6 (aria-hidden) und Zahl; geschätzt mit „≈“; ohne Gewicht die Marke „Gewicht unbekannt“. */
function shareNodes(m) {
  if (m.pending) return [];
  if (m.v === null) return [mark(T.marks.unknown, I.unknown)];
  const fill = el('i', {});
  fill.style.setProperty('--wb-pct', `${Math.round(Math.max(0, Math.min(100, m.v)) * 10) / 10}%`);
  setHidden(fill, !(m.v > 0));
  return [el('span', { className: 'wb-stattab__bar', attrs: { 'aria-hidden': 'true' } }, fill),
    el('span', { className: 'wb-stattab__num' }, ...(m.est ? approx() : []), statPercent(m.v))];
}

/** Zelle einer noch nicht gezählten Zeile: leer. */
const pendingCell = () => [];

/** Spalten der genauen Listen: Token je Art und „Aus dem Cache“. */
function tokenColumns() {
  const C = T.cols;
  const kind = (key, head, pick) => ({ key, head, also: 'tok', cell: r => ({ n: r.pending ? null : pick(r.tokens), pending: r.pending === true }),
    draw: m => (m.pending ? pendingCell(head) : [lab(head), ...tokenNodes(m.n)]) });
  return [
    kind('input', C.input, t => t.input), kind('write', C.write, t => t.write), kind('read', C.read, t => t.read), kind('out', C.out, t => t.out),
    { key: 'cache', head: C.cache, cell: r => ({ p: r.pending ? null : r.cache, pending: r.pending === true }),
      draw: m => (m.pending ? pendingCell(C.cache) : [lab(C.cache), statPercent(m.p)]) },
  ];
}

const shareColumn = (est = false) => ({ key: 'share', head: est ? T.cols.shareEst : T.cols.share, cls: 'share', title: est ? T.shareEstTip : T.shareTip,
  cell: r => ({ v: r.share, est, pending: r.pending === true }), draw: shareNodes });
const intColumn = (key, head, pick) => ({ key, head, cell: r => ({ n: r.pending ? null : pick(r), pending: r.pending === true }),
  draw: m => (m.pending ? pendingCell(head) : [lab(head), statInt(m.n)]) });

/** Geschätzte Spalten (4.12): Aufrufe bzw. Lesevorgänge, Token ≈, Token je Aufruf bzw. Lesen ≈; Bilder ohne Token mit Tooltip. */
function estColumns(unit, per) {
  const est = (key, head, pick) => ({ key, head, cell: r => ({ n: pick(r) }),
    draw: m => (m.n === null ? [lab(head), muted(DASH, T.imageTip)] : [lab(head), ...approx(), ...tokenNodes(m.n)]) });
  return [shareColumn(true), intColumn('calls', unit, r => r.calls), est('est', T.cols.tokensEst, r => r.est), est('perCall', per, r => r.perCall)];
}

/**
 * Mittelstufe der Listen mit Token-Spalten: „Token: Neue Eingabe 1,2 M · Cache schreiben … · Cache lesen … · Ausgabe …“
 * als zweite Zeile der Namenszelle. CSS blendet sie nur in der Mittelstufe ein (display: none sonst, also nie doppelt im Baum neben den
 * Spalten); jeder Eintrag bricht nicht in sich, Zahl kurz für das Auge und ausgeschrieben für Bildschirmleser wie in den Zellen.
 */
function rawTokenParts(tokens) {
  const entry = (label, n) => el('span', {}, el('span', { attrs: { 'aria-hidden': 'true' }, text: `${label} ${statTokens(n)}` }),
    el('span', { className: 'visually-hidden', text: `${label} ${statTokensSpoken(n)}` }));
  const C = T.cols;
  const parts = [entry(C.input, tokens.input), entry(C.write, tokens.write), entry(C.read, tokens.read), entry(C.out, tokens.out)];
  return [`${T.rawTokens} `, ...parts.flatMap((p, i) => (i === 0 ? [p] : [T.rawSeparator, p]))];
}

/** Die Rohzeile als eigener Knoten der Namenszelle; mit `node` wird nur ihr Inhalt ersetzt (der Knoten und der Namens-Knopf bleiben). */
function rawTokenLine(tokens, node = null) {
  const line = node ?? el('span', { className: 'wb-stattab__raw' });
  line.replaceChildren(...rawTokenParts(tokens));
  return line;
}

/**
 * Namensspalte einer Liste mit Token-Spalten: dahinter die Rohzeile, außer die Zeile ist noch nicht gezählt (dann keine Zahlen, nur die Marke).
 * Die Rohzeile hat eine eigene Signatur (tail): ändern sich nur die Token, wechselt nur ihr Text – der Namens-Knopf wird nie ersetzt.
 */
function withRawTokens(column) {
  return { ...column,
    tail: r => (r.pending || !r.tokens ? null : { input: r.tokens.input, write: r.tokens.write, read: r.tokens.read, out: r.tokens.out }),
    drawTail: rawTokenLine };
}

/** Name einer Zeile: Teile mit Leerzeichen dazwischen (Bildschirmleser), Marken dahinter; kürzt mit „…“ (CSS). */
const nameBox = (parts, title = null) => el('div', { className: 'wb-stattab__name', attrs: title ? { title } : {} },
  ...parts.filter(Boolean).flatMap((p, i) => (i === 0 ? [p] : [' ', p])));

// ---------- Tabellen ----------

/** Kopftext; „Ø / höchstens“ bleibt in einer Zeile, der Text für Bildschirmleser ändert sich nicht. */
function headParts(text) {
  const at = text.indexOf(T.noBreak);
  if (at < 0) return [text];
  const after = text.slice(at + T.noBreak.length);
  return [text.slice(0, at), el('span', { className: 'wb-stattab__nobr', text: T.noBreak }), ...(after === '' ? [] : [after])];
}

/** Rangliste als echte Tabelle ohne Neubau (Vertrag im Kopf). */
function createTable(list, { kind, onHover, present = () => true }) {
  // Rollen ausdrücklich: schmal stellt CSS die Zeilen als Blöcke dar, die Tabelle bleibt eine Tabelle.
  const caption = el('caption', { className: 'visually-hidden' });
  const headRow = el('tr', { attrs: { role: 'row' } });
  const tbody = el('tbody', { attrs: { role: 'rowgroup' } });
  const table = el('table', { className: `wb-stattab wb-stattab--${kind}`, attrs: { role: 'table' }, dataset: { list } }, caption,
    el('thead', { attrs: { role: 'rowgroup' } }, headRow), tbody);
  const rows = new Map(); // DOM-Schlüssel → { tr, cells: Map Spalte → { td, sig } }
  let headSig = null;
  let hover = false; // der Zeiger steht über dieser Tabelle
  table.addEventListener('pointerenter', () => { hover = true; onHover(true); });
  table.addEventListener('pointerleave', () => { hover = false; onHover(false); });

  function drawHead(columns) {
    const sig = JSON.stringify(columns.map(c => [c.key, c.head, c.title ?? '', c.also ?? '']));
    if (sig === headSig) return;
    headSig = sig;
    headRow.replaceChildren(...columns.map(c => el('th', { className: c.also ? `wb-stattab__c-${c.cls ?? c.key} wb-stattab__c-${c.also}` : `wb-stattab__c-${c.cls ?? c.key}`,
      attrs: c.title ? { scope: 'col', role: 'columnheader', title: c.title } : { scope: 'col', role: 'columnheader' }, dataset: { col: c.key } }, ...headParts(c.head))));
  }

  return {
    node: table,
    /** Wurde die Tabelle unter dem Zeiger entfernt oder verborgen, kommt kein pointerleave: dann gilt die Maus nicht mehr als darüber. */
    settle() {
      if (!hover || present(table)) return;
      hover = false;
      onHover(false);
    },
    /** Der ganze Bereich ist verborgen oder minimiert: die Maus gilt nicht mehr als über der Tabelle (ohne Meldung an den Besitzer). */
    release() {
      hover = false;
    },
    /** items: Zeilen mit key; options: caption, columns, rowClass(item), extraClass. */
    update(items, { caption: text, columns, rowClass = () => '', extraClass = '' }) {
      setClass(table, `wb-stattab wb-stattab--${kind}${extraClass}`);
      setText(caption, text);
      drawHead(columns);
      const wanted = new Set();
      const nodes = [];
      for (const item of items) {
        const key = domKeyOf(item.key);
        wanted.add(key);
        let entry = rows.get(key);
        if (!entry) {
          entry = { tr: el('tr', { attrs: { role: 'row' }, dataset: { key } }), cells: new Map() };
          rows.set(key, entry);
        }
        const extra = rowClass(item);
        setClass(entry.tr, extra ? `wb-stattab__row ${extra}` : 'wb-stattab__row');
        const cells = [];
        for (const c of columns) {
          const model = c.cell(item);
          const sig = JSON.stringify(model);
          let cell = entry.cells.get(c.key);
          if (!cell) {
            const attrs = c.rowHead ? { scope: 'row', role: 'rowheader' } : { role: 'cell' };
            const className = c.rowHead ? `wb-stattab__c-${c.cls ?? c.key} wb-stattab__rowhead`
              : c.also ? `wb-stattab__c-${c.cls ?? c.key} wb-stattab__c-${c.also}` : `wb-stattab__c-${c.cls ?? c.key}`;
            cell = { td: el(c.rowHead ? 'th' : 'td', { className, attrs, dataset: { col: c.key } }), sig: null, tail: null, tailSig: null };
            entry.cells.set(c.key, cell);
          }
          if (cell.sig !== sig) {
            cell.sig = sig;
            cell.td.replaceChildren(...c.draw(model));
            cell.tail = null; // der Schwanz (Rohzeile) ist damit aus der Zelle; unten neu angehängt
          }
          if (c.tail) {
            const tail = c.tail(item);
            if (tail === null) {
              if (cell.tail) cell.tail.remove();
              cell.tail = null;
            } else if (!cell.tail) {
              cell.tail = c.drawTail(tail);
              cell.tailSig = JSON.stringify(tail);
              cell.td.append(cell.tail);
            } else if (cell.tailSig !== JSON.stringify(tail)) {
              cell.tailSig = JSON.stringify(tail);
              c.drawTail(tail, cell.tail);
            }
          }
          cells.push(cell.td);
        }
        for (const [col, cell] of [...entry.cells]) {
          if (columns.some(c => c.key === col)) continue;
          cell.td.remove();
          entry.cells.delete(col);
        }
        placeInOrder(entry.tr, cells);
        nodes.push(entry.tr);
      }
      for (const [key, entry] of [...rows]) {
        if (wanted.has(key)) continue;
        entry.tr.remove();
        rows.delete(key);
      }
      placeInOrder(tbody, nodes);
    },
  };
}

/** „Alle ‹n› zeigen“, „‹k› weitere zeigen“, „Weniger zeigen“ (4.8): zwei feste Knöpfe je Liste (der Fokus bleibt am Knopf). */
function createMore(list, onAct) {
  const more = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'more', list } });
  const less = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'less', list }, text: T.showLess });
  onPress(more, () => onAct('more', { list }));
  onPress(less, () => onAct('less', { list }));
  const node = el('div', { className: 'wb-stat__more', dataset: { list } }, more, less);
  return {
    node,
    update(total, limit, first) {
      const hasMore = total > limit;
      setHidden(node, total <= first);
      setHidden(more, !hasMore);
      setText(more, limit <= first ? T.showAll(total) : T.showMore(Math.min(total - limit, 200)));
      setHidden(less, limit <= first);
    },
  };
}

// ---------- Abschnitte ----------

/** Abschnitte des Bereichs ohne Neubau (Vertrag im Kopf). */
export function createStatsSections(container, { onAct = () => {}, onHover = () => {}, first = 10, extra = {} } = {}) {
  const sections = new Map(); // Schlüssel → { node, head, count, sub, parts: Map }
  const tables = new Map();
  const mores = new Map();
  const nones = new Map();
  const grid = el('div', { className: 'wb-stat__grid' });

  function sectionOf(key) {
    let s = sections.get(key);
    if (s) return s;
    const count = el('span', { className: 'wb-count' });
    const head = el('h2', { className: 'wb-stat__h', attrs: { id: `central-stats-h-${key}`, tabindex: '-1' } },
      icon(STATS_SECTION_ICONS[key] ?? I.area), el('span', { className: 'wb-stat__htext', text: T.sections[key] ?? '' }), ' ');
    const sub = el('p', { className: 'wb-stat__sub' });
    const node = el('section', { className: 'wb-stat__sec', attrs: { id: `central-stats-sec-${key}`, 'aria-labelledby': `central-stats-h-${key}` } }, head, sub);
    s = { key, node, head, count, sub, subSig: null };
    sections.set(key, s);
    return s;
  }

  /** Zähler der Überschrift (wb-count, Zahl der Einträge); ohne Zahl kein Zähler. */
  function setCount(s, n) {
    if (n === null) {
      if (s.count.parentNode) s.count.remove();
      return;
    }
    setText(s.count, statInt(n));
    if (!s.count.parentNode) s.head.append(s.count);
  }

  function setSub(s, text, est = false) {
    const sig = `${est}|${text}`;
    if (s.subSig === sig) return;
    s.subSig = sig;
    s.sub.replaceChildren(...(est ? approx() : []), text);
  }

  /** Hängt der Knoten noch sichtbar unter dem Behälter? (verborgen sind auch seine Vorfahren) */
  const present = node => {
    for (let n = node; n; n = n.parentNode) {
      if (n.hidden) return false;
      if (n === container) return true;
    }
    return false;
  };
  const tableOf = (list, kind) => tables.get(list) ?? tables.set(list, createTable(list, { kind, onHover, present })).get(list);
  const moreOf = list => mores.get(list) ?? mores.set(list, createMore(list, onAct)).get(list);
  const noneOf = list => nones.get(list) ?? nones.set(list, el('p', { className: 'wb-stat__none' })).get(list);

  /** Rangliste eines Abschnitts: Tabelle mit den ersten ‹limit› (in der gehaltenen Folge), Knöpfe, sonst die Karte der leeren Liste. */
  function rankedList(list, rows, model, { kind, columns, emptyText = null, rowClass, extraClass, expand }) {
    const arranged = model.arrange(list, rows);
    const limit = model.limitOf(list);
    const shown = arranged.slice(0, limit);
    const items = expand ? expand(shown) : shown;
    const table = tableOf(list, kind);
    const more = moreOf(list);
    const none = noneOf(list);
    const empty = rows.length === 0 && emptyText !== null;
    if (empty) setText(none, emptyText);
    else table.update(items, { caption: captionOf(list, shown.length, rows.length), columns, rowClass, extraClass });
    more.update(rows.length, limit, first);
    return empty ? [none] : [table.node, more.node];
  }

  // ---------- Überblick (4.7) ----------

  function figure(f) {
    const parts = [el('div', { className: 'wb-fig__k', text: f.k }),
      el('div', { className: 'wb-fig__v' }, ...(f.vApprox ? approx() : []), f.v),
      el('div', { className: 'wb-fig__s' }, ...(f.sApprox ? approx() : []), f.s)];
    if (f.bar !== undefined) {
      const fill = el('i', { className: 'wb-progress__fill' });
      fill.style.setProperty('--wb-pct', `${Math.round(Math.max(0, Math.min(100, f.bar ?? 0)) * 10) / 10}%`);
      parts.push(el('div', { className: 'wb-progress wb-progress--figure', attrs: { 'aria-hidden': 'true' } }, fill));
    }
    return el('div', { className: 'wb-fig' }, ...parts);
  }

  function figuresOf(v, period) {
    const o = v.overview;
    const b = o.baseline;
    const f1 = v.kind === 'all' ? { k: T.figProjects, v: statInt(o.projects ?? 0), s: T.figProjectsSub(period) }
      : v.kind === 'session' ? { k: T.figProject, v: statPercent(o.projectShare), s: T.figProjectSub(statPercent(o.wholeShare), period) }
        : { k: T.figWhole, v: statPercent(o.wholeShare), s: T.figWholeSub(period) };
    const f2 = { k: T.figAnswers, v: statInt(o.answers), s: T.figAnswersSub(statInt(o.agentAnswers)) };
    const f3 = { k: T.figCache, v: statPercent(o.cache), s: T.figCacheSub, bar: o.cache };
    const f4 = v.kind === 'session'
      ? { k: T.figBaseline, v: statTokens(b.value), s: T.figBaselineSessionSub(statPercent(b.share), statTokens(b.contextMax)), sApprox: b.share !== null }
      : { k: T.figBaseline, v: statPercent(b.share), vApprox: b.share !== null, s: T.figBaselineSub(statTokens(b.avg), statTokens(b.max)) };
    return [f1, f2, f3, f4];
  }

  function kindsNode(o) {
    const names = T.kinds;
    const useSum = o.kinds.reduce((n, k) => n + k.useShare, 0);
    const segments = which => o.kinds.map(k => {
      const share = which === 'tokens' ? k.tokenShare : k.useShare;
      const seg = el('i', { className: `wb-statkinds__seg wb-statkinds__seg--${k.key}`,
        attrs: { title: which === 'tokens' ? T.segmentTokens(names[k.key], statPercent(share)) : T.segmentUse(names[k.key], statPercent(share)) } });
      seg.style.setProperty('flex-grow', String(share));
      setHidden(seg, !(share > 0));
      return seg;
    });
    const bars = el('div', { className: 'wb-statkinds__bars', attrs: { 'aria-hidden': 'true' } },
      el('span', { className: 'wb-statkinds__label', text: T.barTokens }), el('div', { className: 'wb-statkinds__stack' }, ...segments('tokens')),
      el('span', { className: 'wb-statkinds__label', text: T.barUse }), el('div', { className: 'wb-statkinds__stack' }, ...segments('use')));
    const th = text => el('th', { attrs: { scope: 'col' }, text });
    const rows = o.kinds.map(k => el('tr', {},
      el('td', {}, el('span', { className: `wb-statkinds__sw wb-statkinds__sw--${k.key}`, attrs: { 'aria-hidden': 'true' } }), names[k.key]),
      el('td', {}, ...tokenNodes(k.tokens)), el('td', { text: statPercent(k.tokenShare) }), el('td', { text: statPercent(k.useShare) })));
    rows.push(el('tr', { className: 'wb-statkinds__total' }, el('td', { text: T.total }), el('td', {}, ...tokenNodes(o.tokens.total)),
      el('td', { text: statPercent(o.tokens.total > 0 ? 100 : 0) }), el('td', { text: statPercent(useSum > 0 ? 100 : 0) })));
    const table = el('table', { className: 'wb-statkinds__table' }, el('caption', { className: 'visually-hidden', text: T.kindsCaption }),
      el('thead', {}, el('tr', {}, th(T.colKind), th(T.colTokens), th(T.colTokenShare), th(T.colUseShare))), el('tbody', {}, ...rows));
    return el('div', { className: 'wb-statkinds' }, bars, table);
  }

  const callout = (cls, code, title, text) => el('div', { className: `wb-callout ${cls}` }, icon(code),
    el('div', { className: 'wb-stat__callbody' }, el('b', { className: 'wb-callout__title', text: title }), el('p', { className: 'wb-callout__text', text })));

  function legendNode(unknown) {
    const items = T.legend.filter(e => e.key !== 'unknown' || unknown).map(e => {
      const term = e.key === 'approx'
        ? el('span', { className: 'wb-stat__term' }, el('span', { attrs: { 'aria-hidden': 'true' }, text: e.term }),
          el('span', { className: 'visually-hidden', text: T.approxSpoken.trim() }))
        : el('span', { className: 'wb-stat__term', text: e.term });
      return el('li', { dataset: { key: e.key } }, term, ' – ', e.text);
    });
    return el('div', { className: 'wb-stat__legend', attrs: { role: 'note', 'aria-label': T.legendTitle } },
      el('span', { className: 'wb-stat__legendtitle', text: T.legendTitle }), el('ul', {}, ...items));
  }

  /** Teil des Überblicks nur bei geändertem Inhalt neu (Knoten je Teil gemerkt). */
  function part(s, name, sig, build) {
    s.parts ??= new Map();
    const old = s.parts.get(name);
    if (old && old.sig === sig) return old.node;
    const node = build();
    s.parts.set(name, { sig, node });
    return node;
  }

  function drawOverview(model) {
    const v = model.view;
    const o = v.overview;
    const s = sectionOf('overview');
    setCount(s, null);
    const unknown = o.unknown.answers > 0;
    setSub(s, T.overviewSub(model.period, unknown));
    const nodes = [s.head, s.sub];
    if (model.firstPass) {
      const text = T.firstText(v.kind);
      nodes.push(part(s, 'first', text, () => callout('wb-stat__first', I.info, T.firstTitle, text)));
    }
    const figs = figuresOf(v, model.period);
    nodes.push(part(s, 'figures', JSON.stringify(figs), () => el('div', { className: 'wb-figures wb-statfigs', attrs: { role: 'group', 'aria-label': T.figuresName } },
      ...figs.map(figure))));
    nodes.push(part(s, 'kinds', JSON.stringify([o.kinds, o.tokens]), () => kindsNode(o)));
    if (unknown) {
      const sig = JSON.stringify(o.unknown);
      nodes.push(part(s, 'unknown', sig, () => callout('wb-stat__unknown', I.unknown, T.unknownTitle(o.unknown.answers), T.unknownText(o.unknown.ids))));
    }
    nodes.push(part(s, 'legend', String(unknown), () => legendNode(unknown)));
    setChildren(s.node, nodes);
    return s.node;
  }

  // ---------- Projekte und Sitzungen (4.9) ----------

  function pickButton(key, name, title) {
    const button = el('button', { className: 'wb-link wb-stattab__pick wb-stattab__t', attrs: { type: 'button', title }, dataset: { act: 'pick', key }, text: name });
    onPress(button, () => onAct('pick', { key }));
    return button;
  }

  function drawProjects(model) {
    const p = model.view.projects;
    const s = sectionOf('projects');
    setCount(s, p.rows.length);
    setSub(s, p.pending > 0 ? `${T.projectsSub} ${T.projectsPending(p.pending)}` : T.projectsSub);
    const C = T.cols;
    const columns = [
      withRawTokens({ key: 'name', head: C.project, cls: 'name', cell: r => ({ name: r.name, key: r.key, pending: r.pending, missing: r.missing, partial: r.partial }),
        draw: m => [nameBox([m.pending || m.key === null ? el('span', { className: 'wb-stattab__t', attrs: { title: m.name }, text: m.name })
          : pickButton(m.key, m.name, T.projectPick(m.name)),
        m.missing ? mark(T.marks.missing) : null, m.partial ? mark(T.marks.partial, I.unknown) : null, m.pending ? mark(T.marks.pending) : null])] }),
      shareColumn(),
      intColumn('sessions', C.sessions, r => r.sessions),
      ...tokenColumns(),
      { key: 'baselineAvgMax', head: C.baselineAvgMax, cls: 'wide', title: T.baselineAvgMaxTip,
        cell: r => ({ t: r.pending ? null : `${statTokens(r.baseline.avg)} / ${statTokens(r.baseline.max)}` }),
        draw: m => (m.t === null ? pendingCell(C.baselineAvgMax) : [lab(C.baselineAvgMax), m.t]) },
      { key: 'baselineShare', head: C.baselineShare, title: T.baselineShareTip, cell: r => ({ p: r.pending ? undefined : r.baseline.share }),
        draw: m => (m.p === undefined ? pendingCell(C.baselineShare) : [lab(C.baselineShare), ...(m.p === null ? [] : approx()), statPercent(m.p)]) },
      { key: 'contextMax', head: C.contextMax, cls: 'wide', cell: r => ({ t: r.pending ? null : contextText(r.contextMax, r.contextPercent) }),
        draw: m => (m.t === null ? pendingCell(C.contextMax) : [lab(C.contextMax), m.t]) },
    ];
    setChildren(s.node, [s.head, s.sub, ...rankedList('projects', p.rows, model, { kind: 'exact', columns, extraClass: ' wb-stattab--r1',
      rowClass: r => (r.pending ? 'wb-stattab__row--pending' : '') })]);
    return s.node;
  }

  function drawSessions(model) {
    const v = model.view;
    const rows = v.sessions.rows;
    const s = sectionOf('sessions');
    setCount(s, rows.length);
    setSub(s, v.kind === 'side' ? T.sessionsSubSide : T.sessionsSubProject);
    const C = T.cols;
    const side = v.kind === 'side';
    const columns = [
      withRawTokens({ key: 'name', head: C.session, cls: 'name', cell: r => ({ key: r.key, name: r.name, known: r.known, id: r.id, when: r.when, partial: r.partial,
        project: side ? r.project.name : null }),
      draw: m => [nameBox([m.known ? pickButton(m.key, m.name, T.sessionPick(m.name)) : el('span', { className: 'wb-stattab__t', attrs: { title: m.id }, text: m.name }),
        m.partial ? mark(T.marks.partial, I.unknown) : null, m.project !== null ? el('span', { className: 'wb-stattab__dir', text: m.project }) : null,
        m.when ? el('span', { className: 'wb-stattab__time', text: m.when }) : null])] }),
      shareColumn(),
      intColumn('answers', C.answers, r => r.answers),
      ...tokenColumns(),
      { key: 'baseline', head: C.baseline, cell: r => ({ n: r.baseline }), draw: m => [lab(C.baseline), statTokens(m.n)] },
      { key: 'baselineShare', head: C.baselineShare, title: T.baselineShareTip, cell: r => ({ p: r.baselineShare }),
        draw: m => [lab(C.baselineShare), ...(m.p === null ? [] : approx()), statPercent(m.p)] },
      { key: 'contextMax', head: C.contextMax, cls: 'wide', cell: r => ({ t: contextText(r.contextMax, r.contextPercent) }), draw: m => [lab(C.contextMax), m.t] },
    ];
    setChildren(s.node, [s.head, s.sub, ...rankedList('sessions', rows, model, { kind: 'exact', columns, extraClass: ' wb-stattab--r1', emptyText: T.emptySessions })]);
    return s.node;
  }

  // ---------- Modelle und Effort ----------

  function modelName(m) {
    return m.known ? el('span', { className: 'wb-stattab__t', attrs: { title: m.id }, text: m.name })
      : el('span', { className: 'wb-stattab__t wb-mono', attrs: { title: m.id }, text: m.id });
  }

  function drawModels(model) {
    const v = model.view;
    const s = sectionOf('models');
    setCount(s, null);
    setSub(s, T.modelsSub);
    const C = T.cols;
    const columns = [
      withRawTokens({ key: 'name', head: C.model, cls: 'name', cell: r => ({ id: r.id, name: r.name, known: r.known }), draw: m => [nameBox([modelName(m)])] }),
      shareColumn(),
      intColumn('answers', C.answers, r => r.answers),
      { key: 'answerShare', head: C.answerShare, cell: r => ({ p: r.answerShare }), draw: m => [lab(C.answerShare), statPercent(m.p)] },
      ...tokenColumns(),
    ];
    s.h3models ??= el('h3', { className: 'wb-stat__h3', text: T.modelsTitle });
    const nodes = [s.head, s.sub, s.h3models, ...rankedList('models', v.models.rows, model, { kind: 'exact', columns, extraClass: ' wb-stattab--r2' })];
    const pair = v.pair;
    if (pair.columns.length > 0) {
      s.h3pair ??= el('h3', { className: 'wb-stat__h3', text: T.pairTitle });
      s.pairSub ??= el('p', { className: 'wb-stat__sub', text: T.pairSub });
      const pairColumns = [
        { key: 'name', head: C.model, cls: 'name', rowHead: true, cell: r => ({ id: r.key, name: r.name, known: r.known }),
          draw: m => (m.known ? [m.name] : [el('span', { className: 'wb-mono', attrs: { title: m.id }, text: m.id }), ' ', mark(T.marks.unknown, I.unknown)]) },
        ...pair.columns.map((col, i) => ({ key: `e:${col.key}`, head: col.name, cls: 'x',
          cell: r => { const c = r.cells[i]; return { empty: c.empty, known: r.known, share: c.share, answers: c.answers }; },
          draw: m => (m.empty ? [muted(DASH)] : m.known ? [statPercent(m.share)] : [muted(T.answersShort(m.answers))]) })),
        { key: 'total', head: C.total, cls: 'x', cell: r => ({ known: r.known, share: r.share, answers: r.answers }),
          draw: m => [el('b', { text: m.known ? statPercent(m.share) : T.answersShort(m.answers) })] },
      ];
      // Zeilen in der Folge der Tabelle „Modelle“, auch unter der Maus (4.10).
      const at = new Map(model.arrange('models', v.models.rows).map((r, i) => [r.key, i]));
      const rows = pair.rows.slice().sort((a, b) => (at.get(a.key) ?? 0) - (at.get(b.key) ?? 0));
      const table = tableOf('pair', 'pair');
      table.update(rows, { caption: CAPTIONS.pair, columns: pairColumns });
      s.pairWrap ??= el('div', { className: 'wb-stat__xwrap' }, table.node);
      nodes.push(s.h3pair, s.pairSub, s.pairWrap);
    }
    setChildren(s.node, nodes);
    return s.node;
  }

  // ---------- Agenten (4.11) ----------

  function drawAgents(model) {
    const a = model.view.agents;
    const s = sectionOf('agents');
    setCount(s, a.rows.length);
    setSub(s, T.agentsSub);
    const C = T.cols;
    const columns = [
      withRawTokens({ key: 'name', head: C.agentType, cls: 'name', cell: r => ({ name: r.name, partial: r.partial }),
        draw: m => [nameBox([el('span', { className: 'wb-stattab__t', attrs: { title: m.name }, text: m.name }), m.partial ? mark(T.marks.partial, I.unknown) : null])] }),
      shareColumn(),
      intColumn('runs', C.runs, r => r.runs),
      ...tokenColumns(),
    ];
    const nodes = [s.head, s.sub, ...rankedList('agents', a.rows, model, { kind: 'exact', columns, extraClass: ' wb-stattab--r3', emptyText: T.emptyAgents })];
    if (a.rows.length > 0) {
      s.foot ??= el('p', { className: 'wb-stat__foot' });
      setText(s.foot, T.agentsTotal(statPercent(a.share)));
      nodes.push(s.foot);
    }
    setChildren(s.node, nodes);
    return s.node;
  }

  // ---------- Geschätzte Ranglisten (4.12) ----------

  function drawEstimated(model, key) {
    const v = model.view;
    const s = sectionOf(key);
    const C = T.cols;
    const data = v[key];
    setCount(s, data.rows.length);
    if (key === 'skills') {
      setSub(s, T.skillsSub, true);
      const columns = [{ key: 'name', head: C.skill, cls: 'name', cell: r => ({ name: r.name, onlyUser: r.onlyUser, userCalls: r.userCalls }),
        draw: m => [nameBox([el('span', { className: 'wb-stattab__t', attrs: { title: m.name }, text: m.name }),
          m.onlyUser ? mark(T.marks.byUser) : m.userCalls > 0 ? mark(T.byUserSome(m.userCalls)) : null])] }, ...estColumns(C.calls, C.perCall)];
      setChildren(s.node, [s.head, s.sub, ...rankedList(key, data.rows, model, { kind: 'est', columns, emptyText: T.emptySkills })]);
    } else if (key === 'tools') {
      setSub(s, T.toolsSub, true);
      const columns = [{ key: 'name', head: C.tool, cls: 'name', cell: r => ({ name: r.name }),
        draw: m => [nameBox([el('span', { className: 'wb-stattab__t', attrs: { title: m.name }, text: m.name })])] }, ...estColumns(C.calls, C.perCall)];
      setChildren(s.node, [s.head, s.sub, ...rankedList(key, data.rows, model, { kind: 'est', columns, emptyText: T.emptyTools })]);
    } else {
      setSub(s, T.mcpSub, true);
      const columns = [{ key: 'name', head: C.server, cls: 'name',
        cell: r => (r.child ? { child: true, server: r.server, name: r.name } : { child: false, key: r.key, name: r.name, tools: r.tools, open: model.mcpOpen.has(r.key) }),
        draw: m => {
          if (m.child) return [nameBox([el('span', { className: 'visually-hidden', text: T.mcpToolOf(m.server) }),
            el('span', { className: 'wb-stattab__t wb-mono', attrs: { title: m.name }, text: m.name })])];
          const toggle = el('button', { className: 'wb-stattab__tog', attrs: { type: 'button', 'aria-expanded': String(m.open), 'aria-label': T.mcpToggle(m.name, m.tools) },
            dataset: { act: 'mcp', key: m.key } }, icon(m.open ? I.expanded : I.collapsed));
          onPress(toggle, () => onAct('mcp', { key: m.key }));
          return [nameBox([toggle, el('span', { className: 'wb-stattab__t', attrs: { title: m.name }, text: m.name }),
            el('span', { className: 'wb-stattab__dir', text: T.mcpTools(m.tools) })])];
        } }, ...estColumns(C.calls, C.perCall)];
      const expand = servers => servers.flatMap(r => (model.mcpOpen.has(r.key) ? [r, ...r.children.map(c => ({ ...c, child: true, server: r.key }))] : [r]));
      setChildren(s.node, [s.head, s.sub, ...rankedList(key, data.rows, model, { kind: 'est', columns, emptyText: T.emptyMcp, expand,
        rowClass: r => (r.child ? 'wb-stattab__row--child' : '') })]);
    }
    return s.node;
  }

  function drawFiles(model) {
    const f = model.view.files;
    const s = sectionOf('files');
    const C = T.cols;
    setCount(s, f.rows.length);
    setSub(s, T.filesSub(f.images), true);
    const columns = [{ key: 'name', head: C.file, cls: 'name', cell: r => ({ name: r.name, dir: r.dir, path: r.path, image: r.image }),
      draw: m => [nameBox([el('span', { className: 'wb-stattab__t', text: m.name }), m.dir ? el('span', { className: 'wb-stattab__dir wb-mono', text: m.dir }) : null,
        m.image ? mark(T.marks.image, I.image, T.imageTip) : null], m.path)] }];
    if (f.withProject) {
      columns.push({ key: 'project', head: C.project, cls: 'proj', cell: r => ({ name: r.project.name }),
        draw: m => [lab(C.project), el('span', { className: 'wb-stattab__proj', attrs: { title: m.name } }, icon(I.folder), m.name)] });
    }
    columns.push(...estColumns(C.reads, C.perRead));
    setChildren(s.node, [s.head, s.sub, ...rankedList('files', f.rows, model, { kind: 'est', columns, emptyText: T.emptyFiles,
      extraClass: f.withProject ? ' wb-stattab--wide' : '' })]);
    return s.node;
  }

  // ---------- So zählt die Statistik (4.13) ----------

  function drawHow(model) {
    let s = sections.get('how');
    if (!s) {
      const toggle = el('button', { className: 'wb-disc', attrs: { type: 'button', id: 'central-stats-how-toggle', 'aria-controls': 'central-stats-how' } },
        icon(I.collapsed), T.howTitle);
      onPress(toggle, () => onAct('how', {}));
      s = { key: 'how', node: el('section', { className: 'wb-stat__sec wb-stat__how', attrs: { id: 'central-stats-sec-how' } }, toggle), toggle, facts: null, factsSig: null };
      sections.set('how', s);
    }
    setAttr(s.toggle, 'aria-expanded', model.howOpen ? 'true' : 'false');
    setText(s.toggle.firstChild, model.howOpen ? I.expanded : I.collapsed);
    if (!model.howOpen) {
      setChildren(s.node, [s.toggle]);
      return s.node;
    }
    const facts = T.howFacts(model.view.how);
    const sig = JSON.stringify(facts);
    if (!s.facts || s.factsSig !== sig) {
      s.factsSig = sig;
      s.facts = el('dl', { className: 'wb-facts wb-stat__facts', attrs: { id: 'central-stats-how' } },
        ...facts.flatMap(([term, text]) => [el('dt', { text: term }), el('dd', { text })]));
    }
    setChildren(s.node, [s.toggle, s.facts]);
    return s.node;
  }

  return {
    /** Abschnitte nach dem Modell (Vertrag im Kopf); Abschnitte außerhalb des Umfangs bleiben verborgen stehen. */
    update(model) {
      const v = model.view;
      const only = Array.isArray(model.only) ? model.only : null;
      const want = new Set(only ? v.sections.filter(key => only.includes(key)) : v.sections);
      const shown = [];
      const show = (key, draw) => {
        if (want.has(key)) shown.push([key, draw(model)]);
        else if (sections.has(key)) setHidden(sections.get(key).node, true);
        else if (extra[key]) setHidden(extra[key], true);
      };
      show('overview', drawOverview);
      show('hints', () => extra.hints ?? null); // baut central-stats-hints.js; hier nur sein Platz
      show('projects', v.projects ? drawProjects : () => null);
      show('sessions', v.sessions ? drawSessions : () => null);
      show('models', drawModels);
      show('agents', drawAgents);
      show('skills', m => drawEstimated(m, 'skills'));
      show('tools', m => drawEstimated(m, 'tools'));
      show('mcp', m => drawEstimated(m, 'mcp'));
      show('files', drawFiles);
      for (const [, node] of shown) if (node) setHidden(node, false);
      const nodes = shown.filter(([, node]) => node).map(([key, node]) => ({ key, node }));
      const estimated = nodes.filter(n => n.key === 'skills' || n.key === 'tools' || n.key === 'mcp').map(n => n.node);
      setChildren(grid, estimated);
      const top = [];
      for (const n of nodes) {
        if (n.key === 'skills' || n.key === 'tools' || n.key === 'mcp') {
          if (!top.includes(grid)) top.push(grid);
        } else top.push(n.node);
      }
      if (nodes.length > 0 && !only) top.push(drawHow(model));
      setChildren(container, top);
      this.settle();
    },
    /** Tabellen, die nicht mehr zu sehen sind, geben die Maus frei. */
    settle() {
      for (const table of tables.values()) table.settle();
    },
    /** Wird der ganze Bereich verborgen, kommt kein pointerleave und settle() läuft nicht: alle Tabellen vergessen die Maus. */
    release() {
      for (const table of tables.values()) table.release();
    },
  };
}
