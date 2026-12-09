// markdown-images.js – Bildspeicher der Markdown-Vorschau eines Reiters
// Zweck: createMarkdownImages({ tab, send, resolve }) hält die Bilder der Markdown-Ansicht eines Vorschau-Reiters:
//        Anfragen preview-image beim Host mit einer eigenen Kennung je Anfrage, Zuordnung der Antworten, Blob-URLs aus
//        den Base64-Daten, Zwischenspeicher je Datei (pathKey) und Freigabe. preview-pane.js ruft keep bei jedem neuen
//        render, need für jedes Bild des geladenen Dokuments (onImageNeeded der Ansicht, markdown-view.js), answer für
//        jede Antwort des Hosts (Nachricht preview-image) und dispose beim Schließen des Reiters. Nicht rein: URL, Blob
//        und atob des Browsers (Tests: MarkdownImagesTests mit Schein-Objekten).
// Stand: 2026-12-06

import { pathKey } from './file-kinds.js';
import { IMAGE_MIMES, MAX_IMAGES_PER_DOC } from './markdown-render.js';
import { previewTexts as T } from './texts/preview.js';

/** Gründe eines nicht geladenen Bildes. */
export const IMAGE_REASONS = Object.freeze({
  denied: T.images.outsideRoot,
  missing: T.images.missing,
  unsupported: T.images.unsupported,
  'too-large': T.images.tooLarge,
});

/** Höchstens so viele Bytes Bilddaten hält der Zwischenspeicher je Reiter. Darüber zeigt die Seite Bilder, ohne sie zu behalten. */
export const IMAGE_CACHE_MAX_BYTES = 20 * 1024 * 1024;

const OUTSIDE = { drive: T.images.outsideDrive, root: T.images.outsideRoot };
const UNKNOWN_STATE = T.images.unknownState;
const INVALID_DATA = T.images.invalidData;

/** Bytes aus Base64 (Antwort preview-image); wirft bei ungültigen Daten. */
function bytesOf(data) {
  if (typeof data !== 'string' || data === '') throw new TypeError('keine Bilddaten'); // de: Programmierfehler
  const binary = atob(data);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  return bytes;
}

/**
 * @param {{ tab: string, send: (type: string, fields: object) => void,
 *           resolve: (src: string) => { path: string | null, scope: 'drive' | 'root' }, maxCacheBytes?: number }} options
 *        maxCacheBytes nur für Tests (Standard IMAGE_CACHE_MAX_BYTES)
 */
export function createMarkdownImages({ tab, send, resolve, maxCacheBytes = IMAGE_CACHE_MAX_BYTES }) {
  const cache = new Map(); // pathKey → { url, bytes } (nur Bilder des aktuellen render, zusammen ≤ maxCacheBytes)
  let cacheBytes = 0;
  let transient = []; // gezeigte, nicht behaltene Blob-URLs (über der Grenze); frei beim nächsten keep bzw. dispose
  const requests = new Map(); // Kennung der Anfrage (i<n>) → pathKey
  const asked = new Set(); // pathKeys mit offener Anfrage (dieselbe Datei nur einmal)
  let wanted = new Map(); // pathKey → Kennungen (I<n>) der Bilder im Dokument, die auf die Antwort warten
  let needed = new Set(); // pathKeys, die das aktuelle render braucht (keep)
  let seq = 0;

  const targetOf = src => {
    const target = resolve(src);
    return target && typeof target.path === 'string' ? { path: target.path, reason: '' } : { path: null, reason: OUTSIDE[target && target.scope] ?? OUTSIDE.drive };
  };

  /** Schlüssel (pathKey) der Bilder, die ein Ergebnis anfragt (höchstens MAX_IMAGES_PER_DOC). */
  function keysOf(rendered) {
    const keys = new Set();
    for (const image of (rendered && Array.isArray(rendered.images) ? rendered.images : []).slice(0, MAX_IMAGES_PER_DOC)) {
      const { path } = targetOf(image.src);
      if (path !== null) keys.add(pathKey(path));
    }
    return keys;
  }

  function revokeTransient() {
    for (const url of transient) URL.revokeObjectURL(url);
    transient = [];
  }

  return {
    /** Neues render: Bilder des alten Dokuments vergessen, nicht mehr gebrauchte Blobs freigeben. */
    keep(rendered) {
      wanted = new Map();
      needed = keysOf(rendered);
      revokeTransient();
      for (const [key, entry] of cache) {
        if (needed.has(key)) continue;
        URL.revokeObjectURL(entry.url);
        cacheBytes -= entry.bytes;
        cache.delete(key);
      }
    },

    /** Bild des geladenen Dokuments: aus dem Zwischenspeicher, sonst preview-image an den Host (gleiche Datei einmal). */
    need(view, image) {
      if (!view || !image) return;
      const { path, reason } = targetOf(image.src);
      if (path === null) {
        view.setImage(image.id, null, reason);
        return;
      }
      const key = pathKey(path);
      const cached = cache.get(key);
      if (cached) {
        view.setImage(image.id, cached.url, '');
        return;
      }
      let ids = wanted.get(key);
      if (!ids) wanted.set(key, (ids = new Set()));
      ids.add(image.id);
      if (asked.has(key)) return;
      asked.add(key);
      const id = `i${++seq}`;
      requests.set(id, key);
      send('preview-image', { tab, id, path });
    },

    /**
     * Antwort preview-image: Blob-URL (nur Formate aus IMAGE_MIMES) für alle Bilder dieser Datei, sonst der Grund.
     * Behalten wird nur, was das aktuelle render braucht, bis maxCacheBytes je Reiter; ohne Bild, das wartet, und
     * ohne Platz im Zwischenspeicher entsteht kein Blob.
     */
    answer(message, view) {
      const key = message ? requests.get(message.id) : undefined;
      if (key === undefined) return;
      requests.delete(message.id);
      asked.delete(key);
      const ids = wanted.get(key) ?? new Set();
      wanted.delete(key);
      const show = !!view && ids.size > 0;
      let url = null;
      let reason = '';
      if (message.state !== 'ok') {
        reason = IMAGE_REASONS[message.state] ?? UNKNOWN_STATE;
      } else if (!IMAGE_MIMES.includes(message.mime)) {
        reason = IMAGE_REASONS.unsupported;
      } else {
        let bytes = null;
        try {
          bytes = bytesOf(message.data);
        } catch {
          reason = INVALID_DATA;
        }
        if (bytes) {
          const keepIt = needed.has(key) && cacheBytes + bytes.length <= maxCacheBytes;
          if (!keepIt && !show) return;
          url = URL.createObjectURL(new Blob([bytes], { type: message.mime }));
          if (keepIt) {
            cache.set(key, { url, bytes: bytes.length });
            cacheBytes += bytes.length;
          } else {
            transient.push(url);
          }
        }
      }
      if (show) for (const id of ids) view.setImage(id, url, reason);
    },

    /** Schließen des Reiters: alle Blobs freigeben. */
    dispose() {
      for (const entry of cache.values()) URL.revokeObjectURL(entry.url);
      cache.clear();
      cacheBytes = 0;
      revokeTransient();
      requests.clear();
      asked.clear();
      wanted = new Map();
      needed = new Set();
    },
  };
}
