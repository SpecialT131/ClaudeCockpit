// MarkdownDomTests.cs – Tests für markdown-dom.js
// Zweck: Tokens von markdown-it 15.0.3 werden Knoten aus einer Positivliste (Global Constraints des Plans): erlaubte
//        Elemente und Attribute, nie href/src/style/on*, eingebettetes HTML als Text, Links ohne Ziel im DOM nur über
//        onLink, Bilder als Text, Dateiangaben in Code
//        als Datei-Links, Codeblöcke mit Farben in Durchgängen (colorPending mit Zeitbudget, abgehängte Blöcke
//        übersprungen), diff über diffLineView, Grenzen (MARKDOWN_TEXT_MAX, lange Zeilen), Sonderzeichen und bösartige
//        Struktur, plainTitle; dazu die Sicherung gegen fremde Tokens (Schein-Plugin wie in
//        MarkdownRenderTests).
// Stand: 2026-11-17
using System.Text.Json;

namespace ClaudeCockpit.App.JsTests;

public sealed class MarkdownDomTests
{
    private static readonly string MarkdownItPath =
        Path.Combine(AppContext.BaseDirectory, "vendor", "markdown-it", "markdown-it.umd.min.js");

    private static readonly string PrismDir = Path.Combine(AppContext.BaseDirectory, "vendor", "prism");

    private static readonly string[] PrismComponents =
        ["core", "clike", "markup", "css", "javascript", "typescript", "json", "csharp", "powershell", "bash", "python",
         "yaml", "sql"];

    /// <summary>Echte Uhr, bevor das Schein-DOM Date.now einfriert.</summary>
    private const string RealClock = "const realNow = Date.now;\n";

    /// <summary>Hilfen der Tests (nach dem Schein-DOM; nutzt walk aus AgentWindowDom).</summary>
    private const string Helpers = """
        const calls = [];
        const md = createMarkdownDom(markdownit, {
          prism: typeof Prism === 'undefined' ? null : Prism,
          onLink: (info, ev) => calls.push([info, ev ? ev.type : null]),
        });
        const TAGS = ['div', 'p', 'ul', 'ol', 'li', 'blockquote', 'pre', 'code', 'hr', 'table', 'thead', 'tbody', 'tr', 'th',
          'td', 'strong', 'em', 's', 'a', 'span', 'br'];
        const ATTRS = ['class', 'role', 'aria-level', 'tabindex', 'title', 'start', 'data-lang'];
        const kebab = k => k.replace(/[A-Z]/g, c => '-' + c.toLowerCase());
        const allOf = root => [root, ...walk(root, () => true)];
        const attrNames = n => [...Object.keys(n.attrs), ...(n.className ? ['class'] : []),
          ...Object.keys(n.dataset).map(k => 'data-' + kebab(k)), ...Object.keys(n.style.props).map(() => 'style')];
        const foreign = root => allOf(root)
          .filter(n => !TAGS.includes(n.tagName.toLowerCase()) || attrNames(n).some(a => !ATTRS.includes(a)))
          .map(n => n.tagName.toLowerCase() + '[' + attrNames(n).join(',') + ']');
        const tagsOf = nodes => nodes.map(n => n.tagName.toLowerCase());
        const classesOf = root => allOf(root).flatMap(n => n.className.split(' ').filter(c => c !== ''));
        const pendingOf = root => walk(root, n => n.matches('pre.md-code--pending'));
        const key = (k, f = {}) => ({ key: k, repeat: false, ctrlKey: false, altKey: false, metaKey: false, ...f });
        /** render mit Zeitgrenze 10 s in Jint (Review Focus 4 und 5); gemessen wird nur der Aufruf. */
        const timedRender = (what, source, options) => {
          const started = realNow();
          const result = md.render(source, options);
          const ms = realNow() - started;
          eq(ms < 10000, true, `${what}: render brauchte ${ms} ms (Grenze 10 s in Jint)`);
          return result;
        };

        """;

    private static JsModule Load(bool prism)
    {
        var js = JsModule.Load("markdown-dom.js");
        js.Engine.Evaluate(File.ReadAllText(MarkdownItPath));
        if (prism)
        {
            js.Engine.Execute(File.ReadAllText(Path.Combine(JsModule.Root, "prism-setup.js")));
            foreach (var name in PrismComponents)
                js.Engine.Execute(File.ReadAllText(Path.Combine(PrismDir, $"prism-{name}.min.js")));
        }
        return js;
    }

    private static void Check(string body, bool prism = false) =>
        Load(prism).Check(RealClock + AgentWindowDom.FakeDom + Helpers + body);

    private static string Js(string value) => JsonSerializer.Serialize(value);

