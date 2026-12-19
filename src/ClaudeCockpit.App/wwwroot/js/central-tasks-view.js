// central-tasks-view.js
// Zweck: baut aus den reinen Regeln (central-tasks-format.js) Knoten nach festen Vorlagen; central-tasks.js verdrahtet sie mit der
//        Seite des Fensters (createTasksPage über die Option view) und dem festen Gerüst in central.html.
// Stand: 2026-12-19

import { ICONS } from './icons.js';
import { dropAttr, el, onPress, setAttr, setClass, setData, setHidden, setText } from './dom.js';
import { TOO_LONG_NOTE } from './detail-markdown.js';
import { HINT_COPIED_MS, HINT_TEXTS, RUNS_SHOWN, moreLabel, runKey, waitingKey } from './tasks-format.js';
import { taskRulesTexts } from './texts/task-rules.js';
import { centralTasksTexts } from './texts/central-tasks.js';
import {
  TASK_FILTERS, TASK_ICONS, TASKS_TEXTS, runDetailView, runRowView, taskDetailView, taskRowView, waitingDetailView,
} from './central-tasks-format.js';

const CV = centralTasksTexts.view;
const icon = (code, cls = 'wb-icon') => el('span', { className: cls, attrs: { 'aria-hidden': 'true' }, text: code });
const runsOf = task => (task && Array.isArray(task.runs) ? task.runs.filter(run => run && typeof run === 'object') : []);
const signatures = new WeakMap(); // Knoten → zuletzt gezeichneter Inhalt (nur bei Änderung neu bauen)

function changed(node, sig) {
  if (signatures.get(node) === sig) return false;
  signatures.set(node, sig);
  return true;
}

/** Knopf frei oder gesperrt (C 6.6): gesperrt fokussierbar, Grund als title und aria-description. */
export function setEnabled(button, enabled, reason, title = null) {
  if (!button) return;
  if (enabled) {
    dropAttr(button, 'aria-disabled');
    dropAttr(button, 'aria-description');
    if (title) setAttr(button, 'title', title);
    else dropAttr(button, 'title');
  } else {
    setAttr(button, 'aria-disabled', 'true');
    setAttr(button, 'title', reason);
    setAttr(button, 'aria-description', reason);
  }
}

/** Text mit dem ersten Treffer der Suche als <mark> (ohne Groß-/Kleinschreibung); ohne Treffer nur der Text. */
export function markText(text, needle) {
  const value = typeof text === 'string' ? text : '';
  const at = needle ? value.toLowerCase().indexOf(needle) : -1;
  if (at < 0) return [value];
  return [value.slice(0, at), el('mark', { className: 'wb-match', text: value.slice(at, at + needle.length) }), value.slice(at + needle.length)]
    .filter(part => part !== '');
}

// ---------- Kopf: Chips, Ausführerzeile, Leisten, Filter (4.2, 4.3, 4.5) ----------

function chip(code, text, extra = '', mono = false, title = text) {
  return el('span', { className: `wb-chip${extra}`, attrs: { title } }, code ? icon(code) : null,
    el('span', { className: mono ? 'wb-chip__text wb-mono' : 'wb-chip__text', text }));
}

/** Chips des Umfangs (4.2): „Alle Projekte“, Projekt mit Pfad, „Ordner der Sitzung …“, „Nebeneinander, ‹n› Ordner“. */
export function drawChips(node, scope) {
  const s = scope && typeof scope === 'object' ? scope : { kind: 'all' };
  if (!changed(node, JSON.stringify(s))) return;
  const chips = [];
  if (s.kind === 'all') chips.push(chip(TASK_ICONS.all, TASKS_TEXTS.allProjects));
  else if (s.kind === 'folder') {
    // der Pfad auch im Tooltip des Projekt-Chips – unter 640 px fällt der Pfad-Chip weg (central-tasks.css).
    chips.push(chip(TASK_ICONS.folder, s.name ?? '', ' wb-chip--project', false, s.path ? `${s.name ?? ''} – ${s.path}` : s.name ?? ''));
    if (s.path) chips.push(chip(null, s.path, ' wb-chip--path', true));
    if (s.title) chips.push(chip(TASK_ICONS.session, TASKS_TEXTS.sessionFolder(s.title)));
  } else if (s.kind === 'side') chips.push(chip(TASK_ICONS.side, TASKS_TEXTS.side(s.count)));
  else if (s.kind === 'unknown') chips.push(s.title ? chip(TASK_ICONS.session, s.title) : chip(TASK_ICONS.folder, TASKS_TEXTS.unknownFolder));
  node.replaceChildren(...chips);
}

/** Ausführerzeile (4.3; kein Live-Bereich): ohne Satz verborgen; reserve hält sie leer mit ihrer Höhe. */
export function drawRunner(node, view, { reserve = false } = {}) {
  setHidden(node, !view && !reserve);
  setText(node, view ? view.text : '');
  if (view && view.title) setAttr(node, 'title', view.title);
  else dropAttr(node, 'title');
}

/** Leisten (4.3): deckend, role="status", nur bei geändertem Inhalt neu gebaut. */
export function drawBars(node, bars, { onAction = () => {} } = {}) {
  const list = Array.isArray(bars) ? bars : [];
  if (!changed(node, JSON.stringify(list))) return;
  node.replaceChildren(...list.map(bar => {
    const body = el('div', { className: 'wb-tarea__notice-body' },
      el('b', { className: 'wb-tarea__notice-title', text: bar.title }),
      bar.text ? ' ' : null,
      bar.text ? el('span', { className: 'wb-tarea__notice-text', text: bar.text }) : null,
      bar.lines.length > 0 ? el('ul', { className: 'wb-tarea__notice-lines' }, ...bar.lines.map(line => el('li', { text: line }))) : null,
      bar.more ? el('span', { className: 'wb-tarea__notice-more', text: bar.more }) : null);
    let action = null;
    if (bar.action) {
      action = el('button', { className: 'wb-btn', attrs: { type: 'button' }, dataset: { act: bar.action.id } }, icon(bar.action.icon),
        el('span', { className: 'wb-btn__label', text: bar.action.label }));
      onPress(action, () => onAction(bar.action.id));
    }
    return el('div', { className: bar.level === 'info' ? 'wb-tarea__notice wb-tarea__notice--info' : 'wb-tarea__notice', attrs: { role: 'status' },
      dataset: { bar: bar.id } }, icon(bar.icon), body, action);
  }));
}

