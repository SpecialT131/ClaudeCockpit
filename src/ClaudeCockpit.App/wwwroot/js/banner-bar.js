// banner-bar.js – Hinweisleiste über dem Terminal
// Zweck: Jede Nachricht „banner“ ({ level, text, scope? }) erscheint als schließbare Zeile oben im Terminalbereich, Stufe
//        „info“, „warn“ oder „error“. Die Leiste überlagert das Terminal und ändert seine Größe nicht.
//        createBannerList und bannerView sind rein und testbar; createBannerBar baut die Zeilen aus einer festen
//        Vorlage (createElement + textContent) und bekommt Container und Dokument als Parameter.
// Stand: 2026-12-06

import { onPress } from './dom.js';
import { setIcon } from './icons.js';
import { cockpitTexts } from './texts/cockpit.js';

/** scopes, deren Hinweise beim Neustart von Claude nicht mehr gelten (clearSession): die Hinweise der Sitzung, die
 *  Leiste „Claude wartet auf ‹n› Agenten“ und „Claude ist fertig“. */
export const SESSION_SCOPES = Object.freeze(['session', 'agents-wait', 'done']);

/** Höchstzahl allgemeiner Aktionsknöpfe je Meldung. */
export const MAX_ACTIONS = 3;

/** Höchstzahl gleichzeitig sichtbarer Meldungen. */
export const MAX_BANNERS = 5;

/** Frist eines kurzen Hinweises (notice) in ms. */
export const NOTICE_MS = 3000;

/** „error“ und „warn“ bleiben, alles andere gilt als „info“. */
export function normalizeLevel(level) {
  return level === 'error' || level === 'warn' ? level : 'info';
}

/** Namen der Symbole der Hinweisstufen in ICONS (icons.js; Tests vergleichen diese Tabelle, nicht die Zeichen). */
export const BANNER_ICONS = Object.freeze({ info: 'info', warn: 'warn', error: 'error' });

/** Knopf der Faltung: „‹n› weitere“ (zugeklappt), „Weniger“ (aufgeklappt); Namen für Bildschirmleser dazu. */
export const MORE_TEXT = count => cockpitTexts.banner.more({ count });
export const LESS_TEXT = cockpitTexts.banner.less;
const MORE_LABEL = count => cockpitTexts.banner.moreLabel({ count });
const LESS_LABEL = cockpitTexts.banner.lessLabel;
const ANNOUNCE_TEXT = text => cockpitTexts.banner.announce({ text });

/** Aktionen, die nur ausblenden: als Textknopf statt als gefüllter Knopf. */
const TEXT_ACTIONS = cockpitTexts.banner.textActions;

/** Gewicht der Stufen für die Faltung: der Stapel zeigt den neuesten der schwersten Stufe. */
const LEVEL_WEIGHT = Object.freeze({ info: 0, warn: 1, error: 2 });

/** @returns {{ level: 'info' | 'warn' | 'error', icon: string, label: string }} */
export function bannerView(level) {
  switch (normalizeLevel(level)) {
    case 'error': return { level: 'error', icon: BANNER_ICONS.error, label: cockpitTexts.banner.levelError };
    case 'warn': return { level: 'warn', icon: BANNER_ICONS.warn, label: cockpitTexts.banner.levelWarn };
    default: return { level: 'info', icon: BANNER_ICONS.info, label: cockpitTexts.banner.levelInfo };
  }
}

/**
 * Reine Verwaltung der sichtbaren Meldungen.
 * add liefert die neue Kennung (null bei leerem Text) und die Kennungen, die dafür verschwinden.
 */