    [Fact]
    public void Grundelemente() => Check("""
        const root = md.render('# T\n\n**f** _k_ ~~d~~ `c`\n\n- a\n  - b\n\n1. x\n\n> z\n\n---');
        eq([root.tagName, root.className], ['DIV', 'md'], 'Wurzel div.md');
        const h = root.querySelector('div.md-h[role="heading"][aria-level="4"]');
        eq(h ? h.textContent : null, 'T', '# → Überschrift Ebene 4');
        eq(tagsOf(root.children), ['div', 'p', 'ul', 'ol', 'blockquote', 'hr'], 'Blöcke in Reihenfolge');
        const p = root.children[1];
        eq(tagsOf(p.children), ['strong', 'em', 's', 'code'], 'strong em s code');
        eq(p.children.map(n => n.textContent), ['f', 'k', 'd', 'c'], 'Texte der Auszeichnungen');
        eq(p.children[3].className, 'md-inline', 'Code im Text');
        eq(p.textContent, 'f k d c', 'Absatz als Text');
        const ul = root.children[2];
        eq(tagsOf(ul.children), ['li'], 'ein Listenpunkt');
        eq(tagsOf(ul.children[0].children), ['ul'], 'verschachtelte Liste ohne Absatz (enge Liste)');
        eq(ul.children[0].textContent, 'ab', 'Texte der Listenpunkte');
        eq(root.children[3].children[0].textContent, 'x', 'ol');
        eq(root.children[3].getAttribute('start'), null, 'start nur, wenn nicht 1');
        eq(root.children[4].textContent, 'z', 'Zitat');
        const level = text => { const n = md.render(text).querySelector('div.md-h'); return n ? n.getAttribute('aria-level') : null; };
        eq(['## a', '### a', '#### a', '##### a', '###### a', 'a\n=', 'a\n-'].map(level), ['5', '6', '6', '6', '6', '4', '5'],
          'Ebenen 5 und 6, Setext wie # und ##');
        eq(md.render('3. a\n4. b').children[0].getAttribute('start'), '3', 'start als ganze Zahl');
        eq(md.render('0. a').children[0].getAttribute('start'), null, 'start 0 fällt weg (nur > 0)');
        eq(md.render('a  \nb').children[0].children.map(n => n.tagName), ['BR'], 'harter Umbruch → br');
        eq(foreign(root), [], 'nur erlaubte Elemente und Attribute');
        """);

    [Fact]
    public void Tabelle_mit_Ausrichtung() => Check("""
        const root = md.render('| a | b | c |\n|:-|-:|:-:|\n| 1 | 2 | 3 |');
        const table = root.querySelector('table.md-table');
        eq(table !== null, true, 'table.md-table');
        eq(tagsOf(table.children), ['thead', 'tbody'], 'thead und tbody');
        const th = table.querySelectorAll('th');
        const td = table.querySelectorAll('td');
        eq(th.map(n => [n.className, n.textContent]), [['align-left', 'a'], ['align-right', 'b'], ['align-center', 'c']], 'th');
        eq(td.map(n => [n.className, n.textContent]), [['align-left', '1'], ['align-right', '2'], ['align-center', '3']], 'td');
        eq(md.render('| a |\n|-|\n| 1 |').querySelector('th').className, '', 'ohne Ausrichtung keine Klasse');
        eq(foreign(root), [], 'nur erlaubte Elemente und Attribute');
        """);

    [Fact]
    public void Aufgabenliste() => Check("""
        const root = md.render('- [ ] a\n- [x] b\n- [X] c\n- d');
        const items = root.querySelectorAll('li');
        eq(items.map(n => [n.className, n.textContent]), [['md-task', '☐ a'], ['md-task', '☑ b'], ['md-task', '☑ c'], ['', 'd']],
          'Aufgaben als ☐/☑, gewöhnlicher Punkt ohne Klasse');
        eq(root.querySelectorAll('input').length, 0, 'kein input');
        eq(md.render('Text [ ] x').textContent, 'Text [ ] x', 'außerhalb von Listen bleibt [ ] Text');
        """);

    [Fact]
    public void Positivliste_und_Attribute()
    {
        var input = string.Join("\n\n",
            "<script>alert(1)</script>",
            "<img src=x onerror=alert(1)>",
            "[j](javascript:alert(1))",
            "![d](data:image/png;base64,AAAA)",
            "<div>html</div>",
            "[w](https://example.com)",
            "[f](docs/a.md#L3)",
            "[s](#abschnitt)",
            "Mitten <b onmouseover=\"x\">fett</b> und <a href=\"https://e.com\">a</a>",
            "[t](https://example.com \"Eigener Titel\")",
            "[u](//evil.example/x)");
        Check($$"""
            const root = md.render({{Js(input)}});
            eq(foreign(root), [], 'nur erlaubte Elemente und Attribute');
            eq(allOf(root).filter(n => ['href', 'src', 'style'].some(a => a in n.attrs) || Object.keys(n.attrs).some(a => a.startsWith('on'))
              || Object.keys(n.style.props).length > 0).length, 0, 'kein href, src, style, on*');
            const all = root.textContent;
            eq(all.includes('<script>alert(1)</script>'), true, 'Skript als Text');
            eq(all.includes('<img src=x onerror=alert(1)>'), true, 'img als Text');
            eq(all.includes('<div>html</div>'), true, 'HTML-Block als Text');
            eq(all.includes('<b onmouseover="x">fett</b>'), true, 'HTML im Text als Text');
            eq(all.includes('[j](javascript:alert(1))'), true, 'javascript: bleibt Text (markdown-it validateLink)');
            const web = root.querySelectorAll('a.md-link--web');
            eq(web.map(n => [n.getAttribute('title'), n.textContent]),
              [['https://example.com', 'w'], ['Eigener Titel\nhttps://example.com', 't']], 'Web-Links mit Ziel im title');
            const file = root.querySelectorAll('a.md-link--file');
            eq(file.map(n => [n.getAttribute('title'), n.textContent]), [['docs/a.md#L3', 'f']], 'Datei-Link mit Ziel im title');
            eq(root.querySelectorAll('a').length, 3, 'genau drei a (javascript:, #abschnitt, // ohne a)');
            const none = root.querySelectorAll('span.md-nolink');
            eq(none.map(n => [n.getAttribute('title'), n.textContent]), [['#abschnitt', 's'], ['//evil.example/x', 'u']],
              'Sprungmarke und // als Text mit Ziel im title');
            const img = root.querySelector('span.md-img');
            eq([img.textContent, img.getAttribute('title')], ['🖼 d', 'data:image/png;base64,AAAA'], 'Bild als Text');
            eq(root.querySelectorAll('a').every(n => n.getAttribute('role') === 'link' && n.getAttribute('tabindex') === '0'), true,
              'Links mit role link und tabindex 0');
            """);
    }

