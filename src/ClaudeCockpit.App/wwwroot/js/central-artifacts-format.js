// central-artifacts-format.js – reine Regeln des Bereichs „Artefakte“ der Zentrale
// Zweck: alles am Bereich „Artefakte“, was ohne DOM geht: die Übersicht central-artifacts (HostMessages.CentralArtifacts) prüfen und
//        aufbereiten, den Umfang aus der Auswahl links bestimmen, Bezüge nach Umfang und Zeitraum wählen, suchen, sortieren, die Zahl am Reiter, Zeiten, Namen und Inhalte der Zeilen, leere Zustände und die Quellenzeile.
//        central-artifacts.js und central-artifacts-view.js bauen daraus den Bereich; JsTests prüfen die Regeln
//        (CentralArtifactsFormatTests).
// Stand: 2026-12-08

import { dayLabel, folderKey, folderName, inPeriod, longWhenText, normalizeFrame, rowTime, rowTimeKind, sessionTitle, whenText } from './central-format.js';
import { CHANGE_TEXT, KIND_TEXT, artifactShortId, filterRows, nameKey } from './artifact-format.js';
import { PROJECT_SORTS } from './artifact-project-prefs.js';
import { toMs } from './usage-format.js';
import { artifactsTexts } from './texts/artifacts.js';
import { centralListTexts } from './texts/central-list.js';
import { centralArtifactsTexts as T } from './texts/central-artifacts.js';

/** Symbole des Bereichs. */
export const ARTIFACT_ICONS = Object.freeze({
  area: '\uE8A1', page: '\uE7C3', markdown: '\uE8A5', doc: '\uE70B', typed: '\uE8A1', unknown: '\uE8A1',
  created: '\uE710', updated: '\uE70F', deleted: '\uE74D', read: '\uE890', opened: '\uE8A7', linked: '\uE71B', mentioned: '\uE71B',
  browser: '\uE8A7', copy: '\uE8C8', session: '\uE8BD', show: '\uE8A1', cockpit: '\uE7C4', archive: '\uE8F1', talks: '\uE721', refresh: '\uE72C',
  all: '\uE8A9', folder: '\uE8B7', side: '\uF57C', attached: '\uE71B', search: '\uE721', close: '\uE711', expanded: '\uE70D',
  collapsed: '\uE76C', more: '\uE712', warn: '\uE7BA', info: '\uE946', check: '\uE73E',
});

/** Feste Texte des Bereichs; die Wörter stehen in texts/central-artifacts.*.js, Sätze aus artifacts und centralList kommen von dort. */
export const ARTIFACTS_TEXTS = Object.freeze({
  title: artifactsTexts.list.tabLabel,
  allProjects: centralListTexts.list.allProjects,
  sessionChip: title => T.main.sessionChip({ title }),
  sideChip: n => T.main.sideChip({ n }),
  unknownFolder: centralListTexts.list.unknownFolder,
  unknownSession: T.main.unknownSession,
  shortSession: id => T.main.shortSession({ id }),
  source: T.main.source,
  sourceNoArchive: T.main.sourceNoArchive,
  readingName: T.main.readingName,
  barTitle: T.main.barTitle,
  barText: T.main.barText,
  searchPlaceholder: T.main.searchPlaceholder,
  searchLabel: artifactsTexts.list.searchLabel,
  clearSearch: centralListTexts.list.clearSearch,
  sortLabel: artifactsTexts.list.sortLabel,
  deletedSwitch: T.main.deletedSwitch,
  deletedSwitchName: n => T.main.deletedSwitchName({ n }),
  created: T.main.created,
  firstKnown: T.main.firstKnown,
  firstKnownTitle: T.main.firstKnownTitle,
  refs: n => T.main.refs({ n }),
  deletedMark: artifactsTexts.format.changes.deleted,
  agent: artifactsTexts.format.whoAgent,
  version: n => artifactsTexts.format.version({ n }),
  moreRefs: n => T.main.moreRefs({ n }),
  fewerRefs: T.main.fewerRefs,
  moreArtifacts: n => T.main.moreArtifacts({ n }),
  elsewhereSession: n => T.main.elsewhereSession({ n }),
  elsewhereSide: n => T.main.elsewhereSide({ n }),
  subfolders: n => T.main.subfolders({ n }),
  wholeProject: T.main.wholeProject,
  allProjectsShow: T.main.allProjectsShow,
  loading: T.main.loading,
  nothingTitle: T.main.nothingTitle,
  nothingText: T.main.nothingText,
  gone: T.main.gone,
  detailName: title => T.main.detailName({ title }),
  sessionNamed: text => T.main.sessionNamed({ text }),
  sessionQuoted: text => T.main.sessionQuoted({ text }),
  projectNamed: name => centralListTexts.list.project({ name }),
  menuLabel: T.main.menuLabel,
});

/** Feste Texte der leeren Zustände (4.12). */
const EMPTY = Object.freeze({
  noneTitle: T.empty.noneTitle,
  noneText: T.empty.noneText,
  attachedTitle: T.empty.attachedTitle,
  attachedText: T.empty.attachedText,
  readingTitle: T.empty.readingTitle,
  readingText: T.empty.readingText,
  folderTitle: T.empty.folderTitle,
  folderText: name => T.empty.folderText({ name }),
  sessionTitle: T.empty.sessionTitle,
  sideTitle: T.empty.sideTitle,
  periodTitle: T.empty.periodTitle,
  periodAction: centralListTexts.list.periodAll,
  deletedTitle: T.empty.deletedTitle,
  searchTitle: needle => T.empty.searchTitle({ needle }),
});

const KINDS = Object.freeze(['page', 'markdown', 'doc', 'typed']);
const SHORT_SESSION = 8; // Kurzkennung einer Sitzung ohne Titel

const own = (object, key) => Object.prototype.hasOwnProperty.call(object, key);
const isText = value => typeof value === 'string' && value !== '';
const list = value => (Array.isArray(value) ? value : []);
const lowerId = value => (isText(value) ? value.toLowerCase() : '');

// ---------- Übersicht ----------

