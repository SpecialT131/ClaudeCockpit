// PageMarkupTests.Central.Laeufe.cs – feste Regeln der Gruppe „Aufgaben“ in der Liste der Zentrale
// Zweck: hält am Text von css/central.css und js/central-list.js fest: Kopf .wb-row--tgroup (30 px, Ebene 2 mit 10 px, Zahl mit
//        Band-Werten, Marken .wb-tmark ohne den Kasten des Bereichs „Aufgaben“), Lauf .wb-row--run (zweizeilig 46 px, Ebene 3 mit 54 px,
//        Zeile 2 um 24 px eingerückt, Punkt „ungesehen“ 7 px), „weitere“ der Läufe auf Ebene 3, Zeilen am Ende der Liste (.wb-row--end)
//        decken die klebende Tagesgruppe, Zustandsfarben „Warnung“ und „Fehler“ im Band; nur --wb-*, kein Farbwert, keine neue Animation –
//        „läuft“ dreht über die vorhandene Regel .wb-st--running .wb-icon--spin, die central.css bei inaktiver Zentrale und der Bereich der
//        Grundklassen bei prefers-reduced-motion anhält; Kontrastmodus des Punkts wie die Zeilen der Sitzungen.
// Stand: 2026-11-28
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class PageMarkupTests
{
    private static readonly string[] RunClasses = ["wb-row--tgroup", "wb-row--run", "wb-tmark", "wb-row__dot", "wb-row--end", "wb-row--deep",
        "wb-row__tmarks"];

    [Fact]
    public void Zentrale_Lauf_Name_kuerzt_zuerst_und_bricht_nie_um()
    {
        // Mit flex-wrap bricht ein Element um, dessen Grundgröße (Inhaltsbreite) nicht mehr in die Zeile passt.
        // Der Name hat deshalb die Grundgröße 0 (flex: 1 1 0) und kürzt mit „…“; die Zeit schrumpft nie; nur Zeile 2 bricht um.
        var css = CentralSheet("central.css");
        Assert.Matches(@"\.wb-row--run \.wb-row__title\s*\{[^}]*flex:\s*1 1 0;[^}]*min-width:\s*0;", css);
        Assert.Matches(@"\.wb-row--run \.wb-row__time\s*\{[^}]*flex:\s*none;", css);
        // Kürzen mit „…“ erbt der Name vom Grundtitel (.wb-row__title).
        Assert.Matches(@"\.wb-row__title\s*\{[^}]*overflow:\s*hidden;[^}]*text-overflow:\s*ellipsis;[^}]*white-space:\s*nowrap;", css);
    }

    [Fact]
    public void Zentrale_Seite_des_Laufs_traegt_die_Farben_Warnung_und_Fehler()
    {
        // .wb-st--warn/--error standen nur unter .wb-band und .wb-tarea; #central-detail liegt in keinem.
        var css = CentralSheet("central.css");
        Assert.Matches(@"#central-detail \.wb-st--warn\s*\{\s*color:\s*var\(--wb-warn\);", css);
        Assert.Matches(@"#central-detail \.wb-st--error\s*\{\s*color:\s*var\(--wb-error\);", css);
        Assert.Matches(@"\.wb-callout--error\s*\{[^}]*border-color:\s*var\(--wb-error-line\);[^}]*background:\s*var\(--wb-error-bg\);", css);
        Assert.Matches(@"\.wb-callout--error > \.wb-icon\s*\{[^}]*color:\s*var\(--wb-error\);", css);
    }

    [Fact]
    public void Zentrale_Gruppe_Aufgaben_in_der_Liste()
    {
        var css = CentralSheet("central.css");
        var rules = Rule().Matches(css).Where(m => RunClasses.Any(c => m.Groups[1].Value.Contains(c, StringComparison.Ordinal))).ToList();
        foreach (var cls in new[] { "wb-row--tgroup", "wb-row--run", "wb-tmark" })
            Assert.Contains(rules, m => m.Groups[1].Value.Contains(cls, StringComparison.Ordinal));
        foreach (Match rule in rules)
        {
            var body = rule.Groups[2].Value;
            Assert.DoesNotMatch(ColorValue(), body);                                      // kein Farbwert (alle in tokens.css)
            foreach (Match v in Regex.Matches(body, @"var\(\s*(--[\w-]+)"))
                Assert.StartsWith("--wb-", v.Groups[1].Value, StringComparison.Ordinal);  // nur --wb-*
            Assert.DoesNotContain("animation", body, StringComparison.Ordinal);           // keine neue Animation
            Assert.DoesNotContain("sticky", body, StringComparison.Ordinal);              // die Gruppe klebt nicht (4.6)
        }

        // Kopf (4.1): 30 px, Ebene 2 mit 10 px, Wort 600 in der zweiten Textfarbe, Zahl mit Band-Werten, Marken ohne Kasten.
        Assert.Matches(@"\.wb-row--tgroup\s*\{[^}]*min-height:\s*30px;[^}]*padding-left:\s*10px;[^}]*color:\s*var\(--wb-text-2\);[^}]*font-weight:\s*600;", css);
        Assert.Matches(@"\.wb-row--tgroup \.wb-count\s*\{[^}]*border-color:\s*var\(--wb-band-line\);[^}]*background:\s*var\(--wb-band-control\);"
            + @"[^}]*color:\s*var\(--wb-band-text-2\);", css);
        Assert.Matches(@"\.wb-row--tgroup \.wb-tmark\s*\{[^}]*padding:\s*0;[^}]*border:\s*0;[^}]*background:\s*none;[^}]*font:\s*600 ", css);
        // Zustandsfarben der Marken gegen .wb-tmark aus central-tasks.css.
        foreach (var (state, token) in new[] { ("waiting", "--wb-state-waiting"), ("running", "--wb-state-running"), ("warn", "--wb-warn"), ("error", "--wb-error") })
            Assert.Matches($@"\.wb-row--tgroup \.wb-tmark\.wb-st--{state}\s*\{{\s*color:\s*var\({token}\);", css);
        // Lauf (4.2): zweizeilig 46 px, Ebene 3 mit 54 px, Zeile 2 um 24 px, Punkt 7 px in der Akzentfarbe des Bands.
        Assert.Matches(@"\.wb-row--run\s*\{[^}]*flex-wrap:\s*wrap;[^}]*min-height:\s*46px;[^}]*padding-left:\s*54px;", css);
        Assert.Matches(@"\.wb-row--run \.wb-row__l2\s*\{[^}]*flex-basis:\s*100%;[^}]*padding-left:\s*var\(--wb-space-6\);", css);
        Assert.Matches(@"\.wb-row__dot\s*\{[^}]*width:\s*7px;[^}]*height:\s*7px;[^}]*background:\s*var\(--wb-accent\);", css);
        Assert.Matches(@"\.wb-row--more\.wb-row--deep\s*\{[^}]*padding-left:\s*54px;", css);
        // Am Ende der Liste („Nach Zeit“, „Ordner unbekannt“): deckend über der klebenden Tagesgruppe (z-index 1).
        Assert.Matches(@"\.wb-row--end\s*\{[^}]*z-index:\s*2;[^}]*background-color:\s*var\(--wb-band\);", css);
        Assert.Matches(@"\.wb-group\s*\{[^}]*position:\s*sticky;[^}]*z-index:\s*1;", css);
        // Zustandsfarben der Läufe im Band (4.3: Warnung, Fehler) – über die Rollen des Bands.
        Assert.Matches(@"\.wb-band \.wb-st--warn\s*\{\s*color:\s*var\(--wb-warn\);", css);
        Assert.Matches(@"\.wb-band \.wb-st--error\s*\{\s*color:\s*var\(--wb-error\);", css);

        // „läuft“ dreht nur über die vorhandene Regel, angehalten bei inaktiver Zentrale und bei reduzierter Bewegung.
        Assert.Matches(new Regex(@":root\[data-window=""inactive""\]\s+\.wb-st--running\s+\.wb-icon--spin\s*\{\s*animation:\s*none;\s*\}"), css);
        Assert.Matches(@"@media\s*\(\s*prefers-reduced-motion\s*:\s*reduce\s*\)\s*\{[^{}]*\.wb-st--running \.wb-icon--spin\s*\{\s*animation:\s*none;",
            WerkbankArea());
        var list = Read("js", "central-list.js");
        Assert.Contains("'wb-icon wb-icon--spin'", list, StringComparison.Ordinal);
        Assert.Contains("wb-tmark wb-st--", list, StringComparison.Ordinal);               // die Marke „läuft“ trägt die Zustandsklasse
        Assert.DoesNotContain("wb-tasks", list, StringComparison.Ordinal);                 // nie .wb-tasks… (belegt)

        // Kontrastmodus wie die Zeilen der Sitzungen: der Punkt bleibt sichtbar, in der gewählten Zeile HighlightText.
        var forced = CentralForced();
        Assert.Matches(@"\.wb-row__dot\s*\{[^}]*background:\s*CanvasText;[^}]*forced-color-adjust:\s*none;", forced);
        Assert.Matches(@"\.wb-row\[aria-selected=""true""\] \.wb-row__dot\s*\{[^}]*background:\s*HighlightText;", forced);
    }
}
