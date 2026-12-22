// status-bar.de.js – deutsche Texte der Statusleiste im Hauptfenster
// Stand: 2026-12-22

export default Object.freeze({
  // Beschriftungen und Tooltips der festen Elemente (index.html).
  bar: 'Statusleiste',
  labels: Object.freeze({
    search: 'Suchen', sidebar: 'Seitenleiste', tasks: 'Aufgaben', archive: 'Archiv', agentWindow: 'Agentenfenster',
    central: 'Zentrale', dictation: 'Diktat',
  }),
  titles: Object.freeze({
    search: 'Suchen im Terminal',
    sidebar: 'Seitenleiste ein- oder ausklappen: Agenten, Dateien, Nachrichten, Artefakte',
    settings: 'Einstellungen',
    dictationMenu: 'Diktat-Knopf: Modus und Einschalten',
  }),
  // Hook-Zustand.
  hooks: Object.freeze({
    ok: Object.freeze({ text: 'Hooks aktiv', title: 'Cockpit-Hooks aktiv.' }),
    pending: Object.freeze({ text: 'Hooks warten', title: 'Warte auf das erste Hook-Ereignis von Claude.' }),
    off: Object.freeze({
      text: 'Hooks aus',
      title: 'Claude läuft ohne Cockpit-Hooks: keine Agenten-Anzeige, Schalter gesperrt. Den Grund nennt der Hinweis beim Start.',
    }),
  }),
  // Claude und ConPTY.
  claude: Object.freeze({
    notFound: 'Claude nicht gefunden',
    notFoundTitle: 'Claude Code wurde nicht gefunden.',
    pathLine: ({ path }) => `Claude: ${path}`,
    sourceLine: ({ source }) => `Quelle: ${source}`,
    cwdLine: ({ cwd }) => `Arbeitsordner: ${cwd}`,
  }),
  conpty: Object.freeze({
    notLoaded: 'ConPTY nicht geladen',
    notLoadedTitle: 'Die Pseudokonsole (ConPTY) konnte nicht geladen werden.',
  }),
  // Modell · Effort.
  model: Object.freeze({
    modelLine: ({ model }) => `Modell: ${model}`,
    modelWithIdLine: ({ model, id }) => `Modell: ${model} (${id})`,
    modelIdLine: ({ id }) => `Modell: ${id}`,
    modelUnknown: 'Modell: unbekannt',
    effortLine: ({ effort }) => `Effort: ${effort}`,
    effortUnknown: 'unbekannt',
    ultracode: 'Ultracode',
    ultracodeLine: 'Ultracode: an',
    pendingNote: 'Neu eingestellt; Claude bestätigt den Wert mit dem nächsten Hook.',
  }),
  // Punkt am Knopf „Aufgaben“ und Warnung am Knopf „Archiv“.
  tasksDot: Object.freeze({
    newResults: ({ count }) => (count === 1 ? '1 neues Ergebnis' : `${count} neue Ergebnisse`),
    toReview: ({ count }) => `${count} zu prüfen`,
  }),
  archiveAlert: Object.freeze({ room: 'zu wenig Platz', space: 'wenig Platz' }),
  // Tooltips der Fenstergruppe.
  windows: Object.freeze({
    agentWindowLocked: 'Agentenfenster – ohne Cockpit-Hooks gibt es keine Agenten.',
    agentWindowFront: 'Agentenfenster – in den Vordergrund holen',
    agentWindowOpen: 'Agentenfenster – öffnen',
    archiveFront: 'Archiv – in den Vordergrund holen',
    archiveOpen: 'Archiv – öffnen',
    tasksFront: 'Aufgaben – in den Vordergrund holen',
    tasksOpen: 'Aufgaben – öffnen',
    central: 'Zentrale – öffnen oder nach vorn holen',
  }),
  // Knopf des Rahmens.
  frame: Object.freeze({
    release: Object.freeze({ text: 'Lösen', title: 'Lösen – aus dem Rahmen der Zentrale lösen, zurück an die Lage davor' }),
    request: Object.freeze({ text: 'In den Rahmen', title: 'In den Rahmen – wieder in den Rahmen der Zentrale legen' }),
  }),
});
