// picker-sequence.js – Tastenfolge für Claudes Effort-Regler und Modellwahl aus Claudes Bildschirm
// Zweck: reine Logik des Schalters „Modell und Effort nur für diese Sitzung“: Claudes Bildschirm lesen (Eingabezeile,
//        Vorschlagsliste, Regler, Modellwahl, Rückfragen, Ergebniszeilen), die Sperre begründen und die Tastenfolge
//        Schritt für Schritt bestimmen. Die DOM-Schicht (model-switch.js) sendet die Tasten über
//        terminal.sendKeys und liest den Bildschirm über terminal.screenSnapshot. Kein DOM, keine Uhr:
//        die Zeit kommt als Parameter (Millisekunden).
// Stand: 2026-12-20

import { notReadyText, sessionTexts } from './texts/session.js';
import { modelTexts } from './texts/model.js';
import modelDe from './texts/model.de.js';

/** Effort-Stufen in Claudes Reihenfolge. */
export const EFFORT_LEVELS = Object.freeze(['low', 'medium', 'high', 'xhigh', 'max']);

/** Modellfamilien der Auswahl: `menuLabel` = Anfang der Beschriftung in Claudes Modellwahl. */
export const MODEL_FAMILIES = Object.freeze([
  Object.freeze({ id: 'default', label: modelTexts.family.default, menuLabel: 'Default' }),
  Object.freeze({ id: 'opus', label: modelTexts.family.opus, menuLabel: 'Opus' }),
  Object.freeze({ id: 'sonnet', label: modelTexts.family.sonnet, menuLabel: 'Sonnet' }),
  Object.freeze({ id: 'haiku', label: modelTexts.family.haiku, menuLabel: 'Haiku' }),
  Object.freeze({ id: 'fable', label: modelTexts.family.fable, menuLabel: 'Fable' }),
]);

const key = (name, code, keyCode) => Object.freeze({ key: name, code, keyCode });

/** Tasten der Folge, je `{ key, code, keyCode }` wie ein keydown im Browser. */
export const KEYS = Object.freeze({
  ENTER: key('Enter', 'Enter', 13),
  ESCAPE: key('Escape', 'Escape', 27),
  BACKSPACE: key('Backspace', 'Backspace', 8),
  LEFT: key('ArrowLeft', 'ArrowLeft', 37),
  UP: key('ArrowUp', 'ArrowUp', 38),
  RIGHT: key('ArrowRight', 'ArrowRight', 39),
  DOWN: key('ArrowDown', 'ArrowDown', 40),
  S: key('s', 'KeyS', 83),
});

/** Takt der Folge in Millisekunden. */
export const SWITCH_TICK_MS = 50;

/** Zeitgrenzen der Phasen. */
export const SWITCH_TIMEOUTS = Object.freeze({ echoMs: 1500, menuMs: 3000, stepMs: 1000, applyMs: 3000, totalMs: 15000 });

/**
 * Tasten für getippten Text: `a`–`z` und `/` (US-Belegung, `VK_OEM_2`; **Annahme**, Claude liest das Zeichen).
 * Jedes andere Zeichen → TypeError (die Folge tippt nur `/effort` und `/model`).
 */
export function textKeys(text) {
  const keys = [];
  for (const ch of String(text)) {
    if (ch >= 'a' && ch <= 'z') {
      const upper = ch.toUpperCase();
      keys.push(key(ch, 'Key' + upper, upper.charCodeAt(0)));
    } else if (ch === '/') {
      keys.push(key('/', 'Slash', 0xBF));
    } else {
      throw new TypeError(`textKeys: Für „${ch}“ gibt es keine Taste.`); // de: Programmierfehler
    }
  }
  return keys;
}

// ---- Bildschirm ----

/**
 * Claudes Bildschirm aus dem Puffer von xterm.js: Zeilen `baseY … baseY + rows − 1` (nicht ab viewportY).
 * Screen = `{ top, alternate, rows: { cells, dim, inverse }[] }`; `cells[x]` = Zeichen der Spalte x, `''` für die
 * zweite Hälfte eines breiten Zeichens, `' '` für eine leere Zelle. `isDim`/`isInverse` liefern in xterm.js 6 Zahlen.
 */
export function readScreenRows(buffer, cols, rows) {
  const cell = buffer.getNullCell();
  const top = buffer.baseY;
  const list = [];
  for (let y = 0; y < rows; y++) {
    const line = buffer.getLine(top + y);
    const cells = [], dim = [], inverse = [];
    for (let x = 0; x < cols; x++) {
      const c = line ? line.getCell(x, cell) : undefined;
      if (!c) {
        cells.push(' '); dim.push(false); inverse.push(false);
        continue;
      }
      const chars = c.getChars();
      cells.push(c.getWidth() === 0 ? '' : chars === '' ? ' ' : chars);
      dim.push(!!c.isDim());
      inverse.push(!!c.isInverse());
    }
    list.push({ cells, dim, inverse });
  }
  // Cursor (xterm: relativ zu baseY) nur, wenn der Puffer ihn liefert; sonst null (voice-button.js, cleanupKeys).
  const cursor = Number.isInteger(buffer.cursorX) && Number.isInteger(buffer.cursorY)
    ? { x: buffer.cursorX, y: buffer.cursorY } : null;
  return { top, alternate: buffer.type === 'alternate', rows: list, cursor };
}

/** Text einer Bildschirmzeile (Zellen aneinander). */
export function rowText(row) {
  return row.cells.join('');
}

// Zeilentexte je Bildschirm nur einmal bilden (ein Schritt liest denselben Bildschirm mehrmals). Bildschirme sind
// Momentaufnahmen und werden nicht verändert.
const textCache = new WeakMap();
function texts(screen) {
  let lines = textCache.get(screen);
  if (!lines) {
    lines = screen.rows.map(rowText);
    textCache.set(screen, lines);
  }
  return lines;
}

// ---- Eingabezeile ----

const PROMPT_START = /^ {0,2}❯/;
const MAX_PROMPT_ROWS = 20;
const NO_PROMPT = Object.freeze({ found: false, typed: '', suggestion: '', row: -1, boxTop: -1 });

/** Linie der Eingabebox: ohne Leerraum mindestens 10 Zeichen, nur `─` (U+2500). */
function isRule(text) {
  const t = text.replace(/\s+/g, '');
  return t.length >= 10 && /^─+$/.test(t);
}

