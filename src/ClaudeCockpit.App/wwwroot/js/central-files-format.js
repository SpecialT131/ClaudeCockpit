// central-files-format.js – reine Regeln des Bereichs „Dateien“ der Zentrale
// Zweck: alles am Bereich „Dateien“, was ohne DOM geht: Ordner der Auswahl, Zustand des Reiters, Symbole und Wörter, Inhalt
//        der Liste (Gruppen, Zeilen, Namen für Bildschirmleser), Statuszeile und was die Vorschau für eine Zeile oder einen
//        Datei-Link zeigt. central-files.js zeichnet daraus den Bereich; JsTests prüfen die Regeln (CentralFilesTests).
// Stand: 2026-12-22

import { fileKind, pathKey } from './file-kinds.js';
import { markRanges, searchStatus } from './folder-search.js';
import { gitRows, kindSymbol } from './git-format.js';
import { folderKey, folderName } from './central-format.js';
import { centralFilesTexts as T } from './texts/central-files.js';
import { centralListTexts } from './texts/central-list.js';
import { centralDetailTexts } from './texts/central-detail.js';
import { filesTexts } from './texts/files.js';
import { agentDetailTexts } from './texts/agent-detail.js';
import { previewTexts } from './texts/preview.js';

/** Tipp-Pause der Suche. */
export const FILES_SEARCH_DELAY_MS = 250;
/** Ruhe nach Pfeiltasten, bevor die Vorschau die gewählte Datei zeigt (6.5, wie central-select). */
export const FILES_PREVIEW_DELAY_MS = 200;
/** Längster Takt der Liste und der Zahl „durchsucht“ während einer Suche. */
export const FILES_DRAW_MS = 250;
/** Zusatz der Statuszeile, solange der Host die Suche ruhen lässt. */
export const FILES_PAUSED = T.paused;
/** Gründe des gesperrten Reiters (6.1, 9). */
export const FILES_TAB_REASONS = Object.freeze({ none: T.tabReasons.none, unknown: centralListTexts.list.unknownFolder });

/** Symbole des Bereichs. */
export const FILES_ICONS = Object.freeze({
  folder: '\uE8B7', doc: '\uE8A5', text: '\uE7C3', program: '\uE943', search: '\uE721', close: '\uE711', error: '\uEA39',
  info: '\uE946', explorer: '\uE838', edit: '\uE8E5', copy: '\uE8C8', check: '\uE73E', warn: '\uE7BA', added: '\uE710',
});

/** git-Marke je Art (4.7); die Farbe setzt central.css über wb-g--‹cls›. */
export const GIT_GLYPHS = Object.freeze({
  modified: Object.freeze({ icon: '\uE70F', cls: 'modified' }),
  added: Object.freeze({ icon: '\uE710', cls: 'added' }),
  untracked: Object.freeze({ icon: '\uE9CE', cls: 'untracked' }),
  deleted: Object.freeze({ icon: '\uE74D', cls: 'deleted' }),
  renamed: Object.freeze({ icon: '\uE8AC', cls: 'renamed' }),
  copied: Object.freeze({ icon: '\uE8C8', cls: 'copied' }),
  typechange: Object.freeze({ icon: '\uE8AB', cls: 'typechange' }),
  conflict: Object.freeze({ icon: '\uE7BA', cls: 'conflict' }),
});
const OTHER_GLYPH = Object.freeze({ icon: '\uE70F', cls: 'other' });

/** Texte des Bereichs. */
export const FILES_TEXTS = Object.freeze({
  noneTitle: T.texts.noneTitle,
  noneText: T.texts.noneText,
  unknownTitle: centralListTexts.list.unknownFolder,
  unknownText: T.texts.unknownText,
  missingTitle: centralListTexts.list.folderMissing,
  missingText: T.texts.missingText,
  hide: centralDetailTexts.actions.hide,
  hideOpen: centralDetailTexts.actions.hideOpen,
  reveal: agentDetailTexts.workfiles.revealInExplorer,
  placeholder: T.texts.placeholder,
  searchName: filesTexts.mode.folderLabel,
  shortcut: T.texts.shortcut,
  clear: centralListTexts.list.clearSearch,
  clearTitle: T.texts.clearTitle,
  hint: T.texts.hint,
  noChanges: filesTexts.git.empty,
  loading: agentDetailTexts.view.loading,
  noFile: T.texts.noFile,
  noFileText: T.texts.noFileText, // stimmt nebeneinander und untereinander
  noFileSearch: T.texts.noFileSearch,
  program: T.texts.program,
  programText: T.texts.programText,
  edit: agentDetailTexts.openInEditor,
  folderText: T.texts.folderText,
  preview: previewTexts.pane.previewText,
});

