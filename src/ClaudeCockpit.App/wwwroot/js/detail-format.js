// detail-format.js – Darstellung von Verlauf und Terminal der Detailansicht
// Zweck: reine Aufbereitung der Daten einer `agent-detail`-Nachricht (AgentDetail, Einträge, DiffLine) für die
//        Detailansicht (agent-detail.js; in Schublade und Agentenfenster dieselbe Komponente): Schritte des
//        Verlaufs, Terminal-Darstellung wie Claude, Kopiertexte, Abgleich der Einträge, Tasten.
// Stand: 2026-12-06
import { stateView, kindLabel, agentTitle } from './agent-states.js';
import { agentDetailTexts as T } from './texts/agent-detail.js';

export const BRIEFING_COLLAPSE_LINES = 20;
export const BRIEFING_PREVIEW_LINES = 8;
export const OUTPUT_MAX_LINES = 200;
export const READ_MAX_LINES = 40;
export const LINE_MAX_CHARS = 2000;
export const TERMINAL_OUTPUT_LINES = 3;
export const TERMINAL_DIFF_LINES = 20;

const REST_PX = 8;

// ---------------------------------------------------------------------------------------------------------------------
// Bausteine

/** Text → Zeilen (Zeilenenden vereinheitlicht, Schluss-Zeilenumbrüche entfernt); null oder leer → []. */
function splitLines(text) {
  if (typeof text !== 'string' || text === '') return [];
  const trimmed = text.replace(/\r\n?/g, '\n').replace(/\n+$/, '');
  return trimmed === '' ? [] : trimmed.split('\n');
}

function clip(line) {
  return line.length > LINE_MAX_CHARS ? line.slice(0, LINE_MAX_CHARS) + '…' : line;
}

/** Erste Zeile (für Titel und Kurzzeilen). */
function firstLine(text) {
  const lines = splitLines(text);
  return lines.length > 0 ? lines[0] : '';
}

/** Höchstens `max` Elemente; der Rest wird durch eine Hinweiszeile ersetzt (nur in der Anzeige). */
function limited(items, max, full, hint) {
  if (full || items.length <= max) return items;
  return [...items.slice(0, max), hint(items.length - max)];
}

const moreLines = rest => ({ text: T.format.moreLines({ n: rest }), cls: 'dim' });

export function diffLineView(line) {
  const op = line && typeof line.op === 'string' ? line.op : ' ';
  const text = clip(line && typeof line.text === 'string' ? line.text : '');
  if (op === '@') return { text, cls: text.startsWith('@@') ? 'hunk' : 'dim' };
  if (op === '-') return { text: '-' + text, cls: 'del' };
  if (op === '+') return { text: '+' + text, cls: 'add' };
  return { text: ' ' + text, cls: 'ctx' };
}

const hasDiff = entry => Array.isArray(entry.diff) && entry.diff.length > 0;

/** Zeilen des Körpers eines Eintrags (ohne „läuft …“). full = ungekürzt (Kopiertexte). */
function bodyLines(entry, full) {
  const lineView = (cls) => text => ({ text: full ? text : clip(text), cls });
  if (entry.kind !== 'tool') return splitLines(entry.text).map(lineView('text'));

  const out = [];
  const isError = entry.status === 'error';
  const outputCls = isError ? 'err' : 'out';
  const outputMax = entry.tool === 'Read' ? READ_MAX_LINES : OUTPUT_MAX_LINES;
  const outputLines = () => limited(splitLines(entry.output).map(lineView(outputCls)), outputMax, full, moreLines);
  let outputShown = false;

  if (hasDiff(entry)) {
    out.push(...limited(entry.diff.map(diffLineView), OUTPUT_MAX_LINES, full, moreLines));
  } else if (entry.detailStyle === 'content') {
    out.push(...limited(splitLines(entry.detail).map(lineView('out')), OUTPUT_MAX_LINES, full, moreLines));
  } else {
    if (entry.detailStyle === 'command' && typeof entry.detail === 'string' && entry.detail !== '') {
      splitLines(entry.detail).forEach((line, i) => out.push({ text: (i === 0 ? '$ ' : '') + (full ? line : clip(line)), cls: 'cmd' }));
    }
    out.push(...outputLines());
    outputShown = true;
  }
  if (isError && !outputShown) out.push(...outputLines());
  return out;
}

// ---------------------------------------------------------------------------------------------------------------------
// Verlauf

