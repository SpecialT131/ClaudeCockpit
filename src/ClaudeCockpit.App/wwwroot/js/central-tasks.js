// central-tasks.js – Bereich „Aufgaben“ der Zentrale: Umfang aus der Auswahl links, Filter, Suche, Liste nach Dringlichkeit, Zahl
//                    und Punkt am Reiter, Ziel eines Toasts, Detail, Formular, Rückfragen und Kontextmenü
// Stand: 2026-12-18

import { onPress, scrollWithin, setClass, setData, setHidden } from './dom.js';
import { followFocus } from './central-roll.js';
import { keepOrder } from './central-list.js';
import { createTasksPage } from './tasks-page.js';
import { createTaskForm } from './task-form.js';
import { parseRowKey, runKey, taskActions, taskKey } from './tasks-format.js';
import { attachListMenu, createContextMenu, createMenuHold } from './context-menu.js';
import { centralKeyAction } from './central-keys.js';
import { folderKey, folderName, normalizeFrame } from './central-format.js';
import {
  CENTRAL_PAGE_TEXTS, TASK_FILTERS, TASKS_TEXTS, barsView, emptyView, filterCounts, filterTasks, formFolderChips, openByDefault, orderTasks,
  runMenuItems, runnerView, scopeTasks, searchNeedle, subfolderText, tabBadge, taskMenuItems, tasksScope,
} from './central-tasks-format.js';
import {
  createTaskDetail, createTaskRows, drawBars, drawChips, drawFilter, drawListEmpty, drawRunner, drawWide, setEnabled, setStarting,
} from './central-tasks-view.js';
import { createTasksPlan } from './central-tasks-plan.js';
import { proposalRows } from './task-review-model.js';
import { centralTasksTexts } from './texts/central-tasks.js';
import { tasksTexts } from './texts/tasks.js';

/** Takt von „läuft seit“ in zugeklappten Aufgaben (ms; wie die Seite des Fensters). */
const LIVE_MS = 1000;

/** So lange zeigt „Im Gespräch fortsetzen“ höchstens „Startet …“. */
export const STARTING_MS = 30000;

/** So lange wartet eine Wahl im Menü eines Laufs auf sein Detail (ms). */
const WISH_MS = 10000;

/** Aussehen und Wortlaut des Formulars in der Zentrale. */
const FORM_LOOK = Object.freeze({
  classPrefix: 'wb-tform-',
  buttonClass: 'wb-btn',
  chipClass: 'wb-chip',
  textButtonClass: 'wb-linkbtn',
  keysText: Object.freeze({ save: centralTasksTexts.form.keysSave, allow: centralTasksTexts.form.keysAllow }),
  lineHint: centralTasksTexts.form.lineHint,
  // Pflicht des Aufrufers: derselbe Satz wie texts.reviewLock der Seite.
  reviewLock: CENTRAL_PAGE_TEXTS.reviewLock,
  confirmClass: 'wb-dialog wb-glass',
  texts: Object.freeze({
    addRule: centralTasksTexts.form.addRule,
    folderLabel: centralTasksTexts.form.folderLabel, // auch Ordner anderer Aufgaben, nicht nur Projekte
    allowIntro: centralTasksTexts.form.allowIntro,
    ruleFrom: item => centralTasksTexts.form.ruleFrom({ list: [...new Set(item.from.map(from => String(from).split(' · ')[0]))].join(', ') }),
  }),
});

/** Was das offene Formular sperrt und dimmt; der Platz des Formulars und die Hinweise bleiben frei. */
const FORM_LOCKS = Object.freeze(['central-head', 'central-prereq', 'central-areas', 'central-band', 'central-tasks-top', 'central-tasks-list-scroll',
  'central-tasks-detail', 'central-tasks-wide']);

const plainKey = ev => !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.isComposing;
const runsOf = task => (task && Array.isArray(task.runs) ? task.runs.filter(run => run && typeof run === 'object') : []);

/**
 * Bereich „Aufgaben“ (Vertrag und Regeln im Kopf).
 */
