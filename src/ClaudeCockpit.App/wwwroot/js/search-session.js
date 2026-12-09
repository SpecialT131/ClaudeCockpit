// search-session.js – Suche im Verlauf mit dem Search-Addon: aktiver Treffer, Neusuche, Themenwechsel
// Zweck: createSearchSession(term, addon, options) → { next(query, incremental), previous(query), clear(), close(),
//        setColors(decorations, activeColors), onResults(callback), pointerDown(), pointerUp(), afterPointerUp() } für
//        search-bar.js (über terminal.js); releasesPointer(ev) sagt terminal.js, welche Ereignisse die linke Maustaste
//        lösen. Kein DOM: term und addon kommen als Parameter (xterm.js 6.0.0, addon-search 0.16.0), der Zeitgeber und
//        das Verwerfen des Zeilen-Caches des Addons über options, die Maustaste über pointerDown/pointerUp/afterPointerUp
//        (Jint-Tests mit Nachbauten in SearchSessionTests, mit dem echten Addon in SearchLineCacheTests).
// Stand: 2026-10-24

import { matchSegments, rangeOfSegments, sameRange, selectionLength, searchRefreshAction } from './search-highlight.js';

/** Verzögerung der nachgeholten Neusuche, wie die des Addons nach Ausgabe (ms). */
export const REFRESH_DELAY_MS = 200;

/**
 * Löst das Ereignis die linke Maustaste (→ pointerUp)? mouseup der linken Taste; eine Mausbewegung ohne linke Taste
 * und blur des Fensters, falls das mouseup nach einem Fokuswechsel ausblieb. terminal.js hängt es an mouseup und mousemove
 * am Dokument (Erfassungsphase) und an blur des Fensters.
 * @param {{ type: string, button?: number, buttons?: number } | undefined} ev
 * @returns {boolean}
 */
export function releasesPointer(ev) {
  if (!ev) return false;
  switch (ev.type) {
    case 'mouseup':
      return ev.button === 0;
    case 'mousemove':
      return (ev.buttons & 1) === 0;
    case 'blur':
      return true;
    default:
      return false;
  }
}

/**
 * @param {object} term xterm.js-Terminal: cols, buffer.active, buffer.onBufferChange, getSelectionPosition,
 *        hasSelection, select, clearSelection, onSelectionChange, onWriteParsed, onResize, registerMarker,
 *        registerDecoration
 * @param {object} addon SearchAddon: findNext, findPrevious, clearDecorations, onDidChangeResults
 * @param {{ decorations: object, activeColors: { background?: string, foreground?: string },
 *           schedule: (fn: () => void, ms: number) => unknown, cancel: (handle: unknown) => void,
 *           invalidateSearchCache?: () => void }} options invalidateSearchCache verwirft den Zeilen-Cache des Addons
 *        (terminal.js: searchCacheInvalidator; F14 (h))
 */
