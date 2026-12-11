// voice-button-view.js – Knopf „🎤“ und Menü „▾“ des Diktat-Knopfs in der Statusleiste
// Zweck: bedient Claudes eigenes Diktat (/voice, Haltemodus) mit der Maus: Der Knopf hält über die Terminal-API (holdKey) eine
//        künstliche Leertaste im festen Takt aus voice-button.js – „Halten zum Sprechen“ (Hauptmaustaste gedrückt) oder
//        „Klick an, Klick aus“ (das Cockpit hält zwischen zwei Klicks). Erkennen tut Claude. Das Menü am Pfeil wählt den Modus
//        (voice-button-mode an den Host; config.voice.buttonMode → applyConfig) und tippt auf Wunsch „/voice hold“, Enter erst
//        nach der Prüfung des Echos.
//        Muster: model-switch.js (Sperre, Auswahl, Fokus, Register der Überdeckung); die Regeln stehen in voice-button.js.
// Stand: 2026-12-10

import {
  DETECT_MS, ENABLE_TEXT_KEYS, ENABLE_TICK_MS, FIRST_REPEAT_MS, REPEAT_MS, SPACE_KEY, VOICE_TEXTS, canEnable, cleanupKeys,
  cursorAtPromptStart, normalizeMode, startEnable, startRecording, stepEnable, tickRecording, voiceFooter, voiceLock,
} from './voice-button.js';
import { KEYS, readPrompt } from './picker-sequence.js';
import { dropAttr, moveFocus, onPress, setAttr, setData, setHidden, setText } from './dom.js';
import { setIcon } from './icons.js';
import { formatDecimal } from './format.js';
import { voiceTexts } from './texts/voice.js';

/** Höchstens so viele Leertasten je Takt: ein verspäteter Takt holt nur wenige nach, der Rest verfällt. */
export const MAX_KEYS_PER_TICK = 3;
/** Wartezeit nach dem Ende, bis das Echo der letzten Leertasten im Puffer steht. */
export const CLEANUP_DELAY_MS = 100;
/** So oft liest das Aufräumen den Bildschirm höchstens (je CLEANUP_DELAY_MS). */
export const CLEANUP_TRIES = 3;
/**
 * So viele Lesungen hintereinander ohne Claudes Eingabezeile beenden die Aufnahme (ein Dialog statt der Box). Nach einer
 * solchen Lesung liest schon der nächste Takt wieder, ohne Leertaste dazwischen (ein halb gezeichnetes Bild beendet nicht).
 */
export const PROMPT_MISSES = 2;
/** Nach der Erkennungsphase (DETECT_MS) liest der Takt Claudes Bildschirm höchstens so oft. */
export const SCREEN_READ_MS = 250;
/** So viele Lesungen hintereinander ohne Diktat-Zustand nach der Erkennungsphase: Claude nimmt nicht mehr auf. */
export const CLAUDE_QUIET_READS = 2;

const LOCK_REFRESH_MS = 250;
/** Claudes Ausgabe frischt die Sperre höchstens so oft auf. */
const OUTPUT_REFRESH_MS = 250;
/** Wort des Knopfs im Ruhezustand: keins (nur das Symbol; der Name „Diktat“ steht verborgen im Knopf). */
export const IDLE_FACE = '';
const NO_PROMPT = Object.freeze({ found: false, typed: '' });
const NO_VIEW = Object.freeze({ prompt: NO_PROMPT, footer: 'none', screen: null });
// Sperre ohne Blick auf den Bildschirm: die Eingabezeile prüft voiceLock zuletzt.
const ANY_PROMPT = Object.freeze({ found: true, typed: '' });
const RUNNING = voiceTexts.lock.running;
const NOT_EMPTY = voiceTexts.lock.notEmpty;
const TITLES = voiceTexts.titles;
// „Diktat einschalten“ ohne Enter beendet: feste Wörter fürs Protokoll (nie Bildschirmtext; bleibt deutsch) und Gründe für den Hinweis.
const ENABLE_NOTES = Object.freeze({ // de: Protokoll
  echo: 'kein Echo', suggestion: 'Vorschlagsliste', foreign: 'Dialog', lock: 'gesperrt', input: 'Eingabe im Terminal', // de: Protokoll
  keyboard: 'Tastatur nicht bereit', error: 'interner Fehler', exit: 'Claude beendet', restart: 'Neustart', stop: 'beendet', // de: Protokoll
});
const ENABLE_BANNER_REASONS = Object.freeze({
  input: voiceTexts.notes.abortInput, keyboard: voiceTexts.notes.abortKeyboard, error: voiceTexts.notes.abortError,
});
// Gründe des Endes im Protokoll (feste Wörter, bleiben deutsch); Enden durch Loslassen, Klick und Tastatur ohne Zusatz.
const END_NOTES = Object.freeze({ // de: Protokoll
  input: 'Eingabe im Terminal', escape: 'Esc', blur: 'Fenster nicht mehr vorn', hidden: 'Fenster verborgen', // de: Protokoll
  pagehide: 'Seite geschlossen', 'not-ready': 'Claude nicht bereit', prompt: 'Eingabezeile nicht zu sehen', // de: Protokoll
  keyboard: 'Tastatur nicht bereit', exit: 'Claude beendet', restart: 'Neustart', error: 'interner Fehler', stop: 'beendet', // de: Protokoll
  claude: 'Claude nimmt nicht mehr auf', // de: Protokoll
});
const BANNERS = Object.freeze({
  claude: voiceTexts.notes.claude,
  prompt: voiceTexts.notes.prompt,
  keyboard: voiceTexts.notes.keyboard,
  error: voiceTexts.notes.error,
  enableKeyboard: voiceTexts.notes.enableKeyboard,
});
// Enden durch den Nutzer: ohne gesehenes Diktat räumt der Knopf seine Leerzeichen auf.
const CLEANUP_ON = new Set(['release', 'click', 'key', 'escape', 'blur', 'hidden']);

