// central-tasks-plan.js – Fahrplan des Bereichs „Aufgaben“ der Zentrale: die letzten und die nächsten 24 Stunden über der Liste
// Zweck: beantwortet „was lief über Nacht, was kommt heute?“ ohne Klick: links die Läufe der gezeigten Aufgaben (Strich in der
//        Farbe ihres Zustands, bei Problemen mit Symbol; ein laufender Lauf als Balken bis „jetzt“), rechts je aktiver Aufgabe ihr
//        nächster Termin (Ring). Alles, was er zeigt, steht auch in der Liste; er ist kein Bedienelement für die Tastatur.
// Stand: 2026-12-05

import { el, setAttr, setHidden } from './dom.js';
import { TASK_RUN_LOOK, dayTime, isProblemState, nextRunOf, runLook } from './central-tasks-format.js';
import { formatWhen } from './tasks-format.js';
import { formatTime, weekdayShort } from './format.js';

/** Feste Texte des Fahrplans. */
export const PLAN_TEXTS = Object.freeze({
  title: 'Fahrplan',
  legend: 'Striche: Läufe · Ringe: nächster Lauf je Aufgabe',
  now: 'jetzt',
  empty: 'Keine Läufe in den letzten 24 Stunden und keine Termine in den nächsten 24 Stunden.',
});

const MINUTE = 60000;
const HOUR = 60 * MINUTE;
const SPAN = 24 * HOUR;          // je Seite von „jetzt“
const DUE_MS = MINUTE;           // ein eben fälliger Termin steht noch bei „jetzt“
const TICK_HOURS = Object.freeze([0, 6, 12, 18]);
const RING_GAP = 12;             // ein Termin enger als das am Ring seiner Gruppe geht in ihm auf (4.4)
const RING_HALF = 5;             // Ring ohne Zahl: 10 px
const RING_N = 16;               // Ring mit Zahl: 16 px, ab zwei Ziffern eine Pille (central-tasks.css)
const DIGIT = 6;                 // geschätzte Breite einer Ziffer in Bahnschrift 600 10 px (aufgerundet)
const PILL_PAD = 10;             // Innenabstand 2 × 3 px und Rand 2 × 2 px der Pille
const RING_SPACE = 2;            // Luft zwischen zwei Ringen
const SYMBOL_GAP = 14;           // Symbol 12 px + 2 px Abstand
const SYMBOL_HALF = 6;
const BAR_MIN = 8;               // ein laufender Balken ist mindestens so lang und endet an „jetzt“
const LABELS = 3;                // nur die nächsten drei tragen Uhrzeit und Namen
const LABEL_GAP = 10;            // Abstand zwischen Beschriftungen (4.4)
const SYMBOL_LABEL_GAP = 4;      // Abstand einer Beschriftung zu einem Symbol links an „jetzt“ (sie dürfen sich nur nicht berühren)
const LABEL_SHIFT = 5;           // linksbündig beginnt sie 5 px links am Ring, rechtsbündig endet sie 5 px rechts (central-tasks.css)
const LABEL_SPACE = 4;           // zwischen Uhrzeit, Name und „+‹n›“
const NAME_CHARS = 18;
const CHAR_TIME = 7;             // geschätzte Breite eines Zeichens in time 12 (Bahnschrift, tabellarische Ziffern)
const CHAR_CAPTION = 6.5;        // geschätzte Breite eines Zeichens in caption 12
const NOW_HALF = 16;             // halbe Breite des Worts „jetzt“
const TICK_GAP = 6;
const EDGE = 12;                 // so weit dürfen Beschriftungen in den Innenabstand der Karte (16 px) ragen
const PAD_X = 16;                // Innenabstand der Karte links und rechts (central-tasks.css)
const RELATIVE = Object.freeze({ relative: true });

