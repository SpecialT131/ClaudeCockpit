// file-kinds.js – Arten der Dateien und was ein Klick auf eine Datei öffnet
// Zweck: Tabelle 13.5 als Konstanten im Code (nicht in config.json): Doku (.md, .markdown) als Vorschau-Reiter,
//        Text und Daten (.txt, .log, .json, .xml, .jsonl, .yaml, .yml, .csv) als Vorschau mit Zeilennummern, Dateien
//        ohne Endung als Vorschau (der Host entscheidet über „binär“), alles andere („Programmdateien“) in der Sitzung
//        geändert als Reiter „Änderungen“, sonst im Editor. Dazu die Ansicht eines gelesenen Inhalts, der Schlüssel für Pfadvergleiche (pathKey) und der Dateiname (baseName).
//        Reines Modul ohne DOM (Jint-Tests: FileKindsTests).
// Stand: 2026-10-25

/** Markdown wird bis zu dieser Größe gerendert, darüber als Text gezeigt. */
export const MARKDOWN_MAX_BYTES = 524288;

const MAX_LINE = 10000000;
const DOC_EXTENSIONS = new Set(['.md', '.markdown']);
const TEXT_EXTENSIONS = new Set(['.txt', '.log', '.json', '.xml', '.jsonl', '.yaml', '.yml', '.csv']);
const FLAVORS = { '.json': 'json', '.jsonl': 'json', '.xml': 'xml', '.log': 'log' };

const asText = value => (typeof value === 'string' ? value : '');

/** Letzter Pfadteil (nach dem letzten \ oder /); Ordnerpfad mit Trenner am Ende → ''. */
export function baseName(path) {
  const text = asText(path);
  const cut = Math.max(text.lastIndexOf('\\'), text.lastIndexOf('/'));
  return text.slice(cut + 1);
}

/** Endung mit Punkt, klein geschrieben (z. B. '.md'); ohne Endung ''. */
export function extensionOf(path) {
  const name = baseName(path);
  const dot = name.lastIndexOf('.');
  if (dot <= 0 || dot === name.length - 1) return '';
  return name.slice(dot).toLowerCase();
}

