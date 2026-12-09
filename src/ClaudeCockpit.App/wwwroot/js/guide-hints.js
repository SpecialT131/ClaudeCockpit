// guide-hints.js – Tabelle der Hinweise der „Ersten Anleitung“ und alle festen Texte
// Zweck: Eine Stelle für alle Hinweise (Kennung, Version, Fenster, Auslöser, Ziel, Lage) und ihre Texte je Sprache (`{ de, en }`).
//        Reine Daten und kleine Hilfen ohne DOM; Blase, Ring und Dialog und der reine Ablauf (guide-plan.js) lesen nur hier.
// Stand: 2026-12-05

import { uiLang } from './locale.js';

/** Sprache der Texte: die der Seite. */
export const GUIDE_LANG = uiLang();

/** notReady der Hauptsitzung, solange Claude arbeitet: das erste Mal gilt als „erstes Enter“. */
export const NOT_READY_WORKING = 'working';

const hint = (h) => Object.freeze({
  v: 1, series: null, side: null, align: null, tall: false, band: false, needsProjects: false, ...h,
});

const legendRow = (icon, name, text, onlyIfVisible) =>
  Object.freeze(onlyIfVisible === undefined
    ? { icon, name, text }
    : { icon, name, text, onlyIfVisible });

/** Alle Hinweise, in der Reihenfolge der Entwürfe (Zentrale, Cockpit, Agentenfenster). */
export const GUIDE_HINTS = Object.freeze([
  // ---- Zentrale ----
  hint({ id: 'central.projects', win: 'central', kind: 'bubble', series: 'central', trigger: 'series',
    target: '#central-list', side: 'right', tall: true, band: true,
    title: { de: 'Projekte und Sitzungen', en: 'Projects and sessions' },
    text: {
      de: 'Links stehen deine Projekte und darin ihre Sitzungen – so heißen hier die Chats mit Claude. Ein Klick auf eine Sitzung zeigt rechts ihre letzten Nachrichten.',
      en: 'Your projects are on the left, with their sessions below them – that is what the chats with Claude are called here. Click a session to see its latest messages on the right.',
    },
    textEmpty: {
      de: 'Hier stehen bald deine Projekte und darin ihre Sitzungen – so heißen hier die Chats mit Claude. Ein Projekt ist ein Ordner, in dem Claude gearbeitet hat.',
      en: 'Your projects will appear here, with their sessions below them – that is what the chats with Claude are called here. A project is a folder where Claude has worked.',
    } }),
  hint({ id: 'central.add', win: 'central', kind: 'bubble', series: 'central', trigger: 'series',
    target: '#central-open-folder', side: 'right', band: true,
    title: { de: 'Projekt aufnehmen', en: 'Add a project' },
    text: {
      de: 'Wähle mit „Ordner öffnen …“ einen Ordner oder zieh ihn auf dieses Fenster – Claude beginnt darin eine neue Sitzung. Danach steht der Ordner als Projekt in der Liste.',
      en: 'Choose a folder with "Open folder…" or drag it onto this window – Claude starts a new session in it. The folder then appears in the list as a project.',
    } }),
  hint({ id: 'central.scope', win: 'central', kind: 'bubble', series: 'central', trigger: 'series',
    target: '#central-list .wb-row--all[data-key="all"]', side: 'right', band: true, needsProjects: true,
    title: { de: 'Alles, ein Projekt oder eine Sitzung', en: 'Everything, one project or one session' },
    text: {
      de: '„Alle Projekte“ zeigt alles, ein Projekt alles aus seinem Ordner, eine Sitzung nur das, was zu ihr gehört. Die Reiter oben folgen dieser Wahl.',
      en: '"All projects" shows everything, a project shows everything from its folder, a session shows only what belongs to it. The tabs at the top follow this choice.',
    } }),
  hint({ id: 'central.tabs', win: 'central', kind: 'bubble', series: 'central', trigger: 'series',
    target: '#central-areas', side: 'below', align: 'start',
    title: { de: 'Reiter', en: 'Tabs' },
    text: {
      de: 'Hier wechselst du zwischen Sitzungen, Dateien, Artefakten, Aufgaben und Statistik. Jeder Reiter erklärt beim ersten Öffnen kurz, was er zeigt.',
      en: 'Switch here between sessions, files, artifacts, tasks and statistics. Each tab briefly explains what it shows the first time you open it.',
    } }),
  hint({ id: 'central.resume', win: 'central', kind: 'bubble', trigger: 'detail',
    target: '#central-detail .wb-actions > .wb-btn--primary', side: 'below', align: 'start',
    title: { de: 'Weiterarbeiten', en: 'Keep working' },
    text: {
      de: '„Fortsetzen“ öffnet die Sitzung in einem Cockpit-Fenster; dort schreibst du mit Claude weiter. Läuft sie schon im Cockpit, holt ein Klick auf sie links ihr Fenster nach vorn.',
      en: '"Resume" opens the session in a Cockpit window, where you continue writing with Claude. If it is already running in a Cockpit, clicking it on the left brings its window to the front.',
    } }),
  hint({ id: 'central.tab.files', win: 'central', kind: 'bubble', trigger: 'tab',
    target: '#central-tab-files', side: 'below', align: 'start',
    title: { de: 'Dateien', en: 'Files' },
    text: {
      de: 'Die Dateien im Ordner des gewählten Projekts oder der Sitzung; ohne Suche stehen oben die noch nicht committeten. Ein Klick zeigt die Vorschau, ein Doppelklick öffnet den Editor.',
      en: 'The files in the folder of the selected project or session; without a search, the ones not yet committed come first. A click shows the preview, a double-click opens the editor.',
    } }),
  hint({ id: 'central.tab.artifacts', win: 'central', kind: 'bubble', trigger: 'tab',
    target: '#central-tab-artifacts', side: 'below', align: 'start',
    title: { de: 'Artefakte', en: 'Artifacts' },
    text: {
      de: 'Seiten und Dokumente auf claude.ai, die Claude in deinen Sitzungen erstellt, geändert oder gelesen hat. Bei einem Projekt aus all seinen Sitzungen, bei einer Sitzung nur aus dieser.',
      en: 'Pages and documents on claude.ai that Claude created, changed or read in your sessions. For a project, from all its sessions; for a session, only from that one.',
    } }),
  hint({ id: 'central.tab.tasks', win: 'central', kind: 'bubble', trigger: 'tab',
    target: '#central-tab-tasks', side: 'below', align: 'start',
    title: { de: 'Aufgaben', en: 'Tasks' },
    text: {
      de: 'Aufträge, die Claude nach Zeitplan ohne Terminal erledigt, mit allen Läufen. Bei einem Projekt oder einer Sitzung stehen hier nur die Aufgaben ihres Ordners.',
      en: 'Prompts that Claude carries out on a schedule without a terminal, with all their runs. For a project or a session, only the tasks of its folder are shown.',
    } }),
  hint({ id: 'central.tab.stats', win: 'central', kind: 'bubble', trigger: 'tab',
    target: '#central-tab-stats', side: 'below', align: 'start',
    title: { de: 'Statistik', en: 'Statistics' },
    text: {
      de: 'Wofür Claude Token gebraucht hat – nach Projekt, Sitzung, Modell, Agent und Werkzeug, im Zeitraum oben. Bei einer Sitzung zählt nur sie, bei „Alle Projekte“ alles.',
      en: 'What Claude used tokens for – by project, session, model, agent and tool, over the period at the top. For a session only that session counts, for "All projects" everything.',
    } }),
  hint({ id: 'whatsnew.guide', win: 'central', kind: 'bubble', trigger: 'open',
    target: '#central-settings', side: 'below', align: 'end',
    title: { de: 'Neu: Anleitung', en: 'New: Guide' },
    text: {
      de: 'Unter ⚙ → „Anleitung“ stehen kurze Hinweise, wo im Cockpit was liegt. Dort kannst du sie auch einzeln zeigen lassen.',
      en: 'Under ⚙ → "Guide…" you will find short tips on where things are in the Cockpit. You can also show them one by one there.',
    } }),
  // ---- Sitzungs-Cockpit ----
  hint({ id: 'cockpit.terminal', win: 'cockpit', kind: 'chip', trigger: 'session',
    target: '#view-tabs',
    title: { de: 'Claude Code im Terminal', en: 'Claude Code in the terminal' },
    text: {
      de: 'Enter schickt ab, / zeigt alle Befehle, @ nennt eine Datei, Esc unterbricht Claude.',
      en: 'Enter sends, / shows all commands, @ names a file, Esc interrupts Claude.',
    },
    short: { de: 'Enter schickt ab, / zeigt Befehle, Esc unterbricht.', en: 'Enter sends, / shows commands, Esc interrupts.' } }),
  hint({ id: 'cockpit.offer', win: 'cockpit', kind: 'chip', trigger: 'working',
    target: '#status-model',
    title: { de: 'Neu hier?', en: 'New here?' },
    text: { de: 'Die Knöpfe hier unten kurz erklären.', en: 'A quick explanation of the buttons down here.' },
    short: { de: 'Knöpfe erklären?', en: 'Explain the buttons?' },
    again: { de: 'Die übrigen Knöpfe weiter erklären?', en: 'Keep explaining the remaining buttons?' } }),
  hint({ id: 'cockpit.tools', win: 'cockpit', kind: 'bubble', series: 'cockpit', trigger: 'series',
    target: ['#status-model', '#status-voice', '#status-voice-menu'], side: 'above',
    title: { de: 'Modell und Diktat', en: 'Model and dictation' },
    text: {
      de: 'Hier wechselst du Modell und Effort, nur für diese Sitzung. Mit dem Mikrofon diktierst du in Claudes Eingabe: gedrückt halten und sprechen.',
      en: "Switch model and effort here, for this session only. With the microphone you dictate into Claude's input: hold it down and speak.",
    },
    noVoice: {
      title: { de: 'Modell und Effort', en: 'Model and effort' },
      text: { de: 'Hier wechselst du Modell und Effort, nur für diese Sitzung.', en: 'Switch model and effort here, for this session only.' },
    } }),
  hint({ id: 'cockpit.sidebar', win: 'cockpit', kind: 'bubble', series: 'cockpit', trigger: 'series',
    target: ['#search-open', '#sidebar-toggle'], side: 'above', boldLead: true,
    title: { de: 'Seitenleiste und Suche', en: 'Sidebar and search' },
    text: {
      de: 'Seitenleiste: rechts Agenten, Dateien, Nachrichten und Artefakte dieser Sitzung. „Suchen“ findet Text im Terminal.',
      en: 'Sidebar: on the right, the agents, files, messages and artifacts of this session. "Search" finds text in the terminal.',
    } }),
  hint({ id: 'cockpit.windows', win: 'cockpit', kind: 'bubble', series: 'cockpit', trigger: 'series',
    target: ['#status-tasks', '#status-archive', '#status-agent-window', '#status-central', '#status-frame', '#status-settings'],
    side: 'above', align: 'end',
    title: { de: 'Weitere Fenster', en: 'More windows' },
    text: { de: 'Die Symbole rechts öffnen eigene Fenster:', en: 'The icons on the right open their own windows:' },
    legend: Object.freeze([
      legendRow('tasks', { de: 'Aufgaben', en: 'Tasks' }, { de: 'Claude arbeitet nach Zeitplan', en: 'Claude works on a schedule' }),
      legendRow('archive', { de: 'Archiv', en: 'Archive' }, { de: 'frühere Agenten nachlesen', en: 'read up on earlier agents' }),
      legendRow('agentWindow', { de: 'Agentenfenster', en: 'Agents window' }, { de: 'alle Agenten im Überblick', en: 'all agents at a glance' }),
      legendRow('central', { de: 'Zentrale', en: 'Hub' }, { de: 'alle Projekte und Sitzungen', en: 'all projects and sessions' }),
      legendRow('release', { de: 'Lösen', en: 'Detach' }, { de: 'aus dem Rahmen der Zentrale lösen', en: 'detach from the Hub frame' }, '#status-frame'),
      legendRow('settings', { de: 'Einstellungen', en: 'Settings' }, { de: 'auch diese Anleitung', en: 'this guide too' }),
    ]) }),
  // ---- Agentenfenster ----
  hint({ id: 'agents.views', win: 'agents', kind: 'bubble', series: 'agents', trigger: 'series',
    target: '#aw-views', side: 'below', align: 'end',
    title: { de: 'Vier Ansichten', en: 'Four views' },
    text: {
      de: 'Kacheln und Liste zeigen die Agenten dieser Sitzung, groß oder kompakt. Nachrichten zeigt, was sie einander schicken, Verlauf, was wann geschah.',
      en: 'Tiles and list show the agents of this session, large or compact. Messages shows what they send each other, History what happened when.',
    } }),
  hint({ id: 'agents.frames', win: 'agents', kind: 'bubble', series: 'agents', trigger: 'series',
    target: '#aw-frames .aw-frame__heading', side: 'below', align: 'start',
    title: { de: 'Nach Auftraggeber', en: 'By who started them' },
    text: {
      de: 'Jeder Rahmen gehört zu dem, der die Agenten gestartet hat: der Hauptsitzung, einem Team oder einem Workflow. Steht bei einem Agenten „wartet“, braucht Claude eine Antwort von dir.',
      en: 'Each frame belongs to whoever started the agents: the main session, a team or a workflow. If an agent says "waiting", Claude needs an answer from you.',
    } }),
  hint({ id: 'agents.detail', win: 'agents', kind: 'bubble', series: 'agents', trigger: 'series',
    target: '#aw-detail', side: 'left', tall: true,
    title: { de: 'Einzelheiten', en: 'Details' },
    text: {
      de: 'Ein Klick auf einen Agenten zeigt hier Auftrag, Arbeit und Ergebnis; die Reiter darüber zeigen Ausgabe, Dateien und Nachrichten. Leertaste öffnet den Kurzblick, ? zeigt alle Tasten.',
      en: 'Click an agent to see its task, work and result here; the tabs above show output, files and messages. Space opens the quick look, ? shows all keys.',
    } }),
]);

