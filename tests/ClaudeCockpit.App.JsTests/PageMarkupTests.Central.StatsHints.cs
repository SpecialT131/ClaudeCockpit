// PageMarkupTests.Central.StatsHints.cs – feste Regeln der Stile des Abschnitts „Hinweise“ (Bereich „Statistik“, central-stats.css)
// Zweck: hält am Text der Datei fest: neue Klassen nur
//        mit dem Präfix .wb-stathint…, Raster der Zeile, Klickziele, Karte „wird geprüft“ mit Mindesthöhe, die Breiten unter 780 und
//        unter 460 px Abschnittsbreite, den Kontrastmodus und die Ruhe (keine Bewegung). Die Regeln „nur --wb-*“, „jede Regel mit .wb-stat“,
//        „keine Animation“ und „waagrechter Bildlauf nur in der Kreuztabelle“ gelten für die ganze Datei (PageMarkupTests.Central.cs).
// Stand: 2026-12-01
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class PageMarkupTests
{
    private static readonly string[] HintClasses =
    [
        "wb-stathints", "wb-stathints--hold", "wb-stathints__head", "wb-stathints__sum", "wb-stathints__checked", "wb-stathints__all", "wb-stathints__notice",
        "wb-stathints__group", "wb-stathints__gname", "wb-stathints__gsum", "wb-stathints__list", "wb-stathints__wait", "wb-stathints__more", "wb-stathints__else",
        "wb-stathints__discs", "wb-stathints__disc", "wb-stathints__panel", "wb-stathints__rules", "wb-stathint", "wb-stathint--seen", "wb-stathint__tog",
        "wb-stathint__lvl", "wb-stathint__lvl--warn", "wb-stathint__lvl--info", "wb-stathint__lvl--off", "wb-stathint__body", "wb-stathint__text",
        "wb-stathint__where", "wb-stathint__note", "wb-stathint__when", "wb-stathint__act", "wb-stathint__open", "wb-stathint__facts", "wb-stathint__path",
        "wb-stathint__copy", "wb-stathint__src", "wb-stathint__rule", "wb-stathint__proj", "wb-stathint__state", "wb-stathint__state--off",
    ];

    [Fact]
    public void Statistik_Hinweise_nur_die_Klassen_des_Nachtrags()
    {
        var css = CentralSheet("central-stats.css");
        var names = Regex.Matches(css, @"\.(wb-stathint[\w-]*)").Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(HintClasses.Order(StringComparer.Ordinal).ToArray(), names);
        // Das Modul setzt jede dieser Klassen und keine andere mit dem Präfix.
        var js = Regex.Replace(Read("js", "central-stats-hints.js"), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
        var used = Regex.Matches(js, @"\bwb-stathint[\w-]*").Select(m => m.Value).Where(n => !n.EndsWith("--", StringComparison.Ordinal)).Distinct().ToArray();
        Assert.All(used, n => Assert.Contains(n, names));
        foreach (var n in names.Where(n => !n.StartsWith("wb-stathint__lvl--", StringComparison.Ordinal)))
            Assert.Contains(n, used);
        Assert.DoesNotMatch(@"[-]|\\uE[0-9A-F]{3}", js);   // Symbole nur über icon()/ICONS
    }

    [Fact]
    public void Statistik_Hinweise_Masse_und_Klickziele()
    {
        var css = CentralSheet("central-stats.css");
        Assert.Matches(@"\.wb-stathints\s*\{[^}]*position:\s*relative;", css);   // Bezugsrahmen der unsichtbaren Texte
        Assert.Matches(@"\.wb-stathints__head\s*\{[^}]*display:\s*flex;[^}]*flex-wrap:\s*wrap;", css);
        Assert.Matches(@"\.wb-stathints__all\s*\{[^}]*margin-left:\s*auto;", css);
        Assert.Matches(@"\.wb-stathints__wait\s*\{[^}]*min-height:\s*84px;", css);
        Assert.Matches(@"\.wb-stathints--hold\s*\{[^}]*display:\s*flex;[^}]*flex-direction:\s*column;", css);
        Assert.Matches(@"\.wb-stathints--hold > \.wb-stathints__wait\s*\{[^}]*flex:\s*1 0 auto;", css);
        Assert.Matches(@"\.wb-stathints__list\s*\{[^}]*border:\s*1px solid var\(--wb-card-line\);[^}]*border-radius:\s*var\(--wb-radius-card\);[^}]*background:\s*var\(--wb-card\);", css);
        // Zeilenknopf: Raster 12 / 88 / Rest / 148, Abstand 10, Innenabstand 11 8 11 14, mindestens 44 px, Fokus nach innen.
        Assert.Matches(@"\.wb-stathint__tog\s*\{[^}]*grid-template-columns:\s*12px 88px minmax\(0, 1fr\) 148px;[^}]*column-gap:\s*10px;[^}]*min-height:\s*44px;[^}]*padding:\s*11px 8px 11px 14px;", css);
        Assert.Matches(@"\.wb-stathint__tog:hover\s*\{[^}]*background:\s*var\(--wb-panel-hover\);", css);
        Assert.Matches(@"\.wb-stathint__tog:focus-visible\s*\{[^}]*outline-offset:\s*-2px;", css);
        // Satz bricht um und kürzt nie, nur der Ordner kürzt.
        Assert.Matches(@"\.wb-stathint__text\s*\{[^}]*overflow-wrap:\s*anywhere;", css);
        Assert.DoesNotMatch(@"\.wb-stathint__text\s*\{[^}]*(ellipsis|nowrap|hidden)", css);
        Assert.Matches(@"\.wb-stathint__where\s*\{[^}]*overflow:\s*hidden;[^}]*text-overflow:\s*ellipsis;[^}]*white-space:\s*nowrap;", css);
        // Stufen: Farbe am Symbol und am Wort, keine getönten Zeilen.
        Assert.Matches(@"\.wb-stathint__lvl--warn\s*\{\s*color:\s*var\(--wb-warn\);\s*\}", css);
        Assert.Matches(@"\.wb-stathint__lvl--info\s*\{\s*color:\s*var\(--wb-info\);\s*\}", css);
        Assert.Matches(@"\.wb-stathint__lvl--off\s*\{\s*color:\s*var\(--wb-text-3\);\s*\}", css);
        Assert.DoesNotMatch(@"\.wb-stathint[^{}]*\{[^}]*background:\s*var\(--wb-(warn|info|danger)", css);
        // Klickziele: Knöpfe 28, Textknöpfe und Quellen mindestens 24.
        Assert.Matches(@"\.wb-stathints \.wb-btn\s*\{[^}]*height:\s*var\(--wb-control-height-compact\);", css);
        Assert.Matches(@"\.wb-stathints \.wb-linkbtn\s*\{[^}]*min-height:\s*24px;", css);
        Assert.Matches(@"\.wb-stathint__src\s*\{[^}]*min-height:\s*24px;[^}]*color:\s*var\(--wb-link\);", css);
        Assert.Matches(@"\.wb-stathint__open\s*\{[^}]*grid-column:\s*1 / -1;[^}]*padding:\s*0 16px 14px 134px;", css);
        Assert.Matches(@"\.wb-stathint__facts\s*\{[^}]*grid-template-columns:\s*76px minmax\(0, 1fr\);[^}]*max-width:\s*860px;", css);
        // Text im Einzelnen lässt sich markieren (Pfad): keine Regel nimmt die Auswahl.
        Assert.DoesNotMatch(@"\.wb-stathint[^{}]*\{[^}]*user-select:\s*none", css);
    }

    [Fact]
    public void Statistik_Hinweise_Breiten_780_und_460()
    {
        var css = CentralSheet("central-stats.css");
        string NarrowOf(string width, string part) => Regex.Matches(css, @"@container\s+wb-statsec\s*\(\s*max-width:\s*" + width + @"px\s*\)\s*\{")
            .Select(m => Block(css, m.Index + m.Length - 1)).FirstOrDefault(b => b.Contains(part, StringComparison.Ordinal)) ?? "";
        var mid = NarrowOf("779", ".wb-stathint__tog");
        Assert.Matches(@"\.wb-stathint__tog\s*\{[^}]*grid-template-columns:\s*12px minmax\(0, 1fr\) auto;", mid);
        Assert.Matches(@"\.wb-stathint__tog > \.wb-stathint__body\s*\{[^}]*grid-area:\s*2 / 2 / auto / -1;", mid);
        Assert.Matches(@"\.wb-stathint__open\s*\{[^}]*padding-left:\s*36px;", mid);
        Assert.Matches(@"\.wb-stathints__rules thead\s*\{[^}]*position:\s*absolute;", mid);   // Köpfe bleiben für Bildschirmleser
        Assert.Matches(@"\.wb-stathints__rules td\s*\{[^}]*display:\s*block;", mid);
        var slim = NarrowOf("459", ".wb-stathint__tog");
        Assert.Matches(@"\.wb-stathints__all\s*\{[^}]*margin-left:\s*0;", slim);
        Assert.Matches(@"\.wb-stathint__tog > \.wb-stathint__when\s*\{[^}]*grid-area:\s*3 / 2;[^}]*text-align:\s*left;", slim);
        Assert.Matches(@"\.wb-stathint__act\s*\{[^}]*justify-self:\s*start;", slim);
        Assert.Matches(@"\.wb-stathint__facts\s*\{[^}]*grid-template-columns:\s*minmax\(0, 1fr\);", slim);
        // Die schmale Fassung steht nach der mittleren (sonst gewänne die mittlere unter 460 px).
        Assert.True(css.IndexOf(slim, StringComparison.Ordinal) > css.IndexOf(mid, StringComparison.Ordinal), "unter 460 px steht nach unter 780 px");
    }

    [Fact]
    public void Statistik_Hinweise_Kontrastmodus()
    {
        var forced = string.Join("\n", ForcedBlocksOf(CentralSheet("central-stats.css")));
        Assert.Matches(@"\.wb-stathints__list,\s*\.wb-stathints__rules,[^{}]*\{[^}]*border-color:\s*CanvasText;", forced);
        Assert.Contains(".wb-stathints__notice", forced, StringComparison.Ordinal);
        Assert.Contains(".wb-stathints__wait", forced, StringComparison.Ordinal);
        Assert.Matches(@"\.wb-stathint__src\s*\{[^}]*color:\s*LinkText;", forced);
        Assert.Matches(@"\.wb-stathints \.wb-btn\[aria-disabled=.true.\]\s*\{[^}]*border-color:\s*GrayText;[^}]*color:\s*GrayText;[^}]*opacity:\s*1;", forced);
    }
}