/** Schlüssel für Pfadvergleiche: / → \, klein (Windows unterscheidet keine Groß- und Kleinschreibung). */
export function pathKey(path) {
  return asText(path).replace(/\//g, '\\').toLowerCase();
}

const isFolder = path => /[\\/]$/.test(asText(path));

/** @returns {'doc' | 'text' | 'program' | 'unknown'} 'unknown' = ohne Endung (der Host entscheidet über „binär“) */
export function fileKind(path) {
  const ext = extensionOf(path);
  if (ext === '') return 'unknown';
  if (DOC_EXTENSIONS.has(ext)) return 'doc';
  if (TEXT_EXTENSIONS.has(ext)) return 'text';
  return 'program';
}

/** @returns {'json' | 'xml' | 'log' | 'plain'} Einfärbung bzw. Verhalten der Text-Vorschau */
export function textFlavor(path) {
  return FLAVORS[extensionOf(path)] ?? 'plain';
}

/** Zeile als ganze Zahl 1 … 10 000 000, sonst null. */
function validLine(line) {
  return Number.isInteger(line) && line >= 1 && line <= MAX_LINE ? line : null;
}

const validQuery = query => (typeof query === 'string' && query !== '' ? query : null);

/**
 * Was ein Klick auf eine Datei öffnet (Tabelle 13.5).
 * @param {{ path: string, changedInSession?: boolean, line?: number, query?: string }} request
 * @returns {{ open: 'preview' | 'changes' | 'editor', view: 'preview' | 'changes' | null, line: number | null,
 *             query: string | null }}
 */
export function clickAction({ path, changedInSession, line, query } = {}) {
  const at = validLine(line);
  const text = validQuery(query);
  if (isFolder(path)) return { open: 'editor', view: null, line: 1, query: null };
  const kind = fileKind(path);
  if (kind === 'doc') return { open: 'preview', view: 'preview', line: null, query: text };
  if (kind === 'text' || kind === 'unknown') return { open: 'preview', view: 'preview', line: at, query: null };
  if (text === null && changedInSession === true) return { open: 'changes', view: 'changes', line: at ?? 1, query: null };
  return { open: 'editor', view: null, line: at ?? 1, query: null };
}

/**
 * Regel von openPath: Art der Datei, Ziel und Ansicht eines Öffnens.
 * @param {{ path: string, line?: number, query?: string, changedInSession?: boolean, view?: string }} request
 * @param {{ hasChanges?: boolean } | undefined} entry Workfile-Eintrag dieses Pfads (files), falls bekannt
 * @returns {{ open: 'preview' | 'changes' | 'editor', kind: string, view: 'preview' | 'changes' | null,
 *             line: number | null, query: string | null }}
 */
export function openDecision(request, entry) {
  const { path, line, query, view, changedInSession: changed } = request ?? {};
  const kind = fileKind(path);
  if (isFolder(path)) return { open: 'editor', kind, view: null, line: 1, query: null };
  if (view === 'changes') return { open: 'changes', kind, view: 'changes', line: validLine(line) ?? 1, query: null };
  const changedInSession = typeof changed === 'boolean' ? changed : !!(entry && entry.hasChanges === true);
  const action = clickAction({ path, changedInSession, line, query });
  return { ...action, kind };
}

/**
 * Ansicht eines gelesenen Inhalts (Antwort preview): binär vor allem anderen; Markdown gerendert nur ganz gelesen und
 * bis MARKDOWN_MAX_BYTES, sonst als Text.
 * @returns {'binary' | 'markdown' | 'text'}
 */
export function viewMode({ path, binary, truncated, totalBytes } = {}) {
  if (binary) return 'binary';
  if (fileKind(path) === 'doc' && !truncated && Number.isFinite(totalBytes) && totalBytes <= MARKDOWN_MAX_BYTES) return 'markdown';
  return 'text';
}

// ---------------------------------------------------------------------------------------------------------------------
// Links und Pfade aus Dateien

const SCHEME = /^[a-z][a-z0-9+.-]*:/i;
const WEB_SCHEMES = new Set(['http', 'https', 'mailto']);
const CONTROL = /[\u0000-\u001f\u007f]/;
const DRIVE_ABSOLUTE = /^[A-Za-z]:[\\/]/;
const LEADING_TWO = /^[\\/][\\/]/;
const LEADING_ONE = /^[\\/]/;
const SEPARATORS = /[\\/]/;
const endsWithSeparator = text => /[\\/]$/.test(text);

const noLink = () => ({ kind: 'none', target: '', fragment: '' });

function decodePart(text) {
  try {
    return decodeURIComponent(text);
  } catch {
    return null;
  }
}

/** Ein : ist nur als Laufwerk erlaubt (C:\ bzw. C:/); sonst Schema oder alternativer Datenstrom. */
const colonAllowed = text => {
  const colon = text.indexOf(':');
  return colon < 0 || (colon === 1 && DRIVE_ABSOLUTE.test(text) && text.indexOf(':', 2) < 0);
};

/**
 * Zerlegt das Ziel eines Links.
 *   web    – http, https, mailto; Ziel unverändert (der Host prüft mit UrlPolicy).
 *   anchor – „#…“: Sprungmarke im selben Dokument (entschlüsselt).
 *   file   – Pfad ohne „?…“ und „#…“, entschlüsselt; relativ, mit Laufwerk (C:/…) oder an der Wurzel des
 *            Arbeitsordners.
 *   none   – alles andere: andere Schemata (javascript:, data:, file:, vbscript: …), UNC und // am Anfang,
 *            Steuerzeichen, ein : außer als Laufwerk, Fehler beim
 *            Entschlüsseln, leeres Ziel.
 * @returns {{ kind: 'web' | 'anchor' | 'file' | 'none', target: string, fragment: string }}
 */
export function splitHref(href) {
  if (typeof href !== 'string' || href === '') return noLink();
  const scheme = SCHEME.exec(href);
  if (scheme && !DRIVE_ABSOLUTE.test(href)) {
    return WEB_SCHEMES.has(scheme[0].slice(0, -1).toLowerCase()) ? { kind: 'web', target: href, fragment: '' } : noLink();
  }
  const hash = href.indexOf('#');
  const fragment = decodePart(hash < 0 ? '' : href.slice(hash + 1));
  if (fragment === null || CONTROL.test(fragment)) return noLink();
  const beforeHash = hash < 0 ? href : href.slice(0, hash);
  const query = beforeHash.indexOf('?');
  const rawTarget = query < 0 ? beforeHash : beforeHash.slice(0, query);
  if (rawTarget === '') return hash === 0 ? { kind: 'anchor', target: '', fragment } : noLink();
  const target = decodePart(rawTarget);
  if (target === null || target === '' || CONTROL.test(target) || !colonAllowed(target) || LEADING_TWO.test(target)) return noLink();
  return { kind: 'file', target, fragment };
}

/**
 * Löst Pfadteile unter drive\base auf; „..“ unter floor (Zahl der Teile, die bleiben müssen) → null. folder: Das Ziel
 * endet mit einem Trenner (Ordner), der Trenner bleibt.
 */
function resolveUnder(drive, base, relative, floor, folder) {
  const stack = [...base];
  for (const part of relative.split(SEPARATORS)) {
    if (part === '' || part === '.') continue;
    if (part === '..') {
      if (stack.length <= floor) return null;
      stack.pop();
    } else {
      stack.push(part);
    }
  }
  const path = `${drive}\\${stack.join('\\')}${folder && stack.length > 0 ? '\\' : ''}`;
  return colonAllowed(path) ? path : null;
}

/** Laufwerk und Teile eines absoluten Pfads mit Laufwerk („C:\p\docs“ → C:, [p, docs]); sonst null. */
function driveParts(path) {
  if (typeof path !== 'string' || !DRIVE_ABSOLUTE.test(path) || CONTROL.test(path) || !colonAllowed(path)) return null;
  const resolved = resolveUnder(path.slice(0, 2), [], path.slice(3), 0, false);
  if (resolved === null) return null;
  return { drive: path.slice(0, 2), parts: resolved.slice(3).split('\\').filter(part => part !== '') };
}

/**
 * Ziel eines relativen Links aus der Datei baseFile (absolut mit Laufwerk): Ordner der Datei, / → \, . und ..
 * aufgelöst; ein Ziel mit Laufwerk gilt für sich. null: Basis nicht absolut (auch UNC) oder ein Ordner, leeres Ziel,
 * Wurzel-Link (resolveFromRoot), UNC, über die Laufwerkswurzel, Steuerzeichen, ein : hinter dem Laufwerk. Die Grenze „Arbeitsordner oder Workfile“ prüft der Host (Regel 13.6).
 */
export function resolveRelative(baseFile, target) {
  if (typeof target !== 'string' || target === '' || CONTROL.test(target) || LEADING_ONE.test(target)) return null;
  const folder = endsWithSeparator(target);
  if (DRIVE_ABSOLUTE.test(target)) {
    const absolute = driveParts(target);
    return absolute ? resolveUnder(absolute.drive, [], target.slice(3), 0, folder) : null;
  }
  const base = driveParts(baseFile);
  if (base === null || base.parts.length === 0 || endsWithSeparator(baseFile)) return null;
  return resolveUnder(base.drive, base.parts.slice(0, -1), target, 0, folder);
}

/**
 * Wurzel-Link (GitHub-Stil, „/docs/x.md“) gegen den Arbeitsordner der Sitzung:
 * ein führender / oder \ fällt weg, „..“ über die Wurzel hinaus → null. Ein Ziel ohne führenden Trenner gilt
 * ebenfalls relativ zur Wurzel. null auch bei unbekannter, nicht absoluter oder UNC-Wurzel, // am Anfang, Laufwerk
 * im Ziel, Steuerzeichen, Datenstrom.
 */
export function resolveFromRoot(root, target) {
  const base = driveParts(root);
  if (base === null || typeof target !== 'string' || target === '' || CONTROL.test(target)) return null;
  if (LEADING_TWO.test(target) || DRIVE_ABSOLUTE.test(target)) return null;
  return resolveUnder(base.drive, base.parts, target.replace(LEADING_ONE, ''), base.parts.length, endsWithSeparator(target));
}

/**
 * Ziel eines Links oder Bildes aus der Datei basePath: ein / oder \ am Anfang
 * ist ein Wurzel-Link gegen den Arbeitsordner root (resolveFromRoot), alles andere gilt relativ zur Datei
 * (resolveRelative). scope nennt die Grenze, die ein null-Ergebnis meint: „root“ = über den Arbeitsordner hinaus
 * (oder Arbeitsordner unbekannt), „drive“ = über die Laufwerkswurzel bzw. nicht auflösbar.
 * @returns {{ path: string | null, scope: 'drive' | 'root' }}
 */
export function resolveFileTarget(basePath, root, target) {
  if (typeof target === 'string' && LEADING_ONE.test(target)) return { path: resolveFromRoot(root, target), scope: 'root' };
  return { path: resolveRelative(basePath, target), scope: 'drive' };
}
