// central-artifacts-view.js – Zeichnen des Bereichs „Artefakte“ der Zentrale: Kopf (Chips des Umfangs, Quellen- und Lesezeile,
//                             Leiste), Werkzeugleiste (Sortierung, Schalter „Gelöschte zeigen“), Zeilen der Liste, leere Zustände,
//                             Ordner-Zeile und das Detail
// Zweck: baut aus den reinen Regeln (central-artifacts-format.js) Knoten nach festen Vorlagen; central-artifacts.js verdrahtet sie mit
//        dem festen Gerüst in central.html (#central-panel-artifacts).
// Stand: 2026-12-08

import { dropAttr, el, onPress, scrollWithin, setAttr, setClass, setHidden, setText } from './dom.js';
import { ARTIFACT_DETAIL_TEXTS, ARTIFACT_DIGEST_TEXTS, ARTIFACT_ICONS, ARTIFACTS_TEXTS, artifactRowView, refRowView } from './central-artifacts-format.js';

const icon = (code, cls = 'wb-icon') => el('span', { className: cls, attrs: { 'aria-hidden': 'true' }, text: code });
const signatures = new WeakMap(); // Knoten → zuletzt gezeichneter Inhalt (nur bei Änderung neu bauen)

function changed(node, sig) {
  if (signatures.get(node) === sig) return false;
  signatures.set(node, sig);
  return true;
}

/** Bausteine, die der Bereich „Statistik“ wortgleich mitbenutzt (central-stats-view.js). */
export { icon as artIcon, changed as artChanged };
/** Text mit dem ersten Treffer der Suche als <mark> (ohne Groß-/Kleinschreibung); ohne Treffer nur der Text. */
export function artMarkText(text, needle) {
  const value = typeof text === 'string' ? text : '';
  const at = needle ? value.toLowerCase().indexOf(needle) : -1;
  if (at < 0) return [value];
  return [value.slice(0, at), el('mark', { className: 'wb-match', text: value.slice(at, at + needle.length) }), value.slice(at + needle.length)]
    .filter(part => part !== '');
}

// ---------- Kopf (4.2, 4.5) ----------

function chip(code, text, extra = '', mono = false, title = text) {
  return el('span', { className: `wb-chip${extra}`, attrs: { title } }, code ? icon(code) : null,
    el('span', { className: mono ? 'wb-chip__text wb-mono' : 'wb-chip__text', text }));
}

/** Chips des Umfangs (4.2): „Alle Projekte“, Projekt mit Pfad, „Sitzung „‹Titel›““ mit Projekt, „Nebeneinander, ‹n› Sitzungen“. */
export function drawArtChips(node, scope) {
  const s = scope && typeof scope === 'object' ? scope : { kind: 'all' };
  if (!changed(node, JSON.stringify(s))) return;
  const chips = [];
  const project = () => chip(ARTIFACT_ICONS.folder, s.name ?? '', ' wb-chip--project', false, s.path ? `${s.name ?? ''} – ${s.path}` : s.name ?? '');
  if (s.kind === 'all') chips.push(chip(ARTIFACT_ICONS.all, ARTIFACTS_TEXTS.allProjects));
  else if (s.kind === 'folder') {
    chips.push(project());
    if (s.path) chips.push(chip(null, s.path, ' wb-chip--path', true));
  } else if (s.kind === 'session' || s.kind === 'attached') {
    const id = Array.isArray(s.sessionIds) && s.sessionIds.length > 0 ? s.sessionIds[0] : '';
    const title = s.title ?? (id ? ARTIFACTS_TEXTS.shortSession(id.slice(0, 8)) : ARTIFACTS_TEXTS.unknownSession);
    chips.push(chip(ARTIFACT_ICONS.session, s.title ? ARTIFACTS_TEXTS.sessionChip(title) : title, ' wb-artarea__sesschip'));
    if (s.name) chips.push(project());
  } else if (s.kind === 'side') chips.push(chip(ARTIFACT_ICONS.side, ARTIFACTS_TEXTS.sideChip(s.count)));
  else chips.push(chip(ARTIFACT_ICONS.folder, ARTIFACTS_TEXTS.unknownFolder));
  node.replaceChildren(...chips);
}

/** Quellenzeile (4.5; kein Live-Bereich). */
export function drawArtSource(node, text) {
  setText(node, text);
}

/**
 * Lesezeile mit Balken (4.5): ohne Lesestand verborgen; der Balken rückt ohne Übergang vor. Verborgen behält sie keinen alten Stand –
 * Text, aria-valuenow und Füllung leer.
 */