// Folgt auf die Zelle x (nach Leerzellen) eine gedimmte Zelle mit Zeichen? Dann ist eine invertierte Zelle x
// Claudes Cursor vor einem grauen Vorschlag.
function dimFollows(row, x) {
  for (let k = x + 1; k < row.cells.length; k++) {
    const ch = row.cells[k];
    if (ch === '' || ch === ' ') continue;
    return row.dim[k];
  }
  return false;
}

// Getippt = nicht gedimmt und nicht Claudes Cursor vor dem Vorschlag; Vorschlag = gedimmt (mit Cursorzelle).
function splitRow(row, from) {
  let typed = '', suggestion = '';
  for (let x = from; x < row.cells.length; x++) {
    const ch = row.cells[x];
    if (ch === '') continue;
    const grey = row.dim[x] || (row.inverse[x] && dimFollows(row, x));
    typed += grey ? ' ' : ch;
    suggestion += grey ? ch : ' ';
  }
  return { typed: typed.trim(), suggestion: suggestion.trim() };
}

/**
 * Claudes Eingabezeile: die unterste Zeile, die mit höchstens zwei Leerzeichen und `❯` beginnt und direkt unter einer
 * Linie steht (`boxTop` = Zeile der Linie); ihr Inhalt reicht bis vor die nächste Linie (höchstens 20 Zeilen); ohne
 * folgende Linie ist es keine Eingabezeile (etwa eine markierte Listenzeile unter der Box).
 * `typed` = getippter Text (gedimmter Vorschlag zählt nicht), Zeilen mit `\n`; `row`/`boxTop` = Index in `screen.rows`.
 * → `{ found, typed, suggestion, row, boxTop }`
 */
export function readPrompt(screen) {
  const lines = texts(screen);
  for (let r = lines.length - 1; r >= 1; r--) {
    if (!PROMPT_START.test(lines[r]) || !isRule(lines[r - 1])) continue;
    let end = -1;
    for (let k = r + 1; k < lines.length && k - r <= MAX_PROMPT_ROWS; k++) {
      if (isRule(lines[k])) { end = k; break; }
    }
    if (end < 0) continue; // z. B. markierte Listenzeile unter der Box: weiter nach oben
    const typed = [], suggestion = [];
    for (let k = r; k < end; k++) {
      const row = screen.rows[k];
      const part = splitRow(row, k === r ? row.cells.indexOf('❯') + 2 : 0);
      typed.push(part.typed);
      suggestion.push(part.suggestion);
    }
    return { found: true, typed: typed.join('\n').trim(), suggestion: suggestion.join('\n').trim(), row: r, boxTop: r - 1 };
  }
  return NO_PROMPT;
}

// ---- Vorschlagsliste ----

const SUGGESTION_MARKED = /^ {2}❯ (\/\S+)/;
const SUGGESTION_OTHER = /^ {4}\/\S/;
const SUGGESTION_CONTINUED = /^ {5,}\S/;

// Listenzeilen ab Zeile `from` in Richtung `step` (−1 nach oben, +1 nach unten): markierte, unmarkierte und umbrochene
// Zeilen. `contiguous` = nur der zusammenhängende Block (über der Box); sonst jede Zeile bis zum Rand (unter der Box,
// wo die Statuszeilen des Nutzers zwischen Box und Liste stehen können). → `{ found, marked }` (markierte Befehle).
function listRows(lines, from, step, contiguous) {
  let found = false;
  const marked = [];
  for (let k = from; k >= 0 && k < lines.length; k += step) {
    const hit = SUGGESTION_MARKED.exec(lines[k]);
    if (hit) {
      found = true;
      marked.push(hit[1]);
      continue;
    }
    if (SUGGESTION_OTHER.test(lines[k])) { found = true; continue; }
    if (!contiguous || SUGGESTION_CONTINUED.test(lines[k])) continue;
    break;
  }
  return { found, marked };
}

/**
 * Claudes `/`-Vorschlagsliste über der oberen Linie der Eingabebox (zusammenhängender Block direkt darüber) oder unter
 * der unteren Linie (jede Zeile bis zum Bildschirmende): Zeilen `  ❯ /befehl …`, `    /befehl …` und
 * umbrochene Beschreibungen. → `{ selected }` bzw. `null` ohne Liste; `selected` = der markierte Befehl, wenn alle
 * markierten Zeilen denselben nennen, sonst `null` (keine oder widersprüchliche Markierung – dann geht kein Enter
 * hinaus). Die rechtsbündige Effort-Anzeige (`● high · /effort`) ist keine Liste.
 */
export function readSuggestions(screen, boxTop) {
  const lines = texts(screen);
  const above = listRows(lines, Math.min(boxTop, lines.length) - 1, -1, true);
  let bottom = -1;
  for (let k = boxTop + 1; k < lines.length && k - boxTop <= MAX_PROMPT_ROWS; k++) {
    if (isRule(lines[k])) { bottom = k; break; }
  }
  const below = bottom < 0 ? { found: false, marked: [] } : listRows(lines, bottom + 1, 1, false);
  if (!above.found && !below.found) return null;
  const marked = new Set([...above.marked, ...below.marked]);
  return { selected: marked.size === 1 ? [...marked][0] : null };
}

// ---- Effort-Regler ----

const LEVEL_WORD = /\b(?:low|medium|high|xhigh|max)\b/g;

// Wörter einer Zeile mit Spalten: Läufe von Zellen ohne Leerzeichen.
function words(row) {
  const out = [];
  let word = '', start = -1;
  row.cells.forEach((ch, x) => {
    if (ch === ' ') {
      if (word) out.push({ word, col: start, end: x - 1 });
      word = '';
      return;
    }
    if (!word) start = x;
    word += ch;
  });
  if (word) out.push({ word, col: start, end: row.cells.length - 1 });
  return out;
}

// Erster Lauf von mindestens zwei aufeinanderfolgenden Stufenwörtern in Claudes Reihenfolge.
function scaleOf(row) {
  const ws = words(row);
  for (let i = 0; i < ws.length; i++) {
    let j = i;
    while (j < ws.length && EFFORT_LEVELS.includes(ws[j].word)
      && (j === i || EFFORT_LEVELS.indexOf(ws[j].word) > EFFORT_LEVELS.indexOf(ws[j - 1].word))) j++;
    if (j - i >= 2) return ws.slice(i, j);
  }
  return null;
}

// Fußzeile von Regler und Modellwahl: erste Zeile unter dem Inhalt mit „Enter to“ oder „Esc to“ (groß wie klein, 2.1.353
// schreibt „enter to save · esc to cancel“). Eine Linie (Rahmen eines anderen Dialogs, etwa der Freigabe darunter) beendet
// die Suche: dessen Fußzeile gehört nicht zum Menü.
const MENU_FOOT = /enter to|esc to/i;
function footRow(lines, from) {
  for (let k = from; k < lines.length; k++) {
    if (isRule(lines[k])) return -1;
    if (MENU_FOOT.test(lines[k])) return k;
  }
  return -1;
}

