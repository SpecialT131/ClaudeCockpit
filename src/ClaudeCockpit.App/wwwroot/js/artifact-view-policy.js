// artifact-view-policy.js – reine Regeln der Anzeige claude.ai in der Schublade
// Zweck: Breite der Schublade, solange die Anzeige darin steht; das Rechteck, das die Seite dem Host meldet
//        (artifact-view-bounds; der Host legt dort das native WebView2 der Anzeige darüber); die Überschneidung zweier
//        Rechtecke (Menüs und Dialoge über der Fläche, overlay-watch.js); der Zustand aus der Nachricht artifact-view und die
//        Texte je Zustand für die Schublade (artifact-view.js) und das Fenster (artifact-window.js). Kein DOM, keine Uhr.
// Stand: 2026-12-06

/** Anteil des Fensters, mindestens diese Breite, Platz für das Terminal, kleinste Breite. */
export const ARTIFACT_VIEW_SHARE = 0.5;
export const ARTIFACT_VIEW_MIN_WIDTH = 480;
export const ARTIFACT_VIEW_TERMINAL_KEEP = 360;
export const ARTIFACT_VIEW_FLOOR = 320;

import { artifactsTexts as T } from './texts/artifacts.js';

/** Phasen der Nachricht artifact-view (ArtifactViewPhase, klein geschrieben). */
export const ARTIFACT_VIEW_PHASES = Object.freeze(['closed', 'consent', 'loading', 'shown', 'failed', 'blocked']);

/** Verborgen: der Host blendet die Anzeige aus. */
export const HIDDEN_BOUNDS = Object.freeze({ visible: false, x: 0, y: 0, width: 0, height: 0 });

/**
 * Texte der Knöpfe und der Zeile „Im eigenen Fenster“ (Global Constraints). Seit „Mehrere Artefakte“ dazu die Texte der
 * Reiterleiste des Fensters der Zentrale: Laden, Keine Reiter, „‹Titel› schließen“ (Funktion), Schließen, Andere schließen, der
 * Name der Leiste und der Text eines nicht geladenen Reiters.
 */
export const VIEW_TEXT = Object.freeze({ ...T.view, closeTab: title => T.view.closeTab({ title }) });

/**
 * Symbole der Knöpfe: Das Symbol steht in einem eigenen Element vor dem
 * Wort, nie im Text – der Text wandert weiter (Menü, Tooltip, aria-label).
 */
export const VIEW_ICONS = Object.freeze({ back: 'back', browser: 'external', undock: 'release', dock: 'reframe', reload: 'refresh' });

const BLOCK_REASONS = Object.freeze({
  'debug-switch': T.state.reasons.debugSwitch,
  folder: T.state.reasons.folder,
  unreadable: T.state.reasons.unreadable,
});
/** Titel, wenn der Host keinen kennt; die Marke bleibt in beiden Sprachen gleich. */
const NO_TITLE = 'claude.ai';
const UNDOCKABLE = new Set(['loading', 'shown', 'failed']);

const finite = value => typeof value === 'number' && Number.isFinite(value);

/** Breite der Schublade in der Anzeige: max(50 %, 480), höchstens Fenster − 360, mindestens 320. */
export function artifactViewWidth(windowWidth) {
  const w = finite(windowWidth) && windowWidth > 0 ? windowWidth : 0;
  const want = Math.max(Math.floor(w * ARTIFACT_VIEW_SHARE), ARTIFACT_VIEW_MIN_WIDTH);
  return Math.max(ARTIFACT_VIEW_FLOOR, Math.min(want, Math.floor(w - ARTIFACT_VIEW_TERMINAL_KEEP)));
}

/** Breite beim Ziehen bzw. nach einer Größenänderung: in [min(480, oben), oben], oben = max(320, Fenster − 360). */
export function clampArtifactViewWidth(width, windowWidth) {
  const w = finite(windowWidth) && windowWidth > 0 ? windowWidth : 0;
  if (!finite(width)) return artifactViewWidth(w);
  const upper = Math.max(ARTIFACT_VIEW_FLOOR, Math.floor(w - ARTIFACT_VIEW_TERMINAL_KEEP));
  const lower = Math.min(ARTIFACT_VIEW_MIN_WIDTH, upper);
  return Math.min(upper, Math.max(lower, Math.round(width)));
}

