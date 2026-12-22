// status-bar.js – Statusleiste unten im Hauptfenster
// Stand: 2026-12-22

import { onPress, setAttr, dropAttr } from './dom.js';
import { setIcon } from './icons.js';
import { statusBarTexts as T } from './texts/status-bar.js';
import { UPDATE_ICON, describeUpdateButton } from './update-view.js';

/** Symbol der Fehler und Warnungen der Statusleiste (Name in ICONS; Tests vergleichen den Namen, nie ein Zeichen). */
const ERROR_ICON = 'error';
/** Text des Punkts am Knopf „Aufgaben“ (Tests vergleichen diese Konstante, nicht das Zeichen). */
export const TASKS_DOT_TEXT = ' ●';
const FRAME_VIEWS = Object.freeze({
  release: Object.freeze({ shown: true, icon: 'release', text: T.frame.release.text, title: T.frame.release.title, action: 'release' }),
  request: Object.freeze({ shown: true, icon: 'reframe', text: T.frame.request.text, title: T.frame.request.title, action: 'request' }),
  none: Object.freeze({ shown: false, icon: 'release', text: T.frame.release.text, title: '', action: null }),
});

/**
 * Knopf des Rahmens aus frame-state: framed → „Lösen“, detached mit laufender Zentrale → „⇤ In den
 * Rahmen“, sonst verborgen.
 * @returns {{ shown: boolean, icon: string, text: string, title: string, action: 'release' | 'request' | null }}
 */
export function describeFrame(frame, central) {
  if (frame === 'framed') return { ...FRAME_VIEWS.release };
  if (frame === 'detached' && central === true) return { ...FRAME_VIEWS.request };
  return { ...FRAME_VIEWS.none };
}

/**
 * Inhalt der Statusleiste aus session.info ({ cwd, claudePath, claudeSource, conpty, osBuild }).
 * @returns {{ claude: { state: string, icon: string | null, text: string, title: string },
 *             conpty: { state: string, icon: string | null, text: string, title: string } }}
 */
export function describeSession(info) {
  const data = info || {};
  return { claude: describeClaude(data), conpty: describeConpty(data.conpty) };
}

/** Längste Anzeige des Claude-Pfads in der Statusleiste (Zeichen; die CSS-Kappung 34ch bleibt als Schutz). */
export const CLAUDE_PATH_MAX = 34;

/**
 * Kürzt `text` auf höchstens max Zeichen (Codepunkte, nie mitten in einem Ersatzzeichenpaar) in der Mitte mit „…“:
 * Anfang + „…“ + Ende, das Ende behält den Dateinamen (ab dem letzten „\“ oder „/“) und, wenn der Anfang danach noch mindestens
 * zehn Zeichen behält, auch den Ordner davor. Ist der Dateiname allein zu lang, bleibt „…“ + sein Ende; ohne Trennzeichen
 * hälftig Anfang und Ende. Kurzer Text bleibt unverändert.
 * @param {string} text
 * @param {number} [max]
 * @returns {string}
 */
export function middleEllipsis(text, max = CLAUDE_PATH_MAX) {
  const chars = Array.from(typeof text === 'string' ? text : '');
  const limit = Math.max(1, Math.floor(Number(max)) || 1);
  if (chars.length <= limit) return chars.join('');
  if (limit === 1) return '…';
  const separators = [];
  chars.forEach((ch, i) => { if (ch === '\\' || ch === '/') separators.push(i); });
  if (separators.length === 0) {
    const tail = Math.floor((limit - 1) / 2);
    return chars.slice(0, limit - 1 - tail).join('') + '…' + chars.slice(chars.length - tail).join('');
  }
  let start = separators[separators.length - 1];
  if (chars.length - start + 1 > limit) return '…' + chars.slice(chars.length - (limit - 1)).join('');
  for (let k = separators.length - 2; k >= 0; k--) {
    const more = chars.length - separators[k];
    if (limit - 1 - more < 10) break;
    start = separators[k];
  }
  const head = limit - 1 - (chars.length - start);
  return chars.slice(0, head).join('') + '…' + chars.slice(start).join('');
}

