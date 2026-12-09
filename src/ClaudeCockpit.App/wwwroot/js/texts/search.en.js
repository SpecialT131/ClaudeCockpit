// search.en.js – englische Texte der Suche (Suchleiste in index.html, search-bar.js, folder-search.js)
// Stand: 2026-12-06

export default Object.freeze({
  bar: Object.freeze({
    label: 'Search in the terminal',
    inputLabel: 'Search text',
    placeholder: 'Search',
    previousLabel: 'Previous match',
    previousTitle: 'Previous (Shift+Enter)',
    nextLabel: 'Next match',
    nextTitle: 'Next (Enter)',
    closeLabel: 'Close search',
    closeTitle: 'Close (Esc)',
  }),
  results: Object.freeze({
    none: 'No matches',
    position: ({ index, total }) => `${index} of ${total}`,
    count: ({ count }) => (count === 1 ? '1 match' : `${count} matches`),
  }),
  folder: Object.freeze({
    idle: 'Search file names and contents in the working folder (.gitignore applies).',
    running: ({ files }) => `Searching… ${files} searched`,
    done: ({ files }) => `${files} searched.`,
    more: 'More matches – refine the search text.',
    none: ({ query }) => `No matches for "${query}".`,
    filesOne: '1 file',
    filesMany: ({ n }) => `${n} files`,
  }),
});