/**
 * Claudes Effort-Regler: Skala = unterste Zeile mit mindestens zwei aufeinanderfolgenden Stufenwörtern; Markerzeile =
 * Zeile direkt darüber mit genau einem `▲` (`─` und Text wie „Ultracode  off“ erlaubt); Kopf `Effort` in den
 * sechs Zeilen über dem Marker. `current` = Wort, in dessen Spalten der Marker steht, sonst das mit der nächsten Mitte
 * (höchstens 2 Spalten). `row` = Zeile der Skala. `sessionKey` = die Fußzeile (erste Zeile unter der Skala mit
 * „Enter to“ oder „Esc to“, groß wie klein, vor jeder Linie) bietet „s for this session only“ (2.1.309) bzw. „s to use this
 * session only“ (2.1.335 und 2.1.353, wie die Modellwahl) an.
 * → `{ levels, current, row, sessionKey }` oder `null`.
 */
export function readEffortMenu(screen) {
  const found = findEffortMenu(screen);
  return found ? found.menu : null;
}

// Regler und Zeile seiner Fußzeile (−1 ohne Fußzeile).
function findEffortMenu(screen) {
  const lines = texts(screen);
  for (let r = lines.length - 1; r >= 1; r--) {
    const hits = lines[r].match(LEVEL_WORD);
    if (!hits || hits.length < 2) continue;
    const scale = scaleOf(screen.rows[r]);
    if (!scale) continue;
    const markerCells = screen.rows[r - 1].cells;
    const markerCol = markerCells.indexOf('▲');
    if (markerCol < 0 || markerCells.lastIndexOf('▲') !== markerCol) return null;
    let head = false;
    for (let k = r - 2; k >= 0 && k >= r - 7; k--) if (/^Effort\b/.test(lines[k].trim())) head = true;
    if (!head) return null;
    let current = scale.find(w => markerCol >= w.col && markerCol <= w.end);
    if (!current) {
      let distance = Infinity;
      for (const w of scale) {
        const d = Math.abs((w.col + w.end) / 2 - markerCol);
        if (d < distance) { distance = d; current = w; }
      }
      if (distance > 2) return null;
    }
    const foot = footRow(lines, r + 1);
    const sessionKey = foot >= 0 && SESSION_ONLY.test(lines[foot]);
    return { menu: { levels: scale.map(w => w.word), current: current.word, row: r, sessionKey }, foot };
  }
  return null;
}

// ---- Rückfrage ----

const CONFIRM_HEAD = /Change effort level\?/;
const CONFIRM_YES = /(❯\s*)?1\.\s*Yes, switch to (low|medium|high|xhigh|max)\b/;
const CONFIRM_ROWS = 10;
// Kante über Claudes Rahmen (Regler, Modellwahl, Rückfrage): ab Spalte 0 mindestens 10 × `▔` (U+2594) oder, seit
// 2.1.353, `─`; weiter rechts kann
// Text in ihr stehen (2.1.310 setzt die Effort-Anzeige in die Kante des Reglers). Claudes Gesprächstext ist
// eingerückt, ein Zitat beginnt also nie in Spalte 0. `─` ist auch der Rand der Eingabebox (paneHead).
const PANE_EDGE = /^(?:▔{10}|─{10})/;

// Kopf einer Rückfrage an Claudes Stelle: direkt unter der Kante (höchstens Leerzeilen dazwischen) und keine Eingabebox
// darunter (die Rückfrage ersetzt die Box; in 2.1.353 gemessen). Ein Zitat im Gesprächstext steht eingerückt und über
// der Box und zählt nie. Die untere Linie der Eingabebox ist nie die Kante: Eine Zeile darunter (Fußzeile, Statuszeile
// des Nutzers) ist kein Kopf, obwohl die Linie seit 2.1.353 wie die Kante aussieht.
function paneHead(screen, lines, r) {
  let k = r - 1;
  while (k >= 0 && lines[k].trim() === '') k--;
  if (k < 0 || !PANE_EDGE.test(lines[k])) return false;
  const prompt = readPrompt(screen);
  if (!prompt.found) return true;
  if (prompt.row >= r) return false;
  let bottom = prompt.row + 1;
  while (bottom < lines.length && !isRule(lines[bottom])) bottom++;
  return k !== bottom;
}

/**
 * Claudes Rückfrage „Change effort level?“ (mitten im Gespräch nach `s`) an Claudes Stelle (paneHead):
 * `1. Yes, switch to <stufe>` binnen 10 Zeilen unter der Kopfzeile; `yesSelected` = `❯` steht direkt vor „1.“.
 * Ein Kopf an anderer Stelle (Zitat) wird übergangen. → `{ level, yesSelected }` oder `null`.
 */
export function readEffortConfirm(screen) {
  const found = findEffortConfirm(screen);
  return found ? found.confirm : null;
}

// Rückfrage „Change effort level?“, Zeile ihres Kopfs und Zeile von „1. Yes …“.
function findEffortConfirm(screen) {
  const lines = texts(screen);
  for (let r = lines.length - 1; r >= 0; r--) {
    if (!CONFIRM_HEAD.test(lines[r]) || !paneHead(screen, lines, r)) continue;
    for (let k = r + 1; k < lines.length && k - r <= CONFIRM_ROWS; k++) {
      const m = CONFIRM_YES.exec(lines[k]);
      if (m) return { confirm: { level: m[2], yesSelected: m[1] !== undefined }, head: r, yes: k };
    }
    return null;
  }
  return null;
}

const MODEL_CONFIRM_HEAD = /Switch model\?/;
const MODEL_CONFIRM_YES = /(❯\s*)?1\.\s*Yes, switch to (.+?)\s*(?:·.*)?$/;
const SUBTITLE_CACHE = /^Your next response\b/;
const SUBTITLE_HOOK = /^A PreModelSwitch hook\b/;