const isText = value => typeof value === 'string' && value !== '';
const toMs = iso => {
  if (!isText(iso)) return null;
  const ms = Date.parse(iso);
  return Number.isNaN(ms) ? null : ms;
};
const round = x => Math.round(x * 10) / 10;
const clock = ms => formatTime(new Date(ms));
const lower = value => (typeof value === 'string' ? value.toLowerCase() : '');
const compareText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const runsOf = task => (task && Array.isArray(task.runs) ? task.runs.filter(run => run && typeof run === 'object') : []);
const tasksOf = list => (Array.isArray(list) ? list.filter(task => !!task && typeof task === 'object' && isText(task.id)) : []);
const nameOf = task => (isText(task.name) ? task.name : '');
const chars = text => Array.from(text).length;
/** Höchstens NAME_CHARS Zeichen (Codepunkte), sonst gekürzt mit „…“ (zählt mit). */
const short = text => (chars(text) <= NAME_CHARS ? text : `${Array.from(text).slice(0, NAME_CHARS - 1).join('')}…`);
/** Halbe Breite eines Rings. */
const ringHalf = count => (count === 1 ? RING_HALF : Math.max(RING_N, String(count).length * DIGIT + PILL_PAD) / 2);
const minuteOf = ms => Math.floor(ms / MINUTE) * MINUTE;

/**
 * Volle Ortsstunden 00, 06, 12, 18 auf der Achse, ohne Überdeckung mit „jetzt“, der vorigen und dem Rand. Jeder Tick aus Datum und
 * fester Stunde: eine Stunde, die es nicht gibt (Umstellung um Mitternacht), entfällt, ohne die folgenden zu verschieben.
 */
function hourTicks(nowMs, width) {
  if (!(width > 0)) return [];
  const start = nowMs - SPAN;
  const end = nowMs + SPAN;
  const center = width / 2;
  const first = new Date(start);
  const out = [];
  let lastRight = -Infinity;
  let lastMs = null;
  for (let day = 0; day <= 3; day++) {
    for (const hour of TICK_HOURS) {
      const t = new Date(first.getFullYear(), first.getMonth(), first.getDate() + day, hour); // format-ok: Rechnung
      const ms = t.getTime();
      if (t.getHours() !== hour || ms < start || ms > end || ms === lastMs) continue; // format-ok: Rechnung
      lastMs = ms;
      const x = (ms - start) / (2 * SPAN) * width;
      const label = hour === 0 ? `${weekdayShort(t)} ${formatTime(t)}` : formatTime(t);
      const half = label.length * CHAR_TIME / 2;
      const fits = x - half >= -EDGE && x + half <= width + EDGE && Math.abs(x - center) >= half + NOW_HALF + TICK_GAP
        && x - half >= lastRight + TICK_GAP;
      if (fits) {
        out.push({ x: round(x), label });
        lastRight = x + half;
      }
    }
  }
  return out;
}

/** Satz für Bildschirmleser (Regeln im Kopf). */
function sentence(past, running, due, nowMs) {
  const count = past.length + running.length;
  if (count === 0 && due.length === 0) return `${PLAN_TEXTS.title}. ${PLAN_TEXTS.empty}`;
  let before = 'Letzte 24 Stunden: keine Läufe.';
  if (count > 0) {
    const known = Object.keys(TASK_RUN_LOOK);
    const counts = new Map();
    for (const p of past) if (isProblemState(p.state)) counts.set(p.state, (counts.get(p.state) ?? 0) + 1);
    const states = [...counts.keys()].sort((a, b) => {
      const ia = known.indexOf(a);
      const ib = known.indexOf(b);
      return (ia < 0 ? known.length : ia) - (ib < 0 ? known.length : ib);
    });
    const parts = states.map(state => `${counts.get(state)} ${runLook(state).word}`);
    if (running.length > 0) parts.push(`${running.length} ${running.length === 1 ? 'läuft' : 'laufen'}`);
    before = `Letzte 24 Stunden: ${count} ${count === 1 ? 'Lauf' : 'Läufe'}${parts.length > 0 ? `, davon ${parts.join(', ')}` : ''}.`;
  }
  let after = 'Keine Termine in den nächsten 24 Stunden.';
  if (due.length > 0) {
    const next = due.slice(0, LABELS).map(entry => `${dayTime(entry.iso, nowMs)} ${entry.name}`.trim());
    const rest = due.length > LABELS ? ` und ${due.length - LABELS} weitere` : '';
    after = `${due.length === 1 ? 'Nächster Lauf' : 'Nächste Läufe'}: ${next.join(', ')}${rest}.`;
  }
  return `${PLAN_TEXTS.title}. ${before} ${after}`;
}

