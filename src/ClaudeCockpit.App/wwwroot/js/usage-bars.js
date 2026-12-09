// usage-bars.js – Balken „Woche“ und „Kontext“ rechts in der Reiterleiste
// Zweck: createUsageBars(root, { onOpen }) baut in root (div#usage-bars) je Fenster aus der Nachricht usage einen Knopf
//        (Beschriftung, Balken, Wert) und zum Schluss den Knopf „Kontext“; update(bars, now) führt sie nach. Ein Klick auf
//        „Woche“ (und jedes weitere Fenster) ruft onOpen('top'), auf „Kontext“ onOpen('context'); der Reiter „Nutzung“
//        hängt sich dort ein (main.js: views.openUsage).
// Stand: 2026-12-06
import { el, placeInOrder, setAttr, setData, setHidden, setText } from './dom.js';
import { formatBars } from './usage-format.js';
import { usageTexts } from './texts/usage.js';

// Namensräume: Fenster von Claude und der Kontextbalken haben getrennte Schlüssel, ein Fenster namens „context“ kollidiert
// nicht mehr mit dem Kontextbalken. data-bar bleibt der Name (für ein Fenster „context“ mit dem Präfix „window:“).
const CONTEXT_KEY = 'bar:context';
const windowKey = name => `window:${name}`;
const MARKS = { ok: '', warn: '!', high: '!!' };
const COMPACT_CLASS = 'usage-bars--compact';
// Innenabstand rechts der Leiste (--space-1) und Lücke zwischen letztem Reiter und Balken
const BAR_PADDING = 8 + 2;

/**
 * Reichen Reiter und Balken in voller Form nicht in die Leiste, bleiben nur die Zahlen.
 * Fehlt ein Maß (kein Layout), ändert sich nichts.
 * @param {number} tabsWidth rechter Rand des letzten Reiters samt Abstand
 * @param {number} barsFullWidth Breite der Balken in voller Form
 * @param {number} barWidth Breite der Leiste
 */
export function compactNeeded(tabsWidth, barsFullWidth, barWidth) {
  if (![tabsWidth, barsFullWidth, barWidth].every(Number.isFinite)) return false;
  return tabsWidth + barsFullWidth > barWidth;
}

/**
 * @param {HTMLElement} root div#usage-bars
 * @param {{ onOpen?: (target: 'top' | 'context') => void, bar?: HTMLElement, schedule?: (run: () => void) => void }} [options]
 *        bar = die Reiterleiste: mit ihr misst fit() den Platz (ResizeObserver auf die Leiste, MutationObserver auf
 *        Reiter und Texte; kein Takt); schedule bündelt die Messungen (Standard: requestAnimationFrame)
 * @returns {{ update: (bars: object | null, now?: number) => void, fit: () => void }}
 */