const GROUP_NAMES = Object.freeze({ git: T.groupGit, names: filesTexts.folder.groupNames, content: filesTexts.folder.groupContent });

const isText = value => typeof value === 'string' && value !== '';
const isFolderPath = path => /[\\/]$/.test(typeof path === 'string' ? path : '');

/** Ordner der Auswahl links (6.1): Projekt, Sitzung mit Ordner; „Alle Projekte“, „Nebeneinander“ → none. */
export function filesTarget(key, { sessions = [], projects = [], remembered = null } = {}) {
  if (key === 'unknown') return { kind: 'unknown' };
  const list = Array.isArray(projects) ? projects : [];
  const rememberedFor = k => (remembered && remembered.key === k ? remembered : null);
  if (typeof key === 'string' && key.startsWith('p:')) {
    const project = list.find(p => p && p.key === key) ?? (rememberedFor(key) ? rememberedFor(key).project : null);
    if (!project) return { kind: 'none' };
    if (!isText(project.cwd) || folderKey(project.cwd) === null) return { kind: 'unknown' };
    return { kind: 'folder', folder: project.cwd, folderKey: folderKey(project.cwd), name: isText(project.name) ? project.name : folderName(project.cwd),
      branch: isText(project.branch) ? project.branch : null, exists: project.exists !== false,
      hidden: project.hidden === true, open: project.open === true };
  }
  if (typeof key === 'string' && key.startsWith('s:')) {
    const rows = Array.isArray(sessions) ? sessions : [];
    const row = rows.find(s => s && `s:${s.sessionId}` === key) ?? (rememberedFor(key) ? rememberedFor(key).row : null);
    if (!row) return { kind: 'none' };
    const fk = folderKey(row.cwd);
    if (fk === null) return { kind: 'unknown' };
    const project = list.find(p => p && p.key === `p:${fk}`) ?? null;
    return { kind: 'folder', folder: row.cwd, folderKey: fk, name: project && isText(project.name) ? project.name : folderName(row.cwd),
      branch: project && isText(project.branch) ? project.branch : null, exists: !project || project.exists !== false,
      hidden: !!project && project.hidden === true, open: !!project && project.open === true };
  }
  return { kind: 'none' };
}

/** Reiter „Dateien“ (6.1): gesperrt nur, solange er nicht der gezeigte Bereich ist und kein Ordner gewählt ist. */
export function filesTabState(area, target) {
  if (area === 'files' || (target && target.kind === 'folder')) return { disabled: false, reason: null };
  return { disabled: true, reason: target && target.kind === 'unknown' ? FILES_TAB_REASONS.unknown : FILES_TAB_REASONS.none };
}

/** Symbol der Art einer Datei (4.7): Doku, Text/Daten/ohne Endung, Programmdatei; Ordner. */
export function fileTypeIcon(path) {
  if (isFolderPath(path)) return FILES_ICONS.folder;
  const kind = fileKind(path);
  if (kind === 'doc') return FILES_ICONS.doc;
  if (kind === 'program') return FILES_ICONS.program;
  return FILES_ICONS.text;
}

/** git-Marke einer Art (4.7); unbekannte Art: Stift in der zweiten Textfarbe. */
export function gitGlyph(kind) {
  return typeof kind === 'string' && Object.prototype.hasOwnProperty.call(GIT_GLYPHS, kind) ? GIT_GLYPHS[kind] : OTHER_GLYPH;
}

/** Name und Ordner eines relativen Pfads (ein Ordner mit Trenner am Ende: sein Name). */
export function splitRelPath(relPath) {
  const text = (typeof relPath === 'string' ? relPath : '').replace(/[\\/]+$/, '');
  const cut = Math.max(text.lastIndexOf('\\'), text.lastIndexOf('/'));
  return { name: text.slice(cut + 1), dir: cut > 0 ? text.slice(0, cut) : '' };
}

/** Name einer Zeile für Bildschirmleser (6.2): „‹Datei›, in ‹Ordner›, …“. */
function rowLabel(name, dir, extras) {
  const parts = [name];
  if (dir !== '') parts.push(T.rows.inDir({ dir }));
  for (const extra of extras) if (isText(extra)) parts.push(extra);
  return parts.join(', ');
}

/** Teile eines Namens mit dem Suchtext als Treffer (erste Stelle, ohne Groß/Klein). */
function nameParts(name, query) {
  if (!isText(query)) return [{ text: name, mark: false }];
  return markRanges(name, name.toLowerCase().indexOf(query.toLowerCase()), query.length);
}

function gitInfo(kind, kindLabel, staged) {
  const glyph = gitGlyph(kind);
  return { kind, icon: glyph.icon, cls: glyph.cls, word: kindSymbol(kind).label, title: isText(kindLabel) ? kindLabel : kindSymbol(kind).label,
    staged: isText(staged) ? staged : '' };
}

