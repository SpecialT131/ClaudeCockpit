// PointerFocusTests.cs – Tests für pointer-focus.js (Schaltflächen nehmen dem Terminal mit der Maus den Fokus nicht)
// Stand: 2026-10-24
namespace ClaudeCockpit.App.JsTests;

public sealed class PointerFocusTests
{
    private const string FakeDom = """
        class FakeElement {
          constructor(tag, extra = {}) {
            this.tagName = tag.toUpperCase(); this.parentElement = null; this.dataset = {}; this.disabled = false;
            this.isConnected = true; this.rendered = true;
            Object.assign(this, extra);
          }
          getClientRects() { return this.rendered ? [{ width: 10, height: 10 }] : []; }
        }
        const make = (tag, parent = null, extra = {}) => { const e = new FakeElement(tag, extra); e.parentElement = parent; return e; };
        const listeners = [];
        const doc = {
          activeElement: null,
          addEventListener(type, fn, capture) { listeners.push({ type, fn, capture: !!capture }); },
        };
        doc.documentElement = make('html');
        doc.body = make('body', doc.documentElement);
        doc.activeElement = doc.body;
        const fire = (type, target, extra = {}) => {
          const ev = Object.assign({ type, target, detail: 1, prevented: false, preventDefault() { this.prevented = true; } }, extra);
          for (const l of listeners.filter(x => x.type === type && x.capture)) l.fn(ev);
          for (const l of listeners.filter(x => x.type === type && !x.capture)) l.fn(ev);
          return ev;
        };
        const sidebar = make('aside', doc.body);
        const pin = make('button', sidebar);
        const pinIcon = make('svg', pin);
        const pinPath = make('path', pinIcon);
        const label = make('span', sidebar);
        const off = make('button', sidebar, { disabled: true });
        const detail = make('section', doc.body);
        detail.dataset.pointerFocus = 'take';
        const detailButton = make('button', make('div', detail));
        const tileMain = make('button', sidebar);
        tileMain.dataset.pointerFocus = 'take';
        const input = make('input', doc.body);
        const terminal = make('textarea', make('div', doc.body));

        """;

    private static void Check(string body) => JsModule.Load("pointer-focus.js").Check(FakeDom + body);

    [Fact]
    public void Schaltfläche_hinter_dem_Ziel_ohne_Ausnahmen() => Check("""
        eq(pointerFocusButton(pin) === pin, true, 'Knopf selbst');
        eq(pointerFocusButton(pinPath) === pin, true, 'Symbol im Knopf (SVG-Pfad) → der Knopf');
        eq(pointerFocusButton(label), null, 'Text außerhalb eines Knopfs');
        eq(pointerFocusButton(input), null, 'Eingabefeld (kein Knopf)');
        eq(pointerFocusButton(off), null, 'deaktivierter Knopf');
        eq(pointerFocusButton(detailButton), null, 'Knopf in einem Bereich mit data-pointer-focus="take"');
        eq(pointerFocusButton(tileMain), null, 'Knopf mit data-pointer-focus="take"');
        eq(pointerFocusButton(null), null, 'ohne Ziel');
        eq(pointerFocusButton(doc.body), null, 'body');
        """);

    [Fact]
    public void Fokus_im_Nichts() => Check("""
        doc.activeElement = null;
        eq(focusIsNowhere(doc), true, 'kein aktives Element');
        doc.activeElement = doc.body;
        eq(focusIsNowhere(doc), true, 'body');
        doc.activeElement = doc.documentElement;
        eq(focusIsNowhere(doc), true, 'html');
        doc.activeElement = terminal;
        eq(focusIsNowhere(doc), false, 'Terminal (gezeichnet, im Dokument)');
        doc.activeElement = pin;
        eq(focusIsNowhere(doc), false, 'sichtbarer Knopf');
        pin.rendered = false;
        eq(focusIsNowhere(doc), true, 'ausgeblendeter Knopf (keine Boxen, z. B. hidden)');
        pin.rendered = true;
        pin.isConnected = false;
        eq(focusIsNowhere(doc), true, 'entfernter Knopf');
        """);

    [Fact]
    public void Mausdruck_auf_Schaltfläche_ohne_Fokuswechsel() => Check("""
        let lost = 0;
        installPointerFocusGuard(doc, { onFocusLost: () => { lost++; } });
        eq(listeners.filter(l => l.type === 'mousedown').map(l => l.capture), [true], 'mousedown in der Erfassungsphase');
        doc.activeElement = terminal;
        eq(fire('mousedown', pinPath).prevented, true, 'Druck auf „Anheften“ (Symbol): ohne Standardaktion');
        eq(fire('click', pinPath).prevented, false, 'click wirkt weiter');
        eq(lost, 0, 'Fokus im Terminal: nichts zu tun');
        eq(fire('mousedown', label).prevented, false, 'Druck auf Text: Standard');
        eq(fire('mousedown', input).prevented, false, 'Druck ins Eingabefeld: Standard');
        eq(fire('mousedown', off).prevented, false, 'Druck auf deaktivierten Knopf: Standard');
        eq(fire('mousedown', detailButton).prevented, false, 'Detailansicht: Standard (Fokus wie im Browser)');
        eq(fire('mousedown', tileMain).prevented, false, 'Kachel, die die Detailansicht öffnet: Standard');
        """);

    [Fact]
    public void Verlorener_Fokus_nach_Mausklick_geht_an_onFocusLost() => Check("""
        let lost = 0;
        installPointerFocusGuard(doc, { onFocusLost: () => { lost++; } });
        // Fokus in einem Bereich, den der Klick ausblendet (z. B. Auswahl des Schalters, Seitenleiste über „Agenten“)
        const picked = make('button', make('div', doc.body));
        doc.activeElement = picked;
        fire('mousedown', pin);
        picked.rendered = false;
        fire('click', pin);
        eq(lost, 1, 'Mausklick, danach Fokus auf einem ausgeblendeten Element → onFocusLost');
        doc.activeElement = doc.body;
        fire('mousedown', pin);
        fire('click', pin);
        eq(lost, 2, 'Mausklick, Fokus auf body → onFocusLost');
        doc.activeElement = picked;
        picked.rendered = true;
        fire('mousedown', pin);
        fire('click', pin);
        eq(lost, 2, 'Fokus noch auf einem sichtbaren Element → nichts');
        doc.activeElement = doc.body;
        fire('click', pin, { detail: 0 });
        eq(lost, 2, 'Klick über die Tastatur (detail 0) → nie');
        fire('mousedown', detailButton);
        fire('click', detailButton);
        eq(lost, 2, 'Ausnahme (Detailansicht) → nie');
        fire('mousedown', label);
        fire('click', pin);
        eq(lost, 2, 'click ohne vorigen Druck auf einen Knopf (Druck auf Text) → nie');
        """);

    [Fact]
    public void Ohne_onFocusLost_wirft_der_Wächter_nicht() => Check("""
        installPointerFocusGuard(doc);
        doc.activeElement = doc.body;
        eq(fire('mousedown', pin).prevented, true, 'Druck ohne Standardaktion');
        fire('click', pin);
        eq(true, true, 'kein Fehler ohne onFocusLost');
        """);
}
