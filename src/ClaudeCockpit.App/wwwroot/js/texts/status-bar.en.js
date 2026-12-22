// status-bar.en.js – englische Texte der Statusleiste im Hauptfenster
// Stand: 2026-12-22

export default Object.freeze({
  bar: 'Status bar',
  labels: Object.freeze({
    search: 'Search', sidebar: 'Sidebar', tasks: 'Tasks', archive: 'Archive', agentWindow: 'Agents window',
    central: 'Hub', dictation: 'Dictation',
  }),
  titles: Object.freeze({
    search: 'Search in the terminal',
    sidebar: 'Show or hide the sidebar: agents, files, messages, artifacts',
    settings: 'Settings',
    dictationMenu: 'Dictation button: mode and turning it on',
  }),
  hooks: Object.freeze({
    ok: Object.freeze({ text: 'Hooks active', title: 'Cockpit hooks active.' }),
    pending: Object.freeze({ text: 'Hooks waiting', title: 'Waiting for the first hook event from Claude.' }),
    off: Object.freeze({
      text: 'Hooks off',
      title: 'Claude is running without Cockpit hooks: no agent display, switches locked. The notice at startup gives the reason.',
    }),
  }),
  claude: Object.freeze({
    notFound: 'Claude not found',
    notFoundTitle: 'Claude Code was not found.',
    pathLine: ({ path }) => `Claude: ${path}`,
    sourceLine: ({ source }) => `Source: ${source}`,
    cwdLine: ({ cwd }) => `Working folder: ${cwd}`,
  }),
  conpty: Object.freeze({
    notLoaded: 'ConPTY not loaded',
    notLoadedTitle: 'The pseudo console (ConPTY) could not be loaded.',
  }),
  model: Object.freeze({
    modelLine: ({ model }) => `Model: ${model}`,
    modelWithIdLine: ({ model, id }) => `Model: ${model} (${id})`,
    modelIdLine: ({ id }) => `Model: ${id}`,
    modelUnknown: 'Model: unknown',
    effortLine: ({ effort }) => `Effort: ${effort}`,
    effortUnknown: 'unknown',
    ultracode: 'Ultracode',
    ultracodeLine: 'Ultracode: on',
    pendingNote: 'Newly set; Claude confirms the value with the next hook.',
  }),
  tasksDot: Object.freeze({
    newResults: ({ count }) => (count === 1 ? '1 new result' : `${count} new results`),
    toReview: ({ count }) => `${count} to review`,
  }),
  archiveAlert: Object.freeze({ room: 'not enough space', space: 'low on space' }),
  windows: Object.freeze({
    agentWindowLocked: 'Agents window – without Cockpit hooks there are no agents.',
    agentWindowFront: 'Agents window – bring to front',
    agentWindowOpen: 'Agents window – open',
    archiveFront: 'Archive – bring to front',
    archiveOpen: 'Archive – open',
    tasksFront: 'Tasks – bring to front',
    tasksOpen: 'Tasks – open',
    central: 'Hub – open or bring to front',
  }),
  frame: Object.freeze({
    release: Object.freeze({ text: 'Detach', title: 'Detach – take out of the Hub frame, back to the previous position' }),
    request: Object.freeze({ text: 'Re-attach', title: 'Re-attach – put back into the Hub frame' }),
  }),
});