/** Dauer in Sekunden mit einer Nachkommastelle und deutschem Komma („2,4“). */
function seconds(ms) {
  return formatDecimal(Math.max(0, ms) / 1000, 1);
}

/**
 * @param {{ button: HTMLButtonElement, menuButton: HTMLButtonElement, menu: HTMLElement, reason: HTMLElement }} elements
 *        button mit .status-symbol (Symbol), .status-value (sichtbares Wort der Aufnahme, aria-hidden) und verborgenem Namen „Diktat“; menu mit den Einträgen
 *        [role="menuitemradio"] (data-mode hold|toggle, darin .voice-menu__check) und [role="menuitem"] (data-action enable)
 * @param {{ getTerminal: () => object | null, bridge: { log: (level: string, text: string) => void,
 *           send: (type: string, fields: object) => void }, showBanner: (level: string, text: string) => void,
 *           focusTerminal: (trigger?: Event) => void, switchRunning?: () => boolean, sessionSwitchRunning?: () => boolean, now: () => number,
 *           schedule: (fn: () => void, ms: number) => unknown, cancel: (id: unknown) => void, doc?: Document, win?: Window,
 *           overlays?: { track: Function, changed: Function, anyOpen?: Function } | null }} deps
 * @returns {{ applyConfig(voice: object | undefined): void, setSessionState(message: object | null): void,
 *             claudeExited(): void, restarted(): void, isRunning(): boolean, stop(reason?: string): void }}
 */
