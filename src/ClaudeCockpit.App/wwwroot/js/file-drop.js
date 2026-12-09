// file-drop.js – Dateien und Text ins Terminal ziehen wie in Windows Terminal
// Zweck: installFileDrop(target, { accepts, postFiles, pasteText }) hängt dragenter/dragover/drop an target (in der
//        Seite: document). dropContent(dataTransfer) entscheidet, was abgelegt wurde. Reines Modul: Ziel und
//        Rückrufe kommen als Parameter; main.js schickt die Dateien mit chrome.webview.postMessageWithAdditionalObjects
//        an den Host, der die Pfade aus CoreWebView2File.Path liest und wie WT formatiert (DropText.Format) als
//        „paste“ zurückschickt (referenz/2026-10-20-stufe1-vorklaerungen.md, Abschnitt 2).
// Stand: 2026-11-20

/** Enthält der Vorgang Dateien? (beim dragover nur an types erkennbar) */
function carriesFiles(dataTransfer) {
  if (!dataTransfer) return false;
  if (dataTransfer.files && dataTransfer.files.length > 0) return true;
  const types = dataTransfer.types;
  if (!types) return false;
  for (let i = 0; i < types.length; i++) if (types[i] === 'Files') return true;
  return false;
}

/**
 * Was wurde abgelegt?
 * @param {DataTransfer | null} dataTransfer
 * @returns {{ files: FileList } | { text: string } | null}
 */
export function dropContent(dataTransfer) {
  if (!dataTransfer) return null;
  const files = dataTransfer.files;
  if (files && files.length > 0) return { files };
  const text = typeof dataTransfer.getData === 'function' ? dataTransfer.getData('text/plain') : '';
  return typeof text === 'string' && text !== '' ? { text } : null;
}

/**
 * Rückrufe für das eine installFileDrop des Hauptfensters: nur über dem Terminal (main.js).
 * @param {{ terminalHost: { contains: (node: unknown) => boolean } | null,
 *           getTerminal: () => ({ pasteText: (text: string) => void } | null), webview?: any, term?: string }} options
 * @returns {{ accepts: (node: unknown) => boolean, postFiles: (files: FileList) => void, pasteText: (text: string) => void }}
 */
export function terminalDropHandlers({ terminalHost, getTerminal, webview = null, term = 'main' }) {
  return {
    accepts: node => !!getTerminal() && !!terminalHost && terminalHost.contains(node),
    postFiles: files => {
      if (!webview || typeof webview.postMessageWithAdditionalObjects !== 'function') return;
      webview.postMessageWithAdditionalObjects(JSON.stringify({ type: 'drop-files', term }), files);
    },
    pasteText: value => {
      const terminal = getTerminal();
      if (terminal) terminal.pasteText(value);
    },
  };
}

/**
 * @param {{ addEventListener: (type: string, listener: (ev: DragEvent) => void) => void }} target
 * @param {{ accepts: (node: EventTarget) => boolean, postFiles: (files: FileList) => void,
 *           pasteText: (text: string) => void }} handlers
 */
export function installFileDrop(target, { accepts, postFiles, pasteText }) {
  const onDragOver = ev => {
    if (accepts(ev.target)) {
      ev.preventDefault();
      if (ev.dataTransfer) ev.dataTransfer.dropEffect = 'copy';
    } else if (carriesFiles(ev.dataTransfer)) {
      ev.preventDefault();
      ev.dataTransfer.dropEffect = 'none';
    }
  };
  target.addEventListener('dragenter', onDragOver);
  target.addEventListener('dragover', onDragOver);
  target.addEventListener('drop', ev => {
    if (!accepts(ev.target)) {
      if (carriesFiles(ev.dataTransfer)) ev.preventDefault();
      return;
    }
    ev.preventDefault();
    const content = dropContent(ev.dataTransfer);
    if (!content) return;
    if (content.files) postFiles(content.files);
    else pasteText(content.text);
  });
}
