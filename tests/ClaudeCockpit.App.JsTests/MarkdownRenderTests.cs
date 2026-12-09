// MarkdownRenderTests.cs – markdown-it 15.0.3 aus vendor/ und die eigenen Regeln von markdown-render.js
// Stand: 2026-12-06
using System.Security.Cryptography;
using System.Text.Json;
using Jint;

namespace ClaudeCockpit.App.JsTests;

public sealed class MarkdownRenderTests
{
    private static readonly string LibraryPath =
        Path.Combine(AppContext.BaseDirectory, "vendor", "markdown-it", "markdown-it.umd.min.js");

    /// <summary>
    /// Feindlicher Inhalt: eingebettetes HTML jeder Art, Codeblock mit Info-Zeichenkette, die aus dem
    /// Attribut ausbrechen will, eine Zeile mit 100 000 Zeichen, 50 Ebenen Zitat und zuletzt 30 Ebenen Liste (was über
    /// MAX_NESTING hinausgeht, verwirft markdown-it samt dem Rest der Datei).
    /// </summary>
    private static readonly string HostileMarkdown = string.Join("\n\n",
        "<script>parent.__probe = 'script'</script>",
        "<img src=x onerror=\"parent.__probe = 'onerror'\">",
        "<p style=\"color:red\" onclick=\"parent.__probe = 'click'\">rot</p>",
        "<style>body{display:none}</style>",
        "<base href=\"https://e.com/\">",
        "<meta http-equiv=\"refresh\" content=\"0;url=https://e.com\">",
        "<iframe src=\"https://e.com\"></iframe>",
        "<svg onload=\"parent.__probe = 'svg'\"><script>parent.__probe = 'svg'</script></svg>",
        "<a target=_blank href=\"https://e.com\">neu</a>",
        "```js\"><script>parent.__probe = 'fence'</script>\nlet x = '<b>';\n```",
        "Mitten <b onmouseover=\"x\">fett</b>, <script>x</script>, [js](javascript:alert(1)), ![d](data:image/png;base64,AAAA) "
            + "und <form action=\"https://e.com\"><button>s</button></form>",
        string.Concat(Enumerable.Repeat("x<y>&z ", 14286)),
        new string('>', 50) + " tief",
        string.Join("\n", Enumerable.Range(0, 30).Select(i => new string(' ', 2 * i) + "- Ebene " + i)));

    /// <summary>markdown-it in die Engine laden: die UMD-Datei als Skript; ohne exports/define legt sie den globalen
    /// Namen markdownit an. Seit 15.0.3 ohne atob (Jint kennt es nicht; Bibliothek_läuft_in_Jint hält das fest).</summary>
    private static void AddLibrary(Engine engine) => engine.Evaluate(File.ReadAllText(LibraryPath));

    private static JsModule Load()
    {
        var js = JsModule.Load("markdown-render.js");
        AddLibrary(js.Engine);
        return js;
    }

    private static void Check(string body) => Load().Check("const md = createMarkdownRenderer(markdownit);\n" + body);

    /// <summary>Alle öffnenden Tags (Element, Attributnamen) eines HTML-Texts – für die Prüfung „nur erlaubte“.</summary>
    private const string TagsOf = """
        const tagsOf = html => [...html.matchAll(/<([a-zA-Z][a-zA-Z0-9]*)([^>]*)>/g)].map(m => ({
          tag: m[1], attrs: m[2].replace(/="[^"]*"/g, '').trim().split(/\s+/).filter(name => name !== '') }));
        const ELEMENTS = ['p', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6', 'blockquote', 'ul', 'ol', 'li', 'pre', 'code', 'hr',
          'table', 'thead', 'tbody', 'tr', 'th', 'td', 'em', 'strong', 's', 'a', 'img', 'span', 'input', 'br'];
        const ATTRIBUTES = ['class', 'data-link', 'data-img', 'data-anchor', 'alt', 'title', 'tabindex', 'type', 'disabled',
          'checked', 'start'];
        const foreign = html => tagsOf(html).filter(t => !ELEMENTS.includes(t.tag) || t.attrs.some(a => !ATTRIBUTES.includes(a)));
        """;

