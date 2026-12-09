// usage-format.js – Beschriftung und Zahlen der Balken „Woche“ und „Kontext“
// Zweck: reine Funktionen für die Balken in der Reiterleiste (usage-bars.js) und später den Reiter „Nutzung“:
//        windowLabel, formatReset, formatTokens, barLevel und formatBars (Nachricht usage → anzeigefertige Werte).
// Stand: 2026-12-06

import { formatDayMonth, formatDecimal, formatTime, weekdayShort } from './format.js';
import { usageTexts } from './texts/usage.js';

const T = usageTexts.format;

const DAY_MS = 24 * 60 * 60 * 1000;
const WEEK_WINDOW = 'seven_day';
const DASH = '–';

/** Wert eines Balkens ohne Angabe: ein Wort statt einer leeren Spur oder eines Strichs. */
export const NO_DATA_TEXT = T.noData;
/** Tooltip dazu (beginnt mit dem Wort; die Hinweise des Hosts hängen sich mit „ · “ an). */
export const NO_DATA_TITLE = T.noDataTitle;

const isNumber = v => typeof v === 'number' && Number.isFinite(v);
export const hhmm = d => formatTime(d);
const ddmm = d => formatDayMonth(d);

/** Millisekunden aus einem ISO-Text (oder einer Zahl); ungültig oder fehlend → null. */
export function toMs(value) {
  if (isNumber(value)) return value;
  if (typeof value !== 'string' || value === '') return null;
  const ms = Date.parse(value);
  return Number.isNaN(ms) ? null : ms;
}

/** „Woche“ für seven_day, „Sitzung“ für five_hour, sonst der Rohname. */
export function windowLabel(name) {
  if (name === 'seven_day') return T.windows.seven_day;
  if (name === 'five_hour') return T.windows.five_hour;
  return String(name);
}

/** „neu Fr 16:00“; liegt die Rücksetzung 7 Tage oder weiter weg: „neu 20.11.“; ohne gültige Zeit ''. */
export function formatReset(resetsAtMs, nowMs) {
  if (!isNumber(resetsAtMs)) return '';
  const d = new Date(resetsAtMs);
  if (isNumber(nowMs) && resetsAtMs - nowMs >= 7 * DAY_MS) return T.resetDate({ date: ddmm(d) });
  return T.resetDay({ day: weekdayShort(d), time: hhmm(d) });
}

/** Ausführliche Form für den Titel: „neu Fr 13.11. 16:00“. */
function formatResetLong(resetsAtMs) {
  if (!isNumber(resetsAtMs)) return '';
  const d = new Date(resetsAtMs);
  return T.resetLong({ day: weekdayShort(d), date: ddmm(d), time: hhmm(d) });
}

/** „312“, „57k“, „1,2M“; ohne Zahl „–“. */
export function formatTokens(n) {
  if (!isNumber(n)) return DASH;
  // Erst runden, dann die Einheit wählen: 999,6 → „1k“, 999 600 → „1M“ (nicht „1000“ bzw. „1000k“).
  if (Math.round(n) < 1000) return String(Math.round(n));
  if (Math.round(n / 1000) < 1000) return `${Math.round(n / 1000)}k`;
  return `${formatDecimal(n / 1000000, 1).replace(/\D0$/, '')}M`;
}

/** 'ok' (< 80), 'warn' (≥ 80), 'high' (≥ 95); ohne Zahl 'ok'. */
export function barLevel(percent) {
  if (!isNumber(percent)) return 'ok';
  if (percent >= 95) return 'high';
  if (percent >= 80) return 'warn';
  return 'ok';
}

const LEVEL_WORDS = { ok: '', warn: T.levelWarn, high: T.levelHigh };

/** „58 %“ bzw. „58%“. */
const percentText = n => T.percent({ n });
/** „Stand 11:43“. */
const stampText = ms => T.stamp({ time: hhmm(new Date(ms)) });
/** „62k von 200k“. */
const amountText = (tokens, size) => T.amount({ used: formatTokens(tokens), size: formatTokens(size) });

function titleOf(parts, bars) {
  const note = typeof bars?.forwardingNote === 'string' ? bars.forwardingNote : '';
  return [...parts, note].filter(Boolean).join(' · ');
}

