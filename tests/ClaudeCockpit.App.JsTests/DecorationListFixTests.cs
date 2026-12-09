// DecorationListFixTests.cs – Tests für decoration-list-fix.js (installDecorationListFix) gegen die SortedList aus dem mitgelieferten xterm.js
// Zweck: xterm.js 6.0.0 hält alle Dekorationen in einer SortedList mit dem Schlüssel marker.line und löscht verzögert
//        (delete merkt nur den Index vor). Das Search-Addon gibt nach jeder Dekoration sofort ihren Marker frei
//        (Zeile → -1); ein vorgemerkter Eintrag steht dann mit Schlüssel -1 mitten im Feld, und das nächste delete
//        verfehlt per Binärsuche seinen Eintrag – er bleibt für immer und verdeckt später ganze Zeilen vor
//        forEachDecorationAtCell. Die Tests laden die Klasse
//        SortedList wörtlich aus vendor/xterm-6.0.0/xterm.js (Modul 3087), nur ihre IdleTaskQueue ist nachgebaut:
//        Aufgaben laufen erst bei idle() oder flush(), wie in einer Leerlaufphase des Browsers.
//        Der Kanarienvogel „ohne Patch“ zeigt den Fehler am Original und wird rot, sobald ein neues xterm.js ihn behebt
//        – dann den Patch entfernen. Der zweite Kanarienvogel prüft die übrigen Annahmen (Schlüssel, Marker, Addon)
//        und die, auf die search-session.js baut: _updateMatches ruft this.findPrevious über die Instanz auf, und
//        clearDecorations() vergisst den Suchtext; dazu die, auf die terminal.js beim Verwerfen des
//        Zeilen-Caches baut (_lineCache, _destroyLinesCache; F14 (h), Verhalten in SearchLineCacheTests).
// Stand: 2026-10-21
namespace ClaudeCockpit.App.JsTests;