    // Sicherung gegen Tokens, die markdown-it selbst nicht erzeugt (Schein-Plugin wie in MarkdownRenderTests): fremde
    // Typen werden Text, das tag eines Tokens wird nie übernommen, fremde Attribute fallen weg.
    [Fact]
    public void Fremde_Token_werden_Text() => Check("""
        const plugged = opts => {
          const m = markdownit(opts);
          m.core.ruler.push('fremd', state => {
            const T = state.Token;
            const tok = (type, tag, nesting, f = {}) => Object.assign(new T(type, tag, nesting), f);
            const inline = state.tokens.find(t => t.type === 'inline');
            inline.children.push(
              tok('script_open', 'script', 1, { content: 'alert(1)' }), tok('text', '', 0, { content: 'drin' }),
              tok('script_close', 'script', -1),
              tok('link_open', 'a', 1, { attrs: [['href', 'javascript:alert(1)'], ['onclick', 'x']] }),
              tok('text', '', 0, { content: 'js' }), tok('link_close', 'a', -1),
              tok('constructor_open', 'div', 1), tok('em_open', 'iframe', 1, { attrs: [['src', 'x']] }),
              tok('text', '', 0, { content: 'kursiv' }), tok('em_close', 'iframe', -1));
            state.tokens.push(
              tok('iframe_open', 'iframe', 1, { attrs: [['src', 'https://e.com'], ['onload', 'x']] }),
              tok('html_block', '', 0, { content: '<b>fett</b>\n<i>x</i>\n' }), tok('iframe_close', 'iframe', -1),
              tok('paragraph_open', 'script', 1, { attrs: [['style', 'color:red']] }), tok('paragraph_close', 'script', -1),
              tok('heading_open', 'h9', 1), tok('heading_close', 'h9', -1),
              tok('ordered_list_open', 'ol', 1, { attrs: [['start', '1" onclick="x']] }), tok('ordered_list_close', 'ol', -1),
              tok('constructor_open', 'div', 1), tok('__proto___open', 'div', 1));
          });
          return m;
        };
        const root = createMarkdownDom(plugged, { onLink: () => calls.push('x') }).render('a');
        eq(foreign(root), [], 'nur erlaubte Elemente und Attribute');
        eq(tagsOf(root.children), ['p', 'p', 'p', 'div', 'ol'], 'Absatz, HTML-Block als Text, p statt script, div.md-h, ol');
        eq(root.children[0].textContent, 'aalert(1)drinjskursiv', 'fremde Inline-Tokens als Text');
        eq(tagsOf(root.children[0].children), ['span', 'em'], 'javascript: als span.md-nolink, em bleibt em');
        eq([root.children[1].textContent, root.children[1].querySelectorAll('br').length], ['<b>fett</b><i>x</i>', 1],
          'HTML-Block als Text, Zeilen mit br');
        eq(root.children[3].getAttribute('aria-level'), '6', 'fremdes tag einer Überschrift → Ebene 6');
        eq(root.children[4].getAttribute('start'), null, 'start nur als ganze Zahl');
        eq(root.querySelectorAll('a').length, 0, 'kein Link');
        """);

    [Fact]
    public void Links_rufen_onLink() => Check("""
        const root = md.render('[w](https://example.com) [f](docs/a.md#L3) [g](C:/p/b.txt) [r](src/x.cs#L5-L9) ![d](bild.png)');
        document.body.append(root);
        root.querySelector('a.md-link--web').click();
        eq(calls, [[{ kind: 'web', target: 'https://example.com', line: null }, 'click']], 'Klick auf Web-Link');
        calls.length = 0;
        const [f, g, r] = root.querySelectorAll('a.md-link--file');
        const enter = f.fire('keydown', key('Enter'));
        eq([calls, enter.defaultPrevented], [[[{ kind: 'file', target: 'docs/a.md', line: 3 }, 'keydown']], true],
          'Enter auf Datei-Link, ohne Standard');
        calls.length = 0;
        // Ruling R9 (Review von Task 3): nur Klick und Enter wie ein nativer Link – die Leertaste löste beim Drücken aus,
        // ihre Wiederholungen gingen dann an den geöffneten Editor bzw. das Hauptfenster.
        const space = g.fire('keydown', key(' '));
        const spaceUp = g.fire('keyup', key(' '));
        eq([calls, space.defaultPrevented, spaceUp.defaultPrevented], [[], false, false],
          'Leertaste öffnet nicht (weder beim Drücken noch beim Loslassen), Standard bleibt');
        g.click();
        eq(calls, [[{ kind: 'file', target: 'C:/p/b.txt', line: null }, 'click']], 'Klick: Laufwerk, ohne Zeile');
        calls.length = 0;
        g.fire('keydown', key('Enter'));
        g.fire('keydown', key('Enter', { repeat: true }));
        eq(calls.map(c => c[1]), ['keydown'], 'Enter genau einmal, die Wiederholung nicht');
        calls.length = 0;
        r.click();
        eq(calls.map(c => c[0]), [{ kind: 'file', target: 'src/x.cs', line: 5 }], '#L5-L9 → Zeile 5');
        calls.length = 0;
        f.fire('keydown', key('Enter', { repeat: true }));
        f.fire('keydown', key('Enter', { ctrlKey: true }));
        f.fire('keydown', key('a'));
        eq(calls, [], 'Wiederholung, Strg+Enter und andere Tasten rufen nicht');
        const img = root.querySelector('span.md-img');
        eq([img.textContent, img.getAttribute('title')], ['🖼 d', 'bild.png'], 'Bild als Text mit Ziel');
        img.click();
        img.fire('keydown', key('Enter'));
        eq(calls, [], 'Bild ruft nicht');
        """);