export function createSearchSession(term, addon, options) {
  const { schedule, cancel, invalidateSearchCache } = options;
  let decorations = options.decorations;
  let activeColors = options.activeColors || {};
  let query = '';
  let searching = false;
  let own = false;            // ein Aufruf durch die Suche selbst läuft
  let userSelection = false;  // die Auswahl stammt vom Nutzer
  let pointerHeld = false;    // linke Maustaste im Terminal gedrückt
  let pressed;                // Auswahl beim Drücken
  let pressedMarker;          // Marker an ihrer ersten Zeile, nur bei laufender Suche
  let pressedLine = 0;        // seine Zeile beim Drücken
  let pressedLength = 0;      // ihre Länge in Zellen beim Drücken
  let released = false;       // losgelassen, der Vergleich mit pressed steht aus
  let pending = false;        // Neusuche aufgeschoben (eigene Auswahl, Maustaste)
  let stale = false;          // seit der letzten Suche Ausgabe, Größenänderung oder Pufferwechsel: Zeilen-Cache veraltet
  let timer = null;
  /** Aktiver Treffer: je Zeilenstück { marker, x, width, decoration }. */
  let active = [];

  const addonFindNext = addon.findNext.bind(addon);
  const addonFindPrevious = addon.findPrevious.bind(addon);
  addon.findPrevious = (...args) => (own ? addonFindPrevious(...args) : refresh());

  addon.onDidChangeResults(() => setActive(matchSegments(term.getSelectionPosition(), term.cols)));
  term.onSelectionChange(() => {
    if (own) return;
    if (released) {           // gemeldet: Die Meldung entscheidet, der Vergleich entfällt
      released = false;
      pressed = undefined;
      disposePressedMarker();
    }
    userSelection = term.hasSelection();
    if (!userSelection) schedulePending();
  });
  // Neue Puffer (term.reset, RIS, Alternativpuffer): Die Marker des aktiven Treffers gelten nicht mehr, der vom
  // Drücken auch nicht. Der Zeilen-Cache des Addons hielte die Zeilen des
  // alten Puffers (F14 (h)).
  term.buffer.onBufferChange(() => {
    stale = true;
    clearActive();
    disposePressedMarker();
  });
  // Ausgabe und Größenänderung: Der Zeilen-Cache des Addons ist veraltet (F14 (h)). Wo das Addon von selbst neu sucht,
  // prüft die Suche außerdem eine aufgeschobene Neusuche nach: Ein Trim hebt eine Mausauswahl ganz oberhalb still auf
  // (SelectionModel.handleTrim, ohne onSelectionChange), und das Addon hat den Suchtext in der Regel vergessen. Nach einem aufgeschobenen Themenwechsel kennt es ihn
  // unter Umständen noch und sucht zusätzlich selbst, mit demselben Ergebnis.
  term.onWriteParsed(contentChanged);
  term.onResize(contentChanged);

  function contentChanged() {
    stale = true;
    catchUpIfSelectionGone();
  }

  /**
   * Unmittelbar vor jeder Suche des Addons: War seit der letzten Suche Ausgabe, eine Größenänderung oder ein
   * Pufferwechsel, den Zeilen-Cache des Addons verwerfen (F14 (h)); sonst bleibt er (Weiter/Zurück ohne Ausgabe).
   */
  function freshLineCache() {
    if (!stale) return;
    stale = false;
    invalidateSearchCache?.();
  }

  /**
   * Aufgeschoben, Taste los und keine Auswahl mehr → nachholen wie nach onSelectionChange. Bei gedrückter Taste
   * nicht: refresh schöbe wegen pointerHeld ohnehin wieder auf, und pointerUp holt nach – die Prüfung spart nur
   * Zeitgeber, die nichts täten.
   */
  function catchUpIfSelectionGone() {
    if (pending && !pointerHeld && !term.hasSelection()) schedulePending();
  }

  function disposePressedMarker() {
    pressedMarker?.dispose();
    pressedMarker = undefined;
  }

  /**
   * Ist die Auswahl seit dem Drücken gleich geblieben? Gleich ist sie an derselben absoluten Lage (auch nach Umbruch
   * und CSI L/M: Dort wandern Marker, die Auswahl nicht) oder mit demselben Anfang und derselben Länge in Zellen vom
   * Drücken: Die Auswahl des Addons (term.select, ohne selectionEnd) behält bei neuer Spaltenzahl Anfang und Länge,
   * ihr Ende rechnet finalSelectionEnd mit den Spalten von jetzt. Ebenso, wenn sie um so
   * viele Zeilen verschoben ist wie der Marker vom Drücken: Ein Trim schiebt Auswahl und Marker gleich weit nach oben,
   * ohne Meldung. Ist der Marker frei (ein Trim hat die erste Zeile der Auswahl hinausgerollt, oder u. a. ED,
   * CSI L/M, SU/SD, ein Umbruch auf mehr Spalten bzw. term.clear haben sie entfernt), zählt außer der gleichen absoluten
   * Lage bzw. demselben Anfang und derselben Länge nur noch die Spur des Trims: SelectionModel.handleTrim lässt die Auswahl des Addons mit Spalte und Länge in Zeile 0 stehen. Steht
   * sie so da, gilt sie als gleich geblieben, sonst als geändert – eine neue Mausauswahl ohne Meldung steht nur zufällig so da. Die Länge zählt in Zellen vom Drücken an (pressedLength).
   */
  function unchangedSincePress(now) {
    if (!pressed || !now) return !pressed && !now;
    const startsAt = y => now.start.x === pressed.start.x && now.start.y === y
      && selectionLength(now, term.cols) === pressedLength;
    if (sameRange(pressed, now) || startsAt(pressed.start.y)) return true;
    if (!pressedMarker) return false;
    if (pressedMarker.isDisposed) return startsAt(0);
    const shift = pressedMarker.line - pressedLine;
    return startsAt(pressed.start.y + shift) || sameRange({ start: { x: pressed.start.x, y: pressed.start.y + shift },
      end: { x: pressed.end.x, y: pressed.end.y + shift } }, now);
  }

  /**
   * Nach dem Loslassen: Weicht die Auswahl von der beim Drücken ab, stammt sie vom Nutzer – auch ohne Meldung von
   * xterm.js. Gleich geblieben (Mausmodus) → Herkunft wie vorher. Läuft gleich nach xterm.js' mouseup
   * (afterPointerUp), sonst beim nächsten Entscheid.
   */
  function settlePointer() {
    if (!released) return;
    released = false;
    const unchanged = unchangedSincePress(term.getSelectionPosition());
    pressed = undefined;
    disposePressedMarker();
    if (!unchanged) userSelection = term.hasSelection();
  }

  /** Eigener Aufruf; danach ist die Auswahl die der Suche (ein Treffer) oder keine. */
  function withOwn(fn) {
    const before = own;
    if (!before) settlePointer();
    own = true;
    try {
      return fn();
    } finally {
      own = before;
      if (!before) userSelection = false;
    }
  }

  function stopTimer() {
    if (timer !== null) cancel(timer);
    timer = null;
  }

  /** Aufgeschobene Neusuche nachholen (nicht im Tastendruck); refresh entscheidet beim Auslösen neu. */
  function schedulePending() {
    if (!pending || timer !== null) return;
    timer = schedule(() => {
      timer = null;
      if (pending) refresh();
    }, REFRESH_DELAY_MS);
  }

  function refreshAction() {
    settlePointer();
    return searchRefreshAction(term.hasSelection(), userSelection, pointerHeld);
  }

  function paint(marker, x, width) {
    const { background, foreground } = activeColors;
    if (!background || !foreground || marker.isDisposed) return undefined;
    return term.registerDecoration({
      marker, x, width, layer: 'top', backgroundColor: background, foregroundColor: foreground,
    }) || undefined;
  }

  function clearActive() {
    for (const entry of active) {
      entry.decoration?.dispose();
      entry.marker.dispose();
    }
    active = [];
  }

  function setActive(segments) {
    clearActive();
    const buffer = term.buffer.active;
    for (const segment of segments) {
      const marker = term.registerMarker(segment.row - (buffer.baseY + buffer.cursorY));
      if (!marker) continue;
      active.push({ marker, x: segment.x, width: segment.width, decoration: paint(marker, segment.x, segment.width) });
    }
  }

  function repaint() {
    for (const entry of active) {
      entry.decoration?.dispose();
      entry.decoration = paint(entry.marker, entry.x, entry.width);
    }
  }

  /** Lage des aktiven Treffers aus den Zeilen seiner Marker; unbekannt, sobald einer frei ist. */
  function activeRange() {
    if (active.some(entry => entry.marker.isDisposed)) return undefined;
    return rangeOfSegments(active.map(entry => ({ row: entry.marker.line, x: entry.x, width: entry.width })));
  }

  function selectRange(range) {
    term.select(range.start.x, range.start.y, selectionLength(range, term.cols));
  }

  /** Neusuche ohne Bildlauf, die eine eigene Auswahl und ein laufendes Ziehen stehen lässt (searchRefreshAction). */
  function refresh() {
    if (!searching || !query) return false;
    const action = refreshAction();
    if (action === 'defer') {
      pending = true;
      return false;
    }
    pending = false;
    stopTimer();
    const range = activeRange();
    return withOwn(() => {
      // Vom aktiven Treffer aus suchen: ohne Auswahl und nach einem Umbruch bzw. CSI L/M.
      if (range && !sameRange(term.getSelectionPosition(), range)) selectRange(range);
      try {
        addon.clearDecorations();
        freshLineCache();
        return addonFindPrevious(query, { incremental: true, decorations }, { noScroll: true });
      } finally {
        if (action === 'run-unselected') term.clearSelection();
      }
    });
  }

  function search(text, find) {
    searching = true;
    stopTimer();
    withOwn(() => {
      // Aufgeschobene Neusuche: bei neuem Text färbt das Addon ohnehin neu.
      if (pending && text === query) {
        if (refreshAction() === 'defer') addon.clearDecorations();
        else refresh();
      }
      pending = false;
      if (!term.hasSelection()) {
        const range = activeRange();
        if (range) selectRange(range);
      }
      query = text;
      freshLineCache();
      find();
    });
  }

  function clearSearch() {
    searching = false;
    pending = false;
    query = '';
    stopTimer();
    clearActive();
    // Ohne Suche entscheidet der Vergleich nichts: Der nächste eigene Aufruf setzt die Herkunft ohnehin.
    disposePressedMarker();
    addon.clearDecorations();
  }

  return {
    next(text, incremental) {
      search(text, () => addonFindNext(text, { incremental, decorations }));
    },
    previous(text) {
      search(text, () => addonFindPrevious(text, { decorations }));
    },
    /** Suchtext gelöscht, Leiste offen: Hervorhebungen weg, die Auswahl bleibt. */
    clear: clearSearch,
    /** Suchleiste zu: wie WT den aktiven Treffer auswählen (ControlCore::ClearSearch, GH #19358), dann aufräumen. */
    close() {
      const range = activeRange();
      if (range && !sameRange(term.getSelectionPosition(), range)) withOwn(() => selectRange(range));
      clearSearch();
    },
    /** Neue Farben (Themenwechsel): eigene Dekorationen sofort, die des Addons über refresh. */
    setColors(nextDecorations, nextActiveColors) {
      decorations = nextDecorations;
      activeColors = nextActiveColors || {};
      repaint();
      refresh();
    },
    /**
     * scrollback geändert (terminal.js, applyConfig): Ein kleinerer Verlauf kürzt die obersten Zeilen ohne Ereignis,
     * das Addon sucht nicht von selbst neu. Zeilen-Cache verwerfen und bei laufender Suche gleich neu suchen (refresh,
     * bei eigener Auswahl aufgeschoben), damit Trefferliste und Zähler stimmen.
     */
    scrollbackChanged() {
      stale = true;
      refresh();
    },
    onResults(callback) {
      addon.onDidChangeResults(callback);
    },
    /**
     * Linke Maustaste im Terminal gedrückt (terminal.js, mousedown, Erfassungsphase – vor xterm.js): Neusuchen warten
     * bis zum Loslassen. Ein noch offener Vergleich des vorigen Klicks läuft zuerst (die Auswahl ist noch die nach
     * dessen Loslassen), dann gilt die jetzige Auswahl als Stand beim Drücken, mit ihrer Länge in Zellen. Bei laufender Suche kommt ein Marker an ihre erste Zeile; er wandert
     * mit dem Trim wie die Auswahl.
     */
    pointerDown() {
      settlePointer();
      disposePressedMarker();   // mouseup verloren, erneut gedrückt: höchstens ein Marker
      pointerHeld = true;
      pressed = term.getSelectionPosition();
      pressedLength = pressed ? selectionLength(pressed, term.cols) : 0;
      if (pressed && searching) {
        const buffer = term.buffer.active;
        pressedMarker = term.registerMarker(pressed.start.y - (buffer.baseY + buffer.cursorY)) || undefined;
        pressedLine = pressedMarker ? pressedMarker.line : 0;
      }
    },
    /**
     * Maustaste los (terminal.js: releasesPointer – mouseup, Bewegung ohne Taste, blur): die Auswahl mit der beim
     * Drücken vergleichen und eine aufgeschobene Neusuche nachholen.
     */
    pointerUp() {
      if (!pointerHeld) return;
      pointerHeld = false;
      released = true;
      schedulePending();
    },
    /**
     * Nach xterm.js' eigenem mouseup (terminal.js: mouseup am Fenster, Sprudelphase – nach dem Handler von xterm.js am
     * Dokument): den Vergleich sofort ausführen. Rollt danach viel Ausgabe, bis die erste Zeile der Auswahl oben
     * aus dem Puffer fällt, ist der Marker vom Drücken frei; ein erst späterer Vergleich könnte dann nur noch die Spur
     * des Trims prüfen (Zeile 0, Spalte und Länge vom Drücken) und hielte eine ohne Meldung geänderte Mausauswahl,
     * die zufällig so dasteht, für die alte. Ohne offenen Vergleich (schon gemeldet, andere Taste) tut es nichts.
     */
    afterPointerUp() {
      settlePointer();
    },
  };
}