function normalizeRef(raw, index) {
  const change = isText(raw.change) && own(CHANGE_TEXT, raw.change) ? raw.change : 'updated';
  return {
    index,
    at: isText(raw.at) ? raw.at : null,
    ms: toMs(raw.at),
    change,
    cwd: isText(raw.cwd) ? raw.cwd : null,
    session: isText(raw.session) ? raw.session : null,
    agent: raw.agent === true,
    version: Number.isInteger(raw.version) ? raw.version : null,
  };
}

function normalizeEntry(raw) {
  const loaded = list(raw.refs).filter(r => r && typeof r === 'object').map((r, i) => ({ r, i, ms: toMs(r.at) }));
  // Neueste zuerst (der Host liefert sie so; hier stabil nachgezogen, ohne Zeit zuletzt).
  loaded.sort((a, b) => (a.ms === b.ms ? a.i - b.i : a.ms === null ? 1 : b.ms === null ? -1 : b.ms - a.ms));
  const refs = loaded.map((x, index) => normalizeRef(x.r, index));
  const times = refs.map(r => r.ms).filter(ms => ms !== null);
  const first = toMs(raw.first);
  const last = toMs(raw.last);
  const title = isText(raw.title) ? raw.title : null;
  const url = isText(raw.url) ? raw.url : '';
  return {
    key: raw.key,
    url,
    title,
    name: title ?? artifactShortId(url, raw.key),
    kind: KINDS.includes(raw.kind) ? raw.kind : null,
    typeTitle: isText(raw.typeTitle) ? raw.typeTitle : null,
    version: Number.isInteger(raw.version) ? raw.version : null,
    deleted: raw.deleted === true,
    firstMs: first ?? (times.length > 0 ? Math.min(...times) : null),
    lastMs: last ?? (times.length > 0 ? Math.max(...times) : null),
    refCount: Number.isInteger(raw.refCount) && raw.refCount >= refs.length ? raw.refCount : refs.length,
    aliases: list(raw.aliases).filter(isText),
    refs,
  };
}

/** Übersicht des Hosts geprüft und aufbereitet (Vertrag im Kopf). */
export function normalizeArtifacts(message) {
  const m = message && typeof message === 'object' ? message : {};
  const sessions = new Map();
  for (const s of list(m.sessions)) {
    if (!s || typeof s !== 'object' || !isText(s.id) || sessions.has(s.id)) continue;
    sessions.set(s.id, { id: s.id, title: isText(s.title) && s.title.trim() !== '' ? s.title : null, cwd: isText(s.cwd) ? s.cwd : null });
  }
  const entries = [];
  const byKey = new Map();
  for (const raw of list(m.entries)) {
    if (!raw || typeof raw !== 'object' || !isText(raw.key) || byKey.has(raw.key)) continue;
    const entry = normalizeEntry(raw);
    entries.push(entry);
    byKey.set(entry.key, entry);
  }
  for (const entry of entries) for (const alias of entry.aliases) if (!byKey.has(alias)) byKey.set(alias, entry);
  return { entries, sessions, byKey, failed: m.failed === true, truncated: m.truncated === true };
}

// ---------- Umfang (4.2) ----------

const scopeOf = (kind, fields = {}) => {
  const folders = list(fields.folders);
  const sessionIds = list(fields.sessionIds);
  return { kind, folders, sessionIds, name: fields.name ?? null, path: fields.path ?? null, title: fields.title ?? null,
    count: kind === 'session' || kind === 'side' || kind === 'attached' ? sessionIds.length : folders.length };
};

const projectNameOf = (fk, projects, fallbackPath) => {
  const project = projects.find(p => p.key === `p:${fk}`) ?? null;
  return project && isText(project.name) ? project.name : folderName(fallbackPath);
};

/** Umfang der Auswahl links (Vertrag im Kopf). */
export function artifactsScope(key, { sessions = [], projects = [], frame = null, remembered = null } = {}) {
  const projectList = list(projects).filter(p => p && typeof p === 'object');
  const rows = list(sessions).filter(s => s && typeof s === 'object' && isText(s.sessionId));
  const rememberedFor = k => (remembered && remembered.key === k ? remembered : null);
  if (key === 'side') {
    const ids = [];
    const folders = [];
    for (const id of normalizeFrame(frame).columns) {
      if (id.startsWith('pid:')) continue; // angehängtes Cockpit in einer Spalte: keine Kennung
      if (!ids.includes(id)) ids.push(id);
      const row = rows.find(s => s.sessionId === id);
      const fk = row ? folderKey(row.cwd) : null;
      if (fk !== null && !folders.includes(fk)) folders.push(fk);
    }
    return scopeOf('side', { folders, sessionIds: ids });
  }
  if (typeof key === 'string' && key.startsWith('p:') && key.length > 2) {
    const project = projectList.find(p => p.key === key) ?? (rememberedFor(key) ? rememberedFor(key).project : null);
    const fk = project && folderKey(project.cwd) !== null ? folderKey(project.cwd) : folderKey(key.slice(2));
    if (fk === null) return scopeOf('none');
    const path = project && isText(project.cwd) ? project.cwd : null;
    const name = project && isText(project.name) ? project.name : folderName(path ?? key.slice(2));
    return scopeOf('folder', { folders: [fk], name, path });
  }
  if (typeof key === 'string' && key.startsWith('s:') && key.length > 2) {
    const id = key.slice(2);
    const row = rows.find(s => `s:${s.sessionId}` === key) ?? (rememberedFor(key) ? rememberedFor(key).row : null);
    const fk = row ? folderKey(row.cwd) : null;
    if (id.startsWith('pid:')) {
      // Angehängtes Cockpit: keine Kennung, also keine Artefakte; Titel und Projekt nur für die Chips des Kopfs.
      return scopeOf('attached', { name: fk !== null ? projectNameOf(fk, projectList, row.cwd) : null, path: fk !== null ? row.cwd : null,
        title: row ? sessionTitle(row) : null });
    }
    return scopeOf('session', { sessionIds: [id], folders: fk !== null ? [fk] : [], name: fk !== null ? projectNameOf(fk, projectList, row.cwd) : null,
      path: fk !== null ? row.cwd : null, title: row ? sessionTitle(row) : null });
  }
  if (key === 'all' || key === null || key === undefined) return scopeOf('all');
  return scopeOf('none'); // „Ordner unbekannt“ und Unbekanntes
}

