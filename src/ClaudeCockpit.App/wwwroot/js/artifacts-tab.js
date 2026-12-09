// artifacts-tab.js – Reiter „Artefakte“ der Seitenleiste
// Stand: 2026-12-06

import { bindRadioKeys, dropAttr, el, moveFocus, onPress, placeInOrder, scrollWithin, setAttr, setClass, setHidden, setText } from './dom.js';
import { attachListMenu, createMenuHold } from './context-menu.js';
import {
  artifactRows, canCopyRow, canOpenRow, currentCount, filterRows, metaText, projectHeadParts, projectRows, searchStatus, sortRows, tabDot,
} from './artifact-format.js';
import { PROJECT_SORTS, PROJECT_SORT_LABELS, createProjectPrefs, projectVisible } from './artifact-project-prefs.js';
import { icon, setIcon } from './icons.js';
import { artifactsTexts as T } from './texts/artifacts.js';

/** Symbole des Pfeils am Kopf „Ganzes Projekt“ (Namen aus ICONS): aufgeklappt bzw. zugeklappt. */
export const PROJECT_ARROW_ICONS = Object.freeze({ open: 'chevronDown', closed: 'chevronRight' });

const COPIED_MS = 1500;
const GROUPS = Object.freeze(['current', 'project']);
const CURRENT_HEAD = T.list.currentHead;
const EMPTY_TEXT = T.list.emptyText;
const EMPTY_HINT = T.list.emptyHint;
const NO_HITS = T.list.noHits;
const PROJECT_EMPTY = T.list.projectEmpty;
const PROJECT_NOTE = T.list.projectNote;
const SEARCH_PLACEHOLDER = T.list.searchPlaceholder;
const SEARCH_LABEL = T.list.searchLabel;
const SORT_LABEL = T.list.sortLabel;
const SEARCH_MAX = '200';

/**
 * @param {HTMLElement} panel
 * @param {{ send: (type: string, fields: object) => void, onEscape?: (ev: KeyboardEvent) => void,
 *           onFocusLost?: () => void, menu?: { open: (spec: object) => boolean, closeIfDetached: (options?: object) => void },
 *           notice?: (text: string) => void, now?: () => number,
 *           onState?: (state: { count: number, dot: boolean }) => void, onShow?: ((key: string) => void) | null }} handlers
 *           menu: createContextMenu, notice: kurzer Hinweis nach „Link kopiert“, onShow: nach artifact-view-open (Stufe B)
 * @returns {{ update(snapshot: object | null): void, updateProject(message: object | null): void,
 *            setPrefs(prefs: { sort?: string, open?: boolean } | null): void, focus(): void, shown(): void, hidden(): void,
 *            setInApp(on: boolean): void, setCovered(on: boolean): void }}
 */
