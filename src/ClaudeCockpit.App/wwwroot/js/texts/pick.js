// pick.js – Auswahl der Textmodule nach Sprache und Einsetzen von Werten
// Zweck: Gemeinsame Hilfen der Textmodule texts/‹bereich›.de.js und .en.js. Jeder Bereich
//        bindet beide Sprachen statisch ein und exportiert pickTexts(de, en); so gibt es kein Aufblitzen und keine
//        asynchrone Ladung. Werte eines Textmoduls sind Zeichenketten mit {name} oder Funktionen mit einem Objektparameter.
//   pickTexts(de, en): en nur bei uiLang() === 'en', sonst de.
//   fillTemplate(text, values): „{name}“ → String(values.name); unbekannte Platzhalter bleiben stehen.
// Stand: 2026-12-05

import { uiLang } from '../locale.js';

export function pickTexts(de, en) {
  return uiLang() === 'en' ? en : de;
}

export function fillTemplate(text, values) {
  const source = values ?? {};
  return String(text).replace(/\{(\w+)\}/g, (whole, name) =>
    Object.prototype.hasOwnProperty.call(source, name) ? String(source[name]) : whole);
}
