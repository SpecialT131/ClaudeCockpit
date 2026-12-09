// usage-view.js – Inhalt des Reiters „Nutzung“
// Zweck: createUsageView(root, { send, fileMenu, notice, now }) baut in root (section#usage-layer) von oben nach unten:
//        Suchfeld, Kopf (Woche mit Zuwachs, Rücksetzzeit und Stand; Kontext), „Größte Posten“, „Nach Agentenart“,
//        „Dateien – von Claude selbst geladen“, „Dateien – mit Read gelesen“, „Kontext (wie /context)“ und den Fuß mit
//        „Zusammenfassung kopieren“. Die Daten kommen als usage-report (report, backfilling; update) und usage (bars;
//        setBars) vom Host; main.js verdrahtet sie und schickt usage-open und usage-close (view-tabs.js, openUsage).
// Stand: 2026-12-06
import { el, onPress, scrollWithin, setHidden, setText } from './dom.js';
import { ICONS, icon } from './icons.js';
import { attachListMenu, createMenuHold } from './context-menu.js';
import { agentGroupLabel, agentKindTag, byTexts, formatHead, reasonTexts, formatSize, formatTokens, hhmm, toMs, topKindLabel } from './usage-format.js';
import { usageSummary } from './usage-summary.js';
import { formatDecimal, formatInteger } from './format.js';
import { usageTexts } from './texts/usage.js';

const T = usageTexts;
const DASH = '–';
const NO_CONTEXT_HINT = T.notes.noContext;
const BACKFILL_TEXT = T.notes.backfill;
const NO_REPORT_TEXT = T.notes.noReport;
const MAX_ROWS = 200; // höchstens so viele Zeilen je Liste im DOM (der Rest bleibt über die Suche erreichbar)
const SEARCH_DELAY_MS = 150; // Entprellen beim Tippen; Esc und Leeren wirken sofort

const SECTIONS = [
  { id: 'top', title: T.sections.top },
  { id: 'agents', title: T.sections.agents },
  { id: 'instructions', title: T.sections.instructions },
  { id: 'reads', title: T.sections.reads },
  { id: 'context', title: T.sections.context },
];

const list = value => (Array.isArray(value) ? value : []);
const isNumber = v => typeof v === 'number' && Number.isFinite(v);

/** „9×“ – Anzahl mit Mal-Zeichen. */
const times = n => `${isNumber(n) ? n : 1}×`;

/** Zeichen je Token für den Fuß: „2“ bzw. „1,8“. */
const formatFactor = cpt => formatDecimal(Math.round(cpt * 10) / 10);

/**
 * @param {HTMLElement} root section#usage-layer
 * @param {{ send: (type: string, fields: object) => void,
 *           fileMenu?: { show: (row: object, place: object) => boolean } | null,
 *           notice?: (text: string) => void, now?: () => number, doc?: Document,
 *           dock?: { text: string, title: string, label: string, onPress: () => void } | null }} deps
 */