public sealed class DecorationListFixTests
{
    private static string VendorFile(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vendor", "xterm", name));

    /// <summary>Die Klasse SortedList wörtlich aus xterm.js: von „class{“ bis vor das nächste Modul (6168, IdleTaskQueue).</summary>
    private static string SortedListClass()
    {
        var xterm = VendorFile("xterm.js");
        const string head = "t.SortedList=class{";
        var start = xterm.IndexOf(head, StringComparison.Ordinal);
        Assert.True(start >= 0, "xterm.js enthält „t.SortedList=class{“ nicht mehr");
        Assert.True(xterm.IndexOf(head, start + 1, StringComparison.Ordinal) < 0, "SortedList kommt mehrfach vor");
        var end = xterm.IndexOf("},6168:", start, StringComparison.Ordinal);
        Assert.True(end > start, "Ende der Klasse SortedList (vor Modul 6168) nicht gefunden");
        return xterm[(start + "t.SortedList=".Length)..end];
    }

    // Umgebung der Klasse wie im Modul 3087 („const s=i(6168);let r=0;“): s.IdleTaskQueue als Nachbau, r als
    // Modulvariable. Dekorationen wie im DecorationService: Schlüssel e => e?.marker.line.
    private static string Harness() => $$"""
        const queues = [];
        class FakeIdleTaskQueue {
          constructor() { this.tasks = []; queues.push(this); }
          enqueue(task) { this.tasks.push(task); }
          flush() { const tasks = this.tasks.splice(0); for (const task of tasks) task(); }
          clear() { this.tasks.length = 0; }
        }
        const s = { IdleTaskQueue: FakeIdleTaskQueue };
        let r = 0;
        const SortedList = {{SortedListClass()}};
        /** Leerlauf des Browsers: alle vorgemerkten Aufgaben laufen. */
        function idle() { for (const q of queues) q.flush(); }
        function newCore() { return { _decorationService: { _decorations: new SortedList(e => e?.marker.line) } }; }
        function deco(name, line) { return { name, marker: { line } }; }
        /** Wie das Search-Addon: Dekoration freigeben (DecorationService → delete), danach ihren Marker (Zeile -1). */
        function free(list, d) { const deleted = list.delete(d); d.marker.line = -1; return deleted; }
        function at(list, line) { const names = []; list.forEachByKey(line, d => names.push(d.name)); return names; }
        function names(list) { return [...list.values()].map(d => d.name); }
        """;

    private static void Check(string body) =>
        JsModule.Load("decoration-list-fix.js").Check(Harness() + "\n" + body);

    [Fact]
    public void Kanarienvogel_ohne_Patch_verliert_xterm_js_Dekorationen() => Check("""
        const list = newCore()._decorationService._decorations;
        const x = deco('x', 0), a = deco('a', 1), b = deco('b', 1), c = deco('c', 1), d = deco('d', 2);
        for (const e of [x, a, b, c, d]) list.insert(e);
        idle();
        eq(free(list, b), true, 'b vorgemerkt');
        eq(free(list, a), false, 'a verfehlt: b steht mit Schlüssel -1 mitten im Feld');
        idle();
        eq(names(list), ['x', 'a', 'c', 'd'], 'a bleibt als Leiche im Feld');
        eq(at(list, 0), [], 'x in Zeile 0 ist nicht mehr auffindbar (Binärsuche läuft an der Leiche vorbei)');
        """);

    [Fact]
    public void Mit_Patch_trifft_jedes_Löschen() => Check("""
        const core = newCore();
        const list = core._decorationService._decorations;
        eq(installDecorationListFix(core), true, 'eingehängt');
        const x = deco('x', 0), a = deco('a', 1), b = deco('b', 1), c = deco('c', 1), d = deco('d', 2);
        for (const e of [x, a, b, c, d]) list.insert(e);
        idle();
        eq(free(list, b), true, 'b gelöscht');
        eq(free(list, a), true, 'a gelöscht');
        idle();
        eq(names(list), ['x', 'c', 'd'], 'keine Leiche');
        eq(at(list, 0), ['x'], 'Zeile 0');
        eq(at(list, 1), ['c'], 'Zeile 1');
        eq(at(list, 2), ['d'], 'Zeile 2');
        """);

    // Ablauf des Search-Addons wie im Versuch (Edge headless, 2026-10-21): „Welcome to Claude Code“ (Zeile 0),
    // „line two“, „Claude again here“ (Zeile 2); „C“ … „Claude“ tippen, dann Eingabe, Eingabe, Umschalt+Eingabe.
    // Je Tastendruck mit neuem Text: aktiven Treffer (a) und alle Treffer (h) freigeben, alle neu anlegen, neuen
    // aktiven anlegen; danach ersetzt terminal.js (Stand 2026-10-20) die obere Dekoration (t) zweimal – über
    // onDidChangeResults und direkt nach findNext/findPrevious. Bei gleichem Text nur a und t. Zwischen den
    // Tastendrücken läuft der Leerlauf (idle; das Zeichnen leert die Liste ebenso über forEachByKey).
    private const string AddonRun = """
        function addonRun(list) {
          let n = 0, active = null, top = null, highlights = [];
          const make = (kind, line) => deco(kind + (n++), line);
          function select(line) {
            active = make('a', line); list.insert(active);
            for (let i = 0; i < 2; i++) {
              if (top) free(list, top);
              top = make('t', line); list.insert(top);
            }
          }
          function typed(matchLines, activeLine) {
            if (active) free(list, active);
            for (const h of highlights) free(list, h);
            highlights = matchLines.map(line => make('h', line));
            for (const h of highlights) list.insert(h);
            select(activeLine);
            idle();
          }
          function jump(activeLine) { free(list, active); select(activeLine); idle(); }
          typed([0, 0, 0, 2], 0);                              // „C“: Welcome, Claude, Code, Claude
          for (let i = 0; i < 5; i++) typed([0, 2], 0);        // „Cl“ … „Claude“
          jump(2); jump(0); jump(2);                           // Eingabe, Eingabe, Umschalt+Eingabe
          return { live: [...highlights, active, top] };
        }
        """;

    [Fact]
    public void Kanarienvogel_ohne_Patch_Ablauf_des_Search_Addons() => Check(AddonRun + """
        const list = newCore()._decorationService._decorations;
        const run = addonRun(list);
        const lost = run.live.filter(d => !at(list, d.marker.line).includes(d.name)).map(d => d.name);
        eq(lost.length > 0, true, 'ohne Patch findet forEachByKey lebende Dekorationen nicht: ' + lost.join(', '));
        eq(names(list).length > run.live.length, true, 'Leichen im Feld: ' + names(list).length + ' statt ' + run.live.length);
        """);

    [Fact]
    public void Mit_Patch_Ablauf_des_Search_Addons() => Check(AddonRun + """
        const core = newCore();
        const list = core._decorationService._decorations;
        installDecorationListFix(core);
        const run = addonRun(list);
        eq(names(list).sort(), run.live.map(d => d.name).sort(), 'nur die lebenden Einträge');
        eq(at(list, 0).sort(), run.live.filter(d => d.marker.line === 0).map(d => d.name).sort(), 'Zeile 0');
        eq(at(list, 2).sort(), run.live.filter(d => d.marker.line === 2).map(d => d.name).sort(), 'Zeile 2: Treffer, aktiver, obere Ebene');
        """);

    [Fact]
    public void Mit_Patch_auch_wenn_der_eigene_Marker_schon_frei_ist() => Check("""
        // Fällt eine Zeile aus dem Verlauf oder wird gelöscht (CSI M), gibt xterm.js zuerst den Marker frei
        // (Zeile -1) und dann die Dekoration – ihr Schlüssel ist beim Löschen schon -1.
        const core = newCore();
        const list = core._decorationService._decorations;
        const x = deco('x', 0), a = deco('a', 1), c = deco('c', 2), d = deco('d', 3), e = deco('e', 4), f = deco('f', 5);
        for (const item of [x, a, c, d, e, f]) list.insert(item);
        idle();
        a.marker.line = -1;
        eq(list.delete(a), false, 'ohne Patch: Binärsuche nach -1 verfehlt a');
        eq(installDecorationListFix(core), true, 'eingehängt');
        eq(list.delete(a), true, 'mit Patch gelöscht trotz Schlüssel -1');
        idle();
        eq(names(list), ['x', 'c', 'd', 'e', 'f'], 'keine Leiche');
        eq(list.delete(a), false, 'zweites Löschen findet nichts');
        eq(list.delete(deco('fremd', 1)), false, 'unbekannter Eintrag');
        """);

    [Fact]
    public void Ohne_die_Interna_bleibt_alles_unverändert() => Check("""
        eq(installDecorationListFix(undefined), false, 'kein Kern');
        eq(installDecorationListFix({}), false, 'leerer Kern');
        eq(installDecorationListFix({ _decorationService: {} }), false, 'ohne Liste');
        const half = { delete() { return true; }, _array: [] };
        const before = half.delete;
        eq(installDecorationListFix({ _decorationService: { _decorations: half } }), false, 'ohne _flushCleanupDeleted');
        eq(half.delete === before, true, 'delete nicht angefasst');
        """);

    [Fact]
    public void Kanarienvogel_xterm_js_und_Search_Addon_haben_die_angenommenen_Interna()
    {
        var xterm = VendorFile("xterm.js");
        string[] assumptions =
        [
            "this._decorationService=this._instantiationService.createInstance(", // Kern hält den DecorationService
            "this._decorations=new n.SortedList((e=>e?.marker.line))",           // Schlüssel = aktuelle Zeile des Markers
            "this.isDisposed||(this.isDisposed=!0,this.line=-1,",                  // Marker.dispose setzt die Zeile auf -1
            "this._decorations.delete(t)&&this._onDecorationRemoved.fire(t)",       // Freigabe der Dekoration löscht aus der Liste
            "}_flushCleanupDeleted(){",                                             // vom Patch benutzt
            "}_flushCleanupInserted(){",
            "delete(e){if(this._flushCleanupInserted(),0===this._array.length)return!1;",
        ];
        foreach (var text in assumptions)
            Assert.True(xterm.Contains(text, StringComparison.Ordinal), $"xterm.js enthält nicht mehr: {text}");

        // Das Addon gibt mit jeder Dekoration sofort ihren Marker frei (DecorationManager._createResultDecorations).
        var search = VendorFile("addon-search.js");
        Assert.True(search.Contains("e.push(r),e.push(n.onRender(", StringComparison.Ordinal), "addon-search.js: Marker nicht mehr in der Freigabeliste");
        Assert.True(search.Contains("e.push(n.onDispose((()=>(0,i.dispose)(e))))", StringComparison.Ordinal), "addon-search.js: Freigabe mit der Dekoration fehlt");

        // Worauf search-session.js baut: Die Neusuche nach Ausgabe (_updateMatches) liest den Suchtext
        // erst beim Auslösen und ruft findPrevious über die Instanz auf – nur so landet sie in dem Ersatz, den die
        // Sitzung am Addon-Objekt einsetzt. clearDecorations() ohne Argument vergisst den Suchtext; sonst legte das
        // Addon bei gleichem Text keine neuen Dekorationen an (refresh, Themenwechsel).
        Assert.True(search.Contains(
            "const e=this._state.cachedSearchTerm;this._state.clearCachedTerm(),this.findPrevious(e,{...this._state.lastSearchOptions,incremental:!0},{noScroll:!0})",
            StringComparison.Ordinal), "addon-search.js: _updateMatches ruft this.findPrevious nicht mehr so auf");
        Assert.True(search.Contains(
            "clearDecorations(e){this._resultTracker.clearSelectedDecoration(),this._decorationManager?.clearHighlightDecorations(),this._resultTracker.clearResults(),e||this._state.clearCachedTerm()}",
            StringComparison.Ordinal), "addon-search.js: clearDecorations() vergisst den Suchtext nicht mehr");

        // Worauf terminal.js baut (searchCacheInvalidator, F14 (h)): Das Addon hält seinen Zeilen-Cache in _lineCache (ein
        // MutableDisposable, value ist nach der Freigabe undefined), die Engine liest aus derselben Instanz, und
        // _destroyLinesCache verwirft die Zeilen. Das Verhalten prüft SearchLineCacheTests mit dem echten Addon.
        string[] lineCache =
        [
            "this._lineCache=this._register(new t.MutableDisposable)",
            "this._lineCache.value=new n.SearchLineCache(e),this._engine=new a.SearchEngine(e,this._lineCache.value)",
            "_destroyLinesCache(){this._linesCache=void 0,this._linesCacheDisposables.clear(),this._linesCacheTimeout.clear()}",
            "get value(){return this._isDisposed?void 0:this._value}",
        ];
        foreach (var text in lineCache)
            Assert.True(search.Contains(text, StringComparison.Ordinal), $"addon-search.js enthält nicht mehr: {text}");
    }
}
