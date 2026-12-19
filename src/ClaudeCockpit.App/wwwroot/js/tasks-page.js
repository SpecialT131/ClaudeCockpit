// tasks-page.js – Seitenlogik des Fensters „Aufgaben“ und
//                 Baustein des Bereichs „Aufgaben“ der Zentrale
// Stand: 2026-12-19

import { el, onPress, setText, setAttr, dropAttr, setHidden, setData, placeInOrder, scrollWithin } from './dom.js';
import { createBannerBar } from './banner-bar.js';
import { TOO_LONG_NOTE, createDetailMarkdown, createDetailMarkdownDom } from './detail-markdown.js';
import { setIcon } from './icons.js';
import {
  HINT_COPIED_MS, HINT_TEXTS, REVIEW_NOTE, RUNS_SHOWN, TASK_ACTION_TEXTS, approvalLabel, claudeNote, deleteQuestion, denialNotes, detailHead, formatBudget, formatWhen,
  mcpStatusView, mcpSummary, moreLabel, parseRowKey, reviewNote, runLine, runUnseen, runnerLine, runnerNote, taskActions, taskFlag,
  taskLine, taskRows, tasksKeyAction, treeStep,
} from './tasks-format.js';
import { taskReviewTexts } from './texts/task-review.js';
import { proposalPending, proposalRows } from './task-review-model.js';
import { taskRulesTexts } from './texts/task-rules.js';
import { tasksPageTexts } from './texts/tasks-page.js';
import { tasksTexts } from './texts/tasks.js';

/** Wartezeit nach der Wahl eines Laufs per Pfeil, bevor task-detail geht (ms). */
export const DETAIL_DELAY_MS = 150;

/** Takt von „läuft seit“ (ms). */
const TICK_MS = 1000;

/** Rolle → Id der Teile in tasks.html (Option ids). */
export const TASKS_PAGE_IDS = Object.freeze({
  new: 'tk-new',
  runner: 'tk-runner',
  runnerNote: 'tk-runner-note',
  warnings: 'tk-warnings',
  empty: 'tk-empty',
  listScroll: 'tk-list-scroll',
  tree: 'tk-tree',
  detail: 'tk-detail',
  form: 'tk-form',
  runNow: 'tk-run-now',
  edit: 'tk-edit',
  pause: 'tk-pause',
  delete: 'tk-delete',
  stop: 'tk-stop',
  confirm: 'tk-confirm',
  confirmTitle: 'tk-confirm-title',
  confirmText: 'tk-confirm-text',
  confirmYes: 'tk-confirm-yes',
  confirmNo: 'tk-confirm-no',
  banners: 'banners',
});

/** Texte der Seite des Fensters (Option texts; die Titel der Knöpfe aus taskActions, dazu die Hinweise der Seite). */
export const TASKS_PAGE_TEXTS = Object.freeze({
  ...TASK_ACTION_TEXTS,
  create: tasksPageTexts.list.create,
  runRequested: name => tasksPageTexts.list.runRequested({ name }),
  taskGone: tasksPageTexts.list.taskGone,
  fileLink: tasksPageTexts.list.fileLink,
  // Hinweis, wenn die gewählte Aufgabe anderswo entfernt wird; das Fenster zeigt keinen (null).
  selectionGone: null,
});


// ---------- Zeichnen des Fensters (WINDOW_VIEW; unverändert aus der Seite des Fensters herausgelöst) ----------

/**
 * Symbol in einen festen Platz (ein Symbol, das sich ändert, ersetzt nur seinen Inhalt: setIcon baut bei einer Änderung neu und sonst
 * nichts, so startet sich die Drehung von „läuft“ nie neu). Nur „running“ dreht sich.
 */
function drawSymbol(slot, name, size) {
  setIcon(slot, name, { size, spin: name === 'running' });
}

/** Neuer Platz für ein Symbol (aria-hidden; das Wort daneben trägt die Bedeutung). */
const symbol = (name, tone, size) => {
  const slot = el('span', { className: 'tk-sym', attrs: { 'aria-hidden': 'true' }, dataset: tone ? { tone } : undefined });
  drawSymbol(slot, name, size);
  return slot;
};

/** Zeile aus Symbol vorweg und Wörtern (Hinweise, Warnungen der Datei): Platz und Wortknoten bleiben, es ändert sich nur der Inhalt. */
const symbolLines = new WeakMap();
function setSymbolLine(node, name, words) {
  let record = symbolLines.get(node);
  if (!record) {
    record = { slot: symbol(null, undefined, 'small'), words: el('span', { className: 'tk-line__words' }) };
    symbolLines.set(node, record);
    node.replaceChildren(record.slot, record.words);
  }
  drawSymbol(record.slot, words === '' ? null : name, 'small');
  setText(record.words, words);
}

/** Platz vor dem Wort eines Knopfs (immer derselbe Knoten, der Knopf bleibt, wie er ist: Fokus nie auf body). */
function buttonSlot(button) {
  const first = button.children[0];
  if (first && first.className === 'tk-bicon') return first;
  const slot = el('span', { className: 'tk-bicon', attrs: { 'aria-hidden': 'true' } });
  button.insertBefore(slot, button.firstChild ?? null);
  return slot;
}

/** Knopf mit Symbol vorweg (die Wörter stehen in tasks.html bzw. bei Pausieren/Aktivieren in setPauseLabel). */
function setButtonIcon(button, name) {
  if (button) drawSymbol(buttonSlot(button), name);
}

function setTitle(node, title) {
  if (title) setAttr(node, 'title', title);
  else dropAttr(node, 'title');
}

function setEnabled(button, enabled, title) {
  if (enabled) dropAttr(button, 'aria-disabled');
  else setAttr(button, 'aria-disabled', 'true');
  setTitle(button, title);
}

const isOff = button => button.getAttribute('aria-disabled') === 'true';

/** Knopf im Detail: gesperrt mit Grund (aria-disabled, Titel) oder frei mit Titel; Druck nur, wenn frei. */
function detailButton(label, { act, reason = null, title = null, action }) {
  const button = el('button', { className: 'button', text: label, attrs: { type: 'button' }, dataset: { act } }); // data-act: Kennung für den Fokus nach dem Neuaufbau
  setEnabled(button, reason === null, reason ?? title);
  onPress(button, () => { if (!isOff(button)) action(); });
  return button;
}

function section(title, ...children) {
  return el('section', { className: 'tk-dsec' }, el('h3', { className: 'tk-dsec__title', text: title }), ...children);
}

/** Füllt eine Angabenliste (dl) neu; die Liste selbst bleibt. */
function fillMeta(list, pairs) {
  const items = [];
  for (const [term, value] of pairs) items.push(el('dt', { text: term }), el('dd', { text: value }));
  list.replaceChildren(...items);
  return list;
}

function metaList(pairs) {
  return fillMeta(el('dl', { className: 'tk-meta' }), pairs);
}

/** Quelle des Kopfs: das Detail, während des Laufs mit Zustand und letztem Werkzeug aus der Liste. */
function headSource(model) {
  const { detail, run } = model;
  if (detail) return run && detail.state === 'running' && run.state === 'running' ? { ...detail, lastTool: run.lastTool ?? detail.lastTool } : detail;
  return run;
}

/**
 * Kopf eines Laufs: Name mit Zeit, Zustand (Symbol, Wort, Angaben), Hinweis und Daten. Er wird einmal gebaut und danach nur
 * aufgefrischt (update): Platz und Symbol des Zustands bleiben dieselben Knoten, damit sich die Drehung von „läuft“ beim Takt nicht
 * neu startet; Angaben und Daten sind kurzlebig und werden je Aufruf ersetzt.
 */
function createRunHead() {
  const title = el('h2', { className: 'tk-dtitle' });
  const slot = el('span', { className: 'tk-sym', attrs: { 'aria-hidden': 'true' } });
  const label = el('span');
  const facts = el('span', { className: 'tk-dfacts' });
  const state = el('p', { className: 'tk-dstate' }, slot, label, facts);
  const note = el('p', { className: 'tk-dnote' });
  note.hidden = true;
  const meta = el('dl', { className: 'tk-meta' });
  const root = el('div', { className: 'tk-dhead' }, title, state, note, meta);
  return {
    root,
    update(task, source, nowMs) {
      const head = detailHead(source, nowMs);
      const when = formatWhen(source ? source.started ?? source.scheduled : null, nowMs);
      setText(title, when ? `${task ? task.name : ''} · ${when}` : task ? task.name : '');
      setData(state, 'tone', head.tone);
      setData(slot, 'tone', head.tone);
      drawSymbol(slot, head.icon);
      setText(label, head.label);
      const parts = [];
      for (const fact of head.facts) {
        parts.push(el('span', { className: 'tk-sep', text: '·', attrs: { 'aria-hidden': 'true' } }));
        parts.push(el('span', { className: 'tk-fact', text: fact.text, attrs: { title: fact.title } }));
        if (fact.note) parts.push(el('span', { className: 'tk-fact-note', text: fact.note }));
      }
      facts.replaceChildren(...parts);
      setHidden(note, head.note === null);
      setText(note, head.note ?? '');
      fillMeta(meta, head.meta);
    },
  };
}

