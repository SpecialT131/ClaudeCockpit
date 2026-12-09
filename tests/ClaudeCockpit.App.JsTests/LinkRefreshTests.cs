// LinkRefreshTests.cs – Tests für link-refresh.js (installLinkRefresh) und ein Kanarienvogel für xterm.js
// Zweck: Fix „Mehrfachklick auf ein Artefakt“. Der Linkifier von xterm.js 6.0.0 fragt, wenn
//        der Zeiger die Zelle wechselt oder die Zeile eines bekannten Links neu gezeichnet wird, und merkt sich die Antworten je
//        Zeile. Nach einer Größenänderung unter dem ruhenden Zeiger (die Schublade geht auf) ist der Link weg und jeder weitere
//        Strg+Klick wirkungslos.
//        Die Interna werden hier nachgebaut; der Kanarienvogel prüft, dass das mitgelieferte xterm.js sie so hat.
// Stand: 2026-12-01
namespace ClaudeCockpit.App.JsTests;

public sealed class LinkRefreshTests
{
    // Nachbau des Linkifiers: _handleMouseMove fragt nur bei neuer Zelle, nach _wasResized auch die Zeile neu.
    private const string Setup = """
        function fakeElement() {
          const handlers = [];
          return {
            handlers,
            addEventListener(type, fn, capture) { handlers.push([type, fn, capture]); },
            press(ev) { for (const [type, fn] of handlers) if (type === 'mousedown') fn(ev); },
          };
        }
        function fakeLinkifier({ link = { text: 'x' }, throws = false } = {}) {
          const asked = [];
          return {
            asked,
            currentLink: undefined,
            _wasResized: false,
            _lastBufferCell: { x: 5, y: 3 },
            _handleMouseMove(ev) {
              if (throws) throw new Error('kaputt');
              if (this._lastBufferCell && this._lastBufferCell.x === ev.x && this._lastBufferCell.y === ev.y) return;
              asked.push({ x: ev.x, y: ev.y, fresh: this._wasResized });
              this._wasResized = false;
              this._lastBufferCell = { x: ev.x, y: ev.y };
              this.currentLink = link;
            },
          };
        }
        const ctrl = (f = {}) => ({ button: 0, ctrlKey: true, x: 5, y: 3, ...f });
        """;

    private static void Check(string body) => JsModule.Load("link-refresh.js").Check(Setup + "\n" + body);

    [Fact]
    public void Strg_Druck_ohne_Link_fragt_die_Zelle_neu() => Check("""
        const el = fakeElement(); const linkifier = fakeLinkifier();
        eq(installLinkRefresh({ linkifier }, el), true, 'eingehängt');
        eq(el.handlers.map(h => [h[0], h[2]]), [['mousedown', true]], 'ein Empfänger, vor dem Linkifier (Erfassungsphase)');
        el.press(ctrl());
        eq(linkifier.asked, [{ x: 5, y: 3, fresh: true }], 'dieselbe Zelle, Antworten der Zeile verworfen');
        eq(linkifier.currentLink, { text: 'x' }, 'der Link ist vor dem Drücken wieder da');
        """);

    [Fact]
    public void Ein_bekannter_Link_bleibt_unberuehrt() => Check("""
        const el = fakeElement(); const linkifier = fakeLinkifier();
        installLinkRefresh({ linkifier }, el);
        linkifier.currentLink = { text: 'da' };
        el.press(ctrl());
        eq([linkifier.asked, linkifier._wasResized, linkifier.currentLink], [[], false, { text: 'da' }], 'kein Neufragen (Pfade antworten erst später)');
        """);

    [Fact]
    public void Nur_Strg_und_die_linke_Taste() => Check("""
        const el = fakeElement(); const linkifier = fakeLinkifier();
        installLinkRefresh({ linkifier }, el);
        el.press(ctrl({ ctrlKey: false }));
        el.press(ctrl({ button: 1 }));
        el.press(ctrl({ button: 2 }));
        eq([linkifier.asked, linkifier._lastBufferCell], [[], { x: 5, y: 3 }], 'nichts angefasst');
        """);

