// page-entry.js – gemeinsames Einstiegsmodul der Seiten: Bridge über chrome.webview, Fehlerprotokoll, Farbschema,
//                 Empfänger „message“
// Zweck: Was jede Seite des Cockpits beim Laden gleich braucht, an einer Stelle. Zuerst nutzt es das Hauptfenster
//        (main.js), dann die Agentenseite; workflow-main.js hatte bis zu seinem Wegfall
//        eine eigene Kopie.
//   createPageEntry({ win, doc, onThemeApplied, texts }) → { bridge, byId, theme, setTheme, applyTheme, setTermScheme, termScheme, start, webview }
//   - bridge: createBridge (bridge.js), gesendet über win.chrome.webview.postMessage; ohne WebView ist das Senden
//     wirkungslos und wirft nicht. webview = win.chrome.webview oder null (Ablegen von Dateien braucht es selbst:
//     postMessageWithAdditionalObjects).
//   - Fehler der Seite (error, unhandledrejection am Fenster, Verstöße gegen die Content-Security-Policy am Dokument)
//     gehen sofort beim Anlegen als „log“ an den Host (installPageErrorLog, page-errors.js).
//   - Farbschema: theme() liefert die gemerkte Einstellung (wie sie kam, auch undefined; für das Menü „⚙“),
//     setTheme(setting) merkt sie und ruft applyTheme(). applyTheme() löst sie mit resolveTheme (theme.js) gegen
//     prefers-color-scheme auf und setzt data-theme am Wurzelelement nur bei Änderung; dann onThemeApplied(resolved)
//     (das Terminal frischt dort seine Farben auf). Ein Systemwechsel ruft applyTheme() und liest dabei matches neu.
//   - Schema des Terminals: setTermScheme(value) löst den Wert von
//     config.terminal.colorScheme mit resolveTermScheme (theme.js; fehlend oder unbekannt → werkbank) auf und setzt
//     data-term-scheme am Wurzelelement nur bei Änderung; danach onThemeApplied(data-theme, wie es gerade steht – vor dem
//     ersten applyTheme undefined), damit das Terminal seine Farben neu liest. tokens.css wählt danach die --term-*.
//     termScheme() liest das wirksame Schema (nur lesend; vor dem ersten setTermScheme der Standard werkbank) für den Haken im
//     Menü ⚙.
//   - start() meldet den Empfänger „message“ des WebView an (→ bridge.receive) bzw. warnt ohne WebView einmal über
//     win.console; nur der erste Aufruf wirkt. Die Seite ruft es nach allen bridge.on.
//   - byId(id) = doc.getElementById(id).
//   - data-window: „active“ oder „inactive“ am Wurzelelement, beim Anlegen aus
//     doc.hasFocus() (fehlt es: inactive), danach blur und focus des Fensters; die Stile des „läuft“-Pulsierens hängen daran.
//     blur zählt erst nach einem Takt und nur, wenn hasFocus() falsch ist (Fokus im Kind-iframe der Markdown-Vorschau lässt
//     das Fenster aktiv); liegt der Fokus in einem iframe, hört ein einmaliger blur-Hörer an dessen Fenster mit, bei „inactive“ ein einmaliger focus-Hörer für die Rückkehr. Gemerkt wird je Art das Dokument des
//     iframes, nicht seine WindowProxy; ein load-Hörer je iframe hängt nach jeder Navigation neu an.
//   - Sprache und Texte: Als Erstes, vor Bridge, Fehlerprotokoll, Farbschema und jedem Rückruf, setzt
//     createPageEntry document.documentElement.lang = uiLang() (locale.js) und ruft applyPageTexts(doc, texts): Elemente mit data-t="‹bereich›.‹pfad›"
//     (Textinhalt) und data-t-title / -aria-label / -placeholder / -alt (Attribut) bekommen den Text aus texts[‹bereich›] (Textmodule
//     texts/‹bereich›.de.js|.en.js über pickTexts). Fehlt der Schlüssel oder ist der Wert keine Zeichenkette, bleibt der deutsche Text
//     des Markups stehen; ohne querySelectorAll (Schein-DOM) geschieht nichts. Die Sprache selbst steht schon beim Laden fest: locale.js
//     liest die Query einmal beim Auswerten des Moduls, das jedes Textmodul einbindet.
// Stand: 2026-12-05

