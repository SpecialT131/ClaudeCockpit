// changes-view.js – Ansicht „Änderungen“ eines Vorschau-Reiters
// Zweck: zeichnet eine Darstellung { blocks, note, empty, level } als Blöcke in .preview__body – changeView aus
//        preview-text.js für die Quelle „In der Sitzung“ (file-changes), headDiffView für „Gegen HEAD“ (git-diff) – samt
//        Quelle der Suche im Reiter (preview-find.js); dazu der Umschalter „In der Sitzung | Gegen HEAD“ und der Stand
//        der Git-Anzeige, den die Reiter für „Gegen HEAD“ brauchen. Aus preview-pane.js gezogen; preview-pane.js verdrahtet nur noch.
// Stand: 2026-12-06

import { appendBreakable, bindRadioKeys, el, onPress, setHidden, syncRadios } from './dom.js';
import { pathKey } from './file-kinds.js';
import { formatInteger } from './agent-states.js';
import { ICONS } from './icons.js';
import { CHANGE_KIND_TEXT } from './preview-text.js';
import { isInBody, revealInBody } from './text-view.js';
import { filesTexts } from './texts/files.js';
import { agentDetailTexts } from './texts/agent-detail.js';

const LEVELS = new Set(['info', 'warn', 'error']);
const SOURCES = Object.freeze([
  Object.freeze({ id: 'session', text: filesTexts.changes.sessionText, title: filesTexts.changes.sessionTitle }),
  Object.freeze({ id: 'head', text: filesTexts.changes.headText, title: filesTexts.changes.headTitle }),
]);

const MAX_LINE = 10000000;
const validLine = line => (Number.isInteger(line) && line >= 1 && line <= MAX_LINE ? line : 1);

const px = value => (Number.isFinite(value) ? value : 0);

/** Quelle der Suche im Reiter für „Änderungen“: je Diffzeile ein Textknoten (preview-find.js). */
function changesFindSource(body, lines, nodes) {
  const rowOf = index => (nodes[index] ? nodes[index].parentNode : null);
  const topOf = index => { const row = rowOf(index); return row ? px(row.offsetTop) : 0; };
  const bottomOf = index => { const row = rowOf(index); return row ? px(row.offsetTop) + px(row.offsetHeight) : 0; };
  /** Erste Zeile (Index), für die below(index) gilt; die Zeilen stehen in Dokumentreihenfolge untereinander. */
  const firstWhere = below => {
    let lo = 0;
    let hi = nodes.length;
    while (lo < hi) {
      const mid = (lo + hi) >> 1;
      if (below(mid)) hi = mid;
      else lo = mid + 1;
    }
    return lo;
  };
  return {
    lines,
    rangeFor(hit) {
      if (typeof document.createRange !== 'function') return null;
      const node = nodes[hit.line - 1];
      if (!node) return null;
      const range = document.createRange();
      range.setStart(node, hit.start);
      range.setEnd(node, hit.start + hit.length);
      return range;
    },
    reveal(hit, range) {
      const row = nodes[hit.line - 1] && nodes[hit.line - 1].parentNode;
      if (!row) return;
      revealInBody(body, { top: row.offsetTop, height: row.offsetHeight, inset: 0 }, range);
    },
    /**
     * Zeilen im Blick, auch angeschnittene (Nummern wie lines: 1 = erste Diffzeile), oder null ohne Zeilen. Liegt keine im Blick, ist first die nach der letzten.
     */
    visibleLines() {
      if (nodes.length === 0) return null;
      const top = body.scrollTop;
      const bottom = top + (body.clientHeight || 0);
      const first = firstWhere(index => bottomOf(index) > top);
      const after = firstWhere(index => index >= first && topOf(index) >= bottom);
      return { first: first + 1, last: after };
    },
    /** Steht der Treffer ganz im Blick (seine Zeile senkrecht, der Bereich waagerecht)? */
    isVisible(hit, range) {
      const row = rowOf(hit.line - 1);
      return !!row && isInBody(body, { top: px(row.offsetTop), height: px(row.offsetHeight), inset: 0 }, range);
    },
  };
}

/**
 * Zeichnet die Blöcke einer Darstellung in body (ersetzt seinen Inhalt).
 * @param {HTMLElement} body .preview__body
 * @param {{ blocks: object[], note: string, level?: string }} view
 * @param {{ onEdit: (line: number) => void, look?: { editIcon?: string, dropSingleEdit?: boolean } | null }} handlers
 * @returns {{ lines: { no: number, text: string }[], blocks: object[], findSource: object,
 *             note: { level: string, text: string, actions: string[] } | null }}
 */
