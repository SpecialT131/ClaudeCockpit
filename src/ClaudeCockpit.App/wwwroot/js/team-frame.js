// team-frame.js – Team-Rahmen und Aufgabenblock der Seitenleiste als DOM
// Zweck: zeichnet einen Rahmen um die Kacheln der Mitglieder eines Teams (Kopf mit Pfeil, Symbol „team“, „Team · ‹n› Mitglieder“ und
//        „‹erledigt›/‹alle› erledigt“, Fortschrittsbalken, Platz für die Mitglieds-Kacheln, Aufgabenblock) und den Aufgabenblock
//        selbst (Zeile „Aufgaben · ‹n› offen · ‹n› in Arbeit · ‹n› erledigt“, aufklappbare Liste, „alle ‹n› erledigt“ mit Symbol check),
//        den agent-tiles.js auch allein oben im Reiter zeigt. Alle Entscheidungen über Texte,
//        Reihenfolge, Zähler und Farben trifft team-format.js; welche Kacheln im Rahmen stehen, agent-tiles.js.
// Stand: 2026-12-06

import { el, onPress, setText, setAttr, dropAttr, setData, setHidden, placeInOrder } from './dom.js';
import { setIcon } from './icons.js';
import { taskListView } from './team-format.js';
import { agentsTexts as T } from './texts/agents.js';

const ARROW = Object.freeze({ size: 'small' });

/** Ein Mausdruck neben den Knöpfen bewegt den Fokus nicht (Knöpfe regelt pointer-focus.js). */
function keepFocusOnPress(root) {
  root.addEventListener('mousedown', ev => {
    for (let node = ev.target; node && node !== root; node = node.parentNode) if (node.tagName === 'BUTTON') return;
    ev.preventDefault();
  });
}

function percent(part, total) {
  return `${Math.round((part / total) * 10000) / 100}%`;
}

/** Fortschrittsbalken: erledigt (--wb-state-done) und in Arbeit (--wb-state-running) als Anteile; ohne Aufgaben verborgen. */
function createProgress() {
  const done = el('span', { className: 'task-progress__done' });
  const active = el('span', { className: 'task-progress__active' });
  const root = el('div', {
    className: 'task-progress', attrs: { role: 'progressbar', 'aria-label': T.team.progressLabel, 'aria-valuemin': '0' },
  }, done, active);
  root.hidden = true;
  const widths = new Map(); // Element → geschriebene Breite
  const width = (node, value) => {
    if (widths.get(node) === value) return;
    widths.set(node, value);
    node.style.setProperty('width', value);
  };
  return {
    root,
    /** @param {{ done: number, inProgress: number, total: number }} progress aus taskListView */
    update(progress) {
      const total = progress && progress.total > 0 ? progress.total : 0;
      setHidden(root, total === 0);
      if (total === 0) return;
      const doneCount = progress.done ?? 0;
      const activeCount = progress.inProgress ?? 0;
      setAttr(root, 'aria-valuemax', String(total));
      setAttr(root, 'aria-valuenow', String(doneCount));
      setAttr(root, 'aria-valuetext', T.team.progressValue({ done: doneCount, total, active: activeCount }));
      width(done, percent(doneCount, total));
      width(active, percent(activeCount, total));
    },
  };
}

/**
 * Aufgabenblock.
 * @param {{ onToggle?: () => void, progress?: boolean, owners?: 'always' | 'auto' }} [options]
 *   onToggle beim Betätigen der Zeile „Aufgaben · …“ (der Aufrufer hält den Aufklappzustand); progress = eigener Balken;
 *   owners 'auto' = Besitzerspalte nur, wenn eine Aufgabe einen Besitzer hat
 * @returns {{ root: HTMLElement, toggle: HTMLButtonElement,
 *   update: (list: object | null, options?: { expanded?: boolean }) => void }} toggle = Zeile „Aufgaben · …“ (verborgen,
 *   wenn alles erledigt ist; ohne Liste ist root verborgen)
 */
