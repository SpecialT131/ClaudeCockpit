// git-format.js – reine Regeln der Git-Anzeige
// Zweck: Beschriftung des Knopfs in der Statusleiste (gitLabel) und Inhalt der Liste der nicht committeten Dateien
//        (gitRows) aus der Nachricht git; Symbol und Text je Art
//        (kindSymbol, liefert icon und label). git-status.js zeichnet daraus das DOM. Rein, nur die Texte kommen aus texts/files.js (GitFormatTests).
// Stand: 2026-12-06

import { filesTexts } from './texts/files.js';

const T = filesTexts.git;

/** gitLabel.icon: Branch-Symbol vor dem Text (git-status.js zeichnet es als SVG aus icons.js). */
export const BRANCH_ICON = 'branch';
/** Für Tests: die Zeichen der Tabellen, nicht ihre Form. */
export { KINDS as GIT_KINDS, UNKNOWN_KIND as GIT_UNKNOWN_KIND };
/** Wort des Knopfs bei einem Fehler von git (das Symbol dazu setzt git-status.js über mark). */
export const GIT_ERROR_TEXT = T.errorWord;
const UNASSIGNED = T.unassigned;
const UNASSIGNED_HINT = T.unassignedHint;
const EMPTY = T.empty;

const KINDS = Object.freeze({
  modified: Object.freeze({ icon: 'changed', label: T.kinds.modified }),
  added: Object.freeze({ icon: 'added', label: T.kinds.added }),
  deleted: Object.freeze({ icon: 'deleted', label: T.kinds.deleted }),
  renamed: Object.freeze({ icon: 'renamed', label: T.kinds.renamed }),
  copied: Object.freeze({ icon: 'copy', label: T.kinds.copied }),
  typechange: Object.freeze({ icon: 'typechange', label: T.kinds.typechange }),
  untracked: Object.freeze({ icon: 'unknown', label: T.kinds.untracked }),
  conflict: Object.freeze({ icon: 'warn', label: T.kinds.conflict }),
});
const UNKNOWN_KIND = Object.freeze({ icon: 'changed', label: T.kinds.modified });

const text = value => (typeof value === 'string' && value.trim() !== '' ? value : null);
const count = value => (Number.isFinite(value) && value > 0 ? Math.floor(value) : 0);
const isFolder = path => /[\\/]$/.test(path);

/** Symbol-Name (aus ICONS) und Text einer Art aus git status. */
export function kindSymbol(kind) {
  const view = typeof kind === 'string' && Object.prototype.hasOwnProperty.call(KINDS, kind) ? KINDS[kind] : UNKNOWN_KIND;
  return { icon: view.icon, label: view.label };
}

/** Zahl aller geänderten Dateien: changedTotal, nie weniger als gezeigt. */
function totalOf(snapshot) {
  const shown = Array.isArray(snapshot.changed) ? snapshot.changed.length : 0;
  return Math.max(count(snapshot.changedTotal), shown);
}

const fileCount = n => (n === 1 ? T.filesOne : T.filesMany({ n }));

/** Name des Stands: Branch, sonst kurzer Hash, sonst „(kein Branch)“. */
function refName(snapshot) {
  return text(snapshot.branch) ?? text(snapshot.head) ?? T.noBranch;
}

/** „↑a ↓b“ – nur mit Upstream, nur Teile > 0; ohne Teile ''. */
function aheadBehind(snapshot) {
  if (!text(snapshot.upstream)) return '';
  const parts = [];
  if (count(snapshot.ahead) > 0) parts.push(`↑${count(snapshot.ahead)}`);
  if (count(snapshot.behind) > 0) parts.push(`↓${count(snapshot.behind)}`);
  return parts.join(' ');
}

function upstreamLine(snapshot) {
  const upstream = text(snapshot.upstream);
  if (!upstream) return T.noUpstream;
  const ahead = count(snapshot.ahead);
  const behind = count(snapshot.behind);
  const where = ahead === 0 && behind === 0 ? T.upToDate : T.aheadBehind({ ahead, behind });
  return T.upstreamLine({ upstream, where });
}

/**
 * Beschriftung des Knopfs #status-git.
 * @returns {{ text: string, icon: 'branch' | null, mark: 'error' | 'warn' | null, value: string, title: string, hidden: boolean,
 *             state: 'ok' | 'warn' | 'error', clickable: boolean, name: string, count: number, arrows: string }} icon: Branch-Symbol vor allem (ok, error);
 *          mark: Name des Symbols aus ICONS für Fehler (error) und zu altes git (warn), sonst null; text: value ohne die Symbole;
 *          name: nur der Name (Branch, Hash, „(kein Branch)“; bei too-old und error gleich value, verborgen ''), count: Zahl der
 *          nicht committeten Dateien (0 = keine Anzeige), arrows: „↑a ↓b“ oder '' – value und text bleiben der ganze Text
 */
