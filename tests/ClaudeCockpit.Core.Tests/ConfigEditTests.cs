// ConfigEditTests.cs – gezielte Textänderung von config.json (ConfigEdit.SetValues) und Speichern (ConfigStore.SaveValues)
// Stand: 2026-11-05
using System.Text;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class ConfigEditTests
{
    internal static string L(params string[] l) => string.Join("\n", l);

    internal static KeyValuePair<string, string?>[] V(params (string Key, string? Value)[] kv) =>
        kv.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)).ToArray();

    [Fact]
    public void Kommentare_Reihenfolge_und_Nachkomma_bleiben()
    {
        var text = L("// Meine Einstellungen", "{", "  \"fontSize\": 16, // groß", "  /* Editor */", "  \"editor\": { \"preset\": \"auto\" },", "}", "");
        Assert.Equal(L("// Meine Einstellungen", "{", "  \"fontSize\": 16, // groß", "  /* Editor */",
                       "  \"editor\": { \"preset\": \"vscode\", \"path\": \"C:\\\\Tools\\\\Code.exe\" },", "}", ""),
            ConfigEdit.SetValues(text, V(("editor.preset", "vscode"), ("editor.path", @"C:\Tools\Code.exe"))));
    }

    [Fact]
    public void Ohne_Datei_entsteht_ein_neues_Objekt()
        => Assert.Equal(L("{", "  \"editor\": {", "    \"preset\": \"vscode\",", "    \"path\": \"C:\\\\Tools\\\\Code.exe\"", "  }", "}", ""),
            ConfigEdit.SetValues(null, V(("editor.preset", "vscode"), ("editor.path", @"C:\Tools\Code.exe"))));

    [Fact]
    public void Fehlender_Abschnitt_kommt_ans_Ende()
        => Assert.Equal(L("{", "  \"theme\": \"dark\",", "  \"editor\": {", "    \"preset\": \"notepadpp\",", "    \"path\": null", "  },", "}"),
            ConfigEdit.SetValues(L("{", "  \"theme\": \"dark\",", "}"), V(("editor.preset", "notepadpp"), ("editor.path", null))));

    [Fact]
    public void Vorhandener_Wert_wird_ersetzt_auch_durch_null()
    {
        var text = L("{", "  \"editor\": {", "    \"preset\": \"vscode\",", "    \"path\": \"C:\\\\a.exe\"", "  }", "}");
        Assert.Equal(text.Replace("\"C:\\\\a.exe\"", "null"), ConfigEdit.SetValues(text, V(("editor.path", null))));
    }

    [Fact]
    public void Zeilenende_CRLF_bleibt()
    {
        var crlf = string.Join("\r\n", "{", "  \"theme\": \"dark\"", "}", "");
        Assert.Equal(string.Join("\r\n", "{", "  \"theme\": \"dark\",", "  \"editor\": {", "    \"preset\": \"vscode\"", "  }", "}", ""),
            ConfigEdit.SetValues(crlf, V(("editor.preset", "vscode"))));

        // Leeres Objekt → wie ein neues Objekt; Kommentare davor und danach bleiben.
        var empty = string.Join("\r\n", "// vorher", "{}", "// nachher", "");
        Assert.Equal(string.Join("\r\n", "// vorher", "{", "  \"editor\": {", "    \"preset\": \"vscode\"", "  }", "}", "// nachher", ""),
            ConfigEdit.SetValues(empty, V(("editor.preset", "vscode"))));

        Assert.Equal(L("{", "  \"editor\": { \"preset\": \"vscode\" }", "}"),
            ConfigEdit.SetValues(L("{", "  \"editor\": {}", "}"), V(("editor.preset", "vscode"))));
    }

    [Fact]
    public void Umlaute_unverändert()
    {
        Assert.Equal(L("{", "  \"editor\": { \"path\": \"C:\\\\Prüfung\\\\ä.exe\" }", "}"),
            ConfigEdit.SetValues(L("{", "  \"editor\": { \"path\": null }", "}"), V(("editor.path", @"C:\Prüfung\ä.exe"))));
        Assert.Equal(L("{", "  \"editor\": { \"path\": \"a\\\"b\\\\c\" }", "}"),
            ConfigEdit.SetValues(L("{", "  \"editor\": { \"path\": null }", "}"), V(("editor.path", "a\"b\\c"))));
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("\"x\"")]
    [InlineData("{ kaputt")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("// nur ein Kommentar")]
    [InlineData("{ \"editor\": \"vscode\" }")]
    [InlineData("{ \"editor\": [] }")]
    [InlineData("{ \"editor\": { \"preset\": \"auto\" }, \"editor\": null }")]   // der letzte gilt (wie ConfigStore.Load)
    [InlineData("{} {}")]
    [InlineData("{ \"a\": 1 } x")]
    public void Kein_Objekt_ergibt_null(string text) => Assert.Null(ConfigEdit.SetValues(text, V(("editor.preset", "vscode"))));

    [Fact]
    public void Kommentar_mit_Schlüsselnamen_bleibt()
    {
        var text = L("// \"editor\": { \"preset\": \"x\" }", "{", "  \"editor\": { \"preset\": \"auto\" /* \"preset\": \"y\" */ }", "}");
        Assert.Equal(L("// \"editor\": { \"preset\": \"x\" }", "{", "  \"editor\": { \"preset\": \"vscode\" /* \"preset\": \"y\" */ }", "}"),
            ConfigEdit.SetValues(text, V(("editor.preset", "vscode"))));
    }

    [Fact]
    public void Doppelter_Abschnitt_und_doppelter_Schlüssel_setzen_den_letzten()
    {
        Assert.Equal("{ \"editor\": { \"preset\": \"auto\" }, \"editor\": { \"preset\": \"vscode\" } }",
            ConfigEdit.SetValues("{ \"editor\": { \"preset\": \"auto\" }, \"editor\": { \"preset\": \"zed\" } }", V(("editor.preset", "vscode"))));
        Assert.Equal("{ \"editor\": { \"preset\": \"auto\", \"preset\": \"vscode\" } }",
            ConfigEdit.SetValues("{ \"editor\": { \"preset\": \"auto\", \"preset\": \"zed\" } }", V(("editor.preset", "vscode"))));
    }

    [Fact]
    public void Nur_Schlüssel_der_obersten_Ebene_zählen_als_Abschnitt()
        => Assert.Equal("{ \"x\": { \"editor\": { \"preset\": \"a\" } }, \"editor\": { \"preset\": \"vscode\" } }",
            ConfigEdit.SetValues("{ \"x\": { \"editor\": { \"preset\": \"a\" } } }", V(("editor.preset", "vscode"))));

    [Fact]
    public void Escapete_Namen_werden_erkannt()
        => Assert.Equal("{ \"edit\\u006fr\": { \"pr\\u0065set\": \"vscode\" } }",
            ConfigEdit.SetValues("{ \"edit\\u006fr\": { \"pr\\u0065set\": \"auto\" } }", V(("editor.preset", "vscode"))));

    [Fact]
    public void Wert_aus_Objekt_oder_Liste_wird_ganz_ersetzt()
        => Assert.Equal("{ \"editor\": { \"preset\": \"vscode\", \"path\": null } }",
            ConfigEdit.SetValues("{ \"editor\": { \"preset\": { \"a\": [1, { \"b\": 2 }] }, \"path\": [\"x\"] } }",
                V(("editor.preset", "vscode"), ("editor.path", null))));

    [Fact]
    public void Einrückung_folgt_der_Datei()
    {
        // Einheit = Einrückung des ersten Mitglieds (Tabulator, vier Leerzeichen); neue Mitglieder wie das letzte.
        Assert.Equal(L("{", "\t\"theme\": \"dark\",", "\t\"editor\": {", "\t\t\"preset\": \"vscode\"", "\t}", "}"),
            ConfigEdit.SetValues(L("{", "\t\"theme\": \"dark\"", "}"), V(("editor.preset", "vscode"))));
        Assert.Equal(L("{", "    \"editor\": {", "        \"preset\": \"auto\",", "        \"path\": null", "    }", "}"),
            ConfigEdit.SetValues(L("{", "    \"editor\": {", "        \"preset\": \"auto\"", "    }", "}"), V(("editor.path", null))));
        Assert.Equal(L("{", "  \"editor\": {", "    \"preset\": \"vscode\"", "  }", "}"),
            ConfigEdit.SetValues(L("{", "  \"editor\": {", "  }", "}"), V(("editor.preset", "vscode"))));
    }

    [Fact]
    public void Einzeiliges_Objekt_bleibt_einzeilig()
    {
        Assert.Equal("{ \"theme\": \"dark\", \"editor\": { \"preset\": \"vscode\", \"path\": null } }",
            ConfigEdit.SetValues("{ \"theme\": \"dark\" }", V(("editor.preset", "vscode"), ("editor.path", null))));
        Assert.Equal("{\"a\":1, \"links\": { \"fileAction\": \"explorer\" }, \"editor\": { \"preset\": \"vscode\" }}",
            ConfigEdit.SetValues("{\"a\":1}", V(("links.fileAction", "explorer"), ("editor.preset", "vscode"))));
    }

    [Fact]
    public void Leeres_Objekt_mit_Kommentar_behält_ihn()
    {
        var result = ConfigEdit.SetValues("{ /* leer */ }", V(("editor.preset", "vscode")));
        Assert.Equal(L("{", "  \"editor\": {", "    \"preset\": \"vscode\"", "  } /* leer */ }"), result);
        Assert.Equal("{ \"editor\": { \"preset\": \"vscode\" /* leer */ } }",
            ConfigEdit.SetValues("{ \"editor\": { /* leer */ } }", V(("editor.preset", "vscode"))));
    }

    [Fact]
    public void Gleicher_Schlüssel_zweimal_in_der_Liste_gilt_der_letzte()
        => Assert.Equal("{ \"editor\": { \"preset\": \"zed\" } }",
            ConfigEdit.SetValues("{ \"editor\": { \"preset\": \"auto\" } }", V(("editor.preset", "vscode"), ("editor.preset", "zed"))));

    [Theory]
    [InlineData("a.b.c")]
    [InlineData(".preset")]
    [InlineData("editor.")]
    [InlineData("")]
    public void Ungültige_Schlüssel(string key)
        => Assert.Throws<ArgumentException>(() => ConfigEdit.SetValues("{}", V((key, "x"))));

    [Fact]
    public void Schlüssel_ohne_Punkt_ist_gültig()
        => Assert.Equal(L("{", "  \"editor\": \"x\"", "}"), ConfigEdit.SetValues("{}", V(("editor", "x"))));

    // ---- Schlüssel der obersten Ebene

    [Fact]
    public void Schlüssel_der_obersten_Ebene_wird_ersetzt_Kommentar_und_Nachkomma_bleiben()
        => Assert.Equal(L("// Notiz", "{", "  \"theme\": \"light\", // mein Wert", "  \"fontSize\": 15,", "}", ""),
            ConfigEdit.SetValues(L("// Notiz", "{", "  \"theme\": \"dark\", // mein Wert", "  \"fontSize\": 15,", "}", ""), V(("theme", "light"))));

    [Fact]
    public void Fehlender_Schlüssel_der_obersten_Ebene_kommt_ans_Ende()
    {
        Assert.Equal(L("{", "  \"fontSize\": 15,", "  \"theme\": \"dark\",", "}"), ConfigEdit.SetValues(L("{", "  \"fontSize\": 15,", "}"), V(("theme", "dark"))));
        Assert.Equal(L("{", "  \"fontSize\": 15,", "  \"theme\": \"dark\" // groß", "}"), ConfigEdit.SetValues(L("{", "  \"fontSize\": 15 // groß", "}"), V(("theme", "dark"))));
        Assert.Equal(string.Join("\r\n", "{", "  \"fontSize\": 15,", "  \"theme\": \"light\"", "}", ""),
            ConfigEdit.SetValues(string.Join("\r\n", "{", "  \"fontSize\": 15", "}", ""), V(("theme", "light"))));
    }

    [Fact]
    public void Ohne_Datei_und_im_leeren_Objekt_entsteht_der_Schlüssel()
    {
        Assert.Equal(L("{", "  \"theme\": \"dark\"", "}", ""), ConfigEdit.SetValues(null, V(("theme", "dark"))));
        Assert.Equal(L("{", "  \"theme\": \"dark\"", "}"), ConfigEdit.SetValues("{}", V(("theme", "dark"))));
        Assert.Equal(L("{", "  \"theme\": \"dark\" /* leer */ }"), ConfigEdit.SetValues("{ /* leer */ }", V(("theme", "dark"))));
    }

    [Fact]
    public void Doppelter_Name_Escapes_Objektwert_und_tiefere_Ebenen()
    {
        // Wie ConfigStore.Load gilt bei doppelten Namen der letzte; Namen zählen nach ihrem Wert (Escapes).
        Assert.Equal("{ \"theme\": \"dark\", \"theme\": \"system\" }",
            ConfigEdit.SetValues("{ \"theme\": \"dark\", \"theme\": \"light\" }", V(("theme", "system"))));
        Assert.Equal("{ \"th\\u0065me\": \"light\" }", ConfigEdit.SetValues("{ \"th\\u0065me\": \"dark\" }", V(("theme", "light"))));
        // Ein Objekt als Wert wird ganz ersetzt; ein gleichnamiger Schlüssel tiefer zählt nicht.
        Assert.Equal("{ \"theme\": \"dark\" }", ConfigEdit.SetValues("{ \"theme\": { \"x\": [1] } }", V(("theme", "dark"))));
        Assert.Equal("{ \"x\": { \"theme\": \"a\" }, \"theme\": \"dark\" }",
            ConfigEdit.SetValues("{ \"x\": { \"theme\": \"a\" } }", V(("theme", "dark"))));
        Assert.Null(ConfigEdit.SetValues("{ kaputt", V(("theme", "dark"))));
    }

    [Fact]
    public void Oberste_Ebene_und_Abschnitt_in_einem_Aufruf()
    {
        Assert.Equal("{ \"theme\": \"light\", \"editor\": { \"preset\": \"vscode\" } }",
            ConfigEdit.SetValues("{ \"theme\": \"dark\" }", V(("theme", "light"), ("editor.preset", "vscode"))));
        // Fehlende Schlüssel und neue Abschnitte in der Reihenfolge der Liste.
        Assert.Equal("{\"a\":1, \"editor\": { \"preset\": \"vscode\" }, \"theme\": \"dark\"}",
            ConfigEdit.SetValues("{\"a\":1}", V(("editor.preset", "vscode"), ("theme", "dark"))));
        // Ein Name kann nicht Schlüssel und Abschnitt zugleich sein (Programmierfehler).
        Assert.Throws<ArgumentException>(() => ConfigEdit.SetValues("{}", V(("editor", "x"), ("editor.preset", "y"))));
        Assert.Throws<ArgumentException>(() => ConfigEdit.SetValues("{}", V(("editor.preset", "y"), ("editor", "x"))));
    }

    [Fact]
    public void Rundgang_über_ConfigStore()
    {
        (string? Text, KeyValuePair<string, string?>[] Values)[] cases =
        [
            (null, V(("editor.preset", "vscode"), ("editor.path", @"C:\Tools\Code.exe"))),
            (L("// Meine Einstellungen", "{", "  \"fontSize\": 16, // groß", "  /* Editor */", "  \"editor\": { \"preset\": \"auto\" },", "}", ""),
                V(("editor.preset", "vscode"), ("editor.path", @"C:\Tools\Code.exe"))),
            (L("{", "  \"theme\": \"dark\",", "}"), V(("editor.preset", "notepadpp"), ("editor.path", null))),
            (string.Join("\r\n", "// vorher", "{}", "// nachher", ""), V(("editor.preset", "cursor"), ("editor.path", @"C:\Prüfung\ä.exe"))),
            ("{ /* leer */ }", V(("editor.preset", "zed"), ("editor.path", null))),
            ("{ \"editor\": { \"preset\": \"auto\" }, \"editor\": { \"preset\": \"zed\" } }", V(("editor.preset", "vscode"), ("editor.path", "x"))),
            ("{ \"editor\": { \"preset\": \"auto\", \"preset\": \"zed\" } }", V(("editor.preset", "sublime"))),
            ("{ \"edit\\u006fr\": { \"pr\\u0065set\": \"auto\" } }", V(("editor.preset", "jetbrains"))),
            (L("{", "  \"editor\": {", "    \"preset\": \"auto\" // Standard", "  }", "}"), V(("editor.path", @"D:\e.exe"))),
            // theme auf der obersten Ebene
            (null, V(("theme", "dark"))),
            (L("// Notiz", "{", "  \"theme\": \"dark\", // mein Wert", "  \"fontSize\": 15,", "}", ""), V(("theme", "system"))),
            ("{ \"theme\": \"dark\", \"editor\": {} }", V(("theme", "light"), ("editor.preset", "zed"))),
        ];

        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        foreach (var (text, values) in cases)
        {
            var result = ConfigEdit.SetValues(text, values);
            Assert.NotNull(result);
            File.WriteAllText(path, result);
            var loaded = ConfigStore.Load(path);
            Assert.Empty(loaded.Warnings);
            var expected = values.GroupBy(v => v.Key).ToDictionary(g => g.Key, g => g.Last().Value);
            if (expected.TryGetValue("editor.preset", out var preset)) Assert.Equal(preset, loaded.Config.EditorPreset);
            if (expected.TryGetValue("editor.path", out var editorPath)) Assert.Equal(editorPath, loaded.Config.EditorPath);
            if (expected.TryGetValue("theme", out var theme)) Assert.Equal(theme, loaded.Config.Theme);
        }
    }
}