export function createTaskBlock({ onToggle, progress = false, owners = 'always' } = {}) {
  const arrow = el('span', { className: 'task-block__arrow', attrs: { 'aria-hidden': 'true' } });
  setIcon(arrow, 'chevronRight', ARROW);
  const label = el('span', { className: 'task-block__label' });
  const toggle = el('button', { className: 'task-block__toggle', attrs: { type: 'button', 'aria-expanded': 'false' } }, arrow, label);
  onPress(toggle, () => { if (onToggle) onToggle(); });
  const bar = progress ? createProgress() : null;
  const doneIcon = el('span', { className: 'task-block__done-icon', attrs: { 'aria-hidden': 'true' } });
  setIcon(doneIcon, 'check', ARROW);
  const doneText = el('span', { className: 'task-block__done-text' });
  const done = el('p', { className: 'task-block__done' }, doneIcon, doneText);
  done.hidden = true;
  const list = el('div', { className: 'task-list', attrs: { role: 'list', 'aria-label': T.team.tasksLabel } });
  list.hidden = true;
  const root = el('div', { className: 'task-block', dataset: { owners: 'false' } }, toggle, bar ? bar.root : null, done, list);
  root.hidden = true;
  keepFocusOnPress(root);

  const rows = new Map(); // Schlüssel → { root, icon, state, text, owner, ownerColor, blocked }

  function rowFor(key) {
    let entry = rows.get(key);
    if (entry) return entry;
    const icon = el('span', { className: 'task-row__icon', attrs: { 'aria-hidden': 'true' } });
    const state = el('span', { className: 'visually-hidden' });
    const text = el('span', { className: 'task-row__text' });
    const node = el('div', { className: 'task-row', attrs: { role: 'listitem' } }, icon, state, text);
    entry = { root: node, icon, state, text, owner: null, ownerColor: null, blocked: null };
    rows.set(key, entry);
    return entry;
  }

  function fillRow(entry, row, showOwners) {
    const { root: node } = entry;
    setData(node, 'id', row.id);
    setData(node, 'status', row.status ?? 'pending');
    setIcon(entry.icon, row.icon);
    setText(entry.state, `${row.stateLabel}: `);
    setText(entry.text, row.text);
    if (showOwners) {
      if (!entry.owner) entry.owner = el('span', { className: 'task-row__owner' });
      if (entry.owner.parentNode !== node) node.insertBefore(entry.owner, entry.blocked);
      setText(entry.owner, row.owner ?? '–');
      const color = row.owner !== null && row.ownerColorVar ? `var(${row.ownerColorVar})` : null;
      if (color !== entry.ownerColor) {
        if (color === null) entry.owner.style.removeProperty('--owner-color');
        else entry.owner.style.setProperty('--owner-color', color);
        entry.ownerColor = color;
      }
    } else if (entry.owner) {
      entry.owner.remove();
      entry.owner = null;
      entry.ownerColor = null;
    }
    if (row.blockedText) {
      if (!entry.blocked) entry.blocked = el('span', { className: 'task-row__blocked' });
      if (entry.blocked.parentNode !== node) node.append(entry.blocked);
      setText(entry.blocked, row.blockedText);
    } else if (entry.blocked) {
      entry.blocked.remove();
      entry.blocked = null;
    }
  }

  function clearRows() {
    if (rows.size === 0) return;
    for (const entry of rows.values()) entry.root.remove();
    rows.clear();
  }

  return {
    root,
    toggle,
    /**
     * @param {{ items: object[], allDone: boolean, total: number } | null} taskList TaskListDto (null = keine Liste)
     * @param {{ expanded?: boolean }} [options] expanded = Liste aufgeklappt (Zustand des Aufrufers)
     */
    update(taskList, { expanded = false } = {}) {
      const view = taskListView(taskList);
      const hasRows = view.rows.length > 0;
      const shown = hasRows || view.allDoneText !== '';
      setHidden(root, !shown);
      if (!shown) {
        clearRows();
        return;
      }
      setText(label, view.countsText);
      setIcon(arrow, expanded ? 'chevronDown' : 'chevronRight', ARROW);
      setAttr(toggle, 'aria-expanded', String(expanded));
      setHidden(toggle, !hasRows);
      setText(doneText, view.allDoneText);
      setHidden(done, view.allDoneText === '');
      if (bar) bar.update(view.progress);
      const showOwners = owners === 'always' || (owners === 'auto' && view.hasOwners);
      setData(root, 'owners', String(showOwners));
      const open = hasRows && expanded;
      setHidden(list, !open);
      if (!open) {
        clearRows();
        return;
      }
      const nodes = [];
      const used = new Set();
      for (const row of view.rows) {
        // Doppelte Nummern (Claude vergibt sie eindeutig) bekommen einen eigenen Schlüssel statt einer geteilten Zeile.
        let key = row.id;
        for (let n = 2; used.has(key); n++) key = `${row.id}#${n}`;
        used.add(key);
        const entry = rowFor(key);
        fillRow(entry, row, showOwners);
        nodes.push(entry.root);
      }
      for (const [key, entry] of rows) {
        if (used.has(key)) continue;
        entry.root.remove();
        rows.delete(key);
      }
      placeInOrder(list, nodes);
    },
  };
}

