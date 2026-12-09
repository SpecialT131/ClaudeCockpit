// archive-dialogs.en.js – englische Texte der Dialoge des Archivs (Zeitraum packen, gepackte Archive, Ablageorte, Frage beim Ordnerwechsel)
// Stand: 2026-12-08

const sessions = n => `${n} ${n === 1 ? 'session' : 'sessions'}`;
const zips = n => `${n} ${n === 1 ? 'zip file' : 'zip files'}`;

export default Object.freeze({
  pack: Object.freeze({
    title: 'Pack period…',
    intro: 'Packs the sessions of a period (whole days, by the day of their last line) into one zip file per storage location. '
      + 'Today\'s and running sessions stay unpacked; the Cockpit never deletes a zip file.',
    from: 'From',
    to: 'To',
    pack: 'Pack',
    cancel: 'Cancel',
    close: 'Close',
    reversed: '"From" is after "To".',
    choose: 'Choose a period: from and to.',
    computing: 'Calculating preview…',
    summary: ({ n, size, zipSize }) => `${sessions(n)}, ${size} → about ${zipSize} packed`,
    cancelledSome: ({ n, zipCount, size }) => `Cancelled – ${sessions(n)} already packed into ${zips(zipCount)} (${size}); the rest stays as it was.`,
    cancelledNone: 'Cancelled – everything stays as it was.',
    done: ({ n, zipCount, size }) => `${sessions(n)} packed into ${zips(zipCount)} (${size}).`,
    leftovers: ({ n }) => (n === 1 ? '1 raw copy could not be deleted.' : `${n} raw copies could not be deleted.`),
    cancelling: 'Cancelling…',
    running: 'Packing…',
  }),
  packed: Object.freeze({
    title: 'Open packed archive…',
    intro: 'A packed archive is a zip file from "Pack period". It is opened read only; the running archive is not touched.',
    other: 'Other file…',
    close: 'Close',
    current: 'open',
    loading: 'Loading the list…',
    none: 'There are no packed archives at the storage locations. "Other file…" opens a zip file by hand.',
  }),
  move: Object.freeze({
    from: ({ path }) => `Previous: ${path}`,
    to: ({ path }) => `New: ${path}`,
  }),
  locations: Object.freeze({
    title: 'Storage locations…',
    intro: 'New copies go to the storage location of the project, otherwise to the default location.',
    close: 'Close',
    change: 'Change…',
    changeDefault: 'Change default location',
    changeProject: ({ project }) => `Change storage location of project ${project}`,
    remove: 'Remove',
    removeProject: ({ project }) => `Remove project ${project}`,
    add: 'Add project…',
    addLabel: 'Add a project with its own storage location',
    rowProject: ({ project }) => `Project ${project}`,
    rowFormer: 'Former location',
    loading: 'Loading the storage locations…',
    disabled: 'Saving to the archive is turned off (archive.enabled); existing archives stay searchable.',
    states: Object.freeze({
      running: 'running',
      paused: 'paused: low space',
      noRoom: 'not set up: not enough space',
      off: 'turned off',
      pending: 'being set up',
      former: 'read only',
      invalid: 'invalid folder – please choose again',
      notSetUp: 'not set up',
    }),
    stateExplain: Object.freeze({
      notSetUp: 'This Cockpit does not set up the default location itself – for example because it runs with a test option, the free space is unknown, or there are no conversations from Claude yet.',
    }),
    headings: Object.freeze({ default: 'Default location', projects: 'Projects with their own location', former: 'Former locations' }),
    formerNote: '(read only, still searchable)',
    none: '(none)',
    explain: Object.freeze({
      default: 'Here the Cockpit saves all conversations that do not belong to a project with its own location – one subfolder per project. '
        + 'Search finds everything stored here. "Change…" asks whether the existing archive comes along.',
      projects: 'Conversations from this project folder, including its subfolders, are stored only at its own location. '
        + 'Search finds them together with all the others.',
      former: 'The archive used to be here. The Cockpit saves nothing new there, but search still finds everything stored there.',
    }),
    infoPrefix: 'Explanation: ',
  }),
  confirm: Object.freeze({
    yes: 'Yes',
    no: 'No',
    cancel: 'Cancel',
    hint: 'No: New copies go to the new folder; the previous archive stays searchable as a former location.',
  }),
});
