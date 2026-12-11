// voice.de.js – deutsche Texte des Diktat-Knopfs (Knopf „🎤“, Menü „▾“, Hinweise)
// Stand: 2026-12-10

export default Object.freeze({
  // VOICE_TEXTS in voice-button.js (Schlüsselfolge gepinnt) und Menü in index.html.
  ui: Object.freeze({
    button: 'Diktat',
    recording: 'Aufnahme',
    hold: 'Halten zum Sprechen',
    toggle: 'Klick an, Klick aus',
    enable: 'Diktat einschalten (/voice hold)',
    off: 'Claudes Diktat ist aus – im Menü „Diktat einschalten“ oder /voice hold eingeben.',
  }),
  // Festes Markup des Menüs (index.html).
  menu: Object.freeze({
    label: 'Diktat-Knopf',
    modeLabel: 'Modus des Knopfs',
  }),
  // Tooltips des Knopfs (voice-button-view.js).
  titles: Object.freeze({
    hold: 'Diktat (Claudes /voice): gedrückt halten und sprechen; Loslassen beendet.',
    toggle: 'Diktat (Claudes /voice): klicken und sprechen; noch ein Klick beendet.',
    recordingHold: 'Claude hört zu – Loslassen beendet.',
    recordingToggle: 'Claude hört zu – Klick oder Eingabe beendet, Esc verwirft.',
    cleanup: 'Diktat endet …',
    enable: 'Diktat wird eingeschaltet …',
    menu: 'Diktat-Knopf: Modus wählen oder Claudes Diktat einschalten',
    locked: ({ reason }) => `Diktat gesperrt: ${reason}`,
  }),
  // Sperre (voiceLock) und Grund im Menü.
  lock: Object.freeze({
    switchRunning: 'Der Schalter für Modell und Effort tippt gerade.',
    sessionSwitchRunning: 'Der Sitzungswechsel tippt gerade.',
    overlayOpen: 'Ein Menü oder Dialog ist offen.',
    dictationRunning: 'Claudes Diktat läuft noch.',
    running: 'Das Diktat läuft gerade.',
    notEmpty: 'Eingabezeile nicht leer.',
  }),
  // Gründe eines Abbruchs beim Einschalten (ENABLE_REASONS).
  enableReasons: Object.freeze({
    echo: 'Der Befehl kam nicht genau so in Claudes Eingabezeile an.',
    suggestion: 'Claudes Vorschlagsliste zeigt einen anderen Befehl.',
    foreign: 'Claude zeigt einen Dialog.',
  }),
  // Hinweise der Hinweisleiste.
  notes: Object.freeze({
    claude: 'Diktat beendet – Claude nimmt nicht mehr auf.',
    prompt: 'Diktat beendet – Claudes Eingabezeile ist nicht zu sehen.',
    keyboard: 'Diktat beendet – Claudes Tastatur ist nicht bereit.',
    error: 'Diktat beendet – interner Fehler; bitte im Terminal prüfen.',
    enableKeyboard: 'Diktat einschalten: Claudes Tastatur ist nicht bereit.',
    ended: ({ detail }) => `Diktat beendet – ${detail}`,
    notReady: 'Claude ist nicht bereit.',
    aborted: ({ reason, tail }) => `Diktat einschalten abgebrochen – ${reason} ${tail}`,
    tailRemoved: 'Nichts abgeschickt, „/voice hold“ wieder entfernt.',
    tailCheck: 'Nichts abgeschickt; bitte Claudes Eingabezeile prüfen.',
    abortInput: 'Eingabe im Terminal.',
    abortKeyboard: 'Claudes Tastatur ist nicht bereit.',
    abortError: 'interner Fehler.',
  }),
});
