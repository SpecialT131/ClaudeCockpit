// agent-window.de.js – deutsche Texte des Agentenfensters (agents.html, agents-page.js, agent-window-view.js, agent-window-keys.js, agent-window-groups.js)
// Stand: 2026-12-06

export default Object.freeze({
  // Statische Texte von agents.html (data-t); der Rückfall im Markup ist zeichengleich.
  page: Object.freeze({
    title: 'Agenten – Claude Cockpit',
    heading: 'Agenten',
    viewsLabel: 'Ansicht',
    viewTiles: 'Kacheln',
    viewList: 'Liste',
    viewMessages: 'Nachrichten',
    viewHistory: 'Verlauf',
    leftLabel: 'Agenten nach Auftraggeber',
    empty: 'Noch keine Agenten in dieser Sitzung. Neue Agenten erscheinen hier, sobald sie starten.',
    framesLabel: 'Rahmen',
    detailLabel: 'Detailansicht',
    peekLabel: 'Kurzblick',
  }),
  // Hilfe, Kurzblick und Hinweise der Seite.
  help: Object.freeze({
    title: 'Tasten des Agentenfensters',
    hint: 'Esc schließt.',
    close: 'Schließen',
    peekHint: 'Leertaste oder Esc schließt.',
    peekEmpty: 'Noch kein Text bekannt.',
    noFileChanged: 'Dieser Agent hat keine Datei geändert.',
    fileMenuLabel: 'Aktionen der Datei',
  }),
  // Tastenzeile unten (Tasten + Wort) und Zeilen der Hilfetabelle (Tasten + Text), je in fester Reihenfolge.
  keys: Object.freeze({
    line: Object.freeze({
      select: Object.freeze({ keys: '←↑↓→', word: 'wählen' }),
      enter: Object.freeze({ keys: 'Enter', word: 'Detail' }),
      space: Object.freeze({ keys: 'Leertaste', word: 'Kurzblick' }),
      open: Object.freeze({ keys: 'O', word: 'Datei öffnen' }),
      page: Object.freeze({ keys: 'Bild↓', word: 'blättern' }),
      view: Object.freeze({ keys: 'Strg+Tab', word: 'Ansicht' }),
      help: Object.freeze({ keys: '?', word: 'Hilfe' }),
    }),
    help: Object.freeze({
      arrows: Object.freeze({ keys: '← ↑ ↓ →', text: 'wählt die nächste Kachel in dieser Richtung, auch über Rahmen hinweg; in der Liste ↑/↓' }),
      enter: Object.freeze({ keys: 'Enter', text: 'Kachel: Fokus in die Detailansicht; Rahmenkopf, Zeilen „… fertig“ und „… untätig“, Laufzeile: auf- bzw. zuklappen' }),
      escape: Object.freeze({ keys: 'Esc', text: 'schließt Kurzblick bzw. Hilfe; in der Detailansicht zurück zur Kachel' }),
      space: Object.freeze({ keys: 'Leertaste', text: 'Kurzblick: Frage, Ergebnis oder Statussatz in voller Länge; Leertaste oder Esc schließt' }),
      open: Object.freeze({ keys: 'O', text: 'öffnet die Datei im Editor (Datei der Zeile im Reiter „Dateien“, sonst die zuletzt geänderte Datei)' }),
      page: Object.freeze({ keys: 'Bild↑ / Bild↓', text: 'scrollt die linke Spalte um ihre Höhe und wählt die erste ganz sichtbare Kachel' }),
      view: Object.freeze({ keys: 'Strg+Tab / Strg+Umschalt+Tab', text: 'nächste / vorige Ansicht' }),
      tab: Object.freeze({ keys: 'Tab', text: 'normale Fokusfolge' }),
      help: Object.freeze({ keys: '?', text: 'diese Hilfe; Esc schließt' }),
      close: Object.freeze({ keys: 'Alt+F4', text: 'schließt das Agentenfenster' }),
      guide: Object.freeze({ keys: 'F6', text: 'in die Hinweis-Blase und zurück' }),
      ends: Object.freeze({ keys: 'Pos1 / Ende', text: 'erster / letzter Eintrag' }),
    }),
  }),
  // Rahmen, Zeilen und Läufe der linken Spalte.
  view: Object.freeze({
    mainTitle: 'Hauptsitzung hat gestartet',
    backgroundTitle: 'Hintergrund',
    backgroundList: 'Hintergrund-Sitzungen',
    agentsList: 'Agenten',
    fileOne: 'Datei',
    fileMany: 'Dateien',
    messageOne: 'Nachricht',
    messageMany: 'Nachrichten',
    runNumber: ({ number }) => `Lauf ${number}`,
    lastActive: ({ time }) => `zuletzt ${time}`,
  }),
  // Absender im Kopf der Detailansicht und Zeile eines fertigen Laufs.
  started: Object.freeze({
    mainSession: 'Hauptsitzung',
    workflowNamed: ({ name }) => `Workflow ${name}`,
  }),
});
