// detail-markdown.js – Agententexte der Detailansicht als Markdown: Merkzettel, Färben im Takt, Linkziele
// Zweck: die Anbindung von markdown-dom.js an agent-detail.js (Schublade und Agentenfenster), damit die Detailansicht
//        selbst nur entscheidet, wo ein Text steht. Ein Text wird je Ansicht („history“, „terminal“) und Eintrag einmal
//        aufbereitet; Syntaxfarben kommen danach in Durchgängen mit Zeitbudget.
// Stand: 2026-12-06

import { MARKDOWN_TEXT_MAX, createCodeTargets, createMarkdownDom } from './markdown-dom.js';
import { resolveFromRoot, resolveRelative } from './file-kinds.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

/** Hinweis über einem Text, der zu lang zum Aufbereiten ist. */
export const TOO_LONG_NOTE = T.markdown.tooLong;

/** Zeitbudget eines Färbe-Durchgangs in ms. */
export const COLOR_BUDGET_MS = 50;

/** So viele Einträge hält der Merkzettel je Ansicht, die zuletzt benutzten. */
export const MEMO_LIMIT = 500;

/** Protokolltext je Ort eines Fehlers in markdown-dom.js; ein unbekannter Ort gilt wie „render“. */
const ERROR_TEXTS = new Map([
  ['title', type => `Titel eines Text-Schritts roh gezeigt: Fehler beim Aufbereiten (${type}).`], // de: Protokoll
  ['color', type => `Codeblock ohne Syntaxfarben gezeigt: Fehler beim Färben (${type}).`], // de: Protokoll
]);
const renderErrorText = type => `Agententext als Rohtext gezeigt: Fehler beim Aufbereiten (${type}).`; // de: Protokoll

const DRIVE = /^[A-Za-z]:[\\/]/;

/**
 * Pfad zum Öffnen für das Ziel eines Datei-Links aus einem Agententext: ein Ziel mit Laufwerk gilt für sich, alles
 * andere relativ zum Arbeitsordner der Sitzung (auch „/docs/a.md“ als Wurzel-Link). null = nicht auflösbar.
 * @param {string} target Ziel aus onLink (entschlüsselt, ohne ?… und #…)
 * @param {string | null} root Arbeitsordner der Sitzung (absolut mit Laufwerk)
 */
export function linkPath(target, root) {
  if (typeof target !== 'string' || target === '') return null;
  if (DRIVE.test(target)) return resolveRelative('', target);
  return resolveFromRoot(root, target);
}

/**
 * Instanz von markdown-dom.js für die Detailansicht beider Seiten.
 * Fehlt markdown-it oder scheitert der Aufbau: null und eine Zeile über log. Ein Fehler beim
 * Aufbereiten eines Eintrags wird eine Zeile mit dem Typ, nie mit Inhalten.
 * @param {Function | null | undefined} markdownit Fabrik von markdown-it (window.markdownit)
 * @param {{ prism?: object | null, onLink?: Function, log?: (text: string) => void }} [options]
 * @returns {object | null}
 */
export function createDetailMarkdownDom(markdownit, { prism = null, onLink, log, webSchemes = null } = {}) {
  const warn = text => {
    if (typeof log === 'function') log(text);
  };
  if (typeof markdownit !== 'function') {
    warn('markdown-it fehlt – Agententexte der Detailansicht als Text.'); // de: Protokoll
    return null;
  }
  try {
    return createMarkdownDom(markdownit, {
      prism: prism ?? null,
      onLink,
      webSchemes,
      onError: (type, where) => warn((ERROR_TEXTS.get(where) ?? renderErrorText)(type)),
    });
  } catch (err) {
    warn(`Markdown der Detailansicht ließ sich nicht einrichten (${err && err.name ? err.name : typeof err}) – Agententexte als Text.`); // de: Protokoll
    return null;
  }
}

/**
 * @param {{ markdown?: object | null, schedule?: (fn: () => void) => void, scope: () => Node | null }} options
 */
