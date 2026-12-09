// HostPlatformTests.cs – Regeln hinter den Plattformteilen des WPF-Hosts (ClaudeCockpit.App), ohne Fenster getestet:
//                        Strg-Tabelle für keymap (CtrlKeyTable), gespeicherte Fensterposition (WindowPlacement),
//                        Thema der Titelleiste (CockpitTheme), Texte für Fenstertitel und Hinweise und Neuladen nach einem Absturz des Renderers
//                        (RendererRecovery)
// Stand: 2026-12-09
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Terminal;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class CtrlKeyTableTests
{
    private const int OemTaste = 0xBA; // DE: ü
    private const int MinusTaste = 0xBD;

    [Theory]
    [InlineData(1, 27, 27)]  // genau eine UTF-16-Einheit → Eintrag
    [InlineData(0, 27, 0)]   // kein Zeichen
    [InlineData(-1, 27, 0)]  // tote Taste
    [InlineData(2, 27, 0)]   // mehrere Einheiten (z. B. gespeicherte tote Taste + Zeichen)
    [InlineData(1, 0, 0)]    // eine Einheit, aber das Nullzeichen
    public void Nur_genau_eine_Einheit_ergibt_einen_Eintrag(int result, int unit, int expected)
    {
        var tables = CtrlKeyTable.Build((vk, shift) => vk == OemTaste && !shift ? (result, (char)unit) : (0, '\0'));

        Assert.Equal(expected != 0, tables.Ctrl.ContainsKey(OemTaste));
        Assert.Equal(expected, tables.Ctrl.GetValueOrDefault(OemTaste));
        Assert.Empty(tables.CtrlShift);
    }

    [Fact]
    public void Umschalt_füllt_die_zweite_Tabelle()
    {
        var tables = CtrlKeyTable.Build((vk, shift) => vk == MinusTaste ? (1, shift ? (char)31 : '\0') : (0, '\0'));

        Assert.Empty(tables.Ctrl);
        Assert.Equal(new Dictionary<int, int> { [MinusTaste] = 31 }, tables.CtrlShift);
    }

    [Fact]
    public void Jede_Taste_von_0x08_bis_0xFE_wird_mit_und_ohne_Umschalt_abgefragt()
    {
        var calls = new List<(int Vk, bool Shift)>();
        CtrlKeyTable.Build((vk, shift) =>
        {
            calls.Add((vk, shift));
            return (0, '\0');
        });

        var expected = Enumerable.Range(0x08, 0xFE - 0x08 + 1)
            .SelectMany(vk => new[] { (vk, false), (vk, true) })
            .ToHashSet();
        Assert.Equal(expected.Count, calls.Count);
        Assert.Equal(expected, calls.ToHashSet());
        Assert.Equal(0x08, CtrlKeyTable.FirstVk);
        Assert.Equal(0xFE, CtrlKeyTable.LastVk);
    }

    [Fact]
    public void Tabellen_ergeben_die_keymap_Nachricht()
    {
        // Strg+ü = 27, Strg+A = 1, Strg+Umschalt+Minus = 31.
        var tables = CtrlKeyTable.Build((vk, shift) => (vk, shift) switch
        {
            (0x41, _) => (1, (char)1),
            (OemTaste, false) => (1, (char)27),
            (MinusTaste, true) => (1, (char)31),
            _ => (0, '\0'),
        });

        Assert.Equal(
            """{"type":"keymap","layout":"00000407","ctrl":{"65":1,"186":27},"ctrlShift":{"65":1,"189":31}}""",
            HostMessages.Keymap("00000407", tables.Ctrl, tables.CtrlShift));
    }

    [Fact]
    public void Ohne_Abfragefunktion_wirft()
    {
        Assert.Throws<ArgumentNullException>(() => CtrlKeyTable.Build(null!));
    }
}

public sealed class WindowPlacementTests
{
    // Zwei Bildschirme nebeneinander, links einer mit negativen Koordinaten (Pixel des Bildschirms).
    private static readonly PixelRect Primary = new(0, 0, 1920, 1080);
    private static readonly PixelRect Right = new(1920, 0, 4480, 1440);
    private static readonly PixelRect Left = new(-1920, 0, 0, 1080);
    private static readonly PixelRect[] Screens = [Primary, Right, Left];

    [Fact]
    public void Position_wird_als_JSON_gespeichert_und_wieder_gelesen()
    {
        var placement = new WindowPlacement(-1500, 40, 1100, 720, true);

        var json = placement.ToJson();

        Assert.Equal("""{"left":-1500,"top":40,"width":1100,"height":720,"maximized":true}""", json);
        Assert.Equal(placement, WindowPlacement.FromJson(json));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("kein JSON")]
    [InlineData("[]")]
    [InlineData("""{"left":1,"top":2,"width":800,"height":600}""")]                          // maximized fehlt
    [InlineData("""{"left":"1","top":2,"width":800,"height":600,"maximized":false}""")]       // Text statt Zahl
    [InlineData("""{"left":1.5,"top":2,"width":800,"height":600,"maximized":false}""")]       // Nachkommastellen
    [InlineData("""{"left":1,"top":2,"width":0,"height":600,"maximized":false}""")]           // Breite 0
    [InlineData("""{"left":1,"top":2,"width":800,"height":-5,"maximized":false}""")]          // negative Höhe
    [InlineData("""{"left":1,"top":2,"width":100001,"height":600,"maximized":false}""")]      // unplausibel groß
    [InlineData("""{"left":1000001,"top":2,"width":800,"height":600,"maximized":false}""")]   // unplausibel weit weg
    [InlineData("""{"left":-2147483648,"top":2,"width":800,"height":600,"maximized":false}""")]  // int.MinValue
    [InlineData("""{"left":1,"top":-2147483648,"width":800,"height":600,"maximized":false}""")]
    [InlineData("""{"left":2147483647,"top":2147483647,"width":2147483647,"height":2147483647,"maximized":false}""")]
    [InlineData("""{"left":1,"top":2,"width":-2147483648,"height":-2147483648,"maximized":false}""")]
    [InlineData("""{"left":1,"top":2,"width":800,"height":600,"maximized":"ja"}""")]          // kein Wahrheitswert
    [InlineData("""{"left":1,"top":2,"width":800,"height":600,"maximized":null}""")]
    public void Ungültige_Datei_ergibt_keine_Position(string? json)
    {
        Assert.Null(WindowPlacement.FromJson(json));
    }

    [Fact]
    public void Kommentare_und_unbekannte_Felder_stören_nicht()
    {
        var json = """
            // von Hand bearbeitet
            {"left":10,"top":20,"width":800,"height":600,"maximized":false,"extra":1,}
            """;

        Assert.Equal(new WindowPlacement(10, 20, 800, 600, false), WindowPlacement.FromJson(json));
    }

    [Fact]
    public void Einsame_Ersatzzeichen_in_window_json_werfen_nicht()
    {
        // TryGetProperty("maximized") dekodierte „m\ud800-unbekannt“ und warf; roh im Text wirft
        // Parse(string).
        Assert.Equal(new WindowPlacement(10, 20, 800, 600, false),
            WindowPlacement.FromJson("""{"left":10,"top":20,"width":800,"height":600,"maximized":false,"m\ud800-unbekannt":1}"""));
        Assert.Null(WindowPlacement.FromJson("{\"left\":\"" + '\uD800' + "\"}"));
    }

    [Theory]
    [InlineData(100, 100, 1100, 720, true)]       // ganz auf dem Hauptbildschirm
    [InlineData(2500, 300, 1100, 720, true)]      // ganz auf dem rechten
    [InlineData(1500, 100, 1100, 720, true)]      // über zwei Bildschirme
    [InlineData(-1800, 100, 1100, 720, true)]     // links, negative Koordinaten
    [InlineData(5000, 100, 1100, 720, false)]     // rechts neben allen Bildschirmen
    [InlineData(100, 1500, 1100, 720, false)]     // unter allen Bildschirmen
    [InlineData(4432, 100, 1100, 720, true)]      // genau 48 Pixel sichtbar
    [InlineData(4433, 100, 1100, 720, false)]     // nur 47 Pixel sichtbar
    [InlineData(2500, 1440 - 48, 1100, 720, true)] // unten am rechten Bildschirm: 48 Pixel hoch sichtbar
    [InlineData(100, 1080 - 47, 1100, 720, false)] // unten am Hauptbildschirm nur 47 Pixel hoch sichtbar
    [InlineData(-3100, -800, 1100, 720, false)]   // links oben außerhalb
    public void Position_muss_auf_einem_Bildschirm_sichtbar_sein(int left, int top, int width, int height, bool expected)
    {
        var placement = new WindowPlacement(left, top, width, height, false);

        Assert.Equal(expected, placement.IsOnAnyScreen(Screens));
    }

