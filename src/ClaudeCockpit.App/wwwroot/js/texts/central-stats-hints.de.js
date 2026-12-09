// central-stats-hints.de.js – deutsche Texte der Hinweise im Bereich „Statistik“ der Zentrale (Sätze je Regel, Zustände, Knöpfe, Tabelle)
// Stand: 2026-12-08

export default Object.freeze({
  units: Object.freeze({
    lines: ({ n, one }) => `${n} ${one ? 'Zeile' : 'Zeilen'}`,
    chars: ({ n, one }) => `${n} ${one ? 'Zeichen' : 'Zeichen'}`,
    kb: ({ n }) => `${n} KB`,
    tokens: ({ n, one }) => `${n} ${one ? 'Token' : 'Token'}`,
  }),
  times: ({ n, one }) => (one ? 'einmal' : `${n}-mal`),
  rules: Object.freeze({
    H1: Object.freeze({
      sentence: ({ size, lines, limit }) => `„MEMORY.md“${size === null ? '' : ` mit ${size}`} nur zum Teil geladen (Grenze ${lines} Zeilen oder ${limit})`,
      short: () => '„MEMORY.md“ nur zum Teil geladen',
      why: ({ lines, limit, exact }) => `Claude Code lädt beim Start die ersten ${lines} Zeilen oder ${limit}${exact === null ? '' : ` (${exact})`}, `
        + 'je nachdem, was zuerst erreicht ist. Was darüber liegt, fällt beim nächsten Laden weg; Einträge am Ende fehlen Claude.',
      todo: 'Je Eintrag eine Zeile behalten, Einzelheiten in Themendateien verschieben, veraltete Einträge zusammenlegen oder streichen.',
      label: 'Datei',
    }),
    H2: Object.freeze({
      sentence: ({ hook, period, times, limit }) => `Ausgabe des Hooks „${hook}“ ${period} ${times} gekürzt (Grenze ${limit})`,
      short: ({ hook }) => `Ausgabe des Hooks „${hook}“ gekürzt`,
      why: ({ limit, preview }) => `Ist die Ausgabe länger als ${limit}, speichert Claude Code sie in einer Datei im Sitzungsordner. `
        + `Claude bekommt den Pfad und eine Vorschau der ersten bis zu ${preview} und wird nicht aufgefordert, die Datei zu lesen. `
        + 'Die Grenze lässt sich nicht einstellen.',
      todo: ({ limit }) => `Die Ausgabe des Hooks kürzen: Was Claude immer sehen muss, innerhalb der ${limit} halten.`,
      label: 'Hook',
    }),
    H3: Object.freeze({
      sentence: ({ file, period, times, min, max }) => `„${file}“ ${period} ${times} nur mit dem Anfang geladen (Grenze je nach Kontextfenster ${min} bis ${max} Zeichen)`,
      short: ({ file }) => `„${file}“ nur mit dem Anfang geladen`,
      why: ({ min, window, mid, max }) => 'Von einer zu großen Anweisungsdatei, die Claude Code auf Abruf lädt, bekommt Claude nur den Anfang. '
        + 'Er endet mit dem Hinweis, den Rest mit „Read“ zu lesen; spätere Anweisungen fehlen Claude bis dahin. '
        + `Grenze: ${min} Zeichen bei ${window} Token Kontextfenster; bei 1 Million Token ${mid}, `
        + `für Opus 4.6 und Sonnet 4.6 ${max}.`,
      todo: 'Die Datei kürzen oder einen Teil in eine oder mehrere Regeldateien verschieben.',
      label: 'Datei',
    }),
    H4: Object.freeze({
      sentence: ({ file, disk, n, unknown, g }) => `„${file}“ hat${disk ? ' auf der Platte mindestens' : ''} ${n} Zeichen, mehr als `
        + `${unknown ? 'Claude Codes höchste dokumentierte Grenze von' : 'Claude Codes Grenze von'} ${g} Zeichen`,
      short: ({ file }) => `„${file}“ über Claude Codes Startgrenze`,
      why: ({ frame, version }) => 'Claude Code warnt beim Start und in /status selbst, wenn eine Anweisungsdatei zu lang ist. '
        + 'Gezählt wird der geladene Text ohne Kopfdaten (Frontmatter) und HTML-Kommentare. '
        + `${frame}Die Doku nennt die Zahl für Dateien auf Abruf; das Programm nutzt sie auch beim Start${version === null ? '' : ` (gelesen in Claude Code ${version})`}.`,
      frame: Object.freeze({
        w200k: ({ g, window }) => `${g} Zeichen gelten bei einem Kontextfenster von ${window} Token. `,
        w1m: ({ g }) => `${g} Zeichen gelten bei einem Kontextfenster von 1 Million Token. `,
        big: ({ g, model }) => `${g} Zeichen gelten bei ${model} mit einem Kontextfenster von 1 Million Token. `,
        unknown: () => 'Modell oder Kontextfenster der Sitzung sind nicht sicher bekannt; darum gilt hier die höchste Grenze, die die Doku nennt. ',
      }),
      todo: 'Mit /memory Kontext freimachen, Regeln mit „paths“ verwenden und kürzen, was nicht in jeder Sitzung gebraucht wird.',
      label: 'Datei',
    }),
    H5: Object.freeze({
      sentence: ({ n, m, one, limit }) => `Namen und Beschreibungen von ${m === null ? 'Subagenten' : `${m} ${one ? 'Subagent' : 'Subagenten'}`} haben zusammen mindestens ${n} Token, `
        + `mehr als Claude Codes Grenze von ${limit}`,
      short: () => 'Beschreibungen der Subagenten zusammen zu lang',
      why: ({ limit }) => `Claude Code warnt beim Start selbst, wenn die Beschreibungen der Subagenten zusammen über ${limit} Token liegen; die eingebauten zählen nicht. `
        + 'Gerechnet wird wie in Claude Code: Zeichen geteilt durch 4. Geladen werden trotzdem alle Agenten.',
      todo: 'Das Feld „description“ kürzen und Agentendateien entfernen, die nicht mehr gebraucht werden.',
      label: null,
    }),
    H6: Object.freeze({
      sentence: ({ n, m, one }) => `${n} von ${m} Skills ${one ? 'steht' : 'stehen'} ohne Beschreibung in Claudes Verzeichnis`,
      short: () => 'Skills ohne Beschreibung in Claudes Verzeichnis',
      why: ({ percent }) => `Zwei Gründe sind möglich: Das Verzeichnis ist voll (es darf ${percent} des Kontextfensters füllen; `
        + 'dann lässt Claude Code zuerst die Beschreibungen der am seltensten aufgerufenen Skills weg), oder der Skill steht auf „name-only“. '
        + 'Claude kann solche Skills weiter aufrufen, wählt sie aber seltener von selbst.',
      todo: 'Einzelheiten zeigen /skill-doctor und /doctor. Ungenutzte Skills auf „off“ oder „name-only“ stellen, Beschreibungen kürzen oder „skillListingBudgetFraction“ erhöhen (kostet Kontext).',
      label: null,
    }),
    H7: Object.freeze({
      sentence: ({ file, disk, size, limit }) => `„${file}“ hat${disk ? ' auf der Platte mindestens' : ''} ${size} (Empfehlung: unter ${limit})`,
      short: ({ file, limit }) => `„${file}“ über ${limit} Zeilen`,
      why: ({ limit }) => `Anthropic empfiehlt, jede CLAUDE.md unter ${limit} Zeilen zu halten. `
        + 'Längere Dateien brauchen mehr Kontext, und Claude hält sich womöglich weniger genau daran.',
      todo: 'Teile in Regeln mit „paths“ oder in Skills verschieben und streichen, was sich ableiten lässt (/doctor prüft das). Importe mit @ sparen nichts: Sie werden mitgeladen.',
      label: 'Datei',
    }),
    H8: Object.freeze({
      sentence: ({ skill, size, limit }) => `„SKILL.md“ ${skill === null ? '' : `des Skills „${skill}“ `}hat ${size} (Empfehlung: unter ${limit})`,
      short: ({ skill, limit }) => `„SKILL.md“ ${skill === null ? '' : `des Skills „${skill}“ `}über ${limit} Zeilen`,
      why: ({ limit }) => `Anthropic empfiehlt, SKILL.md unter ${limit} Zeilen zu halten. Gezählt wird der Text ohne Kopfdaten (Frontmatter).`,
      todo: 'Ausführliches Nachschlagematerial in eigene Dateien verschieben.',
      label: 'Datei',
    }),
    H9: Object.freeze({
      sentence: ({ file, period, times, detail }) => `Beim Lesen von „${file}“ ${period} ${times} die Grenze je Aufruf überschritten${detail}`,
      detail: Object.freeze({
        token: ({ n, g }) => ` (zuletzt ${n} Token, Grenze ${g})`,
        kb: ({ n, g }) => ` (zuletzt ${n} KB, Grenze ${g} KB)`,
      }),
      short: ({ file }) => `Beim Lesen von „${file}“ die Grenze je Aufruf überschritten`,
      why: ({ tokens, kb }) => `Ein Aufruf von „Read“ liefert höchstens ${tokens} Token (oder den Wert aus CLAUDE_CODE_FILE_READ_MAX_OUTPUT_TOKENS) `
        + `und lehnt ganze Dateien über ${kb} KB ab. Größere Dateien liest Claude in Teilen.`,
      todo: 'Gezielt suchen lassen („Grep“) oder in Teilen lesen lassen („offset“ und „limit“).',
      label: 'Datei',
    }),
    H10: Object.freeze({
      sentence: ({ tool, server, period, times }) => `Ergebnis des MCP-Werkzeugs „${tool}“${server === null ? '' : ` (Server „${server}“)`} ${period} ${times} in eine Datei ausgelagert`,
      short: ({ tool, server }) => `Ergebnis des MCP-Werkzeugs „${tool}“${server === null ? '' : ` (Server „${server}“)`} in eine Datei ausgelagert`,
      why: ({ tokens, chars }) => 'Über der Grenze speichert Claude Code das Ergebnis in einer Datei; Claude bekommt ihren Pfad statt des Inhalts. '
        + `Laut Doku liegt die Grenze bei ${tokens} Token (MAX_MCP_OUTPUT_TOKENS) oder ${chars}; manche Werkzeuge haben eine eigene.`,
      todo: 'Weniger Zeilen, weniger Felder oder einen kürzeren Zeitraum abfragen lassen. Die Token-Grenze setzt MAX_MCP_OUTPUT_TOKENS.',
      label: 'Werkzeug',
    }),
    H15: Object.freeze({
      sentence: ({ n, one, model, period, limit }) => `${n} ${one ? 'Antwort' : 'Antworten'} mit ${model} ${period} über ${limit} Token Prompt (dafür gilt ein höherer Preis)`,
      short: ({ model, limit }) => `Antworten mit ${model} über ${limit} Token Prompt`,
      why: ({ model, limit }) => `Der Preis von ${model} hängt von der Länge des Prompts ab: Anfragen über ${limit} Token kosten mehr; Cache lesen und Cache schreiben zählen mit. `
        + 'Ob das Kontingent eines Abos genauso rechnet, ist nicht belegt.',
      anyModel: 'dem Modell',
      todo: 'Den Kontext klein halten oder ein anderes Modell wählen.',
      label: 'Modell',
    }),
  }),
  limits: Object.freeze({
    H1: ({ lines, limit }) => `${lines} Zeilen oder ${limit}`,
    window: ({ min, max }) => `je nach Kontextfenster ${min} bis ${max} Zeichen`,
    H6: ({ percent }) => `${percent} des Kontextfensters`,
    recommend: ({ lines }) => `Empfehlung: unter ${lines} Zeilen`,
    H9: ({ tokens, kb }) => `${tokens} Token oder ${kb} KB`,
    H10: ({ tokens, chars }) => `${tokens} Token oder ${chars}`,
    model: ({ name, limit }) => `${name}: ${limit} Token Prompt`,
    prompt: ({ tokens }) => `${tokens} Token Prompt`,
  }),
  what: Object.freeze({
    H1: '„MEMORY.md“ nur zum Teil geladen',
    H2: 'Ausgabe eines Hooks gekürzt',
    H3: 'Anweisungsdatei auf Abruf nur mit dem Anfang geladen',
    H4: 'Anweisungsdatei über Claude Codes Startgrenze',
    H5: 'Beschreibungen der Subagenten zusammen zu lang',
    H6: 'Skills ohne Beschreibung in Claudes Verzeichnis',
    H7: '„CLAUDE.md“ oder „CLAUDE.local.md“ zu lang',
    H8: 'Eigene „SKILL.md“ zu lang',
    H9: 'Grenze je Leseaufruf überschritten',
    H10: 'Ergebnis eines MCP-Werkzeugs in eine Datei ausgelagert',
    H15: 'Antworten über der Preisschwelle des Modells',
  }),
  checked: Object.freeze({
    at: ({ time }) => `geprüft um ${time} Uhr`,
    on: ({ day, time }) => `geprüft am ${day} um ${time} Uhr`,
  }),
  seenOn: ({ date }) => `gesehen am ${date}`,
  hints: Object.freeze({
    title: 'Hinweise',
    levelText: Object.freeze({ warn: 'Warnung', info: 'Hinweis' }),
    sub: ({ period }) => 'Wo Claude Code belegbar etwas gekürzt, weggelassen oder ausgelagert hat und wo eine Datei über einer Vorgabe von Anthropic liegt. '
      + `Vorkommen zählen ${period}, Dateien nach ihrem jüngsten Stand.`,
    warnings: ({ n, one }) => `${n} ${one ? 'Warnung' : 'Warnungen'}`,
    infos: ({ n, one }) => `${n} ${one ? 'Hinweis' : 'Hinweise'}`,
    checking: 'wird geprüft …',
    provisional: 'vorläufig',
    provisionalTitle: 'Noch nicht alle Protokolle der Auswahl sind gezählt; es können Hinweise dazukommen.',
    groupAll: 'Alle Projekte',
    groupAllSum: ({ summary }) => `${summary}, aus Claudes Benutzerordner`,
    cardChecking: 'Die Hinweise werden geprüft …',
    cardWaiting: 'Die Hinweise werden geprüft, sobald die Zentrale aktiv ist.',
    cardFailed: 'Die Hinweise lassen sich gerade nicht prüfen.',
    emptyFirst: 'Bisher keine Hinweise zu den geprüften Punkten; es wird noch gezählt.',
    empty: 'Keine Hinweise zu den geprüften Punkten.',
    emptySeen: ({ n, one }) => `Keine weiteren Hinweise zu den geprüften Punkten. ${one ? '1 gesehener Hinweis trifft' : `${n} gesehene Hinweise treffen`} derzeit zu.`,
    bars: Object.freeze({
      newer: Object.freeze({ title: 'Die Liste der gesehenen Hinweise stammt von einer neueren Fassung des Cockpits.',
        text: 'Diese Zentrale liest sie nur. Nach einem Update lassen sich Hinweise wieder als gesehen markieren.' }),
      unreadable: Object.freeze({ title: 'Die Liste der gesehenen Hinweise war unlesbar.',
        text: 'Sie liegt jetzt als „hints-seen.json.defekt“ daneben, und die Liste beginnt leer. Schon gesehene Hinweise stehen darum wieder hier.' }),
      saveFailed: Object.freeze({ title: 'Das ließ sich nicht speichern.',
        text: 'Die Liste der gesehenen Hinweise ist unverändert. Einzelheiten stehen im Protokoll der Zentrale.' }),
    }),
    seenTitle: 'Gesehene Hinweise',
    rulesTitle: 'Was geprüft wird',
    appliesNow: 'trifft derzeit zu',
    appliesNot: 'trifft derzeit nicht zu',
    appliesChecking: 'wird geprüft …',
    appliesNotPeriod: ({ period }) => `${period} nicht vorgekommen`,
    gone: 'Projekt nicht mehr vorhanden',
    when: Object.freeze({ period: ({ date }) => `zuletzt ${date}`, state: ({ date }) => `Sitzung vom ${date}`, disk: 'auf der Platte' }),
    others: ({ n, one }) => `${n} ${one ? 'Hinweis gilt' : 'Hinweise gelten'} für alle Projekte.`,
    buttons: Object.freeze({
      seen: 'Gesehen', seenAll: 'Alle gezeigten als gesehen', restore: 'Wieder zeigen', restoreAll: 'Alle wieder zeigen', copyPath: 'Pfad kopieren',
      copied: 'Kopiert', showAll: ({ n }) => `Alle ${n} zeigen`, showLess: 'Weniger zeigen',
      moreProjects: ({ n, one }) => `${n} ${one ? 'weiteres Projekt' : 'weitere Projekte'} zeigen`, showOthers: 'Alle Projekte zeigen',
    }),
    tips: Object.freeze({
      seenInfo: 'Ausblenden; kommt wieder, falls daraus eine Warnung wird',
      seenWarn: 'Ausblenden; steht dann unter „Gesehene Hinweise“',
      seenAll: 'Markiert die sichtbaren Zeilen dieses Umfangs als gesehen',
      restoreAll: 'Gilt für die Einträge dieses Umfangs',
      locked: 'Gesperrt: Die Liste der gesehenen Hinweise stammt von einer neueren Fassung des Cockpits.',
    }),
    aria: Object.freeze({ seen: ({ short }) => `Gesehen: ${short}`, restore: ({ short }) => `Wieder zeigen: ${short}` }),
    announce: Object.freeze({
      seen: 'Als gesehen markiert.', seenLast: 'Als gesehen markiert. Keine Hinweise mehr danach.', seenMany: ({ n }) => `${n} als gesehen markiert.`,
      restored: 'Wird wieder gezeigt.', restoredLater: 'Wird wieder gezeigt, sobald es zutrifft.',
      restoredMany: ({ n }) => `${n} werden wieder gezeigt, sobald sie zutreffen.`, copied: 'Kopiert',
    }),
    labels: Object.freeze({ file: 'Datei', also: 'Dazu', seen: 'Gesehen', why: 'Warum', todo: 'Was tun', source: 'Quelle', names: 'Skills' }),
    namesMore: ({ n }) => ` und ${n} weitere`,
    table: Object.freeze({ caption: 'Was geprüft wird', columns: Object.freeze(['Stufe', 'Was', 'Grenze oder Empfehlung', 'Gilt für', 'Quelle']) }),
    ruleScope: Object.freeze({ session: 'jüngste Sitzung', period: 'Zeitraum', disk: 'Dateien auf der Platte' }),
    rulesChecked: ({ version, date }) => `Regeln geprüft mit Claude Code ${version} am ${date}.`,
    rulesFoot: 'Keine Meldung heißt nur: Zu diesen Punkten ist nichts belegt. Nicht geprüft wird, wie groß der Grundkontext ist – dafür nennt Anthropic keine Zahl.',
    ruleChecked: Object.freeze({
      both: ({ version, date }) => `Regel geprüft mit Claude Code ${version} am ${date}.`,
      version: ({ version }) => `Regel geprüft mit Claude Code ${version}.`,
      date: ({ date }) => `Regel geprüft am ${date}.`,
    }),
    seenRose: ({ date }) => `Am ${date} als Hinweis gesehen; inzwischen ist daraus eine Warnung geworden.`,
    diskNote: ({ n, one, kind }) => `Seither geändert – auf der Platte mindestens ${n} ${kind === 'lines' ? 'Zeilen' : 'Zeichen'}`,
  }),
});