/** Was der Fahrplan zeigt (Vertrag und Regeln im Kopf). */
export function planView(tasks, nowMs, widthPx) {
  const width = Number.isFinite(widthPx) && widthPx > 0 ? widthPx : 0;
  const start = nowMs - SPAN;
  const end = nowMs + SPAN;
  const center = width / 2;
  const pos = ms => (ms - start) / (2 * SPAN) * width;
  const list = tasksOf(tasks);

  // Vergangenheit: Striche und laufende Balken
  const past = [];
  const running = [];
  for (const task of list) {
    for (const run of runsOf(task)) {
      if (run.state === 'waiting') continue;
      const started = toMs(run.started);
      if (started === null) continue;
      const runId = isText(run.runId) ? run.runId : null;
      if (run.state === 'running') {
        const x0 = Math.min(pos(Math.min(Math.max(started, start), nowMs)), center - BAR_MIN); // endet an „jetzt“
        running.push({ x0: round(Math.max(0, x0)), x1: round(center), title: `${nameOf(task)} – läuft seit ${formatWhen(run.started, nowMs, RELATIVE)}`,
          taskId: task.id, runId });
        continue;
      }
      if (started < start) continue; // nur älter als 24 h fällt weg; ein Start nach der Minute steht bei „jetzt“
      const shown = runLook(run.state);
      past.push({ raw: pos(Math.min(started, nowMs)), state: run.state, tone: shown.tone, icon: isProblemState(run.state) ? shown.icon : null,
        title: `${nameOf(task)} – ${shown.word} – ${dayTime(run.started, nowMs)}`, taskId: task.id, runId });
    }
  }
  past.sort((a, b) => a.raw - b.raw);
  // Symbole, die sich überdecken würden, entfallen von links nach rechts: von rechts abgearbeitet bleibt das jüngste.
  let lastSymbol = Infinity;
  let symbolRight = -Infinity;
  for (let i = past.length - 1; i >= 0; i--) {
    const p = past[i];
    if (p.icon === null) continue;
    if (lastSymbol - p.raw < SYMBOL_GAP) {
      p.icon = null;
      continue;
    }
    if (lastSymbol === Infinity) symbolRight = p.raw + SYMBOL_HALF;
    lastSymbol = p.raw;
  }

  // Zukunft: je aktiver Aufgabe ihr nächster Termin in den nächsten 24 h
  const due = [];
  for (const task of list) {
    if (task.active === false) continue;
    const iso = nextRunOf(task);
    if (iso === null) continue;
    const ms = toMs(iso);
    if (ms < nowMs - DUE_MS || ms > end) continue;
    due.push({ task, iso, ms, raw: pos(Math.max(ms, nowMs)), name: nameOf(task) });
  }
  due.sort((a, b) => a.ms - b.ms || compareText(lower(a.name), lower(b.name)) || compareText(a.task.id, b.task.id));
  // Ein Termin enger als RING_GAP am Ring seiner Gruppe (Stelle des ersten) geht in ihm auf; berührt ein Ring danach den vorigen
  // (mit Zahl breiter), geht er in ihm auf – so liegen gezeigte Ringe nie enger als RING_GAP und überdecken sich nie.
  const groups = [];
  for (const entry of due) {
    const group = groups[groups.length - 1];
    if (group && entry.raw - group.raw < RING_GAP) group.items.push(entry);
    else groups.push({ items: [entry], raw: entry.raw });
    while (groups.length >= 2) {
      const a = groups[groups.length - 2];
      const b = groups[groups.length - 1];
      if (b.raw - a.raw >= ringHalf(a.items.length) + ringHalf(b.items.length) + RING_SPACE) break;
      a.items.push(...b.items);
      groups.pop();
    }
  }
  let right = symbolRight === -Infinity ? -Infinity : symbolRight + SYMBOL_LABEL_GAP;
  const endFrom = center + NOW_HALF + LABEL_GAP; // rechtsbündig nur, wenn sie rechts von „jetzt“ beginnt
  const future = groups.map((group, i) => {
    const first = group.items[0];
    let label = null;
    let name = null;
    let more = null;
    let align = null;
    if (i < LABELS && width > 0) {
      const time = clock(first.ms);
      const nameText = first.name === '' ? '' : short(first.name);
      const moreText = group.items.length > 1 ? `+${group.items.length - 1}` : '';
      const wide = time.length * CHAR_TIME + (nameText === '' ? 0 : LABEL_SPACE + chars(nameText) * CHAR_CAPTION)
        + (moreText === '' ? 0 : LABEL_SPACE + moreText.length * CHAR_CAPTION);
      const startX = group.raw - LABEL_SHIFT;
      const endX = group.raw + LABEL_SHIFT - wide;
      if (startX >= right && startX + wide <= width + EDGE) {
        align = 'start';
        right = startX + wide + LABEL_GAP;
      } else if (endX >= right && endX >= endFrom) {
        align = 'end';
        right = group.raw + LABEL_SHIFT + LABEL_GAP;
      }
      if (align !== null) {
        label = time;
        name = nameText === '' ? null : nameText;
        more = moreText === '' ? null : moreText;
      }
    }
    return { x: round(group.raw), label, name, more, align, count: group.items.length,
      title: group.items.map(entry => `${entry.name} – nächster Lauf ${dayTime(entry.iso, nowMs)}`).join('\n'), taskId: first.task.id };
  });

  return {
    ticks: hourTicks(nowMs, width),
    past: past.map(p => ({ x: round(p.raw), tone: p.tone, icon: p.icon, title: p.title, taskId: p.taskId, runId: p.runId })),
    running,
    future,
    label: sentence(past, running, due, nowMs),
    empty: past.length === 0 && running.length === 0 && due.length === 0,
  };
}

