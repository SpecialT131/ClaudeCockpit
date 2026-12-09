// archive-dialogs.js – Dialoge „Zeitraum packen“, „Gepacktes Archiv öffnen“ und „Ablageorte“ des Archivfensters
// Zweck: Die drei modalen Dialoge hinter dem Menü „Weitere Aktionen“ der Seite archive.html. Sie liegen als deckende Ebene im Platz
//        #ar-dialogs, bauen ihren Inhalt aus festen Vorlagen (el/setText, nie innerHTML) und senden nur Nachrichten der
//        festen Liste (archive-pack-preview, archive-pack, archive-pack-cancel, archive-packed-list, archive-open-packed,
//        archive-locations, archive-choose-folder, archive-folder-answer, archive-remove-project). Geprüft wird nichts selbst: Netzlaufwerk,
//        Claudes Ordner, die Ordnerwahl und das Schreiben von config.json macht der Host; Fehler kommen als
//        banner und erscheinen in der Hinweisleiste der Seite, bei offenem Ablageorte-Dialog dort zusätzlich als Statuszeile.
// Stand: 2026-12-08

import { el, moveFocus, onPress, setHidden, setText } from './dom.js';
import { windowKeyAction } from './cockpit-keys.js';
import { folderAskView, formatBytes, formatDay, locationFacts, locationStateView, LOCATION_TEXTS, phaseText, roomText } from './archive-format.js';
import { icon, setIcon } from './icons.js';
import { archiveDialogsTexts } from './texts/archive-dialogs.js';

const TX = archiveDialogsTexts;

/** Wartezeit nach der letzten Änderung von „von“/„bis“, bevor die Vorschau angefragt wird. */
export const PREVIEW_DELAY_MS = 300;

const DAY = /^\d{4}-\d{2}-\d{2}$/;
const PACK_PHASES = new Set(['pack', 'verify', 'cleanup']);
const isText = v => typeof v === 'string' && v !== '';

// ---------- Gemeinsames Gerüst ----------

/**
 * Deckende Ebene mit Kasten: Titel, Inhalt, Tasten, Fokusführung.
 * @returns {{ overlay, body, open(trigger), close(), isOpen(), focusables(), refresh(fn), onKey }}
 */