/** Auftrag: ab mehr als BRIEFING_COLLAPSE_LINES Zeilen einklappbar, eingeklappt die ersten BRIEFING_PREVIEW_LINES. */
export function briefingView(text) {
  const lines = splitLines(text);
  const collapsible = lines.length > BRIEFING_COLLAPSE_LINES;
  return {
    lines,
    collapsible,
    preview: collapsible ? lines.slice(0, BRIEFING_PREVIEW_LINES) : lines,
    hidden: collapsible ? lines.length - BRIEFING_PREVIEW_LINES : 0,
  };
}

/** Die Schritte unter „Arbeit“: Texte und Werkzeugaufrufe, ohne Auftrag und Ergebnis. */
export function workSteps(entries) {
  return Array.isArray(entries) ? entries.filter(e => e && (e.kind === 'text' || e.kind === 'tool')) : [];
}

// Status eines Werkzeugs als Name in ICONS (icons.js; die Darstellung setzt das Symbol als eigenes Element) und Wort.
const STATUS = {
  ok: { icon: 'check', text: T.format.status.ok },
  error: { icon: 'error', text: T.format.status.error },
  pending: { icon: 'running', text: T.format.status.pending },
};

// Art eines Werkzeugs nach Claudes Werkzeugnamen (Annahme: so heißen sie in den Protokollen; unbekannte bleiben „Werkzeug“).
const READ_TOOLS = new Set(['Read', 'NotebookRead']);
const CHANGE_TOOLS = new Set(['Edit', 'Write', 'MultiEdit', 'NotebookEdit']);
const AGENT_TOOLS = new Set(['Agent', 'Task']);

/**
 * Name des Symbols (in ICONS) für die Art eines Schritts: Text eines Agenten `message`, gelesene Datei
 * `text`, geänderte Datei (Schreibwerkzeug oder ein Diff) `changed`, gestarteter Agent `send`, Nachricht `mail`, sonst `tool`.
 */
export function stepKindIcon(entry) {
  const e = entry && typeof entry === 'object' ? entry : {};
  if (e.kind === 'text') return 'message';
  const name = typeof e.tool === 'string' ? e.tool : '';
  if (AGENT_TOOLS.has(name) || (typeof e.spawnedId === 'string' && e.spawnedId !== '')) return 'send';
  if (name === 'SendMessage') return 'mail';
  if (CHANGE_TOOLS.has(name) || hasDiff(e)) return 'changed';
  if (READ_TOOLS.has(name)) return 'text';
  return 'tool';
}

/** Ein Schritt für den Verlauf: Kopfdaten und Zeilen des Körpers ({ text, cls }); Kürzung nur hier. */
export function stepView(entry) {
  const e = entry || {};
  const status = STATUS[e.status] || STATUS.ok;
  const isTool = e.kind === 'tool';
  const head = firstLine(e.text);
  const title = isTool ? ((e.tool || T.format.toolFallback) + (head ? ' ' + head : '')) : head;
  const body = bodyLines(e, false);
  // „läuft …“ nur an Werkzeugen: Text-Einträge kommen vom Host immer mit 'pending' (nur Werkzeuge bekommen einen Status),
  // ein Text läuft aber nie.
  if (isTool && e.status === 'pending') body.push({ text: T.format.running, cls: 'dim' });
  return {
    seq: e.seq,
    kind: e.kind,
    tool: e.tool ?? null,
    title,
    path: typeof e.path === 'string' ? e.path : '',
    line: Number.isInteger(e.line) ? e.line : null,
    status: e.status || 'ok',
    statusIcon: status.icon,
    statusText: status.text,
    kindIcon: stepKindIcon(e),
    body,
  };
}

/** Anzahl hinzugefügter und entfernter Zeilen der gelieferten Diff-Zeilen (Kürzungshinweis zählt nicht). */
export function diffStats(diff) {
  let added = 0;
  let removed = 0;
  if (Array.isArray(diff)) {
    for (const line of diff) {
      if (line && line.op === '+') added++;
      else if (line && line.op === '-') removed++;
    }
  }
  return { added, removed };
}

/** Vollständiger Text eines Schritts zum Kopieren: Pfad, dann Körper ungekürzt. */
export function copyStepText(entry) {
  const e = entry || {};
  const lines = [];
  if (e.kind === 'tool' && typeof e.path === 'string' && e.path !== '') lines.push(e.path);
  lines.push(...bodyLines(e, true).map(l => l.text));
  return lines.join('\n');
}

/** Text eines Abschnitts (`briefing`, `result`): Eintrag des Verlaufs, sonst `fallback`; kein Text → ''. */
export function sectionText(detail, kind, fallback) {
  const entry = (Array.isArray(detail.entries) ? detail.entries : []).find(e => e && e.kind === kind);
  const text = entry && typeof entry.text === 'string' ? entry.text : fallback;
  return typeof text === 'string' ? text : '';
}

