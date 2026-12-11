// terminal.js – das Hauptterminal: xterm.js 6.0.0 mit Addons, verbunden mit der Bridge
// Zweck: createTerminal(container, config, bridge, osBuild, getKeymap) → { term, focus(), reset(), applyConfig(config),
//        pasteText(text), pasteFromHost(message), … }. terminalOptions,
//        stepFontSize, wantsWebgl, fitAllowed, createFitScheduler, rendererAction, createInputSender, userInputKind und
//        searchCacheInvalidator sind rein und testbar; die Entscheidungen zu Zwischenablage, Links und OSC liegen rein
//        in clipboard-keys.js, links.js und osc.js.
// Stand: 2026-12-11

import { MAIN_TERM } from './bridge.js';
import { xtermThemeFromTokens, searchDecorationsFromTokens, activeMatchColorsFromTokens } from './theme.js';
import { createSearchSession, releasesPointer } from './search-session.js';
import { installDecorationListFix } from './decoration-list-fix.js';
import { encodeKey } from './win32-input.js';
import { encodeKitty, kittyAltVSequence } from './kitty-input.js';
import { createKeyModes, privateModesOf } from './key-modes.js';
import { requestLayoutMap } from './layout-map.js';
import { createKeyPipeline, toKeyEventHandler, encodeTyped, encodeHeldKey, syntheticKeyEvent } from './key-pipeline.js';
import { readScreenRows } from './picker-sequence.js';
import {
  clipboardAction, rightClickAction, singleLineSelection, filterPasteText, hostPasteAction, imagePasteSequence,
  emptyPasteSequence,
} from './clipboard-keys.js';
import { parseOsc9, parseOsc777, parseOsc52, OSC7501_REPLY, isOsc7501Query, osc7501Action } from './osc.js';
import {
  shouldActivateLink, linkTooltip, linkActionText, linkKindOfUri, WEB_LINK_PATTERN, canOpenUri,
} from './links.js';
import { createLinkChecker, createPathLinkProvider } from './path-links.js';
import { installLinkRefresh } from './link-refresh.js';
import { createSurrogateJoiner } from './surrogate-joiner.js';
import { createFocusReportFilter } from './focus-report-filter.js';
import { windowKeyAction } from './cockpit-keys.js';
import { installMouseReportFilter } from './mouse-report-filter.js';

/**
 * Sendefunktion für term.onData: jede Eingabe als „input“ an das Hauptterminal, Fokusmeldungen geglättet, Ersatzpaare vollständig.
 * @param {{ send: (type: string, fields: object) => void }} bridge
 * @param {{ schedule?: (fn: () => void, ms: number) => unknown, cancel?: (id: unknown) => void }} [timers] Standard
 *        setTimeout/clearTimeout
 * @returns {((data: string) => void) & { flush: () => void }} flush schickt ein wartendes ESC [ O sofort
 */
export function createInputSender(bridge, timers) {
  return createFocusReportFilter(createSurrogateJoiner(data => bridge.send('input', { term: MAIN_TERM, data })), timers);
}