export function createUsageView(root, { send, fileMenu = null, notice, now = () => Date.now(), doc = globalThis.document, dock = null, dockHost = null }) {
  let report = null;
  let backfilling = true;
  let bars = null;
  let query = '';
  let hovering = false;
  let pending = false; // ein Bericht wartet, bis Maus und Menü die Anordnung freigeben
  let drawn = false; // der erste Bericht seit dem Öffnen steht in den Listen
  let wanted = null; // Abschnitt, zu dem nach dem Füllen gerollt wird
  let autoTop = null; // scrollTop nach dem letzten selbst gesetzten Rollen: hat der Nutzer danach gerollt, endet der Wunsch
  const rows = new WeakMap(); // Zeilenknoten → Zeile für das Kontextmenü
  const signatures = new Map(); // Abschnitt → Stand der gezeichneten Daten (Daten + Suche)
  const dataSigs = new Map(); // Abschnitt → Fingerabdruck der Daten, einmal je update() berechnet
  let searchTimer = null;
  let belegt = null; // Zeile „Kontext belegt“ im Abschnitt ohne /context (setBars aktualisiert nur sie)
  const bodies = new Map(); // Abschnitt → Inhaltsknoten
  const sections = new Map(); // Abschnitt → Knoten

  // ---------- Gerüst ----------

  const search = el('input', {
    className: 'usage-search__input',
    attrs: { id: 'usage-search-input', type: 'text', placeholder: T.search.placeholder, spellcheck: 'false', autocomplete: 'off', 'aria-label': T.search.inputLabel },
    on: {
      input: () => {
        if (searchTimer !== null) clearTimeout(searchTimer);
        searchTimer = setTimeout(() => { searchTimer = null; applyQuery(); }, SEARCH_DELAY_MS);
      },
      keydown: ev => {
        // Esc leert zuerst das Feld; erst ein zweites Esc erreicht die Seite (Reiter „Terminal“).
        if (ev.key === 'Escape' && String(search.value ?? '') !== '') {
          ev.preventDefault();
          search.value = '';
          applyQuery();
        }
      },
    },
  });
  const count = el('span', { className: 'usage-search__count', attrs: { 'aria-live': 'polite' } });
  // „Abdocken“ (Hauptseite) bzw. „Andocken“ (Fenster) als letzter Knopf der Suchzeile; onPress: die
  // gehaltene Eingabetaste wirkt einmal. Ohne dock keiner.
  let dockButton = null;
  if (dock && typeof dock === 'object') {
    // Symbol (aria-hidden) und Wort getrennt; ohne bekanntes Symbol nur das Wort.
    const dockIcon = typeof dock.icon === 'string' && Object.prototype.hasOwnProperty.call(ICONS, dock.icon) ? icon(dock.icon) : null;
    dockButton = el('button', { className: 'button usage-dock', attrs: { type: 'button', title: dock.title, 'aria-label': dock.label } },
      dockIcon, el('span', { className: 'usage-dock__label', text: dock.text }));
    onPress(dockButton, () => { if (typeof dock.onPress === 'function') dock.onPress(); });
    // dockHost: der Knopf steht im Kopf des Fensters statt in der Suchzeile.
    if (dockHost) {
      dockHost.append(dockButton);
      dockButton = null;
    }
  }
  const searchBar = el('div', { className: 'usage-search', attrs: { role: 'search', 'aria-label': T.search.barLabel } },
    el('label', { className: 'visually-hidden', text: T.search.textLabel, attrs: { for: 'usage-search-input' } }), search, count, dockButton);

  const head = el('div', { className: 'usage-head', attrs: { role: 'group', 'aria-label': T.search.headLabel } });
  const note = el('p', { className: 'usage-note', attrs: { role: 'status' } });
  note.hidden = true;

  const scroll = el('div', {
    className: 'usage-scroll',
    attrs: { tabindex: '0', role: 'region', 'aria-label': T.search.regionLabel },
    on: {
      pointerenter: () => { hovering = true; },
      pointerleave: () => { hovering = false; if (!menuHold.held() && pending) renderAll(true); },
    },
  });
  scroll.append(searchBar, head, note);
  for (const s of SECTIONS) {
    const titleId = `usage-title-${s.id}`;
    const body = el('div', { className: 'usage-section__body' });
    const section = el('section', { className: 'usage-section', dataset: { section: s.id }, attrs: { 'aria-labelledby': titleId } },
      el('h3', { className: 'usage-section__title', text: s.title, attrs: { id: titleId } }), body);
    bodies.set(s.id, body);
    sections.set(s.id, section);
    scroll.append(section);
  }

  const copyButton = el('button', {
    className: 'button usage-copy',
    text: T.copy.text,
    attrs: { type: 'button', title: T.copy.title },
    on: { click: copySummary },
  });
  const footNote = el('span', { className: 'usage-foot__note' });
  scroll.append(el('div', { className: 'usage-foot' }, footNote, copyButton));
  root.append(scroll);

  /** Suchtext aus dem Feld übernehmen und die Listen sofort neu zeichnen (Entprellen und Esc rufen es). */
  function applyQuery() {
    if (searchTimer !== null) {
      clearTimeout(searchTimer);
      searchTimer = null;
    }
    const next = String(search.value ?? '').trim().toLowerCase();
    // Wer sucht, will die Treffer sehen, nicht zum Kontext-Teil zurückgerollt werden: ein geänderter Suchtext beendet den Wunsch.
    if (next !== query) {
      wanted = null;
      autoTop = null;
    }
    query = next;
    renderAll(true);
  }

  function copySummary() {
    send('clipboard-write', { text: usageSummary(report, bars, now()) });
    if (typeof notice === 'function') notice(T.copy.done);
  }

  // ---------- Kontextmenü an Zeilen mit Pfad ----------

  const menuHold = createMenuHold(() => { if (pending) renderAll(true); });

  function openMenu(row, anchor, opener) {
    if (!fileMenu) return;
    menuHold.show({ via: 'keyboard', point: null, restore: opener, key: null, anchor, fallback: () => scroll.focus({ preventScroll: true }) },
      spec => fileMenu.show(row, spec));
  }

  /** Zeilenknoten, in dem das Ziel liegt (nur bis zur Wurzel). */
  function rowOf(target) {
    for (let n = target; n && n !== root; n = n.parentNode) if (rows.has(n)) return n;
    return null;
  }

  attachListMenu(scroll, {
    doc,
    find: target => {
      const node = rowOf(target);
      return node ? { row: rows.get(node), anchor: node } : null;
    },
    show: (found, place) => menuHold.show(Object.assign({}, place, {
      anchor: found.anchor,
      fallback: () => scroll.focus({ preventScroll: true }),
    }), spec => (fileMenu ? fileMenu.show(found.row, spec) : false)),
  });

  // ---------- Bausteine der Tabellen ----------

  const focusKeys = new WeakMap(); // Pfad-Knopf → Schlüssel (Abschnitt|Pfad), für den Fokus beim Neuaufbau
  const keysBySection = new Map(); // Abschnitt → Map Schlüssel → Knopf des letzten Aufbaus
  const countBySection = new Map(); // Abschnitt → Zahl der gezeigten Zeilen (für „n Treffer“)
  let building = null; // Schlüssel des Abschnitts im Aufbau

  const matches = (...texts) => {
    if (query === '') return true;
    for (const t of texts) if (t !== null && t !== undefined && String(t).toLowerCase().includes(query)) return true;
    return false;
  };

  const td = (children, numeric = false) => el('td', { className: numeric ? 'usage-num' : '' }, ...children);

  /** Ab MAX_ROWS Zeilen nur noch zählen. true = Zeile überspringen. */
  function full(trs) {
    if (trs.length < MAX_ROWS) return false;
    trs.more = (trs.more ?? 0) + 1;
    return true;
  }

  const moreOf = trs => trs.more ?? 0;

  /** numericFrom: Spalten ab diesem Index sind Zahlen; oder eine Liste der Zahlenspalten. */
  function makeTable(headers, numericFrom, trs) {
    const isNum = i => (Array.isArray(numericFrom) ? numericFrom.includes(i) : i >= numericFrom);
    const more = moreOf(trs);
    const last = more > 0
      ? [el('tr', { className: 'usage-more' }, el('td', { text: T.tables.moreRows({ n: formatInteger(more) }), attrs: { colspan: String(headers.length) } }))]
      : [];
    return el('div', { className: 'usage-table-wrap' }, el('table', { className: 'usage-table' },
      el('thead', null, el('tr', null, ...headers.map((h, i) => el('th', { text: h, className: isNum(i) ? 'usage-num' : '', attrs: { scope: 'col' } })))),
      el('tbody', null, ...trs, ...last)));
  }

  /** Zeile mit Pfad: der Pfad ist ein Knopf (Klick öffnet das Menü an dieser Zeile), die Zeile hat das Kontextmenü. */
  function pathCell(sectionId, tr, path, label) {
    if (typeof path !== 'string' || path === '') return td([label]);
    rows.set(tr, { list: 'usage', path, line: 1 });
    const button = el('button', {
      className: 'usage-file',
      text: label,
      attrs: { type: 'button', title: path, 'aria-haspopup': 'menu' },
      on: { click: () => openMenu(rows.get(tr), tr, button) },
    });
    const key = `${sectionId}|${path}`;
    focusKeys.set(button, key);
    if (building) building.set(key, button);
    return td([button]);
  }

  function sizeCell(tokens, approx, big) {
    return td([formatSize(tokens, approx), big === true ? ' ' : null, big === true ? el('span', { className: 'file-tag usage-big', text: T.tables.large }) : null], true);
  }

  /** Tabelle oder Hinweis „Keine Einträge.“ / „Keine Treffer.“ */
  function tableOrEmpty(headers, numericFrom, trs) {
    if (trs.length === 0) return el('p', { className: 'usage-empty', text: query === '' ? T.tables.empty : T.tables.noHits });
    return makeTable(headers, numericFrom, trs);
  }

  // ---------- Abschnitte ----------

  function topRows(r) {
    const out = [];
    for (const t of list(r.top)) {
      if (!matches(topKindLabel(t.kind), t.name, t.path)) continue;
      if (full(out)) continue;
      const tr = el('tr');
      // Unbekannte Größe (Hook-Rückfall) ergibt auch keine Gesamtgröße.
      const total = isNumber(t.tokensPerLoad) && !(t.tokensPerLoad === 0 && t.approx === true) ? formatSize(t.totalTokens, t.approx) : DASH;
      tr.append(td([topKindLabel(t.kind)]), pathCell('top', tr, t.path, String(t.name ?? t.path ?? '')), td([times(t.count)], true),
        sizeCell(t.tokensPerLoad, t.approx, t.big), td([total], true));
      out.push(tr);
    }
    return out;
  }

  function agentRows(r) {
    const out = [];
    for (const a of list(r.agents)) {
      const models = list(a.models).join(', ');
      const tag = agentKindTag(a.kind);
      const group = agentGroupLabel(a);
      if (!matches(group, models, tag)) continue;
      if (full(out)) continue;
      const share = isNumber(a.share) ? Math.max(0, Math.min(1, a.share)) : null;
      const fill = el('span', { className: 'usage-share__fill' });
      fill.style.setProperty('--usage-share', `${Math.round((share ?? 0) * 100)}%`);
      const bar = el('span', { className: 'usage-share', attrs: { 'aria-hidden': 'true' } }, fill);
      out.push(el('tr', null,
        td([group || DASH, tag ? ' ' : null, tag ? el('span', { className: 'file-tag', text: tag }) : null]),
        td([a.kind === 'main' || !isNumber(a.runs) ? DASH : String(a.runs)], true),
        td([models || DASH]),
        td([formatTokens(a.new)], true),
        td([formatTokens(a.cached)], true),
        td([bar, share === null ? DASH : T.format.percent({ n: Math.round(share * 100) })], true)));
    }
    return out;
  }

  function fileRows(sectionId, files, middle) {
    const out = [];
    for (const f of list(files)) {
      const middleText = middle(f);
      if (!matches(f.path, middleText)) continue;
      if (full(out)) continue;
      const tr = el('tr');
      tr.append(pathCell(sectionId, tr, f.path, String(f.path ?? '')), td([times(f.count)], true), td([middleText || DASH]),
        sizeCell(f.tokensPerLoad, f.approx, f.big));
      out.push(tr);
    }
    return out;
  }

  const reasonsOf = f => reasonTexts(f).join(', ');

  /** Pfade eines Auslösers: je einer ein Knopf mit dem Dateimenü (Liste usage, wie die Pfadspalte), gekürzt mit „…“ (CSS), voller Pfad im title. */
  function triggerCell(trigs) {
    if (trigs.length === 0) return td([DASH]);
    const nodes = [];
    trigs.forEach((path, i) => {
      if (i > 0) nodes.push(', ');
      const button = el('button', {
        className: 'usage-file usage-trigger',
        text: path,
        attrs: { type: 'button', title: path, 'aria-haspopup': 'menu' },
        on: { click: () => openMenu(rows.get(button), button, button) },
      });
      rows.set(button, { list: 'usage', path, line: 1 });
      nodes.push(button);
    });
    return td(nodes);
  }

  /** „Dateien – von Claude selbst geladen“: Datei, Ladungen, Art, wodurch, Auslöser, je Ladung. */
  function instructionRows(files) {
    const out = [];
    for (const f of list(files)) {
      const kinds = list(f.kinds);
      const trigs = list(f.triggers).filter(t => typeof t === 'string' && t !== '');
      const reasons = reasonsOf(f);
      if (!matches(f.path, reasons, kinds.join(', '), trigs.join(', '))) continue;
      if (full(out)) continue;
      const tr = el('tr');
      tr.append(pathCell('instructions', tr, f.path, String(f.path ?? '')), td([times(f.count)], true), td([kinds.join(', ') || DASH]),
        td([reasons || DASH]), triggerCell(trigs), sizeCell(f.tokensPerLoad, f.approx, f.big));
      out.push(tr);
    }
    return out;
  }
  const byOf = f => byTexts(f).join(', ');

  /** Zeilen einer Liste aus /context: Name (bei Memory-Dateien ein Pfad mit Menü), Detail, Token. */
  function namedRows(memory, items) {
    const trs = [];
    for (const n of list(items)) {
      // Sammelzeile („and 88 more“): die Bedeutung steht im Feld more, der Text kommt aus dem Textmodul.
      const collapsed = isNumber(n.more) ? T.tables.moreItems({ n: n.more }) : null;
      if (!matches(collapsed ?? n.name, n.detail)) continue;
      if (full(trs)) continue;
      const tr = el('tr');
      tr.append(collapsed !== null ? td([collapsed]) : memory ? pathCell('context', tr, n.name, String(n.name ?? '')) : td([String(n.name ?? DASH)]),
        td([n.detail ? String(n.detail) : DASH]), td([formatSize(n.tokens, n.approx)], true));
      trs.push(tr);
    }
    return trs;
  }

  /** Bereiche mit Anteil (nur mit Fenstergröße aus Claudes Daten, sonst „–“). */
  function categoryRows(last) {
    const size = isNumber(last.windowTokens) && last.windowTokens > 0 ? last.windowTokens : null;
    const trs = [];
    for (const c of list(last.categories)) {
      if (!matches(c.name)) continue;
      if (full(trs)) continue;
      let share = DASH;
      if (size !== null && isNumber(c.tokens)) {
        const p = Math.round((c.tokens / size) * 100);
        share = p === 0 && c.tokens > 0 ? T.format.percent({ n: '< 1' }) : T.format.percent({ n: p });
      }
      trs.push(el('tr', null, td([String(c.name ?? DASH)]), td([formatSize(c.tokens, c.approx)], true), td([share], true)));
    }
    return trs;
  }

  function contextSection(r) {
    const c = r.context ?? {};
    const last = c.last ?? null;
    belegt = null;
    if (last) {
      const at = toMs(c.lastAt);
      const used = isNumber(last.usedTokens) ? formatTokens(last.usedTokens) : DASH;
      const size = isNumber(last.windowTokens) ? T.context.of({ size: formatTokens(last.windowTokens) }) : '';
      const nodes = [el('p', { className: 'usage-line', text: [last.model ? String(last.model) : '', `${used}${size}`,
        at === null ? '' : T.context.output({ time: hhmm(new Date(at)) })].filter(Boolean).join(' · ') })];
      let n = 0;
      // MCP-Server nur hier, mit dem Zusatz „wenn alle geladen“ (ihre Werkzeuge sind deferred, nicht im Kontext).
      // Zahlenspalten je Tabelle: „Bereiche“ Token und Anteil, die übrigen die letzte Spalte.
      const parts = [
        [T.context.areas, T.tables.areas, [1, 2], categoryRows(last)],
        [T.context.memory, T.tables.memory, 2, namedRows(true, last.memoryFiles)],
        [T.context.skills, T.tables.skills, 2, namedRows(false, last.skills)],
        [T.context.servers, T.tables.servers, 2, namedRows(false, last.mcpServers)],
        [T.context.customAgents, T.tables.customAgents, 2, namedRows(false, last.customAgents)],
      ];
      for (const [title, headers, numeric, trs] of parts) {
        if (trs.length === 0) continue;
        n += trs.length + moreOf(trs);
        nodes.push(el('h4', { className: 'usage-sub', text: title }), makeTable(headers, numeric, trs));
      }
      if (n === 0 && query !== '') nodes.push(el('p', { className: 'usage-empty', text: T.tables.noHits }));
      return { nodes, n };
    }
    // Ohne /context: Gesamtbelegung, geladene Dateien, Namen der Skills und Server (ohne Token) und der Hinweis.
    belegt = el('li', { className: 'usage-belegt' });
    updateBelegt();
    const facts = [];
    const loaded = list(r.instructions).length;
    if (loaded > 0) facts.push(T.context.loadedFiles({ n: loaded }));
    const skills = list(c.skillNames);
    const servers = list(c.mcpServerNames);
    const skillHits = skills.filter(s => matches(s));
    const serverHits = servers.filter(s => matches(s));
    if (skillHits.length > 0) facts.push(T.context.skillList({ n: skills.length, names: skillHits.join(', ') }));
    if (serverHits.length > 0) facts.push(T.context.serverList({ names: serverHits.join(', ') }));
    const nodes = [el('p', { className: 'usage-hint', text: NO_CONTEXT_HINT }),
      el('ul', { className: 'usage-facts' }, belegt, ...facts.map(f => el('li', { text: f })))];
    return { nodes, n: skillHits.length + serverHits.length };
  }

  /** Zeile „Kontext belegt“ ohne /context: folgt den Balken (setBars), ohne die Listen anzufassen. */
  function updateBelegt() {
    if (belegt === null) return;
    const view = formatHead(bars, now()).context;
    const used = view.amount || (view.text !== DASH ? view.text : '');
    setText(belegt, used ? (view.stamp ? T.context.usedStamp({ amount: used, stamp: view.stamp }) : T.context.used({ amount: used })) : '');
    setHidden(belegt, used === '');
  }

  /** Aufbau je Abschnitt → { nodes, n }; der Vergleich der Daten steht in dataOf (einmal je update). */
  function plan(id, r) {
    const table = (headers, numericFrom, trs) => ({ nodes: [tableOrEmpty(headers, numericFrom, trs)], n: trs.length + moreOf(trs) });
    switch (id) {
      case 'top':
        return { make: () => table(T.tables.top, 2, topRows(r)) };
      case 'agents':
        return { make: () => {
          const t = table(T.tables.agents, 1, agentRows(r));
          t.nodes.push(el('p', { className: 'usage-note-small',
            text: T.notes.agents }));
          return t;
        } };
      case 'instructions':
        return { make: () => {
          const trs = instructionRows(r.instructions);
          const t = { nodes: [tableOrEmpty(T.tables.instructions, [1, 5], trs)], n: trs.length + moreOf(trs) };
          if (r.hookFallback === true) {
            t.nodes.unshift(el('p', { className: 'usage-note-small', text: T.notes.hookFallback }));
          }
          return t;
        } };
      case 'reads':
        return { make: () => table(T.tables.reads, 1, fileRows('reads', r.reads, byOf)) };
      default:
        return { make: () => contextSection(r) };
    }
  }

  // ---------- Kopf, Hinweise, Aufbau ----------

  let headSignature = null;
  function renderHead() {
    const view = formatHead(bars, now());
    const signature = JSON.stringify(view);
    if (signature === headSignature) return;
    headSignature = signature;
    const fact = (label, value, detail) => el('span', { className: 'usage-fact' },
      el('span', { className: 'usage-fact__label', text: label }), ' ', el('b', { className: 'usage-fact__value', text: value }),
      detail ? el('span', { className: 'usage-fact__detail', text: ` (${detail})` }) : null);
    const facts = view.windows.map(w => fact(w.label, w.text, [w.growth, w.reset, w.stamp].filter(Boolean).join(' · ')));
    facts.push(fact(T.format.contextLabel, view.context.text, [view.context.amount, view.context.stamp].filter(Boolean).join(' · ')));
    head.replaceChildren(...facts);
  }

  function renderNote() {
    const text = report === null ? NO_REPORT_TEXT : backfilling ? BACKFILL_TEXT : '';
    setText(note, text);
    setHidden(note, text === '');
  }

  /** Daten eines Abschnitts für den Fingerabdruck. */
  function dataOf(id, r) {
    switch (id) {
      case 'top': return r.top;
      case 'agents': return r.agents;
      case 'instructions': return [r.instructions, r.hookFallback];
      case 'reads': return r.reads;
      default: return [r.context, list(r.instructions).length];
    }
  }

  /** Fingerabdruck je Abschnitt, einmal je update. */
  function computeSigs(r) {
    for (const s of SECTIONS) dataSigs.set(s.id, JSON.stringify(dataOf(s.id, r)));
  }

  const EMPTY = { top: [], agents: [], instructions: [], reads: [], context: { last: null, lastAt: null, skillNames: [], mcpServerNames: [] }, hookFallback: false };

  /** @param {boolean} force true: auch bei Maus oder Menü (Suche, Freigabe); false: der Bericht wartet dann (pending). */
  function renderAll(force) {
    renderHead();
    renderNote();
    const r = report ?? EMPTY;
    setText(footNote, report === null ? '' : T.notes.foot({ factor: formatFactor(report.charsPerToken ?? 2), calibrated: report.calibrated === true }));
    // Unter einer verborgenen Ebene gibt es keinen Zeiger mehr (Strg+Tab, Schließen): pointerleave käme nie.
    if (hovering && root.hidden === true) hovering = false;
    // Die Ruhe-Regel (Zeilen springen nicht unter der Maus) gilt nur für Listen, die schon Zeilen zeigen; die erste Füllung
    // nach dem Öffnen zeichnet immer sofort.
    if (!force && drawn && (hovering || menuHold.held())) {
      pending = true;
      return;
    }
    pending = false;
    const active = doc ? doc.activeElement : null;
    const activeKey = active ? focusKeys.get(active) ?? null : null;
    let lost = false;
    for (const s of SECTIONS) {
      const planned = plan(s.id, r);
      const signature = `${query}\u0000${dataSigs.get(s.id)}`;
      if (signatures.get(s.id) === signature) continue;
      signatures.set(s.id, signature);
      const body = bodies.get(s.id);
      if (active && body.contains(active)) lost = true;
      building = new Map();
      const made = planned.make();
      keysBySection.set(s.id, building);
      building = null;
      countBySection.set(s.id, made.n);
      body.replaceChildren(...made.nodes);
    }
    let shown = 0;
    for (const n of countBySection.values()) shown += n;
    setText(count, query === '' ? '' : T.search.hits({ n: shown }));
    if (lost) {
      let again = null;
      for (const keys of keysBySection.values()) if (activeKey && keys.has(activeKey)) again = keys.get(activeKey);
      (again ?? scroll).focus({ preventScroll: true });
    }
    if (report !== null) {
      drawn = true;
      applyWanted();
    }
  }

  /** Zum gewünschten Abschnitt rollen, sobald die Listen gefüllt sind. */
  function applyWanted() {
    if (wanted === null) return;
    // Der erste Bericht beim Nachlesen ist oft kurz; wächst er, steht der Abschnitt weiter unten. Der Wunsch gilt deshalb, bis
    // der Bericht vollständig ist (backfilling false) – außer der Nutzer hat inzwischen selbst gerollt.
    if (autoTop !== null && scroll.scrollTop !== autoTop) {
      wanted = null;
      autoTop = null;
      return;
    }
    const section = wanted;
    if (section === 'context') scrollWithin(scroll, sections.get('context'), { block: 'start', inline: null });
    else scroll.scrollTop = 0;
    autoTop = scroll.scrollTop;
    if (section === 'top' || !backfilling) {
      wanted = null;
      autoTop = null;
    }
  }

  computeSigs(EMPTY);
  renderAll(true);

  return {
    update(nextReport, nextBackfilling) {
      const finished = report !== null && backfilling && nextBackfilling !== true; // Nachlesen fertig
      report = nextReport && typeof nextReport === 'object' ? nextReport : null;
      backfilling = nextBackfilling === true;
      computeSigs(report ?? EMPTY);
      // Der Bericht, mit dem das Nachlesen endet, zeichnet immer sofort: Der Hinweis „wird nachgelesen …“ verschwindet dann, und
      // die Listen dürfen keinen Teilstand ohne Hinweis zeigen. Danach gilt die Ruhe-Regel wie bisher.
      renderAll(finished);
    },
    /** Nur der Kopf (und die Zeile „Kontext belegt“) folgt den Balken, nie die Listen. */
    setBars(nextBars) {
      bars = nextBars && typeof nextBars === 'object' ? nextBars : null;
      renderHead();
      updateBelegt();
    },
    /** Reiter zu (usage-close): Bericht, Suche und Listen leeren; beim nächsten Öffnen steht „wird nachgelesen …“. */
    reset() {
      report = null;
      backfilling = true;
      hovering = false;
      drawn = false;
      wanted = null;
      autoTop = null;
      search.value = '';
      query = '';
      if (searchTimer !== null) {
        clearTimeout(searchTimer);
        searchTimer = null;
      }
      signatures.clear();
      computeSigs(EMPTY);
      renderAll(true);
    },
    /** Zum Abschnitt rollen; vor dem ersten Bericht (die Abschnitte sind leer) erst nach dem ersten Füllen. */
    showSection(section) {
      wanted = section === 'context' ? 'context' : 'top';
      autoTop = null;
      if (drawn) applyWanted();
    },
    /** Der Abschnitt, den die Ansicht gerade zeigt: „context“, wenn der Kontext-Abschnitt in der oberen Hälfte beginnt (oder darüber), sonst „top“ (für usage-undock und usage-dock). */
    currentSection() {
      const context = sections.get('context');
      if (!context || typeof context.getBoundingClientRect !== 'function') return 'top';
      // Ganz oben ist es der Anfang, auch bei kurzem Inhalt, in dem der Kontext-Abschnitt schon in der oberen Hälfte steht.
      if (!(scroll.scrollTop > 0)) return 'top';
      const height = Number.isFinite(scroll.clientHeight) ? scroll.clientHeight : 0;
      return context.getBoundingClientRect().top - scroll.getBoundingClientRect().top < height / 2 ? 'context' : 'top';
    },
    focus() {
      scroll.focus({ preventScroll: true });
    },
    focusSearch() {
      wanted = null; // wer sucht, wird nicht zurückgerollt
      autoTop = null;
      search.focus();
      if (typeof search.select === 'function') search.select();
    },
  };
}