/** Filter (4.5): gewählt mit rollendem tabindex, Zahl nach dem Wort, Name „Aktiv, 4 Aufgaben“; ohne Stand ohne Zahlen. */
export function drawFilter(group, counts, filter) {
  for (const button of Array.from(group.children ?? [])) {
    const value = button.dataset ? button.dataset.filter : null;
    if (!TASK_FILTERS.includes(value)) continue;
    const on = value === filter;
    setAttr(button, 'aria-checked', on ? 'true' : 'false');
    setAttr(button, 'tabindex', on ? '0' : '-1');
    const name = TASKS_TEXTS.filterNames[value];
    const n = counts ? counts[value] : null;
    setAttr(button, 'aria-label', n === null ? name : CV.filterLabel({ name, n }));
    const number = Array.from(button.children).find(c => c.className === 'wb-tarea__n');
    if (number) setText(number, n === null ? '' : String(n));
    const warn = Array.from(button.children).find(c => c.className === 'wb-icon wb-tarea__warn');
    if (warn) {
      setText(warn, TASK_ICONS.warn);
      setHidden(warn, !(n !== null && n > 0 && value === 'review'));
    }
  }
}

function actionButton(action, { onAction, create }) {
  const isNew = action.id === 'new';
  const button = action.primary
    ? el('button', { className: 'wb-btn wb-btn--primary', attrs: { type: 'button' }, dataset: { act: action.id } },
      icon(isNew ? TASK_ICONS.add : TASK_ICONS.all), el('span', { className: 'wb-btn__label', text: action.label }))
    : el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: action.id }, text: action.label });
  if (isNew && create) setEnabled(button, create.enabled, create.reason, create.title);
  onPress(button, () => {
    if (button.getAttribute('aria-disabled') === 'true') return;
    onAction(action.id);
  });
  return button;
}

/** Leerer Zustand in der Liste (4.11): Satz fett, Text, Textknopf; Filter und Suche ohne Treffer als role="status". */
export function drawListEmpty(node, view, { onAction = () => {}, create = null } = {}) {
  setHidden(node, !view);
  if (!changed(node, JSON.stringify([view, view && view.action && view.action.id === 'new' ? create : null]))) return;
  if (view && view.status) setAttr(node, 'role', 'status');
  else dropAttr(node, 'role');
  if (!view) {
    node.replaceChildren();
    return;
  }
  node.replaceChildren(...[el('b', { className: 'wb-tarea__empty-title', text: view.title }),
    view.text ? el('span', { className: 'wb-tarea__empty-text', text: view.text }) : null,
    view.action ? actionButton(view.action, { onAction, create }) : null].filter(Boolean)); // nie null an replaceChildren (wäre Text „null“)
}

/** Leerer Zustand über die ganze Breite (4.11; Muster C 6.8): „Noch keine Aufgaben“, „Ordner unbekannt“. */
export function drawWide(node, view, { onAction = () => {}, create = null } = {}) {
  if (!changed(node, JSON.stringify([view, view && view.action && view.action.id === 'new' ? create : null]))) return;
  if (!view) {
    node.replaceChildren();
    return;
  }
  node.replaceChildren(el('div', { className: 'wb-empty' }, icon(view.icon, 'wb-icon wb-icon--large'),
    el('h2', { className: 'wb-empty__title', text: view.title }),
    el('p', { className: 'wb-empty__text', text: view.text }),
    view.action ? el('div', { className: 'wb-actions' }, actionButton(view.action, { onAction, create })) : null,
    view.note ? el('p', { className: 'wb-hint', text: view.note }) : null));
}

// ---------- Zeilen (4.5, 8) ----------

/**
 * Zeilen der Liste für createTasksPage (Vertrag im Kopf). Die Seite setzt data-key, tabindex und aria-selected.
 */