/** Kopf eines Laufs, der „läuft seit“ mitzählt (ctx.setLive): je Takt nur während des Laufs, um Mitternacht immer. */
function liveHead(model, ctx) {
  const head = createRunHead();
  head.update(model.task, headSource(model), ctx.now());
  const headEl = el('div', { className: 'tk-dhead-live' }, head.root);
  ctx.setLive((current, { midnight = false } = {}) => {
    const source = headSource(current);
    if (!source || (!midnight && source.state !== 'running')) return;
    head.update(current.task, source, ctx.now());
  });
  return headEl;
}

function folderButton(ctx) {
  return detailButton(tasksPageTexts.actions.folder, { act: 'folder', title: tasksPageTexts.actions.folderTitle, action: () => ctx.act.openFolder() });
}

/** Satz „Claude schlägt n Werkzeuge vor.“ in der Vermerkzeile oder null ohne Vorschlag. */
function pendingSpan(task) {
  const text = proposalPending(task, taskReviewTexts);
  return text === null ? null : el('span', { className: 'tk-dreview__pending', text });
}

/** Textknopf „Auftrag prüfen …“: öffnet den Prüf-Dialog der Aufgabe; Sperre und Titel aus taskActions(...).review. */
function reviewButton(task, actions, ctx) {
  const entry = actions && actions.review && typeof actions.review === 'object' ? actions.review : { reason: null, title: taskReviewTexts.entry.title };
  return detailButton(taskReviewTexts.entry.label, { act: 'review', reason: entry.reason ?? null, title: taskReviewTexts.entry.title, action: () => ctx.act.review(task.id) });
}

function taskView(task, ctx, actions) {
  const D = tasksPageTexts.detail;
  const nowMs = ctx.now();
  const line = taskLine(task, nowMs);
  const next = Array.isArray(task.nextRuns) ? task.nextRuns.map(at => formatWhen(at, nowMs)).filter(Boolean) : [];
  const status = line.paused
    ? el('p', { className: 'tk-dstate', dataset: { tone: 'stopped' } }, symbol('pause'), el('span', { text: tasksPageTexts.detail.paused }))
    : el('p', { className: 'tk-dstate' }, next.length > 0 ? tasksTexts.run.nextTimes({ list: next.join(', ') }) : tasksPageTexts.detail.noSchedule);
  const approval = approvalLabel(task.approval);
  const tools = Array.isArray(task.allowedTools) ? task.allowedTools.filter(t => typeof t === 'string') : [];
  const pairs = [
    [D.schedule, line.describe],
    [D.folder, typeof task.folder === 'string' ? task.folder : ''],
    [tasksTexts.fields.permission, typeof task.inheritedMode === 'string' && task.inheritedMode ? D.permission({ approval, inherited: task.inheritedMode }) : approval],
    [D.allowedTools, tools.length > 0 ? tools.join(', ') : D.noOwnTools],
    [tasksTexts.facts.model, typeof task.model === 'string' && task.model ? task.model : D.modelDefault],
    [D.effort, typeof task.effort === 'string' && task.effort ? task.effort : D.effortDefault],
    [D.budget, formatBudget(task.maxBudgetUsd) || D.noLimit],
    [D.timeLimit, Number.isInteger(task.maxMinutes) ? D.minutes({ n: task.maxMinutes }) : ''],
    [D.toastOnDone, task.toastOnDone === true ? D.yes : D.no],
  ];
  const missed = typeof task.missedNote === 'string' && task.missedNote ? el('p', { className: 'tk-dnote', text: D.missed({ note: task.missedNote }) }) : null;
  const byClaude = claudeNote(task, nowMs);
  const flag = byClaude === null ? null : el('p', { className: 'tk-dflag', text: byClaude, dataset: { tone: 'info' } });
  const review = reviewNote(task) === null ? null
    : el('p', { className: 'tk-dreview', dataset: { tone: 'warn' } }, symbol('warn', 'warn'), el('span', { text: REVIEW_NOTE }), pendingSpan(task), reviewButton(task, actions, ctx));
  return [
    el('div', { className: 'tk-dhead' }, el('h2', { className: 'tk-dtitle', text: line.name }), flag, review, status, missed, metaList(pairs)),
    section(tasksPageTexts.detail.prompt, el('pre', { className: 'tk-prompt', text: typeof task.prompt === 'string' ? task.prompt : '' })),
    el('div', { className: 'tk-dactions' }, folderButton(ctx)),
  ];
}

function waitingView(task, run, ctx, actions) {
  const nowMs = ctx.now();
  const view = runLine(run, nowMs);
  const scheduled = formatWhen(run ? run.scheduled : null, nowMs);
  const pairs = [];
  if (run && run.catchUp === true && scheduled) pairs.push([tasksTexts.fields.catchUp, scheduled]);
  else if (run && run.manual === true) pairs.push([tasksTexts.fields.started, tasksTexts.fields.manual]);
  else if (scheduled) pairs.push([tasksTexts.fields.scheduled, scheduled]);
  // Fix 1: derselbe Einstieg wie im Detail der Aufgabe.
  const review = reviewNote(task) === null ? null
    : el('p', { className: 'tk-dreview', dataset: { tone: 'warn' } }, symbol('warn', 'warn'), el('span', { text: REVIEW_NOTE }), pendingSpan(task), reviewButton(task, actions, ctx));
  return [
    el('div', { className: 'tk-dhead' },
      el('h2', { className: 'tk-dtitle', text: `${task.name} · ${scheduled || tasksTexts.fields.manual}` }),
      review,
      el('p', { className: 'tk-dstate', dataset: { tone: view.tone } }, symbol(view.icon), el('span', { text: view.label })),
      metaList(pairs)),
    el('p', { className: 'tk-muted', text: tasksPageTexts.detail.queue }),
  ];
}

function fillResult(resultEl, d, ctx) {
  const text = typeof d.resultText === 'string' ? d.resultText : '';
  if (text.trim() === '') {
    resultEl.replaceChildren(el('p', { className: 'tk-muted', text: d.state === 'running' ? tasksPageTexts.empty.noResultRunning : tasksPageTexts.empty.noResultText }));
    return;
  }
  const entry = ctx.markdown.prepare('result', `${d.taskId}/${d.runId}`, text, []);
  if (entry && entry.node) {
    ctx.markdown.attach(resultEl, [entry.node]);
    return;
  }
  const nodes = [];
  if (entry && entry.tooLong) nodes.push(el('p', { className: 'tk-muted', text: TOO_LONG_NOTE }));
  nodes.push(el('pre', { className: 'tk-raw', text }));
  resultEl.replaceChildren(...nodes);
}

/** Zeile der Regeln einer Ablehnung; null in der alten Form ohne Liste und ohne Vorschlag. */
function ruleLine(denial) {
  const T = HINT_TEXTS;
  if (Array.isArray(denial.rules)) {
    const rules = denial.rules.filter(r => typeof r === 'string' && r !== '');
    if (rules.length === 0) {
      return el('div', { className: 'tk-denial__rule tk-denial__rule--none', text: denial.folderChange === true ? taskRulesTexts.denial.folderNone : taskRulesTexts.denial.none });
    }
    const label = denial.folderChange === true ? T.rest : rules.length === 1 ? T.one : T.many;
    const parts = [label];
    rules.forEach((rule, i) => {
      if (i > 0) parts.push(', ');
      parts.push(el('code', { className: 'tk-code', text: rule }));
    });
    return el('div', { className: 'tk-denial__rule' }, ...parts);
  }
  return typeof denial.suggestion === 'string' && denial.suggestion
    ? el('div', { className: 'tk-denial__rule' }, T.one, el('code', { className: 'tk-code', text: denial.suggestion }))
    : null;
}

/**
 * Zeilen unter der Regelzeile: breiter (Regeln in code), trotz Regel (Warnung), Konnektor (Hinweis), Begründung von Claude Code
 * (eigener span mit lang="en", nur Text). Einträge aus denialNotes; ältere Läufe ohne die neuen Felder: keine Zeilen.
 */