/** Gesamtes Protokoll als Text (für „Protokoll kopieren“); fehlende Abschnitte fallen samt Leerzeile weg. */
export function transcriptText(detail) {
  if (!detail) return '';
  const blocks = [];
  const s = detail.summary;
  if (s) {
    const title = agentTitle(s.name, s.description);
    const meta = [kindLabel(s.kind), s.model, stateView(s.state).label].filter(Boolean).join(' · ');
    blocks.push(title + '\n' + meta);
  }
  const briefing = splitLines(sectionText(detail, 'briefing', detail.briefing));
  if (briefing.length > 0) blocks.push(T.format.sections.briefing + '\n' +briefing.join('\n'));

  const work = [];
  for (const entry of workSteps(detail.entries)) {
    if (entry.kind === 'text') {
      work.push(...splitLines(entry.text));
    } else {
      work.push(stepView(entry).title); // ohne Zeichen davor (Texte, die weiterwandern, tragen kein Symbol); der Körper ist eingerückt
      work.push(...splitLines(copyStepText(entry)).map(l => '  ' + l));
    }
  }
  if (work.length > 0) blocks.push(T.format.sections.work + '\n' +work.join('\n'));

  const result = splitLines(sectionText(detail, 'result', detail.result));
  if (result.length > 0) blocks.push(T.format.sections.result + '\n' +result.join('\n'));
  return blocks.join('\n\n');
}

/** Hinweis unter dem Verlauf, solange der Agent auf den Nutzer wartet; sonst ''. */
export function waitingNotice(attention) {
  if (!attention) return '';
  const summary = typeof attention.summary === 'string' ? attention.summary : '';
  if (attention.kind === 'permission') {
    const tool = attention.tool || T.format.toolFallback;
    return T.format.noticePermission({ tool, summary });
  }
  if (attention.kind === 'question') {
    return T.format.noticeQuestion({ summary });
  }
  return T.format.noticeInput;
}

// ---------------------------------------------------------------------------------------------------------------------
// Terminal-Darstellung

function diffSummary({ added, removed }) {
  if (added > 0 && removed > 0) return T.format.diffBoth({ added, removed });
  if (added > 0) return T.format.diffAdded({ n: added });
  if (removed > 0) return T.format.diffRemoved({ n: removed });
  return T.format.diffNone;
}

/** Mehrzeiliger Text mit Marke vor der ersten Zeile und Einrückung davor in den übrigen. */
function marked(text, mark, indent, cls) {
  return splitLines(text).map((line, i) => ({ text: (i === 0 ? mark : indent) + clip(line), cls }));
}

function toolResultLines(entry) {
  const pad = '     ';
  if (entry.status === 'pending') return [{ text: '  ⎿  ' + T.format.running, cls: 'dim' }];
  const out = [];
  const isError = entry.status === 'error';
  const outputLines = () => {
    const lines = splitLines(entry.output);
    const shown = lines.slice(0, TERMINAL_OUTPUT_LINES).map(l => clip(l));
    const rest = lines.length - shown.length;
    const cls = isError ? 'err' : 'out';
    return {
      shown: shown.map(text => ({ text, cls })),
      more: rest > 0 ? { text: T.format.moreLinesTerm({ n: rest }), cls: 'dim' } : null,
    };
  };

  if (hasDiff(entry)) {
    out.push({ text: '  ⎿  ' + diffSummary(diffStats(entry.diff)), cls: 'dim' });
    const lines = entry.diff.map(diffLineView);
    for (const l of lines.slice(0, TERMINAL_DIFF_LINES)) out.push({ text: '      ' + l.text, cls: l.cls });
    const rest = lines.length - TERMINAL_DIFF_LINES;
    if (rest > 0) out.push({ text: '      ' + T.format.moreLinesTerm({ n: rest }), cls: 'dim' });
    if (isError) {
      const o = outputLines();
      for (const l of o.shown) out.push({ text: pad + l.text, cls: l.cls });
      if (o.more) out.push({ text: pad + o.more.text, cls: 'dim' });
    }
    return out;
  }

  const o = outputLines();
  if (o.shown.length === 0) {
    out.push(isError ? { text: '  ⎿  ' + T.format.errorWord, cls: 'err' } : { text: '  ⎿  ' + T.format.noOutput, cls: 'dim' });
    return out;
  }
  o.shown.forEach((l, i) => out.push({ text: (i === 0 ? '  ⎿  ' : pad) + l.text, cls: l.cls }));
  if (o.more) out.push({ text: pad + o.more.text, cls: 'dim' });
  return out;
}