    [Fact]
    public void Doppelklick_und_Markieren_oeffnen_nicht() => Check("""
        const root = md.render('[w](https://example.com) und `src/foo.cs`', { files: [{ path: 'src/foo.cs' }] });
        document.body.append(root);
        const [web, file] = root.querySelectorAll('a.md-link');
        web.fire('click', { detail: 1 });
        web.fire('click', { detail: 2 });
        web.fire('click', { detail: 3 });
        eq(calls.map(c => [c[0].target, c[1]]), [['https://example.com', 'click']], 'Doppel- und Dreifachklick: genau einmal (der erste Klick)');
        calls.length = 0;
        web.click();
        eq(calls.length, 1, 'Klick aus Code bzw. von einem Hilfsmittel (detail 0) öffnet');
        calls.length = 0;
        let selection = { isCollapsed: false, containsNode: (n, partly) => n === web && partly === true };
        document.getSelection = () => selection;
        web.fire('click', { detail: 1 });
        eq(calls, [], 'Markieren im Link (Auswahl im Link, auch nur teilweise): öffnet nicht');
        selection = { isCollapsed: false, containsNode: n => n === file };
        file.fire('click', { detail: 1 });
        eq(calls, [], 'Dateiangabe in Code (M15) ebenso');
        selection = { isCollapsed: true, containsNode: () => true };
        web.fire('click', { detail: 1 });
        eq(calls.length, 1, 'nur eine Einfügemarke (Klick ohne Ziehen): öffnet');
        calls.length = 0;
        selection = { isCollapsed: false, containsNode: () => false };
        web.fire('click', { detail: 1 });
        eq(calls.length, 1, 'Auswahl außerhalb des Links: öffnet');
        calls.length = 0;
        document.getSelection = () => null;
        web.fire('keydown', key('Enter'));
        eq(calls.map(c => c[1]), ['keydown'], 'Enter bleibt, wie er war');
        calls.length = 0;
        // Im echten WebView2 entsteht beim Ziehen innerhalb des Links keine Auswahl (Rauchtest 3c-markdown.ps1, K3: Länge 0,
        // isCollapsed true in jedem Schritt), danach kommt ein click auf ihm – erkannt wird das Ziehen an der Bewegung.
        web.fire('mousedown', { button: 0, clientX: 100, clientY: 50 });
        web.fire('click', { detail: 1, clientX: 140, clientY: 50 });
        eq(calls, [], 'Ziehen im Link (40 px seit dem Drücken): öffnet nicht');
        web.fire('mousedown', { button: 0, clientX: 100, clientY: 50 });
        web.fire('click', { detail: 1, clientX: 100, clientY: 55 });
        eq(calls, [], 'auch senkrecht (5 px, mehr als die Ziehschwelle 4 px)');
        web.fire('mousedown', { button: 0, clientX: 100, clientY: 50 });
        web.fire('click', { detail: 1, clientX: 103, clientY: 46 });
        eq(calls.length, 1, 'Zittern bis 4 px: ein Klick, öffnet');
        calls.length = 0;
        web.fire('mousedown', { button: 0, clientX: 100, clientY: 50 });
        web.fire('click', { detail: 1, clientX: 140, clientY: 50 });
        web.fire('click', { detail: 1, clientX: 140, clientY: 50 });
        eq(calls.length, 1, 'ein Klick ohne eigenes Drücken (aus Code) gilt nicht als Ziehen: der zweite öffnet');
        """);

    // render sammelt die Dateiangaben in Code (codes), createCodeTargets(files) macht daraus
    // die Ziele je Liste – detail-markdown.js erkennt so, ob eine neue Dateiliste an einem schon aufbereiteten Text etwas
    // ändert, ohne ihn neu aufzubereiten.
    [Fact]
    public void Dateiangaben_fuer_den_Merkzettel() => Check("""
        const codes = [];
        md.render('`src/foo.cs:42` und `./b.md` und [`src/foo.cs`](https://example.com) und ``', { codes });
        eq(codes.length, 2, 'zwei Angaben (Code in einem Link zählt nicht, leerer Code nicht)');
        const none = createCodeTargets([]);
        const some = createCodeTargets([{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }]);
        eq([none(codes) === createCodeTargets(null)(codes), none(codes) !== some(codes)], [true, true],
          'ohne Dateien andere Ziele als mit dem Workfile');
        eq(some(codes) === createCodeTargets([{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }, { path: 'C:\\p\\x.cs', relPath: 'x.cs' }])(codes),
          true, 'eine fremde Datei mehr ändert die Ziele nicht');
        eq(some(codes) === createCodeTargets([{ path: 'C:\\q\\src\\foo.cs', relPath: 'src/foo.cs' }])(codes), false,
          'anderer voller Pfad: andere Ziele');
        eq([createCodeTargets([])([]), createCodeTargets([{ path: 'a' }])(undefined)], ['', ''], 'ohne Angaben leer');
        const linked = [];
        const root = md.render('`src/foo.cs:42`', { files: [{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }], codes: linked });
        eq([root.querySelectorAll('a.md-link--file').length, linked.length], [1, 1], 'mit Dateien: Link und Angabe gesammelt');
        """);

