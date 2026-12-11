// voice-button.js – Regeln des Diktat-Knopfs „🎤“ für Claudes eigenes Diktat
// Zweck: reine Logik ohne DOM und Uhr (die Zeit kommt als Parameter in Millisekunden): Modus, Takt der Leertasten,
//        Erkennung von Claudes Diktat auf dem Bildschirm, Abbruch, wenn Claudes Diktat aus ist, Aufräumen der eigenen
//        Leerzeichen, Sperre und Tasten zum Einschalten. Zeichnen und Senden macht die Seite.
// Stand: 2026-12-10
import {
  KEYS, SWITCH_TICK_MS, SWITCH_TIMEOUTS, foreignDialog, readPrompt, readSuggestions, rowText, switchLock, textKeys,
} from './picker-sequence.js';
import { voiceTexts } from './texts/voice.js';

/** Betriebsarten des Knopfs: Halten (Standard) oder Klick an, Klick aus. */
export const VOICE_MODES = Object.freeze(['hold', 'toggle']);

/** Unbekannte Werte werden zu 'hold'. */
export function normalizeMode(value) {
  return value === 'toggle' ? 'toggle' : 'hold';
}

/** Takt der Leertasten in Millisekunden. */
export const FIRST_REPEAT_MS = 0;
export const REPEAT_MS = 33;

/**
 * So lange wartet der Knopf auf ein Zeichen von Claudes Diktat, bevor er es für aus hält. Gemessen mit dem Takt 0/33: „keep holding…“ nach höchstens ≈ 190 ms, Aufnahme nach höchstens ≈ 490 ms – der Wert lässt gut dreifachen
 * Spielraum für einen belasteten Rechner; bei Diktat aus kostet er 46 Leerzeichen, die der Knopf wieder entfernt.
 */
export const DETECT_MS = 1500;

/** Leertaste in der Form der Tasten aus picker-sequence.js. */
export const SPACE_KEY = Object.freeze({ key: ' ', code: 'Space', keyCode: 32 });

/** Befehl zum Einschalten und seine Tasten – ohne Enter. */
export const ENABLE_COMMAND = '/voice hold';
export const ENABLE_TEXT_KEYS = Object.freeze([...textKeys('/voice'), SPACE_KEY, ...textKeys('hold')]);
/** Takt und Zeitgrenze des Echos beim Einschalten, wie beim Schalter (SWITCH_TICK_MS, SWITCH_TIMEOUTS.echoMs). */
export const ENABLE_TICK_MS = SWITCH_TICK_MS;
export const ENABLE_ECHO_MS = SWITCH_TIMEOUTS.echoMs;
/** Gründe eines Abbruchs beim Einschalten (mit Punkt, Sprache der Seite); eine Sperre bringt ihren eigenen Grund mit. */
export const ENABLE_REASONS = voiceTexts.enableReasons;
const ENABLE_LENGTH = Array.from(ENABLE_COMMAND).length;
const ENABLE_MARKED = '/voice';

/** Texte der Oberfläche (Sprache der Seite, texts/voice.*.js). */
export const VOICE_TEXTS = voiceTexts.ui;

// ---- Claudes Bildschirm ----

const WARMING = /(?:^|·\s*)keep holding…$/;
const validScreen = screen => !!screen && Array.isArray(screen.rows);
const isRuleText = text => { const t = text.replace(/\s+/g, ''); return t.length >= 10 && /^─+$/.test(t); };

/**
 * Zeigt Claude sein Diktat? → 'warming' („keep holding…“ am Ende einer Zeile unter der Eingabebox), 'listening'
 * („listening…“) oder 'transcribing' („Transcribing…“), beide allein in der Zeile direkt über der Eingabebox, oder
 * 'none'. Jeder Wert außer 'none' heißt: Diktat an. Gesucht wird nur an diesen Orten, nie in der Box
 * und nie weiter oben in Claudes Ausgabe; ohne Bildschirm oder Eingabezeile 'none'.
 */
export function voiceFooter(screen) {
  if (!validScreen(screen)) return 'none';
  const prompt = readPrompt(screen);
  if (!prompt.found) return 'none';
  const above = prompt.boxTop >= 1 ? rowText(screen.rows[prompt.boxTop - 1]).trim() : '';
  if (above === 'listening…') return 'listening';
  if (above === 'Transcribing…') return 'transcribing';
  let lower = -1;
  for (let r = prompt.row + 1; r < screen.rows.length; r++) {
    if (isRuleText(rowText(screen.rows[r]))) { lower = r; break; }
  }
  if (lower < 0) return 'none';
  for (let r = lower + 1; r < screen.rows.length; r++) {
    if (WARMING.test(rowText(screen.rows[r]).trim())) return 'warming';
  }
  return 'none';
}

