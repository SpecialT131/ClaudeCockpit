// central-files.de.js – deutsche Texte des Bereichs „Dateien“ der Zentrale (Gründe, Pausentext, Leer- und Kartentexte, Gruppen, Zeilen)
// Stand: 2026-12-08

export default Object.freeze({
  // Gründe des gesperrten Reiters (der Grund „Ordner unbekannt“ kommt aus centralListTexts.list.unknownFolder)
  tabReasons: Object.freeze({ none: 'Projekt links wählen' }),
  // Zusatz der Statuszeile, solange der Host die Suche ruhen lässt
  paused: ' (pausiert, solange die Zentrale nicht aktiv ist)',
  texts: Object.freeze({
    noneTitle: 'Dateien gibt es je Projekt',
    noneText: 'Wähle links ein Projekt oder eine Sitzung, um die Dateien in ihrem Ordner zu durchsuchen und zu lesen.',
    unknownText: 'Für diese Sitzung ist kein Ordner bekannt.',
    missingText: 'Er wurde verschoben oder gelöscht.',
    placeholder: 'Dateinamen und Inhalte suchen',
    shortcut: 'Strg+Umschalt+F',
    clearTitle: 'Suche leeren (Esc)',
    hint: 'Gib oben einen Suchtext ein.',
    noFile: 'Keine Datei gewählt',
    noFileText: 'Wähle in der Liste eine Datei, um sie hier zu lesen. Eingabe öffnet sie im Editor.',
    noFileSearch: 'Suche oben nach einer Datei, um sie hier zu lesen.',
    program: 'Programmdatei',
    programText: 'Den Inhalt zeigt der Editor. Geänderte Programmdateien stehen hier als Änderungen gegen HEAD.',
    folderText: 'Keine Vorschau: ein Ordner, keine Datei.',
  }),
  // Gruppe der Liste ohne Suchtext (die Gruppen der Suche kommen aus filesTexts.folder)
  groupGit: 'Nicht committet',
  treeLabel: 'Dateien',
  changedChip: ({ n }) => `${n} nicht committet`,
  // Zeilen der Liste
  rows: Object.freeze({
    inDir: ({ dir }) => `in ${dir}`,
    hitsOver: 'über 20 Treffer',
    lineTitle: ({ line }) => `Zeile ${line}`,
    hitLabel: ({ line, snippet }) => `Zeile ${line}: ${snippet}`,
    groupHead: ({ name, count, label }) => `${name}, ${count}: ${label}`,
    restNote: ({ label, rest }) => `${label}, und ${rest} weitere nicht gezeigt`,
  }),
});