/** Grenzen für den Griff der Seitenleiste in der Anzeige (sidebar.js: clamp(Fensterbreite, Wunsch), min, max für Pos1/Ende). */
export const ARTIFACT_VIEW_LIMITS = Object.freeze({
  clamp: (windowWidth, desired) => clampArtifactViewWidth(desired, windowWidth),
  min: 0,
  max: Number.MAX_SAFE_INTEGER,
});

const validRect = r => !!r && finite(r.left) && finite(r.top) && finite(r.right) && finite(r.bottom);

/** Überschneiden sich die Rechtecke ({ left, top, right, bottom }) mit Fläche? Nur Kante, leer, fehlend: nein. */
export function rectsOverlap(a, b) {
  if (!validRect(a) || !validRect(b)) return false;
  if (a.right <= a.left || a.bottom <= a.top || b.right <= b.left || b.bottom <= b.top) return false;
  return a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
}

/**
 * Rechteck für artifact-view-bounds (CSS-Pixel relativ zum Fenster der Seite).
 * @param {{ placeholder: { left: number, top: number, right: number, bottom: number } | null,
 *           handle?: { left: number, top: number, right: number, bottom: number } | null, sidebarOpen: boolean, tab: string,
 *           overlaps?: ((rect: object) => boolean) | null }} args placeholder: Fläche der Anzeige (null =
 *           nicht im Dokument gezeigt: zu oder abgedockt); handle: Griff der Seitenleiste (ohne Fläche: zählt nicht)
 * @returns {{ visible: boolean, x: number, y: number, width: number, height: number }}
 */
export function artifactViewBounds({ placeholder, handle = null, sidebarOpen, tab, overlaps = null }) {
  if (sidebarOpen !== true || tab !== 'artifacts' || !validRect(placeholder)) return HIDDEN_BOUNDS;
  let left = Math.round(placeholder.left);
  if (validRect(handle) && handle.right > handle.left && handle.bottom > handle.top) left = Math.max(left, Math.round(handle.right));
  const x = Math.max(0, left);
  const y = Math.max(0, Math.round(placeholder.top));
  const right = Math.round(placeholder.right);
  const bottom = Math.round(placeholder.bottom);
  if (right - x < 1 || bottom - y < 1) return HIDDEN_BOUNDS;
  const rect = { left: x, top: y, right, bottom };
  if (typeof overlaps === 'function') {
    let covered;
    try {
      covered = overlaps(rect) === true;
    } catch {
      covered = true; // nicht lesbar: lieber verborgen als über einem Menü
    }
    if (covered) return HIDDEN_BOUNDS;
  }
  return { visible: true, x, y, width: right - x, height: bottom - y };
}

/** Gleiche Meldung (alle fünf Werte)? null zählt nie als gleich. */
export function sameBounds(a, b) {
  if (!a || !b) return false;
  return a.visible === b.visible && a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height;
}

/**
 * Zustand aus der Nachricht artifact-view.
 * @returns {{ phase: string, key: string | null, title: string, detached: boolean, reason: string | null, docked: boolean }}
 */
export function artifactViewState(message) {
  const m = message && typeof message === 'object' ? message : {};
  const phase = ARTIFACT_VIEW_PHASES.includes(m.phase) ? m.phase : 'closed';
  const key = typeof m.key === 'string' && m.key !== '' ? m.key : null;
  const title = typeof m.title === 'string' ? m.title : '';
  const detached = m.detached === true;
  const reason = typeof m.reason === 'string' && m.reason !== '' ? m.reason : null;
  return { phase, key, title, detached, reason, docked: phase !== 'closed' && !detached };
}

/** Titel für Kopf und Fenster: der Titel des Eintrags, ohne ihn „claude.ai“. */
export function viewTitle(state) {
  const title = state && typeof state.title === 'string' ? state.title.trim() : '';
  return title !== '' ? state.title : NO_TITLE;
}

/** Symbole der Kästen je Zustand (Namen aus ICONS; Tests vergleichen diese Tabelle, nie ein Zeichen). */
export const STATE_ICONS = Object.freeze({ consent: 'info', loading: 'running', failed: 'error', blocked: 'warn' });

/**
 * Kasten in der Fläche bzw. Zustand im Kopf des Fensters; null ohne Kasten (angezeigt, zu).
 * @returns {{ level: 'info' | 'loading' | 'error' | 'warn', icon: string, text: string,
 *            actions: ('consent' | 'reload' | 'browser')[] } | null}
 */