export function createBannerList(max = MAX_BANNERS) {
  let nextId = 1;
  let items = []; // { id, key, scope, transient }, älteste zuerst

  /** Nimmt den ältesten kurzen Hinweis aus der Liste; liefert seine Kennung oder null. */
  function takeOldestTransient() {
    const index = items.findIndex(item => item.transient);
    return index < 0 ? null : items.splice(index, 1)[0].id;
  }

  return {
    /**
     * transient (kurzer Hinweis aus notice): ersetzt nur einen gleichen Hinweis und verdrängt bei voller Liste nur den
     * ältesten anderen Hinweis; gibt es keinen, steht er vorübergehend über der Grenze. Eine bleibende Meldung ersetzt
     * jede gleiche und verdrängt bei voller Liste zuerst einen Hinweis, sonst wie bisher die älteste Meldung.
     */
    add(level, text, scope, transient = false) {
      const body = typeof text === 'string' ? text : '';
      if (body.length === 0) return { id: null, removed: [] };
      const key = `${normalizeLevel(level)}\u0000${body}`;
      const isTransient = transient === true;
      const removed = [];
      items = items.filter(item => {
        if (item.key !== key || (isTransient && !item.transient)) return true;
        removed.push(item.id);
        return false;
      });
      if (isTransient) {
        if (items.length >= max) {
          const old = takeOldestTransient();
          if (old !== null) removed.push(old);
        }
      } else {
        while (items.length >= max) {
          const old = takeOldestTransient();
          removed.push(old !== null ? old : items.shift().id);
        }
      }
      const id = nextId++;
      items.push({ id, key, scope: typeof scope === 'string' && scope.length > 0 ? scope : null, transient: isTransient });
      return { id, removed };
    },
    remove(id) {
      const before = items.length;
      items = items.filter(item => item.id !== id);
      return items.length !== before;
    },
    ids() {
      return items.map(item => item.id);
    },
    /** Entfernt alle Meldungen mit diesem scope; liefert ihre Kennungen (ohne scope: nichts). */
    removeScope(scope) {
      if (typeof scope !== 'string' || scope.length === 0) return [];
      const removed = items.filter(item => item.scope === scope).map(item => item.id);
      items = items.filter(item => item.scope !== scope);
      return removed;
    },
  };
}

/**
 * @param {HTMLElement} container Ort der Zeilen
 * @param {Document} doc Dokument zum Erzeugen der Elemente
 * @param {{ onClosed: (trigger: Event) => void, onShowArtifact?: (key: string) => void, onShowInCentral?: (key: string) => void, oneLine?: boolean, fold?: boolean }} handlers
 *        onShowArtifact: „Anzeigen“ an einer Meldung mit showArtifact (Stufe B); onShowInCentral: „In der Zentrale“ daneben
 *        (nur mit onShowArtifact); oneLine: Text zusätzlich als Tooltip; fold (Standard true): Faltung des Stapels, nur im
 *        Cockpit (ohne look, ohne oneLine)
 */