/**
 * Fahrplan im Bereich (Vertrag und Regeln im Kopf).
 * @param {HTMLElement} host #central-tasks-plan-slot
 */
export function createTasksPlan(host, { onPick = () => {}, now = () => Date.now() } = {}) {
  const empty = el('p', { className: 'wb-plan__empty', text: PLAN_TEXTS.empty });
  empty.hidden = true;
  const hours = el('div', { className: 'wb-plan__hours' });
  const marks = el('div', { className: 'wb-plan__marks' });
  const track = el('div', { className: 'wb-plan__track' }, hours, el('span', { className: 'wb-plan__now' }),
    el('span', { className: 'wb-plan__nowl', text: PLAN_TEXTS.now }), marks);
  const card = el('div', { className: 'wb-plan', attrs: { id: 'central-tasks-plan', role: 'img', 'aria-label': PLAN_TEXTS.title } },
    el('div', { className: 'wb-plan__top' }, el('span', { className: 'wb-plan__h', text: PLAN_TEXTS.title }),
      el('span', { className: 'wb-plan__legend', text: PLAN_TEXTS.legend })),
    empty, track);
  if (host && typeof host.replaceChildren === 'function') host.replaceChildren(card);

  let last = null; // { tasks: Aufgaben | null (lädt), at: gezeigte Minute }
  let drawn = null; // Signatur des gezeichneten Stands
  let measured = -1;
  let wanted = false; // central-tasks.js will den Takt (gezeigt, aktiv, nicht minimiert)
  let timer = null;

  const width = () => Math.max(0, (Number.isFinite(card.clientWidth) ? card.clientWidth : 0) - 2 * PAD_X);

  /** Eine Marke mit Lage, Tooltip und Ziel des Klicks (Aufgabe, bei Läufen auch der Lauf). */
  function mark(className, x, item, ...children) {
    const dataset = item.runId ? { task: item.taskId, run: item.runId } : { task: item.taskId };
    const node = el('span', { className, attrs: { title: item.title }, dataset }, ...children);
    node.style.setProperty('left', `${x}px`);
    return node;
  }

  function paint() {
    if (!last) return;
    const w = width();
    const loading = last.tasks === null;
    const view = planView(loading ? [] : last.tasks, last.at, w);
    const sig = JSON.stringify([loading, w, view]);
    measured = w;
    if (sig === drawn) return;
    drawn = sig;
    setAttr(card, 'aria-label', loading ? PLAN_TEXTS.title : view.label);
    setHidden(empty, loading || !view.empty);
    if (w <= 0) {
      hours.replaceChildren();
      marks.replaceChildren();
      return;
    }
    hours.replaceChildren(...view.ticks.map(tick => {
      const node = el('span', { className: 'wb-plan__hour', text: tick.label });
      node.style.setProperty('left', `${tick.x}px`);
      return node;
    }));
    const nodes = [];
    for (const p of view.past) {
      nodes.push(mark(`wb-plan__run wb-st--${p.tone}`, p.x, p,
        p.icon ? el('span', { className: 'wb-icon wb-plan__sym', attrs: { 'aria-hidden': 'true' }, text: p.icon }) : null));
    }
    for (const r of view.running) {
      const node = mark('wb-plan__bar', r.x0, r);
      node.style.setProperty('width', `${round(r.x1 - r.x0)}px`);
      nodes.push(node);
    }
    for (const f of view.future) {
      nodes.push(mark(f.count > 1 ? 'wb-plan__ring wb-plan__ring--n' : 'wb-plan__ring', f.x, f, f.count > 1 ? String(f.count) : null));
      if (f.label !== null) {
        nodes.push(mark(f.align === 'end' ? 'wb-plan__lab wb-plan__lab--end' : 'wb-plan__lab', f.x, f,
          el('span', { className: 'wb-plan__labt', text: f.label }),
          f.name ? el('span', { className: 'wb-plan__labn', text: f.name }) : null,
          f.more ? el('span', { className: 'wb-plan__labx', text: f.more }) : null));
      }
    }
    marks.replaceChildren(...nodes);
  }

  /** Der Minutentakt läuft nur, solange er gewollt ist und die Karte eine Breite hat. */
  function syncTimer() {
    if (wanted && width() > 0) {
      if (timer === null) schedule();
      return;
    }
    if (timer !== null) clearTimeout(timer);
    timer = null;
  }

  function schedule() {
    timer = setTimeout(() => {
      timer = null;
      if (!wanted || width() <= 0) return;
      if (last) {
        last = { tasks: last.tasks, at: minuteOf(now()) };
        paint();
      }
      schedule();
    }, MINUTE - (now() % MINUTE));
  }

  card.addEventListener('click', ev => {
    const target = ev && ev.target && typeof ev.target.closest === 'function' ? ev.target.closest('[data-task]') : null;
    if (!target || !card.contains(target)) return;
    onPick({ taskId: target.dataset.task, runId: target.dataset.run ?? null });
  });

  // Neue Breite (Fenster, Teilung, Containerabfrage): zur gezeigten Minute neu; wird die Karte wieder sichtbar, während der Takt
  // gewollt ist, zur jetzigen Minute (er ruhte). Ohne Breite ruht der Takt.
  if (typeof globalThis.ResizeObserver === 'function') {
    new globalThis.ResizeObserver(() => {
      const w = width();
      if (last && wanted && w > 0 && timer === null) last = { tasks: last.tasks, at: minuteOf(now()) };
      if (last && w !== measured) paint();
      syncTimer();
    }).observe(card);
  }

  return {
    draw(tasks, nowMs) {
      last = { tasks: Array.isArray(tasks) ? tasks : null, at: minuteOf(Number.isFinite(nowMs) ? nowMs : now()) };
      paint();
    },
    setTicking(on) {
      if (on !== true) {
        wanted = false;
        syncTimer();
        return;
      }
      if (!wanted) {
        wanted = true;
        if (last) {
          last = { tasks: last.tasks, at: minuteOf(now()) };
          paint();
        }
      }
      syncTimer();
    },
  };
}
