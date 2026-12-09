// central-side.js – Rahmen der Zentrale auf der Seite: Nebeneinander, „Nebeneinander mit“, Lage-Marke, Spaltenkarten, Antworten
//                   auf Handlungen und Rahmenfläche
// Stand: 2026-12-07

import { dropAttr, el, setAttr, setClass, setData, setHidden, setText } from './dom.js';
import { branchIcon } from './icons.js';
import { centralListTexts as T } from './texts/central-list.js';
import {
  contextView, folderKey, folderNames, formatState, frameLage, normalizeFrame, projectName, sessionTitle, sideView, sortSessions,
  stateChip,
} from './central-format.js';

/** So lange wartet eine Ansage auf den Stand, der eine Handlung beantwortet. */
export const SIDE_WAIT_MS = 10000;
/** Mit Start (ruhende Sitzung) so lange wie der Host. */
export const SIDE_START_WAIT_MS = 30000;
/** Abstand zwischen Leeren und Schreiben der Ansage (der Live-Bereich meldet auch denselben Satz noch einmal). */
export const ANNOUNCE_MS = 50;
/** Höchstzahl der Einträge im Menü „Nebeneinander mit“ (4.3). */
export const SIDE_CANDIDATES = 8;
const MAX_COLUMNS = 3;

export const NO_CLAUDE_REASON = T.side.noClaude;
export const NO_OTHER_REASON = T.side.noOther;
/** Gleich HostTexts.CentralSideTooNarrow. */
export const NARROW_REASON = T.side.narrow;
/** Gründe des gesperrten Eintrags „Nebeneinander“ wie 4.8. */
export const TERMINAL_SIDE_REASON = T.side.terminal;
export const BACKGROUND_SIDE_REASON = T.side.background;
/** Verwaiste Hintergrund-Sitzung (open gone). */
const GONE_SIDE_REASON = T.side.gone;
export const ENDED_SIDE_REASON = T.side.ended;
export const NO_FOLDER_SIDE_REASON = T.side.noFolder;
export const SIDE_HINT = T.side.hint;
/** Fuß des Menüs „Nebeneinander mit“. */
export const SIDE_MORE_NOTE = T.side.moreNote;
/** Gleich HostTexts.CentralSideFull. */
export const sideFullReason = n => T.side.full({ n });
/** scope der Hinweise des Hosts zu Handlungen und Starts des Rahmens. */
export const FRAME_SCOPE = 'frame';
/** Ansagen. */
export const SIDE_SAYS = Object.freeze({
  column: (k, n) => T.side.says.column({ k, n }),
  removed: T.side.says.removed,
  ended: T.side.says.ended,
  frontClick: T.side.says.frontClick,
  frontKey: T.side.says.frontKey,
});
/** Symbole des Rahmens. */
export const SIDE_ICONS = Object.freeze({
  side: '\uF57C', release: '\uE78B', reframe: '\uE944', sideRemove: '\uE738', close: '\uE711', front: '\uE7C4', folder: '\uE8B7',
});
const FRONT_TITLES = Object.freeze({
  none: T.front.none, front: T.front.front, framed: T.front.framed, column: T.front.column, detached: T.front.detached,
});
const RELEASE_TITLE = T.front.release;
const REFRAME_TITLE = T.front.reframe;
const isText = value => typeof value === 'string' && value !== '';
const isPidRow = row => !!row && typeof row.sessionId === 'string' && row.sessionId.startsWith('pid:');

// ---------- Aktionen und Ziele ----------

/** Form einer Aktion der Detailseite (Vertrag im Kopf). */
export function detailAction(act, label, icon, { primary = false, reason = null, message = null, start = false, menu = false, title = null,
  popup = false } = {}) {
  return { act, label, icon, primary, reason, message, start, menu, title, popup };
}

/** Ziel einer Zeile für Nachrichten mit Zeilenbezug oder null. */
export function rowTarget(row) {
  if (!row || typeof row !== 'object' || !isText(row.sessionId)) return null;
  if (isPidRow(row)) {
    const n = Number.isInteger(row.pid) && row.pid > 0 ? row.pid : Number(row.sessionId.slice(4));
    return Number.isInteger(n) && n > 0 ? { pid: n } : null;
  }
  return { sessionId: row.sessionId };
}

