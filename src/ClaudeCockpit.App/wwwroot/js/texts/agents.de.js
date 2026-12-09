// agents.de.js – deutsche Texte der Agenten-Kacheln, Zustände, Gruppen, Teams, Hintergrund-Sitzungen und Gates
// Stand: 2026-12-06

export default Object.freeze({
  // Zustand eines Agenten (Code → Wort); `unknown` für jeden unbekannten Code.
  state: Object.freeze({
    running: 'läuft', waiting: 'wartet', idle: 'untätig', done: 'fertig', error: 'Fehler', stopped: 'gestoppt', ended: 'beendet',
    unknown: 'unbekannt',
  }),
  // Wort zum Zähler (Ein- und Mehrzahl je Code).
  countWord: Object.freeze({
    running: Object.freeze({ one: 'läuft', other: 'laufen' }),
    waiting: Object.freeze({ one: 'wartet', other: 'warten' }),
    idle: Object.freeze({ one: 'untätig', other: 'untätig' }),
    done: Object.freeze({ one: 'fertig', other: 'fertig' }),
    error: Object.freeze({ one: 'Fehler', other: 'Fehler' }),
    stopped: Object.freeze({ one: 'gestoppt', other: 'gestoppt' }),
    ended: Object.freeze({ one: 'beendet', other: 'beendet' }),
    unknown: Object.freeze({ one: 'unbekannt', other: 'unbekannt' }),
  }),
  stateSince: ({ label, time }) => `${label} seit ${time}`,
  stateAt: ({ label, time }) => `${label} um ${time}`,
  kind: Object.freeze({
    subagent: 'Subagent', teammate: 'Teammate', workflowAgent: 'Workflow-Agent', agent: 'Agent',
    subagentOf: ({ name }) => `Subagent von ${name}`,
  }),
  attention: Object.freeze({
    question: 'Frage',
    questionWith: ({ summary }) => `Frage: ${summary}`,
    permission: 'Freigabe',
    permissionTool: ({ tool }) => `Freigabe: ${tool}`,
    withSummary: ({ head, summary }) => `${head} „${summary}“`,
  }),
  tools: Object.freeze({ one: '1 Tool', many: ({ count }) => `${count} Tools` }),
  metrics: Object.freeze({
    context: ({ tokens }) => `${tokens} Kontext`,
    title: ({ context, output, tools }) => `Kontext ${context} Tokens · Ausgabe ${output} Tokens · ${tools}`,
    filesChanged: ({ count, n }) => `${count} ${n === 1 ? 'Datei' : 'Dateien'} geändert`,
    filesRead: ({ count, n }) => `${count} ${n === 1 ? 'Datei' : 'Dateien'} gelesen`,
    changedAndRead: ({ changed, read }) => `${changed}, ${read} gelesen`,
    files: ({ count, n }) => `${count} ${n === 1 ? 'Datei' : 'Dateien'}`,
    messages: ({ count, n }) => `${count} ${n === 1 ? 'Nachricht' : 'Nachrichten'}`,
    tokens: ({ count }) => `${count} Tokens`,
  }),
  gate: Object.freeze({
    none: 'Ohne Gate', numbered: ({ number }) => `Gate ${number}`, pending: 'noch nicht begonnen',
  }),
  // Gruppen der Seitenleiste und des Agentenfensters.
  groups: Object.freeze({
    pinned: 'Angeheftet', waiting: 'Wartet', running: 'Läuft', idle: 'Untätig', done: 'Fertig', earlier: 'Frühere Sitzung',
    errorsOf: ({ count }) => `davon ${count} Fehler`,
  }),
  tile: Object.freeze({
    teammateHint: 'Ansprechen über Claudes Agenten-Panel im Terminal',
    round: ({ round }) => ` · Runde ${round}`,
    workflow: 'Workflow',
    startedBy: ({ name }) => `gestartet von ${name}`,
    worktreeBranch: ({ branch }) => `Worktree-Branch ${branch}`,
    worktreeBranchHidden: 'Worktree-Branch ',
  }),
  list: Object.freeze({
    emptyText: 'Noch keine Agenten in dieser Sitzung.',
    emptyTitle: 'Keine Agenten',
    waitingAgents: 'Wartende Agenten',
    showInWindow: 'Im Agentenfenster zeigen',
    allInWindow: ' Alle im Agentenfenster',
    pinTeam: Object.freeze(['Team anheften', 'Team lösen']),
    pinTile: Object.freeze(['Kachel anheften', 'Kachel lösen']),
    agentsOf: ({ name }) => `Agenten von ${name}`,
    idleMore: ({ count }) => `${count} untätig`,
    doneMore: ({ count }) => `${count} fertig`,
  }),
  // Seitenleiste (Reiter und Knopf der Statusleiste).
  sidebar: Object.freeze({
    agentsTab: 'Agenten',
    agentsTabActive: ({ count }) => `Agenten · ${count} aktiv`,
    toggleLabel: 'Seitenleiste',
    toggleTitle: 'Seitenleiste ein- oder ausklappen: Agenten, Dateien, Nachrichten, Artefakte',
    toggleTitleActive: ({ count }) => `Seitenleiste – ${count === 1 ? '1 Agent' : `${count} Agenten`} aktiv`,
  }),
  // Team-Rahmen und Aufgabenliste.
  team: Object.freeze({
    progressLabel: 'Fortschritt der Aufgaben',
    progressValue: ({ done, total, active }) => `${done} von ${total} erledigt, ${active} in Arbeit`,
    tasksLabel: 'Aufgaben',
    membersLabel: 'Mitglieder',
    taskState: Object.freeze({ in_progress: 'in Arbeit', pending: 'offen', completed: 'erledigt' }),
    blockedBy: ({ ids }) => `⛓ blockiert durch ${ids}`,
    counts: ({ pending, inProgress, completed }) => `Aufgaben · ${pending} offen · ${inProgress} in Arbeit · ${completed} erledigt`,
    allDone: ({ count }) => `alle ${count} erledigt`,
    progress: ({ done, total }) => `${done}/${total} erledigt`,
    head: 'Team',
    headMembers: ({ count }) => `Team · ${count} ${count === 1 ? 'Mitglied' : 'Mitglieder'}`,
  }),
  // Hintergrund-Sitzungen.
  background: Object.freeze({
    hint: 'In Claudes Agentenansicht öffnen: ← bei leerer Eingabe',
    state: Object.freeze({ running: 'läuft', waiting: 'wartet', ready: 'bereit', unknown: 'unbekannt' }),
    closeState: Object.freeze({
      working: 'arbeitet', blocked: 'wartet auf dich', done: 'fertig', failed: 'fehlgeschlagen', stopped: 'gestoppt',
      running: 'arbeitet', waiting: 'wartet auf dich', ready: 'bereit', fallback: 'läuft',
    }),
    title: ({ jobId }) => `Hintergrund ${jobId}`,
    titleNoId: 'Hintergrund-Sitzung ohne Kurzkennung',
    agentsOne: '1 Agent',
    agentsMany: ({ count }) => `${count} Agenten`,
    sessionsOne: '1 Sitzung',
    sessionsMany: ({ count }) => `${count} Sitzungen`,
    inBackground: ({ count }) => `${count} im Hintergrund`,
    moved: ({ jobId }) => `Die Sitzung läuft als Hintergrund-Sitzung ${jobId} weiter. Erreichbar über „Neu starten“ und ← bei leerer Eingabe (Claudes Agentenansicht).`,
    closeOne: '1 Hintergrund-Sitzung aus diesem Cockpit läuft nach dem Schließen weiter.',
    closeMany: ({ count }) => `${count} Hintergrund-Sitzungen aus diesem Cockpit laufen nach dem Schließen weiter.`,
  }),
});