/** Ordnerschlüssel eines Bezugs: sein cwd, sonst der Ordner seiner Sitzung; ohne beides null. */
function refFolder(ref, sessions) {
  const fk = folderKey(ref.cwd);
  if (fk !== null) return fk;
  const session = ref.session && sessions instanceof Map ? sessions.get(ref.session) ?? null : null;
  return session ? folderKey(session.cwd) : null;
}

/** Bezüge im Umfang und Zeitraum, Zahlen der Ordner- und Unterordner-Zeile (Vertrag im Kopf). */
export function scopeArtifacts(state, scope, { period = 'all', now = Date.now(), tz } = {}) {
  const out = { items: [], deleted: 0, subfolders: 0, elsewhere: 0, anyTime: 0 };
  if (!state || !Array.isArray(state.entries)) return out;
  const kind = scope && typeof scope === 'object' ? scope.kind : 'all';
  if (kind !== 'all' && kind !== 'folder' && kind !== 'session' && kind !== 'side') return out;
  const folders = new Set(list(scope && scope.folders));
  const ids = new Set(list(scope && scope.sessionIds).map(lowerId));
  const prefixes = [...folders].map(fk => (fk.endsWith('\\') ? fk : `${fk}\\`));
  const bySession = kind === 'session' || kind === 'side';
  for (const entry of state.entries) {
    const refs = [];
    let any = false;
    let sub = false;
    let near = false;
    for (const ref of entry.refs) {
      const fk = kind === 'all' && !bySession ? null : refFolder(ref, state.sessions);
      const hit = kind === 'all' || (bySession ? ids.has(lowerId(ref.session)) : fk !== null && folders.has(fk));
      const timely = inPeriod(ref.at, period, now, tz);
      if (hit) {
        any = true;
        if (timely) refs.push(ref);
        continue;
      }
      if (!timely || fk === null) continue;
      if (kind === 'folder' && prefixes.some(prefix => fk.startsWith(prefix))) sub = true;
      if (bySession && folders.has(fk)) near = true;
    }
    if (any) out.anyTime++;
    if (refs.length > 0) {
      const times = refs.map(r => r.ms).filter(ms => ms !== null);
      const first = entry.firstMs ?? (times.length > 0 ? Math.min(...times) : null);
      out.items.push({ entry, refs, latest: refs[0], first });
      if (entry.deleted) out.deleted++;
    } else if (!entry.deleted) {
      if (sub) out.subfolders++;
      if (near) out.elsewhere++;
    }
  }
  return out;
}

// ---------- Suche und Reihenfolge (4.6, 4.7) ----------

/** Teiltext im Namen (filterRows der Schublade); gelöschte nur mit showDeleted. */
export function filterArtifacts(items, query, showDeleted) {
  const visible = list(items).filter(item => item && item.entry && (showDeleted === true || !item.entry.deleted));
  return filterRows(visible.map(item => ({ title: item.entry.name, item })), query).map(row => row.item);
}

const desc = (a, b) => (a === b ? 0 : a === null ? 1 : b === null ? -1 : b - a);
const compareText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);

/** Reihenfolge nach 4.7 (Vertrag im Kopf); die Eingabe bleibt unverändert. */
export function orderArtifacts(items, sort) {
  const mode = PROJECT_SORTS.includes(sort) ? sort : 'recent';
  const rows = list(items).map(item => ({ item, name: nameKey(item.entry.name), latest: item.latest ? item.latest.ms : null, first: item.first ?? null }));
  rows.sort((a, b) => {
    let c = 0;
    if (mode === 'recent') c = desc(a.latest, b.latest);
    else if (mode === 'created') c = desc(a.first, b.first);
    if (c === 0) c = compareText(a.name, b.name);
    if (c === 0 && mode === 'name') c = desc(a.latest, b.latest);
    return c !== 0 ? c : compareText(a.item.entry.key, b.item.entry.key);
  });
  return rows.map(row => row.item);
}

// ---------- Reiter ----------

/** Zahl am Reiter (Vertrag im Kopf). */
export function artifactsTabBadge(state, scope, ctx = {}) {
  if (!state || !Array.isArray(state.entries)) return { count: null, label: ARTIFACTS_TEXTS.title };
  const n = scopeArtifacts(state, scope, ctx).items.filter(item => !item.entry.deleted).length;
  return n > 0 ? { count: n, label: `${ARTIFACTS_TEXTS.title}, ${n}` } : { count: null, label: ARTIFACTS_TEXTS.title };
}

// ---------- Leere Zustände (4.12) ----------

const view = (place, kind, title, { icon = null, text = null, action = null, status = false } = {}) => ({ place, kind, icon, title, text, action, status });

/** Leerer Zustand des Bereichs bzw. der Liste (Vertrag im Kopf) oder null. */
export function artifactsEmptyView({ scope = null, state = null, total = 0, scoped = 0, shown = 0, deleted = 0, anyTime = 0, query = '',
  period = 'all', showDeleted = false, reading = false } = {}) {
  const kind = scope && typeof scope === 'object' ? scope.kind : 'all';
  if (!state) return view('loading', 'loading', ARTIFACTS_TEXTS.loading);
  if (kind === 'attached') {
    return view('wide', 'attached', EMPTY.attachedTitle, { icon: ARTIFACT_ICONS.attached, text: EMPTY.attachedText,
      action: { id: 'all-projects', label: ARTIFACTS_TEXTS.allProjectsShow } });
  }
  if (total === 0 && reading !== true) return view('wide', 'none', EMPTY.noneTitle, { icon: ARTIFACT_ICONS.area, text: EMPTY.noneText });
  if (shown > 0) return null;
  // zuerst die Ursache, die auch ohne Suche gälte – Nachlesen und Umfang (anyTime 0), Zeitraum, nur
  // gelöschte –, erst dann die Suche; „liest nach“ nur, solange es im Umfang zu keiner Zeit ein Artefakt gibt.
  if (anyTime === 0) {
    if (reading === true) return view('list', 'reading', EMPTY.readingTitle, { text: EMPTY.readingText });
    if (kind === 'folder') return view('list', 'folder', EMPTY.folderTitle, { text: isText(scope.name) ? EMPTY.folderText(scope.name) : null });
    if (kind === 'session') return view('list', 'session', EMPTY.sessionTitle);
    if (kind === 'side') return view('list', 'side', EMPTY.sideTitle);
    if (kind === 'none') return view('list', 'unknown', EMPTY.folderTitle);
  }
  const periodView = () => view('list', 'period', EMPTY.periodTitle, { action: { id: 'period-all', label: EMPTY.periodAction }, status: true });
  if (scoped === 0 && period !== 'all') return periodView();
  if (scoped > 0 && deleted >= scoped && showDeleted !== true) {
    return view('list', 'deleted', EMPTY.deletedTitle, { action: { id: 'show-deleted', label: ARTIFACTS_TEXTS.deletedSwitch } });
  }
  const needle = typeof query === 'string' ? query.trim() : '';
  if (needle !== '') return view('list', 'search', EMPTY.searchTitle(needle), { action: { id: 'clear-search', label: ARTIFACTS_TEXTS.clearSearch }, status: true });
  return period !== 'all' ? periodView() : view('list', 'period', EMPTY.periodTitle, { status: true });
}

