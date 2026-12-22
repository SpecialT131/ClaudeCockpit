// central-detail.de.js – deutsche Texte der Detailseite der Zentrale (Sitzung, Projekt, „Alle Projekte“, Lauf, Willkommen, Nachrichten)
// Stand: 2026-12-22

export default Object.freeze({
  // Gründe gesperrter Aktionen (Tooltip und Beschreibung des Knopfs)
  reasons: Object.freeze({
    elsewhere: 'Läuft in einem anderen Programm.',
    noFolder: 'Ordner unbekannt.',
    gone: 'Nicht mehr zu öffnen.',
    noBackground: 'Kennung der Hintergrund-Sitzung unbekannt.',
  }),
  attach: Object.freeze({
    hint: 'Angehängt – ohne Agenten und Sitzungsstand.',
  }),
  actions: Object.freeze({
    attach: 'Anhängen',
    resume: 'Fortsetzen',
    newSession: 'Neue Sitzung',
    hide: 'Projekt ausblenden',
    unhide: 'Wieder einblenden',
    hideOpen: 'Dort ist noch eine Sitzung offen.',
    openFolder: 'Ordner öffnen …',
    continueLast: 'Letzte fortsetzen',
    more: 'Weitere Aktionen',
    starting: 'Startet …',
    copied: 'Kopiert',
    // Tastenhinweise im Kontextmenü (die Kürzel für aria-keyshortcuts bleiben englisch)
    hintEnter: 'Eingabe',
    hintCtrlSpace: 'Strg+Leertaste',
    hintDelete: 'Entf',
  }),
  // Kästen (Callouts) der Seiten
  callouts: Object.freeze({
    noFolderText: 'Die Zentrale kennt den Ordner dieser Sitzung nicht und kann sie deshalb nicht fortsetzen. '
      + 'Eine neue Sitzung beginnst du mit „Ordner öffnen …“.',
    goneRemoveWithId: ({ id }) => `„claude rm ${id}“`,
    goneRemoveNoId: '„claude rm“ und ihre Kennung',
    goneText: ({ remove }) => `Claude hat kein Protokoll dieser Hintergrund-Sitzung mehr und führt sie nur noch in seiner Liste. Entfernen: ${remove} in einem Terminal.`,
    attachedText: 'Dieses Cockpit hängt an einer Hintergrund-Sitzung. Claude meldet dabei keine Kennung, keine Agenten und keinen Kontext.',
    elsewhereTitle: 'Läuft in einem anderen Programm',
    elsewhereText: ({ waiting }) => `Die Sitzung ist außerhalb des Cockpits offen, etwa in Windows Terminal${waiting ? ', und wartet dort auf dich' : ''}. `
      + 'Die Zentrale holt sie nicht nach vorn und setzt sie nicht ein zweites Mal fort.',
    backgroundText: '„Anhängen“ öffnet sie in einem neuen Cockpit. Schließt du es, läuft die Sitzung weiter.',
    endedTitle: 'Claude ist in diesem Cockpit beendet',
    endedPid: 'Das Fenster zeigt die Ende-Anzeige.',
    endedText: 'Das Fenster zeigt die Ende-Anzeige. „Fortsetzen“ startet die Sitzung neu und schließt das alte Fenster.',
    permissionTitle: 'Wartet auf deine Freigabe',
    permissionText: 'Die Rückfrage steht im Cockpit dieser Sitzung.',
    questionTitle: 'Claude hat eine Frage',
    questionText: 'Die Frage steht im Cockpit dieser Sitzung.',
    waitingTitle: 'Wartet auf dich',
    noConversationTitle: 'Kein Gespräch zum Fortsetzen',
    noConversationText: 'In diesem Ordner gab es nichts fortzusetzen – „Neue Sitzung“ beginnt eins.',
    projectMissingText: 'Er wurde verschoben oder gelöscht. Entferne ihn aus der Liste oder öffne den neuen Ort.',
    staleProject: 'Projekt gerade nicht in der Liste',
    staleSession: 'Sitzung gerade nicht in der Liste',
    staleText: 'Die Zentrale zeigt den zuletzt bekannten Stand. Befehle gibt es wieder, sobald sie in der Liste steht.',
  }),
  chips: Object.freeze({
    inCockpit: 'Im Cockpit',
  }),
  // Kennzahlen der Seite einer lebenden Sitzung
  figures: Object.freeze({
    context: 'Kontext',
    model: 'Modell',
    effort: 'Effort',
    unknown: 'unbekannt',
    sizeUnknown: 'Fenstergröße unbekannt',
    ofSize: ({ used, size }) => `${used} von ${size}`,
    byStatusLine: 'laut Statuszeile',
    current: 'aktuell',
    groupLabel: 'Kennzahlen',
  }),
  // Fakten (dt/dd) der Seite einer Sitzung und eines Laufs
  facts: Object.freeze({
    folder: 'Ordner',
    branch: 'Branch',
    lastActive: 'Zuletzt aktiv',
    id: 'Kennung',
    source: 'Quelle',
    unknown: 'unbekannt',
    idNoneAttached: 'keine (angehängt)',
    idNoneNoConversation: 'keine (kein Gespräch)',
    idNoneYet: 'noch keine',
    cockpit: 'Cockpit',
    cockpitProcess: ({ pid }) => `Cockpit, Prozess ${pid}`,
    otherProgram: 'anderes Programm',
    backgroundSession: 'Hintergrund-Sitzung',
    backgroundSessionId: ({ id }) => `Hintergrund-Sitzung ${id}`,
    earlierLog: 'früheres Protokoll',
    task: 'Aufgabe',
    started: 'Gestartet',
    duration: 'Dauer',
    cost: 'Kosten',
    result: 'Ergebnis',
  }),
  // Abschnitte von „Alle Projekte“ und Zeilen der Köpfe
  groups: Object.freeze({
    recent: 'Zuletzt',
    projectCount: ({ n }) => (n === 1 ? '1 Projekt' : `${n} Projekte`),
  }),
  hints: Object.freeze({
    projectEmpty: 'Noch keine Sitzung in diesem Ordner. „Neue Sitzung“ beginnt die erste.',
    talkHits: 'Treffer in Gesprächen stehen links unter der Liste.',
  }),
  // Aufbau der Seite (central-detail.js)
  page: Object.freeze({
    welcomeTitle: 'Willkommen in der Zentrale',
    welcomeText: 'Hier stehen alle Sitzungen aller Projekte. Wähle einen Ordner, in dem Claude arbeiten soll – oder zieh ihn auf dieses Fenster.',
    tasks: 'Aufgaben',
    tasksInProject: 'Aufgaben in diesem Projekt',
    tasksAll: 'Alle Aufgaben zeigen',
    sessionsInProject: 'Sitzungen in diesem Projekt',
    thState: 'Zustand',
    thSession: 'Sitzung',
    thProject: 'Projekt',
    thLast: 'Zuletzt',
    thContext: 'Kontext',
    showAll: ({ n }) => `Alle ${n} zeigen`,
  }),
  // „Letzte Nachrichten“ einer Sitzung
  log: Object.freeze({
    title: 'Letzte Nachrichten',
    readOnly: 'nur lesen',
    you: 'Du',
    claude: 'Claude',
    showMore: 'Mehr zeigen',
    showLess: 'Weniger zeigen',
    reading: 'Wird gelesen …',
    notFound: 'Zu dieser Sitzung gibt es kein Protokoll mehr.',
    failed: 'Die Nachrichten ließen sich nicht lesen. Einzelheiten stehen im Protokoll der Zentrale.',
    none: 'Noch keine Nachrichten in dieser Sitzung.',
  }),
});
