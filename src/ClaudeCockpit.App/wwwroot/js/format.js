// format.js – gemeinsame Formathilfen der Seiten (Zahlen, Datum, Uhrzeit, Wochentage, Mehrzahl)
// Zweck: alle Seiten formatieren über diese Funktionen nach dem Formatprofil der
//        Windows-Region (locale.js, Query der Seite); bei de-DE ist jede Ausgabe zeichengleich mit der bisherigen.
//        Kein Intl, kein toLocaleString (Jint).
// Stand: 2026-12-18

import { formatProfile } from './locale.js';
import { formatTexts } from './texts/format.js';

const profile = formatProfile();

const pad2 = n => String(n).padStart(2, '0');

/** Zahl mit Dezimalzeichen des Profils; digits = feste Nachkommastellen, ohne digits wie String(value). */
export function formatDecimal(value, digits) {
  const text = digits === undefined ? String(value) : Number(value).toFixed(digits);
  return text.replace('.', profile.decimal);
}

/** Ganze Zahl mit Gruppentrenner des Profils. */
export function formatInteger(n) {
  const rounded = Math.round(Number(n));
  const negative = rounded < 0;
  const digits = String(Math.abs(rounded));
  let out = '';
  for (let i = 0; i < digits.length; i++) {
    if (i > 0 && (digits.length - i) % 3 === 0) out += profile.group;
    out += digits[i];
  }
  return (negative ? '-' : '') + out;
}

function dayText(date) { return profile.dayPad ? pad2(date.getDate()) : String(date.getDate()); }
function monthText(date) { return profile.monthPad ? pad2(date.getMonth() + 1) : String(date.getMonth() + 1); }
function yearText(date) { return profile.year4 ? String(date.getFullYear()) : pad2(date.getFullYear() % 100); }

/** Datum mit Jahr in der Reihenfolge des Profils („04.12.2026“, „12/4/2026“, „2026-12-04“). */
export function formatDate(date) {
  const d = dayText(date), m = monthText(date), y = yearText(date);
  const parts = profile.order === 'mdy' ? [m, d, y] : profile.order === 'ymd' ? [y, m, d] : [d, m, y];
  return parts.join(profile.dateSep);
}

/** Datum mit zweistelligem Jahr („04.12.26“, „12/4/26“, „26-12-04“); Reihenfolge und Trenner wie formatDate. */
export function formatDateShort(date) {
  const d = dayText(date), m = monthText(date), y = pad2(((date.getFullYear() % 100) + 100) % 100);
  const parts = profile.order === 'mdy' ? [m, d, y] : profile.order === 'ymd' ? [y, m, d] : [d, m, y];
  return parts.join(profile.dateSep);
}

/** Tag und Monat ohne Jahr; ein Schluss-Trenner nur bei „.“ („04.12.“, „12/4“, „12-04“). */
export function formatDayMonth(date) {
  const d = dayText(date), m = monthText(date);
  const text = profile.order === 'mdy' ? [m, d] : profile.order === 'ymd' ? [m, d] : [d, m];
  return text.join(profile.dateSep) + (profile.dateSep === '.' ? '.' : '');
}

/** Uhrzeit (Stunde:Minute) nach 24 h oder 12 h des Profils. */
export function formatTime(date) {
  const hours = date.getHours();
  const minutes = pad2(date.getMinutes());
  if (!profile.clock12) return `${profile.hourPad ? pad2(hours) : String(hours)}:${minutes}`;
  const h12 = hours % 12 === 0 ? 12 : hours % 12;
  const text = `${profile.hourPad ? pad2(h12) : String(h12)}:${minutes}`;
  const suffix = hours < 12 ? profile.am : profile.pm;
  return suffix ? `${text} ${suffix}` : text;
}

/** Kurzer Wochentagsname zu einer Tagesnummer (0 = Sonntag … 6 = Samstag). */
export function weekdayShortOf(day) { return formatTexts.weekdaysShort[day]; }

/** Voller Wochentagsname zu einer Tagesnummer (0 = Sonntag … 6 = Samstag). */
export function weekdayLongOf(day) { return formatTexts.weekdaysLong[day]; }

export function weekdayShort(date) { return weekdayShortOf(date.getDay()); }

export function weekdayLong(date) { return weekdayLongOf(date.getDay()); }

/** Mehrzahl nach dem Muster eins/viele; Ausnahmen je Sprache stehen im Text des Bereichs. */
export function plural(n, one, many) { return n === 1 ? one : many; }

/**
 * Kalendertage von `date` bis `now` nach Ortszeit: 0 = am selben Tag, 1 = gestern, negativ = später als `now`.
 * Rechnet über Tagesnummern (Date.UTC der Ortsdatumsteile), damit die Zeitumstellung nie einen Tag verschiebt.
 */
export function calendarDaysBefore(date, now) {
  const day = d => Date.UTC(d.getFullYear(), d.getMonth(), d.getDate());
  return Math.round((day(now) - day(date)) / 86400000);
}