// Ohne Daten erklärt ein Hinweis des Hosts (z. B. „Die Statuszeile ist aus.“) den Grund genauer als der Standardtext: er steht allein.
function noDataTitle(bars) {
  const note = typeof bars?.forwardingNote === 'string' ? bars.forwardingNote : '';
  return note || NO_DATA_TITLE;
}

function windowView(w, bars, nowMs) {
  const name = String(w?.name ?? WEEK_WINDOW);
  const label = windowLabel(name);
  const percent = isNumber(w?.percent) ? Math.round(w.percent) : null;
  const level = barLevel(percent);
  const noData = percent === null;
  const text = noData ? NO_DATA_TEXT : percentText(percent);
  const at = toMs(w?.at);
  const resetsAt = toMs(w?.resetsAt);
  const title = noData ? noDataTitle(bars)
    : titleOf([at === null ? '' : stampText(at), formatResetLong(resetsAt)], bars);
  const reset = formatReset(resetsAt, nowMs);
  const ariaLabel = `${label} ${text}${reset ? `, ${reset}` : ''}${LEVEL_WORDS[level]}`;
  return { name, label, text, percent, level, noData, title, ariaLabel };
}

function contextView(c, bars) {
  const tokens = isNumber(c?.tokens) ? c.tokens : null;
  const size = isNumber(c?.windowSize) ? c.windowSize : null;
  const percent = isNumber(c?.percent) ? Math.round(c.percent) : null;
  const level = barLevel(percent);
  const noData = percent === null && tokens === null;
  const text = percent !== null ? percentText(percent) : tokens !== null ? formatTokens(tokens) : NO_DATA_TEXT;
  const at = toMs(c?.at);
  const amount = tokens !== null && size !== null ? amountText(tokens, size) : '';
  const title = noData ? noDataTitle(bars) : titleOf([at === null ? '' : stampText(at), amount], bars);
  const detail = amount ? T.amountTokens({ amount }) : percent === null && tokens !== null ? T.tokensOnly : '';
  const ariaLabel = `${T.contextLabel} ${text}${detail}${LEVEL_WORDS[level]}`;
  return { text, percent, level, noData, title, ariaLabel };
}

/**
 * Nachricht usage (bars) → anzeigefertige Werte. Immer „Woche“ zuerst (ohne Wert „keine Angabe“), danach weitere Fenster in der
 * Reihenfolge der Nachricht; der Kontext steht getrennt.
 * @returns {{ windows: Array<{ name: string, label: string, text: string, percent: number | null, level: string, noData: boolean, title: string, ariaLabel: string }>,
 *             context: { text: string, percent: number | null, level: string, noData: boolean, title: string, ariaLabel: string } }}
 */
export function formatBars(bars, nowMs) {
  const list = Array.isArray(bars?.windows) ? bars.windows.filter(w => w && typeof w === 'object') : [];
  const week = list.find(w => w.name === WEEK_WINDOW) ?? { name: WEEK_WINDOW };
  const ordered = [week, ...list.filter(w => w !== week)];
  return {
    windows: ordered.map(w => windowView(w, bars, nowMs)),
    context: contextView(bars?.context, bars),
  };
}

/**
 * Kopf des Reiters „Nutzung“ (und der Zusammenfassung): je Fenster Beschriftung, Wert, Zuwachs („+4 % seit 10:12“, nur mit
 * erstem Wert und erster Zeit aus Claudes Daten und nur ohne Rückgang), Rücksetzzeit und Stand; dazu der Kontext mit
 * „62k von 200k“ (nur mit beiden Zahlen). Fehlendes ist '' (Wert „–“ steht in text).
 * @returns {{ windows: Array<{ name: string, label: string, text: string, growth: string, reset: string, stamp: string }>,
 *             context: { text: string, amount: string, stamp: string } }}
 */
