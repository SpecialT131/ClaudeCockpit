// SearchLineCacheTests.cs – Kanarienvögel für den Zeilen-Cache des Search-Addons 0.16.0 und Tests für
//        searchCacheInvalidator (terminal.js) mit dem echten Addon
// Zweck: Die Tests laden vendor/xterm-6.0.0/addon-search.js wörtlich (UMD, legt globalThis.SearchAddon an) und
//        hängen das Addon an ein nachgebautes Terminal: Zeilen als Text ohne Umbruch, eine Zelle je Zeichen, Ereignisse
//        von Hand (emit). setTimeout/clearTimeout sind nachgebaut (virtuelle Zeit, advance), das Addon plant damit seine
//        Neusuche (200 ms) und den Verfall des Caches (15 s).
//        Die Kanarienvögel zeigen den Fehler am Original: Die SearchLineCache verfällt nur bei onLineFeed, onCursorMove,
//        onResize oder 15 s nach der letzten Suche; Claude zeichnet im Vollbildmodus an Ort und Stelle neu (Cursor
//        zurück, kein Zeilenvorschub), und die Suche liest die Zeilen von damals. Zwei Kanarienvögel: die Suche selbst
//        und die eigene Neusuche des Addons 200 ms nach einer Ausgabe (mit Dekorationen, der Weg des Cockpits). Wird
//        der erste rot, behebt ein neues Addon den Fehler auch für Weiter und Zurück – dann prüfen, ob
//        searchCacheInvalidator und die Option invalidateSearchCache in search-session.js entfallen können. Wird nur
//        der zweite rot, hat das Addon allein seine eigene Neusuche behoben; das Verwerfen vor Weiter und Zurück
//        bleibt nötig (vendor/xterm-6.0.0/README.md, Punkt 4). Die übrigen Tests prüfen den Weg, den terminal.js
//        nimmt (_lineCache.value._destroyLinesCache), und das Zusammenspiel mit search-session.js (Ablauf „synth“ aus der Fehlersuche).
// Stand: 2026-10-24
namespace ClaudeCockpit.App.JsTests;

public sealed class SearchLineCacheTests
{
    private static string AddonSource() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vendor", "xterm", "addon-search.js"));

    private const string Harness = """
        /** Meldungen des Addons (Jint kennt kein console); jeder Test prüft am Ende, dass keine kam. */
        const consoleMessages = [];
        const console = {
          log(...args) { consoleMessages.push('log: ' + args.map(String).join(' ')); },
          warn(...args) { consoleMessages.push('warn: ' + args.map(String).join(' ')); },
          error(...args) { consoleMessages.push('error: ' + args.map(String).join(' ')); },
        };
        /** Beim Laden ruft ein static-Block des Bundles (AsyncIterableObject.EMPTY) queueMicrotask; die Suche braucht
         *  keine Mikroaufgaben, sie werden nur gesammelt. */
        const microtasks = [];
        function queueMicrotask(fn) { microtasks.push(fn); }
        const timers = [];
        let clock = 0;
        let timerId = 0;
        function setTimeout(fn, ms) { const id = ++timerId; timers.push({ id, fn, due: clock + (ms || 0) }); return id; }
        function clearTimeout(id) { const i = timers.findIndex(t => t.id === id); if (i >= 0) timers.splice(i, 1); }
        /** Virtuelle Zeit vorstellen: fällige Zeitgeber laufen in der Reihenfolge ihrer Fälligkeit. */
        function advance(ms) {
          const end = clock + ms;
          for (;;) {
            let next = null;
            for (const t of timers) if (t.due <= end && (!next || t.due < next.due)) next = t;
            if (!next) break;
            timers.splice(timers.indexOf(next), 1);
            clock = next.due;
            next.fn();
          }
          clock = end;
        }

        /** Terminal, so weit Search-Addon 0.16.0 und search-session.js es benutzen. lines[y] ist der Text der Zeile y. */
        function fakeTerm(rows, cols = 40) {
          const lines = [];
          for (let y = 0; y < rows; y++) lines.push('');
          const listeners = {};
          const on = name => cb => {
            const list = listeners[name] = listeners[name] || [];
            list.push(cb);
            return { dispose() { const i = list.indexOf(cb); if (i >= 0) list.splice(i, 1); } };
          };
          const emit = (name, arg) => { for (const cb of (listeners[name] || []).slice()) cb(arg); };
          const cell = ch => ({ getChars: () => ch || '', getCode: () => (ch ? ch.codePointAt(0) : 0), getWidth: () => 1 });
          const lineAt = y => (y < 0 || y >= lines.length) ? undefined : {
            isWrapped: false,
            length: cols,
            translateToString(trimRight, start = 0, end = cols) {
              const text = lines[y].padEnd(cols, ' ').slice(start, end);
              return trimRight ? text.replace(/ +$/, '') : text;
            },
            getCell(x) { return x >= 0 && x < cols ? cell(lines[y][x]) : undefined; },
          };
          let selection;
          const decorations = [];
          const term = {
            cols, rows,
            buffer: {
              active: { baseY: 0, viewportY: 0, cursorY: 0, get length() { return lines.length; }, getLine: lineAt },
              onBufferChange: on('bufferChange'),
            },
            getSelectionPosition() { return selection ? JSON.parse(JSON.stringify(selection)) : undefined; },
            hasSelection() { return !!selection; },
            select(x, y, length) { selection = { start: { x, y }, end: { x: x + length, y } }; emit('selectionChange'); },
            clearSelection() { selection = undefined; emit('selectionChange'); },
            scrollLines() {},
            registerMarker(offset) {
              return { line: offset, isDisposed: false, dispose() { this.isDisposed = true; this.line = -1; } };
            },
            registerDecoration(options) {
              const d = {
                options, marker: options.marker, disposed: false, disposeListeners: [],
                onRender() { return { dispose() {} }; },
                onDispose(cb) { d.disposeListeners.push(cb); return { dispose() {} }; },
                dispose() { if (d.disposed) return; d.disposed = true; for (const cb of d.disposeListeners) cb(); },
              };
              decorations.push(d);
              return d;
            },
            onLineFeed: on('lineFeed'),
            onCursorMove: on('cursorMove'),
            onResize: on('resize'),
            onWriteParsed: on('writeParsed'),
            onSelectionChange: on('selectionChange'),
          };
          /** Lebende Dekorationen als [Zeile, Spalte, Breite, Ebene, Hintergrund] ('top' = aktiver Treffer der Suche). */
          const live = () => decorations.filter(d => !d.disposed && !d.options.marker.isDisposed)
            .map(d => [d.options.marker.line, d.options.x, d.options.width, d.options.layer || 'bottom', d.options.backgroundColor]);
          return { term, lines, emit, live };
        }

        /** Ein echtes Search-Addon an einem nachgebauten Terminal (wie term.loadAddon: activate). */
        function loaded(rows, cols) {
          const t = fakeTerm(rows, cols);
          const addon = new SearchAddon.SearchAddon();
          addon.activate(t.term);
          return { ...t, addon };
        }

        const DECORATIONS = { matchBackground: '#1f4a7a', activeMatchBackground: '#e8c26a', matchOverviewRuler: '#1f4a7a',
          activeMatchColorOverviewRuler: '#e8c26a' };
        const ACTIVE = { background: '#e8c26a', foreground: '#0c0c0c' };
        """;

