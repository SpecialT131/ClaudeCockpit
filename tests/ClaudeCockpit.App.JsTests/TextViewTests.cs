// TextViewTests.cs – Tests für text-view.js (Text-Ansicht eines Vorschau-Reiters) an einem Schein-DOM
// Zweck: hält fest, was die Text-Ansicht selbst tut: Text mit
//        Zeilennummern ab firstLine, Einfärbung von .json/.xml bis 256 KiB, gekürzte Zeilen mit dem Hinweis nur im
//        Attribut, Steuerzeichen und Markup als ein Textknoten; gleicher Inhalt zeichnet nicht neu; Lesestelle nach
//        Zeilennummer (position, restore, auch mit neuem firstLine), .log ganz unten → Ende; Sprung zu einer Zeile auf
//        ein Drittel der Höhe; markierte Zeile über das Neuzeichnen; oberste Zeile und Zeile für den Editor; Bereich
//        eines Treffers über gefärbte Abschnitte (Quelle der Suche im Reiter); Umbruchzeichen in der Zeile als
//        Steuerbild, ohne Nummern und Treffer zu verschieben. Aus PreviewPaneTests ausgelagert. Schein-DOM nach PreviewPaneTests (eigene Kopie: style.setProperty, Bildlaufwerte,
//        document.createRange). Blick der Quelle (visibleLines, isVisible).
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class TextViewTests
{
    private const string FakeDom = """
        const sibling = node => {
          const parent = node.parentNode;
          return parent ? parent.childNodes[parent.childNodes.indexOf(node) + 1] ?? null : null;
        };
        class FakeText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
          get nextSibling() { return sibling(this); }
          contains(other) { return other === this; }
        }
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = '';
            this.style = { props: {}, setProperty(k, v) { this.props[k] = v; } };
            this.scrollTop = 0; this.scrollLeft = 0; this.scrollHeight = 0; this.clientHeight = 0;
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          insertBefore(node, ref) {
            if (node.parentNode) node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1);
            const at = ref ? this.childNodes.indexOf(ref) : this.childNodes.length;
            this.childNodes.splice(at < 0 ? this.childNodes.length : at, 0, node);
            node.parentNode = this;
            return node;
          }
          appendChild(node) { return this.insertBefore(node, null); }
          append(...nodes) { for (const n of nodes) this.insertBefore(typeof n === 'object' ? n : new FakeText(n), null); }
          replaceChildren(...nodes) {
            for (const c of this.childNodes) c.parentNode = null;
            this.childNodes = [];
            this.append(...nodes);
          }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { this.replaceChildren(); if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
        }
        class FakeRange {
          setStart(node, offset) { this.start = [node, offset]; }
          setEnd(node, offset) { this.end = [node, offset]; }
        }
        globalThis.document = {
          createElement: tag => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
          createRange: () => new FakeRange(),
        };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];
        const numbered = (count, from = 1) => Array.from({ length: count }, (_, i) => 'Zeile ' + (i + from)).join('\n');
        const content = (text, firstLine = 1) => ({ text, firstLine });

        """;

    private static void Check(string body) => JsModule.Load("text-view.js", "preview-text.js").Check(FakeDom + body);

    [Fact]
    public void Text_mit_Nummern_Einfärbung_und_Kürzung() => Check("""
        const body = new FakeElement('div');
        const view = createTextView(body, { flavor: 'json' });
        const long = '"b": "' + 'x'.repeat(10000) + '"';
        eq(view.render(content('{"a": 1,\n' + long + '\n')), true, 'gezeichnet');
        eq([one(body, 'preview__gutter').textContent, one(body, 'preview__gutter').getAttribute('aria-hidden')], ['1\n2', 'true'], 'Nummern, für Screenreader verborgen');
        eq([byClass(body, 'code-key').map(n => n.textContent), byClass(body, 'code-number').map(n => n.textContent)], [['"a"', '"b"'], ['1']], 'eingefärbt');
        eq([one(body, 'preview__cut').dataset.more, one(body, 'preview__cut').textContent], ['+7 Zeichen', ''], 'gekürzte Zeile: Hinweis nur im Attribut');
        eq(one(body, 'preview__text').textContent, '{"a": 1,\n' + long.slice(0, 10000), 'Text = gezeigte Fassung');
        eq([view.textElement === one(body, 'preview__text'), view.firstLine, view.lines.length], [true, 1, 2], 'Ansicht kennt Text und Zeilen');

        const roh = new FakeElement('div');
        createTextView(roh, { flavor: 'plain' }).render(content('a\u0000b\r\n\u001b[1mc<b>"x"</b>'));
        const text = one(roh, 'preview__text');
        eq([text.textContent, text.childNodes.map(n => n.nodeType)], ['a\u0000b\n\u001b[1mc<b>"x"</b>', [3]], 'Steuerzeichen und Markup als ein Textknoten');

        const gross = new FakeElement('div');
        createTextView(gross, { flavor: 'json' }).render(content('{"k": 1}\n' + ' '.repeat(262144)));
        eq(byClass(gross, 'code-key').length, 0, 'über 256 KiB ungefärbt');
        """);

    [Fact]
    public void Lesestelle_nach_Zeilennummer_und_Sprung() => Check("""
        const body = new FakeElement('div');
        body.clientHeight = 300;
        const view = createTextView(body, { flavor: 'plain' });
        view.render(content(numbered(300)));
        const drawn = one(body, 'preview__text');
        eq([view.render(content(numbered(300))), one(body, 'preview__text') === drawn], [false, true], 'gleicher Inhalt: nichts neu gezeichnet');
        body.scrollTop = 149 * 18 + 5;
        body.scrollLeft = 30;
        const pos = view.position();
        eq(pos, { kind: 'anchor', anchor: { line: 150, offset: 5 }, left: 30 }, 'Lesestelle: Zeile 150 und Rest');
        eq([view.topLine(), view.editorLine()], [150, 150], 'oberste sichtbare Zeile');
        eq(view.render(content(numbered(300, 101), 101)), true, 'neues firstLine: neu gezeichnet');
        body.scrollTop = 0;
        body.scrollLeft = 0;
        view.restore(pos);
        eq([body.scrollTop, body.scrollLeft], [(150 - 101) * 18 + 5, 30], 'neues firstLine: Lesestelle nach Zeilennummer');
        view.restore({ kind: 'anchor', anchor: { line: 50, offset: 7 }, left: 0 });
        eq(body.scrollTop, 0, 'Zeile weggefallen: Anfang');
        view.restore({ kind: 'line', line: 120 });
        eq([body.scrollTop, body.scrollLeft], [(120 - 101) * 18 - 100, 0], 'Sprung: Zeile auf einem Drittel der Höhe');
        view.restore({ kind: 'top', top: 40, left: 3 });
        eq([body.scrollTop, body.scrollLeft], [40, 3], 'Bildlaufwerte');
        eq([view.topLine({ kind: 'end' }), view.topLine({ kind: 'anchor', anchor: { line: 222, offset: 0 } })], [101, 222], 'oberste Zeile aus einer gemerkten Lesestelle');
        eq([view.editorLine(null), view.editorLine({ kind: 'anchor', anchor: { line: 9999, offset: 0 } }), view.editorLine({ kind: 'anchor', anchor: { line: 5, offset: 0 } })],
           [101, 400, 101], 'Zeile für den Editor bleibt im gezeigten Text');
        eq(createTextView(new FakeElement('div'), {}).editorLine(), 1, 'ohne Text: Zeile 1');

        const logBody = new FakeElement('div');
        const log = createTextView(logBody, { flavor: 'log' });
        log.render(content(numbered(200)));
        logBody.scrollHeight = 3600;
        logBody.clientHeight = 400;
        logBody.scrollTop = 3200;
        eq(log.position(), { kind: 'end' }, '.log ganz unten: Ende');
        logBody.scrollTop = 1000;
        eq(log.position().kind, 'anchor', '.log hochgerollt: Zeilennummer');
        logBody.scrollHeight = 3690;
        log.restore({ kind: 'end' });
        eq(logBody.scrollTop, 3690, 'Ende');
        """);

    [Fact]
    public void Markierte_Zeile_bleibt_über_das_Neuzeichnen() => Check("""
        const body = new FakeElement('div');
        const view = createTextView(body, { flavor: 'plain' });
        view.mark(120);
        view.render(content(numbered(300)));
        const mark = () => one(body, 'preview__mark');
        eq([mark().hidden, mark().style.props['--preview-mark-index'], mark().getAttribute('aria-hidden')], [false, '119', 'true'], 'Zeile 120 markiert');
        view.render(content(numbered(300, 101), 101));
        eq([mark().hidden, mark().style.props['--preview-mark-index']], [false, '19'], 'neu gezeichnet: Markierung nach Zeilennummer');
        view.mark(30);
        eq(mark().hidden, true, 'Zeile nicht im Text: keine Markierung');
        view.mark(null);
        eq(mark().hidden, true, 'keine Markierung');
        """);

    [Fact]
    public void Treffer_über_gefärbte_Abschnitte() => Check("""
        const view = createTextView(new FakeElement('div'), { flavor: 'json' });
        view.render(content('{"name": "x"}'));
        const hits = findAll(view.findSource.lines, 'name": "x');
        eq(hits.length, 1, 'ein Treffer');
        const r = view.findSource.rangeFor(hits[0]);
        eq([r.start[0].data, r.start[1], r.end[0].data, r.end[1]], ['"name"', 1, '"x"', 2], 'Treffer über gefärbte Abschnitte');
        eq(view.findSource.rangeFor({ line: 7, start: 0, length: 1 }), null, 'Zeile außerhalb: kein Bereich');
        """);

    // Umbruchzeichen in der Zeile (\r aus Fortschrittsausgaben, \f, U+2028 in JSON) als Steuerbild;
    // Suche und Versätze bleiben auf dem Text der Datei.
    [Fact]
    public void Umbruchzeichen_in_der_Zeile_verschieben_nichts() => Check("""
        const body = new FakeElement('div');
        const view = createTextView(body, { flavor: 'plain' });
        view.render(content('Fortschritt 10%\rFortschritt 20%\nseite\u000cneu\nende'));
        eq(one(body, 'preview__text').textContent, 'Fortschritt 10%\u240dFortschritt 20%\nseite\u240cneu\nende', 'Steuerbilder in der Anzeige');
        eq(one(body, 'preview__gutter').textContent, '1\n2\n3', 'Nummern passen');
        eq(view.findSource.lines.map(l => l.text), ['Fortschritt 10%\rFortschritt 20%', 'seite\u000cneu', 'ende'], 'Suche auf dem Text der Datei');
        const r = view.findSource.rangeFor(findAll(view.findSource.lines, '20%')[0]);
        eq(r.start[0].data.slice(r.start[1], r.end[1]), '20%', 'Treffer hinter dem Steuerbild an der richtigen Stelle');

        const json = new FakeElement('div');
        createTextView(json, { flavor: 'json' }).render(content('{"t": "a\u2028b"}'));
        eq(byClass(json, 'code-string').map(n => n.textContent), ['"a\u2424b"'], 'JSON: Zeilentrenner in einer Zeichenkette als Steuerbild');
        """);

    // F\u00fcr eine mitgegebene Suche ohne Bildlauf (Ab- und Andocken) sagt die
    // Quelle, welche Zeilen im Blick sind (auch angeschnittene) und ob ein Treffer ganz sichtbar ist \u2013 senkrecht nach
    // seiner Zeile, waagerecht nach dem Rechteck des Bereichs rechts der stehenden Nummern.
    [Fact]
    public void Quelle_der_Suche_kennt_den_Blick() => Check("""
        const body = new FakeElement('div');
        body.clientHeight = 360;
        const view = createTextView(body, { flavor: 'plain' });
        const src = view.findSource;
        eq(src.visibleLines(), null, 'ohne Text: nichts im Blick');
        view.render(content(numbered(300)));
        body.scrollTop = 83 * 18 + 6;
        eq(src.visibleLines(), { first: 84, last: 104 }, 'Zeile 84 oben angeschnitten bis Zeile 104 unten angeschnitten');
        const hit = line => ({ line, start: 0, length: 5 });
        eq([84, 85, 103, 104].map(n => src.isVisible(hit(n), null)), [false, true, true, false], 'ganz sichtbar nur 85\u2013103');
        body.getBoundingClientRect = () => ({ left: 0, right: 400, top: 0, bottom: 360 });
        const range = (left, right) => ({ getBoundingClientRect: () => ({ left, right }) });
        eq([src.isVisible(hit(90), range(50, 90)), src.isVisible(hit(90), range(380, 420)), src.isVisible(hit(90), range(-10, 20))],
           [true, false, false], 'waagerecht: nur ganz im Blick');
        one(body, 'preview__gutter').offsetWidth = 40;
        eq([src.isVisible(hit(90), range(30, 60)), src.isVisible(hit(90), range(45, 60))], [false, true], 'hinter den stehenden Nummern: nicht sichtbar');
        eq([src.isVisible(hit(90), range(39.4, 60)), src.isVisible(hit(90), range(38.5, 60)), src.isVisible(hit(90), range(50, 400.6))], [true, false, true],
           'Rauchtest D1: offsetWidth gerundet – bis 1 px Überstand gilt als im Blick (Treffer am Zeilenanfang)');
        view.render(content(numbered(50, 201), 201));
        body.scrollTop = 40 * 18;
        eq(src.visibleLines(), { first: 241, last: 250 }, 'neues firstLine; unten h\u00f6chstens die letzte Zeile');
        """);

    /// <summary>Hinweis der gekürzten Zeile in Englisch.</summary>
    [Fact]
    public void Gekürzte_Zeile_englisch() => JsModule.LoadWithQuery("?lang=en", "text-view.js", "preview-text.js").Check(FakeDom + """
        const body = new FakeElement('div');
        const view = createTextView(body, { flavor: 'json' });
        const long = '"b": "' + 'x'.repeat(10000) + '"';
        eq(view.render(content('{"a": 1,\n' + long + '\n')), true, 'gezeichnet');
        eq([one(body, 'preview__cut').dataset.more, one(body, 'preview__cut').getAttribute('title')],
           ['+7 characters', 'Line shortened in the display – +7 characters; full line in the editor'], 'Hinweis');
        """);
}