export function createCentralTasks(root, {
  bridge, byId, doc = globalThis.document, win = null, now = () => Date.now(), markdownit = null, prism = null, notices = null,
  send, chooseSelection = () => {}, onArea = () => {}, onBadge = () => {}, onEscape = () => {}, onState = () => {},
} = {}) {
  const els = {
    chips: byId('central-tasks-chips'), newButton: byId('central-tasks-new'), runner: byId('central-tasks-runner'),
    bars: byId('central-tasks-bars'), toolbar: byId('central-tasks-toolbar'), filter: byId('central-tasks-filter'),
    search: byId('central-tasks-search'), searchClear: byId('central-tasks-search-clear'), split: byId('central-tasks-split'),
    listScroll: byId('central-tasks-list-scroll'), loading: byId('central-tasks-loading'), tree: byId('central-tasks-tree'),
    empty: byId('central-tasks-empty'), sub: byId('central-tasks-sub'), subText: byId('central-tasks-sub-text'),
    detail: byId('central-tasks-detail'), wide: byId('central-tasks-wide'), scroll: byId('central-tasks-scroll'),
    top: byId('central-tasks-top'), confirm: byId('central-tasks-confirm'), planSlot: byId('central-tasks-plan-slot'),
  };
  const log = text => {
    if (typeof bridge.log === 'function') bridge.log('warn', text);
    else send('log', { level: 'warn', text });
  };
  const setTimer = (fn, ms) => (win && typeof win.setTimeout === 'function' ? win.setTimeout(fn, ms) : setTimeout(fn, ms));
  const clearTimer = id => (win && typeof win.clearTimeout === 'function' ? win.clearTimeout(id) : clearTimeout(id));

  let raw = null; // letzter tasks-state des Hosts (für Zahl und Punkt am Reiter, auch versteckt)
  let delivered = null; // Stand, den die Seite des Bereichs hat (erst, wenn er gezeigt ist)
  let shown = false;
  let active = true;
  let minimized = false;
  let scope = tasksScope('all', {});
  let scopeSig = JSON.stringify(scope);
  let projects = [];
  let sessions = [];
  let frame = null;
  let names = new Map(); // folderKey → Name des Projekts im Band
  let namesSig = '';
  let filter = 'all';
  let query = '';
  let cache = null;
  let badgeSig = null;
  let createAction = { enabled: false, reason: TASKS_TEXTS.newLoading, title: TASKS_TEXTS.newLoading };
  let lastSelect = null; // letzter task-select { taskId, runId } (für onOutside)
  let pendingSelect = null; // task-select bei offenem Formular: gewählt erst nach dem Schließen
  let revealing = false;
  let liveTimer = null;
  let started = false;
  let hovering = false; // Maus über der Liste: Folge halten
  let drawnIds = []; // zuletzt gezeichnete Folge der Aufgaben
  let lastSelection = 'all'; // Schlüssel der Auswahl links beim letzten update
  let lastFolders = JSON.stringify([scope.kind, scope.folders]); // Menge der Ordner des Umfangs
  let formHandle = null; // createTaskForm (gesetzt, wenn die Seite den Platz des Formulars übergibt)
  let formOpening = false; // zwischen „öffnen“ und dem offenen Formular (die Teilung muss vorher sichtbar sein)
  let starting = null; // „Startet …“: { key, sessionId, timer }
  let goOnButton = null; // Knopf „Im Gespräch fortsetzen“ des gezeigten Laufs
  let goOnKey = null;
  let wish = null; // Wahl im Menü eines Laufs, die sein Detail braucht: { key, what, until, timer }
  let detailShows = null; // Aufgabe, deren Auftrag das Detail gerade zeigt
  const details = new Map(); // Schlüssel des Laufs → zuletzt empfangenes task-run-detail (sessionId für „Startet …“)
  const promptOpen = new Set(); // Aufgaben, deren langer Auftrag aufgeklappt ist (im Speicher, wie C 6.6)

  const menuHold = createMenuHold(() => redraw());
  const formIsOpen = () => formOpening || (!!formHandle && formHandle.isOpen() === true);
  const confirmIsOpen = () => !!els.confirm && els.confirm.hidden === false;

  const ticking = () => shown && active && !minimized;
  const loaded = () => delivered !== null;
  const unknownScope = () => scope.kind === 'unknown' || scope.kind === 'none';

  /** Umfang, Filter und Suche über dem Stand der Seite – einmal je Stand und Wahl (Kopf, Liste und Zahlen lesen dieselben). */
  function computed() {
    const holding = hovering || menuHold.held(); // offenes Kontextmenü wie die Maus
    const key = `${scopeSig}|${filter}|${query}|${holding ? 'halten' : 'frei'}`;
    if (cache && cache.state === delivered && cache.key === key) return cache;
    const all = delivered && Array.isArray(delivered.tasks) ? delivered.tasks.filter(t => t && typeof t.id === 'string' && t.id !== '') : [];
    const { tasks: scoped, subfolders } = scopeTasks(all, scope);
    let ordered = orderTasks(filterTasks(scoped, filter, query), now());
    if (holding && drawnIds.length > 0) {
      // unter der Maus bleibt die Folge – Neues hinten, Entferntes weg (wie das Band).
      const byTask = new Map(ordered.map(task => [task.id, task]));
      ordered = keepOrder(drawnIds, ordered.map(task => task.id)).map(id => byTask.get(id));
    }
    cache = { state: delivered, key, all, scoped, subfolders, shownTasks: ordered, counts: filterCounts(scoped),
      positions: new Map(ordered.map((task, i) => [task.id, i + 1])) };
    return cache;
  }

  /**
   * Die gezeigten Aufgaben der Liste als Kopie; vor dem
   * ersten Stand leer. Der Fahrplan nimmt seine Aufgaben über diese Funktion, die Rückgabe des Bereichs ist dieselbe.
   * Bei verstecktem Bereich der Stand, den die Liste zuletzt zeigte (der Bereich liefert neue Stände erst beim Zeigen).
   */
  function shownTasks() {
    return loaded() ? [...computed().shownTasks] : [];
  }

  const projectOf = task => {
    const fk = folderKey(task && task.folder);
    if (fk === null) return null;
    return names.get(fk) ?? (folderName(task.folder) || null); // Ordner ohne Projekt im Band: sein letzter Teil
  };
  const showProject = () => scope.kind === 'all' || scope.kind === 'side';

  /** Ordner der Spalten des Nebeneinanders für die Ordner-Chips des Formulars (4.8). */
  function sideColumns() {
    if (scope.kind !== 'side') return [];
    const out = [];
    for (const id of normalizeFrame(frame).columns) {
      const row = sessions.find(s => s && s.sessionId === id) ?? null;
      const fk = row ? folderKey(row.cwd) : null;
      if (fk !== null) out.push({ cwd: row.cwd, name: names.get(fk) ?? folderName(row.cwd) });
    }
    return out;
  }

  // ---------- Zeichnen ----------

  const rows = createTaskRows({
    context: () => ({ needle: searchNeedle(query), showProject: showProject(), projectOf, positions: computed().positions }),
    onLive: () => syncLive(),
  });

  // Fahrplan: über der Liste, dieselben Aufgaben (shownTasks()); ein Klick wählt (pickFromPlan).
  const plan = createTasksPlan(els.planSlot, { onPick: pick => pickFromPlan(pick), now });

  /** Minutentakt des Fahrplans nur gezeigt, bei aktiver und nicht minimierter Zentrale und mit Stand. */
  function syncPlanTick() {
    plan.setTicking(ticking() && loaded() && !!els.planSlot && els.planSlot.hidden === false);
  }

  /** Zustand von „Neue Aufgabe“ (4.2, 4.3): gesperrt beim Laden, ohne Ordner und ohne Formular. */
  function createState() {
    if (!loaded()) return { enabled: false, reason: TASKS_TEXTS.newLoading, title: TASKS_TEXTS.newLoading };
    if (unknownScope()) return { enabled: false, reason: TASKS_TEXTS.newUnknown, title: TASKS_TEXTS.newUnknown };
    if (!createAction.enabled) return { enabled: false, reason: createAction.reason, title: createAction.reason };
    const title = scope.kind === 'folder' && scope.name ? TASKS_TEXTS.newIn(scope.name) : TASKS_TEXTS.newAnywhere;
    return { enabled: true, reason: null, title };
  }

  function drawNew() {
    const state = createState();
    setEnabled(els.newButton, state.enabled, state.reason, state.title);
  }

  /** Kopf, Leisten, Werkzeugleiste, leere Zustände und Unterordner-Zeile aus dem Stand der Seite (4.3, 4.11). */
  function drawFrame() {
    const c = computed();
    const isLoading = !loaded();
    drawChips(els.chips, scope);
    drawNew();
    setHidden(els.loading, !isLoading);
    if (isLoading) els.tree.setAttribute('aria-busy', 'true');
    else if (els.tree.getAttribute('aria-busy') !== null) els.tree.removeAttribute('aria-busy');
    const empty = isLoading ? null : emptyView({ scope, total: c.all.length, scoped: c.scoped.length, shown: c.shownTasks.length, filter, query });
    const wide = empty && empty.place === 'wide' ? empty : null;
    const quiet = isLoading || unknownScope();
    const formOn = formIsOpen();
    drawRunner(els.runner, quiet ? null : runnerView(delivered, c.scoped, now()), { reserve: isLoading });
    drawBars(els.bars, quiet ? [] : barsView(delivered), { onAction: act });
    setHidden(els.toolbar, wide !== null);
    // Fahrplan (4.4, 4.11): beim Laden eine leere Karte, mit dem leeren Zustand über die ganze Breite keiner; jeder Stand und
    // jeder Wechsel von Umfang, Filter und Suche zeichnet ihn mit denselben Aufgaben wie die Liste.
    setHidden(els.planSlot, wide !== null);
    if (wide === null) plan.draw(isLoading ? null : shownTasks(), now());
    syncPlanTick();
    drawFilter(els.filter, isLoading ? null : c.counts, filter);
    // das Formular liegt in der Teilung – solange es offen ist, ist sie sichtbar, auch über einem leeren Zustand.
    setHidden(els.split, wide !== null && !formOn);
    setHidden(els.wide, wide === null || formOn);
    setData(els.split, 'form', formOn ? 'open' : 'closed'); // das Formular nimmt untereinander die ganze Teilung
    // eine gefüllte Hauptaktion – steht sie im leeren Zustand, ist „Neue Aufgabe“ im Kopf ein normaler Knopf.
    setClass(els.newButton, wide && wide.action && wide.action.primary ? 'wb-btn' : 'wb-btn wb-btn--primary');
    const create = createState();
    drawWide(els.wide, wide, { onAction: act, create });
    drawListEmpty(els.empty, empty && empty.place === 'list' ? empty : null, { onAction: act, create });
    // Unterordner (4.2) bei einem Ordner und – über alle Spaltenordner in einer Zeile – im Nebeneinander.
    const sub = !isLoading && (scope.kind === 'folder' || scope.kind === 'side') && c.subfolders > 0;
    setHidden(els.sub, !sub);
    // Wortlaut nach der Zahl der Ordner: zwei Spalten im selben Ordner sind ein Ordner.
    if (els.subText) els.subText.textContent = sub ? subfolderText(c.subfolders, { folders: scope.kind === 'side' ? scope.count : 1 }) : '';
    setHidden(els.searchClear, els.search.value === '');
  }

  // ---------- „Im Gespräch fortsetzen“ und „Startet …“ ----------

  function drawStarting() {
    setStarting(goOnButton, !!starting && starting.key === goOnKey);
  }

  function stopStarting() {
    if (!starting) return;
    if (starting.timer !== null) clearTimer(starting.timer);
    starting = null;
    drawStarting();
  }

  /** Knopf „Im Gespräch fortsetzen“ des gewählten Laufs: ein zweiter Druck während „Startet …“ schickt nichts. */
  function continueNow() {
    const sel = page.selection();
    if (!sel || sel.kind !== 'run') return false;
    if (starting && starting.key === sel.key) return false;
    if (!page.act.continueRun()) return false; // gesperrt nach taskActions (läuft, ohne Kennung, lädt)
    stopStarting();
    const d = details.get(sel.key) ?? null;
    starting = { key: sel.key, sessionId: d && typeof d.sessionId === 'string' ? d.sessionId : null, timer: null };
    starting.timer = setTimer(() => {
      if (starting) starting.timer = null;
      stopStarting();
    }, STARTING_MS);
    drawStarting();
    return true;
  }

  /** „Startet …“ endet mit dem ersten Stand, in dem eine Zeile mit der Kennung ein lebendes Cockpit hat. */
  function checkStarting() {
    if (!starting || !starting.sessionId) return;
    if (sessions.some(s => s && s.sessionId === starting.sessionId && s.open === 'inCockpit')) stopStarting();
  }

  // ---------- Detail ----------

  const detailView = createTaskDetail({
    projectOf,
    showProject,
    runner: () => (delivered && typeof delivered.runner === 'string' ? delivered.runner : null),
    continueRun: () => continueNow(),
    busy: key => !!starting && starting.key === key,
    more: (button, ev) => openMoreMenu(button, ev),
    promptOpen: taskId => promptOpen.has(taskId),
    togglePrompt: taskId => {
      if (promptOpen.has(taskId)) promptOpen.delete(taskId);
      else promptOpen.add(taskId);
      return promptOpen.has(taskId);
    },
    continueButton: (button, key) => {
      goOnButton = button;
      goOnKey = key;
    },
    review: taskId => reviewTask(taskId),
    // cd-Hinweis: „Hinweis kopieren“ – nur schreiben; der Host legt den Text in die Zwischenablage (nur die Zahl der Zeichen im Protokoll).
    copy: text => {
      if (typeof text === 'string' && text !== '') send('clipboard-write', { text });
    },
    shown: taskId => { detailShows = taskId; },
  });

  const view = Object.freeze({
    head: () => {
      if (shown) drawFrame();
    },
    row: Object.freeze({
      create: (row, ctx) => rows.create(row, ctx),
      update: (entry, row, ctx) => rows.update(entry, row, ctx),
    }),
    detail: (model, ctx) => {
      // ein Wechsel der Wahl verwirft eine wartende Wahl im Menü eines Laufs (kein später Start, kein Hinweis).
      if (wish) {
        const sel = page.selection();
        if (!sel || sel.key !== wish.key) dropWish();
      }
      // ohne Auswahl nimmt die Liste untereinander die Höhe (central-tasks.css, data-pick).
      setData(els.split, 'pick', model && model.state && model.kind !== 'none' ? 'some' : 'none');
      return detailView.nodes(model, ctx);
    },
    // Teil der Signatur des Details: Projekt in den Chips, Ausführer (Tooltips) und „ein Lauf läuft“ (Hauptaktion) stehen nicht
    // in der Signatur der Seite (die Läufe gehören bei einer Aufgabe nicht dazu).
    detailKey: model => {
      const task = model && model.task ? model.task : null;
      return JSON.stringify([model && model.kind === 'task' && showProject() && task ? projectOf(task) : null,
        delivered && typeof delivered.runner === 'string' ? delivered.runner : null, runsOf(task).some(run => run.state === 'running'),
        model && model.kind === 'waiting' && task ? [task.needsReview === true, task.active === false, proposalRows(task)] : null]); // Fix 1: Kasten und Wortlaut folgen dem Vermerk und dem Vorschlag
    },
    toolbar: actions => {
      createAction = actions && actions.create ? actions.create : createAction;
      drawNew();
    },
    focusStandIn: '.wb-tarea__lock',
  });

  // ---------- Seite des Fensters über ihre Optionen ----------

  // Die Seite (und ihr Formular) bekommen tasks-state erst, wenn der Bereich gezeigt ist (keine Arbeit im Verborgenen); alles
  // andere direkt. Seite und Formular melden sich beide an – deshalb eine Liste in der Folge der Anmeldung.
  const stateHandlers = [];
  const pageBridge = {
    send: (type, fields) => send(type, fields),
    log: (level, text) => (typeof bridge.log === 'function' ? bridge.log(level, text) : send('log', { level, text })),
    on: (type, handler) => {
      if (type === 'tasks-state') {
        stateHandlers.push(handler);
        return () => {
          const at = stateHandlers.indexOf(handler);
          if (at >= 0) stateHandlers.splice(at, 1);
        };
      }
      return bridge.on(type, handler);
    },
  };

  /** Rückruf der Seite: eine Aufgabe soll gewählt werden, steht aber nicht in der Liste. */
  function onOutside(taskId, why) {
    if (revealing) return;
    revealing = true;
    try {
      const task = raw && Array.isArray(raw.tasks) ? raw.tasks.find(t => t && t.id === taskId) ?? null : null;
      if (!task) return;
      reveal(task);
      if (why === 'select' && lastSelect && lastSelect.taskId === taskId) page.selectRun(taskId, lastSelect.runId);
      else if (why === 'saved') page.select(taskKey(taskId), { focus: true });
    } catch (err) {
      log(`Aufgaben: Umfang nicht gestellt: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
    } finally {
      revealing = false;
    }
  }

  /** Umfang so stellen, dass die Aufgabe gezeigt ist: Projekt ihres Ordners, sonst „Alle Projekte“; Filter und Suche zurück. */
  function reveal(task) {
    if (scopeTasks([task], scope).tasks.length === 0) {
      const fk = folderKey(task.folder);
      const project = fk !== null ? projects.find(p => p && p.key === `p:${fk}`) ?? null : null;
      chooseSelection(project ? project.key : 'all');
    }
    if (filter !== 'all' || query !== '') {
      filter = 'all';
      query = '';
      els.search.value = '';
    }
    ownerChange();
    redraw(true);
  }

  /** Das Formular im Bereich: die Fläche statt des Dialogs, Regeln von task-form.js unverändert. */
  function makeForm(api) {
    const handle = createTaskForm({
      ...api,
      inline: true,
      inertTargets: () => FORM_LOCKS.map(id => byId(id)).filter(Boolean),
      look: FORM_LOOK,
      folderChips: state => formFolderChips(state, { projects, columns: sideColumns() }),
      onClosed: () => formClosed(),
    });
    formHandle = handle;
    return {
      open: request => {
        // Die Teilung muss vor dem Fokus sichtbar sein (über einem leeren Zustand ist sie sonst verborgen).
        formOpening = true;
        try {
          drawFrame();
          handle.open(request);
        } finally {
          formOpening = false;
        }
        drawFrame();
      },
      isOpen: () => handle.isOpen(),
    };
  }

  /** Formular zu (vor der Rückgabe des Fokus): Detail wieder zeigen; ein wartendes task-select danach wählen. */
  function formClosed() {
    drawFrame();
    flushSelect();
  }

  /** Ein wartendes task-select wählen, sobald weder Formular noch Rückfrage offen sind. */
  function flushSelect() {
    if (!pendingSelect) return;
    const next = pendingSelect;
    pendingSelect = null;
    setTimer(() => {
      if (!formIsOpen() && !confirmIsOpen()) applySelect(next);
      else pendingSelect = next;
    }, 0);
  }

  const page = createTasksPage({
    bridge: pageBridge, byId, doc, win, now, prism,
    markdownit: typeof markdownit === 'function' ? markdownit : undefined,
    form: api => makeForm(api),
    ids: { tree: 'central-tasks-tree', listScroll: 'central-tasks-list-scroll', detail: 'central-tasks-detail', form: 'central-tasks-form',
      confirm: 'central-tasks-confirm', confirmTitle: 'central-tasks-confirm-title', confirmText: 'central-tasks-confirm-text',
      confirmYes: 'central-tasks-confirm-yes', confirmNo: 'central-tasks-confirm-no' },
    keyRoot: root,
    passKey: ev => centralKeyAction(ev) !== null,
    keysEnabled: () => shown,
    closeKey: false,
    runNowAreas: ['tree', 'detail'],
    seenWhen: () => ticking(),
    ticking,
    handshake: false,
    listenSelect: false,
    continueType: 'central-task-continue',
    autoSelectFirst: false,
    newFolder: () => (scope.kind === 'folder' && typeof scope.path === 'string' ? scope.path : ''),
    notices,
    texts: CENTRAL_PAGE_TEXTS,
    view,
    prepare: () => {
      const c = computed();
      drawnIds = c.shownTasks.map(task => task.id); // die gezeichnete Folge (Halten unter der Maus)
      return { tasks: c.shownTasks, open: openByDefault };
    },
    holdWhile: () => menuHold.held(),
    onOutside,
    onConfirmClosed: () => flushSelect(),
  });

  /** tasks-state an die Seite geben (nur gezeigt); sonst neu zeichnen. */
  function deliver() {
    if (stateHandlers.length === 0 || raw === null || raw === delivered) {
      redraw();
      return;
    }
    delivered = raw;
    cache = null;
    for (const handler of [...stateHandlers]) handler(raw);
    syncLive();
  }

  function redraw(force = false) {
    if (!shown) return;
    if (loaded()) page.refresh(force);
    else drawFrame();
    syncLive();
  }

  function ownerChange() {
    drawnIds = [];
    cache = null;
  }

  // ---------- „läuft seit“ in zugeklappten Aufgaben (7) ----------

  function stopLive() {
    if (liveTimer === null) return;
    clearInterval(liveTimer);
    liveTimer = null;
  }

  function syncLive() {
    if (!ticking() || !rows.hasLive()) {
      stopLive();
      return;
    }
    if (liveTimer !== null) return;
    liveTimer = setInterval(() => {
      if (!ticking()) {
        stopLive();
        return;
      }
      rows.liveTick(now());
      if (!rows.hasLive()) stopLive();
    }, LIVE_MS);
  }

  // ---------- Zahl und Punkt am Reiter ----------

  function drawBadge() {
    const badge = tabBadge(raw, scope);
    const sig = JSON.stringify(badge);
    if (sig === badgeSig) return;
    badgeSig = sig;
    try {
      onBadge(badge);
    } catch (err) {
      log(`Aufgaben: Reiter nicht gezeichnet: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
    }
  }

  // ---------- Handlungen im Kopf, in Leisten und leeren Zuständen ----------

  function act(id) {
    if (id === 'new') {
      if (createState().enabled) page.act.create();
    } else if (id === 'all-projects') {
      try {
        chooseSelection('all');
      } catch (err) {
        log(`Aufgaben: Umfang nicht gestellt: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
      }
      // der Knopf verschwindet – der Fokus geht in die Liste der Aufgaben, sonst ins Suchfeld.
      if (!focusRegion('tree')) focusRegion('search');
    } else if (id === 'filter-all') {
      setFilter('all', true); // Fokus auf das Segment „Alle“ statt ins Nichts
    } else if (id === 'clear-search') {
      clearSearch(true);
    } else if (id === 'open-config') {
      send('open-config', {});
    }
  }

  onPress(els.newButton, () => act('new'));
  const subButton = els.sub ? Array.from(els.sub.children ?? []).find(n => n.dataset && n.dataset.act === 'all-projects') ?? null : null;
  if (subButton) onPress(subButton, () => act('all-projects'));

  // ---------- Kontextmenü (4.10) ----------

  const menu = createContextMenu({ id: 'central-tasks-menu', label: 'Aktionen', doc, win, className: 'wb-glass wb-menu', checkMark: '\uE73E',
    symbolClass: 'wb-icon', onClosed: () => { if (!focusRegion('tree')) focusRegion('search'); } });

  /** Zeile des Menüs: Aufgabe, Lauf oder eingereihter Lauf. */
  function rowInfo(key) {
    const parsed = parseRowKey(key);
    if (!parsed || parsed.kind === 'more') return null;
    const state = page.state();
    const task = state && Array.isArray(state.tasks) ? state.tasks.find(t => t && t.id === parsed.taskId) ?? null : null;
    if (!task) return null;
    if (parsed.kind === 'task') return { key, kind: 'task', task, run: null };
    const runs = runsOf(task);
    if (parsed.kind === 'run') return { key, kind: 'run', task, run: runs.find(r => r.runId === parsed.runId) ?? null };
    const waiting = runs.filter(r => typeof r.runId !== 'string' || r.runId === '');
    return { key, kind: 'waiting', task, run: (parsed.index !== null ? waiting[parsed.index] : null) ?? { state: 'waiting' } };
  }

  /**
   * „Auftrag prüfen …“: öffnet den Prüf-Dialog der Aufgabe im Formularbereich; die Wahl bleibt, nichts wird gesendet, der Fokus geht in den Dialog (task-form.js). Gibt nie frei.
   */
  function reviewTask(taskId) {
    return page.act.review(taskId);
  }

  function menuItems(info) {
    const sel = page.selection();
    const selected = !!sel && sel.key === info.key;
    const runner = delivered ? delivered.runner : undefined;
    if (info.kind === 'task') {
      return taskMenuItems(info.task, taskActions(info.task, { selectionKind: 'task', runner, hasForm: !!formHandle, texts: CENTRAL_PAGE_TEXTS }));
    }
    const detail = selected ? details.get(info.key) ?? null : null;
    const actions = taskActions(info.task, { selectionKind: info.kind, runner, hasForm: !!formHandle, texts: CENTRAL_PAGE_TEXTS, detail });
    return runMenuItems(info.run, info.task, { actions, selected: selected && detail !== null });
  }

  /**
   * Eine Wahl im Menü wählt die Zeile des Menüs (falls nötig) und handelt dann über act der Seite (Sperren nach taskActions).
   * stand = die Aufgabe war vor dem Öffnen des Menüs gewählt und ihr Auftrag im Detail zu sehen: nur dann schicken
   * „Pausieren“/„Aktivieren“ den Stand „von Claude“ mit; sonst bleibt der Vermerk stehen.
   */
  function rowAction(info, id, stand = false) {
    const sel = page.selection();
    const ensure = key => {
      if (!sel || sel.key !== key) page.select(key, {});
    };
    switch (id) {
      case 'run-now': ensure(info.key); page.act.runNow(); break;
      case 'edit': ensure(info.key); page.act.edit(); break;
      case 'pause':
      case 'activate': ensure(info.key); page.act.togglePause({ withStand: stand }); break;
      case 'reveal': ensure(info.key); page.act.openFolder(); break;
      case 'remove': ensure(info.key); page.act.remove(); break;
      case 'review': reviewTask(info.task.id); break; // 4.10: das Menü gibt nie frei, ohne dass der Auftrag zu sehen war
      case 'stop': ensure(info.key); page.act.stop(); break;
      case 'to-task': page.select(taskKey(info.task.id), { focus: true }); break;
      case 'continue':
      case 'allow': {
        // Schon gewählt mit Detail: gleich handeln. Sonst wählen (die Seite fordert das Detail sofort an) und handeln, sobald es da
        // ist – ein älteres Detail desselben Laufs gilt dann nicht (die Seite hat ihres mit der neuen Wahl verworfen).
        const already = !!sel && sel.key === info.key;
        ensure(info.key);
        if (already && details.has(info.key)) {
          dropWish(); // eine ältere Wahl gilt nicht mehr
          runWish(id);
        }
        else {
          details.delete(info.key);
          waitFor({ key: info.key, what: id, until: now() + WISH_MS, timer: null });
        }
        break;
      }
      default: break;
    }
  }

  function pickFromPlan(pick) {
    const taskId = pick && typeof pick.taskId === 'string' ? pick.taskId : '';
    if (!shown || taskId === '' || formIsOpen() || confirmIsOpen()) return;
    const key = typeof pick.runId === 'string' && pick.runId !== '' ? runKey(taskId, pick.runId) : taskKey(taskId);
    const sel = page.selection();
    const li = Array.from(els.tree.children ?? []).find(n => n.dataset && n.dataset.key === key) ?? null;
    // Schon gewählt und zu sehen (zweiter Klick eines Doppelklicks): nur der Fokus – kein zweites task-detail, nichts klappt.
    if (sel && sel.key === key && li && (sel.kind === 'run' || li.getAttribute('aria-expanded') !== 'false')) {
      li.focus({ preventScroll: true });
      scrollWithin(els.listScroll, li, { block: 'nearest' });
      return;
    }
    page.select(key, { focus: true, expand: true });
  }

  /** Eine Wahl wartet auf das Detail ihres Laufs; kommt es nicht in WISH_MS, sagt ein Hinweis warum. */
  function waitFor(next) {
    dropWish();
    wish = next;
    next.timer = setTimer(() => {
      if (wish !== next) return;
      wish = null;
      // nur, wenn der Lauf noch gewählt ist – sonst still verwerfen.
      const sel = page.selection();
      if (!sel || sel.key !== next.key) return;
      if (notices && typeof notices.notice === 'function') notices.notice(CENTRAL_PAGE_TEXTS.continueLoading);
    }, WISH_MS);
  }

  function dropWish() {
    if (wish && wish.timer !== null) clearTimer(wish.timer);
    wish = null;
  }

  /** Wahl aus dem Menü eines Laufs mit geladenem Detail; geht sie nicht (ohne Kennung, bitte prüfen …), sagt ein Hinweis warum. */
  function runWish(what) {
    const sel = page.selection();
    if (what === 'continue' && starting && sel && starting.key === sel.key) return; // „Startet …“ läuft schon
    if (what === 'continue' ? continueNow() : page.act.allow()) return;
    const state = page.state();
    const task = sel && state && Array.isArray(state.tasks) ? state.tasks.find(t => t && t.id === sel.taskId) ?? null : null;
    const entry = task ? taskActions(task, { selectionKind: 'run', runner: delivered ? delivered.runner : undefined, hasForm: !!formHandle,
      texts: CENTRAL_PAGE_TEXTS, detail: details.get(sel.key) ?? null })[what === 'continue' ? 'continue' : 'allow'] : null;
    if (entry && typeof entry.reason === 'string' && entry.reason !== '' && notices && typeof notices.notice === 'function') notices.notice(entry.reason);
  }

  attachListMenu(els.tree, {
    doc,
    find: node => {
      const li = node && typeof node.closest === 'function' ? node.closest('li[data-key]') : null;
      if (!li || !els.tree.contains(li)) return null;
      const info = rowInfo(li.dataset.key);
      return info ? { row: info, anchor: li } : null;
    },
    show: (found, place) => {
      const items = menuItems(found.row);
      // Stand vor dem Öffnen – gewählt und ihr Auftrag im Detail gezeigt.
      const before = page.selection();
      const stand = found.row.kind === 'task' && !!before && before.key === found.row.key && detailShows === found.row.task.id;
      menuHold.show({ ...place, anchor: found.anchor, items, fallback: () => { if (!focusRegion('tree')) focusRegion('search'); },
        onChoose: id => rowAction(found.row, id, stand) }, spec => menu.open(spec));
    },
  });

  /** „Weitere Aktionen“ im Detail der Aufgabe (4.6): „Löschen …“ mit „Entf“. */
  function openMoreMenu(button, ev) {
    const keyboard = !!ev && ev.type === 'keydown';
    menu.open({ items: [{ id: 'remove', label: centralTasksTexts.detail.remove, hint: tasksTexts.keys.remove, shortcut: 'Delete' }], anchor: button, opener: button, point: null,
      via: keyboard ? 'keyboard' : 'pointer', key: keyboard ? ev : null, restore: button, onChoose: id => {
        if (id === 'remove') page.act.remove();
      } });
  }

  // ---------- Filter (4.5: Segmentleiste, ein Tab-Halt, Pfeile wählen) ----------

  const options = () => Array.from(els.filter.children ?? []).filter(n => n.dataset && TASK_FILTERS.includes(n.dataset.filter));

  function setFilter(value, focus) {
    if (!TASK_FILTERS.includes(value)) return;
    if (value !== filter) {
      filter = value;
      ownerChange();
      redraw(true);
    }
    drawFilter(els.filter, loaded() ? computed().counts : null, filter);
    if (focus) {
      const node = options().find(n => n.dataset.filter === value);
      if (node) node.focus({ preventScroll: true });
    }
  }

  els.filter.addEventListener('click', ev => {
    const node = options().find(n => n === ev.target || (typeof n.contains === 'function' && n.contains(ev.target)));
    if (node) setFilter(node.dataset.filter, false);
  });
  els.filter.addEventListener('keydown', ev => {
    if (!plainKey(ev) || ev.shiftKey) return;
    const list = options();
    const at = list.findIndex(n => n === ev.target);
    if (at < 0) return;
    let next = -1;
    if (ev.key === 'ArrowRight' || ev.key === 'ArrowDown') next = Math.min(list.length - 1, at + 1);
    else if (ev.key === 'ArrowLeft' || ev.key === 'ArrowUp') next = Math.max(0, at - 1);
    else if (ev.key === 'Home') next = 0;
    else if (ev.key === 'End') next = list.length - 1;
    else if (ev.key === ' ' || ev.key === 'Enter') {
      ev.preventDefault();
      if (!ev.repeat) setFilter(list[at].dataset.filter, false);
      return;
    } else return;
    ev.preventDefault();
    setFilter(list[next].dataset.filter, true);
  });

  // ---------- Suche (4.5, 8: Esc leert bzw. geht in die Liste des Bands, ↓ in die Liste) ----------

  function clearSearch(focus) {
    els.search.value = '';
    if (query !== '') {
      query = '';
      ownerChange();
      redraw(true);
    }
    setHidden(els.searchClear, true);
    if (focus) els.search.focus({ preventScroll: true });
  }

  els.search.addEventListener('input', () => {
    const value = typeof els.search.value === 'string' ? els.search.value : '';
    setHidden(els.searchClear, value === '');
    if (value === query) return;
    query = value;
    ownerChange();
    redraw(true);
  });
  els.search.addEventListener('keydown', ev => {
    if (!plainKey(ev)) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      if (els.search.value !== '') clearSearch(false);
      else onEscape();
    } else if (ev.key === 'ArrowDown' && !ev.shiftKey) {
      ev.preventDefault();
      focusRegion('tree');
    }
  });
  onPress(els.searchClear, () => clearSearch(true));

  // ---------- Halten unter der Maus und Anordnung untereinander ----------

  els.listScroll.addEventListener('pointerenter', () => { hovering = true; });
  els.listScroll.addEventListener('pointerleave', () => {
    hovering = false;
    redraw();
  });

  // Untereinander rollt #central-tasks-scroll: Fokus in Liste oder Detail rollt bis zur Teilung, in den Kopf an den Anfang
  // (beim Mausklick erst nach dem Loslassen). Nebeneinander passt alles in die Fläche – dann gibt es nichts zu rollen.
  followFocus(els.scroll, { split: els.split, tops: [els.top], doc, defer: fn => setTimer(fn, 0) });

  // ---------- Nachrichten des Hosts ----------

  bridge.on('tasks-state', message => {
    raw = message && Array.isArray(message.tasks) ? message : { ...(message || {}), tasks: [] };
    drawBadge();
    try {
      onState(raw); // Kurzform auf den Projektseiten
    } catch (err) {
      log(`Aufgaben: Kurzform nicht gezeichnet: ${err && typeof err.name === 'string' ? err.name : 'Fehler'}.`); // de: Protokoll
    }
    if (shown) deliver();
  });

  /** task-select: Bereich zeigen und den Lauf wählen (außerhalb des Umfangs über onOutside). */
  function applySelect(target) {
    // Ein Lauf, den tasks-state nicht mehr führt (die Aufgabe kürzt ihre Läufe), wählt die Aufgabe.
    const task = raw && Array.isArray(raw.tasks) ? raw.tasks.find(t => t && t.id === target.taskId) ?? null : null;
    const known = !task || (Array.isArray(task.runs) && task.runs.some(r => r && r.runId === target.runId));
    const next = known ? target : { taskId: target.taskId, runId: null };
    lastSelect = next;
    onArea('tasks');
    page.selectRun(next.taskId, next.runId);
  }

  /** Bereich zeigen und den Lauf wählen; bei offenem Formular bzw. offener Rückfrage erst nach dem Schließen. */
  function selectTarget(taskId, runId) {
    if (typeof taskId !== 'string' || typeof runId !== 'string') return;
    const target = { taskId, runId };
    if (formIsOpen() || confirmIsOpen()) {
      pendingSelect = target; // Formular bzw. Rückfrage bleiben offen, gewählt wird nach dem Schließen
      return;
    }
    applySelect(target);
  }

  bridge.on('task-select', message => {
    if (!message) return;
    selectTarget(message.taskId, message.runId);
  });

  // Nach der Seite (sie verwirft Antworten zu einem anderen Lauf): die Kennung für „Startet …“ und eine wartende Wahl im Menü.
  bridge.on('task-run-detail', message => {
    if (!message || typeof message.taskId !== 'string' || typeof message.runId !== 'string') return;
    const key = runKey(message.taskId, message.runId);
    details.set(key, message);
    if (details.size > 50) details.delete(details.keys().next().value);
    if (!wish || wish.key !== key) return;
    const want = wish;
    dropWish();
    const sel = page.selection();
    if (now() <= want.until && sel && sel.key === key) runWish(want.what);
  });

  // jeder Hinweis des Hosts beendet „Startet …“ (der Start ist abgelehnt, das Gespräch anderswo offen oder gescheitert).
  bridge.on('banner', () => stopStarting());

  // ---------- Bereich ----------

  function focusRegion(name) {
    if (name === 'search') {
      if (els.split.hidden && els.toolbar.hidden) return false;
      els.search.focus({ preventScroll: true });
      return true;
    }
    if (name === 'tree') {
      if (els.split.hidden) return false;
      const items = Array.from(els.tree.children ?? []);
      const stop = items.find(li => li.getAttribute('tabindex') === '0') ?? items[0] ?? null;
      if (!stop) return false;
      stop.focus({ preventScroll: true });
      return true;
    }
    if (name === 'detail') {
      if (els.split.hidden) return false;
      els.detail.focus({ preventScroll: true });
      return true;
    }
    return false;
  }

  drawFrame();

  return {
    start() {
      if (started) return;
      started = true;
      page.start();
    },
    /** Gezeigt, Fenster und Auswahl links (central-page.js ruft es bei jedem Stand und jeder Wahl; ohne Änderung billig). */
    update({ shown: nextShown = false, active: nextActive = true, minimized: nextMinimized = false, selection = 'all', sessions: nextSessions = [],
      projects: nextProjects = [], frame: nextFrame = null, remembered = null } = {}) {
      projects = Array.isArray(nextProjects) ? nextProjects : [];
      sessions = Array.isArray(nextSessions) ? nextSessions : [];
      frame = nextFrame;
      checkStarting();
      const nextNames = new Map();
      for (const p of projects) {
        if (p && typeof p.key === 'string' && p.key.startsWith('p:') && typeof p.name === 'string' && p.name !== '') nextNames.set(p.key.slice(2), p.name);
      }
      const nextNamesSig = JSON.stringify([...nextNames]);
      const nextScope = tasksScope(selection, { sessions, projects, frame, remembered });
      const nextSig = JSON.stringify(nextScope);
      const scopeChanged = nextSig !== scopeSig || nextNamesSig !== namesSig;
      // Ein Wechsel des Umfangs – andere Auswahl links oder andere Ordner bei derselben (Spalte dazu, Ende eines Nebeneinanders) –
      // gilt unter der Maus sofort; neue Daten bei gleichem Umfang bleiben gehalten.
      const folders = JSON.stringify([nextScope.kind, nextScope.folders]);
      const chosen = selection !== lastSelection || folders !== lastFolders;
      lastSelection = selection;
      lastFolders = folders;
      if (chosen) ownerChange();
      if (scopeChanged) {
        scope = nextScope;
        scopeSig = nextSig;
        names = nextNames;
        namesSig = nextNamesSig;
        cache = null;
      }
      const windowChanged = nextActive !== active || nextMinimized !== minimized;
      const becameShown = nextShown === true && !shown;
      shown = nextShown === true;
      active = nextActive !== false;
      minimized = nextMinimized === true;
      if (scopeChanged) drawBadge();
      if (!shown) {
        stopLive();
        plan.setTicking(false);
        return;
      }
      if (becameShown) {
        deliver();
        if (ticking()) page.recheckSeen();
        return;
      }
      if (scopeChanged || windowChanged || chosen) redraw(chosen);
      if (windowChanged && ticking()) page.recheckSeen();
    },
    focusSearch() {
      return focusRegion('search');
    },
    regionOf(node) {
      if (!node) return null;
      if (node === els.search || (els.top && els.top.contains(node))) return 'search'; // Kopf und Werkzeugleiste
      if (els.listScroll.contains(node)) return 'tree';
      if (node === els.detail || els.detail.contains(node) || els.wide.contains(node)) return 'detail';
      return null;
    },
    focusRegion,
    formOpen: () => formIsOpen(),
    /** Formular oder Rückfrage offen: die Seite wertet außer Alt+F4 keine eigene Taste aus. */
    modalOpen: () => formIsOpen() || confirmIsOpen(),
    badge: () => tabBadge(raw, scope),
    /** Die gezeigten Aufgaben der Liste, die auch der Fahrplan zeigt (dieselbe Funktion); vor dem ersten Stand leer. */
    shownTasks,
    /** Letzter tasks-state des Hosts (auch bei verstecktem Bereich) oder null – für die Kurzform der Projektseiten (4.14). */
    state: () => raw,
    /** „Zur Aufgabe“ aus der Gruppe „Aufgaben“ im Band: wie task-select. */
    select: (taskId, runId) => selectTarget(taskId, runId),
  };
}