export function createTaskRows({ context, onLive = () => {} }) {
  const runEntries = new Map(); // Aufgabe mit mehr als RUNS_SHOWN Läufen → (Schlüssel → Eintrag ihrer Laufzeilen)
  const showAllOf = new Map(); // Aufgabe → alle Läufe gezeigt (aus der Zeile „weitere“)
  const live = new Map(); // Aufgabe → Eintrag einer zugeklappten Aufgabe mit laufendem letzten Lauf

  /** Läufe und „alle gezeigt“ von Aufgaben, die nicht mehr in der Liste stehen (gelöscht), vergessen. */
  function forgetGone(positions) {
    if (!(positions instanceof Map)) return;
    for (const taskId of [...runEntries.keys()]) if (!positions.has(taskId)) runEntries.delete(taskId);
    for (const taskId of [...showAllOf.keys()]) if (!positions.has(taskId)) showAllOf.delete(taskId);
  }

  function createTask(row, ctx) {
    const twisty = el('span', { className: 'wb-trow__twisty', attrs: { 'aria-hidden': 'true' } }, el('span', { className: 'wb-icon' }));
    const parts = {
      twisty,
      icon: el('span', { className: 'wb-icon wb-trow__icon', attrs: { 'aria-hidden': 'true' } }),
      name: el('span', { className: 'wb-trow__name' }),
      review: el('span', { className: 'wb-tmark wb-tmark--review', attrs: { 'aria-hidden': 'true' } }, icon(TASK_ICONS.review), TASKS_TEXTS.review),
      hit: el('span', { className: 'wb-tmark wb-tmark--hit', attrs: { 'aria-hidden': 'true' }, text: TASKS_TEXTS.promptHit }),
      next: el('span', { className: 'wb-trow__next' }),
      desc: el('span', { className: 'wb-trow__desc' }),
      projName: el('span', { className: 'wb-trow__projname' }),
      claude: el('span', { className: 'wb-tmark wb-tmark--claude', attrs: { 'aria-hidden': 'true' } }, icon(TASK_ICONS.claude), TASKS_TEXTS.byClaude),
      lastIcon: el('span', { className: 'wb-icon' }),
      lastWord: el('span', { className: 'wb-trow__lw' }),
      lastTime: el('span', { className: 'wb-trow__lt' }),
      dot: el('span', { className: 'wb-trow__dot', attrs: { 'aria-hidden': 'true' } }),
    };
    parts.proj = el('span', { className: 'wb-trow__proj' }, icon(TASK_ICONS.folder), parts.projName);
    parts.last = el('span', { className: 'wb-trow__last', attrs: { 'aria-hidden': 'true' } }, parts.lastIcon, parts.lastWord, parts.lastTime);
    for (const hidden of [parts.review, parts.hit, parts.proj, parts.claude, parts.last, parts.dot]) hidden.hidden = true;
    const li = el('li', { className: 'wb-trow wb-trow--task', attrs: { role: 'treeitem', 'aria-level': '1', 'aria-selected': 'false', tabindex: '-1' } },
      el('span', { className: 'wb-trow__l1' }, twisty, parts.icon, parts.name, parts.review, el('span', { className: 'wb-flex' }), parts.next),
      el('span', { className: 'wb-trow__l2' }, parts.hit, parts.desc, parts.proj, parts.claude, el('span', { className: 'wb-flex' }), parts.last, parts.dot));
    const entry = { li, kind: 'task', parts, row, twisty: null, nameSig: null };
    // Pfeil klappt nur: eigener Klick, der Klick der Seite (wählen) kommt nicht an.
    twisty.addEventListener('click', ev => {
      ev.stopPropagation();
      if (entry.row.expanded !== null && entry.row.expanded !== undefined) ctx.toggle(entry.row.taskId);
    });
    li.addEventListener('dblclick', ev => {
      if (ev && twisty.contains(ev.target)) return; // die zwei Klicks am Pfeil haben schon geklappt
      if (entry.row.expanded !== null && entry.row.expanded !== undefined) ctx.toggle(entry.row.taskId);
    });
    return entry;
  }

  function createRun(row) {
    const parts = {
      symIcon: el('span', { className: 'wb-icon' }),
      when: el('span', { className: 'wb-trow__when' }),
      state: el('span', { className: 'wb-trow__state' }),
      sum: el('span', { className: 'wb-trow__sum' }),
      dur: el('span', { className: 'wb-trow__dur' }),
      dot: el('span', { className: 'wb-trow__dot', attrs: { 'aria-hidden': 'true' } }),
      note: el('span', { className: 'wb-trow__note' }),
    };
    parts.sym = el('span', { className: 'wb-trow__sym', attrs: { 'aria-hidden': 'true' } }, parts.symIcon);
    for (const hidden of [parts.dur, parts.dot, parts.note]) hidden.hidden = true;
    const li = el('li', { className: `wb-trow wb-trow--${row.kind}`, attrs: { role: 'treeitem', 'aria-level': '2', 'aria-selected': 'false', tabindex: '-1' } },
      parts.sym, parts.when, parts.state, parts.sum, parts.dur, parts.dot, parts.note);
    return { li, kind: row.kind, parts, row, twisty: null, sumSig: null };
  }

  function createMore(row) {
    const label = el('span', { className: 'wb-trow__more' });
    const li = el('li', { className: 'wb-trow wb-trow--more', attrs: { role: 'treeitem', 'aria-level': '2', 'aria-selected': 'false', tabindex: '-1' } },
      icon(TASK_ICONS.more), label);
    return { li, kind: 'more', parts: { label }, row, twisty: null };
  }

  /** Stelle und Zahl einer Zeile der Ebene 2 (Läufe einer Aufgabe, dahinter „weitere“). */
  function levelTwo(row) {
    const runs = runsOf(row.task);
    const all = showAllOf.get(row.taskId) === true;
    const size = runs.length <= RUNS_SHOWN ? runs.length : (all ? runs.length : RUNS_SHOWN) + 1;
    if (row.kind === 'more') return { pos: size, size };
    return { pos: Math.max(1, runs.indexOf(row.run) + 1), size };
  }

  function place(li, pos, size) {
    setAttr(li, 'aria-posinset', String(pos));
    setAttr(li, 'aria-setsize', String(size));
  }

  function updateTask(entry, row, ctx) {
    const { li, parts } = entry;
    const c = context();
    forgetGone(c.positions);
    const nowMs = ctx.now();
    const collapsed = row.expanded === false;
    const v = taskRowView(row.task, { nowMs, project: c.showProject ? c.projectOf(row.task) : null, collapsed, unseen: ctx.hiddenUnseen(row),
      needle: c.needle });
    setHidden(parts.hit, !v.promptHit);
    const hasRuns = row.expanded !== null && row.expanded !== undefined;
    setText(parts.twisty.firstChild, hasRuns ? (row.expanded ? TASK_ICONS.expanded : TASK_ICONS.collapsed) : '');
    if (hasRuns) setAttr(li, 'aria-expanded', String(row.expanded));
    else dropAttr(li, 'aria-expanded');
    setText(parts.icon, v.icon);
    setData(parts.icon, 'tone', v.tone);
    const nameSig = `${v.name}\u0000${c.needle}`;
    if (entry.nameSig !== nameSig) {
      entry.nameSig = nameSig;
      parts.name.replaceChildren(...markText(v.name, c.needle));
    }
    setHidden(parts.review, !v.review);
    setText(parts.next, v.next.text);
    setData(parts.next, 'muted', String(v.next.muted));
    setText(parts.desc, v.describe);
    if (v.describe) setAttr(parts.desc, 'title', v.describe);
    else dropAttr(parts.desc, 'title');
    setHidden(parts.proj, v.project === null);
    setText(parts.projName, v.project ?? '');
    if (v.project !== null && typeof row.task.folder === 'string') setAttr(parts.proj, 'title', row.task.folder);
    else dropAttr(parts.proj, 'title');
    setHidden(parts.claude, v.claude === null);
    if (v.claude) setAttr(parts.claude, 'title', v.claude.title);
    else dropAttr(parts.claude, 'title');
    setHidden(parts.last, v.last === null);
    if (v.last) {
      setClass(parts.last, `wb-trow__last wb-st--${v.last.tone}`);
      setText(parts.lastIcon, v.last.icon);
      setClass(parts.lastIcon, v.last.running ? 'wb-icon wb-icon--spin' : 'wb-icon');
      setText(parts.lastWord, v.last.word);
      setText(parts.lastTime, v.last.when);
    }
    const unseen = ctx.hiddenUnseen(row);
    setHidden(parts.dot, !unseen);
    setAttr(li, 'aria-label', v.label);
    setAttr(li, 'title', v.title);
    const pos = c.positions instanceof Map ? c.positions.get(row.taskId) ?? 1 : 1;
    place(li, pos, c.positions instanceof Map ? Math.max(c.positions.size, pos) : pos);
    if (v.last && v.last.running) {
      const wasLive = live.has(row.taskId);
      live.set(row.taskId, entry);
      if (!wasLive) onLive();
    } else live.delete(row.taskId);
  }

  function updateRun(entry, row, ctx) {
    const { li, parts } = entry;
    const v = runRowView(row.run, row.task, ctx.now());
    setClass(li, `wb-trow wb-trow--${row.kind}${v.note ? ' wb-trow--note' : ''}`);
    setClass(parts.sym, `wb-trow__sym wb-st--${v.tone}`);
    setText(parts.symIcon, v.icon);
    setClass(parts.symIcon, v.running ? 'wb-icon wb-icon--spin' : 'wb-icon');
    setText(parts.when, v.when);
    setText(parts.state, v.word);
    setClass(parts.state, `wb-trow__state wb-st--${v.tone}`);
    const sumSig = v.tool !== null ? `tool:${v.tool}` : `text:${v.summary ?? ''}`;
    if (entry.sumSig !== sumSig) {
      entry.sumSig = sumSig;
      if (v.tool !== null) parts.sum.replaceChildren(el('code', { className: 'wb-trow__tool', text: v.tool }));
      else parts.sum.replaceChildren(...(v.summary ? [v.summary] : []));
    }
    setHidden(parts.dur, !v.duration);
    setText(parts.dur, v.duration ?? '');
    setHidden(parts.dot, !v.unseen);
    setHidden(parts.note, !v.note);
    setText(parts.note, v.note ?? '');
    setAttr(li, 'aria-label', v.label);
    setAttr(li, 'title', v.title);
    const at = levelTwo(row);
    place(li, at.pos, at.size);
    // Nur Aufgaben mit „weitere“ brauchen die Laufzeilen später (ihre Zahl hängt davon ab, ob alle gezeigt sind).
    if (runsOf(row.task).length > RUNS_SHOWN) {
      if (!runEntries.has(row.taskId)) runEntries.set(row.taskId, new Map());
      runEntries.get(row.taskId).set(row.key, entry);
    }
  }

  /** Schlüssel der Laufzeilen einer Aufgabe wie taskRows. */
  function runKeys(task, taskId) {
    const keys = new Set();
    let waiting = 0;
    for (const run of runsOf(task)) keys.add(typeof run.runId === 'string' && run.runId !== '' ? runKey(taskId, run.runId) : waitingKey(taskId, waiting++));
    return keys;
  }

  function updateMore(entry, row) {
    setText(entry.parts.label, moreLabel(row));
    setAttr(entry.li, 'aria-label', moreLabel(row));
    const all = row.count === 0;
    const was = showAllOf.get(row.taskId) === true;
    showAllOf.set(row.taskId, all);
    const at = levelTwo(row);
    place(entry.li, at.pos, at.size);
    const mine = runEntries.get(row.taskId);
    if (!mine) return;
    const current = runKeys(row.task, row.taskId);
    for (const key of [...mine.keys()]) if (!current.has(key)) mine.delete(key); // aufgeräumte Läufe vergessen
    if (was === all) return;
    // Die Läufe dieser Aufgabe wurden vor „weitere“ gezeichnet: ihre Zahl jetzt nachführen.
    for (const other of mine.values()) place(other.li, levelTwo(other.row).pos, at.size);
  }

  return {
    create(row, ctx) {
      return row.kind === 'task' ? createTask(row, ctx) : row.kind === 'more' ? createMore(row) : createRun(row);
    },
    update(entry, row, ctx) {
      entry.row = row;
      if (row.kind === 'task') updateTask(entry, row, ctx);
      else if (row.kind === 'more') updateMore(entry, row);
      else updateRun(entry, row, ctx);
    },
    /** Anzahl der gemerkten Aufgaben und Laufzeilen. */
    tracked() {
      let runs = 0;
      for (const mine of runEntries.values()) runs += mine.size;
      return { tasks: runEntries.size, runs };
    },
    /** „läuft seit“ in zugeklappten Aufgaben (der Takt der Seite frischt nur Laufzeilen auf); vergisst entfernte Zeilen. */
    liveTick(nowMs) {
      for (const [taskId, entry] of [...live]) {
        const runs = runsOf(entry.row.task);
        if (!entry.li.isConnected || entry.row.expanded !== false || runs.length === 0 || runs[0].state !== 'running') {
          live.delete(taskId);
          continue;
        }
        setText(entry.parts.lastWord, runRowView(runs[0], entry.row.task, nowMs).word);
      }
    },
    /** Gibt es eine zugeklappte Aufgabe mit laufendem letzten Lauf? (Neue Zeilen hängen erst nach dem Zeichnen im Baum.) */
    hasLive() {
      return live.size > 0;
    },
  };
}