function createModal(root, { name, title, onClosed = null, initialFocus = null, onKey = null }) {
  const doc = root.ownerDocument || document;
  const titleEl = el('h2', { className: 'ar-dialog__title', text: title, attrs: { id: `ar-dialog-${name}-title` } });
  const body = el('div', { className: 'ar-dialog__body' });
  const panel = el('div', { className: 'ar-dialog__panel' }, titleEl, body);
  const overlay = el('div', { className: `ar-dialog ar-dialog--${name}`, attrs: { role: 'dialog', 'aria-modal': 'true',
    'aria-labelledby': `ar-dialog-${name}-title` } }, panel);
  overlay.hidden = true;
  root.append(overlay);

  let opened = false;
  let previous = null;
  let lastFocused = null;
  /** Umschalt+Tab im ersten Feld mit Teilfeldern (Datum) – verlässt der Fokus den Dialog, läuft er zum letzten Knopf. */
  let backOut = false;
  const hasParts = node => !!node && node.tagName === 'INPUT' && /^(date|time|datetime-local|month|week)$/.test(String(node.getAttribute('type') ?? node.type ?? ''));

  const hiddenInside = node => {
    for (let n = node; n && n !== overlay; n = n.parentNode) if (n.hidden === true) return true;
    return false;
  };
  const focusables = () => [...overlay.querySelectorAll('button, input')].filter(n => n.disabled !== true && !hiddenInside(n));
  const focusNode = node => {
    if (node && typeof node.focus === 'function') node.focus({ preventScroll: true });
  };

  function close() {
    if (!opened) return;
    opened = false;
    overlay.hidden = true;
    const back = previous;
    previous = null;
    lastFocused = null;
    if (back && back !== doc.body && back.isConnected !== false && !overlay.contains(back)) {
      focusNode(back);
      if (doc.activeElement === back) return;
    }
    if (onClosed) onClosed();
  }

  function open(trigger) {
    if (opened) return;
    const active = doc.activeElement;
    previous = active && active !== doc.body && !root.contains(active) ? active : null;
    opened = true;
    overlay.hidden = false;
    lastFocused = null;
    focusNode((initialFocus && initialFocus()) || focusables()[0]);
  }

  /** Baut den Inhalt neu auf, ohne dass der Fokus aus dem Dialog fällt (der Knopf an derselben Stelle bekommt ihn). */
  function refresh(build) {
    const before = focusables();
    const at = before.indexOf(doc.activeElement);
    build();
    if (!opened || overlay.contains(doc.activeElement)) return;
    const after = focusables();
    focusNode(after[Math.max(0, Math.min(at < 0 ? 0 : at, after.length - 1))]);
  }

  overlay.addEventListener('keydown', ev => {
    if (windowKeyAction(ev) === 'close') return; // Alt+F4: das Fenster schließt wie sonst
    ev.stopPropagation(); // keine Taste aus dem Dialog erreicht die Seite
    if (!opened || ev.isComposing) return;
    backOut = false;
    if (onKey && onKey(ev) === true) return;
    const bare = !ev.ctrlKey && !ev.altKey && !ev.metaKey;
    if (ev.key === 'Escape' && bare && !ev.shiftKey) {
      ev.preventDefault();
      if (!ev.repeat) close();
      return;
    }
    if (ev.key === 'Tab' && bare) {
      const list = focusables();
      if (list.length === 0) return;
      const at = list.indexOf(doc.activeElement);
      // Nur an den Rändern umlaufen; dazwischen führt der Browser selbst. Ein erstes Feld mit Teilfeldern (Datum) läuft
      // erst um, wenn der Fokus es wirklich verlässt: Umschalt+Tab aus dem zweiten Teilfeld geht ins erste.
      if (ev.shiftKey && at === 0 && hasParts(list[0])) {
        backOut = true;
      } else if (ev.shiftKey && at <= 0) {
        ev.preventDefault();
        focusNode(list[list.length - 1]);
      } else if (!ev.shiftKey && (at < 0 || at === list.length - 1)) {
        ev.preventDefault();
        focusNode(list[0]);
      }
    }
  });

  // Ein Druck neben Knöpfen und Feldern nimmt den Fokus nicht aus dem Dialog (sonst erreichte Esc ihn nicht mehr).
  overlay.addEventListener('mousedown', ev => {
    for (let n = ev.target; n && n !== overlay; n = n.parentNode) {
      if (n.tagName === 'BUTTON' || n.tagName === 'INPUT' || n.tagName === 'LABEL') return;
    }
    ev.preventDefault();
  });

  if (typeof doc.addEventListener === 'function') {
    doc.addEventListener('focusin', ev => {
      if (!opened) return;
      if (overlay.contains(ev.target)) {
        lastFocused = ev.target;
        return;
      }
      if (backOut) {
        backOut = false;
        const list = focusables();
        focusNode(list[list.length - 1]);
        return;
      }
      // Der zuletzt fokussierte Knopf, wenn er noch erreichbar ist (die Frage der Ablageorte verbirgt den übrigen Inhalt), sonst der erste.
      const list = focusables();
      focusNode(lastFocused && list.includes(lastFocused) ? lastFocused : list[0]);
    });
  }

  return { overlay, body, open, close, isOpen: () => opened, focusables, refresh };
}

const button = (text, extra = '') => el('button', { className: `button ar-dialog__button${extra ? ' ' + extra : ''}`, text, attrs: { type: 'button' } });
const para = (className, text = '') => el('p', { className: `ar-dialog__${className}`, text });

// ---------- Zeitraum packen ----------

/**
 * @param {HTMLElement} root div#ar-dialogs
 * @param {{ send: Function, getState?: () => object | null, onClosed?: () => void }} options
 */
