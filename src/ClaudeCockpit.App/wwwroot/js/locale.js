// locale.js – Sprache und Formatprofil der Seite aus der Query ihrer Adresse
// Zweck: Der Host hängt Sprache und Formatprofil der Windows-Region als Query an jede Seite. Dieses Modul liest sie genau einmal beim Laden (globalThis.location?.search) und gibt sie
//        über uiLang() und formatProfile() weiter. parseLocaleQuery(search) ist die reine Funktion dahinter (testbar).
//   Query-Schlüssel: lang (de|en), dec, grp, dord (dmy|mdy|ymd), dsep, dpad, mpad, y4, hpad (1|0), clock (12|24), am, pm.
// Stand: 2026-12-05

const GERMAN = Object.freeze({
  decimal: ',', group: '.', order: 'dmy', dateSep: '.', dayPad: true, monthPad: true, year4: true,
  clock12: false, hourPad: true, am: '', pm: '',
});

const MAX_VALUE = 8;

function decode(value) {
  try { return decodeURIComponent(value.replace(/\+/g, ' ')); } catch { return null; }
}

/** Zerlegt „?a=b&c=d“ (auch ohne „?“) in ein Objekt; kaputte Kodierung → Eintrag fehlt. */
function splitQuery(search) {
  const result = {};
  if (typeof search !== 'string') return result;
  const text = search.startsWith('?') ? search.slice(1) : search;
  for (const part of text.split('&')) {
    if (!part) continue;
    const at = part.indexOf('=');
    const name = decode(at < 0 ? part : part.slice(0, at));
    const value = decode(at < 0 ? '' : part.slice(at + 1));
    if (name === null || value === null) continue;
    if (!Object.prototype.hasOwnProperty.call(result, name)) result[name] = value;
  }
  return result;
}

function validText(value, allowEmpty) {
  if (typeof value !== 'string') return null;
  if (value.length === 0) return allowEmpty ? value : null;
  if (value.length > MAX_VALUE) return null;
  for (let i = 0; i < value.length; i++) {
    const code = value.charCodeAt(i);
    if (code < 0x20 || (code >= 0x7F && code < 0xA0)) return null;
  }
  return value;
}

function flag(value, fallback) {
  return value === '1' ? true : value === '0' ? false : fallback;
}

/**
 * @param {string | undefined | null} search z. B. „?lang=en&dec=.&…“
 * @returns {{ lang: 'de' | 'en', profile: { decimal: string, group: string, order: 'dmy' | 'mdy' | 'ymd', dateSep: string,
 *   dayPad: boolean, monthPad: boolean, year4: boolean, clock12: boolean, hourPad: boolean, am: string, pm: string } }}
 */
export function parseLocaleQuery(search) {
  const q = splitQuery(search);
  const lang = q.lang === 'en' ? 'en' : 'de';
  let decimal = validText(q.dec, false) ?? GERMAN.decimal;
  let group = validText(q.grp, false) ?? GERMAN.group;
  if (decimal === group) { decimal = GERMAN.decimal; group = GERMAN.group; }
  const order = q.dord === 'mdy' || q.dord === 'ymd' || q.dord === 'dmy' ? q.dord : GERMAN.order;
  return {
    lang,
    profile: {
      decimal,
      group,
      order,
      dateSep: validText(q.dsep, false) ?? GERMAN.dateSep,
      dayPad: flag(q.dpad, GERMAN.dayPad),
      monthPad: flag(q.mpad, GERMAN.monthPad),
      year4: flag(q.y4, GERMAN.year4),
      clock12: q.clock === '12' ? true : q.clock === '24' ? false : GERMAN.clock12,
      hourPad: flag(q.hpad, GERMAN.hourPad),
      am: validText(q.am, true) ?? GERMAN.am,
      pm: validText(q.pm, true) ?? GERMAN.pm,
    },
  };
}

const parsed = parseLocaleQuery(globalThis.location?.search);

/** 'de' oder 'en' – einmal beim Laden aus der Adresse der Seite. */
export function uiLang() {
  return parsed.lang;
}

/** Formatprofil der Seite (Kopie, damit niemand das gemeinsame Objekt ändert). */
export function formatProfile() {
  return { ...parsed.profile };
}
