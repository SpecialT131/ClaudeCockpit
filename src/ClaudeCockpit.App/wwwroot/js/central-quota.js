// central-quota.js – Kontingent und Nachlesen im Fuß des Bands der Zentrale
// Zweck: bereitet das Kontingent (Fenster, Stufen, Rücksetzzeit, Stand) und die Zeile „liest nach …“ als Daten auf. Ohne DOM;
//        die Uhr kommt als nowMs vom Aufrufer, die Ortszeit aus der Umgebung (Date). central-page.js reicht quotaView und
//        readingView unverändert weiter (export … from), resetText ist neu sichtbar (vorher nur innen).
// Stand: 2026-12-08

import { formatBars, toMs } from './usage-format.js';
import { formatDayMonth, formatTime, weekdayLong, weekdayShort } from './format.js';
import { centralTexts } from './texts/central.js';
import { centralFilesTexts } from './texts/central-files.js';

const DAY_MS = 24 * 60 * 60 * 1000;
const hhmm = formatTime;

// ---------- Kontingent und Nachlesen ----------

export function resetText(iso, nowMs) {
  const ms = toMs(iso);
  if (ms === null || !Number.isFinite(nowMs)) return '';
  const d = new Date(ms);
  const n = new Date(nowMs);
  const sameDay = d.getFullYear() === n.getFullYear() && d.getMonth() === n.getMonth() && d.getDate() === n.getDate(); // format-ok: Rechnung
  if (sameDay) return centralTexts.quota.resetToday({ time: hhmm(d) });
  if (ms - nowMs < 7 * DAY_MS && ms > nowMs) return centralTexts.quota.resetDay({ day: weekdayLong(d), time: hhmm(d) });
  return centralTexts.quota.resetDate({ date: formatDayMonth(d), time: hhmm(d) });
}

/** Kontingent im Fuß des Bands. */
export function quotaView(quota, nowMs) {
  if (!quota || typeof quota !== 'object' || !Array.isArray(quota.windows)) {
    return { empty: true, summary: centralTexts.quota.unknown, rows: [], stamp: '' };
  }
  const raw = quota.windows.filter(w => w && typeof w === 'object');
  const bars = formatBars({ windows: raw }, nowMs).windows;
  const rows = bars.map(b => {
    const source = raw.find(w => String(w.name ?? 'seven_day') === b.name) ?? {};
    return {
      name: b.name, label: b.label, percent: b.percent, level: b.level, text: b.text,
      ariaLabel: `${b.label}${centralTexts.quota.levels[b.level] ?? ''}`, reset: resetText(source.resetsAt, nowMs),
    };
  });
  const at = toMs(quota.at);
  const stamp = quota.live === false && at !== null ? centralTexts.quota.stamp({ day: weekdayShort(new Date(at)), time: hhmm(new Date(at)) }) : '';
  return { empty: false, summary: rows.length > 0 ? `${rows[0].label} ${rows[0].text}` : centralTexts.quota.unknown, rows, stamp };
}

const PAUSED = centralFilesTexts.paused; // ein Satz an einer Stelle (centralFiles)

/** „liest nach …“. */
export function readingView(reading, paused, { scope = null } = {}) {
  if (!reading || typeof reading !== 'object') return null;
  const percent = Math.max(0, Math.min(100, Math.round(Number(reading.percent) || 0)));
  const total = Number.isInteger(reading.total) ? reading.total : 0;
  const done = Number.isInteger(reading.done) ? reading.done : 0;
  const at = Math.max(1, Math.min(done + 1, total));
  let base;
  if (scope === 'all') base = centralTexts.quota.readingAll({ at, total: Math.max(total, 1), one: !(total > 1), percent });
  else if (scope === 'project') base = centralTexts.quota.readingProject({ percent });
  else if (scope === 'selection') {
    // arbeiten alle Spalten im selben Ordner, ist es ein Projekt.
    base = total > 1 ? centralTexts.quota.readingSelection({ at, total, percent }) : centralTexts.quota.readingSelectionOne({ percent });
  }
  else {
    base = total > 1
      ? centralTexts.quota.readingBand({ at: Math.min(done + 1, total), total, percent })
      : centralTexts.quota.readingEarlier({ percent });
  }
  return { text: paused || reading.paused === true ? `${base}${PAUSED}` : base, percent };
}