// ---- Sperre ----

/**
 * Grund, warum der Knopf gerade nicht starten darf (deutsch), oder `null` = frei. Gründe und Texte wie `switchLock`;
 * getippter Text sperrt nicht. `footer` = voiceFooter des Bildschirms: Zeigt Claude sein Diktat noch (etwa „Transcribing…“
 * kurz nach dem Loslassen), sperrt der Knopf.
 */
export function voiceLock({ sessionState, prompt, claudeRunning, switchRunning, sessionSwitchRunning, overlayOpen, footer }) {
  if (switchRunning) return voiceTexts.lock.switchRunning;
  if (sessionSwitchRunning) return voiceTexts.lock.sessionSwitchRunning; // Sitzungswechsel tippt
  const base = switchLock({
    sessionState, prompt: prompt && prompt.found ? { ...prompt, typed: '' } : prompt, claudeRunning, running: false,
  });
  if (base) return base;
  if (overlayOpen) return voiceTexts.lock.overlayOpen;
  if (footer && footer !== 'none') return voiceTexts.lock.dictationRunning;
  return null;
}

/** Einschalten (`/voice hold`) nur bei leerer Eingabezeile und ohne Sperre. */
export function canEnable({ prompt, lock }) {
  return !lock && !!prompt && prompt.found === true && prompt.typed === '';
}

/**
 * Steht Claudes Cursor direkt nach der Eingabemarke?
 * Erst dann ist die Eingabezeile wirklich leer – readPrompt().typed schneidet Leerzeichen ab. Ohne Bildschirm,
 * Cursor oder Eingabezeile false.
 */
export function cursorAtPromptStart(screen) {
  if (!validScreen(screen) || !screen.cursor) return false;
  const prompt = readPrompt(screen);
  if (!prompt.found) return false;
  const row = screen.rows[prompt.row];
  const { x, y } = screen.cursor;
  return !!row && y === prompt.row && x === row.cells.indexOf('❯') + 2;
}

// ---- Einschalten ----

const cursorOf = screen => {
  const c = screen && screen.cursor;
  return c && Number.isInteger(c.x) && Number.isInteger(c.y) ? { x: c.x, y: c.y } : null;
};

/**
 * Beginn von „Diktat einschalten“ zur Zeit `nowMs` mit dem Bildschirm, auf dem die Eingabezeile leer war (canEnable und
 * cursorAtPromptStart prüft der Aufrufer): merkt den Cursor (`start`, `null` ohne Cursor – dann nie Enter). Danach tippt die
 * Seite ENABLE_TEXT_KEYS.
 */
export function startEnable(screen, nowMs) {
  return { startedAt: nowMs, start: cursorOf(screen), echo: null };
}

// Steht genau der eigene Befehl an der eigenen Stelle? Cursor auf der Zeile des Starts genau ENABLE_LENGTH Spalten weiter,
// dazwischen genau ENABLE_COMMAND (nicht gedimmt), rechts davon nur leere oder gedimmte Zellen, und Claudes Eingabezeile
// trägt genau diesen Text (keine weitere Zeile in der Box).
function enableEchoed(run, screen) {
  if (!run || !run.start || !validScreen(screen) || !screen.cursor) return false;
  const { x, y } = screen.cursor;
  if (y !== run.start.y || x - run.start.x !== ENABLE_LENGTH) return false;
  const row = screen.rows[y];
  if (!row || x > row.cells.length) return false;
  const dim = k => !!(row.dim && row.dim[k]);
  if (row.cells.slice(run.start.x, x).join('') !== ENABLE_COMMAND) return false;
  for (let k = run.start.x; k < x; k++) if (dim(k)) return false;
  for (let k = x; k < row.cells.length; k++) if (row.cells[k] !== ' ' && row.cells[k] !== '' && !dim(k)) return false;
  const prompt = readPrompt(screen);
  return prompt.found && prompt.row === y && prompt.typed === ENABLE_COMMAND;
}

const backspaces = n => Array.from({ length: n }, () => KEYS.BACKSPACE);
const enableEnd = (run, why, reason, keys = []) => ({ run, keys, done: 'aborted', why, reason });

/**
 * Ein Schritt nach dem Tippen von ENABLE_TEXT_KEYS. `lock` = Sperre aus session-state oder dem Schalter (Text) oder `null`.
 * → `{ run, keys, done, why, reason }`; `done` null = weiter lesen, 'sent' = `keys` ist Enter, 'aborted' = Schluss ohne Enter
 * (`why` 'lock' | 'foreign' | 'suggestion' | 'echo', `reason` deutsch; `keys` sind dann höchstens die Rücktasten für den
 * eigenen Text, nur wenn er genau so dasteht – bei Sperre und Dialog nie eine Taste).
 */