export function createPackDialog(root, { send, getState = () => null, onClosed = null } = {}) {
  const fromInput = el('input', { className: 'ar-dialog__input', attrs: { type: 'date', id: 'ar-pack-from' } });
  const toInput = el('input', { className: 'ar-dialog__input', attrs: { type: 'date', id: 'ar-pack-to' } });
  const status = el('p', { className: 'ar-dialog__status', attrs: { role: 'status' } });
  const progress = para('progress');
  const resultEl = el('div', { className: 'ar-dialog__result', attrs: { role: 'status' } });
  const P = TX.pack;
  const packButton = button(P.pack, 'ar-dialog__primary');
  const cancelButton = button(P.cancel);
  const closeButton = button(P.close);
  const modal = createModal(root, { name: 'pack', title: P.title, onClosed, initialFocus: () => (fromInput.disabled ? null : fromInput) });
  modal.body.append(
    para('text', P.intro),
    el('div', { className: 'ar-dialog__fields' },
      el('label', { className: 'ar-dialog__field' }, el('span', { className: 'ar-dialog__label', text: P.from }), fromInput),
      el('label', { className: 'ar-dialog__field' }, el('span', { className: 'ar-dialog__label', text: P.to }), toInput)),
    status, progress, resultEl,
    el('div', { className: 'ar-dialog__actions' }, packButton, cancelButton, closeButton));

  let preview = null;
  let timer = null;
  let running = false;
  let cancelAsked = false;
  let result = null;
  let lastState = null;

  const rangeOf = () => {
    const from = fromInput.value;
    const to = toInput.value;
    return DAY.test(from) && DAY.test(to) && from <= to ? { from, to } : null;
  };
  const reversed = () => DAY.test(fromInput.value) && DAY.test(toInput.value) && fromInput.value > toInput.value;
  const matching = () => {
    const range = rangeOf();
    return !!(preview && range && preview.from === range.from && preview.to === range.to) ? preview : null;
  };
  const canPack = () => {
    const p = matching();
    return !running && !!p && !isText(p.refusal);
  };

  function previewText() {
    const p = matching();
    if (reversed()) return { text: P.reversed, warn: true };
    if (!rangeOf()) return { text: P.choose, warn: false };
    if (!p) return { text: P.computing, warn: false };
    if (isText(p.refusal)) return { text: p.refusal, warn: true };
    const n = Number.isInteger(p.sessions) ? p.sessions : 0;
    return { text: P.summary({ n, size: formatBytes(p.bytes), zipSize: formatBytes(p.estimatedZipBytes) }), warn: false };
  }

  function drawResult() {
    resultEl.replaceChildren();
    setHidden(resultEl, result === null);
    if (result === null) return;
    const r = result;
    const lines = [];
    const zips = Array.isArray(r.zips) ? r.zips.filter(isText) : [];
    const n = Number.isInteger(r.sessions) ? r.sessions : 0;
    if (isText(r.error)) lines.push({ text: r.error, warn: true });
    else if (r.cancelled === true && zips.length > 0) {
      // ein Ort war schon fertig – das ist gepackt (Zip geprüft, Sitzungen aus dem laufenden Archiv), der Rest nicht.
      lines.push({ text: P.cancelledSome({ n, zipCount: zips.length, size: formatBytes(r.zipBytes) }), warn: true });
    } else if (r.cancelled === true) lines.push({ text: P.cancelledNone, warn: false });
    else lines.push({ text: P.done({ n, zipCount: zips.length, size: formatBytes(r.zipBytes) }), warn: false });
    if (Number.isInteger(r.leftovers) && r.leftovers > 0)
      lines.push({ text: P.leftovers({ n: r.leftovers }), warn: true });
    for (const line of lines) resultEl.append(para(line.warn ? 'warn' : 'line', line.text));
    if (!isText(r.error) && zips.length > 0) {
      const list = el('ul', { className: 'ar-dialog__zips' });
      for (const zip of zips) list.append(el('li', { className: 'ar-dialog__zip', text: zip }));
      resultEl.append(list);
    }
  }

  function draw() {
    const p = previewText();
    setText(status, p.text);
    status.className = p.warn ? 'ar-dialog__status ar-dialog__status--warn' : 'ar-dialog__status';
    packButton.disabled = !canPack();
    setHidden(cancelButton, !running);
    cancelButton.disabled = cancelAsked;
    fromInput.disabled = running;
    toInput.disabled = running;
    const state = lastState ?? getState(); // der Stand aus der übergebenen Nachricht, nicht der vorige der Seite
    const text = running ? (cancelAsked ? P.cancelling : (state && PACK_PHASES.has(state.phase) ? phaseText(state) : P.running)) : null;
    setText(progress, text ?? '');
    setHidden(progress, text === null);
    drawResult();
  }

  function onChanged() {
    if (timer !== null) clearTimeout(timer);
    timer = null;
    preview = null;
    result = null;
    const range = rangeOf();
    if (range) {
      timer = setTimeout(() => {
        timer = null;
        send('archive-pack-preview', { from: range.from, to: range.to });
      }, PREVIEW_DELAY_MS);
    }
    modal.refresh(draw);
  }
  for (const input of [fromInput, toInput]) {
    input.addEventListener('input', onChanged);
    input.addEventListener('change', onChanged);
  }

  onPress(packButton, () => {
    const range = rangeOf();
    if (!canPack() || !range) return;
    running = true;
    cancelAsked = false;
    result = null;
    send('archive-pack', { from: range.from, to: range.to });
    modal.refresh(draw);
  });
  onPress(cancelButton, () => {
    if (!running || cancelAsked) return;
    cancelAsked = true;
    send('archive-pack-cancel', {});
    modal.refresh(draw);
  });
  onPress(closeButton, () => modal.close());

  draw();

  return {
    open(trigger) {
      draw();
      modal.open(trigger);
    },
    close: () => modal.close(),
    isOpen: () => modal.isOpen(),
    update(message) {
      if (!message) return;
      if (message.type === 'archive-pack-preview-result') {
        const range = rangeOf();
        if (!range || message.from !== range.from || message.to !== range.to) return; // veraltet
        preview = message;
      } else if (message.type === 'archive-packed') {
        if (!running || !message.result || typeof message.result !== 'object') return;
        running = false;
        cancelAsked = false;
        result = message.result;
        preview = null; // die Sitzungen sind gepackt: eine neue Vorschau erst nach einer neuen Eingabe
      } else if (message.type === 'archive-state') {
        lastState = message;
      } else {
        return;
      }
      modal.refresh(draw);
    },
  };
}