// ---------- Detail ----------

/** Text des Knopfs „Im Gespräch fortsetzen“ bzw. „Startet …“. */
export function setStarting(button, starting) {
  if (!button) return;
  const label = Array.from(button.children ?? []).find(c => c.className === 'wb-btn__label') ?? null;
  if (label) setText(label, starting ? DETAIL_WORDS.starting : DETAIL_WORDS.continue);
  if (starting) setAttr(button, 'aria-busy', 'true');
  else dropAttr(button, 'aria-busy');
}

const DETAIL_WORDS = Object.freeze({
  continue: centralTasksTexts.detail.goOn, starting: CV.starting, prompt: CV.prompt, more: CV.more, less: CV.less,
  loading: CV.loading, gone: CV.gone, running: CV.running, empty: CV.empty,
});

const PROMPT_ID = 'central-tasks-prompt';
const PROMPT_TITLE_ID = 'central-tasks-prompt-title';
const BACK_ICON = '\uE72B';
const DENIED_ICON = '\uE72E';
const CHEVRON = '\uE76C';

const spinClass = spin => (spin ? 'wb-icon wb-icon--spin' : 'wb-icon');

/** Chips des Kopfs; die Aufgabe färbt den Zustand über data-tone, der Lauf über wb-st--‹Ton›. Gibt die Textknoten mit zurück. */
function chipRow(list, run) {
  const texts = [];
  const node = el('div', { className: 'wb-chips' }, ...list.map(c => {
    const label = el('span', { className: 'wb-chip__text', text: c.text });
    texts.push(label);
    return el('span', { className: c.state ? (run ? `wb-chip wb-chip--state wb-st--${c.tone}` : 'wb-chip wb-chip--state') : 'wb-chip',
      attrs: { title: c.title ?? c.text }, dataset: c.state && !run ? { tone: c.tone } : undefined }, icon(c.icon, spinClass(c.spin)), label);
  }));
  return { node, texts };
}

