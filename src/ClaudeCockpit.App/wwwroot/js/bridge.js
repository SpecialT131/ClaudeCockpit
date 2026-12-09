// bridge.js – Bridge zwischen Oberfläche und Host
// Zweck: send(type, fields) schreibt eine Nachricht als JSON-Text mit „type“ zuerst; on(type, handler) meldet einen
//        Empfänger an; receive(data) verteilt eine Nachricht des Hosts. Reines Modul: kennt weder chrome.webview noch
//        das DOM – page-entry.js übergibt für jede Seite (main.js, agents-main.js) die Sendefunktion
//        (chrome.webview.postMessage) und ruft receive aus dem Ereignis „message“ auf.
// Stand: 2026-12-06

import { createLogThrottle } from './log-throttle.js';

/** Kennung des Hauptterminals. */
export const MAIN_TERM = 'main';

/** Terminal einer Nachricht: fehlt, null oder leer → „main“. */
export function termOf(message) {
  const term = message ? message.term : undefined;
  return typeof term === 'string' && term.length > 0 ? term : MAIN_TERM;
}

/**
 * @param {(json: string) => void} post Sendefunktion (in der Seite: chrome.webview.postMessage)
 * @param {{ now?: () => number }} [options] Uhr für die Grenze der log-Zeilen (Standard Date.now)
 */
export function createBridge(post, { now = () => Date.now() } = {}) {
  const handlers = new Map();
  const admitLog = createLogThrottle();

  function send(type, fields) {
    const message = { type };
    if (fields) {
      for (const key of Object.keys(fields)) {
        if (key !== 'type') message[key] = fields[key];
      }
    }
    post(JSON.stringify(message));
  }

  function log(level, text) {
    try {
      const line = admitLog(`${level}:${text}`, String(text), now());
      if (line !== null) send('log', { level, text: line });
    } catch {
      // Ohne Host gibt es kein Log; nicht weiter werfen.
    }
  }

  function on(type, handler) {
    let list = handlers.get(type);
    if (!list) {
      list = [];
      handlers.set(type, list);
    }
    list.push(handler);
    return () => {
      const index = list.indexOf(handler);
      if (index >= 0) list.splice(index, 1);
    };
  }

  function receive(data) {
    let message = data;
    if (typeof data === 'string') {
      try {
        message = JSON.parse(data);
      } catch {
        log('warn', `Ungültige Nachricht vom Host (kein JSON, Länge ${data.length}).`); // de: Protokoll
        return;
      }
    }
    if (!message || typeof message !== 'object' || typeof message.type !== 'string') {
      log('warn', 'Nachricht vom Host ohne „type“ verworfen.'); // de: Protokoll
      return;
    }
    const list = handlers.get(message.type);
    if (!list) return;
    for (const handler of list.slice()) {
      try {
        handler(message);
      } catch (err) {
        log('error', `Fehler bei Nachricht „${message.type}“: ${describeError(err)}`); // de: Protokoll
      }
    }
  }

  return { send, on, receive, log };
}

function describeError(err) {
  if (err && typeof err === 'object') {
    const name = typeof err.name === 'string' ? err.name : 'Error';
    const text = typeof err.message === 'string' ? err.message : String(err);
    return `${name}: ${text}`;
  }
  return String(err);
}
