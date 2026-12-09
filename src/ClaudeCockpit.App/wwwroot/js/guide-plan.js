// guide-plan.js – reiner Ablauf der „Ersten Anleitung“: was fällig ist, Folgen, Zählung, Angebot, Tasten
// Zweck: Alle Entscheidungen ohne DOM, damit sie ohne Fenster testbar sind: welcher Hinweis beim Öffnen eines Fensters
//        kommt, wie eine Folge Schritte überspringt und neu zählt, was X merkt, wann das Angebot im
//        Cockpit fällig ist (EA13, EA14) und welche Taste die Blase betrifft (F6, Esc).
// Stand: 2026-12-05
import { GUIDE_SERIES, GUIDE_HINTS, GUIDE_TEXTS, hintById, fillText } from './guide-hints.js';

/** EA13: Nach so vielen Starts ohne Antwort gilt das Angebot als gesehen (gleich GuideRules.OfferLimit). */
export const OFFER_LIMIT = 3;

const OFFER_ID = 'cockpit.offer';
const WHATSNEW_ID = 'whatsnew.guide';

const allVisible = () => true;

function usable(state, enabled) {
  return enabled === true && state !== null && typeof state === 'object' && state.error !== true;
}

/** Ob der Hinweis in dieser Fassung (Version) schon gesehen ist. */
export function isSeen(state, hint) {
  const seen = state && state.seen;
  const entry = seen && typeof seen === 'object' ? seen[hint.id] : undefined;
  return !!entry && Number.isInteger(entry.v) && entry.v >= hint.v;
}

/**
 * Was beim Öffnen eines Fensters fällig ist: eine Folge (series = Kennungen) oder ein Einzelhinweis (single) oder nichts.
 * `win` 'central' oder 'agents'; das Cockpit hat keine Folge beim Öffnen (Angebot: offerView).
 */
export function atOpen(win, state, { enabled = false, hasProjects = true, visible = allVisible } = {}) {
  const none = { series: null, single: null };
  if (!usable(state, enabled)) return none;
  const ids = GUIDE_SERIES[win];
  if (!ids || win === 'cockpit') return none;
  const steps = ids.map(hintById).filter((h) => h && (hasProjects || !h.needsProjects));
  const unseen = steps.filter((h) => !isSeen(state, h));
  const anySeen = unseen.length < steps.length;
  if (!anySeen) {
    const series = unseen.map((h) => h.id).filter((id) => visible(id));
    return series.length > 0 ? { series, single: null } : none;
  }
  const next = unseen.find((h) => visible(h.id));
  if (next) return { series: null, single: next.id };
  const news = hintById(WHATSNEW_ID);
  if (win === news.win && !isSeen(state, news) && visible(news.id)) return { series: null, single: news.id };
  return none;
}

/** Folge aus Kennungen; schon beim Start fallen unsichtbare Schritte weg. */
export function createSeries(ids, visible = allVisible) {
  return { ids: ids.filter((id) => visible(id)), i: 0 };
}

/**
 * „Weiter“: rückt auf den nächsten sichtbaren Schritt vor. Unsichtbare Schritte danach fallen aus der Folge (ungemerkt),
 * so zählt „n von m“ nur echte Schritte. Gibt es keinen mehr, ist `done` wahr.
 */
export function nextStep(series, visible = allVisible) {
  const head = series.ids.slice(0, series.i + 1);
  const rest = series.ids.slice(series.i + 1).filter((id) => visible(id));
  if (rest.length === 0) return { series: { ids: head, i: series.i }, done: true };
  return { series: { ids: head.concat(rest), i: series.i + 1 }, done: false };
}

/** „2 von 4“. */
export function stepLabel(series) {
  return fillText(GUIDE_TEXTS.stepOf, { n: series.i + 1, m: series.ids.length });
}

/** X merkt den aktuellen und die übrigen Schritte der Folge (Kennung mit Version). */
export function closeItems(series) {
  const items = [];
  for (const id of series.ids.slice(series.i)) {
    const h = hintById(id);
    if (h) items.push({ id: h.id, v: h.v });
  }
  return items;
}

/** EA13/EA14: Ob das Angebot im Cockpit fällig ist und ob es die Fassung „weiter erklären“ trägt. */
export function offerView(state, enabled) {
  const no = { due: false, again: false };
  if (!usable(state, enabled)) return no;
  const offer = hintById(OFFER_ID);
  const offerState = state.offer && typeof state.offer === 'object' ? state.offer : { starts: 0, accepted: false };
  if (isSeen(state, offer)) return no;
  if (Number.isInteger(offerState.starts) && offerState.starts >= OFFER_LIMIT) return no;
  const steps = GUIDE_SERIES.cockpit.map(hintById);
  if (steps.every((h) => isSeen(state, h))) return no;
  return { due: true, again: offerState.accepted === true };
}

/** EA14: „Nein danke“ – das Angebot und die drei Schritte gelten als gesehen. */
export function noThanksItems() {
  const items = [];
  for (const id of [OFFER_ID, ...GUIDE_SERIES.cockpit]) {
    const h = hintById(id);
    if (h) items.push({ id: h.id, v: h.v });
  }
  return items;
}

/**
 * Taste der Blase: F6 und Umschalt+F6 hinein bzw. zurück (nur bei offener Blase), Esc nur in der Blase; mit Strg, Alt oder
 * Meta nichts. `ev`: { key, shiftKey, ctrlKey, altKey, metaKey }.
 */
export function guideKey(ev, { open = false, inBubble = false } = {}) {
  if (!ev || ev.ctrlKey || ev.altKey || ev.metaKey) return null;
  if (ev.key === 'F6') return open ? (inBubble ? 'leave' : 'enter') : null;
  if (ev.key === 'Escape') return open && inBubble && !ev.shiftKey ? 'close' : null;
  return null;
}

/** Die Kennungen aller Hinweise eines Fensters (für „Hinweise erneut zeigen“, Dialog). */
export function idsOfWindow(win) {
  return GUIDE_HINTS.filter((h) => h.win === win).map((h) => h.id);
}