/** Ziel der gewählten Sitzung für central-side-with. */
export function withTarget(target) {
  if (!target) return null;
  if (isText(target.sessionId)) return { withSessionId: target.sessionId };
  return Number.isInteger(target.pid) ? { withPid: target.pid } : null;
}

/** Zeile über den Schlüssel, sonst über die Prozessnummer eines Cockpits. */
export function findSessionRow(sessions, key, pid) {
  const list = Array.isArray(sessions) ? sessions : [];
  const byKey = list.find(s => s && `s:${s.sessionId}` === key);
  if (byKey) return byKey;
  if (!Number.isInteger(pid)) return null;
  return list.find(s => s && s.source === 'cockpit' && s.pid === pid && isText(s.sessionId) && !isPidRow(s))
    ?? list.find(s => s && s.source === 'cockpit' && s.pid === pid) ?? null;
}

/** Lage „vorn im Rahmen“? */
export function isFrontRow(row, frame) {
  const lage = frameLage(row, frame);
  return !!lage && lage.kind === 'front';
}

/** Zustand des Nebeneinanders. */
export function sideState(frame, sessions) {
  const known = frame !== null && typeof frame === 'object';
  const f = normalizeFrame(frame);
  const max = f.maxColumns ?? MAX_COLUMNS;
  const side = known ? sideView(sessions, frame) : null;
  const count = side ? side.count : 0;
  return { on: !!side, count, max, full: !!side && count >= max, narrow: known && f.maxColumns !== null && f.maxColumns < 2 };
}

/** Grund, der „Nebeneinander“ sperrt (zu schmal vor voll); eine Spalte darf immer heraus. */
function stateReason(state, member) {
  if (member) return null;
  if (state.narrow) return NARROW_REASON;
  return state.full ? sideFullReason(state.max) : null;
}

/** Andere offene Cockpits für „Nebeneinander mit“ (Vertrag im Kopf). */
export function sideCandidates(row, sessions, folders = []) {
  const id = row && isText(row.sessionId) ? row.sessionId : null;
  const names = folderNames(folders);
  const open = (Array.isArray(sessions) ? sessions : []).filter(s => s && s.sessionId !== id && s.open === 'inCockpit'
    && isText(s.cwd) && formatState(s).cls !== 'ended' && rowTarget(s) !== null);
  return sortSessions(open).slice(0, SIDE_CANDIDATES).map(s => {
    const state = formatState(s);
    return { key: `s:${s.sessionId}`, title: sessionTitle(s), project: projectName(s.cwd, names), state: state.label, symbol: state.icon,
      cls: state.cls, target: rowTarget(s), row: s };
  });
}

/** „Nebeneinander“ ▾ bzw. „Zum Nebeneinander hinzufügen“ (4.3). */
export function sideButton(row, target, ctx, { start = false, reason = null } = {}) {
  const c = ctx && typeof ctx === 'object' ? ctx : {};
  const state = sideState(c.frame, c.sessions);
  const blocked = reason ?? (state.narrow ? NARROW_REASON : null);
  if (state.on) {
    return detailAction('side-add', T.side.add, SIDE_ICONS.side, { start,
      reason: blocked ?? (state.full ? sideFullReason(state.max) : null),
      message: { type: 'central-side-toggle', fields: { ...target, raise: false } } });
  }
  const candidates = sideCandidates(row, c.sessions, c.folders);
  return { ...detailAction('side', T.list.side, SIDE_ICONS.side, { start, popup: true,
    reason: blocked ?? (candidates.length === 0 ? NO_OTHER_REASON : null) }), candidates };
}

/** Tooltip der Hauptaktion „Cockpit nach vorn“ nach der Lage (4.3). */
export function frontTitle(lage) {
  return FRONT_TITLES[lage ? lage.kind : 'none'];
}