    [Fact]
    public void Ein_Fehler_der_Interna_stoert_den_Klick_nicht() => Check("""
        const el = fakeElement(); const linkifier = fakeLinkifier({ throws: true });
        installLinkRefresh({ linkifier }, el);
        el.press(ctrl());
        eq(linkifier.currentLink, undefined, 'kein Link, kein Fehler nach außen');
        """);

    [Fact]
    public void Ohne_die_Interna_bleibt_alles_unveraendert() => Check("""
        const el = fakeElement();
        eq(installLinkRefresh(undefined, el), false, 'kein Kern');
        eq(installLinkRefresh({}, el), false, 'kein Linkifier');
        eq(installLinkRefresh({ linkifier: { _handleMouseMove() {} } }, el), false, 'Felder fehlen');
        eq(installLinkRefresh({ linkifier: fakeLinkifier() }, null), false, 'kein Element');
        eq(el.handlers, [], 'kein Empfänger');
        """);

    [Fact]
    public void Kanarienvogel_xterm_js_hat_die_angenommenen_Interna()
    {
        var xterm = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vendor", "xterm", "xterm.js"));
        string[] assumptions =
        [
            "get linkifier(){return this._linkifier.value}",
            "createInstance(M.Linkifier,this.screenElement)",                         // Empfänger am Kind des Elements: Erfassung am Element kommt vorher
            "get currentLink(){return this._currentLink}",
            "onResize((()=>{this._clearCurrentLink(),this._wasResized=!0}))",
            "_handleMouseMove(e){this._lastMouseEvent=e;",
            "this._lastBufferCell&&t.x===this._lastBufferCell.x&&t.y===this._lastBufferCell.y||(this._handleHover(t),this._lastBufferCell=t)",
            "_handleHover(e){if(this._activeLine!==e.y||this._wasResized)return this._clearCurrentLink(),this._askForLink(e,!1),void(this._wasResized=!1)",
            "_handleMouseDown(){this._mouseDownLink=this._currentLink}",
            // Ein Anbieter zählt erst, wenn alle mit kleinerer Nummer ohne Link geantwortet haben (Adressen vor den Pfaden, terminal.js).
            "for(let t=0;t<e;t++)this._activeProviderReplies.has(t)&&!this._activeProviderReplies.get(t)||(r=!0)",
            // Ohne bekannten Link fragt auch ein Neuzeichnen nicht neu.
            "onRenderedViewportChange((e=>{if(!this._currentLink)return;",
        ];
        foreach (var text in assumptions)
            Assert.True(xterm.Contains(text, StringComparison.Ordinal), $"xterm.js enthält nicht mehr: {text}");
    }

    // Adressen stehen sofort fest, Pfade erst nach einer Frage an den Host: Stünden die Pfade vorn, käme eine Adresse in einer Zeile mit
    // einem unbestätigten Pfad für diesen Klick zu spät.
    [Fact]
    public void Adressen_antworten_vor_den_Pfaden()
    {
        var terminal = File.ReadAllText(Path.Combine(JsModule.Root, "terminal.js"));
        var web = terminal.IndexOf("new WebLinksAddon.WebLinksAddon(", StringComparison.Ordinal);
        var paths = terminal.IndexOf("term.registerLinkProvider(pathLinks.provider);", StringComparison.Ordinal);
        Assert.True(web >= 0 && paths > web, "Der Anbieter der Pfade steht vor dem der Adressen.");
    }

    // Die Verdrahtung in createTerminal braucht xterm.js und das DOM; gesperrt ist die Form des Aufrufs (nach term.open).
    [Fact]
    public void Terminal_haengt_die_Auffrischung_nach_open_ein()
    {
        var terminal = File.ReadAllText(Path.Combine(JsModule.Root, "terminal.js"));
        var open = terminal.IndexOf("term.open(container);", StringComparison.Ordinal);
        var install = terminal.IndexOf("installLinkRefresh(term._core, term.element)", StringComparison.Ordinal);
        Assert.True(open >= 0 && install > open, "installLinkRefresh fehlt oder steht vor term.open");
    }
}