export function drawArtReading(parts, view) {
  if (!parts || !parts.box) return;
  setHidden(parts.box, !view);
  if (!view) {
    setText(parts.text, '');
    if (parts.bar && parts.bar.getAttribute('aria-valuenow') !== null) dropAttr(parts.bar, 'aria-valuenow');
    if (parts.fill && parts.fill.style.getPropertyValue('--wb-pct') !== '') parts.fill.style.removeProperty('--wb-pct');
    return;
  }
  setText(parts.text, view.text);
  setAttr(parts.bar, 'aria-valuenow', String(view.percent));
  if (parts.fill && parts.fill.style.getPropertyValue('--wb-pct') !== `${view.percent}%`) parts.fill.style.setProperty('--wb-pct', `${view.percent}%`);
}

/** Leiste „Verzeichnis nicht lesbar“ (4.5): deckend, role="status", nicht ausblendbar, nur bei Änderung gebaut. */
export function drawArtBars(node, failed) {
  if (!changed(node, failed ? 'failed' : '')) return;
  if (!failed) {
    node.replaceChildren();
    return;
  }
  node.replaceChildren(el('div', { className: 'wb-artarea__notice', attrs: { role: 'status' } }, icon(ARTIFACT_ICONS.warn),
    el('div', { className: 'wb-artarea__notice-body' },
      el('b', { className: 'wb-artarea__notice-title', text: ARTIFACTS_TEXTS.barTitle }), ' ',
      el('span', { className: 'wb-artarea__notice-text', text: ARTIFACTS_TEXTS.barText }))));
}

// ---------- Werkzeugleiste (4.6) ----------

/** Sortierung (radiogroup): gewählt mit rollendem tabindex. */
export function drawArtSort(group, sort) {
  for (const button of Array.from(group.children ?? [])) {
    if (!button.dataset || typeof button.dataset.sort !== 'string') continue;
    const on = button.dataset.sort === sort;
    setAttr(button, 'aria-checked', on ? 'true' : 'false');
    setAttr(button, 'tabindex', on ? '0' : '-1');
  }
}

/** Schalter „Gelöschte zeigen ‹n›“: nur mit gelöschten im Umfang; Name „Gelöschte zeigen, ‹n›“. */
export function drawArtDeleted(button, count, on) {
  if (!button) return;
  const n = Number.isInteger(count) ? count : 0;
  setHidden(button, n === 0);
  setAttr(button, 'aria-checked', on ? 'true' : 'false');
  setAttr(button, 'aria-label', ARTIFACTS_TEXTS.deletedSwitchName(n));
  const number = Array.from(button.children ?? []).find(c => c.className === 'wb-artarea__n') ?? null;
  if (number) setText(number, n > 0 ? String(n) : '');
}

// ---------- Leere Zustände, Ordner-Zeile (4.2, 4.12) ----------

/** Textknopf eines leeren Zustands. */
function actionButton(action, onAction) {
  const button = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: action.id }, text: action.label });
  onPress(button, () => onAction(action.id));
  return button;
}

/** Leerer Zustand in der Liste (4.12): Satz fett, Text, Textknopf; Suche und Zeitraum ohne Treffer als role="status". */
export function drawArtListEmpty(node, view, { onAction = () => {} } = {}) {
  setHidden(node, !view);
  if (!changed(node, JSON.stringify(view))) return;
  if (view && view.status) setAttr(node, 'role', 'status');
  else dropAttr(node, 'role');
  if (!view) {
    node.replaceChildren();
    return;
  }
  node.replaceChildren(...[el('b', { className: 'wb-artarea__empty-title', text: view.title }),
    view.text ? el('span', { className: 'wb-artarea__empty-text', text: view.text }) : null,
    view.action ? actionButton(view.action, onAction) : null].filter(Boolean));
}

/** Leerer Zustand über die ganze Breite (4.12; Muster C 6.8): „Noch keine Artefakte“, „Keine Sitzungskennung“. */
export function drawArtWide(node, view, { onAction = () => {} } = {}) {
  if (!changed(node, JSON.stringify(view))) return;
  if (!view) {
    node.replaceChildren();
    return;
  }
  node.replaceChildren(el('div', { className: 'wb-empty wb-artarea__widebox' }, icon(view.icon, 'wb-icon wb-icon--large'),
    el('h2', { className: 'wb-empty__title', text: view.title }),
    el('p', { className: 'wb-empty__text', text: view.text }),
    view.action ? el('div', { className: 'wb-actions' }, actionButton(view.action, onAction)) : null));
}

