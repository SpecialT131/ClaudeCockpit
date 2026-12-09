// central-keys.js – Abzeichen „wartet auf dich“ und Tasten der Seite der Zentrale
// Zweck: entscheidet ohne DOM, welche Zeile das Abzeichen nach vorn holt bzw. wählt und welche Handlung eine Taste außerhalb
//        von Liste und Menüs auslöst. central-page.js reicht beide Namen unverändert weiter (export … from).
// Stand: 2026-12-08

import { windowKeyAction } from './cockpit-keys.js';
import { formatState, sortSessions } from './central-format.js';
import { centralTexts } from './texts/central.js';

/** Abzeichen „n warten auf dich“ (6.2): erste wartende Zeile im Cockpit (nach vorn), sonst die erste wartende (wählen). */
export function waitingTarget(sessions) {
  const waiting = sortSessions((Array.isArray(sessions) ? sessions : []).filter(s => formatState(s).cls === 'waiting'));
  if (waiting.length === 0) return null;
  const text = waiting.length === 1 ? centralTexts.keys.waitingOne : centralTexts.keys.waiting({ n: waiting.length });
  return { count: waiting.length, text, label: centralTexts.keys.waitingLabel({ text }),
    front: waiting.find(s => s.open === 'inCockpit') ?? null, select: waiting[0] };
}

/** Tasten der Seite (6.17), außerhalb von Liste und Menüs. */
export function centralKeyAction(ev) {
  if (windowKeyAction(ev) === 'close') return 'close';
  if (!ev || ev.type !== 'keydown' || ev.isComposing || ev.metaKey) return null;
  const key = typeof ev.key === 'string' ? ev.key : '';
  if (ev.ctrlKey && !ev.altKey && (ev.keyCode === 9 || key === 'Tab')) return ev.shiftKey ? 'area-prev' : 'area-next';
  if (ev.ctrlKey && !ev.altKey && ev.shiftKey && (ev.keyCode === 70 || key.toLowerCase() === 'f')) return 'files';
  if (ev.ctrlKey && !ev.altKey && !ev.shiftKey && (ev.keyCode === 70 || key.toLowerCase() === 'f')) return 'find';
  if (ev.ctrlKey || ev.altKey) return null;
  if ((ev.keyCode === 116 || key === 'F5') && !ev.shiftKey) return 'refresh';
  if (ev.keyCode === 117 || key === 'F6') return ev.shiftKey ? 'region-prev' : 'region-next';
  return null;
}
