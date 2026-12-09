// TokenContrastTests.cs – Kontrast der Farbpaare aus css/tokens.css nach WCAG 2.1
// Stand: 2026-12-03
using System.Globalization;
using System.Text.RegularExpressions;
using Jint;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class TokenContrastTests
{
    private static readonly string TokensPath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "css", "tokens.css");

    /// <summary>Variablen eines Farbschemas (Block :root[data-theme="…"]) aus tokens.css.</summary>
    private static Dictionary<string, string> Tokens(string theme)
    {
        var css = File.ReadAllText(TokensPath);
        var block = ThemeBlock().Matches(css).Single(m => m.Groups[1].Value == theme).Groups[2].Value;
        return Variable().Matches(block).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim(), StringComparer.Ordinal);
    }

    private static double Luminance(string hex)
    {
        Assert.Matches("^#[0-9a-fA-F]{6}$", hex);
        double Channel(int index)
        {
            var c = int.Parse(hex.AsSpan(1 + index * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(0) + 0.7152 * Channel(1) + 0.0722 * Channel(2);
    }

    private static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static void AssertContrast(string theme, string foreground, string background, double minimum)
    {
        var tokens = Tokens(theme);
        var ratio = Contrast(tokens[foreground], tokens[background]);
        Assert.True(ratio >= minimum,
            $"{theme}: {foreground} ({tokens[foreground]}) auf {background} ({tokens[background]}) hat {ratio:0.00}:1, verlangt {minimum}:1");
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Aktiver_Suchtreffer_lesbar_und_erkennbar(string theme)
    {
        // Der aktive Treffer bekommt eine eigene Dekoration mit Vorder- und Hintergrund über der Auswahl
        // (search-highlight.js); die Schrift dort ist also --search-active-foreground, nicht die des Terminals.
        AssertContrast(theme, "search-active-foreground", "search-active-background", 4.5);
        // Die Markierung selbst hebt sich vom Terminal ab (Zustand „aktiver Treffer“, 1.4.11).
        AssertContrast(theme, "search-active-background", "term-background", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Übrige_Suchtreffer_lesbar_und_erkennbar(string theme)
    {
        // Übrige Treffer: Dekoration der unteren Ebene ohne eigene Schrift → Terminalschrift auf dem Trefferhintergrund;
        // erkennbar am Rahmen (Search-Addon: outline in --search-match-border).
        AssertContrast(theme, "term-foreground", "search-match-background", 4.5);
        AssertContrast(theme, "search-match-border", "term-background", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Primärschaltfläche_und_Fokusring(string theme)
    {
        // „Neu starten“ hat einen Rahmen in der Akzentfarbe, nicht in der Fokusfarbe; beides hebt
        // sich von der Ende-Anzeige (--wb-raised) und vom Grund der Schaltfläche ab.
        // Auch Zielzeile data-target der Nachrichtenliste in der Schublade.
        AssertContrast(theme, "wb-accent", "wb-raised", 3.0);
        AssertContrast(theme, "wb-accent", "wb-control", 3.0);
        AssertContrast(theme, "wb-focus", "wb-raised", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Ziehlinie_sichtbar(string theme)
    {
        // Die Ziehlinie am Griff der Seitenleiste liegt beim Ziehen über dem Terminal und zeigt die
        // künftige Breite (Zustand, WCAG 1.4.11).
        AssertContrast(theme, "wb-accent", "term-background", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Zustandsfarben_lesbar(string theme)
    {
        // Agenten-Kacheln: Symbol, Zustandstext und Gruppenüberschrift stehen in der Zustandsfarbe
        // auf der Seitenleiste (--wb-panel), auf der Kachel (--wb-card) und auf der überfahrenen Kachel.
        // Untätig (= gedimmter Text) ist mitgeprüft, obwohl der Plan es nicht nennt.
        foreach (var state in new[] { "wb-state-running", "wb-state-waiting", "wb-state-idle", "wb-state-done", "wb-error", "wb-state-ended" })
        {
            AssertContrast(theme, state, "wb-panel", 4.5);
            AssertContrast(theme, state, "wb-card", 4.5);
            AssertContrast(theme, state, "wb-panel-hover", 4.5);
        }
        // Texte der Kachel (Name, Kennzahlen, Arbeitszeilen) auf dem Grund der Kachel. Arbeitszeilen in der weicheren
        // Textfarbe wie im Mockup.
        AssertContrast(theme, "wb-text", "wb-card", 4.5);
        AssertContrast(theme, "wb-text-2", "wb-card", 4.5);
        AssertContrast(theme, "wb-text-2", "wb-panel-hover", 4.5);
        AssertContrast(theme, "wb-text-3", "wb-card", 4.5);
        AssertContrast(theme, "wb-text-3", "wb-panel-hover", 4.5);
        // Rahmen der gewählten Kachel (Akzentfarbe, nie die Fokusfarbe) und der wartenden Kachel (Zustand, 1.4.11).
        AssertContrast(theme, "wb-accent", "wb-card", 3.0);
        AssertContrast(theme, "wb-state-waiting", "wb-card", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Diff_und_Terminaldarstellung_lesbar(string theme)
    {
        // Detailansicht: Diffzeilen mit eigener Schrift auf ihrem Grund, Terminal-Darstellung auf
        // --term-background (Schrift, gedimmte Zeilen, Fehler, laufender Schritt).
        AssertContrast(theme, "wb-diff-add", "wb-diff-add-bg", 4.5);
        AssertContrast(theme, "wb-diff-del", "wb-diff-del-bg", 4.5);
        AssertContrast(theme, "wb-diff-hunk", "wb-diff-hunk-bg", 4.5);
        foreach (var token in new[] { "term-foreground", "wb-text-3", "wb-error", "wb-state-running" })
            AssertContrast(theme, token, "term-background", 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Vorschau_lesbar(string theme)
    {
        // Text-Vorschau auf dem Grund des Terminals: Einfärbung von .json/.xml, Zeilennummern,
        // Text und Platzhalter („Lade …“).
        foreach (var token in new[]
                 {
                     "code-key", "code-string", "code-number", "code-literal", "code-punct", "code-tag", "code-attr",
                     "code-comment", "wb-gutter", "wb-text", "wb-text-3",
                 })
            AssertContrast(theme, token, "term-background", 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Markdown_lesbar(string theme)
    {
        // Markdown-Vorschau im Rahmen auf dem Grund des Terminals: Links und
        // gedimmter Text (Zitat, gesperrtes Bild), Text in Code auf --md-code-bg; der Balken des Zitats als Form
        // (1.4.11).
        AssertContrast(theme, "md-link", "term-background", 4.5);
        AssertContrast(theme, "wb-text-3", "term-background", 4.5);
        AssertContrast(theme, "wb-text", "md-code-bg", 4.5);
        AssertContrast(theme, "md-link", "md-code-bg", 4.5);
        AssertContrast(theme, "wb-field-border", "term-background", 3.0);
    }

    /// <summary>Syntaxfarben der Codeblöcke in der Detailansicht, in beiden Farbsätzen dieselben.</summary>
    private static readonly string[] SyntaxTokens =
        ["tok-comment", "tok-function", "tok-keyword", "tok-number", "tok-punct", "tok-string", "tok-tag", "tok-type", "tok-variable"];

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Agententexte_als_Markdown_lesbar(string theme)
    {
        // jede Syntaxfarbe auf dem Grund der Codeblöcke
        // (--md-code-bg, in Verlauf und Terminal derselbe), dort auch die Schrift; Links auf allen Gründen der Detailansicht
        // (Schublade bzw. Agentenfenster, Schritte, Reiter „Terminal“), der Balken eines Zitats als Form (1.4.11). Der
        // Kontrastmodus von Windows (forced-colors) ersetzt diese Farben durch Systemfarben – dort gibt es nichts zu prüfen.
        var names = Tokens(theme).Keys.Where(k => k.StartsWith("tok-", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(SyntaxTokens, names);
        foreach (var token in SyntaxTokens)
            AssertContrast(theme, token, "md-code-bg", 4.5);
        AssertContrast(theme, "wb-text", "md-code-bg", 4.5);
        AssertContrast(theme, "wb-text-3", "md-code-bg", 4.5); // gekürzte Zeile „@ …“ in diff-Blöcken
        foreach (var background in new[] { "wb-raised", "wb-card", "term-background" })
        {
            AssertContrast(theme, "md-link", background, 4.5);
            AssertContrast(theme, "wb-text-2", background, 4.5);  // Überschriften Ebene 5, Zitat
            AssertContrast(theme, "wb-text-3", background, 4.5); // Überschriften Ebene 6, Bild, Hinweis
            AssertContrast(theme, "wb-field-border", background, 3.0);
        }
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Haken_der_Aufgabenliste_sichtbar(string theme)
    {
        // Fix 8 (Beobachtung 8D): eigene Box für input.task in css/preview.css – Rand gegen den Grund, gefüllte Box
        // „erledigt“ gegen den Grund und der Haken darauf (term-background auf md-link, dasselbe Verhältnis), je als
        // Bedienelement mindestens 3:1 (1.4.11). Dokumentiert die Forderung; die 4,5:1 für Text prüfen andere Tests.
        AssertContrast(theme, "wb-text-3", "term-background", 3.0);
        AssertContrast(theme, "md-link", "term-background", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Reiterleiste_lesbar(string theme)
    {
        // Reiterleiste über dem Terminal: Reiter auf --wb-panel (gedimmt, überfahren in
        // Textfarbe), der aktive auf --term-background mit Akzentlinie (Zustand, 1.4.11); ◆ und ✓ am Reiter „Terminal“
        // in den Zustandsfarben auf der Leiste; ✕ überfahren auf --wb-control-hover.
        AssertContrast(theme, "wb-text-3", "wb-panel", 4.5);
        AssertContrast(theme, "wb-text", "wb-panel", 4.5);
        AssertContrast(theme, "wb-text", "term-background", 4.5);
        AssertContrast(theme, "wb-accent", "term-background", 3.0);
        AssertContrast(theme, "wb-state-waiting", "wb-panel", 4.5);
        AssertContrast(theme, "wb-state-done", "wb-panel", 4.5);
        AssertContrast(theme, "wb-text", "wb-control-hover", 4.5);
        AssertContrast(theme, "wb-focus", "wb-panel", 3.0);
        AssertContrast(theme, "wb-focus", "term-background", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Hinweise_und_Umschalter_der_Vorschau_lesbar(string theme)
    {
        // Hinweiszeile im Vorschau-Reiter: Text und Symbol je Stufe auf ihrem
        // Grund; Umschalter „Vorschau | Änderungen“: gedrückt in --wb-text auf --wb-control-pressed, überfahren auf
        // --wb-control-hover; Kopf eines Patches gedimmt auf dem Grund des Terminals.
        foreach (var level in new[] { "info", "warn", "error" })
        {
            AssertContrast(theme, "wb-text", $"wb-{level}-bg", 4.5);
            AssertContrast(theme, $"wb-{level}", $"wb-{level}-bg", 4.5);
        }
        AssertContrast(theme, "wb-text", "wb-control-pressed", 4.5);
        AssertContrast(theme, "wb-text", "wb-control-hover", 4.5);
        AssertContrast(theme, "wb-text-3", "term-background", 4.5);
        AssertContrast(theme, "wb-text-3", "term-background", 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Dateien_in_der_Detailansicht_und_Dialog_lesbar(string theme)
    {
        // In der Schublade (--wb-raised) liegt eine überfahrene Zeile auf
        // --wb-control und die aktive samt Aktionszeile auf --wb-control-hover (auf dem Grund der Schublade wäre
        // --wb-raised der Seitenleiste unsichtbar). Der Dialog „Öffnen mit …“ steht auf --wb-raised
        // (oben geprüft), seine Programme auf --wb-control, überfahren --wb-control-hover; Fokusring darauf 3:1.
        foreach (var background in new[] { "wb-control", "wb-control-hover" })
        {
            foreach (var foreground in new[] { "wb-text", "wb-text-2", "wb-text-3", "wb-diff-add", "wb-diff-del", "wb-warn", "wb-info" })
                AssertContrast(theme, foreground, background, 4.5);
            AssertContrast(theme, "wb-focus", background, 3.0);
        }
        AssertContrast(theme, "wb-focus", "wb-raised", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Git_Anzeige_und_Liste_lesbar(string theme)
    {
        // Die Liste #git-panel liegt auf --wb-raised, eine überfahrene Zeile auf
        // --wb-control, die aktive samt Aktionszeile auf --wb-control-hover (wie in der Schublade). Symbole je Art
        // (geändert --wb-warn, neu --wb-diff-add, gelöscht --wb-diff-del, umbenannt/kopiert --wb-info, Konflikt
        // --wb-error), Pfad, Zuordnung und Abzeichen. In der Statusleiste „✗ git ≥ 2.45 nötig“ in
        // --wb-warn und „⎇ ✗“ in --wb-error auf --wb-panel.
        foreach (var background in new[] { "wb-raised", "wb-control", "wb-control-hover" })
        {
            foreach (var foreground in new[] { "wb-text", "wb-text-2", "wb-text-3", "wb-diff-add", "wb-diff-del", "wb-warn", "wb-info", "wb-error" })
                AssertContrast(theme, foreground, background, 4.5);
        }
        AssertContrast(theme, "wb-warn", "wb-panel", 4.5);
        AssertContrast(theme, "wb-error", "wb-panel", 4.5);
        AssertContrast(theme, "wb-focus", "wb-control-hover", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Kontextmenü_und_markierte_Zeile_lesbar(string theme)
    {
        // Das Menü liegt auf --wb-raised, ein überfahrener Eintrag
        // auf --wb-control-hover (Texte und Überschrift in --wb-text-3 4,5:1, Fokusring 3:1). Die Zeile des
        // offenen Menüs trägt einen inneren Rahmen in --wb-accent (Zustand, 3:1) auf jedem Grund einer Dateizeile:
        // Seitenleiste (--wb-panel, überfahren --wb-panel-hover, aktiv --wb-raised), Schublade und
        // git-Liste (--wb-raised, überfahren --wb-control, aktiv --wb-control-hover).
        foreach (var background in new[] { "wb-raised", "wb-control-hover" })
        {
            foreach (var foreground in new[] { "wb-text", "wb-text-3" })
                AssertContrast(theme, foreground, background, 4.5);
            AssertContrast(theme, "wb-focus", background, 3.0);
        }
        foreach (var background in new[] { "wb-panel", "wb-panel-hover", "wb-raised", "wb-control", "wb-control-hover" })
            AssertContrast(theme, "wb-accent", background, 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Rahmen_Aufgaben_und_Nachrichten_lesbar(string theme)
    {
        // Der Fortschrittsbalken (Rahmen und Aufgabenblock) zeigt „erledigt“ in --wb-state-done und „in
        // Arbeit“ in --wb-state-running auf der Spur --wb-line (Markierung, 3:1; gerechnet dunkel 6,33/5,09, hell
        // 4,10/4,27). Texte, Zustellstand „angekommen“/„noch nicht aufgenommen“ auf der Schublade 4,5:1.
        foreach (var mark in new[] { "wb-state-done", "wb-state-running" })
            AssertContrast(theme, mark, "wb-line", 3.0);
        foreach (var foreground in new[] { "wb-text", "wb-text-3", "wb-state-done", "wb-state-waiting" })
            AssertContrast(theme, foreground, "wb-raised", 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Archivfenster_lesbar(string theme)
    {
        foreach (var foreground in new[] { "wb-text", "wb-text-2", "wb-text-3", "wb-info", "wb-error", "wb-state-done", "wb-error", "wb-state-ended", "wb-state-idle" })
            AssertContrast(theme, foreground, "wb-bg", 4.5);
        foreach (var foreground in new[] { "wb-text", "wb-text-2", "wb-text-3", "wb-warn", "wb-info" })
        {
            AssertContrast(theme, foreground, "wb-panel", 4.5);
            AssertContrast(theme, foreground, "wb-raised", 4.5);
        }
        foreach (var background in new[] { "wb-panel-hover", "wb-control-hover", "wb-control-pressed" })
        {
            AssertContrast(theme, "wb-text", background, 4.5);
            AssertContrast(theme, "wb-text-3", background, 4.5);
        }
        AssertContrast(theme, "wb-text-2", "wb-panel-hover", 4.5);
        AssertContrast(theme, "wb-info", "wb-info-bg", 4.5);
        AssertContrast(theme, "wb-warn", "wb-warn-bg", 4.5);
        AssertContrast(theme, "wb-text", "wb-match", 4.5);
        AssertContrast(theme, "wb-accent", "wb-bg", 3.0);
        AssertContrast(theme, "wb-accent", "wb-panel", 3.0);
        AssertContrast(theme, "wb-focus", "wb-bg", 3.0);
        // Feldränder 3:1 (WCAG 1.4.11) gegen den Grund des Felds und der Suchzeile bzw. des Dialogs;
        // Knopf „Ablageort wählen …“ (--wb-info) im Hinweis auf --wb-warn-bg; Fehlereintrag überfahren oder gewählt.
        AssertContrast(theme, "wb-field-border", "wb-bg", 3.0);
        AssertContrast(theme, "wb-field-border", "wb-raised", 3.0);
        AssertContrast(theme, "wb-info", "wb-warn-bg", 4.5);
        AssertContrast(theme, "wb-error", "wb-panel", 4.5);
        // Dialoge Packen, gepackte Archive, Ablageorte (archive-dialogs.js): Kasten --wb-raised, Eingaben auf
        // --wb-bg, Einträge und Orte auf --wb-control (überfahren --wb-control-hover, gedrückt --wb-control-pressed),
        // Hinweis und Verweigerung --wb-warn auf --wb-warn-bg, gesperrter Knopf --wb-text-3 auf --wb-control;
        // Akzentrahmen des Knopfs „Packen“ und Fokusring 3:1.
        foreach (var background in new[] { "wb-control", "wb-control-hover", "wb-control-pressed" })
        {
            foreach (var foreground in new[] { "wb-text", "wb-text-2", "wb-text-3" })
                AssertContrast(theme, foreground, background, 4.5);
            AssertContrast(theme, "wb-focus", background, 3.0);
        }
        AssertContrast(theme, "wb-focus", "wb-raised", 3.0);
        AssertContrast(theme, "wb-accent", "wb-control", 3.0);
        AssertContrast(theme, "wb-accent", "wb-raised", 3.0);
        AssertContrast(theme, "wb-warn", "wb-raised", 4.5);
        // Zustände der Orte (Haken --wb-state-done, Warnung --wb-warn, „nur lesend“ und
        // „ⓘ“ --wb-info) auf der Zeile --wb-control bzw. dem Kasten --wb-raised; Warnsymbol am Knopf „Archiv“ --wb-warn auf der
        // Statusleiste (--wb-bg).
        foreach (var foreground in new[] { "wb-state-done", "wb-warn", "wb-info" })
            AssertContrast(theme, foreground, "wb-control", 4.5);
        AssertContrast(theme, "wb-info", "wb-control-hover", 3.0);
        AssertContrast(theme, "wb-warn", "wb-bg", 4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Nutzungsbalken_lesbar(string theme)
    {
        // Balken in der Reiterleiste (Grund --wb-panel). Die Füllung je
        // Stufe (ok, warn, high) hebt sich von der Spur --wb-track ab (Markierung, 3:1), Spur und Füllung vom Grund;
        // Beschriftung, Wert und Marke (!, !!) stehen in Textfarbe bzw. gedimmt auf dem Grund (4,5:1), auch überfahren
        // (--wb-control-hover). Im Kontrastmodus (forced-colors) gelten Systemfarben (cockpit.css).
        foreach (var level in new[] { "wb-state-done", "wb-state-waiting", "wb-error" })
        {
            AssertContrast(theme, level, "wb-track", 3.0);
            AssertContrast(theme, level, "wb-panel", 3.0);
        }
        AssertContrast(theme, "wb-track", "wb-panel", 1.2);
        foreach (var background in new[] { "wb-panel", "wb-control-hover" })
        {
            AssertContrast(theme, "wb-text", background, 4.5);
            AssertContrast(theme, "wb-text-3", background, 4.5);
        }
        AssertContrast(theme, "wb-state-waiting", "wb-control-hover", 3.0);
        AssertContrast(theme, "wb-error", "wb-control-hover", 3.0);
        AssertContrast(theme, "wb-focus", "wb-panel", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Anzeige_claude_ai_lesbar(string theme)
    {
        foreach (var background in new[] { "wb-panel", "wb-raised" })
            foreach (var foreground in new[] { "wb-text", "wb-text-3", "wb-info", "wb-warn", "wb-error" })
                AssertContrast(theme, foreground, background, 4.5);
        foreach (var (symbol, background) in new[] { ("wb-info", "wb-info-bg"), ("wb-warn", "wb-warn-bg"), ("wb-error", "wb-error-bg") })
        {
            AssertContrast(theme, symbol, background, 4.5);
            AssertContrast(theme, "wb-text", background, 4.5);
            AssertContrast(theme, "wb-focus", background, 3.0);
        }
        AssertContrast(theme, "wb-focus", "wb-raised", 3.0);
        AssertContrast(theme, "wb-focus", "wb-panel", 3.0);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void Reiter_der_Anzeige_lesbar(string theme)
    {
        // hinterer Reiter
        // durchsichtig auf dem Grund der Kopfzeile (--wb-panel), vorderer Reiter auf --wb-raised, überfahrener
        // Reiter auf --wb-control-hover; Titel (Text), Marken und ✕ als Zeichen in --wb-info, --wb-warn,
        // --wb-error und --wb-text-3 (je 4,5:1, mehr als die 3:1 für Symbole); Akzentlinie unter dem
        // vorderen Reiter 3:1; Hauptknopf der Karte: Schrift in --wb-on-accent auf der Fläche --wb-accent, ebenso 4,5:1.
        foreach (var background in new[] { "wb-panel", "wb-raised", "wb-control-hover" })
        {
            foreach (var foreground in new[] { "wb-text-3", "wb-info", "wb-warn", "wb-error" })
                AssertContrast(theme, foreground, background, 4.5);
        }
        AssertContrast(theme, "wb-text-2", "wb-panel", 4.5);
        AssertContrast(theme, "wb-text", "wb-raised", 4.5);
        AssertContrast(theme, "wb-text", "wb-control-hover", 4.5);
        AssertContrast(theme, "wb-accent", "wb-raised", 3.0);
        AssertContrast(theme, "wb-accent", "wb-panel", 3.0);
        // bis dahin --wb-bg auf --wb-accent, hell 4,08:1 (der Test maß die Werte der alten Themenblöcke).
        AssertContrast(theme, "wb-on-accent", "wb-accent", 4.5);
        AssertContrast(theme, "wb-focus", "wb-panel", 3.0);
        AssertContrast(theme, "wb-focus", "wb-raised", 3.0);
    }

    [Fact]
    public void Teammate_Farben_wie_in_team_format()
    {
        var json = JsModule.Load("team-format.js").Evaluate("JSON.stringify(TEAMMATE_COLORS)").AsString();
        var names = System.Text.Json.JsonSerializer.Deserialize<string[]>(json)!;
        foreach (var theme in new[] { "dark", "light" })
            foreach (var name in names.Append("neutral"))
                Assert.True(Tokens(theme).ContainsKey($"teammate-{name}"), $"{theme}: --teammate-{name} fehlt in tokens.css");
    }

    [GeneratedRegex("""\:root\[data-theme="(dark|light)"\]\s*\{([^}]*)\}""")]
    private static partial Regex ThemeBlock();

    [GeneratedRegex("""--([\w-]+)\s*:\s*([^;]+);""")]
    private static partial Regex Variable();
}