/** Art je Pfad (pathKey) aus der Nachricht git; nicht ok → leer. */
export function gitKinds(git) {
  const map = new Map();
  if (!git || git.state !== 'ok' || !Array.isArray(git.changed)) return map;
  for (const change of git.changed) if (change && isText(change.path)) map.set(pathKey(change.path), typeof change.kind === 'string' ? change.kind : '');
  return map;
}

const hitNote = n => (n > 20 ? T.rows.hitsOver : filesTexts.folder.hits({ count: n }));

/**
 * Inhalt der Liste (6.2, 6.4). Ohne Suchtext: „Nicht committet (n)“ aus gitRows (F6 a), „… und n weitere“, sonst der Satz
 * „Keine nicht committeten Dateien.“ bzw. ohne Repository „Gib oben einen Suchtext ein.“; vor der ersten Lesung „Lade …“.
 * Mit Suchtext: „Dateinamen (n)“ und „Im Inhalt (n)“ mit den Treffern als Ebene 2. Je Gruppe name und count und rest (nicht gezeigte Zeilen von „Nicht committet“).
 */
export function filesListView({ query = '', search = null, git = null, loading = false } = {}) {
  const kinds = gitKinds(git);
  if (!isText(query)) {
    if (loading || !git) return { groups: [], note: FILES_TEXTS.loading, busy: true };
    if (git.state !== 'ok') return { groups: [], note: FILES_TEXTS.hint, busy: false };
    const view = gitRows(git);
    const shown = Array.isArray(git.changed) ? git.changed.filter(c => c && typeof c === 'object').length : 0;
    const total = Math.max(Number.isFinite(git.changedTotal) && git.changedTotal > 0 ? Math.floor(git.changedTotal) : 0, shown);
    const rows = view.rows.map(r => {
      const { name, dir } = splitRelPath(r.relPath);
      const info = gitInfo(r.kind, r.kindLabel, r.staged);
      if (r.folder) info.word = r.kindLabel;
      return { key: `g:${pathKey(r.path)}`, group: 'git', level: 1, path: r.path, relPath: r.relPath, name, dir, nameParts: [{ text: name, mark: false }],
        icon: fileTypeIcon(r.path), git: info, showWord: true, note: info.staged, canOpen: r.canOpen, canDiff: r.canDiff, folder: r.folder, line: 1,
        label: rowLabel(name, dir, [info.word, info.staged]) };
    });
    if (rows.length === 0) return { groups: [], note: FILES_TEXTS.noChanges, busy: false };
    return { groups: [{ id: 'git', name: GROUP_NAMES.git, count: total, title: `${GROUP_NAMES.git} (${total})`, rows, more: view.more,
      rest: Math.max(0, total - shown) }], note: '', busy: false };
  }
  const state = search && typeof search === 'object' ? search : { names: [], content: [], done: false };
  const fileRow = (group, item) => {
    const { name, dir } = splitRelPath(item.relPath);
    const kind = kinds.get(pathKey(item.path));
    const info = kind !== undefined ? gitInfo(kind, kindSymbol(kind).label, '') : null;
    const extras = [info ? info.word : ''];
    if (group === 'content') extras.push(hitNote(item.hitCount));
    return { key: `${group === 'names' ? 'n' : 'c'}:${pathKey(item.path)}`, group, level: 1, path: item.path, relPath: item.relPath, name, dir,
      nameParts: nameParts(name, query), icon: fileTypeIcon(item.path), git: info, showWord: false,
      note: group === 'content' ? hitNote(item.hitCount) : '', canOpen: true, canDiff: false, folder: false,
      line: group === 'content' && item.hits.length > 0 ? item.hits[0].line : 1, label: rowLabel(name, dir, extras) };
  };
  const names = (Array.isArray(state.names) ? state.names : []).map(item => fileRow('names', item));
  const content = [];
  for (const item of Array.isArray(state.content) ? state.content : []) {
    const file = fileRow('content', item);
    file.hits = item.hits.map(hit => {
      const snippet = typeof hit.snippet === 'string' ? hit.snippet : '';
      return { key: `h:${pathKey(item.path)}|${hit.line}`, group: 'hit', level: 2, path: item.path, relPath: item.relPath, parent: file.key,
        line: hit.line, parts: markRanges(snippet, hit.matchStart, hit.matchLength), canOpen: true, canDiff: false, folder: false,
        label: T.rows.hitLabel({ line: hit.line, snippet: snippet.trim() }) };
    });
    content.push(file);
  }
  const groups = [];
  if (names.length > 0) {
    groups.push({ id: 'names', name: GROUP_NAMES.names, count: names.length, title: `${GROUP_NAMES.names} (${names.length})`, rows: names, more: '', rest: 0 });
  }
  if (content.length > 0) {
    groups.push({ id: 'content', name: GROUP_NAMES.content, count: content.length, title: `${GROUP_NAMES.content} (${content.length})`, rows: content,
      more: '', rest: 0 });
  }
  // Keine Treffer und Fehler stehen auch in der Liste: derselbe Satz wie die Statuszeile, für Bildschirmleser
  // verborgen (echo), der Fehler mit Symbol in --wb-error (noteKind).
  const status = searchStatus({ ...state, query });
  if (status.kind === 'error') return { groups, note: status.text, noteKind: 'error', echo: true, busy: false };
  if (status.kind === 'none') return { groups, note: status.text, noteKind: 'info', echo: true, busy: false };
  return { groups, note: '', busy: !state.done && names.length === 0 && content.length === 0 };
}

