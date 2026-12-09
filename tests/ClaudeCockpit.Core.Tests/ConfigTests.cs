// ConfigTests.cs
// Stand: 2026-12-08
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class ConfigTests
{
    private static string WriteConfig(TempDir dir, string json)
    {
        var path = dir.Combine("config.json");
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }

    private static ConfigLoadResult LoadJson(TempDir dir, string json) => ConfigStore.Load(WriteConfig(dir, json));

    [Fact]
    public void Standardwerte_wie_in_der_Spezifikation()
    {
        var d = CockpitConfig.Default;
        Assert.Null(d.ClaudePath);
        Assert.Equal("Cascadia Mono, Cascadia Code, Consolas, monospace", d.FontFamily);
        Assert.Equal(14, d.FontSize);
        Assert.Equal(10000, d.Scrollback);
        Assert.Equal("webgl", d.Renderer);
        Assert.True(d.Unicode11);
        Assert.True(d.EmulateWindowsTerminal);
        Assert.True(d.UseBundledConpty);
        Assert.False(d.DevTools);
        Assert.Equal("system", d.Theme);
        Assert.Equal("editor", d.LinksFileAction);
        Assert.Equal(new CockpitConfig(), d);
    }

    [Fact]
    public void Fehlende_Datei_liefert_Standardwerte_ohne_Warnung()
    {
        using var dir = new TempDir();
        var r = ConfigStore.Load(dir.Combine("config.json"));
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Fehlender_Ordner_liefert_Standardwerte_ohne_Warnung()
    {
        using var dir = new TempDir();
        var r = ConfigStore.Load(dir.Combine("ClaudeCockpit", "config.json"));
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Teilweise_Datei_ergänzt_Standardwerte()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"fontSize":16}""");
        Assert.Equal(16, r.Config.FontSize);
        Assert.Equal(CockpitConfig.Default with { FontSize = 16 }, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Alle_Schlüssel_werden_gelesen()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """
            {
              "claudePath": "D:\\Tools\\claude.exe",
              "fontFamily": "Consolas",
              "fontSize": 20,
              "scrollback": 0,
              "renderer": "dom",
              "unicode11": false,
              "emulateWindowsTerminal": false,
              "useBundledConpty": false,
              "devTools": true,
              "theme": "light",
              "links": { "fileAction": "explorer" }
            }
            """);
        var expected = new CockpitConfig
        {
            ClaudePath = @"D:\Tools\claude.exe",
            FontFamily = "Consolas",
            FontSize = 20,
            Scrollback = 0,
            Renderer = "dom",
            Unicode11 = false,
            EmulateWindowsTerminal = false,
            UseBundledConpty = false,
            DevTools = true,
            Theme = "light",
            LinksFileAction = "explorer",
        };
        Assert.Equal(expected, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Unbekannte_Schlüssel_werden_ignoriert()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"foo":1}""");
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Theory]
    [InlineData("""{"fontFamily":"Consolas\ud800"}""", "fontFamily")]
    [InlineData("""{"claudePath":"C:\\x\udc00.exe"}""", "claudePath")]
    [InlineData("""{"theme":"dark\ud83d"}""", "theme")]
    [InlineData("""{"links":{"fileAction":"\ud800"}}""", "links.fileAction")]
    public void Text_mit_einsamem_Ersatzzeichen_ist_ungültig(string json, string key)
    {
        // GetString() warf hier InvalidOperationException; Load wirft nie.
        using var dir = new TempDir();
        var r = LoadJson(dir, json);
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Contains($"„{key}“", Assert.Single(r.Warnings));
    }

    [Fact]
    public void Schlüssel_mit_einsamem_Ersatzzeichen_wird_ignoriert()
    {
        // TryGetProperty sucht von hinten und dekodiert dabei jeden Namen, der bis zum ersten Escape gleich anfängt
        // und roh mindestens so lang ist wie der gesuchte: „f\ud800-unbekannt“ beim Suchen nach „fontSize“ → warf.
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"fontSize":16,"f\ud800-unbekannt":1}""");
        Assert.Equal(16, r.Config.FontSize);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Schlüssel_gelten_nur_in_genauer_Schreibweise()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"FontSize":20,"Links":{"fileAction":"explorer"},"links":{"FileAction":"explorer"}}""");
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Ungültiges_JSON_liefert_Standardwerte_mit_Warnung()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"fontSize":""");
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Contains("config.json", Assert.Single(r.Warnings));
    }

    [Theory]
    [InlineData("")]          // 0 Bytes, z. B. während ein Editor die Datei neu schreibt
    [InlineData(" \r\n\t ")]  // nur Leerraum
    public void Leere_Datei_ist_kein_gültiges_JSON(string content)
    {
        // Entscheidung: wie ungültiges JSON – Standardwerte und ein Hinweis; das
        // Speichern des Editors löst danach ein weiteres Ereignis aus, und der Watcher lädt neu.
        using var dir = new TempDir();
        var r = LoadJson(dir, content);
        Assert.Equal(CockpitConfig.Default, r.Config);
        var warning = Assert.Single(r.Warnings);
        Assert.Contains("config.json", warning);
        Assert.Contains("kein gültiges JSON", warning);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("16")]
    [InlineData("\"fontSize\"")]
    [InlineData("null")]
    public void Wurzel_ohne_Objekt_liefert_Standardwerte_mit_Warnung(string json)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, json);
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Contains("config.json", Assert.Single(r.Warnings));
    }

    [Fact]
    public void Kommentare_und_abschließende_Kommas_sind_erlaubt()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """
            // Schrift größer
            {
              /* Größe */ "fontSize": 16,
              "links": { "fileAction": "explorer", },
            }
            """);
        Assert.Equal(CockpitConfig.Default with { FontSize = 16, LinksFileAction = "explorer" }, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Datei_mit_BOM_wird_gelesen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("""{"fontSize":16}""")]);
        var r = ConfigStore.Load(path);
        Assert.Equal(16, r.Config.FontSize);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Ungültige_Werte_fallen_einzeln_zurück()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"fontSize":0,"renderer":"canvas","scrollback":-1,"links":{"fileAction":"run"}}""");
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Equal(4, r.Warnings.Count);
        foreach (var key in new[] { "fontSize", "renderer", "scrollback", "links.fileAction" })
            Assert.Single(r.Warnings, w => w.Contains($"„{key}“"));
    }

    [Fact]
    public void Gültige_Werte_bleiben_neben_ungültigen_erhalten()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"fontSize":100,"theme":"dark"}""");
        Assert.Equal(CockpitConfig.Default with { Theme = "dark" }, r.Config);
        Assert.Contains("„fontSize“", Assert.Single(r.Warnings));
    }

    [Theory]
    [InlineData("""{"fontSize":"16"}""", "fontSize")]
    [InlineData("""{"fontSize":14.5}""", "fontSize")]
    [InlineData("""{"fontSize":null}""", "fontSize")]
    [InlineData("""{"scrollback":1.5}""", "scrollback")]
    [InlineData("""{"scrollback":true}""", "scrollback")]
    [InlineData("""{"renderer":1}""", "renderer")]
    [InlineData("""{"renderer":"WebGL"}""", "renderer")]
    [InlineData("""{"theme":true}""", "theme")]
    [InlineData("""{"theme":"auto"}""", "theme")]
    [InlineData("""{"fontFamily":5}""", "fontFamily")]
    [InlineData("""{"fontFamily":"  "}""", "fontFamily")]
    [InlineData("""{"claudePath":3}""", "claudePath")]
    [InlineData("""{"claudePath":[]}""", "claudePath")]
    [InlineData("""{"unicode11":"false"}""", "unicode11")]
    [InlineData("""{"emulateWindowsTerminal":0}""", "emulateWindowsTerminal")]
    [InlineData("""{"useBundledConpty":null}""", "useBundledConpty")]
    [InlineData("""{"devTools":"true"}""", "devTools")]
    [InlineData("""{"links":"explorer"}""", "links")]
    [InlineData("""{"links":{"fileAction":null}}""", "links.fileAction")]
    public void Falscher_Typ_oder_leerer_Text_ist_ungültig(string json, string key)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, json);
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Contains($"„{key}“", Assert.Single(r.Warnings));
    }

    [Theory]
    [InlineData("fontSize", 6, true)]
    [InlineData("fontSize", 72, true)]
    [InlineData("fontSize", 5, false)]
    [InlineData("fontSize", 73, false)]
    [InlineData("scrollback", 0, true)]
    [InlineData("scrollback", 1000000, true)]
    [InlineData("scrollback", -1, false)]
    [InlineData("scrollback", 1000001, false)]
    public void Grenzen_von_fontSize_und_scrollback(string key, int value, bool valid)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, $$"""{"{{key}}":{{value}}}""");
        var actual = key == "fontSize" ? r.Config.FontSize : r.Config.Scrollback;
        var fallback = key == "fontSize" ? CockpitConfig.Default.FontSize : CockpitConfig.Default.Scrollback;
        Assert.Equal(valid ? value : fallback, actual);
        if (valid) Assert.Empty(r.Warnings);
        else Assert.Contains($"„{key}“", Assert.Single(r.Warnings));
    }

    [Theory]
    [InlineData("""{"claudePath":null}""")]
    [InlineData("""{"claudePath":""}""")]
    [InlineData("""{"claudePath":"  "}""")]
    public void ClaudePath_null_oder_leer_bedeutet_Suche(string json)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, json);
        Assert.Null(r.Config.ClaudePath);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Verschachtelter_Schlüssel_links_fileAction()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"links":{"fileAction":"explorer"}}""");
        Assert.Equal("explorer", r.Config.LinksFileAction);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Gesperrte_Datei_liefert_Standardwerte_mit_Warnung()
    {
        using var dir = new TempDir();
        var path = WriteConfig(dir, """{"fontSize":16}""");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var r = ConfigStore.Load(path);
            Assert.Equal(CockpitConfig.Default, r.Config);
            var warning = Assert.Single(r.Warnings);
            Assert.Contains("config.json", warning);
            Assert.Contains("gesperrt", warning);
        }
    }

    [Fact]
    public void Ordner_statt_Datei_liefert_Standardwerte_mit_Warnung()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        Directory.CreateDirectory(path);
        var r = ConfigStore.Load(path);
        Assert.Equal(CockpitConfig.Default, r.Config);
        var warning = Assert.Single(r.Warnings);
        Assert.Contains("config.json", warning);
        Assert.Contains("kein Zugriff", warning);
    }

    [Fact]
    public void Sonstiger_Lesefehler_nennt_Typ_und_HRESULT_statt_der_Meldung()
    {
        // Exception.Message ist je nach Windows-Sprache lokalisiert (Win32-Fehlertexte); der Hinweis bleibt deutsch und
        // nennt Typ und HRESULT. Ausgelöst über ein Null-Zeichen im Pfad (ArgumentException, E_INVALIDARG).
        var path = Path.Combine(Path.GetTempPath(), "cockpit\0test", "config.json");
        var r = ConfigStore.Load(path);
        Assert.Equal(CockpitConfig.Default, r.Config);
        var warning = Assert.Single(r.Warnings);
        Assert.StartsWith("Die Konfiguration „", warning);
        Assert.EndsWith("“ konnte nicht gelesen werden (Fehler ArgumentException, HRESULT 0x80070057); es gelten die Standardwerte.", warning);
    }

    [Fact]
    public void Zum_Schreiben_offene_Datei_wird_gelesen()
    {
        // Ein Editor hält die Datei mit Schreibzugriff offen und erlaubt anderen nur das Lesen.
        // Das Öffnen gelingt nur mit FileShare.Write (File.ReadAllText erlaubt nur FileShare.Read).
        using var dir = new TempDir();
        var path = WriteConfig(dir, """{"fontSize":16}""");
        using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            var r = ConfigStore.Load(path);
            Assert.Equal(16, r.Config.FontSize);
            Assert.Empty(r.Warnings);
        }
    }

    [Fact]
    public void Standardpfad_liegt_unter_AppData_ClaudeCockpit()
    {
        Assert.Equal(
            @"C:\Users\x\AppData\Roaming\ClaudeCockpit\config.json",
            ConfigStore.DefaultPath(@"C:\Users\x\AppData\Roaming"));
    }

    // --- Seitenleiste, Agenten, Workflows, Hinweise ---

    [Fact]
    public void Schlüssel_der_Stufe_2a_haben_Standardwerte()
    {
        var d = CockpitConfig.Default;
        Assert.True(d.SidebarAutoOpen);
        Assert.Equal(60, d.SidebarAutoCloseSeconds);
        Assert.Equal(380, d.SidebarWidth);
        Assert.Equal(30, d.AgentsCollapseDoneSeconds);
        Assert.Equal(60, d.WorkflowIdleSeconds);
        Assert.Equal(["statusline-setup"], d.SkipAgentTypes);
        Assert.True(d.NotificationsPermission);
        Assert.True(d.NotificationsDone);
        Assert.True(d.NotificationsOnlyWhenUnfocused);
    }

    [Fact]
    public void Agents_markdown_Standard_gelesen_und_falscher_Typ()
    {
        Assert.True(CockpitConfig.Default.AgentsMarkdown);
        using var dir = new TempDir();
        Assert.True(LoadJson(dir, "{}").Config.AgentsMarkdown);
        var off = LoadJson(dir, """{"agents":{"markdown":false}}""");
        Assert.False(off.Config.AgentsMarkdown);
        Assert.Empty(off.Warnings);
        Assert.True(LoadJson(dir, """{"agents":{"markdown":true}}""").Config.AgentsMarkdown);
        var bad = LoadJson(dir, """{"agents":{"markdown":"nein"}}""");
        Assert.True(bad.Config.AgentsMarkdown);
        Assert.Single(bad.Warnings, w => w.Contains("„agents.markdown“"));
        var view = System.Text.Json.JsonSerializer.Serialize((CockpitConfig.Default with { AgentsMarkdown = false }).ToAgentsView());
        Assert.Equal("""{"collapseDoneSeconds":30,"markdown":false}""", view);
    }

    [Fact]   // Weiterleitung der Statuszeile
    public void usage_statusLine_Standard_auto()
    {
        Assert.Equal("auto", CockpitConfig.Default.UsageStatusLine);
        using var dir = new TempDir();
        Assert.Equal("auto", LoadJson(dir, "{}").Config.UsageStatusLine);
        foreach (var value in new[] { "auto", "on", "off" })
        {
            var r = LoadJson(dir, $$$"""{"usage":{"statusLine":"{{{value}}}"}}""");
            Assert.Equal(value, r.Config.UsageStatusLine);
            Assert.Empty(r.Warnings);
        }
    }

    [Theory]   // genaue Schreibweise wie jeder OneOf-Schlüssel, sonst Standard und Warnung
    [InlineData("\"Off\"")]
    [InlineData("\"aus\"")]
    [InlineData("\"\"")]
    [InlineData("false")]
    [InlineData("1")]
    [InlineData("null")]
    public void usage_statusLine_ungueltig_faellt_auf_auto(string value)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, $$$"""{"usage":{"statusLine":{{{value}}}}}""");
        Assert.Equal("auto", r.Config.UsageStatusLine);
        Assert.Single(r.Warnings, w => w.Contains("„usage.statusLine“", StringComparison.Ordinal));
    }

    [Fact]
    public void Schlüssel_der_Stufe_2a_werden_gelesen()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """
            {"sidebar":{"autoOpen":false,"autoCloseSeconds":0,"width":600},"agents":{"collapseDoneSeconds":0},
             "workflowIdleSeconds":1,"skipAgentTypes":["a","statusline-setup"],
             "notifications":{"permission":false,"done":false,"onlyWhenUnfocused":false}}
            """);
        var c = r.Config;
        Assert.False(c.SidebarAutoOpen);
        Assert.Equal(0, c.SidebarAutoCloseSeconds);
        Assert.Equal(600, c.SidebarWidth);
        Assert.Equal(0, c.AgentsCollapseDoneSeconds);
        Assert.Equal(1, c.WorkflowIdleSeconds);
        Assert.Equal(["a", "statusline-setup"], c.SkipAgentTypes);
        Assert.False(c.NotificationsPermission);
        Assert.False(c.NotificationsDone);
        Assert.False(c.NotificationsOnlyWhenUnfocused);
        Assert.Equal(CockpitConfig.Default with
        {
            SidebarAutoOpen = false,
            SidebarAutoCloseSeconds = 0,
            SidebarWidth = 600,
            AgentsCollapseDoneSeconds = 0,
            WorkflowIdleSeconds = 1,
            SkipAgentTypes = ["a", "statusline-setup"],
            NotificationsPermission = false,
            NotificationsDone = false,
            NotificationsOnlyWhenUnfocused = false,
        }, c);
        Assert.Empty(r.Warnings);

        var empty = LoadJson(dir, """{"skipAgentTypes":[]}""");
        Assert.Empty(empty.Config.SkipAgentTypes);
        Assert.Empty(empty.Warnings);
    }

    [Fact]
    public void Ungültige_Werte_der_Stufe_2a_fallen_einzeln_zurück()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """
            {"sidebar":{"width":299,"autoCloseSeconds":-1,"autoOpen":"ja"},"agents":{"collapseDoneSeconds":86401},
             "workflowIdleSeconds":0,"skipAgentTypes":["ok",""],"notifications":{"done":1}}
            """);
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Equal(7, r.Warnings.Count);
        foreach (var key in new[] { "sidebar.width", "sidebar.autoCloseSeconds", "sidebar.autoOpen", "agents.collapseDoneSeconds",
                                    "workflowIdleSeconds", "skipAgentTypes", "notifications.done" })
            Assert.Single(r.Warnings, w => w.Contains($"„{key}“"));
    }

    [Theory]
    [InlineData("sidebar.width", "300", true)]
    [InlineData("sidebar.width", "600", true)]
    [InlineData("sidebar.width", "299", false)]
    [InlineData("sidebar.width", "601", false)]
    [InlineData("sidebar.width", "1.5", false)]
    [InlineData("sidebar.autoCloseSeconds", "0", true)]
    [InlineData("sidebar.autoCloseSeconds", "86400", true)]
    [InlineData("sidebar.autoCloseSeconds", "86401", false)]
    [InlineData("sidebar.autoCloseSeconds", "1.5", false)]
    [InlineData("agents.collapseDoneSeconds", "0", true)]
    [InlineData("agents.collapseDoneSeconds", "86400", true)]
    [InlineData("agents.collapseDoneSeconds", "-1", false)]
    [InlineData("agents.collapseDoneSeconds", "1.5", false)]
    [InlineData("workflowIdleSeconds", "1", true)]
    [InlineData("workflowIdleSeconds", "86400", true)]
    [InlineData("workflowIdleSeconds", "0", false)]
    [InlineData("workflowIdleSeconds", "86401", false)]
    [InlineData("workflowIdleSeconds", "1.5", false)]
    public void Grenzwerte_der_Stufe_2a(string key, string value, bool valid)
    {
        using var dir = new TempDir();
        var dot = key.IndexOf('.');
        var json = dot < 0
            ? $$"""{"{{key}}":{{value}}}"""
            : "{\"" + key[..dot] + "\":{\"" + key[(dot + 1)..] + "\":" + value + "}}";
        var r = LoadJson(dir, json);
        int Read(CockpitConfig c) => key switch
        {
            "sidebar.width" => c.SidebarWidth,
            "sidebar.autoCloseSeconds" => c.SidebarAutoCloseSeconds,
            "agents.collapseDoneSeconds" => c.AgentsCollapseDoneSeconds,
            _ => c.WorkflowIdleSeconds,
        };
        if (valid)
        {
            Assert.Equal(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture), Read(r.Config));
            Assert.Empty(r.Warnings);
        }
        else
        {
            Assert.Equal(CockpitConfig.Default, r.Config);
            Assert.Contains($"„{key}“", Assert.Single(r.Warnings));
        }
    }

    // --- Kachelgröße des Agentenfensters ---

    [Theory]
    [InlineData("tileMinWidth", "240", true)]
    [InlineData("tileMinWidth", "1000", true)]
    [InlineData("tileMinWidth", "100", false)]     // kein Klemmen auf 240: Standardwert 340
    [InlineData("tileMinWidth", "5000", false)]    // kein Klemmen auf 1000
    [InlineData("tileMinWidth", "239", false)]
    [InlineData("tileMinWidth", "1001", false)]
    [InlineData("tileMinWidth", "400.5", false)]
    [InlineData("tileMinWidth", "\"400\"", false)]
    [InlineData("tileMinHeight", "120", true)]
    [InlineData("tileMinHeight", "800", true)]
    [InlineData("tileMinHeight", "50", false)]     // Standardwert 200
    [InlineData("tileMinHeight", "119", false)]
    [InlineData("tileMinHeight", "801", false)]
    [InlineData("tileMinHeight", "null", false)]
    public void Kachelgröße_des_Agentenfensters_außerhalb_der_Grenzen_gilt_der_Standardwert(string key, string value, bool valid)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, "{\"agentWindow\":{\"" + key + "\":" + value + "}}");
        var width = key == "tileMinWidth";
        var read = width ? r.Config.AgentWindowTileMinWidth : r.Config.AgentWindowTileMinHeight;
        if (valid)
        {
            Assert.Equal(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture), read);
            Assert.Empty(r.Warnings);
        }
        else
        {
            Assert.Equal(width ? 340 : 200, read);
            Assert.Equal(CockpitConfig.Default, r.Config);
            var warning = Assert.Single(r.Warnings);
            Assert.Contains($"„agentWindow.{key}“", warning);
            Assert.EndsWith($"es gilt der Standardwert {(width ? 340 : 200)}.", warning);
        }
    }

    [Fact]
    public void Kachelgröße_des_Agentenfensters_hat_Standardwerte_und_wird_gelesen()
    {
        Assert.Equal((340, 200), (CockpitConfig.Default.AgentWindowTileMinWidth, CockpitConfig.Default.AgentWindowTileMinHeight));
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"agentWindow":{"tileMinWidth":500,"tileMinHeight":300}}""");
        Assert.Equal(CockpitConfig.Default with { AgentWindowTileMinWidth = 500, AgentWindowTileMinHeight = 300 }, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Theory]
    [InlineData("\"statusline-setup\"")]
    [InlineData("[1]")]
    [InlineData("[null]")]
    [InlineData("[\"\\ud800\"]")]
    [InlineData("[\"  \"]")]
    [InlineData("{}")]
    public void skipAgentTypes_nur_als_Liste_nicht_leerer_Texte(string value)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, $$"""{"skipAgentTypes":{{value}}}""");
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Equal(["statusline-setup"], r.Config.SkipAgentTypes);
        var warning = Assert.Single(r.Warnings);
        Assert.Contains("„skipAgentTypes“", warning);
        // Standardwert als kompaktes JSON, sonst Wortlaut wie bei den übrigen Schlüsseln.
        Assert.EndsWith("(erlaubt: Liste nicht leerer Texte); es gilt der Standardwert [\"statusline-setup\"].", warning);
    }

    [Fact]
    public void Abschnitt_kein_Objekt()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"sidebar":5,"notifications":[]}""");
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Equal(2, r.Warnings.Count);
        Assert.Single(r.Warnings, w => w.Contains("„sidebar“"));
        Assert.Single(r.Warnings, w => w.Contains("„notifications“"));
    }

    [Fact]
    public void Gleiche_Liste_gilt_als_gleiche_Konfiguration()
    {
        // MainWindow.OnConfigChanged vergleicht result.Config == _config; mit einer gewöhnlichen Liste wäre jede geladene
        // Konfiguration ungleich, und config ginge bei jedem Speichern neu an die Seite.
        var a = CockpitConfig.Default with { SkipAgentTypes = ["a", "b"] };
        var b = CockpitConfig.Default with { SkipAgentTypes = new List<string> { "a", "b" } };
        Assert.True(a == b);
        Assert.True(b == a);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a != (CockpitConfig.Default with { SkipAgentTypes = ["b", "a"] }));

        using var dir = new TempDir();
        var path = WriteConfig(dir, """{"skipAgentTypes":["a","statusline-setup"]}""");
        Assert.True(ConfigStore.Load(path).Config == ConfigStore.Load(path).Config);

        // Der Standardwert ist selbst eine Wertliste; sonst wäre der Vergleich mit Default nicht symmetrisch.
        foreach (var json in new[] { """{"fontSize":14}""", """{"skipAgentTypes":["statusline-setup"]}""" })
        {
            var loaded = LoadJson(dir, json).Config;
            Assert.True(loaded == CockpitConfig.Default);
            Assert.True(CockpitConfig.Default == loaded);
            Assert.Equal(CockpitConfig.Default.GetHashCode(), loaded.GetHashCode());
        }
    }

    [Fact]
    public void Liste_lässt_sich_von_außen_nicht_ändern()
    {
        var source = new List<string> { "a" };
        var c = CockpitConfig.Default with { SkipAgentTypes = source };
        source.Add("b");
        Assert.Equal(["a"], c.SkipAgentTypes);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)c.SkipAgentTypes).Add("c"));
    }

    // --- Editor, Workfiles, git ---

    [Fact]
    public void Schlüssel_der_Stufe_2b_haben_Standardwerte()
    {
        var d = CockpitConfig.Default;
        Assert.Equal("auto", d.EditorPreset);
        Assert.Null(d.EditorPath);
        Assert.Null(d.EditorArgs);
        Assert.False(d.EditorAllowScriptLauncher);
        Assert.Equal("off", d.EditorOpenOnEdit);
        Assert.True(d.WorkfilesTrackReads);
        Assert.True(d.GitEnabled);
        Assert.Null(d.GitPath);
    }

    [Fact]
    public void Schlüssel_der_Stufe_2b_werden_gelesen()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """
            {"editor":{"preset":"custom","path":"C:\\Tools\\ed.exe","args":["--goto","{file}:{line}:{column}"],"allowScriptLauncher":true,"openOnEdit":"main"},
             "workfiles":{"trackReads":false},"git":{"enabled":false,"path":"D:\\git\\bin\\git.exe"}}
            """);
        Assert.Equal(CockpitConfig.Default with
        {
            EditorPreset = "custom",
            EditorPath = @"C:\Tools\ed.exe",
            EditorArgs = ["--goto", "{file}:{line}:{column}"],
            EditorAllowScriptLauncher = true,
            EditorOpenOnEdit = "main",
            WorkfilesTrackReads = false,
            GitEnabled = false,
            GitPath = @"D:\git\bin\git.exe",
        }, r.Config);
        Assert.Empty(r.Warnings);

        Assert.Equal("all", LoadJson(dir, """{"editor":{"openOnEdit":"all"}}""").Config.EditorOpenOnEdit);

        // null und leerer Text gelten wie „fehlt“, ohne Warnung.
        var nulls = LoadJson(dir, """{"editor":{"path":null,"args":null},"git":{"path":"  "}}""");
        Assert.Equal(CockpitConfig.Default, nulls.Config);
        Assert.Empty(nulls.Warnings);
    }

    [Fact]
    public void Ungültige_Werte_der_Stufe_2b_fallen_einzeln_zurück()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """
            {"editor":{"preset":"VSCode","path":5,"args":[],"allowScriptLauncher":"ja","openOnEdit":"immer"},
             "workfiles":{"trackReads":1},"git":{"enabled":null,"path":[]}}
            """);
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Equal(8, r.Warnings.Count);
        foreach (var key in new[] { "editor.preset", "editor.path", "editor.args", "editor.allowScriptLauncher", "editor.openOnEdit",
                                    "workfiles.trackReads", "git.enabled", "git.path" })
            Assert.Single(r.Warnings, w => w.Contains($"„{key}“"));

        var args = LoadJson(dir, """{"editor":{"args":["{file}",""]}}""");
        Assert.Equal(CockpitConfig.Default, args.Config);
        Assert.Contains("„editor.args“", Assert.Single(args.Warnings));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[\"{file}\",\"\"]")]
    [InlineData("[\"  \"]")]
    [InlineData("[1]")]
    [InlineData("[null]")]
    [InlineData("[\"\\ud800\"]")]
    [InlineData("\"{file}\"")]
    [InlineData("{}")]
    [InlineData("false")]
    public void editor_args_nur_null_oder_Liste_nicht_leerer_Texte(string value)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, "{\"editor\":{\"args\":" + value + "}}");
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Null(r.Config.EditorArgs);
        var warning = Assert.Single(r.Warnings);
        Assert.Contains("„editor.args“", warning);
        Assert.EndsWith("(erlaubt: null oder Liste mit mindestens einem nicht leeren Text); es gilt der Standardwert null.", warning);
    }

    [Fact]
    public void editor_args_wird_nach_Inhalt_verglichen()
    {
        using var dir = new TempDir();
        var path = WriteConfig(dir, """{"editor":{"preset":"custom","args":["{file}","-n{line}"]}}""");
        Assert.True(ConfigStore.Load(path).Config == ConfigStore.Load(path).Config);

        var a = CockpitConfig.Default with { EditorArgs = new List<string> { "{file}" } };
        var b = CockpitConfig.Default with { EditorArgs = ["{file}"] };
        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a != CockpitConfig.Default);
        Assert.True((CockpitConfig.Default with { EditorArgs = null }) == CockpitConfig.Default);

        // Eine Kopie: Ändert der Aufrufer seine Liste danach, bleibt die Konfiguration gleich.
        var source = new List<string> { "{file}" };
        var c = CockpitConfig.Default with { EditorArgs = source };
        source.Add("x");
        Assert.Equal(["{file}"], c.EditorArgs!);
    }

    // ---- monitor.*, notifications.error|workflow|windows, taskbar.*,
    //      terminal.programStatus

    [Fact]
    public void Monitor_und_neue_Schalter_haben_die_Standards()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, "{}");
        Assert.Empty(r.Warnings);
        var c = r.Config;
        Assert.Equal(CockpitConfig.Default, c);
        Assert.Equal(5, c.MonitorThresholdAgents);
        Assert.True(c.MonitorOpenOnWorkflow);
        Assert.Equal("beside", c.MonitorSingleScreen);
        Assert.Equal("auto", c.MonitorScreen);
        Assert.Equal(60, c.MonitorIdleCloseSeconds);
        Assert.True(c.NotificationsError);
        Assert.True(c.NotificationsWorkflow);
        Assert.True(c.NotificationsWindows);
        Assert.True(c.TaskbarBadge);
        Assert.True(c.TaskbarProgress);
        Assert.True(c.TerminalProgramStatus);
    }

    [Fact]
    public void Schlüssel_der_Stufe_3b_werden_gelesen()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """
            {
              "monitor": { "thresholdAgents": 0, "openOnWorkflow": false, "singleScreen": "never", "screen": "primary",
                           "idleCloseSeconds": 5 },
              "notifications": { "error": false, "workflow": false, "windows": false },
              "taskbar": { "badge": false, "progress": false },
              "terminal": { "programStatus": false }
            }
            """);
        Assert.Empty(r.Warnings);
        Assert.Equal(CockpitConfig.Default with
        {
            MonitorThresholdAgents = 0, MonitorOpenOnWorkflow = false, MonitorSingleScreen = "never", MonitorScreen = "primary",
            MonitorIdleCloseSeconds = 5, NotificationsError = false, NotificationsWorkflow = false, NotificationsWindows = false,
            TaskbarBadge = false, TaskbarProgress = false, TerminalProgramStatus = false,
        }, r.Config);

        var other = LoadJson(dir, """{"monitor":{"thresholdAgents":100,"singleScreen":"background","screen":3,"idleCloseSeconds":3600}}""");
        Assert.Empty(other.Warnings);
        Assert.Equal(CockpitConfig.Default with
        {
            MonitorThresholdAgents = 100, MonitorSingleScreen = "background", MonitorScreen = "3", MonitorIdleCloseSeconds = 3600,
        }, other.Config);
    }

    [Fact]
    public void Ungültige_Werte_der_Stufe_3b_fallen_einzeln_zurück()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """
            {"monitor":{"thresholdAgents":-1,"openOnWorkflow":"ja","singleScreen":"Beside","screen":"links","idleCloseSeconds":"60"},
             "notifications":{"error":0,"workflow":null,"windows":"false"},
             "taskbar":{"badge":1,"progress":[]},"terminal":{"programStatus":"aus"}}
            """);
        Assert.Equal(CockpitConfig.Default, r.Config);
        string[] keys = ["monitor.thresholdAgents", "monitor.openOnWorkflow", "monitor.singleScreen", "monitor.screen",
                         "monitor.idleCloseSeconds", "notifications.error", "notifications.workflow", "notifications.windows",
                         "taskbar.badge", "taskbar.progress", "terminal.programStatus"];
        Assert.Equal(keys.Length, r.Warnings.Count);
        foreach (var key in keys)
            Assert.Single(r.Warnings, w => w.Contains($"„{key}“"));

        // Ein Abschnitt, der kein Objekt ist: eine Warnung je Abschnitt, Standardwerte für alle seine Schlüssel.
        var sections = LoadJson(dir, """{"monitor":5,"taskbar":[],"terminal":"x"}""");
        Assert.Equal(CockpitConfig.Default, sections.Config);
        Assert.Equal(3, sections.Warnings.Count);
    }

    [Fact]
    public void Schwelle_auto_gilt_als_5_ohne_Warnung()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"monitor":{"thresholdAgents":"auto"}}""");
        Assert.Equal(5, r.Config.MonitorThresholdAgents);
        Assert.Equal(CockpitConfig.Default, r.Config);
        Assert.Empty(r.Warnings);
    }

    [Theory]
    [InlineData("101")]
    [InlineData("-1")]
    [InlineData("2.5")]
    [InlineData("\"5\"")]
    [InlineData("\"Auto\"")]   // nur genau „auto“, wie jeder Text der Datei
    [InlineData("\"nie\"")]
    [InlineData("null")]
    [InlineData("true")]
    public void Schwelle_außerhalb_gilt_als_Standard_mit_Warnung(string value)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, "{\"monitor\":{\"thresholdAgents\":" + value + "}}");
        Assert.Equal(5, r.Config.MonitorThresholdAgents);
        Assert.Equal(CockpitConfig.Default, r.Config);
        var warning = Assert.Single(r.Warnings);
        Assert.Contains("„monitor.thresholdAgents“", warning);
        // Das entfallene „auto“ nennt die Warnung nicht als erlaubt.
        Assert.EndsWith("(erlaubt: ganze Zahl von 0 bis 100); es gilt der Standardwert 5.", warning);
    }

    [Fact]
    public void SingleScreen_alte_Werte_gelten_als_beside()
    {
        using var dir = new TempDir();
        foreach (var old in new[] { "window", "sidebar" })
        {
            var r = LoadJson(dir, "{\"monitor\":{\"singleScreen\":\"" + old + "\"}}");
            Assert.Equal("beside", r.Config.MonitorSingleScreen);
            Assert.Empty(r.Warnings);
        }
        foreach (var bad in new[] { "\"x\"", "\"Window\"", "\"Beside\"", "\"\"", "1", "null" })
        {
            var r = LoadJson(dir, "{\"monitor\":{\"singleScreen\":" + bad + "}}");
            Assert.Equal("beside", r.Config.MonitorSingleScreen);
            var warning = Assert.Single(r.Warnings);
            Assert.Contains("„monitor.singleScreen“", warning);
            // Die alten Werte nennt die Warnung nicht als erlaubt.
            Assert.EndsWith("(erlaubt: „beside“, „background“ oder „never“); es gilt der Standardwert „beside“.", warning);
        }
    }

    [Fact]
    public void Screen_nimmt_auto_primary_und_Zahlen()
    {
        using var dir = new TempDir();
        (string Json, string Expected)[] valid =
            [("\"auto\"", "auto"), ("\"primary\"", "primary"), ("2", "2"), ("\"2\"", "2"), ("1", "1"), ("16", "16"), ("\"16\"", "16")];
        foreach (var (json, expected) in valid)
        {
            var r = LoadJson(dir, "{\"monitor\":{\"screen\":" + json + "}}");
            Assert.Equal(expected, r.Config.MonitorScreen);
            Assert.Empty(r.Warnings);
        }
        // Nummern nur als ganze Zahl 1–16 bzw. als Text aus ASCII-Ziffern ohne Vorzeichen, Leerraum und führende Null.
        foreach (var bad in new[] { "0", "\"links\"", "17", "\"17\"", "\"0\"", "\"02\"", "\"+2\"", "\"-1\"", "-1", "2.5", "\"2 \"",
                                    "\" 2\"", "\"Primary\"", "\"\"", "\"١\"", "null", "true", "[2]" })
        {
            var r = LoadJson(dir, "{\"monitor\":{\"screen\":" + bad + "}}");
            Assert.Equal("auto", r.Config.MonitorScreen);
            var warning = Assert.Single(r.Warnings);
            Assert.Contains("„monitor.screen“", warning);
            Assert.EndsWith("(erlaubt: „auto“, „primary“ oder ganze Zahl von 1 bis 16); es gilt der Standardwert „auto“.", warning);
        }
    }

    [Theory]
    [InlineData("5", true)]
    [InlineData("3600", true)]
    [InlineData("4", false)]
    [InlineData("0", false)]       // 0 hieße „sofort“; nie schließen heißt: Fenster von Hand öffnen
    [InlineData("3601", false)]
    [InlineData("\"60\"", false)]
    public void IdleClose_Grenzen(string value, bool valid)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, "{\"monitor\":{\"idleCloseSeconds\":" + value + "}}");
        if (valid)
        {
            Assert.Equal(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture), r.Config.MonitorIdleCloseSeconds);
            Assert.Empty(r.Warnings);
        }
        else
        {
            Assert.Equal(60, r.Config.MonitorIdleCloseSeconds);
            var warning = Assert.Single(r.Warnings);
            Assert.Contains("„monitor.idleCloseSeconds“", warning);
            Assert.EndsWith("(erlaubt: ganze Zahl von 5 bis 3600); es gilt der Standardwert 60.", warning);
        }
    }

    [Fact]
    public void ProgramStatus_steht_in_der_TerminalView()
    {
        // Über die Host-Nachricht: ToTerminalView liefert einen anonymen Typ.
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"terminal":{"programStatus":false}}""");
        Assert.Empty(r.Warnings);
        Assert.False(r.Config.TerminalProgramStatus);
        using var off = JsonDocument.Parse(HostMessages.Config(r.Config));
        Assert.False(off.RootElement.GetProperty("terminal").GetProperty("programStatus").GetBoolean());
        using var on = JsonDocument.Parse(HostMessages.Config(CockpitConfig.Default));
        Assert.True(on.RootElement.GetProperty("terminal").GetProperty("programStatus").GetBoolean());
    }

    [Fact]
    public void Config_Nachricht_mit_Seitenleiste_und_Agenten()
    {
        Assert.Equal(
            """{"type":"config","terminal":{"fontFamily":"Cascadia Mono, Cascadia Code, Consolas, monospace","fontSize":14,"scrollback":10000,"renderer":"webgl","unicode11":true,"theme":"system","programStatus":true,"colorScheme":"werkbank","focusView":false,"focusViewHint":true,"fileAction":"editor"},"sidebar":{"autoOpen":true,"autoCloseSeconds":60,"width":380,"artifactsInApp":true,"tasksMcp":false,"statsMcp":false,"artifactsProjectSort":"recent","artifactsProjectOpen":false},"agents":{"collapseDoneSeconds":30,"markdown":true},"agentWindow":{"tileMinWidth":340,"tileMinHeight":200},"voice":{"buttonMode":"hold"},"central":{"listMode":"project","period":"30d","onlyActive":false,"agentsPoll":60,"artifactsSort":"recent"},"guide":{"enabled":true}}""",
            HostMessages.Config(CockpitConfig.Default));
    }

    [Fact]   // Anzeige claude.ai im Cockpit, Standard aus
    public void artifacts_inApp_Standard_an()
    {
        Assert.True(CockpitConfig.Default.ArtifactsInApp);
        using var dir = new TempDir();
        var missing = LoadJson(dir, "{}");
        Assert.True(missing.Config.ArtifactsInApp);
        Assert.Empty(missing.Warnings);
        var on = LoadJson(dir, """{"artifacts":{"inApp":true}}""");
        Assert.True(on.Config.ArtifactsInApp);
        Assert.Empty(on.Warnings);
        var off = LoadJson(dir, """{"artifacts":{"inApp":false}}""");
        Assert.False(off.Config.ArtifactsInApp);
        Assert.Empty(off.Warnings);
        foreach (var bad in new[] { "\"ja\"", "\"true\"", "1", "null" })
        {
            var r = LoadJson(dir, $$$"""{"artifacts":{"inApp":{{{bad}}}}}""");
            Assert.True(r.Config.ArtifactsInApp);
            Assert.Single(r.Warnings, w => w.Contains("„artifacts.inApp“", StringComparison.Ordinal));
        }
        // Die Seite liest den Schalter aus config.sidebar.
        var view = JsonSerializer.Serialize((CockpitConfig.Default with { ArtifactsInApp = true }).ToSidebarView());
        Assert.Equal("""{"autoOpen":true,"autoCloseSeconds":60,"width":380,"artifactsInApp":true,"tasksMcp":false,"statsMcp":false,"artifactsProjectSort":"recent","artifactsProjectOpen":false}""", view);
        using var message = JsonDocument.Parse(HostMessages.Config(on.Config));
        Assert.True(message.RootElement.GetProperty("sidebar").GetProperty("artifactsInApp").GetBoolean());
    }

    [Fact]
    public void Archiv_Standardwerte()
    {
        var c = CockpitConfig.Default;
        Assert.True(c.ArchiveEnabled);
        Assert.Null(c.ArchiveFolder);
        Assert.Empty(c.ArchiveProjects);
        Assert.Equal(5, c.ArchiveSyncMinutes);
    }

    [Fact]
    public void Archiv_projects_wird_gelesen()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"archive":{"enabled":false,"folder":"F:/A","syncMinutes":1440,"projects":[{"path":"F:/P","folder":"F:/A"}]}}""");
        Assert.True(r.Warnings.Count == 0, string.Join(" | ", r.Warnings));
        Assert.False(r.Config.ArchiveEnabled);
        Assert.Equal(@"F:/A", r.Config.ArchiveFolder);
        Assert.Equal(1440, r.Config.ArchiveSyncMinutes);
        Assert.Equal([new ArchiveProject(@"F:/P", @"F:/A")], r.Config.ArchiveProjects);
        var again = LoadJson(dir, """{"archive":{"enabled":false,"folder":"F:/A","syncMinutes":1440,"projects":[{"path":"F:/P","folder":"F:/A"}]}}""");
        Assert.Equal(r.Config, again.Config);
    }

    [Theory]
    [InlineData("""[{"path":"F:/P","folder":"F:/A"},{"path":"","folder":"F:/A"}]""")]
    [InlineData("""[{"path":"F:/P"}]""")]
    [InlineData("""[{"path":"F:/P","folder":"F:/A"},5]""")]
    [InlineData("""{"path":"F:/P","folder":"F:/A"}""")]
    public void Archiv_projects_mit_ungueltigem_Eintrag_faellt_ganz_zurueck(string value)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, $$$"""{"archive":{"projects":{{{value}}}}}""");
        Assert.Empty(r.Config.ArchiveProjects);
        Assert.Single(r.Warnings, w => w.Contains("archive.projects"));
    }

    // frühere Ablageorte als Liste von Texten.
    [Fact]
    public void Archiv_formerFolders_wird_gelesen()
    {
        using var dir = new TempDir();
        Assert.Empty(CockpitConfig.Default.ArchiveFormerFolders);
        var r = LoadJson(dir, """{"archive":{"formerFolders":["D:/Alt","E:/Noch älter"]}}""");
        Assert.True(r.Warnings.Count == 0, string.Join(" | ", r.Warnings));
        Assert.Equal([@"D:/Alt", @"E:/Noch älter"], r.Config.ArchiveFormerFolders);
        Assert.Equal(r.Config, LoadJson(dir, """{"archive":{"formerFolders":["D:/Alt","E:/Noch älter"]}}""").Config);

        var bad = LoadJson(dir, """{"archive":{"formerFolders":["D:/Alt",""]}}""");
        Assert.Empty(bad.Config.ArchiveFormerFolders);
        Assert.Single(bad.Warnings, w => w.Contains("archive.formerFolders"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1441)]
    public void Archiv_syncMinutes_ausserhalb_der_Grenzen_faellt_zurueck(int v)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, $$$"""{"archive":{"syncMinutes":{{{v}}}}}""");
        Assert.Equal(5, r.Config.ArchiveSyncMinutes);
        Assert.Single(r.Warnings, w => w.Contains("archive.syncMinutes"));
    }

    [Fact]   // Ausführer an, 50 Läufe je Aufgabe
    public void tasks_Schluessel_Standard_und_Grenzen()
    {
        var d = CockpitConfig.Default;
        Assert.True(d.TasksEnabled);
        Assert.Equal(50, d.TasksKeepRuns);
        Assert.Equal(1, CockpitConfig.MinTasksKeepRuns);
        Assert.Equal(1000, CockpitConfig.MaxTasksKeepRuns);

        using var dir = new TempDir();
        var missing = LoadJson(dir, "{}");
        Assert.Empty(missing.Warnings);
        Assert.True(missing.Config.TasksEnabled);
        Assert.Equal(50, missing.Config.TasksKeepRuns);

        var set = LoadJson(dir, """{"tasks":{"enabled":false,"keepRuns":1}}""");
        Assert.True(set.Warnings.Count == 0, string.Join(" | ", set.Warnings));
        Assert.False(set.Config.TasksEnabled);
        Assert.Equal(1, set.Config.TasksKeepRuns);
        Assert.Equal(1000, LoadJson(dir, """{"tasks":{"keepRuns":1000}}""").Config.TasksKeepRuns);

        // Außerhalb der Grenzen oder falscher Typ: Standardwert und eine Warnung, die den Schlüssel nennt (kein Klemmen).
        foreach (var bad in new[] { "0", "1001", "-1", "50.5", "\"50\"", "null" })
        {
            var r = LoadJson(dir, $$$"""{"tasks":{"keepRuns":{{{bad}}}}}""");
            Assert.Equal(50, r.Config.TasksKeepRuns);
            Assert.Single(r.Warnings, w => w.Contains("„tasks.keepRuns“", StringComparison.Ordinal));
        }
        foreach (var bad in new[] { "\"false\"", "0", "null" })
        {
            var r = LoadJson(dir, $$$"""{"tasks":{"enabled":{{{bad}}}}}""");
            Assert.True(r.Config.TasksEnabled);
            Assert.Single(r.Warnings, w => w.Contains("„tasks.enabled“", StringComparison.Ordinal));
        }

        // Gleichheit nach Wert (MainWindow vergleicht geladene Konfigurationen); die Seite bekommt die Schlüssel nicht.
        Assert.Equal(set.Config, LoadJson(dir, """{"tasks":{"enabled":false,"keepRuns":1}}""").Config);
        var page = HostMessages.Config(set.Config);
        Assert.DoesNotContain("\"tasks\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("\"enabled\":false", page, StringComparison.Ordinal);   // guide.enabled (Erste Anleitung) trägt „enabled“: true
        Assert.DoesNotContain("keepRuns", page, StringComparison.Ordinal);
    }

    [Fact]   // Toasts der Läufe an
    public void notifications_tasks_Standard_an()
    {
        Assert.True(CockpitConfig.Default.NotificationsTasks);

        using var dir = new TempDir();
        var missing = LoadJson(dir, """{"notifications":{"windows":false}}""");
        Assert.Empty(missing.Warnings);
        Assert.True(missing.Config.NotificationsTasks);

        var off = LoadJson(dir, """{"notifications":{"tasks":false}}""");
        Assert.Empty(off.Warnings);
        Assert.False(off.Config.NotificationsTasks);
        Assert.NotEqual(CockpitConfig.Default, off.Config);

        foreach (var bad in new[] { "\"false\"", "0", "null" })
        {
            var r = LoadJson(dir, $$$"""{"notifications":{"tasks":{{{bad}}}}}""");
            Assert.True(r.Config.NotificationsTasks);
            Assert.Single(r.Warnings, w => w.Contains("„notifications.tasks“", StringComparison.Ordinal));
        }
        Assert.DoesNotContain("\"tasks\"", HostMessages.Config(off.Config), StringComparison.Ordinal);   // nicht an die Seite
        Assert.DoesNotContain("notifications", HostMessages.Config(off.Config), StringComparison.Ordinal);
    }

    [Fact]   // Aufgaben für Claude, Standard aus, an die Seite als sidebar.tasksMcp
    public void tasks_mcp_Standard_aus_und_in_sidebar()
    {
        Assert.False(CockpitConfig.Default.TasksMcp);

        using var dir = new TempDir();
        var missing = LoadJson(dir, """{"tasks":{"enabled":false}}""");
        Assert.Empty(missing.Warnings);
        Assert.False(missing.Config.TasksMcp);

        var on = LoadJson(dir, """{"tasks":{"mcp":true}}""");
        Assert.Empty(on.Warnings);
        Assert.True(on.Config.TasksMcp);
        Assert.True(on.Config.TasksEnabled);   // unabhängig von tasks.enabled
        Assert.NotEqual(CockpitConfig.Default, on.Config);   // MainWindow vergleicht geladene Konfigurationen nach Wert

        var off = LoadJson(dir, """{"tasks":{"mcp":false}}""");
        Assert.Empty(off.Warnings);
        Assert.False(off.Config.TasksMcp);

        foreach (var bad in new[] { "\"true\"", "1", "null", "{}" })
        {
            var r = LoadJson(dir, $$$"""{"tasks":{"mcp":{{{bad}}}}}""");
            Assert.False(r.Config.TasksMcp);
            Assert.Single(r.Warnings, w => w.Contains("„tasks.mcp“", StringComparison.Ordinal));
        }

        // Die Seite liest den Schalter aus config.sidebar, am Ende hinter artifactsInApp.
        var view = JsonSerializer.Serialize((CockpitConfig.Default with { TasksMcp = true }).ToSidebarView());
        Assert.Equal("""{"autoOpen":true,"autoCloseSeconds":60,"width":380,"artifactsInApp":true,"tasksMcp":true,"statsMcp":false,"artifactsProjectSort":"recent","artifactsProjectOpen":false}""", view);   // dahinter die Gruppe „Ganzes Projekt“
        using var message = JsonDocument.Parse(HostMessages.Config(on.Config));
        Assert.True(message.RootElement.GetProperty("sidebar").GetProperty("tasksMcp").GetBoolean());
        using var standard = JsonDocument.Parse(HostMessages.Config(CockpitConfig.Default));
        Assert.False(standard.RootElement.GetProperty("sidebar").GetProperty("tasksMcp").GetBoolean());
    }

    [Fact]   // stats.mcp Standard aus, alte Datei ohne Schlüssel → aus, in sidebar.statsMcp
    public void stats_mcp_Standard_aus_und_in_sidebar()
    {
        Assert.False(CockpitConfig.Default.StatsMcp);

        using var dir = new TempDir();
        var missing = LoadJson(dir, """{"tasks":{"mcp":true}}""");
        Assert.Empty(missing.Warnings);
        Assert.False(missing.Config.StatsMcp);
        Assert.True(missing.Config.TasksMcp);   // unabhängig von tasks.mcp

        var on = LoadJson(dir, """{"stats":{"mcp":true}}""");
        Assert.Empty(on.Warnings);
        Assert.True(on.Config.StatsMcp);
        Assert.False(on.Config.TasksMcp);
        Assert.NotEqual(CockpitConfig.Default, on.Config);

        var off = LoadJson(dir, """{"stats":{"mcp":false}}""");
        Assert.Empty(off.Warnings);
        Assert.False(off.Config.StatsMcp);

        foreach (var bad in new[] { "\"true\"", "1", "null", "{}" })
        {
            var r = LoadJson(dir, $$$"""{"stats":{"mcp":{{{bad}}}}}""");
            Assert.False(r.Config.StatsMcp);
            Assert.Single(r.Warnings, w => w.Contains("„stats.mcp“", StringComparison.Ordinal));
        }

        using var message = JsonDocument.Parse(HostMessages.Config(on.Config));
        Assert.True(message.RootElement.GetProperty("sidebar").GetProperty("statsMcp").GetBoolean());
        using var standard = JsonDocument.Parse(HostMessages.Config(CockpitConfig.Default));
        Assert.False(standard.RootElement.GetProperty("sidebar").GetProperty("statsMcp").GetBoolean());
    }

    [Fact]   // Schreiben setzt nur stats.mcp, hin und zurück, die übrigen Schlüssel bleiben
    public void stats_mcp_Schreiben_hin_und_zurueck_erhaelt_die_uebrigen_Schluessel()
    {
        using var dir = new TempDir();
        var path = WriteConfig(dir, """{ "fontSize": 16, "tasks": { "mcp": true }, "stats": { "other": 1 } }""");
        Assert.Null(ConfigStore.SaveJsonValues(path, [new("stats.mcp", System.Text.Json.Nodes.JsonValue.Create(true))]));
        var r = ConfigStore.Load(path);
        Assert.True(r.Config.StatsMcp);
        Assert.True(r.Config.TasksMcp);
        Assert.Equal(16, r.Config.FontSize);
        Assert.Contains("\"other\"", File.ReadAllText(path), StringComparison.Ordinal);

        Assert.Null(ConfigStore.SaveJsonValues(path, [new("stats.mcp", System.Text.Json.Nodes.JsonValue.Create(false))]));
        Assert.False(ConfigStore.Load(path).Config.StatsMcp);

        var fresh = WriteConfig(dir, """{ "fontSize": 18 }""");   // alte Datei ohne Objekt „stats“
        Assert.Null(ConfigStore.SaveJsonValues(fresh, [new("stats.mcp", System.Text.Json.Nodes.JsonValue.Create(true))]));
        var r2 = ConfigStore.Load(fresh);
        Assert.True(r2.Config.StatsMcp);
        Assert.Equal(18, r2.Config.FontSize);
    }

    [Fact]   // voice.buttonMode „hold“ (Standard) oder „toggle“, jeder andere Wert → „hold“
    public void voice_buttonMode_Standard_hold_und_in_der_config_Nachricht()
    {
        Assert.Equal("hold", CockpitConfig.Default.VoiceButtonMode);

        using var dir = new TempDir();
        Assert.Equal("hold", LoadJson(dir, """{"voice":{}}""").Config.VoiceButtonMode);
        Assert.Equal("hold", LoadJson(dir, """{"fontSize":16}""").Config.VoiceButtonMode);
        var hold = LoadJson(dir, """{"voice":{"buttonMode":"hold"}}""");
        Assert.Empty(hold.Warnings);
        Assert.Equal("hold", hold.Config.VoiceButtonMode);

        var toggle = LoadJson(dir, """{"voice":{"buttonMode":"toggle"}}""");
        Assert.Empty(toggle.Warnings);
        Assert.Equal("toggle", toggle.Config.VoiceButtonMode);
        Assert.NotEqual(CockpitConfig.Default, toggle.Config);   // MainWindow vergleicht geladene Konfigurationen nach Wert

        foreach (var bad in new[] { "\"x\"", "\"Toggle\"", "1", "null", "true", "{}" })
        {
            var r = LoadJson(dir, $$$"""{"voice":{"buttonMode":{{{bad}}}}}""");
            Assert.Equal("hold", r.Config.VoiceButtonMode);
        }

        using var message = JsonDocument.Parse(HostMessages.Config(toggle.Config));
        Assert.Equal("toggle", message.RootElement.GetProperty("voice").GetProperty("buttonMode").GetString());
        using var standard = JsonDocument.Parse(HostMessages.Config(CockpitConfig.Default));
        Assert.Equal("hold", standard.RootElement.GetProperty("voice").GetProperty("buttonMode").GetString());
    }

    [Fact]   // Schreiben setzt nur voice.buttonMode, die übrigen Schlüssel bleiben
    public void voice_buttonMode_Schreiben_erhaelt_die_uebrigen_Schluessel()
    {
        using var dir = new TempDir();
        var path = WriteConfig(dir, """{ "fontSize": 16, "tasks": { "mcp": true }, "voice": { "other": 1 } }""");
        Assert.Null(ConfigStore.SaveValues(path, [new("voice.buttonMode", "toggle")]));
        var r = ConfigStore.Load(path);
        Assert.Equal("toggle", r.Config.VoiceButtonMode);
        Assert.Equal(16, r.Config.FontSize);
        Assert.True(r.Config.TasksMcp);
        Assert.Contains("\"other\"", File.ReadAllText(path), StringComparison.Ordinal);

        var fresh = WriteConfig(dir, """{ "fontSize": 18 }""");   // ohne Objekt „voice“
        Assert.Null(ConfigStore.SaveValues(fresh, [new("voice.buttonMode", "hold")]));
        var r2 = ConfigStore.Load(fresh);
        Assert.Equal("hold", r2.Config.VoiceButtonMode);
        Assert.Equal(18, r2.Config.FontSize);
        Assert.Contains("\"voice\"", File.ReadAllText(fresh), StringComparison.Ordinal);
    }

    // ---- terminal.colorScheme, terminal.focusView, terminal.focusViewHint

    [Fact]
    public void Terminal_Aussehen_hat_die_Standards_und_wird_gelesen()
    {
        using var dir = new TempDir();
        var d = LoadJson(dir, "{}");
        Assert.Empty(d.Warnings);
        Assert.Equal(("werkbank", false, true), (d.Config.TerminalColorScheme, d.Config.TerminalFocusView, d.Config.TerminalFocusViewHint));

        var r = LoadJson(dir, """{"terminal":{"colorScheme":"windows","focusView":true,"focusViewHint":false}}""");
        Assert.Empty(r.Warnings);
        Assert.Equal(CockpitConfig.Default with { TerminalColorScheme = "windows", TerminalFocusView = true, TerminalFocusViewHint = false }, r.Config);
    }

    [Fact]
    public void Ungültiges_Terminal_Aussehen_fällt_einzeln_zurück()
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, """{"terminal":{"colorScheme":"xyz","focusView":"ja","focusViewHint":1}}""");
        Assert.Equal(CockpitConfig.Default, r.Config);
        foreach (var key in new[] { "terminal.colorScheme", "terminal.focusView", "terminal.focusViewHint" })
            Assert.Single(r.Warnings, w => w.Contains($"„{key}“"));
        Assert.Equal(3, r.Warnings.Count);
    }

    [Fact]
    public void ToTerminalView_endet_mit_colorScheme_focusView_focusViewHint_und_fileAction()
    {
        var cfg = CockpitConfig.Default with
        {
            TerminalColorScheme = "windows", TerminalFocusView = true, TerminalFocusViewHint = false, LinksFileAction = "explorer",
        };
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(cfg.ToTerminalView()));
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(["fontFamily", "fontSize", "scrollback", "renderer", "unicode11", "theme", "programStatus",
                      "colorScheme", "focusView", "focusViewHint", "fileAction"], names);
        Assert.Equal("windows", doc.RootElement.GetProperty("colorScheme").GetString());
        Assert.True(doc.RootElement.GetProperty("focusView").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("focusViewHint").GetBoolean());
        Assert.Equal("explorer", doc.RootElement.GetProperty("fileAction").GetString());

        // Das Schema steht in jedem config, das ein Fenster bekommt: auch in der Host-Nachricht.
        using var msg = JsonDocument.Parse(HostMessages.Config(cfg));
        Assert.Equal("windows", msg.RootElement.GetProperty("terminal").GetProperty("colorScheme").GetString());
    }

    [Fact]   // guide.enabled Standard an, alte Datei ohne Schlüssel → an, im Teil guide der Nachricht config
    public void guide_enabled_Standard_an_und_im_config_Teil()
    {
        Assert.True(CockpitConfig.Default.GuideEnabled);

        using var dir = new TempDir();
        var missing = LoadJson(dir, """{"stats":{"mcp":true}}""");
        Assert.Empty(missing.Warnings);
        Assert.True(missing.Config.GuideEnabled);

        var off = LoadJson(dir, """{"guide":{"enabled":false}}""");
        Assert.Empty(off.Warnings);
        Assert.False(off.Config.GuideEnabled);
        Assert.NotEqual(CockpitConfig.Default, off.Config);
        Assert.True(LoadJson(dir, """{"guide":{"enabled":true}}""").Config.GuideEnabled);

        foreach (var bad in new[] { "\"true\"", "1", "null", "{}" })
        {
            var r = LoadJson(dir, $$$"""{"guide":{"enabled":{{{bad}}}}}""");
            Assert.True(r.Config.GuideEnabled);
            Assert.Single(r.Warnings, w => w.Contains("„guide.enabled“", StringComparison.Ordinal));
        }

        using var message = JsonDocument.Parse(HostMessages.Config(off.Config));
        Assert.False(message.RootElement.GetProperty("guide").GetProperty("enabled").GetBoolean());
        using var standard = JsonDocument.Parse(HostMessages.Config(CockpitConfig.Default));
        Assert.True(standard.RootElement.GetProperty("guide").GetProperty("enabled").GetBoolean());
        Assert.Equal("""{"enabled":true}""", JsonSerializer.Serialize(CockpitConfig.Default.ToGuideView()));
    }

    [Fact]   // Schreiben setzt nur guide.enabled, hin und zurück, die übrigen Schlüssel bleiben
    public void guide_enabled_Schreiben_hin_und_zurueck_erhaelt_die_uebrigen_Schluessel()
    {
        using var dir = new TempDir();
        var path = WriteConfig(dir, """{ "fontSize": 16, "stats": { "mcp": true }, "guide": { "other": 1 } }""");
        Assert.Null(ConfigStore.SaveJsonValues(path, [new("guide.enabled", System.Text.Json.Nodes.JsonValue.Create(false))]));
        var r = ConfigStore.Load(path);
        Assert.False(r.Config.GuideEnabled);
        Assert.True(r.Config.StatsMcp);
        Assert.Equal(16, r.Config.FontSize);
        Assert.Contains("\"other\"", File.ReadAllText(path), StringComparison.Ordinal);

        Assert.Null(ConfigStore.SaveJsonValues(path, [new("guide.enabled", System.Text.Json.Nodes.JsonValue.Create(true))]));
        Assert.True(ConfigStore.Load(path).Config.GuideEnabled);

        var fresh = WriteConfig(dir, """{ "fontSize": 18 }""");   // alte Datei ohne Objekt „guide“
        Assert.Null(ConfigStore.SaveJsonValues(fresh, [new("guide.enabled", System.Text.Json.Nodes.JsonValue.Create(false))]));
        var r2 = ConfigStore.Load(fresh);
        Assert.False(r2.Config.GuideEnabled);
        Assert.Equal(18, r2.Config.FontSize);
    }

    [Theory]
    [InlineData("""{"language":"en"}""", "en")]
    [InlineData("""{"language":"de"}""", "de")]
    [InlineData("""{"language":"auto"}""", "auto")]
    [InlineData("""{"fontSize":16}""", "auto")]
    public void Config_language_Werte(string json, string expected)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, json);
        Assert.Equal(expected, r.Config.Language);
        Assert.Empty(r.Warnings);
    }

    [Theory]
    [InlineData("""{"language":"fr"}""")]
    [InlineData("""{"language":"EN"}""")]
    [InlineData("""{"language":true}""")]
    public void Config_language_unbekannt_wird_auto_mit_Warnung(string json)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, json);
        Assert.Equal("auto", r.Config.Language);
        Assert.Contains("„language“", Assert.Single(r.Warnings));
    }
}