// ---------- Zeiten, Zeilen, Namen ----------

/** „13:55“, „gestern 17:40“, sonst „Mi 18.11.“ bzw. „Mi 18.11.25“; ungültig ''. */
export function artifactTime(iso, now, tz) {
  const kind = rowTimeKind(iso, now, tz);
  if (kind === '') return '';
  if (kind === 'time') return rowTime(iso, now, tz);
  if (kind === 'yesterday') return whenText(iso, now, tz);
  return dayLabel(toMs(iso), now, tz);
}

function kindText(entry) {
  if (entry.kind === 'typed') return entry.typeTitle;
  return entry.kind !== null && own(KIND_TEXT, entry.kind) ? KIND_TEXT[entry.kind] : null;
}

/** Sitzung eines Bezugs: Titel des Verzeichnisses, sonst die Kurzkennung, ohne Kennung „Sitzung unbekannt“. */
function sessionOf(id, sessions) {
  if (!isText(id)) return { text: ARTIFACTS_TEXTS.unknownSession, quoted: false };
  const s = sessions instanceof Map ? sessions.get(id) ?? null : null;
  if (s && isText(s.title)) return { text: s.title, quoted: true };
  return { text: ARTIFACTS_TEXTS.shortSession(id.slice(0, SHORT_SESSION)), quoted: false };
}

function projectOf(ref, ctx) {
  const fk = refFolder(ref, ctx.sessions);
  if (fk === null) return ARTIFACTS_TEXTS.unknownFolder;
  if (ctx.names instanceof Map && isText(ctx.names.get(fk))) return ctx.names.get(fk);
  const session = ref.session && ctx.sessions instanceof Map ? ctx.sessions.get(ref.session) ?? null : null;
  return folderName(ref.cwd ?? (session ? session.cwd : '')) || ARTIFACTS_TEXTS.unknownFolder;
}

const sessionName = s => (s.quoted ? ARTIFACTS_TEXTS.sessionNamed(s.text) : s.text);
const changeOf = ref => CHANGE_TEXT[ref.change] ?? '';

/** Vorsatz der Zeit nach „Erstellt“: „erstellt“ nur, wenn ein geladener Bezug „neu“ genau die früheste Zeit trägt. */
function firstOf(item) {
  if (item.first === null) return null;
  const known = item.entry.refs.some(r => r.change === 'created' && r.ms === item.first);
  return known ? { prefix: ARTIFACTS_TEXTS.created, title: null } : { prefix: ARTIFACTS_TEXTS.firstKnown, title: ARTIFACTS_TEXTS.firstKnownTitle };
}

/** Was die Zeile eines Artefakts zeigt (Vertrag im Kopf). */
export function artifactRowView(item, ctx = {}) {
  const { entry, latest } = item;
  const kind = kindText(entry);
  const showSession = ctx.showSession !== false; // im Umfang „Sitzung“ nennt der Kopf sie
  const session = sessionOf(latest.session, ctx.sessions);
  const project = ctx.showProject === true ? projectOf(latest, ctx) : null;
  const first = ctx.sort === 'created' ? firstOf(item) : null;
  const time = first
    ? { text: artifactTime(item.first, ctx.now, ctx.tz), prefix: first.prefix, title: first.title }
    : { text: ctx.sort === 'created' ? '' : artifactTime(latest.at, ctx.now, ctx.tz), prefix: null, title: null };
  const change = changeOf(latest);
  const when = whenText(latest.at, ctx.now, ctx.tz);
  // „‹n› Bezüge“: bei „Alle Projekte“ und Zeitraum „Alle“ alle Bezüge des Hosts (refCount), sonst die im Umfang.
  const count = ctx.countAll === true ? Math.max(entry.refCount, item.refs.length) : item.refs.length;
  const parts = [entry.name];
  if (kind) parts.push(kind);
  parts.push(when ? `${change} ${when}` : change);
  // nach „Erstellt“ nennt der Name die gezeigte Zeit, außer der jüngste Bezug ist selbst „neu“ zu dieser Zeit.
  if (first && !(latest.change === 'created' && latest.ms === item.first)) parts.push(`${first.prefix} ${whenText(item.first, ctx.now, ctx.tz)}`);
  if (project !== null) parts.push(ARTIFACTS_TEXTS.projectNamed(project));
  if (showSession) parts.push(sessionName(session));
  if (count > 1) parts.push(ARTIFACTS_TEXTS.refs(count));
  if (entry.deleted) parts.push(ARTIFACTS_TEXTS.deletedMark);
  return {
    key: `a:${entry.key}`,
    icon: entry.kind !== null ? ARTIFACT_ICONS[entry.kind] : ARTIFACT_ICONS.unknown,
    name: entry.name,
    kind,
    change,
    time,
    project,
    session: showSession ? session.text : null,
    quoted: session.quoted,
    refs: count,
    canOpen: item.refs.length > 1,
    deleted: entry.deleted,
    label: parts.filter(part => isText(part)).join(', '),
    title: entry.name,
  };
}

/** Name der Zeile eines Artefakts für Bildschirmleser (10). */
export function artifactRowName(item, ctx = {}) {
  return artifactRowView(item, ctx).label;
}

