// archive-dialogs.de.js – deutsche Texte der Dialoge des Archivs (Zeitraum packen, gepackte Archive, Ablageorte, Frage beim Ordnerwechsel)
// Stand: 2026-12-08

const sessions = n => `${n} ${n === 1 ? 'Sitzung' : 'Sitzungen'}`;
const zips = n => `${n} ${n === 1 ? 'Zip-Datei' : 'Zip-Dateien'}`;

export default Object.freeze({
  pack: Object.freeze({
    title: 'Zeitraum packen …',
    intro: 'Packt die Sitzungen eines Zeitraums (ganze Tage, nach dem Tag ihrer letzten Zeile) in eine Zip-Datei je Ablageort. Heutige und laufende Sitzungen bleiben ungepackt; das Cockpit löscht nie eine Zip-Datei.',
    from: 'Von',
    to: 'Bis',
    pack: 'Packen',
    cancel: 'Abbrechen',
    close: 'Schließen',
    reversed: '„Von“ liegt nach „bis“.',
    choose: 'Zeitraum wählen: von und bis.',
    computing: 'Vorschau wird berechnet …',
    summary: ({ n, size, zipSize }) => `${sessions(n)}, ${size} → etwa ${zipSize} gepackt`,
    cancelledSome: ({ n, zipCount, size }) => `Abgebrochen – ${sessions(n)} schon in ${zips(zipCount)} gepackt (${size}), der Rest bleibt beim Alten.`,
    cancelledNone: 'Abgebrochen – alles bleibt beim Alten.',
    done: ({ n, zipCount, size }) => `${sessions(n)} in ${zips(zipCount)} gepackt (${size}).`,
    leftovers: ({ n }) => `${n} ${n === 1 ? 'Rohkopie ließ' : 'Rohkopien ließen'} sich nicht löschen.`,
    cancelling: 'Wird abgebrochen …',
    running: 'Packen läuft …',
  }),
  packed: Object.freeze({
    title: 'Gepacktes Archiv öffnen …',
    intro: 'Ein gepacktes Archiv ist eine Zip-Datei aus „Zeitraum packen“. Es wird nur lesend geöffnet; das laufende Archiv bleibt unberührt.',
    other: 'Andere Datei …',
    close: 'Schließen',
    current: 'geöffnet',
    loading: 'Liste wird geholt …',
    none: 'Keine gepackten Archive an den Ablageorten. „Andere Datei …“ öffnet eine Zip-Datei von Hand.',
  }),
  move: Object.freeze({
    from: ({ path }) => `Bisher: ${path}`,
    to: ({ path }) => `Neu: ${path}`,
  }),
  locations: Object.freeze({
    title: 'Ablageorte …',
    intro: 'Neue Kopien gehen in den Ablageort des Projekts, sonst in den Standardort.',
    close: 'Schließen',
    change: 'Ändern …',
    changeDefault: 'Standardort ändern',
    changeProject: ({ project }) => `Ort des Projekts ${project} ändern`,
    remove: 'Entfernen',
    removeProject: ({ project }) => `Projekt ${project} entfernen`,
    add: 'Projekt hinzufügen …',
    addLabel: 'Projekt mit eigenem Ort hinzufügen',
    rowProject: ({ project }) => `Projekt ${project}`,
    rowFormer: 'Früherer Ort',
    loading: 'Ablageorte werden geholt …',
    disabled: 'Die Übernahme ist ausgeschaltet (archive.enabled); vorhandene Archive bleiben durchsuchbar.',
    states: Object.freeze({
      running: 'läuft',
      paused: 'angehalten: wenig Platz',
      noRoom: 'nicht eingerichtet: zu wenig Platz',
      off: 'ausgeschaltet',
      pending: 'wird eingerichtet',
      former: 'nur lesend',
      invalid: 'ungültiger Ordner – bitte neu wählen',
      notSetUp: 'nicht eingerichtet',
    }),
    stateExplain: Object.freeze({
      notSetUp: 'Dieses Cockpit richtet den Standardort nicht selbst ein – etwa weil es mit einer Prüf-Option läuft, der freie Platz unbekannt ist oder es noch keine Gespräche von Claude gibt.',
    }),
    headings: Object.freeze({ default: 'Standardort', projects: 'Projekte mit eigenem Ort', former: 'Frühere Orte' }),
    formerNote: '(nur lesend, bleiben durchsuchbar)',
    none: '(keine)',
    explain: Object.freeze({
      default: 'Hier sichert das Cockpit alle Gespräche, die keinem Projekt mit eigenem Ort gehören – je Projekt in einem Unterordner. '
        + 'Die Suche findet alles, was hier liegt. „Ändern …“ fragt, ob das bisherige Archiv mitkommt.',
      projects: 'Gespräche aus diesem Projektordner, auch aus seinen Unterordnern, liegen nur an seinem eigenen Ort. '
        + 'Die Suche findet sie zusammen mit allen anderen.',
      former: 'Hier lag das Archiv früher. Das Cockpit legt dort nichts Neues ab; die Suche findet aber weiter alles, was dort liegt.',
    }),
    infoPrefix: 'Erklärung: ',
  }),
  confirm: Object.freeze({
    yes: 'Ja',
    no: 'Nein',
    cancel: 'Abbrechen',
    hint: 'Nein: Neue Kopien gehen in den neuen Ordner, das bisherige Archiv bleibt als früherer Ort durchsuchbar.',
  }),
});