function noteLines(denial) {
  const D = taskRulesTexts.denial;
  return denialNotes(denial, taskRulesTexts).map(note => {
    const cls = `tk-denial__note tk-denial__note--${note.kind}`;
    if (note.kind === 'broader') {
      const parts = [note.text];
      note.rules.forEach((rule, i) => {
        if (i > 0) parts.push(', ');
        parts.push(el('code', { className: 'tk-code', text: rule }));
      });
      return el('div', { className: cls }, ...parts);
    }
    if (note.kind === 'reason') {
      return el('div', { className: cls }, D.reason, el('span', { className: 'tk-denial__reason', text: note.text, attrs: { lang: 'en' } }));
    }
    return el('div', { className: cls }, symbol(note.kind === 'covered' ? 'warn' : 'info', note.kind === 'covered' ? 'warn' : 'info'),
      el('span', { className: 'tk-denial__notetext', text: note.text }));
  });
}
/** Kasten „Auftrag anpassen statt erlauben“ mit „Hinweis kopieren“. */
function hintBox(hint, ctx) {
  const T = HINT_TEXTS;
  const button = el('button', { className: 'button', text: T.copy, attrs: { type: 'button' }, dataset: { act: 'copy-hint' } });
  let timer = null;
  onPress(button, () => {
    ctx.act.copyHint(hint);
    setText(button, T.copied);
    if (timer !== null) clearTimeout(timer);
    timer = setTimeout(() => { timer = null; if (button.isConnected) setText(button, T.copy); }, HINT_COPIED_MS); // endet still, wenn der Knopf weg ist
  });
  return el('div', { className: 'tk-hint tk-hint--order', attrs: { role: 'note' } },
    el('strong', { className: 'tk-hint__title', text: T.title }),
    el('p', { className: 'tk-hint__text', text: taskRulesTexts.denial.hintBody }),
    el('div', { className: 'tk-hint__actions' }, button,
      el('details', { className: 'tk-hint__more' },
        el('summary', { className: 'tk-mcp__summary', text: T.show }),
        el('pre', { className: 'tk-raw', text: hint }))));
}

function denialsView(model, d, ctx) {
  const allow = model.actions.allow; // Regeln von „Erlauben …“ nur in taskActions
  const items = d.denials.filter(x => x && typeof x === 'object').map(denial => el('li', { className: 'tk-denial' },
    el('div', { className: 'tk-denial__head' }, symbol('lock', 'warn'), el('code', { className: 'tk-code', text: String(denial.tool ?? '') })),
    typeof denial.command === 'string' && denial.command !== ''
      ? el('pre', { className: 'tk-denial__cmd', text: denial.command })
      : typeof denial.detail === 'string' && denial.detail ? el('div', { className: 'tk-denial__detail', text: denial.detail }) : null,
    ruleLine(denial),
    ...noteLines(denial)));
  const hint = typeof d.folderHint === 'string' && d.folderHint !== '' ? hintBox(d.folderHint, ctx) : null;
  // bei „bitte prüfen“ statt des Knopfs der Grund – erst prüfen und aktivieren. tabindex -1: Weicht der
  // Knopf mit dem Fokus, bekommt ihn der Satz.
  // daneben der Textknopf „Auftrag prüfen …“ (aktiv wie pausiert); der Satz bleibt der Ersatz des Fokus.
  const action = allow.review
    ? el('div', { className: 'tk-inline tk-review-entry' },
      el('p', { className: 'tk-muted tk-review-lock', text: ctx.texts.reviewLock, attrs: { tabindex: '-1' } }),
      reviewButton(model.task, model.actions, ctx))
    : el('p', { className: 'tk-inline' }, detailButton(tasksPageTexts.actions.allow, {
      act: 'allow',
      reason: allow.reason,
      title: allow.title,
      action: () => ctx.act.allow(), // Stand beim Klick
    }));
  return section(tasksPageTexts.run.denied({ n: items.length }), el('ul', { className: 'tk-denials' }, ...items), hint, action);
}

function mcpView(servers) {
  const items = servers.map(server => {
    const view = mcpStatusView(server.status);
    return el('li', { className: 'tk-mcp__item', dataset: { tone: view.tone } },
      symbol(view.icon), el('span', { className: 'tk-mcp__name', text: String(server.name ?? '') }),
      el('span', { className: 'tk-mcp__status', text: view.text }));
  });
  return section(tasksPageTexts.run.mcp, el('details', { className: 'tk-mcp' },
    el('summary', { className: 'tk-mcp__summary', text: mcpSummary(servers) }),
    el('ul', { className: 'tk-mcp__list' }, ...items)));
}

function runView(model, ctx) {
  const { detail: d } = model;
  const parts = [liveHead(model, ctx)];
  const denials = Array.isArray(d.denials) ? d.denials.filter(x => x && typeof x === 'object') : [];
  if (denials.length > 0) parts.push(denialsView(model, { ...d, denials }, ctx));
  if (typeof d.errorText === 'string' && d.errorText.trim() !== '') parts.push(section(tasksPageTexts.run.errorMessage, el('pre', { className: 'tk-raw', text: d.errorText })));
  if (typeof d.claudeError === 'string' && d.claudeError.trim() !== '') parts.push(section(tasksPageTexts.run.claudeMessage, el('pre', { className: 'tk-raw', text: d.claudeError })));
  const resultEl = el('div', { className: 'tk-result' });
  ctx.setResultEl(resultEl);
  fillResult(resultEl, d, ctx);
  parts.push(section(tasksPageTexts.run.result, resultEl));
  const servers = Array.isArray(d.mcpServers) ? d.mcpServers.filter(s => s && typeof s === 'object') : [];
  if (servers.length > 0) parts.push(mcpView(servers));
  const resume = model.actions.continue; // Regeln von „Im Gespräch fortsetzen“ nur in taskActions
  parts.push(el('div', { className: 'tk-dactions' },
    detailButton(tasksPageTexts.actions.continue, {
      act: 'continue',
      reason: resume.reason,
      title: resume.title,
      action: () => ctx.act.continueRun(),
    }),
    folderButton(ctx)));
  return parts;
}

function loadingView(model, ctx) {
  const loading = el('p', { className: 'tk-muted', text: tasksPageTexts.empty.loadingRun });
  if (!model.run) {
    // Lauf nicht in der Liste (z. B. älter als die gezeigten): nur der Name bis zum Detail
    return [el('div', { className: 'tk-dhead' }, el('h2', { className: 'tk-dtitle', text: model.task ? model.task.name : '' })), loading];
  }
  return [liveHead(model, ctx), loading];
}

function goneView(task) {
  return [el('div', { className: 'tk-dhead' }, el('h2', { className: 'tk-dtitle', text: task ? task.name : '' })),
    el('p', { className: 'tk-muted', text: tasksPageTexts.empty.gone })];
}

/** Pause-Knopf: zuletzt gezeichnete Beschriftung je Knopf (Wort und Symbol nur beim Wechsel neu; der Platz des Symbols bleibt). */
const pauseLabels = new WeakMap();

/** Pausieren (aktiv) bzw. Aktivieren (pausiert), bei pausiert + „bitte prüfen“ „Auftrag prüfen …“; Symbole pause bzw. check. */
function setPauseLabel(button, active, toReview) {
  const key = active ? 'pause' : toReview ? 'review' : 'resume';
  if (pauseLabels.get(button) === key) return;
  pauseLabels.set(button, key);
  const slot = buttonSlot(button);
  drawSymbol(slot, active ? 'pause' : 'check');
  button.replaceChildren(slot, active ? tasksPageTexts.actions.pause : toReview ? taskReviewTexts.entry.label : tasksPageTexts.actions.resume);
}

