// tasks.de.js – deutsche Texte der gemeinsamen Wörter der Aufgaben (Zustände, Freigaben, Zeiten, Kosten, Knöpfe)
// Stand: 2026-12-18

export default Object.freeze({
  states: Object.freeze({
    waiting: 'wartet', running: 'läuft', done: 'fertig', toolDenied: 'Werkzeug abgelehnt', quotaExhausted: 'Kontingent erschöpft',
    error: 'Fehler', budgetLimit: 'Kostengrenze', timeLimit: 'Zeitlimit', stopped: 'gestoppt', aborted: 'abgebrochen',
    unknown: 'unbekannt', unknownRaw: ({ raw }) => `unbekannt (${raw})`,
  }),
  approvals: Object.freeze({
    inherit: 'Wie deine Sitzungen', default: 'Nur erlaubte Werkzeuge', acceptEdits: 'Dateien ändern erlaubt', auto: 'Auto',
  }),
  modes: Object.freeze({
    default: 'Nur erlaubte Werkzeuge', acceptEdits: 'Dateien ändern erlaubt', plan: 'nur planen', auto: 'Auto mit Claudes Prüfer',
    dontAsk: 'nur erlaubte Werkzeuge', bypassPermissions: 'volle Rechte ohne Rückfrage',
  }),
  mcp: Object.freeze({
    connected: 'verbunden', needsAuth: 'Anmeldung nötig', failed: 'fehlgeschlagen', pending: 'verbindet', unknown: 'unbekannt',
    servers: ({ n }) => `${n} MCP-Server`,
  }),
  facts: Object.freeze({
    duration: 'Dauer', cost: 'Kosten: Schätzung von Claude', costNote: 'Schätzung von Claude', model: 'Modell',
  }),
  fields: Object.freeze({
    catchUp: 'Nachlauf für', started: 'Gestartet', manual: 'von Hand', scheduled: 'Termin', start: 'Start', end: 'Ende',
    permission: 'Freigabe', lastTool: 'Letztes Werkzeug',
  }),
  time: Object.freeze({
    yesterday: ({ clock }) => `gestern ${clock}`,
    tomorrow: ({ clock }) => `morgen ${clock}`,
    dateClock: ({ date, clock }) => `${date} ${clock}`,
  }),
  money: Object.freeze({
    approx: ({ amount }) => `≈ ${amount} $`,
    under: '< 0,01 $',
    exact: ({ amount }) => `${amount} $`,
  }),
  runner: Object.freeze({
    self: 'Ausführer: dieses Cockpit', other: 'Ausführer: ein anderes Cockpit', none: 'Kein Cockpit führt Aufgaben aus',
    off: 'Automatische Aufgaben sind in diesem Cockpit ausgeschaltet', unknown: 'Ausführer: unbekannt',
    unknownRaw: ({ raw }) => `Ausführer: unbekannt (${raw})`,
    nextRun: ({ when }) => ` · nächster Lauf ${when}`,
    noteNone: 'Gerade führt kein Cockpit Aufgaben aus; ein Cockpit mit eingeschalteten Aufgaben übernimmt das innerhalb von 30 s. '
      + 'Bis dahin bleiben „Jetzt starten“ und „Stoppen“ ohne Wirkung.',
    noteOff: '„tasks.enabled“ ist in diesem Cockpit aus (config.json), und kein anderes führt Aufgaben aus. '
      + '„Jetzt starten“ und „Stoppen“ wirken erst, wenn ein Cockpit mit eingeschalteten Aufgaben läuft.',
  }),
  run: Object.freeze({
    running: 'läuft', runningSince: ({ duration }) => `läuft seit ${duration}`, catchUp: ({ when }) => `Nachlauf für ${when}`,
    manual: 'von Hand', manualStarted: 'von Hand gestartet', scheduled: ({ when }) => `Termin ${when}`, start: ({ when }) => `Start ${when}`,
    duration: ({ duration }) => `Dauer ${duration}`, cost: ({ cost }) => `Kosten ${cost} (Schätzung von Claude)`,
    paused: 'pausiert', nextTimes: ({ list }) => `Nächste Termine: ${list}`,
  }),
  actions: Object.freeze({
    noTask: 'Erst links eine Aufgabe wählen.',
    noForm: 'Das Formular für Aufgaben ist noch nicht da.',
    runNow: ({ key }) => `Einen Lauf jetzt einreihen (${key})`,
    edit: 'Aufgabe bearbeiten',
    pause: 'Pausieren: keine Läufe und kein Nachholen, bis du sie aktivierst',
    resume: 'Aktivieren: es zählt der nächste Termin',
    remove: ({ key }) => `Aufgabe samt ihren Läufen löschen (${key}), mit Rückfrage`,
    stop: 'Den laufenden Lauf dieser Aufgabe beenden',
    notRunning: 'Kein Lauf dieser Aufgabe läuft.',
    allow: 'Vorgeschlagene Regeln prüfen, als erlaubte Werkzeuge übernehmen und einen Lauf einreihen',
    noDenials: 'Dieser Lauf hat keine abgelehnten Werkzeuge.',
    continue: 'Neues Cockpit im Ordner der Aufgabe, das dieses Gespräch fortsetzt',
    continueNoSession: 'Ohne Sitzungskennung (Lauf ohne Ergebnis) lässt sich der Lauf nicht fortsetzen.',
    continueRunning: 'Erst nach dem Ende des Laufs möglich.',
    continueLoading: 'Der Lauf wird noch geladen.',
  }),
  keys: Object.freeze({ runNow: 'Strg+Enter', remove: 'Entf' }),
  more: Object.freeze({
    less: 'Weniger Läufe zeigen',
    one: '1 weiteren Lauf zeigen',
    many: ({ n }) => `${n} weitere Läufe zeigen`,
  }),
  delete: Object.freeze({
    title: ({ name }) => `Aufgabe „${name}“ löschen?`,
    text: 'Die Aufgabe und ihre gespeicherten Läufe werden gelöscht.',
    running: ' Der laufende Lauf wird vorher gestoppt.',
  }),
  marks: Object.freeze({
    byClaude: 'von Claude',
    byClaudeWhen: ({ when }) => `von Claude · ${when}`,
    review: 'von Claude geändert – bitte prüfen',
    flagReview: 'bitte prüfen',
    flagReviewWhen: ({ when }) => `bitte prüfen · ${when}`,
    reviewWhen: ({ note, when }) => `${note} · ${when}`,
  }),
  hint: Object.freeze({
    one: 'Vorschlag: ',
    many: 'Vorschläge: ',
    rest: 'Vorschläge für die übrigen Teile: ',
    title: 'Auftrag anpassen statt erlauben',
    copy: 'Hinweis kopieren',
    copied: 'Kopiert',
    show: 'Hinweis ansehen',
  }),
});