/** Aktionen des Rahmens einer Sitzung nach Tabelle 4.3 (Vertrag im Kopf). */
export function frameActions(row, ctx, { resting = false, reason = null } = {}) {
  const target = rowTarget(row);
  if (!target) return [];
  if (resting) {
    // Beendetes Cockpit als Spalte: Herausnehmen wirkt nur an einem lebenden (der Host setzte sonst die Sitzung fort).
    const own = frameLage(row, ctx ? ctx.frame : null);
    if (own && own.kind === 'column') {
      return [detailAction('side-remove', T.side.remove, SIDE_ICONS.sideRemove, { reason: ENDED_SIDE_REASON,
        message: { type: 'central-side-toggle', fields: { ...target, raise: false } } })];
    }
    return [sideButton(row, target, ctx, { start: true, reason })];
  }
  const lage = frameLage(row, ctx ? ctx.frame : null);
  const release = detailAction('release', T.side.release, SIDE_ICONS.release, { title: RELEASE_TITLE, message: { type: 'central-release', fields: target } });
  if (!lage) return [sideButton(row, target, ctx)];
  if (lage.kind === 'detached') {
    return [detailAction('reframe', T.side.reframe, SIDE_ICONS.reframe, { title: REFRAME_TITLE, message: { type: 'central-reframe', fields: target } }),
      sideButton(row, target, ctx)];
  }
  if (lage.kind === 'column') {
    return [detailAction('side-remove', T.side.remove, SIDE_ICONS.sideRemove, {
      message: { type: 'central-side-toggle', fields: { ...target, raise: false } } }), release];
  }
  return [sideButton(row, target, ctx), release];
}

/** Eintrag „Nebeneinander“ des Kontextmenüs oder null. */
export function sideMenuEntry(row, { canStart = true, frame = null, sessions = [], noStartReason = null } = {}) {
  const r = row && typeof row === 'object' ? row : {};
  const target = rowTarget(r);
  if (!target) return null;
  const lage = frameLage(r, frame);
  const member = !!lage && lage.kind === 'column';
  const limit = stateReason(sideState(frame, sessions), member);
  let reason;
  let start = false;
  if (r.open === 'inCockpit') reason = limit;
  else if (r.open === 'elsewhere' || r.source === 'terminal') reason = TERMINAL_SIDE_REASON;
  else if (r.open === 'backgroundRunning' || r.source === 'background') reason = BACKGROUND_SIDE_REASON;
  else if (r.open === 'gone') reason = GONE_SIDE_REASON;
  else if (!isText(r.cwd)) reason = NO_FOLDER_SIDE_REASON;
  else if (isPidRow(r)) return null;
  else {
    reason = canStart === false ? (noStartReason ?? NO_CLAUDE_REASON) : limit;
    start = true;
    if (member) {
      reason = ENDED_SIDE_REASON;
      start = false;
    }
  }
  return { checked: member, action: detailAction('side-toggle', T.list.side, SIDE_ICONS.side, { reason, start,
    message: { type: 'central-side-toggle', fields: { ...target, raise: false } } }) };
}

/** Einträge des Menüs „Nebeneinander mit“ (Vertrag im Kopf). */
export function sideMenuItems(candidates) {
  const list = Array.isArray(candidates) ? candidates : [];
  return [{ kind: 'heading', label: T.side.with },
    ...list.map(c => ({ id: c.key, label: c.title, hint: c.project, symbol: c.symbol, symbolClass: `wb-st--${c.cls}`,
      title: `${c.state}, ${T.list.project({ name: c.project })}` })),
    { kind: 'separator' }, { kind: 'note', label: SIDE_MORE_NOTE }];
}

/** Die eine Nachricht für „Nebeneinander mit“: Spalte 1 = diese Zeile, Spalte 2 = die gewählte. */
export function sideWithMessage(row, chosen) {
  const own = rowTarget(row);
  const other = chosen ? withTarget(chosen.target) : null;
  if (!own || !other) return null;
  return { type: 'central-side-with', fields: { ...own, ...other } };
}

