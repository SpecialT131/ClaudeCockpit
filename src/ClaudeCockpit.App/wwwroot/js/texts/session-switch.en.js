// session-switch.en.js – englische Texte des Sitzungswechsels (Knopf, Popup, Ankündigung)
// Stand: 2026-12-21

export default Object.freeze({
  title: 'Session switch',
  defaultPrompt: 'continue',
  separator: ', ',
  state: Object.freeze({
    off: 'Off',
    'waiting-report': 'Waiting for the report',
    waiting: ({ reasons }) => `Waiting: ${reasons}`,
    waitingIdle: 'Waiting for a quiet moment',
    countdown: ({ seconds }) => `Switching in ${seconds} s`,
    switching: ({ step }) => `Switching… (step ${step} of 5)`,
    paused: ({ reason }) => `Paused: ${reason}`,
    unavailable: ({ reason }) => `Unavailable: ${reason}`,
  }),
  short: Object.freeze({
    off: 'Off',
    'waiting-report': 'Report',
    waiting: 'Waiting',
    countdown: ({ seconds }) => `${seconds} s`,
    switching: 'Switching',
    paused: 'Paused',
    unavailable: 'Blocked',
  }),
  reason: Object.freeze({
    agents: ({ count }) => (count === 1 ? '1 agent running' : `${count} agents running`),
    background: ({ count }) => (count === 1 ? '1 background task' : `${count} background tasks`),
    crons: ({ count }) => (count === 1 ? '1 scheduled task' : `${count} scheduled tasks`),
    'tasks-unknown': 'Claude does not report background tasks',
    'claude-working': 'Claude is working',
    'claude-waiting': 'Claude is waiting for permission or an answer',
    'prompt-not-empty': 'Input line is not empty',
    'user-typing': 'You are typing',
    interval: ({ time }) => `Minimum interval until ${time}`,
    'no-mark': 'Report without completion mark',
    'mark-outdated': 'Completion mark outdated: a new prompt came after it (including the notice of a finished background task); only an updated report with a new mark releases the switch',
    'no-stop': 'Claude has not finished a turn since the mark',
    quiet: 'Not quiet enough yet',
    minimized: 'Cockpit minimized',
    'page-hidden': 'Cockpit hidden – the switch waits until it is visible',
    'page-slow': 'Page timer throttled – the switch waits',
    'hooks-off': 'Not available without Cockpit hooks',
    'claude-ended': 'Claude has ended',
    'no-loader': 'No hook loads the report after /clear',
    'folder-invalid': 'Report folder is invalid',
    'no-prompt-line': "Claude's input line is not visible",
    'menu-open': 'A menu or dialog is open',
    'other-sequence': 'The switch or dictation is typing',
  }),
  pause: Object.freeze({
    'max-in-row': ({ count }) => `${count} switches in a row without your input`,
    loop: ({ percent }) => `New session already at ${percent}% – possible loop`,
    cancelled: 'Session switch cancelled',
    input: 'Session switch paused – input in the terminal',
    failed: ({ step }) => `Step ${step} had no result – please check the terminal`,
  }),
  report: Object.freeze({
    none: 'No report',
    present: 'Report without completion mark',
    marked: 'Report complete (mark)',
    outdated: 'Report outdated',
  }),
  context: Object.freeze({
    known: ({ percent }) => `${percent}% until automatic compaction`,
    none: 'Context unknown – only the counter and the minimum interval limit it',
  }),
  count: ({ count, max }) => `${count} of ${max} in a row`,
  loader: Object.freeze({
    found: ({ source }) => `Loader found in ${source}`,
    missing: 'No loader found: no hook loads the report after /clear',
  }),
  source: Object.freeze({
    user: 'the user settings',
    project: 'the project settings',
    local: 'the local settings',
  }),
  button: Object.freeze({
    now: 'Switch now',
    resume: 'Resume',
    cancel: 'Cancel',
  }),
  toggle: Object.freeze({
    auto: 'Automation for this project',
    own: 'Own routine loads the report after /clear',
    routine: 'Cockpit handover routine',
  }),
  note: Object.freeze({
    'routine-pending': 'takes effect at the next start',
    'routine-double': 'Own routine and Cockpit handover routine are both on – Claude gets duplicate notes',
    'routine-no-percent': 'No context percentage without the status line – the handover routine sends no reminders by percentage',
    'cli-old': 'Claude Code before 2.1.336: percentages count against the full window, reminders come later',
  }),
  routineInfo: 'When the handover routine is on, the Cockpit forwards the status line even without one of your own; Claude\'s "? for shortcuts" hint is then missing.',
  listInvalid: 'The list of projects in config.json is invalid – the switches are locked.',
  strip: Object.freeze({
    countdown: ({ seconds }) => `Session switch in ${seconds} s`,
  }),
  info: ({ prompt, max }) =>
    "When this session's handover report is complete (its last line carries the completion mark) and nothing is running "
    + 'anymore – no agents, no background tasks, no scheduled tasks, no open question – the Cockpit announces the switch, '
    + `then types "/clear" and "${prompt}". The new session loads the report through a SessionStart hook. Any input from you `
    + `cancels it; after ${max} switches without your input, the automation pauses.`,
});