public sealed class ConfigStoreSaveTests
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];
    private static readonly KeyValuePair<string, string?>[] Choice = ConfigEditTests.V(("editor.preset", "vscode"), ("editor.path", @"C:\Tools\Code.exe"));

    private static string L(params string[] l) => ConfigEditTests.L(l);
    private static string[] TmpFiles(TempDir dir) => Directory.GetFiles(dir.Root, "*.tmp", SearchOption.AllDirectories);

    [Fact]
    public void Zwei_Schreiber_gleichzeitig_lassen_eine_gültige_Datei()   // zwei Cockpits wählen kurz nacheinander
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, L("{", "  // bleibt", "  \"fontSize\": 15", "}"));
        // Längere Wartezeit als die 2 s des Cockpits: 40 Schreiber mit Virenscanner dürfen den Test nicht kippen.
        Parallel.For(0, 40, i => Assert.Null(ConfigStore.SaveValues(path,
            ConfigEditTests.V(("editor.preset", i % 2 == 0 ? "vscode" : "cursor"), ("editor.path", null)), TimeSpan.FromSeconds(30))));
        var loaded = ConfigStore.Load(path);
        Assert.Empty(loaded.Warnings);
        Assert.Contains(loaded.Config.EditorPreset, new[] { "vscode", "cursor" });
        Assert.Equal(15, loaded.Config.FontSize);
        Assert.Contains("// bleibt", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Root));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Speichern_legt_Ordner_und_Datei_an()
    {
        using var dir = new TempDir();
        var path = dir.Combine("neu", "ClaudeCockpit", "config.json");
        Assert.Null(ConfigStore.SaveValues(path, Choice));
        var loaded = ConfigStore.Load(path);
        Assert.Empty(loaded.Warnings);
        Assert.Equal("vscode", loaded.Config.EditorPreset);
        Assert.Equal(@"C:\Tools\Code.exe", loaded.Config.EditorPath);
        Assert.Equal(ConfigEdit.SetValues(null, Choice), File.ReadAllText(path));
        Assert.NotEqual(0xEF, File.ReadAllBytes(path)[0]);   // neue Datei ohne BOM
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Speichern_ändert_nur_die_Werte()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        var text = string.Join("\r\n", "// eigene Notiz", "{", "  \"theme\": \"dark\", /* bleibt */", "  \"editor\": { \"preset\": \"auto\" }", "}", "");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        Assert.Null(ConfigStore.SaveValues(path, Choice));
        Assert.Equal(ConfigEdit.SetValues(text, Choice), File.ReadAllText(path));
        Assert.NotEqual(0xEF, File.ReadAllBytes(path)[0]);   // ohne BOM bleibt ohne BOM
    }

    [Fact]
    public void Speichern_behält_BOM()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllBytes(path, [.. Bom, .. Encoding.UTF8.GetBytes("{ \"theme\": \"dark\" }")]);
        Assert.Null(ConfigStore.SaveValues(path, Choice));
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(Bom, bytes[..3]);
        Assert.Equal((byte)'{', bytes[3]);   // genau ein BOM
        Assert.Equal("vscode", ConfigStore.Load(path).Config.EditorPreset);
    }

    [Fact]
    public void Speichern_ungültige_Datei_bleibt_unverändert()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, "{ kaputt");
        var before = File.ReadAllBytes(path);
        Assert.Equal("config.json ist kein JSON-Objekt", ConfigStore.SaveValues(path, Choice));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE, (byte)'{', 0, (byte)'}', 0 })]                 // UTF-16 LE mit BOM
    [InlineData(new byte[] { 0xFE, 0xFF, 0, (byte)'{', 0, (byte)'}' })]                 // UTF-16 BE mit BOM
    [InlineData(new byte[] { (byte)'{', (byte)' ', (byte)'/', (byte)'/', 0xE4, (byte)'\n', (byte)'}' })]   // Latin-1 „ä“ im Kommentar
    public void Speichern_fremde_Kodierung_bleibt_unverändert(byte[] content)
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllBytes(path, content);
        Assert.Equal("config.json ist nicht UTF-8", ConfigStore.SaveValues(path, Choice));
        Assert.Equal(content, File.ReadAllBytes(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Speichern_gesperrte_Datei_meldet_Grund()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, "{}");
        string? reason;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            reason = ConfigStore.SaveValues(path, Choice);
        Assert.NotNull(reason);
        Assert.Contains("von einem anderen Programm gesperrt", reason);
        Assert.Equal("{}", File.ReadAllText(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Ein_anderer_Schreiber_hält_auf()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, "{}");
        using var held = new Mutex(false, ConfigStore.ConfigMutexName);
        Assert.True(held.WaitOne(TimeSpan.FromSeconds(30)));
        try
        {
            // Eigener Thread: Der Mutex gehört diesem Thread, der ihn sonst erneut bekäme.
            string? reason = "nicht gelaufen";
            var other = new Thread(() => reason = ConfigStore.SaveValues(path, Choice, TimeSpan.FromMilliseconds(100)));
            other.Start();
            other.Join();
            Assert.Equal("ein anderes Cockpit schreibt gerade", reason);
            Assert.Equal("{}", File.ReadAllText(path));
        }
        finally
        {
            held.ReleaseMutex();
        }
    }

    [Fact]
    public void Verlassener_Mutex_zählt_als_erworben()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        // Ein Thread endet, während er den Mutex hält (wie ein abgestürztes Cockpit): Windows meldet ihn als verlassen.
        var owner = new Thread(() => new Mutex(false, ConfigStore.ConfigMutexName).WaitOne());
        owner.Start();
        owner.Join();
        Assert.Null(ConfigStore.SaveValues(path, Choice, TimeSpan.FromSeconds(30)));
        Assert.Equal("vscode", ConfigStore.Load(path).Config.EditorPreset);
        Assert.Null(ConfigStore.SaveValues(path, Choice, TimeSpan.FromSeconds(30)));   // danach wieder frei
    }

    // ---- Farbschema

    [Fact]
    public void Speichern_des_Farbschemas_ändert_nur_theme()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        var text = string.Join("\r\n", "// Notiz", "{", "  \"theme\": \"dark\", /* bleibt */", "  \"fontSize\": 15,", "  \"editor\": { \"preset\": \"auto\" },", "}", "");
        File.WriteAllBytes(path, [.. Bom, .. Encoding.UTF8.GetBytes(text)]);
        Assert.Null(ConfigStore.SaveValues(path, ConfigEditTests.V(("theme", "light"))));
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(Bom, bytes[..3]);
        Assert.Equal(text.Replace("\"dark\"", "\"light\"", StringComparison.Ordinal), Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
        var loaded = ConfigStore.Load(path);
        Assert.Empty(loaded.Warnings);
        Assert.Equal("light", loaded.Config.Theme);
        Assert.Equal(15, loaded.Config.FontSize);
        Assert.Equal("auto", loaded.Config.EditorPreset);
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Speichern_des_Farbschemas_ohne_Datei()
    {
        using var dir = new TempDir();
        var path = dir.Combine("neu", "ClaudeCockpit", "config.json");
        Assert.Null(ConfigStore.SaveValues(path, ConfigEditTests.V(("theme", "dark"))));
        Assert.Equal(Encoding.UTF8.GetBytes(L("{", "  \"theme\": \"dark\"", "}", "")), File.ReadAllBytes(path));   // ohne BOM
        Assert.Equal("dark", ConfigStore.Load(path).Config.Theme);
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Speichern_des_Farbschemas_bei_ungültigem_JSON()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, "// x\n{ kaputt");
        var before = File.ReadAllBytes(path);
        Assert.Equal("config.json ist kein JSON-Objekt", ConfigStore.SaveValues(path, ConfigEditTests.V(("theme", "light"))));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(TmpFiles(dir));
    }

    // ---- Anlegen für open-config

    [Fact]
    public void Anlegen_einer_fehlenden_Datei()
    {
        using var dir = new TempDir();
        var path = dir.Combine("neu", "ClaudeCockpit", "config.json");
        Assert.Null(ConfigStore.EnsureFile(path));
        Assert.Equal("{}\n"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Empty(ConfigStore.Load(path).Warnings);
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Anlegen_lässt_eine_vorhandene_Datei_unverändert()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, "// x\n{ kaputt");
        var before = File.ReadAllBytes(path);
        Assert.Null(ConfigStore.EnsureFile(path));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Anlegen_wartet_auf_einen_anderen_Schreiber()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        using var held = new Mutex(false, ConfigStore.ConfigMutexName);
        Assert.True(held.WaitOne(TimeSpan.FromSeconds(30)));
        try
        {
            // Eigener Thread: Der Mutex gehört diesem Thread, der ihn sonst erneut bekäme.
            string? reason = "nicht gelaufen";
            var other = new Thread(() => reason = ConfigStore.EnsureFile(path, TimeSpan.FromMilliseconds(100)));
            other.Start();
            other.Join();
            Assert.Equal("ein anderes Cockpit schreibt gerade", reason);
            Assert.False(File.Exists(path));
        }
        finally
        {
            held.ReleaseMutex();
        }
    }

    [Fact]
    public void Anlegen_wartet_bei_vorhandener_Datei_nicht_auf_den_Mutex()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, "// x\n{ kaputt");
        var before = File.ReadAllBytes(path);
        using var held = new Mutex(false, ConfigStore.ConfigMutexName);
        Assert.True(held.WaitOne(TimeSpan.FromSeconds(30)));
        try
        {
            string? reason = "nicht gelaufen";
            var other = new Thread(() => reason = ConfigStore.EnsureFile(path, TimeSpan.FromSeconds(5)));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            other.Start();
            Assert.True(other.Join(TimeSpan.FromSeconds(3)));   // der Mutex ist noch gehalten: kein Warten
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3));
            Assert.Null(reason);
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Empty(TmpFiles(dir));
        }
        finally
        {
            held.ReleaseMutex();
        }
    }

    [Fact]
    public void Anlegen_überschreibt_eine_Datei_nicht_die_beim_Warten_entsteht()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        var theirs = Encoding.UTF8.GetBytes("// x\n{ kaputt");
        using var held = new Mutex(false, ConfigStore.ConfigMutexName);
        Assert.True(held.WaitOne(TimeSpan.FromSeconds(30)));
        var released = false;
        try
        {
            string? reason = "nicht gelaufen";
            var other = new Thread(() => reason = ConfigStore.EnsureFile(path, TimeSpan.FromSeconds(30)));
            other.Start();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (other.ThreadState != System.Threading.ThreadState.WaitSleepJoin && DateTime.UtcNow < deadline)
                Thread.Sleep(10);
            Assert.Equal(System.Threading.ThreadState.WaitSleepJoin, other.ThreadState);   // steht im Warten
            File.WriteAllBytes(path, theirs);   // ein anderes Cockpit oder ein Editor legt sie an
            held.ReleaseMutex();
            released = true;
            Assert.True(other.Join(TimeSpan.FromSeconds(10)));
            Assert.Null(reason);
            Assert.Equal(theirs, File.ReadAllBytes(path));
            Assert.Empty(TmpFiles(dir));
        }
        finally
        {
            if (!released) held.ReleaseMutex();
        }
    }

    // ---- theme: ein Wert, der kein Text ist, wird ersetzt

    [Theory]
    [InlineData("{\"theme\":1}")]
    [InlineData("{ \"theme\": true, \"fontSize\": 15 }")]
    [InlineData("{ \"theme\": null }")]
    public void Speichern_des_Farbschemas_ersetzt_Zahl_true_und_null(string content)
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, content);
        Assert.Equal("system", ConfigStore.Load(path).Config.Theme);
        Assert.Null(ConfigStore.SaveValues(path, ConfigEditTests.V(("theme", "light"))));
        var loaded = ConfigStore.Load(path);
        Assert.Empty(loaded.Warnings);
        Assert.Equal("light", loaded.Config.Theme);
        Assert.Contains("\"light\"", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void SetJsonValues_schreibt_Zahl_und_Objektliste_und_erhaelt_Kommentare()
    {
        var text = ConfigEditTests.L("// Meine", "{", "  \"fontSize\": 16, // groß", "  \"archive\": { \"enabled\": true }", "}", "");
        var projects = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
        {
            ["path"] = "F:/Päp",
            ["folder"] = "F:/A",
        });
        var result = ConfigEdit.SetJsonValues(text, [
            new("archive.syncMinutes", System.Text.Json.Nodes.JsonValue.Create(10)),
            new("archive.projects", projects),
        ]);
        Assert.Equal(ConfigEditTests.L("// Meine", "{", "  \"fontSize\": 16, // groß",
            "  \"archive\": { \"enabled\": true, \"syncMinutes\": 10, \"projects\": [{\"path\":\"F:/Päp\",\"folder\":\"F:/A\"}] }", "}", ""), result);

        var dir = Path.Combine(Path.GetTempPath(), "cc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, text);
            Assert.Null(ConfigStore.SaveJsonValues(path, [new("archive.syncMinutes", System.Text.Json.Nodes.JsonValue.Create(10)), new("archive.projects", projects)]));
            var loaded = ConfigStore.Load(path);
            Assert.Empty(loaded.Warnings);
            Assert.Equal(10, loaded.Config.ArchiveSyncMinutes);
            Assert.Equal([new ArchiveProject("F:/Päp", "F:/A")], loaded.Config.ArchiveProjects);
            Assert.Contains("// Meine", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SetValues_verhaelt_sich_wie_bisher()
    {
        Assert.Equal(ConfigEditTests.L("{", "  \"theme\": \"dark\"", "}") + "\n", ConfigEdit.SetValues(null, ConfigEditTests.V(("theme", "dark"))));
        Assert.Equal("{ \"a\": null }", ConfigEdit.SetValues("{ \"a\": 1 }", ConfigEditTests.V(("a", null))));
        Assert.Null(ConfigEdit.SetValues("[]", ConfigEditTests.V(("a", "b"))));
    }
}
