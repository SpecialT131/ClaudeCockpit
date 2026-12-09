// preview-pane.js – Vorschau-Reiter in #preview-layer
// Zweck: createPreviewPane(layer, options) legt je Vorschau-Reiter ein article.preview an – Kopfzeile, Suchleiste,
//        Hinweiszeile und Inhalt –, fordert den Inhalt beim Host an (preview-open), gibt ihn beim Schließen frei
//        (preview-close), ordnet die Antworten zu und wählt die Ansicht: Text über text-view.js (Zeilennummern,
//        Markierung, Lesestelle), gerendertes Markdown im Sandbox-Rahmen über markdown-view.js, „Änderungen“ über changes-view.js, die Suche im Reiter über preview-find.js. Welche Datei welcher Reiter ist und welcher
//        sichtbar ist, entscheidet view-tabs.js; die Aufbereitung (Zeilen, Einfärbung, Suche, Lesestelle, Blöcke der
//        Änderungen) kommt rein aus preview-text.js, das HTML des Markdowns aus markdown-render.js (renderer).
// Stand: 2026-12-06

import { appendBreakable, bindRadioKeys, el, onPress, setAttr, setHidden, setText, syncRadios } from './dom.js';
import { ICONS, icon } from './icons.js';
import { baseName, fileKind, pathKey, resolveFileTarget, textFlavor, viewMode } from './file-kinds.js';
import { changeSources, changeView, truncationNote } from './preview-text.js';
import { createTextView } from './text-view.js';
import { createGitState, createSourceSwitch, drawChangeBlocks } from './changes-view.js';
import { clearPreviewHighlights, createPreviewFind } from './preview-find.js';
import { focusIsNowhere } from './pointer-focus.js';
import { anchorFor } from './markdown-render.js';
import { createMarkdownView } from './markdown-view.js';
import { createMarkdownImages } from './markdown-images.js';
import { MAX_LINE, dockState, requestPos } from './preview-dock-state.js';
import { previewTexts as T } from './texts/preview.js';
import { agentDetailTexts as D } from './texts/agent-detail.js';

// Art-Symbol im Kopf des Vorschaufensters (look.headIcon; Name in ICONS) nach fileKind wie in view-tabs.js; alles andere „text“.
const HEAD_ICONS = { doc: 'markdown', program: 'program' };

const COPIED_MS = 1500;
/** Stufe der Hinweiszeile → Name in ICONS. */
export const NOTE_ICONS = Object.freeze({ info: 'info', warn: 'warn', error: 'error' });
const NO_SOURCE = T.pane.noSource;
const MARKDOWN_TOO_LARGE = T.pane.markdownTooLarge;
const MARKDOWN_FAILED = T.pane.markdownFailed;
// Hinweis zu einem Datei-Link, der sich nicht auflösen lässt (resolveFileTarget, scope).
const LINK_OUT = { drive: T.pane.linkOutDrive, root: T.pane.linkOutRoot };
const EDIT_TITLE = D.openInEditor;
const EDIT_TITLE_TOP_LINE = T.pane.editTopLine;
const EDIT_TITLE_CHANGE = T.pane.editChange;

const validLine = line => (Number.isInteger(line) && line >= 1 && line <= MAX_LINE ? line : null);
const validText = text => (typeof text === 'string' && text !== '' ? text : null);
const isText = view => !!view && view.type === 'text';
const isMarkdown = view => !!view && view.type === 'markdown';

/** Hinweis zu einer Antwort preview; null = kein Hinweis. */
function noteFor(message, hasContent) {
  const reason = validText(message.reason) ?? T.pane.reasonUnknown;
  switch (message.state) {
    case 'ok':
      if (message.binary) return { level: 'info', text: T.pane.binary, actions: ['edit', 'reveal'] };
      if (!validText(message.text)) return { level: 'info', text: T.pane.empty, actions: [] };
      return message.truncated ? { level: 'info', text: truncationNote(message), actions: [] } : null;
    case 'missing':
      return hasContent
        ? { level: 'warn', text: T.pane.gone, actions: ['edit'] }
        : { level: 'warn', text: T.pane.notFound, actions: ['edit'] };
    case 'denied':
      return { level: 'warn', text: T.pane.denied({ reason }), actions: ['edit'] };
    default:
      return { level: 'error', text: T.pane.failed({ reason }), actions: ['edit'] };
  }
}

/**
 * @param {HTMLElement} layer section#preview-layer
 * @param {{ send: (type: string, fields: object) => void, openPath?: Function, formatTime?: (at: string) => string,
 *           requestDiff?: (source: string, path: string) => void, onKey?: (ev: KeyboardEvent) => void,
 *           onPointerDown?: () => void, renderer?: { render: (text: string) => object } | null,
 *           root?: () => string | null, log?: (level: string, text: string) => void,
 *           dock?: { text: string, title: string, label: string, onPress: (id: string) => void } | null }} options
 */
