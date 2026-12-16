// task-rules.en.js – englische Texte zu Regeln und Ablehnungen: Regelhinweise, Dialog „Allow“, Sätze der Ablehnungen
// Stand: 2026-12-16

export default Object.freeze({
  hints: Object.freeze({
    unanchored: 'Has no effect: Claude Code skips rules with a wildcard in the tool name (except "mcp__<server>__*").',
    mcpSpecifier: 'Has no effect: An MCP rule with parentheses matches no call – use the tool name without parentheses.',
    workdirOnly: '"(*)" only applies inside the working folders (no effect on "Read", reading is free there anyway). For everywhere: use the name without parentheses.',
    pathIgnored: 'Has no effect: Claude Code never applies this rule with a path – for files use "Read(path)" or "Edit(path)".',
    broadShell: 'Broad: allows every command of this shell without asking.',
    broadMcp: 'Broad: allows all tools of this MCP server.',
    broadFiles: 'Broad: allows changes outside the working folders too.',
    broadWeb: 'Broad: allows fetches from any address without asking.',
    connector: 'claude.ai connector: If the tool is set to "Ask" in your organization, no rule helps.',
    handbackReview: 'Broad: Only matters in permission mode "Auto", where it turns off the check in which Claude\'s classifier reviews a subagent\'s report before it is handed back.',
  }),
  allow: Object.freeze({
    suggestions: 'Suggestions',
    broader: 'Allow more broadly',
    auto: 'Permission mode "Auto"',
    folderNote: 'It has not been measured whether broad rules allow commands that change folders; in the measurement only the permission mode "Auto" allowed them.',
    autoWarn: 'Claude Code decides for each call whether a tool runs without asking. Whether the mode is available in your account is up to Claude Code; for folder changes it was the only setting that allowed them in the measurement.',
    confirm: 'I have read the warnings and want to give this task these permissions.',
    confirmLock: 'Confirm first: tick the box below the warnings.',
    nothing: 'Nothing selected – tick "adopt" for at least one rule or choose the permission mode "Auto".',
    checking: 'Checking the rules…',
    noAnswer: 'No answer from the Cockpit – please try again.',
    requestedAuto: ({ name }) => `"Allow and run again" with permission mode "Auto" requested for "${name}".`,
  }),
  denial: Object.freeze({
    broader: 'Broader: ',
    reason: 'Reason from Claude Code: ',
    covered: ({ rule }) => `Denied despite the rule "${rule}".`,
    coveredConnector: 'Likely reason: The tool is set to "Ask" in your organization – then no rule helps.',
    connector: 'Tool of a claude.ai connector: If it is set to "Ask" in your organization, a run denies it – even with a rule.',
    none: 'No narrow suggestion: No rule fits this command safely – add one yourself under "Edit" if needed.',
    folderNone: 'No narrow suggestion: The command changes folders – no measured narrow rule allows that.',
    hintBody: 'Claude Code does not allow commands that change folders with cd and then continue working in runs – not even with narrow rules such as Bash(mkdir *); in the measurement only the permission mode "Auto" allowed them. Give this tip to the session that created the task; it adjusts the prompt.',
    calloutNoRule: 'No narrow rule helps – give the tip below to the session that created the task, or allow more broadly via "Allow and run again…".',
    calloutNoRulePlain: 'There is no narrow rule for these denials – "Allow and run again…" offers broader ones.',
  }),
  form: Object.freeze({
    hintsLabel: 'Hints about the rules',
  }),
});
