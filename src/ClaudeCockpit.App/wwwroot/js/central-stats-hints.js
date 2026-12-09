// central-stats-hints.js – Abschnitt „Hinweise“ im Bereich „Statistik“ der Zentrale: Zeichnen
// Zweck: baut den Abschnitt als einzige Stelle (central-stats-view.js stellt nur den Knoten nach „Überblick“) aus den reinen Regeln
//        (central-stats-hints-format.js): Kopf mit Zahlen und „geprüft um …“, Leisten, Karten der Zustände, Gruppen mit den Meldungen und ihren
//        Einzelheiten, „Gesehene Hinweise“ und „Was geprüft wird“. Gerechnet wird hier nichts: Umfang, Zeitraum, „gesehen“, Reihenfolge, Kürzung und
//        Wortlaut kommen aus hintsView, hintFacts und HINT_TEXTS; hier nur die Folge unter der Maus (keepOrder), die Zeilenzahl nach „Alle
//        ‹n› zeigen“ und was aufgeklappt ist.
// Stand: 2026-12-08

import { dropAttr, el, onPress, setAttr, setClass, setHidden, setText } from './dom.js';
import { ICONS, icon } from './icons.js';
import { keepOrder } from './central-list.js';
import { STATS_TEXTS, statInt } from './central-stats-format.js';
import { statsSetChildren } from './central-stats-view.js';
import { HINT_TEXTS, hintFacts, hintsView, normalizeHints, shownDate } from './central-stats-hints-format.js';

const H = HINT_TEXTS;
const BASE = 'wb-stat__sec wb-stathints';
const HEAD_ID = 'central-stats-h-hints';
const CHECKED_ID = 'central-stats-hints-checked';
const SEEN_ID = 'central-stats-hints-seen';
const RULES_ID = 'central-stats-hints-rules';
/** „Alle ‹n› zeigen“ zeigt bis hierhin, danach je so viele mehr; zugleich die höchste Zahl neuer Zeilen auf einmal. */
const STEP = 200;
/** Erste Zeilenzahl wie in hintsView: je Gruppe, im Umfang Projekt, gesehene Liste; Projekte ohne Warnung in „Alle Projekte“. */
const FIRST_GROUP = 5;
const FIRST_FOLDER = 10;
const FIRST_SEEN = 10;
const QUIET_GROUPS = 10;
/** Handlungen: höchstens so viele Einträge je Nachricht und so lang ein Schlüssel; Schutz nach dem Entfernen einer Zeile; so lange darf das ack fehlen. */
const MAX_ITEMS = 500;
const MAX_KEY = 4096;
const PROTECT_MS = 400;
const ACK_MS = 10000;
/** Ansage erst nach dem Leeren setzen (wie central-talks.js), „Kopiert“ so lange (wie COPIED_MS der Seite). */
const ANNOUNCE_MS = 50;
const COPIED_MS = 2000;
/** Schlüssel der gesehenen Liste und der Gruppenfolge (Ordnerschlüssel beginnen nie mit „#“ davor: sie sind Pfade, „dir:…“ oder „all“). */
const SEEN_LIST = '#seen';
const GROUP_LIST = '#groups';

const hid = text => el('span', { className: 'visually-hidden', text });
const isText = v => typeof v === 'string' && v !== '';
const dayText = shownDate;   // „2026-10-12“ → Datum im Profil über format.js; sonst ''
const setOrDrop = (node, name, value) => (isText(value) ? setAttr(node, name, value) : dropAttr(node, name));