/**
 * Claudes Rückfrage „Switch model?“ (2.1.310, mitten im Gespräch nach `s` in der Modellwahl) an Claudes Stelle
 * (paneHead; ein Kopf an anderer Stelle wird übergangen). Der Untertitel ist die erste nichtleere Zeile unter dem Kopf:
 * „Your next response …“ = Prompt-Cache (`cache`), „A PreModelSwitch hook …“ = Hook des Nutzers (Programmtext 2.1.310;
 * dessen Grund steht darunter, bis 7 Zeilen). `1. Yes, switch to <Name>` binnen 10 Zeilen unter dem Kopf, beim Hook bis
 * zum Bildschirmende; `name` = Name bis zum Zeilenende (ohne eine zweite Option „· 2. …“ in derselben Zeile),
 * `yesSelected` = `❯` direkt vor „1.“. Die Rückfrage eines Hooks gilt auch ohne sichtbares „Yes“ (`name` null).
 * → `{ name, yesSelected, cache }` oder `null`.
 */
export function readModelConfirm(screen) {
  const found = findModelConfirm(screen);
  return found ? found.confirm : null;
}

// Rückfrage „Switch model?“, Zeile ihres Kopfs und Zeile von „1. Yes …“ (−1, wenn beim Hook keine zu sehen ist).
function findModelConfirm(screen) {
  const lines = texts(screen);
  for (let r = lines.length - 1; r >= 0; r--) {
    if (!MODEL_CONFIRM_HEAD.test(lines[r]) || !paneHead(screen, lines, r)) continue;
    let sub = r + 1;
    while (sub < lines.length && lines[sub].trim() === '') sub++;
    const subtitle = sub < lines.length ? lines[sub].trim() : '';
    const cache = SUBTITLE_CACHE.test(subtitle), hook = SUBTITLE_HOOK.test(subtitle);
    for (let k = r + 1; k < lines.length && (hook || k - r <= CONFIRM_ROWS); k++) {
      const m = MODEL_CONFIRM_YES.exec(lines[k]);
      if (m) return { confirm: { name: m[2].trim(), yesSelected: m[1] !== undefined, cache }, head: r, yes: k };
    }
    return hook ? { confirm: { name: null, yesSelected: false, cache: false }, head: r, yes: -1 } : null;
  }
  return null;
}

// Fußzeile einer Rückfrage (2.1.335, gemessen für „Switch model?“; für „Change effort level?“ **Annahme**): genau
// „Enter to confirm · Esc to cancel“ in der ersten Zeile nach den Optionen („1. Yes …“, darunter höchstens „2. No …“)
// und höchstens einer Leerzeile; groß wie klein.
// Jede andere Zeile – auch das „Esc to cancel“ eines Dialogs darunter, der nicht mit einer Linie `─` beginnt – gehört
// nicht zur Rückfrage. → Zeile oder −1
const CONFIRM_FOOT = /^\s*enter to confirm · esc to cancel\s*$/i;
const CONFIRM_NO = /^\s*(?:❯\s*)?2\.\s*No\b/;
function confirmFootRow(lines, yes) {
  if (yes < 0) return -1;
  let k = yes + 1;
  if (k < lines.length && CONFIRM_NO.test(lines[k])) k++;
  if (k < lines.length && lines[k].trim() === '') k++;
  return k < lines.length && CONFIRM_FOOT.test(lines[k]) ? k : -1;
}

// ---- Modellwahl ----

const MODEL_HEAD = /^Select model\b/;
const MODEL_ITEM = /^\s*(?:([❯↑↓])\s*)?(\d+)\.\s+(.*?)\s*$/;
const MODEL_MORE = /\+(\d+)\s+models?\b/;

/**
 * Claudes Modellwahl: Kopf „Select model“, Fußzeile = erste Zeile darunter mit „Enter to“ oder „Esc to“ (groß wie klein,
 * vor jeder Linie); Einträge dazwischen mit `❯` (Auswahl), `↑`/`↓` (Blätterzeichen) oder ohne Zeichen. Beschriftung bis vor die
 * erste Folge von zwei Leerzeichen (Beschreibungsspalte), ohne `✔`; `current` = `✔`. `hidden` aus „… +N models“ (unten
 * verdeckt). Gültig mit mindestens einem Eintrag und genau einer Auswahl. → `{ items, hidden, sessionKey }` oder `null`.
 */
export function readModelMenu(screen) {
  const found = findModelMenu(screen);
  return found ? found.menu : null;
}

// Modellwahl und Zeile ihrer Fußzeile.
function findModelMenu(screen) {
  const lines = texts(screen);
  let head = -1;
  for (let r = lines.length - 1; r >= 0; r--) {
    if (MODEL_HEAD.test(lines[r].trim())) { head = r; break; }
  }
  if (head < 0) return null;
  const foot = footRow(lines, head + 1);
  if (foot < 0) return null;
  const items = [];
  let hidden = 0;
  for (let r = head + 1; r < foot; r++) {
    const m = MODEL_ITEM.exec(lines[r]);
    if (m) {
      const cut = m[3].search(/\s{2,}/);
      const label = (cut < 0 ? m[3] : m[3].slice(0, cut)).replace(/✔/g, '').trim();
      items.push({ number: Number(m[2]), label, current: m[3].includes('✔'), selected: m[1] === '❯' });
      continue;
    }
    const more = MODEL_MORE.exec(lines[r]);
    if (more) hidden = Number(more[1]);
  }
  if (items.length === 0 || items.filter(i => i.selected).length !== 1) return null;
  return { menu: { items, hidden, sessionKey: SESSION_ONLY.test(lines[foot]) }, foot };
}

// ---- Eigenes Menü oder fremder Dialog ----

// „Esc to cancel“ und „nur diese Sitzung“ groß wie klein (2.1.353: „esc to cancel“); „esc to interrupt“ trifft nicht.
const ESC_HINT = /esc to cancel/i;
const SESSION_ONLY = /s for this session only|s to use this session only/i;

/** Zeigt Claude „Esc to cancel“ (groß wie klein; „esc to interrupt“ zählt nicht)? Allein nie ein Grund für Esc. */
export function offersEsc(screen) {
  return texts(screen).some(t => ESC_HINT.test(t));
}

/**
 * Zeigt Claude einen fremden Dialog? Eine Zeile mit „Esc to cancel“ (groß wie klein), die weder „s for this session only“ bzw. „s to use
 * this session only“ trägt noch die Fußzeile eines erkannten Reglers, einer erkannten Modellwahl oder einer erkannten
 * Rückfrage an Claudes Stelle ist (2.1.335: genau „Enter to confirm · Esc to cancel“ direkt unter den Optionen,
 * confirmFootRow; gemessen für „Switch model?“, für „Change effort level?“ **Annahme**) – etwa Claudes Freigabedialog
 * (`Esc to cancel · Tab to amend`), eine Frage oder ein unbekannter Dialog. Zitiert das Gespräch „Esc to cancel“, ist
 * das ein Fehlalarm in die sichere Richtung (keine Taste). → boolean
 */
