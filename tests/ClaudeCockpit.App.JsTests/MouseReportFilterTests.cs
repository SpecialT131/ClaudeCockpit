// MouseReportFilterTests.cs – Tests für mouse-report-filter.js (installMouseReportFilter) und ein Kanarienvogel für xterm.js
// Zweck: Im Vollbildmodus meldet Claude jede Mausbewegung an (any-event, SGR). xterm.js 6.0.0 gibt jede Mausmeldung
//        als Nutzereingabe weiter (CoreMouseService.triggerMouseEvent → triggerDataEvent(…, true)), und die Auswahl
//        hängt an jeder Nutzereingabe (SelectionService: onUserInput → clearSelection). Eine Umschalt-Auswahl
//        verschwand deshalb bei der ersten Mausbewegung nach dem Loslassen. Windows Terminal hebt
//        die Auswahl bei Mausmeldungen nicht auf (ControlInteractivity::PointerMoved). Der Filter setzt „Nutzereingabe“
//        für Mausmeldungen auf false. Die Interna werden hier nachgebaut; der Kanarienvogel prüft, dass das
//        mitgelieferte xterm.js sie so hat (bei einem Update wird er rot, statt dass der Fehler still zurückkommt).
// Stand: 2026-11-25
namespace ClaudeCockpit.App.JsTests;

public sealed class MouseReportFilterTests
{
    // Nachbau der beiden Dienste: Die Mausmeldung ruft triggerDataEvent auf demselben coreService wie xterm.js.
    private const string Core = """
        function fakeCore({ report = '\u001b[<35;10;5M', throws = false } = {}) {
          const calls = [];
          const coreService = { triggerDataEvent(data, wasUserInput = false) { calls.push([data, wasUserInput]); } };
          const coreMouseService = {
            _coreService: coreService,
            triggerMouseEvent(event) {
              if (throws) throw new Error('kaputt');
              this._coreService.triggerDataEvent(report, true);
              return event.result;
            },
          };
          return { calls, core: { coreService, coreMouseService } };
        }
        """;

    private static void Check(string body) => JsModule.Load("mouse-report-filter.js").Check(Core + "\n" + body);

    [Fact]
    public void Mausmeldung_gilt_nicht_als_Nutzereingabe() => Check("""
        const f = fakeCore();
        eq(installMouseReportFilter(f.core), true, 'eingehängt');
        eq(f.core.coreMouseService.triggerMouseEvent({ result: true }), true, 'Rückgabe der Mausmeldung bleibt');
        eq(f.calls, [['\u001b[<35;10;5M', false]], 'Mausmeldung mit wasUserInput false');
        """);

    [Fact]
    public void Andere_Eingaben_bleiben_wie_sie_sind() => Check("""
        const f = fakeCore();
        installMouseReportFilter(f.core);
        f.core.coreService.triggerDataEvent('a', true);
        f.core.coreService.triggerDataEvent('\u001b[?5u', false);
        f.core.coreService.triggerDataEvent('b');
        eq(f.calls, [['a', true], ['\u001b[?5u', false], ['b', false]], 'Tasten, Antworten, Standardwert');
        """);

    [Fact]
    public void Fehler_in_der_Mausmeldung_setzt_den_Merker_zurück() => Check("""
        const f = fakeCore({ throws: true });
        installMouseReportFilter(f.core);
        let thrown = false;
        try { f.core.coreMouseService.triggerMouseEvent({}); } catch { thrown = true; }
        eq(thrown, true, 'der Fehler geht weiter');
        f.core.coreService.triggerDataEvent('a', true);
        eq(f.calls, [['a', true]], 'danach ist eine Taste wieder Nutzereingabe');
        """);