/** Ordner-Zeile der Sitzung bzw. des Nebeneinanders und Unterordner-Zeile des Projekts (4.2): Satz und Textknopf. */
export function drawArtSub(parts, sub) {
  if (!parts || !parts.box) return;
  setHidden(parts.box, !sub);
  if (!sub) return;
  setText(parts.text, sub.text);
  if (parts.act) {
    if (parts.act.dataset.act !== sub.act) parts.act.dataset.act = sub.act;
    setText(parts.act, sub.act === 'whole-project' ? ARTIFACTS_TEXTS.wholeProject : ARTIFACTS_TEXTS.allProjectsShow);
  }
}

// ---------- Detail ----------

/** Status neben „Link kopieren“: sagt nur „Kopiert“ an. */
const COPY_STATUS_ID = 'central-artifacts-copy-status';
/** Rückfall für den sichtbaren Fokusring nach Eingabe und Doppelklick. */
const NUDGE = 'wb-artd__nudged';
/** Luft zum Rand beim Rollen: der Ring (2 px, 2 px Abstand) bleibt ganz zu sehen (gemessen im Prüfstand: ohne Luft fehlte er oben). */
const RING_ROOM = 8;
const nudgeWatched = new WeakSet(); // Knöpfe, an denen der Rückfall schon auf focusout hört

const hasNudge = node => !!node && typeof node.className === 'string' && node.className.split(' ').includes(NUDGE);

function dropNudge(node) {
  if (hasNudge(node)) node.className = node.className.split(' ').filter(c => c !== NUDGE).join(' ');
}

/**
 * Fokus sichtbar auf einen Knopf des Details: focus({ focusVisible }) – Chromium setzt :focus-visible nach
 * einem Fokus aus einem Skript sonst nur, wenn das vorige Element ihn hatte (nach einem Doppelklick nicht) –, dazu die Klasse
 * wb-artd__nudged als Rückfall (ob die WebView2-Laufzeit die Option kennt, ist eine Annahme); sie fällt mit dem Fokus weg. Danach
 * rollt scroller (das Detail) den Knopf samt Ring ins Bild (scrollWithin, nearest, 8 px Luft; nie scrollIntoView).
 */
export function focusArtVisible(button, scroller = null) {
  if (!button) return false;
  button.focus({ preventScroll: true, focusVisible: true });
  const doc = button.ownerDocument ?? globalThis.document;
  if (doc && doc.activeElement === button && !hasNudge(button)) button.className = `${button.className} ${NUDGE}`;
  if (!nudgeWatched.has(button)) {
    nudgeWatched.add(button);
    button.addEventListener('focusout', () => dropNudge(button));
  }
  if (scroller) scrollWithin(scroller, button, { block: 'nearest', inline: null, margin: RING_ROOM });
  return true;
}

/** Knopf gesperrt (C 6.6): fokussierbar, Grund als title und aria-description; frei mit optionalem Tooltip. */
function lockButton(button, reason, title) {
  if (reason) {
    setAttr(button, 'aria-disabled', 'true');
    setAttr(button, 'title', reason);
    setAttr(button, 'aria-description', reason);
    return;
  }
  dropAttr(button, 'aria-disabled');
  dropAttr(button, 'aria-description');
  if (title) setAttr(button, 'title', title);
  else dropAttr(button, 'title');
}

/**
 * „Kopiert“ (C 6.6, 4.8): Haken und Wort am Knopf „Link kopieren“, data-copied für den Rauchtest. Der Knopf bleibt derselbe (kein
 * Neubau); sein Name ist für 2 s „Kopiert“. Die Breite hält der Platzhalter.
 */
function markCopied(button, on) {
  if (!button) return;
  const glyph = Array.from(button.children ?? []).find(c => c.className === 'wb-icon') ?? null;
  const label = button.querySelector('.wb-btn__label');
  if (glyph) setText(glyph, on ? ARTIFACT_ICONS.check : ARTIFACT_ICONS.copy);
  if (label) setText(label, on ? ARTIFACT_DETAIL_TEXTS.copied : ARTIFACT_DETAIL_TEXTS.copy);
  if (on && button.dataset.copied !== 'true') button.dataset.copied = 'true';
  else if (!on && button.dataset.copied !== undefined) delete button.dataset.copied;
}

/**
 * „Kopiert“ am Knopf „Link kopieren“ des gezeichneten Details setzen bzw. zurücknehmen (ohne Neubau); der Status daneben sagt nur
 * „Kopiert“ an und wird danach leer.
 */
export function drawArtCopied(node, on) {
  markCopied(node ? node.querySelector('button[data-act="copy"]') : null, on === true);
  const status = node ? node.querySelector(`[id="${COPY_STATUS_ID}"]`) : null;
  if (status) setText(status, on === true ? ARTIFACT_DETAIL_TEXTS.copied : '');
}