function headOf(v, run) {
  const chips = chipRow(v.chips ?? [], run);
  const badge = el('span', { className: run ? `wb-d__badge wb-st--${v.tone}` : 'wb-d__badge', attrs: { 'aria-hidden': 'true' },
    dataset: run ? undefined : { tone: v.tone } }, icon(v.icon, spinClass(v.spin)));
  const title = v.title ?? v.name ?? '';
  return { node: el('div', { className: 'wb-d__head' }, badge, el('div', { className: 'wb-d__heading' },
    el('h2', { className: 'wb-d__title', text: title, attrs: { title } }), chips.node)), chips };
}

function calloutOf(c, lock = false, onAction = null) {
  if (!c) return null;
  let action = null;
  if (c.action && typeof onAction === 'function') {
    // „Auftrag prüfen“ als Textknopf im Kasten.
    action = el('button', { className: 'wb-linkbtn wb-tarea__review', text: c.action.label, attrs: { type: 'button' }, dataset: { act: c.action.act } });
    onPress(action, () => onAction(c.action.act));
  }
  return el('div', { className: `wb-callout wb-callout--${c.level}` }, icon(c.icon),
    el('div', { className: 'wb-callout__body' }, el('b', { className: 'wb-callout__title', text: c.title }),
      // Bei „bitte prüfen“ trägt der Satz die Sperre und den Fokus eines weichenden „Erlauben …“.
      el('p', { className: lock ? 'wb-callout__text wb-tarea__lock' : 'wb-callout__text', text: c.text, attrs: lock ? { tabindex: '-1' } : undefined }),
      action ? el('p', { className: 'wb-tarea__calloutact' }, action) : null));
}

/** Fakten als dl (Beschriftung | Wert); values = Beschriftung → Knoten des Werts (zum Nachführen ohne Neubau). */
function factsOf(list) {
  const items = [];
  const values = new Map();
  for (const f of list) {
    items.push(el('dt', { text: f.label }));
    const cls = [f.mono ? 'wb-mono' : '', f.muted ? 'wb-muted' : ''].filter(Boolean).join(' ');
    const value = Array.isArray(f.rules)
      ? el('span', { className: 'wb-tarea__rules wb-mono' }, ...f.rules.map(rule => el('span', { text: rule })))
      : el('span', { className: cls || undefined, text: f.value });
    values.set(f.key ?? f.label, value);
    items.push(el('dd', {}, value));
  }
  return { node: el('dl', { className: 'wb-facts wb-tarea__facts' }, ...items), values };
}

function figuresOf(list) {
  const values = [];
  const node = el('div', { className: 'wb-figures', attrs: { role: 'group', 'aria-label': CV.figures } }, ...list.map(f => {
    const value = el('div', { className: f.text ? 'wb-fig__v wb-tarea__figtext' : 'wb-fig__v', text: f.value, attrs: { title: f.value } });
    values.push(value);
    return el('div', { className: 'wb-fig' }, el('div', { className: 'wb-fig__k', text: f.label }), value, el('div', { className: 'wb-fig__s', text: f.sub }));
  }));
  return { node, values };
}

