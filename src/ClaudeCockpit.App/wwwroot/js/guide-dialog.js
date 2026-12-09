// guide-dialog.js – Dialog „Anleitung“ (⚙ → „Anleitung …“): reines Modell und DOM
// Zweck: Zeigt alle Hinweise nach Fenstern gruppiert mit Zustand („gesehen am …“ oder „neu“), lässt einzelne Hinweise des
//        aktuellen Fensters erneut zeigen, schaltet die Hinweise ein und aus und setzt alle zurück.
// Stand: 2026-12-05
import { el } from './dom.js';
import { icon } from './icons.js';
import { GUIDE_HINTS, GUIDE_TEXTS, GUIDE_WINDOW_LABELS, hintText, fillText, knownItems } from './guide-hints.js';
import { isSeen } from './guide-plan.js';
import { formatDate } from './format.js';

const WINDOW_ORDER = Object.freeze(['central', 'cockpit', 'agents']);
const LIST_EXCLUDED = 'whatsnew.guide';

/** '2026-12-04' → Datum nach dem Formatprofil der Region (de-DE: '04.12.2026'); alles andere → ''. */
export function formatSeenDate(iso) {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(String(iso));
  if (!m) return '';
  const date = new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3]));
  if (date.getFullYear() !== Number(m[1]) || date.getMonth() !== Number(m[2]) - 1 || date.getDate() !== Number(m[3])) return ''; // format-ok: Rechnung (Prüfung des Datums, kein Format)
  return formatDate(date);
}

function showView(result) {
  if (result === true || result === undefined || result === null) return { enabled: true, reason: null };
  if (result === false) return { enabled: false, reason: '' };
  if (typeof result === 'string') return { enabled: false, reason: GUIDE_TEXTS[result] ?? result };
  const template = GUIDE_TEXTS[result.reason] ?? '';
  return { enabled: false, reason: fillText(template, result) };
}

/**
 * Modell des Dialogs. `state` = Antwort `guide-state` (oder null), `current` = Fenster dieser Seite ('central', 'cockpit',
 * 'agents'), `visible(id)` wie oben. Liefert { enabled, groups: [{ win, label, seen, total, rows: [{ id, title, text, status,
 * show, elsewhere }] }] }.
 */
export function guideDialogModel({ state, enabled, current, visible = () => true }) {
  const usable = state && typeof state === 'object' && state.error !== true ? state : null;
  const order = [current, ...WINDOW_ORDER.filter((w) => w !== current)].filter((w) => WINDOW_ORDER.includes(w));
  const groups = order.map((win) => {
    const hints = GUIDE_HINTS.filter((h) => h.win === win && h.id !== LIST_EXCLUDED);
    const rows = hints.map((h) => {
      const seen = isSeen(usable, h);
      const at = seen ? usable.seen[h.id].at : '';
      return {
        id: h.id,
        title: hintText(h, 'title'),
        text: hintText(h, 'text'),
        status: seen ? { seenAt: formatSeenDate(at) } : 'new',
        show: win === current ? showView(visible(h.id)) : null,
        elsewhere: win === current ? null : fillText(GUIDE_TEXTS.otherWindow, { window: GUIDE_WINDOW_LABELS[win] }),
      };
    });
    return { win, label: GUIDE_WINDOW_LABELS[win], seen: rows.filter((r) => r.status !== 'new').length, total: rows.length, rows };
  });
  return { enabled: enabled === true, groups };
}

const FOCUSABLE = 'button:not([disabled]), [href], input:not([disabled]), [tabindex]:not([tabindex="-1"])';

/**
 * Dialog „Anleitung“. `guide` ist das Objekt aus createGuide (getState, trigger, startSeries, announce, fallbackFocus);
 * `visible(id)` wie bei guideDialogModel; `onResetAll` optional (das Cockpit zeigt dort zusätzlich den Terminal-Hinweis).
 * @returns {{ open(trigger?: Element): void, close(): void, isOpen(): boolean, refresh(): void }}
 */