/** Wort eines Knopfs; „Link kopieren“ mit Platzhalter des längeren Worts in derselben Rasterzelle. */
function buttonLabel(b) {
  const label = el('span', { className: 'wb-btn__label', text: b.label });
  if (b.act !== 'copy') return label;
  return el('span', { className: 'wb-btn__swap' }, label, el('span', { className: 'wb-btn__sizer', attrs: { 'aria-hidden': 'true' }, text: ARTIFACT_DETAIL_TEXTS.copy }));
}

function detailButtons(actions, hooks) {
  const made = actions.buttons.map(b => {
    const button = el('button', { className: b.primary ? 'wb-btn wb-btn--primary' : 'wb-btn', attrs: { type: 'button' }, dataset: { act: b.act } },
      icon(b.icon), buttonLabel(b));
    lockButton(button, b.reason, b.title);
    onPress(button, ev => {
      if (button.getAttribute('aria-disabled') === 'true') return;
      hooks.onAct(b.act, {}, button, ev);
    });
    return button;
  });
  // Ansage „Kopiert“ neben dem Knopf, nicht darin.
  const status = el('span', { className: 'visually-hidden', attrs: { id: COPY_STATUS_ID, role: 'status' } });
  return el('div', { className: 'wb-actions wb-artd__actions' }, ...made, status);
}

/**
 * Teile des Links mit <wbr> dazwischen. Jeder Teil ist ein eigener Block in der Zeile (.wb-artd__lpart, inline-block): er
 * bricht nur, wenn er allein nicht in die Zeile passt – sonst bräche die Kennung (UUID) an ihren Bindestrichen (gemessen im Prüfstand).
 */
function withBreaks(parts) {
  const out = [];
  parts.forEach((part, i) => {
    if (i > 0) out.push(el('wbr', {}));
    out.push(el('span', { className: 'wb-artd__lpart', text: part }));
  });
  return out;
}

function detailFacts(facts) {
  const items = [];
  for (const f of facts) {
    items.push(el('dt', { text: f.label }));
    const cls = [f.mono ? 'wb-mono wb-artd__link' : '', f.muted ? 'wb-muted' : ''].filter(Boolean).join(' ');
    const value = Array.isArray(f.parts) && f.parts.length > 1 ? el('span', { className: cls || undefined }, ...withBreaks(f.parts))
      : el('span', { className: cls || undefined, text: f.value });
    items.push(el('dd', {}, value, f.note ? el('span', { className: 'wb-artd__first', text: f.note }) : null));
  }
  return el('dl', { className: 'wb-facts wb-artd__facts' }, ...items);
}

const COLUMNS = ['time', 'bez', 'sess', 'proj', 'who', 'ver'];

/** Tabelle der Bezüge (4.8, C 6.16): Rollen ausdrücklich (das schmale Detail stellt die Zeilen als Raster dar), Sitzung als Textknopf. */
function detailTable(t, multiProject, hooks) {
  const cols = COLUMNS.filter(c => c !== 'proj' || multiProject);
  const words = ARTIFACT_DETAIL_TEXTS.columns;
  const tbody = el('tbody', { attrs: { role: 'rowgroup' } }, ...t.rows.map(r => {
    let sess;
    if (r.session.known) {
      sess = el('button', { className: 'wb-link', attrs: { type: 'button', title: r.session.title }, dataset: { act: 'ref-session', ref: String(r.index) },
        text: r.session.text });
      onPress(sess, ev => hooks.onAct('ref-session', { ref: r.index, session: r.session.id }, sess, ev));
    } else {
      // Der Grund steht im Tooltip und – für Bildschirmleser, die title an einem span nicht verlässlich lesen – unsichtbar dahinter.
      sess = [el('span', { className: 'wb-arttable__nosess', attrs: { title: r.session.title }, text: r.session.text }),
        el('span', { className: 'visually-hidden', text: ARTIFACT_DETAIL_TEXTS.sessionUnknownAside })];
    }
    const cell = (col, attrs, ...children) => el('td', { className: `wb-arttable__${col}`, attrs: { role: 'cell', ...attrs } }, ...children);
    const sessCells = Array.isArray(sess) ? sess : [sess];
    return el('tr', { attrs: r.current ? { role: 'row', 'aria-current': 'true' } : { role: 'row' }, dataset: { ref: String(r.index) } },
      cell('time', {}, el('span', { className: 'wb-time', text: r.when })),
      cell('bez', {}, el('span', { className: 'wb-cellst' }, icon(r.icon), el('span', { className: 'wb-arttable__bw', text: r.change }))),
      cell('sess', {}, ...sessCells),
      // Projekt mit dem Ordnersymbol wie in Liste und Chips, voller Name im Tooltip.
      multiProject ? cell('proj', { title: r.project ?? '' }, icon(ARTIFACT_ICONS.folder), r.project ?? '') : null,
      cell('who', {}, r.who || null),
      cell('ver', {}, r.version ? r.version : el('span', { className: 'wb-muted', text: ARTIFACT_DETAIL_TEXTS.none })));
  }));
  const table = el('table', { className: multiProject ? 'wb-table wb-arttable wb-arttable--proj' : 'wb-table wb-arttable', attrs: { role: 'table' } },
    el('caption', { className: 'visually-hidden', text: t.caption }),
    el('colgroup', {}, ...cols.map(c => el('col', { className: `wb-arttable__c-${c}` }))),
    el('thead', { attrs: { role: 'rowgroup' } }, el('tr', { attrs: { role: 'row' } }, ...cols.map(c => el('th', { className: `wb-arttable__${c}`,
      attrs: { scope: 'col', role: 'columnheader' }, text: words[c] })))),
    tbody);
  const parts = [];
  if (t.title) parts.push(el('h4', { className: 'wb-artd__sub', text: t.title }));
  parts.push(el('div', { className: 'wb-tablewrap wb-artd__tablewrap' }, table));
  if (t.more) {
    const more = el('button', { className: 'wb-btn wb-btn--subtle wb-tmore', attrs: { type: 'button' }, dataset: { act: 'all-refs', table: t.kind } },
      el('span', { className: 'wb-btn__label', text: t.more.label }));
    onPress(more, ev => hooks.onAct('all-refs', { table: t.kind }, more, ev));
    parts.push(more);
  }
  return parts;
}