function describeClaude(data) {
  const path = nonEmpty(data.claudePath);
  const lines = [];
  if (path) lines.push(T.claude.pathLine({ path }));
  else lines.push(T.claude.notFoundTitle);
  const source = nonEmpty(data.claudeSource);
  if (source) lines.push(T.claude.sourceLine({ source }));
  const cwd = nonEmpty(data.cwd);
  if (cwd) lines.push(T.claude.cwdLine({ cwd }));
  return path
    ? { state: 'ok', icon: null, text: middleEllipsis(path), title: lines.join('\n') }
    : { state: 'error', icon: ERROR_ICON, text: T.claude.notFound, title: lines.join('\n') };
}

function describeConpty(description) {
  const full = nonEmpty(description);
  if (!full) {
    return {
      state: 'error', icon: ERROR_ICON, text: T.conpty.notLoaded,
      title: T.conpty.notLoadedTitle,
    };
  }
  // „ConPTY gebündelt 1.25.2609.30003“ → sichtbar „ConPTY gebündelt“, die Version steht im Tooltip.
  const short = full.replace(/\s+\d+(\.\d+)+$/, '');
  return { state: 'ok', icon: null, text: short, title: full };
}

/**
 * „Modell · Effort“ aus session-state ({ model, modelId, effort, … }) und dem vorläufigen Wert des Schalters
 * (`pending` = { kind: 'effort' | 'model', value, turnStarted } oder null). `model`/`effort` = die angezeigten Werte
 * (vorläufig vor gemeldet; null = unbekannt) – die eine Quelle auch für die Haken der Auswahl (model-switch.js).
 * Ist Ultracode an (`ultracode` === true), steht es nach dem Effort und im Tooltip.
 * @returns {{ text: string, title: string, pending: boolean, model: string | null, effort: string | null }}
 */
export function describeSessionState(state, pending) {
  const data = state || {};
  const shown = pending && (pending.kind === 'effort' || pending.kind === 'model') ? nonEmpty(pending.value) : null;
  const pendingModel = shown !== null && pending.kind === 'model';
  const model = pendingModel ? shown : nonEmpty(data.model);
  const effort = shown !== null && pending.kind === 'effort' ? shown : nonEmpty(data.effort);
  const ultracode = data.ultracode === true;   // nur „an“ zeigen; aus und unbekannt sehen gleich aus
  const levels = model || effort || ultracode ? `${model || '–'} · ${effort || '–'}` : '–';
  const text = ultracode ? `${levels} · ${T.model.ultracode}` : levels;
  // Die Modellkennung gehört zum gemeldeten Modell; beim vorläufigen Modell fehlt sie.
  const modelId = pendingModel ? null : nonEmpty(data.modelId);
  const lines = [
    model ? (modelId && modelId !== model ? T.model.modelWithIdLine({ model, id: modelId }) : T.model.modelLine({ model }))
      : modelId ? T.model.modelIdLine({ id: modelId }) : T.model.modelUnknown,
    T.model.effortLine({ effort: effort || T.model.effortUnknown }),
  ];
  if (ultracode) lines.push(T.model.ultracodeLine);
  if (shown !== null) lines.push(T.model.pendingNote);
  return { text, title: lines.join('\n'), pending: shown !== null, model, effort };
}

const HOOK_VIEWS = Object.freeze({
  ok: Object.freeze({ state: 'ok', icon: 'check', text: T.hooks.ok.text, title: T.hooks.ok.title }),
  pending: Object.freeze({
    state: 'pending', icon: 'pending', text: T.hooks.pending.text, title: T.hooks.pending.title,
  }),
  off: Object.freeze({
    state: 'warn', icon: 'warn', text: T.hooks.off.text,
    title: T.hooks.off.title,
  }),
});

/**
 * Hook-Zustand aus session-state.hooks ("pending" | "ok" | "off"); fehlend oder unbekannt gilt als „warten“.
 * @returns {{ state: 'ok' | 'pending' | 'warn', icon: 'check' | 'pending' | 'warn', text: string, title: string }}
 */