export function gitLabel(snapshot) {
  const hidden = {
    text: '', icon: null, mark: null, value: '', title: '', hidden: true, state: 'ok', clickable: false, name: '', count: 0, arrows: '',
  };
  if (!snapshot || typeof snapshot !== 'object') return hidden;
  const hint = text(snapshot.hint);
  if (snapshot.state === 'too-old') {
    const value = hint ?? T.tooOld;
    return {
      text: value, icon: null, mark: 'warn', value, title: value, hidden: false, state: 'warn',
      clickable: false, name: value, count: 0, arrows: '',
    };
  }
  if (snapshot.state === 'error') {
    return {
      text: GIT_ERROR_TEXT, icon: BRANCH_ICON, mark: 'error', value: GIT_ERROR_TEXT,
      title: hint ?? T.errorHint, hidden: false, state: 'error', clickable: false,
      name: GIT_ERROR_TEXT, count: 0, arrows: '',
    };
  }
  if (snapshot.state !== 'ok') return hidden; // off, no-repo, no-git, unbekannt
  const total = totalOf(snapshot);
  const name = refName(snapshot);
  let value = name;
  if (total > 0) value += ` · ${total}`;
  const arrows = aheadBehind(snapshot);
  if (arrows) value += ` ${arrows}`;
  const branch = text(snapshot.branch);
  const head = text(snapshot.head);
  const lines = [
    branch ? T.branchLine({ branch }) : head ? T.detachedLine({ head }) : T.noCommit,
    total === 0 ? T.emptyShort : fileCount(total),
    upstreamLine(snapshot),
    T.clickHint,
  ];
  return { text: value, icon: BRANCH_ICON, mark: null, value, title: lines.join('\n'), hidden: false, state: 'ok', clickable: true,
    name, count: total, arrows,
  };
}

/** Kopf der Liste ohne Symbol: „main · origin/main ↑1 ↓2“ (Upstream nur, wenn es einen gibt; davor das Branch-Symbol). */
function listTitle(snapshot) {
  let title = refName(snapshot);
  const upstream = text(snapshot.upstream);
  if (upstream) {
    const arrows = aheadBehind(snapshot);
    title += ` · ${upstream}${arrows ? ` ${arrows}` : ''}`;
  }
  return title;
}

function rowOf(change) {
  const path = typeof change.path === 'string' ? change.path : '';
  const relPath = text(change.relPath) ?? path;
  const kind = typeof change.kind === 'string' ? change.kind : '';
  const folder = isFolder(path);
  const view = kindSymbol(kind);
  const origPath = text(change.origPath);
  let kindLabel = view.label;
  if (folder) kindLabel = T.untrackedFolder;
  else if ((kind === 'renamed' || kind === 'copied') && origPath) kindLabel = T.renamedFrom({ kind: view.label, from: origPath });
  const agents = Array.isArray(change.agents) ? change.agents.filter(name => typeof name === 'string' && name !== '') : [];
  const who = agents.length > 0 ? agents.join(', ') : UNASSIGNED;
  const staged = change.staged === true ? (change.unstaged === true ? T.partlyStaged : T.staged) : '';
  const title = [kindLabel, staged, who].filter(part => part !== '').join(' · ');
  return {
    path, relPath, kind, icon: view.icon, kindLabel, who, unassigned: agents.length === 0, staged,
    canDiff: !folder && kind !== 'untracked', canOpen: !folder && kind !== 'deleted', folder,
    title: `${path}\n${title}`,
  };
}

/**
 * Inhalt der Liste #git-panel.
 * @returns {{ title: string, heading: string, rows: object[], more: string, commits: { hash: string, subject: string }[],
 *             hint: string, empty: string }} title: Kopf ohne Branch-Symbol (git-status.js setzt es davor)
 *          rows: [{ path, relPath, kind, icon, kindLabel, who, unassigned, staged, canDiff, canOpen, folder, title }]
 */
export function gitRows(snapshot) {
  const snap = snapshot && typeof snapshot === 'object' ? snapshot : {};
  const changes = Array.isArray(snap.changed) ? snap.changed.filter(change => change && typeof change === 'object') : [];
  const rows = changes.map(rowOf).filter(row => row.path !== '');
  rows.sort((a, b) => {
    const x = a.relPath.toLowerCase();
    const y = b.relPath.toLowerCase();
    return x < y ? -1 : x > y ? 1 : 0;
  });
  const total = totalOf(snap);
  const rest = total - changes.length;
  const commits = (Array.isArray(snap.commits) ? snap.commits : [])
    .filter(commit => commit && typeof commit.hash === 'string' && commit.hash !== '' && typeof commit.subject === 'string')
    .map(commit => ({ hash: commit.hash, subject: commit.subject }));
  return {
    title: listTitle(snap),
    heading: fileCount(total),
    rows,
    more: rest > 0 ? T.more({ n: rest }) : '',
    commits,
    hint: rows.some(row => row.unassigned) ? UNASSIGNED_HINT : '',
    empty: total === 0 && rows.length === 0 ? EMPTY : '',
  };
}