/**
 * Wo lag der Fokus im Detail? (Knopf mit data-act und data-ref bzw. data-table, dazu der Rückfall des sichtbaren Rings) – nach einem
 * Neubau dorthin zurück.
 */
function focusSpot(node, doc) {
  const active = doc ? doc.activeElement : null;
  if (!active || active === node || !node.contains(active)) return active === node ? { self: true } : null;
  const d = active.dataset ?? {};
  return { act: d.act ?? null, ref: d.ref ?? null, table: d.table ?? null, nudged: hasNudge(active) };
}

function refocus(node, spot) {
  if (!spot) return;
  if (spot.self) {
    node.focus({ preventScroll: true });
    return;
  }
  const match = spot.act ? Array.from(node.querySelectorAll('button')).find(b => b.dataset && b.dataset.act === spot.act
    && (spot.ref === null || b.dataset.ref === spot.ref) && (spot.table === null || b.dataset.table === spot.table)) ?? null : null;
  if (match && spot.nudged) focusArtVisible(match); // der sichtbare Ring bleibt, ohne zu rollen
  else (match ?? node).focus({ preventScroll: true }); // nie ins Nichts
}

/**
 * Detail (4.8, 4.9): model = null (lädt: leer) | { view: null } (nichts gewählt) | { view } aus artifactDetailView. hooks.onAct(act,
 * data, button, ev) für browser, copy, to-session, ref-session ({ ref, session }) und all-refs ({ table }); hooks.copied() → true,
 * solange „Kopiert“ steht. Gebaut wird nur bei geändertem Inhalt; lag der Fokus darin, geht er an denselben Knopf zurück (sonst ans
 * Detail). → true, wenn neu gebaut.
 */