/** Seite „Nebeneinander“. */
export function sideDetailView(ctx, side) {
  const c = ctx && typeof ctx === 'object' ? ctx : {};
  const n = side.count;
  const folders = Array.isArray(c.folders) ? c.folders : [];
  const names = folderNames(folders);
  const branches = new Map();
  for (const f of folders) if (f && isText(f.path) && isText(f.branch)) branches.set(folderKey(f.path), f.branch);
  const columns = side.rows.map((r, i) => {
    const state = formatState(r);
    const title = sessionTitle(r);
    const target = rowTarget(r);
    const view = state.cls !== 'ended' && state.cls !== 'past' ? contextView(r) : null;
    return {
      key: `s:${r.sessionId}`, index: i + 1, of: n, title, cls: state.cls, icon: state.icon, spin: state.cls === 'running',
      chip: stateChip(r, c.now, c.tz), project: projectName(r.cwd, names), branch: branches.get(folderKey(r.cwd)) ?? null,
      ctx: view ? { percent: Math.min(100, view.percent), level: view.level } : null, label: T.side.column({ k: i + 1, n, title, state: state.label }),
      front: detailAction('front', T.side.frontAction, SIDE_ICONS.front, { title: FRONT_TITLES.column,
        message: target ? { type: 'central-side-front', fields: target } : null }),
      remove: detailAction('side-remove', T.side.remove, SIDE_ICONS.sideRemove, { reason: r.open === 'inCockpit' ? null : ENDED_SIDE_REASON,
        message: target ? { type: 'central-side-toggle', fields: { ...target, raise: false } } : null }),
    };
  });
  return {
    kind: 'side', key: 'side', title: T.list.side, chips: [{ text: T.side.columns({ n }) }, { text: T.side.atMost({ max: side.max }) }],
    actions: [detailAction('side-front', T.side.allFront, SIDE_ICONS.front, { primary: true, message: { type: 'central-side-front', fields: {} } }),
      detailAction('side-end', T.side.end, SIDE_ICONS.close, { message: { type: 'central-side-end', fields: {} } })],
    columns, hint: SIDE_HINT,
  };
}

/** Sitzung für die Auswahl, wenn das gewählte Nebeneinander endet (4.4) oder null. */
export function leaveSideTarget(sessions, frame, lastIds) {
  const list = (Array.isArray(sessions) ? sessions : []).filter(Boolean);
  const before = (Array.isArray(lastIds) ? lastIds : []).map(id => list.find(s => s.sessionId === id)).filter(Boolean);
  return before.find(s => isFrontRow(s, frame)) ?? list.find(s => isFrontRow(s, frame)) ?? before[0] ?? null;
}

/** Antworten auf Handlungen am Nebeneinander (Vertrag im Kopf). */
export function createSideAnswers({ now = () => Date.now() } = {}) {
  let waits = []; // älteste zuerst
  let nextId = 1;
  const signature = (sessions, frame, key, pid) => {
    const row = findSessionRow(sessions, key, pid);
    const lage = row ? frameLage(row, frame) : null;
    return JSON.stringify([normalizeFrame(frame).columns, lage ? [lage.kind, lage.column, lage.of] : null]);
  };
  const answerOne = (w, sessions, frame) => {
    if (signature(sessions, frame, w.key, w.pid) === w.before) return null;
    const side = sideView(sessions, frame);
    const row = findSessionRow(sessions, w.key, w.pid);
    const lage = row ? frameLage(row, frame) : null;
    const column = !!lage && lage.kind === 'column';
    let text = null;
    if (w.kind === 'end') text = side ? null : SIDE_SAYS.ended;
    else if (column) text = SIDE_SAYS.column(lage.column, lage.of);
    else if (w.kind === 'with') text = null;
    else if (w.wasMember || w.kind === 'remove') text = side ? SIDE_SAYS.removed : SIDE_SAYS.ended;
    else if (lage && lage.kind === 'front') text = w.viaKey ? SIDE_SAYS.frontKey : SIDE_SAYS.frontClick;
    if (text === null) return null;
    return { id: w.id, text, select: w.select && column && !!side, key: row ? `s:${row.sessionId}` : w.key };
  };
  return {
    expect({ kind, key, row = null, frame = null, sessions = [], select = false, start = false, viaKey = false } = {}) {
      const pid = row && Number.isInteger(row.pid) ? row.pid : null;
      const lage = row ? frameLage(row, frame) : null;
      const id = nextId++;
      waits = waits.filter(w => w.key !== key);
      waits.push({ id, kind, key, pid, select: select === true, viaKey: viaKey === true, start: start === true, at: now(),
        limit: start ? SIDE_START_WAIT_MS : SIDE_WAIT_MS, before: signature(sessions, frame, key, pid),
        wasMember: !!lage && lage.kind === 'column' });
      return id;
    },
    answer(sessions, frame) {
      const t = now();
      waits = waits.filter(w => t - w.at <= w.limit);
      const results = [];
      for (const w of [...waits]) {
        const result = answerOne(w, sessions, frame);
        if (!result) continue;
        waits = waits.filter(other => other !== w);
        results.push(result);
      }
      return results;
    },
    cancelNotice() {
      const w = waits.find(other => !other.start) ?? waits[0] ?? null;
      if (!w) return null;
      waits = waits.filter(other => other !== w);
      return w.id;
    },
    cancel() {
      waits = [];
    },
    pending: () => waits.length > 0,
    isPending: id => waits.some(w => w.id === id),
  };
}
// ---------- Rahmenfläche ----------