/** Was die Zeile eines Bezugs zeigt (Vertrag im Kopf). */
export function refRowView(ref, entry, ctx = {}) {
  const showSession = ctx.showSession !== false;
  const session = sessionOf(ref.session, ctx.sessions);
  const project = ctx.showProject === true ? projectOf(ref, ctx) : null;
  const change = changeOf(ref);
  const when = whenText(ref.at, ctx.now, ctx.tz);
  const who = ref.agent ? ARTIFACTS_TEXTS.agent : '';
  const version = ref.version !== null ? ARTIFACTS_TEXTS.version(ref.version) : '';
  const parts = [when ? `${change} ${when}` : change];
  if (showSession) parts.push(sessionName(session));
  if (project !== null) parts.push(ARTIFACTS_TEXTS.projectNamed(project));
  if (who) parts.push(who);
  if (version) parts.push(version);
  return {
    key: `b:${entry.key}:${ref.index}`,
    icon: ARTIFACT_ICONS[ref.change] ?? ARTIFACT_ICONS.updated,
    when: artifactTime(ref.at, ctx.now, ctx.tz),
    change,
    session: showSession ? session.text : null,
    project,
    who,
    version,
    label: parts.filter(part => isText(part)).join(', '),
    title: showSession ? session.text : null,
  };
}

/** Name der Zeile eines Bezugs für Bildschirmleser (10). */
export function refRowName(ref, entry, ctx = {}) {
  return refRowView(ref, entry, ctx).label;
}

// ---------- Quellenzeile (4.5) ----------

/** Quellenzeile; ohne lesbaren Ort des Agenten-Archivs mit dem Zusatz (vor central-archive ohne). */
export function sourceLine(archive) {
  const noArchive = !!archive && typeof archive === 'object' && Number.isFinite(archive.readable) && archive.readable <= 0;
  return noArchive ? `${ARTIFACTS_TEXTS.source} ${ARTIFACTS_TEXTS.sourceNoArchive}` : ARTIFACTS_TEXTS.source;
}

// ---------- Detail, Öffnen, Kontextmenü ----------

/** Feste Texte des Details, der Handlungen und des Menüs. */
export const ARTIFACT_DETAIL_TEXTS = Object.freeze({
  view: T.detail.view,
  browser: artifactsTexts.view.browser,
  copy: artifactsTexts.list.copyLink,
  copied: artifactsTexts.list.copied,
  toSession: T.detail.toSession,
  toSessionTitle: title => T.detail.toSessionTitle({ title }),
  gone: T.detail.gone,
  sessionUnknown: T.detail.sessionUnknown,
  noLink: T.detail.noLink,
  linkCopied: artifactsTexts.list.linkCopied,
  deleted: T.detail.deleted,
  deletedText: (when, session) => T.detail.deletedText({ when, session }),
  projects: n => T.detail.projects({ n }),
  sessions: n => T.detail.sessions({ n }),
  factKind: T.detail.factKind,
  factLink: T.detail.factLink,
  factCreated: T.detail.factCreated,
  factFirstKnown: T.detail.factFirstKnown,
  factChanged: T.detail.factChanged,
  factRefs: T.detail.factRefs,
  refsFact: (n, s, p) => T.detail.refsFact({ n, s, p }),
  // Zahlen, die nur aus den geladenen Bezügen gezählt sind, wenn der Host gekürzt hat.
  refsLoaded: (n, s, p) => T.detail.refsLoaded({ n, s, p }),
  changedNotLoaded: n => T.detail.changedNotLoaded({ n }),
  chipLoaded: (text, n) => T.detail.chipLoaded({ text, n }),
  sessionUnknownAside: T.detail.sessionUnknownAside,
  refsTitle: n => T.detail.refsTitle({ n }),
  inScope: n => T.detail.inScope({ n }),
  outScope: n => T.detail.outScope({ n }),
  caption: T.detail.caption,
  captionIn: T.detail.captionIn,
  captionOut: T.detail.captionOut,
  columns: T.detail.columns,
  allRows: n => T.detail.allRows({ n }),
  fewerRows: T.detail.fewerRows,
  notLoaded: n => T.detail.notLoaded({ n }),
  none: T.detail.none,
  enterHint: T.detail.enterHint,
  copyHint: T.detail.copyHint,
});

/** Höchstens so viele Zeilen zeigt eine Tabelle der Bezüge, dann „Alle ‹n› zeigen“ (4.8). */
const DETAIL_ROWS = 20;

const D = ARTIFACT_DETAIL_TEXTS;
const UNKNOWN_PROJECT = '\u0000'; // Schlüssel für „Ordner unbekannt“ beim Zählen der Projekte

/** Zeile der Liste der Zentrale (central-state) zu einer Kennung, ohne Groß-/Kleinschreibung; sonst null. */
export function bandRowOf(band, id) {
  if (!isText(id)) return null;
  const low = id.toLowerCase();
  return list(band).find(r => r && typeof r === 'object' && isText(r.sessionId) && r.sessionId.toLowerCase() === low) ?? null;
}

/**
 * Ziel von „Zur Sitzung“ (4.8, 4.9): die Sitzung des gewählten Bezugs (selectedRef = Stelle in refs), sonst die des jüngsten Bezugs
 * im Umfang. band = Zeilen aus central-state. → { id (Kennung, wie die Liste sie schreibt), title (Titel in der Liste) | null, known }.
 */
export function artifactTarget(item, selectedRef = null, band = []) {
  const entry = item && item.entry ? item.entry : null;
  if (!entry) return { id: null, title: null, known: false };
  const chosen = selectedRef !== null && selectedRef !== undefined ? entry.refs.find(r => r.index === selectedRef) ?? null : null;
  const ref = chosen ?? item.latest ?? entry.refs[0] ?? null;
  const id = ref && isText(ref.session) ? ref.session : null;
  const row = bandRowOf(band, id);
  return { id: row ? row.sessionId : id, title: row ? sessionTitle(row) : null, known: row !== null };
}

