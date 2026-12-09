// exit-panel.js – Ende-Anzeige, wenn Claude beendet ist
// Zweck: Bei „exit“ erscheint über dem unteren Rand des Terminals „Claude beendet (Code n)“ mit den Schaltflächen
//        „Neu starten“, „Schließen“ und „◈ Zentrale“. Die Anzeige
//        überlagert das Terminal und ändert seine Größe nicht. exitView ist rein und testbar; createExitPanel
//        bekommt die Elemente als Parameter.
// Stand: 2026-12-06

import { onPress, setText, setHidden } from './dom.js';
import { movedText } from './background-format.js';
import { setIcon } from './icons.js';
import { cockpitTexts } from './texts/cockpit.js';

/** Namen der Symbole der Anzeige nach dem Ende in ICONS (Tests vergleichen diese Tabelle, nicht die Zeichen). */
export const EXIT_ICONS = Object.freeze({ ended: 'ended', error: 'error' });

/** Symbole der Knöpfe (Name in ICONS), je Schlüssel des Parameters elements. */
const BUTTON_ICONS = Object.freeze({ restart: 'play', close: 'close', central: 'central' });

/** @returns {{ icon: string, text: string, level: 'neutral' | 'error' }} */
export function exitView(code, hint = null) {
  if (hint === 'no-conversation') return { icon: EXIT_ICONS.error, text: cockpitTexts.exit.noConversation, level: 'error' };
  if (!Number.isInteger(code)) return { icon: EXIT_ICONS.error, text: cockpitTexts.exit.endedNoCode, level: 'error' };
  return code === 0
    ? { icon: EXIT_ICONS.ended, text: cockpitTexts.exit.ended({ code: 0 }), level: 'neutral' }
    : { icon: EXIT_ICONS.error, text: cockpitTexts.exit.ended({ code }), level: 'error' };
}

/**
 * @param {{ panel: HTMLElement, symbol: HTMLElement, text: HTMLElement, note?: HTMLElement | null,
 *           restart: HTMLButtonElement, close: HTMLButtonElement, central?: HTMLButtonElement | null }} elements
 * @param {{ onRestart: (trigger: Event) => void, onClose: () => void, onCentral?: (trigger: Event) => void }} handlers
 */
export function createExitPanel(elements, handlers) {
  const note = elements.note ?? null;
  let movedTo = null; // gemerkte Kurzkennung nach /bg (gültig) oder null

  // Symbole der Knöpfe in ihre leeren Plätze (.exit-panel__icon); Schein-Knoten ohne querySelector haben keinen.
  for (const [key, name] of Object.entries(BUTTON_ICONS)) {
    const button = elements[key];
    if (button && typeof button.querySelector === 'function') setIcon(button.querySelector('.exit-panel__icon'), name);
  }

  onPress(elements.restart, ev => {
    movedTo = null;
    hide();
    handlers.onRestart(ev);
  });
  elements.close.addEventListener('click', () => handlers.onClose());
  if (elements.central) {
    onPress(elements.central, ev => {
      if (typeof handlers.onCentral === 'function') handlers.onCentral(ev);
    });
  }

  /** Satz nach /bg: nur bei sichtbarer Anzeige und gemerkter Kennung. */
  function drawNote() {
    if (!note) return;
    const text = movedTo !== null ? movedText(movedTo) : '';
    setText(note, text);
    setHidden(note, text === '' || elements.panel.hidden);
  }

  function hide() {
    elements.panel.hidden = true;
    drawNote();
  }

  return {
    show(code, hint) {
      const view = exitView(code, hint);
      elements.panel.dataset.level = view.level;
      setIcon(elements.symbol, view.icon);
      elements.text.textContent = view.text;
      elements.panel.hidden = false;
      drawNote();
    },
    hide,
    /** Kurzkennung der verlagerten Sitzung (agents.snapshot.background.movedTo) oder null. */
    setMovedTo(jobId) {
      movedTo = movedText(jobId) !== '' ? jobId : null;
      drawNote();
    },
    get visible() {
      return !elements.panel.hidden;
    },
  };
}