/** Zeile der Regeln einer Ablehnung; ohne Regel „Kein Vorschlag …“ (der Host liefert rules immer als Liste). */
function ruleLineOf(d) {
  const T = HINT_TEXTS;
  if (d.rules.length === 0) {
    return el('div', { className: 'wb-tarea__drule wb-tarea__drule--none', text: d.folderChange ? taskRulesTexts.denial.folderNone : taskRulesTexts.denial.none });
  }
  const label = d.folderChange ? T.rest : d.rules.length === 1 ? T.one : T.many;
  const parts = [el('span', { className: 'wb-tarea__dlabel', text: label })];
  d.rules.forEach((rule, i) => {
    if (i > 0) parts.push(', ');
    parts.push(el('code', { className: 'wb-tarea__code', text: rule }));
  });
  return el('div', { className: 'wb-tarea__drule' }, ...parts);
}

const NOTE_ICON = { covered: ICONS.warn, connector: ICONS.info }; // aus icons.js

/**
 * Zeilen unter der Regelzeile einer Ablehnung: breiter (Regeln in code), trotz
 * Regel (Warnung), Konnektor (Hinweis), Begründung von Claude Code (eigener span mit lang="en"); alles nur als Text. Ohne notes keine Zeilen.
 */
function noteLinesOf(notes) {
  const D = taskRulesTexts.denial;
  return (Array.isArray(notes) ? notes : []).map(note => {
    const cls = `wb-tarea__dnoteline wb-tarea__dnoteline--${note.kind}`;
    if (note.kind === 'broader') {
      const parts = [el('span', { className: 'wb-tarea__dlabel', text: note.text })];
      note.rules.forEach((rule, i) => {
        if (i > 0) parts.push(', ');
        parts.push(el('code', { className: 'wb-tarea__code', text: rule }));
      });
      return el('div', { className: cls }, ...parts);
    }
    if (note.kind === 'reason') {
      return el('div', { className: cls }, D.reason, el('span', { className: 'wb-tarea__dreason', text: note.text, attrs: { lang: 'en' } }));
    }
    return el('div', { className: cls }, icon(NOTE_ICON[note.kind]), el('span', { text: note.text }));
  });
}
/** Kasten „Auftrag anpassen statt erlauben“ mit „Hinweis kopieren“; der Host schreibt nur in die Zwischenablage (hooks.copy). */
function hintBoxOf(hint, copy) {
  const T = HINT_TEXTS;
  const button = el('button', { className: 'wb-btn', text: T.copy, attrs: { type: 'button' }, dataset: { act: 'copy-hint' } });
  let timer = null;
  onPress(button, () => {
    copy(hint);
    setText(button, T.copied);
    if (timer !== null) clearTimeout(timer);
    timer = setTimeout(() => { timer = null; if (button.isConnected) setText(button, T.copy); }, HINT_COPIED_MS); // endet still, wenn der Knopf weg ist
  });
  return el('div', { className: 'wb-tarea__hint', attrs: { role: 'note' } },
    el('strong', { className: 'wb-tarea__hinttitle', text: T.title }),
    el('p', { className: 'wb-tarea__hinttext', text: taskRulesTexts.denial.hintBody }),
    el('div', { className: 'wb-tarea__hintact' }, button,
      el('details', { className: 'wb-tarea__hintmore' },
        el('summary', { className: 'wb-tarea__hintsum', text: T.show }),
        el('pre', { className: 'wb-tarea__pre', text: hint }))));
}

const sectionOf = (title, ...children) => el('section', { className: 'wb-tarea__dsec' }, el('h3', { className: 'wb-h2 wb-tarea__h3', text: title }), ...children);

/**
 * Detail der Wahl für die Option view.detail von createTasksPage (Vertrag im Kopf). hooks = { projectOf(task) → Name | null,
 * showProject() → bool, runner() → Text | null, continueRun() → bool, busy(key) → bool, more(button, ev), promptOpen(taskId) → bool,
 * togglePrompt(taskId) → bool, continueButton(button | null, key | null), review(taskId), shown(taskId | null), copy(text) }.
 */
