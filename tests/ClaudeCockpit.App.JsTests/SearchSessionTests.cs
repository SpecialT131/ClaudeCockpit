// SearchSessionTests.cs – Tests für search-session.js (createSearchSession): Suche mit dem Search-Addon, aktiver Treffer,
//        Themenwechsel und eigene Auswahl bei offener Suche
// Zweck: Terminal und Search-Addon sind nachgebaut, so weit die Suche sie benutzt. Das Addon verhält sich wie
//        addon-search 0.16.0 (vendor/xterm-6.0.0/addon-search.js, gelesen 2026-10-21): findNext/findPrevious färben alle
//        Treffer neu, wenn der Suchtext neu ist (cachedSearchTerm), suchen ab der Auswahl, heben sie auf, wählen den
//        Treffer mit term.select aus und melden onDidChangeResults. Wie findNextWithSelection: bei gleichem Text ab dem
//        Ende der Auswahl, sonst ab ihrem Anfang, ohne Auswahl ab dem Anfang des Puffers, vorwärts. Wie
//        findPreviousWithSelection: bei neuem bzw. vergessenem Text zuerst der erste Treffer ab dem Anfang der Auswahl
//        in derselben Zeile (vorwärts), sonst rückwärts ab dem Ende der Auswahl (Treffer, die davor enden); bei gleichem
//        Text rückwärts ab ihrem Anfang; ohne Auswahl der letzte Treffer. Umbrochene Zeilen (isWrapped) bildet der
//        Nachbau nicht nach: „dieselbe Zeile“ ist die Zeile, in der die Auswahl beginnt. Lage in Zellen: Zeile · cols +
//        Spalte. Ein leerer Suchtext hebt die Auswahl auf (_findPreviousAndSelect, isValidSearchTerm).
//        output() ist eine Ausgabe: Das Terminal meldet onWriteParsed (writeParsed), zuerst an _updateMatches des
//        Addons (beim Laden angemeldet, wie im Original auch für onResize, resized), dann an die Suche. _updateMatches
//        plant die Neusuche (200 ms), wenn ein Suchtext gemerkt ist; elapse() lässt den Zeitgeber feuern, der den
//        Suchtext erst dann liest, ihn vergisst und this.findPrevious(…, { noScroll: true }) aufruft; clearDecorations
//        hält ihn nicht an. autoRefresh() = output() + elapse().
//        Das Terminal meldet jede Änderung der Auswahl über select/clearSelection mit onSelectionChange; setSilently
//        ändert sie ohne Meldung wie xterm.js beim Ziehen und beim Klick (SelectionService._handleMouseMove,
//        _handleSingleClick), fireSelectionChange meldet sie wie beim Loslassen. Zeilen sind absolut im Puffer
//        (baseY = cursorY = 0, also registerMarker(n) → Zeile n). switchBuffer() ist ein Pufferwechsel wie bei
//        term.reset() („Neu starten“), RIS oder dem Alternativpuffer: xterm.js hebt die Auswahl auf (meldet) und
//        feuert term.buffer.onBufferChange; die Marker des alten Puffers gibt es nicht frei. trim(n) rollt einen vollen
//        Puffer um n Zeilen (lines.onTrim), ohne Meldung: Marker wandern und sind unter Zeile 0 frei (Buffer.addMarker);
//        die Auswahl wandert wie SelectionModel.handleTrim – eine über term.select (die des Addons, ohne selectionEnd)
//        bleibt mit ihrer Länge ab Zeile 0 stehen; eine Mausauswahl ganz oberhalb ist weg, sonst wandert sie mit, ihr
//        Anfang höchstens bis Zeile 0. trimLines(n) in setup verschiebt dazu die Treffer.
//        setCols(n) ändert die Spaltenzahl ohne Meldung: Eine Auswahl über term.select behält ihre Länge in Zellen
//        (finalSelectionEnd), eine Mausauswahl ihre Koordinaten; Text und Marker bricht der Nachbau nicht um.
//        clearMarkers(line) gibt die Marker einer Zeile frei wie ED bzw. CSI M (Buffer.clearMarkers, lines.onDelete);
//        eraseLine(row) in setup nimmt dazu die Treffer der Zeile weg.
//        setup({ invalidate: true }) gibt der Suche options.invalidateSearchCache; jeder Aufruf steht als 'invalidate'
//        in addon.calls (Zeilen-Cache des Addons, F14 (h); mit dem echten Addon: SearchLineCacheTests).
// Stand: 2026-10-21
namespace ClaudeCockpit.App.JsTests;

public sealed class SearchSessionTests
{
    private const string Fakes = """
        function fakeTerm(cols = 80) {
          const decorations = [];
          const markers = [];
          const selectionListeners = [];
          const bufferListeners = [];
          const writeListeners = [];
          const resizeListeners = [];
          let selection;
          let byLength = false;      // Auswahl über term.select (setSelection: Anfang und Länge, ohne selectionEnd)
          let selLength = 0;         // ihre Länge in Zellen (selectionStartLength)
          const fire = () => { for (const cb of selectionListeners) cb(); };
          /** Ende einer Auswahl aus Anfang und Länge mit den Spalten von jetzt (SelectionModel.finalSelectionEnd). */
          const endOf = (x, y, length) => {
            const last = x + length - 1;
            return { x: (last % term.cols) + 1, y: y + Math.floor(last / term.cols) };
          };
          const term = {
            cols,
            buffer: {
              active: { baseY: 0, cursorY: 0 },
              onBufferChange(cb) { bufferListeners.push(cb); return { dispose() {} }; },
            },
            getSelectionPosition() { return selection ? JSON.parse(JSON.stringify(selection)) : undefined; },
            hasSelection() { return !!selection; },
            select(col, row, length) {
              selection = { start: { x: col, y: row }, end: endOf(col, row, length) };
              byLength = true;
              selLength = length;
              fire();
            },
            clearSelection() { selection = undefined; fire(); },
            setSilently(range) { selection = range ? JSON.parse(JSON.stringify(range)) : undefined; byLength = false; },
            fireSelectionChange: fire,
            /** Neue Spaltenzahl, ohne Meldung: Eine Auswahl über term.select behält ihre Länge in Zellen
             *  (finalSelectionEnd rechnet mit den Spalten von jetzt), eine Mausauswahl ihre Koordinaten. */
            setCols(n) {
              term.cols = n;
              if (selection && byLength) selection.end = endOf(selection.start.x, selection.start.y, selLength);
            },
            /** ED bzw. CSI M an einer Zeile: deren Marker sind frei (Buffer.clearMarkers, lines.onDelete), die Auswahl bleibt. */
            clearMarkers(line) {
              for (const m of markers) if (!m.isDisposed && m.line === line) m.dispose();
            },
            /** Voller Puffer rollt um n Zeilen (lines.onTrim), ohne Meldung: wie Buffer.addMarker und SelectionModel.handleTrim. */
            trim(n) {
              for (const m of markers) if (!m.isDisposed) { m.line -= n; if (m.line < 0) m.dispose(); }
              if (!selection) return;
              const start = Math.max(0, selection.start.y - n);
              if (byLength) {                        // ohne selectionEnd: bleibt mit ihrer Länge ab Zeile 0 stehen
                selection = { start: { x: selection.start.x, y: start }, end: endOf(selection.start.x, start, selLength) };
              } else if (selection.end.y - n < 0) {  // Mausauswahl ganz oberhalb: weg
                selection = undefined;
              } else {                               // Mausauswahl: der Anfang höchstens bis Zeile 0
                selection = { start: { x: selection.start.x, y: start }, end: { x: selection.end.x, y: selection.end.y - n } };
              }
            },
            onSelectionChange(cb) { selectionListeners.push(cb); return { dispose() {} }; },
            onWriteParsed(cb) { writeListeners.push(cb); return { dispose() {} }; },
            onResize(cb) { resizeListeners.push(cb); return { dispose() {} }; },
            /** Ausgabe verarbeitet (onWriteParsed) bzw. Größe geändert (onResize): an alle in der Reihenfolge der Anmeldung. */
            writeParsed() { for (const cb of writeListeners) cb(); },
            resized() { for (const cb of resizeListeners) cb({ cols: term.cols }); },
            registerMarker(offset) {
              const marker = { line: term.buffer.active.baseY + term.buffer.active.cursorY + offset, isDisposed: false,
                dispose() { this.isDisposed = true; this.line = -1; } };
              markers.push(marker);
              return marker;
            },
            registerDecoration(options) {
              const decoration = { options, marker: options.marker, disposed: false, dispose() { this.disposed = true; } };
              decorations.push(decoration);
              return decoration;
            },
          };
          const live = () => decorations.filter(d => !d.disposed && !d.marker.isDisposed).map(d => ({
            row: d.marker.line, x: d.options.x, width: d.options.width, bg: d.options.backgroundColor,
            fg: d.options.foregroundColor, layer: d.options.layer }));
          /** Pufferwechsel (term.reset, RIS, Alternativpuffer): Auswahl weg (gemeldet), dann onBufferChange. */
          const switchBuffer = () => {
            term.clearSelection();
            for (const cb of bufferListeners) cb(term.buffer.active);
          };
          return { term, decorations, markers, live, switchBuffer };
        }

        function fakeAddon(term, matches) {
          const listeners = [];
          const at = (y, x) => y * term.cols + x;
          const startOf = m => at(m.row, m.col);
          const endOf = m => startOf(m) + m.size;
          const fire = found => {
            for (const cb of listeners) cb({ resultIndex: found ? matches.indexOf(found) : -1, resultCount: matches.length });
          };
          const addon = {
            cached: undefined, lastOptions: undefined, highlights: 0, highlightColor: undefined, calls: [], timer: null,
            onDidChangeResults(cb) { listeners.push(cb); return { dispose() {} }; },
            clearDecorations() { this.calls.push('clearDecorations'); this.highlightColor = undefined; this.cached = undefined; },
            findNext(q, options) { return this._find('next', q, options); },
            findPrevious(q, options, internal) { return this._find('previous', q, options, internal); },
            _find(direction, q, options, internal) {
              this.calls.push(direction + (internal && internal.noScroll ? ':noScroll' : ''));
              this.lastOptions = options;
              if (!q) {                              // isValidSearchTerm: Auswahl und Hervorhebungen weg
                this.highlightColor = undefined;
                term.clearSelection();
                fire(undefined);
                this.cached = q;
                return false;
              }
              if (options && options.decorations && this.cached !== q) {
                this.highlights++;
                this.highlightColor = options.decorations.matchBackground;
              }
              const sel = term.getSelectionPosition();
              term.clearSelection();
              let found;
              if (direction === 'next') {            // findNextWithSelection
                const from = !sel ? 0 : this.cached === q ? at(sel.end.y, sel.end.x) : at(sel.start.y, sel.start.x);
                found = matches.find(m => startOf(m) >= from) || matches[0];
              } else {                               // findPreviousWithSelection
                let from = Infinity;
                if (sel) {
                  from = at(sel.start.y, sel.start.x);
                  if (this.cached !== q) {
                    found = matches.find(m => m.row === sel.start.y && startOf(m) >= from);
                    from = at(sel.end.y, sel.end.x);
                  }
                }
                if (!found) found = [...matches].reverse().find(m => endOf(m) <= from) || matches[matches.length - 1];
              }
              if (found) term.select(found.col, found.row, found.size);
              fire(found);
              this.cached = q;
              return !!found;
            },
            /** _updateMatches nach Ausgabe und Größenänderung: Neusuche in 200 ms, nur mit gemerktem Suchtext und Farben. */
            _updateMatches() {
              this.timer = null;
              if (!this.cached || !this.lastOptions || !this.lastOptions.decorations) return;
              this.timer = () => {
                const q = this.cached;               // erst beim Auslösen gelesen, wie im Original
                this.cached = undefined;
                this.findPrevious(q, { ...this.lastOptions, incremental: true }, { noScroll: true });
              };
            },
            /** Ausgabe: das Terminal meldet onWriteParsed (zuerst an das Addon, dann an die Suche). */
            output() { term.writeParsed(); },
            elapse() { const fn = this.timer; this.timer = null; if (fn) fn(); },
            autoRefresh() { this.output(); this.elapse(); },
          };
          term.onWriteParsed(() => addon._updateMatches());   // wie activate des Addons: vor der Suche angemeldet
          term.onResize(() => addon._updateMatches());
          return addon;
        }

        const DARK = { matchBackground: '#1f4a7a', activeMatchBackground: '#e8c26a' };
        const LIGHT = { matchBackground: '#fff0b3', activeMatchBackground: '#b45309' };
        const DARK_ACTIVE = { background: '#e8c26a', foreground: '#0c0c0c' };
        const LIGHT_ACTIVE = { background: '#b45309', foreground: '#ffffff' };
        const MATCHES = [{ row: 0, col: 11, size: 6 }, { row: 2, col: 0, size: 6 }, { row: 5, col: 3, size: 6 }];

        function setup({ matches = MATCHES, activeColors = DARK_ACTIVE, cols = 80, invalidate = false } = {}) {
          const t = fakeTerm(cols);
          matches = matches.map(m => ({ ...m }));   // Tests dürfen sie verschieben (Umbruch)
          const addon = fakeAddon(t.term, matches);
          const timers = [];
          const session = createSearchSession(t.term, addon, {
            decorations: DARK, activeColors,
            schedule: (fn, ms) => { const timer = { fn, ms, cancelled: false }; timers.push(timer); return timer; },
            cancel: timer => { if (timer) timer.cancelled = true; },
            // Zeilen-Cache des Addons verwerfen (terminal.js: searchCacheInvalidator); jeder Aufruf steht in addon.calls.
            ...(invalidate ? { invalidateSearchCache: () => addon.calls.push('invalidate') } : {}),
          });
          const runTimers = () => { for (const timer of timers.splice(0)) if (!timer.cancelled) timer.fn(); };
          const top = () => t.live().filter(d => d.layer === 'top');
          const at = () => top().map(d => [d.row, d.x, d.width]);
          const selection = () => t.term.getSelectionPosition();
          /** Umbruch bzw. Zeilen oberhalb eingefügt: Marker und Text wandern, die Auswahl nicht (kein Ereignis). */
          const shiftLines = n => {
            for (const m of t.markers) if (!m.isDisposed) m.line += n;
            for (const m of matches) m.row += n;
          };
          /** Ausgabe rollt den vollen Puffer um n Zeilen (Trim): Auswahl, Marker und Text n Zeilen höher, ohne Meldung;
           *  Treffer oberhalb von Zeile 0 sind weg. */
          const trimLines = n => {
            t.term.trim(n);
            for (const m of matches) m.row -= n;
            for (let i = matches.length - 1; i >= 0; i--) if (matches[i].row < 0) matches.splice(i, 1);
          };
          /** ED löscht eine Zeile (_resetBufferLine): ihre Marker und Treffer sind weg, die Auswahl und alles andere bleibt. */
          const eraseLine = row => {
            t.term.clearMarkers(row);
            for (let i = matches.length - 1; i >= 0; i--) if (matches[i].row === row) matches.splice(i, 1);
          };
          return { ...t, addon, matches, session, timers, runTimers, top, at, selection, shiftLines, trimLines, eraseLine };
        }

        /** { start, end } wie term.getSelectionPosition() für einen einzeiligen Bereich. */
        const range = (y, x, width) => ({ start: { x, y }, end: { x: x + width, y } });
        """;

