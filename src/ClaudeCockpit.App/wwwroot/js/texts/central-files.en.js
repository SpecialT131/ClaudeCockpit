// central-files.en.js – englische Texte des Bereichs „Dateien“ der Zentrale (Gründe, Pausentext, Leer- und Kartentexte, Gruppen, Zeilen)
// Stand: 2026-12-08

export default Object.freeze({
  tabReasons: Object.freeze({ none: 'Choose a project on the left' }),
  paused: ' (paused while the Hub is not active)',
  texts: Object.freeze({
    noneTitle: 'Files belong to a project',
    noneText: 'Choose a project or session on the left to search and read the files in its folder.',
    unknownText: 'No folder is known for this session.',
    missingText: 'It was moved or deleted.',
    placeholder: 'Search file names and contents',
    shortcut: 'Ctrl+Shift+F',
    clearTitle: 'Clear search (Esc)',
    hint: 'Enter a search term above.',
    noFile: 'No file selected',
    noFileText: 'Choose a file in the list to read it here. Enter opens it in the editor.',
    noFileSearch: 'Search for a file above to read it here.',
    program: 'Program file',
    programText: 'The editor shows the contents. Changed program files appear here as changes against HEAD.',
    folderText: 'No preview: a folder, not a file.',
  }),
  groupGit: 'Uncommitted',
  treeLabel: 'Files',
  changedChip: ({ n }) => `${n} uncommitted`,
  rows: Object.freeze({
    inDir: ({ dir }) => `in ${dir}`,
    hitsOver: 'over 20 matches',
    lineTitle: ({ line }) => `Line ${line}`,
    hitLabel: ({ line, snippet }) => `Line ${line}: ${snippet}`,
    groupHead: ({ name, count, label }) => `${name}, ${count}: ${label}`,
    restNote: ({ label, rest }) => `${label}, and ${rest} more not shown`,
  }),
});