    private static void Check(string body)
    {
        var js = JsModule.Load("terminal.js", "search-session.js");
        js.Evaluate(Harness);
        js.Evaluate(AddonSource());
        // Beim Laden meldet die Plattformerkennung des Bundles (vs/base/common/platform) „Unable to resolve platform.“:
        // Jint hat weder navigator noch process. In WebView2 gibt es navigator; die Suche hängt nicht davon ab.
        js.Evaluate("consoleMessages.length = 0;");
        js.Check(body + "\n        eq(consoleMessages, [], 'keine Meldungen des Addons');");
    }

    [Fact]
    public void Kanarienvogel_Zeilencache_übersieht_Neuzeichnen_ohne_Zeilenvorschub() => Check("""
        const s = loaded(20);
        s.lines[0] = 'Willkommen bei Claude Code';
        const cache = s.addon._lineCache.value;
        eq(s.addon.findNext('Banane', {}, { noScroll: true }), false, 'zuerst kein Treffer; der Cache hält jetzt alle Zeilen');
        eq(cache.getLineFromCache(10), ['', [0]], 'Zeile 10 leer im Cache');
        s.lines[10] = 'Banane eins';            // ESC 7, CSI 11;5 H, Text, ESC 8: an Ort und Stelle, Cursor zurück
        s.emit('writeParsed');                  // xterm.js meldet die Ausgabe, aber weder onLineFeed noch onCursorMove
        eq(cache.getLineFromCache(10), ['', [0]], 'Fehler des Addons: der Cache liefert den alten Text');
        eq(s.addon.findNext('Banane', {}, { noScroll: true }), false, 'Fehler des Addons: die Suche findet die neue Zeile nicht');
        advance(14000);                         // bis kurz vor dem Verfall (15 s nach der letzten Suche)
        eq(s.addon.findNext('Banane', {}, { noScroll: true }), false, 'jede Suche setzt die 15-s-Frist neu');
        advance(14000);
        eq(cache.getLineFromCache(10), ['', [0]], 'noch immer der alte Text');
        s.emit('cursorMove');                   // erst eine Cursorbewegung (oder Zeilenvorschub, Größenänderung) verwirft ihn
        eq(cache.getLineFromCache(10), undefined, 'Cache verworfen');
        eq(s.addon.findNext('Banane', {}, { noScroll: true }), true, 'dann gefunden');
        eq(s.term.getSelectionPosition(), { start: { x: 0, y: 10 }, end: { x: 6, y: 10 } }, 'Treffer in Zeile 10');
        """);