export function formatHead(bars, nowMs) {
  const view = formatBars(bars, nowMs);
  const raw = Array.isArray(bars?.windows) ? bars.windows.filter(w => w && typeof w === 'object') : [];
  const windows = view.windows.map(w => {
    const source = raw.find(r => String(r.name ?? WEEK_WINDOW) === w.name) ?? {};
    const percent = isNumber(source.percent) ? Math.round(source.percent) : null;
    const first = isNumber(source.firstPercent) ? Math.round(source.firstPercent) : null;
    const firstAt = toMs(source.firstAt);
    const at = toMs(source.at);
    const growth = percent !== null && first !== null && firstAt !== null && percent >= first
      ? T.growth({ n: percent - first, time: hhmm(new Date(firstAt)) }) : '';
    return {
      name: w.name,
      label: w.label,
      text: w.noData ? DASH : w.text, // der Reiter „Nutzung“ und die Zusammenfassung behalten den Strich (nur die Balken sagen „keine Angabe“)
      growth,
      reset: formatReset(toMs(source.resetsAt), nowMs),
      stamp: at === null ? '' : stampText(at),
    };
  });
  const c = bars?.context;
  const tokens = isNumber(c?.tokens) ? c.tokens : null;
  const size = isNumber(c?.windowSize) ? c.windowSize : null;
  const at = toMs(c?.at);
  return {
    windows,
    context: {
      text: view.context.noData ? DASH : view.context.text,
      amount: tokens !== null && size !== null ? amountText(tokens, size) : '',
      stamp: at === null ? '' : stampText(at),
    },
  };
}

/**
 * Größe für Tabellen: „≈ 40k“ (geschätzt) bzw. „9k“ (aus Claudes Zahlen); unbekannt „–“. Unbekannt ist: keine Zahl oder
 * eine geschätzte 0 (der Hook-Rückfall kennt die Größe einer Datei nicht; „0“ oder „≈ 0“ wäre falsch).
 */
export function formatSize(tokens, approx) {
  if (!isNumber(tokens) || (tokens === 0 && approx === true)) return DASH;
  return `${approx === true ? '≈ ' : ''}${formatTokens(tokens)}`;
}

const TOP_KINDS = T.kinds;

/** Art eines Postens der Liste „Größte Posten“; Unbekanntes erscheint roh. */
export function topKindLabel(kind) {
  return Object.prototype.hasOwnProperty.call(TOP_KINDS, kind) ? TOP_KINDS[kind] : String(kind ?? '');
}

/** Anzeigename einer Agentenzeile: die Hauptsitzung nach ihrer Art (kind), nie nach dem Text des Hosts. */
export function agentGroupLabel(agent) {
  return agent?.kind === 'main' ? T.mainGroup : String(agent?.group ?? '');
}

/** Gründe einer geladenen Datei als Anzeigetexte: aus reasonItems (Agent-Gründe mit Gruppe und Art, Text in der Sprache der Seite), sonst die fertigen Texte des Hosts (reasons). */
export function reasonTexts(file) {
  if (Array.isArray(file?.reasonItems)) {
    return file.reasonItems.map(i => (typeof i?.agent === 'string' ? T.reasonAgent({ group: agentGroupLabel({ kind: i.kind, group: i.agent }) }) : reasonLabel(i)))
      .filter(t => t !== '');
  }
  return Array.isArray(file?.reasons) ? file.reasons.map(String) : [];
}

/** Teile „Gruppe Anzahl“ der Spalte „von“: die Hauptsitzung nach ihrer Art. */
export function byTexts(file) {
  return (Array.isArray(file?.by) ? file.by : []).map(b => `${agentGroupLabel({ kind: b?.kind, group: b?.group })} ${b?.count}`);
}

/** Teammate bzw. Workflow für diese Agentenzeilen, sonst '' (kind der Zeile ist Text: main, subagent, teammate, workflow-agent). */
export function agentKindTag(kind) {
  if (kind === 'teammate') return T.tags.teammate;
  if (kind === 'workflow-agent') return T.tags.workflow;
  return '';
}

/** Wort eines Grundes: bekannter code aus dem Textmodul, sonst der Text des Hosts (alte Form, unbekannte Wörter aus Claudes Daten). */
function reasonLabel(item) {
  const code = item?.code;
  if (typeof code === 'string' && Object.prototype.hasOwnProperty.call(T.reasons, code)) return T.reasons[code];
  return String(item?.text ?? '');
}