export function describeHooks(hooks) {
  const view = hooks === 'ok' || hooks === 'off' ? HOOK_VIEWS[hooks] : HOOK_VIEWS.pending;
  return { ...view };
}

function nonEmpty(value) {
  return typeof value === 'string' && value.trim().length > 0 ? value : null;
}

/** Sprechtext und Titelzusatz des Warnsymbols am Knopf „Archiv“ je Grund aus archive-alert. */
const ARCHIVE_ALERT_TEXTS = T.archiveAlert;

/**
 * Warnsymbol am Knopf „Archiv“ aus archive-alert.reason: room → „zu wenig Platz“, space
 * → „wenig Platz“, sonst aus. Symbolname aus ICONS, nie ein Zeichen.
 * @returns {{ on: boolean, icon: 'warn', text: string }}
 */
export function describeArchiveAlert(reason) {
  const text = reason === 'room' || reason === 'space' ? ARCHIVE_ALERT_TEXTS[reason] : null;
  return text ? { on: true, icon: 'warn', text } : { on: false, icon: 'warn', text: '' };
}

/**
 * Punkt am Knopf „⏱ Aufgaben“ aus tasks-dot:
 * je nur eine ganze Zahl > 0 zählt; der Punkt erscheint, wenn eine zählt.
 * @returns {{ on: boolean, text: string }} text = Sprechtext („1 neues Ergebnis“, „‹n› neue Ergebnisse“, „‹m› zu prüfen“,
 *          beides mit Komma) oder ''
 */
export function describeTasksDot(count, review = 0) {
  const parts = [];
  if (Number.isInteger(count) && count > 0) parts.push(T.tasksDot.newResults({ count }));
  if (Number.isInteger(review) && review > 0) parts.push(T.tasksDot.toReview({ count: review }));
  return parts.length === 0 ? { on: false, text: '' } : { on: true, text: parts.join(', ') };
}

/**
 * @param {{ claude: HTMLElement, conpty: HTMLElement, searchButton: HTMLButtonElement, agentWindow?: HTMLButtonElement, archive?: HTMLButtonElement, tasks?: HTMLButtonElement, central?: HTMLButtonElement, frame?: HTMLButtonElement, update?: HTMLButtonElement }} elements
 *        claude/conpty: je ein .status-item mit den Kindern .status-symbol und .status-value; tasks mit den Kindern
 *        .status-dot und .status-dot-text
 * @param {{ onSearch: () => void, onAgentWindow?: () => void, onArchive?: () => void, onTasks?: () => void, onCentral?: () => void,
 *           onFrameRelease?: () => void, onFrameRequest?: () => void, onFrameGone?: () => void,
 *           onUpdate?: () => void, onUpdateGone?: () => void }} handlers
 */
