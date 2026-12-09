// central-talks.de.js – deutsche Texte der Gruppe „In Gesprächen“ und der Zeiträume der Zentrale
// Stand: 2026-12-07

export default Object.freeze({
  // Zeitraum als Wort hinter einer Zahl („3 Sitzungen insgesamt“, „5 Treffer heute“); „all“ zeigt die Gruppe nicht.
  periods: Object.freeze({ today: 'heute', '7d': 'in 7 Tagen', '30d': 'in 30 Tagen', all: 'insgesamt' }),
  talks: Object.freeze({
    title: 'In Gesprächen',
    listName: 'Treffer in Gesprächen',
    busy: 'Sucht …',
    hits: ({ n }) => `${n} Treffer`,
    spots: ({ n }) => (n === 1 ? '1 Fundstelle' : `${n} Fundstellen`),
    inAgents: ({ k }) => `davon ${k} in Agenten`,
    inAgent: ({ name }) => `in Agent „${name}“`,
    snippet: ({ text }) => `Ausschnitt: ${text}`,
    more: ({ n }) => (n === 1 ? '1 weiteren Treffer zeigen' : `${n} weitere Treffer zeigen`),
    short: 'Ab 3 Zeichen je Wort sucht die Zentrale auch in Gesprächen.',
    noArchiveTitle: 'Volltext braucht das Agenten-Archiv.',
    noArchiveText: 'Ohne Archiv sucht die Zentrale nur in Titeln und Ordnern.',
    offNoArchive: 'Das Archiv ist ausgeschaltet – die Zentrale sucht nur in Titeln und Ordnern.',
    noRoom: ({ drive }) => `Das Archiv ist nicht eingerichtet: zu wenig Platz auf ${drive}. Anderen Ordner wählen: in einem Cockpit „Archiv“ › „Ablageorte …“.`,
    noRoomDrive: 'dem Laufwerk',
    openConfig: 'Einstellungen öffnen',
    off: 'Die Übernahme ins Archiv ist aus – neuere Sitzungen fehlen in dieser Suche.',
    partial: 'Ein Teil des Archivs ließ sich nicht lesen – Treffer oder Ausschnitte von dort können in dieser Suche fehlen.',
    // when = das Wort des Zeitraums (periods) oder ''
    none: ({ query, when }) => `Kein Gespräch enthält „${query}“${when ? ` ${when}` : ''}.`,
    failed: 'Die Suche im Archiv ist gescheitert. Einzelheiten stehen im Protokoll der Zentrale.',
    archiveBusy: 'Das Archiv ist gerade beschäftigt – gleich noch einmal versuchen.',
    announce: ({ n }) => `In Gesprächen: ${n} Treffer.`,
    spotsTitle: ({ query }) => `Fundstellen zu „${query}“`,
    moreSpots: ({ n }) => (n === 1 ? 'und 1 weitere Fundstelle' : `und ${n} weitere Fundstellen`),
    spotsNote: 'Ausschnitte aus dem Agenten-Archiv.',
    openInArchive: 'Im Archiv öffnen',
    spotsNone: 'Die Ausschnitte ließen sich nicht lesen.',
    fromArchive: 'aus dem Archiv',
    source: 'Agenten-Archiv',
    placeholder: 'Titel, Ordner und Gespräche durchsuchen',
    label: 'In Titeln, Ordnern und Gesprächen suchen',
    placeholderPlain: 'Titel oder Ordner suchen',
    labelPlain: 'In Titeln und Ordnern suchen',
  }),
  // Wer eine Fundstelle sagt: die Hauptsitzung oder ein Agent (die Anzeige richtet sich nach main, nie nach dem gespeicherten Namen).
  roles: Object.freeze({
    main: 'Hauptsitzung',
    agent: ({ name }) => `Agent „${name}“`,
    agentPlain: 'Agent',
  }),
});
