// cockpit.de.js – deutsche Texte der Hauptseite (Ende-Anzeige, Hinweisleiste, Dialog „Cockpit schließen“, Fokus-Hinweise, Links, Seitenleiste)
// Stand: 2026-12-06

export default Object.freeze({
  // Ende-Anzeige nach dem Ende von Claude (exit-panel.js, index.html).
  exit: Object.freeze({
    restart: 'Neu starten',
    close: 'Schließen',
    central: 'Zentrale',
    ended: ({ code }) => `Claude beendet (Code ${code})`,
    endedNoCode: 'Claude beendet',
    noConversation: 'Kein Gespräch zum Fortsetzen.',
  }),
  // Hinweisleiste (banner-bar.js).
  banner: Object.freeze({
    more: ({ count }) => `${count} weitere`,
    less: 'Weniger',
    moreLabel: ({ count }) => `${count} weitere Hinweise zeigen`,
    lessLabel: 'Weitere Hinweise ausblenden',
    announce: ({ text }) => `Weiterer Hinweis: ${text}`,
    levelError: 'Fehler',
    levelWarn: 'Warnung',
    levelInfo: 'Hinweis',
    show: 'Anzeigen',
    showInCentral: 'In der Zentrale',
    closeLabel: 'Hinweis schließen',
    closeTitle: 'Schließen',
    // Beschriftungen von Aktionen, die nur ausblenden.
    textActions: Object.freeze(['Nicht mehr fragen', 'Ausblenden']),
  }),
  // Dialog „Cockpit schließen“ bei laufenden Hintergrund-Sitzungen (close-background.js).
  closeBackground: Object.freeze({
    title: 'Cockpit schließen',
    noId: 'ohne Kurzkennung',
    noIdTerminal: 'Stoppen im Terminal: claude agents --json nennt die Kurzkennungen, claude stop mit der Kurzkennung beendet eine Sitzung.',
    noIdStopping: 'Sitzungen ohne Kurzkennung laufen weiter.',
    stopInTerminal: ({ id }) => `Stoppen im Terminal mit claude stop ${id}.`,
    keep: 'Weiterlaufen lassen',
    stop: 'Stoppen',
    cancel: 'Abbrechen',
  }),
  // Hinweise zur Fokus-Ansicht (focus-hint.js).
  focusHint: Object.freeze({
    offer: 'Fokus-Ansicht wie in Cowork: Bearbeitungen eingeklappt, nur Antworten.',
    enable: 'Einschalten',
    never: 'Nicht mehr fragen',
    enabled: 'Gilt ab dem nächsten Start von Claude.',
    needsFullscreen: 'Die Fokus-Ansicht wirkt nur in Claudes Vollbildmodus. Einmal /tui fullscreen in Claude eingeben.',
  }),
  // Tooltip beim Überfahren eines Links im Terminal (links.js); gesture = Strg+Klick bzw. Strg+Umschalt+Klick.
  links: Object.freeze({
    click: 'Strg+Klick',
    shiftClick: 'Strg+Umschalt+Klick',
    opensLink: 'Strg+Klick öffnet den Link',
    artifactInApp: ({ gesture }) => `${gesture} öffnet in der Anzeige claude.ai`,
    inBrowser: ({ gesture }) => `${gesture} öffnet im Browser`,
    preview: ({ gesture }) => `${gesture} öffnet die Vorschau`,
    folder: ({ gesture }) => `${gesture} öffnet den Ordner im Explorer`,
    inExplorer: ({ gesture }) => `${gesture} öffnet im Explorer`,
    inEditor: ({ gesture }) => `${gesture} öffnet im Editor`,
    link: ({ gesture }) => `${gesture} öffnet den Link`,
  }),
  // Seitenleiste (sidebar.js, index.html).
  sidebar: Object.freeze({
    label: 'Seitenleiste',
    viewsLabel: 'Ansichten der Seitenleiste',
    handleLabel: 'Breite der Seitenleiste',
    handleTitle: 'Breite ändern: ziehen oder Pfeiltasten',
    closeLabel: 'Seitenleiste einklappen',
    closeTitle: 'Einklappen',
    detailLabel: 'Detailansicht',
    tabs: Object.freeze({ agents: 'Agenten', files: 'Dateien', messages: 'Nachrichten', artifacts: 'Artefakte' }),
    newArtifacts: 'neue Artefakte',
    newWord: 'neu',
    artifactsTitleNew: ({ label }) => `${label}, neu`,
  }),
  // Namen der Kontextmenüs.
  menus: Object.freeze({
    file: 'Aktionen der Datei',
    artifact: 'Aktionen des Artefakts',
  }),
  // Hinweise der Hauptseite.
  messages: Object.freeze({
    previewLimit: ({ max }) => `Es sind schon ${max} Dateien offen (Reiter und Vorschaufenster). Schließe einen Reiter (Strg+W) oder ein Vorschaufenster, um eine weitere zu öffnen.`,
    terminalFailed: 'Das Terminal konnte nicht aufgebaut werden. Einzelheiten stehen im Protokoll; ein Neustart des Cockpits versucht es erneut.',
  }),
});
