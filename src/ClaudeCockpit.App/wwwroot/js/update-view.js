// update-view.js – Knopf, Statuszeile und Menügruppe der Update-Funktion (reine Funktionen, ohne DOM)
// Stand: 2026-12-17

import { calendarDaysBefore, formatDayMonth, formatTime } from './format.js';
import { updateTexts as T } from './texts/update.js';

export const UPDATE_AUTO = 'update-auto', UPDATE_CHECK_NOW = 'update-check-now', UPDATE_SHOW = 'update-show';

/** Name des Symbols „nach oben“ in ICONS. */
export const UPDATE_ICON = 'update';

const text = value => (typeof value === 'string' ? value : '');

const REASON_KEYS = ['windowsDidNotClose', 'setupBlocked', 'setupCanceled', 'setupFailed', 'mcpServerRunning', 'restartNeeded',
  'otherLocation', 'signatureInvalid', 'setupMissing', 'setupTimeout', 'helperGone', 'helperNotStarted'];

/** Text eines Grundes (lastInstallReason); none, unknown und jeder fremde Wert → Rückfalltext. detail nur bei windowsDidNotClose. */
export function installReasonText(code, detail) {
  if (code === 'windowsDidNotClose') {
    const name = text(detail);
    return name === '' ? T.reasons.windowsDidNotClose : T.reasons.windowsDidNotCloseNamed({ detail: name });
  }
  return REASON_KEYS.includes(code) ? T.reasons[code] : T.reasons.fallback;
}

/** Fehlschlag dieser Version → Text des Grundes, sonst null. */
export function updateFailureReason(view) {
  if (!view || typeof view !== 'object') return null;
  if (view.phase !== 'ready' && view.phase !== 'waitingIdle') return null;
  const code = view.lastInstallReason;
  if (typeof code !== 'string' || code === '') return null;
  return installReasonText(code, view.lastInstallDetail);
}

/** Knopf der Statusleiste: sichtbar nur bei enabled und phase „ready“ oder „waitingIdle“. */
export function describeUpdateButton(view) {
  const shown = !!view && typeof view === 'object' && view.enabled === true && (view.phase === 'ready' || view.phase === 'waitingIdle');
  if (!shown) return { shown: false, text: '', title: '' };
  const version = text(view.version);
  if (view.phase === 'waitingIdle') return { shown: true, text: T.button.textWaiting({ version }), title: T.button.titleWaiting({ version }) };
  if (updateFailureReason(view) !== null) return { shown: true, text: T.button.textFailed({ version }), title: T.button.titleFailed({ version }) };
  return { shown: true, text: version, title: T.button.title({ version }) };
}

/** „heute 09:12“, „gestern 09:12“, sonst „16.12. 09:12“ (Formatprofil der Seite). */
function formatWhen(ms, now) {
  const at = new Date(ms);
  if (!Number.isFinite(at.getTime())) return '';
  const time = formatTime(at);
  const days = calendarDaysBefore(at, now);
  if (days === 0) return T.when.today({ time });
  if (days === 1) return T.when.yesterday({ time });
  return T.when.older({ date: formatDayMonth(at), time });
}

/** Satz der Statuszeile. now: Date der Anzeige (Tests setzen es fest). */
export function updateStatusText(view, now = new Date()) {
  if (!view || typeof view !== 'object') return '';
  if (view.enabled !== true) return view.disabled === 'testOptions' ? T.status.testOptions : T.status.notInstalled;
  if (view.checking === true) return T.status.checking;
  const version = text(view.version);
  if (view.phase === 'downloading') return T.status.downloading({ version });
  if (view.phase === 'untrusted') return T.status.untrusted({ version });
  if (view.phase === 'ready') return T.menu.show({ version });
  if (view.phase === 'waitingIdle') return T.menu.waiting({ version });
  if (view.phase === 'installing') return T.menu.installing({ version });
  const installed = text(view.installed);
  if (typeof view.lastCheckAt !== 'number') return T.status.notChecked({ installed });
  switch (view.lastCheckOutcome) {
    case 'noResponse': return T.status.noResponse;
    case 'httpError': return T.status.httpError({ status: Number.isInteger(view.lastCheckHttpStatus) ? String(view.lastCheckHttpStatus) : '?' });
    case 'downloadFailed': return T.status.downloadFailed;
    case 'corrupt': return T.status.corrupt;
    default: return T.status.current({ installed, when: formatWhen(view.lastCheckAt, now) });
  }
}

/** Einträge der Gruppe „Updates“ im Menü ⚙ (mit führendem Trenner); ohne Nachricht keine. */
export function updateMenuItems(view, now = new Date()) {
  if (!view || typeof view !== 'object') return [];
  const enabled = view.enabled === true;
  const items = [{ kind: 'separator' }, { kind: 'heading', label: T.menu.heading }];
  const version = text(view.version);
  if (enabled && (view.phase === 'ready' || view.phase === 'waitingIdle')) {
    const reason = updateFailureReason(view);
    if (reason !== null) items.push({ kind: 'note', label: T.menu.lastFailed({ reason }) });
    items.push({ id: UPDATE_SHOW, label: view.phase === 'ready' ? T.menu.show({ version }) : T.menu.waiting({ version }) });
  } else items.push({ kind: 'note', label: updateStatusText(view, now) });
  items.push({ id: UPDATE_AUTO, label: T.menu.auto, kind: 'check', checked: view.autoCheck === true, disabled: !enabled });
  items.push({ id: UPDATE_CHECK_NOW, label: T.menu.checkNow, disabled: !enabled || view.canCheckNow !== true || view.checking === true });
  return items;
}