/** Protokoll in der Darstellung von Claude im Terminal: [{ text, cls }] mit cls head, user, text, tool, out, err, add, del, hunk, ctx, dim. */
export function terminalLines(detail) {
  if (!detail) return [];
  const out = [];
  const s = detail.summary;
  if (s) out.push({ text: `${stateView(s.state).symbol} ${s.name || ''} · ${kindLabel(s.kind)}`, cls: 'head' });

  const briefing = splitLines(sectionText(detail, 'briefing', detail.briefing));
  if (briefing.length > 0) {
    briefing.slice(0, BRIEFING_COLLAPSE_LINES).forEach((line, i) => out.push({ text: (i === 0 ? '> ' : '  ') + clip(line), cls: 'user' }));
    const rest = briefing.length - BRIEFING_COLLAPSE_LINES;
    if (rest > 0) out.push({ text: '  ' + T.format.moreLines({ n: rest }), cls: 'dim' });
  }

  for (const entry of workSteps(detail.entries)) {
    if (entry.kind === 'text') {
      out.push(...marked(entry.text, '⏺ ', '  ', 'text'));
    } else {
      const head = firstLine(entry.text);
      out.push({ text: '⏺ ' + (entry.tool || T.format.toolFallback) + (head ? `(${clip(head)})` : ''), cls: 'tool' });
      out.push(...toolResultLines(entry));
    }
  }

  out.push(...marked(sectionText(detail, 'result', detail.result), '⏺ ', '  ', 'text'));
  return out;
}

// ---------------------------------------------------------------------------------------------------------------------
// Abgleich und Tasten

function snapshot(e) {
  return {
    kind: e.kind, title: e.title, text: e.text, detail: e.detail, detailStyle: e.detailStyle, output: e.output,
    status: e.status, tool: e.tool, path: e.path, line: e.line, diff: e.diff, spawnedId: e.spawnedId ?? null,
  };
}

function sameDiff(a, b) {
  const x = Array.isArray(a) ? a : [];
  const y = Array.isArray(b) ? b : [];
  if (x.length !== y.length) return false;
  for (let i = 0; i < x.length; i++) {
    if (x[i].op !== y[i].op || x[i].text !== y[i].text) return false;
  }
  return true;
}

function sameEntry(a, b) {
  return a.kind === b.kind && a.title === b.title && a.text === b.text && a.detail === b.detail
    && a.detailStyle === b.detailStyle && a.output === b.output && a.status === b.status && a.tool === b.tool
    && a.path === b.path && (a.line ?? null) === (b.line ?? null) && sameDiff(a.diff, b.diff)
    && (a.spawnedId ?? null) === (b.spawnedId ?? null);
}

/**
 * Vergleicht die zuletzt gezeichneten Einträge (`next` des vorigen Aufrufs; alles andere zählt als leer) mit den
 * neuen: `add` = neue `seq`, `update` = geänderte, `remove` = nicht mehr vorhandene (Reihenfolge der Einträge bzw. der
 * vorigen Liste). `next` ist der Stand zum Merken (Werte kopiert, spätere Änderungen an den Einträgen wirken nicht).
 */
export function diffEntries(previous, entries) {
  const before = previous instanceof Map ? previous : new Map();
  const next = new Map();
  const add = [];
  const update = [];
  for (const entry of Array.isArray(entries) ? entries : []) {
    if (!entry) continue;
    const snap = snapshot(entry);
    next.set(entry.seq, snap);
    const old = before.get(entry.seq);
    if (!old) add.push(entry.seq);
    else if (!sameEntry(old, snap)) update.push(entry.seq);
  }
  const remove = [];
  for (const seq of before.keys()) if (!next.has(seq)) remove.push(seq);
  return { add, update, remove, next };
}

/** Steht die Liste ganz unten (Rest höchstens 8 px)? Dann folgt sie dem Live-Verlauf. */
export function isAtBottom(scrollTop, scrollHeight, clientHeight) {
  return !(scrollHeight - scrollTop - clientHeight > REST_PX);
}

const plainKey = ev => !!ev && !ev.isComposing && !ev.ctrlKey && !ev.altKey && !ev.shiftKey && !ev.metaKey;

/** Esc ohne Zusatztaste schließt die Detailansicht. */
export function detailKeyAction(ev) {
  return plainKey(ev) && ev.key === 'Escape' ? 'close' : null;
}

/** Pfeil links/rechts, Pos1, Ende wechseln den Reiter. */
export function tabKeyAction(ev) {
  if (!plainKey(ev)) return null;
  switch (ev.key) {
    case 'ArrowRight': return 'next';
    case 'ArrowLeft': return 'previous';
    case 'Home': return 'first';
    case 'End': return 'last';
    default: return null;
  }
}