    [Fact]
    public void Ohne_Bildschirme_liegt_keine_Position_auf_einem()
    {
        Assert.False(new WindowPlacement(0, 0, 800, 600, false).IsOnAnyScreen([]));
        Assert.Equal(48, WindowPlacement.MinVisiblePixels);
    }
}

public sealed class CockpitThemeTests
{
    [Theory]
    [InlineData("dark", null, true)]
    [InlineData("dark", 1, true)]
    [InlineData("light", 0, false)]
    [InlineData("light", null, false)]
    [InlineData("system", 0, true)]     // AppsUseLightTheme = 0 → Windows-App-Modus dunkel
    [InlineData("system", 1, false)]
    [InlineData("system", null, false)] // Wert fehlt → Windows-Standard hell
    [InlineData("unbekannt", 0, true)]  // nicht geprüfter Wert gilt wie „system“
    public void Titelleiste_folgt_dem_Thema(string theme, int? appsUseLightTheme, bool expectedDark)
    {
        Assert.Equal(expectedDark, CockpitTheme.IsDark(theme, appsUseLightTheme));
    }
}

public sealed class HostTextsTests
{
    [Theory]
    [InlineData(@"C:\w\docs\liesmich.md", "liesmich.md – Vorschau – Claude Cockpit")]
    [InlineData("/x/y/z.txt", "z.txt – Vorschau – Claude Cockpit")]
    [InlineData(@"C:\w\a" + "\a" + "b.md", "ab.md – Vorschau – Claude Cockpit")]   // Steuerzeichen entfernt
    [InlineData(null, "Vorschau – Claude Cockpit")]
    [InlineData("", "Vorschau – Claude Cockpit")]
    [InlineData(@"C:\", "Vorschau – Claude Cockpit")]
    public void Titel_des_Vorschaufensters(string? path, string expected)
    {
        Assert.Equal(expected, HostTexts.PreviewWindowTitle(path));
    }

    [Fact]
    public void Langer_Name_im_Titel_des_Vorschaufensters_wird_auf_120_gekürzt()
    {
        Assert.Equal(new string('x', 119) + "… – Vorschau – Claude Cockpit", HostTexts.PreviewWindowTitle(@"C:\" + new string('x', 500)));
        Assert.Equal("Andocken geht gerade nicht: Das Hauptfenster baut seine Anzeige neu auf.", HostTexts.PreviewDockUnavailable);
    }

    [Theory]
    [InlineData(null, "Claude Cockpit")]
    [InlineData("", "Claude Cockpit")]
    [InlineData("   ", "Claude Cockpit")]
    [InlineData("\u0007\u001b", "Claude Cockpit")]                      // nur Steuerzeichen
    [InlineData("Projekt", "Projekt – Claude Cockpit")]
    [InlineData("  a\r\nb\t c ", "a b c – Claude Cockpit")]
    [InlineData("\u001b]0;x\u0007Titel\u009c", "]0;xTitel – Claude Cockpit")] // C0 und C1 fallen weg
    public void Fenstertitel_aus_dem_Terminaltitel(string? terminalTitle, string expected)
    {
        Assert.Equal(expected, HostTexts.WindowTitle(terminalTitle));
    }

    [Fact]
    public void Langer_Terminaltitel_wird_gekürzt()
    {
        var title = HostTexts.WindowTitle(new string('x', 500));

        Assert.Equal(new string('x', HostTexts.MaxTerminalTitle - 1) + "… – Claude Cockpit", title);
    }

    [Theory]
    [InlineData(@"C:\x\Mein Projekt", "Agenten – Mein Projekt – Claude Cockpit")]
    [InlineData(@"C:\x\Mein Projekt\", "Agenten – Mein Projekt – Claude Cockpit")]   // Trenner am Ende
    [InlineData("C:/x/Mein Projekt//", "Agenten – Mein Projekt – Claude Cockpit")]
    [InlineData(@"C:\x\Mein" + "\a" + "Projekt", "Agenten – MeinProjekt – Claude Cockpit")]   // Steuerzeichen entfernt
    [InlineData(@"C:\x\a" + "\r\n" + "b", "Agenten – a b – Claude Cockpit")]   // Leerraum geglättet
    [InlineData(null, "Agenten – Claude Cockpit")]
    [InlineData("", "Agenten – Claude Cockpit")]
    [InlineData(@"C:\", "Agenten – Claude Cockpit")]   // Laufwerkswurzel
    [InlineData(@"C:\x\" + "\a\a", "Agenten – Claude Cockpit")]   // nur Steuerzeichen
    public void Titel_des_Agentenfensters(string? cwd, string expected)
    {
        Assert.Equal(expected, HostTexts.AgentWindowTitle(cwd));
    }

    [Fact]
    public void Langer_Ordnername_im_Titel_des_Agentenfensters_wird_auf_120_gekürzt()
    {
        Assert.Equal("Agenten – " + new string('x', 119) + "… – Claude Cockpit", HostTexts.AgentWindowTitle(@"C:\" + new string('x', 500)));
    }

    [Theory]
    [InlineData(null, "Fertig", "Fertig")]
    [InlineData("", "Fertig", "Fertig")]
    [InlineData("Claude", "Fertig", "Claude: Fertig")]
    [InlineData("Claude", "", "Claude")]
    [InlineData(" Claude\n", " Bitte\r\nprüfen ", "Claude: Bitte prüfen")]
    [InlineData("\u001b", "a\u0007b", "ab")]
    [InlineData(null, "", null)]
    [InlineData("  ", " \u0007 ", null)]
    public void Hinweis_aus_notify(string? title, string body, string? expected)
    {
        Assert.Equal(expected, HostTexts.NotifyBanner(title, body));
    }

    [Fact]
    public void Langer_Hinweis_wird_gekürzt()
    {
        var text = HostTexts.NotifyBanner(null, new string('y', 1000));

        Assert.NotNull(text);
        Assert.Equal(HostTexts.MaxNotifyText, text.Length);
        Assert.EndsWith("…", text);
    }

    [Fact]
    public void Routerfehler_Hinweis_ist_kurz_deutsch_und_ohne_Inhalte()
    {
        Assert.StartsWith("Eine Nachricht der Oberfläche", HostTexts.RouterError);
        Assert.InRange(HostTexts.RouterError.Length, 20, 200);
        Assert.Contains("läuft weiter", HostTexts.RouterError);
        Assert.Contains("\"error\"", HostMessages.Banner("error", HostTexts.RouterError).Replace("\\u00E4", "ä"));
    }

    [Fact]
    public void Fehlende_Datei_wird_mit_Pfad_gemeldet()
    {
        Assert.Equal(@"Datei nicht gefunden: C:\Projekt\fehlt.txt", HostTexts.FileNotFound(@"C:\Projekt\fehlt.txt"));
    }

    // --- Titel mit Zähler, Hinweise aus TrackerNotice, Fehlertexte, Protokollzeile je Hook ---

    [Theory]
    [InlineData(null, 0, "Claude Cockpit")]
    [InlineData(null, 1, "◆ 1 wartet · Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData("Projekt", 1, "◆ 1 wartet · Projekt – Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData("Projekt", 2, "◆ 2 warten · Projekt – Claude Cockpit")]   // Mehrzahl wie die Seitenleiste – Zeichen: Fenstertitel
    [InlineData("Projekt", -1, "Projekt – Claude Cockpit")]
    public void Fenstertitel_mit_Zähler_der_Wartenden(string? terminalTitle, int waiting, string expected)
    {
        Assert.Equal(expected, HostTexts.WindowTitle(terminalTitle, waiting));
    }

    [Theory]   // „Stern“ nur, wenn die Hauptsitzung arbeitet und niemand wartet
    [InlineData("Claude Code", 0, true, "✻ Claude Code – Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData("Claude Code", 0, false, "Claude Code – Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData("Claude Code", 1, true, "◆ 1 wartet · Claude Code – Claude Cockpit")]   // der Zähler geht vor, ohne Stern; Zeichen: Fenstertitel
    [InlineData("Claude Code", 2, true, "◆ 2 warten · Claude Code – Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData("Claude Code", -1, true, "✻ Claude Code – Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData(null, 0, true, "✻ Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData("\u0007", 0, true, "✻ Claude Cockpit")]                                   // nur Steuerzeichen; Zeichen: Fenstertitel
    public void Titel_mit_Arbeitszeichen(string? terminalTitle, int waiting, bool working, string expected)
    {
        Assert.Equal(expected, HostTexts.WindowTitle(terminalTitle, waiting, working));
        if (!working)
            Assert.Equal(HostTexts.WindowTitle(terminalTitle, waiting), HostTexts.WindowTitle(terminalTitle, waiting, working));
    }

    // --- Projektname im Titel: Ordnername vorn im Fenstertitel, in den Nebenfenstern
    //     hinter der Art des Fensters, damit mehrere Cockpits in Taskleiste und Alt+Tab auseinanderzuhalten sind ---

    [Theory]
    [InlineData("✳ Thema", 0, false, "Mein Projekt", "Mein Projekt – ✳ Thema – Claude Cockpit")]
    [InlineData(null, 0, false, "Mein Projekt", "Mein Projekt – Claude Cockpit")]
    [InlineData("\u0007", 0, false, "Mein Projekt", "Mein Projekt – Claude Cockpit")]                  // Titel nur Steuerzeichen
    [InlineData(null, 0, true, "Mein Projekt", "✻ Mein Projekt – Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData("Thema", 0, true, "Mein Projekt", "✻ Mein Projekt – Thema – Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData("Thema", 1, true, "Mein Projekt", "◆ 1 wartet · Mein Projekt – Thema – Claude Cockpit")]   // Zähler vorn; Zeichen: Fenstertitel
    [InlineData("Thema", 2, false, "Mein Projekt", "◆ 2 warten · Mein Projekt – Thema – Claude Cockpit")]   // Zeichen: Fenstertitel
    [InlineData(" mein  projekt ", 0, false, "Mein Projekt", "Mein Projekt – Claude Cockpit")]         // Titel = Ordner: einmal
    [InlineData("Thema", 0, false, null, "Thema – Claude Cockpit")]                                  // ohne Ordner wie bisher
    [InlineData("Thema", 0, false, "", "Thema – Claude Cockpit")]
    [InlineData("Thema", 0, false, "\u0007\u001b", "Thema – Claude Cockpit")]                        // Ordner nur Steuerzeichen
    [InlineData("Thema", 0, false, "a\r\nb", "a b – Thema – Claude Cockpit")]                        // Leerraum geglättet
    public void Fenstertitel_mit_Projektname(string? terminalTitle, int waiting, bool working, string? folder, string expected)
    {
        Assert.Equal(expected, HostTexts.WindowTitle(terminalTitle, waiting, working, folder));
        if (string.IsNullOrEmpty(folder))
            Assert.Equal(HostTexts.WindowTitle(terminalTitle, waiting, working), HostTexts.WindowTitle(terminalTitle, waiting, working, folder));
    }

    [Fact]
    public void Langer_Projektname_im_Fenstertitel_wird_auf_120_gekürzt()
    {
        Assert.Equal(new string('x', 119) + "… – T – Claude Cockpit", HostTexts.WindowTitle("T", 0, false, new string('x', 500)));
    }

    [Theory]
    [InlineData("Mein Projekt", "Nutzung – Mein Projekt – Claude Cockpit", "Archiv – Mein Projekt – Claude Cockpit",
                "claude.ai – Mein Projekt – Claude Cockpit", "liesmich.md – Vorschau – Mein Projekt – Claude Cockpit",
                "Vorschau – Mein Projekt – Claude Cockpit")]
    [InlineData(null, "Nutzung – Claude Cockpit", "Archiv – Claude Cockpit", "claude.ai – Claude Cockpit",
                "liesmich.md – Vorschau – Claude Cockpit", "Vorschau – Claude Cockpit")]
    [InlineData("", "Nutzung – Claude Cockpit", "Archiv – Claude Cockpit", "claude.ai – Claude Cockpit",
                "liesmich.md – Vorschau – Claude Cockpit", "Vorschau – Claude Cockpit")]
    [InlineData("\u0007", "Nutzung – Claude Cockpit", "Archiv – Claude Cockpit", "claude.ai – Claude Cockpit",
                "liesmich.md – Vorschau – Claude Cockpit", "Vorschau – Claude Cockpit")]
    public void Nebenfenster_mit_Projektname(string? folder, string usage, string archive, string artifact, string preview,
                                             string previewWithoutFile)
    {
        Assert.Equal(usage, HostTexts.UsageWindowTitle(folder));
        Assert.Equal(archive, HostTexts.ArchiveWindowTitle(folder));
        Assert.Equal(artifact, HostTexts.ArtifactWindowTitle(folder));
        Assert.Equal(preview, HostTexts.PreviewWindowTitle(@"C:\w\docs\liesmich.md", folder));
        Assert.Equal(previewWithoutFile, HostTexts.PreviewWindowTitle(null, folder));
    }

    [Fact]
    public void Fenster_der_Anzeige_in_der_Zentrale_heisst_wie_die_Nebenfenster()
    {
        Assert.Equal("claude.ai – Zentrale – Claude Cockpit", HostTexts.ArtifactWindowTitle("Zentrale"));
        Assert.NotEqual(HostTexts.CentralWindowTitle, HostTexts.ArtifactWindowTitle("Zentrale"));
    }

    [Fact]
    public void Agentenfenster_nennt_den_Ordner_wie_die_übrigen_Nebenfenster()
    {
        var folder = HostTexts.FolderName(@"C:\x\Mein Projekt");
        Assert.Equal("Agenten – Mein Projekt – Claude Cockpit", HostTexts.AgentWindowTitle(@"C:\x\Mein Projekt"));
        Assert.Equal(HostTexts.UsageWindowTitle(folder).Replace("Nutzung", "Agenten", StringComparison.Ordinal),
                     HostTexts.AgentWindowTitle(@"C:\x\Mein Projekt"));
    }

    [Theory]
    [InlineData("done", null, null, true, true, "info", "Claude ist fertig")]
    [InlineData("done", null, null, false, true, null, null)]
    [InlineData("done", null, null, true, false, null, null)]
    [InlineData("done", null, null, false, false, null, null)]
    [InlineData("agent-error", "prüfer", "failed", true, true, "error", "Agent „prüfer“ mit Fehler beendet")]
    [InlineData("agent-error", "prüfer", null, false, false, "error", "Agent „prüfer“ mit Fehler beendet")]   // auch inaktiv und ohne notifications.done
    [InlineData("agent-error", null, null, true, true, "error", "Ein Agent ist mit Fehler beendet")]
    [InlineData("agent-error", " \u0007 ", null, true, true, "error", "Ein Agent ist mit Fehler beendet")]
    [InlineData("session-end", null, "prompt_input_exit", true, true, "info", "Sitzung beendet (prompt_input_exit)")]
    [InlineData("session-end", null, "prompt_input_exit", false, false, "info", "Sitzung beendet (prompt_input_exit)")]
    [InlineData("session-end", null, null, true, true, "info", "Sitzung beendet")]
    [InlineData("session-end", null, "clear", true, true, null, null)]
    [InlineData("session-end", null, "resume", true, true, null, null)]
    [InlineData("main-error", null, "API Error: Rate limit reached", true, true, null, null)]   // keine Hinweisleiste
    [InlineData("main-error", null, null, false, false, null, null)]
    [InlineData("unbekannt", "x", "y", true, true, null, null)]
    public void Hinweise_je_Art(string kind, string? name, string? reason, bool windowActive, bool notifyDone,
                                string? level, string? text)
    {
        (string Level, string Text)? expected = level is null ? null : (level, text!);

        Assert.Equal(expected, HostTexts.NoticeBanner(new TrackerNotice(kind, "a1", name, reason), windowActive, notifyDone));
    }

    [Theory]
    [InlineData(2, true, true, "Claude wartet auf 2 Agenten")]
    [InlineData(1, true, true, "Claude wartet auf 1 Agenten")]
    [InlineData(2, false, true, null)]
    [InlineData(2, true, false, null)]
    public void Warten_auf_Agenten_nur_bei_aktivem_Fenster(int count, bool windowActive, bool notifyDone, string? text)
    {
        (string Level, string Text)? expected = text is null ? null : ("info", text);

        Assert.Equal(expected, HostTexts.NoticeBanner(new TrackerNotice("agents-running", null, null, null) { Count = count }, windowActive, notifyDone));
        Assert.Equal("Claude wartet auf 3 Agenten", HostTexts.WaitingForAgents(3));
    }

    [Fact]
    public void Hinweistexte_ohne_Steuerzeichen_und_gekürzt()
    {
        Assert.Equal("Claude ist fertig", HostTexts.DoneText);
        Assert.Equal("Agent „ab c“ mit Fehler beendet", HostTexts.AgentError("a\u0007b\r\nc\u009c"));
        Assert.Equal($"Agent „{new string('n', 79)}…“ mit Fehler beendet", HostTexts.AgentError(new string('n', 200)));
        Assert.Equal("Sitzung beendet (xy)", HostTexts.SessionEnded("x\u001by"));
        Assert.Equal($"Sitzung beendet ({new string('r', 39)}…)", HostTexts.SessionEnded(new string('r', 100)));
        Assert.Equal("Sitzung beendet", HostTexts.SessionEnded("\u0007"));
    }

    [Fact]
    public void Fehlertexte_der_Hooks_sind_ganze_deutsche_Sätze()
    {
        Assert.Equal("Claudes Hooks können nicht empfangen werden (HookServer startet nicht). Claude läuft ohne Agenten-Anzeige; Einzelheiten im Protokoll.",
                     HostTexts.HookServerFailed);
        Assert.Equal("Die Sitzungsdatei für Claudes Hooks konnte nicht geschrieben werden. Claude läuft ohne Agenten-Anzeige; Einzelheiten im Protokoll.",
                     HostTexts.SessionFileFailed);
    }

    [Fact]
    public void Hook_Protokollzeile_nur_für_wenige_Ereignisse()
    {
        Assert.Equal("Hook SessionStart angekommen (startup).", HostTexts.HookLogLine(T.Hook("SessionStart", new { session_id = "s1", source = "startup" })));
        Assert.Equal("Hook SessionEnd angekommen (clear).", HostTexts.HookLogLine(T.Hook("SessionEnd", new { reason = "clear" })));
        Assert.Equal("Hook Notification angekommen (permission_prompt).",
                     HostTexts.HookLogLine(T.Hook("Notification", new { notification_type = "permission_prompt", message = "geheim" })));
        Assert.Null(HostTexts.HookLogLine(T.Hook("PostToolUse", new { tool_name = "Bash", tool_input = new { command = "geheim" } })));
        Assert.Null(HostTexts.HookLogLine(T.Hook("Stop", new { session_id = "s1" })));
        Assert.Equal("Hook SessionStart angekommen (ab).", HostTexts.HookLogLine(T.Hook("SessionStart", new { source = "a\u0007\u001bb" })));
        Assert.Equal("Hook SessionStart angekommen.", HostTexts.HookLogLine(T.Hook("SessionStart", new { session_id = "s1" })));
        Assert.Equal($"Hook SessionEnd angekommen ({new string('r', 39)}…).", HostTexts.HookLogLine(T.Hook("SessionEnd", new { reason = new string('r', 100) })));
    }

    /// <summary>Ein Ereignis mit Absender.</summary>
    private static HookEvent WithOrigin(string eventName, object payload, HookOrigin origin) =>
        new(eventName, JsonSerializer.SerializeToElement(payload), DateTimeOffset.Now, origin);

    [Fact]
    public void HookLogLine_nennt_die_Hintergrund_Sitzung()
    {
        var foreign = new HookOrigin(HookOriginKind.Foreign, "e111df78", 44396, false);
        var anonymous = new HookOrigin(HookOriginKind.Foreign, null, 44396, false);
        Assert.Equal("Hook SessionStart angekommen (fork; Hintergrund e111df78).",
                     HostTexts.HookLogLine(WithOrigin("SessionStart", new { source = "fork" }, foreign)));
        Assert.Equal("Hook SessionStart angekommen (fork; Hintergrund ohne Kurzkennung).",
                     HostTexts.HookLogLine(WithOrigin("SessionStart", new { source = "fork" }, anonymous)));
        Assert.Equal("Hook SessionEnd angekommen (other; Hintergrund e111df78).",
                     HostTexts.HookLogLine(WithOrigin("SessionEnd", new { reason = "other" }, foreign)));
        Assert.Equal("Hook SessionStart angekommen (Hintergrund e111df78).",
                     HostTexts.HookLogLine(WithOrigin("SessionStart", new { session_id = "s1" }, foreign)));
        Assert.Null(HostTexts.HookLogLine(WithOrigin("Stop", new { session_id = "s1" }, foreign)));

        // Eine Kennung, die nicht der Regel folgt, kommt nie ins Protokoll.
        Assert.Equal("Hook SessionStart angekommen (fork; Hintergrund ohne Kurzkennung).",
                     HostTexts.HookLogLine(WithOrigin("SessionStart", new { source = "fork" },
                                                      new HookOrigin(HookOriginKind.Foreign, @"C:\Users\x", null, false))));

        // Eigene Ereignisse unverändert, auch mit Prozessnummer.
        Assert.Equal("Hook SessionStart angekommen (startup).",
                     HostTexts.HookLogLine(WithOrigin("SessionStart", new { source = "startup" }, new HookOrigin(HookOriginKind.Own, null, 45136, false))));
        Assert.Equal("Hook SessionStart angekommen (startup).",
                     HostTexts.HookLogLine(WithOrigin("SessionStart", new { source = "startup" }, HookOrigin.Own)));
    }

    // --- Texte der Windows-Benachrichtigungen ---

    private static readonly DateTimeOffset T0 = SnapshotBuilder.T0;

    [Fact]
    public void Toast_bei_Freigabe_und_Frage()
    {
        Assert.Equal(("Projekt · Claude wartet auf deine Freigabe", "Bash git status"),
                     HostTexts.WaitToast(SnapshotBuilder.Waiting(null), 0, "Projekt"));
        Assert.Equal(("Projekt · Agent „prüfer“ wartet auf deine Freigabe", "Bash git status · + 2 weitere"),
                     HostTexts.WaitToast(SnapshotBuilder.Waiting("a1", name: "prüfer"), 2, "Projekt"));
        Assert.Equal(("Projekt · Claude hat eine Frage", "Welche Datei soll ich nehmen?"),
                     HostTexts.WaitToast(SnapshotBuilder.Waiting(null, "question", "AskUserQuestion", "Welche Datei soll ich nehmen?"), 0, "Projekt"));
        Assert.Equal(("Projekt · Agent „prüfer“ hat eine Frage", "Welche Datei? · + 1 weitere"),
                     HostTexts.WaitToast(SnapshotBuilder.Waiting("a1", "question", "AskUserQuestion", "Welche Datei?", name: "prüfer"), 1, "Projekt"));
        // Rückfall aus Notification (permission_prompt) ohne Werkzeug und Eingabe: nur der Titel
        Assert.Equal(("Projekt · Claude wartet auf deine Freigabe", (string?)null),
                     HostTexts.WaitToast(SnapshotBuilder.Waiting(null, tool: "", summary: ""), 0, "Projekt"));
        Assert.Equal(("Projekt · Claude wartet auf deine Freigabe", "+ 3 weitere"),
                     HostTexts.WaitToast(SnapshotBuilder.Waiting(null, tool: "", summary: ""), 3, "Projekt"));
        Assert.Equal(("Claude wartet auf deine Freigabe", "Bash git status"),
                     HostTexts.WaitToast(SnapshotBuilder.Waiting(null), -1, ""));   // ohne Ordnername
        Assert.Equal(("Projekt · Ein Agent wartet auf deine Freigabe", "Bash git status"),
                     HostTexts.WaitToast(SnapshotBuilder.Waiting("a1", name: "\a"), 0, "Projekt"));

        // Dasselbe über das Ereignis WaitStarted (ohne „+ n weitere“)
        var e = new SessionEvent(SessionEventKind.WaitStarted, T0, AgentId: "a1", Name: "prüfer", WaitKind: "permission",
                                 Tool: "Edit", Summary: "src/a.cs");
        Assert.Equal("Projekt · Agent „prüfer“ wartet auf deine Freigabe", HostTexts.ToastTitle(e, "Projekt"));
        Assert.Equal("Edit src/a.cs", HostTexts.ToastBody(e));
        var q = e with { AgentId = null, Name = "Hauptsitzung", WaitKind = "question", Tool = "AskUserQuestion", Summary = "Weiter?" };
        Assert.Equal("Projekt · Claude hat eine Frage", HostTexts.ToastTitle(q, "Projekt"));
        Assert.Equal("Weiter?", HostTexts.ToastBody(q));
    }

    [Fact]
    public void WaitToast_einer_Hintergrund_Sitzung()
    {
        Assert.Equal("Hintergrund-Sitzung e111df78", HostTexts.BackgroundName("e111df78"));
        Assert.Equal("Hintergrund-Sitzung", HostTexts.BackgroundName(null));
        Assert.Equal("Hintergrund-Sitzung", HostTexts.BackgroundName(""));
        Assert.Equal("Hintergrund-Sitzung", HostTexts.BackgroundName("-rf"));   // nur eine gültige Kurzkennung

        var bg = SnapshotBuilder.Waiting("bg:e111df78", tool: "Bash", summary: "ls", name: HostTexts.BackgroundName("e111df78"));
        Assert.Equal(("demo · Hintergrund-Sitzung e111df78 wartet auf deine Freigabe", "Bash ls"), HostTexts.WaitToast(bg, 0, "demo"));
        Assert.Equal(("demo · Hintergrund-Sitzung e111df78 hat eine Frage", "Welche Variante?"),
                     HostTexts.WaitToast(bg with { Kind = "question", Tool = "AskUserQuestion", Summary = "Welche Variante?" }, 0, "demo"));
        Assert.Equal("demo · Hintergrund-Sitzung wartet auf deine Freigabe",
                     HostTexts.WaitToast(bg with { AgentId = "bg:s:bg-2", Name = HostTexts.BackgroundName(null) }, 0, "demo").Title);

        // Dasselbe über das Ereignis WaitStarted
        var e = new SessionEvent(SessionEventKind.WaitStarted, T0, AgentId: "bg:e111df78", Name: "Hintergrund-Sitzung e111df78",
                                 WaitKind: "permission", Tool: "Bash", Summary: "ls");
        Assert.Equal("demo · Hintergrund-Sitzung e111df78 wartet auf deine Freigabe", HostTexts.ToastTitle(e, "demo"));
    }

    [Fact]
    public void Toast_wenn_Claude_fertig_ist_oder_mit_Fehler()
    {
        var done = new SessionEvent(SessionEventKind.MainDone, T0);
        Assert.Equal("Projekt · Claude ist fertig", HostTexts.ToastTitle(done, "Projekt"));
        Assert.Null(HostTexts.ToastBody(done));

        var failed = new SessionEvent(SessionEventKind.MainFailed, T0, Reason: "API Error: Rate limit reached");
        Assert.Equal("Projekt · Claude: Fehler", HostTexts.ToastTitle(failed, "Projekt"));
        Assert.Equal("API Error: Rate limit reached", HostTexts.ToastBody(failed));
        Assert.Null(HostTexts.ToastBody(failed with { Reason = null }));
        Assert.Null(HostTexts.ToastBody(failed with { Reason = " \a " }));
    }

    [Fact]
    public void Toast_bei_Fehler_eines_Agenten()
    {
        var e = new SessionEvent(SessionEventKind.AgentEnded, T0, AgentId: "a1", Name: "prüfer", State: "error",
                                 Reason: "Werkzeug fehlgeschlagen");
        Assert.Equal("Projekt · Agent „prüfer“ mit Fehler beendet", HostTexts.ToastTitle(e, "Projekt"));
        Assert.Equal("Werkzeug fehlgeschlagen", HostTexts.ToastBody(e));
        Assert.Null(HostTexts.ToastBody(e with { Reason = null }));   // Grund nur, falls bekannt
        Assert.Equal("Projekt · Ein Agent ist mit Fehler beendet", HostTexts.ToastTitle(e with { Name = null }, "Projekt"));
        // Andere Endzustände bekommen keinen Toast; ihr Text folgt dem Ende eines Laufs
        Assert.Equal("Projekt · Agent „prüfer“ fertig", HostTexts.ToastTitle(e with { State = "done" }, "Projekt"));
        Assert.Equal("Projekt · Agent „prüfer“ gestoppt", HostTexts.ToastTitle(e with { State = "stopped" }, "Projekt"));
        Assert.Equal("Projekt · Agent „prüfer“ beendet", HostTexts.ToastTitle(e with { State = "ended" }, "Projekt"));
    }

    [Fact]
    public void Toast_bei_Gate_eines_Workflows()
    {
        var e = new SessionEvent(SessionEventKind.GateDone, T0, RunKey: "wf-1", RunName: "review", GateIndex: 0,
                                 GateTitle: "Prüfen", Done: 3, Total: 4, NextGate: "Bericht");
        Assert.Equal("Projekt · Workflow review · Gate „Prüfen“ abgeschlossen", HostTexts.ToastTitle(e, "Projekt"));
        Assert.Equal("3/4 Agenten · weiter mit „Bericht“", HostTexts.ToastBody(e));
        Assert.Equal("3/4 Agenten", HostTexts.ToastBody(e with { NextGate = null }));   // kein Gate mit Agenten mehr
        Assert.Equal("Projekt · Workflow · Gate abgeschlossen", HostTexts.ToastTitle(e with { RunName = null, GateTitle = "" }, "Projekt"));
    }

    [Fact]
    public void Toast_am_Ende_eines_Workflows()
    {
        var e = new SessionEvent(SessionEventKind.RunEnded, T0, State: "done", RunKey: "wf-1", RunName: "review", Done: 12,
                                 Total: 12, DurationMs: 17 * 60_000 + 30_000);
        Assert.Equal("Projekt · Workflow review fertig", HostTexts.ToastTitle(e, "Projekt"));
        Assert.Equal("12 Agenten · 17 min", HostTexts.ToastBody(e));
        Assert.Equal("Projekt · Workflow review mit Fehler beendet", HostTexts.ToastTitle(e with { State = "error" }, "Projekt"));
        Assert.Equal("Projekt · Workflow review gestoppt", HostTexts.ToastTitle(e with { State = "stopped" }, "Projekt"));
        Assert.Equal("1 Agent · 45 s", HostTexts.ToastBody(e with { Total = 1, DurationMs = 45_900 }));
        Assert.Equal("12 Agenten", HostTexts.ToastBody(e with { DurationMs = null }));
        Assert.Equal("Projekt · Workflow fertig", HostTexts.ToastTitle(e with { RunName = " " }, "Projekt"));
    }

    [Theory]   // „‹m› min“ bzw. „‹s› s“ (abgerundet); in Core gab es keine Hilfsfunktion für Laufzeiten
    [InlineData(-5, "0 s")]
    [InlineData(0, "0 s")]
    [InlineData(999, "0 s")]
    [InlineData(59_999, "59 s")]
    [InlineData(60_000, "1 min")]
    [InlineData(17 * 60_000 + 59_999, "17 min")]
    [InlineData(2 * 3_600_000, "120 min")]
    public void Dauer_im_Toast(long ms, string expected)
    {
        Assert.Equal(expected, HostTexts.ToastDuration(ms));
    }

    [Fact]
    public void Toast_Agentenfenster_bereit()
    {
        Assert.Equal(("Projekt · Agentenfenster bereit", "3 Agenten laufen"), HostTexts.AgentWindowReadyToast(3, "Projekt"));
        Assert.Equal(("Projekt · Agentenfenster bereit", "1 Agent läuft"), HostTexts.AgentWindowReadyToast(1, "Projekt"));
        Assert.Equal(("Agentenfenster bereit", "0 Agenten laufen"), HostTexts.AgentWindowReadyToast(-2, ""));
    }

    [Fact]
    public void Hinweis_Agentenfenster_bereit()   // im Vordergrund statt des Toasts
    {
        Assert.Equal("Agentenfenster bereit – 3 Agenten laufen.", HostTexts.AgentWindowReadyBanner(3));
        Assert.Equal("Agentenfenster bereit – 1 Agent läuft.", HostTexts.AgentWindowReadyBanner(1));
        Assert.Equal("Agentenfenster bereit – 0 Agenten laufen.", HostTexts.AgentWindowReadyBanner(-1));
    }

    [Fact]
    public void Hinweis_wenn_Windows_Benachrichtigungen_aus_sind()
    {
        Assert.Equal("Windows-Benachrichtigungen sind ausgeschaltet – Hinweise kommen nur im Cockpit. (Einstellungen → System → Benachrichtigungen)",
                     HostTexts.NotificationsOffBanner);
    }

    [Fact]
    public void Texte_nach_einem_Absturz_des_Browserprozesses()
    {
        Assert.Equal("Die Anzeige wurde nach einem Absturz neu aufgebaut. Ältere Ausgaben sind nicht mehr da.",
                     HostTexts.RebuiltBanner);
        Assert.Equal("Die Anzeige konnte nicht wiederhergestellt werden. Claude läuft weiter.", HostTexts.RecoveryFailedText);
        Assert.Equal("Erneut versuchen", HostTexts.RecoveryRetryButton);
    }

    [Fact]
    public void Ereignisse_ohne_Toast_werfen()   // Start eines Laufs und Ende eines Wartens haben keinen Toast
    {
        var started = new SessionEvent(SessionEventKind.RunStarted, T0, RunKey: "wf-1", RunName: "review");
        var ended = new SessionEvent(SessionEventKind.WaitEnded, T0, Name: "Hauptsitzung", WaitKind: "permission", Tool: "Bash");

        Assert.Throws<ArgumentException>(() => HostTexts.ToastTitle(started, "Projekt"));
        Assert.Throws<ArgumentException>(() => HostTexts.ToastBody(started));
        Assert.Throws<ArgumentException>(() => HostTexts.ToastTitle(ended, "Projekt"));
        Assert.Throws<ArgumentException>(() => HostTexts.ToastBody(ended));
    }

    [Theory]   // Ordnername wie im Titel des Agentenfensters
    [InlineData(@"C:\x\Mein Projekt", "Mein Projekt")]
    [InlineData(@"C:\x\Mein Projekt\", "Mein Projekt")]
    [InlineData("C:/x/a\r\nb//", "a b")]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(@"C:\", "")]
    public void Ordnername_aus_dem_Arbeitsordner(string? cwd, string expected)
    {
        Assert.Equal(expected, HostTexts.FolderName(cwd));
    }

    [Fact]
    public void Texte_gekürzt_ohne_Steuerzeichen()
    {
        // Name mit Zeilenumbruch und ESC, Frage mit 500 Zeichen, Ordnername mit BEL
        var (title, body) = HostTexts.WaitToast(SnapshotBuilder.Waiting("a1", "question", "AskUserQuestion", new string('f', 500),
                                                                        name: "prü\nfer\e[31m"), 2, "Pro\ajekt");
        Assert.Equal("Projekt · Agent „prü fer[31m“ hat eine Frage", title);
        Assert.NotNull(body);
        Assert.Equal(HostTexts.MaxToastBody, body.Length);
        Assert.Equal(new string('f', 185) + "… · + 2 weitere", body);

        // Lange Namen: Ordner und Name je höchstens 30 Zeichen, damit der Rest des Titels lesbar bleibt
        var longName = new string('n', 300);
        var longFolder = new string('o', 300);
        var waitTitle = HostTexts.WaitToast(SnapshotBuilder.Waiting("a1", name: longName), 0, longFolder).Title;
        Assert.Equal($"{new string('o', 29)}… · Agent „{new string('n', 29)}…“ wartet auf deine Freigabe", waitTitle);

        // Titel höchstens 100, Text höchstens 200 Zeichen, auch wenn alle Teile lang sind
        var gate = new SessionEvent(SessionEventKind.GateDone, T0, RunKey: "wf-1", RunName: longName, GateTitle: longName,
                                    Done: 1, Total: 2, NextGate: longName);
        var gateTitle = HostTexts.ToastTitle(gate, longFolder);
        var gateBody = HostTexts.ToastBody(gate);
        Assert.Equal(HostTexts.MaxToastTitle, gateTitle.Length);
        Assert.EndsWith("…", gateTitle);
        Assert.NotNull(gateBody);
        Assert.InRange(gateBody.Length, 1, HostTexts.MaxToastBody);

        var failed = new SessionEvent(SessionEventKind.MainFailed, T0, Reason: "a\e\a" + (char)0x9B + "\r\n" + new string('r', 1000));
        var failedBody = HostTexts.ToastBody(failed);
        Assert.NotNull(failedBody);
        Assert.Equal(HostTexts.MaxToastBody, failedBody.Length);
        Assert.StartsWith("a rrr", failedBody);

        var agent = new SessionEvent(SessionEventKind.AgentEnded, T0, AgentId: "a1", Name: longName + "\e", State: "error",
                                     Reason: new string('g', 1000));
        var run = new SessionEvent(SessionEventKind.RunEnded, T0, State: "error", RunKey: "wf-1", RunName: "\t" + longName,
                                   Done: 1, Total: 2, DurationMs: 1000);
        var (readyTitle, readyBody) = HostTexts.AgentWindowReadyToast(int.MaxValue, longFolder + "\e");
        string?[] titles = [title, waitTitle, gateTitle, HostTexts.ToastTitle(failed, longFolder), HostTexts.ToastTitle(agent, longFolder),
                            HostTexts.ToastTitle(run, longFolder), readyTitle];
        string?[] bodies = [body, gateBody, failedBody, HostTexts.ToastBody(agent), HostTexts.ToastBody(run), readyBody];
        foreach (var t in titles)
        {
            Assert.NotNull(t);
            Assert.InRange(t.Length, 1, HostTexts.MaxToastTitle);
            Assert.DoesNotContain(t, char.IsControl);
        }
        foreach (var b in bodies)
        {
            Assert.NotNull(b);
            Assert.InRange(b.Length, 1, HostTexts.MaxToastBody);
            Assert.DoesNotContain(b, char.IsControl);
        }
    }
}

public sealed class RendererRecoveryTests
{
    [Fact]
    public void Neu_laden_höchstens_einmal_je_Sperrzeit()
    {
        // Absturz des Renderers: neu laden, aber nicht in einer Schleife, wenn die Seite bei jedem
        // Laden wieder abstürzt.
        var recovery = new RendererRecovery(TimeSpan.FromSeconds(30));

        Assert.True(recovery.TryBeginReload(TimeSpan.FromSeconds(100)));
        Assert.False(recovery.TryBeginReload(TimeSpan.FromSeconds(100)));
        Assert.False(recovery.TryBeginReload(TimeSpan.FromSeconds(129.999)));
        Assert.True(recovery.TryBeginReload(TimeSpan.FromSeconds(130)));   // genau nach der Sperrzeit
        Assert.False(recovery.TryBeginReload(TimeSpan.FromSeconds(140)));  // abgelehnte Versuche verlängern nichts
        Assert.True(recovery.TryBeginReload(TimeSpan.FromSeconds(160)));
    }

    [Fact]
    public void Standard_sperrt_dreißig_Sekunden()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), RendererRecovery.DefaultMinInterval);
        var recovery = new RendererRecovery();
        Assert.True(recovery.TryBeginReload(TimeSpan.Zero));
        Assert.False(recovery.TryBeginReload(TimeSpan.FromSeconds(29)));
        Assert.True(recovery.TryBeginReload(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Restliche_Sperrzeit_für_den_Nachversuch()
    {
        // Nach einem gesperrten Absturz lief kein Renderer mehr, das Fenster blieb dauerhaft
        // schwarz. Der Host plant deshalb einen Nachversuch, sobald die Sperre abgelaufen ist.
        var recovery = new RendererRecovery(TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.Zero, recovery.RemainingBlock(TimeSpan.FromSeconds(5)));   // noch nie neu geladen
        Assert.True(recovery.TryBeginReload(TimeSpan.FromSeconds(100)));
        Assert.Equal(TimeSpan.FromSeconds(30), recovery.RemainingBlock(TimeSpan.FromSeconds(100)));
        Assert.Equal(TimeSpan.FromSeconds(26), recovery.RemainingBlock(TimeSpan.FromSeconds(104)));
        Assert.Equal(TimeSpan.Zero, recovery.RemainingBlock(TimeSpan.FromSeconds(130)));
        Assert.Equal(TimeSpan.Zero, recovery.RemainingBlock(TimeSpan.FromSeconds(200)));
        Assert.False(recovery.TryBeginReload(TimeSpan.FromSeconds(104)));                 // Abfrage ändert nichts
        Assert.True(recovery.TryBeginReload(TimeSpan.FromSeconds(130)));
    }
}

public sealed class AgentWindowPlacementTests
{
    // Hauptbildschirm P, rechts S, links L; Hauptfenster M (Rechtecke wie PixelRect: rechts/unten ausschließlich).
    // Regeln des Workflow-Fensters ohne Versatz je weiteres Fenster.
    private static readonly ScreenInfo P = new(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), true);
    private static readonly ScreenInfo S = new(new PixelRect(1920, 0, 3840, 1080), new PixelRect(1920, 0, 3840, 1040), false);
    private static readonly ScreenInfo L = new(new PixelRect(-1920, 0, 0, 1080), new PixelRect(-1920, 0, 0, 1040), false);
    private static readonly PixelRect M = new(100, 100, 1100, 820);

    [Fact]
    public void Gespeicherte_Position_abseits_aller_Bildschirme_fällt_auf_die_Regel_zurück()   // Bildschirm abgesteckt
    {
        var saved = new WindowPlacement(2300, 100, 1000, 700, Maximized: false);          // lag auf S, S ist weg
        var (p, rule) = AgentWindowPlacement.Choose(saved, [P], M);
        Assert.Equal("neben dem Hauptfenster", rule);
        Assert.Equal(new WindowPlacement(1100, 100, 820, 800, false), p);
        Assert.True(p.IsOnAnyScreen([P.Bounds]));
    }

    [Fact]
    public void Gespeicherte_sichtbare_Position_gilt()
    {
        var saved = new WindowPlacement(300, 200, 900, 700, false);
        var (p, rule) = AgentWindowPlacement.Choose(saved, [P], M);
        Assert.Equal(("gespeichert", saved), (rule, p));

        var maximiert = saved with { Maximized = true };
        var (m, rule2) = AgentWindowPlacement.Choose(maximiert, [P], M);
        Assert.Equal(("gespeichert", maximiert), (rule2, m));
    }

    [Fact]
    public void Zweiter_Bildschirm_wird_genommen_mittig_in_Standardgröße()
    {
        var (p, rule) = AgentWindowPlacement.Choose(null, [P, S], M);
        Assert.Equal(("zweiter Bildschirm", new WindowPlacement(2280, 120, 1200, 800, false)), (rule, p));

        var (links, rule2) = AgentWindowPlacement.Choose(null, [P, S, L], M);              // erster Nicht-Hauptbildschirm von links
        Assert.Equal(("zweiter Bildschirm", new WindowPlacement(-1560, 120, 1200, 800, false)), (rule2, links));
    }

    [Fact]
    public void Hauptfenster_auf_dem_zweiten_Bildschirm_dann_neben_dem_Hauptfenster()   // Regel 2 nur für einen Bildschirm ohne das Hauptfenster
    {
        var aufS = new PixelRect(2020, 100, 3020, 820);
        var (p, rule) = AgentWindowPlacement.Choose(null, [P, S], aufS);
        Assert.Equal(("neben dem Hauptfenster", new WindowPlacement(3020, 100, 820, 800, false)), (rule, p));   // rechts daneben auf S
    }

    [Fact]
    public void Hauptfenster_auf_dem_zweiten_Bildschirm_dann_der_dritte()
    {
        var dritter = new ScreenInfo(new PixelRect(3840, 0, 5760, 1080), new PixelRect(3840, 0, 5760, 1040), false);
        var (p, rule) = AgentWindowPlacement.Choose(null, [P, S, dritter], new PixelRect(2020, 100, 3020, 820));
        Assert.Equal(("zweiter Bildschirm", new WindowPlacement(4200, 120, 1200, 800, false)), (rule, p));
    }

    [Fact]
    public void Hauptfenster_überwiegend_links_dann_der_nächste_Nicht_Hauptbildschirm()   // „überwiegend“ = größter Schnitt
    {
        var meistLinks = new PixelRect(-1500, 100, 300, 820);                               // 1500 px auf L, 300 px auf P
        var (p, rule) = AgentWindowPlacement.Choose(null, [P, S, L], meistLinks);
        Assert.Equal(("zweiter Bildschirm", new WindowPlacement(2280, 120, 1200, 800, false)), (rule, p));

        var etwasRechts = new PixelRect(1000, 100, 2100, 820);                              // 920 px auf P, 180 px auf S
        var (q, rule2) = AgentWindowPlacement.Choose(null, [P, S], etwasRechts);
        Assert.Equal(("zweiter Bildschirm", new WindowPlacement(2280, 120, 1200, 800, false)), (rule2, q));   // S bleibt frei genug
    }

    [Fact]
    public void Ohne_zweiten_Bildschirm_rechts_neben_dem_Hauptfenster()
    {
        var (p, rule) = AgentWindowPlacement.Choose(null, [P], M);
        Assert.Equal(("neben dem Hauptfenster", new WindowPlacement(1100, 100, 820, 800, false)), (rule, p));
    }

    [Fact]
    public void Kein_Platz_rechts_dann_links()
    {
        var (p, rule) = AgentWindowPlacement.Choose(null, [P], new PixelRect(800, 100, 1800, 820));
        Assert.Equal(("neben dem Hauptfenster", new WindowPlacement(0, 100, 800, 800, false)), (rule, p));
    }

    [Fact]
    public void Kein_Platz_neben_dem_Hauptfenster_dann_rechtsbündig()
    {
        var (p, rule) = AgentWindowPlacement.Choose(null, [P], new PixelRect(-8, -8, 1928, 1048));   // maximiert
        Assert.Equal(("neben dem Hauptfenster", new WindowPlacement(720, 0, 1200, 800, false)), (rule, p));
    }

    [Fact]
    public void Kein_Versatz()   // ein Fenster je Cockpit – jede Regel liefert ihren Platz ohne Versatz
    {
        Assert.Equal((new WindowPlacement(2280, 120, 1200, 800, false), "zweiter Bildschirm"), AgentWindowPlacement.Choose(null, [P, S], M));
        Assert.Equal(AgentWindowPlacement.Choose(null, [P, S], M), AgentWindowPlacement.Choose(null, [P, S], M));
        Assert.Equal((new WindowPlacement(1100, 100, 820, 800, false), "neben dem Hauptfenster"), AgentWindowPlacement.Choose(null, [P], M));
        var saved = new WindowPlacement(300, 200, 900, 700, false);
        Assert.Equal((saved, "gespeichert"), AgentWindowPlacement.Choose(saved, [P], M));
        Assert.Equal((new WindowPlacement(100, 100, 1200, 800, false), "ohne Bildschirm"), AgentWindowPlacement.Choose(saved, [], M));
        Assert.Null(typeof(AgentWindowPlacement).GetField("CascadeStep"));
        Assert.Equal(3, typeof(AgentWindowPlacement).GetMethod(nameof(AgentWindowPlacement.Choose))!.GetParameters().Length);
    }

    [Fact]
    public void Mindestgröße_des_Fensters()   // 720 × 480 Pixel, höchstens der Arbeitsbereich
    {
        Assert.Equal((720, 480), (AgentWindowPlacement.MinWidth, AgentWindowPlacement.MinHeight));
        Assert.Equal((1200, 800), (AgentWindowPlacement.DefaultWidth, AgentWindowPlacement.DefaultHeight));

        // Gespeichert kleiner: auf die Mindestgröße gehoben, Lage bleibt.
        var (p, rule) = AgentWindowPlacement.Choose(new WindowPlacement(300, 200, 500, 300, false), [P], M);
        Assert.Equal(("gespeichert", new WindowPlacement(300, 200, 720, 480, false)), (rule, p));

        // Gespeichert kleiner nahe dem Rand: gehoben, dann in den Arbeitsbereich geschoben.
        var (r, _) = AgentWindowPlacement.Choose(new WindowPlacement(1500, 800, 400, 200, false), [P], M);
        Assert.Equal(new WindowPlacement(1200, 560, 720, 480, false), r);

        // Arbeitsbereich kleiner als die Mindestgröße: so groß wie der Arbeitsbereich.
        var klein = new ScreenInfo(new PixelRect(0, 0, 640, 480), new PixelRect(0, 0, 640, 400), true);
        var (k, _) = AgentWindowPlacement.Choose(new WindowPlacement(10, 10, 500, 300, false), [klein], new PixelRect(0, 0, 300, 200));
        Assert.Equal(new WindowPlacement(0, 0, 640, 400, false), k);

        // Neben dem Hauptfenster bleiben 650 px (mindestens 600, Regel 3): 720 breit, an den rechten Rand geschoben.
        var (n, rule2) = AgentWindowPlacement.Choose(null, [P], new PixelRect(0, 100, 1270, 820));
        Assert.Equal(("neben dem Hauptfenster", new WindowPlacement(1200, 100, 720, 800, false)), (rule2, n));

        // Maximiert gespeichert: unverändert (die Größe im Normalzustand klemmt WPF über MinWidth und MinHeight).
        var maximiert = new WindowPlacement(300, 200, 500, 300, true);
        Assert.Equal((maximiert, "gespeichert"), AgentWindowPlacement.Choose(maximiert, [P], M));
    }

    [Fact]
    public void Mindestgröße_bei_150_Prozent()   // Mindestmaß in DIP, Rechnung in Pixeln
    {
        var p150 = new ScreenInfo(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1032), true, 1.5);
        var (p, rule) = AgentWindowPlacement.Choose(null, [p150], new PixelRect(0, 100, 1270, 820));
        Assert.Equal("neben dem Hauptfenster", rule);   // rechts bleiben 650 px, nötig sind 1080
        Assert.True(p.Width >= 1080, $"Breite {p.Width}");
        Assert.True(p.Height >= 720, $"Höhe {p.Height}");
        Assert.True(p.Left >= 0 && p.Left + p.Width <= 1920 && p.Top >= 0 && p.Top + p.Height <= 1032);

        // Ist der Platz neben dem Hauptfenster groß genug für die skalierte Mindestbreite, gilt er: Standardbreite
        // 1800 px (1200 DIP), begrenzt auf die 1220 px rechts; Standardhöhe 1200 px, begrenzt auf den Arbeitsbereich.
        var (q, rule2) = AgentWindowPlacement.Choose(null, [p150], new PixelRect(0, 100, 700, 820));
        Assert.Equal(("neben dem Hauptfenster", new WindowPlacement(700, 0, 1220, 1032, false)), (rule2, q));
    }

    [Fact]
    public void Standardgröße_in_DIP_auf_skaliertem_zweitem_Bildschirm()
    {
        // 1200 × 800 DIP bei 150 % = 1800 × 1200 px, mittig im Arbeitsbereich (3840 × 2100).
        var s150 = new ScreenInfo(new PixelRect(1920, 0, 5760, 2160), new PixelRect(1920, 0, 5760, 2100), false, 1.5);
        var (p, rule) = AgentWindowPlacement.Choose(null, [P, s150], M);
        Assert.Equal(("zweiter Bildschirm", new WindowPlacement(2940, 450, 1800, 1200, false)), (rule, p));
    }

    [Fact]
    public void Gespeicherte_kleine_Größe_bei_150_Prozent_angehoben()
    {
        var p150 = new ScreenInfo(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1032), true, 1.5);
        var (p, rule) = AgentWindowPlacement.Choose(new WindowPlacement(300, 200, 500, 300, false), [p150], M);
        Assert.Equal(("gespeichert", new WindowPlacement(300, 200, 1080, 720, false)), (rule, p));

        // Zweiter Bildschirm mit eigener Skalierung: der Faktor des Bildschirms, auf dem das Fenster landet.
        var s200 = new ScreenInfo(new PixelRect(1920, 0, 2944, 768), new PixelRect(1920, 0, 2944, 700), false, 2.0);
        var (q, _) = AgentWindowPlacement.Choose(null, [P, s200], M);
        Assert.Equal((1024, 700), (q.Width, q.Height));   // 1440 × 960 Mindestmaß, begrenzt auf den Arbeitsbereich
    }

    [Fact]
    public void Kleiner_Arbeitsbereich_verkleinert_das_Fenster()
    {
        var klein = new ScreenInfo(new PixelRect(1920, 0, 2944, 768), new PixelRect(1920, 0, 2944, 700), false);
        var (p, rule) = AgentWindowPlacement.Choose(null, [P, klein], M);
        Assert.Equal("zweiter Bildschirm", rule);
        Assert.Equal((1024, 700), (p.Width, p.Height));
        Assert.Equal((1920, 0), (p.Left, p.Top));
    }

    [Fact]
    public void Ohne_Bildschirme_eine_feste_Position()
    {
        var (p, rule) = AgentWindowPlacement.Choose(null, [], M);
        Assert.Equal(("ohne Bildschirm", new WindowPlacement(100, 100, 1200, 800, false)), (rule, p));
    }

    [Fact]
    public void Gespeichert_ragt_über_den_Rand_wird_hineingeschoben_Größe_bleibt()
    {
        var (p, rule) = AgentWindowPlacement.Choose(new WindowPlacement(1500, 800, 900, 700, false), [P], M);
        Assert.Equal(("gespeichert", new WindowPlacement(1020, 340, 900, 700, false)), (rule, p));
    }

    [Fact]
    public void Gespeichert_größer_als_der_Arbeitsbereich_wird_verkleinert()   // (b)
    {
        var (p, rule) = AgentWindowPlacement.Choose(new WindowPlacement(100, 50, 2400, 1500, false), [P], M);
        Assert.Equal(("gespeichert", new WindowPlacement(0, 0, 1920, 1040, false)), (rule, p));
    }

    [Fact]
    public void Gespeichert_über_zwei_Bildschirmen_klemmt_in_den_mit_dem_größeren_Schnitt()   // (c)
    {
        var saved = new WindowPlacement(1700, 100, 1000, 700, false);                      // 220 px auf P, 780 px auf S
        var (p, rule) = AgentWindowPlacement.Choose(saved, [P, S], M);
        Assert.Equal(("gespeichert", new WindowPlacement(1920, 100, 1000, 700, false)), (rule, p));
    }

    [Fact]
    public void Gespeichert_bei_leerer_Bildschirmliste_ohne_Bildschirm()
    {
        var (p, rule) = AgentWindowPlacement.Choose(new WindowPlacement(300, 200, 900, 700, false), [], M);
        Assert.Equal(("ohne Bildschirm", new WindowPlacement(100, 100, 1200, 800, false)), (rule, p));
    }
}