export function foreignDialog(screen) {
  const lines = texts(screen);
  const own = new Set();
  const effort = findEffortMenu(screen), model = findModelMenu(screen);
  if (effort) own.add(effort.foot);
  if (model) own.add(model.foot);
  for (const asked of [findEffortConfirm(screen), findModelConfirm(screen)]) if (asked) own.add(confirmFootRow(lines, asked.yes));
  return lines.some((t, k) => ESC_HINT.test(t) && !SESSION_ONLY.test(t) && !own.has(k));
}

// Fußzeile eines offenen Reglers bzw. einer Modellwahl, auch wenn das Menü selbst nicht erkannt wird: „Esc to cancel“
// und „nur diese Sitzung“ in einer Zeile.
function sessionFooterVisible(screen) {
  return texts(screen).some(t => ESC_HINT.test(t) && SESSION_ONLY.test(t));
}

// Eigenes Menü: Regler, Modellwahl oder Rückfrage erkannt oder eine Zeile mit „Esc to cancel“ und „nur diese Sitzung“.
export function ownMenu(screen) {
  return anyMenu(screen) || sessionFooterVisible(screen);
}

/** Gehört die Beschriftung zur Familie? Gleich `menuLabel` oder beginnt mit `menuLabel` und Leerzeichen. */
export function matchesFamily(label, familyId) {
  const family = MODEL_FAMILIES.find(f => f.id === familyId);
  if (!family || typeof label !== 'string') return false;
  return label === family.menuLabel || label.startsWith(family.menuLabel + ' ');
}

// Passt ein Modellname (Ergebniszeile, Rückfrage) zum Ziel? Ziel „Standard“: jeder Name (Claude nennt das Modell,
// etwa „Opus 5.5 (default)“); sonst die Familie.
const modelHit = (name, target) => target === 'default' || matchesFamily(name, target);

// ---- Ergebniszeilen ----

