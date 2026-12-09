// artifact-format.js – Aufbereitung der Artefakte für den Reiter „Artefakte“
// Zweck: macht aus dem Schnappschuss der Nachricht `artifacts` (ArtifactEntry, camelCase) die Zeilen des Reiters: neueste
//        zuerst, getrennt in die aktuelle und die frühere Sitzung, mit den Texten der Zeile 2, dazu Reiterbeschriftung,
//        Punkt am Reiter und Punkt am Knopf „Seitenleiste“ (#sidebar-toggle). Rein: kein DOM, keine Uhr (die Zeit kommt als
//        Millisekunden), kein Intl.
// Stand: 2026-12-06

/** Wörter der Arten. */
export const KIND_TEXT = Object.freeze({ ...T.format.kinds });
/** Namen der Symbole je Art (Namen aus ICONS in icons.js; das Zeichen setzt die Seite über icon()/setIcon). */
export const ARTIFACT_KIND_ICONS = Object.freeze({ page: 'text', markdown: 'markdown', doc: 'artifactDoc', typed: 'artifact' });
/** Namen der Symbole je Bezug (Präfix ARTIFACT_, weil preview-text.js CHANGE_ICONS exportiert und JsModule.Load doppelte Exporte ablehnt). */
export const ARTIFACT_CHANGE_ICONS = Object.freeze({
  created: 'added', updated: 'changed', deleted: 'deleted', read: 'read', opened: 'external', linked: 'linked', mentioned: 'linked',
});
/** Wörter der Bezüge. */
export const CHANGE_TEXT = Object.freeze({ ...T.format.changes });
const ID_MAX = 12;

import { formatDayMonth, formatTime } from './format.js';
import { artifactsTexts as T } from './texts/artifacts.js';

const isText = value => typeof value === 'string' && value !== '';
const isKnown = value => value !== null && value !== undefined && value !== '';

function parse(iso) {
  if (!isText(iso)) return null;
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? null : date;
}

const sameDay = (a, b) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate(); // format-ok: Rechnung

/** „14:32“ heute, „gestern 17:40“, sonst „TT.MM. HH:MM“ (Ortszeit); ungültig → ''. */
export function timeText(iso, nowMs) {
  const date = parse(iso);
  if (date === null) return '';
  const clock = formatTime(date);
  const now = new Date(nowMs);
  if (sameDay(date, now)) return clock;
  const yesterday = new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1); // format-ok: Rechnung
  if (sameDay(date, yesterday)) return T.format.yesterday({ clock });
  return `${formatDayMonth(date)} ${clock}`;
}