import { createBridge } from './bridge.js';
import { installPageErrorLog } from './page-errors.js';
import { resolveTermScheme, resolveTheme } from './theme.js';
import { uiLang } from './locale.js';

const MISSING_WEBVIEW = 'Claude Cockpit: chrome.webview fehlt – die Seite läuft nur im Cockpit.'; // de: Programmierfehler

const TEXT_ATTRIBUTES = [
  ['data-t', null], ['data-t-title', 'title'], ['data-t-aria-label', 'aria-label'],
  ['data-t-placeholder', 'placeholder'], ['data-t-alt', 'alt'],
];
const TEXT_SELECTOR = TEXT_ATTRIBUTES.map(([name]) => '[' + name + ']').join(',');

function lookupText(texts, key) {
  let node = texts;
  for (const part of String(key).split('.')) {
    if (node === null || typeof node !== 'object' || !Object.prototype.hasOwnProperty.call(node, part)) return undefined;
    node = node[part];
  }
  return typeof node === 'string' ? node : undefined;
}

/** Setzt die Texte der Seite aus data-t… (Schlüssel ‹bereich›.‹pfad›); Unbekanntes lässt den deutschen Text des Markups stehen. */
export function applyPageTexts(doc, texts) {
  if (!doc || typeof doc.querySelectorAll !== 'function' || !texts) return;
  for (const el of Array.from(doc.querySelectorAll(TEXT_SELECTOR))) {
    for (const [name, target] of TEXT_ATTRIBUTES) {
      const key = el.getAttribute(name);
      if (key === null || key === undefined) continue;
      const text = lookupText(texts, key);
      if (text === undefined) continue;
      if (target === null) el.textContent = text; else el.setAttribute(target, text);
    }
  }
}

/**
 * @param {{ win?: any, doc?: any, onThemeApplied?: ((resolved: 'dark' | 'light' | undefined) => void) | null, texts?: Record<string, any> }} [options]
 * @returns {{ bridge: ReturnType<typeof createBridge>, byId: (id: string) => any, theme: () => unknown,
 *            setTheme: (setting: unknown) => void, applyTheme: () => void, setTermScheme: (value: unknown) => void, termScheme: () => string,
 *            start: () => void, webview: any }}
 */
