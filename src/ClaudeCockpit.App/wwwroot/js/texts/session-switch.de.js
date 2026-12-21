// session-switch.de.js – deutsche Texte des Sitzungswechsels (Knopf, Popup, Ankündigung)
// Stand: 2026-12-21

export default Object.freeze({
  title: 'Sitzungswechsel',
  // Folge-Prompt, wenn die Einstellung keinen nennt (wie SessionSwitchTexts.DefaultPrompt des Hosts).
  defaultPrompt: 'weiter',
  separator: ', ',
  // Zustände (Code des Hosts: off, unavailable, waiting-report, waiting, countdown, switching, paused).
  state: Object.freeze({
    off: 'Aus',
    'waiting-report': 'Wartet auf den Bericht',
    waiting: ({ reasons }) => `Wartet: ${reasons}`,
    waitingIdle: 'Wartet auf einen ruhigen Moment',
    countdown: ({ seconds }) => `Wechsel in ${seconds} s`,
    switching: ({ step }) => `Wechselt … (Schritt ${step} von 5)`,
    paused: ({ reason }) => `Pausiert: ${reason}`,
    unavailable: ({ reason }) => `Nicht verfügbar: ${reason}`,
  }),
  // Kurzwort am Knopf, nur bei eingeschalteter Automatik.
  short: Object.freeze({
    off: 'Aus',
    'waiting-report': 'Bericht',
    waiting: 'Wartet',
    countdown: ({ seconds }) => `${seconds} s`,
    switching: 'Wechselt',
    paused: 'Pause',
    unavailable: 'Gesperrt',
  }),
  // Gründe (Code von SessionSwitchLocks und den Meldungen der Seite).
  reason: Object.freeze({
    agents: ({ count }) => (count === 1 ? '1 Agent läuft' : `${count} Agenten laufen`),
    background: ({ count }) => (count === 1 ? '1 Hintergrundaufgabe' : `${count} Hintergrundaufgaben`),
    crons: ({ count }) => (count === 1 ? '1 geplante Aufgabe' : `${count} geplante Aufgaben`),
    'tasks-unknown': 'Claude meldet die Hintergrundaufgaben nicht',
    'claude-working': 'Claude arbeitet',
    'claude-waiting': 'Claude wartet auf eine Freigabe oder Antwort',
    'prompt-not-empty': 'Eingabezeile nicht leer',
    'user-typing': 'Du tippst gerade',
    interval: ({ time }) => `Mindestabstand bis ${time}`,
    'no-mark': 'Bericht ohne Fertig-Marke',
    'mark-outdated': 'Fertig-Marke veraltet: danach kam ein neuer Prompt (auch die Meldung einer fertigen Hintergrundaufgabe); erst ein nachgeführter Bericht mit neuer Marke gibt den Wechsel frei',
    'no-stop': 'Claude hat seit der Marke noch keinen Zug beendet',
    quiet: 'Noch nicht ruhig genug',
    minimized: 'Cockpit minimiert',
    'page-hidden': 'Cockpit verborgen – der Wechsel wartet, bis es sichtbar ist',
    'page-slow': 'Takt der Seite gedrosselt – der Wechsel wartet',
    'hooks-off': 'Ohne Cockpit-Hooks nicht verfügbar',
    'claude-ended': 'Claude ist beendet',
    'no-loader': 'Nach /clear lädt kein Hook den Bericht',
    'folder-invalid': 'Ordner der Berichte ungültig',
    'no-prompt-line': 'Claudes Eingabezeile ist nicht zu sehen',
    'menu-open': 'Ein Menü oder Dialog ist offen',
    'other-sequence': 'Schalter oder Diktat tippt gerade',
  }),
  // Pausen (pause.code des Hosts; alle failed-* zeigen „failed“ mit dem Schritt).
  pause: Object.freeze({
    'max-in-row': ({ count }) => `${count} Wechsel in Folge ohne deine Eingabe`,
    loop: ({ percent }) => `Neue Sitzung schon bei ${percent} % – möglicher Kreislauf`,
    cancelled: 'Sitzungswechsel abgebrochen',
    input: 'Sitzungswechsel angehalten – Eingabe im Terminal',
    failed: ({ step }) => `Schritt ${step} ohne Ergebnis – bitte im Terminal prüfen`,
  }),
  // Bericht der Hauptsitzung (report des Hosts).
  report: Object.freeze({
    none: 'Kein Bericht',
    present: 'Bericht ohne Fertig-Marke',
    marked: 'Bericht fertig (Marke)',
    outdated: 'Bericht veraltet',
  }),
  context: Object.freeze({
    known: ({ percent }) => `${percent} % bis zur automatischen Verdichtung`,
    none: 'Kontext unbekannt – nur Zähler und Mindestabstand begrenzen',
  }),
  count: ({ count, max }) => `${count} von ${max} in Folge`,
  // Lader der eigenen Routine (loader des Hosts: user, project, local, none).
  loader: Object.freeze({
    found: ({ source }) => `Lader gefunden in ${source}`,
    missing: 'Kein Lader gefunden: Nach /clear lädt kein Hook den Bericht',
  }),
  source: Object.freeze({
    user: 'den Einstellungen des Nutzers',
    project: 'den Einstellungen des Projekts',
    local: 'den lokalen Einstellungen',
  }),
  button: Object.freeze({
    now: 'Jetzt wechseln',
    resume: 'Fortsetzen',
    cancel: 'Abbrechen',
  }),
  toggle: Object.freeze({
    auto: 'Automatik für dieses Projekt',
    own: 'Eigene Routine lädt den Bericht nach /clear',
    routine: 'Übergabe-Routine des Cockpits',
  }),
  // Hinweise zur Übergabe-Routine (Codes von `notes` des Hosts; ein unbekannter Code erscheint nicht).
  note: Object.freeze({
    'routine-pending': 'wirkt ab dem nächsten Start',
    'routine-double': 'Eigene Routine und Übergabe-Routine sind beide an – Claude bekommt doppelte Hinweise',
    'routine-no-percent': 'Ohne Statuszeile kein Kontext-Prozent – die Übergabe-Routine mahnt nicht nach Prozent',
    'cli-old': 'Claude Code vor 2.1.336: Prozent zählen gegen das ganze Fenster, Mahnungen kommen später',
  }),
  routineInfo: 'Ist die Übergabe-Routine an, leitet das Cockpit die Statuszeile auch ohne eigene weiter; Claudes Hinweis „? for shortcuts“ fehlt dann.',
  listInvalid: 'Die Liste der Projekte in config.json ist ungültig – die Schalter sind gesperrt.',
  strip: Object.freeze({
    countdown: ({ seconds }) => `Sitzungswechsel in ${seconds} s`,
  }),
  info: ({ prompt, max }) =>
    'Ist der Übergabebericht dieser Sitzung fertig (letzte Zeile mit Fertig-Marke) und läuft nichts mehr – keine Agenten, '
    + 'keine Hintergrundaufgaben, keine geplanten Aufgaben, keine offene Frage –, kündigt das Cockpit den Wechsel an und tippt '
    + `danach „/clear“ und „${prompt}“. Die neue Sitzung lädt den Bericht über einen SessionStart-Hook. Jede Eingabe von dir `
    + `bricht ab; nach ${max} Wechseln ohne deine Eingabe pausiert die Automatik.`,
});