export function drawArtDetail(node, model, hooks = {}) {
  const h = { onAct: typeof hooks.onAct === 'function' ? hooks.onAct : () => {}, copied: typeof hooks.copied === 'function' ? hooks.copied : () => false };
  const view = model && model.view ? model.view : null;
  const sig = model === null ? 'loading' : !view ? 'none' : JSON.stringify(view);
  if (!changed(node, sig)) return false;
  const doc = node.ownerDocument ?? globalThis.document;
  const spot = focusSpot(node, doc);
  if (model === null) {
    node.replaceChildren();
    refocus(node, spot);
    return true;
  }
  if (!view) {
    node.replaceChildren(el('div', { className: 'wb-empty wb-artarea__nothing' }, icon(ARTIFACT_ICONS.area, 'wb-icon wb-icon--large'),
      el('h2', { className: 'wb-empty__title', text: ARTIFACTS_TEXTS.nothingTitle }),
      el('p', { className: 'wb-empty__text', text: ARTIFACTS_TEXTS.nothingText })));
    refocus(node, spot);
    return true;
  }
  // Muster der Detailseite (C 6.6, .wb-d… aus central.css): Feld 40 × 40 mit dem Symbol der Art, Titel höchstens drei Zeilen, Chips.
  const chips = el('div', { className: 'wb-chips' }, ...view.chips.map(c => el('span', {
    className: c.state ? 'wb-chip wb-chip--state wb-artd__chipgone' : 'wb-chip', attrs: { title: c.title } },
  c.icon ? icon(c.icon) : null, el('span', { className: 'wb-chip__text', text: c.text }))));
  const parts = [
    el('div', { className: 'wb-d__head' },
      el('span', { className: view.deleted ? 'wb-d__badge wb-artarea__dgone' : 'wb-d__badge wb-d__badge--neutral', attrs: { 'aria-hidden': 'true' } }, icon(view.icon)),
      el('div', { className: 'wb-d__heading' }, el('h2', { className: 'wb-d__title', attrs: { title: view.name }, text: view.name }), chips)),
  ];
  if (view.callout) {
    parts.push(el('div', { className: 'wb-callout wb-artd__gonebox' }, icon(view.callout.icon),
      el('div', { className: 'wb-callout__body' }, el('b', { className: 'wb-callout__title', text: view.callout.title }),
        el('p', { className: 'wb-callout__text', text: view.callout.text }))));
  }
  parts.push(detailButtons(view.actions, h));
  parts.push(detailFacts(view.facts));
  parts.push(el('h3', { className: 'wb-h2 wb-artd__h3', text: view.refsTitle }));
  for (const t of view.tables) parts.push(...detailTable(t, view.multiProject, h));
  if (view.note) parts.push(el('p', { className: 'wb-hint wb-artd__note', text: view.note }));
  node.replaceChildren(el('section', { className: 'wb-d wb-artarea__d wb-artd', attrs: { role: 'region', 'aria-label': view.label } }, ...parts));
  if (h.copied()) markCopied(node.querySelector('button[data-act="copy"]'), true);
  refocus(node, spot);
  return true;
}

// ---------- Zeilen (4.7, 10) ----------

/**
 * Zeilen der Liste (Vertrag im Kopf). Der Aufrufer setzt data-key, tabindex und aria-selected.
 */