    [Fact]
    public void Kanarienvogel_Neusuche_mit_Dekorationen_liest_den_alten_Text() => Check("""
        // Der Weg des Cockpits: Suche mit Dekorationen, das Addon sucht 200 ms nach einer Ausgabe selbst neu
        // (_updateMatches). Wird dieser Test rot, verwirft ein neues Addon den Cache auch in seiner eigenen Neusuche.
        const s = loaded(20);
        const counts = [];
        s.addon.onDidChangeResults(r => counts.push(r.resultCount));
        eq(s.addon.findNext('Banane', { decorations: DECORATIONS }, { noScroll: true }), false, 'zuerst kein Treffer');
        counts.length = 0;
        s.lines[10] = 'Banane eins';            // an Ort und Stelle neu gezeichnet, ohne Zeilenvorschub
        s.emit('writeParsed');                  // das Addon plant seine Neusuche
        advance(200);
        eq(counts.length > 0, true, 'die Neusuche des Addons lief');
        eq(counts[counts.length - 1], 0, 'Fehler des Addons: auch die eigene Neusuche liest den alten Text');
        """);

    [Fact]
    public void Verwerfen_über_die_Interna_liest_den_neuen_Text() => Check("""
        const s = loaded(20);
        const invalidate = searchCacheInvalidator(s.addon);
        eq(typeof invalidate, 'function', 'Interna gefunden');
        eq(s.addon.findNext('Banane', {}, { noScroll: true }), false, 'zuerst kein Treffer');
        s.lines[10] = 'Banane eins';
        s.emit('writeParsed');
        invalidate();
        eq(s.addon._lineCache.value.getLineFromCache(10), undefined, 'Cache verworfen');
        eq(s.addon.findNext('Banane', {}, { noScroll: true }), true, 'die Suche liest den neuen Text');
        invalidate();
        invalidate();                           // ohne Cache: nichts zu tun, kein Fehler
        eq(s.addon.findNext('Banane', {}, { noScroll: true }), true, 'weiter gefunden');
        s.addon.dispose();                      // Addon frei (MutableDisposable.value ist dann undefined)
        invalidate();
        eq(true, true, 'auch danach kein Fehler');
        """);

    [Fact]
    public void Ohne_die_Interna_kein_Verwerfen() => Check("""
        eq(searchCacheInvalidator(undefined), null, 'kein Addon');
        eq(searchCacheInvalidator({}), null, 'ohne _lineCache');
        eq(searchCacheInvalidator({ _lineCache: {} }), null, 'ohne Cache');
        eq(searchCacheInvalidator({ _lineCache: { value: {} } }), null, 'ohne _destroyLinesCache');
        eq(searchCacheInvalidator(new SearchAddon.SearchAddon()), null, 'Addon noch nicht geladen (vor term.loadAddon)');
        """);

    // Ablauf „synth“ aus der Fehlersuche (debug-f14h): Suche „Banane“ ohne Treffer, dann schreibt Claude die Zeilen an
    // Ort und Stelle. Mit dem echten Addon und der Option aus terminal.js folgen Zähler und Hervorhebungen der Ausgabe.
    [Fact]
    public void Mit_der_Suche_folgen_die_Treffer_dem_Neuzeichnen() => Check("""
        const s = loaded(20);
        s.lines[0] = 'Willkommen bei Claude Code';
        const session = createSearchSession(s.term, s.addon, {
          decorations: DECORATIONS, activeColors: ACTIVE,
          schedule: (fn, ms) => setTimeout(fn, ms), cancel: id => clearTimeout(id),
          invalidateSearchCache: searchCacheInvalidator(s.addon),
        });
        const seen = [];
        session.onResults(r => seen.push([r.resultIndex, r.resultCount]));
        session.next('Banane', true);
        eq(seen.slice(-1), [[-1, 0]], '„Keine Treffer“');
        s.lines[10] = 'Banane eins';            // an Ort und Stelle, Cursor zurück: kein onLineFeed, kein onCursorMove
        s.emit('writeParsed');
        advance(200);                           // Neusuche des Addons (200 ms nach der Ausgabe)
        eq(seen.slice(-1), [[0, 1]], '„1 von 1“');
        eq(s.live().filter(d => d[3] === 'top'), [[10, 0, 6, 'top', '#e8c26a']], 'aktiver Treffer auf dem Text');
        s.lines[12] = 'Banane zwei';
        s.emit('writeParsed');
        advance(200);
        eq(seen.slice(-1), [[0, 2]], '„1 von 2“: derselbe Treffer bleibt aktiv');
        eq(s.live().filter(d => d[4] === '#1f4a7a').map(d => d[0]), [10, 12], 'beide Zeilen markiert');
        eq(s.live().filter(d => d[3] === 'top'), [[10, 0, 6, 'top', '#e8c26a']], 'aktiver Treffer weiter auf dem Text');
        eq(s.term.getSelectionPosition(), undefined, 'ohne Auswahl: Enter und Strg+C gehen weiter an Claude');
        """);
}
