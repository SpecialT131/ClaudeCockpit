// guide-cockpit.js – reiner Ablauf der Leistenhinweise der „Ersten Anleitung“ im Sitzungs-Cockpit
// Zweck: Entscheidet ohne DOM, wann der Chip „Claude Code im Terminal“ (cockpit.terminal) und das Angebot „Neu hier?“ (cockpit.offer)
//        erscheinen und was „Verstanden“, „Zeigen“, „Nein danke“, eine Taste im Terminal, „Alle erneut zeigen“ und das Abschalten
//        bewirken. main.js führt die Aktionen aus; dieses Modul kennt weder Bridge noch Fenster.
// Stand: 2026-12-05
import { NOT_READY_WORKING, hintById } from './guide-hints.js';
import { isSeen, offerView, noThanksItems } from './guide-plan.js';

const TERMINAL_ID = 'cockpit.terminal';

/** Startzustand eines Starts von Claude im Cockpit. */
export const COCKPIT_GUIDE_START = Object.freeze({
  enabled: false, // guide.enabled
  state: null, // letzte Antwort guide-state
  hooks: 'pending', // session-state.hooks
  firstOutput: false, // erste Ausgabe dieses Starts
  working: false, // notReady war zuletzt „Claude arbeitet“
  termShown: false, // der Chip cockpit.terminal steht in der Reiterleiste
  termHandled: false, // in diesem Start gemerkt oder bestätigt: nicht noch einmal automatisch
  offerRequested: false, // das Angebot wurde automatisch angefragt (Antwort steht aus)
  offerShownThisStart: false, // das Angebot wurde in diesem Start gezeigt oder beantwortet
  offerVisible: false, // das Angebot steht in der Statusleiste
  bubbleOpen: false, // eine Blase ist offen
});

const usable = (state) => state !== null && typeof state === 'object' && state.error !== true;

/** Zeigt den Terminal-Chip, wenn alle Bedingungen erfüllt sind. */
function evalTerminal(flow, actions) {
  if (!flow.enabled || flow.termShown || flow.termHandled || !usable(flow.state)) return flow;
  if (isSeen(flow.state, hintById(TERMINAL_ID))) return flow;
  const due = flow.hooks === 'ok' || (flow.hooks === 'off' && flow.firstOutput);
  if (!due) return flow;
  actions.push('show-terminal-chip');
  return { ...flow, termShown: true };
}

/** Ein Schritt des Ablaufs. */
export function cockpitGuideStep(flow, event) {
  const actions = [];
  let f = flow;
  switch (event.type) {
    case 'state': {
      const enabled = event.enabled === undefined ? f.enabled : event.enabled === true;
      const state = event.state === undefined ? f.state : event.state;
      const wasOn = f.enabled;
      f = { ...f, enabled, state };
      if (!enabled) {
        if (wasOn || f.termShown || f.offerVisible || f.bubbleOpen) {
          actions.push('hide-terminal-chip', 'hide-offer', 'hide-bubble-soft');
          f = { ...f, termShown: false, offerVisible: false, bubbleOpen: false };
        }
        break;
      }
      f = evalTerminal(f, actions);
      break;
    }
    case 'session': {
      const hooks = typeof event.hooks === 'string' ? event.hooks : f.hooks;
      const working = event.notReady === NOT_READY_WORKING;
      const started = working && !f.working;
      f = { ...f, hooks, working };
      f = evalTerminal(f, actions);
      if (started && f.enabled && hooks !== 'off') {
        if (!f.termHandled && usable(f.state) && !isSeen(f.state, hintById(TERMINAL_ID))) {
          actions.push({ seen: [TERMINAL_ID] });
          f = { ...f, termHandled: true };
        }
        if (f.termShown) {
          actions.push('hide-terminal-chip');
          f = { ...f, termShown: false, termHandled: true };
        }
        if (!f.offerShownThisStart && !f.offerVisible && offerView(f.state, true).due) {
          actions.push('request-offer');
          f = { ...f, offerRequested: true };
        }
      }
      break;
    }
    case 'first-output':
      f = evalTerminal({ ...f, firstOutput: true }, actions);
      break;
    case 'bubble':
      f = { ...f, bubbleOpen: event.open === true };
      break;
    case 'user-input':
      // nur eine offene Blase, nur Taste oder Einfügen, ungemerkt.
      if (f.bubbleOpen && (event.kind === 'key' || event.kind === 'paste')) {
        actions.push('hide-bubble-soft');
        f = { ...f, bubbleOpen: false };
      }
      break;
    case 'granted': {
      const requested = f.offerRequested;
      f = { ...f, offerRequested: false };
      if (!event.ok) break;
      if (requested) {
        const view = offerView(f.state, f.enabled);
        if (!view.due || f.offerShownThisStart || f.offerVisible) break;
        actions.push({ show: 'offer', again: view.again }, { offer: 'shown' });
        f = { ...f, offerVisible: true, offerShownThisStart: true };
      } else if (!f.offerVisible) {
        // vom Nutzer erneut gezeigt (Dialog „Anleitung“): zeigen, aber nicht als Start zählen
        actions.push({ show: 'offer', again: false });
        f = { ...f, offerVisible: true };
      }
      break;
    }
    case 'answer':
      if (event.id === 'terminal-ok') {
        actions.push({ seen: [TERMINAL_ID] }, 'hide-terminal-chip');
        f = { ...f, termShown: false, termHandled: true };
      } else if (event.id === 'offer-show') {
        actions.push({ offer: 'accepted' }, 'hide-offer', 'start-series');
        f = { ...f, offerVisible: false, offerShownThisStart: true };
      } else if (event.id === 'offer-no') {
        actions.push({ seen: noThanksItems().map((item) => item.id) }, 'hide-offer');
        f = { ...f, offerVisible: false, offerShownThisStart: true };
      }
      break;
    case 'force-terminal':
      // vom Nutzer erneut gezeigt (Dialog „Anleitung“): ohne Bedingungen, der Chip bleibt bis „Verstanden“.
      actions.push('show-terminal-chip');
      f = { ...f, termShown: true, termHandled: false };
      break;
    case 'reset':
      // G 10: alles wieder zeigen, aber ohne Angebot.
      actions.push('show-terminal-chip');
      if (f.offerVisible) actions.push('hide-offer');
      actions.push('start-series-force');
      f = { ...f, termShown: true, termHandled: false, offerVisible: false, offerShownThisStart: true };
      break;
    default:
      break;
  }
  return { flow: f, actions };
}
