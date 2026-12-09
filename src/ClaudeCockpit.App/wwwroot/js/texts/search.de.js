// search.de.js – deutsche Texte der Suche (Suchleiste in index.html, search-bar.js, folder-search.js)
// Stand: 2026-12-06

export default Object.freeze({
  bar: Object.freeze({
    label: 'Im Terminal suchen',
    inputLabel: 'Suchtext',
    placeholder: 'Suchen',
    previousLabel: 'Vorheriger Treffer',
    previousTitle: 'Zurück (Umschalt+Eingabe)',
    nextLabel: 'Nächster Treffer',
    nextTitle: 'Weiter (Eingabe)',
    closeLabel: 'Suche schließen',
    closeTitle: 'Schließen (Esc)',
  }),
  results: Object.freeze({
    none: 'Keine Treffer',
    position: ({ index, total }) => `${index} von ${total}`,
    count: ({ count }) => `${count} Treffer`,
  }),
  folder: Object.freeze({
    idle: 'Dateinamen und Inhalte im Arbeitsordner durchsuchen (.gitignore gilt).',
    running: ({ files }) => `Suche … ${files} durchsucht`,
    done: ({ files }) => `${files} durchsucht.`,
    more: 'Weitere Treffer – Suchtext verfeinern.',
    none: ({ query }) => `Keine Treffer für „${query}“.`,
    filesOne: '1 Datei',
    filesMany: ({ n }) => `${n} Dateien`,
  }),
});
