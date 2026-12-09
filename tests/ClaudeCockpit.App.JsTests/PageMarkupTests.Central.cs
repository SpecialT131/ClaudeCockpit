// PageMarkupTests.Central.cs – feste Regeln der Seite der Zentrale
// Stand: 2026-12-09
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class PageMarkupTests
{
    /// <summary>central.html ohne die Schlüssel der Textmodule: data-t… entfällt, <c>&lt;span data-t="…"&gt;Text&lt;/span&gt;</c>
    /// wird zu „Text“. Die deutschen Wörter und der Aufbau des Markups bleiben so Zeichen für Zeichen gleich; die Schlüssel selbst prüft
    /// <see cref="Zentrale_Texte_ueber_data_t"/> und TextModuleTests.</summary>
    private static string CentralPlain()
    {
        var html = Read("central.html");
        html = Regex.Replace(html, @"<span data-t=""[^""]*"">([^<]*)</span>", "$1");
        return Regex.Replace(html, @"\sdata-t(?:-[a-z-]+)?=""[^""]*""", "");
    }

    [Fact]
    public void Zentrale_Texte_ueber_data_t()
    {
        var html = Read("central.html");
        foreach (var part in new[]
        {
            "<title data-t=\"central.head.title\">Zentrale – Claude Cockpit</title>",
            "<span class=\"wb-brand\" data-t=\"central.head.brand\">Zentrale</span>",
            "<span data-t=\"central.tabs.files\">Dateien</span></button>",
            "<span data-t=\"central.head.onlyActive\">Nur aktive</span></button>",
            "<span class=\"wb-btn__label\" data-t=\"central.dialogs.recheck\">Erneut prüfen</span>",
            "data-t-placeholder=\"centralTalks.talks.placeholderPlain\"",
        })
            Assert.Contains(part, html, StringComparison.Ordinal);
        // Stichprobe: die Beschriftungen aus der Liste oben tragen ihren Schlüssel, und die Marke steht nicht mehr als fester Text im Kopf; die ganze Abdeckung liefern Seiten_ohne_festen_Text und Rueckfall_im_Markup_gleich_dem_deutschen_Textmodul.
        Assert.DoesNotContain("<span class=\"wb-brand\">", html, StringComparison.Ordinal);
    }

    /// <summary>Stylesheets der Zentrale (css/central*.css) in der Folge ihrer Links in central.html, ohne Kommentare.</summary>
    private static List<(string Name, string Css)> CentralSheets()
    {
        var names = Regex.Matches(Read("central.html"), """<link\b[^>]*href="css/(central[\w-]*\.css)"[^>]*>""")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("central.css", names);
        var sheets = StyleSheets();
        return names.Select(n => sheets.Single(s => s.Name == n)).ToList();
    }

    // Nur der Anfang des Markers: Die Bereinigung der GitHub-Fassung nimmt die Kennung in Klammern
    // aus dem Kommentar; die Tests prüfen die Regeln des Bereichs, nicht den Wortlaut des Markers.
    private const string WerkbankStart = "/* == Grundklassen der Werkbank";
    private const string WerkbankEnd = "/* == Ende der Grundklassen == */";

    /// <summary>Bereich „Grundklassen der Werkbank“ am Ende von cockpit.css, mit Kommentaren.
    /// Genau ein Bereich.</summary>
    private static string WerkbankAreaRaw()
    {
        var css = Read("css", "cockpit.css");
        var start = css.IndexOf(WerkbankStart, StringComparison.Ordinal);
        Assert.True(start >= 0, "cockpit.css: Bereich der Grundklassen der Werkbank fehlt");
        Assert.Equal(start, css.LastIndexOf(WerkbankStart, StringComparison.Ordinal));
        var end = css.IndexOf(WerkbankEnd, start, StringComparison.Ordinal);
        Assert.True(end > start, "cockpit.css: Ende der Grundklassen fehlt");
        Assert.Equal(end, css.LastIndexOf(WerkbankEnd, StringComparison.Ordinal));
        return css[start..(end + WerkbankEnd.Length)];
    }

    /// <summary>cockpit.css ohne den Bereich der Werkbank.</summary>
    private static string CockpitWithoutWerkbank()
    {
        var css = Read("css", "cockpit.css");
        var area = WerkbankAreaRaw();
        return css.Remove(css.IndexOf(area, StringComparison.Ordinal), area.Length);
    }

    /// <summary>Der Bereich der Werkbank ohne Kommentare.</summary>
    private static string WerkbankArea() => Comment().Replace(WerkbankAreaRaw(), "");

    /// <summary>Alle Stylesheets der Zentrale aneinander (Folge wie die Kaskade), mit dem Bereich der Werkbank aus cockpit.css davor.</summary>
    private static string CentralCss() => WerkbankArea() + "\n" + string.Join("\n", CentralSheets().Select(s => s.Css));

    /// <summary>Inhalte der Blöcke @media (forced-colors: active) eines Stylesheets.</summary>
    private static List<string> ForcedBlocksOf(string css) =>
        Regex.Matches(css, @"@media\s*\(\s*forced-colors\s*:\s*active\s*\)\s*\{").Select(m => Block(css, m.Index + m.Length - 1)).ToList();

    /// <summary>Kontrastmodus aller Stylesheets der Zentrale: die Blöcke je Datei, aneinander in der Folge der Kaskade.</summary>
    private static string CentralForced() => string.Join("\n", ForcedBlocksOf(WerkbankArea()).Concat(CentralSheets().SelectMany(s => ForcedBlocksOf(s.Css))));

    private static string CentralSheet(string name) => CentralSheets().Single(s => s.Name == name).Css;

    [Fact]
    public void Zentrale_mit_denselben_Sicherheitskoepfen_und_einem_Modul_im_Kopf()
    {
        static string Tag(string html) =>
            Regex.Match(html, """<meta\s+http-equiv="Content-Security-Policy"\s+content="[^"]*">""", RegexOptions.Singleline).Value;
        var html = CentralPlain();
        Assert.Equal(CspOf(Read("index.html")), CspOf(html));
        Assert.NotEqual("", Tag(html));
        Assert.Equal(Tag(Read("index.html")), Tag(html));
        var code = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        var head = code[..code.IndexOf("</head>", StringComparison.Ordinal)];
        var scripts = Regex.Matches(code, @"<script\b[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(scripts, Regex.Matches(head, @"<script\b[^>]*>").Select(m => m.Value).ToList());   // alle im Kopf
        var modules = scripts.Where(s => s.Contains("type=\"module\"", StringComparison.Ordinal)).ToList();
        Assert.Equal(["<script type=\"module\" src=\"js/central-main.js\">"], modules);
        Assert.Equal(scripts.Last(), modules[0]);
        // Davor genau die klassischen Skripte von tasks.html (markdown-it, Einstellung von Prism, Prism 1.30.0 in Abhängigkeitsfolge).
        var tasks = Regex.Matches(Read("tasks.html"), @"<script src=""([^""]+)""></script>").Select(m => m.Groups[1].Value).ToList();
        var classic = Regex.Matches(code, @"<script src=""([^""]+)""></script>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(tasks, classic);
        Assert.Equal("vendor/markdown-it/markdown-it.umd.min.js", classic[0]);
        Assert.DoesNotMatch(@"<script\b[^>]*>\s*[^<\s]", html);   // keine Inline-Skripte
        var tags = Regex.Matches(code, "<[a-zA-Z][^>]*>");
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.DoesNotMatch(@"\son[a-z]+\s*=", tag.Value));
        Assert.All(tags, tag => Assert.DoesNotMatch(@"\sstyle\s*=", tag.Value));
        Assert.Contains("<html lang=\"de\" data-surface=\"central\">", html, StringComparison.Ordinal);
        Assert.Contains("<title>Zentrale – Claude Cockpit</title>", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("""<meta[^>]+name\s*=\s*["']color-scheme["']""", code);
        var links = Regex.Matches(html, """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["css/tokens.css", "css/cockpit.css", "css/preview-pane.css", "css/markdown-detail.css", "css/central.css",
                      "css/central-side.css", "css/central-files.css", "css/central-tasks.css", "css/central-artifacts.css", "css/central-stats.css", "css/guide.css"], links);
        foreach (var banned in new[] { "xterm", "data-pointer-focus", "css/preview.css", "css/files.css", "<iframe", "href=\"http", "src=\"http" })
            Assert.DoesNotContain(banned, code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b(?![;])", Regex.Replace(code, @"&#x[0-9A-Fa-f]+;", ""));   // keine Farbwerte

        var main = Regex.Replace(Read("js", "central-main.js"), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
        Assert.Contains("createCentralPage(", main, StringComparison.Ordinal);
        Assert.Contains("page.start();", main, StringComparison.Ordinal);
        Assert.Contains("window.markdownit", main, StringComparison.Ordinal);
        Assert.Contains("window.Prism", main, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"bridge\.send\(", main);   // den Handschlag schickt die Seite (central-page.js) nach start()
        Assert.DoesNotMatch(@"innerHTML|insertAdjacentHTML|outerHTML", main);
    }

    [Fact]
    public void Zentrale_Geruest_nach_Gestaltung_C()
    {
        var html = CentralPlain();
        Assert.Equal("<div class=\"app wb-app\" id=\"app\">", OpeningTag(html, "app"));
        // Kopfzeile (6.2, 6.17, 7)
        Assert.Matches("""^<header class="wb-head"[^>]*>$""", OpeningTag(html, "central-head"));
        Assert.Contains("role=\"search\"", OpeningTag(html, "central-search-box"), StringComparison.Ordinal);
        var search = OpeningTag(html, "central-search");
        foreach (var part in new[] { "<input", "type=\"search\"", "placeholder=\"Titel oder Ordner suchen\"", "aria-label=\"In Titeln und Ordnern suchen\"" })
            Assert.Contains(part, search, StringComparison.Ordinal);
        Assert.Contains("hidden", OpeningTag(html, "central-search-clear"), StringComparison.Ordinal);
        foreach (var (id, label) in new[] { ("central-period", "Zeitraum"), ("central-order", "Liste ordnen") })
        {
            var group = OpeningTag(html, id);
            Assert.Contains("role=\"radiogroup\"", group, StringComparison.Ordinal);
            Assert.Contains($"aria-label=\"{label}\"", group, StringComparison.Ordinal);
        }
        foreach (var value in new[] { "today", "7d", "30d", "all", "project", "time" })
            Assert.Matches($"""<button type="button" class="wb-seg__opt" role="radio" data-value="{value}" aria-checked="false" tabindex="-1">""", html);
        Assert.Contains("role=\"switch\"", OpeningTag(html, "central-only-active"), StringComparison.Ordinal);
        Assert.Contains("hidden", OpeningTag(html, "central-badge"), StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Aktualisieren\"", OpeningTag(html, "central-refresh"), StringComparison.Ordinal);
        // Knopf „claude.ai-Reiter“ vor „Aktualisieren“, verborgen, Symbol mit Codepunkt E8A7
        // (in Segoe Fluent Icons und MDL2 Assets), Name und Tooltip.
        var tabsButton = OpeningTag(html, "central-artifact-tabs");
        foreach (var part in new[] { "<button type=\"button\" class=\"wb-iconbtn\"", "aria-label=\"claude.ai-Reiter öffnen\"", "title=\"claude.ai-Reiter\"", "hidden" })
            Assert.Contains(part, tabsButton, StringComparison.Ordinal);
        Assert.Matches("""id="central-artifact-tabs"[^>]*>\s*<span class="wb-icon" aria-hidden="true">&#xE8A7;</span>\s*</button>""", html);
        Assert.True(html.IndexOf("id=\"central-artifact-tabs\"", StringComparison.Ordinal) < html.IndexOf("id=\"central-refresh\"", StringComparison.Ordinal),
            "der Knopf steht vor „Aktualisieren“");
        // Der Knopf „Aufgaben“ der Kopfzeile entfällt samt Punkt und Verdichtung; sein Punkt
        // steht am Reiter „Aufgaben“ (Zentrale_Bereich_Aufgaben_Reiter_Bereich_und_Gestaltung).
        foreach (var gone in new[] { "id=\"central-tasks\"", "central-tasks-dot", "central-tasks-open-text", ", Fenster offen", "wb-tasks" })
            Assert.DoesNotContain(gone, html, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.wb-tasks\b", CentralCss());
        // Verdichtete Kopfzeile: Zahl des Abzeichens für das Auge, Name über aria-label.
        Assert.Contains("aria-hidden=\"true\"", OpeningTag(html, "central-badge-count"), StringComparison.Ordinal);
        var gear = OpeningTag(html, "central-settings");
        Assert.Contains("aria-haspopup=\"menu\"", gear, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Einstellungen\"", gear, StringComparison.Ordinal);
        // Bereiche (6.4): eine tablist mit „Sitzungen“, gewählt; Panel mit Band (nav) und Detailseite (main, Ziel von F6)
        Assert.Contains("role=\"tablist\"", OpeningTag(html, "central-areas"), StringComparison.Ordinal);
        var tab = OpeningTag(html, "central-tab-sessions");
        foreach (var part in new[] { "role=\"tab\"", "aria-selected=\"true\"", "aria-controls=\"central-panel-sessions\"" })
            Assert.Contains(part, tab, StringComparison.Ordinal);
        Assert.Contains("role=\"tabpanel\"", OpeningTag(html, "central-panel-sessions"), StringComparison.Ordinal);
        Assert.Matches("""^<nav class="wb-band" id="central-band" aria-label="Projekte und Sitzungen">$""", OpeningTag(html, "central-band"));
        Assert.Matches("""^<main class="wb-detail" id="central-detail" tabindex="-1" aria-label="Detailseite">$""", OpeningTag(html, "central-detail"));
        foreach (var id in new[] { "central-list", "central-notes", "central-open-folder", "central-quota-toggle", "central-quota-body",
                                   "central-prereq", "central-toasts" })
            OpeningTag(html, id);
        // Der Stapel der Zentrale ist dauerhaft role="status" (schließt aria-live polite ein) und
        // trägt kein eigenes aria-live; die Zeilen bauen wie im Cockpit (nur Fehler mit role="alert"). Im Cockpit bleibt der
        // Stapel aria-live="polite" ohne Rolle.
        Assert.Contains("role=\"status\"", OpeningTag(html, "central-toasts"), StringComparison.Ordinal);
        Assert.DoesNotContain("aria-live", OpeningTag(html, "central-toasts"), StringComparison.Ordinal);
        Assert.DoesNotContain("role=", OpeningTag(Read("index.html"), "banners"), StringComparison.Ordinal);
        Assert.Contains("aria-live=\"polite\"", OpeningTag(Read("index.html"), "banners"), StringComparison.Ordinal);
        Assert.Contains("wb-glass", OpeningTag(html, "central-toasts"), StringComparison.Ordinal);   // der Stapel ist eine Glasfläche
        // Programmversion: ein Absatz im Fuß des Bands nach dem Kontingent, verborgen bis zum ersten
        // central-state, kein Live-Bereich und keine Rolle (die Seite schreibt nur Text hinein).
        Assert.Equal("<p class=\"wb-band__version\" id=\"central-version\" hidden>", OpeningTag(html, "central-version"));
        var foot = html[html.IndexOf("<div class=\"wb-band__foot\">", StringComparison.Ordinal)..html.IndexOf("</nav>", StringComparison.Ordinal)];
        Assert.True(foot.IndexOf("id=\"central-version\"", StringComparison.Ordinal) > foot.IndexOf("id=\"central-quota-body\"", StringComparison.Ordinal),
            "#central-version steht im Fuß des Bands nach dem Kontingent");
        Assert.Matches(@"\.wb-band__version\s*\{[^}]*color:\s*var\(--wb-text-2\);[^}]*font:\s*var\(--wb-fs-caption\)/var\(--wb-lh-caption\) var\(--wb-font-small\);",
            CentralCss());
        foreach (var id in new[] { "central-drop-icon", "central-drop-title", "central-drop-text" })
            OpeningTag(html, id);
        // Dialog (6.10) und Ablegen (6.8): starten verborgen, Glas
        Assert.Contains("hidden", OpeningTag(html, "central-dialog"), StringComparison.Ordinal);
        var dialog = OpeningTag(html, "central-dialog-box");
        foreach (var part in new[] { "role=\"dialog\"", "aria-modal=\"true\"", "aria-labelledby=\"central-dialog-title\"", "wb-glass" })
            Assert.Contains(part, dialog, StringComparison.Ordinal);
        Assert.Contains("hidden", OpeningTag(html, "central-drop"), StringComparison.Ordinal);
        Assert.Contains("wb-glass", OpeningTag(html, "central-drop-card"), StringComparison.Ordinal);
        // Symbole nur aus der Symbolschrift, immer aria-hidden (4.9); keine Zeichen in Beschriftungen (4.13)
        foreach (Match icon in Regex.Matches(html, """<span class="wb-icon[^"]*"[^>]*>"""))
            Assert.Contains("aria-hidden=\"true\"", icon.Value, StringComparison.Ordinal);
        foreach (var sign in new[] { "▶", "⧉", "⇢", "↻", "●", "＋", "📁", "⏱", "⚙", "✕" })   // Zeichen: Abwesenheit
            Assert.DoesNotContain(sign, Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline), StringComparison.Ordinal);
    }

    [Fact]
    public void Zentrale_Rahmen_Ansage_Marken_und_Spalten()
    {
        // unsichtbare Ansage im Band (role="status", nur nach
        // Handlungen gefüllt), Lage-Marke 20 × 18 gefüllt bzw. umrandet, im Kontrastmodus Highlight; Spaltenkarten gleich breit
        // je Zahl der Spalten; keine neue Animation (nur „läuft“ dreht, Animation_nur_für_läuft).
        var html = CentralPlain();
        Assert.Equal("<span class=\"visually-hidden\" id=\"central-band-live\" role=\"status\"></span>",
            Regex.Match(html, "<span[^>]*id=\"central-band-live\"[^>]*></span>").Value);
        var band = html[html.IndexOf("id=\"central-band\"", StringComparison.Ordinal)..html.IndexOf("</nav>", StringComparison.Ordinal)];
        Assert.Contains("id=\"central-band-live\"", band, StringComparison.Ordinal);
        var css = CentralCss();
        // die Seite „Nebeneinander“ (Spaltenkarten) steht in central-side.css, nicht mehr in central.css.
        Assert.Matches(@"\.wb-cols\[data-count=""2""\]\s*\{", CentralSheet("central-side.css"));
        Assert.DoesNotMatch(@"\.wb-col(s|__|\s*\{)|\.wb-d--wide|\.wb-iconbtn--line\s*\{", CentralSheet("central.css"));
        Assert.Matches(@"\.wb-lage\s*\{[^}]*width:\s*20px;[^}]*height:\s*18px;[^}]*border:\s*1px solid var\(--wb-field-border\);", css);
        Assert.Matches(@"\.wb-lage--on\s*\{[^}]*border-color:\s*var\(--wb-accent\);[^}]*background:\s*var\(--wb-accent\);[^}]*color:\s*var\(--wb-on-accent\);", css);
        Assert.Matches(@"\.wb-row--side > \.wb-icon\s*\{[^}]*color:\s*var\(--wb-accent-text\);", css);
        Assert.Matches(@"\.wb-d--wide\s*\{[^}]*max-width:\s*none;", css);
        Assert.Matches(@"\.wb-cols\[data-count=""3""\]\s*\{[^}]*grid-template-columns:\s*repeat\(3, minmax\(0, 1fr\)\);", css);
        // Marke und Quell-Marke teilen die Form, umrandete Lage gestrichelt, Knopfzeile der Karten bricht um, Kopf des Menüs ohne Haken- und Symbolspalte bündig, Fuß als Hinweis in caption, Zustandssymbol im Menü.
        Assert.Matches(@"\.wb-mark,\s*\.wb-lage\s*\{", css);
        Assert.Matches(@"\.wb-lage:not\(\.wb-lage--on\)\s*\{[^}]*border-style:\s*dashed;", css);
        Assert.Matches(@"\.wb-col__acts\s*\{[^}]*flex-wrap:\s*wrap;", css);
        // „Cockpit nach vorn“ bricht in sich um, statt bei Zoom 200 % über den Rand der Karte zu laufen.
        Assert.Matches(@"\.wb-col__acts\s*>\s*\.wb-btn\s*\{[^}]*max-width:\s*100%;[^}]*white-space:\s*normal;", css);
        Assert.Matches(@"\.wb-col__top > \.wb-chip\s*\{[^}]*min-width:\s*0;", css);
        Assert.Matches(@"\.wb-menu\[data-checks=""false""\]\[data-symbols=""false""\] \.context-menu__heading\s*\{[^}]*padding-left:\s*10px;", css);
        Assert.Matches(@"\.wb-menu \.context-menu__note\s*\{[^}]*color:\s*var\(--wb-text-3\);[^}]*font:\s*400 var\(--wb-fs-caption\)", css);
        Assert.Matches(@"\.wb-menu \.context-menu__symbol\s*\{[^}]*width:\s*16px;", css);
        var block = CentralForced();
        Assert.Matches(@"\.wb-lage--on\s*\{[^}]*background:\s*Highlight;[^}]*color:\s*HighlightText;[^}]*forced-color-adjust:\s*none;", block);
        Assert.Matches(@"\.wb-lage\s*\{[^}]*border-color:\s*CanvasText;", block);
    }

    [Fact]
    public void Zentrale_Bereich_Dateien_Reiter_Bereich_Dialog_und_Gestaltung()
    {
        // Reiter „Dateien“ nach „Sitzungen“, gesperrt mit Grund (title und
        // aria-description), Bereich als tabpanel (verborgen) mit main#central-files, Dialog „Öffnen mit …“ (startet verborgen).
        var html = CentralPlain();
        var tab = OpeningTag(html, "central-tab-files");
        foreach (var part in new[] { "role=\"tab\"", "aria-selected=\"false\"", "aria-controls=\"central-panel-files\"", "tabindex=\"-1\"",
                                     "aria-disabled=\"true\"", "title=\"Projekt links wählen\"", "aria-description=\"Projekt links wählen\"" })
            Assert.Contains(part, tab, StringComparison.Ordinal);
        Assert.Contains("&#xE8B7;</span>Dateien</button>", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"central-tab-files\"", StringComparison.Ordinal) > html.IndexOf("id=\"central-tab-sessions\"", StringComparison.Ordinal));
        var pane = OpeningTag(html, "central-panel-files");
        foreach (var part in new[] { "role=\"tabpanel\"", "aria-labelledby=\"central-tab-files\"", " hidden" })
            Assert.Contains(part, pane, StringComparison.Ordinal);
        Assert.Matches("""^<main class="wb-detail wb-detail--files" id="central-files" tabindex="-1" aria-label="Dateien">$""", OpeningTag(html, "central-files"));
        Assert.Equal("<div class=\"editor-choice\" id=\"editor-choice\" role=\"dialog\" aria-modal=\"true\" hidden>", OpeningTag(html, "editor-choice"));
        var css = CentralCss();
        // der Bereich „Dateien“ steht in central-files.css, nicht mehr in central.css.
        Assert.Matches(@"\.wb-files__split\s*\{", CentralSheet("central-files.css"));
        Assert.DoesNotMatch(@"\.wb-(files|frow|flist|fgroup|fgrp|gmark|prev)\b|mark\.wb-match|\.editor-choice", CentralSheet("central.css"));
        // F2 a: Liste links minmax(340px, min(40 %, 560px)), Vorschau rechts; unter 880 px Breite der
        // Detailseite untereinander. Kopf und Suchleiste rollen
        // mit (.wb-files ist die Rollfläche), die Teilung ist so hoch wie die sichtbare Fläche (Liste 45 %, ohne gewählte Datei die
        // ganze Höhe, die Karte nur so hoch wie ihr Inhalt).
        Assert.Matches(@"\.wb-files__split\s*\{[^}]*grid-template-columns:\s*minmax\(340px, min\(40%, 560px\)\) minmax\(0, 1fr\);", css);
        Assert.Matches(@"\.wb-files\s*\{[^}]*flex:\s*1 1 0;", css);
        var narrow = Regex.Match(css, @"@container\s*\(\s*max-width:\s*879px\s*\)\s*\{");
        Assert.True(narrow.Success, "Zweiteilung unter 880 px fehlt");
        var narrowBlock = Block(css, narrow.Index + narrow.Length - 1);
        Assert.Matches(@"\.wb-files\s*\{[^}]*overflow-y:\s*auto;", narrowBlock);
        Assert.Matches(@"\.wb-files__split\s*\{[^}]*flex:\s*none;[^}]*height:\s*100%;[^}]*grid-template-columns:\s*minmax\(0, 1fr\);[^}]*grid-template-rows:\s*minmax\(0, 45%\) minmax\(0, 1fr\);",
            narrowBlock);
        Assert.Matches(@"\.wb-files__split\[data-pick=""none""\]\s*\{[^}]*grid-template-rows:\s*minmax\(0, 1fr\) auto;", narrowBlock);
        Assert.DoesNotContain("min-height: 420px", narrowBlock, StringComparison.Ordinal);
        // Ohne gewählte Datei ist die Karte nur der Satz (ohne Symbol und Titel), wie „Keine Aufgabe gewählt“.
        Assert.Matches(@"\.wb-files__split\[data-pick=""none""\] \.wb-prev__state > \.wb-icon,\s*\.wb-files__split\[data-pick=""none""\] \.wb-prev__title-text\s*\{[^}]*display:\s*none;", narrowBlock);
        Assert.Matches(@"\.wb-detail\.wb-detail--files\s*\{[^}]*padding:\s*0;", css);
        // Zeilen (6.2): 32 px, gewählt mit Strich 3 px, Treffer 28 px eingerückt 32 px, Treffer als mark, git-Marke 20 × 18.
        Assert.Matches(@"\.wb-frow\s*\{[^}]*min-height:\s*32px;", css);
        Assert.Matches(@"\.wb-frow\[aria-selected=""true""\]\s*\{[^}]*background:\s*var\(--wb-selected\);", css);
        Assert.Matches(@"\.wb-frow\[aria-selected=""true""\]::before\s*\{[^}]*width:\s*3px;[^}]*background:\s*var\(--wb-accent\);", css);
        Assert.Matches(@"\.wb-frow--hit\s*\{[^}]*min-height:\s*28px;[^}]*padding-left:\s*var\(--wb-space-8\);", css);
        Assert.Matches(@"mark\.wb-match\s*\{[^}]*background:\s*var\(--wb-match\);[^}]*color:\s*var\(--wb-text\);", css);
        Assert.Matches(@"\.wb-gmark\s*\{[^}]*width:\s*20px;[^}]*height:\s*18px;", css);
        Assert.Matches(@"\.wb-fgroup\s*\{[^}]*position:\s*sticky;", css);
        foreach (var (kind, color) in new[] { ("modified", "wb-warn"), ("deleted", "wb-diff-del"), ("conflict", "wb-error") })
            Assert.Matches($@"\.wb-g--{kind}\s*\{{\s*color:\s*var\(--{color}\);", css);
        Assert.Matches(@"\.wb-g--added,\s*\.wb-g--untracked\s*\{\s*color:\s*var\(--wb-diff-add\);", css);
        // Gesperrter Reiter halb durchsichtig (6.1); Vorschau unter 560 px nur mit Symbolen (6.3); Doku im Rahmen auf der Fläche.
        Assert.Matches(@"\.wb-tab\[aria-disabled=""true""\]\s*\{[^}]*opacity:\s*0\.5;", css);
        var small = Regex.Match(css, @"@container\s*\(\s*max-width:\s*559px\s*\)\s*\{");
        Assert.True(small.Success, "Vorschau unter 560 px fehlt");
        Assert.Contains(".wb-prev .preview__head .preview__label", Block(css, small.Index + small.Length - 1), StringComparison.Ordinal);
        // Mit der Segmentleiste „Vorschau | Änderungen“ schon unter 760 px nur Symbole; der Name behält mindestens 6 em.
        var withSwitch = Regex.Match(css, @"@container\s*\(\s*max-width:\s*759px\s*\)\s*\{");
        Assert.True(withSwitch.Success, "Vorschau mit Segmentleiste unter 760 px fehlt");
        Assert.Contains(".wb-prev .preview__head:has(> .preview__switch:not([hidden])) .preview__label", Block(css, withSwitch.Index + withSwitch.Length - 1),
            StringComparison.Ordinal);
        Assert.Matches(@"\.wb-prev \.preview__path--split\s*\{[^}]*min-width:\s*6em;", css);
        Assert.Matches(@"\.wb-prev\s*\{[^}]*container-type:\s*inline-size;", css);
        Assert.Matches(@"\.wb-prev \.md-frame\s*\{[^}]*background:\s*var\(--wb-panel\);", css);
        Assert.Matches(@"\.editor-choice\s*\{[^}]*position:\s*fixed;[^}]*background:\s*var\(--wb-scrim\);", css);
        // Kontrastmodus (8): Treffer Mark, gewählte Zeile Highlight, Rand der git-Marke CanvasText – je Datei bei den Regeln des
        // Bereichs, also im Block von central-files.css.
        var block = string.Join("\n", ForcedBlocksOf(CentralSheet("central-files.css")));
        Assert.Matches(@"mark\.wb-match\s*\{[^}]*background:\s*Mark;[^}]*color:\s*MarkText;", block);
        Assert.Matches(@"\.wb-frow\[aria-selected=""true""\]\s*\{[^}]*background:\s*Highlight;", block);
        Assert.Matches(@"\.wb-gmark\s*\{[^}]*border-color:\s*CanvasText;", block);
        Assert.Matches(@"\.wb-tab\[aria-disabled=""true""\]\s*\{[^}]*color:\s*GrayText;", CentralForced());
        // sehr schmale Karte – Symbol oben, Wort zentriert; die Karte ist dafür Container.
        Assert.Matches(@"\.wb-col\s*\{[^}]*container-type:\s*inline-size;", css);
        var card = Regex.Match(css, @"@container\s*\(\s*max-width:\s*240px\s*\)\s*\{");
        Assert.True(card.Success, "UX M1: Regel für sehr schmale Karten fehlt");
        Assert.Matches(@"\.wb-col__acts\s*>\s*\.wb-btn\s*\{[^}]*flex-direction:\s*column;[^}]*text-align:\s*center;", Block(css, card.Index + card.Length - 1));
    }

    [Fact]
    public void Zentrale_Bereich_Dateien_nach_dem_UX_Review()
    {
        var css = CentralCss();
        // Name vor Ordner – der Ordner nimmt nur den Rest (Grundgröße 0), der Name behält mindestens 6 em.
        Assert.Matches(@"\.wb-frow__name\s*\{[^}]*flex:\s*0 1 auto;[^}]*min-width:\s*6em;", css);
        Assert.Matches(@"\.wb-frow__dir\s*\{[^}]*flex:\s*1 1 0;[^}]*min-width:\s*0;", css);
        Assert.DoesNotContain("wb-row__spacer", Read("js", "central-files.js"), StringComparison.Ordinal);
        // Wort der git-Art mit Mindestbreite; Rand der Marke auf der gewählten Zeile in --wb-text-3.
        Assert.Matches(@"\.wb-frow__kind\s*\{[^}]*min-width:\s*7\.5em;", css);
        Assert.Matches(@"\.wb-frow\[aria-selected=""true""\] \.wb-gmark\s*\{[^}]*border-color:\s*var\(--wb-text-3\);", css);
        // die Zeile des offenen Kontextmenüs sieht aus wie überfahren.
        Assert.Matches(@"\.wb-frow:hover,\s*\.wb-frow\[data-menu-open=""true""\]\s*\{[^}]*background:\s*var\(--wb-panel-hover\);", css);
        // Gruppen als Behälter, der Kopf klebt oben (top 0) nur in seiner Gruppe.
        Assert.Matches(@"\.wb-fgroup\s*\{[^}]*position:\s*sticky;[^}]*top:\s*0;", css);
        Assert.Contains("className: 'wb-fgrp', attrs: { role: 'none' }", Read("js", "central-files.js"), StringComparison.Ordinal);
        // Chip „‹n› nicht committet“ kürzt nie.
        Assert.Matches(@"\.wb-files__head \.wb-chip--changes\s*\{[^}]*flex-shrink:\s*0;", css);
        // Segmentleiste der Vorschau gewählt wie „Zeitraum“ (Strich unten), im Kontrastmodus Highlight.
        Assert.Matches(@"\.wb-prev \.preview__switch-button\[aria-checked=""true""\]\s*\{[^}]*box-shadow:\s*inset 0 -2px 0 var\(--wb-accent\);", css);
        // markierte Zeile – Nummer in --wb-accent-text 600 über der Nummernspalte, Strich direkt vor dem Text.
        Assert.Matches(@"\.wb-prev \.preview__mark\s*\{[^}]*right:\s*0;[^}]*box-shadow:\s*inset -3px 0 0 var\(--wb-accent\);[^}]*color:\s*var\(--wb-accent-text\);[^}]*font-weight:\s*600;", css);
        // sehr schmale Spaltenkarte – der Zustands-Chip rückt unter die Ziffer.
        var card = Regex.Match(css, @"@container\s*\(\s*max-width:\s*240px\s*\)\s*\{");
        Assert.Matches(@"\.wb-col__top\s*\{[^}]*flex-wrap:\s*wrap;", Block(css, card.Index + card.Length - 1));
        Assert.Matches(@"\.wb-col__top > \.wb-chip\s*\{[^}]*white-space:\s*normal;", Block(css, card.Index + card.Length - 1));
        // Kontrastmodus – Treffer der gewählten Zeile Mark/MarkText, Segment und Markierung in Systemfarben.
        var block = CentralForced();
        Assert.Matches(@"\.wb-frow\[aria-selected=""true""\] mark\.wb-match\s*\{[^}]*background:\s*Mark;[^}]*color:\s*MarkText;", block);
        Assert.True(block.IndexOf(".wb-frow[aria-selected=\"true\"] mark.wb-match", StringComparison.Ordinal)
            > block.IndexOf(".wb-frow[aria-selected=\"true\"] *", StringComparison.Ordinal), "die Regel für mark steht nach der mit *");
        Assert.Matches(@"\.wb-prev \.preview__switch-button\[aria-checked=""true""\]\s*\{[^}]*outline:\s*2px solid Highlight;", block);
        Assert.Matches(@"\.wb-prev \.preview__mark\s*\{[^}]*color:\s*Highlight;", block);
        // Lesebreite der Doku in der Zentrale 72 Zeichen (nur im Rahmen, nur Lage).
        var preview = StyleSheets().Single(s => s.Name == "preview.css").Css;
        Assert.Matches(@":root\[data-surface=""central""\] body\.md\s*\{[^}]*max-width:\s*72ch;", preview);
    }

    [Fact]
    public void Zentrale_Bereich_Dateien_nach_dem_UX_Nach_Review()
    {
        var css = CentralCss();
        // in der schmalen Spaltenkarte der Chip als Block (Symbol im Textfluss), Umbruch nur, wo ein Wort allein
        // die Zeile sprengt; die Regel steht genau einmal.
        var card = Regex.Match(css, @"@container\s*\(\s*max-width:\s*240px\s*\)\s*\{");
        var cardBlock = Block(css, card.Index + card.Length - 1);
        Assert.Single(Regex.Matches(cardBlock, @"\.wb-col__top > \.wb-chip\s*\{"));
        Assert.Matches(@"\.wb-col__top > \.wb-chip\s*\{[^}]*display:\s*block;", cardBlock);
        Assert.Matches(@"\.wb-col__top > \.wb-chip > \.wb-icon\s*\{[^}]*display:\s*inline-block;", cardBlock);
        Assert.Matches(@"\.wb-col__top > \.wb-chip > \.wb-chip__text\s*\{[^}]*overflow-wrap:\s*break-word;", cardBlock);
        Assert.DoesNotContain("overflow-wrap: anywhere", cardBlock, StringComparison.Ordinal);
        // Fehler in der leeren Liste in --wb-error.
        Assert.Matches(@"\.wb-flist-empty--error\s*\{[^}]*color:\s*var\(--wb-error\);", css);
        // die Marke „nicht gefunden“ im Band bricht nicht um.
        Assert.Matches(@"\.wb-row__miss\s*\{[^}]*flex:\s*none;[^}]*white-space:\s*nowrap;", css);
        // in Zeilen mit git-Wort steht der Vermerk vor der Marke (die Marken stehen untereinander).
        Assert.Matches(@"\.wb-frow:has\(> \.wb-frow__kind\) > \.wb-frow__note\s*\{[^}]*order:\s*1;", css);
        Assert.Matches(@"\.wb-frow:has\(> \.wb-frow__kind\) > \.wb-gmark,\s*\.wb-frow:has\(> \.wb-frow__kind\) > \.wb-frow__kind\s*\{[^}]*order:\s*2;", css);
        var preview = StyleSheets().Single(s => s.Name == "preview.css").Css;
        var pforced = Regex.Match(preview, @"@media\s*\(\s*forced-colors\s*:\s*active\s*\)\s*\{");
        var pblock = Block(preview, pforced.Index + pforced.Length - 1);
        Assert.Matches(@":root\[data-surface=""central""\] \.md pre\s*\{[^}]*border:\s*1px solid CanvasText;", pblock);
        Assert.Matches(@":root\[data-surface=""central""\] \.md :not\(pre\) > code\s*\{[^}]*outline:\s*1px solid CanvasText;", pblock);
        // Symbole als \uXXXX, keine wörtlichen Zeichen der Private Use Area im Quelltext.
        Assert.DoesNotMatch("[\uE000-\uF8FF]", Read("js", "central-files-format.js"));
    }

    [Fact]
    public void Zentrale_Bereich_Aufgaben_Reiter_Bereich_und_Gestaltung()
    {
        // Reiter nach „Dateien“, nie gesperrt, Name über aria-label,
        // Zahl und Punkt nur fürs Auge; Bereich als tabpanel (verborgen) mit festem Gerüst; Liste als tree, Filter als radiogroup.
        var html = CentralPlain();
        var tab = OpeningTag(html, "central-tab-tasks");
        foreach (var part in new[] { "class=\"wb-tab\"", "role=\"tab\"", "aria-selected=\"false\"", "aria-controls=\"central-panel-tasks\"",
                                     "tabindex=\"-1\"", "aria-label=\"Aufgaben\"" })
            Assert.Contains(part, tab, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-disabled", tab, StringComparison.Ordinal);
        Assert.Contains("&#xE916;</span>Aufgaben<span class=\"wb-count\" aria-hidden=\"true\" hidden></span>"
            + "<span class=\"wb-dot\" aria-hidden=\"true\" hidden></span></button>", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"central-tab-tasks\"", StringComparison.Ordinal) > html.IndexOf("id=\"central-tab-files\"", StringComparison.Ordinal),
            "Reiter „Aufgaben“ nach „Dateien“ (ZE24)");
        var pane = OpeningTag(html, "central-panel-tasks");
        foreach (var part in new[] { "class=\"wb-detail-pane\"", "role=\"tabpanel\"", "aria-labelledby=\"central-tab-tasks\"", " hidden" })
            Assert.Contains(part, pane, StringComparison.Ordinal);
        Assert.Matches("""^<main class="wb-detail wb-tarea" id="central-tasks-area" tabindex="-1" aria-label="Aufgaben">$""", OpeningTag(html, "central-tasks-area"));
        foreach (var id in new[] { "central-tasks-scroll", "central-tasks-top", "central-tasks-title", "central-tasks-chips", "central-tasks-new", "central-tasks-runner",
                                   "central-tasks-bars", "central-tasks-toolbar", "central-tasks-filter", "central-tasks-search", "central-tasks-search-clear",
                                   "central-tasks-plan-slot", "central-tasks-split", "central-tasks-list-scroll", "central-tasks-loading", "central-tasks-tree",
                                   "central-tasks-empty", "central-tasks-sub", "central-tasks-sub-text", "central-tasks-detail", "central-tasks-form",
                                   "central-tasks-wide" })
            OpeningTag(html, id);
        var area = html[html.IndexOf("id=\"central-panel-tasks\"", StringComparison.Ordinal)..html.IndexOf("id=\"central-toasts\"", StringComparison.Ordinal)];
        // Reihenfolge im Gerüst (4.3): Kopf, Ausführerzeile, Leisten, Werkzeugleiste, Platz des Fahrplans; dann Liste, Detail, Formular.
        var order = new[] { "central-tasks-scroll\"", "central-tasks-title\"", "central-tasks-new\"", "central-tasks-runner\"", "central-tasks-bars\"", "central-tasks-filter\"",
                            "central-tasks-search\"", "central-tasks-plan-slot\"", "central-tasks-list-scroll\"", "central-tasks-tree\"", "central-tasks-sub\"",
                            "central-tasks-detail\"", "central-tasks-form\"", "central-tasks-wide\"" };
        var at = order.Select(id => area.IndexOf("id=\"" + id, StringComparison.Ordinal)).ToList();
        Assert.All(at, i => Assert.True(i >= 0));
        Assert.Equal(at.Order().ToList(), at);
        Assert.Contains("aria-describedby=\"central-tasks-chips\"", OpeningTag(html, "central-tasks-title"), StringComparison.Ordinal);
        var filter = OpeningTag(html, "central-tasks-filter");
        foreach (var part in new[] { "role=\"radiogroup\"", "aria-label=\"Aufgaben filtern\"" })
            Assert.Contains(part, filter, StringComparison.Ordinal);
        foreach (var value in new[] { "all", "active", "paused", "review" })
            Assert.Matches($"""<button type="button" class="wb-seg__opt" role="radio" data-filter="{value}" aria-checked="(true|false)" tabindex="(0|-1)">""", area);
        var search = OpeningTag(html, "central-tasks-search");
        foreach (var part in new[] { "type=\"search\"", "placeholder=\"Name oder Auftrag suchen\"", "aria-label=\"Aufgaben suchen\"" })
            Assert.Contains(part, search, StringComparison.Ordinal);
        Assert.Contains("role=\"search\"", area, StringComparison.Ordinal);
        Assert.Equal("<ul class=\"wb-tarea__tree\" id=\"central-tasks-tree\" role=\"tree\" aria-label=\"Aufgaben und Läufe\" aria-busy=\"true\">",
            OpeningTag(html, "central-tasks-tree"));
        var loading = area[area.IndexOf("id=\"central-tasks-loading\"", StringComparison.Ordinal)..area.IndexOf("id=\"central-tasks-tree\"", StringComparison.Ordinal)];
        Assert.Equal(6, Regex.Matches(loading, "class=\"wb-tarea__skel\" aria-hidden=\"true\"").Count);
        Assert.Contains("<span class=\"visually-hidden\" role=\"status\">Aufgaben werden gelesen …</span>", loading, StringComparison.Ordinal);
        Assert.Contains("role=\"presentation\"", OpeningTag(html, "central-tasks-sub"), StringComparison.Ordinal);
        Assert.Contains("data-act=\"all-projects\">Alle Projekte zeigen</button>", area, StringComparison.Ordinal);
        foreach (var id in new[] { "central-tasks-empty", "central-tasks-sub", "central-tasks-form", "central-tasks-wide",
                                   "central-tasks-plan-slot", "central-tasks-search-clear" })
            Assert.Contains(" hidden", OpeningTag(html, id), StringComparison.Ordinal);
        // Die Ausführerzeile hält beim Laden ihre Höhe (ohne Text statt verborgen), sonst springt die Werkzeugleiste.
        Assert.DoesNotContain(" hidden", OpeningTag(html, "central-tasks-runner"), StringComparison.Ordinal);
        Assert.Equal("<div class=\"wb-tarea__scroll\" id=\"central-tasks-scroll\">", OpeningTag(html, "central-tasks-scroll"));

        // Stile: eigene Datei nach central-files.css, nur Klassen des Bereichs mit den Präfixen des Plans (nie .wb-tasks).
        var tasks = CentralSheet("central-tasks.css");
        var prefixes = new[] { ".wb-tarea", ".wb-trow", ".wb-tmark", ".wb-plan", ".wb-tform" };
        foreach (Match rule in Rule().Matches(tasks))
        {
            foreach (var raw in rule.Groups[1].Value.Split(','))
            {
                var selector = Regex.Replace(raw, @"^[\s\S]*\{", "").Trim();   // vorangestellte @media/@container-Köpfe abtrennen
                if (selector.Length == 0 || selector.StartsWith('@'))
                    continue;
                Assert.True(prefixes.Any(p => selector.Contains(p, StringComparison.Ordinal)), $"central-tasks.css: „{selector}“ ohne Präfix des Bereichs");
            }
        }
        Assert.DoesNotMatch(@"\.wb-tasks\b|@keyframes|animation", tasks);
        // Zweiteilung (4.3): Liste minmax(380px, min(44 %, 620px)) | Detail; unter 880 px untereinander (Liste 45 %), unter 640 px
        // ohne Fahrplan – Containerabfragen auf die Detailseite (benannter Behälter, keine Verwechslung mit „Dateien“).
        Assert.Matches(@"\.wb-detail\.wb-tarea\s*\{[^}]*padding:\s*0;[^}]*container:\s*wb-tarea\s*/\s*inline-size;", tasks);
        Assert.Matches(@"\.wb-tarea__split\s*\{[^}]*grid-template-columns:\s*minmax\(380px, min\(44%, 620px\)\) minmax\(0, 1fr\);", tasks);
        var narrow = Regex.Match(tasks, @"@container\s+wb-tarea\s*\(\s*max-width:\s*879px\s*\)\s*\{");
        Assert.True(narrow.Success, "Zweiteilung unter 880 px fehlt");
        // untereinander rollen Kopf und Werkzeugleiste mit, die Teilung ist so hoch wie die
        // sichtbare Fläche (Liste 45 %), ohne Auswahl nimmt die Liste die Höhe, das Formular die ganze Teilung.
        var narrowTasks = Block(tasks, narrow.Index + narrow.Length - 1);
        Assert.Matches(@"\.wb-tarea__scroll\s*\{[^}]*flex:\s*1 1 0;[^}]*min-height:\s*0;", tasks);
        Assert.Matches(@"\.wb-tarea__scroll\s*\{[^}]*overflow-y:\s*auto;", narrowTasks);
        Assert.Matches(@"\.wb-tarea__split\s*\{[^}]*flex:\s*none;[^}]*height:\s*100%;[^}]*grid-template-columns:\s*minmax\(0, 1fr\);[^}]*grid-template-rows:\s*minmax\(0, 45%\) minmax\(0, 1fr\);",
            narrowTasks);
        Assert.Matches(@"\.wb-tarea__split\[data-pick=""none""\]\s*\{[^}]*grid-template-rows:\s*minmax\(0, 1fr\) auto;", narrowTasks);
        Assert.Matches(@"\.wb-tarea__split\[data-form=""open""\]\s*\{[^}]*grid-template-rows:\s*minmax\(0, 1fr\);", narrowTasks);
        Assert.Matches(@"\.wb-tarea__split\[data-form=""open""\] > :not\(\.wb-tarea__form\)\s*\{[^}]*display:\s*none;", tasks);
        var small = Regex.Match(tasks, @"@container\s+wb-tarea\s*\(\s*max-width:\s*639px\s*\)\s*\{");
        Assert.True(small.Success, "Fahrplan unter 640 px fehlt");
        var smallTasks = Block(tasks, small.Index + small.Length - 1);
        Assert.Matches(@"\.wb-tarea__plan\s*\{[^}]*display:\s*none;", smallTasks);
        // unter 640 px kein Pfad-Chip (der Pfad steht im Tooltip des Projekt-Chips), der Projekt-Chip behält 5 em,
        // „Neue Aufgabe“ nur mit Symbol (das Wort bleibt Name).
        Assert.Matches(@"\.wb-tarea__chips \.wb-chip--path\s*\{[^}]*display:\s*none;", smallTasks);
        Assert.Matches(@"\.wb-tarea__chips \.wb-chip--project\s*\{[^}]*min-width:\s*5em;", smallTasks);
        Assert.Matches(@"\.wb-tarea__head > \.wb-btn \.wb-btn__label\s*\{[^}]*clip-path:\s*inset\(50%\);", smallTasks);
        // nur mit Symbol quadratisch wie .wb-btn--icon (32 × 32 statt 44 × 32).
        Assert.Matches(@"\.wb-tarea__head > \.wb-btn\s*\{[^}]*justify-content:\s*center;[^}]*width:\s*var\(--wb-control-height\);[^}]*padding:\s*0;", smallTasks);
        // Ausführerzeile ohne Text mit Höhe, Marke „im Auftrag“ im Ton der Treffer, leerer Zustand an der Fluchtlinie.
        Assert.Matches(@"\.wb-tarea__runner:empty\s*\{[^}]*min-height:\s*var\(--wb-lh-caption\);", tasks);
        Assert.Matches(@"\.wb-tmark--hit\s*\{[^}]*background:\s*var\(--wb-match\);[^}]*color:\s*var\(--wb-text\);", tasks);
        Assert.Matches(@"\.wb-tarea__wide\s*\{[^}]*padding:\s*var\(--wb-space-2\) var\(--wb-space-6\) 40px;", tasks);
        // Zeilen (4.5): Aufgabe 48 px, Lauf 32 px, „weitere“ 28 px; gewählt --wb-selected mit Strich 3 px --wb-accent; Marke „bitte prüfen“.
        Assert.Matches(@"\.wb-trow--task\s*\{[^}]*min-height:\s*48px;", tasks);
        Assert.Matches(@"\.wb-trow--run,\s*\.wb-trow--waiting\s*\{[^}]*min-height:\s*32px;", tasks);
        Assert.Matches(@"\.wb-trow--more\s*\{[^}]*min-height:\s*28px;", tasks);
        Assert.Matches(@"\.wb-trow\[aria-selected=""true""\]\s*\{[^}]*background:\s*var\(--wb-selected\);", tasks);
        Assert.Matches(@"\.wb-trow\[aria-selected=""true""\]::before\s*\{[^}]*width:\s*3px;[^}]*background:\s*var\(--wb-accent\);", tasks);
        Assert.Matches(@"\.wb-tmark--review\s*\{[^}]*border-color:\s*var\(--wb-warn-line\);[^}]*background:\s*var\(--wb-warn-bg\);", tasks);
        Assert.Matches(@"\.wb-trow__dot\s*\{[^}]*width:\s*7px;[^}]*height:\s*7px;[^}]*background:\s*var\(--wb-accent\);", tasks);
        // Liste unter 520 px ohne Dauer, unter 480 px ohne Zeit des letzten Laufs (Behälter der Liste).
        Assert.Matches(@"@container\s+wb-tarea-list\s*\(\s*max-width:\s*519px\s*\)\s*\{[^{}]*\.wb-trow__dur\s*\{[^}]*display:\s*none;", tasks);
        Assert.Matches(@"@container\s+wb-tarea-list\s*\(\s*max-width:\s*479px\s*\)\s*\{[^{}]*\.wb-trow__lt\s*\{[^}]*display:\s*none;", tasks);
        // Kontrastmodus (8) bei den Regeln des Bereichs: gewählte Zeile Highlight, Marken mit Rand und Wort CanvasText, Punkt Highlight.
        var forced = string.Join("\n", ForcedBlocksOf(tasks));
        Assert.Matches(@"\.wb-trow\[aria-selected=""true""\]\s*\{[^}]*background:\s*Highlight;[^}]*color:\s*HighlightText;", forced);
        Assert.Matches(@"\.wb-tmark,\s*\.wb-tmark--review\s*\{[^}]*border-color:\s*CanvasText;[^}]*color:\s*CanvasText;", forced);
        Assert.Matches(@"\.wb-trow__dot\s*\{[^}]*background:\s*Highlight;", forced);
        // Fokusring der Kontrollkästchen und gewählten Wochentage in Systemfarbe (forced-color-adjust: none ließe --wb-focus stehen).
        Assert.Matches(@"\.wb-tform-fcheck > input\[type=""checkbox""\]:focus-visible,\s*\.wb-tform-fday:has\(> input:focus-visible\)\s*\{[^}]*outline-color:\s*CanvasText;", forced);
        // Marken in der gewählten Zeile ohne eigenen Grund (sonst Canvas unter HighlightText: unlesbar; Bild t7b7-kontrast).
        Assert.Matches(@"\.wb-trow\[aria-selected=""true""\] \.wb-tmark\s*\{[^}]*background:\s*transparent;", forced);
        Assert.Matches(@"\.wb-tmark--hit\s*\{[^}]*background:\s*Mark;[^}]*color:\s*MarkText;", forced);
        // „läuft“ dreht nur über den vorhandenen Selektor .wb-st--running .wb-icon--spin unter aktiver Zentrale.
        Assert.Contains("wb-icon--spin", Read("js", "central-tasks-view.js"), StringComparison.Ordinal);
        Assert.Matches(new Regex(@":root\[data-window=""inactive""\]\s+\.wb-st--running\s+\.wb-icon--spin\s*\{\s*animation:\s*none;\s*\}"), CentralSheet("central.css"));

        // alle Regeln von .wb-tab an einem Ort – im Abschnitt „Bereiche“ von central.css samt ihrem Kontrastmodus.
        foreach (var (name, css) in CentralSheets().Where(s => s.Name != "central.css"))
            Assert.False(css.Contains(".wb-tab", StringComparison.Ordinal), $"{name}: Regeln von .wb-tab gehören nach central.css");
        var central = CentralSheet("central.css");
        var section = central[central.IndexOf(".wb-areas {", StringComparison.Ordinal)..central.IndexOf(".wb-panel {", StringComparison.Ordinal)];
        foreach (Match rule in Regex.Matches(central, @"\.wb-tab\b[^{]*\{"))
            Assert.True(section.Contains(rule.Value, StringComparison.Ordinal), $"Regel „{rule.Value}“ steht nicht im Abschnitt „Bereiche“");
        Assert.Matches(@"\.wb-tab\[aria-disabled=""true""\]\s*\{[^}]*opacity:\s*0\.5;", section);
        Assert.Matches(@"\.wb-tab > \.wb-dot\s*\{[^}]*position:\s*absolute;[^}]*width:\s*7px;[^}]*background:\s*var\(--wb-accent\);", section);
        var tabForced = string.Join("\n", ForcedBlocksOf(section));
        Assert.Matches(@"\.wb-tab\[aria-disabled=""true""\]\s*\{[^}]*color:\s*GrayText;", tabForced);
        Assert.Matches(@"\.wb-tab\[aria-selected=""true""\]\s*\{[^}]*outline:\s*2px solid Highlight;", tabForced);
        Assert.Matches(@"\.wb-tab > \.wb-dot\s*\{[^}]*background:\s*CanvasText;", tabForced);
    }

    [Fact]
    public void Zentrale_Bereich_Aufgaben_Detail_Formular_und_Rueckfrage()
    {
        // Rückfrage vor dem Löschen als Glas über --wb-scrim in der App (nicht im
        // Panel, damit sie die ganze Zentrale deckt), alertdialog mit Titel und Text, „Löschen“ in der Fehlerfarbe, „Abbrechen“ als
        // Hauptaktion; Detail, Formular und Rückfrage des Formulars in central-tasks.css.
        var html = CentralPlain();
        var confirm = OpeningTag(html, "central-tasks-confirm");
        Assert.Equal("<div class=\"wb-scrim wb-tarea__confirm\" id=\"central-tasks-confirm\" hidden>", confirm);
        var panelEnd = html.IndexOf("id=\"central-toasts\"", StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"central-tasks-confirm\"", StringComparison.Ordinal) > html.IndexOf("id=\"central-dialog\"", StringComparison.Ordinal)
            && html.IndexOf("id=\"central-tasks-confirm\"", StringComparison.Ordinal) > panelEnd, "Rückfrage in der App nach dem Dialog „Voraussetzungen“");
        var block = html[html.IndexOf("id=\"central-tasks-confirm\"", StringComparison.Ordinal)..html.IndexOf("id=\"editor-choice\"", StringComparison.Ordinal)];
        Assert.Contains("<div class=\"wb-dialog wb-glass wb-tarea__dialog\" role=\"alertdialog\" aria-modal=\"true\" aria-labelledby=\"central-tasks-confirm-title\" "
            + "aria-describedby=\"central-tasks-confirm-text\">", block, StringComparison.Ordinal);
        Assert.Contains("<h2 class=\"wb-dialog__title\" id=\"central-tasks-confirm-title\"></h2>", block, StringComparison.Ordinal);
        Assert.Contains("<p class=\"wb-dialog__text\" id=\"central-tasks-confirm-text\"></p>", block, StringComparison.Ordinal);
        Assert.Contains("<button type=\"button\" class=\"wb-btn wb-tarea__danger\" id=\"central-tasks-confirm-yes\"><span class=\"wb-icon\" aria-hidden=\"true\">&#xE74D;</span>"
            + "<span class=\"wb-btn__label\">Löschen</span></button>", block, StringComparison.Ordinal);
        Assert.Contains("<button type=\"button\" class=\"wb-btn wb-btn--primary\" id=\"central-tasks-confirm-no\"><span class=\"wb-btn__label\">Abbrechen</span></button>",
            block, StringComparison.Ordinal);
        Assert.True(block.IndexOf("central-tasks-confirm-yes", StringComparison.Ordinal) < block.IndexOf("central-tasks-confirm-no", StringComparison.Ordinal),
            "„Abbrechen“ als Hauptaktion rechts");

        var tasks = CentralSheet("central-tasks.css");
        // Rückfrage 4.9: bis 440 px; „Löschen“ mit Rand und Wort in --wb-error.
        Assert.Matches(@"\.wb-tarea__confirm \.wb-tarea__dialog\s*\{[^}]*width:\s*min\(440px, calc\(100% - 48px\)\);", tasks);
        Assert.Matches(@"\.wb-tarea__danger\s*\{[^}]*border-color:\s*var\(--wb-error-line\);[^}]*color:\s*var\(--wb-error\);", tasks);
        // Detail 4.6: Auftrag als Text in reading, pre-wrap, höchstens 72 Zeichen; bei „bitte prüfen“ Strich 3 px --wb-warn; zugeklappt 12 Zeilen.
        Assert.Matches(@"\.wb-tarea__prompt\s*\{[^}]*max-width:\s*72ch;[^}]*font:\s*var\(--wb-fs-reading\)/var\(--wb-lh-reading\) var\(--wb-font-text\);[^}]*white-space:\s*pre-wrap;", tasks);
        Assert.Matches(@"\.wb-tarea__prompt--review\s*\{[^}]*box-shadow:\s*inset 3px 0 0 var\(--wb-warn\);", tasks);
        Assert.Matches(@"\.wb-tarea__prompt--clamped\s*\{[^}]*max-height:\s*calc\(12 \* var\(--wb-lh-reading\)\);[^}]*overflow:\s*hidden;", tasks);
        Assert.Matches(@"\.wb-tarea__facts\.wb-facts\s*\{[^}]*grid-template-columns:\s*168px minmax\(0, 1fr\);", tasks);
        // Formular 4.8: Fläche mit Kopf und Fuß, Körper rollt; Felder ab 760 px Formularbreite zweispaltig (168 px | bis 560 px),
        // darunter eine Spalte; Wochentage 28 × 28; Rückfrage des Formulars über --wb-scrim; was es sperrt, auf 55 % gedimmt.
        Assert.Matches(@"\.wb-tform-fpanel\s*\{[^}]*display:\s*flex;[^}]*flex-direction:\s*column;", tasks);
        Assert.Matches(@"\.wb-tform-fbody\s*\{[^}]*overflow:\s*auto;[^}]*container:\s*wb-tform\s*/\s*inline-size;", tasks);
        Assert.Matches(@"\.wb-tform-ffield\s*\{[^}]*grid-template-columns:\s*168px minmax\(0, 560px\);", tasks);
        Assert.Matches(@"@container\s+wb-tform\s*\(\s*max-width:\s*759px\s*\)\s*\{", tasks);
        Assert.Matches(@"\.wb-tform-fday\s*\{[^}]*width:\s*28px;[^}]*height:\s*28px;", tasks);
        Assert.Matches(@"\.wb-tform-fconfirm\s*\{[^}]*position:\s*fixed;[^}]*background:\s*var\(--wb-scrim\);", tasks);
        Assert.Matches(@"\[data-form-dim=""true""\]\s*\{[^}]*opacity:\s*0\.55;", tasks);
        Assert.Matches(@"\.wb-tform-confirm__box\s*\{[^}]*width:\s*min\(440px, calc\(100% - 48px\)\);", tasks);
        Assert.DoesNotMatch(@"backdrop-filter|@keyframes|animation", tasks);
        // Kontrastmodus: Strich bei „bitte prüfen“ und „Löschen“ bleiben sichtbar.
        var forced = string.Join("\n", ForcedBlocksOf(tasks));
        Assert.Matches(@"\.wb-tarea__prompt--review\s*\{[^}]*border-left:\s*3px solid CanvasText;", forced);
        Assert.Matches(@"\.wb-tarea__danger\s*\{[^}]*border-color:\s*CanvasText;", forced);
        // Solange eine Klickfolge gehalten wird, nimmt kein Rahmen den nächsten Druck (central-roll.js setzt data-pin).
        Assert.Matches(@"\[data-pin=""hold""\] iframe\s*\{[^}]*pointer-events:\s*none;", CentralSheet("central.css"));
    }

    [Fact]
    public void Zentrale_Bereich_Aufgaben_nach_den_Reviews_von_Task_8()
    {
        var tasks = CentralSheet("central-tasks.css");
        // Kopf, Hinweise, Körper und Fuß des Formulars mit derselben Inhaltsbreite wie das Detail (höchstens 880 px);
        // Fläche und Trennlinien gehen über die ganze Spalte.
        const string Rest = @"max\(var\(--wb-space-6\), 100% - 880px - var\(--wb-space-6\)\)";
        Assert.Matches(@"\.wb-tform-fhead,\s*\.wb-tform-fbody,\s*\.wb-tform-ffoot\s*\{[^}]*padding-right:\s*" + Rest + ";", tasks);
        Assert.Matches(@"\.wb-tform-fnotice\s*\{[^}]*margin-right:\s*" + Rest + ";", tasks);
        Assert.True(tasks.IndexOf("padding-right: max(", StringComparison.Ordinal) > tasks.IndexOf(".wb-tform-ffoot {", StringComparison.Ordinal),
            "die Grenze steht nach den Regeln mit padding (sonst überschriebe sie die Kurzform)");
        // Gruppentitel in subtitle (600, --wb-text), 8 px darunter; Feldbeschriftungen bleiben label in --wb-text-2.
        Assert.Matches(@"\.wb-tform-fgroup__title\s*\{[^}]*margin:\s*0 0 var\(--wb-space-2\);[^}]*color:\s*var\(--wb-text\);[^}]*font:\s*600 var\(--wb-fs-subtitle\)/var\(--wb-lh-subtitle\) var\(--wb-font-head\);", tasks);
        // Hinweis und Fehler am Kontrollkästchen bündig mit dem Wort (16 + 8 px) und dicht darunter.
        Assert.Matches(@"\.wb-tform-ffield--check\s*\{[^}]*row-gap:\s*2px;", tasks);
        Assert.Matches(@"\.wb-tform-ffield--check > \.wb-tform-ffield__hint,\s*\.wb-tform-ffield--check > \.wb-tform-ffield__error\s*\{[^}]*padding-left:\s*24px;", tasks);
        // gewählter Vorschlag mit Haken E73E, Akzentrand und Fläche der Wahl; im Kontrastmodus Highlight.
        Assert.Matches(@"\.wb-tform-fchip\.wb-chip\[aria-pressed=""true""\]\s*\{[^}]*border-color:\s*var\(--wb-accent\);[^}]*background:\s*var\(--wb-selected\);[^}]*color:\s*var\(--wb-text\);", tasks);
        Assert.Matches(@"\.wb-tform-fchip\.wb-chip\[aria-pressed=""true""\]::before\s*\{[^}]*content:\s*""\\E73E"";", tasks);
        // „Im Explorer zeigen“ und „Weitere Aktionen“ brechen nur zusammen um.
        Assert.Matches(@"\.wb-tarea__actgroup\s*\{[^}]*display:\s*inline-flex;[^}]*flex-wrap:\s*nowrap;[^}]*gap:\s*var\(--wb-space-2\);", tasks);
        // die Kennzahl „Modell“ ist Text (body 600, bis zwei Zeilen), keine Zahl.
        Assert.Matches(@"\.wb-fig__v\.wb-tarea__figtext\s*\{[^}]*font:\s*600 var\(--wb-fs-body\)/var\(--wb-lh-body\) var\(--wb-font-text\);[^}]*white-space:\s*normal;[^}]*overflow-wrap:\s*anywhere;[^}]*-webkit-line-clamp:\s*2;", tasks);
        // Am Band dimmt nur der Inhalt (die dunkle Fläche wird hell sonst schiefergrau).
        Assert.Matches(@"\.wb-band\[data-form-dim=""true""\]\s*\{[^}]*opacity:\s*1;", tasks);
        Assert.Matches(@"\.wb-band\[data-form-dim=""true""\] > \*\s*\{[^}]*opacity:\s*0\.55;", tasks);
        // Die Gruppe „Auftrag“ verengt die Karte nicht (keine eigene Breite); ihr Fokusring liegt um die Karte.
        Assert.DoesNotMatch(@"\.wb-tarea__promptbox\s*\{[^}]*max-width:\s*72ch", tasks);
        Assert.Matches(@"\.wb-app \.wb-tarea__promptbox:focus-visible\s*\{[^}]*outline:\s*none;", tasks);
        Assert.Matches(@"\.wb-app \.wb-tarea__promptbox:focus-visible > \.wb-tarea__prompt\s*\{[^}]*outline:\s*2px solid var\(--wb-focus\);[^}]*outline-offset:\s*2px;", tasks);
        // auf niedriger Fläche (Zoom 200 %) rollt der Kopf mit, der Tastenhinweis entfällt, der Fuß bleibt stehen.
        Assert.Matches(@"\.wb-tarea__form\s*\{[^}]*container:\s*wb-tformh\s*/\s*size;", tasks);
        var low = tasks[tasks.IndexOf("@container wb-tformh (max-height: 479px)", StringComparison.Ordinal)..];
        Assert.Matches(@"^@container wb-tformh \(max-height: 479px\) \{\s*\.wb-tform-fpanel\s*\{[^}]*overflow-y:\s*auto;", low);
        Assert.Matches(@"\.wb-tform-fbody\s*\{[^}]*flex:\s*none;[^}]*overflow:\s*visible;", low);
        Assert.Matches(@"\.wb-tform-fhead__keys\s*\{[^}]*display:\s*none;", low);
        Assert.Matches(@"\.wb-tform-ffoot\s*\{[^}]*position:\s*sticky;[^}]*bottom:\s*0;", low);
        var forced = string.Join("\n", ForcedBlocksOf(tasks));
        Assert.Matches(@"\.wb-tform-fchip\.wb-chip\[aria-pressed=""true""\]\s*\{[^}]*border-color:\s*Highlight;", forced);
    }

    [Fact]
    public void Grundklassen_Segment_und_Abzeichen_im_Cockpit()
    {
        // .wb-seg und .wb-badge stehen im Bereich der Grundklassen von cockpit.css; central.css hat keine Regel mehr,
        // deren Selektor damit beginnt (auch nicht im Kontrastmodus oder in der Enge).
        var area = WerkbankArea();
        foreach (var selector in new[] { ".wb-seg", ".wb-seg__opt", ".wb-seg__opt[aria-checked=\"true\"]", ".wb-seg__opt[aria-selected=\"true\"]", ".wb-badge" })
            Assert.Matches(@"(^|[}\s,])" + Regex.Escape(selector) + @"\s*[,{]", area);
        var central = Comment().Replace(File.ReadAllText(Path.Combine(SourceWwwroot(), "css", "central.css")), "");
        foreach (Match rule in Rule().Matches(Regex.Replace(central, @"@(media|supports|container|keyframes)[^{]*\{", "")))
            Assert.All(rule.Groups[1].Value.Split(',').Select(s => s.Trim()), s =>
                Assert.False(s.StartsWith(".wb-seg", StringComparison.Ordinal) || s.StartsWith(".wb-badge", StringComparison.Ordinal),
                    $"central.css: Regel „{s}“ gehört in die Grundklassen von cockpit.css"));
    }

    [Fact]
    public void Grundklasse_gewaehlt_gilt_fuer_Radio_und_Reiter()
    {
        // die Regel „gewählt“ der Grundklassen hat beide Selektoren (aria-checked: Radiogruppe, aria-selected:
        // Reiterleiste des Agentenfensters), ebenso der Block für den Kontrastmodus.
        var area = WerkbankArea();
        Assert.Matches(@"\.wb-seg__opt\[aria-checked=""true""\],\s*\.wb-seg__opt\[aria-selected=""true""\]\s*\{[^}]*background:\s*var\(--wb-seg-selected\);", area);
        var forced = string.Join("\n", ForcedBlocksOf(area));
        Assert.Matches(@"\.wb-seg__opt\[aria-checked=""true""\],\s*\.wb-seg__opt\[aria-selected=""true""\]\s*\{[^}]*outline:\s*2px solid Highlight;", forced);
    }

    [Fact]
    public void Zentrale_ohne_Segment_als_Reiter()
    {
        // die Zentrale nutzt .wb-seg__opt nur mit role="radio"; die zweite Selektor-Zeile der Grundklasse
        // ändert dort nichts.
        var root = SourceWwwroot();
        var files = new List<string> { Path.Combine(root, "central.html") };
        files.AddRange(Directory.GetFiles(Path.Combine(root, "js"), "central*.js"));
        foreach (var file in files)
            foreach (var line in File.ReadAllLines(file).Where(l => l.Contains("wb-seg__opt", StringComparison.Ordinal)))
                Assert.True(line.Contains("role=\"radio\"", StringComparison.Ordinal) || line.Contains("role: 'radio'", StringComparison.Ordinal),
                    $"{Path.GetFileName(file)}: .wb-seg__opt ohne role radio: {line.Trim()}");
    }

    [Fact]
    public void Werkbank_nur_auf_umgezogenen_Seiten()
    {
        var root = SourceWwwroot();
        foreach (var page in Directory.GetFiles(root, "*.html"))
        {
            var text = File.ReadAllText(page);
            var surface = Path.GetFileName(page) == "central.html" ? "central" : "cockpit";
            Assert.Matches(@"<html lang=""de"" data-surface=""" + surface + @"""\s*>", text);
        }
        // „die Stylesheets der Zentrale“ sind alle css/central*.css aus der Liste in central.html.
        var centralSheets = CentralSheets();
        var centralNames = centralSheets.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (name, centralCss) in centralSheets.Append(("cockpit.css (Bereich der Werkbank)", WerkbankArea())))
        {
            var uses = Regex.Matches(centralCss, @"var\(\s*(--[\w-]+)").Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.NotEmpty(uses);
            Assert.All(uses, v => Assert.StartsWith("--wb-", v, StringComparison.Ordinal));
            Assert.DoesNotContain("var(--color-", centralCss, StringComparison.Ordinal);
            Assert.DoesNotContain("var(--state-", centralCss, StringComparison.Ordinal);
        }
        // Bereich in cockpit.css: genau einer, innen jeder Selektor mit .wb-.
        var area = WerkbankArea();
        foreach (Match rule in Rule().Matches(Regex.Replace(area, @"@(media|supports|keyframes)[^{]*\{", "")))
        {
            var head = rule.Groups[1].Value.Trim();
            if (head is "to" or "from")
                continue;
            Assert.All(head.Split(',').Select(s => s.Trim()), s => Assert.StartsWith(".wb-", s, StringComparison.Ordinal));
        }
        Assert.Contains("@keyframes wb-spin", area, StringComparison.Ordinal);
        Assert.Matches(@"@supports\s+not\s*\(\s*backdrop-filter", area);
        Assert.Matches(@"@media\s*\(\s*prefers-reduced-transparency\s*:\s*reduce\s*\)", area);
        Assert.Matches(@"@media\s*\(\s*forced-colors\s*:\s*active\s*\)\s*\{[^{}]*\.wb-glass", area);
        Assert.Matches(@"@media\s*\(\s*prefers-reduced-motion\s*:\s*reduce\s*\)\s*\{[^{}]*\.wb-st--running \.wb-icon--spin\s*\{\s*animation:\s*none;", area);
        Assert.Matches(@"\.wb-icon\s*\{[^}]*width:\s*16px;[^}]*height:\s*16px;[^}]*font-size:\s*16px;", area);
        Assert.Matches(@"\.wb-icon--small\s*\{[^}]*width:\s*12px;[^}]*height:\s*12px;[^}]*font-size:\s*12px;", area);
        Assert.Matches(@"\.wb-icon--head\s*\{[^}]*width:\s*20px;[^}]*height:\s*20px;[^}]*font-size:\s*20px;", area);
        Assert.Matches(@"\.wb-icon--large\s*\{[^}]*width:\s*32px;[^}]*height:\s*32px;[^}]*font-size:\s*32px;", area);
        Assert.Matches(@"\.wb-st--running \.wb-icon--spin\s*\{[^}]*animation:\s*wb-spin 1\.6s linear infinite;", area);
        foreach (var selector in new[] { ".wb-kbd", ".wb-count", ".wb-chip", ".wb-chip > .wb-icon", ".wb-chip--state", ".wb-chip__text", ".wb-glass" })
            Assert.Matches(@"(?m)^\s*" + Regex.Escape(selector) + @"\s*\{", area);
        // Die verschobenen Selektoren stehen in keiner Regel mehr in central*.css (nur noch Verweise in Kommentaren).
        string[] moved = [".wb-icon", ".wb-icon--small", ".wb-icon--head", ".wb-icon--large", ".wb-kbd", ".wb-count", ".wb-chip", ".wb-chip > .wb-icon",
                          ".wb-chip--state", ".wb-chip__text", ".wb-glass", ".wb-st--running .wb-icon--spin"];
        foreach (var (name, css) in centralSheets)
            foreach (Match rule in Rule().Matches(css))
                foreach (var selector in rule.Groups[1].Value.Split(',').Select(s => s.Trim()))
                    Assert.False(moved.Contains(selector), $"{name}: „{selector}“ steht seit Teil 0 in cockpit.css");
        // Jede nach cockpit.css (5.1); in keiner anderen Seite
        var html = CentralPlain();
        foreach (var name in centralNames)
            Assert.True(html.IndexOf($"href=\"css/{name}\"", StringComparison.Ordinal) > html.IndexOf("href=\"css/cockpit.css\"", StringComparison.Ordinal),
                $"{name} steht nicht nach cockpit.css");
        foreach (var page in Directory.GetFiles(root, "*.html").Where(p => Path.GetFileName(p) != "central.html"))
            Assert.DoesNotMatch(@"css/central[\w-]*\.css", File.ReadAllText(page));
    }

    [Fact]
    public void Zentrale_Fahrplan_und_Kurzform_nach_4_4_und_4_14()
    {
        // Karte 76 px hoch mit Radius, Rand und Grund der Karten;
        // Achse 2 px --wb-track, „jetzt“ 2 px --wb-accent mit dem Wort in --wb-accent-text, Striche 3 × 16 px in der Farbe ihres
        // Zustands, laufend ein Balken 6 px in --wb-state-running, Ringe 10 × 10 px mit Rand 2 px --wb-accent-text und innen
        // --wb-card; Ziele für die Maus mindestens 12 px (8, Klickziele); unter 640 px Breite der Detailseite kein Fahrplan
        // (Containerabfrage); Kontrastmodus: Achse und Striche CanvasText, „jetzt“ und Ringe Highlight.
        var tasks = CentralSheet("central-tasks.css");
        Assert.Matches(@"\.wb-plan\s*\{[^}]*height:\s*76px;[^}]*padding:\s*8px var\(--wb-space-4\) 6px;[^}]*border:\s*1px solid var\(--wb-card-line\);"
            + @"[^}]*border-radius:\s*var\(--wb-radius-card\);[^}]*background:\s*var\(--wb-card\);", tasks);
        Assert.Matches(@"\.wb-plan__track\s*\{[^}]*height:\s*2px;[^}]*background:\s*var\(--wb-track\);", tasks);
        Assert.Matches(@"\.wb-plan__now\s*\{[^}]*width:\s*2px;[^}]*background:\s*var\(--wb-accent\);", tasks);
        Assert.Matches(@"\.wb-plan__nowl\s*\{[^}]*color:\s*var\(--wb-accent-text\);", tasks);
        Assert.Matches(@"\.wb-plan__run::before\s*\{[^}]*width:\s*3px;[^}]*height:\s*16px;[^}]*background:\s*currentColor;", tasks);
        Assert.Matches(@"\.wb-plan__bar::before\s*\{[^}]*height:\s*6px;[^}]*background:\s*var\(--wb-state-running\);", tasks);
        Assert.Matches(@"\.wb-plan__ring::before\s*\{[^}]*width:\s*10px;[^}]*height:\s*10px;[^}]*border:\s*2px solid var\(--wb-accent-text\);"
            + @"[^}]*background:\s*var\(--wb-card\);", tasks);
        Assert.Matches(@"\.wb-plan__run\s*\{[^}]*width:\s*12px;", tasks);
        Assert.Matches(@"\.wb-plan__ring\s*\{[^}]*width:\s*14px;[^}]*height:\s*14px;", tasks);
        var small = Regex.Match(tasks, @"@container\s+wb-tarea\s*\(\s*max-width:\s*639px\s*\)\s*\{");
        Assert.True(small.Success, "Fahrplan unter 640 px fehlt");
        Assert.Matches(@"\.wb-tarea__plan\s*\{[^}]*display:\s*none;", Block(tasks, small.Index + small.Length - 1));
        var forced = string.Join("\n", ForcedBlocksOf(tasks));
        Assert.Matches(@"\.wb-plan__track,\s*\.wb-plan__run::before\s*\{[^}]*background:\s*CanvasText;", forced);
        Assert.Matches(@"\.wb-plan__now,\s*\.wb-plan__bar::before\s*\{[^}]*background:\s*Highlight;", forced);
        Assert.Matches(@"\.wb-plan__ring::before,\s*\.wb-plan__ring--n\s*\{[^}]*border-color:\s*Highlight;", forced);
        // forced-color-adjust erbt – Uhrzeiten, „jetzt“, Beschriftungen und Symbole (Kinder der Achse) wieder
        // in den Systemfarben; nur die gezeichneten Formen behalten ihr eigenes none.
        Assert.Matches(@"\.wb-plan__hours,\s*\.wb-plan__nowl,\s*\.wb-plan__marks\s*\{[^}]*forced-color-adjust:\s*auto;", forced);
        Assert.Matches(@"\.wb-plan__run::before,\s*\.wb-plan__bar::before,\s*\.wb-plan__ring::before,\s*\.wb-plan__ring--n,\s*\.wb-plan__now\s*\{[^}]*forced-color-adjust:\s*none;",
            forced);
        // Striche 2 px höher (Luft zu den Uhrzeiten), Ring mit Zahl als Pille (ab 10), „+‹n›“ leise,
        // rechtsbündige Beschriftung am Rand.
        Assert.Matches(@"\.wb-plan__run\s*\{[^}]*top:\s*-9px;", tasks);
        Assert.Matches(@"\.wb-plan__ring--n\s*\{[^}]*min-width:\s*16px;[^}]*padding:\s*0 3px;[^}]*border-radius:\s*8px;[^}]*transform:\s*translateX\(-50%\);",
            tasks);
        Assert.Matches(@"\.wb-plan__labx\s*\{[^}]*color:\s*var\(--wb-text-3\);", tasks);
        Assert.Matches(@"\.wb-plan__lab--end\s*\{[^}]*margin-left:\s*5px;[^}]*transform:\s*translateX\(-100%\);", tasks);
        Assert.Matches(@"\.wb-tarea-digest__icon\[data-tone=""muted""\]\s*\{[^}]*color:\s*var\(--wb-text-3\);", tasks);
        // Kurzform auf den Projektseiten (4.14): Karte wie die Karten der Detailseite, Farbe je Ton.
        Assert.Matches(@"\.wb-tarea-digest\s*\{[^}]*border:\s*1px solid var\(--wb-card-line\);[^}]*border-radius:\s*var\(--wb-radius-card\);"
            + @"[^}]*background:\s*var\(--wb-card\);", tasks);
        Assert.Matches(@"\.wb-tarea-digest__icon\[data-tone=""warn""\]\s*\{[^}]*color:\s*var\(--wb-warn\);", tasks);
        Assert.Matches(@"\.wb-tarea-digest__icon\[data-tone=""accent""\]\s*\{[^}]*color:\s*var\(--wb-accent-text\);", tasks);
        // Die Karte baut central-tasks-plan.js aus festen Vorlagen; central.html hat nur den Platz (#central-tasks-plan-slot).
        Assert.DoesNotContain("wb-plan", Regex.Replace(Read("central.html"), "<!--.*?-->", "", RegexOptions.Singleline), StringComparison.Ordinal);
    }

    [Fact]
    public void Zentrale_Glas_Fokus_und_Kontrastmodus()
    {
        // über alle Stylesheets der Zentrale.
        var css = CentralCss();
        // Glas (4.10): backdrop-filter nur unter .wb-glass bzw. dessen Rückfall; nie für Liste, Detailseite, Tabellen, Kopf, Band.
        foreach (Match rule in Rule().Matches(css))
        {
            if (!rule.Groups[2].Value.Contains("backdrop-filter", StringComparison.Ordinal))
                continue;
            foreach (var selector in rule.Groups[1].Value.Split(',').Select(s => s.Trim()))
                Assert.True(selector.Contains("wb-glass", StringComparison.Ordinal) || rule.Groups[2].Value.Contains("none", StringComparison.Ordinal),
                    $"backdrop-filter unter „{selector}“ – Glas nur über .wb-glass");
        }
        Assert.Matches(@"@supports\s+not\s*\(\s*\(?\s*backdrop-filter", css);
        Assert.Matches(@"@media\s*\(\s*prefers-reduced-transparency\s*:\s*reduce\s*\)", css);
        Assert.Matches(@"@media\s*\(\s*forced-colors\s*:\s*active\s*\)", css);
        Assert.Matches(@"@media\s*\(\s*prefers-reduced-motion\s*:\s*reduce\s*\)", css);
        // Fokusring der Werkbank nur für den sichtbaren Fokus (wie Fokusfarbe_nur_für_den_sichtbaren_Fokus mit --wb-focus).
        var rules = Rule().Matches(css).Where(m => m.Groups[2].Value.Contains("var(--wb-focus)", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(rules);
        foreach (var rule in rules)
            Assert.All(rule.Groups[1].Value.Split(',').Select(s => s.Trim()), s => Assert.Contains(":focus-visible", s, StringComparison.Ordinal));
        // Kontrastmodus: Regeln für den Schalter, für Füllungen mit Stufe über deren Spezifität und für die Kinder
        // der gewählten Zeile.
        var block = CentralForced();
        Assert.NotEqual("", block);
        foreach (var part in new[] { ".wb-switch__track::after", ".wb-switch[aria-checked=\"true\"] .wb-switch__track",
                                     ":is(.wb-ctx > i, .wb-progress__fill, .wb-quota__fill)[class]", ".wb-row[aria-selected=\"true\"] *",
                                     ".wb-row[aria-selected=\"true\"] .wb-ctx > i", ".wb-dot" })
            Assert.Contains(part, block, StringComparison.Ordinal);
        // Enge Fenster: verdichtete Kopfzeile unter 1180 px, Umbruch statt Abschneiden, Liste mit Mindesthöhe.
        Assert.Matches(@"@media\s*\(\s*max-width\s*:\s*1180px\s*\)", css);
        Assert.Matches(@"\.wb-head\s*\{[^}]*flex-wrap:\s*wrap;", css);
        Assert.Matches(@"\.wb-list\s*\{[^}]*min-height:\s*112px;", css);
        Assert.Matches(@"\.wb-band\s*\{[^}]*overflow-y:\s*auto;", css);
        // Kein text-transform: uppercase (4.2), keine Schrift aus dem Netz.
        Assert.DoesNotContain("uppercase", css, StringComparison.Ordinal);
        Assert.DoesNotContain("url(", css, StringComparison.Ordinal);
        Assert.DoesNotContain("@font-face", css, StringComparison.Ordinal);
    }

    [Fact]
    public void Zentrale_Bereich_Artefakte_Reiter_Bereich_und_Gestaltung()
    {
        // Reiter zwischen „Dateien“ und „Aufgaben“,
        // nie gesperrt, Name über aria-label, Zahl nur fürs Auge, kein Punkt; Bereich als tabpanel (verborgen) mit festem Gerüst.
        var html = CentralPlain();
        var tab = OpeningTag(html, "central-tab-artifacts");
        foreach (var part in new[] { "class=\"wb-tab\"", "role=\"tab\"", "aria-selected=\"false\"", "aria-controls=\"central-panel-artifacts\"",
                                     "tabindex=\"-1\"", "aria-label=\"Artefakte\"" })
            Assert.Contains(part, tab, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-disabled", tab, StringComparison.Ordinal);
        Assert.Contains("&#xE8A1;</span>Artefakte<span class=\"wb-count\" aria-hidden=\"true\" hidden></span></button>", html, StringComparison.Ordinal);
        var files = html.IndexOf("id=\"central-tab-files\"", StringComparison.Ordinal);
        var artifacts = html.IndexOf("id=\"central-tab-artifacts\"", StringComparison.Ordinal);
        var tasks = html.IndexOf("id=\"central-tab-tasks\"", StringComparison.Ordinal);
        Assert.True(files < artifacts && artifacts < tasks, "Reiter „Artefakte“ zwischen „Dateien“ und „Aufgaben“ (G4 a)");
        var pane = OpeningTag(html, "central-panel-artifacts");
        foreach (var part in new[] { "class=\"wb-detail-pane\"", "role=\"tabpanel\"", "aria-labelledby=\"central-tab-artifacts\"", " hidden" })
            Assert.Contains(part, pane, StringComparison.Ordinal);
        Assert.Matches("""^<main class="wb-detail wb-artarea" id="central-artifacts-area" tabindex="-1" aria-label="Artefakte">$""",
            OpeningTag(html, "central-artifacts-area"));
        var area = html[html.IndexOf("id=\"central-panel-artifacts\"", StringComparison.Ordinal)..html.IndexOf("id=\"central-panel-tasks\"", StringComparison.Ordinal)];
        // Reihenfolge im Gerüst (4.4, 4.5, 4.6): Kopf, Quellenzeile, Lesezeile, Leisten, Werkzeugleiste; dann Liste, Detail, leerer Zustand.
        var order = new[] { "central-artifacts-scroll\"", "central-artifacts-top\"", "central-artifacts-title\"", "central-artifacts-chips\"", "central-artifacts-source\"",
                            "central-artifacts-reading\"", "central-artifacts-reading-bar\"", "central-artifacts-bars\"", "central-artifacts-toolbar\"",
                            "central-artifacts-search\"", "central-artifacts-search-clear\"", "central-artifacts-sort\"", "central-artifacts-deleted\"",
                            "central-artifacts-split\"", "central-artifacts-list-scroll\"", "central-artifacts-loading\"", "central-artifacts-tree\"",
                            "central-artifacts-empty\"", "central-artifacts-sub\"", "central-artifacts-sub-act\"", "central-artifacts-detail\"",
                            "central-artifacts-wide\"" };
        var at = order.Select(id => area.IndexOf("id=\"" + id, StringComparison.Ordinal)).ToList();
        Assert.All(at, i => Assert.True(i >= 0));
        Assert.Equal(at.Order().ToList(), at);
        Assert.Contains("aria-describedby=\"central-artifacts-chips\"", OpeningTag(html, "central-artifacts-title"), StringComparison.Ordinal);
        Assert.Contains(">Aus den Sitzungen auf diesem Rechner; Titel und „gelöscht“ nach ihrem letzten Stand.</p>", area, StringComparison.Ordinal);
        var bar = OpeningTag(html, "central-artifacts-reading-bar");
        foreach (var part in new[] { "role=\"progressbar\"", "aria-label=\"Nachlesen\"", "aria-valuemin=\"0\"", "aria-valuemax=\"100\"" })
            Assert.Contains(part, bar, StringComparison.Ordinal);
        var search = OpeningTag(html, "central-artifacts-search");
        foreach (var part in new[] { "type=\"search\"", "placeholder=\"Name suchen\"", "aria-label=\"Artefakte nach Namen suchen\"" })
            Assert.Contains(part, search, StringComparison.Ordinal);
        Assert.Contains("role=\"search\"", area, StringComparison.Ordinal);
        var sort = OpeningTag(html, "central-artifacts-sort");
        foreach (var part in new[] { "role=\"radiogroup\"", "aria-label=\"Sortierung\"" })
            Assert.Contains(part, sort, StringComparison.Ordinal);
        foreach (var (value, label) in new[] { ("recent", "Zuletzt"), ("name", "Name"), ("created", "Erstellt") })
            Assert.Matches($"""<button type="button" class="wb-seg__opt" role="radio" data-sort="{value}" aria-checked="(true|false)" tabindex="(0|-1)">{label}</button>""", area);
        var deleted = OpeningTag(html, "central-artifacts-deleted");
        foreach (var part in new[] { "class=\"wb-switch wb-artarea__deleted\"", "role=\"switch\"", "aria-checked=\"false\"", " hidden" })
            Assert.Contains(part, deleted, StringComparison.Ordinal);
        Assert.Contains("</span>Gelöschte zeigen<span class=\"wb-artarea__n\" aria-hidden=\"true\"></span></button>", area, StringComparison.Ordinal);
        Assert.Equal("<ul class=\"wb-artarea__tree\" id=\"central-artifacts-tree\" role=\"tree\" aria-label=\"Artefakte und Bezüge\" aria-busy=\"true\">",
            OpeningTag(html, "central-artifacts-tree"));
        var loading = area[area.IndexOf("id=\"central-artifacts-loading\"", StringComparison.Ordinal)..area.IndexOf("id=\"central-artifacts-tree\"", StringComparison.Ordinal)];
        Assert.Equal(6, Regex.Matches(loading, "class=\"wb-artarea__skel\" aria-hidden=\"true\"").Count);
        Assert.Contains("<span class=\"visually-hidden\" role=\"status\">Artefakte werden gelesen …</span>", loading, StringComparison.Ordinal);
        Assert.Contains("role=\"presentation\"", OpeningTag(html, "central-artifacts-sub"), StringComparison.Ordinal);
        Assert.Contains("data-act=\"all-projects\">Alle Projekte zeigen</button>", area, StringComparison.Ordinal);
        foreach (var id in new[] { "central-artifacts-reading", "central-artifacts-search-clear", "central-artifacts-deleted", "central-artifacts-empty",
                                   "central-artifacts-sub", "central-artifacts-wide" })
            Assert.Contains(" hidden", OpeningTag(html, id), StringComparison.Ordinal);
        Assert.DoesNotContain(" hidden", OpeningTag(html, "central-artifacts-source"), StringComparison.Ordinal);   // hält beim Laden die Höhe (4.12)

        // Stile: eigene Datei nach central-tasks.css, nur Klassen mit den Präfixen des Bereichs (.wb-art…, .wb-hit…; nie .wb-a…).
        var css = CentralSheet("central-artifacts.css");
        foreach (Match rule in Rule().Matches(css))
        {
            foreach (var raw in rule.Groups[1].Value.Split(','))
            {
                var selector = raw.Trim();
                if (selector.Length == 0 || selector.StartsWith('@') || Regex.IsMatch(selector, @"^(from|to|\d+%)$"))
                    continue;
                Assert.True(selector.Contains(".wb-art", StringComparison.Ordinal) || selector.Contains(".wb-hit", StringComparison.Ordinal),
                    $"central-artifacts.css: „{selector}“ ohne Präfix des Bereichs");
            }
        }
        Assert.DoesNotMatch(@"@keyframes|animation", css);   // keine Bewegung
        // Zweiteilung (4.4): Liste minmax(380px, min(44 %, 620px)) | Detail; unter 880 px untereinander (Liste 45 %), Rollfläche um Kopf
        // und Teilung, ohne Auswahl nimmt die Liste die Höhe; benannter Behälter wb-artarea.
        Assert.Matches(@"\.wb-detail\.wb-artarea\s*\{[^}]*padding:\s*0;[^}]*container:\s*wb-artarea\s*/\s*inline-size;", css);
        Assert.Matches(@"\.wb-artarea__split\s*\{[^}]*grid-template-columns:\s*minmax\(380px, min\(44%, 620px\)\) minmax\(0, 1fr\);", css);
        var narrow = Regex.Match(css, @"@container\s+wb-artarea\s*\(\s*max-width:\s*879px\s*\)\s*\{");
        Assert.True(narrow.Success, "Zweiteilung unter 880 px fehlt");
        var narrowCss = Block(css, narrow.Index + narrow.Length - 1);
        Assert.Matches(@"\.wb-artarea__scroll\s*\{[^}]*overflow-y:\s*auto;", narrowCss);
        Assert.Matches(@"\.wb-artarea__split\s*\{[^}]*height:\s*100%;[^}]*grid-template-columns:\s*minmax\(0, 1fr\);[^}]*grid-template-rows:\s*minmax\(0, 45%\) minmax\(0, 1fr\);",
            narrowCss);
        Assert.Matches(@"\.wb-artarea__split\[data-pick=""none""\]\s*\{[^}]*grid-template-rows:\s*minmax\(0, 1fr\) auto;", narrowCss);
        var small = Regex.Match(css, @"@container\s+wb-artarea\s*\(\s*max-width:\s*639px\s*\)\s*\{");
        Assert.True(small.Success, "Regeln unter 640 px fehlen");
        Assert.Matches(@"\.wb-artarea__chips \.wb-chip--path\s*\{[^}]*display:\s*none;", Block(css, small.Index + small.Length - 1));
        // Zeilen (4.7): Artefakt 48 px, Bezug 32 px, „weitere“ 28 px; gewählt --wb-selected mit Strich 3 px --wb-accent; Marke „gelöscht“
        // gestrichelt; Balken der Lesezeile 160 × 4.
        Assert.Matches(@"\.wb-artrow--a\s*\{[^}]*min-height:\s*48px;", css);
        Assert.Matches(@"\.wb-artrow--b\s*\{[^}]*min-height:\s*32px;", css);
        Assert.Matches(@"\.wb-artrow--m\s*\{[^}]*min-height:\s*28px;", css);
        Assert.Matches(@"\.wb-artrow\[aria-selected=""true""\]\s*\{[^}]*background:\s*var\(--wb-selected\);", css);
        Assert.Matches(@"\.wb-artrow\[aria-selected=""true""\]::before\s*\{[^}]*width:\s*3px;[^}]*background:\s*var\(--wb-accent\);", css);
        Assert.Matches(@"\.wb-artmark\s*\{[^}]*border:\s*1px dashed var\(--wb-field-border\);", css);
        Assert.Matches(@"\.wb-artarea__progress\s*\{[^}]*width:\s*160px;", css);
        // die Sitzung kürzt bis auf 4 em (Bezug 3 em) vor dem Projekt; das Projekt kürzt erst danach. Grundbreite 0
        // für die Sitzung (gewichtetes Schrumpfen kürzte das Projekt schon um Bruchteile eines Pixels, gemessen); Zeile 2 läuft nie über,
        // unter 440 px Listenbreite ohne „‹n› Bezüge“.
        Assert.Matches(@"\.wb-artrow__sess\s*\{[^}]*flex:\s*1 1 0%;[^}]*min-width:\s*4em;", css);
        Assert.Matches(@"\.wb-artrow__bs\s*\{[^}]*flex:\s*1 1 0%;[^}]*min-width:\s*3em;", css);
        Assert.Matches(@"\.wb-artrow__proj\s*\{[^}]*flex:\s*0 1 auto;", css);
        Assert.Matches(@"\.wb-artrow__bp\s*\{[^}]*flex:\s*0 1 auto;", css);
        Assert.Matches(@"\.wb-artrow__l2\s*\{[^}]*overflow:\s*hidden;", css);
        var listNarrow = Regex.Match(css, @"@container\s+wb-artarea-list\s*\(\s*max-width:\s*439px\s*\)\s*\{");
        Assert.True(listNarrow.Success, "„‹n› Bezüge“ unter 440 px Listenbreite fehlt");
        Assert.Matches(@"\.wb-artrow__n\s*\{[^}]*display:\s*none;", Block(css, listNarrow.Index + listNarrow.Length - 1));
        // gelöscht auch die Zeit in --wb-text-3; Ordner-Zeile als umbrechende Zeile ohne Versatz des Textknopfs, leere
        // Zustände an derselben Kante; Zeiger als Knopf nur am echten Pfeil.
        Assert.Matches(@"\.wb-artrow--gone \.wb-artrow__time\s*\{[^}]*color:\s*var\(--wb-text-3\);", css);
        Assert.Matches(@"\.wb-artarea__sub\s*\{[^}]*display:\s*flex;[^}]*flex-wrap:\s*wrap;[^}]*column-gap:\s*6px;", css);
        Assert.DoesNotMatch(@"\.wb-artarea__sub \.wb-linkbtn\s*\{[^}]*margin-left", css);
        Assert.Matches(@"\.wb-artarea__empty\s*\{[^}]*margin:\s*18px 6px;[^}]*padding-inline:\s*8px;", css);
        Assert.Matches(@"\.wb-artrow\[aria-expanded\] \.wb-artrow__twisty\s*\{[^}]*cursor:\s*pointer;", css);
        Assert.DoesNotMatch(@"(^|\n)\.wb-artrow__twisty\s*\{[^}]*cursor:\s*pointer;", css);   // nur unter [aria-expanded]
        // Kontrastmodus (10): gewählte Zeile Highlight, Marke „gelöscht“ mit Rand CanvasText, Balken mit Rand, Platzhalter in GrayText.
        var forced = string.Join("\n", ForcedBlocksOf(css));
        foreach (var part in new[] { ".wb-artrow[aria-selected=\"true\"]", "Highlight", ".wb-artmark", "CanvasText", ".wb-artarea__progress", ".wb-artarea__skel::before" })
            Assert.Contains(part, forced, StringComparison.Ordinal);
        // Symbole als \uXXXX, keine wörtlichen Zeichen der Private Use Area im Quelltext.
        foreach (var file in new[] { "central-artifacts-format.js", "central-artifacts-view.js", "central-artifacts.js", "central-artifacts-detail.js" })
            Assert.DoesNotMatch("[\uE000-\uF8FF]", Read("js", file));
    }

    [Fact]
    public void Zentrale_Bereich_Statistik_Reiter_Bereich_und_Gestaltung()
    {
        // fünfter und letzter Reiter „Statistik“ mit E9D2, nie
        // gesperrt, ohne Zahl und Punkt; Bereich als tabpanel (verborgen) mit main.wb-detail.wb-statarea und dem festen Gerüst.
        var html = CentralPlain();
        var tab = OpeningTag(html, "central-tab-stats");
        foreach (var part in new[] { "class=\"wb-tab\"", "role=\"tab\"", "aria-selected=\"false\"", "aria-controls=\"central-panel-stats\"", "tabindex=\"-1\"" })
            Assert.Contains(part, tab, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-disabled", tab, StringComparison.Ordinal);
        Assert.Contains("<span class=\"wb-icon\" aria-hidden=\"true\">&#xE9D2;</span>Statistik</button>", html, StringComparison.Ordinal);
        var areas = html[html.IndexOf("id=\"central-areas\"", StringComparison.Ordinal)..html.IndexOf("id=\"central-panel\"", StringComparison.Ordinal)];
        Assert.Equal(["central-tab-sessions", "central-tab-files", "central-tab-artifacts", "central-tab-tasks", "central-tab-stats"],
            Regex.Matches(areas, "id=\"(central-tab-[a-z]+)\"").Select(m => m.Groups[1].Value).ToList());
        var statsTab = areas[areas.IndexOf("id=\"central-tab-stats\"", StringComparison.Ordinal)..];
        statsTab = statsTab[..statsTab.IndexOf("</button>", StringComparison.Ordinal)];
        Assert.DoesNotContain("wb-count", statsTab, StringComparison.Ordinal);   // keine Zahl, kein Punkt (4.1)
        Assert.DoesNotContain("wb-dot", statsTab, StringComparison.Ordinal);
        var pane = OpeningTag(html, "central-panel-stats");
        foreach (var part in new[] { "class=\"wb-detail-pane\"", "role=\"tabpanel\"", "aria-labelledby=\"central-tab-stats\"", " hidden" })
            Assert.Contains(part, pane, StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"central-panel-stats\"", StringComparison.Ordinal) > html.IndexOf("id=\"central-panel-tasks\"", StringComparison.Ordinal),
            "Bereich „Statistik“ nach „Aufgaben“");
        Assert.Matches("""^<main class="wb-detail wb-statarea" id="central-stats-area" aria-label="Statistik">$""", OpeningTag(html, "central-stats-area"));
        var area = html[html.IndexOf("id=\"central-panel-stats\"", StringComparison.Ordinal)..html.IndexOf("id=\"central-toasts\"", StringComparison.Ordinal)];
        // Reihenfolge (4.4): eine Rollfläche um Kopf, Quellenzeile, Zählzeile, Leisten, Sprungleiste und Inhalt (Platzhalter, leer, Abschnitte).
        var order = new[] { "central-stats-scroll\"", "central-stats-top\"", "central-stats-title\"", "central-stats-chips\"", "central-stats-source\"",
                            "central-stats-reading\"", "central-stats-reading-bar\"", "central-stats-bars\"", "central-stats-jump\"", "central-stats-body\"",
                            "central-stats-loading\"", "central-stats-empty\"", "central-stats-sections\"" };
        var at = order.Select(id => area.IndexOf("id=\"" + id, StringComparison.Ordinal)).ToList();
        Assert.All(at, i => Assert.True(i >= 0));
        Assert.Equal(at.Order().ToList(), at);
        Assert.Contains("tabindex=\"-1\"", OpeningTag(html, "central-stats-scroll"), StringComparison.Ordinal);   // Ziel von F6 (9)
        var title = OpeningTag(html, "central-stats-title");
        foreach (var part in new[] { "<h1", "tabindex=\"-1\"", "aria-describedby=\"central-stats-chips\"" })
            Assert.Contains(part, title, StringComparison.Ordinal);
        Assert.Contains(">Statistik</h1>", area, StringComparison.Ordinal);
        Assert.Contains("<span class=\"wb-statarea__badge\" aria-hidden=\"true\"><span class=\"wb-icon\" aria-hidden=\"true\">&#xE9D2;</span></span>", area,
            StringComparison.Ordinal);
        var bar = OpeningTag(html, "central-stats-reading-bar");
        foreach (var part in new[] { "role=\"progressbar\"", "aria-label=\"Zählen\"", "aria-valuemin=\"0\"", "aria-valuemax=\"100\"" })
            Assert.Contains(part, bar, StringComparison.Ordinal);
        var jump = OpeningTag(html, "central-stats-jump");
        foreach (var part in new[] { "role=\"toolbar\"", "aria-label=\"Abschnitte\"", " hidden" })
            Assert.Contains(part, jump, StringComparison.Ordinal);
        Assert.Contains("aria-busy=\"true\"", OpeningTag(html, "central-stats-body"), StringComparison.Ordinal);
        var loading = area[area.IndexOf("id=\"central-stats-loading\"", StringComparison.Ordinal)..area.IndexOf("id=\"central-stats-empty\"", StringComparison.Ordinal)];
        Assert.Equal(3, Regex.Matches(loading, "class=\"wb-statarea__skel[^\"]*\" aria-hidden=\"true\"").Count);
        Assert.Equal(2, Regex.Matches(loading, "wb-statarea__skel--tall").Count);
        Assert.Contains("<span class=\"visually-hidden\" role=\"status\">Statistik wird gelesen …</span>", loading, StringComparison.Ordinal);
        foreach (var id in new[] { "central-stats-reading", "central-stats-jump", "central-stats-empty", "central-stats-sections" })
            Assert.Contains(" hidden", OpeningTag(html, id), StringComparison.Ordinal);
        Assert.DoesNotContain(" hidden", OpeningTag(html, "central-stats-source"), StringComparison.Ordinal);   // hält beim Laden die Höhe (4.14)

        // Stile: eigene Datei nach central-artifacts.css, jede Regel mit dem Präfix .wb-stat… (nie .wb-st… allein: das ist der Zustand).
        var css = CentralSheet("central-stats.css");
        foreach (Match rule in Rule().Matches(css))
        {
            foreach (var raw in rule.Groups[1].Value.Split(','))
            {
                var selector = raw.Trim();
                if (selector.Length == 0 || selector.StartsWith('@'))
                    continue;
                Assert.True(selector.Contains(".wb-stat", StringComparison.Ordinal), $"central-stats.css: „{selector}“ ohne Präfix des Bereichs");
            }
        }
        Assert.DoesNotMatch(@"@keyframes|animation|transition", css);   // keine Bewegung
        Assert.Matches(@"\.wb-detail\.wb-statarea\s*\{[^}]*padding:\s*0;[^}]*overflow:\s*hidden;", css);
        Assert.Matches(@"\.wb-statarea__scroll\s*\{[^}]*overflow:\s*auto;", css);
        // Sprungleiste (4.6): klebt oben, Grund --wb-panel, Linien oben und unten, bricht um; Knöpfe 28 px.
        Assert.Matches(@"\.wb-statarea__nav\s*\{[^}]*position:\s*sticky;[^}]*top:\s*0;[^}]*flex-wrap:\s*wrap;[^}]*border-top:\s*1px solid var\(--wb-line\);"
            + @"[^}]*border-bottom:\s*1px solid var\(--wb-line\);[^}]*background:\s*var\(--wb-panel\);", css);
        Assert.Matches(@"\.wb-statarea__go\s*\{[^}]*height:\s*28px;", css);
        // Inhalt höchstens 1280 px breit mit Innenabstand 0 24 48 (4.4); Abschnitte als benannte Behälter für die schmalen Tabellen.
        Assert.Matches(@"\.wb-statarea__in\s*\{[^}]*box-sizing:\s*border-box;[^}]*max-width:\s*1328px;[^}]*padding:\s*0 var\(--wb-space-6\) 48px;", css);
        Assert.Matches(@"\.wb-stat__sec\s*\{[^}]*margin-top:\s*var\(--wb-space-6\);[^}]*container:\s*wb-statsec\s*/\s*inline-size;", css);
        Assert.Matches(@"\.wb-stat__grid\s*\{[^}]*grid-template-columns:\s*repeat\(auto-fit, minmax\(min\(100%, 520px\), 1fr\)\);[^}]*column-gap:\s*var\(--wb-space-6\);", css);
        Assert.Matches(@"\.wb-statfigs\.wb-figures\s*\{[^}]*grid-template-columns:\s*repeat\(4, minmax\(0, 1fr\)\);", css);
        // Schwellen je Liste – Block unter 860 (--r1: Projekte, Sitzungen), 640 (--r2: Modelle, Effort), 540 (--r3: Agenten),
        // 820 (Dateien mit Spalte „Projekt“) und 650 px (geschätzte Listen); die Zahl vor der Abfrage ist der letzte Pixel des Blocks.
        foreach (var (width, part) in new[] { ("859", ".wb-stattab--r1 thead"), ("639", ".wb-stattab--r2 thead"), ("539", ".wb-stattab--r3 thead"),
                     ("819", ".wb-stattab--wide thead"), ("649", ".wb-stattab--est thead"), ("639", ".wb-statfigs") })
        {
            var narrow = Regex.Matches(css, @"@container\s+wb-statsec\s*\(\s*max-width:\s*" + width + @"px\s*\)\s*\{");
            Assert.True(narrow.Any(m => Block(css, m.Index + m.Length - 1).Contains(part, StringComparison.Ordinal)), $"Containerabfrage unter {width} + 1 px für {part} fehlt");
        }
        // Kein alter gemeinsamer Block für alle genauen Listen: jede Abfrage mit der Obergrenze 1189 trägt ein min-width und nie die Klasse --exact.
        Assert.Empty(Regex.Matches(css, @"@container\s+wb-statsec\s*\(\s*max-width:\s*1189px\s*\)"));
        Assert.DoesNotMatch(@"@container\s+wb-statsec\s*\([^)]*\)\s*\{\s*\.wb-stattab--exact thead", css);
        // Mittelstufe: je Liste von „Mitte ab“ bis „voll ab“ − 1 fallen die Token-Spalten weg und die Rohzeile steht in der Namenszelle.
        foreach (var (min, max, cls) in new[] { ("860", "1189", "r1"), ("640", "969", "r2"), ("540", "869", "r3") })
        {
            var mid = Regex.Match(css, @"@container\s+wb-statsec\s*\(\s*min-width:\s*" + min + @"px\s*\)\s*and\s*\(\s*max-width:\s*" + max + @"px\s*\)\s*\{");
            Assert.True(mid.Success, $"Mittelstufe {min}–{max} px fehlt");
            var block = Block(css, mid.Index + mid.Length - 1);
            Assert.Matches(@"\.wb-stattab--" + cls + @" \.wb-stattab__c-tok\s*\{\s*display:\s*none;", block);
            Assert.Matches(@"\.wb-stattab--" + cls + @" \.wb-stattab__raw\s*\{\s*display:\s*block;", block);
        }
        // Die Rohzeile ist sonst aus (nie neben den Spalten im Zugänglichkeitsbaum), bricht um; ihre Einträge nicht.
        Assert.Matches(@"\.wb-stattab__raw\s*\{\s*display:\s*none;[^}]*white-space:\s*normal;", css);
        Assert.Matches(@"\.wb-stattab__raw > span\s*\{\s*white-space:\s*nowrap;", css);
        // Name mindestens 160 px, Köpfe 76 px, „Ø / höchstens“ zusammen, Token-Tabelle 720 px mit 140-px-Spalten.
        Assert.Matches(@"\.wb-stattab--exact \.wb-stattab__c-name,\s*\.wb-stattab--wide \.wb-stattab__c-name\s*\{[^}]*min-width:\s*160px;", css);
        Assert.Matches(@"\.wb-stattab \.wb-stattab__c-cache,\s*\.wb-stattab \.wb-stattab__c-answerShare\s*\{[^}]*width:\s*76px;", css);
        Assert.Matches(@"\.wb-stattab__nobr\s*\{[^}]*white-space:\s*nowrap;", css);
        Assert.Matches(@"\.wb-statkinds__table\s*\{[^}]*max-width:\s*720px;[^}]*table-layout:\s*fixed;", css);
        Assert.Matches(@"\.wb-statkinds__table th:not\(:first-child\),\s*\.wb-statkinds__table td:not\(:first-child\)\s*\{[^}]*width:\s*140px;", css);
        // Waagrechter Bildlauf nur in der Kreuztabelle (6, 9): ihre Karte rollt, die erste Spalte klebt links.
        Assert.Matches(@"\.wb-stat__xwrap\s*\{[^}]*overflow-x:\s*auto;", css);
        Assert.Single(Regex.Matches(css, @"overflow-x:\s*auto"));
        Assert.Matches(@"\.wb-stattab--pair \.wb-stattab__rowhead\s*\{[^}]*position:\s*sticky;[^}]*left:\s*0;", css);
        // Balken des Anteils 56 × 6 (4.8), Zählzeile 160 × 4 (4.5), Klickziele (9): Textknöpfe 24 px, Aufklapper 24 × 24.
        Assert.Matches(@"\.wb-stattab__bar\s*\{[^}]*width:\s*56px;[^}]*height:\s*6px;[^}]*background:\s*var\(--wb-track\);", css);
        Assert.Matches(@"\.wb-stattab__bar > i\s*\{[^}]*background:\s*var\(--wb-accent\);", css);
        Assert.Matches(@"\.wb-statarea__progress\s*\{[^}]*width:\s*160px;", css);
        Assert.Matches(@"\.wb-stattab__pick\s*\{[^}]*min-height:\s*24px;", css);
        Assert.Matches(@"\.wb-stattab__tog\s*\{[^}]*width:\s*24px;[^}]*height:\s*24px;", css);
        // Marken gestrichelt (4.8), Farben der Token-Arten nur aus den vier Tokens.
        Assert.Matches(@"\.wb-stattab__mark\s*\{[^}]*border:\s*1px dashed var\(--wb-field-border\);", css);
        foreach (var kind in new[] { "input", "write", "read", "out" })
        {
            var token = kind switch { "input" => "new", _ => kind };
            Assert.Matches(@"\.wb-statkinds__seg--" + kind + @",\s*\.wb-statkinds__sw--" + kind + @"\s*\{[^}]*background:\s*var\(--wb-tokens-" + token + @"\);", css);
        }
        Assert.Matches(@"\.wb-statkinds__stack > i\s*\{[^}]*min-width:\s*3px;", css);
        // Kontrastmodus (9): Balken, Segmente und Farbfelder mit Rand CanvasText und Füllung Highlight, Marken mit Rand CanvasText.
        var forced = string.Join("\n", ForcedBlocksOf(css));
        foreach (var part in new[] { ".wb-stattab__bar", ".wb-statkinds__stack > i", ".wb-statkinds__sw", ".wb-stattab__mark", "CanvasText", "Highlight" })
            Assert.Contains(part, forced, StringComparison.Ordinal);
        // Symbole als \uXXXX, keine wörtlichen Zeichen der Private Use Area im Quelltext.
        foreach (var file in new[] { "central-stats-format.js", "central-stats-view.js", "central-stats.js" })
            Assert.DoesNotMatch("[\uE000-\uF8FF]", Read("js", file));
    }

    [Fact]
    public void Zentrale_Bereich_Artefakte_Detail_Tabelle_und_Kontrastmodus()
    {
        var css = CentralSheet("central-artifacts.css");
        // Detail als eigener Behälter (Tabelle nach seiner Breite), Fakten 168 px | Rest, Link bricht überall, Zusatz in caption --wb-text-3.
        Assert.Matches(@"\.wb-artarea__detail\s*\{[^}]*container:\s*wb-artdetail\s*/\s*inline-size;", css);
        Assert.Matches(@"\.wb-artd__facts\.wb-facts\s*\{[^}]*grid-template-columns:\s*168px minmax\(0, 1fr\);", css);
        Assert.Matches(@"\.wb-artd__link\s*\{[^}]*overflow-wrap:\s*anywhere;[^}]*word-break:\s*normal;", css);
        Assert.DoesNotMatch(@"break-all", css);   // Bruchstellen nach „/“ (wbr), sonst nur, wo ein Teil nicht passt
        Assert.Matches(@"\.wb-artd__lpart\s*\{[^}]*display:\s*inline-block;[^}]*max-width:\s*100%;", css);
        var factsNarrow = Regex.Match(css, @"@container\s+wb-artdetail\s*\(\s*max-width:\s*639px\s*\)\s*\{");
        Assert.True(factsNarrow.Success, "Fakten unter 640 px Detailbreite fehlen (UX K4)");
        Assert.Matches(@"\.wb-artd__facts\.wb-facts\s*\{[^}]*grid-template-columns:\s*136px minmax\(0, 1fr\);", Block(css, factsNarrow.Index + factsNarrow.Length - 1));
        Assert.Matches(@"\.wb-artd__first\s*\{[^}]*color:\s*var\(--wb-text-3\);", css);
        // Bezüge-Tabelle (4.8): Spalten Zeit 150, Bezug 150, Projekt 170, Version 90; markierte Zeile (4.9) --wb-selected mit Strich 3 px
        // --wb-accent; die Zeilen sind kein Klickziel (nur der Textknopf der Sitzung).
        foreach (var (col, width) in new[] { ("time", "150px"), ("bez", "150px"), ("proj", "130px"), ("who", "80px"), ("ver", "90px") })
            Assert.Matches($@"\.wb-arttable \.wb-arttable__c-{col}\s*\{{[^}}]*width:\s*{width};", css);
        Assert.Matches(@"\.wb-arttable tr\[aria-current=""true""\] > td\s*\{[^}]*background:\s*var\(--wb-selected\);", css);
        Assert.Matches(@"\.wb-arttable tr\[aria-current=""true""\] > td:first-child\s*\{[^}]*box-shadow:\s*inset 3px 0 0 var\(--wb-accent\);", css);
        Assert.Matches(@"\.wb-arttable tbody tr\s*\{[^}]*cursor:\s*default;", css);
        // Schmales Detail: zweizeilig je Bezug, mit Spalte „Projekt“ schon früher; die Rollen der Tabelle stehen ausdrücklich im
        // Markup (role table/row/cell), damit das Raster sie nicht nimmt.
        var narrow = Regex.Match(css, @"@container\s+wb-artdetail\s*\(\s*max-width:\s*699px\s*\)\s*\{");
        var narrowProj = Regex.Match(css, @"@container\s+wb-artdetail\s*\(\s*max-width:\s*859px\s*\)\s*\{");
        Assert.True(narrow.Success && narrowProj.Success, "schmale Bezüge-Tabelle fehlt");
        // beide Schwellen setzen nur --wb-art-stack am Rahmen der Tabelle; die Regeln stehen einmal unter
        // @container style(--wb-art-stack: 1) (Stilabfrage, Chromium ab 111).
        var narrowCss = Block(css, narrow.Index + narrow.Length - 1);
        var narrowProjCss = Block(css, narrowProj.Index + narrowProj.Length - 1);
        Assert.Matches(@"\.wb-artd__tablewrap\s*\{[^}]*--wb-art-stack:\s*1;", narrowCss);
        Assert.Matches(@"\.wb-artd__tablewrap:has\(> \.wb-arttable--proj\)\s*\{[^}]*--wb-art-stack:\s*1;", narrowProjCss);
        Assert.DoesNotMatch(@"display:\s*grid", narrowCss + narrowProjCss);
        Assert.Single(Regex.Matches(css, @"@container\s+style\(\s*--wb-art-stack"));
        var stack = Regex.Match(css, @"@container\s+style\(\s*--wb-art-stack:\s*1\s*\)\s*\{");
        Assert.True(stack.Success, "Regeln der schmalen Tabelle fehlen");
        var stackCss = Block(css, stack.Index + stack.Length - 1);
        Assert.Matches(@"\.wb-arttable tr\s*\{[^}]*display:\s*grid;", stackCss);
        // die Spaltenköpfe nur optisch verborgen, damit Zellen ihre Köpfe behalten (nicht display: none).
        Assert.Matches(@"\.wb-arttable thead\s*\{[^}]*position:\s*absolute;[^}]*clip-path:\s*inset\(50%\);", stackCss);
        Assert.DoesNotMatch(@"thead[^{]*\{[^}]*display:\s*none", stackCss);
        // mit Spalte „Projekt“ zwei Zeilen je Bezug – das Projekt hinter der Sitzung in Zeile 2, gekürzt, keine dritte Zeile.
        Assert.Matches(@"\.wb-arttable--proj tr\s*\{[^}]*grid-template-columns:\s*auto minmax\(0, 1fr\) minmax\(0, max-content\) auto;", stackCss);
        Assert.Matches(@"\.wb-arttable--proj td\.wb-arttable__proj\s*\{[^}]*grid-area:\s*2 / 3;[^}]*max-width:\s*12em;", stackCss);
        Assert.DoesNotMatch(@"grid-area:\s*3 /", stackCss);
        // Unter 640 px (4.4): ohne Spalte „Version“.
        var small = Regex.Match(css, @"@container\s+wb-artarea\s*\(\s*max-width:\s*639px\s*\)\s*\{");
        Assert.True(small.Success, "Regeln unter 640 px fehlen");
        var smallCss = Block(css, small.Index + small.Length - 1);
        Assert.Matches(@"\.wb-arttable \.wb-arttable__ver,\s*\.wb-arttable \.wb-arttable__c-ver\s*\{[^}]*display:\s*none;", smallCss);
        Assert.Matches(@"\.wb-artarea__bar \.wb-artarea__deleted\s*\{[^}]*flex-basis:\s*100%;", smallCss);
        // unter 440 px Listenbreite entfällt auch die Sitzung in Zeile 2 samt ihrem Trenner.
        var listNarrow = Regex.Match(css, @"@container\s+wb-artarea-list\s*\(\s*max-width:\s*439px\s*\)\s*\{");
        Assert.True(listNarrow.Success, "Regeln unter 440 px Listenbreite fehlen");
        Assert.Matches(@"\.wb-artrow__sess,\s*\.wb-artrow__sep--sess\s*\{[^}]*display:\s*none;", Block(css, listNarrow.Index + listNarrow.Length - 1));
        // in der Bezugszeile entfällt dort das Projekt (es steht in Zeile 2 des Artefakts darüber); die Sitzung bleibt.
        Assert.Matches(@"\.wb-artrow__bp\s*\{[^}]*display:\s*none;", Block(css, listNarrow.Index + listNarrow.Length - 1));
        // Rückfall für den sichtbaren Ring, wenn die Laufzeit focus({ focusVisible }) nicht kennt (Annahme) – derselbe Ring, nur mit
        // Fokus und ohne :focus-visible (keine Dopplung; die Regel „--wb-focus nur unter :focus-visible“ gilt weiter).
        Assert.Matches(@"\.wb-artd__actions \.wb-btn\.wb-artd__nudged:focus:not\(:focus-visible\)\s*\{[^}]*outline:\s*2px solid var\(--wb-focus\);[^}]*outline-offset:\s*2px;", css);
        // „Link kopieren“ ↔ „Kopiert“ in fester Breite (Platzhalter in derselben Rasterzelle, Klassen in central.css).
        var central = CentralSheet("central.css");
        Assert.Matches(@"\.wb-btn__swap\s*\{[^}]*display:\s*inline-grid;", central);
        Assert.Matches(@"\.wb-btn__swap > \*\s*\{[^}]*grid-area:\s*1 / 1;", central);
        Assert.Matches(@"\.wb-btn__sizer\s*\{[^}]*visibility:\s*hidden;", central);
        Assert.Contains("wb-artrow__sep wb-artrow__sep--sess", Read("js", "central-artifacts-view.js"), StringComparison.Ordinal);
        // Kontrastmodus (10): markierte Zeile der Bezüge-Tabelle Umriss 2 px Highlight, Chip „Gelöscht“ mit Rand CanvasText (wie die Marke).
        var forced = string.Join("\n", ForcedBlocksOf(css));
        Assert.Matches(@"\.wb-arttable tr\[aria-current=""true""\]\s*\{[^}]*outline:\s*2px solid Highlight;", forced);
        Assert.Matches(@"\.wb-artd__chipgone\s*\{[^}]*border-color:\s*CanvasText;", forced);
        Assert.DoesNotMatch(@"@keyframes|animation|transition", css);   // keine Bewegung
    }

    [Fact]
    public void Zentrale_Gruppe_In_Gespraechen_Fundstellen_und_Kurzform()
    {
        // die Gruppe „In Gesprächen“ steht im Band zwischen
        // Liste und Hinweisen, verborgen ohne Suchtext, höchstens 46 % der Bandhöhe, und rollt allein; die Liste behält mindestens 120 px.
        var html = CentralPlain();
        var band = html[html.IndexOf("id=\"central-band\"", StringComparison.Ordinal)..html.IndexOf("</nav>", StringComparison.Ordinal)];
        var at = band.IndexOf("id=\"central-talks\"", StringComparison.Ordinal);
        Assert.True(band.IndexOf("id=\"central-list\"", StringComparison.Ordinal) < at && at < band.IndexOf("id=\"central-notes\"", StringComparison.Ordinal),
            "#central-talks steht zwischen #central-list und #central-notes");
        Assert.Equal("<section class=\"wb-hits\" id=\"central-talks\" aria-labelledby=\"central-talks-title\" hidden>", OpeningTag(html, "central-talks"));
        Assert.Equal("<h2 class=\"wb-hits__title\" id=\"central-talks-title\">", OpeningTag(html, "central-talks-title"));
        Assert.Equal("<span class=\"wb-hits__n\" id=\"central-talks-count\">", OpeningTag(html, "central-talks-count"));
        Assert.Equal("<ul class=\"wb-hits__list\" id=\"central-talks-list\" role=\"listbox\" aria-label=\"Treffer in Gesprächen\" hidden>",
            OpeningTag(html, "central-talks-list"));
        Assert.Equal("<div class=\"wb-hits__notes\" id=\"central-talks-notes\">", OpeningTag(html, "central-talks-notes"));
        Assert.Equal("<span class=\"visually-hidden\" id=\"central-talks-live\" role=\"status\">", OpeningTag(html, "central-talks-live"));
        Assert.Contains(">In Gesprächen</h2>", band, StringComparison.Ordinal);
        Assert.Matches("""<span class="wb-icon" aria-hidden="true">&#xE721;</span><h2 class="wb-hits__title" """, band);
        var css = CentralSheet("central-artifacts.css");
        Assert.Matches(@"\.wb-hits\s*\{[^}]*flex:\s*0 1 auto;[^}]*max-height:\s*46%;", css);
        // Die Gruppe schrumpft nie unter Kopf, Sätze und einen Treffer (Zoom 200 %: dann rollt das Band als Ganzes).
        Assert.DoesNotMatch(@"\.wb-hits\s*\{[^}]*min-height", css);
        Assert.Matches(@"\.wb-hits__list\s*\{[^}]*min-height:\s*64px;[^}]*overflow-y:\s*auto;", css);
        Assert.Matches(@"\.wb-band:has\(> \.wb-hits:not\(\[hidden\]\)\) \.wb-list\s*\{[^}]*min-height:\s*120px;", css);
        Assert.Matches(@"\.wb-hits__head\s*\{[^}]*min-height:\s*32px;", css);
        // Trenner über den Sätzen, sobald die Liste steht; der Knopf eines Satzes in eigener Zeile (sein
        // Fokusring streicht nichts durch); zeigt die Liste nur ihren leeren Zustand, darf die Gruppe bis 70 % wachsen.
        Assert.Matches(@"\.wb-hits__list:not\(\[hidden\]\) \+ \.wb-hits__notes\s*\{[^}]*padding-top:\s*var\(--wb-space-2\);[^}]*border-top:\s*1px solid var\(--wb-line\);", css);
        Assert.Matches(@"\.wb-hits__note \.wb-linkbtn\s*\{[^}]*display:\s*block;[^}]*width:\s*fit-content;[^}]*margin-top:\s*var\(--wb-space-1\);", css);
        Assert.Matches(@"\.wb-band\[data-list-empty\] > \.wb-hits\s*\{[^}]*max-height:\s*70%;", css);
        // Treffer (5.3): drei Zeilen, überfahren, gewählt mit Strich, Fokus innen; gedimmt auf 60 % während „Sucht …“ (5.5), kein Übergang.
        Assert.Matches(@"\.wb-hit\s*\{[^}]*grid-template-columns:\s*16px minmax\(0, 1fr\) auto;[^}]*padding:\s*6px 8px;", css);
        Assert.Matches(@"\.wb-hit:hover\s*\{[^}]*background:\s*var\(--wb-hover\);", css);
        Assert.Matches(@"\.wb-hit\[aria-selected=""true""\]\s*\{[^}]*background:\s*var\(--wb-selected\);", css);
        Assert.Matches(@"\.wb-hit\[aria-selected=""true""\]::before\s*\{[^}]*width:\s*3px;[^}]*background:\s*var\(--wb-accent\);", css);
        Assert.Matches(@"\.wb-hit:focus-visible\s*\{[^}]*outline-offset:\s*-2px;", css);
        Assert.Matches(@"\.wb-hits__list--busy \.wb-hit\s*\{[^}]*opacity:\s*0\.6;", css);
        Assert.Matches(@"\.wb-hit__s\s*\{[^}]*-webkit-line-clamp:\s*2;", css);
        Assert.Matches(@"\.wb-hit mark\.wb-match\s*\{[^}]*color:\s*var\(--wb-band-text\);[^}]*font-weight:\s*600;", css);
        // Fundstellen (5.4): 120 px | Ausschnitt in reading, höchstens 72 Zeichen breit; Karte wie die Kurzform.
        Assert.Matches(@"\.wb-hitspots__row\s*\{[^}]*grid-template-columns:\s*120px minmax\(0, 1fr\);", css);
        Assert.Matches(@"\.wb-hitspots__text\s*\{[^}]*max-width:\s*72ch;[^}]*font:\s*var\(--wb-fs-reading\)/var\(--wb-lh-reading\) var\(--wb-font-text\);", css);
        Assert.Matches(@"\.wb-hitspots__at\s*\{[^}]*color:\s*var\(--wb-text-3\);", css);
        // Kurzform „Artefakte“ (4.15): Karte wie .wb-tarea-digest, rechts „‹Bezugswort› ‹Zeit›“ in caption --wb-text-3.
        Assert.Matches(@"\.wb-artdigest\s*\{[^}]*border:\s*1px solid var\(--wb-card-line\);[^}]*background:\s*var\(--wb-card\);", css);
        Assert.Matches(@"\.wb-artdigest__meta\s*\{[^}]*color:\s*var\(--wb-text-3\);[^}]*font:\s*var\(--wb-fs-caption\)/var\(--wb-lh-caption\) var\(--wb-font-small\);", css);
        // Token des Bands: der Block des Bands in central.css legt --wb-match auf --wb-band-match.
        var central = CentralSheet("central.css");
        Assert.Matches(@"\.wb-band\s*\{[^}]*--wb-match:\s*var\(--wb-band-match\);", central);
        // „Im Bereich zeigen“ an einem Hinweis: ein Knopf der Werkbank im Stapel.
        Assert.Matches(@"\.wb-toast \.banner__action\s*\{[^}]*border-radius:\s*var\(--wb-radius-control\);", central);
        // Kontrastmodus (10): gewählter Treffer Highlight/HighlightText, mark Mark/MarkText; die gedimmten bleiben über opacity.
        var forced = string.Join("\n", ForcedBlocksOf(css));
        Assert.Matches(@"\.wb-hit\[aria-selected=""true""\]\s*\{[^}]*background:\s*Highlight;[^}]*color:\s*HighlightText;", forced);
        Assert.Matches(@"\.wb-hit mark\.wb-match,\s*\.wb-hitspots mark\.wb-match\s*\{[^}]*background:\s*Mark;[^}]*color:\s*MarkText;[^}]*forced-color-adjust:\s*none;", forced);
        Assert.Matches(@"\.wb-artdigest\s*\{[^}]*border-color:\s*CanvasText;", forced);
        Assert.DoesNotMatch(@"opacity", forced);
        // Symbole als \uXXXX, keine Zeichen der Private Use Area im Quelltext der neuen Module.
        foreach (var file in new[] { "central-talks-format.js", "central-talks.js" })
            Assert.DoesNotMatch("[\uE000-\uF8FF]", Read("js", file));
    }

    // die Kopfseite des Fensters der Zentrale tr\u00E4gt die Leiste #aw-tabs (role tablist,
    // verborgen) in der Kopfzeile und die Fl\u00E4che #aw-panel (role tabpanel, verborgen, aria-live) darunter, beide nur mit #central
    // sichtbar; die Reiter und das Men\u00FC haben Regeln in files.css, ohne Farbwerte und ohne Animation.
    [Fact]
    public void Fenster_der_Anzeige_Reiterleiste_und_Zustandsflaeche()
    {
        var html = Read("artifact-window.html");
        Assert.Equal("<div class=\"aw-tabs\" id=\"aw-tabs\" role=\"tablist\" hidden>", OpeningTag(html, "aw-tabs"));
        Assert.Equal("<div class=\"aw-panel\" id=\"aw-panel\" role=\"tabpanel\" aria-live=\"polite\" hidden>", OpeningTag(html, "aw-panel"));
        Assert.True(html.IndexOf("id=\"aw-tabs\"", StringComparison.Ordinal) < html.IndexOf("id=\"aw-title\"", StringComparison.Ordinal),
            "die Leiste steht vor dem Titel");
        Assert.True(html.IndexOf("id=\"aw-panel\"", StringComparison.Ordinal) > html.IndexOf("</header>", StringComparison.Ordinal),
            "die Fl\u00E4che steht unter der Kopfzeile");
        var css = StyleSheets().Single(s => s.Name == "files.css").Css;
        Assert.Matches(@"\.aw-head\[data-tabs=""true""\]\s+\.aw-head__title,[^{]*\.aw-head__dock\s*\{\s*display:\s*none;", css);
        Assert.Matches(@"\.aw-tab\s*\{[^}]*min-width:\s*120px;", css);
        Assert.Matches(@"\.aw-tabs\s*\{[^}]*overflow-x:\s*auto;", css);
        Assert.Matches(@"\.aw-tab\[data-front=""true""\]\s*\{[^}]*box-shadow:\s*inset 0 -2px 0 var\(--wb-accent\);", css);
        Assert.DoesNotContain("aw-menu", css, StringComparison.Ordinal); // das Menü der Reiter ist senkrecht, ohne eigene Klasse
        foreach (var file in new[] { "artifact-tabs.js", "artifact-view-policy.js" })
        {
            var code = Regex.Replace(Regex.Replace(Read("js", file), @"/\*.*?\*/", "", RegexOptions.Singleline), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
            Assert.DoesNotContain("innerHTML", code, StringComparison.Ordinal);
            Assert.DoesNotContain("scrollIntoView", code, StringComparison.Ordinal);
            Assert.DoesNotContain("href", code, StringComparison.Ordinal);
        }
    }

    // Die Zentrale behält ihr Segment „Vorschau | Änderungen“, nur mit aria-checked statt aria-pressed.
    [Fact]
    public void Zentrale_behaelt_ihr_Segment()
    {
        var files = Read("css", "central-files.css");
        Assert.DoesNotContain("aria-pressed", files, StringComparison.Ordinal);
        Assert.Matches(@"\.wb-prev \.preview__switch-button\[aria-checked=""true""\]\s*\{[^}]*background:\s*var\(--wb-seg-selected\);[^}]*box-shadow:\s*inset 0 -2px 0 var\(--wb-accent\);[^}]*color:\s*var\(--wb-text\);", files);
        Assert.Matches(@"@media\s*\(\s*forced-colors\s*:\s*active\s*\)\s*\{[\s\S]*\.wb-prev \.preview__switch-button\[aria-checked=""true""\]\s*\{[^}]*outline:\s*2px solid Highlight;", files);
        // Die Quellen der Vorschau gehören zur selben Gestalt (preview__switch-button).
        Assert.Matches(@"\.wb-prev \.preview__switch\s*\{[^}]*height:\s*28px;", files);
    }

    // Segment der Vorschau im Cockpit wie .wb-seg, Namen mit Umbruchstellen.
    [Fact]
    public void Vorschau_Segment_im_Cockpit()
    {
        var css = StyleSheets().Single(s => s.Name == "preview-pane.css").Css;
        Assert.DoesNotContain("aria-pressed", css, StringComparison.Ordinal);
        string Body(string selector)
        {
            var m = Regex.Match(css, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            Assert.True(m.Success, selector + " fehlt");
            return m.Groups[1].Value;
        }
        const string cockpit = @":root[data-surface=""cockpit""] ";
        Assert.Contains("background: var(--wb-control);", Body(cockpit + ".preview__switch"), StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--wb-radius-control);", Body(cockpit + ".preview__switch"), StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--wb-radius-chip);", Body(cockpit + ".preview__switch-button"), StringComparison.Ordinal);
        var selected = Body(cockpit + @".preview__switch-button[aria-checked=""true""]");
        Assert.Contains("background: var(--wb-seg-selected);", selected, StringComparison.Ordinal);
        Assert.Contains("box-shadow: inset 0 -2px 0 var(--wb-accent);", selected, StringComparison.Ordinal);
        var focus = Body(cockpit + ".preview__switch-button:focus-visible");
        Assert.Contains("outline: 2px solid var(--wb-focus);", focus, StringComparison.Ordinal);
        // Name und Ordner der Form split brechen an den Umbruchstellen.
        var split = Regex.Match(css, @"\.preview__name,\s*\.preview__dir\s*\{([^}]*)\}");
        Assert.True(split.Success, ".preview__name, .preview__dir fehlt");
        Assert.Contains("overflow-wrap: anywhere;", split.Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("word-break: normal;", split.Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("hyphens: manual;", split.Groups[1].Value, StringComparison.Ordinal);
        // kontrastmodus: gewählte Stellung mit Umriss
        Assert.Matches(@"@media\s*\(\s*forced-colors\s*:\s*active\s*\)\s*\{[\s\S]*\.preview__switch-button\[aria-checked=""true""\]\s*\{[^}]*outline:\s*2px solid Highlight;", css);
    }
}