/** Rechteck für central-frame-bounds aus getBoundingClientRect (ganze CSS-Pixel); ohne Fläche null. */
export function frameBoundsOf(rect) {
  if (!rect || typeof rect !== 'object') return null;
  const [left, top, right, bottom] = [rect.left, rect.top, rect.right, rect.bottom].map(v => Math.round(Number(v)));
  if (![left, top, right, bottom].every(Number.isFinite)) return null;
  const x = Math.max(0, left);
  const y = Math.max(0, top);
  const width = right - x;
  const height = bottom - y;
  if (width < 1 || height < 1) return null;
  return { x, y, width, height };
}

/** Gleiches Rechteck? null zählt nie als gleich. */
export function sameFrameBounds(a, b) {
  return !!a && !!b && a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height;
}

/** Meldet die Rahmenfläche gebündelt und nur bei Änderung (Vertrag im Kopf). */
export function createFrameBounds({ panes, send, schedule, ready = () => true }) {
  let last = null;
  let pending = false;
  const flush = () => {
    let bounds = null;
    for (const pane of panes()) {
      if (!pane || pane.hidden) continue;
      try {
        bounds = frameBoundsOf(pane.getBoundingClientRect());
      } catch {
        bounds = null;
      }
      if (bounds) break;
    }
    if (!bounds || sameFrameBounds(bounds, last)) return;
    last = bounds;
    send('central-frame-bounds', { x: bounds.x, y: bounds.y, width: bounds.width, height: bounds.height });
  };
  return {
    report() {
      if (!ready() || pending) return;
      pending = true;
      schedule(() => {
        pending = false;
        flush();
      });
    },
  };
}

// ---------- DOM: Lage-Marke und Spaltenkarten ----------

const icon = code => el('span', { className: 'wb-icon', attrs: { 'aria-hidden': 'true' }, text: code });

/** Lage-Marke für Liste und Tabellen. */
export function makeLageMark() {
  const glyph = el('span');
  const node = el('span', { className: 'wb-lage', attrs: { 'aria-hidden': 'true' } }, glyph);
  const update = lage => {
    setHidden(node, !lage);
    if (!lage) {
      if (node.dataset.lage !== undefined) delete node.dataset.lage;
      dropAttr(node, 'title');
      setText(glyph, '');
      return;
    }
    setClass(node, lage.filled ? 'wb-lage wb-lage--on' : 'wb-lage');
    setData(node, 'lage', lage.kind);
    setAttr(node, 'title', lage.title);
    setClass(glyph, lage.digit !== '' ? 'wb-lage__n' : 'wb-icon');
    setText(glyph, lage.digit !== '' ? lage.digit : lage.glyph);
  };
  update(null);
  return { node, update };
}

/** Spaltenkarten der Seite „Nebeneinander“ (Vertrag im Kopf). fire(getAction, node) verdrahtet einen Knopf, fill(holder, nodes)
 *  ersetzt Kinder mit Fokusregel (central-detail.js). */