    private static void Check(string body) => JsModule.Load("search-session.js").Check(Fakes + "\n" + body);

    [Fact]
    public void Aktiver_Treffer_wandert_mit_Weiter_und_Zurück() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        eq(s.top(), [{ row: 0, x: 11, width: 6, bg: '#e8c26a', fg: '#0c0c0c', layer: 'top' }], 'erster Treffer, obere Ebene');
        s.session.next('Claude', false);
        eq(s.at(), [[2, 0, 6]], 'zweiter Treffer; der erste hat keine eigene Dekoration mehr');
        s.session.previous('Claude');
        eq(s.at(), [[0, 11, 6]], 'zurück');
        eq(s.markers.filter(m => !m.isDisposed).length, 1, 'alte Marker frei');
        eq(s.addon.highlights, 1, 'alle Treffer nur beim neuen Suchtext gefärbt');
        """);

    [Fact]
    public void Treffer_über_den_Zeilenumbruch() => Check("""
        const s = setup({ matches: [{ row: 3, col: 76, size: 8 }, { row: 6, col: 0, size: 8 }] });
        s.session.next('Kommando', true);
        eq(s.at(), [[3, 76, 4], [4, 0, 4]], 'zwei Zeilenstücke');
        s.addon.autoRefresh();
        eq(s.term.getSelectionPosition(), { start: { x: 76, y: 3 }, end: { x: 4, y: 4 } }, 'Auswahl = aktiver Treffer: Neusuche wie das Addon');
        eq(s.at(), [[3, 76, 4], [4, 0, 4]], 'aktiver Treffer bleibt');
        """);

    [Fact]
    public void Neusuche_nach_Ausgabe_lässt_eine_eigene_Auswahl_stehen() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.term.select(0, 1, 8);                 // Mausauswahl
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();
        eq(s.term.getSelectionPosition(), { start: { x: 0, y: 1 }, end: { x: 8, y: 1 } }, 'Auswahl bleibt');
        eq(s.addon.calls.length, calls, 'das Addon sucht nicht');
        eq(s.at(), [[0, 11, 6]], 'nur der aktive Treffer ist als Treffer hervorgehoben');
        """);

    [Fact]
    public void Aufgeschobene_Neusuche_läuft_wenn_die_eigene_Auswahl_weg_ist() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.term.select(0, 1, 8);
        s.addon.autoRefresh();
        s.term.select(0, 1, 5);                 // Auswahl ändert sich, bleibt aber eigene
        eq(s.timers.length, 0, 'solange eine eigene Auswahl besteht, nichts eingeplant');
        s.term.clearSelection();                // Klick ins Terminal
        eq(s.timers.map(t => t.ms), [200], 'Neusuche eingeplant (nicht im Tastendruck)');
        s.runTimers();
        eq(s.addon.highlights, 2, 'alle Treffer neu gefärbt');
        eq(s.term.getSelectionPosition(), undefined, 'danach wieder ohne Auswahl');
        eq(s.at(), [[0, 11, 6]], 'aktiver Treffer bleibt');
        """);

    // Fällt die eigene Auswahl nach dem Aufschieben still weg (Trim: xterm.js 6.0.0,
    // SelectionModel.handleTrim → clearSelection am Modell, ohne onSelectionChange), sucht das Addon nicht mehr von
    // selbst – aufgeschoben aus seinem Zeitgeber, hat es den Suchtext vergessen. Die Suche prüft darum bei aufgeschobener
    // Neusuche nach jeder Ausgabe und Größenänderung (wo das Addon von selbst suchen würde), ob die Auswahl weg ist, und
    // holt die Neusuche nach. Block h: bei gedrückter Taste erst nach dem Loslassen.
    [Fact]
    public void Aufgeschobene_Neusuche_läuft_wenn_ein_Trim_die_eigene_Auswahl_still_aufhebt() => Check("""
        const own = x => {                      // eigene Mausauswahl in Zeile 1, beim Loslassen gemeldet
          x.session.pointerDown();
          x.term.setSilently(range(1, 0, 8));
          x.session.pointerUp();
          x.term.fireSelectionChange();
          x.session.afterPointerUp();
        };
        const s = setup();
        const seen = [];
        s.session.onResults(r => seen.push([r.resultIndex, r.resultCount]));
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv „2 von 3“: Zeile 2
        own(s);
        s.addon.autoRefresh();                  // Ausgabe: Neusuche aufgeschoben, das Addon hat den Suchtext vergessen
        s.addon.autoRefresh();
        eq(s.timers.length, 0, 'solange die eigene Auswahl besteht, nichts eingeplant');
        const highlights = s.addon.highlights;
        s.trimLines(2);                         // Ausgabe rollt den vollen Puffer: die Auswahl fällt oben hinaus
        eq(s.selection(), undefined, 'xterm.js hat die Auswahl still aufgehoben');
        s.addon.autoRefresh();                  // weitere Ausgabe
        eq(s.timers.map(t => t.ms), [200], 'Neusuche eingeplant, wie das Addon 200 ms nach der Ausgabe');
        s.runTimers();
        eq(s.addon.highlights, highlights + 1, 'das Addon sucht und färbt neu');
        eq(s.selection(), undefined, 'danach ohne Auswahl: Enter und Strg+C gehen weiter an Claude');
        eq(s.at(), [[0, 0, 6]], 'derselbe Treffer bleibt aktiv, an seiner neuen Lage');
        eq(seen.slice(-1), [[0, 2]], 'Zähler folgt: „1 von 2“ (der erste Treffer ist hinausgerollt)');
        s.addon.autoRefresh();
        eq(s.addon.highlights, highlights + 2, 'Hervorhebungen folgen wieder der Ausgabe');

        const g = setup();                      // Fenster schmaler: der Umbruch kürzt den vollen Puffer (Buffer._reflowSmaller)
        g.session.next('Claude', true);
        g.session.next('Claude', false);
        own(g);
        g.addon.autoRefresh();                  // aufgeschoben
        g.trimLines(2);
        g.term.resized();                       // nur die Spaltenzahl: SelectionService hebt erst bei neuer Zeilenzahl gemeldet auf
        eq(g.timers.map(t => t.ms), [200], 'auch nach einer Größenänderung eingeplant');
        g.runTimers();
        eq(g.addon.highlights, 2, 'das Addon sucht und färbt neu');

        const h = setup();                      // Taste gedrückt (K3 der Nachprüfung der Fix-Runde)
        h.session.next('Claude', true);
        h.session.next('Claude', false);
        own(h);
        h.addon.autoRefresh();                  // aufgeschoben
        h.session.pointerDown();                // Klick auf die eigene Auswahl, Taste bleibt gedrückt
        h.trimLines(2);                         // die Auswahl fällt still oben hinaus
        h.addon.output();                       // Ausgabe bei gedrückter Taste
        h.addon.output();
        eq(h.timers.length, 0, 'Taste gedrückt: nichts eingeplant (refresh schöbe ohnehin auf)');
        h.session.pointerUp();
        h.session.afterPointerUp();
        eq(h.timers.map(t => t.ms), [200], 'nach dem Loslassen genau eine Neusuche eingeplant');
        h.runTimers();
        eq(h.addon.highlights, 2, 'das Addon sucht und färbt neu');
        eq(h.selection(), undefined, 'danach ohne Auswahl');
        """);

    [Fact]
    public void Neusuche_ohne_Auswahl_behält_den_aktiven_Treffer() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv: Zeile 2
        s.term.clearSelection();                // Klick ins Terminal
        eq(s.timers.length, 0, 'nichts aufgeschoben, nichts eingeplant');
        s.addon.autoRefresh();
        eq(s.term.getSelectionPosition(), undefined, 'keine neue Auswahl: Enter und Strg+C gehen weiter an Claude');
        eq(s.at(), [[2, 0, 6]], 'aktiver Treffer bleibt (das Addon nähme sonst den letzten)');
        eq(s.addon.highlights, 2, 'alle Treffer neu gefärbt');
        """);

    [Fact]
    public void Neusuche_wenn_die_Auswahl_der_aktive_Treffer_ist() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.addon.autoRefresh();
        eq(s.term.getSelectionPosition(), { start: { x: 11, y: 0 }, end: { x: 17, y: 0 } }, 'Treffer bleibt ausgewählt');
        eq(s.addon.highlights, 2, 'neu gefärbt');
        eq(s.addon.calls.slice(-2), ['clearDecorations', 'previous:noScroll'], 'ohne Bildlauf');
        """);

    [Fact]
    public void Themenwechsel_färbt_alle_Treffer_und_den_aktiven_neu() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv und ausgewählt: Zeile 2
        s.session.setColors(LIGHT, LIGHT_ACTIVE);
        eq(s.addon.highlightColor, '#fff0b3', 'Treffer des Addons in den neuen Farben');
        eq(s.addon.lastOptions.decorations, LIGHT, 'auch für die nächste Neusuche des Addons');
        eq(s.top(), [{ row: 2, x: 0, width: 6, bg: '#b45309', fg: '#ffffff', layer: 'top' }], 'aktiver Treffer neu gefärbt');
        eq(s.term.getSelectionPosition(), { start: { x: 0, y: 2 }, end: { x: 6, y: 2 } }, 'Auswahl wie vorher');
        s.addon.autoRefresh();
        eq(s.addon.highlightColor, '#fff0b3', 'Neusuche nach Ausgabe behält die neuen Farben');
        """);

    [Fact]
    public void Themenwechsel_bei_eigener_Auswahl_färbt_nicht_die_Auswahl() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv: Zeile 0
        s.term.select(0, 1, 8);
        s.session.setColors(LIGHT, LIGHT_ACTIVE);
        eq(s.top().map(d => [d.row, d.x, d.width, d.bg]), [[0, 11, 6, '#b45309']], 'aktiver Treffer neu gefärbt, die Auswahl nicht');
        eq(s.term.getSelectionPosition(), { start: { x: 0, y: 1 }, end: { x: 8, y: 1 } }, 'Auswahl bleibt');
        eq(s.addon.highlightColor, '#1f4a7a', 'Treffer des Addons warten, bis die Auswahl weg ist');
        s.term.clearSelection();
        s.runTimers();
        eq(s.addon.highlightColor, '#fff0b3', 'dann neu gefärbt');
        eq(s.term.getSelectionPosition(), undefined, 'ohne Auswahl');
        eq(s.at(), [[0, 11, 6]], 'aktiver Treffer bleibt');
        """);

    [Fact]
    public void Weiter_ohne_Auswahl_setzt_beim_aktiven_Treffer_fort() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv: Zeile 2
        s.term.clearSelection();                // Klick ins Terminal
        s.session.next('Claude', false);
        eq(s.at(), [[5, 3, 6]], 'dritter Treffer statt wieder des ersten');
        s.term.clearSelection();
        s.session.previous('Claude');
        eq(s.at(), [[2, 0, 6]], 'zurück zum zweiten');
        """);

    [Fact]
    public void Weiter_bevor_die_aufgeschobene_Neusuche_lief() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv: Zeile 0
        s.term.select(0, 1, 8);
        s.addon.autoRefresh();                  // aufgeschoben; das Addon hat den Suchtext vergessen
        s.term.clearSelection();                // Neusuche eingeplant, läuft noch nicht
        s.session.next('Claude', false);
        eq(s.at(), [[2, 0, 6]], 'weiter zum zweiten Treffer, nicht wieder der erste');
        eq(s.timers.every(t => t.cancelled), true, 'eingeplante Neusuche entfällt');
        eq(s.addon.highlights, 2, 'Treffer neu gefärbt');
        """);

    [Fact]
    public void Weiter_mit_eigener_Auswahl_nach_aufgeschobenem_Themenwechsel() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv: Zeile 0
        s.term.select(0, 3, 4);                 // eigene Auswahl in Zeile 3
        s.session.setColors(LIGHT, LIGHT_ACTIVE);
        s.session.next('Claude', false);
        eq(s.addon.highlightColor, '#fff0b3', 'Treffer in den neuen Farben');
        eq(s.at(), [[5, 3, 6]], 'nächster Treffer ab der eigenen Auswahl');
        """);

    [Fact]
    public void Ohne_Farben_für_den_aktiven_Treffer_bleibt_seine_Lage_gemerkt() => Check("""
        const s = setup({ activeColors: {} });
        s.session.next('Claude', true);
        s.session.next('Claude', false);
        eq(s.top(), [], 'keine eigene Dekoration');
        s.term.clearSelection();
        s.session.next('Claude', false);
        eq(s.term.getSelectionPosition(), { start: { x: 3, y: 5 }, end: { x: 9, y: 5 } }, 'weiter ab dem gemerkten Treffer');
        """);

    [Fact]
    public void Schließen_räumt_auf() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.term.select(0, 1, 8);
        s.addon.autoRefresh();                  // aufgeschoben
        s.session.close();
        eq(s.top(), [], 'keine eigene Dekoration');
        eq(s.markers.every(m => m.isDisposed), true, 'Marker frei');
        eq(s.addon.calls.slice(-1), ['clearDecorations'], 'Addon räumt seine Hervorhebungen weg');
        s.term.clearSelection();
        eq(s.timers.length, 0, 'nichts nachzuholen');
        """);

    [Fact]
    public void Leeres_Suchfeld_räumt_auf_und_lässt_die_Auswahl_stehen() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv: Zeile 0
        s.term.select(0, 1, 8);                 // eigene Auswahl
        s.addon.autoRefresh();                  // aufgeschoben
        s.session.clear();                      // Suchtext gelöscht, Leiste bleibt offen (WT: _SearchChanged, kein ClearSearch)
        eq(s.selection(), range(1, 0, 8), 'Auswahl bleibt');
        eq(s.top(), [], 'keine eigene Dekoration');
        eq(s.markers.every(m => m.isDisposed), true, 'Marker frei');
        eq(s.addon.calls.slice(-1), ['clearDecorations'], 'Addon räumt seine Hervorhebungen weg');
        s.term.clearSelection();
        eq(s.timers.length, 0, 'nichts nachzuholen');
        """);

    // Ob die Auswahl die eigene des Nutzers ist, folgt aus den Ereignissen, nicht aus einem Lagevergleich. Marker
    // wandern beim Umbruch und bei CSI L/M, die Auswahl nicht (xterm.js 6.0.0: Buffer.addMarker, SelectionModel).
    // Die Neusuche setzt beim aktiven Treffer fort (Lage aus den Markern), nicht an der veralteten
    // Auswahl – derselbe Treffer bleibt aktiv, der Zähler springt nicht.
    [Fact]
    public void Neusuche_nach_Umbruch_sucht_wenn_die_Auswahl_vom_Addon_stammt() => Check("""
        const s = setup();
        const seen = [];
        s.session.onResults(r => seen.push([r.resultIndex, r.resultCount]));
        s.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 0
        s.shiftLines(2);                        // Fenster schmaler: Text und Marker zwei Zeilen tiefer, Auswahl nicht
        s.addon.autoRefresh();
        eq(s.addon.highlights, 2, 'das Addon sucht und färbt neu');
        eq(s.selection(), range(2, 11, 6), 'derselbe Treffer ist ausgewählt, an seiner neuen Lage');
        eq(s.at(), [[2, 11, 6]], 'derselbe Treffer bleibt aktiv');
        eq(seen.slice(-1), [[0, 3]], 'Zähler unverändert „1 von 3“');
        s.addon.autoRefresh();
        eq(s.addon.highlights, 3, 'Hervorhebungen folgen weiter der Ausgabe');
        eq(s.at(), [[2, 11, 6]], 'der Treffer bleibt aktiv');

        const m = setup();
        const mSeen = [];
        m.session.onResults(r => mSeen.push([r.resultIndex, r.resultCount]));
        m.session.next('Claude', true);
        m.session.next('Claude', false);        // aktiv „2 von 3“: Zeile 2
        m.shiftLines(2);                        // der erste Treffer steht jetzt in der alten Zeile 2
        m.addon.autoRefresh();
        eq(m.at(), [[4, 0, 6]], 'mittlerer Treffer bleibt aktiv (nicht der erste in der alten Zeile)');
        eq(mSeen.slice(-1), [[1, 3]], 'Zähler bleibt „2 von 3“');
        """);

    [Fact]
    public void Eigene_Auswahl_bleibt_auch_nach_Umbruch_stehen() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.term.select(0, 1, 8);                 // eigene Auswahl
        s.shiftLines(2);
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();
        eq(s.addon.calls.length, calls, 'das Addon sucht nicht');
        eq(s.selection(), range(1, 0, 8), 'Auswahl bleibt');
        """);

    [Fact]
    public void Nach_Weiter_mit_eigener_Auswahl_folgt_die_Neusuche_wieder_der_Ausgabe() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv: Zeile 0
        s.term.select(0, 1, 8);                 // eigene Auswahl
        s.session.next('Claude', false);        // Weiter ab der eigenen Auswahl: das Addon wählt einen Treffer aus
        eq(s.selection(), range(2, 0, 6), 'Treffer nach der eigenen Auswahl');
        const highlights = s.addon.highlights;
        s.addon.autoRefresh();
        eq(s.addon.highlights, highlights + 1, 'die Auswahl ist wieder die der Suche: die Neusuche läuft');
        eq(s.selection(), range(2, 0, 6), 'Treffer bleibt ausgewählt');
        """);

    [Fact]
    public void Neusuche_wartet_während_der_Nutzer_mit_der_Maus_markiert() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 0
        s.session.pointerDown();                // linke Maustaste im Terminal
        s.term.setSilently(range(3, 0, 7));     // Ziehen: xterm.js meldet die Auswahl erst beim Loslassen
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();
        eq(s.addon.calls.length, calls, 'das Addon sucht nicht (es höbe die Auswahl auf und bräche das Ziehen ab)');
        eq(s.selection(), range(3, 0, 7), 'Auswahl bleibt');
        s.session.pointerUp();                  // Loslassen …
        s.term.fireSelectionChange();           // … dann meldet xterm.js die Auswahl
        s.runTimers();
        eq(s.addon.calls.length, calls, 'eigene Auswahl: weiter aufgeschoben');
        eq(s.selection(), range(3, 0, 7), 'Auswahl bleibt nach dem Loslassen');
        s.term.clearSelection();                // Klick ins Terminal
        s.runTimers();
        eq(s.addon.highlights, 2, 'nachgeholt, sobald die Auswahl weg ist');
        eq(s.at(), [[0, 11, 6]], 'aktiver Treffer bleibt');
        """);

    [Fact]
    public void Neusuche_wartet_solange_die_Maustaste_ohne_Bewegung_gedrückt_ist() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.session.pointerDown();
        s.term.setSilently(undefined);          // Klick: xterm.js hebt die Auswahl still auf (_handleSingleClick)
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();
        eq(s.selection(), undefined, 'keine Auswahl gesetzt (term.select bräche den Klick ab)');
        eq(s.addon.calls.length, calls, 'das Addon sucht nicht');
        s.session.pointerUp();                  // Loslassen ohne Meldung von xterm.js
        eq(s.timers.map(t => t.ms), [200], 'nach dem Loslassen nachgeholt');
        s.runTimers();
        eq(s.addon.highlights, 2, 'neu gefärbt');
        eq(s.selection(), undefined, 'danach ohne Auswahl');
        eq(s.at(), [[0, 11, 6]], 'aktiver Treffer bleibt');
        """);

    // xterm.js meldet eine Mausauswahl nicht, wenn sie der zuletzt gemeldeten gleicht
    // (_fireEventIfSelectionChanged vergleicht mit _oldSelectionStart/_oldSelectionEnd; clearSelection führt diese nicht
    // nach). Die Herkunft nach einem Linksklick folgt darum auch aus dem Vergleich der Auswahl vor und nach dem Klick.
    [Fact]
    public void Dieselbe_Mausauswahl_nach_Kopieren_bleibt_eine_eigene_Auswahl() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 0
        s.session.pointerDown();
        s.term.setSilently(range(1, 0, 8));     // ein Wort ziehen …
        s.session.pointerUp();
        s.term.fireSelectionChange();           // … beim Loslassen meldet xterm.js es
        s.term.clearSelection();                // Strg+C: kopiert und hebt auf (meldet)
        s.session.pointerDown();
        s.term.setSilently(range(1, 0, 8));     // dasselbe Wort zellgenau: xterm.js meldet nichts
        s.session.pointerUp();
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();
        eq(s.selection(), range(1, 0, 8), 'die Auswahl bleibt (Strg+C kopiert das Wort, nicht einen Treffer)');
        eq(s.addon.calls.length, calls, 'das Addon sucht nicht');
        s.term.clearSelection();                // Klick ins Terminal
        s.runTimers();
        eq(s.addon.highlights, 2, 'nachgeholt, sobald die Auswahl weg ist');
        eq(s.at(), [[0, 11, 6]], 'aktiver Treffer bleibt');

        const b = setup();
        b.session.next('Claude', true);
        b.session.pointerDown();
        b.term.setSilently(range(1, 0, 8));
        b.session.pointerUp();
        b.term.fireSelectionChange();
        b.term.clearSelection();                // Strg+C
        b.session.pointerDown();
        b.term.setSilently(range(1, 0, 8));     // dasselbe Wort, ohne Meldung
        b.session.pointerUp();
        b.session.pointerDown();                // gleich danach ein Klick im Mausmodus (Auswahl bleibt)
        b.session.pointerUp();
        const bCalls = b.addon.calls.length;
        b.addon.autoRefresh();
        eq(b.selection(), range(1, 0, 8), 'zweiter Klick ohne Änderung: die Auswahl bleibt eine eigene');
        eq(b.addon.calls.length, bCalls, 'das Addon sucht nicht');
        """);

    [Fact]
    public void Klick_ohne_Änderung_der_Auswahl_lässt_ihre_Herkunft_stehen() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 0
        s.session.pointerDown();                // Mausmodus: der Klick geht an Claude, die Auswahl bleibt
        s.session.pointerUp();
        s.addon.autoRefresh();
        eq(s.addon.highlights, 2, 'weiter die Auswahl des Addons: die Neusuche läuft');
        eq(s.selection(), range(0, 11, 6), 'Treffer bleibt ausgewählt');
        s.term.select(0, 1, 8);                 // eigene Auswahl (gemeldet)
        s.session.pointerDown();
        s.session.pointerUp();
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();
        eq(s.addon.calls.length, calls, 'weiter eine eigene Auswahl: das Addon sucht nicht');
        eq(s.selection(), range(1, 0, 8), 'eigene Auswahl bleibt');

        const n = setup();
        n.session.next('Claude', true);         // aktiv: Zeile 0
        n.session.pointerDown();                // Klick ohne Änderung der Auswahl
        n.session.pointerUp();
        n.session.next('Claude', false);        // F3 im Suchfeld: das Addon wählt Zeile 2 aus
        const highlights = n.addon.highlights;
        n.addon.autoRefresh();
        eq(n.addon.highlights, highlights + 1, 'die Auswahl des Addons gilt nicht als geänderte Mausauswahl: die Neusuche läuft');
        eq(n.selection(), range(2, 0, 6), 'Treffer bleibt ausgewählt');
        """);

    // Rollt eine Ausgabe den vollen Puffer oben hinaus (Trim; Zeilenvorschub in der
    // letzten Zeile, wenn der Rollbereich in der ersten Zeile beginnt), wandern Auswahl und Marker still nach oben (xterm.js 6.0.0:
    // SelectionModel.handleTrim, Buffer.addMarker). Der Vergleich nach dem Klick rechnet die Verschiebung über einen
    // Marker an der ersten Zeile der Auswahl heraus. Hauptfall im Betrieb: Der Trim fällt in die gedrückte
    // Taste, verglichen wird gleich nach xterm.js' mouseup (afterPointerUp), entschieden bei der nachgeholten Neusuche.
    [Fact]
    public void Trim_während_der_Taste_nach_Klick_ohne_Änderung_lässt_die_Herkunft_stehen() => Check("""
        const M = [{ row: 1, col: 11, size: 6 }, { row: 3, col: 0, size: 6 }, { row: 6, col: 3, size: 6 }];
        const live = x => x.markers.filter(m => !m.isDisposed).length;
        const s = setup({ matches: M });
        const seen = [];
        s.session.onResults(r => seen.push([r.resultIndex, r.resultCount]));
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv und vom Addon ausgewählt: Zeile 3
        s.session.pointerDown();                // Mausmodus: der Klick geht an Claude, die Auswahl bleibt
        s.trimLines(1);                         // Ausgabe rollt bei gedrückter Taste: Auswahl, Marker und Text eine Zeile höher
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();                  // Neusuche des Addons, während die Taste noch gedrückt ist
        eq(s.addon.calls.length, calls, 'Taste gedrückt: das Addon sucht nicht, die Neusuche ist aufgeschoben');
        s.session.pointerUp();                  // Loslassen (Erfassungsphase, vor xterm.js)
        s.session.afterPointerUp();             // nach xterm.js' mouseup: Vergleich, der Trim ist herausgerechnet
        eq(live(s), 1, 'der Marker vom Drücken ist frei, nur der des aktiven Treffers bleibt');
        const highlights = s.addon.highlights;
        s.runTimers();                          // Entscheid: die aufgeschobene Neusuche
        eq(s.addon.highlights, highlights + 1, 'die Auswahl des Addons gilt nicht als eigene: die Neusuche läuft');
        eq(s.selection(), range(2, 0, 6), 'derselbe Treffer bleibt ausgewählt, an seiner neuen Lage');
        eq(s.at(), [[2, 0, 6]], 'derselbe Treffer bleibt aktiv');
        eq(seen.slice(-1), [[1, 3]], 'Zähler bleibt „2 von 3“');
        s.addon.autoRefresh();
        eq(s.addon.highlights, highlights + 2, 'Hervorhebungen folgen weiter der Ausgabe');

        const o = setup({ matches: M });
        o.session.next('Claude', true);
        o.term.select(0, 4, 8);                 // eigene Auswahl (gemeldet)
        o.session.pointerDown();                // Klick ohne Änderung
        o.trimLines(1);                         // Trim bei gedrückter Taste
        o.session.pointerUp();
        o.session.afterPointerUp();
        const oCalls = o.addon.calls.length;
        o.addon.autoRefresh();
        eq(o.addon.calls.length, oCalls, 'weiter eine eigene Auswahl: das Addon sucht nicht');
        eq(o.selection(), range(3, 0, 8), 'eigene Auswahl bleibt, eine Zeile höher');
        """);

    // Geht das mouseup verloren (Fokuswechsel bei gedrückter Taste), löst blur des Fensters
    // oder eine Mausbewegung ohne linke Taste die Taste; afterPointerUp
    // kommt dann nicht. Verglichen wird erst beim nächsten Entscheid (refresh, eigener Aufruf, nächstes Drücken) – ein
    // Trim zwischen Loslassen und Vergleich ist ebenso herausgerechnet. Block r: Wird das Fenster bis dahin schmaler,
    // kürzt der Umbruch den vollen Puffer (Buffer._reflowSmaller → Trim) und der Marker vom Drücken wird frei; die
    // Auswahl des Addons trägt die Spur des Trims mit ihrer Länge in Zellen vom Drücken, nicht mit der Länge, die ihre Lage beim Drücken mit der neuen Spaltenzahl hätte.
    [Fact]
    public void Ersatzweg_Trim_vor_dem_späten_Vergleich_lässt_die_Herkunft_stehen() => Check("""
        const M = [{ row: 1, col: 11, size: 6 }, { row: 3, col: 0, size: 6 }, { row: 6, col: 3, size: 6 }];
        const live = x => x.markers.filter(m => !m.isDisposed).length;
        const s = setup({ matches: M });
        const seen = [];
        s.session.onResults(r => seen.push([r.resultIndex, r.resultCount]));
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv und vom Addon ausgewählt: Zeile 3
        s.session.pointerDown();                // Mausmodus: der Klick geht an Claude, die Auswahl bleibt
        s.session.pointerUp();                  // Taste über blur gelöst (Alt+Tab bei gedrückter Taste), kein afterPointerUp
        s.trimLines(1);                         // Ausgabe rollt vor dem Vergleich: Auswahl, Marker und Text eine Zeile höher
        const highlights = s.addon.highlights;
        s.addon.autoRefresh();                  // Entscheid: erst die Neusuche vergleicht (refresh → settlePointer)
        eq(s.addon.highlights, highlights + 1, 'die Auswahl des Addons gilt nicht als eigene: die Neusuche läuft');
        eq(s.selection(), range(2, 0, 6), 'derselbe Treffer bleibt ausgewählt, an seiner neuen Lage');
        eq(s.at(), [[2, 0, 6]], 'derselbe Treffer bleibt aktiv');
        eq(seen.slice(-1), [[1, 3]], 'Zähler bleibt „2 von 3“');
        eq(live(s), 1, 'der Marker vom Drücken ist frei, nur der des aktiven Treffers bleibt');
        s.addon.autoRefresh();
        eq(s.addon.highlights, highlights + 2, 'Hervorhebungen folgen weiter der Ausgabe');

        const o = setup({ matches: M });
        o.session.next('Claude', true);
        o.term.select(0, 4, 8);                 // eigene Auswahl (gemeldet)
        o.session.pointerDown();                // Klick ohne Änderung
        o.session.pointerUp();                  // Taste über eine Bewegung ohne Taste gelöst, kein afterPointerUp
        o.trimLines(1);
        const calls = o.addon.calls.length;
        o.addon.autoRefresh();
        eq(o.addon.calls.length, calls, 'weiter eine eigene Auswahl: das Addon sucht nicht');
        eq(o.selection(), range(3, 0, 8), 'eigene Auswahl bleibt, eine Zeile höher');

        const r = setup({ matches: [{ row: 1, col: 76, size: 8 }, { row: 4, col: 0, size: 6 }, { row: 7, col: 3, size: 6 }] });
        r.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeilen 1–2 (umbrochen), 8 Zellen
        r.session.pointerDown();                // Mausmodus: Klick ohne Änderung, Marker an Zeile 1
        r.session.pointerUp();                  // Taste über blur gelöst, kein afterPointerUp
        r.term.setCols(78);                     // Fenster schmaler: die Auswahl des Addons behält ihre 8 Zellen …
        r.trimLines(2);                         // … und der Umbruch kürzt den vollen Puffer: der Marker ist frei
        eq(r.selection(), { start: { x: 76, y: 0 }, end: { x: 6, y: 1 } }, 'die Auswahl des Addons steht mit ihrer Länge in Zeile 0');
        const rHighlights = r.addon.highlights;
        r.term.resized();                       // Größenänderung gemeldet: das Addon plant seine Neusuche
        r.addon.elapse();                       // Entscheid: der späte Vergleich
        eq(r.addon.highlights, rHighlights + 1, 'die Auswahl des Addons gilt nicht als eigene: die Neusuche läuft');
        eq(r.at().length, 1, 'wieder ein aktiver Treffer');
        """);

    // Ändert sich auf dem Ersatzweg bis zum Vergleich nur die Spaltenzahl, rechnet
    // finalSelectionEnd das Ende der Auswahl des Addons (term.select, ohne selectionEnd) mit den Spalten von jetzt;
    // reicht sie bei alter oder neuer Breite über den rechten Rand, steht ihr Ende anders da. Gleicher Anfang und gleiche
    // Länge in Zellen vom Drücken gelten darum als gleich (die Spur des Trims ist der Sonderfall in Zeile 0). x3: schmaler,
    // umbrochen; x4: schmaler, einzeilig bis zum rechten Rand; x2: breiter, und der Umbruch gibt den Marker vom Drücken
    // frei (reflowLargerCreateNewLayout, die Zeile des Treffers war eine Fortsetzungszeile).
    [Fact]
    public void Ersatzweg_neue_Spaltenzahl_lässt_die_Herkunft_der_Auswahl_des_Addons_stehen() => Check("""
        const decide = (x, cols, freeMarker) => {
          x.session.next('Claude', true);       // aktiv und vom Addon ausgewählt: Zeile 1
          x.session.pointerDown();              // Mausmodus: Klick ohne Änderung, Marker an Zeile 1
          x.session.pointerUp();                // Taste über blur gelöst, kein afterPointerUp
          x.term.setCols(cols);                 // nur die Spaltenzahl ändert sich, kein Trim
          if (freeMarker) x.term.clearMarkers(1);
          const highlights = x.addon.highlights;
          x.term.resized();                     // Größenänderung gemeldet: das Addon plant seine Neusuche
          x.addon.elapse();                     // Entscheid: der späte Vergleich
          return x.addon.highlights - highlights;
        };
        const x3 = setup({ matches: [{ row: 1, col: 76, size: 8 }, { row: 4, col: 0, size: 6 }] });
        eq(decide(x3, 78, false), 1, 'schmaler, umbrochen: die Auswahl des Addons gilt nicht als eigene, die Neusuche läuft');
        const x4 = setup({ matches: [{ row: 1, col: 74, size: 6 }, { row: 4, col: 0, size: 6 }] });
        eq(decide(x4, 78, false), 1, 'schmaler, einzeilig bis zum rechten Rand: die Neusuche läuft');
        const x2 = setup({ matches: [{ row: 1, col: 76, size: 8 }, { row: 4, col: 0, size: 6 }] });
        eq(decide(x2, 82, true), 1, 'breiter, Marker vom Drücken frei: die Neusuche läuft');

        const x5 = setup({ matches: [{ row: 2, col: 76, size: 8 }, { row: 5, col: 0, size: 6 }] });
        x5.session.next('Claude', true);        // aktiv und vom Addon ausgewählt: Zeilen 2–3, 8 Zellen
        x5.session.pointerDown();               // Marker an Zeile 2
        x5.session.pointerUp();                 // Ersatzweg
        x5.trimLines(1);                        // Trim: Auswahl und Marker eine Zeile höher, der Marker lebt
        x5.term.setCols(78);                    // dazu schmaler: gleicher (verschobener) Anfang, anderes Ende
        const h5 = x5.addon.highlights;
        x5.term.resized();
        x5.addon.elapse();
        eq(x5.addon.highlights - h5, 1, 'Trim und schmaler, Marker lebt: um den Trim verschoben mit gleicher Länge, die Neusuche läuft');

        const v = setup({ matches: [{ row: 1, col: 76, size: 8 }, { row: 4, col: 0, size: 6 }] });
        v.session.next('Claude', true);
        v.session.pointerDown();
        v.session.pointerUp();
        v.term.setCols(78);
        eq(v.selection(), { start: { x: 76, y: 1 }, end: { x: 6, y: 2 } }, 'Nachbau: gleicher Anfang, 8 Zellen, anderes Ende');
        """);

    // Auf dem Ersatzweg fehlt xterm.js' mouseup; es bleibt im Ziehen
    // (SelectionService._handleMouseMove prüft buttons nicht) und meldet eine neue Mausauswahl erst beim nächsten echten
    // mouseup. Verglichen wird beim nächsten Entscheid. Ist der Marker vom Drücken bis dahin frei – ein Trim rollt die
    // Zeile des Drückens hinaus, oder ED löscht sie (_resetBufferLine → Buffer.clearMarkers) –, gilt die Auswahl nur
    // dann als unverändert, wenn sie die Spur des Trims trägt (Zeile 0, Spalte und Länge vom Drücken). Die neue Auswahl
    // des Nutzers bleibt also seine; keine Neusuche ersetzt sie durch einen Treffer.
    [Fact]
    public void Ersatzweg_neue_Mausauswahl_bleibt_wenn_der_Marker_vom_Drücken_frei_wird() => Check("""
        const M = [{ row: 1, col: 11, size: 6 }, { row: 3, col: 0, size: 6 }, { row: 7, col: 3, size: 6 }];
        const s = setup({ matches: M });
        s.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 1
        s.session.pointerDown();                // Marker an Zeile 1
        s.term.setSilently(range(5, 0, 8));     // der Nutzer zieht ein Wort in Zeile 5 …
        s.session.pointerUp();                  // … Alt+Tab, blur löst die Taste: keine Meldung, kein afterPointerUp
        s.trimLines(2);                         // Ausgabe rollt die Zeile des Drückens hinaus: der Marker ist frei
        eq(s.selection(), range(3, 0, 8), 'das Wort wandert mit dem Trim nach Zeile 3');
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();                  // Entscheid: erst die Neusuche vergleicht (refresh → settlePointer)
        eq(s.addon.calls.length, calls, 'neue Auswahl des Nutzers: das Addon sucht nicht');
        eq(s.selection(), range(3, 0, 8), 'das Wort bleibt ausgewählt (Strg+C kopiert es, nicht einen Treffer)');
        s.term.clearSelection();                // Klick ins Terminal
        s.runTimers();
        eq(s.addon.highlights, 2, 'nachgeholt, sobald die Auswahl weg ist');
        eq(s.at().length, 1, 'wieder ein aktiver Treffer');

        const e = setup({ matches: M });
        e.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 1
        e.session.pointerDown();                // Marker an Zeile 1
        e.term.setSilently(range(5, 0, 8));     // ein Wort in Zeile 5 ziehen
        e.session.pointerUp();                  // Ersatzweg: Bewegung ohne Taste, kein afterPointerUp
        e.eraseLine(1);                         // ED löscht Zeile 1: der Marker ist frei, die Auswahl wandert nicht
        const eCalls = e.addon.calls.length;
        e.addon.autoRefresh();                  // Entscheid
        eq(e.addon.calls.length, eCalls, 'neue Auswahl des Nutzers: das Addon sucht nicht');
        eq(e.selection(), range(5, 0, 8), 'das Wort bleibt ausgewählt');
        """);

    // Die Spur des Trims verlangt Zeile 0, die Spalte und die Länge vom Drücken – jede
    // Teilbedingung für sich. Eine neue Mausauswahl, die nur in zweien davon passt, bleibt die des Nutzers. Ersatzweg wie
    // oben, aktiver Treffer (11,1), 6 Zellen.
    [Fact]
    public void Ersatzweg_Spur_des_Trims_verlangt_Zeile_0_Spalte_und_Länge() => Check("""
        const M = [{ row: 1, col: 11, size: 6 }, { row: 3, col: 0, size: 6 }, { row: 7, col: 3, size: 6 }];
        const searches = (drawn, change) => {
          const x = setup({ matches: M });
          x.session.next('Claude', true);       // aktiv und vom Addon ausgewählt: Zeile 1, Spalte 11, 6 Zellen
          x.session.pointerDown();              // Marker an Zeile 1
          x.term.setSilently(drawn);            // der Nutzer zieht eine neue Auswahl, keine Meldung
          x.session.pointerUp();                // Ersatzweg: kein afterPointerUp
          change(x);                            // der Marker vom Drücken wird frei
          const calls = x.addon.calls.length;
          x.addon.autoRefresh();                // Entscheid
          return x.addon.calls.length !== calls;
        };
        eq(searches(range(2, 11, 8), x => x.trimLines(2)), false, 'Zeile 0 und Spalte passen, die Länge nicht: eigene Auswahl');
        eq(searches(range(2, 0, 6), x => x.trimLines(2)), false, 'Zeile 0 und Länge passen, die Spalte nicht: eigene Auswahl');
        eq(searches(range(4, 11, 6), x => x.eraseLine(1)), false, 'Spalte und Länge passen, nicht Zeile 0: eigene Auswahl');
        eq(searches(range(2, 11, 6), x => x.trimLines(2)), true, 'Gegenprobe: alle drei passen – gilt als die Auswahl des Addons (Grenze 1)');
        """);

    // Rollt bei gedrückter Taste die erste Zeile der Auswahl oben aus dem Puffer, gibt xterm.js
    // den Marker vom Drücken frei (Buffer.addMarker), und die Auswahl des Addons bleibt mit ihrer Länge in Zeile 0 stehen
    // (SelectionModel.handleTrim ohne selectionEnd). Ohne Marker zählt diese Spur des Trims (Zeile 0, Spalte und Länge
    // vom Drücken): Steht die Auswahl so da, bleibt die Herkunft, wie sie war; sonst gilt sie als geändert. Block o: Eine
    // eigene Mausauswahl über zwei Zeilen wird beim Trim kürzer und bleibt eine eigene.
    [Fact]
    public void Trim_während_der_Taste_über_die_erste_Zeile_der_Auswahl_lässt_die_Herkunft_stehen() => Check("""
        const M = [{ row: 1, col: 11, size: 6 }, { row: 3, col: 0, size: 6 }, { row: 6, col: 3, size: 6 }];
        const s = setup({ matches: M });
        s.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 1
        s.session.pointerDown();                // Mausmodus: der Klick geht an Claude, Marker an Zeile 1
        s.trimLines(2);                         // Alternativpuffer: zwei Zeilen rollen bei gedrückter Taste hinaus
        eq(s.selection(), range(0, 11, 6), 'die Auswahl des Addons steht mit ihrer Länge in Zeile 0');
        eq(s.markers.every(m => m.isDisposed), true, 'die Marker der Zeile 1 sind frei, auch der vom Drücken');
        const calls = s.addon.calls.length;
        s.addon.autoRefresh();                  // Neusuche des Addons, während die Taste noch gedrückt ist
        eq(s.addon.calls.length, calls, 'Taste gedrückt: das Addon sucht nicht, die Neusuche ist aufgeschoben');
        s.session.pointerUp();
        s.session.afterPointerUp();             // Vergleich ohne Marker: die Herkunft bleibt
        const highlights = s.addon.highlights;
        s.runTimers();                          // Entscheid: die aufgeschobene Neusuche
        eq(s.addon.highlights, highlights + 1, 'die Auswahl des Addons gilt nicht als eigene: die Neusuche läuft');
        eq(s.at().length, 1, 'wieder ein aktiver Treffer');
        s.addon.autoRefresh();
        eq(s.addon.highlights, highlights + 2, 'Hervorhebungen folgen weiter der Ausgabe');

        const o = setup({ matches: M });
        o.session.next('Claude', true);
        o.session.pointerDown();                // eigene Mausauswahl über die Zeilen 1 und 2, beim Loslassen gemeldet
        o.term.setSilently({ start: { x: 4, y: 1 }, end: { x: 10, y: 2 } });
        o.session.pointerUp();
        o.term.fireSelectionChange();
        o.session.afterPointerUp();
        o.session.pointerDown();                // Klick ohne Änderung (Mausmodus), Marker an Zeile 1
        o.trimLines(2);                         // der Marker wird frei, die Auswahl beginnt jetzt in Zeile 0
        o.session.pointerUp();
        o.session.afterPointerUp();
        const oCalls = o.addon.calls.length;
        o.addon.autoRefresh();
        eq(o.addon.calls.length, oCalls, 'weiter eine eigene Auswahl: das Addon sucht nicht');
        eq(o.selection(), { start: { x: 4, y: 0 }, end: { x: 10, y: 0 } }, 'eigene Auswahl bleibt, ihr Anfang in Zeile 0');
        """);

    // Beim Umbruch und bei CSI L/M wandern die Marker, die Auswahl nicht – dann zählt die gleiche absolute Lage.
    [Fact]
    public void Umbruch_nach_Klick_ohne_Änderung_lässt_die_Herkunft_stehen() => Check("""
        const s = setup();
        const seen = [];
        s.session.onResults(r => seen.push([r.resultIndex, r.resultCount]));
        s.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 0
        s.session.pointerDown();                // Klick ohne Änderung (Mausmodus)
        s.session.pointerUp();
        s.shiftLines(2);                        // Fenster schmaler: Marker und Text zwei Zeilen tiefer, die Auswahl nicht
        s.addon.autoRefresh();
        eq(s.addon.highlights, 2, 'die Auswahl des Addons gilt nicht als eigene: die Neusuche läuft');
        eq(s.at(), [[2, 11, 6]], 'derselbe Treffer bleibt aktiv');
        eq(seen.slice(-1), [[0, 3]], 'Zähler unverändert „1 von 3“');
        """);

    [Fact]
    public void Vergleich_gleich_nach_dem_Loslassen_übersteht_langes_Rollen() => Check("""
        const s = setup({ matches: [{ row: 1, col: 11, size: 6 }, { row: 3, col: 0, size: 6 }, { row: 6, col: 3, size: 6 }] });
        s.session.next('Claude', true);         // aktiv und vom Addon ausgewählt: Zeile 1
        s.session.pointerDown();                // Mausmodus: der Klick geht an Claude
        s.session.pointerUp();                  // Erfassungsphase, vor xterm.js
        s.session.afterPointerUp();             // nach xterm.js' mouseup: die Auswahl ist unverändert
        s.trimLines(3);                         // lange Ausgabe: der Treffer rollt oben hinaus
        eq(s.selection(), range(0, 11, 6), 'die Auswahl des Addons steht jetzt in Zeile 0');
        s.addon.autoRefresh();
        eq(s.addon.highlights, 2, 'die Auswahl des Addons gilt nicht als eigene: die Neusuche läuft');
        eq(s.markers.filter(m => !m.isDisposed).length, 1, 'nur der Marker des neuen aktiven Treffers');

        const k = setup();
        k.session.next('Claude', true);         // K1 auf diesem Weg: dasselbe Wort nach Strg+C erneut gezogen
        k.session.pointerDown();
        k.term.setSilently(range(1, 0, 8));
        k.session.pointerUp();
        k.term.fireSelectionChange();
        k.session.afterPointerUp();             // schon gemeldet: nichts zu vergleichen
        k.term.clearSelection();                // Strg+C
        k.session.pointerDown();
        k.term.setSilently(range(1, 0, 8));     // dasselbe Wort, ohne Meldung
        k.session.pointerUp();
        k.session.afterPointerUp();
        const calls = k.addon.calls.length;
        k.addon.autoRefresh();
        eq(k.selection(), range(1, 0, 8), 'eigene Auswahl bleibt');
        eq(k.addon.calls.length, calls, 'das Addon sucht nicht');
        k.session.afterPointerUp();             // mouseup ohne offenen Vergleich (etwa der rechten Taste)
        k.addon.autoRefresh();
        eq(k.addon.calls.length, calls, 'weiter eine eigene Auswahl');

        const w = setup({ matches: [{ row: 1, col: 11, size: 6 }, { row: 3, col: 0, size: 6 }, { row: 6, col: 3, size: 6 }] });
        w.session.next('Claude', true);
        w.session.next('Claude', false);        // aktiv und vom Addon ausgewählt: (0,3)–(6,3), xterm.js merkt sie als zuletzt gemeldet
        w.trimLines(1);                         // Ausgabe rollt: Auswahl und gemerkter Anfang in Zeile 2, das gemerkte Ende bleibt (6,3)
        eq(w.selection(), range(2, 0, 6), 'Auswahl des Addons in Zeile 2');
        w.session.pointerDown();                // Marker an Zeile 2
        w.term.setSilently({ start: { x: 0, y: 2 }, end: { x: 6, y: 3 } });   // der Nutzer zieht vom Anfang bis zum alten Ende: gleicht dem Vergleichswert, keine Meldung (K1)
        w.session.pointerUp();
        w.session.afterPointerUp();             // früher Vergleich: geändert → eigene Auswahl
        w.trimLines(3);                         // danach rollt Zeile 2 hinaus; die Mausauswahl wird gekürzt und steht in Zeile 0 mit Spalte und Länge vom Drücken
        eq(w.selection(), range(0, 0, 6), 'die Auswahl trägt jetzt die Spur des Trims');
        const wCalls = w.addon.calls.length;
        w.addon.autoRefresh();
        eq(w.addon.calls.length, wCalls, 'eigene Auswahl: das Addon sucht nicht');
        eq(w.selection(), range(0, 0, 6), 'die Auswahl bleibt (Strg+C kopiert sie)');
        """);

    // Der Marker vom Drücken lebt nur, solange der Vergleich aussteht, und nur bei laufender Suche.
    [Fact]
    public void Marker_vom_Drücken_wird_freigegeben() => Check("""
        const live = x => x.markers.filter(m => !m.isDisposed).length;
        const s = setup();
        s.session.next('Claude', true);         // aktiver Treffer: ein Marker
        s.session.pointerDown();
        eq(live(s), 2, 'beim Drücken mit Auswahl: ein Marker an ihrer ersten Zeile');
        s.term.setSilently(range(4, 0, 5));     // ziehen …
        s.session.pointerUp();
        s.term.fireSelectionChange();           // … xterm.js meldet beim Loslassen: Der Vergleich entfällt
        eq(live(s), 1, 'nach der Meldung frei');
        s.session.pointerDown();
        s.session.pointerDown();                // das mouseup ging verloren, erneut gedrückt
        eq(live(s), 2, 'höchstens einer');
        s.session.pointerUp();
        s.session.afterPointerUp();
        eq(live(s), 1, 'nach dem Vergleich frei');
        s.session.pointerDown();
        s.switchBuffer();                       // Pufferwechsel bei gedrückter Taste
        eq(live(s), 0, 'nach dem Pufferwechsel frei');
        s.session.pointerUp();

        const c = setup();
        c.session.next('Claude', true);
        c.session.pointerDown();
        c.session.close();                      // Esc im Suchfeld bei gedrückter Taste
        eq(live(c), 0, 'nach dem Schließen frei');
        c.session.pointerUp();
        c.session.pointerDown();                // Suche zu: kein Marker
        eq(live(c), 0, 'ohne laufende Suche kein Marker');
        c.session.pointerUp();
        """);

    // Geht das mouseup verloren (Fokuswechsel bei gedrückter Taste), löst blur des Fensters oder
    // eine Mausbewegung ohne linke Taste die Sperre (terminal.js verdrahtet releasesPointer).
    [Fact]
    public void Maustaste_gilt_bei_Fokusverlust_und_Bewegung_ohne_Taste_als_losgelassen() => Check("""
        eq([
          releasesPointer({ type: 'mouseup', button: 0 }),
          releasesPointer({ type: 'mouseup', button: 2 }),
          releasesPointer({ type: 'mousemove', buttons: 0 }),
          releasesPointer({ type: 'mousemove', buttons: 2 }),
          releasesPointer({ type: 'mousemove', buttons: 1 }),
          releasesPointer({ type: 'mousemove', buttons: 3 }),
          releasesPointer({ type: 'blur' }),
          releasesPointer({ type: 'mousedown', button: 0 }),
          releasesPointer(undefined),
        ], [true, false, true, true, false, false, true, false, false], 'Ereignisse');

        const s = setup();
        const release = ev => { if (releasesPointer(ev)) s.session.pointerUp(); };
        s.session.next('Claude', true);
        s.session.pointerDown();
        s.term.setSilently(undefined);          // Klick: xterm.js hebt die Auswahl still auf
        release({ type: 'mousemove', buttons: 1 });
        s.addon.autoRefresh();
        eq(s.timers.length, 0, 'Taste noch gedrückt: die Neusuche wartet');
        release({ type: 'blur' });              // Alt+Tab bei gedrückter Taste: das mouseup kommt nicht an
        eq(s.timers.map(t => t.ms), [200], 'nach dem Fokusverlust nachgeholt');
        s.runTimers();
        eq(s.addon.highlights, 2, 'neu gefärbt');
        s.session.pointerDown();
        s.addon.autoRefresh();
        release({ type: 'mousemove', buttons: 0 });
        s.runTimers();
        eq(s.addon.highlights, 3, 'nach einer Bewegung ohne Taste nachgeholt');
        eq(s.at(), [[0, 11, 6]], 'aktiver Treffer bleibt');
        """);

    // term.reset() („Neu starten“) und RIS legen neue Puffer an, ohne die Marker des alten
    // freizugeben; deren Zeilen gelten im neuen Puffer nicht mehr.
    [Fact]
    public void Pufferwechsel_vergisst_den_aktiven_Treffer() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv und ausgewählt: Zeile 2
        s.switchBuffer();                       // „Neu starten“: neue Puffer, die Auswahl ist weg
        eq(s.top(), [], 'keine Hervorhebung des alten Treffers');
        eq(s.markers.every(m => m.isDisposed), true, 'Marker frei');
        s.session.close();                      // Esc im Suchfeld, bevor Claude etwas ausgibt
        eq(s.selection(), undefined, 'keine Auswahl im neuen Puffer (Enter geht weiter an Claude)');

        const r = setup();
        r.session.next('Claude', true);
        r.switchBuffer();
        r.addon.autoRefresh();                  // erste Ausgabe danach: das Addon sucht ohne aktiven Treffer
        eq(r.at().length, 1, 'ein neuer aktiver Treffer');
        eq(r.selection(), undefined, 'ohne Auswahl');
        """);

    // Schließen wählt den aktiven Treffer aus wie Windows Terminal (release-1.25, ControlCore::ClearSearch:
    // „GH #19358: select the focused search result before clearing search“), auch statt einer eigenen Auswahl.
    [Fact]
    public void Schließen_wählt_den_aktiven_Treffer_aus_wie_WT() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv: Zeile 2
        s.term.clearSelection();                // Klick ins Terminal
        s.addon.autoRefresh();                  // Ausgabe: keine neue Auswahl
        eq(s.selection(), undefined, 'vor dem Schließen ohne Auswahl');
        s.session.close();
        eq(s.selection(), range(2, 0, 6), 'aktiver Treffer ausgewählt');
        eq(s.top(), [], 'Hervorhebung weg');
        """);

    [Fact]
    public void Schließen_wählt_den_aktiven_Treffer_auch_statt_einer_eigenen_Auswahl() => Check("""
        const s = setup();
        s.session.next('Claude', true);         // aktiv: Zeile 0
        s.term.select(0, 1, 8);                 // eigene Auswahl
        s.session.close();
        eq(s.selection(), range(0, 11, 6), 'aktiver Treffer statt der eigenen Auswahl');
        """);

    [Fact]
    public void Schließen_ohne_aktiven_Treffer_lässt_die_Auswahl_stehen() => Check("""
        const none = setup({ matches: [] });
        none.session.next('xyz', true);         // kein Treffer
        none.term.select(0, 1, 8);
        none.session.close();
        eq(none.selection(), range(1, 0, 8), 'kein Treffer: Auswahl bleibt');

        const gone = setup();
        gone.session.next('Claude', true);
        gone.term.select(0, 1, 8);
        for (const m of gone.markers) m.dispose();   // Zeile des Treffers aus dem Verlauf gefallen
        gone.session.close();
        eq(gone.selection(), range(1, 0, 8), 'Lage unbekannt: Auswahl bleibt');
        """);

    // Der Zeitgeber des Addons feuert auch nach clearDecorations; die Sitzung lässt ihn ins Leere laufen.
    [Fact]
    public void Schließen_kurz_nach_einer_Ausgabe_behält_die_Auswahl() => Check("""
        const s = setup();
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // aktiv und ausgewählt: Zeile 2
        s.addon.output();                       // Ausgabe: das Addon plant seine Neusuche (200 ms)
        s.session.close();                      // vorher geschlossen
        s.addon.elapse();                       // Zeitgeber feuert: this.findPrevious(undefined, …)
        eq(s.selection(), range(2, 0, 6), 'Auswahl des aktiven Treffers bleibt');
        eq(s.addon.calls.slice(-1), ['clearDecorations'], 'das Addon sucht nicht mehr');
        eq(s.top(), [], 'keine Hervorhebung');

        // Variante (Nachprüfung K6): ohne Auswahl vor dem Schließen – close wählt aus, dann feuert der Zeitgeber.
        const v = setup();
        v.session.next('Claude', true);
        v.session.next('Claude', false);        // aktiv: Zeile 2
        v.term.clearSelection();                // Klick ins Terminal
        v.addon.output();
        v.session.close();
        eq(v.selection(), range(2, 0, 6), 'close wählt den aktiven Treffer aus');
        v.addon.elapse();
        eq(v.selection(), range(2, 0, 6), 'die Auswahl bleibt, wenn danach der Zeitgeber feuert');
        eq(v.addon.calls.slice(-1), ['clearDecorations'], 'das Addon sucht nicht mehr');
        """);

    // Der Nachbau sucht wie findNextWithSelection/findPreviousWithSelection (addon-search 0.16.0).
    [Fact]
    public void Nachbau_sucht_wie_das_Addon() => Check("""
        const t = fakeTerm();
        const matches = [{ row: 0, col: 11, size: 6 }, { row: 2, col: 0, size: 6 }, { row: 2, col: 20, size: 6 }, { row: 5, col: 3, size: 6 }];
        const a = fakeAddon(t.term, matches);
        const found = () => { const p = t.term.getSelectionPosition(); return p && [p.start.y, p.start.x]; };
        const previous = (sel, cached) => { t.term.setSilently(sel); a.cached = cached; a.findPrevious('C', {}); return found(); };
        const next = (sel, cached) => { t.term.setSilently(sel); a.cached = cached; a.findNext('C', {}); return found(); };
        eq(previous(range(2, 5, 3), undefined), [2, 20], 'neuer Text: erster Treffer ab dem Anfang der Auswahl in derselben Zeile');
        eq(previous(range(2, 22, 8), undefined), [2, 20], 'neuer Text, keiner dahinter in der Zeile: rückwärts ab dem Ende');
        eq(previous(range(2, 22, 8), 'C'), [2, 0], 'gleicher Text: rückwärts ab dem Anfang (Treffer, die davor enden)');
        eq(previous(range(0, 11, 6), 'C'), [5, 3], 'gleicher Text, keiner davor: der letzte');
        eq(previous(undefined, 'C'), [5, 3], 'ohne Auswahl: der letzte');
        eq(next(range(2, 0, 6), 'C'), [2, 20], 'weiter, gleicher Text: ab dem Ende der Auswahl');
        eq(next(range(2, 0, 6), undefined), [2, 0], 'weiter, neuer Text: ab dem Anfang der Auswahl');
        eq(next(range(5, 3, 6), 'C'), [0, 11], 'weiter, keiner dahinter: der erste');
        eq(next(undefined, 'C'), [0, 11], 'weiter ohne Auswahl: ab dem Anfang des Puffers');
        """);

    [Fact]
    public void Trefferzahl_geht_an_die_Suchleiste() => Check("""
        const s = setup();
        const seen = [];
        s.session.onResults(r => seen.push([r.resultIndex, r.resultCount]));
        s.session.next('Claude', true);
        s.session.next('Claude', false);
        eq(seen, [[0, 3], [1, 3]], '„1 von 3“, „2 von 3“');
        """);

    // F14 (h): Der Zeilen-Cache des Search-Addons 0.16.0 (SearchLineCache) verfällt nur bei Zeilenvorschub,
    // Cursorbewegung, Größenänderung oder 15 s nach der letzten Suche. Claude zeichnet im Vollbildmodus an Ort und Stelle
    // neu und stellt den Cursor zurück; jede Neusuche läse die Zeilen von damals, Zähler und Hervorhebungen froren ein.
    // Die Suche verwirft den Cache darum vor dem Suchen (options.invalidateSearchCache aus terminal.js), wenn seit der
    // letzten Suche Ausgabe, eine Größenänderung oder ein Pufferwechsel kam; Weitersuchen ohne Ausgabe behält ihn. Mit
    // der echten SearchLineCache: SearchLineCacheTests. setup({ invalidate: true }): Jedes Verwerfen steht als
    // 'invalidate' in addon.calls.
    [Fact]
    public void Neusuche_nach_Ausgabe_verwirft_zuerst_den_Zeilencache() => Check("""
        const s = setup({ invalidate: true });
        s.session.next('Claude', true);
        s.addon.output();                       // Claude zeichnet an Ort und Stelle (onWriteParsed)
        s.addon.elapse();                       // Zeitgeber des Addons: this.findPrevious → Neusuche der Suche
        eq(s.addon.calls.slice(-3), ['clearDecorations', 'invalidate', 'previous:noScroll'], 'erst verwerfen, dann suchen');
        s.addon.autoRefresh();
        eq(s.addon.calls.filter(c => c === 'invalidate').length, 2, 'nach jeder Ausgabe neu');

        const d = setup({ invalidate: true });  // aufgeschoben (eigene Auswahl): verworfen wird erst beim Suchen
        d.session.next('Claude', true);
        d.term.select(0, 1, 8);
        d.addon.autoRefresh();
        eq(d.addon.calls.includes('invalidate'), false, 'aufgeschoben: nichts verworfen');
        d.term.clearSelection();                // Klick ins Terminal: Neusuche nachgeholt
        d.runTimers();
        eq(d.addon.calls.slice(-3), ['clearDecorations', 'invalidate', 'previous:noScroll'], 'nachgeholte Neusuche verwirft zuerst');
        """);

    [Fact]
    public void Weitersuchen_ohne_Ausgabe_behält_den_Zeilencache() => Check("""
        const s = setup({ invalidate: true });
        s.session.next('Claude', true);
        s.session.next('Claude', false);        // F3
        s.session.previous('Claude');           // Umschalt+F3
        s.session.next('Claude', false);
        eq(s.addon.calls.includes('invalidate'), false, 'ohne Ausgabe bleibt der Cache des Addons');
        eq(s.at(), [[2, 0, 6]], 'Weiter und Zurück wie gewohnt');
        """);

    [Fact]
    public void Weitersuchen_nach_Ausgabe_verwirft_den_Zeilencache() => Check("""
        const s = setup({ invalidate: true });
        s.session.next('Claude', true);
        s.addon.output();                       // Ausgabe; der Zeitgeber des Addons hat noch nicht gefeuert
        s.session.next('Claude', false);        // F3
        eq(s.addon.calls.slice(-2), ['invalidate', 'next'], 'erst verwerfen, dann weitersuchen');
        s.session.next('Claude', false);        // F3 ohne neue Ausgabe
        eq(s.addon.calls.slice(-2), ['next', 'next'], 'kein zweites Verwerfen');
        s.addon.output();
        s.session.previous('Claude');           // Umschalt+F3
        eq(s.addon.calls.slice(-2), ['invalidate', 'previous'], 'auch zurück');
        """);

    [Fact]
    public void Größenänderung_verwirft_den_Zeilencache() => Check("""
        const s = setup({ invalidate: true });
        s.session.next('Claude', true);
        s.term.resized();                       // onResize: das Addon plant seine Neusuche
        s.addon.elapse();
        eq(s.addon.calls.slice(-3), ['clearDecorations', 'invalidate', 'previous:noScroll'], 'erst verwerfen, dann suchen');
        """);

    [Fact]
    public void Pufferwechsel_verwirft_den_Zeilencache() => Check("""
        const s = setup({ invalidate: true });
        s.session.next('Claude', true);
        s.switchBuffer();                       // „Neu starten“ (term.reset): neue Puffer, noch keine Ausgabe
        s.session.next('Claude', false);
        eq(s.addon.calls.slice(-2), ['invalidate', 'next'], 'der Cache hielte die Zeilen des alten Puffers');
        """);

    // Kleinerer Verlauf (terminal.js, applyConfig mit geändertem scrollback): Buffer.resize kürzt die obersten Zeilen
    // ohne onResize oder onWriteParsed; das Addon sucht nicht von selbst neu, seine Trefferliste und der Zähler blieben
    // bis zur nächsten Ausgabe veraltet. Die Suche sucht darum gleich
    // neu, wie nach einer Ausgabe (bei eigener Auswahl aufgeschoben).
    [Fact]
    public void Geänderter_Verlauf_sucht_sofort_neu() => Check("""
        const s = setup({ invalidate: true });
        s.session.next('Claude', true);
        s.session.scrollbackChanged();
        eq(s.addon.calls.slice(-3), ['clearDecorations', 'invalidate', 'previous:noScroll'], 'Trefferliste neu, ohne Bildlauf');

        const d = setup({ invalidate: true });  // eigene Auswahl: aufgeschoben, nachgeholt, wenn sie weg ist
        d.session.next('Claude', true);
        d.term.select(0, 1, 8);
        d.session.scrollbackChanged();
        eq(d.addon.calls.includes('invalidate'), false, 'aufgeschoben: nichts verworfen');
        d.term.clearSelection();
        d.runTimers();
        eq(d.addon.calls.slice(-3), ['clearDecorations', 'invalidate', 'previous:noScroll'], 'nachgeholte Neusuche verwirft zuerst');

        const n = setup({ invalidate: true });  // ohne Suche: nichts suchen, verworfen wird vor der nächsten Suche
        n.session.scrollbackChanged();
        eq(n.addon.calls.length, 0, 'keine Suche ohne Suchtext');
        n.session.next('Claude', false);
        eq(n.addon.calls.slice(-2), ['invalidate', 'next'], 'erst verwerfen, dann suchen');
        """);

    [Fact]
    public void Ohne_Option_zum_Verwerfen_kein_Fehler() => Check("""
        const s = setup();                      // terminal.js fand die Interna des Addons nicht: keine Option
        s.session.next('Claude', true);
        s.addon.output();
        s.addon.elapse();
        s.term.resized();
        s.addon.elapse();
        s.switchBuffer();
        s.session.next('Claude', false);
        eq(s.addon.highlights, 3, 'Neusuchen laufen wie bisher');
        eq(s.at(), [[0, 11, 6]], 'nach dem Pufferwechsel ab dem Anfang: der erste Treffer');
        """);
}