export function drawChangeBlocks(body, view, { onEdit, look = null } = {}) {
  const blocks = Array.isArray(view.blocks) ? view.blocks : [];
  const withEdit = !(look && look.dropSingleEdit === true && blocks.length === 1);
  const lines = [];
  const nodes = [];
  const sections = blocks.map(block => {
    const line = validLine(block.line);
    const rows = el('div', { className: 'change-block__rows' });
    for (const row of Array.isArray(block.rows) ? block.rows : []) {
      const node = document.createTextNode(typeof row.text === 'string' ? row.text : '');
      lines.push({ no: lines.length + 1, text: node.data });
      nodes.push(node);
      rows.append(el('div', { className: `change-line change-line--${row.cls}` }, node));
    }
    const name = Object.prototype.hasOwnProperty.call(ICONS, block.symbol) ? block.symbol : 'changed';
    const kindText = CHANGE_KIND_TEXT[name] ?? CHANGE_KIND_TEXT.changed;
    const title = el('span', { className: 'change-block__title' });
    appendBreakable(title, typeof block.title === 'string' ? block.title : '');
    const editTitle = filesTexts.changes.editAtLine({ line: formatInteger(line) });
    let edit = null;
    if (withEdit) {
      edit = look && typeof look.editIcon === 'string'
        ? el('button', { className: 'button preview__action', attrs: { type: 'button', title: editTitle } },
          el('span', { className: 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: look.editIcon }), el('span', { className: 'preview__label', text: agentDetailTexts.openInEditor }))
        : el('button', { className: 'button preview__action', text: agentDetailTexts.openInEditor, attrs: { type: 'button', title: editTitle } });
      onPress(edit, () => { if (onEdit) onEdit(line); });
    }
    return el('section', { className: 'change-block', attrs: { 'aria-label': `${block.title} · ${block.meta}` } },
      el('div', { className: 'change-block__head' },
        el('span', { className: 'change-block__symbol wb-icon', text: ICONS[name], attrs: { 'aria-hidden': 'true', title: kindText } }),
        el('span', { className: 'visually-hidden', text: `${kindText}: ` }),
        el('span', { className: 'change-block__label' },
          title,
          ' · ',
          el('span', { className: 'change-block__meta', text: block.meta })),
        edit),
      rows);
  });
  if (sections.length > 0) body.replaceChildren(el('div', { className: 'preview__changes' }, ...sections));
  else body.replaceChildren();
  const text = typeof view.note === 'string' && view.note !== '' ? view.note : null;
  const level = LEVELS.has(view.level) ? view.level : 'info';
  return {
    lines, blocks, findSource: changesFindSource(body, lines, nodes),
    note: text === null ? null : { level, text, actions: [] },
  };
}

/**
 * Umschalter „In der Sitzung | Gegen HEAD“ der Ansicht „Änderungen“ (Kopfzeile des Reiters).
 * @param {{ onSelect: (source: 'session' | 'head') => void, session?: boolean }} handlers
 * @returns {{ root: HTMLElement, render(state: { shown: boolean, source: string }): void }}
 */
export function createSourceSwitch({ onSelect, session = true } = {}) {
  // Ohne Quelle „In der Sitzung“ gibt es nichts umzuschalten: keine Knöpfe, immer verborgen.
  const sources = session === false ? [] : SOURCES;
  const buttons = sources.map(source => el('button', {
    className: 'preview__switch-button',
    text: source.text,
    attrs: { type: 'button', role: 'radio', 'aria-checked': 'false', tabindex: '-1', title: source.title },
    dataset: { source: source.id },
    on: { click: () => { if (onSelect) onSelect(source.id); } },
  }));
  const root = el('div', {
    className: 'preview__switch preview__sources', attrs: { role: 'radiogroup', 'aria-label': filesTexts.changes.sourcesLabel },
  }, ...buttons);
  root.hidden = true;
  // Pfeile, Pos1 und Ende wählen beim Bewegen wie ein Klick.
  bindRadioKeys(buttons, at => { if (onSelect) onSelect(sources[at].id); });
  return {
    root,
    render({ shown, source }) {
      setHidden(root, !shown || buttons.length === 0);
      syncRadios(buttons, sources.findIndex(entry => entry.id === source));
    },
  };
}

/**
 * Stand der Git-Anzeige für die Quelle „Gegen HEAD“ (letzte Nachricht git).
 * @returns {{ set(snapshot: object | null): void, readonly ok: boolean, readonly version: number | null,
 *             kindOf(keys: Iterable<string>): string | null }} kindOf: Art der Datei in git.changed (Schlüssel pathKey),
 *          'untracked' auch unter einem nicht verfolgten Ordner; null = nicht als geändert gemeldet
 */
export function createGitState() {
  let ok = false;
  let version = null;
  let kinds = new Map();
  let folders = [];
  return {
    set(snapshot) {
      const snap = snapshot && typeof snapshot === 'object' ? snapshot : null;
      ok = !!snap && snap.state === 'ok';
      version = snap && Number.isFinite(snap.version) ? snap.version : null;
      kinds = new Map();
      folders = [];
      if (!ok || !Array.isArray(snap.changed)) return;
      for (const change of snap.changed) {
        if (!change || typeof change.path !== 'string' || change.path === '') continue;
        const key = pathKey(change.path);
        kinds.set(key, typeof change.kind === 'string' ? change.kind : '');
        if (key.endsWith('\\')) folders.push(key);
      }
    },
    get ok() { return ok; },
    get version() { return version; },
    kindOf(keys) {
      for (const key of keys) if (kinds.has(key)) return kinds.get(key);
      for (const key of keys) if (folders.some(folder => key.startsWith(folder))) return 'untracked';
      return null;
    },
  };
}
