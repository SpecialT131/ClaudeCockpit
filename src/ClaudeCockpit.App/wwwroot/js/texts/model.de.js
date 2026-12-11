// model.de.js – deutsche Texte der Modellwahl (Schalter für Modell und Effort, nur für diese Sitzung)
// Stand: 2026-12-10

export default Object.freeze({
  // Festes Markup der Auswahl (index.html, #model-picker).
  menu: Object.freeze({
    label: 'Modell und Effort für diese Sitzung',
    effortHeading: 'Effort (nur diese Sitzung)',
    modelHeading: 'Modell (nur diese Sitzung)',
    defaultTitle: 'Claudes Standardmodell (Default)',
    freeHint: 'Klicken: Modell oder Effort nur für diese Sitzung umschalten.',
  }),
  // Anzeigenamen der Familien (Claudes Wort `menuLabel` bleibt in picker-sequence.js).
  family: Object.freeze({
    default: 'Standard',
    opus: 'Opus',
    sonnet: 'Sonnet',
    haiku: 'Haiku',
    fable: 'Fable',
  }),
  // Beschriftung des Knopfes, solange die Folge tippt.
  run: Object.freeze({
    model: ({ name }) => `Modell → ${name} …`,
    effort: ({ level }) => `Effort → ${level} …`,
  }),
  // Sperre (switchLock) und Gründe aus model-switch.js.
  lock: Object.freeze({
    running: 'Umschalten läuft …',
    notRunning: 'Claude läuft nicht.',
    notReported: 'Claude hat sich noch nicht gemeldet.',
    hooksOff: 'Ohne Cockpit-Hooks nicht verfügbar.',
    noPrompt: 'Claudes Eingabezeile ist nicht zu sehen.',
    promptNotEmpty: 'Eingabezeile nicht leer.',
    otherRunning: 'Das Diktat läuft gerade.',
    sessionSwitchRunning: 'Der Sitzungswechsel tippt gerade.',
  }),
  // Gründe einer Folge (Schlüssel = REASONS in picker-sequence.js).
  reasons: Object.freeze({
    target: 'Unbekanntes Ziel.',
    noPrompt: 'Claudes Eingabezeile ist nicht zu sehen.',
    notEmpty: 'Eingabezeile nicht leer.',
    echo: 'Der Befehl kam nicht in Claudes Eingabezeile an.',
    suggestion: 'Claudes Vorschlagsliste zeigt einen anderen Befehl.',
    effortMissing: 'Claudes Effort-Regler nicht erkannt; nichts weiter gesendet.',
    effortMissingEsc: 'Claudes Effort-Regler nicht erkannt; Esc gesendet.',
    modelMissing: 'Claudes Modellwahl nicht erkannt; nichts weiter gesendet.',
    modelMissingEsc: 'Claudes Modellwahl nicht erkannt; Esc gesendet.',
    effortStuck: 'Claudes Effort-Regler reagiert nicht auf die Pfeiltaste.',
    effortJump: 'Claudes Effort-Regler zeigt eine unerwartete Stufe.',
    effortNoSessionKey: 'Claudes Effort-Regler bietet „nur diese Sitzung“ nicht an.',
    modelStuck: 'Claudes Modellwahl reagiert nicht auf die Pfeiltaste.',
    modelJump: 'Claudes Modellwahl zeigt eine unerwartete Auswahl.',
    noSessionKey: 'Claudes Modellwahl bietet „nur diese Sitzung“ nicht an.',
    confirmOther: 'Claudes Rückfrage nennt eine andere Stufe.',
    confirmOtherModel: 'Claudes Rückfrage nennt ein anderes Modell.',
    confirmNotCache: 'Claudes Rückfrage stammt nicht vom Prompt-Cache (etwa von einem Hook); bitte im Terminal entscheiden.',
    confirmNotYes: 'In Claudes Rückfrage ist „Yes“ nicht markiert.',
    confirmOpen: 'Claudes Rückfrage blieb offen.',
    notApplied: 'Claude hat die Auswahl nicht übernommen.',
    unchanged: 'Claude meldet keine Änderung; bitte im Terminal prüfen.',
    cap: 'Claude hat die Stufe begrenzt; bitte im Terminal prüfen.',
    unconfirmed: 'Claude hat die Änderung nicht bestätigt; bitte im Terminal prüfen.',
    escOpen: 'Claudes Menü ist nach Esc noch offen; bitte im Terminal prüfen.',
    escUnconfirmed: 'Claude meldet keinen Abbruch; bitte im Terminal prüfen.',
    total: 'Zeitgrenze überschritten.',
    takeOver: 'Abgebrochen: Eingabe im Terminal.',
    foreign: 'Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.',
    notReady: 'Claude wartet auf eine Freigabe oder arbeitet; bitte im Terminal prüfen.',
    // Mit Wert von Claudes Auswahl bzw. der Familie.
    effortUnavailable: ({ level }) => `Claude bietet „${level}“ hier nicht an.`,
    modelNotFound: ({ name }) => `Modell „${name}“ nicht in Claudes Liste gefunden.`,
    // Satz des Trackers (ohne Schlusszeichen) + Hinweis.
    notReadyGiven: ({ given }) => `${given}; bitte im Terminal prüfen.`,
  }),
  // Hinweise und Gründe aus model-switch.js.
  notes: Object.freeze({
    banner: ({ reason }) => `Schalter: ${reason}`,
    internalError: 'Interner Fehler; bitte im Terminal prüfen.',
    keyboardNotReady: 'Claudes Tastatur ist nicht bereit.',
    claudeEnded: 'Claude ist beendet.',
  }),
});
