// voice.en.js – englische Texte des Diktat-Knopfs (Knopf „🎤“, Menü „▾“, Hinweise)
// Stand: 2026-12-10

export default Object.freeze({
  ui: Object.freeze({
    button: 'Dictation',
    recording: 'Recording',
    hold: 'Hold to record',
    toggle: 'Click to start, click to stop',
    enable: 'Turn on dictation (/voice hold)',
    off: "Claude's dictation is off – choose \"Turn on dictation\" in the menu or enter /voice hold.",
  }),
  menu: Object.freeze({
    label: 'Dictation button',
    modeLabel: 'Button mode',
  }),
  titles: Object.freeze({
    hold: "Dictation (Claude's /voice): hold down and speak; releasing ends it.",
    toggle: "Dictation (Claude's /voice): click and speak; another click ends it.",
    recordingHold: 'Claude is listening – release to end.',
    recordingToggle: 'Claude is listening – click or typing ends it, Esc discards.',
    cleanup: 'Dictation ending…',
    enable: 'Turning on dictation…',
    menu: "Dictation button: choose the mode or turn on Claude's dictation",
    locked: ({ reason }) => `Dictation unavailable: ${reason}`,
  }),
  lock: Object.freeze({
    switchRunning: 'The model and effort switch is typing.',
    sessionSwitchRunning: 'The session switch is typing.',
    overlayOpen: 'A menu or dialog is open.',
    dictationRunning: "Claude's dictation is still running.",
    running: 'Dictation is running.',
    notEmpty: 'Input line is not empty.',
  }),
  enableReasons: Object.freeze({
    echo: "The command did not arrive in Claude's input line exactly as typed.",
    suggestion: "Claude's suggestion list shows a different command.",
    foreign: 'Claude is showing a dialog.',
  }),
  notes: Object.freeze({
    claude: 'Dictation ended – Claude is no longer recording.',
    prompt: "Dictation ended – Claude's input line is not visible.",
    keyboard: "Dictation ended – Claude's keyboard is not ready.",
    error: 'Dictation ended – internal error; check the terminal.',
    enableKeyboard: "Turn on dictation: Claude's keyboard is not ready.",
    ended: ({ detail }) => `Dictation ended – ${detail}`,
    notReady: 'Claude is not ready.',
    aborted: ({ reason, tail }) => `Turning on dictation cancelled – ${reason} ${tail}`,
    tailRemoved: 'Nothing sent, "/voice hold" removed again.',
    tailCheck: "Nothing sent; check Claude's input line.",
    abortInput: 'Input in the terminal.',
    abortKeyboard: "Claude's keyboard is not ready.",
    abortError: 'Internal error.',
  }),
});
