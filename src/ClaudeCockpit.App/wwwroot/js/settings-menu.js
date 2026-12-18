// settings-menu.js – Einstellungsmenü „⚙“ in der Statusleiste
// Zweck: Welche Einträge das Menü hat (reine Funktion settingsMenuItems) und was eine Wahl tut (createSettingsMenu auf dem
//        Menü-Baustein context-menu.js): Gruppe „Farbschema“ mit „Wie Windows“ (system), „Dunkel“ (dark), „Hell“ (light),
//        Trenner, seit Stufe B der Artefakte die zwei Einträge der Anzeige claude.ai (unten), Trenner, „Alle Einstellungen:
//        config.json im Editor öffnen“.
// Stand: 2026-12-17

import { onPress } from './dom.js';
import { UPDATE_AUTO, UPDATE_CHECK_NOW, UPDATE_SHOW, updateMenuItems } from './update-view.js';
import { settingsTexts } from './texts/settings.js';

/** Werte von config.json „theme“ in der Reihenfolge des Menüs. */
export const THEMES = Object.freeze(['system', 'dark', 'light']);

/** Werte von config.terminal.colorScheme in der Reihenfolge des Menüs. */
export const TERM_SCHEMES = Object.freeze(['werkbank', 'windows']);

const TERM_SCHEME_PREFIX = 'term-scheme:';
const FOCUS_VIEW = 'focus-view';
const THEME_PREFIX = 'theme:';
const OPEN_CONFIG = 'open-config';
const ARTIFACTS_IN_APP = 'artifacts-in-app';
const ARTIFACT_SIGNOUT = 'artifact-view-signout';
const TASKS_MCP = 'tasks-mcp';
const STATS_MCP = 'stats-mcp';
const PREREQUISITES = 'prerequisites';
const GUIDE = 'guide';

/**
 * Einträge des Einstellungsmenüs mit dem Haken beim wirksamen Farbschema.
 * @param {unknown} theme Wert von config.terminal.theme bzw. die letzte Wahl
 * @param {unknown} [artifactsInApp] config.sidebar.artifactsInApp bzw. die letzte Wahl (nur true gilt als an)
 * @param {unknown} [tasksMcp] config.sidebar.tasksMcp bzw. die letzte Wahl (nur true gilt als an)
 * @param {{ prerequisites?: boolean, termScheme?: unknown, focusView?: unknown, statsMcp?: unknown }} [options] statsMcp: „Statistik für
 *        Claude freigeben (MCP)“ direkt unter „Aufgaben für Claude …“, nur wenn nicht undefined (nur true gilt als an); prerequisites: „Voraussetzungen …“ (Zentrale);
 *        termScheme und focusView (nur Hauptseite): die Einträge „Farben des Terminals“ bzw. „Fokus-Ansicht“, nur wenn nicht undefined
 * @returns {object[]} Einträge für createContextMenu().open (items)
 */
export function settingsMenuItems(theme, artifactsInApp = false, tasksMcp = false,
  { prerequisites = false, termScheme = undefined, focusView = undefined, statsMcp = undefined, guide = false,
    update = undefined, now = undefined } = {}) {
  const current = THEMES.includes(theme) ? theme : 'system';
  const items = [{ kind: 'heading', label: settingsTexts.heading }];
  for (const value of THEMES) {
    items.push({ id: THEME_PREFIX + value, label: settingsTexts.theme[value], kind: 'radio', checked: value === current });
  }
  if (termScheme !== undefined) {
    const scheme = TERM_SCHEMES.includes(termScheme) ? termScheme : 'werkbank';
    items.push({ kind: 'separator' });
    items.push({ kind: 'heading', label: settingsTexts.termHeading });
    for (const value of TERM_SCHEMES) {
      items.push({ id: TERM_SCHEME_PREFIX + value, label: settingsTexts.termScheme[value], kind: 'radio', checked: value === scheme });
    }
  }
  items.push({ kind: 'separator' });
  if (focusView !== undefined) {
    items.push({ id: FOCUS_VIEW, label: settingsTexts.focusView, kind: 'check', checked: focusView === true });
  }
  // Schalter zusammen (Fokus-Ansicht, Artefakte, Aufgaben für Claude), dann ein Trenner, dann die Befehle.
  items.push({ id: ARTIFACTS_IN_APP, label: settingsTexts.artifactsInApp, kind: 'check', checked: artifactsInApp === true });
  items.push({ id: TASKS_MCP, label: settingsTexts.tasksMcp, kind: 'check', checked: tasksMcp === true, title: settingsTexts.tasksMcpTitle });
  if (statsMcp !== undefined) {
    items.push({ id: STATS_MCP, label: settingsTexts.statsMcp, kind: 'check', checked: statsMcp === true, title: settingsTexts.statsMcpTitle });
  }
  items.push(...updateMenuItems(update, now));
  items.push({ kind: 'separator' });
  items.push({ id: ARTIFACT_SIGNOUT, label: settingsTexts.artifactSignout });
  if (guide === true) {
    items.push({ kind: 'separator' });
    items.push({ id: GUIDE, label: settingsTexts.guide });
  }
  if (prerequisites === true) items.push({ id: PREREQUISITES, label: settingsTexts.prerequisites });
  items.push({ id: OPEN_CONFIG, label: settingsTexts.openConfig });
  return items;
}

