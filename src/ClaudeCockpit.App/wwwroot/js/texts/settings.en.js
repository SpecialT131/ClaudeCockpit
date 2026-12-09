// settings.en.js – englische Beschriftungen des Einstellungsmenüs ⚙ (Hauptseite und Zentrale)
// Stand: 2026-12-05

export default Object.freeze({
  heading: 'Color scheme',
  theme: Object.freeze({ system: 'Same as Windows', dark: 'Dark', light: 'Light' }),
  termHeading: 'Terminal colors',
  termScheme: Object.freeze({ werkbank: 'Workbench', windows: 'Windows Terminal' }),
  focusView: 'Focus view: answers only, edits collapsed',
  artifactsInApp: 'Show artifacts in the Cockpit',
  tasksMcp: 'Share tasks with Claude (MCP)',
  tasksMcpTitle: 'Takes effect the next time a Cockpit starts; a running session keeps its current state.',
  statsMcp: 'Share statistics with Claude (MCP)',
  statsMcpTitle: 'Claude then sees numbers, names and paths of all projects on request. '
    + 'Takes effect the next time a Cockpit starts; a running session keeps its current state.',
  artifactSignout: 'claude.ai in the Cockpit: sign out and delete data',
  guide: 'Guide…',
  prerequisites: 'Prerequisites…',
  openConfig: 'All settings: open config.json in the editor',
});