// Mausmeldungen von xterm.js 6.0.0: SGR und SGR-Pixel `ESC [ < Knopf ; x ; y (M|m)`, Standardformat `ESC [ M` und drei
// Zeichen (Werte + 32; kommt über onBinary). Knopf: Bit 32 = Bewegung, Bits 0–1 = 3 → keine Taste gedrückt, Bits 4/8/16
// = Umschalt/Alt/Strg, Bit 64 = Rad.
const MOUSE_SGR = /^\x1b\[<(\d+);\d+;\d+[Mm]$/;
const MOUSE_DEFAULT = /^\x1b\[M[\s\S]{3}$/;
const MOUSE_MODIFIERS = 4 | 8 | 16;
const MOUSE_MOVE_WITHOUT_BUTTON = 32 | 3;
// Antworten des Terminals auf Claudes Abfragen und Fokusmeldungen `ESC[I`/`ESC[O` (DECSET 1004; xterm.js
// meldet den Fokus bei jedem CSI ? 1004 h von selbst). Getippte Tasten haben diese Formen nie:
// win32-input-mode endet auf `_`, Kitty auf `u` ohne `?`, `~` oder einen Buchstaben A–F, H, P, Q, S, Z; Einfügen ist
// ohne Steuerzeichen.
const TERMINAL_REPLIES = [
  /^\x1b\[[IO]$/,
  /^\x1b\[[?>][\d;]*c$/,
  /^\x1b\[\d+n$/,
  /^\x1b\[\??\d+;\d+R$/,
  /^\x1b\[\??\d+;\d+\$y$/,
  /^\x1b\[\d+(?:;\d+)*t$/,
  /^\x1b\][\s\S]*(?:\x07|\x1b\\)$/,
  /^\x1bP[\s\S]*\x1b\\$/,
  /^\x1b\[\?\d+u$/,
];

/**
 * Art der Daten, die an Claude gehen, für onUserInput. Gemeldet wird am
 * gemeinsamen Punkt onData/onBinary, also auch Text ohne keydown (Emoji-Feld, IME, Spracheingabe), Einfügen und die
 * Pfeiltasten, die xterm.js im Alternativbildschirm ohne Mausmeldungen aus dem Mausrad macht.
 * @param {string} data Daten aus term.onData bzw. term.onBinary
 * @param {'synthetic' | 'reply' | 'paste' | null} [origin] Herkunft, die das Cockpit selbst kennt: 'synthetic' =
 *        sendKeys, 'reply' = eigene Antwort auf Claudes Abfrage, 'paste' = Einfügen über den Host; sonst null
 * @returns {'key' | 'mouse' | 'paste' | null} null = keine Eingabe des Nutzers: künstliche Tasten, eigene Antwort,
 *          reine Mausbewegung ohne gedrückte Taste, Antworten des Terminals, Fokusmeldungen; 'mouse' = Mausklick,
 *          Ziehen, Rad mit Mausmeldungen; 'key' = alles andere (Tasten, Text, Rad-Pfeile)
 */
export function userInputKind(data, origin = null) {
  if (typeof data !== 'string' || data === '' || origin === 'synthetic' || origin === 'reply') return null;
  if (origin === 'paste') return 'paste';
  const sgr = MOUSE_SGR.exec(data);
  const button = sgr ? Number(sgr[1]) : MOUSE_DEFAULT.test(data) ? data.charCodeAt(3) - 32 : null;
  if (button !== null) return (button & ~MOUSE_MODIFIERS) === MOUSE_MOVE_WITHOUT_BUTTON ? null : 'mouse';
  return TERMINAL_REPLIES.some(reply => reply.test(data)) ? null : 'key';
}

export const FONT_SIZE_MIN = 6;
export const FONT_SIZE_MAX = 72;
/** Anpassung der Terminalgröße nach so viel Ruhe (createFitScheduler). */
export const RESIZE_QUIET_MS = 50;
/** Zwei Anpassungen nie näher als so viele ms; beim Dauerziehen spätestens nach so vielen ms (createFitScheduler). */
export const RESIZE_MIN_INTERVAL_MS = 100;

/** Strg+Klick auf einen erkannten Link geht im Vollbild an das Cockpit. */
const LINK_PRECEDENCE = true;

const DEFAULT_FONT_FAMILY = 'Cascadia Mono, Cascadia Code, Consolas, monospace';
const DEFAULT_FONT_SIZE = 14;
const DEFAULT_SCROLLBACK = 10000;

/** Optionen für new Terminal(…) aus config.terminal, OS-Build und Farben (ITheme). */
export function terminalOptions(config, osBuild, theme) {
  const c = config || {};
  return {
    allowProposedApi: true,
    windowsPty: { backend: 'conpty', buildNumber: osBuild },
    scrollback: Number.isInteger(c.scrollback) ? c.scrollback : DEFAULT_SCROLLBACK,
    fontFamily: typeof c.fontFamily === 'string' && c.fontFamily ? c.fontFamily : DEFAULT_FONT_FAMILY,
    fontSize: Number.isInteger(c.fontSize) ? c.fontSize : DEFAULT_FONT_SIZE,
    theme,
  };
}

/** Nächste Schriftgröße für ein Mausrad-Ereignis: nach oben größer, nach unten kleiner, Grenzen 6–72. */
export function stepFontSize(size, deltaY) {
  const step = deltaY < 0 ? 1 : deltaY > 0 ? -1 : 0;
  return Math.min(FONT_SIZE_MAX, Math.max(FONT_SIZE_MIN, size + step));
}

/** deltaY einer Mausrad-Rastung in Chromium unter Windows (Pixel-Modus). */
export const WHEEL_NOTCH = 100;

/**
 * Strg+Mausrad: Rastungen erkennen. Ein Mausrad meldet je Rastung |deltaY| ≥ 50 (Chromium unter
 * Windows 100; auch zusammengefasste Rastungen) → genau eine Stufe je Ereignis, unabhängig von der Skalierung.
 * Präzisions-Touchpads und die Zwei-Finger-Geste melden viele kleine Werte: Sie werden gesammelt, eine Stufe je 100;
 * ein Richtungswechsel verwirft das Gesammelte. Zeilen- und Seitenmodus (deltaMode 1/2): eine Stufe je Ereignis.
 * @param {number} rest bisher gesammelt (aus dem letzten Aufruf)
 * @param {number} deltaY WheelEvent.deltaY (negativ = nach oben)
 * @param {number} deltaMode WheelEvent.deltaMode
 * @returns {{ step: -1 | 0 | 1, rest: number }} step +1 = Schrift größer (wie WT: Rad nach oben vergrößert)
 */
export function wheelZoomStep(rest, deltaY, deltaMode) {
  const previous = Number.isFinite(rest) ? rest : 0;
  if (!Number.isFinite(deltaY) || deltaY === 0) return { step: 0, rest: previous };
  const step = deltaY < 0 ? 1 : -1;
  if (deltaMode === 1 || deltaMode === 2 || Math.abs(deltaY) >= WHEEL_NOTCH / 2) return { step, rest: 0 };
  const sum = Math.sign(previous) === Math.sign(deltaY) ? previous + deltaY : deltaY;
  return Math.abs(sum) >= WHEEL_NOTCH ? { step, rest: 0 } : { step: 0, rest: sum };
}

/**
 * Verwerfen des Zeilen-Caches des Search-Addons für search-session.js (options.invalidateSearchCache, F14 (h)):
 * addon-search 0.16.0 verwirft seinen Cache nur bei Zeilenvorschub, Cursorbewegung, Größenänderung oder 15 s nach der
 * letzten Suche – nicht, wenn Claude im Vollbildmodus an Ort und Stelle neu zeichnet. _lineCache (MutableDisposable,
 * nach activate mit der SearchLineCache, aus der auch die Engine liest; value ist nach der Freigabe undefined) und
 * _destroyLinesCache sind Interna (Kanarienvögel: SearchLineCacheTests, DecorationListFixTests). Erst nach
 * term.loadAddon aufrufen.
 * @param {object} searchAddon SearchAddon.SearchAddon
 * @returns {(() => void) | null} null, wenn die Interna fehlen (dann bleibt es beim Verhalten des Addons)
 */
export function searchCacheInvalidator(searchAddon) {
  const holder = searchAddon ? searchAddon._lineCache : undefined;
  const cache = holder ? holder.value : undefined;
  if (!cache || typeof cache._destroyLinesCache !== 'function') return null;
  return () => holder.value?._destroyLinesCache();
}

/** WebGL außer bei renderer = "dom". */
export function wantsWebgl(config) {
  return !config || config.renderer !== 'dom';
}

/** Untergrenzen des Fit-Addons 0.11 (MINIMUM_COLS, MINIMUM_ROWS): kleiner meldet es nie. */
const FIT_MINIMUM_COLS = 2;
const FIT_MINIMUM_ROWS = 1;

/**
 * Zeitpunkt der Anpassung an die Containergröße: wie bisher nach
 * quietMs Ruhe (eine einzelne Änderung, z. B. die Seitenleiste), beim Dauerziehen aber spätestens minIntervalMs nach der
 * ersten offenen Meldung, und zwei Anpassungen nie näher als minIntervalMs. run liest die Größe erst beim Aufruf; die
 * letzte Meldung führt immer zu einer Anpassung danach.
 * Warum so: Rein nachlaufend entprellt passte sich das Terminal beim Ziehen erst nach dem Loslassen an (es zog so lange
 * nach, wie gezogen wurde). Eine reine Drosselung auf 50 ms folgte dem Ziehen, zeigte aber verschobene Bilder: Claude
 * braucht beim Ziehen 20–50 ms fürs Neuzeichnen, und das Neuzeichnen für die vorige Breite kam dann erst nach der
 * nächsten, schmaleren Anpassung an und brach um. Mit 100 ms Abstand trat das in der Messung nicht auf.
 * @param {() => void} run Anpassung (fitNow)
 * @param {{ now: () => number, schedule: (fn: () => void, ms: number) => unknown, cancel: (id: unknown) => void,
 *           quietMs?: number, minIntervalMs?: number }} deps
 * @returns {() => void} Meldung „Größe hat sich geändert“
 */
export function createFitScheduler(run, {
  now, schedule, cancel, quietMs = RESIZE_QUIET_MS, minIntervalMs = RESIZE_MIN_INTERVAL_MS,
}) {
  let timer = null;
  let firstPending = null; // Zeit der ersten Meldung seit der letzten Anpassung
  let lastRun = -Infinity;
  function fire() {
    timer = null;
    firstPending = null;
    lastRun = now();
    run();
  }
  return function request() {
    const t = now();
    if (firstPending === null) firstPending = t;
    const due = Math.max(Math.min(t + quietMs, firstPending + minIntervalMs), lastRun + minIntervalMs);
    if (timer !== null) cancel(timer);
    timer = schedule(fire, Math.max(0, due - t));
  };
}

/**
 * Darf fit() die Größe übernehmen? Nein bei Inhaltsgröße 0 (minimiert, verborgen) und wenn das Fit-Addon nur seine
 * Untergrenzen meldet: Dann ist der Bereich kleiner als 3 × 2 Zellen, was bei einem Fenster von mindestens
 * 400 × 300 Pixeln nur beim Minimieren oder Verbergen vorkommt – Claude bliebe sonst auf 2 Spalten umgebrochen.
 * @param {number} contentWidth Breite des Inhalts von #terminal (ohne Innenabstand), px
 * @param {number} contentHeight Höhe des Inhalts, px
 * @param {{ cols: number, rows: number } | undefined} proposed fitAddon.proposeDimensions()
 */
export function fitAllowed(contentWidth, contentHeight, proposed) {
  if (!(contentWidth > 0) || !(contentHeight > 0)) return false;
  if (!proposed || !Number.isInteger(proposed.cols) || !Number.isInteger(proposed.rows)) return false;
  return proposed.cols > FIT_MINIMUM_COLS && proposed.rows > FIT_MINIMUM_ROWS;
}

/**
 * Was tun mit dem WebGL-Renderer, wenn die Einstellung (neu) gilt? Nach Kontextverlust oder gescheitertem Laden
 * bleibt der DOM-Renderer, bis renderer erst auf "dom" und dann zurück wechselt – sonst lud jede
 * neu geladene config (auch nur fontSize) WebGL still wieder.
 * @param {boolean} wanted wantsWebgl(config)
 * @param {{ active: boolean, failed: boolean, wantedBefore: boolean }} state
 * @returns {'load' | 'unload' | 'keep'}
 */
export function rendererAction(wanted, { active, failed, wantedBefore }) {
  if (!wanted) return active ? 'unload' : 'keep';
  if (active) return 'keep';
  return failed && wantedBefore ? 'keep' : 'load';
}

function cssReader() {
  const style = getComputedStyle(document.documentElement);
  return name => style.getPropertyValue(name);
}

/**
 * @param {HTMLElement} container Element, in das xterm.js zeichnet (Größe bestimmt fit())
 * @param {object} config config.terminal vom Host
 * @param {{ send: (type: string, fields?: object) => void, log: (level: string, text: string) => void }} bridge
 * @param {number} osBuild session.info.osBuild
 * @param {() => ({ ctrl: object, ctrlShift: object } | null)} [getKeymap] letzte keymap des Hosts (main.js) oder
 *        null, solange keine da ist (dann gilt der Rückfall des Encoders)
 */
export function createTerminal(container, config, bridge, osBuild, getKeymap = () => null, options = {}) {
  // Links (OSC 8, Klartext-URLs und Pfade): nur terminal-link-open an den Host, geöffnet wird dort nach Ziel und UrlPolicy. Die Rückrufe laufen erst nach dem Anlegen von term (Mausereignisse), darum dürfen sie term schon
  // benutzen; ebenso current (config.terminal, unten) und die Optionen der Seite.
  const getArtifactsInApp = typeof options.getArtifactsInApp === 'function' ? options.getArtifactsInApp : () => false;
  const mouseTrackingActive = () => term.modes.mouseTrackingMode !== 'none';
  const hintFor = kind => linkActionText(kind, {
    artifactsInApp: getArtifactsInApp() === true,
    fileAction: current ? current.fileAction : undefined,
    precedence: LINK_PRECEDENCE,
    fullscreen: mouseTrackingActive(),
  });
  const linkChecker = createLinkChecker({ send: (type, fields) => bridge.send(type, fields) });
  const openLink = (event, uri) => {
    if (!shouldActivateLink(event, mouseTrackingActive(), LINK_PRECEDENCE)) return;
    if (canOpenUri(uri)) bridge.send('terminal-link-open', { uri });   // URLs bis 32768 Zeichen, nur Pfadtext bis 1024
  };
  const openPathLink = (event, path) => {
    if (shouldActivateLink(event, mouseTrackingActive(), LINK_PRECEDENCE)) bridge.send('terminal-link-open', { path });
  };
  let linkUnderPointer = false; // genau über einem erkannten Link (alle drei Quellen), für den Vorrang bei Strg+Klick
  let hoveredTarget = null; // das Ziel des Links unter dem Zeiger (eine späte Antwort des Hosts ändert nur dessen Hinweis)
  const setTitle = text => {
    if (!term.element) return;
    if (text) term.element.title = text;
    else term.element.removeAttribute('title');
  };
  const showLinkTooltip = (event, uri) => {
    hoveredTarget = uri;
    linkUnderPointer = canOpenUri(uri);   // nur was openLink öffnen kann, wird im Vollbild geschluckt
    const kind = linkKindOfUri(uri);
    if (kind !== 'file') {
      setTitle(linkTooltip(uri, kind ? hintFor(kind) : undefined));
      return;
    }
    // file:-Link: Ob Markdown, Ordner oder Datei, weiß nur der Host. Bis zur Antwort steht nur das Ziel da.
    setTitle(linkTooltip(uri, null));
    linkChecker.lookupMany([uri], kinds => {
      if (hoveredTarget === uri) setTitle(linkTooltip(uri, kinds[0] ? hintFor(kinds[0]) : null));
    });
  };
  const showPathTooltip = (event, link) => {
    hoveredTarget = link.text;
    linkUnderPointer = true;
    setTitle(linkTooltip(link.text, hintFor(link.kind)));
  };
  const hideLinkTooltip = () => {
    hoveredTarget = null;
    linkUnderPointer = false;
    setTitle(null);
  };

  const term = new Terminal({
    ...terminalOptions(config, osBuild, xtermThemeFromTokens(cssReader())),
    linkHandler: { activate: openLink, hover: showLinkTooltip, leave: hideLinkTooltip, allowNonHttpProtocols: true },
  });
  // Mausmeldungen heben die Auswahl nicht auf, wie in WT. term._core ist
  // nicht öffentlich; fehlt etwas, bleibt xterm.js unverändert.
  // Strg+Klick (links, ohne Umschalt) genau über einem erkannten Link geht im Vollbild nicht an Claude; das Cockpit
  // öffnet den Link (activate), Drücken und Loslassen entfallen, Bewegungen gehen weiter.
  const swallowLinkClick = ev => LINK_PRECEDENCE && linkUnderPointer && ev.button === 0 && ev.ctrl === true && ev.shift !== true;
  if (!installMouseReportFilter(term._core, { swallow: swallowLinkClick })) {
    bridge.log('warn', 'Mausmeldungen: Interna von xterm.js nicht gefunden; Mausbewegungen heben die Auswahl auf.');
  }
  // Dekorationen gehen beim Freigeben nicht verloren; ebenfalls Interna.
  if (!installDecorationListFix(term._core)) {
    bridge.log('warn', 'Dekorationen: Interna von xterm.js nicht gefunden; Suchtreffer können ihre Hervorhebung verlieren.');
  }
  // Adressen vor den Pfaden: xterm.js lässt einen Anbieter erst zu Wort kommen, wenn alle davor geantwortet haben. Adressen stehen
  // sofort fest, ein Pfad oft erst nach einer Frage an den Host (link-check); die Pfade blenden Adressen aus (links.js).
  term.loadAddon(new WebLinksAddon.WebLinksAddon(openLink,
    { hover: showLinkTooltip, leave: hideLinkTooltip, urlRegex: WEB_LINK_PATTERN }));
  const pathLinks = createPathLinkProvider({
    term, send: (type, fields) => bridge.send(type, fields), checker: linkChecker, hintFor,
    onHover: showPathTooltip, onLeave: hideLinkTooltip, activate: openPathLink,
  });
  term.registerLinkProvider(pathLinks.provider);
  const fitAddon = new FitAddon.FitAddon();
  const searchAddon = new SearchAddon.SearchAddon();
  term.loadAddon(fitAddon);
  term.loadAddon(new Unicode11Addon.Unicode11Addon());
  term.loadAddon(searchAddon);
  term.unicode.activeVersion = config.unicode11 === false ? '6' : '11';

  term.open(container);
  // Strg+Klick auf einen Link, den xterm.js nach einer Größen- oder Inhaltsänderung nicht mehr kennt (link-refresh.js).
  if (!installLinkRefresh(term._core, term.element)) {
    bridge.log('warn', 'Links: Interna von xterm.js nicht gefunden; nach einer Größenänderung wirkt Strg+Klick erst nach einer Zeigerbewegung.');
  }

  let webgl = null;
  let webglFailed = false; // Kontext verloren oder Laden gescheitert (rendererAction)
  let webglWanted = false; // Einstellung beim letzten setRenderer
  let readySent = false;
  let configFontSize = term.options.fontSize;
  // Jeweils aktuelle Konfiguration (applyConfig ersetzt sie); der Handler für OSC 7501 liest programStatus daraus.
  let current = config;
  // Suche: alle Treffer vom Addon, der aktive zusätzlich in der oberen Ebene; Neusuchen lassen eine eigene Auswahl
  // stehen. Den Zeilen-Cache des Addons verwirft die Suche nach Ausgabe
  // vor dem Suchen (F14 (h)); dafür braucht sie Interna des Addons – fehlen sie, nur eine Warnung ins Log.
  const invalidateSearchCache = searchCacheInvalidator(searchAddon);
  if (!invalidateSearchCache) {
    bridge.log('warn', 'Suche: Interna des Search-Addons nicht gefunden; in Claudes Vollbildmodus können Treffer veralten.');
  }
  const searchSession = createSearchSession(term, searchAddon, {
    decorations: searchDecorationsFromTokens(cssReader()),
    activeColors: activeMatchColorsFromTokens(cssReader()),
    schedule: (fn, ms) => setTimeout(fn, ms),
    cancel: handle => clearTimeout(handle),
    invalidateSearchCache: invalidateSearchCache || undefined,
  });

  function setRenderer(useWebgl) {
    const action = rendererAction(useWebgl, { active: !!webgl, failed: webglFailed, wantedBefore: webglWanted });
    webglWanted = useWebgl;
    if (action === 'load') {
      let addon = null;
      try {
        addon = new WebglAddon.WebglAddon();
        addon.onContextLoss(() => {
          bridge.log('warn', 'WebGL-Kontext verloren; Rückfall auf den DOM-Renderer bis zum nächsten Start '
            + '(oder bis renderer in config.json auf "dom" und zurück wechselt).'); // de: Protokoll
          webglFailed = true;
          addon.dispose();
          if (webgl === addon) webgl = null;
        });
        term.loadAddon(addon);
        webgl = addon;
        webglFailed = false;
        bridge.log('info', 'Renderer: WebGL.');
      } catch (err) {
        try { addon?.dispose(); } catch { /* schon frei */ }
        webgl = null;
        webglFailed = true;
        bridge.log('warn', `WebGL nicht verfügbar (${err && err.message}); Rückfall auf den DOM-Renderer.`);
      }
    } else if (action === 'unload') {
      webgl.dispose();
      webgl = null;
      bridge.log('info', 'Renderer: DOM (Einstellung renderer).');
    }
  }

  // Größe nur übernehmen, wenn der Inhaltsbereich (ohne Innenabstand) echt ist.
  function fitNow() {
    const style = getComputedStyle(container);
    if (!fitAllowed(parseFloat(style.width), parseFloat(style.height), fitAddon.proposeDimensions())) return;
    fitAddon.fit();
  }

  // 50 ms Ruhe, beim Dauerziehen spätestens alle 100 ms: folgt dem Ziehen.
  const scheduleFit = createFitScheduler(fitNow, {
    now: () => performance.now(),
    schedule: (fn, ms) => setTimeout(fn, ms),
    cancel: id => clearTimeout(id),
  });

  setRenderer(wantsWebgl(config));

  // Eingaben des Nutzers melden: am gemeinsamen Punkt, an dem alle Daten an den
  // Host gehen (onData, onBinary), nach userInputKind. Die Herkunft eigener Daten (sendKeys, Antwort auf Claudes
  // Kitty-Abfrage, Einfügen über den Host) merkt sich withOrigin – term.input und term.paste lösen onData synchron aus.
  const inputListeners = new Set();
  let origin = null;
  // false, solange die Tastenpipeline Daten sendet, die keine Eingabe sind (reiner Modifier, Loslassen; IsInputKey); der
  // zweite Parameter der Empfänger (`{ press }`) trägt es weiter, andere Verbraucher (Schalter) ignorieren ihn.
  let keyPress = true;
  function withOrigin(value, send) {
    const before = origin;
    origin = value;
    try {
      send();
    } finally {
      origin = before;
    }
  }
  function notifyUserInput(data) {
    const kind = userInputKind(data, origin);
    if (kind === null) return;
    for (const listener of [...inputListeners]) {
      try {
        listener(kind, { press: keyPress });
      } catch (err) {
        bridge.log('warn', `Empfänger für Eingaben des Nutzers: ${err && err.name}.`);
      }
    }
  }

  const sendInput = createInputSender(bridge);
  term.onData(data => {
    sendInput(data);
    notifyUserInput(data);
  });
  term.onBinary(data => {
    sendInput.flush(); // ein wartendes ESC [ O vor binary, Reihenfolge wie von xterm.js
    bridge.send('binary', { term: MAIN_TERM, data });
    notifyUserInput(data);
  });
  term.onResize(({ cols, rows }) => {
    if (readySent) bridge.send('resize', { term: MAIN_TERM, cols, rows });
  });
  new ResizeObserver(scheduleFit).observe(container);

  // Tastatur: Modi aus CSI ? … h/l (vor dem ersten write, also vor der gepufferten Ausgabe mit ESC[?9001h).
  const keyModes = createKeyModes();
  const reportPrivateModes = enabled => params => {
    for (const mode of privateModesOf(params)) keyModes.onPrivateMode(mode, enabled);
    return false; // xterm.js verarbeitet die Sequenz weiter (Bracketed Paste, Maus, Alternativbildschirm …)
  };
  term.parser.registerCsiHandler({ prefix: '?', final: 'h' }, reportPrivateModes(true));
  term.parser.registerCsiHandler({ prefix: '?', final: 'l' }, reportPrivateModes(false));
  // RIS (ESC c): Kitty-Flags und Bildschirm zurück wie WT (HardReset); xterm.js setzt danach selbst zurück (false).
  term.parser.registerEscHandler({ final: 'c' }, () => {
    keyModes.onHardReset();
    return false;
  });
  // Kitty-Tastaturprotokoll: Push, Pop, Setzen, Abfrage. Die Antwort auf die Abfrage geht als input an die ConPTY;
  // das Log nennt nur die Flags (Diagnose: hat Claude Kitty angefordert?).
  for (const prefix of ['>', '<', '=', '?']) {
    term.parser.registerCsiHandler({ prefix, final: 'u' }, params => {
      const reply = keyModes.onKittyCsi(prefix, params);
      if (reply) {
        withOrigin('reply', () => term.input(reply, false));
        bridge.log('info', `Kitty-Abfrage beantwortet: Flags ${keyModes.kittyFlags}.`);
      }
      return true;
    });
  }

  // Unverschobene Taste je ev.code im aktiven Layout (für Kitty mit Umschalt). Neu geholt, wenn main.js eine neue
  // keymap hat.
  let layoutMap = null;
  let layoutKeymap;
  function refreshLayoutMap() {
    const keyboard = typeof navigator !== 'undefined' ? navigator.keyboard : undefined;
    requestLayoutMap(keyboard, map => { layoutMap = map; }, err => {
      bridge.log('warn', `Tastaturlayout nicht lesbar (${err && err.name}); Kitty kennt dann nur Buchstaben und `
        + 'die Leertaste mit Umschalt.'); // de: Protokoll
    });
  }
  function currentLayoutMap() {
    const keymap = getKeymap();
    if (keymap !== layoutKeymap) {
      layoutKeymap = keymap;
      refreshLayoutMap();
    }
    return layoutMap;
  }
  refreshLayoutMap();

  // Zwischenablage: Kopieren hebt die Auswahl auf (wie Windows Terminal). Einzeilig
  // (Umschalt+Rechtsklick) liest die Zeilen ungekürzt aus dem aktiven Puffer (singleLineSelection).
  function readRow(y, from, to) {
    const line = term.buffer.active.getLine(y);
    return line ? line.translateToString(false, from, to) : '';
  }
  function copySelection(singleLine) {
    const text = singleLine
      ? singleLineSelection(term.getSelectionPosition(), term.cols, readRow)
      : term.getSelection();
    if (text) bridge.send('clipboard-write', { term: MAIN_TERM, text });
    term.clearSelection();
  }
  function requestPaste() {
    bridge.send('paste-request', { term: MAIN_TERM });
  }
  function pasteText(text) {
    const clean = filterPasteText(text);
    if (clean) withOrigin('paste', () => term.paste(clean));
  }

  // Beide Encoder gemeinsam für die Pipeline und sendKeys (künstliche Tasten gehen denselben Weg).
  const encodeWin32Key = (ev, keyDown) => encodeKey(ev, keyDown, getKeymap());
  const encodeKittyKey = (ev, keyDown, flags) => encodeKitty(ev, keyDown, flags, currentLayoutMap());
  // ev.code der künstlich gehaltenen Tasten (holdKey, Diktat-Knopf): ein weiteres Drücken ist eine Wiederholung.
  const heldKeys = new Set();

  const keyHandler = toKeyEventHandler(createKeyPipeline({
    modes: keyModes,
    encodeWin32: encodeWin32Key,
    encodeKitty: encodeKittyKey,
    isWindowKey: ev => windowKeyAction(ev) !== null,
    clipboardAction: (ev, keyDown) => clipboardAction(ev, keyDown, term.hasSelection()),
    onClipboard: action => {
      if (action === 'copy') copySelection();
      else if (action === 'paste') requestPaste();
      else if (action === 'deselect') term.clearSelection();
      else if (action === 'select-all') term.selectAll();
    },
    send: (data, userInput) => {
      keyPress = userInput !== false;
      try {
        term.input(data, userInput);
      } finally {
        keyPress = true;
      }
    },
  }));
  term.attachCustomKeyEventHandler(keyHandler);

  // Rechtsklick: in der Erfassungsphase, also bevor xterm.js den Klick sieht; im Mausmodus ohne Umschalt sendet
  // xterm.js die Mausmeldung an Claude, und hier geschieht nichts.
  term.element.addEventListener('mousedown', ev => {
    const onScreen = !!(ev.target && typeof ev.target.closest === 'function' && ev.target.closest('.xterm-screen'));
    const action = rightClickAction(ev, term.hasSelection(), mouseTrackingActive(), onScreen);
    if (action === 'copy' || action === 'copy-single-line') copySelection(action === 'copy-single-line');
    else if (action === 'paste') requestPaste();
  }, true);
  // Suche: Solange die linke Maustaste im Terminal gedrückt ist, wartet die Neusuche des Search-Addons – xterm.js
  // meldet eine Mausauswahl erst beim Loslassen, und term.select bräche das Ziehen ab. Losgelassen wird wie bei xterm.js am Dokument (auch außerhalb des Terminals), in der Erfassungsphase und damit
  // vor xterm.js' mouseup; dazu eine Bewegung ohne linke Taste und blur des Fensters, falls das mouseup nach einem
  // Fokuswechsel ausbleibt (releasesPointer, Nachprüfung F14 K3).
  term.element.addEventListener('mousedown', ev => {
    if (ev.button === 0) searchSession.pointerDown();
  }, true);
  const releasePointer = ev => {
    if (releasesPointer(ev)) searchSession.pointerUp();
  };
  const ownerDocument = term.element.ownerDocument;
  ownerDocument.addEventListener('mouseup', releasePointer, true);
  ownerDocument.addEventListener('mousemove', releasePointer, true);
  ownerDocument.defaultView?.addEventListener('blur', releasePointer);
  // Nach xterm.js' eigenem mouseup (am Dokument, Sprudelphase) läuft der Vergleich der Auswahl vor/nach dem Klick
  // sofort: am Fenster in der Sprudelphase, also danach (search-session.js, afterPointerUp; Nachprüfung F14 N1).
  ownerDocument.defaultView?.addEventListener('mouseup', () => searchSession.afterPointerUp());
  term.element.addEventListener('contextmenu', ev => {
    ev.preventDefault();
    ev.stopPropagation();
  }, true);
  // Ein natives paste-Ereignis (z. B. Strg+V während einer IME-Komposition, die die Pipeline an xterm.js durchlässt)
  // fügte xterm.js ungefiltert ein – ein ESC[201~ aus der Zwischenablage schlösse die Bracketed-Paste-Klammer.
  // Darum in der Erfassungsphase abfangen (xterm.js lauscht am Textfeld darin) und wie Strg+V über den Host einfügen
  // (filterPasteText, nur Bild → Alt+V). Bei den Einfügekürzeln entsteht keins: Die Pipeline ruft preventDefault.
  term.element.addEventListener('paste', ev => {
    ev.preventDefault();
    ev.stopPropagation();
    requestPaste();
  }, true);

  // OSC-Folgen, Titel, Glocke. Rückgabe true: Die Folge ist behandelt.
  term.parser.registerOscHandler(9, data => {
    const osc = parseOsc9(data);
    if (osc && osc.kind === 'notify') bridge.send('notify', { term: MAIN_TERM, body: osc.body });
    else if (osc && osc.kind === 'progress') {
      bridge.send('progress', { term: MAIN_TERM, state: osc.state, value: osc.value });
    }
    return true;
  });
  term.parser.registerOscHandler(777, data => {
    const osc = parseOsc777(data);
    if (osc) bridge.send('notify', { term: MAIN_TERM, title: osc.title, body: osc.body });
    return true;
  });
  term.parser.registerOscHandler(52, data => {
    const osc = parseOsc52(data);
    if (osc) bridge.send('clipboard-write', { term: MAIN_TERM, text: osc.text });
    return true;
  });
  term.parser.registerOscHandler(7501, data => {
    const action = osc7501Action(data, !current || current.programStatus !== false); // Standard: an
    if (action.reply) {
      withOrigin('reply', () => term.input(OSC7501_REPLY, false));
      bridge.log('info', 'OSC 7501: Abfrage beantwortet.');
    } else if (isOsc7501Query(data)) {
      bridge.log('info', 'OSC 7501: Abfrage nicht beantwortet (terminal.programStatus aus).');
    }
    if (action.forward) bridge.send('program-status', { term: MAIN_TERM, data: action.forward });
    return true;
  });
  term.onTitleChange(title => bridge.send('title', { term: MAIN_TERM, title }));
  term.onBell(() => bridge.send('bell', { term: MAIN_TERM }));

  return {
    term,
    /** Antwort „link-check-result“ des Hosts auf die Prüfung von Pfaden und file:-Links (path-links.js). */
    receiveLinkCheck(message) {
      linkChecker.receive(message);
    },
    /** Das Element von xterm.js (für „liegt das Ziel im Terminal?“). */
    get element() {
      return term.element;
    },
    get fontSize() {
      return term.options.fontSize;
    },
    focus() {
      term.focus();
    },
    /** Sofort anpassen, dann „ready“ mit der Größe. */
    start() {
      fitNow();
      readySent = true;
      bridge.send('ready', { term: MAIN_TERM, cols: term.cols, rows: term.rows });
    },
    write(data) {
      term.write(data);
    },
    /** Text einfügen wie Windows Terminal (abgelegter Text, file-drop.js): ohne Steuerzeichen, über term.paste. */
    pasteText,
    /**
     * Antwort „paste“ des Hosts auf paste-request bzw. drop-files: Text einfügen, nur Bild → Alt+V an Claude (mit
     * Kitty so, wie WT Alt+V kodierte; sonst win32 bzw. ESC v), sonst bei Bracketed Paste ein leeres Einfügen.
     */
    pasteFromHost(message) {
      const kind = hostPasteAction(message);
      if (kind === 'text') pasteText(message.text);
      else if (kind === 'image') {
        const altV = kittyAltVSequence(keyModes.kittyFlags) || imagePasteSequence(keyModes.win32);
        withOrigin('paste', () => term.input(altV, true));
      } else if (kind === 'empty') {
        const empty = emptyPasteSequence(term.modes.bracketedPasteMode);
        if (empty) withOrigin('paste', () => term.input(empty, true));
      }
    },
    /**
     * Künstliche Tasten senden: je Taste Drücken, dann Loslassen, über
     * encodeTyped (Kitty vor win32) und term.input wie getippte Tasten. Erst alles kodieren; ist ein Drücken nicht
     * kodierbar (weder Kitty noch win32 aktiv), wird nichts gesendet → false. Leere Liste: true ohne Wirkung.
     */
    sendKeys(keys) {
      const deps = { modes: keyModes, encodeKitty: encodeKittyKey, encodeWin32: encodeWin32Key };
      const encoded = [];
      for (const k of keys) {
        const down = encodeTyped(syntheticKeyEvent(k, true), true, deps);
        if (down === null) return false;
        encoded.push({ down, up: encodeTyped(syntheticKeyEvent(k, false), false, deps) });
      }
      withOrigin('synthetic', () => {
        for (const { down, up } of encoded) {
          term.input(down, true);
          if (up !== null) term.input(up, false);
        }
      });
      return true;
    },
    /**
     * Text tippen: `text` geht wie getippt durch term.input,
     * mit Herkunft 'synthetic', also ohne dass onUserInput es als Eingabe des Nutzers meldet. false bei leerem oder nicht
     * textuellem Wert und bei Steuerzeichen (nie Enter oder Esc im Text); sonst true.
     */
    typeText(text) {
      if (typeof text !== 'string' || text === '' || /[\u0000-\u001f\u007f-\u009f]/.test(text)) return false;
      withOrigin('synthetic', () => term.input(text, true));
      return true;
    },
    /**
     * Gehaltene künstliche Taste: `phase` 'down' = Drücken, bei schon gehaltener
     * Taste eine Wiederholung; 'up' = Loslassen. Gleiche Kodierung (encodeHeldKey → encodeTyped) und Herkunft 'synthetic' wie
     * sendKeys, onUserInput meldet sie also nicht. false = nicht kodierbar (weder Kitty noch win32), nichts gesendet;
     * ebenso ein Loslassen ohne gehaltene Taste.
     */
    holdKey(k, phase) {
      const deps = { modes: keyModes, encodeKitty: encodeKittyKey, encodeWin32: encodeWin32Key };
      // Nur das erste Drücken zählt als Eingabe (xterm rollt ans Ende, hebt die Auswahl auf); Wiederholungen und Loslassen
      // nicht, sonst hebt der Takt des Knopfs („Klick an“) Zurückrollen und Markieren alle 33 ms auf.
      const first = phase === 'down' && !(k && heldKeys.has(k.code));
      const data = encodeHeldKey(k, phase, heldKeys, deps);
      if (data === null) return false;
      withOrigin('synthetic', () => term.input(data, first));
      return true;
    },
    /** Claudes Bildschirm (ab baseY, nicht ab viewportY) als neuer Schnappschuss; der Text bleibt auf der Seite. */
    screenSnapshot() {
      return readScreenRows(term.buffer.active, term.cols, term.rows);
    },
    /**
     * Empfänger für Eingaben des Nutzers an Claude (`'key' | 'mouse' | 'paste'`, userInputKind): alles, was über onData
     * bzw. onBinary an den Host geht, außer sendKeys, eigenen Antworten, reiner Mausbewegung und Antworten des
     * Terminals. Der Empfänger bekommt als zweiten Wert `{ press }`: false bei Daten aus einem reinen Modifier oder dem
     * Loslassen einer Taste (IsInputKey der Pipeline); nur der Sitzungswechsel wertet es. Liefert die Abmeldefunktion.
     */
    onUserInput(listener) {
      inputListeners.add(listener);
      return () => { inputListeners.delete(listener); };
    },
    /**
     * Empfänger nach jeder verarbeiteten Ausgabe an das Terminal (term.onWriteParsed; der Diktat-Knopf führt damit seine
     * Sperre nach und drosselt selbst). Fehler des Empfängers werden abgefangen. Liefert die Abmeldefunktion.
     */
    onOutput(listener) {
      const subscription = term.onWriteParsed(() => {
        try {
          listener();
        } catch (err) {
          bridge.log('warn', `Empfänger für Ausgaben: ${err && err.name}.`);
        }
      });
      return () => subscription.dispose();
    },
    /** „Neu starten“: Puffer und Modi von xterm.js, dazu win32 und Kitty aus (Claude fordert sie neu an). */
    reset() {
      term.reset();
      keyModes.reset();
      heldKeys.clear(); // gehaltene künstliche Tasten (holdKey) gelten nach dem Neustart nicht mehr
    },
    applyConfig(next) {
      current = next;
      const options = terminalOptions(next, osBuild, term.options.theme);
      let refit = false;
      if (options.fontFamily !== term.options.fontFamily) {
        term.options.fontFamily = options.fontFamily;
        refit = true;
      }
      if (options.fontSize !== configFontSize) {
        configFontSize = options.fontSize;
        if (term.options.fontSize !== options.fontSize) {
          term.options.fontSize = options.fontSize;
          refit = true;
        }
      }
      if (options.scrollback !== term.options.scrollback) {
        term.options.scrollback = options.scrollback;
        // Ein kleinerer Verlauf kürzt die obersten Zeilen ohne Ereignis; Zeilen-Cache und Trefferliste des Search-Addons
        // wären danach veraltet.
        searchSession.scrollbackChanged();
      }
      const version = next.unicode11 === false ? '6' : '11';
      if (term.unicode.activeVersion !== version) term.unicode.activeVersion = version;
      setRenderer(wantsWebgl(next));
      if (refit) scheduleFit();
    },
    /** Farben neu aus tokens.css lesen (nach einem Wechsel von data-theme oder data-term-scheme). */
    refreshTheme() {
      const read = cssReader();
      term.options.theme = xtermThemeFromTokens(read);
      searchSession.setColors(searchDecorationsFromTokens(read), activeMatchColorsFromTokens(read));
    },
    setFontSize(size) {
      if (size === term.options.fontSize) return;
      term.options.fontSize = size;
      scheduleFit();
    },
    /** Suchfunktionen für search-bar.js (search-session.js; Trefferfarben aus tokens.css). */
    search: {
      next: (query, incremental) => searchSession.next(query, incremental),
      previous: query => searchSession.previous(query),
      /** Suchtext gelöscht: alle Hervorhebungen weg, die Auswahl bleibt. */
      clear: () => searchSession.clear(),
      /** Suche zu: der aktive Treffer wird ausgewählt (wie WT), dann alle Hervorhebungen weg. */
      close: () => searchSession.close(),
      onResults: callback => searchSession.onResults(callback),
    },
  };
}