export function stepEnable(run, screen, nowMs, lock) {
  if (lock) return enableEnd(run, 'lock', lock);
  if (validScreen(screen) && foreignDialog(screen)) return enableEnd(run, 'foreign', ENABLE_REASONS.foreign);
  const exact = enableEchoed(run, screen);
  if (exact) {
    const list = readSuggestions(screen, readPrompt(screen).boxTop);
    const view = list === null ? 'keine Liste' : 'Liste ' + list.selected; // de: Programmierfehler (nur Vergleichsschlüssel, nie angezeigt)
    if (run.echo && run.echo.view === view && nowMs - run.echo.at >= ENABLE_TICK_MS) {
      if (list && list.selected !== ENABLE_MARKED) {
        return enableEnd(run, 'suggestion', ENABLE_REASONS.suggestion, backspaces(ENABLE_LENGTH));
      }
      return { run: { ...run, echo: null }, keys: [KEYS.ENTER], done: 'sent', why: null, reason: null };
    }
    if (!run.echo || run.echo.view !== view) run = { ...run, echo: { view, at: nowMs } };
  } else if (run.echo) {
    run = { ...run, echo: null };
  }
  if (nowMs - run.startedAt < ENABLE_ECHO_MS) return { run, keys: [], done: null, why: null, reason: null };
  return enableEnd(run, 'echo', ENABLE_REASONS.echo, exact ? backspaces(ENABLE_LENGTH) : []);
}

// ---- Aufnahme ----

/**
 * Beginn einer Aufnahme zur Zeit `nowMs`; es wurde noch keine Taste gesendet. `screen` = Bildschirm beim Start: Daraus
 * merkt sich die Aufnahme die Cursorposition (`start`, `null` ohne Cursor), gegen die cleanupKeys prüft.
 */
export function startRecording(mode, nowMs, screen) {
  const c = screen && screen.cursor;
  const start = c && Number.isInteger(c.x) && Number.isInteger(c.y) ? { x: c.x, y: c.y } : null;
  return { mode: normalizeMode(mode), startedAt: nowMs, sent: 0, on: false, stopped: false, start };
}

// Zahl der Tasten, die bis `elapsed` fällig sind: die erste sofort, die erste Wiederholung nach der Verzögerung
// (mindestens REPEAT_MS), danach je REPEAT_MS.
function dueKeys(elapsed) {
  if (elapsed < 0) return 0;
  const first = Math.max(FIRST_REPEAT_MS, REPEAT_MS);
  return elapsed < first ? 1 : 2 + Math.floor((elapsed - first) / REPEAT_MS);
}

/**
 * Ein Takt: wie viele Leertasten jetzt zu senden sind. Sieht der Bildschirm Claudes Diktat, gilt es als an; bleibt das
 * bis DETECT_MS aus, ist `stop` = 'off' (keine Taste mehr, auch danach). → `{ rec, keys, stop }`
 */
export function tickRecording(rec, screen, nowMs) {
  if (rec.stopped) return { rec, keys: 0, stop: 'off' };
  const on = rec.on || voiceFooter(screen) !== 'none';
  const elapsed = nowMs - rec.startedAt;
  if (!on && elapsed >= DETECT_MS) return { rec: { ...rec, on, stopped: true }, keys: 0, stop: 'off' };
  const keys = Math.max(0, dueKeys(elapsed) - rec.sent);
  return { rec: { ...rec, on, sent: rec.sent + keys }, keys, stop: null };
}

/**
 * Zahl der Rücktasten, die die eigenen Leerzeichen entfernen: genau `rec.sent`, wenn der Cursor jetzt auf derselben
 * Zeile wie beim Start genau um `sent` Spalten weiter rechts steht und alle Zellen dazwischen Leerzeichen sind
 * (U+0020) und rechts vom Cursor nichts steht; sonst 0 (die Leerzeichen bleiben stehen, das ist sicher). Ohne Cursor
 * oder Startposition immer 0. Nie Text des Nutzers: nur der Weg des Cursors zählt, nicht leere Zellen am Zeilenende.
 */
export function cleanupKeys(rec, screen) {
  const sent = rec ? rec.sent : 0;
  if (!(sent > 0) || !rec.start || !validScreen(screen) || !screen.cursor) return 0;
  const { x, y } = screen.cursor;
  if (y !== rec.start.y || x - rec.start.x !== sent) return 0;
  const row = screen.rows[y];
  if (!row) return 0;
  const cells = row.cells;
  if (x > cells.length) return 0;
  for (let k = rec.start.x; k < x; k++) if (cells[k] !== ' ') return 0;
  for (let k = x; k < cells.length; k++) if (cells[k] !== ' ' && cells[k] !== '') return 0;
  return sent;
}