export function createUsageBars(root, { onOpen, bar = null, schedule } = {}) {
  /** @type {Map<string, { button: HTMLElement, label: HTMLElement, fill: HTMLElement, mark: HTMLElement, value: HTMLElement, percent: string }>} */
  const records = new Map();

  function build(key, target, bar) {
    const label = el('span', { className: 'usage-bar__label' });
    const fill = el('span', { className: 'usage-bar__fill' });
    const track = el('span', { className: 'usage-bar__track', attrs: { 'aria-hidden': 'true' } }, fill);
    const mark = el('span', { className: 'usage-bar__mark', attrs: { 'aria-hidden': 'true' } });
    const value = el('span', { className: 'usage-bar__value' });
    const button = el('button', {
      className: 'usage-bar',
      attrs: { type: 'button' },
      dataset: { bar, level: 'ok' },
      on: { click: () => { if (typeof onOpen === 'function') onOpen(target); } },
    }, label, track, mark, value);
    const record = { button, label, track, fill, mark, value, percent: '' };
    records.set(key, record);
    return record;
  }

  function show(key, target, label, view, bar) {
    const record = records.get(key) ?? build(key, target, bar);
    setText(record.label, label);
    setText(record.value, view.text);
    setText(record.mark, MARKS[view.level] ?? '');
    setData(record.button, 'level', view.level);
    // Ohne Angabe keine Spur, dafür das Wort im Wert: data-nodata trägt die Gestaltung.
    setHidden(record.track, view.noData === true);
    if (view.noData === true) setData(record.button, 'nodata', 'true');
    else delete record.button.dataset.nodata;
    setAttr(record.button, 'title', view.title);
    setAttr(record.button, 'aria-label', view.ariaLabel);
    const percent = `${Math.max(0, Math.min(100, view.percent ?? 0))}%`;
    if (record.percent !== percent) {
      record.percent = percent;
      record.fill.style.setProperty('--usage-percent', percent);
    }
    return record;
  }

  function update(bars, now = Date.now()) {
    const view = formatBars(bars, now);
    const wanted = new Set();
    const order = [];
    for (const w of view.windows) {
      const key = windowKey(w.name);
      if (wanted.has(key)) continue;
      wanted.add(key);
      order.push(show(key, 'top', w.label, w, w.name === 'context' ? key : w.name).button);
    }
    wanted.add(CONTEXT_KEY);
    order.push(show(CONTEXT_KEY, 'context', usageTexts.format.contextLabel, view.context, 'context').button);
    for (const [key, record] of [...records]) {
      if (wanted.has(key)) continue;
      record.button.remove();
      records.delete(key);
    }
    placeInOrder(root, order);
  }

  // Platz in der Leiste: nur lesen (Maße), dann höchstens eine Klasse schreiben – keine Schleife aus Lesen und Schreiben.
  // Die volle Breite wird nur in der vollen Form gemessen und für die kompakte gemerkt.
  let fullWidth = 0;
  function fit() {
    if (!bar) return;
    const compact = root.classList.contains(COMPACT_CLASS);
    if (Number.isFinite(root.offsetWidth) && root.offsetWidth > 0) {
      // Voll: die Breite neu merken. Kompakt: nur wachsen lassen – ein sichtbares „keine Angabe“ macht die kompakte Form breiter
      // als die gemerkte volle, und die Balken dürften sonst in die Reiter ragen.
      fullWidth = compact ? Math.max(fullWidth, root.offsetWidth) : root.offsetWidth;
    }
    // Der geschlossene Reiter „Nutzung“ (hidden) steht im DOM vor den Balken, belegt aber keinen Platz: überspringen.
    // Ebenso die Pfeile der Leiste: sie haften an den Kanten und belegen keinen Platz der Reiter.
    const skipped = node => node.hidden || (node.classList && typeof node.classList.contains === 'function' && node.classList.contains('view-tabs__arrow'));
    let last = root.previousElementSibling ?? null;
    while (last && skipped(last)) last = last.previousElementSibling ?? null;
    const tabsEnd = last && Number.isFinite(last.offsetLeft) && Number.isFinite(last.offsetWidth) ? last.offsetLeft + last.offsetWidth : 0;
    const need = compactNeeded(tabsEnd + BAR_PADDING, fullWidth, bar.clientWidth);
    if (need !== compact) root.classList.toggle(COMPACT_CLASS, need);
  }

  if (bar) {
    let pending = false;
    const later = schedule ?? (typeof requestAnimationFrame === 'function' ? run => requestAnimationFrame(run) : null);
    const request = () => {
      if (pending || !later) return;
      pending = true;
      later(() => { pending = false; fit(); });
    };
    if (typeof ResizeObserver === 'function') new ResizeObserver(request).observe(bar);
    // Reiter kommen und gehen, Beschriftungen ändern sich, die Balkentexte wechseln (Attribute bleiben unbeobachtet).
    if (typeof MutationObserver === 'function') new MutationObserver(request).observe(bar, { childList: true, subtree: true, characterData: true });
  }

  return { update, fit };
}