export function createSideCards({ fire, fill }) {
  function cardPart(c) {
    const titleId = `central-col-${c.index}`;
    const number = el('span', { className: 'wb-col__n', attrs: { 'aria-hidden': 'true' } });
    const chipGlyph = icon('');
    const chipText = el('span', { className: 'wb-chip__text' });
    const chip = el('span', { className: 'wb-chip wb-chip--state' }, chipGlyph, chipText);
    const title = el('h2', { className: 'wb-col__title', attrs: { id: titleId } });
    const projectText = el('span', { className: 'wb-col__project' });
    const branchText = el('span', { className: 'wb-mono' });
    const branch = el('span', { className: 'wb-col__branch' }, branchIcon(), branchText);
    const barFill = el('i', { className: 'wb-progress__fill' });
    const bar = el('div', { className: 'wb-progress', attrs: { role: 'progressbar', 'aria-label': T.side.contextWord, 'aria-valuemin': '0', 'aria-valuemax': '100' } },
      barFill);
    const ctxValue = el('span');
    const ctxRow = el('div', { className: 'wb-col__ctx' }, bar, ctxValue);
    const rec = { front: c.front, remove: c.remove };
    const front = el('button', { className: 'wb-btn', attrs: { type: 'button', 'aria-describedby': titleId, title: c.front.title ?? '' },
      dataset: { act: 'front', index: String(c.index) } }, icon(SIDE_ICONS.front), el('span', { className: 'wb-btn__label', text: T.side.frontAction }));
    const remove = el('button', { className: 'wb-iconbtn wb-iconbtn--line', attrs: { type: 'button', 'aria-label': T.side.remove,
      title: T.side.remove, 'aria-describedby': titleId }, dataset: { act: 'side-remove', index: String(c.index) } },
    icon(SIDE_ICONS.sideRemove));
    fire(() => rec.front, front);
    fire(() => rec.remove, remove);
    const li = el('li', { className: 'wb-col' }, el('div', { className: 'wb-col__top' }, number, chip), title,
      el('div', { className: 'wb-col__meta' }, icon(SIDE_ICONS.folder), projectText, branch), ctxRow, el('div', { className: 'wb-col__acts' }, front, remove));
    const update = v => {
      rec.front = v.front;
      rec.remove = v.remove;
      const why = v.remove.reason;
      setAttr(remove, 'title', why ?? T.side.remove);
      if (why) {
        setAttr(remove, 'aria-disabled', 'true');
        setAttr(remove, 'aria-description', why);
      } else {
        dropAttr(remove, 'aria-disabled');
        dropAttr(remove, 'aria-description');
      }
      setAttr(li, 'aria-label', v.label);
      setText(number, String(v.index));
      setClass(chip, `wb-chip wb-chip--state wb-st--${v.cls}`);
      setText(chipGlyph, v.icon);
      setClass(chipGlyph, v.spin ? 'wb-icon wb-icon--spin' : 'wb-icon');
      setText(chipText, v.chip);
      setText(title, v.title);
      setAttr(title, 'title', v.title);
      setText(projectText, v.project);
      setText(branchText, v.branch ?? '');
      setHidden(branch, !v.branch);
      setHidden(ctxRow, !v.ctx);
      if (v.ctx) {
        setAttr(bar, 'aria-valuenow', String(v.ctx.percent));
        setClass(barFill, `wb-progress__fill is-${v.ctx.level}`);
        if (barFill.style.getPropertyValue('--wb-pct') !== `${v.ctx.percent}%`) barFill.style.setProperty('--wb-pct', `${v.ctx.percent}%`);
        setText(ctxValue, T.side.percent({ n: v.ctx.percent }));
      }
    };
    update(c);
    return { li, update };
  }

  /** Spalten als ol „Spalten“ in Spaltenfolge (data-count = Zahl der Spalten, gleich breite Karten). */
  function colsPart(list) {
    const node = el('ol', { className: 'wb-cols', attrs: { 'aria-label': T.side.columnsLabel } });
    let shape = null;
    let records = [];
    const update = cols => {
      const next = cols.map(c => c.key).join('|');
      if (next !== shape) {
        shape = next;
        records = cols.map(c => cardPart(c));
        fill(node, records.map(r => r.li));
        setData(node, 'count', String(cols.length));
      }
      cols.forEach((c, i) => records[i].update(c));
    };
    update(list);
    return { node, update };
  }

  return { colsPart };
}