// ---------- Gepacktes Archiv öffnen ----------

/**
 * @param {HTMLElement} root div#ar-dialogs
 * @param {{ send: Function, getPacked?: () => object | null, onClosed?: () => void }} options
 */
export function createPackedList(root, { send, getPacked = () => null, onClosed = null } = {}) {
  const status = el('p', { className: 'ar-dialog__status', attrs: { role: 'status' } });
  const list = el('ul', { className: 'ar-dialog__list' });
  const K = TX.packed;
  const otherButton = button(K.other);
  const closeButton = button(K.close);
  let entryButtons = [];
  let archives = null;
  let error = null;
  let currentName = null;
  let currentPath = null;
  const modal = createModal(root, {
    name: 'packed', title: K.title, onClosed,
    initialFocus: () => entryButtons[0] ?? otherButton,
    onKey: ev => {
      if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(ev.key) || ev.ctrlKey || ev.altKey || ev.shiftKey || ev.metaKey) return false;
      if (!entryButtons.includes(document.activeElement)) return false;
      ev.preventDefault();
      const next = moveFocus(entryButtons, document.activeElement, ev.key);
      if (next) next.focus({ preventScroll: true });
      return true;
    },
  });
  modal.body.append(
    para('text', K.intro),
    status, list,
    el('div', { className: 'ar-dialog__actions' }, otherButton, closeButton));

  function draw() {
    entryButtons = [];
    const items = [];
    for (const a of Array.isArray(archives) ? archives : []) {
      if (!a || !isText(a.path)) continue;
      const name = isText(a.name) ? a.name : a.path;
      const range = isText(a.from) || isText(a.to) ? `${formatDay(a.from ?? '', true)}–${formatDay(a.to ?? '', true)}` : '';
      // geöffnet ist das Zip mit demselben Pfad (gleichnamige Zips verschiedener Orte); ältere Hosts ohne path: der Name.
      const isCurrent = currentPath !== null ? a.path === currentPath : name === currentName;
      const meta = [range, formatBytes(a.bytes), isText(a.folder) ? a.folder : null, isCurrent ? K.current : null].filter(Boolean).join(' · ');
      const entry = el('button', { className: 'ar-entry', attrs: { type: 'button' }, dataset: { path: a.path } },
        el('span', { className: 'ar-entry__name', text: name }),
        el('span', { className: 'ar-entry__meta', text: meta }));
      const path = a.path;
      onPress(entry, () => {
        send('archive-open-packed', { path });
        modal.close();
      });
      entryButtons.push(entry);
      items.push(el('li', { className: 'ar-dialog__item' }, entry));
    }
    list.replaceChildren(...items);
    let text = '';
    if (isText(error)) text = error;
    else if (archives === null) text = K.loading;
    else if (items.length === 0) text = K.none;
    setText(status, text);
    setHidden(status, text === '');
  }

  function take(message) {
    if (Array.isArray(message.archives)) archives = message.archives;
    error = isText(message.error) ? message.error : null;
    currentName = message.current && isText(message.current.name) ? message.current.name : null;
    currentPath = message.current && isText(message.current.path) ? message.current.path : null;
  }

  onPress(otherButton, () => {
    send('archive-open-packed', {});
    modal.close();
  });
  onPress(closeButton, () => modal.close());

  return {
    open(trigger) {
      const known = getPacked();
      if (known && typeof known === 'object') take(known);
      draw(); // vor dem Öffnen: der Fokus geht auf den ersten Eintrag
      modal.open(trigger);
      send('archive-packed-list', {});
    },
    close: () => modal.close(),
    isOpen: () => modal.isOpen(),
    update(message) {
      if (!message || message.type !== 'archive-packed') return;
      take(message);
      const hadNone = entryButtons.length === 0;
      modal.refresh(draw);
      // Kam die Liste erst nach dem Öffnen, geht der Fokus vom Ersatz („Andere Datei …“) auf den ersten Eintrag.
      if (hadNone && entryButtons.length > 0 && modal.isOpen() && document.activeElement === otherButton) entryButtons[0].focus({ preventScroll: true });
    },
  };
}