    [Fact]
    public void Vendor_Datei_hat_die_geprüfte_Prüfsumme()
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(LibraryPath)));
        Assert.Equal("391f2aa638e75e6c7859d0a5c5650ef0956722a45998f17e05b83bc655778e1e", hash);
    }

    [Fact]
    public void Bibliothek_läuft_in_Jint()
    {
        var engine = new Engine(o => o.TimeoutInterval(TimeSpan.FromSeconds(20)));
        Assert.Equal("undefined", engine.Evaluate("typeof atob").AsString());
        AddLibrary(engine);
        Assert.Equal("function", engine.Evaluate("typeof markdownit").AsString());
        Assert.Equal("<p><em>a</em></p>\n", engine.Evaluate("markdownit().render('*a*')").AsString());
    }

    [Fact]
    public void Konstanten_und_Optionen_der_Bibliothek() => Load().Check("""
        eq([MAX_NESTING, MAX_IMAGES_PER_DOC], [20, 30], 'Grenzen');
        eq(IMAGE_MIMES, ['image/png', 'image/jpeg', 'image/gif', 'image/webp'], 'Bildformate');
        eq(FRAME_CSP, "default-src 'none'; style-src 'self'; img-src blob:; base-uri 'none'; form-action 'none'", 'CSP des Rahmens');
        let options = null;
        createMarkdownRenderer(o => { options = o; return markdownit(o); });
        eq(options, { html: false, linkify: false, typographer: false, maxNesting: 20 }, 'html aus, kein linkify, keine Typografie');
        """);

    [Fact]
    public void Links_nur_über_eigene_Wege() => Check("""
        const r = md.render('[web](https://e.com/a?b=1) [mail](mailto:a@b.de) [rel](docs/plan%20neu.md#abschnitt) [anker](#titel) ' +
          '[js](javascript:alert(1)) [JS](JAVASCRIPT:alert(1)) [tab](java&#x09;script:alert(1)) [data](data:text/html,x) ' +
          '[unc](//server/x) [ads](x.md:strom) <https://e.com/auto>');
        eq(r.links.map(l => [l.id, l.kind, l.target, l.fragment]), [
          ['L1', 'web', 'https://e.com/a?b=1', ''], ['L2', 'web', 'mailto:a@b.de', ''],
          ['L3', 'file', 'docs/plan neu.md', 'abschnitt'], ['L4', 'anchor', '', 'titel'], ['L5', 'web', 'https://e.com/auto', '']], 'Links');
        eq(/\shref=|<[^>]*javascript:/i.test(r.html), false, 'kein href, kein javascript: in einem Tag');
        eq((r.html.match(/data-link="/g) || []).length, 5, 'fünf Links');
        eq(r.html.includes('<span class="md-nolink">tab</span>'), true, 'gesperrter Link wird Text');
        eq(r.html.includes('<a data-link="L3" class="md-link md-link--file" tabindex="0" title="docs/plan neu.md#abschnitt">rel</a>'), true, 'Datei-Link mit Ziel als title');
        eq(r.html.includes('<a data-link="L4" class="md-link md-link--anchor" tabindex="0" title="#titel">anker</a>'), true, 'Sprungmarke');
        eq(r.html.includes('<span class="md-nolink">unc</span>') && r.html.includes('<span class="md-nolink">ads</span>'), true, 'UNC und Datenstrom gesperrt');
        // Review Task 8, K4 (b): Formen, die heute Text bzw. md-nolink sind – ein Update von markdown-it (15.0.3, E24)
        // prüft sie mit.
        const k = md.render('[enc](%6Aavascript:x) <javascript:alert(1)> <file:///C:/x> [x][constructor] [y][__proto__] [z][toString]');
        eq([k.links, k.images], [[], []], 'kein Link, kein Bild');
        eq([k.html.includes('<span class="md-nolink">enc</span>'), k.html.includes('&lt;javascript:alert(1)&gt;'), k.html.includes('&lt;file:///C:/x&gt;'),
            k.html.includes('[x][constructor] [y][<strong>proto</strong>] [z][toString]')], [true, true, true, true],
           'kodiertes javascript: gesperrt, Autolinks mit javascript:/file: und Verweise auf Namen von Object.prototype bleiben Text');
        eq(/\shref=|<a\b/i.test(k.html), false, 'kein a, kein href');
        """);

    [Fact]
    public void Wurzel_Links_und_eigene_Titel() => Check("""
        const r = md.render('[w](/docs/x.md#a) [t](a.md "Plan &amp; mehr") ![b](/img/b.png) [u](/\\server/x)');
        eq(r.links.map(l => [l.id, l.kind, l.target, l.fragment]), [['L1', 'file', '/docs/x.md', 'a'], ['L2', 'file', 'a.md', '']], 'Wurzel-Link bleibt Datei (Ruling C2)');
        eq(r.images.map(i => [i.id, i.src]), [['I1', '/img/b.png']], 'Wurzel-Bild');
        eq(r.html.includes('title="Plan &amp; mehr\na.md"'), true, 'eigener Titel über dem Ziel');
        eq(r.html.includes('<span class="md-nolink">u</span>'), true, '/\\ am Anfang (UNC-Form) gesperrt');
        """);

    [Fact]
    public void Bilder_nur_aus_Dateien() => Check("""
        const r = md.render('![Logo](img/logo.png) ![Netz](https://e.com/x.png) ![Daten](data:image/png;base64,iVBORw0KGgo=) ' +
          '![](..\\a.gif) ![svg](a.svg)');
        eq(r.images.map(i => [i.id, i.src, i.alt]), [['I1', 'img/logo.png', 'Logo'], ['I2', '..\\a.gif', ''], ['I3', 'a.svg', 'svg']], 'Bilder');
        eq(/<img[^>]*\ssrc=/.test(r.html), false, 'nie ein src');
        eq(r.html.includes('<img data-img="I1" alt="Logo" class="md-img">'), true, 'Platzhalter');
        eq(r.html.includes('<span class="md-img-blocked" title="Bild nicht geladen: nur Dateien aus dem Arbeitsordner">Netz</span>'), true, 'Netzbild');
        eq(r.html.includes('>Daten</span>'), true, 'data:-Bild');
        const t = md.render('![*Logo* `v2`](img/a.png?x=1#oben "Titel")');
        eq(t.images, [{ id: 'I1', src: 'img/a.png', alt: 'Logo v2' }], 'Alternativtext als Text, Ziel ohne ?… und #…');
        eq(t.html.includes('<img data-img="I1" alt="Logo v2" class="md-img" title="Titel">'), true, 'eigener Titel');
        """);

    [Fact]
    public void Feindliches_Markdown_nur_erlaubte_Tags() => Check(TagsOf + $$"""
        const r = md.render({{JsonSerializer.Serialize(HostileMarkdown)}});
        eq(foreign(r.html), [], 'nur erlaubte Elemente und Attribute');
        eq(r.html.includes('&lt;script&gt;parent.__probe = &#39;script&#39;&lt;/script&gt;'), true, 'Skript als Text');
        eq(r.html.includes('&lt;p style=&quot;color:red&quot; onclick='), true, 'Ereignis-Attribut als Text');
        eq(/<(script|style|iframe|base|meta|svg|form|button|b)\b/i.test(r.html), false, 'keine fremden Elemente');
        eq(/<[^>]*\s(on[a-z]+|style|href|src|target|action)=/i.test(r.html), false, 'keine gefährlichen Attribute');
        eq(r.html.includes('<pre class="md-code"><code>let x = &#39;&lt;b&gt;&#39;;\n</code></pre>'), true, 'Info-Zeichenkette fällt weg');
        eq(r.links.length + r.images.length, 0, 'javascript:-Link und data:-Bild gesperrt');
        eq(r.html.includes('x&lt;y&gt;&amp;z x&lt;y&gt;&amp;z'), true, 'lange Zeile gerendert und maskiert');
        eq((r.html.match(/<ul>/g) || []).length <= MAX_NESTING + 1, true, 'Liste höchstens bis MAX_NESTING');
        eq((r.html.match(/<blockquote>/g) || []).length <= MAX_NESTING, true, 'Zitat höchstens bis MAX_NESTING');
        """);

    [Fact]
    public void Sicherung_gegen_fremde_Token() => Load().Check(TagsOf + """
        // Schein-Plugin: legt nach dem Parsen Token an, die markdown-it mit html: false nie erzeugt (Schutz gegen
        // Fehler in Regeln oder Plugins, Plan Step 7: „zuletzt die Sicherung“).
        const evil = options => {
          const m = markdownit(options);
          m.core.ruler.after('inline', 'evil', state => {
            const T = state.Token;
            const add = (type, tag, nesting, content, attrs) => {
              const t = new T(type, tag, nesting); t.content = content || ''; t.attrs = attrs || null; t.block = true; return t; };
            const p = state.tokens.find(t => t.type === 'paragraph_open');
            p.attrs = [['onclick', 'x'], ['style', 'color:red'], ['class', 'x']];
            const inline = state.tokens.find(t => t.type === 'inline');
            const raw = new T('html_inline', '', 0); raw.content = '<img src=x onerror=y>';
            const em = new T('em_open', 'script', 1);
            inline.children.push(raw, em, new T('em_close', 'script', -1));
            state.tokens.push(
              add('html_block', '', 0, '<script>parent.__probe = 1</script>'),
              add('container_open', 'iframe', 1, '', [['src', 'https://e.com']]), add('container_close', 'iframe', -1),
              add('heading_open', 'script', 1), add('heading_close', 'script', -1),
              add('ordered_list_open', 'ol', 1, '', [['start', '1" onclick="x']]), add('ordered_list_close', 'ol', -1),
              add('th_open', 'th', 1, '', [['class', 'x" onclick="y'], ['style', 'text-align:left;color:red']]), add('th_close', 'th', -1),
              add('list_item_open', 'li', 1, '', [['class', 'other']]), add('list_item_close', 'li', -1));
          });
          return m;
        };
        const r = createMarkdownRenderer(evil).render('text');
        eq(foreign(r.html), [], 'nur erlaubte Elemente und Attribute');
        eq(r.html.includes('&lt;script&gt;parent.__probe = 1&lt;/script&gt;'), true, 'html_block als Text');
        eq(r.html.includes('&lt;img src=x onerror=y&gt;'), true, 'html_inline als Text');
        eq(r.html.startsWith('<p>text'), true, 'Attribute des Absatzes weg');
        eq(/<(script|iframe)\b/.test(r.html), false, 'falsches Element zu Text');
        eq(r.html.includes('<ol>') && r.html.includes('<th>') && r.html.includes('<li>'), true, 'Attribute außerhalb der Liste weg');
        """);

    [Fact]
    public void Code_Tabellen_Hervorhebung() => Check("""
        const t = md.render('| a | b | c |\n|:-:|--:|:--|\n| 1 | 2 | 3 |').html;
        eq(['<th class="align-center">a</th>', '<th class="align-right">b</th>', '<th class="align-left">c</th>',
          '<td class="align-center">1</td>'].map(s => t.includes(s)), [true, true, true, true], 'Ausrichtung als Klasse');
        eq(t.includes('style='), false, 'kein style');
        const c = md.render("```js\nlet x = '<b>';\n```\n\n    eingerückt <i>").html;
        eq(c.includes('<pre class="md-code"><code>let x = &#39;&lt;b&gt;&#39;;\n</code></pre>'), true, 'Codeblock maskiert');
        eq(c.includes('<pre class="md-code"><code>eingerückt &lt;i&gt;\n</code></pre>'), true, 'eingerückter Code');
        eq(c.includes('class="language-'), false, 'ohne Info-Zeichenkette');
        const h = md.render('*k* **f** ~~w~~ `a<b`').html;
        eq(h, '<p><em>k</em> <strong>f</strong> <s>w</s> <code>a&lt;b</code></p>\n', 'Hervorhebung');
        eq(md.render('3. a\n4. b').html.startsWith('<ol start="3">'), true, 'Nummerierung ab 3');
        eq(md.render('a  \nb\n\n---').html, '<p>a<br>\nb</p>\n<hr>\n', 'Zeilenumbruch und Linie');
        """);

    [Fact]
    public void Aufgabenlisten_nur_Anzeige() => Check("""
        const h = md.render('- [ ] offen\n- [x] erledigt\n- [X] auch\n- kein [ ] Haken').html;
        const count = s => h.split(s).length - 1;
        eq(count('<input type="checkbox" class="task" disabled>'), 1, 'offen');
        eq(count('<input type="checkbox" class="task" disabled checked>'), 2, 'erledigt');
        eq(count('<li class="task-item">'), 3, 'Listenpunkte');
        eq(h.includes('<li class="task-item"><input type="checkbox" class="task" disabled> offen</li>'), true, 'Haken vor dem Text');
        eq(h.includes('<li>kein [ ] Haken</li>'), true, 'kein Haken mitten im Text');
        eq(md.render('[ ] kein Listenpunkt\n\n- \\[ ] maskiert').html.includes('<input'), false, 'nur am Anfang eines Listenpunkts');
        """);

    [Fact]
    public void Überschriften_als_Sprungmarken() => Check("""
        const r = md.render('# Plan\n## Schritt 1: Bauen\n## Schritt 1: Bauen\n### Ä Ö ü?');
        eq(r.headings, [{ id: 'plan', text: 'Plan', level: 1 }, { id: 'schritt-1-bauen', text: 'Schritt 1: Bauen', level: 2 },
          { id: 'schritt-1-bauen-1', text: 'Schritt 1: Bauen', level: 2 }, { id: 'ä-ö-ü', text: 'Ä Ö ü?', level: 3 }], 'Überschriften');
        eq(r.html.includes('<h2 data-anchor="schritt-1-bauen">') && r.html.includes('<h2 data-anchor="schritt-1-bauen-1">'), true, 'Sprungmarke');
        eq(anchorFor(r, 'Schritt-1-Bauen'), 'schritt-1-bauen', 'Groß- und Kleinschreibung');
        eq(anchorFor(r, 'Schritt 1: Bauen'), 'schritt-1-bauen', 'Text der Überschrift');
        eq(anchorFor(r, 'schritt-1-bauen-1'), 'schritt-1-bauen-1', 'zweite');
        eq([anchorFor(r, 'fehlt'), anchorFor(r, ''), anchorFor(null, 'plan')], [null, null, null], 'fehlt');
        eq([slugOf('A_b-c  d'), slugOf('`x` & *y*'), slugOf('Größe 2²')], ['a_b-c--d', 'x--y', 'größe-2²'], 'slugOf');
        const s = md.render('## `code` und [Link](a.md)').headings;
        eq(s, [{ id: 'code-und-link', text: 'code und Link', level: 2 }], 'Text aus Code und Link');
        """);

    // Viele gleiche Überschriften durften nicht quadratisch werden (20 000 × „# h“ brauchte 15 s im
    // Hauptthread der Seite). Ergebnis wie vorher (GitHub), geprüft wird die Zahl der Abfragen, nicht die Zeit.
    [Fact]
    public void Viele_gleiche_Überschriften_ohne_quadratische_Suche() => Check("""
        const many = md.render('# h\n'.repeat(3000)).headings;
        eq([many.length, many[0].id, many[1].id, many.at(-1).id, new Set(many.map(h => h.id)).size], [3000, 'h', 'h-1', 'h-2999', 3000],
           '3000 gleiche Überschriften: h, h-1 … h-2999');
        eq(md.render('# a\n# a\n# a-1').headings.map(h => h.id), ['a', 'a-1', 'a-1-1'], 'Kollision mit einer echten Überschrift a-1');
        eq(md.render('# a-1\n# a\n# a\n# a-2\n# a').headings.map(h => h.id), ['a-1', 'a', 'a-2', 'a-2-1', 'a-3'], 'vorher belegte Namen werden übersprungen');
        eq(md.render('# ???\n# ???\n# !').headings.map(h => h.id), ['', '-1', '-2'], 'nur Satzzeichen: leer, dann -1, -2');

        let calls = 0;
        const counting = () => { const set = new Set(); return { has(v) { calls++; return set.has(v); }, add(v) { set.add(v); } }; };
        const slug = createSlugger(counting());
        const out = Array.from({ length: 3000 }, () => slug('h'));
        eq([out.at(-1), calls <= 2 * 3000], ['h-2999', true], 'je Überschrift höchstens zwei Abfragen (3000 × h)');
        calls = 0;
        const mixed = createSlugger(counting());
        const names = [...Array.from({ length: 1000 }, (_, i) => 'h-' + (i + 1)), ...Array(1000).fill('h'), ...Array(500).fill('h-1')];
        const ids = names.map(name => mixed(name));
        eq([ids[1000], ids[1001], ids[1999], ids.at(-1), new Set(ids).size, calls <= 2 * names.length], ['h', 'h-1001', 'h-1999', 'h-1-500', 2500, true],
           'belegte Namen dazwischen: insgesamt höchstens zwei Abfragen je Überschrift');
        calls = 0;
        const counted = createMarkdownRenderer(markdownit, { makeSlugger: () => createSlugger(counting()) });
        eq([counted.render('# h\n'.repeat(3000)).headings.at(-1).id, calls >= 3000 && calls <= 2 * 3000], ['h-2999', true],
           'render nimmt die Sprungmarken aus dem Slugger: je Überschrift mindestens eine, höchstens zwei Abfragen (N4)');
        """);

    [Fact]
    public void Zähler_je_Aufruf_neu() => Check("""
        const a = md.render('# A\n[x](a.md) ![y](b.png)');
        const b = md.render('# A\n[x](a.md) ![y](b.png)');
        eq([b.headings[0].id, b.links[0].id, b.images[0].id], ['a', 'L1', 'I1'], 'frisch je render');
        eq(a.html, b.html, 'gleiches Ergebnis');
        eq(md.render(null), { html: '', links: [], images: [], headings: [], tooLarge: false }, 'kein Text');
        """);

    [Fact]
    public void Zu_groß_wird_nicht_gerendert() => Load().Check("""
        let calls = 0;
        const spy = options => {
          const m = markdownit(options);
          const parse = m.parse;
          m.parse = function (...args) { calls++; return parse.apply(this, args); };
          return m;
        };
        const md = createMarkdownRenderer(spy);
        eq(md.render('x'.repeat(524289)), { html: '', links: [], images: [], headings: [], tooLarge: true }, 'zu groß');
        eq(calls, 0, 'markdown-it nicht aufgerufen');
        eq([md.render('x').tooLarge, calls], [false, 1], 'kleine Datei gerendert');
        """);

    [Fact]
    public void Markdown_Rahmen_lang_folgt_der_Sprache()
    {
        JsModule.LoadWithQuery("?lang=en", "markdown-render.js").Check("""
            eq(frameDocument('<p>x</p>', 'light').startsWith('<!doctype html><html lang="en" data-theme="light"><head>'), true, 'Englisch');
            """);
        JsModule.Load("markdown-render.js").Check("""
            eq(frameDocument('<p>x</p>', 'light').startsWith('<!doctype html><html lang="de" data-theme="light"><head>'), true, 'ohne Query Deutsch');
            """);
    }

    [Fact]
    public void Rahmen_mit_eigener_CSP() => Load().Check("""
        const csp = FRAME_CSP.split("'").join('&#39;');
        eq(frameDocument('<p>x</p>', 'light'), '<!doctype html><html lang="de" data-theme="light"><head><meta charset="utf-8">' +
          '<meta http-equiv="Content-Security-Policy" content="' + csp + '"><link rel="stylesheet" href="css/tokens.css">' +
          '<link rel="stylesheet" href="css/preview.css"></head><body class="md"><p>x</p></body></html>', 'Rahmen');
        eq(csp.split('&#39;').join("'"), FRAME_CSP, 'Attribut maskiert, der Browser liest FRAME_CSP');
        eq(['dark', 'x" onload="y', undefined].map(t => frameDocument('', t).includes('data-theme="dark"')), [true, true, true], 'sonst dunkel');
        eq(frameDocument(null, 'light').includes('<body class="md"></body>'), true, 'ohne Inhalt');
        // Teil 7a-2, Task 8 (Gestaltungsnachtrag 6.6): Option surface „central“ setzt data-surface am <html> des Rahmens (Zusatz der
        // Zentrale in tokens.css, im Rahmen); jeder andere Wert und ohne Option wie bisher.
        eq(frameDocument('<p>x</p>', 'dark', { surface: 'central' }).startsWith('<!doctype html><html lang="de" data-theme="dark" data-surface="central"><head>'), true,
          'Zentrale: data-surface am Rahmen');
        eq([undefined, null, '', 'x" onload="y', 'CENTRAL'].map(s => frameDocument('', 'light', { surface: s }).includes('data-surface')), [false, false, false, false, false],
          'sonst kein data-surface');
        eq(frameDocument('<p>x</p>', 'light', {}), frameDocument('<p>x</p>', 'light'), 'ohne Option unverändert');
        // Teil 1 der UX-Überarbeitung, Task 3 (P-3): auch „cockpit“ ist erlaubt.
        eq(frameDocument('<p>x</p>', 'dark', { surface: 'cockpit' }).startsWith('<!doctype html><html lang="de" data-theme="dark" data-surface="cockpit"><head>'), true,
          'Cockpit: data-surface am Rahmen');
        """);

    [Fact]
    public void Rahmen_mit_Terminalschema() => Load().Check("""
        // Plan „Terminal-Aussehen“, Task 2 (TA4): Option termScheme „werkbank“ oder „windows“ setzt data-term-scheme am <html> des
        // Rahmens (die --term-*-Farben des Schemas gelten dort wie in der Seite); jeder andere Wert und ohne Option: kein Attribut.
        eq(frameDocument('<p>x</p>', 'dark', { termScheme: 'werkbank' }).startsWith('<!doctype html><html lang="de" data-theme="dark" data-term-scheme="werkbank"><head>'), true,
          'werkbank am Rahmen');
        eq(frameDocument('', 'light', { termScheme: 'windows' }).includes(' data-term-scheme="windows"'), true, 'windows am Rahmen');
        eq([undefined, null, '', 'xyz', 'x" onload="y', 'Werkbank'].map(s => frameDocument('', 'light', { termScheme: s }).includes('data-term-scheme')),
          [false, false, false, false, false, false], 'sonst kein data-term-scheme');
        eq(frameDocument('<p>x</p>', 'dark', { surface: 'central', termScheme: 'werkbank' }).startsWith(
          '<!doctype html><html lang="de" data-theme="dark" data-surface="central" data-term-scheme="werkbank"><head>'), true, 'mit surface');
        eq(frameDocument('<p>x</p>', 'light', { surface: null }), frameDocument('<p>x</p>', 'light'), 'ohne termScheme unverändert');
        """);

    [Fact]
    public void Alternativtext_und_Titel_maskiert() => Check("""
        eq(md.render('![a"b<c](x.png)').html.includes('alt="a&quot;b&lt;c"'), true, 'alt');
        eq(md.render("![it's & so](x.png)").html.includes('alt="it&#39;s &amp; so"'), true, 'Apostroph und &');
        eq(md.render('[t](a%22b%3Cc%27d.md)').html.includes('title="a&quot;b&lt;c&#39;d.md"'), true, 'title mit Zielpfad');
        eq(md.render('![x"><b>](https://e.com/y.png)').html.includes('>x&quot;&gt;&lt;b&gt;</span>'), true, 'gesperrtes Bild');
        """);

    /// <summary>Titel des gesperrten Netzbildes in Englisch (lang bleibt aus uiLang()).</summary>
    [Fact]
    public void Netzbild_englisch()
    {
        var js = JsModule.LoadWithQuery("?lang=en", "markdown-render.js");
        AddLibrary(js.Engine);
        js.Check("""
            const md = createMarkdownRenderer(markdownit);
            const r = md.render('![Netz](https://e.com/x.png)');
            eq(r.html.includes('<span class="md-img-blocked" title="Image not loaded: only files from the working folder">Netz</span>'), true, 'Netzbild');
            """);
    }
}