/** Die Zeichenfunktionen des Fensters „Aufgaben“ (Standard der Option view). */
export const WINDOW_VIEW = Object.freeze({
  /** Kopfzeile „Ausführer“, Hinweis ohne Ausführer und Warnungen der Aufgaben-Datei. */
  head(state, ctx) {
    const { runner, runnerNote: noteEl, warnings } = ctx.parts;
    if (runner) {
      const line = state ? runnerLine(state, ctx.now()) : '';
      setText(runner, line);
      setTitle(runner, line); // gekürzt bei schmalem Fenster: ganz im Tooltip
      setData(runner, 'runner', state && typeof state.runner === 'string' ? state.runner : '');
    }
    if (noteEl) {
      const note = state ? runnerNote(state.runner) : null;
      setHidden(noteEl, note === null);
      setSymbolLine(noteEl, 'warn', note === null ? '' : note);
    }
    if (warnings) {
      const list = state && Array.isArray(state.warnings) ? state.warnings.filter(w => typeof w === 'string' && w !== '') : [];
      setHidden(warnings, list.length === 0);
      setSymbolLine(warnings, 'warn', list.length === 0 ? '' : tasksPageTexts.list.warnings({ list: list.join(' · ') }));
    }
  },
  row: Object.freeze({
    create(row) {
      const li = el('li', {
        className: `tk-item tk-item--${row.kind}`,
        attrs: { role: 'treeitem', 'aria-level': String(row.level), 'aria-selected': 'false', tabindex: '-1' },
        dataset: { key: row.key },
      });
      let parts;
      if (row.kind === 'task') {
        parts = {
          twisty: el('span', { className: 'tk-twisty', attrs: { 'aria-hidden': 'true' } }),
          name: el('span', { className: 'tk-task__name' }),
          describe: el('span', { className: 'tk-task__describe' }),
          flagSym: symbol(null, undefined, 'small'),
          flagWord: el('span', { className: 'tk-flag__word' }),
          nextSym: symbol(null, undefined, 'small'),
          nextWord: el('span', { className: 'tk-next__word' }),
          dot: el('span', { className: 'tk-dot', attrs: { 'aria-hidden': 'true' } }),
          dotText: el('span', { className: 'visually-hidden' }),
        };
        parts.flag = el('span', { className: 'tk-task__flag' }, parts.flagSym, parts.flagWord); // Vermerk „von Claude“ / „bitte prüfen“: Symbol und Wort
        parts.next = el('span', { className: 'tk-task__next' }, parts.nextSym, parts.nextWord);
        parts.flag.hidden = true;
        parts.line = el('div', { className: 'tk-row tk-row--task' }, parts.twisty, parts.name, parts.describe, parts.flag, parts.next, parts.dot, parts.dotText);
        li.append(parts.line);
      } else if (row.kind === 'more') {
        parts = { label: el('span', { className: 'tk-more' }) };
        parts.line = el('div', { className: 'tk-row tk-row--more' }, parts.label);
        li.append(parts.line);
      } else {
        parts = {
          symbol: el('span', { className: 'tk-sym', attrs: { 'aria-hidden': 'true' } }),
          when: el('span', { className: 'tk-when' }),
          text: el('span', { className: 'tk-text' }),
          dot: el('span', { className: 'tk-dot', attrs: { 'aria-hidden': 'true' } }),
          dotText: el('span', { className: 'visually-hidden' }),
          note: el('span', { className: 'tk-note' }),
        };
        parts.line = el('div', { className: 'tk-row tk-row--run' }, parts.symbol, parts.when, parts.text, parts.dot, parts.dotText);
        li.append(parts.line, parts.note);
      }
      return { li, kind: row.kind, parts, twisty: parts.twisty ?? null };
    },
    update(entry, row, ctx) {
      const { li, parts } = entry;
      const nowMs = ctx.now();
      if (row.kind === 'task') {
        const line = taskLine(row.task, nowMs);
        drawSymbol(parts.twisty, row.expanded === null || row.expanded === undefined ? null : row.expanded ? 'chevronDown' : 'chevronRight', 'small');
        if (row.expanded === null || row.expanded === undefined) dropAttr(li, 'aria-expanded');
        else setAttr(li, 'aria-expanded', String(row.expanded));
        setText(parts.name, line.name);
        setText(parts.describe, line.describe);
        const flag = taskFlag(row.task, nowMs);
        setHidden(parts.flag, flag === null);
        drawSymbol(parts.flagSym, flag ? flag.icon : null, 'small');
        setText(parts.flagWord, flag ? flag.text : '');
        setData(parts.flag, 'tone', flag ? flag.tone : '');
        setTitle(parts.flag, flag ? flag.title : '');
        drawSymbol(parts.nextSym, line.paused ? 'pause' : null, 'small');
        setText(parts.nextWord, line.next);
        setData(li, 'paused', String(line.paused));
        setTitle(parts.line, line.title);
        const dot = ctx.hiddenUnseen(row);
        setHidden(parts.dot, !dot);
        setText(parts.dotText, dot ? tasksPageTexts.list.dotResults : '');
      } else if (row.kind === 'more') {
        setText(parts.label, moreLabel(row));
      } else {
        const view = runLine(row.run, nowMs);
        drawSymbol(parts.symbol, view.icon);
        setText(parts.when, view.when);
        setText(parts.text, view.text);
        setData(parts.line, 'tone', view.tone);
        setTitle(parts.line, view.title);
        setHidden(parts.note, view.note === null);
        setText(parts.note, view.note ?? '');
        const unseen = runUnseen(row.run, row.task);
        setHidden(parts.dot, !unseen);
        setText(parts.dotText, unseen ? tasksPageTexts.list.dotNew : '');
      }
    },
  }),
  detail(model, ctx) {
    if (!model.state) return [el('p', { className: 'tk-muted', text: tasksPageTexts.empty.loadingTasks })];
    switch (model.kind) {
      case 'task': return taskView(model.task, ctx, model.actions);
      case 'waiting': return waitingView(model.task, model.run, ctx, model.actions);
      case 'run': return runView(model, ctx);
      case 'loading': return loadingView(model, ctx);
      case 'gone': return goneView(model.task);
      default: {
        const tasks = Array.isArray(model.state.tasks) ? model.state.tasks : [];
        return [el('p', { className: 'tk-muted', text: tasks.length > 0 ? tasksPageTexts.empty.pick : '' })];
      }
    }
  },
  /** Kopf und Fuß: „Neue Aufgabe“ und die fünf Knöpfe aus den Handlungen (Titel = Grund der Sperre), je mit Symbol vorweg. */
  toolbar(actions, ctx) {
    const { parts } = ctx;
    if (parts.new) { setButtonIcon(parts.new, 'added'); setEnabled(parts.new, actions.create.enabled, actions.create.title); }
    if (parts.runNow) { setButtonIcon(parts.runNow, 'play'); setEnabled(parts.runNow, actions.runNow.enabled, actions.runNow.title); }
    if (parts.edit) { setButtonIcon(parts.edit, 'changed'); setEnabled(parts.edit, actions.edit.enabled, actions.edit.title); }
    if (parts.pause) {
      setPauseLabel(parts.pause, !actions.pause.resume, actions.pause.toReview === true);
      setEnabled(parts.pause, actions.pause.enabled, actions.pause.title);
    }
    if (parts.delete) { setButtonIcon(parts.delete, 'deleted'); setEnabled(parts.delete, actions.remove.enabled, actions.remove.title); }
    if (parts.stop) { setButtonIcon(parts.stop, 'ended'); setEnabled(parts.stop, actions.stop.enabled, actions.stop.title); }
  },
  focusStandIn: '.tk-review-lock',
});

// ---------- Seite ----------

/**
 * @param {{ bridge: { send: Function, on: Function, log?: Function }, byId: (id: string) => any, doc?: Document,
 *   win?: Window | null, startBridge?: () => void, setTheme?: (setting: unknown) => void, now?: () => number,
 *   markdownit?: Function | null, prism?: object | null, form?: ((api: object) => { open: Function, isOpen?: Function }) | null,
 *   ids?: object, keyRoot?: EventTarget | null, passKey?: Function, keysEnabled?: Function, closeKey?: boolean,
 *   runNowAreas?: string[] | null, seenWhen?: Function | null, ticking?: Function, handshake?: boolean, listenSelect?: boolean,
 *   continueType?: string, newFolder?: Function, notices?: object | null, texts?: object, view?: object, prepare?: Function | null,
 *   holdWhile?: Function, autoSelectFirst?: boolean, onOutside?: ((taskId: string, why: string) => void) | null,
 *   onConfirmClosed?: () => void }} options
 */
