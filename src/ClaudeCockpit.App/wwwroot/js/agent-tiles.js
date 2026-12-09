// agent-tiles.js – Agenten-Kacheln im Reiter „Agenten“ der Seitenleiste
// Zweck: zeichnet die Entscheidungen aus agent-groups.js ins DOM: Gruppen (Angeheftet, Wartet, Läuft, Untätig, Fertig,
//        Frühere Sitzung) mit Überschrift, Kacheln mit Kopf, Kennzahlen, Arbeitszeilen, Wartegrund und Teammate-
//        Hinweis, die Zeile „‹n› fertig“, Workflow-Kacheln mit Zähler, Gate-Zeilen, aufklappbaren Agenten und „⧉“
//        (Im Agentenfenster zeigen), den Leersatz. Gestaltung in css/agents.css.
// Stand: 2026-12-06

import { el, onPress, ignoreHeldEnter, setText, setAttr, setClass, setData, setHidden, dropAttr, placeInOrder, scrollWithin } from './dom.js';
import { icon, setIcon } from './icons.js';
import { POINTER_FOCUS_TAKE } from './pointer-focus.js';
import { BACKGROUND_FRAME, backgroundSessions, sidebarLineParts } from './background-format.js';
import { stateView, isActiveState, isFinalState, collapseDoneMs, parseTime, stateCounts } from './agent-states.js';
import {
  TILE_MAX_RECENT, buildTiles, groupTiles, freezeLayout, distributeHeight, tileText,
  foldIdleMembers, diffSignatures,
} from './agent-groups.js';
import { createTaskBlock, createTeamFrame } from './team-frame.js';
import {
  createTileView, createTileHead, drawTileHead, drawBody, tileLine, tileMark, drawCounts, createMoreLine, drawMoreLine,
} from './agent-tile-view.js';
import { agentsTexts as T } from './texts/agents.js';

const EMPTY_TEXT = T.list.emptyText;
const EMPTY_TITLE = T.list.emptyTitle;
/** Schlüssel des Aufgabenblocks ohne Team in ui.tasksExpanded (Rahmen: t:‹teamKey›). */
const SESSION_TASKS = 'session';
const TICK_MS = 1000;
/** Zustandssymbol (ICONS-Name) je Gruppe; „Angeheftet“ und „Frühere Sitzung“ haben keines. */
const GROUP_ICONS = Object.freeze({ waiting: 'waiting', running: 'running', idle: 'idle', done: 'done' });
const SMALL = Object.freeze({ size: 'small' });
const SVG_NS = 'http://www.w3.org/2000/svg';
// Reißzwecke, schräg (16 × 16).
const PIN_PATH = 'M9.75 2.25 13.75 6.25 12.25 6.75 9.75 9.25 10 11.75 8.75 13 3 7.25 4.25 6 6.75 6.25 9.25 3.75Z M5.75 10.25 2.5 13.5';

function px(value) {
  const n = parseFloat(value);
  return Number.isFinite(n) ? n : NaN;
}

function isBusy(state) {
  return state === 'running' || state === 'waiting';
}

function pinIcon() {
  const svg = document.createElementNS(SVG_NS, 'svg');
  svg.setAttribute('class', 'button__icon');
  svg.setAttribute('viewBox', '0 0 16 16');
  svg.setAttribute('aria-hidden', 'true');
  const path = document.createElementNS(SVG_NS, 'path');
  path.setAttribute('d', PIN_PATH);
  path.setAttribute('fill', 'none');
  path.setAttribute('stroke', 'currentColor');
  path.setAttribute('stroke-width', '1.5');
  path.setAttribute('stroke-linejoin', 'round');
  svg.append(path);
  return svg;
}

function layoutKey(groups) {
  return groups.map(g => `${g.id}:${g.heading}:${g.keys.join(',')}/${g.collapsed.join(',')}`).join(';');
}

/** Vergleichswert eines Ergebnisses von foldIdleMembers (Signatur des Rahmens, Takt); null = Rahmen zugeklappt. */
function foldKey(fold) {
  if (!fold) return '';
  const idle = fold.idle;
  const line = idle ? [idle.count, idle.expanded ? 1 : 0, idle.more ? 1 : 0, ...idle.names].join(',') : '';
  return `${fold.shownIds.join(',')}/${line}`;
}

/**
 * @param {HTMLElement} panel Reiter „Agenten“ (sidebar.panel)
 * @param {{ send?: (type: string, fields: object) => void, onOpen?: (agentId: string) => void }} handlers
 *   send wie bridge.send (für „agent-window-open“); onOpen bei Klick auf eine Agenten-Kachel
 */