/** Folgen je Fenster, in der Reihenfolge der Schritte (G 3). */
export const GUIDE_SERIES = Object.freeze({
  central: Object.freeze(['central.projects', 'central.add', 'central.scope', 'central.tabs']),
  cockpit: Object.freeze(['cockpit.tools', 'cockpit.sidebar', 'cockpit.windows']),
  agents: Object.freeze(['agents.views', 'agents.frames', 'agents.detail']),
});

/**
 * Feste Tabellen beider Sprachen: `texts` (Blase, Leistenhinweise, Dialog und Ansagen, G 4–7, 10; Platzhalter in geschweiften
 * Klammern), `windowLabels` (Namen der Fenster in der Anleitung, G 10) und `areaNames` (Namen der Reiter der Zentrale in
 * „Erscheint, wenn der Reiter … offen ist“).
 */
export const GUIDE_TABLES = Object.freeze({
  texts: Object.freeze({
    de: Object.freeze({
      next: 'Weiter',
      done: 'Verstanden',
      close: 'Schließen',
      show: 'Zeigen',
      no: 'Nein danke',
      off: 'Hinweise nicht mehr zeigen',
      closeSeries: 'Hinweise schließen',
      closeSingle: 'Hinweis schließen',
      closeTip: 'Schließen (Esc)',
      noteCockpit: 'Wieder einschalten: ⚙ → „Anleitung“',
      noteAgents: 'Wieder einschalten: ? → „Hinweise erneut zeigen“',
      chipLabel: 'Hinweis',
      chipTerminalLead: 'Claude Code:',
      announceSeries: 'Hinweis {n} von {m}: {title}. F6 springt hinein.',
      announceSingle: 'Hinweis: {title}.',
      stepOf: '{n} von {m}',
      menuEntry: 'Anleitung …',
      dialogTitle: 'Anleitung',
      dialogIntro: 'Kurze Hinweise, wo was liegt. Jeder erscheint einmal: beim ersten Öffnen eines Fensters oder Reiters.',
      switchLabel: 'Hinweise zeigen',
      groupCount: '{window} · {n} von {m} gesehen',
      seenOn: 'gesehen am {date}',
      fresh: 'neu',
      showOne: 'Zeigen: {title}',
      otherWindow: 'im Fenster „{window}“',
      needsTab: 'Erscheint, wenn der Reiter „{tab}“ offen ist.',
      needsSession: 'Zuerst links eine Sitzung wählen.',
      resetAll: 'Alle erneut zeigen',
      resetAnnounce: 'Alle Hinweise werden wieder gezeigt.',
      agentsAgain: 'Hinweise erneut zeigen',
    }),
    en: Object.freeze({
      next: 'Next',
      done: 'Got it',
      close: 'Close',
      show: 'Show',
      no: 'No thanks',
      off: 'Stop showing tips',
      closeSeries: 'Close tips',
      closeSingle: 'Close tip',
      closeTip: 'Close (Esc)',
      noteCockpit: 'To turn back on: ⚙ → "Guide…"',
      noteAgents: 'To turn back on: ? → "Show tips again"',
      chipLabel: 'Tip',
      chipTerminalLead: 'Claude Code:',
      announceSeries: 'Tip {n} of {m}: {title}. F6 jumps into it.',
      announceSingle: 'Tip: {title}.',
      stepOf: '{n} of {m}',
      menuEntry: 'Guide…',
      dialogTitle: 'Guide',
      dialogIntro: 'Short tips on where things are. Each appears once: the first time you open a window or tab.',
      switchLabel: 'Show tips',
      groupCount: '{window} · {n} of {m} seen',
      seenOn: 'seen on {date}',
      fresh: 'new',
      showOne: 'Show: {title}',
      otherWindow: 'in the "{window}" window',
      needsTab: 'Appears when the "{tab}" tab is open.',
      needsSession: 'First choose a session on the left.',
      resetAll: 'Show all again',
      resetAnnounce: 'All tips will be shown again.',
      agentsAgain: 'Show tips again',
    }),
  }),
  windowLabels: Object.freeze({
    de: Object.freeze({ central: 'Zentrale', cockpit: 'Cockpit', agents: 'Agentenfenster' }),
    en: Object.freeze({ central: 'Hub', cockpit: 'Cockpit', agents: 'Agents window' }),
  }),
  areaNames: Object.freeze({
    de: Object.freeze({ files: 'Dateien', artifacts: 'Artefakte', tasks: 'Aufgaben', stats: 'Statistik' }),
    en: Object.freeze({ files: 'Files', artifacts: 'Artifacts', tasks: 'Tasks', stats: 'Statistics' }),
  }),
});