export function createTasksPage({
  bridge, byId, doc = document, win = typeof window !== 'undefined' ? window : null, startBridge = () => {},
  setTheme = () => {}, now = () => Date.now(), markdownit, prism = null, form = null,
  ids = TASKS_PAGE_IDS, keyRoot = null, passKey = () => false, keysEnabled = () => true, closeKey = true, runNowAreas = null,
  seenWhen = null, ticking = () => true, handshake = true, listenSelect = true, continueType = 'task-continue',
  newFolder = () => '', notices = null, texts = TASKS_PAGE_TEXTS, view = WINDOW_VIEW, prepare = null,
  holdWhile = () => false, autoSelectFirst = true, onOutside = null, onConfirmClosed = () => {},
}) {
  const send = (type, fields) => bridge.send(type, fields);
  const log = text => { if (typeof bridge.log === 'function') bridge.log('warn', text); }; // de: Protokoll
  const say = { ...TASKS_PAGE_TEXTS, ...(texts && typeof texts === 'object' ? texts : {}) };
  const requested = name => (typeof say.runRequested === 'function' ? say.runRequested(name) : String(say.runRequested));

  // Teile nach Rollen (Option ids); fehlt eine Rolle oder ist sie null, fehlt der Teil.
  const table = ids && typeof ids === 'object' ? ids : {};
  const part = role => (typeof table[role] === 'string' && table[role] !== '' ? byId(table[role]) ?? null : null);
  const parts = Object.freeze(Object.fromEntries(Object.keys(TASKS_PAGE_IDS).map(role => [role, part(role)])));
  const newButton = parts.new;
  const tree = parts.tree;
  const detailEl = parts.detail;
  const scroller = parts.listScroll ?? tree;
  const formEl = parts.form;
  const emptyEl = parts.empty;
  const confirmEl = parts.confirm && parts.confirmTitle && parts.confirmText && parts.confirmYes && parts.confirmNo ? parts.confirm : null;
  const confirmTitle = parts.confirmTitle;
  const confirmText = parts.confirmText;
  const confirmYes = parts.confirmYes;
  const confirmNo = parts.confirmNo;

  // Hinweise: über den Stapel des Aufrufers (Option notices) oder die eigene Leiste ids.banners.
  const bannerBar = notices || !parts.banners ? null : createBannerBar(parts.banners, doc, { onClosed: () => focusHome() });
  const notify = {
    show: (level, text, scope) => {
      if (notices) { if (typeof notices.show === 'function') notices.show(level, text, scope); } else if (bannerBar) bannerBar.show(level, text, scope);
    },
    notice: text => {
      if (notices) { if (typeof notices.notice === 'function') notices.notice(text); } else if (bannerBar) bannerBar.notice(text);
    },
  };

  // Ergebnis als Markdown (wie agents-page.js); ein Eintrag je gezeigtem Lauf (reset beim Wechsel).
  let resultEl = null;
  const markdown = markdownit === undefined ? null : createDetailMarkdownDom(markdownit, { prism, onLink: info => openLink(info), log, webSchemes: ['http', 'https'] });
  const memo = createDetailMarkdown({ markdown, scope: () => resultEl });

  let state = null; // letzter tasks-state
  let rows = []; // gezeichnete Zeilen (taskRows über die Aufgaben aus prepare)
  let shownIds = new Set(); // Aufgaben, die die Liste zeigt (prepare)
  let shownTasks = [];
  const rowEls = new Map(); // Schlüssel → Eintrag der Ansicht ({ li, … })
  const openState = new Map(); // Aufgabe → aufgeklappt
  const showAll = new Set();
  let hovering = false;
  let pendingOrder = false;
  let forceNext = false; // eigene Aktion (Starten, Pausieren, Löschen, Speichern): der nächste Stand gilt sofort
  let selection = null; // { key, kind, taskId, runId, index }
  let detail = null; // task-run-detail der Wahl
  let detailSig = '';
  let detailTimer = null;
  let live = null; // Auffrischen von „läuft seit“ im gezeigten Lauf (ctx.setLive)
  let tickTimer = null;
  const seenSent = new Set();
  let pendingSelect = null; // task-select vor dem ersten Stand
  let pendingTask = null; // selectTask des Formulars vor dem Stand mit der Aufgabe
  let confirmTask = null;
  const deletedIds = new Set(); // über die eigene Rückfrage gelöscht
  let confirmReturn = null;
  let firstState = true;
  let ready = false;
  let formHandle = null; // Formular, gesetzt am Ende des Aufbaus

  // ---------- Hilfen ----------

  const taskById = id => (state && Array.isArray(state.tasks) ? state.tasks.find(t => t && t.id === id) ?? null : null);
  const selectedTask = () => (selection ? taskById(selection.taskId) : null);
  const runsOf = task => (task && Array.isArray(task.runs) ? task.runs.filter(r => r && typeof r === 'object') : []);
  const rowOf = key => rows.find(r => r.key === key) ?? null;
  const formOpen = () => !!formHandle && typeof formHandle.isOpen === 'function' && formHandle.isOpen() === true;
  const confirmOpen = () => !!confirmEl && !confirmEl.hidden;
  const holding = () => hovering || holdWhile() === true;
  const seenNow = () => (typeof seenWhen === 'function' ? seenWhen() === true : typeof doc.hasFocus !== 'function' || !!doc.hasFocus());

  /** Der Lauf der Wahl, wie die Liste ihn kennt (null, wenn er dort nicht steht). */
  function listRun() {
    if (!selection || selection.kind !== 'run') return null;
    return runsOf(taskById(selection.taskId)).find(r => r.runId === selection.runId) ?? null;
  }

  /** Was mit der Wahl geht (taskActions, tasks-format.js) und „Neu“. */
  function actionsNow() {
    const actions = taskActions(selectedTask(), {
      selectionKind: selection ? selection.kind : null, runner: state ? state.runner : undefined, hasForm: !!formHandle, texts: say,
      detail: selection && selection.kind === 'run' ? detail : null,
    });
    actions.create = formHandle ? { enabled: true, reason: null, title: say.create } : { enabled: false, reason: say.noForm, title: say.noForm };
    return actions;
  }

  /** Ungesehene Läufe einer Aufgabe, die die Liste gerade nicht zeigt (zugeklappt oder hinter „weitere“). */
  function hiddenUnseen(row) {
    const runs = runsOf(row.task);
    const shown = row.expanded !== true ? 0 : showAll.has(row.taskId) ? runs.length : RUNS_SHOWN;
    return runs.slice(shown).some(run => runUnseen(run, row.task));
  }

  // ---------- Liste ----------

  function createRow(row) {
    const entry = view.row.create(row, ctx);
    setData(entry.li, 'key', row.key);
    rowEls.set(row.key, entry);
    return entry;
  }

  function updateRow(row) {
    const entry = rowEls.get(row.key);
    if (entry) view.row.update(entry, row, ctx);
  }

  /** Schlüssel der Zeile mit dem Tab-Halt: die Wahl, sonst die Zeile ihrer Aufgabe, sonst die erste. */
  function tabStopKey() {
    if (selection && rowEls.has(selection.key)) return selection.key;
    if (selection && rowEls.has(`t:${selection.taskId}`)) return `t:${selection.taskId}`;
    return rows.length > 0 ? rows[0].key : null;
  }

  function syncTabStop() {
    const stop = tabStopKey();
    for (const [key, entry] of rowEls) {
      setAttr(entry.li, 'tabindex', key === stop ? '0' : '-1');
      setAttr(entry.li, 'aria-selected', String(!!selection && key === selection.key));
    }
  }

  function focusedKey() {
    const active = doc.activeElement;
    return active && tree.contains(active) && active.dataset ? active.dataset.key ?? null : null;
  }

  /** Aufgaben der Liste (Option prepare): Umfang, Filter, Suche und Reihenfolge; dazu, was beim ersten Zeichnen offen ist. */
  function prepared() {
    const all = state && Array.isArray(state.tasks) ? state.tasks : [];
    if (typeof prepare !== 'function' || !state) return { tasks: all, open: null };
    const result = prepare(state);
    return {
      tasks: result && Array.isArray(result.tasks) ? result.tasks : all,
      open: result && typeof result.open === 'function' ? result.open : null,
    };
  }

  function drawList(force = false) {
    const scope = prepared();
    shownTasks = scope.tasks.filter(task => task && typeof task.id === 'string' && task.id !== '');
    shownIds = new Set(shownTasks.map(task => task.id));
    for (const task of shownTasks) if (!openState.has(task.id)) openState.set(task.id, scope.open ? !!scope.open(task) : true);
    const collapsed = new Set();
    for (const [id, open] of openState) if (!open) collapsed.add(id);
    const next = taskRows({ tasks: shownTasks }, { collapsed, showAll });
    const sameOrder = next.length === rows.length && next.every((row, i) => row.key === rows[i].key);
    // Nur eine reine Umsortierung (dieselben Zeilen) wartet bis zum Verlassen; Neues und Wegfallendes gilt sofort.
    const known = new Set(rows.map(row => row.key));
    const sameSet = next.length === rows.length && next.every(row => known.has(row.key));
    if (!sameOrder && sameSet && holding() && !force) {
      pendingOrder = true;
      const byKey = new Map(next.map(row => [row.key, row]));
      rows = rows.map(row => byKey.get(row.key) ?? row);
      for (const row of rows) updateRow(row);
      return;
    }
    pendingOrder = false;
    const hadFocus = focusedKey();
    rows = next;
    const keep = new Set(next.map(row => row.key));
    for (const [key, entry] of rowEls) {
      if (keep.has(key)) continue;
      entry.li.remove();
      rowEls.delete(key);
    }
    const nodes = next.map(row => (rowEls.get(row.key) ?? createRow(row)).li);
    for (const row of next) updateRow(row);
    placeInOrder(tree, nodes);
    if (emptyEl) setHidden(emptyEl, !(state && Array.isArray(state.tasks) && state.tasks.length === 0));
    syncTabStop();
    if (hadFocus !== null && !keep.has(hadFocus)) focusRow(tabStopKey());
  }

  function focusRow(key) {
    if (formOpen()) return false; // das offene Formular behält den Fokus
    const entry = key ? rowEls.get(key) : null;
    if (!entry) return false;
    entry.li.focus({ preventScroll: true });
    scrollWithin(scroller, entry.li, { block: 'nearest' });
    return true;
  }

  function focusHome() {
    if (formOpen()) return;
    if (focusRow(tabStopKey())) return;
    if (newButton) newButton.focus();
  }

  const isOpen = taskId => openState.get(taskId) !== false;

  function toggle(taskId) {
    openState.set(taskId, !isOpen(taskId));
    drawList(true);
  }

  function toggleAll(taskId) {
    if (showAll.has(taskId)) showAll.delete(taskId);
    else showAll.add(taskId);
    drawList(true);
  }

  // ---------- Wahl ----------

  function parseKey(key) {
    const parsed = parseRowKey(key); // das Format der Schlüssel steht in tasks-format.js
    return parsed ? { kind: parsed.kind, taskId: parsed.taskId, runId: parsed.runId } : null;
  }

  function select(key, { focus = false, immediate = false } = {}) {
    const row = rowOf(key);
    const parsed = row ?? parseKey(key);
    if (!parsed) return;
    const changed = !selection || selection.key !== key;
    selection = { key, kind: parsed.kind, taskId: parsed.taskId, runId: parsed.runId ?? null, index: row ? rows.indexOf(row) : -1 };
    if (changed) {
      detail = null;
      detailSig = '';
      memo.reset();
      detailEl.scrollTop = 0;
    }
    syncTabStop();
    drawToolbar();
    drawDetail();
    // Ein erneuter Klick auf den schon gewählten Lauf mit Detail lädt nichts neu.
    if (selection.kind === 'run' && (changed || (immediate && !detail))) requestDetail(immediate);
    if (focus) focusRow(key);
  }

  function requestDetail(immediate) {
    if (detailTimer !== null) clearTimeout(detailTimer);
    detailTimer = null;
    if (!selection || selection.kind !== 'run' || !selection.runId) return;
    const want = { taskId: selection.taskId, runId: selection.runId };
    const go = () => {
      detailTimer = null;
      if (selection && selection.kind === 'run' && selection.taskId === want.taskId && selection.runId === want.runId) send('task-detail', want);
    };
    if (immediate) go();
    else detailTimer = setTimeout(go, DETAIL_DELAY_MS);
  }

  /** „Gesehen“: beendeter, ungesehener Lauf mit Detail, Fenster vorn (Option seenWhen); einmal je Lauf. */
  function markSeen() {
    if (!selection || selection.kind !== 'run' || !detail) return;
    if (detail.state === 'running' || detail.state === 'waiting') return;
    const run = listRun();
    if (run && run.seen === true) return;
    if (!seenNow()) return;
    if (seenSent.has(selection.key)) return;
    seenSent.add(selection.key);
    send('task-seen', { taskId: selection.taskId, runId: selection.runId });
  }

  function clearSelection() {
    selection = null;
    detail = null;
    detailSig = '';
    memo.reset();
  }

  /** Eine Aufgabe, die gewählt werden soll, steht nicht in der Liste (prepare): dem Aufrufer melden. */
  function outside(taskId, why) {
    if (typeof onOutside === 'function') onOutside(taskId, why);
  }

  /**
   * Nach einem neuen Stand: Wahl einer verschwundenen Aufgabe auf die nächste (mit texts.selectionGone als Hinweis, außer
   * nach dem eigenen Löschen); einer, die prepare nicht mehr zeigt, auf nichts; wartender Lauf weg → seine Aufgabe.
   */
  function reconcileSelection() {
    if (pendingTask !== null && taskById(pendingTask)) {
      const id = pendingTask;
      pendingTask = null;
      if (shownIds.has(id)) {
        select(`t:${id}`, { focus: true });
        return;
      }
      outside(id, 'saved');
    }
    if (!selection) return;
    if (!taskById(selection.taskId)) {
      const gone = selection.taskId;
      const tasksRows = rows.filter(row => row.kind === 'task');
      const next = tasksRows.find(row => rows.indexOf(row) >= selection.index) ?? tasksRows[tasksRows.length - 1] ?? null;
      const hadFocus = doc.activeElement === doc.body || focusedKey() !== null;
      clearSelection();
      // verschwunden durch einen anderen (anderes Fenster, Claude, tasks.json) – Hinweis.
      if (typeof say.selectionGone === 'string' && say.selectionGone !== '' && !deletedIds.has(gone)) notify.notice(say.selectionGone);
      if (next) select(next.key, { focus: hadFocus });
      return;
    }
    if (!shownIds.has(selection.taskId)) {
      clearSelection();
      syncTabStop();
      return;
    }
    if (selection.kind === 'waiting' && !rowOf(selection.key) && !pendingOrder) select(`t:${selection.taskId}`);
  }

  function applySelect() {
    if (!state || pendingSelect === null) return;
    const { taskId, runId } = pendingSelect;
    pendingSelect = null;
    const task = taskById(taskId);
    if (!task) {
      notify.notice(say.taskGone);
      return;
    }
    if (!shownIds.has(taskId)) {
      outside(taskId, 'select'); // nicht im Umfang: der Aufrufer stellt ihn passend und wählt erneut
      return;
    }
    openState.set(taskId, true);
    if (runId !== null && runsOf(task).findIndex(run => run.runId === runId) >= RUNS_SHOWN) showAll.add(taskId);
    drawList(true);
    select(runId === null ? `t:${taskId}` : `r:${taskId}:${runId}`, { focus: true, immediate: true });
  }

  /** Wahl von außen (Zentrale: Fahrplan, Kontextmenü): nur, was die Liste zeigt; expand klappt die Aufgabe auf. */
  function selectFromOutside(key, { focus = false, expand = false } = {}) {
    const parsed = parseKey(key);
    if (!parsed || !taskById(parsed.taskId) || !shownIds.has(parsed.taskId)) return false;
    if (expand === true) {
      openState.set(parsed.taskId, true);
      if (parsed.kind === 'run' && runsOf(taskById(parsed.taskId)).findIndex(run => run.runId === parsed.runId) >= RUNS_SHOWN) showAll.add(parsed.taskId);
      drawList(true);
    }
    select(key, { focus: focus === true, immediate: true });
    return true;
  }

  // ---------- Handlungen ----------

  function openForm(request) {
    if (!formHandle || typeof formHandle.open !== 'function') return false;
    return formHandle.open(request) !== false; // false = nichts geöffnet; ein Formular ohne Rückgabe (älter) zählt als geöffnet
  }

  /**
   * Der Einstieg „Auftrag prüfen …“: öffnet den Prüf-Dialog für taskId, sonst für die gewählte Aufgabe, ohne die Wahl
   * zu ändern. Frei nur nach taskActions(…).review (Vermerk, Formular); Rückgabe true, wenn der Dialog offen ist.
   */
  function review(taskId) {
    const task = typeof taskId === 'string' && taskId !== '' ? taskById(taskId) : selectedTask();
    if (!task) return false;
    const entry = taskActions(task, { selectionKind: 'task', runner: state ? state.runner : undefined, hasForm: !!formHandle, texts: say }).review;
    if (!entry.enabled) return false;
    return openForm({ mode: 'review', task });
  }

  function runNow() {
    const task = selectedTask();
    if (!task || !actionsNow().runNow.enabled) return false;
    forceNext = true;
    send('task-run-now', { taskId: task.id });
    notify.notice(requested(task.name));
    return true;
  }

  function togglePause({ withStand = true } = {}) {
    const task = selectedTask();
    const pause = actionsNow().pause;
    if (!task || !pause.enabled) return false;
    // Fortsetzen einer PAUSIERTEN Aufgabe mit Vermerk bestätigt keinen Auftrag, den das Fenster nicht zeigt –
    // es öffnet den Prüf-Dialog und sendet nichts. „Pausieren“ einer aktiven Aufgabe mit Vermerk hält wie in 1.4.0 sofort an.
    if (pause.toReview) return review(task.id);
    forceNext = true;
    const fields = { taskId: task.id, active: pause.resume };
    // der Stand „von Claude“ aus diesem tasks-state, nur wenn das Detail die Aufgabe zeigt.
    // withStand: false: ohne den Stand.
    if (withStand !== false && pause.changedAt !== null) fields.changedAt = pause.changedAt;
    send('task-set-active', fields);
    return true;
  }

  function stopRun() {
    const task = selectedTask();
    const stop = actionsNow().stop; // der laufende Lauf steht in taskActions
    if (!task || !stop.enabled || stop.runId === null) return false;
    send('task-stop', { taskId: task.id, runId: stop.runId });
    return true;
  }

  function editTask() {
    const task = selectedTask();
    if (!task || !actionsNow().edit.enabled) return false;
    return openForm({ mode: 'edit', task });
  }

  function removeTask() {
    if (!actionsNow().remove.enabled) return false;
    return openConfirm(selectedTask());
  }

  function createTask() {
    if (!formHandle) return false;
    const folder = newFolder();
    return openForm(typeof folder === 'string' && folder !== '' ? { mode: 'new', folder } : { mode: 'new' });
  }

  function openFolder() {
    const task = selectedTask();
    if (!task) return false;
    send('task-open-folder', { taskId: task.id });
    return true;
  }

  function continueRun() {
    if (!actionsNow().continue.enabled) return false; // nur mit Detail des gewählten Laufs und canContinue (taskActions)
    send(continueType, { taskId: detail.taskId, runId: detail.runId });
    return true;
  }

  function allow() {
    const task = selectedTask();
    if (!task || !actionsNow().allow.enabled) return false; // Ablehnungen, nicht „bitte prüfen“, Formular (taskActions)
    const denials = detail.denials.filter(x => x && typeof x === 'object');
    return openForm({ mode: 'allow', task, detail: { ...detail, denials } }); // Stand beim Klick
  }

  function toTask() {
    if (!selection || selection.kind === 'task') return false;
    select(`t:${selection.taskId}`, { immediate: true });
    return true;
  }

  /** „Hinweis kopieren“: nur schreiben; der Host legt den Text in die Zwischenablage. */
  function copyHint(text) {
    if (typeof text !== 'string' || text === '') return false;
    send('clipboard-write', { text });
    return true;
  }

  const act = Object.freeze({
    copyHint, runNow, togglePause, review, stop: stopRun, edit: editTask, remove: removeTask, openFolder, continueRun, allow, toTask, create: createTask,
  });

  // Fußknöpfe des Fensters (fehlen in der Zentrale): Knopf → Handlung.
  if (parts.runNow) onPress(parts.runNow, () => act.runNow());
  if (parts.pause) onPress(parts.pause, () => act.togglePause());
  if (parts.stop) onPress(parts.stop, () => act.stop());
  if (parts.delete) onPress(parts.delete, () => act.remove());
  if (parts.new) onPress(parts.new, () => act.create());
  if (parts.edit) onPress(parts.edit, () => act.edit());

  function drawToolbar() {
    view.toolbar(actionsNow(), ctx);
  }

  // ---------- Rückfrage vor dem Löschen ----------

  function openConfirm(task) {
    if (!confirmEl || !task || !confirmEl.hidden) return false;
    const question = deleteQuestion(task);
    confirmTask = task.id;
    confirmReturn = doc.activeElement;
    setText(confirmTitle, question.title);
    setText(confirmText, question.text);
    confirmEl.hidden = false;
    confirmNo.focus();
    return true;
  }

  /** Schließt die Rückfrage und meldet es danach (Option onConfirmClosed: die Zentrale schiebt ein task-select bis dahin auf). */
  function closeConfirm(yes) {
    if (!confirmEl || confirmEl.hidden) return;
    closeConfirmNow(yes);
    onConfirmClosed();
  }

  function closeConfirmNow(yes) {
    confirmEl.hidden = true;
    const id = confirmTask;
    confirmTask = null;
    const back = confirmReturn;
    confirmReturn = null;
    if (yes && id) {
      forceNext = true;
      deletedIds.add(id);
      send('task-delete', { taskId: id });
      // Die nächste Aufgabe wählen (der Stand ohne die gelöschte folgt vom Host).
      const tasksRows = rows.filter(row => row.kind === 'task');
      const at = tasksRows.findIndex(row => row.taskId === id);
      const next = tasksRows[at + 1] ?? tasksRows[at - 1] ?? null;
      const inTree = !!back && tree.contains(back);
      if (next) select(next.key, { focus: inTree });
      else {
        selection = null;
        syncTabStop();
        drawToolbar();
        drawDetail();
      }
      if (inTree && next) return;
    }
    if (back && back.isConnected && typeof back.focus === 'function') back.focus();
    else focusHome();
  }

  if (confirmEl) {
    onPress(confirmYes, () => closeConfirm(true));
    onPress(confirmNo, () => closeConfirm(false));
    confirmEl.addEventListener('click', ev => { if (ev.target === confirmEl) closeConfirm(false); });
    // Fokusfalle wie close-background.js: Ein Druck auf die Abdeckung oder den Text holt den Fokus nicht aus dem Dialog
    // (sonst läge er auf body, und Esc käme nicht an); Esc und Tab gelten auf Dokumentebene, solange die Rückfrage offen
    // ist; ein Fokus außerhalb (focusin) kehrt zurück. Alt+F4 bleibt der Seite (tasksKeyAction).
    confirmEl.addEventListener('mousedown', ev => {
      for (let node = ev.target; node && node !== confirmEl; node = node.parentNode) if (node.tagName === 'BUTTON') return;
      ev.preventDefault();
    });
    doc.addEventListener('keydown', ev => {
      if (confirmEl.hidden || ev.defaultPrevented) return;
      if (ev.key === 'Escape' && !ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey) {
        ev.preventDefault();
        closeConfirm(false);
        return;
      }
      if (ev.key === 'Tab' && !ev.ctrlKey && !ev.altKey && !ev.metaKey) {
        ev.preventDefault();
        const at = ev.shiftKey ? (doc.activeElement === confirmNo ? confirmYes : confirmNo) : (doc.activeElement === confirmYes ? confirmNo : confirmYes);
        at.focus();
      }
    });
    doc.addEventListener('focusin', ev => {
      if (confirmEl.hidden || confirmEl.contains(ev.target)) return;
      confirmNo.focus();
    });
  }

  // ---------- Detail ----------

  function openLink(info) {
    if (!info || typeof info.target !== 'string' || info.target === '') return;
    if (info.kind === 'web' && /^https?:/i.test(info.target)) {
      send('open-link', { uri: info.target });
      return;
    }
    notify.notice(say.fileLink);
  }

  /** Was das Detail zeigt (Vertrag im Kopf: model). */
  function detailModel() {
    const model = { kind: 'none', task: null, run: null, detail: null, actions: actionsNow(), state };
    if (!state) return model;
    const task = selectedTask();
    if (!selection || !task) return model;
    model.task = task;
    if (selection.kind === 'run') {
      const run = listRun();
      model.run = run;
      model.detail = detail;
      // Ohne Detail und ohne Zeile im Stand gibt es den Lauf nicht mehr (gelöscht oder aufgeräumt): klarer Text statt „Lade …“.
      model.kind = detail ? 'run' : run ? 'loading' : 'gone';
    } else if (selection.kind === 'waiting') {
      model.kind = 'waiting';
      model.run = rowOf(selection.key)?.run ?? null;
    } else {
      model.kind = 'task'; // auch „weitere Läufe“: das Detail zeigt die Aufgabe
    }
    return model;
  }

  /** Signatur des Details: nur bei einer Änderung baut es neu (Bildlauf, Fokus und Ergebnis bleiben sonst stehen). */
  function signatureOf(model) {
    if (!model.state) return 'loading';
    let sig;
    switch (model.kind) {
      // „bitte prüfen“ gehört zur Signatur: kommt oder geht der Vermerk, baut das Detail neu.
      case 'run': sig = `run:${selection.key}${reviewNote(model.task) !== null ? ':review' : ''}`; break;
      case 'gone': sig = `gone:${selection.key}`; break;
      case 'loading': sig = `load:${selection.key}`; break;
      // Fix 1: Vermerk und Zustand gehören dazu – die Zeile „Auftrag prüfen …“ kommt und geht mit ihnen.
      case 'waiting': sig = `wait:${selection.key}:${JSON.stringify(model.run)}:${model.task.name}:${reviewNote(model.task) !== null}:${model.task.active === false}:${JSON.stringify(proposalRows(model.task))}`; break;
      case 'task': {
        const { runs, ...definition } = model.task;
        sig = `task:${JSON.stringify(definition)}`;
        break;
      }
      default: {
        const total = Array.isArray(model.state.tasks) ? model.state.tasks.length : 0;
        sig = `none:${total > 0}:${shownIds.size > 0}`;
      }
    }
    if (typeof view.detailKey === 'function') sig += `|${view.detailKey(model, ctx)}`;
    return sig;
  }

  function replaceDetail(sig, nodes) {
    // Liegt der Fokus auf einem Knopf des Details, geht er an den gleich beschrifteten Knopf des neuen Aufbaus; lag er
    // auf dem Satz „Erst prüfen …“ (view.focusStandIn), an den neuen Satz.
    const standIn = typeof view.focusStandIn === 'string' && view.focusStandIn !== '' ? view.focusStandIn : null;
    const had = doc.activeElement;
    const inside = had && had !== detailEl && detailEl.contains(had);
    // Der Knopf wird nur an seiner Kennung data-act erkannt, nie an der Beschriftung;
    // ein Knopf ohne data-act behält den Fokus nicht (alle Knöpfe des Details tragen eine Kennung).
    const mark = inside && had.tagName === 'BUTTON' ? { act: had.dataset?.act ?? null } : null;
    const onStandIn = inside && standIn !== null && had.matches(standIn);
    detailSig = sig;
    detailEl.replaceChildren(...nodes);
    memo.flush();
    if (mark === null && !onStandIn) return;
    const again = mark === null || mark.act === null ? null : [...detailEl.querySelectorAll('button')].find(b => b.dataset?.act === mark.act);
    // Nie auf body: Weicht „Erlauben …“ dem Satz mit dem Grund, bekommt ihn der Satz, sonst das Detail.
    (again ?? (standIn !== null ? detailEl.querySelector(standIn) : null) ?? detailEl).focus({ preventScroll: true });
  }

  function callLive(model, midnight) {
    if (live && selection && selection.kind === 'run') live(model, { midnight });
  }

  function drawDetail(force = false) {
    const model = detailModel();
    const sig = signatureOf(model);
    if (!model.state) {
      if (detailSig !== sig) rebuildDetail(sig, model);
      return;
    }
    if (!force && sig === detailSig) {
      if (model.kind === 'run' || model.kind === 'loading' || model.kind === 'gone') callLive(model, false);
      return;
    }
    rebuildDetail(sig, model);
  }

  function rebuildDetail(sig, model) {
    live = null;
    resultEl = null;
    replaceDetail(sig, view.detail(model, ctx));
  }

  // ---------- „läuft seit“ ----------

  function anyRunning() {
    return shownTasks.some(task => runsOf(task).some(run => run.state === 'running'));
  }

  function stopTick() {
    if (tickTimer === null) return;
    clearInterval(tickTimer);
    tickTimer = null;
  }

  function tick() {
    if (ticking() !== true) {
      stopTick(); // Bereich versteckt oder Zentrale nicht aktiv: kein Takt (refresh() startet ihn wieder)
      return;
    }
    for (const row of rows) if (row.kind === 'run' && row.run && row.run.state === 'running') updateRow(row);
    callLive(detailModel(), false);
  }

  function syncTick() {
    const on = anyRunning() && ticking() === true;
    if (on && tickTimer === null) tickTimer = setInterval(tick, TICK_MS);
    else if (!on) stopTick();
  }

  // ---------- Mitternacht ----------

  // Zeiten von heute zeigen nur die Uhrzeit, ältere mit Datum (formatWhen). Der Host schickt um Mitternacht nichts Neues:
  // ein Zeitgeber bis zur nächsten Ortsmitternacht zeichnet Zeilen, Kopf und Detail neu.
  let midnightTimer = null;

  function scheduleMidnight() {
    if (midnightTimer !== null) clearTimeout(midnightTimer);
    const at = new Date(now());
    at.setHours(24, 0, 1, 0);
    midnightTimer = setTimeout(onMidnight, Math.max(1000, at.getTime() - now()));
  }

  function onMidnight() {
    midnightTimer = null;
    view.head(state, ctx);
    for (const row of rows) updateRow(row);
    if (live && selection && selection.kind === 'run') callLive(detailModel(), true);
    else drawDetail(true);
    scheduleMidnight();
  }

  // ---------- Eingaben ----------

  tree.addEventListener('click', ev => {
    const li = ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('li[data-key]') : null;
    if (!li || !tree.contains(li)) return;
    const row = rowOf(li.dataset.key);
    if (!row) return;
    if (row.kind === 'more') {
      toggleAll(row.taskId);
      focusRow(row.key);
      return;
    }
    const entry = rowEls.get(row.key);
    const twisty = entry && entry.twisty ? entry.twisty : null;
    if (row.kind === 'task' && twisty && twisty.contains(ev.target)) toggle(row.taskId);
    select(row.key, { focus: true, immediate: true });
  });

  scroller.addEventListener('pointerenter', () => { hovering = true; });
  scroller.addEventListener('pointerleave', () => {
    hovering = false;
    if (pendingOrder && !holding()) {
      drawList();
      reconcileSelection();
    }
  });

  function step(key) {
    const current = focusedKey() ?? (selection ? selection.key : null);
    const result = treeStep(rows, current, key);
    if (!result) return;
    if (result.select) select(result.select, { focus: true });
    else if (result.expand) toggle(result.expand);
    else if (result.collapse) {
      toggle(result.collapse);
      focusRow(`t:${result.collapse}`);
    }
  }

  function openRow() {
    const row = rowOf(focusedKey());
    if (!row) return;
    if (row.kind === 'task') {
      if (row.expanded !== null && row.expanded !== undefined) toggle(row.taskId);
      focusRow(row.key);
    } else if (row.kind === 'more') {
      toggleAll(row.taskId);
      focusRow(row.key);
    } else {
      select(row.key, { immediate: true });
      detailEl.focus({ preventScroll: true });
    }
  }

  const ctrlEnter = ev => ev.key === 'Enter' && ev.ctrlKey && !ev.shiftKey && !ev.altKey && !ev.metaKey;
  const keyTarget = keyRoot && typeof keyRoot.addEventListener === 'function' ? keyRoot : doc;

  keyTarget.addEventListener('keydown', ev => {
    if (ev.defaultPrevented) return;
    if (passKey(ev) === true) return; // Tasten des Aufrufers bleiben unberührt
    if (keysEnabled() !== true) return;
    const active = doc.activeElement;
    const area = active && tree.contains(active) ? 'tree' : active && detailEl.contains(active) ? 'detail' : 'other';
    // Strg+Enter (auch gehalten) nur in den genannten Bereichen; sonst bleibt die Taste unberührt.
    if (Array.isArray(runNowAreas) && ctrlEnter(ev) && !runNowAreas.includes(area)) return;
    const action = tasksKeyAction(ev, { area, overlay: confirmOpen() || formOpen() });
    if (action === null) return;
    if (action === 'close' && closeKey !== true) return; // Alt+F4 bleibt dem Aufrufer
    switch (action) {
      case 'close':
        send('command', { name: 'close' });
        break;
      case 'run-now':
        act.runNow();
        break;
      case 'step':
        step(ev.key);
        break;
      case 'open':
        openRow();
        break;
      case 'delete':
        act.remove();
        break;
      case 'back':
        focusHome();
        break;
      default:
        break; // swallow
    }
    ev.preventDefault();
  });

  if (win && typeof win.addEventListener === 'function') win.addEventListener('focus', () => markSeen());

  // ---------- Zeichnen (Option view) ----------

  const ctx = Object.freeze({
    doc,
    now,
    act,
    markdown: memo,
    setResultEl: node => { resultEl = node ?? null; },
    setLive: update => { live = typeof update === 'function' ? update : null; },
    notice: text => notify.notice(text),
    parts,
    texts: say,
    hasForm: () => !!formHandle,
    hiddenUnseen: row => hiddenUnseen(row),
    toggle: taskId => toggle(taskId),
    toggleAll: taskId => toggleAll(taskId),
  });

  // ---------- Nachrichten des Hosts ----------

  bridge.on('config', message => setTheme(message && message.terminal ? message.terminal.theme : undefined));
  if (!notices) bridge.on('banner', message => notify.show(message.level, message.text, message.scope));

  bridge.on('tasks-state', message => {
    state = message && Array.isArray(message.tasks) ? message : { ...(message || {}), tasks: [] };
    view.head(state, ctx);
    drawList(forceNext);
    forceNext = false;
    reconcileSelection();
    drawToolbar();
    drawDetail();
    syncTick();
    if (pendingSelect !== null) applySelect();
    if (firstState) {
      firstState = false;
      if (autoSelectFirst === true && !selection && rows.length > 0) {
        const idle = !doc.activeElement || doc.activeElement === doc.body;
        select(rows[0].key, { focus: idle });
      }
    }
    // Der gezeigte Lauf ist zu Ende: Detail mit dem ganzen Ergebnis neu holen.
    if (selection && selection.kind === 'run' && detail && detail.state === 'running') {
      const run = listRun();
      if (run && run.state !== 'running') requestDetail(true);
    }
  });

  bridge.on('task-run-detail', message => {
    if (!message || !selection || selection.kind !== 'run') return;
    if (message.taskId !== selection.taskId || message.runId !== selection.runId) return; // zu spät für die Wahl
    detail = message;
    drawDetail(true);
    markSeen();
  });

  function selectRun(taskId, runId) {
    // runId null wählt die Aufgabe selbst (Zentrale: der Lauf steht nicht mehr in tasks-state).
    if (typeof taskId !== 'string' || (typeof runId !== 'string' && runId !== null)) return;
    pendingSelect = { taskId, runId };
    applySelect();
  }

  if (listenSelect !== false) {
    bridge.on('task-select', message => {
      // Vom Host (Fenster „Aufgaben“ der Cockpits) nur mit einer Kennung des Laufs, wie vor der Aufgaben-Gruppe; runId null
      // gibt es nur über selectRun aus der Zentrale.
      if (!message || typeof message.runId !== 'string') return;
      selectRun(message.taskId, message.runId);
    });
  }

  // ---------- Formular ----------

  const api = {
    send,
    on: (type, handler) => bridge.on(type, handler),
    byId,
    doc,
    win,
    container: formEl,
    notice: text => notify.notice(text),
    state: () => state,
    selectTask: taskId => {
      forceNext = true; // Speichern ist eine eigene Aktion: der nächste Stand gilt sofort
      if (!taskById(taskId)) pendingTask = taskId; // erst mit dem nächsten Stand
      else if (shownIds.has(taskId)) select(`t:${taskId}`, { focus: true });
      else outside(taskId, 'saved'); // außerhalb der Liste: nicht still
    },
    focusHome: () => focusHome(),
    beforeOpen: () => closeConfirm(false), // das Formular schließt eine offene Lösch-Rückfrage vor dem Öffnen
    log,
    now,
  };
  formHandle = typeof form === 'function' && formEl ? form(api) : null;

  view.head(state, ctx);
  drawToolbar();
  drawDetail();

  function start() {
    if (ready) return;
    ready = true;
    scheduleMidnight();
    if (handshake !== false) {
      startBridge();
      send('tasks-ready', {});
    }
  }

  function refresh(force = false) {
    if (!state) {
      syncTick();
      return;
    }
    view.head(state, ctx);
    drawList(force === true);
    reconcileSelection();
    drawToolbar();
    drawDetail();
    syncTick();
  }

  return {
    start,
    refresh,
    recheckSeen: () => markSeen(),
    selectRun,
    select: (key, options) => selectFromOutside(key, options ?? {}),
    selection: () => (selection ? { key: selection.key, kind: selection.kind, taskId: selection.taskId, runId: selection.runId } : null),
    state: () => state,
    act,
  };
}