export function createAgentTiles(panel, { send, onOpen } = {}) {
  // Leere Liste: Symbol 32 px, Titel und Satz.
  const empty = el('div', { className: 'sidebar__empty' }, icon('agents', { size: 'large' }),
    el('p', { className: 'sidebar__empty-title', text: EMPTY_TITLE }), el('p', { className: 'sidebar__empty-text', text: EMPTY_TEXT }));
  const stack = el('div', { className: 'tile-stack' });
  // Aufgaben ohne Team: oben, vor Leersatz und Kacheln; id für Rauchtest und Gestaltung.
  const sessionBlock = createTaskBlock({
    progress: true, owners: 'auto', onToggle: () => toggleTasks(SESSION_TASKS),
  });
  setClass(sessionBlock.root, 'task-block task-block--session');
  setAttr(sessionBlock.root, 'id', 'session-tasks');
  // Kasten bei offenem Agentenfenster: Zählerzeile, wartende Agenten, Knopf zum Fenster.
  const windowSummary = el('p', { className: 'agent-window-box__summary' });
  const windowList = el('div', {
    className: 'tile-list agent-window-box__list', attrs: { role: 'list', 'aria-label': T.list.waitingAgents },
  });
  const windowButton = el('button', {
    className: 'button sidebar__agent-window', attrs: { type: 'button', id: 'sidebar-agent-window' },
  }, icon('agentWindow'), T.list.allInWindow);
  onPress(windowButton, () => { if (send) send('agent-window-open', {}); });
  const windowBox = el('div', { className: 'agent-window-box' }, windowSummary, windowList, windowButton);
  windowBox.hidden = true;
  // Zeile der Hintergrund-Sitzungen: „‹n› im Hintergrund“ und, mit Wartenden, „ · ‹Symbol waiting› ‹w› warten“.
  const backgroundCount = el('span', { className: 'sidebar-background__count' });
  const backgroundWaitingLabel = el('span');
  const backgroundWaiting = el('span', { className: 'sidebar-background__waiting' }, ' · ',
    el('span', { className: 'aw-count state-waiting' }, icon('waiting', SMALL), ' ',
      backgroundWaitingLabel));
  const backgroundButton = el('button', {
    className: 'sidebar-background', attrs: { type: 'button', id: 'sidebar-background', title: T.list.showInWindow },
  }, backgroundCount);
  backgroundButton.hidden = true;
  onPress(backgroundButton, () => { if (send) send('agent-window-open', { frame: BACKGROUND_FRAME }); });
  panel.replaceChildren(backgroundButton, sessionBlock.root, empty, stack, windowBox);

  const ui = {
    pinned: [], collapseDoneMs: collapseDoneMs(null), doneExpanded: false, earlierExpanded: null,
    finalSince: {},
    collapsedFrames: new Set(), // Schlüssel t:… zugeklappter Rahmen
    tasksExpanded: new Set(), // t:… bzw. SESSION_TASKS mit aufgeklappter Aufgabenliste
    idleExpanded: new Set(), // t:… mit aufgeklappter Zeile „‹n› untätig“
    idleSince: Object.create(null), // Agenten-Kennung → ms: zuerst untätig gesehen
  };
  let folds = new Map(); // Schlüssel des aufgeklappten, gezeichneten Rahmens → foldIdleMembers des letzten Zeichnens
  let lastSnapshot = null; // letzte Nachricht agents (snapshot)
  let teamsList = null; // TeamDto[] der letzten Nachricht team, null = noch keine
  let sessionTasks = null; // TaskListDto ohne Team oder null
  let teamsVersion = -1; // gezeichnete Version von team (der Handschlag schickt 0)
  let tiles = []; // buildTiles(lastSnapshot, teamsList): nur die oberste Ebene
  let byKey = new Map(); // Schlüssel → Kachel, dazu die Mitglieder der Rahmen (a:‹id›, inTeam)
  let layout = null; // zuletzt gezeichnete Gruppen (Grundlage fürs Einfrieren)
  let signatures = null; // Schlüssel → Signatur der gezeichneten Kacheln
  const records = new Map(); // Schlüssel → Elemente einer sichtbaren Kachel
  const sections = new Map(); // Gruppen-Id → Elemente der Gruppe
  const expandedRuns = new Set(); // Schlüssel aufgeklappter Workflow-Kacheln
  let selectedId = null;
  let hovering = false;
  let recent = TILE_MAX_RECENT; // Arbeitszeilen je laufender oder wartender Kachel (distributeHeight)
  let metrics = null; // { lineHeight, tileChrome, tileGap, padding }
  let measurePending = false;
  let tickTimer = null;
  let windowOpen = false; // Agentenfenster offen: der Reiter zeigt nur den Kasten
  const waitViews = new Map(); // Agenten-Kennung → createTileView der wartenden Agenten im Kasten
  let waitOrder = []; // Kennungen in der gezeichneten Reihenfolge (Grundlage fürs Einfrieren)

  // ---------- Zustand je Kachel ----------

  function recentOf(tile) {
    return isBusy(tile.state) ? recent : TILE_MAX_RECENT;
  }

  /** Trägt die Kachel die Wahl? Ein Rahmen nie – die gewählte Mitglieds-Kachel trägt sie selbst. */
  function selectedIn(tile) {
    if (selectedId === null || tile.type === 'team') return false;
    return tile.type === 'workflow' ? tile.children.includes(selectedId) : tile.agent.id === selectedId;
  }

  /** Form des Datensatzes: Rahmen, Mitglieds-Kachel (ohne 📌) oder Kachel der obersten Ebene. */
  function shapeOf(tile) {
    if (tile.type === 'team') return 'team';
    return tile.inTeam === true ? 'member' : tile.type;
  }

  function signatureOf(tile, fold = null) {
    if (tile.type === 'team') {
      // Inhalt des Rahmens: Teams und Aufgaben (Version von team), Mitglieder (Kopfzahl), Zustände der Bedienung,
      // gezeigte Mitglieder und Zeile „‹n› untätig“ (fold).
      return ['team', teamsVersion, tile.state, tile.children.join(','), ui.collapsedFrames.has(tile.key) ? 1 : 0,
        ui.pinned.includes(tile.key) ? 1 : 0, ui.tasksExpanded.has(tile.key) ? 1 : 0, foldKey(fold)].join('|');
    }
    const source = tile.type === 'workflow' ? tile.run : tile.agent;
    // Mitglieder: Die Farbe kann aus team.members kommen (ohne neue version des Agenten).
    const member = tile.inTeam === true ? `m:${tile.agent.color ?? ''}` : '';
    return [source?.version, tile.state, recentOf(tile), expandedRuns.has(tile.key) ? 1 : 0,
      ui.pinned.includes(tile.key) ? 1 : 0, selectedIn(tile) ? selectedId : '', member].join('|');
  }

  function trackFinal(now) {
    const next = {};
    for (const tile of tiles) {
      if (!isFinalState(tile.state)) continue;
      next[tile.key] = Number.isFinite(ui.finalSince[tile.key]) ? ui.finalSince[tile.key] : now;
    }
    ui.finalSince = next;
  }

  /** Beginn der Untätigkeit je Mitglied eines Rahmens: gemerkt, solange es untätig bleibt, sonst entfernt. */
  function trackIdle(now) {
    const next = Object.create(null);
    for (const tile of tiles) {
      if (tile.type !== 'team') continue;
      for (const agent of tile.members) {
        if (agent.state !== 'idle') continue;
        const since = ui.idleSince[agent.id];
        next[agent.id] = Number.isFinite(since) ? since : now;
      }
    }
    ui.idleSince = next;
  }

  /** Kennung des Mitglieds, in dessen Kachel der Fokus liegt, sonst null. */
  function focusedMemberId() {
    const node = document.activeElement;
    if (!node || node === panel || !panel.contains(node)) return null;
    for (const [key, record] of records) {
      if (record.shape === 'member' && record.root.contains(node)) return byKey.get(key)?.agent?.id ?? null;
    }
    return null;
  }

  /**
   * Gezeigte Mitglieder und Zeile „‹n› untätig“ eines Rahmens (foldIdleMembers). Zugeklappt bleiben stehen: das
   * Mitglied mit dem Fokus und – wird eingefroren gezeichnet – die zuletzt gezeigten.
   * Aufgeklappt zeigt foldIdleMembers ohnehin alle; keepIds bliebe dort ohne Wirkung auf die Kacheln, verfälschte aber
   * Zahl und Namen der Zeile und ließe „n untätig einklappen“ unter der Maus verschwinden.
   */
  function foldOf(tile, now, previous, focusId) {
    const expanded = ui.idleExpanded.has(tile.key);
    let keepIds = null;
    if (!expanded && (previous || focusId !== null)) {
      keepIds = new Set(previous ? previous.shownIds : []);
      if (focusId !== null) keepIds.add(focusId);
    }
    return foldIdleMembers(tile.members, {
      idleSince: ui.idleSince, collapseMs: ui.collapseDoneMs, nowMs: now, selectedId, keepIds, expanded,
    });
  }

  /** Würde ein gezeichneter Rahmen jetzt anders einklappen (Frist abgelaufen, Fokus weg)? Für den Takt. */
  function foldsDue(now) {
    const focusId = focusedMemberId();
    for (const [key, fold] of folds) {
      const tile = byKey.get(key);
      if (tile && tile.type === 'team' && foldKey(foldOf(tile, now, null, focusId)) !== foldKey(fold)) return true;
    }
    return false;
  }

  function frozen() {
    // Ausgeblendete Elemente melden kein pointerleave mehr (wie in sidebar.js).
    if (hovering && !(panel.clientHeight > 0)) hovering = false;
    return hovering;
  }

  // ---------- Aufbau ----------

  function sectionFor(id) {
    let section = sections.get(id);
    if (section) return section;
    const headingId = `tile-group-${id}`;
    // Symbol: Zustandssymbol der Gruppe (dreht nie), bei „Frühere Sitzung“ der Pfeil des Umschalters; „Angeheftet“ hat keines.
    const iconName = GROUP_ICONS[id] ?? null;
    const symbol = iconName !== null || id === 'earlier'
      ? el('span', { className: 'tile-group__symbol', attrs: { 'aria-hidden': 'true' } })
      : null;
    if (iconName !== null) setIcon(symbol, iconName);
    const label = el('span', { className: 'tile-group__label' });
    const count = el('span', { className: 'wb-count' });
    const extra = el('span', { className: 'tile-group__extra' });
    extra.hidden = true;
    let toggle = null;
    let heading;
    if (id === 'earlier') {
      toggle = el('button', {
        className: 'tile-group__toggle', attrs: { type: 'button', 'aria-expanded': 'false' },
        on: { click: toggleEarlier },
      }, symbol, label, count, extra);
      heading = el('h3', { className: 'tile-group__heading', attrs: { id: headingId } }, toggle);
    } else {
      heading = el('h3', { className: 'tile-group__heading', attrs: { id: headingId } }, symbol, label, count, extra);
    }
    const list = el('div', { className: 'tile-list', attrs: { role: 'list', 'aria-labelledby': headingId } });
    const root = el('section', { className: 'tile-group', dataset: { group: id } }, heading, list);
    section = { root, symbol, label, count, extra, toggle, list, more: null };
    sections.set(id, section);
    return section;
  }

  function pinButton(key) {
    // onPress statt click: Eine gehaltene Eingabetaste schaltet nur einmal; Maus und Leertaste klicken.
    const button = el('button', { className: 'icon-button tile__pin', attrs: { type: 'button' } }, pinIcon());
    onPress(button, () => togglePin(key));
    return button;
  }

  function recordFor(key, tile) {
    const shape = shapeOf(tile);
    let record = records.get(key);
    if (record && record.shape === shape) return record;
    if (record) {
      // Ein Agent bekommt sein Team erst nach der ersten Kachel (teamKey kommt mit der Config): neu bauen.
      record.root.remove();
      records.delete(key);
    }
    if (shape === 'team') {
      // Rahmen (team-frame.js): Pfeil und 📌 nehmen dem Terminal beim Mausklick den Fokus nicht (kein take).
      const pin = pinButton(key);
      const frame = createTeamFrame({ onToggle: () => toggleFrame(key), actions: pin });
      setData(frame.root, 'key', key);
      // Zeile „‹n› untätig“: wie „‹n› fertig“ ohne take; fillTeam setzt sie ein.
      const idleLine = createMoreLine('idle', 'tile-more tile-more--idle', button => onPress(button, () => toggleIdle(key)));
      record = {
        shape, root: frame.root, main: null, pin, frame, view: null, head: null, children: null, childStatus: [],
        rows: new Map(), busy: false, extraLines: 0, idle: idleLine,
      };
      records.set(key, record);
      return record;
    }
    if (shape === 'workflow') {
      // Die Workflow-Kachel klappt nur auf und nimmt dem Terminal den Fokus nicht (kein take).
      const main = el('button', { className: 'tile__main', attrs: { type: 'button' }, on: { click: () => activate(key) } });
      const pin = pinButton(key);
      // „⧉“ über onPress: die gehaltene Eingabetaste springt nur einmal ins Agentenfenster.
      const windowLink = el('button', {
        className: 'icon-button tile__window',
        attrs: { type: 'button', 'aria-label': T.list.showInWindow, title: T.list.showInWindow },
      }, icon('agentWindow'));
      onPress(windowLink, () => openWindow(key));
      ignoreHeldEnter(main);
      const actions = el('span', { className: 'tile__actions' }, pin, windowLink);
      const root = el('div', { className: 'tile', attrs: { role: 'listitem' }, dataset: { key } }, main, actions);
      record = {
        shape, root, main, pin, frame: null, view: null, head: null, children: null, childStatus: [], rows: new Map(),
        busy: false, extraLines: 0,
      };
      records.set(key, record);
      return record;
    }
    // Kachel eines Agenten (agent-tile-view.js) öffnet die Detailansicht: Mausklick setzt den Fokus wie üblich
    // (pointer-focus.js, Ausnahme). Mitglied eines Rahmens: ohne 📌 und ohne
    // Knopfspalte.
    const view = createTileView();
    const { element: root, main } = view;
    setAttr(root, 'role', 'listitem');
    setData(root, 'key', key);
    setData(main, 'pointerFocus', POINTER_FOCUS_TAKE);
    main.addEventListener('click', () => activate(key));
    ignoreHeldEnter(main);
    const pin = shape === 'member' ? null : pinButton(key);
    if (pin) root.append(el('span', { className: 'tile__actions' }, pin));
    record = {
      shape, root, main, pin, frame: null, view, head: null, children: null, childStatus: [], rows: new Map(),
      busy: false, extraLines: 0,
    };
    records.set(key, record);
    return record;
  }

  /** Zeile eines Agenten im aufgeklappten Lauf; Knoten bleiben je Agenten-Kennung bestehen. */
  function childRow(record, agent, now) {
    const view = stateView(agent.state);
    const text = tileText({ type: 'agent', agent }, now, 0);
    let entry = record.rows.get(agent.id);
    if (!entry) {
      const symbol = el('span', { attrs: { 'aria-hidden': 'true' } });
      const name = el('span', { className: 'tile-child__name' });
      // Zustandswort (mit Runde) und Zeit als zwei Teile wie in der Kachel, ohne Text dazwischen; der Takt schreibt nur die Zeit.
      const word = el('span', { className: 'tile__state' });
      const time = el('span', { className: 'tile__time' });
      const status = el('span', { className: 'tile-child__status' }, word, time);
      const row = el('button', {
        className: 'tile-child', attrs: { type: 'button' }, dataset: { id: agent.id, pointerFocus: POINTER_FOCUS_TAKE },
        on: { click: () => open(agent.id) },
      }, symbol, name, status);
      entry = { row, symbol, name, status, word, time };
      record.rows.set(agent.id, entry);
    }
    const { row, symbol, name, status, word, time } = entry;
    setData(row, 'state', String(agent.state));
    setClass(symbol, `state-symbol ${view.className}`);
    setIcon(symbol, view.icon, { spin: agent.state === 'running' });
    setText(name, text.name);
    setClass(status, `tile-child__status ${view.className}`);
    setText(word, text.stateWord);
    setText(time, text.time);
    if (agent.id === selectedId) setAttr(row, 'aria-current', 'true');
    else dropAttr(row, 'aria-current');
    record.childStatus.push({ node: time, agent });
    return row;
  }

  function fillPin(pin, key, labels) {
    const pinned = ui.pinned.includes(key);
    const pinLabel = pinned ? labels[1] : labels[0];
    setAttr(pin, 'aria-pressed', String(pinned));
    setAttr(pin, 'aria-label', pinLabel);
    setAttr(pin, 'title', pinLabel);
  }

  /** Befüllt einen Rahmen neu: Kopf, Balken, Aufgaben (team-frame.js); die Mitglieder setzt render() ein. */
  function fillTeam(key, tile, record, now) {
    const text = tileText(tile, now, 0);
    setData(record.root, 'state', String(tile.state));
    setData(record.root, 'kind', 'team');
    fillPin(record.pin, key, T.list.pinTeam);
    record.frame.update({
      name: text.name, counter: text.counter, title: text.title, list: tile.team?.tasks ?? null,
      collapsed: ui.collapsedFrames.has(key), tasksExpanded: ui.tasksExpanded.has(key),
      onTasksToggle: () => toggleTasks(key),
    });
    drawIdleLine(record, folds.get(key)?.idle ?? null);
    record.busy = false;
    record.extraLines = 0;
  }

  /** Zeile „‹n› untätig“ direkt nach den Mitgliedern; ohne eingeklappte Mitglieder (oder zugeklappt) entfernt. */
  function drawIdleLine(record, idle) {
    const { button } = record.idle;
    if (!idle) {
      if (button.parentNode) button.remove();
      return;
    }
    const names = Array.isArray(idle.names) && idle.names.length > 0 ? `${idle.names.join(', ')}${idle.more ? ' …' : ''}` : '';
    drawMoreLine(record.idle, T.list.idleMore({ count: idle.count }), idle.expanded === true, names);
    const members = record.frame.members;
    if (members.nextSibling !== button) record.frame.root.insertBefore(button, members.nextSibling);
  }

  /** Befüllt eine Kachel neu (nur bei geänderter Signatur). */
  function fill(key, now) {
    const tile = byKey.get(key);
    const record = recordFor(key, tile);
    if (tile.type === 'team') {
      fillTeam(key, tile, record, now);
      return;
    }
    if (record.view) {
      // Kachel eines Agenten: Inhalt, Farbstreifen und Wahl schreibt der Baustein (nur bei Änderung seiner Signatur).
      record.view.fill(tile, now, recentOf(tile), { selected: selectedIn(tile) });
      if (record.pin) fillPin(record.pin, key, T.list.pinTile);
      record.busy = isBusy(tile.state);
      record.extraLines = record.view.extraLines;
      return;
    }
    fillWorkflow(key, tile, record, now);
  }

  /** Workflow-Kachel: Kopf mit Zähler, Kennzahlen, eine Zeile je laufendem Gate, „‹n› warten“, aufgeklappt die Agenten. */
  function fillWorkflow(key, tile, record, now) {
    const text = tileText(tile, now, recentOf(tile));
    const { root, main, pin } = record;

    setData(root, 'state', String(tile.state));
    setData(root, 'kind', 'workflow');
    fillPin(pin, key, T.list.pinTile);

    // Bleibender Kopf: das Symbol wird bei einem Neubau nie gelöst (sonst startet die Drehung neu).
    record.head ??= createTileHead();
    drawTileHead(record.head, tile.state, text.name, text.stateWord, text.time, text.counter);
    const meta = el('span', { className: 'tile__meta', text: text.meta, attrs: text.metaTitle ? { title: text.metaTitle } : undefined });
    const lines = text.lines.map(tileLine);
    const attention = text.attention ? el('span', { className: 'tile__attention' }, tileMark('waiting'), text.attention) : null;
    drawBody(main, record.head.head, [meta, ...lines, attention].filter(Boolean));

    let childCount = 0;
    record.childStatus = [];
    const expanded = expandedRuns.has(key);
    setAttr(main, 'aria-expanded', String(expanded));
    if (expanded) {
      if (!record.children) record.children = el('div', { className: 'tile__children', attrs: { role: 'group' } });
      setAttr(record.children, 'aria-label', T.list.agentsOf({ name: tile.run.name ?? '' }));
      const rows = tile.members.filter(Boolean).map(agent => childRow(record, agent, now));
      const ids = new Set(tile.members.filter(Boolean).map(agent => agent.id));
      for (const id of [...record.rows.keys()]) if (!ids.has(id)) record.rows.delete(id);
      placeInOrder(record.children, rows);
      for (const node of [...record.children.childNodes]) if (!rows.includes(node)) node.remove();
      if (record.children.parentNode !== root) root.append(record.children);
      childCount = rows.length;
    } else if (record.children) {
      record.children.remove();
      record.children = null;
      record.rows.clear();
    }
    record.busy = isBusy(tile.state);
    record.extraLines = (text.attention ? 1 : 0) + childCount;
  }

  function updateSection(section, group, now) {
    setText(section.label, group.label);
    setText(section.count, String(group.count));
    setText(section.extra, group.extra);
    setHidden(section.extra, group.extra === '');
    if (section.toggle) {
      const expanded = group.collapsed.length === 0;
      setAttr(section.toggle, 'aria-expanded', String(expanded));
      setIcon(section.symbol, expanded ? 'chevronDown' : 'chevronRight', SMALL);
    }
    placeInOrder(section.list, group.keys.map(key => records.get(key).root));
    if (group.id !== 'done') return;
    let count = group.collapsed.length;
    if (group.expanded) {
      // Aufgeklappt zeigt groupTiles nichts eingeklappt; wie viele es wären, sagt ein Lauf ohne doneExpanded.
      const probe = groupTiles(tiles, { ...ui, doneExpanded: false }, now).find(g => g.id === 'done');
      count = probe ? probe.collapsed.length : 0;
    }
    if (count > 0) {
      if (!section.more) {
        section.more = createMoreLine('done', 'tile-more', button => button.addEventListener('click', toggleDone));
      }
      drawMoreLine(section.more, T.list.doneMore({ count }), group.expanded);
      if (section.more.button.parentNode !== section.root) section.root.append(section.more.button);
    } else if (section.more && section.more.button.parentNode) {
      section.more.button.remove();
    }
  }

  // ---------- Fokus ----------

  /** Steht der Knoten im Reiter und ist er bis zum Reiter nirgends verborgen? */
  function shownInPanel(node) {
    if (!node || !panel.contains(node)) return false;
    for (let n = node; n && n !== panel; n = n.parentNode) if (n.hidden) return false;
    return true;
  }

  /** Reiter „Agenten“: der Reiter, der das Panel beschriftet (index.html: #sidebar-tab-agents), sonst null. */
  function agentsTab() {
    const id = panel.getAttribute('aria-labelledby');
    return id ? document.getElementById(id) : null;
  }

  /**
   * Fokus im Reiter vor einer Änderung. fallback nur für die Zeilen „Aufgaben · …“ (7A-1) und „‹n› untätig“: der
   * Pfeil ihres Rahmens bzw. SESSION_TASKS für den Block ohne Team (dann der Reiter „Agenten“).
   */
  function captureFocus() {
    const node = document.activeElement;
    if (!node || node === panel || !panel.contains(node)) return null;
    let fallback = null;
    if (node === sessionBlock.toggle || node === backgroundButton) {
      fallback = SESSION_TASKS; // verschwindet der Knopf, bekommt der Reiter „Agenten“ den Fokus (7A-1)
    } else {
      for (const record of records.values()) {
        if (record.shape === 'team' && (record.frame.tasksToggle === node || record.idle.button === node)) {
          fallback = record.frame.toggle;
          break;
        }
      }
    }
    return { node, fallback };
  }

  /**
   * Nach dem Zeichnen: Ein noch sichtbares Element, das durch Verschieben den Fokus verlor, bekommt ihn zurück. Ist
   * „Aufgaben · …“ oder „‹n› untätig“ verschwunden, geht der Fokus auf den Pfeil des Rahmens, sonst auf den Reiter
   * „Agenten“.
   */
  function settleFocus(saved) {
    if (!saved) return;
    const { node, fallback } = saved;
    if (shownInPanel(node)) {
      if (document.activeElement !== node) node.focus({ preventScroll: true });
      return;
    }
    if (fallback === null) return;
    const target = fallback !== SESSION_TASKS && shownInPanel(fallback) ? fallback : agentsTab();
    if (target && document.activeElement !== target) target.focus({ preventScroll: true });
  }

  // ---------- Zeichnen ----------

  // ---------- Zeile der Hintergrund-Sitzungen ----------

  /**
   * Text, Sichtbarkeit und Ort der Zeile: im Kasten über „⧉ Alle im Agentenfenster“ bei offenem Fenster, sonst erstes
   * Kind des Reiters. Schreibt nur Geändertes; ein Umzug gibt dem Knopf den Fokus zurück, den er hatte.
   */
  function drawBackgroundLine() {
    const parts = sidebarLineParts(backgroundSessions(lastSnapshot));
    setText(backgroundCount, parts.count);
    setText(backgroundWaitingLabel, parts.waiting);
    if (parts.waiting !== '') {
      if (backgroundWaiting.parentNode !== backgroundButton) backgroundButton.append(backgroundWaiting);
    } else if (backgroundWaiting.parentNode) {
      backgroundWaiting.remove();
    }
    setHidden(backgroundButton, parts.count === '');
    const focused = document.activeElement === backgroundButton;
    if (windowOpen) {
      if (backgroundButton.parentNode !== windowBox || backgroundButton.nextSibling !== windowButton) {
        windowBox.insertBefore(backgroundButton, windowButton);
      }
    } else if (panel.firstChild !== backgroundButton) {
      panel.insertBefore(backgroundButton, panel.firstChild);
    }
    if (focused && document.activeElement !== backgroundButton && !backgroundButton.hidden) {
      backgroundButton.focus({ preventScroll: true });
    }
  }

  /** saved: Fokus vor der Änderung, wenn der Aufrufer schon vor render() etwas verändert hat (teams). */
  function render({ release = false, saved = captureFocus() } = {}) {
    if (windowOpen) {
      renderWindow(saved);
      return;
    }
    drawBackgroundLine();
    const now = Date.now();
    const still = !release && frozen(); // eingefroren: nichts klappt neu ein (Gruppen und Mitglieder der Rahmen)
    let groups = groupTiles(tiles, ui, now);
    if (still && layout) groups = freezeLayout(layout, groups);
    layout = groups;
    // Nur bei Änderung: Auch ein gleicher Wert setzt das Attribut neu (Mutationsdatensatz).
    const hideEmpty = tiles.length > 0;
    if (empty.hidden !== hideEmpty) empty.hidden = hideEmpty;

    const entries = [];
    const frames = []; // [Schlüssel des Rahmens, Schlüssel seiner gezeigten Mitglieder] je sichtbarem, aufgeklapptem Rahmen
    const nextFolds = new Map();
    const focusId = focusedMemberId(); // vor dem Abgleich: das Mitglied mit dem Fokus klappt nicht ein
    for (const group of groups) {
      for (const key of group.keys) {
        const tile = byKey.get(key);
        const open = tile.type === 'team' && !ui.collapsedFrames.has(key);
        // Untätige Mitglieder: eingefroren bleiben die zuletzt gezeigten stehen (keepIds).
        const fold = open ? foldOf(tile, now, still ? folds.get(key) ?? null : null, focusId) : null;
        if (fold) nextFolds.set(key, fold);
        entries.push({ key, signature: signatureOf(tile, fold) });
        if (!fold) continue;
        // Mitglieder folgen ihrem Rahmen (eigene Signaturen); zugeklappt oder eingeklappt fehlen sie, diffSignatures
        // entfernt sie.
        const memberKeys = fold.shownIds.map(id => `a:${id}`);
        for (const memberKey of memberKeys) entries.push({ key: memberKey, signature: signatureOf(byKey.get(memberKey)) });
        frames.push([key, memberKeys]);
      }
    }
    folds = nextFolds; // vor fill(): fillTeam zeichnet daraus die Zeile „‹n› untätig“
    const diff = diffSignatures(signatures, entries);
    signatures = diff.next;
    for (const key of diff.removed) {
      const record = records.get(key);
      if (record) record.root.remove();
      records.delete(key);
    }
    for (const key of diff.changed) fill(key, now);

    const present = new Set(groups.map(group => group.id));
    for (const group of groups) updateSection(sectionFor(group.id), group, now);
    for (const [id, section] of sections) {
      if (present.has(id)) continue;
      section.root.remove();
      sections.delete(id);
    }
    for (const [key, memberKeys] of frames) {
      placeInOrder(records.get(key).frame.members, memberKeys.map(memberKey => records.get(memberKey).root));
    }
    placeInOrder(stack, groups.map(group => sections.get(group.id).root));

    settleFocus(saved);
    scheduleMeasure();
  }

  // ---------- Kasten bei offenem Agentenfenster ----------

  /** Zeitpunkt, seit dem der Agent wartet (attention.since), sonst sein Start; ohne beides ganz hinten. */
  function waitingSince(agent) {
    return parseTime(agent.attention?.since) ?? parseTime(agent.started) ?? Number.MAX_SAFE_INTEGER;
  }

  /** Zählerzeile, wartende Agenten der aktuellen Sitzung (letzter Eintrag je Kennung) und die Zeile „im Hintergrund“. */
  function renderWindow(saved) {
    drawBackgroundLine();
    const now = Date.now();
    const byId = new Map();
    for (const agent of Array.isArray(lastSnapshot?.agents) ? lastSnapshot.agents : []) byId.set(agent.id, agent);
    const current = [...byId.values()].filter(agent => agent.currentSession !== false);
    const counts = stateCounts(current);
    drawCounts(windowSummary, counts); // Symbol aria-hidden + Text + Klasse je Zustand
    if (counts.length === 0 && windowSummary.childNodes.length === 0) windowSummary.append(EMPTY_TEXT);
    const waiting = current.filter(agent => agent.state === 'waiting')
      .sort((a, b) => waitingSince(a) - waitingSince(b) || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
    let ids = waiting.map(agent => agent.id);
    if (frozen() && waitOrder.length > 0) {
      // Maus darüber: nichts umsortieren; wer noch wartet, bleibt an seinem Platz, Neue kommen ans Ende.
      const still = new Set(ids);
      const kept = waitOrder.filter(id => still.has(id));
      ids = [...kept, ...ids.filter(id => !kept.includes(id))];
    }
    for (const id of [...waitViews.keys()]) {
      if (ids.includes(id)) continue;
      waitViews.get(id).element.remove();
      waitViews.delete(id);
    }
    for (const id of ids) {
      const agent = byId.get(id);
      let view = waitViews.get(id);
      if (!view) {
        view = createTileView();
        setAttr(view.element, 'role', 'listitem');
        setData(view.element, 'key', `a:${id}`);
        setData(view.main, 'pointerFocus', POINTER_FOCUS_TAKE);
        view.main.addEventListener('click', () => open(id));
        ignoreHeldEnter(view.main);
        waitViews.set(id, view);
      }
      view.fill({
        key: `a:${id}`, type: 'agent', state: agent.state, started: agent.started, currentSession: true, agent,
        children: [], members: [],
      }, now, TILE_MAX_RECENT, { selected: selectedId === id });
    }
    waitOrder = ids;
    placeInOrder(windowList, ids.map(id => waitViews.get(id).element));
    const hideList = ids.length === 0;
    if (windowList.hidden !== hideList) windowList.hidden = hideList;
    settleFocus(saved);
  }

  // ---------- Höhe ----------

  function readMetrics() {
    const style = getComputedStyle(panel);
    const lineHeight = px(style.getPropertyValue('--tile-line-height'));
    const tileChrome = px(style.getPropertyValue('--tile-chrome'));
    const tileGap = px(style.getPropertyValue('--tile-gap'));
    if (!Number.isFinite(lineHeight) || !Number.isFinite(tileChrome) || !Number.isFinite(tileGap)) return null;
    const padding = (px(style.paddingTop) || 0) + (px(style.paddingBottom) || 0);
    return { lineHeight, tileChrome, tileGap, padding };
  }

  /**
   * Höhe eines Elements über dem Stapel samt Außenabstand oben und unten; verborgen (keine Höhe) 0. Die Summe stimmt,
   * solange zwei aneinanderstoßende Außenabstände nicht beide größer als 0 sind (sonst fielen sie zusammen): Block und
   * Zeile haben nur margin-bottom, ihre Nachbarn oben keinen (agents.css).
   */
  function outerHeight(node) {
    const height = node.offsetHeight;
    if (!(height > 0)) return 0;
    const style = getComputedStyle(node);
    return height + (px(style.marginTop) || 0) + (px(style.marginBottom) || 0);
  }

  function measure() {
    measurePending = false;
    if (windowOpen) return; // der Kasten braucht keine Höhenverteilung
    const available = panel.clientHeight;
    if (!(available > 0)) return; // ausgeblendet; beim Aufklappen meldet sich der ResizeObserver
    if (!metrics) metrics = readMetrics();
    if (!metrics) return;
    let activeTiles = 0;
    let activeHeight = 0;
    let extraLines = 0;
    for (const record of records.values()) {
      if (!record.busy) continue;
      activeTiles++;
      activeHeight += record.root.offsetHeight + metrics.tileGap;
      extraLines += record.extraLines;
    }
    // Der Aufgabenblock ohne Team und die Zeile „im Hintergrund“ stehen außerhalb des Stapels und zählen ganz zu fixed,
    // samt ihrem Außenabstand; verborgen: 0.
    const fixed = Math.max(0, stack.offsetHeight + outerHeight(sessionBlock.root) + outerHeight(backgroundButton)
      + metrics.padding - activeHeight);
    const result = distributeHeight({
      available, fixed, activeTiles, extraLines, lineHeight: metrics.lineHeight, tileChrome: metrics.tileChrome,
    });
    if (result.recent !== recent) {
      recent = result.recent;
      render();
    }
  }

  function scheduleMeasure() {
    if (measurePending || typeof requestAnimationFrame !== 'function') return;
    measurePending = true;
    requestAnimationFrame(measure);
  }

  if (typeof ResizeObserver === 'function') new ResizeObserver(() => scheduleMeasure()).observe(panel);

  // ---------- Takt ----------

  function tick() {
    const now = Date.now();
    if (windowOpen) {
      for (const view of waitViews.values()) view.tickDuration(now);
      return;
    }
    if (layout && !frozen() && (layoutKey(groupTiles(tiles, ui, now)) !== layoutKey(layout) || foldsDue(now))) {
      render();
      return;
    }
    for (const [key, record] of records) {
      const tile = byKey.get(key);
      if (!tile) continue;
      if (record.view) record.view.tickDuration(now);
      else if (isActiveState(tile.state) && record.head) setText(record.head.time, tileText(tile, now, recentOf(tile)).time);
      for (const child of record.childStatus) {
        if (isActiveState(child.agent.state)) {
          setText(child.node, tileText({ type: 'agent', agent: child.agent }, now, 0).time);
        }
      }
    }
  }

  function syncTimer() {
    if (tiles.length > 0 && tickTimer === null) {
      tickTimer = setInterval(tick, TICK_MS);
    } else if (tiles.length === 0 && tickTimer !== null) {
      clearInterval(tickTimer);
      tickTimer = null;
    }
  }

  // ---------- Bedienung ----------

  function open(agentId) {
    if (onOpen) onOpen(agentId);
  }

  function activate(key) {
    const tile = byKey.get(key);
    if (!tile || tile.type === 'team') return;
    if (tile.type !== 'workflow') {
      open(tile.agent.id);
      return;
    }
    if (expandedRuns.has(key)) expandedRuns.delete(key);
    else expandedRuns.add(key);
    render();
  }

  function openWindow(key) {
    const tile = byKey.get(key);
    if (tile && tile.run && send) send('agent-window-open', { runKey: tile.run.key });
  }

  function togglePin(key) {
    const index = ui.pinned.indexOf(key);
    if (index >= 0) ui.pinned.splice(index, 1);
    else ui.pinned.push(key);
    render({ release: true });
  }

  function toggleDone() {
    ui.doneExpanded = !ui.doneExpanded;
    render({ release: true });
  }

  function toggleEarlier() {
    const group = layout ? layout.find(g => g.id === 'earlier') : null;
    const expanded = group ? group.collapsed.length === 0 : false;
    ui.earlierExpanded = !expanded;
    render({ release: true });
  }

  /** Zeile „‹n› untätig“ eines Rahmens: eingeklappte Mitglieder zeigen bzw. wieder einklappen (gibt die Anordnung frei). */
  function toggleIdle(key) {
    if (ui.idleExpanded.has(key)) ui.idleExpanded.delete(key);
    else ui.idleExpanded.add(key);
    render({ release: true });
  }

  /** Pfeil im Kopf eines Rahmens: Mitglieder und Aufgaben zu bzw. auf (Platz unverändert, auch eingefroren). */
  function toggleFrame(key) {
    if (ui.collapsedFrames.has(key)) ui.collapsedFrames.delete(key);
    else ui.collapsedFrames.add(key);
    render();
  }

  /** Zeile „Aufgaben · …“ eines Rahmens bzw. des Blocks ohne Team. */
  function toggleTasks(key) {
    if (ui.tasksExpanded.has(key)) ui.tasksExpanded.delete(key);
    else ui.tasksExpanded.add(key);
    if (key !== SESSION_TASKS) {
      render();
      return;
    }
    drawSessionTasks();
    scheduleMeasure();
  }

  function drawSessionTasks() {
    sessionBlock.update(sessionTasks, { expanded: ui.tasksExpanded.has(SESSION_TASKS) });
  }

  /** Kacheln aus dem letzten Stand von agents und team; Mitglieder der Rahmen zusätzlich in byKey (nicht in tiles). */
  function rebuild() {
    tiles = buildTiles(lastSnapshot, teamsList);
    byKey = new Map(tiles.map(tile => [tile.key, tile]));
    const top = new Set(byKey.keys());
    for (const tile of tiles) {
      if (tile.type !== 'team') continue;
      for (const agent of tile.members) {
        const key = `a:${agent.id}`;
        byKey.set(key, {
          key, type: 'agent', state: agent.state, started: agent.started, currentSession: agent.currentSession === true,
          agent, inTeam: true, children: [], members: [],
        });
      }
    }
    const now = Date.now();
    trackFinal(now);
    trackIdle(now);
    ui.pinned = ui.pinned.filter(key => top.has(key));
    for (const key of [...expandedRuns]) if (!top.has(key)) expandedRuns.delete(key);
  }

  panel.addEventListener('pointerenter', () => { hovering = true; });
  panel.addEventListener('pointerleave', () => {
    hovering = false;
    render();
  });

  return {
    /** snapshot aus der Nachricht agents (TrackerSnapshot). */
    update(snapshot) {
      lastSnapshot = snapshot;
      rebuild();
      render();
      syncTimer();
    },
    /**
     * Nachricht team: Rahmen und Aufgaben. Eine
     * Version ≤ der gezeichneten (auch ohne Zahl) wird verworfen; die erste ist die 0 des Handschlags.
     */
    teams(message) {
      const version = message?.version;
      if (typeof version !== 'number' || !Number.isFinite(version) || version <= teamsVersion) return;
      teamsVersion = version;
      teamsList = Array.isArray(message.teams) ? message.teams : [];
      sessionTasks = message.sessionTasks && typeof message.sessionTasks === 'object' ? message.sessionTasks : null;
      const saved = captureFocus(); // vor drawSessionTasks: der Block kann den fokussierten Knopf verbergen (7A-1)
      rebuild();
      drawSessionTasks();
      render({ saved });
      syncTimer();
    },
    /** config.agents ({ collapseDoneSeconds }); fehlt oder ungültig → 30 s. */
    applyConfig(agentsConfig) {
      ui.collapseDoneMs = collapseDoneMs(agentsConfig);
      render();
    },
    /**
     * Agentenfenster offen oder zu (Nachricht agent-window { open }): offen zeigt der Reiter nur Zählerzeile, wartende
     * Agenten und den Knopf zum Fenster; zu zeichnet sofort alles. Lag der Fokus in dem, was verschwindet, geht er auf den
     * Reiter „Agenten“.
     */
    setAgentWindowOpen(open) {
      const next = open === true;
      if (next === windowOpen) return;
      const active = document.activeElement;
      // Die Zeile „im Hintergrund“ zieht mit um und behält den Fokus (drawBackgroundLine); sie zählt hier nicht.
      const onLine = !!active && active === backgroundButton;
      const inBox = !onLine && !!active && windowBox.contains(active);
      const inRest = !onLine && !!active && panel.contains(active) && !inBox;
      windowOpen = next;
      if (next) {
        setData(panel, 'agentWindow', 'open');
        windowBox.hidden = false;
        renderWindow(null);
      } else {
        delete panel.dataset.agentWindow;
        windowBox.hidden = true;
        windowList.replaceChildren();
        waitViews.clear();
        waitOrder = [];
        drawSessionTasks();
        render({ release: true, saved: null });
        syncTimer();
      }
      if (next ? inRest : inBox) {
        const tab = agentsTab();
        if (tab) tab.focus({ preventScroll: true });
      }
      if (onLine && !backgroundButton.hidden && document.activeElement !== backgroundButton) {
        backgroundButton.focus({ preventScroll: true }); // falls der Browser ihn beim Verbergen des Kastens schon verlor
      }
    },
    /**
     * Fokus auf den Knopf der Kachel dieses Agenten,
     * auch als Zeile eines aufgeklappten Laufs oder im Kasten bei offenem Agentenfenster; die Liste rollt nur so weit, dass er
     * sichtbar ist (scrollWithin im Reiter; ein verborgenes Panel verlor seine Bildlaufstelle). Ohne sichtbare Kachel (nicht gezeichnet,
     * eingeklappt, verborgen) false und der Fokus bleibt.
     * @param {string} id Kennung des Agenten
     * @returns {boolean}
     */
    focusTile(id) {
      if (typeof id !== 'string' || id === '') return false;
      let node = records.get(`a:${id}`)?.main ?? null;
      if (!node) {
        for (const record of records.values()) {
          const row = record.rows.get(id);
          if (row) {
            node = row.row;
            break;
          }
        }
      }
      if (!node && windowOpen) node = waitViews.get(id)?.main ?? null;
      if (!node || !shownInPanel(node)) return false;
      node.focus({ preventScroll: true });
      scrollWithin(panel, node, { block: 'nearest' });
      return true;
    },
    /** Markiert die Kachel des Agenten (data-selected, aria-current); null hebt die Wahl auf. */
    setSelected(id) {
      selectedId = id === undefined || id === null ? null : String(id);
      render();
    },
  };
}