const LANG_KEY = GUIDE_LANG === 'en' ? 'en' : 'de';

/** Namen der Fenster in der Anleitung (G 10), in der Sprache der Seite. */
export const GUIDE_WINDOW_LABELS = GUIDE_TABLES.windowLabels[LANG_KEY];

/** Namen der Reiter der Zentrale (Schlüssel files, artifacts, tasks, stats), in der Sprache der Seite. */
export const GUIDE_AREA_NAMES = GUIDE_TABLES.areaNames[LANG_KEY];

/** Feste Texte der Blase, der Leistenhinweise, des Dialogs und der Ansagen (G 4–7, 10), in der Sprache der Seite. */
export const GUIDE_TEXTS = GUIDE_TABLES.texts[LANG_KEY];

const BY_ID = new Map(GUIDE_HINTS.map((h) => [h.id, h]));

/** Der Hinweis zur Kennung oder undefined. */
export function hintById(id) {
  return BY_ID.get(id);
}

/** Text eines Felds (`title`, `text`, `textEmpty`, `short`, `again`) in der Sprache GUIDE_LANG, sonst Deutsch, sonst ''. */
export function hintText(h, field) {
  const entry = h && h[field];
  if (!entry || typeof entry !== 'object') return '';
  const t = entry[GUIDE_LANG] ?? entry.de;
  return typeof t === 'string' ? t : '';
}

/** Text einer Zeile der Legende (`name` oder `text` von `legend[i]`) in der Sprache GUIDE_LANG, sonst Deutsch, sonst ''. */
export function legendText(row, field) {
  return hintText(row, field);
}

/** Alle Kennungen mit Version, wie sie jede `guide-request` als `known` mitschickt. */
export function knownItems() {
  return GUIDE_HINTS.map((h) => ({ id: h.id, v: h.v }));
}

/** Setzt Platzhalter {name} in einer Vorlage ein; unbekannte bleiben stehen. Ergebnis ist reiner Text (nie HTML). */
export function fillText(template, vars = {}) {
  return String(template).replace(/\{(\w+)\}/g, (all, key) => (Object.prototype.hasOwnProperty.call(vars, key) ? String(vars[key]) : all));
}

/** Teilt einen Text in den fetten Anfang bis einschließlich des ersten Doppelpunkts (höchstens 24 Zeichen) und den Rest. */
export function splitLead(text) {
  const s = String(text);
  const i = s.indexOf(':');
  if (i < 1 || i > 24) return { lead: '', rest: s };
  return { lead: s.slice(0, i + 1), rest: s.slice(i + 1) };
}