    [Fact]
    public void Dateiangabe_im_Code() => Check("""
        const linkOf = (text, files) => {
          const root = md.render(text, { files });
          document.body.append(root);
          const a = root.querySelector('a.md-link--file');
          if (!a) return null;
          calls.length = 0;
          a.click();
          const code = a.children[0];
          return [code ? code.tagName + '.' + code.className : null, a.textContent, calls[0] ? calls[0][0] : null];
        };
        eq(linkOf('Siehe `src/foo.cs:42`.', [{ path: 'src/foo.cs' }]),
          ['CODE.md-inline', 'src/foo.cs:42', { kind: 'file', target: 'src/foo.cs', line: 42 }], 'relativ über pathKey');
        eq(linkOf('`src/foo.cs:42`', [{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }]),
          ['CODE.md-inline', 'src/foo.cs:42', { kind: 'file', target: 'C:\\p\\src\\foo.cs', line: 42 }],
          'relPath passt (R2): Ziel ist der volle Pfad des Workfiles');
        eq(linkOf('`C:/P/SRC/Foo.cs#L7`', [{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }]),
          ['CODE.md-inline', 'C:/P/SRC/Foo.cs#L7', { kind: 'file', target: 'C:\\p\\src\\foo.cs', line: 7 }],
          'absolut, / und Großschreibung egal, #L7');
        eq(linkOf('`SRC\\foo.cs`', [{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }]),
          ['CODE.md-inline', 'SRC\\foo.cs', { kind: 'file', target: 'C:\\p\\src\\foo.cs', line: null }], 'ohne Zeile');
        eq(linkOf('`./src/foo.cs:3`', [{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }])[2],
          { kind: 'file', target: 'C:\\p\\src\\foo.cs', line: 3 }, './ am Anfang zählt nicht');
        eq(linkOf('`src/foo.cs:42`', [{ path: 'C:\\p\\src\\foo.cs' }]), null,
          'ohne relPath kein Raten über den Arbeitsordner');
        eq(linkOf('`src/bar.cs:1`', [{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }]), null, 'kein Workfile → kein Link');
        eq(linkOf('`src/foo.cs:42`', []), null, 'ohne files kein Link');
        eq(linkOf('`src/foo.cs:42`'), null, 'ohne Angabe kein Link');
        const plain = md.render('`src/bar.cs:1`', { files: [{ path: 'src/foo.cs' }] });
        eq([plain.querySelectorAll('a').length, plain.querySelector('code.md-inline').textContent], [0, 'src/bar.cs:1'],
          'bleibt code.md-inline');
        const inLink = md.render('[`src/foo.cs`](https://example.com)', { files: [{ path: 'src/foo.cs' }] });
        eq(inLink.querySelectorAll('a').map(n => n.className), ['md-link md-link--web'], 'Code in einem Link: kein zweites a');
        const titled = md.render('`src/foo.cs:42`', { files: [{ path: 'C:\\p\\src\\foo.cs', relPath: 'src/foo.cs' }] });
        eq(titled.querySelector('a').getAttribute('title'), 'C:\\p\\src\\foo.cs:42', 'title = voller Pfad mit Zeile');
        """);

    [Fact]
    public void Codebloecke() => Check("""
        const root = md.render('```ts\nconst a: number = 1; // k\n```\n\n```diff\n-alt\n+neu\n ctx\n@@ -1 +1 @@\n```\n\n```\nohne\n```\n\n```rust\nfn main() {}\n```\n\n    eingerückt');
        document.body.append(root);
        const pres = root.querySelectorAll('pre');
        eq(pres.map(n => [n.className, n.dataset.lang ?? null]), [['md-code md-code--pending', 'typescript'], ['md-code', 'diff'],
          ['md-code', null], ['md-code', null], ['md-code', null]], 'Klassen und data-lang');
        eq(pres.map(n => tagsOf(n.children)), [['code'], ['code'], ['code'], ['code'], ['code']], 'pre > code');
        const ts = pres[0].children[0];
        eq([ts.textContent, ts.children.length], ['const a: number = 1; // k', 0], 'vor dem Färben reiner Text ohne Schluss-Umbruch');
        eq(md.colorPending(root, 1000), false, 'alles gefärbt');
        eq(pres[0].className, 'md-code', 'Klasse --pending weg');
        eq(ts.textContent, 'const a: number = 1; // k', 'Text unverändert');
        eq(ts.children.length > 0 && ts.children.every(n => n.tagName === 'SPAN' && n.className.split(' ').every(c => c.startsWith('tok-'))),
          true, 'Spans mit tok-*');
        eq(ts.children.find(n => n.textContent === 'const').className, 'tok-keyword', 'keyword');
        const diff = pres[1].children[0];
        eq(diff.children.map(n => [n.className, n.textContent]),
          [['del', '-alt\n'], ['add', '+neu\n'], ['ctx', ' ctx\n'], ['hunk', '@@ -1 +1 @@']], 'diff sofort mit Zeilen-Spans');
        eq(diff.textContent, '-alt\n+neu\n ctx\n@@ -1 +1 @@', 'diff-Text unverändert');
        eq(md.render('```diff\ndiff --git a b\n```').querySelector('span').className, 'ctx', 'fremde Zeile im diff: ctx, Text gleich');
        for (const i of [2, 3, 4]) eq(pres[i].children[0].children.length, 0, 'ohne Farben: keine Spans ' + i);
        eq(pres[2].textContent, 'ohne', 'ohne Sprache');
        eq(pres[4].textContent, 'eingerückt', 'eingerückter Code');
        eq(classesOf(root).filter(c => c.startsWith('tok-')).length > 0, true, 'Farben nur als tok-Klassen');
        eq(foreign(root), [], 'nur erlaubte Elemente und Attribute');
        const noPrism = createMarkdownDom(markdownit, {}).render('```ts\nconst a = 1;\n```');
        eq(noPrism.querySelector('pre').className, 'md-code', 'ohne Prism kein --pending');
        """, prism: true);

