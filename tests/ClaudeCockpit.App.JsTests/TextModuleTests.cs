// TextModuleTests.cs – Wächter der Textmodule (texts/‹bereich›.de.js und .en.js) und der Schlüssel im HTML der Seiten
// Stand: 2026-12-18
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class TextModuleTests
{
    private static string TextsRoot => Path.Combine(JsModule.Root, "texts");

    private static IEnumerable<string> DeFiles() =>
        Directory.Exists(TextsRoot)
            ? Directory.GetFiles(TextsRoot, "*.de.js").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)
            : [];

    private static JsValue Default(Engine engine, string file) => engine.Modules.Import("./texts/" + file).Get("default");

    [GeneratedRegex(@"\bdata-t(?:-title|-aria-label|-placeholder|-alt)?=""([^""]*)""")]
    private static partial Regex PageKey();

    [Fact]
    public void Textmodule_haben_gleiche_Schluessel_und_Parameter()
    {
        var problems = new List<string>();
        foreach (var de in DeFiles())
        {
            var en = de[..^".de.js".Length] + ".en.js";
            if (!File.Exists(Path.Combine(TextsRoot, en))) { problems.Add($"{de}: {en} fehlt"); continue; }
            var engineDe = new Engine(o => o.EnableModules(JsModule.Root));
            var engineEn = new Engine(o => o.EnableModules(JsModule.Root));
            var shapeDe = TextModuleShape.Describe(engineDe, Default(engineDe, de));
            var shapeEn = TextModuleShape.Describe(engineEn, Default(engineEn, en));
            problems.AddRange(TextModuleShape.Diff(shapeDe, shapeEn).Select(p => $"{de}: {p}"));
        }
        foreach (var en in Directory.Exists(TextsRoot) ? Directory.GetFiles(TextsRoot, "*.en.js").Select(Path.GetFileName).OfType<string>() : [])
            if (!File.Exists(Path.Combine(TextsRoot, en[..^".en.js".Length] + ".de.js"))) problems.Add($"{en}: .de.js fehlt");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TextModuleShape_findet_Abweichungen()
    {
        var engine = new Engine();
        JsValue Obj(string source) => engine.Evaluate("(" + source + ")");
        var de = TextModuleShape.Describe(engine, Obj("({ a: 'Hallo {name}', b: ({ count, unit }) => `${count} ${unit}`, c: { d: 'x' } })"));
        Assert.Equal("text{name}", de["a"]);
        Assert.Equal("fn(count,unit)", de["b"]);
        Assert.Equal("text{}", de["c.d"]);

        Assert.Empty(TextModuleShape.Diff(de, TextModuleShape.Describe(engine, Obj("({ a: 'Hi {name}', b: ({ unit, count }) => 'x', c: { d: 'y' } })"))));

        var diff = TextModuleShape.Diff(de, TextModuleShape.Describe(engine,
            Obj("({ a: 'Hi {nom}', b: ({ count }) => 'x', c: 'y', extra: 'z' })")));
        Assert.Contains(diff, p => p.StartsWith("a:"));
        Assert.Contains(diff, p => p.StartsWith("b:"));
        Assert.Contains(diff, p => p.StartsWith("c.d: fehlt in en"));
        Assert.Contains(diff, p => p.StartsWith("extra: fehlt in de"));
    }

    [Fact]
    public void Seitenschluessel_stehen_in_den_Textmodulen()
    {
        var pages = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "wwwroot"), "*.html");
        Assert.NotEmpty(pages);
        var problems = new List<string>();
        foreach (var page in pages)
        {
            foreach (Match match in PageKey().Matches(File.ReadAllText(page)))
            {
                var key = match.Groups[1].Value;
                var dot = key.IndexOf('.');
                if (dot <= 0) { problems.Add($"{Path.GetFileName(page)}: Schlüssel „{key}“ ohne Bereich"); continue; }
                var file = Kebab(key[..dot]) + ".de.js";
                if (!File.Exists(Path.Combine(TextsRoot, file))) { problems.Add($"{Path.GetFileName(page)}: {key}: {file} fehlt"); continue; }
                var engine = new Engine(o => o.EnableModules(JsModule.Root));
                var node = Default(engine, file);
                foreach (var part in key[(dot + 1)..].Split('.'))
                    node = node.IsObject() && node.AsObject().HasOwnProperty(part) ? node.AsObject().Get(part) : JsValue.Undefined;
                if (!node.IsString()) problems.Add($"{Path.GetFileName(page)}: {key}: kein Text in {file}");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Bereichsname_camelCase_wird_zum_Dateinamen()
    {
        Assert.Equal("status-bar", Kebab("statusBar"));
        Assert.Equal("session", Kebab("session"));
    }

    private static string Kebab(string camel) => Regex.Replace(camel, "(?<=[a-z0-9])([A-Z])", m => "-" + m.Value.ToLowerInvariant());

    /// <summary>applyPageTexts setzt textContent und löscht Kindelemente (Symbole): Jedes Element mit data-t hat nur Text.</summary>
    [Fact]
    public void Elemente_mit_data_t_haben_keine_Kinder()
    {
        var problems = new List<string>();
        var total = 0;
        foreach (var page in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "wwwroot"), "*.html"))
        {
            var html = File.ReadAllText(page);
            var plain = ElementWithText().Matches(html).Count;
            var all = Regex.Matches(html, @"<\w+\b[^>]*\sdata-t=""").Count;
            total += all;
            if (plain != all) problems.Add($"{Path.GetFileName(page)}: {all - plain} von {all} Elementen mit data-t haben Kindelemente");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(total >= 8, $"zu wenige Elemente mit data-t gefunden: {total}");
    }

    [GeneratedRegex(@"<(?<tag>\w+)\b[^>]*\sdata-t=""[^""]*""[^>]*>[^<]*</\k<tag>>")]
    private static partial Regex ElementWithText();

    // ---------- Rückfall im Markup, Übergabe der Bereiche, Seiten ohne festen Text ----------

    /// <summary>Seiten, deren Texte alle über data-t… laufen.</summary>
    private static readonly string[] KeyedPages = ["agents", "preview", "usage", "artifact-window", "index", "archive", "central", "tasks"];

    /// <summary>Texte, die in beiden Sprachen gleich lauten (Eigennamen, Werte von Claude); Tasks ergänzen mit Begründung.</summary>
    private static readonly string[] SameInBothLanguages =
        ["Claude Cockpit", "Claude", "claude.ai", "Terminal", "Opus", "Sonnet", "Haiku", "Fable", "low", "medium", "high", "xhigh", "max"];

    /// <summary>Seite (Dateiname ohne .html) → Einstiegsmodul, das createPageEntry aufruft.</summary>
    private static readonly Dictionary<string, string> PageEntries = new()
    {
        ["index"] = "main.js", ["agents"] = "agents-main.js", ["preview"] = "preview-main.js", ["usage"] = "usage-main.js",
        ["artifact-window"] = "artifact-window.js", ["central"] = "central-main.js", ["archive"] = "archive-main.js", ["tasks"] = "tasks-main.js",
    };

    private static string WwwRoot => Path.Combine(AppContext.BaseDirectory, "wwwroot");

    private static readonly Regex StartTag = new(@"<([A-Za-z][\w:\-]*)((?:""[^""]*""|'[^']*'|[^>""'])*)>", RegexOptions.CultureInvariant);
    private static readonly Regex Attribute = new(@"([\w:\-.]+)\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.CultureInvariant);

    private static Dictionary<string, string> Attributes(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match a in Attribute.Matches(text)) d[a.Groups[1].Value] = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Value;
        return d;
    }

    [Fact]
    public void Rueckfall_im_Markup_gleich_dem_deutschen_Textmodul()
    {
        var problems = new List<string>();
        var modules = new Dictionary<string, JsValue?>();
        foreach (var page in Directory.GetFiles(WwwRoot, "*.html"))
        {
            var name = Path.GetFileName(page);
            var html = File.ReadAllText(page);
            foreach (Match tag in StartTag.Matches(html))
            {
                var attrs = Attributes(tag.Groups[2].Value);
                foreach (var (attr, key) in attrs.Where(kv => kv.Key == "data-t" || kv.Key.StartsWith("data-t-", StringComparison.Ordinal)))
                {
                    string fallback;
                    if (attr == "data-t")
                    {
                        var end = html.IndexOf("</" + tag.Groups[1].Value, tag.Index + tag.Length, StringComparison.OrdinalIgnoreCase);
                        if (end < 0) { problems.Add($"{name}: {key}: kein Ende des Elements"); continue; }
                        fallback = System.Net.WebUtility.HtmlDecode(html[(tag.Index + tag.Length)..end]);
                    }
                    else
                    {
                        if (!attrs.TryGetValue(attr["data-t-".Length..], out var value)) { problems.Add($"{name}: {key}: Attribut {attr["data-t-".Length..]} fehlt"); continue; }
                        fallback = System.Net.WebUtility.HtmlDecode(value);
                    }
                    var dot = key.IndexOf('.');
                    if (dot <= 0) continue; // meldet Seitenschluessel_stehen_in_den_Textmodulen
                    var file = Kebab(key[..dot]) + ".de.js";
                    if (!File.Exists(Path.Combine(TextsRoot, file))) continue; // ebenso
                    if (!modules.TryGetValue(file, out var node))
                    {
                        var engine = new Engine(o => o.EnableModules(JsModule.Root));
                        modules[file] = node = Default(engine, file);
                    }
                    foreach (var part in key[(dot + 1)..].Split('.'))
                        node = node is { } n && n.IsObject() && n.AsObject().HasOwnProperty(part) ? n.AsObject().Get(part) : null;
                    if (node is not { } v || !v.IsString()) { problems.Add($"{name}: {key}: im deutschen Modul keine Zeichenkette (Funktionen sind in HTML verboten)"); continue; }
                    var german = v.AsString();
                    if (german.Contains('{')) { problems.Add($"{name}: {key}: Wert mit {{…}} ist in HTML verboten"); continue; }
                    if (!string.Equals(fallback, german, StringComparison.Ordinal))
                        problems.Add($"{name}: {key}: Rückfall „{fallback}“ ≠ Modul „{german}“");
                }
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Seitenbereiche_kommen_bei_der_Seite_an()
    {
        var problems = new List<string>();
        foreach (var page in Directory.GetFiles(WwwRoot, "*.html"))
        {
            var pageName = Path.GetFileNameWithoutExtension(page);
            var areas = PageKey().Matches(File.ReadAllText(page)).Select(m => m.Groups[1].Value).Where(k => k.Contains('.'))
                .Select(k => k[..k.IndexOf('.')]).Distinct(StringComparer.Ordinal).ToList();
            if (areas.Count == 0) continue;
            if (!PageEntries.TryGetValue(pageName, out var entryFile)) { problems.Add($"{pageName}.html: kein Einstiegsmodul in PageEntries"); continue; }
            var source = File.ReadAllText(Path.Combine(JsModule.Root, entryFile));
            var passed = new HashSet<string>(StringComparer.Ordinal);
            // Nur die Übergabe im Aufruf createPageEntry({ … texts: { … } }) zählt (Zeilenkommentare vorher entfernt, Optionen mit
            // Klammern bis zu einer Ebene davor erlaubt); ein loses „texts: {“ anderswo (Kommentar, Hilfsobjekt) zählt nicht.
            var code = Regex.Replace(source, @"//[^\r\n]*", "");
            foreach (Match block in Regex.Matches(code, @"\bcreatePageEntry\s*\(\s*\{(?:[^{}]|\{[^{}]*\})*?\btexts\s*:\s*\{([^}]*)\}"))
                foreach (Match key in Regex.Matches(block.Groups[1].Value, @"([A-Za-z_]\w*)\s*:"))
                    passed.Add(key.Groups[1].Value);
            foreach (var area in areas.Where(a => !passed.Contains(a)))
                problems.Add($"{pageName}.html nennt den Bereich „{area}“, {entryFile} übergibt ihn nicht an createPageEntry (texts: {{ {area}: … }})");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static readonly Regex Letters2 = new(@"\p{L}{2}", RegexOptions.CultureInvariant);
    private static readonly Regex Hidden = new(@"<!--.*?-->|<!doctype[^>]*>|<script\b.*?</script>|<style\b.*?</style>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex HtmlToken = new(@"<(/?)([A-Za-z][\w:\-]*)((?:""[^""]*""|'[^']*'|[^>""'])*)>|([^<]+)", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
        { "meta", "link", "br", "hr", "img", "input", "source", "area", "base", "col", "embed", "wbr" };

    /// <summary>Texte ohne Schlüssel in einem HTML-Stück: Textknoten mit mindestens zwei Buchstaben ohne data-t am Elternelement und
    /// title/aria-label/placeholder/alt ohne data-t-‹attr›; Texte aus <paramref name="same"/> sind frei.</summary>
    private static List<string> UnkeyedTexts(string html, IReadOnlyCollection<string> same)
    {
        var found = new List<string>();
        var stack = new List<(string Name, bool HasKey)>();
        foreach (Match m in HtmlToken.Matches(Hidden.Replace(html, "")))
        {
            if (m.Groups[4].Success)
            {
                var text = System.Net.WebUtility.HtmlDecode(m.Groups[4].Value).Trim();
                if (text.Length == 0 || !Letters2.IsMatch(text) || same.Contains(text)) continue;
                if (stack.Count == 0 || !stack[^1].HasKey) found.Add(text);
                continue;
            }
            var name = m.Groups[2].Value;
            if (m.Groups[1].Value == "/")
            {
                var k = stack.FindLastIndex(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
                if (k >= 0) stack.RemoveRange(k, stack.Count - k);
                continue;
            }
            var attrs = Attributes(m.Groups[3].Value);
            foreach (var attr in new[] { "title", "aria-label", "placeholder", "alt" })
            {
                if (!attrs.TryGetValue(attr, out var raw)) continue;
                var value = System.Net.WebUtility.HtmlDecode(raw).Trim();
                if (value.Length == 0 || !Letters2.IsMatch(value) || same.Contains(value) || attrs.ContainsKey("data-t-" + attr)) continue;
                found.Add(value);
            }
            if (!VoidTags.Contains(name) && !m.Groups[3].Value.TrimEnd().EndsWith('/')) stack.Add((name, attrs.ContainsKey("data-t")));
        }
        return found;
    }

    [Theory]
    [InlineData("<p>Vorschau</p>", 1)]
    [InlineData("<p data-t=\"a.b\">Vorschau</p>", 0)]
    [InlineData("<p>Terminal</p>", 0)]
    [InlineData("<b title=\"Suchen\">x</b>", 1)]
    [InlineData("<b title=\"Suchen\" data-t-title=\"a.b\">x</b>", 0)]
    [InlineData("<script>var a = 'Vorschau';</script><!-- Hinweis --><p>Claude Cockpit</p>", 0)]
    public void Feste_Texte_Erkennung_Selbsttest(string html, int expected)
    {
        var found = UnkeyedTexts(html, SameInBothLanguages);
        Assert.True(found.Count == expected, $"{html} -> {found.Count} Funde ({string.Join(" | ", found)})");
    }

    [Fact]
    public void Seiten_ohne_festen_Text()
    {
        var problems = new List<string>();
        foreach (var page in KeyedPages)
            foreach (var text in UnkeyedTexts(File.ReadAllText(Path.Combine(WwwRoot, page + ".html")), SameInBothLanguages))
                problems.Add($"{page}.html: fester Text ohne Schlüssel: „{text}“");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
    // ---------- Seite der Zentrale ----------

    /// <summary>Wert eines Schlüssels „bereich.pfad“ im Textmodul der Sprache (de oder en); null, wenn er keine Zeichenkette ist.</summary>
    private static string? ModuleText(Dictionary<string, JsValue?> cache, string lang, string key)
    {
        var dot = key.IndexOf('.');
        if (dot <= 0) return null;
        var file = Kebab(key[..dot]) + "." + lang + ".js";
        if (!File.Exists(Path.Combine(TextsRoot, file))) return null;
        if (!cache.TryGetValue(file, out var node))
        {
            var engine = new Engine(o => o.EnableModules(JsModule.Root));
            cache[file] = node = Default(engine, file);
        }
        foreach (var part in key[(dot + 1)..].Split('.'))
            node = node is { } n && n.IsObject() && n.AsObject().HasOwnProperty(part) ? n.AsObject().Get(part) : null;
        return node is { } v && v.IsString() ? v.AsString() : null;
    }

    private static readonly Regex TextElement = new(@"<(?<tag>\w+)\b[^>]*\sdata-t=""(?<key>[^""]*)""[^>]*>(?<inner>[^<]*)</\k<tag>>", RegexOptions.CultureInvariant);
    private static readonly Regex AnyTag = new("<[^>]*>", RegexOptions.CultureInvariant);

    private static string Normalized(string html) =>
        Regex.Replace(System.Net.WebUtility.HtmlDecode(AnyTag.Replace(html, "")), @"\s+", " ").Trim();

    /// <summary>Rauchtests lesen den textContent der Knöpfe und Reiter; unter Deutsch bleibt er nach applyPageTexts gleich dem Rückfall im Markup.</summary>
    [Fact]
    public void Knoepfe_behalten_ihren_Text()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, "central.html")) + File.ReadAllText(Path.Combine(WwwRoot, "tasks.html")); // auch die Knöpfe des Fensters „Aufgaben“
        var cache = new Dictionary<string, JsValue?>();
        var problems = new List<string>();
        var count = 0;
        foreach (Match m in Regex.Matches(html, @"<button\b(?<attrs>[^>]*)>(?<inner>.*?)</button>", RegexOptions.Singleline | RegexOptions.CultureInvariant))
        {
            count++;
            var inner = m.Groups["inner"].Value;
            var after = TextElement.Replace(inner, e =>
            {
                var german = ModuleText(cache, "de", e.Groups["key"].Value);
                return german is null ? e.Value : System.Net.WebUtility.HtmlEncode(german);
            });
            // Knopf selbst mit data-t (kein Kind): sein Text wird ersetzt
            var own = Regex.Match(m.Groups["attrs"].Value, @"\bdata-t=""([^""]*)""");
            var expected = Normalized(inner);
            var actual = own.Success ? Normalized(System.Net.WebUtility.HtmlEncode(ModuleText(cache, "de", own.Groups[1].Value) ?? "")) : Normalized(after);
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
                problems.Add($"Knopf {m.Groups["attrs"].Value.Trim()[..Math.Min(60, m.Groups["attrs"].Value.Trim().Length)]}: Markup „{expected}“ ≠ nach applyPageTexts „{actual}“");
        }
        Assert.True(count >= 25, $"zu wenige Knöpfe und Reiter gefunden: {count}");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>Jeder Schlüssel von central.html steht im englischen Modul, ohne deutsche Zeichen; wichtige Werte wörtlich.</summary>
    [Fact]
    public void Zentrale_Seitentexte_englisch()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, "central.html"));
        var cache = new Dictionary<string, JsValue?>();
        var problems = new List<string>();
        var german = new Regex("[äöüÄÖÜß„“]");
        var keys = PageKey().Matches(html).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();
        Assert.True(keys.Count >= 50, $"zu wenige Schlüssel in central.html: {keys.Count}");
        foreach (var key in keys)
        {
            var en = ModuleText(cache, "en", key);
            if (en is null) problems.Add($"{key}: kein englischer Text");
            else if (german.IsMatch(en)) problems.Add($"{key}: deutsches Zeichen in „{en}“");
        }
        string Value(string key) => ModuleText(cache, "en", key) ?? "?" + key;
        Assert.Equal("Hub – Claude Cockpit", Value("central.head.title"));
        Assert.Equal("Hub", Value("central.head.brand"));
        Assert.Equal("Search titles or folders", Value("centralTalks.talks.placeholderPlain"));
        Assert.Equal("Ctrl+F", Value("central.head.searchKey"));
        Assert.Equal("Only active", Value("central.head.onlyActive"));
        Assert.Equal("Prerequisites", Value("central.dialogs.prereqTitle"));
        Assert.Equal("Check again", Value("central.dialogs.recheck"));
        Assert.Equal("Open folder…", Value("centralDetail.actions.openFolder"));
        // Reiter der Artefakte: Sortierung und Suchfeld wortgleich mit artifactsTexts
        Assert.Equal("Recent", Value("artifacts.list.sorts.recent"));
        Assert.Equal("Name", Value("artifacts.list.sorts.name"));
        Assert.Equal("Created", Value("artifacts.list.sorts.created"));
        Assert.Equal("Search name…", Value("centralArtifacts.main.searchPlaceholder"));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

}
