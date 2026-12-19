// tasks.en.js – englische Texte der gemeinsamen Wörter der Aufgaben (Zustände, Freigaben, Zeiten, Kosten, Knöpfe)
// Stand: 2026-12-18

export default Object.freeze({
  states: Object.freeze({
    waiting: 'waiting', running: 'running', done: 'done', toolDenied: 'tool denied', quotaExhausted: 'usage limit reached',
    error: 'error', budgetLimit: 'budget limit', timeLimit: 'time limit', stopped: 'stopped', aborted: 'aborted',
    unknown: 'unknown', unknownRaw: ({ raw }) => `unknown (${raw})`,
  }),
  approvals: Object.freeze({
    inherit: 'Like your sessions', default: 'Allowed tools only', acceptEdits: 'Edits allowed', auto: 'Auto',
  }),
  modes: Object.freeze({
    default: 'Allowed tools only', acceptEdits: 'Edits allowed', plan: 'plan only', auto: "Auto with Claude's reviewer",
    dontAsk: 'allowed tools only', bypassPermissions: 'full rights without asking',
  }),
  mcp: Object.freeze({
    connected: 'connected', needsAuth: 'sign-in needed', failed: 'failed', pending: 'connecting', unknown: 'unknown',
    servers: ({ n }) => (n === 1 ? '1 MCP server' : `${n} MCP servers`),
  }),
  facts: Object.freeze({
    duration: 'Duration', cost: 'Cost: estimate by Claude', costNote: 'Estimate by Claude', model: 'Model',
  }),
  fields: Object.freeze({
    catchUp: 'Catch-up run for', started: 'Started', manual: 'manually', scheduled: 'Scheduled', start: 'Start', end: 'End',
    permission: 'Permission', lastTool: 'Last tool',
  }),
  time: Object.freeze({
    yesterday: ({ clock }) => `yesterday ${clock}`,
    tomorrow: ({ clock }) => `tomorrow ${clock}`,
    dateClock: ({ date, clock }) => `${date} ${clock}`,
  }),
  money: Object.freeze({
    approx: ({ amount }) => `≈ $${amount}`,
    under: '< $0.01',
    exact: ({ amount }) => `$${amount}`,
  }),
  runner: Object.freeze({
    self: 'Runner: this Cockpit', other: 'Runner: another Cockpit', none: 'No Cockpit is running tasks',
    off: 'Automated tasks are turned off in this Cockpit', unknown: 'Runner: unknown',
    unknownRaw: ({ raw }) => `Runner: unknown (${raw})`,
    nextRun: ({ when }) => ` · next run ${when}`,
    noteNone: 'No Cockpit is running tasks right now; a Cockpit with tasks turned on takes over within 30 s. '
      + 'Until then "Run now" and "Stop" have no effect.',
    noteOff: '"tasks.enabled" is off in this Cockpit (config.json), and no other one is running tasks. '
      + '"Run now" and "Stop" only take effect once a Cockpit with tasks turned on is running.',
  }),
  run: Object.freeze({
    running: 'running', runningSince: ({ duration }) => `running for ${duration}`, catchUp: ({ when }) => `catch-up run for ${when}`,
    manual: 'manual', manualStarted: 'started manually', scheduled: ({ when }) => `scheduled ${when}`, start: ({ when }) => `Start ${when}`,
    duration: ({ duration }) => `Duration ${duration}`, cost: ({ cost }) => `Cost ${cost} (estimate by Claude)`,
    paused: 'paused', nextTimes: ({ list }) => `Next scheduled times: ${list}`,
  }),
  actions: Object.freeze({
    noTask: 'Select a task on the left first.',
    noForm: 'The task form is not available yet.',
    runNow: ({ key }) => `Queue a run now (${key})`,
    edit: 'Edit task',
    pause: 'Pause: no runs and no catch-up until you activate it',
    resume: 'Activate: the next scheduled time counts',
    remove: ({ key }) => `Delete the task with its runs (${key}), with confirmation`,
    stop: "End this task's current run",
    notRunning: 'No run of this task is running.',
    allow: 'Review the suggested rules, adopt them as allowed tools and queue a run',
    noDenials: 'This run has no denied tools.',
    continue: "New Cockpit in the task's folder that resumes this conversation",
    continueNoSession: 'Without a session ID (run without a result) the run cannot be resumed.',
    continueRunning: 'Only possible once the run has ended.',
    continueLoading: 'The run is still loading.',
  }),
  keys: Object.freeze({ runNow: 'Ctrl+Enter', remove: 'Del' }),
  more: Object.freeze({
    less: 'Show fewer runs',
    one: 'Show 1 more run',
    many: ({ n }) => `Show ${n} more runs`,
  }),
  delete: Object.freeze({
    title: ({ name }) => `Delete task "${name}"?`,
    text: 'The task and its saved runs will be deleted.',
    running: ' The current run will be stopped first.',
  }),
  marks: Object.freeze({
    byClaude: 'by Claude',
    byClaudeWhen: ({ when }) => `by Claude · ${when}`,
    review: 'Changed by Claude – needs review',
    flagReview: 'needs review',
    flagReviewWhen: ({ when }) => `needs review · ${when}`,
    reviewWhen: ({ note, when }) => `${note} · ${when}`,
  }),
  hint: Object.freeze({
    one: 'Suggestion: ',
    many: 'Suggestions: ',
    rest: 'Suggestions for the remaining parts: ',
    title: 'Adjust the prompt instead of allowing',
    copy: 'Copy hint',
    copied: 'Copied',
    show: 'View hint',
  }),
});