export function createDetailMarkdown({ markdown = null, schedule = fn => setTimeout(fn, 0), scope } = {}) {
  let enabled = true;
  // Ansicht → (Schlüssel als Text → { text, codes, links, node, tooLong, raw }); die Reihenfolge einer Map ist die der
  // Benutzung (ein Treffer wird neu eingefügt), der erste Eintrag also der am längsten nicht benutzte.
  const views = new Map();
  const rendered = new WeakSet(); // Knoten aus prepare mit ungefärbten Codeblöcken: nur ihr Einhängen plant einen Durchgang
  let targets = { list: null, of: null }; // createCodeTargets der zuletzt gesehenen Dateiliste (eine Abbildung je Liste)
  let generation = 0;
  let queued = false;
  let dirty = false;

  const active = () => markdown !== null && enabled;

  /** Ziele der Dateiangaben in Code für list; dieselbe Liste (detail.files einer Version) baut einmal. */
  function targetsOf(list) {
    if (targets.list !== list) targets = { list, of: createCodeTargets(list) };
    return targets.of;
  }

  function setEnabled(on) {
    const next = on !== false;
    if (next === enabled) return false;
    enabled = next;
    views.clear();
    return true;
  }

  /** Eintrag des Merkzettels für einen Text; null, wenn die Aufbereitung aus ist. */
  function prepare(view, key, text, files, wrap = null) {
    if (!active()) return null;
    const source = typeof text === 'string' ? text : '';
    const list = Array.isArray(files) ? files : [];
    const slot = String(key);
    let slots = views.get(view);
    if (!slots) {
      slots = new Map();
      views.set(view, slots);
    }
    const hit = slots.get(slot);
    if (hit && hit.text === source && (hit.codes.length === 0 || targetsOf(list)(hit.codes) === hit.links)) {
      slots.delete(slot); // zuletzt benutzt: ans Ende
      slots.set(slot, hit);
      return hit;
    }
    const codes = [];
    const root = markdown.render(source, { files: list, codes });
    const node = root && typeof wrap === 'function' ? wrap(root) : root;
    if (node && typeof node.querySelector === 'function' && node.querySelector('pre.md-code--pending')) rendered.add(node);
    const kept = root ? codes : []; // Rohtext hängt nicht von den Dateien ab
    const entry = {
      text: source, codes: kept, links: kept.length > 0 ? targetsOf(list)(kept) : '', node: node ?? null,
      tooLong: !root && source.length > MARKDOWN_TEXT_MAX, raw: null,
    };
    slots.delete(slot);
    slots.set(slot, entry);
    while (slots.size > MEMO_LIMIT) slots.delete(slots.keys().next().value);
    return entry;
  }

  /** Titel eines Text-Schritts ohne Markdown-Zeichen; null, wenn die Aufbereitung aus ist. */
  function title(text) {
    return active() ? markdown.plainTitle(typeof text === 'string' ? text : '') : null;
  }

  /** Kinder nur ersetzen, wenn sie nicht schon genau diese sind; danach einen Färbe-Durchgang vormerken. */
  function attach(container, nodes) {
    const list = nodes.filter(node => node !== null && node !== undefined);
    const current = container.childNodes;
    if (current.length === list.length && list.every((node, index) => current[index] === node)) return;
    container.replaceChildren(...list);
    if (active() && list.some(node => rendered.has(node))) dirty = true;
  }

  function reset() {
    views.clear();
    targets = { list: null, of: null };
    generation++;
    queued = false;
    dirty = false;
  }

  function flush() {
    if (!active() || !dirty || queued) return;
    queued = true;
    const mine = generation;
    schedule(() => {
      if (mine !== generation) return; // anderer Agent oder geschlossen: der Durchgang endet ohne Wirkung
      queued = false;
      dirty = false;
      if (!active()) return;
      let more = false;
      try {
        more = markdown.colorPending(scope ? scope() : null, COLOR_BUDGET_MS) === true;
      } catch {
        more = false; // kein Takt ohne Ende
      }
      if (more) {
        dirty = true;
        flush();
      }
    });
  }

  return { active, setEnabled, prepare, title, attach, reset, flush };
}
