// central-stats-session.js – Kennzahlen der Statistik für die Seite einer Sitzung
// Zweck: macht aus der letzten Übersicht von central-stats (normalizeStats) die Felder der Karte einer Sitzung – nur Daten, ohne DOM und
//        ohne Uhr; die Werte kommen aus sessionStats (central-stats-format.js), der Wortlaut aus STATS_TEXTS.session. Eigenes Modul, weil
//        die Felder das Wort „window“ des Katalogs (Fenstergröße) lesen und central-detail-view.js dieses Wort nicht tragen darf
//        (CentralModulesTests, Reinheit).
// Stand: 2026-11-24

import { STATS_TEXTS, sessionStats, statInt, statPercent, statTokens } from './central-stats-format.js';

const isPidRow = row => !!row && typeof row.sessionId === 'string' && row.sessionId.startsWith('pid:');

export function statsSessionFigures(row, state, live) {
  if (!state || typeof state !== 'object' || !row || isPidRow(row) || row.attached === true) return null;
  const T = STATS_TEXTS.session;
  const s = sessionStats(state, row.sessionId);
  const make = (key, label, value, sub) => ({ key, label, value, sub, bar: null, stats: true });
  let ctx = make('sctx', T.contextMax, '–', T.notCounted);
  let calls = make('scalls', T.toolCalls, '–', T.notCounted);
  let tokens = make('stokens', T.tokens, '–', T.notCounted);
  let model = make('smodel', T.model, '–', T.notCounted);
  if (s) {
    const parts = [];
    if (s.contextMax !== null) parts.push(s.window ? T.windowOf(statPercent((s.contextMax * 100) / s.window), statTokens(s.window)) : T.windowUnknown);
    if (typeof s.baseline === 'number' && Number.isFinite(s.baseline) && s.baseline > 0) parts.push(T.baseline(statTokens(s.baseline)));
    ctx = make('sctx', T.contextMax, s.contextMax === null ? '–' : statTokens(s.contextMax), parts.join(' · '));
    calls = make('scalls', T.toolCalls, statInt(s.toolCalls), T.inAgents(statInt(s.toolCallsInAgents)));
    tokens = make('stokens', T.tokens, statTokens(s.tokens), s.cacheShare === null ? '' : T.cacheRead(statPercent(s.cacheShare)));
    model = make('smodel', T.model, s.model ? s.model.name : '–', s.model ? T.modelSub : '');
  }
  return live ? [ctx, calls, tokens] : [model, ctx, calls, tokens];
}
