// preview.de.js – deutsche Texte der Vorschau (Reiterleiste, Vorschau-Ebene, Kopf, Hinweise, Änderungen, Markdown, Bilder)
// Stand: 2026-12-06

export default Object.freeze({
  // preview.html und index.html: feste Texte
  page: Object.freeze({
    title: 'Vorschau – Claude Cockpit',
    layerLabel: 'Vorschau',
  }),
  // preview-dock-state.js: Knopf „Abdocken“ bzw. „Andocken“ im Kopf eines Reiters
  dock: Object.freeze({
    undockText: 'Abdocken',
    undockTitle: 'In einem eigenen Fenster zeigen',
    dockText: 'Andocken',
    dockTitle: 'Zurück in die Reiterleiste des Cockpits',
  }),
  // view-tabs.js und index.html: Reiterleiste
  tabs: Object.freeze({
    barLabel: 'Terminal und offene Dateien',
    arrowLeft: 'Reiter nach links rollen',
    arrowRight: 'Reiter nach rechts rollen',
    closeTitle: 'Schließen (Strg+W)',
    closeLabel: ({ label }) => `${label} schließen`,
    badgeWaiting: 'Claude wartet auf eine Freigabe oder Antwort',
    badgeDone: 'Claude ist fertig',
  }),
  // preview-pane.js: Kopf, Hinweiszeile, Platzhalter
  pane: Object.freeze({
    noSource: 'Diese Quelle gibt es noch nicht.',
    markdownTooLarge: 'Große Markdown-Datei – als Text gezeigt.',
    markdownFailed: 'Markdown konnte nicht dargestellt werden – als Text gezeigt.',
    linkOutDrive: 'Der Link führt aus dem Laufwerk heraus.',
    linkOutRoot: 'Der Link führt aus dem Arbeitsordner heraus.',
    editTopLine: 'Im Editor öffnen (oberste sichtbare Zeile)',
    editChange: 'Im Editor öffnen (Zeile der neuesten Änderung)',
    binary: 'Binärdatei – keine Vorschau.',
    empty: 'Die Datei ist leer.',
    gone: 'Die Datei ist nicht mehr da (gelöscht oder umbenannt).',
    notFound: 'Datei nicht gefunden.',
    denied: ({ reason }) => `Keine Vorschau: ${reason}.`,
    failed: ({ reason }) => `Lesen fehlgeschlagen: ${reason}`,
    reasonUnknown: 'unbekannt',
    frameTitle: ({ name }) => `Vorschau: ${name}`,
    loadingChanges: 'Lade Änderungen …',
    viewLabel: 'Ansicht',
    previewText: 'Vorschau',
    changesText: 'Änderungen',
    changesTitleSession: 'Änderungen dieser Datei (in der Sitzung oder gegen HEAD)',
    changesTitleHead: 'Änderungen dieser Datei gegen HEAD',
    copyTitle: 'Vollen Pfad in die Zwischenablage kopieren',
    bodyLabel: ({ name }) => `Inhalt von ${name}`,
  }),
  // preview-find.js: Suche im Reiter (Knöpfe aus searchTexts.bar)
  find: Object.freeze({
    label: ({ name }) => `In ${name} suchen`,
  }),
  // preview-text.js: Größen, Hinweis für große Dateien, Änderungen
  text: Object.freeze({
    bytes: ({ n, text }) => `${text} Byte`,
    bigFile: ({ size, first }) => `Große Datei (${size}): gezeigt wird nur das Ende ab Zeile ${first}.`,
    kinds: Object.freeze({ added: 'neu angelegt', changed: 'geändert', pending: 'vorgemerkt', deleted: 'gelöscht' }),
    emptySession: 'Keine gespeicherten Änderungen aus dieser Sitzung.',
    truncatedChanges: 'Ältere Änderungen sind nicht gespeichert (höchstens 20 je Datei).',
    emptyHead: 'Keine Änderungen gegen HEAD.',
    headError: ({ error }) => `Kein Diff gegen HEAD: ${error}`,
    unknownAgent: 'Unbekannt',
  }),
  // text-view.js: gekürzte Zeile
  line: Object.freeze({
    more: ({ n }) => `+${n} Zeichen`,
    cutTitle: ({ more }) => `Zeile gekürzt angezeigt – ${more}; ganz im Editor`,
  }),
  // markdown-images.js, markdown-view.js, markdown-render.js: Bilder
  images: Object.freeze({
    outsideRoot: 'außerhalb des Arbeitsordners',
    outsideDrive: 'außerhalb des Laufwerks',
    missing: 'nicht gefunden',
    unsupported: 'Format nicht unterstützt (PNG, JPEG, GIF, WebP)',
    tooLarge: 'zu groß (höchstens 5 MB je Bild, 20 MB je Datei)',
    invalidData: 'Bilddaten ungültig',
    unknownState: 'unbekannter Zustand',
    tooMany: ({ max }) => `zu viele Bilder in dieser Datei (höchstens ${max})`,
    unreadable: 'Bilddaten nicht lesbar',
    blocked: ({ reason }) => `Bild nicht geladen: ${reason}`,
    unknownReason: 'unbekannter Grund',
    alt: 'Bild',
    blockedTitle: 'Bild nicht geladen: nur Dateien aus dem Arbeitsordner',
  }),
});