/**
 * Handlungen des Details: ctx = { inApp, sessionKnown, session: { id, title } }. → { buttons, main, mainAct }:
 *   buttons je { act, label, icon, primary, reason (Grund der Sperre oder null), title, message (Nachricht an den Host oder null), sessionId
 *   (nur „Zur Sitzung“) }. Ohne Anzeige „Im Browser öffnen“ (Hauptaktion, außer gelöscht; open-link { uri } mit dem Link des Eintrags, Stufe A),
 *   „Link kopieren“, „Zur Sitzung“. Mit Anzeige zuerst „Anzeigen“ (Hauptaktion außer gelöscht; artifact-view-open { key } – nie der
 *   Link, die Seite schickt nur den Schlüssel), dann „Im Browser öffnen“, „Link kopieren“, „Zur Sitzung“. Gelöscht: alle bis auf „Zur Sitzung“ gesperrt mit Grund, ohne Nachricht.
 *   mainAct = die Hauptaktion ('view' mit, 'browser' ohne Anzeige); main = was Eingabe und Doppelklick tun: 'open' (die Nachricht der
 *   Hauptaktion), sonst 'focus' – der Fokus auf den gesperrten Hauptknopf mit Grund.
 */
export function artifactActions(entry, { inApp = false, sessionKnown = false, session = null } = {}) {
  const e = entry && typeof entry === 'object' ? entry : {};
  const deleted = e.deleted === true;
  const url = isText(e.url) ? e.url : '';
  const openReason = deleted ? D.gone : !inApp && url === '' ? D.noLink : null;
  const copyReason = deleted ? D.gone : url === '' ? D.noLink : null;
  const s = session && typeof session === 'object' ? session : null;
  const sessionReason = sessionKnown === true && s && isText(s.id) ? null : D.sessionUnknown;
  const browser = { act: 'browser', label: D.browser, icon: ARTIFACT_ICONS.browser, primary: !inApp && !deleted, reason: openReason, title: null,
    message: openReason !== null ? null : inApp ? { type: 'artifact-open-browser', fields: { key: e.key } } : { type: 'open-link', fields: { uri: url } } };
  const view = { act: 'view', label: D.view, icon: ARTIFACT_ICONS.show, primary: !deleted, reason: deleted ? D.gone : null, title: null,
    message: deleted ? null : { type: 'artifact-view-open', fields: { key: e.key } } };
  const copy = { act: 'copy', label: D.copy, icon: ARTIFACT_ICONS.copy, primary: false, reason: copyReason, title: null,
    message: copyReason !== null ? null : { type: 'clipboard-write', fields: { text: url } } };
  const toSession = { act: 'to-session', label: D.toSession, icon: ARTIFACT_ICONS.session, primary: false, reason: sessionReason,
    title: sessionReason === null ? D.toSessionTitle(isText(s.title) ? s.title : s.id) : null, message: null,
    sessionId: sessionReason === null ? s.id : null };
  const mainButton = inApp ? view : browser;
  return { buttons: inApp ? [view, browser, copy, toSession] : [browser, copy, toSession], main: mainButton.reason === null ? 'open' : 'focus',
    mainAct: mainButton.act };
}

/** Handlung eines Ergebnisses von artifactActions nach ihrem Namen ('view', 'browser', 'copy', 'to-session') oder null. */
export function actionOf(actions, act) {
  return actions && Array.isArray(actions.buttons) ? actions.buttons.find(b => b.act === act) ?? null : null;
}

/** Eintrag des Kontextmenüs aus einer Handlung (gesperrt mit Grund als title, sonst der Tooltip der Handlung). */
function menuItemOf(b, extra = {}) {
  const item = { id: b.act, label: b.label, disabled: b.reason !== null, ...extra };
  if (b.reason !== null) item.title = b.reason;
  else if (isText(b.title)) item.title = b.title;
  return item;
}

/**
 * Kontextmenü eines Artefakts: mit Anzeige „Anzeigen“ zuerst, mit dem Hinweis „Eingabe“ (die Hauptaktion);
 * „Im Browser öffnen“ – mit „Eingabe“ nur, wenn es die Hauptaktion ist (ohne Anzeige); mit Anzeige ist der Eintrag die ausdrückliche Wahl
 * wie der Knopf –, „Link kopieren“ („Strg+C“), Trenner, „Zur Sitzung“. Gelöscht: Anzeigen, Öffnen und Kopieren gesperrt mit
 * Grund (ohne „Eingabe“). ctx wie artifactActions.
 */
export function artifactMenuItems(entry, ctx = {}) {
  const a = artifactActions(entry, ctx);
  const main = id => (a.main === 'open' && a.mainAct === id ? { hint: D.enterHint, shortcut: 'Enter' } : {});
  const view = actionOf(a, 'view');
  return [...(view ? [menuItemOf(view, main('view'))] : []), menuItemOf(actionOf(a, 'browser'), main('browser')),
    menuItemOf(actionOf(a, 'copy'), { hint: D.copyHint, shortcut: 'Control+C' }), { kind: 'separator' }, menuItemOf(actionOf(a, 'to-session'))];
}

/** Kontextmenü eines Bezugs (4.11): „Zur Sitzung“ („Eingabe“), Trenner, „Im Browser öffnen“, „Link kopieren“ („Strg+C“) seines Artefakts. */
export function refMenuItems(entry, ctx = {}) {
  const acts = artifactActions(entry, ctx);
  return [menuItemOf(actionOf(acts, 'to-session'), { hint: D.enterHint, shortcut: 'Enter' }), { kind: 'separator' }, menuItemOf(actionOf(acts, 'browser')),
    menuItemOf(actionOf(acts, 'copy'), { hint: D.copyHint, shortcut: 'Control+C' })];
}

const projectKeyOf = (ref, sessions) => refFolder(ref, sessions) ?? UNKNOWN_PROJECT;

/**
 * Tabellen der Bezüge (4.8): scopeRefs = die Bezüge im Umfang und Zeitraum (item.refs). Liegen Bezüge außerhalb, zwei Tabellen
 * „In der Auswahl (‹n›)“ und „Außerhalb der Auswahl (‹n›)“, sonst eine. Je Tabelle höchstens 20 Zeilen, dann „Alle ‹n› zeigen“
 * (showAll = Set der Arten 'all' | 'in' | 'out'); ein gewählter Bezug (current = Stelle in refs) bleibt immer zu sehen. multiProject =
 * die Bezüge stammen aus mehr als einem Projekt („Ordner unbekannt“ zählt mit, wie es in der Spalte steht); total = alle Bezüge des
 * Artefakts (refCount des Hosts, mindestens die geladenen); note = Vermerk, wenn der Host gekürzt hat. count = Zahl in „Bezüge (‹n›)“:
 * bei einer Tabelle nach der Regel der Zeile, bei zwei Tabellen alle (die Unterüberschriften nennen die Teile).
 * → { tables: [{ kind, title, caption, total, refs, more: null | { label, all } }], multiProject, total, count, note }.
 */