/** Kennung aus dem Link: letzter Pfadteil ohne Abfrage und Anker, höchstens 12 Zeichen. */
export function artifactShortId(url, key) {
  const path = String(url ?? '').split(/[?#]/)[0];
  const parts = path.split('/').filter(part => part !== '');
  const last = parts.length > 0 ? parts[parts.length - 1] : '';
  const id = last !== '' ? last : String(key ?? '');
  return id.length > ID_MAX ? id.slice(0, ID_MAX) : id;
}

function kindText(entry) {
  if (entry.kind === 'typed') return isText(entry.typeTitle) ? entry.typeTitle : '–';
  return KIND_TEXT[entry.kind] ?? '–';
}

function whoText(entry) {
  const name = isText(entry.whoName) ? entry.whoName : null;
  if (entry.whoKind === 'agent') return name === null ? T.format.whoAgent : T.format.whoAgentNamed({ name });
  if (entry.whoKind === 'background') return name === null ? T.format.whoBackground : T.format.whoBackgroundNamed({ name });
  return T.format.whoLead;
}

function rowOf(entry, nowMs, fallback) {
  // Der Eintrag des Verzeichnisses mit gleichem Schlüssel oder Alias springt ein: Titel, Art, Typname und Version, wenn der
  // Tracker sie nicht kennt; gelöscht, wenn einer von beiden es sagt.
  const typed = !fallback ? entry : {
    ...entry,
    // Ist der Titel des Trackers nur der Linktext einer Nennung (titleWeak, auch nach einem späteren Bezug ohne Titel), geht ein
    // Name aus dem Verzeichnis vor.
    title: isText(entry.title) && !(entry.titleWeak === true && isText(fallback.title)) ? entry.title : fallback.title,
    kind: isKnown(entry.kind) ? entry.kind : fallback.kind,
    typeTitle: isText(entry.typeTitle) ? entry.typeTitle : fallback.typeTitle,
    version: Number.isFinite(entry.version) ? entry.version : fallback.version,
    deleted: entry.deleted === true || fallback.deleted === true,
  };
  return {
    key: String(typed.key ?? ''),
    url: isText(typed.url) ? typed.url : '',
    title: isText(typed.title) ? typed.title : artifactShortId(typed.url, typed.key),
    icon: ARTIFACT_KIND_ICONS[typed.kind] ?? ARTIFACT_KIND_ICONS.typed,
    kindText: kindText(typed),
    changeIcon: ARTIFACT_CHANGE_ICONS[typed.change] ?? ARTIFACT_CHANGE_ICONS.updated,
    changeText: CHANGE_TEXT[typed.change] ?? CHANGE_TEXT.updated,
    timeText: timeText(typed.at, nowMs),
    versionText: Number.isFinite(typed.version) ? T.format.version({ n: typed.version }) : '',
    whoText: whoText(typed),
    unseen: typed.unseen === true,
    deleted: typed.deleted === true || typed.change === 'deleted',
  };
}

const projectEntries = project => (Array.isArray(project?.entries) ? project.entries.filter(e => e && typeof e === 'object') : []);

/** Schlüssel und Aliase eines Verzeichniseintrags → der Eintrag. */
function indexProject(entries) {
  const map = new Map();
  for (const e of entries) {
    map.set(String(e.key ?? ''), e);
    if (Array.isArray(e.aliases)) for (const alias of e.aliases) if (!map.has(String(alias))) map.set(String(alias), e);
  }
  return map;
}

/** Verzeichnis als Tabelle Schlüssel und Aliase → Eintrag; null ohne Nachricht artifacts-project. */
const lookupOf = project => (project ? indexProject(projectEntries(project)) : null);

/** Sagt das Verzeichnis (Treffer über Schlüssel oder Alias), der Eintrag sei gelöscht? */
const deletedIn = (lookup, entry) => lookup !== null && lookup.get(String(entry.key ?? ''))?.deleted === true;

const msOf = iso => { const d = parse(iso); return d === null ? -Infinity : d.getTime(); };

/**
 * Zeilen des Reiters, neueste zuerst: aktuelle Sitzung und frühere Sitzung getrennt.
 * @param {{ artifacts?: object[] } | null | undefined} snapshot Nachricht `artifacts`
 * @param {number} nowMs
 * @param {{ entries?: object[] | null } | null} [project] Nachricht `artifacts-project` (Titel, Art, Typname, Version, gelöscht)
 * @returns {{ current: object[], earlier: object[] }}
 */
export function artifactRows(snapshot, nowMs, project) {
  const list = Array.isArray(snapshot?.artifacts) ? snapshot.artifacts : [];
  const lookup = lookupOf(project);
  const items = [];
  for (let i = 0; i < list.length; i++) {
    const entry = list[i];
    if (entry === null || typeof entry !== 'object') continue;
    const at = parse(entry.at);
    items.push({ entry, index: i, ms: at === null ? -Infinity : at.getTime() });
  }
  // Stabil: gleiche Zeit behält die Reihenfolge des Hosts.
  items.sort((a, b) => (a.ms === b.ms ? a.index - b.index : (b.ms > a.ms ? 1 : -1)));
  const result = { current: [], earlier: [] };
  for (const { entry } of items) {
    result[entry.currentSession === false ? 'earlier' : 'current'].push(rowOf(entry, nowMs, lookup?.get(String(entry.key ?? ''))));
  }
  return result;
}

/** Zeile 3: „Gespräch „‹Titel›““, sonst „Gespräch vom ‹TT.MM.›“, sonst ''. */
function sessionText(entry) {
  if (isText(entry.sessionTitle)) return T.format.sessionTitled({ title: entry.sessionTitle });
  const started = parse(entry.sessionStarted);
  return started === null ? '' : T.format.sessionDated({ date: formatDayMonth(started) });
}

function projectRowOf(entry, nowMs) {
  const row = rowOf({ ...entry, change: entry.lastChange, at: entry.lastAt, unseen: false }, nowMs, null);
  row.whoText = ''; // das Verzeichnis kennt den Urheber nicht
  row.changeText = CHANGE_TEXT[entry.lastChange] ?? ''; // ohne gültigen Bezug kein erfundenes „geändert“
  row.sessionText = sessionText(entry);
  row.lastMs = msOf(entry.lastAt);
  row.firstMs = msOf(entry.firstAt);
  return row;
}

/**
 * Zeilen von „Ganzes Projekt“: Verzeichnis ohne die aktuellen Einträge des Schnappschusses (Schlüssel oder Alias),
 * dazu die früheren Einträge des Schnappschusses (bei Treffer gewinnt der jüngere). Unsortiert.
 * @returns {object[]}
 */
export function projectRows(project, snapshot, nowMs) {
  const entries = projectEntries(project);
  const list = Array.isArray(snapshot?.artifacts) ? snapshot.artifacts.filter(e => e && typeof e === 'object') : [];
  const currentKeys = new Set();
  for (const e of list) if (e.currentSession !== false) currentKeys.add(String(e.key ?? ''));
  const matchesCurrent = e => currentKeys.has(String(e.key ?? '')) || (Array.isArray(e.aliases) && e.aliases.some(a => currentKeys.has(String(a))));
  const rows = [];
  const byKey = new Map();
  for (const e of entries) {
    if (matchesCurrent(e)) continue;
    const row = projectRowOf(e, nowMs);
    rows.push(row);
    byKey.set(String(e.key ?? ''), row);
    if (Array.isArray(e.aliases)) for (const alias of e.aliases) if (!byKey.has(String(alias))) byKey.set(String(alias), row);
  }
  const lookup = indexProject(entries);
  for (const e of list) {
    if (e.currentSession !== false) continue;
    const key = String(e.key ?? '');
    const row = rowOf(e, nowMs, lookup.get(key));
    row.sessionText = '';
    row.lastMs = msOf(e.at);
    row.firstMs = row.lastMs;
    const hit = byKey.get(key);
    if (hit === undefined) { rows.push(row); byKey.set(key, row); continue; }
    if (row.lastMs > hit.lastMs) {
      // Zeile 3 bleibt leer: Das Gespräch des Verzeichnisses wäre das eines älteren Bezugs; „Erstellt“ gilt weiter.
      if (hit.firstMs !== -Infinity) row.firstMs = hit.firstMs;
      rows[rows.indexOf(hit)] = row;
      for (const [k, v] of byKey) if (v === hit) byKey.set(k, row);
    }
  }
  return rows;
}

/** Name für die Sortierung: klein, ä→a, ö→o, ü→u, ß→ss (kein Gebietsschema). */
export function nameKey(title) {
  return String(title ?? '').toLowerCase().replace(/ä/g, 'a').replace(/ö/g, 'o').replace(/ü/g, 'u').replace(/ß/g, 'ss');
}

/** Suche im Namen: reiner Teiltext, Groß/klein egal; Leerraum oder nichts = keine Suche. */
export function filterRows(rows, query) {
  const needle = typeof query === 'string' ? query.trim().toLowerCase() : '';
  if (needle === '') return rows.slice();
  return rows.filter(row => String(row.title ?? '').toLowerCase().includes(needle));
}

const byLastDesc = (a, b) => (a.lastMs === b.lastMs ? 0 : (a.lastMs > b.lastMs ? -1 : 1));

/** `recent` (Standard), `created` oder `name`; stabil, die Eingabe bleibt unverändert. */
export function sortRows(rows, mode) {
  const items = rows.map((row, index) => ({ row, index, key: mode === 'name' ? nameKey(row.title) : '' }));
  items.sort((a, b) => {
    let c = 0;
    if (mode === 'created') c = a.row.firstMs === b.row.firstMs ? 0 : (a.row.firstMs > b.row.firstMs ? -1 : 1);
    else if (mode === 'name') c = a.key === b.key ? 0 : (a.key < b.key ? -1 : 1);
    if (c === 0) c = byLastDesc(a.row, b.row);
    return c !== 0 ? c : a.index - b.index;
  });
  return items.map(item => item.row);
}

/** Kopf der Gruppe in Teilen: das Wort „Ganzes Projekt“, die Zahl (.wb-count; null = nicht zeigen) und der Zusatz
 *  („‹n› Treffer“ bei Suche, „liest nach … p %“ beim Lesen, beides mit „ · “ verbunden; sonst ''). Ist die Zahl noch unbekannt, steht keine Zahl und bei Suche kein Treffer-Zusatz. Bei Suche
 *  steht statt der Zahl der Treffer-Zusatz (wie früher „Ganzes Projekt · n Treffer“). */
export function projectHeadParts({ count, matches, query, reading, progress } = {}) {
  const searching = typeof query === 'string' && query.trim() !== '';
  const known = Number.isFinite(count);
  const extra = [];
  if (known && searching) extra.push(T.format.projectMatches({ n: matches ?? 0 }));
  if (reading === true) {
    extra.push(Number.isFinite(progress)
      ? T.format.projectReadingProgress({ n: Math.max(0, Math.min(100, Math.round(progress))) })
      : T.format.projectReading);
  }
  return { label: T.format.projectLabel, count: known && !searching ? count : null, extra: extra.join(' · ') };
}

/** Ansage der Suche für Bildschirmleser: ohne Suche ''; ohne Treffer „Keine Treffer.“; sonst „‹n› Treffer in
 *  diesem Gespräch“ und, sobald die Zahl von „Ganzes Projekt“ bekannt ist (project eine Zahl), „, ‹m› im ganzen Projekt“. */
export function searchStatus({ query, current, project } = {}) {
  if (!(typeof query === 'string' && query.trim() !== '')) return '';
  const here = Number.isFinite(current) ? current : 0;
  const there = Number.isFinite(project) ? project : null;
  if (here === 0 && (there ?? 0) === 0) return T.format.searchNone;
  return there === null ? T.format.searchHere({ n: here }) : T.format.searchBoth({ n: here, m: there });
}

/** Zeile 2: „‹Art› · ‹Änderung› ‹Zeit› · Version ‹n› · ‹wer›“ (fehlende Teile entfallen). */
export function metaText(row) {
  const change = row.changeText === '' ? '' : (row.timeText !== '' ? `${row.changeText} ${row.timeText}` : row.changeText);
  // Gelöscht, aber danach noch gelesen oder verlinkt: der Bezug bleibt, „gelöscht“ kommt ans Ende.
  const gone = row.deleted === true && row.changeText !== CHANGE_TEXT.deleted ? CHANGE_TEXT.deleted : '';
  return [row.kindText, change, row.versionText, row.whoText, gone].filter(part => part !== '').join(' · ');
}

/** Ein gelöschter Eintrag lässt sich nicht öffnen (der Link führte ins Leere). */
export function canOpenRow(row) {
  return !!row && row.deleted !== true && isText(row.url);
}

/** Ein gelöschter Eintrag lässt auch den Link nicht kopieren. */
export function canCopyRow(row) {
  return !!row && row.deleted !== true && isText(row.url);
}

/** Zahl der aktuellen, nicht gelöschten Einträge; mit `project` zählt auch ein im Verzeichnis gelöschter nicht. */
export function currentCount(snapshot, project) {
  const list = Array.isArray(snapshot?.artifacts) ? snapshot.artifacts : [];
  const lookup = lookupOf(project);
  let count = 0;
  for (const entry of list) {
    if (!entry || typeof entry !== 'object' || entry.currentSession === false || entry.change === 'deleted' || entry.deleted === true) continue;
    if (!deletedIn(lookup, entry)) count++;
  }
  return count;
}

/** „Artefakte“ bzw. „Artefakte ‹n›“. */
export function tabLabel(count) {
  return Number.isInteger(count) && count > 0 ? T.format.tabLabelCount({ n: count }) : T.format.tabLabel;
}

/** Punkt am Reiter: ein aktueller Eintrag ist ungesehen und seine Zeit liegt nach dem letzten Ansehen; mit `project` zählt ein
 *  im Verzeichnis gelöschter nicht. */
export function tabDot(snapshot, seenAtMs, project) {
  const list = Array.isArray(snapshot?.artifacts) ? snapshot.artifacts : [];
  const lookup = lookupOf(project);
  for (const entry of list) {
    if (!entry || typeof entry !== 'object' || entry.currentSession === false || entry.unseen !== true || deletedIn(lookup, entry)) continue;
    const at = parse(entry.at);
    if (at !== null && at.getTime() > seenAtMs) return true;
  }
  return false;
}

/** Punkt am Knopf „Seitenleiste“: nur, wenn die Schublade zu ist. */
export function toggleDot(sidebarOpen, dot) {
  return !sidebarOpen && dot === true;
}