    [Fact]
    public void Ohne_die_Interna_bleibt_alles_unverändert() => Check("""
        eq(installMouseReportFilter(undefined), false, 'kein Kern');
        eq(installMouseReportFilter({}), false, 'leerer Kern');
        const onlyService = { coreService: { triggerDataEvent() {} } };
        const before = onlyService.coreService.triggerDataEvent;
        eq(installMouseReportFilter(onlyService), false, 'ohne coreMouseService');
        eq(onlyService.coreService.triggerDataEvent === before, true, 'coreService nicht angefasst');
        eq(installMouseReportFilter({ coreService: {}, coreMouseService: { triggerMouseEvent() {} } }), false, 'triggerDataEvent fehlt');
        """);

    [Fact]
    public void Kanarienvogel_xterm_js_hat_die_angenommenen_Interna()
    {
        var xterm = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vendor", "xterm", "xterm.js"));
        string[] assumptions =
        [
            "this._core=this._register(new",                                  // öffentliches Terminal hält den Kern
            "this.coreService=this._register(this._instantiationService.createInstance(",
            "this.coreMouseService=this._register(this._instantiationService.createInstance(",
            "this._coreService.onUserInput((()=>{this.hasSelection&&this.clearSelection()}))", // Auswahl hängt an Nutzereingabe
            "this._coreService.triggerDataEvent(t,!0)",                       // Mausmeldung als Nutzereingabe
        ];
        foreach (var text in assumptions)
            Assert.True(xterm.Contains(text, StringComparison.Ordinal), $"xterm.js enthält nicht mehr: {text}");
        var mouse = xterm.IndexOf("triggerMouseEvent(e){", StringComparison.Ordinal);
        Assert.True(mouse >= 0, "triggerMouseEvent fehlt");
        var report = xterm.IndexOf("this._coreService.triggerDataEvent(t,!0)", mouse, StringComparison.Ordinal);
        Assert.True(report > mouse && report - mouse < 1200, "triggerDataEvent(…, true) steht nicht mehr in triggerMouseEvent");
    }

    // swallow lässt Drücken und Loslassen eines Strg+Klicks über einem Link weg, Bewegungen gehen weiter.
    private const string Swallow = """
        function fakeClaudeCore() {
          const sent = [];
          const coreService = { triggerDataEvent(data, wasUserInput = false) { sent.push(data); } };
          const coreMouseService = {
            _coreService: coreService,
            triggerMouseEvent(event) { this._coreService.triggerDataEvent(`${event.action}:${event.button}`, true); return true; },
          };
          return { sent, core: { coreService, coreMouseService } };
        }
        const ev = (action, o = {}) => ({ col: 1, row: 1, button: 0, action, ctrl: false, shift: false, ...o });
        let overLink = true;
        const swallowCtrl = e => overLink && e.button === 0 && e.ctrl && !e.shift;
        """;

    [Fact]
    public void Strg_Klick_über_einem_Link_entfällt_samt_Loslassen() => Check(Swallow + """
        const f = fakeClaudeCore();
        eq(installMouseReportFilter(f.core, { swallow: swallowCtrl }), true, 'eingehängt');
        const m = f.core.coreMouseService;
        eq(m.triggerMouseEvent(ev(1, { ctrl: true })), false, 'Drücken entfällt');
        eq(m.triggerMouseEvent(ev(0, { ctrl: true })), false, 'Loslassen entfällt');
        eq(f.sent, [], 'nichts an Claude');
        m.triggerMouseEvent(ev(1)); m.triggerMouseEvent(ev(0));
        eq(f.sent, ['1:0', '0:0'], 'der nächste einfache Klick geht wieder an Claude');
        """);

