// PageMarkupTests.Menus.cs
// Zweck: Menüs (Kontextmenüs, ⚙, Modell und Effort, Diktat, git-Liste) sind Glas (.wb-glass) mit Einträgen von 32 px, einer
//        Hakenspalte von 16 px, Überschriften in Normalschreibung, gesperrten Einträgen halb durchsichtig und Einblenden in
//        120 ms. Die neuen Regeln stehen nur unter :root[data-surface="cockpit"] und treffen weder
//        die Zentrale noch Menüs mit .wb-menu (Zentrale unverändert).
// Stand: 2026-11-29
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class PageMarkupTests
{
    private const string CockpitScope = ":root[data-surface=\"cockpit\"]";

    /// <summary>Regeln von cockpit.css (@-Blöcke aufgelöst) mit Selektor und Inhalt, Leerraum im Selektor vereinheitlicht.</summary>
    private static List<(string Head, string Body)> FlatRules(string css) =>
        Rule().Matches(Regex.Replace(css, @"@(media|supports|keyframes|starting-style)[^{]*\{", ""))
            .Select(m => (Head: Regex.Replace(m.Groups[1].Value.Trim(), @"\s+", " "), Body: m.Groups[2].Value)).ToList();

    [Fact]
    public void Menues_des_Cockpits_nach_Gestaltung_C()
    {
        var html = Read("index.html");
        foreach (var id in new[] { "model-picker", "voice-menu", "git-panel" })
            Assert.Matches(@"class=""[^""]*\bwb-glass\b[^""]*""", OpeningTag(html, id));

        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var rules = FlatRules(css).Where(r => r.Head.Contains(CockpitScope, StringComparison.Ordinal)).ToList();
        // Inhalt aller Regeln, deren Selektorliste den Selektor (hinter dem Geltungsbereich) enthält.
        string Of(string selector) => string.Join("\n", rules
            .Where(r => r.Head.Split(',').Select(h => h.Trim()).Contains(CockpitScope + " " + selector)).Select(r => r.Body));

        // Einträge 32 px, Menü 268 bis 380 px, Hakenspalte 16 px.
        foreach (var item in new[] { ".context-menu:not(.wb-menu) .context-menu__item", ".model-picker__item" })
            Assert.Matches(@"(min-)?height:\s*(32px|var\(--wb-control-height\));", Of(item));
        foreach (var menu in new[] { ".context-menu:not(.wb-menu)", ".model-picker" })
        {
            Assert.Contains("min-width: 268px;", Of(menu), StringComparison.Ordinal);
            Assert.Contains("max-width: 380px;", Of(menu), StringComparison.Ordinal);
            Assert.Contains("border-radius: var(--wb-radius-menu);", Of(menu), StringComparison.Ordinal);
        }
        foreach (var check in new[] { ".context-menu:not(.wb-menu)[data-checks=\"true\"] .context-menu__check", ".model-picker__check", ".voice-menu__check" })
        {
            Assert.Contains("width: 16px;", Of(check), StringComparison.Ordinal);
            Assert.Contains("color: var(--wb-accent-text);", Of(check), StringComparison.Ordinal);
        }

        // Überschriften in Normalschreibung (caption 600, text-2), auch in der git-Liste (files.css).
        foreach (var heading in new[] { ".context-menu:not(.wb-menu) .context-menu__heading", ".model-picker__heading" })
        {
            Assert.Contains("color: var(--wb-text-2);", Of(heading), StringComparison.Ordinal);
            Assert.DoesNotContain("uppercase", Of(heading), StringComparison.Ordinal);
        }
        var files = StyleSheets().Single(s => s.Name == "files.css").Css;
        var gitHead = FlatRules(files).Where(r => r.Head.Contains(".git-panel__heading", StringComparison.Ordinal)).Select(r => r.Body).ToList();
        Assert.NotEmpty(gitHead);
        Assert.All(gitHead, b => Assert.DoesNotContain("uppercase", b, StringComparison.Ordinal));
        Assert.All(gitHead, b => Assert.DoesNotContain("letter-spacing", b, StringComparison.Ordinal));

        // Gesperrt: halb durchsichtig (aria-disabled und :disabled); der Grund in caption text-2.
        Assert.Contains("opacity: 0.5;", Of(".context-menu:not(.wb-menu) .context-menu__item[aria-disabled=\"true\"]"), StringComparison.Ordinal);
        Assert.Contains("opacity: 0.5;", Of(".model-picker__item:disabled"), StringComparison.Ordinal);
        Assert.Contains("color: var(--wb-text-2);", Of(".model-picker__reason"), StringComparison.Ordinal);

        // Einblenden 120 ms über @starting-style, nur bei aktivem Fenster, aus bei prefers-reduced-motion.
        Assert.Matches(@"@starting-style\s*\{[^{}]*\[data-window=""active""\][^{}]*\{[^{}]*opacity:\s*0;", css);
        var motion = rules.Where(r => r.Body.Contains("transition:", StringComparison.Ordinal) && !r.Body.Contains("transition: none", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(motion);
        Assert.All(motion, r => Assert.Contains("0.12s", r.Body, StringComparison.Ordinal));
        Assert.All(motion, r => Assert.Contains("[data-window=\"active\"]", r.Head, StringComparison.Ordinal));
        var reduced = ReducedMotion().Matches(css).Select(m => Block(css, m.Index + m.Length - 1)).ToList();
        Assert.Contains(reduced, b => b.Contains("transition: none", StringComparison.Ordinal) && b.Contains("[data-surface=\"cockpit\"]", StringComparison.Ordinal));
        // Kontrastmodus: Rand, Fläche und Schatten kommen allein aus .wb-glass (Grundklassen: kein Schatten, kein Filter).
        Assert.Contains(ForcedColorBlocks(WerkbankAreaRaw()), b => b.Contains(".wb-glass", StringComparison.Ordinal)
            && b.Contains("box-shadow: none;", StringComparison.Ordinal) && b.Contains("backdrop-filter: none;", StringComparison.Ordinal));
    }

    [Fact]
    public void Menueregeln_des_Cockpits_treffen_die_Zentrale_nicht()
    {
        var css = StyleSheets().Single(s => s.Name == "cockpit.css").Css;
        var outside = css.Replace(Comment().Replace(WerkbankAreaRaw(), ""), "", StringComparison.Ordinal);
        // Jede Regel, die .wb-menu nennt oder den Geltungsbereich des Cockpits trägt, gilt nur unter data-surface="cockpit"
        // und nie für Menüs mit .wb-menu (die Menüs der Zentrale).
        var heads = FlatRules(outside).Select(r => r.Head)
            .Where(h => h.Contains("wb-menu", StringComparison.Ordinal) || h.Contains(CockpitScope, StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(heads);
        foreach (var head in heads)
            foreach (var part in head.Split(',').Select(p => p.Trim()))
            {
                Assert.StartsWith(CockpitScope, part, StringComparison.Ordinal);
                Assert.DoesNotMatch(@"\.wb-menu", part.Replace(":not(.wb-menu)", ""));
            }
        // Die Zentrale trägt den anderen Geltungsbereich und ihre Stile nennen den des Cockpits nie.
        Assert.Contains("data-surface=\"central\"", Read("central.html"), StringComparison.Ordinal);
        foreach (var (_, sheet) in CentralSheets())
            Assert.DoesNotContain("data-surface=\"cockpit\"", sheet, StringComparison.Ordinal);
    }

    // Köpfe der Dateien, Nachrichten und Aufgaben in Normalschreibung
    // (label 600, text-2, Bahnschrift), keine Großbuchstaben-Etiketten; Spalte der Dateimarke fest 16 px.
    [Fact]
    public void Keine_Grossbuchstaben_Etiketten_in_der_Schublade()
    {
        var sheets = StyleSheets();
        foreach (var name in new[] { "files.css", "messages.css", "tasks.css" })
        {
            Assert.DoesNotMatch(@"text-transform\s*:\s*uppercase", sheets.Single(s => s.Name == name).Css);
        }
        string Of(string sheet, string selector) => string.Join("\n", FlatRules(sheets.Single(s => s.Name == sheet).Css)
            .Where(r => r.Head.Split(',').Select(h => h.Trim()).Contains(selector)).Select(r => r.Body));
        foreach (var (sheet, selector) in new[] { ("files.css", ".files-group__head"), ("messages.css", ".msg-group__head"), ("tasks.css", ".tk-dsec__title") })
        {
            var body = Of(sheet, selector);
            Assert.NotEmpty(body);
            Assert.Contains("var(--wb-font-head)", body, StringComparison.Ordinal);
            Assert.Contains("var(--wb-fs-label)", body, StringComparison.Ordinal);
            Assert.Matches(@"font:\s*600\s", body);
            Assert.Contains("color: var(--wb-text-2);", body, StringComparison.Ordinal);
            Assert.DoesNotContain("letter-spacing", body, StringComparison.Ordinal);
        }
        foreach (var selector in new[] { ".file-row__symbol", ".git-panel .file-row__symbol" })
        {
            var body = Of("files.css", selector);
            Assert.Contains("width: 16px;", body, StringComparison.Ordinal);
            Assert.Contains("flex: none;", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Artefakte_nach_Gestaltung_C()
    {
        var css = StyleSheets().Single(s => s.Name == "files.css").Css;
        string Of(string selector) => string.Join("\n", FlatRules(css).Where(r => r.Head.Split(',').Select(h => h.Trim()).Contains(selector)).Select(r => r.Body));

        var search = Of(".artifacts-search");
        Assert.Contains("height: var(--wb-control-height);", search, StringComparison.Ordinal);
        var padding = Regex.Match(search, @"padding-left:\s*(\d+)px;");
        Assert.True(padding.Success && int.Parse(padding.Groups[1].Value) >= 28, "Innenabstand links mindestens 28 px (Platz der Lupe)");
        var lens = Of(".artifacts-head .wb-icon");
        Assert.Contains("position: absolute;", lens, StringComparison.Ordinal);
        Assert.Matches(@"left:\s*[^;]+;", lens);
        Assert.Contains("pointer-events: none;", lens, StringComparison.Ordinal);

        // Keine Regel mehr für das Auswahlfeld; die Sortierung ist ein .wb-seg (Regeln in cockpit.css).
        Assert.DoesNotMatch(@"\.artifacts-sort\b", css);
        Assert.DoesNotMatch(@"text-transform\s*:\s*uppercase", Of(".artifacts-project__toggle"));

        // Punkt „neu“ in der Liste wie am Reiter: 8 × 8, Kreis, Akzent; unter forced-colors Highlight.
        var dot = Of(".artifact-row__dot");
        foreach (var part in new[] { "width: 8px;", "height: 8px;", "border-radius: 50%;", "background: var(--wb-accent);" })
            Assert.Contains(part, dot, StringComparison.Ordinal);
        Assert.Contains(ForcedColorBlocks(css), b => Regex.IsMatch(b, @"\.artifact-row__dot[^{]*\{[^}]*background:\s*Highlight;"));

        // Kopf der Anzeige: Knöpfe 28 px.
        Assert.Contains("height: var(--wb-control-height-compact);", Of(".artifact-view__head > .button"), StringComparison.Ordinal);
    }
}
