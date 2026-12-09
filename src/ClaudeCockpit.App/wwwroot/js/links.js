// links.js – Links im Terminal: wann ein Klick öffnet, welche Klartext-Links erkannt werden, Tooltip
// Stand: 2026-12-06

import { cockpitTexts } from './texts/cockpit.js';

/** Längstes Ziel, das der Tooltip ganz zeigt (wie HostTexts für Hinweise: 300 Zeichen). */
export const MAX_TOOLTIP_URI = 300;

/** Längster Pfadtext, den die Seite dem Host zur Prüfung gibt (WebMessageParser.MaxLinkChars). */
export const MAX_PATH_CANDIDATE = 1024;

/** Längste URL, die die Seite dem Host gibt. */
export const MAX_URI_CHARS = 32768;

/**
 * Kann die Seite diese URL an den Host geben (terminal-link-open)? Dieselbe Bedingung entscheidet, ob ein Strg+Klick im
 * Vollbild geschluckt wird: Ein Link, der nicht geöffnet werden kann, geht wie bisher an Claude.
 * @param {unknown} uri
 * @returns {boolean}
 */
export function canOpenUri(uri) {
  return typeof uri === 'string' && uri.length >= 1 && uri.length <= MAX_URI_CHARS;
}

/** Klartext-Links: http(s) und file:/// ohne Host (Muster des Web-Links-Addons, Schemata wie WT ohne ftp). */
export const WEB_LINK_PATTERN =
  /(?:(?:https?|HTTPS?):[/]{2}|(?:file|FILE):[/]{3}(?![/\\]))[^\s"'!*(){}|\\\^<>`]*[^\s"':,.!?{}|\\\^~\[\]`()<>]/;

/**
 * @param {MouseEvent} event Klick, den xterm.js an activate übergibt
 * @param {boolean} mouseTrackingActive Claude hat Mausmeldungen angefordert (term.modes.mouseTrackingMode ≠ 'none')
 * @param {boolean} [precedence] true: Das Cockpit bekommt Strg+Klick auf einen erkannten Link vor Claude,
 *        öffnet also auch im Mausmodus; false (Rückfall): im Mausmodus nur mit Umschalt
 * @returns {boolean} true = das Cockpit öffnet den Link
 */
export function shouldActivateLink(event, mouseTrackingActive, precedence = true) {
  if (!event || !event.ctrlKey) return false;
  if ((event.button ?? 0) !== 0) return false;
  return !mouseTrackingActive || !!event.shiftKey || precedence !== false;
}

/**
 * Tooltip beim Überfahren eines Links: Ziel (gekürzt) und Hinweis.
 * @param {string} uri Ziel
 * @param {string | null} [action] Hinweistext (linkActionText); fehlt er: „Strg+Klick öffnet den Link“; null: nur das Ziel
 */
export function linkTooltip(uri, action) {
  const hint = action === undefined ? cockpitTexts.links.opensLink : action;
  if (typeof uri !== 'string' || uri === '') return hint ?? '';
  const target = uri.length > MAX_TOOLTIP_URI ? `${uri.slice(0, MAX_TOOLTIP_URI - 1)}…` : uri;
  return hint ? `${target}\n${hint}` : target;
}

/**
 * Art eines Links nach seiner Adresse, soweit die Seite sie kennt: 'artifact' (Artefakt von https://claude.ai),
 * 'browser' (sonstiger http(s)-Link), 'file' (file:-Link; ob Markdown, Ordner oder Datei, weiß nur der Host) oder null.
 */
export function linkKindOfUri(uri) {
  if (typeof uri !== 'string') return null;
  if (/^https:\/\/claude\.ai\/(?:code\/)?artifact\//i.test(uri)) return 'artifact';
  if (/^https?:\/\//i.test(uri)) return 'browser';
  if (/^file:/i.test(uri)) return 'file';
  return null;
}

/**
 * Hinweistext zum Überfahren: „Strg+Klick öffnet die Vorschau“, „… in der Anzeige claude.ai“, „… im Browser“,
 * „… den Ordner im Explorer“, „… im Editor“ bzw. „… im Explorer“ (nach links.fileAction).
 * @param {'artifact' | 'browser' | 'markdown' | 'folder' | 'file'} kind
 * @param {{ artifactsInApp?: boolean, fileAction?: string, precedence?: boolean, fullscreen?: boolean }} [options]
 *        precedence false im Vollbild: „Strg+Umschalt+Klick“; fullscreen false nimmt auch das zurück
 */
export function linkActionText(kind, options = {}) {
  const { artifactsInApp = false, fileAction = 'editor', precedence = true, fullscreen = true } = options || {};
  const gesture = precedence === false && fullscreen !== false ? cockpitTexts.links.shiftClick : cockpitTexts.links.click;
  switch (kind) {
    case 'artifact': return artifactsInApp ? cockpitTexts.links.artifactInApp({ gesture }) : cockpitTexts.links.inBrowser({ gesture });
    case 'browser': return cockpitTexts.links.inBrowser({ gesture });
    case 'markdown': return cockpitTexts.links.preview({ gesture });
    case 'folder': return cockpitTexts.links.folder({ gesture });
    case 'file': return fileAction === 'explorer' ? cockpitTexts.links.inExplorer({ gesture }) : cockpitTexts.links.inEditor({ gesture });
    default: return cockpitTexts.links.link({ gesture });
  }
}

// ---- Pfade als Klartext

// Zeichen, die einen unquotierten Pfad begrenzen (außer Leerraum): Anführungszeichen, Backtick, Klammern, | , ; * ? = @ ^ !
// und \u0001 (ausgeblendete URLs und Anführungsbereiche).
const TOKEN = /[^\s"'`<>()[\]{}|,;*?=@^!\u0001]+/g;
const LINE_SUFFIX = /^(.+?)(:[0-9]{1,9}(?::[0-9]{1,9})?)$/;
const DRIVE_START = /^[A-Za-z]:[\\/]/;
// Name mit Endung ohne Trenner; Buchstaben und Ziffern jeder Schrift (Übersicht.md), die Endung nur ASCII.
const FILE_NAME = /^(?:[\p{L}\p{N}_$%+~#&-]+(?:\.[\p{L}\p{N}_$%+~#&-]+)*)?\.[A-Za-z][A-Za-z0-9]{0,9}$/u;
const BAD_IN_QUOTES = /[<>"|?*\u0001:]/; // der Laufwerksdoppelpunkt steht vorn und wird vorher abgeschnitten

/** Abschlusszeichen, die zum Satz gehören, nicht zum Pfad. */
function trimEnd(token) {
  let end = token.length;
  while (end > 0 && '.:!?'.includes(token[end - 1])) end--;
  return end;
}

function splitSuffix(text) {
  const m = LINE_SUFFIX.exec(text);
  return m && m[1].length > 1 ? m[1] : text;
}

/** Sieht dieser Text ohne Leerraum nach einem Pfad aus? (Wortgrenzen und Satzzeichen sind schon entfernt.) */
function looksLikePath(text) {
  if (text === '' || text.length > MAX_PATH_CANDIDATE) return false;
  const core = splitSuffix(text);
  if (DRIVE_START.test(core)) {
    const rest = core.slice(2);
    return rest.length >= 2 && !rest.includes(':') && !/^[\\/]{2}/.test(rest);
  }
  if (core.includes(':') || /^[\\/~]/.test(core)) return false;
  if (/[\\/]/.test(core)) {
    if (/^[\d\\/.]+$/.test(core)) return false; // 1/2, 24/7, 10.12/2024
    const segments = core.split(/[\\/]/);
    if (segments.length < 2) return false;
    for (let i = 0; i < segments.length - 1; i++) if (segments[i] === '') return false; // „a//b“
    return /[\p{L}\p{N}]/u.test(core);
  }
  return FILE_NAME.test(core) && !/^[A-Za-z]\.[A-Za-z]$/.test(core); // e.g, z.B
}

/** Pfad in Anführungszeichen oder Backticks: darf Leerzeichen haben, wenn er eindeutig nach Pfad aussieht. */
function looksLikeQuotedPath(content) {
  if (content === '' || content !== content.trim() || content.length > MAX_PATH_CANDIDATE) return false;
  if (!/\s/.test(content)) return looksLikePath(content);
  const core = splitSuffix(content);
  if (DRIVE_START.test(core)) return !BAD_IN_QUOTES.test(core.slice(2)) && core.length > 3;
  if (BAD_IN_QUOTES.test(core) || /^[\\/~]/.test(core) || !/[\\/]/.test(core)) return false;
  const last = core.split(/[\\/]/).pop();
  return /\.[A-Za-z][A-Za-z0-9]{0,9}$/.test(last);
}

/**
 * Pfade als Klartext in einer Zeile.
 * @param {string} text die (ggf. über Umbrüche verbundene) Zeile
 * @returns {Array<{ text: string, start: number, end: number }>} Kandidaten nach Lage; text ohne Anführungszeichen, mit
 *          einer Zeilenangabe :12 bzw. :12:5 am Ende; start/end Zeichenindizes in text (end ausgeschlossen)
 */
export function findPathCandidates(text) {
  if (typeof text !== 'string' || text === '') return [];
  // URLs und Adressen mit Schema sind nie Pfade: ausblenden (gleiche Länge, damit die Lage stimmt).
  const blank = match => '\u0001'.repeat(match.length);
  let work = text
    .replace(new RegExp(WEB_LINK_PATTERN.source, 'g'), blank)
    .replace(/[A-Za-z][A-Za-z0-9+.-]*:\/\/\S*/g, blank);
  const found = [];

  // Anführungszeichen und Backticks: der Inhalt als Ganzes (auch mit Leerzeichen).
  let i = 0;
  while (i < work.length) {
    const quote = work[i];
    if ((quote === '"' || quote === "'" || quote === '`')
        && (i === 0 || /[\s([{<=:,;\u0001]/.test(work[i - 1]))) {
      const close = work.indexOf(quote, i + 1);
      const after = close < 0 ? '' : work[close + 1] ?? '';
      if (close > i + 1 && !/[\r\n]/.test(work.slice(i + 1, close)) && !/[\p{L}\p{N}_]/u.test(after)
          && looksLikeQuotedPath(work.slice(i + 1, close))) {
        found.push({ text: work.slice(i + 1, close), start: i + 1, end: close });
        work = work.slice(0, i) + '\u0001'.repeat(close - i + 1) + work.slice(close + 1);
        i = close + 1;
        continue;
      }
    }
    i++;
  }

  // Übrige Wörter.
  for (const match of work.matchAll(TOKEN)) {
    const raw = match[0];
    const token = raw.slice(0, trimEnd(raw));
    // E-Mail-Adressen („a.b@c.de“) sind keine Pfade: Wörter unmittelbar vor oder hinter einem @ übergehen.
    if (work[match.index - 1] === '@' || work[match.index + raw.length] === '@') continue;
    if (looksLikePath(token)) found.push({ text: token, start: match.index, end: match.index + token.length });
  }
  return found.sort((a, b) => a.start - b.start);
}