export function createPreviewPane(layer, {
  send, openPath, formatTime, requestDiff, onKey, onPointerDown, renderer = null, root, log, dock = null,
  sessionSource = true, surface = null, look = null,
} = {}) {
  const split = !!look && look.title === 'split';
  const icons = look && look.icons && typeof look.icons === 'object' ? look.icons : null;
  const iconClass = look && typeof look.iconClass === 'string' && look.iconClass !== '' ? look.iconClass : 'preview__icon';
  // look.noteActions false: die Hinweiszeile trägt keine Knöpfe – der Kopf hat dieselben.
  const noteActions = !(look && look.noteActions === false);
  // look.editGate: kein „Im Editor öffnen“ im Kopf, solange die Datei fehlt (request.canOpen false, Zustand missing).
  const editGate = !!look && look.editGate === true;
  // look.headIcon: Art-Symbol 20 vor dem Namen; Hauptfenster und Zentrale setzen es nicht.
  const headIcon = !!look && look.headIcon === true;
  // look.highlight: request.highlight markiert den Suchtext passiv; ohne die Option wirkt das Feld nicht.
  const passive = !!look && look.highlight === true;
  const records = new Map(); // id → Reiter (siehe openTab)
  let shownId = null;
  let workfiles = new Map();
  const git = createGitState(); // letzte Nachricht git

  const post = (type, fields) => {
    if (send) send(type, fields);
  };
  const visible = record => shownId === record.id && !layer.hidden;
  // Ansicht mit Inhalt; die Markdown-Ansicht erst nach dem load ihres Rahmens (vorbelegte Suche, Sprungmarke).
  const ready = record => !!record.view && (!isMarkdown(record.view) || record.view.loaded);

  /** Wechselt die Ansicht des Reiters; eine Markdown-Ansicht, die geht, gibt ihren Rahmen frei. */
  function setView(record, view) {
    const old = record.view;
    if (isMarkdown(old) && old !== view) old.dispose();
    record.view = view;
    // Im Rahmen fokussiert die Ansicht selbst (Tab führt direkt in den Rahmen, kein zweiter Halt am Inhalt).
    setAttr(record.body, 'tabindex', isMarkdown(view) ? '-1' : '0');
    // „Im Editor öffnen“ geht nur in der Text-Ansicht an die oberste sichtbare Zeile (Markdown: Zeile 1, „Änderungen“:
    // Zeile des neuesten Patches; 8C, Punkt 4).
    const changes = !!view && view.type === 'changes';
    setAttr(record.editButton, 'title', isText(view) ? EDIT_TITLE_TOP_LINE : changes ? EDIT_TITLE_CHANGE : EDIT_TITLE);
  }

  /** Fokus in den Inhalt: in den Rahmen der Markdown-Ansicht, sonst in .preview__body. */
  function focusContent(record) {
    if (isMarkdown(record.view)) record.view.focus();
    else record.body.focus({ preventScroll: true });
  }

  /** Workfile des Reiters: zuerst unter dem aktuellen Pfad, sonst unter einer früheren Schreibweise. */
  function workfileOf(record) {
    const current = workfiles.get(pathKey(record.path));
    if (current) return current;
    for (const key of record.keys) {
      const entry = workfiles.get(key);
      if (entry) return entry;
    }
    return undefined;
  }

  // ---------- Kopfzeile ----------

  function headerText(record) {
    if (record.relPath !== undefined) return record.relPath ?? record.path;
    const entry = workfileOf(record);
    return entry && typeof entry.relPath === 'string' && entry.relPath !== '' ? entry.relPath : record.path;
  }

  /** Text mit Umbruchstellen, nur bei Änderung neu gesetzt. */
  function setBreakable(node, text) {
    if (node.textContent === text) return;
    node.replaceChildren();
    appendBreakable(node, text);
  }

  /** look.title 'split' (Zentrale): Name über dem Ordner; der Ordner ist der Pfad der Kopfzeile ohne den Namen. */
  function setHeaderText(record) {
    const text = headerText(record);
    if (!split) {
      setText(record.pathText, text);
      return;
    }
    const trimmed = text.replace(/[\\/]+$/, '');
    const cut = Math.max(trimmed.lastIndexOf('\\'), trimmed.lastIndexOf('/'));
    setBreakable(record.pathName, trimmed.slice(cut + 1));
    setBreakable(record.pathDir, cut > 0 ? trimmed.slice(0, cut) : '');
    setHidden(record.pathDir, cut <= 0);
  }

  /** Quellen der „Änderungen“ dieses Reiters: Sitzung, „Gegen HEAD“, beide. */
  function sourcesOf(record) {
    return changeSources({
      hasChanges: record.hasChanges, gitOk: git.ok, gitKind: git.kindOf([pathKey(record.path), ...record.keys]),
      current: record.diffSource,
    });
  }

  function renderHeader(record) {
    setHeaderText(record);
    syncEdit(record);
    setAttr(record.pathText, 'title', record.path);
    const sources = sourcesOf(record);
    // „Datei nicht gefunden.“ (missing ohne Inhalt): nichts zum Umschalten.
    const nothing = !!record.preview && record.preview.state === 'missing' && !record.content;
    const canSwitch = record.kind !== 'program' && !nothing && (record.hasChanges || record.mode === 'changes' || sources.offer);
    setHidden(record.switchGroup, !canSwitch);
    syncRadios([record.switchPreview, record.switchChanges], record.mode === 'preview' ? 0 : 1);
    record.sources.render({ shown: record.mode === 'changes' && sources.both, source: record.diffSource });
  }

  /** look.editGate: „Im Editor öffnen“ im Kopf nur, solange es die Datei gibt (gelöscht: canOpen false; fehlt: missing). */
  function syncEdit(record) {
    if (!editGate) return;
    const gone = record.request.canOpen === false || (!!record.preview && record.preview.state === 'missing');
    setHidden(record.editButton, gone);
  }

  // ---------- Hinweiszeile ----------

  function setNote(record, note) {
    const { noteRow, noteSymbol, noteText, noteEdit, noteReveal } = record;
    setHidden(noteRow, !note);
    if (!note) return;
    noteRow.dataset.level = note.level;
    setText(noteSymbol, ICONS[NOTE_ICONS[note.level] ?? NOTE_ICONS.info]);
    setText(noteText, note.text);
    setHidden(noteEdit, !noteActions || !note.actions.includes('edit'));
    setHidden(noteReveal, !noteActions || !note.actions.includes('reveal'));
  }

  // ---------- Lesestelle ----------

  /** Lesestelle aus dem sichtbaren Bildlauf (Text: text-view.js). */
  function livePos(record) {
    const { body, view } = record;
    if (isText(view)) return view.position();
    return { kind: 'top', top: body.scrollTop, left: body.scrollLeft };
  }

  // Die Markdown-Ansicht merkt ihre Lesestelle selbst (auch verdeckt, markdown-view.js).
  const currentPos = record => (isMarkdown(record.view) ? record.view.position() : visible(record) ? livePos(record) : record.pos);

  function applyPos(record, pos) {
    const { body, view } = record;
    if (isMarkdown(view)) {
      // Die Markdown-Ansicht merkt ihre Lesestelle selbst (Pixel im Rahmen, auch verdeckt) und setzt beim Zeigen die
      // gemerkte bzw. eine gewünschte Sprungmarke. record.pos gehört zu Text und „Änderungen“ (Zeilen, Bildlauf von
      // .preview__body) und gilt hier nie.
      view.restore(null);
      return;
    }
    if (!pos) return;
    if (isText(view)) {
      view.restore(pos);
    } else if (pos.kind === 'end') {
      body.scrollTop = body.scrollHeight;
    } else {
      body.scrollTop = pos.top ?? 0;
      body.scrollLeft = pos.left ?? 0;
    }
  }

  /**
   * Neu zeichnen, ohne den Fokus ins Nichts fallen zu lassen: lag er im Reiter und ist sein Element danach entfernt
   * oder verborgen (focusIsNowhere), geht er in den Inhalt.
   */
  function keepingFocus(record, draw) {
    const had = record.root.contains(document.activeElement);
    draw();
    if (!had) return;
    // Neuer Rahmen (Markdown): lag der Fokus im Inhalt, geht er in den Rahmen, sonst erreichen die Tasten ihn nicht.
    if (focusIsNowhere(document) || (isMarkdown(record.view) && document.activeElement === record.body)) focusContent(record);
  }

  /** Setzt die Lesestelle; ein verdeckter Reiter nimmt sie beim nächsten Zeigen ein. */
  function placeAt(record, pos) {
    record.pos = pos;
    if (visible(record)) applyPos(record, pos);
  }

  // ---------- Text ----------

  /** Inhalts-Reiter zeichnen (Vorschau): Zustand, Hinweis, Text, Lesestelle, Sprung, Suche. */
  function drawPreview(record, { restore = null } = {}) {
    const message = record.preview;
    if (!message) {
      setNote(record, null);
      showPlaceholder(record, 'Lade …');
      return;
    }
    const hasText = message.state === 'ok' && !message.binary && validText(message.text) !== null;
    if (hasText) record.content = message;
    else if (message.state === 'ok' || message.state === 'denied') record.content = null; // missing, error: Inhalt bleibt
    const content = record.content;
    const stateNote = noteFor(message, !!content);
    if (!content) {
      setNote(record, stateNote);
      setView(record, null);
      record.body.replaceChildren();
      record.find.refresh();
      return;
    }
    const markdown = markdownOf(record, content);
    if (markdown && markdown.rendered) {
      setNote(record, stateNote);
      drawMarkdown(record, markdown, restore);
      return;
    }
    setNote(record, stateNote ?? (markdown ? markdown.note : null));
    let view = isText(record.view) ? record.view : null;
    const before = view ? currentPos(record) : restore;
    if (!view) {
      view = createTextView(record.body, { flavor: record.flavor, markNumber: !!look && look.markNumber === true });
      view.mark(record.markLine);
      setView(record, view);
    }
    const changed = view.render(content);
    let pos = null;
    if (record.pendingLine !== null) {
      record.markLine = record.pendingLine;
      record.pendingLine = null;
      view.mark(record.markLine);
      pos = { kind: 'line', line: record.markLine };
    } else if (changed) {
      // Erstes Zeichnen: die Lesestelle der Anfrage, sonst oben bzw. Log am Ende.
      pos = before ?? record.initialPos ?? (record.flavor === 'log' ? { kind: 'end' } : { kind: 'top', top: 0, left: 0 });
    }
    record.initialPos = null;
    if (pos) placeAt(record, pos);
    record.find.refresh();
    applyPendingQuery(record);
  }

  function showPlaceholder(record, text) {
    setView(record, null);
    record.body.replaceChildren(el('p', { className: 'preview__placeholder', text }));
  }

  // ---------- Markdown ----------

  /**
   * Gerendertes Markdown für den Inhalt oder null (kein Renderer, keine Doku). Gleicher Text → das gemerkte Ergebnis.
   * Zu groß → Text mit Hinweis; eine Ausnahme des Renderers
   * zeigt die Datei ebenfalls als Text (Protokoll nur mit dem Namen der Ausnahme, nie mit dem Inhalt).
   * @returns {{ text: string, rendered?: object, note?: { level: string, text: string, actions: string[] } } | null}
   */
  function markdownOf(record, content) {
    if (!renderer || typeof renderer.render !== 'function' || fileKind(record.path) !== 'doc' || content.binary) return null;
    const tooLarge = { text: content.text, note: { level: 'info', text: MARKDOWN_TOO_LARGE, actions: [] } };
    const mode = viewMode({ path: record.path, binary: content.binary, truncated: content.truncated, totalBytes: content.totalBytes });
    if (mode !== 'markdown') return tooLarge; // über 512 KiB oder gekürzt (der Hinweis der Kürzung geht vor)
    if (record.markdown && record.markdown.text === content.text) return record.markdown;
    let result;
    try {
      const rendered = renderer.render(content.text);
      result = rendered && !rendered.tooLarge ? { text: content.text, rendered } : tooLarge;
    } catch (err) {
      const name = err && typeof err.name === 'string' && err.name !== '' ? err.name : typeof err;
      if (log) log('error', `Markdown konnte nicht dargestellt werden (${name}).`); // de: Protokoll
      result = { text: content.text, note: { level: 'warn', text: MARKDOWN_FAILED, actions: [] } };
    }
    record.markdown = result;
    return result;
  }

  /**
   * Zeigt gerendertes Markdown im Rahmen des Reiters. Neuer Rahmen: sandbox (ohne allow-scripts) → srcdoc → einhängen; danach derselbe Rahmen mit neuem srcdoc und
   * gehaltener Lesestelle (13.8.3). Gleicher Text: nichts neu.
   */
  function drawMarkdown(record, markdown, restore) {
    let view = isMarkdown(record.view) ? record.view : null;
    if (view && record.renderedText === markdown.text) {
      record.find.refresh();
      return;
    }
    record.rendered = markdown.rendered;
    record.renderedText = markdown.text;
    record.images.keep(markdown.rendered);
    if (view) {
      if (!view.show(markdown.rendered, { keepScroll: true })) frameRefused(record, markdown);
      return;
    }
    const frame = el('iframe', { className: 'md-frame', attrs: { sandbox: 'allow-same-origin', title: T.pane.frameTitle({ name: record.name }) } });
    view = createMarkdownView(frame, {
      onLink: link => followLink(record, view, link),
      onImageNeeded: image => { if (record.view === view) record.images.need(view, image); },
      onKey,
      onPointerDown,
      onLoad: () => markdownLoaded(record, view),
      surface,
    });
    if (!view.show(markdown.rendered)) {
      view.dispose(); // nie eingehängt
      frameRefused(record, markdown);
      return;
    }
    setView(record, view);
    record.body.replaceChildren(frame);
    // Lesestelle der Anfrage nur in Pixeln; Zeilen der Text-Ansicht gelten im Rahmen nicht.
    const initial = record.initialPos && record.initialPos.kind === 'top' ? record.initialPos : null;
    record.initialPos = null;
    const start = restore ?? initial;
    if (start) view.restore(start);
    record.find.refresh();
  }

  /**
   * Der Rahmen trägt die Sandbox nicht: kein srcdoc, die Datei als
   * Text mit dem Hinweis wie bei einer Ausnahme, Protokoll ohne Inhalt. Kommt mit dem Rahmen aus drawMarkdown nicht vor.
   */
  function frameRefused(record, markdown) {
    if (log) log('error', 'Rahmen der Markdown-Vorschau ohne Sandbox – Markdown als Text.'); // de: Protokoll
    record.markdown = { text: markdown.text, note: { level: 'warn', text: MARKDOWN_FAILED, actions: [] } };
    record.renderedText = null;
    drawPreview(record);
  }

  /** Nach dem load des Rahmens: Sprungmarke aus der Anfrage, laufende Suche neu, vorbelegte Suche. */
  function markdownLoaded(record, view) {
    if (record.view !== view) return;
    if (record.pendingAnchor !== null) {
      const anchor = record.pendingAnchor;
      record.pendingAnchor = null;
      view.scrollToAnchor(anchorFor(record.rendered, anchor));
    }
    record.find.refresh();
    applyPendingQuery(record);
  }

  /** Ziel eines Links oder Bildes: relativ zur Datei, Wurzel-Link gegen den Arbeitsordner (resolveFileTarget). */
  const targetOf = (record, target) => resolveFileTarget(record.path, root ? root() : null, target);

  function followLink(record, view, link) {
    if (record.view !== view || !link) return;
    if (link.kind === 'anchor') {
      view.scrollToAnchor(anchorFor(record.rendered, link.fragment));
    } else if (link.kind === 'web') {
      post('open-link', { uri: link.target }); // der Host prüft mit UrlPolicy
    } else if (link.kind === 'file') {
      const { path, scope } = targetOf(record, link.target);
      if (path === null) {
        setNote(record, { level: 'warn', text: LINK_OUT[scope], actions: [] });
        return;
      }
      if (openPath) openPath(validText(link.fragment) ? { path, anchor: link.fragment } : { path });
    }
  }

  // ---------- Änderungen ----------

  function requestChanges(record, { placeholder = true } = {}) {
    if (placeholder) {
      setNote(record, null);
      showPlaceholder(record, T.pane.loadingChanges);
      record.find.refresh();
    }
    if (record.diffSource === 'session' && sessionSource) {
      post('file-changes', { path: record.path });
    } else if (typeof requestDiff === 'function') {
      if (record.diffSource === 'head') record.headVersion = git.version; // neu erst bei einer neuen git-version
      requestDiff(record.diffSource, record.path);
    } else {
      drawChanges(record, { blocks: [], note: NO_SOURCE, empty: true });
    }
  }

  /** Zeichnet eine Darstellung { blocks, note, empty, level } jeder Quelle (changes-view.js) und hält die Lesestelle. */
  function drawChanges(record, view) {
    if (!view || typeof view !== 'object') return;
    const before = record.view && record.view.type === 'changes' ? currentPos(record) : null;
    const drawn = drawChangeBlocks(record.body, view, { onEdit: line => post('open-file', { path: record.path, line }),
      look: look && look.changes && typeof look.changes === 'object' ? look.changes : null });
    setNote(record, drawn.note);
    setView(record, { type: 'changes', lines: drawn.lines, blocks: drawn.blocks, findSource: drawn.findSource });
    placeAt(record, before ?? record.initialPos ?? { kind: 'top', top: 0, left: 0 });
    record.initialPos = null;
    record.find.refresh();
    applyPendingQuery(record); // vorbelegte Suche (Abdocken mit offener Suche in „Änderungen“)
  }

  /** Quelle der „Änderungen“ wählen. */
  function selectSource(record, source) {
    if (!sessionSource && source === 'session') return;
    if (source === record.diffSource && record.mode === 'changes') return;
    record.diffSource = source;
    if (record.mode !== 'changes') {
      setMode(record, 'changes');
      return;
    }
    renderHeader(record);
    requestChanges(record);
  }

  /** Ansicht des Reiters wechseln: „preview“ oder „changes“ (Programmdateien nur „changes“). */
  function setMode(record, mode, { refresh = false } = {}) {
    const next = record.kind === 'program' ? 'changes' : mode;
    if (next === record.mode && !refresh) return;
    if (record.mode === 'preview' && (isText(record.view) || isMarkdown(record.view))) record.textPos = currentPos(record);
    record.mode = next;
    renderHeader(record);
    if (next === 'changes') {
      requestChanges(record);
    } else {
      setView(record, null);
      drawPreview(record, { restore: record.textPos ?? null });
    }
  }

  // ---------- Suche im Reiter ----------

  /** Oberste sichtbare Zeile bzw. Zeile der Ansicht (für den ersten Treffer „im Blick“). */
  function topLine(record) {
    return isText(record.view) ? record.view.topLine(currentPos(record)) : 1;
  }

  /**
   * Öffnet die vorbelegte Suche. Kam sie mit einer Lesestelle, rollt sie nicht: aktiv
   * ist der erste ganz sichtbare Treffer (preview-find.js, keepView); sonst wie Strg+F zum ersten Treffer im Blick.
   */
  function openPendingQuery(record) {
    const query = record.pendingQuery;
    const keepView = record.queryKeepsView;
    record.pendingQuery = null;
    record.queryKeepsView = false;
    record.find.open(query, { keepView });
  }

  /** Vorbelegte Suche (Inhaltstreffer einer Doku, Abdocken): erst, wenn Inhalt da ist und der Fokus in diesem Reiter liegt. */
  function applyPendingQuery(record) {
    if (record.pendingQuery === null || !ready(record) || !visible(record)) return;
    if (!record.root.contains(document.activeElement)) return;
    openPendingQuery(record);
  }

  // ---------- Reiter ----------

  function editorLine(record) {
    const view = record.view;
    if (record.mode === 'changes') return view && view.type === 'changes' && view.blocks.length > 0 ? validLine(view.blocks[0].line) ?? 1 : 1;
    if (!isText(view)) return 1;
    return view.editorLine(visible(record) ? undefined : record.pos);
  }

  /** Strg+A im Inhalt markiert nur den Inhalt dieses Reiters (sonst die ganze Seite mit Terminal und Seitenleiste). */
  function selectAll(record, ev) {
    if (ev.keyCode !== 0x41 || !ev.ctrlKey || ev.altKey || ev.shiftKey || ev.metaKey) return;
    if (typeof globalThis.getSelection !== 'function') return;
    const selection = globalThis.getSelection();
    if (!selection) return;
    ev.preventDefault();
    selection.selectAllChildren(isText(record.view) ? record.view.textElement : record.body);
  }

  /** Wort eines Knopfs (mit look.icons in span.preview__label, sonst der ganze Knopf) und sein Symbol. */
  function setLabel(button, text, symbol) {
    if (!icons) {
      setText(button, text);
      return;
    }
    setText(button.childNodes[button.childNodes.length - 1], text);
    if (typeof symbol === 'string') setText(button.childNodes[0], symbol);
  }

  function copyPath(record) {
    post('clipboard-write', { text: record.path });
    setLabel(record.copyButton, D.workfiles.copied, icons ? icons.copied : undefined);
    if (record.copyTimer !== null) clearTimeout(record.copyTimer);
    record.copyTimer = setTimeout(() => {
      record.copyTimer = null;
      setLabel(record.copyButton, D.workfiles.copyPath, icons ? icons.copy : undefined);
    }, COPIED_MS);
  }

  function openTab(id, request) {
    const path = request.path;
    const kind = request.kind ?? fileKind(path);
    const name = baseName(path);
    const entry = workfiles.get(pathKey(path));
    const record = {
      id, path, keys: new Set([pathKey(path)]), kind, flavor: textFlavor(path), request: { ...request }, opened: false,
      relPath: undefined,
      preview: null, content: null, view: null, pos: null, textPos: null,
      // Lesestelle beim ersten Zeichnen, danach null.
      initialPos: requestPos(request.pos),
      mode: kind === 'program' || request.view === 'changes' ? 'changes' : 'preview',
      diffSource: sessionSource ? validText(request.diffSource) ?? 'session' : 'head',
      pendingLine: validLine(request.line), pendingQuery: validText(request.query), markLine: null,
      hasChanges: !!(entry && entry.hasChanges === true), lastChanged: entry ? entry.lastChanged ?? null : null,
      copyTimer: null, name, headVersion: null,
      // Markdown: Ergebnis zum Text, gezeigtes Ergebnis, Sprungmarke bis zum load; Bilder in record.images.
      markdown: null, rendered: null, renderedText: null, pendingAnchor: validText(request.anchor),
    };
    // Vorbelegte Suche aus einem Zustand mit Lesestelle (gültige request.pos ohne line: Ab- und Andocken) rollt nicht; ein Inhaltstreffer (query ohne pos) und reveal rollen zum Treffer.
    record.queryKeepsView = record.pendingQuery !== null && record.initialPos !== null && record.pendingLine === null;
    record.images = createMarkdownImages({ tab: id, send: post, resolve: src => targetOf(record, src) });
    // Knöpfe der Kopf- und Hinweiszeile über onPress: die Eingabetaste wirkt einmal, ihre
    // Wiederholungen starten Editor und Explorer nicht noch einmal; der Fokus bleibt in der Vorschau.
    // look.icons: Symbol (aria-hidden) und Wort in span.preview__label; sonst nur das Wort.
    const action = (text, title, handler, symbol) => {
      const node = icons && typeof symbol === 'string'
        ? el('button', { className: 'button preview__action', attrs: { type: 'button', title } },
          el('span', { className: iconClass, attrs: { 'aria-hidden': 'true' }, text: symbol }), el('span', { className: 'preview__label', text }))
        : el('button', { className: 'button preview__action', text, attrs: { type: 'button', title } });
      onPress(node, () => handler());
      return node;
    };
    if (split) {
      record.pathName = el('b', { className: 'preview__name' });
      record.pathDir = el('span', { className: 'preview__dir' });
      record.pathText = el('span', { className: 'preview__path preview__path--split' }, record.pathName, record.pathDir);
    } else {
      record.pathText = el('span', { className: 'preview__path' });
    }
    const showChanges = () => {
      // Aus der Vorschau mit der passenden Quelle.
      if (record.mode !== 'changes') record.diffSource = sourcesOf(record).source;
      setMode(record, 'changes');
    };
    record.switchPreview = el('button', {
      className: 'preview__switch-button', text: T.pane.previewText,
      attrs: { type: 'button', role: 'radio', 'aria-checked': 'false', tabindex: '-1' }, on: { click: () => setMode(record, 'preview') },
    });
    record.switchChanges = el('button', {
      className: 'preview__switch-button', text: T.pane.changesText,
      attrs: { type: 'button', role: 'radio', 'aria-checked': 'false', tabindex: '-1',
        title: sessionSource ? T.pane.changesTitleSession : T.pane.changesTitleHead },
      on: { click: showChanges },
    });
    record.switchGroup = el('div', { className: 'preview__switch', attrs: { role: 'radiogroup', 'aria-label': T.pane.viewLabel } },
      record.switchPreview, record.switchChanges);
    // Pfeile, Pos1 und Ende wählen beim Bewegen wie ein Klick.
    bindRadioKeys([record.switchPreview, record.switchChanges], at => (at === 0 ? setMode(record, 'preview') : showChanges()));
    record.sources = createSourceSwitch({ onSelect: source => selectSource(record, source), session: sessionSource });
    const edit = () => post('open-file', { path: record.path, line: editorLine(record) });
    const reveal = () => post('reveal-file', { path: record.path });
    record.copyButton = action(D.workfiles.copyPath, T.pane.copyTitle, () => copyPath(record), icons ? icons.copy : undefined);
    setAttr(record.copyButton, 'aria-live', 'polite');
    record.editButton = action(D.openInEditor, EDIT_TITLE, edit, icons ? icons.edit : undefined);
    // „Abdocken“ bzw. „Andocken“ als letzter Knopf; ohne dock keiner. onPress: die gehaltene
    // Eingabetaste dockt einmal ab.
    let dockButton = null;
    if (dock && typeof dock === 'object') {
      // Symbol (aria-hidden) und Wort getrennt; ohne bekanntes Symbol nur das Wort.
      const dockIcon = typeof dock.icon === 'string' && Object.prototype.hasOwnProperty.call(ICONS, dock.icon) ? icon(dock.icon) : null;
      dockButton = el('button', {
        className: 'button preview__action preview__dock',
        attrs: { type: 'button', title: dock.title, 'aria-label': dock.label },
      }, dockIcon, el('span', { className: 'preview__label', text: dock.text }));
      onPress(dockButton, () => { if (typeof dock.onPress === 'function') dock.onPress(record.id); });
    }
    const head = el('header', { className: 'preview__head' },
      headIcon ? icon(HEAD_ICONS[kind] ?? 'text', { size: 'head' }) : null,
      record.pathText, record.switchGroup, record.sources.root,
      record.editButton,
      action(D.workfiles.revealInExplorer, D.workfiles.revealInExplorer, reveal, icons ? icons.reveal : undefined),
      record.copyButton,
      dockButton);
    record.noteSymbol = el('span', { className: 'preview__note-symbol wb-icon', attrs: { 'aria-hidden': 'true' } });
    record.noteText = el('span', { className: 'preview__note-text' });
    record.noteEdit = action(D.openInEditor, D.openInEditor, edit);
    record.noteReveal = action(D.workfiles.revealInExplorer, D.workfiles.revealInExplorer, reveal);
    record.noteRow = el('div', { className: 'preview__note', attrs: { role: 'status' } },
      record.noteSymbol, record.noteText, record.noteEdit, record.noteReveal);
    record.noteRow.hidden = true;
    record.body = el('div', {
      className: 'preview__body',
      attrs: { tabindex: '0', 'aria-label': T.pane.bodyLabel({ name }) },
      on: {
        scroll: () => { if (visible(record)) record.pos = livePos(record); },
        keydown: ev => selectAll(record, ev),
      },
    });
    record.find = createPreviewFind({
      name,
      body: record.body,
      isShown: () => visible(record),
      source: () => (record.view ? record.view.findSource : null),
      topLine: () => topLine(record),
      // Markdown: in den Rahmen, sonst in .preview__body.
      onClosed: () => focusContent(record),
    });
    // tabindex -1: Ein Klick auf die Kopfzeile hält den Fokus in der Vorschau (Esc, Strg+Tab wirken weiter), statt
    // ihn ins Nichts zu setzen; in der Tab-Reihenfolge steht nur .preview__body.
    record.root = el('article', {
      className: 'preview',
      attrs: { 'aria-label': name, tabindex: '-1' },
      dataset: { tab: id },
    }, head, record.find.bar, record.noteRow, record.body);
    record.root.hidden = true; // zeigt erst show(id)
    // Passive Markierung des Suchtexts (request.highlight, Zentrale): gilt nach dem Zeichnen (find.refresh).
    if (passive && validText(request.highlight) !== null) record.find.highlight(request.highlight);
    records.set(id, record);
    renderHeader(record);
    layer.append(record.root);
    if (kind !== 'program') {
      post('preview-open', { tab: id, path });
      record.opened = true;
    }
    if (record.mode === 'changes') requestChanges(record);
    else showPlaceholder(record, 'Lade …');
  }

  /**
   * Nimmt einen Reiter weg: Zeitgeber, Rahmen und Bilder frei, DOM weg, Markierungen des gezeigten weg. notify → beim
   * Host freigeben (preview-close); ohne (releaseTab, Abdocken) übergibt der Host den Eintrag selbst.
   */
  function dropTab(id, notify) {
    const record = records.get(id);
    if (!record) return;
    records.delete(id);
    if (record.copyTimer !== null) clearTimeout(record.copyTimer);
    setView(record, null); // gibt einen Rahmen frei
    record.images.dispose();
    record.root.remove();
    if (shownId === id) {
      shownId = null;
      clearPreviewHighlights();
    }
    if (notify && record.opened) post('preview-close', { tab: id });
  }

  const closeTab = id => dropTab(id, true);

  /**
   * Lesestelle für den Schnappschuss: noch nicht Angewandtes zuerst – eine Zeile der Anfrage (wie beim
   * Zeichnen vor initialPos), dann die Lesestelle der Anfrage –, sonst die der Ansicht.
   */
  function snapshotPos(record) {
    if (record.mode === 'preview' && record.pendingLine !== null) return { kind: 'line', line: record.pendingLine };
    return record.initialPos ?? currentPos(record);
  }

  /** Schnappschuss der Ansicht zum Abdocken oder null für eine unbekannte Kennung. */
  function snapshot(id) {
    const record = records.get(id);
    if (!record) return null;
    return {
      path: record.path,
      kind: record.kind,
      state: dockState({
        mode: record.mode,
        diffSource: record.diffSource,
        pos: snapshotPos(record),
        // Eine noch nicht angewandte Sprungmarke geht vor; sonst nur aus einer Markdown-Ansicht – in „Änderungen“
        // ist sie freigegeben.
        anchor: record.pendingAnchor ?? (isMarkdown(record.view) ? record.view.topAnchor() : null),
        // Eine noch nicht geöffnete vorbelegte Suche geht vor; sonst nur die offene.
        query: record.pendingQuery ?? (record.find.isOpen ? record.find.query : null),
      }),
    };
  }

  function show(id) {
    const before = records.get(id);
    const wasVisible = !!before && visible(before);
    for (const [key, record] of records) setHidden(record.root, key !== id);
    shownId = records.has(id) ? id : null;
    const record = shownId === null ? null : records.get(shownId);
    if (record) {
      // Ein schon gezeigter Markdown-Reiter behält, was reveal gerade gesetzt hat (Sprungmarke als gehaltene Stelle
      // für nachladende Bilder); sonst machte restore(null) daraus Pixel.
      if (!(wasVisible && isMarkdown(record.view))) applyPos(record, record.pos);
      applyPendingQuery(record);
      record.find.paint();
      if (!wasVisible && record.shownBefore) refreshHeadOf(record); // beim ersten Zeigen fragte openTab schon an
      record.shownBefore = true;
    } else {
      clearPreviewHighlights();
    }
  }

  function hide() {
    for (const record of records.values()) setHidden(record.root, true);
    shownId = null;
    clearPreviewHighlights();
  }

  function update(message) {
    const record = message && records.get(message.tab);
    if (!record) return;
    // Nach dem ersten preview schickt der Host nur bei geändertem Stand der Datei (PreviewService.Recheck).
    const reread = record.preview != null;
    record.preview = message;
    record.relPath = typeof message.relPath === 'string' && message.relPath !== '' ? message.relPath : null;
    keepingFocus(record, () => {
      renderHeader(record);
      if (record.mode === 'preview') drawPreview(record);
      else if (reread) refreshHeadOf(record);
    });
  }

  /** „Gegen HEAD“ neu anfordern, wenn der Reiter diese Quelle zeigt; der alte Diff bleibt bis zur Antwort. */
  function refreshHeadOf(record) {
    if (record.mode === 'changes' && record.diffSource === 'head') requestChanges(record, { placeholder: false });
  }

  /** Schon offener Reiter wird erneut geöffnet (Klick, preview-show): Ansicht, Quelle, Zeile, Suche übernehmen. */
  function reveal(id, request) {
    const record = records.get(id);
    if (!record || !request) return;
    record.request = { ...record.request, ...request };
    syncEdit(record);
    // Ohne Quelle „In der Sitzung“ (sessionSource false, Zentrale) bleibt eine Anfrage mit „session“ ohne Wirkung.
    const source = sessionSource || request.diffSource !== 'session' ? validText(request.diffSource) : null;
    const sourceChanged = source !== null && source !== record.diffSource;
    if (source !== null) record.diffSource = source;
    if (request.view === 'changes' || record.kind === 'program') setMode(record, 'changes', { refresh: true });
    else if (request.view === 'preview') setMode(record, 'preview');
    else if (sourceChanged && record.mode === 'changes') requestChanges(record);
    const line = validLine(request.line);
    if (line !== null && record.mode === 'preview') {
      record.pendingLine = line;
      if (isText(record.view)) drawPreview(record);
    }
    if (passive && Object.prototype.hasOwnProperty.call(request, 'highlight')) record.find.highlight(request.highlight);
    const query = validText(request.query);
    if (query !== null) {
      record.pendingQuery = query; // öffnet in focus() bzw. nach dem Zeichnen
      record.queryKeepsView = false; // erneut geöffnet (Inhaltstreffer, preview-reveal): zum Treffer rollen
    }
    // Sprungmarke eines Markdown-Links (13.5): geladen sofort, sonst nach dem load des Rahmens.
    const anchor = validText(request.anchor);
    if (anchor !== null) {
      if (isMarkdown(record.view) && record.view.loaded) record.view.scrollToAnchor(anchorFor(record.rendered, anchor));
      else record.pendingAnchor = anchor;
    }
  }

  /** Antwort preview-image an den Bildspeicher des Reiters (markdown-images.js); unbekannter Reiter verworfen. */
  function setImage(message) {
    const record = message && records.get(message.tab);
    if (record) record.images.answer(message, isMarkdown(record.view) ? record.view : null);
  }

  return {
    openTab,
    show,
    hide,
    closeTab,
    /** Wie closeTab, aber ohne preview-close: der Host übergibt den Eintrag dem Vorschaufenster (Abdocken). */
    releaseTab: id => dropTab(id, false),
    snapshot,
    reveal,
    focus() {
      const record = shownId === null ? null : records.get(shownId);
      if (!record) return;
      if (record.pendingQuery !== null && ready(record)) {
        openPendingQuery(record);
        return;
      }
      focusContent(record);
    },
    setImage,
    /** Suche im gezeigten Reiter (Strg+F); query belegt das Feld vor. */
    openFind(query) {
      const record = shownId === null ? null : records.get(shownId);
      if (record) record.find.open(query);
    },
    /** Ist die Suche des gezeigten Reiters offen? (Esc: erst die Suche; main.js, previewEscapeStep) */
    findOpen() {
      const record = shownId === null ? null : records.get(shownId);
      return !!record && record.find.isOpen;
    },
    /** Schließt die Suche des gezeigten Reiters; true, wenn eine offen war (Esc: erst die Suche). */
    closeFind() {
      const record = shownId === null ? null : records.get(shownId);
      return record ? record.find.close() : false;
    },
    update,
    /** Antwort file-changes (Quelle „session“): Zuordnung über pathKey. */
    setChanges(message) {
      if (!message || typeof message.path !== 'string') return;
      const key = pathKey(message.path);
      let view = null;
      for (const record of records.values()) {
        if (!record.keys.has(key) || record.mode !== 'changes' || record.diffSource !== 'session') continue;
        if (view === null) view = changeView(message, formatTime);
        keepingFocus(record, () => drawChanges(record, view));
      }
    },
    /** Fertige Darstellung { blocks, note, empty } einer anderen Quelle. */
    setDiff(path, source, view) {
      if (typeof path !== 'string' || typeof source !== 'string') return;
      const key = pathKey(path);
      for (const record of records.values()) {
        if (record.keys.has(key) && record.mode === 'changes' && record.diffSource === source) keepingFocus(record, () => drawChanges(record, view));
      }
    },
    /** Workfiles (Map pathKey → Eintrag aus files): Kopfzeile, Umschalter, „session“ bei neuer Änderung neu anfordern. */
    syncWorkfiles(index) {
      workfiles = index instanceof Map ? index : new Map();
      for (const record of records.values()) {
        const entry = workfileOf(record);
        const lastChanged = entry ? entry.lastChanged ?? null : null;
        const changed = lastChanged !== record.lastChanged;
        record.hasChanges = !!(entry && entry.hasChanges === true);
        record.lastChanged = lastChanged;
        keepingFocus(record, () => {
          renderHeader(record);
          if (changed && lastChanged !== null && record.mode === 'changes' && record.diffSource === 'session') {
            requestChanges(record, { placeholder: false });
          } else if (changed && lastChanged !== null) {
            refreshHeadOf(record); // neue Änderung an der Datei, die git-version bleibt womöglich gleich
          }
        });
      }
    },
    /**
     * Nachricht git: Umschalter nachziehen; Reiter, die „Gegen HEAD“ zeigen (auch verdeckt), fordern bei neuer
     * version neu an – der alte Diff bleibt bis zur Antwort.
     */
    setGitState(snapshot) {
      git.set(snapshot);
      for (const record of records.values()) {
        keepingFocus(record, () => {
          renderHeader(record);
          if (record.mode === 'changes' && record.diffSource === 'head' && record.headVersion !== git.version) {
            requestChanges(record, { placeholder: false });
          }
        });
      }
    },
    /** Art der Datei in der letzten Nachricht git (z. B. 'deleted') oder null; headDiffView wählt danach das Symbol. */
    gitKindOf(path) {
      return typeof path === 'string' ? git.kindOf([pathKey(path)]) : null;
    },
    /** Gezeigter Reiter mit „Gegen HEAD“ fragt neu an (main.js beim Aktivieren des Fensters: Änderung im eigenen Editor). */
    refreshHead() {
      const record = shownId === null ? null : records.get(shownId);
      if (record) keepingFocus(record, () => refreshHeadOf(record));
    },
    /** Pfad eines Reiters in der Schreibweise des Hosts (view-tabs.js setPath, nach preview mit state ok). */
    setPath(id, path) {
      const record = records.get(id);
      if (!record || typeof path !== 'string' || path === '') return;
      record.path = path;
      record.keys.add(pathKey(path)); // Antworten auf Anfragen mit dem alten Pfad finden den Reiter weiter
      renderHeader(record);
    },
  };
}
