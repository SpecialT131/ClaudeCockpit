// settings.de.js – deutsche Beschriftungen des Einstellungsmenüs ⚙ (Hauptseite und Zentrale)
// Stand: 2026-12-05

export default Object.freeze({
  heading: 'Farbschema',
  theme: Object.freeze({ system: 'Wie Windows', dark: 'Dunkel', light: 'Hell' }),
  termHeading: 'Farben des Terminals',
  termScheme: Object.freeze({ werkbank: 'Werkbank', windows: 'Windows Terminal' }),
  focusView: 'Fokus-Ansicht: nur Antworten, Bearbeitungen eingeklappt',
  artifactsInApp: 'Artefakte im Cockpit anzeigen',
  tasksMcp: 'Aufgaben für Claude freigeben (MCP)',
  tasksMcpTitle: 'Wirkt ab dem nächsten Start eines Cockpits; eine laufende Sitzung behält ihren Stand.',
  statsMcp: 'Statistik für Claude freigeben (MCP)',
  statsMcpTitle: 'Claude sieht dann auf Anfrage Zahlen, Namen und Pfade aller Projekte. '
    + 'Wirkt ab dem nächsten Start eines Cockpits; eine laufende Sitzung behält ihren Stand.',
  artifactSignout: 'claude.ai im Cockpit: abmelden und Daten löschen',
  guide: 'Anleitung …',
  prerequisites: 'Voraussetzungen …',
  openConfig: 'Alle Einstellungen: config.json im Editor öffnen',
});