const RESULTS = [
  [/Set effort level to (low|medium|high|xhigh|max) \(this session only\)/, 'effort'],
  [/Set model to\s+`?([^`]+?)`?\s+for this session only/, 'model'],
  [/⎿\s+Cancelled\b/, 'cancelled'],
  [/⎿\s+Kept (?:model as|effort level as|effort)\b/, 'kept'],
  [/\bEffort\b.*\bexceeds the cap\b/, 'cap'],
];

// Abschlusszeile eines Befehls: beginnt (nach Leerraum) mit `⎿`; umbrochene Fortsetzungen und Gesprächstext nicht.
const CLOSING_LINE = /^\s*⎿\s/;

/**
 * Unterste Ergebniszeile über `boxTop`: Erfolg Effort (`value` = Stufe), Erfolg Modell (`value` = Name, mit oder ohne
 * Backticks), `⎿  Cancelled`, `⎿  Kept model as …`, `Kept effort level as …` (2.1.310) bzw. `Kept effort …`,
 * Obergrenze der Organisation. Eine Abschlusszeile `⎿ …` ohne bekanntes Muster (etwa „The model changed while you were
 * confirming; pick again“, „Model switch cancelled“, „… saved as your default …“; Programmtext 2.1.310) ist `other`:
 * Sie ist neuer als jede Zeile darüber, eine ältere Erfolgszeile zählt dann nicht.
 * → `{ type: 'effort'|'model'|'cancelled'|'kept'|'cap'|'other', value, row }` oder `null`.
 */
export function readResultLine(screen, boxTop) {
  const lines = texts(screen);
  for (let r = Math.min(boxTop, lines.length) - 1; r >= 0; r--) {
    for (const [pattern, type] of RESULTS) {
      const m = pattern.exec(lines[r]);
      if (m) return { type, value: m[1] === undefined ? null : m[1], row: r };
    }
    if (CLOSING_LINE.test(lines[r])) return { type: 'other', value: null, row: r };
  }
  return null;
}

// ---- Sperre ----

/**
 * Grund, warum der Schalter gerade nicht starten darf (in der Sprache der Seite, für Hinweis und Tooltip), oder `null` = frei.
 * Codes des Trackers (`notReady`, NotReadyCodes) werden zu einem Satz aus texts/session.js und bekommen hier ihren Punkt.
 */
export function switchLock({ sessionState, prompt, claudeRunning, running }) {
  if (running) return modelTexts.lock.running;
  if (claudeRunning === false) return modelTexts.lock.notRunning;
  if (!sessionState || (sessionState.hooks !== 'ok' && sessionState.hooks !== 'off')) return modelTexts.lock.notReported;
  if (sessionState.hooks === 'off') return modelTexts.lock.hooksOff;
  if (!sessionState.ready) {
    const reason = notReadyText(sessionState.notReady);
    return (reason ?? sessionTexts.notReadyUnknown) + '.';
  }
  if (!prompt || !prompt.found) return modelTexts.lock.noPrompt;
  if (prompt.typed !== '') return modelTexts.lock.promptNotEmpty;
  return null;
}

// ---- Folge ----

const COMMANDS = Object.freeze({ effort: '/effort', model: '/model' });

const REASONS = modelTexts.reasons;

const familyOf = id => MODEL_FAMILIES.find(f => f.id === id) || null;
const backspaces = n => Array(n).fill(KEYS.BACKSPACE);
function anyMenu(screen) {
  return readEffortMenu(screen) !== null || readModelMenu(screen) !== null || confirmVisible(screen);
}
const confirmVisible = screen => readEffortConfirm(screen) !== null || readModelConfirm(screen) !== null;
// Weder Regler noch Modellwahl noch deren Fußzeile („Esc to cancel“ + „nur diese Sitzung“) zu sehen.
const menusGone = screen => readEffortMenu(screen) === null && readModelMenu(screen) === null && !sessionFooterVisible(screen);
const confirmOf = (kind, screen) => (kind === 'effort' ? readEffortConfirm(screen) : readModelConfirm(screen));
const selectedNumber = menu => menu.items.find(i => i.selected).number;

function finish(run, status, reason, keys = [], resultValue = null) {
  return { run: { ...run, status, reason, resultValue, phase: 'end' }, keys };
}
function next(run, phase, nowMs, keys, changes = {}) {
  return { run: { ...run, ...changes, phase, phaseAt: nowMs }, keys };
}
const wait = run => ({ run, keys: [] });

// Eigenes Esc, eine der zwei Stellen mit KEYS.ESCAPE (die andere: das zweite Esc in stepEscaped): nur ins eigene Menü
// und nie bei fremdem Dialog; sonst keine Taste, Ende `unknown`. Danach entscheidet Claudes Bildschirm in der Phase
// `escaped`. `reason` = Grund des Abbruchs (bleibt bei `aborted`, bekommt bei `unknown` den Hinweis, im Terminal zu
// prüfen). `escInto` = 'confirm', wenn das Esc in eine Rückfrage geht (kein Menü, keine Fußzeile, Rückfrage sichtbar).
function sendEsc(run, screen, nowMs, reason) {
  if (foreignDialog(screen) || !ownMenu(screen)) return finish(run, 'unknown', REASONS.foreign);
  const escInto = menusGone(screen) && confirmVisible(screen) ? 'confirm' : 'menu';
  return next(run, 'escaped', nowMs, [KEYS.ESCAPE], { reason, escInto, escAgain: false });
}

// Abbruch ab Phase menu: Esc ins eigene Menü (sendEsc). Ohne eigenes Menü keine Taste: Steht Claudes Eingabezeile da,
// ist das Menü zu (`aborted` mit `quiet`); sonst ist das Bild nicht zuzuordnen (`unknown`, über sendEsc).
function abort(run, screen, nowMs, reason, quiet = reason) {
  if (!ownMenu(screen) && !foreignDialog(screen) && readPrompt(screen).found) return finish(run, 'aborted', quiet);
  return sendEsc(run, screen, nowMs, reason);
}

/**
 * Beginnt die Folge: nur bei sichtbarer, leerer Eingabezeile (grauer Vorschlag zählt als leer); tippt `/effort` bzw.
 * `/model`. `request` = `{ kind: 'effort' | 'model', target }` (Stufe bzw. Familien-`id`). → `{ run, keys }`
 */
export function startSwitch(request, screen, nowMs) {
  const kind = request ? request.kind : undefined;
  const target = request ? request.target : undefined;
  const run = {
    kind, target, status: 'running', reason: '', resultValue: null, phase: 'start', startedAt: nowMs, phaseAt: nowMs,
    command: COMMANDS[kind] || '', from: null, expect: null, known: {}, steps: 0, echo: null,
  };
  const valid = kind === 'effort' ? EFFORT_LEVELS.includes(target) : kind === 'model' ? familyOf(target) !== null : false;
  if (!valid) return finish(run, 'aborted', REASONS.target);
  if (foreignDialog(screen)) return finish(run, 'aborted', REASONS.foreign);
  const prompt = readPrompt(screen);
  if (!prompt.found) return finish(run, 'aborted', REASONS.noPrompt);
  if (prompt.typed !== '') return finish(run, 'aborted', REASONS.notEmpty);
  return next(run, 'echo', nowMs, textKeys(run.command));
}

/**
 * Ein Takt der Folge mit dem aktuellen Bildschirm: höchstens die Tasten eines Schritts, beim Warten `[]`.
 * `run.status` ∈ running | done | aborted | unknown; `run.reason` deutsch; `run.resultValue` bei done. → `{ run, keys }`
 */
export function stepSwitch(run, screen, nowMs) {
  if (!run || run.status !== 'running') return { run, keys: [] };
  // Fremder Dialog (Freigabe, Frage …): in keiner Phase eine Taste; nach eigenem Esc mit dessen Grund.
  if (foreignDialog(screen)) {
    return finish(run, 'unknown', run.phase === 'escaped' ? `${run.reason} ${REASONS.foreign}` : REASONS.foreign);
  }
  const overdue = run.phase !== 'echo' && nowMs - run.startedAt >= SWITCH_TIMEOUTS.totalMs;
  switch (run.phase) {
    case 'echo': return stepEcho(run, screen, nowMs);
    case 'menu':
      if (overdue) return abort(run, screen, nowMs, REASONS.total);
      return run.kind === 'effort' ? stepEffortMenu(run, screen, nowMs) : stepModelMenu(run, screen, nowMs);
    case 'move':
      if (overdue) return abort(run, screen, nowMs, REASONS.total);
      return run.kind === 'effort' ? stepEffortMove(run, screen, nowMs) : stepModelMove(run, screen, nowMs);
    case 'apply': return stepApply(run, screen, nowMs, overdue);
    case 'confirm': return stepConfirm(run, screen, nowMs, overdue);
    case 'escaped': return stepEscaped(run, screen, nowMs);
    default: return wait(run);
  }
}

// echo: Befehl in der Eingabezeile? Enter erst, wenn Eingabezeile und Vorschlagsliste (oder ihr Fehlen) in zwei Takten
// im Abstand von mindestens SWITCH_TICK_MS gleich sind (die Liste kann einen Takt nach dem Echo erscheinen), und
// nur, wenn eine sichtbare Liste genau diesen Befehl markiert. Ablauf: eigenen Text mit Rücktaste löschen,
// fremden stehen lassen.
function stepEcho(run, screen, nowMs) {
  const prompt = readPrompt(screen);
  if (prompt.found && prompt.typed === run.command) {
    const list = readSuggestions(screen, prompt.boxTop);
    const view = list === null ? 'keine Liste' : 'Liste ' + list.selected; // de: Programmierfehler (nur Vergleichsschlüssel, nie angezeigt)
    if (run.echo && run.echo.view === view && nowMs - run.echo.at >= SWITCH_TICK_MS) {
      if (list && list.selected !== run.command) return finish(run, 'aborted', REASONS.suggestion, backspaces(run.command.length));
      return next(run, 'menu', nowMs, [KEYS.ENTER], { echo: null });
    }
    if (!run.echo || run.echo.view !== view) run = { ...run, echo: { view, at: nowMs } };
  } else if (run.echo) {
    run = { ...run, echo: null };
  }
  if (nowMs - run.phaseAt < SWITCH_TIMEOUTS.echoMs) return wait(run);
  const own = prompt.found && prompt.typed !== '' && run.command.startsWith(prompt.typed);
  return finish(run, 'aborted', REASONS.echo, own ? backspaces(prompt.typed.length) : []);
}

function menuMissing(run, screen, nowMs, quiet, withEsc) {
  if (nowMs - run.phaseAt < SWITCH_TIMEOUTS.menuMs) return wait(run);
  return abort(run, screen, nowMs, withEsc, quiet);
}

function stepEffortMenu(run, screen, nowMs) {
  const menu = readEffortMenu(screen);
  if (!menu) return menuMissing(run, screen, nowMs, REASONS.effortMissing, REASONS.effortMissingEsc);
  return effortNext(run, menu, screen, nowMs);
}

// Ziel erreicht → s; sonst ein Pfeil zur Nachbarstufe in Richtung Ziel (Tab nie, Enter nie). Ohne „s for this session
// only“ in der Fußzeile Esc (schon beim Öffnen, also vor jedem Pfeil).
function effortNext(run, menu, screen, nowMs) {
  if (!menu.sessionKey) return sendEsc(run, screen, nowMs, REASONS.effortNoSessionKey);
  if (!menu.levels.includes(run.target)) return sendEsc(run, screen, nowMs, REASONS.effortUnavailable({ level: run.target }));
  if (menu.current === run.target) return next(run, 'apply', nowMs, [KEYS.S]);
  const from = menu.levels.indexOf(menu.current);
  const step = menu.levels.indexOf(run.target) > from ? 1 : -1;
  return next(run, 'move', nowMs, [step > 0 ? KEYS.RIGHT : KEYS.LEFT], { from: menu.current, expect: menu.levels[from + step] });
}

function stepEffortMove(run, screen, nowMs) {
  const menu = readEffortMenu(screen);
  if (menu && menu.current === run.expect) return effortNext(run, menu, screen, nowMs);
  if (menu && menu.current !== run.from) return abort(run, screen, nowMs, REASONS.effortJump);
  if (nowMs - run.phaseAt < SWITCH_TIMEOUTS.stepMs) return wait(run);
  return abort(run, screen, nowMs, REASONS.effortStuck);
}

function stepModelMenu(run, screen, nowMs) {
  const menu = readModelMenu(screen);
  if (!menu) return menuMissing(run, screen, nowMs, REASONS.modelMissing, REASONS.modelMissingEsc);
  if (!menu.sessionKey) return sendEsc(run, screen, nowMs, REASONS.noSessionKey);
  return modelNext(run, menu, screen, nowMs);
}

// Ziel = erste Zeile der Liste, deren Beschriftung zur Familie passt. Gesehene Beschriftungen merkt sich der
// Lauf (`known`, Nummer → Beschriftung); liegt vor dem ersten Treffer eine noch nicht gesehene Nummer (oben verdeckt
// oder hinter „… +N models“), blättert die Folge einen Schritt dorthin und liest neu. Tastenzahl immer aus der
// gelesenen Auswahl, nie „ab 1“.
function modelNext(run, menu, screen, nowMs) {
  const known = { ...run.known };
  for (const item of menu.items) known[item.number] = item.label;
  const selected = selectedNumber(menu);
  const total = Math.max(...menu.items.map(i => i.number)) + menu.hidden;
  for (let n = 1; n <= total; n++) {
    const label = known[n];
    if (label !== undefined && !matchesFamily(label, run.target)) continue;
    if (label !== undefined && n === selected) return next(run, 'apply', nowMs, [KEYS.S], { known });
    if (run.steps >= 2 * total + 1) break;
    const down = n > selected;
    return next(run, 'move', nowMs, [down ? KEYS.DOWN : KEYS.UP],
      { known, from: selected, expect: selected + (down ? 1 : -1), steps: run.steps + 1 });
  }
  return sendEsc({ ...run, known }, screen, nowMs, REASONS.modelNotFound({ name: familyOf(run.target).label }));
}

function stepModelMove(run, screen, nowMs) {
  const menu = readModelMenu(screen);
  const selected = menu ? selectedNumber(menu) : null;
  if (menu && selected === run.expect) return modelNext(run, menu, screen, nowMs);
  if (menu && selected !== run.from) return abort(run, screen, nowMs, REASONS.modelJump);
  if (nowMs - run.phaseAt < SWITCH_TIMEOUTS.stepMs) return wait(run);
  return abort(run, screen, nowMs, REASONS.modelStuck);
}

// Ergebnis nach s bzw. Enter in der Rückfrage: kein Menü mehr, Eingabezeile wieder da, unterste
// Ergebniszeile über der Box. Nur die Erfolgszeile für das Ziel beendet die Folge; alles andere → null (weiter warten).
function settle(run, screen) {
  if (anyMenu(screen)) return null;
  const prompt = readPrompt(screen);
  if (!prompt.found) return null;
  const line = readResultLine(screen, prompt.boxTop);
  if (!line || line.type !== run.kind) return null;
  const hit = run.kind === 'effort' ? line.value === run.target : modelHit(line.value, run.target);
  return hit ? finish(run, 'done', '', [], line.value) : null;
}

// Ablauf der Wartezeit ohne Erfolgszeile: `unknown`; der Grund nennt, was stattdessen unten steht (Obergrenze;
// „Cancelled“/„Kept …“ kann alt sein), sonst „nicht bestätigt“.
function unsettled(run, screen) {
  const prompt = readPrompt(screen);
  const line = prompt.found ? readResultLine(screen, prompt.boxTop) : null;
  if (line && line.type === 'cap' && run.kind === 'effort') return finish(run, 'unknown', REASONS.cap);
  if (line && (line.type === 'cancelled' || line.type === 'kept')) return finish(run, 'unknown', REASONS.unchanged);
  return finish(run, 'unknown', REASONS.unconfirmed);
}

// apply (nach s): Ergebnis → Ende; Rückfrage mit Ziel und markiertem „Yes“ → Enter (einziges Enter nach dem Befehl):
// „Change effort level?“ bei der Effort-Folge, „Switch model?“ (2.1.310) bei der Modell-Folge. Die Rückfrage gilt nur,
// wenn weder Regler noch Modellwahl zu sehen sind: Im Vollbildmodus kann ihr Text im Gespräch stehen, während das Menü
// noch offen ist – ein Enter dort speicherte als Standard. Auch eine sichtbare Fußzeile eines Reglers bzw. einer
// Modellwahl („Esc to cancel“ + „nur diese Sitzung“) sperrt Enter.
function stepApply(run, screen, nowMs, overdue) {
  const outcome = settle(run, screen);
  if (outcome) return outcome;
  if (overdue) return abort(run, screen, nowMs, REASONS.total);
  if (menusGone(screen)) {
    const step = run.kind === 'effort' ? confirmEffort(run, screen, nowMs) : confirmModel(run, screen, nowMs);
    if (step) return step;
  }
  if (nowMs - run.phaseAt < SWITCH_TIMEOUTS.applyMs) return wait(run);
  if (anyMenu(screen)) return sendEsc(run, screen, nowMs, REASONS.notApplied);
  return unsettled(run, screen);
}

// „Change effort level?“: Stufe gleich dem Ziel und „Yes“ markiert → Enter, sonst Esc; ohne Rückfrage null.
function confirmEffort(run, screen, nowMs) {
  const confirm = readEffortConfirm(screen);
  if (!confirm) return null;
  if (confirm.level !== run.target) return sendEsc(run, screen, nowMs, REASONS.confirmOther);
  if (!confirm.yesSelected) return sendEsc(run, screen, nowMs, REASONS.confirmNotYes);
  return next(run, 'confirm', nowMs, [KEYS.ENTER]);
}

// „Switch model?“: Fragt nicht der Prompt-Cache (Hook des Nutzers), keine Taste – die Frage gehört dem Nutzer. Name passt
// zum Ziel (modelHit, wie die Erfolgszeile) und „Yes“ markiert → Enter, sonst Esc; ohne Rückfrage null.
function confirmModel(run, screen, nowMs) {
  const confirm = readModelConfirm(screen);
  if (!confirm) return null;
  if (!confirm.cache) return finish(run, 'unknown', REASONS.confirmNotCache);
  if (!modelHit(confirm.name, run.target)) return sendEsc(run, screen, nowMs, REASONS.confirmOtherModel);
  if (!confirm.yesSelected) return sendEsc(run, screen, nowMs, REASONS.confirmNotYes);
  return next(run, 'confirm', nowMs, [KEYS.ENTER]);
}

function stepConfirm(run, screen, nowMs, overdue) {
  const outcome = settle(run, screen);
  if (outcome) return outcome;
  if (overdue) return abort(run, screen, nowMs, REASONS.total);
  if (nowMs - run.phaseAt < SWITCH_TIMEOUTS.applyMs) return wait(run);
  if (confirmOf(run.kind, screen)) return sendEsc(run, screen, nowMs, REASONS.confirmOpen);
  return unsettled(run, screen);
}

// escaped (nach eigenem Esc). Ging das Esc in eine Rückfrage und steht danach wieder Regler bzw. Modellwahl da (ohne
// Rückfrage; 2.1.310 führt Esc dorthin zurück), geht genau ein zweites Esc hinaus; sonst keine Taste mehr. Menü zu
// (Eingabezeile da, weder Regler noch Modellwahl noch „Esc to cancel“; die Rückfrage ersetzt die Box) und unterste
// Ergebniszeile „⎿  Cancelled“ bzw. „⎿  Kept …“ → `aborted` mit dem Grund des Esc. Sonst nach `applyMs` (ab dem
// letzten Esc) `unknown` mit dem Hinweis, im Terminal zu prüfen: Menü noch offen bzw. keine Abbruchzeile (auch eine
// Erfolgszeile kann alt sein).
function stepEscaped(run, screen, nowMs) {
  const back = readEffortMenu(screen) !== null || readModelMenu(screen) !== null;
  if (run.escInto === 'confirm' && !run.escAgain && back && !confirmVisible(screen)) {
    return next(run, 'escaped', nowMs, [KEYS.ESCAPE], { escAgain: true });
  }
  const prompt = readPrompt(screen);
  const closed = prompt.found && readEffortMenu(screen) === null && readModelMenu(screen) === null && !offersEsc(screen);
  if (closed) {
    const line = readResultLine(screen, prompt.boxTop);
    if (line && (line.type === 'cancelled' || line.type === 'kept')) return finish(run, 'aborted', run.reason);
  }
  if (nowMs - run.phaseAt < SWITCH_TIMEOUTS.applyMs) return wait(run);
  return finish(run, 'unknown', `${run.reason} ${closed ? REASONS.escUnconfirmed : REASONS.escOpen}`);
}

/**
 * Bricht die Folge ab, ohne eine Taste zu senden (Eingabe des Nutzers, Claude beendet, Tastatur nicht bereit).
 * Eine beendete Folge bleibt, wie sie ist. → `{ run, keys: [] }`
 */
export function takeOverSwitch(run, reason = REASONS.takeOver) {
  if (!run || run.status !== 'running') return { run, keys: [] };
  return { run: { ...run, status: 'aborted', reason, phase: 'end' }, keys: [] };
}

/**
 * Claude ist mitten in der Folge nicht mehr bereit (`session-state` ohne `ready` true: Freigabe oder Frage offen, Claude
 * arbeitet, Sitzung beendet). Dann keine Taste mehr: Ende `unknown` mit dem Satz zum Code des Trackers (ohne Schlusszeichen) und
 * „; bitte im Terminal prüfen.“, ohne Grund „Claude wartet auf eine Freigabe oder arbeitet; bitte im Terminal prüfen.“.
 * `/effort` und `/model` lösen kein Hook-Ereignis aus, ein `ready` false kommt also nie von der Folge selbst.
 * Bereit oder beendete Folge → unverändert. → `{ run, keys: [] }`
 */
export function stopIfNotReady(run, sessionState) {
  if (!run || run.status !== 'running' || (sessionState && sessionState.ready === true)) return { run, keys: [] };
  const given = sessionState ? notReadyText(sessionState.notReady) : null;
  const reason = given ? REASONS.notReadyGiven({ given }) : REASONS.notReady;
  return { run: { ...run, status: 'unknown', reason, phase: 'end' }, keys: [] };
}

/** Protokollzeile: „Schalter: Effort → high, erfolgreich“ bzw. „Schalter: Modell → Fable, abgebrochen“ (nie Bildschirmtext; bleibt deutsch). */
export function switchLogText(run) {
  // Protokoll: bleibt deutsch, auch unter Englisch (Familienname aus dem deutschen Textmodul).
  const family = run.kind === 'model' ? familyOf(run.target) : null;
  const what = run.kind === 'model'
    ? 'Modell → ' + (family ? modelDe.family[family.id] : '?') // de: Protokoll
    : 'Effort → ' + (EFFORT_LEVELS.includes(run.target) ? run.target : '?'); // de: Protokoll
  return `Schalter: ${what}, ${run.status === 'done' ? 'erfolgreich' : 'abgebrochen'}`; // de: Protokoll
}

/**
 * Vorläufige Anzeige nach Erfolg (`pending` = `{ kind, value, turnStarted }`): endet, sobald `session-state` den Wert
 * meldet (`effort` bzw. `model`; `modelId` wird nie verglichen) oder nach einer Runde (`ready` false, dann true).
 */
export function settlePending(pending, sessionState) {
  if (!pending) return null;
  if (!sessionState) return pending;
  const reported = pending.kind === 'effort' ? sessionState.effort : sessionState.model;
  if (reported === pending.value) return null;
  if (sessionState.ready === false) return pending.turnStarted ? pending : { ...pending, turnStarted: true };
  if (pending.turnStarted && sessionState.ready === true) return null;
  return pending;
}