export function createVoiceButton(elements, deps) {
  const { button, menuButton, menu, reason } = elements;
  const { getTerminal, bridge, showBanner, focusTerminal, now, schedule, cancel } = deps;
  const doc = deps.doc ?? document;
  const win = deps.win ?? window;
  const overlays = deps.overlays ?? null;
  const switchRunning = () => typeof deps.switchRunning === 'function' && deps.switchRunning() === true;
  // Der Sitzungswechsel tippt gerade `/clear` oder den Folge-Prompt.
  const sessionSwitchRunning = () => typeof deps.sessionSwitchRunning === 'function' && deps.sessionSwitchRunning() === true;
  const face = button.querySelector('.status-value');
  const faceSymbol = button.querySelector('.status-symbol');
  const modeItems = Array.from(menu.querySelectorAll('[role="menuitemradio"]'));
  const enableItem = menu.querySelector('[role="menuitem"]');
  const items = enableItem ? [...modeItems, enableItem] : modeItems;
  const keyOf = item => item.dataset.mode ?? item.dataset.action ?? '';

  let mode = 'hold';
  let sessionState = null;
  let claudeRunning = true;
  // Lauf: phase null | 'recording' | 'cleanup' | 'enable' („Diktat einschalten“ wartet auf das Echo)
  let phase = null;
  let ending = false; // end() läuft gerade
  let enableRun = null;
  let enableTimer = null;
  let rec = null;
  let typed = 0; // wirklich gesendete Leertasten (rec.sent zählt auch verfallene Takte)
  let pressed = false; // Leertaste bei Claude gedrückt, das Loslassen steht aus
  let source = null; // 'pointer' (Halten) | 'click' | 'key'
  let pointerId = null;
  let misses = 0; // Lesungen hintereinander ohne Eingabezeile
  let quietReads = 0; // Lesungen hintereinander ohne Diktat-Zustand (nach der Erkennungsphase)
  let lastReadAt = 0;
  let endReason = null;
  let endDetail = null;
  let endTrigger = null;
  let endedAt = 0;
  let triesLeft = 0;
  let removed = 0;
  let tickTimer = null;
  let cleanupTimer = null;
  let stopListening = null;
  // Menü
  let refreshTimer = null;
  let openedByKey = false;
  // Claudes Ausgabe (Sperre nachführen)
  let outputTerminal = null;
  let stopOutput = null;
  let outputTimer = null;

  // ---------- Sperre ----------

  const isMenuOpen = () => !menu.hidden;

  function overlayOpen() {
    if (!overlays || typeof overlays.anyOpen !== 'function') return false;
    try {
      return overlays.anyOpen(isMenuOpen) === true;
    } catch {
      return true;
    }
  }

  /**
   * Claudes Eingabezeile und Diktat-Zustand aus einem Schnappschuss; ohne Terminal oder wenn der Bildschirm nicht lesbar
   * ist, gilt die Eingabezeile als nicht zu sehen.
   */
  function visibleView() {
    const terminal = getTerminal();
    if (!terminal) return NO_VIEW;
    try {
      const screen = terminal.screenSnapshot();
      return screen ? { prompt: readPrompt(screen), footer: voiceFooter(screen), screen } : NO_VIEW;
    } catch {
      return NO_VIEW;
    }
  }

  function lockOf(prompt, footer = 'none') {
    return voiceLock({ sessionState, prompt, claudeRunning, switchRunning: switchRunning(), sessionSwitchRunning: sessionSwitchRunning(), overlayOpen: overlayOpen(), footer });
  }

  function currentLock() {
    const early = lockOf(ANY_PROMPT);
    if (early !== null) return early;
    const view = visibleView();
    return lockOf(view.prompt, view.footer);
  }

  // Sperre allein aus session-state (mitten in einer Aufnahme: Freigabe, Frage, Claude arbeitet, Claude beendet).
  function sessionLock() {
    return voiceLock({ sessionState, prompt: ANY_PROMPT, claudeRunning, switchRunning: false, overlayOpen: false });
  }

  // ---------- Anzeige ----------

  function titleOf(lock) {
    if (phase === 'recording') return source === 'pointer' ? TITLES.recordingHold : TITLES.recordingToggle;
    if (phase === 'cleanup') return TITLES.cleanup;
    if (phase === 'enable') return TITLES.enable;
    if (lock !== null) return TITLES.locked({ reason: lock });
    return TITLES[mode];
  }

  function renderModes() {
    for (const item of modeItems) {
      const on = item.dataset.mode === mode;
      setAttr(item, 'aria-checked', on ? 'true' : 'false');
      setIcon(item.querySelector('.voice-menu__check'), on ? 'check' : null, { size: 'small' });
    }
  }

  // Sperre bei Claudes Ausgabe nachführen: Claude zeichnet seine Eingabezeile ohne Hook, sonst stünde
  // der Knopf nach dem Start gesperrt, bis die Maus darüberfährt. Gedrosselt auf höchstens einmal je OUTPUT_REFRESH_MS (das
  // Bild nach einer Folge von Ausgaben zählt), nur solange Claude läuft und keine Aufnahme läuft (dann liest der Takt).
  function watchOutput() {
    const terminal = getTerminal();
    if (terminal === outputTerminal) return;
    if (stopOutput) {
      const stopIt = stopOutput;
      stopOutput = null;
      try {
        stopIt();
      } catch (err) {
        logError(err);
      }
    }
    outputTerminal = terminal;
    if (terminal && typeof terminal.onOutput === 'function') stopOutput = terminal.onOutput(onOutput);
  }

  function onOutput() {
    if (outputTimer !== null || phase !== null || !claudeRunning) return;
    outputTimer = schedule(() => {
      outputTimer = null;
      if (phase === null && claudeRunning) render();
    }, OUTPUT_REFRESH_MS);
  }

  function render() {
    watchOutput();
    const visible = claudeRunning && !!getTerminal();
    setHidden(button, !visible);
    setHidden(menuButton, !visible);
    if (!visible && isMenuOpen()) dismissMenu();
    const recording = phase === 'recording';
    const lock = phase === null && visible ? currentLock() : null;
    setIcon(faceSymbol, recording ? 'record' : 'mic');
    setText(face, recording ? VOICE_TEXTS.recording : IDLE_FACE);
    setData(button, 'state', phase ?? 'idle');
    setAttr(button, 'aria-pressed', recording ? 'true' : 'false');
    if (lock !== null) setAttr(button, 'aria-disabled', 'true');
    else dropAttr(button, 'aria-disabled');
    setAttr(button, 'title', titleOf(lock));
    setAttr(menuButton, 'title', TITLES.menu);
    renderModes();
  }

  // ---------- Aufnahme ----------

  function logError(err) {
    bridge.log('warn', `Diktat-Knopf: interner Fehler (${err && typeof err.name === 'string' ? err.name : 'Error'})`);
  }

  // Ein Schritt. Wirft er, endet die Aufnahme ohne weitere Leertaste (mit dem Loslassen); ins Protokoll nur der Name des
  // Fehlers (seine Meldung könnte Bildschirmtext enthalten). Der Knopf bleibt nie auf „hört zu“.
  function guard(step) {
    try {
      step();
    } catch (err) {
      logError(err);
      if (phase === 'recording') {
        ending = true; // ein lostpointercapture aus release() ruft end() nicht dazwischen
        try {
          clearTick();
          endReason = 'error';
          endedAt = now();
          release(getTerminal());
        } finally {
          ending = false;
        }
        finish();
      } else if (phase === 'cleanup') {
        finish();
      } else if (phase === 'enable') {
        finishEnable('error');
      }
    }
  }

  function clearTick() {
    if (tickTimer !== null) {
      cancel(tickTimer);
      tickTimer = null;
    }
  }

  /**
   * Startet eine Aufnahme (how: 'pointer' = Halten, 'click' oder 'key' = Klick an); true = sie läuft. Ein Schnappschuss für
   * Sperre, Startpunkt des Cursors und den ersten Takt.
   */
  function begin(how) {
    if (phase !== null) return false;
    closeMenu();
    if (lockOf(ANY_PROMPT) !== null) {
      render();
      return false;
    }
    guard(() => {
      const terminal = getTerminal();
      const screen = terminal ? terminal.screenSnapshot() : null;
      // Zeigt Claude sein Diktat noch, sperrt voiceLock: dann wertet tickRecording das Bild vom Start nie als „an“.
      if (lockOf(screen ? readPrompt(screen) : NO_PROMPT, screen ? voiceFooter(screen) : 'none') !== null) {
        render();
        return;
      }
      const t = now();
      const recMode = how === 'pointer' ? 'hold' : 'toggle';
      rec = startRecording(recMode, t, screen);
      phase = 'recording';
      source = how;
      typed = 0;
      pressed = false;
      misses = 0;
      quietReads = 0;
      lastReadAt = t;
      removed = 0;
      endReason = null;
      endDetail = null;
      endTrigger = null;
      stopListening = terminal.onUserInput(onInput);
      bridge.log('info', `Diktat-Knopf: Start (${recMode === 'hold' ? 'Halten' : 'Klick'})`);
      render();
      step(terminal, t, screen); // die erste Leertaste sofort, mit demselben Schnappschuss
    });
    return phase === 'recording';
  }

  function tick() {
    tickTimer = null;
    if (phase !== 'recording') return;
    guard(() => {
      const terminal = getTerminal();
      if (!terminal) {
        end('exit');
        return;
      }
      step(terminal, now());
    });
  }

  // Ein Takt. Bildschirm: in der Erkennungsphase (bis DETECT_MS, solange Claudes Diktat nicht zu sehen war) je
  // Takt, danach höchstens alle SCREEN_READ_MS – und gleich im nächsten Takt wieder, wenn die letzte Lesung keine Eingabezeile
  // fand. Ohne Lesung zählt tickRecording nur den Takt (rec.on ist dann schon wahr). Nach der Erkennungsphase beenden
  // CLAUDE_QUIET_READS Lesungen ohne Diktat-Zustand die Aufnahme.
  function step(terminal, t, given = null) {
    const detecting = !rec.on || t - rec.startedAt < DETECT_MS;
    let screen = given;
    if (screen === null && (detecting || misses > 0 || t - lastReadAt >= SCREEN_READ_MS)) screen = terminal.screenSnapshot();
    if (screen !== null) {
      lastReadAt = t;
      if (!readPrompt(screen).found) {
        misses++;
        if (misses >= PROMPT_MISSES) end('prompt');
        else tickTimer = schedule(tick, REPEAT_MS); // der nächste Takt liest wieder, ohne Leertaste dazwischen
        return;
      }
      misses = 0;
      if (!detecting) {
        quietReads = voiceFooter(screen) === 'none' ? quietReads + 1 : 0;
        if (quietReads >= CLAUDE_QUIET_READS) {
          end('claude');
          return;
        }
      }
    }
    const result = tickRecording(rec, screen, t);
    rec = result.rec;
    if (result.stop === 'off') {
      end('off');
      return;
    }
    const keys = Math.min(result.keys, MAX_KEYS_PER_TICK);
    for (let i = 0; i < keys; i++) {
      if (!terminal.holdKey(SPACE_KEY, 'down')) {
        end('keyboard');
        return;
      }
      pressed = true;
      typed++;
    }
    tickTimer = schedule(tick, nextDelay(t));
  }

  // Bis zur nächsten fälligen Leertaste: die erste sofort, die erste Wiederholung nach der Verzögerung (mindestens
  // REPEAT_MS), danach je REPEAT_MS (wie tickRecording zählt). Aufgerundet: ein verspäteter Takt weckt den nächsten nie vor
  // der Fälligkeit.
  function nextDelay(t) {
    const first = Math.max(FIRST_REPEAT_MS, REPEAT_MS);
    const due = rec.startedAt + (rec.sent < 1 ? 0 : first + (rec.sent - 1) * REPEAT_MS);
    return Math.max(1, Math.ceil(due - t));
  }

  function release(terminal) {
    if (!pressed) return;
    pressed = false;
    if (pointerId !== null) {
      try {
        button.releasePointerCapture(pointerId);
      } catch {
        // schon frei
      }
    }
    if (!terminal) return;
    try {
      terminal.holdKey(SPACE_KEY, 'up');
    } catch (err) {
      logError(err);
    }
  }

  /**
   * Ende der Aufnahme: kein Takt mehr, genau ein Loslassen, dann Aufräumen oder Schluss. Nie verschachtelt: Löst
   * release() lostpointercapture synchron aus, kehrt der zweite Aufruf sofort zurück – Grund, Hinweis und Aufräumen bleiben
   * die des ersten.
   */
  function end(why, trigger = null, detail = null) {
    if (phase !== 'recording' || ending) return;
    ending = true;
    try {
      clearTick();
      endReason = why;
      endDetail = detail;
      endTrigger = trigger;
      endedAt = now();
      const terminal = getTerminal();
      const sawDictation = rec.on === true;
      if (why === 'escape' && sawDictation && terminal) {
        try {
          terminal.sendKeys([KEYS.ESCAPE]); // Claude verwirft die Aufnahme wie bei einer Esc im Terminal
        } catch (err) {
          logError(err);
        }
      }
      release(terminal);
      if (why === 'off') bridge.log('info', 'Diktat-Knopf: Diktat aus erkannt');
      if (terminal && typed > 0 && (why === 'off' || (!sawDictation && CLEANUP_ON.has(why)))) {
        phase = 'cleanup';
        triesLeft = CLEANUP_TRIES;
        cleanupTimer = schedule(cleanupStep, CLEANUP_DELAY_MS);
        render();
        return;
      }
      finish();
    } finally {
      ending = false;
    }
  }

  function cleanupStep() {
    cleanupTimer = null;
    if (phase !== 'cleanup') return;
    guard(() => {
      const terminal = getTerminal();
      if (!terminal || sessionLock() !== null) {
        finish();
        return;
      }
      const n = cleanupKeys({ ...rec, sent: typed }, terminal.screenSnapshot());
      if (n > 0) {
        if (terminal.sendKeys(Array.from({ length: n }, () => KEYS.BACKSPACE))) removed = n;
        finish();
        return;
      }
      triesLeft--;
      if (triesLeft > 0) cleanupTimer = schedule(cleanupStep, CLEANUP_DELAY_MS);
      else finish();
    });
  }

  function finish() {
    if (phase === null || phase === 'enable') return;
    const afterCleanup = phase === 'cleanup';
    clearTick();
    if (cleanupTimer !== null) {
      cancel(cleanupTimer);
      cleanupTimer = null;
    }
    if (stopListening) {
      const stop = stopListening;
      stopListening = null;
      try {
        stop();
      } catch (err) {
        logError(err);
      }
    }
    const why = endReason;
    const notes = [`${seconds(rec ? endedAt - rec.startedAt : 0)} s`];
    if (END_NOTES[why]) notes.push(END_NOTES[why]);
    if (removed > 0) notes.push(`${removed} Leerzeichen entfernt`); // de: Protokoll
    bridge.log('info', `Diktat-Knopf: Ende (${notes.join(', ')})`);
    const trigger = endTrigger;
    const detail = endDetail;
    phase = null;
    rec = null;
    typed = 0;
    pressed = false;
    source = null;
    pointerId = null;
    removed = 0;
    endReason = null;
    endDetail = null;
    endTrigger = null;
    if (why === 'off') showBanner('warn', VOICE_TEXTS.off);
    else if (why === 'not-ready') showBanner('warn', voiceTexts.notes.ended({ detail: detail ?? voiceTexts.notes.notReady }));
    else if (BANNERS[why]) showBanner('warn', BANNERS[why]);
    render();
    // Nach dem Aufräumen (≥ CLEANUP_DELAY_MS später) bleibt der Fokus, wo er ist: ein später Wechsel mit dem alten keydown
    // bliebe auf dem Reiter „Terminal“ hängen, bis die Taste noch einmal losgelassen wird. Auf dem Knopf
    // geht es mit der Tastatur weiter (neuer Versuch, Tab zum Menü „▾“).
    if (!afterCleanup && doc.activeElement === button) focusTerminal(trigger ?? undefined);
  }

  function onInput() {
    if (phase === 'recording') end('input');
    else if (phase === 'cleanup') finish(); // keine Rücktaste nach einer Eingabe des Nutzers
    else if (phase === 'enable') finishEnable('input'); // kein Enter, keine Rücktaste
  }

  function stop(why) {
    if (phase === 'recording') end(why);
    else if (phase === 'cleanup') finish();
    else if (phase === 'enable' && why !== 'hidden') finishEnable(why === 'exit' || why === 'restart' ? why : 'stop');
  }

  // ---------- Menü ----------

  if (overlays) overlays.track(isMenuOpen, () => menu.getBoundingClientRect());

  function rollTabIndex(current) {
    for (const item of items) setAttr(item, 'tabindex', item === current ? '0' : '-1');
  }

  function preferredItem() {
    const free = items.filter(item => !item.disabled);
    return free.find(item => item.getAttribute('aria-checked') === 'true') ?? free[0] ?? null;
  }

  function focusItem(item) {
    rollTabIndex(item);
    (item ?? menu).focus();
  }

  /**
   * Darf „Diktat einschalten“ jetzt? → `{ lock, screen }`: `lock` = Grund oder null, `screen` = der Schnappschuss, auf dem
   * die Prüfung beruht (Startpunkt für stepEnable). „Leer“ heißt: kein getippter Text (canEnable) und der Cursor direkt nach
   * der Eingabemarke.
   */
  function enableCheck() {
    if (phase !== null) return { lock: RUNNING, screen: null };
    const early = lockOf(ANY_PROMPT);
    if (early !== null) return { lock: early, screen: null };
    const view = visibleView();
    const lock = lockOf(view.prompt, view.footer);
    if (lock !== null) return { lock, screen: null };
    const ok = canEnable({ prompt: view.prompt, lock }) && cursorAtPromptStart(view.screen);
    return { lock: ok ? null : NOT_EMPTY, screen: ok ? view.screen : null };
  }

  /** Haken, Sperre und Grund neu; `initial` setzt den Fokus in das Menü (nur beim Öffnen). */
  function refreshMenu(initial) {
    const active = doc.activeElement;
    renderModes();
    const lock = enableCheck().lock;
    if (enableItem && enableItem.disabled !== (lock !== null)) enableItem.disabled = lock !== null;
    setText(reason, lock ?? '');
    setHidden(reason, lock === null);
    const focusInside = active === menu || items.includes(active);
    if (initial || (focusInside && (active === menu || active.disabled))) focusItem(preferredItem());
    else rollTabIndex(items.includes(active) ? active : preferredItem());
  }

  function armRefresh() {
    refreshTimer = schedule(() => {
      refreshTimer = null;
      if (!isMenuOpen()) return;
      refreshMenu(false);
      armRefresh();
    }, LOCK_REFRESH_MS);
  }

  function openMenu(byKey) {
    const rect = menuButton.getBoundingClientRect();
    menu.style.right = `${Math.max(0, Math.round(doc.documentElement.clientWidth - rect.right))}px`;
    openedByKey = byKey;
    setHidden(menu, false);
    setAttr(menuButton, 'aria-expanded', 'true');
    refreshMenu(true);
    armRefresh();
    if (overlays) overlays.changed();
  }

  function closeMenu() {
    if (!isMenuOpen()) return;
    setHidden(menu, true);
    setAttr(menuButton, 'aria-expanded', 'false');
    if (refreshTimer !== null) {
      cancel(refreshTimer);
      refreshTimer = null;
    }
    if (overlays) overlays.changed();
  }

  /** Schließt ohne Klick (Größenänderung, Ende von Claude); lag der Fokus im Menü, bekommt ihn das Terminal. */
  function dismissMenu() {
    const focusInside = isMenuOpen() && menu.contains(doc.activeElement);
    closeMenu();
    if (focusInside && getTerminal()) focusTerminal();
  }

  /** Nach einer Wahl oder Esc: mit der Tastatur geöffnet zurück auf den Pfeil, sonst ins Terminal (nach dem Loslassen). */
  function closeMenuBack(trigger) {
    closeMenu();
    if (openedByKey) menuButton.focus();
    else focusTerminal(trigger);
  }

  function chooseMode(value, trigger) {
    const next = normalizeMode(value);
    mode = next;
    bridge.send('voice-button-mode', { mode: next });
    closeMenuBack(trigger);
    render();
  }

  // „Diktat einschalten“: erst nur „/voice hold“ tippen; Enter schickt erst enableStep, wenn Claudes
  // Eingabezeile zweimal genau diesen Text zeigt. Der Fokus geht gleich ins Terminal (mit einer Taste nach dem Loslassen);
  // tippt der Nutzer dort, endet der Ablauf ohne Taste.
  function enable(trigger) {
    const check = enableCheck();
    if (check.lock !== null) {
      refreshMenu(false);
      return;
    }
    closeMenu();
    guard(() => {
      const terminal = getTerminal();
      const run = startEnable(check.screen, now());
      if (!terminal.sendKeys(ENABLE_TEXT_KEYS)) {
        showBanner('warn', BANNERS.enableKeyboard);
        return;
      }
      phase = 'enable';
      enableRun = run;
      stopListening = terminal.onUserInput(onInput);
      bridge.log('info', 'Diktat-Knopf: /voice hold getippt');
      enableTimer = schedule(enableStep, ENABLE_TICK_MS);
      render();
    });
    focusTerminal(trigger);
  }

  // Sperre während des Einschaltens: session-state (Freigabe, Frage, Claude arbeitet, Claude beendet) und der Schalter.
  function enableBlock() {
    return voiceLock({ sessionState, prompt: ANY_PROMPT, claudeRunning, switchRunning: switchRunning(), sessionSwitchRunning: sessionSwitchRunning(), overlayOpen: false });
  }

  function enableStep() {
    enableTimer = null;
    if (phase !== 'enable') return;
    guard(() => {
      const terminal = getTerminal();
      if (!terminal) {
        finishEnable('exit');
        return;
      }
      const r = stepEnable(enableRun, terminal.screenSnapshot(), now(), enableBlock());
      enableRun = r.run;
      if (r.done === null) {
        enableTimer = schedule(enableStep, ENABLE_TICK_MS);
        return;
      }
      if (r.keys.length > 0 && !terminal.sendKeys(r.keys)) {
        finishEnable('keyboard');
        return;
      }
      if (r.done === 'sent') finishEnable('sent');
      else finishEnable(r.why, r.reason, r.keys.length);
    });
  }

  /**
   * Schluss von „Diktat einschalten“: 'sent' (Enter ging hinaus) oder ein Grund aus ENABLE_NOTES. Protokoll nur mit festen
   * Wörtern; Hinweis bei jedem Abbruch außer Ende von Claude, Neustart und stop() von außen.
   */
  function finishEnable(why, reason = null, removedChars = 0) {
    if (phase !== 'enable') return;
    if (enableTimer !== null) {
      cancel(enableTimer);
      enableTimer = null;
    }
    if (stopListening) {
      const stopIt = stopListening;
      stopListening = null;
      try {
        stopIt();
      } catch (err) {
        logError(err);
      }
    }
    phase = null;
    enableRun = null;
    if (why === 'sent') {
      bridge.log('info', 'Diktat-Knopf: /voice hold gesendet');
    } else {
      const removedNote = removedChars > 0 ? `, ${removedChars} Zeichen entfernt` : ''; // de: Protokoll
      bridge.log('info', `Diktat-Knopf: /voice hold nicht gesendet (${ENABLE_NOTES[why] ?? ENABLE_NOTES.stop}${removedNote})`);
      const text = ENABLE_BANNER_REASONS[why] ?? reason;
      if (text) {
        const tail = removedChars > 0 ? voiceTexts.notes.tailRemoved : voiceTexts.notes.tailCheck;
        showBanner('warn', voiceTexts.notes.aborted({ reason: text, tail }));
      }
    }
    render();
  }

  // ---------- Ereignisse ----------

  button.addEventListener('pointerdown', ev => {
    if (ev.button !== 0 || mode !== 'hold' || phase !== null) return;
    if (!begin('pointer')) return;
    pointerId = ev.pointerId ?? null;
    try {
      button.setPointerCapture(ev.pointerId);
    } catch {
      // ohne Fang endet die Aufnahme mit pointerup am Dokument oder spätestens mit blur
    }
  });
  const releasePointer = ev => {
    if (phase !== 'recording' || source !== 'pointer' || ending) return;
    if (pointerId !== null && ev.pointerId !== undefined && ev.pointerId !== pointerId) return;
    end('release');
  };
  button.addEventListener('pointerup', releasePointer);
  button.addEventListener('pointercancel', releasePointer);
  button.addEventListener('lostpointercapture', releasePointer);
  doc.addEventListener('pointerup', releasePointer, true); // losgelassen neben dem Knopf (ohne Fang)

  button.addEventListener('click', ev => {
    const keyboard = !(ev.detail >= 1); // Leertaste: der Browser klickt beim Loslassen, ohne detail
    if (phase === 'recording') {
      if (source === 'pointer') return; // Halten endet mit dem Loslassen
      end(keyboard ? 'key' : 'click', ev);
      return;
    }
    if (phase !== null) return; // Aufräumen oder „Diktat einschalten“ läuft
    if (keyboard) begin('key');
    else if (mode === 'toggle') begin('click');
  });
  button.addEventListener('keydown', ev => {
    if (ev.isComposing || ev.ctrlKey || ev.altKey || ev.metaKey) return;
    if (ev.key === 'Enter') {
      ev.preventDefault(); // kein Klick des Browsers (er käme schon beim Drücken und bei jeder Wiederholung)
      if (ev.repeat) return;
      if (phase === 'recording') end('key', ev);
      else if (phase === null) begin('key');
      return;
    }
    if (ev.key === 'Escape' && phase === 'recording') {
      ev.preventDefault();
      end('escape', ev);
    }
  });
  button.addEventListener('mouseenter', () => render());
  button.addEventListener('focus', () => render());

  win.addEventListener('blur', () => {
    if (phase === 'recording' && source === 'pointer') end('blur');
  });
  doc.addEventListener('visibilitychange', () => {
    if (doc.visibilityState === 'hidden') stop('hidden');
  });
  win.addEventListener('pagehide', () => stop('pagehide'));

  menuButton.addEventListener('click', ev => {
    if (isMenuOpen()) closeMenu();
    else openMenu(!(ev.detail >= 1));
  });
  menu.addEventListener('keydown', ev => {
    if (ev.isComposing) return;
    if (ev.key === 'Escape') {
      ev.preventDefault();
      closeMenuBack(ev); // mit dem keydown: ins Terminal erst nach dem Loslassen
      return;
    }
    if (ev.key === 'Tab') {
      // Kein preventDefault: Der Browser führt Tab bzw. Umschalt+Tab vom Pfeil aus weiter.
      closeMenu();
      menuButton.focus();
      return;
    }
    if (ev.ctrlKey || ev.altKey || ev.metaKey) return;
    const free = items.filter(item => !item.disabled);
    const active = doc.activeElement;
    const target = moveFocus(free.map(keyOf), items.includes(active) ? keyOf(active) : null, ev.key);
    if (target === null) return;
    ev.preventDefault();
    focusItem(free.find(item => keyOf(item) === target));
  });
  // onPress: Enter beim Drücken ohne den Klick des Browsers – der Fokus geht dann erst nach dem Loslassen ins Terminal
  // (sonst erreichten Wiederholung und Loslassen von Enter Claude).
  for (const item of modeItems) onPress(item, ev => chooseMode(item.dataset.mode, ev));
  if (enableItem) onPress(enableItem, ev => enable(ev));
  // Klick außerhalb (Erfassungsphase, vor allem anderen) schließt, ohne den Fokus zu bewegen.
  doc.addEventListener('mousedown', ev => {
    if (!isMenuOpen() || menu.contains(ev.target) || menuButton.contains(ev.target)) return;
    closeMenu();
  }, true);
  win.addEventListener('resize', () => dismissMenu());
  setIcon(menuButton.querySelector('.status-symbol'), 'chevronDown', { size: 'small' });
  render();

  return {
    /** config.voice vom Host ({ buttonMode }); fehlt es oder ist der Wert unbekannt, gilt „Halten“. */
    applyConfig(voice) {
      mode = normalizeMode(voice && typeof voice === 'object' ? voice.buttonMode : undefined);
      if (isMenuOpen()) refreshMenu(false);
      render();
    },
    /**
     * Nachricht „session-state“ (Sperre); mitten in einer Aufnahme beendet „nicht bereit“ sie sofort, ebenso „Diktat
     * einschalten“ vor dem Enter (ohne Taste).
     */
    setSessionState(message) {
      sessionState = message && typeof message === 'object' ? message : null;
      if (phase !== null) {
        const lock = sessionLock();
        if (lock !== null) {
          if (phase === 'recording') end('not-ready', null, lock);
          else if (phase === 'enable') finishEnable('lock', lock);
          else finish();
        }
      }
      if (isMenuOpen()) refreshMenu(false);
      render();
    },
    /** Claude ist beendet (Nachricht „exit“): Aufnahme aus, Menü zu, Knopf unsichtbar. */
    claudeExited() {
      claudeRunning = false;
      stop('exit');
      dismissMenu();
      if (outputTimer !== null) {
        cancel(outputTimer);
        outputTimer = null;
      }
      render();
    },
    /** „Neu starten“: Claude läuft wieder. */
    restarted() {
      stop('restart');
      claudeRunning = true;
      render();
    },
    /** Hält der Knopf gerade die Leertaste, räumt auf oder schaltet Claudes Diktat ein (Sperre des Schalters)? */
    isRunning() {
      return phase !== null;
    },
    /** Beendet eine laufende Aufnahme von außen (mit dem Loslassen). */
    stop(why = 'stop') {
      stop(END_NOTES[why] !== undefined || CLEANUP_ON.has(why) ? why : 'stop');
    },
  };
}