export function detailRefTables(entry, scopeRefs, { sessions = new Map(), showAll = new Set(), current = null, countAll = false } = {}) {
  const refs = list(entry && entry.refs);
  const inside = new Set(list(scopeRefs).map(r => r.index));
  const inRefs = refs.filter(r => inside.has(r.index));
  const outRefs = refs.filter(r => !inside.has(r.index));
  const shown = showAll instanceof Set ? showAll : new Set();
  const table = (kind, title, caption, rows) => {
    const all = shown.has(kind) || (current !== null && rows.findIndex(r => r.index === current) >= DETAIL_ROWS);
    return { kind, title, caption, total: rows.length, refs: all ? rows : rows.slice(0, DETAIL_ROWS),
      more: rows.length > DETAIL_ROWS ? { label: all ? D.fewerRows : D.allRows(rows.length), all } : null };
  };
  const tables = inRefs.length > 0 && outRefs.length > 0
    ? [table('in', D.inScope(inRefs.length), D.captionIn, inRefs), table('out', D.outScope(outRefs.length), D.captionOut, outRefs)]
    : [table('all', null, D.caption, refs)];
  const projects = new Set(refs.map(r => projectKeyOf(r, sessions)));
  const total = Math.max(Number.isInteger(entry && entry.refCount) ? entry.refCount : 0, refs.length);
  const count = tables.length === 1 && countAll !== true ? tables[0].total : total;
  return { tables, multiProject: projects.size > 1, total, count, note: total > refs.length ? D.notLoaded(total) : null };
}

/**
 * Teile eines Links mit Bruchstellen nach jedem „/“, das nicht vor einem weiteren „/“ steht: „https://“,
 * „claude.ai/“, „artifact/“, Kennung – das Zeichnen setzt <wbr> dazwischen, die Kennung bleibt ganz. Ohne Link [].
 */
export function artifactLinkParts(url) {
  if (!isText(url)) return [];
  const parts = [];
  let start = 0;
  for (let i = 0; i < url.length; i++) {
    if (url[i] !== '/' || url[i + 1] === '/') continue;
    parts.push(url.slice(start, i + 1));
    start = i + 1;
  }
  if (start < url.length) parts.push(url.slice(start));
  return parts;
}

/**
 * Was das Detail eines Artefakts zeigt. item = Eintrag aus scopeArtifacts ({ entry, refs, latest, first });
 * ctx = { now, tz, inApp, sessions (Map aus normalizeArtifacts), names (Map folderKey → Name im Band), band (Zeilen aus central-state),
 * selectedRef (Stelle des gewählten Bezugs oder null), showAll (Set der aufgeklappten Tabellen), countAll (wie der Kontext der Zeilen:
 * „Alle Projekte“ und Zeitraum „Alle“) }.
 * → { key, name, label, icon, deleted, chips: [{ icon, text, state, title }], callout, actions (artifactActions), sessionId (Ziel von
 *   „Zur Sitzung“), facts: [{ label, value, mono, muted, note, parts }], refsTitle, tables (wie detailRefTables, je Zeile { index, when,
 *   change, icon, session: { id, text, title, known }, project, who, version, current }), multiProject, note }.
 * „Bezüge (‹n›)“ und „‹n› Bezüge“ der Zeile nennen für dieselbe Menge dieselbe Zahl, auch bei einer einzigen Tabelle. Hat der Host gekürzt, sind Zahlen nur aus den geladenen Bezügen kenntlich.
 */