/** Ordner einer Datei für die gesehene Liste: relativ zum Projekt, außerhalb absolut, direkt darin null. */
function whereOf(path, root) {
  const cut = Math.max(path.lastIndexOf('\\'), path.lastIndexOf('/'));
  if (cut <= 0) return null;
  const dir = path.slice(0, cut);
  if (!isText(root)) return dir;
  const fold = text => text.replace(/\//g, '\\').toLowerCase();
  const base = root.replace(/[\\/]+$/, '');
  if (fold(dir) === fold(base)) return null;
  return fold(dir).startsWith(`${fold(base)}\\`) ? dir.slice(base.length + 1) : dir;
}

/** Knopf gesperrt (fokussierbar, Grund als Tooltip und Beschreibung) oder frei mit seinem Tooltip (wie C 6.6). */
function lock(button, locked, title) {
  if (locked) {
    setAttr(button, 'aria-disabled', 'true');
    setAttr(button, 'title', H.tips.locked);
    setAttr(button, 'aria-description', H.tips.locked);
    return;
  }
  dropAttr(button, 'aria-disabled');
  dropAttr(button, 'aria-description');
  setOrDrop(button, 'title', title);
}

/** Stufe mit Symbol und Wort; paint(Stufe, Wort, aus). */
function createLevel() {
  const glyph = icon('info');
  const word = el('span');
  const node = el('span', { className: 'wb-stathint__lvl' }, glyph, word);
  return {
    node,
    paint(level, levelText, off = false) {
      setClass(node, off ? 'wb-stathint__lvl wb-stathint__lvl--off' : `wb-stathint__lvl wb-stathint__lvl--${level}`);
      setText(glyph, level === 'warn' ? ICONS.warn : ICONS.info);
      setText(word, levelText);
    },
  };
}

/** Quelle: Verweis ohne Ziel; Klick und Eingabe geben nur den Wert aus data-uri an openLink (der Host öffnet nach UrlPolicy), ohne https nur Text. */
function sourceNode(source, openLink) {
  if (!source.url) return el('span', { text: source.text });
  const link = el('a', { className: 'wb-stathint__src', attrs: { role: 'link', tabindex: '0', title: source.url }, dataset: { act: 'hint-source', uri: source.url } },
    el('span', { text: source.text }), icon('external'));
  onPress(link, () => openLink(link.dataset.uri));
  return link;
}

/** Leiste der gesehenen Liste; role="status" meldet sich beim Erscheinen, darum je Zustand einmal gebaut. */
function createBar(kind) {
  const bar = H.bars[kind];
  return el('div', { className: bar.kind === 'info' ? 'wb-statarea__notice wb-statarea__notice--info wb-stathints__notice' : 'wb-statarea__notice wb-stathints__notice',
    attrs: { role: 'status' } }, icon(bar.icon),
  el('div', { className: 'wb-statarea__notice-body' }, el('b', { className: 'wb-statarea__notice-title', text: bar.title }), ' ',
    el('span', { className: 'wb-statarea__notice-text', text: bar.text })));
}

/** Abschnitt „Hinweise“ (Vertrag und Regeln im Kopf). */
export function createStatsHints({ doc = globalThis.document, win = null, now = () => Date.now(), tz = undefined, send = () => {}, copy = () => {},
  openLink = () => {}, onMore = () => {} } = {}) {
  const setTimer = (fn, ms) => (win && typeof win.setTimeout === 'function' ? win.setTimeout(fn, ms) : setTimeout(fn, ms));
  const clearTimer = id => (win && typeof win.clearTimeout === 'function' ? win.clearTimeout(id) : clearTimeout(id));

  let raw = null; // neueste Nachricht, noch nicht geprüft
  let state = normalizeHints(null);
  let ctx = null; // letzter Aufruf von update
  let view = null;
  let left = false; // der Bereich wurde verlassen: mit enter() gilt der Stand nicht mehr
  let measure = false; // beim nächsten Zeichnen die letzte Höhe messen
  let hold = 0; // letzte Höhe des Abschnitts in px
  let orderSig = null; // Umfang und Zeitraum der gehaltenen Folgen
  let budget = 0; // so viele neue Zeilen darf dieses Zeichnen noch bauen
  let behind = false; // es blieben Zeilen übrig
  let timer = null;
  let allGroups = false;
  let seenOpen = false;
  let rulesOpen = false;
  let nextId = 1;
  let lastN = 0; // letzte vergebene Nummer einer Handlung
  let lastRemoved = -Infinity; // Zeitpunkt, an dem zuletzt eine Zeile durch eine Handlung wegfiel (Schutz vor dem Doppelklick)
  let announceTimer = null;
  let copied = null; // { key, timer, paint } „Kopiert“ am Knopf einer Meldung
  const pending = []; // offene Handlungen { n, action, items, at } bis ack ≥ n
  const open = new Set(); // Schlüssel aufgeklappter Meldungen
  const wanted = new Map(); // Liste → gewünschte Zeilen („Alle ‹n› zeigen“)
  const drawn = new Map(); // Liste → gezeichnete Zeilen
  const orders = new Map(); // Liste → Schlüssel in der zuletzt gezeichneten Folge
  const rows = new Map(); // Schlüssel → Zeile einer Meldung
  const seenRows = new Map(); // Schlüssel → Zeile der gesehenen Liste
  const groups = new Map(); // Schlüssel → Gruppe

  // ---------- Festes Gerüst ----------

  const sumText = el('span');
  const sum = el('span', { className: 'wb-stathints__sum' }, hid(', '), sumText);
  sum.hidden = true;
  const head = el('h2', { className: 'wb-stat__h', attrs: { id: HEAD_ID, tabindex: '-1', 'aria-describedby': CHECKED_ID } }, icon('flag'),
    el('span', { className: 'wb-stat__htext', text: H.title }), sum);
  const chip = el('span', { className: 'wb-chip wb-statarea__prov', attrs: { title: H.provisionalTitle } }, el('span', { className: 'wb-chip__text', text: H.provisional }));
  chip.hidden = true;
  const checked = el('span', { className: 'wb-stathints__checked', attrs: { id: CHECKED_ID } });
  const seenAll = el('button', { className: 'wb-btn wb-stathints__all', attrs: { type: 'button' }, dataset: { act: 'hints-seen-all' }, text: H.buttons.seenAll });
  seenAll.hidden = true;
  const headRow = el('div', { className: 'wb-stathints__head' }, head, chip, checked, seenAll);
  const sub = el('p', { className: 'wb-stat__sub' });
  const card = el('p', { className: 'wb-stat__none' });
  const groupsMore = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'hint-groups-more' } });
  const groupsLess = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'hint-groups-less' }, text: H.buttons.showLess });
  const groupsRow = el('div', { className: 'wb-stat__more' }, groupsMore, groupsLess);
  const othersText = el('span');
  const othersButton = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'hints-all-projects' }, text: H.buttons.showOthers });
  const others = el('p', { className: 'wb-stathints__else' }, othersText, ' ', othersButton);
  const seenDisc = createDisc('hints-seen-toggle', H.seenTitle, SEEN_ID, true);
  const restoreAll = el('button', { className: 'wb-btn wb-stathints__all', attrs: { type: 'button' }, dataset: { act: 'hints-restore-all' }, text: H.buttons.restoreAll });
  restoreAll.hidden = true;
  seenDisc.node.append(restoreAll);
  const seenList = el('ul', { className: 'wb-stathints__list', attrs: { role: 'list', 'aria-label': H.seenTitle }, dataset: { list: SEEN_LIST } });
  const seenPanel = el('div', { className: 'wb-stathints__panel', attrs: { id: SEEN_ID } }, seenList);
  const seenMore = createMore(SEEN_LIST);
  const rulesDisc = createDisc('hints-rules-toggle', H.rulesTitle, RULES_ID, false);
  let rulesPanel = null; // { node, sig }
  const discs = el('div', { className: 'wb-stathints__discs' });
  const live = el('span', { className: 'visually-hidden', attrs: { id: 'central-stats-hints-live', role: 'status' } });
  const node = el('section', { className: BASE, attrs: { id: 'central-stats-sec-hints', 'aria-labelledby': HEAD_ID } });
  let bar = null; // { kind, node }

  onPress(othersButton, () => onMore());
  onPress(seenAll, () => seeAll());
  onPress(restoreAll, () => restoreEvery());
  onPress(groupsMore, () => showGroups(true));
  onPress(groupsLess, () => showGroups(false));
  onPress(seenDisc.toggle, () => {
    seenOpen = !seenOpen;
    draw();
  });
  onPress(rulesDisc.toggle, () => {
    rulesOpen = !rulesOpen;
    draw();
  });

  /** Aufklapper (wie „So zählt die Statistik“), mit Zahl bei der gesehenen Liste. */
  function createDisc(act, title, panelId, counted) {
    const chevron = icon('chevronRight');
    const count = counted ? el('span', { className: 'wb-count' }) : null;
    const toggle = el('button', { className: 'wb-disc', attrs: { type: 'button', 'aria-expanded': 'false' }, dataset: { act } }, chevron,
      el('span', { text: title }), counted ? ' ' : null, count);
    const box = el('div', { className: 'wb-stathints__disc' }, toggle);
    return {
      node: box,
      toggle,
      paint(isOpen, n = null) {
        setAttr(toggle, 'aria-expanded', isOpen ? 'true' : 'false');
        if (isOpen) setAttr(toggle, 'aria-controls', panelId);
        else dropAttr(toggle, 'aria-controls');
        setText(chevron, isOpen ? ICONS.chevronDown : ICONS.chevronRight);
        if (count && n !== null) setText(count, statInt(n));
      },
    };
  }

  // ---------- Folge und Länge ----------

  /** Gezeigte Zeilen einer Liste: die ersten ‹limit› des Modells; unter der Maus in der gezeichneten Folge, Neues hinten, nichts Sichtbares weg. */
  function arrange(list, all, limit) {
    const natural = all.slice(0, limit);
    const before = orders.get(list);
    if (!ctx.hovering || !before) {
      orders.set(list, natural.map(r => r.key));
      return natural;
    }
    const keep = new Set(before);
    const byKey = new Map(all.map(r => [r.key, r]));
    const keys = keepOrder(before, all.filter((r, i) => i < limit || keep.has(r.key)).map(r => r.key));
    orders.set(list, keys);
    return keys.map(k => byKey.get(k));
  }

  /** „Alle ‹n› zeigen“, „‹k› weitere zeigen“, „Weniger zeigen“ als letzte Zeile der Karte: zwei feste Knöpfe (der Fokus bleibt am Knopf). */
  function createMore(list) {
    const more = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'hint-more', list } });
    const less = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'hint-less', list }, text: H.buttons.showLess });
    const row = el('li', { className: 'wb-stathints__more' }, more, less);
    onPress(more, () => {
      const n = drawn.get(list) ?? 0;
      wanted.set(list, n < STEP ? STEP : n + STEP);
      draw();
      (more.hidden ? less : more).focus({ preventScroll: true });
    });
    onPress(less, () => {
      wanted.delete(list);
      orders.delete(list); // eigene Handlung: sonst hielte die Maus darüber die lange Liste
      draw();
      more.focus({ preventScroll: true });
    });
    return {
      /** Zeile oder null: total Einträge, shown gezeigte, base so viele zeigt die gekürzte Liste. */
      row(total, shown, base) {
        const hasMore = total > shown;
        const hasLess = wanted.has(list) && shown > base;
        if (!hasMore && !hasLess) return null;
        setHidden(more, !hasMore);
        setText(more, hasLess ? STATS_TEXTS.showMore(Math.min(total - shown, STEP)) : H.buttons.showAll(total));
        setHidden(less, !hasLess);
        return row;
      },
    };
  }

  function showGroups(all) {
    allGroups = all;
    orders.delete(GROUP_LIST);
    draw();
    const target = all ? groupsLess : groupsMore;
    if (groupsRow.parentNode === node && !target.hidden) target.focus({ preventScroll: true });
  }

  /** Zeile aus dem Vorrat oder neu (höchstens ‹budget› neue je Zeichnen); null = folgt im nächsten Zug. */
  function takeRow(store, key, build) {
    let row = store.get(key);
    if (row) return row;
    if (budget <= 0) {
      behind = true;
      return null;
    }
    budget -= 1;
    row = build(key);
    store.set(key, row);
    return row;
  }

  // ---------- Zeile einer Meldung ----------

  function createRow(key) {
    const chevron = icon('chevronRight');
    const level = createLevel();
    const textNode = el('span', { className: 'wb-stathint__text' });
    const whereText = el('span');
    const where = el('span', { className: 'wb-stathint__where' }, hid(', '), whereText);
    const noteText = el('span');
    const note = el('span', { className: 'wb-stathint__note' }, hid(', '), noteText);
    const whenText = el('span');
    const when = el('span', { className: 'wb-stathint__when' }, hid(', '), whenText);
    const toggle = el('button', { className: 'wb-stathint__tog', attrs: { type: 'button', 'aria-expanded': 'false' }, dataset: { act: 'hint-open', key } }, chevron,
      level.node, hid(': '), el('span', { className: 'wb-stathint__body' }, textNode, where, note), when);
    const act = el('button', { className: 'wb-btn wb-stathint__act', attrs: { type: 'button' }, dataset: { act: 'hint-seen', key }, text: H.buttons.seen });
    const li = el('li', { className: 'wb-stathint', dataset: { key } }, toggle, act);
    const panelId = `central-stats-hint-${nextId++}`;
    let panel = null; // { node, sig } der offenen Zeile
    onPress(toggle, () => {
      if (open.has(key)) open.delete(key);
      else open.add(key);
      draw();
    });
    onPress(act, () => seeOne(key));

    function paintPanel(item) {
      if (!item.open) {
        if (panel) panel.node.remove();
        panel = null;
        dropAttr(toggle, 'aria-controls');
        return;
      }
      const facts = hintFacts(item, item.rose, state);
      const sig = JSON.stringify(facts);
      if (!panel) {
        panel = { node: el('div', { className: 'wb-stathint__open', attrs: { id: panelId } }), sig: null };
        li.append(panel.node);
      }
      setAttr(toggle, 'aria-controls', panelId);
      if (panel.sig === sig) return;
      panel.sig = sig;
      panel.node.replaceChildren(...(facts ? factNodes(facts, key) : []));
    }

    return {
      node: li,
      focus() {
        toggle.focus({ preventScroll: true });
      },
      /** Nur schließen (beim Verlassen des Bereichs), ohne neu zu zeichnen. */
      close() {
        setAttr(toggle, 'aria-expanded', 'false');
        setText(chevron, ICONS.chevronRight);
        paintPanel({ open: false });
      },
      paint(item, locked) {
        level.paint(item.level, item.levelText);
        setText(textNode, item.sentence);
        setHidden(where, !isText(item.folder));
        setText(whereText, item.folder ?? '');
        setOrDrop(where, 'title', item.folder ? item.subject : null);
        setHidden(note, !isText(item.note));
        setText(noteText, item.note ?? '');
        setHidden(when, !isText(item.when));
        setText(whenText, item.when);
        setAttr(toggle, 'aria-expanded', item.open ? 'true' : 'false');
        setText(chevron, item.open ? ICONS.chevronDown : ICONS.chevronRight);
        setAttr(act, 'aria-label', H.aria.seen(item.short));
        lock(act, locked, item.warn ? H.tips.seenWarn : H.tips.seenInfo);
        paintPanel(item);
      },
    };
  }

  /** Einzelheiten einer Meldung und „Regel geprüft mit …“. */
  function factNodes(facts, key) {
    const parts = [];
    const add = (term, ...nodes) => {
      parts.push(el('dt', { text: term }), el('dd', {}, ...nodes));
    };
    if (facts.label !== null) {
      if (facts.isPath) {
        const glyph = icon('copy');
        const label = el('span', { className: 'wb-btn__label', text: H.buttons.copyPath });
        const button = el('button', { className: 'wb-btn', attrs: { type: 'button' }, dataset: { act: 'hint-copy', key } }, glyph,
          el('span', { className: 'wb-btn__swap' }, label, el('span', { className: 'wb-btn__sizer', attrs: { 'aria-hidden': 'true' }, text: H.buttons.copyPath })));
        /** „Kopiert“ (C 6.6): Haken und Wort am selben Knopf, data-copied für den Rauchtest; die Breite hält der Platzhalter. */
        const paint = on => {
          setText(glyph, on ? ICONS.check : ICONS.copy);
          setText(label, on ? H.buttons.copied : H.buttons.copyPath);
          if (on) button.dataset.copied = 'true';
          else delete button.dataset.copied;
        };
        if (copied && copied.key === key) {
          copied.paint = paint; // die Einzelheiten wurden neu gebaut, während „Kopiert“ steht
          paint(true);
        }
        onPress(button, () => doCopy(key, facts.value, paint));
        add(facts.label, el('span', { className: 'wb-stathint__path', text: facts.value }), el('div', { className: 'wb-stathint__copy' }, button));
      } else add(facts.label, facts.value);
    }
    if (facts.names.length > 0) add(H.labels.names, H.names(facts.names, facts.more));
    if (facts.also !== null) add(H.labels.also, facts.also);
    if (facts.seen !== null) add(H.labels.seen, facts.seen);
    if (isText(facts.why)) add(H.labels.why, facts.why);
    if (isText(facts.todo)) add(H.labels.todo, facts.todo);
    if (facts.source) add(H.labels.source, sourceNode(facts.source, openLink));
    const nodes = [el('dl', { className: 'wb-stathint__facts' }, ...parts)];
    if (isText(facts.checked)) nodes.push(el('p', { className: 'wb-stathint__rule', text: facts.checked }));
    return nodes;
  }

  // ---------- Zeile der gesehenen Liste ----------

  function createSeenRow(key) {
    const level = createLevel();
    const textNode = el('span', { className: 'wb-stathint__text' });
    const glyph = icon('folder');
    const name = el('span');
    const path = el('span', { className: 'wb-stathint__path' });
    const gone = el('span', { className: 'wb-stattab__mark', text: H.gone });
    const proj = el('span', { className: 'wb-stathint__proj' }, glyph, name);
    const at = el('span');
    const applies = el('span');
    const stateNode = el('span', { className: 'wb-stathint__state' }, at, applies);
    const act = el('button', { className: 'wb-btn wb-stathint__act', attrs: { type: 'button' }, dataset: { act: 'hint-restore', key }, text: H.buttons.restore });
    const li = el('li', { className: 'wb-stathint wb-stathint--seen', dataset: { key } }, level.node, el('span', { className: 'wb-stathint__body' }, textNode, proj),
      stateNode, act);
    onPress(act, () => restoreOne(key));
    return {
      node: li,
      focus() {
        act.focus({ preventScroll: true });
      },
      paint(entry, locked) {
        const off = entry.applies === false;
        level.paint(entry.level, H.levelText[entry.level], off);
        setText(textNode, entry.short);
        setText(glyph, entry.project.all ? ICONS.all : ICONS.folder);
        setText(name, entry.project.name);
        setOrDrop(name, 'title', entry.project.folder);
        const facts = hintFacts(entry, null, state);
        const dir = facts && facts.isPath ? whereOf(facts.value, entry.project.folder) : null;
        setText(path, dir ?? '');
        setOrDrop(path, 'title', dir === null ? null : facts.value);
        // ' ' zwischen den Teilen nur für Bildschirmleser und Kopieren: im Raster der Zeile trennt der Abstand
        const parts = [glyph, name, dir === null ? null : path, entry.gone ? gone : null].filter(Boolean);
        if (parts.length !== proj.children.length || parts.some((n, i) => n !== proj.children[i])) {
          proj.replaceChildren(...parts.flatMap((n, i) => (i < 2 ? [n] : [' ', n])));
        }
        const date = dayText(entry.at);
        setText(at, date === '' ? '' : H.seenOn(date));
        setText(applies, entry.applies === true ? H.appliesNow : entry.applies === false ? H.appliesNot : H.appliesChecking);
        setOrDrop(applies, 'title', entry.appliesNote);
        setClass(stateNode, off ? 'wb-stathint__state wb-stathint__state--off' : 'wb-stathint__state');
        setAttr(act, 'aria-label', H.aria.restore(entry.short));
        lock(act, locked, null);
      },
    };
  }

  // ---------- Gruppen ----------

  function groupOf(g) {
    let part = groups.get(g.key);
    if (part) return part;
    const name = el('span', { className: 'wb-stathints__gname' });
    const gsum = el('span', { className: 'wb-stathints__gsum' });
    const title = el('h3', { className: 'wb-stat__h3 wb-stathints__group', attrs: { id: `central-stats-hints-g-${nextId++}` } }, icon(g.all ? 'all' : 'folder'), name, ' ', gsum);
    part = { title, name, gsum, list: el('ul', { className: 'wb-stathints__list', attrs: { role: 'list' }, dataset: { list: g.key } }), more: createMore(g.key) };
    groups.set(g.key, part);
    return part;
  }

  /** Knoten einer Gruppe: Überschrift (nicht im Umfang Projekt) und Karte mit ihren Zeilen. */
  function drawGroup(g, single, used) {
    const part = groupOf(g);
    const items = arrange(g.key, g.items, g.shown);
    drawn.set(g.key, items.length);
    const nodes = [];
    for (const item of items) {
      const row = takeRow(rows, item.key, createRow);
      if (!row) continue;
      used.add(item.key);
      row.paint(item, view.locked);
      nodes.push(row.node);
    }
    const first = single ? FIRST_FOLDER : FIRST_GROUP;
    const more = part.more.row(g.items.length, items.length, Math.min(g.items.length, Math.max(g.warnings, first)));
    if (more) nodes.push(more);
    statsSetChildren(part.list, nodes);
    setAttr(part.list, 'aria-labelledby', single ? HEAD_ID : part.title.id);
    if (single) return [part.list];
    setText(part.name, g.name);
    setOrDrop(part.name, 'title', g.folder);
    setText(part.gsum, g.summary);
    return [part.title, part.list];
  }

  function drawSeen(used) {
    const shown = arrange(SEEN_LIST, view.seen, view.seenShown);
    drawn.set(SEEN_LIST, shown.length);
    const nodes = [];
    for (const entry of shown) {
      const row = takeRow(seenRows, entry.key, createSeenRow);
      if (!row) continue;
      used.add(entry.key);
      row.paint(entry, view.locked);
      nodes.push(row.node);
    }
    const more = seenMore.row(view.seen.length, shown.length, Math.min(view.seen.length, FIRST_SEEN));
    if (more) nodes.push(more);
    statsSetChildren(seenList, nodes);
  }

  /** „Was geprüft wird“: echte Tabelle, nur offen gebaut und nur bei geändertem Inhalt neu; Rollen ausdrücklich (schmal sind es Blöcke). */
  function rulesNode() {
    const sig = JSON.stringify(view.rules);
    if (rulesPanel && rulesPanel.sig === sig) return rulesPanel.node;
    const cell = (...kids) => el('td', { attrs: { role: 'cell' } }, ...kids);
    const table = el('table', { className: 'wb-stathints__rules', attrs: { role: 'table' } }, el('caption', { className: 'visually-hidden', text: H.table.caption }),
      el('thead', { attrs: { role: 'rowgroup' } }, el('tr', { attrs: { role: 'row' } },
        ...H.table.columns.map(text => el('th', { attrs: { scope: 'col', role: 'columnheader' }, text })))),
      el('tbody', { attrs: { role: 'rowgroup' } }, ...view.rules.rows.map(r => {
        const level = createLevel();
        level.paint(r.level, r.levelText);
        return el('tr', { attrs: { role: 'row' } }, cell(level.node), cell(r.what), cell(r.limit), cell(r.applies), cell(r.source ? sourceNode(r.source, openLink) : null));
      })));
    rulesPanel = { sig, node: el('div', { className: 'wb-stathints__panel', attrs: { id: RULES_ID } }, table, el('p', { className: 'wb-stat__foot', text: view.rules.foot })) };
    return rulesPanel.node;
  }

  // ---------- Handlungen ----------

  const locked = () => !view || view.locked === true;
  /** 400 ms nach dem Entfernen einer Zeile wirkt kein einzelnes „Gesehen“ und „Wieder zeigen“: die nächste Zeile rückt unter den Zeiger. */
  const guarded = () => Number(now()) - lastRemoved < PROTECT_MS;
  const focusInside = () => !!doc && !!doc.activeElement && doc.activeElement !== doc.body && node.contains(doc.activeElement);

  /** Ansage in #central-stats-hints-live: erst leeren, dann setzen, damit auch eine gleiche Ansage neu vorgelesen wird. */
  function announce(text) {
    if (!isText(text)) return;
    if (announceTimer !== null) clearTimer(announceTimer);
    setText(live, '');
    announceTimer = setTimer(() => {
      announceTimer = null;
      setText(live, text);
    }, ANNOUNCE_MS);
  }

  /** Handlung abschicken: höchstens 500 gültige Einträge, n steigt streng, die Zeilen sind bis ack ≥ n weg. Gibt die Zahl der geschickten Einträge zurück. */
  function submit(action, entries) {
    const items = entries.filter(e => e && isText(e.key) && e.key.length <= MAX_KEY && (e.level === 'warn' || e.level === 'info')).slice(0, MAX_ITEMS)
      .map(e => ({ key: e.key, level: e.level }));
    if (items.length === 0) return 0;
    lastN = Math.max(lastN + 1, state.ack + 1, Math.floor(Number(now()) || 0)); // über dem ack des Hosts, auch nach Neuladen mit zurückgestellter Uhr
    pending.push({ n: lastN, action, items, at: Number(now()) });
    send('central-stats-hint', { n: lastN, action, items: items.map(i => ({ key: i.key, level: i.level })) });
    lastRemoved = Number(now());
    return items.length;
  }

  /** Nach der Handlung zeichnen (die Fokusregel steht im Zeichnen), danach ansagen. */
  function afterAction(text, toHead) {
    const had = focusInside();
    draw();
    if (toHead && had) head.focus({ preventScroll: true });
    announce(typeof text === 'function' ? text() : text);
  }

  function seeOne(key) {
    if (locked() || guarded() || !view) return;
    const item = view.groups.flatMap(g => g.items).find(i => i.key === key);
    if (!item || submit('seen', [{ key, level: item.level }]) === 0) return;
    afterAction(() => (view.warnings + view.infos === 0 ? H.announce.seenLast : H.announce.seen), false);
  }

  /** Die gezeigten Zeilen in gezeigter Folge (Gruppen in ihrer Folge, je Gruppe die Folge der Liste), nicht die gekürzten und nicht die DOM-Knoten. */
  function shownEntries() {
    const byKey = new Map(view.groups.map(g => [g.key, g]));
    const entries = [];
    for (const gk of orders.get(GROUP_LIST) ?? view.groups.map(g => g.key)) {
      const g = byKey.get(gk);
      if (!g) continue;
      const items = new Map(g.items.map(i => [i.key, i]));
      for (const k of orders.get(gk) ?? g.items.slice(0, g.shown).map(i => i.key)) {
        const item = items.get(k);
        if (item) entries.push({ key: item.key, level: item.level });
      }
    }
    return entries;
  }

  function seeAll() {
    if (locked() || !view) return;
    const n = submit('seen', shownEntries());
    if (n === 0) return;
    afterAction(() => (n === 1 ? (view.warnings + view.infos === 0 ? H.announce.seenLast : H.announce.seen) : H.announce.seenMany(n)), true);
  }

  function restoreOne(key) {
    if (locked() || guarded() || !view) return;
    const entry = view.seen.find(e => e.key === key);
    if (!entry || submit('restore', [{ key, level: entry.level }]) === 0) return;
    afterAction(entry.applies === true ? H.announce.restored : H.announce.restoredLater, false);
  }

  function restoreEvery() {
    if (locked() || !view) return;
    const entries = view.seen.map(e => ({ key: e.key, level: e.level }));
    const n = submit('restore', entries);
    if (n === 0) return;
    const single = n === 1 ? view.seen.find(e => e.key === entries[0].key) : null;
    afterAction(n === 1 ? (single && single.applies === true ? H.announce.restored : H.announce.restoredLater) : H.announce.restoredMany(n), true);
  }

  /** „Pfad kopieren“: der Text geht an den Host, das Wort am Knopf ist 2 s „Kopiert“, dazu die Ansage. */
  function doCopy(key, text, paint) {
    copy(text);
    if (copied) {
      clearTimer(copied.timer);
      if (copied.key !== key) copied.paint(false);
    }
    const mine = { key, paint, timer: null };
    mine.timer = setTimer(() => {
      mine.paint(false);
      if (copied === mine) copied = null;
    }, COPIED_MS);
    copied = mine;
    paint(true);
    announce(H.announce.copied);
  }

  /** Bestätigte und überfällige Handlungen räumen (ack ≥ n; kein ack nach 10 s: der Stand des Hosts gilt). */
  function settle() {
    const t = Number(now());
    for (let i = pending.length - 1; i >= 0; i--) {
      if (pending[i].n <= state.ack || t - pending[i].at > ACK_MS) pending.splice(i, 1);
    }
  }

  // ---------- Fokus ----------

  /** Zeilenknopf der Meldungen in gezeigter Folge: Gruppen, darin die Liste (nur gebaute Zeilen). */
  function flatKeys() {
    const keys = [];
    for (const gk of orders.get(GROUP_LIST) ?? []) for (const k of orders.get(gk) ?? []) if (rows.has(k)) keys.push(k);
    return keys;
  }

  function planFocus() {
    const a = doc ? doc.activeElement : null;
    if (!a || a === doc.body || !node.contains(a)) return null;
    let li = a;
    while (li && li !== node && !(li.tagName === 'LI' && li.dataset && li.dataset.key !== undefined)) li = li.parentNode;
    if (!li || li === node) return null;
    const seen = String(li.className).split(' ').includes('wb-stathint--seen');
    const seq = seen ? (orders.get(SEEN_LIST) ?? []).filter(k => seenRows.has(k)) : flatKeys();
    const at = seq.indexOf(li.dataset.key);
    return at < 0 ? null : { a, seen, seq: seq.slice(), at };
  }

  /** Nach dem Zeichnen: Ist die Zeile mit dem Fokus weg und der Fokus nirgends sonst, geht er an die nächste, sonst die vorige, sonst das h2. */
  function applyFocus(plan) {
    if (!plan || node.contains(plan.a)) return;
    const cur = doc.activeElement;
    if (cur && cur !== doc.body) return; // schon umgezogen oder anderswo: nie holen
    const store = plan.seen ? seenRows : rows;
    for (const k of [...plan.seq.slice(plan.at + 1), ...plan.seq.slice(0, plan.at).reverse()]) {
      const r = store.get(k);
      if (r && node.contains(r.node)) {
        r.focus();
        return;
      }
    }
    head.focus({ preventScroll: true });
  }

  // ---------- Zeichnen ----------

  function stopTimer() {
    if (timer === null) return;
    clearTimer(timer);
    timer = null;
  }

  /** Mit dem letzten Aufruf von update zeichnen (auch nach einem Klick im Abschnitt). */
  function draw() {
    if (!ctx) return;
    stopTimer();
    if (raw !== null) {
      state = normalizeHints(raw);
      raw = null;
      settle();
    }
    const first = state.firstPass || ctx.firstPass === true; // beide Angaben: „vorläufig“, nie „weg“ oder „trifft nicht zu“
    const next = hintsView(first === state.firstPass ? state : { ...state, firstPass: first }, ctx.scope, { period: ctx.period, now: now(), tz, projects: ctx.projects,
      pending, active: ctx.active !== false, open, shown: wanted, seenShown: wanted.get(SEEN_LIST), allGroups });
    if (!next.visible) return;
    view = next;
    budget = STEP;
    behind = false;
    const plan = planFocus();
    paint();
    applyFocus(plan);
    if (behind) {
      timer = setTimer(() => {
        timer = null;
        draw();
      }, 0);
    }
  }

  function paint() {
    const ok = view.status === 'ok';
    const kind = ctx.scope.kind;
    const summary = ok ? view.summary : '';
    setText(sumText, summary);
    setHidden(sum, summary === '');
    setHidden(chip, !(ok && view.provisional));
    setText(checked, ok ? view.checked : view.summary);
    setHidden(seenAll, !(ok && view.warnings + view.infos >= 2));
    lock(seenAll, view.locked, H.tips.seenAll);
    setText(sub, view.sub);
    if (view.status === 'checking') setAttr(node, 'aria-busy', 'true');
    else dropAttr(node, 'aria-busy');

    const nodes = [headRow, sub];
    if (view.bar === null) bar = null;
    else {
      if (!bar || bar.kind !== view.bar) bar = { kind: view.bar, node: createBar(view.bar) };
      nodes.push(bar.node);
    }
    if (view.empty) {
      setClass(card, ok ? 'wb-stat__none' : 'wb-stat__none wb-stathints__wait');
      setText(card, view.empty.text);
      nodes.push(card);
    }
    const used = new Set();
    const shownGroups = arrange(GROUP_LIST, view.groups, view.groups.length);
    for (const g of shownGroups) nodes.push(...drawGroup(g, kind === 'folder', used));
    const quiet = view.groups.filter(g => !g.all && g.warnings === 0).length;
    const canLess = kind === 'all' && allGroups && quiet > QUIET_GROUPS;
    if (view.restGroups > 0 || canLess) {
      setHidden(groupsMore, view.restGroups === 0);
      setText(groupsMore, H.buttons.moreProjects(view.restGroups));
      setHidden(groupsLess, !canLess);
      nodes.push(groupsRow);
    }
    if (view.others > 0) {
      setText(othersText, H.others(view.others));
      nodes.push(others);
    }
    const usedSeen = new Set();
    const parts = [];
    if (view.seen.length > 0) {
      seenDisc.paint(seenOpen, view.seen.length);
      setHidden(restoreAll, !(seenOpen && view.seen.length >= 2));
      lock(restoreAll, view.locked, H.tips.restoreAll);
      parts.push(seenDisc.node);
      if (seenOpen) {
        drawSeen(usedSeen);
        parts.push(seenPanel);
      }
    }
    if (view.rules.rows.length > 0) {
      rulesDisc.paint(rulesOpen);
      parts.push(rulesDisc.node);
      if (rulesOpen) parts.push(rulesNode());
    }
    statsSetChildren(discs, parts);
    nodes.push(discs, live);
    statsSetChildren(node, nodes);
    for (const key of [...rows.keys()]) if (!used.has(key)) rows.delete(key);
    for (const key of [...seenRows.keys()]) if (!usedSeen.has(key)) seenRows.delete(key);
    const groupKeys = new Set(shownGroups.map(g => g.key));
    for (const key of [...groups.keys()]) if (!groupKeys.has(key)) groups.delete(key);

    // Karte „wird geprüft“ nach einem Wiedereintritt so hoch wie zuletzt
    const held = (view.status === 'checking' || view.status === 'waiting') && hold > 0;
    setClass(node, held ? `${BASE} wb-stathints--hold` : BASE);
    const height = held ? `${hold}px` : '';
    if (node.style.getPropertyValue('min-height') !== height) {
      if (held) node.style.setProperty('min-height', height);
      else node.style.removeProperty('min-height');
    }
  }

  /** Wiedereintritt: Der Host prüft neu; bis dahin gilt kein alter Stand, auch keiner, der verborgen noch ankam. */
  function enter() {
    if (!left) return;
    left = false;
    measure = true;
    if (raw !== null) {
      state = normalizeHints(raw);
      raw = null;
    }
    state = { ...state, checkedAt: null, failed: false };
  }

  return {
    node,
    enter,
    hide: stopTimer,
    receive(message) {
      if (message && typeof message === 'object' && message.type === 'central-stats-hints') raw = message;
    },
    update({ scope = null, period = 'all', projects = [], active = true, firstPass = false, hovering = false } = {}) {
      const kind = scope && typeof scope === 'object' ? scope.kind : null;
      const sig = JSON.stringify([kind, kind === null ? null : scope.folders ?? null, period]);
      if (sig !== orderSig) {
        orderSig = sig;
        orders.clear(); // die gehaltene Folge gilt nicht mehr
      }
      enter();
      if (measure) {
        measure = false;
        const height = Number(node.offsetHeight);
        if (Number.isFinite(height) && height > 0) hold = height;
      }
      ctx = { scope: scope ?? { kind: null }, period, projects, active, firstPass, hovering };
      draw();
    },
    leave() {
      stopTimer();
      if (announceTimer !== null) clearTimer(announceTimer);
      announceTimer = null;
      setText(live, '');
      left = true;
      orders.clear();
      open.clear();
      for (const row of rows.values()) row.close();
      seenOpen = false;
      rulesOpen = false;
      seenDisc.paint(false);
      setHidden(restoreAll, true);
      rulesDisc.paint(false);
      seenPanel.remove();
      if (rulesPanel) rulesPanel.node.remove();
    },
    focusHead() {
      head.focus({ preventScroll: true });
    },
  };
}