export function createArtifactsTab(panel, {
  send, onEscape = null, onFocusLost = null, menu = null, notice = null, now = () => Date.now(), onState = null, onShow = null,
} = {}) {
  void onEscape;

  // ---------- Gerüst (feste Vorlage) ----------

  const search = el('input', {
    className: 'artifacts-search',
    attrs: {
      id: 'artifacts-search', type: 'search', placeholder: SEARCH_PLACEHOLDER, 'aria-label': SEARCH_LABEL,
      autocomplete: 'off', spellcheck: 'false', maxlength: SEARCH_MAX,
    },
  });
  // Ansage der Treffer für Bildschirmleser; nicht der Kopf selbst, sonst hörte man „liest nach … p %“ bis 4-mal je Sekunde.
  const searchLive = el('span', { className: 'visually-hidden', attrs: { id: 'artifacts-search-status', 'aria-live': 'polite' } });
  // Die Lupe ist Zierde (aria-hidden, per CSS im Feld links); das Feld trägt den Namen.
  const head = el('div', { className: 'artifacts-head', attrs: { role: 'search' } }, icon('search'), search, searchLive);

  const currentLabel = el('span', { className: 'files-group__label', text: CURRENT_HEAD });
  const currentCountNode = el('span', { className: 'wb-count' });
  setHidden(currentCountNode, true);
  const currentHead = el('h3', { className: 'files-group__head artifacts-group__head', attrs: { id: 'artifacts-current-head' } },
    currentLabel, currentCountNode);
  const emptyBox = el('div', { className: 'artifacts-none' },
    el('p', { className: 'artifacts-empty', text: EMPTY_TEXT }), el('p', { className: 'artifacts-hint', text: EMPTY_HINT }));
  const noHits = el('p', { className: 'artifacts-nohits', text: NO_HITS });
  const currentList = el('div', {
    className: 'files-group__list', attrs: { id: 'artifacts-current-list', role: 'list', 'aria-labelledby': 'artifacts-current-head' },
  });
  const currentSection = el('section', { className: 'files-group artifacts-group', dataset: { group: 'current' } },
    currentHead, emptyBox, noHits, currentList);

  const arrow = el('span', { className: 'artifacts-project__arrow', attrs: { 'aria-hidden': 'true' } });
  const projectLabel = el('span', { className: 'artifacts-project__label' });
  const projectCount = el('span', { className: 'wb-count' });
  const projectExtra = el('span', { className: 'artifacts-project__extra' });
  setHidden(projectCount, true);
  setHidden(projectExtra, true);
  const toggle = el('button', {
    className: 'artifacts-project__toggle',
    attrs: { id: 'artifacts-project-toggle', type: 'button', 'aria-expanded': 'false', 'aria-controls': 'artifacts-project-content' },
  }, arrow, projectLabel, projectCount, projectExtra);
  // Sortierung als Segment: ein Tab-Halt (rollender
  // tabindex), Pfeiltasten wählen beim Bewegen und fokussieren, die Meldung artifacts-project-prefs geht je Wechsel einmal.
  const sortOptions = new Map(PROJECT_SORTS.map(value => [value, el('button', {
    className: 'wb-seg__opt',
    attrs: { type: 'button', role: 'radio', 'aria-checked': 'false', tabindex: '-1' },
    dataset: { sort: value },
    text: PROJECT_SORT_LABELS[value],
  })]));
  const sort = el('div', {
    className: 'wb-seg artifacts-project__sort', attrs: { id: 'artifacts-project-sort', role: 'radiogroup', 'aria-label': SORT_LABEL },
  }, ...sortOptions.values());
  const projectHeadRow = el('div', { className: 'artifacts-project__head' },
    el('h3', { className: 'artifacts-project__heading' }, toggle), sort);
  const note = el('p', { className: 'artifacts-project__note', text: PROJECT_NOTE });
  const projectEmpty = el('p', { className: 'artifacts-project__empty', text: PROJECT_EMPTY });
  const projectList = el('div', {
    className: 'files-group__list', attrs: { id: 'artifacts-project-list', role: 'list', 'aria-labelledby': 'artifacts-project-toggle' },
  });
  const projectContent = el('div', { className: 'artifacts-project__content', attrs: { id: 'artifacts-project-content' } },
    note, projectEmpty, projectList);
  const projectSection = el('section', { className: 'files-group artifacts-group', dataset: { group: 'project' } },
    projectHeadRow, projectContent);

  const body = el('div', { className: 'artifacts-body' }, currentSection, projectSection);
  panel.append(head, body);
  const lists = { current: currentList, project: projectList };

  // ---------- Zustand ----------

  const rows = new Map(); // Schlüssel → { node, main, symbol, dot, dotText, title, change, metaLine, session, actions, open, copy, copyText, row, group, timer }
  let shownOrder = { current: [], project: [] };
  let snapshot = null;
  let project = null; // { entries } aus der letzten Nachricht artifacts-project mit Einträgen
  let readState = { reading: false, progress: null };
  let counts = { count: null, matches: null }; // null = noch unbekannt (vor der ersten Liste des Verzeichnisses)
  let query = '';
  let visible = false; // Schublade offen und Reiter „Artefakte“ vorn (shown/hidden)
  let seenAt = 0;
  let hovering = false;
  const rovers = { current: null, project: null }; // Schlüssel der Haltestelle je Liste
  let reported = null;
  let inApp = false; // Stufe B: Klick und Enter zeigen das Artefakt in der Anzeige claude.ai
  let covered = false; // Stufe B: die Anzeige belegt den Reiter, die Liste ist nicht zu sehen
  let sentVisible = false; // zuletzt gemeldete Sichtbarkeit von „Ganzes Projekt“ (der Host beginnt mit false)
  const prefs = createProjectPrefs();
  const isOpen = () => prefs.current().open;
  const menuHold = createMenuHold(() => {
    if (!frozen()) render({ hold: false });
  });

  const frozen = () => {
    if (hovering && !(panel.clientHeight > 0)) hovering = false;
    return hovering || menuHold.held();
  };

  // ---------- Handlungen ----------

  /** Im Browser öffnen (Stufe A; der Knopf „Öffnen“ immer). */
  function openRow(key) {
    const record = rows.get(key);
    if (!record || !canOpenRow(record.row)) return;
    if (inApp) send('artifact-open-browser', { key }); // der Host holt den Link, öffnet ihn im Browser, nie in der Anzeige
    else send('open-link', { uri: record.row.url });
    send('artifact-seen', { key });
  }

  /** In der Anzeige claude.ai zeigen: nur der Schlüssel geht an den Host. */
  function showRow(key) {
    send('artifact-view-open', { key });
    send('artifact-seen', { key });
    if (onShow) onShow(key);
  }

  /** Klick oder Enter auf die Zeile: mit Einstellung in die Anzeige, sonst in den Browser. */
  function pressRow(key) {
    const record = rows.get(key);
    if (!record || !canOpenRow(record.row)) return;
    if (inApp) showRow(key);
    else openRow(key);
  }

  function copyLink(key, button) {
    const record = rows.get(key);
    if (!record || !canCopyRow(record.row)) return;
    send('clipboard-write', { text: record.row.url });
    if (button) {
      const text = record.copyText;
      setText(text, T.list.copied);
      if (record.timer !== null) clearTimeout(record.timer);
      record.timer = setTimeout(() => {
        record.timer = null;
        setText(text, T.list.copyLink);
      }, COPIED_MS);
    } else if (notice) {
      notice(T.list.linkCopied);
    }
  }

  function sendPrefs() {
    const current = prefs.current();
    send('artifacts-project-prefs', { sort: current.sort, open: current.open });
  }

  // ---------- Zeilen ----------

  function makeRow(key) {
    const symbol = el('span', { className: 'artifact-row__symbol', attrs: { 'aria-hidden': 'true' } });
    // Punkt „neu“: nur ein Kreis per CSS (kein Zeichen); gesprochen wird „Neu: “ im verborgenen Text daneben.
    const dot = el('span', { className: 'artifact-row__dot', attrs: { 'aria-hidden': 'true' } });
    const dotText = el('span', { className: 'visually-hidden' });
    const title = el('span', { className: 'artifact-row__title' });
    const first = el('span', { className: 'artifact-row__first' }, symbol, title, dot, dotText);
    const change = el('span', { className: 'artifact-row__change', attrs: { 'aria-hidden': 'true' } });
    const metaLine = el('span', { className: 'artifact-row__meta-text' });
    const meta = el('span', { className: 'artifact-row__meta' }, change, metaLine);
    const session = el('span', { className: 'artifact-row__session' });
    const main = el('button', { className: 'file-row__main artifact-row__main', attrs: { type: 'button', tabindex: '-1' } }, first, meta, session);
    const open = el('button', { className: 'button file-action', attrs: { type: 'button' } },
      icon('external', { size: 'small' }), el('span', { className: 'file-action__label', text: T.list.open }));
    const copyText = el('span', { text: T.list.copyLink, attrs: { 'aria-live': 'polite' } });
    const copy = el('button', { className: 'button file-action', attrs: { type: 'button' } }, copyText);
    const actions = el('div', { className: 'file-actions artifact-row__actions', attrs: { role: 'group' } }, open, copy);
    const node = el('div', { className: 'artifact-row', attrs: { role: 'listitem' }, dataset: { key } }, main, actions);
    const record = { node, main, symbol, dot, dotText, title, change, metaLine, session, actions, open, copy, copyText, row: null, group: null, timer: null };
    onPress(main, () => pressRow(key));
    onPress(open, () => openRow(key));
    copy.addEventListener('click', () => copyLink(key, copy));
    main.addEventListener('focusin', () => {
      if (record.group !== null) rovers[record.group] = key;
      syncRover();
    });
    return record;
  }

  function fill(record, row, group) {
    record.row = row;
    record.group = group;
    const inProject = group === 'project';
    setIcon(record.symbol, row.icon);
    setText(record.title, row.title);
    setIcon(record.change, row.changeIcon, { size: 'small' });
    setText(record.metaLine, metaText(row));
    // Zeile 3 nur in „Ganzes Projekt“ (Gespräch des letzten Bezugs); Tooltip mit dem ganzen Text (die Zeile kürzt mit „…“).
    const sessionText = inProject && typeof row.sessionText === 'string' ? row.sessionText : '';
    setText(record.session, sessionText);
    setHidden(record.session, sessionText === '');
    if (sessionText !== '') setAttr(record.session, 'title', sessionText);
    else dropAttr(record.session, 'title');
    setClass(record.node, row.deleted ? 'artifact-row artifact-row--deleted' : 'artifact-row');
    // Punkte nur in „Dieses Gespräch“.
    const dotOn = !inProject && row.unseen === true;
    setHidden(record.dot, !dotOn);
    setText(record.dotText, dotOn ? T.list.dotNew : '');
    setAttr(record.main, 'title', row.url !== '' ? row.url : row.title);
    if (row.deleted) setAttr(record.main, 'aria-disabled', 'true');
    else dropAttr(record.main, 'aria-disabled');
    setHidden(record.open, !canOpenRow(row));
    setHidden(record.copy, !canCopyRow(row));
  }

  /** Gezeigte Schlüssel einer Liste in ihrer Anordnung (zugeklappt: keine). */
  function listKeys(group) {
    if (group === 'project' && !isOpen()) return [];
    const keys = [];
    for (const key of shownOrder[group]) if (rows.has(key)) keys.push(key);
    return keys;
  }

  /** Haltestelle je Liste: die zuletzt fokussierte Zeile, sonst die erste. */
  function syncRover() {
    for (const group of GROUPS) {
      const keys = listKeys(group);
      if (rovers[group] === null || !keys.includes(rovers[group])) rovers[group] = keys.length > 0 ? keys[0] : null;
    }
    for (const [key, record] of rows) setAttr(record.main, 'tabindex', key === rovers[record.group] ? '0' : '-1');
  }

  /** Anordnung halten: vorige Reihenfolge der noch vorhandenen, neue ans Ende. */
  function held(previous, wanted) {
    const present = new Set(wanted);
    const kept = previous.filter(key => present.has(key));
    const known = new Set(kept);
    for (const key of wanted) if (!known.has(key)) kept.push(key);
    return kept;
  }

  /** Zeilen beider Gruppen nach Suche und Sortierung; zugeklappt nur Zahl und Treffer von „Ganzes Projekt“. */
  function computeView() {
    const t = now();
    const current = artifactRows(snapshot, t, project).current;
    const all = projectRows(project, snapshot, t);
    const hits = filterRows(all, query);
    return {
      current: filterRows(current, query),
      currentTotal: current.length,
      project: isOpen() ? sortRows(hits, prefs.current().sort) : [],
      projectTotal: all.length,
      projectMatches: hits.length,
    };
  }

  function renderProjectHead() {
    const open = isOpen();
    setIcon(arrow, open ? PROJECT_ARROW_ICONS.open : PROJECT_ARROW_ICONS.closed, { size: 'small' });
    const parts = projectHeadParts({
      count: counts.count, matches: counts.matches, query, reading: readState.reading, progress: readState.progress,
    });
    setText(projectLabel, parts.label);
    setText(projectCount, parts.count === null ? '' : String(parts.count));
    setHidden(projectCount, parts.count === null);
    setText(projectExtra, parts.extra);
    setHidden(projectExtra, parts.extra === '');
    setAttr(toggle, 'aria-expanded', open ? 'true' : 'false');
  }

  /** Gewählte Option: aria-checked, genau eine Haltestelle (rollender tabindex). */
  function syncSort() {
    const value = prefs.current().sort;
    for (const [key, option] of sortOptions) {
      setAttr(option, 'aria-checked', key === value ? 'true' : 'false');
      setAttr(option, 'tabindex', key === value ? '0' : '-1');
    }
  }

  function render({ hold }) {
    const view = computeView();
    const byGroup = { current: view.current, project: view.project };
    const focused = document.activeElement;
    const keep = focused && panel.contains(focused) ? focused : null;
    const lostKey = keep !== null ? keyOf(keep) : null;
    const lostGroup = lostKey !== null ? rows.get(lostKey).group : null;
    const before = lostGroup !== null ? listKeys(lostGroup) : [];
    const seen = new Set();
    const next = { current: [], project: [] };
    for (const group of GROUPS) {
      const byKey = new Map();
      for (const row of byGroup[group]) if (!seen.has(row.key) && row.key !== '') { seen.add(row.key); byKey.set(row.key, row); }
      let order = [...byKey.keys()];
      if (hold) order = held(shownOrder[group], order);
      const nodes = [];
      for (const key of order) {
        let record = rows.get(key);
        if (!record) {
          record = makeRow(key);
          rows.set(key, record);
        }
        fill(record, byKey.get(key), group);
        nodes.push(record.node);
      }
      next[group] = order;
      placeInOrder(lists[group], nodes);
    }
    for (const [key, record] of rows) {
      if (seen.has(key)) continue;
      if (record.timer !== null) clearTimeout(record.timer);
      record.node.remove();
      rows.delete(key);
    }
    shownOrder = next;
    setText(currentCountNode, view.currentTotal > 0 ? String(view.currentTotal) : '');
    setHidden(currentCountNode, view.currentTotal === 0);
    setHidden(emptyBox, view.currentTotal > 0);
    setHidden(noHits, !(view.currentTotal > 0 && next.current.length === 0));
    // Zahl und Leertext erst, wenn das Verzeichnis eine Liste geschickt hat; die früheren
    // Einträge des Trackers stehen schon vorher in der Liste.
    const known = project !== null;
    counts = { count: known ? view.projectTotal : null, matches: known ? view.projectMatches : null };
    renderProjectHead();
    setText(searchLive, searchStatus({ query, current: view.current.length, project: counts.matches }));
    setHidden(projectContent, !isOpen());
    setHidden(projectEmpty, !known || view.projectTotal > 0);
    syncRover();
    if (keep !== null && panel.contains(keep) && keep.closest('[hidden]') !== null) refocusHidden(keep);
    else if (keep !== null && document.activeElement !== keep && panel.contains(keep)) keep.focus({ preventScroll: true });
    else if (keep !== null && !panel.contains(keep)) refocusAfterLoss(before, lostKey, lostGroup);
    if (menu) menu.closeIfDetached();
  }

  /** Schlüssel der Zeile, in der `node` liegt (aufwärts bis zum Reiter), sonst null. */
  function keyOf(node) {
    for (let n = node; n && n !== panel; n = n.parentNode) {
      const key = n.dataset ? n.dataset.key : undefined;
      if (key !== undefined && rows.has(key) && rows.get(key).node === n) return key;
    }
    return null;
  }

  /** Das fokussierte Element ist noch da, aber verborgen (Knopf eines gelöschten Eintrags): der Fokus fiele sonst auf body. Er
   *  geht an den Hauptknopf derselben Zeile, sonst an die Haltestelle ihrer Liste, sonst onFocusLost. */
  function refocusHidden(keep) {
    const own = keyOf(keep);
    const group = own !== null ? rows.get(own).group : null;
    const target = (own !== null ? rows.get(own) : null) ?? (group !== null ? rows.get(rovers[group]) : null) ?? null;
    if (target !== null && target.main.closest('[hidden]') === null) target.main.focus({ preventScroll: true });
    if ((target === null || document.activeElement !== target.main) && onFocusLost) onFocusLost();
  }

  /** Die Zeile mit dem Fokus ist weg: die nächste derselben Liste, sonst die vorige; sonst in „Ganzes Projekt“ der Kopf der
   *  Gruppe, in „Dieses Gespräch“ onFocusLost (wie Stufe A). */
  function refocusAfterLoss(order, lostKey, group) {
    const at = order.indexOf(lostKey);
    let next = null;
    for (let i = at + 1; at >= 0 && next === null && i < order.length; i++) next = rows.get(order[i]) ?? null;
    for (let i = at - 1; at >= 0 && next === null && i >= 0; i--) next = rows.get(order[i]) ?? null;
    if (next !== null) next.main.focus({ preventScroll: true });
    if (next !== null && document.activeElement === next.main) return;
    if (group === 'project' && toggle.closest('[hidden]') === null) {
      toggle.focus({ preventScroll: true });
      if (document.activeElement === toggle) return;
    }
    if (onFocusLost) onFocusLost();
  }

  // ---------- Tastatur und Maus ----------

  panel.addEventListener('keydown', ev => {
    if (ev.ctrlKey || ev.altKey || ev.metaKey || ev.shiftKey || ev.isComposing) return;
    const key = keyOf(ev.target);
    if (key === null || rows.get(key).main !== ev.target) return;
    const target = moveFocus(listKeys(rows.get(key).group), key, ev.key);
    if (target === null) return;
    ev.preventDefault();
    const record = rows.get(target);
    if (!record) return;
    record.main.focus({ preventScroll: true });
    scrollWithin(body, record.node, { block: 'nearest' });
  });

  /** Neuer Suchtext (Tippen, Löschknopf des Felds, Esc): beide Gruppen sofort neu, ohne die Anordnung zu halten. */
  function applyQuery() {
    if (search.value === query) return;
    query = search.value;
    render({ hold: false });
  }

  search.addEventListener('input', applyQuery);
  search.addEventListener('search', applyQuery);
  // Das Esc, das das Feld geleert hat, ist noch gedrückt: seine Wiederholungen gehen nirgends hin – sonst sähen sie ein leeres Feld und schlössen über die Seitenleiste auch die Detailansicht.
  let escHeld = false;
  search.addEventListener('keydown', ev => {
    if (ev.key === 'Escape' && ev.repeat && escHeld) {
      ev.preventDefault();
      ev.stopPropagation();
      return;
    }
    if (!ev.repeat) escHeld = false; // ein neues Drücken beendet das Verschlucken (falls das keyup fehlte)
    if (ev.key !== 'Escape' || ev.ctrlKey || ev.altKey || ev.shiftKey || ev.metaKey || ev.isComposing) return;
    if (search.value === '') return; // leer: Esc gehört der Seitenleiste
    ev.preventDefault();
    ev.stopPropagation();
    escHeld = true;
    search.value = '';
    applyQuery();
  });
  search.addEventListener('keyup', ev => {
    if (ev.key === 'Escape') escHeld = false;
  });
  search.addEventListener('blur', () => { escHeld = false; });

  // onPress (dom.js): Enter schaltet beim Drücken genau einmal, Wiederholungen ohne Klick des Browsers und ohne Wirkung; die
  // Leertaste klickt erst beim Loslassen.
  onPress(toggle, () => {
    const opening = !isOpen();
    // Zuklappen mit dem Fokus in der Liste: auf den Kopf, bevor die Zeilen verschwinden (sonst fiele er ins Nichts).
    if (!opening && projectContent.contains(document.activeElement)) toggle.focus({ preventScroll: true });
    prefs.choose({ open: opening }, now());
    render({ hold: false });
    reportProject();
    sendPrefs();
  });

  function chooseSort(value, focus) {
    if (!sortOptions.has(value)) return;
    if (value !== prefs.current().sort) {
      prefs.choose({ sort: value }, now());
      syncSort();
      render({ hold: false });
      sendPrefs();
    }
    if (focus) sortOptions.get(value).focus({ preventScroll: true });
  }

  for (const [value, option] of sortOptions) {
    onPress(option, () => chooseSort(value, false));
  }
  // Pfeile, Pos1 und Ende: eine Tastenführung für alle Radiogruppen (dom.js); die Reihenfolge der Knöpfe ist die von PROJECT_SORTS.
  bindRadioKeys([...sortOptions.values()], at => chooseSort(PROJECT_SORTS[at], true));

  panel.addEventListener('pointerenter', () => { hovering = true; });
  panel.addEventListener('pointerleave', () => {
    hovering = false;
    if (!menuHold.held()) render({ hold: false });
  });

  // ---------- Kontextmenü ----------

  function findRow(target) {
    for (let node = target; node && node !== panel; node = node.parentNode) {
      const holder = node.parentNode;
      const key = holder && holder.dataset ? holder.dataset.key : undefined;
      const record = key !== undefined ? rows.get(key) : undefined;
      // Nur der Knopf der Zeile; gelöschte Einträge haben kein Menü.
      if (record && record.main === node) return canOpenRow(record.row) ? { key, anchor: node } : null;
    }
    return null;
  }

  if (menu) {
    attachListMenu(panel, {
      find: findRow,
      show: (found, place) => {
        const key = found.key;
        const group = rows.get(key).group;
        const order = listKeys(group);
        const held = rows.get(key).row;
        const spec = Object.assign({}, place, {
          anchor: found.anchor,
          fallback: () => refocusAfterLoss(order, key, group),
          items: inApp
            ? [{ id: 'view', label: T.list.menuView }, { id: 'central', label: T.list.menuCentral },
              { id: 'open', label: T.list.open }, { id: 'copy', label: T.list.copyLink }]
            : [{ id: 'open', label: T.list.open }, { id: 'copy', label: T.list.copyLink }],
          onChoose: id => {
            if (id === 'view') {
              showRow(key);
            } else if (id === 'central') {
              send('artifact-tab', { action: 'to-central', key }); // nur der Schlüssel, der Host holt den Link
            } else if (id === 'open') {
              if (inApp) send('artifact-open-browser', { key });
              else send('open-link', { uri: held.url });
              send('artifact-seen', { key });
            } else if (id === 'copy') {
              send('clipboard-write', { text: held.url });
              if (notice) notice(T.list.linkCopied);
            }
          },
        });
        menuHold.show(spec, full => menu.open(full));
      },
    });
  }

  // ---------- Meldungen an Seitenleiste und Host ----------

  function report() {
    const seeing = visible && !covered; // die Liste ist wirklich zu sehen
    if (seeing) seenAt = now();
    const state = { count: currentCount(snapshot, project), dot: !seeing && tabDot(snapshot, seenAt, project) };
    if (reported !== null && reported.count === state.count && reported.dot === state.dot) return;
    reported = state;
    if (onState) onState(state);
  }

  /** artifacts-project-visible nur bei Änderung. */
  function reportProject() {
    const seeing = projectVisible({ shown: visible, covered, open: isOpen() });
    if (seeing === sentVisible) return;
    sentVisible = seeing;
    send('artifacts-project-visible', { visible: seeing });
  }

  syncSort();
  render({ hold: false });

  return {
    /** Neuer Schnappschuss der Nachricht `artifacts`. */
    update(next) {
      snapshot = next && typeof next === 'object' ? next : null;
      render({ hold: frozen() });
      report();
    },
    /** Nachricht `artifacts-project` des Verzeichnisses: entries null (oder fehlend) = unverändert, reading, progress. */
    updateProject(message) {
      if (!message || typeof message !== 'object') return;
      readState = { reading: message.reading === true, progress: Number.isFinite(message.progress) ? message.progress : null };
      if (Array.isArray(message.entries)) {
        project = { entries: message.entries };
        render({ hold: frozen() });
        report(); // „gelöscht“ aus dem Verzeichnis ändert Zahl und Punkt am Reiter
      } else {
        renderProjectHead();
      }
    },
    setPrefs(raw) {
      if (!prefs.fromConfig(raw && typeof raw === 'object' ? raw : null, now())) return;
      syncSort();
      render({ hold: frozen() });
      reportProject();
    },
    /** Der Reiter ist sichtbar geworden (Schublade offen, Reiter vorn): Neues gilt als gesehen (Punkt am Reiter und am Knopf weg). */
    shown() {
      visible = true;
      report();
      reportProject();
    },
    /** Der Reiter ist verborgen (anderer Reiter, Schublade zu). */
    hidden() {
      visible = false;
      report();
      reportProject();
    },
    /** Die Anzeige claude.ai belegt den Reiter (angedockt) bzw. gibt ihn frei. */
    setCovered(on) {
      covered = on === true;
      report();
      reportProject();
    },
    /** Einstellung artifacts.inApp (config.sidebar.artifactsInApp bzw. die Wahl im Menü „⚙“; Stufe B). */
    setInApp(on) {
      inApp = on === true;
    },
    /** Fokus auf die Haltestelle von „Dieses Gespräch“, sonst von „Ganzes Projekt“, sonst ins Suchfeld. */
    focus() {
      syncRover();
      for (const group of GROUPS) {
        const record = rovers[group] !== null ? rows.get(rovers[group]) : null;
        if (record) {
          record.main.focus({ preventScroll: true });
          return;
        }
      }
      search.focus({ preventScroll: true });
    },
  };
}
