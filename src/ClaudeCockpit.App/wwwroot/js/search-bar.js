// search-bar.js – Suchleiste außerhalb des Terminals
// Zweck: Eingabefeld mit „Zurück“, „Weiter“, Trefferzahl und „Schließen“ oben rechts über dem Terminal. Die Tasten im Feld gehören der Suche, nicht Claude – das Feld liegt
//        außerhalb von xterm.js. searchKeyAction und formatResults sind rein und testbar; createSearchBar bekommt
//        Elemente und Suchfunktionen (Search-Addon in terminal.js) als Parameter.
// Stand: 2026-12-06

import { onPress } from './dom.js';
import { setIcon } from './icons.js';
import { searchTexts } from './texts/search.js';

/** @returns {'next' | 'previous' | 'close' | null} */
export function searchKeyAction(ev) {
  if (!ev || ev.isComposing) return null;
  switch (ev.key) {
    case 'Enter':
    case 'F3':
      return ev.shiftKey ? 'previous' : 'next';
    case 'Escape':
      return 'close';
    default:
      return null;
  }
}

/** Text der Trefferanzeige aus onDidChangeResults ({ resultIndex, resultCount }) und dem Suchtext. */
export function formatResults(results, query) {
  if (!results || !query) return '';
  const { resultIndex, resultCount } = results;
  if (!resultCount) return searchTexts.results.none;
  if (resultIndex >= 0) return searchTexts.results.position({ index: resultIndex + 1, total: resultCount });
  return searchTexts.results.count({ count: resultCount });
}

/**
 * @param {{ bar: HTMLElement, input: HTMLInputElement, count: HTMLElement,
 *           previous: HTMLButtonElement, next: HTMLButtonElement, close: HTMLButtonElement }} elements
 * @param {{ next: (query: string, incremental: boolean) => void, previous: (query: string) => void,
 *           clear: () => void, close: () => void,
 *           onResults: (cb: (r: { resultIndex: number, resultCount: number }) => void) => void }} search
 *        clear beim Leeren des Felds (Auswahl bleibt), close beim Schließen (wählt wie WT den aktiven Treffer aus)
 * @param {{ onClosed: (trigger?: Event) => void }} handlers Fokus zurück ins Terminal (trigger: siehe Kopf)
 */
export function createSearchBar(elements, search, handlers) {
  const { bar, input, count } = elements;
  // Der Knopf „Suchen“ in der Statusleiste (optional) meldet „Suche offen“ als aria-expanded.
  const toggle = elements.toggle || null;
  const markOpen = open => { if (toggle) toggle.setAttribute('aria-expanded', open ? 'true' : 'false'); };

  // Symbole in ihre leeren Plätze; Schein-Knoten und Leisten ohne Platz (Vorschau) bleiben unberührt.
  const slotOf = (node, selector) => (node && typeof node.querySelector === 'function' ? node.querySelector(selector) : null);
  setIcon(slotOf(bar, '.search-bar__lead'), 'search');
  setIcon(slotOf(elements.previous, '.search-bar__icon'), 'chevronUp');
  setIcon(slotOf(elements.next, '.search-bar__icon'), 'chevronDown');
  setIcon(slotOf(elements.close, '.search-bar__icon'), 'close');

  search.onResults(results => {
    count.textContent = formatResults(results, input.value);
  });

  function run(action, incremental = false) {
    const query = input.value;
    if (!query) {
      search.clear();
      count.textContent = '';
      return;
    }
    if (action === 'previous') search.previous(query);
    else search.next(query, incremental);
  }

  function open() {
    bar.hidden = false;
    markOpen(true);
    input.focus();
    input.select();
    if (input.value) run('next', true);
  }

  /** @param {Event} [trigger] auslösendes Ereignis (Esc, Eingabe oder Klick auf „Schließen“) – geht an onClosed. */
  function close(trigger) {
    if (bar.hidden) return;
    bar.hidden = true;
    markOpen(false);
    search.close();
    count.textContent = '';
    handlers.onClosed(trigger);
  }

  input.addEventListener('input', () => run('next', true));
  input.addEventListener('keydown', ev => {
    const action = searchKeyAction(ev);
    if (!action) return;
    ev.preventDefault();
    ev.stopPropagation();
    if (action === 'close') close(ev);
    else run(action);
  });
  // Esc auch auf den Schaltflächen der Leiste.
  bar.addEventListener('keydown', ev => {
    if (ev.target !== input && searchKeyAction(ev) === 'close') {
      ev.preventDefault();
      close(ev);
    }
  });
  elements.next.addEventListener('click', () => run('next'));
  elements.previous.addEventListener('click', () => run('previous'));
  onPress(elements.close, ev => close(ev));

  return {
    open,
    close: () => close(),
    get isOpen() {
      return !bar.hidden;
    },
  };
}