// ---------- Ablageorte ----------

/** Zähler für eindeutige Kennungen (aria-controls, aria-labelledby) je angelegtem Dialog. */
let locationsSeq = 0;

/**
 * @param {HTMLElement} root div#ar-dialogs
 * @param {{ send: Function, getState?: () => object | null, onClosed?: () => void }} options
 */
export function createLocationsDialog(root, { send, getState = () => null, onClosed = null } = {}) {
  const doc = root.ownerDocument || document;
  const seq = ++locationsSeq;
  const T = LOCATION_TEXTS;
  const L = TX.locations;
  const intro = para('text', L.intro);
  const status = el('p', { className: 'ar-dialog__status', attrs: { role: 'status' } });
  // Hinweise des Hosts (Netzlaufwerk, Claudes Ordner, nicht gespeichert) auch im offenen Dialog, nicht nur hinter der Ebene.
  const notice = el('p', { className: 'ar-dialog__warn ar-dialog__notice', attrs: { role: 'status' } });
  notice.hidden = true;
  const progress = para('progress');
  const closeButton = button(L.close);

  // drei Abschnitte mit festem Kopf (Überschrift, „ⓘ“, beim Projekt „Projekt hinzufügen …“) und Erklärsatz; neu gebaut
  // werden nur die Zeilen, so bleiben aufgeklappte Sätze und der Fokus an „ⓘ“ über eine neue Liste hinweg.
  const addButton = actionButton(L.add, L.addLabel, () => {
    act('archive-choose-folder', { target: 'project-new' });
  });
  const sections = {
    default: section('default', T.headings.default, null, null),
    projects: section('projects', T.headings.projects, null, addButton),
    former: section('former', T.headings.former, T.formerNote, null),
  };
  const listEl = el('div', { className: 'ar-dialog__locations' }, sections.default.el, sections.projects.el, sections.former.el);
  const mainEl = el('div', { className: 'ar-dialog__step' }, intro, status, notice, progress, listEl,
    el('div', { className: 'ar-dialog__actions' }, closeButton));

  // die Frage als zweiter Schritt desselben Dialogs (eigene Ebene role="alertdialog"); solange sie offen ist, ist der übrige
  // Inhalt verborgen – „Ändern …“, „Projekt hinzufügen …“ und „Entfernen“ sind nicht erreichbar, Tab bleibt in der Frage.
  const askTitle = el('h3', { className: 'ar-ask__title', attrs: { id: `ar-ask-${seq}-title` } });
  const askText = el('p', { className: 'ar-ask__text', attrs: { id: `ar-ask-${seq}-text` } });
  const askWhere = el('p', { className: 'ar-ask__where' });
  const yesButton = button(T.ask.yes, 'ar-dialog__primary');
  const noButton = button(T.ask.no);
  const cancelAskButton = button(T.ask.cancel);
  const askEl = el('div', { className: 'ar-ask', attrs: { role: 'alertdialog', 'aria-labelledby': askTitle.id, 'aria-describedby': askText.id } },
    askTitle, askText, askWhere,
    el('div', { className: 'ar-dialog__actions ar-ask__actions' }, yesButton, noButton, cancelAskButton),
    el('p', { className: 'ar-dialog__hint ar-ask__hint', text: T.ask.hint }));
  askEl.hidden = true;

  const modal = createModal(root, { name: 'locations', title: L.title, onClosed,
    initialFocus: () => (question !== null ? askFocus() : modal.focusables()[0]),
    onKey: ev => {
      // Esc in der Frage = „Abbrechen“ und schließt nur die Frage; eine Wiederholung tut nichts.
      if (question === null || ev.key !== 'Escape' || ev.ctrlKey || ev.altKey || ev.metaKey || ev.shiftKey) return false;
      ev.preventDefault();
      if (!ev.repeat) answer('cancel');
      return true;
    } });
  modal.body.append(mainEl, askEl);

  let data = null;
  let lastState = null;
  /** Offene Frage { id } oder null. */
  let question = null;
  /** Knopf im Dialog, der vor der Frage den Fokus hatte (meist „Ändern …“); danach geht der Fokus dorthin zurück. */
  let askReturn = null;
  /** data-action des „Ändern …“ zum Ort der Frage (default bzw. project:‹Pfad›) – Ersatz, wenn askReturn fehlt oder neu gebaut ist. */
  let askAction = null;

  // die Orte nur beim Öffnen und nach einer Antwort des Hosts holen (banner; nach config.json schickt der Host
  // archive-locations-list selbst) – kein zeitgesteuertes Neuholen, keine Anfrage während der Ordnerwahl.
  function ask() {
    send('archive-locations', {});
  }
  // eine neue Aktion leert den Hinweis der vorigen (ein gültiger Ort bekommt keinen banner, nur die neue Liste).
  function act(type, fields) {
    setNotice('');
    send(type, fields);
  }

  /** Abschnitt mit Kopf (Überschrift, „ⓘ“, Zusatz, Knopf), verborgenem Erklärsatz und Platz für die Zeilen. */
  function section(key, heading, note, action) {
    const id = `ar-locs-${seq}-${key}`;
    const titleEl = el('h3', { className: 'ar-locs__title', text: heading, attrs: { id: `${id}-title` } });
    const explain = el('p', { className: 'ar-locs__explain', text: T.explain[key], attrs: { id: `${id}-explain` } });
    explain.hidden = true;
    const label = T.infoPrefix + heading;
    const info = el('button', { className: 'ar-info', attrs: { type: 'button', 'aria-expanded': 'false', 'aria-controls': explain.id, 'aria-label': label, title: label } },
      icon('info'));
    onPress(info, () => {
      const open = info.getAttribute('aria-expanded') !== 'true';
      info.setAttribute('aria-expanded', String(open));
      setHidden(explain, !open);
    });
    const head = el('div', { className: 'ar-locs__head' }, titleEl, info,
      note ? el('span', { className: 'ar-locs__note', text: note }) : null,
      action ? el('span', { className: 'ar-locs__action' }, action) : null);
    const rows = el('div', { className: 'ar-locs__rows' });
    return { el: el('section', { className: 'ar-locs', attrs: { 'aria-labelledby': titleEl.id } }, head, explain, rows), rows, explain };
  }

  /**
   * Zeile eines Orts: Projekt (nur bei Projekten), Ordner, Knöpfe, darunter Symbol und „‹Zustand› · ‹Größe› · ‹n› Sitzungen · ‹n›
   * frei auf ‹Laufwerk›“; extra = Satz darunter.
   */
  function locationRow(name, r, label, buttons, extra = null) {
    const state = locationStateView(r);
    const iconSlot = el('span', { className: 'ar-loc__icon', attrs: { 'aria-hidden': 'true' } });
    setIcon(iconSlot, state ? state.icon : null);
    const meta = el('span', { className: 'ar-loc__meta', text: [state ? state.text : null, ...locationFacts(r)].filter(Boolean).join(' · ') });
    const stateEl = el('div', { className: 'ar-loc__state', dataset: { state: state ? r.state : 'unknown', warn: String(!!state && state.warn) } }, iconSlot, meta);
    return el('div', { className: 'ar-loc', attrs: { role: 'group', 'aria-label': name } },
      el('div', { className: 'ar-loc__main' },
        label ? el('span', { className: 'ar-loc__label', text: label }) : null,
        el('span', { className: 'ar-loc__folder', text: r.folder })),
      buttons.length > 0 ? el('div', { className: 'ar-loc__actions' }, ...buttons) : null,
      stateEl,
      extra);
  }
  function actionButton(text, label, handler, action = null) {
    const b = button(text, 'ar-loc__button');
    b.setAttribute('aria-label', label);
    if (action) b.dataset.action = action;
    onPress(b, handler);
    return b;
  }
  const none = () => el('p', { className: 'ar-locs__none', text: T.none });

  function draw() {
    const d = data ?? {};
    const def = d.folder && isText(d.folder.folder) ? d.folder : null;
    const room = def && def.state === 'noRoom' ? roomText(d.room) : '';
    // bei notSetUp nennt „ⓘ“ des Standardorts zusätzlich den Grund (Satz bleibt auf oder zu).
    setText(sections.default.explain, def && def.state === 'notSetUp' ? `${T.explain.default} ${T.stateExplain.notSetUp}` : T.explain.default);
    sections.default.rows.replaceChildren(...(def ? [locationRow(T.headings.default, def, null, [
      actionButton(L.change, L.changeDefault, () => {
        act('archive-choose-folder', { target: 'default' });
      }, 'default'),
    ], room !== '' ? el('p', { className: 'ar-loc__room', text: room }) : null)] : []));
    const projects = Array.isArray(d.projects) ? d.projects.filter(p => p && isText(p.project) && isText(p.folder)) : [];
    sections.projects.rows.replaceChildren(...(projects.length > 0 ? projects.map(p => locationRow(L.rowProject({ project: p.project }), p, p.project, [
      actionButton(L.change, L.changeProject({ project: p.project }), () => {
        act('archive-choose-folder', { target: 'project', project: p.project });
      }, `project:${p.project}`),
      actionButton(L.remove, L.removeProject({ project: p.project }), () => {
        act('archive-remove-project', { path: p.project });
      }),
    ])) : data === null ? [] : [none()]));
    const former = Array.isArray(d.former) ? d.former.filter(f => f && isText(f.folder)) : [];
    sections.former.rows.replaceChildren(...(former.length > 0 ? former.map(f => locationRow(L.rowFormer, f, null, []))
      : data === null ? [] : [none()]));
    let text = '';
    if (isText(d.error)) text = d.error;
    else if (data === null) text = L.loading;
    else if (d.enabled === false) text = L.disabled;
    setText(status, text);
    setHidden(status, text === '');
    drawProgress();
  }

  /** Nur die Fortschrittszeile. */
  function drawProgress() {
    const state = lastState ?? getState();
    const moving = state && state.phase === 'move' ? phaseText(state) : null;
    setText(progress, moving ?? '');
    setHidden(progress, moving === null);
  }

  function setNotice(text) {
    setText(notice, text);
    setHidden(notice, text === '');
  }

  // ---------- Frage beim Ordnerwechsel ----------

  const askFocus = () => (yesButton.disabled ? noButton : yesButton);
  const focusNode = node => {
    if (node && typeof node.focus === 'function') node.focus({ preventScroll: true });
  };

  /** Zeigt die Frage (ersetzt eine angezeigte: nur die neueste Kennung gilt) und verbirgt den übrigen Inhalt. */
  function showQuestion(m) {
    if (question === null) {
      const active = doc.activeElement;
      askReturn = active && active !== doc.body && modal.overlay.contains(active) ? active : null;
    }
    question = { id: m.id };
    askAction = m.target === 'project' && isText(m.project) ? `project:${m.project}` : 'default';
    const view = folderAskView(m);
    setText(askTitle, view.title);
    setText(askText, view.text);
    const where = [];
    if (isText(m.from)) where.push(el('span', { className: 'ar-ask__line', text: TX.move.from({ path: m.from }) }));
    if (isText(m.to)) where.push(el('span', { className: 'ar-ask__line', text: TX.move.to({ path: m.to }) }));
    askWhere.replaceChildren(...where);
    setHidden(askWhere, where.length === 0);
    yesButton.disabled = !view.canMove;
    if (view.reason !== null) yesButton.setAttribute('title', view.reason);
    else if (yesButton.getAttribute('title') !== null) yesButton.removeAttribute('title');
    setHidden(mainEl, true);
    setHidden(askEl, false);
  }

  /** Antwort genau einmal (archive-folder-answer), dann zurück zur Liste; der Fortschritt kommt danach aus archive-state. */
  function answer(choice) {
    if (question === null) return;
    const { id } = question;
    question = null;
    setHidden(askEl, true);
    setHidden(mainEl, false);
    setNotice(''); // eine neue Aktion leert den Hinweis der vorigen
    send('archive-folder-answer', { id, choice });
    const back = askReturn;
    const want = back && back.dataset && back.dataset.action ? back.dataset.action : askAction;
    askReturn = null;
    askAction = null;
    if (!modal.isOpen()) return;
    const list = modal.focusables();
    // Zurück an den Knopf von vorher; ist die Liste inzwischen neu gebaut oder kam die Frage bei geschlossenem Dialog, an „Ändern …“
    // des Orts der Frage, sonst an den ersten Knopf.
    const same = want ? list.find(b => b.dataset && b.dataset.action === want) : null;
    focusNode(list.includes(back) ? back : same ?? list[0]);
  }

  onPress(yesButton, () => {
    if (!yesButton.disabled) answer('move');
  });
  onPress(noButton, () => answer('keep'));
  onPress(cancelAskButton, () => answer('cancel'));
  onPress(closeButton, () => modal.close());
  draw();

  return {
    open(trigger) {
      setNotice('');
      draw();
      modal.open(trigger);
      ask();
    },
    /** Schließen mit offener Frage antwortet „Abbrechen“ (genau eine Antwort je Frage). */
    close() {
      if (question !== null) answer('cancel');
      modal.close();
    },
    isOpen: () => modal.isOpen(),
    update(message) {
      if (!message) return;
      if (message.type === 'archive-folder-ask') {
        if (!Number.isInteger(message.id) || message.id <= 0) return;
        showQuestion(message);
        if (modal.isOpen()) {
          focusNode(askFocus());
          return;
        }
        // Frage bei geschlossenem Dialog (Ordnerwahl aus dem Hinweis „zu wenig Platz“): Dialog öffnen, die Orte dahinter holen.
        setNotice('');
        draw();
        modal.open(null);
        ask();
        return;
      }
      if (message.type === 'archive-state') {
        lastState = message;
        drawProgress();
        return;
      }
      if (message.type === 'banner') {
        if (!modal.isOpen()) return;
        setNotice(isText(message.text) ? message.text : '');
        ask(); // Antwort des Hosts: die Orte können sich geändert haben (oder eben nicht)
        return;
      }
      if (message.type !== 'archive-locations-list') return;
      data = message;
      modal.refresh(draw);
    },
  };
}