export function createTaskDetail(hooks) {
  const runner = () => (typeof hooks.runner === 'function' ? hooks.runner() : null);

  function buttonsOf(list, ctx, { key = null } = {}) {
    let goOn = null;
    const made = list.map(b => {
      const button = el('button', { className: b.menu ? 'wb-btn wb-btn--subtle wb-btn--icon' : b.primary ? 'wb-btn wb-btn--primary' : 'wb-btn',
        attrs: { type: 'button' }, dataset: { act: b.act } }, icon(b.icon), b.menu ? null : el('span', { className: 'wb-btn__label', text: b.label }));
      if (b.menu) {
        setAttr(button, 'aria-label', b.label);
        setAttr(button, 'aria-haspopup', 'menu');
        setAttr(button, 'aria-expanded', 'false');
      }
      setEnabled(button, b.reason === null || b.reason === undefined, b.reason, b.title);
      if (b.act === 'continue') {
        goOn = button;
        setStarting(button, key !== null && hooks.busy(key) === true);
      }
      onPress(button, ev => {
        if (button.getAttribute('aria-disabled') === 'true') return;
        act(b.act, button, ev, ctx);
      });
      return button;
    });
    // „Im Explorer zeigen“ und „Weitere Aktionen“ brechen nur zusammen um – „…“ steht nie allein in einer Zeile.
    const last = made.length - 1;
    const paired = last >= 1 && list[last].menu && list[last - 1].act === 'reveal';
    const node = el('div', { className: 'wb-actions' }, ...(paired
      ? [...made.slice(0, last - 1), el('span', { className: 'wb-tarea__actgroup' }, made[last - 1], made[last])] : made));
    return { node, goOn };
  }

  function act(name, button, ev, ctx) {
    switch (name) {
      case 'run-now': ctx.act.runNow(); break;
      case 'activate':
      case 'pause': ctx.act.togglePause(); break;
      case 'stop': ctx.act.stop(); break;
      case 'edit': ctx.act.edit(); break;
      case 'review': ctx.act.review(); break; // öffnet den Prüf-Dialog der gewählten Aufgabe, sendet nichts
      case 'reveal': ctx.act.openFolder(); break;
      case 'allow': ctx.act.allow(); break;
      case 'continue': hooks.continueRun(); break;
      case 'more': hooks.more(button, ev); break;
      default: break;
    }
  }

  function backOf(label, ctx) {
    // der Name nennt das Ziel („Zur Aufgabe: ‹Name›“); sichtbar bleibt der Name wie in 4.7.
    const button = el('button', { className: 'wb-tarea__back', attrs: { type: 'button', title: CV.backTitle, 'aria-label': CV.backLabel({ name: label }) },
      dataset: { act: 'to-task' } }, icon(BACK_ICON), el('span', { className: 'wb-tarea__backname', text: label }));
    onPress(button, () => ctx.act.toTask());
    return button;
  }

  function nothing() {
    return [el('div', { className: 'wb-empty wb-tarea__nothing' }, icon(TASK_ICONS.area, 'wb-icon wb-icon--large'),
      el('h2', { className: 'wb-empty__title', text: TASKS_TEXTS.nothingTitle }),
      el('p', { className: 'wb-empty__text', text: TASKS_TEXTS.nothingText }))];
  }

  function taskNodes(model, ctx) {
    const task = model.task;
    const v = taskDetailView(task, { nowMs: ctx.now(), project: hooks.showProject() ? hooks.projectOf(task) : null, actions: model.actions,
      runner: runner() });
    const head = headOf(v, false);
    const actions = buttonsOf(v.buttons, ctx);
    const open = v.prompt.clamp && hooks.promptOpen(task.id) === true;
    const promptClass = () => {
      if (v.prompt.review) return 'wb-tarea__prompt wb-tarea__prompt--review';
      return v.prompt.clamp && hooks.promptOpen(task.id) !== true ? 'wb-tarea__prompt wb-tarea__prompt--clamped' : 'wb-tarea__prompt';
    };
    const prompt = el('p', { className: promptClass(), text: v.prompt.text, attrs: { id: PROMPT_ID } });
    // ein Absatz darf keinen Namen tragen – die Gruppe „Auftrag“ ist Name und Fokusziel („Auftrag prüfen“).
    const promptBox = el('div', { className: 'wb-tarea__promptbox', attrs: { role: 'group', 'aria-labelledby': PROMPT_TITLE_ID, tabindex: '-1' } }, prompt);
    let more = null;
    if (v.prompt.clamp) {
      more = el('button', { className: 'wb-linkbtn wb-tarea__more', text: open ? DETAIL_WORDS.less : DETAIL_WORDS.more,
        attrs: { type: 'button', 'aria-expanded': String(open), 'aria-controls': PROMPT_ID }, dataset: { act: 'prompt-more' } }); // data-act: Kennung für den Fokus
      // „Mehr zeigen“ an Ort und Stelle (wie C 6.6): kein Neubau, der Fokus bleibt auf dem Knopf.
      onPress(more, () => {
        const now = hooks.togglePrompt(task.id) === true;
        setClass(prompt, promptClass());
        setText(more, now ? DETAIL_WORDS.less : DETAIL_WORDS.more);
        setAttr(more, 'aria-expanded', String(now));
      });
    }
    hooks.continueButton(null, null);
    return [el('section', { className: 'wb-d wb-tarea__d', attrs: { role: 'region', 'aria-label': v.label } },
      head.node, calloutOf(v.callout), actions.node,
      el('h3', { className: 'wb-h2 wb-tarea__h3', text: DETAIL_WORDS.prompt, attrs: { id: PROMPT_TITLE_ID } }), promptBox, more,
      factsOf(v.facts).node)];
  }

  function resultOf(v, detail, ctx) {
    const box = el('div', { className: 'wb-tarea__result' });
    ctx.setResultEl(box);
    if (v.result.state !== 'text') {
      box.append(el('p', { className: 'wb-tarea__rstate', text: v.result.state === 'running' ? DETAIL_WORDS.running : DETAIL_WORDS.empty }));
      return box;
    }
    // Claudes Ergebnis nur über markdown-dom.js (createDetailMarkdownDom der Seite, Links nur http(s)); sonst als Text.
    const entry = ctx.markdown.prepare('result', `${detail.taskId}/${detail.runId}`, v.result.text, []);
    if (entry && entry.node) {
      ctx.markdown.attach(box, [entry.node]);
      return box;
    }
    box.replaceChildren(...[entry && entry.tooLong ? el('p', { className: 'wb-tarea__rstate', text: TOO_LONG_NOTE }) : null,
      el('pre', { className: 'wb-tarea__pre', text: v.result.text })].filter(Boolean));
    return box;
  }

  function runNodes(model, ctx) {
    const { task, detail } = model;
    const key = runKey(detail.taskId, detail.runId);
    const v = runDetailView({ task, run: model.run, detail, actions: model.actions, nowMs: ctx.now(), runner: runner() });
    const head = headOf(v, true);
    const actions = buttonsOf(v.buttons, ctx, { key });
    hooks.continueButton(actions.goOn, key);
    const figures = figuresOf(v.figures);
    const facts = factsOf(v.facts);
    const parts = [backOf(v.back.label, ctx), head.node, calloutOf(v.callout, v.lock, () => hooks.review(task.id)), actions.node, figures.node, facts.node];
    if (v.denials.length > 0) {
      // cd-Hinweis: mit Befehl der ganze Befehl als Text im pre (statt des Ziels), dazu die Regeln je Teil; der Kasten steht unter der Liste.
      parts.push(sectionOf(CV.denied({ n: v.denials.length }), el('ul', { className: 'wb-tarea__denials' }, ...v.denials.map(d => el('li', { className: 'wb-tarea__denial' },
        el('div', { className: 'wb-tarea__dtool' }, icon(DENIED_ICON), el('code', { className: 'wb-tarea__code', text: d.tool })),
        d.command ? el('pre', { className: 'wb-tarea__dcmd', text: d.command }) : d.detail ? el('div', { className: 'wb-tarea__ddetail', text: d.detail }) : null,
        ruleLineOf(d), ...noteLinesOf(d.notes)))),
        v.folderHint ? hintBoxOf(v.folderHint, text => { if (typeof hooks.copy === 'function') hooks.copy(text); }) : null));
    }
    if (v.errorText) parts.push(sectionOf(CV.errorMessage, el('pre', { className: 'wb-tarea__pre', text: v.errorText })));
    if (v.claudeError) parts.push(sectionOf(CV.claudeMessage, el('pre', { className: 'wb-tarea__pre', text: v.claudeError })));
    parts.push(sectionOf(CV.result, resultOf(v, detail, ctx)));
    if (v.mcp) {
      parts.push(el('details', { className: 'wb-tarea__mcp' },
        el('summary', { className: 'wb-tarea__mcpsum' }, icon(CHEVRON, 'wb-icon wb-tarea__chev'), el('h3', { className: 'wb-tarea__mcph', text: CV.mcp }),
          el('span', { className: 'wb-tarea__mcpsub', text: v.mcp.summary })),
        el('ul', { className: 'wb-tarea__mcplist' }, ...v.mcp.items.map(item => el('li', { className: 'wb-tarea__mcpitem' },
          el('span', { className: `wb-tarea__mcpsym wb-st--${item.tone}`, attrs: { 'aria-hidden': 'true' } }, icon(item.icon)),
          el('span', { className: 'wb-tarea__mcpname', text: item.name }),
          el('span', { className: `wb-tarea__mcpword wb-st--${item.tone}`, text: item.word }))))));
    }
    if (v.spin) {
      // „läuft seit“ im Chip und in der Kennzahl je Takt der Seite, ohne Neubau (nur gezeigt und bei aktiver Zentrale; 7).
      ctx.setLive(current => {
        if (!current || !current.detail || current.detail.state !== 'running') return;
        const fresh = runDetailView({ task: current.task, run: current.run, detail: current.detail, actions: current.actions, nowMs: ctx.now(), runner: runner() });
        setText(head.chips.texts[0], fresh.chips[0].text);
        setText(figures.values[0], fresh.figures[0].value);
        setAttr(figures.values[0], 'title', fresh.figures[0].value);
        const tool = fresh.facts.find(f => f.key === 'lastTool');
        if (tool && facts.values.has(tool.key)) setText(facts.values.get(tool.key), tool.value);
      });
    }
    return [el('section', { className: 'wb-d wb-tarea__d', attrs: { role: 'region', 'aria-label': v.label } }, ...parts)];
  }

  /** Lauf ohne Detail (lädt) bzw. weg: Kopf aus der Zeile der Liste mit dem Satz. */
  function pendingNodes(model, ctx) {
    hooks.continueButton(null, null);
    const task = model.task;
    const back = backOf(typeof task.name === 'string' ? task.name : '', ctx);
    if (model.kind === 'gone' || !model.run) {
      return [el('section', { className: 'wb-d wb-tarea__d', attrs: { role: 'region', 'aria-label': CV.runLabel({ name: typeof task.name === 'string' ? task.name : '' }) } },
        back, el('p', { className: 'wb-tarea__dnote', text: model.kind === 'gone' ? DETAIL_WORDS.gone : DETAIL_WORDS.loading,
          attrs: model.kind === 'gone' ? undefined : { role: 'status' } }))];
    }
    const v = runDetailView({ task, run: model.run, detail: null, actions: model.actions, nowMs: ctx.now(), runner: runner() });
    const head = headOf(v, true);
    if (v.spin) {
      ctx.setLive(current => {
        if (!current || !current.run || current.run.state !== 'running') return;
        setText(head.chips.texts[0], runDetailView({ task: current.task, run: current.run, nowMs: ctx.now() }).chips[0].text);
      });
    }
    return [el('section', { className: 'wb-d wb-tarea__d', attrs: { role: 'region', 'aria-label': v.label } },
      back, head.node, el('p', { className: 'wb-tarea__dnote', text: DETAIL_WORDS.loading, attrs: { role: 'status' } }))];
  }

  function waitingNodes(model, ctx) {
    hooks.continueButton(null, null);
    const v = waitingDetailView(model.task, model.run, ctx.now());
    const head = headOf(v, true);
    return [el('section', { className: 'wb-d wb-tarea__d', attrs: { role: 'region', 'aria-label': v.label } },
      backOf(v.back.label, ctx), head.node, calloutOf(v.callout ?? null, false, () => hooks.review(model.task.id)),
      el('p', { className: 'wb-tarea__dtext', text: v.text }), factsOf(v.facts).node)];
  }

  return {
    /** Knoten des Details (view.detail). */
    nodes(model, ctx) {
      if (typeof hooks.shown === 'function') hooks.shown(model && model.state && model.kind === 'task' && model.task ? model.task.id : null);
      if (!model || !model.state) return [];
      if (model.kind === 'none' || !model.task) {
        hooks.continueButton(null, null);
        return nothing();
      }
      if (model.kind === 'task') return taskNodes(model, ctx);
      if (model.kind === 'run') return runNodes(model, ctx);
      if (model.kind === 'waiting') return waitingNodes(model, ctx);
      return pendingNodes(model, ctx);
    },
  };
}