/**
 * Knopf „⚙“ mit dem Einstellungsmenü.
 * @param {{ button: HTMLElement, menu: { open: (spec: object) => boolean, close: (trigger?: Event) => void,
 *           isOpen: () => boolean }, send: (type: string, fields: object) => void, getTheme: () => unknown,
 *           setTheme: (theme: string) => void, getArtifactsInApp?: () => unknown, setArtifactsInApp?: (on: boolean) => void,
 *           getTasksMcp?: () => unknown, setTasksMcp?: (on: boolean) => void,
 *           getStatsMcp?: () => unknown, setStatsMcp?: (on: boolean) => void,
 *           getTermScheme?: () => unknown, setTermScheme?: (scheme: string) => void,
 *           getFocusView?: () => unknown, setFocusView?: (on: boolean) => void,
 *           doc?: Document }} deps
 * @returns {{ isOpen(): boolean }}
 */
export function createSettingsMenu({
  button, menu, send, getTheme, setTheme, getArtifactsInApp = () => false, setArtifactsInApp = null,
  getTasksMcp = () => false, setTasksMcp = null, getStatsMcp = null, setStatsMcp = null, onPrerequisites = null, onGuide = null, doc = globalThis.document,
  getTermScheme = null, setTermScheme = null, getFocusView = null, setFocusView = null,
  getUpdate = null, onUpdateShow = null,
}) {
  function choose(id, trigger) {
    if (typeof id !== 'string') return;
    if (id === PREREQUISITES) {
      if (typeof onPrerequisites === 'function') onPrerequisites(trigger);
      return;
    }
    if (id === GUIDE) {
      if (typeof onGuide === 'function') onGuide(trigger);
      return;
    }
    if (id === UPDATE_SHOW) {
      if (typeof onUpdateShow === 'function') onUpdateShow(trigger);
      return;
    }
    if (id === UPDATE_CHECK_NOW) {
      send('update-check-now', {});
      return;
    }
    if (id === UPDATE_AUTO) {
      const view = typeof getUpdate === 'function' ? getUpdate() : null;
      send('update-auto-check', { on: !(view && view.autoCheck === true) });
      return;
    }
    if (id === OPEN_CONFIG) {
      send('open-config', {});
      return;
    }
    if (id === ARTIFACTS_IN_APP) {
      const on = getArtifactsInApp() !== true;
      if (typeof setArtifactsInApp === 'function') setArtifactsInApp(on);
      send('artifacts-in-app', { on });
      return;
    }
    if (id === TASKS_MCP) {
      const on = getTasksMcp() !== true;
      if (typeof setTasksMcp === 'function') setTasksMcp(on);
      send('tasks-mcp', { on });
      return;
    }
    if (id === STATS_MCP) {
      const on = !(typeof getStatsMcp === 'function' && getStatsMcp() === true);
      if (typeof setStatsMcp === 'function') setStatsMcp(on);
      send('stats-mcp', { on });
      return;
    }
    if (id === FOCUS_VIEW) {
      const on = !(typeof getFocusView === 'function' && getFocusView() === true);
      if (typeof setFocusView === 'function') setFocusView(on);
      send('focus-view', { on });
      return;
    }
    if (id.startsWith(TERM_SCHEME_PREFIX)) {
      const scheme = id.slice(TERM_SCHEME_PREFIX.length);
      if (!TERM_SCHEMES.includes(scheme)) return;
      if (typeof setTermScheme === 'function') setTermScheme(scheme);
      send('set-term-scheme', { scheme });
      return;
    }
    if (id === ARTIFACT_SIGNOUT) {
      send('artifact-view-signout', {});
      return;
    }
    if (!id.startsWith(THEME_PREFIX)) return;
    const value = id.slice(THEME_PREFIX.length);
    if (!THEMES.includes(value)) return;
    setTheme(value);
    send('set-theme', { theme: value });
  }

  onPress(button, ev => {
    if (menu.isOpen()) {
      menu.close(ev);
      return;
    }
    const keyboard = !!ev && ev.type === 'keydown';
    menu.open({
      items: settingsMenuItems(getTheme(), getArtifactsInApp(), getTasksMcp(), {
        prerequisites: typeof onPrerequisites === 'function',
        guide: typeof onGuide === 'function',
        termScheme: typeof getTermScheme === 'function' ? getTermScheme() : undefined,
        focusView: typeof getFocusView === 'function' ? getFocusView() : undefined,
        statsMcp: typeof getStatsMcp === 'function' ? getStatsMcp() : undefined,
        update: typeof getUpdate === 'function' ? getUpdate() : undefined,
        now: new Date(),
      }),
      anchor: button,
      opener: button,
      point: null,
      via: keyboard ? 'keyboard' : 'pointer',
      key: keyboard ? ev : null,
      restore: doc ? doc.activeElement : null,
      onChoose: (id, trigger) => choose(id, trigger),
    });
  });

  return {
    isOpen: () => menu.isOpen(),
  };
}
