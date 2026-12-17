// task-review.js – Fläche des Prüf-Dialogs „Auftrag prüfen“
// Zweck: baut aus festen Vorlagen die Fläche, die task-form.js als dritten Bereich neben Formular und „Erlauben …“ einhängt
//        (damit gelten Fokusfalle, inert, api.inline, api.look und Esc des Formulars): Kopf (Titel, Tasten), Hinweis, Satz zur
//        Änderung und zum Zustand, Vergleich „Vorher | Jetzt (von Claude)“ mit „geändert“ je Feld, ohne Vorstand nur „Jetzt“
//        und ein Satz, und die Knöpfe „Geprüft, aktivieren“, „Zurücknehmen“, „Prüfung verwerfen“, „Bearbeiten …“, „Abbrechen“.
//        Die Regeln (Zeilen, Zustand, Ergebnis) stehen rein in task-review-model.js; hier nur Knoten, Nachricht und Ablauf.
// Stand: 2026-12-17

import { el, onPress, setAttr, dropAttr, setClass, setData, setHidden, setText, scrollWithin } from './dom.js';
import { icon } from './icons.js';
import { approvalLabel, formatWhen } from './tasks-format.js';
import { hintTexts } from './task-form-model.js';
import { taskRulesTexts } from './texts/task-rules.js';
import { REVIEW_ANSWER_MS, proposalRows, reviewOutcome, reviewRows, reviewStatus } from './task-review-model.js';

/** Aktionen, die der Host ausführt (task-review.action), und alle Knöpfe in der Folge des Plans. */
const ACTIONS = Object.freeze(['activate', 'revert', 'dismiss']);
const BUTTONS = Object.freeze([...ACTIONS, 'edit', 'cancel']);

/** Ersatz, wenn claudeChangedAt keine lesbare Zeit ist (der Satz bekäme sonst leere Klammern). */
const NO_TIME = '–';

const str = v => (typeof v === 'string' ? v : '');

/**
 * @param {{ cx: Function, button: Function, texts: object, send: Function, notice: Function, now: () => number,
 *   panelAttrs: Function, showNotice: Function, hideNotice: Function, onClose: Function, onEdit: Function }} deps
 */