export function createStatusBar(elements, handlers) {
  elements.searchButton.addEventListener('click', () => handlers.onSearch());

  // Symbole der Knöpfe: ein Platz je Knopf, gefüllt aus ICONS. Die Knöpfe der Fenstergruppe
  // zeigen nie ihr Wort (cockpit.css), das Symbol steht von Anfang an.
  const BUTTON_ICONS = [
    [elements.searchButton, '.button__icon', 'search'], [elements.sidebarToggle, '.button__icon', 'sidebar'],
    [elements.settings, '.button__icon', 'settings'], [elements.agentWindow, '.status-symbol', 'agentWindow'],
    [elements.archive, '.status-symbol', 'archive'], [elements.tasks, '.status-symbol', 'tasks'],
    [elements.central, '.status-symbol', 'central'],
  ];
  for (const [button, selector, name] of BUTTON_ICONS) if (button) setIcon(button.querySelector(selector), name);

  const windowState = { open: false, available: false };
  const windowButton = elements.agentWindow || null;
  function drawAgentWindow() {
    if (!windowButton) return;
    setAttr(windowButton, 'aria-pressed', String(windowState.open));
    if (windowState.available) {
      dropAttr(windowButton, 'aria-disabled');
      windowButton.title = windowState.open ? T.windows.agentWindowFront : T.windows.agentWindowOpen;
    } else {
      setAttr(windowButton, 'aria-disabled', 'true');
      windowButton.title = T.windows.agentWindowLocked;
    }
  }
  if (windowButton) {
    onPress(windowButton, () => {
      if (windowState.available && handlers.onAgentWindow) handlers.onAgentWindow();
    });
    drawAgentWindow();
  }

  const archiveState = { open: false, alert: describeArchiveAlert(null) };
  const archiveButton = elements.archive || null;
  const archiveAlert = archiveButton ? archiveButton.querySelector('.status-alert') : null;
  const archiveSpoken = archiveButton ? archiveButton.querySelector('.status-alert-text') : null;
  function drawArchive() {
    if (!archiveButton) return;
    setAttr(archiveButton, 'aria-pressed', String(archiveState.open));
    const alert = archiveState.alert;
    const base = archiveState.open ? T.windows.archiveFront : T.windows.archiveOpen;
    archiveButton.title = alert.on ? `${base} · ${alert.text}` : base;
    if (archiveAlert) {
      setIcon(archiveAlert, alert.on ? alert.icon : null, { size: 'small' });
      if (archiveAlert.hidden !== !alert.on) archiveAlert.hidden = !alert.on;
    }
    if (archiveSpoken && archiveSpoken.textContent !== alert.text) archiveSpoken.textContent = alert.text;
  }
  if (archiveButton) {
    onPress(archiveButton, () => { if (handlers.onArchive) handlers.onArchive(); });
    drawArchive();
  }

  const tasksState = { open: false, dot: describeTasksDot(0) };
  const tasksButton = elements.tasks || null;
  const tasksDot = tasksButton ? tasksButton.querySelector('.status-dot') : null;
  const tasksSpoken = tasksButton ? tasksButton.querySelector('.status-dot-text') : null;
  function drawTasks() {
    if (!tasksButton) return;
    setAttr(tasksButton, 'aria-pressed', String(tasksState.open));
    const base = tasksState.open ? T.windows.tasksFront : T.windows.tasksOpen;
    tasksButton.title = tasksState.dot.on ? `${base} · ${tasksState.dot.text}` : base;
    if (tasksDot) {
      if (tasksDot.hidden !== !tasksState.dot.on) tasksDot.hidden = !tasksState.dot.on;
      const shown = tasksState.dot.on ? TASKS_DOT_TEXT : ''; // nur sichtbar mit Text: textContent bleibt sonst sauber (wie sidebar.js)
      if (tasksDot.textContent !== shown) tasksDot.textContent = shown;
    }
    if (tasksSpoken && tasksSpoken.textContent !== tasksState.dot.text) tasksSpoken.textContent = tasksState.dot.text;
  }
  if (tasksButton) {
    onPress(tasksButton, () => { if (handlers.onTasks) handlers.onTasks(); });
    drawTasks();
  }

  const centralButton = elements.central || null;
  if (centralButton) {
    centralButton.title = T.windows.central;
    onPress(centralButton, () => { if (handlers.onCentral) handlers.onCentral(); });
  }

  // Rahmen: „Lösen“ bzw. „In den Rahmen“ nach frame-state, sonst verborgen.
  const frameButton = elements.frame || null;
  let frameView = describeFrame(null, false);
  function drawFrame() {
    if (!frameButton) return;
    const doc = frameButton.ownerDocument ?? globalThis.document ?? null;
    const hadFocus = !!doc && doc.activeElement === frameButton;
    const symbol = frameButton.querySelector('.status-symbol');
    const value = frameButton.querySelector('.status-value');
    setIcon(symbol, frameView.icon);
    if (value && value.textContent !== frameView.text) value.textContent = frameView.text;
    if (frameView.title) {
      if (frameButton.title !== frameView.title) frameButton.title = frameView.title;
    } else dropAttr(frameButton, 'title');
    if (frameButton.hidden !== !frameView.shown) frameButton.hidden = !frameView.shown;
    if (hadFocus && !frameView.shown && handlers.onFrameGone) handlers.onFrameGone();
  }
  if (frameButton) {
    onPress(frameButton, () => {
      if (frameView.action === 'release' && handlers.onFrameRelease) handlers.onFrameRelease();
      else if (frameView.action === 'request' && handlers.onFrameRequest) handlers.onFrameRequest();
    });
    drawFrame();
  }

  // Update: Knopf mit Symbol und Version, nur bei enabled und „bereit“ (update-view.js); Klick
  // öffnet den Dialog (onUpdate). Verschwindet der Knopf mit dem Fokus, ruft die Leiste onUpdateGone (main.js: Fokus in die Ansicht).
  const updateButton = elements.update || null;
  let updateView = describeUpdateButton(null);
  function drawUpdate() {
    if (!updateButton) return;
    const doc = updateButton.ownerDocument ?? globalThis.document ?? null;
    const hadFocus = !!doc && doc.activeElement === updateButton;
    const symbol = updateButton.querySelector('.status-symbol');
    const value = updateButton.querySelector('.status-value');
    setIcon(symbol, UPDATE_ICON);
    if (value && value.textContent !== updateView.text) value.textContent = updateView.text;
    if (updateView.title) {
      if (updateButton.title !== updateView.title) updateButton.title = updateView.title;
    } else dropAttr(updateButton, 'title');
    if (updateButton.hidden !== !updateView.shown) updateButton.hidden = !updateView.shown;
    if (hadFocus && !updateView.shown && handlers.onUpdateGone) handlers.onUpdateGone();
  }
  if (updateButton) {
    onPress(updateButton, () => {
      if (updateView.shown && handlers.onUpdate) handlers.onUpdate();
    });
    drawUpdate();
  }

  function fill(item, model) {
    item.dataset.state = model.state;
    item.title = model.title;
    setIcon(item.querySelector('.status-symbol'), model.icon);
    item.querySelector('.status-value').textContent = model.text;
  }

  return {
    update(info) {
      const model = describeSession(info);
      fill(elements.claude, model.claude);
      fill(elements.conpty, model.conpty);
    },
    /** Knopf „Agentenfenster“: open = Fenster offen (aria-pressed), available = Hooks vorhanden; Fehlendes bleibt wie es war. */
    setAgentWindow({ open, available } = {}) {
      if (typeof open === 'boolean') windowState.open = open;
      if (typeof available === 'boolean') windowState.available = available;
      drawAgentWindow();
    },
    /** Knopf „Archiv“: open = Archivfenster offen (aria-pressed), alert = Grund des Warnsymbols aus archive-alert ('room', 'space'
     *  oder null); Fehlendes bleibt wie es war. */
    setArchive({ open, alert } = {}) {
      if (typeof open === 'boolean') archiveState.open = open;
      if (alert !== undefined) archiveState.alert = describeArchiveAlert(alert);
      drawArchive();
    },
    /** Knopf „⏱ Aufgaben“: open = Fenster „Aufgaben“ offen (aria-pressed); Fehlendes bleibt wie es war. */
    setTasks({ open } = {}) {
      if (typeof open === 'boolean') tasksState.open = open;
      drawTasks();
    },
    /** Punkt am Knopf „⏱ Aufgaben“ (tasks-dot): ungesehene Läufe und Aufgaben „zu prüfen“; beides 0 → kein Punkt. */
    setTasksDot(count, review = 0) {
      tasksState.dot = describeTasksDot(count, review);
      drawTasks();
    },
    /** Knopf „Update“ nach der Nachricht update (UpdateView des Hosts); null oder nicht „bereit“ verbirgt ihn. */
    setUpdate(view) {
      updateView = describeUpdateButton(view);
      drawUpdate();
    },
    /** Knopf des Rahmens nach frame-state { frame, central }. */
    setFrame({ frame, central } = {}) {
      frameView = describeFrame(frame, central === true);
      drawFrame();
    },
  };
}