export function createArtifactRows({ onToggle = () => {} } = {}) {
  function createArtifact(row) {
    const twisty = el('span', { className: 'wb-artrow__twisty', attrs: { 'aria-hidden': 'true' } }, el('span', { className: 'wb-icon' }));
    const parts = {
      twisty,
      kicon: el('span', { className: 'wb-icon wb-artrow__kicon', attrs: { 'aria-hidden': 'true' } }),
      name: el('span', { className: 'wb-artrow__name' }),
      mark: el('span', { className: 'wb-artmark', attrs: { 'aria-hidden': 'true' }, text: ARTIFACTS_TEXTS.deletedMark }),
      pre: el('span', { className: 'wb-artrow__pre' }),
      at: el('span', { className: 'wb-artrow__at' }),
      kind: el('span', { className: 'wb-artrow__kind' }),
      sepCh: el('span', { className: 'wb-artrow__sep', text: '·' }),
      ch: el('span', { className: 'wb-artrow__ch' }),
      sepProj: el('span', { className: 'wb-artrow__sep', text: '·' }),
      sepSess: el('span', { className: 'wb-artrow__sep wb-artrow__sep--sess', text: '·' }), // unter 440 px Listenbreite mit der Sitzung weg
      projName: el('span', { className: 'wb-artrow__projname' }),
      sess: el('span', { className: 'wb-artrow__sess' }),
      n: el('span', { className: 'wb-artrow__n' }),
    };
    parts.proj = el('span', { className: 'wb-artrow__proj' }, icon(ARTIFACT_ICONS.folder), parts.projName);
    parts.time = el('span', { className: 'wb-artrow__time' }, parts.pre, parts.at);
    const li = el('li', { className: 'wb-artrow wb-artrow--a', attrs: { role: 'treeitem', 'aria-level': '1', 'aria-selected': 'false', tabindex: '-1' } },
      el('span', { className: 'wb-artrow__l1' }, twisty, parts.kicon, parts.name, parts.mark,
        parts.time),
      el('span', { className: 'wb-artrow__l2', attrs: { 'aria-hidden': 'true' } }, parts.kind, parts.sepCh, parts.ch, parts.sepProj, parts.proj,
        parts.sepSess, parts.sess, parts.n));
    const entry = { li, kind: 'a', parts, row, nameSig: null };
    // Pfeil klappt nur: eigener Klick, der Klick der Liste (wählen) kommt nicht an.
    // Ohne Pfeil (ein Bezug) ist der Platz Teil der Zeile: der Klick erreicht die Liste und wählt.
    twisty.addEventListener('click', ev => {
      if (entry.row.expanded === null) return;
      ev.stopPropagation();
      onToggle(entry.row.item.entry.key);
    });
    return entry;
  }

  function createRef(row) {
    const parts = {
      bicon: el('span', { className: 'wb-icon wb-artrow__bicon', attrs: { 'aria-hidden': 'true' } }),
      when: el('span', { className: 'wb-artrow__when' }),
      bw: el('span', { className: 'wb-artrow__bw' }),
      bs: el('span', { className: 'wb-artrow__bs' }),
      bpName: el('span', { className: 'wb-artrow__bpname' }),
      who: el('span', { className: 'wb-artrow__who' }),
      ver: el('span', { className: 'wb-artrow__ver' }),
    };
    parts.bp = el('span', { className: 'wb-artrow__bp' }, icon(ARTIFACT_ICONS.folder), parts.bpName);
    const li = el('li', { className: 'wb-artrow wb-artrow--b', attrs: { role: 'treeitem', 'aria-level': '2', 'aria-selected': 'false', tabindex: '-1' } },
      parts.bicon, parts.when, parts.bw, parts.bs, parts.bp, parts.who, parts.ver);
    return { li, kind: 'b', parts, row };
  }

  function createMore(row) {
    const parts = { icon: el('span', { className: 'wb-icon', attrs: { 'aria-hidden': 'true' } }), label: el('span', { className: 'wb-artrow__more' }) };
    const li = el('li', { className: row.kind === 'x' ? 'wb-artrow wb-artrow--m wb-artrow--x' : 'wb-artrow wb-artrow--m',
      attrs: { role: 'treeitem', 'aria-level': row.kind === 'x' ? '1' : '2', tabindex: '-1' } }, parts.icon, parts.label);
    return { li, kind: row.kind, parts, row };
  }

  function place(li, row) {
    setAttr(li, 'aria-posinset', String(row.pos));
    setAttr(li, 'aria-setsize', String(row.size));
  }

  function updateArtifact(entry, row, ctx) {
    const { li, parts } = entry;
    const v = artifactRowView(row.item, ctx);
    setClass(li, v.deleted ? 'wb-artrow wb-artrow--a wb-artrow--gone' : 'wb-artrow wb-artrow--a');
    setText(parts.twisty.firstChild, row.expanded === null ? '' : row.expanded ? ARTIFACT_ICONS.expanded : ARTIFACT_ICONS.collapsed);
    if (row.expanded === null) dropAttr(li, 'aria-expanded');
    else setAttr(li, 'aria-expanded', String(row.expanded));
    setText(parts.kicon, v.icon);
    const nameSig = `${v.name}\u0000${ctx.needle}`;
    if (entry.nameSig !== nameSig) {
      entry.nameSig = nameSig;
      parts.name.replaceChildren(...artMarkText(v.name, ctx.needle));
    }
    setHidden(parts.mark, !v.deleted);
    setText(parts.pre, v.time.prefix ?? '');
    setHidden(parts.pre, !v.time.prefix);
    setText(parts.at, v.time.text);
    if (v.time.title) setAttr(parts.time, 'title', v.time.title); // „zuerst“: frühester bekannter Bezug
    else dropAttr(parts.time, 'title');
    setText(parts.kind, v.kind ?? '');
    setHidden(parts.kind, !v.kind);
    setHidden(parts.sepCh, !v.kind);
    setText(parts.ch, v.change);
    setHidden(parts.proj, v.project === null);
    setHidden(parts.sepProj, v.project === null);
    setText(parts.projName, v.project ?? '');
    if (v.project !== null) setAttr(parts.proj, 'title', v.project); // voller Name im Tooltip
    else dropAttr(parts.proj, 'title');
    // Im Umfang „Sitzung“ nennt der Kopf die Sitzung; die Zeile lässt sie weg.
    setHidden(parts.sess, v.session === null);
    setHidden(parts.sepSess, v.session === null);
    setText(parts.sess, v.session === null ? '' : v.quoted ? ARTIFACTS_TEXTS.sessionQuoted(v.session) : v.session);
    if (v.session !== null) setAttr(parts.sess, 'title', v.session);
    else dropAttr(parts.sess, 'title');
    setHidden(parts.n, v.refs < 2);
    setText(parts.n, v.refs >= 2 ? ARTIFACTS_TEXTS.refs(v.refs) : '');
    setAttr(li, 'aria-label', v.label);
    setAttr(li, 'title', v.title);
    place(li, row);
  }

  function updateRef(entry, row, ctx) {
    const { li, parts } = entry;
    const v = refRowView(row.ref, row.entry, ctx);
    setText(parts.bicon, v.icon);
    setText(parts.when, v.when);
    setText(parts.bw, v.change);
    setHidden(parts.bs, v.session === null);
    setText(parts.bs, v.session ?? '');
    if (v.session !== null) setAttr(parts.bs, 'title', v.session);
    else dropAttr(parts.bs, 'title');
    setHidden(parts.bp, v.project === null);
    setText(parts.bpName, v.project ?? '');
    if (v.project !== null) setAttr(parts.bp, 'title', v.project);
    else dropAttr(parts.bp, 'title');
    setText(parts.who, v.who);
    setHidden(parts.ver, v.version === '');
    setText(parts.ver, v.version);
    setAttr(li, 'aria-label', v.label);
    place(li, row);
  }

  function updateMore(entry, row) {
    const text = row.kind === 'x' ? ARTIFACTS_TEXTS.moreArtifacts(row.n) : row.n > 0 ? ARTIFACTS_TEXTS.moreRefs(row.n) : ARTIFACTS_TEXTS.fewerRefs;
    setText(entry.parts.icon, row.kind === 'm' && row.n === 0 ? '' : ARTIFACT_ICONS.more);
    setText(entry.parts.label, text);
    setAttr(entry.li, 'aria-label', text);
    place(entry.li, row);
  }

  return {
    create(row) {
      return row.kind === 'a' ? createArtifact(row) : row.kind === 'b' ? createRef(row) : createMore(row);
    },
    update(entry, row, ctx) {
      entry.row = row;
      if (row.kind === 'a') updateArtifact(entry, row, ctx);
      else if (row.kind === 'b') updateRef(entry, row, ctx);
      else updateMore(entry, row);
    },
  };
}