export function createPageEntry({ win = window, doc = document, onThemeApplied = null, texts = {} } = {}) {
  // Zuerst: Sprache und Texte der Seite, vor allem anderen.
  doc.documentElement.lang = uiLang();
  applyPageTexts(doc, texts);

  const webview = win.chrome?.webview ?? null;
  const bridge = createBridge(json => {
    if (webview) webview.postMessage(json);
  });

  installPageErrorLog(bridge, { win, doc });

  const root = doc.documentElement;
  const darkQuery = typeof win.matchMedia === 'function' ? win.matchMedia('(prefers-color-scheme: dark)') : null;
  let setting = 'system';

  function applyTheme() {
    const resolved = resolveTheme(setting, darkQuery ? darkQuery.matches : undefined);
    if (root.dataset.theme === resolved) return;
    root.dataset.theme = resolved;
    if (onThemeApplied) onThemeApplied(resolved);
  }

  function setTheme(value) {
    setting = value;
    applyTheme();
  }

  function setTermScheme(value) {
    const scheme = resolveTermScheme(value);
    if (root.dataset.termScheme === scheme) return;
    root.dataset.termScheme = scheme;
    if (onThemeApplied) onThemeApplied(root.dataset.theme);
  }

  if (darkQuery) darkQuery.addEventListener('change', () => applyTheme());

  // Fenster aktiv oder nicht: data-window am Wurzelelement; die Stile lassen „läuft“
  // nur unter :root[data-window="active"] pulsieren (eine Endlos-Animation kostet im Hintergrund dauerhaft CPU). Ohne hasFocus
  // (Schein-DOM) gilt „inactive“.
  function markWindow(active) {
    const value = active ? 'active' : 'inactive';
    if (root.dataset.window !== value) root.dataset.window = value;
  }
  const hasFocus = () => typeof doc.hasFocus === 'function' && doc.hasFocus() === true;
  const defer = fn => (typeof setTimeout === 'function' ? setTimeout(fn, 0) : fn());
  // Chromium feuert blur am Fenster auch, wenn der Fokus in ein Kind-iframe wechselt (Markdown-Vorschau, markdown-view.js), obwohl
  // document.hasFocus() wahr bleibt: bei blur nach einem Takt neu fragen. Liegt der Fokus im iframe und verliert dann das ganze
  // Fenster den Fokus, bekommt das Elternfenster kein weiteres blur – dafür hört ein einmaliger Hörer am Fenster des iframes mit
  // (kein Polling; ein fremder Ursprung wirft beim Zugriff und bleibt ohne Hörer). Kommt das Fenster mit Fokus im iframe zurück,
  // bekommt nur dessen Fenster ein focus: dafür hängt bei „inactive“ ein einmaliger focus-Hörer dort.
  // Navigation des iframes: Die Vorschau lädt ihren Rahmen
  // an Ort und Stelle neu (srcdoc); die WindowProxy bleibt dasselbe Objekt, das Fenster dahinter mit den Hörern nicht. Gemerkt
  // wird deshalb je Art das Dokument (contentDocument wechselt mit jeder Navigation), und ein load-Hörer je iframe-Element hängt
  // danach neu an.
  const watchedDoc = { blur: null, focus: null };
  const loadHooked = typeof WeakSet === 'function' ? new WeakSet() : null;
  const loadHookedList = []; // Rückfall ohne WeakSet
  function hookLoad(inner) {
    if (loadHooked ? loadHooked.has(inner) : loadHookedList.includes(inner)) return;
    if (typeof inner.addEventListener !== 'function') return;
    inner.addEventListener('load', () => {
      if (doc.activeElement === inner) watchFrame(root.dataset.window === 'active' ? 'blur' : 'focus');
    });
    if (loadHooked) loadHooked.add(inner); else loadHookedList.push(inner);
  }
  function watchFrame(type) {
    const inner = doc.activeElement;
    if (!inner || inner.tagName !== 'IFRAME') return;
    try {
      const frameWin = inner.contentWindow ?? null;
      const frameDoc = inner.contentDocument ?? null;
      if (!frameWin || !frameDoc) return;
      hookLoad(inner);
      if (watchedDoc[type] === frameDoc) return;
      frameWin.addEventListener(type, () => {
        if (watchedDoc[type] === frameDoc) watchedDoc[type] = null;
        if (type === 'blur') defer(sync); else sync();
      }, { once: true });
      watchedDoc[type] = frameDoc;
    } catch { /* fremder Ursprung: kein Hörer */ }
  }
  function sync() {
    const active = hasFocus();
    markWindow(active);
    watchFrame(active ? 'blur' : 'focus');
  }
  markWindow(hasFocus());
  win.addEventListener('blur', () => defer(sync));
  win.addEventListener('focus', () => markWindow(true));

  let started = false;
  function start() {
    if (started) return;
    started = true;
    if (webview) {
      webview.addEventListener('message', ev => bridge.receive(ev.data));
    } else {
      win.console?.warn(MISSING_WEBVIEW);
    }
  }

  return {
    bridge,
    byId: id => doc.getElementById(id),
    theme: () => setting,
    setTheme,
    applyTheme,
    setTermScheme,
    termScheme: () => root.dataset.termScheme ?? resolveTermScheme(undefined),
    start,
    webview,
  };
}