export function createReviewPanel(deps) {
  const { cx, button, texts, send, notice, now, panelAttrs, showNotice, hideNotice, onClose, onEdit } = deps;

  let shown = null;          // Eintrag, dessen Vergleich der Dialog zeigt (null = geschlossen)
  let latest = null;         // letzter Eintrag derselben Aufgabe aus tasks-state („Bearbeiten …“)
  let shownChangedAt = null; // gezeigter Stand (claudeChangedAt als Text), geht mit task-review zurück
  let resolved = false;      // needsReview ist inzwischen weg (anderes Fenster oder Cockpit)
  let drawnKey = '';         // was zuletzt gezeichnet ist (nur bei einer Änderung neu bauen)
  // Laufende Anfragen je Aufgabe: { action, name, timer, late } – late = Frist abgelaufen, eine späte Antwort zählt noch.
  const pending = new Map();
  const lateOther = new Map(); // `${taskId}\n${action}` → Name: abgelaufene Anfragen, die eine andere Aktion abgelöst hat (nur für die späte Antwort)

  // ---------- Bausteine ----------

  const title = el('h2', { className: cx('tk-fhead__title'), attrs: { id: 'tk-r-title' } });
  const noticeEl = el('p', { className: cx('tk-fnotice'), attrs: { id: 'tk-r-notice', role: 'alert' } });
  noticeEl.hidden = true;
  const introEl = el('p', { className: cx('tk-fintro'), attrs: { id: 'tk-r-intro' } });
  const stateEl = el('p', { className: cx('tk-fsub tk-rstate'), attrs: { id: 'tk-r-state' } });
  const noBeforeEl = el('p', { className: cx('tk-rnote'), attrs: { id: 'tk-r-nobefore' } }, icon('info'), ' ', texts.noBefore);
  noBeforeEl.hidden = true;
  const rowsEl = el('div', { className: cx('tk-rrows'), attrs: { id: 'tk-r-rows', tabindex: '0', role: 'group' } });
  const buttons = new Map(BUTTONS.map(act => {
    const node = button(texts.buttons[act], `tk-r-${act}`, act === 'activate');
    setData(node, 'act', act);
    return [act, node];
  }));
  const body = el('div', { className: cx('tk-fbody'), attrs: { id: 'tk-r-body' } }, introEl, stateEl, noBeforeEl, rowsEl);

  // Vorschlag von Claude: Abschnitt nur mit Vorschlag, eigene kleine Kopie der Haken-Logik des Dialogs „Erlauben“.
  const propTitle = el('h3', { className: cx('tk-rprop__title'), text: texts.proposal.title, attrs: { id: 'tk-r-proposal-title' } });
  const propContext = el('p', { className: cx('tk-rprop__ctx'), attrs: { id: 'tk-r-proposal-context' } });
  const propList = el('ul', { className: cx('tk-rprop__list'), attrs: { id: 'tk-r-proposal-list' } });
  const confirmBox = el('input', { attrs: { type: 'checkbox', id: 'tk-r-confirm' } });
  const confirmRow = el('div', { className: cx('tk-aconfirm'), attrs: { id: 'tk-r-confirm-row' } },
    el('label', { className: cx('tk-fcheck'), attrs: { for: 'tk-r-confirm' } }, confirmBox, el('span', { text: taskRulesTexts.allow.confirm })));
  confirmRow.hidden = true;
  const dropNote = el('p', { className: cx('tk-rnote'), attrs: { id: 'tk-r-dropnote' } }, icon('info'), ' ', texts.proposal.dropNote);
  const propSection = el('section', { className: cx('tk-rprop'), attrs: { id: 'tk-r-proposal', 'aria-labelledby': 'tk-r-proposal-title' } },
    propTitle, propContext, propList, confirmRow, dropNote);
  let propRows = [];          // Zeilen des gezeigten Vorschlags (proposalRows)
  let propChecks = [];        // Auswahlfelder je Zeile
  let propKey = '';           // Schlüssel des gezeichneten Vorschlags (neu zeichnen nur bei anderem Vorschlag)
  let broadSeen = new Set();  // gewähltes Breites, auf das der Haken sich bezieht (wie syncConfirm im Dialog „Erlauben“)
  let sectionOn = false;
  const panel = el('div', { className: cx('tk-fpanel tk-rpanel'),
    attrs: panelAttrs('tk-r-panel', { 'aria-labelledby': 'tk-r-title', 'aria-describedby': 'tk-r-intro tk-r-state' }) },
  el('header', { className: cx('tk-fhead') }, title, el('p', { className: cx('tk-fhead__keys'), text: texts.keys })),
  noticeEl,
  body,
  el('footer', { className: cx('tk-ffoot') }, ...buttons.values()));
  panel.hidden = true;

  // ---------- Zeichnen ----------

  /** Ein Wert mit Kennung der Spalte (data-col); mit Vorstand trägt er sein Wort für die einspaltige Ansicht und Bildschirmleser. */
  function valueCell(row, col, twoColumns) {
    const text = col === 'before' ? row.before : row.now;
    const value = el('span', { className: cx(`tk-rrow__value${row.field === 'prompt' ? ' tk-rrow__value--text' : ''}`), text });
    return el('div', { className: cx(`tk-rrow__cell tk-rrow__${col}`), dataset: { col } },
      twoColumns ? el('span', { className: cx('tk-rrow__tag'), text: col === 'before' ? texts.before : texts.now }) : null,
      value);
  }

  function rowNode(row, twoColumns) {
    const label = el('div', { className: cx('tk-rrow__label') }, el('span', { text: row.label }),
      row.changed ? el('span', { className: cx('tk-rmark') }, icon('changed'), ' ', texts.changed) : null);
    return el('div', { className: cx('tk-rrow'), dataset: { field: row.field, changed: row.changed ? 'true' : 'false' } },
      label, twoColumns ? valueCell(row, 'before', true) : null, valueCell(row, 'now', twoColumns));
  }

  /** Kopf, Sätze und Vergleich aus dem gezeigten Eintrag; der Vergleich nur neu, wenn sich etwas Gezeigtes ändert. */
  function render() {
    const rows = reviewRows(shown, texts);
    const twoColumns = rows.some(row => row.before !== null);
    setText(title, texts.title({ name: str(shown.name) }));
    setText(introEl, texts.intro({ when: formatWhen(shownChangedAt, now()) || NO_TIME }));
    const state = shown.active === true ? 'active' : 'paused';
    if (stateEl.dataset.state !== state) {
      stateEl.replaceChildren(icon(state === 'active' ? 'play' : 'pause'), ' ', state === 'active' ? texts.stateActive : texts.statePaused);
      setData(stateEl, 'state', state);
    }
    setHidden(noBeforeEl, twoColumns);
    setHidden(buttons.get('revert'), !twoColumns);
    renderProposal();
    const key = JSON.stringify([twoColumns, rows]);
    if (key === drawnKey) return;
    drawnKey = key;
    setClass(rowsEl, cx(twoColumns ? 'tk-rrows' : 'tk-rrows tk-rrows--single'));
    setAttr(rowsEl, 'aria-labelledby', twoColumns ? 'tk-r-col-before tk-r-col-now' : 'tk-r-col-now');
    const head = el('div', { className: cx('tk-rrow tk-rrow--head'), attrs: { 'aria-hidden': 'true' } },
      el('span', { className: cx('tk-rrow__label') }),
      twoColumns ? el('span', { className: cx('tk-rrow__cell'), text: texts.before, attrs: { id: 'tk-r-col-before' } }) : null,
      el('span', { className: cx('tk-rrow__cell'), text: texts.now, attrs: { id: 'tk-r-col-now' } }));
    rowsEl.replaceChildren(head, ...rows.map(row => rowNode(row, twoColumns)));
  }

  // ---------- Vorschlag ----------

  /** Gewählte Regeln in Vorschlagsfolge. */
  function chosenRules() {
    return propRows.filter((row, i) => propChecks[i] && propChecks[i].checked === true).map(row => row.rule);
  }

  /** Gewähltes Breites (Regeltexte); der Haken gilt nur für diese Menge und fällt zurück, wenn sie ein neues Element bekommt. */
  function broadChosen() {
    return new Set(propRows.filter((row, i) => row.broad && propChecks[i] && propChecks[i].checked === true).map(row => row.rule));
  }

  function syncConfirm() {
    const now = broadChosen();
    const grew = [...now].some(rule => !broadSeen.has(rule));
    broadSeen = now;
    if (grew || now.size === 0) confirmBox.checked = false;
    setHidden(confirmRow, now.size === 0);
  }

  function hintLines(row) {
    return hintTexts(row.codes, taskRulesTexts).map(text => el('li', { className: cx('tk-frule'), dataset: { tone: row.broad ? 'warn' : 'info' } },
      icon(row.broad ? 'warn' : 'info'), ' ', text));
  }

  function proposalItem(row, i) {
    const box = el('input', { attrs: { type: 'checkbox', id: `tk-r-p-${i}` } });
    box.checked = row.preselected === true;
    box.addEventListener('change', () => syncConfirm());
    propChecks.push(box);
    const hints = hintLines(row);
    return el('li', { className: cx('tk-rprop__item'), dataset: { broad: row.broad ? 'true' : 'false' } },
      el('label', { className: cx('tk-fcheck'), attrs: { for: `tk-r-p-${i}` } }, box, el('span', { text: texts.proposal.take }), ' ',
        el('code', { className: cx('tk-frule__code'), text: row.rule }),
        row.broad ? el('span', { className: cx('tk-rprop__broad') }, icon('warn'), ' ', texts.proposal.broad) : null),
      hints.length > 0 ? el('ul', { className: cx('tk-frules') }, ...hints) : null);
  }

  /** Abschnitt zeichnen: nur bei anderem Vorschlag neu (Auswahl und Haken beginnen dann neu), Kopfzeile immer nachführen. */
  function renderProposal() {
    const rows = proposalRows(shown);
    const on = rows.length > 0;
    if (on !== sectionOn) {
      sectionOn = on;
      body.replaceChildren(introEl, stateEl, noBeforeEl, rowsEl, ...(on ? [propSection] : []));
    }
    if (!on) {
      propRows = [];
      propChecks = [];
      propKey = '';
      return;
    }
    const allowed = Array.isArray(shown.allowedTools) ? shown.allowedTools.filter(rule => typeof rule === 'string').length : 0;
    // Freigabemodus der Aufgabe wie die Detailansicht (approvalLabel, bei inherit mit dem geerbten Modus); fehlendes Feld gilt als inherit.
    const approval = approvalLabel(typeof shown.approval === 'string' && shown.approval !== '' ? shown.approval : 'inherit');
    const mode = typeof shown.inheritedMode === 'string' && shown.inheritedMode !== '' ? `${approval} – ${shown.inheritedMode}` : approval;
    setText(propContext, texts.proposal.context({ mode, n: allowed }));
    const key = JSON.stringify(rows.map(row => [row.rule, row.codes, row.broad]));
    if (key === propKey) return;
    propKey = key;
    propRows = rows;
    propChecks = [];
    broadSeen = new Set();
    confirmBox.checked = false;
    propList.replaceChildren(...rows.map(proposalItem));
    syncConfirm();
  }

  /** Sperre und Beschriftung der drei Aktionen: frei, gesperrt während einer Anfrage oder weil anderswo erledigt. */
  function syncButtons() {
    const entry = shown ? pending.get(shown.id) : null;
    const waiting = !!entry && !entry.late;
    for (const act of ACTIONS) {
      const node = buttons.get(act);
      if (waiting || resolved) setAttr(node, 'aria-disabled', 'true');
      else dropAttr(node, 'aria-disabled');
      setAttr(node, 'title', resolved ? texts.resolved : waiting ? texts.working : texts.titles[act]);
      setText(node, waiting && entry.action === act ? texts.working : texts.buttons[act]);
    }
    setAttr(buttons.get('edit'), 'title', texts.titles.edit);
  }

  // ---------- Anfragen ----------

  function stopTimer(entry) {
    if (entry && entry.timer !== null) clearTimeout(entry.timer);
    if (entry) entry.timer = null;
  }

  /** Frist abgelaufen: frei und Satz noAnswer (im Dialog oder als Hinweis der Seite); eine späte Antwort zählt noch. */
  function expire(taskId, entry) {
    if (pending.get(taskId) !== entry) return;
    entry.timer = null;
    entry.late = true;
    if (shown && shown.id === taskId) {
      syncButtons();
      showNotice(noticeEl, texts.noAnswer, 'warn');
    } else {
      notice(texts.noAnswerNamed({ name: entry.name }));
    }
  }

  function press(act) {
    if (!shown) return;
    if (act === 'cancel') {
      onClose();
      return;
    }
    if (act === 'edit') {
      onEdit(latest ?? shown, resolved ? [] : chosenRules());   // nach „anderswo erledigt“ gilt der Vorschlag nicht mehr
      return;
    }
    const running = pending.get(shown.id);
    if (resolved || (running && !running.late) || buttons.get(act).hidden) return;
    // Werkzeug-Vorschläge: gewähltes Breites nur mit Haken (Fokus auf den Haken, Satz confirmLock; nichts gesendet).
    if (act === 'activate' && propRows.length > 0 && broadChosen().size > 0 && confirmBox.checked !== true) {
      showNotice(noticeEl, taskRulesTexts.allow.confirmLock, 'warn');
      scrollWithin(body, confirmRow, { block: 'nearest' });
      confirmBox.focus({ preventScroll: true });
      return;
    }
    // Fix 1: die späte Antwort einer anderen, schon abgelaufenen Aktion bleibt zuordenbar (Hinweis statt stillem Verlust).
    if (running && running.late && running.action !== act) lateOther.set(`${shown.id}\n${running.action}`, running.name);
    stopTimer(running);
    hideNotice(noticeEl);
    const taskId = shown.id;
    const entry = { action: act, name: str(shown.name), timer: null, late: false };
    lateOther.delete(`${taskId}\n${act}`);
    entry.timer = setTimeout(() => expire(taskId, entry), REVIEW_ANSWER_MS);
    pending.set(taskId, entry);
    const fields = { taskId, action: act };
    if (typeof shownChangedAt === 'string') fields.changedAt = shownChangedAt;
    if (act === 'activate' && propRows.length > 0) fields.tools = chosenRules();
    send('task-review', fields);
    syncButtons();
  }

  for (const [act, node] of buttons) onPress(node, () => press(act));

  // ---------- Vertrag ----------

  function open(task) {
    if (!task || typeof task !== 'object' || typeof task.id !== 'string' || task.needsReview !== true) return false;
    shown = task;
    latest = task;
    shownChangedAt = typeof task.claudeChangedAt === 'string' ? task.claudeChangedAt : null;
    resolved = false;
    drawnKey = '';
    propKey = '';
    hideNotice(noticeEl);
    render();
    syncButtons();
    return true;
  }

  function update(tasks) {
    if (!shown) return;
    const id = shown.id;
    const next = (Array.isArray(tasks) ? tasks : []).find(t => t && t.id === id) ?? null;
    const status = reviewStatus(next, shownChangedAt);
    if (status === 'gone') {
      const entry = pending.get(id);
      stopTimer(entry);
      pending.delete(id); // die Antwort dazu meldet nichts mehr (sonst zweimal „gibt es nicht mehr“)
      onClose();
      notice(texts.gone);
      return;
    }
    latest = next;
    if (status === 'resolved') {
      if (resolved) return;
      resolved = true;
      syncButtons();
      showNotice(noticeEl, texts.resolved, 'info');
      return;
    }
    const wasResolved = resolved;
    resolved = false;
    shown = next;
    if (status === 'changedAgain') {
      shownChangedAt = typeof next.claudeChangedAt === 'string' ? next.claudeChangedAt : null;
      render();
      syncButtons();
      showNotice(noticeEl, texts.changedAgain, 'warn');
      return;
    }
    render();
    syncButtons();
    if (wasResolved) hideNotice(noticeEl);
  }

  function result(message) {
    if (!message || typeof message.taskId !== 'string') return;
    const entry = pending.get(message.taskId);
    const lateKey = `${message.taskId}\n${message.action}`;
    if ((!entry || message.action !== entry.action) && lateOther.has(lateKey)) {
      // Späte Antwort einer abgelösten Aktion: nur als Hinweis, die laufende Anfrage und der Dialog bleiben.
      const name = lateOther.get(lateKey);
      lateOther.delete(lateKey);
      notice(reviewOutcome(message, { action: message.action, name }, texts).text);
      return;
    }
    if (!entry || message.action !== entry.action) return; // Antwort einer anderen Aufgabe oder Aktion zählt nicht
    stopTimer(entry);
    pending.delete(message.taskId);
    const outcome = reviewOutcome(message, { action: entry.action, name: entry.name }, texts);
    if (!shown || shown.id !== message.taskId) {
      notice(outcome.text);
      return;
    }
    if (outcome.close) {
      onClose();
      notice(outcome.text);
      return;
    }
    syncButtons();
    showNotice(noticeEl, outcome.text, outcome.level);
  }

  function close() {
    shown = null;
    propKey = '';
    latest = null;
    shownChangedAt = null;
    resolved = false;
    hideNotice(noticeEl);
  }

  return { panel, noticeEl, rowsEl, open, update, result, close };
}