// ---------- Kurzform „Artefakte“ der Detailseite ----------

/**
 * Baustein der Kurzform für central-detail.js (Muster createSideCards: fire und fill kommen von der Detailseite, damit Fokus und Aktionen
 * dort bleiben). → part(digest, heading) → { node, update(digest) }; digest aus artifactsDigest oder null (kein Abschnitt, der Platz bleibt).
 * Überschrift h2#central-h-artifacts, Karte ul.wb-artdigest mit höchstens drei Zeilen (Symbol der Art, Titel als Textknopf [data-act=
 * artifact-show][data-key], rechts „‹Bezugswort› ‹Zeit›“), darunter „Alle ‹n› Artefakte zeigen“ bzw. „Im Bereich „Artefakte“ zeigen“
 * [data-act=artifacts-all]. Neu gebaut nur bei geändertem Inhalt; Titel aus Claudes Daten nur als Text.
 */
export function createArtDigestPart({ fire, fill }) {
  return (initial, heading) => {
    const node = el('div', { className: 'wb-slot wb-slot--artifacts' });
    let sig;
    const update = digest => {
      const value = digest && Array.isArray(digest.rows) && digest.rows.length > 0 ? digest : null;
      const next = JSON.stringify(value);
      if (next === sig) return;
      sig = next;
      if (!value) {
        fill(node, []);
        return;
      }
      const rows = value.rows.map((row, i) => {
        // Der Titel nennt Bezug und Zeit; die id hängt an der Stelle, nie an Claudes Daten.
        const metaId = `central-artdigest-meta-${i}`;
        const title = el('button', { className: 'wb-linkbtn wb-artdigest__title', attrs: { type: 'button', title: row.name, 'aria-describedby': metaId },
          dataset: { act: 'artifact-show', key: row.key }, text: row.name });
        fire(() => ({ act: 'artifact-show', key: row.key, reason: null }), title);
        return el('li', { className: 'wb-artdigest__row' }, icon(row.icon, 'wb-icon wb-artdigest__icon'), title,
          el('span', { className: 'wb-artdigest__meta', attrs: { id: metaId }, text: row.meta }));
      });
      // „Alle ‹n› …“ nur, wenn die Karte nicht alle zeigt; sonst „Im Bereich „Artefakte“ zeigen“.
      const all = el('button', { className: 'wb-linkbtn', attrs: { type: 'button' }, dataset: { act: 'artifacts-all' },
        text: value.total > value.rows.length ? ARTIFACT_DIGEST_TEXTS.showAll(value.total) : ARTIFACT_DIGEST_TEXTS.showOne });
      fire(() => ({ act: 'artifacts-all', reason: null }), all);
      fill(node, [
        el('h2', { className: 'wb-h2', attrs: { id: 'central-h-artifacts' } }, el('span', { className: 'wb-h2__text', text: heading })),
        el('ul', { className: 'wb-artdigest', attrs: { 'aria-labelledby': 'central-h-artifacts' } }, ...rows),
        el('p', { className: 'wb-artdigest__foot' }, all),
      ]);
    };
    update(initial);
    return { node, update };
  };
}