    [Fact]
    public void Strg_Klick_neben_dem_Link_und_einfacher_Klick_gehen_an_Claude() => Check(Swallow + """
        const f = fakeClaudeCore();
        installMouseReportFilter(f.core, { swallow: swallowCtrl });
        const m = f.core.coreMouseService;
        overLink = false;
        m.triggerMouseEvent(ev(1, { ctrl: true })); m.triggerMouseEvent(ev(0, { ctrl: true }));
        overLink = true;
        m.triggerMouseEvent(ev(1)); m.triggerMouseEvent(ev(0));
        m.triggerMouseEvent(ev(1, { ctrl: true, shift: true })); m.triggerMouseEvent(ev(0, { ctrl: true, shift: true }));
        m.triggerMouseEvent(ev(1, { ctrl: true, button: 2 })); m.triggerMouseEvent(ev(0, { ctrl: true, button: 2 }));
        m.triggerMouseEvent(ev(0, { ctrl: true, button: 4 }));
        eq(f.sent, ['1:0', '0:0', '1:0', '0:0', '1:0', '0:0', '1:2', '0:2', '0:4'], 'alles wie heute');
        """);

    [Fact]
    public void Strg_Ziehen_vom_Link_sendet_nur_die_Bewegungen() => Check(Swallow + """
        const f = fakeClaudeCore();
        installMouseReportFilter(f.core, { swallow: swallowCtrl });
        const m = f.core.coreMouseService;
        m.triggerMouseEvent(ev(1, { ctrl: true }));
        m.triggerMouseEvent(ev(32, { ctrl: true, col: 5 }));
        m.triggerMouseEvent(ev(32, { col: 6 }));
        m.triggerMouseEvent(ev(0)); // Strg schon losgelassen
        eq(f.sent, ['32:0', '32:0'], 'Bewegungen ja, Drücken und Loslassen nein');
        """);

    [Fact]
    public void Loslassen_ohne_Ankunft_hebt_das_nächste_Drücken_auf() => Check(Swallow + """
        const f = fakeClaudeCore();
        installMouseReportFilter(f.core, { swallow: swallowCtrl });
        const m = f.core.coreMouseService;
        m.triggerMouseEvent(ev(1, { ctrl: true })); // das Loslassen kam nie an
        m.triggerMouseEvent(ev(1)); m.triggerMouseEvent(ev(0));
        eq(f.sent, ['1:0', '0:0'], 'der nächste Klick ist ganz');
        """);

    [Fact]
    public void Ohne_swallow_bleibt_alles_wie_heute_und_ein_Fehler_in_swallow_stört_nicht() => Check(Swallow + """
        const a = fakeClaudeCore();
        installMouseReportFilter(a.core);
        a.core.coreMouseService.triggerMouseEvent(ev(1, { ctrl: true }));
        a.core.coreMouseService.triggerMouseEvent(ev(0, { ctrl: true }));
        eq(a.sent, ['1:0', '0:0'], 'ohne Option unverändert');
        const b = fakeClaudeCore();
        installMouseReportFilter(b.core, { swallow() { throw new Error('kaputt'); } });
        b.core.coreMouseService.triggerMouseEvent(ev(1, { ctrl: true }));
        eq(b.sent, ['1:0'], 'Fehler in swallow: Meldung geht durch');
        """);

    [Fact]
    public void Kanarienvogel_ICoreMouseEvent_hat_die_Felder_und_Aktionen()
    {
        var xterm = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vendor", "xterm", "xterm.js"));
        string[] assumptions =
        [
            "triggerMouseEvent({col:i.col,row:i.row,x:i.x,y:i.y,button:s,action:r,ctrl:t.ctrlKey,alt:t.altKey,shift:t.shiftKey})", // Felder
            "case\"mousemove\":r=32",   // Bewegung = 32
            "case\"mouseup\":r=0,s=t.button<3?t.button:3",   // Loslassen = 0
            "case\"mousedown\":r=1,s=t.button<3?t.button:3", // Drücken = 1
            "r=i<0?0:1,s=4",             // Rad: Knopf 4
            "s.mouseup&&this._document.addEventListener(\"mouseup\",s.mouseup)", // Loslassen kommt auch außerhalb des Terminals
        ];
        foreach (var text in assumptions)
            Assert.True(xterm.Contains(text, StringComparison.Ordinal), $"xterm.js enthält nicht mehr: {text}");
    }
}
