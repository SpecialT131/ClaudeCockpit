// update.de.js – deutsche Texte der Update-Funktion (Knopf, Menü ⚙, Statuszeile, Dialog)
// Stand: 2026-12-17

export default Object.freeze({
  // Knopf in der Statusleiste (bei „bereit“ und „wartet“).
  button: Object.freeze({
    title: ({ version }) => `Update auf ${version} bereit – klicken für Einzelheiten`,
    titleWaiting: ({ version }) => `Update auf ${version} wartet, bis alle fertig sind – klicken für Einzelheiten`,
    titleFailed: ({ version }) => `Update auf ${version} fehlgeschlagen – klicken für einen neuen Versuch`,
    textFailed: ({ version }) => `${version} !`,
    textWaiting: ({ version }) => `${version} · wartet`,
  }),
  // Statuszeile (Menü ⚙): je eine Lage der Tabelle.
  status: Object.freeze({
    notInstalled: 'Updates nur in der installierten Fassung',
    testOptions: 'Updates im Prüflauf aus',
    checking: 'Suche nach Updates …',
    downloading: ({ version }) => `${version} wird geladen …`,
    untrusted: ({ version }) => `Update ${version} nicht vertrauenswürdig – nicht installiert`,
    notChecked: ({ installed }) => `Version ${installed} · noch nicht geprüft`,
    current: ({ installed, when }) => `Version ${installed} · aktuell (geprüft ${when})`,
    noResponse: 'Prüfen gescheitert: GitHub nicht erreichbar',
    httpError: ({ status }) => `Prüfen gescheitert: GitHub antwortete ${status}`,
    downloadFailed: 'Laden gescheitert – neuer Versuch in einer Stunde',
    corrupt: 'Geladene Datei beschädigt – neuer Versuch in einer Stunde',
  }),
  // Zeitpunkt der letzten Prüfung.
  when: Object.freeze({
    today: ({ time }) => `heute ${time}`,
    yesterday: ({ time }) => `gestern ${time}`,
    older: ({ date, time }) => `${date} ${time}`,
  }),
  // Gruppe „Updates“ im Menü ⚙.
  menu: Object.freeze({
    heading: 'Updates',
    show: ({ version }) => `${version} bereit – ansehen`,
    waiting: ({ version }) => `${version} wartet, bis alle fertig sind – ansehen`,
    installing: ({ version }) => `${version} wird installiert …`,
    lastFailed: ({ reason }) => `Letztes Update fehlgeschlagen: ${reason}`,
    auto: 'Automatisch nach Updates suchen',
    checkNow: 'Jetzt nach Updates suchen',
  }),
  // Gründe eines Fehlschlags (lastInstallReason). Wortlaut gleich UpdateTexts.Reason (Core/Texts/UpdateTexts.De.cs); beide
  // Stellen gemeinsam ändern. none, unknown und jeder fremde Wert: fallback.
  reasons: Object.freeze({
    windowsDidNotClose: 'Ein Fenster ließ sich nicht schließen',
    windowsDidNotCloseNamed: ({ detail }) => `Fenster ${detail} ließ sich nicht schließen`,
    setupBlocked: 'Ein Cockpit startete während des Setups',
    setupCanceled: 'Setup abgebrochen',
    setupFailed: 'Setup mit Fehler beendet',
    mcpServerRunning: 'Ein Werkzeug-Server einer Hintergrund-Sitzung läuft noch',
    restartNeeded: 'Windows muss neu starten',
    otherLocation: 'An einem anderen Ort installiert',
    signatureInvalid: 'Signatur des Setups stimmt nicht',
    setupMissing: 'Setup-Datei fehlt',
    setupTimeout: 'Setup brauchte länger als 10 Minuten',
    helperGone: 'Hilfsprogramm beendet',
    helperNotStarted: 'Hilfsprogramm startete nicht',
    fallback: 'Unbekannter Fehler (siehe Protokoll)',
  }),
  // Dialog „Update auf Claude Cockpit …“.
  dialog: Object.freeze({
    title: ({ version }) => `Update auf Claude Cockpit ${version}`,
    installed: ({ installed }) => `installiert: ${installed}`,
    news: 'Neu:',
    notes: 'Alle Neuerungen',
    later: 'Später',
    lastFailed: ({ reason }) => `Letzter Versuch fehlgeschlagen: ${reason}`,
    windowsLabel: 'Alle Fenster schließen und öffnen danach wieder:',
    central: 'Zentrale',
    session: 'Sitzung',
    states: Object.freeze({
      working: 'Claude arbeitet gerade – wird unterbrochen',
      waiting: 'wartet auf dich – wird unterbrochen',
      done: 'fertig',
      idle: 'fertig',
      ended: 'beendet – öffnet nicht wieder',
    }),
    hints: Object.freeze({
      newSession: 'öffnet mit neuer Sitzung',
      noStartArgs: 'öffnet ohne deine Startoptionen',
      both: 'öffnet mit neuer Sitzung, ohne deine Startoptionen',
    }),
    continues: 'Laufen ungestört weiter:',
    taskRuns: ({ n }) => (n === 1 ? `${n} Aufgabenlauf` : `${n} Aufgabenläufe`),
    backgroundSessions: ({ n }) => (n === 1 ? `${n} Hintergrund-Sitzung` : `${n} Hintergrund-Sitzungen`),
    backgroundNote: 'Ihre Cockpit-Werkzeuge (Aufgaben, Statistik) stehen erst nach einem Neustart der Sitzung wieder zur Verfügung.',
    installNow: 'Jetzt aktualisieren',
    installNowAnyway: 'Doch jetzt aktualisieren',
    waitForAll: 'Wenn alle fertig sind',
    cancelWait: 'Warten abbrechen',
  }),
});