    [Fact]
    public void Tastatur() => Check("""
        const root = md.render('[w](https://example.com) `src/foo.cs` **f**\n\n```ts\nx\n```\n\n| a |\n|-|\n| 1 |\n\n> z\n\n- [ ] t',
          { files: [{ path: 'src/foo.cs' }] });
        const tabbed = allOf(root).filter(n => 'tabindex' in n.attrs);
        eq(tabbed.map(n => [n.tagName.toLowerCase(), n.className, n.getAttribute('tabindex')]),
          [['a', 'md-link md-link--web', '0'], ['a', 'md-link md-link--file', '0'], ['pre', 'md-code', '0']],
          'nur Links und Codeblöcke mit tabindex 0');
        """);

    [Fact]
    public void Budget() => Check("""
        const root = md.render(['```js\nlet a = 1;\n```', '```py\nb = 2\n```', '```cs\nvar c = 3;\n```'].join('\n\n'));
        document.body.append(root);
        let t = 0;
        const tick = () => (t += 30);
        eq(pendingOf(root).length, 3, 'drei ausstehend');
        eq(md.colorPending(root, 50, tick), true, 'Budget erschöpft, Arbeit bleibt');
        const done = 3 - pendingOf(root).length;
        eq(done >= 1 && done <= 2, true, 'ein bis zwei Blöcke gefärbt (' + done + ')');
        eq(md.colorPending(root, 50, tick), false, 'zweiter Durchgang färbt den Rest');
        eq(pendingOf(root).length, 0, 'nichts mehr ausstehend');
        eq(md.colorPending(root, 50, tick), false, 'leerer Durchgang');
        """, prism: true);

    [Fact]
    public void Abgehaengter_Block_wird_uebersprungen() => Check("""
        const loose = md.render('```js\nlet a = 1;\n```');
        eq(md.colorPending(loose, 50), false, 'nie eingehängt: nichts zu tun');
        eq(pendingOf(loose).length, 1, 'nicht gefärbt');
        const root = md.render('```js\nlet a = 1;\n```\n\n```js\nlet b = 2;\n```');
        document.body.append(root);
        const [first, second] = pendingOf(root);
        root.remove();
        eq(md.colorPending(root, 50), false, 'Wurzel abgehängt (Agentenwechsel): nichts zu tun, kein Wurf');
        eq([first.className, second.className], ['md-code md-code--pending', 'md-code md-code--pending'], 'beide ungefärbt');
        document.body.append(root);
        first.remove();
        eq(md.colorPending(root, 50), false, 'ein Block entfernt: der Rest gefärbt');
        eq([first.className, second.className], ['md-code md-code--pending', 'md-code'], 'nur der eingehängte gefärbt');
        eq(md.colorPending(null, 50), false, 'ohne Wurzel');
        """, prism: true);

    [Fact]
    public void Zu_lang_und_Fehler() => Check("""
        eq(MARKDOWN_TEXT_MAX, 100000, 'Grenze');
        eq(md.render('x'.repeat(100001)), null, 'zu lang → null');
        eq(md.render('x'.repeat(100000)).textContent.length, 100000, 'genau an der Grenze aufbereitet');
        const errors = [];
        const broken = opts => { const m = markdownit(opts); m.parse = () => { throw new TypeError('kaputt'); }; return m; };
        const bad = createMarkdownDom(broken, { onError: e => errors.push(e) });
        let thrown = null;
        let result;
        try { result = bad.render('# a'); } catch (e) { thrown = String(e); }
        eq([result, thrown], [null, null], 'parse wirft → null, kein Wurf');
        eq(errors, ['TypeError'], 'onError bekommt nur den Typ');
        eq(bad.plainTitle('**a** b\nc'), '**a** b', 'plainTitle fällt auf die erste Zeile zurück');
        eq(md.render(42).className, 'md', 'kein Text → leeres div.md');
        """);