/**
 * Name einer Zeile in ihrer Gruppe: Die erste Zeile einer Gruppe beginnt mit dem Gruppenkopf („Im Inhalt, 3: …“), die
 * letzte von „Nicht committet“ endet mit „und ‹n› weitere nicht gezeigt“, wenn es sie gibt. Gruppenköpfe sind presentation.
 */
export function groupedLabel(row, { group = null, first = false, last = false } = {}) {
  let label = row && typeof row.label === 'string' ? row.label : '';
  if (group && first) label = T.rows.groupHead({ name: group.name, count: group.count, label });
  if (group && last && Number.isInteger(group.rest) && group.rest > 0) label = T.rows.restNote({ label, rest: group.rest });
  return label;
}

/** Statuszeile (6.4): Texte aus searchStatus, dahinter FILES_PAUSED; final = Satz für das Ende (role status). */
export function filesStatus({ query = '', search = null, paused = false } = {}) {
  const line = searchStatus(isText(query) && search ? search : { query: '' });
  const text = paused && line.kind === 'running' ? `${line.text}${FILES_PAUSED}` : line.text;
  return { kind: line.kind, text, final: line.kind === 'done' || line.kind === 'none' ? line.text : null };
}

/** Zeile im Editor: Treffer seine Zeile, Inhaltsdatei die erste Trefferzeile, sonst 1. */
export function openLineOf(row) {
  return row && Number.isInteger(row.line) && row.line >= 1 ? row.line : 1;
}

/**
 * Was die Vorschau für eine Zeile zeigt (6.3): Reiter (Doku, Text; Programmdatei nur als „Änderungen gegen HEAD“, wenn git
 * sie als geändert kennt; gelöscht als „Änderungen“) oder eine Karte ohne Lesen (Programmdatei, Ordner). Text aus einem
 * Inhaltstreffer: Zeile markiert und der Suchtext passiv markiert.
 */
export function previewPlan(row, { query = '', gitKind = null } = {}) {
  if (!row || !isText(row.path)) return null;
  if (row.folder || isFolderPath(row.path)) return { kind: 'folder' };
  const kind = fileKind(row.path);
  const changed = typeof gitKind === 'string' && gitKind !== '' && gitKind !== 'untracked';
  // Gelöscht: nur „Änderungen“, der Inhalt wird nie gelesen (kind „program“ heißt in preview-pane.js genau das).
  // Gelöscht: kein „Im Editor öffnen“ in der Vorschau.
  if (gitKind === 'deleted') {
    return { kind: 'tab', request: { path: row.path, kind: 'program', view: 'changes', diffSource: 'head', canOpen: false } };
  }
  if (kind === 'program') return changed ? { kind: 'tab', request: { path: row.path, kind: 'program', view: 'changes', diffSource: 'head' } } : { kind: 'program' };
  const fromHit = row.group === 'content' || row.group === 'hit';
  const request = { path: row.path, view: 'preview', diffSource: 'head' };
  if (kind === 'doc') {
    if (fromHit && isText(query)) request.query = query;
  } else if (fromHit) {
    request.line = openLineOf(row);
    if (isText(query)) request.highlight = query;
  }
  return { kind: 'tab', request };
}

/**
 * Datei-Link aus der Markdown-Vorschau: dieselbe Regel wie eine Zeile (Programmdatei ohne Änderung → Karte), dazu
 * die Sprungmarke einer Doku. request = { path, anchor }.
 */
export function linkPlan(request, { gitKind = null } = {}) {
  if (!request || !isText(request.path)) return null;
  const plan = previewPlan({ path: request.path, group: 'link', line: 1 }, { gitKind });
  if (plan && plan.kind === 'tab' && isText(request.anchor) && fileKind(request.path) === 'doc') plan.request.anchor = request.anchor;
  return plan;
}