export function stateView(phase, reason) {
  switch (phase) {
    case 'consent': return { level: 'info', icon: STATE_ICONS.consent, text: T.state.consent, actions: ['consent'] };
    case 'loading': return { level: 'loading', icon: STATE_ICONS.loading, text: T.state.loading, actions: [] };
    case 'failed':
      return { level: 'error', icon: STATE_ICONS.failed, text: reason === 'crashed' ? T.state.crashed : T.state.loadFailed, actions: ['reload', 'browser'] };
    case 'blocked': {
      const why = BLOCK_REASONS[reason] ?? BLOCK_REASONS.unreadable;
      return { level: 'warn', icon: STATE_ICONS.blocked, text: T.state.blocked({ why }), actions: ['browser'] };
    }
    default: return null;
  }
}

/** Phasen eines Reiters in der Nachricht artifact-tabs. */
export const ARTIFACT_TAB_PHASES = Object.freeze(['not-loaded', 'consent', 'loading', 'shown', 'failed', 'blocked']);

/**
 * Symbol je Phase in der Leiste und in der Karte (angezeigt: keins) und das Wort für Bildschirmleser und Tooltip (angezeigt: keins).
 * Die Symbole sind Codepunkte der Symbolschrift (Segoe Fluent Icons, Rückfall Segoe MDL2 Assets; beide haben alle fünf, geprüft):
 * Ring EA3A (ein hohler Kreis; E91F wäre gefüllt und läse sich als „aktiv“), Info E946, Wiederholen E72C, Fehler EA39, Warnung E7BA – sonst zeigte ℹ ein Serifen-i aus einer Ersatzschrift. Die Schrift setzt files.css.
 */
const TAB_MARKS = Object.freeze({
  'not-loaded': { symbol: '\uEA3A', word: T.tabs.marks.notLoaded },
  consent: { symbol: '\uE946', word: T.tabs.marks.consent },
  loading: { symbol: '\uE72C', word: T.tabs.marks.loading },
  shown: { symbol: '', word: '' },
  failed: { symbol: '\uEA39', word: T.tabs.marks.failed },
  blocked: { symbol: '\uE7BA', word: T.tabs.marks.blocked },
});

/** Symbol des ✕ in der Leiste (Segoe Fluent Icons „ChromeClose“ E711, auch in Segoe MDL2 Assets). */
export const TAB_CLOSE_SYMBOL = '\uE711';

/** Tooltip eines Reiters: der Titel, dahinter der Zustand (angezeigt: nur der Titel). */
export function tabTooltip(title, phase) {
  const word = tabMark(phase).word;
  return word !== '' ? `${title} – ${word}` : title;
}

/** Symbol und Wort eines Reiters; unbekannte Phase wie „nicht geladen“. */
export function tabMark(phase) {
  return TAB_MARKS[phase] ?? TAB_MARKS['not-loaded'];
}

/**
 * Reiter aus der Nachricht artifact-tabs: nur key, title, phase
 * und reason werden übernommen, alles andere fällt weg. Einträge ohne Schlüssel und doppelte Schlüssel entfallen; die Kennung
 * des vorderen Reiters, der nicht vorkommt, wird zum ersten (leere Liste: null).
 * @returns {{ front: string | null, tabs: { key: string, title: string, phase: string, reason: string | null }[] }}
 */
export function artifactTabsState(message) {
  const m = message && typeof message === 'object' ? message : {};
  const seen = new Set();
  const tabs = [];
  for (const entry of Array.isArray(m.tabs) ? m.tabs : []) {
    if (!entry || typeof entry !== 'object' || typeof entry.key !== 'string' || entry.key === '' || seen.has(entry.key)) continue;
    seen.add(entry.key);
    tabs.push({
      key: entry.key,
      title: typeof entry.title === 'string' ? entry.title : '',
      phase: ARTIFACT_TAB_PHASES.includes(entry.phase) ? entry.phase : 'not-loaded',
      reason: typeof entry.reason === 'string' && entry.reason !== '' ? entry.reason : null,
    });
  }
  const front = typeof m.front === 'string' && seen.has(m.front) ? m.front : (tabs[0]?.key ?? null);
  return { front, tabs };
}

/** „Abdocken“ nur, wenn etwas angezeigt wird (wie ArtifactViewSession.Undock). */
export function canUndock(phase) {
  return UNDOCKABLE.has(phase);
}