    // onError nennt den Ort ('render', 'title', 'color'), damit das Protokoll nicht „als
    // Rohtext gezeigt“ meldet, wenn nur der Titel oder die Farben scheiterten.
    [Fact]
    public void Fehler_nennen_ihren_Ort() => Check("""
        const errors = [];
        const onError = (type, where) => errors.push([type, where]);
        const broken = opts => { const m = markdownit(opts); m.parse = () => { throw new TypeError('kaputt'); }; return m; };
        const bad = createMarkdownDom(broken, { onError });
        bad.render('# a');
        bad.plainTitle('**a** b');
        eq(errors, [['TypeError', 'render'], ['TypeError', 'title']], 'Aufbereiten und Titel');
        errors.length = 0;
        const good = createMarkdownDom(markdownit, { prism: Prism, onError });
        const root = good.render('```ts\nlet a = 1;\n```');
        document.body.append(root);
        const pre = root.querySelector('pre');
        pre.querySelector = () => { throw new RangeError('weg'); };
        eq(good.colorPending(root, 50), false, 'Durchgang endet');
        eq([errors, pre.className, pre.textContent], [[['RangeError', 'color']], 'md-code', 'let a = 1;'],
          'Farben: Ort color, Block nicht mehr ausstehend, Text bleibt');
        """, prism: true);

    // Die Optionen von render wurden außerhalb des try zerlegt – render(text, null)
    // warf einen TypeError statt aufzubereiten.
    [Fact]
    public void render_mit_null_Optionen_wirft_nicht() => Check("""
        let thrown = null;
        let root = null;
        try { root = md.render('**a** `src/foo.cs`', null); } catch (e) { thrown = String(e); }
        eq(thrown, null, 'render(text, null) wirft nicht');
        eq(root ? [root.className, root.textContent, root.querySelectorAll('a').length] : null, ['md', 'a src/foo.cs', 0],
          'aufbereitet, ohne files kein Datei-Link');
        let other = null;
        try { other = md.render('x', { files: null }); } catch (e) { thrown = String(e); }
        eq([thrown, other ? other.textContent : null], [null, 'x'], 'files: null wie keine Angabe');
        """);

    // markdown-dom.js und code-colors.js schreiben nie Markup, nie Adressen, nie
    // Ereignisattribute oder Stile und vergeben keine Klasse language-* (Prism färbte solche Elemente selbst über
    // innerHTML). Geprüft am Quelltext ohne Kommentare; der Prüfer selbst erkennt eingeschleuste Verstöße.
    [Fact]
    public void Quelltext_ohne_Markup_Adressen_und_Stile()
    {
        static string Code(string source) =>
            System.Text.RegularExpressions.Regex.Replace(
                System.Text.RegularExpressions.Regex.Replace(source, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline),
                @"(^|\s)//[^\n]*", "$1");
        static List<string> Violations(string code)
        {
            var found = new List<string>();
            foreach (var word in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "language-", "setAttribute('href'",
                                         "setAttribute('src'", "setAttribute('style'", "setAttribute(\"href\"", "setAttribute(\"src\"",
                                         "setAttribute(\"style\"" })
                if (code.Contains(word, StringComparison.Ordinal)) found.Add(word);
            foreach (var pattern in new[] { @"\.href\s*=", @"\.src\s*=", @"\.on[a-z]+\s*=", @"\bstyle\." })
                if (System.Text.RegularExpressions.Regex.IsMatch(code, pattern)) found.Add(pattern);
            return found;
        }

        // Der Prüfer erkennt jede Art von Verstoß (sonst bewiese ein leeres Ergebnis nichts).
        Assert.Equal(10, Violations(string.Join("\n", "a.innerHTML = x;", "a.outerHTML = x;", "a.insertAdjacentHTML('x', y);",
            "a.className = 'language-js';", "a.href = u;", "a.src = u;", "a.onclick = f;", "a.style.color = c;",
            "a.setAttribute('style', s);", "a.setAttribute('href', u);")).Count);
        Assert.Empty(Violations(Code("// a.innerHTML = x;\n/* a.href = u; */\nconst url = 'https://e.com'; // a.src = u;")));