export function artifactDetailView(item, ctx = {}) {
  const { entry } = item;
  const c = { sessions: ctx.sessions instanceof Map ? ctx.sessions : new Map(), names: ctx.names instanceof Map ? ctx.names : new Map() };
  const selectedRef = Number.isInteger(ctx.selectedRef) ? ctx.selectedRef : null;
  const kind = kindText(entry);
  const icon = entry.kind !== null ? ARTIFACT_ICONS[entry.kind] : ARTIFACT_ICONS.unknown;
  const target = artifactTarget(item, selectedRef, ctx.band);
  const actions = artifactActions(entry, { inApp: ctx.inApp === true, sessionKnown: target.known, session: { id: target.id, title: target.title } });
  const refs = entry.refs;
  const projects = [...new Set(refs.map(r => projectKeyOf(r, c.sessions)))];
  const sessionIds = new Set(refs.map(r => lowerId(r.session)));
  const tables = detailRefTables(entry, item.refs, { sessions: c.sessions, showAll: ctx.showAll, current: selectedRef, countAll: ctx.countAll === true });
  // hat der Host gekürzt, zählen Projekte, Sitzungen und „Zuletzt geändert“ nur die geladenen Bezüge.
  const cut = tables.total > refs.length;
  const counted = text => (cut ? D.chipLoaded(text, refs.length) : text);
  const chips = [];
  if (kind) chips.push({ icon, text: kind, state: false, title: kind });
  if (entry.version !== null) chips.push({ icon: null, text: ARTIFACTS_TEXTS.version(entry.version), state: false, title: ARTIFACTS_TEXTS.version(entry.version) });
  if (entry.deleted) chips.push({ icon: ARTIFACT_ICONS.deleted, text: D.deleted, state: true, title: D.deleted });
  if (projects.length === 1) {
    const name = refs.length > 0 ? projectOf(refs[0], c) : ARTIFACTS_TEXTS.unknownFolder;
    chips.push({ icon: ARTIFACT_ICONS.folder, text: name, state: false, title: counted(name) });
  } else if (projects.length > 1) {
    chips.push({ icon: ARTIFACT_ICONS.folder, text: D.projects(projects.length), state: false, title: counted(D.projects(projects.length)) });
  }
  if (sessionIds.size > 1) chips.push({ icon: ARTIFACT_ICONS.session, text: D.sessions(sessionIds.size), state: false, title: counted(D.sessions(sessionIds.size)) });

  let callout = null;
  if (entry.deleted) {
    const gone = refs.find(r => r.change === 'deleted') ?? null;
    const s = gone ? sessionOf(gone.session, c.sessions) : null;
    callout = { icon: ARTIFACT_ICONS.deleted, title: D.deleted,
      text: D.deletedText(gone ? longWhenText(gone.at, ctx.now, ctx.tz) : '', s && s.quoted ? s.text : null) };
  }

  const created = [...refs].reverse().find(r => r.change === 'created') ?? null; // refs neueste zuerst: der älteste Bezug „neu“
  const firstMs = entry.firstMs ?? item.first ?? null;
  const changed = refs.find(r => r.change === 'created' || r.change === 'updated') ?? null;
  const fact = (label, value, f = {}) => ({ label, value, mono: f.mono === true, muted: f.muted === true, note: f.note ?? null, parts: f.parts ?? null });
  const createdText = created ? longWhenText(created.at, ctx.now, ctx.tz) : firstMs !== null ? longWhenText(firstMs, ctx.now, ctx.tz) : '';
  const facts = [
    fact(D.factKind, kind ?? D.none, { muted: !kind }),
    fact(D.factLink, entry.url || D.none, { mono: entry.url !== '', muted: entry.url === '', parts: entry.url !== '' ? artifactLinkParts(entry.url) : null }),
    fact(D.factCreated, createdText || D.none, { muted: createdText === '', note: !created && createdText !== '' ? D.factFirstKnown : null }),
    fact(D.factChanged, changed ? longWhenText(changed.at, ctx.now, ctx.tz) || D.none : D.none,
      { muted: !changed, note: !changed && cut ? D.changedNotLoaded(refs.length) : null }),
    cut ? fact(D.factRefs, String(tables.total), { note: D.refsLoaded(refs.length, sessionIds.size, projects.length) })
      : fact(D.factRefs, D.refsFact(tables.total, sessionIds.size, projects.length)),
  ];

  const rowOf = ref => {
    const s = sessionOf(ref.session, c.sessions);
    const row = bandRowOf(ctx.band, ref.session);
    return {
      index: ref.index,
      when: longWhenText(ref.at, ctx.now, ctx.tz) || D.none,
      change: changeOf(ref),
      icon: ARTIFACT_ICONS[ref.change] ?? ARTIFACT_ICONS.updated,
      session: { id: row ? row.sessionId : ref.session, text: s.text, title: row ? D.toSessionTitle(sessionTitle(row)) : D.sessionUnknown, known: row !== null },
      project: tables.multiProject ? projectOf(ref, c) : null,
      who: ref.agent ? ARTIFACTS_TEXTS.agent : '',
      version: ref.version !== null ? ARTIFACTS_TEXTS.version(ref.version) : null,
      current: ref.index === selectedRef,
    };
  };

  return {
    key: entry.key, name: entry.name, label: ARTIFACTS_TEXTS.detailName(entry.name), icon, deleted: entry.deleted,
    chips, callout, actions, sessionId: target.id,
    facts,
    refsTitle: D.refsTitle(tables.count),
    tables: tables.tables.map(t => ({ kind: t.kind, title: t.title, caption: t.caption, total: t.total, more: t.more, rows: t.refs.map(rowOf) })),
    multiProject: tables.multiProject,
    note: tables.note,
  };
}

// ---------- Kurzform und Links aus Texten ----------

/** Wortlaut der Kurzform „Artefakte“ der Detailseite. */
export const ARTIFACT_DIGEST_TEXTS = Object.freeze({
  all: T.digest.all,
  project: T.digest.project,
  session: T.digest.session,
  showAll: n => T.digest.showAll({ n }),
  showOne: T.digest.showOne,
});

/** Höchstens so viele Zeilen zeigt die Kurzform (4.15). */
const DIGEST_ROWS = 3;
/** Bezüge im Umfang je Stand, Umfang, Zeitraum und Minute (die Detailseite zeichnet bei jedem Zeichen der Suche und jedem central-state). */
const scopedMemo = new WeakMap();

/** scopeArtifacts mit Merker: dieselbe Eingabe in derselben Minute liefert dasselbe Ergebnis (der Zeitraum hängt nur am Tag). */
function scopedFor(state, scope, period, now, tz) {
  if (typeof tz === 'function' || !scope || typeof scope !== 'object') return scopeArtifacts(state, scope, { period, now, tz });
  const key = JSON.stringify([scope.kind, scope.folders, scope.sessionIds, period, Math.floor(now / 60000)]);
  let known = scopedMemo.get(state);
  if (!known) {
    known = new Map();
    scopedMemo.set(state, known);
  }
  if (known.has(key)) return known.get(key);
  const result = scopeArtifacts(state, scope, { period, now, tz });
  if (known.size >= 32) known.clear();
  known.set(key, result);
  return result;
}

/**
 * Kurzform „Artefakte“ der Detailseite: höchstens drei jüngste nicht gelöschte Artefakte im Umfang und Zeitraum,
 * dazu ihre Zahl (wie die Zahl am Reiter). opts = { period, now, tz, names (Map folderKey → Name des Projekts) }. → null ohne Stand, ohne
 * Umfang oder ohne Artefakte | { total, rows: [{ key, icon, name, change, time, project, meta }] }; project (und im meta vorn) nur bei
 * „Alle Projekte“; Zeit wie die Zeile.
 */
export function artifactsDigest(state, scope, { period = 'all', now = Date.now(), tz, names = null } = {}) {
  if (!state || !Array.isArray(state.entries)) return null;
  const items = scopedFor(state, scope, period, now, tz).items.filter(item => !item.entry.deleted);
  if (items.length === 0) return null;
  const all = !!scope && scope.kind === 'all';
  const ctx = { sessions: state.sessions, names: names instanceof Map ? names : new Map() };
  const rows = orderArtifacts(items, 'recent').slice(0, DIGEST_ROWS).map(item => {
    const change = changeOf(item.latest);
    const time = artifactTime(item.latest.at, now, tz);
    const project = all ? projectOf(item.latest, ctx) : null;
    const when = time ? `${change} ${time}` : change;
    return { key: item.entry.key, icon: item.entry.kind !== null ? ARTIFACT_ICONS[item.entry.kind] : ARTIFACT_ICONS.unknown, name: item.entry.name,
      change, time, project, meta: project !== null ? `${project} · ${when}` : when };
  });
  return { total: items.length, rows };
}
