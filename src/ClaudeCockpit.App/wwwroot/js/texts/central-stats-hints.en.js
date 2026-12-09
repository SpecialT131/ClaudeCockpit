// central-stats-hints.en.js – englische Texte der Hinweise im Bereich „Statistik“ der Zentrale (Sätze je Regel, Zustände, Knöpfe, Tabelle)
// Stand: 2026-12-08

export default Object.freeze({
  units: Object.freeze({
    lines: ({ n, one }) => `${n} ${one ? 'line' : 'lines'}`,
    chars: ({ n, one }) => `${n} ${one ? 'character' : 'characters'}`,
    kb: ({ n }) => `${n} KB`,
    tokens: ({ n, one }) => `${n} ${one ? 'token' : 'tokens'}`,
  }),
  times: ({ n, one }) => (one ? 'once' : `${n} times`),
  rules: Object.freeze({
    H1: Object.freeze({
      sentence: ({ size, lines, limit }) => `"MEMORY.md"${size === null ? '' : ` with ${size}`} only partly loaded (limit ${lines} lines or ${limit})`,
      short: () => '"MEMORY.md" only partly loaded',
      why: ({ lines, limit, exact }) => `At startup, Claude Code loads the first ${lines} lines or ${limit}${exact === null ? '' : ` (${exact})`}, `
        + 'whichever is reached first. Anything beyond that is dropped the next time it loads; entries at the end are missing for Claude.',
      todo: 'Keep one line per entry, move details into topic files, and merge or delete outdated entries.',
      label: 'File',
    }),
    H2: Object.freeze({
      sentence: ({ hook, period, times, limit }) => `Output of the hook "${hook}" truncated ${times} ${period} (limit ${limit})`,
      short: ({ hook }) => `Output of the hook "${hook}" truncated`,
      why: ({ limit, preview }) => `If the output is longer than ${limit}, Claude Code saves it in a file in the session folder. `
        + `Claude gets the path and a preview of the first ${preview} at most, and is not asked to read the file. `
        + 'The limit cannot be changed.',
      todo: ({ limit }) => `Shorten the output of the hook: keep what Claude must always see within ${limit}.`,
      label: 'Hook',
    }),
    H3: Object.freeze({
      sentence: ({ file, period, times, min, max }) => `"${file}" loaded with only its beginning ${times} ${period} (limit depending on the context window: ${min} to ${max} characters)`,
      short: ({ file }) => `"${file}" loaded with only its beginning`,
      why: ({ min, window, mid, max }) => 'Of an instruction file that is too large, which Claude Code loads on demand, Claude gets only the beginning. '
        + 'It ends with a note to read the rest with "Read"; later instructions are missing for Claude until then. '
        + `Limit: ${min} characters with a ${window}-token context window; with 1 million tokens ${mid}, `
        + `for Opus 4.6 and Sonnet 4.6 ${max}.`,
      todo: 'Shorten the file or move a part of it into one or more rule files.',
      label: 'File',
    }),
    H4: Object.freeze({
      sentence: ({ file, disk, n, unknown, g }) => `"${file}" has${disk ? ' at least' : ''} ${n} characters${disk ? ' on disk' : ''}, more than `
        + `${unknown ? "Claude Code's highest documented limit of" : "Claude Code's limit of"} ${g} characters`,
      short: ({ file }) => `"${file}" over Claude Code's startup limit`,
      why: ({ frame, version }) => 'Claude Code itself warns at startup and in /status when an instruction file is too long. '
        + 'What is counted is the loaded text without front matter and HTML comments. '
        + `${frame}The docs give the number for files loaded on demand; the program also uses it at startup${version === null ? '' : ` (read in Claude Code ${version})`}.`,
      frame: Object.freeze({
        w200k: ({ g, window }) => `${g} characters apply with a context window of ${window} tokens. `,
        w1m: ({ g }) => `${g} characters apply with a context window of 1 million tokens. `,
        big: ({ g, model }) => `${g} characters apply with ${model} and a context window of 1 million tokens. `,
        unknown: () => 'The model or context window of the session is not known for sure, so the highest limit in the docs applies here. ',
      }),
      todo: 'Free up context with /memory, use rules with "paths", and shorten what is not needed in every session.',
      label: 'File',
    }),
    H5: Object.freeze({
      sentence: ({ n, m, one, limit }) => `Names and descriptions of ${m === null ? 'subagents' : `${m} ${one ? 'subagent' : 'subagents'}`} total at least ${n} tokens, `
        + `more than Claude Code's limit of ${limit} tokens`,
      short: () => 'Subagent descriptions too long together',
      why: ({ limit }) => `Claude Code itself warns at startup when the descriptions of the subagents together exceed ${limit} tokens; built-in ones do not count. `
        + 'It is calculated as in Claude Code: characters divided by 4. All agents are loaded anyway.',
      todo: 'Shorten the "description" field and remove agent files that are no longer needed.',
      label: null,
    }),
    H6: Object.freeze({
      sentence: ({ n, m, one }) => `${n} of ${m} skills ${one ? 'has' : 'have'} no description in Claude's skill listing`,
      short: () => 'Skills without a description in Claude\'s skill listing',
      why: ({ percent }) => `There are two possible reasons: the listing is full (it may fill ${percent} of the context window; `
        + 'Claude Code then drops the descriptions of the least-used skills first), or the skill is set to "name-only". '
        + 'Claude can still call such skills, but chooses them less often on its own.',
      todo: 'Details are shown by /skill-doctor and /doctor. Set unused skills to "off" or "name-only", shorten descriptions, or raise "skillListingBudgetFraction" (costs context).',
      label: null,
    }),
    H7: Object.freeze({
      sentence: ({ file, disk, size, limit }) => `"${file}" has${disk ? ' at least' : ''} ${size}${disk ? ' on disk' : ''} (recommended: under ${limit})`,
      short: ({ file, limit }) => `"${file}" over ${limit} lines`,
      why: ({ limit }) => `Anthropic recommends keeping every CLAUDE.md under ${limit} lines. `
        + 'Longer files use more context, and Claude may follow them less closely.',
      todo: 'Move parts into rules with "paths" or into skills, and delete what can be derived (/doctor checks this). Imports with @ save nothing: they are loaded too.',
      label: 'File',
    }),
    H8: Object.freeze({
      sentence: ({ skill, size, limit }) => `"SKILL.md" ${skill === null ? '' : `of the skill "${skill}" `}has ${size} (recommended: under ${limit})`,
      short: ({ skill, limit }) => `"SKILL.md" ${skill === null ? '' : `of the skill "${skill}" `}over ${limit} lines`,
      why: ({ limit }) => `Anthropic recommends keeping SKILL.md under ${limit} lines. What is counted is the text without front matter.`,
      todo: 'Move detailed reference material into separate files.',
      label: 'File',
    }),
    H9: Object.freeze({
      sentence: ({ file, period, times, detail }) => `Reading "${file}" exceeded the limit per call ${times} ${period}${detail}`,
      detail: Object.freeze({
        token: ({ n, g }) => ` (last ${n} tokens, limit ${g})`,
        kb: ({ n, g }) => ` (last ${n} KB, limit ${g} KB)`,
      }),
      short: ({ file }) => `Reading "${file}" exceeded the limit per call`,
      why: ({ tokens, kb }) => `A "Read" call returns at most ${tokens} tokens (or the value of CLAUDE_CODE_FILE_READ_MAX_OUTPUT_TOKENS) `
        + `and rejects whole files over ${kb} KB. Claude reads larger files in parts.`,
      todo: 'Have Claude search specifically ("Grep") or read in parts ("offset" and "limit").',
      label: 'File',
    }),
    H10: Object.freeze({
      sentence: ({ tool, server, period, times }) => `Result of the MCP tool "${tool}"${server === null ? '' : ` (server "${server}")`} saved to a file ${times} ${period}`,
      short: ({ tool, server }) => `Result of the MCP tool "${tool}"${server === null ? '' : ` (server "${server}")`} saved to a file`,
      why: ({ tokens, chars }) => 'Above the limit, Claude Code saves the result in a file; Claude gets its path instead of the content. '
        + `According to the docs, the limit is ${tokens} tokens (MAX_MCP_OUTPUT_TOKENS) or ${chars}; some tools have their own.`,
      todo: 'Have it query fewer rows, fewer fields, or a shorter period. The token limit is set by MAX_MCP_OUTPUT_TOKENS.',
      label: 'Tool',
    }),
    H15: Object.freeze({
      sentence: ({ n, one, model, period, limit }) => `${n} ${one ? 'response' : 'responses'} ${period} with ${model} over ${limit} tokens of prompt (a higher price applies)`,
      short: ({ model, limit }) => `Responses with ${model} over ${limit} tokens of prompt`,
      why: ({ model, limit }) => `The price of ${model} depends on the length of the prompt: requests over ${limit} tokens cost more; cache reads and cache writes count too. `
        + 'Whether the usage limit of a plan is calculated the same way is not documented.',
      anyModel: 'the model',
      todo: 'Keep the context small or choose another model.',
      label: 'Model',
    }),
  }),
  limits: Object.freeze({
    H1: ({ lines, limit }) => `${lines} lines or ${limit}`,
    window: ({ min, max }) => `${min} to ${max} characters, depending on the context window`,
    H6: ({ percent }) => `${percent} of the context window`,
    recommend: ({ lines }) => `Recommended: under ${lines} lines`,
    H9: ({ tokens, kb }) => `${tokens} tokens or ${kb} KB`,
    H10: ({ tokens, chars }) => `${tokens} tokens or ${chars}`,
    model: ({ name, limit }) => `${name}: ${limit} tokens of prompt`,
    prompt: ({ tokens }) => `${tokens} tokens of prompt`,
  }),
  what: Object.freeze({
    H1: '"MEMORY.md" only partly loaded',
    H2: 'Output of a hook truncated',
    H3: 'Instruction file loaded on demand with only its beginning',
    H4: 'Instruction file over Claude Code\'s startup limit',
    H5: 'Subagent descriptions too long together',
    H6: 'Skills without a description in Claude\'s skill listing',
    H7: '"CLAUDE.md" or "CLAUDE.local.md" too long',
    H8: 'Own "SKILL.md" too long',
    H9: 'Limit per read call exceeded',
    H10: 'Result of an MCP tool saved to a file',
    H15: 'Responses over the model\'s price threshold',
  }),
  checked: Object.freeze({
    at: ({ time }) => `checked at ${time}`,
    on: ({ day, time }) => `checked on ${day} at ${time}`,
  }),
  seenOn: ({ date }) => `seen on ${date}`,
  hints: Object.freeze({
    title: 'Hints',
    levelText: Object.freeze({ warn: 'Warning', info: 'Hint' }),
    sub: ({ period }) => 'Where Claude Code demonstrably shortened, left out, or moved something to a file, and where a file is over a guideline from Anthropic. '
      + `Occurrences are counted ${period}, files by their latest state.`,
    warnings: ({ n, one }) => `${n} ${one ? 'warning' : 'warnings'}`,
    infos: ({ n, one }) => `${n} ${one ? 'hint' : 'hints'}`,
    checking: 'checking…',
    provisional: 'provisional',
    provisionalTitle: 'Not all logs in the selection have been counted yet; more hints may appear.',
    groupAll: 'All projects',
    groupAllSum: ({ summary }) => `${summary}, from Claude's user folder`,
    cardChecking: 'Checking the hints…',
    cardWaiting: 'The hints are checked as soon as the Hub is active.',
    cardFailed: 'The hints cannot be checked right now.',
    emptyFirst: 'No hints so far for the checked items; counting is still in progress.',
    empty: 'No hints for the checked items.',
    emptySeen: ({ n, one }) => `No further hints for the checked items. ${one ? '1 seen hint applies' : `${n} seen hints apply`} right now.`,
    bars: Object.freeze({
      newer: Object.freeze({ title: 'The list of seen hints comes from a newer version of the Cockpit.',
        text: 'This Hub only reads it. After an update, hints can be marked as seen again.' }),
      unreadable: Object.freeze({ title: 'The list of seen hints was unreadable.',
        text: 'It now sits next to it as "hints-seen.json.defekt", and the list starts empty. Hints you have already seen therefore appear here again.' }),
      saveFailed: Object.freeze({ title: 'That could not be saved.',
        text: 'The list of seen hints is unchanged. Details are in the Hub log.' }),
    }),
    seenTitle: 'Seen hints',
    rulesTitle: 'What is checked',
    appliesNow: 'applies right now',
    appliesNot: 'does not apply right now',
    appliesChecking: 'checking…',
    appliesNotPeriod: ({ period }) => `did not occur ${period}`,
    gone: 'Project no longer exists',
    when: Object.freeze({ period: ({ date }) => `last ${date}`, state: ({ date }) => `Session of ${date}`, disk: 'on disk' }),
    others: ({ n, one }) => `${n} ${one ? 'hint applies' : 'hints apply'} to all projects.`,
    buttons: Object.freeze({
      seen: 'Seen', seenAll: 'Mark all shown as seen', restore: 'Show again', restoreAll: 'Show all again', copyPath: 'Copy path',
      copied: 'Copied', showAll: ({ n }) => `Show all ${n}`, showLess: 'Show fewer',
      moreProjects: ({ n, one }) => `Show ${n} more ${one ? 'project' : 'projects'}`, showOthers: 'Show all projects',
    }),
    tips: Object.freeze({
      seenInfo: 'Hide; comes back if it becomes a warning',
      seenWarn: 'Hide; it then appears under "Seen hints"',
      seenAll: 'Marks the visible rows of this scope as seen',
      restoreAll: 'Applies to the entries of this scope',
      locked: 'Locked: the list of seen hints comes from a newer version of the Cockpit.',
    }),
    aria: Object.freeze({ seen: ({ short }) => `Seen: ${short}`, restore: ({ short }) => `Show again: ${short}` }),
    announce: Object.freeze({
      seen: 'Marked as seen.', seenLast: 'Marked as seen. No hints left after it.', seenMany: ({ n }) => `${n} marked as seen.`,
      restored: 'Will be shown again.', restoredLater: 'Will be shown again as soon as it applies.',
      restoredMany: ({ n }) => `${n} will be shown again as soon as they apply.`, copied: 'Copied',
    }),
    labels: Object.freeze({ file: 'File', also: 'Also', seen: 'Seen', why: 'Why', todo: 'What to do', source: 'Source', names: 'Skills' }),
    namesMore: ({ n }) => ` and ${n} more`,
    table: Object.freeze({ caption: 'What is checked', columns: Object.freeze(['Level', 'What', 'Limit or recommendation', 'Applies to', 'Source']) }),
    ruleScope: Object.freeze({ session: 'latest session', period: 'period', disk: 'files on disk' }),
    rulesChecked: ({ version, date }) => `Rules checked with Claude Code ${version} on ${date}.`,
    rulesFoot: 'No hint only means: nothing is documented for these items. Not checked is how large the base context is – Anthropic gives no number for it.',
    ruleChecked: Object.freeze({
      both: ({ version, date }) => `Rule checked with Claude Code ${version} on ${date}.`,
      version: ({ version }) => `Rule checked with Claude Code ${version}.`,
      date: ({ date }) => `Rule checked on ${date}.`,
    }),
    seenRose: ({ date }) => `Seen as a hint on ${date}; it has since become a warning.`,
    diskNote: ({ n, one, kind }) => `Changed since then – at least ${n} ${kind === 'lines' ? (one ? 'line' : 'lines') : (one ? 'character' : 'characters')} on disk`,
  }),
});