export function createGuideDialog({ doc, send, guide, win, visible = () => true, onResetAll = null }) {
  let scrim = null;
  let titleNode = null;
  let switchNode = null;
  let bodyNode = null;
  let opener = null;
  let override = null; // Schalter sofort nach dem Klick, bis die Konfiguration nachzieht

  const view = () => {
    const { state, enabled } = guide.getState();
    if (override !== null && override === enabled) override = null;
    return guideDialogModel({ state, enabled: override ?? enabled, current: win, visible });
  };

  function rowNode(row) {
    const state = row.status === 'new'
      ? el('span', { className: 'wb-guide-dialog__new', text: GUIDE_TEXTS.fresh })
      : el('span', { className: 'wb-guide-dialog__state' }, icon('check', { size: 'small' }),
        el('span', { text: fillText(GUIDE_TEXTS.seenOn, { date: row.status.seenAt }) }));
    let side;
    if (row.show) {
      const button = el('button', {
        className: 'wb-guide-btn wb-guide-btn--compact',
        text: GUIDE_TEXTS.show,
        attrs: { type: 'button', 'aria-label': fillText(GUIDE_TEXTS.showOne, { title: row.title }) },
        dataset: { key: row.id },
      });
      if (!row.show.enabled) {
        button.setAttribute('aria-disabled', 'true');
        if (row.show.reason) button.setAttribute('title', row.show.reason);
      }
      button.addEventListener('click', () => {
        if (button.getAttribute('aria-disabled') === 'true') return;
        close();
        guide.trigger(row.id, { force: true });
      });
      side = el('span', { className: 'wb-guide-dialog__side' }, state, button);
    } else {
      side = el('span', { className: 'wb-guide-dialog__side' }, state, el('span', { className: 'wb-guide-dialog__else', text: row.elsewhere }));
    }
    return el('li', { className: 'wb-guide-dialog__item' },
      el('span', { className: 'wb-guide-dialog__t', text: row.title }),
      el('span', { className: 'wb-guide-dialog__x', text: row.text }),
      side);
  }

  function renderBody(model) {
    const nodes = model.groups.map((g) => el('section', { className: 'wb-guide-dialog__group' },
      el('h3', { className: 'wb-guide-dialog__h' },
        el('span', { text: g.label }),
        el('small', { text: fillText(GUIDE_TEXTS.groupCount, { window: '', n: g.seen, m: g.total }).replace(/^\s*·\s*/, '') })),
      el('ul', { className: 'wb-guide-dialog__list' }, ...g.rows.map(rowNode))));
    const keep = doc.activeElement && bodyNode.contains(doc.activeElement) ? doc.activeElement.dataset?.key : null;
    bodyNode.replaceChildren(...nodes);
    if (keep) bodyNode.querySelector(`[data-key="${keep}"]`)?.focus();
  }

  function refresh() {
    if (!scrim) return;
    const model = view();
    switchNode.setAttribute('aria-checked', model.enabled ? 'true' : 'false');
    renderBody(model);
  }

  function close() {
    if (!scrim) return;
    const node = scrim;
    scrim = null;
    node.remove();
    const back = opener && opener.isConnected ? opener : null;
    opener = null;
    if (back) back.focus();
    else if (typeof guide.fallbackFocus === 'function') guide.fallbackFocus();
  }

  function onKey(ev) {
    if (ev.key === 'Escape' && !ev.ctrlKey && !ev.altKey && !ev.metaKey) {
      ev.preventDefault();
      ev.stopPropagation();
      close();
      return;
    }
    if (ev.key !== 'Tab' || ev.ctrlKey || ev.altKey || ev.metaKey) return;
    const items = Array.from(scrim.querySelectorAll(FOCUSABLE)).filter((n) => n.getClientRects().length > 0);
    if (items.length === 0) return;
    const first = items[0];
    const last = items[items.length - 1];
    if (ev.shiftKey && (doc.activeElement === first || doc.activeElement === titleNode)) { ev.preventDefault(); last.focus(); }
    else if (!ev.shiftKey && doc.activeElement === last) { ev.preventDefault(); first.focus(); }
  }

  function open(trigger) {
    if (scrim) return;
    opener = trigger ?? doc.activeElement ?? null;
    titleNode = el('h2', { className: 'wb-guide-dialog__title', attrs: { id: 'wb-guide-dialog-title', tabindex: '-1' } },
      icon('lightbulb', { size: 'head' }), el('span', { text: GUIDE_TEXTS.dialogTitle }));
    switchNode = el('button', {
      className: 'wb-guide-dialog__switch',
      attrs: { type: 'button', role: 'switch', 'aria-checked': 'false' },
    }, el('span', { className: 'wb-guide-dialog__track', attrs: { 'aria-hidden': 'true' } }), el('span', { text: GUIDE_TEXTS.switchLabel }));
    switchNode.addEventListener('click', () => {
      const on = switchNode.getAttribute('aria-checked') !== 'true';
      override = on;
      switchNode.setAttribute('aria-checked', on ? 'true' : 'false');
      send('guide-enabled', { on });
    });
    bodyNode = el('div', { className: 'wb-guide-dialog__body' });
    const reset = el('button', { className: 'wb-guide-btn', attrs: { type: 'button' } }, icon('refresh', { size: 'small' }), el('span', { text: GUIDE_TEXTS.resetAll }));
    reset.addEventListener('click', () => {
      send('guide-reset', { ids: [] });
      if (!view().enabled) send('guide-enabled', { on: true });
      close();
      guide.announce(GUIDE_TEXTS.resetAnnounce);
      guide.startSeries({ force: true, all: true });
      if (onResetAll) onResetAll();
    });
    const done = el('button', { className: 'wb-guide-btn wb-guide-btn--primary', text: GUIDE_TEXTS.close, attrs: { type: 'button' } });
    done.addEventListener('click', close);
    const dialog = el('div', {
      className: 'wb-guide-dialog wb-glass',
      attrs: { role: 'dialog', 'aria-modal': 'true', 'aria-labelledby': 'wb-guide-dialog-title' },
    },
    el('div', { className: 'wb-guide-dialog__top' }, titleNode,
      el('p', { className: 'wb-guide-dialog__lead', text: GUIDE_TEXTS.dialogIntro }), switchNode),
    bodyNode,
    el('div', { className: 'wb-guide-dialog__foot' }, reset, done));
    scrim = el('div', { className: 'wb-guide-scrim' }, dialog);
    scrim.addEventListener('keydown', onKey);
    doc.body.append(scrim);
    refresh();
    send('guide-request', { known: knownItems() }); // frischer Stand je Anzeige; die Antwort ruft refresh() der Seite
    titleNode.focus();
  }

  return { open, close, isOpen: () => scrim !== null, refresh };
}
