// usage-summary.js – „Zusammenfassung kopieren“ des Reiters „Nutzung“ als Markdown-Text
// Zweck: usageSummary(report, bars, now) macht aus dem Bericht des Hosts (usage-report) und den Balken (usage) einen
//        kurzen Markdown-Text zum Einfügen ins Gespräch mit Claude: Überschrift mit Stand, eine Zeile Woche und Kontext,
//        Tabellen der größten Posten und der Agentenarten, die beiden Dateilisten. Rein, ohne DOM.
// Stand: 2026-12-06
import { agentGroupLabel, agentKindTag, byTexts, formatHead, reasonTexts, formatSize, formatTokens, hhmm, topKindLabel } from './usage-format.js';
import { usageTexts } from './texts/usage.js';

const T = usageTexts;

const FILE_LIMIT = 10;
const DASH = '–';

/** Zelle einer Markdown-Tabelle: ein Zeile, ohne senkrechten Strich. */
const cell = value => String(value ?? '').replace(/\r?\n/g, ' ').replace(/\|/g, '\\|').trim() || DASH;

function table(headers, rows) {
  if (rows.length === 0) return [T.tables.empty];
  return [
    `| ${headers.join(' | ')} |`,
    `|${headers.map(() => '---').join('|')}|`,
    ...rows.map(r => `| ${r.map(cell).join(' | ')} |`),
  ];
}

/**
 * Auslöser in der Zusammenfassung nur als Dateinamen, höchstens zwei (dann „+n“): ganze Pfade machten den Text lang, und er geht
 * als Eingabe ins Gespräch. Die Pfade stehen im Reiter selbst.
 */
function triggerNames(triggers) {
  const names = (Array.isArray(triggers) ? triggers : []).filter(t => typeof t === 'string' && t !== '')
    .map(t => t.split(/[\\/]/).pop() || t);
  return names.length <= 2 ? names.join(', ') : `${names.slice(0, 2).join(', ')} +${names.length - 2}`;
}

/** Gesamtgröße wie in der Liste des Reiters (totalTokens des Hosts); unbekannt „–“ (Hook-Rückfall: je Ladung 0 und geschätzt). */
const total = t =>
  (t.tokensPerLoad === 0 && t.approx === true) || !Number.isFinite(t.tokensPerLoad) ? DASH : formatSize(t.totalTokens, t.approx);

/**
 * @param {object | null} report usage-report.report (camelCase)
 * @param {object | null} bars usage.bars
 * @param {number} now Millisekunden
 * @returns {string}
 */
export function usageSummary(report, bars, now) {
  const r = report && typeof report === 'object' ? report : {};
  const list = value => (Array.isArray(value) ? value : []);
  const head = formatHead(bars, now);
  const lines = [T.summary.title({ time: hhmm(new Date(now)) }), ''];

  const facts = head.windows.map(w => [`${w.label} ${w.text}`, w.growth ? `(${w.growth})` : '', w.reset].filter(Boolean).join(' '));
  const context = `${T.format.contextLabel} ${head.context.text}${head.context.amount ? ` (${head.context.amount})` : ''}`;
  lines.push([...facts, context].join(' · '), '');

  lines.push(T.summary.top, ...table(T.tables.top,
    list(r.top).map(t => [topKindLabel(t.kind), t.path || t.name, `${t.count ?? 1}×`, formatSize(t.tokensPerLoad, t.approx),
      total(t)])), '');

  lines.push(T.summary.agents, ...table(T.tables.agents,
    list(r.agents).map(a => [[agentGroupLabel(a), agentKindTag(a.kind)].filter(Boolean).join(' · '), a.kind === 'main' ? DASH : a.runs,
      list(a.models).join(', '), formatTokens(a.new), formatTokens(a.cached),
      Number.isFinite(a.share) ? T.format.percent({ n: Math.round(a.share * 100) }) : DASH])), '');

  lines.push(T.summary.instructions, ...table(T.tables.instructions,
    list(r.instructions).slice(0, FILE_LIMIT).map(f => [f.path, `${f.count}×`, list(f.kinds).join(', '), reasonTexts(f).join(', '),
      triggerNames(f.triggers), formatSize(f.tokensPerLoad, f.approx)])), '');

  lines.push(T.summary.reads, ...table(T.tables.reads,
    list(r.reads).slice(0, FILE_LIMIT).map(f => [f.path, `${f.count}×`,
      byTexts(f).join(', '), formatSize(f.tokensPerLoad, f.approx)])), '');

  lines.push(T.summary.footer);
  return lines.join('\n');
}