export function createBannerBar(container, doc, handlers) {
  const list = createBannerList(Number.isInteger(handlers.max) && handlers.max > 0 ? handlers.max : MAX_BANNERS);
  const look = handlers.look && typeof handlers.look === 'object' ? handlers.look : null;
  const withClass = (base, more) => (typeof more === 'string' && more.trim() !== '' ? `${base} ${more.trim()}` : base);
  const cockpitLook = look === null;
  const fold = handlers.fold !== false && cockpitLook && handlers.oneLine !== true;
  const rows = new Map();
  const levels = new Map(); // Kennung → Stufe (für die Faltung)
  const texts = new Map(); // Kennung → Text (für die Ansage verborgener Zeilen)
  const shorts = new Set(); // Kennungen kurzer Hinweise (notice): nie gefaltet, zählen nicht in „‹n› weitere“
  const actions = new Map(); // Kennung → Knöpfe „Anzeigen“ und „In der Zentrale“
  let showArtifactOn = true;
  let expanded = false;
  let more = null; // Knopf „‹n› weitere“ (erst bei zwei Hinweisen gebaut)
  let moreText = null;
  let moreGlyph = null;
  let moreAttached = false;
  let announce = null; // verborgener Ansagetext für Zeilen, die zugeklappt verborgen hinzukommen (erst bei Bedarf gebaut)
  let announceAttached = false;

  function removeRow(id) {
    const row = rows.get(id);
    if (row) {
      row.remove();
      rows.delete(id);
    }
    levels.delete(id);
    texts.delete(id);
    shorts.delete(id);
    actions.delete(id);
  }

  /** Liegt der Fokus in dieser Zeile? */
  function holdsFocus(row) {
    return !!row && !!doc.activeElement && typeof row.contains === 'function' && row.contains(doc.activeElement);
  }

  /** Sagt eine Zeile an, die zugeklappt verborgen hinzukommt (der Stapel ist die Live-Region; eine verborgene Zeile liest
   *  niemand vor). Der Text kommt aus dem Modell der Zeile, nur als textContent. */
  function announceHidden(text) {
    if (announce === null) {
      announce = doc.createElement('span');
      announce.className = 'visually-hidden banner__announce';
    }
    announce.textContent = ANNOUNCE_TEXT(text);
    if (!announceAttached) {
      container.insertBefore(announce, container.children[0] ?? null); // vor den Zeilen: der Knopf „weitere“ bleibt der letzte
      announceAttached = true;
    }
  }

  /** Ohne Zeilen steht kein Ansagetext mehr im Stapel (sonst wäre er nie leer: .banner-stack:empty). */
  function dropAnnounce() {
    if (!announceAttached) return;
    announce.remove();
    announceAttached = false;
  }

  /** Nimmt den Knopf der Faltung heraus; lag der Fokus darauf, geht er wie bei notice über onClosed in die aktive Ansicht. */
  function detachMore() {
    if (!moreAttached) return;
    const hadFocus = doc.activeElement === more;
    more.remove();
    moreAttached = false;
    if (hadFocus) handlers.onClosed(null);
  }

  /** Baut den Knopf der Faltung beim ersten Bedarf: ein echter button nach den Zeilen. */
  function ensureMore() {
    if (more === null) {
      more = doc.createElement('button');
      more.type = 'button';
      more.className = 'button banner__more';
      moreText = doc.createElement('span');
      moreText.className = 'banner__more-text';
      moreGlyph = doc.createElement('span');
      moreGlyph.className = 'banner__more-icon';
      more.append(moreText, moreGlyph);
      onPress(more, () => {
        expanded = !expanded;
        sync();
      });
    }
    if (!moreAttached) {
      container.append(more);
      moreAttached = true;
    }
  }

  /** Zeigt je nach Zustand einen Hinweis (den neuesten der schwersten Stufe) oder alle und führt den Knopf der Faltung nach. */
  function sync() {
    if (!fold) return;
    const ids = list.ids();
    if (ids.length === 0) dropAnnounce();
    // Kurze Hinweise (notice) falten nie: immer sichtbar, nie in „‹n› weitere“.
    for (const id of ids) if (shorts.has(id)) { const row = rows.get(id); if (row) row.hidden = false; }
    const foldable = ids.filter(id => !shorts.has(id));
    if (foldable.length < 2) {
      expanded = false;
      for (const id of foldable) { const row = rows.get(id); if (row) row.hidden = false; }
      detachMore();
      return;
    }
    let shownId = null;
    let best = -1;
    for (const id of foldable) {
      const weight = LEVEL_WEIGHT[levels.get(id)] ?? 0;
      if (weight >= best) { best = weight; shownId = id; } // gleiche Stufe: der neuere
    }
    ensureMore();
    for (const id of foldable) {
      const row = rows.get(id);
      if (!row) continue;
      // Liegt der Fokus in der Zeile, bleibt sie sichtbar, bis er sie verlässt.
      row.hidden = !expanded && id !== shownId && !(!row.hidden && holdsFocus(row));
    }
    const count = foldable.length - 1;
    moreText.textContent = expanded ? LESS_TEXT : MORE_TEXT(count);
    setIcon(moreGlyph, expanded ? 'chevronUp' : 'chevronDown', { size: 'small' });
    more.setAttribute('aria-expanded', expanded ? 'true' : 'false');
    more.setAttribute('aria-label', expanded ? LESS_LABEL : MORE_LABEL(count));
  }

  /** Nimmt eine Meldung aus Liste und Anzeige (Schließen, Frist von notice). */
  function dropRow(id) {
    list.remove(id);
    removeRow(id);
    sync();
  }

  /** Entfernt die Zeilen (banner-clear, Neustart); lag der Fokus in einer davon, geht er wie bei notice über onClosed
   *  ohne Auslöser in die aktive Ansicht, nie ins Nichts. */
  function removeRows(ids) {
    const focused = doc.activeElement;
    let hadFocus = false;
    for (const id of ids) {
      const row = rows.get(id);
      if (row && focused && typeof row.contains === 'function' && row.contains(focused)) hadFocus = true;
      removeRow(id);
    }
    sync();
    if (hadFocus) handlers.onClosed(null);
  }

  /** Knopf „Anzeigen“ (Stufe B): zu, dann onShowArtifact(Schlüssel), dann der Fokus wie bei ✕. */
  function buildShow(id, key) {
    const button = doc.createElement('button');
    button.type = 'button';
    button.className = 'button banner__action';
    button.textContent = cockpitTexts.banner.show;
    button.hidden = !showArtifactOn;
    onPress(button, ev => {
      dropRow(id);
      handlers.onShowArtifact(key);
      handlers.onClosed(ev);
    });
    actions.set(id, [button]);
    return [button];
  }

  /** Knopf „In der Zentrale“: wie „Anzeigen“, zeigt und
   *  verbirgt sich mit ihm. Nur der Schlüssel geht an den Rückruf. */
  function buildShowInCentral(id, key) {
    const button = doc.createElement('button');
    button.type = 'button';
    button.className = 'button banner__action';
    button.textContent = cockpitTexts.banner.showInCentral;
    button.hidden = !showArtifactOn;
    onPress(button, ev => {
      dropRow(id);
      handlers.onShowInCentral(key);
      handlers.onClosed(ev);
    });
    actions.get(id).push(button);
    return button;
  }

  /** Allgemeine Aktionsknöpfe: Klick → Zeile zu, onAction(id, data), Fokus wie bei ✕. */
  function buildActions(id, defs) {
    const buttons = [];
    if (!Array.isArray(defs) || typeof handlers.onAction !== 'function') return buttons;
    for (const def of defs) {
      if (buttons.length >= MAX_ACTIONS) break;
      if (!def || typeof def.id !== 'string' || def.id === '' || typeof def.label !== 'string' || def.label === '') continue;
      const data = typeof def.data === 'string' ? def.data : '';
      const button = doc.createElement('button');
      button.type = 'button';
      button.className = 'button banner__action';
      button.textContent = def.label;
      onPress(button, ev => {
        dropRow(id);
        handlers.onAction(def.id, data);
        handlers.onClosed(ev);
      });
      buttons.push(button);
    }
    return buttons;
  }

  function build(id, view, text, showArtifact, actionDefs) {
    const row = doc.createElement('div');
    row.className = withClass('banner', look && look.rowClass);
    row.dataset.level = view.level;
    if (view.level === 'error') row.setAttribute('role', 'alert');

    const symbol = doc.createElement('span');
    symbol.className = withClass('banner__symbol', look && look.symbolClass);
    symbol.setAttribute('aria-hidden', 'true');
    const glyph = look && look.symbols ? look.symbols[view.level] : null;
    if (typeof glyph === 'string' && glyph !== '') symbol.textContent = glyph;
    else setIcon(symbol, view.icon);

    const label = doc.createElement('span');
    const hidden = cockpitLook || look.labelHidden === true; // im Cockpit steht die Stufe nur für Bildschirmleser
    label.className = hidden ? 'banner__label visually-hidden' : 'banner__label';
    label.textContent = hidden ? `${view.label}:` : view.label;

    const body = doc.createElement('span');
    body.className = 'banner__text';
    body.textContent = text;
    if (handlers.oneLine === true) body.title = text; // eine Zeile im Kopf des Fensters: ganzer Text im Tooltip

    const close = doc.createElement('button');
    close.type = 'button';
    close.className = withClass('icon-button banner__close', look && look.closeClass);
    close.setAttribute('aria-label', cockpitTexts.banner.closeLabel);
    close.title = cockpitTexts.banner.closeTitle;
    if (look && typeof look.closeText === 'string' && look.closeText !== '') close.textContent = look.closeText;
    else setIcon(close, 'close');
    onPress(close, ev => {
      dropRow(id);
      handlers.onClosed(ev);
    });

    const showable = typeof showArtifact === 'string' && showArtifact !== '' && typeof handlers.onShowArtifact === 'function';
    const extra = buildActions(id, actionDefs);
    let shows = [];
    if (showable) {
      shows = buildShow(id, showArtifact);
      if (typeof handlers.onShowInCentral === 'function') shows.push(buildShowInCentral(id, showArtifact));
    }
    if (cockpitLook) {
      // die erste Aktion gefüllt, Aktionen, die nur ausblenden, als Textknopf.
      let filled = false;
      for (const button of [...shows, ...extra]) {
        if (TEXT_ACTIONS.includes(button.textContent)) button.className = 'button button--text banner__action';
        else if (!filled) { button.className = 'button button--primary banner__action'; filled = true; }
      }
    }
    row.append(symbol, label, body, ...shows, ...extra, close);
    // Verlässt der Fokus eine sichtbar gehaltene Zeile, darf der gefaltete Stapel sie jetzt verbergen; wandert er
    // innerhalb der Zeile, bleibt sie.
    if (fold && typeof row.addEventListener === 'function') {
      row.addEventListener('focusout', ev => {
        const to = ev && ev.relatedTarget;
        if (to && typeof row.contains === 'function' && row.contains(to)) return;
        sync();
      });
    }
    return row;
  }

  /** Zeigt eine Meldung (transient: kurzer Hinweis); Rückgabe: ihre Kennung (null bei leerem Text). */
  function show(level, text, scope, transient, showArtifact, actionDefs) {
    const view = bannerView(level);
    const { id, removed } = list.add(view.level, text, scope, transient);
    let focusRemoved = false; // eine Zeile mit dem Fokus verschwindet (Platz für die neue)
    for (const old of removed) {
      if (fold && holdsFocus(rows.get(old))) focusRemoved = true;
      removeRow(old);
    }
    if (id === null) {
      sync();
      return null;
    }
    const row = build(id, view, text, showArtifact, actionDefs);
    rows.set(id, row);
    levels.set(id, view.level);
    texts.set(id, text);
    if (transient === true) shorts.add(id);
    // Der Knopf der Faltung bleibt der letzte (und behält seinen Fokus): neue Zeilen kommen davor.
    if (moreAttached && typeof container.insertBefore === 'function') container.insertBefore(row, more);
    else container.append(row);
    sync();
    // Eine Zeile, die zugeklappt verborgen hinzukommt, hört der Bildschirmleser sonst nie.
    if (fold && row.hidden === true) announceHidden(texts.get(id));
    // Die entfernte Zeile hatte den Fokus: der Knopf der Faltung übernimmt ihn, sonst die aktive Ansicht (nie ins Nichts).
    if (focusRemoved) {
      if (moreAttached && typeof more.focus === 'function') more.focus();
      else handlers.onClosed(null);
    }
    return id;
  }

  return {
    /** Meldung des Hosts; showArtifact = Schlüssel eines neuen Artefakts (Knopf „Anzeigen“, Stufe B). */
    show(level, text, scope, showArtifact, actionDefs) {
      show(level, text, scope, false, showArtifact, actionDefs);
    },
    /** Knöpfe „Anzeigen“ zeigen (Einstellung artifacts.inApp an) oder verbergen (aus). */
    showArtifact(on) {
      showArtifactOn = on === true;
      for (const buttons of actions.values()) for (const button of buttons) button.hidden = !showArtifactOn;
    },
    /** Kurzer Hinweis (info), der nach NOTICE_MS von selbst verschwindet; verdrängt keine bleibende Meldung. */
    notice(text) {
      const id = show('info', text, undefined, true);
      if (id === null) return;
      setTimeout(() => {
        const row = rows.get(id);
        if (!row) return; // schon geschlossen oder von einer gleichen Meldung ersetzt
        const focused = doc.activeElement;
        const hadFocus = !!focused && typeof row.contains === 'function' && row.contains(focused);
        dropRow(id);
        if (hadFocus) handlers.onClosed(null);
      }, NOTICE_MS);
    },
    /** Entfernt die Zeilen aller Meldungen mit diesem scope (banner-clear des Hosts); Fokus wie bei notice. */
    clearScope(scope) {
      removeRows(list.removeScope(scope));
    },
    /** Neustart von Claude: entfernt die Meldungen aller SESSION_SCOPES; Fokus wie bei notice. */
    clearSession() {
      removeRows(SESSION_SCOPES.flatMap(scope => list.removeScope(scope)));
    },
  };
}
