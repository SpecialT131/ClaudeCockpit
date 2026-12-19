// PageMarkupTests.cs – feste Regeln für index.html und die Stylesheets in css/
// Stand: 2026-12-18
using System.Text.RegularExpressions;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class PageMarkupTests
{
    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([AppContext.BaseDirectory, "wwwroot", .. path]));

    /// <summary>wwwroot im Quellbaum (src/ClaudeCockpit.App/wwwroot), gesucht über ClaudeCockpit.slnx oberhalb der
    /// Testausgabe. Für Prüfungen, die eine alte Kopie in der Testausgabe nicht täuschen darf.</summary>
    private static string SourceWwwroot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ClaudeCockpit.slnx")))
                return Path.Combine(dir.FullName, "src", "ClaudeCockpit.App", "wwwroot");
        }
        throw new InvalidOperationException($"ClaudeCockpit.slnx nicht gefunden über {AppContext.BaseDirectory}");
    }

    /// <summary>Alle Stylesheets außer tokens.css, ohne Kommentare, mit Dateiname.</summary>
    private static List<(string Name, string Css)> StyleSheets()
    {
        var sheets = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "wwwroot", "css"), "*.css")
            .Where(f => !string.Equals(Path.GetFileName(f), "tokens.css", StringComparison.OrdinalIgnoreCase))
            .Select(f => (Name: Path.GetFileName(f), Css: Comment().Replace(File.ReadAllText(f), "")))
            .ToList();
        Assert.Contains(sheets, s => s.Name == "cockpit.css");
        return sheets;
    }

    /// <summary>Wörter im Inneren eines Elements: ohne Tags und ohne die Zeichen der Oberfläche (SymbolText.PlainWords).
    /// Tests prüfen Wörter und das Vorhandensein eines Symbols, nie das Zeichen selbst.</summary>
    private static string WordsOf(string innerHtml) => SymbolText.PlainWords(Regex.Replace(innerHtml, "<[^>]+>", " "));

    /// <summary>Muster des Platzes für ein Symbol: span.status-symbol mit aria-hidden="true", leer – das Symbol setzt das Modul aus ICONS.</summary>
    private const string MarkSpan = "<span class=\"status-symbol\" aria-hidden=\"true\"></span>"; // Klasse wie vorher fest

    /// <summary>Öffnendes Tag des Elements mit genau dieser id (Attribute dürfen über mehrere Zeilen gehen). Nur das
    /// Attribut id selbst, nicht data-id oder ein anderes auf „-id“ endendes.</summary>
    private static string OpeningTag(string html, string id)
    {
        var match = Regex.Match(html, "<(\\w+)\\b[^>]*(?<![\\w-])id=\"" + Regex.Escape(id) + "\"[^>]*>");
        Assert.True(match.Success, $"Element mit id=\"{id}\" fehlt in der Seite");
        return match.Value;
    }

    // Der Zusatz im Kopf „Ganzes Projekt“ ändert beim Nachlesen seine Breite; er kürzt und hat feste
    // Ziffernbreite, damit das Sortier-Segment nicht wegen seiner Länge in die zweite Zeile springt und an der Schwelle hin- und herwechselt.
    [Fact]
    public void Zusatz_im_Kopf_Ganzes_Projekt_kuerzt_und_hat_feste_Ziffernbreite()
    {
        var css = StyleSheets().Single(s => s.Name == "files.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".artifacts-project__extra").Groups[2].Value;
        foreach (var part in new[] { "min-width: 0;", "overflow: hidden;", "text-overflow: ellipsis;", "white-space: nowrap;", "font-variant-numeric: tabular-nums;" })
            Assert.Contains(part, rule, StringComparison.Ordinal);
        Assert.DoesNotContain("overflow-wrap", rule, StringComparison.Ordinal);
    }

    [Fact]
    public void OpeningTag_trifft_nur_das_Attribut_id()
    {
        // data-id="…" (oder ein anderes Attribut, das auf „-id“ endet) vor dem echten Element darf nicht treffen.
        const string html = "<div data-id=\"status-model\" class=\"x\"></div>\n<span aria-x-id=\"status-model\"></span>\n" +
                            "<button type=\"button\"\n        id=\"status-model\" aria-haspopup=\"menu\">Modell</button>";
        Assert.StartsWith("<button type=\"button\"", OpeningTag(html, "status-model"));
    }

    [Fact]
    public void Kein_color_scheme_Meta_in_der_Seite()
    {
        var html = Read("index.html");
        Assert.DoesNotMatch("""<meta[^>]+name\s*=\s*["']color-scheme["']""", html);
        // Die Farbschemata stehen in tokens.css je data-theme.
        var tokens = Read("css", "tokens.css");
        Assert.Contains("color-scheme: dark;", tokens);
        Assert.Contains("color-scheme: light;", tokens);
    }

    /// <summary>Inhalt des CSP-Meta-Tags (Attribut content, über mehrere Zeilen erlaubt).</summary>
    private static string CspOf(string html)
    {
        var match = Regex.Match(html, """<meta\s+http-equiv="Content-Security-Policy"\s+content="([^"]*)""", RegexOptions.Singleline);
        Assert.True(match.Success, "CSP-Meta-Tag fehlt");
        return match.Groups[1].Value;
    }

    [Fact]
    public void CSP_nur_um_Blob_Bilder_erweitert()
    {
        // Bilder der Markdown-Vorschau als Blob-URL; frame-src bleibt beim Standard
        // 'none'. Die Gleichheit mit agents.html prüft
        // Agentenseite_mit_derselben_CSP_wie_die_Startseite.
        Assert.Equal(
            "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob:; font-src 'self'; " +
            "connect-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'",
            CspOf(Read("index.html")));
    }

    [Fact]
    public void Markdown_Bibliothek_lädt_vor_main()
    {
        foreach (var (page, module) in new[] { ("index.html", "js/main.js"), ("agents.html", "js/agents-main.js"), ("tasks.html", "js/tasks-main.js") })
        {
            var html = Read(page);
            var library = html.IndexOf("<script src=\"vendor/markdown-it/markdown-it.umd.min.js\"></script>", StringComparison.Ordinal);
            var main = html.IndexOf($"<script type=\"module\" src=\"{module}\">", StringComparison.Ordinal);
            Assert.True(library >= 0, $"Skript vendor/markdown-it/markdown-it.umd.min.js fehlt in {page}");
            Assert.True(main > library, $"markdown-it muss in {page} vor {module} laden");
        }
    }

    /// <summary>Prism 1.30.0 in Abhängigkeitsfolge.</summary>
    private static readonly string[] PrismScripts =
        ["js/prism-setup.js", .. new[] { "core", "clike", "markup", "css", "javascript", "typescript", "json", "csharp",
         "powershell", "bash", "python", "yaml", "sql" }.Select(name => $"vendor/prism/prism-{name}.min.js")];

    [Fact]
    public void Prism_lädt_nach_seiner_Einstellung_vor_dem_Modul()
    {
        foreach (var (page, module) in new[] { ("index.html", "js/main.js"), ("agents.html", "js/agents-main.js"), ("tasks.html", "js/tasks-main.js") })
        {
            var html = Read(page);
            var at = PrismScripts.Select(src => html.IndexOf($"<script src=\"{src}\"></script>", StringComparison.Ordinal)).ToArray();
            for (var i = 0; i < at.Length; i++)
                Assert.True(at[i] >= 0, $"{page}: Skript {PrismScripts[i]} fehlt");
            for (var i = 1; i < at.Length; i++)
                Assert.True(at[i] > at[i - 1], $"{page}: {PrismScripts[i]} muss nach {PrismScripts[i - 1]} laden");
            var main = html.IndexOf($"<script type=\"module\" src=\"{module}\">", StringComparison.Ordinal);
            Assert.True(main > at[^1], $"{page}: Prism muss vor {module} laden");
            var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
            Assert.DoesNotMatch("prism-(markdown|diff)|vendor/prism/plugins", code);
            Assert.DoesNotContain("language-", code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Konfiguration_der_Detailansicht_nach_Terminal_und_Farbschema()
    {
        var main = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "js", "main.js"));
        var receivers = Regex.Matches(main, @"bridge\.on\('config',").Select(m => m.Index).ToList();
        Assert.Equal(6, receivers.Count);
        Assert.StartsWith("bridge.on('config', onGuideConfig);", main[receivers[5]..], StringComparison.Ordinal);
        Assert.Matches(@"^bridge\.on\('config', message => applyArtifactsInApp\(message\?\.sidebar\?\.artifactsInApp === true\)\);", main[receivers[2]..]);
        Assert.Matches(@"^bridge\.on\('config', message => voiceButton\.applyConfig\(message\?\.voice\)\);", main[receivers[3]..]);
        Assert.Matches(@"^bridge\.on\('config', message => artifactsTab\.setPrefs\(", main[receivers[4]..]);
        var first = main[receivers[0]..receivers[1]];
        Assert.Contains("startup.config(config);", first, StringComparison.Ordinal);
        Assert.DoesNotContain("detail.applyConfig", first, StringComparison.Ordinal);
        Assert.Matches(@"^bridge\.on\('config', message => detail\.applyConfig\(message\.agents\)\);", main[receivers[1]..]);
    }

    [Fact]
    public void Leiste_wartet_in_main_verdrahtet()
    {
        var main = Read("js", "main.js");
        Assert.Single(Regex.Matches(main, @"bridge\.on\('banner-clear',"));
        Assert.Contains("bridge.on('banner-clear', message => bannerBar.clearScope(message.scope));", main, StringComparison.Ordinal);
        var at = main.IndexOf("onRestart: trigger => {", StringComparison.Ordinal);
        Assert.True(at >= 0, "onRestart der Ende-Anzeige fehlt in main.js");
        var restart = main[at..main.IndexOf("\n    },", at, StringComparison.Ordinal)];
        Assert.Contains("bannerBar.clearSession();", restart, StringComparison.Ordinal);
        Assert.DoesNotContain("bannerBar.clearScope('session')", main, StringComparison.Ordinal);
    }

    [Fact]
    public void Stile_der_Agententexte_in_beiden_Seiten()
    {
        // css/markdown-detail.css in beiden Seiten nach css/messages.css (messages.css bleibt direkt nach
        // agents.css); Codeblöcke mit eigenem waagerechten Bildlauf, der eingeklappte Auftrag nach Höhe, Syntaxfarben
        // nur über --tok-* aus tokens.css – jede dort definierte Farbe ist hier vergeben, jede hier genutzte dort definiert.
        foreach (var page in new[] { "index.html", "agents.html" })
        {
            var html = Read(page);
            var messages = html.IndexOf("href=\"css/messages.css\"", StringComparison.Ordinal);
            var detail = html.IndexOf("href=\"css/markdown-detail.css\"", StringComparison.Ordinal);
            Assert.True(messages >= 0 && detail > messages, $"{page} lädt css/markdown-detail.css nicht nach css/messages.css");
        }
        var css = StyleSheets().Single(s => s.Name == "markdown-detail.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var code = RuleOf(".md pre.md-code");
        Assert.Contains("overflow-x: auto;", code, StringComparison.Ordinal);
        Assert.Contains("white-space: pre;", code, StringComparison.Ordinal);
        var clamped = RuleOf(".detail__briefing--clamped");
        Assert.Contains("max-height:", clamped, StringComparison.Ordinal);
        Assert.Contains("overflow: hidden;", clamped, StringComparison.Ordinal);
        // Überschriften kleiner als die Abschnittsköpfe – so groß wie .detail__heading
        // (--wb-fs-body, unter dem Fließtext --wb-fs-reading) und nicht kräftiger (höchstens 600).
        var agentsCss = StyleSheets().Single(s => s.Name == "agents.css").Css;
        // der Abschnittskopf ist ein „label“ (13/20) in der Kopfschrift, 600, ohne Sperrung; die Überschriften der Texte
        // (--wb-fs-body = 13 px im Cockpit-Thema) sind nicht größer.
        var sectionHead = Rule().Matches(agentsCss).First(m => m.Groups[1].Value.Trim() == ".detail__heading").Groups[2].Value;
        Assert.Contains("font: 600 var(--wb-fs-label)/var(--wb-lh-label) var(--wb-font-head);", sectionHead, StringComparison.Ordinal);
        Assert.DoesNotContain("letter-spacing", sectionHead, StringComparison.Ordinal);
        Assert.Contains("font-size: var(--wb-fs-body);", RuleOf(".md .md-h"), StringComparison.Ordinal);
        foreach (var rule in Rule().Matches(css).Where(m => m.Groups[1].Value.Contains("md-h", StringComparison.Ordinal)))
        {
            Assert.DoesNotMatch(@"font-size:(?!\s*var\(--wb-fs-body\);)", rule.Groups[2].Value);
            Assert.DoesNotMatch(@"font-weight:\s*(700|800|900|bold|bolder)", rule.Groups[2].Value);
        }
        var used = Regex.Matches(css, @"var\(--(tok-[a-z-]+)\)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var tokens = Read("css", "tokens.css");
        var defined = Regex.Matches(tokens, @"--(tok-[a-z-]+)\s*:").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(defined);
        Assert.True(used.SetEquals(defined), $"--tok-*: genutzt {string.Join(", ", used.Order())}, definiert {string.Join(", ", defined.Order())}");
    }

    [Fact]
    public void Terminal_Ansicht_daemmt_ihre_Bloecke_ein()
    {
        // Jeder Block des Reiters „Terminal“ der Detailansicht
        // (.term-block) mit content-visibility: auto – außerhalb des Bilds zeichnet und legt der Browser ihn nicht aus; ein
        // neuer Eintrag kostet so nicht das Layout aller ≈ 2000 Blöcke. contain-intrinsic-height mit „auto“, damit die Höhe
        // nach dem ersten Zeichnen gemerkt wird; overflow-clip-margin ≥ 3 px, weil content-visibility auch die Malfläche
        // eindämmt – sonst schnitte der Block den Fokusrahmen eines Codeblocks oder Links (2 px Breite, 1 px Abstand) ab.
        var css = StyleSheets().Single(s => s.Name == "agents.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".term-block").Groups[2].Value;
        Assert.Contains("content-visibility: auto;", rule, StringComparison.Ordinal);
        Assert.Matches(@"contain-intrinsic-height:\s*auto\s+\d+px;", rule);
        var margin = Regex.Match(rule, @"overflow-clip-margin:\s*(\d+)px;");
        Assert.True(margin.Success && int.Parse(margin.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 3,
            "overflow-clip-margin fehlt oder ist kleiner als 3 px (Fokusrahmen)");
        foreach (var other in new[] { "markdown-detail.css", "agent-window.css", "cockpit.css" })
            Assert.DoesNotContain("content-visibility", StyleSheets().Single(s => s.Name == other).Css, StringComparison.Ordinal);
    }

    [Fact]
    public void Hinweis_im_Terminal_mit_eigener_Farbe()
    {
        // Der Hinweis „Als Text gezeigt …“ im Reiter „Terminal“ ist term-line--note mit der
        // gedimmten Farbe; keine Regel mit data-status (Blöcke von Text-Einträgen tragen „pending“ vom Host) trifft ihn.
        var sheets = StyleSheets().ToList();
        var rule = Rule().Matches(sheets.Single(s => s.Name == "markdown-detail.css").Css)
            .Single(m => m.Groups[1].Value.Trim() == ".term-line--note").Groups[2].Value;
        Assert.Contains("color: var(--wb-text-3);", rule, StringComparison.Ordinal);
        foreach (var (name, css) in sheets)
            foreach (Match m in Rule().Matches(css))
                Assert.False(m.Groups[1].Value.Contains("data-status", StringComparison.Ordinal) && m.Groups[1].Value.Contains("term-line--note", StringComparison.Ordinal),
                    $"{name}: Regel mit data-status trifft den Hinweis: {m.Groups[1].Value.Trim()}");
    }

    [Fact]
    public void Stile_der_Markdown_Vorschau_nur_im_Rahmen()
    {
        // css/preview.css gestaltet das Dokument im Sandbox-Rahmen (frameDocument, markdown-render.js); in den Seiten
        // selbst gälten seine Regeln für html, body und [hidden] des Cockpits. Im Rahmen gilt cockpit.css nicht – die
        // Regel für [hidden] steht deshalb dort selbst.
        Assert.DoesNotContain("css/preview.css", Read("index.html"), StringComparison.Ordinal);
        Assert.DoesNotContain("css/preview.css", Read("agents.html"), StringComparison.Ordinal);
        Assert.DoesNotContain("css/preview.css", Read("preview.html"), StringComparison.Ordinal); // Vorschaufenster
        var preview = StyleSheets().Single(s => s.Name == "preview.css").Css;
        Assert.Matches(@"\[hidden\]\s*\{\s*display:\s*none\s*!important;", preview);
        Assert.Matches(@"body\.md\s*\{[^}]*max-width:\s*960px;", preview);
        Assert.Contains("::highlight(preview-find-active)", preview, StringComparison.Ordinal);
        // Keine Bilder und keine Adressen: die CSP des Rahmens erlaubt nur img-src blob: (Fix 8, Haken der Aufgabenliste).
        Assert.DoesNotContain("url(", preview, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Haken_der_Aufgabenliste_in_eigener_Box()
    {
        // Fix 8: Das deaktivierte Kästchen zeichnete Chromium im hellen Schema hellgrau
        // auf Weiß – „erledigt“ war kaum zu sehen. Eigene Box: Rand in --wb-text-3, erledigt gefüllt in --md-link
        // mit Haken in --term-background (Kontraste: TokenContrastTests.Haken_der_Aufgabenliste_sichtbar), im
        // Kontrastmodus Systemfarben.
        var preview = StyleSheets().Single(s => s.Name == "preview.css").Css;
        Assert.Matches(@"\.md input\.task\s*\{[^}]*appearance:\s*none;[^}]*border:\s*1px solid var\(--wb-text-3\);", preview);
        Assert.Matches(@"\.md input\.task:checked\s*\{[^}]*border-color:\s*var\(--md-link\);[^}]*background:\s*var\(--md-link\);", preview);
        Assert.Matches(@"\.md input\.task:checked::after\s*\{[^}]*border-color:\s*var\(--term-background\);", preview);
        var media = preview.IndexOf("@media (forced-colors: active)", StringComparison.Ordinal);
        Assert.True(media >= 0, "Kontrastmodus fehlt in preview.css");
        var forced = Block(preview, preview.IndexOf('{', media));
        Assert.Matches(@"\.md input\.task\s*\{[^}]*forced-color-adjust:\s*none;[^}]*CanvasText", forced);
        Assert.Matches(@"\.md input\.task:checked\s*\{[^}]*Highlight;", forced);
        Assert.Matches(@"\.md input\.task:checked::after\s*\{[^}]*HighlightText", forced);
    }

    [Fact]
    public void Dialog_Öffnen_mit_in_beiden_Seiten()
    {
        // #editor-choice in beiden Seiten als modaler Dialog, startet hidden; den Inhalt baut
        // editor-choice.js. Nur in index.html mit data-pointer-focus="take". Lage:
        // deckende Ebene über der ganzen Seite (fest, inset 0) mit z-index 40 – über Griff (20) und Ziehlinie (30) der
        // Seitenleiste; die Terminalgröße ändert sie nie.
        var index = Read("index.html");
        var agents = Read("agents.html");
        foreach (var html in new[] { index, agents })
        {
            var tag = OpeningTag(html, "editor-choice");
            Assert.StartsWith("<div", tag, StringComparison.Ordinal);
            Assert.Contains("class=\"editor-choice\"", tag, StringComparison.Ordinal);
            Assert.Contains("role=\"dialog\"", tag, StringComparison.Ordinal);
            Assert.Contains("aria-modal=\"true\"", tag, StringComparison.Ordinal);
            Assert.Matches(@"\shidden[\s>]", tag);
            Assert.Matches("<div[^>]*id=\"editor-choice\"[^>]*>\\s*</div>", html);
        }
        Assert.Contains("data-pointer-focus=\"take\"", OpeningTag(index, "editor-choice"), StringComparison.Ordinal);
        Assert.True(index.IndexOf("id=\"editor-choice\"", StringComparison.Ordinal) > index.IndexOf("id=\"model-picker\"", StringComparison.Ordinal),
            "#editor-choice steht nicht nach #model-picker");
        var app = Regex.Match(agents, "<div class=\"aw-app\" id=\"app\">(.*)</div>\\s*</body>", RegexOptions.Singleline);
        Assert.True(app.Success, "div.aw-app fehlt");
        Assert.Matches("<div[^>]*id=\"editor-choice\"[^>]*>\\s*</div>\\s*$", app.Groups[1].Value);

        var css = StyleSheets().Single(s => s.Name == "files.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".editor-choice").Groups[2].Value;
        Assert.Contains("position: fixed;", rule, StringComparison.Ordinal);
        Assert.Contains("inset: 0;", rule, StringComparison.Ordinal);
        Assert.Contains("z-index: 40;", rule, StringComparison.Ordinal);
    }

    [Fact]
    public void Dialog_Cockpit_schliessen_in_index()
    {
        // #close-background in index.html als modaler Dialog über der ganzen Seite, startet hidden,
        // Inhalt baut close-background.js; ein Mausklick auf seine Knöpfe setzt den Fokus (data-pointer-focus="take").
        var index = Read("index.html");
        var tag = OpeningTag(index, "close-background");
        Assert.StartsWith("<div", tag, StringComparison.Ordinal);
        Assert.Contains("class=\"close-background\"", tag, StringComparison.Ordinal);
        Assert.Contains("role=\"dialog\"", tag, StringComparison.Ordinal);
        Assert.Contains("aria-modal=\"true\"", tag, StringComparison.Ordinal);
        Assert.Contains("data-pointer-focus=\"take\"", tag, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", tag);
        Assert.Matches("<div[^>]*id=\"close-background\"[^>]*>\\s*</div>", index);
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".close-background").Groups[2].Value;
        Assert.Contains("position: fixed;", rule, StringComparison.Ordinal);
        Assert.Contains("inset: 0;", rule, StringComparison.Ordinal);
    }

    [Fact]
    public void Suchleiste_mit_Lupe_und_Symbolknoepfen_ohne_SVG()
    {
        // Feld mit Lupe (leerer Platz .search-bar__lead), Knöpfe mit leerem Platz statt SVG, Namen und
        // Tooltips mit Taste wie bisher; Karte deckend (Radius 10, --wb-raised, Schatten), Feld 28 px, Knöpfe 28 × 28, Zähler gleich breite Ziffern.
        var html = Read("index.html");
        var bar = Regex.Match(html, "<div class=\"search-bar\" id=\"search-bar\"[^>]*>(.*?)\n          </div>", RegexOptions.Singleline).Groups[1].Value;
        Assert.True(bar.Length > 0, "Block #search-bar in index.html nicht gefunden – Einrückung des schließenden </div> (10 Leerzeichen) geändert?");
        Assert.DoesNotContain("<svg", bar, StringComparison.Ordinal);
        Assert.Matches("<span class=\"search-bar__lead\" aria-hidden=\"true\"></span>\\s*<input class=\"search-bar__input\" id=\"search-input\"", bar);
        var names = new Dictionary<string, (string Name, string Title)>
        {
            ["search-previous"] = ("Vorheriger Treffer", "Zurück (Umschalt+Eingabe)"),
            ["search-next"] = ("Nächster Treffer", "Weiter (Eingabe)"),
            ["search-close"] = ("Suche schließen", "Schließen (Esc)"),
        };
        foreach (var (id, (name, title)) in names)
        {
            var button = Regex.Match(bar, "<button[^>]*id=\"" + id + "\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
            Assert.True(button.Success, id);
            Assert.Contains($"aria-label=\"{name}\"", button.Value, StringComparison.Ordinal);
            Assert.Contains($"title=\"{title}\"", button.Value, StringComparison.Ordinal);
            Assert.Contains("class=\"icon-button\"", button.Value, StringComparison.Ordinal);
            Assert.Matches("^\\s*<span class=\"search-bar__icon\" aria-hidden=\"true\"></span>\\s*$", button.Groups[1].Value);
        }
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var card = RuleOf("#search-bar");
        Assert.Contains("border-radius: 10px;", card, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-raised);", card, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--wb-card-line);", card, StringComparison.Ordinal);
        Assert.Contains("box-shadow: var(--wb-shadow-2);", card, StringComparison.Ordinal);
        Assert.DoesNotContain("backdrop-filter", card, StringComparison.Ordinal);
        Assert.Contains("height: 28px;", RuleOf("#search-bar .search-bar__input"), StringComparison.Ordinal);
        Assert.Contains("tabular-nums", RuleOf("#search-bar .search-bar__count"), StringComparison.Ordinal);
        var icon = RuleOf("#search-bar .icon-button");
        Assert.Contains("width: 28px;", icon, StringComparison.Ordinal);
        Assert.Contains("height: 28px;", icon, StringComparison.Ordinal);
        // Die Suche der Vorschau (.search-bar allgemein) behält ihre Gestalt: die allgemeine Regel bleibt unberührt.
        Assert.Contains("border-radius: var(--wb-radius-card);", RuleOf(".search-bar"), StringComparison.Ordinal);
    }

    [Fact]
    public void Ende_Anzeige_Karte_und_Zustandsfeld()
    {
        // Karte deckend (--wb-raised, Radius 10, Rand --wb-card-line, --wb-shadow-2, kein Glas),
        // höchstens 48em, Innenabstand 8 8 8 14; Zustandsfeld 28 × 28, Radius 8, Grund 14 % und Rand 38 % der Zustandsfarbe über color-mix;
        // beendet --wb-state-ended, Fehler --wb-error; Knöpfe 28 px, „Neu starten“ gefüllt.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var panel = RuleOf(".exit-panel");
        Assert.Contains("background: var(--wb-raised);", panel, StringComparison.Ordinal);
        Assert.Contains("border: 1px solid var(--wb-card-line);", panel, StringComparison.Ordinal);
        Assert.Contains("border-radius: 10px;", panel, StringComparison.Ordinal);
        Assert.Contains("box-shadow: var(--wb-shadow-2);", panel, StringComparison.Ordinal);
        Assert.Contains("48em", panel, StringComparison.Ordinal);
        Assert.Contains("padding: 8px 8px 8px 14px;", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("backdrop-filter", panel, StringComparison.Ordinal);
        var state = RuleOf(".exit-panel__state");
        Assert.Contains("width: 28px;", state, StringComparison.Ordinal);
        Assert.Contains("height: 28px;", state, StringComparison.Ordinal);
        Assert.Contains("border-radius: 8px;", state, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-state-ended);", state, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-error);", RuleOf(".exit-panel[data-level=\"error\"] .exit-panel__state"), StringComparison.Ordinal);
        Assert.Matches(@"color-mix\(in srgb, currentColor 14%, transparent\)", css);
        Assert.Matches(@"color-mix\(in srgb, currentColor 38%, transparent\)", css);
        Assert.Contains("height: 28px;", RuleOf(".exit-panel__actions .button"), StringComparison.Ordinal);
        // die Füllung steht einmal unter :root[data-surface="cockpit"] .button--primary
        // (Hauptaktion_gefuellt_nur_im_Cockpit); hier bleibt nur die Höhe.
        Assert.DoesNotContain(Rule().Matches(css), m => m.Groups[1].Value.Trim() == ".exit-panel__actions .button--primary");
    }

    [Fact]
    public void Dialoge_als_Glaskarte_ueber_dem_Scrim()
    {
        // „Cockpit schließen“ und „Öffnen mit …“ – Grund --wb-scrim, Karte .wb-glass (die Klasse setzt das
        // Modul; Rand, Fläche und Schatten kommen allein von ihr), höchstens 560 px, Radius 12, Innenabstand 20 24, Titel 20/26 in
        // --wb-font-head 600, Satz 14/22, Knöpfe 32 px.
        static string Flat(string selector) => Regex.Replace(selector, "\\s+", " ").Trim();
        static string RuleIn(string css, string selector) => Rule().Matches(css).Single(m => Flat(m.Groups[1].Value) == selector).Groups[2].Value;
        var cockpit = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var files = StyleSheets().Single(s => s.Name == "files.css").Css;
        foreach (var (css, root, panel, title, text, buttons) in new[]
        {
            (cockpit, ".close-background", ".close-background__panel", ".close-background__title", ".close-background__text, .close-background__hint", ".close-background__actions .button"),
            (files, ".editor-choice", ".editor-choice__panel", ".editor-choice__title", ".editor-choice__text", ".editor-choice__actions .button"),
        })
        {
            Assert.Contains("background: var(--wb-scrim);", RuleIn(css, root), StringComparison.Ordinal);
            var card = RuleIn(css, panel);
            Assert.Contains("min(560px, 100%)", card, StringComparison.Ordinal);
            Assert.Contains("border-radius: var(--wb-radius-panel);", card, StringComparison.Ordinal);
            Assert.Contains("padding: var(--wb-space-5) var(--wb-space-6);", card, StringComparison.Ordinal);
            foreach (var own in new[] { "background", "border:", "box-shadow", "backdrop-filter" })
                Assert.DoesNotContain(own, card, StringComparison.Ordinal);
            Assert.Contains("font: 600 var(--wb-fs-dialog)/var(--wb-lh-dialog) var(--wb-font-head);", RuleIn(css, title), StringComparison.Ordinal);
            var sentence = RuleIn(css, text);
            Assert.Contains("font-size: var(--wb-fs-reading);", sentence, StringComparison.Ordinal);
            Assert.Contains("line-height: var(--wb-lh-reading);", sentence, StringComparison.Ordinal);
            Assert.Contains("height: 32px;", RuleIn(css, buttons), StringComparison.Ordinal);
        }
        // gefüllt gilt zentral (Hauptaktion_gefuellt_nur_im_Cockpit), nicht mehr je Dialog.
        Assert.DoesNotContain(Rule().Matches(cockpit), m => Flat(m.Groups[1].Value) == ".close-background__actions .button--primary");
        // Das Glas setzt der Bereich „Grundklassen der Werkbank“ (.wb-glass); die Module tragen die Klasse ein.
        Assert.Contains("wb-glass", File.ReadAllText(Path.Combine(SourceWwwroot(), "js", "close-background.js")), StringComparison.Ordinal);
        Assert.Contains("wb-glass", File.ReadAllText(Path.Combine(SourceWwwroot(), "js", "editor-choice.js")), StringComparison.Ordinal);
    }

    [Fact]
    public void Dialog_Oeffnen_mit_und_Knoepfe_der_Zentrale_bleiben_unveraendert()
    {
        // Die Zentrale lädt cockpit.css mit, hat aber ihren eigenen Dialog „Öffnen mit …“ (central-files.css, ohne
        // files.css). Die neuen Regeln hängen deshalb nur an Klassen des Hauptfensters; .button und .icon-button behalten ihre Maße, der
        // Dialog der Zentrale bleibt ohne Glas, und das Modul trägt die Glaskarte nur auf Seiten mit data-surface="cockpit" ein.
        var cockpit = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        static string RuleOf(string css, string selector) => Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        Assert.DoesNotContain("height: 28px;", RuleOf(cockpit, ".button"), StringComparison.Ordinal);
        Assert.DoesNotContain("height: 32px;", RuleOf(cockpit, ".button"), StringComparison.Ordinal);
        Assert.DoesNotContain("height: 28px;", RuleOf(cockpit, ".icon-button"), StringComparison.Ordinal);
        var central = StyleSheets().Single(s => s.Name == "central-files.css").Css;
        var panel = RuleOf(central, ".editor-choice__panel");
        Assert.Contains("border: 1px solid var(--wb-card-line);", panel, StringComparison.Ordinal);
        Assert.Contains("box-shadow: var(--wb-shadow-3);", panel, StringComparison.Ordinal);
        Assert.Contains("width: min(420px, 100%);", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"css/files.css\"", Read("central.html"), StringComparison.Ordinal);
        Assert.Contains("data-surface=\"cockpit\"", Read("index.html"), StringComparison.Ordinal);
        Assert.Contains("data-surface=\"central\"", Read("central.html"), StringComparison.Ordinal);
        Assert.Contains("surface === 'cockpit'", File.ReadAllText(Path.Combine(SourceWwwroot(), "js", "editor-choice.js")), StringComparison.Ordinal);
    }

    // ---------- Ohne Startseite, Knopf „◈ Zentrale“ ----------

    /// <summary>Quelltext ohne Kommentare (/* … */, &lt;!-- … --&gt;, // bis zum Zeilenende).</summary>
    private static string CodeOf(string source) =>
        Regex.Replace(Regex.Replace(source, @"/\*.*?\*/|<!--.*?-->", "", RegexOptions.Singleline), @"//[^\n]*", "");

    [Fact]
    public void Ohne_Startseite_im_Hauptfenster()
    {
        var root = SourceWwwroot();
        foreach (var gone in new[] { Path.Combine("js", "start-page.js"), Path.Combine("css", "start-page.css") })
            Assert.False(File.Exists(Path.Combine(root, gone)), $"{gone} gibt es noch im Quellbaum");
        var html = CodeOf(File.ReadAllText(Path.Combine(root, "index.html")));
        Assert.DoesNotMatch(@"(?<![\w-])start-", html);   // keine id, keine Klasse, kein css/start-page.css
        Assert.DoesNotContain("data-start", html, StringComparison.Ordinal);
        var main = CodeOf(File.ReadAllText(Path.Combine(root, "js", "main.js")));
        foreach (var banned in new[] { "start-page", "startPage", "createStartPage", "startDropHandlers", "startKeyAction", "setStartMode", "isStartMode" })
            Assert.DoesNotContain(banned, main, StringComparison.Ordinal);
        // Keine Nachricht der Startseite in der Seite oder einem ihrer Module, weder gesendet noch empfangen.
        var startMessage = new Regex(@"['""`]start-(open|pick|forget|recheck|drop|state)['""`]");
        foreach (var file in Directory.GetFiles(Path.Combine(root, "js"), "*.js").Append(Path.Combine(root, "index.html")))
            Assert.False(startMessage.IsMatch(CodeOf(File.ReadAllText(file))), $"{Path.GetFileName(file)} nennt eine Nachricht start-*");
        // auch den Startmodus gibt es in keinem Modul mehr (vorher artifacts-tab.js,
        // artifact-project-prefs.js, artifact-view.js, artifact-view-policy.js: startMode, setStartMode, isStartMode).
        foreach (var file in Directory.GetFiles(Path.Combine(root, "js"), "*.js"))
            Assert.False(Regex.IsMatch(CodeOf(File.ReadAllText(file)), "startmode", RegexOptions.IgnoreCase),
                $"{Path.GetFileName(file)} kennt noch einen Startmodus");
        foreach (var other in new[] { "agents.html", "archive.html", "preview.html", "usage.html", "tasks.html", "central.html", "artifact-window.html" })
            Assert.DoesNotContain("start-page", Read(other), StringComparison.Ordinal);
    }

    [Fact]
    public void Ende_Anzeige_mit_Neu_starten_Schliessen_und_Zentrale()
    {
        // Unter dem Ende-Bild bleiben Zustand bzw. der Satz des ContinueHint („Kein Gespräch zum Fortsetzen.“ in
        // #exit-text, exit-panel.js), „Neu starten“ und „Schließen“; dazu „◈ Zentrale“ (#exit-central) – in dieser Folge, als
        // echte Knöpfe in der Gestalt der Nachbarn (button, „Neu starten“ hervorgehoben). Sichtbar „◈ Zentrale“, für
        // Bildschirmleser „Zentrale“ (◈ aria-hidden, kein aria-label: der Name ist der sichtbare Text).
        var html = Read("index.html");
        var panel = Regex.Match(html, "<div[^>]*id=\"exit-panel\"[^>]*>(.*?)</div>", RegexOptions.Singleline);
        Assert.True(panel.Success, "div#exit-panel fehlt");
        var inner = panel.Groups[1].Value;
        Assert.Matches(@"<span id=""exit-text""></span>", inner);
        var actionsAt = inner.IndexOf("class=\"exit-panel__actions\"", StringComparison.Ordinal);
        Assert.True(actionsAt >= 0, ".exit-panel__actions fehlt");
        var buttons = Regex.Matches(inner[actionsAt..], "<button\\b([^>]*)>(.*?)</button>", RegexOptions.Singleline).ToList();
        Assert.Equal(["exit-restart", "exit-close", "exit-central"],
            buttons.Select(b => Regex.Match(b.Groups[1].Value, "id=\"([^\"]+)\"").Groups[1].Value).ToArray());
        Assert.Equal(3, Regex.Matches(inner, "<button\\b").Count);
        Assert.All(buttons, b => Assert.Contains("type=\"button\"", b.Groups[1].Value, StringComparison.Ordinal));
        Assert.Contains("class=\"button button--primary\"", buttons[0].Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("class=\"button\"", buttons[1].Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("class=\"button\"", buttons[2].Groups[1].Value, StringComparison.Ordinal);
        // vor jedem Wort ein leerer Platz für das Symbol (.exit-panel__icon, aria-hidden),
        // „Zentrale“ ohne Zeichen; das Zustandsfeld (#exit-symbol, .exit-panel__state) ist leer und aria-hidden.
        Assert.Equal(["Neu starten", "Schließen", "Zentrale"], buttons.Select(b => WordsOf(b.Groups[2].Value)).ToArray());
        Assert.All(buttons, b => Assert.Matches("^<span class=\"exit-panel__icon\" aria-hidden=\"true\"></span><span data-t=\"cockpit\\.exit\\.\\w+\">[^<]+</span>$", b.Groups[2].Value.Trim()));
        Assert.DoesNotContain("\u25C8", inner, StringComparison.Ordinal);
        Assert.Matches("<span class=\"exit-panel__state\" id=\"exit-symbol\" aria-hidden=\"true\"></span>", inner);
        Assert.DoesNotContain("aria-label", buttons[2].Groups[1].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Knopf_Zentrale_neben_dem_Agentenfenster()
    {
        // #status-central direkt hinter „⧉ Agentenfenster“
        // und vor „⚙“, gestaltet wie die Nachbarn (button.status-button, Symbol aria-hidden, Text in .status-value) – kein
        // Umschaltknopf, Name für Bildschirmleser „Zentrale“.
        var html = Read("index.html");
        var button = OpeningTag(html, "status-central");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        foreach (var attr in new[] { "type=\"button\"", "class=\"status-button status-button--central\"" })
            Assert.Contains(attr, button, StringComparison.Ordinal);
        foreach (var attr in new[] { "aria-pressed", "aria-label", "hidden", "data-pointer-focus", "data-surface" })
            Assert.DoesNotContain(attr, button, StringComparison.Ordinal);
        var element = Regex.Match(html, "<button[^>]*id=\"status-central\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        Assert.True(element.Success, "button#status-central fehlt");
        var centralInner = Regex.Replace(element.Groups[1].Value, @">\s+<", "><").Trim();
        Assert.Matches("^" + MarkSpan + "<span class=\"status-value\" data-t=\"statusBar.labels.central\">Zentrale</span>$", centralInner);
        Assert.Equal("Zentrale", WordsOf(centralInner));
        var footer = Regex.Match(html, "<footer[^>]*id=\"status-bar\"[^>]*>(.*?)</footer>", RegexOptions.Singleline);
        var buttons = Regex.Matches(footer.Groups[1].Value, "<button\\b[^>]*>").Select(m => m.Value).ToList();
        // #status-frame steht bewusst zwischen „◈ Zentrale“ und „⚙“.
        Assert.Contains("id=\"status-agent-window\"", buttons[^5], StringComparison.Ordinal);
        Assert.Contains("id=\"status-central\"", buttons[^4], StringComparison.Ordinal);
        Assert.Contains("id=\"status-frame\"", buttons[^3], StringComparison.Ordinal);
        Assert.Contains("id=\"status-update\"", buttons[^2], StringComparison.Ordinal);
        Assert.Contains("id=\"status-settings\"", buttons[^1], StringComparison.Ordinal);
        foreach (var other in new[] { "agents.html", "archive.html", "preview.html", "usage.html", "tasks.html", "central.html", "artifact-window.html" })
        {
            Assert.DoesNotContain("status-central", Read(other), StringComparison.Ordinal);
            Assert.DoesNotContain("exit-central", Read(other), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Zentrale_und_Ablegen_in_main_verdrahtet()
    {
        // main.js lässt sich in Jint nicht laden – Prüfung am Quelltext (Muster Aufgaben_in_main_verdrahtet). Beide Knöpfe
        // schicken genau central-open ohne Felder; die übrigen central-* gehören der Zentrale und gehen von hier nie hinaus. Ablegen: genau ein
        // installFileDrop, nur über dem Terminal (terminalDropHandlers, file-drop.js). Kürzel ohne Sonderweg der Startseite.
        var main = Read("js", "main.js");
        Assert.Contains("central: byId('status-central')", main, StringComparison.Ordinal);
        Assert.Contains("central: byId('exit-central')", main, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(main, Regex.Escape("onCentral: () => bridge.send('central-open', {}),")).Count);
        Assert.Equal(2, Regex.Matches(CodeOf(main), @"'central-").Count);
        Assert.Single(Regex.Matches(main, @"installFileDrop\("));
        Assert.Contains("import { installFileDrop, terminalDropHandlers } from './file-drop.js';", main, StringComparison.Ordinal);
        Assert.Contains("installFileDrop(document, terminalDropHandlers({", main, StringComparison.Ordinal);
        Assert.Contains("const action = cockpitKeyAction(ev, inTerminal, { previewActive: views.previewActive, previewFocused });", main,
            StringComparison.Ordinal);
        // „Neu starten“ wie bisher: command restart, dann der Fokus (ohne Startseite dazwischen).
        var at = main.IndexOf("onRestart: trigger => {", StringComparison.Ordinal);
        Assert.True(at >= 0, "onRestart der Ende-Anzeige fehlt in main.js");
        var restart = main[at..main.IndexOf("\n    },", at, StringComparison.Ordinal)];
        var command = restart.IndexOf("bridge.send('command', { name: 'restart' });", StringComparison.Ordinal);
        var focus = restart.IndexOf("focusActiveView(trigger);", StringComparison.Ordinal);
        Assert.True(command >= 0 && focus > command, "onRestart: command restart vor dem Fokus");
    }

    [Fact]
    public void Knopf_Rahmen_in_der_Statusleiste()
    {
        // button.status-button.status-button--frame#status-frame nach „◈ Zentrale“,
        // Aufbau wie die Nachbarn (Zeichen aria-hidden, Wort in .status-value), startet verborgen, kein aria-pressed (ein Befehl),
        // kein Überlagerndes (overlay-watch.js nicht betroffen). main.js schickt frame-release bzw. frame-request (nie central-*)
        // und folgt frame-state. Die Statusleiste ist Container: bis 1440 px zeigen die sechs Knöpfe nur ihr Zeichen, das Wort
        // bleibt für Bildschirmleser (sichtbar versteckt, nicht display: none) und im Tooltip.
        var html = Read("index.html");
        var button = OpeningTag(html, "status-frame");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        foreach (var attr in new[] { "type=\"button\"", "class=\"status-button status-button--frame\"", "hidden" })
            Assert.Contains(attr, button, StringComparison.Ordinal);
        foreach (var attr in new[] { "aria-pressed", "aria-haspopup", "data-pointer-focus" })
            Assert.DoesNotContain(attr, button, StringComparison.Ordinal);
        var element = Regex.Match(html, "<button[^>]*id=\"status-frame\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        Assert.True(element.Success, "button#status-frame fehlt");
        var frameInner = Regex.Replace(element.Groups[1].Value, @">\s+<", "><").Trim();
        Assert.Matches("^" + MarkSpan + "<span class=\"status-value\" data-t=\"statusBar.frame.release.text\">Lösen</span>$", frameInner);
        Assert.Equal("Lösen", WordsOf(frameInner));
        foreach (var other in new[] { "agents.html", "archive.html", "preview.html", "usage.html", "tasks.html", "central.html", "artifact-window.html" })
            Assert.DoesNotContain("status-frame", Read(other), StringComparison.Ordinal);
        var main = Read("js", "main.js");
        foreach (var part in new[] { "frame: byId('status-frame')", "onFrameRelease: () => bridge.send('frame-release', {}),",
                                     "onFrameRequest: () => bridge.send('frame-request', {}),", "bridge.on('frame-state', " })
            Assert.Contains(part, main, StringComparison.Ordinal);
    }

    [Fact]
    public void Staffel_der_Statusleiste_nach_U1()
    {
        var html = Read("index.html");
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        Assert.Matches(@"\.status-bar\s*\{[^}]*container-type:\s*inline-size;", css);
        var hide = Rule().Matches(css).First(m => m.Groups[1].Value.Contains(".status-button--tasks .status-value", StringComparison.Ordinal));
        foreach (var part in new[] { ".status-button--tasks .status-value", ".status-button--archive .status-value",
                                     ".status-button--agent-window .status-value", ".status-button--central .status-value",
                                     ".status-button--frame .status-value" })
            Assert.Contains(part, hide.Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("clip-path: inset(50%);", hide.Groups[2].Value, StringComparison.Ordinal);
        Assert.Contains("position: absolute;", hide.Groups[2].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", hide.Groups[2].Value, StringComparison.Ordinal);
        // Die Regel gilt in jeder Stufe: sie steht auf oberster Ebene, in keiner Container-Abfrage.
        var at = css.IndexOf(".status-button--tasks .status-value", StringComparison.Ordinal);
        var depth = css[..at].Count(ch => ch == '{') - css[..at].Count(ch => ch == '}');
        Assert.Equal(0, depth);

        string Query(int px)
        {
            var q = Regex.Match(css, @"@container\s*\(\s*max-width\s*:\s*" + px + @"px\s*\)\s*\{");
            Assert.True(q.Success, $"@container (max-width: {px}px) fehlt in cockpit.css");
            return Block(css, q.Index + q.Length - 1);
        }
        var b = Query(1469);
        foreach (var part in new[] { "#search-open .button__label", "#sidebar-toggle .button__label", "clip-path: inset(50%);", "position: absolute;" })
            Assert.Contains(part, b, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", b, StringComparison.Ordinal);
        var c = Query(1349);
        foreach (var part in new[] { "#status-hooks[data-state=\"ok\"] .status-value", "clip-path: inset(50%);", "#status-model", "flex: 0 1 auto;",
                                     ".status-button--git" })
            Assert.Contains(part, c, StringComparison.Ordinal);
        Assert.Matches(@"\.status-item--path\[data-state=""ok""\],\s*\.status-item--conpty\[data-state=""ok""\]\s*\{[^}]*display:\s*none;", c);
        var d = Query(723);
        Assert.Matches(@"\.status-button--git \.status-value\s*\{[^}]*max-width:\s*14ch;", d);
        // In Stufe C kappt nichts den Modellnamen starr (er schrumpft über flex wie der Branch, der Effort bleibt sichtbar);
        // die 110 px gelten erst unter 724 px.
        Assert.DoesNotContain("max-width: 110px", c, StringComparison.Ordinal);
        Assert.Matches(@"#status-model \.status-value\s*\{[^}]*max-width:\s*110px;", d);
        // Der Branch kürzt in jeder Stufe nach 34 Zeichen wie der Pfad. Die Regel steht auf
        // oberster Ebene vor den Container-Abfragen, sonst überstimmte sie die 14 Zeichen unter 724 px.
        var cap = Regex.Match(css, @"(?m)^\.status-button--git \.status-value\s*\{[^}]*max-width:\s*34ch;");
        Assert.True(cap.Success, "Regel „Branch höchstens 34 Zeichen“ fehlt in cockpit.css");
        Assert.Equal(0, css[..cap.Index].Count(ch => ch == '{') - css[..cap.Index].Count(ch => ch == '}'));
        Assert.True(cap.Index < Regex.Match(css, @"@container\s*\(").Index, "34 Zeichen müssen vor der ersten Container-Abfrage stehen");
        // Keine Reste der alten Stufen und keine Schrift „Segoe UI Symbol“ mit Kontur mehr.
        Assert.DoesNotContain("max-width: 1440px", css, StringComparison.Ordinal);
        Assert.DoesNotContain("max-width: 1120px", css, StringComparison.Ordinal);
        Assert.DoesNotContain("--font-symbol", css, StringComparison.Ordinal);
        Assert.Contains("<span class=\"button__label\" data-t=\"statusBar.labels.search\">Suchen</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"button__label\" data-t=\"statusBar.labels.sidebar\">Seitenleiste</span>", html, StringComparison.Ordinal);
        Assert.Contains("title=\"Suchen im Terminal\"", OpeningTag(html, "search-open"), StringComparison.Ordinal);
        // „Suche offen“ = gedrückt über aria-expanded und aria-controls auf die Suchleiste.
        Assert.Contains("aria-expanded=\"false\"", OpeningTag(html, "search-open"), StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"search-bar\"", OpeningTag(html, "search-open"), StringComparison.Ordinal);
        Assert.Contains("title=\"Seitenleiste ein- oder ausklappen: Agenten, Dateien, Nachrichten, Artefakte\"", OpeningTag(html, "sidebar-toggle"), StringComparison.Ordinal);
    }

    [Fact]
    public void Statusleiste_in_Gruppen_nach_U1()
    {
        // Zustand links (Hooks, Git, Claude, ConPTY), dann der Abstand, Werkzeuge (Modell, Diktat, Pfeil ‖ Suchen,
        // Agenten) und Fenster (Aufgaben, Archiv, Agentenfenster, Zentrale, Rahmen ‖ Einstellungen). Trenner sind aria-hidden, kein tabindex > 0.
        var html = Read("index.html");
        var footer = Regex.Match(html, "<footer[^>]*id=\"status-bar\"[^>]*>(.*?)</footer>", RegexOptions.Singleline);
        Assert.True(footer.Success, "footer#status-bar fehlt");
        var folge = Regex.Matches(footer.Groups[1].Value,
                @"<(?:button|span)\b[^>]*(?:\bid=""(status-[\w-]+|search-open|sidebar-toggle)""|class=""(status-spacer|status-sep)(?:\s[^""]*)?"")[^>]*>")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
            .ToList();
        Assert.Equal(["status-hooks", "status-git", "status-claude", "status-conpty", "status-spacer", "status-model", "status-voice",
            "status-voice-menu", "status-switch", "status-sep", "search-open", "sidebar-toggle", "status-sep", "status-tasks", "status-archive",
            "status-agent-window", "status-central", "status-frame", "status-update", "status-sep", "status-settings"], folge);
        foreach (Match sep in Regex.Matches(footer.Groups[1].Value, "<span\\b[^>]*class=\"status-sep\"[^>]*>"))
            Assert.Contains("aria-hidden=\"true\"", sep.Value, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"tabindex=""[1-9]", footer.Groups[1].Value);
        // Die Symbole stehen nie im Markup: leere Plätze, die die Module aus ICONS füllen.
        Assert.DoesNotMatch("<span class=\"status-symbol\" aria-hidden=\"true\">[^<]+</span>", footer.Groups[1].Value);
        Assert.DoesNotMatch("<span class=\"button__icon\" aria-hidden=\"true\">[^<]+</span>", footer.Groups[1].Value);
        Assert.DoesNotContain("<svg", footer.Groups[1].Value, StringComparison.Ordinal);
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        string RuleBody(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        Assert.Matches(@"width:\s*1px;[^}]*height:\s*16px;[^}]*background:\s*var\(--wb-line\);", RuleBody(".status-sep"));
        Assert.Contains("border-top: 1px solid var(--wb-panel-line);", RuleBody(".status-bar"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-bg);", RuleBody(".status-bar"), StringComparison.Ordinal);
        Assert.Contains("font-size: var(--wb-fs-body);", RuleBody(".status-bar"), StringComparison.Ordinal);
    }

    [Fact]
    public void Statusleiste_Knoepfe_24px_und_Trenner()
    {
        // Knöpfe der Leiste 24 px (Maß --wb-control-height-bar), durchsichtig, gedrückt mit Strich unten, Fokus als Ring von 2 px; der Wert von
        // Modell und Branch in Cascadia 12, der Pfad gedimmt und nach 34 Zeichen gekürzt.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        string RuleBody(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Split(',').Select(s => s.Trim()).Contains(selector)).Groups[2].Value;
        var button = RuleBody(".status-button");
        Assert.Contains("height: var(--wb-control-height-bar);", button, StringComparison.Ordinal);
        Assert.Contains("background: transparent;", button, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-2);", button, StringComparison.Ordinal);
        Assert.Contains("height: var(--wb-control-height-bar);", RuleBody(".status-bar .button"), StringComparison.Ordinal);
        var pressed = RuleBody(".status-button[aria-pressed=\"true\"]");
        Assert.Contains("background: var(--wb-seg-selected);", pressed, StringComparison.Ordinal);
        Assert.Contains("box-shadow: inset 0 -2px 0 var(--wb-accent);", pressed, StringComparison.Ordinal);
        Assert.Contains(".status-button[aria-expanded=\"true\"]", Rule().Matches(css).First(m => m.Groups[2].Value == pressed).Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-bg-hover);", RuleBody(".status-button:hover"), StringComparison.Ordinal);
        Assert.Contains("outline: var(--focus-ring-width) solid var(--wb-focus);", RuleBody(".status-button:focus-visible"), StringComparison.Ordinal);
        Assert.Contains("font-family: var(--wb-font-mono);", RuleBody("#status-model .status-value"), StringComparison.Ordinal);
        Assert.Contains("font-size: 12px;", RuleBody("#status-model .status-value"), StringComparison.Ordinal);
        var path = RuleBody(".status-item--path .status-value--mono");
        Assert.Contains("max-width: 34ch;", path, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-3);", path, StringComparison.Ordinal);
        // Der Punkt am Symbol von „Aufgaben“: Akzentfarbe, über dem Symbol (nicht daneben).
        var dot = Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == ".status-dot").Groups[2].Value;
        Assert.Contains("color: var(--wb-accent);", dot, StringComparison.Ordinal);
        Assert.Contains("position: absolute;", dot, StringComparison.Ordinal);
    }

    [Fact]
    public void Staffel_und_Fenstergruppe_gewinnen_gegen_die_Grundregel()
    {
        // Die Grundregel .status-button steht später und hat Spezifität (0,1,0); min-width und padding der
        // Fenstergruppe und der Stufe C gewännen nie. Ihre Selektoren tragen deshalb .status-bar davor (0,2,0 gegen 0,1,0; die
        // Knöpfe der Fenstergruppe haben nicht .button, also trifft .status-bar .button sie nicht).
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rules = Rule().Matches(css).Cast<Match>().ToList();
        foreach (var name in new[] { "tasks", "archive", "agent-window", "central", "frame" })
        {
            var sel = $".status-bar .status-button--{name}";
            var m = rules.First(r => r.Groups[1].Value.Split(',').Select(s => s.Trim()).Contains(sel));
            Assert.Contains("padding: 0;", m.Groups[2].Value, StringComparison.Ordinal);
        }
        var git = rules.First(r => r.Groups[1].Value.Split(',').Select(s => s.Trim()).Contains(".status-bar .status-button--git"));
        Assert.Contains("min-width: 48px;", git.Groups[2].Value, StringComparison.Ordinal);
        // Keine Regel mit dem schwachen Selektor setzt noch min-width oder padding (sie verlöre gegen die Grundregel).
        foreach (var r in rules)
        {
            var weak = r.Groups[1].Value.Split(',').Select(s => s.Trim())
                .Any(s => Regex.IsMatch(s, @"^\.status-button--(tasks|archive|agent-window|central|frame|git)$"));
            if (weak) Assert.DoesNotMatch(@"min-width|padding", r.Groups[2].Value);
        }
    }

    [Fact]
    public void Cockpit_dreht_nur_bei_aktivem_Fenster()
    {
        // „läuft“ in der Statusleiste dreht über wb-spin, nur unter :root[data-window="active"]; kein Pulsieren
        // (tile-running-pulse) mehr in cockpit.css; die Grundklassen der Zentrale bleiben unberührt.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var spin = Rule().Matches(css).Single(m => m.Groups[1].Value.Contains("#status-model[data-state=\"running\"]", StringComparison.Ordinal));
        Assert.StartsWith(":root[data-window=\"active\"]", spin.Groups[1].Value.Trim(), StringComparison.Ordinal);
        Assert.Contains("animation: wb-spin 1.6s linear infinite;", spin.Groups[2].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("tile-running-pulse", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".wb-st--running", string.Join("\n", Rule().Matches(css).Where(m => m.Groups[1].Value.Contains("#status", StringComparison.Ordinal)).Select(m => m.Groups[1].Value)),
            StringComparison.Ordinal);
    }

    // ---------- Agentenseite ----------

    [Fact]
    public void Quellbaum_hat_genau_acht_Seiten_und_keine_Workflow_Seite()   // fünf; sechs; sieben; acht
    {
        var root = SourceWwwroot();
        Assert.True(File.Exists(Path.Combine(root, "agents.html")), "agents.html fehlt im Quellbaum");
        foreach (var gone in new[] { "workflow.html", Path.Combine("js", "workflow-main.js"), Path.Combine("js", "workflow-view.js"),
                                     Path.Combine("css", "workflow.css") })
            Assert.False(File.Exists(Path.Combine(root, gone)), $"{gone} gibt es noch im Quellbaum");
        Assert.Equal(["agents.html", "archive.html", "artifact-window.html", "central.html", "index.html", "preview.html", "tasks.html",
                      "usage.html"],
            Directory.GetFiles(root, "*.html").Select(f => Path.GetFileName(f) ?? "").Order(StringComparer.Ordinal).ToArray());
    }

    // ---------- Vorschauseite ----------

    [Fact]
    public void Vorschauseite_CSP_wie_index()
    {
        // Dieselbe Content-Security-Policy wie die Startseite, Zeichen für Zeichen (auch das ganze Meta-Tag).
        static string Tag(string html) =>
            Regex.Match(html, """<meta\s+http-equiv="Content-Security-Policy"\s+content="[^"]*">""", RegexOptions.Singleline).Value;
        var preview = Read("preview.html");
        Assert.Equal(CspOf(Read("index.html")), CspOf(preview));
        Assert.NotEqual("", Tag(preview));
        Assert.Equal(Tag(Read("index.html")), Tag(preview));
    }

    [Fact]
    public void Vorschauseite_lädt_markdown_it_vor_dem_Modul_ohne_xterm_und_Prism()
    {
        // markdown-it als klassisches Skript (window.markdownit, preview-main.js), danach genau ein Modul. Kein xterm.js (kein
        // Terminal: nichts erreicht Claude), kein Prism (die Vorschau färbt nur Text, JSON und XML selbst), keine Stile des
        // Rahmens (css/preview.css gilt nur im srcdoc).
        var html = Read("preview.html");
        var scripts = Regex.Matches(html, @"<script\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(["<script src=\"vendor/markdown-it/markdown-it.umd.min.js\">", "<script type=\"module\" src=\"js/preview-main.js\">"], scripts);
        Assert.DoesNotMatch(@"<script\b[^>]*>\s*[^<\s]", html);
        var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.DoesNotContain("xterm", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("prism", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("css/preview.css", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Vorschauseite_Grundgerüst()
    {
        // Wurzel div.pv-app#app mit der Hinweiszeile, der Ebene der Vorschau (statisch, nicht verborgen) und dem Dialog
        // „Öffnen mit …“ (verborgen, leer, letztes Kind); Stile tokens, cockpit, preview-pane, files, preview-window in dieser
        // Folge; kein color-scheme-Meta, kein data-pointer-focus, keine Ereignisattribute, Titel als Rückfall.
        var html = Read("preview.html");
        Assert.Contains("<html lang=\"de\" data-surface=\"cockpit\">", html, StringComparison.Ordinal);
        Assert.Contains("<title data-t=\"preview.page.title\">Vorschau – Claude Cockpit</title>", html, StringComparison.Ordinal);
        var links = Regex.Matches(html, """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["css/tokens.css", "css/cockpit.css", "css/preview-pane.css", "css/files.css", "css/preview-window.css"], links);
        Assert.Equal("<div class=\"pv-app\" id=\"app\">", OpeningTag(html, "app"));
        Assert.Equal("<div class=\"banner-stack wb-winnotes\" id=\"banners\" aria-live=\"polite\">", OpeningTag(html, "banners"));
        Assert.Equal("<section class=\"preview-layer pv-layer\" id=\"preview-layer\" aria-label=\"Vorschau\" data-t-aria-label=\"preview.page.layerLabel\">", OpeningTag(html, "preview-layer"));
        Assert.Equal("<div class=\"editor-choice\" id=\"editor-choice\" role=\"dialog\" aria-modal=\"true\" hidden>", OpeningTag(html, "editor-choice"));
        var app = Regex.Match(html, "<div class=\"pv-app\" id=\"app\">(.*)</div>\\s*</body>", RegexOptions.Singleline);
        Assert.True(app.Success, "div.pv-app fehlt");
        Assert.Matches("^\\s*<div[^>]*id=\"banners\"[^>]*>\\s*</div>\\s*<section[^>]*id=\"preview-layer\"[^>]*>\\s*</section>\\s*"
            + "<div[^>]*id=\"editor-choice\"[^>]*>\\s*</div>\\s*$", app.Groups[1].Value);
        var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.Single(Regex.Matches(code, "type=\"module\""));
        Assert.DoesNotMatch("""<meta[^>]+name\s*=\s*["']color-scheme["']""", code);
        Assert.DoesNotContain("data-pointer-focus", code, StringComparison.Ordinal);
        var tags = Regex.Matches(code, "<[a-zA-Z][^>]*>");
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.DoesNotMatch(@"\son[a-z]+\s*=", tag.Value));

        // preview-window.css: unsichtbar vor data-theme, die Wurzel füllt das Fenster und schneidet ab (das Dokument rollt nie),
        // die Ebene liegt statisch im Fluss statt als deckende Ebene über einem Terminal; Farben nur über Tokens
        // (Keine_Farbwerte_außerhalb_von_tokens_css).
        var css = StyleSheets().Single(s => s.Name == "preview-window.css").Css;
        Assert.Matches(@"html:not\(\[data-theme\]\)\s+\.pv-app\s*\{\s*visibility:\s*hidden;", css);
        string RuleOf(string selector) => Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var root = RuleOf(".pv-app");
        Assert.Contains("height: 100%;", root, StringComparison.Ordinal);
        Assert.Contains("position: relative;", root, StringComparison.Ordinal);
        Assert.Contains("overflow: clip;", root, StringComparison.Ordinal);
        var layer = RuleOf(".pv-layer");
        Assert.Contains("position: static;", layer, StringComparison.Ordinal);
        Assert.Contains("min-height: 0;", layer, StringComparison.Ordinal);
    }

    [Fact]
    public void Vorschauseite_Fensterkopf_UX_Teil_4()
    {
        // Die Hinweiszeile hat nur unten einen Rand (preview-pane.css); gerundete Ecken ohne Rahmen sähen abgeschnitten aus.
        var note = Rule().Matches(StyleSheets().Single(s => s.Name == "preview-window.css").Css).Single(m => m.Groups[1].Value.Trim() == ".pv-layer .preview__note").Groups[2].Value;
        Assert.DoesNotContain("border-radius", note, StringComparison.Ordinal);
        // Der Kopf des Bausteins ist im Fenster mindestens 48 px hoch, bricht weiter um, darunter das Panel
        // auf dem Terminalgrund; unter 900 px Containerbreite verstecken die Dateiaktionen ihr Wort nur sichtbar (nie display: none).
        var css = StyleSheets().Single(s => s.Name == "preview-window.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).First(m => Regex.Replace(m.Groups[1].Value, "\\s+", " ").Trim() == selector).Groups[2].Value;
        var head = RuleOf(".pv-layer .preview__head");
        Assert.Contains("min-height: var(--wb-winhead-height);", head, StringComparison.Ordinal);
        Assert.Contains("flex-wrap: wrap;", head, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-bg);", head, StringComparison.Ordinal);
        Assert.Contains("container-type: inline-size;", RuleOf(".pv-layer"), StringComparison.Ordinal);
        var body = RuleOf(".pv-layer .preview__body");
        Assert.Contains("background: var(--term-background);", body, StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--wb-radius-panel);", body, StringComparison.Ordinal);
        var container = Regex.Match(css, @"@container \(max-width: 899px\)\s*\{(.*?)\n\}", RegexOptions.Singleline);
        Assert.True(container.Success, "Container-Regel (max-width: 899px) fehlt");
        Assert.Contains(".preview__label", container.Groups[1].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", container.Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("clip: rect(0 0 0 0);", container.Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains(":not(.preview__dock)", container.Groups[1].Value, StringComparison.Ordinal);
        // preview.html lädt central-files.css nicht; ohne eigene Regeln klebten Name und Ordner in einer Zeile
        // aneinander („liesmich.mddocs“). Der Name steht über dem Ordner, beide kürzen mit Ellipse.
        var split = RuleOf(".pv-layer .preview__path--split");
        Assert.Contains("display: flex;", split, StringComparison.Ordinal);
        Assert.Contains("flex-direction: column;", split, StringComparison.Ordinal);
        Assert.Contains("font-family: var(--wb-font-text);", split, StringComparison.Ordinal);
        Assert.Contains("font-weight: 600;", RuleOf(".pv-layer .preview__name"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-3);", RuleOf(".pv-layer .preview__dir"), StringComparison.Ordinal);
        foreach (var selector in new[] { ".pv-layer .preview__name", ".pv-layer .preview__dir" })
            Assert.Contains("text-overflow: ellipsis;", RuleOf(selector), StringComparison.Ordinal);
        // Die Suche im Fenster bleibt unter der Kopfzeile (Höhe über --search-bar-height).
        Assert.Contains("var(--search-bar-height)", RuleOf(".pv-layer .preview__find"), StringComparison.Ordinal);
        // Die Zentrale lädt preview-pane.css: dort steht nichts vom Fensterkopf.
        Assert.DoesNotContain("--wb-winhead-height", StyleSheets().Single(s => s.Name == "preview-pane.css").Css, StringComparison.Ordinal);
    }

    // ---------- Archivseite ----------

    [Fact]
    public void Archive_html_hat_dieselbe_CSP_und_ein_Modul()
    {
        // Wie agents.html: dieselbe Content-Security-Policy wie die Startseite, genau ein Modul js/archive-main.js, keine
        // Inline-Skripte und keine Ereignisattribute, kein color-scheme-Meta, kein xterm.js und kein markdown-it; Stile tokens, cockpit, files, archive in dieser Folge.
        var html = Read("archive.html");
        Assert.Equal(CspOf(Read("index.html")), CspOf(html));
        var scripts = Regex.Matches(html, @"<script\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(["<script type=\"module\" src=\"js/archive-main.js\">"], scripts);
        Assert.DoesNotMatch(@"<script\b[^>]*>\s*[^<\s]", html);
        var tags = Regex.Matches(Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline), "<[a-zA-Z][^>]*>");
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.DoesNotMatch(@"\son[a-z]+\s*=", tag.Value));
        Assert.Contains("<html lang=\"de\" data-surface=\"cockpit\">", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("""<meta[^>]+name\s*=\s*["']color-scheme["']""", html);
        var links = Regex.Matches(html, """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["css/tokens.css", "css/cockpit.css", "css/files.css", "css/archive.css"], links);
        var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.DoesNotContain("xterm", code, StringComparison.Ordinal);
        Assert.DoesNotContain("markdown-it", code, StringComparison.Ordinal);
        Assert.DoesNotContain("data-pointer-focus", code, StringComparison.Ordinal);
        Assert.DoesNotContain("context-menu", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Archivseite_hat_alle_Elemente_der_Seitenlogik()
    {
        var html = Read("archive.html");
        foreach (var id in new[] { "app", "ar-head", "ar-query", "ar-project", "ar-range", "ar-range-custom", "ar-from", "ar-to",
                                   "ar-menu-button", "ar-readonly", "ar-packed", "ar-packed-text", "ar-packed-close", "banners", "ar-left",
                                   "ar-index-hint", "ar-folder-hint", "ar-folder-button", "ar-list-status", "ar-list-scroll", "ar-list",
                                   "ar-more", "ar-standard", "ar-standard-head", "ar-standard-list", "ar-main", "ar-agent", "ar-toolbar",
                                   "ar-filters", "ar-counter", "ar-prev", "ar-next", "ar-back", "ar-empty", "ar-strand", "ar-files",
                                   "ar-foot", "ar-dialogs", "editor-choice" })
            OpeningTag(html, id);
        var query = OpeningTag(html, "ar-query");
        Assert.Contains("type=\"search\"", query, StringComparison.Ordinal);
        Assert.Contains("maxlength=\"200\"", query, StringComparison.Ordinal);
        foreach (var id in new[] { "ar-menu-button", "ar-packed-close", "ar-folder-button", "ar-more", "ar-standard", "ar-prev", "ar-next", "ar-back" })
        {
            var tag = OpeningTag(html, id);
            Assert.StartsWith("<button", tag, StringComparison.Ordinal);
            Assert.Contains("type=\"button\"", tag, StringComparison.Ordinal);
        }
        Assert.Contains("aria-haspopup=\"menu\"", OpeningTag(html, "ar-menu-button"), StringComparison.Ordinal);
        // Der Link im Hinweis sagt, was er tut. vor dem Wort ein leerer Platz für
        // das Symbol „folder“ (archive-page.js setzt es). Hinweis „zu wenig Platz“ mit Platz für das
        // Symbol warn und dem Satz (#ar-folder-text, setzt archive-page.js), Knopf „Ordner wählen …“.
        Assert.Contains("id=\"ar-folder-button\" type=\"button\"><span class=\"ar-link__icon\" id=\"ar-folder-icon\"></span><span data-t=\"archive.page.chooseFolder\">Ordner wählen …</span></button>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"ar-hint__icon\" id=\"ar-folder-warn\"></span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"ar-hint__text\" id=\"ar-folder-text\"></span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Noch kein Ablageort gewählt", html, StringComparison.Ordinal);
        // Filter als Segment mit Radios (aria-checked, rollender tabindex), kein aria-pressed.
        var filters = Regex.Matches(html, """<button class="ar-filter wb-seg__opt" type="button" role="radio" data-filter="(\w+)" aria-checked="(true|false)" tabindex="(0|-1)" data-t="archive\.filters\.\w+">([^<]+)</button>""")
            .Select(m => $"{m.Groups[1].Value}:{m.Groups[2].Value}:{m.Groups[3].Value}:{m.Groups[4].Value}").ToList();
        Assert.Equal(["all:true:0:Alles", "messages:false:-1:Nachrichten", "files:false:-1:Dateien", "tools:false:-1:Werkzeuge", "text:false:-1:Text"], filters);
        // In der Mindestbreite (Mitte ≈ 264 px) bricht das Segment um, statt über die Spalte „Dateien“ zu ragen.
        var segment = Rule().Matches(StyleSheets().Single(s => s.Name == "archive.css").Css).Single(m => m.Groups[1].Value.Trim() == ".ar-filters").Groups[2].Value;
        foreach (var v in new[] { "flex: 0 1 auto;", "flex-wrap: wrap;", "max-width: 100%;", "height: auto;", "min-height: var(--wb-control-height);" })
            Assert.Contains(v, segment, StringComparison.Ordinal);
        var filterGroup = OpeningTag(html, "ar-filters");
        Assert.Contains("role=\"radiogroup\"", filterGroup, StringComparison.Ordinal);
        Assert.Contains("wb-seg", filterGroup, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-pressed", html, StringComparison.Ordinal);
        foreach (var slot in new[] { "ar-prev-icon", "ar-next-icon", "ar-back-icon" })
            Assert.Contains($"id=\"{slot}\"", html, StringComparison.Ordinal);
        foreach (var id in new[] { "ar-readonly", "ar-packed", "ar-index-hint", "ar-folder-hint", "ar-more", "ar-standard", "ar-standard-list", "ar-strand", "editor-choice" })
            Assert.Matches(@"\shidden[\s>]", OpeningTag(html, id));
        Assert.Equal("<div class=\"banner-stack wb-winnotes\" id=\"banners\" aria-live=\"polite\">", OpeningTag(html, "banners"));
    }

    [Fact]
    public void Archivseite_unsichtbar_vor_dem_Farbschema_und_Dokument_rollt_nie()
    {
        // Wie agents.html: ohne data-theme unsichtbar; .ar-app schneidet ab, ohne selbst zu rollen; gerollt wird nur in Liste,
        // Strang und Dateien (scrollWithin), im Strang ohne Scroll-Anchoring (sonst verschöbe Chromium den Sprung).
        var css = StyleSheets().Single(s => s.Name == "archive.css").Css;
        Assert.Matches(@"html:not\(\[data-theme\]\)\s+\.ar-app\s*\{\s*visibility:\s*hidden;", css);
        // Erste Regel des Selektors (im Kontrastmodus steht mark.ar-mark ein zweites Mal).
        string RuleOf(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var app = RuleOf(".ar-app");
        Assert.Contains("position: relative;", app, StringComparison.Ordinal);
        Assert.Contains("overflow: clip;", app, StringComparison.Ordinal);
        var strand = RuleOf(".ar-strand");
        Assert.Contains("overflow: auto;", strand, StringComparison.Ordinal);
        Assert.Contains("overflow-anchor: none;", strand, StringComparison.Ordinal);
        Assert.Contains("overflow: auto;", RuleOf(".ar-list-scroll"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-match);", RuleOf("mark.ar-mark"), StringComparison.Ordinal);
        Assert.Single(ForcedColorBlocks(css));
    }

    [Fact]
    public void Archivseite_Kopf_U5()
    {
        // Kopf der Nebenfenster mit sichtbarem „Archiv“, zwei Auswahlfeldern ohne die Wörter „Projekt:“ und
        // „Zeitraum:“ (Name per aria-label, erste Optionen „Alle Projekte“ / „Gesamter Zeitraum“), „Nur lesen“ als Unterzeile im Kopf,
        // Panel mit drei Spalten, Fuß als Grundklasse; keine Zeichen der Symbolschrift im Markup oder Stylesheet.
        var html = Read("archive.html");
        var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        var head = OpeningTag(html, "ar-head");
        Assert.StartsWith("<header", head, StringComparison.Ordinal);
        Assert.Contains("wb-winhead", head, StringComparison.Ordinal);
        Assert.Contains("<h1 class=\"wb-winhead__title\" data-t=\"archive.page.heading\">Archiv</h1>", code, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"<h1[^>]*visually-hidden", code);
        Assert.Contains("aria-label=\"Projekt\"", OpeningTag(html, "ar-project"), StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Zeitraum\"", OpeningTag(html, "ar-range"), StringComparison.Ordinal);
        Assert.Contains("<option value=\"\" data-t=\"archive.page.allProjects\">Alle Projekte</option>", code, StringComparison.Ordinal);
        Assert.Contains("<option value=\"all\" data-t=\"archive.page.rangeAll\">Gesamter Zeitraum</option>", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Projekt:", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Zeitraum:", code, StringComparison.Ordinal);
        Assert.Contains("<kbd class=\"wb-kbd\" aria-hidden=\"true\" data-t=\"archive.page.searchKey\">Strg+F</kbd>", code, StringComparison.Ordinal);
        Assert.Contains("placeholder=\"Im Archiv suchen\"", OpeningTag(html, "ar-query"), StringComparison.Ordinal);
        // Der Satz „Nur lesen“ ist die Unterzeile des Kopfs (gleiche Id, role=status, voller Text im title).
        var readonlyTag = OpeningTag(html, "ar-readonly");
        Assert.Contains("wb-winhead__sub", readonlyTag, StringComparison.Ordinal);
        Assert.Contains("role=\"status\"", readonlyTag, StringComparison.Ordinal);
        Assert.Contains("title=\"Nur lesen – Packen und Verschieben gehen im Fenster „Archiv“ eines Cockpits.\"", readonlyTag, StringComparison.Ordinal);
        Assert.InRange(code.IndexOf("id=\"ar-readonly\"", StringComparison.Ordinal), code.IndexOf("<header", StringComparison.Ordinal), code.IndexOf("</header>", StringComparison.Ordinal));
        Assert.Contains("<div class=\"ar-body wb-winpanel\">", code, StringComparison.Ordinal);
        Assert.Contains("wb-winfoot", OpeningTag(html, "ar-foot"), StringComparison.Ordinal);
        Assert.DoesNotMatch("[\uE000-\uF8FF]", html);

        var css = StyleSheets().Single(s => s.Name == "archive.css").Css;
        Assert.DoesNotMatch("[\uE000-\uF8FF]", css);
        string RuleOf(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        Assert.Contains("appearance: none;", RuleOf(".ar-select__control"), StringComparison.Ordinal);
        var headRule = RuleOf(".ar-head");
        Assert.Contains("flex-wrap: wrap;", headRule, StringComparison.Ordinal);
        Assert.Contains("min-height: var(--wb-winhead-height);", headRule, StringComparison.Ordinal);
        Assert.Contains("grid-template-columns: minmax(240px, 300px) minmax(0, 1fr) minmax(180px, 230px);", RuleOf(".ar-body"), StringComparison.Ordinal);
        // unter 900 px feste Seitenspalten, sonst wüchsen sie vor der Mitte auf 300/230 (bei 720 px blieben ihr ≈ 154 px).
        Assert.Matches(@"@media \(max-width: 900px\) \{\s*\.ar-body \{\s*grid-template-columns: 240px minmax\(0, 1fr\) 180px;", Regex.Replace(StyleSheets().Single(s => s.Name == "archive.css").Css, @"
", ""));
        Assert.Contains("background: var(--wb-selected);", RuleOf(".ar-row[data-selected=\"true\"] > .ar-row__button"), StringComparison.Ordinal);
        var strip = RuleOf(".ar-row[data-selected=\"true\"] > .ar-row__button::before");
        Assert.Contains("width: 3px;", strip, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-accent);", strip, StringComparison.Ordinal);
    }

    [Fact]
    public void Archivseite_Strang_Filter_und_Zustaende_UX_Teil_4()
    {
        // Zeilen des Strangs wie die Zeilen links (Radius 6, überfahren --wb-panel-hover, gewählt
        // --wb-selected mit Strich 3 px), Fehler --wb-error, abgelehnt --wb-warn, Treffer --wb-match; Zustände mit Symbol und Wort.
        var css = StyleSheets().Single(s => s.Name == "archive.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        Assert.Contains("border-radius: var(--wb-radius-control);", RuleOf(".ar-item"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-panel-hover);", RuleOf(".ar-item__head:hover"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-selected);", RuleOf(".ar-item[data-selected=\"true\"]"), StringComparison.Ordinal);
        var strip = RuleOf(".ar-item[data-selected=\"true\"]::before");
        Assert.Contains("width: 3px;", strip, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-accent);", strip, StringComparison.Ordinal);
        // Symbol, Wort und Kopf zeigen den Zustand in derselben Farbe; „gewählt“ bleibt unter der Maus sichtbar.
        Assert.Contains("color: var(--wb-error);", RuleOf(".ar-item--error :is(.ar-item__symbol, .ar-item__kind, .ar-item__label)"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-warn);", RuleOf(".ar-item--rejected :is(.ar-item__symbol, .ar-item__kind, .ar-item__label)"), StringComparison.Ordinal);
        Assert.Contains("background: transparent;", RuleOf(".ar-item[data-selected=\"true\"] > .ar-item__head:hover"), StringComparison.Ordinal);
        // Zustände des Agenten aus der Werkbank-Gruppe; kein alter Zustandsname mehr.
        Assert.Contains("color: var(--wb-state-done);", RuleOf(".ar-state--done"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-state-ended);", RuleOf(".ar-state--stopped"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-state-idle);", RuleOf(".ar-state--unknown"), StringComparison.Ordinal);
        Assert.DoesNotContain("var(--state-", css, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-match);", RuleOf(".ar-item__hit"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-error);", RuleOf(".ar-state--error"), StringComparison.Ordinal);
        Assert.Contains("min-width: 28px;", RuleOf(".ar-step"), StringComparison.Ordinal);
        Assert.Contains("height: 28px;", RuleOf(".ar-step"), StringComparison.Ordinal);
        Assert.DoesNotContain("[aria-pressed", css, StringComparison.Ordinal);
        // Knöpfe erben keine Schrift; .wb-seg__opt setzt weder Schrift noch Mauszeiger (wie .aw-view in agent-window.css).
        Assert.Contains("font: inherit;", RuleOf(".ar-filter"), StringComparison.Ordinal);
        Assert.Contains("cursor: pointer;", RuleOf(".ar-filter"), StringComparison.Ordinal);
        Assert.Contains("font-weight: 600;", RuleOf(".ar-filter[aria-checked=\"true\"]"), StringComparison.Ordinal);
        Assert.Contains("outline-offset: -2px;", RuleOf(".ar-filter:focus-visible"), StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenseite_mit_Hinweiszeile_über_den_Spalten()
    {
        // Hinweise an diese Seite (z. B. „Pfad gesperrt …“
        // auf open-file oder show-in-main) zeigt eine eigene Hinweiszeile zwischen Kopf und den beiden Spalten, im Fluss.
        var html = Read("agents.html");
        Assert.Equal("<div class=\"banner-stack\" id=\"banners\" aria-live=\"polite\">", OpeningTag(html, "banners"));
        var head = html.IndexOf("</header>", StringComparison.Ordinal);
        var banners = html.IndexOf("id=\"banners\"", StringComparison.Ordinal);
        var body = html.IndexOf("class=\"aw-body\"", StringComparison.Ordinal);
        Assert.True(head >= 0 && banners > head && body > banners, "#banners steht nicht zwischen Kopf und .aw-body");
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".aw-app > .banner-stack").Groups[2].Value;
        Assert.Contains("flex: none;", rule, StringComparison.Ordinal);
        // Zeile auf der Werkbank, ohne Linie darunter, Innenabstand 0 10 8.
        Assert.Contains("padding: 0 10px 8px;", rule, StringComparison.Ordinal);
    }

    /// <summary>Erste Regel mit genau diesem Selektor (Leerraum vereinheitlicht) in <c>agent-window.css</c>; die Blöcke für den Kontrastmodus stehen am Ende.</summary>
    private static string AgentWindowRule(string selector)
    {
        static string Flat(string s) => Regex.Replace(s, "\\s+", " ").Trim();
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        return Rule().Matches(css).First(m => Flat(m.Groups[1].Value) == selector).Groups[2].Value;
    }

    [Fact]
    public void Agentenfenster_Symbole_Hinweis_und_Tasten_nach_dem_UX_Review()
    {
        // Symbole sitzen auf der Höhe des Texts (align-self in Zeilen mit Grundlinie, sonst
        // 2–3 px zu hoch), Tasten-Chips auch hell mit sichtbarem Rand, langer Pfad im Freigabe-Hinweis bricht um (nur im Agentenfenster).
        Assert.Contains("align-items: baseline;", AgentWindowRule(".aw-frame__toggle, .aw-run-line"), StringComparison.Ordinal);
        Assert.Contains("align-content: center;", AgentWindowRule(".aw-frame__toggle, .aw-run-line"), StringComparison.Ordinal);
        // Die Laufzeile bricht nicht um (nowrap): align-content wirkt dort nicht, darum align-items.
        Assert.Contains("align-items: center;", AgentWindowRule(".aw-run-line"), StringComparison.Ordinal);
        Assert.Contains("align-self: center;", AgentWindowRule(".aw-frame__arrow, .aw-run-line__arrow"), StringComparison.Ordinal);
        Assert.Contains("align-self: center;", AgentWindowRule(".aw-frame__symbol"), StringComparison.Ordinal);
        Assert.Contains("align-self: center;", AgentWindowRule(".aw-run__state .state-symbol, .aw-run-line .state-symbol, .aw-row__state .state-symbol"), StringComparison.Ordinal);
        Assert.Contains("align-items: baseline;", AgentWindowRule(".aw-row__state"), StringComparison.Ordinal);
        // Die Zustandszelle gibt die Grundlinie ihres Worts an die Zeile weiter; die Regel „mittig“ gilt nur noch Kurzblick und Hintergrund.
        Assert.Contains("align-items: center;", AgentWindowRule(".aw-peek__head, .aw-bg__head"), StringComparison.Ordinal);
        var history = AgentWindowRule(".history-row__symbol");
        foreach (var v in new[] { "align-self: flex-start;", "height: 1lh;", "width: 16px;", "flex: none;" })
            Assert.Contains(v, history, StringComparison.Ordinal);
        Assert.Contains("align-items: baseline;", AgentWindowRule(".history-row"), StringComparison.Ordinal);
        Assert.Contains("border-color: var(--wb-control-line);", AgentWindowRule(".aw-keys .wb-kbd"), StringComparison.Ordinal);
        // Der Umbruch des Freigabe-Hinweises gilt für Schublade und Agentenfenster (agents.css).
        var sheets = StyleSheets();
        Assert.DoesNotContain(".detail__notice", Regex.Replace(sheets.Single(s => s.Name == "agent-window.css").Css, @"/\*.*?\*/", "", RegexOptions.Singleline), StringComparison.Ordinal);
        var agents = sheets.Single(s => s.Name == "agents.css").Css;
        var notice = Rule().Matches(agents).Single(m => m.Groups[1].Value.Trim() == ".detail__notice > :not(.detail__notice-symbol)").Groups[2].Value;
        foreach (var v in new[] { "min-width: 0;", "overflow-wrap: anywhere;" })
            Assert.Contains(v, notice, StringComparison.Ordinal);
        // Farbe eines Ereignisses ohne Zustand (Verlauf, run-started).
        var stateEvent = Rule().Matches(agents).Single(m => m.Groups[1].Value.Trim() == ".state-event").Groups[2].Value;
        Assert.Contains("color: var(--wb-text-2);", stateEvent, StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenfenster_Einklapp_Zeilen_kürzen_lange_Namen()
    {
        // Auch „‹n› fertig“ zeigt Namen; ohne max-width wird der Knopf so breit wie der
        // nowrap-Text (fit-content, min-content) und läuft über den Rahmen. Die Klammer gilt deshalb für beide Zeilen, „untätig“
        // trägt nur noch die Farbe.
        var more = AgentWindowRule(".aw-more");
        foreach (var v in new[] { "min-width: 0;", "max-width: 100%;" })
            Assert.Contains(v, more, StringComparison.Ordinal);
        var word = AgentWindowRule(".aw-more .tile-more__text");
        foreach (var v in new[] { "flex: none;", "white-space: nowrap;" })
            Assert.Contains(v, word, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-state-idle);", AgentWindowRule(".aw-more--idle"), StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenfenster_Rahmen_als_Panels()
    {
        // Rahmen, Detail und die Spalten der Zeitleisten sind Panels auf der Werkbank; GRID_INSET = 30
        // (8 Innenabstand links von .aw-left, 2 × (1 + 10) Rand und Innenabstand) passt zu .aw-frames (+ 22 px). rechts ist der reservierte Platz des schmalen Rollbalkens der Abstand zum Detail; in den Zeitleisten rollt
        // .aw-left nicht, dort ist nichts reserviert, und die innere Liste hat oben und unten 4 px.
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        Assert.Contains("background: var(--wb-bg);", AgentWindowRule(".aw-app"), StringComparison.Ordinal);
        var banners = AgentWindowRule(".aw-app > .banner-stack");
        foreach (var v in new[] { "padding: 0 10px 8px;", "border-bottom: 0;", "background: var(--wb-bg);" })
            Assert.Contains(v, banners, StringComparison.Ordinal);
        var body = AgentWindowRule(".aw-body");
        Assert.Contains("padding: 0 10px 10px 2px;", body, StringComparison.Ordinal);
        Assert.Contains("column-gap: 0;", body, StringComparison.Ordinal);
        Assert.Contains("grid-template-columns: minmax(0, 3fr) minmax(0, 2fr);", body, StringComparison.Ordinal);
        var left = AgentWindowRule(".aw-left");
        foreach (var v in new[] { "padding: 8px 0 8px 8px;", "scrollbar-width: thin;", "scrollbar-gutter: stable;" })
            Assert.Contains(v, left, StringComparison.Ordinal);
        Assert.DoesNotContain("border-right", left, StringComparison.Ordinal);
        Assert.DoesNotContain("background", left, StringComparison.Ordinal);
        var detail = AgentWindowRule(".aw-detail");
        foreach (var v in new[] { "margin-top: 8px;", "background: var(--wb-panel);", "border: 1px solid var(--wb-panel-line);",
                     "border-radius: var(--wb-radius-panel);", "overflow: hidden;", "min-height: 0;" })
            Assert.Contains(v, detail, StringComparison.Ordinal);
        var frame = AgentWindowRule(".aw-frame");
        foreach (var v in new[] { "gap: 6px;", "padding: 8px 10px 10px;", "border: 1px solid var(--wb-panel-line);",
                     "border-radius: var(--wb-radius-panel);", "background: var(--wb-panel);" })
            Assert.Contains(v, frame, StringComparison.Ordinal);
        var earlier = AgentWindowRule(".aw-frame--earlier");
        foreach (var v in new[] { "padding: 0;", "border: 0;", "border-top: 1px solid var(--wb-line);", "border-radius: 0;", "background: transparent;" })
            Assert.Contains(v, earlier, StringComparison.Ordinal);
        Assert.Contains("min-width: calc(var(--tile-min-w, 340px) + 22px);", AgentWindowRule(".aw-frames, .aw-frames-inner"), StringComparison.Ordinal);
        var head = AgentWindowRule(".aw-frame__toggle, .aw-run-line");
        Assert.Contains("min-height: 28px;", head, StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--wb-radius-control);", head, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-panel-hover);", AgentWindowRule(".aw-frame__toggle:hover, .aw-run-line:hover"), StringComparison.Ordinal);
        var title = AgentWindowRule(".aw-frame__title");
        Assert.Contains("font-family: var(--wb-font-head);", title, StringComparison.Ordinal);
        Assert.Contains("font-size: var(--wb-fs-label);", title, StringComparison.Ordinal);
        Assert.Contains("line-height: var(--wb-lh-label);", title, StringComparison.Ordinal);
        Assert.Contains("font-weight: 600;", title, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text);", title, StringComparison.Ordinal);
        var counts = AgentWindowRule(".aw-frame__counts");
        Assert.Contains("color: var(--wb-text-3);", counts, StringComparison.Ordinal);
        Assert.Contains("font-size: var(--wb-fs-caption);", counts, StringComparison.Ordinal);
        // Gates
        Assert.Contains("background: var(--wb-panel-hover);", AgentWindowRule(".gate__toggle:hover"), StringComparison.Ordinal);
        var number = AgentWindowRule(".gate__number");
        Assert.Contains("border: 1px solid var(--wb-card-line);", number, StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--wb-radius-chip);", number, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-2);", number, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-3);", AgentWindowRule(".gate--pending, .gate[data-state=\"pending\"] .gate__toggle"), StringComparison.Ordinal);
        // Zeitleisten: die linke Spalte ist ein Panel; ihr Rand links und rechts gleicht den fehlenden Innenabstand aus.
        var timeline = AgentWindowRule(".aw-app[data-view=\"messages\"] .aw-left, .aw-app[data-view=\"history\"] .aw-left");
        foreach (var v in new[] { "margin: 8px 8px 0;", "background: var(--wb-panel);", "border: 1px solid var(--wb-panel-line);",
                     "border-radius: var(--wb-radius-panel);", "overflow: hidden;", "padding: 0;", "scrollbar-gutter: auto;" })
            Assert.Contains(v, timeline, StringComparison.Ordinal);
        Assert.Contains("padding: 4px 0;", AgentWindowRule(".history-list"), StringComparison.Ordinal);
        Assert.Contains("border-bottom: 1px solid var(--wb-line);", AgentWindowRule(".history-item"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-panel-hover);", AgentWindowRule(".history-row:hover"), StringComparison.Ordinal);
        var time = AgentWindowRule(".history-row__time");
        Assert.Contains("color: var(--wb-text-3);", time, StringComparison.Ordinal);
        Assert.Contains("font-variant-numeric: tabular-nums;", time, StringComparison.Ordinal);
        // GRID_INSET und CSS gehören zusammen.
        Assert.Contains("const GRID_INSET = 30;", File.ReadAllText(Path.Combine(SourceWwwroot(), "js", "agent-window-view.js")), StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenfenster_Liste_wie_Tabellenzeilen()
    {
        // Zeilen 32 px, überfahren --wb-panel-hover, gewählt --wb-selected mit Strich 3 px in --wb-accent.
        Assert.Contains("border-bottom: 1px solid var(--wb-line);", AgentWindowRule(".aw-row"), StringComparison.Ordinal);
        var main = AgentWindowRule(".aw-row__main");
        foreach (var v in new[] { "position: relative;", "min-height: var(--wb-row-height);", "border-radius: var(--wb-radius-control);" })
            Assert.Contains(v, main, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-panel-hover);", AgentWindowRule(".aw-row__main:hover"), StringComparison.Ordinal);
        var selected = AgentWindowRule(".aw-row[data-selected=\"true\"] .aw-row__main");
        Assert.Contains("background: var(--wb-selected);", selected, StringComparison.Ordinal);
        Assert.DoesNotContain("box-shadow", selected, StringComparison.Ordinal);
        var stripe = AgentWindowRule(".aw-row[data-selected=\"true\"] .aw-row__main::before");
        foreach (var v in new[] { "position: absolute;", "top: 6px;", "bottom: 6px;", "left: 0;", "width: 3px;", "border-radius: 2px;",
                     "background: var(--wb-accent);", "content: \"\";" })
            Assert.Contains(v, stripe, StringComparison.Ordinal);
        Assert.Contains("left: 5px;", AgentWindowRule(".aw-row--teammate[data-selected=\"true\"] .aw-row__main::before"), StringComparison.Ordinal);
        var focus = AgentWindowRule(".aw-frame__toggle:focus-visible, .aw-run-line:focus-visible, .gate__toggle:focus-visible, .aw-row__main:focus-visible, .aw-overlay:focus-visible");
        Assert.Contains("outline: 2px solid var(--wb-focus);", focus, StringComparison.Ordinal);
        // Die Spalten der Liste bleiben.
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        Assert.Contains("@container aw-left (max-width: 999px)", css, StringComparison.Ordinal);
        Assert.Contains("@container aw-left (max-width: 719px)", css, StringComparison.Ordinal);
        Assert.Contains("@container aw-left (max-width: 519px)", css, StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenfenster_Hintergrund_wie_Kacheln()
    {
        var session = AgentWindowRule(".aw-bg__session");
        foreach (var v in new[] { "padding: calc((var(--tile-chrome) - var(--tile-gap)) / 2 - 1px) 10px;", "border: 1px solid var(--wb-card-line);",
                     "border-radius: var(--wb-radius-tile);", "background: var(--wb-card);" })
            Assert.Contains(v, session, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--wb-state-waiting);", AgentWindowRule(".aw-bg__session[data-state=\"waiting\"]"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-3);", AgentWindowRule(".aw-bg__meta, .aw-bg__hint"), StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenfenster_Kontrastmodus()
    {
        // Panels und Einträge Canvas + 1 px CanvasText ohne Schatten, gewählte Zeile Umriss 2 px Highlight.
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        var block = Assert.Single(ForcedColorBlocks(css));
        foreach (var selector in new[] { ".aw-frame:not(.aw-frame--earlier)", ".aw-detail", ".aw-bg__session",
                     ".aw-app[data-view=\"messages\"] .aw-left", ".aw-app[data-view=\"history\"] .aw-left" })
            Assert.Contains(selector, block, StringComparison.Ordinal);
        Assert.Matches(@"background:\s*Canvas;\s*border:\s*1px solid CanvasText;\s*box-shadow:\s*none;", block);
        Assert.Matches(@"\.aw-row\[data-selected=""true""\]\s+\.aw-row__main\s*\{[^}]*outline:\s*2px solid Highlight;[^}]*outline-offset:\s*-2px;", block);
        Assert.Matches(@"\.aw-row\[data-selected=""true""\]\s+\.aw-row__main::before\s*\{[^}]*background:\s*Highlight;", block);
    }

    [Fact]
    public void Agentenseite_mit_derselben_CSP_wie_die_Startseite()
    {
        Assert.Equal(CspOf(Read("index.html")), CspOf(Read("agents.html")));
    }

    [Fact]
    public void Agentenseite_lädt_genau_agents_main_und_die_Stile_in_Folge()
    {
        var html = Read("agents.html");
        var links = Regex.Matches(html, """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["css/tokens.css", "css/cockpit.css", "css/agents.css", "css/messages.css", "css/markdown-detail.css",
            "css/files.css", "css/agent-window.css", "css/guide.css"], links);
        var scripts = Regex.Matches(html, @"<script\b[^>]*>").Select(m => m.Value).ToList();
        Assert.All(scripts, tag => Assert.Contains("src=", tag, StringComparison.Ordinal));
        Assert.Equal(["<script src=\"vendor/markdown-it/markdown-it.umd.min.js\">", .. PrismScripts.Select(src => $"<script src=\"{src}\">"),
            "<script type=\"module\" src=\"js/agents-main.js\">"], scripts);
        var tags = Regex.Matches(Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline), "<[a-zA-Z][^>]*>");
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.DoesNotMatch(@"\son[a-z]+\s*=", tag.Value));
        Assert.Contains("<html lang=\"de\" data-surface=\"cockpit\">", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("""<meta[^>]+name\s*=\s*["']color-scheme["']""", html);
        Assert.DoesNotContain("css/preview", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenseite_ohne_xterm_und_ohne_Vorschau()
    {
        var html = Read("agents.html");
        Assert.DoesNotContain("vendor/xterm", html, StringComparison.Ordinal);
        Assert.DoesNotContain("xterm", Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline), StringComparison.Ordinal);
        Assert.DoesNotContain("css/preview", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenseite_mit_Kopf_Spalten_und_Dialogen()
    {
        var html = Read("agents.html");
        Assert.StartsWith("<div class=\"aw-app\"", OpeningTag(html, "app"), StringComparison.Ordinal);
        Assert.Matches("<h1[^>]*id=\"aw-title\"[^>]*>Agenten</h1>", html);
        var git = OpeningTag(html, "aw-git");
        Assert.StartsWith("<span", git, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", git);
        Assert.Contains("role=\"status\"", OpeningTag(html, "aw-counts"), StringComparison.Ordinal);
        Assert.Contains("role=\"tablist\"", OpeningTag(html, "aw-views"), StringComparison.Ordinal);
        // Kopf mit Symbol, Titel, Unterzeile (Ordner, Trenner, git), Zähler, Ansichten als Segment.
        var head = Regex.Match(html, "<header[^>]*id=\"aw-head\"[^>]*>(.*?)</header>", RegexOptions.Singleline).Groups[1].Value;
        var at = new[] { "aw-head-icon", "aw-title", "aw-sub", "aw-folder", "aw-sub-sep", "aw-git", "aw-counts", "aw-views" }
            .Select(id => head.IndexOf("id=\"" + id + "\"", StringComparison.Ordinal)).ToArray();
        Assert.All(at, i => Assert.True(i >= 0, "ein Kind des Kopfs fehlt"));
        Assert.Equal(at.OrderBy(i => i), at);
        var icon = OpeningTag(html, "aw-head-icon");
        Assert.StartsWith("<span", icon, StringComparison.Ordinal);
        Assert.Contains("class=\"aw-head__icon\"", icon, StringComparison.Ordinal);
        Assert.Contains("aria-hidden=\"true\"", icon, StringComparison.Ordinal);
        Assert.Matches("id=\"aw-head-icon\"[^>]*></span>", html);
        var sub = OpeningTag(html, "aw-sub");
        Assert.StartsWith("<p", sub, StringComparison.Ordinal);
        Assert.Contains("class=\"aw-head__sub\"", sub, StringComparison.Ordinal);
        var folder = OpeningTag(html, "aw-folder");
        Assert.Contains("class=\"aw-head__folder\"", folder, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", folder);
        var sep = OpeningTag(html, "aw-sub-sep");
        Assert.Contains("class=\"aw-head__sep\"", sep, StringComparison.Ordinal);
        Assert.Contains("aria-hidden=\"true\"", sep, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", sep);
        Assert.Contains("class=\"aw-views wb-seg\"", OpeningTag(html, "aw-views"), StringComparison.Ordinal);
        Assert.Equal(4, Regex.Matches(html, "class=\"aw-view wb-seg__opt\"").Count);
        foreach (var (id, label, selected) in new[] { ("aw-view-tiles", "Kacheln", true), ("aw-view-list", "Liste", false), ("aw-view-messages", "Nachrichten", false), ("aw-view-history", "Verlauf", false) })
        {
            var tab = OpeningTag(html, id);
            Assert.StartsWith("<button", tab, StringComparison.Ordinal);
            Assert.Contains("type=\"button\"", tab, StringComparison.Ordinal);
            Assert.Contains("role=\"tab\"", tab, StringComparison.Ordinal);
            Assert.Contains($"aria-selected=\"{(selected ? "true" : "false")}\"", tab, StringComparison.Ordinal);
            Assert.Contains($"tabindex=\"{(selected ? "0" : "-1")}\"", tab, StringComparison.Ordinal);
            Assert.Matches($"id=\"{id}\"[^>]*>{label}</button>", html);
        }
        Assert.Equal("<div class=\"banner-stack\" id=\"banners\" aria-live=\"polite\">", OpeningTag(html, "banners"));
        var left = Regex.Match(html, "<div[^>]*id=\"aw-left\"[^>]*>(.*?)</div>\\s*<section", RegexOptions.Singleline);
        Assert.True(left.Success, "#aw-left fehlt oder steht nicht vor der Detailansicht");
        var inner = left.Groups[1].Value;
        var empty = inner.IndexOf("id=\"aw-empty\"", StringComparison.Ordinal);
        var frames = inner.IndexOf("id=\"aw-frames\"", StringComparison.Ordinal);
        var messages = inner.IndexOf("id=\"aw-messages\"", StringComparison.Ordinal);
        var history = inner.IndexOf("id=\"aw-history\"", StringComparison.Ordinal);
        Assert.True(empty >= 0 && frames > empty && messages > frames && history > messages,
            "#aw-empty, #aw-frames, #aw-messages, #aw-history in dieser Folge in #aw-left");
        Assert.Matches(@"\shidden[\s>]", OpeningTag(html, "aw-empty"));
        Assert.Matches("id=\"aw-empty\"[^>]*>Noch keine Agenten in dieser Sitzung. Neue Agenten erscheinen hier, sobald sie starten.</p>", html);
        Assert.Contains("role=\"list\"", OpeningTag(html, "aw-frames"), StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", OpeningTag(html, "aw-messages"));
        // Ansicht „Verlauf“ als vierter Reiter, ihr Bereich verborgen nach #aw-messages.
        Assert.Contains("aria-controls=\"aw-history\"", OpeningTag(html, "aw-view-history"), StringComparison.Ordinal);
        Assert.Equal("<div class=\"aw-history\" id=\"aw-history\" hidden>", OpeningTag(html, "aw-history"));
        var detail = OpeningTag(html, "aw-detail");
        Assert.StartsWith("<section", detail, StringComparison.Ordinal);
        Assert.Contains("class=\"agent-detail aw-detail\"", detail, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Detailansicht\"", detail, StringComparison.Ordinal);
        Assert.Matches("<section[^>]*id=\"aw-detail\"[^>]*>\\s*</section>", html);
        Assert.StartsWith("<p", OpeningTag(html, "aw-keys"), StringComparison.Ordinal);
        foreach (var id in new[] { "aw-help", "aw-peek" })
        {
            var tag = OpeningTag(html, id);
            Assert.Contains("role=\"dialog\"", tag, StringComparison.Ordinal);
            Assert.Matches(@"\shidden[\s>]", tag);
            Assert.Contains("wb-glass", tag, StringComparison.Ordinal);
        }
        var choice = OpeningTag(html, "editor-choice");
        Assert.Contains("role=\"dialog\"", choice, StringComparison.Ordinal);
        Assert.Contains("aria-modal=\"true\"", choice, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", choice);
        var app = Regex.Match(html, "<div class=\"aw-app\" id=\"app\">(.*)</div>\\s*</body>", RegexOptions.Singleline);
        Assert.True(app.Success, "div.aw-app fehlt");
        Assert.Matches("<div[^>]*id=\"editor-choice\"[^>]*>\\s*</div>\\s*$", app.Groups[1].Value);
        var markup = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.DoesNotContain("data-pointer-focus", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("context-menu", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"file-menu\"", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"session-tasks\"", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenfenster_Dialoge_als_Glas_und_Fuss()
    {
        // Kurzblick und Hilfe als Glas (Rand, Grund, Schatten trägt .wb-glass), Fuß 32 px mit Tasten-Chips.
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var overlay = RuleOf(".aw-overlay");
        Assert.Contains("border-radius: var(--wb-radius-panel);", overlay, StringComparison.Ordinal);
        Assert.Contains("z-index: 30;", overlay, StringComparison.Ordinal);
        foreach (var p in new[] { "background", "border:", "box-shadow" })
            Assert.DoesNotContain(p, overlay, StringComparison.Ordinal);
        Assert.Contains("padding: 20px 24px;", RuleOf(".aw-help"), StringComparison.Ordinal);
        var title = RuleOf(".aw-help__title");
        foreach (var d in new[] { "var(--wb-font-head)", "var(--wb-fs-dialog)", "var(--wb-lh-dialog)", "600" })
            Assert.Contains(d, title, StringComparison.Ordinal);
        Assert.Contains("padding: 12px 16px;", RuleOf(".aw-peek"), StringComparison.Ordinal);
        var keys = RuleOf(".aw-keys");
        foreach (var d in new[] { "display: flex;", "align-items: center;", "gap: 12px;", "height: 32px;", "box-sizing: border-box;",
                     "padding: 0 16px;", "overflow: hidden;", "background: var(--wb-bg);", "color: var(--wb-text-3);", "var(--wb-fs-caption)" })
            Assert.Contains(d, keys, StringComparison.Ordinal);
        Assert.DoesNotContain("border-top", keys, StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenkopf_U5()
    {
        // 48 px, Grund --wb-bg, einzeilig, Titel Bahnschrift 16/22, Unterzeile kürzt zuerst,
        // Chips verbergen unter der Schwelle nur sichtbar das Wort (nie display: none), keine Animation im Kopf.
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var head = RuleOf(".aw-head");
        foreach (var d in new[] { "height: var(--wb-winhead-height);", "padding: 0 12px 0 16px;", "gap: 12px;", "flex-wrap: nowrap;",
                     "border-bottom: 0;", "background: var(--wb-bg);", "container: aw-head / inline-size;" })
            Assert.Contains(d, head, StringComparison.Ordinal);
        var title = RuleOf(".aw-head__title");
        foreach (var d in new[] { "flex: none;", "margin: 0;", "var(--wb-font-head)", "var(--wb-fs-subtitle)" })
            Assert.Contains(d, title, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-2)", RuleOf(".aw-head__icon"), StringComparison.Ordinal);
        var sub = RuleOf(".aw-head__sub");
        foreach (var d in new[] { "display: flex;", "flex: 1 1 auto;", "min-width: 0;", "overflow: hidden;", "var(--wb-text-3)", "var(--wb-fs-caption)" })
            Assert.Contains(d, sub, StringComparison.Ordinal);
        var folder = RuleOf(".aw-head__folder");
        foreach (var d in new[] { "min-width: 0;", "overflow: hidden;", "text-overflow: ellipsis;" })
            Assert.Contains(d, folder, StringComparison.Ordinal);
        Assert.Contains("min-width: 0;", RuleOf(".aw-head__git"), StringComparison.Ordinal);
        Assert.Contains("flex: none;", RuleOf(".aw-head__counts"), StringComparison.Ordinal);
        Assert.Contains("flex: none;", RuleOf(".aw-views"), StringComparison.Ordinal);
        var view = RuleOf(".aw-view.wb-seg__opt");
        foreach (var d in new[] { "font: inherit;", "font-size: var(--wb-fs-body);", "cursor: pointer;" })
            Assert.Contains(d, view, StringComparison.Ordinal);
        // font: inherit (oben) hebt die 600 der Grundklasse auf (gleiche Spezifität, später geladen) – hier wieder gesetzt.
        Assert.Contains("font-weight: 600;", RuleOf(".aw-view.wb-seg__opt[aria-selected=\"true\"]"), StringComparison.Ordinal);
        var at = css.IndexOf("@container aw-head (max-width: 799px)", StringComparison.Ordinal);
        Assert.True(at >= 0, "Schwelle des Kopfs fehlt");
        var block = css[at..];
        var word = Regex.Match(block, @"\.aw-chip__word\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Contains("position: absolute;", word, StringComparison.Ordinal);
        Assert.Contains("clip-path: inset(50%);", word, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", word, StringComparison.Ordinal);
        foreach (var rule in Rule().Matches(css).Where(m => Regex.IsMatch(m.Groups[1].Value, @"\.aw-(head|chip|views?)\b")))
            Assert.DoesNotContain("animation", rule.Groups[2].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Agentenkopf_setzt_alles_was_der_Kopf_der_Anzeige_setzt()
    {
        // files.css trifft über dieselben Klassen auch das Agentenfenster. Jede Eigenschaft der Regel dort
        // setzt auch die gleichnamige Regel in agent-window.css; die Kinder des Fensters der Anzeige kommen im Agentenfenster nicht vor.
        var sheets = StyleSheets();
        var files = sheets.Single(s => s.Name == "files.css").Css;
        var window = sheets.Single(s => s.Name == "agent-window.css").Css;
        static HashSet<string> Props(string css, string selector) =>
            Rule().Matches(css).Where(m => m.Groups[1].Value.Trim() == selector)
                .SelectMany(m => m.Groups[2].Value.Split(';', StringSplitOptions.RemoveEmptyEntries))
                .Select(p => p.Split(':')[0].Trim()).Where(p => p != "").ToHashSet(StringComparer.Ordinal);
        foreach (var selector in new[] { ".aw-app", ".aw-head", ".aw-head__title" })
        {
            var theirs = Props(files, selector);
            Assert.NotEmpty(theirs);
            var ours = Props(window, selector);
            Assert.True(theirs.IsSubsetOf(ours), $"{selector}: agent-window.css setzt nicht {string.Join(", ", theirs.Except(ours))}");
        }
        var html = Read("agents.html");
        foreach (var cls in new[] { "aw-head__text", "aw-head__state", "aw-head__symbol", "aw-head__banners", "aw-head__consent", "aw-head__reload", "aw-head__dock" })
        {
            Assert.DoesNotContain(cls, Comment().Replace(html, ""), StringComparison.Ordinal);
            Assert.DoesNotContain(cls, window, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Agentenseite_unsichtbar_vor_dem_Farbschema_und_mit_Bildlauf_Anker()
    {
        // Wie .app im Hauptfenster (cockpit.css) bleibt die Wurzel ohne data-theme verborgen. Den Bildlauf unter der Maus
        // hält agent-window-view.js selbst: Chromiums Scroll-Anchoring ist in der linken Spalte aus. Ohne Auswahl
        // zeigt die Detailansicht nichts (5.1): den Satz „Links einen Agenten wählen.“ blendet data-empty aus.
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        Assert.Matches(@"html:not\(\[data-theme\]\)\s+\.aw-app\s*\{\s*visibility:\s*hidden;", css);
        var leftRule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".aw-left").Groups[2].Value;
        Assert.Contains("overflow: auto;", leftRule, StringComparison.Ordinal);
        Assert.Contains("overflow-anchor: none;", leftRule, StringComparison.Ordinal);
        Assert.Matches(@"\.aw-detail\[data-empty=""true""\]\s+\.detail__message\s*\{\s*display:\s*none;", css);
        // Kachelraster: Mindesthöhe nur der obersten Kachel einer Familie, Einrückung der kompakten nach data-indent.
        Assert.Matches(@"\.aw-family\s*>\s*\.tile:first-child\s*\{[^}]*min-height:\s*var\(--tile-min-h\);", css);
        foreach (var n in new[] { 1, 2, 3 })
            Assert.Matches($@"\.tile--compact\[data-indent=""{n}""\]\s*\{{[^}}]*margin-left:", css);
        // Lücken im Kachelraster: Reihen mindestens eine Kachel hoch, Zellen gestreckt, die
        // oberste Kachel wächst – nur in der Ansicht „Kacheln“.
        Assert.Matches(@"\.aw-left\[data-view=""tiles""\]\s+\.aw-grid\s*\{[^}]*grid-auto-rows:\s*minmax\(var\(--tile-min-h\),\s*auto\);[^}]*align-items:\s*stretch;", css);
        Assert.Matches(@"\.aw-left\[data-view=""tiles""\]\s+\.aw-family\s*>\s*\.tile:first-child\s*\{[^}]*flex-grow:\s*1;", css);
    }

    [Fact]
    public void Agentenseite_Dokument_rollt_nie()
    {
        // Verborgene Texte (.visually-hidden aus cockpit.css, absolut ohne top/left) in den Lauflinien
        // eingeklappter Läufe hatten in #aw-left keinen Bezugsrahmen (container-type macht keinen). Sie standen an ihrer
        // Stelle in der ungerollten Liste unterhalb des Fensters, und das Dokument bekam rollbaren Überhang (gemessen
        // 697 px). scrollIntoView und focus() ohne preventScroll rollten es samt Kopf aus dem Bild. Mit position: relative
        // allein ginge der Überhang an body über. Deshalb ist .aw-app ihr Bezugsrahmen und schneidet ab, ohne selbst zu
        // rollen (overflow: clip). html und body behalten overflow: hidden (cockpit.css).
        var css = StyleSheets().Single(s => s.Name == "agent-window.css").Css;
        var appRule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".aw-app").Groups[2].Value;
        Assert.Contains("position: relative;", appRule, StringComparison.Ordinal);
        Assert.Contains("overflow: clip;", appRule, StringComparison.Ordinal);
        var cockpit = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        Assert.Matches(@"html,\s*body\s*\{[^}]*overflow:\s*hidden;", cockpit);
    }

    [Fact]
    public void Fokusfarbe_nur_für_den_sichtbaren_Fokus()
    {
        var rules = StyleSheets()
            .SelectMany(sheet => Rule().Matches(sheet.Css))
            .Where(m => Regex.IsMatch(m.Groups[2].Value, @"var\(\s*--wb-focus\s*[,)]")) // Lesen, nicht die Umlegung im Band (central.css)
            .ToList();
        Assert.NotEmpty(rules);
        foreach (var rule in rules)
        {
            var selectors = rule.Groups[1].Value.Split(',').Select(s => s.Trim());
            Assert.All(selectors, s => Assert.Contains(":focus-visible", s, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Seitenleiste_startet_eingeklappt()
    {
        var html = Read("index.html");
        var sidebar = OpeningTag(html, "sidebar");
        Assert.Matches(@"\shidden[\s>]", sidebar);
        var handle = OpeningTag(html, "sidebar-handle");
        Assert.Contains("role=\"separator\"", handle, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", handle);
        var toggle = OpeningTag(html, "sidebar-toggle");
        Assert.StartsWith("<button", toggle, StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"sidebar\"", toggle, StringComparison.Ordinal);
    }

    [Fact]
    public void Schublade_als_Karte()
    {
        // aside#sidebar hat genau ein Kind div.sidebar__card; darin in dieser
        // Reihenfolge Kopf, Panel der Agenten, #agent-detail und die drei weiteren Panels.
        var html = Read("index.html");
        var tag = OpeningTag(html, "sidebar");
        Assert.StartsWith("<aside", tag, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", tag);
        Assert.Contains("aria-label=\"Seitenleiste\"", tag, StringComparison.Ordinal);
        var aside = Regex.Match(html, "<aside[^>]*id=\"sidebar\"[^>]*>(.*?)</aside>", RegexOptions.Singleline);
        Assert.True(aside.Success, "aside#sidebar fehlt");
        var inner = aside.Groups[1].Value.Trim();
        Assert.StartsWith("<div class=\"sidebar__card\">", inner, StringComparison.Ordinal);
        Assert.EndsWith("</div>", inner, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(inner, "class=\"sidebar__card\""));
        var card = inner["<div class=\"sidebar__card\">".Length..^"</div>".Length];
        // aside#sidebar hat genau ein Element-Kind, die Karte (ein Geschwister nach ihr fiele sonst nicht auf).
        Assert.Equal(1, TopLevelElements(aside.Groups[1].Value));
        var order = new[] { "class=\"sidebar__head\"", "id=\"sidebar-panel-agents\"", "id=\"agent-detail\"", "id=\"sidebar-panel-files\"",
            "id=\"sidebar-panel-messages\"", "id=\"sidebar-panel-artifacts\"" };
        var last = -1;
        foreach (var marker in order)
        {
            var at = card.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(at > last, $"{marker} fehlt in der Karte oder steht an der falschen Stelle");
            last = at;
        }
        Assert.StartsWith("<div class=\"sidebar__head\">", card.TrimStart(), StringComparison.Ordinal);
    }

    /// <summary>Zahl der Elemente auf der obersten Ebene eines HTML-Ausschnitts (Kommentare und Leerraum zählen nicht).</summary>
    private static int TopLevelElements(string html)
    {
        string[] voids = ["input", "br", "img", "hr", "meta", "link"];
        var depth = 0;
        var count = 0;
        foreach (Match tag in Regex.Matches(Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline), @"<(/?)([a-zA-Z][\w-]*)\b[^>]*?(/?)>"))
        {
            if (tag.Groups[1].Value == "/")
            {
                depth--;
                continue;
            }
            if (depth == 0) count++;
            if (tag.Groups[3].Value != "/" && !voids.Contains(tag.Groups[2].Value.ToLowerInvariant())) depth++;
        }
        return count;
    }

    [Fact]
    public void Detail_in_der_Karte()
    {
        // section#agent-detail liegt in der Karte direkt nach dem Panel der Agenten, nicht mehr im
        // Terminalbereich; offen und Reiter „Agenten“ verbirgt es die Kachelliste, ein anderer Reiter verbirgt es; es füllt die Karte.
        var html = Read("index.html");
        var tag = OpeningTag(html, "agent-detail");
        Assert.StartsWith("<section", tag, StringComparison.Ordinal);
        Assert.Contains("class=\"agent-detail\"", tag, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Detailansicht\"", tag, StringComparison.Ordinal);
        Assert.Contains("data-pointer-focus=\"take\"", tag, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", tag);
        var card = Regex.Match(html, "<div class=\"sidebar__card\">(.*)</div>\\s*</aside>", RegexOptions.Singleline);
        Assert.True(card.Success, "die Karte fehlt");
        Assert.Matches("id=\"sidebar-panel-agents\"[^>]*></div>\\s*<section[^>]*id=\"agent-detail\"[^>]*></section>\\s*<div[^>]*id=\"sidebar-panel-files\"", card.Groups[1].Value);
        var main = Regex.Match(html, "<main[^>]*id=\"terminal-area\"[^>]*>(.*?)</main>", RegexOptions.Singleline);
        Assert.True(main.Success, "main#terminal-area fehlt");
        Assert.DoesNotContain("agent-detail", main.Groups[1].Value, StringComparison.Ordinal);

        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rules = Rule().Matches(css).ToList();
        static string Flat(string selector) => Regex.Replace(selector.Trim(), @"\s+", " ");
        string RuleOf(string selector) => rules.First(m => Flat(m.Groups[1].Value) == selector).Groups[2].Value;
        Assert.DoesNotContain(rules, m => Flat(m.Groups[1].Value).Contains(".terminal-area > .agent-detail", StringComparison.Ordinal));
        Assert.DoesNotContain(rules, m => Flat(m.Groups[1].Value).Contains(".overlay-top", StringComparison.Ordinal)
            && Flat(m.Groups[1].Value).Contains(".agent-detail", StringComparison.Ordinal));
        Assert.Contains("display: none;", RuleOf(".sidebar[data-detail=\"open\"] #sidebar-panel-agents"), StringComparison.Ordinal);
        Assert.Contains("display: none;", RuleOf(".sidebar:not([data-tab=\"agents\"]) .agent-detail"), StringComparison.Ordinal);
        var inCard = RuleOf(".sidebar__card > .agent-detail");
        Assert.Contains("flex: 1 1 auto;", inCard, StringComparison.Ordinal);
        Assert.Contains("min-height: 0;", inCard, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-panel);", inCard, StringComparison.Ordinal);
        Assert.DoesNotContain("box-shadow", inCard, StringComparison.Ordinal);
        Assert.DoesNotContain("border", inCard, StringComparison.Ordinal);
    }

    [Fact]
    public void Karte_U2_Masse()
    {
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rules = Rule().Matches(css).ToList();
        string RuleOf(string selector) =>
            rules.First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var sidebar = RuleOf(".sidebar");
        Assert.Contains("width: var(--sidebar-width);", sidebar, StringComparison.Ordinal);
        Assert.Contains("box-sizing: border-box;", sidebar, StringComparison.Ordinal);
        Assert.Contains("padding: var(--wb-card-gap);", sidebar, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-bg);", sidebar, StringComparison.Ordinal);
        Assert.DoesNotContain("border-left", sidebar, StringComparison.Ordinal);
        var card = RuleOf(".sidebar__card");
        Assert.Contains("background: var(--wb-panel);", card, StringComparison.Ordinal);
        Assert.Contains("border: 1px solid var(--wb-panel-line);", card, StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--wb-radius-panel);", card, StringComparison.Ordinal);
        Assert.Contains("overflow: hidden;", card, StringComparison.Ordinal);
        Assert.Contains("min-height: 0;", card, StringComparison.Ordinal);
        Assert.Contains(ForcedColorBlocks(css), b => Regex.IsMatch(b, @"\.sidebar__card\s*\{[^}]*background:\s*Canvas;[^}]*border:\s*1px solid CanvasText;"));
    }

    [Fact]
    public void Griff_im_Spalt()
    {
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rules = Rule().Matches(css).ToList();
        string RuleOf(string selector) =>
            rules.First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var handle = RuleOf(".sidebar-handle");
        Assert.Contains("right: calc(var(--sidebar-width) - var(--sidebar-handle-width));", handle, StringComparison.Ordinal);
        Assert.DoesNotContain("translateX", handle, StringComparison.Ordinal);
        var line = RuleOf(".sidebar-handle::before");
        Assert.Contains("top: var(--wb-card-gap);", line, StringComparison.Ordinal);
        Assert.Contains("bottom: var(--wb-card-gap);", line, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-accent);", RuleOf(".sidebar-handle:hover::before"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-focus);", RuleOf(".sidebar-handle:focus-visible::before"), StringComparison.Ordinal);
    }

    [Fact]
    public void Anzeige_6px_in_der_Karte()
    {
        var css = StyleSheets().Single(s => s.Name == "files.css").Css;
        var rules = Rule().Matches(css).ToList();
        string RuleOf(string selector) =>
            rules.First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var surface = RuleOf(".artifact-view__surface");
        Assert.Contains("margin: 0 6px 6px;", surface, StringComparison.Ordinal);
        Assert.DoesNotContain("--sidebar-handle-width", surface, StringComparison.Ordinal);
        Assert.DoesNotContain("--sidebar-handle-width", RuleOf(".artifact-view__head"), StringComparison.Ordinal);
    }

    [Fact]
    public void Seitenleiste_mit_Reitern_Agenten_Dateien_und_Nachrichten()
    {
        // echte Reiter mit rollendem tabindex; „Dateien“ ohne Zahl
        // (Zahlen stehen in den Abschnittsköpfen), sein Panel startet ausgeblendet und steht nach dem der Agenten.
        // dritter Reiter „Nachrichten“ nach „Dateien“, ohne
        // Zahl, mit derselben Klasse; sein Panel (Spalte aus css/messages.css, Inhalt baut messages-tab.js) startet
        // ausgeblendet nach dem Panel „Dateien“; kein neues data-pointer-focus (Zähler bleibt 4); css/messages.css lädt
        // nach css/agents.css.
        var html = Read("index.html");
        var agents = OpeningTag(html, "sidebar-tab-agents");
        Assert.Contains("role=\"tab\"", agents, StringComparison.Ordinal);
        Assert.Contains("aria-selected=\"true\"", agents, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"0\"", agents, StringComparison.Ordinal);
        var files = OpeningTag(html, "sidebar-tab-files");
        Assert.StartsWith("<button", files, StringComparison.Ordinal);
        Assert.Contains("type=\"button\"", files, StringComparison.Ordinal);
        Assert.Contains("role=\"tab\"", files, StringComparison.Ordinal);
        Assert.Contains("aria-selected=\"false\"", files, StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"sidebar-panel-files\"", files, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"-1\"", files, StringComparison.Ordinal);
        Assert.Matches("(?s)id=\"sidebar-tab-files\"[^>]*>.*?<span class=\"sidebar__tab-label\" data-t=\"cockpit.sidebar.tabs.files\">Dateien</span>.*?</button>", html);
        var panel = OpeningTag(html, "sidebar-panel-files");
        Assert.Contains("role=\"tabpanel\"", panel, StringComparison.Ordinal);
        Assert.Contains("aria-labelledby=\"sidebar-tab-files\"", panel, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", panel);
        var aside = Regex.Match(html, "<aside[^>]*id=\"sidebar\"[^>]*>(.*?)</aside>", RegexOptions.Singleline);
        Assert.True(aside.Success, "aside#sidebar fehlt");
        var inner = aside.Groups[1].Value;
        var tabs = inner.IndexOf("id=\"sidebar-tab-agents\"", StringComparison.Ordinal);
        Assert.True(tabs >= 0 && inner.IndexOf("id=\"sidebar-tab-files\"", StringComparison.Ordinal) > tabs, "„Dateien“ steht nicht nach „Agenten“");
        var agentsPanel = inner.IndexOf("id=\"sidebar-panel-agents\"", StringComparison.Ordinal);
        Assert.True(agentsPanel >= 0 && inner.IndexOf("id=\"sidebar-panel-files\"", StringComparison.Ordinal) > agentsPanel,
            "Panel „Dateien“ steht nicht nach dem der Agenten");

        var messages = OpeningTag(html, "sidebar-tab-messages");
        Assert.StartsWith("<button", messages, StringComparison.Ordinal);
        Assert.Contains("type=\"button\"", messages, StringComparison.Ordinal);
        Assert.Contains("class=\"sidebar__tab\"", messages, StringComparison.Ordinal);
        Assert.Contains("role=\"tab\"", messages, StringComparison.Ordinal);
        Assert.Contains("aria-selected=\"false\"", messages, StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"sidebar-panel-messages\"", messages, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"-1\"", messages, StringComparison.Ordinal);
        Assert.Matches("(?s)id=\"sidebar-tab-messages\"[^>]*>.*?<span class=\"sidebar__tab-label\" data-t=\"cockpit.sidebar.tabs.messages\">Nachrichten</span>.*?</button>", html);
        var messagesPanel = OpeningTag(html, "sidebar-panel-messages");
        Assert.Contains("class=\"sidebar__panel messages-panel\"", messagesPanel, StringComparison.Ordinal);
        Assert.Contains("role=\"tabpanel\"", messagesPanel, StringComparison.Ordinal);
        Assert.Contains("aria-labelledby=\"sidebar-tab-messages\"", messagesPanel, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", messagesPanel);
        Assert.Matches("id=\"sidebar-panel-messages\"[^>]*></div>", html); // leer: messages-tab.js baut Kopf und Liste
        var filesTabAt = inner.IndexOf("id=\"sidebar-tab-files\"", StringComparison.Ordinal);
        Assert.True(inner.IndexOf("id=\"sidebar-tab-messages\"", StringComparison.Ordinal) > filesTabAt,
            "„Nachrichten“ steht nicht nach „Dateien“");
        var tabList = Regex.Match(inner, "role=\"tablist\"[^>]*>(.*?)</div>", RegexOptions.Singleline);
        Assert.True(tabList.Success && tabList.Groups[1].Value.Contains("id=\"sidebar-tab-messages\"", StringComparison.Ordinal),
            "„Nachrichten“ steht nicht in der Reiterleiste");
        var filesPanelAt = inner.IndexOf("id=\"sidebar-panel-files\"", StringComparison.Ordinal);
        Assert.True(inner.IndexOf("id=\"sidebar-panel-messages\"", StringComparison.Ordinal) > filesPanelAt,
            "Panel „Nachrichten“ steht nicht nach dem Panel „Dateien“");
        var artifacts = OpeningTag(html, "sidebar-tab-artifacts");
        Assert.StartsWith("<button", artifacts, StringComparison.Ordinal);
        Assert.Contains("class=\"sidebar__tab\"", artifacts, StringComparison.Ordinal);
        Assert.Contains("role=\"tab\"", artifacts, StringComparison.Ordinal);
        Assert.Contains("aria-selected=\"false\"", artifacts, StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"sidebar-panel-artifacts\"", artifacts, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"-1\"", artifacts, StringComparison.Ordinal);
        Assert.Matches("(?s)id=\"sidebar-tab-artifacts\"[^>]*>.*?<span class=\"sidebar__tab-label\" data-t=\"artifacts.list.tabLabel\">Artefakte</span>.*?</button>", html);
        var artifactsPanel = OpeningTag(html, "sidebar-panel-artifacts");
        Assert.Contains("role=\"tabpanel\"", artifactsPanel, StringComparison.Ordinal);
        Assert.Contains("aria-labelledby=\"sidebar-tab-artifacts\"", artifactsPanel, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", artifactsPanel);
        Assert.True(inner.IndexOf("id=\"sidebar-tab-artifacts\"", StringComparison.Ordinal) > inner.IndexOf("id=\"sidebar-tab-messages\"", StringComparison.Ordinal),
            "„Artefakte“ steht nicht nach „Nachrichten“");
        Assert.True(inner.IndexOf("id=\"sidebar-panel-artifacts\"", StringComparison.Ordinal) > inner.IndexOf("id=\"sidebar-panel-messages\"", StringComparison.Ordinal),
            "Panel „Artefakte“ steht nicht nach dem Panel „Nachrichten“");
        var markup = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.Equal(8, Regex.Matches(markup, "data-pointer-focus=").Count);

        var agentsCss = html.IndexOf("href=\"css/agents.css\"", StringComparison.Ordinal);
        var messagesCss = html.IndexOf("href=\"css/messages.css\"", StringComparison.Ordinal);
        Assert.True(agentsCss >= 0 && messagesCss > agentsCss, "index.html lädt css/messages.css nicht nach css/agents.css");
    }

    [Fact]
    public void Kopf_der_Schublade_Markup()
    {
        // je Reiter leerer Symbolplatz, Wort im Label; „Agenten“ und „Artefakte“ mit Zahl, „Artefakte“
        // mit Punkt und gesprochenem „neu“; Abzeichen ist ein wb-badge mit role="status"; „Einklappen“ trägt einen leeren Symbolplatz.
        var html = Read("index.html");
        var head = Regex.Match(html, "<div class=\"sidebar__head\">(.*?)<div class=\"sidebar__panel\"", RegexOptions.Singleline).Groups[1].Value;
        Assert.NotEmpty(head);
        foreach (var (id, word) in new[] { ("agents", "Agenten"), ("files", "Dateien"), ("messages", "Nachrichten"), ("artifacts", "Artefakte") })
        {
            var tab = Regex.Match(head, "<button[^>]*id=\"sidebar-tab-" + id + "\"[^>]*>(.*?)</button>", RegexOptions.Singleline).Groups[1].Value;
            Assert.Matches(@"^\s*<span class=""sidebar__tab-icon"" aria-hidden=""true""></span>\s*<span class=""sidebar__tab-label""( data-t=""(?:artifacts\.list\.tabLabel|cockpit\.sidebar\.tabs\.\w+)"")?>" + word + "</span>", tab);
            Assert.Equal(id is "agents" or "artifacts", tab.Contains("sidebar__tab-count", StringComparison.Ordinal));
            Assert.Equal(id == "artifacts", tab.Contains("class=\"sidebar__dot\"", StringComparison.Ordinal));
        }
        Assert.Contains("<span class=\"wb-count sidebar__tab-count\" aria-hidden=\"true\" hidden></span>", head, StringComparison.Ordinal);
        Assert.Contains("<span class=\"sidebar__dot\" aria-hidden=\"true\" hidden></span>", head, StringComparison.Ordinal);
        Assert.Contains("class=\"visually-hidden sidebar__tab-new\"", head, StringComparison.Ordinal);
        // Die Zahl am Reiter „Artefakte“ gehört zu dessen Namen (kein aria-label): nicht aria-hidden; die am Reiter „Agenten“ schon (aria-label trägt sie).
        var artifactsTab = Regex.Match(head, "<button[^>]*id=\"sidebar-tab-artifacts\"[^>]*>(.*?)</button>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("<span class=\"wb-count sidebar__tab-count\" hidden></span>", artifactsTab, StringComparison.Ordinal);
        var waiting = OpeningTag(html, "sidebar-waiting");
        Assert.Contains("class=\"sidebar__waiting wb-badge\"", waiting, StringComparison.Ordinal);
        Assert.Contains("role=\"status\"", waiting, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", waiting);
        var close = Regex.Match(head, "<button[^>]*id=\"sidebar-close\"[^>]*>(.*?)</button>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Equal("<span class=\"button__icon\" aria-hidden=\"true\"></span>", close.Trim());
        Assert.DoesNotContain("<svg", head, StringComparison.Ordinal);
    }

    [Fact]
    public void Kopf_der_Schublade_mit_Container_Abfrage()
    {
        // der Kopf ist Container; unter der Schwelle zeigen nicht gewählte Reiter nur ihr Symbol
        // (Wort und Zahl sichtbar versteckt, nicht display: none – der Name bleibt für Bildschirmleser); der gewählte Reiter trägt den Strich.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var files = StyleSheets().Single(s => s.Name == "files.css").Css;
        static string Flat(string selector) => Regex.Replace(selector, "\\s+", " ").Trim();
        string RuleIn(string sheet, string selector) => Rule().Matches(sheet).First(m => Flat(m.Groups[1].Value) == selector).Groups[2].Value;
        Assert.Contains("container: sidebar-head / inline-size;", RuleIn(css, ".sidebar__head"), StringComparison.Ordinal);
        var query = Regex.Match(css, @"@container\s+sidebar-head\s*\(\s*max-width\s*:\s*519px\s*\)\s*\{");
        Assert.True(query.Success, "@container sidebar-head (max-width: 519px) fehlt");
        var narrow = Block(css, query.Index + query.Length - 1);
        Assert.Contains(".sidebar__tab[aria-selected=\"false\"] .sidebar__tab-label", narrow, StringComparison.Ordinal);
        Assert.Contains(".sidebar__tab[aria-selected=\"false\"] .sidebar__tab-count", narrow, StringComparison.Ordinal);
        Assert.Contains("clip-path: inset(50%);", narrow, StringComparison.Ordinal);
        Assert.Contains("position: absolute;", narrow, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", narrow, StringComparison.Ordinal);
        Assert.DoesNotContain("sidebar__dot", narrow, StringComparison.Ordinal); // der Punkt bleibt sichtbar
        // Schwelle ohne Abzeichen 520 px (oben), mit sichtbarem Abzeichen 580 px über :has() am Kopf.
        var badgeQuery = Regex.Match(css, @"@container\s+sidebar-head\s*\(\s*max-width\s*:\s*579px\s*\)\s*\{");
        Assert.True(badgeQuery.Success, "@container sidebar-head (max-width: 579px) fehlt");
        var badgeNarrow = Block(css, badgeQuery.Index + badgeQuery.Length - 1);
        const string withBadge = ".sidebar__head:has(> .sidebar__waiting:not([hidden]))";
        Assert.Contains(withBadge + " .sidebar__tab[aria-selected=\"false\"] .sidebar__tab-label", badgeNarrow, StringComparison.Ordinal);
        Assert.Contains(withBadge + " .sidebar__tab[aria-selected=\"false\"] .sidebar__tab-count", badgeNarrow, StringComparison.Ordinal);
        Assert.Contains("clip-path: inset(50%);", badgeNarrow, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", badgeNarrow, StringComparison.Ordinal);
        // Kleinste Breiten (unter 320 px Container): auch die Zahl des gewählten Reiters sichtbar versteckt – nichts ragt in den Nachbarreiter; das Wort des gewählten Reiters bleibt (kürzt mit „…“).
        var tinyQuery = Regex.Match(css, @"@container\s+sidebar-head\s*\(\s*max-width\s*:\s*319px\s*\)\s*\{");
        Assert.True(tinyQuery.Success, "@container sidebar-head (max-width: 319px) fehlt");
        var tiny = Block(css, tinyQuery.Index + tinyQuery.Length - 1);
        Assert.Contains(".sidebar__tab[aria-selected=\"true\"] .sidebar__tab-count", tiny, StringComparison.Ordinal);
        Assert.DoesNotContain("sidebar__tab-label", tiny, StringComparison.Ordinal);
        Assert.Contains("clip-path: inset(50%);", tiny, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", tiny, StringComparison.Ordinal);
        var selected = RuleIn(css, ".sidebar__tab[aria-selected=\"true\"]");
        Assert.Contains("box-shadow: inset 0 -2px 0 var(--wb-accent);", selected, StringComparison.Ordinal);
        Assert.Contains("font-weight: 600;", selected, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-accent-text);", RuleIn(css, ".sidebar__tab[aria-selected=\"true\"] .sidebar__tab-icon"), StringComparison.Ordinal);
        var tab = RuleIn(css, ".sidebar__tab");
        Assert.Contains("color: var(--wb-text-2);", tab, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-panel-hover);", RuleIn(css, ".sidebar__tab:hover"), StringComparison.Ordinal);
        Assert.Contains("outline: 2px solid var(--wb-focus);", RuleIn(css, ".sidebar__tab:focus-visible"), StringComparison.Ordinal);
        Assert.Contains("border-bottom: 1px solid var(--wb-line);", RuleIn(css, ".sidebar__head"), StringComparison.Ordinal);
        var dot = RuleIn(files, ".sidebar__tab .sidebar__dot");
        foreach (var part in new[] { "width: 8px;", "height: 8px;", "border-radius: 50%;", "background: var(--wb-accent);" })
            Assert.Contains(part, dot, StringComparison.Ordinal);
        // .sidebar__dot teilt keine Regel mehr mit .artifact-row__dot (auch nicht unter forced-colors).
        var rowDot = Rule().Matches(files).Where(m => Flat(m.Groups[1].Value).Contains(".artifact-row__dot", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(rowDot);
        Assert.All(rowDot, m => Assert.DoesNotContain("sidebar__dot", m.Groups[1].Value, StringComparison.Ordinal));
        var close = RuleIn(css, "#sidebar-close");
        Assert.Contains("width: var(--wb-control-height-compact);", close, StringComparison.Ordinal);
        Assert.Contains("height: var(--wb-control-height-compact);", close, StringComparison.Ordinal);
        Assert.Contains(ForcedColorBlocks(css), b => Regex.IsMatch(b, @"\.sidebar__tab\[aria-selected=""true""\]\s*\{[^}]*outline:\s*2px solid Highlight;"));
        Assert.Contains(ForcedColorBlocks(files), b => Regex.IsMatch(b, @"\.sidebar__tab \.sidebar__dot\s*\{[^}]*background:\s*Highlight;"));
    }

    [Fact]
    public void Gewaehlter_Reiter_kuerzt_als_einziger()
    {
        // nicht gewählte Reiter behalten ihre Breite (flex: none); nur das Wort des gewählten Reiters darf mit „…“ kürzen;
        // der Reiter selbst schneidet nichts ab (kein overflow: hidden), damit Strich und Fokusring ganz bleiben.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        static string Flat(string selector) => Regex.Replace(selector, "\\s+", " ").Trim();
        var rules = Rule().Matches(css).ToList();
        string RuleOf(string selector) => rules.First(m => Flat(m.Groups[1].Value) == selector).Groups[2].Value;
        var tab = RuleOf(".sidebar__tab");
        Assert.Contains("flex: none;", tab, StringComparison.Ordinal);
        Assert.DoesNotContain("overflow", tab, StringComparison.Ordinal);
        Assert.DoesNotContain("text-overflow", tab, StringComparison.Ordinal);
        var label = RuleOf(".sidebar__tab[aria-selected=\"true\"] .sidebar__tab-label");
        Assert.Contains("text-overflow: ellipsis;", label, StringComparison.Ordinal);
        Assert.Contains("overflow: hidden;", label, StringComparison.Ordinal);
        var withEllipsis = rules.Where(m => Flat(m.Groups[1].Value).Contains(".sidebar__tab", StringComparison.Ordinal)
            && m.Groups[2].Value.Contains("text-overflow", StringComparison.Ordinal)).ToList();
        Assert.Single(withEllipsis);
        Assert.Contains("min-width: 0;", RuleOf(".sidebar__tab[aria-selected=\"true\"]"), StringComparison.Ordinal);
    }

    [Fact]
    public void Ende_Anzeige_mit_Satz_nach_bg()
    {
        // span#exit-note.exit-panel__note in #exit-panel zwischen Zustand und Knöpfen,
        // startet hidden; den Text setzt exit-panel.js als Text. In cockpit.css steht er als eigene Zeile darunter und
        // darf umbrechen.
        var html = Read("index.html");
        var tag = OpeningTag(html, "exit-note");
        Assert.StartsWith("<span", tag, StringComparison.Ordinal);
        Assert.Contains("class=\"exit-panel__note\"", tag, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", tag);
        var panel = Regex.Match(html, "<div[^>]*id=\"exit-panel\"[^>]*>(.*?)</div>", RegexOptions.Singleline);
        Assert.True(panel.Success, "div#exit-panel fehlt");
        var inner = panel.Groups[1].Value;
        var status = inner.IndexOf("class=\"exit-panel__status\"", StringComparison.Ordinal);
        var note = inner.IndexOf("id=\"exit-note\"", StringComparison.Ordinal);
        var actions = inner.IndexOf("class=\"exit-panel__actions\"", StringComparison.Ordinal);
        Assert.True(status >= 0 && note > status && actions > note, "#exit-note steht nicht zwischen Zustand und Knöpfen in #exit-panel");
        Assert.Matches(@"<span[^>]*id=""exit-note""[^>]*>\s*</span>", inner);

        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".exit-panel__note").Groups[2].Value;
        Assert.Contains("min-width: 0;", rule, StringComparison.Ordinal);
        Assert.Contains("flex: 1 1 100%;", rule, StringComparison.Ordinal);
        var wide = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".exit-panel:has(> .exit-panel__note:not([hidden]))").Groups[2].Value;
        Assert.Contains("flex-wrap: wrap;", wide, StringComparison.Ordinal);
        Assert.Contains("width: max-content;", wide, StringComparison.Ordinal);
    }

    [Fact]
    public void Statusleiste_hat_Schalter_und_Hook_Zustand()
    {
        // nach .status-spacer, vor #search-open.
        var html = Read("index.html");
        var button = OpeningTag(html, "status-model");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        Assert.Contains("type=\"button\"", button, StringComparison.Ordinal);
        Assert.Contains("aria-haspopup=\"menu\"", button, StringComparison.Ordinal);
        Assert.Contains("aria-expanded=\"false\"", button, StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"model-picker\"", button, StringComparison.Ordinal);
        var hooks = OpeningTag(html, "status-hooks");
        Assert.Contains("data-state=\"pending\"", hooks, StringComparison.Ordinal);

        var footer = Regex.Match(html, "<footer[^>]*id=\"status-bar\"[^>]*>(.*?)</footer>", RegexOptions.Singleline);
        Assert.True(footer.Success, "footer#status-bar fehlt");
        var bar = footer.Groups[1].Value;
        // Die Folge der Elemente prüft Statusleiste_in_Gruppen_nach_U1.
        Assert.Contains("id=\"status-model\"", bar, StringComparison.Ordinal);

        var picker = OpeningTag(html, "model-picker");
        Assert.StartsWith("<div", picker, StringComparison.Ordinal);
        Assert.Contains("role=\"menu\"", picker, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Modell und Effort für diese Sitzung\"", picker, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", picker);
        Assert.Matches(@"\shidden[\s>]", OpeningTag(html, "model-picker-reason"));
        // In .app nach der Statusleiste, nicht in ihr (die Leiste schneidet mit overflow: hidden ab).
        Assert.DoesNotContain("id=\"model-picker\"", bar, StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"model-picker\"", StringComparison.Ordinal) > html.IndexOf("</footer>", StringComparison.Ordinal),
            "#model-picker steht nicht nach der Statusleiste");

        // Nur die Einträge der Auswahl (data-kind); das Menü des Diktat-Knopfs hat eigene (data-mode, eigener Test).
        var items = Regex.Matches(html, "<button\\b[^>]*role=\"menuitemradio\"[^>]*>").Select(m => m.Value)
            .Where(tag => tag.Contains("data-kind=", StringComparison.Ordinal)).ToList();
        Assert.All(items, tag =>
        {
            Assert.Contains("type=\"button\"", tag, StringComparison.Ordinal);
            Assert.Contains("aria-checked=\"false\"", tag, StringComparison.Ordinal);
        });
        string[] ValuesOf(string kind) => items
            .Where(tag => tag.Contains($"data-kind=\"{kind}\"", StringComparison.Ordinal))
            .Select(tag => Regex.Match(tag, "data-value=\"([^\"]*)\"").Groups[1].Value)
            .ToArray();
        Assert.Equal(["low", "medium", "high", "xhigh", "max"], ValuesOf("effort"));
        Assert.Equal(["default", "opus", "sonnet", "haiku", "fable"], ValuesOf("model"));
        Assert.Equal(10, items.Count);
    }

    [Fact]
    public void Einstellungsknopf_ganz_rechts_in_der_Statusleiste()
    {
        // „⚙“ ist ein echter Knopf ohne sichtbaren Text (Titel
        // und aria-label „Einstellungen“), Symbol als Inline-SVG wie die übrigen; er öffnet das Menü #settings-menu, das
        // context-menu.js ans Ende von body hängt. Letzter Knopf der Statusleiste;
        // das Agentenfenster hat keinen.
        var html = Read("index.html");
        var button = OpeningTag(html, "status-settings");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        foreach (var attr in new[] { "type=\"button\"", "class=\"button\"", "aria-haspopup=\"menu\"", "aria-expanded=\"false\"",
                     "aria-controls=\"settings-menu\"", "title=\"Einstellungen\"", "aria-label=\"Einstellungen\"" })
            Assert.Contains(attr, button, StringComparison.Ordinal);

        var element = Regex.Match(html, "<button[^>]*id=\"status-settings\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        Assert.True(element.Success, "button#status-settings fehlt");
        var inner = element.Groups[1].Value;
        Assert.Contains("<span class=\"button__icon\" aria-hidden=\"true\"></span>", inner, StringComparison.Ordinal);   // das Symbol setzt status-bar.js aus ICONS
        var text = Regex.Replace(inner, "<span class=\"button__icon\"[^>]*></span>", "");
        Assert.True(string.IsNullOrWhiteSpace(text), $"„⚙“ hat sichtbaren Text: „{text.Trim()}“");

        var footer = Regex.Match(html, "<footer[^>]*id=\"status-bar\"[^>]*>(.*?)</footer>", RegexOptions.Singleline);
        Assert.True(footer.Success, "footer#status-bar fehlt");
        var buttons = Regex.Matches(footer.Groups[1].Value, "<button\\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Contains("id=\"status-settings\"", buttons[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("status-settings", Read("agents.html"), StringComparison.Ordinal);
        Assert.DoesNotContain("settings-menu", Read("agents.html"), StringComparison.Ordinal);
    }

    [Fact]
    public void Knopf_Agentenfenster_vor_Einstellungen()
    {
        var html = Read("index.html");
        var button = OpeningTag(html, "status-agent-window");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        foreach (var attr in new[] { "type=\"button\"", "class=\"status-button status-button--agent-window\"", "aria-pressed=\"false\"" })
            Assert.Contains(attr, button, StringComparison.Ordinal);
        var element = Regex.Match(html, "<button[^>]*id=\"status-agent-window\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        Assert.True(element.Success, "button#status-agent-window fehlt");
        Assert.Matches(MarkSpan, element.Groups[1].Value);
        Assert.Contains("<span class=\"status-value\" data-t=\"statusBar.labels.agentWindow\">Agentenfenster</span>", element.Groups[1].Value, StringComparison.Ordinal);
        var footer = Regex.Match(html, "<footer[^>]*id=\"status-bar\"[^>]*>(.*?)</footer>", RegexOptions.Singleline);
        var buttons = Regex.Matches(footer.Groups[1].Value, "<button\\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Contains("id=\"status-agent-window\"", buttons[^5], StringComparison.Ordinal);
        Assert.Contains("id=\"status-central\"", buttons[^4], StringComparison.Ordinal);
        Assert.Contains("id=\"status-frame\"", buttons[^3], StringComparison.Ordinal);
        Assert.Contains("id=\"status-update\"", buttons[^2], StringComparison.Ordinal);
        Assert.Contains("id=\"status-settings\"", buttons[^1], StringComparison.Ordinal);
        Assert.Contains("id=\"sidebar-toggle\"", buttons[^8], StringComparison.Ordinal);
        Assert.DoesNotContain("status-agent-window", Read("agents.html"), StringComparison.Ordinal);
    }

    [Fact]
    public void Index_html_enthaelt_Knopf_Aufgaben_vor_Archiv()
    {
        // #status-tasks ist ein Umschaltknopf (aria-pressed) mit
        // Symbol „⏱“ (aria-hidden), Text „Aufgaben“, dem Punkt .status-dot (aria-hidden, startet hidden) und dem Sprechtext
        // .status-dot-text (verborgen, leer; status-bar.js setzt „‹n› neue Ergebnisse“), direkt vor „Archiv“, hinter „Agenten“.
        var html = Read("index.html");
        var button = OpeningTag(html, "status-tasks");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        foreach (var attr in new[] { "type=\"button\"", "class=\"status-button status-button--tasks\"", "aria-pressed=\"false\"" })
            Assert.Contains(attr, button, StringComparison.Ordinal);
        var element = Regex.Match(html, "<button[^>]*id=\"status-tasks\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        Assert.True(element.Success, "button#status-tasks fehlt");
        var inner = element.Groups[1].Value;
        Assert.Matches(MarkSpan, inner);
        Assert.Contains("<span class=\"status-value\" data-t=\"statusBar.labels.tasks\">Aufgaben</span>", inner, StringComparison.Ordinal);
        Assert.Contains("<span class=\"status-dot\" aria-hidden=\"true\" hidden></span>", inner, StringComparison.Ordinal);
        Assert.Contains("<span class=\"status-dot-text visually-hidden\"></span>", inner, StringComparison.Ordinal);
        var footer = Regex.Match(html, "<footer[^>]*id=\"status-bar\"[^>]*>(.*?)</footer>", RegexOptions.Singleline);
        var buttons = Regex.Matches(footer.Groups[1].Value, "<button\\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Contains("id=\"status-tasks\"", buttons[^7], StringComparison.Ordinal);
        Assert.Contains("id=\"status-archive\"", buttons[^6], StringComparison.Ordinal);
        Assert.DoesNotContain("status-tasks", Read("agents.html"), StringComparison.Ordinal);
        // Gedrückt wie die übrigen Knöpfe (Grund --wb-seg-selected, Strich unten), der Punkt in der Akzentfarbe.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        Assert.Contains(Rule().Matches(css), m => m.Groups[1].Value.Contains(".status-button[aria-pressed=\"true\"]", StringComparison.Ordinal)
            && m.Groups[2].Value.Contains("background: var(--wb-seg-selected);", StringComparison.Ordinal));
        // Erste Regel des Selektors (im Kontrastmodus steht .status-dot ein zweites Mal, in Highlight).
        Assert.Contains("color: var(--wb-accent);", Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == ".status-dot").Groups[2].Value,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Aufgaben_in_main_verdrahtet()
    {
        // main.js läuft in keinem Test – Prüfung am Quelltext (Muster Archiv): der Knopf schickt tasks-open, tasks-window drückt ihn, tasks-dot setzt den Punkt.
        var main = Read("js", "main.js");
        Assert.Contains("tasks: byId('status-tasks')", main, StringComparison.Ordinal);
        Assert.Contains("onTasks: () => bridge.send('tasks-open', {}),", main, StringComparison.Ordinal);
        Assert.Contains("bridge.on('tasks-window', message => statusBar.setTasks({ open: !!message && message.open === true }));", main, StringComparison.Ordinal);
        Assert.Contains("bridge.on('tasks-dot', message => statusBar.setTasksDot(message ? message.count : 0, message ? message.review : 0));", main,
            StringComparison.Ordinal);
        Assert.Single(Regex.Matches(main, @"bridge\.send\('tasks-open'"));
    }

    // ---------- Diktat-Knopf ----------

    [Fact]
    public void Statusleiste_hat_Diktat_Knopf_mit_Menue()
    {
        // „🎤“ (für Bildschirmleser „Diktat“) als Umschaltknopf mit aria-pressed direkt nach „Modell · Effort“, daneben der Pfeil
        // „▾“ mit dem Menü (Muster #status-model/#model-picker); beide starten hidden (sichtbar nur mit Claude, voice-button-view.js)
        // und liegen außerhalb von data-pointer-focus="take" (ein Mausklick nimmt dem Terminal den Fokus nicht).
        var html = Read("index.html");
        var button = OpeningTag(html, "status-voice");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        foreach (var attr in new[] { "type=\"button\"", "class=\"status-button status-button--voice\"", "aria-pressed=\"false\"" })
            Assert.Contains(attr, button, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", button);
        var element = Regex.Match(html, "<button[^>]*id=\"status-voice\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        Assert.True(element.Success, "button#status-voice fehlt");
        Assert.Matches("<span class=\"status-symbol\" aria-hidden=\"true\"></span>\\s*<span class=\"status-value\" aria-hidden=\"true\"></span>", element.Groups[1].Value);
        Assert.Contains("<span class=\"visually-hidden\" data-t=\"statusBar.labels.dictation\">Diktat</span>", element.Groups[1].Value, StringComparison.Ordinal);
        var arrow = OpeningTag(html, "status-voice-menu");
        Assert.StartsWith("<button", arrow, StringComparison.Ordinal);
        foreach (var attr in new[] { "type=\"button\"", "class=\"status-button status-button--voice-menu\"", "aria-haspopup=\"menu\"",
                     "aria-expanded=\"false\"", "aria-controls=\"voice-menu\"", "aria-label=\"Diktat-Knopf: Modus und Einschalten\"" })
            Assert.Contains(attr, arrow, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", arrow);
        Assert.Matches("<button[^>]*id=\"status-voice-menu\"[^>]*>\\s*<span class=\"status-symbol\" aria-hidden=\"true\"></span>\\s*</button>", html);

        var footer = Regex.Match(html, "<footer[^>]*id=\"status-bar\"[^>]*>(.*?)</footer>", RegexOptions.Singleline);
        Assert.True(footer.Success, "footer#status-bar fehlt");
        var buttons = Regex.Matches(footer.Groups[1].Value, "<button\\b[^>]*>").Select(m => m.Value).ToList();
        var model = buttons.FindIndex(b => b.Contains("id=\"status-model\"", StringComparison.Ordinal));
        Assert.True(model >= 0, "#status-model fehlt");
        Assert.Contains("id=\"status-voice\"", buttons[model + 1], StringComparison.Ordinal);
        Assert.Contains("id=\"status-voice-menu\"", buttons[model + 2], StringComparison.Ordinal);
        Assert.Contains("id=\"status-switch\"", buttons[model + 3], StringComparison.Ordinal);
        Assert.Contains("id=\"search-open\"", buttons[model + 4], StringComparison.Ordinal);

        // Menü in .app nach der Statusleiste (sie schneidet ab) und nach #model-picker; ● / ○ zeigen den Modus (Symbol und
        // Text, nicht nur Farbe), der Grund einer Sperre von „Diktat einschalten“ steht verborgen bereit.
        var menu = OpeningTag(html, "voice-menu");
        Assert.StartsWith("<div", menu, StringComparison.Ordinal);
        foreach (var attr in new[] { "class=\"model-picker voice-menu wb-glass\"", "role=\"menu\"", "aria-label=\"Diktat-Knopf\"", "tabindex=\"-1\"",
                     "data-pointer-focus=\"take\"" })
            Assert.Contains(attr, menu, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", menu);
        Assert.DoesNotContain("id=\"voice-menu\"", footer.Groups[1].Value, StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"voice-menu\"", StringComparison.Ordinal) > html.IndexOf("id=\"model-picker\"", StringComparison.Ordinal),
            "#voice-menu steht nicht nach #model-picker");
        var radioMatches = Regex.Matches(html,
                "<button type=\"button\" class=\"model-picker__item\" role=\"menuitemradio\" aria-checked=\"(true|false)\" tabindex=\"-1\" " +
                "data-mode=\"(\\w+)\"><span class=\"voice-menu__check\" aria-hidden=\"true\"></span><span data-t=\"voice\\.ui\\.\\w+\">([^<]+)</span></button>");
        var radios = radioMatches.Select(m => string.Join("|", m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value)).ToList();
        Assert.Equal(["true|hold|Halten zum Sprechen", "false|toggle|Klick an, Klick aus"], radios);   // der Haken kommt aus ICONS (voice-button-view.js)
        Assert.Matches("<button type=\"button\" class=\"model-picker__item\" role=\"menuitem\" tabindex=\"-1\" data-action=\"enable\" " +
            "aria-describedby=\"voice-menu-reason\" data-t=\"voice\\.ui\\.enable\">Diktat einschalten \\(/voice hold\\)</button>", html);
        var reason = OpeningTag(html, "voice-menu-reason");
        Assert.Contains("class=\"model-picker__reason\"", reason, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", reason);

        // Aufnahme: Grund --wb-error-bg, Wort und Symbol in --wb-error – auch beim Überfahren und Drücken;
        // der Haken des Menüs hält seinen Platz.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var recording = Rule().Matches(css).Single(m => m.Groups[1].Value.Contains(".status-button--voice[data-state=\"recording\"]:active", StringComparison.Ordinal)).Groups[2].Value;
        Assert.Contains("color: var(--wb-error);", recording, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-error-bg);", recording, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--wb-error);", recording, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-error);", Rule().Matches(css)
            .Single(m => m.Groups[1].Value.Trim() == ".status-button--voice[data-state=\"recording\"] .status-value").Groups[2].Value, StringComparison.Ordinal);
        Assert.Contains("width: 1em;", Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".voice-menu__check").Groups[2].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("status-voice", Read("agents.html"), StringComparison.Ordinal);
    }

    [Fact]
    public void Statusleiste_hat_den_Knopf_Sitzungswechsel()
    {
        // Knopf #status-switch nach dem Pfeil des Diktat-Knopfs, Name nur über data-t
        // (verborgen), Symbol, Kurzwort und Punkt als leere Plätze (das Symbol setzt setIcon aus ICONS, nie ein Zeichen im Markup);
        // Streifen und Popup starten hidden, das Popup startet leer (die Teile baut session-switch.js).
        var html = Read("index.html");
        var markup = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        var button = OpeningTag(markup, "status-switch");
        foreach (var attr in new[] { "type=\"button\"", "class=\"status-button status-button--switch\"", "aria-haspopup=\"dialog\"",
                     "aria-expanded=\"false\"", "aria-controls=\"session-switch-popup\"" })
            Assert.Contains(attr, button, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-pressed", button, StringComparison.Ordinal);
        var element = Regex.Match(markup, "<button[^>]*id=\"status-switch\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        Assert.True(element.Success, "button#status-switch fehlt");
        Assert.Matches("<span class=\"status-symbol\" aria-hidden=\"true\"></span>\\s*<span class=\"status-value\"></span>", element.Groups[1].Value);
        Assert.Matches("<span class=\"status-dot\" aria-hidden=\"true\" hidden></span>\\s*<span class=\"status-dot-text visually-hidden\"></span>", element.Groups[1].Value);
        Assert.Matches("<span class=\"visually-hidden\" data-t=\"sessionSwitch\\.title\">Sitzungswechsel</span>", element.Groups[1].Value);
        Assert.DoesNotMatch("[\uE000-\uF8FF]", element.Groups[1].Value);
        var buttons = Regex.Matches(markup, "<button[^>]*id=\"([\\w-]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(buttons.IndexOf("status-voice-menu") + 1, buttons.IndexOf("status-switch"));
        var popup = OpeningTag(markup, "session-switch-popup");
        foreach (var attr in new[] { "class=\"model-picker session-switch wb-glass\"", "role=\"dialog\"", "tabindex=\"-1\"", "data-pointer-focus=\"take\"", " hidden" })
            Assert.Contains(attr, popup, StringComparison.Ordinal);
        Assert.Matches("<div[^>]*id=\"session-switch-popup\"[^>]*></div>", markup);
        var strip = OpeningTag(markup, "session-switch-strip");
        Assert.Contains(" hidden", strip, StringComparison.Ordinal);
        Assert.True(markup.IndexOf("id=\"session-switch-strip\"", StringComparison.Ordinal) < markup.IndexOf("id=\"status-bar\"", StringComparison.Ordinal),
            "der Streifen steht nicht vor der Statusleiste");
        Assert.Contains("data-t=\"sessionSwitch.button.cancel\">Abbrechen</button>", markup, StringComparison.Ordinal);
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        Assert.Contains(".status-button--switch .status-value:empty", css, StringComparison.Ordinal);
        Assert.Matches(@"\.session-switch-strip\s*\{[^}]*position:\s*fixed;", css);
    }

    [Fact]
    public void Sitzungswechsel_in_main_verdrahtet()
    {
        // main.js läuft in keinem Test – Prüfung am Quelltext: Bereich sessionSwitch an createPageEntry, beide Nachrichten des Hosts,
        // gegenseitige Sperren mit Schalter und Diktat-Knopf (über isRunning()), Zeit in Unix-Millisekunden.
        var main = Read("js", "main.js");
        Assert.Contains("import { createSessionSwitch } from './session-switch.js';", main, StringComparison.Ordinal);
        Assert.Contains("sessionSwitch: sessionSwitchTexts", main, StringComparison.Ordinal);
        Assert.Contains("button: byId('status-switch'),", main, StringComparison.Ordinal);
        Assert.Contains("popup: byId('session-switch-popup'),", main, StringComparison.Ordinal);
        Assert.Contains("strip: byId('session-switch-strip'),", main, StringComparison.Ordinal);
        Assert.Contains("bridge.on('session-switch', message => sessionSwitch.applyState(message));", main, StringComparison.Ordinal);
        Assert.Contains("bridge.on('session-switch-run', message => sessionSwitch.applyRun(message));", main, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(main, Regex.Escape("sessionSwitchRunning: () => sessionSwitch !== null && sessionSwitch.isRunning(),")).Count);
        Assert.Contains("otherRunning: () => modelSwitch.isRunning() || voiceButton.isRunning(),", main, StringComparison.Ordinal);
        Assert.Contains("now: () => Date.now(),", main, StringComparison.Ordinal);
    }

    [Fact]
    public void Diktat_Knopf_in_main_verdrahtet()
    {
        // main.js läuft in keinem Test – Prüfung am Quelltext: Knopf, Pfeil, Menü und Grund an createVoiceButton; session-state,
        // exit und „Neu starten“ wie beim Schalter; Schalter und Knopf sperren sich gegenseitig über isRunning() (voiceButton
        // entsteht nach dem Schalter, dessen Sperre fragt ihn erst, wenn es ihn gibt).
        var main = Read("js", "main.js");
        Assert.Contains("import { createVoiceButton } from './voice-button-view.js';", main, StringComparison.Ordinal);
        Assert.Contains("{ button: byId('status-voice'), menuButton: byId('status-voice-menu'), menu: byId('voice-menu'), reason: byId('voice-menu-reason') },", main, StringComparison.Ordinal);
        Assert.Contains("switchRunning: () => modelSwitch.isRunning(),", main, StringComparison.Ordinal);
        Assert.Contains("otherRunning: () => voiceButton !== null && voiceButton.isRunning(),", main, StringComparison.Ordinal);
        Assert.Contains("bridge.on('session-state', message => voiceButton.setSessionState(message));", main, StringComparison.Ordinal);
        Assert.Contains("voiceButton.claudeExited();", main, StringComparison.Ordinal);
        Assert.Contains("voiceButton.restarted();", main, StringComparison.Ordinal);
        var declared = main.IndexOf("let voiceButton = null;", StringComparison.Ordinal);
        Assert.True(declared >= 0 && declared < main.IndexOf("const modelSwitch = createModelSwitch(", StringComparison.Ordinal),
            "voiceButton wird vor dem Schalter deklariert");
        // Kein innerHTML im neuen Modul (Code ohne Kommentare).
        var code = Regex.Replace(Regex.Replace(Read("js", "voice-button-view.js"), @"/\*.*?\*/", "", RegexOptions.Singleline), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
        Assert.Contains("export function createVoiceButton", code, StringComparison.Ordinal);
        foreach (var banned in new[] { "innerHTML", "insertAdjacentHTML", "outerHTML", "bridge.send('input'", "postMessage" })
            Assert.DoesNotContain(banned, code, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(code, @"bridge\.send\("));
        Assert.Contains("bridge.send('voice-button-mode', { mode: next });", code, StringComparison.Ordinal);
        // Die Sperre folgt Claudes Ausgabe – terminal.js meldet jede verarbeitete Ausgabe
        // (term.onWriteParsed), der Knopf drosselt selbst.
        Assert.Matches(@"onOutput\(listener\) \{\s*const subscription = term\.onWriteParsed\(", Read("js", "terminal.js"));
        Assert.Contains("terminal.onOutput(", code, StringComparison.Ordinal);
    }

    // ---------- Fenster „Aufgaben“ ----------

    [Fact]
    public void Aufgabenseite_CSP_wie_index_und_ein_Modul()
    {
        // Wie agents.html: dieselbe Content-Security-Policy wie die Startseite (Zeichen für Zeichen, auch das ganze Meta-Tag),
        // markdown-it und Prism als klassische Skripte (Ergebnis eines Laufs als Markdown, markdown-dom.js), dann genau ein Modul
        // js/tasks-main.js; keine Inline-Skripte, keine Ereignisattribute, kein color-scheme-Meta, kein xterm.js (es gibt hier
        // kein Terminal: nichts aus diesem Fenster erreicht Claude), keine Vorschau, kein data-pointer-focus; Stile tokens,
        // cockpit, markdown-detail, tasks in dieser Folge.
        static string Tag(string html) =>
            Regex.Match(html, """<meta\s+http-equiv="Content-Security-Policy"\s+content="[^"]*">""", RegexOptions.Singleline).Value;
        var html = Read("tasks.html");
        Assert.Equal(CspOf(Read("index.html")), CspOf(html));
        Assert.NotEqual("", Tag(html));
        Assert.Equal(Tag(Read("index.html")), Tag(html));
        var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.Single(Regex.Matches(code, "type=\"module\""));
        Assert.Matches("<script type=\"module\" src=\"js/tasks-main.js\"></script>\\s*</head>", code);
        Assert.DoesNotMatch(@"<script\b[^>]*>\s*[^<\s]", html);
        var tags = Regex.Matches(code, "<[a-zA-Z][^>]*>");
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.DoesNotMatch(@"\son[a-z]+\s*=", tag.Value));
        Assert.Contains("<html lang=\"de\" data-surface=\"cockpit\">", html, StringComparison.Ordinal);
        Assert.Contains("<title data-t=\"tasksPage.head.title\">Aufgaben – Claude Cockpit</title>", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("""<meta[^>]+name\s*=\s*["']color-scheme["']""", code);
        var links = Regex.Matches(html, """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["css/tokens.css", "css/cockpit.css", "css/markdown-detail.css", "css/tasks.css"], links);
        foreach (var banned in new[] { "xterm", "data-pointer-focus", "css/preview", "<iframe" })
            Assert.DoesNotContain(banned, code, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Aufgabenseite_hat_alle_Elemente_der_Seitenlogik()
    {
        // tasks-page.js holt diese Elemente über ihre id. Echte Knöpfe mit type="button"; die Liste ist ein Baum (role="tree",
        // Zeilen baut die Seite), das Detail ein fokussierbarer Rollbereich; das Formular und die eigene Rückfrage
        // starten verborgen (nie confirm(), der Viewer zeigt keine Dialoge des Browsers).
        var html = Read("tasks.html");
        foreach (var id in new[] { "app", "tk-head", "tk-new", "tk-runner", "tk-runner-note", "banners", "tk-left", "tk-warnings", "tk-empty",
                                   "tk-list-scroll", "tk-tree", "tk-detail", "tk-foot", "tk-run-now", "tk-edit", "tk-pause", "tk-delete",
                                   "tk-stop", "tk-keys", "tk-form", "tk-confirm", "tk-confirm-title", "tk-confirm-text", "tk-confirm-yes",
                                   "tk-confirm-no" })
            OpeningTag(html, id);
        foreach (var id in new[] { "tk-new", "tk-run-now", "tk-edit", "tk-pause", "tk-delete", "tk-stop", "tk-confirm-yes", "tk-confirm-no" })
        {
            var tag = OpeningTag(html, id);
            Assert.StartsWith("<button", tag, StringComparison.Ordinal);
            Assert.Contains("type=\"button\"", tag, StringComparison.Ordinal);
        }
        Assert.Equal("<div class=\"tk-app\" id=\"app\">", OpeningTag(html, "app"));
        Assert.Equal("<div class=\"banner-stack wb-winnotes\" id=\"banners\" aria-live=\"polite\">", OpeningTag(html, "banners"));
        var tree = OpeningTag(html, "tk-tree");
        Assert.Contains("role=\"tree\"", tree, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Aufgaben und Läufe\"", tree, StringComparison.Ordinal);
        Assert.Matches(@"<ul[^>]*id=""tk-tree""[^>]*>\s*</ul>", html);
        var detail = OpeningTag(html, "tk-detail");
        Assert.Contains("tabindex=\"0\"", detail, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Detail\"", detail, StringComparison.Ordinal);
        Assert.Contains("role=\"status\"", OpeningTag(html, "tk-runner"), StringComparison.Ordinal);
        foreach (var id in new[] { "tk-runner-note", "tk-warnings", "tk-empty", "tk-form", "tk-confirm" })
            Assert.Matches(@"\shidden[\s>]", OpeningTag(html, id));
        var confirm = OpeningTag(html, "tk-confirm");
        Assert.Contains("role=\"alertdialog\"", confirm, StringComparison.Ordinal);
        Assert.Contains("aria-modal=\"true\"", confirm, StringComparison.Ordinal);
        Assert.Contains("aria-labelledby=\"tk-confirm-title\"", confirm, StringComparison.Ordinal);
        Assert.Contains("aria-describedby=\"tk-confirm-text\"", confirm, StringComparison.Ordinal);
        // Folge im Fluss: Kopf, Hinweis ohne Ausführer, Hinweiszeile, Spalten, Fuß.
        var at = new[] { "id=\"tk-head\"", "id=\"tk-runner-note\"", "id=\"banners\"", "class=\"tk-body wb-winpanel\"", "id=\"tk-foot\"" }
            .Select(marker => html.IndexOf(marker, StringComparison.Ordinal)).ToList();
        Assert.All(at, i => Assert.True(i >= 0, "Teil der Seite fehlt"));
        Assert.Equal(at.OrderBy(i => i), at);
        // jetzt starten, bearbeiten, pausieren, stoppen, dann (abgesetzt) löschen.
        var actions = Regex.Match(html, "<div class=\"tk-actions\"[^>]*>(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        var order = new[] { "tk-run-now", "tk-edit", "tk-pause", "tk-stop", "tk-delete" }
            .Select(id => actions.IndexOf($"id=\"{id}\"", StringComparison.Ordinal)).ToList();
        Assert.All(order, i => Assert.True(i >= 0, "Knopf fehlt bei den Aktionen"));
        Assert.Equal(order.OrderBy(i => i), order);
    }

    [Fact]
    public void Aufgabenseite_Kopf_und_Fuss()
    {
        // Kopf als wb-winhead mit Titel, Ausführer als Unterzeile und der gefüllten Hauptaktion rechts;
        // das Panel trägt Liste und rechte Spalte (Detail, darunter die Knöpfe); der Fuß trägt nur die Tasten als kbd.wb-kbd mit Wort.
        var html = Read("tasks.html");
        var head = OpeningTag(html, "tk-head");
        Assert.StartsWith("<header", head, StringComparison.Ordinal);
        Assert.Contains("wb-winhead", head, StringComparison.Ordinal);
        Assert.Contains("<h1 class=\"wb-winhead__title\" data-t=\"tasksPage.head.heading\">Aufgaben</h1>", html, StringComparison.Ordinal);
        var runner = OpeningTag(html, "tk-runner");
        Assert.Contains("wb-winhead__sub", runner, StringComparison.Ordinal);
        Assert.Contains("role=\"status\"", runner, StringComparison.Ordinal);
        var headHtml = Regex.Match(html, "<header[^>]*id=\"tk-head\"[^>]*>(.*?)</header>", RegexOptions.Singleline).Groups[1].Value;
        var actionsInHead = Regex.Match(headHtml, "<div class=\"wb-winhead__actions\">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        var create = OpeningTag(actionsInHead, "tk-new");
        Assert.Contains("button--primary", create, StringComparison.Ordinal);
        Assert.Contains(">Neue Aufgabe</button>", actionsInHead, StringComparison.Ordinal);
        Assert.Contains("button--primary", OpeningTag(html, "tk-run-now"), StringComparison.Ordinal);
        Assert.Contains("button--danger", OpeningTag(html, "tk-delete"), StringComparison.Ordinal);
        Assert.Contains(">Bearbeiten</button>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Ändern<", html, StringComparison.Ordinal);
        // Rechte Spalte: Detail vor den Knöpfen, beide darin.
        var rightAt = html.IndexOf("<div class=\"tk-right\">", StringComparison.Ordinal);
        var detailAt = html.IndexOf("id=\"tk-detail\"", StringComparison.Ordinal);
        var actionsAt = html.IndexOf("class=\"tk-actions\"", StringComparison.Ordinal);
        var footAt = html.IndexOf("id=\"tk-foot\"", StringComparison.Ordinal);
        Assert.True(rightAt >= 0 && detailAt > rightAt && actionsAt > detailAt && footAt > actionsAt, "Detail vor den Knöpfen, beide in .tk-right vor dem Fuß");
        var foot = Regex.Match(html, "<footer[^>]*id=\"tk-foot\"[^>]*>(.*?)</footer>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("wb-winfoot", OpeningTag(html, "tk-foot"), StringComparison.Ordinal);
        Assert.DoesNotContain("<button", foot, StringComparison.Ordinal);
        Assert.Equal(5, Regex.Matches(foot, "<kbd class=\"wb-kbd\"[ >]").Count);
        Assert.Contains("title=\"", OpeningTag(foot, "tk-keys"), StringComparison.Ordinal);
        // das Symbol im Kopf setzt tasks-main.js in den leeren Platz.
        Assert.Contains("<span class=\"wb-winhead__icon\" id=\"tk-head-icon\"></span>", headHtml, StringComparison.Ordinal);
        Assert.Contains("setIcon(entry.byId('tk-head-icon'), 'tasks', { size: 'head' });", Read("js/tasks-main.js"), StringComparison.Ordinal);
    }

    [Fact]
    public void Aufgabenformular_Auswahlfeld_Chips_und_Kontrastmodus()
    {
        // Der Rahmen des Auswahlfelds ist so breit wie das Feld (als Kind eines Rasters sonst gestreckt, der Pfeil stünde
        // daneben); gewählte Chips tragen einen Strich und fette Schrift, nicht nur Farbe; Chips 24 px, Textknöpfe 28 px trotz .tk-app .button.
        var css = StyleSheets().Single(s => s.Name == "tasks.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).First(m => Regex.Replace(m.Groups[1].Value.Trim(), "\\s+", " ") == selector).Groups[2].Value;
        var wrap = RuleOf(".tk-fselect-wrap");
        foreach (var part in new[] { "display: grid;", "justify-self: start;", "width: fit-content;" })
            Assert.Contains(part, wrap, StringComparison.Ordinal);
        var chip = RuleOf(".tk-fchip[aria-pressed=\"true\"]");
        Assert.Contains("box-shadow: inset 0 -2px 0 var(--wb-accent);", chip, StringComparison.Ordinal);
        Assert.Contains("font-weight: 600;", chip, StringComparison.Ordinal);
        Assert.Contains("height: 24px;", RuleOf(".tk-app .tk-fchip"), StringComparison.Ordinal);
        Assert.Contains("height: var(--wb-control-height-compact);", RuleOf(".tk-app .tk-fsmall"), StringComparison.Ordinal);
        // Kontrastmodus wie in der Zentrale: gewählte Wochentage und ungültige Felder bleiben erkennbar.
        var forced = css[css.LastIndexOf("@media (forced-colors: active)", StringComparison.Ordinal)..];
        Assert.Matches("\\.tk-fday:has\\(> input:checked\\) \\{[^}]*background: Highlight;[^}]*forced-color-adjust: none;", forced);
        Assert.Matches("\\.tk-ftext\\[aria-invalid=\"true\"\\] \\{[^}]*border-width: 2px;", forced);
        // Das Fenster übergibt die Option der Auswahlfelder und das Glas der Rückfrage.
        Assert.Contains("look: { selectIcon: true, confirmClass: 'wb-glass' }", Read("js/tasks-main.js"), StringComparison.Ordinal);
    }

    [Fact]
    public void Aufgabenfenster_gesperrtes_Loeschen_Klickziel_und_Fokus_im_Kontrastmodus()
    {
        // gesperrtes „Löschen …“ füllt sich unter der Maus nicht, der Pfeil einer Aufgabe ist 24 × 24,
        // im Kontrastmodus sieht der Fokus auf der gewählten Zeile anders aus als die Auswahl.
        var css = StyleSheets().Single(s => s.Name == "tasks.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).First(m => Regex.Replace(m.Groups[1].Value.Trim(), "\\s+", " ") == selector).Groups[2].Value;
        Assert.Contains("background: transparent;", RuleOf(".tk-app .tk-actions .button--danger[aria-disabled=\"true\"]:hover, .tk-app .tk-actions .button--danger[aria-disabled=\"true\"]:active"), StringComparison.Ordinal);
        Assert.Contains("width: 24px;", RuleOf(".tk-twisty"), StringComparison.Ordinal);
        Assert.Contains("height: 24px;", RuleOf(".tk-twisty"), StringComparison.Ordinal);
        Assert.Contains("outline-width: 4px;", RuleOf(".tk-item[aria-selected=\"true\"]:focus-visible"), StringComparison.Ordinal);
    }

    [Fact]
    public void Abzeichen_der_Listenzeile_darf_schrumpfen()
    {
        // „von Claude · Mo 16.11. 18:30“ neben dem Termin drängte Name und Takt aus der schmalen Liste.
        var css = StyleSheets().Single(s => s.Name == "tasks.css").Css;
        var flag = Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == ".tk-task__flag").Groups[2].Value;
        foreach (var part in new[] { "flex: 0 1 auto;", "min-width: 0;", "overflow: hidden;", "text-overflow: ellipsis;", "white-space: nowrap;" })
            Assert.Contains(part, flag, StringComparison.Ordinal);
    }

    [Fact]
    public void Aufgabenseite_unsichtbar_vor_dem_Farbschema_und_Dokument_rollt_nie()
    {
        // Wie archive.html: ohne data-theme unsichtbar; .tk-app schneidet ab, ohne selbst zu rollen; gerollt wird nur in der
        // Liste und im Detail (scrollWithin), in der Liste ohne Scroll-Anchoring; die Hinweiszeile im Fluss; Zustandsfarben nur
        // aus den Tokens der Zustände (Symbol, Text und Farbe), Kontrastmodus mit eigenem Block.
        var css = StyleSheets().Single(s => s.Name == "tasks.css").Css;
        Assert.Matches(@"html:not\(\[data-theme\]\)\s+\.tk-app\s*\{\s*visibility:\s*hidden;", css);
        string RuleOf(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var app = RuleOf(".tk-app");
        Assert.Contains("height: 100%;", app, StringComparison.Ordinal);
        Assert.Contains("position: relative;", app, StringComparison.Ordinal);
        Assert.Contains("overflow: clip;", app, StringComparison.Ordinal);
        var list = RuleOf(".tk-list-scroll");
        Assert.Contains("overflow: auto;", list, StringComparison.Ordinal);
        Assert.Contains("overflow-anchor: none;", list, StringComparison.Ordinal);
        Assert.Contains("overflow: auto;", RuleOf(".tk-detail"), StringComparison.Ordinal);
        foreach (var (tone, token) in new[] { ("done", "--wb-state-done"), ("running", "--wb-state-running"), ("waiting", "--wb-state-waiting"),
                     ("warn", "--wb-warn"), ("error", "--wb-error"), ("stopped", "--wb-state-ended"), ("idle", "--wb-state-idle") })
            Assert.Contains(Rule().Matches(css), m => m.Groups[1].Value.Contains($"[data-tone=\"{tone}\"]", StringComparison.Ordinal)
                && m.Groups[2].Value.Contains($"color: var({token});", StringComparison.Ordinal));
        Assert.Single(ForcedColorBlocks(css));
    }

    [Fact]
    public void Index_html_enthaelt_Knopf_Archiv_vor_Agentenfenster()
    {
        // #status-archive ist ein Umschaltknopf (aria-pressed) mit Symbol „🗄“ (aria-hidden) und
        // Text „Archiv“, direkt vor „Agentenfenster“ (hinter „Agenten“). Nicht in agents.html.
        var html = Read("index.html");
        var button = OpeningTag(html, "status-archive");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        foreach (var attr in new[] { "type=\"button\"", "class=\"status-button status-button--archive\"", "aria-pressed=\"false\"" })
            Assert.Contains(attr, button, StringComparison.Ordinal);
        var element = Regex.Match(html, "<button[^>]*id=\"status-archive\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        Assert.True(element.Success, "button#status-archive fehlt");
        Assert.Matches(MarkSpan, element.Groups[1].Value);
        Assert.Contains("<span class=\"status-value\" data-t=\"statusBar.labels.archive\">Archiv</span>", element.Groups[1].Value, StringComparison.Ordinal);
        // Platz für das Warnsymbol (aria-hidden, startet hidden) und der verborgene Sprechtext.
        Assert.Contains("<span class=\"status-alert\" aria-hidden=\"true\" hidden></span>", element.Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("<span class=\"status-alert-text visually-hidden\"></span>", element.Groups[1].Value, StringComparison.Ordinal);
        var footer = Regex.Match(html, "<footer[^>]*id=\"status-bar\"[^>]*>(.*?)</footer>", RegexOptions.Singleline);
        var buttons = Regex.Matches(footer.Groups[1].Value, "<button\\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Contains("id=\"status-archive\"", buttons[^6], StringComparison.Ordinal);
        Assert.Contains("id=\"status-agent-window\"", buttons[^5], StringComparison.Ordinal);
        Assert.DoesNotContain("status-archive", Read("agents.html"), StringComparison.Ordinal);
    }

    [Fact]
    public void Mausklick_setzt_den_Fokus_nur_in_Detailansicht_und_Auswahl()
    {
        var html = Read("index.html");
        Assert.Contains("data-pointer-focus=\"take\"", OpeningTag(html, "agent-detail"), StringComparison.Ordinal);
        Assert.Contains("data-pointer-focus=\"take\"", OpeningTag(html, "model-picker"), StringComparison.Ordinal);
        Assert.Contains("data-pointer-focus=\"take\"", OpeningTag(html, "editor-choice"), StringComparison.Ordinal);
        Assert.Contains("data-pointer-focus=\"take\"", OpeningTag(html, "git-panel"), StringComparison.Ordinal);
        Assert.Contains("data-pointer-focus=\"take\"", OpeningTag(html, "close-background"), StringComparison.Ordinal);
        Assert.Contains("data-pointer-focus=\"take\"", OpeningTag(html, "voice-menu"), StringComparison.Ordinal);
        Assert.DoesNotContain("data-pointer-focus", OpeningTag(html, "status-voice"), StringComparison.Ordinal);
        Assert.DoesNotContain("data-pointer-focus", OpeningTag(html, "status-voice-menu"), StringComparison.Ordinal);
        // „◈ Zentrale“ nimmt dem Terminal mit der Maus den Fokus nicht, wie seine Nachbarn.
        Assert.DoesNotContain("data-pointer-focus", OpeningTag(html, "status-central"), StringComparison.Ordinal);
        Assert.DoesNotContain("data-pointer-focus", OpeningTag(html, "exit-panel"), StringComparison.Ordinal);
        var markup = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.Contains("data-pointer-focus=\"take\"", OpeningTag(html, "session-switch-popup"), StringComparison.Ordinal);
        Assert.DoesNotContain("data-pointer-focus", OpeningTag(html, "status-switch"), StringComparison.Ordinal);
        Assert.Equal(8, Regex.Matches(markup, "data-pointer-focus=").Count);
        Assert.DoesNotContain("data-pointer-focus", Regex.Replace(Read("agents.html"), "<!--.*?-->", "", RegexOptions.Singleline), StringComparison.Ordinal);
    }

    [Fact]
    public void Statusleiste_mit_git_und_Liste()
    {
        // #status-git ist ein echter Knopf mit Symbol und
        // Wert (startet hidden – vor der ersten Nachricht git und ohne Repository keine Anzeige), die Liste #git-panel ein
        // Dialog in .app nach der Statusleiste (die Leiste schneidet mit overflow: hidden ab), startet hidden, mit
        // data-pointer-focus="take" und tabindex -1 (Fokus
        // ohne Zeilen). Lage in cockpit.css: fest über der Statusleiste mit z-index 35, höchstens 60 % der
        // Fensterhöhe, im schmalen Fenster nie breiter als das Fenster; sie ändert die Terminalgröße nie.
        var html = Read("index.html");
        var button = OpeningTag(html, "status-git");
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        Assert.Contains("type=\"button\"", button, StringComparison.Ordinal);
        Assert.Contains("class=\"status-button status-button--git\"", button, StringComparison.Ordinal);
        Assert.Contains("aria-haspopup=\"dialog\"", button, StringComparison.Ordinal);
        Assert.Contains("aria-expanded=\"false\"", button, StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"git-panel\"", button, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", button);
        Assert.Matches("<button[^>]*id=\"status-git\"[^>]*>\\s*<span class=\"status-symbol\" aria-hidden=\"true\"></span>\\s*"
            + "<span class=\"status-value\"></span>\\s*"
            + "<span class=\"wb-count\" aria-hidden=\"true\" hidden></span>\\s*"
            + "<span class=\"status-git-arrows\" aria-hidden=\"true\" hidden></span>\\s*</button>", html);

        var panel = OpeningTag(html, "git-panel");
        Assert.StartsWith("<div", panel, StringComparison.Ordinal);
        Assert.Contains("class=\"git-panel wb-glass\"", panel, StringComparison.Ordinal);
        Assert.Contains("role=\"dialog\"", panel, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Nicht committete Dateien\"", panel, StringComparison.Ordinal);
        Assert.Contains("data-pointer-focus=\"take\"", panel, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"-1\"", panel, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", panel);
        Assert.Matches("<div[^>]*id=\"git-panel\"[^>]*>\\s*</div>", html);
        var footerEnd = html.IndexOf("</footer>", StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"git-panel\"", StringComparison.Ordinal) > footerEnd, "#git-panel steht nicht nach der Statusleiste");
        Assert.True(html.IndexOf("id=\"git-panel\"", StringComparison.Ordinal) > html.IndexOf("id=\"model-picker\"", StringComparison.Ordinal),
            "#git-panel steht nicht nach #model-picker");

        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".git-panel").Groups[2].Value;
        Assert.Contains("position: fixed;", rule, StringComparison.Ordinal);
        // über Griff (20) und Ziehlinie (30) der Seitenleiste, unter dem Dialog „Öffnen mit …“ (40).
        Assert.Contains("z-index: 35;", rule, StringComparison.Ordinal);
        Assert.Contains("bottom: calc(var(--status-bar-height) + var(--space-half));", rule, StringComparison.Ordinal);
        Assert.Contains("max-height: 60vh;", rule, StringComparison.Ordinal);
        Assert.Contains("max-width: min(560px, calc(100vw - var(--space-2)));", rule, StringComparison.Ordinal);
    }

    [Fact]
    public void Kontextmenü_fest_über_Liste_und_Schublade()
    {
        // context-menu.js hängt div.context-menu ans Ende von body (kein
        // Markup in den Seiten). Lage in cockpit.css fest mit
        // z-index 38 – über der git-Liste (35), die es aus ihren Zeilen öffnet, unter dem Dialog „Öffnen mit …“ (40).
        // Im Kontrastmodus eigener Rand und Fokus (Systemfarben); die Zeile des offenen Menüs markiert files.css.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rule = Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == ".context-menu").Groups[2].Value;
        Assert.Contains("position: fixed;", rule, StringComparison.Ordinal);
        Assert.Contains("z-index: 38;", rule, StringComparison.Ordinal);
        var forced = ForcedColorBlocks(css);
        Assert.Contains(forced, b => b.Contains(".context-menu", StringComparison.Ordinal) && b.Contains("CanvasText", StringComparison.Ordinal));
        var files = StyleSheets().Single(s => s.Name == "files.css").Css;
        Assert.Contains("[data-menu-open=\"true\"]", files, StringComparison.Ordinal);
        Assert.Contains(ForcedColorBlocks(files), b => b.Contains("[data-menu-open=\"true\"]", StringComparison.Ordinal)
            && b.Contains("outline: 1px solid Highlight;", StringComparison.Ordinal));
        // Kein Markup in den Seiten: das Menü entsteht nur in context-menu.js.
        Assert.DoesNotContain("context-menu", Read("index.html"), StringComparison.Ordinal);
        Assert.DoesNotContain("context-menu", Regex.Replace(Read("agents.html"), "<!--.*?-->", "", RegexOptions.Singleline), StringComparison.Ordinal);
    }

    /// <summary>Inhalte aller Blöcke @media (forced-colors: active) eines Stylesheets.</summary>
    private static List<string> ForcedColorBlocks(string css)
    {
        var blocks = new List<string>();
        for (var at = css.IndexOf("@media (forced-colors: active)", StringComparison.Ordinal); at >= 0;
             at = css.IndexOf("@media (forced-colors: active)", at + 1, StringComparison.Ordinal))
            blocks.Add(Block(css, css.IndexOf('{', at)));
        return blocks;
    }

    [Fact]
    public void Auswahl_überlagert_das_Terminal()
    {
        // Die Auswahl liegt fest über der Statusleiste (z-index wie .overlay-top) und ändert die Terminalgröße nie;
        // der Haken zeigt den Zustand nicht nur über die Farbe.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rules = Rule().Matches(css).ToList();
        string RuleOf(string selector) =>
            rules.Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var picker = RuleOf(".model-picker");
        Assert.Contains("position: fixed;", picker, StringComparison.Ordinal);
        Assert.Contains("z-index: 10;", picker, StringComparison.Ordinal);
        Assert.Contains("bottom: calc(var(--status-bar-height) + var(--space-half));", picker, StringComparison.Ordinal);
        Assert.Contains("visibility: hidden;", RuleOf(".model-picker__check"), StringComparison.Ordinal);
        Assert.Contains("visibility: visible;", RuleOf(".model-picker__item[aria-checked=\"true\"] .model-picker__check"), StringComparison.Ordinal);
    }

    [Fact]
    public void Nutzungsbalken_stehen_rechts_in_der_Reiterleiste()
    {
        // div#usage-bars (role="group", aria-label „Nutzung“) ist das
        // letzte Kind von #view-tabs, nach dem Reiter „Terminal“; rechts angeheftet, Reiter gehen bei Platzmangel vor.
        var html = Read("index.html");
        var bar = Regex.Match(html, "<div[^>]*id=\"view-tabs\"[^>]*>(.*)</div>\\s*<div[^>]*id=\"terminal\"", RegexOptions.Singleline).Groups[1].Value;
        Assert.True(bar.Length > 0, "#view-tabs fehlt");
        Assert.True(bar.IndexOf("id=\"usage-bars\"", StringComparison.Ordinal) > bar.IndexOf("id=\"view-tab-terminal\"", StringComparison.Ordinal),
            "#usage-bars steht nach #view-tab-terminal");
        var tag = OpeningTag(html, "usage-bars");
        Assert.StartsWith("<div", tag, StringComparison.Ordinal);
        Assert.Contains("class=\"usage-bars\"", tag, StringComparison.Ordinal);
        Assert.Contains("role=\"group\"", tag, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Nutzung\"", tag, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\shidden[\s>]", tag);
        Assert.Matches("id=\"usage-bars\"[^>]*>\\s*</div>\\s*</div>\\s*<div[^>]*id=\"terminal\"", html);
        // Terminal, linker Pfeil, (Datei-Reiter), Nutzung, rechter Pfeil, Balken; die Pfeile sind keine Reiter.
        var order = new[] { "id=\"view-tab-terminal\"", "id=\"view-tabs-arrow-left\"", "id=\"view-tab-usage-root\"", "id=\"view-tabs-arrow-right\"", "id=\"usage-bars\"" }
            .Select(m => bar.IndexOf(m, StringComparison.Ordinal)).ToList();
        Assert.True(order[0] >= 0 && order.Zip(order.Skip(1), (a, b) => a < b).All(x => x), "Reihenfolge: Terminal, Pfeil links, Nutzung, Pfeil rechts, Balken");
        foreach (var id in new[] { "view-tabs-arrow-left", "view-tabs-arrow-right" })
        {
            var arrow = OpeningTag(html, id);
            Assert.StartsWith("<button", arrow, StringComparison.Ordinal);
            Assert.Contains("type=\"button\"", arrow, StringComparison.Ordinal);
            Assert.Contains("tabindex=\"-1\"", arrow, StringComparison.Ordinal);
            Assert.Contains("aria-hidden=\"true\"", arrow, StringComparison.Ordinal);
            Assert.Matches(@"\shidden[\s>]", arrow);
            Assert.DoesNotContain("role=\"tab\"", arrow, StringComparison.Ordinal);
        }

        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".usage-bars").Groups[2].Value;
        Assert.Contains("margin-left: auto;", rule, StringComparison.Ordinal);
        Assert.Contains("position: sticky;", rule, StringComparison.Ordinal);
        Assert.Contains("right: calc(-1 * var(--space-1));", rule, StringComparison.Ordinal);
        Assert.Contains("--wb-state-done:", Read("css", "tokens.css"), StringComparison.Ordinal);
    }

    [Fact]
    public void Reiterleiste_steht_immer_über_dem_Terminal()
    {
        // Die Reiterleiste ist immer da (auch ohne offene Datei),
        // das Terminal ist ab dem ersten fit() um sie kürzer und ändert seine Größe durch Reiter nie. Die Vorschau ist
        // eine deckende Ebene über dem Terminal (z-index 8, unter Schublade 9 und Überlagerungen 10); das Terminal wird
        // nie ausgeblendet (kein display: none, kein visibility: hidden).
        var html = Read("index.html");
        var main = Regex.Match(html, "<main[^>]*id=\"terminal-area\"[^>]*>(.*?)</main>", RegexOptions.Singleline);
        Assert.True(main.Success, "main#terminal-area fehlt");
        var inner = Regex.Replace(main.Groups[1].Value, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.Matches("^\\s*<div[^>]*id=\"view-tabs\"", inner);
        var bar = OpeningTag(html, "view-tabs");
        Assert.Contains("role=\"tablist\"", bar, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\shidden[\s>]", bar);
        var terminalTab = OpeningTag(html, "view-tab-terminal");
        Assert.StartsWith("<button", terminalTab, StringComparison.Ordinal);
        Assert.Contains("type=\"button\"", terminalTab, StringComparison.Ordinal);
        Assert.Contains("role=\"tab\"", terminalTab, StringComparison.Ordinal);
        Assert.Contains("aria-selected=\"true\"", terminalTab, StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"terminal\"", terminalTab, StringComparison.Ordinal);
        var tabs = Regex.Match(inner, "<div[^>]*id=\"view-tabs\"[^>]*>(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("id=\"view-tab-terminal\"", tabs, StringComparison.Ordinal);
        Assert.Contains("id=\"view-tab-badge\"", tabs, StringComparison.Ordinal);
        Assert.Contains("id=\"view-tab-badge-text\"", tabs, StringComparison.Ordinal);

        var layer = OpeningTag(html, "preview-layer");
        Assert.StartsWith("<section", layer, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", layer);
        Assert.Matches("<div[^>]*id=\"terminal\"[^>]*>\\s*</div>\\s*<section[^>]*id=\"preview-layer\"[^>]*>\\s*</section>", inner);
        Assert.DoesNotContain("agent-detail", inner, StringComparison.Ordinal);

        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rules = Rule().Matches(css).ToList();
        string RuleOf(string selector) => rules.Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var host = RuleOf(".terminal-host");
        Assert.Contains("inset: var(--view-tabs-height) 0 0 0;", host, StringComparison.Ordinal);
        Assert.Contains("isolation: isolate;", host, StringComparison.Ordinal);
        Assert.Contains("height: var(--view-tabs-height);", RuleOf(".view-tabs"), StringComparison.Ordinal);
        var preview = RuleOf(".preview-layer");
        Assert.Contains("top: var(--view-tabs-height);", preview, StringComparison.Ordinal);
        Assert.Contains("z-index: 8;", preview, StringComparison.Ordinal);
        Assert.Contains("top: calc(var(--view-tabs-height) + var(--space-1));", RuleOf(".overlay-top"), StringComparison.Ordinal);
        Assert.Contains("--view-tabs-height: 32px;", Read("css", "tokens.css"), StringComparison.Ordinal);

        foreach (var (name, sheet) in StyleSheets())
        {
            foreach (Match rule in Rule().Matches(sheet))
            {
                var selector = rule.Groups[1].Value;
                if (!selector.Contains("terminal-host", StringComparison.Ordinal) && !TerminalId().IsMatch(selector))
                    continue;
                Assert.DoesNotMatch(@"display\s*:\s*none", rule.Groups[2].Value);
                Assert.DoesNotMatch(@"visibility\s*:\s*hidden", rule.Groups[2].Value);
            }
        }

        var agents = html.IndexOf("href=\"css/agents.css\"", StringComparison.Ordinal);
        var files = html.IndexOf("href=\"css/files.css\"", StringComparison.Ordinal);
        Assert.True(agents >= 0 && files > agents, "index.html lädt css/files.css nicht nach css/agents.css");
        // Reiter und Vorschau stehen in preview-pane.css, zwischen agents.css und
        // files.css (dieselbe Reihenfolge der Regeln wie vorher in files.css); das Agentenfenster lädt sie nicht.
        var pane = html.IndexOf("href=\"css/preview-pane.css\"", StringComparison.Ordinal);
        Assert.True(pane > agents && pane < files, "index.html lädt css/preview-pane.css nicht zwischen agents.css und files.css");
        Assert.DoesNotContain("css/preview-pane.css", Read("agents.html"), StringComparison.Ordinal);
        var filesCss = StyleSheets().Single(s => s.Name == "files.css").Css;
        Assert.DoesNotMatch(@"\.(view-tab|preview__|change-block|change-line|code-)", filesCss);
    }

    [Fact]
    public void Keine_Farbwerte_außerhalb_von_tokens_css()
    {
        foreach (var (name, css) in StyleSheets())
        {
            var found = ColorValue().Matches(css).Select(m => m.Value).ToList();
            Assert.True(found.Count == 0, $"{name}: Farbwerte außerhalb von tokens.css: {string.Join(", ", found)}");
        }
    }

    [Fact]
    public void Zentrale_dreht_läuft_nur_bei_aktivem_Fenster()
    {
        var css = CentralCss();
        Assert.Matches(new Regex(@":root\[data-window=""inactive""\]\s+\.wb-st--running\s+\.wb-icon--spin\s*\{\s*animation:\s*none;\s*\}"), css);
    }

    [Fact]
    public void Cockpit_Stile_ohne_Farbliterale()
    {
        // Außer tokens.css trägt kein Stylesheet ein Farbliteral – die
        // Themenblöcke tragen alle Farben (StyleSheets liefert die Stile ohne Kommentare).
        foreach (var (name, css) in StyleSheets())
            Assert.False(Regex.IsMatch(css, @"#[0-9a-fA-F]{3,8}|rgba?\(|hsla?\("), $"{name}: Farbliteral (#…, rgb(, rgba(, hsl() außerhalb von tokens.css");
    }

    [Fact]
    public void Animation_nur_für_läuft_und_aus_bei_reduzierter_Bewegung()
    {
        // Animation nur für „läuft“, abgeschaltet bei prefers-reduced-motion. „animation: none“ (auch mit
        // !important) zählt als aus.
        static bool IsOff(string value) => value.Replace("!important", "", StringComparison.Ordinal).Trim() == "none";

        var html = Read("index.html");
        var cockpit = html.IndexOf("href=\"css/cockpit.css\"", StringComparison.Ordinal);
        var agents = html.IndexOf("href=\"css/agents.css\"", StringComparison.Ordinal);
        Assert.True(cockpit >= 0 && agents > cockpit, "index.html lädt css/agents.css nicht nach css/cockpit.css");

        var sheets = StyleSheets();
        Assert.Contains(sheets, s => s.Name == "agents.css");
        foreach (var (name, css) in sheets)
        {
            // außer central*.css und dem Bereich der Grundklassen (dort hält central.css die Drehung an) steht jede
            // Regel mit animation ≠ none unter :root[data-window="active"] – im Hintergrund kostet eine Endlos-Animation dauerhaft CPU.
            var checkWindow = !name.StartsWith("central", StringComparison.Ordinal);
            var scanned = name == "cockpit.css" ? Comment().Replace(CockpitWithoutWerkbank(), "") : css;
            foreach (Match rule in Rule().Matches(scanned))
            {
                var animated = rule.Groups[2].Value.Split(';')
                    .Select(d => d.Split(':', 2))
                    .Where(p => p.Length == 2 && p[0].Trim().StartsWith("animation", StringComparison.Ordinal))
                    .Any(p => !IsOff(p[1]));
                if (!animated)
                    continue;
                if (checkWindow)
                    foreach (var selector in rule.Groups[1].Value.Split(',').Select(s => s.Trim()))
                        Assert.True(selector.StartsWith(":root[data-window=\"active\"]", StringComparison.Ordinal),
                            $"{name}: Animation unter „{selector}“ – braucht das Präfix :root[data-window=\"active\"]");
                foreach (var selector in rule.Groups[1].Value.Split(',').Select(s => s.Trim()))
                    Assert.True(selector.Contains("running", StringComparison.Ordinal),
                        $"{name}: Animation unter „{selector}“ – erlaubt nur für „läuft“ (Selektor mit running)");
            }

            if (name == "agents.css")
            {
                var spin = Rule().Matches(css).Single(m => m.Groups[2].Value.Contains("animation: wb-spin", StringComparison.Ordinal));
                Assert.Equal([":root[data-window=\"active\"] .tile[data-state=\"running\"] .wb-icon--spin", ":root[data-window=\"active\"] .tile-child[data-state=\"running\"] .wb-icon--spin"],
                    spin.Groups[1].Value.Split(',').Select(s => s.Trim()).ToArray());
                Assert.DoesNotContain("tile-running-pulse", css, StringComparison.Ordinal);
                var reduced = ReducedMotion().Matches(css).Select(m => Block(css, m.Index + m.Length - 1)).ToList();
                Assert.Contains(reduced, b => b.Contains(".tile[data-state=\"running\"] .wb-icon--spin", StringComparison.Ordinal)
                    && b.Contains(".tile-child[data-state=\"running\"] .wb-icon--spin", StringComparison.Ordinal) && AnimationNone().IsMatch(b));
            }

            Assert.DoesNotContain("tile-running-pulse", css, StringComparison.Ordinal);

            if (name == "agent-window.css")
            {
                // das Agentenfenster dreht genau drei Symbole (Laufkopf, Listenzeile, Hintergrund-Eintrag) mit
                // wb-spin; die Datei hat kein @keyframes, ihr Block für reduzierte Bewegung nennt die drei Selektoren ausdrücklich.
                string[] spinning =
                [
                    ":root[data-window=\"active\"] .aw-frame[data-state=\"running\"] .aw-run__state .wb-icon--spin",
                    ":root[data-window=\"active\"] .aw-row[data-state=\"running\"] .aw-row__state .wb-icon--spin",
                    ":root[data-window=\"active\"] .aw-bg__session[data-state=\"running\"] .aw-bg__head .wb-icon--spin",
                ];
                var spins = Rule().Matches(css).Where(m => m.Groups[2].Value.Contains("animation:", StringComparison.Ordinal)
                    && !IsOff(m.Groups[2].Value.Split(':', 2)[1].Trim().TrimEnd(';')));
                var spin = Assert.Single(spins);
                Assert.Contains("animation: wb-spin 1.6s linear infinite;", spin.Groups[2].Value, StringComparison.Ordinal);
                Assert.Equal(spinning, spin.Groups[1].Value.Split(',').Select(s => s.Trim()).ToArray());
                var reduced = ReducedMotion().Matches(css).Select(m => Block(css, m.Index + m.Length - 1)).ToList();
                Assert.Contains(reduced, b => spinning.All(s => b.Contains(s, StringComparison.Ordinal)) && AnimationNone().IsMatch(b));
                Assert.DoesNotContain("@keyframes", css, StringComparison.Ordinal);
            }

            if (name == "tasks.css")
            {
                // das Aufgabenfenster dreht genau zwei Symbole (Laufzeile, Zustand im Detailkopf) mit wb-spin;
                // die Datei hat kein @keyframes (das steht in cockpit.css), ihr Block für reduzierte Bewegung nennt beide Selektoren.
                string[] spinning =
                [
                    ":root[data-window=\"active\"] .tk-row--run[data-tone=\"running\"] .wb-icon--spin",
                    ":root[data-window=\"active\"] .tk-dstate[data-tone=\"running\"] .wb-icon--spin",
                ];
                var spins = Rule().Matches(css).Where(m => m.Groups[2].Value.Contains("animation:", StringComparison.Ordinal)
                    && !IsOff(m.Groups[2].Value.Split(':', 2)[1].Trim().TrimEnd(';')));
                var spin = Assert.Single(spins);
                Assert.Contains("animation: wb-spin 1.6s linear infinite;", spin.Groups[2].Value, StringComparison.Ordinal);
                Assert.Equal(spinning, spin.Groups[1].Value.Split(',').Select(s => s.Trim()).ToArray());
                var reduced = ReducedMotion().Matches(css).Select(m => Block(css, m.Index + m.Length - 1)).ToList();
                Assert.Contains(reduced, b => spinning.All(s => b.Contains(s, StringComparison.Ordinal)) && AnimationNone().IsMatch(b));
                Assert.DoesNotContain("@keyframes", css, StringComparison.Ordinal);
            }

            if (!css.Contains("@keyframes", StringComparison.Ordinal))
                continue;
            var blocks = ReducedMotion().Matches(css).Select(m => Block(css, m.Index + m.Length - 1)).ToList();
            Assert.True(blocks.Any(b => AnimationNone().IsMatch(b)),
                $"{name}: @keyframes ohne @media (prefers-reduced-motion: reduce) mit animation: none");
        }
    }

    [Fact]
    public void Kachel_nach_Gestaltung_C()
    {
        // Radius 8, Innenabstand oben/unten aus --tile-chrome, seitlich 10 px,
        // Teammate links 14 px mit Streifen, Auswahl = Fläche + Akzentrand, Fokusring auf dem Rand (ersetzt ihn), Kontrastmodus.
        var css = StyleSheets().Single(s => s.Name == "agents.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var tile = RuleOf(".tile");
        Assert.Contains("border-radius: var(--wb-radius-tile);", tile, StringComparison.Ordinal);
        Assert.Contains("padding: calc((var(--tile-chrome) - var(--tile-gap)) / 2 - 1px) 10px;", tile, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-card);", tile, StringComparison.Ordinal);
        Assert.Contains("border: 1px solid var(--wb-card-line);", tile, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-panel-hover);", RuleOf(".tile:hover"), StringComparison.Ordinal);
        Assert.Contains("border-color: var(--wb-state-waiting);", RuleOf(".tile[data-state=\"waiting\"]"), StringComparison.Ordinal);
        var mate = RuleOf(".tile--teammate");
        Assert.Contains("padding-left: 14px;", mate, StringComparison.Ordinal);
        Assert.Contains("box-shadow: inset 3px 0 0 var(--tile-stripe", mate, StringComparison.Ordinal);
        // Name des Teammates in der Streifenfarbe, im Kontrastmodus Systemfarbe; Abstand der Zeit per Rand.
        Assert.Contains("color: var(--tile-stripe, var(--teammate-neutral));", RuleOf(".tile--teammate .tile__name"), StringComparison.Ordinal);
        Assert.Contains("margin-left: 6px;", RuleOf(".tile__time"), StringComparison.Ordinal);
        Assert.DoesNotContain("content:", RuleOf(".tile__time"), StringComparison.Ordinal);
        // Keine Fläche, auf der der Name steht, ist --wb-control-hover.
        Assert.DoesNotContain("--wb-control-hover", css, StringComparison.Ordinal);
        var selected = RuleOf(".tile[data-selected=\"true\"]");
        Assert.Contains("background: var(--wb-selected);", selected, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--wb-accent);", selected, StringComparison.Ordinal);
        var focus = RuleOf(".tile:has(.tile__main:focus-visible)");
        Assert.Contains("outline: 2px solid var(--wb-focus);", focus, StringComparison.Ordinal);
        Assert.Contains("outline-offset: -1px;", focus, StringComparison.Ordinal);
        Assert.Contains("border-color: transparent;", focus, StringComparison.Ordinal);
        Assert.Contains("grid-template-columns: 16px minmax(0, 1fr) auto;", RuleOf(".tile__head"), StringComparison.Ordinal);
        Assert.Contains("font-variant-numeric: tabular-nums;", RuleOf(".tile__time"), StringComparison.Ordinal);
        Assert.Contains("font-family: var(--wb-font-head);", RuleOf(".tile__time"), StringComparison.Ordinal);
        var forced = ForcedColors().Matches(css).Select(m => Block(css, m.Index + m.Length - 1)).ToList();
        Assert.Contains(forced, b => b.Contains("Canvas", StringComparison.Ordinal) && b.Contains("CanvasText", StringComparison.Ordinal)
            && Regex.IsMatch(b, @"\.tile\s*\{"));
        Assert.Contains(forced, b => Regex.IsMatch(b, @"\.tile\[data-selected=""true""\]\s*\{[^}]*Highlight"));
        Assert.Contains(forced, b => Regex.IsMatch(b, @"\.tile--teammate \.tile__name\s*\{[^}]*color: CanvasText;"));
    }

    [Fact]
    public void Gruppen_und_Zeilen_28px()
    {
        // Gruppenkopf 28 px mit Wort in der Kopfschrift 600, Zeilen „fertig“ und „untätig“
        // 28 px, „untätig“ in --wb-state-idle (Symbol und Wort), Namen in --wb-text-3, Team-Rahmen Radius 10 mit Innenabstand 4 6 6 und Kopf 28 px.
        var css = StyleSheets().Single(s => s.Name == "agents.css").Css;
        string RuleOf(string selector) => Rule().Matches(css)
            .First(m => m.Groups[1].Value.Split(',').Select(x => x.Trim()).Contains(selector)).Groups[2].Value;
        Assert.Contains("min-height: 28px;", RuleOf(".tile-group__heading"), StringComparison.Ordinal);
        var label = RuleOf(".tile-group__label");
        Assert.Contains("font-family: var(--wb-font-head);", label, StringComparison.Ordinal);
        Assert.Contains("font-weight: 600;", label, StringComparison.Ordinal);
        Assert.Contains("height: 28px;", RuleOf(".tile-more"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-state-idle);", RuleOf(".tile-more--idle .tile-more__symbol"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-state-idle);", RuleOf(".tile-more--idle .tile-more__text"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-3);", RuleOf(".tile-more__names"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-state-done);", RuleOf(".tile-more__symbol.state-done"), StringComparison.Ordinal);
        var frame = RuleOf(".team-frame");
        Assert.Contains("border-radius: var(--wb-radius-card);", frame, StringComparison.Ordinal);
        Assert.Contains("padding: 4px 6px 6px;", frame, StringComparison.Ordinal);
        Assert.Contains("height: 28px;", RuleOf(".team-frame__head"), StringComparison.Ordinal);
        // der Aufgabenblock ohne Team trägt dieselbe Kastenlinie und denselben Radius wie der Team-Rahmen.
        var session = RuleOf(".task-block--session");
        Assert.Contains("border: 1px solid var(--wb-card-line);", session, StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--wb-radius-card);", session, StringComparison.Ordinal);
        // Kontrastmodus: Team-Rahmen Canvas mit 1 px CanvasText, kein Schatten.
        var forced = ForcedColors().Matches(css).Select(m => Block(css, m.Index + m.Length - 1)).ToList();
        Assert.Contains(forced, b => Regex.IsMatch(b, @"\.team-frame\s*\{[^}]*Canvas[^}]*\}") && Regex.IsMatch(b, @"\.team-frame\s*\{[^}]*1px solid CanvasText"));
        // Animation nur „läuft“: weder Gruppensymbol noch Aufgabenzeile drehen sich.
        Assert.DoesNotContain("task-row", string.Join("\n", Rule().Matches(css).Where(m => m.Groups[2].Value.Contains("animation:", StringComparison.Ordinal)).Select(m => m.Groups[1].Value)), StringComparison.Ordinal);
        Assert.DoesNotContain("tile-group", string.Join("\n", Rule().Matches(css).Where(m => m.Groups[2].Value.Contains("animation:", StringComparison.Ordinal)).Select(m => m.Groups[1].Value)), StringComparison.Ordinal);
    }

    [Fact]
    public void Detailreiter_im_pane_mit_Container()
    {
        // Die Detailreiter (Schublade und Agentenfenster, beide laden agents.css) sind
        // ein Container „detail-tabs“; unter der Schwelle zeigen nicht gewählte nur ihr Symbol, Wort und Zahl bleiben
        // sichtbar versteckt (nicht display: none). Reiter 36 px ohne Auslassungspunkte an den nicht gewählten; Abschnittskopf, Titel, Schritte nach 6.2.4.
        var css = StyleSheets().Single(s => s.Name == "agents.css").Css;
        static string Flat(string selector) => Regex.Replace(selector, "\\s+", " ").Trim();
        string RuleIn(string selector) => Rule().Matches(css).First(m => Flat(m.Groups[1].Value) == selector).Groups[2].Value;
        Assert.Contains("container: detail-tabs / inline-size;", RuleIn(".detail__tabs"), StringComparison.Ordinal);
        var query = Regex.Match(css, @"@container\s+detail-tabs\s*\(\s*max-width\s*:\s*459px\s*\)\s*\{");
        Assert.True(query.Success, "@container detail-tabs (max-width: 459px) fehlt");
        var narrow = Block(css, query.Index + query.Length - 1);
        Assert.Contains(".detail__tab[aria-selected=\"false\"] .detail__tab-label", narrow, StringComparison.Ordinal);
        Assert.Contains("clip-path: inset(50%);", narrow, StringComparison.Ordinal);
        Assert.Contains("position: absolute;", narrow, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", narrow, StringComparison.Ordinal);
        var tab = RuleIn(".detail__tab");
        Assert.Contains("height: 36px;", tab, StringComparison.Ordinal);
        Assert.DoesNotContain("text-overflow", tab, StringComparison.Ordinal);
        var selected = RuleIn(".detail__tab[aria-selected=\"true\"]");
        Assert.Contains("font-weight: 600;", selected, StringComparison.Ordinal);
        Assert.Contains("box-shadow: inset 0 -2px 0 var(--wb-accent);", selected, StringComparison.Ordinal);
        var heading = RuleIn(".detail__heading");
        Assert.Contains("font: 600 var(--wb-fs-label)/var(--wb-lh-label) var(--wb-font-head);", heading, StringComparison.Ordinal);
        Assert.DoesNotContain("letter-spacing", heading, StringComparison.Ordinal);
        var name = RuleIn(".detail__name");
        Assert.Contains("var(--wb-fs-subtitle)/var(--wb-lh-subtitle)", name, StringComparison.Ordinal);
        Assert.Contains("var(--wb-font-head)", name, StringComparison.Ordinal);
        Assert.Contains("-webkit-line-clamp: 3;", name, StringComparison.Ordinal);
        Assert.Contains("overflow-wrap: anywhere;", name, StringComparison.Ordinal);
        Assert.Contains("height: 28px;", RuleIn(".step__head"), StringComparison.Ordinal);
        Assert.Contains("contain-intrinsic-size: auto 28px;", RuleIn(".step"), StringComparison.Ordinal);
        // Befehle und Pfade der Schritte als Inline-Code (12 px, --md-code-bg).
        var code = RuleIn(".step[data-kind=\"tool\"] .step__text");
        Assert.Contains("font-family: var(--wb-font-mono);", code, StringComparison.Ordinal);
        Assert.Contains("background: var(--md-code-bg);", code, StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--wb-radius-chip);", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Keine_Grossbuchstaben_in_der_Detailansicht()
    {
        // „Auftrag“, „Arbeit“, „Ergebnis“ in Normalschreibung, in der Anzeige und im Protokoll („Protokoll kopieren“).
        foreach (var file in new[] { "agent-detail.js", "detail-format.js" })
        {
            var source = File.ReadAllText(Path.Combine(SourceWwwroot(), "js", file));
            foreach (var word in new[] { "AUFTRAG", "ARBEIT", "ERGEBNIS" })
                foreach (var quote in new[] { "'", "\"", "`" })
                    Assert.DoesNotContain(quote + word, source, StringComparison.Ordinal);
        }

        // Auch nicht als CSS: kein text-transform: uppercase an den Abschnittsköpfen (.detail__heading, .detail__section-head).
        foreach (var file in new[] { "agents.css", "markdown-detail.css" })
        {
            var css = File.ReadAllText(Path.Combine(SourceWwwroot(), "css", file));
            Assert.DoesNotMatch(@"\.detail__(heading|section-head)[^{}]*\{[^}]*text-transform\s*:\s*uppercase", css);
        }
    }

    [GeneratedRegex(@"@media\s*\(\s*forced-colors\s*:\s*active\s*\)\s*\{")]
    private static partial Regex ForcedColors();

    /// <summary>Inhalt des Blocks, dessen öffnende Klammer an <paramref name="open"/> steht (ohne die Klammern).</summary>
    private static string Block(string css, int open)
    {
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] == '{')
                depth++;
            else if (css[i] == '}' && --depth == 0)
                return css.Substring(open + 1, i - open - 1);
        }
        return css[(open + 1)..];
    }

    [Fact]
    public void Hinweise_hoechstens_560px_und_deckend()
    {
        // Im Hauptfenster ist der Stapel der Hinweise höchstens --overlay-width
        // (560 px) breit; die Karte deckt (--wb-raised, Radius 10, Rand --wb-card-line, Fehler --wb-error-line, Schatten
        // --wb-shadow-2, kein Glas); verborgene Zeilen des gefalteten Stapels nehmen keinen Platz; der Knopf „‹n› weitere“ ist
        // 24 px hoch und deckend. In den Nebenfenstern steht die Zeile in voller Breite ohne Schatten.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        Assert.Contains("max-width: var(--overlay-width);", RuleOf(".overlay-top > .banner-stack"), StringComparison.Ordinal);
        // Der Stapel fängt selbst keine Maus (sonst eine tote Fläche neben „‹n› weitere“ über dem
        // Terminal); seine Kinder – Karten und der Knopf – schon.
        Assert.Contains("pointer-events: none;", RuleOf(".overlay-top > .banner-stack"), StringComparison.Ordinal);
        Assert.Contains("pointer-events: auto;", RuleOf(".overlay-top > .banner-stack > *"), StringComparison.Ordinal);
        Assert.Contains("--overlay-width: 560px;", Read("css", "tokens.css"), StringComparison.Ordinal);
        var banner = RuleOf(".banner");
        Assert.Contains("background: var(--wb-raised);", banner, StringComparison.Ordinal);
        Assert.Contains("border: 1px solid var(--wb-card-line);", banner, StringComparison.Ordinal);
        Assert.Contains("border-radius: 10px;", banner, StringComparison.Ordinal);
        Assert.Contains("box-shadow: var(--wb-shadow-2);", banner, StringComparison.Ordinal);
        Assert.Contains("padding: 8px 6px 8px 12px;", banner, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--wb-error-line);", RuleOf(".banner[data-level=\"error\"]"), StringComparison.Ordinal);
        Assert.Contains("display: none;", RuleOf(".banner[hidden]"), StringComparison.Ordinal);
        foreach (Match rule in Rule().Matches(css))
            if (rule.Groups[1].Value.Contains("banner", StringComparison.Ordinal))
                Assert.DoesNotContain("backdrop-filter", rule.Groups[2].Value, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-info);", RuleOf(".banner__symbol"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-warn);", RuleOf(".banner[data-level=\"warn\"] .banner__symbol"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-error);", RuleOf(".banner[data-level=\"error\"] .banner__symbol"), StringComparison.Ordinal);
        var close = RuleOf(".banner__close");
        Assert.Contains("width: 28px;", close, StringComparison.Ordinal);
        Assert.Contains("height: 28px;", close, StringComparison.Ordinal);
        Assert.Contains("height: 28px;", RuleOf(".banner__action"), StringComparison.Ordinal);
        // die gefüllte Hauptaktion steht zentral (Hauptaktion_gefuellt_nur_im_Cockpit).
        Assert.DoesNotContain(Rule().Matches(css), m => m.Groups[1].Value.Trim() == ".banner__action.button--primary");
        Assert.Contains("background: transparent;", RuleOf(".banner__action.button--text"), StringComparison.Ordinal);
        var more = RuleOf(".banner__more");
        Assert.Contains("height: 24px;", more, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-raised);", more, StringComparison.Ordinal);
        Assert.Contains("align-self: flex-end;", more, StringComparison.Ordinal);

        // die vier anderen Nebenfenster tragen die Hinweiszeile als .wb-winnotes (Hinweiszeile_der_Nebenfenster).
        foreach (var (sheet, root) in new[] { ("agent-window.css", ".aw-app") })
        {
            var side = StyleSheets().Single(s => s.Name == sheet).Css;
            var shadow = Rule().Matches(side).Single(m => m.Groups[1].Value.Trim() == $"{root} > .banner-stack .banner").Groups[2].Value;
            Assert.Contains("box-shadow: none;", shadow, StringComparison.Ordinal);
            Assert.DoesNotContain("max-width", Rule().Matches(side).Single(m => m.Groups[1].Value.Trim() == $"{root} > .banner-stack").Groups[2].Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Hinweisregeln_des_Cockpits_treffen_die_Zeilen_der_Zentrale_nicht()
    {
        // Die Zentrale baut dieselben Zeilen (.banner.wb-toast) und lädt cockpit.css mit;
        // Abstände und der Hover-Filter des Cockpits stehen deshalb nur unter :not(.wb-toast), und im Kontrastmodus gibt es keinen Filter.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rules = Rule().Matches(css).Select(m => (Selector: m.Groups[1].Value.Trim(), Body: m.Groups[2].Value)).ToList();
        foreach (var bare in rules.Where(r => r.Selector is ".banner__text" or ".banner__symbol"))
            Assert.DoesNotContain("padding", bare.Body, StringComparison.Ordinal);
        var text = rules.Single(r => r.Selector == ".banner:not(.wb-toast) .banner__text");
        Assert.Contains("padding-block: 4px;", text.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(rules, r => r.Selector == ".banner__text" && r.Body.Contains("padding-block", StringComparison.Ordinal));
        // Die Karte bricht im Cockpit um (Text mindestens 260 px, Aktionen in einer zweiten Zeile rechts, ✕ oben rechts),
        // nur unter :not(.wb-toast); die bloßen Regeln der Zentrale tragen davon nichts.
        Assert.Contains("flex-wrap: wrap;", rules.Single(r => r.Selector == ".banner:not(.wb-toast)").Body, StringComparison.Ordinal);
        Assert.Contains("flex: 1 1 260px;", text.Body, StringComparison.Ordinal);
        Assert.Contains("margin-inline-start: auto;", rules.Single(r => r.Selector == ".banner:not(.wb-toast) .banner__text + .banner__action").Body, StringComparison.Ordinal);
        Assert.Contains("position: absolute;", rules.Single(r => r.Selector == ".banner:not(.wb-toast) .banner__close").Body, StringComparison.Ordinal);
        // Zwei Aktionen bleiben zusammen in der zweiten Zeile: der Text nimmt dann die ganze erste Zeile.
        Assert.Contains("flex-basis: calc(100% - 16px - var(--space-1));", rules.Single(r => r.Selector == ".banner:not(.wb-toast):has(.banner__action + .banner__action) .banner__text").Body, StringComparison.Ordinal);
        foreach (var bare in rules.Where(r => r.Selector is ".banner" or ".banner__text" or ".banner__close"))
            Assert.DoesNotContain("flex-wrap", bare.Body, StringComparison.Ordinal);
        // Hover und Kontrastmodus der gefüllten Aktion stehen zentral (Hauptaktion_gefuellt_nur_im_Cockpit);
        // die Zentrale baut ihre Hinweiszeilen nie mit .button--primary (banner-bar.js: nur im Cockpit-Aussehen).
        Assert.DoesNotContain(rules, r => r.Selector.Contains(".banner__action.button--primary", StringComparison.Ordinal));
    }

    [Fact]
    public void Fensterkopf_Grundklassen()
    {
        // Kopf, Panel und Fuß der Nebenfenster als Grundklassen der Werkbank (nur .wb-…, nur --wb-*).
        var area = WerkbankArea();
        string RuleOf(string selector) => Rule().Matches(area).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var head = RuleOf(".wb-winhead");
        foreach (var d in new[] { "height: var(--wb-winhead-height);", "background: var(--wb-bg);", "padding: 0 12px 0 16px;", "gap: 12px;", "display: flex;" })
            Assert.Contains(d, head, StringComparison.Ordinal);
        var title = RuleOf(".wb-winhead__title");
        Assert.Contains("var(--wb-font-head)", title, StringComparison.Ordinal);
        Assert.Contains("var(--wb-fs-subtitle)", title, StringComparison.Ordinal);
        Assert.Contains("var(--wb-text-2)", RuleOf(".wb-winhead__icon"), StringComparison.Ordinal);
        var sub = RuleOf(".wb-winhead__sub");
        Assert.Contains("flex: 1 1 auto;", sub, StringComparison.Ordinal);
        Assert.Contains("min-width: 0;", sub, StringComparison.Ordinal);
        Assert.Contains("margin: 0;", sub, StringComparison.Ordinal); // auch als <p> bleibt der Kopf 48 px
        Assert.Contains("var(--wb-text-3)", sub, StringComparison.Ordinal);
        var actions = RuleOf(".wb-winhead__actions");
        Assert.Contains("margin-left: auto;", actions, StringComparison.Ordinal);
        Assert.Contains("gap: 8px;", actions, StringComparison.Ordinal);
        var panel = RuleOf(".wb-winpanel");
        Assert.Contains("border-radius: var(--wb-radius-panel);", panel, StringComparison.Ordinal);
        Assert.Contains("margin: 0 10px 10px;", panel, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-panel);", panel, StringComparison.Ordinal);
        Assert.Contains("border: 1px solid var(--wb-panel-line);", panel, StringComparison.Ordinal);
        Assert.Contains("overflow: hidden;", panel, StringComparison.Ordinal);
        var foot = RuleOf(".wb-winfoot");
        Assert.Contains("height: 32px;", foot, StringComparison.Ordinal);
        Assert.Contains("padding: 0 16px;", foot, StringComparison.Ordinal);
        Assert.Contains("tabular-nums", foot, StringComparison.Ordinal);
        Assert.Contains(ForcedBlocksOf(area), b => Regex.IsMatch(b, @"\.wb-winpanel\s*\{[^}]*background:\s*Canvas;[^}]*border:\s*1px solid CanvasText;"));
    }

    [Fact]
    public void Hinweiszeile_der_Nebenfenster()
    {
        // archive, tasks, preview und usage tragen die Hinweiszeile als .wb-winnotes (eine Stelle in den
        // Grundklassen); die vier Dateien haben keine eigenen Regeln für Karte und „‹n› weitere“ mehr. agents.html behält seine.
        foreach (var page in new[] { "archive.html", "tasks.html", "preview.html", "usage.html" })
            Assert.Equal("<div class=\"banner-stack wb-winnotes\" id=\"banners\" aria-live=\"polite\">", OpeningTag(Read(page), "banners"));
        Assert.Equal("<div class=\"banner-stack\" id=\"banners\" aria-live=\"polite\">", OpeningTag(Read("agents.html"), "banners"));
        foreach (var sheet in new[] { "archive.css", "tasks.css", "preview-window.css", "usage-window.css" })
            Assert.DoesNotContain("banner-stack .banner", StyleSheets().Single(s => s.Name == sheet).Css, StringComparison.Ordinal);
        var area = WerkbankArea();
        string RuleOf(string selector) => Rule().Matches(area).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var notes = RuleOf(".wb-winnotes");
        foreach (var d in new[] { "flex: none;", "padding: 0 10px 8px;", "background: var(--wb-bg);" })
            Assert.Contains(d, notes, StringComparison.Ordinal);
        Assert.Contains("padding: 0;", RuleOf(".wb-winnotes:empty"), StringComparison.Ordinal);
        var shadow = Rule().Matches(area).Single(m => Regex.Replace(m.Groups[1].Value, "\\s+", " ").Trim() == ".wb-winnotes .banner, .wb-winnotes .banner__more");
        Assert.Contains("box-shadow: none;", shadow.Groups[2].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Hauptaktion_gefuellt_nur_im_Cockpit()
    {
        // .button--primary ist unter :root[data-surface="cockpit"] gefüllt, an einer Stelle; die Regeln unter
        // .banner__action, .exit-panel__actions und .close-background__actions entfallen; die Zentrale sieht nichts davon.
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        const string scope = ":root[data-surface=\"cockpit\"] .button--primary";
        var filled = Rule().Matches(css).Where(m => m.Groups[1].Value.Trim() == scope && m.Groups[2].Value.Contains("background: var(--wb-accent);", StringComparison.Ordinal)).ToList();
        var one = Assert.Single(filled);
        Assert.Contains("color: var(--wb-on-accent);", one.Groups[2].Value, StringComparison.Ordinal);
        static string Flat(string selector) => Regex.Replace(selector, "\\s+", " ").Trim();
        Assert.Contains("background: var(--wb-accent-hover);", Rule().Matches(css).First(m => Flat(m.Groups[1].Value) == $"{scope}:hover, {scope}:active").Groups[2].Value, StringComparison.Ordinal);
        // Gesperrt (aria-disabled) bleibt die Füllung auch unter der Maus und gedrückt: sonst gewönne die Regel von tasks.css (gleiche
        // Spezifität, später geladen) den Grund, und die Schrift --wb-on-accent stünde auf --wb-control.
        var locked = Rule().Matches(css).Single(m => Flat(m.Groups[1].Value) == $"{scope}[aria-disabled=\"true\"]:hover, {scope}[aria-disabled=\"true\"]:active").Groups[2].Value;
        Assert.Contains("background: var(--wb-accent);", locked, StringComparison.Ordinal);
        Assert.Contains(ForcedColorBlocks(css), b => Regex.IsMatch(b, @":root\[data-surface=""cockpit""\] \.button--primary\s*\{[^}]*background:\s*Highlight;[^}]*color:\s*HighlightText;"));
        foreach (var selector in new[] { ".exit-panel__actions .button--primary", ".close-background__actions .button--primary", ".banner__action.button--primary" })
            Assert.DoesNotContain(Rule().Matches(css), m => m.Groups[1].Value.Contains(selector, StringComparison.Ordinal) && m.Groups[2].Value.Contains("background", StringComparison.Ordinal));
        Assert.Contains("color: var(--wb-error);", Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ":root[data-surface=\"cockpit\"] .button--danger").Groups[2].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("data-surface=\"cockpit\"", Read("central.html"), StringComparison.Ordinal);
        foreach (var (_, sheet) in CentralSheets())
            Assert.DoesNotContain("data-surface=\"cockpit\"", sheet, StringComparison.Ordinal);
    }

    [Fact]
    public void Schrift_auf_der_Akzentflaeche_liest_on_accent()
    {
        // --wb-bg auf --wb-accent hat hell nur 4,08:1; jede Regel mit dieser Fläche und eigener Schriftfarbe
        // nimmt --wb-on-accent (Kontrast in TokenContrastTests.Werkbank geprüft).
        var rules = StyleSheets().SelectMany(s => Rule().Matches(s.Css).Select(m => (s.Name, Selector: m.Groups[1].Value.Trim(), Body: m.Groups[2].Value)))
            .Where(r => Regex.IsMatch(r.Body, @"(?<![\w-])background(-color)?:\s*var\(--wb-accent(-hover)?\)"))
            .Select(r => (r.Name, r.Selector, Color: Regex.Match(r.Body, @"(?<![\w-])color:\s*([^;]+);")))
            .Where(r => r.Color.Success)
            .ToList();
        Assert.Contains(rules, r => r.Selector == ".aw-card__button");
        foreach (var rule in rules)
            Assert.True(rule.Color.Groups[1].Value.Trim() == "var(--wb-on-accent)", $"{rule.Name}: {rule.Selector}: {rule.Color.Value}");
    }

    [GeneratedRegex(@"@media\s*\(\s*prefers-reduced-motion\s*:\s*reduce\s*\)\s*\{")]
    private static partial Regex ReducedMotion();

    [GeneratedRegex(@"animation\s*:\s*none\b")]
    private static partial Regex AnimationNone();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"([^{}]+)\{([^{}]*)\}")]
    private static partial Regex Rule();

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b|\b(?:rgba?|hsla?)\(")]
    private static partial Regex ColorValue();

    /// <summary>Selektor mit der id terminal (nicht terminal-area).</summary>
    [GeneratedRegex(@"#terminal(?![\w-])")]
    private static partial Regex TerminalId();

    [Fact]
    public void Reiterleiste_Linie_und_angehefteter_Reiter_Terminal()
    {
        var cockpit = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var pane = StyleSheets().Single(s => s.Name == "preview-pane.css").Css;
        string RuleIn(string css, string selector) =>
            Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var bar = RuleIn(cockpit, ".view-tabs");
        Assert.Contains("box-shadow: inset 0 -1px 0 var(--wb-panel-line);", bar, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-bg);", bar, StringComparison.Ordinal);
        Assert.DoesNotContain("border-bottom", bar, StringComparison.Ordinal);
        Assert.DoesNotContain("margin-bottom", RuleIn(pane, ".view-tab"), StringComparison.Ordinal);
        var terminal = RuleIn(pane, ".view-tab--terminal");
        Assert.Contains("position: sticky;", terminal, StringComparison.Ordinal);
        // Sticky misst ab der Innenkante (Innenabstand --space-1 der Leiste); ohne den Ausgleich schiene im Streifen
        // links ein gerollter Datei-Reiter durch.
        Assert.Contains("left: calc(-1 * var(--space-1));", terminal, StringComparison.Ordinal);
        Assert.Contains("z-index: 1;", terminal, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-bg);", terminal, StringComparison.Ordinal);
        Assert.Contains("box-shadow: inset 0 -1px 0 var(--wb-panel-line);", terminal, StringComparison.Ordinal);
        // Der aktive Reiter (auch „Terminal“) steht später in der Datei und setzt Fläche und Akzentlinie.
        var active = RuleIn(pane, ".view-tab--active");
        Assert.Contains("background: var(--term-background);", active, StringComparison.Ordinal);
        Assert.True(pane.IndexOf(".view-tab--active {", StringComparison.Ordinal) > pane.IndexOf(".view-tab--terminal {", StringComparison.Ordinal),
            ".view-tab--active muss nach .view-tab--terminal stehen");
    }

    [Fact]
    public void Reiterleiste_und_Nutzungsbalken_nach_Gestaltung_C()
    {
        // Reiter 29 px, gewählt 30 px mit dem Grund des Terminals und
        // dem Rand --wb-panel-line auf drei Seiten (verschmilzt mit dem Terminal), Radius 8 8 0 0, höchstens 220 px; die Pfeile
        // sind 24 × 24 und haften an den Kanten; die Balken: Spur 48 × 4 (Radius 2, --wb-track), Füllung nach Stufe, Wert in
        // Bahnschrift 12 mit tabellarischen Ziffern, „keine Angabe“ ohne Spur. Keine Übergänge.
        var cockpit = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var pane = StyleSheets().Single(s => s.Name == "preview-pane.css").Css;
        string RuleIn(string css, string selector) =>
            Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var tab = RuleIn(pane, ".view-tab");
        Assert.Contains("height: 29px;", tab, StringComparison.Ordinal);
        Assert.Contains("max-width: 220px;", tab, StringComparison.Ordinal);
        Assert.Contains("border-radius: 8px 8px 0 0;", tab, StringComparison.Ordinal);
        Assert.Contains("border-bottom: 0;", tab, StringComparison.Ordinal);
        var active = RuleIn(pane, ".view-tab--active");
        Assert.Contains("height: 30px;", active, StringComparison.Ordinal);
        Assert.Contains("background: var(--term-background);", active, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--wb-panel-line);", active, StringComparison.Ordinal);
        Assert.Contains("font-weight: 600;", active, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-accent-text);", RuleIn(pane, ".view-tab--active .view-tab__icon"), StringComparison.Ordinal);
        var close = RuleIn(pane, ".view-tab__close");
        Assert.Contains("width: 24px;", close, StringComparison.Ordinal);
        Assert.Contains("height: 24px;", close, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-3);", close, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-control-hover);", RuleIn(pane, ".view-tab__close:hover"), StringComparison.Ordinal);

        var arrow = RuleIn(cockpit, ".view-tabs__arrow");
        Assert.Contains("width: 24px;", arrow, StringComparison.Ordinal);
        Assert.Contains("height: 24px;", arrow, StringComparison.Ordinal);
        Assert.Contains("position: sticky;", arrow, StringComparison.Ordinal);
        Assert.Contains("left:", RuleIn(cockpit, ".view-tabs__arrow--left"), StringComparison.Ordinal);
        Assert.Contains("right:", RuleIn(cockpit, ".view-tabs__arrow--right"), StringComparison.Ordinal);
        // Ein sichtbarer Pfeil verschiebt nichts: negativer Rand = Breite + gap (2 px) der Leiste.
        Assert.Contains("margin-right: -26px;", RuleIn(cockpit, ".view-tabs__arrow--left"), StringComparison.Ordinal);
        Assert.Contains("margin-left: -26px;", RuleIn(cockpit, ".view-tabs__arrow--right"), StringComparison.Ordinal);
        // [hidden] blendet am Dateianfang von cockpit.css schon aus: keine eigenen Regeln dafür.
        Assert.DoesNotContain(".view-tabs__arrow[hidden]", cockpit, StringComparison.Ordinal);
        Assert.DoesNotContain(".usage-bar__track[hidden]", cockpit, StringComparison.Ordinal);
        // Überfahren (6.1.12): Hintergrund --wb-control-hover, nicht am gewählten Reiter (er behält den Terminalgrund).
        Assert.Contains("background: var(--wb-control-hover);", RuleIn(pane, ".view-tab:not(.view-tab--active):hover"), StringComparison.Ordinal);
        Assert.DoesNotContain("--wb-control-hover", RuleIn(pane, ".view-tab--active"), StringComparison.Ordinal);
        Assert.DoesNotContain("--wb-control-hover", RuleIn(pane, ".view-tab__main"), StringComparison.Ordinal);
        // Lange Rohnamen kürzen mit „…“.
        var label = RuleIn(cockpit, ".usage-bar__label");
        Assert.Contains("max-width:", label, StringComparison.Ordinal);
        Assert.Contains("overflow: hidden;", label, StringComparison.Ordinal);
        Assert.Contains("text-overflow: ellipsis;", label, StringComparison.Ordinal);

        // Der Kontrastmodus hat eine zweite Regel mit demselben Selektor (am Ende): die erste ist die der Gestaltung.
        var track = Rule().Matches(cockpit).First(m => m.Groups[1].Value.Trim() == ".usage-bar__track").Groups[2].Value;
        Assert.Contains("width: 48px;", track, StringComparison.Ordinal);
        Assert.Contains("height: 4px;", track, StringComparison.Ordinal);
        Assert.Contains("border-radius: 2px;", track, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-track);", track, StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-state-done);", RuleIn(cockpit, ".usage-bar__fill"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-accent);", RuleIn(cockpit, ".usage-bar[data-bar=\"context\"] .usage-bar__fill"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-warn);", RuleIn(cockpit, ".usage-bar[data-level=\"warn\"] .usage-bar__fill"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-error);", RuleIn(cockpit, ".usage-bar[data-level=\"high\"] .usage-bar__fill"), StringComparison.Ordinal);
        var value = RuleIn(cockpit, ".usage-bar__value");
        Assert.Contains("var(--wb-font-head)", value, StringComparison.Ordinal);
        Assert.Contains("font-variant-numeric: tabular-nums;", value, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text);", value, StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-3);", RuleIn(cockpit, ".usage-bar[data-nodata] .usage-bar__value"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-2);", RuleIn(cockpit, ".usage-bar__label"), StringComparison.Ordinal);

        foreach (var (name, css) in new[] { ("preview-pane.css", pane), ("cockpit.css", cockpit) })
        {
            foreach (var m in Regex.Matches(css, @"[^{}]*\.(view-tab|usage-bar)[^{}]*\{[^{}]*\}").Cast<Match>())
                Assert.DoesNotContain("transition", m.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Hinweise_verdecken_weder_Reiterleiste_noch_Kopfzeile_der_Vorschau()
    {
        var cockpit = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var pane = StyleSheets().Single(s => s.Name == "preview-pane.css").Css;
        string RuleIn(string css, string selector) =>
            Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        Assert.Contains("top: calc(var(--view-tabs-height) + var(--space-1));", RuleIn(cockpit, ".overlay-top"), StringComparison.Ordinal);
        Assert.Contains("top: calc(var(--view-tabs-height) + var(--preview-head-height) + var(--space-1));",
            RuleIn(cockpit, ".terminal-area:has(> .preview-layer:not([hidden])) .overlay-top"), StringComparison.Ordinal);
        Assert.Contains("top: calc(var(--view-tabs-height) + var(--preview-head-height) + var(--space-1) + var(--search-bar-height) + var(--space-1));",
            RuleIn(cockpit, ".terminal-area:has(> .preview-layer:not([hidden]) > .preview:not([hidden]) > .preview__find:not([hidden])) .overlay-top"),
            StringComparison.Ordinal);
        Assert.Contains("height: var(--preview-head-height);", RuleIn(pane, ".preview__head"), StringComparison.Ordinal);
        var find = RuleIn(pane, ".preview__find");
        Assert.Contains("top: calc(var(--preview-head-height) + var(--space-1));", find, StringComparison.Ordinal);
        Assert.Contains("height: var(--search-bar-height);", find, StringComparison.Ordinal);
        Assert.Contains("box-sizing: border-box;", find, StringComparison.Ordinal);
        var tokens = Read("css", "tokens.css");
        Assert.Contains("--preview-head-height: 32px;", tokens, StringComparison.Ordinal);
        Assert.Contains("--search-bar-height: 34px;", tokens, StringComparison.Ordinal);
    }
    [Fact]
    public void Reiter_Nutzung_steht_hinter_Terminal_und_vor_den_Balken()
    {
        // div#view-tab-usage-root.view-tab--usage (role="presentation",
        // startet hidden) mit button#view-tab-usage (role="tab", aria-controls="usage-layer", aria-selected="false", tabindex -1)
        // und ✕ steht nach dem Reiter „Terminal“ und vor #usage-bars; section#usage-layer (startet hidden) folgt auf
        // #preview-layer und liegt wie sie mit z-index 8 deckend über dem Terminal.
        var html = Read("index.html");
        var terminal = html.IndexOf("id=\"view-tab-terminal\"", StringComparison.Ordinal);
        var root = html.IndexOf("id=\"view-tab-usage-root\"", StringComparison.Ordinal);
        var bars = html.IndexOf("id=\"usage-bars\"", StringComparison.Ordinal);
        Assert.True(terminal >= 0 && terminal < root && root < bars, "Reihenfolge: Terminal, Nutzung, Balken");
        var rootTag = OpeningTag(html, "view-tab-usage-root");
        Assert.Contains("class=\"view-tab view-tab--usage\"", rootTag, StringComparison.Ordinal);
        Assert.Contains("role=\"presentation\"", rootTag, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", rootTag);
        var tab = OpeningTag(html, "view-tab-usage");
        Assert.StartsWith("<button", tab, StringComparison.Ordinal);
        Assert.Contains("role=\"tab\"", tab, StringComparison.Ordinal);
        Assert.Contains("aria-controls=\"usage-layer\"", tab, StringComparison.Ordinal);
        Assert.Contains("aria-selected=\"false\"", tab, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"-1\"", tab, StringComparison.Ordinal);
        Assert.Contains("type=\"button\"", tab, StringComparison.Ordinal);
        var close = OpeningTag(html, "view-tab-usage-close");
        Assert.Contains("class=\"view-tab__close\"", close, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Nutzung schließen\"", close, StringComparison.Ordinal);
        var layer = OpeningTag(html, "usage-layer");
        Assert.StartsWith("<section", layer, StringComparison.Ordinal);
        Assert.Matches(@"\shidden[\s>]", layer);
        Assert.True(html.IndexOf("id=\"preview-layer\"", StringComparison.Ordinal) < html.IndexOf("id=\"usage-layer\"", StringComparison.Ordinal)
                    && html.IndexOf("id=\"usage-layer\"", StringComparison.Ordinal) < html.IndexOf("class=\"overlay-top\"", StringComparison.Ordinal),
            "#usage-layer nach #preview-layer und vor den Überlagerungen");

        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".usage-layer").Groups[2].Value;
        Assert.Contains("position: absolute;", rule, StringComparison.Ordinal);
        Assert.Contains("z-index: 8;", rule, StringComparison.Ordinal);
        Assert.Contains("top: var(--view-tabs-height);", rule, StringComparison.Ordinal);
        Assert.Contains(".view-tab--usage", StyleSheets().Single(s => s.Name == "preview-pane.css").Css, StringComparison.Ordinal);
    }

    [Fact]
    public void Nutzung_in_main_verdrahtet()
    {
        // usage-open genau einmal (über views.openUsage, created), usage-close auf dem
        // Weg über onUsageClose; Balken öffnen den Reiter; Bericht und Balken füttern die Ansicht; Strg+F und die
        // Tastenerkennung kennen die Ebene der Nutzung. Am Quelltext (main.js läuft in keinem Test).
        var main = Read("js", "main.js");
        Assert.Single(Regex.Matches(main, @"bridge\.send\('usage-open'"));
        Assert.Single(Regex.Matches(main, @"bridge\.send\('usage-close'"));
        Assert.Matches(@"onUsageOpen: \(section, created\) => \{\s*if \(created\) bridge\.send\('usage-open', \{ section \}\);", main);
        Assert.Matches(@"onUsageClose: \(\) => \{\s*bridge\.send\('usage-close', \{\}\);\s*usageView\.reset\(\);", main);
        Assert.Matches(@"onOpen: target => \{[^}]*views\.openUsage\(target\);\s*\},", main);
        Assert.Contains("bridge.on('usage-report', message => usageView.update(", main, StringComparison.Ordinal);
        Assert.Contains("bridge.on('usage', message => usageView.setBars(", main, StringComparison.Ordinal);
        Assert.Contains("usageLayer.contains(ev.target) || viewTabsBar.contains(ev.target)", main, StringComparison.Ordinal);
        Assert.Contains("if (views.activeId === USAGE_TAB) usageView.focusSearch();", main, StringComparison.Ordinal);
        Assert.Contains("usage: { root: byId('view-tab-usage-root'), tab: byId('view-tab-usage'), close: byId('view-tab-usage-close'), layer: usageLayer }", main, StringComparison.Ordinal);
    }

    // ---------- Nutzungsfenster ----------

    [Fact]
    public void Nutzungsseite_CSP_wie_Archivseite_und_ein_Modul()
    {
        // Wie archive.html: dieselbe Content-Security-Policy wie die Startseite (Zeichen für Zeichen, auch das ganze Meta-Tag),
        // genau ein Modul js/usage-main.js, keine Inline-Skripte, keine Ereignisattribute, kein color-scheme-Meta, kein xterm.js,
        // markdown-it und Prism (es gibt hier kein Terminal: nichts aus diesem Fenster erreicht Claude); Stile tokens, cockpit,
        // files, usage-window in dieser Folge.
        static string Tag(string html) =>
            Regex.Match(html, """<meta\s+http-equiv="Content-Security-Policy"\s+content="[^"]*">""", RegexOptions.Singleline).Value;
        var html = Read("usage.html");
        Assert.Equal(CspOf(Read("archive.html")), CspOf(html));
        Assert.Equal(CspOf(Read("index.html")), CspOf(html));
        Assert.NotEqual("", Tag(html));
        Assert.Equal(Tag(Read("archive.html")), Tag(html));
        var scripts = Regex.Matches(html, @"<script\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(["<script type=\"module\" src=\"js/usage-main.js\">"], scripts);
        Assert.DoesNotMatch(@"<script\b[^>]*>\s*[^<\s]", html);
        var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        var tags = Regex.Matches(code, "<[a-zA-Z][^>]*>");
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.DoesNotMatch(@"\son[a-z]+\s*=", tag.Value));
        Assert.Contains("<html lang=\"de\" data-surface=\"cockpit\">", html, StringComparison.Ordinal);
        Assert.Contains("<title data-t=\"usage.page.title\">Nutzung – Claude Cockpit</title>", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("""<meta[^>]+name\s*=\s*["']color-scheme["']""", code);
        var links = Regex.Matches(html, """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["css/tokens.css", "css/cockpit.css", "css/files.css", "css/usage-window.css"], links);
        foreach (var banned in new[] { "xterm", "markdown-it", "prism", "data-pointer-focus", "css/preview" })
            Assert.DoesNotContain(banned, code, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Nutzungsseite_Grundgeruest_und_Stile()
    {
        // Wurzel div.us-app#app mit der Hinweiszeile, der Ebene der Nutzung (section.usage-layer.us-layer#usage-layer, statisch im
        // Fluss, nicht verborgen) und dem Dialog „Öffnen mit …“ (verborgen, leer, letztes Kind). usage-window.css: unsichtbar vor
        // data-theme, die Wurzel füllt das Fenster und schneidet ab (das Dokument rollt nie), die Ebene füllt den Rest; Farben nur
        // über Tokens (Keine_Farbwerte_außerhalb_von_tokens_css).
        var html = Read("usage.html");
        Assert.Equal("<div class=\"us-app\" id=\"app\">", OpeningTag(html, "app"));
        Assert.Equal("<div class=\"banner-stack wb-winnotes\" id=\"banners\" aria-live=\"polite\">", OpeningTag(html, "banners"));
        Assert.Equal("<section class=\"usage-layer us-layer wb-winpanel\" id=\"usage-layer\" aria-label=\"Nutzung\" data-t-aria-label=\"usage.page.layerLabel\">", OpeningTag(html, "usage-layer"));
        Assert.Equal("<div class=\"editor-choice\" id=\"editor-choice\" role=\"dialog\" aria-modal=\"true\" hidden>", OpeningTag(html, "editor-choice"));
        // Fensterkopf mit Symbol, „Nutzung“ und dem Platz für „Andocken“ (#usage-head-actions).
        Assert.Equal("<header class=\"us-head wb-winhead\" id=\"usage-head\">", OpeningTag(html, "usage-head"));
        Assert.Equal("<span class=\"wb-winhead__icon\" id=\"usage-head-icon\">", OpeningTag(html, "usage-head-icon"));
        Assert.Equal("<div class=\"wb-winhead__actions\" id=\"usage-head-actions\">", OpeningTag(html, "usage-head-actions"));
        Assert.Matches("""<header[^>]*id="usage-head"[^>]*>.*<h1 class="wb-winhead__title" data-t="usage.page.heading">Nutzung</h1>.*</header>""", Regex.Replace(html, @"\s+", " "));
        var app = Regex.Match(html, "<div class=\"us-app\" id=\"app\">(.*)</div>\\s*</body>", RegexOptions.Singleline);
        Assert.True(app.Success, "div.us-app fehlt");
        Assert.Matches("(?s)^\\s*<header[^>]*id=\"usage-head\"[^>]*>.*?</header>\\s*<div[^>]*id=\"banners\"[^>]*>\\s*</div>\\s*<section[^>]*id=\"usage-layer\"[^>]*>\\s*</section>\\s*"
            + "<div[^>]*id=\"editor-choice\"[^>]*>\\s*</div>\\s*$", app.Groups[1].Value);

        var css = StyleSheets().Single(s => s.Name == "usage-window.css").Css;
        Assert.Matches(@"html:not\(\[data-theme\]\)\s+\.us-app\s*\{\s*visibility:\s*hidden;", css);
        string RuleOf(string selector) => Rule().Matches(css).First(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var root = RuleOf(".us-app");
        Assert.Contains("height: 100%;", root, StringComparison.Ordinal);
        Assert.Contains("overflow: clip;", root, StringComparison.Ordinal);
        var layer = RuleOf(".us-layer");
        Assert.Contains("position: relative;", layer, StringComparison.Ordinal);
        Assert.Contains("min-height: 0;", layer, StringComparison.Ordinal);
        Assert.Contains("flex: 1 1 auto;", layer, StringComparison.Ordinal);
        Assert.Contains("background: var(--term-background);", layer, StringComparison.Ordinal); // Panel auf dem Terminalgrund
        Assert.Contains("margin-left: auto;", Rule().Matches(StyleSheets().Single(s => s.Name == "cockpit.css").Css)
            .Single(m => m.Groups[1].Value.Trim() == ".usage-dock").Groups[2].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Nutzung_abdocken_in_main_verdrahtet()
    {
        // „⧉ Abdocken“ (DOCK_OUT) und der Klick bei „abgedockt“ senden usage-undock
        // (genau zweimal, nie usage-dock – das gehört dem Fenster); die drei Nachrichten des Hosts gehen an die Leiste; der
        // Handschlag läuft über denselben Empfänger usage-docked-out.
        var main = Read("js", "main.js");
        Assert.Equal(2, Regex.Matches(main, @"bridge\.send\('usage-undock'").Count);
        Assert.DoesNotMatch(@"bridge\.send\('usage-dock'", main);
        Assert.Matches(@"dock: \{\s*\.\.\.DOCK_OUT,\s*onPress: \(\) => bridge\.send\('usage-undock', \{ section: usageView\.currentSection\(\) \}\),", main);
        Assert.Contains("onUsageUndock: section => bridge.send('usage-undock', { section }),", main, StringComparison.Ordinal);
        Assert.Contains("onUsageReset: () => usageView.reset(),", main, StringComparison.Ordinal);
        Assert.Contains("bridge.on('usage-docked-out', () => views.usageDockedOut());", main, StringComparison.Ordinal);
        Assert.Contains("bridge.on('usage-window-closed', () => views.usageWindowClosed());", main, StringComparison.Ordinal);
        Assert.Matches(@"bridge\.on\('usage-docked-in', message => views\.usageDockedIn\(message\?\.section === 'context' \? 'context' : 'top'\)\);", main);
        Assert.Single(Regex.Matches(main, @"bridge\.on\('usage-docked-out',"));
    }

    [Fact]
    public void Balkenklick_bei_abgedocktem_Reiter_legt_den_Fokus_nicht_ins_Terminal()
    {
        var main = Read("js", "main.js");
        Assert.Matches(@"onOpen: target => \{\s*(//[^\n]*\s*)?if \(views\.usageDetached\) keepFocusOnce\(\);\s*views\.openUsage\(target\);\s*\},", main);
        Assert.Matches(@"installPointerFocusGuard\(document, \{ onFocusLost: \(\) => \{\s*if \(skipFocusRestore\) return;\s*focusActiveView\(\);", main);
    }

    [Fact]
    public void Nutzungs_Rollbereich_ohne_Scroll_Anchoring()
    {
        // Chrome verschöbe scrollTop beim erzwungenen Layout von applyWanted selbst; der Wunsch endete, als hätte der Nutzer
        // gerollt. .usage-scroll gilt in beiden Seiten (usage.html lädt cockpit.css).
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rule = Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == ".usage-scroll").Groups[2].Value;
        Assert.Contains("overflow-anchor: none;", rule, StringComparison.Ordinal);
        Assert.Contains("css/cockpit.css", Read("usage.html"), StringComparison.Ordinal);
    }

    // ---------- Fenster der Anzeige claude.ai ----------

    [Fact]
    public void Fenster_der_Anzeige_mit_denselben_Sicherheitskoepfen_wie_die_Nebenseiten()
    {
        // Wie usage.html und archive.html: dieselbe Content-Security-Policy wie die Startseite (Zeichen für Zeichen, auch das ganze
        // Meta-Tag), genau ein Modul js/artifact-window.js, keine Inline-Skripte, keine Ereignisattribute, kein color-scheme-Meta,
        // kein xterm.js, markdown-it und Prism (kein Terminal: nichts aus diesem Fenster erreicht Claude), kein data-pointer-focus,
        // kein iframe; Stile tokens, cockpit,
        // files in dieser Folge.
        static string Tag(string html) =>
            Regex.Match(html, """<meta\s+http-equiv="Content-Security-Policy"\s+content="[^"]*">""", RegexOptions.Singleline).Value;
        var html = Read("artifact-window.html");
        Assert.Equal(CspOf(Read("index.html")), CspOf(html));
        Assert.Equal(CspOf(Read("usage.html")), CspOf(html));
        Assert.NotEqual("", Tag(html));
        Assert.Equal(Tag(Read("usage.html")), Tag(html));
        var scripts = Regex.Matches(html, @"<script\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(["<script type=\"module\" src=\"js/artifact-window.js\">"], scripts);
        Assert.DoesNotMatch(@"<script\b[^>]*>\s*[^<\s]", html);
        var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        var tags = Regex.Matches(code, "<[a-zA-Z][^>]*>");
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.DoesNotMatch(@"\son[a-z]+\s*=", tag.Value));
        Assert.Contains("<html lang=\"de\" data-surface=\"cockpit\">", html, StringComparison.Ordinal);
        Assert.Contains("<title data-t=\"artifacts.window.title\">claude.ai – Claude Cockpit</title>", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("""<meta[^>]+name\s*=\s*["']color-scheme["']""", code);
        var links = Regex.Matches(html, """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["css/tokens.css", "css/cockpit.css", "css/files.css"], links);
        foreach (var banned in new[] { "xterm", "markdown-it", "prism", "data-pointer-focus", "css/preview", "<iframe", "https://claude.ai" })
            Assert.DoesNotContain(banned, code, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Fenster_der_Anzeige_Grundgeruest_und_Stile()
    {
        // Kopfzeile: Titel, Zustand (Symbol und Text),
        // „Neu laden“ (startet verborgen), „Im Browser öffnen“, „Andocken“ – echte button-Elemente; Wort und Symbol setzt
        // artifact-window.js als Text. Unsichtbar vor data-theme; die Wurzel füllt das Fenster und schneidet ab (rollt nie).
        var html = Read("artifact-window.html");
        Assert.Equal("<div class=\"aw-app\" id=\"app\">", OpeningTag(html, "app"));
        Assert.Equal("<header class=\"aw-head\" id=\"aw-head\" aria-label=\"Anzeige claude.ai\" data-t-aria-label=\"artifacts.window.viewLabel\">", OpeningTag(html, "aw-head"));
        Assert.Matches("<span class=\"aw-head__title\" id=\"aw-title\">", OpeningTag(html, "aw-title"));
        Assert.Matches("<button type=\"button\" class=\"button button--primary aw-head__consent\" id=\"aw-consent\" data-t=\"artifacts.view.consent\" hidden>Weiter</button>", html);
        Assert.Matches("<button type=\"button\" class=\"button aw-head__reload\" id=\"aw-reload\" data-t=\"artifacts.view.reload\" hidden>Neu laden</button>", html);
        var browserText = Regex.Match(html, "<button type=\"button\" class=\"button aw-head__browser\" id=\"aw-browser\" data-t=\"artifacts.view.browser\">([^<]+)</button>");
        Assert.True(browserText.Success, "button#aw-browser fehlt");
        Assert.Equal("Im Browser öffnen", browserText.Groups[1].Value);
        var dockText = Regex.Match(html, "<button type=\"button\" class=\"button aw-head__dock\" id=\"aw-dock\" data-t=\"artifacts.view.dock\">([^<]+)</button>");
        Assert.True(dockText.Success, "button#aw-dock fehlt");
        Assert.Equal("Andocken", SymbolText.PlainWords(dockText.Groups[1].Value));
        Assert.Equal("Andocken", dockText.Groups[1].Value);
        // Hinweise des Hosts (verworfenes Andocken) als eine Zeile im Kopf, nach dem Zustand, vor den Knöpfen.
        Assert.Equal("<div class=\"banner-stack aw-head__banners\" id=\"banners\" aria-live=\"polite\">", OpeningTag(html, "banners"));
        Assert.True(html.IndexOf("id=\"aw-state\"", StringComparison.Ordinal) < html.IndexOf("id=\"banners\"", StringComparison.Ordinal)
            && html.IndexOf("id=\"banners\"", StringComparison.Ordinal) < html.IndexOf("id=\"aw-consent\"", StringComparison.Ordinal),
            "#banners steht zwischen Zustand und Knöpfen");
        Assert.Contains("id=\"aw-symbol\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"aw-state\"", html, StringComparison.Ordinal);

        var css = StyleSheets().Single(s => s.Name == "files.css").Css;
        Assert.Matches(@"html:not\(\[data-theme\]\)\s+\.aw-app\s*\{\s*visibility:\s*hidden;", css);
        string RuleOf(string selector) => Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var root = RuleOf(".aw-app");
        Assert.Contains("height: 100%;", root, StringComparison.Ordinal);
        Assert.Contains("overflow: clip;", root, StringComparison.Ordinal);
        Assert.Contains("height: var(--artifact-window-head-height);", RuleOf(".aw-head"), StringComparison.Ordinal);
        Assert.Matches(@"--artifact-window-head-height:\s*40px;", Read("css", "tokens.css"));
    }

    [Fact]
    public void Fenster_der_Anzeige_Kopf_einzeilig_mit_Marke_und_Laedt()
    {
        // Kopf der Schublade einzeilig mit Container artifact-head, unter 560 px nur Symbole
        // (Wort sichtbar versteckt, nie display: none); Fenster: Marke „claude.ai“, Knöpfe 28 px, „Lädt …“ dreht nur im aktiven Fenster.
        var html = Read("artifact-window.html");
        Assert.Matches("<span class=\"aw-head__brand\" id=\"aw-brand\">claude.ai</span>", html);
        Assert.DoesNotMatch("id=\"aw-brand\"[^>]*aria-hidden", html);
        Assert.True(html.IndexOf("id=\"aw-brand\"", StringComparison.Ordinal) < html.IndexOf("id=\"aw-title\"", StringComparison.Ordinal)
            && html.IndexOf("id=\"aw-tabs\"", StringComparison.Ordinal) < html.IndexOf("id=\"aw-brand\"", StringComparison.Ordinal), "Leiste, Marke, Titel");
        Assert.Equal("<span class=\"aw-head__state\" id=\"aw-state-box\">", OpeningTag(html, "aw-state-box"));

        var css = StyleSheets().Single(s => s.Name == "files.css").Css;
        string RuleOf(string selector) => Rule().Matches(css).Single(m => m.Groups[1].Value.Trim() == selector).Groups[2].Value;
        var head = RuleOf(".artifact-view__head");
        Assert.Contains("flex-wrap: nowrap;", head, StringComparison.Ordinal);
        Assert.Contains("container-name: artifact-head;", head, StringComparison.Ordinal);
        Assert.Contains("container-type: inline-size;", head, StringComparison.Ordinal);
        Assert.Contains("height: var(--artifact-window-head-height);", head, StringComparison.Ordinal);
        var at = css.IndexOf("@container artifact-head (max-width: 559px)", StringComparison.Ordinal);
        Assert.True(at >= 0, "@container artifact-head (max-width: 559px) fehlt");
        var block = Block(css, css.IndexOf('{', at));
        Assert.DoesNotContain("display: none", block, StringComparison.Ordinal);
        Assert.Contains(".artifact-view__browser .button__label", block, StringComparison.Ordinal);
        Assert.Contains(".artifact-view__undock .button__label", block, StringComparison.Ordinal);
        Assert.DoesNotContain(".artifact-view__back", block, StringComparison.Ordinal);
        Assert.Contains("width: var(--wb-control-height-compact);", block, StringComparison.Ordinal);

        Assert.Contains("height: var(--wb-control-height-compact);", RuleOf(".aw-head > .button"), StringComparison.Ordinal);
        Assert.Contains("height: var(--artifact-window-head-height);", RuleOf(".aw-head"), StringComparison.Ordinal);
        Assert.Matches(@"\.aw-head\[data-tabs=""true""\]\s+\.aw-head__brand[,\s][^{]*\{\s*display:\s*none;", css);
        Assert.Contains("cursor: pointer;", RuleOf(".artifact-view__head > .button"), StringComparison.Ordinal);
        Assert.Contains("font: inherit;", RuleOf(".artifact-view__head > .button"), StringComparison.Ordinal);

        // Drehen: nur „läuft“, nur im aktiven Fenster, aus bei reduzierter Bewegung (der Wächter der Animation bleibt unverändert).
        string[] spinning =
        [
            ":root[data-window=\"active\"] .artifact-view__loading[data-state=\"running\"] .wb-icon--spin",
            ":root[data-window=\"active\"] .aw-head__state[data-state=\"running\"] .wb-icon--spin",
        ];
        var spins = Rule().Matches(css).Where(m => m.Groups[2].Value.Contains("animation:", StringComparison.Ordinal)
            && m.Groups[2].Value.Replace("animation: none;", "", StringComparison.Ordinal).Contains("animation:", StringComparison.Ordinal));
        var spin = Assert.Single(spins);
        Assert.Contains("animation: wb-spin 1.6s linear infinite;", spin.Groups[2].Value, StringComparison.Ordinal);
        Assert.Equal(spinning, spin.Groups[1].Value.Split(',').Select(s => s.Trim()).ToArray());
        var reduced = ReducedMotion().Matches(css).Select(m => Block(css, m.Index + m.Length - 1)).ToList();
        Assert.Contains(reduced, b => spinning.All(s => b.Contains(s, StringComparison.Ordinal)) && AnimationNone().IsMatch(b));
        Assert.DoesNotContain("@keyframes", css, StringComparison.Ordinal);
        var loading = RuleOf(".artifact-view__loading");
        Assert.Contains("color: var(--wb-state-running);", loading, StringComparison.Ordinal);
        Assert.Matches(@"\.artifact-view__loading\[hidden\]\s*\{\s*display:\s*none;", css);
    }

    [Fact]
    public void Anzeige_claude_ai_in_main_verdrahtet()
    {
        // main.js läuft in keinem Test – Prüfung am Quelltext: die beiden Nachrichten des Hosts gehen an die Anzeige, banner reicht
        // showArtifact weiter, „Anzeigen“ schickt nur den Schlüssel, Strg+Klick bleibt open-link (terminal.js); alle Menüs,
        // Auswahl, git-Liste, Dialoge und die Seitenleiste melden sich bei demselben Register der Überdeckung.
        var main = Read("js", "main.js");
        Assert.Contains("bridge.on('artifact-view', message => artifactView.update(message));", main, StringComparison.Ordinal);
        Assert.Matches(@"bridge\.on\('artifact-view-focus', message => \{\s*if \(message\?\.target === 'back'\) artifactView\.focusBack\(\);\s*(?://[^\n]*\s*)?"
                       + @"if \(message\?\.target === 'reveal' && artifactView\.revealAgain\(\)\) bannerBar\.notice\(VIEW_TEXT\.alreadyOpen\);\s*\}\);", main);
        Assert.Contains("bridge.on('banner', message => bannerBar.show(message.level, message.text, message.scope, message.showArtifact, message.actions));", main, StringComparison.Ordinal);
        Assert.Matches(@"onShowArtifact: key => \{\s*bridge\.send\('artifact-view-open', \{ key \}\);\s*artifactView\.reveal\(\);\s*\},", main);
        // Öffnen aus der Liste zeigt die Schublade sofort; solange die Anzeige den Reiter belegt, gilt er nicht
        // als angesehen.
        Assert.Contains("onShow: () => artifactView.reveal(),", main, StringComparison.Ordinal);
        Assert.Contains("onCover: covered => artifactsTab.setCovered(covered),", main, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(main, @"createOverlayWatch\("));
        Assert.Equal(3, Regex.Matches(main, @"createContextMenu\(\{").Count);
        Assert.Equal(3, Regex.Matches(main, @"createContextMenu\(\{[^}]*\boverlays,", RegexOptions.Singleline).Count);
        foreach (var part in new[] { "createModelSwitch(", "createVoiceButton(", "createGitStatus(", "createEditorChoice(", "createCloseBackground(", "createSidebar(" })
        {
            var at = main.IndexOf(part, StringComparison.Ordinal);
            Assert.True(at >= 0, $"{part} fehlt");
            var call = main.Substring(at, main.IndexOf("\n\n", at, StringComparison.Ordinal) - at); // der Aufruf bis zur Leerzeile
            Assert.Contains("overlays", call, StringComparison.Ordinal);
        }
        // Kein innerHTML in den neuen Modulen (Code ohne Kommentare; die Köpfe nennen die Regel selbst).
        static string Code(string js) => Regex.Replace(Regex.Replace(js, @"/\*.*?\*/", "", RegexOptions.Singleline), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
        foreach (var module in new[] { "artifact-view.js", "artifact-window.js", "overlay-watch.js", "artifact-view-policy.js" })
        {
            var code = Code(Read("js", module));
            Assert.Contains("export function", code, StringComparison.Ordinal);
            Assert.DoesNotContain("innerHTML", code, StringComparison.Ordinal);
            Assert.DoesNotContain("insertAdjacentHTML", code, StringComparison.Ordinal);
            Assert.DoesNotContain("outerHTML", code, StringComparison.Ordinal);
        }
    }

    /// <summary>Der Code des Agentenfensters zeichnet kein Zeichen. Symbole kommen aus
    /// ICONS (icons.js); in den Codezeilen (ohne Kommentarzeilen und Blockkommentare) steht kein Zeichen aus SymbolText.Strip und
    /// keins aus der Symbolschrift (U+E000–U+F8FF). Ausnahme nur eine Zeile mit der Marke „Zeichen: Claude-Daten“ (Daten des
    /// Trackers, wie SymbolCouplingTests). Eine Zeile mit nachgestelltem Kommentar zählt als Codezeile und wird ganz geprüft.</summary>
    [Fact]
    public void Agentenfenster_zeichnet_keine_Zeichen()
    {
        var modules = new[]
        {
            "agent-window-view.js", "agents-page.js", "agent-window-keys.js", "agent-window-groups.js",
            "history-format.js", "history-tab.js", "workflow-gates.js", "background-format.js",
        };
        var hits = new List<string>();
        foreach (var module in modules)
        {
            var path = Path.Combine(SourceWwwroot(), "js", module);
            var text = File.ReadAllText(path);
            // Blockkommentare durch gleich viele Zeilenumbrüche ersetzen, damit die Zeilennummern stimmen.
            text = Regex.Replace(text, @"/\*.*?\*/", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                if (line.Contains("Zeichen: Claude-Daten", StringComparison.Ordinal)) continue;
                if (line.EnumerateRunes().Any(r => SymbolText.IsStripped(r.Value))) hits.Add($"{module}:{i + 1}");
            }
        }
        Assert.True(hits.Count == 0, "Zeichen im Code des Agentenfensters: " + string.Join(", ", hits));
        // Der Wächter ist scharf: ein Zeichen der Liste und eins der Symbolschrift gelten als Zeichen.
        Assert.True(SymbolText.IsStripped(0x25B8));
        Assert.True(SymbolText.IsStripped(0xE91F));
        Assert.False(SymbolText.IsStripped(0x2192));
    }

    /// <summary>Alte Farb-, Zustands-, Schrift- und Radiusnamen aus der Brücke von tokens.css:
    /// seit der Umbenennung lesen alle Stylesheets die --wb-* direkt. Genaue Namen (nicht --artifact-window-head-height, --usage-percent,
    /// --usage-share, --md-link, --md-code-bg, --md-font-size).</summary>
    private static readonly string[] OldTokenNames =
    [
        "color-bg", "color-surface", "color-surface-raised", "color-border", "color-border-strong", "color-field-border",
        "color-text", "color-text-soft", "color-text-muted", "color-accent", "color-focus", "color-shadow", "color-backdrop",
        "color-button", "color-button-hover", "color-button-active", "color-info-bg", "color-info-border", "color-info",
        "color-error-bg", "color-error-border", "color-error", "color-error-on-surface", "color-warn-bg", "color-warn-border",
        "color-warn", "state-running", "state-waiting", "state-done", "state-idle", "state-stopped", "state-error",
        "artifact-unseen", "color-tile", "color-tile-hover", "color-tile-border", "md-quote", "usage-track", "usage-ok",
        "usage-warn", "usage-high", "color-match", "preview-gutter", "diff-add-fg", "diff-del-fg", "diff-add-bg", "diff-del-bg",
        "diff-hunk-fg", "diff-hunk-bg", "detail-term-dim", "font-ui", "font-mono", "font-size-ui", "font-size-ui-large",
        "radius", "radius-large", "font-symbol",
    ];

    // Dazu die Präfixe, die nur alte Namen trugen, in jeder Form.
    private static Regex OldTokenName() =>
        new(@"(?<![\w-])--(?:(?:" + string.Join('|', OldTokenNames.OrderByDescending(n => n.Length).Select(Regex.Escape)) + @")(?![\w-])|(?:color|state|diff)-)");

    [Fact]
    public void Alte_Farbnamen_nur_in_der_Terminalgruppe()
    {
        // kein Stylesheet außer tokens.css nennt einen alten Namen
        // (auch nicht im Kommentar); er wird auf --wb-* gelegt. Die Terminalgruppe (--term-*, --search-*, --md-link, --md-code-bg) und die
        // Maße (--artifact-window-head-height, --usage-percent, --usage-share) sind keine alten Namen im Sinn der Tabelle.
        var root = SourceWwwroot();
        var rx = OldTokenName();
        var hits = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(root, "css"), "*.css"))
        {
            if (string.Equals(Path.GetFileName(file), "tokens.css", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (Match m in rx.Matches(File.ReadAllText(file))) hits.Add($"{Path.GetFileName(file)}: {m.Value}");
        }
        Assert.True(hits.Count == 0, "Alte Namen außerhalb von tokens.css: " + string.Join(", ", hits.Distinct().Take(20)) + $" ({hits.Count} Stellen)");
        // Der Wächter ist scharf: ganze Namen und Kurzformen; die erlaubten Maße trifft er nicht.
        foreach (var sample in new[] { "--color-bg", "--state-*", "--diff-add/-del-fg", "--radius", "var(--font-ui)" })
            Assert.Matches(rx, sample);
        Assert.DoesNotMatch(rx, "--wb-state-running --wb-diff-add --wb-radius-card");
        Assert.DoesNotMatch(rx, "--artifact-window-head-height --usage-percent --usage-share --md-link --md-code-bg --md-font-size");
    }

    [Fact]
    public void Band_der_Zentrale_ohne_fremde_Regeln()
    {
        // central.css legt im Band (.wb-band) --wb-text, --wb-accent, --wb-line usw. auf
        // die Band-Werte um. Läse eine Regel aus cockpit.css, markdown-detail.css oder preview-pane.css nach der Umbenennung --wb-* statt der
        // alten Namen und träfe sie ein Element im Band, sähe es die Band-Farben statt der Werte an :root. Das Band trägt deshalb nur
        // Klassen der Zentrale (wb-*) und .visually-hidden (ohne Farbe).
        var root = SourceWwwroot();
        var html = File.ReadAllText(Path.Combine(root, "central.html"));
        var start = html.IndexOf("<nav class=\"wb-band\"", StringComparison.Ordinal);
        var end = html.IndexOf("</nav>", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "central.html: Band fehlt");
        string Js(string module) => File.ReadAllText(Path.Combine(root, "js", module));
        // Die Knoten im Band bauen die Liste, die Treffer und in central-page.js die Hinweise und das Kontingent (drawAgentsNote bis
        // drawQuota; der Rest der Datei baut auch Teile außerhalb des Bands). Zusammengesetzte Namen (look.cls) sieht der Test nicht.
        var page = Js("central-page.js");
        var pageStart = page.IndexOf("function drawAgentsNote()", StringComparison.Ordinal);
        var pageEnd = page.IndexOf("function regionOf(", pageStart, StringComparison.Ordinal);
        Assert.True(pageStart >= 0 && pageEnd > pageStart, "central-page.js: Hinweise und Kontingent nicht gefunden");
        var notes = page[pageStart..pageEnd];
        Assert.Contains("function drawQuota(", notes);
        static bool Foreign(string c) => !c.StartsWith("wb-", StringComparison.Ordinal) && !c.StartsWith("is-", StringComparison.Ordinal) && c != "visually-hidden";
        var sources = new (string Name, IReadOnlyCollection<string> Classes)[]
        {
            ("central.html", Regex.Matches(html[start..end], "class=\"([^\"]*)\"").SelectMany(m => m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList()),
            ("central-list.js", ClassLiterals(Js("central-list.js"))),
            ("central-talks.js", ClassLiterals(Js("central-talks.js"))),
            ("central-page.js", ClassLiterals(notes)),
        };
        foreach (var (name, classes) in sources)
        {
            Assert.True(classes.Count(c => c.StartsWith("wb-", StringComparison.Ordinal)) >= 3, $"{name}: zu wenige Klassen gefunden ({classes.Count})");
            Assert.True(!classes.Any(Foreign), $"{name}: fremde Klassen im Band: " + string.Join(", ", classes.Where(Foreign).Distinct()));
        }
        Assert.Contains("wb-row__icon", sources[1].Classes);   // setClass mit Vorlage
        // Der Wächter ist scharf: ein Knopf der Hinweise mit .button fällt auf, auch in einem Ausdruck und in setClass.
        Assert.Contains("wb-linkbtn", notes);
        Assert.Contains("button", ClassLiterals(notes.Replace("wb-linkbtn", "button button--primary", StringComparison.Ordinal)).Where(Foreign));
        Assert.Equal(["wb-a", "button", "wb-b", "wb-c", "wb-d--"], ClassLiterals("el('b', { className: x === 'y' ? 'wb-a button' : `wb-b`, text: 'nein' }); setClass(n, `wb-c wb-d--${s.cls}`);"));
        // Die Regel von .visually-hidden trägt keine Farbe.
        var hidden = Rule().Matches(StyleSheets().Single(s => s.Name == "cockpit.css").Css).Single(m => m.Groups[1].Value.Trim() == ".visually-hidden").Groups[2].Value;
        Assert.DoesNotMatch(@"(?<![\w-])(color|background|border[\w-]*|outline[\w-]*|box-shadow)\s*:", hidden);
    }

    /// <summary>Klassennamen aus den Literalen von <c>className: …</c> und <c>setClass(…, …)</c> eines JS-Texts (auch in Ausdrücken mit
    /// „? :“ und Vorlagen; Vergleichswerte nach === und !== zählen nicht).</summary>
    private static List<string> ClassLiterals(string js)
    {
        var names = new List<string>();
        foreach (Match head in Regex.Matches(js, @"\bclassName:\s*|\bsetClass\(\s*[^,]+,\s*"))
        {
            var depth = 0;
            for (var i = head.Index + head.Length; i < js.Length; i++)
            {
                var c = js[i];
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}') { if (--depth < 0) break; }
                else if ((c == ',' && depth == 0) || c == ';') break;
                else if (c is '\'' or '`')
                {
                    var close = js.IndexOf(c, i + 1);
                    if (close < 0) break;
                    var compared = Regex.IsMatch(js[..i], @"[=!]==\s*$");
                    var literal = Regex.Replace(js[(i + 1)..close], @"\$\{[^}]*\}", "");
                    if (!compared) names.AddRange(literal.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                    i = close;
                }
            }
        }
        return names;
    }

    [Fact]
    public void Alte_Farbnamen_und_Bruecke_aus_tokens_css_entfernt()
    {
        // tokens.css deklariert keinen der alten Namen mehr, die gemeinsame Brücke
        // :root[data-surface][data-theme] ist entfernt, der Zusatz der Zentrale und der Block des Markdown-Rahmens stehen unverändert.
        var css = Regex.Replace(Read("css", "tokens.css"), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var declared = Regex.Matches(css, @"(?<![\w-])--(?:" + string.Join('|', OldTokenNames.OrderByDescending(n => n.Length).Select(Regex.Escape)) + @")\s*:")
            .Select(m => m.Value).Distinct().ToList();
        Assert.True(declared.Count == 0, "tokens.css deklariert noch alte Namen: " + string.Join(", ", declared));
        Assert.DoesNotMatch(@":root\[data-surface\]\[data-theme\]", css);
        Assert.Contains(
            ":root[data-surface=\"central\"][data-theme] {\n  --md-link: var(--wb-link);\n  --md-code-bg: var(--wb-code-bg);\n" +
            "  --term-background: var(--wb-code-bg);\n  --term-foreground: var(--wb-text);\n  --search-match-background: var(--wb-match);\n" +
            "  --search-active-background: var(--wb-accent);\n  --search-active-foreground: var(--wb-on-accent);\n}", css.Replace("\r\n", "\n"));
        Assert.Contains(":root[data-surface=\"central\"][data-theme]:has(> body.md) {\n  --term-background: var(--wb-panel);\n}", css.Replace("\r\n", "\n"));
        // Das Maß des Fensters der Anzeige und die Maße im Block :root bleiben.
        Assert.Contains("--artifact-window-head-height: 40px;", css);
    }
}
