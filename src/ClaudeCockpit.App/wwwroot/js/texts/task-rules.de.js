// task-rules.de.js – deutsche Texte zu Regeln und Ablehnungen: Regelhinweise, Dialog „Erlauben“, Sätze der Ablehnungen
// Stand: 2026-12-16

export default Object.freeze({
  hints: Object.freeze({
    unanchored: 'Wirkt nicht: Claude Code überspringt Regeln mit Platzhalter im Werkzeugnamen (außer „mcp__‹Server›__*“).',
    mcpSpecifier: 'Wirkt nicht: Eine MCP-Regel mit Klammern passt auf keinen Aufruf – nimm den Werkzeugnamen ohne Klammern.',
    workdirOnly: '„(*)“ gilt nur in den Arbeitsordnern (bei „Read“ ohne Wirkung, Lesen ist dort ohnehin frei). Für überall: den Namen ohne Klammern.',
    pathIgnored: 'Wirkt nicht: Claude Code wendet diese Regel mit Pfad nie an – für Dateien „Read(pfad)“ bzw. „Edit(pfad)“ nehmen.',
    broadShell: 'Breit: erlaubt jeden Befehl dieser Shell ohne Rückfrage.',
    broadMcp: 'Breit: erlaubt alle Werkzeuge dieses MCP-Servers.',
    broadFiles: 'Breit: erlaubt Ändern auch außerhalb der Arbeitsordner.',
    broadWeb: 'Breit: erlaubt Abrufe von jeder Adresse ohne Rückfrage.',
    connector: 'Konnektor von claude.ai: Steht das Werkzeug in deiner Organisation auf „Abfrage“, hilft keine Regel.',
    handbackReview: 'Breit: Wirkt nur im Freigabemodus „Auto“ und schaltet dort die Prüfung ab, mit der Claudes Prüfer den Bericht eines Subagenten vor der Rückgabe durchsieht.',
  }),
  allow: Object.freeze({
    suggestions: 'Vorschläge',
    broader: 'Breiter erlauben',
    auto: 'Freigabemodus „Auto“',
    folderNote: 'Ob breite Regeln Befehle mit Ordnerwechsel zulassen, ist nicht gemessen; in der Messung ließ sie nur der Freigabemodus „Auto“ zu.',
    autoWarn: 'Claude Code entscheidet je Aufruf selbst, ob ein Werkzeug ohne Rückfrage läuft. Ob der Modus in deinem Konto verfügbar ist, entscheidet Claude Code; bei Ordnerwechseln war er in der Messung die einzige Einstellung, die sie zuließ.',
    confirm: 'Ich habe die Warnungen gelesen und will der Aufgabe diese Rechte geben.',
    confirmLock: 'Erst bestätigen: Setze den Haken unter den Warnungen.',
    nothing: 'Nichts gewählt – setze bei mindestens einer Regel den Haken „übernehmen“ oder wähle den Freigabemodus „Auto“.',
    checking: 'Prüft die Regeln …',
    noAnswer: 'Keine Antwort vom Cockpit – bitte erneut versuchen.',
    requestedAuto: ({ name }) => `„Erlauben und erneut starten“ mit Freigabemodus „Auto“ für „${name}“ angefordert.`,
  }),
  denial: Object.freeze({
    broader: 'Breiter: ',
    reason: 'Begründung von Claude Code: ',
    covered: ({ rule }) => `Trotz der Regel „${rule}“ abgelehnt.`,
    coveredConnector: 'Wahrscheinlicher Grund: Das Werkzeug steht in deiner Organisation auf „Abfrage“ – dann hilft keine Regel.',
    connector: 'Werkzeug eines Konnektors von claude.ai: Steht es in deiner Organisation auf „Abfrage“, lehnt ein Lauf es ab – auch mit Regel.',
    none: 'Kein enger Vorschlag: Für diesen Befehl passt keine Regel sicher – trag sie bei Bedarf selbst unter „Bearbeiten“ ein.',
    folderNone: 'Kein enger Vorschlag: Der Befehl wechselt den Ordner – keine gemessene enge Regel lässt das zu.',
    hintBody: 'Claude Code lässt Befehle, die mit cd den Ordner wechseln und danach weiterarbeiten, in Läufen nicht zu – auch nicht mit engen Regeln wie Bash(mkdir *); in der Messung ließ sie nur der Freigabemodus „Auto“ zu. Gib diesen Hinweis der Sitzung, die die Aufgabe angelegt hat; sie passt den Auftrag an.',
    calloutNoRule: 'Keine enge Regel hilft – gib den Hinweis unten der Sitzung, die die Aufgabe angelegt hat, oder erlaube breiter über „Erlauben und erneut starten …“.',
    calloutNoRulePlain: 'Für diese Ablehnungen gibt es keine enge Regel – „Erlauben und erneut starten …“ bietet breitere an.',
  }),
  form: Object.freeze({
    hintsLabel: 'Hinweise zu den Regeln',
  }),
});
