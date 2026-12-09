// files.de.js – deutsche Texte der Dateiliste, der Git-Anzeige, des Dateimenüs, des Dialogs „Öffnen mit …“ und der Änderungen
// Stand: 2026-12-06

export default Object.freeze({
  // files-tab.js: Umschalter, Feld und Treffer der Ordnersuche
  mode: Object.freeze({
    groupLabel: 'Ansicht',
    session: 'In der Sitzung',
    folder: 'Im Ordner',
    sessionLabel: 'Sitzung filtern',
    sessionPlaceholder: 'Sitzung filtern …',
    folderLabel: 'Im Ordner suchen',
    folderPlaceholder: 'Im Ordner suchen …',
  }),
  folder: Object.freeze({
    groupNames: 'Dateinamen',
    groupContent: 'Im Inhalt',
    sessionTag: 'Sitzung',
    hits: ({ count }) => `${count} Treffer`,
    openLine: ({ line }) => `Zeile ${line} öffnen`,
  }),
  // git-format.js und git-status.js
  git: Object.freeze({
    panelLabel: 'Nicht committete Dateien',
    errorWord: 'Git-Fehler',
    errorHint: 'git meldet einen Fehler.',
    tooOld: 'git ist zu alt.',
    noBranch: '(kein Branch)',
    unassigned: 'ohne Zuordnung',
    unassignedHint: '„ohne Zuordnung“: nicht über Claudes Datei-Werkzeuge geändert, z. B. per Shell.',
    empty: 'Keine nicht committeten Dateien.',
    emptyShort: 'Keine nicht committeten Dateien',
    filesOne: '1 nicht committete Datei',
    filesMany: ({ n }) => `${n} nicht committete Dateien`,
    more: ({ n }) => `… und ${n} weitere`,
    branchLine: ({ branch }) => `Branch ${branch}`,
    detachedLine: ({ head }) => `Abgetrennter HEAD ${head}`,
    noCommit: 'Noch kein Commit',
    noUpstream: 'Ohne Upstream',
    upToDate: 'gleichauf',
    aheadBehind: ({ ahead, behind }) => `${ahead} voraus, ${behind} zurück`,
    upstreamLine: ({ upstream, where }) => `Upstream ${upstream}: ${where} (lokal bekannter Stand)`,
    clickHint: 'Klicken zeigt die Liste.',
    kinds: Object.freeze({
      modified: 'geändert',
      added: 'neu im Index',
      deleted: 'gelöscht',
      renamed: 'umbenannt',
      copied: 'kopiert',
      typechange: 'Art geändert',
      untracked: 'nicht verfolgt',
      conflict: 'Konflikt',
    }),
    untrackedFolder: 'nicht verfolgter Ordner',
    renamedFrom: ({ kind, from }) => `${kind} von ${from}`,
    staged: 'vorgemerkt',
    partlyStaged: 'teilweise vorgemerkt',
    branchWord: 'Branch ',
    recentCommits: 'Letzte Commits',
  }),
  // file-menu.js
  menu: Object.freeze({
    diff: 'Diff gegen HEAD',
    copiedPath: 'Pfad kopiert.',
    copiedRelPath: 'Relativer Pfad kopiert.',
  }),
  // editor-choice.js
  editor: Object.freeze({
    title: 'Öffnen mit …',
    text: 'Mit welchem Programm sollen Dateien geöffnet werden? Die Wahl wird gespeichert.',
    other: 'Anderes Programm …',
    cancel: 'Abbrechen',
  }),
  // changes-view.js (Ansicht „Änderungen“ der Vorschau)
  changes: Object.freeze({
    sourcesLabel: 'Quelle der Änderungen',
    sessionText: 'In der Sitzung',
    sessionTitle: 'Gespeicherte Änderungen aus dieser Sitzung',
    headText: 'Gegen HEAD',
    headTitle: 'Nicht committete Änderungen gegen den letzten Commit (git diff HEAD)',
    editAtLine: ({ line }) => `Im Editor an Zeile ${line} öffnen`,
  }),
});