/**
 * Team-Rahmen.
 * @param {{ onToggle?: () => void, actions?: HTMLElement | null }} [options] onToggle beim Betätigen des Pfeils (der
 *   Aufrufer hält den Zustand); actions = Knöpfe rechts im Kopf (agent-tiles.js: 📌)
 * @returns {{ root: HTMLElement, members: HTMLElement, toggle: HTMLButtonElement, tasksToggle: HTMLButtonElement,
 *   update: (state: { name: string, counter: string, title: string, list: object | null, collapsed?: boolean,
 *   tasksExpanded?: boolean, onTasksToggle?: (() => void) | null }) => void }} toggle = Pfeil im Kopf; tasksToggle = Zeile
 *   „Aufgaben · …“ des Aufgabenblocks
 */
export function createTeamFrame({ onToggle, actions = null } = {}) {
  const arrow = el('span', { className: 'team-frame__arrow', attrs: { 'aria-hidden': 'true' } });
  setIcon(arrow, 'chevronDown', ARROW);
  const symbol = el('span', { className: 'team-frame__symbol', attrs: { 'aria-hidden': 'true' } });
  setIcon(symbol, 'team');
  const name = el('span', { className: 'team-frame__name' });
  const counter = el('span', { className: 'team-frame__counter' });
  counter.hidden = true;
  const toggle = el('button', {
    className: 'team-frame__toggle', attrs: { type: 'button', 'aria-expanded': 'true' },
  }, arrow, symbol, name, counter);
  onPress(toggle, () => { if (onToggle) onToggle(); });
  const head = el('div', { className: 'team-frame__head' }, toggle,
    actions ? el('span', { className: 'team-frame__actions' }, actions) : null);
  const bar = createProgress();
  const members = el('div', { className: 'team-frame__members', attrs: { role: 'list', 'aria-label': T.team.membersLabel } });
  let onTasks = null; // onTasksToggle des letzten update
  const tasks = createTaskBlock({ onToggle: () => { if (onTasks) onTasks(); } });
  const root = el('div', { className: 'team-frame', attrs: { role: 'listitem' } }, head, bar.root, members, tasks.root);
  keepFocusOnPress(root);

  return {
    root,
    members,
    toggle,
    tasksToggle: tasks.toggle,
    update({ name: nameText, counter: counterText, title, list, collapsed = false, tasksExpanded = false, onTasksToggle = null }) {
      onTasks = onTasksToggle;
      setIcon(arrow, collapsed ? 'chevronRight' : 'chevronDown', ARROW);
      setAttr(toggle, 'aria-expanded', String(!collapsed));
      setData(root, 'collapsed', String(collapsed));
      setText(name, nameText);
      setText(counter, counterText);
      setHidden(counter, !counterText);
      if (title) setAttr(toggle, 'title', String(title));
      else dropAttr(toggle, 'title');
      bar.update(taskListView(list).progress);
      setHidden(members, collapsed);
      if (collapsed) setHidden(tasks.root, true);
      else tasks.update(list, { expanded: tasksExpanded });
    },
  };
}
