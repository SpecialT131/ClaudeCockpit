// usage.de.js – deutsche Texte der Nutzung (Reiter und Fenster „Nutzung“, Balken, Zusammenfassung)
// Stand: 2026-12-06

export default Object.freeze({
  // Feste Elemente der Seiten (usage.html, index.html).
  page: Object.freeze({
    title: 'Nutzung – Claude Cockpit',
    heading: 'Nutzung',
    layerLabel: 'Nutzung',
    tabLabel: 'Nutzung',
    tabCloseLabel: 'Nutzung schließen',
    barsLabel: 'Nutzung',
  }),
  // Zahlen, Zeiten und Wörter der Balken und des Kopfes (usage-format.js).
  format: Object.freeze({
    windows: Object.freeze({ seven_day: 'Woche', five_hour: 'Sitzung' }),
    contextLabel: 'Kontext',
    noData: 'keine Angabe',
    noDataTitle: 'Keine Angabe – die Statuszeile hat noch keinen Stand geliefert.',
    percent: ({ n }) => `${n} %`,
    resetDay: ({ day, time }) => `neu ${day} ${time}`,
    resetDate: ({ date }) => `neu ${date}`,
    resetLong: ({ day, date, time }) => `neu ${day} ${date} ${time}`,
    stamp: ({ time }) => `Stand ${time}`,
    growth: ({ n, time }) => `+${n} % seit ${time}`,
    amount: ({ used, size }) => `${used} von ${size}`,
    amountTokens: ({ amount }) => `, ${amount} Token`,
    tokensOnly: ' Token',
    levelWarn: ', hoch',
    levelHigh: ', fast voll',
    kinds: Object.freeze({ instruction: 'Anweisung', read: 'gelesen', skill: 'Skill', 'agent-definition': 'Agent-Definition' }),
    tags: Object.freeze({ teammate: 'Teammate', workflow: 'Workflow' }),
    reasonAgent: ({ group }) => `Agent ${group}`,
    reasons: Object.freeze({ start: 'Start', compact: '/compact', rule: 'Regel', subfolder: 'Unterordner' }),
    mainGroup: 'Hauptsitzung',
  }),
  // Suchzeile, Kopf und Gerüst des Reiters (usage-view.js).
  search: Object.freeze({
    placeholder: 'Suchen',
    inputLabel: 'In allen Listen der Nutzung suchen',
    barLabel: 'Nutzung durchsuchen',
    textLabel: 'Suchtext',
    hits: ({ n }) => `${n} Treffer`,
    headLabel: 'Woche und Kontext',
    regionLabel: 'Nutzung dieser Sitzung',
  }),
  sections: Object.freeze({
    top: 'Größte Posten',
    agents: 'Nach Agentenart',
    instructions: 'Dateien – von Claude selbst geladen',
    reads: 'Dateien – mit Read gelesen',
    context: 'Kontext (wie /context)',
  }),
  // Spaltenköpfe der Tabellen (auch der Zusammenfassung).
  tables: Object.freeze({
    top: Object.freeze(['Art', 'Name', 'Ladungen', 'je Ladung', 'insgesamt']),
    agents: Object.freeze(['Wer', 'Läufe', 'Modell', 'neu', 'aus dem Cache', 'Anteil (neu)']),
    instructions: Object.freeze(['Datei', 'Ladungen', 'Art', 'wodurch', 'Auslöser', 'je Ladung']),
    reads: Object.freeze(['Datei', 'gelesen', 'von', 'je Lesen']),
    areas: Object.freeze(['Bereich', 'Token', 'Anteil']),
    memory: Object.freeze(['Datei', 'Art', 'Token']),
    skills: Object.freeze(['Skill', 'Quelle', 'Token']),
    servers: Object.freeze(['Server', 'Werkzeuge', 'Token (wenn alle geladen)']),
    customAgents: Object.freeze(['Agent', 'Quelle', 'Token']),
    empty: 'Keine Einträge.',
    noHits: 'Keine Treffer.',
    large: 'groß',
    moreRows: ({ n }) => `${n} weitere – über die Suche eingrenzen`,
    moreItems: ({ n }) => `${n} weitere`,
  }),
  // Abschnitt „Kontext (wie /context)“.
  context: Object.freeze({
    areas: 'Bereiche',
    memory: 'Memory-Dateien',
    skills: 'Skills',
    servers: 'MCP-Server (wenn alle geladen)',
    customAgents: 'Eigene Agenten',
    output: ({ time }) => `Ausgabe von /context um ${time}`,
    of: ({ size }) => ` von ${size}`,
    loadedFiles: ({ n }) => `${n} ${n === 1 ? 'Anweisungsdatei' : 'Anweisungsdateien'} von Claude geladen (Liste oben)`,
    skillList: ({ n, names }) => `${n} Skills: ${names}`,
    serverList: ({ names }) => `MCP-Server: ${names}`,
    used: ({ amount }) => `Kontext belegt: ${amount}`,
    usedStamp: ({ amount, stamp }) => `Kontext belegt: ${amount} (${stamp})`,
  }),
  // Hinweise und Fuß.
  notes: Object.freeze({
    noContext: 'Genaue Zahlen nach /context (die Ausgabe geht ins Gespräch, ≈ 1 100 Token).',
    backfill: 'Die ganze Sitzung wird nachgelesen …',
    noReport: 'Noch kein Bericht – die Sitzung wird nachgelesen …',
    agents: '„neu“ = Eingabe + Cache-Schreiben + Ausgabe; „aus dem Cache“ ist viel billiger und deshalb getrennt. Einen Wochen-Prozentwert je Agent gibt es nicht.',
    hookFallback: 'Größen mit „–“ sind unbekannt, bis du einmal /context getippt hast.',
    foot: ({ factor, calibrated }) => `≈ = geschätzt (${factor} Zeichen je Token${calibrated ? ', geeicht an /context' : ''}), „–“ = unbekannt.`,
  }),
  copy: Object.freeze({
    text: 'Zusammenfassung kopieren',
    title: 'Legt den Bericht als Markdown in die Zwischenablage, ohne Inhalte der Dateien',
    done: 'Zusammenfassung kopiert.',
  }),
  // Zusammenfassung als Markdown (usage-summary.js).
  summary: Object.freeze({
    title: ({ time }) => `## Nutzung (Stand ${time})`,
    top: '### Größte Posten',
    agents: '### Nach Agentenart',
    instructions: '### Dateien – von Claude selbst geladen',
    reads: '### Dateien – mit Read gelesen',
    footer: '≈ = geschätzt, „–“ = Größe unbekannt. Ohne Inhalte der Dateien.',
  }),
});