        // detail-markdown.js baut keine Knoten, hängt aber welche ein: ein Rückfall dort fiele sonst nicht auf.
        foreach (var file in new[] { "markdown-dom.js", "code-colors.js", "detail-markdown.js" })
        {
            var found = Violations(Code(File.ReadAllText(Path.Combine(JsModule.Root, file))));
            Assert.True(found.Count == 0, $"{file}: verboten im Quelltext: {string.Join(", ", found)}");
        }
    }

    [Fact]
    public void Sonderzeichen() => Check("""
        const root = md.render('a\r\nb\r\n\r\nc');
        eq(tagsOf(root.children), ['p', 'p'], 'zwei Absätze, kein leerer');
        eq(root.children.map(n => n.textContent), ['a\nb', 'c'], 'weicher Umbruch als \\n, kein \\r');
        const special = 'Tab\tda 😀 \u202Erechts\u202C null\u200Bbreit';
        eq(md.render(special).textContent, special, 'Tab, Ersatzpaar, RTL, Nullbreite unverändert');
        eq(md.render('```\na\r\nb\r\n```').querySelector('code').textContent, 'a\nb', 'CRLF im Codeblock → LF');
        eq(md.render('**😀**').querySelector('strong').textContent, '😀', 'Emoji in Auszeichnung');
        """);

    [Collection(MarkdownDomTimingCollection.Name)]
    public sealed class Zeitgrenzen
    {
        // Brief: „eine Zeile aus 500 000 Zeichen“ – das liegt über MARKDOWN_TEXT_MAX (render = null, Rohtext beim
        // Aufrufer). „Codeblock ohne Farben“ läuft deshalb zusätzlich mit 99 001 Zeichen in einer Zeile, knapp darunter.
        [Fact]
        public void Lange_Zeile_im_Codeblock() => Check("""
            const root = timedRender('99 001 Zeichen', '```json\n' + '{"a":1,'.repeat(14143) + '\n```');
            const pre = root.querySelector('pre');
            eq([pre.className, pre.dataset.lang], ['md-code', 'json'], 'json erkannt, ohne --pending');
            eq(pre.textContent.length, 99001, 'Text vollständig');
            eq(md.colorPending(root, 50), false, 'nichts zu färben');
            eq(timedRender('500 000 Zeichen', '```json\n' + '{"a":1,'.repeat(71429) + '\n```'), null,
              'über MARKDOWN_TEXT_MAX → null (Rohtext beim Aufrufer)');
            """, prism: true);

        [Fact]
        public void Boesartige_Struktur()
        {
            Check("""
                const root = timedRender('10 000 × [', '['.repeat(10000));
                eq(foreign(root), [], 'nur erlaubte Elemente');
                eq(root.textContent, '['.repeat(10000), 'alles als Text');
                """);
            Check("""
                const root = timedRender('2 500 × >', '>'.repeat(2500) + ' x');
                eq(foreign(root), [], 'nur erlaubte Elemente');
                const quotes = root.querySelectorAll('blockquote');
                eq(quotes.length, 20, 'MAX_NESTING Ebenen Zitat');
                const rest = quotes.at(-1).children;
                eq([tagsOf(rest), rest[0].textContent], [['p'], '>'.repeat(2500) + ' x'],
                  'ab MAX_NESTING Rest als Text (Quellzeile)');
                """);
            Check("""
                const root = timedRender('5 000 Listenpunkte', '- a\n'.repeat(5000));
                eq(foreign(root), [], 'nur erlaubte Elemente');
                eq(root.querySelectorAll('li').length, 5000, 'alle Punkte');
                """);
            Check("""
                const lines = [];
                for (let i = 0; i < 30; i++) lines.push(' '.repeat(2 * i) + '- Ebene ' + i);
                const root = timedRender('30 Ebenen Liste', lines.join('\n'));
                eq(foreign(root), [], 'nur erlaubte Elemente');
                const items = root.querySelectorAll('li');
                eq(items.length, 10, 'zehn Ebenen Liste (Liste und Punkt zählen je eine Ebene)');
                const deepest = items.at(-1);
                eq([deepest.querySelectorAll('br').length, deepest.textContent.startsWith(' '.repeat(18) + '- Ebene 9'),
                  deepest.textContent.endsWith('- Ebene 29')], [20, true, true], 'ab MAX_NESTING Rest als Text, Zeilen mit br');
                """);
        }
    }

    [Fact]
    public void plainTitle() => Check("""
        eq(md.plainTitle('**Fertig:** alles `gut`\nmehr'), 'Fertig: alles gut', 'ohne Zeichen, erste Zeile');
        eq(md.plainTitle('# Kopf'), 'Kopf', 'Überschrift');
        eq(md.plainTitle('[Link](https://x)'), 'Link', 'Link ohne Ziel');
        eq(md.plainTitle('\n\n  _a_ b  \n\nc'), 'a b', 'Leerzeilen am Anfang, Leerraum am Rand');
        eq(md.plainTitle('- [x] erledigt\n- b'), '☑ erledigt', 'Aufgabe');
        eq(md.plainTitle('```ts\nconst a = 1;\n\nmore\n```'), 'const a = 1;', 'Codeblock: erste Zeile des Codes');
        eq(md.plainTitle('| a | b |\n|-|-|\n| 1 | 2 |'), 'a | b', 'Tabelle: Kopfzeile');
        eq(md.plainTitle('---\n\ntext'), '---', 'ohne Text im ersten Block: erste Zeile roh');
        eq(md.plainTitle('a\r\nb'), 'a', 'CRLF');
        eq(md.plainTitle(''), '', 'leer');
        eq(md.plainTitle(null), '', 'kein Text');
        """);

    [Fact]
    public void Nur_erlaubte_Web_Schemata_sind_Links() => Check("""
        const only = createMarkdownDom(markdownit, { webSchemes: ['http', 'https'], onLink: () => {} });
        const root = only.render('[a](https://e.com) [m](mailto:x@y.de) [h](HTTP://e.com) [f](docs/a.md)');
        eq(root.querySelectorAll('a.md-link--web').map(n => n.textContent), ['a', 'h'], 'http und https bleiben Links');
        eq(root.querySelectorAll('span.md-nolink').map(n => [n.textContent, n.getAttribute('title')]), [['m', 'mailto:x@y.de']], 'mailto als Text mit Ziel im title');
        eq(root.querySelectorAll('a.md-link--file').length, 1, 'Datei-Link bleibt');
        eq(md.render('[m](mailto:x@y.de)').querySelectorAll('a.md-link--web').length, 1, 'ohne Angabe unverändert');
        """);
}

/// <summary>Sammlung der Fälle mit Zeitgrenze: läuft nie parallel zu anderen Tests (MarkdownDomTests.Zeitgrenzen).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MarkdownDomTimingCollection
{
    public const string Name = "Markdown-DOM mit Zeitgrenze";
}
