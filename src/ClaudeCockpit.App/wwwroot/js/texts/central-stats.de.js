// central-stats.de.js – deutsche Texte des Bereichs „Statistik“ der Zentrale (Chips, feste Texte, Abschnitte, Einheiten, Prozent)
// Stand: 2026-12-09

export default Object.freeze({
  // Zeitraum im Kopf (Chip)
  chips: Object.freeze({ today: 'Heute', '7d': '7 Tage', '30d': '30 Tage', all: 'Alle Tage' }),
  // Abschnitte der Sprungleiste
  sections: Object.freeze({ overview: 'Überblick', hints: 'Hinweise', projects: 'Projekte', sessions: 'Sitzungen', models: 'Modelle und Effort', agents: 'Agenten',
    skills: 'Skills', tools: 'Werkzeuge', mcp: 'MCP-Server', files: 'Dateien' }),
  // Tausendertrenner: schmaler geschützter Abstand, nicht nach der Region
  thousands: '\u202F',
  // Einheiten der Kurzform
  units: Object.freeze({ k: 'k', M: 'M', Mrd: 'Mrd' }),
  // Einheiten ausgeschrieben für Bildschirmleser
  spoken: Object.freeze({
    k: () => 'Tausend',
    M: ({ one }) => (one ? 'Million' : 'Millionen'),
    Mrd: ({ one }) => (one ? 'Milliarde' : 'Milliarden'),
  }),
  // Prozent: n ist die fertig formatierte Zahl
  percent: Object.freeze({
    value: ({ n }) => `${n}\u202F%`,
    less: ({ n }) => `<\u202F${n}\u202F%`,
  }),
  // Verhältnis „von … bis …“ in „So zählt die Statistik“
  range: ({ min, max }) => `${min} bis ${max}`,
  texts: Object.freeze({
    // Reiter und Kopf
    title: 'Statistik',
    allProjects: 'Alle Projekte',
    sessionChip: ({ title }) => `Sitzung „${title}“`,
    sideChip: ({ n, one }) => `Nebeneinander, ${n} ${one ? 'Sitzung' : 'Sitzungen'}`,
    provisional: 'vorläufig',
    provisionalTitle: 'Noch nicht alle Projekte der Auswahl sind gezählt; die Anteile ändern sich noch.',
    // Quellenzeile; date ist das fertig geschriebene Datum der Preisliste, all gilt für den Zeitraum „Alle“
    source: ({ date, archive, all }) => (archive
      ? `Aus Claudes Protokollen auf diesem Rechner und den Kopien im Agenten-Archiv, nur gelesen; gewichtet nach der Preisliste der Modelle vom ${date}.`
      : `Aus Claudes Protokollen auf diesem Rechner, nur gelesen; gewichtet nach der Preisliste der Modelle vom ${date}. `
        + `Ohne Agenten-Archiv fehlen Sitzungen, deren Protokoll Claude schon entfernt hat${all ? ' – „Alle“ ist darum unvollständig.' : '.'}`),
    // Zählzeile
    readingAll: ({ done, total, one, percent }) => `Zählt nach … ${done} von ${total} ${one ? 'Projekt' : 'Projekten'}, ${percent}\u202F%`,
    readingProject: ({ percent }) => `Zählt dieses Projekt nach … ${percent}\u202F%`,
    readingSession: ({ percent }) => `Zählt das Projekt dieser Sitzung nach … ${percent}\u202F%`,
    readingSide: ({ done, total, percent }) => `Zählt die Projekte der Auswahl nach … ${done} von ${total}, ${percent}\u202F%`,
    paused: ' (pausiert, solange die Zentrale nicht aktiv ist)',
    readingName: 'Zählen',
    // Leisten
    failedTitle: 'Die Statistik ließ sich gerade nicht lesen.',
    failedText: 'Vielleicht ist die Datei kurz belegt. Die Zentrale versucht es gleich wieder; bis dahin steht hier der letzte Stand. '
      + 'Einzelheiten stehen im Protokoll der Zentrale.',
    rebuiltTitle: 'Die Statistik zählt nach einem Update neu.',
    rebuiltText: 'Das Cockpit zählt jetzt genauer; bis der Durchgang fertig ist, sind die Zahlen vorläufig.',
    jumpName: 'Abschnitte',
    // Überblick
    overviewSub: ({ when, unknown }) =>
      `Verbrauch der Auswahl ${when}; alle Anteile beziehen sich darauf${unknown ? ' (ohne die Antworten mit Gewicht unbekannt)' : ''}.`,
    figuresName: 'Überblick',
    figProjects: 'Projekte',
    figProjectsSub: ({ when }) => `mit Antworten ${when}`,
    figWhole: 'Anteil am Ganzen',
    figWholeSub: ({ when }) => `aller Projekte ${when}`,
    figProject: 'Anteil am Projekt',
    figProjectSub: ({ share, when }) => `${share} aller Projekte ${when}`,
    figAnswers: 'Antworten',
    figAnswersSub: ({ n }) => `davon ${n} in Agenten`,
    figCache: 'Aus dem Cache',
    figCacheSub: 'des Eingelesenen',
    figBaseline: 'Grundlast',
    figBaselineSub: ({ avg, max }) => `des Eingelesenen · Ø ${avg}, höchstens ${max}`,
    figBaselineSessionSub: ({ share, context }) => `${share} des Eingelesenen · Kontext höchstens ${context}`,
    kindsCaption: 'Token nach Art',
    colKind: 'Art',
    colTokens: 'Token',
    colTokenShare: 'Anteil an den Token',
    colUseShare: 'Anteil am Verbrauch',
    kinds: Object.freeze({ input: 'Neue Eingabe', write: 'Cache schreiben', read: 'Cache lesen', out: 'Ausgabe' }),
    total: 'Zusammen',
    barTokens: 'Token',
    barUse: 'Verbrauch',
    segmentTokens: ({ kind, share }) => `${kind}: ${share} der Token`,
    segmentUse: ({ kind, share }) => `${kind}: ${share} des Verbrauchs`,
    // Kästen; kind ist der Umfang (all, folder, side, sonst Sitzung)
    firstTitle: 'Erstes Zählen',
    firstText: ({ kind }) => {
      const run = 'Das dauert etwas und läuft nur, solange dieser Bereich offen und die Zentrale aktiv ist. Bis dahin sind alle Zahlen vorläufig.';
      if (kind === 'all') {
        return 'Die Statistik zählt zum ersten Mal alle Projekte. Das dauert einige Minuten und läuft nur, solange dieser Bereich offen und die '
          + 'Zentrale aktiv ist. Bis dahin sind alle Zahlen vorläufig; Projekte, die noch fehlen, stehen am Ende der Tabelle.';
      }
      if (kind === 'folder') return `Die Statistik zählt zum ersten Mal dieses Projekt. ${run}`;
      if (kind === 'side') return `Die Statistik zählt zum ersten Mal die Projekte dieser Sitzungen. ${run}`;
      return `Die Statistik zählt zum ersten Mal das Projekt dieser Sitzung. ${run}`;
    },
    unknownFolder: 'Ordner unbekannt',
    rawTokens: 'Token:',
    rawSeparator: ' · ',
    noBreak: 'Ø / höchstens',
    // Unsichtbare Überschriften der Ranglisten
    captions: Object.freeze({
      projects: 'Projekte nach Verbrauch', sessions: 'Sitzungen nach Verbrauch', models: 'Modelle nach Verbrauch, mit Token je Art',
      pair: 'Anteil am Verbrauch nach Modell und Effort', agents: 'Agenten nach Verbrauch', skills: 'Skills nach geschätzter Größe',
      tools: 'Werkzeuge nach geschätzter Größe der Ergebnisse', mcp: 'MCP-Server nach geschätzter Größe der Ergebnisse',
      files: 'Dateien nach geschätzter Größe der gelesenen Inhalte',
    }),
    captionFirst: ({ name, shown, total }) => `${name}, die ersten ${shown} von ${total}`,
    unknownTitle: ({ n, one }) => `${n} ${one ? 'Antwort' : 'Antworten'} mit Gewicht unbekannt`,
    unknownText: ({ ids }) => `Claude nennt dafür das Modell ${ids.map(id => `„${id}“`).join(', ')}, das die Tabelle der Gewichte dieses Cockpits noch nicht kennt. `
      + 'Ihre Token stehen unter „Modelle und Effort“; in keinem Anteil zählen sie mit. Mit einem Update des Cockpits kommen neue Gewichte dazu.',
    // Lesehilfe
    legendTitle: 'Lesehilfe',
    legend: Object.freeze([
      Object.freeze({ key: 'share', term: 'Anteil', text: 'Verbrauch gewichtet nach der Preisliste der Modelle: Ausgabe zählt am meisten, Cache lesen am wenigsten.' }),
      Object.freeze({ key: 'approx', term: '≈', text: 'geschätzt aus der Größe der Ergebnisse, nicht gemessen. Geschätzte Listen haben ihren eigenen Anteil: den an allen Ergebnissen der Liste.' }),
      Object.freeze({ key: 'baseline', term: 'Grundlast', text: 'Kontext der ersten Antwort einer Sitzung (Systemprompt, CLAUDE.md, Werkzeuge, erste Eingabe); sie steckt in jeder Anfrage.' }),
      Object.freeze({ key: 'unknown', term: 'Gewicht unbekannt', text: 'das Modell fehlt in der Tabelle des Cockpits; seine Antworten zählen in keinem Anteil.' }),
    ]),
    approx: '≈',
    approxSpoken: 'ungefähr ',
    // Ranglisten
    cols: Object.freeze({
      project: 'Projekt', session: 'Sitzung', model: 'Modell', effort: 'Effort', agentType: 'Agentenart', skill: 'Skill', tool: 'Werkzeug',
      server: 'Server', file: 'Datei', share: 'Anteil', shareEst: 'Anteil ≈', sessions: 'Sitzungen', answers: 'Antworten',
      answerShare: 'Anteil an den Antworten', runs: 'Läufe', calls: 'Aufrufe', reads: 'Lesevorgänge', input: 'Neue Eingabe',
      write: 'Cache schreiben', read: 'Cache lesen', out: 'Ausgabe', cache: 'Aus dem Cache', tokensEst: 'Token ≈', perCall: 'Token je Aufruf ≈',
      perRead: 'Token je Lesen ≈', baselineAvgMax: 'Grundlast Ø / höchstens', baseline: 'Grundlast', baselineShare: 'Grundlast, Anteil',
      contextMax: 'Kontext höchstens', total: 'Zusammen',
    }),
    marks: Object.freeze({ unknown: 'Gewicht unbekannt', partial: 'teils Gewicht unbekannt', pending: 'noch nicht gezählt', missing: 'Ordner fehlt',
      byUser: 'von dir', image: 'Bild' }),
    byUserSome: ({ n }) => `${n} von dir`,
    noType: 'Agent ohne Art',
    noEffort: 'ohne Angabe',
    answersShort: ({ n }) => `${n} Antw.`,
    showAll: ({ n }) => `Alle ${n} zeigen`,
    showMore: ({ n }) => `${n} weitere zeigen`,
    showLess: 'Weniger zeigen',
    mcpTools: ({ n, one }) => `${n} ${one ? 'Werkzeug' : 'Werkzeuge'}`,
    mcpToggle: ({ server, n, one }) => `${server}, ${n} ${one ? 'Werkzeug' : 'Werkzeuge'}`,
    mcpToolOf: ({ server }) => `Werkzeug von ${server}: `,
    unknownSession: ({ id }) => `Sitzung ${id}`,
    projectPick: ({ name }) => `Projekt „${name}“ links wählen`,
    sessionPick: ({ title }) => `Sitzung „${title}“ links wählen`,
    shareTip: 'Anteil am gewichteten Verbrauch der Auswahl',
    shareEstTip: 'Geschätzt: Anteil an allen Ergebnissen dieser Liste',
    imageTip: 'Bilder zählen nur als Aufruf, ohne Token.',
    baselineAvgMaxTip: 'Kontext der ersten Antwort einer Sitzung: Mittel und Höchstwert',
    baselineShareTip: 'Geschätzter Anteil der Grundlast am Eingelesenen',
    // Untertitel
    projectsSub: 'Nach Anteil am Verbrauch. Grundlast: Kontext der ersten Antwort einer Sitzung; ihr Anteil ist geschätzt.',
    projectsPending: ({ n, one }) => `${n} ${one ? 'Projekt ist' : 'Projekte sind'} noch nicht gezählt.`,
    sessionsSubProject: 'Nach Anteil am Verbrauch dieses Projekts. Grundlast: Kontext der ersten Antwort; ihr Anteil ist geschätzt.',
    sessionsSubSide: 'Die Sitzungen der Spalten, nach Anteil am Verbrauch der Auswahl.',
    modelsSub: 'Genau gezählt aus den Antworten; Effort „ohne Angabe“, wo das Protokoll keinen nennt. Die Token je Art stehen bei den Modellen.',
    modelsTitle: 'Modelle',
    pairTitle: 'Modell und Effort',
    pairSub: 'Anteil am Verbrauch je Paar; bei Gewicht unbekannt die Zahl der Antworten.',
    agentsSub: 'Genau gezählt: alle Antworten aus den Protokollen der Agenten, nach ihrer Art (auch eigene wie „code-reviewer“).',
    agentsTotal: ({ share }) => `Agenten zusammen: ${share} des Verbrauchs; der Rest entfällt auf die Hauptsitzungen.`,
    skillsSub: 'Größe der geladenen Skills. „von dir“: über /‹Name› im Terminal aufgerufen.',
    toolsSub: 'Größe der Ergebnisse, auch aus Agenten; ohne MCP-Werkzeuge, Skills und den Aufruf von Agenten.',
    mcpSub: 'Größe der Ergebnisse je Server; aufklappbar je Werkzeug.',
    filesSub: ({ images }) => `Größe der gelesenen Inhalte (Werkzeug „Read“), Pfad relativ zum Projekt.${images ? ' Bilder zählen nur als Aufruf, ohne Token.' : ''}`,
    // Leere Listen
    emptySessions: 'Keine Sitzung mit Antworten in dieser Auswahl.',
    emptyAgents: 'In dieser Auswahl haben keine Agenten gearbeitet.',
    emptySkills: 'In dieser Auswahl wurden keine Skills geladen.',
    emptyTools: 'Keine Werkzeugaufrufe in dieser Auswahl.',
    emptyMcp: 'In dieser Auswahl wurden keine MCP-Werkzeuge aufgerufen.',
    emptyFiles: 'In dieser Auswahl wurden keine Dateien gelesen.',
    // So zählt die Statistik; share und base sind fertig gebaut (Zahlen und Namen), date ist das Datum der Preisliste
    howTitle: 'So zählt die Statistik',
    howCounted: Object.freeze(['Gezählt', 'Jede Antwort von Claude mit Token-Angaben, einmal je Nachricht – auch in Agenten und in fortgesetzten Sitzungen. Antworten ohne echtes Modell zählen nicht.']),
    howShare: ({ w5, w1h, read, out, base, date }) => `Token je Art mal Gewicht: neue Eingabe 1, Cache schreiben ${w5} (für eine Stunde ${w1h}), Cache lesen ${read}, `
      + `Ausgabe ${out} – mal dem Grundpreis des Modells${base}. Preisliste der Modelle vom ${date}.`,
    howShareBare: ({ date }) => `Token je Art mal Gewicht – mal dem Grundpreis des Modells. Preisliste der Modelle vom ${date}.`,
    howShareTerm: 'Anteil',
    howEstimated: Object.freeze(['Geschätzt (≈)', 'Werkzeuge, MCP-Server, Skills und Dateien: Größe ihrer Ergebnisse, etwa vier Zeichen je Token. Bilder zählen nur als Aufruf.']),
    howBaseline: Object.freeze(['Grundlast', 'Kontext der ersten Antwort einer Sitzung, nach dem Start und nach jedem /clear. Ihr Anteil am Eingelesenen ist geschätzt: Grundlast mal Anfragen, geteilt durch den Kontext aller Anfragen.']),
    howContext: Object.freeze(['Kontext höchstens', 'Höchster Stand der Hauptsitzung (neue Eingabe, Cache schreiben und Cache lesen einer Antwort); in Prozent, wenn die Fenstergröße bekannt ist.']),
    howPeriod: Object.freeze(['Zeitraum', 'Nach dem Tag jeder Antwort, in Ortszeit.']),
    howSources: Object.freeze(['Quellen', 'Claudes Protokolle auf diesem Rechner und die Kopien im Agenten-Archiv, nur gelesen.']),
    // Zustände
    empty: Object.freeze({
      loading: 'Statistik wird gelesen …',
      notCountedAllTitle: 'Noch nichts gezählt',
      notCountedAllText: 'Die Statistik zählt gerade; die Zeile oben zeigt, wie weit sie ist.',
      notCountedProjectTitle: 'Dieses Projekt ist noch nicht gezählt',
      notCountedProjectText: 'Es kommt beim Zählen gleich dran; die Zeile oben zeigt, wie weit es ist.',
      notCountedSessionTitle: 'Diese Sitzung ist noch nicht gezählt',
      notCountedSessionText: 'Die Statistik zählt sie, sobald dieser Bereich offen und die Zentrale aktiv ist – dann steht sie hier.',
      periodTitle: 'Keine Antworten in diesem Zeitraum',
      periodText: ({ when }) => `In der Auswahl hat Claude ${when} nicht geantwortet.`,
      periodAction: 'Zeitraum: Alle',
      scopeTitle: 'Keine Antworten in dieser Auswahl',
      scopeText: 'Für diese Auswahl gibt es in Claudes Protokollen keine gezählten Antworten.',
      nothingTitle: 'Noch keine Antworten',
      nothingText: 'Sobald Claude in einer Sitzung antwortet, zeigt die Statistik hier, wo der Verbrauch entsteht – nach Projekt, Modell, Agent, Skill, Werkzeug und Datei.',
      attachedTitle: 'Keine Sitzungskennung',
      attachedText: 'Ein angehängtes Cockpit meldet keine Kennung – ihm lassen sich keine Antworten zuordnen.',
      allProjectsShow: 'Alle Projekte zeigen',
    }),
    // Sitzungsseite
    session: Object.freeze({
      contextMax: 'Kontext höchstens', toolCalls: 'Werkzeugaufrufe', tokens: 'Token', model: 'Modell',
      windowOf: ({ share, size }) => `${share} von ${size}`,
      windowUnknown: 'Fenstergröße unbekannt',
      baseline: ({ value }) => `Grundlast ${value}`,
      inAgents: ({ n }) => `davon ${n} in Agenten`,
      cacheRead: ({ share }) => `${share} aus dem Cache gelesen`,
      modelSub: 'meistgenutzt laut Protokoll',
      notCounted: 'noch nicht gezählt',
      show: 'Im Bereich „Statistik“ zeigen',
    }),
    // Zeile im Band
    band: ({ done, total, one }) => `Statistik: ${done} von ${total} ${one ? 'Projekt' : 'Projekten'} gezählt – sie zählt weiter, sobald die Zentrale aktiv ist.`,
  }),
});