// ---------- Einhängepunkt der Seite ----------

/**
 * Legt die drei Dialoge an und abonniert die Host-Nachrichten. Form wie createArchivePage sie verlangt.
 * @param {{ send: Function, on: Function, doc: Document, root: HTMLElement, focusHome: () => void,
 *           state: () => object | null, packed: () => object | null }} api
 */
export function createArchiveDialogs(api) {
  const common = { send: api.send, onClosed: api.focusHome };
  const pack = createPackDialog(api.root, { ...common, getState: api.state });
  const packed = createPackedList(api.root, { ...common, getPacked: api.packed });
  const locations = createLocationsDialog(api.root, { ...common, getState: api.state });
  const all = [pack, packed, locations];
  const wrap = dialog => ({
    open(trigger) {
      for (const other of all) if (other !== dialog && other.isOpen()) other.close();
      dialog.open(trigger);
    },
  });
  const route = (type, targets) => api.on(type, message => {
    for (const t of targets) t.update(message);
  });
  route('archive-pack-preview-result', [pack]);
  route('archive-packed', [pack, packed]);
  route('archive-state', [pack, locations]);
  // Die Frage gehört in den Dialog „Ablageorte“; ein anderer offener Dialog schließt (ein Dialog zur Zeit).
  api.on('archive-folder-ask', message => {
    for (const other of [pack, packed]) if (other.isOpen()) other.close();
    locations.update(message);
  });
  route('archive-locations-list', [locations]);
  route('banner', [locations]);
  return {
    pack: wrap(pack),
    packed: wrap(packed),
    locations: wrap(locations),
    isOpen: () => all.some(d => d.isOpen()),
  };
}
